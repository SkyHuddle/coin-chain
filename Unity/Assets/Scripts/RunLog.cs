using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CoinChain.Game
{
    /// <summary>In-memory playtest log: one entry per committed move plus run-level counters. Exported as JSON.</summary>
    public sealed class RunLog
    {
        public sealed class Entry
        {
            public int Index;
            public int[] Path;      // cell indices (row * 6 + col, row 0 = top)
            public int[] Values;    // coin values along the path
            public int Sum;
            public int Banked;
            public int Streak;
            public bool UsedHot;
            public int Created;
            public long Ms;         // time from the previous move settling (or run start) to release
            public long DragMs;     // time from touching the first coin to release
            public int MovesLeftAfter;
            public bool DeadBoard;
            public bool Undone;
        }

        public readonly List<Entry> Entries = new List<Entry>();
        public string Mode = "";
        public ulong Seed;
        public string Rules = "";
        public int Cancels;
        public int CapHits;
        public int Undos;
        public long StartedUnixMs;

        public void Clear()
        {
            Entries.Clear();
            Cancels = CapHits = Undos = 0;
        }

        public string ToJson(long bank, int movesPlayed, int movesLeft, bool over)
        {
            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            Field(sb, "game", "CoinChain prototype");
            Field(sb, "mode", Mode);
            sb.Append("  \"seed\": ").Append(Seed.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            Field(sb, "rules", Rules);
            sb.Append("  \"startedUnixMs\": ").Append(StartedUnixMs).Append(",\n");
            sb.Append("  \"bankCents\": ").Append(bank).Append(",\n");
            sb.Append("  \"movesPlayed\": ").Append(movesPlayed).Append(",\n");
            sb.Append("  \"movesLeft\": ").Append(movesLeft).Append(",\n");
            sb.Append("  \"runOver\": ").Append(over ? "true" : "false").Append(",\n");
            int bars = 0, totalLen = 0, maxStreak = 0;
            long thinkMs = 0;
            foreach (var e in Entries)
            {
                if (e.Undone) continue;
                if (e.Sum == 100) bars++;
                totalLen += e.Path.Length;
                thinkMs += e.Ms;
                if (e.Streak > maxStreak) maxStreak = e.Streak;
            }
            int n = 0;
            foreach (var e in Entries) if (!e.Undone) n++;
            sb.Append("  \"bars\": ").Append(bars).Append(",\n");
            sb.Append("  \"maxStreak\": ").Append(maxStreak).Append(",\n");
            sb.Append("  \"avgChainLength\": ").Append(n > 0 ? (totalLen / (double)n).ToString("0.00", CultureInfo.InvariantCulture) : "0").Append(",\n");
            sb.Append("  \"avgMsPerMove\": ").Append(n > 0 ? (thinkMs / n).ToString(CultureInfo.InvariantCulture) : "0").Append(",\n");
            sb.Append("  \"cancels\": ").Append(Cancels).Append(",\n");
            sb.Append("  \"capHits\": ").Append(CapHits).Append(",\n");
            sb.Append("  \"undos\": ").Append(Undos).Append(",\n");
            sb.Append("  \"moves\": [\n");
            for (int i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                sb.Append("    {\"i\":").Append(e.Index)
                  .Append(",\"path\":").Append(Arr(e.Path))
                  .Append(",\"values\":").Append(Arr(e.Values))
                  .Append(",\"sum\":").Append(e.Sum)
                  .Append(",\"banked\":").Append(e.Banked)
                  .Append(",\"streak\":").Append(e.Streak)
                  .Append(",\"usedHot\":").Append(e.UsedHot ? "true" : "false")
                  .Append(",\"ms\":").Append(e.Ms)
                  .Append(",\"dragMs\":").Append(e.DragMs)
                  .Append(",\"movesLeft\":").Append(e.MovesLeftAfter);
                if (e.DeadBoard) sb.Append(",\"deadBoard\":true");
                if (e.Undone) sb.Append(",\"undone\":true");
                sb.Append('}').Append(i < Entries.Count - 1 ? ",\n" : "\n");
            }
            sb.Append("  ]\n}");
            return sb.ToString();
        }

        static void Field(StringBuilder sb, string k, string v)
        {
            sb.Append("  \"").Append(k).Append("\": \"").Append(v.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append("\",\n");
        }

        static string Arr(int[] a)
        {
            var sb = new StringBuilder("[");
            for (int i = 0; i < a.Length; i++) { if (i > 0) sb.Append(','); sb.Append(a[i]); }
            return sb.Append(']').ToString();
        }
    }
}
