using System.Linq;
using UnityEngine;

namespace DicePoker.Unity
{
    /// <summary>
    /// A temporary on-screen panel for playing <see cref="DicePokerGame"/> before the real scene UI exists.
    /// Add it next to a DicePokerGame. Remove it once the real UI is in.
    /// </summary>
    [RequireComponent(typeof(DicePokerGame))]
    public class DicePokerDebugGUI : MonoBehaviour
    {
        DicePokerGame game;
        readonly bool[] keep = new bool[DicePokerConstants.Dice];
        string raiseText = "5";
        string message = "";
        bool thinking;

        void Awake()
        {
            game = GetComponent<DicePokerGame>();
            game.ActionRejected += m => message = m;
            game.StateChanged += _ => message = "";
            game.ComputerThinking += t => thinking = t;
        }

        void OnGUI()
        {
            var v = game.PlayerView;
            if (v == null) return;
            var legal = v.Legal;

            GUILayout.BeginArea(new Rect(10, 10, 460, Screen.height - 20), GUI.skin.box);
            GUILayout.Label($"Hand {v.HandNo}   Round {v.Round}   Phase {v.Phase}   Pot {v.Pot}");
            GUILayout.Label($"You: {v.You.Stack} coins (bet {v.You.RoundBet})   Computer: {v.Them.Stack} coins (bet {v.Them.RoundBet})");
            GUILayout.Label("Computer dice: " + string.Join(" ", v.Them.Dice.Select(d => d.HasValue ? d.Value.ToString() : "?"))
                            + (v.Phase == Phase.Lock && v.Them.HasLocked ? "   (has chosen)" : "")
                            + (thinking ? "   …thinking" : ""));

            GUILayout.BeginHorizontal();
            GUILayout.Label("Your dice:", GUILayout.Width(70));
            for (int i = 0; i < v.You.Dice.Length; i++)
            {
                bool locked = v.You.Kept != null ? v.You.Kept[i] : keep[i];
                string label = v.You.Dice[i] + (locked ? "*" : "");
                if (GUILayout.Button(label, GUILayout.Width(40)) && legal.CanLock) keep[i] = !keep[i];
            }
            GUILayout.EndHorizontal();
            if (v.Phase == Phase.Lock) GUILayout.Label("Click dice to toggle lock (*), then Lock in.");

            GUILayout.BeginHorizontal();
            GUI.enabled = legal.CanLock;
            if (GUILayout.Button("Lock in") && game.Lock(keep))
                for (int i = 0; i < keep.Length; i++) keep[i] = false;
            GUI.enabled = legal.CanCheck;
            if (GUILayout.Button("Check")) game.Check();
            GUI.enabled = legal.CanCall;
            if (GUILayout.Button($"Call {legal.ToCall}")) game.Call();
            GUI.enabled = legal.MaxRaise > 0;
            raiseText = GUILayout.TextField(raiseText, GUILayout.Width(40));
            if (GUILayout.Button(legal.ToCall > 0 ? $"Raise (max {legal.MaxRaise})" : $"Bet (max {legal.MaxRaise})"))
                game.Raise(int.TryParse(raiseText, out int n) ? n : 0);
            GUI.enabled = legal.CanFold;
            if (GUILayout.Button("Fold")) game.Fold();
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            if (v.Phase == Phase.HandOver && GUILayout.Button("Next hand")) game.NextHand();
            if (v.Phase == Phase.GameOver && GUILayout.Button("Rematch")) game.Rematch();

            if (v.Result?.Hands != null)
                GUILayout.Label($"You: {v.Result.Hands[0]}   Computer: {v.Result.Hands[1]}");
            if (!string.IsNullOrEmpty(message)) GUILayout.Label("<color=orange>" + message + "</color>");

            GUILayout.Space(8);
            foreach (var line in game.PersonalizedLog) GUILayout.Label(line);
            GUILayout.EndArea();
        }
    }
}
