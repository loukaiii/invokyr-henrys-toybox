using System;
using System.IO;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using Mirror;
using UnityEngine;
using _000_Game.Boards;
using _200_Dev.BoardGameLogic;
using _200_Dev.BoardGameLogic.Curse;
using _200_Dev.BoardGameLogic.Elements.Pawns;
using _200_Dev.Database.HouseRule;
using _200_Dev.EndGame;
using _200_Dev.Utility;
using _200_Dev.Utility.Runtime.NetworkManager;
using EnvironmentElements;

namespace Invokyr.Mods
{
    internal static class EventCheckpoints
    {
        private static ManualLogSource _log;
        private static string _menuSlot;
        private static Resume _resume;
        private static bool _onboarding;
        private static bool _preserveCheckpoint;
        private static CurseManager _openingCurses;

        private sealed class Resume
        {
            public string Slot;
            public Checkpoint Event;
            public SaveData Run;
            public CollectionSaveData Collection;
            public bool FirstBoard;
            public bool BoardReady;
            // Set only once the run is applied. Even a board with no rules has an empty list.
            public Il2CppSystem.Collections.Generic.List<HouseRule> RulesToApply;
        }

        internal static void Install(Harmony hooks, ManualLogSource log)
        {
            _log = log;
            void Hook(Type type, string name, string before = null, string after = null)
            {
                var target = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                    ?? throw new MissingMethodException(type.FullName, name);
                hooks.Patch(target, before == null ? null : new HarmonyMethod(typeof(EventCheckpoints), before),
                    after == null ? null : new HarmonyMethod(typeof(EventCheckpoints), after));
            }

            var save = typeof(Save);
            Hook(save, nameof(Save.QueueLoad), after: nameof(Queued));
            Hook(save, nameof(Save.SrvBeginPendingCollectionRun), nameof(BeginHost));
            Hook(typeof(GameEventManager), nameof(GameEventManager.SrvSpawnBoardGame), nameof(PrepareBoard));
            Hook(save, nameof(Save.SrvLoadPending), nameof(LoadShopSlot));
            Hook(save, nameof(Save.SrvApplyFreshPlayTime), after: nameof(LoadFirstBoard));
            Hook(typeof(BoardGameTool), nameof(BoardGameTool.SrvOpenAtCurrentGameTable),
                nameof(BeforeBoardOpen), nameof(AfterBoardOpen));
            Hook(typeof(GameEventManager), nameof(GameEventManager.SrvSpawnInitialDice), nameof(AllowInitial));
            Hook(typeof(PawnManager), nameof(PawnManager.RpcInitiatePawnPositionOnBoard), nameof(AllowInitial));
            Hook(typeof(CurseManager), nameof(CurseManager.SrvOnAllCursesApplied), nameof(AllowCurseTurn));
            Hook(typeof(BoardConfiguration), nameof(BoardConfiguration.SrvPickDangerEvent), nameof(BeforeDraw));
            Hook(save, nameof(Save.SrvOnRunEnded), nameof(Retire));
            Hook(save, nameof(Save.ConsumeLastChance), nameof(Retire));
            Hook(save, nameof(Save.AutoSave), after: nameof(AfterShop));
            Hook(save, nameof(Save.DeleteSlot), after: nameof(Deleted));
            Hook(save, nameof(Save.RenameSlot), after: nameof(Renamed));
            Hook(typeof(VhsNetworkManager), nameof(VhsNetworkManager.OnStopServer), nameof(Reset));
        }

        internal static void Reset()
        {
            _menuSlot = null;
            _resume = null;
            _onboarding = false;
            _preserveCheckpoint = false;
            _openingCurses = null;
        }

        // A retry can queue MenuResume from within a running server. Only a host
        // starting a new session from the menu can opt into the sidecar.
        private static void Queued(string __0, Save.EPendingLoadReason __1)
        {
            _menuSlot = HenrysToybox.Current.SaveBeforeEventDraw && !NetworkServer.active &&
                __1 == Save.EPendingLoadReason.MenuResume ? __0 : null;
        }

        private static void BeginHost()
        {
            string slot = _menuSlot;
            Reset();
            if (!HenrysToybox.Current.SaveBeforeEventDraw) return;
            try
            {
                if (!NetworkServer.active || string.IsNullOrEmpty(slot) || slot != Save.SaveToLoad ||
                    Save.PendingLoadReason != Save.EPendingLoadReason.MenuResume || Save.IsCustomSession ||
                    !Save.TryGetSaveFilePath(slot, out _, out var path)) return;
                var checkpoint = CheckpointStore.Read<Checkpoint>(path);
                if (checkpoint == null) return;
                if (!checkpoint.Valid() ||
                    !Save.TryReadEntries(path, out var classic, out var endless, out var collection, true, true) ||
                    collection == null || checkpoint.Endless != (endless != null))
                    throw new InvalidDataException("Event checkpoint does not match the slot.");
                var run = checkpoint.Team.Unpack();
                bool first = classic == null && endless == null;
                if (run.shop.visitCount != ((endless ?? classic)?.shop?.visitCount ?? 0))
                    throw new InvalidDataException("Shop visit mismatch.");
                _resume = new Resume { Slot = slot, Event = checkpoint, Run = run,
                    Collection = collection, FirstBoard = first };
            }
            catch (Exception ex) { Fallback(ex); }
        }

        // Let the game create the normal playable board and use its built-in
        // board configuration replication. Keep the genuine initial board for retries.
        private static void PrepareBoard(GameEventManager __instance)
        {
            if (_resume == null || _resume.BoardReady) return;
            try
            {
                var name = _resume.Event.Board.BoardName;
                if (__instance.BoardConfigurationName != name)
                    __instance.SrvSetBoardConfiguration(name);
                if (!__instance.BoardConfigurationData || __instance.BoardConfigurationData.name != name)
                    throw new InvalidDataException("Saved board unavailable.");
                ZoneManager.Instance.SrvRequireBoardShopInitialization = false;
                _resume.BoardReady = true;
            }
            catch (Exception ex) { Fallback(ex, __instance); }
        }

        // Before the first shop, Invokyr consumes a collection-only slot at host
        // startup. Its world-ready callback is separate from the shop load path.
        private static void LoadFirstBoard()
        {
            if (_resume?.FirstBoard == true && Save.CurrentSaveSlot == _resume.Slot) Apply();
        }

        private static bool LoadShopSlot(ref Save.EPendingLoadReason __result)
        {
            if (_resume == null || _resume.FirstBoard || Save.SaveToLoad != _resume.Slot ||
                Save.PendingLoadReason != Save.EPendingLoadReason.MenuResume || !Apply())
                return true;
            __result = Save.EPendingLoadReason.MenuResume;
            return false;
        }

        private static bool Apply()
        {
            var pending = _resume;
            if (!NetworkServer.active || pending == null || pending.RulesToApply != null) return false;
            try
            {
                if (!pending.BoardReady) throw new InvalidOperationException("Board startup did not complete.");
                pending.Event.Board.CheckBoard();
                var rules = pending.Event.ResolveRules();
                CheckTools(pending.Run.gameRoomTools);
                foreach (var inventory in pending.Run.playerInventories) CheckTools(inventory);
                TeamState.ApplyBase(pending.Run, pending.Collection);
                var zone = ZoneManager.Instance;
                zone.SrvSetGameModeType(pending.Event.Endless
                    ? ZoneManager.EGameModeType.Endless : ZoneManager.EGameModeType.Classic);
                zone.SrvBoardPlacedInEndless = pending.Event.Endless;
                zone.SrvMarkCheckpoint();
                Save.ClearPendingLoad();
                Save.CurrentSaveSlot = pending.Slot;
                Save._pendingLoadIsEndless = false;
                Save._pendingFreshCollection = null;
                Save.BuyLastChanceClock(pending.Event.Team.ClockPrice);
                pending.RulesToApply = rules;
            }
            catch (Exception ex)
            {
                Fallback(ex);
                return false;
            }
            RestoreLoot(pending);
            return true;
        }

        // The game can skip unavailable tools without throwing. Check before changing the room.
        private static void CheckTools(PlayerInventorySaveState inventory)
        {
            var ids = inventory?.itemStringIds;
            if (ids == null) return;
            var items = ItemManager.Instance;
            for (int i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                if (string.IsNullOrWhiteSpace(id)) continue;
                if (items && items.TryResolveTool(id, out var tool) && tool && tool.prefab && tool.prefab.GetComponent<Items.Tool>())
                    continue;
                _preserveCheckpoint = true;
                throw new InvalidDataException("Event saves paused. Unavailable checkpoint item: " + id);
            }
        }

        // Loading the shop on top of a partial restore could duplicate items.
        private static void RestoreLoot(Resume pending)
        {
            try { TeamState.RestoreLoot(pending.Run); }
            catch (Exception ex)
            {
                _preserveCheckpoint = true;
                _log.LogError("Item recovery failed. Event saves paused. Return to the menu and reload before reaching the next shop. " + ex);
                return;
            }
            _log.LogInfo("Event checkpoint ready. Open the board to resume turn " + pending.Event.Board.Turn + ".");
        }

        private static void Fallback(Exception ex, GameEventManager preparing = null)
        {
            var failed = _resume;
            _resume = null;
            _log.LogWarning("Using ordinary save behavior. " + ex);
            if (preparing == null && failed?.BoardReady != true) return;
            try
            {
                (preparing ?? GameEventManager.Instance).SrvSetBoardConfiguration(null);
                if (failed is { BoardReady: true, FirstBoard: false } && BoardGameManager.Instance)
                    BoardGameManager.Instance.SrvInitializeBoardBeforeShop();
            }
            catch (Exception cleanup) { _log.LogWarning(cleanup); }
        }

        // The interact call registers the pawn, applies the cached rules and starts the
        // opening dialogue. Complete that call before simulating the already spent roll.
        private static void BeforeBoardOpen()
        {
            if (_resume?.RulesToApply == null || !NetworkServer.active || GameEventManager.Instance.onboardingDone ||
                BoardGameManager.Instance.BoardGameState != EBoardGameState.NotStarted) return;
            try
            {
                var board = _resume.Event.Board.CheckBoard();
                HouseRuleManager.Instance.SrvCacheHouseRules(_resume.RulesToApply, true);
                BoardGameManager.Instance.SrvSetBoardGameFeatures(board.biome, board.FeaturedMonster);
                RoundEndManager.Instance.SrvSetScoreMultiplier(_resume.Event.Multiplier);
                _onboarding = true;
            }
            catch (Exception ex)
            {
                _resume = null;
                _log.LogError("Unable to resume the saved turn. " + ex);
            }
        }

        private static bool AllowInitial() => !_onboarding;

        // Applying a board curse can finish after the event starts. The corresponding
        // turn has already been spent, so swallow only this board's opening callback.
        private static bool AllowCurseTurn(CurseManager __instance)
        {
            if (!_openingCurses || _openingCurses != __instance) return true;
            _openingCurses = null;
            return false;
        }

        private static void AfterBoardOpen()
        {
            if (!_onboarding) return;
            try
            {
                var game = GameEventManager.Instance;
                if (!game.onboardingDone) return;
                var state = _resume.Event;
                _resume = null;
                var curses = BoardGameManager.Instance.CurseManager;
                if (curses && curses._cursesApplied.Count > 0) _openingCurses = curses;
                state.Team.Restore();
                state.Board.Restore();
                if (!game.BoardConfigurationData.SrvPickDangerEvent())
                    throw new InvalidOperationException("Event draw refused.");
                _log.LogInfo("Restored cell " + state.Board.Cell + " and requested a new event draw.");
            }
            catch (Exception ex)
            {
                _log.LogError("Event restoration interrupted. Set SaveBeforeEventDraw = false and reopen the native slot. " + ex);
            }
            finally { _onboarding = false; }
        }

        private static void BeforeDraw()
        {
            try
            {
                if (!HenrysToybox.Current.SaveBeforeEventDraw || _onboarding || _preserveCheckpoint || !NetworkServer.active ||
                    Save.IsCustomSession || Save.HasPendingSave ||
                    (VhsNetworkManager.MidGameJoinEnabled && VhsNetworkManager.SrvHasJoiningPlayers()) ||
                    !Save.TryGetSaveFilePath(Save.CurrentSaveSlot, out _, out var path)) return;
                var state = Checkpoint.Capture();
                if (!state.Valid()) throw new InvalidDataException("Invalid checkpoint state.");
                CheckpointStore.Write(path, Application.version, state);
                ZoneManager.Instance.SrvMarkCheckpoint();
                _log.LogInfo("Saved turn " + state.Board.Turn + " at cell " + state.Board.Cell + " before event selection.");
            }
            catch (Exception ex) { _log.LogWarning("Skipped event save. " + ex); }
        }

        private static void Retire()
        {
            if (!NetworkServer.active || Save.IsCustomSession) return;
            _preserveCheckpoint = false;
            _resume = null;
            _openingCurses = null;
            UpdateSlot(Save.CurrentSaveSlot, true);
        }

        private static void AfterShop()
        {
            try
            {
                if (NetworkServer.active && !Save.IsCustomSession &&
                    Save.TryGetSaveFilePath(Save.CurrentSaveSlot, out _, out var path) && CheckpointStore.AfterShop(path))
                    _preserveCheckpoint = false;
            }
            catch (Exception ex) { _log.LogWarning("Could not check the new shop save. " + ex); }
        }

        private static void Deleted(string __0, bool __result) => UpdateSlot(__0, __result);

        private static void Renamed(string __0, string __1, bool __result) =>
            UpdateSlot(__0, __result && __1 != null, __1);

        private static void UpdateSlot(string slot, bool succeeded, string renamedTo = null)
        {
            if (!succeeded) return;
            try
            {
                if (!Save.TryGetSaveFilePath(slot, out _, out var path)) return;
                if (renamedTo == null) CheckpointStore.Clear(path);
                else if (Save.TryGetSaveFilePath(renamedTo.Trim(), out _, out var target) &&
                    !path.Equals(target, StringComparison.OrdinalIgnoreCase) && File.Exists(path + ".event"))
                    File.Move(path + ".event", target + ".event", true);
            }
            catch (Exception ex) { _log.LogWarning("Could not update the event checkpoint. " + ex); }
        }
    }
}
