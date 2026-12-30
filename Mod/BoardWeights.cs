using System;
using System.Runtime.InteropServices;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP.Hook;
using EnhancedEditor;
using HarmonyLib;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Runtime;
using Il2CppSystem.Collections.Generic;
using Mirror;
using Settings;
using User;
using _000_Game.Boards;
using _200_Dev.BoardGameLogic.Curse;
using _200_Dev.Database.HouseRule;
using RuleList = Il2CppSystem.Collections.Generic.List<_200_Dev.Database.HouseRule.HouseRule>;
using Rng = Il2CppSystem.Random;
using Solo = Il2CppSystem.Nullable<bool>;

namespace Invokyr.Mods
{
    internal static class BoardWeights
    {
        private static ManualLogSource _log;
        private static bool _rulesFailed, _cursesFailed;

        // On Win64 IL2CPP passes bool? by value. Harmony's generated adapter expects a pointer.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr Generate(IntPtr manager, IntPtr board, IntPtr random, ushort solo, IntPtr used, IntPtr method);
        private static readonly Generate Weighted = GenerateRules;
        private static Generate _native;
        private static INativeDetour _hook;
        internal static bool RulesInstalled => _hook != null;

        internal static void InstallRules(ManualLogSource log)
        {
            _log = log;
            try
            {
                var target = AccessTools.DeclaredMethod(typeof(HouseRuleManager),
                    nameof(HouseRuleManager.SrvGenerateHouseRulesByBoardConfig),
                    new[] { typeof(BoardConfiguration), typeof(Rng), typeof(Solo), typeof(HashSet<string>) });
                if (target?.ReturnType != typeof(RuleList) || target.IsStatic) throw new MissingMethodException("House rule draw");
                uint align = 0;
                if (IntPtr.Size != 8 || IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<Solo>.NativeClassPtr, ref align) != 2 ||
                    Marshal.ReadInt16(IL2CPP.il2cpp_object_unbox(new Solo(false).Pointer)) != 1)
                    throw new NotSupportedException("Unexpected optional bool layout.");
                var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(target);
                var info = (IntPtr)field.GetValue(null);
                if (info == IntPtr.Zero || Marshal.ReadIntPtr(info) == IntPtr.Zero) throw new MissingMethodException(target.Name);
                _hook = INativeDetour.CreateAndApply(Marshal.ReadIntPtr(info), Weighted, out _native);
                log.LogInfo("Host house rule weights active.");
            }
            catch (Exception ex)
            {
                _rulesFailed = true;
                log.LogWarning("House rule weights unavailable. " + ex);
            }
        }

        internal static void UninstallRules()
        {
            _hook?.Dispose();
            _hook = null;
            _rulesFailed = false;
        }

        internal static void InstallCurses(Harmony harmony, ManualLogSource log)
        {
            _log = log;
            _cursesFailed = false;
            var target = AccessTools.DeclaredMethod(typeof(CurseManager), nameof(CurseManager.TryGetRandomAlterationType),
                new[] { typeof(EAlterationType).MakeByRefType() });
            if (target?.ReturnType != typeof(bool)) throw new MissingMethodException("Random curse draw");
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(BoardWeights), nameof(Curses)));
            log.LogInfo("Host curse weights active.");
        }

        // Request the reference type. The IL2CPP out Tag wrapper mistakes the numeric ID for a pointer.
        internal static bool TryTag(string name, out Tag tag)
        {
            tag = TagDatabase.Database.GetTag(name, out TagData data) ? new Tag(data.ID) : null;
            return tag is not null;
        }

        private static bool SoloFilter(bool? solo, out Tag tag)
        {
            tag = default;
            bool alone = solo ?? (UserInstancesManager.Instance?.Count == 1);
            return alone && TryTag("no_solo", out tag);
        }

        private static bool Curses(CurseManager __instance, ref EAlterationType __0, ref bool __result)
        {
            var settings = HenrysToybox.Current;
            if (_cursesFailed || !settings.HasCurseWeights || !NetworkServer.active) return true;
            try
            {
                var pool = __instance.AlterationTypesInfo;
                int count = pool.Count;
                bool solo = SoloFilter(null, out var tag);
                Span<double> weights = count <= 128 ? stackalloc double[count] : new double[count];
                float min = float.MaxValue, max = 0;
                for (int i = 0; i < count; ++i)
                {
                    var entry = pool[i];
                    weights[i] = 0;
                    if (entry.excludeFromDicePool || solo && entry._tags?.Contains(tag) == true) continue;
                    float weight = settings.CurseWeight(Enum.GetName(entry.alterationType));
                    weights[i] = weight;
                    min = Math.Min(min, weight);
                    max = Math.Max(max, weight);
                }
                if (max > 0 && min == max) return true;
                int pick = max == 0 ? -1 : WeightDraw.PickIndex(weights, UnityEngine.Random.value);
                __0 = pick < 0 ? default : pool[pick].alterationType;
                __result = pick >= 0;
                return false;
            }
            catch (Exception ex)
            {
                _cursesFailed = true;
                _log.LogWarning("Using native curse draws. " + ex);
                return true;
            }
        }

        private static IntPtr GenerateRules(IntPtr manager, IntPtr board, IntPtr random, ushort solo, IntPtr used, IntPtr method)
        {
            try
            {
                var settings = HenrysToybox.Current;
                if (!_rulesFailed && settings.HasRuleWeights && NetworkServer.active)
                {
                    var result = Draw(settings, Il2CppObjectPool.Get<HouseRuleManager>(manager),
                        Il2CppObjectPool.Get<BoardConfiguration>(board), Il2CppObjectPool.Get<Rng>(random),
                        (solo & 255) == 0 ? null : solo > 255, Il2CppObjectPool.Get<HashSet<string>>(used));
                    if (result != null) return result.Pointer;
                }
            }
            catch (Exception ex)
            {
                _rulesFailed = true;
                _log.LogWarning("Using native house rule draws. " + ex);
            }
            return _native(manager, board, random, solo, used, method);
        }

        private static RuleList Draw(DifficultySettings settings, HouseRuleManager manager, BoardConfiguration board,
            Rng random, bool? soloOverride, HashSet<string> used)
        {
            int round = HouseRuleManager.CurrentRound;
            int budget = manager.GetHouseRuleTargetSum(round);
            if (budget <= 0) return null;
            var mode = GameplaySettings.I;
            bool fit = mode != null && mode.houseRuleSelectionMode == GameplaySettings.EHouseRuleSelectionMode.BestFitFiveRules;
            int slots = fit ? 5 : manager.roundSettings.GetHouseRuleMaxCount(round);
            if (slots <= 0) return null;
            int rank = HouseRuleManager.CurrentEndlessRank;
            bool solo = SoloFilter(soloOverride, out var tag);
            var catalog = manager.HouseRules;
            var biome = board.biome;
            bool checkRepeats = used != null && used.Count != 0;
            int count = catalog.Count;
            Span<RuleChoice> pool = count <= 128 ? stackalloc RuleChoice[count] : new RuleChoice[count];
            pool.Clear();
            float min = float.MaxValue, max = 0;
            for (int i = 0; i < count; ++i)
            {
                var rule = catalog[i];
                int cost = (int)rule.RuleDifficulty;
                if (!rule.IsCatalogRule || cost > budget || !rule.IsAvailableAtEndlessRank(rank) ||
                    !rule.CompatibleWithBiome(biome) || solo && rule._tags?.Contains(tag) == true) continue;
                DifficultySettings.HouseRuleNames.TryGetValue(rule.debugName ?? "", out string name);
                float weight = settings.HouseRuleWeight(name);
                min = Math.Min(min, weight);
                max = Math.Max(max, weight);
                pool[i] = new RuleChoice
                {
                    Weight = weight, Cost = cost, Mystery = name == "MysteryBoard",
                    Repeat = checkRepeats && used.Contains(rule.Id)
                };
            }
            if (max > 0 && min == max) return null;
            RuleChoice.LimitMystery(pool);
            if (max == 0) return new RuleList();
            if (fit) return BestFit(manager, catalog, pool, budget, random);
            var chosen = new RuleList();
            Span<double> weights = count <= 128 ? stackalloc double[count] : new double[count];
            for (int later = slots - 1; later >= 0 && budget > 0; --later)
            {
                if (!RuleChoice.Prepare(pool, weights, budget, later)) continue;
                int index = WeightDraw.PickIndex(weights, Roll(random));
                chosen.Add(catalog[index]);
                budget -= pool[index].Cost;
                pool[index].Weight = 0;
            }
            return chosen;
        }

        private static double Roll(Rng random) => random != null ? random.NextDouble() : UnityEngine.Random.value;

        // Give the game's combination search a weighted ordering for its tie breaks.
        private static RuleList BestFit(HouseRuleManager manager, RuleList catalog, ReadOnlySpan<RuleChoice> pool,
            int budget, Rng random)
        {
            var ordered = new RuleList();
            var repeats = new HashSet<HouseRule>();
            Span<double> weights = pool.Length <= 128 ? stackalloc double[pool.Length] : new double[pool.Length];
            int remaining = 0;
            for (int i = 0; i < pool.Length; ++i)
                if ((weights[i] = pool[i].Weight) > 0) ++remaining;
            while (remaining-- > 0)
            {
                int index = WeightDraw.PickIndex(weights, Roll(random));
                weights[index] = 0;
                var rule = catalog[index];
                ordered.Add(rule);
                if (pool[index].Repeat) repeats.Add(rule);
            }
            var result = new RuleList();
            int total = 0, duplicates = int.MaxValue;
            manager.SrvSelectHouseRulesBestFit(ordered, 0, budget, 5, new RuleList(), 0, repeats, 0,
                ref result, ref total, ref duplicates);
            return result;
        }
    }
}
