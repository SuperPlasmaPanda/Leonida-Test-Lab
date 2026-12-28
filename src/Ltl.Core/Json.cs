// JSON in and out (no outside library).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Ltl
{
    public static class Json
    {
        public static string Write(object o, bool indent = true) { var sb = new StringBuilder(); W(sb, o, indent ? 0 : -1); return sb.ToString(); }
        static void Nl(StringBuilder sb, int lvl) { if (lvl < 0) return; sb.Append('\n'); sb.Append(' ', lvl * 2); }
        static void W(StringBuilder sb, object o, int lvl)
        {
            int nx = lvl < 0 ? -1 : lvl + 1;
            switch (o)
            {
                case null: sb.Append("null"); return;
                case string s: Str(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case double d: sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : (d == 0 ? 0 : d).ToString("R", CultureInfo.InvariantCulture)); return;   // (0 for -0, which .NET 10 writes as "-0")
                case float f: W(sb, (double)f, lvl); return;
                case int _: case long _: case short _: case byte _: case uint _: case ulong _: case decimal _: sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture)); return;
                case DateTime dt: Str(sb, dt.ToString("s")); return;
                case IDictionary dict:
                    {
                        sb.Append('{'); bool first = true;
                        foreach (DictionaryEntry e in dict) { if (!first) sb.Append(','); first = false; Nl(sb, nx); Str(sb, Convert.ToString(e.Key)); sb.Append(lvl < 0 ? ":" : ": "); W(sb, e.Value, nx); }
                        if (!first) Nl(sb, lvl); sb.Append('}'); return;
                    }
                case IEnumerable en:
                    {
                        sb.Append('['); bool first = true;
                        foreach (var x in en) { if (!first) sb.Append(','); first = false; Nl(sb, nx); W(sb, x, nx); }
                        if (!first) Nl(sb, lvl); sb.Append(']'); return;
                    }
                default: Str(sb, o.ToString()); return;
            }
        }
        static void Str(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break; case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break; case '\r': sb.Append("\\r"); break; case '\t': sb.Append("\\t"); break;
                    default: if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4")); else sb.Append(c); break;
                }
            }
            sb.Append('"');
        }

        // Parsed: Dictionary<string, object>, List<object>, string, double, bool, null.
        public static object Parse(string s) { int i = 0; var v = V(s, ref i); return v; }
        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
        static object V(string s, ref int i)
        {
            Ws(s, ref i); if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>(StringComparer.Ordinal); i++;
                Ws(s, ref i); if (i < s.Length && s[i] == '}') { i++; return d; }
                while (i < s.Length) { Ws(s, ref i); var k = (string)V(s, ref i); Ws(s, ref i); i++; d[k] = V(s, ref i); Ws(s, ref i); if (i < s.Length && s[i] == ',') { i++; continue; } i++; break; }
                return d;
            }
            if (c == '[')
            {
                var l = new List<object>(); i++;
                Ws(s, ref i); if (i < s.Length && s[i] == ']') { i++; return l; }
                while (i < s.Length) { l.Add(V(s, ref i)); Ws(s, ref i); if (i < s.Length && s[i] == ',') { i++; continue; } i++; break; }
                return l;
            }
            if (c == '"')
            {
                var sb = new StringBuilder(); i++;
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        i++; char e = s[i];
                        switch (e) { case 'n': sb.Append('\n'); break; case 'r': sb.Append('\r'); break; case 't': sb.Append('\t'); break; case 'b': sb.Append('\b'); break; case 'f': sb.Append('\f'); break;
                            case 'u': if (i + 4 >= s.Length) throw new FormatException("a short \\u escape"); sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; break; default: sb.Append(e); break; }
                    }
                    else sb.Append(s[i]);
                    i++;
                }
                i++; return sb.ToString();
            }
            if (s.Length - i >= 4 && s.Substring(i, 4) == "true") { i += 4; return true; }
            if (s.Length - i >= 5 && s.Substring(i, 5) == "false") { i += 5; return false; }
            if (s.Length - i >= 4 && s.Substring(i, 4) == "null") { i += 4; return null; }
            int st = i; while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            double.TryParse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture, out var num);
            if (i == st) i++;
            return num;
        }
        // Helpers for parsed objects.
        public static object At(object o, string key) => o is Dictionary<string, object> d && d.TryGetValue(key, out var v) ? v : null;
        public static string S(object o, string key) { var v = At(o, key); return v == null ? null : v is double d ? d.ToString(CultureInfo.InvariantCulture) : v is bool b ? (b ? "true" : "false") : v.ToString(); }
        public static double? N(object o, string key) { var v = At(o, key); if (v is double d) return d; if (v is int or long) return Convert.ToDouble(v); if (v is string s && U.TryD(s, out var x)) return x; return null; }   // (a whole number: only in what this program made itself, not in what was read)
        public static bool B(object o, string key, bool def = false) { var v = At(o, key); if (v is bool b) return b; if (v is string s) return s == "true" || s == "1"; if (v is double d) return d != 0; return def; }
        public static List<object> L(object o, string key) => At(o, key) as List<object> ?? new List<object>();
    }
}
