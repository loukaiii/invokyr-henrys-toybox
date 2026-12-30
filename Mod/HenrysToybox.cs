using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BoardGame.Systems;
using HarmonyLib;
using Mirror;
using _200_Dev.EnvironmentElements.Furnitures;
using _200_Dev.UI.Networking;
using _200_Dev.Utility;

[assembly: AssemblyVersion(Invokyr.Mods.HenrysToybox.Version)]
[assembly: AssemblyTitle("Henry's Toybox")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("invokyr-henrys-toybox.Probe")]

namespace Invokyr.Mods
{
    [BepInPlugin(Id, "Henry's Toybox", Version)]
    [BepInProcess("Invokyr.exe")]
    public sealed class HenrysToybox : BasePlugin
    {
        private const string Id = "invokyr.mods.henrystoybox";
        internal const string Version = "45.5.13";
        private readonly Harmony _harmony = new Harmony(Id);
        private readonly Harmony _protection = new Harmony(Id + ".protection");
        private readonly Harmony _eventSave = new Harmony(Id + ".eventsave");
        private readonly Harmony _eventIntro = new Harmony(Id + ".eventintro");
        private readonly Harmony _local = new Harmony(Id + ".local");
        private readonly Harmony _spawn = new Harmony(Id + ".spawns");
        private readonly Harmony _stats = new Harmony(Id + ".stats");
        private readonly Harmony _events = new Harmony(Id + ".events");
        private readonly Harmony _spawnDelay = new Harmony(Id + ".spawnDelay");
        private readonly Harmony _damage = new Harmony(Id + ".fall");
        private readonly Harmony _stamina = new Harmony(Id + ".stamina");
        private readonly Harmony _drop = new Harmony(Id + ".drop");
        private readonly Harmony _rules = new Harmony(Id + ".rules");
        private readonly Harmony _curseWeights = new Harmony(Id + ".curseweights");
        private readonly Harmony _prices = new Harmony(Id + ".prices");
        private readonly Harmony _score = new Harmony(Id + ".score");
        private readonly Harmony _resume = new Harmony(Id + ".resume");
        private readonly Harmony _respawn = new Harmony(Id + ".respawn");
        private readonly Harmony _dice = new Harmony(Id + ".dice");
        private readonly Harmony _revive = new Harmony(Id + ".revive");
        private readonly Harmony _table = new Harmony(Id + ".table");
        private readonly Harmony _items = new Harmony(Id + ".items");
        private static ManualLogSource _log;
        private static bool _ready;
        private static EGameRoomFurniture _clock;
        private static Save.EPendingLoadReason _lastChance;
        private readonly List<Harmony> _installed = new();
        internal static DifficultySettings Current { get; private set; }

        public override void Load()
        {
            _log = Log;
            string path = Path.Combine(Paths.ConfigPath, DifficultySettings.ConfigFile);
            var settings = Current = DifficultySettings.Load(path, message => Log.LogWarning(message));
            if (settings.LobbyToggle) LobbyToggle.Enable(Log);
            if (settings.AlwaysOldClock) InstallClock();
            if (settings.Local || settings.DefaultLobbyType == "private")
                TryInstall(_local, () => LocalMenu.Install(_local));
            if (settings.SaveBeforeEventDraw)
                TryInstall(_eventSave, () => EventCheckpoints.Install(_eventSave, Log));
            if (settings.SkipEventIntro)
                TryInstall(_eventIntro, () => EventIntro.Install(_eventIntro));
            InstallDifficulty(settings);
        }

        private void InstallClock()
        {
            _installed.Add(_harmony);
            // Install independently. Losing a shop or clock binding must not re-enable checkpoint loss.
            var guardEnd = InstallGuard(typeof(Save), nameof(Save.SrvOnRunEnded), true, nameof(GuardRunEnd));
            var guardRetry = InstallGuard(typeof(UIManager), nameof(UIManager.SrvRetryRun), false, nameof(GuardRetry), typeof(string));
            if (guardEnd && guardRetry) Log.LogInfo("Checkpoint protection active.");

            try
            {
                Install();
                _ready = true;
                Log.LogInfo("Clock rewinds enabled. Host game-over and furniture hooks installed.");
            }
            catch (Exception error)
            {
                _ready = false;
                Log.LogError("Automatic rewinds and shop changes disabled. " + error);
                _harmony.UnpatchSelf();
            }
        }

        private void InstallDifficulty(DifficultySettings settings)
        {
            // Hook only what the settings change. Features left at their defaults stay untouched.
            if (settings.DisableMonsterSpawns)
                TryInstall(_spawn, () => MonsterSpawns.Install(_spawn, Log));
            if (settings.HasStats && !settings.DisableMonsterSpawns)
                TryInstall(_stats, () => MonsterStats.Install(_stats, Log, settings.Monster));
            if (settings.HasWeights)
                TryInstall(_events, () => EventWeights.Install(_events, Log));
            if (!settings.DisableMonsterSpawns && settings.MonsterSpawnDelayMultiplier != 1f)
                TryInstall(_spawnDelay, () => Timers.InstallSpawnDelay(_spawnDelay, Log, settings.MonsterSpawnDelayMultiplier));
            if (settings.HasResumeChanges)
                TryInstall(_resume, () => Timers.InstallResume(_resume, Log, settings));
            if (settings.HealthLossMultiplier != 1f || settings.FallDamageMultiplier != 1f)
                TryInstall(_damage, () => DifficultyModifiers.InstallDamage(_damage, Log));
            if (settings.StaminaLossMultiplier != 1f)
                TryInstall(_stamina, () => DifficultyModifiers.InstallStamina(_stamina, Log));
            if (settings.DiceDropThreshold != DifficultySettings.DefaultDiceDropThreshold)
                TryInstall(_drop, () => DifficultyModifiers.InstallDrop(_drop, Log, settings.DiceDropThreshold));
            if (settings.HouseRuleBudgetMultiplier != 1f)
                TryInstall(_rules, () => DifficultyModifiers.InstallBudget(_rules, Log, settings.HouseRuleBudgetMultiplier));
            if (settings.HasRuleWeights) BoardWeights.InstallRules(Log);
            if (settings.HasCurseWeights)
                TryInstall(_curseWeights, () => BoardWeights.InstallCurses(_curseWeights, Log));
            if (settings.ShopPriceMultiplier != 1f)
                TryInstall(_prices, () => Economy.InstallPrices(_prices, Log, settings.ShopPriceMultiplier));
            if (settings.ScoreMultiplier != 1f)
                TryInstall(_score, () => Economy.InstallScore(_score, Log, settings.ScoreMultiplier));
            if (!settings.DisableMonsterSpawns && settings.RespawnDelayMultiplier != 1f)
                TryInstall(_respawn, () => Timers.InstallRespawn(_respawn, Log, settings.RespawnDelayMultiplier));
            if (settings.RemoveNegativeFaces)
                TryInstall(_dice, () => DiceFaces.Install(_dice, Log));
            if (settings.HasReviveHealth || settings.HealDiceMultiplier != 1f)
                TryInstall(_revive, () => ReviveHealth.Install(_revive, Log, settings));
            if (settings.HasTableDice)
                TryInstall(_table, () => TableDice.Install(_table, Log, settings));
            if (settings.HasItems)
                TryInstall(_items, () => ItemSpawns.Install(_items, Log));
        }

        private void TryInstall(Harmony owner, Action install)
        {
            _installed.Add(owner);
            try { install(); }
            catch (Exception ex)
            {
                owner.UnpatchSelf();
                Log.LogWarning("Disabled " + owner.Id + ". " + ex);
            }
        }

        public override bool Unload()
        {
            _ready = false;
            _protection.UnpatchSelf();
            BoardWeights.UninstallRules();
            foreach (var owner in _installed) owner.UnpatchSelf();
            _installed.Clear();
            EventCheckpoints.Reset();
            MonsterStats.Reset();
            ReviveHealth.Reset();
            return true;
        }

        private bool InstallGuard(Type type, string name, bool isStatic, string prefix, params Type[] args)
        {
            try
            {
                var target = Require(type, name, isStatic, typeof(void), args);
                _protection.Patch(target, prefix: new HarmonyMethod(typeof(HenrysToybox), prefix));
                return true;
            }
            catch (Exception error)
            {
                Log.LogError("Could not protect " + name + ". " + error);
                return false;
            }
        }

        // Protect the checkpoint if we can't tell what's in the slot.
        private static bool GuardRunEnd()
        {
            try
            {
                if (!NetworkServer.active || Save.IsCustomSession) return true;
                if (TryInspectSlot(out var collectionOnly) && collectionOnly) return true;
            }
            catch (Exception error)
            {
                _log.LogWarning(error);
            }
            _log.LogWarning("Prevented game over from replacing the checkpoint.");
            return false;
        }

        private static bool TryInspectSlot(out bool collectionOnly)
        {
            collectionOnly = false;
            if (!Save.TryGetSaveFilePath(Save.CurrentSaveSlot, out _, out var path) ||
                !Save.TryReadEntries(path, out var story, out var endless, out var collection, true, true)) return false;
            collectionOnly = story == null && endless == null;
            // A present but invalid run entry must never be treated as a fresh game.
            return !collectionOnly || (collection != null && !Save.HasRunEntry(path));
        }

        private static bool GuardRetry(UIManager __instance)
        {
            try
            {
                if (!NetworkServer.active || !UIManager.IsGameOver || !__instance.SrvCanRetry ||
                    Save.IsCustomSession || Save.HasPendingSave) return true;
                if (PrepareManualRetry()) return true;
            }
            catch (Exception error)
            {
                _log.LogWarning(error);
            }
            _log.LogError("Retry stopped to protect an unreadable save. Quit and check the slot.");
            return false;
        }

        // Without a pending load, Classic Retry starts a fresh game in the same slot. A future autosave
        // would then overwrite the checkpoint. Resume it without attempting a second clock charge.
        private static bool PrepareManualRetry()
        {
            if (!TryInspectSlot(out var collectionOnly)) return false;
            if (collectionOnly) return true;
            var resume = Enum.Parse<Save.EPendingLoadReason>(nameof(Save.EPendingLoadReason.MenuResume));
            Save.QueueLoad(Save.CurrentSaveSlot, resume);
            return Save.HasPendingSave;
        }

        private void Install()
        {
            // Read enum values from the current interop assemblies, even if a game update renumbers them.
            _clock = Enum.Parse<EGameRoomFurniture>(nameof(EGameRoomFurniture.OLD_CLOCK));
            _lastChance = Enum.Parse<Save.EPendingLoadReason>(nameof(Save.EPendingLoadReason.LastChance));

            // Check every dependency before changing the shop. IL2CPP interop exposes private helpers.
            var rules = typeof(BoardGameRulesEngine);
            var ui = typeof(UIManager);
            var save = typeof(Save);
            var outString = typeof(string).MakeByRefType();
            Require(typeof(NetworkServer), "get_active", true, typeof(bool));
            Require(save, "get_IsCustomSession", true, typeof(bool));
            Require(save, "get_CurrentSaveSlot", true, typeof(string));
            Require(save, "get_PendingLoadReason", true, typeof(Save.EPendingLoadReason));
            Require(save, nameof(Save.TryGetSaveFilePath), true, typeof(bool), typeof(string), outString, outString);
            Require(save, nameof(Save.HasRunEntry), true, typeof(bool), typeof(string));
            Require(save, nameof(Save.BuyLastChanceClock), true, typeof(void), typeof(int));
            if (Current.Percent > 0)
            {
                var outData = typeof(SaveData).MakeByRefType();
                Require(save, nameof(Save.TryReadEntries), true, typeof(bool), typeof(string), outData, outData,
                    typeof(CollectionSaveData).MakeByRefType(), typeof(bool), typeof(bool));
                Require(typeof(SaveData), "get_bank", false, typeof(BankSaveState));
                Require(typeof(BankSaveState), "get_currentTotalScore", false, typeof(int));
            }
            Require(save, nameof(Save.ConsumeLastChance), true, typeof(void));
            Require(save, nameof(Save.SrvOnRunEnded), true, typeof(void));
            Require(ui, "get_IsGameOver", true, typeof(bool));
            Require(ui, "get_Instance", true, ui);
            Require(ui, nameof(UIManager.SrvDisplayGameOverScreen), false, typeof(void), typeof(string));
            Require(ui, nameof(UIManager.SrvDisplayFakeGameOverScreen), false, typeof(void), typeof(string));
            Require(rules, nameof(BoardGameRulesEngine.SrvAllPlayersDead), false, typeof(bool));
            var check = Require(rules, nameof(BoardGameRulesEngine.SrvGameOverIfAllPlayersDead), false, typeof(bool));
            var end = Require(rules, nameof(BoardGameRulesEngine.SrvGameOver), false, typeof(void), typeof(GameOverType));
            var furniture = Require(typeof(GameRoomFurnituresManager), nameof(GameRoomFurnituresManager.IsFurnitureActive),
                false, typeof(bool), typeof(EGameRoomFurniture));

            _harmony.Patch(check, prefix: new HarmonyMethod(typeof(HenrysToybox), nameof(CheckParty)));
            _harmony.Patch(end, prefix: new HarmonyMethod(typeof(HenrysToybox), nameof(GameOver)));
            _harmony.Patch(furniture, prefix: new HarmonyMethod(typeof(HenrysToybox), nameof(FurnitureActive)));
        }

        internal static MethodInfo Require(Type type, string name, bool isStatic, Type result, params Type[] args)
        {
            var flags = BindingFlags.Public | (isStatic ? BindingFlags.Static : BindingFlags.Instance);
            var method = type.GetMethod(name, flags | BindingFlags.ExactBinding, null, args, null);
            if (method == null || method.ReturnType != result) throw new MissingMethodException(type.FullName, name);
            return method;
        }

        // Both shop pools and the final purchase check exclude active furniture. Leave the actual
        // SyncHashSet alone so this never puts a virtual clock into the room or a save file.
        private static bool FurnitureActive(EGameRoomFurniture __0, ref bool __result)
        {
            if (!_ready || __0 != _clock || !NetworkServer.active) return true;
            __result = true;
            return false;
        }

        private static bool CheckParty(BoardGameRulesEngine __instance, ref bool __result)
        {
            if (!_ready || !NetworkServer.active || Save.IsCustomSession) return true;
            if (UIManager.IsGameOver)
            {
                __result = true;
                return false;
            }

            // False lets the original command check whether anyone can still play.
            __result = __instance.SrvAllPlayersDead();
            if (__result) Rewind();
            return false;
        }

        // NoPlayerCanPlay can reach SrvGameOver without ever taking the all-dead path.
        private static bool GameOver()
        {
            if (!_ready || !NetworkServer.active || Save.IsCustomSession) return true;
            if (!UIManager.IsGameOver) Rewind();
            return false;
        }

        private static void Rewind()
        {
            if (Save.PendingLoadReason == _lastChance) return;
            var ui = UIManager.Instance;
            if (ui == null)
            {
                _log.LogError("Game-over UI unavailable. Left the save untouched.");
                return;
            }

            try
            {
                if (Save.TryGetSaveFilePath(Save.CurrentSaveSlot, out _, out var path))
                {
                    var hasCheckpoint = Save.HasRunEntry(path);
                    if (!hasCheckpoint && Save.TryReadEntries(path, out _, out _, out var collection, false, true)
                        && collection != null)
                    {
                        // A fresh slot has only collection and metadata. Carry them through a board-one retry.
                        Save.SrvOnRunEnded();
                        ui.SrvDisplayFakeGameOverScreen("last_chance");
                        return;
                    }

                    if (hasCheckpoint && TryConsumeClock(path))
                    {
                        ui.SrvDisplayFakeGameOverScreen("last_chance");
                        return;
                    }
                }
            }
            catch (Exception error)
            {
                _log.LogError(error);
            }

            // Never route an unreadable checkpoint through the run-ending save operation.
            _log.LogError("Old Clock could not start the retry. Check the slot before retrying manually.");
            ui.SrvDisplayGameOverScreen(null);
        }

        private static bool TryConsumeClock(string path)
        {
            var cost = Current.FixedCost;
            if (Current.Percent > 0)
            {
                if (!Save.TryReadEntries(path, out var story, out var endless, out _, true, false)) return false;
                var bank = (endless ?? story)?.bank;
                if (bank == null) return false;
                cost = (int)(Math.Max(0, bank.currentTotalScore) * Current.Percent / 100m);
            }

            // The game applies this price once, clamps at zero and writes the balance and metadata together.
            Save.BuyLastChanceClock(cost);
            try
            {
                Save.ConsumeLastChance();
                return Save.PendingLoadReason == _lastChance;
            }
            finally
            {
                // An early return on an unreadable save skips the game's usual reset.
                Save.BuyLastChanceClock(0);
            }
        }
    }
}
