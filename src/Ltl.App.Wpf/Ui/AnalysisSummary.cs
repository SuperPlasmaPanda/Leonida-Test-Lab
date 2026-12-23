// The Analysis window's header and its Summary page: one screen with what a benchmarker needs to judge a run (its
// numbers, what limited it, the frame times, whether the asked settings took effect, the PC's health while timed, the
// picture). The categories on the left keep every detail.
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
            var p = U.Pretty(string.IsNullOrEmpty(src) ? Json.S(run, "build") : U.BuildName(src));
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

        // One row of the settings check: what was asked, what the game's log shows, ok / bad / warn / info.
        class Took { public string Name, Asked, Got, State, Tip; }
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
        // The settings the test asked for, against what the game's log says took effect; and from the same pass over the
        // log, the hitches and shader builds inside the timed seconds (-1: the log can not tell).
        static List<Took> SettingsTook(string dir, string label, out int hitches, out int shaders)
        {
            hitches = 0; shaders = 0; bool clock = false; var rows = new List<Took>();
            var ask = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // (what the game was given, as the settings check takes it: its launcher's lines, the test's over them, the Lab's own no-cap lines over both,
            //  then the build pack's test settings for the names still left out)
            foreach (var l in SettingsCheck.Asked(SettingsCheck.AsGiven(U.Lines(Lab.R(label + "-switches.txt")), U.Lines(Lab.R(label + "-uncapped.txt")), null))) { var kv = l.Split(new[] { '=' }, 2); ask[kv[0]] = kv[1].Trim(); }
            foreach (var l in SettingsCheck.Asked(U.Lines(Lab.R(label + "-pack-settings.txt")))) { var kv = l.Split(new[] { '=' }, 2); if (!ask.ContainsKey(kv[0])) ask[kv[0]] = kv[1].Trim(); }
            Func<string, string> A = suf => ask.Where(k => Regex.IsMatch(k.Key, @"^[A-Z0-9]+_(VKX_)?" + suf + "$")).Select(k => k.Value).FirstOrDefault();
            // the timed seconds, in the log's own clock (UTC)
            string t0 = null, t1 = null; var tl = U.Lines(Lab.R(label + "-timed.txt"));
            if (DateTime.TryParse(U.Key(tl, "start_utc"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var ts)) { t0 = ts.ToString("yyyy-MM-ddTHH:mm:ss", U.Inv); t1 = ts.AddSeconds(U.D(U.Key(tl, "seconds"), 30)).ToString("yyyy-MM-ddTHH:mm:ss", U.Inv); }
            var keep = new List<string>(); var ups = new List<string>(); int nl = 0; var f = Path.Combine(dir, "game-log.txt");
            var want = new Regex(@"^(resolution|frame rate|settings|dlss)\s{2,}|feature made|upscaler=""|Ray Reconstruction|ray_reconstruction|host pads: connected|on DLSS's picture|frame generation: on| start: .*switches=|frame interval: applied ");
            // (a frame report "N without a host pipeline (M being made)" counts when N or M is not 0)
            var shaderRx = new Regex(@"shader translated|pipeline: make|making=[1-9]|\b[1-9]\d* without a host pipeline|without a host pipeline \([1-9]|made [1-9][\d.]* that a draw");
            if (File.Exists(f))
                foreach (var l in File.ReadLines(f))
                {
                    if (t0 != null && l.Length > 20 && l[4] == '-' && l[10] == 'T') { clock = true; var c = l.Substring(0, 19); if (string.CompareOrdinal(c, t0) >= 0 && string.CompareOrdinal(c, t1) <= 0) { if (l.Contains("hitch:")) hitches++; if (shaderRx.IsMatch(l)) shaders++; } }
                    if (want.IsMatch(l)) keep.Add(l);
                    if (nl++ < 5000 || l.Length < 1000 && Regex.IsMatch(l, Upscale.AtWork)) ups.Add(l);   // (what the settings check reads of the upscaler)
                }
            // (what the upscaler did, of any build's log; sizes counted from the window's own, "present=", say nothing sure of the picture's)
            var ux = Upscale.Read(ups) ?? new Upscale.Seen(); if (ux.Line != null && Regex.IsMatch(ux.Line, @"\bpresent\w*\s*[=:]")) { ux.Ratio = 0; ux.OutW = 0; }
            // red only for what the log shows to be otherwise: a log that names no value says nothing against the one asked
            Func<bool?[], string> judge = x => x.Contains(false) ? "bad" : x.Contains(true) ? "ok" : "info";
            if (!clock) hitches = shaders = -1;   // (no log, or none with the time on its lines: what happened while timed is not known)
            Func<string, Match> F = rx => keep.Select(l => Regex.Match(l, rx)).FirstOrDefault(x => x.Success) ?? Match.Empty;
            Func<string, string> X = s => (s ?? "").Replace("x", "×");
            // resolution
            var res = F(@"output size this run: (\d+x\d+)"); string aRes = A("RESOLUTION");
            var madeFor = F(@"feature made render=\d+x\d+ output=(\d+x\d+)");   // (the title's own size has no number in its line: the size the upscaler was made for is it)
            string gotRes = res.Success ? res.Groups[1].Value : madeFor.Success ? madeFor.Groups[1].Value : ux.OutW > 0 ? ux.OutW + "x" + ux.OutH : null;
            rows.Add(new Took { Name = "Resolution", Asked = aRes == null ? null : X(aRes), Got = gotRes == null ? "Not in the log" : X(gotRes), State = judge(new bool?[] { gotRes == null || !Regex.IsMatch(aRes ?? "", @"^\d+x\d+$") ? null : aRes == gotRes }), Tip = "The picture the game outputs (its back buffer)" });
            // upscaler and scale
            var made = F(@"feature made render=(\d+)x(\d+) output=(\d+)x(\d+)"); var gb = F(@"size=\[(\d+), (\d+)\]"); var up = F(@"upscaler=""([^""]+)"""); bool dlssPic = F(@"on DLSS's picture").Success;
            double rw = made.Success ? U.D(made.Groups[1].Value) : gb.Success ? U.D(gb.Groups[1].Value) : 0, ow = made.Success ? U.D(made.Groups[3].Value) : res.Success ? U.D(res.Groups[1].Value.Split('x')[0]) : 0;
            string upName = (up.Success ? up.Groups[1].Value : made.Success || dlssPic ? "DLSS" : ux.Kind != null ? Upscale.Name(ux.Kind) : "").Replace("Ray Reconstruction", "RR"); string aUp = A("UPSCALER"), aScale = A("UPSCALER_SCALE");
            // (the upscaler asked for, by its kind; a log that says it is not there says it did not take)
            string aKind = Regex.IsMatch(aUp ?? "", "xess", RegexOptions.IgnoreCase) ? "xess" : Regex.IsMatch(aUp ?? "", "fsr", RegexOptions.IgnoreCase) ? "fsr" : Regex.IsMatch(aUp ?? "", "dlss|dlaa", RegexOptions.IgnoreCase) ? "dlss" : null;
            string gone = upName == "" && aKind != null ? ux.Missing(aKind) : null; double share = rw > 0 && ow > 0 ? rw / ow : ux.Ratio;
            string gotUp = gone != null ? Upscale.Name(aKind) + " not available" : upName == "" ? "Not in the log" : upName + (rw > 0 && ow > 0 ? $", {rw / ow:0.00} ({(made.Success ? made.Groups[1].Value + "×" + made.Groups[2].Value : gb.Groups[1].Value + "×" + gb.Groups[2].Value)})" : share > 0 ? $", {share:0.00}" : "");
            bool? upOk = gone != null ? false : upName == "" ? null : aKind != null ? Upscale.KindOf(upName) is string k ? k == aKind : null : Regex.IsMatch(aUp ?? "", "^(off|none|0)$", RegexOptions.IgnoreCase) && Upscale.KindOf(upName) != null ? false : null;
            double aShare = Upscale.RatioOf(aScale); bool? scOk = aShare == 0 || share == 0 ? null : Math.Abs(share - aShare) < 0.02;
            rows.Add(new Took { Name = "Upscaler", Asked = aUp == null ? null : aUp + (aScale != null ? ", " + (aShare > 0 ? aShare.ToString("0.00", U.Inv) : aScale) : ""), Got = gotUp, State = judge(new[] { upOk, scOk }), Tip = "The upscaler the game made, and the share of the output it draws at" });
            // ray reconstruction
            bool rrOn = F(@"ray_reconstruction=true|Ray Reconstruction: G-buffer pass matched|Ray Reconstruction: the guide decode pass is made|upscaler=""DLSS Ray Reconstruction").Success || ux.Rr == true; string aRR = A("RR") ?? A("DLSS_RR") ?? (aUp != null && aUp.EndsWith("rr", StringComparison.OrdinalIgnoreCase) ? "on" : null);
            bool aRROn = aRR != null && Regex.IsMatch(aRR, "^(on|1|true)$", RegexOptions.IgnoreCase);
            bool rrTold = rrOn || ux.Rr == false || up.Success || ux.Kind == "xess" || ux.Kind == "fsr" || gone != null;   // (named as off, or another upscaler made the picture)
            rows.Add(new Took { Name = "Ray Reconstruction", Asked = aRR == null ? null : aRROn ? "On" : "Off", Got = rrOn ? "On" : rrTold ? "Off" : "Not in the log", State = judge(new bool?[] { aRR == null || !rrTold ? null : aRROn == rrOn }), Tip = "DLSS Ray Reconstruction in place of the game's own denoisers" });
            // frame cap
            var cap = F(@"^frame rate\s+.*?made (\d+)"); var cap2 = F(@"^frame rate\s+.*?(\d+) frames a second"); string aCap = A("FRAME_RATE");
            // (a Beer build names no number when nothing holds its frames: "frame pacing Off: no frame-rate cap")
            // (LMB 0.8.0 has no "frame rate" line: "frame interval: applied startup LARP_FRAME_RATE setting fps=30 interval=33.333ms")
            var cap3 = F(@"frame interval: applied .*?\bfps=(\d+)");
            string gotCap = cap.Success ? cap.Groups[1].Value : F(@"^frame rate\s+.*?\bno frame-rate cap\b").Success ? "unlimited" : cap2.Success ? cap2.Groups[1].Value : cap3.Success ? cap3.Groups[1].Value : "";
            rows.Add(new Took { Name = "Frame cap", Asked = aCap == null ? null : Community.NoCap(aCap) ? "Uncapped" : aCap + " fps", Got = gotCap == "" ? "Not in the log" : Community.NoCap(gotCap) ? "Uncapped" : gotCap + " fps", State = aCap == null || gotCap == "" ? "info" : aCap == gotCap || Community.NoCap(aCap) && Community.NoCap(gotCap) ? "ok" : "bad", Tip = "The fps the game is held to" });   // (a log that names no cap says nothing against it)
            // frame generation: generated frames count in PresentMon's fps
            var fg = F(@"frame generation by (\w+) at the start, (\d+) generated"); bool fgOff = F(@"frame generation off at the start").Success; var fgOn = F(@"\b(?:DLSS|FSR|XeSS) frame generation: on, (\d+) generated");
            // (else the build's own line of what it started with, as VODKA, LMB, Beer and Thanos print it: the last value named is in effect)
            var fgSet = Regex.Match(ups.Take(5000).Select(l => Regex.Matches(l, @"\bframe_generation=\w+")).Where(x => x.Count > 0).Select(x => x[x.Count - 1].Value).LastOrDefault() ?? "", @"=(\w+)$");
            if (!fgOff && fgSet.Success && FrameGenOff.Off(fgSet.Groups[1].Value)) fgOff = true;
            string gotFg = fg.Success ? $"On, {fg.Groups[1].Value} ({int.Parse(fg.Groups[2].Value) + 1}x)" : fgOn.Success ? $"On ({int.Parse(fgOn.Groups[1].Value) + 1}x)" : fgOff ? "Off" : "Not in the log";
            var aFg = F(@"options set: .*?frame_generation=(\w+)"); string aFgS = A("FRAME_GENERATION") ?? (aFg.Success ? aFg.Groups[1].Value : null);
            rows.Add(new Took { Name = "Frame generation", Asked = aFgS, Got = gotFg, State = gotFg.StartsWith("On") ? "warn" : "info", Tip = "On: generated frames are counted in the fps, so it is not like for like with a run without it" });
            // motion blur
            var mb = F(@"ours put in: .*?motion_blur (on|off)"); var mb2 = F(@"(?:options set|title's own values): .*?motion_blur=(on|off)"); string aMb = A("MOTION_BLUR");
            string gotMb = mb.Success ? mb.Groups[1].Value : mb2.Success ? mb2.Groups[1].Value : "";
            rows.Add(new Took { Name = "Motion blur", Asked = aMb, Got = gotMb == "" ? "Not in the log" : char.ToUpper(gotMb[0]) + gotMb.Substring(1), State = aMb == null || gotMb == "" ? "info" : Regex.IsMatch(aMb, "^(on|1)$", RegexOptions.IgnoreCase) == (gotMb == "on") ? "ok" : "bad" });
            // controller: a benchmark runs with none
            var pad = F(@"host pads: connected: (.+?) slot=");
            rows.Add(new Took { Name = "Controller", Asked = A("DUALSENSE") == "0" ? "DualSense off" : null, Got = pad.Success ? pad.Groups[1].Value.Replace(" Wireless Controller", "") + " connected" : File.Exists(f) ? "None" : "Not in the log", State = pad.Success ? "warn" : File.Exists(f) ? "ok" : "info", Tip = "A controller reaching the game can move the view during the timing" });
            // every setting the test gave, seen by the build at its start
            var start = keep.FirstOrDefault(l => l.Contains(" start: ") && l.Contains("switches="));
            if (start != null)
            {
                var pre = Regex.Match(start, @"\(""([A-Z0-9]+_)").Groups[1].Value; var given = ask.Keys.Where(k => pre != "" && k.StartsWith(pre)).ToList();
                var missing = given.Where(k => !start.Contains("(\"" + k + "\", \"")).ToList();
                rows.Add(new Took { Name = "Test's settings", Asked = given.Count + " given", Got = missing.Count == 0 ? "All seen by the build" : $"{missing.Count} not seen: " + string.Join(", ", missing.Take(4)), State = given.Count == 0 ? "info" : missing.Count == 0 ? "ok" : "bad", Tip = "Each " + pre + " setting of the test, in the list the build printed at its start" });
            }
            return rows;
        }

        // A category page leads with its few key numbers (analysis.json); null when the category has none or the run has no data.
        UIElement CategoryStrip(string dir, string cat)
        {
            object a = null; try { a = Json.Parse(U.Read(Path.Combine(dir, "analysis.json"))); } catch { }
            if (a == null) return null;
            var t = new List<Tuple<string, string, bool>>();
            Action<object, string, string, string, Func<double, bool>> add = (o, k, fmt, lab, warn) => { var v = Json.N(o, k); if (v != null && !double.IsNaN(v.Value)) t.Add(Tuple.Create(string.Format(U.Inv, fmt, v.Value), lab, warn != null && warn(v.Value))); };
            object fr = Json.At(a, "frames"), del = Json.At(a, "frame_delivery"), hun = Json.At(a, "card_hungry"), mem = Json.At(a, "memory"), vm = Json.At(a, "video_memory"), pc = Json.At(a, "pc"), pg = Json.At(a, "paging"), up = Json.At(a, "upload_traffic"), cw = Json.At(a, "compiled_while_timed");
            switch (cat)
            {
                case "Frames": add(fr, "fps_median", "{0:0.0}", "fps, median", null); add(fr, "fps_1pct_low", "{0:0.0}", "1% low", null); add(fr, "fps_01pct_low", "{0:0.0}", "0.1% low", null); add(fr, "frametime_p99_ms", "{0:0.0} ms", "99% of frames under", null); add(fr, "frametime_max_ms", "{0:0} ms", "longest frame", v => v > 100); add(fr, "stutters", "{0:0}", "stutters", v => v > 0); add(del, "off_beat_pct", "{0:0.0}%", "shown off the beat", v => v > 10); break;
                case "CPU": add(fr, "cpu_busy_ms_median", "{0:0.0} ms", "CPU busy a frame", null); add(fr, "frametime_median_ms", "{0:0.0} ms", "frame", null); add(fr, "gpu_wait_ms_median", "{0:0.0} ms", "card waited for the CPU", v => v > 2); add(hun, "frames_pct", "{0:0}%", "frames the card waited", v => v > 10); break;
                case "Memory and disk": add(mem, "game_committed_peak_mb", "{0:0} MB", "game's memory, peak", null); add(mem, "ram_free_min_mb", "{0:0} MB", "free RAM, lowest", v => v < 1024); add(pg, "pages_read_per_s", "{0:0}", "pages read from disk a second", v => v > 1000); add(up, "disk_read_mb_s", "{0:0.0} MB/s", "disk read", null); break;
                case "Graphics card": add(fr, "gpu_busy_ms_median", "{0:0.0} ms", "card busy a frame", null); add(pc, "gpu_3d_pct_avg", "{0:0}%", "card 3D use", null); add(vm, "peak_mb", "{0:0} MB", "video memory, peak", null); add(vm, "shared_peak_mb", "{0:0} MB", "shared memory, peak", v => v > 2048); break;
                case "Inside the frame": add(fr, "frametime_median_ms", "{0:0.0} ms", "frame", null); add(fr, "cpu_busy_ms_median", "{0:0.0} ms", "CPU busy", null); add(fr, "gpu_busy_ms_median", "{0:0.0} ms", "card busy", null); add(fr, "gpu_latency_ms_median", "{0:0.0} ms", "start to card", null); break;
                case "Problems": add(fr, "stutters", "{0:0}", "stutters", v => v > 0); add(del, "shown_late", "{0:0}", "frames shown late", v => v > 0); add(cw, "seconds", "{0:0} s", "shaders built while timed", v => v > 0); add(fr, "never_shown_pct", "{0:0.0}%", "frames never shown", v => v > 0); break;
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
                double cap = 0; foreach (var l in U.Lines(Lab.R(label + "-switches.txt"))) { var mc = Regex.Match(l, @"^[A-Z0-9]+_(FRAME_RATE|FPS_CAP|FPS_LIMIT)=(\d+)$"); if (mc.Success) cap = Community.NoCap(mc.Groups[2].Value) ? 0 : U.D(mc.Groups[2].Value); }   // (1000 and up is no cap: no tile)
                Func<string, string, string, string> Nf = (k, fmt, unit) => { var v = N(k); return double.IsNaN(v) ? "–" : v.ToString(fmt, U.Inv) + (unit ?? ""); };   // (a value an older run has not got: a dash, not NaN)
                var strip = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 12) };
                Action<string, string, string, string> tile = (val, lab, col, tip) => { var s = Stat(val, lab, 28, col, tip); s.Margin = new Thickness(0, 0, 14, 0); strip.Children.Add(s); };
                tile(Nf("fps_median", "0.0", null), "fps, median", AccC, $"Average {N("fps_average"):0.0} fps over {N("frames"):0} frames");
                tile(Nf("fps_1pct_low", "0.0", null), "1% low", TxtC, "fps of the 99th percentile frame time");
                tile(Nf("fps_01pct_low", "0.0", null), "0.1% low", TxtC, null);
                tile(Nf("frametime_p99_ms", "0.0", " ms"), "99% of frames under", TxtC, null);
                tile(Nf("frametime_max_ms", "0.0", " ms"), "longest frame", N("frametime_max_ms") > 100 ? WarnC : TxtC, null);
                tile(Nf("stutters", "0", null), "stutters", N("stutters") > 0 ? WarnC : TxtC, "Frames that took over twice the median");
                if (cap > 0 && !double.IsNaN(N("fps_median"))) tile($"{100 * N("fps_median") / cap:0}%", $"of the {cap:0} fps cap", N("fps_median") >= cap * 0.97 ? WarnC : TxtC, "At the cap: the build may be faster than this shows");
                sp.Children.Add(panel(strip));
                // 2. what limited it
                string lim = Json.S(fr, "limited_by") ?? ""; double cpu = N("cpu_busy_ms_median"), gpu = N("gpu_busy_ms_median"), ft = N("frametime_median_ms");
                string verdict = lim.StartsWith("both") ? "Limited by the CPU and the card about equally" : lim.Contains("CPU") || lim.Contains("cpu") ? "Limited by the CPU" : lim.Contains("card") || lim.Contains("GPU") || lim.Contains("gpu") ? "Limited by the graphics card" : lim != "" ? "Limited by: " + lim : "";
                if (verdict != "")
                {
                    var vr = new WrapPanel { Margin = new Thickness(2, 12, 0, 12) };
                    vr.Children.Add(new TextBlock { Text = "", FontFamily = Mdl2, FontSize = 15, Foreground = Brush(AccC), Margin = new Thickness(0, 2, 10, 0) });
                    var vt = Tx(verdict, 16, TxtC, FontWeights.SemiBold); vt.FontFamily = DisplayF; vr.Children.Add(vt);
                    if (!double.IsNaN(cpu) && !double.IsNaN(gpu) && !double.IsNaN(ft)) vr.Children.Add(new TextBlock { Text = $"CPU busy {cpu:0.0} ms, card busy {gpu:0.0} ms, of a {ft:0.0} ms frame", FontSize = 13.5, Foreground = Brush(Txt2C), Margin = new Thickness(14, 2, 0, 0), ToolTip = "Medians per frame, from PresentMon. The higher one limits the fps." });
                    sp.Children.Add(vr);
                }
            }
            // 3. frame times, and the picture beside them
            var row = new Grid { Margin = new Thickness(0, 0, 0, 12) }; row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.1, GridUnitType.Star) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var fp = parts.FirstOrDefault(x => x.Title == "Frames");
            if (fp != null)
            {
                var c = new StackPanel();
                UIElement chart = null; if (fp.Spec != null) { try { chart = ChartView.Make(fp.Spec); } catch { } }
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
            // 4. settings that took effect, and health while timed
            var two = new Grid { Margin = new Thickness(0, 0, 0, 12) }; two.ColumnDefinitions.Add(new ColumnDefinition()); two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); two.ColumnDefinitions.Add(new ColumnDefinition());
            int hitches, shaders; var took = SettingsTook(dir, label, out hitches, out shaders);
            {
                var c = new StackPanel(); c.Children.Add(head("Settings that took effect"));
                var g = new Grid(); foreach (var cw in new[] { 26.0, 150, -1, -1 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = cw < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(cw) });
                int r = 0; g.RowDefinitions.Add(new RowDefinition()); foreach (var h in new[] { Tuple.Create(2, "Asked"), Tuple.Create(3, "In the game's log") }) { var ht = Tx(h.Item2, 11.5, Txt3C); Grid.SetColumn(ht, h.Item1); g.Children.Add(ht); }
                foreach (var t in took)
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
                var nv = U.Csv(Data.CardCsvIn(dir)); var pa = U.Csv(Path.Combine(dir, "pc-activity.csv"));
                Func<List<Dictionary<string, string>>, string, List<double>> col2 = (rows, pre) => { if (rows.Count == 0) return new List<double>(); var k = rows[0].Keys.FirstOrDefault(x => x.Trim().StartsWith(pre)); return k == null ? new List<double>() : rows.Select(x => x.Get(k)).Where(x => U.TryD(x, out _)).Select(x => U.D(x)).ToList(); };
                var used = col2(nv, "memory.used"); var tot = col2(nv, "memory.total"); var util = col2(nv, "utilization.gpu");
                double card = (Json.N(Json.At(run, "pc"), "gpu_vram_gb") ?? 0) * 1024; if (tot.Count > 0) card = tot.Max(); if (used.Count == 0) used = col2(pa, "vram_used_mb");
                if (used.Count > 0) add("Video memory, peak", card > 0 ? $"{used.Max() / 1024:0.0} of {card / 1024:0.0} GB" : $"{used.Max() / 1024:0.0} GB", card > 0 && used.Max() >= card * 0.95 ? "bad" : "ok", "The card's memory in use; near full, textures spill to RAM and frames stall", null);
                var freeR = col2(pa, "ram_free_mb"); var pin = col2(pa, "pages_read_from_disk_per_s");
                if (freeR.Count > 0) { double mbps = pin.Count > 0 ? pin.Average() * 4 / 1024 : 0; add("RAM free, lowest", $"{freeR.Min() / 1024:0.0} GB" + (mbps >= 1 ? $", {mbps:0} MB/s paged in" : ""), freeR.Min() < 1024 ? (mbps >= 5 ? "bad" : "warn") : "ok", "Under 1 GB free with paging from disk: the PC is short of RAM and frames wait on the disk", null); }
                var commit = Regex.Match(Json.S(run, "memory") ?? "", @"(?:Windows|Linux) ([\d.]+) of ([\d.]+) GB committed at most \((\d+)%\)"); var sys = SystemWords.Of(label); if (commit.Success) add(sys.Name + " memory, peak", $"{commit.Groups[1].Value} of {commit.Groups[2].Value} GB ({commit.Groups[3].Value}%)", U.D(commit.Groups[3].Value) >= 90 ? "bad" : "ok", $"Committed memory against {sys.Its} limit (RAM plus {sys.PageFile})", null);
                if (util.Count > 0) { var su = util.OrderBy(x => x).ToList(); add("Graphics card busy", $"{su[su.Count / 2]:0}% median", "info", "The card's own readings, once a second while timed", null); }
                var bt = col2(pa, "game_busiest_thread_pct"); if (bt.Count > 0) add("Busiest game thread", $"{bt.Average():0}% of a core, {bt.Max():0}% at most", bt.Average() >= 90 ? "warn" : "info", "Near 100%: one thread holds the frame back, more cores will not help", null);
                add("Shader builds while timed", shaders < 0 ? "Not in the log" : shaders == 0 ? "None" : shaders + " log reports", shaders < 0 ? "info" : shaders == 0 ? "ok" : "bad", "Pipelines made during the timed seconds cause stutters; warm the build up and run it again", null);
                add("Hitches while timed", hitches < 0 ? "Not in the log" : hitches == 0 ? "None" : hitches.ToString(), hitches < 0 ? "info" : hitches == 0 ? "ok" : "warn", "Frames the build itself reported as hitches during the timed seconds", null);
                int warns = U.Lines(Path.Combine(dir, "game-warnings.txt")).Select(l => Regex.Match(l, @"^\s*(\d+)x\s")).Where(m => m.Success).Sum(m => int.Parse(m.Groups[1].Value));
                add("Warnings and errors", warns + " in the log", warns == 0 ? "ok" : "info", "Open the list (Problems)", warns > 0 ? toProblems : null);
                string game = Path.GetFileNameWithoutExtension(U.Leaf(Json.S(run, "exe") ?? "")); var bg = Regex.Matches(Json.S(run, "background") ?? "", @"- ([^:\r\n]+): ([\d.]+)% of the CPU").Cast<Match>().Where((x, i) => !IsGame(x.Groups[1].Value, U.D(x.Groups[2].Value), i == 0, game)).FirstOrDefault();
                if (bg != null) add("Other programs", $"{bg.Groups[1].Value} used {bg.Groups[2].Value}% of the CPU", U.D(bg.Groups[2].Value) >= 3 ? "warn" : "ok", "The busiest program besides the game while it ran", null);
                c.Children.Add(g); var hp = panel(c); Grid.SetColumn(hp, 2); two.Children.Add(hp);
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
