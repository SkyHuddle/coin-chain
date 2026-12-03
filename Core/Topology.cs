using System.Collections.Generic;

namespace CoinChain.Core
{
    /// <summary>
    /// Board geometry. Cell index = row * Width + col, row 0 is the TOP row, gravity pulls toward larger row numbers.
    /// Neighbour lists are stored CSR-style: Nbr[NbrStart[c] .. NbrStart[c+1]).
    /// Optional <see cref="HoleMask"/>: hole cells are not part of the board. They never hold a coin (their value stays 0),
    /// they have no neighbours and are nobody's neighbour, and coins fall straight past them.
    /// </summary>
    public sealed class Topology
    {
        public readonly int Width;
        public readonly int Height;
        public readonly int Count;
        public readonly bool Diagonal;
        public readonly int[] NbrStart;
        public readonly int[] Nbr;
        /// <summary>Bit i set = cell i is a hole (not a cell). 0 = full rectangle.</summary>
        public readonly ulong HoleMask;
        /// <summary>Per column, the non-hole cells from the bottom row up (gravity / refill order).</summary>
        public readonly int[][] ColumnCells;
        /// <summary>Number of real (non-hole) cells.</summary>
        public readonly int CellCount;

        public Topology(int width, int height, bool diagonal) : this(width, height, diagonal, 0UL)
        {
        }

        public Topology(int width, int height, bool diagonal, ulong holeMask)
        {
            Width = width;
            Height = height;
            Count = width * height;
            Diagonal = diagonal;
            HoleMask = Count >= 64 ? holeMask : holeMask & ((1UL << Count) - 1);
            NbrStart = new int[Count + 1];
            var list = new List<int>(Count * 8);
            for (int r = 0; r < height; r++)
            {
                for (int c = 0; c < width; c++)
                {
                    int me = r * width + c;
                    NbrStart[me] = list.Count;
                    if (IsHole(me)) continue;
                    for (int dr = -1; dr <= 1; dr++)
                    {
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            if (dr == 0 && dc == 0) continue;
                            if (!diagonal && dr != 0 && dc != 0) continue;
                            int rr = r + dr, cc = c + dc;
                            if (rr < 0 || rr >= height || cc < 0 || cc >= width) continue;
                            if (IsHole(rr * width + cc)) continue;
                            list.Add(rr * width + cc);
                        }
                    }
                }
            }
            NbrStart[Count] = list.Count;
            Nbr = list.ToArray();
            ColumnCells = new int[width][];
            CellCount = 0;
            for (int c = 0; c < width; c++)
            {
                var col = new List<int>(height);
                for (int r = height - 1; r >= 0; r--) if (!IsHole(r * width + c)) col.Add(r * width + c);
                ColumnCells[c] = col.ToArray();
                CellCount += col.Count;
            }
        }

        /// <summary>Topology for a config (size, adjacency and <see cref="GameConfig.HoleMask"/>).</summary>
        public static Topology For(GameConfig config)
        {
            return new Topology(config.Width, config.Height, config.Diagonal, config.HoleMask);
        }

        public bool HasHoles => HoleMask != 0;
        public bool IsHole(int index) { return ((HoleMask >> index) & 1UL) != 0; }

        public int Index(int col, int row) { return row * Width + col; }
        public int Col(int index) { return index % Width; }
        public int Row(int index) { return index / Width; }

        /// <summary>Neighbours under the board's adjacency rule. Holes are never adjacent to anything.</summary>
        public bool Adjacent(int a, int b)
        {
            if (a == b) return false;
            if (IsHole(a) || IsHole(b)) return false;
            int dc = Col(a) - Col(b), dr = Row(a) - Row(b);
            if (dc < -1 || dc > 1 || dr < -1 || dr > 1) return false;
            return Diagonal || dc == 0 || dr == 0;
        }

        /// <summary>Orthogonal neighbours (never diagonal), holes excluded. Used for crate opening.</summary>
        public bool OrthoAdjacent(int a, int b)
        {
            if (a == b || IsHole(a) || IsHole(b)) return false;
            int dc = Col(a) - Col(b), dr = Row(a) - Row(b);
            return (dc == 0 && (dr == 1 || dr == -1)) || (dr == 0 && (dc == 1 || dc == -1));
        }
    }
}
