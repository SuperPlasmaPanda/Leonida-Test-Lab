using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    internal sealed class SavedResult
    {
        internal string Label, Mode, Build, Why, When, Result, Method, Tools;
        internal double Fps;
        internal SpinKind Spin;   // (how long a deck spin was timed, and whether the test was locked: LockedTest.cs)
        // Not on the deck's leaderboard: a camera flight, or a run that only has the route benchmark's own numbers.
        internal bool Flown => Spin.Flight || Method == "RouteBench";
        internal double? Low;
        internal object Frames;
        internal bool Counted;
        internal DateTime Started;   // (as its report says; MinValue: it does not, or there is none)
        internal (string Size, string Upscaler) Picture;   // (BoardFacts.Picture; Ranked fills it)
        internal string Work;   // (what was timed, as Measurement.ForRun)

        internal static object ReadReport(string label)
        {
            if (!DiagnosticBundle.ValidLabel(label)) return null;
            var path = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "run.json");
            object data;
            try { data = Json.Parse(U.Read(path)); }
            catch (Exception ex) { Diagnostics.Log("read run report", ex, label); return null; }
            return string.Equals(Json.S(data, "label"), label, StringComparison.OrdinalIgnoreCase) ? RunValid.Judge(data, Path.GetDirectoryName(path)) : null;
        }

        // The system a run ran on, "linux" or "windows", from the PC facts kept with it (a run from before 3.0, or one with no report: Windows).
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> systems = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static string SystemOfRun(string label) => string.IsNullOrEmpty(label) ? "windows" : systems.GetOrAdd(label, l => SystemOfPc(Json.At(ReadReport(l), "pc")));
        internal static void Forget(string label) { systems.TryRemove(label, out _); gameFiles.TryRemove(label, out _); places.TryRemove(label, out _); SceneLog.Forget(label); RunValid.Forget(Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label))); }
        // The numbers of each place a run was timed in (run.json "places"); empty: one place only.
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<object>> places = new System.Collections.Concurrent.ConcurrentDictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase);
        internal static List<object> PlacesOf(string label) => string.IsNullOrEmpty(label) ? new List<object>() : places.TryGetValue(label, out var kept) ? kept : ReadReport(label) is { } report ? places[label] = Json.L(report, "places") : new List<object>();   // (no report yet: asked again)
        // The fingerprint of the game's program a run ran ("": an older run, which did not keep it).
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> gameFiles = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal static string GameFileOf(string label) => gameFiles.TryGetValue(label, out var kept) ? kept : KeepGameFile(label, ReadReport(label));
        static string KeepGameFile(string label, object report) => report == null ? "" : gameFiles[label] = Json.S(report, "game_file") ?? "";
        // A run's report, with what the window asks of every run kept from it, so no report is opened a second time for that.
        static object ReadFor(string label, out DateTime started)
        {
            var report = ReadReport(label); if (!string.IsNullOrEmpty(label)) { systems[label] = SystemOfPc(Json.At(report, "pc")); places[label] = Json.L(report, "places"); }
            if (!DateTime.TryParse(Json.S(report, "started"), U.Inv, System.Globalization.DateTimeStyles.AssumeLocal, out started)) started = DateTime.MinValue; return report;
        }
        public static string SystemOfPc(object pc)
        {
            if (pc == null) return "windows";
            string os = Json.S(pc, "os") ?? ""; if (os.Equals("Linux", StringComparison.OrdinalIgnoreCase)) return "linux"; if (os.StartsWith("Windows", StringComparison.OrdinalIgnoreCase)) return "windows";
            return string.IsNullOrEmpty(Json.S(pc, "windows")) && !string.IsNullOrEmpty(Json.S(pc, "system")) ? "linux" : "windows";
        }
        // The system of the newest of a setup's runs (labels as a leaderboard keeps them, "a|b|c").
        public static string SystemOfRuns(string labels) => SystemOfRun((labels ?? "").Split('|').LastOrDefault(l => l != ""));

        // What timed a run's frames, in words for people. A camera flight has the frame timer's capture since 3.0 (its report
        // then keeps the route benchmark's own numbers beside it); one from before was timed by the route benchmark alone.
        public static string TimedWith(string label) => TimedWith(ReadReport(label), label);
        internal static string TimedWith(object report, string label)
        {
            if (!string.IsNullOrEmpty(Json.S(report, "route")) && Json.At(report, "route_bench") == null) return "the route benchmark";
            if (Json.S(report, "method") == "Window title") return "the game's window title";
            return FrameTimer.Of(label) == FrameTimer.Linux ? "the Test Lab's own frame timer" : "Intel PresentMon";
        }

        internal static Dictionary<string, object> StatsFor(string label, Func<Dictionary<string, object>> legacy)
        {
            var stats = Kept(label, legacy); if (stats == null || stats.ContainsKey("cpu_total_ms")) return stats;
            var own = Lab.R(label + "-telemetry.csv"); Ltl.Frames.CpuTotal(stats, U.Csv(File.Exists(own) ? own : Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "pc-activity.csv")));
            return stats;
        }
        static Dictionary<string, object> Kept(string label, Func<Dictionary<string, object>> legacy)
        {
            var report = ReadReport(label);
            var stats = Json.At(report, "frames") as Dictionary<string, object>;
            if (stats == null) return Json.S(report, "result_schema") == "1" ? null : legacy();
            // (an older run: the numbers its report has not got, from its frames when they are still there)
            if (!stats.ContainsKey("hitches") && legacy() is Dictionary<string, object> now)
                foreach (var k in new[] { "hitches", "fps_slowest_1pct", "frames_over_50ms", "frames_over_100ms", "frames_over_250ms" }) stats[k] = now[k];
            return stats;
        }

        internal static SavedResult FromReport(object report)
        {
            if (report == null) return null;
            var frames = Json.At(report, "frames"); KeepGameFile(Json.S(report, "label") ?? "", report);
            return new SavedResult
            {
                Label = Json.S(report, "label"),
                Mode = Json.S(report, "console") == "Series S" ? "S" : "X",
                Build = Json.S(report, "benchmark_build") ?? Json.S(report, "build"),
                Why = Json.S(report, "why") ?? "",
                When = DateTime.TryParse(Json.S(report, "ended"), out var end) ? end.ToString("HH:mm", U.Inv) : "",
                Result = Json.S(report, "result") ?? "",
                Method = Json.S(report, "method"),
                Tools = Json.S(report, "tool_set") ?? "",
                Fps = U.D(Json.S(frames, "fps_median")),
                Low = U.TryD(Json.S(frames, "fps_1pct_low"), out var low) ? (double?)low : null,
                Frames = frames,
                Counted = Json.B(report, "counted"), Spin = SpinLength.KindOf(report, Json.S(report, "label"))
            };
        }

        // summary.csv remains the compatibility index. Versioned reports take precedence
        // over all summary values, including eligibility. Older runs keep their legacy readers.
        internal static IEnumerable<SavedResult> Ranked()
        {
            var index = U.Csv(Lab.R("summary.csv"));
            foreach (var row in index.GroupBy(r => r.Get("label"), StringComparer.OrdinalIgnoreCase).Select(g => g.Last()))
            {
                var label = row.Get("label");
                var report = ReadFor(label, out var started);
                if (Json.S(report, "result_schema") == "1")
                {
                    var saved = FromReport(report); saved.Started = started; saved.Work = Measurement.Of(report, label); saved.Picture = BoardFacts.Picture(report, label);
                    if ((saved.Counted || saved.Tools.Contains(RunTools.GenFrames)) && saved.Fps > 0) yield return saved;
                    continue;
                }
                if (report != null && RunValid.Reason(report, Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label))) != null) continue;
                if (!U.TryD(row.Get("fps"), out var fps) || fps <= 0) continue;
                var info = Data.Info(label);
                var route = RouteResult.Parse(row.Get("result"));
                var pm = route == null ? Data.PmStats(label) : null;
                yield return new SavedResult
                {
                    Label = label, Started = started, Work = report == null ? Measurement.ForRun(label) : Measurement.Of(report, label), Mode = info.Mode, Build = info.Build, Why = info.Why, When = row.Get("when"),
                    Result = row.Get("result") ?? "", Tools = RunTools.Of(label),
                    Fps = route != null ? Math.Round(1000 / route.Median, 2) : pm != null ? pm[0] : fps,
                    Low = route?.Low1 ?? (pm != null ? (double?)pm[1] : null),
                    Method = route != null ? "RouteBench" : pm != null ? FrameTimer.Of(label) : "Window title",
                    Counted = true, Spin = SpinLength.KindOf(report, label), Picture = BoardFacts.Picture(report, label)
                };
            }
        }
    }
}
