// The card's own readings (nvidia-smi rows) second by second, and log events near a moment: for the deep view. A row
// that could not be read (blank, [N/A]) keeps its place, so a later reading is never moved to an earlier second.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ltl
{
    public static class CardSeconds
    {
        // Each row's time in seconds from the first row, by its timestamp (rows come every second, or 10 times a second
        // with DEEP=1). Unknown = -1 (left out of every second).
        // - No timestamp can be read at all: the row's number (nvidia-smi's plain one row a second).
        // - A row whose timestamp is blank or unreadable is placed only where its neighbours keep a steady beat: between
        //   two good rows when the step across the gap matches a good step right beside it, or before the first / after
        //   the last good row when the next two good steps match. Otherwise its time stays unknown: its reading is never
        //   tied to a guessed second (issue #28: a blank timestamp used to give the row its number, 25 s for row 25 of a
        //   ten-a-second file, and a blank first timestamp gave every row its number).
        // - The first row is second 0; if its own time cannot be placed, no row's time is known (there is nothing to
        //   measure from).
        public static double[] RowTimes(IList<Dictionary<string, string>> rows)
        {
            int n = rows.Count; var o = new double[n]; if (n == 0) return o;
            var t = new DateTime?[n];
            for (int i = 0; i < n; i++) t[i] = rows[i].TryGetValue("timestamp", out var s) && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var v) ? v : (DateTime?)null;
            var good = Enumerable.Range(0, n).Where(i => t[i] != null).ToArray();
            if (good.Length == 0) { for (int i = 0; i < n; i++) o[i] = i; return o; }
            // (in ticks, whole numbers, so a reading at exactly 1 s is exactly 1 s: in double, 0.9 s + a 0.1 s step can land a
            // hair under 1 s, and .NET Framework's TotalSeconds multiplies by 1e-7, which can too)
            var tk = new long?[n];
            foreach (var g in good) tk[g] = (t[g].Value - t[good[0]].Value).Ticks;
            Func<int, int, double> step = (a, b) => (double)(tk[b].Value - tk[a].Value) / (b - a);
            Func<int, bool> ok = i => i >= 0 && i < n && t[i] != null;
            Func<double, double, bool> same = (x, y) => x > 0 && y > 0 && Math.Abs(x - y) <= 0.1 * y;
            Func<long, long, int, int, long> along = (from, span, k, m) => from + (long)Math.Round((decimal)span * k / m);
            var placed = (long?[])tk.Clone();
            // (a run of rows with no time is one gap: its two ends, the good rows p before and q after it, and whether the beat
            //  beside it is steady are found once for the whole gap, not again for each of its rows, issue #32)
            for (int i = 0; i < n; i++)
            {
                if (tk[i] != null) continue;
                int p = i - 1, q = i + 1; while (q < n && t[q] == null) q++;
                if (p >= 0 && q < n)
                {
                    double st = step(p, q);
                    if ((ok(p - 1) && same(step(p - 1, p), st)) || (ok(q + 1) && same(step(q, q + 1), st)))
                        for (int j = i; j < q; j++) placed[j] = along(tk[p].Value, tk[q].Value - tk[p].Value, j - p, q - p);
                }
                else if (p < 0 && ok(q + 1) && ok(q + 2) && same(step(q, q + 1), step(q + 1, q + 2))) { for (int j = i; j < q; j++) placed[j] = tk[q].Value - (tk[q + 1].Value - tk[q].Value) * (q - j); }
                else if (q >= n && ok(p - 1) && ok(p - 2) && same(step(p - 1, p), step(p - 2, p - 1))) { for (int j = i; j < q; j++) placed[j] = tk[p].Value + (tk[p].Value - tk[p - 1].Value) * (j - p); }
                i = q;   // (row q, if there is one, has a time)
            }
            if (placed[0] == null) { for (int i = 0; i < n; i++) o[i] = -1; return o; }
            long zero = placed[0].Value;
            for (int i = 0; i < n; i++) o[i] = placed[i] == null || placed[i] < zero ? -1 : (placed[i].Value - zero) / (double)TimeSpan.TicksPerSecond;
            return o;
        }

        // Row numbers by second (index = the second), for the rows whose time is known: built once, so asking about many
        // spikes does not scan every row each time.
        public static List<int>[] RowsBySecond(double[] rowTimes)
        {
            if (rowTimes.Length == 0 || rowTimes.Max() < 0) return new List<int>[0];
            var o = new List<int>[(int)Math.Floor(rowTimes.Max()) + 1];
            for (int i = 0; i < rowTimes.Length; i++) if (rowTimes[i] >= 0) { int s = (int)Math.Floor(rowTimes[i]); (o[s] ?? (o[s] = new List<int>())).Add(i); }
            return o;
        }

        // One value per second of the readings (index = the second): the readings of that second put together by
        // combine (only the ones that could be read); null for a second with none.
        public static double?[] PerSecond(IList<double?> values, double[] rowTimes, Func<IEnumerable<double>, double> combine)
        {
            if (values.Count == 0 || rowTimes.Length == 0 || rowTimes.Max() < 0) return new double?[0];
            int n = (int)Math.Floor(rowTimes.Max()) + 1; var bins = new List<double>[n];
            for (int i = 0; i < values.Count && i < rowTimes.Length; i++)
            {
                if (values[i] == null || rowTimes[i] < 0) continue; int s = (int)Math.Floor(rowTimes[i]);
                (bins[s] ?? (bins[s] = new List<double>())).Add(values[i].Value);
            }
            return bins.Select(b => b == null ? (double?)null : combine(b)).ToArray();
        }

        // How many of the (sorted) event times are within r seconds of t, both ends counted.
        public static int Within(double[] sorted, double t, double r) => Lower(sorted, t + r, true) - Lower(sorted, t - r, false);
        // (the first index whose time is over x, or at x or over when !after)
        static int Lower(double[] s, double x, bool after)
        {
            int lo = 0, hi = s.Length;
            while (lo < hi) { int m = (lo + hi) / 2; if (after ? s[m] <= x : s[m] < x) lo = m + 1; else hi = m; }
            return lo;
        }
    }
}
