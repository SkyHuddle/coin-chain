using System;

namespace CoinChain.Core
{
    /// <summary>
    /// The one currency, "savings" (cents), and what a level win pays (uiux-audit C.3). Shared by the game and the simulator,
    /// so Levels/economy-report.md and the win card always agree. Presentation-side economy only: no rule in Rules /
    /// LevelGame reads it, so levels, move limits and goals are untouched.
    /// <para>A first win pays three visible parts: level pay + the bills banked in the level (State.Banked: $1 per bill, x the
    /// streak multiplier) + change from moves (<see cref="ChangePerMove"/> per move left). A replay of a level already won pays
    /// level pay only (no farming of bills). A loss pays nothing.</para>
    /// </summary>
    public static class Economy
    {
        /// <summary>Cents paid for each move left at a first win ("moves become change").</summary>
        public const int ChangePerMove = 10;
        /// <summary>Daily Deal: bonus paid on the first win of the day, on top of level pay.</summary>
        public const int DailyBonus = 200;
        /// <summary>Daily Deal goal: bank this much on today's board within <see cref="DailyMoves"/> moves.</summary>
        public const int DailyTarget = 1200;
        public const int DailyMoves = 40;

        /// <summary>Level pay per first win, by place (levels 1-15, 16-30, 31-45, 46-60). Tuned with `Sim levels economy`.</summary>
        static readonly int[] PayByPlace = { 100, 150, 350, 400 };

        public static int LevelPay(int levelId)
        {
            int place = Math.Max(0, Math.Min(PayByPlace.Length - 1, (levelId - 1) / 15));
            return PayByPlace[place];
        }

        public struct Earnings
        {
            public int Pay, Bills, Change;
            public int Total => Pay + Bills + Change;
        }

        /// <summary>What a win pays. <paramref name="firstWin"/> = the level had not been won before.</summary>
        public static Earnings ForWin(int levelId, long banked, int movesLeft, bool firstWin)
        {
            var e = new Earnings { Pay = LevelPay(levelId) };
            if (firstWin)
            {
                e.Bills = (int)Math.Max(0, Math.Min(int.MaxValue / 2, banked));
                e.Change = Math.Max(0, movesLeft) * ChangePerMove;
            }
            return e;
        }

        /// <summary>Money text (uiux-audit G.1 rule 4, read with its own examples): whole dollars drop the cents ("$2", "$12"),
        /// anything else shows them ("$2.70", "$15.40"); under a dollar it is cents ("65¢").</summary>
        public static string Money(long cents, bool centsSign = false)
        {
            if (cents < 0) return "-" + Money(-cents, centsSign);
            if (centsSign && cents < 100) return cents + "¢";
            long d = cents / 100, c = cents % 100;
            return c == 0 ? "$" + d : "$" + d + "." + c.ToString("00");
        }
    }
}
