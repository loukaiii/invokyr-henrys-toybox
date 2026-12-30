using System;
using _000_Game.Boards;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppSystem.Collections.Generic;
using Items;
using Mirror;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Invokyr.Mods.Tests
{
    internal static class ItemProbe
    {
        private const string Owner = "invokyr.mods.henrystoybox.items";
        private static Action<ItemSet> _inspect;
        private static Exception _failure;
        private static GameObject _spawned;

        private static bool CaptureSpawn(GameObject __0)
        {
            _spawned = __0;
            return false;
        }

        // Stop at the transport boundary. Feed each native initial state to a fresh
        // component on the client path using Mirror's own generated readers.
        private static void RoundTrip(Action<bool, string> check, SOTool tool, bool dice, int index)
        {
            var manager = ItemDropManager._instance;
            var prefab = new GameObject("Inactive expedition item");
            prefab.SetActive(false);
            try
            {
                prefab.AddComponent<NetworkIdentity>();
                prefab.AddComponent<BoxCollider>();
                if (dice) prefab.AddComponent<DiceTool>();
                else prefab.AddComponent<ScoreTool>();
                tool.prefab = prefab;
                tool.havePivotOnCenter = false;
                tool.unequippedScale = 1;
                var location = manager.cachedItemDropPoints[index];
                var item = manager.SrvSpawnItem(tool, location, null, new Il2CppSystem.Nullable<int>(155), 0);
                check(_spawned != null && item != null && item.gameObject == _spawned && _spawned != prefab &&
                    item.ItemDropPoint == location && item.ItemDropPointIndex == index, "Native item at stock drop index " + index);
                // Inactive fixtures skip NetworkIdentity.Awake and the real transport.
                item.netIdentity = _spawned.GetComponent<NetworkIdentity>();
                item.netIdentity.isServer = true;
                var target = prefab.GetComponent<Item>();
                target.netIdentity = prefab.GetComponent<NetworkIdentity>();
                target.netIdentity.isClient = true;
                var writer = new NetworkWriter();
                if (dice) item.Cast<DiceTool>().SerializeSyncVars(writer, true);
                else item.Cast<ScoreTool>().SerializeSyncVars(writer, true);
                var reader = new NetworkReader(writer.ToArraySegment());
                NetworkServer.active = false;
                if (dice)
                {
                    var guest = prefab.GetComponent<DiceTool>();
                    guest.DeserializeSyncVars(reader, true);
                    check(guest.DiceData == tool && guest.ItemDropPointIndex == index && reader.Remaining == 0,
                        "Stock reader resolves the weighted die and drop point");
                }
                else
                {
                    var guest = prefab.GetComponent<ScoreTool>();
                    guest.DeserializeSyncVars(reader, true);
                    check(guest.CurrentValue == 155 && guest.ItemDropPointIndex == index && reader.Remaining == 0,
                        "Stock reader resolves the idol score and drop point");
                }
            }
            finally
            {
                NetworkServer.active = true;
                if (_spawned != null) Object.Destroy(_spawned);
                _spawned = null;
                Object.Destroy(prefab);
            }
        }

        // Inspect before the mod releases its temporary set. Never enter world generation.
        private static bool Capture(ItemSet __1)
        {
            try { _inspect(__1); }
            catch (Exception ex) { _failure = ex; }
            return false;
        }

        private static int Copies(List<SOTool> pool, SOTool tool)
        {
            int count = 0;
            for (int i = 0; i < pool.Count; ++i)
                if (pool[i] == tool) ++count;
            return count;
        }

        public static void Run(Action<bool, string> check, bool disabled)
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the item probe only in the isolated batch player.");
            check(Harmony.HasAnyPatches(Owner), "Item hooks installed");
            var probe = new Harmony("local.clockqa.items");
            var originalGame = GameEventManager._instance;
            var originalDrops = ItemDropManager._instance;
            var originalLookup = SOItemLookup._instance;
            var root = new GameObject("Inactive item spawn probe");
            root.SetActive(false);
            var assets = new System.Collections.Generic.List<ScriptableObject>();
            T Create<T>() where T : ScriptableObject
            {
                var asset = ScriptableObject.CreateInstance(Il2CppType.Of<T>()).Cast<T>();
                assets.Add(asset);
                return asset;
            }
            T Tool<T>(string alias, ulong id) where T : SOTool
            {
                var tool = Create<T>();
                tool.itemAlias = alias;
                tool.id = id;
                return tool;
            }

            try
            {
                probe.Patch(AccessTools.DeclaredMethod(typeof(ItemDropManager), nameof(ItemDropManager.SrvSpawnItemsForData)),
                    prefix: new HarmonyMethod(typeof(ItemProbe), nameof(Capture)) { priority = Priority.Last, after = new[] { Owner } });
                var board = Create<BoardConfiguration>();
                board.difficulty = BoardConfiguration.EBoardDifficulty.Difficulty1;
                GameEventManager._instance = root.AddComponent<GameEventManager>();
                GameEventManager._instance.boardConfigurationData = board;
                ItemDropManager._instance = root.AddComponent<ItemDropManager>();
                var ice = Tool<SODiceTool>("ice", 15423619519501489380UL);
                var heal = Tool<SODiceTool>("dice_heal", 10078250632034383530UL);
                var freeze = Tool<SODiceTool>("dice_freeze", 7083697207254741933UL);
                var fire = Tool<SODiceTool>("dice_fire", 5831980656201572488UL);
                var camera = Tool<SOScoreTool>("tr_camera", 16161024687220126744UL);
                var lightning = Tool<SOScoreTool>("tr_lightning", 6217483385191454636UL);
                var topDown = Tool<SOScoreTool>("tr_topdown", 12618633846180207415UL);
                var heavy = Tool<SOScoreTool>("tr_heavy", 13539466722732671913UL);
                var key = Tool<SOKeyTool>("k_corridor", 6169393931065853123UL);
                var set = Create<ItemSet>();
                set.spawnItems = new List<ItemSetEntry>();
                void Add(int count, params SOTool[] tools)
                {
                    var row = new ItemSetEntry { items = new List<SOTool>(), spawnCountAtMinDifficulty = count,
                        spawnCountAtMaxDifficulty = count + 1 };
                    foreach (var tool in tools) row.items.Add(tool);
                    set.spawnItems.Add(row);
                }
                Add(4, heal, freeze, fire);
                Add(4, camera, lightning, heavy, topDown);
                Add(1, heal);
                Add(3, ice);
                Add(2, key);
                set.bonusItems = new List<SOTool>();
                foreach (var tool in new SOTool[] { heal, freeze, fire, camera, lightning, heavy, topDown }) set.bonusItems.Add(tool);

                int calls = 0;
                SOTool pickedDie = null, pickedIdol = null;
                _inspect = effective =>
                {
                    ++calls;
                    if (!NetworkServer.active)
                    {
                        check(effective == set, "Client receives the original set");
                        return;
                    }
                    var rows = effective.spawnItems;
                    if (disabled)
                    {
                        check(rows.Count == 1 && rows[0].items.Count == 1 && rows[0].items[0] == key &&
                            effective.bonusItems.Count == 0, "Zero counts remove both categories and preserve the key");
                        return;
                    }
                    pickedDie = rows[2].items[0];
                    pickedIdol = rows[1].items[0];
                    check(effective != set && rows.Count == 5 && rows[0].ResolveSpawnCount(1) == 8 &&
                        rows[1].ResolveSpawnCount(1) == 2, "Host scales dice and idol counts at board difficulty one");
                    check(rows[2].ResolveSpawnCount(1) == 4 && rows[3].ResolveSpawnCount(1) == 6 &&
                        rows[2].items[0] == heal && rows[3].items[0] == ice, "Single Heal combines count and weight, ice doubles");
                    check(rows[4].ResolveSpawnCount(1) == 2 && rows[4].items.Count == 1 && rows[4].items[0] == key,
                        "Unrelated tools are unchanged");
                    foreach (var pool in new[] { rows[0].items, effective.bonusItems })
                        check(Copies(pool, fire) > 0 && Copies(pool, heal) == 2 * Copies(pool, fire) && Copies(pool, freeze) == 0,
                            "Heal to Fire odds 2:1, Freeze excluded");
                    foreach (var pool in new[] { rows[1].items, effective.bonusItems })
                    {
                        check(Copies(pool, heavy) > 0 && Copies(pool, camera) == 3 * Copies(pool, heavy) && Copies(pool, lightning) == 0,
                            "Camera to Heavy odds 3:1, Lightning excluded");
                        check(Copies(pool, topDown) == 2 * Copies(pool, heavy), "TopDown to Heavy odds 2:1");
                    }
                };
                for (int pass = 1; pass <= 3; ++pass)
                {
                    NetworkServer.active = pass != 3;
                    ItemDropManager._instance.SrvSpawnItemsForData(123, set, null, null, false);
                    if (_failure != null) throw _failure;
                    var rows = set.spawnItems;
                    check(calls == pass && rows.Count == 5 && rows[0].ResolveSpawnCount(1) == 4 &&
                        rows[1].ResolveSpawnCount(1) == 4 && rows[2].ResolveSpawnCount(1) == 1 &&
                        rows[3].ResolveSpawnCount(1) == 3 && rows[0].items.Count == 3 && rows[0].items[1] == freeze &&
                        rows[1].items.Count == 4 && rows[1].items[1] == lightning && rows[1].items[3] == topDown &&
                        set.bonusItems.Count == 7 && set.bonusItems[6] == topDown &&
                        set.bonusItems[1] == freeze && set.bonusItems[4] == lightning, "Authored set intact after pass " + pass);
                }
                if (disabled) return;
                NetworkServer.active = true;
                foreach (string method in new[] { "Spawn", "SpawnObject" })
                    probe.Patch(AccessTools.DeclaredMethod(typeof(NetworkServer), method),
                        prefix: new HarmonyMethod(typeof(ItemProbe), nameof(CaptureSpawn)));
                var lookup = Create<SOItemLookup>();
                lookup.diceTools = new List<SODiceTool>();
                lookup.diceTools.Add(heal);
                lookup.scoreTools = new List<SOScoreTool>();
                lookup.scoreTools.Add(camera);
                SOItemLookup._instance = lookup;
                var points = new List<ItemDropPoint>();
                for (int i = 0; i < 3; i++) points.Add(root.AddComponent<ItemDropPoint>());
                ItemDropManager._instance.cachedItemDropPoints = points;
                RoundTrip(check, pickedDie, true, 1);
                RoundTrip(check, pickedIdol, false, 2);
            }
            finally
            {
                NetworkServer.active = true;
                _inspect = null;
                _failure = null;
                probe.UnpatchSelf();
                GameEventManager._instance = originalGame;
                ItemDropManager._instance = originalDrops;
                SOItemLookup._instance = originalLookup;
                Object.Destroy(root);
                foreach (var asset in assets) Object.Destroy(asset);
            }
        }
    }
}
