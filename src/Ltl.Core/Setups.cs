// Two setups side by side, and a setup run again: is the gap real, what differs, which lines test it once more. What the
// window's Compare and an agent's tools both use.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    // A setup as a leaderboard has it: a name with its repeat runs. (The window's row, BoardRow, is one with its looks added.)
    public class Setup
    {
        public string Key { get; set; } public string Mode { get; set; } public string Build { get; set; }
        public string Tools { get; set; } = "";   // (the capture tools of its runs: its leaderboard, RunTools; "" = none)
        public double[] Samples { get; set; }
        public string Low { get; set; } public int Runs { get; set; } public string Method { get; set; } public double Med { get; set; } public string Labels { get; set; }
        public string Name { get; set; } public string Fps { get; set; } public bool Archived { get; set; }   // (Fps: its median, as shown)
        // Noise: how much this setup's runs differ (the lab's usual when it has one run).
        public double Noise { get; set; } public bool NoiseKnown { get; set; } public string Note { get; set; } = "";
    }
    // One line of what differs between two setups; a Head opens a section, and Sub says what it means.
    public class Difference { public string Name, A, B, Diff, Sub, Colour; public bool Head; }

    public static class Setups
    {
        internal static string ComparisonMismatch(Setup a, Setup b)
        {
            var tools = RunTools.Mismatch(a.Tools, b.Tools);
            if (tools != null) return tools;
            if (a.Mode != b.Mode) return "Different console modes";
            if (a.Method != b.Method || a.Method == "mixed timers") return "Different frame timers";
            var labels = (a.Labels + "|" + b.Labels).Split('|').Distinct();
            var workloads = labels.Select(Measurement.ForRun).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (workloads.Contains(null)) return "Incomplete run settings prevent a fair comparison";
            return workloads.Count == 1 ? null : "The route, timing or input settings differ";
        }

        public static string VerdictOf(Setup a, Setup b, out bool real)
        {
            return VerdictOf(a, b, ComparisonMismatch(a, b), out real);
        }

        internal static string VerdictOf(Setup a, Setup b, string mismatch, out bool real)
        {
            if (mismatch != null) { real = false; return mismatch + ". No performance verdict."; }
            return RunQuality.Verdict(a.Samples, b.Samples, out real);
        }

        // The lines to test a setup once more: its last run's settings under the next run number.
        public static List<string> AgainLines(Setup r, int number, string why, out string problem)
        {
            problem = null;
            var last = r.Labels.Split('|').LastOrDefault(l => File.Exists(Lab.R(l + "-switches.txt")));
            if (last == null) { problem = $"{r.Key} has no settings kept (it was measured before the Test Lab kept them)."; return null; }
            var lines = new List<string> { $"{r.Key}-r{number}", "WHY=" + why }; string repo = null;
            foreach (var x in U.Lines(Lab.R(last + "-switches.txt")))
            {
                var t = x.Trim('﻿').TrimEnd();
                if (t == "" || t.EndsWith("(from its launcher)") || RunTools.ToolKey.IsMatch(t) || Regex.IsMatch(t, "^(WHY|FROM|REDO|RETRY|COMPILE|PREPARE|FETCH|ENGINE|CMD|PROFILE|UPROF|REFERENCE|WORLDROWS|VISUAL|PRESENTMON)=")) continue;
                if (t == "LAUNCHER=capture") t = "LAUNCHER=1";   // (its launcher as it is now; and REDO=, RETRY= are the runner's marks on that one run, as in the agent's clone_run)
                if (t.StartsWith("REPO="))
                {
                    // (a build measured in another folder before: the one of the same name in Builds)
                    repo = Moved(t.Substring(5)); var here = Path.Combine(Lab.Builds, U.Leaf(repo));
                    if (!Directory.Exists(repo) && Directory.Exists(here)) repo = here;
                    t = "REPO=" + repo;
                }
                else if (t.StartsWith("EXE=")) t = "EXE=" + Moved(t.Substring(4).Trim('"'));
                lines.Add(t);
            }
            if (repo == null || !Directory.Exists(repo)) { problem = $"The build of {r.Key} is not on this PC any more ({repo ?? "no folder kept"})."; return null; }
            // The same capture tools as the setup's runs (its leaderboard), whatever Settings has on now; nvidia-smi as its last run had it.
            RunTools.SameTools(lines, last, r.Tools ?? "");
            if (!lines.Any(l => l.StartsWith("EXTERNAL=") || l.StartsWith("ROUTE="))) lines.Add("EXTERNAL=" + Runner.TurningStart);   // (deck: the camera stands still, and no such run is counted)
            if (!lines.Any(l => l.StartsWith("MAXSECONDS="))) lines.Add("MAXSECONDS=300");
            // (the runner refuses a name a finished run has: said here, not queued to be refused)
            if (QueueCheck.NameProblem(lines[0]) is string no) { problem = $"This setup cannot be run again under its name: {no}."; return null; }
            if (Data.LabelTaken(lines[0])) { problem = $"The run name {lines[0]} was used by a finished run already: nothing was queued."; return null; }
            return lines;
        }
        // A path in the Builds folder of a Lab that was moved since: the same place in this one's, when it is there.
        static string Moved(string path)
        {
            int i = path.Replace('/', '\\').IndexOf(@"\Data\Builds\", StringComparison.OrdinalIgnoreCase); if (i < 0 || Directory.Exists(path) || File.Exists(path)) return path;
            var here = Path.Combine(Lab.Builds, Paths.Local(path.Substring(i + @"\Data\Builds\".Length))); return Directory.Exists(here) || File.Exists(here) ? here : path;
        }
        public static int NextRun(Setup r)
        {
            int n = 0; Action<string> see = l => { var m = Regex.Match(l ?? "", "^" + Regex.Escape(r.Key) + @"-r(\d+)$"); if (m.Success) n = Math.Max(n, int.Parse(m.Groups[1].Value)); };
            foreach (var l in r.Labels.Split('|')) see(l);
            // Runs that finished without a leaderboard row (crashed twice, not timed, the player moved, Tracy or DEEP
            // runs) still have their name: their status files count too.
            try { foreach (var f in Directory.GetFiles(Lab.Results, r.Key + "-r*-status.txt")) { var b = Path.GetFileName(f); see(b.Substring(0, b.Length - "-status.txt".Length)); } } catch { }
            foreach (var dir in new[] { Lab.Queue, Lab.Paused, Lab.R("queue-held") }) if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "*.txt")) see(U.First(f).Trim('﻿').Trim());
            return n + 1;
        }

        // The fair A/B test: A and B again in turns, so heat, caches and background work hit both the same.
        public static List<string> QueueAb(Setup a, Setup b, int rounds, out string problem)
        {
            int na = NextRun(a), nb = NextRun(b); var files = new List<List<string>>();
            for (int i = 0; i < rounds; i++)
            {
                var la = AgainLines(a, na + i, $"Fair A/B test, {a.Key} against {b.Key}: A, round {i + 1} of {rounds}", out problem); if (la == null) return null;
                var lb = AgainLines(b, nb + i, $"Fair A/B test, {a.Key} against {b.Key}: B, round {i + 1} of {rounds}", out problem); if (lb == null) return null;
                files.Add(la); files.Add(lb);
            }
            problem = null; var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff"); int k = 0;
            foreach (var f in files) Data.Enqueue($"t{stamp}-{++k:D2}.txt", f);
            return files.Select(f => f[0]).ToList();
        }
        public static Dictionary<string, string> SettingsOf(Setup r)
        {
            var d = new Dictionary<string, string>(); if (r == null) return d;
            var last = r.Labels.Split('|').LastOrDefault(l => File.Exists(Lab.R(l + "-switches.txt"))); if (last == null) return d;
            foreach (var x0 in U.Lines(Lab.R(last + "-switches.txt")))
            {
                var m = Regex.Match(Regex.Replace(x0.Trim('﻿'), @"\s+\(from its launcher\)$", "").Trim(), "^([A-Z][A-Z0-9_]*)=(.*)$"); if (m.Success && !Regex.IsMatch(m.Groups[1].Value, "^(ARGS|FEATURES|TIMED)$") && !QueueCheck.GameSetting(m.Groups[1].Value)) continue;
                if (m.Success && !Regex.IsMatch(m.Groups[1].Value, "DIR$|_KEYS$|FRAMETIME_DUMP|SHOT_|AUTO_A$|SKIP_BINK")) d[m.Groups[1].Value] = Community.Shown(m.Groups[1].Value, m.Groups[2].Value);
            }
            return d;
        }
        // The WHAT DIFFERS tab: everything that is not the same between A and B, in sections, each with a
        // line on what it means: the builds, the settings, every result, how the frame times spread, and
        // the game's warnings. One build alone: everything it ran with.
        public static List<Difference> BuildDiffs(Setup a, Setup b, out string note)
        {
            var rows = new List<Difference>();
            Action<string, string> head = (t, sub) => rows.Add(new Difference { Name = t, Sub = sub, Head = true });
            Action<string, string, string, string, string> line = (n, va, vb, diff, col) => rows.Add(new Difference { Name = n, A = va, B = vb, Diff = diff ?? "", Colour = col ?? "#A39AB3" });
            Func<Dictionary<string, string>, string, string> val = (s, k) => s.TryGetValue(k, out var v) && v != "" ? v : "not set";
            var sa = CompareExport.Load(CompareExport.Spec(a.Key, a.Mode, a.Labels)); var sb = CompareExport.Load(CompareExport.Spec(b.Key, b.Mode, b.Labels));
            var parts = new List<string>();
            // 1. the builds and how they were tested
            int at = rows.Count; Action<string, string, string> ifDiff = (n, va, vb) => { if ((va ?? "") != (vb ?? "")) line(n, va == "" ? "-" : va, vb == "" ? "-" : vb, null, null); };
            ifDiff("Build", a.Build, b.Build); ifDiff("Source", sa.Source, sb.Source); ifDiff("Commit", sa.Commit, sb.Commit);
            ifDiff("Console mode", "Xbox Series " + a.Mode, "Xbox Series " + b.Mode); ifDiff("Timed with", a.Method, b.Method);
            ifDiff("Measured runs", a.Runs.ToString(), b.Runs.ToString()); ifDiff("Noise between its runs", a.NoiseKnown ? "±" + U.F(a.Noise, "0.0") + " fps" : "not known (one run)", b.NoiseKnown ? "±" + U.F(b.Noise, "0.0") + " fps" : "not known (one run)");
            ifDiff("Note", a.Note, b.Note);
            if (rows.Count > at)
            {
                bool sameBuild = a.Build == b.Build && sa.Commit == sb.Commit;
                rows.Insert(at, new Difference { Name = "THE BUILDS AND HOW THEY WERE TESTED", Sub = sameBuild ? "Both are the same build: the gap comes from the settings below, or from noise." : "These are different builds (different code): part of the gap can come from the code itself, not only from the settings.", Head = true });
                if (!sameBuild) parts.Add("the build"); if (a.Mode != b.Mode) parts.Add("the console mode");
            }
            // 2. the settings
            var ta = SettingsOf(a); var tb = SettingsOf(b); var keys = ta.Keys.Concat(tb.Keys).Distinct().OrderBy(k => k).ToList(); var diff = keys.Where(k => val(ta, k) != val(tb, k)).ToList();
            head($"SETTINGS: {diff.Count} DIFFER, {keys.Count - diff.Count} THE SAME", ta.Count == 0 || tb.Count == 0 ? "One of them has no settings kept (it was measured before the Test Lab kept them), so this list is not complete." : diff.Count == 0 ? "Both ran with exactly the same settings (their launcher's and the test's)." : "What each ran with, from its launcher and from the test. \"not set\": the build's own default is used.");
            foreach (var k in diff) line(k, val(ta, k), val(tb, k), null, null);
            if (diff.Count > 0) parts.Add($"{diff.Count} setting{(diff.Count != 1 ? "s" : "")}");
            // 3. every result that differs by 2% or more
            at = rows.Count; int same = 0; bool like = ComparisonMismatch(a, b) == null;   // (not like for like: no row says better or worse)
            foreach (var r in CompareExport.Rows)
            {
                var va = CompareExport.Mid(sa, r.Item2); var vb = CompareExport.Mid(sb, r.Item2); if (va == null || vb == null) continue;
                double pc = Math.Abs(va.Value) > 0.0001 ? 100 * (vb.Value - va.Value) / Math.Abs(va.Value) : (vb.Value == va.Value ? 0 : 100);
                if (Math.Abs(pc) < 2) { same++; continue; }
                string fmt = Math.Abs(va.Value) >= 100 || Math.Abs(vb.Value) >= 100 ? "0" : "0.0";
                line(r.Item1, va.Value.ToString(fmt, U.Inv), vb.Value.ToString(fmt, U.Inv), pc.ToString("+0;-0;0", U.Inv) + "%" + (r.Item3 == null || !like ? "" : (pc > 0) == r.Item3.Value ? "  better" : "  worse"), r.Item3 == null || !like ? "#A39AB3" : (pc > 0) == r.Item3.Value ? "#4FD1C5" : "#FF8A8A");
            }
            int nRes = rows.Count - at;
            rows.Insert(at, new Difference { Name = $"RESULTS: {nRes} DIFFER BY 2% OR MORE, {same} ABOUT THE SAME", Sub = "The average of each one's runs. Green: B is better; red: B is worse; grey: neither good nor bad by itself (how busy the PC was, power, clocks). CPU busy against GPU busy shows which of the two holds the frames back.", Head = true });
            if (nRes > 0) parts.Add($"{nRes} result{(nRes != 1 ? "s" : "")}");
            // 4. how the frame times spread
            double[] edges = { 0, 16.7, 25, 33.4, 40, 50, 66.7, 100, 200, 100000 };
            string[] names = { "over 60 fps (under 16.7 ms)", "40 to 60 fps (16.7 to 25 ms)", "30 to 40 fps (25 to 33.4 ms)", "25 to 30 fps (33.4 to 40 ms)", "20 to 25 fps (40 to 50 ms)", "15 to 20 fps (50 to 66.7 ms)", "10 to 15 fps (66.7 to 100 ms)", "5 to 10 fps (100 to 200 ms)", "under 5 fps (over 200 ms)" };
            if (sa.AllFt.Count > 0 && sb.AllFt.Count > 0)
            {
                at = rows.Count;
                for (int i = 0; i < names.Length; i++)
                {
                    double pa = 100.0 * sa.AllFt.Count(v => v >= edges[i] && v < edges[i + 1]) / sa.AllFt.Count, pb = 100.0 * sb.AllFt.Count(v => v >= edges[i] && v < edges[i + 1]) / sb.AllFt.Count;
                    if (Math.Abs(pa - pb) < 1) continue;
                    line("Frames at " + names[i], U.F(pa, "0.0") + "%", U.F(pb, "0.0") + "%", (pb - pa).ToString("+0.0;-0.0;0", U.Inv) + " pts", "#A39AB3");
                }
                if (rows.Count > at) rows.Insert(at, new Difference { Name = "HOW THE FRAME TIMES SPREAD", Sub = "The share of all measured frames in each speed band (only the bands that differ by a point or more). More frames in the fast bands and fewer in the slow ones is smoother.", Head = true });
            }
            // 5. the game's warnings and errors only one of them shows
            at = rows.Count;
            foreach (var w in sa.Warn.Where(k => !sb.Warn.ContainsKey(k.Key)).OrderByDescending(k => k.Value).Take(12)) line(w.Key, w.Value + "×", "never", null, null);
            foreach (var w in sb.Warn.Where(k => !sa.Warn.ContainsKey(k.Key)).OrderByDescending(k => k.Value).Take(12)) line(w.Key, "never", w.Value + "×", null, null);
            int nWarn = rows.Count - at;
            rows.Insert(at, new Difference { Name = nWarn > 0 ? $"GAME WARNINGS AND ERRORS ONLY ONE OF THEM SHOWS: {nWarn}" : "GAME WARNINGS AND ERRORS: THE SAME KINDS IN BOTH", Sub = nWarn > 0 ? "From the newest run's game log of each, with how many times it came up. A warning only one build prints often points at what its code does differently." : "The newest run's game log of each shows the same kinds of warnings (or none).", Head = true });
            if (nWarn > 0) parts.Add($"{nWarn} game warning{(nWarn != 1 ? "s" : "")}");
            bool real; var verdict = VerdictOf(a, b, out real);
            note = verdict.TrimEnd('.') + ". " + (parts.Count > 0 ? "They differ in " + string.Join(", ", parts) + "." : "Nothing the Test Lab keeps differs between them.");
            return rows;
        }
    }
}
