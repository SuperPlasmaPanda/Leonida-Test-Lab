// Regression checks for GitHub issue #28 (the deep view): a card reading whose timestamp is blank is placed only where
// the rows around it keep a steady beat, else its time is unknown and it is left out; it never takes its row number as
// its second (25 s for row 25 of a ten-a-second file). A blank first timestamp is handled the same. Run by --regression.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    static class Report28Checks
    {
        static string L(double?[] v) => "[" + string.Join(",", v.Select(x => x == null ? "null" : x.Value.ToString("0.##", U.Inv))) + "]";
        static List<Dictionary<string, string>> Rows(int n, int ms, params int[] blank) => Enumerable.Range(0, n).Select(i => new Dictionary<string, string>
        { ["timestamp"] = blank.Contains(i) ? "" : new DateTime(2026, 12, 20, 4, 0, 0).AddMilliseconds(ms * i).ToString("yyyy/MM/dd HH:mm:ss.fff", U.Inv) }).ToList();

        internal static void Run(Action<string, Action> step)
        {
            step("report #28: a blank timestamp never becomes the row's number", () =>
            {
                // 70 readings ten a second, 2000 MHz but one 1000 MHz reading; its timestamp (and, for each place, only its) blank
                for (int at = 0; at < 70; at++)
                {
                    var clk = Enumerable.Range(0, 70).Select(i => i == at ? (double?)1000 : 2000).ToList();
                    var want = CardSeconds.PerSecond(clk, CardSeconds.RowTimes(Rows(70, 100)), v => v.Min());
                    var times = CardSeconds.RowTimes(Rows(70, 100, at));
                    var got = CardSeconds.PerSecond(clk, times, v => v.Min());
                    if (L(got) != L(want) || got.Length != 7) throw new Exception($"blank at row {at}: {L(got)}, all present {L(want)}");
                    if (Math.Abs(times[at] - at / 10.0) > 1e-9) throw new Exception($"row {at} placed at {times[at]} s");
                }
                // one reading a second, the first and a middle one blank
                var one = CardSeconds.RowTimes(Rows(10, 1000, 0, 5));
                if (Math.Abs(one[0]) > 1e-9 || Math.Abs(one[5] - 5) > 1e-9 || Math.Abs(one[9] - 9) > 1e-9) throw new Exception("one a second: " + string.Join(",", one));
            });
            step("report #28: no steady beat, no time", () =>
            {
                // rows at 0, 0.1, ?, 2.0, 2.1 s: the gap's step (0.95 s) matches no step beside it
                var d = new DateTime(2026, 12, 20, 4, 0, 0);
                var rows = new[] { 0, 100, -1, 2000, 2100 }.Select(ms => new Dictionary<string, string> { ["timestamp"] = ms < 0 ? "[N/A]" : d.AddMilliseconds(ms).ToString("yyyy/MM/dd HH:mm:ss.fff", U.Inv) }).ToList();
                var t = CardSeconds.RowTimes(rows);
                if (t[2] != -1 || Math.Abs(t[3] - 2) > 1e-9) throw new Exception("uneven gap: " + string.Join(",", t));
                var bySec = CardSeconds.PerSecond(new double?[] { 2000, 2000, 1000, 2000, 2000 }, t, v => v.Min());
                if (L(bySec) != "[2000,null,2000]") throw new Exception("uneven gap, by second: " + L(bySec));
                // first timestamp blank and nothing to measure it from: no row is placed
                var lone = CardSeconds.RowTimes(Rows(2, 100, 0));
                if (lone.Any(x => x != -1) || CardSeconds.PerSecond(new double?[] { 1, 2 }, lone, v => v.Min()).Length != 0) throw new Exception("lone rows: " + string.Join(",", lone));
                // no timestamps at all: one row a second, as before
                var none = CardSeconds.RowTimes(Enumerable.Range(0, 4).Select(i => new Dictionary<string, string>()).ToList());
                if (string.Join(",", none) != "0,1,2,3") throw new Exception("no timestamps: " + string.Join(",", none));
            });
            step("report #28: rows grouped by second once", () =>
            {
                var t = new[] { 0, 0.5, -1, 1.2, 3.9 };
                var g = CardSeconds.RowsBySecond(t);
                if (g.Length != 4 || string.Join(",", g[0]) != "0,1" || string.Join(",", g[1]) != "3" || g[2] != null || string.Join(",", g[3]) != "4") throw new Exception("grouping");
                if (CardSeconds.RowsBySecond(new double[] { -1, -1 }).Length != 0) throw new Exception("unknown rows grouped");
            });
        }
    }
}
