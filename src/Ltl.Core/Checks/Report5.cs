// Regression checks for GitHub issue #5: ab_summary must count each run once, follow a run's saved eligibility, and give
// no verdict for runs that measured different work. Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    static class Report5Checks
    {
        // A finished run with a saved (schema 1) result, timed by PresentMon from the deck.
        static void Fake(string label, double fps, bool counted = true, string work = "v1/deck/30/x/y/1")
        {
            U.Write(Lab.R(label + "-status.txt"), "done: external: timed by PresentMon for 30 s from the deck (60 s)");
            var dir = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)); Directory.CreateDirectory(dir);
            U.Write(Path.Combine(dir, "run.json"), Json.Write(new D
            {
                ["result_schema"] = 1, ["label"] = label, ["console"] = "Series X", ["counted"] = counted, ["method"] = "PresentMon", ["tool_set"] = "",
                ["measurement"] = new D { ["key"] = work },
                ["frames"] = new D { ["fps_average"] = fps, ["fps_median"] = fps, ["fps_1pct_low"] = fps - 5 }
            }));
        }
        static D Sum(params string[] labels) => AbSummary.Run(labels.ToList(), new HashSet<string>(labels.Where(l => l.StartsWith("ref-", StringComparison.OrdinalIgnoreCase))), null, 0.5, 5, null, false);
        static string Call(D o) => Json.S(Json.At(Json.At(o, "means"), "difference_test_minus_reference"), "real_or_noise");
        static int Runs(D o, string g) => Convert.ToInt32(Json.At(Json.At(Json.At(o, "means"), g), "runs") ?? 0, U.Inv);

        internal static void Run(Action<string, Action> step)
        {
            string s = "r5" + Guid.NewGuid().ToString("N").Substring(0, 6);
            step("report #5: a run given twice is counted once", () =>
            {
                Fake(s + "-a", 33); Fake("ref-" + s + "-a", 30);
                var o = Sum(s + "-a", "ref-" + s + "-a", s + "-a", "ref-" + s + "-a");
                if (Runs(o, "test") != 1 || Runs(o, "reference") != 1 || Call(o) != "not enough runs" || Json.B(o, "trusted")) throw new Exception($"repeated labels: {Runs(o, "test")} test, {Runs(o, "reference")} reference, {Call(o)}, trusted {Json.B(o, "trusted")}");
                o = Sum(s + "-a", "ref-" + s + "-a", s.ToUpperInvariant() + "-A");
                if (Runs(o, "test") != 1) throw new Exception("a label in another case was counted as a second run");
                Fake(s + "-b", 33.1); Fake("ref-" + s + "-b", 30.1);
                o = Sum(s + "-a", "ref-" + s + "-a", s + "-b", "ref-" + s + "-b");
                if (Runs(o, "test") != 2 || Runs(o, "reference") != 2 || Call(o) != "real") throw new Exception("four different runs: " + Call(o));
            });
            step("report #5: a test and a reference at once is left out", () =>
            {
                var labels = new List<string> { s + "-a", s.ToUpperInvariant() + "-A", "ref-" + s + "-a" };
                var o = AbSummary.Run(labels, new HashSet<string> { "ref-" + s + "-a", s.ToUpperInvariant() + "-A" }, null, 0.5, 5, null, false);
                if (Runs(o, "reference") != 1 || ((List<string>)o["flags"]).Count(f => f.Contains("both a test and a reference")) != 1) throw new Exception($"conflicting groups were not refused: {Runs(o, "reference")} references; flags: {string.Join(" / ", ((List<string>)o["flags"]))}");
            });
            step("report #5: saved eligibility wins over the status", () =>
            {
                Fake(s + "-b", 33.1, counted: false);
                var o = Sum(s + "-a", "ref-" + s + "-a", s + "-b", "ref-" + s + "-b");
                if (Runs(o, "test") != 1 || Call(o) == "real") throw new Exception($"a run saved as not counted was used: {Runs(o, "test")} test runs, {Call(o)}");
                Fake(s + "-b", 33.1);
            });
            step("report #5: different work gets no verdict", () =>
            {
                Fake(s + "-b", 33.1, work: "v1/deck/30/other/y/1");
                var o = Sum(s + "-a", "ref-" + s + "-a", s + "-b", "ref-" + s + "-b");
                if (Call(o) != "not comparable" || Json.B(o, "trusted") || !(Json.S(o, "verdict") ?? "").StartsWith("NOT COMPARABLE")) throw new Exception("mismatched work still got a verdict: " + Json.S(o, "verdict"));
            });
        }
    }
}
