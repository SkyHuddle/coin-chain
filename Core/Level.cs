using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CoinChain.Core
{
    public enum GoalType
    {
        /// <summary>Bank at least Count cents (bars x streak multiplier).</summary>
        BankCents = 0,
        /// <summary>Create Count coins of value Value by merges.</summary>
        MakeCoins = 1,
        /// <summary>Bank Count bars at streak &gt;= Value.</summary>
        StreakBars = 2,
        /// <summary>Clear every deposit tile on the board.</summary>
        ClearAllTiles = 3,
        /// <summary>Open every crate on the board.</summary>
        OpenAllCrates = 4
    }

    /// <summary>One level goal. Count / Value meaning depends on <see cref="Type"/> (see GoalType).</summary>
    [Serializable]
    public sealed class LevelGoal
    {
        public GoalType Type;
        /// <summary>BankCents: cents. MakeCoins / StreakBars: how many. ClearAllTiles / OpenAllCrates: ignored (all).</summary>
        public int Count;
        /// <summary>MakeCoins: coin value (5/10/25). StreakBars: minimum streak. Otherwise 0.</summary>
        public int Value;

        public LevelGoal() { }
        public LevelGoal(GoalType type, int count, int value) { Type = type; Count = count; Value = value; }

        public static LevelGoal Bank(int cents) { return new LevelGoal(GoalType.BankCents, cents, 0); }
        public static LevelGoal Make(int value, int count) { return new LevelGoal(GoalType.MakeCoins, count, value); }
        public static LevelGoal Streak(int minStreak, int bars) { return new LevelGoal(GoalType.StreakBars, bars, minStreak); }
        public static LevelGoal Tiles() { return new LevelGoal(GoalType.ClearAllTiles, 0, 0); }
        public static LevelGoal Crates() { return new LevelGoal(GoalType.OpenAllCrates, 0, 0); }

        /// <summary>Short English description, e.g. "Bank 300c", "Make 3 x 25c", "2 bars at streak 3+", "Clear all tiles".</summary>
        public string Describe(int tiles = -1, int crates = -1)
        {
            switch (Type)
            {
                case GoalType.BankCents: return "Bank " + Count + "c";
                case GoalType.MakeCoins: return "Make " + Count + " x " + Value + "c";
                case GoalType.StreakBars: return Count + (Count == 1 ? " bar" : " bars") + " at streak " + Value + "+";
                case GoalType.ClearAllTiles: return "Clear all tiles" + (tiles >= 0 ? " (" + tiles + ")" : "");
                default: return "Open all crates" + (crates >= 0 ? " (" + crates + ")" : "");
            }
        }

        /// <summary>Compact code used in reports and duplicate checks: B300, M25x3, S3x2, T, C.</summary>
        public string Code()
        {
            switch (Type)
            {
                case GoalType.BankCents: return "B" + Count;
                case GoalType.MakeCoins: return "M" + Value + "x" + Count;
                case GoalType.StreakBars: return "S" + Value + "x" + Count;
                case GoalType.ClearAllTiles: return "T";
                default: return "C";
            }
        }
    }

    /// <summary>Generator / calibrator record stored with a level (informational; play does not use it).</summary>
    [Serializable]
    public sealed class LevelCalibration
    {
        public int PlannerMoves;
        public int PlannerSeed;
        public bool GreedyWon;
        /// <summary>Moves Greedy needed (or moves played when it lost).</summary>
        public int GreedyMoves;
        public bool GreedyBigWon;
        public int GreedyBigMoves;
        /// <summary>Noisy-planner win rates at the move limit, with 15% / 30% random moves.</summary>
        public double Noisy15;
        public double Noisy30;
        public int NoisyRuns;
        /// <summary>Median moves to win of the noisy(0.15) runs that won.</summary>
        public double Noisy15Median;
        public bool DeadBoardSeen;
        /// <summary>Calibration noisy runs (both epsilons) and how many of them hit a dead board before the limit / win.</summary>
        public int CalibrationRuns;
        public int CalibrationDeadRuns;
        public int Candidate;
        /// <summary>The planner's winning line as cell paths (each path in drawing order).</summary>
        public int[][] Solution;
    }

    /// <summary>
    /// Plain-data level (no UnityEngine). The board is stored as rows of space-separated tokens, top row first:
    /// "#" = hole, a coin value (1/5/10/25) optionally followed by "c" (crated) and/or "t" (deposit tile), e.g. "25c", "10t".
    /// Rules are variant C (Compound) with the given chain cap / bar rule / payout; refills come from per-column streams
    /// seeded by <see cref="Seed"/> with weights <see cref="Weights"/> (1/5/10/25), so every attempt sees the same refills.
    /// </summary>
    [Serializable]
    public sealed class LevelDefinition
    {
        public int Id;
        public int Room;
        /// <summary>Position inside the room (1-based).</summary>
        public int Number;
        /// <summary>This level introduces a new mechanic.</summary>
        public bool Intro;
        /// <summary>One-line hint (mechanic-introducing levels; may be empty).</summary>
        public string Hint = "";
        /// <summary>Comma list of mechanics on the board, e.g. "holes,tiles" (informational).</summary>
        public string Mechanics = "";
        public int Width = 6;
        public int Height = 7;
        public string[] Board = new string[0];
        public int[] Weights = { 35, 30, 25, 10 };
        public int Seed;
        public int MaxChain = 6;
        public BarRule Bar = BarRule.AnySum;
        public StreakPayout Payout = StreakPayout.Linear;
        public LevelGoal[] Goals = new LevelGoal[0];
        public int MoveLimit;
        /// <summary>Moves remaining at the win needed for 2 stars.</summary>
        public int Star2;
        /// <summary>Moves remaining at the win needed for 3 stars.</summary>
        public int Star3;
        public LevelCalibration Calibration;

        public GameConfig ToConfig()
        {
            int[] cells;
            ulong holes, crates, tiles;
            ParseBoard(out cells, out holes, out crates, out tiles);
            return new GameConfig
            {
                Width = Width,
                Height = Height,
                Diagonal = false,
                PlaceOnFirst = false,
                Variant = Variant.Compound,
                Weights = WeightSet.Mid,
                CustomWeights = (int[])Weights.Clone(),
                HalfDollar = false,
                MaxChain = MaxChain,
                Bar = Bar,
                Payout = Payout,
                HoleMask = holes,
            };
        }

        /// <summary>Decode <see cref="Board"/>: cell values (0 for holes) and the hole / crate / tile masks.</summary>
        public void ParseBoard(out int[] cells, out ulong holes, out ulong crates, out ulong tiles)
        {
            if (Board == null || Board.Length != Height) throw new FormatException("Level " + Id + ": board needs " + Height + " rows");
            cells = new int[Width * Height];
            holes = crates = tiles = 0;
            for (int r = 0; r < Height; r++)
            {
                string[] tok = Board[r].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (tok.Length != Width) throw new FormatException("Level " + Id + ": row " + r + " needs " + Width + " cells");
                for (int c = 0; c < Width; c++)
                {
                    int i = r * Width + c;
                    string t = tok[c];
                    if (t == "#") { holes |= 1UL << i; continue; }
                    int k = 0;
                    while (k < t.Length && char.IsDigit(t[k])) k++;
                    int v;
                    if (k == 0 || !int.TryParse(t.Substring(0, k), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v <= 0)
                        throw new FormatException("Level " + Id + ": bad cell token '" + t + "'");
                    cells[i] = v;
                    for (; k < t.Length; k++)
                    {
                        if (t[k] == 'c') crates |= 1UL << i;
                        else if (t[k] == 't') tiles |= 1UL << i;
                        else throw new FormatException("Level " + Id + ": bad cell flag in '" + t + "'");
                    }
                }
            }
        }

        public static string CellToken(int value, bool hole, bool crate, bool tile)
        {
            if (hole) return "#";
            return value.ToString(CultureInfo.InvariantCulture) + (crate ? "c" : "") + (tile ? "t" : "");
        }

        /// <summary>Encode a board (cells + masks) into <see cref="Board"/> rows; tokens are right-aligned for readability.</summary>
        public void SetBoard(int width, int height, int[] cells, ulong holes, ulong crates, ulong tiles)
        {
            Width = width;
            Height = height;
            Board = new string[height];
            for (int r = 0; r < height; r++)
            {
                var sb = new StringBuilder();
                for (int c = 0; c < width; c++)
                {
                    int i = r * width + c;
                    string t = CellToken(cells[i], ((holes >> i) & 1UL) != 0, ((crates >> i) & 1UL) != 0, ((tiles >> i) & 1UL) != 0);
                    if (c > 0) sb.Append(' ');
                    sb.Append(t.PadLeft(3));
                }
                Board[r] = sb.ToString();
            }
        }

        public int CountTiles()
        {
            int[] cells; ulong h, c, t;
            ParseBoard(out cells, out h, out c, out t);
            return Rules.PopCount(t);
        }

        public int CountCrates()
        {
            int[] cells; ulong h, c, t;
            ParseBoard(out cells, out h, out c, out t);
            return Rules.PopCount(c);
        }

        /// <summary>Stars for a win with <paramref name="movesLeft"/> moves to spare (1..3).</summary>
        public int StarsFor(int movesLeft)
        {
            if (movesLeft >= Star3) return 3;
            if (movesLeft >= Star2) return 2;
            return 1;
        }

        // ---- JSON ----

        public Dictionary<string, object> ToJsonObject()
        {
            var d = new Dictionary<string, object>();
            d["id"] = Id;
            d["room"] = Room;
            d["number"] = Number;
            d["intro"] = Intro;
            d["hint"] = Hint ?? "";
            d["mechanics"] = Mechanics ?? "";
            d["width"] = Width;
            d["height"] = Height;
            d["board"] = new List<object>(Board);
            d["weights"] = new MiniJson.Inline(Weights);
            d["seed"] = Seed;
            d["maxChain"] = MaxChain;
            d["bar"] = Bar.ToString();
            d["payout"] = Payout.ToString();
            var goals = new List<object>();
            foreach (var g in Goals)
            {
                var gd = new Dictionary<string, object>();
                gd["type"] = g.Type.ToString();
                gd["count"] = g.Count;
                gd["value"] = g.Value;
                goals.Add(gd);
            }
            d["goals"] = goals;
            d["moveLimit"] = MoveLimit;
            d["star2"] = Star2;
            d["star3"] = Star3;
            if (Calibration != null)
            {
                var c = Calibration;
                var cd = new Dictionary<string, object>();
                cd["plannerMoves"] = c.PlannerMoves;
                cd["plannerSeed"] = c.PlannerSeed;
                cd["greedyWon"] = c.GreedyWon;
                cd["greedyMoves"] = c.GreedyMoves;
                cd["greedyBigWon"] = c.GreedyBigWon;
                cd["greedyBigMoves"] = c.GreedyBigMoves;
                cd["noisy15"] = Math.Round(c.Noisy15, 3);
                cd["noisy30"] = Math.Round(c.Noisy30, 3);
                cd["noisyRuns"] = c.NoisyRuns;
                cd["noisy15Median"] = Math.Round(c.Noisy15Median, 2);
                cd["deadBoardSeen"] = c.DeadBoardSeen;
                cd["calibrationRuns"] = c.CalibrationRuns;
                cd["calibrationDeadRuns"] = c.CalibrationDeadRuns;
                cd["candidate"] = c.Candidate;
                var sol = new List<object>();
                if (c.Solution != null) foreach (var p in c.Solution) sol.Add(new MiniJson.Inline(p));
                cd["solution"] = sol;
                d["calibration"] = cd;
            }
            return d;
        }

        public static LevelDefinition FromJsonObject(Dictionary<string, object> d)
        {
            var L = new LevelDefinition();
            L.Id = MiniJson.GetInt(d, "id", 0);
            L.Room = MiniJson.GetInt(d, "room", 0);
            L.Number = MiniJson.GetInt(d, "number", 0);
            L.Intro = MiniJson.GetBool(d, "intro", false);
            L.Hint = MiniJson.GetString(d, "hint", "");
            L.Mechanics = MiniJson.GetString(d, "mechanics", "");
            L.Width = MiniJson.GetInt(d, "width", 6);
            L.Height = MiniJson.GetInt(d, "height", 7);
            var rows = MiniJson.GetList(d, "board");
            if (rows == null) throw new FormatException("Level " + L.Id + ": missing board");
            L.Board = new string[rows.Count];
            for (int r = 0; r < rows.Count; r++) L.Board[r] = (string)rows[r];
            var w = MiniJson.ToIntArray(MiniJson.GetList(d, "weights"));
            if (w != null) L.Weights = w;
            L.Seed = MiniJson.GetInt(d, "seed", 0);
            L.MaxChain = MiniJson.GetInt(d, "maxChain", 6);
            L.Bar = ParseEnum(MiniJson.GetString(d, "bar", "AnySum"), BarRule.AnySum);
            L.Payout = ParseEnum(MiniJson.GetString(d, "payout", "Linear"), StreakPayout.Linear);
            var goals = MiniJson.GetList(d, "goals");
            var gl = new List<LevelGoal>();
            if (goals != null)
            {
                foreach (object o in goals)
                {
                    var gd = (Dictionary<string, object>)o;
                    gl.Add(new LevelGoal(ParseEnum(MiniJson.GetString(gd, "type", ""), (GoalType)(-1)),
                        MiniJson.GetInt(gd, "count", 0), MiniJson.GetInt(gd, "value", 0)));
                    if ((int)gl[gl.Count - 1].Type < 0) throw new FormatException("Level " + L.Id + ": unknown goal type");
                }
            }
            L.Goals = gl.ToArray();
            L.MoveLimit = MiniJson.GetInt(d, "moveLimit", 0);
            L.Star2 = MiniJson.GetInt(d, "star2", 0);
            L.Star3 = MiniJson.GetInt(d, "star3", 0);
            var cd = MiniJson.GetObject(d, "calibration");
            if (cd != null)
            {
                var c = new LevelCalibration();
                c.PlannerMoves = MiniJson.GetInt(cd, "plannerMoves", 0);
                c.PlannerSeed = MiniJson.GetInt(cd, "plannerSeed", 0);
                c.GreedyWon = MiniJson.GetBool(cd, "greedyWon", false);
                c.GreedyMoves = MiniJson.GetInt(cd, "greedyMoves", 0);
                c.GreedyBigWon = MiniJson.GetBool(cd, "greedyBigWon", false);
                c.GreedyBigMoves = MiniJson.GetInt(cd, "greedyBigMoves", 0);
                c.Noisy15 = MiniJson.GetDouble(cd, "noisy15", 0);
                c.Noisy30 = MiniJson.GetDouble(cd, "noisy30", 0);
                c.NoisyRuns = MiniJson.GetInt(cd, "noisyRuns", 0);
                c.Noisy15Median = MiniJson.GetDouble(cd, "noisy15Median", 0);
                c.DeadBoardSeen = MiniJson.GetBool(cd, "deadBoardSeen", false);
                c.CalibrationRuns = MiniJson.GetInt(cd, "calibrationRuns", 0);
                c.CalibrationDeadRuns = MiniJson.GetInt(cd, "calibrationDeadRuns", 0);
                c.Candidate = MiniJson.GetInt(cd, "candidate", 0);
                var sol = MiniJson.GetList(cd, "solution");
                if (sol != null)
                {
                    c.Solution = new int[sol.Count][];
                    for (int k = 0; k < sol.Count; k++) c.Solution[k] = MiniJson.ToIntArray((List<object>)sol[k]);
                }
                L.Calibration = c;
            }
            return L;
        }

        public string ToJson() { return MiniJson.Write(ToJsonObject(), true); }

        public static LevelDefinition FromJson(string json)
        {
            return FromJsonObject((Dictionary<string, object>)MiniJson.Parse(json));
        }

        static T ParseEnum<T>(string s, T fallback) where T : struct
        {
            T v;
            return Enum.TryParse(s, out v) ? v : fallback;
        }
    }

    /// <summary>An ordered list of levels (a campaign file).</summary>
    [Serializable]
    public sealed class LevelSet
    {
        public string Name = "";
        public int Version = 1;
        public string[] RoomNames = new string[0];
        public List<LevelDefinition> Levels = new List<LevelDefinition>();

        public string ToJson()
        {
            var d = new Dictionary<string, object>();
            d["name"] = Name ?? "";
            d["version"] = Version;
            d["rooms"] = new List<object>(RoomNames);
            var list = new List<object>();
            foreach (var L in Levels) list.Add(L.ToJsonObject());
            d["levels"] = list;
            return MiniJson.Write(d, true) + "\n";
        }

        public static LevelSet FromJson(string json)
        {
            var d = (Dictionary<string, object>)MiniJson.Parse(json);
            var set = new LevelSet();
            set.Name = MiniJson.GetString(d, "name", "");
            set.Version = MiniJson.GetInt(d, "version", 1);
            var rooms = MiniJson.GetList(d, "rooms");
            if (rooms != null)
            {
                set.RoomNames = new string[rooms.Count];
                for (int k = 0; k < rooms.Count; k++) set.RoomNames[k] = (string)rooms[k];
            }
            var levels = MiniJson.GetList(d, "levels");
            if (levels != null) foreach (object o in levels) set.Levels.Add(LevelDefinition.FromJsonObject((Dictionary<string, object>)o));
            return set;
        }
    }

    public enum LevelStatus
    {
        Playing = 0,
        Won = 1,
        Lost = 2
    }

    public struct GoalProgress
    {
        public GoalType Type;
        public int Current;
        public int Target;
        public bool Done;
        /// <summary>E.g. "Bank 300c".</summary>
        public string Label;
    }

    /// <summary>Goal evaluation shared by <see cref="LevelGame"/> and bots (works on look-ahead clones too).</summary>
    public static class LevelRules
    {
        /// <summary>Build the starting state of a level: fixed board, crates, tiles, holes, per-column refill streams
        /// (seeded by the level seed) and the main stream (reshuffles). Revives a dead start deterministically.</summary>
        public static GameState CreateState(LevelDefinition def, GameConfig cfg, MoveEnumerator en)
        {
            cfg.Validate();
            int[] cells;
            ulong holes, crates, tiles;
            def.ParseBoard(out cells, out holes, out crates, out tiles);
            var s = new GameState(cfg, en.Topology);
            Array.Copy(cells, s.Cells, cells.Length);
            s.CrateMask = crates;
            s.TileMask = tiles;
            s.RngState = Rng.Seed((ulong)(uint)def.Seed);
            Rules.UseColumnRefill(s, (ulong)(uint)def.Seed);
            Rules.EnsurePlayableStart(s, en);
            return s;
        }

        public static int Target(LevelGoal g, int initialTiles, int initialCrates)
        {
            switch (g.Type)
            {
                case GoalType.ClearAllTiles: return initialTiles;
                case GoalType.OpenAllCrates: return initialCrates;
                default: return g.Count;
            }
        }

        /// <summary>Raw progress (not capped at the target).</summary>
        public static int Current(LevelGoal g, GameState s)
        {
            switch (g.Type)
            {
                case GoalType.BankCents: return (int)Math.Min(int.MaxValue, s.Banked);
                case GoalType.MakeCoins: return s.CoinsMade(g.Value);
                case GoalType.StreakBars: return s.BarsAtLeast(g.Value);
                case GoalType.ClearAllTiles: return s.TilesCleared;
                default: return s.CratesOpened;
            }
        }

        public static bool Done(LevelGoal g, GameState s, int initialTiles, int initialCrates)
        {
            switch (g.Type)
            {
                case GoalType.ClearAllTiles: return s.TileMask == 0;
                case GoalType.OpenAllCrates: return s.CrateMask == 0;
                default: return Current(g, s) >= g.Count;
            }
        }

        public static bool AllDone(LevelGoal[] goals, GameState s, int initialTiles, int initialCrates)
        {
            for (int k = 0; k < goals.Length; k++) if (!Done(goals[k], s, initialTiles, initialCrates)) return false;
            return true;
        }
    }

    /// <summary>
    /// One attempt at a level: owns the state, enumerator and move counter; evaluates goals after every move and reports
    /// win / lose / stars. Typical use:
    /// <code>
    /// var game = LevelGame.Start(def);
    /// if (game.TryPlayPath(path, trace, out var result, out var reason)) { ...animate trace...; if (game.Status != LevelStatus.Playing) ... }
    /// for (int i = 0; i &lt; game.GoalCount; i++) { var p = game.Progress(i); ... }
    /// </code>
    /// Every attempt with the same definition is identical given the same moves (fixed board, per-column refills).
    /// </summary>
    public sealed class LevelGame
    {
        public readonly LevelDefinition Definition;
        public readonly GameConfig Config;
        public readonly Topology Topology;
        public readonly MoveEnumerator Enumerator;
        public readonly GameState State;
        public readonly int MoveLimit;
        public readonly int InitialTiles;
        public readonly int InitialCrates;
        public LevelStatus Status { get; private set; }
        /// <summary>Stars earned (0 until won).</summary>
        public int Stars { get; private set; }
        /// <summary>Dead boards revived during this attempt (ordinary + composition-dead; also in the move traces).</summary>
        public int DeadBoardEvents { get; private set; }
        readonly bool[] doneBefore;

        public static LevelGame Start(LevelDefinition def) { return new LevelGame(def, def.MoveLimit); }

        /// <param name="moveLimit">Override of the definition's limit (tools / calibration); &lt;= 0 = no limit.</param>
        public LevelGame(LevelDefinition def, int moveLimit)
        {
            Definition = def;
            Config = def.ToConfig();
            Topology = Topology.For(Config);
            Enumerator = new MoveEnumerator(Config, Topology);
            State = LevelRules.CreateState(def, Config, Enumerator);
            MoveLimit = moveLimit;
            InitialTiles = Rules.PopCount(State.TileMask);
            InitialCrates = Rules.PopCount(State.CrateMask);
            doneBefore = new bool[def.Goals.Length];
            for (int k = 0; k < doneBefore.Length; k++) doneBefore[k] = LevelRules.Done(def.Goals[k], State, InitialTiles, InitialCrates);
            Status = LevelStatus.Playing;
        }

        public int MovesUsed => State.MovesPlayed;
        /// <summary>Moves left before the limit (int.MaxValue when unlimited).</summary>
        public int MovesLeft => MoveLimit <= 0 ? int.MaxValue : MoveLimit - State.MovesPlayed;
        public int GoalCount => Definition.Goals.Length;
        public bool AllGoalsDone => LevelRules.AllDone(Definition.Goals, State, InitialTiles, InitialCrates);

        public GoalProgress Progress(int index)
        {
            var g = Definition.Goals[index];
            int target = LevelRules.Target(g, InitialTiles, InitialCrates);
            int cur = LevelRules.Current(g, State);
            return new GoalProgress
            {
                Type = g.Type,
                Current = Math.Min(cur, target),
                Target = target,
                Done = LevelRules.Done(g, State, InitialTiles, InitialCrates),
                Label = g.Describe(InitialTiles, InitialCrates)
            };
        }

        /// <summary>Validate and play a drawn path. False (with a reason) if the path is illegal or the level is over.</summary>
        public bool TryPlayPath(int[] path, MoveTrace trace, out MoveResult result, out string reason)
        {
            result = default(MoveResult);
            if (Status != LevelStatus.Playing) { reason = "level is over"; return false; }
            int sum;
            if (!Rules.ValidatePath(State, path, out sum, out reason)) return false;
            result = Play(Rules.PathToMove(State, path), trace);
            return true;
        }

        /// <summary>Play a valid move (from <see cref="Enumerator"/> or <see cref="Rules.PathToMove"/>), then update goals,
        /// status and stars. GoalComplete events are appended to the trace for goals finished by this move.</summary>
        public MoveResult Play(Move m, MoveTrace trace = null)
        {
            if (Status != LevelStatus.Playing) throw new InvalidOperationException("Level is over.");
            var res = Rules.Apply(State, m, Enumerator, trace);
            if (res.DeadBoard) DeadBoardEvents++;
            for (int k = 0; k < doneBefore.Length; k++)
            {
                if (doneBefore[k]) continue;
                var g = Definition.Goals[k];
                if (!LevelRules.Done(g, State, InitialTiles, InitialCrates)) continue;
                doneBefore[k] = true;
                if (trace != null) trace.Add(MoveEventKind.GoalComplete, k, -1, LevelRules.Current(g, State), State.Streak);
            }
            if (AllGoalsDone)
            {
                Status = LevelStatus.Won;
                Stars = MoveLimit <= 0 ? 3 : Definition.StarsFor(MovesLeft);
            }
            else if (MoveLimit > 0 && State.MovesPlayed >= MoveLimit)
            {
                Status = LevelStatus.Lost;
            }
            return res;
        }
    }
}
