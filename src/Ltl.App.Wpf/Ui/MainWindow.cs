// The Test Lab window: what is running, what is next, leaderboards for Series S and X, recent results,
// Compare, events, this PC; Play, Benchmark, adding builds; AI agents' requests. It starts the test
// runner (this program with --runner, with administrator rights: PresentMon needs them) when there are
// tests to run, and the runner stops when the window closes.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
        Window win; public static MainUi Current; string lastPicked; bool lastPickedRun;
        // Asked by the runner before a build pack is downloaded (from the window's own thread; no window: not agreed).
        internal static bool AskPack(Engine e)
        {
            var ui = Current; if (ui == null || ui.win == null) return false;
            try
            {
                return (bool)ui.win.Dispatcher.Invoke(new Func<bool>(() => ui.Box(
                    $"This is a {e.Shown} build. The Test Lab handles VIctory forks by itself; for {e.Shown} it needs a build pack.\n\n"
                    + "What will be downloaded:\n"
                    + $"  •  the pack itself: a small text file from the Test Lab's GitHub ({Report.Repo}, packs\\{e.Name}.txt)\n"
                    + $"  •  tools it needs: {e.NeedsText()}\n\n"
                    + (e.Ps5 ? "It runs the PS5 files: you will be asked for that folder (the one with eboot.bin).\n\n" : "")
                    + (e.Note != "" ? e.Note + "\n\n" : "") + "Nothing is downloaded unless you agree. You are asked once per kind of build.",
                    "Build pack: " + e.Shown, "Download")));
            }
            catch { return false; }
        }
        // The same before a build's own tool downloads what the build needs (SetUp.cs).
        internal static bool AskFetch(string title, string words)
        {
            var ui = Current; if (ui == null || ui.win == null) return false;
            // (not on top of an update's patch notes: once they are closed, or after ten minutes)
            try { ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle); ui.notesRead?.Wait(TimeSpan.FromMinutes(10)); return (bool)ui.win.Dispatcher.Invoke(new Func<bool>(() => ui.Box(words, title, "Download"))); } catch { return false; }
        }
        readonly Dictionary<string, FrameworkElement> ui = new Dictionary<string, FrameworkElement>();
        MenuItem menuOpen, menuCopy, menuReport;
        DispatcherTimer timer;
        bool refChanged; bool isPaused, runnerDown, restarting; string updateWith; string storage = "", storageTip = ""; volatile bool storageBusy; string storageFor = "-"; long resultsStamp = -1; string testSeen; int measured;
        string playName; Process playProc; bool playPaused; List<string> playMoved = new List<string>();   // (the queued tests Play set aside: only these go back)
        BoardRow[] cmp = new BoardRow[2];
        readonly Dictionary<string, string> adding = new Dictionary<string, string>();   // (the builds being added: the label each has in the queue, and the name typed for it)
        string selectWhenAdded, selectInside;   // (the build just added: its name, and the folder picked, which its program can lie deeper in)
        string sysText = "";
        bool wasTesting;
        readonly Dictionary<string, string> filters = new Dictionary<string, string> { ["S"] = "", ["X"] = "" }; double typicalNoise = 0.5;
        // The results as rows: each series' leaderboard (every setup, best first; replaced only when something in it changed) and the
        // newest tests, runs of one setup made in a row as one. The views, sharing, the exports and agents' requests all read these.
        internal readonly Dictionary<string, List<BoardRow>> boards = new Dictionary<string, List<BoardRow>> { ["X"] = new List<BoardRow>(), ["S"] = new List<BoardRow>() };
        internal List<RecentRow> recentTests = new List<RecentRow>();
        IEnumerable<BoardRow> AllRows() => boards["X"].Concat(boards["S"]);

        T E<T>(string n) where T : class => (ui.TryGetValue(n, out var e) ? e : ui[n] = win.FindName(n) as FrameworkElement) as T;   // (looked up in the layout the first time it is asked for)
        TextBlock TB(string n) => E<TextBlock>(n);
        internal static Brush Brush(string hex) => Paint.Solid((Color)ColorConverter.ConvertFromString(hex));
        static string Res(string name)
        {
            using (var s = typeof(MainUi).Assembly.GetManifestResourceStream("Ltl." + name)) using (var r = new StreamReader(s)) return r.ReadToEnd().Replace("{PROGRAM}", Words.PlayProgram).Replace("{COMPILER_SIZE}", Words.CompilerSize).Replace("{EXE}", Words.Exe).Replace("{FONT}", LabFont.Name).Replace("{ICONS}", LabFont.IconsName);
        }
        void Msg(string text, string title) => Box(text, title);

        static bool tipTimeSet;
        public void Run()
        {
            // Tooltips close after 60 s. WPF's own default (int.MaxValue ms, "stays until dismissed") makes the tooltip's timer
            // due 24.8 days ahead, past the int tick counter: next to any timer already due, the window's timer list then takes
            // it for the soonest and sets the Windows timer 24 days out, so every DispatcherTimer (refresh, requests, toasts,
            // controller) stops until some other message comes. Seen 13 Dec 2026 with the pointer resting on a build card.
            if (!tipTimeSet) { tipTimeSet = true; Shell.TipsCloseAfter(60000); }
            Shell.AppId();
            // every window of the Lab (the main one and each dialog the taskbar shows) carries the app's name and icon
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) =>
            {
                if (!(s is Window w) || !ReferenceEquals(e.OriginalSource, w)) return;
                try { Shell.Tag(w); } catch (Exception ex) { U.Log(Lab.R("window-errors.txt"), DateTime.Now.ToString("s") + " app identity: " + ex.Message); }
            }));
            bool firstStart = !File.Exists(Lab.CfgFile) || !GameFound; DecideStart();   // (the first start, or the game was moved: the setup page, FirstTest.cs)
            Build(); if (firstStart) OpenSetup();
            Data.Defer = ReadLater; Data.Forgotten = ForgetRun; ExeWords.Known = () => { playMoreSig = null; cardsSig = null; setsFor = null; ShowBest(); };
            Shell.TellWork(win.Dispatcher); StandstillWatch.Start(win.Dispatcher, Trail);
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (s, e) => StandstillWatch.While("the window's own timer", Tick);
            // (the first refresh before the window is first drawn: it asks for the builds and results, which come in a moment later)
            // (the timer and the runner start when the window is loaded, not when it is first drawn: with the screen off or
            //  asleep Windows may not draw it for hours, and requests, queued tests and warm-ups must go on meanwhile)
            // (a preview copy under test takes its requests at once: tests/press-everything.py asks several a press)
            if (Environment.GetEnvironmentVariable("LTL_PREVIEW") != null) { var quick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) }; quick.Tick += (s, e) => StandstillWatch.While("requests, in a preview copy", () => { if (!restarting) try { DoAgentRequests(); } catch (Exception ex) { WindowError("request: " + ex.Message); } }); quick.Start(); }
            win.Loaded += (s, e) => { PlayMovedBefore(); SafeRefresh(); timer.Start(); EnsureRunner(false); ErrorsWarning(); System.Threading.Tasks.Task.Run(() => StartupCheck.Run()); ReportsOnStart(); AskReportsLater(); AskShareLater(); };   // (the start-up self-test, the error count, bug reports: on load too, not on first drawing)
            AddBugButton();   // (the bug button in the title bar: Ui/ReportWindows.cs)
            MarkTestCopy();   // (only in a test copy: "LTL TEST COPY" in the title)
            if (Shell.StaysBehind) { win.ShowActivated = false; Shell.StayBehind(0); } else win.ContentRendered += (s, e) => { win.Activate(); };
            win.Closing += Closing;
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            try { app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Res("Menus.xaml"))); } catch (Exception ex) { U.Log(Lab.R("window-errors.txt"), DateTime.Now.ToString("s") + " menus: " + ex.Message); }
            // A mistake in the window is written down (Results\Internal\window-errors.txt) and the window carries on.
            app.DispatcherUnhandledException += (s, e) => { if (!FullDrive(e.Exception)) WindowError(e.Exception.ToString()); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => WindowError("(fatal) " + e.ExceptionObject);
            TrackClicks();
            Outside(); app.Run(win); Outside(); try { Shell.Untag(); } catch (Exception ex) { Diagnostics.Log("take the Lab out of the menus", ex); }
        }
        // What the Lab set in the system for its games, taken back.
        static void Outside() { if (Environment.GetEnvironmentVariable("LTL_PREVIEW") == null) try { Os.Cards.ForgetFast(); } catch (Exception ex) { Diagnostics.Log("take back the choice of graphics card", ex); } }
        // Shows the leaderboards of one set of capture tools ("" = plain runs), remembered in Settings.txt.
        public void ShowBoard(string set)
        {
            set = set ?? ""; Lab.Set("BoardTools", set); Lab.Set(IsBenchmarkBoard(set) ? "BoardBenchmark" : "BoardDeck", set);
            refChanged = true; var sw = System.Diagnostics.Stopwatch.StartNew(); SafeRefresh();
            long refreshMs = sw.ElapsedMilliseconds;
            // (and once the window has laid out and drawn it)
            win.Dispatcher.BeginInvoke(new Action(() => { try { File.AppendAllText(Lab.R("startup-timing.txt"), $"{DateTime.Now:HH:mm:ss.fff} board switch to {BoardShown(set)}: refresh {refreshMs} ms, shown {sw.ElapsedMilliseconds} ms\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }), DispatcherPriority.ContextIdle);
        }

        // The benchmark has a leaderboard of its own, and so has each test run by itself: a deck spin's (one per set of capture
        // tools) and a camera flight's (one per route, and its tools). These name them for people and switch between them.
        static bool IsFlightBoard(string set) => (set ?? "").StartsWith("Route / ");
        static bool IsBenchmarkBoard(string set) => (set ?? "").StartsWith("Route / " + LockedTest.Benchmark + " / ");
        const string NoBenchmark = "Route / " + LockedTest.Benchmark + " / none";   // (before the first benchmark: an empty board)
        static readonly Regex FlightBoardRx = new Regex(@"^Route / (.+?) / (legacy )?([0-9A-F]+)(?: / (.+))?$");
        // What sets a leaderboard apart from the others of its test: the capture tools, and the route of a camera flight.
        string BoardPart(string set)
        {
            if (!IsFlightBoard(set)) return RunTools.Shown(set);
            if (set == NoBenchmark) return "no runs yet";
            var m = FlightBoardRx.Match(set); if (!m.Success) return set;
            var s = IsBenchmarkBoard(set) ? m.Groups[2].Success ? "Cars differ every run" : "The same every run" : RouteBench.Shown(m.Groups[1].Value) + (m.Groups[2].Success ? " (older runs)" : "");
            // (one route flown with two versions of its file: two boards of one name, told apart by their ids)
            if (boardSets.Count(b => FlightBoardRx.Match(b) is var o && o.Success && o.Groups[1].Value == m.Groups[1].Value && o.Groups[2].Success == m.Groups[2].Success && o.Groups[4].Value == m.Groups[4].Value) > 1)
                s += " " + m.Groups[3].Value.Substring(0, Math.Min(4, m.Groups[3].Value.Length));
            return m.Groups[4].Success ? s + " · " + m.Groups[4].Value : s;
        }
        // The benchmark's results whose cars differed every run (a build or system where they can't be locked yet) stand on the page of the others, under them:
        // marked and without a place. Only while there are no others do they have it to themselves.
        static bool Differs(string set) => IsBenchmarkBoard(set) && FlightBoardRx.Match(set).Groups[2].Success;
        // A benchmark made on Linux stands among Windows' ones (Max, 26 Dec 2026), with Linux' sign: the same test (the board's id), another system.
        static bool OnBoard(string board, string set)
        {
            if (board == set) return true; if (!IsBenchmarkBoard(board) || !IsBenchmarkBoard(set) || set == NoBenchmark || Differs(set)) return false;
            Match b = FlightBoardRx.Match(board), s = FlightBoardRx.Match(set); string tb = b.Groups[4].Value, ts = s.Groups[4].Value; bool joins = RunTools.OnLinux(tb) && RunTools.OnWindows(tb) == ts;
            return Differs(board) ? tb == ts || joins : joins && b.Groups[3].Value == s.Groups[3].Value;
        }
        string BoardShown(string set) => (IsBenchmarkBoard(set) ? "Benchmark · " : IsFlightBoard(set) ? "Camera flight · " : "Deck spin · ") + BoardPart(set);
        bool HasRuns(string set) => boardable.Any(r => r.Board == set);
        // The deck spin's leaderboard with the newest run; null: no deck spin yet. (Every set of tools has its own. The
        // one last looked at may have none left.)
        string NewestDeckBoard => HasRuns(RunTools.Plain) ? RunTools.Plain : boardable.Where(r => !IsFlightBoard(r.Board)).OrderBy(r => r.Started).LastOrDefault()?.Board;
        // The one to open among the tests run by themselves; null: none was run yet.
        string NewestSeparate => NewestDeckBoard ?? boardable.Where(r => !IsBenchmarkBoard(r.Board)).OrderBy(r => r.Started).LastOrDefault()?.Board;
        void ShowKind(bool benchmark)
        {
            var last = Lab.Get(benchmark ? "BoardBenchmark" : "BoardDeck", "");
            ShowBoard(IsBenchmarkBoard(last) == benchmark && HasRuns(last) ? last : benchmark ? FlightBoardFor(LockedTest.Benchmark) ?? NoBenchmark : NewestSeparate ?? RunTools.Plain);
        }
        // After a test is queued: its leaderboard, a route's own (the benchmark's, a camera flight's) as soon as it has a run.
        void ShowBoardFor(string route)
        {
            if (!SingleTests && !LockedTest.IsBenchmark(route)) return;
            if (string.IsNullOrWhiteSpace(route)) { Lab.Set("BoardRouteNext", ""); if (IsFlightBoard(BoardSet)) ShowBoard(NewestDeckBoard ?? RunTools.Plain); return; }
            var name = Path.GetFileNameWithoutExtension(route.Trim());
            var board = FlightBoardFor(name);
            if (board != null) { Lab.Set("BoardRouteNext", ""); ShowBoard(board); } else Lab.Set("BoardRouteNext", name);
        }
        string FlightBoardFor(string name) =>
            boardSets.Where(b => FlightBoardRx.Match(b) is var m && m.Success && m.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase) && (!m.Groups[2].Success || LockedTest.IsBenchmark(name)))
                .OrderBy(b => FlightBoardRx.Match(b).Groups[2].Success ? 1 : 0).ThenBy(b => FlightBoardRx.Match(b).Groups[4].Value == "" ? 0 : 1).ThenByDescending(b => boardable.Where(r => r.Board == b).Select(r => r.Started).DefaultIfEmpty().Max()).FirstOrDefault();

        void Build()
        {
            win = (Window)XamlReader.Parse(Res("MainWindow.xaml")); Current = this;
            foreach (var n in new[] { "PcTurnBox","PcTurnText","AwayOff","IdlePaused","IdleResume","ShowHidden","BtnAnalysis","BtnNewBuild","BuildBox","PlayX","PlayS","BtnPlay","BtnAdd","BtnSettings","IdleStrip","NowCard","WinMin","WinMax","WinClose","PauseIcon","PauseText","HeaderInfo","BtnClean","BtnPause","BtnSkip","BtnFolder","NowLabel","NowDetails","NowBar","NowBarBox","NowPhase","NextTitle","NowLive","NowGraph","NowFps","NowLeft","BuildCards","ModePlay","ModeBench","PlayView","PlayRunningBox","PlayRunning","PlayPic","PlayNoPic","PlayName","PlayInfo","PlayBig","PlayBigText","PlaySets","PlaySetsNote","PlaySetsReset","BenchBar","BenchView","PlayHero","ToastHost","KHost","BtnLab","LblLab","HeadSearch","HeadSearchHint","LblAnalysis","LblResults","LblNewBuild","PlayAdvSearch","PlayAdvHint","PlayAdvList","PlayAddBtn","PlayAddPop","PlayAddSearch","PlayAddHint","PlayAddList","PlayScroll","PlayPhTitle","PlayPhVer","PlayVer","PlayVerChip","PlayStat","PlayFriendly","PlayFriendlyNote","PlayAdvBtn","PlayAdvIcon","PlayAdv","CardsScroll" })
                ui[n] = win.FindName(n) as FrameworkElement;
            var menu = E<Button>("BtnFolder").ContextMenu;
            menuOpen = (MenuItem)menu.Items[0]; menuCopy = (MenuItem)menu.Items[1]; menuReport = (MenuItem)menu.Items[2];
            try { win.Icon = BitmapFrame.Create(typeof(MainUi).Assembly.GetManifestResourceStream("Ltl.ltl.ico")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            // It opens in the middle of the main screen (the one with the taskbar's Start button).
            var wa = SystemParameters.WorkArea;
            if (win.Width > wa.Width) { win.Width = wa.Width; win.MinWidth = Math.Min(win.MinWidth, wa.Width); }
            if (win.Height > wa.Height) { win.Height = wa.Height; win.MinHeight = Math.Min(win.MinHeight, wa.Height); }
            win.Left = wa.Left + Math.Max(0, (wa.Width - win.Width) / 2); win.Top = wa.Top + Math.Max(0, (wa.Height - win.Height) / 2);
            Wire();
            SysInfo();
            try { WriteAgentFiles(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }

        // A part of the page that could not be drawn: written down once, not every 3 s.
        readonly HashSet<string> drawErrors = new HashSet<string>();
        void DrawError(string part, Exception ex) { if (drawErrors.Add(part + ex.Message)) WindowError(part + ": " + ex); }
        void SafeRefresh()
        {
            var was = StandstillWatch.Doing;   // (one refresh may bring on another, as when a build is picked in it: the outer one goes on)
            try { StandstillWatch.Doing = "refresh, its beginning"; Refresh(); }
            catch (Exception ex) { TB("HeaderInfo").Text = "refresh error: " + ex.Message; DrawError("refresh", ex); }
            finally { StandstillWatch.Doing = was; }
        }

        void Tick()
        {
            WayBack.Opened();
            StandstillWatch.Doing = "requests"; try { DoAgentRequests(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (restarting) return;
            StandstillWatch.Doing = "Play, before the refresh"; PlayRequests(); ContinueToast(); PlayMemoryCheck(); PlayPicture();
            if (playProc != null && playProc.HasExited && !PlayGoesOn())
            {
                playProc = null; Runner.PlayEnded(); try { Os.Windows.LetSleep(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (playPaused) PlayMovedBack(playMoved);
            }
            SafeRefresh();
            StandstillWatch.Doing = "shader jobs"; try { ShaderJobs(); } catch (Exception ex) { DrawError("shader jobs", ex); }
            StandstillWatch.Doing = "the runner's start"; EnsureRunner(false);
        }

        static List<string> MoveAll(string from, string to)
        {
            var moved = new List<string>(); if (!Directory.Exists(from)) return moved; Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from, "*.txt")) { try { var d = Data.FreePath(to, System.IO.Path.GetFileName(f)); File.Move(f, d); moved.Add(d); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            return moved;
        }

        // ---------------- the runner ----------------
        // The runner works in the background of this window. asked: "Start tests" was pressed after
        // Windows' permission prompt had been declined.
        void EnsureRunner(bool asked) { if (installing) return; if (asked) Runner.AllowAdmin(); Runner.Start(); }

        // The Lab closes while a game it started is played on: its lines in the build's env.ini would stay until the Lab is next opened, and count
        // for a start without it (another save folder). The game reads them as it starts, so they stay in the first seconds of one.
        void LinesBack() { if (Environment.TickCount64 - playAt > 20000) Hustler.TakeBack(); }

        void Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (installing) { e.Cancel = true; Toast("The update is being installed", "The Test Lab opens again by itself in a moment.", Txt2C, null); return; }   // (never closed between two of its files)
            if (!restarting && Runner.Current != null && U.GameRunning() && playProc == null)
            {
                if (!Box("A test is running. Close the Test Lab and stop it?\n\nIt is not counted, and it stays in the queue for next time.", "Leonida Test Lab", "Close and stop it")) { e.Cancel = true; return; }
            }
            // a shader warm-up going on: closing stops it too, when the person says so (an update's restart leaves it running)
            if (restarting) { PauseLine(); StopWarm(); }   // (an update's restart too: a warm-up never outlives its Test Lab)
            if (!restarting && warming != null && warmPid > 0)
            {
                if (!Box($"{U.Pretty(warming)[0]}'s shaders are being warmed up. Close the Test Lab and stop the warm-up?\n\nThe shaders made so far are kept: the next warm-up goes on from there.", "Leonida Test Lab", "Close and stop it", true)) { e.Cancel = true; return; }
                try { System.Diagnostics.Process.GetProcessById(warmPid).Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            WayBack.Opened();   // (closed by the person before the first tick)
            bool testing = Runner.Current != null; Runner.Stop(); LinesBack();
            // (its clean-up takes the Lab's stand-in files out of the build again: given a moment, or they stay until the next start)
            StandstillWatch.While("closing: a test is being put away", () => { for (int i = 0; testing && i < 50 && Runner.Running; i++) System.Threading.Thread.Sleep(100); });
            // (tests Play set aside go back: the next start waits for the game itself, as for any game it did not start)
            if (playPaused) PlayMovedBack(playMoved);
        }

        // The queued tests Play set aside go back. Their names are kept in a file too: after a freeze or a crash while playing, the next start puts them back.
        // (only what still lies among the paused. A game that is still open: the runner waits for it by itself)
        void PlayMovedBefore()
        {
            try { if (File.Exists(PlayMovedFile)) PlayMovedBack(File.ReadAllLines(PlayMovedFile).Where(f => f.Trim() != "" && Paths.In(f, Lab.Paused))); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
        static string PlayMovedFile => Lab.R("play-set-aside.txt");
        void PlayMovedBack(IEnumerable<string> moved)
        {
            var stuck = new List<string>();   // (held open by another program: kept in the file, the next game or start tries them again)
            foreach (var f in moved.ToList()) { try { if (File.Exists(f)) File.Move(f, Data.FreePath(Lab.Queue, System.IO.Path.GetFileName(f))); } catch (Exception skipped) { Diagnostics.Skipped(skipped); stuck.Add(f); } }
            playMoved.Clear(); playMoved.AddRange(stuck); playPaused = false;
            try { if (stuck.Count > 0) File.WriteAllLines(PlayMovedFile, stuck); else File.Delete(PlayMovedFile); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }

        // ---------------- refresh ----------------
        // The leaderboards show one set of capture tools at a time (RunTools: "" = plain runs); Settings.txt BoardTools.
        // Only the benchmark has leaderboards (Max, 26 Dec 2026: one page). A deck spin or a camera flight run by itself, and every result from
        // before Lab 3.2, keeps its files and its own page. SingleTests=1 in Settings.txt brings their leaderboards back, for our own work.
        static bool SingleTests => Lab.Get("SingleTests", "0") == "1";
        static string BoardSet => Lab.Get("BoardTools", RunTools.Plain) is var set && (SingleTests || IsBenchmarkBoard(set)) ? set : NoBenchmark;
        List<string> boardSets = new List<string>();
        List<Row> boardable = new List<Row>();   // (the runs that go on a leaderboard, of every series and set of tools)

        // (the first refresh after start: how long each part took, in Results\Internal\startup-timing.txt, to find what is slow)
        int refreshes; System.Diagnostics.Stopwatch rsw;
        void Mark(string what) { StandstillWatch.Doing = "refresh, after " + what.Trim(); if (rsw != null) Timing($"refresh {refreshes} {what}: {rsw.ElapsedMilliseconds} ms"); }
        void Timing(string line) { if (refreshes <= 5) try { File.AppendAllText(Lab.R("startup-timing.txt"), $"{DateTime.Now:HH:mm:ss.fff} {line}\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        static string Sig(List<BoardRow> rows) => string.Join(";", rows.Select(x => $"{x.Key}|{x.Med:R}|{x.Low}|{x.Labels}|{x.Tools}|{x.Noise:R}|{x.Archived}|{x.Picture}|{x.Tip}"));
        void Refresh()
        {
            refreshes++; rsw = System.Diagnostics.Stopwatch.StartNew(); if (refreshes == 1) try { File.WriteAllText(Lab.R("startup-timing.txt"), $"first refresh {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:0} ms after the start\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var qFiles = Lab.QueueFiles(Lab.Queue).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            var pFiles = Directory.Exists(Lab.Paused) ? Directory.GetFiles(Lab.Paused, "*.txt") : new string[0];
            isPaused = pFiles.Length > 0 && qFiles.Length == 0;
            bool needStart = Runner.NeedsAdmin && qFiles.Length > 0;
            TB("PauseText").Text = isPaused ? "Resume" : needStart ? "Start tests" : "Pause";
            ui["PauseText"].Visibility = isPaused || needStart ? Visibility.Visible : Visibility.Collapsed;
            ui["BtnPause"].ToolTip = isPaused ? "Resume the queue" : needStart ? "Start the waiting tests (Windows asks for its permission)" : "Pause the queue: the run going on finishes, the next does not start";
            TB("PauseIcon").Text = isPaused || needStart ? "" : "";
            runnerDown = !Runner.Running;
            var away = Away.Said(); ui["AwayOff"].Visibility = away == null ? Visibility.Collapsed : Visibility.Visible;
            var turn = string.Join("\n", new[] { PcTurns.Look().Said(), away, ShaderLine.Said(ShaderLine.Look(), warmLine ? warming : null, warmPct, lineHold) }.Where(t => t != null)); if (turn == "") turn = null; TB("PcTurnText").Text = turn ?? ""; ui["PcTurnBox"].Visibility = turn == null ? Visibility.Collapsed : Visibility.Visible;

            string current = Runner.Current;
            if (current != null)
            {
                bool tool = Runner.CurrentBuild == "";
                TB("NowLabel").Text = tool ? "Maintenance" : current.StartsWith("add-") ? "Adding " + Runner.CurrentBuild : current;
                ui["NowBarBox"].Visibility = Visibility.Visible;
                var phase = U.Read(Lab.R(current + "-status.txt")).Trim();
                TB("NowPhase").Text = phase;
                int pct = 0; var pm = Regex.Match(phase, @"\((\d+)%"); if (pm.Success) pct = int.Parse(pm.Groups[1].Value);
                var bar = ui["NowBar"]; var parent = bar.Parent as FrameworkElement; if (parent != null && parent.ActualWidth > 0) bar.Width = parent.ActualWidth * pct / 100;
            }
            else
            {
                TB("NowLabel").Text = "Nothing running";
                TB("NowPhase").Text = ""; ui["NowBar"].Width = 0; ui["NowBarBox"].Visibility = Visibility.Collapsed;
            }

            // The last queued test has finished: the taskbar button blinks and/or a sound plays (the cog's settings).
            if (current != null && Runner.CurrentBuild != "") wasTesting = true;
            else if (wasTesting && current == null && qFiles.Length == 0)
            {
                wasTesting = false;
                try
                {
                    if (Lab.Get("DoneFlash", "1") != "0" && !win.IsActive) Shell.Flash(win);
                    if (Lab.Get("DoneSound", "0") == "1") Os.Desktop.DoneSound();
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            // Nothing running, queued or paused: the two top cards fold into one thin line.
            // (paused tests do not need the big cards either: the line says how many wait, with Resume beside it)
            // The status row only while something runs (a test, the queue, a game played); paused with nothing running: one line
            // with Resume; idle: nothing at all, and the view below moves up.
            bool busy = current != null || qFiles.Length > 0 || (playProc != null && !playProc.HasExited), pausedOnly = !busy && pFiles.Length > 0;
            ui["IdlePaused"].Visibility = ui["IdleResume"].Visibility = pausedOnly ? Visibility.Visible : Visibility.Collapsed;
            if (pFiles.Length > 0) TB("IdlePaused").Text = $"Paused · {pFiles.Length} test{(pFiles.Length == 1 ? "" : "s")} waiting";
            ui["IdleStrip"].Visibility = pausedOnly ? Visibility.Visible : Visibility.Collapsed; ui["NowCard"].Visibility = busy && !TestOnPage ? Visibility.Visible : Visibility.Collapsed; CompileTick();

            TB("NextTitle").Text = isPaused ? $"PAUSED · {pFiles.Length} waiting" : qFiles.Length == 0 ? "" : $"UP NEXT · {qFiles.Length} queued (about {Math.Round(SpinLength.Minutes(qFiles))} min)";

            Mark("queue and events"); ReadBuildsLater(); Mark("build list");
            // The results (leaderboards, recent): only read again when a file in Results\Internal changed.
            long stamp = 0; try { stamp = Directory.GetLastWriteTimeUtc(Lab.Results).Ticks ^ File.GetLastWriteTimeUtc(Lab.R("summary.csv")).Ticks ^ new FileInfo(Lab.R("summary.csv")).Length; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            foreach (var nf in new[] { "notes.txt", "archived.txt", "baseline-label.txt", "visual.csv" }) { try { if (File.Exists(Lab.R(nf))) stamp ^= File.GetLastWriteTimeUtc(Lab.R(nf)).Ticks * 31; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            // (never while a test runs; in a queue the next one starts at once, so the results are also read when another test has started)
            bool nextTest = current != null && testSeen != null && current != testSeen; testSeen = current;
            if (((current == null || nextTest) && stamp != resultsStamp) || resultsStamp == -1 || (refChanged && stamp != runsStamp)) { resultsStamp = stamp; ReadRunsLater(stamp); }
            // (and the leaderboards made again from the runs as last read, when those are new, the board was switched, here or by an
            //  agent's set_tool, or a note, a name or the archive changed: that takes no reading, so it shows at once)
            var chosenSet = BoardSet;
            if (runs != null && (runsNew || refChanged || (boardsOf != chosenSet && (current == null || nextTest)))) { runsNew = refChanged = false; boardsOf = chosenSet; MakeBoards(runs, chosenSet); ShowBuilds(); }
            // How much the Test Lab keeps on the disk: counted in the background at the start and after each test.
            if (storageFor != (current ?? "") && current == null && qFiles.Length == 0 && !storageBusy && !Runner.Cleaning)
            {
                storageBusy = true; storageFor = "";
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        Func<string, long> size = Storage.Size;
                        var parts = new[] { "Builds", "Cache", "Tools", "Results", "App" }.Select(n => new { n, b = size(n == "Builds" ? Lab.Builds : n == "Cache" ? Lab.Cache : n == "Tools" ? Lab.Tools : n == "Results" ? Lab.Export : Lab.AppDir) }).ToList();
                        Func<long, string> gb = b => b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0", U.Inv) + " GB" : (b / 1048576.0).ToString("0", U.Inv) + " MB";
                        storage = gb(parts.Sum(x => x.b));
                        storageTip = "On the disk, in the Test Lab's Data folder:\n" + string.Join("\n", parts.Select(x => $"{(x.n == "Builds" ? "Builds (source and built games)" : x.n == "Cache" ? "Cache (each build's shaders)" : x.n == "Tools" ? "Tools (Rust, compiler)" : x.n == "Results" ? "Results (runs, pictures, logs)" : "App")}: {gb(x.b)}")) + "\nDelete the folder and it is all gone.";
                    }
                    catch (OperationCanceledException) { storageFor = "-"; }
                    catch (Exception ex) { Diagnostics.Log("storage scan", ex); }
                    finally { storageBusy = false; }
                });
            }
            else if (current != null) { storageFor = current; resultsStamp = long.MinValue; }
            Mark("results"); ShowBest(); Mark("Play view and cards");
            var hi = TB("HeaderInfo");
            { var ba = E<Button>("BtnAnalysis"); var want = Visibility.Visible; if (ba != null && ba.Visibility != want) ba.Visibility = want; }
            if (playProc != null && !playProc.HasExited) { hi.Text = $"playing {playName}"; }
            else hi.Text = needStart ? "tests waiting · press Start tests" : runnerDown && qFiles.Length > 0 ? "the test runner is not running" : !resultsIn ? "reading your results" : resultsWrong != null ? "refresh error: " + resultsWrong : $"{measured} runs{(isPaused ? " · paused" : "")}";
            hi.ToolTip = !resultsIn ? "Reading your results..." : $"{measured} measured runs." + (storage != "" ? " Results take " + storage + "." : "") + (storageTip == "" ? "" : "\n\n" + storageTip);
            hi.Foreground = Brush(runnerDown && qFiles.Length > 0 || needStart ? "#FF8A8A" : isPaused ? "#FFB36B" : "#A39AB3");
        }

        // The title bar's left part (logo, name, modes, Benchmark's tools) in the room the right part (window buttons,
        // Update, the runs counter) leaves, worked out from the widths the last layout found, not guessed from the window's
        // width, so it holds for any run count, status text or screen scaling. As room runs out: the search box narrows,
        // never past the width its own hint ("Find a build") needs, then the quieter tools' names go (icons stay, the names
        // are in their tooltips), then the name "Leonida Test Lab" goes (the LTL logo stays); and the window is kept from
        // getting narrower than that. Hidden parts' widths come from their text or their last shown size, so nothing is shown,
        // measured and hidden again; it runs after layout, only when the window or the right part changes size (not when
        // this changes the left part), and a part comes back only with a few pixels to spare: no swinging. Both modes are
        // fitted as Benchmark needs (its tools' width is kept, also in Settings.txt for the next start), so the name and the
        // Play/Benchmark switch stay in the same place when the mode changes.
        internal int headFits; bool headFitQueued;   // (headFits: how often it was fitted, for the self-check)
        double headWordW, headRightPlay, headRightBench;
        void FitHeader()
        {
            if (headFitQueued) return; headFitQueued = true;
            win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                headFitQueued = false; headFits++;
                var bar = (Panel)win.FindName("HeadBar"); var left = (Panel)win.FindName("HeadLeft"); var search = (FrameworkElement)win.FindName("HeadSearchBox"); var word = (FrameworkElement)win.FindName("HeadWord");
                if (bar.ActualWidth <= 0 || !left.IsVisible) return;
                // Read from the last layout (the right part is docked first and gets what it asks: these are its real needs).
                const double searchFull = 170, searchMin = 110;
                double right = 0; foreach (UIElement c in bar.Children) if (!ReferenceEquals(c, left)) right += c.DesiredSize.Width;
                // (less the room the search box really took: with Windows at 125% it gets 142.4 for 142, and counting with the 142 the box
                // changed between two widths forever)
                double rightFull = right + (search.IsVisible ? searchFull + search.Margin.Right - search.DesiredSize.Width : 0);   // (the right part with the full search box)
                if (playMode) headRightPlay = rightFull; else headRightBench = rightFull;
                bool wordOn = word.Visibility == Visibility.Visible; if (wordOn && word.DesiredSize.Width > 0) headWordW = word.DesiredSize.Width;
                double leftNeed = left.Margin.Left + left.Margin.Right; foreach (UIElement c in left.Children) leftNeed += c.DesiredSize.Width;
                double leftFull = leftNeed + (wordOn ? 0 : headWordW), leftBare = leftFull - headWordW;
                double room = bar.ActualWidth - rightFull;
                bool showWord = leftFull + (wordOn ? 0 : 6) <= room;   // (6 px to spare to bring the name back)
                double width = Math.Max(searchMin, Math.Min(searchFull, Math.Floor(searchFull - ((showWord ? leftFull : leftBare) - room))));
                if (wordOn != showWord) word.Visibility = showWord ? Visibility.Visible : Visibility.Collapsed;
                if (width < search.Width || width >= search.Width + 2) search.Width = width;   // (wider only with a pixel to spare: no swinging between two widths)
                // the window no narrower than the title bar at its smallest, in either mode (name gone, search box at its narrowest)
                double minW = Math.Max(980, Math.Ceiling(win.ActualWidth - bar.ActualWidth + Math.Max(headRightPlay, headRightBench) - (searchFull - searchMin) + leftBare));
                if (win.MinWidth != minW) win.MinWidth = minW;
            }));
        }

        // ---------------- buttons and menus ----------------
        void Wire()
        {
            E<Button>("AwayOff").Click += (s, e) => { Away.Turn(false); SafeRefresh(); };
            E<Button>("IdleResume").Click += (s, e) => E<Button>("BtnPause").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            E<Button>("BtnPause").Click += (s, e) =>
            {
                if (isPaused) { QueuePause.Off(); MoveAll(Lab.Paused, Lab.Queue); }
                else if (Runner.NeedsAdmin) { EnsureRunner(true); return; }
                else { QueuePause.On(); MoveAll(Lab.Queue, Lab.Paused); }
                SafeRefresh(); EnsureRunner(false);
            };
            E<Button>("BtnSkip").Click += (s, e) =>
            {
                // (Skip ends a test's game only: a game started with Play is the person's, closed from the game itself)
                if (Runner.Current == null) { Box(playProc != null ? "No test is running. The game started with Play is closed from the game itself." : "Nothing is running.", "Skip run"); return; }
                var asked = Runner.Current;
                if (Box("Close the game of the current run? It is recorded as skipped and the next test starts.", "Skip run", "Skip it")) { if (Runner.Current == asked) Skip(); else Toast("Nothing skipped", asked + " had ended by itself", Txt2C, null); }
            };
            E<Button>("BtnFolder").Click += (s, e) => { var m = E<Button>("BtnFolder").ContextMenu; m.PlacementTarget = ui["BtnFolder"]; m.Placement = PlacementMode.Bottom; Shell.OpenMenu(m); };
            menuOpen.Click += (s, e) => { Directory.CreateDirectory(Lab.Export); Os.Desktop.OpenFolder(Lab.Export); };
            menuReport.Click += (s, e) => { var rep = System.IO.Path.Combine(Lab.Export, "Report.md"); if (File.Exists(rep)) Os.Desktop.OpenText(rep); else Msg("No report yet: it is written after the first run.", "Report"); };
            menuCopy.Click += (s, e) => CopyReport();
            E<Button>("WinMin").Click += (s, e) => win.WindowState = WindowState.Minimized;
            E<Button>("WinMax").Click += (s, e) => win.WindowState = win.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            E<Button>("WinClose").Click += (s, e) => win.Close();
            Shell.FitWhenMaximized(win); win.StateChanged += (s, e) => E<Button>("WinMax").Content = MaxIcon(win);
            E<ComboBox>("BuildBox").SelectionChanged += (s, e) => { if (E<ComboBox>("BuildBox").SelectedItem is KnownBuild k) { try { U.Write(Lab.R("selected-build.txt"), k.Dir); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } };
            E<Button>("BtnPlay").Click += (s, e) =>
            {
                var k = E<ComboBox>("BuildBox").SelectedItem as KnownBuild;
                if (k == null && StillReading("Play")) return;
                if (k == null) { Msg("No build yet: benchmark one first (the Test Lab learns how it is started).", "Play"); return; }
                if (playProc != null && !playProc.HasExited && Environment.TickCount64 - playAt < 5000) return;   // (a double click: it is starting)
                if (warming == null && U.GameRunning()) { Msg("The game is already running (a benchmark run, or a game you started). Wait for the run to finish, or Skip it, then press Play.", "Play"); return; }
                AskShaders(k, () =>
                {
                    try { StartPlay(k, E<RadioButton>("PlayS").IsChecked == true ? "series-s" : "series-x"); SafeRefresh(); }
                    catch (Exception ex) { Msg($"Could not start {k.Name}: {ex.Message}", "Play"); }
                });
            };
            E<Button>("BtnNewBuild").Click += (s, e) => AddBuildDialog();
            menu0().Items.OfType<MenuItem>().Last().Click += (s, e) => CleanupDialog();   // (Clean up space: in the Results menu)
            // One leaderboard at a time: the X/S switch in the title bar picks it (and the series Play starts).
            E<RadioButton>("PlayX").Checked += (s, e) => ShowSeries(); E<RadioButton>("PlayS").Checked += (s, e) => ShowSeries();
            E<ComboBox>("BuildBox").SelectionChanged += (s, e) => ShowBest();
            WireHome(); ShowSeries();
            E<Button>("BtnSettings").Click += (s, e) => SettingsDialog(); UpdateLater();
            E<Button>("BtnAdd").Click += (s, e) => BenchmarkDialog();
            // the header's search filters the leaderboard
            var headTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };   // (filtered once typing pauses)
            headTimer.Tick += (s, e) => StandstillWatch.While("the search", () => { headTimer.Stop(); var q = E<TextBox>("HeadSearch").Text; if (playMode) { cardsSig = null; SafeRefresh(); return; }   /* (in Play the search filters only the cards: the boards, which the big panel reads, stay whole) */ FilterBoards(q); });
            E<TextBox>("HeadSearch").TextChanged += (s, e) => { ui["HeadSearchHint"].Visibility = E<TextBox>("HeadSearch").Text == "" ? Visibility.Visible : Visibility.Collapsed; headTimer.Stop(); headTimer.Start(); };
            E<TextBox>("HeadSearch").KeyDown += (s, e) => { if (e.Key == Key.Escape) E<TextBox>("HeadSearch").Text = ""; };
            // narrow window: the left part of the title bar gives way (FitHeader); the runs counter, Update and the window
            // buttons sit on the right and keep their room. Fitted again when the window or the right part changes size.
            win.SizeChanged += (s, e) => FitHeader();
            ((FrameworkElement)win.FindName("HeadRight")).SizeChanged += (s, e) => FitHeader();   // (the runs counter's text; not the left part, which this changes)
            ui["BenchBar"].IsVisibleChanged += (s, e) => FitHeader();
            FitHeader();
            // Analysis (advanced mode): the build marked A, else the newest test.
            E<Button>("BtnAnalysis").Click += (s, e) =>
            {
                // The build or test clicked last (on a leaderboard or in Recent tests); else A; else the newest test.
                bool run = true; string last = (lastPicked ?? "").Split('|').Last(); if (last != "") run = lastPickedRun;
                if (last == "" && cmp[0] != null) { last = cmp[0].Labels.Split('|').Last(); run = false; }
                if (last == "") last = (recentTests.FirstOrDefault()?.Labels ?? "").Split('|').Last();
                if (string.IsNullOrEmpty(last) && StillReading("Analysis")) return;
                if (string.IsNullOrEmpty(last)) { Msg("No test yet: benchmark a build first.", "Analysis"); return; }
                ShowAnalysis(Report.BuildName(last), run ? Report.RunName(last) : null);
            };
        }
        // The search in the title bar, for both leaderboards.
        void FilterBoards(string text)
        {
            text = text.Trim(); if (filters["S"] == text && filters["X"] == text) return;
            filters["S"] = filters["X"] = text; refChanged = true; SafeRefresh();
        }

        void Skip() { HushReady(); Runner.Skip(); }

        // (Windows refuses while another program has the clipboard open)
        bool Copied(string text)
        {
            try { Clipboard.SetText(BugReport.ForSharing(text)); return true; }   // (every one of them is copied to be pasted for others)
            catch (Exception ex) { Msg("Nothing was copied: another program is using the clipboard. Try again.\n\n" + ex.Message, "Copy report"); return false; }
        }
        void CopyReport()
        {
            var rep = System.IO.Path.Combine(Lab.Export, "Report.md");
            if (File.Exists(rep))
            {
                if (Copied(U.Read(rep))) Msg("Copied Report.md: this PC, how runs are measured, every build and run, and any problems. Paste it into a chat or an AI.\n\nThe logs, frame times and screenshots of each run are in the Results folder.", "Copy report");
                return;
            }
            var t = new StringBuilder();
            t.AppendLine($"**Leonida Test Lab results** ({DateTime.Now:yyyy-MM-dd})"); t.AppendLine(sysText.Replace("\n", " | "));
            foreach (var m in new[] { "S", "X" })
            {
                var items = boards[m]; if (items.Count == 0) continue;
                t.AppendLine(); t.AppendLine($"**Series {m}**"); t.AppendLine("| # | Setup | Build | Fps | 1% low | Runs | Timed with |"); t.AppendLine("|---|---|---|---|---|---|---|");
                foreach (var r in items.Take(12)) t.AppendLine($"| {(r.Older ? "older version" : r.Rank.ToString())} | {r.Key} | {r.Build} | {r.Fps} | {r.Low} | {r.Runs} | {r.Method} |");
            }
            if (Copied(t.ToString())) Msg("Copied: the leaderboards and this PC's details, ready to paste.", "Copy results");
        }

        void SysInfo()
        {
            // (Windows takes a second or two to answer: read in the background.)
            System.Threading.Tasks.Task.Run(() =>
            {
                try { var h = Os.Pc.Hardware(); sysText = $"CPU: {h.Get("cpu")}\nGPU: {h.Get("gpu")} (driver {h.Get("gpu_driver")})\nRAM: {h.Get("ram_gb")} GB\nOS: {Words.SystemOf(h)}"; }
                catch (Exception e) { sysText = "Could not read this PC's details: " + e.Message; }
            });
        }
    }

    public static class DictExt { public static string Get(this Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) ? Convert.ToString(v, U.Inv) : ""; }
}
