using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CoinChain.Core;

namespace CoinChain.Sim
{
    public sealed class GameRecord
    {
        public long Banked;
        public int Moves;
        public int DeadBoards;
        public int CompositionDeads;
        public int InitialCompositionDeads;
        public long SampledMovesSum;
        public int Shuffles;
        public int Redraws;
        public long ValidMovesSum;
        public int Enumerations;
        public int CapHits;
        public int Dollars;
        public long VaultBonus;
        public int VaultHits;
        public int[] StreakAtBank = new int[8];
        public long DollarCellsSum;
        public double Ms;
        /// <summary>Fuel format: cents banked and streak (0 = no dollar) for every move of the 300-move run.</summary>
        public List<int> BankPerMove;
        public List<int> StreakPerMove;
    }

    public sealed class ExpConfig
    {
        public string Group;
        public string Name;
        public GameConfig Cfg;
        public bool Fuel;
        public int FuelReturn;
        public int[] FuelReturns;
        /// <summary>Bots to run (null = all). Ablation configs run only the planner.</summary>
        public string[] BotsOverride;
        /// <summary>Name of the main config whose Greedy/Random results (same seeds) this config is compared with.</summary>
        public string CompareTo;
        public int Games;
        public long MoveBudget;
        public PlannerParams Planner;
    }

    public sealed class BotResult
    {
        public string Bot;
        public GameRecord[] Games;
        public double[] Metric; // cents/move (fixed) or total banked (fuel)
        public double WallSeconds;
    }

    public sealed class ConfigResult
    {
        public ExpConfig Exp;
        public List<BotResult> Bots = new List<BotResult>();
        public double FreshDollarRate;
        public double FreshMovesMean;
        public double FreshCapRate;
        public double FreshDollarUnknownRate;
        public double WallSeconds;
    }

    public static class Experiments
    {
        public const int FixedMoves = 40;
        public const int FuelStart = 20;
        public const int FuelCap = 300;
        static readonly string[] BotOrder = { "Planner", "Greedy", "GreedyBig", "Random" };

        /// <summary>Seed offset: 0 for the reported runs; the tune command uses a disjoint seed range.</summary>
        public static ulong SeedOffset = 0;
        public static bool Quiet;
        static ulong SeedFor(int game) { return 0xC0FFEEUL + (SeedOffset + (ulong)game) * 1000003UL; }

        /// <summary>Small grid search of the planner's leaf-heuristic weights on held-out seeds (depth 2 to keep it cheap).</summary>
        public static int Tune(Options o)
        {
            SeedOffset = 1_000_000;
            Quiet = true;
            foreach (var v in new[] { Variant.Compound, Variant.Classic })
            {
                var rows = new List<(double m, double h, string p)>();
                foreach (double a in new[] { 0.25, 0.5, 0.75 })
                foreach (double q in new[] { 0.0, 3.0, 8.0 })
                foreach (double hot in v == Variant.Compound ? new[] { 0.0, 1.0, 2.0 } : new[] { 0.0 })
                {
                    var pp = new PlannerParams { Depth = 2, Beam1 = 8, Alpha = a, WQuarter = q, WHot = hot };
                    var e = new ExpConfig { Group = "tune", Name = v.ToString(), Cfg = new GameConfig { Variant = v }, Games = o.Games, MoveBudget = MoveEnumerator.Unlimited, Planner = pp };
                    var cr = RunConfig(e, new[] { "Planner" });
                    var (m, h) = MeanCI(cr.Bots[0].Metric);
                    rows.Add((m, h, pp.ToString()));
                    Console.WriteLine($"{v} {pp}: {F(m, 2)} ± {F(h, 2)}");
                }
                Console.WriteLine("best for " + v + ":");
                foreach (var r in rows.OrderByDescending(r => r.m).Take(5)) Console.WriteLine($"  {F(r.m, 2)} ± {F(r.h, 2)}  {r.p}");
            }
            SeedOffset = 0;
            return 0;
        }

        public static int RunAll(Options o)
        {
            var total = Stopwatch.StartNew();
            var exps = BuildGrid(o);
            if (o.Only != null) exps = exps.Where(e => (e.Group + "/" + e.Name).IndexOf(o.Only, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            string[] bots = o.Bots != null ? o.Bots.Split(',') : BotOrder;
            Console.WriteLine($"{exps.Count} configurations, bots: {string.Join(",", bots)}, threads: {Environment.ProcessorCount}");
            var results = new List<ConfigResult>();
            foreach (var e in exps)
            {
                var cr = RunConfig(e, e.BotsOverride ?? bots);
                if (!e.Fuel)
                {
                    results.Add(cr);
                    PrintSummary(cr);
                    continue;
                }
                foreach (int r in e.FuelReturns)
                {
                    var d = DeriveFuel(cr, r);
                    results.Add(d);
                    PrintSummary(d);
                }
            }
            total.Stop();
            Directory.CreateDirectory(o.OutDir);
            Resolve = name => results.FirstOrDefault(r => r.Exp.Name == name);
            WriteCsv(Path.Combine(o.OutDir, "results.csv"), results);
            string md = Markdown(results, o, total.Elapsed.TotalSeconds);
            File.WriteAllText(Path.Combine(o.OutDir, "tables.md"), md);
            Console.WriteLine();
            Console.WriteLine(md);
            Console.WriteLine($"total wall time {total.Elapsed.TotalSeconds:F0} s; wrote {o.OutDir}/results.csv and {o.OutDir}/tables.md");
            return 0;
        }

        public static List<ExpConfig> BuildGrid(Options o)
        {
            var list = new List<ExpConfig>();
            PlannerParams Planner4() => new PlannerParams { Depth = o.Depth, Beam1 = o.Beam1, Beam2 = o.Beam2, Alpha = o.Alpha, WQuarter = o.WQuarter, WHot = o.WHot };
            // 8-neighbour: full enumeration is ~2M DFS nodes / ~75k moves per board, so both the real move list and the
            // planner's look-ahead are capped (identically for all bots).
            PlannerParams Planner8() => new PlannerParams { Depth = Math.Min(o.Depth, 2), Beam1 = Math.Min(o.Beam1, 6), Beam2 = 1, LookaheadBudget = o.Budget8Lookahead, Alpha = o.Alpha, WQuarter = o.WQuarter, WHot = o.WHot };
            GameConfig Base() => new GameConfig();
            ExpConfig Fixed(string group, string name, GameConfig c) => new ExpConfig
            {
                Group = group, Name = name, Cfg = c, Games = c.Diagonal ? o.Games8 : o.Games,
                MoveBudget = c.Diagonal ? o.Budget8 : o.Budget4, Planner = c.Diagonal ? Planner8() : Planner4()
            };

            foreach (bool diag in new[] { false, true })
            foreach (var v in new[] { Variant.Classic, Variant.Vault, Variant.Compound })
            {
                var c = Base();
                c.Variant = v;
                c.Diagonal = diag;
                string vn = v == Variant.Classic ? "A" : v == Variant.Vault ? "B" : "C";
                list.Add(Fixed("1-variant x adjacency", vn + " " + (diag ? "8n" : "4n") + (vn == "C" && !diag ? " (baseline)" : ""), c));
            }
            { var c = Base(); c.PlaceOnFirst = true; list.Add(Fixed("2-one factor", "C place=first", c)); }
            { var c = Base(); c.Width = 7; c.Height = 8; list.Add(Fixed("2-one factor", "C board 7x8", c)); }
            { var c = Base(); c.Weights = WeightSet.SmallHeavy; list.Add(Fixed("2-one factor", "C weights small-heavy", c)); }
            { var c = Base(); c.Weights = WeightSet.Rich; list.Add(Fixed("2-one factor", "C weights rich", c)); }
            { var c = Base(); c.HalfDollar = true; list.Add(Fixed("2-one factor", "C half-dollar on", c)); }
            // Planner ablation on the baseline rules (A and C): depth 1 / depth 3, and the untuned leaf weights.
            foreach (var v in new[] { Variant.Classic, Variant.Compound })
            {
                string vn = v == Variant.Classic ? "A" : "C";
                string main = vn + " 4n" + (vn == "C" ? " (baseline)" : "");
                var variants = new List<(string n, PlannerParams p)>
                {
                    ("depth 1", new PlannerParams { Depth = 1, Beam1 = o.Beam1, Alpha = o.Alpha, WQuarter = o.WQuarter, WHot = o.WHot }),
                    ("depth 3 beam 8x3", new PlannerParams { Depth = 3, Beam1 = 8, Beam2 = 3, Alpha = o.Alpha, WQuarter = o.WQuarter, WHot = o.WHot }),
                    ("depth 2, untuned weights (alpha 0.5, wHot 1)", new PlannerParams { Depth = 2, Beam1 = o.Beam1, Alpha = 0.5, WQuarter = 3, WHot = 1 }),
                    ("depth 2, no heuristic (alpha 0, wQ 0, wHot 0)", new PlannerParams { Depth = 2, Beam1 = o.Beam1, Alpha = 0, WQuarter = 0, WHot = 0 }),
                };
                foreach (var (n, pp) in variants)
                {
                    var c = Base();
                    c.Variant = v;
                    var e = Fixed("4-planner ablation", vn + " 4n planner " + n, c);
                    e.Planner = pp;
                    e.BotsOverride = new[] { "Planner" };
                    e.CompareTo = main;
                    list.Add(e);
                }
            }
            foreach (var v in new[] { Variant.Classic, Variant.Compound })
            {
                var c = Base();
                c.Variant = v;
                var e = Fixed("3-fuel", (v == Variant.Classic ? "A" : "C") + " fuel", c);
                e.Fuel = true;
                e.FuelReturns = new[] { 1, 2, 3 }; // R=1 is an extra, free to derive from the same runs
                e.Games = o.FuelGames;
                e.Planner = new PlannerParams { Depth = o.FuelDepth, Beam1 = o.FuelBeam1, Beam2 = o.Beam2, Alpha = o.Alpha, WQuarter = o.WQuarter, WHot = o.WHot };
                list.Add(e);
            }
            return list;
        }

        sealed class Worker
        {
            public MoveEnumerator En;
            public Dictionary<string, Bot> Bots = new Dictionary<string, Bot>();
        }

        static Bot MakeBot(string name, ExpConfig e, Topology topo)
        {
            switch (name)
            {
                case "Random": return new RandomBot();
                case "Greedy": return new GreedyBot();
                case "GreedyBig": return new GreedyBigBot();
                case "GreedyHot": return new GreedyHotBot();
                case "Planner": return new PlannerBot(e.Cfg, topo, e.Planner);
                default: throw new ArgumentException("unknown bot " + name);
            }
        }

        public static ConfigResult RunConfig(ExpConfig e, string[] bots)
        {
            var sw = Stopwatch.StartNew();
            var cfg = e.Cfg;
            var topo = new Topology(cfg.Width, cfg.Height, cfg.Diagonal);
            var cr = new ConfigResult { Exp = e };

            // Fresh-board statistics on the same seeds the bots play.
            int dollarYes = 0, dollarUnknown = 0, caps = 0;
            long movesSum = 0;
            object lk = new object();
            Parallel.For(0, e.Games, () => new MoveEnumerator(cfg, topo), (g, _, en) =>
            {
                var s = Rules.NewGame(cfg, SeedFor(g), en);
                bool d = en.AnyDollar(s, 50_000_000);
                bool dCap = en.CapHit;
                int n = en.Enumerate(s, e.MoveBudget);
                bool cap = en.CapHit;
                lock (lk)
                {
                    if (d) dollarYes++;
                    else if (dCap) dollarUnknown++;
                    if (cap) caps++;
                    movesSum += n;
                }
                return en;
            }, _ => { });
            cr.FreshDollarRate = dollarYes / (double)e.Games;
            cr.FreshDollarUnknownRate = dollarUnknown / (double)e.Games;
            cr.FreshMovesMean = movesSum / (double)e.Games;
            cr.FreshCapRate = caps / (double)e.Games;

            // All (bot, game) jobs in one parallel loop; slow planner jobs first for load balance.
            var jobs = new List<(int bot, int game)>();
            for (int b = 0; b < bots.Length; b++)
                for (int g = 0; g < e.Games; g++) jobs.Add((b, g));
            var records = new GameRecord[bots.Length][];
            for (int b = 0; b < bots.Length; b++) records[b] = new GameRecord[e.Games];
            var botMs = new double[bots.Length];
            int done = 0;
            Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
                () => new Worker(),
                (j, _, w) =>
                {
                    var (b, g) = jobs[j];
                    if (w.En == null) w.En = new MoveEnumerator(cfg, topo);
                    if (!w.Bots.TryGetValue(bots[b], out var bot)) { bot = MakeBot(bots[b], e, topo); w.Bots[bots[b]] = bot; }
                    records[b][g] = PlayGame(e, bot, w.En, g, b);
                    int d = Interlocked.Increment(ref done);
                    if (!Quiet && d % Math.Max(1, jobs.Count / 10) == 0) Console.Write(".");
                    return w;
                }, _ => { });
            if (!Quiet) Console.WriteLine();
            for (int b = 0; b < bots.Length; b++)
            {
                var br = new BotResult { Bot = bots[b], Games = records[b] };
                br.Metric = records[b].Select(r => r.Banked / (double)r.Moves).ToArray();
                br.WallSeconds = records[b].Sum(r => r.Ms) / 1000.0;
                cr.Bots.Add(br);
            }
            cr.WallSeconds = sw.Elapsed.TotalSeconds;
            return cr;
        }

        /// <summary>
        /// Fuel results for return rate R from the full 300-move run. Bots are fuel-blind (their horizon is the 300-move cap),
        /// so the R-game is exactly the prefix of that run up to the move where the fuel counter first reaches 0.
        /// </summary>
        static ConfigResult DeriveFuel(ConfigResult full, int R)
        {
            var e0 = full.Exp;
            var e = new ExpConfig { Group = e0.Group, Name = e0.Name + " R=" + R, Cfg = e0.Cfg, Fuel = true, FuelReturn = R, Games = e0.Games, MoveBudget = e0.MoveBudget, Planner = e0.Planner };
            var cr = new ConfigResult { Exp = e, FreshDollarRate = full.FreshDollarRate, FreshMovesMean = full.FreshMovesMean, FreshCapRate = full.FreshCapRate, FreshDollarUnknownRate = full.FreshDollarUnknownRate, WallSeconds = full.WallSeconds };
            foreach (var b in full.Bots)
            {
                var recs = new GameRecord[b.Games.Length];
                for (int g = 0; g < recs.Length; g++)
                {
                    var src = b.Games[g];
                    var r = new GameRecord { DeadBoards = src.DeadBoards, Shuffles = src.Shuffles, Redraws = src.Redraws, ValidMovesSum = src.ValidMovesSum, Enumerations = src.Enumerations, CapHits = src.CapHits, Ms = src.Ms };
                    int fuel = FuelStart;
                    for (int t = 0; t < src.BankPerMove.Count && fuel > 0; t++)
                    {
                        int bank = src.BankPerMove[t];
                        r.Moves++;
                        r.Banked += bank;
                        if (src.StreakPerMove[t] > 0) { r.Dollars++; r.StreakAtBank[Math.Min(src.StreakPerMove[t], 7)]++; }
                        fuel = fuel - 1 + R * (bank / 100);
                    }
                    recs[g] = r;
                }
                cr.Bots.Add(new BotResult { Bot = b.Bot, Games = recs, Metric = recs.Select(x => (double)x.Banked).ToArray(), WallSeconds = b.WallSeconds });
            }
            return cr;
        }

        static GameRecord PlayGame(ExpConfig e, Bot bot, MoveEnumerator en, int game, int botIndex)
        {
            var sw = Stopwatch.StartNew();
            var rec = new GameRecord();
            var s = Rules.NewGame(e.Cfg, SeedFor(game), en);
            ulong botRng = Rng.Seed(SeedFor(game) ^ 0xB07B07UL ^ ((ulong)(botIndex + 1) << 48));
            int cap = e.Fuel ? FuelCap : FixedMoves;
            if (e.Fuel) { rec.BankPerMove = new List<int>(cap); rec.StreakPerMove = new List<int>(cap); }
            while (s.MovesPlayed < cap)
            {
                int n = en.Enumerate(s, e.MoveBudget);
                if (n == 0) throw new InvalidOperationException("no moves enumerated (budget too small?)");
                rec.Enumerations++;
                rec.ValidMovesSum += n;
                rec.SampledMovesSum += en.SampledCount;
                if (en.CapHit) rec.CapHits++;
                int horizon = cap - s.MovesPlayed;
                ulong rngBefore = s.RngState;
                int pick = bot.Choose(s, en, horizon, ref botRng);
                if (s.RngState != rngBefore) throw new InvalidOperationException(bot.Name + " touched the game RNG");
                var m = en.Moves[pick];
                var r = Rules.Apply(s, m, en);
                if (r.Sum == GameConfig.Dollar)
                {
                    rec.Dollars++;
                    rec.StreakAtBank[Math.Min(r.Streak, 7)]++;
                    rec.DollarCellsSum += r.CellsRemoved;
                }
                if (r.VaultBonus > 0) { rec.VaultBonus += r.VaultBonus; rec.VaultHits++; }
                if (e.Fuel) { rec.BankPerMove.Add(r.Banked); rec.StreakPerMove.Add(r.Sum == GameConfig.Dollar ? r.Streak : 0); }
            }
            rec.Banked = s.Banked;
            rec.Moves = s.MovesPlayed;
            rec.DeadBoards = s.DeadBoards;
            rec.CompositionDeads = s.CompositionDeads;
            rec.InitialCompositionDeads = s.InitialCompositionDeads;
            rec.Shuffles = s.Shuffles;
            rec.Redraws = s.Redraws;
            rec.Ms = sw.Elapsed.TotalMilliseconds;
            return rec;
        }

        // ---------------------------------------------------------------- statistics + output

        public static (double mean, double half) MeanCI(IList<double> x)
        {
            int n = x.Count;
            if (n == 0) return (double.NaN, double.NaN);
            double m = x.Average();
            if (n == 1) return (m, double.NaN);
            double v = x.Sum(a => (a - m) * (a - m)) / (n - 1);
            return (m, 1.96 * Math.Sqrt(v / n));
        }

        /// <summary>Paired gap (a - b)/mean(b) in percent with a 95% CI from per-seed differences.</summary>
        public static (double pct, double half) PairedGap(BotResult a, BotResult b)
        {
            if (a == null || b == null) return (double.NaN, double.NaN);
            int n = Math.Min(a.Metric.Length, b.Metric.Length);
            var diff = new double[n];
            for (int i = 0; i < n; i++) diff[i] = a.Metric[i] - b.Metric[i];
            var (md, hd) = MeanCI(diff);
            double mb = b.Metric.Take(n).Average();
            return (100 * md / mb, 100 * hd / mb);
        }

        static string F(double x, int d = 1) { return double.IsNaN(x) ? "-" : x.ToString("F" + d, CultureInfo.InvariantCulture); }

        static void PrintSummary(ConfigResult cr)
        {
            var e = cr.Exp;
            Console.Write($"[{cr.WallSeconds,5:F0}s] {e.Group} / {e.Name}: ");
            foreach (var b in cr.Bots)
            {
                var (m, h) = MeanCI(b.Metric);
                Console.Write($"{b.Bot} {F(m)}±{F(h)}  ");
            }
            Console.WriteLine($"| fresh$ {F(100 * cr.FreshDollarRate)}% moves {F(cr.FreshMovesMean, 0)}");
        }

        static Func<string, ConfigResult> Resolve = _ => null;

        /// <summary>Bot result for this config; ablation configs borrow Greedy/Random from their main config (same seeds).</summary>
        static BotResult Get(ConfigResult cr, string bot)
        {
            var b = cr.Bots.FirstOrDefault(x => x.Bot == bot);
            if (b == null && cr.Exp.CompareTo != null && bot != "Planner") { var m = Resolve(cr.Exp.CompareTo); if (m != null) b = m.Bots.FirstOrDefault(x => x.Bot == bot); }
            return b;
        }

        static void WriteCsv(string path, List<ConfigResult> results)
        {
            var sb = new StringBuilder();
            sb.AppendLine("group,config,format,games,bot,metric,metric_mean,metric_ci95,cents_per_move_mean,banked_mean,moves_mean,moves_ci95,dollars_per_game,dead_boards_per_100_moves,shuffles_per_game,redraws_total,valid_moves_mean,enum_cap_hit_rate,vault_bonus_per_game,vault_hits_per_game,streak1,streak2,streak3,streak4,streak5,streak6plus,mean_streak_at_bank,fresh_dollar_rate,fresh_moves_mean,fresh_cap_rate,gap_vs_greedy_pct,gap_vs_greedy_ci95,gap_vs_random_pct,cpu_seconds,planner");
            foreach (var cr in results)
            {
                var e = cr.Exp;
                var greedy = Get(cr, "Greedy");
                var rnd = Get(cr, "Random");
                foreach (var b in cr.Bots)
                {
                    var g = b.Games;
                    var (mm, mh) = MeanCI(b.Metric);
                    var cpm = g.Select(r => r.Banked / (double)r.Moves).Average();
                    var (mvm, mvh) = MeanCI(g.Select(r => (double)r.Moves).ToList());
                    long totalMoves = g.Sum(r => (long)r.Moves);
                    var hist = new long[8];
                    foreach (var r in g) for (int k = 0; k < 8; k++) hist[k] += r.StreakAtBank[k];
                    long dollars = hist.Sum();
                    double meanStreak = dollars == 0 ? double.NaN : Enumerable.Range(0, 8).Sum(k => k * (double)hist[k]) / dollars;
                    string Pct(long x) => dollars == 0 ? "" : (100.0 * x / dollars).ToString("F2", CultureInfo.InvariantCulture);
                    var (gp, gh) = b.Bot == "Greedy" ? (double.NaN, double.NaN) : PairedGap(b, greedy);
                    var (rp, _) = b.Bot == "Random" ? (double.NaN, double.NaN) : PairedGap(b, rnd);
                    sb.AppendLine(string.Join(",", new[]
                    {
                        e.Group, e.Name, e.Fuel ? "fuel" : "fixed40", e.Games.ToString(), b.Bot, e.Fuel ? "total_banked" : "cents_per_move",
                        F(mm, 3), F(mh, 3), F(cpm, 3), F(g.Average(r => (double)r.Banked), 2), F(mvm, 2), F(mvh, 2),
                        F(g.Average(r => (double)r.Dollars), 3), F(100.0 * g.Sum(r => (long)r.DeadBoards) / totalMoves, 3),
                        F(g.Average(r => (double)r.Shuffles), 3), g.Sum(r => r.Redraws).ToString(),
                        F(g.Sum(r => r.ValidMovesSum) / (double)g.Sum(r => (long)r.Enumerations), 1),
                        F(g.Sum(r => (long)r.CapHits) / (double)g.Sum(r => (long)r.Enumerations), 4),
                        F(g.Average(r => (double)r.VaultBonus), 2), F(g.Average(r => (double)r.VaultHits), 2),
                        Pct(hist[1]), Pct(hist[2]), Pct(hist[3]), Pct(hist[4]), Pct(hist[5]), Pct(hist[6] + hist[7]), F(meanStreak, 3),
                        F(cr.FreshDollarRate, 4), F(cr.FreshMovesMean, 1), F(cr.FreshCapRate, 3),
                        F(gp, 2), F(gh, 2), F(rp, 2), F(b.WallSeconds, 1), "\"" + (b.Bot == "Planner" ? e.Planner.ToString() : "") + "\""
                    }));
                }
            }
            File.WriteAllText(path, sb.ToString());
        }

        static string Markdown(List<ConfigResult> results, Options o, double seconds)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"_Generated by `dotnet build/Sim.dll run` in {seconds:F0} s wall on {Environment.ProcessorCount} threads. " +
                          $"Fixed format = {FixedMoves} moves, metric = cents banked per move (mean ± 95% CI over games). " +
                          "Gaps are paired over identical seeds (mean per-seed difference / baseline mean, ± 95% CI)._");
            sb.AppendLine();

            foreach (var grp in results.GroupBy(r => r.Exp.Group))
            {
                bool fuel = grp.First().Exp.Fuel;
                sb.AppendLine("### " + grp.Key + (fuel ? $" (start {FuelStart} moves, +R moves per 100 cents banked, cap {FuelCap} moves)" : ""));
                sb.AppendLine();
                if (!fuel)
                {
                    sb.AppendLine("| config | games | Planner | Greedy | GreedyBig | Random | Planner vs Greedy | Greedy vs Random | GreedyBig vs Greedy |");
                    sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
                    foreach (var cr in grp)
                    {
                        string Cell(string bot) { var b = Get(cr, bot); if (b == null) return "-"; var (m, h) = MeanCI(b.Metric); return $"{F(m, 2)} ± {F(h, 2)}"; }
                        string Gap(string a, string b) { var (p, h) = PairedGap(Get(cr, a), Get(cr, b)); return double.IsNaN(p) ? "-" : $"{(p >= 0 ? "+" : "")}{F(p)}% ± {F(h)}"; }
                        sb.AppendLine($"| {cr.Exp.Name} | {cr.Exp.Games} | {Cell("Planner")} | {Cell("Greedy")} | {Cell("GreedyBig")} | {Cell("Random")} | {Gap("Planner", "Greedy")} | {Gap("Greedy", "Random")} | {Gap("GreedyBig", "Greedy")} |");
                    }
                }
                else
                {
                    sb.AppendLine("| config | games | bot | total banked | moves survived | cents/move | hit 300 cap |");
                    sb.AppendLine("|---|---|---|---|---|---|---|");
                    foreach (var cr in grp)
                        foreach (var b in cr.Bots)
                        {
                            var (m, h) = MeanCI(b.Metric);
                            var (mv, mvh) = MeanCI(b.Games.Select(r => (double)r.Moves).ToList());
                            double cpm = b.Games.Sum(r => r.Banked) / (double)b.Games.Sum(r => (long)r.Moves);
                            double capPct = 100.0 * b.Games.Count(r => r.Moves >= FuelCap) / b.Games.Length;
                            sb.AppendLine($"| {cr.Exp.Name} | {cr.Exp.Games} | {b.Bot} | {F(m, 0)} ± {F(h, 0)} | {F(mv, 1)} ± {F(mvh, 1)} | {F(cpm, 2)} | {F(capPct, 0)}% |");
                        }
                    sb.AppendLine();
                    sb.AppendLine("| config | Planner vs Greedy (banked) | Greedy vs Random (banked) |");
                    sb.AppendLine("|---|---|---|");
                    foreach (var cr in grp)
                    {
                        string Gap(string a, string b) { var (p, h) = PairedGap(Get(cr, a), Get(cr, b)); return double.IsNaN(p) ? "-" : $"{(p >= 0 ? "+" : "")}{F(p)}% ± {F(h)}"; }
                        sb.AppendLine($"| {cr.Exp.Name} | {Gap("Planner", "Greedy")} | {Gap("Greedy", "Random")} |");
                    }
                }
                sb.AppendLine();
            }

            sb.AppendLine("### Board statistics");
            sb.AppendLine();
            sb.AppendLine("Fresh board = the initial board of each seed. \"Valid moves\" = distinct outcomes (cell set + placement). " +
                          "Dead boards = moves after which no valid move existed (board reshuffled), per 100 moves.");
            sb.AppendLine();
            sb.AppendLine("| config | fresh board has a 100 | valid moves, fresh board | valid moves during play (P / G / GB / R) | enum cap hit (fresh / play) | dead boards per 100 moves (P / G / GB / R) | dollars per game (P / G / GB / R) |");
            sb.AppendLine("|---|---|---|---|---|---|---|");
            foreach (var cr in results.Where(r => !r.Exp.Fuel && r.Exp.BotsOverride == null))
            {
                string Per(Func<BotResult, string> f) => string.Join(" / ", BotOrder.Select(n => { var b = Get(cr, n); return b == null ? "-" : f(b); }));
                string vm = Per(b => F(b.Games.Sum(r => r.ValidMovesSum) / (double)b.Games.Sum(r => (long)r.Enumerations), 0));
                string dead = Per(b => F(100.0 * b.Games.Sum(r => (long)r.DeadBoards) / b.Games.Sum(r => (long)r.Moves), 2));
                string dol = Per(b => F(b.Games.Average(r => (double)r.Dollars), 1));
                double playCap = cr.Bots.Sum(b => b.Games.Sum(r => (long)r.CapHits)) / (double)cr.Bots.Sum(b => b.Games.Sum(r => (long)r.Enumerations));
                string fresh = F(100 * cr.FreshDollarRate) + "%" + (cr.FreshDollarUnknownRate > 0 ? $" (+{F(100 * cr.FreshDollarUnknownRate)}% undecided)" : "");
                sb.AppendLine($"| {cr.Exp.Name} | {fresh} | {F(cr.FreshMovesMean, 0)}{(cr.FreshCapRate > 0 ? " (capped, lower bound)" : "")} | {vm} | {F(100 * cr.FreshCapRate, 0)}% / {F(100 * playCap, 0)}% | {dead} | {dol} |");
            }
            sb.AppendLine();

            var compound = results.Where(r => r.Exp.Cfg.Variant == Variant.Compound).ToList();
            if (compound.Count > 0)
            {
                sb.AppendLine("### Variant C: streak value at banking (share of dollars banked; mean multiplier)");
                sb.AppendLine();
                sb.AppendLine("| config | bot | dollars/game | x1 | x2 | x3 | x4 | x5+ | mean multiplier |");
                sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
                foreach (var cr in compound)
                    foreach (var b in cr.Bots)
                    {
                        var hist = new long[8];
                        foreach (var r in b.Games) for (int k = 0; k < 8; k++) hist[k] += r.StreakAtBank[k];
                        long d = hist.Sum();
                        string P(long x) => d == 0 ? "-" : F(100.0 * x / d) + "%";
                        double ms = d == 0 ? double.NaN : Enumerable.Range(0, 8).Sum(k => k * (double)hist[k]) / d;
                        sb.AppendLine($"| {cr.Exp.Name} | {b.Bot} | {F(b.Games.Average(r => (double)r.Dollars), 2)} | {P(hist[1])} | {P(hist[2])} | {P(hist[3])} | {P(hist[4])} | {P(hist[5] + hist[6] + hist[7])} | {F(ms, 2)} |");
                    }
                sb.AppendLine();
            }

            var vault = results.Where(r => r.Exp.Cfg.Variant == Variant.Vault).ToList();
            if (vault.Count > 0)
            {
                sb.AppendLine("### Variant B: vault bonus");
                sb.AppendLine();
                sb.AppendLine("| config | bot | cents/move total | of which vault bonus | vault hits/game | dollars/game |");
                sb.AppendLine("|---|---|---|---|---|---|");
                foreach (var cr in vault)
                    foreach (var b in cr.Bots)
                    {
                        double moves = b.Games.Sum(r => (long)r.Moves);
                        sb.AppendLine($"| {cr.Exp.Name} | {b.Bot} | {F(b.Games.Sum(r => r.Banked) / moves, 2)} | {F(b.Games.Sum(r => r.VaultBonus) / moves, 2)} | {F(b.Games.Average(r => (double)r.VaultHits), 2)} | {F(b.Games.Average(r => (double)r.Dollars), 2)} |");
                    }
                sb.AppendLine();
            }

            sb.AppendLine("### Run settings");
            sb.AppendLine();
            foreach (var cr in results)
            {
                var e = cr.Exp;
                sb.AppendLine($"- {e.Group} / {e.Name}: `{e.Cfg}`, {e.Games} games/bot, move-list node budget {(e.MoveBudget >= MoveEnumerator.Unlimited ? "none" : e.MoveBudget.ToString("N0"))}, planner: {e.Planner}; wall {cr.WallSeconds:F0} s; CPU s per bot: " +
                              string.Join(", ", cr.Bots.Select(b => b.Bot + " " + F(b.WallSeconds, 0))));
            }
            return sb.ToString();
        }
    }
}
