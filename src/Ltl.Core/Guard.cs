// The guard on a build of our own: the rules that say when a result is worse than its reference's (pure, so the self
// test checks them). A gap inside the allowance is "ok": two runs of one build differ by 2 to 3%.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    public static class Guard
    {
        public class Check { public string What, Verdict; public double Mine, Ref; }
        public static double Mid(IEnumerable<double> v) { var s = v.OrderBy(x => x).ToList(); return s.Count == 0 ? double.NaN : s[s.Count / 2]; }
        // The same, of numbers as saved (text): one a run did not record (missing, blank, not a number) is left out, never
        // read as 0; none at all: NaN (that check is not known).
        public static double MidOf(IEnumerable<string> saved) => Mid(Numbers(saved));
        // The same as the leaderboard takes a setup's runs (Data.OfRuns). The middle of two runs was the higher one, so two
        // runs were held against one by their luckier half.
        public static double AverageOf(IEnumerable<string> saved) => Data.OfRuns(Numbers(saved));
        static IEnumerable<double> Numbers(IEnumerable<string> saved) => saved.Select(x => U.TryD(x, out var v) && !double.IsNaN(v) ? (double?)v : null).Where(x => x != null).Select(x => x.Value);
        // Which runs the guard compares (oldest first in each list): only runs like for like (RunKind) with the build's newest
        // run that recorded its work, then up to three newest of each side. null, or why there is nothing to compare.
        public static string Match(IList<RunKind> mine, IList<RunKind> refs, string build, string reference, out List<string> mineOut, out List<string> refsOut, out bool leftOut)
        {
            mineOut = new List<string>(); refsOut = new List<string>(); leftOut = false;
            var like = mine.Select(k => k.Key).LastOrDefault(k => k != null);
            if (like == null) return $"The runs of '{build}' do not record what they measured (timed seconds, route, input), so no reference run can be matched to them. Run it again with this Test Lab.";
            var m = mine.Where(k => k.Key == like).ToList(); var r = refs.Where(k => k.Key == like).ToList();
            if (r.Count == 0) return $"No run of '{reference}' is like for like with the newest run of '{build}' (the same timed seconds, route, input, console mode, frame timer and capture tools). Queue the reference the same way.";
            leftOut = mine.Skip(Math.Max(0, mine.Count - 3)).Any(k => k.Key != like) || refs.Skip(Math.Max(0, refs.Count - 3)).Any(k => k.Key != like);
            mineOut = m.Skip(Math.Max(0, m.Count - 3)).Select(k => k.Label).ToList(); refsOut = r.Skip(Math.Max(0, r.Count - 3)).Select(k => k.Label).ToList();
            return null;
        }
        // (a number that should be as high as the reference's: fps)
        public static Check Higher(string what, double mine, double reference, double allowed) =>
            new Check { What = what, Mine = mine, Ref = reference, Verdict = double.IsNaN(mine) || double.IsNaN(reference) ? null : mine < reference - allowed ? "worse" : mine > reference + allowed ? "better" : "ok" };
        // (a number that should be as low as the reference's: stutters)
        public static Check Lower(string what, double mine, double reference, double allowed) =>
            new Check { What = what, Mine = mine, Ref = reference, Verdict = double.IsNaN(mine) || double.IsNaN(reference) ? null : mine > reference + allowed ? "worse" : mine < reference - allowed ? "better" : "ok" };
        // Worse when the fps, the lows, the stutters or the frame delivery got worse (the first four checks); a slower part of
        // the frame alone is only a note, since another part may have paid for it.
        public static string Overall(IList<Check> checks)
        {
            var main = checks.Take(4).Where(c => c.Verdict != null).ToList();
            if (main.Any(c => c.Verdict == "worse")) return "worse: " + string.Join(", ", main.Where(c => c.Verdict == "worse").Select(c => $"{c.What} {c.Mine:0.##} against {c.Ref:0.##}"));
            if (main.Any(c => c.Verdict == "better")) return "better: " + string.Join(", ", main.Where(c => c.Verdict == "better").Select(c => $"{c.What} {c.Mine:0.##} against {c.Ref:0.##}"));
            return main.Count == 0 ? "not known: no numbers to compare" : "ok: nothing is worse than the reference by more than runs differ";
        }
    }
}