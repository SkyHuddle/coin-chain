using System;
using System.Collections.Generic;
using System.Linq;
using CoinChain.Core;

namespace CoinChain.Sim
{
    /// <summary>Self-tests for the level layer: holes, crates, tiles, per-column refill, goals, LevelGame, JSON.</summary>
    public static partial class SelfTests
    {
        static void RunLevelSections()
        {
            Section("level: holes (topology, gravity, refill, paths, enumerator)", HolesTests);
            Section("level: crates (blocked, no fall, open on adjacency, events)", CrateTests);
            Section("level: deposit tiles (clear on merge, not on bar, events)", TileTests);
            Section("level: per-column refill streams", ColumnRefillTests);
            Section("level: counters, clone, look-ahead", LevelCounterTests);
            Section("level: shaped dead board revive", ShapedDeadBoardTests);
            Section("level: goals + LevelGame win/lose/stars", LevelGameTests);
            Section("level: JSON round trip", JsonTests);
        }

        static ulong Holes(int w, params (int col, int row)[] cells)
        {
            ulong m = 0;
            foreach (var c in cells) m |= 1UL << (c.row * w + c.col);
            return m;
        }

        static void HolesTests()
        {
            // 3x4 board, hole at (1,1) and (1,2): column 1 has cells rows 0 and 3 only.
            var cfg = new GameConfig { Width = 3, Height = 4, HoleMask = Holes(3, (1, 1), (1, 2)) };
            var topo = Topology.For(cfg);
            int h11 = topo.Index(1, 1);
            Check(topo.IsHole(h11) && topo.NbrStart[h11 + 1] - topo.NbrStart[h11] == 0, "hole has no neighbours");
            bool nobodyNeighboursHole = true;
            for (int k = 0; k < topo.Nbr.Length; k++) if (topo.IsHole(topo.Nbr[k])) nobodyNeighboursHole = false;
            Check(nobodyNeighboursHole, "no cell lists a hole as neighbour");
            Check(!topo.Adjacent(topo.Index(0, 1), h11) && topo.Adjacent(topo.Index(0, 1), topo.Index(0, 2)), "Adjacent excludes holes");
            Check(topo.CellCount == 10 && topo.ColumnCells[1].SequenceEqual(new[] { topo.Index(1, 3), topo.Index(1, 0) }), "column cells skip holes, bottom-up");

            var s = Rules.FromRows(cfg, new[] { new[] { 1, 10, 1 }, new[] { 1, 99, 1 }, new[] { 1, 99, 1 }, new[] { 5, 5, 1 } });
            Check(s.Cells[h11] == 0 && s.Cells[topo.Index(1, 2)] == 0, "FromRows forces holes to 0");
            int sum; string why;
            Check(!Rules.ValidatePath(s, new[] { topo.Index(1, 0), h11 }, out sum, out why), "path through a hole is invalid");
            // 5+5 at the bottom: (0,3),(1,3) -> 10 placed on (1,3). Column 1: the 10 at (1,0) stays above the placed 10? No:
            // (1,3) receives the merged coin, so column 1 has coins at rows 0 and 3 -> nothing falls.
            s.RefillOverride = new ConstRefill(25);
            var en = new MoveEnumerator(cfg, topo);
            var trace = new MoveTrace();
            var before = (int[])s.Cells.Clone();
            Rules.Apply(s, Rules.PathToMove(s, new[] { topo.Index(0, 3), topo.Index(1, 3) }), en, trace);
            Check(s.Cells[topo.Index(1, 3)] == 10 && s.Cells[topo.Index(1, 0)] == 10, "column 1 unchanged after merge onto its bottom cell");
            Check(s.Cells[h11] == 0 && s.Cells[topo.Index(1, 2)] == 0, "holes stay empty");
            // Now remove the bottom 10 of column 1 together with (0,3)... use (1,3)=10 + (2,3)=1? not a target. Instead build a
            // board where a coin must fall past the holes.
            var s2 = Rules.FromRows(cfg, new[] { new[] { 1, 25, 1 }, new[] { 1, 0, 1 }, new[] { 1, 0, 1 }, new[] { 1, 4, 1 } });
            s2.Cells[topo.Index(1, 3)] = 1;
            s2.Cells[topo.Index(0, 3)] = 4; // 4+1 = 5 placed on (1,3)? place = last cell; use path (1,3)->(0,3): 5 lands on (0,3)
            s2.RefillOverride = new ConstRefill(1);
            var pre = (int[])s2.Cells.Clone();
            Rules.Apply(s2, Rules.PathToMove(s2, new[] { topo.Index(1, 3), topo.Index(0, 3) }), new MoveEnumerator(cfg, topo), trace);
            Check(s2.Cells[topo.Index(1, 3)] == 25, "25 fell straight past two holes to the bottom");
            Check(trace.Events.Any(e => e.Kind == MoveEventKind.Fall && e.From == topo.Index(1, 0) && e.To == topo.Index(1, 3)), "Fall event jumps the holes");
            Check(s2.Cells[topo.Index(1, 0)] == 1 && s2.Cells[h11] == 0, "refill fills (1,0), never a hole");
            var rep = ReplayTrace(pre, trace, out string problem);
            Check(problem == null && rep.SequenceEqual(s2.Cells), "holed-board trace replays: " + problem);

            // enumerator == brute force on random holed boards
            int boards = 0;
            ulong rng = Rng.Seed(77);
            for (int b = 0; b < 30; b++)
            {
                var c2 = new GameConfig { Width = 5, Height = 5, MaxChain = 6 };
                ulong mask = 0;
                for (int i = 0; i < 25; i++) if (Rng.NextInt(ref rng, 5) == 0) mask |= 1UL << i;
                c2.HoleMask = mask;
                var t2 = Topology.For(c2);
                var e2 = new MoveEnumerator(c2, t2);
                var st = Rules.NewGame(c2, (ulong)b + 100, e2);
                bool holesEmpty = true;
                for (int i = 0; i < 25; i++) if (t2.IsHole(i) && st.Cells[i] != 0) holesEmpty = false;
                Check(holesEmpty, "NewGame leaves holes empty");
                var bf = BruteForce(st);
                int n = e2.Enumerate(st);
                var got = new HashSet<(ulong, int)>();
                for (int i = 0; i < n; i++) got.Add((e2.Moves[i].Mask, e2.Moves[i].Place));
                Check(got.SetEquals(bf), "holed board: enumerator == brute force");
                boards++;
            }
            Console.WriteLine($"    compared {boards} holed boards");
        }

        static void CrateTests()
        {
            // 3x3:  5  5  1
            //       5c 1  1
            //       5  1  1     crate at (0,1)
            var cfg = new GameConfig { Width = 3, Height = 3 };
            var s = Rules.FromRows(cfg, new[] { new[] { 5, 5, 1 }, new[] { 5, 1, 1 }, new[] { 5, 1, 1 } });
            var topo = s.Topo;
            int crate = topo.Index(0, 1);
            s.CrateMask = 1UL << crate;
            var en = new MoveEnumerator(cfg, topo);
            int n = en.Enumerate(s);
            bool none = true;
            for (int i = 0; i < n; i++) if (en.Moves[i].Contains(crate)) none = false;
            Check(none && n > 0, "no enumerated move uses a crated coin");
            Check(!Rules.ValidatePath(s, new[] { topo.Index(0, 0), crate }, out _, out string why) && why.Contains("crated"), "ValidatePath rejects crated coin");
            var bf = BruteForce(s);
            var got = new HashSet<(ulong, int)>();
            for (int i = 0; i < n; i++) got.Add((en.Moves[i].Mask, en.Moves[i].Place));
            Check(got.SetEquals(bf), "crated board: enumerator == brute force");

            // Opening: column 0 = 25 / 10c / 5. Path (1,2),(2,2),(2,1),(1,1),(1,0) = five pennies -> 5 on (1,0);
            // (1,1) is orthogonally adjacent to the crate (0,1) -> it opens.
            var trace = new MoveTrace();
            var s3 = Rules.FromRows(cfg, new[] { new[] { 25, 1, 1 }, new[] { 10, 1, 1 }, new[] { 5, 1, 1 } });
            s3.CrateMask = 1UL << topo.Index(0, 1);
            s3.RefillOverride = new ConstRefill(10);
            var pre = (int[])s3.Cells.Clone();
            var path = new[] { topo.Index(1, 2), topo.Index(2, 2), topo.Index(2, 1), topo.Index(1, 1), topo.Index(1, 0) };
            var r = Rules.Apply(s3, Rules.PathToMove(s3, path), new MoveEnumerator(cfg, topo), trace);
            Check(r.CratesOpened == 1 && s3.CrateMask == 0 && s3.CratesOpened == 1, "crate opened by an orthogonally adjacent path cell");
            var ev = trace.Events.Where(e => e.Kind == MoveEventKind.CrateOpen).ToArray();
            Check(ev.Length == 1 && ev[0].From == topo.Index(0, 1) && ev[0].Value == 10, "CrateOpen event (cell, value)");
            int iOpen = trace.Events.FindIndex(e => e.Kind == MoveEventKind.CrateOpen);
            int iPlace = trace.Events.FindIndex(e => e.Kind == MoveEventKind.Place);
            int iFall = trace.Events.FindIndex(e => e.Kind == MoveEventKind.Fall);
            Check(iOpen > iPlace && (iFall < 0 || iOpen < iFall), "CrateOpen after Place, before Fall");
            rep(pre, trace, s3);

            // No fall: crate at (0,1) in a 3x4 board; the cell two below it is emptied by a path that does not touch it.
            var cfg5 = new GameConfig { Width = 3, Height = 4 };
            var s5 = Rules.FromRows(cfg5, new[] { new[] { 25, 1, 1 }, new[] { 10, 1, 1 }, new[] { 1, 1, 1 }, new[] { 4, 1, 1 } });
            var t5 = s5.Topo;
            s5.CrateMask = 1UL << t5.Index(0, 1);
            s5.RefillOverride = new ConstRefill(5);
            pre = (int[])s5.Cells.Clone();
            // path (0,3)=4,(1,3)=1 -> 5 on (1,3). (0,3) is not adjacent to (0,1). (0,2)=1 above (0,3) falls to (0,3);
            // the crate at (0,1) stays, so (0,2) is refilled from the stream (new coins drop past crates).
            var r5 = Rules.Apply(s5, Rules.PathToMove(s5, new[] { t5.Index(0, 3), t5.Index(1, 3) }), new MoveEnumerator(cfg5, t5), trace);
            Check(r5.CratesOpened == 0 && s5.IsCrate(t5.Index(0, 1)) && s5.Cells[t5.Index(0, 1)] == 10, "crate not touched stays closed, in place");
            Check(s5.Cells[t5.Index(0, 0)] == 25, "coin above the crate rests on it (did not fall)");
            Check(s5.Cells[t5.Index(0, 3)] == 1 && s5.Cells[t5.Index(0, 2)] == 5, "coin below the crate fell; gap under the crate refilled");
            rep(pre, trace, s5);
        }

        static void rep(int[] pre, MoveTrace trace, GameState s)
        {
            var b = ReplayTrace(pre, trace, out string problem);
            Check(problem == null && b.SequenceEqual(s.Cells), "trace replays: " + problem);
        }

        static void TileTests()
        {
            var cfg = new GameConfig { Width = 3, Height = 3 };
            var s = Rules.FromRows(cfg, new[] { new[] { 5, 5, 1 }, new[] { 25, 25, 1 }, new[] { 25, 25, 1 } });
            var topo = s.Topo;
            int t1 = topo.Index(1, 0), t2 = topo.Index(0, 2);
            s.TileMask = (1UL << t1) | (1UL << t2);
            s.RefillOverride = new ConstRefill(1);
            var trace = new MoveTrace();
            var en = new MoveEnumerator(cfg, topo);
            var pre = (int[])s.Cells.Clone();
            // 5+5 -> 10 placed on (1,0), a tile
            var r = Rules.Apply(s, Rules.PathToMove(s, new[] { topo.Index(0, 0), t1 }), en, trace);
            Check(r.TileCleared && !s.IsTile(t1) && s.TilesCleared == 1 && s.IsTile(t2), "merge onto a tile clears it (and only it)");
            var tev = trace.Events.Where(e => e.Kind == MoveEventKind.TileClear).ToArray();
            Check(tev.Length == 1 && tev[0].To == t1 && tev[0].Value == 10, "TileClear event (cell, coin)");
            Check(trace.Events.FindIndex(e => e.Kind == MoveEventKind.TileClear) == trace.Events.FindIndex(e => e.Kind == MoveEventKind.Place) + 1, "TileClear right after Place");
            rep(pre, trace, s);
            // a bar over the other tile does not clear it
            var s2 = Rules.FromRows(cfg, new[] { new[] { 1, 1, 1 }, new[] { 25, 25, 1 }, new[] { 25, 25, 1 } });
            s2.TileMask = 1UL << t2;
            s2.RefillOverride = new ConstRefill(1);
            var r2 = Rules.Apply(s2, Rules.PathToMove(s2, new[] { topo.Index(0, 1), topo.Index(1, 1), topo.Index(1, 2), t2 }), en, trace);
            Check(r2.Banked == 100 && !r2.TileCleared && s2.IsTile(t2) && s2.TilesCleared == 0, "a bar over a tile does not clear it");
            Check(s.Config.Variant == Variant.Compound && s.VaultMask == 0 && s.VaultBonusBanked == 0, "level tiles are independent of variant-B vaults");
        }

        static LevelDefinition TestLevel(string[] board, int w, int h, params LevelGoal[] goals)
        {
            var d = new LevelDefinition { Id = 900, Room = 1, Number = 1, Width = w, Height = h, Board = board, Seed = 1234, MoveLimit = 10, Star2 = 2, Star3 = 4 };
            d.Goals = goals;
            return d;
        }

        static void ColumnRefillTests()
        {
            var def = TestLevel(new[] { "1 5 10 1 5", "5 1 1 10 1", "10 5 1 5 1", "1 1 25 1 10", "5 10 1 5 25" }, 5, 5, LevelGoal.Bank(1000));
            // Two different random move orders: the coins entering each column must be the same sequence.
            var seqs = new List<List<int>[]>();
            for (int run = 0; run < 2; run++)
            {
                var g = new LevelGame(def, 0);
                var per = new List<int>[5];
                for (int c = 0; c < 5; c++) per[c] = new List<int>();
                var trace = new MoveTrace();
                ulong pick = Rng.Seed((ulong)run * 31 + 7);
                for (int t = 0; t < 25; t++)
                {
                    int n = g.Enumerator.Enumerate(g.State);
                    g.Play(g.Enumerator.Moves[Rng.NextInt(ref pick, n)], trace);
                    if (g.DeadBoardEvents > 0) break;
                    foreach (var e in trace.Events) if (e.Kind == MoveEventKind.Spawn) per[e.To % 5].Add(e.Value);
                }
                seqs.Add(per);
            }
            bool same = true; int compared = 0;
            for (int c = 0; c < 5; c++)
            {
                int k = Math.Min(seqs[0][c].Count, seqs[1][c].Count);
                compared += k;
                for (int i = 0; i < k; i++) if (seqs[0][c][i] != seqs[1][c][i]) same = false;
            }
            Check(same && compared > 20, "per-column refill: same coin sequence per column across different move orders (" + compared + " compared)");
            // Different columns get different streams.
            var g2 = new LevelGame(def, 0);
            var a = g2.State.ColumnRng;
            Check(a.Distinct().Count() == a.Length, "each column has its own stream");
            // The single-stream default is untouched for Endless.
            var e1 = Rules.NewGame(new GameConfig(), 5);
            Check(e1.ColumnRng == null, "Endless keeps the single-stream refill (ColumnRng null)");
            // Unity deserialises null arrays as empty: an empty CustomWeights must mean "use the weight set".
            var cEmpty = new GameConfig { CustomWeights = new int[0] };
            cEmpty.Validate();
            Check(Rules.NewGame(cEmpty, 5).Cells.SequenceEqual(e1.Cells) && cEmpty.RefillWeights().Length == 4, "empty CustomWeights == default weights");
        }

        static void LevelCounterTests()
        {
            var cfg = new GameConfig { Width = 3, Height = 3 };
            var s = Rules.FromRows(cfg, new[] { new[] { 10, 10, 5 }, new[] { 1, 25, 25 }, new[] { 1, 25, 1 } });
            s.RefillOverride = new ConstRefill(1);
            var en = new MoveEnumerator(cfg, s.Topo);
            // 10+10+5 -> 25 on (2,0) (falls? (2,1)=1 below, no) ; then 25(hot)+... make the bar: hot (2,0)? keep simple:
            Rules.Apply(s, Rules.PathToMove(s, new[] { 0, 1, 2 }), en);
            Check(s.CoinsMade(25) == 1 && s.CoinsMade(10) == 0 && s.Made[2] == 1, "Made counts a 25");
            // bar with the hot 25 at (2,0)?? (2,0) neighbours (1,0)=1 refill... use 25s at (0,1),(1,1),(0,2) + hot
            int hot = s.HotCell;
            var path = new List<int> { hot };
            // find a 100 path including the hot coin
            int n = en.Enumerate(s);
            Move bar = default(Move); bool found = false;
            for (int i = 0; i < n; i++) if (en.Moves[i].Sum == 100 && en.Moves[i].Contains(hot)) { bar = en.Moves[i]; found = true; break; }
            if (found)
            {
                Rules.Apply(s, bar, en);
                Check(s.BarsByStreak[2] == 1 && s.BarsAtLeast(2) == 1 && s.BarsAtLeast(3) == 0 && s.Banked == 200, "streak-2 bar counted at streak 2 (200c)");
            }
            else Note("no hot bar on the counter test board");

            // Clone / CopyFrom carry the new fields; look-ahead never touches column streams.
            var def = TestLevel(new[] { "1 5 10 1", "5c 1 1 10t", "10 5 1 5", "1 1 25 1" }, 4, 4, LevelGoal.Bank(300));
            var g = new LevelGame(def, 0);
            var c = g.State.Clone();
            Check(c.CrateMask == g.State.CrateMask && c.TileMask == g.State.TileMask && c.ColumnRng.SequenceEqual(g.State.ColumnRng)
                  && !ReferenceEquals(c.ColumnRng, g.State.ColumnRng), "Clone copies crates, tiles, column streams (own array)");
            var look = g.State.Clone();
            look.Lookahead = true;
            var colsBefore = (ulong[])look.ColumnRng.Clone();
            ulong main = look.RngState;
            g.Enumerator.Enumerate(look);
            Rules.Apply(look, g.Enumerator.Moves[0]);
            Check(look.ColumnRng.SequenceEqual(colsBefore) && look.RngState == main, "look-ahead consumes no refill stream");
            Check(look.Cells.Any(v => v == GameState.Unknown), "look-ahead refills are Unknown");
        }

        static void ShapedDeadBoardTests()
        {
            // 3x3 with a hole in the centre and a crate: a dead board revives by shuffling only free cells.
            var cfg = new GameConfig { Width = 3, Height = 3, HoleMask = Holes(3, (1, 1)), Variant = Variant.Classic };
            var s = Rules.FromRows(cfg, new[] { new[] { 25, 1, 25 }, new[] { 1, 0, 1 }, new[] { 25, 10, 25 } }, 9);
            s.CrateMask = 1UL << s.Topo.Index(1, 2); // crated 10
            var en = new MoveEnumerator(cfg, s.Topo);
            Check(!en.AnyMove(s), "shaped board is dead");
            int kind = Rules.EnsureMove(s, en);
            Check(kind != Rules.NotDead && en.AnyMove(s), "revived (" + (kind == Rules.OrdinaryDead ? "shuffle" : "redraw") + ")");
            Check(s.Cells[s.Topo.Index(1, 1)] == 0 && s.IsCrate(s.Topo.Index(1, 2)) && s.Cells[s.Topo.Index(1, 2)] == 10, "hole stays empty, crate stays in place");
            // Determinism: same start -> same revive.
            var s2 = Rules.FromRows(cfg, new[] { new[] { 25, 1, 25 }, new[] { 1, 0, 1 }, new[] { 25, 10, 25 } }, 9);
            s2.CrateMask = 1UL << s2.Topo.Index(1, 2);
            Rules.EnsureMove(s2, en);
            Check(s2.Cells.SequenceEqual(s.Cells), "shaped revive is deterministic");
        }

        static void LevelGameTests()
        {
            // 4x4: make 2 fives. Pennies + a few nickels, limit 6, stars 3 at >=4 left, 2 at >=2 left.
            var def = new LevelDefinition
            {
                Id = 1, Room = 1, Number = 1, Width = 4, Height = 4, Seed = 99, MoveLimit = 6, Star2 = 2, Star3 = 4,
                Board = new[] { "1 1 1 1", "1 1 1 1", "1 1 1 1", "1 5 1 1" },
                Weights = new[] { 100, 0, 0, 0 },
                Goals = new[] { LevelGoal.Make(5, 2) }
            };
            var g = LevelGame.Start(def);
            Check(g.Status == LevelStatus.Playing && g.MovesLeft == 6 && g.GoalCount == 1, "level starts");
            var p0 = g.Progress(0);
            Check(p0.Current == 0 && p0.Target == 2 && !p0.Done && p0.Label == "Make 2 x 5c", "initial progress 0/2");
            var trace = new MoveTrace();
            // five pennies along the top row + (3,1): 1+1+1+1+1 = 5
            bool ok = g.TryPlayPath(new[] { 0, 1, 2, 3, 7 }, trace, out MoveResult r1, out string why);
            Check(ok && r1.Created == 5 && g.Progress(0).Current == 1 && g.Status == LevelStatus.Playing, "first 5 made: 1/2 " + why);
            Check(!g.TryPlayPath(new[] { 0, 4 }, trace, out _, out why), "illegal path refused (1+1)");
            // find any move making a 5
            int n = g.Enumerator.Enumerate(g.State);
            int pick = -1;
            for (int i = 0; i < n; i++) if (g.Enumerator.Moves[i].Sum == 5) { pick = i; break; }
            Check(pick >= 0, "a 5 is available");
            g.Play(g.Enumerator.Moves[pick], trace);
            Check(g.Status == LevelStatus.Won && g.Stars == 3 && g.MovesLeft == 4, "won in 2 moves with 4 left -> 3 stars");
            Check(trace.Events.Last().Kind == MoveEventKind.GoalComplete && trace.Events.Last().From == 0, "GoalComplete event appended");
            Check(!g.TryPlayPath(new[] { 0, 1 }, trace, out _, out why) && why == "level is over", "no moves after the end");
            Check(def.StarsFor(3) == 2 && def.StarsFor(1) == 1 && def.StarsFor(4) == 3, "star thresholds");

            // Lose: impossible goal within 2 moves.
            var def2 = new LevelDefinition
            {
                Id = 2, Width = 4, Height = 4, Seed = 5, MoveLimit = 2, Star2 = 1, Star3 = 1,
                Board = new[] { "1 1 1 1", "1 1 1 1", "1 1 1 1", "1 1 1 1" },
                Weights = new[] { 100, 0, 0, 0 },
                Goals = new[] { LevelGoal.Bank(300) }
            };
            var g2 = LevelGame.Start(def2);
            for (int t = 0; t < 2; t++) { g2.Enumerator.Enumerate(g2.State); g2.Play(g2.Enumerator.Moves[0]); }
            Check(g2.Status == LevelStatus.Lost && g2.Stars == 0, "limit reached without the goal -> Lost");

            // Two goals + tiles + crates on a shaped board: goals evaluated, Done flags right.
            var def3 = new LevelDefinition
            {
                Id = 3, Width = 4, Height = 4, Seed = 7, MoveLimit = 20, Star2 = 2, Star3 = 5,
                Board = new[] { "1 1 1 5", "1 # 1 5t", "1 5c 1 1", "5 1 1 1" },
                Goals = new[] { LevelGoal.Tiles(), LevelGoal.Crates() }
            };
            var g3 = LevelGame.Start(def3);
            Check(g3.InitialTiles == 1 && g3.InitialCrates == 1 && g3.Topology.IsHole(5), "tiles / crates / holes parsed");
            Check(g3.Progress(0).Target == 1 && g3.Progress(1).Target == 1, "tile / crate goal targets = counts");
            // (3,0)=5 -> (3,1)=5 : 10 placed on the tile (3,1)
            ok = g3.TryPlayPath(new[] { 3, 7 }, trace, out MoveResult r3, out why);
            Check(ok && r3.TileCleared && g3.Progress(0).Done && !g3.Progress(1).Done && g3.Status == LevelStatus.Playing, "tile goal done, crate goal pending " + why);
            // open the crate at (1,2) with any path touching (0,2),(2,2),(1,3)
            n = g3.Enumerator.Enumerate(g3.State);
            pick = -1;
            int crate = g3.Topology.Index(1, 2);
            for (int i = 0; i < n && pick < 0; i++)
            {
                var m = g3.Enumerator.Moves[i];
                foreach (int nb in new[] { g3.Topology.Index(0, 2), g3.Topology.Index(2, 2), g3.Topology.Index(1, 3) })
                    if (m.Contains(nb)) { pick = i; break; }
            }
            Check(pick >= 0, "a crate-opening move exists");
            if (pick >= 0)
            {
                g3.Play(g3.Enumerator.Moves[pick], trace);
                Check(g3.Status == LevelStatus.Won && g3.Progress(1).Done && g3.Stars == 3, "both goals done -> won");
            }
        }

        static void JsonTests()
        {
            var o = MiniJson.Parse("{\"a\": [1, 2.5, -3e2, true, false, null, \"x\\\"y\\\\z\\u0041\\n\"], \"b\": {}, \"c\": []}") as Dictionary<string, object>;
            var a = (List<object>)o["a"];
            Check(a.Count == 7 && (double)a[0] == 1 && (double)a[1] == 2.5 && (double)a[2] == -300 && (bool)a[3] && !(bool)a[4] && a[5] == null
                  && (string)a[6] == "x\"y\\zA\n", "MiniJson parses numbers, bools, null, escapes");
            string again = MiniJson.Write(o, false);
            Check(again == "{\"a\":[1,2.5,-300,true,false,null,\"x\\\"y\\\\zA\\n\"],\"b\":{},\"c\":[]}", "MiniJson writes compact JSON: " + again);
            bool threw = false;
            try { MiniJson.Parse("{\"a\": [1, 2"); } catch (FormatException) { threw = true; }
            Check(threw, "MiniJson rejects truncated input");

            var def = new LevelDefinition
            {
                Id = 42, Room = 3, Number = 12, Intro = true, Hint = "Say \"hi\"", Mechanics = "holes,tiles,crates",
                Width = 4, Height = 3, Seed = 123456, MaxChain = 6, Payout = StreakPayout.Triangular,
                Board = new[] { "1 # 5t 25c", "10 5 1 1", "# 25 10t 5" },
                Weights = new[] { 40, 30, 20, 10 },
                Goals = new[] { LevelGoal.Bank(500), LevelGoal.Streak(3, 2) },
                MoveLimit = 17, Star2 = 3, Star3 = 6,
                Calibration = new LevelCalibration { PlannerMoves = 11, PlannerSeed = 7, GreedyWon = false, GreedyMoves = 17, Noisy15 = 0.75, Noisy30 = 0.4,
                    NoisyRuns = 20, DeadBoardSeen = false, Solution = new[] { new[] { 1, 2 }, new[] { 3, 4, 5 } } }
            };
            string json = def.ToJson();
            var back = LevelDefinition.FromJson(json);
            Check(back.ToJson() == json, "LevelDefinition JSON round trip is exact");
            Check(back.Board.SequenceEqual(def.Board) && back.Goals.Length == 2 && back.Goals[1].Type == GoalType.StreakBars && back.Goals[1].Value == 3
                  && back.Payout == StreakPayout.Triangular && back.Hint == def.Hint && back.Calibration.Solution[1].SequenceEqual(new[] { 3, 4, 5 }),
                "fields survive the round trip");
            var cfg = back.ToConfig();
            Check(cfg.HoleMask == ((1UL << 1) | (1UL << 8)) && cfg.CustomWeights.SequenceEqual(def.Weights) && cfg.Variant == Variant.Compound, "ToConfig: holes, weights, variant");
            var set = new LevelSet { Name = "test", RoomNames = new[] { "A", "B" } };
            set.Levels.Add(def);
            set.Levels.Add(back);
            var set2 = LevelSet.FromJson(set.ToJson());
            Check(set2.Levels.Count == 2 && set2.RoomNames[1] == "B" && set2.ToJson() == set.ToJson(), "LevelSet round trip");
            // SetBoard / ParseBoard round trip
            def.ParseBoard(out int[] cells, out ulong holes, out ulong crates, out ulong tiles);
            var d2 = new LevelDefinition { Id = 1 };
            d2.SetBoard(4, 3, cells, holes, crates, tiles);
            d2.ParseBoard(out int[] cells2, out ulong h2, out ulong c2, out ulong t2);
            Check(cells2.SequenceEqual(cells) && h2 == holes && c2 == crates && t2 == tiles, "SetBoard / ParseBoard round trip");
        }
    }
}
