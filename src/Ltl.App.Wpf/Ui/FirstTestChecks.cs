// The self-checks of the first start and the first test (FirstTest.cs), on a made-up history (MadeUpLab, WindowChecks.cs).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;

namespace Ltl
{
    public partial class MainUi
    {
        static void FirstTestChecks(Action<string, Action> step, MainUi ui)
        {
            void Is(string got, string want, string what) { if (got != want) throw new Exception($"{what}: \"{got}\", not \"{want}\""); }
            // (every word that shows: also a plain button's, and a text's that is made of parts)
            IEnumerable<string> Words(object part) => part switch
            {
                UIElement { Visibility: not Visibility.Visible } => Enumerable.Empty<string>(),
                string s => new[] { s },
                TextBlock t => new[] { string.IsNullOrEmpty(t.Text) ? string.Concat(t.Inlines.OfType<Run>().Select(r => r.Text)) : t.Text },
                Panel p => p.Children.Cast<object>().SelectMany(Words),
                Border b => Words(b.Child),
                ContentControl c => Words(c.Content),
                _ => Enumerable.Empty<string>()
            };
            string OnPage() => string.Join(" / ", Words(ui.E<Border>("BenchView").Child).Where(t => !string.IsNullOrWhiteSpace(t) && t.Length > 1));
            void Columns(string shown, string hidden) { foreach (var c in Cols) if (shown.Split(' ').Contains(c) == ui.left.Contains(c) && (shown + " " + hidden).Split(' ').Contains(c)) throw new Exception($"the column {c}: {(ui.left.Contains(c) ? "hidden" : "shown")}"); }
            void Has(params string[] texts) { var all = OnPage(); foreach (var t in texts) if (!all.Contains(t)) throw new Exception($"\"{t}\" is not on the page: {all}"); }
            void Not(params string[] texts) { var all = OnPage(); foreach (var t in texts) if (all.Contains(t)) throw new Exception($"\"{t}\" is on the page: {all}"); }
            bool Shows(string n) => ((UIElement)ui.win.FindName(n)).Visibility == Visibility.Visible;
            void Bench(Action a) { bool play = ui.playMode; ui.playMode = false; ui.ShowSeries(); try { a(); } finally { ui.start = new StartState(); ui.benchSig = ui.benchDetail = null; ui.playMode = play; } }

            step("first start: with a result the whole page at once, without one the simple start", () => Bench(() =>
            {
                using var lab = new MadeUpLab(ui); DecideStart(); Is(Lab.Get("NewStart", ""), "1", "no result yet");
                using (var other = File.CreateText(Lab.CfgFile)) { } Lab.Set("UiMode", "bench"); lab.Run("ft-a-r1", "ft-a 1.0", 40); DecideStart(); Is(Lab.Get("NewStart", ""), "0", "results already");
                ui.Settle(); Not("Which build", "Test a second build"); if (!Shows("BenchBar") || !Shows("HeadSearchBox")) throw new Exception("the title bar is not whole");
            }));
            step("first test: pick a build, then the leaderboard shows more with each build tested", () => Bench(() =>
            {
                using var lab = new MadeUpLab(ui); Lab.Set("NewStart", "1"); lab.Build("ft-a-1.0"); lab.Build("ft-b-1.0"); ui.Settle(); ui.Settle();
                Has("Which build do you want to test?", "Compiles first", "Add build", "More options"); if (Shows("BenchBar")) throw new Exception("Run a test is in the title bar beside the page's own button");
                lab.Run("ft-a-1.0-x-r1", "ft-a-1.0", 40); ui.Settle(); Has("Leaderboard", "SLOWEST", "Test a second build"); Not("Fair A/B test", "Which build"); Columns("fps low stut", "runs video fair"); if (!Shows("BenchBar") || Shows("HeadSearchBox")) throw new Exception("the title bar after one build");
                lab.Run("ft-b-1.0-x-r1", "ft-b-1.0", 30); ui.Settle(); Has("Fair A/B test", "Turn on advanced mode", "Results website", "Is Ft A really faster?"); Not("Test a second build", "too close to call"); Columns("fps low stut", "runs video fair");
                lab.Run("ft-c-1.0-x-r1", "ft-c-1.0", 29.8); ui.Settle(); Has("Ft B or Ft C?"); Not("Is Ft A really faster?");
                // (sorted by runs in the whole table before: the short one has no such column, and says what it is sorted by)
                var by = (ui.benchSort, ui.benchDesc); try { (ui.benchSort, ui.benchDesc) = ("runs", false); ui.benchSig = null; ui.Settle(); Has("FPS ↓"); } finally { (ui.benchSort, ui.benchDesc) = by; ui.benchSig = null; ui.Settle(); }
                // (beside the list the fastest is picked by itself; in a small window a click opens a build under its row, and another closes it)
                double wide = ui.win.Width; try
                {
                    void Look(double width)
                    {
                        // (a desktop gives a window its new size when it gets to it)
                        ui.win.Width = width; for (int i = 0; i < 200; i++) { ui.win.UpdateLayout(); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); if (Math.Abs(ui.win.ActualWidth - width) < 2) break; System.Threading.Thread.Sleep(10); }
                        ui.picked = null; ui.benchSig = null; ui.Settle(); }
                    ui.win.Show(); Look(1500); Has("Its run", "See every run", "Compare", "Fps through the benchmark"); Is(ui.picked, ui.benchLines[0].Line, "picked by itself"); ui.PickLine(ui.benchLines[1]); Is(ui.picked, ui.benchLines[1].Line, "picked"); if (ui.cmp[0] != null) throw new Exception("a click marks A");
                    Look(950); Not("See every run"); ui.PickLine(ui.benchLines[1]); Has("See every run"); ui.PickLine(ui.benchLines[1]); Not("See every run");
                }
                finally { ui.win.Width = wide; ui.picked = null; }
                Lab.Set("NewStart", "0"); ui.benchSig = null; ui.Settle(); Has("FPS ↓", "1% LOW", "FAIR"); Not("Turn on advanced mode");
            }));
            // (with Windows at 125% or 175% the search box went from one width to the next and back for good: the window looked right, kept two
            // processor cores busy and never got to what waits for a quiet moment)
            step("title bar: fitting it comes to an end, however much is in it", () => Bench(() =>
            {
                ui.win.Show(); var search = (FrameworkElement)ui.win.FindName("HeadSearchBox"); var left = (Panel)ui.win.FindName("HeadLeft"); var filler = new Border { Height = 4 }; var bad = new List<string>(); int narrowed = 0;
                left.Children.Add(filler);
                try
                {
                    for (double w = 0; w <= 1500 && !(narrowed > 60 && search.Width == 110); w += 0.7)
                    {
                        filler.Width = w; int from = ui.headFits; ui.FitHeader(); for (int i = 0; i < 20; i++) { ui.win.UpdateLayout(); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded); }
                        if (search.Width > 110 && search.Width < 170) narrowed++;
                        if (ui.headFits - from > 8) bad.Add($"{U.F(w, "0.0")} more, box {search.Width}, fitted {ui.headFits - from} times");
                    }
                }
                finally { left.Children.Remove(filler); ui.FitHeader(); ui.Settle(); }
                if (narrowed == 0) throw new Exception("the search box never had to give way"); if (bad.Count > 0) throw new Exception($"{bad.Count} times without an end: " + string.Join("; ", bad.Take(5)));
            }));
            step("cards: the pointer on a card's edge stays on that card while it lifts", () =>
            {
                // (what the pointer is on is read from what was drawn last)
                void Drawn() { for (int i = 0; i < 15; i++) { ui.win.UpdateLayout(); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); System.Threading.Thread.Sleep(20); } }
                using var lab = new MadeUpLab(ui); Lab.Set("NewStart", "0"); bool play = ui.playMode;
                try
                {
                    lab.Build("ft-a-1.0"); lab.Build("ft-b-1.0"); ui.buildsStamp = null; ui.win.Show(); ui.SetMode(true); ui.Settle(); ui.Settle(); Drawn();
                    var ic = ui.E<ItemsControl>("BuildCards"); var card = Down<Border>(ic, b => b.Tag as string == "ft-a-1.0" && b.ActualHeight > 0) ?? throw new Exception("no card");
                    string At(double fromTop) => (CardOver(Shell.Under(card, new Point(card.ActualWidth / 2, fromTop), ic))?.Tag as string) ?? "none";
                    double h = card.ActualHeight; string Edges() => string.Join(" ", new[] { -1.5, 1, h / 2, h - 2.5, h - 1, h + 1.5 }.Select(At));
                    Is(Edges(), "none ft-a-1.0 ft-a-1.0 ft-a-1.0 ft-a-1.0 none", "at rest");
                    // (the same places on the page, with the card 3 px higher)
                    card.RenderTransform = new TranslateTransform(0, -3); Drawn(); string Raised(double y) => At(y + 3);
                    Is(string.Join(" ", new[] { h / 2, h - 2.5, h - 1, h + 1.5 }.Select(Raised)), "ft-a-1.0 ft-a-1.0 ft-a-1.0 none", "lifted"); card.RenderTransform = new TranslateTransform();
                }
                finally { ui.SetMode(play); }
            });
            step("leaderboard: the graph gives each part of the benchmark the same width, whatever its length", () =>
            {
                var run = new RunGlance { Seconds = 90 }; run.Parts.Add(("City", 0, 60, 50)); run.Parts.Add(("Night", 60, 90, 45)); var parts = new[] { "City", "Night" }; string At(double s, params string[] of) => AlongGraph(run, s, of) is double x ? U.F(x, "0.00") : "none";
                Is(string.Join(" ", new[] { 0.0, 30, 60, 75, 90, 91 }.Select(s => At(s, parts))), "0.00 0.25 0.50 0.75 1.00 1.00", "where it stands"); Is(At(75, "City", "Deck"), "none", "a part the other build doesn't have"); Is(At(30, "City"), "none", "a graph of one place");
                Is(U.F(AlongGraph(new RunGlance { Seconds = 40 }, 10, new string[0]) ?? -1, "0.00"), "0.25", "a run of one place");
            });
            step("first test: its page goes from waiting to the result, and says what went wrong", () => Bench(() =>
            {
                using var lab = new MadeUpLab(ui); Lab.Set("NewStart", "1"); lab.Build("ft-a-1.0"); lab.Build("ft-b-1.0"); ui.Settle();
                var a = ui.FirstAsk(ui.FindBuild("ft-a-1.0"), "ft-a-1.0-x", "series-x", new List<string> { "COMMUNITY=1", "VICTORY_VSYNC=0" }); var files = BenchmarkFiles(a);
                a.Film = true; var film = BenchmarkFiles(a); a.Film = false; Is(string.Join(" ", film.Select(f => f[0] + (f.Contains("VIDEO=1") ? "+film" : "") + (f.Contains("COMMUNITY=1") ? "+shared" : ""))), "ft-a-1.0-x-warm+shared ft-a-1.0-x-r1+shared ft-a-1.0-x-video+film", "one more run, for its video");
                Is(string.Join(" ", files.Select(f => f[0])), "ft-a-1.0-x-warm ft-a-1.0-x-r1", "what is queued"); if (!files[1].Contains("COMMUNITY=1") || !files.TrueForAll(f => f.Contains("ROUTE=" + LockedTest.Benchmark))) throw new Exception(string.Join(" ", files[1]));
                Directory.CreateDirectory(Lab.Queue); var waits = Path.Combine(Lab.Queue, "tselftest-01.txt");
                try
                {
                    File.WriteAllLines(waits, files[0]); ui.Follow(a.Name, a.Build); ui.Settle(); Has("Testing Ft A", "Warm-up run", "Timed run", "Leave the mouse", "Stop");
                }
                finally { File.Delete(waits); }
                // (a counted run checks its shaders again: a step of the test, never the page of a first compile)
                var log = Lab.R("ft-prep.log"); File.WriteAllText(log, "warming shaders 4928/25985\n");
                try
                {
                    using var made = new CompileProgress(a.Build, log, null, new string[0]); made.Add(Runner.Clock, "warming shaders 4928/25985\n", null, -1, null); File.WriteAllText(Lab.R(a.Name + "-r1-status.txt"), "Preparing shaders: warming shaders, 4,928 of 26k, 18%, 0 min so far (4%, 00:18)");
                    Runner.Current = a.Name + "-warm"; ui.Settle(); Has("Compiling Ft A", "4,928 of 25,985"); ui.start.Key = null; ui.start.Compiling = null;
                    Runner.Current = a.Name + "-r1"; ui.Settle(); Has("Testing Ft A", "Loading its shaders: 4,928 of 26k"); Not("Compiling Ft A");
                }
                finally { Runner.Current = null; }
                File.WriteAllText(Lab.R(a.Name + "-r1-status.txt"), "not run: the game folder is gone"); ui.Settle(); Not("could not start"); ui.start.GoneAt -= 6000; ui.Settle(); Has("could not start", "The game folder is gone.", "Try again", "Send this report"); Not("Find out why");
                // (a Community test that crashed left no crash trail: once more with it, not shared)
                var r1Of = a.Name + "-r1"; File.WriteAllText(Lab.R(r1Of + "-crash.txt"), "likely cause: the graphics card stopped\n"); File.WriteAllLines(Lab.R(r1Of + "-switches.txt"), files[1].Skip(1).Append("TIMER=0")); ui.start.Key = ui.benchSig = null; ui.Settle(); Has("closed before the test was done", "Find out why", "not shared");
                var again = Setups.TrailLines(r1Of, a.Build, out var no); if (again == null || again[0] != a.Name + "-trail-r1" || again.Any(l => l.StartsWith("TIMER=") || l.StartsWith("COMMUNITY=")) || !again.Contains("VICTORY_VSYNC=0")) throw new Exception(no ?? string.Join(" ", again)); File.Delete(Lab.R(r1Of + "-crash.txt"));
                lab.Run(a.Name + "-r1", a.Build, 36.8); ui.Settle(); Has("36.8", "in the slowest moments", "Test Ft B next", "Play Ft A", "Share my result", "All numbers", "Builds on your graphics card", "Results website"); Not("Try again", "On your PC", "Fps during the test"); if (Community.VersionIn("vodka-win64") != "" || Community.VersionIn("vodka-0.9.1") != "0.9.1" || Community.VersionIn(a.Build) == "") throw new Exception("which name has a version");
                // (what the run left behind fills the page: its frames, its memory and the settings it ran with)
                var r1 = a.Name + "-r1"; var home = Report.RunDir(r1); File.WriteAllLines(Lab.R(r1 + "-presentmon.csv"), new[] { "Application,MsBetweenPresents,MsCPUBusy,MsGPUBusy" }.Concat(Enumerable.Range(0, 400).Select(i => $"ft,{(i == 200 ? 80 : 25)},20,20")));
                File.WriteAllText(Path.Combine(home, "gpu.csv"), "timestamp, memory.used [MiB], memory.total [MiB]\n1, 9626, 16303\n"); File.WriteAllText(Path.Combine(home, "settings-check.json"), "{\"version\":" + SettingsRows.Version + ",\"page\":{\"version\":" + SettingsRows.Version + ",\"rows\":[{\"name\":\"Motion blur\",\"got\":\"Off\",\"state\":\"ok\"}]}}");
                Data.Forget(r1); ui.glanceFor = null; ui.Settle(); ui.Settle(); Has("Fps during the test", "Mostly steady: 1 short stutter in 10 seconds.", "On your PC", "9.4 of 16 GB", "Turned off", "Motion blur");
                Directory.CreateDirectory(Community.Sent); File.WriteAllText(Path.Combine(Community.Sent, r1 + ".json"), "{}"); ui.glanceFor = null; ui.Settle(); ui.Settle(); Has("Shared on the results website."); Not("Share my result");
                ui.Follow(null, null); ui.Settle(); Has("Leaderboard");
            }));
            step("the key held in the game stops the test, a tap doesn't, and the tests that wait don't start", () => Bench(() =>
            {
                int looks = 0; if (Overlay.Held(() => looks++ < 3, 300) || !Overlay.Held(() => true, 100)) throw new Exception("a tap or a held key");
                using var lab = new MadeUpLab(ui); Directory.CreateDirectory(Lab.Queue); string waits = Path.Combine(Lab.Queue, "tselftest-02.txt"), paused = Path.Combine(Lab.Paused, "tselftest-02.txt");
                try
                {
                    File.WriteAllLines(waits, new[] { "ft-b-1.0-x-r1", "ft-b-1.0" }); Runner.Current = "ft-a-1.0-x-r1"; ui.StopTest("ft-a-1.0-x-r1"); if (File.Exists(waits) || !File.Exists(paused)) throw new Exception("the waiting test is not paused");
                    ui.Follow("ft-b-1.0-x", "ft-b-1.0"); Runner.Current = "ft-b-1.0-x-warm"; ui.StopTest(Runner.Current); if (File.Exists(paused) || ui.Following.Name != null) throw new Exception("the first test's own runs still wait");
                }
                finally { Runner.Current = null; QueuePause.Off(); File.Delete(waits); File.Delete(paused); ui.Follow(null, null); }
            }));
            step("first test: what went wrong, in plain words", () =>
            {
                string W(string crash, string status, string issue = null) { var w = FailedTest.WentWrong("VODKA", crash, status, issue); return w.Head + " | " + w.Why; }
                Is(W("", "not run: the disk is full (3%, 00:12)"), "The test of VODKA could not start | The disk is full.", "not started"); Is(W("", "build failed: no compiler"), "VODKA could not be compiled | Build failed: no compiler.", "not built");
                Is(W("", "done (x)", "not counted: the window lost the focus"), "The test of VODKA didn't count | The window lost the focus.", "not counted"); Is(W("", ""), "The test of VODKA didn't count | It ended without a result.", "nothing known");
                if (!W("a record with nothing in it", "").StartsWith("VODKA closed before the test was done | ")) throw new Exception(W("a record with nothing in it", ""));
            });
            step("first test: compiled is said once the game is in its world, and ready once a test ran to its end", () =>
            {
                using var lab = new MadeUpLab(ui); string At(string phase) { File.WriteAllText(Lab.R("zz-1-warm-status.txt"), phase); return string.Join(" / ", ui.Going("zz-1", "zz-1-warm", true, true).Select(s => $"{s.Name}{(s.Done ? "+" : "")}{(s.Now ? "*" : "")}: {s.Says}")); }
                Is(At("The game is starting (game video memory 0.2 GB) (11%, 02:41)"), "Compiling*: The game opens and makes the rest. / Warm-up run: Waiting / Timed run: Waiting", "opening");
                Is(At("In the world: timing in 12 s (60%, 52:41)"), "Compiled+: Kept for next time. / Warm-up run*: In the world: timing in 12 s / Timed run: Waiting", "in the world");
                Is(string.Join(" / ", ui.Going("zz-1", "zz-1-warm", true, false).Select(s => s.Says)).Contains("timing in 12 s") ? "yes" : "no", "yes", "its words"); At("The game is menu (game video memory 0.2 GB) (11%, 02:41)"); Is(ui.Going("zz-1", "zz-1-warm", true, false)[0].Says, "The game is loading", "a build with its shaders");
                foreach (var (says, inWorld) in new[] { ("Preparing shaders: 5 of 20", false), ("The game is making shaders: 4 of 80k", false), ("Timing: 4 of 44 s", true), ("Next: deck spin in 4 s", true), ("On the deck: timing starts in a moment", true) }) if (WarmUpInWorld(says) != inWorld) throw new Exception(says);
            });
            step("first test: what its steps say, and when a build that ran before gets the compiling page", () =>
            {
                using var lab = new MadeUpLab(ui); string Timed(string phase, bool counted = false) { File.WriteAllText(Lab.R("zz-1-r1-status.txt"), phase); return ui.Going("zz-1", counted ? null : "zz-1-r1", !counted, false, counted).Last().Says; }
                Is(Timed("Preparing shaders: warming shaders, 19.1k of 26k, 73%, under a minute left in this step, 0 min so far (7%, 00:22)"), "Loading its shaders: 19.1k of 26k", "a count"); Is(Timed("Preparing shaders (5%, 00:03)"), "Loading its shaders", "no count yet"); Is(Timed("The game is making shaders: 4,928 of 50.3k, 9% (20%, 00:40)"), "The game is getting its shaders ready: 4,928 of 50.3k", "the game's own round");
                Is(Timed("Timing: 12 of 44 s (88%, 01:40)"), "12 of 44 seconds", "timed"); Is(Timed("Timing: 12 of 30 s, night (part 2 of 5) (88%, 01:40)"), "Part 2 of 5, night: 12 of 30 seconds", "a part timed"); Is(U.F(TimedNow("Timing: 15 of 30 s, night (part 2 of 5)")?.Part ?? 0, "0.00"), "0.30", "how far the whole test is"); Is(Timed("Flight done: PresentMon finishing (96%, 02:10)"), "Writing the result", "over"); File.WriteAllText(Lab.R("zz-1-warm-status.txt"), "done"); Is(Timed("done", true), "Reading the result", "counted");
                bool Much(double minutes, double? left, double total) => MuchToMake(new CompileProgress.View { Minutes = minutes, MinutesLeft = left, At = new CompileProgress.Said(ShaderStep.Pipelines, 0, 0, total) });
                if (Much(0.3, null, 50488) || Much(0.5, 0.4, 50488) || Much(5, null, 50488) || !Much(1, 150, 80149) || !Much(3, null, 0)) throw new Exception("much to make");
                if (!MuchToMake(new CompileProgress.View { Minutes = 3, At = new CompileProgress.Said(ShaderStep.Pipelines, 0, 252, 106181) { Work = 9 } })) throw new Exception("much to make, with no time left told yet");
            });
            step("compiling: the panel shows the steps, the numbers, and a build that gives no total", () =>
            {
                var panel = new CompilePanel(); string Texts() => string.Join(" / ", TextIn(panel.Root).Where(t => t != ""));
                var v = new CompileProgress.View { Build = "VODKA 0.9.1", Minutes = 25.2, MinutesLeft = 12.4, PerMinute = 1250, ThreadsBusy = 8, Threads = 12, MadeGb = 6.2, FreeGb = 206, At = new CompileProgress.Said(ShaderStep.Translating, 0, 18000, 34000), Steps = { new CompileProgress.Said(ShaderStep.Finding, 0, 0, 34000), new CompileProgress.Said(ShaderStep.Translating, 0, 18000, 34000) } };
                panel.Show(v, TestFollows); var said = Texts(); foreach (var t in new[] { "Compiling VODKA", "About 13 min left", "in step 2 of 3", "34,000 found", "18,000 of 34,000", "52%", "Waiting", "1,250", "8 of 12", "6.2 GB", "206 GB still free" }) if (!said.Contains(t)) throw new Exception($"\"{t}\" is not in: {said}");
                panel.Show(new CompileProgress.View { Build = "Beer 1.0", Minutes = 12, Threads = 12, MadeMbLastMinute = 340 }, ""); said = Texts(); foreach (var t in new[] { "Compiling Beer", "12 min so far", "340 MB of shaders made in the last minute", "gives no total" }) if (!said.Contains(t)) throw new Exception($"\"{t}\" is not in: {said}");
                panel.Show(new CompileProgress.View { Build = "VODKA 0.9.1", Minutes = 9, MinutesLeft = 380, Threads = 12, InGame = true, At = new CompileProgress.Said(ShaderStep.Pipelines, 0, 3889, 80164) }, ""); said = Texts(); foreach (var t in new[] { "The game makes the rest itself", "About 6.3 hours left", "3,889 of 80,164 pipelines, 4%" }) if (!said.Contains(t)) throw new Exception($"\"{t}\" is not in: {said}"); if (said.Contains("in step")) throw new Exception(said);
                panel.Show(new CompileProgress.View { Build = "VODKA 0.9.1", Minutes = 9, MinutesLeft = 0, Threads = 12, InGame = true, At = new CompileProgress.Said(ShaderStep.Pipelines, 0, 58523, 58523) }, ""); said = Texts(); if (!said.Contains("All 58,523 are made. The game goes into its world now.") || said.Contains(" left")) throw new Exception(said);
                panel.Opening(""); said = Texts(); if (said.Contains("The game is opening.") || !said.Contains("All 58,523 are made.")) throw new Exception(said);
                panel.Show(new CompileProgress.View { Build = "VODKA 0.9.1", Minutes = 1, Threads = 12, At = new CompileProgress.Said(ShaderStep.Starting, 0, 24248, 25985) }, ""); panel.Opening(""); said = Texts(); if (!said.Contains("The game may make more shaders.") || said.Contains("24,248")) throw new Exception(said);
            });
            step("tour of advanced mode: everything it lights up is in the window, and it waits for the first time only", () =>
            {
                using var lab = new MadeUpLab(ui); foreach (var n in AdvancedSteps.SelectMany(t => new[] { t.From, t.To }).Where(n => n != "TableHead")) if (ui.win.FindName(n) is not FrameworkElement) throw new Exception("not there: " + n);
                SetAdvanced(true); Is(Lab.Get("AdvancedTour", ""), "waits", "the first time"); Lab.Set("AdvancedTour", "1"); SetAdvanced(false); SetAdvanced(true); Is(Lab.Get("AdvancedTour", ""), "1", "the second time");
            });
        }
    }
}
