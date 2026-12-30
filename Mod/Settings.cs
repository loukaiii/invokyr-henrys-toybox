using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Invokyr.Mods
{
    internal sealed class DifficultySettings
    {
        internal const string ConfigFile = "invokyr-henrys-toybox.ini";
        internal static readonly Dictionary<string, string> HouseRuleNames = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ashes"] = "AshesToAshes", ["blizzard"] = "BlizzardResume", ["brokenmirror"] = "BrokenMirror",
            ["cross"] = "CrossoverResume", ["curseddeath"] = "CursedDeath", ["ralt_dk"] = "Darkness",
            ["dimlights"] = "DimLights", ["homesick"] = "HomesickIdols", ["kidnapping"] = "Kidnapping",
            ["linked"] = "LinkedDestinies", ["mystery"] = "MysteryBoard", ["ralt_nd"] = "NearDeath",
            ["noblessing"] = "NoBlessing", ["poison"] = "PoisonResume", ["ralt_rh"] = "ReducedHeal",
            ["rsecret"] = "SecretEvent", ["ralt_sh"] = "SharedLife", ["twinmobs"] = "TwinMonsters",
            ["vanish"] = "Vanishing"
        };
        private static readonly HashSet<string> RuleNames = new(HouseRuleNames.Values, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _ruleWeights = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _curseWeights = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _weights = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<ulong, float> _itemWeights = new();
        private readonly Dictionary<string, Dictionary<string, float>> _stats = new(StringComparer.OrdinalIgnoreCase);

        internal bool LobbyToggle { get; private set; }
        internal bool Local { get; private set; } = true;
        internal string DefaultLobbyType { get; private set; } = "public";
        internal bool AlwaysOldClock { get; private set; }
        internal int FixedCost { get; private set; }
        internal decimal Percent { get; private set; }
        internal float HealthLossMultiplier { get; private set; } = 1f;
        internal float StaminaLossMultiplier { get; private set; } = 1f;
        internal float FallDamageMultiplier { get; private set; } = 1f;
        internal float HealDiceMultiplier { get; private set; } = 1f;
        internal const int DefaultDiceDropThreshold = 10;
        internal int DiceDropThreshold { get; private set; } = DefaultDiceDropThreshold;
        internal float ShopPriceMultiplier { get; private set; } = 1f;
        internal float ScoreMultiplier { get; private set; } = 1f;
        internal float HouseRuleBudgetMultiplier { get; private set; } = 1f;
        internal bool HasRuleWeights => _ruleWeights.Count != 0;
        internal bool HasCurseWeights => _curseWeights.Count != 0;
        internal float HouseRuleWeight(string name) =>
            name != null && _ruleWeights.TryGetValue(name, out float value) ? value : 1f;
        internal float CurseWeight(string name) =>
            name != null && _curseWeights.TryGetValue(name, out float value) ? value : 1f;
        internal bool DisableMonsterSpawns { get; private set; }
        internal bool RemoveNegativeFaces { get; private set; }
        internal int BlessedFaceAdjustment { get; private set; }
        internal int CursedFaceAdjustment { get; private set; }
        internal bool HasTableDice => BlessedFaceAdjustment != 0 || CursedFaceAdjustment != 0;
        internal int ReviveDice { get; private set; }
        internal int HealDice { get; private set; }
        internal int AutoReviveDice { get; private set; }
        internal int Mirror { get; private set; }
        internal int EndOfRound { get; private set; }
        internal int PhoenixDown { get; private set; }
        internal bool HasReviveHealth => ReviveDice > 0 || HealDice > 0 || AutoReviveDice > 0 ||
                                         Mirror > 0 || EndOfRound > 0 || PhoenixDown > 0;
        internal static int ClampReviveHealth(int configured, int maxHealth) =>
            configured > 0 && maxHealth > 0 ? Math.Min(configured, maxHealth) : 0;
        internal bool SaveBeforeEventDraw { get; private set; }
        internal bool SkipEventIntro { get; private set; }
        internal float MonsterSpawnDelayMultiplier { get; private set; } = 1f;
        internal float ResumeIntervalMultiplier { get; private set; } = 1f;
        internal float ResumeProbabilityMultiplier { get; private set; } = 1f;
        internal int MaxResumedEventsPerExpedition { get; private set; } = -1;
        internal bool HasResumeChanges => ResumeIntervalMultiplier != 1f || ResumeProbabilityMultiplier != 1f ||
                                          MaxResumedEventsPerExpedition != -1;
        internal float RespawnDelayMultiplier { get; private set; } = 1f;
        internal bool HasWeights => _weights.Count != 0;
        internal bool HasStats => _stats.Count != 0;
        internal float DiceSpawnMultiplier { get; private set; } = 1f;
        internal float IdolSpawnMultiplier { get; private set; } = 1f;
        internal bool HasItems => DiceSpawnMultiplier != 1f || IdolSpawnMultiplier != 1f || _itemWeights.Count != 0;
        internal float ItemWeight(ulong id) => _itemWeights.TryGetValue(id, out float value) ? value : 1f;
        internal float Event(string name) =>
            name != null && _weights.TryGetValue(name, out float value) ? value : 1f;
        internal float Monster(string name, string stat) =>
            name != null && _stats.TryGetValue(name, out var group) && group.TryGetValue(stat, out float value)
                ? value : 1f;

        internal static DifficultySettings Load(string path, Action<string> warn)
        {
            var settings = new DifficultySettings();
            try
            {
                settings.Parse(IniFile.ReadText(path, ConfigFile, fillEmpty: true), warn);
                return settings;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                warn($"Could not load {ConfigFile}. Leaving game settings unchanged. " + ex.Message);
                return new DifficultySettings();
            }
        }

        private void Parse(string text, Action<string> warn)
        {
            string section = "";
            foreach (var line in IniFile.Parse(text))
            {
                int number = line.Number;
                if (line.Header != null)
                {
                    section = line.Header.ToLowerInvariant();
                    if (section is not ("difficulty" or "events" or "lobby" or "items"))
                    {
                        warn($"Ignoring {line.Text} on line {number}. Use [Difficulty], [Events], [Lobby] or [Items].");
                        section = null;
                    }
                    continue;
                }

                if (section == null) continue;
                if (string.IsNullOrEmpty(line.Key) || section.Length == 0)
                {
                    warn($"Ignoring setting on line {number}. Use a section and Key = Value.");
                    continue;
                }

                string key = line.Key;
                string value = line.Value;
                switch (section, key.ToLowerInvariant())
                {
                    case ("difficulty", "alwaysoldclock"): AlwaysOldClock = Toggle(); break;
                    case ("difficulty", "rewindcost"): ReadCost(value, warn); break;
                    case ("difficulty", "healthlossmultiplier"): HealthLossMultiplier = Factor(value, key, number, warn); break;
                    case ("difficulty", "staminalossmultiplier"): StaminaLossMultiplier = Factor(value, key, number, warn); break;
                    case ("difficulty", "falldamagemultiplier"): FallDamageMultiplier = Factor(value, key, number, warn); break;
                    case ("difficulty", "healdicemultiplier"): HealDiceMultiplier = Factor(value, key, number, warn); break;
                    case ("difficulty", "dicedropthreshold"):
                        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int threshold))
                        {
                            warn($"Invalid {key} on line {number}. Use a nonnegative whole number. Using {DefaultDiceDropThreshold}.");
                            threshold = DefaultDiceDropThreshold;
                        }
                        DiceDropThreshold = threshold;
                        break;
                    case ("difficulty", "shoppricemultiplier"): ShopPriceMultiplier = Factor(value, key, number, warn); break;
                    case ("difficulty", "scoremultiplier"):
                        ScoreMultiplier = Factor(value, key, number, warn);
                        if (ScoreMultiplier > 100f)
                        {
                            warn($"Invalid {key} on line {number}. Use 0 to 100. Using 1.");
                            ScoreMultiplier = 1f;
                        }
                        break;
                    case ("difficulty", "houserulebudgetmultiplier"):
                        HouseRuleBudgetMultiplier = Factor(value, key, number, warn);
                        break;
                    case ("difficulty", var rule) when HasName(rule, "houseruleweight."):
                        string ruleName = rule["houseruleweight.".Length..].Trim();
                        if (!RuleNames.Contains(ruleName)) goto default;
                        SetWeight(_ruleWeights, ruleName);
                        break;
                    case ("difficulty", var curse) when HasName(curse, "curseweight."):
                        string curseName = curse["curseweight.".Length..].Trim();
                        if (curseName is not ("darkness" or "neardeath" or "sharedlife")) goto default;
                        SetWeight(_curseWeights, curseName);
                        break;
                    case ("difficulty", "disablemonsterspawns"): DisableMonsterSpawns = Toggle(); break;
                    case ("difficulty", "removenegativefaces"): RemoveNegativeFaces = Toggle(); break;
                    case ("difficulty", "blessedfaceadjustment"): BlessedFaceAdjustment = Faces(); break;
                    case ("difficulty", "cursedfaceadjustment"): CursedFaceAdjustment = Faces(); break;
                    case ("difficulty", "revivehealth.revivedice"): ReviveDice = Health(); break;
                    case ("difficulty", "revivehealth.healdice"): HealDice = Health(); break;
                    case ("difficulty", "revivehealth.autorevivedice"): AutoReviveDice = Health(); break;
                    case ("difficulty", "revivehealth.mirror"): Mirror = Health(); break;
                    case ("difficulty", "revivehealth.endofround"): EndOfRound = Health(); break;
                    case ("difficulty", "revivehealth.phoenixdown"): PhoenixDown = Health(); break;
                    case ("difficulty", var profile) when HasName(profile, "monster."):
                        ReadMonster(key["monster.".Length..].Trim(), value, number, warn);
                        break;
                    case ("events", "savebeforeeventdraw"): SaveBeforeEventDraw = Toggle(); break;
                    case ("events", "skipeventintro"): SkipEventIntro = Toggle(); break;
                    case ("events", "monsterspawndelaymultiplier"):
                        MonsterSpawnDelayMultiplier = Factor(value, key, number, warn);
                        break;
                    case ("events", "maxresumedeventsperexpedition"):
                        if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int limit) || limit < -1)
                        {
                            warn($"Invalid {key} on line {number}. Use -1 or a nonnegative whole number. Using -1.");
                            limit = -1;
                        }
                        MaxResumedEventsPerExpedition = limit;
                        break;
                    case ("events", "resumeprobabilitymultiplier"):
                        ResumeProbabilityMultiplier = Factor(value, key, number, warn);
                        break;
                    case ("events", "resumeintervalmultiplier"):
                        ResumeIntervalMultiplier = Factor(value, key, number, warn);
                        break;
                    case ("events", "respawndelaymultiplier"):
                        RespawnDelayMultiplier = Factor(value, key, number, warn);
                        break;
                    case ("events", var weight) when HasName(weight, "weight."):
                        SetWeight(_weights, key["weight.".Length..].Trim());
                        break;
                    case ("lobby", "lobbytoggle"): LobbyToggle = Toggle(); break;
                    case ("lobby", "local"): Local = Toggle(); break;
                    case ("lobby", "defaultlobbytype"):
                        DefaultLobbyType = value.ToLowerInvariant();
                        if (DefaultLobbyType is not ("public" or "private" or "local"))
                        {
                            warn($"Invalid {key} on line {number}. Use Public, Private or Local. Using Public.");
                            DefaultLobbyType = "public";
                        }
                        break;
                    case ("items", "dicespawnmultiplier"):
                        DiceSpawnMultiplier = Factor(value, key, number, warn);
                        break;
                    case ("items", "idolspawnmultiplier"):
                        IdolSpawnMultiplier = Factor(value, key, number, warn);
                        break;
                    case ("items", _) when ItemDraw.Ids.TryGetValue(key, out ulong id):
                        SetWeight(_itemWeights, id);
                        break;
                    default: warn($"Ignoring unknown [{section}] {key} on line {number}."); break;
                }

                void SetWeight<T>(Dictionary<T, float> weights, T name)
                {
                    float factor = Factor(value, key, number, warn);
                    if (factor == 1f) weights.Remove(name);
                    else weights[name] = factor;
                }

                bool Toggle()
                {
                    if (bool.TryParse(value, out bool enabled)) return enabled;
                    warn($"Invalid {key} on line {number}. Using false.");
                    return false;
                }

                int Faces()
                {
                    if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int adjustment) &&
                        adjustment is >= -6 and <= 6) return adjustment;
                    warn($"Invalid {key} on line {number}. Use a whole number from -6 to +6. Using 0.");
                    return 0;
                }

                int Health()
                {
                    if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int hp)) return hp;
                    warn($"Invalid {key} on line {number}. Use whole HP or 0. Using the game's default.");
                    return 0;
                }
            }
            if (!Local && DefaultLobbyType == "local") DefaultLobbyType = "public";
        }

        private static bool HasName(string key, string prefix) =>
            key.Length > prefix.Length && key.StartsWith(prefix, StringComparison.Ordinal);

        private void ReadCost(string value, Action<string> warn)
        {
            FixedCost = 0;
            Percent = 0;
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int fixedCost))
                FixedCost = fixedCost;
            else if (value.EndsWith("%", StringComparison.Ordinal) &&
                decimal.TryParse(value[..^1].Trim(), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out decimal percent) && percent <= 100)
                Percent = percent;
            else warn($"Invalid RewindCost in {ConfigFile}. Using free retries.");
        }

        private void ReadMonster(string monster, string value, int number, Action<string> warn)
        {
            // A repeated row replaces the whole profile. Keep only non-neutral multipliers.
            _stats.Remove(monster);
            Dictionary<string, float> profile = null;
            foreach (string pair in value.Split(','))
            {
                int separator = pair.IndexOf(':');
                string stat = separator > 0 ? pair[..separator].Trim() : "";
                if (stat.ToLowerInvariant() is not ("speed" or "health" or "damage" or "sightrange" or "hearingrange"))
                {
                    warn($"Ignoring '{pair.Trim()}' on line {number}. Use a named multiplier such as Speed:1.");
                    continue;
                }
                float factor = Factor(pair[(separator + 1)..].Trim(), stat, number, warn);
                if (factor == 1f) profile?.Remove(stat);
                else
                {
                    profile ??= new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
                    profile[stat] = factor;
                }
            }
            if (profile is { Count: > 0 }) _stats[monster] = profile;
        }

        // A very large finite multiplier must never turn a positive price, budget or hit negative.
        internal static int ScaleAmount(int amount, float factor)
        {
            if (amount <= 0 || factor == 1f) return amount;
            float value = amount * factor;
            return value >= int.MaxValue ? int.MaxValue : (int)MathF.Round(value, MidpointRounding.AwayFromZero);
        }

        private static float Factor(string text, string key, int number, Action<string> warn)
        {
            if (IniFile.TryNumber(text, out float value) && value >= 0f) return value;
            warn($"Invalid {key} on line {number}. Use a nonnegative multiplier. Using 1.");
            return 1f;
        }
    }
}
