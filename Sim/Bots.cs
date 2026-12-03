using System;
using CoinChain.Core;

namespace CoinChain.Sim
{
    /// <summary>
    /// A bot picks one of the moves already enumerated in <c>en</c> for state <c>s</c>.
    /// Bots receive the real state but never call anything that draws from s.RngState: their own randomness is the
    /// separate <c>botRng</c> stream, and look-ahead runs on Lookahead clones (refills = Unknown, RNG untouched).
    /// The runner asserts that s.RngState is unchanged after every Choose call.
    /// </summary>
    public abstract class Bot
    {
        public abstract string Name { get; }
        /// <param name="horizon">Moves left in the game including this one (bots may ignore it).</param>
        public abstract int Choose(GameState s, MoveEnumerator en, int horizon, ref ulong botRng);

        /// <summary>Lexicographic argmax over (k1, k2) with uniform random tie-break (reservoir sampling).</summary>
        protected static int ArgMax(int count, Func<int, double> k1, Func<int, double> k2, ref ulong rng)
        {
            int best = -1, ties = 0;
            double b1 = double.NegativeInfinity, b2 = double.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                double a1 = k1(i);
                double a2 = k2 == null ? 0 : k2(i);
                if (a1 > b1 || (a1 == b1 && a2 > b2)) { best = i; b1 = a1; b2 = a2; ties = 1; }
                else if (a1 == b1 && a2 == b2)
                {
                    ties++;
                    if (Rng.NextInt(ref rng, ties) == 0) best = i;
                }
            }
            return best;
        }
    }

    public sealed class RandomBot : Bot
    {
        public override string Name => "Random";
        public override int Choose(GameState s, MoveEnumerator en, int horizon, ref ulong botRng)
        {
            return Rng.NextInt(ref botRng, en.Count);
        }
    }

    /// <summary>Maximise cents banked this move; tie-break highest coin created (chain sum), then random.</summary>
    public sealed class GreedyBot : Bot
    {
        public override string Name => "Greedy";
        public override int Choose(GameState s, MoveEnumerator en, int horizon, ref ulong botRng)
        {
            var moves = en.Moves;
            return ArgMax(en.Count, i => Rules.ImmediateBank(s, moves[i]), i => moves[i].Sum, ref botRng);
        }
    }

    /// <summary>Streak-aware greedy: maximise cents banked this move; among equals prefer moves that use the hot coin (keep the
    /// streak going), then the highest coin created, then random. Identical to Greedy in variants without a hot coin.</summary>
    public sealed class GreedyHotBot : Bot
    {
        public override string Name => "GreedyHot";
        public override int Choose(GameState s, MoveEnumerator en, int horizon, ref ulong botRng)
        {
            var moves = en.Moves;
            int hot = s.HotCell;
            return ArgMax(en.Count, i => Rules.ImmediateBank(s, moves[i]),
                i => (hot >= 0 && moves[i].Contains(hot) ? 1000 : 0) + moves[i].Sum, ref botRng);
        }
    }

    /// <summary>"Naive human": maximise the chain total (dollars first, then 50/25/10/5), random among equals.
    /// Ignores the hot coin and vault tiles entirely.</summary>
    public sealed class GreedyBigBot : Bot
    {
        public override string Name => "GreedyBig";
        public override int Choose(GameState s, MoveEnumerator en, int horizon, ref ulong botRng)
        {
            var moves = en.Moves;
            return ArgMax(en.Count, i => moves[i].Sum, null, ref botRng);
        }
    }

    public sealed class PlannerParams
    {
        public int Depth = 2;          // plies searched (1 = greedy on r + heuristic), max 3
        public int Beam1 = 8;          // ply-1 moves expanded
        public int Beam2 = 3;          // ply-2 moves expanded per ply-1 move (depth 3 only)
        public long LookaheadBudget = MoveEnumerator.Unlimited; // node cap for look-ahead enumerations
        public double Alpha = 0.75;     // value of one cent sitting on the board (known coin or unknown refill at its expected value)
        public double WQuarter = 3.0;  // per adjacent pair of coins >= 25
        public double WHot = 2.0;      // variant C: WHot * multiplier(streak) * hotCoinValue
        public double WQuad = 0.0;     // per connected group of >= 4 coins of 25c (a staged four-quarter bar); 0 = off
        /// <summary>Hot-coin term uses the multiplier the NEXT bar would earn (streak+1) instead of the current one (original).</summary>
        public bool HotNext = false;
        public override string ToString()
        {
            return $"depth {Depth}, beam {Beam1}x{Beam2}, alpha {Alpha}, wQ {WQuarter}, wHot {WHot}{(WQuad != 0 ? ", wQuad " + WQuad : "")}{(HotNext ? ", hot=next-mult" : "")}, lookahead budget {(LookaheadBudget >= MoveEnumerator.Unlimited ? "none" : LookaheadBudget.ToString())}";
        }
    }

    /// <summary>
    /// Beam look-ahead with honest unknown refills.
    /// Ply 1: every legal move is applied to a Lookahead clone (refilled cells become Unknown: they cannot be part of any
    ///        future path but do fall under gravity); score = cents banked + H(child). Keep the best Beam1.
    /// Ply 2: for each kept child, enumerate the moves visible on the known cells, score r2 + H(child) + dH(m2).
    ///        Depth 2: take the max. Depth 3: keep the best Beam2, apply them, enumerate ply 3 and take max r3 + H + dH.
    /// Value of a ply-1 move = r1 + max over its subtree (deterministic max: the planner controls its own moves and the
    /// unknown refills are simply not usable, which is pessimistic but equal for all candidates).
    /// Near the end of a fixed-length game the depth is cut to the moves remaining and the heuristic is switched off on the
    /// final move. No sampling, so no RNG at all inside the search; ties are broken with the bot's own stream.
    /// H(state) = Alpha * (known coin cents + E[refill] * unknown cells) + WQuarter * (adjacent pairs of coins >= 25)
    ///          + [variant C] WHot * streak * value(hot coin).
    /// dH(move) (used at the last ply instead of applying the move) = Alpha * (E[refill] * cells freed - 100 if a dollar)
    ///          + change in the hot-coin term. (The quarter-pair term is ignored at the last ply.)
    /// </summary>
    public sealed class PlannerBot : Bot
    {
        readonly PlannerParams p;
        readonly MoveEnumerator en1, en2;
        readonly GameState[] pool1, pool2;
        readonly double expRefill;
        double[] q;
        int[] order;
        double[] q2;
        int[] order2;
        public long LookaheadCapHits, LookaheadEnums;

        public PlannerBot(GameConfig cfg, Topology topo, PlannerParams prm)
        {
            p = prm;
            en1 = new MoveEnumerator(cfg, topo);
            en2 = new MoveEnumerator(cfg, topo);
            pool1 = new GameState[2];
            pool2 = new GameState[2];
            for (int i = 0; i < 2; i++) { pool1[i] = new GameState(cfg, topo); pool2[i] = new GameState(cfg, topo); }
            expRefill = cfg.ExpectedRefillValue();
            q = new double[4096];
            order = new int[4096];
            q2 = new double[4096];
            order2 = new int[4096];
        }

        public override string Name => "Planner";

        public double H(GameState s)
        {
            int[] c = s.Cells;
            var topo = s.Topo;
            double known = 0;
            int unknown = 0, qq = 0;
            for (int i = 0; i < c.Length; i++)
            {
                int v = c[i];
                if (v == GameState.Unknown) { unknown++; continue; }
                known += v;
                if (v >= 25 && p.WQuarter != 0)
                {
                    for (int k = topo.NbrStart[i]; k < topo.NbrStart[i + 1]; k++)
                    {
                        int nb = topo.Nbr[k];
                        if (nb > i && c[nb] >= 25) qq++;
                    }
                }
            }
            double h = p.Alpha * (known + expRefill * unknown) + p.WQuarter * qq;
            if (p.WQuad != 0) h += p.WQuad * QuarterGroups(s);
            if (s.Config.Variant == Variant.Compound && s.HotCell >= 0 && c[s.HotCell] > 0)
                h += p.WHot * HotMult(s.Config, s.Streak) * c[s.HotCell];
            return h;
        }

        int[] qStack = new int[64];
        /// <summary>Connected groups (4-/8-neighbour as the board) of >= 4 coins of 25c or more.</summary>
        int QuarterGroups(GameState s)
        {
            int[] c = s.Cells;
            var topo = s.Topo;
            ulong seen = 0;
            int groups = 0;
            for (int i = 0; i < c.Length; i++)
            {
                if (c[i] < 25 || ((seen >> i) & 1UL) != 0) continue;
                int sp = 0, size = 0;
                qStack[sp++] = i;
                seen |= 1UL << i;
                while (sp > 0)
                {
                    int x = qStack[--sp];
                    size++;
                    for (int k = topo.NbrStart[x]; k < topo.NbrStart[x + 1]; k++)
                    {
                        int nb = topo.Nbr[k];
                        if (c[nb] >= 25 && ((seen >> nb) & 1UL) == 0) { seen |= 1UL << nb; qStack[sp++] = nb; }
                    }
                }
                if (size >= 4) groups++;
            }
            return groups;
        }

        double HotMult(GameConfig c, int streak) { return p.HotNext ? c.StreakMultiplier(streak + 1) : c.StreakMultiplier(streak); }

        double HotTerm(GameState s)
        {
            if (s.Config.Variant != Variant.Compound || s.HotCell < 0 || s.Cells[s.HotCell] <= 0) return 0;
            return p.WHot * HotMult(s.Config, s.Streak) * s.Cells[s.HotCell];
        }

        /// <summary>Heuristic change caused by move m, computed without applying it.</summary>
        double DeltaH(GameState s, Move m, double hotNow)
        {
            bool dollar = m.Sum == GameConfig.Dollar;
            int freed = dollar ? m.Len : m.Len - 1;
            double d = p.Alpha * (expRefill * freed - (dollar ? 100 : 0));
            if (s.Config.Variant == Variant.Compound)
            {
                double hotAfter = dollar ? 0 : p.WHot * HotMult(s.Config, Rules.StreakAfter(s, m)) * m.Sum;
                d += hotAfter - hotNow;
            }
            return d;
        }

        public override int Choose(GameState s, MoveEnumerator en, int horizon, ref ulong botRng)
        {
            int n = en.Count;
            if (n == 1) return 0;
            if (q.Length < n) { q = new double[n * 2]; order = new int[n * 2]; }
            int depth = Math.Min(p.Depth, horizon);
            bool useH = horizon > 1;
            var moves = en.Moves;
            var child = pool1[0];

            // ply 1: apply every move to a look-ahead clone
            for (int i = 0; i < n; i++)
            {
                child.CopyFrom(s);
                child.Lookahead = true;
                child.RefillOverride = null;
                var r = Rules.Apply(child, moves[i]);
                q[i] = r.Banked + (useH ? H(child) : 0);
                order[i] = i;
            }
            if (depth <= 1) return ArgMax(n, i => q[i], null, ref botRng);

            int b1 = Math.Min(p.Beam1, n);
            PartialSortDesc(q, order, n, b1, ref botRng);

            int best = -1, ties = 0;
            double bestV = double.NegativeInfinity;
            for (int k = 0; k < b1; k++)
            {
                int i = order[k];
                child.CopyFrom(s);
                child.Lookahead = true;
                child.RefillOverride = null;
                var r = Rules.Apply(child, moves[i]);
                double v = r.Banked + Best(child, depth - 1, horizon - 1, 1);
                if (v > bestV + 1e-9) { bestV = v; best = i; ties = 1; }
                else if (Math.Abs(v - bestV) <= 1e-9) { ties++; if (Rng.NextInt(ref botRng, ties) == 0) best = i; }
            }
            return best;
        }

        /// <summary>Max value reachable from look-ahead state s with <paramref name="plies"/> more own moves.</summary>
        double Best(GameState s, int plies, int horizonLeft, int level)
        {
            var en = level == 1 ? en1 : en2;
            int n = en.Enumerate(s, p.LookaheadBudget);
            LookaheadEnums++;
            if (en.CapHit) LookaheadCapHits++;
            bool useH = horizonLeft > 1;
            double hs = useH ? H(s) : 0;
            if (n == 0) return hs; // nothing visible on known cells (the real game would reshuffle)
            double hotNow = HotTerm(s);
            var moves = en.Moves;
            if (plies <= 1 || level >= 2)
            {
                double best = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    double v = Rules.ImmediateBank(s, moves[i]) + (useH ? hs + DeltaH(s, moves[i], hotNow) : 0);
                    if (v > best) best = v;
                }
                return best;
            }
            // plies >= 2 at level 1: beam over this level's moves, recurse one more ply
            if (q2.Length < n) { q2 = new double[n * 2]; order2 = new int[n * 2]; }
            for (int i = 0; i < n; i++)
            {
                q2[i] = Rules.ImmediateBank(s, moves[i]) + hs + DeltaH(s, moves[i], hotNow);
                order2[i] = i;
            }
            int b2 = Math.Min(p.Beam2, n);
            ulong dummy = 0x9E3779B97F4A7C15UL; // tie order inside the beam is irrelevant to the result; keep it deterministic
            PartialSortDesc(q2, order2, n, b2, ref dummy);
            double bestV = double.NegativeInfinity;
            var g = pool2[0];
            for (int k = 0; k < b2; k++)
            {
                int i = order2[k];
                g.CopyFrom(s);
                var r = Rules.Apply(g, moves[i]);
                double v = r.Banked + Best(g, plies - 1, horizonLeft - 1, 2);
                if (v > bestV) bestV = v;
            }
            return bestV;
        }

        /// <summary>Move the top-k entries (by score, random tie order) to the front of order[].</summary>
        static void PartialSortDesc(double[] score, int[] order, int n, int k, ref ulong rng)
        {
            // random shuffle first so equal scores are ordered randomly, then selection of top k
            for (int i = n - 1; i > 0; i--)
            {
                int j = Rng.NextInt(ref rng, i + 1);
                int t = order[i]; order[i] = order[j]; order[j] = t;
            }
            for (int a = 0; a < k; a++)
            {
                int bi = a;
                double bv = score[order[a]];
                for (int b = a + 1; b < n; b++)
                {
                    double v = score[order[b]];
                    if (v > bv) { bv = v; bi = b; }
                }
                int t = order[a]; order[a] = order[bi]; order[bi] = t;
            }
        }
    }
}
