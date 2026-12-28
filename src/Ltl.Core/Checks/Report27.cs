// Regression checks for GitHub issue #27: a frame exactly one second after the first stays in second 1 whatever the
// capture's start, also with times written to the microsecond (the first frame's time is taken off exactly, as written,
// before ms become seconds). Missing times are still filled in between good ones. Run by --regression.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class Report27Checks
    {
        static PmTable Csv(string header, params string[] rows)
        {
            var f = Lab.R("report27-" + Guid.NewGuid().ToString("N") + ".csv");
            File.WriteAllText(f, header + "\r\n" + string.Join("\r\n", rows) + "\r\n");
            try { return PmTable.Load(f); } finally { File.Delete(f); }
        }
        static string L(int[] v) => "[" + string.Join(",", v) + "]";

        internal static void Run(Action<string, Action> step)
        {
            const string h = "CPUStartTimeInMs,MsBetweenPresents";
            step("report #27: fractional ms starts keep the one-second frame in second 1", () =>
            {
                var series = Csv(h, Enumerable.Range(0, 100).Select(i => (25.003 + 20 * i).ToString("F3", U.Inv) + ",20").ToArray());
                var t = series.Times();
                if (t[50] != 1.0 || L(PerSecond.Count(t)) != "[50,50]" || PerSecond.Whole(t)[0] != 50) throw new Exception($"25.003 ms start: {L(PerSecond.Count(t))}, frame 50 at {t[50].ToString("R", U.Inv)} s");
                // every start from 25.000 to 25.999 ms, a microsecond apart: the full series and the four rows around the second
                double start(int us) => 25 + us / 1000.0; string[] rows(IEnumerable<double> from) => Enumerable.Range(0, 1000).SelectMany(us => from.Select(d => (start(us) + d).ToString("F3", U.Inv) + ",20")).ToArray();
                var fulls = Report19Checks.Captures(Csv(h, rows(Enumerable.Range(0, 100).Select(i => 20.0 * i))), 100).ToList(); var fours = Report19Checks.Captures(Csv(h, rows(new[] { 0, 999.999, 1000, 1000.001 })), 4).ToList();
                if (fulls.Count != 1000 || fours.Count != 1000) throw new Exception($"{fulls.Count} and {fours.Count} starts looked at");
                for (int us = 0; us < 1000; us++)
                {
                    double s0 = start(us); var full = fulls[us].Times();
                    if (L(PerSecond.Count(full)) != "[50,50]") throw new Exception($"start {s0:F3} ms: {L(PerSecond.Count(full))}");
                    var four = fours[us].Times();
                    if (L(PerSecond.Count(four)) != "[2,2]") throw new Exception($"start {s0:F3} ms, four rows: {L(PerSecond.Count(four))}");
                }
                // the same in seconds (older PresentMon)
                var secs = Csv("TimeInSeconds,MsBetweenPresents", "0.025003,20", "1.025002,20", "1.025003,20", "1.025004,20").Times();
                if (L(PerSecond.Count(secs)) != "[2,2]") throw new Exception("seconds column: " + L(PerSecond.Count(secs)));
            });
            step("report #27: missing times still filled in, never moved", () =>
            {
                var t = Csv(h, "25.003,20", "NA,20", "65.003,20", "1.8e15,20", "1025.003,20", "NaN,20").Times();
                var want = new[] { 0, 0.02, 0.04, 0.52, 1.0, 1.48 };
                if (t.Zip(want, (a, b) => Math.Abs(a - b)).Any(d => d > 1e-12) || L(PerSecond.Count(t)) != "[4,2]") throw new Exception("filled: " + string.Join(", ", t.Select(x => x.ToString("R", U.Inv))));
                if (Csv(h, "NA,20", "nan,20").HasTimes || !Csv(h, "NA,20", "25.003,20").HasTimes) throw new Exception("HasTimes");
            });
        }
    }
}
