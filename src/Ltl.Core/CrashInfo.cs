// Everything the Lab knows of one crash, as one answer (crash_info): a run's (its files in Results\Internal, or kept in its results
// folder) or a Play session's (PlayRecord).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    static class CrashInfo
    {
        const int Rows = 60;   // (the last minute, a reading a second)
        public static D Of(string label, string build, int logLines)
        {
            if (label != null) return Run(label, logLines); if (build != null) return Play(build, logLines);
            var run = Directory.Exists(Lab.Results) ? new DirectoryInfo(Lab.Results).EnumerateFiles("*-crash.txt").Where(f => !f.Name.EndsWith("-gpu-crash.txt")).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() : null; var play = Sessions("*").FirstOrDefault();
            if (run == null && play == null) return null;
            return play == null || run != null && run.LastWriteTimeUtc > File.GetLastWriteTimeUtc(Path.Combine(play, "crash.txt")) ? Run(run.Name.Substring(0, run.Name.Length - "-crash.txt".Length), logLines) : Session(play, logLines);
        }
        static IEnumerable<string> Sessions(string build)
        {
            var dir = Lab.R("play"); if (!Directory.Exists(dir)) return new string[0];
            return Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "crash.txt")) && Regex.Match(Path.GetFileName(d), @"^(.+)-\d{8}-\d{6}$") is { Success: true } m && (build == "*" || m.Groups[1].Value.Equals(build, StringComparison.OrdinalIgnoreCase))).OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, "crash.txt")));
        }
        static D Play(string build, int n) => Sessions(build).FirstOrDefault() is string d ? Session(d, n) : null;

        static D Run(string label, int n)
        {
            var kept = Report.RunDir(label); string F(string own, string name) { var f = Lab.R(label + own); return File.Exists(f) || kept == null ? f : Path.Combine(kept, name); }
            var record = F("-crash.txt", "crash.txt"); var card = F("-gpu-crash.txt", "gpu-crash.txt"); if (!File.Exists(record) && !File.Exists(card)) return null;
            var own = new[] { "-ztrx.log", "-ztrx.err" }.Select(x => Lab.R(label + x)).Where(File.Exists).ToList(); if (own.Count == 0 && kept != null) own.Add(Path.Combine(kept, "game-log.txt"));
            var settings = U.Lines(Lab.R(label + "-switches.txt")); if (settings.Length == 0 && SavedResult.ReadReport(label) is object r) settings = Json.L(r, "launcher_settings").Concat(Json.L(r, "extra_settings")).Select(Convert.ToString).ToArray();
            var memory = U.Csv(F("-from-start.csv", "memory-from-start.csv")); if (memory.Count == 0) memory = U.Csv(F("-memory.csv", "memory.csv"));
            return Told("run " + label, record, card, settings, memory, own, n, U.Tail(Lab.R("runner-events.txt"), 2000).Where(l => l.Contains(label + ":")), kept);
        }
        static D Session(string dir, int n)
        {
            var build = Regex.Replace(Path.GetFileName(dir), @"-\d{8}-\d{6}$", "");
            // (the card's record is the build's newest one, so it may be of a later Play: only one written with this session's end)
            var card = Lab.R(Path.Combine("play", build + "-gpu-crash.txt")); if (File.Exists(card) && Math.Abs((File.GetLastWriteTimeUtc(card) - File.GetLastWriteTimeUtc(Path.Combine(dir, "crash.txt"))).TotalMinutes) > 5) card = null;
            return Told($"Play of {build}", Path.Combine(dir, "crash.txt"), card, U.Lines(Path.Combine(dir, "settings.txt")), U.Csv(Path.Combine(dir, "timeline.csv")), new List<string> { dir + ".log" }, n, new string[0], dir);
        }
        // (an answer goes to an agent, and from there who knows where: without the account's and the PC's name, which stand in paths)
        static object NoNames(object o, string[] settings) => o is string s ? BugReport.NoNames(BugReport.Without(settings, new[] { s }).First()) : o is D d ? d.ToDictionary(k => k.Key, k => NoNames(k.Value, settings)) : o is System.Collections.IEnumerable l ? l.Cast<object>().Select(x => NoNames(x, settings)).ToList() : o;
        // No crash, but how the build's newest Play ended: one closed from outside (exit code 1 or -1) is no crash, and looks like one to who asks.
        public static string LastEnd(string build)
        {
            var dir = Lab.R("play"); if (!Directory.Exists(dir)) return "";
            var last = Directory.GetFiles(dir, "session.json", SearchOption.AllDirectories).Select(f => (File: f, S: Json.Parse(U.Read(f)))).Where(x => build == null || string.Equals(Json.S(x.S, "build"), build, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => File.GetLastWriteTimeUtc(x.File)).FirstOrDefault();
            return last.S == null ? "" : $" {(build == null ? "The" : "Its")} newest Play ({Json.S(last.S, "started")}) ended with exit code {Json.S(last.S, "exit_code")}: {Json.S(last.S, "end")}. Its record: {Path.GetRelativePath(Lab.Root, Path.GetDirectoryName(last.File))}.";
        }
        static D Told(string what, string record, string card, string[] settings, IList<Dictionary<string, string>> memory, List<string> logs, int n, IEnumerable<string> events, string folder)
        {
            var lines = U.Lines(record).ToList(); int end = lines.IndexOf(Crash.LastLines); if (end >= 0) lines = lines.Take(end).ToList();   // (the log's end comes below, longer)
            var d = new D { ["of"] = what, ["likely_cause"] = lines.Where(l => l.StartsWith("likely cause: ")).Select(l => l.Substring(14)).FirstOrDefault(), ["crash_record"] = lines };
            if (File.Exists(card ?? "")) d["graphics_card_record"] = U.Lines(card).Take(60).ToList();
            d["settings"] = settings.Select(l => QueueCheck.Key(l) is string k && Community.IsPrivate(k) ? k + "=(private)" : l).ToList(); d["memory_last_minute"] = memory.Skip(Math.Max(0, memory.Count - Rows)).Where((r, i) => i % 5 == 0 || i >= Math.Min(memory.Count, Rows) - 5).Select(r => (object)r.Where(k => k.Value != "").ToDictionary(k => k.Key, k => (object)k.Value)).ToList();
            d["events"] = events.Reverse().Take(25).Reverse().ToList(); foreach (var l in logs) d["end_of_" + Path.GetFileName(l)] = U.Tail(l, n);
            var missing = new List<string>(); if (settings.Length == 0) missing.Add("its settings"); if (memory.Count == 0) missing.Add("its memory"); if (!logs.Any(File.Exists)) missing.Add("the game's log");
            if (!Json.L(d, "events").Any() && what.StartsWith("run ")) missing.Add("the Lab's events about it (its event log goes back only so far)"); if (missing.Count > 0) d["not_kept"] = missing;
            d["folder"] = folder == null ? null : Path.GetRelativePath(Lab.Root, folder) + " (in the Test Lab's folder)";
            return (D)NoNames(d, settings);
        }
    }
}
