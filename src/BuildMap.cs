// "Best of every build": for every part of a frame that two or more builds measure the same way, which build is
// the fastest at it and by how much against a reference build. It shows which fork's work is worth porting.
// The numbers come from each build's newest timed run:
//   PresentMon (every build)          frame time, CPU busy, card busy, waits
//   the build's own log (log-metrics) every repeated log line with a number in ms; forks of one family print the
//                                     same lines, so they line up by themselves. Nothing here knows a build's name.
//   Metrics  one run's numbers          Table  the comparison (no side effects: tested by the self test)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class BuildMap
    {
        public class Row { public string Metric, Best, Second; public double BestMs, RefMs, SecondMs; public int Builds; }

        // The comparable numbers of one run's folder (all in ms, lower is better). Empty when it has no analysis.
        public static Dictionary<string, double> Metrics(string runDir)
        {
            var m = new Dictionary<string, double>();
            try
            {
                var an = Json.Parse(U.Read(Path.Combine(runDir, "analysis.json"))); var fr = Json.At(an, "frames");
                foreach (var k in new[] { new[] { "frametime_median_ms", "A whole frame (usual)" }, new[] { "frametime_p99_ms", "A whole frame (slowest 1%)" }, new[] { "cpu_busy_ms_median", "CPU work for a frame" }, new[] { "gpu_busy_ms_median", "Card work for a frame" }, new[] { "cpu_wait_ms_median", "CPU waiting in a frame" }, new[] { "gpu_wait_ms_median", "Card waiting in a frame" } })
                    if (U.TryD(Json.S(fr, k[0]), out var v) && v > 0) m[k[1]] = v;
            }
            catch { }
            foreach (var r in U.Csv(Path.Combine(runDir, "log-metrics.csv")))
            {
                string line = r.Get("line") ?? ""; if (!int.TryParse(r.Get("number"), out var n) || !U.TryD(r.Get("median"), out var med) || !int.TryParse(r.Get("occurrences"), out var occ) || occ < 5) continue;
                var name = NumberName(line, n); if (name != null) m[name] = med;
            }
            return m;
        }

        // The n-th number (1-based) of a log line whose numbers are written as #: its name when it is a time in ms,
        // null when it is not. "host: # fps, # ms/frame (# ms preparing: copies ..." and 3 gives
        // "host: ms preparing". "shortest # ms, median #, 95th percentile #" counts as ms after the first.
        public static string NumberName(string line, int n)
        {
            var parts = line.Split('#'); if (n < 1 || n >= parts.Length) return null;
            string before = parts[n - 1], after = parts[n];
            bool ms = Regex.IsMatch(after, @"^\s?ms\b") && !Regex.IsMatch(after, @"^\s?ms/frame");
            // (a list such as "shortest # ms, median #, 95th percentile #": the unit is said once, at the front)
            if (!ms && Regex.IsMatch(after, @"^[,;)]") ) for (int k = n - 1; k >= 1 && Regex.IsMatch(parts[k], @"^(\s?ms)?[,;]\s*[\w %]+\s$|^\s?ms[,;]"); k--) if (Regex.IsMatch(parts[k], @"^\s?ms\b")) { ms = true; break; }
            if (!ms) return null;
            string src = Regex.Match(line, @"^[\w:]+").Value; src = src.TrimEnd(':'); src = src.Contains("::") ? src.Substring(src.LastIndexOf("::") + 2) : src;
            string lead = Regex.Replace(before, @"^[\w:]+:\s*", ""); lead = Regex.Match(lead, @"([A-Za-z][\w %/-]*?)\s*[:=]?\s*$").Groups[1].Value.Trim();
            string tail = Regex.Match(Regex.Replace(after, @"^\s?ms\b", ""), @"^\s*([A-Za-z][\w -]*)").Groups[1].Value.Trim();
            string what = (lead + " " + tail).Trim(); if (what == "") return null;
            return (src == "" ? "" : src + ": ") + (what.Length > 60 ? what.Substring(0, 60) : what);
        }

        // Every metric two or more builds have, where the best build beats the reference by 5% and 0.2 ms at least
        // (all metrics when there is no reference among them), the largest saving first.
        public static List<Row> Table(string reference, Dictionary<string, Dictionary<string, double>> builds)
        {
            var rows = new List<Row>();
            foreach (var metric in builds.Values.SelectMany(b => b.Keys).Distinct())
            {
                var have = builds.Where(b => b.Value.ContainsKey(metric)).Select(b => new { b.Key, V = b.Value[metric] }).OrderBy(x => x.V).ToList();
                if (have.Count < 2) continue;
                double refMs = reference != null && builds.TryGetValue(reference, out var rb) && rb.TryGetValue(metric, out var rv) ? rv : double.NaN;
                var row = new Row { Metric = metric, Best = have[0].Key, BestMs = have[0].V, Second = have[1].Key, SecondMs = have[1].V, RefMs = refMs, Builds = have.Count };
                double against = double.IsNaN(refMs) ? have[1].V : refMs;
                if (have[0].Key == reference) { if (have[1].V - have[0].V < 0.2 || have[1].V < 1.05 * have[0].V) continue; }
                else if (against - have[0].V < 0.2 || against < 1.05 * have[0].V) continue;
                rows.Add(row);
            }
            return rows.OrderByDescending(r => (r.Best == reference || double.IsNaN(r.RefMs) ? r.SecondMs : r.RefMs) - r.BestMs).ToList();
        }

        // "Which update changed what": the parts of a frame that got faster or slower between two versions of a build
        // (5% and 0.2 ms at least), the largest change first. Positive ChangeMs: the new version is slower.
        public class Change { public string Metric; public double OldMs, NewMs; public double ChangeMs => NewMs - OldMs; public List<string> Notes = new List<string>(); }
        public static List<Change> Changes(Dictionary<string, double> oldM, Dictionary<string, double> newM, IEnumerable<string> releaseNotes)
        {
            var notes = (releaseNotes ?? new string[0]).Select(l => l.Trim()).Where(l => l.Length > 8).ToList(); var list = new List<Change>();
            foreach (var k in oldM.Keys.Where(newM.ContainsKey))
            {
                double o = oldM[k], n = newM[k]; if (Math.Abs(n - o) < 0.2 || Math.Abs(n - o) < 0.05 * Math.Max(o, n)) continue;
                var c = new Change { Metric = k, OldMs = o, NewMs = n };
                // (the release's own lines that speak of the same thing: a word of four letters or more in common, small words left out)
                var words = Regex.Matches(k.ToLowerInvariant(), @"[a-z]{4,}").Cast<Match>().Select(m => m.Value).Where(w => !Regex.IsMatch(w, "^(whole|frame|usual|work|card|host|slowest|waiting|from|with|next|time|times|over)$")).Select(w => w.TrimEnd('s')).Distinct().ToList();
                c.Notes = notes.Where(l => words.Any(w => Regex.IsMatch(l, @"(?i)\b" + Regex.Escape(w)))).Take(3).ToList();
                list.Add(c);
            }
            return list.OrderByDescending(c => Math.Abs(c.ChangeMs)).ToList();
        }
        public static List<string> ChangesPage(string oldName, string newName, double oldFps, double newFps, List<Change> ch, bool hadNotes)
        {
            var md = new List<string> { $"# What the update changed: {oldName} to {newName}", "", $"{oldName}: {oldFps:0.0} fps. {newName}: {newFps:0.0} fps ({100 * (newFps - oldFps) / oldFps:+0.0;-0.0}%). Each build's newest timed run; compare only runs made with the same settings and timed length.", "" };
            foreach (var side in new[] { true, false })
            {
                var part = ch.Where(c => (c.ChangeMs > 0) == side).ToList(); if (part.Count == 0) continue;
                md.Add(side ? "## Slower in the new version" : "## Faster in the new version"); md.Add(""); md.Add("| Part of the frame | Before (ms) | Now (ms) | Change (ms) | What the release says about it |"); md.Add("|---|---|---|---|---|");
                foreach (var c in part) md.Add($"| {c.Metric} | {c.OldMs:0.00} | {c.NewMs:0.00} | {c.ChangeMs:+0.00;-0.00} ({100 * c.ChangeMs / c.OldMs:+0;-0}%) | {(c.Notes.Count > 0 ? string.Join(" / ", c.Notes.Select(n => n.Replace("|", "/").Length > 160 ? n.Replace("|", "/").Substring(0, 160) + " …" : n.Replace("|", "/"))) : hadNotes ? "nothing found" : "")} |");
                md.Add("");
            }
            if (ch.Count == 0) { md.Add("No part of the frame changed by 5% and 0.2 ms."); md.Add(""); }
            md.Add(hadNotes ? "The last column quotes lines of the release notes that share a word with the part's name. It is a pointer for a person to check, not proof that the line caused the change." : "No release notes were given (notes, or a release-notes.txt in the new build's folder), so the changes are not lined up with what the release says.");
            return md;
        }

        // The map as a page (Markdown). used: build -> the run its numbers came from and that run's fps.
        public static List<string> Page(string reference, List<Row> rows, Dictionary<string, Tuple<string, double>> used)
        {
            var md = new List<string> { "# Best of every build", "", $"Which build is fastest at each part of a frame, from each build's newest timed run. " + (reference != null && used.ContainsKey(reference) ? $"Compared with {reference}." : "No reference build among them: the best is compared with the second best."), "" };
            var ahead = rows.Where(r => r.Best != reference).ToList(); var own = rows.Where(r => r.Best == reference).ToList();
            if (ahead.Count > 0)
            {
                md.Add(reference != null ? $"## Where another build beats {reference} (worth porting)" : "## Fastest at each part"); md.Add(""); md.Add($"| Part of the frame | Fastest build | Its time (ms) | {(reference != null ? reference : "Second best")} (ms) | Saved (ms) | Builds measuring it |"); md.Add("|---|---|---|---|---|---|");
                foreach (var r in ahead) { double other = double.IsNaN(r.RefMs) ? r.SecondMs : r.RefMs; md.Add($"| {r.Metric} | {r.Best} | {r.BestMs:0.00} | {other:0.00}{(double.IsNaN(r.RefMs) ? " (" + r.Second + ")" : "")} | {other - r.BestMs:0.00} ({100 * (other - r.BestMs) / other:0}%) | {r.Builds} |"); }
                md.Add("");
            }
            if (own.Count > 0)
            {
                md.Add($"## Where {reference} is already the fastest"); md.Add(""); md.Add("| Part of the frame | Its time (ms) | Next best | Its time (ms) |"); md.Add("|---|---|---|---|");
                foreach (var r in own) md.Add($"| {r.Metric} | {r.BestMs:0.00} | {r.Second} | {r.SecondMs:0.00} |");
                md.Add("");
            }
            if (rows.Count == 0) { md.Add("No part of the frame differs by 5% and 0.2 ms between these builds."); md.Add(""); }
            md.Add("## The runs used"); md.Add(""); md.Add("| Build | Run | fps |"); md.Add("|---|---|---|");
            foreach (var u in used.OrderByDescending(u => u.Value.Item2)) md.Add($"| {u.Key} | {u.Value.Item1} | {u.Value.Item2:0.0} |");
            md.Add(""); md.Add("Parts named after a build's own log line are measured by that family of builds only. A build ahead in one part can still be slower in all: the first rows (a whole frame, CPU work, card work) say which side of the frame its lead is on. Compare runs made with the same settings and timed length.");
            return md;
        }
    }
}
