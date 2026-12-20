using System.Linq;
using NUnit.Framework;
using static DicePoker.DiceRollers;

namespace DicePoker.Tests
{
    /// <summary>Ported from the web version's tests/dice-poker/rules.test.ts (spec §9.2).</summary>
    public class HandEvaluatorTests
    {
        static string Name(params int[] d) => HandEvaluator.Evaluate(d).Name;
        static int Cmp(int[] a, int[] b) => System.Math.Sign(HandEvaluator.Compare(HandEvaluator.Evaluate(a), HandEvaluator.Evaluate(b)));

        [Test]
        public void NamesEveryRank()
        {
            Assert.AreEqual("Five of a kind", Name(3, 3, 3, 3, 3));
            Assert.AreEqual("Four of a kind", Name(3, 3, 3, 3, 1));
            Assert.AreEqual("Full house", Name(3, 3, 3, 1, 1));
            Assert.AreEqual("Straight", Name(1, 2, 3, 4, 5));
            Assert.AreEqual("Straight", Name(2, 3, 4, 5, 6));
            Assert.AreEqual("Three of a kind", Name(3, 3, 3, 1, 6));
            Assert.AreEqual("Two pair", Name(3, 3, 1, 1, 6));
            Assert.AreEqual("Pair", Name(3, 3, 1, 2, 6));
            Assert.AreEqual("High die", Name(1, 2, 3, 4, 6));
        }

        [Test]
        public void PicksTheBestFiveFromMoreDice()
        {
            Assert.AreEqual("Five of a kind", Name(6, 6, 6, 6, 2, 2, 6));
            CollectionAssert.AreEqual(new[] { 6, 6, 6, 5, 5 }, HandEvaluator.Evaluate(new[] { 6, 6, 6, 5, 5, 2, 2, 1 }).Dice);
            CollectionAssert.AreEqual(new[] { 6, 5, 4, 3, 2 }, HandEvaluator.Evaluate(new[] { 1, 2, 3, 4, 5, 6, 1 }).Dice);
            CollectionAssert.AreEqual(new[] { 6, 6, 6, 6, 4 }, HandEvaluator.Evaluate(new[] { 4, 4, 4, 4, 6, 6, 6, 6 }).Dice);
            CollectionAssert.AreEqual(new[] { 6, 6, 5, 5, 2 }, HandEvaluator.Evaluate(new[] { 5, 5, 2, 2, 6, 6, 1 }).Dice);
        }

        [Test]
        public void OrdersRanksAndBreaksTiesOnValues()
        {
            Assert.AreEqual(1, Cmp(new[] { 3, 3, 3, 1, 1 }, new[] { 2, 3, 4, 5, 6 }));
            Assert.AreEqual(1, Cmp(new[] { 2, 3, 4, 5, 6 }, new[] { 1, 2, 3, 4, 5 }));
            Assert.AreEqual(1, Cmp(new[] { 6, 6, 1, 2, 3 }, new[] { 5, 5, 4, 3, 2 }));
            Assert.AreEqual(1, Cmp(new[] { 5, 5, 6, 3, 2 }, new[] { 5, 5, 4, 3, 2 }));
            Assert.AreEqual(0, Cmp(new[] { 5, 5, 6, 3, 2 }, new[] { 2, 6, 5, 3, 5 }));
        }

        [Test]
        public void RankCountsMatchTheSpec()
        {
            var counts = new int[8];
            AI.DiceOdds.EachRoll(5, faces => counts[(int)HandEvaluator.Evaluate(faces).Rank]++);
            CollectionAssert.AreEqual(new[] { 480, 3600, 1800, 1200, 240, 300, 150, 6 }, counts);
        }
    }

    public class GameFlowTests
    {
        static readonly bool[] All = { true, true, true, true, true };
        static readonly bool[] None = { false, false, false, false, false };

        // Ann (seat 0) rolls 6,6,2,3,4; Bo rolls 1,1,2,3,5.
        static GameState Start() => DicePokerRules.NewGame(Sequence(6, 6, 2, 3, 4, /* Bo */ 1, 1, 2, 3, 5), new[] { "Ann", "Bo" });

        static GameState Apply(GameState s, int seat, GameAction a, params int[] faces) =>
            DicePokerRules.ApplyAction(s, seat, a, Sequence(faces.Length > 0 ? faces : new[] { 1 }));

        static GameState CheckBoth(GameState s)
        {
            s = Apply(s, s.ToAct, GameAction.Check());
            return Apply(s, s.ToAct, GameAction.Check());
        }

        /// <summary>Round 1 with no raise: the small blind calls and the big blind checks.</summary>
        static GameState CallBlind(GameState s)
        {
            s = Apply(s, s.ToAct, GameAction.Call());
            return Apply(s, s.ToAct, GameAction.Check());
        }

        /// <summary>Both lock, then the re-rolled dice come from <paramref name="faces"/> (Ann's first).</summary>
        static GameState LockBoth(GameState s, bool[] a, bool[] b, params int[] faces)
        {
            s = Apply(s, 0, GameAction.Lock(a));
            return Apply(s, 1, GameAction.Lock(b), faces);
        }

        [Test]
        public void TheOpenerPostsTheSmallBlindAndMustAnswerTheBigBlind()
        {
            var s = Start();
            // Seat 0 opens the first hand: it posts the small blind, seat 1 the big blind.
            Assert.AreEqual(0, s.Opener);
            CollectionAssert.AreEqual(new[] { 98, 95 }, s.Stacks);
            Assert.AreEqual(7, s.Pot);
            CollectionAssert.AreEqual(new[] { 2, 5 }, s.RoundBets);
            CollectionAssert.AreEqual(new[] { 6, 6, 2, 3, 4 }, s.Dice[0]);
            CollectionAssert.AreEqual(new[] { 1, 1, 2, 3, 5 }, s.Dice[1]);
            Assert.AreEqual(Phase.Bet, s.Phase);
            Assert.AreEqual(1, s.Round);
            Assert.AreEqual(s.Opener, s.ToAct);
            var legal = DicePokerRules.LegalActions(s, 0);
            Assert.AreEqual(3, legal.ToCall);
            Assert.IsFalse(legal.CanCheck);
            Assert.IsTrue(legal.CanCall && legal.CanFold);
            StringAssert.Contains("Ann posts a 2-coin small blind, Bo posts a 5-coin big blind.", s.Log.Last());
        }

        [Test]
        public void AfterACallTheBlindMayCheckOrRaise()
        {
            var s = Apply(Start(), 0, GameAction.Call());
            Assert.AreEqual(Phase.Bet, s.Phase);
            Assert.AreEqual(1, s.ToAct);
            Assert.IsTrue(DicePokerRules.LegalActions(s, 1).CanCheck);
            Assert.AreEqual(10, s.Pot);

            var raised = Apply(s, 1, GameAction.Raise(10));
            Assert.AreEqual(10, DicePokerRules.LegalActions(raised, 0).ToCall);
            raised = Apply(raised, 0, GameAction.Call());
            Assert.AreEqual(Phase.Lock, raised.Phase);
            Assert.AreEqual(30, raised.Pot);

            var checkedBack = Apply(s, 1, GameAction.Check());
            Assert.AreEqual(Phase.Lock, checkedBack.Phase);
        }

        [Test]
        public void FoldingToTheBigBlindLosesTheSmallBlind()
        {
            var s = Apply(Start(), 0, GameAction.Fold());
            Assert.AreEqual(ResultReason.Fold, s.Result.Reason);
            Assert.AreEqual(1, s.Result.Winner);
            // The uncalled 3 of the big blind goes back; the big blind wins the 2 + 2 matched.
            Assert.AreEqual(4, s.Result.Pot);
            CollectionAssert.AreEqual(new[] { 98, 102 }, s.Stacks);
            Assert.AreEqual(0, s.Pot);
            StringAssert.Contains("Bo takes 4 coins", s.Log.Last());
        }

        [Test]
        public void GoesToLockPhaseAfterRoundOne()
        {
            var s = CallBlind(Start());
            Assert.AreEqual(Phase.Lock, s.Phase);
            Assert.IsTrue(DicePokerRules.LegalActions(s, 0).CanLock);
            Assert.IsTrue(DicePokerRules.LegalActions(s, 1).CanLock);
        }

        [Test]
        public void RerollsOnlyUnlockedDiceThenRoundTwoStartsWithTheOtherSeat()
        {
            var s = CallBlind(Start());
            s = Apply(s, 1, GameAction.Lock(new[] { true, true, false, false, false }));
            Assert.AreEqual(Phase.Lock, s.Phase);
            Assert.IsFalse(DicePokerRules.LegalActions(s, 1).CanLock);
            s = Apply(s, 0, GameAction.Lock(new[] { true, true, false, false, true }), 6, 5, /* Bo */ 1, 4, 4);
            CollectionAssert.AreEqual(new[] { 6, 6, 6, 5, 4 }, s.Dice[0]);
            CollectionAssert.AreEqual(new[] { 1, 1, 1, 4, 4 }, s.Dice[1]);
            Assert.AreEqual(Phase.Bet, s.Phase);
            Assert.AreEqual(2, s.Round);
            Assert.AreEqual(1 - s.Opener, s.ToAct);
        }

        [Test]
        public void RejectsBadLocksASecondLockAndBettingDuringLock()
        {
            var s = CallBlind(Start());
            Assert.Throws<RuleException>(() => Apply(s, 0, GameAction.Lock(new[] { true, true })));
            Assert.Throws<RuleException>(() => Apply(s, 0, GameAction.Lock(null)));
            Assert.Throws<RuleException>(() => Apply(s, 0, GameAction.Check()));
            s = Apply(s, 0, GameAction.Lock(All));
            Assert.Throws<RuleException>(() => Apply(s, 0, GameAction.Lock(None)));
        }

        [Test]
        public void RejectsLockingDuringBetting()
        {
            var s = Start();
            Assert.Throws<RuleException>(() => Apply(s, s.ToAct, GameAction.Lock(All)));
        }

        [Test]
        public void RejectedActionChangesNothing()
        {
            var s = Start();
            var before = s.Clone();
            Assert.Throws<RuleException>(() => Apply(s, 1 - s.ToAct, GameAction.Check()));
            CollectionAssert.AreEqual(before.Stacks, s.Stacks);
            Assert.AreEqual(before.Log.Count, s.Log.Count);
        }

        [Test]
        public void LockAllRerollsNothingLockNoneRerollsAll()
        {
            var s = LockBoth(CallBlind(Start()), All, None, 2, 2, 2, 2, 2);
            CollectionAssert.AreEqual(new[] { 6, 6, 2, 3, 4 }, s.Dice[0]);
            CollectionAssert.AreEqual(new[] { 2, 2, 2, 2, 2 }, s.Dice[1]);
        }

        [Test]
        public void BetsAcrossBothRoundsAndPaysTheWinnerAtShowdown()
        {
            var s = Start();
            int a = s.Opener, b = 1 - a;
            s = Apply(s, a, GameAction.Raise(10));
            s = Apply(s, b, GameAction.Call());
            Assert.AreEqual(Phase.Lock, s.Phase);
            CollectionAssert.AreEqual(new[] { 0, 0 }, s.RoundBets);
            s = LockBoth(s, All, All);
            s = Apply(s, b, GameAction.Raise(20));
            s = Apply(s, a, GameAction.Call());
            // Ann's pair of 6s beats Bo's pair of 1s.
            Assert.AreEqual(ResultReason.Showdown, s.Result.Reason);
            Assert.AreEqual(0, s.Result.Winner);
            // Ann paid the small blind + 3 + 10 + 20, Bo the big blind + 10 + 20.
            Assert.AreEqual(70, s.Result.Pot);
            CollectionAssert.AreEqual(new[] { 100 - 35 + 70, 100 - 35 }, s.Stacks);
            CollectionAssert.AreEqual(new[] { 0, 0 }, s.RoundBets);
        }

        [Test]
        public void CapsRaisesAtWhatTheOpponentCanCall()
        {
            var s = Start();
            int a = s.Opener;
            s.Stacks = new[] { a == 0 ? 50 : 4, a == 0 ? 4 : 50 };
            Assert.AreEqual(4, DicePokerRules.LegalActions(s, a).MaxRaise);
            Assert.Throws<RuleException>(() => Apply(s, a, GameAction.Raise(5)));
        }

        [Test]
        public void RejectsOutOfTurnAndAReRaiseMustBeAnswered()
        {
            var s = Start();
            int a = s.Opener, b = 1 - a;
            Assert.Throws<RuleException>(() => Apply(s, b, GameAction.Check()));
            s = Apply(s, a, GameAction.Raise(2));
            s = Apply(s, b, GameAction.Raise(3));
            var legal = DicePokerRules.LegalActions(s, a);
            Assert.AreEqual(3, legal.ToCall);
            Assert.IsFalse(legal.CanCheck);
            Assert.Throws<RuleException>(() => Apply(s, a, GameAction.Check()));
        }

        [Test]
        public void FoldReturnsTheUncalledBet()
        {
            var s = Start();
            int a = s.Opener, b = 1 - a;
            s = Apply(s, a, GameAction.Raise(4));
            s = Apply(s, b, GameAction.Fold());
            Assert.AreEqual(ResultReason.Fold, s.Result.Reason);
            Assert.AreEqual(a, s.Result.Winner);
            Assert.AreEqual(10, s.Result.Pot);
            Assert.AreEqual(105, s.Stacks[a]);
            Assert.AreEqual(95, s.Stacks[b]);
            StringAssert.Contains("takes 10 coins", s.Log.Last());
        }

        [Test]
        public void OnlyTheUncalledPartOfAReRaiseGoesBack()
        {
            var s = Start();
            int a = s.Opener, b = 1 - a;
            s = Apply(s, a, GameAction.Raise(10));
            s = Apply(s, b, GameAction.Raise(30));
            s = Apply(s, a, GameAction.Fold());
            Assert.AreEqual(b, s.Result.Winner);
            Assert.AreEqual(30, s.Result.Pot);
            Assert.AreEqual(95 - 10 + 30, s.Stacks[b]);
            Assert.AreEqual(85, s.Stacks[a]);
        }

        [Test]
        public void SplitsATieAndCarriesAnOddCoin()
        {
            // Both end with a straight to 6.
            var s = DicePokerRules.NewGame(Sequence(2, 3, 4, 5, 6, 6, 5, 4, 3, 2), new[] { "Ann", "Bo" });
            s = Apply(s, s.Opener, GameAction.Raise(3));
            s = Apply(s, s.ToAct, GameAction.Call());
            s = LockBoth(s, All, All);
            s = CheckBoth(s);
            Assert.IsNull(s.Result.Winner);
            CollectionAssert.AreEqual(new[] { 100, 100 }, s.Stacks);
            Assert.AreEqual(0, s.Pot);

            // A pot can only be odd if a coin was left over; force one to test the carry.
            s = DicePokerRules.NextHand(DicePokerRules.NextHand(s, 0, Sequence(1)), 1, Sequence(2, 3, 4, 5, 6, 6, 5, 4, 3, 2));
            s.Pot += 1;
            s = CheckBoth(LockBoth(CallBlind(s), All, All));
            CollectionAssert.AreEqual(new[] { 100, 100 }, s.Stacks);
            Assert.AreEqual(1, s.Pot);
            s = DicePokerRules.NextHand(DicePokerRules.NextHand(s, 0, Sequence(1)), 1, Sequence(1));
            Assert.AreEqual(1 + DicePokerConstants.SmallBlind + DicePokerConstants.BigBlind, s.Pot);
        }

        [Test]
        public void NextHandNeedsBothAlternatesOpenerAndEndsWhenASideCantAnte()
        {
            var s = Start();
            int firstOpener = s.Opener;
            s = Apply(s, s.ToAct, GameAction.Fold());
            s = DicePokerRules.NextHand(s, 0, Sequence(1));
            Assert.AreEqual(Phase.HandOver, s.Phase);
            s = DicePokerRules.NextHand(s, 1, Sequence(1));
            Assert.AreEqual(Phase.Bet, s.Phase);
            Assert.AreEqual(1 - firstOpener, s.Opener);
            Assert.AreEqual(1 - firstOpener, s.ToAct);

            s = Apply(s, s.ToAct, GameAction.Fold());
            s.Stacks = new[] { 4, 196 };
            s = DicePokerRules.NextHand(s, 0, Sequence(1));
            s = DicePokerRules.NextHand(s, 1, Sequence(1));
            Assert.AreEqual(Phase.GameOver, s.Phase);
            Assert.AreEqual(1, s.GameWinner);
        }

        [Test]
        public void RematchOnlyWhenTheGameIsOver()
        {
            var s = Start();
            Assert.Throws<RuleException>(() => DicePokerRules.Rematch(s, Sequence(1)));
            s = Apply(s, s.ToAct, GameAction.Fold());
            s.Stacks = new[] { 4, 196 };
            s = DicePokerRules.NextHand(DicePokerRules.NextHand(s, 0, Sequence(1)), 1, Sequence(1));
            s = DicePokerRules.Rematch(s, Sequence(1));
            Assert.AreEqual(1, s.HandNo);
            CollectionAssert.AreEqual(new[] { 98, 95 }, s.Stacks);
        }

        [Test]
        public void PersonalizesLogLines()
        {
            Assert.AreEqual("You check.", GameLog.Personalize("Player 1 checks."));
            Assert.AreEqual("Hand 2: Computer posts a 2-coin small blind, you post a 5-coin big blind. Both roll 5 dice hidden.",
                GameLog.Personalize("Hand 2: Player 2 posts a 2-coin small blind, Player 1 posts a 5-coin big blind. Both roll 5 dice hidden."));
            Assert.AreEqual("You fold. Computer takes back 5 coins.", GameLog.Personalize("Player 1 folds. Player 2 takes back 5 coins."));
            Assert.AreEqual("You call 3 and raise 4.", GameLog.Personalize("Player 1 calls 3 and raises 4."));
            Assert.AreEqual("You have chosen.", GameLog.Personalize("Player 1 has chosen."));
            Assert.AreEqual("Computer folds. You take 10 coins.", GameLog.Personalize("Player 2 folds. Player 1 takes 10 coins."));
            Assert.AreEqual("You re-roll 2, Computer re-rolls 3. Locked dice are revealed.",
                GameLog.Personalize("Player 1 re-rolls 2, Player 2 re-rolls 3. Locked dice are revealed."));
            Assert.AreEqual("Computer re-rolls 2, you re-roll 3. Locked dice are revealed.",
                GameLog.Personalize("Player 2 re-rolls 2, Player 1 re-rolls 3. Locked dice are revealed."));
        }
    }

    public class ViewForTests
    {
        static readonly bool[] All = { true, true, true, true, true };
        static readonly bool[] None = { false, false, false, false, false };

        // Ann 1,2,3,4,6; Bo 6,4,3,2,1.
        static GameState Start() => DicePokerRules.NewGame(Sequence(1, 2, 3, 4, 6, 6, 4, 3, 2, 1), new[] { "Ann", "Bo" });
        static GameState Apply(GameState s, int seat, GameAction a, params int[] faces) =>
            DicePokerRules.ApplyAction(s, seat, a, Sequence(faces.Length > 0 ? faces : new[] { 1 }));
        static GameState ToLock(GameState s)
        {
            s = Apply(s, s.ToAct, GameAction.Call());
            return Apply(s, s.ToAct, GameAction.Check());
        }
        static int?[] Hidden => new int?[] { null, null, null, null, null };

        [Test]
        public void HidesAllOpponentDiceInRoundOne()
        {
            var v = DicePokerRules.ViewFor(Start(), 0);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 6 }, v.You.Dice);
            CollectionAssert.AreEqual(Hidden, v.Them.Dice);
        }

        [Test]
        public void KeepsTheLockChoiceSecretUntilBothHaveChosen()
        {
            var s = Apply(ToLock(Start()), 1, GameAction.Lock(new[] { true, true, false, false, false }));
            var v = DicePokerRules.ViewFor(s, 0);
            Assert.IsTrue(v.Them.HasLocked);
            CollectionAssert.AreEqual(Hidden, v.Them.Dice);
            CollectionAssert.AreEqual(new[] { true, true, false, false, false }, DicePokerRules.ViewFor(s, 1).You.Kept);
        }

        [Test]
        public void AfterTheRerollShowsLockedDiceAndHidesRerolledOnes()
        {
            var s = ToLock(Start());
            s = Apply(s, 0, GameAction.Lock(None));
            s = Apply(s, 1, GameAction.Lock(new[] { true, true, false, false, false }), 5, 5, 5, 5, 5, /* Bo */ 2, 2, 2);
            CollectionAssert.AreEqual(new int?[] { 6, 4, null, null, null }, DicePokerRules.ViewFor(s, 0).Them.Dice);
            CollectionAssert.AreEqual(Hidden, DicePokerRules.ViewFor(s, 1).Them.Dice);
            CollectionAssert.AreEqual(new[] { 5, 5, 5, 5, 5 }, DicePokerRules.ViewFor(s, 0).You.Dice);
        }

        [Test]
        public void RevealsBothHandsAtShowdown()
        {
            var s = ToLock(Start());
            s = Apply(s, 0, GameAction.Lock(All));
            s = Apply(s, 1, GameAction.Lock(None), 6, 6, 6, 6, 6);
            s = Apply(s, s.ToAct, GameAction.Check());
            s = Apply(s, s.ToAct, GameAction.Check());
            var v = DicePokerRules.ViewFor(s, 0);
            CollectionAssert.AreEqual(new int?[] { 6, 6, 6, 6, 6 }, v.Them.Dice);
            Assert.AreEqual("Five of a kind", v.Result.Hands[1].Name);
        }

        [Test]
        public void KeepsRerolledDiceSecretAfterAFold()
        {
            var s = ToLock(Start());
            s = Apply(s, 0, GameAction.Lock(All));
            s = Apply(s, 1, GameAction.Lock(new[] { true, false, false, false, false }), 5);
            s = Apply(s, s.ToAct, GameAction.Fold());
            CollectionAssert.AreEqual(new int?[] { 6, null, null, null, null }, DicePokerRules.ViewFor(s, 0).Them.Dice);
            Assert.IsNull(DicePokerRules.ViewFor(s, 0).Result.Hands);
        }
    }
}
