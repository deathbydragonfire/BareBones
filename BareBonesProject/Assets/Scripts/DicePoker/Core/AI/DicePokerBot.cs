using System;

namespace DicePoker.AI
{
    /// <summary>
    /// The computer opponent (spec §8), ported from bot.ts: exact odds plus simple betting rules.
    ///
    /// It decides from its own <see cref="SeatView"/> only, so it can't peek at hidden dice. Before the re-roll the
    /// player is modelled as rolling 5 dice and locking greedily; the player's bets shift that model toward stronger
    /// hands, but only as much as their betting history deserves. Facing a big bet, the computer keeps defending its
    /// best hands in proportion to the bet ("minimum defence"), and it bluffs more against players who fold a lot.
    /// </summary>
    public static class DicePokerBot
    {
        /// <summary>The computer's move for this view, or null when it has nothing to do.</summary>
        /// <param name="rand">Uniform 0..1. Pass a seeded source in tests.</param>
        public static GameAction ChooseAction(SeatView v, BotMemory m, Func<double> rand)
        {
            m.SyncHand(v.HandNo);
            var legal = v.Legal;
            if (legal.CanLock)
                return GameAction.Lock(DiceOdds.BestLock(v.You.Dice, OpponentBeforeReroll(m, m.OppAggression[0])).Keep);
            if (!legal.YourTurn) return null;

            // `chance` reads the player's bets; `plain` ignores them: how good this hand is against anything they could hold.
            double Odds(int b) => v.Round == 1
                ? DiceOdds.BestLock(v.You.Dice, OpponentBeforeReroll(m, b)).Chance
                : ChanceAfterReroll(v.You.Dice, v.Them.Dice, m, b);
            int bets = m.OppAggression[v.Round - 1];
            double chance = Odds(bets);
            double plain = bets > 0 ? Odds(0) : chance;
            return Bet(chance, plain, v, m, rand);
        }

        /// <summary>
        /// Plays the computer's move in <paramref name="game"/>, if it has one, and updates its memory.
        /// Returns the new state, or null if it had nothing to do. For tests and self-play.
        /// </summary>
        public static GameState Step(GameState game, int seat, BotMemory m, DiceRoller roll, Func<double> rand)
        {
            var action = ChooseAction(DicePokerRules.ViewFor(game, seat), m, rand);
            if (action == null) return null;
            var after = DicePokerRules.ApplyAction(game, seat, action, roll);
            m.Observe(seat, game, seat, action, after);
            return after;
        }

        // ---------------------------------------------------------------- reading the player

        /// <summary>
        /// How likely a hand at this percentile (0..1) is to have made <paramref name="bets"/> bets (spec §8.4).
        /// An honest player who bets a share f of the time bets their top f of hands, plus their bluffs.
        /// The more often they bet, the less a bet says.
        /// </summary>
        public static double BetWeight(double percentile, int bets, BotMemory m)
        {
            if (bets == 0) return 1;
            double top = Math.Pow(m.BetRate, bets);
            double honest = 1 / (1 + Math.Exp(-(percentile - (1 - top)) / 0.06));
            double b = m.BluffRate;
            return b + (1 - b) * honest;
        }

        /// <summary>The player's likely final hand before the re-roll, given they made <paramref name="bets"/> bets in round 1.</summary>
        public static double[] OpponentBeforeReroll(BotMemory m, int bets)
        {
            var md = BotModel.Get();
            int n = md.StartChance.Length;
            var weights = new double[n];
            for (int h = 0; h < n; h++) weights[h] = md.StartChance[h] * BetWeight(md.StartPercentile[h], bets, m);
            return DiceOdds.Mix(md.FinalFrom, weights);
        }

        /// <summary>Chance the computer wins once all dice are set, given what the player shows and that they made <paramref name="bets"/> bets in round 2.</summary>
        public static double ChanceAfterReroll(int[] mine, int?[] oppShown, BotMemory m, int bets)
        {
            var md = BotModel.Get();
            var all = new int[5];
            int locked = 0;
            foreach (var d in oppShown)
                if (d.HasValue) all[locked++] = d.Value;
            int me = DiceOdds.Strength(mine);
            double win = 0, total = 0;
            DiceOdds.EachRoll(5 - locked, faces =>
            {
                Array.Copy(faces, 0, all, locked, faces.Length);
                int s = DiceOdds.Strength(all);
                double w = BetWeight(md.Percentile[s], bets, m);
                total += w;
                win += w * (me > s ? 1 : me == s ? 0.5 : 0);
            });
            return win / total;
        }

        // ---------------------------------------------------------------- deciding

        /// <summary>
        /// On the small blind facing only the big blind, the computer completes with at least this chance of winning
        /// and folds below it (about the worst one hand in ten).
        /// </summary>
        const double BlindDefence = 0.34;

        /// <summary>Rounds and clamps a bet size to 1..max (JavaScript Math.round: halves round up).</summary>
        static int ClampBet(double n, int max) => Math.Max(1, Math.Min(max, (int)Math.Floor(n + 0.5)));

        static GameAction Bet(double chance, double plain, SeatView v, BotMemory m, Func<double> rand)
        {
            var legal = v.Legal;
            int pot = v.Pot;
            int round = v.Round;
            bool canRaise = legal.MaxRaise > 0 && m.BotRaises[round - 1] < 2;
            double valueLine = round == 1 ? 0.62 : 0.66;
            // Bluff more against players who fold a lot; less before the re-roll, when hands can still change.
            double bluff = Math.Min(0.4, Math.Max(0.04, 0.12 + (m.FoldRate - 1.0 / 3) * 0.8)) * (round == 1 ? 0.5 : 1);

            if (legal.ToCall == 0)
            {
                if (canRaise && chance >= valueLine)
                {
                    // Sometimes check a good hand before the re-roll, so a check doesn't always mean weak.
                    if (round == 1 && rand() < 0.2) return GameAction.Check();
                    return GameAction.Raise(ClampBet(chance >= 0.85 ? pot : pot / 2.0, legal.MaxRaise));
                }
                if (canRaise && chance < 0.35 && rand() < bluff) return GameAction.Raise(ClampBet(pot / 2.0, legal.MaxRaise));
                return GameAction.Check();
            }

            // On the small blind facing only the big blind (not a real bet): play nearly every hand, so hands don't
            // keep ending before the re-roll, and the small blind already in isn't given up cheaply.
            bool onlyTheBlind = round == 1 && v.BigBlindSeat != v.Seat
                && v.You.RoundBet == DicePokerConstants.SmallBlind && v.Them.RoundBet == DicePokerConstants.BigBlind;
            if (onlyTheBlind)
            {
                if (canRaise && chance >= valueLine && rand() < 0.5)
                    return GameAction.Raise(ClampBet(pot + legal.ToCall, legal.MaxRaise));
                return chance >= BlindDefence ? GameAction.Call() : GameAction.Fold();
            }

            if (canRaise && chance >= 0.82 && rand() < 0.6)
                return GameAction.Raise(ClampBet((pot + legal.ToCall) * 0.75, legal.MaxRaise));

            double price = (double)legal.ToCall / (pot + legal.ToCall);
            // Keep a small safety margin over the pot odds, but drop it against players who bet at most chances
            // (their bets say little) and call lighter against players who have been caught bluffing.
            double margin = 0.04 * Math.Max(0, 1 - 1.5 * m.BetRate) - (m.BluffRate - 0.2) * 0.2;
            if (chance >= price + margin) return GameAction.Call();
            // Minimum defence: facing a bet of B into a pot of P, keep calling with the best P/(P+B) of hands
            // (slightly fewer), so a big bet can't win the pot every time.
            double defend = (double)(pot - legal.ToCall) / pot * 0.9;
            if (plain >= 1 - defend) return GameAction.Call();
            return GameAction.Fold();
        }
    }
}
