using System;
using System.Collections.Generic;
using System.Linq;
using CoinChain.Core;

namespace CoinChain.Sim
{
    /// <summary>Rule tests, including the two worked boards from the spec. Run with: dotnet build/Sim.dll selftest</summary>
    public static partial class SelfTests
    {
        sealed class ConstRefill : IRefillSource
        {
            readonly int value;
            public int Calls;
            public ConstRefill(int v) { value = v; }
            public int NextCoin(GameState s, int cell) { Calls++; return value; }
        }

        static int passed, failed;
        static readonly List<string> Notes = new List<string>();

        static void Check(bool cond, string what)
        {
            if (cond) { passed++; }
            else { failed++; Console.WriteLine("  FAIL: " + what); }
        }

        static void Note(string what)
        {
            Notes.Add(what);
            Console.WriteLine("  NOTE: " + what);
        }

        public static bool Run()
        {
            passed = failed = 0;
            Notes.Clear();
            Section("worked board 1 (3x3)", WorkedBoard1);
            Section("worked board 2 (4x3)", WorkedBoard2);
            Section("path validation", PathValidation);
            Section("gravity + hot tracking", GravityAndHot);
            Section("placement first vs last", Placement);
            Section("variant A banking / variant C streak reset", Banking);
            Section("variant B vault bonus + relocation", Vault);
            Section("half-dollar target", HalfDollar);
            Section("enumerator vs brute force", EnumeratorVsBruteForce);
            Section("determinism + clone + look-ahead honesty", Determinism);
            Section("dead board reshuffle / composition-dead redraw", DeadBoard);
            Section("MaxChain switch (4/5/6/8/10/unlimited)", MaxChainSwitch);
            Section("BarRule FourQuarters", FourQuartersRule);
            Section("StreakPayout linear / triangular / doubling", StreakPayouts);
            Section("penny-heavy weights", PennyHeavyWeights);
            Section("Apply event trace (MoveTrace)", EventTrace);
            RunLevelSections();
            Section("economy: win pay + money text", EconomyRules);
            Console.WriteLine($"selftest: {passed} checks passed, {failed} failed" + (Notes.Count > 0 ? $", {Notes.Count} note(s)" : ""));
            return failed == 0;
        }

        /// <summary>Core.Economy: first win = level pay + bills banked + 10¢ per move left; replay = pay only; money text.</summary>
        static void EconomyRules()
        {
            var e = Economy.ForWin(1, 300, 4, true);
            Check(e.Pay == Economy.LevelPay(1) && e.Bills == 300 && e.Change == 40 && e.Total == Economy.LevelPay(1) + 340, "first win pays pay + bills + change");
            var r = Economy.ForWin(1, 300, 4, false);
            Check(r.Total == Economy.LevelPay(1) && r.Bills == 0 && r.Change == 0, "replay pays level pay only");
            Check(Economy.ForWin(20, 0, 0, true).Pay == Economy.LevelPay(16) && Economy.LevelPay(46) >= Economy.LevelPay(31), "pay by place");
            Check(Economy.Money(200) == "$2" && Economy.Money(270) == "$2.70" && Economy.Money(1540) == "$15.40" && Economy.Money(65, true) == "65¢" && Economy.Money(1200) == "$12", "money text");
        }

        static void Section(string name, Action a)
        {
            Console.WriteLine("- " + name);
            try { a(); }
            catch (Exception e) { failed++; Console.WriteLine("  FAIL (exception): " + e); }
        }

        static GameConfig Cfg(int w, int h, Variant v = Variant.Compound, bool diag = false, bool first = false, bool half = false)
        {
            return new GameConfig { Width = w, Height = h, Variant = v, Diagonal = diag, PlaceOnFirst = first, HalfDollar = half };
        }

        static int[] P(GameState s, params (int col, int row)[] cells)
        {
            return cells.Select(c => s.Topo.Index(c.col, c.row)).ToArray();
        }

        static MoveResult Play(GameState s, int[] path, MoveEnumerator en)
        {
            bool ok = Rules.ValidatePath(s, path, out int sum, out string reason);
            Check(ok, "path should be valid: " + reason);
            if (!ok) throw new InvalidOperationException("invalid path: " + reason);
            return Rules.Apply(s, Rules.PathToMove(s, path), en);
        }

        // --- spec worked board 1 ----------------------------------------------------------------------------
        static void WorkedBoard1()
        {
            var cfg = Cfg(3, 3);
            var s = Rules.FromRows(cfg, new[] { new[] { 5, 10, 1 }, new[] { 1, 10, 25 }, new[] { 25, 25, 1 } });
            s.RefillOverride = new ConstRefill(1);
            var en = new MoveEnumerator(cfg, s.Topo);

            var r1 = Play(s, P(s, (0, 0), (1, 0), (1, 1)), en);
            Check(r1.Sum == 25 && r1.Created == 25 && r1.Banked == 0, "move 1 makes a 25, banks nothing");
            Check(s[1, 1] == 25, "25 sits at (1,1) after gravity");
            Check(s.HotCell == s.Topo.Index(1, 1), "hot coin is (1,1)");
            Check(r1.Streak == 1, "first move streak 1");
            Check(!r1.DeadBoard, "no reshuffle after move 1");

            var path2 = P(s, (0, 2), (1, 2), (1, 1), (2, 1));
            Check(Rules.ValidatePath(s, path2, out int sum2, out _) && sum2 == 100, "move 2 is valid and sums to 100");
            var r2 = Play(s, path2, en);
            Check(r2.Streak == 2, "move 2 streak 2 (was " + r2.Streak + ")");
            Check(r2.Banked == 200, "move 2 banks 200 (was " + r2.Banked + ")");
            Check(s.Banked == 200, "total banked 200");
            Check(s.HotCell == -1, "a dollar leaves no hot coin");
        }

        // --- spec worked board 2 ----------------------------------------------------------------------------
        static void WorkedBoard2()
        {
            var cfg = Cfg(4, 3);
            var rows = new[] { new[] { 1, 1, 10, 5 }, new[] { 1, 1, 10, 25 }, new[] { 1, 25, 25, 25 } };
            var s = Rules.FromRows(cfg, rows);
            var refill = new ConstRefill(1);
            s.RefillOverride = refill;
            var en = new MoveEnumerator(cfg, s.Topo);
            int[] row2Before = Enumerable.Range(0, 4).Select(c => s[c, 2]).ToArray();

            var pathA = P(s, (0, 2), (0, 1), (0, 0), (1, 0), (1, 1));
            Check(pathA.All(c => s.Cells[c] == 1), "path A is five pennies");
            var rA = Play(s, pathA, en);
            Check(rA.Sum == 5 && s[1, 1] == 5, "path A makes a 5 at (1,1)");
            Check(s.HotCell == s.Topo.Index(1, 1), "hot coin at (1,1) after A");
            Check(rA.Streak == 1, "A streak 1");
            CheckRow2(s, row2Before, "after A");

            var pathB = P(s, (2, 0), (2, 1), (1, 1));
            var rB = Play(s, pathB, en);
            Check(rB.Sum == 25 && s[1, 1] == 25, "path B makes a 25 at (1,1)");
            Check(rB.Streak == 2 && rB.UsedHotCoin, "B streak 2 (was " + rB.Streak + ")");
            CheckRow2(s, row2Before, "after B");

            var pathC = P(s, (1, 1), (1, 2), (2, 2), (3, 2));
            var rC = Play(s, pathC, en);
            Check(rC.Sum == 100, "path C sums to 100");
            Check(rC.Streak == 3, "C streak 3 (was " + rC.Streak + ")");
            Check(rC.Banked == 300, "C banks 300 (was " + rC.Banked + ")");
        }

        static void CheckRow2(GameState s, int[] before, string when)
        {
            // Columns 1..3 of row 2 must be untouched. Column 0 of row 2 is itself the first cell of path A, so it is
            // necessarily removed and refilled; we report (not fail) whether it ends up with the same value.
            for (int c = 1; c < 4; c++) Check(s[c, 2] == before[c], $"row 2 col {c} undisturbed {when}");
            if (when == "after A")
                Note("worked board 2: path A starts at (0,2), so row 2 col 0 IS removed and refilled by path A " +
                     "(with the stub refill it reads " + s[0, 2] + ", originally " + before[0] + "). " +
                     "'Row 2 undisturbed' only holds for columns 1-3; path C only needs those, so the board still works.");
        }

        // --- generic rule tests ------------------------------------------------------------------------------
        static void PathValidation()
        {
            var cfg = Cfg(3, 3);
            var s = Rules.FromRows(cfg, new[] { new[] { 5, 5, 1 }, new[] { 1, 10, 25 }, new[] { 25, 25, 25 } });
            Check(Rules.ValidatePath(s, P(s, (0, 0), (1, 0)), out int sm, out _) && sm == 10, "5+5 = 10 is valid");
            Check(!Rules.ValidatePath(s, P(s, (0, 0)), out _, out _), "single cell rejected");
            Check(!Rules.ValidatePath(s, P(s, (0, 0), (1, 1)), out _, out _), "diagonal rejected in 4-neighbour");
            Check(!Rules.ValidatePath(s, P(s, (0, 0), (1, 0), (0, 0)), out _, out _), "repeated cell rejected");
            Check(!Rules.ValidatePath(s, P(s, (1, 0), (2, 0)), out _, out _), "5+1 = 6 rejected");
            Check(!Rules.ValidatePath(s, P(s, (0, 2), (1, 2)), out _, out _), "25+25 = 50 rejected without half-dollar");
            Check(Rules.ValidatePath(s, P(s, (0, 2), (1, 2), (2, 2), (2, 1)), out sm, out _) && sm == 100, "4 quarters = 100");
            var cfg8 = Cfg(3, 3, diag: true);
            var s8 = Rules.FromRows(cfg8, new[] { new[] { 5, 5, 1 }, new[] { 1, 10, 25 }, new[] { 25, 25, 25 } });
            Check(Rules.ValidatePath(s8, P(s8, (0, 0), (1, 1)), out _, out _) == false, "5+10=15 invalid even diagonally");
            Check(Rules.ValidatePath(s8, P(s8, (1, 1), (0, 0), (1, 0), (2, 0), (0, 1)), out sm, out _) == false, "non-adjacent hop rejected");
            Check(Rules.ValidatePath(s8, P(s8, (2, 1), (1, 2), (0, 2), (2, 2)), out _, out _) == false, "(0,2)->(2,2) not adjacent");
            Check(Rules.ValidatePath(s8, P(s8, (2, 1), (2, 2), (1, 2), (0, 2)), out sm, out _) && sm == 100, "diagonal-capable 100");
            // 10-cell maximum
            var cfgL = Cfg(11, 2);
            var sL = Rules.FromRows(cfgL, new[] { Enumerable.Repeat(10, 11).ToArray(), Enumerable.Repeat(1, 11).ToArray() });
            Check(Rules.ValidatePath(sL, Enumerable.Range(0, 10).ToArray(), out sm, out _) && sm == 100, "ten 10s = 100 (length 10 allowed)");
            Check(!Rules.ValidatePath(sL, Enumerable.Range(11, 11).ToArray(), out _, out _), "length 11 rejected");
        }

        static void GravityAndHot()
        {
            var cfg = Cfg(2, 4);
            // column 0: 1,1,1,10 (top..bottom). Path: (0,3)? no - remove (0,1),(0,2) via 5? use pennies: make 5? need 5 pennies.
            var s = Rules.FromRows(cfg, new[] { new[] { 5, 1 }, new[] { 1, 1 }, new[] { 1, 1 }, new[] { 10, 1 } });
            s.RefillOverride = new ConstRefill(25);
            var en = new MoveEnumerator(cfg, s.Topo);
            // path (1,0)->(1,1)->(1,2)->(1,3)->(0,3)? that is 1+1+1+1+10 = 14 invalid. Use (0,1)->(0,2)->(1,2)->(1,1)->(1,0) = 5 pennies -> 5 at (1,0)
            var r = Play(s, P(s, (0, 1), (0, 2), (1, 2), (1, 1), (1, 0)), en);
            Check(r.Sum == 5, "five pennies = 5");
            // column 1 had (1,0) placed coin 5 and (1,3)=1 remaining; 5 falls to row 2
            Check(s[1, 3] == 1 && s[1, 2] == 5, "placed coin falls onto remaining coin");
            Check(s.HotCell == s.Topo.Index(1, 2), "hot coin tracked through gravity");
            Check(s[0, 3] == 10 && s[0, 2] == 5, "column 0: 5 fell onto 10");
            Check(s[0, 0] == 25 && s[0, 1] == 25 && s[1, 0] == 25 && s[1, 1] == 25, "refill fills from the top");
        }

        static void Placement()
        {
            var rows = new[] { new[] { 1, 1, 1, 1, 1 }, new[] { 10, 10, 10, 10, 10 } };
            var sl = Rules.FromRows(Cfg(5, 2), rows);
            sl.RefillOverride = new ConstRefill(25);
            Play(sl, Enumerable.Range(0, 5).ToArray(), new MoveEnumerator(sl.Config, sl.Topo));
            Check(sl.Cells[4] == 5 && sl.HotCell == 4, "last: coin on last cell");
            var sf = Rules.FromRows(Cfg(5, 2, first: true), rows);
            sf.RefillOverride = new ConstRefill(25);
            Play(sf, Enumerable.Range(0, 5).ToArray(), new MoveEnumerator(sf.Config, sf.Topo));
            Check(sf.Cells[0] == 5 && sf.HotCell == 0, "first: coin on first cell");
        }

        static void Banking()
        {
            var rows = new[] { new[] { 25, 25, 25, 25 }, new[] { 5, 5, 1, 1 } };
            var sa = Rules.FromRows(Cfg(4, 2, Variant.Classic), rows);
            sa.RefillOverride = new ConstRefill(1);
            var ra = Play(sa, new[] { 0, 1, 2, 3 }, new MoveEnumerator(sa.Config, sa.Topo));
            Check(ra.Banked == 100 && sa.Banked == 100, "variant A banks 100");

            // C: make 10 from two 5s (streak 1), then a 100 that does NOT use the hot coin => streak resets to 1.
            var rows2 = new[] { new[] { 5, 5, 1, 1 }, new[] { 25, 25, 25, 25 } };
            var sc = Rules.FromRows(Cfg(4, 2), rows2);
            sc.RefillOverride = new ConstRefill(1);
            var en = new MoveEnumerator(sc.Config, sc.Topo);
            var r1 = Play(sc, new[] { 0, 1 }, en);
            Check(r1.Streak == 1 && sc.HotCell == 1 && sc.Cells[1] == 10, "C: first merge streak 1, hot at last cell");
            var r2 = Play(sc, new[] { 4, 5, 6, 7 }, en);
            Check(r2.Streak == 1 && r2.Banked == 100, "C: dollar without hot coin resets streak (banks 100)");
            Check(sc.HotCell == -1, "C: no hot coin after a dollar");
            Check(Rules.ImmediateBank(sc, new Move(0b11, -1, 100, 2)) == 100, "C: ImmediateBank without hot = 100");
        }

        static void Vault()
        {
            var cfg = Cfg(5, 2, Variant.Vault);
            cfg.VaultCount = 1;
            var s = Rules.FromRows(cfg, new[] { new[] { 1, 1, 1, 1, 1 }, new[] { 10, 10, 10, 10, 10 } });
            s.RefillOverride = new ConstRefill(25);
            s.VaultMask = 1UL << 4;
            var m = Rules.PathToMove(s, new[] { 0, 1, 2, 3, 4 });
            Check(Rules.ImmediateBank(s, m) == 5, "B: ImmediateBank predicts bonus 5");
            var r = Rules.Apply(s, m, new MoveEnumerator(cfg, s.Topo));
            Check(r.VaultBonus == 5 && r.Banked == 5 && s.Banked == 5, "B: merge onto vault banks coin value");
            Check(Rules.PopCount(s.VaultMask) == 1 && !s.IsVault(4), "B: tile relocated to another cell");
            // look-ahead: tile disappears instead of drawing from the RNG
            var s2 = Rules.FromRows(cfg, new[] { new[] { 1, 1, 1, 1, 1 }, new[] { 10, 10, 10, 10, 10 } });
            s2.VaultMask = 1UL << 4;
            s2.Lookahead = true;
            ulong before = s2.RngState;
            Rules.Apply(s2, m);
            Check(s2.VaultMask == 0 && s2.RngState == before, "B: look-ahead drops the moved tile and never touches the RNG");
            Check(s2.Cells.Take(4).All(v => v == GameState.Unknown), "look-ahead refills are Unknown");
        }

        static void HalfDollar()
        {
            var rows = new[] { new[] { 25, 25, 1 }, new[] { 1, 1, 1 } };
            var s = Rules.FromRows(Cfg(3, 2, half: false), rows);
            Check(!Rules.ValidatePath(s, new[] { 0, 1 }, out _, out _), "25+25 invalid without switch");
            var sh = Rules.FromRows(Cfg(3, 2, half: true), rows);
            sh.RefillOverride = new ConstRefill(1);
            Check(Rules.ValidatePath(sh, new[] { 0, 1 }, out int sm, out _) && sm == 50, "25+25 = 50 with switch");
            var r = Play(sh, new[] { 0, 1 }, new MoveEnumerator(sh.Config, sh.Topo));
            Check(r.Created == 50 && sh.Cells[1] == 50, "half-dollar coin created on last cell");
        }

        // Brute force: enumerate every simple path of length 2..MaxChain explicitly; Rules.ValidatePath (the rules spec, incl. the
        // bar rule) decides validity; collect distinct outcomes.
        static HashSet<(ulong, int)> BruteForce(GameState s)
        {
            var set = new HashSet<(ulong, int)>();
            var cfg = s.Config;
            var path = new List<int>();
            void Rec(int cell, ulong mask, int sum)
            {
                path.Add(cell);
                if (path.Count >= 2 && Rules.IsTarget(cfg, sum) && Rules.ValidatePath(s, path.ToArray(), out _, out _))
                    set.Add((mask, sum == 100 ? -1 : (cfg.PlaceOnFirst ? path[0] : cell)));
                if (path.Count < cfg.EffectiveMaxChain)
                    for (int k = s.Topo.NbrStart[cell]; k < s.Topo.NbrStart[cell + 1]; k++)
                    {
                        int nb = s.Topo.Nbr[k];
                        if (((mask >> nb) & 1) != 0 || s.Cells[nb] <= 0 || sum + s.Cells[nb] > 100) continue;
                        Rec(nb, mask | (1UL << nb), sum + s.Cells[nb]);
                    }
                path.RemoveAt(path.Count - 1);
            }
            for (int c = 0; c < s.Cells.Length; c++) if (s.Cells[c] > 0) Rec(c, 1UL << c, s.Cells[c]);
            return set;
        }

        static void EnumeratorVsBruteForce()
        {
            int boards = 0;
            foreach (bool diag in new[] { false, true })
            foreach (bool first in new[] { false, true })
            foreach (bool half in new[] { false, true })
            foreach (var w in new[] { WeightSet.SmallHeavy, WeightSet.Rich })
            {
                var cfg = new GameConfig { Width = 4, Height = diag ? 3 : 5, Diagonal = diag, PlaceOnFirst = first, HalfDollar = half, Weights = w };
                var topo = new Topology(cfg.Width, cfg.Height, cfg.Diagonal);
                var en = new MoveEnumerator(cfg, topo);
                for (int seed = 0; seed < 6; seed++)
                {
                    en.UseMemo = diag || seed % 2 == 1; // exercise both search modes on 4-neighbour boards
                    var s = Rules.NewGame(cfg, (ulong)(seed * 7919 + 3), en);
                    var bf = BruteForce(s);
                    int n = en.Enumerate(s);
                    var got = new HashSet<(ulong, int)>();
                    for (int i = 0; i < n; i++) got.Add((en.Moves[i].Mask, en.Moves[i].Place));
                    bool same = got.SetEquals(bf) && n == got.Count;
                    if (!same) Console.WriteLine($"    mismatch {cfg} seed {seed}: enum {n} (distinct {got.Count}) brute {bf.Count}");
                    Check(same, "enumerator == brute force");
                    Check(en.AnyMove(s) == (bf.Count > 0), "AnyMove agrees");
                    Check(en.AnyDollar(s) == bf.Any(x => x.Item2 == -1), "AnyDollar agrees");
                    // every enumerated move is a valid, applicable move
                    for (int i = 0; i < n; i++)
                    {
                        var m = en.Moves[i];
                        int sum = 0;
                        for (int c = 0; c < s.Cells.Length; c++) if (m.Contains(c)) sum += s.Cells[c];
                        if (sum != m.Sum || Rules.PopCount(m.Mask) != m.Len) { Check(false, "move sum/len consistent"); break; }
                    }
                    boards++;
                }
            }
            Console.WriteLine($"    compared {boards} boards");
        }

        static void Determinism()
        {
            var cfg = new GameConfig();
            var topo = new Topology(cfg.Width, cfg.Height, cfg.Diagonal);
            var en = new MoveEnumerator(cfg, topo);
            var a = Rules.NewGame(cfg, 42, en);
            var b = Rules.NewGame(cfg, 42, en);
            Check(a.Cells.SequenceEqual(b.Cells) && a.RngState == b.RngState, "same seed => same board and stream");
            var c = Rules.NewGame(cfg, 43, en);
            Check(!a.Cells.SequenceEqual(c.Cells), "different seed => different board");
            for (int t = 0; t < 30; t++)
            {
                en.Enumerate(a);
                var m = en.Moves[t % en.Count];
                var cl = a.Clone();
                Rules.Apply(a, m, en);
                Rules.Apply(cl, m, en);
                if (!a.Cells.SequenceEqual(cl.Cells) || a.RngState != cl.RngState || a.Banked != cl.Banked) { Check(false, "clone replays identically"); return; }
                var look = a.Clone();
                look.Lookahead = true;
                ulong rs = look.RngState;
                en.Enumerate(look);
                Rules.Apply(look, en.Moves[0]);
                if (look.RngState != rs) { Check(false, "look-ahead does not consume RNG"); return; }
            }
            Check(true, "30-move replay identical, look-ahead never consumes RNG");
            // weights roughly respected
            var counts = new Dictionary<int, int>();
            var big = Rules.NewGame(new GameConfig { Width = 7, Height = 8 }, 7);
            ulong st = Rng.Seed(99);
            var tmp = big.Clone();
            tmp.RngState = st;
            for (int i = 0; i < 100000; i++) { int v = Rules.DrawCoin(tmp, 0); counts[v] = counts.TryGetValue(v, out int x) ? x + 1 : 1; }
            Check(Math.Abs(counts[1] / 100000.0 - 0.35) < 0.01 && Math.Abs(counts[25] / 100000.0 - 0.10) < 0.01, "mid weights ~35/30/25/10");
        }

        static void DeadBoard()
        {
            // Board with no valid move: all 10s except we need a dead layout: 1s isolated among 25s? 25+25=50 invalid, 25 alone, 1+25=26.
            // 2x2 of 25,1 / 1,25 in 4-neighbour: pairs are 26 -> invalid; triples 27, 51; four = 52 -> dead.
            var cfg = Cfg(2, 2, Variant.Classic);
            var s = Rules.FromRows(cfg, new[] { new[] { 25, 1 }, new[] { 1, 25 } });
            var en = new MoveEnumerator(cfg, s.Topo);
            Check(!en.AnyMove(s), "hand-made board is dead");
            // After a move on a bigger board ending dead, Apply must reshuffle and count it.
            var cfg2 = Cfg(3, 2, Variant.Classic);
            var s2 = Rules.FromRows(cfg2, new[] { new[] { 5, 5, 25 }, new[] { 1, 25, 1 } });
            s2.RefillOverride = new SequenceRefill(new[] { 25, 1 });
            var en2 = new MoveEnumerator(cfg2, s2.Topo);
            // 5+5 = 10 placed at (1,0) falls? (1,1) is 25 so stays at row 0. refill (0,0) with 25 -> board 25 10 25 / 1 25 1
            var r = Play(s2, new[] { 0, 1 }, en2);
            // Board is now 25 10 25 / 1 25 1: no arrangement of that multiset has a move. It is detected as composition-dead
            // up front (no 200 wasted shuffles) and redrawn.
            Check(r.DeadBoard && r.CompositionDead && s2.CompositionDeads == 1 && s2.DeadBoards == 0, "composition-dead board detected, counted once, not as ordinary");
            Check(s2.Redraws >= 1 && s2.Shuffles < Rules.MaxShufflesBeforeRedraw, "unsalvageable multiset is redrawn without exhausting shuffles");
            Check(en2.AnyMove(s2), "after Apply a move always exists");
            Console.WriteLine($"    dead={r.DeadBoard} composition={r.CompositionDead} shuffles={s2.Shuffles} redraws={s2.Redraws}");

            // Ordinary dead board: 5 . / . 5 with pennies: the two 5s are only diagonal (4-neighbour), but 5+5 = 10 exists in the
            // multiset, so a reshuffle fixes it and nothing is redrawn.
            var s3 = Rules.FromRows(cfg, new[] { new[] { 5, 1 }, new[] { 1, 5 } }, 7);
            var before = s3.Cells.OrderBy(v => v).ToArray();
            Check(Rules.CompositionAllowsMove(cfg, s3.Cells), "5/1/1/5 multiset admits a move");
            int kind = Rules.EnsureMove(s3, en);
            Check(kind == Rules.OrdinaryDead && s3.DeadBoards == 1 && s3.CompositionDeads == 0, "ordinary dead board classified and counted");
            Check(s3.Redraws == 0 && s3.Shuffles >= 1 && s3.Cells.OrderBy(v => v).SequenceEqual(before), "ordinary dead board is reshuffled, coins unchanged");
            Check(en.AnyMove(s3), "reshuffled board has a move");
            Check(Rules.EnsureMove(s3, en) == Rules.NotDead && s3.DeadBoards == 1, "live board is left alone");
        }

        // --- MoveTrace ---------------------------------------------------------------------------------------
        /// <summary>Replays a trace onto the pre-move board; returns the board it describes (before any dead-board revive).</summary>
        static int[] ReplayTrace(int[] before, MoveTrace t, out string problem)
        {
            problem = null;
            var b = (int[])before.Clone();
            int phase = 0; // 0 streak, 1 remove, 2 place/bank, 3 fall, 4 spawn, 5 dead
            for (int i = 0; i < t.Events.Count; i++)
            {
                var e = t.Events[i];
                int p = e.Kind == MoveEventKind.Streak ? 0 : e.Kind == MoveEventKind.Remove ? 1
                      : (e.Kind == MoveEventKind.Place || e.Kind == MoveEventKind.Bank || e.Kind == MoveEventKind.TileClear
                         || e.Kind == MoveEventKind.CrateOpen) ? 2
                      : e.Kind == MoveEventKind.Fall ? 3 : e.Kind == MoveEventKind.Spawn ? 4
                      : e.Kind == MoveEventKind.GoalComplete ? 6 : 5;
                if (p < phase) { problem = "event " + i + " (" + e.Kind + ") out of order"; return b; }
                phase = p;
                switch (e.Kind)
                {
                    case MoveEventKind.Remove:
                        if (b[e.From] != e.Value) { problem = "remove value mismatch at " + e.From; return b; }
                        b[e.From] = 0; break;
                    case MoveEventKind.Place:
                        if (b[e.To] != 0) { problem = "place onto non-empty cell " + e.To; return b; }
                        b[e.To] = e.Value; break;
                    case MoveEventKind.Fall:
                        if (b[e.From] != e.Value || b[e.To] != 0 || e.To % before.Length < 0) { problem = "bad fall " + e; return b; }
                        b[e.To] = e.Value; b[e.From] = 0; break;
                    case MoveEventKind.Spawn:
                        if (b[e.To] != 0) { problem = "spawn onto non-empty cell " + e.To; return b; }
                        b[e.To] = e.Value; break;
                }
            }
            return b;
        }

        static void EventTrace()
        {
            // 1. Hand board, merge: the trace replays to the exact post-move board, in order.
            var cfg = Cfg(2, 4);
            var s = Rules.FromRows(cfg, new[] { new[] { 5, 1 }, new[] { 1, 1 }, new[] { 1, 1 }, new[] { 10, 1 } });
            s.RefillOverride = new ConstRefill(25);
            var en = new MoveEnumerator(cfg, s.Topo);
            var before = (int[])s.Cells.Clone();
            var trace = new MoveTrace();
            var path = P(s, (0, 1), (0, 2), (1, 2), (1, 1), (1, 0));
            var r = Rules.Apply(s, Rules.PathToMove(s, path), en, trace);
            Check(trace.Events.Count > 0 && trace.Events[0].Kind == MoveEventKind.Streak && trace.Events[0].Value == 1, "trace starts with the streak event");
            Check(trace.CountOf(MoveEventKind.Remove) == 5, "five Remove events");
            Check(trace.CountOf(MoveEventKind.Place) == 1 && trace.CountOf(MoveEventKind.Bank) == 0, "one Place, no Bank for a merge");
            var placeEv = trace.Events.First(e => e.Kind == MoveEventKind.Place);
            Check(placeEv.To == s.Topo.Index(1, 0) && placeEv.Value == 5, "Place is the last path cell with the sum");
            Check(trace.Events.Any(e => e.Kind == MoveEventKind.Fall && e.From == s.Topo.Index(1, 0) && e.To == s.Topo.Index(1, 2) && e.Value == 5),
                "placed coin's fall (1,0)->(1,2) recorded");
            Check(trace.Events.Any(e => e.Kind == MoveEventKind.Fall && e.From == s.Topo.Index(0, 0) && e.To == s.Topo.Index(0, 2)), "column 0: 5 fell (0,0)->(0,2)");
            Check(trace.CountOf(MoveEventKind.Spawn) == 4 && trace.Events.Where(e => e.Kind == MoveEventKind.Spawn).All(e => e.Value == 25), "four 25c spawns");
            var spawnCells = trace.Events.Where(e => e.Kind == MoveEventKind.Spawn).Select(e => e.To).ToArray();
            Check(spawnCells.SequenceEqual(new[] { s.Topo.Index(0, 1), s.Topo.Index(0, 0), s.Topo.Index(1, 1), s.Topo.Index(1, 0) }), "spawns: column by column, lowest first");
            var replay = ReplayTrace(before, trace, out string problem);
            Check(problem == null, "trace replays cleanly: " + problem);
            Check(replay.SequenceEqual(s.Cells) && trace.BoardAfter.SequenceEqual(s.Cells), "replayed board == state == BoardAfter");
            Check(trace.HotAfter == s.HotCell && trace.Result.Created == r.Created && trace.Result.Sum == r.Sum, "HotAfter / Result match");

            // 2. Bar on a streak (hot coin and streak set by hand): Bank event carries amount and streak, no Place.
            var rows3 = new[] { new[] { 25, 25, 1 }, new[] { 25, 25, 1 } };
            var sb = Rules.FromRows(Cfg(3, 2), rows3);
            sb.RefillOverride = new ConstRefill(1);
            sb.HotCell = 0; sb.Streak = 2; // pretend the previous two moves built this hot 25
            var beforeB = (int[])sb.Cells.Clone();
            var en3 = new MoveEnumerator(sb.Config, sb.Topo);
            var rb = Rules.Apply(sb, Rules.PathToMove(sb, new[] { 0, 1, 4, 3 }), en3, trace);
            var bank = trace.Events.Where(e => e.Kind == MoveEventKind.Bank).ToArray();
            Check(rb.Banked == 300 && bank.Length == 1 && bank[0].Value == 300 && bank[0].Streak == 3 && bank[0].From == -1, "bar on streak 3 (linear) -> one Bank event of 300 at streak 3");
            Check(trace.CountOf(MoveEventKind.Place) == 0 && trace.HotAfter == -1, "a bar places nothing and clears the hot coin");
            var replayB = ReplayTrace(beforeB, trace, out problem);
            Check(problem == null && replayB.SequenceEqual(sb.Cells), "bar trace replays to the state: " + problem);

            // 3. Trace on vs off: identical outcome and RNG stream on random play (default rules), and replay always matches
            //    the pre-revive board; DeadBoard event iff the result says so.
            var dcfg = new GameConfig { MaxChain = 6, Weights = WeightSet.Mid };
            var topo = new Topology(dcfg.Width, dcfg.Height, dcfg.Diagonal);
            var enD = new MoveEnumerator(dcfg, topo);
            var a = Rules.NewGame(dcfg, 2024, enD);
            var b = a.Clone();
            ulong pick = Rng.Seed(5);
            bool same = true, replayOk = true, deadOk = true, endOk = true;
            int deadSeen = 0;
            for (int t = 0; t < 300 && same; t++)
            {
                enD.Enumerate(a);
                var m = enD.Moves[Rng.NextInt(ref pick, enD.Count)];
                var pre = (int[])b.Cells.Clone();
                var ra = Rules.Apply(a, m, enD);
                var rt = Rules.Apply(b, m, enD, trace);
                same = a.Cells.SequenceEqual(b.Cells) && a.RngState == b.RngState && ra.Banked == rt.Banked && a.HotCell == b.HotCell && a.Streak == b.Streak;
                var rep = ReplayTrace(pre, trace, out problem);
                bool dead = trace.CountOf(MoveEventKind.DeadBoard) == 1;
                if (problem != null) replayOk = false;
                if (!dead && !rep.SequenceEqual(b.Cells)) replayOk = false;
                if (dead != rt.DeadBoard) deadOk = false;
                if (dead) deadSeen++;
                if (!trace.BoardAfter.SequenceEqual(b.Cells) || trace.HotAfter != b.HotCell) endOk = false;
            }
            Check(same, "300 random moves: trace on/off give identical states and RNG");
            Check(replayOk, "300 random moves: every trace replays (falls/spawns) to the post-move board");
            Check(deadOk, "DeadBoard event present iff MoveResult.DeadBoard");
            Check(endOk, "BoardAfter/HotAfter always equal the final state");
            Console.WriteLine("    dead boards seen in 300 traced moves: " + deadSeen);

            // 4. Dead board: the composition-dead case from DeadBoard() emits a DeadBoard event with the redraw kind.
            var cfg4 = Cfg(3, 2, Variant.Classic);
            var s4 = Rules.FromRows(cfg4, new[] { new[] { 5, 5, 25 }, new[] { 1, 25, 1 } });
            s4.RefillOverride = new SequenceRefill(new[] { 25, 1 });
            var r4 = Rules.Apply(s4, Rules.PathToMove(s4, new[] { 0, 1 }), new MoveEnumerator(cfg4, s4.Topo), trace);
            var dev = trace.Events.Last();
            Check(r4.CompositionDead && dev.Kind == MoveEventKind.DeadBoard && dev.Value == Rules.CompositionDead, "composition-dead revive is the last event, kind CompositionDead");
            Check(trace.BoardAfter.SequenceEqual(s4.Cells), "BoardAfter holds the redrawn board");
        }

        // --- new rule switches -------------------------------------------------------------------------------
        static void MaxChainSwitch()
        {
            var rows = new[] { Enumerable.Repeat(1, 7).ToArray(), Enumerable.Repeat(1, 7).ToArray() };
            foreach (int cap in new[] { 4, 5, 6, 8, 10 })
            {
                var cfg = new GameConfig { Width = 7, Height = 2, Variant = Variant.Classic, MaxChain = cap };
                var s = Rules.FromRows(cfg, rows);
                Check(Rules.ValidatePath(s, Enumerable.Range(0, Math.Min(cap, 5)).ToArray(), out _, out _) == (cap >= 5), $"cap {cap}: five pennies valid iff cap >= 5");
                if (cap < 10) Check(!Rules.ValidatePath(s, new[] { 0, 1, 2, 3, 4, 5, 6, 13, 12, 11 }, out _, out _), $"cap {cap}: 10-coin path rejected");
            }
            var cu = new GameConfig { Width = 7, Height = 2, Variant = Variant.Classic, MaxChain = GameConfig.UnlimitedChain };
            var su = Rules.FromRows(cu, rows);
            var ten = new[] { 0, 1, 2, 3, 4, 5, 6, 13, 12, 11 };
            Check(Rules.ValidatePath(su, ten, out int sm, out _) && sm == 10, "unlimited: ten pennies = 10 is valid");
            Check(!new GameConfig { MaxChain = 10 }.UnlimitedChains && cu.UnlimitedChains && cu.EffectiveMaxChain == 14, "unlimited => effective cap = cell count");
            // cap 4: pennies can never be combined (4 pennies < 5) -> a penny-only board is composition-dead
            var c4 = new GameConfig { Width = 3, Height = 3, Variant = Variant.Classic, MaxChain = 4 };
            Check(!Rules.CompositionAllowsMove(c4, Enumerable.Repeat(1, 9).ToArray()), "cap 4: pennies only => composition-dead");
            Check(Rules.CompositionAllowsMove(new GameConfig { Width = 3, Height = 3, MaxChain = 5 }, Enumerable.Repeat(1, 9).ToArray()), "cap 5: pennies only => alive");

            // enumerator vs brute force for every cap, both bar rules
            int boards = 0;
            foreach (int cap in new[] { 4, 5, 6, 8, 0 })
            foreach (var bar in new[] { BarRule.AnySum, BarRule.FourQuarters })
            foreach (var w in new[] { WeightSet.PennyHeavy, WeightSet.Rich })
            {
                var cfg = new GameConfig { Width = 4, Height = 4, Variant = Variant.Classic, MaxChain = cap, Bar = bar, Weights = w };
                var topo = new Topology(4, 4, false);
                var en = new MoveEnumerator(cfg, topo) { SampleLongPaths = false };
                for (int seed = 0; seed < 4; seed++)
                {
                    var s = Rules.NewGame(cfg, (ulong)(seed * 104729 + cap * 31 + 5), en);
                    var bf = BruteForce(s);
                    int n = en.Enumerate(s);
                    var got = new HashSet<(ulong, int)>();
                    for (int i = 0; i < n; i++) got.Add((en.Moves[i].Mask, en.Moves[i].Place));
                    bool same = got.SetEquals(bf) && n == got.Count && !en.CapHit;
                    if (!same) Console.WriteLine($"    mismatch {cfg} seed {seed}: enum {n} brute {bf.Count}");
                    Check(same, $"cap {cap} {bar}: enumerator == brute force");
                    Check(en.AnyMove(s) == (bf.Count > 0), "AnyMove agrees");
                    Check(en.AnyDollar(s) == bf.Any(x => x.Item2 == -1), "AnyDollar agrees");
                    if (cap == 0)
                    {
                        // sampled mode: all moves of <= ExactLen coins exactly, every sampled long move valid, deterministic
                        var sm2 = new MoveEnumerator(cfg, topo) { SampleLongPaths = true, ExactLen = 3, WalksPerCell = 8 };
                        int k = sm2.Enumerate(s);
                        var gs = new HashSet<(ulong, int)>();
                        for (int i = 0; i < k; i++) gs.Add((sm2.Moves[i].Mask, sm2.Moves[i].Place));
                        var shortBf = new HashSet<(ulong, int)>(bf.Where(x => Rules.PopCount(x.Item1) <= 3));
                        Check(gs.IsSubsetOf(bf) && shortBf.IsSubsetOf(gs), "sampled list: exact short moves + valid long moves only");
                        var first = sm2.Moves.Take(k).Select(x => (x.Mask, x.Place)).ToArray();
                        var other = new MoveEnumerator(cfg, topo) { SampleLongPaths = true, ExactLen = 3, WalksPerCell = 8 };
                        int k2 = other.Enumerate(s.Clone());
                        Check(k2 == k && other.Moves.Take(k2).Select(x => (x.Mask, x.Place)).SequenceEqual(first), "sampled list deterministic (fresh enumerator, cloned board)");
                    }
                    boards++;
                }
            }
            Console.WriteLine($"    compared {boards} boards");
        }

        static void FourQuartersRule()
        {
            var cfg = new GameConfig { Width = 5, Height = 3, Variant = Variant.Classic, Bar = BarRule.FourQuarters };
            var s = Rules.FromRows(cfg, new[]
            {
                new[] { 25, 25, 25, 25, 1 },
                new[] { 10, 10, 10, 10, 10 },
                new[] { 10, 10, 10, 10, 10 },
            });
            Check(Rules.ValidatePath(s, new[] { 0, 1, 2, 3 }, out int sm, out _) && sm == 100, "4Q: four 25s are a bar");
            Check(!Rules.ValidatePath(s, new[] { 5, 6, 7, 8, 9, 14, 13, 12, 11, 10 }, out sm, out string why) && sm == 100, "4Q: ten 10s rejected (" + why + ")");
            Check(!Rules.ValidatePath(s, new[] { 2, 3, 8, 7, 6, 5, 10 }, out sm, out _) && sm == 100, "4Q: 25+25+5x10 = 100 rejected");
            var sa = Rules.FromRows(new GameConfig { Width = 5, Height = 3, Variant = Variant.Classic }, new[]
            {
                new[] { 25, 25, 25, 25, 1 },
                new[] { 10, 10, 10, 10, 10 },
                new[] { 10, 10, 10, 10, 10 },
            });
            Check(Rules.ValidatePath(sa, new[] { 5, 6, 7, 8, 9, 14, 13, 12, 11, 10 }, out sm, out _) && sm == 100, "AnySum: ten 10s are a bar");
            var en = new MoveEnumerator(cfg, s.Topo);
            Check(en.AnyDollar(s), "4Q: AnyDollar sees the quarters");
            int n = en.Enumerate(s);
            int bars = Enumerable.Range(0, n).Count(i => en.Moves[i].Sum == 100);
            Check(bars == 1, "4Q: exactly one bar (the quarter row), got " + bars);
            var s2 = Rules.FromRows(cfg, new[]
            {
                new[] { 25, 1, 25, 1, 1 },
                new[] { 10, 10, 10, 10, 10 },
                new[] { 10, 10, 10, 10, 10 },
            });
            Check(!en.AnyDollar(s2), "4Q: no bar without four connected 25s (although 10x10 = 100 exists)");
            // dimes with no nickels: 10s + four 1s cannot reach 5, 10 (needs 2+ coins: 10+? no), 25 (10+10+5) or a 4Q bar
            var dimes = Enumerable.Repeat(10, 11).Concat(new[] { 1, 1, 1, 1 }).ToArray();
            Check(!Rules.CompositionAllowsMove(cfg, dimes), "4Q: dimes + four pennies => composition-dead");
            Check(Rules.CompositionAllowsMove(new GameConfig { Variant = Variant.Classic }, dimes), "AnySum cap 10: ten dimes => alive");
            Check(!Rules.CompositionAllowsMove(new GameConfig { Variant = Variant.Classic, MaxChain = 8 }, dimes), "AnySum cap 8: dimes + four pennies => dead");
            // apply: four quarters bank 100 under A
            s.RefillOverride = new ConstRefill(1);
            var r = Play(s, new[] { 0, 1, 2, 3 }, en);
            Check(r.Banked == 100 && r.Sum == 100, "4Q: quarter bar banks 100");
        }

        static void StreakPayouts()
        {
            var lin = new GameConfig { Payout = StreakPayout.Linear };
            var tri = new GameConfig { Payout = StreakPayout.Triangular };
            var dbl = new GameConfig { Payout = StreakPayout.Doubling };
            Check(Enumerable.Range(1, 4).Select(lin.StreakMultiplier).SequenceEqual(new[] { 1, 2, 3, 4 }), "linear 1,2,3,4");
            Check(Enumerable.Range(1, 4).Select(tri.StreakMultiplier).SequenceEqual(new[] { 1, 3, 6, 10 }), "triangular 1,3,6,10");
            Check(Enumerable.Range(1, 4).Select(dbl.StreakMultiplier).SequenceEqual(new[] { 1, 2, 4, 8 }), "doubling 1,2,4,8");
            Check(new GameConfig { Variant = Variant.Classic, Payout = StreakPayout.Doubling }.StreakMultiplier(3) == 1, "variant A ignores the payout schedule");
            // worked board 2 (streak 3 bar) under each schedule: 300 / 600 / 400
            foreach (var (pay, expect) in new[] { (StreakPayout.Linear, 300), (StreakPayout.Triangular, 600), (StreakPayout.Doubling, 400) })
            {
                var cfg = new GameConfig { Width = 4, Height = 3, Payout = pay };
                var s = Rules.FromRows(cfg, new[] { new[] { 1, 1, 10, 5 }, new[] { 1, 1, 10, 25 }, new[] { 1, 25, 25, 25 } });
                s.RefillOverride = new ConstRefill(1);
                var en = new MoveEnumerator(cfg, s.Topo);
                Play(s, P(s, (0, 2), (0, 1), (0, 0), (1, 0), (1, 1)), en);
                Play(s, P(s, (2, 0), (2, 1), (1, 1)), en);
                var path = P(s, (1, 1), (1, 2), (2, 2), (3, 2));
                var m = Rules.PathToMove(s, path);
                Check(Rules.ImmediateBank(s, m) == expect, $"{pay}: ImmediateBank of the streak-3 bar = {expect}");
                var r = Rules.Apply(s, m, en);
                Check(r.Streak == 3 && r.Banked == expect && s.Banked == expect, $"{pay}: streak-3 bar banks {expect} (got {r.Banked})");
            }
            // the longest possible streak: 5 -> 10 -> 25 -> four-quarter bar (streak 4) under FourQuarters
            foreach (var (pay, expect) in new[] { (StreakPayout.Linear, 400), (StreakPayout.Triangular, 1000), (StreakPayout.Doubling, 800) })
            {
                var c4 = new GameConfig { Width = 10, Height = 2, Payout = pay, Bar = BarRule.FourQuarters };
                var s4 = Rules.FromRows(c4, new[]
                {
                    new[] { 1, 1, 1, 1, 1, 5, 10, 1, 1, 1 },
                    new[] { 1, 1, 1, 1, 1, 1, 5, 25, 25, 25 },
                });
                s4.RefillOverride = new ConstRefill(1);
                var e4 = new MoveEnumerator(c4, s4.Topo);
                var a = Play(s4, new[] { 0, 1, 2, 3, 4 }, e4);   // five pennies -> 5 on cell 4
                var b = Play(s4, new[] { 4, 5 }, e4);            // hot 5 + 5 -> 10 on cell 5
                var c = Play(s4, new[] { 5, 6, 16 }, e4);        // hot 10 + 10 + 5 -> 25 on cell 16
                var d = Play(s4, new[] { 16, 17, 18, 19 }, e4);  // hot 25 + three 25s -> bar
                Check(a.Streak == 1 && b.Streak == 2 && c.Streak == 3 && d.Streak == 4, $"{pay}: streaks 1,2,3,4");
                Check(d.Sum == 100 && d.Banked == expect && s4.Banked == expect, $"{pay}: streak-4 quarter bar banks {expect} (got {d.Banked})");
            }
        }

        static void PennyHeavyWeights()
        {
            var cfg = new GameConfig { Weights = WeightSet.PennyHeavy };
            Check(cfg.RefillWeights().SequenceEqual(new[] { 55, 30, 12, 3 }), "penny-heavy = 55/30/12/3");
            var s = Rules.NewGame(cfg, 3);
            var counts = new Dictionary<int, int>();
            for (int i = 0; i < 100000; i++) { int v = Rules.DrawWeighted(s); counts[v] = counts.TryGetValue(v, out int x) ? x + 1 : 1; }
            Check(Math.Abs(counts[1] / 100000.0 - 0.55) < 0.01 && Math.Abs(counts[10] / 100000.0 - 0.12) < 0.01 && Math.Abs(counts[25] / 100000.0 - 0.03) < 0.005, "penny-heavy draws ~55/30/12/3");
            Check(Math.Abs(cfg.ExpectedRefillValue() - (55 + 150 + 120 + 75) / 100.0) < 1e-9, "penny-heavy E[refill] = 4.0");
        }

        sealed class SequenceRefill : IRefillSource
        {
            readonly int[] seq; int i;
            public SequenceRefill(int[] s) { seq = s; }
            public int NextCoin(GameState s, int cell) { return seq[i++ % seq.Length]; }
        }
    }
}
