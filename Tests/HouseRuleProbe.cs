using System;
using EnhancedEditor;
using EnvironmentElements;
using Il2CppInterop.Runtime;
using Il2CppSystem.Collections.Generic;
using Mirror;
using Settings;
using UnityEngine;
using _000_Game.Boards;
using _200_Dev.Database.HouseRule;
using Mode = Settings.GameplaySettings.EHouseRuleSelectionMode;
using Object = UnityEngine.Object;

namespace Invokyr.Mods.Tests
{
    internal static class HouseRuleProbe
    {
        internal static void Run(Action<bool, string> check)
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the house rule probe only in the isolated batch player.");

            var oldGame = GameEventManager._instance;
            var oldZone = ZoneManager._instance;
            var oldDatabase = TagDatabase.database;
            var oldSettings = GameplaySettings.instance;
            var random = UnityEngine.Random.state;
            var root = new GameObject("Inactive house rule draw probe");
            root.SetActive(false);
            T Create<T>() where T : ScriptableObject => ScriptableObject.CreateInstance(Il2CppType.Of<T>()).Cast<T>();
            var settings = Create<GameplaySettings>();
            var rounds = Create<RoundSettings>();
            var board = Create<BoardConfiguration>();
            var tags = Create<TagDatabase>();
            var holder = Create<TagHolder>();
            var pool = new List<HouseRule>();
            try
            {
                var identity = root.AddComponent<NetworkIdentity>();
                identity.isServer = true;
                GameEventManager._instance = root.AddComponent<GameEventManager>();
                var rules = root.AddComponent<HouseRuleManager>();
                rules.netIdentity = GameEventManager._instance.netIdentity = identity;
                GameplaySettings.instance = settings;
                settings.houseRuleSelectionMode = Mode.StepwiseRandom;
                rules.roundSettings = rounds;
                rounds.houseRuleTargetSum = AnimationCurve.Constant(0f, 1f, 2f);
                rounds.houseRuleMaxCount = AnimationCurve.Constant(0f, 1f, 1f);
                rules.houseRules = pool;
                HouseRule Add<T>(string name, int cost = 2) where T : HouseRule
                {
                    var rule = Create<T>();
                    pool.Add(rule);
                    rule.debugName = name;
                    rule.ruleDescription = new I2.Loc.LocalizedString { mTerm = name };
                    rule.ruleDifficulty = (HouseRule.EHouseRuleDifficulty)cost;
                    rule.excludedBiomes = new List<ShaderBiomeSelector.BiomeChoice>();
                    return rule;
                }
                var rng = new Il2CppSystem.Random(1324);
                var expected = new Il2CppSystem.Random(1324);
                var solo = new Il2CppSystem.Nullable<bool>(false);
                List<HouseRule> Draw(HashSet<string> used = null) =>
                    rules.SrvGenerateHouseRulesByBoardConfig(board, rng, solo, used);

                var disabled = Add<HouseRuleNoBlessing>("noblessing", 4);
                Add<HouseRuleResume>("blizzard");
                check(Draw().Count == 0, "Disabled house rules leave an empty draw");
                var mirror = Add<HouseRuleBrokenMirror>("brokenmirror");
                var lights = Add<HouseRuleDimLights>("dimlights");
                bool exact = true;
                for (int i = 0; i < 32; ++i)
                {
                    var draw = Draw();
                    var pick = expected.NextDouble() < .75 ? mirror : lights;
                    exact &= draw.Count == 1 && draw[0] == pick;
                }
                check(exact, "Seeded 3 to 1 draw uses a single roll and the empty draw consumes none");
                var used = new HashSet<string>();
                used.Add(mirror.Id);
                var fresh = Draw(used);
                check(fresh.Count == 1 && fresh[0] == lights, "Fresh offers take priority over a higher repeat weight");

                var poison = Add<HouseRuleResume>("poison");
                bool Enabled(HouseRule rule) => rule == mirror || rule == lights || rule == poison;
                foreach (var mode in new[] { Mode.StepwiseRandom, Mode.BestFitFiveRules })
                {
                    settings.houseRuleSelectionMode = mode;
                    rounds.houseRuleMaxCount = AnimationCurve.Constant(0f, 1f, mode == Mode.StepwiseRandom ? 3f : 1f);
                    var draw = Draw();
                    check(draw.Count == 2 && draw[0] != draw[1] && Enabled(draw[0]) && Enabled(draw[1]),
                        mode + " spends the scaled budget of four on two distinct enabled rules");
                }

                var zone = root.AddComponent<ZoneManager>();
                zone.netIdentity = identity;
                ZoneManager.Instance = zone;
                zone._gameModeType = ZoneManager.EGameModeType.Endless;
                settings.houseRuleSelectionMode = Mode.StepwiseRandom;
                rounds.houseRuleMaxCount = AnimationCurve.Constant(0f, 1f, 2f);
                var forcedSolo = new Il2CppSystem.Nullable<bool>(true);
                var unspecified = new Il2CppSystem.Nullable<bool>();
                TagDatabase.database = tags;
                tags.defaultHolder = holder;
                holder.Tags = new[] { new TagData(23, "no_solo", Color.white) };
                tags.holders = new[] { holder };
                tags.tags = holder.Tags;
                check(BoardWeights.TryTag("no_solo", out Tag tag) && tag.ID == 23, "Solo tag available");
                CurseProbe.Run(check, tag);
                mirror._tags = new TagGroup();
                mirror._tags.AddTag(tag);
                check(mirror._tags.Contains(tag), "Solo restriction attached");
                lights.minEndlessRank = 100;
                var ids = rules.SrvGenerateHouseRuleIdsByBoardConfig(board, null, forcedSolo, null);
                check(ids.Count == 1 && ids.Contains(poison.Id), "Solo and rank gates on the replicated offer IDs");
                ids = rules.SrvGenerateHouseRuleIdsByBoardConfig(board, null, unspecified, null);
                check(ids.Count == 2 && ids.Contains(poison.Id) && ids.Contains(mirror.Id),
                    "Unspecified solo flag and an unseeded offer");
                rules.houseRules = new List<HouseRule>();
                rules.houseRules.Add(mirror);
                var uniform = Draw();
                check(uniform.Count == 1 && uniform[0] == mirror, "Equal positive weights use the native draw");
                rules.houseRules = pool;
                NetworkServer.active = identity.isServer = false;
                check(rules.GetHouseRuleTargetSum(0) == 2 && pool.Count == 5 &&
                    rules.GetHouseRuleById(disabled.Id) == disabled && rules.GetHouseRuleById(mirror.Id) == mirror,
                    "Guest resolves stock rule IDs, including locally disabled rules, with its native budget");
            }
            finally
            {
                NetworkServer.active = true;
                GameplaySettings.instance = oldSettings;
                GameEventManager._instance = oldGame;
                ZoneManager._instance = oldZone;
                TagDatabase.database = oldDatabase;
                Object.Destroy(holder);
                Object.Destroy(tags);
                UnityEngine.Random.state = random;
                for (int i = 0; i < pool.Count; ++i) Object.Destroy(pool[i]);
                Object.Destroy(board);
                Object.Destroy(rounds);
                Object.Destroy(settings);
                Object.Destroy(root);
            }
        }
    }
}
