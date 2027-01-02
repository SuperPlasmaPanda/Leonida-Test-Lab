// The self-check in several processes at once (`ltl selftest`): each does a part of the checks in folders of its own, and one that
// crashes, hangs or leaves a check out fails the whole.
//   CheckPart    one process' part: which checks are its own, and a file that tells of every one of them
//   CheckParts   the whole: starts the parts, reads those files, and says one result
// Every part walks past every check, so each knows them all: what was checked is compared with that, never with a number kept by hand.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class CheckPart : IDisposable
    {
        public readonly int Number, Of; readonly StreamWriter told; int seen;
        CheckPart(int number, int of, string folder) { Number = number; Of = of; told = new StreamWriter(FileIn(folder)) { AutoFlush = true }; }
        internal static string FileIn(string folder) => Path.Combine(folder, "part.txt");
        // "2/4"; null: that is no part.
        public static CheckPart Asked(string text, string folder) => Regex.Match(text ?? "", @"^(\d{1,2})/(\d{1,2})$") is { Success: true } m && int.Parse(m.Groups[1].Value) is int n && int.Parse(m.Groups[2].Value) is int of && n >= 1 && n <= of ? new CheckPart(n, of, folder) : null;

        // These measure time, the CPU or a video as it plays: one after another in the first part, which does nothing else, so never two of them at once.
        static readonly string[] Alone = { "running: the game is not listed among the other programs", "a session's timeline", "memory from the start: a program that runs", "compiling told by busy threads", "video: ", "linux: a run's video", "linux: a card's files among", "linux: where a game draws" };
        // These wait for seconds, so they are dealt out first, one to each other part; the rest follow by turns. (The flight's two use one program, which the first of them builds.)
        static readonly string[] Slow = { "camera flight: ", "what one left running still says", "linux: a program that left a helper running", "linux: a game whose start script is gone" };
        internal static int PartOf(string name, int index, int of)
        {
            bool Is(string start) => name.StartsWith(start, StringComparison.Ordinal);
            int slow = Array.FindIndex(Slow, Is); return of == 1 || Alone.Any(Is) ? 1 : 2 + (slow >= 0 ? slow : index) % (of - 1);
        }

        // Every check is told of before it runs: when this process dies or hangs in it, the file's last line is its name.
        public bool Mine(string name) { bool mine = PartOf(name, seen, Of) == Number; told.WriteLine($"{(mine ? "start" : "other")}\t{seen}\t{name}"); seen++; return mine; }
        public void Done(bool good, long ms) => told.WriteLine($"{(good ? "ok" : "fail")}\t{seen - 1}\t{ms}");
        // Said only when every check was walked past: never by one that broke off.
        public void End() => told.WriteLine("end\t" + seen);
        public void Dispose() => told.Dispose();
    }

    static class CheckParts
    {
        // How a part ended: what it told of its checks; its exit code, null: it was ended here.
        internal sealed class Ended { public string[] Told = new string[0]; public int? Code; }
        internal sealed class Result
        {
            public int Good, Bad, Known; public List<string> Failed = new List<string>(), Trouble = new List<string>(); public List<(string Name, long Ms)> Took = new List<(string, long)>();
            public bool AllOk => Bad == 0 && Trouble.Count == 0 && Good > 0 && Good == Known;
            public IEnumerable<string> Lines()
            {
                foreach (var t in Took.OrderByDescending(t => t.Ms).Take(5)) yield return $"slow  {t.Ms / 1000.0:0.0} s  {t.Name}";
                foreach (var f in Failed) yield return "FAIL  " + f + " (its reason is above)";
                foreach (var t in Trouble) yield return "FAIL  " + t;
                yield return AllOk ? $"ALL OK ({Good} checks)" : Trouble.Count == 0 ? $"{Bad} FAILED, {Good} ok" : $"NOT ALL CHECKED: {Bad} FAILED, {Good} ok, of {Known} checks";
            }
        }

        internal static Result Judge(IReadOnlyList<Ended> parts)
        {
            var r = new Result(); int most = parts.Max(p => p.Told.Count(l => l.StartsWith("start\t") || l.StartsWith("other\t"))); var names = new SortedDictionary<int, string>(); var ran = new Dictionary<int, int>();
            for (int i = 0; i < parts.Count; i++)
            {
                string part = $"part {i + 1} of {parts.Count}", now = null; bool end = false, failed = false; int last = -1, walked = 0;
                foreach (var l in parts[i].Told.Select(l => l.Split('\t')))
                {
                    if (l[0] == "end") { end = l.Length == 2 && l[1] == walked.ToString(); continue; }
                    if (l.Length != 3 || !int.TryParse(l[1], out int n)) continue;   // (half a line: it died while it wrote)
                    if (l[0] == "start" || l[0] == "other")
                    {
                        walked++; last = n; now = l[0] == "start" ? l[2] : null;
                        if (!names.TryGetValue(n, out var known)) names[n] = l[2]; else if (known != l[2]) r.Trouble.Add($"the parts do not have the same checks: \"{l[2]}\" in {part}, \"{known}\" in another");
                    }
                    else if (now != null && n == last && (l[0] == "ok" || l[0] == "fail"))
                    {
                        ran[n] = ran.GetValueOrDefault(n) + 1; r.Took.Add((now, long.TryParse(l[2], out var ms) ? ms : 0));
                        if (l[0] == "ok") r.Good++; else { r.Bad++; r.Failed.Add(now); failed = true; }
                        now = null;
                    }
                }
                string during = now == null ? "" : $", in the check \"{now}\"";
                if (parts[i].Code == null) r.Trouble.Add($"{part} was ended: it did not go on{during}");
                else if (!end || now != null) r.Trouble.Add($"{part} ended before it was done (exit code {parts[i].Code}){during}");
                else if (walked != most) r.Trouble.Add($"{part} has {walked} checks, another {most}");
                else if (parts[i].Code != (failed ? 1 : 0)) r.Trouble.Add($"{part} ended with exit code {parts[i].Code}");
            }
            r.Known = names.Count; var left = names.Where(n => !ran.ContainsKey(n.Key)).Select(n => n.Value).ToList();
            if (r.Known == 0) r.Trouble.Add("no part had any check");
            if (left.Count > 0) r.Trouble.Add($"{left.Count} of {r.Known} checks were not made: {string.Join("; ", left.Take(5))}{(left.Count > 5 ? "; ..." : "")}");
            foreach (var n in ran.Where(n => n.Value > 1)) r.Trouble.Add($"made {n.Value} times: {names[n.Key]}");
            return r;
        }

        // start: how to start part n, which tells of its checks in the folder it is given. quietMs: one that told of nothing for so long hangs.
        internal static Result Run(int count, Func<int, string, ProcessStartInfo> start, string folder, int quietMs, TextWriter say, Func<bool> stop = null)
        {
            var parts = Enumerable.Range(1, count).Select(n => new Part(n, start, Path.Combine(folder, n.ToString()))).ToList();
            try
            {
                while (parts.Any(p => p.Result == null))
                {
                    foreach (var p in parts.Where(p => p.Result == null)) if (p.Look(quietMs, stop?.Invoke() == true)) say.Write(p.Said);
                    System.Threading.Thread.Sleep(20);
                }
            }
            finally { foreach (var p in parts) p.Close(); }
            return Judge(parts.Select(p => p.Result).ToList());
        }

        sealed class Part
        {
            readonly Process p; readonly U.Heard heard; readonly string file; readonly Stopwatch quiet = Stopwatch.StartNew(); long told = -1;
            public Ended Result; public string Said = "";
            public Part(int n, Func<int, string, ProcessStartInfo> start, string folder)
            {
                Directory.CreateDirectory(folder); file = CheckPart.FileIn(folder); var psi = start(n, folder); psi.UseShellExecute = false; psi.RedirectStandardOutput = psi.RedirectStandardError = true;
                try { p = Process.Start(psi); heard = new U.Heard(p); } catch (System.ComponentModel.Win32Exception e) { Said = $"part {n} did not start: {e.Message}\n"; }
            }
            // True once it is over.
            public bool Look(int quietMs, bool stop)
            {
                if (p == null) { Result = new Ended { Code = -1 }; return true; }
                bool ended = p.HasExited; long now = File.Exists(file) ? new FileInfo(file).Length : 0; if (now != told) { told = now; quiet.Restart(); }
                if (!ended && !stop && quiet.ElapsedMilliseconds < quietMs) return false;
                if (!ended) Close();
                Said = heard.End(5000); Result = new Ended { Code = ended ? p.ExitCode : null, Told = File.Exists(file) ? File.ReadAllLines(file) : new string[0] }; return true;
            }
            // (with everything it started)
            public void Close() { try { if (p != null && !p.HasExited) { p.Kill(true); p.WaitForExit(5000); } } catch (Exception skipped) when (skipped is InvalidOperationException || skipped is System.ComponentModel.Win32Exception) { Diagnostics.Skipped(skipped); } }
        }
    }
}
