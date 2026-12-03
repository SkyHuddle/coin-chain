using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CoinChain.Core;

namespace CoinChain.Sim
{
    /// <summary>
    /// `bench2`: enumeration cost and move-space size for the MaxChain x BarRule x weights grid, and - for unlimited chains -
    /// how much of the exhaustive long-path move list the exact-short + random-walk sampler recovers.
    /// Boards: the initial board of each seed plus a board after 15 random moves (mid-game composition).
    /// </summary>
    public static class Bench2
    {
        public static int Run(Options o)
        {
            int boards = o.Games > 0 && o.Games != 400 ? o.Games : 60;
            long exhaustiveBudget = 5_000_000;
            Console.WriteLine($"{boards} seeds x (fresh + after 15 random moves); exhaustive reference budget {exhaustiveBudget:N0} nodes (memo)");
            Console.WriteLine("weights      bar   chain | ms/enum  moves   long(sampled)  | fresh$  compDead@15 | unl: exhaustive moves, long, capHit, long coverage, all coverage");
            foreach (var w in new[] { WeightSet.Mid, WeightSet.SmallHeavy, WeightSet.PennyHeavy })
            foreach (var bar in new[] { BarRule.AnySum, BarRule.FourQuarters })
            foreach (int chain in (o.Only == "unl" ? new[] { 0 } : new[] { 4, 5, 6, 8, 10, 0 }))
            {
                var cfg = new GameConfig { Variant = Variant.Classic, Weights = w, Bar = bar, MaxChain = chain };
                var topo = new Topology(cfg.Width, cfg.Height, false);
                double ms = 0; long moves = 0, sampled = 0, enums = 0, dollars = 0, compDead = 0;
                double exMs = 0; long exMoves = 0, exLong = 0, exCap = 0, exBoards = 0, covLong = 0, covAll = 0, exLongBoards = 0;
                object lk = new object();
                Parallel.For(0, boards, () => new MoveEnumerator(cfg, topo), (g, _, en) =>
                {
                    var s = Rules.NewGame(cfg, 0xBE7C4UL + (ulong)g * 7919UL, en);
                    bool d = en.AnyDollar(s);
                    ulong rng = Rng.Seed((ulong)g);
                    var list = new List<GameState> { s.Clone() };
                    for (int t = 0; t < 15; t++)
                    {
                        int n = en.Enumerate(s);
                        Rules.Apply(s, en.Moves[Rng.NextInt(ref rng, n)], en);
                    }
                    list.Add(s.Clone());
                    double lms = 0; long lm = 0, ls = 0;
                    double lexMs = 0; long lexM = 0, lexL = 0, lexC = 0, lexB = 0, lcovL = 0, lcovA = 0, lexLB = 0;
                    bool cd = s.CompositionDeads > 0;
                    foreach (var b in list)
                    {
                        var sw = Stopwatch.StartNew();
                        int n = en.Enumerate(b);
                        lms += sw.Elapsed.TotalMilliseconds;
                        lm += n; ls += en.SampledCount;
                        if (cfg.UnlimitedChains)
                        {
                            var got = new HashSet<(ulong, int)>();
                            for (int i = 0; i < n; i++) got.Add((en.Moves[i].Mask, en.Moves[i].Place));
                            var ex = new MoveEnumerator(cfg, topo) { SampleLongPaths = false };
                            var sw2 = Stopwatch.StartNew(); int m = ex.Enumerate(b, exhaustiveBudget); lexMs += sw2.Elapsed.TotalMilliseconds;
                            if (ex.CapHit) { lexC++; continue; }
                            lexB++;
                            int longN = 0, longHit = 0, allHit = 0;
                            for (int i = 0; i < m; i++)
                            {
                                bool hit = got.Contains((ex.Moves[i].Mask, ex.Moves[i].Place));
                                if (hit) allHit++;
                                if (ex.Moves[i].Len > en.ExactLen) { longN++; if (hit) longHit++; }
                            }
                            lexM += m; lexL += longN; lcovL += longHit; lcovA += allHit;
                            if (longN > 0) lexLB++;
                        }
                    }
                    lock (lk)
                    {
                        ms += lms; moves += lm; sampled += ls; enums += list.Count;
                        if (d) dollars++;
                        if (cd) compDead++;
                        exMs += lexMs; exMoves += lexM; exLong += lexL; exCap += lexC; exBoards += lexB; covLong += lcovL; covAll += lcovA; exLongBoards += lexLB;
                    }
                    return en;
                }, _ => { });
                string unl = !cfg.UnlimitedChains ? "" :
                    $" | ex {exMs / enums:F1} ms, {exMoves / Math.Max(1.0, exBoards):F0}, {exLong / Math.Max(1.0, exBoards):F0}, {exCap}/{enums}, " +
                    $"{(exLong == 0 ? "-" : (100.0 * covLong / exLong).ToString("F1") + "%")}, {(exMoves == 0 ? "-" : (100.0 * covAll / exMoves).ToString("F1") + "%")}";
                Console.WriteLine($"{w,-12} {(bar == BarRule.AnySum ? "any" : "4Q"),-5} {(chain == 0 ? "unl" : chain.ToString()),5} | {ms / enums,7:F2} {moves / (double)enums,6:F0} {sampled / (double)enums,8:F0}      | {100.0 * dollars / boards,5:F1}% {compDead,4}{unl}");
            }
            return 0;
        }
    }
}
