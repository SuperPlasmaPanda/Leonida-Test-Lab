// How far a build is with making its shaders: read from what its own program writes, its processor time and what its cache
// grew by. A test's preparation (BuildPrep.cs), its warm-up run while the game itself goes on making them (RunnerMeasure.cs) and Play's
// Warm up (PlayShaders.cs) each feed one; the window draws it.
//
// Nothing is guessed: a build that gives no total has no percent and no time left, only what it made so far. Time left is of
// the step going on alone, from how fast that step went in the last minutes: what a later step holds is not known before it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public enum ShaderStep { Starting, Finding, Translating, Pipelines, Making }   // (Making: a count that does not say of what)

    public sealed class CompileProgress : IDisposable
    {
        // The one going on now; null: none.
        public static CompileProgress Now => now;
        // A program that only makes shaders: not done until it ended by itself without an error.
        public bool Failed;
        static volatile CompileProgress now;

        // ---------------- what the program wrote ----------------
        public readonly struct Said
        {
            public double Work { get; init; } = -1;   // (percent of the work done, where the build tells it beside its count: some shaders take far longer than others)
            public readonly ShaderStep Step; public readonly double Files, Done, Total, Left;   // (Finding: Files read, Total found so far. Left: only what is still to make was told; -1: it was not)
            public Said(ShaderStep step, double files = 0, double done = 0, double total = 0, double left = -1) { Step = step; Files = files; Done = done; Total = total; Left = left; }
            public double Percent => Step < ShaderStep.Translating || Total <= 0 ? -1 : Work >= 0 ? Work : Done / Total * 100;
        }
        // From the last lines: "N / M" or "N of M" (any build), a larp fork's "unique shaders: M, processed: N" (and "files
        // scanned" while it still finds them), or how many are still to make ("50749 being made", in a line about shaders or pipelines).
        // A count stands on its own: the numbers inside another value ("structure_views=t248=1/48", a date) are none.
        const string CountName = @"(?<![\w=./:,-])|(?<=\b(?:shaders?|pipelines?|progress|processed|compiled|done)[=:])";
        static readonly Regex CountRx = new Regex($@"(?:{CountName})(\d[\d,]*)\s*(?:/|of)\s*(\d[\d,]*)(?![\d,/])(?!\s*(?:ms|s|MB|GB|fps)\b)", RegexOptions.IgnoreCase);
        static readonly Regex LeftRx = new Regex(@"(?<![\w=./:,-])(\d[\d,]*)\s+(?:(?:shaders?|pipelines?)\s+)?(?:being (?:made|compiled|built)|(?:left|still) to (?:make|compile|build)|remaining|pending)\b", RegexOptions.IgnoreCase);
        static readonly Regex WorkRx = new Regex(@"(?<![\w.])(\d+(?:\.\d+)?)\s*% of the work\b", RegexOptions.IgnoreCase);
        static string LineAt(string tail, int at) { int start = tail.LastIndexOf('\n', at) + 1, end = tail.IndexOf('\n', at); return tail.Substring(start, (end < 0 ? tail.Length : end) - start); }
        static bool Has(string line, string word) => line.Contains(word, StringComparison.OrdinalIgnoreCase);
        // inGame: a game's own log counts all kinds of things, so only one right beside the word ("3,436 of 83,489 pipelines") is
        // of its shaders, and what it says is left goes before any count.
        public static Said Read(string tail, bool inGame = false)
        {
            tail = tail ?? "";
            double n(string s) => double.Parse(s.Replace(",", ""), U.Inv);
            bool named(Match m) { var l = LineAt(tail, m.Index); return Has(l, "pipeline") || Has(l, "shader"); }
            bool beside(Match m) { int from = Math.Max(tail.LastIndexOf('\n', m.Index) + 1, m.Index - 24), to = Math.Min(tail.Length, m.Index + m.Length + 24); var near = tail.Substring(from, to - from); return Has(near, "pipeline") || Has(near, "shader"); }
            bool usable(Match m) => n(m.Groups[2].Value) > 0 && n(m.Groups[1].Value) <= n(m.Groups[2].Value) && (!inGame || beside(m));
            var counts = CountRx.Matches(tail).LastOrDefault(usable);
            // (a line with several counts begins with how far it is: "4 of 9 compiled ..., 5 of 14 were there" (Hustler))
            if (counts != null) { int from = tail.LastIndexOf('\n', counts.Index) + 1; counts = CountRx.Matches(tail).First(m => m.Index >= from && usable(m)); }
            var left = LeftRx.Matches(tail).LastOrDefault(named);
            var unique = Regex.Matches(tail, @"unique shaders:\s*(\d+),\s*processed:\s*(\d+)").Cast<Match>().LastOrDefault();
            var files = Regex.Matches(tail, @"files scanned:\s*(\d+)").Cast<Match>().LastOrDefault();
            // (in the game's own log only within one stage: a count of the next stage is newer than what the one before had left)
            string stage(Match m) => Has(LineAt(tail, m.Index), "pipeline") ? "pipelines" : "shaders";
            if (left != null && (inGame && !(counts != null && counts.Index > left.Index && stage(counts) != stage(left)) || left.Index > Math.Max(counts?.Index ?? -1, unique?.Index ?? -1))) return new Said(Has(LineAt(tail, left.Index), "pipeline") ? ShaderStep.Pipelines : ShaderStep.Translating, left: n(left.Groups[1].Value));
            if (unique != null && (counts == null || unique.Index > counts.Index))
            {
                double total = n(unique.Groups[1].Value), done = n(unique.Groups[2].Value);
                // (while it still reads files the total keeps growing: no percent until it is known)
                return total <= 0 || (files != null && files.Index >= unique.Index - 200)
                    ? new Said(ShaderStep.Finding, files != null ? n(files.Groups[1].Value) : 0, 0, total) : new Said(ShaderStep.Translating, 0, done, total);
            }
            if (counts != null)
            {
                double done = n(counts.Groups[1].Value), total = n(counts.Groups[2].Value);
                int start = tail.LastIndexOf('\n', counts.Index) + 1; var line = tail.Substring(start, counts.Index - start);
                return new Said(Has(line, "pipeline") ? ShaderStep.Pipelines : Has(line, "shader") ? ShaderStep.Translating : ShaderStep.Making, 0, done, total) { Work = WorkRx.Match(LineAt(tail, counts.Index)) is { Success: true } w ? Math.Min(100, n(w.Groups[1].Value)) : -1 };
            }
            return new Said(ShaderStep.Starting);
        }
        public static string Short(double v) => v >= 10000 ? (v / 1000).ToString(v >= 100000 ? "0" : "0.#", U.Inv) + "k" : v.ToString("N0", U.Inv);
        // A step and its numbers in a few words, for a line of text.
        public static string Words(ShaderStep step) => step switch { ShaderStep.Finding => "Finding shaders", ShaderStep.Translating => "Translating shaders", ShaderStep.Pipelines => "Making pipelines", ShaderStep.Making => "Warming shaders", _ => "Starting" };
        public static string Numbers(Said s) => s.Step == ShaderStep.Starting ? "" : s.Step == ShaderStep.Finding ? (s.Files > 0 ? $"{Short(s.Files)} files read · " : "") + $"{Short(s.Total)} found" : $"{Short(s.Done)} of {Short(s.Total)}";

        // ---------------- what the window shows ----------------
        // A moment's picture of it, for the window's thread. Null: not known.
        public sealed class View
        {
            public string Build; public Said At; public List<Said> Steps = new List<Said>();   // (Steps: each one seen so far, the last being the one going on)
            public double Minutes; public double? MinutesLeft, PerMinute, ThreadsBusy, MadeGb, MadeMbLastMinute, FreeGb; public int Threads; public bool LowMemory; public string Log;
            public bool InGame; public double Begun;   // (InGame: the game itself is making them. Begun: by Runner.Clock)
        }
        public View Look() { lock (gate) return view; }

        const double Window = 120, Warmed = 20;   // (speed over the last two minutes, and not before 20 s of a step were seen)
        // A share of the work is the build's own guess, slowest shaders first: in two whole runs of Hustler 2 the rest went up to nine times faster
        // than the start (28 minutes told, 6 left). From three quarters on it was at most 2 minutes off, so no time left is told before.
        const double Tellable = 75;
        // In the game: shown from this much on (a game whose shaders are there makes a few too), until nothing was made for a minute and a half.
        const double ManyLeft = 200, ManyBytes = 20 << 20, Idle = 90;
        readonly object gate = new object(); readonly string build, log, err, disk; readonly double begun, madeBefore; readonly bool inGame, ownCache; readonly CacheWatch cache; double most, changedAt; long bytesWhenHidden, bytesBefore;
        readonly List<Said> steps = new List<Said>(); readonly List<(double At, double Done)> pace = new List<(double, double)>(), workPace = new List<(double, double)>(); readonly List<(double At, long Bytes)> made = new List<(double, long)>(); readonly List<(double At, double Cpu)> cpu = new List<(double, double)>();
        View view;

        // folders: where the build keeps its shaders. log, err: the files its program writes to.
        public CompileProgress(string build, string log, string err, IEnumerable<string> folders)
        {
            this.build = build; this.log = log; this.err = err; begun = Runner.Clock; var where = folders.Where(f => !string.IsNullOrEmpty(f)).ToList(); disk = where.FirstOrDefault() ?? Lab.Cache;
            cache = new CacheWatch(where); ownCache = true; view = new View { Build = build, Threads = Environment.ProcessorCount, Log = log, Begun = begun }; Failed = true; now = this;
        }
        // The game itself, open for its warm-up run: many builds make most of their shaders only then. before: what was made for this
        // test beforehand (null: nothing), which its time and size go on from. It is the one going on (Now) only while there is much to make.
        internal CompileProgress(string build, string log, string err, CacheWatch cache, View before)
        {
            this.build = build; this.log = log; this.err = err; this.cache = cache; inGame = true; begun = before?.Begun ?? Runner.Clock; madeBefore = before?.MadeGb ?? 0; disk = cache?.Folders.FirstOrDefault() ?? Lab.Cache;
            view = new View { Build = build, Threads = Environment.ProcessorCount, Log = log, Begun = begun, InGame = true };
        }
        public void Dispose() { if (ReferenceEquals(now, this)) now = null; if (ownCache) cache.Dispose(); }

        // Reads everything anew, every few seconds, for the program pid.
        public View Follow(int pid)
        {
            double? cpuS = null, free = null;
            try { using var p = Process.GetProcessById(pid); cpuS = p.TotalProcessorTime.TotalSeconds; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            try { if (disk != null) free = new DriveInfo(Paths.Drive(disk)).AvailableFreeSpace / 1073741824.0; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return Add(Runner.Clock, Tail(), cpuS, cache?.ShaderBytes ?? -1, free);
        }
        // Some builds write their progress to the error stream: the ends of both, the one written last at the end.
        string Tail()
        {
            try
            {
                return string.Join("\n", new[] { log, err }.Where(f => File.Exists(f) && new FileInfo(f).Length > 0).OrderBy(File.GetLastWriteTimeUtc).Select(End));
            }
            catch (IOException skipped) { Diagnostics.Skipped(skipped); return ""; }
        }
        // (a game writes much between two counts: more of its log is read)
        string End(string file)
        {
            int most = inGame ? 32768 : 4096; using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); if (fs.Length > most) fs.Seek(-most, SeekOrigin.End);
            return new StreamReader(fs).ReadToEnd().Replace("\r", "\n");
        }

        // One reading at the time at (seconds). bytes: shaders made so far, -1: not known.
        internal View Add(double at, string tail, double? cpuS, long bytes, double? freeGb)
        {
            var said = Read(tail, inGame);
            // (its last lines name no count for a moment, a warning between two of them: the step going on stays)
            if (said.Step == ShaderStep.Starting && steps.Count > 0) said = steps[steps.Count - 1];
            // (only what is left is told: the most there ever was to make is the whole, and grows while the build still finds more)
            var last = steps.Count > 0 ? steps[steps.Count - 1] : new Said(ShaderStep.Starting);
            if (last.Step != said.Step) most = 0;
            bool more = false;
            if (said.Left > 0 || (said.Left == 0 && most > 0)) { more = said.Left > most; most = Math.Max(most, said.Left); said = new Said(said.Step, 0, most - said.Left, most, said.Left); }
            else if (said.Left == 0) said = steps.Count > 0 ? steps[steps.Count - 1] : new Said(ShaderStep.Starting);
            bool another = last.Step != said.Step || more || (said.Left < 0 && said.Done < last.Done);
            if (changedAt == 0 || last.Done != said.Done || last.Total != said.Total || bytes > bytesBefore) changedAt = at; bytesBefore = Math.Max(bytesBefore, bytes);
            if (said.Step != ShaderStep.Starting)
            {
                if (another) { pace.Clear(); workPace.Clear(); steps.RemoveAll(s => s.Step == said.Step); steps.Add(said); } else steps[steps.Count - 1] = said;
                pace.Add((at, said.Done)); Keep(pace, x => x.At, at); if (said.Work >= 0)
                {
                    // (whole percents: over 5 of them at least, or a slow one would seem to stand still)
                    workPace.Add((at, said.Work)); while (workPace.Count > 2 && at - workPace[1].At >= Window && said.Work - workPace[1].Done >= 5) workPace.RemoveAt(0);
                }
            }
            var v = new View { Build = build, At = said, Steps = steps.ToList(), Minutes = (at - begun) / 60, Begun = begun, InGame = inGame, Threads = Environment.ProcessorCount, FreeGb = freeGb, Log = log, LowMemory = tail.Contains("Low available RAM", StringComparison.OrdinalIgnoreCase) };
            // (a count beside its share of the work goes in jumps, thousands and then a handful: no speed to show)
            if (said.Work >= 0) v.MinutesLeft = said.Work >= Tellable && PerMinute(workPace) is double share ? (100 - said.Work) / share : null;
            else if (said.Step >= ShaderStep.Translating && PerMinute(pace) is double speed) { v.PerMinute = speed; v.MinutesLeft = (said.Total - said.Done) / speed; }
            if (cpuS != null)
            {
                cpu.Add((at, cpuS.Value)); while (cpu.Count > 2 && at - cpu[1].At >= 10) cpu.RemoveAt(0);
                if (cpu.Count > 1 && cpu[^1].At > cpu[0].At) v.ThreadsBusy = Math.Max(0, Math.Min(v.Threads, (cpu[^1].Cpu - cpu[0].Cpu) / (cpu[^1].At - cpu[0].At)));
            }
            if (bytes >= 0)
            {
                made.Add((at, bytes)); while (made.Count > 2 && at - made[1].At >= 60) made.RemoveAt(0);
                v.MadeGb = madeBefore + bytes / 1073741824.0; if (made[^1].At - made[0].At >= 55) v.MadeMbLastMinute = (made[^1].Bytes - made[0].Bytes) / 1048576.0;
            }
            lock (gate) view = v; if (inGame) Show(at, said.Left > 0 ? said.Left : said.Total - said.Done, bytes); return v;
        }
        // In the game: is there so much to make that the window tells it?
        void Show(double at, double left, long bytes)
        {
            bool shown = ReferenceEquals(now, this);
            if (shown && at - changedAt >= Idle) { now = null; bytesWhenHidden = bytes; }
            else if (!shown && at - changedAt < Idle && (left >= ManyLeft || bytes - bytesWhenHidden >= ManyBytes)) now = this;
        }
        // How fast the step goes, null: not known yet. Many at once, far above its usual speed, are not counted: a build that sets some aside
        // or finds them already made was not that fast (VODKA 0.9.1 went down by 2,700 within 10 s, 200 a minute before it).
        static double? PerMinute(List<(double At, double Done)> pace)
        {
            if (pace.Count < 2 || pace[^1].At - pace[0].At < Warmed) return null;
            var parts = new List<(double S, double N)>(); var from = pace[0]; foreach (var p in pace) if (p.Done != from.Done) { parts.Add((p.At - from.At, p.Done - from.Done)); from = p; }
            double rest = pace[^1].At - from.At, s = parts.Sum(x => x.S), n = parts.Sum(x => x.N);
            if (parts.Count >= 4)
            {
                double usual = parts.Select(x => x.N / x.S).OrderBy(x => x).ElementAt(parts.Count / 2); if (usual > 0) { var kept = parts.Where(x => x.N / x.S <= 10 * usual).ToList(); s = kept.Sum(x => x.S); n = kept.Sum(x => x.N); }
            }
            return n > 0 ? n / (s + rest) * 60 : null;
        }
        static void Keep<T>(List<T> list, Func<T, double> when, double at) { while (list.Count > 2 && at - when(list[1]) >= Window) list.RemoveAt(0); }

        // The same as one line, for the status of a test (its bar at the top, an agent's queue).
        public static string Line(View v) => v.At.Step == ShaderStep.Starting ? $"{v.Minutes:0} min" : $"{Words(v.At.Step).ToLowerInvariant()}, {Numbers(v.At)}" + (v.At.Percent >= 0 ? $", {Math.Floor(v.At.Percent):0}%" : "") + (v.MinutesLeft != null ? $", {Left(v.MinutesLeft.Value)} left" + (v.InGame ? "" : " in this step") : "") + $", {v.Minutes:0} min so far";
        public static string Left(double minutes) => minutes < 1 ? "under a minute" : minutes < 90 ? $"about {Math.Ceiling(minutes):0} min" : $"about {minutes / 60:0.#} hours";
    }
}
