using System.Text.RegularExpressions;

namespace DicePoker
{
    /// <summary>Turns log lines written with "Player 1"/"Player 2" into the reader's side ("You"/"Computer"), as the web page does.</summary>
    public static class GameLog
    {
        static readonly Regex ThirdPersonVerb = new Regex(@"\bYou (checks|calls|bets|folds|wins|takes|re-rolls|posts)\b");
        static readonly Regex YouHas = new Regex(@"\bYou has\b");
        static readonly Regex CallAndRaises = new Regex(@"^(You call \d+ and) raises");

        public static string Personalize(string line, int mySeat = DicePokerConstants.PlayerSeat, string opponentName = "Computer")
        {
            string you = DicePokerConstants.SeatNames[mySeat];
            string them = DicePokerConstants.SeatNames[DicePokerConstants.Other(mySeat)];
            line = line.Replace(them, opponentName).Replace(you, "You");
            line = ThirdPersonVerb.Replace(line, m => "You " + m.Groups[1].Value.Substring(0, m.Groups[1].Value.Length - 1));
            line = YouHas.Replace(line, "You have", 1);
            int i = line.IndexOf(", You ");
            if (i >= 0) line = line.Substring(0, i) + ", you " + line.Substring(i + ", You ".Length);
            return CallAndRaises.Replace(line, "$1 raise", 1);
        }
    }
}
