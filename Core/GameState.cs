using System;

namespace CoinChain.Core
{
    /// <summary>Supplies refill coins instead of the seeded stream (tests, tutorials, scripted boards).</summary>
    public interface IRefillSource
    {
        int NextCoin(GameState state, int cell);
    }

    /// <summary>
    /// Complete, cloneable game state. Everything random (refills, reshuffles, vault moves) comes from <see cref="RngState"/>,
    /// so a clone replays identically. Cell values: 0 = empty (transient), &gt;0 = coin value,
    /// <see cref="Unknown"/> = a refilled coin whose value a look-ahead is not allowed to know.
    /// </summary>
    public sealed class GameState
    {
        public const int Unknown = -1;

        public readonly GameConfig Config;
        public readonly Topology Topo;
        public readonly int[] Cells;
        public ulong RngState;

        /// <summary>Cell of the coin created by the previous move (variant C "hot" coin); -1 if none.</summary>
        public int HotCell = -1;
        public int Streak;
        public ulong VaultMask;

        public long Banked;
        public long VaultBonusBanked;
        public int MovesPlayed;
        /// <summary>Ordinary dead boards: a move left no valid move, but the coins on the board could form one if rearranged
        /// (fixed by reshuffling).</summary>
        public int DeadBoards;
        /// <summary>Composition-dead boards: a move left no valid move AND no arrangement of the coin multiset could hold one
        /// (e.g. dimes with no nickels under FourQuarters). Fixed by a seeded redraw of the whole board. Not included in DeadBoards.</summary>
        public int CompositionDeads;
        public int Shuffles;
        /// <summary>Whole-board redraws (composition-dead boards, plus the 200-failed-shuffles safety net).</summary>
        public int Redraws;
        public int InitialShuffles;
        /// <summary>Initial board was composition-dead and was redrawn (counted per game, not per move).</summary>
        public int InitialCompositionDeads;

        /// <summary>
        /// Look-ahead copy: refills become <see cref="Unknown"/>, vault tiles that move are dropped,
        /// no dead-board reshuffle, and the RNG stream is never touched.
        /// </summary>
        public bool Lookahead;

        /// <summary>Optional scripted refills (not cloned into look-ahead behaviour; look-ahead always uses Unknown).</summary>
        public IRefillSource RefillOverride;

        // ---- level rules (all default to "off": zero masks, null streams) ----

        /// <summary>Crated coins (bit per cell). A crated coin cannot be part of a path and does not fall; it opens (bit cleared)
        /// when a move's path includes an orthogonally adjacent cell.</summary>
        public ulong CrateMask;
        /// <summary>Level deposit tiles (bit per cell; distinct from variant-B <see cref="VaultMask"/>). A tile is cleared (bit
        /// cleared) when a merge (sum &lt; 100) places its coin on it. Tiles never move.</summary>
        public ulong TileMask;
        /// <summary>Per-column refill streams (one xorshift state per column), or null = the single <see cref="RngState"/>
        /// stream (default, Endless). With column streams the k-th coin entering a column is the same on every attempt,
        /// whatever the move order. Reshuffles / redraws still use <see cref="RngState"/>.</summary>
        public ulong[] ColumnRng;

        /// <summary>Tiles cleared so far.</summary>
        public int TilesCleared;
        /// <summary>Crates opened so far.</summary>
        public int CratesOpened;
        /// <summary>Coins created by merges, by value: index 0 = 5c, 1 = 10c, 2 = 25c, 3 = 50c. Use <see cref="CoinsMade"/>.</summary>
        public readonly int[] Made = new int[4];
        /// <summary>Bars banked, by the streak they were banked at (index = streak, capped at 7; index 0 unused).
        /// Use <see cref="BarsAtLeast"/>.</summary>
        public readonly int[] BarsByStreak = new int[8];

        public GameState(GameConfig config, Topology topo)
        {
            Config = config;
            Topo = topo;
            Cells = new int[topo.Count];
        }

        public int Width => Topo.Width;
        public int Height => Topo.Height;

        public int this[int col, int row]
        {
            get { return Cells[row * Topo.Width + col]; }
            set { Cells[row * Topo.Width + col] = value; }
        }

        public bool IsVault(int cell) { return ((VaultMask >> cell) & 1UL) != 0; }
        public bool IsCrate(int cell) { return ((CrateMask >> cell) & 1UL) != 0; }
        public bool IsTile(int cell) { return ((TileMask >> cell) & 1UL) != 0; }
        public bool IsHole(int cell) { return Topo.IsHole(cell); }

        /// <summary>Index into <see cref="Made"/> for a coin value, or -1.</summary>
        public static int MadeIndex(int value)
        {
            switch (value)
            {
                case 5: return 0;
                case 10: return 1;
                case 25: return 2;
                case 50: return 3;
                default: return -1;
            }
        }

        /// <summary>Coins of this value created by merges so far.</summary>
        public int CoinsMade(int value)
        {
            int i = MadeIndex(value);
            return i < 0 ? 0 : Made[i];
        }

        /// <summary>Bars banked at streak &gt;= minStreak so far.</summary>
        public int BarsAtLeast(int minStreak)
        {
            int n = 0;
            for (int k = minStreak < 1 ? 1 : minStreak; k < BarsByStreak.Length; k++) n += BarsByStreak[k];
            return n;
        }

        public GameState Clone()
        {
            var s = new GameState(Config, Topo);
            s.CopyFrom(this);
            return s;
        }

        /// <summary>Allocation-free copy (both states must share config/topology).</summary>
        public void CopyFrom(GameState o)
        {
            if (o.Topo.Count != Topo.Count) throw new ArgumentException("Topology mismatch");
            Array.Copy(o.Cells, Cells, Cells.Length);
            RngState = o.RngState;
            HotCell = o.HotCell;
            Streak = o.Streak;
            VaultMask = o.VaultMask;
            Banked = o.Banked;
            VaultBonusBanked = o.VaultBonusBanked;
            MovesPlayed = o.MovesPlayed;
            DeadBoards = o.DeadBoards;
            CompositionDeads = o.CompositionDeads;
            Shuffles = o.Shuffles;
            Redraws = o.Redraws;
            InitialShuffles = o.InitialShuffles;
            InitialCompositionDeads = o.InitialCompositionDeads;
            Lookahead = o.Lookahead;
            RefillOverride = o.RefillOverride;
            CrateMask = o.CrateMask;
            TileMask = o.TileMask;
            if (o.ColumnRng == null) ColumnRng = null;
            else
            {
                if (ColumnRng == null || ColumnRng.Length != o.ColumnRng.Length) ColumnRng = new ulong[o.ColumnRng.Length];
                Array.Copy(o.ColumnRng, ColumnRng, ColumnRng.Length);
            }
            TilesCleared = o.TilesCleared;
            CratesOpened = o.CratesOpened;
            Array.Copy(o.Made, Made, Made.Length);
            Array.Copy(o.BarsByStreak, BarsByStreak, BarsByStreak.Length);
        }

        /// <summary>Rows top to bottom, '*' marks a vault tile, '!' marks the hot coin, '?' an unknown look-ahead coin,
        /// '#' a hole, 'c' a crate, 't' a level tile.</summary>
        public override string ToString()
        {
            var sb = new System.Text.StringBuilder();
            for (int r = 0; r < Topo.Height; r++)
            {
                for (int c = 0; c < Topo.Width; c++)
                {
                    int i = r * Topo.Width + c;
                    int v = Cells[i];
                    string t = Topo.IsHole(i) ? "#" : v == Unknown ? "?" : v.ToString();
                    if (IsVault(i)) t += "*";
                    if (IsCrate(i)) t += "c";
                    if (IsTile(i)) t += "t";
                    if (i == HotCell) t += "!";
                    sb.Append(t.PadLeft(5));
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
