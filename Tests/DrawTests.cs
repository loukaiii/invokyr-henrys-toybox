using System;
using System.Linq;

namespace Invokyr.Mods.Tests
{
    internal static class RuleTests
    {
        internal static void Run(Action<bool, string> check)
        {
            RuleChoice[] pool =
            {
                new() { Cost = 1, Weight = 0 },
                new() { Cost = 1, Weight = 3 },
                new() { Cost = 1, Weight = 1 },
                new() { Cost = 2, Weight = 100, Repeat = true },
                new() { Cost = 1, Weight = 20, Repeat = true, Mystery = true }
            };
            double[] weights = new double[pool.Length];
            RuleChoice.LimitMystery(pool);
            check(pool[4].Weight == 0, "A fresh alternative blocks another Mystery offer");
            check(RuleChoice.Prepare(pool, weights, 3, 1) && WeightDraw.PickIndex(weights, .749) == 1 &&
                WeightDraw.PickIndex(weights, .75) == 2, "Only fresh eligible rules compete at 3:1");
            check(RuleChoice.Prepare(pool, weights, 2, 0) && WeightDraw.PickIndex(weights, 0) == 3,
                "The final slot prioritizes cost over novelty");
            pool[1].Weight = pool[2].Weight = 0;
            check(!RuleChoice.Prepare(pool, weights, 2, 1) && RuleChoice.Prepare(pool, weights, 3, 1) &&
                WeightDraw.PickIndex(weights, 1) == 3, "Reserve points and allow repeats when fresh rules run out");
            pool[3].Weight = 0;
            check(!RuleChoice.Prepare(pool, weights, 5, 0), "No draw when every rule is disabled");
            pool[4].Weight = 1;
            RuleChoice.LimitMystery(pool);
            check(pool[4].Weight == 1, "Mystery can repeat if all alternatives have zero weight");
        }
    }

    internal static class TableTests
    {
        // The first eight entries cover the reward assets in the five nonempty
        // table sets. Alternatives have the same scoring rules and prefab.
        private static readonly TableLayout[] Stock =
        {
            new(123456, 0, 0), new(123456, 3, 2), new(123456, 0, 3), new(112233, 0, 3),
            new(445566, 3, 0), new(334456, 3, 2), new(111111, 0, 6), new(666666, 6, 0),
            new(123456, 1, 0), new(123456, 3, 0), new(123456, 0, 4), new(123456, 0, 6),
            new(123456, 6, 0), new(112233, 0, 0), new(112233, 3, 0), new(112233, 3, 2),
            new(445566, 0, 0), new(445566, 0, 3), new(445566, 3, 2), new(445566, 0, 6),
            new(555666, 0, 0), new(555666, 0, 3), new(111222, 0, 0), new(111222, 3, 0),
            new(111222, 3, 2), new(333444, 0, 0), new(333444, 3, 0), new(333444, 3, 2),
            new(223344, 3, 2), new(223344, 0, 3)
        };

        internal static void Run(Action<bool, string> check)
        {
            int Pick(int index, int b, int c, double roll = .5) => TableDraw.Pick(Stock, index, b, c, roll);
            check(Pick(0, 1, 0) == 8 && Pick(0, 3, 0) == 9, "Exact one and three blessing variants");
            check(Pick(0, 0, 4) == 10 && Pick(0, 0, 6) == 11 && Pick(0, 6, 0) == 12, "Intense variants");
            check(Pick(1, 0, -2) == 9 && Pick(1, -3, -2) == 0, "Remove curses alone or both from a mixed die");
            check(Pick(2, 3, -1) == 1, "Combined adjustments use original counts");
            check(Pick(3, 3, -3) == 14 && Pick(4, -3, 3) == 17, "Low and high movement families");
            check(Pick(5, 0, -6) == 4 && Pick(6, 0, -6) == 22 && Pick(7, -6, 0) == 20,
                "Bounded nearest layouts for all three unique rewards");
            check(Pick(5, 1, 1) == 5 && Pick(4, 6, 0) == 4, "Keep original on saturated rewards");
            check(TableDraw.Pick(new[] { Stock[6], Stock[12] }, 0, 6, -6, .5) == 0,
                "No sensible stock option keeps the reward");
            int sumCursed = 0, sumBlessed = 0;
            for (int n = 0; n < 300; ++n)
            {
                double roll = (n + .5) / 300;
                sumCursed += Stock[Pick(0, 0, 1, roll)].Cursed;
                sumBlessed += Stock[Pick(0, 2, 0, roll)].Blessed;
            }
            check(sumCursed == 300 && sumBlessed == 600, "Sparse counts average one curse or two blessings");

            for (int i = 0; i < 8; ++i)
            {
                bool valid = true;
                var source = Stock[i];
                for (int b = -6; b <= 6; ++b)
                for (int c = -6; c <= 6; ++c)
                for (int s = 0; s <= 2; ++s)
                {
                    int chosen = Pick(i, b, c, s * .5);
                    var die = Stock[chosen];
                    valid &= i < 5 ? die.Digits == source.Digits : source.Near(die.Digits);
                    valid &= b != 0 || c != 0 || chosen == i;
                    valid &= b != -6 || die.Blessed == 0;
                    valid &= c != -6 || die.Cursed == 0;
                    valid &= (die.Blessed - source.Blessed) * b >= 0;
                    valid &= (die.Cursed - source.Cursed) * c >= 0;
                }
                check(valid, "Movement, direction and removal across all signed adjustments for reward " + i);
            }
        }
    }

    internal static class ItemTests
    {
        // Serialized asset IDs, independent of the mod's name lookup.
        private const ulong Heal = 10078250632034383530UL;
        private const ulong Freeze = 7083697207254741933UL;
        private const ulong Camera = 16161024687220126744UL;
        private const ulong TopDown = 12618633846180207415UL;
        private const ulong LightningDie = 1202542338878686894UL;
        private const ulong LightningIdol = 6217483385191454636UL;
        private const ulong Teleport = 12388745898736220076UL;
        private const ulong TeleGather = 12934932397390090827UL;

        internal static void Run(Action<bool, string> check, Func<string, int, DifficultySettings> parse)
        {
            DifficultySettings Read(string text, int warnings = 0) => parse("[Items]\n" + text, warnings);

            var settings = Read("DiceSpawnMultiplier=1\nIdolSpawnMultiplier=1\nItemWeight.Heal=1\nIdolWeight.Camera=1");
            check(!settings.HasItems && settings.DiceSpawnMultiplier == 1 && settings.IdolSpawnMultiplier == 1 &&
                settings.ItemWeight(Heal) == 1 && settings.ItemWeight(Camera) == 1, "Neutral loot needs no patches");
            settings = Read("DiceSpawnMultiplier=0.5\nIdolSpawnMultiplier=2");
            check(settings.HasItems && settings.DiceSpawnMultiplier == .5 && settings.IdolSpawnMultiplier == 2 &&
                settings.ItemWeight(Freeze) == 1, "Spawn counts are independent of relative weights");
            settings = Read("ItemWeight.Heal=2\nItemWeight.Freeze=0.5\nIdolWeight.Camera=3");
            check(settings.HasItems && settings.ItemWeight(Heal) == 2 && settings.ItemWeight(Freeze) == .5 &&
                settings.ItemWeight(Camera) == 3 && settings.ItemWeight(0) == 1 &&
                settings.DiceSpawnMultiplier == 1 && settings.IdolSpawnMultiplier == 1, "Weights select individual assets");
            settings = Read("ItemWeight.Lightning=0.25\nIdolWeight.Lightning=2");
            check(settings.ItemWeight(LightningDie) == .25 && settings.ItemWeight(LightningIdol) == 2,
                "The Lightning die and Lightning idol have distinct weights");
            settings = Read("IdolWeight.TopDown=2");
            check(settings.ItemWeight(TopDown) == 2 && settings.ItemWeight(Camera) == 1 &&
                settings.ItemWeight(LightningIdol) == 1, "TopDown changes only its own idol weight");
            settings = Read("ItemWeight.Teleport=3");
            check(settings.ItemWeight(Teleport) == 3 && settings.ItemWeight(TeleGather) == 1,
                "Teleport leaves the mixed die sharing its dice_tp alias untouched");
            settings = Read("ItemWeight.Unknown=2\nIdolWeight.Heal=2\nItemWeight.Camera=3", 3);
            check(!settings.HasItems, "Unknown or misplaced asset names leave the draw untouched");
            settings = Read("DiceSpawnMultiplier=0\nIdolSpawnMultiplier=0");
            check(settings.HasItems && settings.DiceSpawnMultiplier == 0 && settings.IdolSpawnMultiplier == 0,
                "Zero spawn multipliers are explicit overrides");
            settings = Read("ItemWeight.Heal=3\nitemweight.HEAL=0\n# ItemWeight.Heal=1\nIdolWeight.Camera=0");
            check(settings.HasItems && settings.ItemWeight(Heal) == 0 && settings.ItemWeight(Camera) == 0,
                "Last uncommented weight wins, including zero");
            settings = Read("DiceSpawnMultiplier=0\ndicespawnmultiplier=1\nItemWeight.Freeze=2\nItemWeight.Freeze=1\n" +
                "IdolWeight.Camera=0\nIdolWeight.Camera=1");
            check(!settings.HasItems, "Restoring neutral values removes the loot override");
            settings = Read("DiceSpawnMultiplier=-1\nIdolSpawnMultiplier=Infinity\nItemWeight.Heal=2\n" +
                "ItemWeight.Heal=NaN\nIdolWeight.Camera=0,5\nItemWeight.Freeze=0.5", 4);
            check(settings.DiceSpawnMultiplier == 1 && settings.IdolSpawnMultiplier == 1 &&
                settings.ItemWeight(Heal) == 1 && settings.ItemWeight(Camera) == 1 && settings.ItemWeight(Freeze) == .5,
                "Invalid values fall back independently while valid neighbours survive");

            check(ItemDraw.Tickets(new[] { 1f, 2f, .5f }).SequenceEqual(new[] { 2, 4, 1 }), "Exact fractional weight ratios");
            check(ItemDraw.Tickets(new[] { 1f, 0f, 1f }).SequenceEqual(new[] { 1, 0, 1 }), "Zero weight removes one choice");
            check(ItemDraw.Tickets(new[] { 0f, 0f }).SequenceEqual(new[] { 0, 0 }), "All-zero pool has no tickets");
            var tickets = ItemDraw.Tickets(new[] { 1f, 1e30f });
            check(tickets.Length == 2 && tickets[0] > 0 && tickets[0] < tickets[1] && tickets[1] <= 32,
                "Extreme weight ratios retain positive choices with bounded ticket counts");

            check(ItemDraw.Count(0, 2, 0) == 0 && ItemDraw.Count(5, 0, 0) == 0, "Zero targets stay empty");
            check(ItemDraw.Count(5, 1, 0) == 5 && ItemDraw.Count(5, 2, .999) == 10, "Whole targets need no rounding");
            check(ItemDraw.Count(10, 1e30, 0) == ushort.MaxValue, "Huge multipliers saturate before integer conversion");
            check(ItemDraw.Count(5, .5, .499) == 3 && ItemDraw.Count(5, .5, .5) == 2,
                "Only rolls below the fractional remainder add a spawn");
            int total = 0;
            for (int i = 0; i < 100; ++i) total += ItemDraw.Count(1, .25, (i + .5) / 100);
            check(total == 25, "Single-item entries can be reduced to one quarter on average");
        }
    }
}
