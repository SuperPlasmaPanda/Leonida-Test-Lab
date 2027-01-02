// The video of a run, filmed by the Lab (Film.cs, VIDEO=1) or by something outside it. A small file, video.txt, in the run's folder beside
// run.json says which it is:
//   FILE=<an .mp4: a full path, or one from the Lab's own folder>
//   START=<the second of the video at which the timed part begins>
//   SECONDS=<how much of the timed part is in it>
//   ZONES=<as zones= in the run's -timed.txt, for a test of several parts: "from-to from-to", in seconds after START>
// With no such file, or when its video is gone, the run has no video and nothing in the Lab says so.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    public sealed class RunVideo
    {
        public const string Note = "video.txt";
        public string File; public double Start; public DateTime When;
        public string Label, Build, Test;   // (the run, the build it was of, and which test it was: by its run.json)
        // The parts of the test that are in the video, in its own seconds.
        public List<(double From, double To)> Parts = new List<(double From, double To)>();

        public static RunVideo Of(string runDir)
        {
            var note = Path.Combine(runDir, Note); if (!System.IO.File.Exists(note)) return null;
            var v = Read(U.Lines(note).ToArray(), Lab.Root); if (v == null || !System.IO.File.Exists(v.File)) return null;
            var run = Json.Parse(U.Read(Path.Combine(runDir, "run.json"))); v.Label = Json.S(run, "label"); v.Build = BugReport.UsedBuild(run); v.Test = Json.S(run, "route") is { Length: > 0 } route ? route : "deck-spin";
            v.When = System.IO.File.GetLastWriteTimeUtc(v.File); return v;
        }
        // What such a file says, as Read reads it. (A video in the Lab's own folder by its place in there: the Lab may be moved)
        internal static List<string> Lines(string file, string root, double start, double seconds, List<(double From, double To)> zones)
        {
            var l = new List<string> { "FILE=" + (Paths.In(file, root) ? Path.GetRelativePath(root, file) : file), FormattableString.Invariant($"START={start:0.000}"), FormattableString.Invariant($"SECONDS={seconds:0.000}") };
            if (zones.Count > 0) l.Add("ZONES=" + string.Join(" ", zones.Select(z => FormattableString.Invariant($"{z.From:0.000}-{z.To:0.000}")))); return l;
        }
        // Null: it names no video the Lab would open.
        internal static RunVideo Read(string[] note, string root)
        {
            var file = U.Key(note, "FILE")?.Trim(); if (string.IsNullOrEmpty(file) || !file.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) return null;
            file = file.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            if (file.StartsWith("//") || file.StartsWith(@"\\")) return null;   // (never another PC's: opening it would sign in there)
            if (!U.TryD(U.Key(note, "START"), out var start) || !U.TryD(U.Key(note, "SECONDS"), out var seconds) || start < 0 || seconds <= 0) return null;
            var full = Path.GetFullPath(Path.Combine(root, file));
            if (full.StartsWith(@"\\") || (Uri.TryCreate(full, UriKind.Absolute, out var u) && u.IsUnc)) return null;
            var v = new RunVideo { File = full, Start = start }; var zones = FlightTrim.Zones(note, "ZONES"); if (zones.Count == 0) zones.Add((0, seconds));
            // (a game that crashed: the video ends before the test's last part does)
            foreach (var (from, to) in zones) if (Math.Min(to, seconds) - from > 0.1) v.Parts.Add((start + from, start + Math.Min(to, seconds)));
            return v.Parts.Count == 0 ? null : v;
        }

        // How long each part of a run's test was, by its -timed.txt; none in there: one part.
        internal static List<double> PartsOf(string label, double whole) => FlightTrim.Zones(U.Lines(Lab.R(label + "-timed.txt")).ToArray(), "zones") is { Count: > 0 } z ? z.Select(p => p.To - p.From).ToList() : new List<double> { whole };
        // A second of one run's test in another run of the same test: the same second of the same part (its parts can be a few pictures longer or
        // shorter). From: where that part begins there. null: the two don't have the same parts.
        internal static (double From, double At)? Same(IList<double> parts, IList<double> there, double at)
        {
            if (parts.Count != there.Count || parts.Count == 0) return null; double before = 0; int i = 0; while (i < parts.Count - 1 && at >= parts[i]) { at -= parts[i]; before += there[i++]; }
            return (before, before + Math.Clamp(at, 0, there[i]));
        }

        // Two videos that can be compared: the first of each that show the same test. Null: there are none.
        public static (RunVideo A, RunVideo B)? Pair(IEnumerable<RunVideo> a, IEnumerable<RunVideo> b)
        {
            var second = b.ToList(); foreach (var x in a) if (second.FirstOrDefault(y => y.File != x.File && y.Test == x.Test && y.Parts.Count == x.Parts.Count) is RunVideo y) return (x, y); return null;
        }

        // Every run's video, by the run's folder. (Reads every build's folder: not on the window's thread.)
        public static Dictionary<string, RunVideo> All()
        {
            var all = new Dictionary<string, RunVideo>(StringComparer.OrdinalIgnoreCase); if (!Directory.Exists(Lab.Export)) return all;
            foreach (var build in Directory.EnumerateDirectories(Lab.Export).Where(d => !d.Equals(Lab.Results, StringComparison.OrdinalIgnoreCase)))
                foreach (var run in Directory.EnumerateDirectories(build))
                    try { if (Of(run) is RunVideo v) all[run] = v; } catch (Exception e) { Diagnostics.Log("a run's video", e, run); }
            return all;
        }
    }
}
