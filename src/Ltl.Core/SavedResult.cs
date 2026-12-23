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
        internal double? Low;
        internal object Frames;
        internal bool Counted;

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
        internal static void Forget(string label) => systems.TryRemove(label, out _);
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
            var report = ReadReport(label);
            var stats = Json.At(report, "frames") as Dictionary<string, object>;
            return stats ?? (Json.S(report, "result_schema") == "1" ? null : legacy());
        }

        internal static SavedResult FromReport(object report)
        {
            if (report == null) return null;
            var frames = Json.At(report, "frames");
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
                Counted = Json.B(report, "counted")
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
                var report = ReadReport(label);
                if (Json.S(report, "result_schema") == "1")
                {
                    var saved = FromReport(report);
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
                    Label = label, Mode = info.Mode, Build = info.Build, Why = info.Why, When = row.Get("when"),
                    Result = row.Get("result") ?? "", Tools = RunTools.Of(label),
                    Fps = route != null ? Math.Round(1000 / route.Median, 2) : pm != null ? pm[0] : fps,
                    Low = route?.Low ?? (pm != null ? (double?)pm[1] : null),
                    Method = route != null ? "RouteBench" : pm != null ? FrameTimer.Of(label) : "Window title",
                    Counted = true
                };
            }
        }
    }
}
