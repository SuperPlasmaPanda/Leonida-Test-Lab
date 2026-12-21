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
            return string.Equals(Json.S(data, "label"), label, StringComparison.OrdinalIgnoreCase) ? data : null;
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
