using System;

namespace CoinChain.Core
{
    public struct MoveResult
    {
        public int Sum;
        /// <summary>Total cents banked by this move (dollar x streak, plus any vault bonus).</summary>
        public int Banked;
        public int VaultBonus;
        /// <summary>Streak value after this move (variant C; 1 otherwise when relevant).</summary>
        public int Streak;
        public bool UsedHotCoin;
        /// <summary>Value of the coin created (0 when the chain made a dollar).</summary>
        public int Created;
        /// <summary>Cell the coin was placed on before gravity (-1 for a dollar).</summary>
        public int PlacedCell;
        public int CellsRemoved;
        /// <summary>The board had no valid move afterwards (reshuffled, or redrawn if composition-dead).</summary>
        public bool DeadBoard;
        /// <summary>The dead board was composition-dead: no arrangement of its coins holds a valid move, so it was redrawn.</summary>
        public bool CompositionDead;
        /// <summary>Level rules: the merged coin was placed on a deposit tile, clearing it.</summary>
        public bool TileCleared;
        /// <summary>Level rules: crates opened by this move (crates orthogonally adjacent to the path).</summary>
        public int CratesOpened;
    }

    /// <summary>Pure rules. No UnityEngine, no System.Random; all randomness comes from GameState.RngState.</summary>
    public static class Rules
    {
        public const int MaxShufflesBeforeRedraw = 200;

        public static GameState NewGame(GameConfig config, ulong seed, MoveEnumerator enumerator = null)
        {
            config.Validate();
            var topo = enumerator != null ? enumerator.Topology : Topology.For(config);
            var s = new GameState(config, topo);
            s.RngState = Rng.Seed(seed);
            for (int i = 0; i < s.Cells.Length; i++) s.Cells[i] = topo.IsHole(i) ? 0 : DrawCoin(s, i);
            if (config.Variant == Variant.Vault)
            {
                for (int k = 0; k < config.VaultCount; k++) s.VaultMask |= 1UL << RandomUnmarkedCell(s, -1);
            }
            var en = enumerator ?? new MoveEnumerator(config, topo);
            if (!en.AnyMove(s))
            {
                if (!CompositionAllowsMove(config, s.Cells)) s.InitialCompositionDeads++;
                Revive(s, en, true);
            }
            return s;
        }

        /// <summary>Build a state from explicit rows (top to bottom). Used by tests and handcrafted levels.
        /// Hole cells (<see cref="GameConfig.HoleMask"/>) are forced to 0 whatever the row says.</summary>
        public static GameState FromRows(GameConfig config, int[][] rows, ulong seed = 1)
        {
            config.Validate();
            if (rows.Length != config.Height) throw new ArgumentException("Row count must equal Height");
            var s = new GameState(config, Topology.For(config));
            s.RngState = Rng.Seed(seed);
            for (int r = 0; r < config.Height; r++)
            {
                if (rows[r].Length != config.Width) throw new ArgumentException("Row width must equal Width");
                for (int c = 0; c < config.Width; c++)
                {
                    int i = r * config.Width + c;
                    s.Cells[i] = s.Topo.IsHole(i) ? 0 : rows[r][c];
                }
            }
            return s;
        }

        /// <summary>Seed per-column refill streams on a state (level mode): column c draws from its own xorshift sequence
        /// derived from (seed, c), so the k-th coin entering a column is fixed whatever the move order.</summary>
        public static void UseColumnRefill(GameState s, ulong seed)
        {
            var cols = new ulong[s.Topo.Width];
            for (int c = 0; c < cols.Length; c++) cols[c] = Rng.Seed(Rng.Mix(seed ^ 0xC01DC0FFEEUL) + (ulong)(c + 1) * 0x9E3779B97F4A7C15UL);
            s.ColumnRng = cols;
        }

        /// <summary>
        /// Make sure a freshly built (e.g. fixed level) board has a move, using the same deterministic revive as play:
        /// returns <see cref="NotDead"/>, or the kind of revive applied (counted in InitialShuffles / InitialCompositionDeads).
        /// </summary>
        public static int EnsurePlayableStart(GameState s, MoveEnumerator en)
        {
            if (en.AnyMove(s)) return NotDead;
            bool comp = !CompositionAllowsMove(s.Config, s.Cells, s.CrateMask);
            if (comp) s.InitialCompositionDeads++;
            Revive(s, en, true);
            return comp ? CompositionDead : OrdinaryDead;
        }

        public static bool IsTarget(GameConfig cfg, int sum)
        {
            return sum == 5 || sum == 10 || sum == 25 || sum == 100 || (cfg.HalfDollar && sum == 50);
        }

        /// <summary>Validate a player-drawn path of cell indices. Returns false (with a reason) if illegal.</summary>
        public static bool ValidatePath(GameState s, int[] path, out int sum, out string reason)
        {
            sum = 0;
            reason = null;
            var cfg = s.Config;
            if (path == null || path.Length < cfg.MinPath) { reason = "path too short"; return false; }
            if (!cfg.UnlimitedChains && path.Length > cfg.MaxChain) { reason = "path too long"; return false; }
            ulong seen = 0;
            for (int i = 0; i < path.Length; i++)
            {
                int c = path[i];
                if (c < 0 || c >= s.Cells.Length) { reason = "cell out of range"; return false; }
                if (((seen >> c) & 1UL) != 0) { reason = "cell repeated"; return false; }
                seen |= 1UL << c;
                if (s.Topo.IsHole(c)) { reason = "cell is a hole"; return false; }
                if (s.IsCrate(c)) { reason = "coin is crated"; return false; }
                if (s.Cells[c] <= 0) { reason = "cell has no known coin"; return false; }
                if (i > 0 && !s.Topo.Adjacent(path[i - 1], c)) { reason = "cells not adjacent"; return false; }
                sum += s.Cells[c];
            }
            if (!IsTarget(cfg, sum)) { reason = "sum " + sum + " is not a target"; return false; }
            if (sum == GameConfig.Dollar && cfg.Bar == BarRule.FourQuarters)
            {
                bool quarters = path.Length == 4;
                for (int i = 0; i < path.Length && quarters; i++) quarters = s.Cells[path[i]] == 25;
                if (!quarters) { reason = "a bar must be exactly four 25s"; return false; }
            }
            return true;
        }

        public static Move PathToMove(GameState s, int[] path)
        {
            int sum;
            string reason;
            if (!ValidatePath(s, path, out sum, out reason)) throw new ArgumentException("Invalid path: " + reason);
            ulong mask = 0;
            foreach (int c in path) mask |= 1UL << c;
            int place = sum == GameConfig.Dollar ? -1 : (s.Config.PlaceOnFirst ? path[0] : path[path.Length - 1]);
            return new Move(mask, place, sum, path.Length);
        }

        /// <summary>Cents this move would bank right now, without applying it.</summary>
        public static int ImmediateBank(GameState s, Move m)
        {
            if (m.Sum == GameConfig.Dollar)
            {
                return GameConfig.Dollar * s.Config.StreakMultiplier(StreakAfter(s, m));
            }
            if (s.Config.Variant == Variant.Vault && s.IsVault(m.Place)) return m.Sum;
            return 0;
        }

        public static int StreakAfter(GameState s, Move m)
        {
            return s.HotCell >= 0 && m.Contains(s.HotCell) ? s.Streak + 1 : 1;
        }

        /// <summary>
        /// Apply a (valid) move. In a normal state this draws refills from the state's RNG and reshuffles a dead board.
        /// In a look-ahead state refills become Unknown and nothing random happens.
        /// </summary>
        /// <param name="trace">Optional: receives the ordered event list (streak, removed cells, placed coin or bank, falls,
        /// spawns, dead-board revive) and the final board. Recording does not change the outcome or the RNG stream.</param>
        public static MoveResult Apply(GameState s, Move m, MoveEnumerator enumerator = null, MoveTrace trace = null)
        {
            var cfg = s.Config;
            var res = new MoveResult();
            res.Sum = m.Sum;
            res.PlacedCell = -1;
            if (trace != null) trace.Clear();

            bool usedHot = s.HotCell >= 0 && m.Contains(s.HotCell);
            res.UsedHotCoin = usedHot;
            s.Streak = usedHot ? s.Streak + 1 : 1;
            res.Streak = s.Streak;
            if (trace != null) trace.Add(MoveEventKind.Streak, usedHot ? 1 : 0, -1, s.Streak, s.Streak);

            // 1. remove the path
            ulong mask = m.Mask;
            int removed = 0;
            while (mask != 0)
            {
                int c = TrailingZeros(mask);
                mask &= mask - 1;
                if (trace != null) trace.Add(MoveEventKind.Remove, c, -1, s.Cells[c], s.Streak);
                s.Cells[c] = 0;
                removed++;
            }
            res.CellsRemoved = removed;

            // 2. place or bank
            if (m.Sum == GameConfig.Dollar)
            {
                res.Banked = GameConfig.Dollar * cfg.StreakMultiplier(s.Streak);
                s.HotCell = -1;
                s.BarsByStreak[s.Streak < s.BarsByStreak.Length ? s.Streak : s.BarsByStreak.Length - 1]++;
                if (trace != null) trace.Add(MoveEventKind.Bank, -1, -1, res.Banked, s.Streak);
            }
            else
            {
                s.Cells[m.Place] = m.Sum;
                res.Created = m.Sum;
                res.PlacedCell = m.Place;
                s.HotCell = m.Place;
                int mi = GameState.MadeIndex(m.Sum);
                if (mi >= 0) s.Made[mi]++;
                if (trace != null) trace.Add(MoveEventKind.Place, -1, m.Place, m.Sum, s.Streak);
                if (s.IsTile(m.Place))
                {
                    s.TileMask &= ~(1UL << m.Place);
                    s.TilesCleared++;
                    res.TileCleared = true;
                    if (trace != null) trace.Add(MoveEventKind.TileClear, m.Place, m.Place, m.Sum, s.Streak);
                }
                if (cfg.Variant == Variant.Vault && s.IsVault(m.Place))
                {
                    res.VaultBonus = m.Sum;
                    res.Banked += m.Sum;
                    if (trace != null) trace.Add(MoveEventKind.Bank, m.Place, -1, m.Sum, s.Streak);
                    s.VaultMask &= ~(1UL << m.Place);
                    if (!s.Lookahead) s.VaultMask |= 1UL << RandomUnmarkedCell(s, m.Place);
                    // look-ahead: the tile's new position is unknown, so it simply disappears from the planner's view.
                }
            }
            s.Banked += res.Banked;
            s.VaultBonusBanked += res.VaultBonus;

            // 2b. crates orthogonally adjacent to the path open (before gravity, so the freed coin falls this move)
            if (s.CrateMask != 0) res.CratesOpened = OpenCrates(s, m.Mask, trace);

            // 3. gravity + refill
            Gravity(s, trace);
            Refill(s, trace);
            s.MovesPlayed++;

            // 4. dead board => reshuffle (ordinary) or redraw (composition-dead) until a move exists
            if (!s.Lookahead)
            {
                int dead = EnsureMove(s, enumerator ?? new MoveEnumerator(cfg, s.Topo));
                res.DeadBoard = dead != NotDead;
                res.CompositionDead = dead == CompositionDead;
                if (trace != null && dead != NotDead) trace.Add(MoveEventKind.DeadBoard, -1, -1, dead, s.Streak);
            }
            if (trace != null) trace.Finish(s, res);
            return res;
        }

        public const int NotDead = 0, OrdinaryDead = 1, CompositionDead = 2;

        /// <summary>Open every crate orthogonally adjacent to a cell of <paramref name="pathMask"/> (cell-index order).</summary>
        static int OpenCrates(GameState s, ulong pathMask, MoveTrace trace)
        {
            int opened = 0;
            ulong crates = s.CrateMask;
            var topo = s.Topo;
            int w = topo.Width;
            while (crates != 0)
            {
                int c = TrailingZeros(crates);
                crates &= crates - 1;
                int col = c % w;
                bool hit = (c >= w && ((pathMask >> (c - w)) & 1UL) != 0)
                           || (c + w < topo.Count && ((pathMask >> (c + w)) & 1UL) != 0)
                           || (col > 0 && ((pathMask >> (c - 1)) & 1UL) != 0)
                           || (col < w - 1 && ((pathMask >> (c + 1)) & 1UL) != 0);
                if (!hit) continue;
                s.CrateMask &= ~(1UL << c);
                s.CratesOpened++;
                opened++;
                if (trace != null) trace.Add(MoveEventKind.CrateOpen, c, c, s.Cells[c], s.Streak);
            }
            return opened;
        }

        /// <summary>
        /// Dead-board check after a move. Returns <see cref="NotDead"/> if a valid move exists. Otherwise counts and fixes it:
        /// <see cref="OrdinaryDead"/> (the coins could form a move if rearranged; counted in DeadBoards; reshuffled) or
        /// <see cref="CompositionDead"/> (no arrangement of the coin multiset holds a move; counted in CompositionDeads; the whole
        /// board is redrawn from the weights and the hot coin cleared). Deterministic: all randomness comes from the state's RNG.
        /// </summary>
        public static int EnsureMove(GameState s, MoveEnumerator en)
        {
            if (en.AnyMove(s)) return NotDead;
            int kind;
            if (CompositionAllowsMove(s.Config, s.Cells, s.CrateMask)) { kind = OrdinaryDead; s.DeadBoards++; }
            else { kind = CompositionDead; s.CompositionDeads++; }
            Revive(s, en, false);
            return kind;
        }

        /// <summary>
        /// Make a board with no valid move playable again, deterministically from the state's RNG:
        /// composition-dead (no arrangement of the coins holds a move) => redraw every cell from the weights and clear the hot
        /// coin; otherwise Fisher-Yates reshuffle until a move exists (after 200 failed shuffles: redraw, a safety net).
        /// </summary>
        static void Revive(GameState s, MoveEnumerator en, bool initial)
        {
            int tries = 0;
            while (!en.AnyMove(s))
            {
                if (!CompositionAllowsMove(s.Config, s.Cells, s.CrateMask) || ++tries > MaxShufflesBeforeRedraw)
                {
                    Redraw(s);
                    tries = 0;
                    continue;
                }
                Shuffle(s);
                if (initial) s.InitialShuffles++;
            }
        }

        /// <summary>Redraw every cell from the weights (deliberately ignoring any scripted RefillOverride, which could loop forever).</summary>
        static void Redraw(GameState s)
        {
            if (s.Redraws > 10000) throw new InvalidOperationException("Cannot produce a board with a valid move.");
            for (int i = 0; i < s.Cells.Length; i++)
            {
                if (s.Topo.IsHole(i) || s.IsCrate(i)) continue; // holes stay empty, crated coins stay put
                s.Cells[i] = DrawWeighted(s);
            }
            s.HotCell = -1;
            s.Redraws++;
        }

        /// <summary>
        /// Can SOME arrangement of the coins on the board hold a valid move? Any sequence of k coins can be laid along a
        /// boustrophedon (snake) path of the board, which a shuffle reaches with positive probability, so this is a pure
        /// multiset question: is there a sub-multiset of MinPath..MaxChain coins whose total is a target (and, under
        /// FourQuarters, a bar only as four 25s)? False means "composition-dead": reshuffling can never help.
        /// </summary>
        public static bool CompositionAllowsMove(GameConfig cfg, int[] cells)
        {
            return CompositionAllowsMove(cfg, cells, 0UL);
        }

        /// <summary>As <see cref="CompositionAllowsMove(GameConfig, int[])"/>, ignoring the cells in <paramref name="exclude"/>
        /// (crated coins, which can never be part of a path). With holes or crates the board is no longer one snake, so a "yes"
        /// here is only necessary, not sufficient; the 200-shuffle safety net then redraws.</summary>
        public static bool CompositionAllowsMove(GameConfig cfg, int[] cells, ulong exclude)
        {
            int c1 = 0, c5 = 0, c10 = 0, c25 = 0, c50 = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                if (((exclude >> i) & 1UL) != 0) continue;
                switch (cells[i])
                {
                    case 1: c1++; break;
                    case 5: c5++; break;
                    case 10: c10++; break;
                    case 25: c25++; break;
                    case 50: c50++; break;
                }
            }
            int maxLen = Math.Min(cfg.EffectiveMaxChain, cells.Length);
            int minLen = cfg.MinPath;
            foreach (int t in cfg.Targets())
            {
                if (t == GameConfig.Dollar && cfg.Bar == BarRule.FourQuarters)
                {
                    if (c25 >= 4 && maxLen >= 4 && minLen <= 4) return true;
                    continue;
                }
                for (int n50 = 0; n50 <= c50 && 50 * n50 <= t; n50++)
                for (int n25 = 0; n25 <= c25 && 50 * n50 + 25 * n25 <= t; n25++)
                for (int n10 = 0; n10 <= c10 && 50 * n50 + 25 * n25 + 10 * n10 <= t; n10++)
                for (int n5 = 0; n5 <= c5 && 50 * n50 + 25 * n25 + 10 * n10 + 5 * n5 <= t; n5++)
                {
                    int n1 = t - (50 * n50 + 25 * n25 + 10 * n10 + 5 * n5);
                    if (n1 > c1) continue;
                    int k = n50 + n25 + n10 + n5 + n1;
                    if (k >= minLen && k <= maxLen) return true;
                }
            }
            return false;
        }

        /// <summary>Coins fall straight down; the hot coin is tracked through the fall.</summary>
        public static void Gravity(GameState s)
        {
            Gravity(s, null);
        }

        static void Gravity(GameState s, MoveTrace trace)
        {
            if (s.Topo.HoleMask != 0 || s.CrateMask != 0) { GravityShaped(s, trace); return; }
            int w = s.Topo.Width, h = s.Topo.Height;
            for (int c = 0; c < w; c++)
            {
                int write = h - 1;
                for (int r = h - 1; r >= 0; r--)
                {
                    int from = r * w + c;
                    int v = s.Cells[from];
                    if (v == 0) continue;
                    if (write != r)
                    {
                        int to = write * w + c;
                        s.Cells[to] = v;
                        s.Cells[from] = 0;
                        if (s.HotCell == from) s.HotCell = to;
                        if (trace != null) trace.Add(MoveEventKind.Fall, from, to, v, s.Streak);
                    }
                    write--;
                }
            }
        }

        /// <summary>
        /// Gravity on a shaped board: per column, coins fall straight down past holes (holes never hold coins); a crated coin
        /// does not fall and the coins above it rest on it. Same event order as the plain version.
        /// </summary>
        static void GravityShaped(GameState s, MoveTrace trace)
        {
            var cols = s.Topo.ColumnCells;
            for (int c = 0; c < cols.Length; c++)
            {
                int[] list = cols[c];
                int write = 0;
                for (int j = 0; j < list.Length; j++)
                {
                    int from = list[j];
                    if (s.IsCrate(from)) { write = j + 1; continue; }
                    int v = s.Cells[from];
                    if (v == 0) continue;
                    if (write != j)
                    {
                        int to = list[write];
                        s.Cells[to] = v;
                        s.Cells[from] = 0;
                        if (s.HotCell == from) s.HotCell = to;
                        if (trace != null) trace.Add(MoveEventKind.Fall, from, to, v, s.Streak);
                    }
                    write++;
                }
            }
        }

        /// <summary>Fill empty cells column by column (left to right), lowest empty cell first. Holes are skipped; empty cells
        /// below a crate are filled too (new coins drop in past crates, as they do past holes).</summary>
        public static void Refill(GameState s)
        {
            Refill(s, null);
        }

        static void Refill(GameState s, MoveTrace trace)
        {
            if (s.Topo.HoleMask != 0)
            {
                var cols = s.Topo.ColumnCells;
                for (int c = 0; c < cols.Length; c++)
                {
                    int[] list = cols[c];
                    for (int j = 0; j < list.Length; j++)
                    {
                        int i = list[j];
                        if (s.Cells[i] != 0) continue;
                        s.Cells[i] = s.Lookahead ? GameState.Unknown : DrawCoin(s, i);
                        if (trace != null) trace.Add(MoveEventKind.Spawn, -1, i, s.Cells[i], s.Streak);
                    }
                }
                return;
            }
            int w = s.Topo.Width, h = s.Topo.Height;
            for (int c = 0; c < w; c++)
            {
                for (int r = h - 1; r >= 0; r--)
                {
                    int i = r * w + c;
                    if (s.Cells[i] != 0) continue;
                    s.Cells[i] = s.Lookahead ? GameState.Unknown : DrawCoin(s, i);
                    if (trace != null) trace.Add(MoveEventKind.Spawn, -1, i, s.Cells[i], s.Streak);
                }
            }
        }

        public static int DrawCoin(GameState s, int cell)
        {
            if (s.RefillOverride != null) return s.RefillOverride.NextCoin(s, cell);
            if (s.ColumnRng != null) return DrawWeighted(s.Config, ref s.ColumnRng[cell % s.Topo.Width]);
            return DrawWeighted(s);
        }

        /// <summary>Weighted draw from the game's own RNG stream.</summary>
        public static int DrawWeighted(GameState s)
        {
            return DrawWeighted(s.Config, ref s.RngState);
        }

        /// <summary>Weighted draw (config weights) from any xorshift stream.</summary>
        public static int DrawWeighted(GameConfig cfg, ref ulong rng)
        {
            int[] w = cfg.RefillWeights();
            int total = 0;
            for (int i = 0; i < w.Length; i++) total += w[i];
            int x = Rng.NextInt(ref rng, total);
            for (int i = 0; i < w.Length; i++)
            {
                if (x < w[i]) return GameConfig.RefillValues[i];
                x -= w[i];
            }
            return GameConfig.RefillValues[w.Length - 1];
        }

        /// <summary>Fisher-Yates over all cells; vault tiles stay put (they are cells), the hot coin moves with its coin.
        /// On a shaped board only the movable cells (not holes, not crates) take part.</summary>
        public static void Shuffle(GameState s)
        {
            if (s.Topo.HoleMask != 0 || s.CrateMask != 0) { ShuffleShaped(s); return; }
            int n = s.Cells.Length;
            for (int i = n - 1; i > 0; i--)
            {
                int j = Rng.NextInt(ref s.RngState, i + 1);
                int t = s.Cells[i];
                s.Cells[i] = s.Cells[j];
                s.Cells[j] = t;
                if (s.HotCell == i) s.HotCell = j;
                else if (s.HotCell == j) s.HotCell = i;
            }
            s.Shuffles++;
        }

        static void ShuffleShaped(GameState s)
        {
            int[] idx = new int[s.Cells.Length];
            int n = 0;
            for (int i = 0; i < s.Cells.Length; i++) if (!s.Topo.IsHole(i) && !s.IsCrate(i)) idx[n++] = i;
            for (int k = n - 1; k > 0; k--)
            {
                int q = Rng.NextInt(ref s.RngState, k + 1);
                int i = idx[k], j = idx[q];
                int t = s.Cells[i];
                s.Cells[i] = s.Cells[j];
                s.Cells[j] = t;
                if (s.HotCell == i) s.HotCell = j;
                else if (s.HotCell == j) s.HotCell = i;
            }
            s.Shuffles++;
        }

        static int RandomUnmarkedCell(GameState s, int exclude)
        {
            int n = s.Cells.Length;
            int free = 0;
            for (int i = 0; i < n; i++) if (!s.IsVault(i) && i != exclude) free++;
            if (free == 0) return exclude;
            int k = Rng.NextInt(ref s.RngState, free);
            for (int i = 0; i < n; i++)
            {
                if (s.IsVault(i) || i == exclude) continue;
                if (k-- == 0) return i;
            }
            return exclude;
        }

        public static int TrailingZeros(ulong x)
        {
            // Portable (Unity's older profiles may lack BitOperations).
            int n = 0;
            if ((x & 0xFFFFFFFFUL) == 0) { n += 32; x >>= 32; }
            if ((x & 0xFFFFUL) == 0) { n += 16; x >>= 16; }
            if ((x & 0xFFUL) == 0) { n += 8; x >>= 8; }
            if ((x & 0xFUL) == 0) { n += 4; x >>= 4; }
            if ((x & 0x3UL) == 0) { n += 2; x >>= 2; }
            if ((x & 0x1UL) == 0) { n += 1; }
            return n;
        }

        public static int PopCount(ulong x)
        {
            int n = 0;
            while (x != 0) { x &= x - 1; n++; }
            return n;
        }
    }
}
