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
        // A build's line on a leaderboard: one for each system it ran on, never averaged together.
        public string Line => RunTools.OnLinux(Tools) ? Build + " on Linux" : Build;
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
            if (workloads.Count != 1) return "The route, timing or input settings differ";
            return new[] { a, b }.Select(s => GameChanged(s) is string runs ? $"{s.Key}'s game file was changed between its runs ({runs} ran another one than the newest)" : null).FirstOrDefault(x => x != null) ?? RulesChanged(a, b);
        }
        // One build whose runs had different rules (BuildRules.cs): what is between them can be the rules. null: none.
        static string RulesChanged(Setup a, Setup b) => (a.Build == b.Build ? new[] { a.Labels + "|" + b.Labels } : new[] { a.Labels, b.Labels })
            .Any(l => l.Split('|').Where(x => x != "").Select(x => RulesHere.PrintOf(SavedResult.ReadReport(x))).Distinct().Count() > 1) ? "The Lab's rules for this build changed between these runs" : null;
        // The runs of a setup that ran another game file than its newest one, under the same name; null: none known.
        internal static string GameChanged(Setup s)
        {
            var runs = (s.Labels ?? "").Split('|').Where(l => l != "").Select(l => new { l, print = SavedResult.GameFileOf(l) }).Where(r => r.print != "").ToList();
            var older = runs.Where(r => r.print != runs[runs.Count - 1].print).Select(r => r.l).ToList();
            return older.Count == 0 ? null : string.Join(", ", older.Take(4)) + (older.Count > 4 ? $" and {older.Count - 4} more" : "");
        }

        // Judged by the runs of their newest fair A/B test when it has 3 finished runs a side (older runs were made on another day,
        // in another heat), else by all their runs.
        public static string VerdictOf(Setup a, Setup b, out bool real)
        {
            bool fair = Judged(ref a, ref b); var mismatch = ComparisonMismatch(a, b);
            if (mismatch != null) { real = false; return mismatch + ". No performance verdict."; }
            string size(Setup s) => (s.Labels ?? "").Split('|').Where(l => l != "").Reverse().Select(l => BoardFacts.Picture(SavedResult.ReadReport(l), l).Size).FirstOrDefault(v => v != null);
            var sizes = size(a) is string sa && size(b) is string sb && sa != sb ? $" A drew a {sa} picture and B a {sb} one: that alone changes the fps." : "";
            var said = RunQuality.Verdict(a.Samples, b.Samples, out real) + sizes; var streets = SceneLog.Apart(a.Labels, b.Labels) is string apart ? " " + apart : ""; if (!fair) return said + streets;
            double[] la = Lows(a), lb = Lows(b); string low = "";
            if (la.Length >= 3 && lb.Length >= 3)
            {
                RunQuality.Verdict(la, lb, out var lowReal); double gap = lb.Average() - la.Average();
                low = lowReal ? $" 1% lows: B {(gap > 0 ? "higher" : "lower")} by {U.F(Math.Abs(gap), "0.0")} fps." : " 1% lows: no clear difference.";
            }
            return said + low + $" From the fair A/B test's own runs ({a.Runs} of A, {b.Runs} of B)." + streets;
        }
        static double[] Lows(Setup s) => s.Labels.Split('|').Select(l => Json.N(Json.At(SavedResult.ReadReport(l), "frames"), "fps_1pct_low") ?? Data.PmStats(l)?[1]).Where(v => v > 0).Select(v => v.Value).ToArray();
        // B against A in %, from the same runs the verdict is from.
        public static double GapPct(Setup a, Setup b) { Judged(ref a, ref b); return 100 * (b.Med - a.Med) / Math.Max(a.Med, 0.1); }

        // The fair A/B tests queued, newest last: Results\Internal\fair-ab\<when>.json, the runs of each side. (Not in ab-sets, whose
        // runs are experiments with a leaderboard of their own.)
        static string FairDir => Lab.R("fair-ab");
        // a and b with only the runs of their newest fair A/B test. False, and both left alone: none has 3 finished runs a side.
        internal static bool Judged(ref Setup a, ref Setup b)
        {
            if (!Directory.Exists(FairDir) || a.Samples == null || b.Samples == null) return false;
            foreach (var f in Directory.GetFiles(FairDir, "*.json").OrderByDescending(f => f, StringComparer.Ordinal))
            {
                object set; try { set = Json.Parse(U.Read(f)); } catch (Exception e) { Diagnostics.Log("read a fair A/B test", e, f); continue; }
                var sides = new[] { "a", "b" }.Select(k => new HashSet<string>(Json.L(set, k).Select(Convert.ToString))).ToArray();
                foreach (var way in new[] { sides, sides.Reverse().ToArray() })
                    if (Only(a, way[0]) is Setup x && Only(b, way[1]) is Setup y) { a = x; b = y; return true; }
            }
            return false;
        }
        static Setup Only(Setup s, HashSet<string> runs)
        {
            var labels = s.Labels.Split('|'); if (labels.Length != s.Samples.Length) return null;
            var at = Enumerable.Range(0, labels.Length).Where(i => runs.Contains(labels[i])).ToList(); if (at.Count < 3) return null;
            var fps = at.Select(i => s.Samples[i]).ToArray();
            return new Setup { Key = s.Key, Mode = s.Mode, Build = s.Build, Tools = s.Tools, Method = s.Method, Labels = string.Join("|", at.Select(i => labels[i])), Samples = fps, Med = Data.OfRuns(fps), Runs = at.Count };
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
                if (t == "" || t.EndsWith("(from its launcher)") || RunTools.ToolKey.IsMatch(t) || QueueCheck.Mark(t, "COMPILE", "PREPARE", "FETCH", "ENGINE", "CMD", "PROFILE", "UPROF", "REFERENCE", "WORLDROWS", "VISUAL", "PRESENTMON")) continue;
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
        // A repeat that stays on this PC: without the mark of a Community test (what an agent repeats is shared only when it is told to share).
        internal static void KeepHere(List<string> lines) => lines.RemoveAll(l => QueueCheck.Key(l) == "COMMUNITY");
        // A Community test leaves the Lab's card timer out, and with it the trail that says what the graphics card was doing at a crash.
        public static bool CrashedWithoutTrail(string label) => File.Exists(Lab.R(label + "-crash.txt")) && U.Key(U.Lines(Lab.R(label + "-switches.txt")), "TIMER") == "0";
        // The crashed run once more with that trail, under a name of its own; it is not shared.
        public static List<string> TrailLines(string label, string build, out string problem)
        {
            var name = Data.FreeName(Regex.Replace(label, @"-r\d+$", "") + "-trail");
            var lines = AgainLines(new Setup { Key = name, Labels = label, Build = build, Tools = RunTools.Of(label) }, 1, $"{label} once more, with the crash trail", out problem);
            if (lines != null) { KeepHere(lines); lines.RemoveAll(l => QueueCheck.Key(l) == "TIMER"); }
            return lines;
        }
        public static int NextRun(Setup r)
        {
            int n = 0; Action<string> see = l => { var m = Regex.Match(l ?? "", "^" + Regex.Escape(r.Key) + @"-r(\d+)$"); if (m.Success) n = Math.Max(n, int.Parse(m.Groups[1].Value)); };
            foreach (var l in r.Labels.Split('|')) see(l);
            // Runs that finished without a leaderboard row (crashed twice, not timed, the player moved, Tracy or DEEP
            // runs) still have their name: their status files count too.
            try { foreach (var f in Directory.GetFiles(Lab.Results, r.Key + "-r*-status.txt")) { var b = Path.GetFileName(f); see(b.Substring(0, b.Length - "-status.txt".Length)); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            foreach (var dir in new[] { Lab.Queue, Lab.Paused, Lab.R("queue-held") }) if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "*.txt")) see(U.First(f).Trim('﻿').Trim());
            return n + 1;
        }

        // The fair A/B test: A and B again in turns, A, B, B, A, A, B: heat, caches and background work hit both the same, and a PC
        // that warms up all along does not always favour the same one.
        // share: a Community test's repeats are Community tests too (a person's click); false: they stay on this PC (an agent's).
        public static List<string> QueueAb(Setup a, Setup b, int rounds, out string problem, bool share = true)
        {
            int na = NextRun(a), nb = NextRun(b); var files = new List<List<string>>();
            for (int i = 0; i < rounds; i++)
            {
                var la = AgainLines(a, na + i, $"Fair A/B test, {a.Key} against {b.Key}: A, round {i + 1} of {rounds}", out problem); if (la == null) return null;
                var lb = AgainLines(b, nb + i, $"Fair A/B test, {a.Key} against {b.Key}: B, round {i + 1} of {rounds}", out problem); if (lb == null) return null;
                if (!share) { KeepHere(la); KeepHere(lb); if ((LockedTest.Refused(la) ?? LockedTest.Refused(lb)) is string no) { problem = $"Not queued: {no}."; return null; } } else { la.Add(LockedTest.FromWindow); lb.Add(LockedTest.FromWindow); } SpinLength.Same(la, lb); files.AddRange(i % 2 == 0 ? new[] { la, lb } : new[] { lb, la });
            }
            problem = null; var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff"); int k = 0;
            U.Write(Path.Combine(FairDir, stamp + ".json"), Json.Write(new Dictionary<string, object> { ["a"] = Enumerable.Range(na, rounds).Select(n => $"{a.Key}-r{n}").ToList(), ["b"] = Enumerable.Range(nb, rounds).Select(n => $"{b.Key}-r{n}").ToList() }));
            foreach (var f in files) Data.Enqueue($"t{stamp}-{++k:D2}.txt", f);
            return files.Select(f => f[0]).ToList();
        }
        // What the Lab itself did otherwise in a run, which costs or gives frames: its card timer (about 5%), its hook, its render phases,
        // its controller block, the older version of a test. "1" is how a run is without a word.
        static readonly (string Key, string Shown)[] LabSwitches = { ("TIMER", "The Lab's card timer"), ("HOOK", "The Lab's hook"), ("PHASES", "The Lab's render phases"), ("GUARD", "The controller block"), ("DRED", "The card's crash recording"), ("READINGS", "The readings of the PC and the card"), ("LOCKED", "The same test every time") };
        public static List<(string Name, string Value)> LabSide(string labels)
        {
            var last = labels.Split('|').LastOrDefault(l => File.Exists(Lab.R(l + "-switches.txt"))); if (last == null) return new List<(string, string)>(); var lines = U.Lines(Lab.R(last + "-switches.txt"));
            // (what the run was, not what was asked: a test that could not be the same every time says nothing of it in its switches)
            if (SavedResult.ReadReport(last) is { } report) lines = lines.Where(l => !l.StartsWith("LOCKED=")).Append("LOCKED=" + (LockedTest.Was(report) ? "1" : "0")).ToArray();
            return LabSwitches.Select(x => (x.Shown, (U.Key(lines, x.Key) ?? "").Trim() is var v && v == "0" ? "off" : v == "" || v == "1" ? "on" : v)).ToList();
        }
        // Two setups' settings, each beside the other's ("not set": it has none). Builds name the same setting by their own first word
        // (BEER_UPSCALER, LARP_UPSCALER): one that only one side has, and the other only under another first word, is one setting, named without it.
        public static List<(string Name, string A, string B)> SideBySide(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b)
        {
            string value(IReadOnlyDictionary<string, string> of, string key) => key != null && of.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v) ? v : "not set";
            string bare(string key) => Regex.Replace(key, "^[A-Z0-9]+_", "");
            var onlyA = a.Keys.Where(k => !b.ContainsKey(k)).ToLookup(bare); var onlyB = b.Keys.Where(k => !a.ContainsKey(k)).ToLookup(bare);
            var twins = onlyA.Where(g => g.Count() == 1 && onlyB[g.Key].Count() == 1 && g.Single() != g.Key && onlyB[g.Key].Single() != g.Key).ToDictionary(g => g.Single(), g => onlyB[g.Key].Single()); var taken = twins.Values.ToHashSet();
            return a.Keys.Union(b.Keys).Where(k => !taken.Contains(k)).Select(k => twins.TryGetValue(k, out var other) ? (bare(k), value(a, k), value(b, other)) : (k, value(a, k), value(b, k))).OrderBy(s => s.Item1).ToList();
        }
        public static Dictionary<string, string> SettingsOf(Setup r)
        {
            var d = new Dictionary<string, string>(); if (r == null) return d;
            var last = r.Labels.Split('|').LastOrDefault(l => File.Exists(Lab.R(l + "-switches.txt"))); if (last == null) return d;
            var lines = U.Lines(Lab.R(last + "-switches.txt")); bool flight = !string.IsNullOrWhiteSpace(U.Key(lines, "ROUTE"));
            // (a build's launcher lines stand last in the file; the game gets them first, so the test's own line holds)
            foreach (var x0 in lines.OrderBy(l => l.Contains("(from its launcher)") ? 0 : 1))
            {
                if (flight && x0.TrimStart('\uFEFF').StartsWith("TIMED=")) continue;   // (a camera flight's length is its route's, whatever this line says)
                var m = Regex.Match(Regex.Replace(x0.Trim('﻿'), @"\s+\(from its launcher\)$", "").Trim(), "^([A-Z][A-Z0-9_]*)=(.*)$"); if (m.Success && !Regex.IsMatch(m.Groups[1].Value, "^(ARGS|FEATURES|TIMED)$") && !QueueCheck.GameSetting(m.Groups[1].Value)) continue;
                if (m.Success && !Regex.IsMatch(m.Groups[1].Value, "DIR$|_KEYS$|FRAMETIME_DUMP|SHOT_|AUTO_A$|SKIP_BINK")) d[m.Groups[1].Value] = Community.Shown(m.Groups[1].Value, m.Groups[2].Value);
            }
            return d;
        }
        // What differs: everything that is not the same between A and B, in sections, each with a
        // line on what it means: the builds, the settings, every result, how the frame times spread, and
        // the game's warnings. One build alone: everything it ran with.
        public static List<Difference> BuildDiffs(Setup a, Setup b, out string note)
        {
            var rows = new List<Difference>();
            Action<string, string> head = (t, sub) => rows.Add(new Difference { Name = t, Sub = sub, Head = true });
            Action<string, string, string, string, string> line = (n, va, vb, diff, col) => rows.Add(new Difference { Name = n, A = va, B = vb, Diff = diff ?? "", Colour = col ?? "#A39AB3" });
            Func<Dictionary<string, string>, string, string> val = (s, k) => s.TryGetValue(k, out var v) && v != "" ? v : "not set";
            // (the numbers are of the runs the verdict is from: VerdictOf)
            Setup ra = a, rb = b; bool fair = Judged(ref ra, ref rb); string fromRuns = fair ? $"The average of the runs of their fair A/B test ({ra.Runs} and {rb.Runs})." : "The average of each one's runs.";
            var sa = CompareExport.Load(CompareExport.Spec(a.Key, a.Mode, ra.Labels)); var sb = CompareExport.Load(CompareExport.Spec(b.Key, b.Mode, rb.Labels));
            var parts = new List<string>();
            // 1. the builds and how they were tested
            int at = rows.Count; Action<string, string, string> ifDiff = (n, va, vb) => { if ((va ?? "") != (vb ?? "")) line(n, va == "" ? "-" : va, vb == "" ? "-" : vb, null, null); };
            ifDiff("Build", a.Build, b.Build); ifDiff("Source", sa.Source, sb.Source); ifDiff("Commit", sa.Commit, sb.Commit);
            ifDiff("Console mode", "Xbox Series " + a.Mode, "Xbox Series " + b.Mode); ifDiff("Timed with", a.Method, b.Method);
            ifDiff("Measured runs", ra.Runs.ToString(), rb.Runs.ToString()); ifDiff("Noise between its runs", ra.NoiseKnown ? "±" + U.F(ra.Noise, "0.0") + " fps" : "not known (one run)", rb.NoiseKnown ? "±" + U.F(rb.Noise, "0.0") + " fps" : "not known (one run)");
            if (BoardFacts.CardOf(ra.Labels) is string cardA && BoardFacts.CardOf(rb.Labels) is string cardB) ifDiff("Graphics card", cardA, cardB);
            ifDiff("Upscaler used", BoardFacts.UpscalerOf(ra.Labels) ?? "", BoardFacts.UpscalerOf(rb.Labels) ?? "");
            ifDiff("Note", a.Note, b.Note);
            var labB = LabSide(rb.Labels); foreach (var (name, value) in LabSide(ra.Labels)) if (labB.FirstOrDefault(x => x.Name == name).Value is string other) ifDiff(name, value, other);
            for (int i = 0; i < SceneLog.Kinds.Length; i++) if (SceneLog.Of(ra.Labels, i) is double na && SceneLog.Of(rb.Labels, i) is double nb && SceneLog.Differ(na, nb)) line($"Average {SceneLog.Kinds[i]} in view", U.F(na, "0"), U.F(nb, "0"), "not equally full", "#FFB454");
            if (rows.Count > at)
            {
                bool sameBuild = a.Build == b.Build && sa.Commit == sb.Commit;
                rows.Insert(at, new Difference { Name = "THE BUILDS AND HOW THEY WERE TESTED", Sub = sameBuild ? "Both are the same build: the gap comes from what differs here, from the settings below, or from noise." : "These are different builds (different code): part of the gap can come from the code itself, not only from the settings.", Head = true });
                if (!sameBuild) parts.Add("the build"); if (a.Mode != b.Mode) parts.Add("the console mode");
            }
            // 2. the settings
            var ta = SettingsOf(ra); var tb = SettingsOf(rb); var both = SideBySide(ta, tb); var diff = both.Where(s => s.A != s.B).ToList();
            head($"SETTINGS: {diff.Count} DIFFER, {both.Count - diff.Count} THE SAME", ta.Count == 0 || tb.Count == 0 ? "One of them has no settings kept (it was measured before the Test Lab kept them), so this list is not complete." : diff.Count == 0 ? "Both ran with exactly the same settings (their launcher's and the test's)." : "What each ran with, from its launcher and from the test. \"not set\": the build's own default is used.");
            foreach (var s in diff) line(s.Name, s.A, s.B, null, null);
            if (diff.Count > 0) parts.Add($"{diff.Count} setting{(diff.Count != 1 ? "s" : "")}");
            // (and the settings the game itself held while it was timed, where both were read: HeldSettings)
            var own = HeldSettings.Between(ra.Labels, rb.Labels, out var unread);
            if (own.Count > 0) { head($"IN THE GAME ITSELF: {own.Count} SETTING{(own.Count != 1 ? "S" : "")} DIFFER", "What the game held in its memory while the newest run of each was timed, whatever its settings file or launcher says."); foreach (var (name, va, vb) in own) line(name, va, vb, null, null); }
            else if (unread != null) head("IN THE GAME ITSELF: NOT KNOWN", unread);
            // 3. every result that differs by 2% or more
            at = rows.Count; int same = 0; bool like = ComparisonMismatch(ra, rb) == null;   // (not like for like: no row says better or worse)
            foreach (var r in CompareExport.Rows)
            {
                var va = CompareExport.Mid(sa, r.Item2); var vb = CompareExport.Mid(sb, r.Item2); if (va == null || vb == null) continue;
                double pc = Math.Abs(va.Value) > 0.0001 ? 100 * (vb.Value - va.Value) / Math.Abs(va.Value) : (vb.Value == va.Value ? 0 : 100);
                if (Math.Abs(pc) < 2) { same++; continue; }
                string fmt = Math.Abs(va.Value) >= 100 || Math.Abs(vb.Value) >= 100 ? "0" : "0.0";
                line(r.Item1, va.Value.ToString(fmt, U.Inv), vb.Value.ToString(fmt, U.Inv), pc.ToString("+0;-0;0", U.Inv) + "%" + (r.Item3 == null || !like ? "" : (pc > 0) == r.Item3.Value ? "  better" : "  worse"), r.Item3 == null || !like ? "#A39AB3" : (pc > 0) == r.Item3.Value ? "#4FD1C5" : "#FF8A8A");
            }
            int nRes = rows.Count - at;
            rows.Insert(at, new Difference { Name = $"RESULTS: {nRes} DIFFER BY 2% OR MORE, {same} ABOUT THE SAME", Sub = fromRuns + " Green: B is better; red: B is worse; grey: neither good nor bad by itself (how busy the PC was, power, clocks). CPU busy against GPU busy shows which of the two holds the frames back.", Head = true });
            if (nRes > 0) parts.Add($"{nRes} result{(nRes != 1 ? "s" : "")}");
            // (a flight through several places: each on its own)
            var places = FlightPlaces.Compared(ra.Labels, rb.Labels);
            if (places.Count > 1)
            {
                head("EACH PART", "The median fps of each part, and the 1% low in brackets. " + fromRuns);
                foreach (var p in places) { double gap = p.A > 0 ? 100 * (p.B - p.A) / p.A : 0; line(p.Name, $"{U.F(p.A, "0.0")} ({U.F(p.LowA, "0.0")})", $"{U.F(p.B, "0.0")} ({U.F(p.LowB, "0.0")})", gap.ToString("+0.0;-0.0;0", U.Inv) + "%", !like || Math.Abs(gap) < 2 ? null : gap > 0 ? "#4FD1C5" : "#FF8A8A"); }
            }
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
