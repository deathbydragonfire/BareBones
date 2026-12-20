using System.Linq;
using static DicePoker.DicePokerConstants;

namespace DicePoker
{
    /// <summary>
    /// The rules of Dice Poker, ported from the web version's rules.ts.
    /// Every function is pure: it returns a new state and never changes the one passed in,
    /// so a rejected action (a <see cref="RuleException"/>) changes nothing.
    /// </summary>
    public static class DicePokerRules
    {
        // ---------------------------------------------------------------- game

        /// <summary>A new game: 100 coins each, and the first hand already dealt.</summary>
        /// <param name="opener">The seat that acts first in the first hand and posts the small blind; the other seat posts the big blind.</param>
        public static GameState NewGame(DiceRoller roll, string[] names = null, int opener = 0)
        {
            var s = new GameState
            {
                Names = (string[])(names ?? SeatNames).Clone(),
                Stacks = new[] { StartingCoins, StartingCoins },
                Phase = Phase.Bet,
                Round = 1,
            };
            StartHand(s, opener, roll);
            return s;
        }

        /// <summary>A new game with the same names, once the current one is over (spec §4.8).</summary>
        public static GameState Rematch(GameState state, DiceRoller roll)
        {
            if (state.Phase != Phase.GameOver) throw new RuleException("The game isn't over.");
            return NewGame(roll, state.Names);
        }

        public static Legal LegalActions(GameState s, int seat)
        {
            if (s.Phase == Phase.Lock) return s.Kept[seat] == null ? new Legal { CanLock = true } : Legal.None;
            if (s.Phase != Phase.Bet || s.ToAct != seat) return Legal.None;
            int opp = Other(seat);
            int toCall = s.RoundBets[opp] - s.RoundBets[seat];
            return new Legal
            {
                YourTurn = true,
                ToCall = toCall,
                CanCheck = toCall == 0,
                CanCall = toCall > 0,
                CanFold = true,
                // No side pots: never raise past what the opponent can call.
                MaxRaise = System.Math.Max(0, System.Math.Min(s.Stacks[seat] - toCall, s.Stacks[opp])),
            };
        }

        /// <summary>Applies one seat's action and returns the new state. Throws <see cref="RuleException"/> if it isn't allowed.</summary>
        public static GameState ApplyAction(GameState state, int seat, GameAction action, DiceRoller roll)
        {
            var legal = LegalActions(state, seat);
            var s = state.Clone();
            int opp = Other(seat);
            string who = s.Names[seat];

            if (s.Phase == Phase.Lock)
            {
                if (action.Type != ActionType.Lock) throw new RuleException("Choose which dice to lock in first.");
                if (!legal.CanLock) throw new RuleException("You've already chosen.");
                LockIn(s, seat, action.Keep, roll);
                return s;
            }

            if (action.Type == ActionType.Lock) throw new RuleException("It's not time to lock dice.");
            if (!legal.YourTurn) throw new RuleException("It's not your turn.");

            switch (action.Type)
            {
                case ActionType.Check:
                    if (!legal.CanCheck) throw new RuleException("You can't check: there's a bet to call.");
                    s.Acted[seat] = true;
                    AddLog(s, $"{who} checks.");
                    if (s.Acted[opp]) EndBetting(s);
                    else s.ToAct = opp;
                    break;

                case ActionType.Call:
                    if (!legal.CanCall) throw new RuleException("There's nothing to call.");
                    Pay(s, seat, legal.ToCall);
                    AddLog(s, $"{who} calls {legal.ToCall}.");
                    // Calling the big blind gives the big blind's seat its say: it may still check or raise.
                    if (s.Acted[opp]) EndBetting(s);
                    else
                    {
                        s.Acted[seat] = true;
                        s.ToAct = opp;
                    }
                    break;

                case ActionType.Raise:
                {
                    int n = action.Amount;
                    if (n < 1 || n > legal.MaxRaise)
                        throw new RuleException(legal.MaxRaise > 0 ? $"Raise between 1 and {legal.MaxRaise} coins." : "No raise is possible.");
                    Pay(s, seat, legal.ToCall + n);
                    s.Acted[seat] = true;
                    s.ToAct = opp;
                    AddLog(s, legal.ToCall > 0 ? $"{who} calls {legal.ToCall} and raises {n}." : $"{who} bets {n}.");
                    break;
                }

                case ActionType.Fold:
                {
                    // The part of the other seat's bet that nobody called goes back to them; they win the rest.
                    int uncalled = s.RoundBets[opp] - s.RoundBets[seat];
                    s.Stacks[opp] += uncalled;
                    s.Pot -= uncalled;
                    int pot = s.Pot;
                    s.Stacks[opp] += pot;
                    s.Pot = 0;
                    s.RoundBets = new int[2];
                    s.Result = new HandResult { Reason = ResultReason.Fold, Winner = opp, Pot = pot };
                    s.Phase = Phase.HandOver;
                    AddLog(s, pot > 0 ? $"{who} folds. {s.Names[opp]} takes {Coins(pot)}." : $"{who} folds. {s.Names[opp]} takes back {Coins(uncalled)}.");
                    break;
                }

                default:
                    throw new RuleException("Unknown action.");
            }
            return s;
        }

        /// <summary>A seat asks for the next hand; it starts once both have (spec §4.7).</summary>
        public static GameState NextHand(GameState state, int seat, DiceRoller roll)
        {
            if (state.Phase != Phase.HandOver) throw new RuleException("The hand isn't over yet.");
            var s = state.Clone();
            s.Ready[seat] = true;
            if (s.Ready[0] && s.Ready[1]) StartHand(s, Other(s.Opener), roll);
            return s;
        }

        /// <summary>What one seat is allowed to see (spec §4.4). The computer decides from this only.</summary>
        public static SeatView ViewFor(GameState s, int seat) => new SeatView(s, seat, LegalActions(s, seat));

        // ---------------------------------------------------------------- internals

        internal static string Coins(int n) => $"{n} {(n == 1 ? "coin" : "coins")}";

        static void AddLog(GameState s, string line)
        {
            s.Log.Add(line);
            if (s.Log.Count > LogLength) s.Log.RemoveRange(0, s.Log.Count - LogLength);
        }

        static int[] RollN(int n, DiceRoller roll)
        {
            var dice = new int[n];
            for (int i = 0; i < n; i++) dice[i] = roll();
            return dice;
        }

        static void StartBetting(GameState s, int round)
        {
            s.Phase = Phase.Bet;
            s.Round = round;
            s.RoundBets = new int[2];
            s.Acted = new bool[2];
            s.ToAct = round == 1 ? s.Opener : Other(s.Opener);
        }

        static void StartHand(GameState s, int opener, DiceRoller roll)
        {
            s.Result = null;
            s.Ready = new bool[2];
            s.Dice = new[] { new int[0], new int[0] };
            s.Kept = new bool[2][];
            s.Rerolled = false;
            s.RoundBets = new int[2];
            s.Acted = new bool[2];
            // Both seats need the big blind: one to post it, the other to be able to call it.
            if (s.Stacks[0] < BigBlind || s.Stacks[1] < BigBlind)
            {
                s.Phase = Phase.GameOver;
                s.GameWinner = s.Stacks[0] >= s.Stacks[1] ? 0 : 1;
                AddLog(s, $"{s.Names[s.GameWinner.Value]} wins the game!");
                return;
            }
            s.HandNo += 1;
            s.Opener = opener;
            // Seat 0's dice are rolled first, then seat 1's.
            var d0 = RollN(DicePokerConstants.Dice, roll);
            var d1 = RollN(DicePokerConstants.Dice, roll);
            s.Dice = new[] { d0, d1 };
            // The opener posts the small blind and the other seat the big blind. In round 1 the opener acts first,
            // facing the difference: call, raise or fold (losing the small blind).
            int big = Other(opener);
            StartBetting(s, 1);
            Pay(s, opener, SmallBlind);
            Pay(s, big, BigBlind);
            AddLog(s, $"Hand {s.HandNo}: {s.Names[opener]} posts a {SmallBlind}-coin small blind, {s.Names[big]} posts a {BigBlind}-coin big blind. Both roll 5 dice hidden.");
        }

        static void Pay(GameState s, int seat, int n)
        {
            s.Stacks[seat] -= n;
            s.RoundBets[seat] += n;
            s.Pot += n;
        }

        static void Showdown(GameState s)
        {
            var hands = new[] { HandEvaluator.Evaluate(s.Dice[0]), HandEvaluator.Evaluate(s.Dice[1]) };
            int c = HandEvaluator.Compare(hands[0], hands[1]);
            int? winner = c > 0 ? 0 : c < 0 ? 1 : (int?)null;
            int pot = s.Pot;
            if (winner == null)
            {
                int half = pot / 2;
                s.Stacks[0] += half;
                s.Stacks[1] += half;
                s.Pot = pot - 2 * half;
                string carry = s.Pot > 0 ? " The odd coin carries over to the next hand." : "";
                AddLog(s, $"Showdown: tie with {hands[0].Name}. The {Coins(pot)} pot is split.{carry}");
            }
            else
            {
                s.Stacks[winner.Value] += pot;
                s.Pot = 0;
                AddLog(s, $"Showdown: {s.Names[winner.Value]} wins {Coins(pot)} with {hands[winner.Value].Name}.");
            }
            s.RoundBets = new int[2];
            s.Result = new HandResult { Reason = ResultReason.Showdown, Winner = winner, Pot = pot, Hands = hands };
            s.Phase = Phase.HandOver;
        }

        /// <summary>A betting round is over: move on to the re-roll, or to the showdown.</summary>
        static void EndBetting(GameState s)
        {
            if (s.Round == 2)
            {
                Showdown(s);
                return;
            }
            s.Phase = Phase.Lock;
            s.RoundBets = new int[2];
            s.Acted = new bool[2];
        }

        static void LockIn(GameState s, int seat, bool[] keep, DiceRoller roll)
        {
            if (keep == null || keep.Length != DicePokerConstants.Dice) throw new RuleException("Choose which of your 5 dice to lock in.");
            s.Kept[seat] = (bool[])keep.Clone();
            int opp = Other(seat);
            if (s.Kept[opp] == null)
            {
                AddLog(s, $"{s.Names[seat]} has chosen.");
                return;
            }
            // Both have chosen: re-roll every unlocked die in place, seat 0 first, positions 0 → 4.
            for (int p = 0; p < 2; p++)
                for (int i = 0; i < s.Dice[p].Length; i++)
                    if (!s.Kept[p][i]) s.Dice[p][i] = roll();
            s.Rerolled = true;
            int Rerolls(int p) => s.Kept[p].Count(k => !k);
            AddLog(s, $"{s.Names[0]} re-rolls {Rerolls(0)}, {s.Names[1]} re-rolls {Rerolls(1)}. Locked dice are revealed.");
            StartBetting(s, 2);
        }
    }
}
