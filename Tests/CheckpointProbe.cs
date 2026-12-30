using System;
using System.IO;
using System.Linq;
using System.Reflection;
using _000_Game.Boards;
using _200_Dev.BoardGameLogic;
using _200_Dev.BoardGameLogic.Elements.BoardLogic;
using _200_Dev.BoardGameLogic.Elements.Pawns;
using _200_Dev.EnvironmentElements.Doors;
using _200_Dev.Database.HouseRule;
using _200_Dev.EndGame;
using _200_Dev.Entities;
using _200_Dev.Expedition;
using _200_Dev.UI.Networking;
using _200_Dev.Utility;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using BoardGame.Systems;
using Entities.Player;
using Entities.Player.Behaviours;
using EnvironmentElements;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Mirror;
using UnityEngine;
using User;

namespace Invokyr.Mods.Tests
{
    // Test DLL only. Never install in a playable game. Run the combined and native
    // passes on the same disposable offline player and nonce, without starting a lobby.
    [BepInPlugin(ProbeId, "Henry's Toybox event checkpoint QA", "45.5.13")]
    [BepInDependency(ToyboxId, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class CheckpointProbe : BasePlugin
    {
        private const string ProbeId = "local.eventsave.probe";
        private const string ToyboxId = "invokyr.mods.henrystoybox";
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic |
                                             BindingFlags.Static | BindingFlags.Instance;
        private static string _report;
        private static Assembly _assembly;
        private static int _rewinds;

        public override void Load()
        {
            string marker = Path.Combine(Paths.GameRootPath, "offline-event-save.qa");
            if (!Application.isBatchMode || !File.Exists(marker) || NetworkServer.active || NetworkClient.active)
                return;
            string[] args = File.ReadAllLines(marker);
            if (args.Length != 3 || !args[0].StartsWith("ES", StringComparison.Ordinal) || args[0].Length != 7 ||
                args[0] != Path.GetFileName(Application.persistentDataPath) ||
                !Guid.TryParseExact(args[2], "N", out _) ||
                args[1] is not ("disabled" or "standalone" or "combined" or "native")) return;

            _report = Path.Combine(Paths.GameRootPath, "event-save-report.txt");
            File.WriteAllText(_report, args[0] + " " + Application.version + "\n");
            int result = 1;
            try
            {
                Run(args[1], args[2]);
                Write("PASS " + args[1] + " " + args[2]);
                result = 0;
            }
            catch (Exception ex) { Write(ex.ToString()); }
            finally { NetworkServer.active = false; }
            Environment.Exit(result);
        }

        private static void Run(string mode, string nonce)
        {
            var plugins = IL2CPPChainloader.Instance.Plugins;
            bool combined = mode == "combined";
            bool native = mode == "native";
            bool enabled = combined || mode == "standalone";
            Check(plugins.Keys.Count(id => id != ProbeId) == (native ? 0 : 1) &&
                  plugins.ContainsKey(ToyboxId) == !native, native ? "no gameplay mods" : "only Henry's Toybox");
            if (!native)
            {
                var toybox = plugins[ToyboxId];
                Check(toybox.Instance != null && toybox.Metadata.Name == "Henry's Toybox" &&
                      toybox.Metadata.Version.ToString() == toybox.Instance.GetType().Assembly.GetName().Version.ToString(3) &&
                      Path.GetFileName(toybox.Location) == "invokyr-henrys-toybox.dll",
                    "expected plugin name, version and DLL");
                _assembly = toybox.Instance.GetType().Assembly;
            }
            foreach (var target in new[]
            {
                typeof(BoardConfiguration).GetMethod(nameof(BoardConfiguration.SrvPickDangerEvent)),
                typeof(BoardGameTool).GetMethod(nameof(BoardGameTool.SrvOpenAtCurrentGameTable)),
                typeof(GameEventManager).GetMethod(nameof(GameEventManager.SrvSpawnBoardGame)),
                typeof(Save).GetMethod(nameof(Save.QueueLoad)),
                typeof(Save).GetMethod(nameof(Save.SrvBeginPendingCollectionRun)),
                typeof(Save).GetMethod(nameof(Save.SrvOnRunEnded))
            })
                Check(Owned(target, ToyboxId + ".eventsave") == enabled, target.Name + " event hook = " + enabled);
            Check(Owned(typeof(Save).GetMethod(nameof(Save.SrvOnRunEnded)), ToyboxId + ".protection") == combined,
                "No Game Over checkpoint protection = " + combined);
            if (native)
            {
                foreach (string kind in new[] { "Classic", "Endless" })
                {
                    string name = kind + nonce;
                    string path = SlotPath(name);
                    Check(File.Exists(path + ".event") &&
                          File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(ArchiveCopy(name))),
                        kind + " native archive unchanged across restart");
                    VerifyShop(path, kind == "Endless");
                    Check(Save.DeleteSlot(name), "remove disposable " + kind + " slot");
                    File.Delete(path + ".event");
                }
                return;
            }

            // Exercise the actual hooks with inactive objects and a simulated
            // server flag. No transport, scene change or game UI is started.
            var go = new GameObject("Offline clock test");
            go.SetActive(false);
            ZoneManager.Instance = go.AddComponent<ZoneManager>();
            if (!combined)
            {
                NetworkServer.active = true;
                TestVanillaWipe("Wipe" + mode + nonce, enabled);
                if (enabled)
                {
                    TestResumeOrigin("Menu" + mode + nonce);
                    TestBoardCapture(go, "Capture" + nonce);
                }
                return;
            }
            var rules = go.AddComponent<BoardGameRulesEngine>();
            var ui = go.AddComponent<UIManager>();
            var stubs = new Harmony("local.eventsave.stubs");
            stubs.Patch(typeof(BoardGameRulesEngine).GetMethod(nameof(BoardGameRulesEngine.SrvAllPlayersDead)),
                prefix: new HarmonyMethod(typeof(CheckpointProbe), nameof(ReportWipe)));
            stubs.Patch(typeof(UIManager).GetMethod(nameof(UIManager.SrvDisplayFakeGameOverScreen)),
                prefix: new HarmonyMethod(typeof(CheckpointProbe), nameof(BlockScreen)));
            Check(UIManager.Instance == ui && !NetworkClient.active, "synthetic host ready");
            NetworkServer.active = true;
            TestFirstBoardWipe(rules, "Early" + nonce);
            TestClock(rules, "Classic" + nonce, false);
            TestClock(rules, "Endless" + nonce, true);
            TestResumeOrigin("Menu" + mode + nonce);
        }

        private static bool FakeRun(ref SaveData __0, ref bool __result)
        {
            __0 = Snapshot(0, 900);
            __result = true;
            return false;
        }

        private static int _draws;

        private static bool SkipDraw(ref bool __result)
        {
            _draws++;
            __result = true;
            return false;
        }

        private static bool SkipVisuals() => false;

        // Run the stock receiver locally with no pawn meshes to animate.
        private static bool ReceivePawnMove(PawnManager __instance, uint __0, int __1, int __2, byte __3, int __4)
        {
            __instance.pawns = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Pawn>(0);
            __instance.UserCode_RpcInitiatePawnMove__UInt32__Int32__Int32__Byte__Int32(__0, __1, __2, __3, __4);
            return false;
        }

        private static bool OpenFixture()
        {
            ZoneManager.Instance.SrvBeginMonsterCollectionBoard();
            BoardGameManager.Instance.boardGameState = EBoardGameState.Playable;
            GameEventManager.Instance.onboardingDone = true;
            return false;
        }

        private static void TestBoardCapture(GameObject go, string name)
        {
            NetworkServer.active = true;
            var events = go.AddComponent<GameEventManager>();
            GameEventManager.Instance = events;
            var config = ScriptableObject.CreateInstance<BoardConfiguration>();
            events.boardConfigurationData = config;
            events.boardConfigurationName = "TestBoard";
            config.FirstPawnMoveDone = true;
            config._sectionTypeInitialized[BoardCellDistribution.EBoardSectionType.Start] = true;
            config._dangerCategoryTypeUsageCount[DangerCategory.EDangerCategoryType.Long] = 2;
            var manager = go.AddComponent<BoardGameManager>();
            BoardGameManager.Instance = manager;
            manager.boardGameState = EBoardGameState.Playable;
            var rules = go.AddComponent<BoardGameRulesEngine>();
            manager.BoardGameRulesEngine = rules;
            rules.netIdentity = go.GetComponent<NetworkIdentity>() ?? go.AddComponent<NetworkIdentity>();
            rules.netIdentity.isServer = true;
            rules._turnNumber = 5;
            // A standalone list has no transport or spawned identity callbacks.
            rules._pawnInfos = new SyncList<PlayerPawnInfos>();
            rules.PawnInfos.Add(new PlayerPawnInfos { AgentId = 42, TargetNodeIndex = 7, CellId = 6 });
            var expedition = go.AddComponent<ExpeditionManager>();
            ExpeditionManager.Instance = expedition;
            expedition._triggeredGameEventIndices.Add(81);
            expedition.currentCumulativeResumeProbability = 0.4f;
            var board = _assembly.GetType("Invokyr.Mods.BoardProgress", true);
            var snapshot = board.GetMethod("Capture", Members).Invoke(null, null);
            Check((bool)board.GetMethod("Valid", Members).Invoke(snapshot, null) &&
                  (int)board.GetField("Node").GetValue(snapshot) == 7 &&
                  (int)board.GetField("Cell").GetValue(snapshot) == 6 &&
                  (int)board.GetField("Turn").GetValue(snapshot) == 5 &&
                  ((bool[])board.GetField("Opened").GetValue(snapshot))[0] &&
                  ((int[])board.GetField("Usage").GetValue(snapshot))[(int)DangerCategory.EDangerCategoryType.Long] == 2 &&
                  ((System.Collections.Generic.List<int>)board.GetField("Triggered").GetValue(snapshot)).Single() == 81,
                "IL2CPP pawn and event history capture");

            var path = SlotPath(name);
            Check(!File.Exists(path) && !File.Exists(path + ".event"), "unused capture fixture");
            ZoneManager.Instance.netIdentity = rules.netIdentity;
            ZoneManager.Instance.SrvBeginMonsterCollectionBoard();
            ZoneManager.Instance.SrvRecordMonsterFigurineEncounter(MonsterCollectionId.Diver);
            Save.CurrentSaveSlot = name;
            Check(Save.WriteSaveToFile(name, path, null, null, new SaveMetadata(), new CollectionSaveData()),
                "native slot before draw");
            var before = File.ReadAllBytes(path);
            var bank = go.AddComponent<Bank>();
            bank._currentTotalScore = 700;
            bank.currentScore = 200;
            UserInstancesManager.Instance = go.AddComponent<UserInstancesManager>();
            var owner = go.AddComponent<UserInstance>();
            owner.netIdentity = rules.netIdentity;
            owner._playerEntity = go.AddComponent<PlayerEntity>();
            owner._playerEntity.netIdentity = rules.netIdentity;
            owner._playerEntity.playerCharacter = UserInstancesManager.EPlayerCharacter.Red;
            owner._playerEntity.maxHealthSync = 100;
            owner._playerEntity.currentHealthSync = 43;
            UserInstancesManager.Instance.RegisterUserInstance(91, owner);
            HouseRuleManager.Instance = go.AddComponent<HouseRuleManager>();
            RoundEndManager.Instance = go.AddComponent<RoundEndManager>();
            RoundEndManager.Instance._currentScoreMultiplier = 1.5f;
            var stubs = new Harmony("local.eventsave.draw");
            stubs.Patch(typeof(Save).GetMethod(nameof(Save.TryCaptureSaveData)),
                prefix: new HarmonyMethod(typeof(CheckpointProbe), nameof(FakeRun)));
            stubs.Patch(typeof(BoardConfiguration).GetMethod(nameof(BoardConfiguration.SrvPickDangerEvent)),
                prefix: new HarmonyMethod(typeof(CheckpointProbe), nameof(SkipDraw)) { priority = Priority.Last });
            config.SrvPickDangerEvent();
            Check(File.Exists(path + ".event") && before.SequenceEqual(File.ReadAllBytes(path)), "pre-draw hook wrote only the event file");
            NetworkServer.active = false;
            Save.QueueLoad(name, Save.EPendingLoadReason.MenuResume);
            NetworkServer.active = true;
            Save.SrvBeginPendingCollectionRun();
            var pending = PendingEvent();
            var run = (SaveData)pending.GetType().GetField("Run").GetValue(pending);
            var state = pending.GetType().GetField("Event").GetValue(pending);
            var team = state.GetType().GetField("Team").GetValue(state);
            Check(run.bank.currentTotalScore == 700 && (int)team.GetType().GetField("RoundScore").GetValue(team) == 200,
                "menu recovery keeps round points separate from the bank");
            try
            {
                ZoneManager.Instance.SrvDiscardMonsterCollectionBoard();
                TestBoardOpen(go, stubs, pending, bank, config, manager, rules);
                var zone = ZoneManager.Instance;
                Check(zone._monsterCollectionProgress.Pending == 1u << (int)MonsterCollectionId.Diver &&
                      zone.UnlockedMonsterFigurines == 0, "encounter restored without granting the figurine early");
                zone.SrvDiscardMonsterCollectionBoard();
                Check(zone._monsterCollectionProgress.Pending == 0 && zone.UnlockedMonsterFigurines == 0,
                    "a discarded board still loses the pending figurine");
                TestLootFailure(go, stubs, pending, config, path);
            }
            finally
            {
                NetworkServer.active = false;
                Check(Save.DeleteSlot(name), "remove capture fixture");
            }
        }

        private static bool FailLoot() => throw new InvalidOperationException("Simulated item restore failure");

        private static void TestLootFailure(GameObject go, Harmony stubs, object pending, BoardConfiguration config, string path)
        {
            var hooks = _assembly.GetType("Invokyr.Mods.EventCheckpoints", true);
            var team = _assembly.GetType("Invokyr.Mods.TeamState", true);
            var saved = File.ReadAllBytes(path + ".event");
            var native = File.ReadAllBytes(path);
            stubs.Patch(team.GetMethod("RestoreLoot", Members),
                prefix: new HarmonyMethod(typeof(CheckpointProbe), nameof(FailLoot)));
            hooks.GetMethod("RestoreLoot", Members).Invoke(null, new[] { pending });
            Bank.instance.currentScore = 123;
            config.SrvPickDangerEvent();
            Check(saved.SequenceEqual(File.ReadAllBytes(path + ".event")) && native.SequenceEqual(File.ReadAllBytes(path)),
                "draw after item restore failure preserves both files");
            hooks.GetMethod("Reset", Members).Invoke(null, null);
            config.SrvPickDangerEvent();
            Check(!saved.SequenceEqual(File.ReadAllBytes(path + ".event")), "fresh host can checkpoint again");

            var manager = ItemManager.Instance = go.AddComponent<ItemManager>();
            manager.availableTools = new();
            var die = ScriptableObject.CreateInstance<Items.SODiceTool>();
            die.itemAlias = "fixture";
            die.prefab = new GameObject("Inactive die");
            die.prefab.SetActive(false);
            die.prefab.AddComponent<BoxCollider>();
            Check(die.prefab.AddComponent<DiceTool>() && die.prefab.GetComponent<Items.Tool>(), "saved tool fixture");
            manager.availableTools.Add(die);
            var inventory = new PlayerInventorySaveState { itemStringIds = new() };
            inventory.itemStringIds.Add("fixture");
            var check = hooks.GetMethod("CheckTools", Members);
            check.Invoke(null, new object[] { inventory });
            inventory.itemStringIds.Add("missing");
            try { check.Invoke(null, new object[] { inventory }); }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException)
            {
                Write("ok missing tool rejected before inventory changes");
                return;
            }
            throw new InvalidOperationException("Missing tool accepted");
        }

        // Supply the world and turn owner normally created by spawning the board and
        // opening it. Stop at the draw request, with no RPCs, UI, rooms or transport.
        private static void TestBoardOpen(GameObject go, Harmony stubs, object pending, Bank bank,
            BoardConfiguration config, BoardGameManager manager, BoardGameRulesEngine rules)
        {
            var identity = rules.netIdentity;
            go.AddComponent<BoxCollider>();
            manager.netIdentity = bank.netIdentity = RoundEndManager.Instance.netIdentity = identity;
            var events = GameEventManager.Instance;
            config.name = events._appliedBoardConfigurationName = events.boardConfigurationName;
            config.cellEffects = new();
            var path = new BoardPath { nodes = new() };
            for (int i = 0; i < 8; i++)
            {
                path.nodes.Add(new BoardNode { position = new Vector3(i, 0, 0) });
                config.cellEffects.Add(new BoardConfiguration.FCellEffect());
            }
            manager.Board = go.AddComponent<Board>();
            manager.Board.boardModes = new();
            var area = new BoardArea { path = path };
            var areas = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<BoardArea>(1);
            areas[0] = area;
            var mode = new Board.BoardMode
            {
                boardData = new BoardData { area = areas },
                boardCells = new()
            };
            var cell = new BoardCell(IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<BoardCell>.NativeClassPtr))
            {
                cellLocalPosition = path.nodes[7].position, cellId = 6
            };
            mode.boardCells.Add(cell);
            Check(mode.boardData?.area?[0]?.path?.nodes?.Count == 8, "eight-node test path");
            // Pass the boxed struct through IList to preserve its nested reference fields.
            manager.Board.boardModes.Cast<Il2CppSystem.Collections.IList>().Add(mode);
            Check(manager.Board.CurrentBoardMode.boardData?.area?[0]?.path?.nodes?.Count == 8,
                "board mode points at test path");
            Check(manager.Board.GetPath(0)?.nodes?.Count == 8 &&
                  manager.Board.GetBoardCellByNode(0, 7)?.cellId == 6, "fixture square lookup");
            manager.PawnManager = go.AddComponent<PawnManager>();
            DoorManager.Instance = go.AddComponent<DoorManager>();
            var owner = go.GetComponent<UserInstance>();
            owner._playerEntity.currentHealthSync = 100;
            var agent = go.AddComponent<PlayerTurnBasedAgent>();
            agent.netIdentity = identity;
            agent.AgentId = 91;
            agent._actionsLeft = 1;
            owner._playerEntity._selfTurnBasedAgent = agent;
            rules._srvCurrentTurnPlayer = owner;
            rules._occupiedBoardCellIds = new();
            rules.currentTurnAgentId = agent.AgentId;
            rules.PawnInfos[0] = new PlayerPawnInfos { AgentId = agent.AgentId };
            rules._turnNumber = 1;
            manager.boardGameState = EBoardGameState.NotStarted;
            bank.currentScore = 0;
            config.FirstPawnMoveDone = false;
            var tool = go.AddComponent<BoardGameTool>();
            Check(tool && manager.Board && agent && owner && owner._playerEntity, "inactive board fixture");
            foreach (var target in new[] {
                typeof(BoardGameManager).GetMethod(nameof(BoardGameManager.SrvNotifyDiceThrown)),
                typeof(DoorManager).GetMethod(nameof(DoorManager.SrvCloseStartDoors)) })
                stubs.Patch(target, prefix: new HarmonyMethod(typeof(CheckpointProbe), nameof(SkipVisuals)));
            stubs.Patch(typeof(PawnManager).GetMethod(nameof(PawnManager.RpcInitiatePawnMove)),
                prefix: new HarmonyMethod(typeof(CheckpointProbe), nameof(ReceivePawnMove)));
            stubs.Patch(typeof(BoardGameTool).GetMethod(nameof(BoardGameTool.SrvOpenAtCurrentGameTable)),
                prefix: new HarmonyMethod(typeof(CheckpointProbe), nameof(OpenFixture)) { priority = Priority.Last });
            var state = pending.GetType().GetField("Event").GetValue(pending);
            var progress = state.GetType().GetField("Board").GetValue(state);
            var square = progress.GetType().GetMethod("CheckBoard", Members);
            int previous = _draws;
            config.name = "WrongBoard";
            bool rejected = false;
            try { square.Invoke(progress, null); }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException) { rejected = true; }
            Check(rejected && _draws == previous && agent._actionsLeft == 1, "reject a different board before moving the pawn");
            config.name = events.boardConfigurationName;
            var resolved = state.GetType().GetMethod("ResolveRules", Members).Invoke(state, null);
            pending.GetType().GetField("RulesToApply").SetValue(pending, resolved);
            tool.SrvOpenAtCurrentGameTable();
            Check(owner._playerEntity.CurrentHealthSync == 43, "menu recovery restores health by character");
            var pawn = rules.PawnInfos[0];
            var points = manager.PawnManager.CliExtractBoardPathPoints();
            Check(manager.PawnManager._agentId == pawn.AgentId && points.Count == 1 &&
                  points[0].PathPointPosition == manager.Board.GetNodeGlobalPosition(0, 7),
                $"client pawn path contains only the saved square (points: {points.Count})");
            Write($"draws +{_draws-previous}, owner {pawn.AgentId}, node {pawn.TargetNodeIndex}, cell {pawn.CellId}, " +
                  $"turn {rules.TurnNumber}, actions {agent._actionsLeft}, score {bank.currentScore}");
            Check(_draws == previous + 1 && PendingEvent() == null && config.FirstPawnMoveDone &&
                  pawn.AgentId == 91 && pawn.TargetNodeIndex == 7 && pawn.CellId == 6 &&
                  rules.TurnNumber == 5 && agent._actionsLeft == 0 && bank.currentScore == 200,
                "reopen rebinds the shared pawn, restores the spent turn and requests exactly one draw");
        }

        private static object PendingEvent() =>
            _assembly.GetType("Invokyr.Mods.EventCheckpoints", true).GetField("_resume", Members).GetValue(null);

        private static void TestResumeOrigin(string prefix)
        {
            foreach (bool first in new[] { false, true })
            {
                string kind = first ? "first board" : "shop";
                string name = prefix + (first ? "First" : "Shop");
                string path = SlotPath(name);
                Check(!File.Exists(path) && !File.Exists(path + ".tmp") && !File.Exists(path + ".event"),
                    "unused menu fixture slot");
                int visit = first ? 0 : 4;
                Check(Save.WriteSaveToFile(name, path, first ? null : Snapshot(visit, 1200), null,
                    new SaveMetadata(), new CollectionSaveData()), kind + " native write");
                WriteCheckpoint(path, false, visit);
                Save.CurrentSaveSlot = name;
                NetworkServer.active = true;
                Save.SrvSaveCollection();
                var before = File.ReadAllBytes(path);

                // Exercise the real QueueLoad and host startup hooks. Stop before a playable
                // board or live networking is needed, then simulate an in-session retry.
                NetworkServer.active = false;
                Save.QueueLoad(name, Save.EPendingLoadReason.MenuResume);
                NetworkServer.active = true;
                Check(Save.SrvBeginPendingCollectionRun() == first && Save.HasPendingSave == !first,
                    kind + " native pending-load branch");
                var pending = PendingEvent();
                Check(pending != null && (string)pending.GetType().GetField("Slot").GetValue(pending) == name &&
                      (bool)pending.GetType().GetField("FirstBoard").GetValue(pending) == first &&
                      ((SaveData)pending.GetType().GetField("Run").GetValue(pending)).bank.currentTotalScore == 200,
                    kind + " menu startup armed the event payload");
                Save.ClearPendingLoad();
                Save.QueueLoad(name, Save.EPendingLoadReason.MenuResume);
                Check(Save.SrvBeginPendingCollectionRun() == first && PendingEvent() == null &&
                      before.SequenceEqual(File.ReadAllBytes(path)) && File.Exists(path + ".event"),
                    kind + " in-session MenuResume ignored the same sidecar");
                Save.ClearPendingLoad();
                NetworkServer.active = false;
                string renamed = name + "B";
                string other = SlotPath(renamed);
                Check(!Save.RenameSlot(name, "") && File.Exists(path + ".event"),
                    kind + " unsuccessful rename leaves the original event file intact");
                Check(!File.Exists(other) && !File.Exists(other + ".event") && Save.RenameSlot(name, renamed) &&
                      !File.Exists(path + ".event") && File.Exists(other + ".event"), kind + " rename kept the event file");
                Check(Save.DeleteSlot(renamed) && !File.Exists(other + ".event"), kind + " delete removed both files");
            }
        }

        private static void TestVanillaWipe(string name, bool enabled)
        {
            string path = SlotPath(name);
            Check(!File.Exists(path) && !File.Exists(path + ".tmp") && !File.Exists(path + ".event"),
                "unused fixture slot");
            Save.CurrentSaveSlot = name;
            Check(Save.WriteSaveToFile(name, path, Snapshot(3, 900), null, new SaveMetadata(),
                new CollectionSaveData()), "native checkpoint write");
            if (enabled) WriteCheckpoint(path, false, 3);
            else File.WriteAllText(path + ".event", "test marker");
            Save.SrvOnRunEnded();
            Check(!Save.HasRunEntry(path) && !Save.HasPendingSave, "ordinary Classic wipe still ends the run");
            Check(File.Exists(path + ".event") == !enabled, "wipe removes event file only when enabled");
            NetworkServer.active = false;
            Check(Save.DeleteSlot(name), "remove disposable slot");
            if (!enabled) File.Delete(path + ".event");
        }

        // Avoid a hard assembly dependency so the last pass can run without the mod.
        private static void WriteCheckpoint(string path, bool endless, int visit)
        {
            Type ModType(string name) => _assembly.GetType("Invokyr.Mods." + name, true);
            var before = File.ReadAllBytes(path);
            var type = ModType("Checkpoint");
            var teamType = ModType("TeamState");
            var store = ModType("CheckpointStore");
            var board = ModType("BoardProgress");
            var progress = Activator.CreateInstance(board, true);
            board.GetField("BoardName").SetValue(progress, "TestBoard");
            board.GetField("Node").SetValue(progress, 2);
            board.GetField("Cell").SetValue(progress, 1);
            board.GetField("Turn").SetValue(progress, 1);
            board.GetField("Sections").SetValue(progress, Array.Empty<int>());
            var team = Activator.CreateInstance(teamType, true);
            var run = Snapshot(visit, 200);
            object payload = teamType.GetMethod("Pack", Members).Invoke(null, new object[] { run });
            teamType.GetField("Payload").SetValue(team, payload);
            var current = Activator.CreateInstance(type, true);
            type.GetField("Team").SetValue(current, team);
            type.GetField("Board").SetValue(current, progress);
            type.GetField("Endless").SetValue(current, endless);
            type.GetField("Multiplier").SetValue(current, 1f);
            type.GetField("Rules").SetValue(current, Array.Empty<string>());
            store.GetMethod("Write", Members).MakeGenericMethod(type)
                .Invoke(null, new object[] { path, "0.45.4", current });
            object copy = store.GetMethod("Read", Members).MakeGenericMethod(type)
                .Invoke(null, new object[] { path });
            var roundTrip = (SaveData)teamType.GetMethod("Unpack", Members)
                .Invoke(type.GetField("Team").GetValue(copy), null);
            var pawn = type.GetField("Board").GetValue(copy);
            Check((bool)type.GetMethod("Valid", Members).Invoke(copy, null) &&
                  (bool)type.GetField("Endless").GetValue(copy) == endless &&
                  (int)board.GetField("Node").GetValue(pawn) == 2 &&
                  roundTrip.shop.visitCount == run.shop.visitCount && roundTrip.bank.currentTotalScore == 200 &&
                  roundTrip.playTimeSeconds == run.playTimeSeconds && before.SequenceEqual(File.ReadAllBytes(path)),
                "event file round trip preserves the original shop archive");
        }

        private static void TestFirstBoardWipe(BoardGameRulesEngine rules, string name)
        {
            string path = SlotPath(name);
            Check(!File.Exists(path) && !File.Exists(path + ".event"), "unused first board slot");
            Save.CurrentSaveSlot = name;
            Check(Save.WriteSaveToFile(name, path, null, null, new SaveMetadata(), new CollectionSaveData()),
                "first board collection-only slot");
            WriteCheckpoint(path, false, 0);
            int count = _rewinds;
            Check(rules.SrvGameOverIfAllPlayersDead() && _rewinds == count + 1 &&
                  !Save.HasPendingSave && !File.Exists(path + ".event") && !Save.HasRunEntry(path),
                "No Game Over before the first shop discards the event and keeps a fresh first board");
            UIManager.IsGameOver = false;
            Check(Save.DeleteSlot(name), "remove first board slot");
        }

        private static void TestClock(BoardGameRulesEngine rules, string name, bool endless)
        {
            string path = SlotPath(name);
            Check(!File.Exists(path) && !File.Exists(path + ".tmp") && !File.Exists(path + ".event"),
                "unused fixture slot");
            Save.CurrentSaveSlot = name;
            var data = Snapshot(4, 1200);
            var current = endless ? Snapshot(8, 2000) : null;
            Check(Save.WriteSaveToFile(name, path, data, current, new SaveMetadata(), new CollectionSaveData()),
                "native checkpoint write");
            var before = File.ReadAllBytes(path);
            Save.SrvOnRunEnded();
            Check(before.SequenceEqual(File.ReadAllBytes(path)), "No Game Over protects the shop");
            int count = _rewinds;
            WriteCheckpoint(path, endless, endless ? 8 : 4);
            Check(rules.SrvGameOverIfAllPlayersDead() && _rewinds == count + 1 &&
                  Save.PendingLoadReason == Save.EPendingLoadReason.LastChance && Save.SaveToLoad == name,
                "wipe queues the normal clock load");
            Check(!File.Exists(path + ".event"), "clock rewind invalidates event file");
            VerifyShop(path, endless);
            var paid = File.ReadAllBytes(path);
            Check(rules.SrvGameOverIfAllPlayersDead() && _rewinds == count + 1 &&
                  paid.SequenceEqual(File.ReadAllBytes(path)), "no duplicate charge");
            File.WriteAllBytes(ArchiveCopy(name), paid);
            // The follow-up pass must be able to read a shop while an event file coexists.
            WriteCheckpoint(path, endless, endless ? 8 : 4);
            Check(!Save.SrvBeginPendingCollectionRun() && PendingEvent() == null &&
                  Save.PendingLoadReason == Save.EPendingLoadReason.LastChance &&
                  Save.SaveToLoad == name, "event file does not replace pending LastChance");
            Save.ClearPendingLoad();
            UIManager.IsGameOver = false;
        }

        private static string SlotPath(string name)
        {
            string root = Path.GetFullPath(Path.Combine(Application.persistentDataPath, "saves"));
            if (!Save.TryGetSaveFilePath(name, out var slot, out var path) || slot != name ||
                Path.GetFullPath(Path.GetDirectoryName(path)) != root)
                throw new InvalidOperationException("Unexpected disposable save location");
            return path;
        }

        private static string ArchiveCopy(string name) => Path.Combine(Paths.GameRootPath, name + ".check");

        private static SaveData Snapshot(int visit, int bank)
        {
            var data = new SaveData { version = 22, playTimeSeconds = 12.5f };
            data.shop.visitCount = visit;
            data.bank.currentTotalScore = bank;
            return data;
        }

        private static void VerifyShop(string path, bool endless)
        {
            Check(Save.TryReadEntries(path, out var story, out var rank, out var collection, true, true) &&
                  collection != null && story.shop.visitCount == 4 &&
                  story.bank.currentTotalScore == (endless ? 1200 : 900) &&
                  (endless ? rank.shop.visitCount == 8 && rank.bank.currentTotalScore == 1500 : rank == null),
                (endless ? "Endless" : "Classic") + " native shop checkpoint and 25% price");
        }

        private static bool Owned(MethodInfo method, string id) =>
            Harmony.GetPatchInfo(method)?.Owners.Contains(id) == true;

        private static bool ReportWipe(ref bool __result)
        {
            __result = true;
            return false;
        }

        private static bool BlockScreen()
        {
            _rewinds++;
            UIManager.IsGameOver = true;
            return false;
        }

        private static void Check(bool success, string label)
        {
            if (!success) throw new InvalidOperationException(label);
            Write("ok " + label);
        }

        private static void Write(string line) => File.AppendAllText(_report, line + "\n");
    }
}
