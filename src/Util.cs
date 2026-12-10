// Small helpers shared by the window, the runner and the agent: files, CSV, numbers, processes.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class U
    {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Read(string path)
        {
            try { if (!File.Exists(path)) return ""; using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(fs, true)) return r.ReadToEnd().TrimStart('﻿'); }
            catch { return ""; }
        }
        public static string[] Lines(string path)
        {
            var t = Read(path); if (t.Length == 0) return new string[0];
            var a = t.Replace("\r\n", "\n").Split('\n');
            return a[a.Length - 1] == "" ? a.Take(a.Length - 1).ToArray() : a;
        }
        public static string[] Tail(string path, int n) { var l = Lines(path); return l.Skip(Math.Max(0, l.Length - n)).ToArray(); }
        public static string First(string path) { var l = Lines(path); return l.Length > 0 ? l[0].Trim('﻿').Trim() : ""; }
        public static void Write(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, text, new UTF8Encoding(false)); }
        public static void Append(string path, string line)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.AppendAllText(path, line + "\r\n", new UTF8Encoding(false)); } catch { }
        }
        public static void Ascii(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, text, Encoding.ASCII); }

        public static bool TryD(string s, out double v) => double.TryParse((s ?? "").Trim(), NumberStyles.Float, Inv, out v);
        public static double D(string s, double def = 0) => TryD(s, out var v) ? v : def;
        public static string F(double v, string fmt) => v.ToString(fmt, Inv);

        public static double Median(IEnumerable<double> xs)
        {
            var s = xs.OrderBy(x => x).ToList();
            if (s.Count == 0) return 0;
            return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        }

        // CSV: a header row, quoted fields with "" inside.
        public static List<string[]> CsvRows(string text)
        {
            var rows = new List<string[]>(); var cur = new List<string>(); var sb = new StringBuilder(); bool q = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (q) { if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
                else if (c == '"') q = true;
                else if (c == ',') { cur.Add(sb.ToString()); sb.Clear(); }
                else if (c == '\n' || c == '\r') { if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++; cur.Add(sb.ToString()); sb.Clear(); if (!(cur.Count == 1 && cur[0] == "")) rows.Add(cur.ToArray()); cur.Clear(); }
                else sb.Append(c);
            }
            if (sb.Length > 0 || cur.Count > 0) { cur.Add(sb.ToString()); rows.Add(cur.ToArray()); }
            return rows;
        }
        public static List<Dictionary<string, string>> Csv(string path)
        {
            var list = new List<Dictionary<string, string>>();
            var rows = CsvRows(Read(path));
            if (rows.Count == 0) return list;
            var head = rows[0].Select(h => h.Trim('﻿').Trim()).ToArray();
            foreach (var r in rows.Skip(1))
            {
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < head.Length; i++) d[head[i]] = i < r.Length ? r[i] : "";
                list.Add(d);
            }
            return list;
        }
        public static string Get(this Dictionary<string, string> d, string k) => d != null && d.TryGetValue(k, out var v) ? v ?? "" : "";
        public static string CsvField(string s) { s = s ?? ""; return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }

        // KEY=value lines (queue files, switches, settings).
        public static string Key(IEnumerable<string> lines, string key)
        {
            string v = null;
            foreach (var l in lines) { var t = l.Trim('﻿').Trim(); if (t.StartsWith(key + "=", StringComparison.Ordinal)) v = t.Substring(key.Length + 1); }
            return v;
        }

        public static string Leaf(string p) { try { return Path.GetFileName(p.TrimEnd('\\', '/')); } catch { return p; } }
        // A build's own name from a path inside it: the folder under Builds\ (Builds\popstar-rr\Larp\bin -> popstar-rr), else
        // the first folder up that is not a generic one (bin, src, target\release, ...).
        public static string BuildName(string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            var t = p.Replace('/', '\\').TrimEnd('\\');
            var m = System.Text.RegularExpressions.Regex.Match(t, @"\\Builds\\([^\\]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value;
            while (System.Text.RegularExpressions.Regex.IsMatch(Leaf(t) ?? "", "^(bin|src|build|dist|out|x64|release|debug|target|app)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            { string up; try { up = Path.GetDirectoryName(t); } catch { break; } if (string.IsNullOrEmpty(up) || up.Length <= 3) break; t = up; }
            return Leaf(t);
        }

        // A program started with no window; its output (stdout + stderr) returned.
        public static string Run(string exe, string args, string dir = null, int timeoutMs = 60000)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                if (dir != null) psi.WorkingDirectory = dir;
                using (var p = Process.Start(psi))
                {
                    var so = p.StandardOutput.ReadToEndAsync(); var se = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                    return so.Result + se.Result;
                }
            }
            catch (Exception e) { return "error: " + e.Message; }
        }
        public static void Open(string target, string args = null)
        {
            try { var psi = new ProcessStartInfo(target) { UseShellExecute = true }; if (args != null) psi.Arguments = args; Process.Start(psi); } catch { }
        }
        // Ends the games this program started itself (OwnGames): never one the person started, with Play or by hand.
        // One started with administrator rights (a Tracy run) is ended by the helper, which is told which (id and start).
        public static void KillGame()
        {
            var denied = new List<string>();
            foreach (var n in Engine.ProcNames) foreach (var p in Process.GetProcessesByName(n))
            {
                if (n != "victory" && !GameProc(p)) continue;
                if (!OwnGames.Is(p.Id)) continue;   // (the person's game)
                try { p.Kill(); } catch { denied.Add(OwnGames.Ticket(p.Id)); }
            }
            if (denied.Count > 0 && Helper.Running()) Helper.Request("kill", denied, 5000);
        }
        // A game running that this program did not start (Play's, or one started by hand), as "<name>.exe, process <id>";
        // null when there is none. The runner starts no test while there is one: the PC runs one game at a time.
        public static string ForeignGame()
        {
            foreach (var n in Engine.ProcNames) foreach (var p in Process.GetProcessesByName(n))
            {
                if (n != "victory" && !GameProc(p)) continue;
                if (!OwnGames.Is(p.Id)) return $"{p.ProcessName}.exe, process {p.Id}";
            }
            return null;
        }
        public static bool GameRunning() => Engine.ProcNames.Any(n => Process.GetProcessesByName(n).Any(p => n == "victory" || GameProc(p)));
        // (Names like app.exe are common: only one started from the Builds folder or the PS5 game folder counts as the game.)
        public static bool GameProc(Process p)
        {
            try { var f = p.MainModule.FileName; return f.StartsWith(Lab.Builds, StringComparison.OrdinalIgnoreCase) || (Lab.Ps5Dir != "" && f.StartsWith(Lab.Ps5Dir, StringComparison.OrdinalIgnoreCase)) ; } catch { return false; }
        }
        public static string Quote(string s) => "\"" + s + "\"";
    }
}
