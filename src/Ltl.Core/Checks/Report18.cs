// Regression checks for GitHub issue #18: the guard compares only runs that are like for like (the same timed seconds,
// work, console mode, frame timer and capture tools) and never reads a number a run did not record as 0; ab_summary
// gives no verdict across console modes, timers, or runs whose work was not recorded. Run by --regression.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    static class Report18Checks
    {
        static RunKind K(string label, int seconds, string console = "Series X", string method = "PresentMon", string tools = "") =>
            new RunKind { Label = label, Work = $"v1/route/{seconds}/r/s/1", Console = console, Method = method, Tools = tools };

        static void Fake(string label, double fps, string console = "Series X", string method = "PresentMon", string work = "v1/route/30/x/y/1")
        {
            U.Write(Lab.R(label + "-status.txt"), "done: external: timed by PresentMon for 30 s from the deck (60 s)");
            var dir = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)); Directory.CreateDirectory(dir);
            U.Write(Path.Combine(dir, "run.json"), Json.Write(new D
            {
                ["result_schema"] = 1, ["label"] = label, ["console"] = console, ["counted"] = true, ["method"] = method, ["tool_set"] = "",
                ["measurement"] = new D { ["key"] = work },
                ["frames"] = new D { ["fps_average"] = fps, ["fps_median"] = fps, ["fps_1pct_low"] = fps - 5 }
            }));
        }
        static D Sum(params string[] labels) => AbSummary.Run(labels.ToList(), new HashSet<string>(labels.Where(l => l.StartsWith("ref-", StringComparison.OrdinalIgnoreCase))), null, 0.5, 5, null, false);
        static string Call(D o) => Json.S(Json.At(Json.At(o, "means"), "difference_test_minus_reference"), "real_or_noise");

        internal static void Run(Action<string, Action> step)
        {
            step("report #18: the guard sets only like-for-like runs side by side", () =>
            {
                var refs = new List<RunKind> { K("ref-1", 30), K("ref-2", 30), K("ref-3", 30) };
                var mine = new List<RunKind> { K("new-1", 60), K("new-2", 60), K("new-3", 60) };
                if (Guard.Match(mine, refs, "new", "ref", out _, out _, out _) == null) throw new Exception("60 s runs were set against 30 s runs");
                foreach (var other in new[] { K("new-x", 30, console: "Series S"), K("new-x", 30, method: "Window title"), K("new-x", 30, tools: "WPR") })
                    if (Guard.Match(new List<RunKind> { other }, refs, "new", "ref", out _, out _, out _) == null) throw new Exception($"{other.Console}/{other.Method}/{other.Tools} matched Series X/PresentMon/no tools");
                mine = new List<RunKind> { K("new-1", 30), K("new-2", 60), K("new-3", 30) };
                var why = Guard.Match(mine, refs, "new", "ref", out var m, out var r, out var left);
                if (why != null || string.Join(",", m) != "new-1,new-3" || r.Count != 3 || !left) throw new Exception($"mixed runs: {why}; {string.Join(",", m)}; {r.Count} refs; left out {left}");
                var unknown = new List<RunKind> { new RunKind { Label = "old", Console = "Series X", Method = "PresentMon", Tools = "" } };
                if (Guard.Match(unknown, refs, "new", "ref", out _, out _, out _) == null) throw new Exception("a run without recorded work was matched");
            });
            step("report #18: a number a run did not record is not 0", () =>
            {
                if (!double.IsNaN(Guard.AverageOf(new string[] { null, "", "NA" }))) throw new Exception("missing numbers read as a value");
                if (Guard.AverageOf(new[] { null, "25", "NA", "25" }) != 25 || Guard.AverageOf(new[] { "0" }) != 0) throw new Exception("recorded numbers misread");
                var c = Guard.Higher("1% low fps", Guard.AverageOf(new string[] { null }), 25, 1);
                if (c.Verdict != null) throw new Exception("a missing 1% low was judged: " + c.Verdict);
                if (Guard.Overall(new List<Guard.Check> { Guard.Higher("fps", 30, 30, 1), c, Guard.Lower("stutters", Guard.AverageOf(new string[] { null }), 2, 1) }).StartsWith("better")) throw new Exception("missing stutters read as an improvement");
            });
            step("report #18: ab_summary gives no verdict across consoles, timers or unrecorded work", () =>
            {
                string s = "r18" + Guid.NewGuid().ToString("N").Substring(0, 6);
                Fake(s + "-a", 33); Fake(s + "-b", 33.1); Fake(s + "-c", 33.2); Fake("ref-" + s + "-a", 30); Fake("ref-" + s + "-b", 30.1); Fake("ref-" + s + "-c", 30.2);
                var labels = new[] { s + "-a", "ref-" + s + "-a", s + "-b", "ref-" + s + "-b", s + "-c", "ref-" + s + "-c" };
                if (Call(Sum(labels)) != "real") throw new Exception("the matched set lost its verdict: " + Call(Sum(labels)));
                Fake(s + "-a", 33, console: "Series S"); Fake(s + "-b", 33.1, console: "Series S"); Fake(s + "-c", 33.2, console: "Series S");
                var o = Sum(labels); if (Call(o) != "not comparable" || Json.B(o, "trusted")) throw new Exception("Series S against Series X: " + Json.S(o, "verdict"));
                Fake(s + "-a", 33, work: null); Fake(s + "-b", 33.1, work: null); Fake("ref-" + s + "-a", 30, work: null); Fake("ref-" + s + "-b", 30.1, work: null); Fake(s + "-c", 33.2, work: null); Fake("ref-" + s + "-c", 30.2, work: null);
                o = Sum(labels); if (Call(o) != "not comparable" || Json.B(o, "trusted")) throw new Exception("no recorded work: " + Json.S(o, "verdict"));
                Fake(s + "-a", 33); Fake(s + "-b", 33.1, method: "Window title"); Fake(s + "-c", 33.2); Fake("ref-" + s + "-a", 30); Fake("ref-" + s + "-b", 30.1); Fake("ref-" + s + "-c", 30.2);
                o = Sum(labels); if (Call(o) == "real" || Json.B(o, "trusted")) throw new Exception("a run saved as timed by the window title was used: " + Json.S(o, "verdict"));
            });
        }
    }
}
