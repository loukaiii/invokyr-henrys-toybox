using System;
using BoardGame.Elements;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppSystem.Collections.Generic;
using Items;
using Mirror;
using UnityEngine;
using _000_Game.Boards;
using _200_Dev.BoardGameLogic;
using _200_Dev.BoardGameLogic.Elements.BoardLogic;
using _200_Dev.Database.HouseRule;
using _200_Dev.Items;
using Object = UnityEngine.Object;
using Side = Items.SODiceTool.DiceRotationInfo;
using Sides = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Items.SODiceTool.DiceRotationInfo>;

namespace Invokyr.Mods.Tests
{
    internal static class DiceProbe
    {
        private static int _rpcIndex, _effects;
        private static SOFaceResult _effect;
        private static bool _reportedHit;
        private static bool Skip() => false;
        private static bool Report(bool __4) { _reportedHit = __4; return false; }
        private static bool Accept(ref bool __result) { __result = true; return false; }
        private static bool Effect(SOFaceResult __instance, ref bool __result)
        {
            _effect = __instance;
            ++_effects;
            return Accept(ref __result);
        }
        private static bool Capture(string __0, NetworkWriter __2)
        {
            if (__0.Contains("RpcExecuteDiceEffect"))
                _rpcIndex = NetworkReaderExtensions.ReadVarInt(new NetworkReader(__2.ToArraySegment()));
            return false;
        }

        public static void Run(Action<bool, string> check)
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the dice probe only in the isolated batch player.");
            var probe = new Harmony("local.clockqa.dice");
            var root = new GameObject("Inactive player die");
            root.SetActive(false);
            T Create<T>() where T : ScriptableObject => ScriptableObject.CreateInstance(Il2CppType.Of<T>()).Cast<T>();
            var data = Create<SODiceTool>();
            var usual = Create<SOFaceResultHeal>();
            var odd = Create<SOFaceResultCocoon>();
            var idol = Create<SOFaceResultIdol>();
            var teleport = Create<SOFaceResultTeleport>();
            var previous = GameEventManager._instance;
            try
            {
                GameEventManager.Instance = root.AddComponent(Il2CppType.Of<GameEventManager>()).Cast<GameEventManager>();
                root.AddComponent(Il2CppType.Of<BoxCollider>());
                var die = root.AddComponent(Il2CppType.Of<DiceTool>()).Cast<DiceTool>();
                var sides = new Sides(6);
                var angles = new[] { Vector3.zero, new Vector3(-90, 0, 0), new Vector3(0, 0, -90),
                    new Vector3(0, 0, 90), new Vector3(90, 0, 0), new Vector3(180, 0, 0) };
                for (int i = 0; i < 6; ++i)
                    sides[i] = new Side { eulerAngles = angles[i], soFaceResult = i == 5 ? (SOFaceResult)odd : usual };
                data.diceRotationInfos = sides;
                data.itemAlias = "dice_heal";
                data.useRequireBoard = false;
                die.diceData = data;
                void Stub(Type type, string method, string prefix) => probe.Patch(AccessTools.DeclaredMethod(type, method),
                    prefix: new HarmonyMethod(typeof(DiceProbe), prefix) { priority = Priority.Last });
                Stub(typeof(AnalyticsManager), "SendDiceResult", nameof(Report));
                Stub(typeof(SOFaceResultHeal), "SrvExecuteEffect", nameof(Effect));
                Stub(typeof(SOFaceResultCocoon), "SrvExecuteEffect", nameof(Effect));
                Stub(typeof(SOToolEffect), "SrvExecuteTweenWithTag", nameof(Skip));
                Stub(typeof(NetworkBehaviour), "SendRPCInternal", nameof(Capture));
                Stub(typeof(DiceTool), "SrvCanExecuteDicePostThrowEffect", nameof(Accept));

                void Begin()
                {
                    _reportedHit = true;
                    _effects = 0;
                    _effect = null;
                    _rpcIndex = -1;
                    die.SrvBeginThrow(new Il2CppSystem.Nullable<Vector3>(Vector3.zero));
                }
                root.transform.rotation = Quaternion.Euler(angles[5]);
                var rotation = root.transform.rotation;
                check(die.SrvExecuteDicePostThrowEffect(null, 5) && _effect == odd && _rpcIndex == 5,
                    "Mimic and automatic rolls keep the physical face");
                check(Harmony.HasAnyPatches("invokyr.mods.henrystoybox.dice"), "Dice hooks loaded");
                Begin();
                NetworkServer.active = false;
                check(die.CliGetFaceResultByDiceRotationIndex(5) == odd, "Guest reads the stock physical face");
                NetworkServer.active = true;
                data.itemAlias = "lightcursedbomb";
                check(die.SrvExecuteDicePostThrowEffect(null, 5) && _effect == odd && _rpcIndex == 5,
                    "Special inverted die excluded");
                Begin();
                data.itemAlias = "dice_heal";
                sides[4].soFaceResult = odd;
                check(die.SrvExecuteDicePostThrowEffect(null, 5) && _effect == odd && _rpcIndex == 5,
                    "Four plus two layout excluded");
                Begin();
                sides[4].soFaceResult = usual;
                check(die.SrvExecuteDicePostThrowEffect(null, 4) && _effects == 1 && _effect == usual,
                    "Post-feedback settlement applies the common effect, count " + _effects);
                check(_rpcIndex == 0 && die.CliGetFaceResultByDiceRotationIndex(_rpcIndex) == usual,
                    "Stock RPC carries a compatible face index, received " + _rpcIndex);
                check(root.transform.rotation == rotation && sides[5].soFaceResult == odd && !die.SrvExecuteOnHit && !_reportedHit,
                    "No rotation, asset edit or fabricated hit");
                Begin();
                root.transform.rotation = Quaternion.Euler(angles[3]);
                check(die.SrvExecuteDicePostThrowEffect(null, 5) && _effects == 1 && _effect == usual &&
                    _rpcIndex == 3, "Ordinary face after a nudge keeps its own index");
                Begin();
                die.UserCode_CmdHandleMonsterEntityCollision__Vector3(angles[5]);
                check(die.SrvExecuteOnHit && _reportedHit && _effects == 1 && _effect == usual && _rpcIndex == 0,
                    "Stock collision command resolves the corrected face once");
                for (int index = 0; index < 6; ++index)
                {
                    Begin();
                    for (int j = 0; j < 6; ++j) sides[j].soFaceResult = index == j ? (SOFaceResult)odd : usual;
                    root.transform.rotation = Quaternion.Euler(angles[index]);
                    check(die.SrvExecuteDicePostThrowEffect(null, index) && _effects == 1 && _effect == usual &&
                        !_reportedHit && _rpcIndex == (index == 0 ? 1 : 0), "Odd result at index " + index);
                }
                Begin();
                die.SrvCancelThrow();
                check(!die.SrvExecuteDicePostThrowEffect(null, 5) && _effects == 0 && _rpcIndex == -1 &&
                    !die.SrvExecuteOnHit, "Cancelled throw produces no effect");
                foreach (var face in new SOFaceResult[] { idol, teleport })
                {
                    Begin();
                    data.itemAlias = face == idol ? "dice_idol" : "dice_tp";
                    for (int i = 0; i < 5; ++i) sides[i].soFaceResult = face;
                    die.UserCode_CmdHandleMonsterEntityCollision__Vector3(angles[5]);
                    check(die.hitCollider && !die.SrvExecuteOnHit && die.SrvThrowPending && _rpcIndex == -1,
                        data.itemAlias + " defers a corrected impact to ordinary settlement");
                }
            }
            finally
            {
                NetworkServer.active = true;
                probe.UnpatchSelf();
                GameEventManager.Instance = previous;
                Object.Destroy(root);
                Object.Destroy(data);
                Object.Destroy(usual);
                Object.Destroy(odd);
                Object.Destroy(idol);
                Object.Destroy(teleport);
            }
        }
    }

    internal static class TableProbe
    {
        private static GameObject _spawned;
        private static bool Capture(GameObject __0)
        {
            _spawned = __0;
            return false;
        }

        public static void Run(Action<bool, string> check)
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the table probe only in the isolated batch player.");
            check(Harmony.HasAnyPatches("invokyr.mods.henrystoybox.table"), "Table hooks installed");
            var probe = new Harmony("local.clockqa.table");
            var originalLookup = SOItemLookup._instance;
            var originalGame = GameEventManager._instance;
            var originalDrops = ItemDropManager._instance;
            var random = UnityEngine.Random.state;
            var root = new GameObject("Inactive table");
            var prefab = new GameObject("Inactive numbered die");
            root.SetActive(false);
            prefab.SetActive(false);
            var assets = new System.Collections.Generic.List<ScriptableObject>();
            T Create<T>() where T : ScriptableObject
            {
                var asset = ScriptableObject.CreateInstance(Il2CppType.Of<T>()).Cast<T>();
                assets.Add(asset);
                return asset;
            }

            try
            {
                // Stop at Mirror's spawn boundary, including the inlined Spawn path.
                foreach (string method in new[] { "Spawn", "SpawnObject" })
                    probe.Patch(AccessTools.DeclaredMethod(typeof(NetworkServer), method),
                        prefix: new HarmonyMethod(typeof(TableProbe), nameof(Capture)));
                prefab.AddComponent<NetworkIdentity>();
                prefab.AddComponent<BoxCollider>();
                prefab.AddComponent<DiceTool>();
                var storage = root.AddComponent<DangerToolStorage>();
                var board = Create<BoardConfiguration>();
                board.difficulty = BoardConfiguration.EBoardDifficulty.Difficulty1;
                GameEventManager._instance = root.AddComponent<GameEventManager>();
                GameEventManager._instance.boardConfigurationData = board;
                ItemDropManager._instance = root.AddComponent<ItemDropManager>();
                var lookup = Create<SOItemLookup>();
                lookup.diceTools = new List<SODiceTool>();
                lookup.scoreTools = new List<SOScoreTool>();
                SOItemLookup._instance = lookup;

                SODiceTool Die(string alias, ulong id, bool blessed, bool cursed = false)
                {
                    var die = Create<SODiceTool>();
                    die.itemAlias = alias;
                    die.id = id;
                    die.prefab = prefab;
                    die.useMode = SOTool.UseMode.Throw;
                    die.useRequireBoard = die.useRequireHitBoard = true;
                    die.unequippedScale = 1;
                    die.diceValueOverride = 50;
                    var sides = new Sides(6);
                    for (int i = 1; i <= 6; ++i)
                    {
                        var side = new Side { faceResult = i.ToString() };
                        if (blessed && i >= 4 || cursed && i <= 3)
                        {
                            var effect = Create<SOFaceResultCellEffect>();
                            effect.digitResult = i;
                            effect.alterationSubType = blessed ? EAlterationSubType.BLESSING : EAlterationSubType.CURSE;
                            side.soFaceResult = effect;
                        }
                        else
                        {
                            var number = Create<SOFaceResultNumbered>();
                            number.digitResult = i;
                            side.soFaceResult = number;
                        }
                        sides[i - 1] = side;
                    }
                    die.diceRotationInfos = sides;
                    lookup.diceTools.Add(die);
                    return die;
                }

                var normal = Die("normal16", 16725954817612911367UL, false);
                var cursed = Die("cursed16", 1972590856637602775UL, false, true);
                var blessed = Die("blessed16", 2218398795956115711UL, true);
                var set = new DiceSetData { difficulty = board.Difficulty, dices = new List<SODiceTool>() };
                set.dices.Add(normal);
                var entry = new DiceSetEntry { idolThreshold = 7, diceSetData = new List<DiceSetData>() };
                entry.diceSetData.Add(set);
                var pool = set.dices.Cast<IList<SODiceTool>>();
                check(SODiceTool.RollFromSpawnPool(pool) == normal, "Non-table roll keeps the original die");
                storage.SrvSpawnToolAtAnchor(root.transform, entry);
                check(_spawned && _spawned != prefab && storage._storedDangerTools.Count == 1,
                    "Native table handed a distinct die to Mirror");
                var result = _spawned.GetComponent<DiceTool>();
                check(result.DiceData == blessed, "Table selected the three-blessing variant");
                check(result.FromDanger && result.Cost == 7 && result.SpawnEffects.shouldBeLocked &&
                    storage._storedDangerTools[_spawned] == 7, "Native table kept the idol cost and lock");
                var writer = new NetworkWriter();
                SODiceSerializer.Write(writer, result.DiceData);
                check(NetworkReaderExtensions.ReadULong(new NetworkReader(writer.ToArraySegment())) == blessed.Id &&
                    SODiceSerializer.Read(new NetworkReader(writer.ToArraySegment())) == blessed,
                    "Stock dice serializer round-trips the blessed item ID");
                check(set.dices.Count == 1 && set.dices[0] == normal && SODiceTool.RollFromSpawnPool(pool) == normal,
                    "Authored pool and subsequent non-table rolls stay unchanged");
                Object.Destroy(_spawned);
                _spawned = null;
                set.dices[0] = cursed;
                NoBlessingProbe.Run(check, () =>
                {
                    storage.SrvSpawnToolAtAnchor(root.transform, entry);
                    var adjusted = _spawned.GetComponent<DiceTool>();
                    check(adjusted.DiceData == blessed && set.dices[0] == cursed,
                        "A board with No Blessing still draws the adjusted die before neutralizing it");
                    return adjusted;
                });
            }
            finally
            {
                probe.UnpatchSelf();
                SOItemLookup._instance = originalLookup;
                GameEventManager._instance = originalGame;
                ItemDropManager._instance = originalDrops;
                UnityEngine.Random.state = random;
                if (_spawned) Object.Destroy(_spawned);
                _spawned = null;
                Object.Destroy(root);
                Object.Destroy(prefab);
                foreach (var asset in assets) Object.Destroy(asset);
            }
        }
    }

    internal static class NoBlessingProbe
    {
        private static IntPtr _queued;
        private static bool Capture(CheatTool __0, bool __2)
        {
            _queued = __2 ? __0.Pointer : IntPtr.Zero;
            return false;
        }

        public static void Run(Action<bool, string> check, Func<DiceTool> spawn)
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the house rule probe only in the isolated batch player.");
            var oldRules = HouseRuleManager._instance;
            var oldBoard = BoardGameManager._instance;
            var probe = new Harmony("local.clockqa.noblessing");
            var root = new GameObject("Inactive house rule test");
            root.SetActive(false);
            var rule = ScriptableObject.CreateInstance(Il2CppType.Of<HouseRuleNoBlessing>()).Cast<HouseRuleNoBlessing>();
            try
            {
                var rules = root.AddComponent<HouseRuleManager>();
                HouseRuleManager._instance = rules;
                rules.houseRules = new Il2CppSystem.Collections.Generic.List<HouseRule>();
                rules.houseRules.Add(rule);
                rules._activeRulesIds = new SyncHashSet<string>();
                rules.ActiveRulesIds.Add(rule.Id);
                check(rules.IsRuleActive(Il2CppType.Of<HouseRuleNoBlessing>()), "Native No Blessing rule active");

                var die = spawn();
                var board = root.AddComponent<BoardGameManager>();
                BoardGameManager._instance = board;
                board.boardGameState = EBoardGameState.Playable;
                board._BoardToolSequencer_k__BackingField = root.AddComponent<BoardToolSequencer>();
                // Observe the end of the actual ApplyPhoenixDownToAllPlayers -> SrvTryEnqueueCheatTool path.
                probe.Patch(AccessTools.DeclaredMethod(typeof(BoardToolSequencer), "SrvEnqueueCheatTool"),
                    prefix: new HarmonyMethod(typeof(NoBlessingProbe), nameof(Capture)));
                var face = die.DiceData.diceRotationInfos[5].soFaceResult.Cast<SOFaceResultCellEffect>();
                die.HitBoard = true;
                _queued = IntPtr.Zero;
                check(face.IsBlessing && face.DigitResult == 6 && face.SrvExecuteEffect(die, null) &&
                    _queued == die.Pointer, "No Blessing resolved the adjusted six as an instant numbered face");
            }
            finally
            {
                probe.UnpatchSelf();
                BoardGameManager._instance = oldBoard;
                HouseRuleManager._instance = oldRules;
                Object.Destroy(rule);
                Object.Destroy(root);
            }
        }
    }
}
