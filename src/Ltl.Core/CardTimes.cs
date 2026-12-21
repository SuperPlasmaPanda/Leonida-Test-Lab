// The card's time by pass, from the build's own timer: every larp-family build (VIctory's forks) has a switch,
// <PREFIX>_CARD_TIMES, that times each pass on the card and prints the heaviest forty with its frame line. It uses
// the build's normal shader cache (PIX needs its own: hours to build). A test asks for it with CARDTIMES=1.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class CardTimes
    {
        public class Kind { public string Name; public double Ms, PerFrame, Longest; }
        public class Report { public double Graphics, Compute; public List<Kind> Kinds = new List<Kind>(); public int Lines; public bool QueuesKnown; }
        static readonly Regex Item = new Regex(@"^(.+?) (\d+\.\d+) \((\d+(?:\.\d+)?), (\d+\.\d+)\)$");
        static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        // The report lines in [from, to] (UTC, by the line's own time; all lines when the times are not known), averaged.
        public static Report Read(IEnumerable<string> log, DateTime? from, DateTime? to)
        {
            var sums = new Dictionary<string, Kind>(); var rep = new Report(); int queueLines = 0;
            foreach (var l in log)
            {
                int at = l.IndexOf("the card's time by what ran"); if (at < 0) continue;
                if (from != null && DateTime.TryParse(l.Split(' ')[0], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) && (t < from || t > to)) continue;
                // (only a whole report counts: a line cut before its list of passes adds nothing, not even its queue times)
                var body = l.Substring(at);
                int h = body.IndexOf("(stretches a frame, the longest stretch in ms): "); if (h < 0) continue; var list = body.Substring(h + 48);
                int end = list.IndexOf("; the draws of all pipelines"); if (end >= 0) list = list.Substring(0, end);
                rep.Lines++;
                var q = Regex.Match(body, @"graphics queue (\d+\.\d+) ms.*?compute queue (\d+\.\d+) ms");
                if (q.Success) { rep.Graphics += D(q.Groups[1].Value); rep.Compute += D(q.Groups[2].Value); queueLines++; }
                foreach (var part in list.Split(new[] { "; " }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var m = Item.Match(part.Trim()); if (!m.Success) continue;
                    if (!sums.TryGetValue(m.Groups[1].Value, out var k)) sums[m.Groups[1].Value] = k = new Kind { Name = m.Groups[1].Value };
                    k.Ms += D(m.Groups[2].Value); k.PerFrame += D(m.Groups[3].Value); k.Longest = Math.Max(k.Longest, D(m.Groups[4].Value));
                }
            }
            if (rep.Lines == 0) return rep;
            // (the queue times are averaged over the reports that had them: a report without them is not a 0)
            rep.QueuesKnown = queueLines > 0; if (queueLines > 0) { rep.Graphics /= queueLines; rep.Compute /= queueLines; }
            // (a kind missing from a report was under the forty there: counted as 0, so rare kinds are not inflated)
            rep.Kinds = sums.Values.Select(k => new Kind { Name = k.Name, Ms = k.Ms / rep.Lines, PerFrame = k.PerFrame / rep.Lines, Longest = k.Longest }).OrderByDescending(k => k.Ms).ToList();
            return rep;
        }
    }
}