using System;
using System.Linq;
using DicePoker.AI;
using NUnit.Framework;
using static DicePoker.DiceRollers;

namespace DicePoker.Tests
{
    /// <summary>Ported from the web version's tests/dice-poker/bot.test.ts, plus the reference values in spec §9.1.</summary>
    public class BotTests
    {
        static readonly bool[] All = { true, true, true, true, true };

        /// <summary>The same seeded generator as the web tests (an LCG), so failures repeat.</summary>
        static Func<double> Seeded(uint seed)
        {
            uint s = seed;
            return () =>
            {
                s = unchecked(s * 1664525u + 1013904223u);
                return s / 4294967296.0;
            };
        }

        static GameState Apply(GameState s, int seat, GameAction a, params int[] faces) =>
            DicePokerRules.ApplyAction(s, seat, a, Sequence(faces.Length > 0 ? faces : new[] { 1 }));

        /// <summary>A game at betting round 2 with the given final dice, and the opponent's locked dice.</summary>
        static GameState RoundTwo(int[] bot, int[] opp, bool[] oppKeep)
        {
            var s = DicePokerRules.NewGame(Sequence(bot.Concat(opp).ToArray()), new[] { "Bot", "Human" });
            s = Apply(s, s.ToAct, GameAction.Call());
            s = Apply(s, s.ToAct, GameAction.Check());
            s = Apply(s, 0, GameAction.Lock(All));
            // The opponent's re-rolled dice come back as the same faces, so the hand is known.
            var rerolled = opp.Where((_, i) => !oppKeep[i]).ToArray();
            return Apply(s, 1, GameAction.Lock(oppKeep), rerolled);
        }

        static GameAction Act(GameState s, int seat, BotMemory m = null) =>
            DicePokerBot.ChooseAction(DicePokerRules.ViewFor(s, seat), m ?? new BotMemory(), () => 0.99);

        // ---------------------------------------------------------------- odds

        [Test]
        public void HasOneStrengthLevelPerHand()
        {
            Assert.AreEqual(252, DiceOdds.Hands.Count);
            Assert.AreEqual(252, DiceOdds.Levels);
        }

        [Test]
        public void CountsFinalHandChancesExactly()
        {
            Assert.AreEqual(1, DiceOdds.FinalDist(new int[0]).Sum(), 1e-10);
            Assert.AreEqual(1, DiceOdds.FinalDist(new[] { 6, 6 }).Sum(), 1e-10);
            // Four 6s plus one die: one in six makes five of a kind.
            var d = DiceOdds.FinalDist(new[] { 6, 6, 6, 6 });
            Assert.AreEqual(1.0 / 6, d[d.Length - 1], 1e-10);
        }

        [Test]
        public void AHandAgainstItselfIsAnEvenChance()
        {
            var d = DiceOdds.FinalDist(new[] { 3, 4 });
            Assert.AreEqual(0.5, DiceOdds.WinChance(d, d), 1e-10);
        }

        [Test]
        public void WinChanceMatchesReferenceValues()
        {
            var anyone = DiceOdds.FinalDist(new int[0]);
            Assert.AreEqual(0.9980, DiceOdds.WinChance(DiceOdds.FinalDist(new[] { 6, 6, 6, 6 }), anyone), 5e-5);
            Assert.AreEqual(0.6669, DiceOdds.WinChance(DiceOdds.FinalDist(new[] { 4, 4 }), anyone), 5e-5);
            Assert.AreEqual(0.8333, DiceOdds.WinChance(DiceOdds.FinalDist(new[] { 2, 3, 4, 5, 6 }), DiceOdds.FinalDist(new[] { 1, 1 })), 5e-5);
        }

        [TestCase(new[] { 6, 6, 6, 6, 1 }, "11110", 0.9980)]
        [TestCase(new[] { 2, 3, 4, 5, 6 }, "11111", 0.9336)]
        [TestCase(new[] { 5, 5, 5, 2, 2 }, "11111", 0.9690)]
        [TestCase(new[] { 4, 4, 1, 2, 6 }, "11000", 0.6669)]
        [TestCase(new[] { 1, 2, 3, 4, 6 }, "00001", 0.5373)]
        [TestCase(new[] { 3, 3, 5, 5, 1 }, "11110", 0.7587)]
        [TestCase(new[] { 6, 5, 3, 2, 1 }, "10000", 0.5373)]
        [TestCase(new[] { 1, 1, 2, 2, 3 }, "11110", 0.6700)]
        public void LocksLikeTheReference(int[] dice, string lockFlags, double chance)
        {
            var best = DiceOdds.BestLock(dice, DiceOdds.FinalDist(new int[0]));
            Assert.AreEqual(lockFlags, string.Concat(best.Keep.Select(k => k ? "1" : "0")));
            Assert.AreEqual(chance, best.Chance, 5e-5);
        }

        // ---------------------------------------------------------------- decisions

        [Test]
        public void CallsOrRaisesWithFiveOfAKind()
        {
            // Bot (seat 0) has five 6s; the opponent shows a pair and re-rolled three.
            var s = RoundTwo(new[] { 6, 6, 6, 6, 6 }, new[] { 2, 2, 1, 3, 4 }, new[] { true, true, false, false, false });
            Assert.AreEqual(1, s.ToAct);
            s = Apply(s, 1, GameAction.Raise(20));
            var a = Act(s, 0);
            Assert.That(a.Type == ActionType.Call || a.Type == ActionType.Raise, a.ToString());
        }

        [Test]
        public void FoldsAHopelessHandToABigBet()
        {
            // Bot has high die; the opponent shows four 6s.
            var s = RoundTwo(new[] { 1, 2, 3, 4, 6 }, new[] { 6, 6, 6, 6, 2 }, new[] { true, true, true, true, false });
            s = Apply(s, 1, GameAction.Raise(40));
            Assert.AreEqual(GameAction.Fold(), Act(s, 0));
        }

        [Test]
        public void ChecksRatherThanFoldsWhenNothingIsDue()
        {
            var s = RoundTwo(new[] { 1, 2, 3, 4, 6 }, new[] { 6, 6, 6, 6, 2 }, new[] { true, true, true, true, false });
            s = Apply(s, 1, GameAction.Check());
            Assert.AreEqual(GameAction.Check(), Act(s, 0));
        }

        [Test]
        public void PlaysMostHandsAgainstTheBlind()
        {
            var rand = Seeded(3);
            DiceRoller roll = () => 1 + (int)Math.Floor(rand() * 6);
            int folds = 0, hands = 2000;
            for (int h = 0; h < hands; h++)
            {
                var s = DicePokerRules.NewGame(roll, null, opener: h % 2);
                if (Act(s, s.Opener).Type == ActionType.Fold) folds++;
            }
            double share = (double)folds / hands;
            // On the small blind it gives up only its worst hands.
            Assert.That(share, Is.InRange(0.03, 0.2));
        }

        [Test]
        public void DecidesFromItsOwnViewOnly()
        {
            var v = DicePokerRules.ViewFor(RoundTwo(new[] { 6, 6, 6, 6, 6 }, new[] { 2, 2, 1, 3, 4 }, new[] { true, true, false, false, false }), 0);
            CollectionAssert.AreEqual(new int?[] { 2, 2, null, null, null }, v.Them.Dice);
        }

        // ---------------------------------------------------------------- self-play

        /// <summary>Two bots play whole games; every move must be legal and every game must end.</summary>
        [Test]
        public void SelfPlayOnlyMakesLegalMovesAndGamesFinish()
        {
            var rand = Seeded(7);
            DiceRoller roll = () => 1 + (int)Math.Floor(rand() * 6);
            int hands = 0;
            for (int g = 0; g < 6; g++)
            {
                var s = DicePokerRules.NewGame(roll, new[] { "A", "B" });
                var mem = new[] { new BotMemory(), new BotMemory() };
                for (int step = 0; step < 20000 && s.Phase != Phase.GameOver; step++)
                {
                    if (s.Phase == Phase.HandOver)
                    {
                        hands++;
                        s = DicePokerRules.NextHand(DicePokerRules.NextHand(s, 0, roll), 1, roll);
                        continue;
                    }
                    bool moved = false;
                    for (int seat = 0; seat < 2; seat++)
                    {
                        var action = DicePokerBot.ChooseAction(DicePokerRules.ViewFor(s, seat), mem[seat], rand);
                        if (action == null) continue;
                        var after = DicePokerRules.ApplyAction(s, seat, action, roll); // throws on an illegal move
                        mem[0].Observe(0, s, seat, action, after);
                        mem[1].Observe(1, s, seat, action, after);
                        s = after;
                        moved = true;
                        break;
                    }
                    Assert.IsTrue(moved);
                }
                Assert.AreEqual(Phase.GameOver, s.Phase);
                Assert.AreEqual(200, s.Stacks[0] + s.Stacks[1] + s.Pot);
            }
            Assert.Greater(hands, 6);
        }

        // ---------------------------------------------------------------- against a bully

        /// <summary>
        /// A bully who plays like the bot, except that every check becomes a bet of <paramref name="size"/> × the pot.
        /// Plays single hands from fresh 100-coin stacks; reports the bot's average result per hand and how often it
        /// folded when facing a bet bigger than the pot.
        /// </summary>
        static (double perHand, double foldShare) PlayBully(double size, int handsToPlay)
        {
            var rand = Seeded(5);
            DiceRoller roll = () => 1 + (int)Math.Floor(rand() * 6);
            var botMem = new BotMemory();
            var bullyMem = new BotMemory();
            var bullyRand = Seeded(99);
            double total = 0;
            int faced = 0, folded = 0;
            for (int h = 0; h < handsToPlay; h++)
            {
                var s = DicePokerRules.NewGame(roll, new[] { "Bot", "Bully" }, opener: h % 2);
                s.HandNo = h + 1;
                while (s.Phase != Phase.HandOver)
                {
                    int seat = 0;
                    var action = DicePokerBot.ChooseAction(DicePokerRules.ViewFor(s, 0), botMem, rand);
                    if (action != null)
                    {
                        var v = DicePokerRules.ViewFor(s, 0);
                        if (v.Legal.ToCall > v.Pot - v.Legal.ToCall)
                        {
                            faced++;
                            if (action.Type == ActionType.Fold) folded++;
                        }
                    }
                    else
                    {
                        seat = 1;
                        var v = DicePokerRules.ViewFor(s, 1);
                        action = DicePokerBot.ChooseAction(v, bullyMem, bullyRand);
                        if (action.Type == ActionType.Check && v.Legal.MaxRaise > 0)
                        {
                            double want = double.IsInfinity(size) ? double.MaxValue : Math.Floor(v.Pot * size + 0.5);
                            action = GameAction.Raise((int)Math.Max(1, Math.Min(v.Legal.MaxRaise, want)));
                        }
                    }
                    var after = DicePokerRules.ApplyAction(s, seat, action, roll);
                    botMem.Observe(0, s, seat, action, after);
                    bullyMem.Observe(1, s, seat, action, after);
                    s = after;
                }
                total += s.Stacks[0] - 100;
            }
            return (total / handsToPlay, (double)folded / faced);
        }

        [Test]
        public void KeepsCallingBigBetsAndBullyingDoesntPay()
        {
            var r = PlayBully(3, 1500);
            // A bet of 3× the pot only has to be called with the best quarter of hands (minimum defence). The small
            // blind plays almost every hand, so plenty of weak hands meet these bets and rightly fold; what matters is
            // that it still defends its good hands and that bullying loses.
            Assert.Less(r.foldShare, 0.85);
            Assert.Greater(r.perHand, 0);
        }

        [Test]
        public void AnAllInEveryCheckDoesntPayEither()
        {
            Assert.Greater(PlayBully(double.PositiveInfinity, 1500).perHand, 0);
        }
    }
}
