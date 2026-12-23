// --selftest: automated self-checks for the Test Lab (see MainWindow.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        // The checks of this system's own window parts; a system without any leaves it out.
        static partial void OwnLook(Action<string, Action> step, MainUi ui);
        // --selftest: everything that can be checked without a person: the window and its dialogs are
        // built, every result on this PC is read, a comparison and the agent's tools are tried. The
        // findings go to Results\Internal\selftest.txt.
        internal static int RegressionTest()
        {
            var report = new List<string>();
            int failed = 0;
            Action<string, Action> step = (name, test) =>
            {
                try { test(); report.Add("ok " + name); }
                catch (Exception ex) { failed++; report.Add($"FAIL {name}: {ex}"); }
            };
            CoreChecks.Run(step, new List<string>());
            Shell.Regression(step);
            report.Add(failed == 0 ? "ALL OK" : $"{failed} FAILED");
            File.WriteAllLines(Lab.R("regression.txt"), report);
            return failed;
        }

        public static int SelfTest()
        {
            var log = new List<string> { "Leonida Test Lab " + Report.Version + " self-check, " + DateTime.Now.ToString("s") }; int bad = 0;
            Action<string, Action> step = (name, a) => { var sw = Stopwatch.StartNew(); try { a(); log.Add($"ok    {name} ({sw.ElapsedMilliseconds} ms)"); } catch (Exception e) { bad++; log.Add($"FAIL  {name}: {e}"); } };
            var ui = new MainUi();
            step("window", () => { ui.Build(); foreach (var kv in ui.ui) if (kv.Value == null) throw new Exception("missing in the window: " + kv.Key); });
            step("dialogs", () => { foreach (var b in new[] { "AddBuild.xaml", "Benchmark.xaml" }) XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", "t").Replace("{BODY}", Res(b))); });
            step("first test's tutorial: everything it lights up is in the Benchmark window", () =>
            {
                var w = (Window)XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", "t").Replace("{BODY}", Res("Benchmark.xaml")));
                foreach (var n in TourSteps.SelectMany(t => new[] { t.From, t.To })) if (w.FindName(n) is not FrameworkElement) throw new Exception("not there: " + n);
            });
            step("What's new: a section's version is the one in its heading, not a number in its text", () =>
            {
                var notes = "# Notes\n\n## Unreleased: first\n- a\n\n## Unreleased: second\n- see migrate-2.0.13-x.sql\n\n## 2.0.12 (hotfix)\n- b\n\n## 2.0.11\n- c\n";
                string Heads(string from, string version) => string.Join("|", NotesFor(notes, from, version).Select(p => p.Split('\n')[0]));
                if (Heads("2.0.12", "2.99.0") != "") throw new Exception("after an update from 2.0.12, with no newer version's section: " + Heads("2.0.12", "2.99.0"));
                if (Heads("2.0.11", "2.99.0") != "## 2.0.12 (hotfix)") throw new Exception("after an update from 2.0.11: " + Heads("2.0.11", "2.99.0"));
                if (Heads(null, "2.99.0") != "## Unreleased: first") throw new Exception("asked for, before the release: " + Heads(null, "2.99.0"));
                if (Heads(null, "2.0.12") != "## 2.0.12 (hotfix)") throw new Exception("asked for, 2.0.12: " + Heads(null, "2.0.12"));
            });
            step("Share picture: the header says where a run was timed and with what", () =>
            {
                object R(string route, string bench, string method) => Json.Parse($"{{\"route\":\"{route}\",\"route_bench\":{bench},\"method\":\"{method}\"}}");
                void Is(object report, string want) { var got = SavedResult.TimedWith(report, "no-such-run"); if (got != want) throw new Exception($"\"{got}\", not \"{want}\""); }
                Is(R("", "null", "PresentMon"), "Intel PresentMon"); Is(R("virage", "{\"fps_median\":30}", "RouteBench"), "Intel PresentMon"); Is(null, "Intel PresentMon");
                Is(R("virage", "null", "RouteBench"), "the route benchmark"); Is(R("", "null", "Window title"), "the game's window title");
                BoardRow Row(string method) => new BoardRow { Method = method, Labels = "no-such-run|no-such-run-2" };
                void Head(string want, params BoardRow[] rows) { var got = ShareHeader(rows); if (got != "GTA VI on PC · timed " + want + " with Intel PresentMon") throw new Exception(got); }
                Head("on the deck", Row("PresentMon"), null); Head("on a camera flight", Row("RouteBench"), Row("RouteBench")); Head("on the deck and on a camera flight", Row("PresentMon"), Row("RouteBench"));
            });
            step("What's new: an update from 2.0.12 to this version shows this version's notes, the real ones when they are beside the program", () =>
            {
                var notes = "# Notes\n\n## 3.0.0\n\nNew.\n- a\n\n### Intel Arc cards\n- see migrate-2.0.13-x.sql\n\n## 2.0.12 (hotfix)\n- b\n";
                string Heads(string text, string from) => string.Join("|", NotesFor(text, from, "3.0.0").Select(p => p.Split('\n')[0]));
                if (Heads(notes, "2.0.12") != "## 3.0.0" || Heads(notes, null) != "## 3.0.0" || !NotesFor(notes, "2.0.12", "3.0.0")[0].Contains("### Intel Arc cards")) throw new Exception("3.0.0 after 2.0.12: " + Heads(notes, "2.0.12"));
                // (the notes that ship: this version has a section, the first, named by its number, then those of the versions between, and no section is left "Unreleased")
                var f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CHANGELOG.md"); if (!File.Exists(f)) return;
                var real = File.ReadAllText(f); var shown = NotesFor(real, "2.0.12", Report.Version);
                if (shown.Count == 0 || !shown[0].StartsWith("## " + Report.Version) || shown.Any(p => p.StartsWith("## 2.0.12"))) throw new Exception($"CHANGELOG.md after an update from 2.0.12 to {Report.Version}: {shown.Count} sections" + (shown.Count > 0 ? ", the first " + shown[0].Split('\n')[0] : ""));
                if (System.Text.RegularExpressions.Regex.IsMatch(real.Replace("\r", ""), @"(?m)^## Unreleased")) throw new Exception("CHANGELOG.md still has an Unreleased section");
            });
            OwnLook(step, ui);   // (the checks of what only this system's windows have: WindowsLook.cs)
            step("Events: a run that was timed shows as done, in either shape of the runner's last line, and a flight too", () =>
            {
                var lines = new[] { "[2026-12-22 11:03:00] started: a-r1", "[2026-12-22 11:06:06] done: a-r1 (done (external: timed by PresentMon from 117 s, 02:22 in all))",
                    "[2026-12-22 11:07:00] started: b-r1", "[2026-12-22 11:09:00] done: b-r1 (external: timed by PresentMon from 85 s, 01:48 in all)",
                    "[2026-12-22 11:10:00] started: c-r1", "[2026-12-22 11:12:40] done: c-r1 (done (bench route: finished: 1 zones, 1967 frames in 67.0 s, 29.4 fps average, 1% low 14.0 fps, 02:40 in all))",
                    "[2026-12-22 11:13:00] started: d-r1", "[2026-12-22 11:13:09] done: d-r1 (done (the game closed by itself after 8 s, 00:09 in all))" };
                var runs = EventRuns(lines, new List<string>()); foreach (var r in runs) Classify(r, false);
                string of(string label) { var r = runs.First(x => x.Label == label); return r.Status + "|" + r.Total + "|" + r.Reason; }
                foreach (var (label, want) in new[] { ("a-r1", "Done|02:22|"), ("b-r1", "Done|01:48|"), ("c-r1", "Done|02:40|"), ("d-r1", "Failed|00:09|The game closed by itself after 8 s") })
                    if (of(label) != want) throw new Exception($"{label}: {of(label)} (expected {want})");
            });
            step("Analysis: the frame cap the Lab itself lifted shows as asked, and a Beer log's own no-cap line is read", () =>
            {
                foreach (var (pre, line) in new[] { ("LARP", "frame rate     the title's settings held a cap of 30 frames a second: made 1000 (LARP_FRAME_RATE)"), ("BEER", "frame rate     frame pacing Off: no frame-rate cap (the title's put at 300); frame_rate applies with BEER_FRAME_PACING=cap") })
                {
                    string label = "st-took-" + pre.ToLowerInvariant(), dir = Lab.R(label + "-dir"); Directory.CreateDirectory(dir);
                    try
                    {
                        File.WriteAllLines(Lab.R(label + "-switches.txt"), new[] { "WHY=a test", "TIMED=20", "EXTERNAL=world:30" });
                        File.WriteAllLines(Lab.R(label + "-uncapped.txt"), new[] { pre + "_FRAME_RATE=1000", pre + "_VSYNC=0", pre + "_FRAME_PACING=off" });
                        File.WriteAllLines(Lab.R(label + "-pack-settings.txt"), new[] { pre + "_FRAME_RATE=60", pre + "_MOTION_BLUR=0" });   // (a pack's line never goes over the Lab's own)
                        // (a size nobody set: the row says so, and shows the size the upscaler was made for where the log has no other)
                        File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { line, "resolution     the title's output size this run: the title's own, its saved setting" }.Concat(pre == "LARP" ? new[] { "2026-12-22T17:07:55.920701Z  INFO larp_gpu::dlss: DLSS: feature made render=1920x1088 output=3840x2160 perf_quality=0 preset=\"K\" flags=0x4b ray_reconstruction=false" } : new string[0]));
                        var took = SettingsTook(dir, label, out _, out _);
                        var cap = took.First(t => t.Name == "Frame cap"); var got = cap.Asked + "|" + cap.Got + "|" + cap.State;
                        if (got != "Uncapped|Uncapped|ok") throw new Exception($"{pre}: {got} (expected Uncapped|Uncapped|ok)");
                        // (a cap as LMB 0.8.0's log tells it; a log that names no cap or no motion blur says nothing against what was asked)
                        File.WriteAllLines(Lab.R(label + "-uncapped.txt"), new[] { pre + "_FRAME_RATE=30", pre + "_MOTION_BLUR=1" });
                        var before = File.ReadAllLines(Path.Combine(dir, "game-log.txt"));
                        File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { "2026-12-21T03:19:31.114689Z  INFO larp_gpu::frame: frame interval: applied startup LARP_FRAME_RATE setting fps=30 interval=33.333ms" });
                        cap = SettingsTook(dir, label, out _, out _).First(t => t.Name == "Frame cap"); if (cap.Got + "|" + cap.State != "30 fps|ok") throw new Exception($"{pre}: a cap told as 'frame interval: applied': {cap.Got}|{cap.State}");
                        File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { "nothing of it" });
                        foreach (var t in SettingsTook(dir, label, out _, out _).Where(t => t.Name == "Frame cap" || t.Name == "Motion blur")) if (t.Got + "|" + t.State != "Not in the log|info") throw new Exception($"{pre}: {t.Name} asked, the log silent: {t.Got}|{t.State}");
                        File.WriteAllLines(Lab.R(label + "-uncapped.txt"), new[] { pre + "_FRAME_RATE=1000", pre + "_VSYNC=0", pre + "_FRAME_PACING=off" }); File.WriteAllLines(Path.Combine(dir, "game-log.txt"), before);
                        var size = took.First(t => t.Name == "Resolution"); got = (size.Asked ?? "null") + "|" + size.Got + "|" + size.State; var want = "null|" + (pre == "LARP" ? "3840\u00D72160" : "Not in the log") + "|info";
                        if (got != want) throw new Exception($"{pre}: resolution {got} (expected {want})");
                        // (a launcher's own lines stand last in the file: the test's own win, and the note behind a value is no part of it)
                        File.Delete(Lab.R(label + "-uncapped.txt")); File.Delete(Lab.R(label + "-pack-settings.txt"));
                        File.WriteAllLines(Lab.R(label + "-switches.txt"), new[] { pre + "_RESOLUTION=2560x1440", pre + "_RESOLUTION=1920x1080   (from its launcher)", pre + "_MOTION_BLUR=off   (from its launcher)" });
                        File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { "resolution     the title's output size this run: 2560x1440", "settings   ours put in: motion_blur off" });
                        took = SettingsTook(dir, label, out _, out _); got = string.Join(" ", new[] { "Resolution", "Motion blur" }.Select(n => took.First(t => t.Name == n)).Select(t => t.Asked + "|" + t.State));
                        if (got != "2560\u00D71440|ok off|ok") throw new Exception($"{pre}: a launcher's settings: {got}");
                        // (XeSS and FSR as a build's log names them; and a log that says nothing is no proof against what was asked)
                        foreach (var (ask, told, want2) in new[] {
                            ("xess", "0.0 INFO gpu::xess: XeSS 3.0.2: made render=1706x960 output=2560x1440", "2560×1440|ok XeSS, 0.67|ok Off|info"),
                            ("dlss", "0.0 INFO gpu::xess: XeSS 3.0.2: made render=1706x960 output=2560x1440", "2560×1440|ok XeSS, 0.67|bad Off|info"),
                            ("dlss", "0.0 INFO gpu::dlss: DLSS: feature made render=960x540 output=1920x1080 ray_reconstruction=true", "1920×1080|bad DLSS, 0.50 (960×540)|bad On|info"),
                            ("fsr", "nothing of it", "Not in the log|info Not in the log|info Not in the log|info") })
                        {
                            File.WriteAllLines(Lab.R(label + "-switches.txt"), new[] { pre + "_RESOLUTION=2560x1440", pre + "_UPSCALER=" + ask, pre + "_UPSCALER_SCALE=quality" }); File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { told });
                            took = SettingsTook(dir, label, out _, out _); got = string.Join(" ", new[] { "Resolution", "Upscaler", "Ray Reconstruction" }.Select(n => took.First(t => t.Name == n)).Select(t => t.Got + "|" + t.State));
                            if (got != want2) throw new Exception($"{pre}, {ask} asked: {got} (expected {want2})");
                        }
                        // (hitches and shader work in the timed seconds: counted by the times on the lines; with none, not known)
                        File.WriteAllLines(Lab.R(label + "-timed.txt"), new[] { "start_utc=2026-12-22T17:00:00.0000000Z", "seconds=30" });
                        foreach (var (at, h, sh) in new[] { ("2026-12-22T17:00:10.000000Z", 1, 0), ("2026-12-22T17:05:00.000000Z", 0, 0), ("+10.0", -1, -1) })
                        {
                            File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { at + "  INFO frame: hitch: 80 ms" }); SettingsTook(dir, label, out var h1, out var sh1);
                            if (h1 != h || sh1 != sh) throw new Exception($"{pre}, log times {at}: {h1} hitches, {sh1} shader builds (expected {h}, {sh})");
                        }
                    }
                    finally { foreach (var f in new[] { "-switches.txt", "-uncapped.txt", "-pack-settings.txt", "-timed.txt" }) File.Delete(Lab.R(label + f)); Directory.Delete(dir, true); }
                }
            });
            step("a finished test of a queue is not told as failed while the next one runs", () =>
            {
                var sum = Lab.R("summary.csv"); var had = File.Exists(sum) ? File.ReadAllBytes(sum) : null;
                try
                {
                    File.WriteAllLines(sum, new[] { "label,when,world_rows,fps,ms_per_frame,result", "selftest-a-1.0-1,2026-12-23 10:00:00,1,61.5,16.2,done", "selftest-b-1.0-1,2026-12-23 10:05:00,,,,crashed" });
                    if (!TimedInIndex("selftest-a-1.0-1")) throw new Exception("the timed run counts as failed");
                    if (TimedInIndex("selftest-b-1.0-1") || TimedInIndex("selftest-c-1.0-1")) throw new Exception("a run with no fps counts as timed");
                }
                finally { if (had != null) File.WriteAllBytes(sum, had); else File.Delete(sum); }
            });
            step("the Analysis summary: what stands out is shown beside the top findings, with the person's note", () =>
            {
                var parts = new List<Analysis.Part> { new Analysis.Part { Category = "Summary", Title = "Top findings", Text = "The largest", Table = new List<string> { "| | Finding |", "| 1 | the card |" } },
                    new Analysis.Part { Category = "Summary", Title = "Summary", Text = "", Table = new List<string> { "- Note: windows open", "- 61.5 fps, 1% low 40.2", "- The card held it back" } } };
                var got = string.Join("; ", StandsOut(parts)); if (got != "Note: windows open; The card held it back") throw new Exception(got);
                got = string.Join("; ", StandsOut(new List<Analysis.Part> { new Analysis.Part { Category = "Summary", Title = "The analysis could not be made", Text = "disk full" } })); if (got != "The analysis could not be made: disk full") throw new Exception(got);
            });
            step("other programs: the game is told from them, and the busiest one is not left out where the list has no game", () =>
            {
                if (!IsGame("vodka", 12, false, "vodka") || !IsGame("wine64-preloader", 45, true, "vodka")) throw new Exception("the game counts as another program");
                if (IsGame("chrome", 45, true, "victory") || IsGame("chrome", 12, true, "vodka") || IsGame("chrome", 45, false, "vodka")) throw new Exception("another program counts as the game");
            });
            step("the Analysis header: a warm-up that failed is not told as made, a run the boards refuse says why", () =>
            {
                Func<string, string> v = json => { var x = RunVerdict(Json.Parse(json)); return x[0] + "|" + x[3]; };
                if (!v("{\"label\":\"a-1.0-warm\",\"kind\":\"warm-up\",\"result\":\"crashed after 12 s\"}").StartsWith("Failed|")) throw new Exception("a crashed warm-up reads as made");
                if (!v("{\"label\":\"a-1.0-warm\",\"kind\":\"warm-up\",\"result\":\"done\"}").StartsWith("Warm-up|")) throw new Exception("a finished warm-up reads as failed");
                var no = v("{\"label\":\"a-1.0-1\",\"result\":\"done\",\"counted\":false,\"integrity_issue\":\"the camera did not turn\"}"); if (no != "Not counted|The camera did not turn") throw new Exception(no);
            });
            step("the queue put in another order: every test in its place, more than 99 too, and one put first later goes first", () =>
            {
                var dir = Path.Combine(Lab.Results, "selftest-queue"); Directory.CreateDirectory(dir);
                try
                {
                    var made = Enumerable.Range(1, 120).Select(i => Path.Combine(dir, $"t20261223101500123-{i:D3}.txt")).ToList(); foreach (var f in made) File.WriteAllText(f, Path.GetFileName(f));
                    Func<List<string>> now = () => Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal).ToList();
                    for (int turn = 0; turn < 2; turn++)
                    {
                        var want = now(); want.Reverse(); var said = want.Select(File.ReadAllText).ToList(); Reorder(want);
                        if (!now().Select(File.ReadAllText).SequenceEqual(said)) throw new Exception("another order than asked: " + string.Join(" ", now().Take(12).Select(Path.GetFileName)));
                    }
                    File.WriteAllText(Path.Combine(dir, "0-20261223101600123-01.txt"), "first"); if (File.ReadAllText(now()[0]) != "first") throw new Exception("a test put first waits behind the ordered ones");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("refresh", () => { ui.Refresh(); foreach (var m in new[] { "S", "X" }) log.Add($"      Series {m}: {(ui.E<ItemsControl>("Board" + m).ItemsSource as List<BoardRow>)?.Count} setups"); log.Add($"      recent: {(ui.E<ItemsControl>("Recent").ItemsSource as List<RecentRow>)?.Count}, builds: {ui.E<ComboBox>("BuildBox").Items.Count}, header: {ui.TB("HeaderInfo").Text}"); });
            step("Play page: a build that is not on this PC has no Warm up button (it stayed from the build picked before, and warmed that one)", () =>
            {
                var pw = (Button)ui.win.FindName("PlayWarm"); var vis = pw.Visibility; var tag = pw.Tag; var sig = ui.playMoreSig;
                try
                {
                    pw.Visibility = Visibility.Visible; pw.Tag = "the-build-picked-before"; ui.playMoreSig = null;
                    ui.FillPlayMore(null, "selftest-results-only-1.0");
                    if (pw.Visibility == Visibility.Visible) throw new Exception("Warm up still shows, for " + pw.Tag);
                }
                finally { pw.Visibility = vis; pw.Tag = tag; ui.playMoreSig = null; }
            });
            step("Play page: by name, by newest and pinned, a build never benchmarked is sorted with the others (it was always left last)", () =>
            {
                var d = new DateTime(2026, 12, 1);
                var cards = new List<(string Build, bool Fresh, DateTime When)> { ("vodka-0.9.0", false, d.AddDays(3)), ("lmb-0.7.0", false, d.AddDays(1)), ("beer-0.13.2", true, d.AddDays(5)), ("lmb-0.8.0", true, d.AddDays(2)) };
                void same(string what, List<string> got, string want) { if (string.Join(" ", got) != want) throw new Exception($"{what}: {string.Join(" ", got)}, not {want}"); }
                same("by fps", MainUi.CardOrder("fps", new string[0], cards), "vodka-0.9.0 lmb-0.7.0 beer-0.13.2 lmb-0.8.0");
                same("by name", MainUi.CardOrder("name", new string[0], cards), "beer-0.13.2 lmb-0.7.0 lmb-0.8.0 vodka-0.9.0");
                same("by newest", MainUi.CardOrder("new", new string[0], cards), "beer-0.13.2 vodka-0.9.0 lmb-0.8.0 lmb-0.7.0");
                same("pinned", MainUi.CardOrder("fps", new[] { "lmb-0.8.0" }, cards), "lmb-0.8.0 vodka-0.9.0 lmb-0.7.0 beer-0.13.2");
            });
            step("leaderboard columns", () =>
            {
                string at(double room, bool noise = false) => string.Join(" ", LeftOut(room, noise).OrderBy(x => x));
                foreach (var (room, noise, want) in new[] { (1056.0, false, "noise"), (1055.0, false, "noise smooth"), (994.0, false, "noise smooth"), (993.0, false, "lat noise smooth"), (1110.0, true, ""), (828.0, false, "lat low01 noise runs smooth"), (687.0, false, "bound lat low01 noise ram runs smooth vram"), (0.0, false, "bound lat low01 noise ram runs smooth stut vram") })
                    if (at(room, noise) != want) throw new Exception($"in {room}: left out \"{at(room, noise)}\", not \"{want}\"");
            });
            step("route board", () =>
            {
                var name = ui.boardSets.FirstOrDefault(set => set.StartsWith("Route / "));
                if (name == null) return;
                var previous = BoardSet;
                try
                {
                    ui.ShowBoard(name);
                    var rows = new[] { "BoardX", "BoardS" }.SelectMany(key => ui.E<ItemsControl>(key).ItemsSource as List<BoardRow> ?? new List<BoardRow>()).ToList();
                    if (rows.Count == 0 || rows.Any(row => row.Method != "RouteBench")) throw new Exception("Missing routes or mixed board");
                    ui.TableView(rows);
                    log.Add("      " + name + " (" + rows.Count + " setups)");
                }
                finally { ui.ShowBoard(previous); }
            });
            step("compare", () =>
            {
                var rows = ((ui.E<ItemsControl>("BoardX").ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).Concat((ui.E<ItemsControl>("BoardS").ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).Where(r => r.Method == "PresentMon").Take(2).ToList();
                if (rows.Count < 2) { log.Add("      (fewer than two PresentMon setups: skipped)"); return; }
                ui.cmp[0] = rows[0]; ui.cmp[1] = rows[1]; ui.ShowCompare();
                log.Add($"      {rows[0].Key} vs {rows[1].Key}: {ui.TB("CmpDelta").Text}; table rows {(ui.E<ItemsControl>("CmpTable").ItemsSource as List<CmpRow>)?.Count}; pictures {(ui.E<Image>("CmpAPic").Source != null)}/{(ui.E<Image>("CmpBPic").Source != null)}");
                var a = CompareExport.Load(CompareExport.Spec(rows[0].Key, rows[0].Mode, rows[0].Labels)); log.Add($"      A: {a.Runs.Count} runs, {a.AllFt.Count} frames, {a.Settings.Count} settings");
                bool real; log.Add("      verdict: " + ui.Verdict(rows[0], rows[1], out real)); ui.FillDiffs(); log.Add($"      what differs: {(ui.E<ItemsControl>("SetTable").ItemsSource as List<DiffRow>)?.Count} lines; {ui.TB("SetNote").Text}"); foreach (var dr in ((ui.E<ItemsControl>("SetTable").ItemsSource as List<DiffRow>) ?? new List<DiffRow>()).Where(x => x.HeadVis == Visibility.Visible)) log.Add("        " + dr.Name);
                log.Add("      as text: " + ui.CompareText().Split('\n').Length + " lines");
                string pr; var again = Setups.AgainLines(rows[0], Setups.NextRun(rows[0]), "check", out pr); log.Add("      benchmark again: " + (again != null ? again[0] + ", " + again.Count + " lines" : pr));
                ui.shareQuiet = true; ui.ShareCard(); log.Add("      share picture (A against B): " + ui.lastShare); ui.cmp[1] = null; ui.ShareCard(); log.Add("      share picture (one build): " + ui.lastShare);
            });
            step("settings window", () => { var keep = U.Read(Lab.CfgFile); ui.shareQuiet = true; ui.SettingsDialog(); if (U.Read(Lab.CfgFile) == "") throw new Exception("Settings.txt emptied"); log.Add($"      rounds {Lab.GetInt("AbRounds", 3, 2, 5)}, runs {Lab.GetInt("DefaultRuns", 1, 1, 5)}, warm-up {Lab.Get("WarmUp", "1")}, busy check {Lab.Get("BusyCheck", "1")}"); });
            step("the first-start question and the stats question: no button has the focus or answers Enter", () =>
            {
                // (Windows takes only a window that was shown as a question's owner, and the self-test never shows the main one: a small stand-in off the screen is it)
                var main = ui.win; var owner = new Window { Resources = main.Resources, Width = 80, Height = 40, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
                owner.Show(); ui.win = owner;
                try { foreach (var ask in new Action[] { ui.AskReports, ui.AskFullReports, ui.AskStats })
                {
                    ask(); var w = ui.reportsAsk;
                    try
                    {
                        w.UpdateLayout(); var buttons = new List<Button>(); Action<DependencyObject> walk = null;
                        walk = o => { if (o is Button b) buttons.Add(b); for (int i = 0, n = VisualTreeHelper.GetChildrenCount(o); i < n; i++) walk(VisualTreeHelper.GetChild(o, i)); }; walk(w);
                        if (buttons.Count < 4) throw new Exception($"{w.Title}: {buttons.Count} buttons found");
                        var bad1 = buttons.FirstOrDefault(b => b.IsDefault || b.IsFocused); if (bad1 != null) throw new Exception($"{w.Title}: \"{bad1.Content}\" answers a stray key");
                        if (buttons.Any(b => !b.Focusable || !b.IsTabStop)) throw new Exception($"{w.Title}: a button Tab does not reach");
                    }
                    finally { w.Close(); }
                } }
                finally { ui.win = main; owner.Close(); }
            });
            step("Benchmark window: every tick, choice and list, in every combination of the ticks, queues what it shows", () =>
            {
                var home = Path.Combine(Lab.Data, "selftest-builds"); Directory.CreateDirectory(home); var saved = new List<string>(); var stores = Path.Combine(Lab.Data, "Benchmark presets", "files"); var had = Directory.Exists(stores) ? Directory.GetDirectories(stores) : new string[0];
                // one build of every kind known here, and two forks no pack names: one that knows the frame settings' words and one that does not
                var kinds = Engine.All.Select(e => (Dir: "of-" + e.Name, Exe: e.Exes.First(x => Os.Name == "Windows" || !x.EndsWith(".exe") || e == Engine.Victory), Words: "")).Concat(new[] { (Dir: "fork-a-1.0", Exe: Os.Name == "Windows" ? "forka.exe" : "forka", Words: " --execute FORKA_GAME_DIR FORKA_VSYNC FORKA_FRAME_PACING unlimited "), (Dir: "fork-b-1.0", Exe: Os.Name == "Windows" ? "forkb.exe" : "forkb", Words: " --execute FORKB_GAME_DIR ") }).ToList();
                var main = ui.win; var pick = ui.ui["BuildBox"]; Window owner = null; int tried = 0;
                try
                {
                    var builds = kinds.Select(x => { var dir = Path.Combine(home, x.Dir); Directory.CreateDirectory(dir); var f = Path.Combine(dir, x.Exe); var b = new byte[(1 << 20) + 256]; using (var s = File.OpenRead(Environment.ProcessPath)) s.ReadExactly(b, 0, 64); Encoding.ASCII.GetBytes(x.Words).CopyTo(b, 4096); File.WriteAllBytes(f, b); if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(f, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); return new KnownBuild { Name = x.Dir, Dir = dir, Exe = f, Args = "", Settings = new string[0] }; }).ToList();
                    foreach (var b in builds) Community.CommunityLines(Engine.OfExe(b.Exe).Env, w => ExeWords.Has(b.Exe, w, true));   // (read now: the window reads a program behind the scenes)
                    owner = new Window { Resources = main.Resources, Width = 80, Height = 40, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false }; owner.Show();
                    main.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); ui.win = owner;   // (what the refresh above left for later is about the main window)
                    ui.ui["BuildBox"] = new ComboBox { ItemsSource = builds, SelectedIndex = 0 };
                    ui.BenchmarkDialog(false, (d, asked) =>
                    {
                        d.W.WindowStartupLocation = WindowStartupLocation.Manual; d.W.Left = -4000; d.W.Top = -4000; d.W.ShowActivated = false; d.W.Show(); d.W.UpdateLayout();
                        var all = new List<ButtonBase>(); Action<DependencyObject> walk = null; walk = o => { if (o is CheckBox || o is RadioButton) all.Add((ButtonBase)o); for (int i = 0, n = VisualTreeHelper.GetChildrenCount(o); i < n; i++) walk(VisualTreeHelper.GetChild(o, i)); }; walk(d.W);
                        var ticks = all.OfType<CheckBox>().ToList(); var choices = all.OfType<RadioButton>().Where(x => x.GroupName != "test").ToList(); var build = d.Get<ComboBox>("Build"); var route = d.Get<ComboBox>("Route"); var box = d.Get<TextBox>("Settings"); var preset = d.Get<ComboBox>("Preset");
                        if (ticks.Count < 4 || choices.Count < 7) throw new Exception($"{ticks.Count} ticks and {choices.Count} choices found in the window");
                        bool On(string n) => ((ToggleButton)d.W.FindName(n)).IsChecked == true; string last = "";
                        void Settle() => d.W.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);   // (Avalonia tells of changed text a moment later)
                        void Look()
                        {
                            Settle(); tried++; var a = asked(); string now = $"{last}: {string.Join(", ", all.Where(x => ((ToggleButton)x).IsChecked == true).Select(x => x.Content))}\n{box.Text}"; void Is(bool ok, string what) { if (!ok) throw new Exception(what + " after " + now); }
                            Is(a.Problem == null, "refused (" + a.Problem + ")"); var files = BenchmarkFiles(a); var f = files.Last(); var plan = Runner.PlanOf(f); var b = builds[build.SelectedIndex];
                            Is(files.Count == SegIndex(d.Get<Panel>("Runs")) + 1 + (On("Warm") ? 1 : 0) && Runner.IsWarmUp(files[0][0]) == On("Warm"), "another number of runs");
                            Is(f.Contains("REPO=" + b.Dir) && f.Contains("ARGS=--console " + (On("ModeS") ? "series-s" : "series-x")), "another build or console");
                            Is((plan.Wpr != "") == On("RecordWpr") && f.Contains("WPR_CSV=1") == On("ExportWprCsv"), "another recording: \"" + plan.Wpr + "\"");
                            var its = Community.CommunityLines(Engine.OfExe(b.Exe).Env, w => ExeWords.Has(b.Exe, w)); Is(f.Contains("COMMUNITY=1") == On("CommunityRun") && (!On("CommunityRun") || its.All(f.Contains)), "another Community test (" + string.Join(" ", its) + ")");
                            var flown = Path.GetFileNameWithoutExtension(U.Key(f, "ROUTE") ?? ""); Is((flown != "") == On("TestFlight") && (flown == "" || flown == (string)((ComboBoxItem)route.SelectedItem).Tag), "another route: " + flown);
                            var keys = f.Skip(1).Select(QueueCheck.Key).ToList(); Is(keys.Distinct().Count() == keys.Count, "a line twice");
                        }
                        void Press(ButtonBase x) { if (!x.IsEnabled) return; last = "pressing " + x.Content; Shell.Press(x); Look(); }
                        Look(); int turn = 0;
                        for (int k = 0; k < builds.Count; k++)
                            foreach (var fly in new[] { false, true })
                            {
                                last = "the build " + builds[k].Name; build.SelectedIndex = k; Look(); Press((ButtonBase)d.W.FindName(fly ? "TestFlight" : "TestDeck")); if (fly && !On("TestFlight")) continue;   // (no route on this PC)
                                for (int i = 1; i <= 1 << ticks.Count; i++)
                                {
                                    Press(ticks[Math.Min(System.Numerics.BitOperations.TrailingZeroCount(i), ticks.Count - 1)]);   // (one tick a step, until every combination was there)
                                    Press(choices[turn++ % choices.Count]); if (fly && route.Items.Count > 1) { last = "the next route"; route.SelectedIndex = turn % route.Items.Count; Look(); }
                                }
                            }
                        // saved as a preset and picked again, every tick on or off: the same is queued; then the other test, or another build, picked over it
                        foreach (var fly in new[] { false, true }) foreach (var on in new[] { true, false })
                        {
                            preset.SelectedIndex = 0; build.SelectedIndex = 0; Press((ButtonBase)d.W.FindName(fly ? "TestFlight" : "TestDeck")); if (fly && !On("TestFlight")) continue;
                            foreach (var t in ticks) if ((t.IsChecked == true) != on) Press(t);
                            var a = asked(); var n = "selftest-" + Guid.NewGuid().ToString("N").Substring(0, 12); saved.Add(n); BenchmarkPreset.Save(n, a.Mode, a.Settings, a.Tree);
                            preset.ItemsSource = new[] { "Current settings", n }; last = "a saved preset"; preset.SelectedIndex = 1; Look(); if (!asked().Settings.Contains("BENCHMARK_PRESET=" + n)) throw new Exception("the preset picked is not the one queued");
                            // (a copy of the program alone has no camera script, as dev-update.cmd runs it: its preset says so with an empty line)
                            Press((ButtonBase)d.W.FindName(fly ? "TestDeck" : "TestFlight")); if (asked().Settings.Any(l => l.StartsWith("INPUT_SCRIPT=") && l != "INPUT_SCRIPT=")) throw new Exception("another test picked over a preset keeps its script: " + box.Text);
                            last = "another build over a preset"; build.SelectedIndex = builds.Count - 1; Look(); preset.SelectedIndex = 0;
                        }
                        // a preset of a Community test, picked for a build with other setting names: the box says what the run is
                        preset.SelectedIndex = 0; box.Text = "OTHER_FRAME_RATE=unlimited\r\nTIMER=0\r\nCOMMUNITY=1"; Settle(); if (!On("CommunityRun")) throw new Exception("a Community test with the box unticked"); Shell.Press(d.Get<CheckBox>("CommunityRun")); last = "the Community tick out of a preset"; Look();
                    });
                    log.Add($"      {tried} states of the window, {builds.Count} kinds of build");
                }
                finally
                {
                    ui.win = main; ui.ui["BuildBox"] = pick; owner?.Close(); Directory.Delete(home, true);
                    foreach (var n in saved) File.Delete(Path.Combine(Lab.Data, "Benchmark presets", n + ".json")); if (Directory.Exists(stores)) foreach (var x in Directory.GetDirectories(stores).Except(had)) Directory.Delete(x, true);
                }
            });
            step("agent files", () => { WriteAgentFiles(); if (Json.Parse(U.Read(Path.Combine(Lab.Root, ".mcp.json"))) == null) throw new Exception(".mcp.json not readable"); log.Add("      " + U.Read(Path.Combine(Lab.Root, ".mcp.json")).Replace("\n", " ").Replace("  ", " ")); log.Add("      AGENTS.md has this PC's path: " + U.Read(Path.Combine(Lab.Root, "AGENTS.md")).Contains(Words.LabProgram)); });
            step("frame detail", () =>
            {
                var pm = new DirectoryInfo(Lab.Results).GetFiles("*-presentmon.csv").OrderByDescending(f => f.LastWriteTime).FirstOrDefault(f => f.Length > 10000); if (pm == null) { log.Add("      (no PresentMon file)"); return; }
                var l = pm.Name.Replace("-presentmon.csv", ""); var d = Path.Combine(Lab.Results, "selftest-frames"); Directory.CreateDirectory(d);
                Frames.WriteDetail(pm.FullName, Lab.R(l + "-telemetry.csv"), Data.CardCsv(l), d);
                var st = Frames.Stats(pm.FullName); log.Add($"      {l}: {st?["fps_median"]} fps, frames.md {new FileInfo(Path.Combine(d, "frames.md")).Length} bytes, chart {File.Exists(Path.Combine(d, "frametimes.png"))}");
            });
            step("this PC", () => { foreach (var kv in Os.Pc.Hardware()) log.Add($"      {kv.Key}: {kv.Value}"); });
            step("deck pictures", () => log.Add($"      recognition ready: {Data.DeckOk()} ({LabDeck.References} references)"));
            if (Os.Name == "Windows") step("tools", () => { log.Add($"      PresentMon: {Os.Helper.PresentMon()}; signed by Intel: {(Os.Helper.PresentMon() != null && Os.Signatures.By(Os.Helper.PresentMon(), "Intel"))}"); log.Add($"      capture tool: {File.Exists(Path.Combine(Lab.AppDir, @"Capture\capture-window.exe"))}; pad stand-in: {File.Exists(Path.Combine(Lab.AppDir, "xinput1_4.dll"))}; cargo: {File.Exists(Toolchain.Cargo)}"); });
            step("agent", () => log.Add("      " + Agent.SelfTest()));
            CoreChecks.Run(step, log);
            Shell.Checks(step, log);
            // the graphics cards (any maker): listed, and a reading's row has every column of the card file, with the right units
            // AMD's profiler: the CLI's arguments as AMD's manual has them, its own leaderboard, its queue key, offered only with an AMD card
            log.Add(bad == 0 ? "ALL OK" : bad + " FAILED");
            U.Write(Lab.R("selftest.txt"), string.Join("\r\n", log) + "\r\n");
            return bad;
        }

    }
}
