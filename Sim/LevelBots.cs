using System;
using System.Collections.Generic;
using CoinChain.Core;

namespace CoinChain.Sim
{
    /// <summary>
    /// Goal-aware planner for levels. Same honesty rules as <see cref="PlannerBot"/>: look-ahead runs on Lookahead clones, so
    /// refills are Unknown (never peeked, even though level refills are deterministic) and no RNG stream is touched.
    /// Depth 2: every legal move is applied and scored; the best <see cref="Beam"/> are expanded by applying every visible
    /// follow-up move; value = best leaf. Leaf value = goal progress (capped per goal) + partial-progress hints + the usual
    /// board heuristic; a state where every goal is done scores 1e7 - 1e5 * moves played (win, the sooner the better).
    /// </summary>
    public sealed class GoalPlanner : Bot
    {
        readonly LevelGoal[] goals;
        readonly int tiles0, crates0;
        readonly MoveEnumerator en1;
        readonly GameState c1, c2;
        readonly double expRefill;
        public int Beam = 10;
        public double Alpha = 0.5, WQuarter = 3, WHot = 2;
        // value of one unit of goal progress
        public double UnitBankCent = 3.0, UnitCoin = 300, UnitStreakBar = 500, UnitTile = 300, UnitCrate = 250;
        double[] q = new double[512];
        int[] order = new int[512];

        public GoalPlanner(LevelGame game) : this(game.Config, game.Topology, game.Definition.Goals, game.InitialTiles, game.InitialCrates) { }

        public GoalPlanner(GameConfig cfg, Topology topo, LevelGoal[] goals, int initialTiles, int initialCrates)
        {
            this.goals = goals;
            tiles0 = initialTiles;
            crates0 = initialCrates;
            en1 = new MoveEnumerator(cfg, topo);
            c1 = new GameState(cfg, topo);
            c2 = new GameState(cfg, topo);
            expRefill = cfg.ExpectedRefillValue();
        }

        public override string Name => "GoalPlanner";

        double Unit(GoalType t)
        {
            switch (t)
            {
                case GoalType.BankCents: return UnitBankCent;
                case GoalType.MakeCoins: return UnitCoin;
                case GoalType.StreakBars: return UnitStreakBar;
                case GoalType.ClearAllTiles: return UnitTile;
                default: return UnitCrate;
            }
        }

        public double Eval(GameState s)
        {
            double v = 0;
            bool all = true;
            for (int k = 0; k < goals.Length; k++)
            {
                var g = goals[k];
                int tgt = LevelRules.Target(g, tiles0, crates0);
                int cur = LevelRules.Current(g, s);
                bool done = LevelRules.Done(g, s, tiles0, crates0);
                v += Unit(g.Type) * Math.Min(cur, tgt);
                if (done) continue;
                all = false;
                v += Partial(g, s);
            }
            if (all) return 1e7 - 1e5 * s.MovesPlayed;
            return v + H(s);
        }

        double Partial(LevelGoal g, GameState s)
        {
            int[] c = s.Cells;
            switch (g.Type)
            {
                case GoalType.StreakBars:
                    if (s.HotCell >= 0 && c[s.HotCell] > 0) return 3.0 * c[s.HotCell] * Math.Min(s.Streak, g.Value - 1);
                    return 0;
                case GoalType.MakeCoins:
                {
                    int feed = g.Value == 25 ? 10 : g.Value == 10 ? 5 : g.Value == 5 ? 1 : 0;
                    double per = g.Value == 25 ? 12 : g.Value == 10 ? 6 : 1;
                    int n = 0;
                    for (int i = 0; i < c.Length; i++) if (c[i] == feed) n++;
                    return per * n;
                }
                default: return 0;
            }
        }

        double H(GameState s)
        {
            int[] c = s.Cells;
            var topo = s.Topo;
            double known = 0;
            int unknown = 0, pairs = 0;
            for (int i = 0; i < c.Length; i++)
            {
                int v = c[i];
                if (v == GameState.Unknown) { unknown++; continue; }
                known += v;
                if (v >= 25)
                {
                    for (int k = topo.NbrStart[i]; k < topo.NbrStart[i + 1]; k++)
                    {
                        int nb = topo.Nbr[k];
                        if (nb > i && c[nb] >= 25) pairs++;
                    }
                }
            }
            double h = Alpha * (known + expRefill * unknown) + WQuarter * pairs;
            if (s.HotCell >= 0 && c[s.HotCell] > 0) h += WHot * s.Config.StreakMultiplier(s.Streak) * c[s.HotCell];
            return h;
        }

        bool Won(GameState s) { return LevelRules.AllDone(goals, s, tiles0, crates0); }

        public override int Choose(GameState s, MoveEnumerator en, int horizon, ref ulong botRng)
        {
            int n = en.Count;
            if (n == 1) return 0;
            if (q.Length < n) { q = new double[n * 2]; order = new int[n * 2]; }
            var moves = en.Moves;
            for (int i = 0; i < n; i++)
            {
                c1.CopyFrom(s);
                c1.Lookahead = true;
                c1.RefillOverride = null;
                Rules.Apply(c1, moves[i]);
                q[i] = Eval(c1);
                order[i] = i;
            }
            int depth = Math.Min(2, horizon);
            if (depth <= 1) return ArgMax(n, i => q[i], null, ref botRng);

            int b1 = Math.Min(Beam, n);
            PartialSortDesc(q, order, n, b1, ref botRng);
            int best = -1, ties = 0;
            double bestV = double.NegativeInfinity;
            for (int k = 0; k < b1; k++)
            {
                int i = order[k];
                double v;
                c1.CopyFrom(s);
                c1.Lookahead = true;
                c1.RefillOverride = null;
                Rules.Apply(c1, moves[i]);
                if (Won(c1)) v = q[i];
                else
                {
                    int n2 = en1.Enumerate(c1);
                    if (n2 == 0) v = q[i];
                    else
                    {
                        v = double.NegativeInfinity;
                        var m2 = en1.Moves;
                        for (int j = 0; j < n2; j++)
                        {
                            c2.CopyFrom(c1);
                            Rules.Apply(c2, m2[j]);
                            double e = Eval(c2);
                            if (e > v) v = e;
                        }
                    }
                }
                if (v > bestV + 1e-9) { bestV = v; best = i; ties = 1; }
                else if (Math.Abs(v - bestV) <= 1e-9) { ties++; if (Rng.NextInt(ref botRng, ties) == 0) best = i; }
            }
            return best;
        }

        static void PartialSortDesc(double[] score, int[] order, int n, int k, ref ulong rng)
        {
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

    /// <summary>Takes a uniformly random valid move with probability Eps, else asks the inner bot (an imperfect human proxy).</summary>
    public sealed class NoisyBot : Bot
    {
        readonly Bot inner;
        readonly double eps;
        public NoisyBot(Bot inner, double eps) { this.inner = inner; this.eps = eps; }
        public override string Name => "Noisy" + eps.ToString("0.00") + "(" + inner.Name + ")";
        public override int Choose(GameState s, MoveEnumerator en, int horizon, ref ulong botRng)
        {
            if (Rng.NextDouble(ref botRng) < eps) return Rng.NextInt(ref botRng, en.Count);
            return inner.Choose(s, en, horizon, ref botRng);
        }
    }

    public sealed class LevelRun
    {
        public bool Won;
        /// <summary>Moves to win, or moves played when not won.</summary>
        public int Moves;
        /// <summary>Move number (1-based) of the first dead-board revive, or -1.</summary>
        public int DeadAt = -1;
        /// <summary>Per goal: move number at which it first became done, or -1.</summary>
        public int[] GoalAt;
        public List<int[]> Paths;
        public ulong BotSeed;
    }

    public enum LevelBotKind { Planner, Greedy, GreedyBig, Noisy15, Noisy30 }

    public static class LevelRunner
    {
        public static Bot MakeBot(LevelBotKind kind, LevelGame g)
        {
            switch (kind)
            {
                case LevelBotKind.Greedy: return new GreedyBot();
                case LevelBotKind.GreedyBig: return new GreedyBigBot();
                case LevelBotKind.Noisy15: return new NoisyBot(new GoalPlanner(g), 0.15);
                case LevelBotKind.Noisy30: return new NoisyBot(new GoalPlanner(g), 0.30);
                default: return new GoalPlanner(g);
            }
        }

        /// <summary>
        /// Play one attempt. Stops at a win or after <paramref name="cap"/> moves. The bot is told the horizon
        /// <paramref name="horizonLimit"/> - moves used (the level's limit when calibrating "at the limit").
        /// Asserts that the bot never touches the game's refill / reshuffle streams.
        /// </summary>
        public static LevelRun Play(LevelDefinition def, LevelBotKind kind, ulong botSeed, int cap, int horizonLimit, bool recordPaths)
        {
            var g = new LevelGame(def, cap);
            var bot = MakeBot(kind, g);
            ulong brng = Rng.Seed(botSeed);
            var run = new LevelRun { GoalAt = new int[def.Goals.Length], BotSeed = botSeed };
            for (int k = 0; k < run.GoalAt.Length; k++) run.GoalAt[k] = -1;
            if (recordPaths) run.Paths = new List<int[]>();
            while (g.Status == LevelStatus.Playing)
            {
                int n = g.Enumerator.Enumerate(g.State);
                if (n == 0) throw new InvalidOperationException("no move after EnsureMove");
                ulong r0 = g.State.RngState;
                ulong cols = ColHash(g.State);
                int horizon = Math.Max(1, horizonLimit - g.MovesUsed);
                int pick = bot.Choose(g.State, g.Enumerator, horizon, ref brng);
                if (g.State.RngState != r0 || ColHash(g.State) != cols) throw new InvalidOperationException("bot touched the game RNG");
                var m = g.Enumerator.Moves[pick];
                if (recordPaths) run.Paths.Add(MaskToPath(g.State, m));
                var res = g.Play(m);
                if (res.DeadBoard && run.DeadAt < 0) run.DeadAt = g.MovesUsed;
                for (int k = 0; k < run.GoalAt.Length; k++)
                    if (run.GoalAt[k] < 0 && LevelRules.Done(def.Goals[k], g.State, g.InitialTiles, g.InitialCrates)) run.GoalAt[k] = g.MovesUsed;
            }
            run.Won = g.Status == LevelStatus.Won;
            run.Moves = g.MovesUsed;
            return run;
        }

        static ulong ColHash(GameState s)
        {
            if (s.ColumnRng == null) return 0;
            ulong h = 17;
            foreach (ulong c in s.ColumnRng) h = Rng.Mix(h ^ c);
            return h;
        }

        /// <summary>An ordered drawing path for a move (cells of the mask, consecutive cells adjacent, ending on the placement
        /// cell for merges), checked with Rules.ValidatePath.</summary>
        public static int[] MaskToPath(GameState s, Move m)
        {
            int len = Rules.PopCount(m.Mask);
            var path = new int[len];
            var topo = s.Topo;
            bool Rec(int cell, ulong used, int depth)
            {
                path[depth] = cell;
                if (depth == len - 1) return m.Place < 0 || cell == m.Place;
                for (int k = topo.NbrStart[cell]; k < topo.NbrStart[cell + 1]; k++)
                {
                    int nb = topo.Nbr[k];
                    if (!m.Contains(nb) || ((used >> nb) & 1UL) != 0) continue;
                    if (Rec(nb, used | (1UL << nb), depth + 1)) return true;
                }
                return false;
            }
            ulong mm = m.Mask;
            while (mm != 0)
            {
                int c = Rules.TrailingZeros(mm);
                mm &= mm - 1;
                if (m.Place >= 0 && len > 1 && c == m.Place) continue;
                if (Rec(c, 1UL << c, 0))
                {
                    if (!Rules.ValidatePath(s, path, out int sum, out string why) || sum != m.Sum) throw new InvalidOperationException("MaskToPath produced an invalid path: " + why);
                    return (int[])path.Clone();
                }
            }
            throw new InvalidOperationException("no drawing order for move " + m);
        }

        /// <summary>Exact check (real refills, every 1- and 2-move sequence): can any single goal be completed in under 3 moves?</summary>
        public static bool AnyGoalWithinTwo(LevelDefinition def, out string which)
        {
            which = null;
            var g = new LevelGame(def, 0);
            var en0 = g.Enumerator;
            var en1 = new MoveEnumerator(g.Config, g.Topology);
            var en2 = new MoveEnumerator(g.Config, g.Topology);
            int n0 = en0.Enumerate(g.State);
            var first = new Move[n0];
            Array.Copy(en0.Moves, first, n0);
            var s1 = new GameState(g.Config, g.Topology);
            var s2 = new GameState(g.Config, g.Topology);
            for (int i = 0; i < n0; i++)
            {
                s1.CopyFrom(g.State);
                Rules.Apply(s1, first[i], en2);
                if (AnyDone(def, g, s1, out which)) return true;
                int n1 = en1.Enumerate(s1);
                for (int j = 0; j < n1; j++)
                {
                    s2.CopyFrom(s1);
                    Rules.Apply(s2, en1.Moves[j], en2);
                    if (AnyDone(def, g, s2, out which)) return true;
                }
            }
            return false;
        }

        static bool AnyDone(LevelDefinition def, LevelGame g, GameState s, out string which)
        {
            for (int k = 0; k < def.Goals.Length; k++)
                if (LevelRules.Done(def.Goals[k], s, g.InitialTiles, g.InitialCrates)) { which = def.Goals[k].Code(); return true; }
            which = null;
            return false;
        }
    }
}
