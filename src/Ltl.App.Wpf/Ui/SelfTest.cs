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
            var notes = new List<string>(); CoreChecks.Run(step, notes); report.AddRange(notes.Where(n => n.StartsWith("left out")));   // (what could not be checked here is said, not passed over)
            Shell.Regression(step);
            report.Add(failed == 0 ? "ALL OK" : $"{failed} FAILED");
            File.WriteAllLines(Lab.R("regression.txt"), report);
            return failed;
        }

        internal static int SelfTest(ChecksAsked asked)
        {
            var log = new List<string> { "Leonida Test Lab " + Report.Version + " self-check, " + DateTime.Now.ToString("s") }; int bad = 0, good = 0;
            Action<string, Action> step = (name, a) =>
            {
                if (name != "window" && !asked.Wants(name)) return;   // (the window is what the others look into: always built)
                var sw = Stopwatch.StartNew();
                try { a(); if (asked.Wants(name)) good++; log.Add($"ok    {name} ({sw.ElapsedMilliseconds} ms)"); } catch (Exception e) { bad++; log.Add($"FAIL  {name}: {e}"); }
                asked.Took(name, sw.ElapsedMilliseconds);
            };
            // (Windows makes a list of the open windows only for a program that has an Application, as the Lab itself does: lab_window reads that list)
            if (Application.Current == null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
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
                BoardRow Row(string method, int seconds = 44) => new BoardRow { Method = method, Spin = new SpinKind(seconds, true), Labels = "no-such-run|no-such-run-2" };
                void Head(string want, params BoardRow[] rows) { var got = ShareHeader(rows); if (got != "GTA VI on PC · timed " + want + " with Intel PresentMon") throw new Exception(got); }
                Head("on the deck", Row("PresentMon"), null); Head("on a camera flight", Row("RouteBench"), Row("PresentMon", 0)); Head("on the deck and on a camera flight", Row("PresentMon"), Row("RouteBench"));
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
                if (runs.Any(r => r.Day != "2026-12-22" || !r.Start.StartsWith("11:"))) throw new Exception("a run without its day: " + runs[0].Day + " " + runs[0].Start);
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
                        var took = SettingsRows.Load(dir, label).Rows;
                        var cap = took.First(t => t.Name == "Frame cap"); var got = cap.Asked + "|" + cap.Got + "|" + cap.State;
                        if (got != "Uncapped|Uncapped|ok") throw new Exception($"{pre}: {got} (expected Uncapped|Uncapped|ok)");
                        // (a cap as LMB 0.8.0's log tells it; a log that names no cap or no motion blur says nothing against what was asked)
                        File.WriteAllLines(Lab.R(label + "-uncapped.txt"), new[] { pre + "_FRAME_RATE=30", pre + "_MOTION_BLUR=1" });
                        var before = File.ReadAllLines(Path.Combine(dir, "game-log.txt"));
                        File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { "2026-12-21T03:19:31.114689Z  INFO larp_gpu::frame: frame interval: applied startup LARP_FRAME_RATE setting fps=30 interval=33.333ms" });
                        cap = SettingsRows.Load(dir, label).Rows.First(t => t.Name == "Frame cap"); if (cap.Got + "|" + cap.State != "30 fps|ok") throw new Exception($"{pre}: a cap told as 'frame interval: applied': {cap.Got}|{cap.State}");
                        File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { "nothing of it" });
                        foreach (var t in SettingsRows.Load(dir, label).Rows.Where(t => t.Name == "Frame cap" || t.Name == "Motion blur")) if (t.Got + "|" + t.State != "Not in the log|info") throw new Exception($"{pre}: {t.Name} asked, the log silent: {t.Got}|{t.State}");
                        File.WriteAllLines(Lab.R(label + "-uncapped.txt"), new[] { pre + "_FRAME_RATE=1000", pre + "_VSYNC=0", pre + "_FRAME_PACING=off" }); File.WriteAllLines(Path.Combine(dir, "game-log.txt"), before);
                        var size = took.First(t => t.Name == "Resolution"); got = (size.Asked ?? "null") + "|" + size.Got + "|" + size.State; var want = "null|" + (pre == "LARP" ? "3840\u00D72160" : "Not in the log") + "|info";
                        if (got != want) throw new Exception($"{pre}: resolution {got} (expected {want})");
                        // (a launcher's own lines stand last in the file: the test's own win, and the note behind a value is no part of it)
                        File.Delete(Lab.R(label + "-uncapped.txt")); File.Delete(Lab.R(label + "-pack-settings.txt"));
                        File.WriteAllLines(Lab.R(label + "-switches.txt"), new[] { pre + "_RESOLUTION=2560x1440", pre + "_RESOLUTION=1920x1080   (from its launcher)", pre + "_MOTION_BLUR=off   (from its launcher)" });
                        File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { "resolution     the title's output size this run: 2560x1440", "settings   ours put in: motion_blur off" });
                        took = SettingsRows.Load(dir, label).Rows; got = string.Join(" ", new[] { "Resolution", "Motion blur" }.Select(n => took.First(t => t.Name == n)).Select(t => t.Asked + "|" + t.State));
                        if (got != "2560\u00D71440|ok off|ok") throw new Exception($"{pre}: a launcher's settings: {got}");
                        // (XeSS and FSR as a build's log names them; and a log that says nothing is no proof against what was asked)
                        foreach (var (ask, told, want2) in new[] {
                            ("xess", "0.0 INFO gpu::xess: XeSS 3.0.2: made render=1706x960 output=2560x1440", "2560×1440|ok XeSS, 0.67|ok Off|info"),
                            ("dlss", "0.0 INFO gpu::xess: XeSS 3.0.2: made render=1706x960 output=2560x1440", "2560×1440|ok XeSS, 0.67|bad Off|info"),
                            ("dlss", "0.0 INFO gpu::dlss: DLSS: feature made render=960x540 output=1920x1080 ray_reconstruction=true", "1920×1080|bad DLSS, 0.50 (960×540)|bad On|info"),
                            ("fsr", "nothing of it", "Not in the log|info Not in the log|info Not in the log|info") })
                        {
                            File.WriteAllLines(Lab.R(label + "-switches.txt"), new[] { pre + "_RESOLUTION=2560x1440", pre + "_UPSCALER=" + ask, pre + "_UPSCALER_SCALE=quality" }); File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { told });
                            took = SettingsRows.Load(dir, label).Rows; got = string.Join(" ", new[] { "Resolution", "Upscaler", "Ray Reconstruction" }.Select(n => took.First(t => t.Name == n)).Select(t => t.Got + "|" + t.State));
                            if (got != want2) throw new Exception($"{pre}, {ask} asked: {got} (expected {want2})");
                        }
                        // (hitches and shader work in the timed seconds: counted by the times on the lines; with none, not known)
                        File.WriteAllLines(Lab.R(label + "-timed.txt"), new[] { "start_utc=2026-12-22T17:00:00.0000000Z", "seconds=30" });
                        foreach (var (at, h, sh) in new[] { ("2026-12-22T17:00:10.000000Z", 1, 0), ("2026-12-22T17:05:00.000000Z", 0, 0), ("+10.0", -1, -1) })
                        {
                            File.WriteAllLines(Path.Combine(dir, "game-log.txt"), new[] { at + "  INFO frame: hitch: 80 ms" }); var pg = SettingsRows.Load(dir, label); int h1 = pg.Hitches, sh1 = pg.Shaders;
                            if (h1 != h || sh1 != sh) throw new Exception($"{pre}, log times {at}: {h1} hitches, {sh1} shader builds (expected {h}, {sh})");
                        }
                    }
                    finally { foreach (var f in new[] { "-switches.txt", "-uncapped.txt", "-pack-settings.txt", "-timed.txt" }) File.Delete(Lab.R(label + f)); Directory.Delete(dir, true); }
                }
            });
            step("the Analysis summary: an old run's log is read on a worker, and its rows come after", () =>
            {
                string label = "st-page", dir = Lab.R(label + "-dir"); Directory.CreateDirectory(dir);
                bool shows(DependencyObject at, string text) => at is TextBlock t && t.Text == text || Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(at)).Any(i => shows(VisualTreeHelper.GetChild(at, i), text));
                try
                {
                    File.WriteAllLines(Lab.R(label + "-switches.txt"), SettingsRowsChecks.BeerAsked); File.WriteAllLines(Path.Combine(dir, "game-log.txt"), SettingsRowsChecks.Beer);
                    var run = new Dictionary<string, object> { ["label"] = label }; var page = ui.RunDashboard(run, dir, new List<Analysis.Part>(), () => { });
                    if (!shows(page, "Reading the game's log…") || shows(page, "DLSS, 0.67 (1712×960)")) throw new Exception("the log was read before the page was shown");
                    var till = DateTime.UtcNow.AddSeconds(20);
                    while (!shows(page, "DLSS, 0.67 (1712×960)")) { if (DateTime.UtcNow > till) throw new Exception("the rows never came"); System.Threading.Thread.Sleep(20); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ContextIdle); }
                    if (shows(page, "Reading the game's log…") || !shows(page, "Health while timed")) throw new Exception("the page is not whole after the log was read");
                    if (!shows(ui.RunDashboard(run, dir, new List<Analysis.Part>(), () => { }), "DLSS, 0.67 (1712×960)")) throw new Exception("shown again, it was read again");
                }
                finally { File.Delete(Lab.R(label + "-switches.txt")); Directory.Delete(dir, true); }
            });
            step("an analysis part with several tables keeps each under its own heading", () =>
            {
                var b = TableBlocks(new[] { "**At 1.0 s**", "", "| ms | Frame |", "|---|---|", "| 0 | **90** |", "", "**At 2.0 s**", "", "| ms | Frame |", "|---|---|", "| 0 | **80** |" });
                if (b.Count != 2 || b[0].above.Single() != "**At 1.0 s**" || b[1].above.Single() != "**At 2.0 s**" || b[1].lines.Count != 3) throw new Exception(b.Count + " tables");
                b = TableBlocks(new[] { "| a | b |", "|---|---|", "| 1 | 2 |", "a word" }); if (b.Count != 1 || b[0].above.Count != 0 || b[0].lines.Count != 3) throw new Exception("one table: " + b.Count);
            });
            step("the files for AI programs: a person's own servers in them stay", () =>
            {
                var ours = AgentJson(); if (WithOwnServer(ours, ours) != null || WithOwnServer("", ours) != ours) throw new Exception("written again, or not at all");
                var both = WithOwnServer("{\"mcpServers\":{\"mine\":{\"command\":\"x\"},\"leonida-test-lab\":{\"command\":\"old\"}}}", ours); var s = Json.At(Json.Parse(both), "mcpServers");
                if (Json.S(Json.At(s, "mine"), "command") != "x" || Json.S(Json.At(s, "leonida-test-lab"), "command") != Words.LabProgram || WithOwnServer(both, ours) != null) throw new Exception(both);
                if (WithOwnServer("{ // my own\n}", ours) != null) throw new Exception("a file that can't be read was replaced");
            });
            step("the overlay's key is one a keyboard has a code for; more runs are asked for until the verdict can be clear", () =>
            {
                if (OverlayKey.Parse("ö", out _, out _) || !OverlayKey.Parse("Ctrl+Shift+O", out _, out _)) throw new Exception("keys");
                if (!OverlayKey.Parse(StopKey, out var with, out var stop) || with != 0 || stop != 0x1B) throw new Exception($"the key that stops a test, {StopKey}, is not taken: {stop}");
                RunsNeeded(3, 0.5, 0.5, 1, 1, out var more); if (more != RunQuality.Enough - 1) throw new Exception("of 1: " + more); RunsNeeded(1.07, 0.5, 0.5, 3, 3, out more); if (more < 1) throw new Exception("of 3: " + more);
            });
            step("reported bug: the overlay stays where it is when a cause of stutters joins the key under its graph", () =>
            {
                double High(int causes) { var k = Overlay.Key(Overlay.KindNames.Take(causes)); k.Measure(new Size(Overlay.PanelW, double.PositiveInfinity)); return k.DesiredSize.Height; }
                var high = Enumerable.Range(0, Overlay.KindNames.Length + 1).Select(High).ToArray();
                if (high.Any(h => Math.Abs(h - high[0]) > 0.01)) throw new Exception("its height with 0, 1, 2... causes: " + string.Join(", ", high.Select(h => h.ToString("0.0", U.Inv))));
            });
            step("a finished test of a queue is not told as failed while the next one runs", () =>
            {
                using var lab = new MadeUpLab(ui); var sum = Lab.R("summary.csv");   // (never the person's own list)
                {
                    File.WriteAllLines(sum, new[] { "label,when,world_rows,fps,ms_per_frame,result", "selftest-a-1.0-1,2026-12-23 10:00:00,1,61.5,16.2,done", "selftest-b-1.0-1,2026-12-23 10:05:00,,,,crashed" });
                    if (!TimedInIndex("selftest-a-1.0-1")) throw new Exception("the timed run counts as failed");
                    if (TimedInIndex("selftest-b-1.0-1") || TimedInIndex("selftest-c-1.0-1")) throw new Exception("a run with no fps counts as timed");
                }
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
                var no = v("{\"label\":\"a-1.0-1\",\"result\":\"done\",\"counted\":false,\"integrity_issue\":\"the camera did not turn\"}"); if (no != "Not counted|The camera did not turn (E63)") throw new Exception(no);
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
            step("refresh", () => { ui.Settle(); foreach (var m in new[] { "S", "X" }) log.Add($"      Series {m}: {ui.boards[m].Count} setups"); log.Add($"      recent: {ui.recentTests.Count}, builds: {ui.E<ComboBox>("BuildBox").Items.Count}, header: {ui.TB("HeaderInfo").Text}"); });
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
                string at(double room, bool videos) => string.Join(" ", LeftOut(room, videos).OrderBy(x => x));
                foreach (var (room, videos, want) in new[] { (666.0, true, ""), (665.0, true, "runs"), (612.0, true, "runs"), (611.0, true, "runs stut"), (636.0, false, "video"), (0.0, false, "runs stut video") })
                    if (at(room, videos) != want) throw new Exception($"in {room}: left out \"{at(room, videos)}\", not \"{want}\"");
            });
            WindowChecks(step, ui);   // (WindowChecks.cs)
            BuildPageChecks(step, ui);   // (BuildPageChecks.cs)
            FirstTestChecks(step, ui);   // (FirstTestChecks.cs)
            step("route board", () =>
            {
                var name = ui.boardSets.FirstOrDefault(set => IsFlightBoard(set) && ui.HasRuns(set));
                if (name == null) return;
                var previous = BoardSet;
                try
                {
                    ui.ShowBoard(name);
                    var rows = ui.AllRows().ToList();
                    if (rows.Count == 0 || rows.Any(row => !row.Spin.Flight)) throw new Exception("Missing routes or mixed board");
                    ui.TableView(rows);
                    log.Add("      " + name + " (" + rows.Count + " setups)");
                }
                finally { ui.ShowBoard(previous); }
            });
            step("leaderboard: a build timed for 20 s and then for 44 s is shown by its 44 s runs, the others listed with it and not in its average", () =>
            {
                using var lab = new MadeUpLab(ui); var sum = Lab.R("summary.csv"); var id = "selftest-spin-" + Guid.NewGuid().ToString("N").Substring(0, 6); var made = new List<string>(); var previous = BoardSet;
                string run(string build, string name, int seconds, double fps) { var f = Lab.R(name + "-switches.txt"); made.Add(f); File.WriteAllLines(f, new[] { "REPO=" + Path.Combine(Lab.Builds, build), "ARGS=--console series-x", "TIMED=" + seconds }); return name + ",2026-12-23 10:00:00,1," + fps.ToString(U.Inv) + ",16.2,done"; }
                try
                {
                    // (one setup tested again after the update, and another build with 20 s runs only: it stays on the board)
                    File.WriteAllLines(sum, new[] { "label,when,world_rows,fps,ms_per_frame,result", run(id + "-a", id + "-a-r1", 20, 80), run(id + "-a", id + "-a-r2", 20, 82), run(id + "-b", id + "-b-r1", 20, 70), run(id + "-a", id + "-a-r3", 44, 60), run(id + "-a", id + "-a-r4", 44, 62) });
                    if (previous != "") Lab.Set("BoardTools", ""); ui.resultsStamp = -1; ui.Settle();
                    var rows = ui.boards["X"].Where(r => r.Build.StartsWith(id)).OrderBy(r => r.Build, StringComparer.Ordinal).ToList();
                    var got = string.Join("; ", rows.Select(r => $"{r.Build.Substring(id.Length + 1)} {r.Fps} fps of {r.Labels.Split('|').Length} runs of {r.Spin.Seconds} s")); if (got != "a 61.0 fps of 2 runs of 44 s; b 70.0 fps of 1 runs of 20 s") throw new Exception(got);
                    var other = string.Join(" ", ui.otherLength["X"].Where(r => r.Build == id + "-a").Select(r => r.Spin.Seconds + ":" + r.Labels)); if (other != $"20:{id}-a-r1|{id}-a-r2") throw new Exception("of another length: " + other);
                }
                finally { foreach (var f in made) File.Delete(f); if (previous != "") Lab.Set("BoardTools", previous); ui.resultsStamp = -1; ui.Settle(); }
            });
            step("leaderboard: opened where the deck spins are, not on an empty set of tools", () =>
            {
                using var lab = new MadeUpLab(ui); var id = "selftest-board-" + Guid.NewGuid().ToString("N").Substring(0, 6);
                var plain = RunTools.Plain; var card = RunTools.SetName(new[] { plain, "Card times" }); string gone = RunTools.SetName(new[] { plain, "RGP" });
                foreach (var (n, set) in new[] { ("a", plain), ("b", card) }) { lab.Run(id + n + "-r1", id + n, 40); var f = Path.Combine(Lab.Export, Report.BuildName(id + n + "-r1"), Report.RunName(id + n + "-r1"), "run.json"); File.WriteAllText(f, File.ReadAllText(f).Replace("\"tool_set\":\"\"", $"\"tool_set\":\"{set}\"")); }
                void Is(string set, string build, string what) { ui.Settle(); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); ui.Settle(); if (BoardSet != set || ui.boards["X"].Count(r => r.Build == id + build) != 1) throw new Exception($"{what}: on \"{BoardSet}\", with {ui.boards["X"].Count}"); }
                Is(plain, "a", "the first time"); Lab.Set("BoardTools", gone); Is(plain, "a", "the one last looked at has no run");
                ui.ShowBoard(card); Is(card, "b", "picked"); ui.ShowKind(true); ui.Settle(); ui.ShowKind(false); Is(card, "b", "back from the benchmark");
            });
            step("compare", () =>
            {
                var rows = ui.AllRows().Where(r => r.Method == "PresentMon").Take(2).ToList();
                if (rows.Count < 2) { log.Add("      (fewer than two PresentMon setups: skipped)"); return; }
                ui.cmp[0] = rows[0]; ui.cmp[1] = rows[1];
                bool real; var verdict = ui.Verdict(rows[0], rows[1], out real); log.Add($"      {rows[0].Key} vs {rows[1].Key}: {verdict}; table rows {ui.CompareRows(rows[0], rows[1], real).Count}");
                var a = CompareExport.Load(CompareExport.Spec(rows[0].Key, rows[0].Mode, rows[0].Labels)); log.Add($"      A: {a.Runs.Count} runs, {a.AllFt.Count} frames, {a.Settings.Count} settings");
                var diffs = Setups.BuildDiffs(rows[0], rows[1], out var said); log.Add($"      what differs: {diffs.Count} lines; {said}"); foreach (var d in diffs.Where(x => x.Head)) log.Add("        " + d.Name);
                log.Add("      as text: " + CompareExport.ChatText(rows[0], rows[1]).Split('\n').Length + " lines");
                string pr; var again = Setups.AgainLines(rows[0], Setups.NextRun(rows[0]), "check", out pr); log.Add("      benchmark again: " + (again != null ? again[0] + ", " + again.Count + " lines" : pr));
                ui.shareQuiet = true; ui.ShareCard(); ui.Settle(); log.Add("      share picture (A against B): " + ui.lastShare); ui.cmp[1] = null; ui.ShareCard(); ui.Settle(); log.Add("      share picture (one build): " + ui.lastShare);
            });
            step("settings window", () => { var keep = U.Read(Lab.CfgFile); ui.shareQuiet = true; ui.SettingsDialog(); if (U.Read(Lab.CfgFile) == "") throw new Exception("Settings.txt emptied"); log.Add($"      rounds {Lab.GetInt("AbRounds", 3, 2, 5)}, runs {Lab.GetInt("DefaultRuns", 1, 1, 5)}, warm-up {Lab.Get("WarmUp", "1")}, busy check {Lab.Get("BusyCheck", "1")}"); });
            step("settings window: its pages", () => CheckSettingsPages(ui));
            step("settings window: the Benchmark page starts small, is full, or is advanced", () =>
            {
                var keep = File.ReadAllBytes(Lab.CfgFile);
                try
                {
                    ui.SettingsDialog(d =>
                    {
                        void Pick(string name, string want) { Shell.Press((RadioButton)d.FindName(name)); d.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); var got = Lab.Get("Advanced", "0") + Lab.Get("NewStart", "0"); if (got != want) throw new Exception($"{name}: {got}, not {want}"); }
                        Pick("ShowAll", "00"); Pick("StartSmall", "01"); Pick("AdvMode", "11"); Pick("ShowAll", "00");
                    });
                }
                finally { File.WriteAllBytes(Lab.CfgFile, keep); ui.SafeRefresh(); }
            });
            step("settings window: a choice is saved as it is made, and nothing else is put back at closing", () =>
            {
                var keep = File.ReadAllBytes(Lab.CfgFile);
                try
                {
                    Lab.SetMany(new Dictionary<string, string> { ["DoneSound"] = "0", ["AbRounds"] = "3", ["TimedSeconds"] = "44" });
                    ui.SettingsDialog(d =>
                    {
                        Lab.Set("AbRounds", "5"); Shell.Press((CheckBox)d.FindName("Sound")); d.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
                        if (Lab.Get("DoneSound", "") != "1") throw new Exception("a tick waits for the window to close");
                    });
                    if (Lab.Get("AbRounds", "") != "5") throw new Exception("what an agent set meanwhile was put back to " + Lab.Get("AbRounds", ""));
                }
                finally { File.WriteAllBytes(Lab.CfgFile, keep); }
            });
            step("the first-start question and the stats question: no button has the focus or answers Enter", () =>
            {
                // (Windows takes only a window that was shown as a question's owner, and the self-test never shows the main one: a small stand-in off the screen is it)
                var main = ui.win; var owner = new Window { Resources = main.Resources, Width = 80, Height = 40, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
                owner.Show(); ui.win = owner;
                try { foreach (var ask in new Action[] { ui.AskReports, ui.AskFullReports, ui.AskStats, ui.AskShare })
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
                        var ticks = all.OfType<CheckBox>().ToList(); var choices = all.OfType<RadioButton>().ToList(); var build = d.Get<ComboBox>("Build"); var box = d.Get<TextBox>("Settings"); var preset = d.Get<ComboBox>("Preset");
                        if (ticks.Count < 4 || choices.Count < 7) throw new Exception($"{ticks.Count} ticks and {choices.Count} choices found in the window");
                        bool On(string n) => ((ToggleButton)d.W.FindName(n)).IsChecked == true; string last = "";
                        void Settle() => d.W.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);   // (Avalonia tells of changed text a moment later)
                        string Route() => Path.GetFileNameWithoutExtension(U.Key(box.Text.Split('\n'), "ROUTE") ?? "").Trim();
                        void Type(string test) { last = "typing the test " + test; box.Text = string.Join("\r\n", box.Text.Split('\n').Select(l => l.Trim()).Where(l => l != "" && QueueCheck.Key(l) != "ROUTE").Concat(test == "" ? new string[0] : new[] { "ROUTE=" + test })); Look(); }   // (our own tries: the window has no button for them)
                        void Look()
                        {
                            Settle(); tried++; var a = asked(); string now = $"{last}: {string.Join(", ", all.Where(x => ((ToggleButton)x).IsChecked == true).Select(x => x.Content))}\n{box.Text}"; void Is(bool ok, string what) { if (!ok) throw new Exception(what + " after " + now); }
                            Is(a.Problem == null, "refused (" + a.Problem + ")"); var files = BenchmarkFiles(a); var filmed = files.Where(x => x.Contains("VIDEO=1")).ToList(); Is(filmed.Count == (On("FilmIt") ? 1 : 0) && (filmed.Count == 0 || filmed[0] == files.Last() && !filmed[0].Contains("COMMUNITY=1")), "another filmed run"); files.RemoveAll(filmed.Contains); var f = files.Last(); var plan = Runner.PlanOf(f); var b = builds[build.SelectedIndex];
                            Is(files.Count == SegIndex(d.Get<Panel>("Runs")) + 1 + (On("Warm") ? 1 : 0) && Runner.IsWarmUp(files[0][0]) == On("Warm"), "another number of runs");
                            var own = U.Key(BenchmarkPreset.Parse(box.Text), "TIMED"); foreach (var x in files) Is(U.Key(x, "TIMED") == (own ?? SpinLength.For(x[0]).ToString(U.Inv)), x[0] + " timed for another length: " + U.Key(x, "TIMED"));
                            Is(f.Contains("REPO=" + b.Dir) && f.Contains("ARGS=--console " + (On("ModeS") ? "series-s" : "series-x")), "another build or console");
                            Is((plan.Wpr != "") == On("RecordWpr") && f.Contains("WPR_CSV=1") == On("ExportWprCsv"), "another recording: \"" + plan.Wpr + "\"");
                            var its = Community.CommunityLines(Engine.OfExe(b.Exe).Env, w => ExeWords.Has(b.Exe, w)); Is(f.Contains("COMMUNITY=1") == On("CommunityRun") && (!On("CommunityRun") || its.All(f.Contains)), "another Community test (" + string.Join(" ", its) + ")");
                            var flown = Path.GetFileNameWithoutExtension(U.Key(f, "ROUTE") ?? ""); Is(flown == Route(), "another route: " + flown);
                            var keys = f.Skip(1).Select(QueueCheck.Key).ToList(); Is(keys.Distinct().Count() == keys.Count, "a line twice");
                        }
                        void Press(ButtonBase x) { if (!x.IsEnabled) return; last = "pressing " + x.Content; Shell.Press(x); Look(); }
                        Look(); int turn = 0; if ((Route() == LockedTest.Benchmark) != RouteBench.Routes().Contains(LockedTest.Benchmark)) throw new Exception("the window does not open on the benchmark");
                        var tests = new[] { "", LockedTest.Flight, LockedTest.Benchmark }.Where(t => t == "" || RouteBench.Routes().Contains(t)).ToList();
                        for (int k = 0; k < builds.Count; k++)
                            foreach (var test in tests)
                            {
                                last = "the build " + builds[k].Name; build.SelectedIndex = k; Look(); Type(test);
                                for (int i = 1; i <= 1 << ticks.Count; i++)
                                {
                                    Press(ticks[Math.Min(System.Numerics.BitOperations.TrailingZeroCount(i), ticks.Count - 1)]);   // (one tick a step, until every combination was there)
                                    Press(choices[turn++ % choices.Count]);
                                }
                            }
                        // saved as a preset and picked again, every tick on or off: the same is queued; then the other test, or another build, picked over it
                        foreach (var test in tests) foreach (var on in new[] { true, false })
                        {
                            preset.SelectedIndex = 0; build.SelectedIndex = 0; Type(test);
                            foreach (var t in ticks) if ((t.IsChecked == true) != on) Press(t);
                            var a = asked(); var n = "selftest-" + Guid.NewGuid().ToString("N").Substring(0, 12); saved.Add(n); BenchmarkPreset.Save(n, a.Mode, a.Settings, a.Tree);
                            preset.ItemsSource = new[] { "Current settings", n }; last = "a saved preset"; preset.SelectedIndex = 1; Look(); if (!asked().Settings.Contains("BENCHMARK_PRESET=" + n)) throw new Exception("the preset picked is not the one queued");
                            // (a copy of the program alone has no camera script, as dev-update.cmd runs it: its preset says so with an empty line)
                            Type(test == "" ? tests[^1] : ""); if (asked().Settings.Any(l => l.StartsWith("INPUT_SCRIPT=") && l != "INPUT_SCRIPT=")) throw new Exception("another test picked over a preset keeps its script: " + box.Text);
                            last = "another build over a preset"; build.SelectedIndex = builds.Count - 1; Look(); preset.SelectedIndex = 0;
                        }
                        // a preset of a Community test, picked for a build with other setting names: the box says what the run is
                        preset.SelectedIndex = 0; box.Text = "OTHER_FRAME_RATE=unlimited\r\nTIMER=0\r\nCOMMUNITY=1"; Settle(); if (!On("CommunityRun")) throw new Exception("a Community test with the box unticked"); Shell.Press(d.Get<CheckBox>("CommunityRun")); last = "the Community tick out of a preset"; Look();
                    });
                    // The Lab's own tick: on where the board takes the test, never over what the person chose
                    var cfg = Lab.CfgFile; var own = Path.Combine(home, "Settings.txt");
                    try
                    {
                        Lab.CfgFile = own;
                        void Open(string settings, Action<Func<bool>, Action<string>, ComboBox, ComboBox, TextBox> look)
                        {
                            File.WriteAllText(own, settings);
                            ui.BenchmarkDialog(false, (d, asked) =>
                            {
                                d.W.WindowStartupLocation = WindowStartupLocation.Manual; d.W.Left = -4000; d.W.Top = -4000; d.W.ShowActivated = false; d.W.Show(); d.W.UpdateLayout(); void Settle() => d.W.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
                                look(() => { Settle(); bool on = BenchmarkFiles(asked()).Last().Contains("COMMUNITY=1"); if (on != (d.Get<CheckBox>("CommunityRun").IsChecked == true)) throw new Exception("the box says something else than the run"); return on; },
                                    n => { Shell.Press((ButtonBase)d.W.FindName(n)); Settle(); }, d.Get<ComboBox>("Build"), d.Get<ComboBox>("Preset"), d.Get<TextBox>("Settings"));
                            });
                        }
                        void Must(bool ok, string what) { if (!ok) throw new Exception("the Community tick: " + what); }
                        int versioned = builds.FindIndex(b => b.Name == "fork-a-1.0"), bare = builds.FindIndex(b => U.Pretty(b.Name)[1] == "");
                        Open("", (on, press, build, preset, box) =>
                        {
                            build.SelectedIndex = versioned; Must(on(), "off for a new person"); press("ModeS"); Must(!on(), "on for Series S"); press("ModeX"); Must(on(), "not back on for Series X");
                            build.SelectedIndex = bare; Must(!on(), "on for a build without a version"); build.SelectedIndex = versioned; Must(on(), "not back on for a build with one");
                            press("CommunityRun"); Must(!on(), "on after it was taken off"); press("ModeS"); press("ModeX"); build.SelectedIndex = bare; build.SelectedIndex = versioned; Must(!on(), "put back over the person's choice");
                        });
                        Open("", (on, press, build, preset, box) => { build.SelectedIndex = versioned; Must(on(), "off"); box.Text = string.Join("\r\n", box.Text.Split('\n').Select(x => x.Trim()).Where(x => x != "COMMUNITY=1")); Must(!on(), "on without its line"); press("ModeS"); press("ModeX"); Must(!on(), "its line put back after the person took it out"); });
                        foreach (var no in new[] { "CommunityTest=0\r\n", "ShareResults=0\r\n" }) Open(no, (on, press, build, preset, box) => { build.SelectedIndex = versioned; Must(!on(), "on with " + no.Trim()); });
                        Open("ShareResults=0\r\nCommunityTest=1\r\n", (on, press, build, preset, box) => { build.SelectedIndex = versioned; Must(on(), "off for a person who ticked it"); });
                    }
                    finally { Lab.CfgFile = cfg; }
                    log.Add($"      {tried} states of the window, {builds.Count} kinds of build");
                }
                finally
                {
                    ui.win = main; ui.ui["BuildBox"] = pick; owner?.Close(); Directory.Delete(home, true);
                    foreach (var n in saved) File.Delete(Path.Combine(Lab.Data, "Benchmark presets", n + ".json")); if (Directory.Exists(stores)) foreach (var x in Directory.GetDirectories(stores).Except(had)) Directory.Delete(x, true);
                }
            });
            step("Settings of all builds: a pick is written in each build's own way, shown, filled into a new benchmark, and taken back", () =>
            {
                var home = Path.Combine(Lab.Data, "selftest-builds"); var pick = ui.ui["BuildBox"]; var main = ui.win; Window owner = null; var names = new[] { "selftest-same-a-1.0", "selftest-same-b-1.0" }; string kept = Lab.Get(SameKey, ""), off = Lab.Get(SameKey + "Off", "0");
                try
                {
                    var builds = new[] { "--execute SAMEA_GAME_DIR SAMEA_RESOLUTION SAMEA_UPSCALER SAMEA_FRAME_RATE SAMEA_HDR dlss-rr unlimited", "--execute SAMEB_GAME_DIR SAMEB_RESOLUTION SAMEB_FRAME_RATE" }.Select((words, i) =>
                    {
                        var dir = Path.Combine(home, names[i]); Directory.CreateDirectory(dir); var f = Path.Combine(dir, (i == 0 ? "samea" : "sameb") + (Os.Name == "Windows" ? ".exe" : "")); var b = new byte[(1 << 20) + 256]; using (var s = File.OpenRead(Environment.ProcessPath)) s.ReadExactly(b, 0, 64); Encoding.ASCII.GetBytes(words).CopyTo(b, 4096); File.WriteAllBytes(f, b);
                        return new KnownBuild { Name = names[i], Dir = dir, Exe = f, Args = "", Settings = i == 0 ? new[] { "SAMEA_UPSCALER=dlss-rr" } : new string[0] };
                    }).ToList();
                    owner = new Window { Resources = main.Resources, Width = 80, Height = 40, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false }; owner.Show();
                    main.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); ui.win = owner; ui.ui["BuildBox"] = new ComboBox { ItemsSource = builds, SelectedIndex = 0 };
                    string Sets(int i) => string.Join(" ", PlayOverrides(names[i]).Where(kv => kv.Value != "" && !kv.Key.StartsWith("INI:")).Select(kv => kv.Key + "=" + kv.Value).OrderBy(x => x, StringComparer.Ordinal));   // (INI: the Play page's own motion blur off)
                    ui.AllSettingsDialog((d, busy) =>
                    {
                        d.W.WindowStartupLocation = WindowStartupLocation.Manual; d.W.Left = -4000; d.W.Top = -4000; d.W.ShowActivated = false; d.W.Show(); d.W.UpdateLayout();
                        void Wait() { for (int t = 0; t < 400 && busy(); t++) { System.Threading.Thread.Sleep(25); d.W.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); } if (busy()) throw new Exception("it never ends"); }
                        string All() => string.Join("|", d.Get<Grid>("Table").Children.OfType<TextBlock>().Select(t => t.Text));
                        void Pick(string id, string value) { var box = d.Get<Grid>("Table").Children.OfType<ComboBox>().ElementAt(Array.FindIndex(SameSettings.All, s => s.Id == id)); box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(o => (string)o.Tag == value); }
                        Wait(); if (!All().Contains("Game decides|DLSS|—|On|Game decides|")) throw new Exception("first shown: " + All());
                        Shell.Press(d.Get<Button>("Ok")); if (busy() || !d.Get<TextBlock>("Err").Text.StartsWith("Pick a setting")) throw new Exception("nothing picked, and it did something");
                        d.Get<CheckBox>("Tests").IsChecked = true; Pick("resolution", "1920x1080"); Pick("hdr", "off"); Pick("rr", "off"); Pick("cap", "60"); Shell.Press(d.Get<Button>("Ok")); Wait();
                        if (Sets(0) != "SAMEA_FRAME_RATE=60 SAMEA_HDR=0 SAMEA_RESOLUTION=1920x1080 SAMEA_UPSCALER=dlss" || Sets(1) != "SAMEB_FRAME_RATE=60 SAMEB_RESOLUTION=1920x1080") throw new Exception("written: " + Sets(0) + " and " + Sets(1));
                        if (!All().Contains("1920 × 1080|DLSS|—|Off|Off|—|60|") || !d.Get<TextBlock>("Err").Text.Contains("HDR")) throw new Exception("then shown: " + All() + " / " + d.Get<TextBlock>("Err").Text);
                        var test = string.Join(" ", SameForTests(builds[0])); if (test != "SAMEA_RESOLUTION=1920x1080 SAMEA_UPSCALER=dlss SAMEA_HDR=0") throw new Exception("a new benchmark: " + test);
                        ui.BenchmarkDialog(false, (b, asked) => { var box = b.Get<TextBox>("Settings"); if (!box.Text.Contains("SAMEA_RESOLUTION=1920x1080")) throw new Exception("not in the Benchmark window: " + box.Text); b.Get<ComboBox>("Build").SelectedIndex = 1; if (box.Text.Contains("SAMEA_") || !box.Text.Contains("SAMEB_RESOLUTION=1920x1080")) throw new Exception("another build picked there: " + box.Text); });
                        ((ComboBox)ui.ui["BuildBox"]).SelectedIndex = 0; foreach (var s in SameSettings.All) Pick(s.Id, OwnPick); Shell.Press(d.Get<Button>("Ok")); Wait();
                        if (Sets(0) != "" || Sets(1) != "" || SameForTests(builds[0]).Count != 0) throw new Exception("not taken back: " + Sets(0) + " and " + Sets(1));
                    });
                }
                finally
                {
                    ui.win = main; ui.ui["BuildBox"] = pick; owner?.Close(); if (Directory.Exists(home)) Directory.Delete(home, true); foreach (var n in names) { File.Delete(PlaySetFile(n)); if (Directory.Exists(Path.Combine(Lab.Cache, n))) Directory.Delete(Path.Combine(Lab.Cache, n), true); } Lab.SetMany(new Dictionary<string, string> { [SameKey] = kept, [SameKey + "Off"] = off });
                }
            });
            step("Add a build: a folder where a person keeps everything is refused with the reason, and nothing is queued", () =>
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); int waiting() => Lab.QueueFiles(Lab.Queue).Length; int before = waiting();
                foreach (var dir in new[] { home, Path.GetPathRoot(home) }) ui.AddBuildDialog(dir, d =>
                {
                    Shell.Press(d.Get<Button>("Ok")); var said = d.Get<TextBlock>("Err").Text;
                    if (!said.Contains("folder of its own") || waiting() != before) throw new Exception($"{dir}: \"{said}\", {waiting() - before} queued");
                });
            });
            step("Add a build: a kept download is offered and fills in its file, its name and the tick for source code; Settings says what they take", () =>
            {
                var at = KeptDownloads.FolderForChecks = Path.Combine(Path.GetTempPath(), "ltl-kept-window-" + Guid.NewGuid().ToString("N"));
                try
                {
                    ui.AddBuildDialog(null, d => { if (d.Get<FrameworkElement>("KeptRow").Visibility == Visibility.Visible) throw new Exception("offered with none kept"); });
                    var file = Path.Combine(Path.GetTempPath(), "ltl-kept-window.bin"); File.WriteAllText(file, "x"); KeptDownloads.Keep(file, true, "My Game.zip", "selftest-gone-1.2", "https://x.y/gone", "", true, _ => { }); var k = KeptDownloads.All().Single();
                    ui.AddBuildDialog(null, d =>
                    {
                        d.Get<ComboBox>("Kept").SelectedIndex = 1;
                        if (d.Get<FrameworkElement>("KeptRow").Visibility != Visibility.Visible || d.Get<TextBox>("Path").Text != k.File || d.Get<TextBox>("Name").Text != "selftest-gone-1.2" || d.Get<CheckBox>("Compile").IsChecked != true) throw new Exception($"{d.Get<TextBox>("Path").Text}, {d.Get<TextBox>("Name").Text}");
                    });
                    ui.SettingsDialog(w => { var t = ((TextBlock)w.FindName("KeptState")).Text; if (!t.StartsWith("1 kept, 1 MB of ")) throw new Exception(t); });
                }
                finally { KeptDownloads.FolderForChecks = null; if (Directory.Exists(at)) Directory.Delete(at, true); }
            });
            step("agent files", () => { WriteAgentFiles(); if (Json.Parse(U.Read(Path.Combine(Lab.Root, ".mcp.json"))) == null) throw new Exception(".mcp.json not readable"); log.Add("      " + U.Read(Path.Combine(Lab.Root, ".mcp.json")).Replace("\n", " ").Replace("  ", " ")); log.Add("      AGENTS.md has this PC's path: " + U.Read(Path.Combine(Lab.Root, "AGENTS.md")).Contains(Words.LabProgram)); });
            step("frame detail", () =>
            {
                var pm = new DirectoryInfo(Lab.Results).GetFiles("*-presentmon.csv").OrderByDescending(f => f.LastWriteTime).FirstOrDefault(f => f.Length > 10000); if (pm == null) { log.Add("      (no PresentMon file)"); return; }
                var l = pm.Name.Replace("-presentmon.csv", ""); var d = Path.Combine(Path.GetTempPath(), "ltl-selftest-frames-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d);
                try {
                Frames.WriteDetail(pm.FullName, Lab.R(l + "-telemetry.csv"), Data.CardCsv(l), d);
                var st = Frames.Stats(pm.FullName); log.Add($"      {l}: {st?["fps_median"]} fps, frames.md {new FileInfo(Path.Combine(d, "frames.md")).Length} bytes, chart {File.Exists(Path.Combine(d, "frametimes.png"))}");
                } finally { Directory.Delete(d, true); }
            });
            step("this PC", () => { foreach (var kv in Os.Pc.Hardware()) log.Add($"      {kv.Key}: {kv.Value}"); });
            step("deck pictures", () => { if (!Data.DeckOk()) throw new Exception("the pictures the deck is known by are missing (App\\Deck)"); log.Add($"      recognition ready: {Data.DeckOk()} ({LabDeck.References} references)"); });
            if (Os.Name == "Windows") step("tools", () => { log.Add($"      PresentMon: {Os.Helper.PresentMon()}; signed by Intel: {(Os.Helper.PresentMon() != null && Os.Signatures.By(Os.Helper.PresentMon(), "Intel"))}"); log.Add($"      capture tool: {File.Exists(Path.Combine(Lab.AppDir, @"Capture\capture-window.exe"))}; pad stand-in: {RouteBench.Host() != null}; cargo: {File.Exists(Toolchain.Cargo)}"); });
            step("agent", () => log.Add("      " + Agent.SelfTest()));
            CoreChecks.Run(step, log);
            Shell.Checks(step, log);
            // the graphics cards (any maker): listed, and a reading's row has every column of the card file, with the right units
            // AMD's profiler: the CLI's arguments as AMD's manual has them, its own leaderboard, its queue key, offered only with an AMD card
            log.AddRange(asked.Slowest());
            log.Add(asked.End(good, bad) ?? (bad == 0 ? "ALL OK" : bad + " FAILED"));
            U.Write(Lab.R("selftest.txt"), string.Join("\r\n", log) + "\r\n");
            return good == 0 && asked.Some ? 1 : bad;
        }

    }
}
