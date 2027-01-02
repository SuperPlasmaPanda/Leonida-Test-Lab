// Two tests side by side: Results\Comparisons\<A> vs <B>\Compare.md (every number of both, the
// difference, which is better; how their frame times spread; settings and warnings that differ) and
// compare.png. A test is "name|console|label,label,..." (warm-ups are left out).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class CompareExport
    {
        public class RunNums { public string Label; public Dictionary<string, object> Stats; public Dictionary<string, double> Extra = new Dictionary<string, double>(), Tele = new Dictionary<string, double>(); }
        public class Side
        {
            public string Name, Console, Source = "", Commit = ""; public List<RunNums> Runs = new List<RunNums>(); public List<double> AllFt = new List<double>(); public List<int[]> PerSec = new List<int[]>();
            public Dictionary<string, string> Settings = new Dictionary<string, string>(); public Dictionary<string, int> Warn = new Dictionary<string, int>();
            public Dictionary<string, string> Pc = new Dictionary<string, string>();   // the PC as the newest run recorded it (driver, Windows, power plan...)
        }
        public static string Spec(string key, string mode, string labels) => $"{key}|Series {mode}|{labels.Replace('|', ',')}";

        static string LabelsOf(string spec) => string.Join("|", (spec.Split('|').ElementAtOrDefault(2) ?? "").Split(','));
        static double[] Col(IEnumerable<double?> v) => v.Where(x => x != null).Select(x => x.Value).OrderBy(x => x).ToArray();
        public static Side Load(string spec)
        {
            var p = spec.Split('|'); var s = new Side { Name = p[0], Console = p.Length > 1 ? p[1] : "" };
            var labels = (p.Length > 2 ? p[2] : "").Split(',').Where(l => l != "" && !l.EndsWith("-warm")).ToList();
            foreach (var l in labels)
            {
                var t = PmTable.Load(Lab.R(l + "-presentmon.csv"));
                var st = SavedResult.StatsFor(l, () => Frames.Stats(t));
                if (st == null) continue;
                var rn = new RunNums { Label = l, Stats = st };
                if (t != null)
                {
                    s.AllFt.AddRange(Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).Where(v => v > 0));
                    if (t.HasTimes) s.PerSec.Add(PerSecond.Whole(t.Times()));   // (no times: no timeline, not every frame in second 0)
                    foreach (var c in new[] { "MsGPUWait", "DisplayLatency", "MsAnimationError", "MsUntilDisplayed" })
                        if (t.Has(c)) { var v = Col(Enumerable.Range(0, t.Count).Select(i => t.N(i, c))); if (v.Length > 0) rn.Extra[c] = Frames.Pct(v, 0.5).Value; }
                    if (t.Has("DisplayedTime")) rn.Extra["never_shown"] = Enumerable.Range(0, t.Count).Count(i => t.S(i, "DisplayedTime") == "NA");
                }
                var tel = Telemetry.Load(Lab.R(l + "-telemetry.csv"), Data.CardCsv(l));
                foreach (var c in new[] { "cpu_use_pct", "cpu_busiest_logical_cpu_pct", "cpu_clock_mhz", "game_cpu_pct_of_one_core", "game_ram_mb", "ram_free_mb", "gpu_3d_pct", "game_vram_mb" })
                { var v = Col(tel.T.Select(x => U.TryD(x.Get(c), out var d) ? d : (double?)null)); if (v.Length > 0) rn.Tele[c] = Frames.Pct(v, 0.5).Value; }
                foreach (var c in new[] { "power.draw", "temperature.gpu", "clocks.current.graphics", "utilization.gpu" })
                { var v = Col(tel.N.Select(x => U.TryD(x.Get(c), out var d) ? d : (double?)null)); if (v.Length > 0) rn.Tele["nvidia_" + c] = Frames.Pct(v, 0.5).Value; }
                s.Runs.Add(rn);
            }
            var last = labels.LastOrDefault(); if (last == null) return s;
            foreach (var x0 in U.Lines(Lab.R(last + "-switches.txt")))
            { var m = Regex.Match(Regex.Replace(x0, @"\s+\(from its launcher\)$", "").Trim(), "^([A-Z][A-Z0-9_]*)=(.*)$"); if (m.Success && (m.Groups[1].Value == "ARGS" || QueueCheck.GameSetting(m.Groups[1].Value))) s.Settings[m.Groups[1].Value] = Community.Shown(m.Groups[1].Value, m.Groups[2].Value); }
            foreach (var x in Regex.Replace(U.Read(Lab.R(last + "-ztrx.err")), "\u001b\\[[0-9;]*m", "").Replace("\r\n", "\n").Split('\n'))
            {
                if (!Regex.IsMatch(x, @"\b(WARN|ERROR)\b|panicked|unhandled exception|^Error:")) continue;
                var k = Regex.Replace(x, @"^\S+Z\s+", ""); k = Regex.Replace(k, "0x[0-9a-fA-F]+", "0x.."); k = Regex.Replace(k, @"\b[0-9a-f]{6,}\b", ".."); k = Regex.Replace(k, @"\b\d+\b", "#"); k = Regex.Replace(k, @"\s+\S+=\S*", "").Trim();
                if (k.Length > 160) k = k.Substring(0, 160) + " ...";
                s.Warn[k] = (s.Warn.TryGetValue(k, out var n) ? n : 0) + 1;
            }
            var bdir = Path.Combine(Lab.Export, Report.BuildName(last));
            var own = Path.Combine(bdir, Report.RunName(last), "run.json");   // (this setup's newest run itself, not whichever folder sorts last)
            var rj = File.Exists(own) ? own : Directory.Exists(bdir) ? Directory.GetFiles(bdir, "run.json", SearchOption.AllDirectories).OrderBy(File.GetLastWriteTimeUtc).LastOrDefault() : null;
            if (rj != null) { try { var j = Json.Parse(U.Read(rj)); s.Source = Json.S(j, "source") ?? ""; s.Commit = Json.S(j, "commit") ?? ""; if (Json.At(j, "pc") is Dictionary<string, object> pc) foreach (var kv in pc) s.Pc[kv.Key] = Convert.ToString(kv.Value, U.Inv); } catch (Exception e) { s.Pc["(not read)"] = e.Message; } }
            return s;
        }

        static double? St(RunNums r, string k) => r.Stats.TryGetValue(k, out var v) && v != null ? Convert.ToDouble(v, U.Inv) : (double?)null;
        static double? Ex(RunNums r, string k) => r.Extra.TryGetValue(k, out var v) ? v : (double?)null;
        static double? Te(RunNums r, string k) => r.Tele.TryGetValue(k, out var v) ? v : (double?)null;
        // name, getter, higher is better (true) / lower (false) / neither (null)
        public static readonly List<Tuple<string, Func<RunNums, double?>, bool?>> Rows = new List<Tuple<string, Func<RunNums, double?>, bool?>> {
            T("fps (median)", r => St(r, "fps_median"), true), T("fps (average)", r => St(r, "fps_average"), true), T("1% low fps", r => St(r, "fps_1pct_low"), true), T("0.1% low fps", r => St(r, "fps_01pct_low"), true), T("slowest 1% average fps", r => St(r, "fps_slowest_1pct"), true),
            T("frame time median ms", r => St(r, "frametime_median_ms"), false), T("frame time 95% ms", r => St(r, "frametime_p95_ms"), false), T("frame time 99% ms", r => St(r, "frametime_p99_ms"), false), T("worst frame ms", r => St(r, "frametime_max_ms"), false),
            T("stutters per run", r => Frames.Stutters(r.Stats), false), T("frames over 100 ms per run", r => St(r, "frames_over_100ms"), false), T("CPU busy ms per frame", r => St(r, "cpu_busy_ms_median"), false), T("CPU total ms per frame, all threads", r => St(r, "cpu_total_ms"), false), T("game update ms per frame", r => St(r, "update_ms"), false), T("GPU busy ms per frame", r => St(r, "gpu_busy_ms_median"), false),
            T("GPU waiting for CPU ms", r => Ex(r, "MsGPUWait"), null), T("display latency ms", r => Ex(r, "DisplayLatency"), false), T("animation error ms", r => Ex(r, "MsAnimationError"), null), T("frames never shown", r => Ex(r, "never_shown"), false),
            T("CPU use %", r => Te(r, "cpu_use_pct"), null), T("busiest CPU thread %", r => Te(r, "cpu_busiest_logical_cpu_pct"), null), T("CPU clock MHz", r => Te(r, "cpu_clock_mhz"), null), T("game CPU (% of one core)", r => Te(r, "game_cpu_pct_of_one_core"), null),
            T("game memory MB", r => Te(r, "game_ram_mb"), false), T("free memory MB", r => Te(r, "ram_free_mb"), true), T("GPU 3D use %", r => Te(r, "gpu_3d_pct"), null), T("game video memory MB", r => Te(r, "game_vram_mb"), null),
            T("Card power W", r => Te(r, "nvidia_power.draw"), null), T("Card temperature °C", r => Te(r, "nvidia_temperature.gpu"), null), T("Card clock MHz", r => Te(r, "nvidia_clocks.current.graphics"), null) };
        static Tuple<string, Func<RunNums, double?>, bool?> T(string n, Func<RunNums, double?> g, bool? hi) => Tuple.Create(n, g, hi);
        // A test's number from its runs, as the leaderboard and the Compare grid take it (Data.OfRuns: their average, every
        // run once); null when no run has the number. (Frame-level percentiles are separate.)
        public static double? Mid(Side s, Func<RunNums, double?> g) { var v = s.Runs.Select(g).Where(x => x != null).Select(x => x.Value).ToList(); return v.Count > 0 ? Data.OfRuns(v) : (double?)null; }
        // Enough runs of each with this number to call one better (RunQuality.Enough, as a fair A/B test needs)?
        static bool Enough(Side a, Side b, Func<RunNums, double?> g) => Math.Min(a.Runs.Count(r => g(r) != null), b.Runs.Count(r => g(r) != null)) >= RunQuality.Enough;
        // One row: A, B, the difference in %, which is better ("" under 2%, with too few runs, when neither is good or bad, or when the two
        // are not like for like: comparable false).
        public static string[] Row(Side a, Side b, Tuple<string, Func<RunNums, double?>, bool?> d, bool comparable = true)
        {
            var va = Mid(a, d.Item2); var vb = Mid(b, d.Item2); if (va == null && vb == null) return null;
            string diff = "", better = "";
            if (va != null && vb != null)
            {
                diff = Math.Abs(va.Value) > 0.0001 ? (100 * (vb.Value - va.Value) / Math.Abs(va.Value)).ToString("+0.0;-0.0;0", U.Inv) + "%" : Frames.F1(vb - va);
                if (comparable && d.Item3 != null && Enough(a, b, d.Item2) && Math.Abs(vb.Value - va.Value) > 0.02 * Math.Max(Math.Abs(va.Value), 0.01)) better = (vb > va) == d.Item3 ? "B" : "A";
            }
            return new[] { d.Item1, Frames.F2(va), Frames.F2(vb), diff, better };
        }

        // The settings that differ, as they may leave this PC: no names, paths or addresses. A and B null: one that holds a person's name.
        static IEnumerable<(string Name, string A, string B)> Differ(Side a, Side b) => Setups.SideBySide(a.Settings, b.Settings).Where(s => s.A != s.B)
            .Select(s => Community.IsPrivate(s.Name) ? (s.Name, null, null) : (s.Name, U.NoUserFolder(BugReport.ScrubValue(s.A)), U.NoUserFolder(BugReport.ScrubValue(s.B))));

        static IEnumerable<string> Given(Side a, Side b) => a.Settings.Concat(b.Settings).Select(x => x.Key + "=" + x.Value);
        // The comparison as text to paste into a chat (Discord cuts a message at 2,000 characters: the settings give way first).
        public static string ChatText(Setup a, Setup b)
        {
            var sa = Load(Spec(a.Key, a.Mode, a.Labels)); var sb = Load(Spec(b.Key, b.Mode, b.Labels)); bool alike = Setups.ComparisonMismatch(a, b) == null;
            string pc(Side s, string k) => s.Pc.TryGetValue(k, out var v) ? v : "";
            string who(string side, Setup s) => $"**{side}: {U.Pretty(s.Build)[0]} {U.Pretty(s.Build)[1]}".TrimEnd() + $"** ({s.Key}, Series {s.Mode}, {s.Runs} run{(s.Runs == 1 ? "" : "s")}{(BoardFacts.UpscalerOf(s.Labels) is string up ? ", " + up : "")})";
            var t = new List<string> { who("A", a), who("B", b), Setups.VerdictOf(a, b, out _), "```", string.Format(U.Inv, "{0,-24}{1,8}{2,8}{3,9}", "", "A", "B", "B vs A") };
            foreach (var name in new[] { "fps (median)", "fps (average)", "1% low fps", "slowest 1% average fps", "stutters per run", "frames over 100 ms per run", "CPU busy ms per frame", "GPU busy ms per frame", "game memory MB", "game video memory MB" })
                if (Row(sa, sb, Rows.First(r => r.Item1 == name), alike) is string[] r) t.Add(string.Format(U.Inv, "{0,-24}{1,8}{2,8}{3,9}{4}", r[0].Replace(" per run", "").Replace(" per frame", ""), Short(r[1]), Short(r[2]), r[3], r[4] == "" ? "" : "  " + r[4] + " better"));
            var places = FlightPlaces.Compared(a.Labels, b.Labels); if (places.Count > 1) foreach (var p in places.Take(8)) t.Add(string.Format(U.Inv, "{0,-24}{1,8:0.0}{2,8:0.0}{3,9}", "fps in " + (p.Name.Length > 16 ? p.Name.Substring(0, 16) : p.Name), p.A, p.B, (100 * (p.B - p.A) / p.A).ToString("+0.0;-0.0;0", U.Inv) + "%"));
            t.Add("```");
            var end = new List<string>(); string card = pc(sb, "gpu") is var gb && pc(sa, "gpu") is var ga && ga != "" && gb != "" && ga != gb ? $"A on {ga}, B on {gb}" : gb, cpu = pc(sb, "cpu");
            if (card != "" || cpu != "") end.Add(string.Join(", ", new[] { card, cpu }.Where(x => x != "")));
            end.Add("Leonida Test Lab " + Report.Version);
            var set = Differ(sa, sb).Select(s => s.A == null ? s.Name + ": (private)" : $"{s.Name}: {s.A} / {s.B}").ToList();
            set.InsertRange(0, HeldSettings.Between(a.Labels, b.Labels, out _).Select(x => $"{x.Name}: {x.A} / {x.B}"));   // (what the game itself held)
            int room = 1900 - t.Concat(end).Sum(l => l.Length + 1), shown = 0;
            if (set.Count > 0) t.Add("Settings that differ (A / B):");
            foreach (var s in set) { if (s.Length + 3 > room - 60) break; t.Add("- " + s); room -= s.Length + 3; shown++; }
            if (shown < set.Count) t.Add($"and {set.Count - shown} more");
            return BugReport.ForSharing(string.Join("\n", t.Concat(end)), Given(sa, sb));
        }
        static string Short(string number) => U.TryD(number, out var d) ? d.ToString(Math.Abs(d) >= 1000 ? "0" : "0.0", U.Inv) : "–";

        // mismatch: why the two are not like for like (Setups.ComparisonMismatch), or null. With one, every number is still
        // shown, but no row says which is better.
        public static string Export(string specA, string specB, string mismatch = null)
        {
            var a = Load(specA); var b = Load(specB);
            var dir = Path.Combine(Lab.Export, "Comparisons", Regex.Replace($"{a.Name} ({a.Console}) vs {b.Name} ({b.Console})", "[^A-Za-z0-9._() -]", "-"));
            Directory.CreateDirectory(dir);
            var md = new List<string> { $"# {a.Name} vs {b.Name}", "",
                $"Made {DateTime.Now:yyyy-MM-dd HH:mm} by Leonida Test Lab. A = {a.Name} ({a.Console}, {a.Runs.Count} measured runs), B = {b.Name} ({b.Console}, {b.Runs.Count} measured runs). Numbers are the average of each test's runs; the difference is B against A.", "" };
            foreach (var s in new[] { a, b }) md.Add($"- {(s == a ? "A" : "B")} {s.Name}: {(s.Source != "" ? U.NoUserFolder(s.Source) : "source not recorded")}{(s.Commit != "" ? ", commit " + s.Commit : "")}");
            if (a.Runs.Count == 0 || b.Runs.Count == 0) { md.Add(""); md.Add("Note: a test without PresentMon frame files has no detailed numbers here."); }
            if (mismatch != null) { md.Add(""); md.Add($"Not like for like: {mismatch}. The numbers are shown, but none of them says which is better."); }
            // Where they differ most: every row with both numbers, by the size of the difference (5% or more), largest first.
            var both = Rows.Select(d => new { d, va = Mid(a, d.Item2), vb = Mid(b, d.Item2) }).Where(x => x.va != null && x.vb != null && Math.Abs(x.va.Value) > 0.0001).ToList();
            var most = both
                .Select(x => new { x.d, x.va, x.vb, pct = 100 * (x.vb.Value - x.va.Value) / Math.Abs(x.va.Value) }).Where(x => Math.Abs(x.pct) >= 5).OrderByDescending(x => Math.Abs(x.pct)).Take(8).ToList();
            md.AddRange(new[] { "", "## Where they differ most", "" });
            if (both.Count == 0) md.Add("Not known: the two have no measured numbers in common to compare.");
            else if (most.Count == 0) md.Add("Nothing differs by 5% or more" + (mismatch == null ? ": the two are the same within run-to-run noise." : "."));
            foreach (var x in most) md.Add($"- {x.d.Item1}: {Frames.F2(x.va)} in A, {Frames.F2(x.vb)} in B ({x.pct:+0;-0}%)" + (x.d.Item3 == null || mismatch != null || !Enough(a, b, x.d.Item2) ? "" : (x.vb > x.va) == x.d.Item3 ? ", B better" : ", A better"));
            md.AddRange(new[] { "", "## Side by side", "", "| | A | B | difference | better |", "|---|---|---|---|---|" });
            foreach (var d in Rows) { var r = Row(a, b, d, mismatch == null); if (r != null) md.Add($"| {r[0]} | {r[1]} | {r[2]} | {r[3]} | {r[4]} |"); }
            md.AddRange(new[] { "", $"'better' is left empty under 2% (within run-to-run noise), with fewer than {RunQuality.Enough} runs of each, for numbers that are neither good nor bad by themselves, and for two tests that are not like for like.",
                "", "## How the frame times spread (all measured frames)", "", "| frame time | A | B |", "|---|---|---|" });
            double[] edges = { 0, 16.7, 25, 33.4, 40, 50, 66.7, 100, 200, 100000 };
            string[] names = { "under 16.7 ms (over 60 fps)", "16.7-25 ms (40-60 fps)", "25-33.4 ms (30-40 fps)", "33.4-40 ms (25-30 fps)", "40-50 ms (20-25 fps)", "50-66.7 ms (15-20 fps)", "66.7-100 ms (10-15 fps)", "100-200 ms (5-10 fps)", "over 200 ms (under 5 fps)" };
            for (int i = 0; i < names.Length; i++)
            {
                Func<Side, string> pc = s => s.AllFt.Count > 0 ? Frames.F1(100.0 * s.AllFt.Count(v => v >= edges[i] && v < edges[i + 1]) / s.AllFt.Count) + "%" : "";
                md.Add($"| {names[i]} | {pc(a)} | {pc(b)} |");
            }
            md.AddRange(new[] { "", "## Settings that differ", "" });
            var diffs = Differ(a, b).ToList();
            if (diffs.Count > 0) { md.Add("| setting | A | B |"); md.Add("|---|---|---|"); foreach (var s in diffs) md.Add($"| {s.Name} | {s.A ?? "(private)"} | {s.B ?? "(private)"} |"); }
            else md.Add("None: both run with the same settings.");
            var own = HeldSettings.Between(LabelsOf(specA), LabelsOf(specB), out var unread); md.AddRange(new[] { "", "## Settings that differ in the game itself", "" });
            if (own.Count > 0) { md.Add("| setting | A | B |"); md.Add("|---|---|---|"); foreach (var (name, x, y) in own) md.Add($"| {name} | {x} | {y} |"); } else md.Add(unread ?? "None: the game held the same settings in both.");
            // What changed around the game: the PC itself (driver, Windows, power plan, display) as each side's newest run recorded it.
            md.AddRange(new[] { "", "## What changed on the PC between them", "" });
            var pcDiff = a.Pc.Keys.Union(b.Pc.Keys).Where(k => (a.Pc.TryGetValue(k, out var x) ? x : "") != (b.Pc.TryGetValue(k, out var y) ? y : "")).ToList();
            if (a.Pc.Count == 0 || b.Pc.Count == 0) md.Add("Not known: one of them has no record of the PC.");
            else if (pcDiff.Count == 0) md.Add(("Nothing: same graphics driver, " + Os.Name + ", power plan and hardware. A difference in the numbers comes from the game or its settings (or heat and memory: see the rows for temperature, clock and free memory above)."));
            else { md.Add("| | A | B |"); md.Add("|---|---|---|"); foreach (var k in pcDiff) md.Add($"| {k.Replace('_', ' ')} | {(a.Pc.TryGetValue(k, out var x) ? x : "")} | {(b.Pc.TryGetValue(k, out var y) ? y : "")} |"); md.Add(""); md.Add("These changed on the PC, not in the game: a difference in the numbers may come from them."); }
            md.AddRange(new[] { "", "## Game warnings and errors that only one of them shows (newest run of each)", "" });
            string said(Side s, string line) => BugReport.Scrub(BugReport.Without(s.Settings.Select(x => x.Key + "=" + x.Value), new[] { line }).First());
            foreach (var pair in new[] { Tuple.Create("A", a, b), Tuple.Create("B", b, a) })
            {
                var only = pair.Item2.Warn.Where(k => !pair.Item3.Warn.ContainsKey(k.Key)).OrderByDescending(k => k.Value).Take(15).ToList();
                md.Add($"Only {pair.Item1} ({pair.Item2.Name}): {(only.Count > 0 ? "" : "none")}");
                if (only.Count > 0) { md.Add("```"); foreach (var k in only) md.Add(string.Format("{0,5}x  {1}", k.Value, said(pair.Item2, k.Key))); md.Add("```"); }
                md.Add("");
            }
            md.AddRange(new[] { "## Every measured run", "", "| test | run | fps | 1% low | 99% frame ms | stutters | CPU busy ms | GPU busy ms |", "|---|---|---|---|---|---|---|---|" });
            foreach (var s in new[] { a, b }) foreach (var r in s.Runs) md.Add($"| {s.Name} | {r.Label} | {Frames.F1(St(r, "fps_median"))} | {Frames.F1(St(r, "fps_1pct_low"))} | {Frames.F1(St(r, "frametime_p99_ms"))} | {Frames.Stutters(r.Stats)} | {Frames.F1(St(r, "cpu_busy_ms_median"))} | {Frames.F1(St(r, "gpu_busy_ms_median"))} |");
            md.Add(""); md.Add("Chart: compare.png (left: every frame of each test sorted from fastest to slowest; right: fps second by second, one line per run).");
            U.Write(Path.Combine(dir, "Compare.md"), BugReport.ForSharing(string.Join("\r\n", md) + "\r\n", Given(a, b)));

            const string colA = "#F2709C", colB = "#4FD1C5";
            using (var g = Os.Pictures.Chart(1400, 560))
            {
                g.Text("Frame times, fastest to slowest (lower is better)", 70, 6, "#EEE8F2", 11);
                g.Text("fps second by second (higher is better)", 770, 6, "#EEE8F2", 11);
                g.Text("A: " + BugReport.ForSharing(a.Name), 70, 530, colA, 10); g.Text("B: " + BugReport.ForSharing(b.Name), 420, 530, colB, 10);
                var all = a.AllFt.Concat(b.AllFt).OrderBy(v => v).ToArray();
                if (all.Length > 0)
                {
                    double ymax = Math.Max(40, Math.Ceiling(Frames.Pct(all, 0.998).Value * 1.1 / 10) * 10);
                    const string grid = "#2A2433";
                    {
                        foreach (var m in new[] { 16.7, 33.3, 50, 66.7, 100, 150, 200 }.Where(m => m <= ymax)) { float y = (float)(34 + 460 - 460 * m / ymax); g.Line(grid, 1, 70, y, 670, y); g.Text(m.ToString(U.Inv) + " ms", 8, y - 8, "#A39AB3", 8); }
                        foreach (var pc in new[] { 0, 50, 90, 99 }) { float x = 70 + 600 * pc / 100f; g.Line(grid, 1, x, 34, x, 494); g.Text(pc + "%", x - 6, 498, "#877D98", 8); }
                        foreach (var pair in new[] { Tuple.Create(a, colA), Tuple.Create(b, colB) })
                        {
                            var s = pair.Item1.AllFt.OrderBy(v => v).ToArray(); if (s.Length == 0) continue;
                            Frames.Lines(g, Enumerable.Range(0, s.Length).Select(i => 100.0 * i / Math.Max(1, s.Length - 1)).ToArray(), s.Select(v => (double?)v).ToArray(), 70, 34, 600, 460, 100, ymax, pair.Item2, 2);
                        }
                        double fmax = 1; foreach (var s in new[] { a, b }) foreach (var ps in s.PerSec) foreach (var v in ps) if (v > fmax) fmax = v;
                        fmax = Math.Ceiling(fmax * 1.15 / 5) * 5;
                        foreach (var m in new[] { 0, 5, 10, 15, 20, 25, 30, 40, 50, 60 }.Where(m => m <= fmax)) { float y = (float)(34 + 460 - 460 * m / fmax); g.Line(grid, 1, 770, y, 1370, y); g.Text(m.ToString(), 745, y - 8, "#A39AB3", 8); }
                        foreach (var pair in new[] { Tuple.Create(a, colA), Tuple.Create(b, colB) })
                            foreach (var ps in pair.Item1.PerSec) { if (ps.Length < 2) continue; Frames.Lines(g, Enumerable.Range(0, ps.Length).Select(i => (double)i).ToArray(), ps.Select(v => (double?)v).ToArray(), 770, 34, 600, 460, Math.Max(1, ps.Length - 1), fmax, pair.Item2, 1.2f); }
                    }
                }
                g.Save(Path.Combine(dir, "compare.png"));
            }
            return dir;
        }
    }
}
