using System;
using System.Collections.Generic;
using System.Linq;

namespace DicePoker.AI
{
    /// <summary>The lock that gives the best chance, and that chance.</summary>
    public readonly struct LockChoice
    {
        public readonly bool[] Keep;
        public readonly double Chance;

        public LockChoice(bool[] keep, double chance)
        {
            Keep = keep;
            Chance = chance;
        }
    }

    /// <summary>
    /// Exact odds for Dice Poker (spec §8.1–8.2), ported from bot.ts.
    /// Dice are independent, so a final hand is the locked dice plus k fresh dice: at most 6^5 = 7,776
    /// outcomes, all counted exactly. Tables are built once, on first use (call <see cref="Warm"/> at load
    /// time to avoid a hitch on the computer's first move).
    ///
    /// A "distribution" (double[]) holds a probability for each strength level, 0 .. <see cref="Levels"/>-1.
    /// </summary>
    public static class DiceOdds
    {
        // ---------------------------------------------------------------- hand tables

        /// <summary>Every distinct 5-dice hand as sorted dice: 252 of them.</summary>
        public static IReadOnlyList<int[]> Hands => hands;
        /// <summary>Number of strength levels (252: every distinct hand has its own strength).</summary>
        public static int Levels { get; }

        static readonly List<int[]> hands = new List<int[]>();
        /// <summary>Base-7 code of sorted dice → index into <see cref="hands"/>.</summary>
        static readonly int[] handIndexByCode = new int[7 * 7 * 7 * 7 * 7];
        /// <summary>Strength of each hand; higher wins.</summary>
        static readonly int[] strength;

        static readonly Dictionary<int, double[]> finalCache = new Dictionary<int, double[]>();
        static readonly object cacheLock = new object();

        static DiceOdds()
        {
            for (int a = 1; a <= 6; a++)
            for (int b = a; b <= 6; b++)
            for (int c = b; c <= 6; c++)
            for (int d = c; d <= 6; d++)
            for (int e = d; e <= 6; e++)
            {
                var h = new[] { a, b, c, d, e };
                handIndexByCode[Code(h)] = hands.Count;
                hands.Add(h);
            }

            var values = hands.Select(h => HandEvaluator.Evaluate(h)).ToArray();
            var order = Enumerable.Range(0, hands.Count).ToList();
            order.Sort((i, j) =>
            {
                int c = HandEvaluator.Compare(values[i], values[j]);
                return c != 0 ? c : i.CompareTo(j);
            });
            strength = new int[hands.Count];
            int level = -1;
            for (int n = 0; n < order.Count; n++)
            {
                if (n == 0 || HandEvaluator.Compare(values[order[n - 1]], values[order[n]]) != 0) level++;
                strength[order[n]] = level;
            }
            Levels = level + 1;
        }

        /// <summary>Builds every table now (about a frame's work), so the first decision is instant.</summary>
        public static void Warm() => BotModel.Get();

        static int Code(int[] sorted)
        {
            int c = 0;
            foreach (int d in sorted) c = c * 7 + d;
            return c;
        }

        /// <summary>Index into <see cref="Hands"/> of any 5 dice, in any order.</summary>
        public static int HandIndex(IReadOnlyList<int> dice)
        {
            var sorted = new int[5];
            for (int i = 0; i < 5; i++) sorted[i] = dice[i];
            Array.Sort(sorted);
            return handIndexByCode[Code(sorted)];
        }

        /// <summary>Strength level of 5 dice: 0 (weakest) .. Levels-1 (five 6s).</summary>
        public static int Strength(IReadOnlyList<int> dice) => strength[HandIndex(dice)];

        public static int StrengthOfHand(int handIndex) => strength[handIndex];

        /// <summary>Calls <paramref name="visit"/> with every way k dice can land (6^k of them). The array is reused.</summary>
        public static void EachRoll(int k, Action<int[]> visit)
        {
            var faces = new int[k];
            for (int i = 0; i < k; i++) faces[i] = 1;
            for (;;)
            {
                visit(faces);
                int i = 0;
                while (i < k && faces[i] == 6) faces[i++] = 1;
                if (i == k) return;
                faces[i]++;
            }
        }

        // ---------------------------------------------------------------- distributions

        /// <summary>Chances of each final strength when <paramref name="locked"/> dice are kept and the rest re-rolled. Cached; don't modify the result.</summary>
        public static double[] FinalDist(IReadOnlyList<int> locked)
        {
            var sorted = locked.OrderBy(d => d).ToArray();
            int key = Code(sorted) * 8 + sorted.Length;
            lock (cacheLock)
            {
                if (finalCache.TryGetValue(key, out var cached)) return cached;
            }

            var dist = new double[Levels];
            int k = 5 - sorted.Length;
            double p = 1.0 / Math.Pow(6, k);
            var all = new int[5];
            Array.Copy(sorted, all, sorted.Length);
            EachRoll(k, faces =>
            {
                Array.Copy(faces, 0, all, sorted.Length, k);
                dist[Strength(all)] += p;
            });

            lock (cacheLock)
            {
                finalCache[key] = dist;
            }
            return dist;
        }

        /// <summary>Chance a hand from <paramref name="mine"/> beats one from <paramref name="theirs"/>, counting a tie as half.</summary>
        public static double WinChance(double[] mine, double[] theirs)
        {
            double below = 0, win = 0;
            for (int s = 0; s < Levels; s++)
            {
                win += mine[s] * (below + theirs[s] / 2);
                below += theirs[s];
            }
            return win;
        }

        /// <summary>A weighted mix of distributions, normalised.</summary>
        public static double[] Mix(IReadOnlyList<double[]> dists, IReadOnlyList<double> weights)
        {
            var output = new double[Levels];
            double total = 0;
            for (int i = 0; i < weights.Count; i++) total += weights[i];
            for (int i = 0; i < dists.Count; i++)
            {
                var d = dists[i];
                double w = weights[i];
                for (int s = 0; s < Levels; s++) output[s] += d[s] * w / total;
            }
            return output;
        }

        /// <summary>
        /// The lock (which dice to keep) with the best chance against <paramref name="vs"/>.
        /// Tries masks 0..31 (bit i = keep die i); only a clearly better mask replaces the best, so on a tie the lowest mask wins.
        /// </summary>
        public static LockChoice BestLock(IReadOnlyList<int> dice, double[] vs)
        {
            bool[] bestKeep = { true, true, true, true, true };
            double bestChance = -1;
            var kept = new List<int>(5);
            for (int mask = 0; mask < 32; mask++)
            {
                kept.Clear();
                for (int i = 0; i < 5; i++)
                    if (((mask >> i) & 1) == 1) kept.Add(dice[i]);
                double chance = WinChance(FinalDist(kept), vs);
                if (chance > bestChance + 1e-9)
                {
                    bestChance = chance;
                    bestKeep = new bool[5];
                    for (int i = 0; i < 5; i++) bestKeep[i] = ((mask >> i) & 1) == 1;
                }
            }
            return new LockChoice(bestKeep, bestChance);
        }

        /// <summary>The dice at the positions marked true.</summary>
        public static int[] KeptDice(IReadOnlyList<int> dice, IReadOnlyList<bool> keep)
        {
            var kept = new List<int>(5);
            for (int i = 0; i < dice.Count; i++)
                if (keep[i]) kept.Add(dice[i]);
            return kept.ToArray();
        }
    }

    /// <summary>
    /// Model of a typical opponent (spec §8.2 step 6): how likely each starting hand is, the final hand it leads
    /// to when locked greedily, and percentiles for starting and final hands.
    /// </summary>
    public sealed class BotModel
    {
        /// <summary>Chance of rolling each of the 252 starting hands.</summary>
        public readonly double[] StartChance;
        /// <summary>Final-strength distribution for each starting hand, if the opponent locks greedily.</summary>
        public readonly double[][] FinalFrom;
        /// <summary>How good each starting hand is, as a percentile of all starting hands, 0..1.</summary>
        public readonly double[] StartPercentile;
        /// <summary>Percentile of each final strength level under a typical opponent, 0..1.</summary>
        public readonly double[] Percentile;
        /// <summary>The overall final-hand distribution of a typical opponent.</summary>
        public readonly double[] Typical;

        static BotModel instance;
        static readonly object buildLock = new object();

        public static BotModel Get()
        {
            if (instance != null) return instance;
            lock (buildLock)
            {
                return instance ??= new BotModel();
            }
        }

        BotModel()
        {
            int n = DiceOdds.Hands.Count;
            int levels = DiceOdds.Levels;

            StartChance = new double[n];
            DiceOdds.EachRoll(5, faces => StartChance[DiceOdds.HandIndex(faces)] += 1.0 / 7776);

            // A hand left as rolled, as a first guess at what the opponent ends with.
            var asRolled = new double[levels];
            for (int h = 0; h < n; h++) asRolled[DiceOdds.StrengthOfHand(h)] += StartChance[h];

            FinalFrom = new double[n][];
            for (int h = 0; h < n; h++)
            {
                var dice = DiceOdds.Hands[h];
                var keep = DiceOdds.BestLock(dice, asRolled).Keep;
                FinalFrom[h] = DiceOdds.FinalDist(DiceOdds.KeptDice(dice, keep));
            }

            Typical = DiceOdds.Mix(FinalFrom, StartChance);

            var startEquity = new double[n];
            for (int h = 0; h < n; h++) startEquity[h] = DiceOdds.WinChance(FinalFrom[h], Typical);
            // Stable sort (as on the web): hands with equal equity keep their index order.
            var byEquity = Enumerable.Range(0, n).OrderBy(h => startEquity[h]).ToArray();
            StartPercentile = new double[n];
            double seen = 0;
            foreach (int h in byEquity)
            {
                StartPercentile[h] = seen + StartChance[h] / 2;
                seen += StartChance[h];
            }

            Percentile = new double[levels];
            double below = 0;
            for (int s = 0; s < levels; s++)
            {
                Percentile[s] = below + Typical[s] / 2;
                below += Typical[s];
            }
        }
    }
}
