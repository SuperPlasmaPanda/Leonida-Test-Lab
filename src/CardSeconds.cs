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
        // Each row's time from the first row: by its timestamp (rows come every second, or 10 times a second with DEEP=1);
        // the row's number when the timestamps cannot be read.
        public static double[] RowTimes(IList<Dictionary<string, string>> rows)
        {
            var o = new double[rows.Count]; if (rows.Count == 0) return o;
            Func<int, DateTime?> at = i => rows[i].TryGetValue("timestamp", out var s) && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : (DateTime?)null;
            var first = at(0);
            for (int i = 0; i < rows.Count; i++) { var t = first == null ? null : at(i); o[i] = t != null ? (t.Value - first.Value).TotalSeconds : i; }
            return o;
        }

        // One value per second of the readings (index = the second): the readings of that second put together by
        // combine (only the ones that could be read); null for a second with none.
        public static double?[] PerSecond(IList<double?> values, double[] rowTimes, Func<IEnumerable<double>, double> combine)
        {
            if (values.Count == 0) return new double?[0];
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
