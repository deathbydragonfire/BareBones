using System;

namespace DicePoker.AI
{
    /// <summary>
    /// What the computer remembers about the player (spec §8.3). Built only from public information:
    /// actions, and hands shown at a showdown. Keep one instance for the whole session, across rematches.
    /// Serializable, so it can be saved between play sessions if wanted.
    /// </summary>
    [Serializable]
    public sealed class BotMemory
    {
        public int HandNo;
        /// <summary>The player's bets/raises this hand, per betting round (index 0 = round 1).</summary>
        public int[] OppAggression = new int[2];
        /// <summary>The computer's own bets/raises this hand, per betting round.</summary>
        public int[] BotRaises = new int[2];
        /// <summary>Times the player faced a bet, and folded to one.</summary>
        public int FacedBets;
        public int FoldsToBets;
        /// <summary>Hands where the player bet in round 2 and showed down, and how many of those were weak.</summary>
        public int ShownBets;
        public int ShownBluffs;
        /// <summary>Times the player could bet or raise, and did.</summary>
        public int BetChances;
        public int Bets;

        /// <summary>How often the player folds to a bet (starts at 1/3).</summary>
        public double FoldRate => (FoldsToBets + 1.0) / (FacedBets + 3.0);
        /// <summary>How often the player's bets turn out weak (starts at 1/5).</summary>
        public double BluffRate => (ShownBluffs + 1.0) / (ShownBets + 5.0);
        /// <summary>How often the player bets or raises when they can (starts at 1/3).</summary>
        public double BetRate => (Bets + 1.0) / (BetChances + 3.0);

        /// <summary>Resets the per-hand counters when a new hand has started.</summary>
        public void SyncHand(int handNo)
        {
            if (HandNo == handNo) return;
            HandNo = handNo;
            OppAggression = new int[2];
            BotRaises = new int[2];
        }

        /// <summary>
        /// Update the memory after <paramref name="seat"/> took <paramref name="action"/>, turning <paramref name="before"/>
        /// into <paramref name="after"/>. Call it after <b>every</b> action by either side.
        /// </summary>
        public void Observe(int botSeat, GameState before, int seat, GameAction action, GameState after)
        {
            SyncHand(before.HandNo);
            int round = before.Round - 1;
            bool raised = action.Type == ActionType.Raise;
            if (before.Phase == Phase.Bet)
            {
                if (seat == botSeat)
                {
                    if (raised) BotRaises[round]++;
                }
                else
                {
                    if (raised) OppAggression[round]++;
                    var legal = DicePokerRules.LegalActions(before, seat);
                    if (legal.MaxRaise > 0)
                    {
                        BetChances++;
                        if (raised) Bets++;
                    }
                    // Facing only the big blind isn't facing a bet: folding there says nothing about folding to bets.
                    bool onlyTheBlind = before.Round == 1 && !before.Acted[DicePokerConstants.Other(seat)];
                    if (legal.ToCall > 0 && !onlyTheBlind)
                    {
                        FacedBets++;
                        if (action.Type == ActionType.Fold) FoldsToBets++;
                    }
                }
            }

            if (after.Result != null && after.Result.Reason == ResultReason.Showdown && before.Phase == Phase.Bet && OppAggression[1] > 0)
            {
                int opp = DicePokerConstants.Other(botSeat);
                int s = DiceOdds.Strength(after.Dice[opp]);
                ShownBets++;
                if (BotModel.Get().Percentile[s] < 0.4) ShownBluffs++;
            }
        }
    }
}
