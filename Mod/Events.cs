using System;
using System.Reflection;
using BepInEx.Logging;
using EnhancedEditor;
using Entities.Monster;
using HarmonyLib;
using Mirror;
using _000_Game.Boards;
using _200_Dev.Database.HouseRule;
using _200_Dev.Expedition;
using _200_Dev.FlowLogic;
using _200_Dev.Game_Master;
using _200_Dev.UI.Networking;
using static Invokyr.Mods.HenrysToybox;
using EventPool = Il2CppSystem.Collections.Generic.List<GameEventData>;
using Preset = ResumeSettingsData.EResumeSettingsPreset;
using PresetSettings = ResumeSettingsData.FResumeSettings;

namespace Invokyr.Mods
{
    internal static class EventIntro
    {
        private static bool _skip;

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(EventIntro), name);
            var change = Require(typeof(GameEventManager), nameof(GameEventManager.OnCurrentGameEventDataIdAndSeedChangedSync),
                false, typeof(void), typeof(long), typeof(long));
            var ui = typeof(UIManager);
            harmony.Patch(Require(ui, nameof(UIManager.CliNarrateSequencedManyByTerm), false, typeof(void), typeof(string)),
                prefix: Hook(nameof(KeepPresentation)));
            harmony.Patch(Require(ui, nameof(UIManager.CliNarrateSequencedSingleByLoc), false, typeof(void),
                typeof(string), typeof(Il2CppSystem.Action)), prefix: Hook(nameof(KeepLine)));
            harmony.Patch(Require(ui, nameof(UIManager.CliNarrateSequenced), false, typeof(void),
                typeof(TextsBank.TextWrapper), typeof(Il2CppSystem.Action), typeof(bool), typeof(bool)), prefix: Hook(nameof(KeepLine)));
            harmony.Patch(Require(typeof(Flow), nameof(Flow.AppendInterval), true, typeof(void), typeof(float)),
                prefix: Hook(nameof(KeepPresentation)));
            harmony.Patch(change, prefix: Hook(nameof(Enter)), finalizer: Hook(nameof(Exit)));
        }

        // Only omit presentation while this client builds the intro. The game still owns
        // the queued gameplay callbacks and the notification that this player is ready.
        private static void Enter(out bool __state)
        {
            __state = _skip;
            _skip = Current.SkipEventIntro;
        }

        private static void Exit(bool __state) => _skip = __state;
        private static bool KeepPresentation() => !_skip;
        private static bool KeepLine(Il2CppSystem.Action __1) => !_skip || __1 != null;
    }

    internal static class EventWeights
    {
        private static ManualLogSource _log;
        private static bool _failed;
        private static bool _warnedEmpty;

        internal static void Install(Harmony harmony, ManualLogSource log)
        {
            // This is the final draw between stock eligibility checks and SrvAddRunWideSeenEvent.
            // Forced events, replays and last cells bypass it. Leave all asset data untouched.
            const string method = nameof(BoardConfiguration.SelectGameEventForBiome);
            var target = typeof(BoardConfiguration).GetMethod(method, BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.ExactBinding, null, new[] { typeof(EventPool) }, null);
            if (target == null || target.ReturnType != typeof(GameEventData))
                throw new MissingMethodException(typeof(BoardConfiguration).FullName, method);

            _log = log;
            _failed = false;
            _warnedEmpty = false;
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(EventWeights), nameof(Select)));
            log.LogInfo("Host event weight multipliers active.");
        }

        private static bool Select(BoardConfiguration __instance, EventPool __0, ref GameEventData __result)
        {
            var settings = HenrysToybox.Current;
            if (_failed || !settings.HasWeights || !NetworkServer.active) return true;
            try
            {
                int count = __0?.Count ?? 0;
                if (count == 0) return true;
                Span<double> weights = count <= 128 ? stackalloc double[count] : new double[count];
                bool uniform = true;
                for (int i = 0; i < count; ++i)
                {
                    var item = __0[i];
                    if (item == null) return true;
                    string alias = item.GameEventAlias;
                    float factor = string.IsNullOrEmpty(alias) ? 1f : settings.Event(alias);
                    weights[i] = float.IsFinite(factor) && factor >= 0f ? factor : 1f;
                    uniform &= weights[i] == weights[0];
                }

                if (uniform)
                {
                    if (weights[0] == 0 && !_warnedEmpty)
                    {
                        _warnedEmpty = true;
                        _log.LogWarning("All eligible event weights are zero. Using the game's draw for such pools.");
                    }
                    return true;
                }

                string biome = Enum.GetName(__instance.biome);
                Tag tag = default;
                bool tagged = (biome is "Vanilla_UnToggle" or "Frozen" or "Jungle" or "Desert" or "Abyss" or "Ash")
                    && BoardWeights.TryTag(biome, out tag);
                for (int i = 0; i < count; ++i)
                {
                    var item = __0[i];
                    bool boosted = tagged && item.SelectionBoostingBiomeTags?.Contains(tag) == true;
                    weights[i] = WeightDraw.EffectiveWeight(item.SelectionWeight, boosted, (float)weights[i]);
                }

                int index = WeightDraw.PickIndex(weights, UnityEngine.Random.value);
                if (index < 0) return true;
                __result = __0[index];
                return false;
            }
            catch (Exception error)
            {
                _failed = true;
                _log.LogWarning("Event multipliers disabled. Using the game's event selection. " + error);
                return true;
            }
        }
    }

    internal static class Timers
    {
        internal static void InstallSpawnDelay(Harmony harmony, ManualLogSource log, float multiplier)
        {
            const string name = "GetSpawnMultiplier";
            // The release player inlines GameEventManager's wrapper at the spawn site.
            var method = AccessTools.DeclaredMethod(typeof(RoundSettings), name, new[] { typeof(int) });
            if (method == null || method.IsStatic || method.ReturnType != typeof(float))
                throw new MissingMethodException(nameof(RoundSettings), name);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(Timers), nameof(ScaleSpawnDelay)));
            log.LogInfo("Host monster spawn wait multiplier = " + multiplier);
        }

        // The host applies this factor to both ends of the delay range once per spawn.
        // Immediate spawns and the distance-based acceleration loop keep their normal behavior.
        private static void ScaleSpawnDelay(ref float __result)
        {
            var settings = Current;
            if (!settings.DisableMonsterSpawns && settings.MonsterSpawnDelayMultiplier != 1f && NetworkServer.active)
                __result = ScaleWait(__result, settings.MonsterSpawnDelayMultiplier);
        }

        internal static void InstallResume(Harmony harmony, ManualLogSource log, DifficultySettings settings)
        {
            var method = AccessTools.DeclaredMethod(typeof(ExpeditionManager), "GetScaledResumeSettings", new[] { typeof(Preset) });
            if (method == null || method.IsStatic || method.ReturnType != typeof(PresetSettings))
                throw new MissingMethodException(nameof(ExpeditionManager), "GetScaledResumeSettings");
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(Timers), nameof(ScaleResume)));
            // The native <= check accepts an exact zero roll, so a zero setting needs its own guard.
            try
            {
                var roll = AccessTools.DeclaredMethod(typeof(ExpeditionManager), "SrvRollResume",
                    new[] { typeof(int), typeof(GameEventData) });
                if (roll == null || roll.IsStatic || roll.ReturnType != typeof(bool))
                    throw new MissingMethodException(nameof(ExpeditionManager), "SrvRollResume");
                harmony.Patch(roll, prefix: new HarmonyMethod(typeof(Timers), nameof(AllowResumeRoll)));
            }
            catch (Exception ex)
            {
                log.LogWarning("Cannot guarantee zero random resumes. Other resume settings remain active. " + ex.Message);
            }
            log.LogInfo("Host resume wait x" + settings.ResumeIntervalMultiplier + ", probability x" +
                settings.ResumeProbabilityMultiplier + ", cap " + settings.MaxResumedEventsPerExpedition);
        }

        private static bool AllowResumeRoll() => Current.ResumeProbabilityMultiplier != 0f || !NetworkServer.active;

        // Both normal and overridden presets return a fresh value copy, after both progression curves.
        // Match the native Never preset's early exit so a zero setting doesn't attempt a resume every frame.
        private static void ScaleResume(ref PresetSettings __result)
        {
            var settings = Current;
            if (!settings.HasResumeChanges || !NetworkServer.active) return;
            float probability = settings.ResumeProbabilityMultiplier;
            if (probability != 1f)
            {
                __result.baseResumeProbability = Math.Clamp(__result.baseResumeProbability * probability, 0f, 1f);
                __result.additiveResumeProbability = Math.Clamp(__result.additiveResumeProbability * probability, 0f, 1f);
            }
            float interval = settings.ResumeIntervalMultiplier;
            int cap = settings.MaxResumedEventsPerExpedition;
            if (interval == 0f || cap == 0)
            {
                __result.maxEventsPerExpedition = 0;
                return;
            }
            if (cap > 0)
                __result.maxEventsPerExpedition = Math.Min(__result.maxEventsPerExpedition, cap);
            if (interval == 1f) return;
            __result.firstIntervalSeconds = ScaleWait(__result.firstIntervalSeconds, interval);
            __result.resumeIntervalSeconds = ScaleWait(__result.resumeIntervalSeconds, interval);
        }

        internal static void InstallRespawn(Harmony harmony, ManualLogSource log, float multiplier)
        {
            const string name = nameof(GameEventManager.SrvTryRegisterRespawn);
            var method = AccessTools.DeclaredMethod(typeof(GameEventManager), name,
                new[] { typeof(MonsterEntity), typeof(int), typeof(int), typeof(float) });
            if (method == null || method.IsStatic || method.ReturnType != typeof(void))
                throw new MissingMethodException(nameof(GameEventManager), name);
            var queue = typeof(GameEventManager).GetProperty("_pendingRespawns");
            var remaining = typeof(GameEventManager.RespawnEntry).GetProperty("Remaining");
            if (queue?.GetMethod == null ||
                queue.PropertyType != typeof(Il2CppSystem.Collections.Generic.List<GameEventManager.RespawnEntry>) ||
                remaining?.PropertyType != typeof(float) || !remaining.CanRead || !remaining.CanWrite)
                throw new MissingMemberException("Unexpected death respawn queue layout.");
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(Timers), nameof(BeforeRegistration)),
                postfix: new HarmonyMethod(typeof(Timers), nameof(AfterRegistration)));
            log.LogInfo("Host monster respawn wait multiplier = " + multiplier);
        }

        // A killed monster is registered once, after its death sequence. The game has already
        // subtracted elapsed time from the delay and set a separate difficulty/curve countdown
        // speed. Only scale a newly appended entry. A rejection or duplicate must change nothing.
        private static bool BeforeRegistration(GameEventManager __instance, out int __state)
        {
            __state = 0;
            var settings = Current;
            if (settings.DisableMonsterSpawns || settings.RespawnDelayMultiplier == 1f || !NetworkServer.active) return true;
            if (settings.RespawnDelayMultiplier == 0f) return false;
            // Store the expected new count. Zero also covers another prefix skipping ours.
            __state = __instance._pendingRespawns.Count + 1;
            return true;
        }

        private static void AfterRegistration(GameEventManager __instance, int __state)
        {
            var settings = Current;
            if (__state == 0 || settings.DisableMonsterSpawns || settings.RespawnDelayMultiplier == 1f || !NetworkServer.active)
                return;
            var queue = __instance._pendingRespawns;
            if (queue.Count != __state) return;
            var entry = queue[__state - 1];
            entry.Remaining = ScaleWait(entry.Remaining, settings.RespawnDelayMultiplier);
        }

        private static float ScaleWait(float seconds, float multiplier)
        {
            float result = seconds * multiplier;
            return float.IsFinite(result) ? result : seconds;
        }
    }
}
