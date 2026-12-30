using System;
using System.Collections.Generic;

namespace Invokyr.Mods
{
    internal static class WeightDraw
    {
        // BoardConfiguration.SelectGameEventForBiome gives matching board tags a fivefold boost.
        // Use doubles for the product so even two large, finite floats cannot overflow it.
        internal static double EffectiveWeight(float baseWeight, bool biomeMatch, float multiplier)
        {
            if (!float.IsFinite(multiplier) || multiplier < 0f) multiplier = 1f;
            return (double)baseWeight * (biomeMatch ? 5 : 1) * multiplier;
        }

        internal static int PickIndex(ReadOnlySpan<double> weights, double unitRoll)
        {
            double total = 0;
            for (int i = 0; i < weights.Length; ++i)
                total += weights[i];
            if (!(total > 0) || !double.IsFinite(total)) return -1;

            double target = unitRoll * total;
            double cumulative = 0;
            int lastPositive = -1;
            for (int i = 0; i < weights.Length; ++i)
            {
                if (weights[i] <= 0) continue;
                lastPositive = i;
                cumulative += weights[i];
                if (target < cumulative) return i;
            }
            // Unity's float roll includes 1. Never select a disabled trailing entry at that endpoint.
            return lastPositive;
        }
    }

    internal struct RuleChoice
    {
        internal int Cost;
        internal bool Repeat, Mystery;
        internal double Weight;

        internal static void LimitMystery(Span<RuleChoice> pool)
        {
            foreach (var choice in pool)
                if (!choice.Mystery && choice.Weight > 0)
                {
                    foreach (ref var candidate in pool)
                        if (candidate.Mystery && candidate.Repeat) candidate.Weight = 0;
                    break;
                }
        }

        // Rank the candidates first. Multipliers only break ties within the winning group.
        internal static bool Prepare(ReadOnlySpan<RuleChoice> pool, Span<double> weights, int budget, int laterSlots)
        {
            int best = -1;
            for (int i = 0; i < pool.Length; ++i)
            {
                var rule = pool[i];
                weights[i] = 0;
                if (rule.Weight <= 0 || rule.Cost > budget - laterSlots) continue;
                int priority = (laterSlots == 0 ? 2 * rule.Cost : 0) + (rule.Repeat ? 0 : 1);
                if (priority < best) continue;
                if (priority > best) weights[..i].Clear();
                best = priority;
                weights[i] = rule.Weight;
            }
            return best >= 0;
        }
    }

    // Digits are the six sorted movement values, e.g. 112233. Each layout
    // represents a real stock asset, including any repeated face numbers.
    internal readonly struct TableLayout
    {
        internal readonly int Digits, Blessed, Cursed;

        internal TableLayout(int digits, int blessed, int cursed)
        {
            Digits = digits;
            Blessed = blessed;
            Cursed = cursed;
        }

        internal bool Near(int digits)
        {
            for (int n = Digits; n != 0; n /= 10, digits /= 10)
                if (Math.Abs(n % 10 - digits % 10) > 1) return false;
            return true;
        }
    }

    internal static class TableDraw
    {
        // Preserve the movement distribution whenever it has another face layout.
        // For a unique die, allow a one-pip difference at each sorted position.
        internal static int Pick(ReadOnlySpan<TableLayout> dice, int original, int addBlessed, int addCursed, double roll)
        {
            var from = dice[original];
            int b = Math.Clamp(from.Blessed + addBlessed, 0, 6);
            int c = Math.Clamp(from.Cursed + addCursed, 0, 6);
            if (b == from.Blessed && c == from.Cursed) return original;

            bool unique = true;
            foreach (var die in dice)
                if (die.Digits == from.Digits && (die.Blessed != from.Blessed || die.Cursed != from.Cursed))
                {
                    unique = false;
                    break;
                }

            // Compare pairs so a small adjustment still works when stock layouts
            // skip a count. For a target of one between zero and three, draw the
            // three-face die one third of the time. Never modify a roll in play.
            int first = original, second = original;
            double chance = 0, bestError = double.PositiveInfinity, bestSpread = double.PositiveInfinity;
            bool Allowed(TableLayout d) =>
                (d.Digits == from.Digits || unique && from.Near(d.Digits)) &&
                Accept(from.Blessed, d.Blessed, addBlessed, b) &&
                Accept(from.Cursed, d.Cursed, addCursed, c);

            for (int i = 0; i < dice.Length; ++i)
            {
                var a = dice[i];
                if (!Allowed(a)) continue;
                for (int j = i; j < dice.Length; ++j)
                {
                    var other = dice[j];
                    if (!Allowed(other)) continue;
                    int db = other.Blessed - a.Blessed, dc = other.Cursed - a.Cursed;
                    int length = db * db + dc * dc;
                    int x = b - a.Blessed, y = c - a.Cursed;
                    // Closest point on the segment in (blessings, curses) space.
                    double t = length == 0 ? 0 : Math.Clamp((double)(x * db + y * dc) / length, 0, 1);
                    double error = (x - t * db) * (x - t * db) + (y - t * dc) * (y - t * dc);
                    double spread = t * (1 - t) * length;
                    if (error > bestError + 1e-9 ||
                        Math.Abs(error - bestError) < 1e-9 && spread >= bestSpread) continue;
                    bestError = error;
                    bestSpread = spread;
                    first = i;
                    second = j;
                    chance = t;
                }
            }

            int selected = chance >= 1 || roll < chance ? second : first;
            // An equivalent variant must never change movement or the original ID.
            return dice[selected].Blessed == from.Blessed && dice[selected].Cursed == from.Cursed
                ? original : selected;
        }

        // Do not move an adjusted count in the opposite direction. A request
        // to eliminate a face type must not occasionally roll one back in.
        private static bool Accept(int current, int candidate, int change, int target)
        {
            if (change == 0) return true;
            if (change > 0) return candidate >= current;
            return candidate <= current && (target != 0 || candidate == 0);
        }
    }

    internal static class ItemDraw
    {
        // Expedition ItemSets use these stock SOItem IDs. Some mixed dice share aliases.
        internal static readonly Dictionary<string, ulong> Ids = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ItemWeight.AntiGravity"] = 722829617586222472UL,
            ["ItemWeight.Boom"] = 17915858023455143062UL,
            ["ItemWeight.BoomHard"] = 14639075964156561927UL,
            ["ItemWeight.BoomOrCocoon"] = 5225848727062881325UL,
            ["ItemWeight.BoomOrHeal"] = 6819582037903767206UL,
            ["ItemWeight.Chaos1"] = 9718458899796387479UL,
            ["ItemWeight.Chaos2"] = 11781078333805946480UL,
            ["ItemWeight.Cocoon"] = 7770937956365605783UL,
            ["ItemWeight.CocoonHard"] = 5777609552702902253UL,
            ["ItemWeight.CocoonOrFire"] = 5455032563696543221UL,
            ["ItemWeight.Echo"] = 6434275332115713353UL,
            ["ItemWeight.Fire"] = 5831980656201572488UL,
            ["ItemWeight.FireHard"] = 16213394351017978302UL,
            ["ItemWeight.Firework"] = 676141550055729431UL,
            ["ItemWeight.Freeze"] = 7083697207254741933UL,
            ["ItemWeight.Heal"] = 10078250632034383530UL,
            ["ItemWeight.HealHard"] = 16444627755522356592UL,
            ["ItemWeight.IceCube"] = 15423619519501489380UL,
            ["ItemWeight.Idol"] = 3831373243934205333UL,
            ["ItemWeight.Lantern"] = 3215913703130088169UL,
            ["ItemWeight.Lightning"] = 1202542338878686894UL,
            ["ItemWeight.LightningHard"] = 13950085937201232186UL,
            ["ItemWeight.Rally"] = 14369524039773222922UL,
            ["ItemWeight.Revive"] = 12696634195496546494UL,
            ["ItemWeight.ReviveHard"] = 3648520369384701078UL,
            ["ItemWeight.Teleport"] = 12388745898736220076UL,
            ["ItemWeight.TeleportRevive"] = 9573084003477405303UL,
            ["ItemWeight.Thread"] = 8507621278018719950UL,
            ["IdolWeight.Attraction"] = 3391771117499203640UL,
            ["IdolWeight.Blind"] = 15659945856436154005UL,
            ["IdolWeight.Camera"] = 16161024687220126744UL,
            ["IdolWeight.DiceThrower"] = 970001822794563052UL,
            ["IdolWeight.Fading"] = 4075293069624554735UL,
            ["IdolWeight.Flamethrower"] = 5678489519887607110UL,
            ["IdolWeight.InvertedView"] = 16910182908390641787UL,
            ["IdolWeight.Lightning"] = 6217483385191454636UL,
            ["IdolWeight.Miniature"] = 8443964997203258129UL,
            ["IdolWeight.Musical"] = 5804517731052606251UL,
            ["IdolWeight.Prankster"] = 6096484020692488796UL,
            ["IdolWeight.Puppet"] = 12728186048785612789UL,
            ["IdolWeight.ReverseInputs"] = 16473980543408359611UL,
            ["IdolWeight.Score"] = 7331884207844971565UL,
            ["IdolWeight.Slippery"] = 13601636613369722279UL,
            ["IdolWeight.Submerged"] = 9048542172562411215UL,
            ["IdolWeight.TopDown"] = 12618633846180207415UL,
            ["IdolWeight.Vanishing"] = 12142498195737046383UL,
            ["IdolWeight.WanderingDice"] = 14115087848621455930UL,
        };

        // One roll per row from a separate seeded stream. A target of 1.5 gives one
        // guaranteed attempt and a 50% chance of a second, even for single-item rows.
        internal static int Count(int original, double factor, double roll)
        {
            if (original <= 0 || factor <= 0) return 0;
            double target = Math.Min(ushort.MaxValue, original * factor);
            int whole = (int)target;
            return roll < target - whole ? whole + 1 : whole;
        }

        // The game samples list entries and keeps duplicates, even for its weighted
        // idol draw. Find the smallest integer ratio and bound growth for fine fractions.
        internal static int[] Tickets(float[] weights)
        {
            const int limit = 32;
            var copies = new int[weights.Length];
            double max = 0;
            foreach (float weight in weights) max = Math.Max(max, weight);
            if (max == 0) return copies;

            for (int scale = 1; scale <= limit; scale++)
            {
                bool exact = true;
                for (int i = 0; i < weights.Length; i++)
                {
                    if (weights[i] == 0) continue;
                    double target = weights[i] / max * scale;
                    copies[i] = Math.Max(1, (int)Math.Round(target));
                    if (Math.Abs(copies[i] - target) > 0.00001) exact = false;
                }
                if (exact) break;
            }
            return copies;
        }
    }
}
