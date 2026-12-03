using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CoinChain.Core;

namespace CoinChain.Sim
{
    /// <summary>
    /// `sweep`: the rule-tuning experiment. MaxChain {4,5,6,8,10,unlimited} x BarRule {AnySum, FourQuarters} for variant A and
    /// for variant C with each StreakPayout (stage 1, mid weights), then a chosen handful at small-heavy and penny-heavy
    /// (stage 2, `--configs`). 6x7, orthogonal, coin on last cell, fixed 40-move games, same seeds for every bot.
    /// Output: {out}/tuning_{tag}.csv and {out}/tuning_{tag}_tables.md.
    /// </summary>
    public static class Sweep
    {
        /// <summary>GreedyHot (index 4) = Greedy that, among equal immediate banks, prefers moves that use the hot coin (a
        /// streak-aware human). It is the same policy as Greedy in variant A.</summary>
        static readonly string[] Bots = { "Planner", "Greedy", "GreedyBig", "Random", "GreedyHot" };
        const int NB = 5;

        // Target thresholds (see README / tuning.md).
        const double TargetGap = 30, TargetFresh = 0.35, TargetDead = 5, PaceLo = 3, PaceHi = 6, StreakPlannerMin = 0.20, StreakGreedyMax = 0.10;

        public static string ChainName(int c) => c <= 0 ? "unl" : c.ToString();
        public static string BarName(BarRule b) => b == BarRule.FourQuarters ? "4Q" : "any";
        public static string PayName(StreakPayout p) => p == StreakPayout.Triangular ? "tri" : p == StreakPayout.Doubling ? "dbl" : "lin";
        public static string WName(WeightSet w) => w == WeightSet.SmallHeavy ? "small" : w == WeightSet.PennyHeavy ? "penny" : w == WeightSet.Rich ? "rich" : "mid";

        public static string Key(GameConfig c) =>
            (c.Variant == Variant.Classic ? "A" : "C-" + PayName(c.Payout)) + " chain " + ChainName(c.MaxChain) + " " + BarName(c.Bar) + " " + WName(c.Weights);

        /// <summary>Parse "C-tri:unl:4Q" / "A:6:any" style specs.</summary>
        static GameConfig ParseSpec(string spec, WeightSet w)
        {
            var p = spec.Split(':');
            var c = new GameConfig { Weights = w };
            if (p[0] == "A") c.Variant = Variant.Classic;
            else
            {
                c.Variant = Variant.Compound;
                c.Payout = p[0].EndsWith("tri") ? StreakPayout.Triangular : p[0].EndsWith("dbl") ? StreakPayout.Doubling : StreakPayout.Linear;
            }
            c.MaxChain = p[1] == "unl" ? GameConfig.UnlimitedChain : int.Parse(p[1]);
            c.Bar = p[2] == "4Q" ? BarRule.FourQuarters : BarRule.AnySum;
            return c;
        }

        /// <summary>
        /// Planner parameters for a config: depth/beam from the options; leaf weights from the tuned file (written by `tune2`,
        /// one line per config key: key|alpha|wq|whot|wquad|hotnext) when it has this config, else the original defaults.
        /// </summary>
        public static PlannerParams PlannerFor(GameConfig c, Options o)
        {
            var pp = new PlannerParams { Depth = o.Depth, Beam1 = o.Beam1, Beam2 = o.Beam2, Alpha = o.Alpha, WQuarter = o.WQuarter, WHot = o.WHot, WQuad = o.WQuad, HotNext = o.HotNext };
            if (o.TunedFile != null && File.Exists(o.TunedFile))
            {
                string key = Key(c);
                foreach (var line in File.ReadAllLines(o.TunedFile))
                {
                    var t = line.Split('|');
                    if (t.Length < 6 || t[0] != key) continue;
                    pp.Alpha = double.Parse(t[1], CultureInfo.InvariantCulture);
                    pp.WQuarter = double.Parse(t[2], CultureInfo.InvariantCulture);
                    pp.WHot = double.Parse(t[3], CultureInfo.InvariantCulture);
                    pp.WQuad = double.Parse(t[4], CultureInfo.InvariantCulture);
                    pp.HotNext = t[5].Trim() == "1";
                }
            }
            return pp;
        }

        public static List<GameConfig> Stage1()
        {
            var list = new List<GameConfig>();
            foreach (var bar in new[] { BarRule.AnySum, BarRule.FourQuarters })
            foreach (int chain in new[] { 4, 5, 6, 8, 10, 0 })
            {
                list.Add(new GameConfig { Variant = Variant.Classic, MaxChain = chain, Bar = bar });
                foreach (var pay in new[] { StreakPayout.Linear, StreakPayout.Triangular, StreakPayout.Doubling })
                    list.Add(new GameConfig { Variant = Variant.Compound, Payout = pay, MaxChain = chain, Bar = bar });
            }
            return list;
        }

        public static int Run(Options o)
        {
            var total = Stopwatch.StartNew();
            var cfgs = SelectConfigs(o);
            int games = o.Games == 400 ? 200 : o.Games; // sweep default: 200 games per bot
            string tag = o.Tag ?? "stage1";
            Console.WriteLine($"sweep '{tag}': {cfgs.Count} configurations x {Bots.Length} bots x {games} games x {Experiments.FixedMoves} moves, threads {Environment.ProcessorCount}");
            var results = new List<ConfigResult>();
            foreach (var c in cfgs)
            {
                var e = new ExpConfig { Group = tag, Name = Key(c), Cfg = c, Games = games, MoveBudget = o.Budget4, Planner = PlannerFor(c, o) };
                var cr = Experiments.RunConfig(e, Bots);
                results.Add(cr);
                Console.WriteLine(Line(cr));
            }
            Directory.CreateDirectory(o.OutDir);
            File.WriteAllText(Path.Combine(o.OutDir, "tuning_" + tag + ".csv"), Csv(results, true));
            File.WriteAllText(Path.Combine(o.OutDir, "tuning_" + tag + "_tables.md"), Tables(results));
            Console.WriteLine($"total wall {total.Elapsed.TotalSeconds:F0} s; wrote {o.OutDir}/tuning_{tag}.csv and tuning_{tag}_tables.md");
            return 0;
        }

        static List<GameConfig> SelectConfigs(Options o)
        {
            List<GameConfig> cfgs;
            if (o.Configs != null)
            {
                var ws = (o.WeightsList ?? "mid").Split(',').Select(x => x == "small" ? WeightSet.SmallHeavy : x == "penny" ? WeightSet.PennyHeavy : x == "rich" ? WeightSet.Rich : WeightSet.Mid).ToArray();
                cfgs = new List<GameConfig>();
                foreach (var w in ws)
                    foreach (var spec in o.Configs.Split(','))
                        cfgs.Add(ParseSpec(spec.Trim(), w));
            }
            else cfgs = Stage1();
            if (o.Only != null) cfgs = cfgs.Where(c => Key(c).IndexOf(o.Only, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            return cfgs;
        }

        /// <summary>
        /// `tune2 [--configs ... --weights ...] [--games 48] [--tuned file]`: planner leaf-weight grid search for every selected
        /// config, planner only, on held-out seeds (seed offset 1,000,000 - disjoint from the reported runs). Grid: alpha {0.5,0.75,1,2,3,5}
        /// x wQ {3,10} x wQuad {0,30} (x wHot {1,2,4} x hot-term {current, next multiplier} in variant C).
        /// The best setting per config is appended to the tuned file (key|alpha|wq|whot|wquad|hotnext; later lines win).
        /// </summary>
        public static int Tune(Options o)
        {
            var cfgs = SelectConfigs(o);
            int games = o.Games == 400 ? 48 : o.Games;
            string file = o.TunedFile ?? Path.Combine(o.OutDir, "planner_tuned.txt");
            Experiments.SeedOffset = 1_000_000;
            Experiments.Quiet = true;
            var total = Stopwatch.StartNew();
            foreach (var cfg in cfgs)
            {
                bool comp = cfg.Variant == Variant.Compound;
                var rows = new List<(double m, double h, PlannerParams p)>();
                var sw = Stopwatch.StartNew();
                foreach (double a in o.Alphas != null ? o.Alphas.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray() : new[] { 0.5, 0.75, 1.0, 2.0, 3.0, 5.0 })
                foreach (double q in new[] { 3.0, 10.0 })
                foreach (double quad in new[] { 0.0, 30.0 })
                foreach (double hot in comp ? new[] { 1.0, 2.0, 4.0 } : new[] { 2.0 })
                foreach (bool next in comp ? new[] { false, true } : new[] { false })
                {
                    var pp = new PlannerParams { Depth = o.Depth, Beam1 = o.Beam1, Beam2 = o.Beam2, Alpha = a, WQuarter = q, WHot = hot, WQuad = quad, HotNext = next };
                    var e = new ExpConfig { Group = "tune2", Name = Key(cfg), Cfg = cfg, Games = games, MoveBudget = o.Budget4, Planner = pp };
                    var cr = Experiments.RunConfig(e, new[] { "Planner" });
                    var (m, h) = Experiments.MeanCI(cr.Bots[0].Metric);
                    rows.Add((m, h, pp));
                }
                var best = rows.OrderByDescending(r => r.m).First();
                if (o.Alphas != null && !o.Alphas.Split(',').Contains("0.75")) rows.Add((double.NaN, double.NaN, new PlannerParams { Alpha = 0.75, WQuarter = 3, WHot = 2 }));
                var def = rows.FirstOrDefault(r => r.p.Alpha == 0.75 && r.p.WQuarter == 3 && r.p.WQuad == 0 && r.p.WHot == 2 && !r.p.HotNext);
                Console.WriteLine($"[{sw.Elapsed.TotalSeconds,4:F0}s] {Key(cfg),-28} default {F(def.m, 2)} ± {F(def.h, 2)}  best {F(best.m, 2)} ± {F(best.h, 2)} ({(best.m / def.m - 1) * 100:+0.0;-0.0}%)  {best.p}");
                var inv = CultureInfo.InvariantCulture;
                File.AppendAllText(file, string.Join("|", Key(cfg), best.p.Alpha.ToString(inv), best.p.WQuarter.ToString(inv), best.p.WHot.ToString(inv), best.p.WQuad.ToString(inv), best.p.HotNext ? "1" : "0",
                    "default " + F(def.m, 2), "best " + F(best.m, 2) + " +- " + F(best.h, 2), games + " held-out games") + "\n");
            }
            Console.WriteLine($"tune2: {cfgs.Count} configs in {total.Elapsed.TotalSeconds:F0} s -> {file}");
            Experiments.SeedOffset = 0;
            Experiments.Quiet = false;
            return 0;
        }

        // ------------------------------------------------------------------ metrics

        public sealed class Row
        {
            public ConfigResult Cr;
            public double[] Mean = new double[NB], Ci = new double[NB];
            public double GapPG, GapPGci, GapGR, GapGRci, GapPH, GapPHci;
            public double Fresh;
            public double[] DeadPerK = new double[NB], CompPerK = new double[NB], MovesPerBar = new double[NB], ValidPlay = new double[NB], Streak3Plus = new double[NB], MeanMult = new double[NB];
            public double[][] StreakShare = new double[NB][];
            public double DeadMax, CompMax, InitialCompPct, SampledShare, CapRate;
            public bool Compound;
            public int Hits, HitsPossible;
            public string Flags;
        }

        public static Row Compute(ConfigResult cr)
        {
            var r = new Row { Cr = cr, Fresh = cr.FreshDollarRate, Compound = cr.Exp.Cfg.Variant == Variant.Compound };
            BotResult B(string n) => cr.Bots.First(b => b.Bot == n);
            for (int i = 0; i < NB; i++)
            {
                var b = B(Bots[i]);
                (r.Mean[i], r.Ci[i]) = Experiments.MeanCI(b.Metric);
                long moves = b.Games.Sum(g => (long)g.Moves);
                r.DeadPerK[i] = 1000.0 * b.Games.Sum(g => (long)g.DeadBoards) / moves;
                r.CompPerK[i] = 1000.0 * b.Games.Sum(g => (long)g.CompositionDeads) / moves;
                long bars = b.Games.Sum(g => (long)g.Dollars);
                r.MovesPerBar[i] = bars == 0 ? double.PositiveInfinity : moves / (double)bars;
                r.ValidPlay[i] = b.Games.Sum(g => g.ValidMovesSum) / (double)b.Games.Sum(g => (long)g.Enumerations);
                var hist = new long[8];
                foreach (var g in b.Games) for (int k = 0; k < 8; k++) hist[k] += g.StreakAtBank[k];
                long d = hist.Sum();
                r.StreakShare[i] = Enumerable.Range(0, 8).Select(k => d == 0 ? double.NaN : hist[k] / (double)d).ToArray();
                r.Streak3Plus[i] = d == 0 ? double.NaN : (hist[3] + hist[4] + hist[5] + hist[6] + hist[7]) / (double)d;
                r.MeanMult[i] = d == 0 ? double.NaN : Enumerable.Range(1, 7).Sum(k => hist[k] * (double)cr.Exp.Cfg.StreakMultiplier(k)) / d;
            }
            (r.GapPG, r.GapPGci) = Experiments.PairedGap(B("Planner"), B("Greedy"));
            (r.GapGR, r.GapGRci) = Experiments.PairedGap(B("Greedy"), B("Random"));
            // target check uses the worse of Planner and Greedy (the two skill levels compared); Random is reported separately
            r.DeadMax = Math.Max(r.DeadPerK[0] + r.CompPerK[0], r.DeadPerK[1] + r.CompPerK[1]);
            r.CompMax = Math.Max(r.CompPerK[0], r.CompPerK[1]);
            (r.GapPH, r.GapPHci) = Experiments.PairedGap(B("Planner"), B("GreedyHot"));
            r.InitialCompPct = 100.0 * B("Planner").Games.Count(g => g.InitialCompositionDeads > 0) / cr.Exp.Games;
            long sampled = cr.Bots.Sum(b => b.Games.Sum(g => g.SampledMovesSum)), valid = cr.Bots.Sum(b => b.Games.Sum(g => g.ValidMovesSum));
            r.SampledShare = valid == 0 ? 0 : sampled / (double)valid;
            r.CapRate = cr.Bots.Sum(b => b.Games.Sum(g => (long)g.CapHits)) / (double)cr.Bots.Sum(b => b.Games.Sum(g => (long)g.Enumerations));

            var flags = new List<string>();
            r.HitsPossible = r.Compound ? 5 : 4;
            if (r.GapPG >= TargetGap) r.Hits++; else flags.Add("gap");
            if (r.Fresh < TargetFresh) r.Hits++; else flags.Add("fresh");
            if (r.DeadMax < TargetDead) r.Hits++; else flags.Add("dead");
            if (r.MovesPerBar[0] >= PaceLo && r.MovesPerBar[0] <= PaceHi) r.Hits++; else flags.Add("pace");
            if (r.Compound)
            {
                if (r.Streak3Plus[0] >= StreakPlannerMin && !(r.Streak3Plus[1] > StreakGreedyMax)) r.Hits++; else flags.Add("streak");
            }
            r.Flags = flags.Count == 0 ? "ALL" : "miss " + string.Join("+", flags);
            return r;
        }

        static string F(double x, int d = 1)
        {
            if (double.IsNaN(x)) return "-";
            if (double.IsPositiveInfinity(x)) return "inf";
            return x.ToString("F" + d, CultureInfo.InvariantCulture);
        }

        static string Line(ConfigResult cr)
        {
            var r = Compute(cr);
            var sb = new StringBuilder();
            sb.Append($"[{cr.WallSeconds,4:F0}s] {cr.Exp.Name,-26} P {F(r.Mean[0]),6} G {F(r.Mean[1]),6} GB {F(r.Mean[2]),6} R {F(r.Mean[3]),6} | P/G {F(r.GapPG),6}% G/R {F(r.GapGR),6}% | fresh {F(100 * r.Fresh),5}% dead {F(r.DeadMax, 2)}/k (comp {F(r.CompMax, 2)}) | mv/bar P {F(r.MovesPerBar[0], 2)} G {F(r.MovesPerBar[1], 2)}");
            if (r.Compound) sb.Append($" | s3+ P {F(100 * r.Streak3Plus[0], 0)}% G {F(100 * r.Streak3Plus[1], 0)}%");
            sb.Append($" | moves {F(cr.FreshMovesMean, 0)} | {r.Hits}/{r.HitsPossible}");
            return sb.ToString();
        }

        public static string Csv(List<ConfigResult> results, bool header)
        {
            var sb = new StringBuilder();
            if (header)
                sb.AppendLine("stage,config,variant,payout,max_chain,bar_rule,weights,games,bot,cents_per_move,ci95,gap_planner_vs_greedy_pct,gap_pg_ci95,gap_greedy_vs_random_pct,gap_gr_ci95,gap_planner_vs_greedyhot_pct," +
                              "fresh_bar_rate,dead_per_1000,comp_dead_per_1000,initial_comp_dead_pct,moves_per_bar,bars_per_game,valid_moves_fresh,valid_moves_play,sampled_move_share,enum_cap_rate," +
                              "streak1,streak2,streak3,streak4,streak5plus,streak3plus,mean_bar_multiplier,targets_hit,targets_possible,target_flags,planner,cpu_s");
            foreach (var cr in results)
            {
                var r = Compute(cr);
                var c = cr.Exp.Cfg;
                for (int i = 0; i < NB; i++)
                {
                    var b = cr.Bots.First(x => x.Bot == Bots[i]);
                    var ss = r.StreakShare[i];
                    sb.AppendLine(string.Join(",", new[]
                    {
                        cr.Exp.Group, cr.Exp.Name, c.Variant == Variant.Classic ? "A" : "C", c.Variant == Variant.Classic ? "" : PayName(c.Payout), ChainName(c.MaxChain), BarName(c.Bar), WName(c.Weights),
                        cr.Exp.Games.ToString(), Bots[i], F(r.Mean[i], 3), F(r.Ci[i], 3),
                        i == 0 ? F(r.GapPG, 2) : "", i == 0 ? F(r.GapPGci, 2) : "", i == 1 ? F(r.GapGR, 2) : "", i == 1 ? F(r.GapGRci, 2) : "", i == 0 ? F(r.GapPH, 2) : "",
                        F(r.Fresh, 4), F(r.DeadPerK[i], 3), F(r.CompPerK[i], 3), F(r.InitialCompPct, 2), F(r.MovesPerBar[i], 3), F(b.Games.Average(g => (double)g.Dollars), 3),
                        F(cr.FreshMovesMean, 1), F(r.ValidPlay[i], 1), F(r.SampledShare, 4), F(r.CapRate, 5),
                        F(ss[1], 4), F(ss[2], 4), F(ss[3], 4), F(ss[4], 4), F(ss.Skip(5).Where(x => !double.IsNaN(x)).Sum(), 4), F(r.Streak3Plus[i], 4), F(r.MeanMult[i], 3),
                        r.Hits.ToString(), r.HitsPossible.ToString(), r.Flags, i == 0 ? "\"" + cr.Exp.Planner + "\"" : "", F(b.WallSeconds, 1)
                    }));
                }
            }
            return sb.ToString();
        }

        public static string Tables(List<ConfigResult> results)
        {
            var rows = results.Select(Compute).ToList();
            var sb = new StringBuilder();
            sb.AppendLine("| config | Planner | Greedy | GreedyBig | Random | P vs G | G vs R | fresh bar | dead+comp /1000 P / G / R | of which comp (P/G) | moves/bar P / G | valid moves fresh / play(P) | targets |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var r in rows)
            {
                string Cell(int i) => $"{F(r.Mean[i])} ± {F(r.Ci[i])}";
                sb.AppendLine($"| {r.Cr.Exp.Name} | {Cell(0)} | {Cell(1)} | {Cell(2)} | {Cell(3)} | {(r.GapPG >= 0 ? "+" : "")}{F(r.GapPG)}% ± {F(r.GapPGci)} | {(r.GapGR >= 0 ? "+" : "")}{F(r.GapGR)}% | {F(100 * r.Fresh)}% | {F(r.DeadPerK[0] + r.CompPerK[0], 1)} / {F(r.DeadPerK[1] + r.CompPerK[1], 1)} / {F(r.DeadPerK[3] + r.CompPerK[3], 1)} | {F(r.CompMax, 1)} | {F(r.MovesPerBar[0])} / {F(r.MovesPerBar[1])} | {F(r.Cr.FreshMovesMean, 0)} / {F(r.ValidPlay[0], 0)}{(r.SampledShare > 0 ? $" ({F(100 * r.SampledShare, 0)}% sampled)" : "")} | {r.Hits}/{r.HitsPossible} {(r.Flags == "ALL" ? "**ALL**" : r.Flags)} |");
            }
            var comp = rows.Where(r => r.Compound).ToList();
            if (comp.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Variant C - streak at banking (share of bars at streak 1 / 2 / 3 / 4+) and mean bar multiplier, Planner vs Greedy (GreedyBig, Random in the CSV):");
                sb.AppendLine();
                sb.AppendLine("| config | Planner bars/game | Planner x1 / x2 / x3 / x4+ | Planner mean mult | Greedy bars/game | Greedy x1 / x2 / x3 / x4+ | Greedy mean mult | GreedyHot c/move | GreedyHot x3+ | P vs GreedyHot | Random x3+ |");
                sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
                foreach (var r in comp)
                {
                    string Dist(int i) { var s = r.StreakShare[i]; if (double.IsNaN(s[1])) return "-"; return $"{F(100 * s[1], 0)} / {F(100 * s[2], 0)} / {F(100 * s[3], 0)} / {F(100 * s.Skip(4).Sum(), 0)}%"; }
                    double bpg(int i) => r.Cr.Bots.First(b => b.Bot == Bots[i]).Games.Average(g => (double)g.Dollars);
                    sb.AppendLine($"| {r.Cr.Exp.Name} | {F(bpg(0), 1)} | {Dist(0)} | {F(r.MeanMult[0], 2)} | {F(bpg(1), 1)} | {Dist(1)} | {F(r.MeanMult[1], 2)} | {F(r.Mean[4])} | {F(100 * r.Streak3Plus[4], 0)}% | {(r.GapPH >= 0 ? "+" : "")}{F(r.GapPH)}% | {F(100 * r.Streak3Plus[3], 0)}% |");
                }
            }
            sb.AppendLine();
            return sb.ToString();
        }
    }
}
