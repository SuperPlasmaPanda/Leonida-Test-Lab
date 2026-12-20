// Two tests side by side: Results\Comparisons\<A> vs <B>\Compare.md (every number of both, the
// difference, which is better; how their frame times spread; settings and warnings that differ) and
// compare.png. A test is "name|console|label,label,..." (warm-ups are left out).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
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
                    if (t.HasTimes) s.PerSec.Add(PerSecond.Count(t.Times()));   // (no times: no timeline, not every frame in second 0)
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
            { var m = Regex.Match(Regex.Replace(x0, @"\s+\(from its launcher\)$", "").Trim(), "^([A-Z][A-Z0-9_]*)=(.*)$"); if (m.Success && (m.Groups[1].Value == "ARGS" || QueueCheck.GameSetting(m.Groups[1].Value))) s.Settings[m.Groups[1].Value] = m.Groups[2].Value; }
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
            T("fps (median)", r => St(r, "fps_median"), true), T("fps (average)", r => St(r, "fps_average"), true), T("1% low fps", r => St(r, "fps_1pct_low"), true), T("0.1% low fps", r => St(r, "fps_01pct_low"), true),
            T("frame time median ms", r => St(r, "frametime_median_ms"), false), T("frame time 95% ms", r => St(r, "frametime_p95_ms"), false), T("frame time 99% ms", r => St(r, "frametime_p99_ms"), false), T("worst frame ms", r => St(r, "frametime_max_ms"), false),
            T("stutters per run", r => St(r, "stutters"), false), T("CPU busy ms per frame", r => St(r, "cpu_busy_ms_median"), false), T("GPU busy ms per frame", r => St(r, "gpu_busy_ms_median"), false),
            T("GPU waiting for CPU ms", r => Ex(r, "MsGPUWait"), null), T("display latency ms", r => Ex(r, "DisplayLatency"), false), T("animation error ms", r => Ex(r, "MsAnimationError"), null), T("frames never shown", r => Ex(r, "never_shown"), false),
            T("CPU use %", r => Te(r, "cpu_use_pct"), null), T("busiest CPU thread %", r => Te(r, "cpu_busiest_logical_cpu_pct"), null), T("CPU clock MHz", r => Te(r, "cpu_clock_mhz"), null), T("game CPU (% of one core)", r => Te(r, "game_cpu_pct_of_one_core"), null),
            T("game memory MB", r => Te(r, "game_ram_mb"), false), T("free memory MB", r => Te(r, "ram_free_mb"), true), T("GPU 3D use %", r => Te(r, "gpu_3d_pct"), null), T("game video memory MB", r => Te(r, "game_vram_mb"), null),
            T("Card power W", r => Te(r, "nvidia_power.draw"), null), T("Card temperature °C", r => Te(r, "nvidia_temperature.gpu"), null), T("Card clock MHz", r => Te(r, "nvidia_clocks.current.graphics"), null) };
        static Tuple<string, Func<RunNums, double?>, bool?> T(string n, Func<RunNums, double?> g, bool? hi) => Tuple.Create(n, g, hi);
        // The middle of a test's runs, as the leaderboard and the Compare grid take it (U.Median: with an even number of
        // runs, the mean of the two middle ones); null when no run has the number. (Frame-level percentiles are separate.)
        public static double? Mid(Side s, Func<RunNums, double?> g) { var v = s.Runs.Select(g).Where(x => x != null).Select(x => x.Value).ToList(); return v.Count > 0 ? U.Median(v) : (double?)null; }
        // One row: A, B, the difference in %, which is better ("" under 2%, when neither is good or bad, or when the two
        // are not like for like: comparable false).
        public static string[] Row(Side a, Side b, Tuple<string, Func<RunNums, double?>, bool?> d, bool comparable = true)
        {
            var va = Mid(a, d.Item2); var vb = Mid(b, d.Item2); if (va == null && vb == null) return null;
            string diff = "", better = "";
            if (va != null && vb != null)
            {
                diff = Math.Abs(va.Value) > 0.0001 ? (100 * (vb.Value - va.Value) / Math.Abs(va.Value)).ToString("+0.0;-0.0;0", U.Inv) + "%" : Frames.F1(vb - va);
                if (comparable && d.Item3 != null && Math.Abs(vb.Value - va.Value) > 0.02 * Math.Max(Math.Abs(va.Value), 0.01)) better = (vb > va) == d.Item3 ? "B" : "A";
            }
            return new[] { d.Item1, Frames.F2(va), Frames.F2(vb), diff, better };
        }

        // mismatch: why the two are not like for like (MainUi.ComparisonMismatch), or null. With one, every number is still
        // shown, but no row says which is better.
        public static string Export(string specA, string specB, string mismatch = null)
        {
            var a = Load(specA); var b = Load(specB);
            var dir = Path.Combine(Lab.Export, "Comparisons", Regex.Replace($"{a.Name} ({a.Console}) vs {b.Name} ({b.Console})", "[^A-Za-z0-9._() -]", "-"));
            Directory.CreateDirectory(dir);
            var md = new List<string> { $"# {a.Name} vs {b.Name}", "",
                $"Made {DateTime.Now:yyyy-MM-dd HH:mm} by Leonida Test Lab. A = {a.Name} ({a.Console}, {a.Runs.Count} measured runs), B = {b.Name} ({b.Console}, {b.Runs.Count} measured runs). Numbers are the median of each test's runs; the difference is B against A.", "" };
            foreach (var s in new[] { a, b }) md.Add($"- {(s == a ? "A" : "B")} {s.Name}: {(s.Source != "" ? s.Source : "source not recorded")}{(s.Commit != "" ? ", commit " + s.Commit : "")}");
            if (a.Runs.Count == 0 || b.Runs.Count == 0) { md.Add(""); md.Add("Note: a test without PresentMon frame files has no detailed numbers here."); }
            if (mismatch != null) { md.Add(""); md.Add($"Not like for like: {mismatch}. The numbers are shown, but none of them says which is better."); }
            // Where they differ most: every row with both numbers, by the size of the difference (5% or more), largest first.
            var both = Rows.Select(d => new { d, va = Mid(a, d.Item2), vb = Mid(b, d.Item2) }).Where(x => x.va != null && x.vb != null && Math.Abs(x.va.Value) > 0.0001).ToList();
            var most = both
                .Select(x => new { x.d, x.va, x.vb, pct = 100 * (x.vb.Value - x.va.Value) / Math.Abs(x.va.Value) }).Where(x => Math.Abs(x.pct) >= 5).OrderByDescending(x => Math.Abs(x.pct)).Take(8).ToList();
            md.AddRange(new[] { "", "## Where they differ most", "" });
            if (both.Count == 0) md.Add("Not known: the two have no measured numbers in common to compare.");
            else if (most.Count == 0) md.Add("Nothing differs by 5% or more" + (mismatch == null ? ": the two are the same within run-to-run noise." : "."));
            foreach (var x in most) md.Add($"- {x.d.Item1}: {Frames.F2(x.va)} in A, {Frames.F2(x.vb)} in B ({x.pct:+0;-0}%)" + (x.d.Item3 == null || mismatch != null ? "" : (x.vb > x.va) == x.d.Item3 ? ", B better" : ", A better"));
            md.AddRange(new[] { "", "## Side by side", "", "| | A | B | difference | better |", "|---|---|---|---|---|" });
            foreach (var d in Rows) { var r = Row(a, b, d, mismatch == null); if (r != null) md.Add($"| {r[0]} | {r[1]} | {r[2]} | {r[3]} | {r[4]} |"); }
            md.AddRange(new[] { "", "'better' is left empty under 2% (within run-to-run noise), for numbers that are neither good nor bad by themselves, and for two tests that are not like for like.",
                "", "## How the frame times spread (all measured frames)", "", "| frame time | A | B |", "|---|---|---|" });
            double[] edges = { 0, 16.7, 25, 33.4, 40, 50, 66.7, 100, 200, 100000 };
            string[] names = { "under 16.7 ms (over 60 fps)", "16.7-25 ms (40-60 fps)", "25-33.4 ms (30-40 fps)", "33.4-40 ms (25-30 fps)", "40-50 ms (20-25 fps)", "50-66.7 ms (15-20 fps)", "66.7-100 ms (10-15 fps)", "100-200 ms (5-10 fps)", "over 200 ms (under 5 fps)" };
            for (int i = 0; i < names.Length; i++)
            {
                Func<Side, string> pc = s => s.AllFt.Count > 0 ? Frames.F1(100.0 * s.AllFt.Count(v => v >= edges[i] && v < edges[i + 1]) / s.AllFt.Count) : "";
                md.Add($"| {names[i]} | {pc(a)}% | {pc(b)}% |");
            }
            md.AddRange(new[] { "", "## Settings that differ", "" });
            var diffs = a.Settings.Keys.Concat(b.Settings.Keys).Distinct().OrderBy(k => k).Where(k => (a.Settings.TryGetValue(k, out var x) ? x : null) != (b.Settings.TryGetValue(k, out var y) ? y : null)).ToList();
            if (diffs.Count > 0) { md.Add("| setting | A | B |"); md.Add("|---|---|---|"); foreach (var k in diffs) md.Add($"| {k} | {(a.Settings.TryGetValue(k, out var x) ? x : "(not set)")} | {(b.Settings.TryGetValue(k, out var y) ? y : "(not set)")} |"); }
            else md.Add("None: both run with the same settings.");
            // What changed around the game: the PC itself (driver, Windows, power plan, display) as each side's newest run recorded it.
            md.AddRange(new[] { "", "## What changed on the PC between them", "" });
            var pcDiff = a.Pc.Keys.Union(b.Pc.Keys).Where(k => (a.Pc.TryGetValue(k, out var x) ? x : "") != (b.Pc.TryGetValue(k, out var y) ? y : "")).ToList();
            if (a.Pc.Count == 0 || b.Pc.Count == 0) md.Add("Not known: one of them has no record of the PC.");
            else if (pcDiff.Count == 0) md.Add("Nothing: same graphics driver, Windows, power plan and hardware. A difference in the numbers comes from the game or its settings (or heat and memory: see the rows for temperature, clock and free memory above).");
            else { md.Add("| | A | B |"); md.Add("|---|---|---|"); foreach (var k in pcDiff) md.Add($"| {k.Replace('_', ' ')} | {(a.Pc.TryGetValue(k, out var x) ? x : "")} | {(b.Pc.TryGetValue(k, out var y) ? y : "")} |"); md.Add(""); md.Add("These changed on the PC, not in the game: a difference in the numbers may come from them."); }
            md.AddRange(new[] { "", "## Game warnings and errors that only one of them shows (newest run of each)", "" });
            foreach (var pair in new[] { Tuple.Create("A", a, b), Tuple.Create("B", b, a) })
            {
                var only = pair.Item2.Warn.Where(k => !pair.Item3.Warn.ContainsKey(k.Key)).OrderByDescending(k => k.Value).Take(15).ToList();
                md.Add($"Only {pair.Item1} ({pair.Item2.Name}): {(only.Count > 0 ? "" : "none")}");
                if (only.Count > 0) { md.Add("```"); foreach (var k in only) md.Add(string.Format("{0,5}x  {1}", k.Value, k.Key)); md.Add("```"); }
                md.Add("");
            }
            md.AddRange(new[] { "## Every measured run", "", "| test | run | fps | 1% low | 99% frame ms | stutters | CPU busy ms | GPU busy ms |", "|---|---|---|---|---|---|---|---|" });
            foreach (var s in new[] { a, b }) foreach (var r in s.Runs) md.Add($"| {s.Name} | {r.Label} | {Frames.F1(St(r, "fps_median"))} | {Frames.F1(St(r, "fps_1pct_low"))} | {Frames.F1(St(r, "frametime_p99_ms"))} | {St(r, "stutters")} | {Frames.F1(St(r, "cpu_busy_ms_median"))} | {Frames.F1(St(r, "gpu_busy_ms_median"))} |");
            md.Add(""); md.Add("Chart: compare.png (left: every frame of each test sorted from fastest to slowest; right: fps second by second, one line per run).");
            U.Write(Path.Combine(dir, "Compare.md"), string.Join("\r\n", md) + "\r\n");

            const string colA = "#F2709C", colB = "#4FD1C5";
            using (var bmp = new Bitmap(1400, 560)) using (var g = Frames.NewChart(bmp))
            {
                Frames.Txt(g, "Frame times, fastest to slowest (lower is better)", 70, 6, "#EEE8F2", 11);
                Frames.Txt(g, "fps second by second (higher is better)", 770, 6, "#EEE8F2", 11);
                Frames.Txt(g, "A: " + a.Name, 70, 530, colA, 10); Frames.Txt(g, "B: " + b.Name, 420, 530, colB, 10);
                var all = a.AllFt.Concat(b.AllFt).OrderBy(v => v).ToArray();
                if (all.Length > 0)
                {
                    double ymax = Math.Max(40, Math.Ceiling(Frames.Pct(all, 0.998).Value * 1.1 / 10) * 10);
                    using (var grid = Frames.P("#2A2433", 1))
                    {
                        foreach (var m in new[] { 16.7, 33.3, 50, 66.7, 100, 150, 200 }.Where(m => m <= ymax)) { float y = (float)(34 + 460 - 460 * m / ymax); g.DrawLine(grid, 70, y, 670, y); Frames.Txt(g, m.ToString(U.Inv) + " ms", 8, y - 8, "#A39AB3", 8); }
                        foreach (var pc in new[] { 0, 50, 90, 99 }) { float x = 70 + 600 * pc / 100f; g.DrawLine(grid, x, 34, x, 494); Frames.Txt(g, pc + "%", x - 6, 498, "#877D98", 8); }
                        foreach (var pair in new[] { Tuple.Create(a, colA), Tuple.Create(b, colB) })
                        {
                            var s = pair.Item1.AllFt.OrderBy(v => v).ToArray(); if (s.Length == 0) continue;
                            Frames.Lines(g, Enumerable.Range(0, s.Length).Select(i => 100.0 * i / Math.Max(1, s.Length - 1)).ToArray(), s.Select(v => (double?)v).ToArray(), 70, 34, 600, 460, 100, ymax, pair.Item2, 2);
                        }
                        double fmax = 1; foreach (var s in new[] { a, b }) foreach (var ps in s.PerSec) foreach (var v in ps) if (v > fmax) fmax = v;
                        fmax = Math.Ceiling(fmax * 1.15 / 5) * 5;
                        foreach (var m in new[] { 0, 5, 10, 15, 20, 25, 30, 40, 50, 60 }.Where(m => m <= fmax)) { float y = (float)(34 + 460 - 460 * m / fmax); g.DrawLine(grid, 770, y, 1370, y); Frames.Txt(g, m.ToString(), 745, y - 8, "#A39AB3", 8); }
                        foreach (var pair in new[] { Tuple.Create(a, colA), Tuple.Create(b, colB) })
                            foreach (var ps in pair.Item1.PerSec) { if (ps.Length < 2) continue; Frames.Lines(g, Enumerable.Range(0, ps.Length).Select(i => (double)i).ToArray(), ps.Select(v => (double?)v).ToArray(), 770, 34, 600, 460, Math.Max(1, ps.Length - 1), fmax, pair.Item2, 1.2f); }
                    }
                }
                bmp.Save(Path.Combine(dir, "compare.png"), ImageFormat.Png);
            }
            return dir;
        }
    }
}
