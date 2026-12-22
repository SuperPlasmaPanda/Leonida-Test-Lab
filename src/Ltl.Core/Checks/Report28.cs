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

        // CardSeconds.RowTimes as it was before request #32 (the two ends of a gap searched again for each of its rows): kept
        // here alone, to check that the faster one gives every row the same time.
        static double[] RowTimesEachRow(IList<Dictionary<string, string>> rows)
        {
            int n = rows.Count; var o = new double[n]; if (n == 0) return o;
            var t = new DateTime?[n];
            for (int i = 0; i < n; i++) t[i] = rows[i].TryGetValue("timestamp", out var s) && DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var v) ? v : (DateTime?)null;
            var good = Enumerable.Range(0, n).Where(i => t[i] != null).ToArray();
            if (good.Length == 0) { for (int i = 0; i < n; i++) o[i] = i; return o; }
            var tk = new long?[n];
            foreach (var g in good) tk[g] = (t[g].Value - t[good[0]].Value).Ticks;
            Func<int, int, double> step = (a, b) => (double)(tk[b].Value - tk[a].Value) / (b - a);
            Func<int, bool> ok = i => i >= 0 && i < n && t[i] != null;
            Func<double, double, bool> same = (x, y) => x > 0 && y > 0 && Math.Abs(x - y) <= 0.1 * y;
            Func<long, long, int, int, long> along = (from, span, k, m) => from + (long)Math.Round((decimal)span * k / m);
            var placed = (long?[])tk.Clone();
            for (int i = 0; i < n; i++)
            {
                if (tk[i] != null) continue;
                int p = i - 1; while (p >= 0 && t[p] == null) p--;
                int q = i + 1; while (q < n && t[q] == null) q++;
                if (p >= 0 && q < n)
                {
                    double st = step(p, q);
                    if ((ok(p - 1) && same(step(p - 1, p), st)) || (ok(q + 1) && same(step(q, q + 1), st))) placed[i] = along(tk[p].Value, tk[q].Value - tk[p].Value, i - p, q - p);
                }
                else if (p < 0 && ok(q + 1) && ok(q + 2) && same(step(q, q + 1), step(q + 1, q + 2))) placed[i] = tk[q].Value - (tk[q + 1].Value - tk[q].Value) * (q - i);
                else if (q >= n && ok(p - 1) && ok(p - 2) && same(step(p - 1, p), step(p - 2, p - 1))) placed[i] = tk[p].Value + (tk[p].Value - tk[p - 1].Value) * (i - p);
            }
            if (placed[0] == null) { for (int i = 0; i < n; i++) o[i] = -1; return o; }
            long zero = placed[0].Value;
            for (int i = 0; i < n; i++) o[i] = placed[i] == null || placed[i] < zero ? -1 : (placed[i].Value - zero) / (double)TimeSpan.TicksPerSecond;
            return o;
        }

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
            step("request #32: a gap's ends are found once, and every row's time is what searching for each row gave", () =>
            {
                var d = new DateTime(2026, 12, 20, 4, 0, 0); var rnd = new Random(32); int gaps = 0;
                string Show(double[] v) => string.Join(",", v.Select(x => x.ToString("R", U.Inv)));
                void Same(List<Dictionary<string, string>> rows, string what)
                { var a = CardSeconds.RowTimes(rows); var b = RowTimesEachRow(rows); if (Show(a) != Show(b)) throw new Exception($"{what}: {Show(a)}, each row searched: {Show(b)}"); gaps++; }
                List<Dictionary<string, string>> Make(int[] ms) => ms.Select(m => new Dictionary<string, string> { ["timestamp"] = m < 0 ? "[N/A]" : d.AddMilliseconds(m).ToString("yyyy/MM/dd HH:mm:ss.fff", U.Inv) }).ToList();
                // gaps of every length at the start, in the middle and at the end, one and ten readings a second, alone and together
                foreach (var ms in new[] { 100, 1000 }) for (int len = 1; len <= 12; len++)
                {
                    Same(Rows(40, ms, Enumerable.Range(0, len).ToArray()), $"start, {len} rows, {ms} ms");
                    Same(Rows(40, ms, Enumerable.Range(15, len).ToArray()), $"middle, {len} rows, {ms} ms");
                    Same(Rows(40, ms, Enumerable.Range(40 - len, len).ToArray()), $"end, {len} rows, {ms} ms");
                    Same(Rows(40, ms, Enumerable.Range(0, len).Concat(Enumerable.Range(14, len)).Concat(Enumerable.Range(40 - len, len)).ToArray()), $"start, middle and end, {len} rows, {ms} ms");
                }
                // an uneven beat (rows the old rule left without a time), all blank, all but one blank, one row
                Same(Make(new[] { 0, 100, -1, -1, 2000, 2100 }), "uneven middle"); Same(Make(new[] { -1, -1, 0, 100, 900 }), "uneven start"); Same(Make(new[] { 0, 100, 900, -1, -1 }), "uneven end");
                Same(Make(new[] { -1, -1, -1 }), "all blank"); Same(Make(new[] { -1, 500, -1, -1 }), "one time"); Same(Make(new[] { -1 }), "one blank row"); Same(Make(new[] { 0 }), "one row");
                // any mix: 300 files of 5 to 80 rows, steady or jittered, a tenth to nearly all of them blank
                for (int f = 0; f < 300; f++)
                {
                    int n = 5 + rnd.Next(76), beat = rnd.Next(2) == 0 ? 100 : 1000, jitter = rnd.Next(3) == 0 ? beat / 2 : 0; double blank = 0.1 + rnd.NextDouble() * 0.85; int at = 0;
                    var ms = new int[n]; for (int i = 0; i < n; i++) { at += beat + (jitter > 0 ? rnd.Next(jitter) : 0); ms[i] = rnd.NextDouble() < blank ? -1 : at; }
                    Same(Make(ms), "mix " + f);
                }
                if (gaps < 400) throw new Exception("too few cases: " + gaps);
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
