// Regression checks for GitHub issue #17: the comparison Export, the agent's compare and What Differs take the middle of
// each test's runs as the leaderboard does (with an even number of runs, the mean of the two middle ones), say "better"
// only for tests that are like for like, and a winner is named only when the medians shown agree with the means behind
// it. Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    static class Report17Checks
    {
        static CompareExport.Side Side(params double[] fps) => new CompareExport.Side
        {
            Runs = fps.Select((f, i) => new CompareExport.RunNums { Label = "r" + i, Stats = new Dictionary<string, object> { ["fps_median"] = f } }).ToList()
        };

        internal static void Run(Action<string, Action> step)
        {
            var fpsRow = CompareExport.Rows[0];
            step("report #17: the export takes the same middle as the leaderboard", () =>
            {
                var a = Side(30, 40); var b = Side(36, 36);
                if (CompareExport.Mid(a, fpsRow.Item2) != 35) throw new Exception("middle of 30 and 40 read as " + CompareExport.Mid(a, fpsRow.Item2));
                var r = CompareExport.Row(a, b, fpsRow);
                if (r[1] != "35.00" || r[2] != "36.00" || r[3] != "+2.9%" || r[4] != "") throw new Exception("row: " + string.Join(" | ", r));
                r = CompareExport.Row(b, a, fpsRow);
                if (r[1] != "36.00" || r[2] != "35.00" || r[4] != "") throw new Exception("swapped row: " + string.Join(" | ", r));
                r = CompareExport.Row(Side(29, 30, 31), Side(35, 36, 37), fpsRow);
                if (r[1] != "30.00" || r[2] != "36.00" || r[4] != "B" || CompareExport.Row(Side(35, 36, 37), Side(29, 30, 31), fpsRow)[4] != "A") throw new Exception("odd runs: " + string.Join(" | ", r));
                if (CompareExport.Mid(new CompareExport.Side(), fpsRow.Item2) != null) throw new Exception("no runs gave a number");
                // (22 Dec 2026: a setup shows the average of its runs, every run once, and no longer the middle one)
                if (CompareExport.Mid(Side(30, 40, 80), fpsRow.Item2) != 50) throw new Exception("30, 40 and 80 read as " + CompareExport.Mid(Side(30, 40, 80), fpsRow.Item2) + ", not their average 50");
                if (Data.OfRuns(new[] { 33.4 }) != 33.4 || !double.IsNaN(Data.OfRuns(new double[0])) || Math.Abs(Data.OfRuns(new[] { 36.3, 36.4, 36.8 }) - 36.5) > 1e-9) throw new Exception("Data.OfRuns: one run is itself, none is no number, three are their average");
            });
            step("report #17: tests that are not like for like get no 'better'", () =>
            {
                var r = CompareExport.Row(Side(30, 30, 30), Side(40, 40, 40), fpsRow, comparable: false);
                if (r[4] != "" || r[1] != "30.00" || r[2] != "40.00") throw new Exception("not like for like: " + string.Join(" | ", r));
            });
            step("report #17: the winner is told by the averages the Lab shows", () =>
            {
                var a = new double[] { 28, 28, 28, 28, 32, 32, 32, 32, 32 }; var b = new double[] { 31, 31, 31, 31, 31, 35, 35, 35, 35 };
                var v = RunQuality.Verdict(a, b, out var real);
                // (A 30.2, B 32.8 fps on average, and that is what every page shows: the middle runs, 32 and 31, are shown nowhere)
                if (!real || !v.StartsWith("B faster")) throw new Exception("averages 30.2 and 32.8 fps: " + v);
                v = RunQuality.Verdict(new double[] { 30, 30.2, 29.9 }, new double[] { 34, 34.1, 33.9 }, out real);
                if (!real || !v.StartsWith("B faster")) throw new Exception("a clear gap lost its winner: " + v);
            });
        }
    }
}
