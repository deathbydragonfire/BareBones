using System;
using System.Collections.Generic;

namespace DicePoker
{
    /// <summary>Game constants (spec §1).</summary>
    public static class DicePokerConstants
    {
        public const int StartingCoins = 100;
        /// <summary>
        /// Blinds posted at the start of each hand. The seat that acts first in round 1 posts the small blind; the
        /// other seat posts the big blind. The seats swap every hand.
        /// </summary>
        public const int SmallBlind = 2;
        public const int BigBlind = 5;
        public const int Dice = 5;
        public const int LogLength = 12;

        /// <summary>Seat 0 is the player.</summary>
        public const int PlayerSeat = 0;
        /// <summary>Seat 1 is the computer.</summary>
        public const int ComputerSeat = 1;

        /// <summary>Seat names used in log lines. The UI rewrites them as "You" / "Computer" (see <see cref="GameLog.Personalize"/>).</summary>
        public static readonly string[] SeatNames = { "Player 1", "Player 2" };

        public static int Other(int seat) => seat == 0 ? 1 : 0;
    }

    public enum Phase
    {
        Bet,
        Lock,
        HandOver,
        GameOver,
    }

    public enum ActionType
    {
        Lock,
        Check,
        Call,
        Raise,
        Fold,
    }

    /// <summary>A move by one seat. Use the static factories.</summary>
    public sealed class GameAction
    {
        public ActionType Type { get; }
        /// <summary>Lock only: which of the 5 dice to keep.</summary>
        public bool[] Keep { get; }
        /// <summary>Raise only: coins added on top of the call.</summary>
        public int Amount { get; }

        GameAction(ActionType type, bool[] keep = null, int amount = 0)
        {
            Type = type;
            Keep = keep;
            Amount = amount;
        }

        public static GameAction Lock(bool[] keep) => new GameAction(ActionType.Lock, keep == null ? null : (bool[])keep.Clone());
        public static GameAction Check() => new GameAction(ActionType.Check);
        public static GameAction Call() => new GameAction(ActionType.Call);
        /// <summary>A bet when there's nothing to call, a raise otherwise.</summary>
        public static GameAction Raise(int amount) => new GameAction(ActionType.Raise, amount: amount);
        public static GameAction Fold() => new GameAction(ActionType.Fold);

        public override string ToString()
        {
            switch (Type)
            {
                case ActionType.Lock: return "Lock(" + (Keep == null ? "null" : string.Join(",", Array.ConvertAll(Keep, k => k ? "1" : "0"))) + ")";
                case ActionType.Raise: return "Raise(" + Amount + ")";
                default: return Type.ToString();
            }
        }

        public override bool Equals(object obj)
        {
            if (!(obj is GameAction o) || o.Type != Type || o.Amount != Amount) return false;
            if (Keep == null || o.Keep == null) return Keep == o.Keep;
            if (Keep.Length != o.Keep.Length) return false;
            for (int i = 0; i < Keep.Length; i++) if (Keep[i] != o.Keep[i]) return false;
            return true;
        }

        public override int GetHashCode() => ((int)Type * 397) ^ Amount;
    }

    /// <summary>A rejected action (spec §5). The state is unchanged when this is thrown.</summary>
    public class RuleException : Exception
    {
        public RuleException(string message) : base(message) { }
    }

    /// <summary>Returns one die face, 1..6. Passed in everywhere so tests can feed fixed faces (spec §6).</summary>
    public delegate int DiceRoller();

    public static class DiceRollers
    {
        /// <summary>A roller backed by System.Random.</summary>
        public static DiceRoller FromRandom(Random random) => () => random.Next(1, 7);

        /// <summary>Returns the given faces in order, then repeats the last one. For tests.</summary>
        public static DiceRoller Sequence(params int[] faces)
        {
            int i = 0;
            return () => faces[Math.Min(i++, faces.Length - 1)];
        }
    }

    /// <summary>What one seat may do right now.</summary>
    public struct Legal
    {
        /// <summary>Lock phase: this seat still has to choose.</summary>
        public bool CanLock;
        /// <summary>Betting phase: it's this seat's turn.</summary>
        public bool YourTurn;
        public int ToCall;
        public bool CanCheck;
        public bool CanCall;
        public bool CanFold;
        /// <summary>0 = no raise possible.</summary>
        public int MaxRaise;

        public static readonly Legal None = default;
    }

    public enum ResultReason
    {
        Fold,
        Showdown,
    }

    /// <summary>How a hand ended.</summary>
    public sealed class HandResult
    {
        public ResultReason Reason;
        /// <summary>null = tie.</summary>
        public int? Winner;
        /// <summary>The pot actually won (after an uncalled bet went back).</summary>
        public int Pot;
        /// <summary>Both hands, at a showdown only; null after a fold.</summary>
        public HandValue[] Hands;

        public HandResult Clone() => new HandResult
        {
            Reason = Reason,
            Winner = Winner,
            Pot = Pot,
            Hands = Hands == null ? null : (HandValue[])Hands.Clone(),
        };
    }

    /// <summary>The full, authoritative game state (spec §3). Only the rules should change it.</summary>
    public sealed class GameState
    {
        public string[] Names = new string[2];
        /// <summary>Coins each seat holds, not counting the pot.</summary>
        public int[] Stacks = new int[2];
        /// <summary>Includes this round's bets and any odd coin carried over from a tie.</summary>
        public int Pot;
        public int HandNo;
        /// <summary>Opens betting round 1 this hand; alternates each hand.</summary>
        public int Opener;
        public Phase Phase;
        /// <summary>1 before the re-roll, 2 after.</summary>
        public int Round = 1;
        public int[][] Dice = { new int[0], new int[0] };
        /// <summary>Each seat's lock choice; null until they choose.</summary>
        public bool[][] Kept = new bool[2][];
        /// <summary>True once both have locked and the unlocked dice were re-rolled.</summary>
        public bool Rerolled;
        public int ToAct;
        /// <summary>Coins put in during the current betting round.</summary>
        public int[] RoundBets = new int[2];
        public bool[] Acted = new bool[2];
        public HandResult Result;
        /// <summary>Who has asked for the next hand.</summary>
        public bool[] Ready = new bool[2];
        public int? GameWinner;
        public List<string> Log = new List<string>();

        public GameState Clone() => new GameState
        {
            Names = (string[])Names.Clone(),
            Stacks = (int[])Stacks.Clone(),
            Pot = Pot,
            HandNo = HandNo,
            Opener = Opener,
            Phase = Phase,
            Round = Round,
            Dice = new[] { (int[])Dice[0].Clone(), (int[])Dice[1].Clone() },
            Kept = new[] { (bool[])Kept[0]?.Clone(), (bool[])Kept[1]?.Clone() },
            Rerolled = Rerolled,
            ToAct = ToAct,
            RoundBets = (int[])RoundBets.Clone(),
            Acted = (bool[])Acted.Clone(),
            Result = Result?.Clone(),
            Ready = (bool[])Ready.Clone(),
            GameWinner = GameWinner,
            Log = new List<string>(Log),
        };
    }
}
