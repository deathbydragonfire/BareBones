using System;
using System.Collections;
using System.Collections.Generic;
using DicePoker.AI;
using UnityEngine;

namespace DicePoker.Unity
{
    /// <summary>
    /// Runs one game of Dice Poker: the player (seat 0) against the computer (seat 1).
    ///
    /// It owns the real <see cref="GameState"/>, applies the player's actions, and plays the computer's moves after
    /// a short "thinking" pause (spec §8.7). The UI should read <see cref="PlayerView"/> only (never the full state),
    /// and listen to <see cref="StateChanged"/> and <see cref="ActionRejected"/>.
    /// </summary>
    public class DicePokerGame : MonoBehaviour
    {
        const int Player = DicePokerConstants.PlayerSeat;
        const int Computer = DicePokerConstants.ComputerSeat;

        [Tooltip("Shortest pause before each computer move, in seconds.")]
        [SerializeField] float botDelayMin = 0.9f;
        [Tooltip("Longest pause before each computer move, in seconds.")]
        [SerializeField] float botDelayMax = 1.8f;
        [Tooltip("Random seed for dice and computer choices. 0 = a different game every time.")]
        [SerializeField] int seed;
        [Tooltip("Start a game in Start(). Off by default: the player starts the first hand (the HUD's Start button calls StartNewGame()).")]
        [SerializeField] bool startAutomatically;

        GameState state;
        BotMemory botMemory = new BotMemory();
        System.Random random;
        DiceRoller roll;
        Coroutine botRoutine;

        /// <summary>Fired after every change to the game, with the player's view.</summary>
        public event Action<SeatView> StateChanged;
        /// <summary>Fired when a player action is rejected, with the reason (spec §5). Nothing changed.</summary>
        public event Action<string> ActionRejected;
        /// <summary>Fired once when a hand ends (fold or showdown).</summary>
        public event Action<HandResult> HandEnded;
        /// <summary>Fired once when the game ends, with the winning seat.</summary>
        public event Action<int> GameEnded;
        /// <summary>Fired with each computer action just before it's applied, e.g. to play an animation or a line of dialogue.</summary>
        public event Action<GameAction> ComputerActed;
        /// <summary>True while the computer is "thinking" before a move.</summary>
        public event Action<bool> ComputerThinking;

        /// <summary>Everything the player may see. Hidden computer dice are null.</summary>
        public SeatView PlayerView => state == null ? null : DicePokerRules.ViewFor(state, Player);
        /// <summary>False until the first game has been started.</summary>
        public bool HasStarted => state != null;
        /// <summary>What the player can do right now.</summary>
        public Legal PlayerLegal => state == null ? Legal.None : DicePokerRules.LegalActions(state, Player);
        /// <summary>The log, rewritten as "You" / "Computer".</summary>
        public IEnumerable<string> PersonalizedLog
        {
            get
            {
                if (state == null) yield break;
                foreach (var line in state.Log) yield return GameLog.Personalize(line);
            }
        }
        /// <summary>What the computer has learned about the player. Kept across rematches.</summary>
        public BotMemory BotMemory => botMemory;
        public bool IsComputerThinking => botRoutine != null;

        void Awake()
        {
            random = seed != 0 ? new System.Random(seed) : new System.Random();
            roll = DiceRollers.FromRandom(random);
            // Build the odds tables now so the computer's first move doesn't hitch.
            DiceOdds.Warm();
        }

        void Start()
        {
            if (startAutomatically) StartNewGame();
        }

        // ---------------------------------------------------------------- player API

        /// <summary>Starts a fresh game: 100 coins each. The computer keeps its memory of the player.</summary>
        public void StartNewGame()
        {
            StopBot();
            state = DicePokerRules.NewGame(roll);
            Changed(null);
        }

        public bool Check() => Act(GameAction.Check());
        public bool Call() => Act(GameAction.Call());
        /// <summary>Bet (nothing to call) or raise <paramref name="amount"/> coins on top of the call. 1..MaxRaise.</summary>
        public bool Raise(int amount) => Act(GameAction.Raise(amount));
        public bool Fold() => Act(GameAction.Fold());
        /// <summary>Lock in the dice marked true; the rest are re-rolled once both sides have chosen.</summary>
        public bool Lock(bool[] keep) => Act(GameAction.Lock(keep));

        /// <summary>Asks for the next hand. The computer readies itself after its pause.</summary>
        public bool NextHand() => Try(() =>
        {
            var before = state;
            state = DicePokerRules.NextHand(state, Player, roll);
            Changed(before);
        });

        /// <summary>A new game once this one is over. The computer keeps what it learned.</summary>
        public bool Rematch() => Try(() =>
        {
            StopBot();
            var before = state;
            state = DicePokerRules.Rematch(state, roll);
            Changed(before);
        });

        bool Act(GameAction action) => Try(() =>
        {
            var before = state;
            state = DicePokerRules.ApplyAction(before, Player, action, roll);
            botMemory.Observe(Computer, before, Player, action, state);
            Changed(before);
        });

        bool Try(Action body)
        {
            if (state == null)
            {
                ActionRejected?.Invoke("No game is running.");
                return false;
            }
            try
            {
                body();
                return true;
            }
            catch (RuleException e)
            {
                ActionRejected?.Invoke(e.Message);
                return false;
            }
        }

        // ---------------------------------------------------------------- flow

        void Changed(GameState before)
        {
            if (before != null && before.Phase != Phase.HandOver && state.Phase == Phase.HandOver)
            {
                HandEnded?.Invoke(state.Result);
                PlayResultSfx(state.Result);
            }
            if (before != null && before.Phase != Phase.GameOver && state.Phase == Phase.GameOver && state.GameWinner.HasValue)
                GameEnded?.Invoke(state.GameWinner.Value);
            StateChanged?.Invoke(PlayerView);
            WakeBot();
        }

        /// <summary>Sound effects for a finished hand: the pirate laughs when he wins, screams when the player wins.</summary>
        static void PlayResultSfx(HandResult result)
        {
            if (result == null || !result.Winner.HasValue) return; // tie: no reaction
            SfxManager.Play(result.Winner.Value == Computer ? "Laugh" : "PlayerWin");
        }

        bool BotIsDue()
        {
            if (state == null || state.Phase == Phase.GameOver) return false;
            if (state.Phase == Phase.HandOver) return !state.Ready[Computer];
            var legal = DicePokerRules.LegalActions(state, Computer);
            return legal.CanLock || legal.YourTurn;
        }

        void WakeBot()
        {
            if (botRoutine != null || !BotIsDue()) return;
            botRoutine = StartCoroutine(BotMove());
            ComputerThinking?.Invoke(true);
        }

        void StopBot()
        {
            if (botRoutine == null) return;
            StopCoroutine(botRoutine);
            botRoutine = null;
            ComputerThinking?.Invoke(false);
        }

        IEnumerator BotMove()
        {
            float lo = Mathf.Min(botDelayMin, botDelayMax);
            float hi = Mathf.Max(botDelayMin, botDelayMax);
            yield return new WaitForSeconds(lo + (float)random.NextDouble() * (hi - lo));
            botRoutine = null;
            ComputerThinking?.Invoke(false);
            if (!BotIsDue())
            {
                WakeBot();
                yield break;
            }

            var before = state;
            if (before.Phase == Phase.HandOver)
            {
                state = DicePokerRules.NextHand(before, Computer, roll);
            }
            else
            {
                var action = DicePokerBot.ChooseAction(DicePokerRules.ViewFor(before, Computer), botMemory, random.NextDouble);
                if (action == null) yield break;
                ComputerActed?.Invoke(action);
                state = DicePokerRules.ApplyAction(before, Computer, action, roll);
                botMemory.Observe(Computer, before, Computer, action, state);
            }
            Changed(before);
        }

        void OnDisable() => StopBot();
    }
}
