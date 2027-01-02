// The Analysis window's header and its Summary page: one screen with what a benchmarker needs to judge a run (its
// numbers, what limited it, the frame times, whether the asked settings took effect, the PC's health while timed, the
// picture). The categories on the left keep every detail. Whether a setting took effect is the settings check's word
// (Core: SettingsCheck, SettingsRows); this file only draws it.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ltl
{
    public partial class MainUi
    {
        // valid / rejected / warm-up / failed, its colour and why
        static string[] RunVerdict(object run)
        {
            var said = Verdict(run); var code = said[0] is "Failed" or "Rejected" or "Not counted" ? Json.S(run, "fail_code") ?? FailCode.Of(null, Json.S(run, "result"), Json.S(run, "integrity_issue"))?.Code : null; if (code != null && !string.IsNullOrEmpty(said[3])) said[3] += $" ({code})"; return said;
        }
        static string[] Verdict(object run)
        {
            var res = Json.S(run, "result") ?? ""; var kind = Json.S(run, "kind") ?? "";
            var nc = Regex.Match(res, @"not counted: (.*?)(, \d+:\d\d in all)?\)?$"); if (nc.Success && nc.Groups[1].Value != "") return new[] { "Rejected", WarnC, "", char.ToUpper(nc.Groups[1].Value[0]) + nc.Groups[1].Value.Substring(1) };
            bool done = res.StartsWith("done") || res.StartsWith("external");
            if (done && (kind.StartsWith("warm") || Regex.IsMatch(Json.S(run, "label") ?? "", @"-warm\d*$"))) return new[] { "Warm-up", ColC, "", "Shaders and pipelines made; never counted" };
            string no = Json.S(run, "integrity_issue"); if (done && !Json.B(run, "counted", true) && !string.IsNullOrEmpty(no)) return new[] { "Not counted", WarnC, "", char.ToUpper(no[0]) + no.Substring(1) };
            if (done) return new[] { Json.B(run, "counted", true) ? "Valid" : "Not counted", Json.B(run, "counted", true) ? GoodC : WarnC, "", NiceResult(res, Json.S(run, "label")) };
            return new[] { "Failed", BadC, "", NiceResult(res, Json.S(run, "label")) };
        }
        UIElement RunHeader(object run, string dir)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            string src = Json.S(run, "source"), exe = Json.S(run, "exe") ?? "", label = Json.S(run, "label") ?? Path.GetFileName(dir);
            var p = U.Pretty(Json.S(run, "benchmark_build") is { Length: > 0 } ? BuildProgram.NameOf(run) : string.IsNullOrEmpty(src) ? Json.S(run, "build") : U.BuildName(src));
            var eng = Engine.OfExe(exe); string family = eng == null ? Path.GetFileNameWithoutExtension(U.Leaf(exe)) : eng == Engine.Victory ? "VIctory" : eng.Package ?? Path.GetFileNameWithoutExtension(U.Leaf(exe));
            var top = new DockPanel();
            var v = RunVerdict(run); var pill = Pill(v[0], v[1], v[2], false, v[3]); DockPanel.SetDock(pill, Dock.Right); top.Children.Add(pill);
            var nm = new WrapPanel();
            var t = Tx(p[0], 26, TxtC, FontWeights.SemiBold); t.FontFamily = DisplayF; nm.Children.Add(t);
            if (p[1] != "") nm.Children.Add(new TextBlock { Text = p[1], FontSize = 18, Foreground = Brush(Txt2C), Margin = new Thickness(10, 7, 0, 0), FontFamily = DisplayF });
            if (!string.IsNullOrEmpty(family)) nm.Children.Add(new Border { Margin = new Thickness(12, 9, 0, 0), VerticalAlignment = VerticalAlignment.Top, Child = Chip(family == "VIctory" ? "VIctory" : family + " based", Txt2C), ToolTip = "The program it is built on: " + U.Leaf(exe) });
            top.Children.Add(nm); sp.Children.Add(top);
            var meta = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            Action<string, string> m = (txt, tip) => { if (string.IsNullOrEmpty(txt)) return; var x = Tx(txt, 12.5, Txt2C); x.Margin = new Thickness(0, 0, 18, 0); x.ToolTip = tip; meta.Children.Add(x); };
            var lb = Tx(label, 12.5, Txt3C); lb.FontFamily = MonoF; lb.Margin = new Thickness(0, 0, 18, 0); meta.Children.Add(lb);
            if (DateTime.TryParse(Json.S(run, "started"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var st)) m(st.ToString("d MMM yyyy, HH:mm", U.Inv), "When the run started");
            m(Json.S(run, "console"), null);
            var wm = Regex.Match(Json.S(run, "loading") ?? "", @"in the world at (\d+) s"); if (wm.Success) m($"In the world after {wm.Groups[1].Value} s", Json.S(run, "loading"));
            var sec = Json.N(Json.At(run, "frames"), "seconds"); if (sec > 0) m($"{sec:0} s timed", Json.S(run, "measured"));
            m(Json.S(run, "minutes") is string mi && mi != "" ? $"{mi} min in all" : null, null);
            sp.Children.Add(meta);
            if (v[0] == "Rejected" || v[0] == "Failed" || v[0] == "Not counted") { var why = Tx(v[3], 13, v[1]); why.TextWrapping = TextWrapping.Wrap; why.TextTrimming = TextTrimming.None; why.Margin = new Thickness(0, 8, 0, 0); sp.Children.Add(why); }
            return sp;
        }

        // Whether the run's log can tell what happened in the timed seconds: it is there and has the time on its lines. (cleaned
        // up, or a build that prints no times: "no shader work" would be a guess)
        static bool LogTells(string label)
        {
            var dir = Report.RunDir(label); var f = dir == null ? null : Path.Combine(dir, "game-log.txt");
            try { return f != null && File.Exists(f) && !string.IsNullOrEmpty(U.Key(U.Lines(Lab.R(label + "-timed.txt")), "start_utc")) && File.ReadLines(f).Take(2000).Any(l => l.Length > 20 && l[4] == '-' && l[10] == 'T'); } catch { return false; }
        }
        // Whether a line of the run's list of busy programs is the game itself: by its name, else the busiest one over 30%. The
        // Lab leaves some games' programs out of that list (RunnerLaunch.Background): with one of those, every line is another program.
        static bool IsGame(string name, double pct, bool first, string exe) =>
            exe != "" && name.Equals(exe, StringComparison.OrdinalIgnoreCase) || first && pct > 30 && !Regex.IsMatch(exe, "^(victory|xcl|kyty|KytyPS5)$", RegexOptions.IgnoreCase);
        // A category page leads with its few key numbers (analysis.json); null when the category has none or the run has no data.
        UIElement CategoryStrip(string dir, string cat)
        {
            object a = null; try { a = Json.Parse(U.Read(Path.Combine(dir, "analysis.json"))); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (a == null) return null;
            var t = new List<Tuple<string, string, bool>>();
            Action<object, string, string, string, Func<double, bool>> add = (o, k, fmt, lab, warn) => { var v = Json.N(o, k); if (v != null && !double.IsNaN(v.Value)) t.Add(Tuple.Create(string.Format(U.Inv, fmt, v.Value), lab, warn != null && warn(v.Value))); };
            object fr = Json.At(a, "frames"), del = Json.At(a, "frame_delivery"), hun = Json.At(a, "card_hungry"), mem = Json.At(a, "memory"), vm = Json.At(a, "video_memory"), pc = Json.At(a, "pc"), pg = Json.At(a, "paging"), up = Json.At(a, "upload_traffic"), cw = Json.At(a, "compiled_while_timed");
            Frames.DropThinLow01(fr);
            switch (cat)
            {
                case "Frames": add(fr, "fps_median", "{0:0.0}", "fps, median", null); add(fr, "fps_1pct_low", "{0:0.0}", "1% low", null); add(fr, "fps_01pct_low", "{0:0.0}", "0.1% low", null); add(fr, "frametime_p99_ms", "{0:0.0} ms", "99% of frames under", null); add(fr, "frametime_max_ms", "{0:0} ms", "longest frame", v => v > 100); add(fr, Json.N(fr, "hitches") != null ? "hitches" : "stutters", "{0:0}", "stutters", v => v > 0); add(del, "off_beat_pct", "{0:0.0}%", "shown off the beat", v => v > 10); break;
                case "CPU": add(fr, "cpu_busy_ms_median", "{0:0.0} ms", "CPU busy a frame", null); add(fr, "frametime_median_ms", "{0:0.0} ms", "frame", null); add(fr, "gpu_wait_ms_median", "{0:0.0} ms", "card waited for the CPU", v => v > 2); add(hun, "frames_pct", "{0:0}%", "frames the card waited", v => v > 10); break;
                case "Memory and disk": add(mem, "game_committed_peak_mb", "{0:0} MB", "game's memory, peak", null); add(mem, "ram_free_min_mb", "{0:0} MB", "free RAM, lowest", v => v < 1024); add(pg, "pages_read_per_s", "{0:0}", "pages read from disk a second", v => v > 1000); add(up, "disk_read_mb_s", "{0:0.0} MB/s", "disk read", null); break;
                case "Graphics card": add(fr, "gpu_busy_ms_median", "{0:0.0} ms", "card busy a frame", null); add(pc, "gpu_3d_pct_avg", "{0:0}%", "card 3D use", null); add(vm, "peak_mb", "{0:0} MB", "video memory, peak", null); add(vm, "shared_peak_mb", "{0:0} MB", "shared memory, peak", v => v > 2048); break;
                case "Inside the frame": add(fr, "frametime_median_ms", "{0:0.0} ms", "frame", null); add(fr, "cpu_busy_ms_median", "{0:0.0} ms", "CPU busy", null); add(fr, "gpu_busy_ms_median", "{0:0.0} ms", "card busy", null); add(fr, "gpu_latency_ms_median", "{0:0.0} ms", "start to card", null); break;
                case "Problems": add(fr, Json.N(fr, "hitches") != null ? "hitches" : "stutters", "{0:0}", "stutters", v => v > 0); add(del, "shown_late", "{0:0}", "frames shown late", v => v > 0); add(cw, "seconds", "{0:0} s", "shaders built while timed", v => v > 0); add(fr, "never_shown_pct", "{0:0.0}%", "frames never shown", v => v > 0); break;
            }
            if (t.Count == 0) return null;
            var strip = new UniformGrid { Rows = 1 };
            foreach (var x in t) { var s = Stat(x.Item1, x.Item2, 22, x.Item3 ? WarnC : TxtC); s.Margin = new Thickness(0, 0, 14, 0); strip.Children.Add(s); }
            return new Border { Background = Brush(SurfC), BorderBrush = Brush(LineC), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(0, 6, 0, 6), Child = strip };
        }
        // (the summary part's lines, a person's note with them; "Top findings", put before it, has none. An analysis that failed says why.)
        static List<string> StandsOut(List<Analysis.Part> parts)
        {
            var p = parts.FirstOrDefault(x => x.Title == "Summary"); if (p == null) return parts.Where(x => x.Category == "Summary" && x.Table.Count == 0 && !string.IsNullOrEmpty(x.Text)).Select(x => x.Title + ": " + x.Text).ToList();
            return p.Table.Where(l => l.StartsWith("- ") && !Regex.IsMatch(l, @"^- [\d.]+ fps, 1% low")).Select(l => l.Substring(2)).ToList();
        }
        UIElement RunDashboard(object run, string dir, List<Analysis.Part> parts, Action toProblems)
        {
            var sp = new StackPanel(); var fr = Json.At(run, "frames"); string label = Json.S(run, "label") ?? "";
            Func<string, double> N = k => Json.N(fr, k) ?? double.NaN;
            Func<UIElement, Border> panel = c => new Border { Background = Brush(SurfC), BorderBrush = Brush(LineC), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12, 16, 14), Child = c };
            Func<string, TextBlock> head = t => { var h = Tx(t, 15, TxtC, FontWeights.SemiBold); h.FontFamily = DisplayF; h.Margin = new Thickness(0, 0, 0, 8); return h; };
            if (fr == null) { sp.Children.Add(Tx("This run was not timed: it has no frame numbers. Problems and Setup say why.", 14, Txt2C)); }
            else
            {
                // 1. the numbers
                double cap = 0; foreach (var l in BugReport.AskedOf(label).Select(x => Regex.Replace(x, @"\s*\([^)]*\)\s*$", ""))) { var mc = Regex.Match(l, "^[A-Z0-9]+_" + SettingName.CapWords + @"=(\d+)$"); if (mc.Success) cap = Community.NoCap(mc.Groups[2].Value) ? 0 : U.D(mc.Groups[2].Value); }   // (1000 and up is no cap: no tile)
                Func<string, string, string, string> Nf = (k, fmt, unit) => { var v = N(k); return double.IsNaN(v) ? "–" : v.ToString(fmt, U.Inv) + (unit ?? ""); };   // (a value an older run has not got: a dash, not NaN)
                var strip = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 12) };
                Action<string, string, string, string> tile = (val, lab, col, tip) => { var s = Stat(val, lab, 28, col, tip); s.Margin = new Thickness(0, 0, 14, 0); strip.Children.Add(s); };
                tile(Nf("fps_median", "0.0", null), "fps, median", AccC, $"Average {N("fps_average"):0.0} fps over {N("frames"):0} frames");
                tile(Nf("fps_1pct_low", "0.0", null), "1% low", TxtC, "fps of the 99th percentile frame time");
                tile(Nf("fps_01pct_low", "0.0", null), "0.1% low", TxtC, "fps of the slowest 0.1% of frames; a dash when fewer than 1,000 were timed");
                tile(Nf("frametime_p99_ms", "0.0", " ms"), "99% of frames under", TxtC, null);
                tile(Nf("frametime_max_ms", "0.0", " ms"), "longest frame", N("frametime_max_ms") > 100 ? WarnC : TxtC, null);
                var stk = double.IsNaN(N("hitches")) ? "stutters" : "hitches"; tile(Nf(stk, "0", null), "stutters", N(stk) > 0 ? WarnC : TxtC, stk == "hitches" ? "Frames that took over twice as long as the ones just before; neighbours count as one" : "Frames that took over twice the median");
                if (cap > 0 && !double.IsNaN(N("fps_median"))) tile($"{100 * N("fps_median") / cap:0}%", $"of the {cap:0} fps cap", N("fps_median") >= cap * 0.97 ? WarnC : TxtC, "At the cap: the build may be faster than this shows");
                sp.Children.Add(panel(strip));
                var each = FlightPlaces.Averages(label);
                if (each.Count > 0) { var t = Tx("Average of its parts: " + string.Join("  ·  ", each.Select(p => $"{p.Name} {U.F(p.Fps, "0.0")} fps, 1% low {U.F(p.Low, "0.0")}")), 13.5, Txt2C); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(2, 10, 0, 0); sp.Children.Add(t); }
                // 2. what limited it
                string lim = Frames.LimitOf(fr); double cpu = N("cpu_busy_ms_median"), gpu = N("gpu_busy_ms_median"), ft = N("frametime_median_ms");
                string verdict = lim switch { "both" => "Limited by the CPU and the card about equally", "CPU" => "Limited by the CPU", "GPU" => "Limited by the graphics card", "cap" => "Limited by a frame limit", _ => "" };
                if (verdict != "")
                {
                    var vr = new WrapPanel { Margin = new Thickness(2, 12, 0, 12) };
                    vr.Children.Add(new TextBlock { Text = "", FontFamily = Mdl2, FontSize = 15, Foreground = Brush(AccC), Margin = new Thickness(0, 2, 10, 0) });
                    var vt = Tx(verdict, 16, TxtC, FontWeights.SemiBold); vt.FontFamily = DisplayF; vr.Children.Add(vt);
                    if (!double.IsNaN(cpu) && !double.IsNaN(gpu) && !double.IsNaN(ft)) vr.Children.Add(new TextBlock { Text = $"CPU busy {cpu:0.0} ms, card busy {gpu:0.0} ms, of a {ft:0.0} ms frame", FontSize = 13.5, Foreground = Brush(Txt2C), Margin = new Thickness(14, 2, 0, 0), ToolTip = "Medians per frame, from PresentMon. A card that is busy nearly the whole frame limits the fps; one with time left waits for the CPU." });
                    sp.Children.Add(vr);
                }
            }
            // 3. frame times, and the picture beside them
            var row = new Grid { Margin = new Thickness(0, 0, 0, 12) }; row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.1, GridUnitType.Star) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var fp = parts.FirstOrDefault(x => x.Title == "Frames");
            if (fp != null)
            {
                var c = new StackPanel();
                UIElement chart = null; if (fp.Spec != null) { try { chart = ChartView.Make(fp.Spec); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                if (chart == null && fp.Chart != null) chart = Picture(Path.Combine(dir, fp.Chart), 0);
                if (chart != null) { c.Children.Add(chart); row.Children.Add(panel(c)); }
            }
            // the picture when the timing started (the deck, or the first screenshot) and when it ended
            var shots = new[] { File.Exists(Path.Combine(dir, "screenshot-deck.jpg")) ? Path.Combine(dir, "screenshot-deck.jpg") : Directory.GetFiles(dir, "screenshot-at-*.jpg").OrderBy(x => x.Length).ThenBy(x => x).FirstOrDefault(), Path.Combine(dir, "screenshot-end.jpg") }.Where(File.Exists).ToList();
            if (shots.Count > 0)
            {
                var c = new StackPanel();
                foreach (var shot in shots)
                {
                    var cap = Tx(shot.EndsWith("-end.jpg") ? "When the timing ended" : "When the timing started", 12.5, Txt2C); cap.Margin = new Thickness(0, c.Children.Count == 0 ? 0 : 12, 0, 6); c.Children.Add(cap);
                    var im = Picture(shot, 8); im.MaxHeight = 200; im.HorizontalAlignment = HorizontalAlignment.Left; im.Cursor = Cursors.Hand; im.ToolTip = "Open the picture"; im.MouseLeftButtonUp += (s, e) => U.Open(shot); c.Children.Add(im);
                }
                var pp = panel(c); Grid.SetColumn(pp, fp != null ? 2 : 0); row.Children.Add(pp);
            }
            sp.Children.Add(row);
            if (PartPictures.InFolder(dir) is { Count: > 0 } ofParts)
            {
                var c = new StackPanel(); c.Children.Add(head("A picture of each part")); var all = new WrapPanel(); c.Children.Add(all);
                foreach (var (name, file) in ofParts)
                {
                    var one = new StackPanel { Width = 230, Margin = new Thickness(0, 0, 12, 0) }; one.Children.Add(Tx(name, 12.5, Txt2C));
                    var im = Picture(file, 8); im.Margin = new Thickness(0, 6, 0, 0); im.Cursor = Cursors.Hand; im.ToolTip = "Open the picture"; im.MouseLeftButtonUp += (s, e) => U.Open(file); one.Children.Add(im); all.Children.Add(one);
                }
                var pp = panel(c); pp.Margin = new Thickness(0, 0, 0, 12); sp.Children.Add(pp);
            }
            // 4. settings that took effect, and health while timed
            var two = new Grid { Margin = new Thickness(0, 0, 0, 12) }; two.ColumnDefinitions.Add(new ColumnDefinition()); two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); two.ColumnDefinitions.Add(new ColumnDefinition());
            // (an older run's page is worked out from its whole log: on a worker, the window answers meanwhile)
            void drawTwo(SettingsRows.Page page, List<Dictionary<string, string>> nv, List<Dictionary<string, string>> pa)
            {
                two.Children.Clear();
                {
                    var c = new StackPanel(); c.Children.Add(head("Settings that took effect"));
                    var g = new Grid(); foreach (var cw in new[] { 26.0, 150, -1, -1 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = cw < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(cw) });
                    int r = 0; g.RowDefinitions.Add(new RowDefinition()); foreach (var h in new[] { Tuple.Create(2, "Asked"), Tuple.Create(3, "In the game's log") }) { var ht = Tx(h.Item2, 11.5, Txt3C); Grid.SetColumn(ht, h.Item1); g.Children.Add(ht); }
                    foreach (var t in page.Rows)
                    {
                        r++; g.RowDefinitions.Add(new RowDefinition());
                        string col = t.State == "ok" ? GoodC : t.State == "bad" ? BadC : t.State == "warn" ? WarnC : Txt3C, ic = t.State == "ok" ? "" : t.State == "bad" ? "" : t.State == "warn" ? "" : "";
                        var i = new TextBlock { Text = ic, FontFamily = Mdl2, FontSize = 12, Foreground = Brush(col), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 5) };
                        var n = Tx(t.Name, 13, TxtC); n.ToolTip = t.Tip; var a = Tx(t.Asked ?? "Not set", 13, t.Asked == null ? Txt3C : Txt2C); var gv = Tx(t.Got, 13, t.State == "bad" ? BadC : t.State == "warn" ? WarnC : TxtC); gv.ToolTip = t.Got;
                        foreach (var e in new UIElement[] { i, n, a, gv }) { Grid.SetRow(e, r); Grid.SetColumn(e, Array.IndexOf(new UIElement[] { i, n, a, gv }, e)); g.Children.Add(e); }
                    }
                    c.Children.Add(g); two.Children.Add(panel(c));
                }
                {
                    var c = new StackPanel(); c.Children.Add(head("Health while timed"));
                    var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                    int r = -1; Action<string, string, string, string, Action> add = (name, val, state, tip, click) =>
                    {
                        if (string.IsNullOrEmpty(val)) return; r++; g.RowDefinitions.Add(new RowDefinition());
                        string col = state == "ok" ? GoodC : state == "bad" ? BadC : state == "warn" ? WarnC : Txt3C, ic = state == "ok" ? "" : state == "bad" ? "" : state == "warn" ? "" : "";
                        var i = new TextBlock { Text = ic, FontFamily = Mdl2, FontSize = 12, Foreground = Brush(col), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 5) }; Grid.SetRow(i, r); g.Children.Add(i);
                        var n = Tx(name, 13, TxtC); n.ToolTip = tip; Grid.SetRow(n, r); Grid.SetColumn(n, 1); g.Children.Add(n);
                        var v = Tx(val, 13, state == "bad" ? BadC : state == "warn" ? WarnC : TxtC); v.ToolTip = tip; Grid.SetRow(v, r); Grid.SetColumn(v, 2); g.Children.Add(v);
                        if (click != null) { v.Foreground = Brush(AccC); v.Cursor = Cursors.Hand; v.TextDecorations = TextDecorations.Underline; v.MouseLeftButtonUp += (s, e) => click(); }
                    };
                    
                    Func<List<Dictionary<string, string>>, string, List<double>> col2 = (rows, pre) => { if (rows.Count == 0) return new List<double>(); var k = rows[0].Keys.FirstOrDefault(x => x.Trim().StartsWith(pre)); return k == null ? new List<double>() : rows.Select(x => x.Get(k)).Where(x => U.TryD(x, out _)).Select(x => U.D(x)).ToList(); };
                    var used = col2(nv, "memory.used"); var tot = col2(nv, "memory.total"); var util = col2(nv, "utilization.gpu");
                    double room = (Json.N(Json.At(run, "pc"), "gpu_vram_gb") ?? 0) * 1024; if (tot.Count > 0) room = tot.Max(); if (used.Count == 0) used = col2(pa, "vram_used_mb");
                    if (used.Count > 0) add("Video memory, peak", room > 0 ? $"{used.Max() / 1024:0.0} of {room / 1024:0.0} GB" : $"{used.Max() / 1024:0.0} GB", room > 0 && used.Max() >= room * 0.95 ? "bad" : "ok", "The card's memory in use; near full, textures spill to RAM and frames stall", null);
                    var freeR = col2(pa, "ram_free_mb"); var pin = col2(pa, "pages_read_from_disk_per_s");
                    if (freeR.Count > 0) { double mbps = pin.Count > 0 ? pin.Average() * 4 / 1024 : 0; add("RAM free, lowest", $"{freeR.Min() / 1024:0.0} GB" + (mbps >= 1 ? $", {mbps:0} MB/s paged in" : ""), freeR.Min() < 1024 ? (mbps >= 5 ? "bad" : "warn") : "ok", "Under 1 GB free with paging from disk: the PC is short of RAM and frames wait on the disk", null); }
                    var commit = Regex.Match(Json.S(run, "memory") ?? "", @"(?:Windows|Linux) ([\d.]+) of ([\d.]+) GB committed at most \((\d+)%\)"); var sys = SystemWords.Of(label); if (commit.Success) add(sys.Name + " memory, peak", $"{commit.Groups[1].Value} of {commit.Groups[2].Value} GB ({commit.Groups[3].Value}%)", U.D(commit.Groups[3].Value) >= 90 ? "bad" : "ok", $"Committed memory against {sys.Its} limit (RAM plus {sys.PageFile})", null);
                    if (util.Count > 0) { var su = util.OrderBy(x => x).ToList(); add("Graphics card busy", $"{su[su.Count / 2]:0}% median", "info", "The card's own readings, once a second while timed", null); }
                    var bt = col2(pa, "game_busiest_thread_pct"); if (bt.Count > 0) add("Busiest game thread", $"{bt.Average():0}% of a core, {bt.Max():0}% at most", bt.Average() >= 90 ? "warn" : "info", "Near 100%: one thread holds the frame back, more cores will not help", null);
                    int hitches = page.Hitches, shaders = page.Shaders;
                    add("Shader builds while timed", shaders < 0 ? "Not in the log" : shaders == 0 ? "None" : shaders + " log reports", shaders < 0 ? "info" : shaders == 0 ? "ok" : "bad", "Pipelines made during the timed seconds cause stutters; warm the build up and run it again", null);
                    add("Hitches while timed", hitches < 0 ? "Not in the log" : hitches == 0 ? "None" : hitches.ToString(), hitches < 0 ? "info" : hitches == 0 ? "ok" : "warn", "Frames the build itself reported as hitches during the timed seconds", null);
                    int warns = U.Lines(Path.Combine(dir, "game-warnings.txt")).Select(l => Regex.Match(l, @"^\s*(\d+)x\s")).Where(m => m.Success).Sum(m => int.Parse(m.Groups[1].Value));
                    add("Warnings and errors", warns + " in the log", warns == 0 ? "ok" : "info", "Open the list (Problems)", warns > 0 ? toProblems : null);
                    string game = Path.GetFileNameWithoutExtension(U.Leaf(Json.S(run, "exe") ?? "")); var bg = Regex.Matches(Json.S(run, "background") ?? "", @"- ([^:\r\n]+): ([\d.]+)% of the CPU").Cast<Match>().Where((x, i) => !IsGame(x.Groups[1].Value, U.D(x.Groups[2].Value), i == 0, game)).FirstOrDefault();
                    if (bg != null) add("Other programs", $"{bg.Groups[1].Value} used {bg.Groups[2].Value}% of the CPU", U.D(bg.Groups[2].Value) >= 3 ? "warn" : "ok", "The busiest program besides the game while it ran", null);
                    c.Children.Add(g); var hp = panel(c); Grid.SetColumn(hp, 2); two.Children.Add(hp);
                }
            }
            // (read before, and its readings are small, as nearly always: at once, with no line that says "reading")
            string card = Data.CardCsvIn(dir), pc = Path.Combine(dir, "pc-activity.csv"); bool small = new[] { card, pc }.All(x => !File.Exists(x) || new FileInfo(x).Length < 512 * 1024);
            if (small && SettingsRows.Ready(dir, label) is { } known) drawTwo(known, U.Csv(card), U.Csv(pc));
            else
            {
                var wait = Tx("Reading the game's log…", 13, Txt3C); Grid.SetColumnSpan(wait, 3); two.Children.Add(wait);
                System.Threading.Tasks.Task.Run(() =>
                {
                    SettingsRows.Page got; List<Dictionary<string, string>> nv = null, pa = null; string why = null; try { got = SettingsRows.Load(dir, label); nv = U.Csv(card); pa = U.Csv(pc); } catch (Exception e) { got = null; why = e.Message; }
                    win.Dispatcher.BeginInvoke(new Action(() => { if (got != null) drawTwo(got, nv, pa); else wait.Text = "The game's log could not be read: " + why; }));
                });
            }
            sp.Children.Add(two);
            // 5. what stands out (the analysis' own findings, minus the numbers already shown)
            var sum = StandsOut(parts);
            if (sum != null && sum.Count > 0)
            {
                var c = new StackPanel(); c.Children.Add(head("What stands out"));
                foreach (var l in sum) { var t = Tx("•  " + l, 13.5, TxtC); t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; t.Margin = new Thickness(0, 3, 0, 3); t.MaxWidth = 980; t.HorizontalAlignment = HorizontalAlignment.Left; c.Children.Add(t); }
                sp.Children.Add(panel(c));
            }
            return sp;
        }
        static FrameworkElement Picture(string file, double radius)
        {
            try
            {
                var bi = Paint.Picture(file, 1200);
                var img = new Image { Source = bi, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };
                return new Border { CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = img };
            }
            catch { return new TextBlock(); }
        }
    }
}
