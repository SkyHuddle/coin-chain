using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CoinChain.Core
{
    /// <summary>
    /// Tiny dependency-free JSON reader/writer (no System.Text.Json, works in Unity and the console build).
    /// Parse gives Dictionary&lt;string, object&gt; (objects, key order kept), List&lt;object&gt; (arrays), string, double
    /// (numbers), bool and null. The writer emits compact or indented JSON from the same shapes (plus int/long/ulong).
    /// </summary>
    public static class MiniJson
    {
        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            var p = new Parser(text);
            p.SkipWs();
            object v = p.ReadValue();
            p.SkipWs();
            if (!p.End) throw p.Error("trailing characters");
            return v;
        }

        sealed class Parser
        {
            readonly string s;
            int i;
            public Parser(string text) { s = text; }
            public bool End => i >= s.Length;

            public FormatException Error(string what)
            {
                int line = 1, col = 1;
                for (int k = 0; k < i && k < s.Length; k++) { if (s[k] == '\n') { line++; col = 1; } else col++; }
                return new FormatException("JSON: " + what + " at line " + line + ", column " + col);
            }

            public void SkipWs()
            {
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r') i++;
                    else break;
                }
            }

            public object ReadValue()
            {
                if (End) throw Error("unexpected end");
                char c = s[i];
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                        throw Error("unexpected character '" + c + "'");
                }
            }

            void Expect(string word)
            {
                if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) throw Error("expected " + word);
                i += word.Length;
            }

            Dictionary<string, object> ReadObject()
            {
                var d = new Dictionary<string, object>();
                i++; // {
                SkipWs();
                if (!End && s[i] == '}') { i++; return d; }
                while (true)
                {
                    SkipWs();
                    if (End || s[i] != '"') throw Error("expected a key");
                    string key = ReadString();
                    SkipWs();
                    if (End || s[i] != ':') throw Error("expected ':'");
                    i++;
                    SkipWs();
                    d[key] = ReadValue();
                    SkipWs();
                    if (End) throw Error("unterminated object");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return d; }
                    throw Error("expected ',' or '}'");
                }
            }

            List<object> ReadArray()
            {
                var list = new List<object>();
                i++; // [
                SkipWs();
                if (!End && s[i] == ']') { i++; return list; }
                while (true)
                {
                    SkipWs();
                    list.Add(ReadValue());
                    SkipWs();
                    if (End) throw Error("unterminated array");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return list; }
                    throw Error("expected ',' or ']'");
                }
            }

            string ReadString()
            {
                i++; // opening quote
                var sb = new StringBuilder();
                while (true)
                {
                    if (End) throw Error("unterminated string");
                    char c = s[i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (End) throw Error("bad escape");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw Error("bad \\u escape");
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            i += 4;
                            break;
                        default: throw Error("bad escape \\" + e);
                    }
                }
            }

            object ReadNumber()
            {
                int st = i;
                if (s[i] == '-') i++;
                while (i < s.Length && "0123456789.eE+-".IndexOf(s[i]) >= 0) i++;
                double d;
                if (!double.TryParse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    throw Error("bad number");
                return d;
            }
        }

        // ---- writer ----

        /// <summary>Serialise dictionaries / lists / arrays / strings / numbers / bools / null.</summary>
        public static string Write(object value, bool indent = true)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, indent, 0);
            return sb.ToString();
        }

        /// <summary>Marks a list that should be written on one line even in indented mode.</summary>
        public sealed class Inline
        {
            public readonly System.Collections.IEnumerable Items;
            public Inline(System.Collections.IEnumerable items) { Items = items; }
        }

        static void NewLine(StringBuilder sb, bool indent, int depth)
        {
            if (!indent) return;
            sb.Append('\n');
            sb.Append(' ', depth * 2);
        }

        static void WriteValue(StringBuilder sb, object v, bool indent, int depth)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string) { WriteString(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is int || v is long || v is short || v is byte || v is uint || v is ulong)
            {
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                return;
            }
            if (v is double || v is float || v is decimal)
            {
                double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append("null"); return; }
                sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (v is Inline)
            {
                sb.Append('[');
                bool first = true;
                foreach (object o in ((Inline)v).Items)
                {
                    if (!first) sb.Append(indent ? ", " : ",");
                    first = false;
                    WriteValue(sb, o, false, 0);
                }
                sb.Append(']');
                return;
            }
            var dict = v as IDictionary<string, object>;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append('{');
                bool first = true;
                foreach (var kv in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    NewLine(sb, indent, depth + 1);
                    WriteString(sb, kv.Key);
                    sb.Append(indent ? ": " : ":");
                    WriteValue(sb, kv.Value, indent, depth + 1);
                }
                NewLine(sb, indent, depth);
                sb.Append('}');
                return;
            }
            var seq = v as System.Collections.IEnumerable;
            if (seq != null)
            {
                sb.Append('[');
                bool first = true, any = false;
                foreach (object o in seq)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    any = true;
                    NewLine(sb, indent, depth + 1);
                    WriteValue(sb, o, indent, depth + 1);
                }
                if (any) NewLine(sb, indent, depth);
                sb.Append(']');
                return;
            }
            throw new ArgumentException("MiniJson cannot write " + v.GetType().Name);
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ---- typed accessors for parsed objects ----

        public static object Get(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        public static int GetInt(Dictionary<string, object> d, string key, int fallback)
        {
            object v = Get(d, key);
            return v is double ? (int)Math.Round((double)v) : fallback;
        }

        public static long GetLong(Dictionary<string, object> d, string key, long fallback)
        {
            object v = Get(d, key);
            return v is double ? (long)Math.Round((double)v) : fallback;
        }

        public static double GetDouble(Dictionary<string, object> d, string key, double fallback)
        {
            object v = Get(d, key);
            return v is double ? (double)v : fallback;
        }

        public static bool GetBool(Dictionary<string, object> d, string key, bool fallback)
        {
            object v = Get(d, key);
            return v is bool ? (bool)v : fallback;
        }

        public static string GetString(Dictionary<string, object> d, string key, string fallback)
        {
            object v = Get(d, key);
            return v is string ? (string)v : fallback;
        }

        public static List<object> GetList(Dictionary<string, object> d, string key)
        {
            return Get(d, key) as List<object>;
        }

        public static Dictionary<string, object> GetObject(Dictionary<string, object> d, string key)
        {
            return Get(d, key) as Dictionary<string, object>;
        }

        public static int[] ToIntArray(List<object> list)
        {
            if (list == null) return null;
            var a = new int[list.Count];
            for (int k = 0; k < a.Length; k++) a[k] = (int)Math.Round((double)list[k]);
            return a;
        }
    }
}
