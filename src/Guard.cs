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