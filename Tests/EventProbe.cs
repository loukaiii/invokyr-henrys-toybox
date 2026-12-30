using System;
using BoardGame.Elements;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Mirror;
using UnityEngine;
using _000_Game.Boards;
using _200_Dev.Database.HouseRule;
using _200_Dev.Database.NodeEvent;
using _200_Dev.Entities.Monsters.Penguin;
using _200_Dev.Expedition;
using _200_Dev.FlowLogic;
using _200_Dev.Game_Master;
using _200_Dev.UI.Networking;
using EventPool = Il2CppSystem.Collections.Generic.List<GameEventData>;
using Invoked = BoardGame.Elements.SOFaceResultInvoke.EInvokedEntity;
using Object = UnityEngine.Object;
using Preset = ResumeSettingsData.EResumeSettingsPreset;
using PresetOverride = ResumeSettingsData.EResumeSettingsPresetOverride;
using PresetSettings = ResumeSettingsData.FResumeSettings;
using Random = UnityEngine.Random;

namespace Invokyr.Mods.Tests
{
    // Called only by the disposable batch player fixture. Never enter a lobby.
    public static class EventProbe
    {
        private static GameEventData _intro;
        private static int _ready, _spawns;
        private static DG.Tweening.Sequence _gameplay;

        private static bool IntroFixture(ref GameEventData __result)
        {
            __result = _intro;
            UIManager.Instance.CliNarrateSequencedSingleByLoc("test line", null);
            UIManager.Instance.CliNarrateSequenced(TextsBank.Wrap("test line"), null, true, true);
            Flow.AppendInterval(3f);
            return false;
        }

        private static bool ReportReady()
        {
            ++_ready;
            return false;
        }

        private static bool NoScene() => false;
        private static void CaptureGameplay(Flow __instance) => _gameplay = __instance._buildingTween;
        private static bool CountSpawn()
        {
            ++_spawns;
            return false;
        }

        internal static void CheckIntro(Action<bool, string> check)
        {
            check(HenrysToybox.Current.SkipEventIntro && Harmony.HasAnyPatches("invokyr.mods.henrystoybox.eventintro"),
                "Intro hooks installed");
            var probe = new Harmony("local.intro.probe");
            var root = new GameObject("Inactive event intro fixture");
            root.SetActive(false);
            var state = NetworkClient.connectState;
            try
            {
                var ui = root.AddComponent<UIManager>();
                ui.sequencableNarration = root.AddComponent<SequencableNarration>();
                var manager = root.AddComponent<GameEventManager>();
                var flows = root.AddComponent<FlowManager>();
                _intro = Create<GED_Hunter>();
                probe.Patch(typeof(GameEventDatabase).GetMethod(nameof(GameEventDatabase.GetByGameEventId)),
                    prefix: new HarmonyMethod(typeof(EventProbe), nameof(IntroFixture)));
                probe.Patch(typeof(FlowManager).GetMethod(nameof(FlowManager.CliCompleteLocalFlow)),
                    prefix: new HarmonyMethod(typeof(EventProbe), nameof(ReportReady)));
                NetworkClient.connectState = ConnectState.Connected;
                check(flows.CliEnsureFlowInitialized() && UIManager.Instance == ui, "Synthetic guest ready");
                manager.OnCurrentGameEventDataIdAndSeedChangedSync(0, 1);
                check(manager.CurrentGameEventData == _intro && _ready == 1 && Flow.Instance.IsEmpty,
                    "Native intro reaches local readiness exactly once without a wait");
                check(ui.sequencableNarration._narrationQueue.Count == 0, "No stale board narration");
                Object.DestroyImmediate(_intro);
                _intro = Create<GED_Chessboard>();
                probe.Patch(typeof(GameEventData).GetMethod(nameof(GameEventData.SrvOnBegin)),
                    prefix: new HarmonyMethod(typeof(EventProbe), nameof(NoScene)));
                probe.Patch(typeof(GameEventManager).GetMethod(nameof(GameEventManager.SrvSendGmEventEndAnalytics)),
                    prefix: new HarmonyMethod(typeof(EventProbe), nameof(NoScene)));
                probe.Patch(typeof(Flow).GetMethod(nameof(Flow.Play)),
                    prefix: new HarmonyMethod(typeof(EventProbe), nameof(CaptureGameplay)));
                probe.Patch(typeof(GED_Chessboard).GetMethod(nameof(GED_Chessboard.SpawnChessboardManager)),
                    prefix: new HarmonyMethod(typeof(EventProbe), nameof(CountSpawn)));
                NetworkServer.active = true;
                manager.OnCurrentGameEventDataIdAndSeedChangedSync(1, 2);
                check(_gameplay != null && _gameplay.duration == 0f && _ready == 1, "Only the gameplay callback remains");
                DG.Tweening.TweenExtensions.Complete(_gameplay, true);
                check(_spawns == 1 && _ready == 2 && Flow.Instance.IsEmpty, "Host setup runs once before readiness");
                NetworkServer.active = false;
                ui.CliNarrateSequencedSingleByLoc("outside event", null);
                check(ui.sequencableNarration._narrationQueue.Count == 1, "Other narration preserved");
                Flow.AppendInterval(1f);
                check(Flow.Instance._isBuildingTween, "Other waits preserved");
            }
            finally
            {
                NetworkServer.active = false;
                NetworkClient.connectState = state;
                probe.UnpatchSelf();
                if (_intro) Object.DestroyImmediate(_intro);
                Object.DestroyImmediate(root);
            }
        }

        private static void RequireOfflineHost()
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Requires the isolated batch player's synthetic host.");
        }

        private static T Create<T>() where T : ScriptableObject =>
            ScriptableObject.CreateInstance(Il2CppType.Of<T>()).Cast<T>();

        // Fixture config: hunter = 0, snowman = 0, penguin = 3. No real board or event asset is used.
        public static void Run(Action<bool, string> check)
        {
            RequireOfflineHost();
            var state = Random.state;
            BoardConfiguration board = null;
            GameEventData hunter = null, penguin = null, snowman = null, neutral = null;
            try
            {
                board = Create<BoardConfiguration>();
                board.biome = (ShaderBiomeSelector.BiomeChoice)(-1); // No tags or scene database required.
                hunter = Create<GED_Hunter>();
                penguin = Create<GED_Penguin>();
                snowman = Create<GED_Snowman>();
                neutral = Create<GED_EmptyEvent>();
                hunter.gameEvenAlias = "hunter";
                snowman.gameEvenAlias = "snowman";
                penguin.gameEvenAlias = "penguin";
                neutral.gameEvenAlias = "probe_unconfigured";
                hunter._selectionWeight = 8f;
                snowman._selectionWeight = 2f;
                penguin._selectionWeight = 2f;
                neutral._selectionWeight = 4f;
                var pool = new EventPool();
                pool.Add(hunter);
                pool.Add(penguin);
                pool.Add(snowman);
                Random.InitState(8265);

                bool onlyPenguin = true;
                for (int i = 0; i < 16; ++i)
                    onlyPenguin &= board.SelectGameEventForBiome(pool) == penguin;
                check(onlyPenguin, "zero-weight events cannot win against an eligible positive event");

                pool.Add(neutral);
                bool exact = true;
                int penguins = 0;
                for (int i = 0; i < 32; ++i)
                {
                    var before = Random.state;
                    bool expectPenguin = Random.value < 0.6f; // Penguin gets 6 of the 10 tickets.
                    float next = Random.value;
                    Random.state = before;
                    var picked = board.SelectGameEventForBiome(pool);
                    if (picked == penguin) ++penguins;
                    exact &= picked == (expectPenguin ? penguin : neutral) && Random.value == next;
                }
                check(exact && penguins > 0 && penguins < 32, "base weight times multiplier, unknown alias neutral, one roll");
                check(pool.Count == 4 && pool[0] == hunter && pool[1] == penguin && pool[2] == snowman &&
                    pool[3] == neutral && hunter._selectionWeight == 8f && penguin._selectionWeight == 2f &&
                    snowman._selectionWeight == 2f && neutral._selectionWeight == 4f, "draw leaves pool and assets unchanged");

                // This mirrors the stock float draw for two events with non-default base weights.
                void ExpectStock(GameEventData other, string label)
                {
                    pool.Clear();
                    pool.Add(hunter);
                    pool.Add(other);
                    bool matches = true;
                    for (int i = 0; i < 16; ++i)
                    {
                        var before = Random.state;
                        var expected = Random.Range(0f, 10f) < 8f ? hunter : other;
                        float next = Random.value;
                        Random.state = before;
                        matches &= board.SelectGameEventForBiome(pool) == expected && Random.value == next;
                    }
                    check(matches, label);
                }

                ExpectStock(snowman, "all-zero pool falls back to native draw without consuming another roll");
                NetworkServer.active = false;
                ExpectStock(penguin, "non-host draw ignores host multipliers");
            }
            finally
            {
                NetworkServer.active = true;
                Random.state = state;
                if (neutral != null) Object.DestroyImmediate(neutral);
                if (snowman != null) Object.DestroyImmediate(snowman);
                if (penguin != null) Object.DestroyImmediate(penguin);
                if (hunter != null) Object.DestroyImmediate(hunter);
                if (board != null) Object.DestroyImmediate(board);
            }
        }

        private static int _allowed;

        // Run after the actual mod filter. Stop every original body, including BOX, before any
        // NavMesh query, prefab access, spawn or RPC. HarmonyX runs prefixes even after cancellation.
        private static bool ObserveThenStop(bool __runOriginal)
        {
            if (__runOriginal) ++_allowed;
            return false;
        }

        public static void CheckSpawns(Action<bool, string> check)
        {
            RequireOfflineHost();
            var probe = new Harmony("invokyr.mods.henrystoybox.tests.observe");
            GED_Hunter hunter = null;
            try
            {
                hunter = Create<GED_Hunter>();
                hunter.disallowMonsterSpawn = false;
                check(hunter.DisallowMonsterSpawn && !hunter.disallowMonsterSpawn,
                    "host reports disabled spawns without changing the event");

                var observer = new HarmonyMethod(typeof(EventProbe), nameof(ObserveThenStop)) { priority = Priority.Last };
                probe.Patch(typeof(SOFaceResultInvoke).GetMethod(nameof(SOFaceResultInvoke.SrvSpawnAtPosition)), prefix: observer);
                probe.Patch(typeof(GED_Hunter).GetMethod(nameof(GED_Hunter.SrvResume)), prefix: observer);
                void Invoke(Invoked kind) => SOFaceResultInvoke.SrvSpawnAtPosition(default, kind, false, false, default);
                _allowed = 0;
                Invoke(Invoked.MONSTER);
                Invoke(Invoked.CURSED_PLAYER);
                hunter.SrvResume();
                check(_allowed == 0, "host blocks Invoke monster, Invoke mimic and Hunter resume");
                Invoke(Invoked.BOX);
                check(_allowed == 1, "host still permits Invoke box");

                CheckPuzzleDoors(probe, observer, check);
                NetworkServer.active = false;
                check(!hunter.DisallowMonsterSpawn, "non-host reads original event flag");
                _allowed = 0;
                Invoke(Invoked.MONSTER);
                Invoke(Invoked.CURSED_PLAYER);
                hunter.SrvResume();
                check(_allowed == 3, "non-host filter leaves all three spawn paths alone");
            }
            finally
            {
                NetworkServer.active = true;
                probe.UnpatchSelf();
                if (hunter != null) Object.DestroyImmediate(hunter);
            }
        }

        private static readonly System.Collections.Generic.List<GameObject> Doors = new();
        private static bool _registered;
        private static bool CaptureDoor(GameObject __0)
        {
            Doors.Add(__0);
            return false; // no real Mirror spawn, connection or RPC
        }
        private static bool CaptureRegistration(bool __0)
        {
            _registered = __0;
            return false; // no scene board
        }
        private static bool LocalQuestion(ref string __result)
        {
            __result = "Which die?";
            return false; // no localization bank in this fixture
        }

        private static void CheckPuzzleDoors(Harmony probe, HarmonyMethod observer, Action<bool, string> check)
        {
            RequireOfflineHost();
            var state = Random.state;
            var holder = new GameObject("Inactive puzzle fixtures");
            holder.SetActive(false);
            var prefab = new GameObject("Ordinary door");
            prefab.SetActive(false);
            SODeadlyQuestion_DiceResult question = null;
            try
            {
                var room = holder.AddComponent(Il2CppType.Of<BonneteauRoom>()).Cast<BonneteauRoom>();
                var quiz = holder.AddComponent(Il2CppType.Of<DeadlyQuestionManager>()).Cast<DeadlyQuestionManager>();
                var door = prefab.AddComponent(Il2CppType.Of<Door>()).Cast<Door>();
                room._doorPrefab = door;
                quiz._doorPrefab = prefab;
                room._spots = new Il2CppSystem.Collections.Generic.List<BonneteauRoom.Spot>();
                for (int i = 0; i < 3; i++)
                {
                    var anchor = new GameObject("Door anchor " + i).transform;
                    anchor.SetParent(holder.transform, false);
                    anchor.position = new Vector3(i, 0, 0);
                    room._spots.Add(new BonneteauRoom.Spot { _doorAnchor = anchor });
                }
                quiz._doorAnchor1 = room._spots[0].DoorAnchor;
                quiz._doorAnchor2 = room._spots[1].DoorAnchor;
                quiz._doorAnchor3 = room._spots[2].DoorAnchor;
                question = Create<SODeadlyQuestion_DiceResult>();
                question._diceThrows.Add(4);
                quiz._questionBank = new Il2CppSystem.Collections.Generic.List<SODeadlyQuestion>();
                quiz._questionBank.Add(question);

                probe.Patch(typeof(NetworkServer).GetMethod("Spawn", new[] { typeof(GameObject), typeof(NetworkConnection) }),
                    prefix: new HarmonyMethod(typeof(EventProbe), nameof(CaptureDoor)));
                probe.Patch(typeof(DeadlyQuestionManager).GetMethod("RegisterToBoardSoldIdolCallback"),
                    prefix: new HarmonyMethod(typeof(EventProbe), nameof(CaptureRegistration)));
                probe.Patch(typeof(SODeadlyQuestion_DiceResult).GetMethod("get_Question"),
                    prefix: new HarmonyMethod(typeof(EventProbe), nameof(LocalQuestion)));
                probe.Patch(typeof(DeadlyQuestionManager).GetMethod("SrvAskQuestion"), prefix: observer);
                probe.Patch(typeof(BonneteauRoom).GetMethod("SrvInitBonneteau"), prefix: observer);

                _allowed = 0;
                _registered = false;
                quiz.SrvAskQuestion();
                check(_allowed == 0 && _registered && quiz.Network_isActive && quiz.Network_question == "Which die?" &&
                    Doors.Count == 3 && quiz._srvSpawnedObjects.Count == 3, "Deadly Question tracked three ordinary doors and registered completion");
                var answers = new[] { quiz.Network_proposition1, quiz.Network_proposition2, quiz.Network_proposition3 };
                int unlocked = 0;
                for (int i = 0; i < 3; i++)
                {
                    var spawned = Doors[i].GetComponent(Il2CppType.Of<Door>()).Cast<Door>();
                    if (!spawned.IsLocked) unlocked++;
                    check(Doors[i] == quiz._srvSpawnedObjects[i] && Doors[i].transform.position.x == i &&
                        spawned.IsLocked == (answers[i] != "4"), "Deadly Question answer lock " + i);
                }
                check(unlocked == 1, "Deadly Question has one usable correct door");
                room.SrvInitBonneteau();
                check(_allowed == 0 && Doors.Count == 6 && room._doors.Count == 3 &&
                    room._doors[0].IsLocked && room._doors[1].IsLocked && room._doors[2].IsLocked,
                    "Bonneteau registered three locked ordinary doors before shuffle");
                room._AddUnlockDoorSequence_b__86_0();
                int prize = room.Network_validDoorIndex;
                check(prize >= 0 && prize < 3, "Bonneteau has a valid prize");
                for (int i = 0; i < 3; i++)
                    check(room._doors[i].gameObject == Doors[3 + i] && room._doors[i].IsLocked == (i != prize),
                        "Bonneteau post-shuffle lock " + i);

                NetworkServer.active = false;
                quiz.SrvAskQuestion();
                room.SrvInitBonneteau();
                check(_allowed == 2 && Doors.Count == 6, "guest does not replace puzzle doors");
            }
            finally
            {
                NetworkServer.active = true;
                Random.state = state;
                foreach (var obj in Doors) if (obj) Object.DestroyImmediate(obj);
                Doors.Clear();
                if (question) Object.DestroyImmediate(question);
                Object.DestroyImmediate(holder);
                Object.DestroyImmediate(prefab);
            }
        }
    }

    internal static class TimerProbe
    {
        private static GED_Penguin _owner;
        private static IntPtr _spawnManager;
        private static Il2CppSystem.Collections.IEnumerator _spawnRoutine;

        // Capture the delay used by the native caller, even if it inlines a getter.
        // Keep the synthetic manager inactive and never advance its iterator.
        private static bool CaptureSpawn(MonoBehaviour __instance, Il2CppSystem.Collections.IEnumerator __0)
        {
            if (__instance.Pointer != _spawnManager) return true;
            _spawnRoutine = __0;
            return false;
        }

        // Supply a local synthetic event instead of loading the Addressables database.
        private static bool EventLookup(ref GameEventData __result)
        {
            __result = _owner;
            return false;
        }

        public static void Run(Action<bool, string> check, string mode)
        {
            bool disabled = mode is "off" or "pacing-off";
            bool noRolls = mode == "no-rolls";
            bool pacing = noRolls || mode is "pacing" or "pacing-off";
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the timer probe only in the isolated batch player.");
            var probe = new Harmony("local.clockqa.timers");
            var root = new GameObject("Inactive clock timer probe");
            root.SetActive(false);
            T Add<T>() where T : Component => root.AddComponent(Il2CppType.Of<T>()).Cast<T>();
            T Create<T>() where T : ScriptableObject => ScriptableObject.CreateInstance(Il2CppType.Of<T>()).Cast<T>();
            var rounds = Create<RoundSettings>();
            var presets = Create<ResumeSettingsData>();
            var respawns = Create<RespawnData>();
            var spawns = pacing ? Create<SpawnSettingsData>() : null;
            _owner = Create<GED_Penguin>();
            var original = GameEventManager._instance;
            var random = UnityEngine.Random.state;
            try
            {
                var game = Add<GameEventManager>();
                GameEventManager.Instance = game;
                game._roundSettings = rounds;
                game._resumeSettingsData = presets;
                game._respawnData = respawns;
                rounds.resumeFirstIntervalMultiplier = AnimationCurve.Constant(0f, 1f, 1.5f);
                rounds.resumeIntervalMultiplier = AnimationCurve.Constant(0f, 1f, .75f);
                rounds.respawnCountdownMultiplier = AnimationCurve.Constant(0f, 1f, 3f);
                presets.resumeSettings = new Il2CppSystem.Collections.Generic.List<PresetSettings>();
                presets.resumeSettings.Add(new PresetSettings
                {
                    preset = Preset.Speed1, firstIntervalSeconds = 60f, resumeIntervalSeconds = 40f,
                    maxEventsPerExpedition = 4, baseResumeProbability = .25f, additiveResumeProbability = .1f
                });
                var expedition = Add<ExpeditionManager>();
                if (pacing)
                {
                    rounds.spawnMultiplier = AnimationCurve.Constant(0f, 1f, 1.5f);
                    spawns.spawnSettings = new Il2CppSystem.Collections.Generic.List<SpawnSettingsData.FSpawnSettings>();
                    spawns.spawnSettings.Add(new SpawnSettingsData.FSpawnSettings
                    {
                        preset = SpawnSettingsData.ESpawnSettingsPreset.Speed4,
                        minSpawnDelaySeconds = 10f, maxSpawnDelaySeconds = 10f
                    });
                    game._spawnSettingsData = spawns;
                    _spawnManager = game.Pointer;
                    probe.Patch(typeof(MonoBehaviour).GetMethod(nameof(MonoBehaviour.StartCoroutine),
                        new[] { typeof(Il2CppSystem.Collections.IEnumerator) }),
                        prefix: new HarmonyMethod(typeof(TimerProbe), nameof(CaptureSpawn)));
                    presets.resumeSettings.Add(new PresetSettings { preset = Preset.Never, maxEventsPerExpedition = 0 });
                    for (int pass = 0; pass < 3; pass++)
                    {
                        bool host = pass < 2;
                        NetworkServer.active = host;
                        string label = pass == 0 ? "Host" : host ? "Repeated host" : "Guest";
                        float factor = host ? (disabled || noRolls ? 0f : .5f) : 1f;
                        int cap = host && !noRolls ? (disabled ? 0 : 1) : 4;
                        float spawn = host && !noRolls ? (disabled ? 0f : 3f) : 1.5f;
                        check(game.GetSpawnMultiplier() == spawn, label + " spawn delay after progression");
                        _spawnRoutine = null;
                        game.SrvMonsterSpawn(null);
                        var routine = _spawnRoutine?.Cast<Il2CppSystem.Object>();
                        check(routine != null, label + " intercepted native spawn before it ran");
                        var delay = routine.GetIl2CppType().GetField("delay").GetValue(routine).Unbox<float>();
                        check(Mathf.Abs(delay - 10f * spawn) < .0001f, label + " SrvMonsterSpawn delay " + delay + " seconds");
                        game._spawnDelayHandles.Clear();
                        expedition.CliSetResumeSettingsByOverride(PresetOverride.Speed1);
                        var current = expedition._currentResumeSetting;
                        check(current.maxEventsPerExpedition == cap, label + " expedition cap");
                        check(current.baseResumeProbability == .25f * factor &&
                              current.additiveResumeProbability == .1f * factor &&
                              expedition.currentCumulativeResumeProbability == .25f * factor,
                            label + " base, additive and active resume probabilities");
                        check(current.firstIntervalSeconds == 90f && current.resumeIntervalSeconds == 30f,
                            label + " normal resume intervals");
                    }
                    NetworkServer.active = true;
                    if (noRolls)
                    {
                        expedition.currentCumulativeResumeProbability = 1f;
                        check(!expedition.SrvRollResume(42, _owner) && expedition.currentEventCountInExpedition == 0,
                            "Zero probability prevents even a forced winning roll");
                    }
                    expedition.CliSetResumeSettingsByOverride(PresetOverride.Never);
                    check(expedition._currentResumeSetting.maxEventsPerExpedition == 0, "Never preset stays disabled");
                    var source = presets.resumeSettings[0];
                    check(source.maxEventsPerExpedition == 4 && source.baseResumeProbability == .25f &&
                          source.additiveResumeProbability == .1f && rounds.spawnMultiplier.Evaluate(0f) == 1.5f,
                        "Shared presets and spawn curve unchanged");
                    return;
                }
                expedition.CliSetResumeSettingsByOverride(PresetOverride.Speed1);
                var result = expedition._currentResumeSetting;
                check(disabled ? result.maxEventsPerExpedition == 0 :
                    result.firstIntervalSeconds == 45f && result.resumeIntervalSeconds == 15f && result.maxEventsPerExpedition == 4,
                    "Native preset override applies timer after both curves (" + result.firstIntervalSeconds + ", " +
                    result.resumeIntervalSeconds + ", " + result.maxEventsPerExpedition + ")");
                check(result.baseResumeProbability == .25f && result.additiveResumeProbability == .1f &&
                    presets.resumeSettings[0].firstIntervalSeconds == 60f && presets.resumeSettings[0].resumeIntervalSeconds == 40f,
                    "Resume probability and preset data untouched");
                expedition.CliSetResumeSettingsByOverride(PresetOverride.Speed1);
                check(expedition._currentResumeSetting.firstIntervalSeconds == result.firstIntervalSeconds,
                    "Repeated override does not stack");
                NetworkServer.active = false;
                expedition.CliSetResumeSettingsByOverride(PresetOverride.Speed1);
                result = expedition._currentResumeSetting;
                check(result.firstIntervalSeconds == 90f && result.resumeIntervalSeconds == 30f && result.maxEventsPerExpedition == 4,
                    "Guest keeps both native waits");
                NetworkServer.active = true;

                probe.Patch(typeof(GameEventDatabase).GetMethod(nameof(GameEventDatabase.GetByGameEventId)),
                    prefix: new HarmonyMethod(typeof(TimerProbe), nameof(EventLookup)));
                _owner._respawnDelayRange = new Vector2(65f, 65f);
                var penguin = Add<PenguinMonsterEntity>();
                penguin.netIdentity = Add<NetworkIdentity>();
                game._srvAcceptDeathRespawns = true;
                var queue = game._pendingRespawns;
                check(queue.Count == 0, "Empty test respawn queue");
                game.SrvTryRegisterRespawn(penguin, 123, 0, 5f);
                if (disabled)
                    check(queue.Count == 0, "Zero disables monster death registration");
                else
                {
                    check(queue.Count == 1, "Game accepted eligible death");
                    var entry = queue[0];
                    check(entry.Remaining == 120f && entry.CountdownMultiplier == 3f,
                        "Death sequence subtracted before wait scale, original countdown speed preserved (" +
                        entry.Remaining + ", " + entry.CountdownMultiplier + ")");
                    game.SrvTryRegisterRespawn(penguin, 123, 0, 5f);
                    check(queue.Count == 1 && entry.Remaining == 120f, "Rejected duplicate leaves wait unchanged");
                    game.SrvClearPendingRespawns();
                    check(queue.Count == 0, "Normal event cleanup empties respawn queue");
                }
            }
            finally
            {
                NetworkServer.active = true;
                probe.UnpatchSelf();
                _spawnManager = IntPtr.Zero;
                _spawnRoutine = null;
                GameEventManager.Instance = original;
                UnityEngine.Random.state = random;
                Object.Destroy(root);
                Object.Destroy(_owner);
                Object.Destroy(rounds);
                Object.Destroy(presets);
                Object.Destroy(respawns);
                if (spawns) Object.Destroy(spawns);
                _owner = null;
            }
        }
    }
}
