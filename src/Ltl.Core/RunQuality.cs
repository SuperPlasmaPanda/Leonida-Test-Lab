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

        // The game froze before the test ended. A test does not count when the game went more than 2 s (or ten of its own usual frames, if
        // that is longer) without starting a frame, and that silence reached into the last 2 s of the time asked. (Until then a freeze in the
        // last fifth of a test went unseen: its frames still covered 80 % of the seconds. A freeze that was over earlier is in the frame
        // times, and counts as any stutter does; 2 s, since a timer's file may end a moment early.)
        // began: when each frame began, in seconds from the timing's start, any order; empty: the timer did not tell, so nothing is said.
        // sorted: the frames' lengths (ms), shortest first. asked: the seconds timed (a flight's: its own).
        internal static string Froze(double[] began, double[] sorted, double asked)
        {
            if (began == null || began.Length == 0 || sorted == null || sorted.Length == 0) return null;
            double most = Math.Max(2, 10 * sorted[sorted.Length / 2] / 1000), next = asked;
            foreach (var at in began.Where(b => b <= asked).OrderByDescending(b => b))
            {
                if (next < asked - 2) return null;
                if (next - at > most) return $"the game froze before the test ended: {U.F(next - at, "0.0")} s without a frame from second {U.F(at, "0")} of {U.F(asked, "0")}";
                next = at;
            }
            return null;
        }

        // The game's window in front: the Test Lab gives the keyboard back to the person once the game's window opens
        // (the game stays visible on top), so a game timed while the person uses the PC is a window in the background.
        // Some builds slow themselves down then (LarpMoreBetter's background_fps: 30 fps, 20 Dec 2026). A run is refused
        // only when both hold: the game was not in front for more than 2 s of the timing, and its frames were held at a
        // rate the test did not ask for (not a frame cap of its lines, not the screen's refresh). Frames sorted or not.
        // (ownCaps: a warm-up, which keeps the build's own caps on purpose. The game is in the background in every test, and
        //  VODKA 0.9's warm-ups ran at the title's own 30 fps: each was told "not counted: ... a build's own cap for a window
        //  in the background", which it was not, 22 Dec 2026.)
        internal static string Focus(double notInFrontS, double[] frameMs, double refreshHz, System.Collections.Generic.IEnumerable<string> lines, bool ownCaps = false)
        {
            if (ownCaps || notInFrontS <= 2 || frameMs == null || frameMs.Length < 30) return null;
            var sorted = frameMs.OrderBy(m => m).ToArray(); double fps = 1000 / sorted[sorted.Length / 2];
            var held = Community.Pinned(fps, sorted, 0);
            if (held == null) return null;
            var asked = (lines ?? new string[0]).Select(l => System.Text.RegularExpressions.Regex.Match(l ?? "", @"^\w*" + Community.CapRx + @"\s*(\d+(\.\d+)?)\s*$"))
                .Where(m => m.Success).Select(m => U.D(m.Groups[2].Value)).Where(v => v > 0).ToList();
            if (refreshHz > 0) asked.Add(refreshHz);
            if (asked.Any(a => Math.Abs(held.Value - a) <= a * 0.02)) return null;
            return $"the game was not the window in front for {U.F(notInFrontS, "0")} s while timed and its frames were held at {U.F(held.Value, "0")} fps, a rate the test did not ask for (a build's own cap for a window in the background)";
        }

        // The runs each side needs before a gap may be called real: two can agree by luck.
        internal const int Enough = 3;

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
            if (a == null || b == null || Math.Min(a.Length, b.Length) < Enough)
                return "Too few repeats for a confidence interval. Use at least three runs per setup.";
            double sa = Data.Sd(a).Value, sb = Data.Sd(b).Value;
            double diff = b.Average() - a.Average();
            double margin = Critical(Math.Min(a.Length, b.Length) - 1) * Math.Sqrt(sa * sa / a.Length + sb * sb / b.Length);
            if (margin == 0) return "No measurable run-to-run variation. Confidence cannot be estimated.";
            real = Math.Abs(diff) > margin;
            string direction = !real ? "Inconclusive" : diff > 0 ? "B faster" : "B slower";
            return $"{direction}. Mean B minus A {U.F(diff, "0.00")} fps (approx. 95% interval {U.F(diff - margin, "0.00")} to {U.F(diff + margin, "0.00")}).";
        }
    }
}
