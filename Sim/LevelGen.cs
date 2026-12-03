using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CoinChain.Core;

namespace CoinChain.Sim
{
    /// <summary>One campaign slot: what the generator should build at this position.</summary>
    public sealed class Slot
    {
        public int Id, Room, Number;
        public int W, H;
        public string MaskName = "full";
        public string[] Mask;          // '#' = hole, '.' = cell (null = full)
        public string[] Fixed;         // guided levels: exact starting board tokens (rows)
        public int[] Weights = { 35, 30, 25, 10 };
        public bool WeightsSet;
        public int Crates, Tiles;
        public LevelGoal[] Goals;
        public bool Intro, Guided, Breather;
        public string Hint = "";
        public double Slack;
        public double BandLo, BandHi;
        public int MinExtra = 2;       // limit >= planner moves + MinExtra

        public string Mechanics()
        {
            var m = new List<string>();
            if (Mask != null) m.Add("holes");
            if (Tiles > 0 || (Fixed != null && Fixed.Any(r => r.Contains("t")))) m.Add("tiles");
            if (Crates > 0 || (Fixed != null && Fixed.Any(r => r.Contains("c")))) m.Add("crates");
            if (Goals.Any(g => g.Type == GoalType.StreakBars)) m.Add("streak");
            if (m.Count == 0) m.Add("basic");
            return string.Join(",", m);
        }
    }

    public sealed class Candidate
    {
        public int Index;
        public LevelDefinition Def;
        public string Reject;
        public int P = -1;
        public LevelRun BestPlanner;
        public List<LevelRun> PlannerRuns = new List<LevelRun>();
        public LevelRun Greedy, GreedyBig;
        public List<LevelRun> N15 = new List<LevelRun>(), N30 = new List<LevelRun>();
        public int L;
        public double Rate15, Rate30;
        public double Fit = double.MaxValue;
        public bool InBand;
        public int CalDead;
        public double ms;
    }

    public static class LevelGen
    {
        public static readonly string[] RoomNames = { "My Place", "Market Street", "The Workshop", "The Getaway" };   // places (saving-up theme)

        // ------------------------------------------------------------------ masks
        static readonly Dictionary<string, string[]> Masks = new Dictionary<string, string[]>
        {
            // every corridor is at least 2 cells wide: 1-wide corridors (lattices, snakes) dead-lock constantly at chain 6
            ["donut5"] = new[] { ".....", ".....", "..#..", ".....", "....." },
            ["ring6"] = new[] { "......", "......", "..##..", "..##..", "......", "......" },
            ["waist5x6"] = new[] { ".....", ".....", "#...#", "#...#", ".....", "....." },
            ["pillars6x7"] = new[] { "......", "......", ".#..#.", "......", ".#..#.", "......", "......" },
            ["waist5x7"] = new[] { ".....", ".....", "#...#", "#...#", "#...#", ".....", "....." },
            ["plus6"] = new[] { "##..##", "##..##", "......", "......", "##..##", "##..##" },
            ["hourglass6x7"] = new[] { "......", "#....#", "##..##", "##..##", "#....#", "......", "......" },
            ["wall6"] = new[] { "......", "...#..", "...#..", "......", "..#...", "..#..." },
            ["comb6x7"] = new[] { "#..#..", "#..#..", "......", "......", "......", "......", "......" },
            ["zag5x7"] = new[] { ".....", ".....", "###..", ".....", "..###", ".....", "....." },
            ["tee6x6"] = new[] { "......", "......", "......", "......", "##..##", "##..##" },
            ["diamond6"] = new[] { "##..##", "#....#", "......", "......", "#....#", "##..##" },
            ["scatter6x7"] = new[] { "......", ".#..#.", "......", "...#..", "......", ".#..#.", "......" },
            ["zag6x7"] = new[] { "......", "......", "###...", "......", "......", "...###", "......" },
            ["chambers6x7"] = new[] { "......", ".#..#.", ".#..#.", "......", "..##..", "......", "......" },
            ["ring6x7"] = new[] { "......", "......", "..##..", "..##..", "..##..", "......", "......" },
            ["notch5x6"] = new[] { ".....", ".....", "##...", "...##", ".....", "....." },
            ["arch6x7"] = new[] { "......", "......", "......", "......", "..##..", "..##..", "..##.." },
            ["corners6x7"] = new[] { "#....#", "......", "......", "......", "......", "......", "##..##" },
        };

        // ------------------------------------------------------------------ campaign
        static Slot S(int w, int h, params LevelGoal[] goals) { return new Slot { W = w, H = h, Goals = goals }; }
        static Slot M(this Slot s, string mask) { s.MaskName = mask; s.Mask = Masks[mask]; return s; }
        static Slot Wt(this Slot s, params int[] w) { s.Weights = w; s.WeightsSet = true; return s; }
        static Slot Cr(this Slot s, int n) { s.Crates = n; return s; }
        static Slot Ti(this Slot s, int n) { s.Tiles = n; return s; }
        static Slot Intro(this Slot s, string hint) { s.Intro = true; s.Hint = hint; return s; }
        static Slot Breather(this Slot s) { s.Breather = true; return s; }
        static Slot Guided(this Slot s, string hint, params string[] board) { s.Guided = true; s.Intro = true; s.Hint = hint; s.Fixed = board; s.MinExtra = 3; return s; }

        static LevelGoal B(int c) => LevelGoal.Bank(c);
        static LevelGoal Mk(int v, int n) => LevelGoal.Make(v, n);
        static LevelGoal St(int k, int n) => LevelGoal.Streak(k, n);
        static LevelGoal T() => LevelGoal.Tiles();
        static LevelGoal C() => LevelGoal.Crates();

        public static List<Slot> Campaign()
        {
            var L = new List<Slot>
            {
                // ---- Room 1: Front Desk (teaching) ----
                S(4, 4, Mk(5, 2)).Wt(70, 30, 0, 0).Guided("Drag across coins that add up to 5¢.",
                    "1 1 1 1", "5 1 1 1", "1 1 1 5", "1 1 1 1"),
                S(4, 4, Mk(10, 2)).Wt(40, 50, 10, 0).Guided("Paths can turn corners. Make 10¢.",
                    "5 1 1 5", "1 5 5 1", "5 1 1 5", "1 5 1 1"),
                S(4, 5, Mk(25, 1)).Wt(30, 40, 30, 0).Guided("The new coin lands where you stop.",
                    "10 5 1 1", "1 10 5 1", "5 1 10 1", "1 5 1 10", "1 1 5 1"),
                S(4, 5, B(100)).Wt(35, 30, 25, 10).Guided("Make $1 and it goes in the jar.",
                    "25 25 10 1", "25 10 5 1", "5 25 1 5", "10 1 5 1", "1 5 1 1"),
                S(5, 5, St(2, 1)).Wt(40, 35, 20, 5).Guided("Shiny coin. Use it in your next path for a streak.",
                    "1 1 5 1 1", "1 10 10 1 5", "5 1 25 25 25", "1 1 1 1 1", "1 5 1 1 5"),
                S(5, 5, Mk(25, 3)),
                S(5, 5, B(300)),
                S(5, 6, Mk(10, 3), Mk(25, 3)),
                S(5, 6, B(400)),
                S(6, 6, Mk(25, 4)),
                S(6, 6, B(600)),
                S(4, 6, Mk(10, 5)).Breather(),
                S(6, 7, B(700)),
                S(6, 6, Mk(25, 3), B(300)),
                S(6, 7, B(900)),
                // ---- Room 2: Corridor (holes) ----
                S(6, 6, Mk(10, 4)).M("ring6").Intro("Gaps stay empty. Coins fall past."),
                S(5, 6, B(300)).M("waist5x6"),
                S(6, 6, Mk(25, 5)).M("plus6"),
                S(6, 7, B(600)).M("pillars6x7"),
                S(5, 7, Mk(25, 5)).M("waist5x7"),
                S(6, 6, Mk(10, 3), B(300)).M("wall6"),
                S(5, 5, Mk(10, 5)).M("donut5").Breather(),
                S(6, 7, B(700)).M("hourglass6x7"),
                S(5, 7, Mk(25, 6), Mk(10, 3)).M("zag5x7"),
                S(6, 7, Mk(25, 3), B(500)).M("comb6x7"),
                S(6, 6, B(500)).M("tee6x6"),
                S(6, 7, Mk(25, 8)).M("zag6x7"),
                S(6, 6, B(300)).M("diamond6").Breather(),
                S(6, 7, Mk(25, 3), B(500)).M("scatter6x7"),
                S(6, 7, B(900)).M("chambers6x7"),
                // ---- Room 3: Deposit Boxes (tiles) ----
                S(5, 5, T()).Ti(3).Intro("End a path on an IOU to pay it."),
                S(5, 6, T()).Ti(4),
                S(6, 6, T()).Ti(5),
                S(6, 6, T(), B(300)).Ti(4).M("ring6"),
                S(5, 7, T()).Ti(5),
                S(6, 7, T(), Mk(25, 3)).Ti(6),
                S(4, 6, T(), Mk(10, 3)).Ti(3).Breather(),
                S(6, 7, T(), B(400)).Ti(5).M("ring6x7"),
                S(6, 7, T()).Ti(6).M("pillars6x7"),
                S(6, 7, T()).Ti(6).M("hourglass6x7"),
                S(5, 6, T(), B(500)).Ti(4).M("notch5x6"),
                S(6, 6, T()).Ti(4).Breather(),
                S(6, 7, T(), B(400)).Ti(7),
                S(6, 7, T(), Mk(25, 3)).Ti(6).M("corners6x7"),
                S(6, 7, T(), B(600)).Ti(8),
                // ---- Room 4: Strongroom (crates, streak bars) ----
                S(5, 5, C()).Cr(4).Intro("Merge next to a box to open it."),
                S(5, 6, C()).Cr(6),
                S(6, 6, C(), Mk(25, 3)).Cr(6),
                S(5, 6, St(2, 2)).Intro("Only bills made on a streak count here."),
                S(6, 6, St(2, 3)),
                S(6, 7, C(), B(500)).Cr(8),
                S(5, 5, C()).Cr(5).Breather(),
                S(6, 7, St(3, 1)).Wt(35, 30, 25, 10).Intro("Streak 3: grow the shiny coin twice, then make $1."),
                S(6, 6, C(), St(2, 2)).Cr(6),
                S(6, 7, C(), Mk(25, 5)).Cr(6).M("arch6x7"),
                S(6, 7, St(3, 2)).Wt(35, 30, 25, 10),
                S(5, 6, C(), B(300)).Cr(5).Breather(),
                S(6, 7, C(), St(3, 1)).Cr(10).Wt(25, 35, 30, 10),
                S(6, 7, T(), C()).Ti(5).Cr(6),
                S(6, 7, C(), St(3, 2)).Cr(8).Wt(25, 35, 30, 10),
            };
            for (int i = 0; i < L.Count; i++)
            {
                var s = L[i];
                s.Id = i + 1;
                s.Room = i / 15 + 1;
                s.Number = i % 15 + 1;
                s.Slack = 1.7 - 0.5 * i / (L.Count - 1.0);
                (double lo, double hi) band;
                int r = s.Room, n = s.Number;
                if (r == 1) band = n <= 10 ? (0.95, 1.0) : (0.90, 1.0);
                else if (r == 2) band = n <= 7 ? (0.85, 1.0) : (0.75, 0.95);
                else if (r == 3) band = n <= 7 ? (0.72, 0.92) : (0.65, 0.85);
                else band = n <= 7 ? (0.62, 0.85) : (0.55, 0.75);
                if (s.Intro || s.Breather) { band = (0.95, 1.0); s.Slack = Math.Max(s.Slack + 0.2, 1.5); }
                s.BandLo = band.lo;
                s.BandHi = band.hi;
                // refill weights: fewer pennies and quarters on small / shaped / crated boards (they clog into dead boards);
                // full 6x6+ boards keep more pennies for variety. Guided levels set their own.
                if (!s.WeightsSet)
                    s.Weights = (s.W * s.H <= 30 || s.Mask != null || s.Crates > 0) ? new[] { 15, 45, 35, 5 } : new[] { 25, 40, 30, 5 };
            }
            return L;
        }

        // ------------------------------------------------------------------ candidate construction
        static LevelDefinition Build(Slot slot, int candidate)
        {
            ulong seed = Rng.Mix((ulong)slot.Id * 1000003UL + (ulong)candidate * 7919UL + 0x5EED);
            var def = new LevelDefinition
            {
                Id = slot.Id, Room = slot.Room, Number = slot.Number, Intro = slot.Intro, Hint = slot.Intro ? slot.Hint : "",
                Mechanics = slot.Mechanics(), Width = slot.W, Height = slot.H, Weights = (int[])slot.Weights.Clone(),
                Seed = (int)(seed & 0x7FFFFFFF), MaxChain = 6, Bar = BarRule.AnySum, Payout = StreakPayout.Linear,
                Goals = slot.Goals.Select(g => new LevelGoal(g.Type, g.Count, g.Value)).ToArray()
            };
            if (slot.Fixed != null)
            {
                def.Board = slot.Fixed.Select(r => string.Join(" ", r.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => t.PadLeft(3)))).ToArray();
                return def;
            }
            int w = slot.W, h = slot.H, n = w * h;
            ulong holes = 0;
            if (slot.Mask != null)
                for (int r = 0; r < h; r++) for (int c = 0; c < w; c++) if (slot.Mask[r][c] == '#') holes |= 1UL << (r * w + c);
            ulong rng = Rng.Seed(seed ^ 0xB0A2DUL);
            var cfg = new GameConfig { Width = w, Height = h, CustomWeights = slot.Weights };
            var cells = new int[n];
            for (int i = 0; i < n; i++) if (((holes >> i) & 1UL) == 0) cells[i] = Rules.DrawWeighted(cfg, ref rng);
            var topo = new Topology(w, h, false, holes);
            ulong crates = 0, tiles = 0;
            for (int k = 0; k < slot.Crates; k++)
            {
                for (int tries = 0; tries < 200; tries++)
                {
                    int i = Rng.NextInt(ref rng, n);
                    if (((holes | crates) >> i & 1UL) != 0) continue;
                    // keep crates off the top row (they would block refill-heavy columns visually) and avoid 3 crates touching
                    if (i < w && tries < 150) continue;
                    int touching = 0;
                    for (int q = topo.NbrStart[i]; q < topo.NbrStart[i + 1]; q++) if (((crates >> topo.Nbr[q]) & 1UL) != 0) touching++;
                    if (touching > 1 && tries < 150) continue;
                    crates |= 1UL << i;
                    break;
                }
            }
            for (int k = 0; k < slot.Tiles; k++)
            {
                for (int tries = 0; tries < 200; tries++)
                {
                    int i = Rng.NextInt(ref rng, n);
                    if (((holes | crates | tiles) >> i & 1UL) != 0) continue;
                    bool adj = false;
                    for (int q = topo.NbrStart[i]; q < topo.NbrStart[i + 1]; q++) if (((tiles >> topo.Nbr[q]) & 1UL) != 0) adj = true;
                    if (adj && tries < 150) continue; // spread tiles out
                    tiles |= 1UL << i;
                    break;
                }
            }
            def.SetBoard(w, h, cells, holes, crates, tiles);
            return def;
        }

        // ------------------------------------------------------------------ calibration
        public sealed class GenOptions
        {
            public int Batch = 16;
            public int Batches = 6;
            public int Runs = 40;        // fresh noisy runs per epsilon at the chosen limit (reported)
            public int CalRuns = 96;     // noisy runs per epsilon used to choose the limit
            public int PlannerSeeds = 2;
            public int Cap = 70;
            public string Out = "Levels";
            public int From = 1, To = 60;
            public bool Quiet;
        }

        static ulong BotSeed(int levelId, int cand, int kind, int run) => Rng.Mix(((ulong)levelId << 40) ^ ((ulong)cand << 24) ^ ((ulong)kind << 16) ^ (ulong)run ^ 0xB07UL);

        static Candidate Calibrate(Slot slot, int idx, GenOptions o)
        {
            var sw = Stopwatch.StartNew();
            var c = new Candidate { Index = idx };
            try
            {
                c.Def = Build(slot, idx);
                var def = c.Def;
                var g0 = new LevelGame(def, 0);
                if (g0.State.InitialShuffles > 0 || g0.State.Redraws > 0) { c.Reject = "start board has no move"; return c; }
                for (int k = 0; k < def.Goals.Length; k++)
                    if (LevelRules.Done(def.Goals[k], g0.State, g0.InitialTiles, g0.InitialCrates)) { c.Reject = "goal done at start"; return c; }
                if (!slot.Guided && LevelRunner.AnyGoalWithinTwo(def, out string which)) { c.Reject = "goal " + which + " reachable in <3 moves"; return c; }

                for (int ps = 0; ps < o.PlannerSeeds; ps++)
                {
                    var run = LevelRunner.Play(def, LevelBotKind.Planner, BotSeed(slot.Id, idx, 0, ps), o.Cap, o.Cap, true);
                    c.PlannerRuns.Add(run);
                    if (run.Won && (c.BestPlanner == null || run.Moves < c.BestPlanner.Moves)) c.BestPlanner = run;
                }
                if (c.BestPlanner == null) { c.Reject = "planner cannot win in " + o.Cap; return c; }
                c.P = c.BestPlanner.Moves;
                int ncap = Math.Min(o.Cap, (int)Math.Ceiling(c.P * 2.6) + 4);
                c.Greedy = LevelRunner.Play(def, LevelBotKind.Greedy, BotSeed(slot.Id, idx, 1, 0), ncap, ncap, false);
                c.GreedyBig = LevelRunner.Play(def, LevelBotKind.GreedyBig, BotSeed(slot.Id, idx, 2, 0), ncap, ncap, false);
                for (int r = 0; r < o.CalRuns; r++)
                {
                    c.N15.Add(LevelRunner.Play(def, LevelBotKind.Noisy15, BotSeed(slot.Id, idx, 3, r), ncap, ncap, false));
                    c.N30.Add(LevelRunner.Play(def, LevelBotKind.Noisy30, BotSeed(slot.Id, idx, 4, r), ncap, ncap, false));
                }
                // choose the limit
                int lmin = Math.Max(c.P + slot.MinExtra, (int)Math.Ceiling(c.P * 1.1));
                int lmax = Math.Max(lmin, Math.Min(ncap, (int)Math.Ceiling(c.P * (slot.Intro || slot.Breather ? 2.5 : 2.0))));
                double ls = c.P * slot.Slack;
                double center = (slot.BandLo + slot.BandHi) / 2, width = Math.Max(0.05, slot.BandHi - slot.BandLo);
                double bestFit = double.MaxValue, bestOut = double.MaxValue;
                int bestL = -1, bestOutL = -1;
                for (int L = lmin; L <= lmax; L++)
                {
                    double rate = c.N15.Count(x => x.Won && x.Moves <= L) / (double)c.N15.Count;
                    double fit = Math.Abs(rate - center) / width + 0.8 * Math.Abs(L - ls) / Math.Max(1.0, ls);
                    // select inside a slightly narrower band, so sampling noise in the fresh runs rarely pushes a level out
                    double m = slot.BandHi - slot.BandLo >= 0.12 ? 0.03 : 0;
                    bool inBand = rate >= slot.BandLo + m - 1e-9 && rate <= Math.Min(1.0, slot.BandHi - m) + 1e-9 || (slot.BandHi >= 1.0 && rate >= slot.BandLo + m - 1e-9);
                    if (inBand && fit < bestFit) { bestFit = fit; bestL = L; }
                    double outBy = rate < slot.BandLo ? slot.BandLo - rate : rate > slot.BandHi ? rate - slot.BandHi : 0;
                    double outScore = outBy * 10 + 0.1 * Math.Abs(L - ls) / Math.Max(1.0, ls);
                    if (outScore < bestOut) { bestOut = outScore; bestOutL = L; }
                }
                c.InBand = bestL >= 0;
                c.L = c.InBand ? bestL : bestOutL;
                c.Fit = c.InBand ? bestFit : 1000 + bestOut;
                c.Rate15 = c.N15.Count(x => x.Won && x.Moves <= c.L) / (double)c.N15.Count;
                c.Rate30 = c.N30.Count(x => x.Won && x.Moves <= c.L) / (double)c.N30.Count;
                // dead boards inside the window that matters (up to the limit or the win): none allowed on the planner /
                // Greedy / GreedyBig runs (and, in Finalize, on the recorded fresh noisy runs); at most 3% of the calibration
                // noisy runs, and fewer is preferred.
                foreach (var run in c.PlannerRuns.Concat(new[] { c.Greedy, c.GreedyBig }))
                    if (run.DeadAt > 0 && run.DeadAt <= c.L) { c.Reject = "dead board on a planner/greedy run"; return c; }
                int calRuns = c.N15.Count + c.N30.Count;
                c.CalDead = c.N15.Concat(c.N30).Count(r => r.DeadAt > 0 && r.DeadAt <= c.L);
                if (c.CalDead > 0.03 * calRuns) { c.Reject = "dead boards on >3% of calibration runs"; return c; }
                c.Fit += 3.0 * c.CalDead / calRuns;
                if (!c.InBand) c.Reject = "noisy win rate out of band (best " + c.Rate15.ToString("0.00") + " at L=" + c.L + ")";
                return c;
            }
            catch (Exception e)
            {
                c.Reject = "exception: " + e.Message;
                return c;
            }
            finally { c.ms = sw.Elapsed.TotalMilliseconds; }
        }

        static bool NearDuplicate(LevelDefinition a, LevelDefinition b)
        {
            if (a.Width != b.Width || a.Height != b.Height) return false;
            a.ParseBoard(out int[] ca, out ulong ha, out ulong cra, out ulong ta);
            b.ParseBoard(out int[] cb, out ulong hb, out ulong crb, out ulong tb);
            if (ha != hb) return false;
            string ga = string.Join("+", a.Goals.Select(g => g.Code()).OrderBy(x => x));
            string gb = string.Join("+", b.Goals.Select(g => g.Code()).OrderBy(x => x));
            if (ga != gb) return false;
            int same = 0, cells = 0;
            for (int i = 0; i < ca.Length; i++) { if (((ha >> i) & 1UL) != 0) continue; cells++; if (ca[i] == cb[i]) same++; }
            return same >= 0.6 * cells || (cra == crb && cra != 0) || (ta == tb && ta != 0);
        }

        /// <summary>Final measurement at the chosen limit with fresh bot seeds (limit-aware horizon) and the stars.</summary>
        static bool Finalize(Slot slot, Candidate c, GenOptions o, out string why)
        {
            why = null;
            var def = c.Def;
            int L = c.L;
            def.MoveLimit = L;
            // planner proof at the limit (the bot knows the horizon); verify replays exactly this.
            LevelRun proof = null;
            int proofSeed = -1;
            for (int ps = 0; ps < 8; ps++)
            {
                int seed = 1000 + ps;
                var run = LevelRunner.Play(def, LevelBotKind.Planner, (ulong)seed, L, L, true);
                if (run.Won && run.DeadAt < 0 && (proof == null || run.Moves < proof.Moves)) { proof = run; proofSeed = seed; }
            }
            if (proof == null) { why = "planner fails at the limit with a known horizon"; return false; }
            var n15 = new LevelRun[o.Runs];
            var n30 = new LevelRun[o.Runs];
            Parallel.For(0, 2 * o.Runs, k =>
            {
                if (k < o.Runs) n15[k] = LevelRunner.Play(def, LevelBotKind.Noisy15, BotSeed(slot.Id, c.Index, 13, k), L, L, false);
                else n30[k - o.Runs] = LevelRunner.Play(def, LevelBotKind.Noisy30, BotSeed(slot.Id, c.Index, 14, k - o.Runs), L, L, false);
            });
            if (n15.Concat(n30).Any(r => r.DeadAt > 0)) { why = "dead board on a fresh noisy run at the limit"; return false; }
            var wins15 = n15.Where(r => r.Won).Select(r => r.Moves).OrderBy(x => x).ToList();
            double median = wins15.Count == 0 ? L : (wins15.Count % 2 == 1 ? wins15[wins15.Count / 2] : (wins15[wins15.Count / 2 - 1] + wins15[wins15.Count / 2]) / 2.0);
            int pBest = Math.Min(c.P, proof.Moves);
            def.Star3 = Math.Max(1, L - pBest);
            def.Star2 = Math.Max(0, Math.Min(def.Star3 - 1, L - (int)Math.Ceiling(median)));
            if (def.Star2 < 1 && def.Star3 >= 2) def.Star2 = 1;
            def.Calibration = new LevelCalibration
            {
                PlannerMoves = proof.Moves,
                PlannerSeed = proofSeed,
                GreedyWon = c.Greedy.Won && c.Greedy.Moves <= L,
                GreedyMoves = c.Greedy.Won && c.Greedy.Moves <= L ? c.Greedy.Moves : L,
                GreedyBigWon = c.GreedyBig.Won && c.GreedyBig.Moves <= L,
                GreedyBigMoves = c.GreedyBig.Won && c.GreedyBig.Moves <= L ? c.GreedyBig.Moves : L,
                Noisy15 = n15.Count(r => r.Won) / (double)o.Runs,
                Noisy30 = n30.Count(r => r.Won) / (double)o.Runs,
                NoisyRuns = o.Runs,
                Noisy15Median = median,
                DeadBoardSeen = false,
                CalibrationRuns = c.N15.Count + c.N30.Count,
                CalibrationDeadRuns = c.CalDead,
                Candidate = c.Index,
                Solution = proof.Paths.ToArray()
            };
            return true;
        }

        public sealed class Accepted
        {
            public Slot Slot;
            public LevelDefinition Def;
            public Candidate Cand;
            public bool OutOfBand;
            public int Tried;
            public Dictionary<string, int> Rejects = new Dictionary<string, int>();
        }

        public static int Generate(GenOptions o)
        {
            var slots = Campaign();
            var accepted = new List<Accepted>();
            string jsonPath = Path.Combine(o.Out, "campaign.json");
            // keep levels outside the requested range from an existing file (lets you regenerate a sub-range)
            LevelSet existing = File.Exists(jsonPath) ? LevelSet.FromJson(File.ReadAllText(jsonPath)) : null;
            var total = Stopwatch.StartNew();
            var failed = new List<int>();
            foreach (var slot in slots)
            {
                if (slot.Id < o.From || slot.Id > o.To)
                {
                    var old = existing?.Levels.FirstOrDefault(x => x.Id == slot.Id);
                    if (old != null) accepted.Add(new Accepted { Slot = slot, Def = old });
                    continue;
                }
                var sw = Stopwatch.StartNew();
                var acc = new Accepted { Slot = slot };
                var pool = new List<Candidate>();
                for (int b = 0; b < o.Batches && acc.Def == null; b++)
                {
                    int batch = o.Batch;
                    var cands = new Candidate[batch];
                    Parallel.For(0, batch, k => cands[k] = Calibrate(slot, b * o.Batch + k, o));
                    acc.Tried += batch;
                    foreach (var c in cands)
                    {
                        string key = c.Reject == null ? "ok" : c.Reject.Split('(')[0].Trim();
                        acc.Rejects[key] = acc.Rejects.TryGetValue(key, out int v) ? v + 1 : 1;
                    }
                    pool.AddRange(cands.Where(c => c.Reject == null || c.Reject.StartsWith("noisy win rate")));
                    foreach (var c in cands.Where(x => x.Reject == null).OrderBy(x => x.Fit).ThenBy(x => x.Index))
                    {
                        if (accepted.Any(a => a.Def != null && NearDuplicate(a.Def, c.Def))) { acc.Rejects["near-duplicate"] = acc.Rejects.TryGetValue("near-duplicate", out int v) ? v + 1 : 1; continue; }
                        if (!Finalize(slot, c, o, out string why)) { acc.Rejects[why] = acc.Rejects.TryGetValue(why, out int v2) ? v2 + 1 : 1; continue; }
                        acc.Def = c.Def; acc.Cand = c;
                        break;
                    }
                }
                if (acc.Def == null)
                {
                    // fallback: closest-to-band candidate that is winnable and dead-free (flagged in the report)
                    foreach (var c in pool.Where(x => x.Reject != null).OrderBy(x => x.Fit).ThenBy(x => x.Index))
                    {
                        if (accepted.Any(a => a.Def != null && NearDuplicate(a.Def, c.Def))) continue;
                        if (!Finalize(slot, c, o, out string why)) continue;
                        acc.Def = c.Def; acc.Cand = c; acc.OutOfBand = true;
                        break;
                    }
                }
                if (acc.Def == null)
                {
                    Console.WriteLine($"L{slot.Id:00}: FAILED after {acc.Tried} candidates: " + string.Join(", ", acc.Rejects.Select(kv => kv.Key + " x" + kv.Value)));
                    failed.Add(slot.Id);
                    continue;
                }
                accepted.Add(acc);
                var d = acc.Def; var cal = d.Calibration;
                Console.WriteLine($"L{slot.Id:00} R{slot.Room} {slot.W}x{slot.H} {slot.Mechanics(),-14} {string.Join("+", d.Goals.Select(x => x.Code())),-12} " +
                                  $"P {acc.Cand.P,2} L {d.MoveLimit,2} (x{d.MoveLimit / (double)acc.Cand.P:0.00} slack {slot.Slack:0.00}) n15 cal {acc.Cand.Rate15:0.00} final {cal.Noisy15:0.00} n30 {cal.Noisy30:0.00} " +
                                  $"band {slot.BandLo:0.00}-{slot.BandHi:0.00}{(acc.OutOfBand ? " OUT-OF-BAND" : "")} cand {acc.Cand.Index} tried {acc.Tried} {sw.Elapsed.TotalSeconds:0}s" +
                                  (o.Quiet ? "" : " | " + string.Join(", ", acc.Rejects.Select(kv => kv.Key + " x" + kv.Value))));
            }
            if (failed.Count > 0)
            {
                Console.WriteLine("FAILED slots: " + string.Join(", ", failed) + " - nothing written");
                return 1;
            }
            Directory.CreateDirectory(o.Out);
            var set = new LevelSet { Name = "CoinChain campaign 1", Version = 1, RoomNames = RoomNames };
            foreach (var a in accepted.OrderBy(a => a.Def.Id)) set.Levels.Add(a.Def);
            File.WriteAllText(jsonPath, set.ToJson());
            File.WriteAllText(Path.Combine(o.Out, "campaign-report.md"), Report(set, accepted, slots, total.Elapsed));
            Console.WriteLine($"wrote {jsonPath} ({set.Levels.Count} levels) and campaign-report.md in {total.Elapsed.TotalSeconds:0}s");
            return 0;
        }

        // ------------------------------------------------------------------ report
        static string Report(LevelSet set, List<Accepted> acc, List<Slot> slots, TimeSpan elapsed)
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine("# CoinChain campaign 1 - generation report");
            sb.AppendLine();
            sb.AppendLine("Generated by `dotnet build/Sim.dll levels gen` (" + elapsed.TotalMinutes.ToString("0.0", inv) + " min); re-proved by `levels verify`.");
            sb.AppendLine("Rules: variant C (Compound), linear payout, chain 2..6, any-sum bars, orthogonal paths, merged coin on the last cell; " +
                          "fixed starting boards; per-column refill streams (identical on every attempt).");
            sb.AppendLine();
            sb.AppendLine("Columns: **P** = goal-aware planner moves (depth-2 beam, refills unknown) with the known limit; **x** = limit / P; " +
                          "**Greedy / GBig** = Greedy and GreedyBig (goal-blind) - moves to win, or `-` if not won within the limit; " +
                          "**N15 / N30** = noisy-planner win rate at the limit (15% / 30% random moves; " + (set.Levels.FirstOrDefault()?.Calibration?.NoisyRuns ?? 0) +
                          " fresh runs each, not the runs used to pick the limit); **stars** = moves left needed for 2 / 3 stars; **band** = target N15 band; " +
                          "**dead** = calibration noisy runs that hit a dead board before the limit (the planner, Greedy, GreedyBig and the recorded fresh runs never do).");
            sb.AppendLine();
            sb.AppendLine("| # | room | size | mechanics | goals | limit | P | x | Greedy | GBig | N15 | N30 | stars 2/3 | band | dead | note |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var L in set.Levels)
            {
                var a = acc.First(x => x.Def.Id == L.Id);
                var cal = L.Calibration;
                var cfg = L.ToConfig();
                int holes = Rules.PopCount(cfg.HoleMask);
                string size = L.Width + "x" + L.Height + (holes > 0 ? " -" + holes : "");
                string goals = string.Join(" + ", L.Goals.Select(g => g.Describe(L.CountTiles(), L.CountCrates())));
                string note = (L.Intro ? "intro" : "") + (a.Slot.Breather ? "breather" : "") + (a.Slot.Guided ? " (guided)" : "") + (a.OutOfBand ? " OUT-OF-BAND" : "");
                sb.AppendLine($"| {L.Id} | {L.Room} | {size} | {L.Mechanics} | {goals} | {L.MoveLimit} | {cal.PlannerMoves} | {(L.MoveLimit / (double)cal.PlannerMoves).ToString("0.00", inv)} | " +
                              $"{(cal.GreedyWon ? cal.GreedyMoves.ToString() : "-")} | {(cal.GreedyBigWon ? cal.GreedyBigMoves.ToString() : "-")} | " +
                              $"{Pct(cal.Noisy15)} | {Pct(cal.Noisy30)} | {L.Star2}/{L.Star3} | {Pct(a.Slot.BandLo)}-{Pct(a.Slot.BandHi)} | {cal.CalibrationDeadRuns}/{cal.CalibrationRuns} | {note.Trim()} |");
            }
            sb.AppendLine();
            sb.AppendLine("## Difficulty curve");
            sb.AppendLine();
            sb.AppendLine("| room | levels | mean limit | mean P | mean limit/P | mean N15 | mean N30 | min N15 | Greedy wins | GreedyBig wins |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
            for (int r = 1; r <= 4; r++)
            {
                var ls = set.Levels.Where(x => x.Room == r).ToList();
                if (ls.Count == 0) continue;
                sb.AppendLine($"| {r} {RoomNames[r - 1]} | {ls.Min(x => x.Id)}-{ls.Max(x => x.Id)} | {ls.Average(x => x.MoveLimit).ToString("0.0", inv)} | " +
                              $"{ls.Average(x => x.Calibration.PlannerMoves).ToString("0.0", inv)} | {ls.Average(x => x.MoveLimit / (double)x.Calibration.PlannerMoves).ToString("0.00", inv)} | " +
                              $"{Pct(ls.Average(x => x.Calibration.Noisy15))} | {Pct(ls.Average(x => x.Calibration.Noisy30))} | {Pct(ls.Min(x => x.Calibration.Noisy15))} | " +
                              $"{ls.Count(x => x.Calibration.GreedyWon)}/{ls.Count} | {ls.Count(x => x.Calibration.GreedyBigWon)}/{ls.Count} |");
            }
            sb.AppendLine();
            sb.AppendLine("Noisy(0.15) win rate by level (each char one level; `#` >= 95%, `+` 85-94%, `=` 75-84%, `-` 65-74%, `.` < 65%):");
            sb.AppendLine();
            sb.AppendLine("```");
            for (int r = 1; r <= 4; r++)
            {
                var ls = set.Levels.Where(x => x.Room == r).ToList();
                var line = new StringBuilder();
                foreach (var L in ls)
                {
                    double v = L.Calibration.Noisy15;
                    line.Append(v >= 0.95 ? '#' : v >= 0.85 ? '+' : v >= 0.75 ? '=' : v >= 0.65 ? '-' : '.');
                }
                sb.AppendLine($"room {r} {line}   N30: " + string.Join(" ", ls.Select(x => ((int)Math.Round(x.Calibration.Noisy30 * 100)).ToString())));
            }
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("## How the numbers were made, and caveats");
            sb.AppendLine();
            sb.AppendLine("- Each slot (size, mask, weights, crates, tiles, goals, target band, slack) is in `LevelGen.Campaign()`. Candidates differ in seed " +
                          "(starting board, crate / tile positions, refill streams). Rejected: start board without a move; a goal done at the start; any single " +
                          "goal completable in under 3 moves (exact search over every 1- and 2-move sequence with the real refills; guided levels 1-5 exempt); " +
                          "planner cannot win in 70 moves; a dead board on a planner / Greedy / GreedyBig run or on a recorded noisy run, or on more than 3% of " +
                          "calibration runs; near-duplicates of an accepted level.");
            sb.AppendLine("- The limit is the value in [max(P+2, 1.1P), 2P] (2.5P for intros / breathers) whose calibration N15 (96 runs) is inside the band, " +
                          "preferring limit ~ P x slack (slack 1.7 -> 1.2 along the campaign, +0.2 for intros and breathers). The reported N15 / N30 come from " +
                          "40 fresh runs at that limit, so they scatter around the band (one standard deviation is about 7 points at 80%).");
            sb.AppendLine("- Stars: 3 stars = matching the planner's move count (moves left >= limit - P); 2 stars = beating the median noisy(0.15) winner.");
            sb.AppendLine("- All bots treat refills as unknown. Level refills are fixed per column, so a human who retries a level can learn them; " +
                          "retries are easier than these numbers say. First attempts may be harder where the planner's two-move look-ahead finds staging " +
                          "(a streak-3 bar, a tile holding a 25 that has to drop first) that a newcomer will not see.");
            sb.AppendLine();
            int oob = acc.Count(a => a.OutOfBand);
            sb.AppendLine("## Generator statistics");
            sb.AppendLine();
            sb.AppendLine($"Out-of-band levels (fallback to the closest candidate): {oob}. Candidates tried per level and rejection reasons:");
            sb.AppendLine();
            foreach (var a in acc.Where(x => x.Cand != null).OrderBy(x => x.Def.Id))
                sb.AppendLine($"- L{a.Def.Id}: {a.Tried} tried, chose #{a.Cand.Index} (calibration N15 {Pct(a.Cand.Rate15)} at L={a.Cand.L}); " + string.Join(", ", a.Rejects.Select(kv => kv.Key + " x" + kv.Value)));
            return sb.ToString();
        }

        static string Pct(double v) => ((int)Math.Round(v * 100)).ToString(CultureInfo.InvariantCulture) + "%";

        // ------------------------------------------------------------------ verify
        public static int Verify(string file, bool rerunPlanner)
        {
            var set = LevelSet.FromJson(File.ReadAllText(file));
            int bad = 0;
            var lines = new string[set.Levels.Count];
            Parallel.For(0, set.Levels.Count, i =>
            {
                var L = set.Levels[i];
                string problem = null;
                try
                {
                    // 1. JSON round trip is stable
                    var again = LevelDefinition.FromJson(L.ToJson());
                    if (again.ToJson() != L.ToJson()) problem = "JSON round trip differs";
                    // 2. replay the stored planner line: legal, no dead board, wins within the limit
                    var g = LevelGame.Start(L);
                    if (g.State.InitialShuffles > 0) problem = "start board needed a revive";
                    var sol = L.Calibration?.Solution;
                    if (sol == null || sol.Length == 0) problem = problem ?? "no stored solution";
                    else
                    {
                        foreach (var path in sol)
                        {
                            if (g.Status != LevelStatus.Playing) { problem = problem ?? "solution continues after the end"; break; }
                            if (!g.TryPlayPath(path, null, out MoveResult res, out string why)) { problem = problem ?? "illegal stored move: " + why; break; }
                            if (res.DeadBoard) problem = problem ?? "dead board on the stored line";
                        }
                        if (g.Status != LevelStatus.Won) problem = problem ?? "stored line does not win (" + g.Status + ")";
                    }
                    // 3. re-run the planner itself (stored bot seed, known limit)
                    int pm = -1;
                    if (rerunPlanner)
                    {
                        var run = LevelRunner.Play(L, LevelBotKind.Planner, (ulong)L.Calibration.PlannerSeed, L.MoveLimit, L.MoveLimit, false);
                        if (!run.Won) problem = problem ?? "planner re-run does not win within " + L.MoveLimit;
                        pm = run.Moves;
                    }
                    if (L.Star3 <= L.Star2 || L.Star3 > L.MoveLimit) problem = problem ?? "bad star thresholds";
                    lines[i] = $"L{L.Id:00} limit {L.MoveLimit,2} stored line {sol?.Length ?? 0,2} planner re-run {pm,2}  " + (problem == null ? "OK" : "FAIL: " + problem);
                }
                catch (Exception e) { problem = e.Message; lines[i] = $"L{L.Id:00} FAIL: exception {e.Message}"; }
                if (problem != null) System.Threading.Interlocked.Increment(ref bad);
            });
            foreach (var l in lines) Console.WriteLine(l);
            Console.WriteLine($"verify: {set.Levels.Count - bad}/{set.Levels.Count} levels OK");
            return bad == 0 ? 0 : 1;
        }

        /// <summary>Dead-board rate per move by bot, for each slot in --only, under a few refill weight sets (diagnostic).</summary>
        static int Probe(GenOptions o)
        {
            var slots = Campaign().Where(s => s.Id >= o.From && s.Id <= o.To).ToList();
            var weightSets = new[] { new[] { 35, 30, 25, 10 }, new[] { 25, 40, 30, 5 }, new[] { 20, 45, 30, 5 }, new[] { 30, 40, 25, 5 }, new[] { 15, 45, 35, 5 } };
            foreach (var slot in slots)
            {
                foreach (var w in weightSets)
                {
                    var kinds = new[] { LevelBotKind.Planner, LevelBotKind.Greedy, LevelBotKind.GreedyBig, LevelBotKind.Noisy30 };
                    var dead = new int[kinds.Length];
                    var moves = new int[kinds.Length];
                    var wins = new int[kinds.Length];
                    var lk = new object();
                    var orig = slot.Weights;
                    slot.Weights = w;
                    Parallel.For(0, 32, idx =>
                    {
                        var def = Build(slot, idx);
                        for (int k = 0; k < kinds.Length; k++)
                        {
                            var g = new LevelGame(def, 40);
                            var bot = LevelRunner.MakeBot(kinds[k], g);
                            ulong br = Rng.Seed((ulong)idx * 31 + (ulong)k);
                            int d = 0;
                            while (g.Status == LevelStatus.Playing)
                            {
                                g.Enumerator.Enumerate(g.State);
                                var r = g.Play(g.Enumerator.Moves[bot.Choose(g.State, g.Enumerator, 40 - g.MovesUsed, ref br)]);
                                if (r.DeadBoard) d++;
                            }
                            lock (lk) { dead[k] += d; moves[k] += g.MovesUsed; if (g.Status == LevelStatus.Won) wins[k]++; }
                        }
                    });
                    slot.Weights = orig;
                    Console.WriteLine($"L{slot.Id:00} {slot.W}x{slot.H} {slot.MaskName,-12} w {string.Join("/", w),-12} dead/100 moves: " +
                                      string.Join("  ", kinds.Select((k, i) => $"{k} {100.0 * dead[i] / Math.Max(1, moves[i]):0.0} (win {wins[i]}/32, {moves[i] / 32.0:0.0} mv)")));
                }
            }
            return 0;
        }

        // ------------------------------------------------------------------ command
        public static int Command(string[] args)
        {
            string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "help";
            var o = new GenOptions();
            string file = Path.Combine("Levels", "campaign.json");
            bool planner = true;
            for (int i = 2; i < args.Length; i++)
            {
                string a = args[i];
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("missing value for " + a);
                switch (a)
                {
                    case "--out": o.Out = Next(); break;
                    case "--file": file = Next(); break;
                    case "--runs": o.Runs = int.Parse(Next()); break;
                    case "--cal-runs": o.CalRuns = int.Parse(Next()); break;
                    case "--batch": o.Batch = int.Parse(Next()); break;
                    case "--batches": o.Batches = int.Parse(Next()); break;
                    case "--cap": o.Cap = int.Parse(Next()); break;
                    case "--quiet": o.Quiet = true; break;
                    case "--no-planner": planner = false; break;
                    case "--tune": break;
                    case "--only":
                        var p = Next().Split('-');
                        o.From = int.Parse(p[0]);
                        o.To = p.Length > 1 ? int.Parse(p[1]) : o.From;
                        break;
                    default: throw new ArgumentException("unknown option " + a);
                }
            }
            switch (sub)
            {
                case "probe": return Probe(o);
                case "noisycheck":
                {
                    var set = LevelSet.FromJson(File.ReadAllText(file));
                    foreach (var L in set.Levels.Where(x => x.Id >= o.From && x.Id <= o.To))
                    {
                        int n = 200;
                        var a = new LevelRun[n]; var b = new LevelRun[n]; var c2 = new LevelRun[n];
                        Parallel.For(0, n, k =>
                        {
                            a[k] = LevelRunner.Play(L, LevelBotKind.Noisy15, (ulong)k + 77, 70, 70, false);
                            b[k] = LevelRunner.Play(L, LevelBotKind.Noisy15, (ulong)k + 77, L.MoveLimit, L.MoveLimit, false);
                            c2[k] = LevelRunner.Play(L, LevelBotKind.Noisy15, (ulong)k + 5077, L.MoveLimit, L.MoveLimit, false);
                        });
                        Console.WriteLine($"L{L.Id} limit {L.MoveLimit}: horizon-free win<=L {a.Count(r => r.Won && r.Moves <= L.MoveLimit) / (double)n:0.00}  " +
                                          $"limit-aware {b.Count(r => r.Won) / (double)n:0.00} / other seeds {c2.Count(r => r.Won) / (double)n:0.00}  stored {L.Calibration.Noisy15:0.00}");
                    }
                    return 0;
                }
                case "botmoves":
                {
                    // moves-to-win with no limit pressure (cap 70) for the weaker bots: input for setting human-friendly limits
                    var set = LevelSet.FromJson(File.ReadAllText(file));
                    foreach (var L in set.Levels.Where(x => x.Id >= o.From && x.Id <= o.To))
                    {
                        int n = 100;
                        var kinds = new[] { LevelBotKind.Greedy, LevelBotKind.GreedyBig, LevelBotKind.Noisy30 };
                        var parts = new List<string>();
                        foreach (var kind in kinds)
                        {
                            var runs = new LevelRun[n];
                            Parallel.For(0, n, k => runs[k] = LevelRunner.Play(L, kind, (ulong)k + 9001, 70, 70, false));
                            var m = runs.Select(r => r.Won ? r.Moves : 99).OrderBy(x => x).ToArray();
                            parts.Add($"{kind} p50 {m[n / 2],2} p80 {m[n * 8 / 10],2} p95 {m[n * 95 / 100],2}");
                        }
                        Console.WriteLine($"L{L.Id:00} limit {L.MoveLimit,2} P {L.Calibration.PlannerMoves,2} | " + string.Join(" | ", parts));
                    }
                    return 0;
                }
                case "gen": return Generate(o);
                case "verify": return Verify(file, planner);
                case "economy": return EconomySim.Run(file, Path.Combine(Path.GetDirectoryName(file) ?? "Levels", "rooms.json"), o.Out ?? "Levels", o.Runs > 0 ? o.Runs : 60, args.Contains("--tune"));
                default:
                    Console.WriteLine("usage: dotnet build/Sim.dll levels gen [--out Levels] [--only A-B] [--runs 20] [--batch 16] [--batches 4] [--cap 70]\n" +
                                      "       dotnet build/Sim.dll levels verify [--file Levels/campaign.json] [--no-planner]");
                    return sub == "help" ? 0 : 2;
            }
        }
    }
}
