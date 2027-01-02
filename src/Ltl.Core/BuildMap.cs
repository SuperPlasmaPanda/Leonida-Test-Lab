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
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var own = new List<(string Name, string Line, int N, double Ms)>();
            foreach (var r in U.Csv(Path.Combine(runDir, "log-metrics.csv")))
            {
                string line = r.Get("line") ?? ""; if (!int.TryParse(r.Get("number"), out var n) || !U.TryD(r.Get("median"), out var med) || !int.TryParse(r.Get("occurrences"), out var occ) || occ < 5) continue;
                var name = NumberName(line, n); if (name != null) own.Add((name, line, n, med));
            }
            // (two numbers of one short name: each by its whole line, never one in the other's place)
            foreach (var g in own.GroupBy(o => o.Name)) foreach (var o in g) m[g.Count() == 1 ? o.Name : $"{o.Name} [{o.Line.Trim()}, number {o.N}]"] = o.Ms;
            // The build's own timer of each pass on the card (CARDTIMES=1): every pass as a part of the frame
            foreach (var r in U.Csv(Path.Combine(runDir, "card-times.csv"))) if (U.TryD(r.Get("ms_per_frame"), out var cm) && cm > 0) m["card: " + r.Get("pass")] = cm;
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

        // Whether the nth number of a log line can be a step of one frame: not a sum over many frames or threads, unless the line says "a frame" of it.
        public static bool OfOneFrame(string line, int n)
        {
            var parts = line.Split('#'); if (n < 1 || n >= parts.Length) return false;
            if (Regex.IsMatch(parts[n], @"^\s?ms (a|per) frame of\b|^\s?ms/fr")) return true;
            return !Regex.IsMatch(line, @"(?i)all threads together|since the last|\bof threads\b|# frames (of|in|shown|went)\b") && !Regex.IsMatch(parts[n], @"^\s?ms (a|per) frame\b|^\s?ms in (all|th(at|ose))\b");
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

        // ---- What builds do differently, read from the builds themselves ----
        // The switches a build understands: every name with the engine's prefix found in its source or, without source, in
        // its programs (a switch's name is stored in the program as plain text). Works for any build; no build is asked.
        public static HashSet<string> Switches(string tree, string prefix)
        {
            var found = new HashSet<string>(); if (!Directory.Exists(tree) || string.IsNullOrEmpty(prefix)) return found; var rx = new Regex(Regex.Escape(prefix) + "[A-Z0-9_]{3,48}");
            foreach (var f in Directory.EnumerateFiles(tree, "*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant(); if (Paths.Has(f, @"\target\") || !(Regex.IsMatch(ext, @"^\.(exe|dll|rs|c|cc|cpp|h|hpp|ini|toml|cmd|sh|ps1|txt|md)$") || LinuxLibrary.IsMatch(Path.GetFileName(f)) || Os.Processes.IsProgram(f))) continue;
                try { var fi = new FileInfo(f); if (fi.Length > 400L * 1048576 || ((ext == ".txt" || ext == ".md") && fi.Length > 2 * 1048576)) continue; // (in a program, names lie end to end: a match is cut where the next name starts)
                    found.UnionWith(SwitchesIn(f, prefix, rx)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            return found;
        }
        // A Linux library's file name, with the version it carries: libSDL3.so.0.2.1
        static readonly Regex LinuxLibrary = new Regex(@"^(.+?\.so)(?:\.(\d[\d.]*))?$");
        // The switches named in one file (a program or a source file): in a program, names lie end to end, so a match is
        // cut where the next name starts (LARP_PIPELINE_WORKERSLARP_PIPELINE_RECOVERY is two names).
        public static HashSet<string> SwitchesIn(string file, string prefix, Regex rx = null)
        {
            var found = new HashSet<string>(); rx = rx ?? new Regex(Regex.Escape(prefix) + "[A-Z0-9_]{3,48}");
            foreach (var m in new ProgramText(file).All(rx).Distinct())
                foreach (var one in Regex.Split(m, "(?=" + Regex.Escape(prefix) + ")")) if (one.Length > prefix.Length + 2 && one.StartsWith(prefix)) found.Add(one.TrimEnd('_'));
            return found;
        }
        // The table: each switch and which builds have it. The ones not every build has come first.
        public static List<string> SwitchPage(Dictionary<string, HashSet<string>> by)
        {
            var names = by.Keys.ToList(); var all = by.Values.SelectMany(s => s).Distinct().OrderBy(s => by.Values.Count(v => v.Contains(s))).ThenBy(s => s).ToList();
            var md = new List<string> { "# Switches across builds", "", $"{all.Count} switches in {names.Count} builds. Found by name in each build's source or programs; a name being there does not prove the switch still does something.", "" };
            foreach (var n in names) { var only = by[n].Where(s => by.Values.Count(v => v.Contains(s)) == 1).OrderBy(s => s).ToList(); md.Add($"## Only in {n} ({only.Count})"); md.Add(""); md.Add(only.Count == 0 ? "None." : string.Join(", ", only)); md.Add(""); }
            md.Add("## Every switch"); md.Add(""); md.Add("| Switch | " + string.Join(" | ", names) + " |"); md.Add("|---|" + string.Concat(names.Select(_ => "---|")));
            foreach (var s in all) md.Add($"| {s} | " + string.Join(" | ", names.Select(n => by[n].Contains(s) ? "yes" : "")) + " |");
            return md;
        }
        // A build's threads from a run's thread list (game-threads.csv): how many, how many work, and the groups by name.
        public static Dictionary<string, object> ThreadLayout(string runDir)
        {
            var rows = U.Csv(Path.Combine(runDir, "game-threads.csv")); if (rows.Count == 0) return null;
            var t = rows.Select(r => new { Name = (r.Get("name") ?? "").Trim(), Avg = U.D(r.Get("average_pct_of_one_core")) }).ToList();
            var groups = t.GroupBy(x => x.Name == "" ? "(no name)" : Regex.Replace(x.Name, @"[-_ #]*\d+$", "")).Select(g => new { g.Key, N = g.Count(), Sum = g.Sum(x => x.Avg), Max = g.Max(x => x.Avg) }).OrderByDescending(g => g.Sum).ToList();
            return new Dictionary<string, object> { ["threads"] = t.Count, ["working_threads"] = t.Count(x => x.Avg >= 10), ["cores_kept_busy"] = Math.Round(t.Sum(x => x.Avg) / 100, 1),
                ["groups"] = groups.Take(12).Select(g => (object)new Dictionary<string, object> { ["name"] = g.Key, ["threads"] = g.N, ["cores_kept_busy"] = Math.Round(g.Sum / 100, 2), ["busiest_pct"] = Math.Round(g.Max) }).ToList() };
        }
        // Source files of a build, by their path under the source's root, with a fingerprint of each (line ends and
        // spaces at line ends left out). Empty when the build ships no source.
        public static Dictionary<string, string> SourceFiles(string tree)
        {
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); if (!Directory.Exists(tree)) return res;
            string root = Directory.EnumerateDirectories(tree, "crates", SearchOption.AllDirectories).Where(d => !Paths.Has(Paths.Inside(tree, d), @"\target\")).OrderBy(d => d.Length).FirstOrDefault(); if (root == null) return res; root = Path.GetDirectoryName(root);
            using (var sha = System.Security.Cryptography.SHA1.Create())
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    if (!Regex.IsMatch(Path.GetExtension(f).ToLowerInvariant(), @"^\.(rs|c|cc|cpp|h|hpp|hlsl|glsl|toml)$") || Regex.IsMatch(Paths.Inside(root, f), @"(?i)[\\/](target|\.git|node_modules)[\\/]")) continue;
                    try { res[f.Substring(root.Length + 1)] = Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", File.ReadAllLines(f).Select(l => l.TrimEnd()))))); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
            return res;
        }
        // How alike two builds' sources are: the share of the files either has that both have unchanged.
        public static double Alike(Dictionary<string, string> a, Dictionary<string, string> b) { int all = a.Keys.Union(b.Keys, StringComparer.OrdinalIgnoreCase).Count(); return all == 0 ? 0 : 100.0 * a.Count(k => b.TryGetValue(k.Key, out var h) && h == k.Value) / all; }

        // The parts a build brings with it: every program and library in its folder that states a version (DLSS, frame
        // generation, the shader compiler, SDL, DirectX's Agility SDK and so on), by file name.
        public static Dictionary<string, string> Bundled(string tree)
        {
            var res = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase); if (!Directory.Exists(tree)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(tree, "*.dll", SearchOption.AllDirectories))
            {
                if (Regex.IsMatch(Paths.Inside(tree, f), @"(?i)[\\/](target|\.git|linux|tools)[\\/]")) continue;
                try { var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(f); string ver = v.FileVersion ?? v.ProductVersion; string n = Path.GetFileName(f); if (!string.IsNullOrWhiteSpace(ver) && !res.ContainsKey(n)) res[n] = ver.Trim().Replace(", ", "."); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            // (a Linux library states its version in its file's name; the longest is the whole one, the shorter ones are links to it)
            foreach (var f in Directory.EnumerateFiles(tree, "*.so*", SearchOption.AllDirectories))
            {
                var m = LinuxLibrary.Match(Path.GetFileName(f)); if (!m.Success || !m.Groups[2].Success || Paths.Has(Paths.Inside(tree, f), @"\target\") || Paths.Has(Paths.Inside(tree, f), @"\.git\")) continue;
                string n = m.Groups[1].Value, ver = m.Groups[2].Value; if (!res.TryGetValue(n, out var had) || had.Length < ver.Length) res[n] = ver;
            }
            return new Dictionary<string, string>(res, StringComparer.OrdinalIgnoreCase);
        }
        // How a build's program was made, as far as the program and its source say: the compiler's version (stored in the
        // program as text), and the release settings in the source where it ships (optimisation level, CPU target, ...).
        public static Dictionary<string, object> HowBuilt(string tree, string exe)
        {
            var d = new Dictionary<string, object>();
            try
            {
                if (exe != null && File.Exists(exe))
                {
                    d["program"] = Path.GetFileName(exe); d["program_mb"] = Math.Round(new FileInfo(exe).Length / 1048576.0, 1); string txt = System.Text.Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(exe));
                    var rv = Regex.Match(txt, @"rustc version (\d+\.\d+\.\d+[\w.\-]*)"); if (rv.Success) d["compiler"] = "rustc " + rv.Groups[1].Value; else { var cl = Regex.Match(txt, @"(clang version \d+\.\d+\.\d+|GCC: \([^)]{0,40}\) \d+\.\d+\.\d+)"); if (cl.Success) d["compiler"] = cl.Value; }
                    var hash = Regex.Match(txt, @"[/\\]rustc[/\\]([0-9a-f]{40})[/\\]"); if (hash.Success) d["compiler_commit"] = hash.Groups[1].Value.Substring(0, 12);
                    d["ships_symbol_file"] = File.Exists(Path.ChangeExtension(exe, ".pdb")) || File.Exists(exe + ".debug"); d["built_on_a_path_like"] = Regex.Match(txt, @"[A-Za-z]:\\[\w\\\-. ]{4,60}\\(src|crates)\\|/(home|build|builds|work|workspace|tmp)/[\w/\-. ]{2,60}/(src|crates)/").Value;
                }
                foreach (var f in Directory.EnumerateFiles(tree, "*.toml", SearchOption.AllDirectories).Where(f => Regex.IsMatch(Path.GetFileName(f), @"(?i)^(cargo|config)\.toml$") && !Regex.IsMatch(Paths.Inside(tree, f), @"(?i)[\\/](target|\.git|vendor)[\\/]")).OrderBy(f => f.Length).Take(40))
                {
                    var lines = File.ReadAllLines(f); bool inRel = false;
                    foreach (var l in lines) { var t = l.Trim(); if (t.StartsWith("[")) inRel = Regex.IsMatch(t, @"^\[(profile\.release|build|target\.)"); else if (inRel && Regex.IsMatch(t, @"^(opt-level|lto|codegen-units|panic|debug|rustflags|target-cpu|strip)\s*=")) { string k = t.Substring(0, t.IndexOf('=')).Trim(); if (!d.ContainsKey(k)) d[k] = t.Substring(t.IndexOf('=') + 1).Trim(); } }
                }
            } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return d;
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
