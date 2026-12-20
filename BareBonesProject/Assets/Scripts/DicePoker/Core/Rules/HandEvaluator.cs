using System;
using System.Collections.Generic;
using System.Linq;

namespace DicePoker
{
    public enum HandRank
    {
        HighDie = 0,
        Pair = 1,
        TwoPair = 2,
        ThreeOfAKind = 3,
        Straight = 4,
        FullHouse = 5,
        FourOfAKind = 6,
        FiveOfAKind = 7,
    }

    /// <summary>A scored hand (spec §2).</summary>
    public sealed class HandValue
    {
        public HandRank Rank { get; }
        public string Name => HandEvaluator.RankName(Rank);
        /// <summary>Compared left to right after the rank.</summary>
        public IReadOnlyList<int> Tiebreak { get; }
        /// <summary>The five dice that make the hand, best first.</summary>
        public IReadOnlyList<int> Dice { get; }

        public HandValue(HandRank rank, int[] tiebreak, int[] dice)
        {
            Rank = rank;
            Tiebreak = tiebreak;
            Dice = dice;
        }

        public override string ToString() => Name + " [" + string.Join(" ", Dice) + "]";
    }

    public static class HandEvaluator
    {
        static readonly string[] Names =
        {
            "High die", "Pair", "Two pair", "Three of a kind", "Straight", "Full house", "Four of a kind", "Five of a kind",
        };

        public static string RankName(HandRank rank) => Names[(int)rank];

        static readonly int[] HighToLow = { 6, 5, 4, 3, 2, 1 };

        /// <summary>Best 5-dice hand from any number (≥ 5) of dice. 1 is always the lowest face.</summary>
        public static HandValue Evaluate(IReadOnlyList<int> all)
        {
            if (all == null || all.Count < DicePokerConstants.Dice) throw new ArgumentException("A hand needs at least 5 dice.");
            var sorted = all.OrderByDescending(d => d).ToList();
            var counts = new int[7];
            foreach (var d in sorted) counts[d]++;

            List<int> WithAtLeast(int n) => HighToLow.Where(v => counts[v] >= n).ToList();
            // Highest remaining dice after taking `k` copies of each value in `used`.
            int[] Kickers(int n, params (int value, int k)[] used)
            {
                var rest = new List<int>(sorted);
                foreach (var (value, k) in used)
                    for (int i = 0; i < k; i++) rest.Remove(value);
                return rest.Take(n).ToArray();
            }
            int[] Rep(int v, int n) => Enumerable.Repeat(v, n).ToArray();
            int[] Cat(params int[][] parts) => parts.SelectMany(p => p).ToArray();

            var fives = WithAtLeast(5);
            if (fives.Count > 0) return new HandValue(HandRank.FiveOfAKind, new[] { fives[0] }, Rep(fives[0], 5));

            var fours = WithAtLeast(4);
            if (fours.Count > 0)
            {
                int k = Kickers(1, (fours[0], 4))[0];
                return new HandValue(HandRank.FourOfAKind, new[] { fours[0], k }, Cat(Rep(fours[0], 4), new[] { k }));
            }

            var threes = WithAtLeast(3);
            if (threes.Count > 0)
            {
                int t = threes[0];
                var pairFaces = WithAtLeast(2).Where(v => v != t).ToList();
                if (pairFaces.Count > 0)
                {
                    int p = pairFaces[0];
                    return new HandValue(HandRank.FullHouse, new[] { t, p }, Cat(Rep(t, 3), Rep(p, 2)));
                }
            }

            bool Has(params int[] vs) => vs.All(v => counts[v] > 0);
            if (Has(2, 3, 4, 5, 6)) return new HandValue(HandRank.Straight, new[] { 6 }, new[] { 6, 5, 4, 3, 2 });
            if (Has(1, 2, 3, 4, 5)) return new HandValue(HandRank.Straight, new[] { 5 }, new[] { 5, 4, 3, 2, 1 });

            if (threes.Count > 0)
            {
                int t = threes[0];
                var ks = Kickers(2, (t, 3));
                return new HandValue(HandRank.ThreeOfAKind, Cat(new[] { t }, ks), Cat(Rep(t, 3), ks));
            }

            var pairs = WithAtLeast(2);
            if (pairs.Count >= 2)
            {
                int p1 = pairs[0], p2 = pairs[1];
                var ks = Kickers(1, (p1, 2), (p2, 2));
                return new HandValue(HandRank.TwoPair, Cat(new[] { p1, p2 }, ks), Cat(Rep(p1, 2), Rep(p2, 2), ks));
            }
            if (pairs.Count == 1)
            {
                int p = pairs[0];
                var ks = Kickers(3, (p, 2));
                return new HandValue(HandRank.Pair, Cat(new[] { p }, ks), Cat(Rep(p, 2), ks));
            }

            var top = sorted.Take(5).ToArray();
            return new HandValue(HandRank.HighDie, top, (int[])top.Clone());
        }

        /// <summary>&gt; 0 when a beats b, &lt; 0 when b wins, 0 for a tie.</summary>
        public static int Compare(HandValue a, HandValue b)
        {
            if (a.Rank != b.Rank) return a.Rank - b.Rank;
            int n = Math.Max(a.Tiebreak.Count, b.Tiebreak.Count);
            for (int i = 0; i < n; i++)
            {
                int d = (i < a.Tiebreak.Count ? a.Tiebreak[i] : 0) - (i < b.Tiebreak.Count ? b.Tiebreak[i] : 0);
                if (d != 0) return d;
            }
            return 0;
        }
    }
}
