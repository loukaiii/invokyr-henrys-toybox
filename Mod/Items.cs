using System;
using BepInEx.Logging;
using HarmonyLib;
using Il2CppSystem.Collections.Generic;
using Items;
using Mirror;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Invokyr.Mods
{
    internal static class ItemSpawns
    {
        private static ManualLogSource _log;
        private static bool _failed;

        internal static void Install(Harmony harmony, ManualLogSource log)
        {
            var spawn = HenrysToybox.Require(typeof(ItemDropManager), "SrvSpawnItemsForData", false,
                typeof(void), typeof(int), typeof(ItemSet), typeof(List<Collider>), typeof(GameEventData), typeof(bool));
            HenrysToybox.Require(typeof(ItemSetEntry), "ResolveSpawnCount", false, typeof(int), typeof(int));
            _log = log;
            _failed = false;
            harmony.Patch(spawn, prefix: new HarmonyMethod(typeof(ItemSpawns), nameof(Prepare)),
                finalizer: new HarmonyMethod(typeof(ItemSpawns), nameof(Release)));
            log.LogInfo("Host expedition item adjustments enabled.");
        }

        // Only replace the argument to the initial host draw. The zone keeps its original
        // set for later rewards. Unity copies the serialized rows and difficulty overrides
        // but the referenced SOItem assets (including their IDs and prefabs) stay shared.
        private static void Prepare(int __0, ref ItemSet __1, out ItemSet __state)
        {
            __state = null;
            var settings = HenrysToybox.Current;
            if (_failed || !settings.HasItems || !NetworkServer.active || __1 == null) return;
            try
            {
                var game = GameEventManager.Instance;
                var board = game != null ? game.BoardConfigurationData : null;
                if (board == null) return;
                int difficulty = (int)board.Difficulty;
                var random = new System.Random(__0);
                __state = Object.Instantiate((Object)__1).Cast<ItemSet>();
                var rows = __state.spawnItems;
                for (int i = rows.Count - 1; i >= 0; --i)
                {
                    var row = rows[i];
                    var pool = row.items;
                    if (pool == null || pool.Count == 0) continue;
                    double factor = Quantity(pool[0], settings);
                    // A dedicated row has no competing choices. Its weight affects quantity.
                    if (pool.Count == 1 && pool[0] != null) factor *= settings.ItemWeight(pool[0].Id);
                    if (factor != 1)
                    {
                        int count = ItemDraw.Count(row.ResolveSpawnCount(difficulty), factor, random.NextDouble());
                        if (count == 0)
                        {
                            rows.RemoveAt(i);
                            continue;
                        }
                        // Hidden quotas and placement both call ResolveSpawnCount.
                        row.spawnCountAtMinDifficulty = row.spawnCountAtMaxDifficulty = count;
                        row.legacyCount = 0;
                    }
                    if (pool.Count == 1) continue;
                    row.items = Weighted(pool, settings);
                    if (row.items.Count == 0) rows.RemoveAt(i);
                }
                if (__state.bonusItems != null) __state.bonusItems = Weighted(__state.bonusItems, settings);
                __1 = __state;
            }
            catch (Exception error)
            {
                _failed = true;
                _log.LogWarning("Item adjustments disabled for this session. Keeping the original set. " + error);
            }
        }

        private static void Release(ItemSet __state)
        {
            if (__state != null) Object.Destroy(__state);
        }

        private static float Quantity(SOTool tool, DifficultySettings settings)
        {
            if (tool == null) return 1f;
            if (tool.TryCast<SODiceTool>() != null) return settings.DiceSpawnMultiplier;
            if (tool.TryCast<SOScoreTool>() != null) return settings.IdolSpawnMultiplier;
            return 1f;
        }

        private static List<SOTool> Weighted(List<SOTool> pool, DifficultySettings settings)
        {
            int count = pool.Count;
            var weights = new float[count];
            bool changed = false;
            for (int i = 0; i < count; ++i)
            {
                var tool = pool[i];
                weights[i] = tool == null ? 1f : settings.ItemWeight(tool.Id);
                if (Quantity(tool, settings) == 0f) weights[i] = 0f;
                changed |= weights[i] != 1f;
            }
            if (!changed) return pool;

            // Repeat references rather than spawning items ourselves. The native draw
            // still handles eligibility, per-item limits, idol decay and bonus slots.
            var copies = ItemDraw.Tickets(weights);
            var result = new List<SOTool>(count);
            for (int i = 0; i < count; ++i)
            {
                var tool = pool[i];
                for (int j = 0; j < copies[i]; j++) result.Add(tool);
            }
            return result;
        }
    }
}
