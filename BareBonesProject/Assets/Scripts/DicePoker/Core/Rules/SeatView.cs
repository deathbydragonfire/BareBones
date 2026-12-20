using System.Collections.Generic;
using static DicePoker.DicePokerConstants;

namespace DicePoker
{
    /// <summary>
    /// A read-only snapshot of what one seat may see (spec §4.4). Hidden opponent dice are null.
    /// Build it with <see cref="DicePokerRules.ViewFor"/>. All arrays are copies, so changing them
    /// can't touch the real game.
    /// </summary>
    public sealed class SeatView
    {
        public sealed class Own
        {
            public string Name;
            public int Stack;
            public int[] Dice;
            /// <summary>Your lock choice; null until you choose.</summary>
            public bool[] Kept;
            public int RoundBet;
        }

        public sealed class Opponent
        {
            public string Name;
            public int Stack;
            /// <summary>null for each die you can't see: all of them before the re-roll, the re-rolled ones after.</summary>
            public int?[] Dice;
            /// <summary>Whether they have chosen their locks; which ones stays secret until both have.</summary>
            public bool HasLocked;
            public int RoundBet;
        }

        public int Seat { get; }
        public Phase Phase { get; }
        public int Round { get; }
        public int HandNo { get; }
        public int Pot { get; }
        public int ToAct { get; }
        /// <summary>The seat that posted this hand's big blind (the other posted the small blind and acts first).</summary>
        public int BigBlindSeat { get; }
        public Own You { get; }
        public Opponent Them { get; }
        public Legal Legal { get; }
        /// <summary>Hands are left out unless the hand ended in a showdown.</summary>
        public HandResult Result { get; }
        public IReadOnlyList<bool> Ready { get; }
        public int? GameWinner { get; }
        public IReadOnlyList<string> Log { get; }

        internal SeatView(GameState s, int seat, Legal legal)
        {
            int opp = Other(seat);
            bool revealed = s.Result != null && s.Result.Reason == ResultReason.Showdown;
            var result = s.Result?.Clone();
            if (result != null && !revealed) result.Hands = null;
            var oppKept = s.Kept[opp];

            var oppDice = new int?[s.Dice[opp].Length];
            for (int i = 0; i < oppDice.Length; i++)
                oppDice[i] = revealed || (s.Rerolled && oppKept != null && oppKept[i]) ? s.Dice[opp][i] : (int?)null;

            Seat = seat;
            Phase = s.Phase;
            Round = s.Round;
            HandNo = s.HandNo;
            Pot = s.Pot;
            ToAct = s.ToAct;
            BigBlindSeat = Other(s.Opener);
            You = new Own
            {
                Name = s.Names[seat],
                Stack = s.Stacks[seat],
                Dice = (int[])s.Dice[seat].Clone(),
                Kept = (bool[])s.Kept[seat]?.Clone(),
                RoundBet = s.RoundBets[seat],
            };
            Them = new Opponent
            {
                Name = s.Names[opp],
                Stack = s.Stacks[opp],
                Dice = oppDice,
                HasLocked = oppKept != null,
                RoundBet = s.RoundBets[opp],
            };
            Legal = legal;
            Result = result;
            Ready = (bool[])s.Ready.Clone();
            GameWinner = s.GameWinner;
            Log = s.Log.ToArray();
        }
    }
}
