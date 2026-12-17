// Frame generation: a run whose frames were partly made up by a frame generator is not a result to rank. Found from
// what every build gives (PresentMon), then from the build's own log as a second sign.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class FrameGen
    {
        // PresentMon: the game says when it starts simulating a frame. With a generator, only every second (third...)
        // shown frame has such a start, so the starts are twice (three times...) as far apart as the frames shown.
        public static string FromPresents(IList<double> betweenPresents, IList<double> betweenSimStarts, int rows)
        {
            if (rows < 200 || betweenSimStarts.Count < 0.2 * rows || betweenPresents.Count < 0.5 * rows) return null;
            double p = betweenPresents.OrderBy(x => x).ElementAt(betweenPresents.Count / 2), s = betweenSimStarts.OrderBy(x => x).ElementAt(betweenSimStarts.Count / 2);
            if (p <= 0 || s < 1.6 * p) return null;
            return $"the game started a new frame every {s:0.0} ms but {p:0.0} ms lay between frames shown: about {Math.Round(s / p)}x, so {Math.Round(s / p) - 1} of {Math.Round(s / p)} frames were generated (real: about {1000 / s:0.0} fps)";
        }
        // The build's log: a line that says frame generation is on with a factor (not what is available, not "off").
        public static string FromLog(IEnumerable<string> lines)
        {
            foreach (var l in lines)
                if (Regex.IsMatch(l, @"(?i)frame.?gen") && Regex.IsMatch(l, @"(?i)\b[1-5] generated to each frame\b|\bgenerating\b|\bgenerated frames? (are |is )?(on|shown)\b") && !Regex.IsMatch(l, @"(?i)available|at most|not there|=\s*false|\boff\b")) { var t = l.Trim(); return "its log says: " + (t.Length > 160 ? t.Substring(0, 160) : t); }
            return null;
        }
        public static string Marker(string label) => Lab.R(label + "-framegen.txt");
        // Checks one run and keeps the finding beside it; null when its frames were real (or nothing says otherwise).
        public static string Check(string label)
        {
            string why = null;
            try
            {
                var t = PmTable.Load(Lab.R(label + "-presentmon.csv"));
                bool told = false;
                if (t != null && t.Count > 0) { Func<string, List<double>> col = c => Enumerable.Range(0, t.Count).Select(i => t.N(i, c)).Where(v => v != null && v > 0).Select(v => v.Value).ToList(); var sim = col("MsBetweenSimulationStart"); told = sim.Count >= 0.2 * t.Count; why = FromPresents(col("MsBetweenPresents"), sim, t.Count); }
                // (PresentMon tells when the game reports its frame starts; then the log's word does not overrule it)
                if (why == null && !told) foreach (var f in new[] { "-ztrx.log", "-ztrx.err" }) if (why == null && File.Exists(Lab.R(label + f))) why = FromLog(File.ReadLines(Lab.R(label + f)));
                if (why != null) U.Write(Marker(label), why + "\r\n"); else if (File.Exists(Marker(label))) File.Delete(Marker(label));
            }
            catch { }
            return why;
        }
    }
}