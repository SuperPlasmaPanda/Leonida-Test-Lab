using System;
using System.Linq;

namespace Ltl
{
    internal static class RunQuality
    {
        internal static string Check(double[] samples, int seconds, bool caption, RouteResult route)
        {
            if (route != null)
            {
                // The legacy wire format rounds seconds and average FPS to one decimal.
                if (route.Low <= 0 || route.Low > route.Average + 0.1 ||
                    Math.Abs(route.Frames - route.Seconds * route.Average) > 0.051 * (route.Seconds + route.Average) + 1)
                    return "inconsistent route frame count, duration or lows";
                return null;
            }
            if (samples == null || samples.Length == 0) return "no frame times";
            if (samples.Any(ms => !(ms > 0) || double.IsInfinity(ms))) return "invalid frame times";
            if (caption) return samples.Length >= Math.Max(8, seconds / 2) ? null : "too few window title readings";
            if (samples.Length < 30) return "fewer than 30 frames";
            var elapsed = samples.Sum() / 1000;
            if (elapsed < seconds * 0.8 || elapsed > seconds * 1.2)
                return $"frame times cover {U.F(elapsed, "0.0")} s of a {seconds} s capture";
            return null;
        }

        // Independent repeated runs. Conservative t critical values using the smaller
        // sample's degrees of freedom, rounded down to a tabulated row.
        static double Critical(int df)
        {
            if (df >= 60) return 2.001;
            if (df >= 30) return 2.043;
            if (df >= 20) return 2.087;
            if (df >= 10) return 2.229;
            return new[] { 0, 12.707, 4.303, 3.183, 2.777, 2.571, 2.447, 2.365, 2.307, 2.263 }[df];
        }

        // The words under A against B on a shared picture, from the comparison's own verdict (VerdictOf): a winner only
        // when it is real; "not comparable" when the runs measured different things.
        internal static string WinnerWords(string verdict, bool real) => real ? ((verdict ?? "").StartsWith("B faster") ? "B is faster" : "B is slower")
            : (verdict ?? "").Contains("No performance verdict") ? "not comparable" : "no clear winner";

        internal static string Verdict(double[] a, double[] b, out bool real)
        {
            real = false;
            if (a == null || b == null || Math.Min(a.Length, b.Length) < 3)
                return "Too few repeats for a confidence interval. Use at least three runs per setup.";
            double sa = Data.Sd(a).Value, sb = Data.Sd(b).Value;
            double diff = b.Average() - a.Average();
            double margin = Critical(Math.Min(a.Length, b.Length) - 1) * Math.Sqrt(sa * sa / a.Length + sb * sb / b.Length);
            if (margin == 0) return "No measurable run-to-run variation. Confidence cannot be estimated.";
            real = Math.Abs(diff) > margin;
            // (the Lab shows the gap between the medians of the runs; a winner is named only when the medians point the same
            // way as the means, so a shown "-3%" never stands beside "B faster")
            double midDiff = U.Median(b) - U.Median(a);
            if (real && Math.Sign(midDiff) != Math.Sign(diff))
            {
                real = false;
                return $"Mixed. Mean B minus A {U.F(diff, "0.00")} fps (approx. 95% interval {U.F(diff - margin, "0.00")} to {U.F(diff + margin, "0.00")}), but the median B minus A is {U.F(midDiff, "0.00")} fps: no clear winner.";
            }
            string direction = !real ? "Inconclusive" : diff > 0 ? "B faster" : "B slower";
            return $"{direction}. Mean B minus A {U.F(diff, "0.00")} fps (approx. 95% interval {U.F(diff - margin, "0.00")} to {U.F(diff + margin, "0.00")}).";
        }
    }
}
