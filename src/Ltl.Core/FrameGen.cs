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
                if (Regex.IsMatch(l, @"(?i)frame.?gen") && Regex.IsMatch(l, @"(?i)\b[1-5] generated to each frame\b|\bgenerating\b(?! failed)|\bdispatched its first generated frame\b|\bgenerated frames? (are |is )?(on|shown)\b") && !Regex.IsMatch(l, @"(?i)available|at most|not there|=\s*false|\boff\b")) { var t = l.Trim(); return "its log says: " + (t.Length > 160 ? t.Substring(0, 160) : t); }
            return null;
        }
        // PresentMon's FrameType column (PresentMon/CsvOutput.cpp, FrameTypeToString): "Application" for a frame the game
        // drew (a release PresentMon also writes it for NotSet and Repeated), a generator's name for a generated frame
        // ("Intel XeSS-FG", "AMD AFMF", "AMD FSR-FG", and any newer name), "Unknown" for a type PresentMon itself did not
        // know. One reading for every place that shows frame generation: the share is counted, never the most common type.
        public class Types
        {
            public int Real, Generated, Unknown; public Dictionary<string, int> Generators = new Dictionary<string, int>();
            public int Typed => Real + Generated + Unknown;
            public double GeneratedPct => Typed > 0 ? 100.0 * Generated / Typed : 0;
            public string Names => string.Join(", ", Generators.OrderByDescending(kv => kv.Value).Select(kv => kv.Key));
        }
        // The game's own frames per second: only when every frame shown has a known type (the game's, or a generator's);
        // with frames of unknown or missing type the rate is not known (null), as those may be either.
        public static double? RealFps(Types t, int framesShown, double seconds) =>
            t == null || seconds <= 0 || framesShown <= 0 || t.Unknown > 0 || t.Real + t.Generated < framesShown ? (double?)null : t.Real / seconds;
        // The share of frames shown whose type is not known (unknown, or none written), in %.
        public static double UnknownPct(Types t, int framesShown) => t == null || framesShown <= 0 ? 0 : 100.0 * Math.Max(0, framesShown - t.Real - t.Generated) / framesShown;
        // What a FrameType says, read the same way everywhere (the reports and the overlay).
        public enum Kind { NotSaid, Real, Unknown, Generated }
        public static Kind KindOf(string frameType) => (frameType ?? "").Trim().ToLowerInvariant() switch
        {
            "" or "na" => Kind.NotSaid,
            "application" or "notset" or "not set" or "repeated" or "0" => Kind.Real,
            "unknown" => Kind.Unknown,
            _ => Kind.Generated,
        };
        public static Types Classify(IEnumerable<string> frameTypes)
        {
            var t = new Types();
            foreach (var s0 in frameTypes)
            {
                switch (KindOf(s0))
                {
                    case Kind.Real: t.Real++; break;
                    case Kind.Unknown: t.Unknown++; break;
                    case Kind.Generated: var s = s0.Trim(); t.Generated++; t.Generators[s] = (t.Generators.TryGetValue(s, out var n) ? n : 0) + 1; break;
                }
            }
            return t;
        }
        // (a tenth of the frames shown or more: a run with a stray generated frame is not called a frame-generation run)
        public static string FromTypes(Types t) => t != null && t.Generated > 0 && t.GeneratedPct >= 10
            ? $"{FrameTimer.Name} marked {t.GeneratedPct:0}% of the frames shown as generated ({t.Names})" : null;
        // Frame generation by PresentMon: its frame types first, then the frame-start timing (for generators PresentMon
        // does not name). null: nothing in PresentMon's record says so.
        public static string Find(PmTable t)
        {
            if (t == null || t.Count == 0) return null;
            var why = t.Has("FrameType") ? FromTypes(Classify(Enumerable.Range(0, t.Count).Select(i => t.S(i, "FrameType")))) : null;
            if (why != null) return why;
            Func<string, List<double>> col = c => Enumerable.Range(0, t.Count).Select(i => t.N(i, c)).Where(v => v != null && v > 0).Select(v => v.Value).ToList();
            return FromPresents(col("MsBetweenPresents"), col("MsBetweenSimulationStart"), t.Count);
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
                if (t != null && t.Count > 0) { told = Enumerable.Range(0, t.Count).Count(i => t.N(i, "MsBetweenSimulationStart") > 0) >= 0.2 * t.Count; why = Find(t); }
                // (PresentMon tells when the game reports its frame starts; then the log's word does not overrule it)
                if (why == null && !told) foreach (var f in new[] { "-ztrx.log", "-ztrx.err" }) if (why == null && File.Exists(Lab.R(label + f))) why = FromLog(File.ReadLines(Lab.R(label + f)));
                if (why != null) U.Write(Marker(label), why + "\r\n"); else if (File.Exists(Marker(label))) File.Delete(Marker(label));
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return why;
        }
    }
}