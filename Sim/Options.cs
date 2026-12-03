using System;
using System.Globalization;

namespace CoinChain.Sim
{
    public sealed class Options
    {
        public int Games = 400;        // fixed-format games per bot, 4-neighbour configs
        public int Games8 = 200;       // fixed-format games per bot, 8-neighbour configs
        public int FuelGames = 200;    // fuel-format games per bot
        public int Depth = 2;
        public int Beam1 = 8;
        public int Beam2 = 3;
        public int FuelDepth = 2;
        public int FuelBeam1 = 4;
        public double Alpha = 0.75;
        public double WQuarter = 3.0;
        public double WHot = 2.0;
        public long Budget4 = 20_000_000;      // node cap per enumeration, 4-neighbour (a safety net; normally ~40k nodes)
        public long Budget8 = 60_000;         // node cap for the real move list, 8-neighbour (full list is ~2M nodes)
        public long Budget8Lookahead = 15_000; // node cap for planner look-ahead enumerations, 8-neighbour
        public string Only;
        public string OutDir = "results";
        public string Bots;
        public string Configs;      // sweep: comma list of specs like C-tri:unl:4Q, A:6:any
        public string WeightsList;  // sweep: comma list of mid,small,penny,rich (with --configs)
        public string Tag;          // sweep: output name suffix
        public string TunedFile;    // sweep: per-family planner weights file
        public string Family;       // tune: rule family spec, e.g. C-tri:6:4Q
        public double WQuad = 0;
        public bool HotNext = false;
        public string Alphas;       // tune2: override the alpha grid, e.g. 1.5,2,3

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i];
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("missing value for " + a);
                double D() => double.Parse(Next(), CultureInfo.InvariantCulture);
                switch (a)
                {
                    case "--games": o.Games = int.Parse(Next()); break;
                    case "--games8": o.Games8 = int.Parse(Next()); break;
                    case "--fuel-games": o.FuelGames = int.Parse(Next()); break;
                    case "--depth": o.Depth = int.Parse(Next()); break;
                    case "--fuel-depth": o.FuelDepth = int.Parse(Next()); break;
                    case "--fuel-beam": o.FuelBeam1 = int.Parse(Next()); break;
                    case "--beam":
                        var parts = Next().Split(',');
                        o.Beam1 = int.Parse(parts[0]);
                        if (parts.Length > 1) o.Beam2 = int.Parse(parts[1]);
                        break;
                    case "--alpha": o.Alpha = D(); break;
                    case "--wq": o.WQuarter = D(); break;
                    case "--whot": o.WHot = D(); break;
                    case "--budget4": o.Budget4 = long.Parse(Next()); break;
                    case "--budget8": o.Budget8 = long.Parse(Next()); break;
                    case "--budget8-look": o.Budget8Lookahead = long.Parse(Next()); break;
                    case "--only": o.Only = Next(); break;
                    case "--out": o.OutDir = Next(); break;
                    case "--bots": o.Bots = Next(); break;
                    case "--configs": o.Configs = Next(); break;
                    case "--weights": o.WeightsList = Next(); break;
                    case "--tag": o.Tag = Next(); break;
                    case "--tuned": o.TunedFile = Next(); break;
                    case "--family": o.Family = Next(); break;
                    case "--wquad": o.WQuad = D(); break;
                    case "--hotnext": o.HotNext = Next() != "0"; break;
                    case "--alphas": o.Alphas = Next(); break;
                    default: throw new ArgumentException("unknown option " + a);
                }
            }
            return o;
        }
    }
}
