using System;
using System.Diagnostics;
using CoinChain.Core;

namespace CoinChain.Sim
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
            if (cmd == "levels") return LevelGen.Command(args); // own option parser
            var opts = Options.Parse(args);
            switch (cmd)
            {
                case "selftest":
                    return SelfTests.Run() ? 0 : 1;
                case "bench":
                    Bench(opts);
                    return 0;
                case "run":
                    return Experiments.RunAll(opts);
                case "tune":
                    return Experiments.Tune(opts);
                case "bench2":
                    return Bench2.Run(opts);
                case "sweep":
                    return Sweep.Run(opts);
                case "tune2":
                    return Sweep.Tune(opts);
                default:
                    Console.WriteLine("usage: dotnet build/Sim.dll selftest | levels gen|verify | bench | bench2 | sweep | tune2 | run [--games N] [--games8 N] [--fuel-games N] [--depth D] [--beam B1,B2]\n" +
                                      "       [--fuel-depth D] [--fuel-beam B1] [--alpha A] [--wq W] [--whot W] [--budget4 N] [--budget8 N] [--budget8-look N]\n" +
                                      "       [--only substring-of-group/name] [--bots Planner,Greedy,GreedyBig,Random] [--out dir]");
                    return cmd == "help" ? 0 : 2;
            }
        }

        static void Bench(Options o)
        {
            foreach (bool memo in new[] { true, false })
            {
                var cfg = new GameConfig();
                var en = new MoveEnumerator(cfg, new Topology(6, 7, false)) { UseMemo = memo };
                for (int rep = 0; rep < 2; rep++)
                {
                    var sw = Stopwatch.StartNew();
                    long moves = 0, nodes = 0;
                    for (int i = 0; i < 300; i++) { var s = Rules.NewGame(cfg, (ulong)i, en); moves += en.Enumerate(s); nodes += en.LastNodes; }
                    Console.WriteLine($"4n memo={memo}: {sw.Elapsed.TotalMilliseconds / 300:F3} ms/board, nodes {nodes / 300}, moves {moves / 300}");
                }
            }
            foreach (bool diag in new[] { false, true })
            {
                var cfg = new GameConfig { Diagonal = diag };
                var topo = new Topology(cfg.Width, cfg.Height, cfg.Diagonal);
                var en = new MoveEnumerator(cfg, topo);
                foreach (long budget in new[] { 200_000L, 1_000_000L, 5_000_000L, MoveEnumerator.Unlimited })
                {
                    if (!diag && budget != MoveEnumerator.Unlimited) continue;
                    var sw = Stopwatch.StartNew();
                    long moves = 0, nodes = 0, caps = 0, dollars = 0;
                    int n = diag ? 10 : 200;
                    for (int i = 0; i < n; i++)
                    {
                        var s = Rules.NewGame(cfg, (ulong)i, en);
                        if (en.AnyDollar(s, 20_000_000)) dollars++;
                        moves += en.Enumerate(s, budget);
                        nodes += en.LastNodes;
                        if (en.CapHit) caps++;
                    }
                    sw.Stop();
                    Console.WriteLine($"{(diag ? "8n" : "4n")} budget {(budget >= MoveEnumerator.Unlimited ? "none" : budget.ToString())}: {sw.Elapsed.TotalMilliseconds / n:F2} ms/board, nodes {nodes / n}, moves {moves / n}, capHit {caps}/{n}, dollar-available {dollars}/{n}");
                    if (diag && budget == 5_000_000L) break;
                }
            }
        }
    }
}
