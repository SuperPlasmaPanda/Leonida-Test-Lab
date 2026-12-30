// The first start and the first test, for a person who has no results yet: where the game is, which build, the test going on, and how
// it did (ResultPage.cs). One page at a time in the Benchmark view, in place of the leaderboard (ShowBench asks StartPage first).
//
// Settings.txt:
//   NewStart=1        this person came in when there was no result yet: the pages here, and a leaderboard that shows more with each
//                     build tested (Seen). 0: the whole page at once (they had results already, or picked Full in Settings > General)
//   FirstTest=name|build   the test these pages are following; empty: none
//
// The test itself is a usual benchmark (BenchmarkAsk): the Benchmark with all its parts, a warm-up and one timed run, as a Community test (no
// frame cap), so the first result stands on the same leaderboard as every later one (Max, 26 Dec 2026). Nothing is shared unless "Share my result" is pressed, or sharing is on in Settings.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        // ---------------- how much this person sees ----------------
        enum Seen { Nothing, OneBuild, TwoBuilds, All }
        static bool Stepwise => Lab.Get("NewStart", "0") == "1" && !AdvancedMode;
        // One build tested: a short leaderboard. Two: what compares them. All: everything.
        Seen SeenNow => !Stepwise ? Seen.All : boardable.Select(r => r.Build).Distinct().Count() switch { 0 => Seen.Nothing, 1 => Seen.OneBuild, _ => Seen.TwoBuilds };
        // At the first start of this version: is there a result yet?
        static void DecideStart()
        {
            if (Lab.Get("NewStart", null) != null) return;
            bool fresh = !Data.AnyFinished(); Lab.Set("NewStart", fresh ? "1" : "0"); if (fresh && Lab.Get("UiMode", null) == null) Lab.Set("UiMode", "bench");
        }
        static bool GameFound => Lab.GameOk(Lab.GameDir) || Lab.Ps5Ok(Lab.Ps5Dir);

        // ---------------- which page ----------------
        // What the page shows now, in one object: following another test makes it anew, so nothing of the last one's stays.
        sealed class StartState
        {
            public bool Setup, Pick;                                      // the setup page, or the list of builds, was asked for
            public string Picked;                                         // the build picked in that list
            public string Key;                                            // what the page was made from; null: made again at the next look
            public CompilePanel Compiling; public StackPanel Steps;       // the followed test's: its shaders being made, or its steps
            public long? GoneAt;                                          // since when nothing of the followed test runs or waits any more
            public bool OfTest => Steps != null || Compiling != null;
            public void NoTest() { Compiling = null; Steps = null; }
            public StartState Other() => new StartState { Setup = Setup, Pick = Pick, Picked = Picked };
        }
        StartState start = new StartState();
        (string Name, string Build) Following { get { var p = Lab.Get("FirstTest", "").Split('|'); return p.Length == 2 ? (p[0], p[1]) : (null, null); } }
        void Follow(string name, string build) { Lab.Set("FirstTest", name == null ? "" : name + "|" + build); start = start.Other(); benchSig = null; }

        // The page to show in place of the leaderboard; null: the leaderboard. again: it is the one already shown, filled anew.
        bool StartPage(Border host)
        {
            string key; Func<UIElement> make; var (name, build) = Following;
            if (start.Setup) { key = "setup|" + Lab.GameDir + Lab.Ps5Dir + "|" + sysText + "|" + pcRow; make = SetupPage; }
            else if (name != null) (key, make) = TestPage(name, build);
            else if (start.Pick || SeenNow == Seen.Nothing)
            {
                var builds = PickBuilds(); key = "pick|" + buildsIn + resultsIn + "|" + start.Picked + "|" + string.Join(",", builds.Select(b => b.Name + Ready(b) + CardPic(b.Name))) + "|" + SeenNow + "|" + picsLoading.Count + "|" + Os.Helper.Running(); make = () => PickPage(builds);
            }
            else { start.Key = null; BarFor(SeenNow, false); return false; }
            BarFor(SeenNow, true); benchSig = null;
            if (key != start.Key) { start.Key = key; var page = make(); host.Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Padding = new Thickness(36, 28, 36, 24), Child = page } }; }
            return true;
        }
        // The title bar goes along: "Run a test" and the search only where there is something to run or find besides the page's own button.
        void BarFor(Seen seen, bool page)
        {
            void On(string n, bool on) { var v = on ? Visibility.Visible : Visibility.Collapsed; var e = (UIElement)win.FindName(n); if (e.Visibility != v) { e.Visibility = v; FitHeader(); } }
            On("BenchBar", !page); On("HeadSearchBox", !page && seen == Seen.All); On("ConsoleSeg", seen == Seen.All || boards["S"].Count > 0);
        }
        static StackPanel Page(string title, string sub = null)
        {
            var sp = new StackPanel(); sp.Children.Add(Heading(title)); if (sub != null) sp.Children.Add(Gap(Para(sub), 4)); return sp;
        }
        // The page's one main button, big.
        Button Big(string text, string icon, Action click) { var b = Flat(text, icon, click, null, true); b.Height = 40; b.Padding = new Thickness(18, 0, 18, 0); b.Margin = new Thickness(0, 0, 10, 0); return b; }
        Button Side(string text, Action click, string icon = null) { var b = Flat(text, icon, click); b.Height = 40; b.Padding = new Thickness(16, 0, 16, 0); b.Margin = new Thickness(0, 0, 10, 0); return b; }
        static DockPanel Foot(UIElement right, params UIElement[] left)
        {
            var d = new DockPanel { Margin = new Thickness(0, 28, 0, 0), LastChildFill = false }; if (right != null) { DockPanel.SetDock(right, Dock.Right); d.Children.Add(right); }
            foreach (var e in left) { DockPanel.SetDock(e, Dock.Left); d.Children.Add(e); } return d;
        }
        Button Link(string text, Action click) { var b = LinkBtn(text); b.Content = new Border { BorderBrush = Brush(Txt2C), BorderThickness = new Thickness(0, 0, 0, 1), Child = new TextBlock { Text = text } };   // (a line of its own: the font's underline is a third of a pixel thick, and Windows draws it so)
            AutomationProperties.SetName(b, text); b.VerticalAlignment = VerticalAlignment.Center; b.Click += (s, e) => click(); return b; }

        // ---------------- 1. where the game is, and this PC ----------------
        string pcRow;   // (the PC's facts as "name|note|ok" lines, once read)
        void OpenSetup() { start.Setup = true; if (playMode) E<RadioButton>("ModeBench").IsChecked = true; if (pcRow == null) ReadPcRow(); }
        void ReadPcRow() => Reads.Ask("this PC", () =>
        {
            var h = Os.Pc.Hardware(); var gpu = Os.Cards.Main()?.Name ?? h.Get("gpu"); double free = 0; try { free = new DriveInfo(Paths.Drive(Lab.Data)).AvailableFreeSpace / 1073741824.0; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return string.Join("\n", $"{(string.IsNullOrEmpty(gpu) ? "No graphics card found" : ShortCard(gpu))}||{!string.IsNullOrEmpty(gpu)}", $"{h.Get("ram_gb")} GB|memory|{h.Get("ram_gb") != ""}", $"{free:0} GB|{(free < RoomGb ? "free: a build's shaders can take tens of GB" : "free")}|{free >= RoomGb}");
        }, s => { pcRow = s; ShowBench(); });
        const int RoomGb = 50;
        static string ShortCard(string name) => Regex.Replace(name ?? "", @"^(NVIDIA GeForce|NVIDIA|AMD Radeon|AMD|Intel\(R\)|Intel)\s+", "").Trim();
        UIElement SetupPage()
        {
            var sp = Page("Where is your GTA VI game?"); bool ok = GameFound; var dir = string.Join("\n", new[] { Lab.GameOk(Lab.GameDir) ? Lab.GameDir : null, Lab.Ps5Ok(Lab.Ps5Dir) ? Lab.Ps5Dir + "  (PS5)" : null }.Where(d => d != null));
            var row = new DockPanel(); var state = new StackPanel { Orientation = Orientation.Horizontal };
            if (ok) { state.Children.Add(Glyph("\uE73E", 13, GoodC)); var f = Tx("Game found", 13, GoodC); f.Margin = new Thickness(8, 0, 0, 0); state.Children.Add(f); }
            DockPanel.SetDock(state, Dock.Right); row.Children.Add(state); var icon = Glyph("\uE8B7", 14, Txt2C); icon.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon);
            row.Children.Add(Tx(dir != "" ? dir : "The folder of your own copy, with game_scarlett_master.exe in it. The Test Lab brings no game files.", 13, ok ? TxtC : Txt2C)); sp.Children.Add(Gap(Card(row, 14), 16));
            if (ok) { var other = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 10, 0, 0) }; other.Children.Add(Tx("Not this one?", 13, Txt2C)); var pick = Link("Pick another folder", PickGame); pick.Margin = new Thickness(6, 0, 0, 0); other.Children.Add(pick); sp.Children.Add(other); }
            sp.Children.Add(Gap(new TextBlock { Text = "Your PC", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }, 28));
            if (pcRow == null) sp.Children.Add(Gap(Para("Looking at your PC…"), 10));
            else
            {
                var facts = new UniformGrid { Rows = 1, Margin = new Thickness(-5, 12, -5, 0) };
                foreach (var f in pcRow.Split('\n').Select(l => l.Split('|')))
                {
                    var d = new DockPanel(); var mark = Glyph(f[2] == "True" ? "\uE73E" : "\uE7BA", 13, f[2] == "True" ? GoodC : WarnC); DockPanel.SetDock(mark, Dock.Right); d.Children.Add(mark);
                    var t = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }; t.Inlines.Add(new Run(f[0]) { FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }); if (f[1] != "") t.Inlines.Add(new Run("  " + f[1]) { Foreground = Brush(Txt2C) });
                    d.Children.Add(t); var c = Card(d, 14); c.Margin = new Thickness(5, 0, 5, 0); facts.Children.Add(c);
                }
                sp.Children.Add(facts);
            }
            sp.Children.Add(Foot(null, ok ? Big("Next", null, () => { start.Setup = false; start.Key = benchSig = null; if (!Stepwise && Lab.Get("UiMode", "play") != "bench") E<RadioButton>("ModePlay").IsChecked = true; SafeRefresh(); }) : Big("Pick the game folder", "\uE8B7", PickGame)));
            return sp;
        }
        void PickGame()
        {
            while (true)
            {
                var p = FolderPick.Ask(win, "Pick your GTA VI game folder (the one with game_scarlett_master.exe in it)", GameFound ? Lab.GameDir : null); if (p == null) return;
                if (!Lab.GameOk(p) && !Lab.Ps5Ok(p)) { try { p = Directory.GetDirectories(p).FirstOrDefault(Lab.GameOk) ?? Directory.GetDirectories(p).FirstOrDefault(Lab.Ps5Ok) ?? p; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }   // (the folder above it was picked)
                if (Lab.GameOk(p)) { Lab.SetGameDir(p); break; }
                if (Lab.Ps5Ok(p)) { Lab.SetPs5Dir(p); break; }
                if (!Box("There is no game_scarlett_master.exe in that folder. Pick the folder that has it.", "Game folder", "Pick again")) return;
            }
            SafeRefresh();
        }

        // ---------------- 2. which build ----------------
        List<KnownBuild> PickBuilds() => ((E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>) ?? new List<KnownBuild>()).Where(b => !b.Source && !IsHidden(b.Name, b)).ToList();
        // Its shaders are there: a run of it went to its end. Not told by a warm-up from Play or a test's preparation alone: a game can make
        // most of its shaders only once it is open (VODKA 0.9.1: 26,000 before, 80,000 after).
        bool Ready(KnownBuild k) => runInfo.Values.Any(r => RunOf(r, k));
        // (a second folder of one build is listed under a name of its own, its runs under the folder's)
        static bool RunOf(Row r, KnownBuild k) => k.Is(r.Build);
        UIElement PickPage(List<KnownBuild> builds)
        {
            if (!buildsIn || !resultsIn) return Gap(Para("Reading your builds…"), 0);
            var sp = Page("Which build do you want to test?");
            if (builds.All(b => b.Name != start.Picked)) start.Picked = (builds.FirstOrDefault(b => !Ready(b)) ?? builds.FirstOrDefault())?.Name;
            var cards = new WrapPanel { Margin = new Thickness(-6, 14, -6, 0) }; foreach (var b in builds) cards.Children.Add(PickCard(b)); cards.Children.Add(AddCard()); sp.Children.Add(cards);
            var k = builds.FirstOrDefault(b => b.Name == start.Picked);
            var more = k == null ? null : Link("More options", () => { E<ComboBox>("BuildBox").SelectedItem = k; BenchmarkDialog(false, null, true); }); if (more != null) more.ToolTip = "More runs, presets and every other setting";
            if (k == null) { sp.Children.Add(Gap(Para("Add a build first. A build is the program that runs the game on your PC."), 20)); return sp; }
            var says = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            says.Children.Add(Tx(Ready(k) ? $"Takes about {FirstMinutes(k):0} minutes and runs by itself." : $"Compiles its shaders first: minutes to hours, only once. Then the test takes about {FirstMinutes(k):0} minutes. It all runs by itself.", 13, Txt2C));
            if (!Os.Helper.Running()) { var ask = Tx("Windows asks for permission once, for the frame timer.", 12, Txt3C); ask.ToolTip = AdminNote; ask.Margin = new Thickness(0, 2, 0, 0); says.Children.Add(ask); }
            var go = Big("Test " + U.Pretty(k.Name)[0], "\uE768", () => StartFirstTest(k)); var foot = Foot(more, go, says); sp.Children.Add(foot);
            if (SeenNow != Seen.Nothing) { var back = Link("Back to the leaderboard", () => { start.Pick = false; start.Key = null; ShowBench(); }); back.HorizontalAlignment = HorizontalAlignment.Left; sp.Children.Add(Gap(back, 18)); }
            return sp;
        }
        const double CardW = 226;
        Border PickCard(KnownBuild b)
        {
            bool on = b.Name == start.Picked; var p = U.Pretty(b.Name); var sp = new StackPanel();
            var pic = new Grid { Height = 127, Background = Placeholder(b.Name) }; var img = CardImage(b.Name, AllRows().Where(r => b.Is(r.Build)));
            if (img != null) pic.Children.Add(new Image { Source = img, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            if (on) pic.Children.Add(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Brush(AccC), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0), Child = Centered(Glyph("\uE73E", 12, "#17131F")) });
            pic.Clip = new RectangleGeometry(new Rect(0, 0, CardW - 4, 127 + 8), 8, 8); sp.Children.Add(pic);   // (rounded at the top: its lower corners lie below the picture)
            var words = new StackPanel { Margin = new Thickness(14, 10, 14, 12) }; words.Children.Add(Tx(p[0], 15, TxtC, FontWeights.SemiBold));
            var line = new DockPanel { Margin = new Thickness(0, 5, 0, 0) }; var chip = Ready(b) ? Chip("Ready", GoodC, "#16302A") : Chip("Compiles first", WarnC, "#33261A"); chip.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(chip, Dock.Right); line.Children.Add(chip); line.Children.Add(Tx(p[1], 12, Txt2C)); words.Children.Add(line);
            sp.Children.Add(words);
            var card = new Border { Width = CardW, Margin = new Thickness(6), Background = Brush(SurfC), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), BorderBrush = Brush(on ? AccC : SurfC), Cursor = Cursors.Hand, Child = sp, ToolTip = b.Name };
            Pressable(card, "Pick " + p[0], () => { start.Picked = b.Name; ShowBench(); }); return card;
        }
        Border AddCard()
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var t in new[] { Glyph("\uE710", 22, AccC), Tx("Add build", 14, TxtC, FontWeights.SemiBold), Tx("Paste a link", 12, Txt2C), Tx("or pick a file or folder", 12, Txt2C) }) { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, sp.Children.Count == 1 ? 10 : sp.Children.Count == 2 ? 4 : 0, 0, 0); sp.Children.Add(t); }
            var card = new Border { Width = CardW, MinHeight = 196, Margin = new Thickness(6), Background = Brushes.Transparent, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = Brush("#4A4258"), Cursor = Cursors.Hand, Child = sp };
            Pressable(card, "Add build", () => AddBuildDialog()); return card;
        }
        static T Centered<T>(T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center; return e; }
        // A card that is a button: the mouse, and Tab with Enter or Space.
        static void Pressable(FrameworkElement card, string name, Action press)
        {
            AutomationProperties.SetName(card, name); card.Focusable = true;
            card.MouseLeftButtonUp += (s, e) => { e.Handled = true; press(); }; card.KeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; press(); } };
        }

        // The test of these pages, queued: the Benchmark once, after a warm-up, with no frame cap.
        bool starting;   // (a double click: one test)
        // trail: once more after a crash, with the Lab's card timer in, which keeps the crash trail; not a Community test, so not shared.
        void StartFirstTest(KnownBuild k, bool trail = false)
        {
            if (starting) return; starting = true;
            var mode = Series == "S" ? "series-s" : "series-x"; var name = Data.Clean(Data.FreeName($"{k.Name}-{DateTime.Now:MMdd-HHmm}"));
            // (what the build's program knows is read from the program itself: on a worker)
            Reads.Ask("the first test", () => Community.CommunityLines(Engine.OfExe(k.Exe)?.Env ?? "VICTORY_", w => ExeWords.Has(k.Exe, w, true)), uncapped =>
            {
                starting = false; if (trail) uncapped = uncapped.Where(l => QueueCheck.Key(l) is not ("TIMER" or "COMMUNITY")).ToList();
                var a = FirstAsk(k, name, mode, uncapped); var problem = string.Join("\n", BenchmarkFiles(a).SelectMany(f => QueueCheck.Problems(f)).Distinct());
                var preflight = Runner.CheckBenchmark(BenchmarkFiles(a).Last()); if (problem == "") problem = string.Join("\n\n", preflight.Errors);
                if (problem != "") { Box(problem, "Test " + U.Pretty(k.Name)[0]); return; }
                if (preflight.Warnings.Count > 0 && !Box(string.Join("\n\n", preflight.Warnings), "Before the test", "Test anyway")) return;
                BusyThen(() => { if (Following.Name == a.Name) return; QueueBenchmark(a); start.Pick = false; Follow(a.Name, k.Name); ShowBoardFor(U.Key(a.Settings, "ROUTE")); SafeRefresh(); EnsureRunner(true); });
            }, e => { starting = false; Box("The build's program could not be read: " + e.Message, "Test " + U.Pretty(k.Name)[0]); });
        }
        // (a build that can't run the Benchmark: the deck spin)
        static string[] FirstRoute(KnownBuild k) => LockedTest.CanBenchmark(k.Exe) ? new[] { "ROUTE=" + LockedTest.Benchmark } : new string[0];
        // The warm-up and the timed run together.
        static double FirstMinutes(KnownBuild k) => 2 * SpinLength.MinutesOf(FirstRoute(k));
        BenchmarkAsk FirstAsk(KnownBuild k, string name, string mode, List<string> uncapped)
        {
            var set = uncapped.Concat(FirstRoute(k)).ToList(); foreach (var l in SameForTests(k)) if (U.Key(set, l.Split('=')[0]) == null) set.Add(l);
            return new BenchmarkAsk { Name = name, Build = k.Name, Tree = Data.TreeOf(k.Dir), Mode = mode, Runs = 1, Warm = true, Settings = BenchmarkPreset.WithDefaults(set, false) };
        }

        // ---------------- 3 and 4. the test going on ----------------
        static string LabelInQueue(string file) { try { return U.First(file); } catch (IOException) { return ""; } }
        static List<string> WaitingFiles(string name) => new[] { Lab.Queue, Lab.Paused }.Where(Directory.Exists).SelectMany(d => Lab.QueueFiles(d)).Where(f => LabelInQueue(f).StartsWith(name + "-")).ToList();
        (string, Func<UIElement>) TestPage(string name, string build)
        {
            var timed = name + "-r1"; var current = Runner.Current; bool ours = current != null && current.StartsWith(name + "-");
            if (runInfo.TryGetValue(timed, out var row)) { start.NoTest(); AskOthers(timed); AskGlance(timed); return ($"result|{timed}|{row.Fps}|{glanceFor}|{glanceIn}|{othersFor}|{othersIn}|{sharedSays}|{sharedItself}|{NextBuild(build)?.Name}|{CloseTo(row)?.Build}", () => ResultPage(name, build, row)); }
            var waiting = WaitingFiles(name); var claim = Lab.R("current-run.txt"); bool taken = File.Exists(claim) && LabelInQueue(claim).StartsWith(name + "-");
            // (a counted result is on its way: this window reads it a few seconds after the runner wrote it)
            bool counted = false; if (ours || taken || waiting.Count > 0) start.GoneAt = null; else { start.GoneAt ??= Environment.TickCount64; counted = Json.B(SavedResult.ReadReport(timed), "counted"); }
            if (start.GoneAt is long since && Environment.TickCount64 - since > (counted ? 60000 : 5000)) { start.NoTest(); return ("failed|" + timed, () => FailedPage(name, build)); }
            // (a build that ran before has its shaders, and only checks them: a step of the test, not a page of its own. Unless it has
            // much to make again, as after a new graphics driver)
            var v = CompileProgress.Now?.Look(); var k = FindBuild(build); bool ranBefore = runInfo.Values.Any(r => (k != null ? RunOf(r, k) : r.Build == build) && !r.Label.StartsWith(name + "-")), onPage = start.Compiling != null && start.Key?.StartsWith("compiling|" + name) == true;
            if (ours && v != null && (onPage || (current.EndsWith("-warm") && !ranBefore) || MuchToMake(v)))
            {
                start.Steps = null; var key = "compiling|" + name + (v.InGame ? "|game" : ""); if (start.Compiling != null && start.Key == key) { start.Compiling.Show(v, TestFollows); return (key, null); }
                return (key, () => CompilePage(name, v));
            }
            // (the same page until the game is in its world: it may be about to make the rest)
            if (ours && onPage && MoreToMake()) { start.Compiling.Opening(TestFollows); return (start.Key, null); }
            start.Compiling = null; var pic = ours ? RunPicture(current) : null;
            var says = Going(name, current, ours, k != null && !ranBefore && Prepared(k.Exe), counted);
            if (start.Steps != null && start.Key == "testing|" + name + "|" + pic) FillSteps(says);
            return ("testing|" + name + "|" + pic, () => GoingPage(name, build, pic, says));
        }
        internal static bool MuchToMake(CompileProgress.View v) => v.MinutesLeft >= 2 || (v.MinutesLeft == null && (v.At.Percent < 0 || v.At.Work >= 0) && v.Minutes >= 2);
        // The test going on is told on its page: the line at the top would say it twice.
        bool TestOnPage => !playMode && !start.Setup && start.OfTest;
        const string TestFollows = "The test starts by itself after this.";
        string preparedExe; bool prepared; long preparedAt;
        bool Prepared(string exe) { if (exe != preparedExe || Environment.TickCount64 - preparedAt > 10000) { preparedExe = exe; preparedAt = Environment.TickCount64; prepared = Runner.Prepared(exe); } return prepared; }
        // (its newest picture that is already known: looking for one can take a while, so that is done behind the scenes)
        static string RunPicture(string label) { if (Data.PictureKnown(label)) return Data.Picture(label) is { Length: > 0 } p ? p : null; DeckLater(label); return null; }

        sealed class TestStep { public string Name, Says; public bool Done, Now; public double Part = -1; }
        // The steps as they stand: compiled (only a build that compiles beforehand), the warm-up, the timed run.
        internal static readonly Regex TimingRx = new Regex(@"^Timing: (\d+) of (\d+) s(?:, (.+) \(part (\d+) of (\d+)\))?");
        // What is timed now, and how much of the whole test is done; null: nothing is.
        internal static (string Says, double Part)? TimedNow(string phase)
        {
            var t = TimingRx.Match(phase); if (!t.Success) return null; double Of(int g) => U.D(t.Groups[g].Value);
            double here = Of(1) / Math.Max(1, Of(2)); var seconds = $"{t.Groups[1].Value} of {t.Groups[2].Value} seconds"; if (!t.Groups[3].Success) return (seconds, here);
            return ($"Part {t.Groups[4].Value} of {t.Groups[5].Value}, {t.Groups[3].Value}: {seconds}", (Of(4) - 1 + here) / Math.Max(1, Of(5)));
        }
        List<TestStep> Going(string name, string current, bool ours, bool preparedNow, bool counted = false)
        {
            var phase = ours ? U.Read(Lab.R(current + "-status.txt")).Trim() : ""; phase = Regex.Replace(phase, @"\s*\(\d+%[^()]*\)$", "");
            string wait = counted ? "Reading the result" : isPaused ? "Paused" : Runner.NeedsAdmin ? "Waiting for " + Os.Name + "' permission" : current != null && !ours ? "Waiting for another test to finish" : testHold is string why ? "Waiting: " + why : "Getting ready";
            bool warmNow = ours && current == name + "-warm", timedNow = ours && current == name + "-r1", warmDone = timedNow || Data.LabelTaken(name + "-warm");
            // (what the game is doing exactly, and its video memory, are for the line at the top)
            string Now(string s)
            {
                if (TimedNow(s) is { } now) return now.Says; if (string.IsNullOrEmpty(s)) return "Getting ready"; if (Regex.IsMatch(s, @"^The game is .*\(game video memory")) return "The game is loading"; if (s.StartsWith("Flight done")) return "Writing the result";
                // (two rounds with a count of their own, one after the other: with the same words the second looked like starting over)
                string shaders = s.StartsWith("Preparing shaders") ? "Loading its shaders" : s.StartsWith("The game is making shaders") ? "The game is getting its shaders ready" : null;
                return shaders != null ? shaders + (Regex.Match(s, @"[\d.,]+k? of [\d.,]+k?(?=,|$)") is { Success: true } n ? ": " + n.Value : "") : s;
            }
            double part = TimedNow(phase)?.Part ?? -1; var list = new List<TestStep>();
            // (compiled is what the game says by reaching its world: until then it may be making more)
            bool compiled = warmDone || (warmNow && WarmUpInWorld(phase)), rest = preparedNow && !compiled;
            if (preparedNow) list.Add(new TestStep { Name = compiled ? "Compiled" : "Compiling", Says = compiled ? "Kept for next time." : warmNow ? "The game opens and makes the rest." : wait, Done = compiled, Now = !compiled });
            list.Add(new TestStep { Name = "Warm-up run", Says = warmDone ? "Not counted." : rest ? "Waiting" : warmNow ? Now(phase) : wait, Done = warmDone, Now = !warmDone && !rest, Part = warmNow ? part : -1 });
            list.Add(new TestStep { Name = "Timed run", Says = timedNow ? Now(phase) : warmDone ? wait : "Waiting", Now = warmDone, Part = timedNow ? part : -1 });
            return list;
        }
        void FillSteps(List<TestStep> steps)
        {
            start.Steps.Children.Clear();
            foreach (var s in steps)
            {
                var d = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
                var mark = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top, Background = Brush(s.Done ? "#16302A" : SurfC), BorderThickness = new Thickness(s.Done ? 0 : 2), BorderBrush = Brush(s.Now ? AccC : LineC), Child = s.Done ? Centered(Glyph("\uE73E", 13, GoodC)) : null };
                DockPanel.SetDock(mark, Dock.Left); d.Children.Add(mark); var sp = new StackPanel(); sp.Children.Add(Tx(s.Name, 14, s.Done || s.Now ? TxtC : Txt2C, FontWeights.SemiBold)); var says = Para(s.Says); says.FontSize = 12.5; sp.Children.Add(says);
                if (s.Part >= 0) { var bar = new Grid { Height = 6, Margin = new Thickness(0, 10, 0, 0) }; bar.ColumnDefinitions.Add(new ColumnDefinition()); bar.ColumnDefinitions.Add(new ColumnDefinition()); CompilePanel.Fill(bar, s.Part, AccC); sp.Children.Add(bar); }
                d.Children.Add(sp); start.Steps.Children.Add(d);
            }
            if (Runner.NeedsAdmin) start.Steps.Children.Add(Gap(Foot(null, Big("Ask again", null, () => { EnsureRunner(true); SafeRefresh(); })), 0));
        }
        UIElement CompilePage(string name, CompileProgress.View v)
        {
            start.Compiling = new CompilePanel(); start.Compiling.Show(v, TestFollows); var tick = TellTick(); tick.VerticalAlignment = VerticalAlignment.Center;
            var use = start.Compiling.Meanwhile; use.Margin = new Thickness(22, 0, 0, 0); var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) }; line.Children.Add(tick); line.Children.Add(use);
            var kept = Tx("What is done is kept.", 13, Txt2C); kept.Margin = new Thickness(6, 0, 0, 0);
            return Stack(start.Compiling.Root, line, Foot(Link("Show the log", () => { var now = CompileProgress.Now?.Look() ?? v; ShowCompileLog(now); }), Side("Stop", () => StopFirstTest(name)), kept));
        }
        UIElement GoingPage(string name, string build, string pic, List<TestStep> steps)
        {
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
            var left = Page("Testing " + U.Pretty(build)[0]); start.Steps = new StackPanel { Margin = new Thickness(0, 22, 0, 0) }; FillSteps(steps); left.Children.Add(start.Steps); left.Children.Add(Gap(Foot(null, Side("Stop", () => StopFirstTest(name))), 8)); g.Children.Add(left);
            var right = new StackPanel(); Grid.SetColumn(right, 2); var img = BigPic(pic);
            if (img != null) { var shot = new Image { Source = img, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 12) }; shot.SizeChanged += (s, e) => shot.Clip = Paint.Rounded(shot.ActualWidth, shot.ActualHeight, 10); right.Children.Add(shot); }
            right.Children.Add(Warning($"Leave the mouse, keyboard and controller alone while the game is open. {StopKey} stops the test.")); g.Children.Add(right); return g;
        }
        void StopFirstTest(string name)
        {
            foreach (var f in WaitingFiles(name)) try { File.Delete(f); } catch (Exception ex) { Diagnostics.Log("stop the first test", ex, f); }
            HushReady();
            if (Runner.Current?.StartsWith(name + "-") == true) Skip();
            Follow(null, null); start.Pick = SeenNow != Seen.Nothing; SafeRefresh();
        }

        // ---------------- 5. how it did ----------------
        // Builds on the same graphics card, from the community board and from this PC's own newest runs: read behind the scenes, once a result.
        string othersFor, sharedSays; bool othersIn; List<Community.BuildFps> others = new List<Community.BuildFps>(); Dictionary<string, object> ownRow; List<(string Build, double Fps)> alsoMine = new List<(string, double)>();
        void AskOthers(string label)
        {
            if (othersFor == label) return; othersFor = label; othersIn = false; sharedSays = null; others = new List<Community.BuildFps>(); alsoMine = new List<(string, double)>(); ownRow = null;
            var mine = runInfo.Values.Where(r => r.Label != label && !r.Label.EndsWith("-warm")).GroupBy(r => r.Build).Select(g => g.Last()).Where(r => r.Build != runInfo[label].Build).ToList();
            Reads.Ask("builds on your graphics card", () =>
            {
                var board = Community.Board(out _) as IEnumerable<object>; var own = OwnRowOf(label);   // (the board first: it says how the others' lengths are told)
                var near = own == null ? new List<(string, double)>() : mine.Where(r => OwnRowOf(r.Label) is { } o && Community.Alike(o, own)).Select(r => (r.Build, r.Fps)).ToList();
                return (Own: own, Board: own == null || board == null ? new List<Community.BuildFps>() : Community.LikeOwn(board, own), Mine: near);
            }, x => { if (othersFor != label) return; ownRow = x.Own; others = x.Board; alsoMine = x.Mine; othersIn = true; SafeRefresh(); }, e => { Diagnostics.Log("builds on your graphics card", e); othersIn = true; SafeRefresh(); });
        }
        static Dictionary<string, object> OwnRowOf(string label) => Report.RunDir(label) is string dir ? Community.OwnRow(dir) : null;

        // The build to test after this one: a faster one of the others that is on this PC, else one not tested yet.
        KnownBuild NextBuild(string build)
        {
            var here = PickBuilds().Where(b => b.Name != build && !Ready(b)).ToList();
            foreach (var o in others) if (here.FirstOrDefault(b => U.Pretty(b.Name)[0].Equals(o.Name, StringComparison.OrdinalIgnoreCase)) is KnownBuild k) return k;
            return here.FirstOrDefault();
        }
        // Another build of this PC whose result is too near to say which is faster from one run each: under 3% apart.
        Row CloseTo(Row row) => alsoMine.Where(m => Math.Abs(m.Fps - row.Fps) < 0.03 * Math.Max(m.Fps, row.Fps)).Select(m => runInfo.Values.LastOrDefault(r => r.Build == m.Build && r.Fps == m.Fps)).FirstOrDefault(r => r != null);

        void OpenPick() { Follow(null, null); start.Pick = true; start.Picked = null; SafeRefresh(); }
        Border Hint(string head, string text, (string Name, Action Click)? act = null)
        {
            var sp = new StackPanel(); sp.Children.Add(new TextBlock { Text = head, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), TextWrapping = TextWrapping.Wrap }); sp.Children.Add(Gap(Para(text), 2));
            if (act is { } a) { var b = Flat(a.Name, "\uE8AB", a.Click); b.HorizontalAlignment = HorizontalAlignment.Left; sp.Children.Add(Gap(b, 10)); }
            return Card(sp, 14);
        }
        static string An(string card) => Regex.IsMatch(card, "^(RTX|RX|[AEIOU])", RegexOptions.IgnoreCase) ? "an" : "a";
        void FairTestOf(Row a, Row b)
        {
            BoardRow Of(Row r) => AllRows().FirstOrDefault(x => (x.Labels ?? "").Split('|').Contains(r.Label)); var x = Of(a); var y = Of(b); if (x == null || y == null) { Box("One of the two is not on the leaderboard any more.", "Fair A/B test"); return; }
            cmp[0] = x; cmp[1] = y; AbTest(() => { Follow(null, null); SafeRefresh(); });
        }
        void ShareResult(string label)
        {
            if (!Box("Share this result on the public community board (" + CommunitySite + ")?\n\nIt holds the build, its fps numbers and your PC's parts: graphics card, processor, memory, driver and " + Os.Name + " version. No names, folders, saves or pictures.\n\nOnly this result is sent. To share every Community test by itself, or none, see \"Share my benchmark results\" in Settings.", "Share my result", "Share it")) return;
            var dir = Report.RunDir(label); if (dir == null) { Box("This run's folder is gone.", "Share my result"); return; }
            Reads.Ask("share a result", () => Community.Share(dir, label, false, asked: true), why => { if (why == Community.NotSentYet) { Toast("Not sent yet", why, WarnC, null); return; } var says = why == null ? "Thanks. It was sent to the board." : why == "already shared" ? "Already shared." : "Not shared: " + why; benchSig = null;
                // (on the first test's own page the words stand under the result; anywhere else, in a message)
                if (othersFor == label && Lab.Get("FirstTest", "") != "") sharedSays = says; else if (why == null || why == "already shared") Toast("Share result", says, AccC, null); else Box(says, "Share my result"); SafeRefresh(); });
        }

        // ---------------- when it went wrong ----------------
        // What to say of a test that gave no result: from its crash record, its report and its last status, most certain first.
        internal static (string Head, string Why) WentWrong(string build, string crash, string status, string issue)
        {
            status = Regex.Replace((status ?? "").Trim(), @"\s*\(\d+%[^()]*\)$", ""); var cause = string.IsNullOrWhiteSpace(crash) ? null : Crash.Cause(crash); string End(string s) => s.TrimEnd('.', ' ') + ".";
            string Capital(string s) => s == "" ? s : char.ToUpper(s[0]) + s.Substring(1);
            if (!string.IsNullOrWhiteSpace(crash)) return ($"{build} closed before the test was done", cause == null ? "It left no sign of why." : "Most likely: " + End(cause));
            if (status.StartsWith("not run: ")) return ($"The test of {build} could not start", End(Capital(status.Substring(9))));
            if (status.StartsWith("build failed")) return ($"{build} could not be compiled", End(Capital(status)));
            var why = !string.IsNullOrWhiteSpace(issue) ? issue : Regex.Replace(Regex.Replace(status, @"^done \(", ""), @",? *[^,()]* in all\)$", ""); why = Regex.Replace(why, "^not counted: ", "");
            return ($"The test of {build} didn't count", why == "" ? "It ended without a result." : End(Capital(why)));
        }
        UIElement FailedPage(string name, string build)
        {
            string timed = name + "-r1", warm = name + "-warm", at = U.Read(Lab.R(timed + "-status.txt")).Trim() != "" ? timed : warm, crash = U.Read(Lab.R(timed + "-crash.txt")); if (crash == "" && at == warm) crash = U.Read(Lab.R(warm + "-crash.txt"));
            var (head, why) = WentWrong(U.Pretty(build)[0], crash, U.First(Lab.R(at + "-status.txt")), Json.S(SavedResult.ReadReport(timed), "integrity_issue"));
            var sp = Page(head); sp.Children.Add(Gap(Para(why, TxtC), 10)); sp.Children.Add(Gap(Para("This test is not counted. Your own save was not used."), 2)); var k = FindBuild(build);
            var foot = new List<UIElement>(); if (k != null) foot.Add(Big("Try again", "\uE72C", () => StartFirstTest(k))); if (k != null && Setups.CrashedWithoutTrail(at)) { foot.Add(Side("Find out why", () => StartFirstTest(k, true), "\uE721")); sp.Children.Add(Gap(Para("\"Find out why\" runs it once more and records what the graphics card was doing when it crashes. That test is not shared."), 10)); }
            foot.Add(k != null ? Side("Test another build", OpenPick) : Big("Test another build", null, OpenPick)); foot.Add(Side("Send a bug report", BugForm, "\uEBE8"));
            sp.Children.Add(Foot(null, foot.ToArray())); return sp;
        }

        // ---------------- the leaderboard, a bit more each time ----------------
        // What is worth trying next, under the leaderboard of a person who has tested one build, or more.
        UIElement NextTips(Seen seen, List<BuildLine> lines)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
            void Tip(string icon, string head, string text, string button, Action click)
            {
                var d = new DockPanel(); var b = Flat(button, null, click); b.Height = 34; b.Padding = new Thickness(14, 0, 14, 0); b.Margin = new Thickness(16, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b);
                var i = Glyph(icon, 15, AccC); i.Margin = new Thickness(2, 0, 16, 0); DockPanel.SetDock(i, Dock.Left); d.Children.Add(i); d.Children.Add(Stack(Tx(head, 13.5, TxtC, FontWeights.SemiBold), Gap(Para(text), 1))); sp.Children.Add(Card(d, 14));
            }
            if (seen == Seen.OneBuild) Tip("\uE768", "Test a second build", "Then you can compare the two.", "Pick a build", OpenPick);
            // (a long list has no room for it: Compare beside the picked build leads there too)
            // (only what a Fair A/B test can hold against each other: builds with a place, of one system, this PC's before the other's)
            var like = lines.Where(l => !l.Best.Older).GroupBy(l => RunTools.OnLinux(l.Best.Tools)).Where(g => g.Count() > 1).OrderByDescending(g => g.Key == (Os.Name == "Linux")).FirstOrDefault()?.ToList();
            if (seen == Seen.TwoBuilds && lines.Count <= 5 && like != null)
            {
                // (the first two that are too close to call; none are: the fastest and the next)
                bool tied(int i) => like[i].Tie != null && lines.IndexOf(like[i]) == lines.IndexOf(like[i - 1]) + 1; int at = Enumerable.Range(1, like.Count - 1).Where(tied).DefaultIfEmpty(1).First(); BoardRow a = like[at - 1].Best, b = like[at].Best; string na = U.Pretty(a.Build)[0], nb = U.Pretty(b.Build)[0];
                Tip("\uE8AB", !tied(at) ? $"Is {NameAmong(a, new[] { b })} really faster?" : na == nb ? $"Which {na} is faster?" : $"{na} or {nb}?", !tied(at) ? "A Fair A/B test runs both in turns to make sure." : "Too close to call. A Fair A/B test runs both in turns to find out.", "Fair A/B test", () => { cmp[0] = a; cmp[1] = b; AbTest(); });
            }
            if (seen == Seen.TwoBuilds)
            {
                var more = new WrapPanel { Margin = new Thickness(0, sp.Children.Count > 0 ? 14 : 0, 0, 8) }; var ask = Tx("Want to know what holds a build back?", 13, Txt2C); ask.Margin = new Thickness(0, 0, 8, 0);
                more.Children.Add(ask); more.Children.Add(Link("Turn on advanced mode", TurnOnAdvanced)); sp.Children.Add(more);
            }
            return sp;
        }
        void TurnOnAdvanced() { SetAdvanced(true); benchSig = null; SafeRefresh(); }
        // The first time it is turned on, its tour waits for the leaderboard to be in view (TourIfWaiting).
        static void SetAdvanced(bool on) { Lab.Set("Advanced", on ? "1" : "0"); if (on && Lab.Get("AdvancedTour", null) == null) Lab.Set("AdvancedTour", "waits"); }
    }
}
