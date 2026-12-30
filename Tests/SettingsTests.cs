using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Invokyr.Mods.Tests
{
    internal static class SettingsTests
    {
        private static int _checks;

        private static void Check(bool success, string scenario)
        {
            if (!success) throw new InvalidOperationException(scenario);
            ++_checks;
        }

        private static readonly string[] ReviveKeys = { "ReviveDice", "HealDice", "AutoReviveDice", "Mirror", "EndOfRound", "PhoenixDown" };

        private static bool Setting(string line) => line.Length != 0 && line[0] is not ('#' or ';');

        private static void CheckGuide(string path, string[] defaults, Action<string> parse)
        {
            string[] sections = { "Difficulty", "Events", "Lobby", "Items" };
            Check(defaults.Where(line => line.StartsWith("[")).SequenceEqual(sections.Select(name => $"[{name}]")),
                "INI contains exactly the four feature sections");
            var guide = File.ReadLines(path)
                .Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
            int warning = Array.IndexOf(guide, "> [!WARNING]");
            Check(warning >= 0 && warning + 1 < Array.IndexOf(guide, "## Lobby") &&
                guide[warning + 1].Contains("unmodded guests", StringComparison.OrdinalIgnoreCase),
                "README warns about unmodded guests before the settings sections");
            Check(guide.Where(line => line.StartsWith("## ")).SequenceEqual(new[] {
                "## Lobby", "## Difficulty", "## Events", "## Items", "## FAQ", "## More Invokyr Mods"
            }), "Lobby leads the four settings sections, followed by the FAQ and related mods");
            foreach (string name in sections)
            {
                int start = Array.IndexOf(guide, "## " + name) + 1;
                Check(start < guide.Length && guide[start] == "```ini", name + " opens with a fenced INI block");
                int end = Array.IndexOf(guide, "```", start + 1);
                int header = Array.IndexOf(defaults, $"[{name}]");
                int next = Array.FindIndex(defaults, header + 1, line => line.StartsWith("["));
                if (next < 0) next = defaults.Length;
                Check(end > start && guide[(start + 1)..end].Where(Setting).SequenceEqual(defaults[header..next]),
                    name + " example contains all shipped defaults");
                parse(string.Join("\n", guide[(start + 1)..end]));
            }
        }

        // Assign every multiplier a distinct value to catch cross-wired stats, names and aliases.
        private static void CheckControls(string path, string[] lines, Func<DifficultySettings> read)
        {
            string[] stats = { "Speed", "Health", "Damage", "SightRange", "HearingRange" };
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var monsters = new List<string>();
            var events = new List<string>();
            var rules = new List<string>();
            var curses = new List<string>();
            var items = new List<ulong>();
            string section = "";
            for (int i = 0; i < lines.Length; ++i)
            {
                string line = lines[i];
                if (line[0] == '[')
                {
                    section = line;
                    continue;
                }

                int split = line.IndexOf('=');
                Check(split > 0, "Assignment " + line);
                string key = line[..split].Trim();
                string value = line[(split + 1)..].Trim();
                Check(keys.Add(key), "Unique setting " + key);
                if (key.StartsWith("Monster.", StringComparison.Ordinal))
                {
                    Check(section == "[Difficulty]" && value.Split(',').Select(item => item.Trim())
                        .SequenceEqual(stats.Select(stat => stat + ":1")), "Complete default stats for " + key);
                    int first = 2 + monsters.Count * stats.Length;
                    lines[i] = key + " = " + string.Join(", ", stats.Select((stat, n) => $"{stat}:{first + n}"));
                    monsters.Add(key["Monster.".Length..]);
                }
                else if (key.StartsWith("Weight.", StringComparison.Ordinal))
                {
                    Check(section == "[Events]" && value == "1", "Neutral event weight " + key);
                    lines[i] = key + " = " + (200 + events.Count);
                    events.Add(key["Weight.".Length..]);
                }
                else if (key.StartsWith("HouseRuleWeight.", StringComparison.Ordinal))
                {
                    Check(section == "[Difficulty]" && value == "1", "Neutral house rule weight " + key);
                    lines[i] = key + " = " + (400 + rules.Count);
                    rules.Add(key["HouseRuleWeight.".Length..]);
                }
                else if (key.StartsWith("CurseWeight.", StringComparison.Ordinal))
                {
                    Check(section == "[Difficulty]" && value == "1", "Neutral curse weight " + key);
                    lines[i] = key + " = " + (500 + curses.Count);
                    curses.Add(key["CurseWeight.".Length..]);
                }
                else if (ItemDraw.Ids.TryGetValue(key, out ulong id))
                {
                    Check(section == "[Items]" && value == "1" && !items.Contains(id), "Neutral, unique item " + key);
                    lines[i] = key + " = " + (300 + items.Count);
                    items.Add(id);
                }
                else if (key.StartsWith("ReviveHealth.", StringComparison.Ordinal))
                {
                    int index = Array.IndexOf(ReviveKeys, key["ReviveHealth.".Length..]);
                    Check(section == "[Difficulty]" && index >= 0 && value == "0", "Default revival health " + key);
                    lines[i] = key + " = " + (index + 1);
                }
                else
                {
                    lines[i] = key + " = " + (key switch
                    {
                        "AlwaysOldClock" or "LobbyToggle" or "SaveBeforeEventDraw" or "SkipEventIntro" => "true",
                        "Local" => "false",
                        "DefaultLobbyType" => "Private",
                        "DisableMonsterSpawns" or "RemoveNegativeFaces" => "true",
                        "RewindCost" => "12.5%",
                        "HealthLossMultiplier" => "0.875",
                        "StaminaLossMultiplier" => "1.125",
                        "FallDamageMultiplier" => "0.375",
                        "HealDiceMultiplier" => "1.875",
                        "DiceDropThreshold" => "25",
                        "ShopPriceMultiplier" => "0.625",
                        "ScoreMultiplier" => "2.5",
                        "HouseRuleBudgetMultiplier" => "1.5",
                        "BlessedFaceAdjustment" => "+6",
                        "CursedFaceAdjustment" => "-6",
                        "ResumeIntervalMultiplier" => "0.5",
                        "RespawnDelayMultiplier" => "2",
                        "MonsterSpawnDelayMultiplier" => "1.75",
                        "MaxResumedEventsPerExpedition" => "3",
                        "ResumeProbabilityMultiplier" => "0.25",
                        "DiceSpawnMultiplier" => "0.75",
                        "IdolSpawnMultiplier" => "1.25",
                        _ => throw new InvalidOperationException("Unknown default " + key)
                    });
                }
            }

            Check(events.Count == 43 && monsters.Count == 27 && items.Count == 47 && items.Count == ItemDraw.Ids.Count &&
                rules.Count == 19 && rules.Count == DifficultySettings.HouseRuleNames.Count && curses.Count == 3 &&
                keys.Count == 43 + 27 + 6 + 23 + 3 + 47 + 19 + 3, "Shipped controls");
            File.WriteAllLines(path, lines);
            var settings = read();
            Check(!settings.Local && settings.DefaultLobbyType == "private", "Private works with Local hidden");
            Check(settings.AlwaysOldClock && settings.LobbyToggle && settings.SaveBeforeEventDraw && settings.SkipEventIntro &&
                settings.Percent == 12.5m && settings.DisableMonsterSpawns && settings.RemoveNegativeFaces, "Independent options in the shipped file");
            Check(settings.ResumeIntervalMultiplier == .5f && settings.RespawnDelayMultiplier == 2f, "Independent timers");
            Check(settings.HealthLossMultiplier == .875f && settings.StaminaLossMultiplier == 1.125f,
                "Independent player health and stamina loss factors");
            Check(settings.HealDiceMultiplier == 1.875f && settings.DiceDropThreshold == 25,
                "Independent Heal die strength and damage threshold");
            Check(settings.FallDamageMultiplier == .375f && settings.ShopPriceMultiplier == .625f &&
                settings.ScoreMultiplier == 2.5f && settings.HouseRuleBudgetMultiplier == 1.5f, "Independent difficulty factors");
            Check(settings.MonsterSpawnDelayMultiplier == 1.75f && settings.MaxResumedEventsPerExpedition == 3 &&
                settings.ResumeProbabilityMultiplier == .25f && settings.HasResumeChanges, "Independent event pacing");
            Check(settings.HasTableDice && settings.BlessedFaceAdjustment == 6 && settings.CursedFaceAdjustment == -6,
                "Signed table adjustments at both limits");
            Check(settings.HasReviveHealth && settings.ReviveDice == 1 && settings.HealDice == 2 &&
                settings.AutoReviveDice == 3 && settings.Mirror == 4 && settings.EndOfRound == 5 &&
                settings.PhoenixDown == 6, "Six independent revival settings");
            for (int m = 0; m < monsters.Count; ++m)
                for (int s = 0; s < stats.Length; ++s)
                    Check(settings.Monster(monsters[m], stats[s]) == 2 + m * stats.Length + s, monsters[m] + "." + stats[s]);
            for (int i = 0; i < events.Count; ++i)
                Check(settings.Event(events[i]) == 200 + i, "Weight." + events[i]);
            Check(settings.HasRuleWeights && settings.HasCurseWeights, "Both draw overrides enabled");
            for (int i = 0; i < rules.Count; ++i)
                Check(settings.HouseRuleWeight(rules[i]) == 400 + i, "HouseRuleWeight." + rules[i]);
            for (int i = 0; i < curses.Count; ++i)
                Check(settings.CurseWeight(curses[i]) == 500 + i, "CurseWeight." + curses[i]);
            Check(settings.HasItems && settings.DiceSpawnMultiplier == .75f && settings.IdolSpawnMultiplier == 1.25f,
                "Independent expedition count multipliers");
            for (int i = 0; i < items.Count; ++i)
                Check(settings.ItemWeight(items[i]) == 300 + i, "Item " + items[i]);
        }

        private static void Main(string[] args)
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            string root = Path.Combine(AppContext.BaseDirectory, "ini-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(root, "invokyr-henrys-toybox.ini");
            var warnings = new List<string>();
            DifficultySettings Read() => DifficultySettings.Load(path, warnings.Add);
            DifficultySettings Parse(string text, int expectedWarnings = 0)
            {
                warnings.Clear();
                File.WriteAllText(path, text);
                var result = Read();
                Check(warnings.Count == expectedWarnings, $"Expected {expectedWarnings} warnings for {text}, got {string.Join(" | ", warnings)}");
                return result;
            }

            try
            {
                var defaults = Read();
                var template = File.ReadAllText(args[0]).Replace("\r", "");
                Check(File.ReadAllText(path).Replace("\r", "") == template, "New INI matches the release");
                Check(!defaults.LobbyToggle && !defaults.AlwaysOldClock, "New installs leave clock and lobby unchanged");
                Check(defaults.Local && defaults.DefaultLobbyType == "public", "Local offered and Public selected by default");
                File.WriteAllText(path, "");
                defaults = Read();
                Check(!defaults.LobbyToggle && !defaults.AlwaysOldClock, "Empty INI keeps clock and lobby off");
                Check(File.ReadAllText(path).Replace("\r", "") == template, "Empty INI gets the shipped template");
                defaults = Read();
                Check(warnings.Count == 0 && !defaults.LobbyToggle && !defaults.AlwaysOldClock && !defaults.HasItems &&
                    !defaults.SaveBeforeEventDraw && !defaults.SkipEventIntro &&
                    defaults.HealthLossMultiplier == 1f && defaults.StaminaLossMultiplier == 1f &&
                    defaults.FallDamageMultiplier == 1f && defaults.ShopPriceMultiplier == 1f &&
                    defaults.HealDiceMultiplier == 1f && defaults.DiceDropThreshold == 10 &&
                    defaults.HouseRuleBudgetMultiplier == 1f && defaults.ScoreMultiplier == 1f &&
                    !defaults.HasRuleWeights && !defaults.HasCurseWeights &&
                    defaults.MonsterSpawnDelayMultiplier == 1f && !defaults.HasResumeChanges &&
                    !defaults.DisableMonsterSpawns && !defaults.RemoveNegativeFaces && !defaults.HasStats && !defaults.HasWeights &&
                    defaults.FixedCost == 0 && defaults.Percent == 0 && defaults.ResumeIntervalMultiplier == 1f &&
                    defaults.RespawnDelayMultiplier == 1f && !defaults.HasReviveHealth && !defaults.HasTableDice, "Untouched defaults");

                var lines = template.Split('\n').Select(line => line.Trim()).Where(Setting).ToArray();
                int events = Array.IndexOf(lines, "[Events]");
                Check(lines[events + 1] == "SaveBeforeEventDraw = false" && lines[events + 2] == "SkipEventIntro = false",
                    "Event saves and intro skipping are the first Events settings and require opt-in");
                CheckGuide(args[1], lines, block => Parse(block));
                CheckControls(path, lines, Read);
                Check(warnings.Count == 0, "All shipped settings are valid");

                var unreadable = DifficultySettings.Load(root, warnings.Add);
                Check(warnings.Count == 1 && !unreadable.LobbyToggle && !unreadable.AlwaysOldClock,
                    "Unreadable INI leaves clock and lobby off");
                warnings.Clear();
                const string partial = "# Keep my price é\n[difficulty]\nrewindcost = 25%\n[LOBBY]\nLobbyToggle=true\n# LobbyToggle=false";
                File.WriteAllText(path, partial, Encoding.Unicode);
                var original = File.ReadAllBytes(path);
                var settings = Read();
                Check(settings.Percent == 25 && settings.FixedCost == 0 && settings.LobbyToggle && !settings.AlwaysOldClock &&
                    settings.HealthLossMultiplier == 1f && settings.StaminaLossMultiplier == 1f &&
                    Read().LobbyToggle && warnings.Count == 0 && File.ReadAllBytes(path).SequenceEqual(original),
                    "Repeated loads preserve partial configs, opt-ins, comments and encoding");
                const string mixed = "# first\n\n; second\n // third\n [ EvEnTs ] \n WeIgHT.Diver = 0.75 \n";
                settings = Parse(mixed);
                Check(settings.Event("diver") == .75f && settings.Event("DIVER") == .75f,
                    "Accept mixed case, whitespace, comments and invariant decimals");
                foreach (string invalid in new[] { "[Events", "= 2", "Weight.Diver", "Weight.Diver=NaN", "Weight.Diver=2=3" })
                {
                    settings = Parse(mixed + invalid, 1);
                    Check(warnings[0].Contains("line 7."), "Warning identifies the original line for " + invalid);
                }
                settings = Parse("[Events]\nWeight.penguin=2");
                Check(settings.HasWeights && !settings.LobbyToggle && !settings.AlwaysOldClock && !settings.SaveBeforeEventDraw,
                    "An event override leaves clock and lobby off");
                settings = Parse("[Difficulty]\nhOuSeRuleWeight.DARKNESS=0\nCURSEWEIGHT.darkness=0.25");
                Check(settings.HouseRuleWeight("Darkness") == 0 && settings.CurseWeight("Darkness") == .25f &&
                    settings.HouseRuleWeight(null) == 1 && settings.CurseWeight("Unknown") == 1 &&
                    settings.HouseRuleBudgetMultiplier == 1 && !settings.HasWeights, "Separate case-insensitive draw weights");
                settings = Parse("[Difficulty]\nHouseRuleWeight.SharedLife=0\nHouseRuleWeight.sharedlife=1\n" +
                    "CurseWeight.NearDeath=3\nCurseWeight.NearDeath=1");
                Check(!settings.HasRuleWeights && !settings.HasCurseWeights, "A final neutral weight restores both draws");
                settings = Parse("[Difficulty]\nHouseRuleWeight.Unknown=2\nCurseWeight.Vanishing=2\n" +
                    "HouseRuleWeight.PoisonResume=-1\nCurseWeight.SharedLife=NaN", 4);
                Check(!settings.HasRuleWeights && !settings.HasCurseWeights, "Invalid names and weights have no effect");
                foreach (string invalid in new[] { "HouseRuleWeight.Unknown=2", "CurseWeight.Darkness=Infinity" })
                {
                    settings = Parse("[Difficulty]\nHouseRuleWeight.Darkness=0\n" + invalid, 1);
                    Check(warnings[0].Contains(invalid.Split('=')[0]) && settings.HouseRuleWeight("Darkness") == 0 &&
                        !settings.HasCurseWeights, "Name the bad draw weight and keep its neighbour for " + invalid);
                }
                settings = Parse("[Events]\nSaveBeforeEventDraw=maybe\nSkipEventIntro=maybe", 2);
                Check(!settings.SaveBeforeEventDraw && !settings.SkipEventIntro, "Invalid event switches are disabled");
                settings = Parse("[Events]\nSkipEventIntro=TRUE");
                Check(settings.SkipEventIntro && !settings.SaveBeforeEventDraw, "Skip the intro without enabling event saves");
                settings = Parse("[Events]\nSaveBeforeEventDraw=true\nSkipEventIntro=false");
                Check(settings.SaveBeforeEventDraw && !settings.SkipEventIntro, "Keep the intro independently of event saves");
                settings = Parse("[Events]\nWeight.Hunter = 1");
                Check(!settings.SaveBeforeEventDraw && !settings.SkipEventIntro, "Omitted event switches stay off");
                foreach (string key in new[] { "SaveBeforeEventDraw", "SkipEventIntro" })
                {
                    Parse("[Events]\n" + key + " = bad", 1);
                    Check(warnings[0].Contains(key), "Warning names " + key);
                }
                settings = Parse("[Difficulty]\nAlwaysOldClock=true");
                Check(settings.AlwaysOldClock && !settings.LobbyToggle, "Clock can be enabled independently");
                const string obsolete = "[Features]\nAlwaysOldClock=true\nLobbyToggle=true\n[GameOver]\nCost=500\n" +
                    "[EventWeights]\nhunter=0\nmimic=0\n[Monster.Penguin]\nSpeed=2\nDamage=3\n[Unknown]\nRewindCost=25%";
                settings = Parse(obsolete, 5);
                Check(!settings.AlwaysOldClock && !settings.LobbyToggle && settings.FixedCost == 0 && settings.Percent == 0 &&
                    !settings.HasWeights && !settings.HasStats && File.ReadAllText(path) == obsolete,
                    "Unknown sections each warn once and leave the file untouched");
                settings = Parse("[Difficulty]\nLobbyToggle=false\nWeight.hunter=0\n[Events]\nMonster.Hunter=Speed:3\n" +
                    "[Lobby]\nRewindCost=5\n[Other]\nLobbyToggle=true\n[Lobby]\nLobbyToggle=false", 5);
                Check(!settings.LobbyToggle && settings.FixedCost == 0 && !settings.HasWeights && !settings.HasStats,
                    "Ignore misplaced keys and resume parsing after an unknown header");
                settings = Parse("[Difficulty]\nAlwaysOldClock=false\n[Lobby]\nLobbyToggle=false\nLobbyToggle=TRUE");
                Check(!settings.AlwaysOldClock && settings.LobbyToggle, "Lobby only and last value wins");
                Check(settings.Local && settings.DefaultLobbyType == "public", "Omitted lobby preferences keep Public selected and Local available");
                settings = Parse("[Lobby]\nDefaultLobbyType = lOcAl");
                Check(settings.DefaultLobbyType == "local", "Local preference ignores case");
                settings = Parse("[Lobby]\nDefaultLobbyType=Local\nLocal=false");
                Check(!settings.Local && settings.DefaultLobbyType == "public", "Hidden Local falls back to Public regardless of key order");
                settings = Parse("[Lobby]\nDefaultLobbyType=Private\nDefaultLobbyType=Friends", 1);
                Check(settings.DefaultLobbyType == "public" && warnings[0].Contains("DefaultLobbyType"),
                    "Invalid preference warns and selects Public");
                settings = Parse("[Lobby]\nLocal=false\nLobbyToggle=true");
                Check(!settings.Local && settings.LobbyToggle, "Disable Local independently of mid-run joins");
                settings = Parse("[Lobby]\nLocal=TRUE");
                Check(settings.Local && !settings.LobbyToggle, "Enable only Local");
                settings = Parse("[Lobby]\nLobbyToggle=false\n[Difficulty]\nAlwaysOldClock=false\nRemoveNegativeFaces=true");
                Check(!settings.AlwaysOldClock && !settings.LobbyToggle && settings.RemoveNegativeFaces, "Difficulty alone");
                settings = Parse("[Lobby]\nLobbyToggle=maybe\n[Difficulty]\nAlwaysOldClock=?\nTypo=true", 3);
                Check(!settings.LobbyToggle && !settings.AlwaysOldClock, "Invalid switches leave normal game rules in place");

                settings = Parse("[difficulty]\nBlessedFaceAdjustment=-2\nblessedfaceadjustment=3\n" +
                    "# BlessedFaceAdjustment=0\n; CursedFaceAdjustment=-1");
                Check(settings.HasTableDice && settings.BlessedFaceAdjustment == 3 && settings.CursedFaceAdjustment == 0,
                    "Last uncommented table setting wins");
                settings = Parse("[Difficulty]\nBlessedFaceAdjustment=1\nBlessedFaceAdjustment=+7\nCursedFaceAdjustment=+2", 1);
                Check(settings.HasTableDice && settings.BlessedFaceAdjustment == 0 && settings.CursedFaceAdjustment == 2,
                    "Invalid final adjustment resets only that face type");
                settings = Parse("[Difficulty]\nCursedFaceAdjustment=-7\nBlessedFaceAdjustment=0.5\nCursedFaceAdjustment=bad", 3);
                Check(!settings.HasTableDice, "Reject out-of-range and fractional table settings");
                foreach (string key in ReviveKeys)
                {
                    settings = Parse($"[difficulty]\nrevivehealth.{key.ToLowerInvariant()} = 25\n# ReviveHealth.{key} = 0");
                    Check(settings.HasReviveHealth, "Independent opt-in for " + key);
                }
                settings = Parse("[Difficulty]\nReviveHealth.Mirror=25\nREVIVEHEALTH.MIRROR=0\n; ReviveHealth.AutoReviveDice=15");
                Check(!settings.HasReviveHealth, "Zero restores the original behavior");
                settings = Parse("[difficulty]\nhealthlossmultiplier=0\nSTAMINALOSSMULTIPLIER=0\n# HealthLossMultiplier=1");
                Check(settings.HealthLossMultiplier == 0f && settings.StaminaLossMultiplier == 0f &&
                    settings.FallDamageMultiplier == 1f && settings.HealDiceMultiplier == 1f && !settings.HasReviveHealth,
                    "Zero loss factors leave fall, healing and revival settings independent");
                settings = Parse("[Events]\nHealthLossMultiplier=0\nStaminaLossMultiplier=2", 2);
                Check(settings.HealthLossMultiplier == 1f && settings.StaminaLossMultiplier == 1f,
                    "Player loss factors belong under Difficulty");
                settings = Parse("[difficulty]\nhealdicemultiplier=0.5\nDiceDropThreshold=25\nReviveHealth.HealDice=31");
                Check(settings.HasReviveHealth && settings.HealDice == 31 && settings.HealDiceMultiplier == .5f &&
                    settings.DiceDropThreshold == 25, "Changing healing leaves corpse HP independent");
                settings = Parse("[Difficulty]\nHealDiceMultiplier=0\nDiceDropThreshold=0\n# DiceDropThreshold=99");
                Check(!settings.HasReviveHealth && settings.HealDiceMultiplier == 0 && settings.DiceDropThreshold == 0,
                    "Zero healing and zero threshold are valid");
                foreach (string value in new[] { "-1", "2.5", "2147483648", "one", "" })
                {
                    settings = Parse("[Difficulty]\nDiceDropThreshold=0\nDiceDropThreshold=" + value, 1);
                    Check(settings.DiceDropThreshold == 10, "Invalid final threshold restores the game setting");
                }
                foreach (string value in new[] { "-1", "NaN", "1e999", "0,5" })
                {
                    settings = Parse("[Difficulty]\nHealthLossMultiplier=0\nStaminaLossMultiplier=0.25\nHealthLossMultiplier=" + value, 1);
                    Check(settings.HealthLossMultiplier == 1f && settings.StaminaLossMultiplier == .25f,
                        "Invalid final health loss factor resets only health loss");
                    settings = Parse("[Difficulty]\nHealthLossMultiplier=2\nStaminaLossMultiplier=0\nStaminaLossMultiplier=" + value, 1);
                    Check(settings.HealthLossMultiplier == 2f && settings.StaminaLossMultiplier == 1f,
                        "Invalid final stamina loss factor resets only stamina loss");
                    settings = Parse("[Difficulty]\nHealDiceMultiplier=0\nHealDiceMultiplier=" + value, 1);
                    Check(settings.HealDiceMultiplier == 1f, "Invalid final Heal multiplier keeps normal healing");
                }
                settings = Parse("[Events]\nDiceDropThreshold=1\nHealDiceMultiplier=3", 2);
                Check(settings.HealDiceMultiplier == 1f && settings.DiceDropThreshold == 10,
                    "Both options belong under Difficulty");
                settings = Parse("[Difficulty]\nReviveHealth.ReviveDice=30\nrevivehealth.revivedice=-1\nReviveHealth.HealDice=0.5\n" +
                    "ReviveHealth.AutoReviveDice=7\nReviveHealth.Mirror=2147483648\nReviveHealth.EndOfRound=\n" +
                    "ReviveHealth.PhoenixDown=25%\nReviveHealth.Unknown=10", 6);
                Check(settings.ReviveDice == 0 && settings.HealDice == 0 && settings.AutoReviveDice == 7 &&
                    settings.Mirror == 0 && settings.EndOfRound == 0 && settings.PhoenixDown == 0, "Invalid HP resets only that scenario");
                Check(DifficultySettings.ClampReviveHealth(0, 100) == 0 &&
                    DifficultySettings.ClampReviveHealth(75, 120) == 75 &&
                    DifficultySettings.ClampReviveHealth(int.MaxValue, 65) == 65 &&
                    DifficultySettings.ClampReviveHealth(50, 0) == 0, "Cap HP against the current player's maximum");
                Check(Parse("[difficulty]\nremovenegativefaces = TRUE\n# RemoveNegativeFaces = false").RemoveNegativeFaces,
                    "Enable only the player dice rule");
                Check(!Parse("[Difficulty]\nRemoveNegativeFaces=true\nRemoveNegativeFaces=invalid", 1).RemoveNegativeFaces,
                    "Invalid final dice setting disables the rule");

                settings = Parse("[Difficulty]\nRewindCost=500\nDisableMonsterSpawns=TRUE\n" +
                    "monster.PenGUin = Health:1.5, Speed:2, Damage:0, SightRange:0.25, HearingRange:3\n" +
                    "Monster.Hunter=Speed:1.25\n[events]\nWeight.Hunter=0\nweight.mimic=0.1\n# Weight.penguin=0");
                Check(settings.FixedCost == 500 && settings.Percent == 0 && settings.DisableMonsterSpawns, "Independent options");
                Check(settings.Event("hunter") == 0 && settings.Event("MIMIC") == .1f && settings.Event("penguin") == 1f &&
                    settings.Event("new_event") == 1f && settings.Event(null) == 1f, "Alias matching and missing weights");
                Check(settings.Monster("penguin", "speed") == 2 && settings.Monster("Hunter", "Speed") == 1.25f &&
                    settings.Monster("penguin", "Damage") == 0 && settings.Monster("hunter", "Damage") == 1 &&
                    settings.Monster("new", "Speed") == 1f, "Monster and stat isolation");
                settings = Parse("[Difficulty]\nMonster.Penguin=Health:2,Damage:3\nMONSTER.PENGUIN=Speed:4,speed:5\n" +
                    "; Monster.Penguin=Speed:1\nMonster.Future=Damage:2\n[Events]\nWeight.future=0.25");
                Check(settings.Monster("Penguin", "Health") == 1 && settings.Monster("Penguin", "Damage") == 1 &&
                    settings.Monster("Penguin", "Speed") == 5, "Last row replaces the profile and last stat in the row wins");
                Check(settings.Monster("Future", "Damage") == 2 && settings.Event("Future") == .25f,
                    "Allow additional monster and event aliases");
                settings = Parse("[Difficulty]\nMonster.Hunter=Health:2,Speed:NaN,Damage:1e999,Typo:5,HearingRange:0.25", 3);
                Check(settings.Monster("Hunter", "Speed") == 1 && settings.Monster("Hunter", "Damage") == 1 &&
                    settings.Monster("Hunter", "Typo") == 1 && settings.Monster("Hunter", "Health") == 2 &&
                    settings.Monster("Hunter", "HearingRange") == .25f, "Invalid stats leave valid neighbours active");
                settings = Parse("[Difficulty]\nRewindCost=105%\nDisableMonsterSpawns=maybe\nMonster.Hunter=Speed:-1\n" +
                    "[Events]\nWeight.hunter=Infinity\nWeight.bees=-1\nWeight.spider=0,5", 6);
                Check(!settings.DisableMonsterSpawns && !settings.HasStats && !settings.HasWeights &&
                    settings.FixedCost == 0 && settings.Percent == 0, "Malformed settings fall back independently");
                settings = Parse("[Difficulty]\nRewindCost=12.5%\nMonster.Hunter=Speed:0.2\nMonster.Hunter=Speed:1\n" +
                    "[Events]\nWeight.hunter=0\nWeight.HUNTER=1");
                Check(settings.Percent == 12.5m && !settings.HasStats && !settings.HasWeights, "Final settings are neutral");
                settings = Parse("[events]\nresumeintervalmultiplier = 0.5\nRespawnDelayMultiplier = 2");
                Check(settings.ResumeIntervalMultiplier == .5f && settings.RespawnDelayMultiplier == 2f, "Independent timers");
                settings = Parse("[Events]\nResumeIntervalMultiplier=0\nRespawnDelayMultiplier=0");
                Check(settings.ResumeIntervalMultiplier == 0f && settings.RespawnDelayMultiplier == 0f,
                    "Resume attempts and death respawns can both be disabled");
                settings = Parse("[Events]\nResumeIntervalMultiplier=-1\nRespawnDelayMultiplier=NaN", 2);
                Check(settings.ResumeIntervalMultiplier == 1f && settings.RespawnDelayMultiplier == 1f,
                    "Invalid timers retain standard waits");
                foreach (string value in new[] { "-2", "2.5", "2147483648", "one", "" })
                {
                    settings = Parse("[Events]\nMaxResumedEventsPerExpedition=1\nMaxResumedEventsPerExpedition=" + value, 1);
                    Check(!settings.HasResumeChanges, "Invalid final cap keeps the native limit");
                }
                settings = Parse("[Events]\nMaxResumedEventsPerExpedition=0");
                Check(settings.HasResumeChanges && settings.MaxResumedEventsPerExpedition == 0, "Cap alone disables returns");
                settings = Parse("[Events]\nResumeProbabilityMultiplier=0\nMaxResumedEventsPerExpedition=-1");
                Check(settings.HasResumeChanges && settings.ResumeProbabilityMultiplier == 0 &&
                    settings.MaxResumedEventsPerExpedition == -1, "Zero probability keeps native crossover limit");
                settings = Parse("[Difficulty]\nShopPriceMultiplier=NaN\nScoreMultiplier=101\nHouseRuleBudgetMultiplier=-1\n" +
                    "FallDamageMultiplier=1e999\n[Events]\nMonsterSpawnDelayMultiplier=-0.1\nResumeProbabilityMultiplier=Infinity", 6);
                Check(!settings.HasResumeChanges && settings.ShopPriceMultiplier == 1 && settings.ScoreMultiplier == 1 &&
                    settings.FallDamageMultiplier == 1 && settings.HouseRuleBudgetMultiplier == 1 &&
                    settings.MonsterSpawnDelayMultiplier == 1, "Invalid multipliers keep game defaults");
                settings = Parse("[Difficulty]\nScoreMultiplier=100\nShopPriceMultiplier=0\nFallDamageMultiplier=0\n" +
                    "HouseRuleBudgetMultiplier=0\n[Events]\nMonsterSpawnDelayMultiplier=0");
                Check(settings.ScoreMultiplier == 100 && settings.ShopPriceMultiplier == 0 && settings.FallDamageMultiplier == 0 &&
                    settings.HouseRuleBudgetMultiplier == 0 && settings.MonsterSpawnDelayMultiplier == 0 &&
                    !settings.HasResumeChanges, "Zero factors and upper score limit");
                Check(DifficultySettings.ScaleAmount(125, .5f) == 63 && DifficultySettings.ScaleAmount(1, .49f) == 0 &&
                    DifficultySettings.ScaleAmount(17, 0) == 0 && DifficultySettings.ScaleAmount(125, 2) == 250,
                    "Whole values round half up");
                Check(DifficultySettings.ScaleAmount(500, float.MaxValue) == int.MaxValue &&
                    DifficultySettings.ScaleAmount(0, float.MaxValue) == 0 &&
                    DifficultySettings.ScaleAmount(16777217, 1f) == 16777217, "Integer safety and neutral precision");

                Check(WeightDraw.EffectiveWeight(2, true, 0.25f) == 2.5 &&
                      WeightDraw.EffectiveWeight(2, false, 0.25f) == .5, "Extra weight after native weighting");
                Check(WeightDraw.PickIndex(Array.Empty<double>(), .3) == -1 &&
                      WeightDraw.PickIndex(new double[] { 0, 0 }, 0) == -1, "Empty and all-zero fallbacks");
                var weights = new double[] { 0, 1, 0, 3, 0 };
                Check(WeightDraw.PickIndex(weights, 0) == 1 && WeightDraw.PickIndex(weights, .25) == 3 &&
                      WeightDraw.PickIndex(weights, 1) == 3, "Endpoints and disabled events");
                Check(Enumerable.Range(0, 1000).Count(i => WeightDraw.PickIndex(weights, i / 1000d) == 3) == 750,
                    "3:1 ratio");
                RuleTests.Run(Check);
                TableTests.Run(Check);
                ItemTests.Run(Check, Parse);
                CheckpointTests.Run(Check);
                Console.WriteLine($"PASS {_checks} settings, gameplay, guide and checkpoint checks.");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }
    }
}
