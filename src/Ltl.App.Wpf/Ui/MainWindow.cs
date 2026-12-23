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
        readonly Dictionary<string, FrameworkElement> ui = new Dictionary<string, FrameworkElement>();
        MenuItem menuOpen, menuCopy, menuReport;
        DispatcherTimer timer;
        bool refChanged; string refKey = ""; bool isPaused, runnerDown, remark, restarting; string updateWith; string storage = "", storageTip = ""; volatile bool storageBusy; string storageFor = "-"; long resultsStamp = -1; string testSeen; int measured;
        string playName; Process playProc; bool playPaused; List<string> playMoved = new List<string>();   // (the queued tests Play set aside: only these go back)
        BoardRow[] cmp = new BoardRow[2];
        string selectWhenAdded;
        string sysText = "";
        bool wasTesting;
        readonly Dictionary<string, string> filters = new Dictionary<string, string> { ["S"] = "", ["X"] = "" }; bool showArchived; double typicalNoise = 0.5;
        IEnumerable<BoardRow> AllRows() => new[] { "BoardS", "BoardX" }.SelectMany(n => (E<ItemsControl>(n).ItemsSource as IEnumerable<BoardRow>) ?? new BoardRow[0]);

        T E<T>(string n) where T : class => (ui.TryGetValue(n, out var e) ? e : ui[n] = win.FindName(n) as FrameworkElement) as T;   // (looked up in the layout the first time it is asked for)
        TextBlock TB(string n) => E<TextBlock>(n);
        internal static Brush Brush(string hex) => Paint.Solid((Color)ColorConverter.ConvertFromString(hex));
        static Brush Grad(string a, string b) => Paint.Gradient(1, 0, ((Color)ColorConverter.ConvertFromString(a), 0), ((Color)ColorConverter.ConvertFromString(b), 1));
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
            if (!File.Exists(Lab.CfgFile) || !(Lab.GameOk(Lab.GameDir) || Lab.Ps5Ok(Lab.Ps5Dir))) AskGameFolder();
            Build();
            Data.Defer = ReadLater; Data.Forgotten = ForgetRun; ExeWords.Known = () => { playMoreSig = null; cardsSig = null; setsFor = null; ShowBest(); };
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (s, e) => Tick();
            // (the first refresh before the window is first drawn: it opens with its builds, never empty)
            // (the timer and the runner start when the window is loaded, not when it is first drawn: with the screen off or
            //  asleep Windows may not draw it for hours, and requests, queued tests and warm-ups must go on meanwhile)
            // (a preview copy under test takes its requests at once: tests/press-everything.py asks several a press)
            if (Environment.GetEnvironmentVariable("LTL_PREVIEW") != null) { var quick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) }; quick.Tick += (s, e) => { if (!restarting) try { DoAgentRequests(); } catch (Exception ex) { WindowError("request: " + ex.Message); } }; quick.Start(); }
            win.Loaded += (s, e) => { SafeRefresh(); timer.Start(); EnsureRunner(false); ErrorsWarning(); System.Threading.Tasks.Task.Run(() => StartupCheck.Run()); ReportsOnStart(); AskReportsLater(); };   // (the start-up self-test, the error count, bug reports: on load too, not on first drawing)
            AddBugButton();   // (the bug button in the title bar: Ui/ReportWindows.cs)
            MarkTestCopy();   // (only in a test copy: "LTL TEST COPY" in the title)
            win.ContentRendered += (s, e) => { win.Activate(); FirstRunOffer(); };
            win.Closing += Closing;
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            try { app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Res("Menus.xaml"))); } catch (Exception ex) { U.Log(Lab.R("window-errors.txt"), DateTime.Now.ToString("s") + " menus: " + ex.Message); }
            // A mistake in the window is written down (Results\Internal\window-errors.txt) and the window carries on.
            app.DispatcherUnhandledException += (s, e) => { WindowError(e.Exception.ToString()); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => WindowError("(fatal) " + e.ExceptionObject);
            TrackClicks();
            app.Run(win);
        }
        // Shows the leaderboards of one set of capture tools ("" = plain runs), remembered in Settings.txt.
        public void ShowBoard(string set)
        {
            set = set ?? ""; Lab.Set("BoardTools", set); Lab.Set(IsFlightBoard(set) ? "BoardFlight" : "BoardDeck", set);
            refChanged = true; var sw = System.Diagnostics.Stopwatch.StartNew(); SafeRefresh();
            long refreshMs = sw.ElapsedMilliseconds;
            // (and once the window has laid out and drawn it)
            win.Dispatcher.BeginInvoke(new Action(() => { try { File.AppendAllText(Lab.R("startup-timing.txt"), $"{DateTime.Now:HH:mm:ss.fff} board switch to {BoardShown(set)}: refresh {refreshMs} ms, shown {sw.ElapsedMilliseconds} ms\r\n"); } catch { } }), DispatcherPriority.ContextIdle);
        }

        // The two kinds of test have leaderboards of their own: a deck spin's (one per set of capture tools) and a camera
        // flight's (one per route, and its tools). These name them for people and switch between them.
        static bool IsFlightBoard(string set) => (set ?? "").StartsWith("Route / ");
        const string NoFlights = "Route / none";   // (the camera flight side before any route has a run: an empty board)
        static readonly Regex FlightBoardRx = new Regex(@"^Route / (.+?) / (legacy )?([0-9A-F]+)(?: / (.+))?$");
        // The part a picker chooses within its kind: the capture tools of a deck spin, the route of a camera flight.
        string BoardPart(string set)
        {
            if (!IsFlightBoard(set)) return RunTools.Shown(set);
            if (set == NoFlights) return "no runs yet";
            var m = FlightBoardRx.Match(set); if (!m.Success) return set;
            var s = RouteBench.Shown(m.Groups[1].Value) + (m.Groups[2].Success ? " (older runs)" : "");
            // (one route flown with two versions of its file: two boards of one name, told apart by their ids)
            if (boardSets.Count(b => FlightBoardRx.Match(b) is var o && o.Success && o.Groups[1].Value == m.Groups[1].Value && o.Groups[2].Success == m.Groups[2].Success && o.Groups[4].Value == m.Groups[4].Value) > 1)
                s += " " + m.Groups[3].Value.Substring(0, Math.Min(4, m.Groups[3].Value.Length));
            return m.Groups[4].Success ? s + " · " + m.Groups[4].Value : s;
        }
        string BoardShown(string set) => (IsFlightBoard(set) ? "Camera flight · " : "Deck spin · ") + BoardPart(set);
        void ShowKind(bool flight)
        {
            var mine = boardSets.Where(b => IsFlightBoard(b) == flight).ToList();
            var last = Lab.Get(flight ? "BoardFlight" : "BoardDeck", "");
            if (!flight) { ShowBoard(mine.Contains(last) ? last : ""); return; }
            var real = mine.Where(b => b != NoFlights).ToList();
            ShowBoard(real.Count == 0 ? NoFlights : real.Contains(last) ? last : real.FirstOrDefault(b => FlightBoardRx.Match(b).Groups[4].Value == "") ?? real[0]);
        }
        // After a test is queued: its kind's leaderboard, the route's own for a camera flight (as soon as it has a run).
        void ShowBoardFor(string route)
        {
            if (string.IsNullOrWhiteSpace(route)) { Lab.Set("BoardRouteNext", ""); if (IsFlightBoard(BoardSet)) ShowKind(false); return; }
            var name = Path.GetFileNameWithoutExtension(route.Trim());
            var board = FlightBoardFor(name);
            if (board != null) { Lab.Set("BoardRouteNext", ""); ShowBoard(board); } else Lab.Set("BoardRouteNext", name);
        }
        string FlightBoardFor(string name) =>
            boardSets.Where(b => FlightBoardRx.Match(b) is var m && m.Success && m.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase) && !m.Groups[2].Success)
                .OrderBy(b => FlightBoardRx.Match(b).Groups[4].Value == "" ? 0 : 1).FirstOrDefault();

        void Build()
        {
            win = (Window)XamlReader.Parse(Res("MainWindow.xaml")); Current = this;
            foreach (var n in new[] { "IdlePaused","IdleResume","BtnAnalysis","BtnNewBuild","BuildBox","PlayX","PlayS","BtnPlay","NowPills","RefPanel","CmpCurve","CmpSecs","CmpTable","CmpFull","CmpShare","CmpPics","BtnAdd","Tabs","CmpAPic","CmpBPic","CmpHint","CmpAPicBox","CmpBPicBox","CmpASlot","CmpBSlot","CmpAFrame","CmpBFrame","CmpAEmpty","CmpBEmpty","CmpABadge","CmpBBadge","CmpAName","CmpBName","CmpAInfo","CmpBInfo","CmpAFps","CmpBFps","CmpDelta","CmpDeltaInfo","CmpDeltaPill","CmpHead","BtnSettings","CmpCurveT","CmpSecsT","IdleStrip","NowCard","NextCard","SearchS","SearchX","SearchHintS","SearchHintX","ArchS","ArchX","SetS","SetX","CmpBtns","CmpAb","CmpText","SetNote","SetHead","SetHeadA","SetHeadB","SetTable","SysInfo","WinMin","WinMax","WinClose","PauseIcon","PauseText","HeaderInfo","BtnClean","BtnPause","BtnSkip","BtnFolder","NowLabel","NowWhy","NowModePill","NowMode","NowBuild","NowBar","NowBarBox","NextEmpty","NowPhase","RefFps","RefInfo","NextTitle","NextList","BoardS","BoardX","Recent","Events","CardS","CardX","FlipS","FlipX","RefHead","CmpGrow","CmpGrowIcon","NowLive","NowGraph","NowFps","NowLeft","BuildsTitle","BuildCards","CheckNote","CheckTable","ModePlay","ModeBench","PlayView","RecentCard","CmpCard","SplitXR","SplitCmp","PlayRunningBox","PlayRunning","PlayPic","PlayNoPic","PlayName","PlayInfo","PlayBig","PlayBigText","PlayCheck","PlayCheckNote","PlaySets","PlaySetsNote","PlaySetsReset","BenchBar","BenchView", "PlayHero", "ToastHost", "KHost","BtnLab","LblLab","HeadSearch","HeadSearchHint","LblAnalysis","LblResults","LblNewBuild","PlayAdvSearch","PlayAdvHint","PlayAdvList","PlayAddBtn","PlayAddPop","PlayAddSearch","PlayAddHint","PlayAddList","PlayScroll","PlayPhTitle","PlayPhVer","PlayVer","PlayVerChip","PlayStat","PlayFriendly","PlayFriendlyNote","PlayAdvBtn","PlayAdvIcon","PlayAdv","CardsScroll" })
                ui[n] = win.FindName(n) as FrameworkElement;
            var menu = E<Button>("BtnFolder").ContextMenu;
            menuOpen = (MenuItem)menu.Items[0]; menuCopy = (MenuItem)menu.Items[1]; menuReport = (MenuItem)menu.Items[2];
            try { win.Icon = BitmapFrame.Create(typeof(MainUi).Assembly.GetManifestResourceStream("Ltl.ltl.ico")); } catch { }
            // It opens in the middle of the main screen (the one with the taskbar's Start button).
            var wa = SystemParameters.WorkArea;
            if (win.Width > wa.Width) { win.Width = wa.Width; win.MinWidth = Math.Min(win.MinWidth, wa.Width); }
            if (win.Height > wa.Height) { win.Height = wa.Height; win.MinHeight = Math.Min(win.MinHeight, wa.Height); }
            win.Left = wa.Left + Math.Max(0, (wa.Width - win.Width) / 2); win.Top = wa.Top + Math.Max(0, (wa.Height - win.Height) / 2);
            Wire(); ShowCompare();
            // Each leaderboard fits its own width (they can be dragged to different widths): the fps bar goes first, then
            // the "runs" chip, so the name and the fps always have room.
            foreach (var bn in new[] { "BoardS", "BoardX" })
            {
                var board = ui[bn] as FrameworkElement; if (board == null) continue;
                SizeChangedEventHandler fit = (s, e) =>
                {
                    double w = board.ActualWidth; object bar = new GridLength(w < 350 ? 0 : Math.Max(56, Math.Min(260, w * 0.28))); object chip = w < 290 ? Visibility.Collapsed : Visibility.Visible;
                    if (!bar.Equals(board.Resources["BarW"])) board.Resources["BarW"] = bar; if (!chip.Equals(board.Resources["ChipVis"])) board.Resources["ChipVis"] = chip;
                };
                board.SizeChanged += fit; board.Loaded += (s, e) => fit(null, null);
            }
            SysInfo();
            try { WriteAgentFiles(); } catch { }
        }

        // The first start (or the game was moved): a welcome, then Windows' folder window.
        void AskGameFolder()
        {
            if (!Box("Welcome to the Leonida Test Lab.\n\nFirst it needs to know where your GTA VI game is: the folder with game_scarlett_master.exe in it (Xbox Series files), or with eboot.bin in it (PS5 files).", "Leonida Test Lab", "Pick the game folder")) return;
            while (true)
            {
                var p = FolderPick.Ask(null, "Pick your GTA VI game folder (the one with game_scarlett_master.exe in it)"); if (p == null) return;
                if (!Lab.GameOk(p)) { try { p = Directory.GetDirectories(p).FirstOrDefault(Lab.GameOk) ?? p; } catch { } }   // (the folder above it was picked)
                if (Lab.GameOk(p)) { Lab.SetGameDir(p); return; }
                if (Lab.Ps5Ok(p)) { Lab.SetPs5Dir(p); return; }
                if (!Box("There is no game_scarlett_master.exe (Xbox) or eboot.bin (PS5) in that folder. Pick the folder that has it.", "Game folder", "Pick again")) return;
            }
        }

        // While a game started with Play runs: is the PC short of memory? Told from Windows alone (free RAM, and committed
        // memory against its limit), the same for every build. Under 2 GB of free RAM Windows starts moving memory to the
        // disk, and builds that make shaders while playing make them more slowly (VODKA, for one, drops to 2 threads), so
        // the game stutters and loads slowly. One toast says so and what helps, at most every 10 minutes; the events get
        // the numbers.
        long playMemCheck, playMemWarned = -600000;   // (Environment.TickCount64: the PC's clock may be set back while a game is played, at the end of summer time)
        void PlayMemoryCheck()
        {
            if (playProc == null || playProc.HasExited || Environment.TickCount64 - playMemCheck < 10000) return;
            playMemCheck = Environment.TickCount64; try { Os.Windows.KeepAwake(false); } catch { }   // (a controller does not count as use: without this the screens go off in the middle of a game)
            if (!Os.Pc.Memory(out var cm, out var lim, out var free) || Environment.TickCount64 - playMemWarned < 600000) return;
            bool lowRam = free < 2048, lowCommit = lim > 0 && cm / lim > 0.9;
            if (!lowRam && !lowCommit) return;
            playMemWarned = Environment.TickCount64;
            string what = lowRam ? $"Only {free / 1024:0.0} GB of RAM is free" : $"{Os.Name} has {cm / 1024:0.0} of its {lim / 1024:0.0} GB committed";
            Runner.Event($"play: {playName}: the PC is short of memory ({what}; {free / 1024:0.0} GB of RAM free, {cm / 1024:0.0} of {lim / 1024:0.0} GB committed)");
            Toast("Your PC is low on memory", what + ": the game makes its shaders more slowly and may stutter. Closing other programs (browser, Discord, music) helps.", WarnC, null);
        }

        // A moment of the game being played, as its card's picture: 4 minutes in (past the start screens and loading), then
        // every 15 minutes while it is played (the newest wins). Taken from the game's own window, on a worker.
        DateTime playShotAt; int playShotPid;
        void PlayPicture()
        {
            if (playProc == null || playProc.HasExited || playName == null) return;
            int pid; DateTime started; try { pid = playProc.Id; started = playProc.StartTime; } catch { return; }
            if (pid != playShotPid) { playShotPid = pid; playShotAt = started.AddMinutes(4); }
            if (DateTime.Now < playShotAt) return;
            playShotAt = DateTime.Now.AddMinutes(15); var build = playName;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var tmp = CardPicFile(build) + ".new.jpg"; Directory.CreateDirectory(CardPicDir); Runner.SaveShot(pid, tmp);
                    if (File.Exists(tmp) && new FileInfo(tmp).Length > 20000) { File.Copy(tmp, CardPicFile(build), true); win.Dispatcher.BeginInvoke(new Action(() => { cardsSig = null; })); }
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
                catch (Exception ex) { Diagnostics.Log("play picture", ex, build); }
            });
        }

        // A part of the page that could not be drawn: written down once, not every 3 s.
        readonly HashSet<string> drawErrors = new HashSet<string>();
        void DrawError(string part, Exception ex) { if (drawErrors.Add(part + ex.Message)) WindowError(part + ": " + ex); }
        void SafeRefresh()
        {
            try { Refresh(); }
            catch (Exception ex) { TB("HeaderInfo").Text = "refresh error: " + ex.Message; DrawError("refresh", ex); }
        }

        void Tick()
        {
            try { DoAgentRequests(); } catch { }
            if (restarting) return;
            PlayRequests(); ContinueToast(); PlayMemoryCheck(); PlayPicture();
            if (playProc != null && playProc.HasExited)
            {
                playProc = null; Runner.PlayEnded(); try { Os.Windows.LetSleep(); } catch { }
                if (playPaused) { foreach (var f in playMoved) { try { if (File.Exists(f)) File.Move(f, Data.FreePath(Lab.Queue, System.IO.Path.GetFileName(f))); } catch { } } playMoved.Clear(); playPaused = false; }
            }
            SafeRefresh();
            EnsureRunner(false);
        }

        static List<string> MoveAll(string from, string to)
        {
            var moved = new List<string>(); if (!Directory.Exists(from)) return moved; Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from, "*.txt")) { try { var d = Data.FreePath(to, System.IO.Path.GetFileName(f)); File.Move(f, d); moved.Add(d); } catch { } }
            return moved;
        }

        // ---------------- the runner ----------------
        // The runner works in the background of this window. asked: "Start tests" was pressed after
        // Windows' permission prompt had been declined.
        void EnsureRunner(bool asked) { if (asked) Runner.AllowAdmin(); Runner.Start(); }

        void Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!restarting && Runner.Current != null && U.GameRunning() && playProc == null)
            {
                if (!Box("A test is running. Close the Test Lab and stop it?\n\nIt is not counted, and it stays in the queue for next time.", "Leonida Test Lab", "Close and stop it")) { e.Cancel = true; return; }
            }
            // a shader warm-up going on: closing stops it too, when the person says so (an update's restart leaves it running)
            if (restarting) StopWarm();   // (an update's restart too: a warm-up never outlives its Test Lab)
            if (!restarting && warming != null && warmPid > 0)
            {
                if (!Box($"{U.Pretty(warming)[0]}'s shaders are being warmed up. Close the Test Lab and stop the warm-up?\n\nThe shaders made so far are kept: the next warm-up goes on from there.", "Leonida Test Lab", "Close and stop it", true)) { e.Cancel = true; return; }
                try { System.Diagnostics.Process.GetProcessById(warmPid).Kill(); } catch { }
            }
            Runner.Stop();
            // (tests Play set aside go back: the next start waits for the game itself, as for any game it did not start)
            if (playPaused) { foreach (var f in playMoved) { try { if (File.Exists(f)) File.Move(f, Data.FreePath(Lab.Queue, System.IO.Path.GetFileName(f))); } catch { } } playMoved.Clear(); playPaused = false; }
        }

        // ---------------- refresh ----------------
        class Row { public string Label, Mode, Build, Why, When, Pic, Method, Board, ToolSet = ""; public double Fps; public double? Low; public bool Ext, OffSpot; }
        // The leaderboards show one set of capture tools at a time (RunTools: "" = plain runs); Settings.txt BoardTools.
        static string BoardSet => Lab.Get("BoardTools", "");
        List<string> boardSets = new List<string>();
        List<Row> boardable = new List<Row>();   // (the runs that go on a leaderboard, of every series and set of tools)
        List<Row> cachedRows, repeatsOf; long rowsStamp = long.MinValue;   // (the runs as last read, and the results they were read from)

        // (the first refresh after start: how long each part took, in Results\Internal\startup-timing.txt, to find what is slow)
        int refreshes; System.Diagnostics.Stopwatch rsw;
        void Mark(string what) { if (refreshes <= 5 && rsw != null) try { File.AppendAllText(Lab.R("startup-timing.txt"), $"{DateTime.Now:HH:mm:ss.fff} refresh {refreshes} {what}: {rsw.ElapsedMilliseconds} ms\r\n"); } catch { } }
        DateTime lastEventsWrite;
        string[] cachedEvents = new string[0];
        void Refresh()
        {
            refreshes++; rsw = System.Diagnostics.Stopwatch.StartNew(); if (refreshes == 1) try { File.WriteAllText(Lab.R("startup-timing.txt"), $"first refresh {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:0} ms after the start\r\n"); } catch { }
            var qFiles = Lab.QueueFiles(Lab.Queue).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            var pFiles = Directory.Exists(Lab.Paused) ? Directory.GetFiles(Lab.Paused, "*.txt") : new string[0];
            isPaused = pFiles.Length > 0 && qFiles.Length == 0;
            bool needStart = Runner.NeedsAdmin && qFiles.Length > 0;
            TB("PauseText").Text = isPaused ? "Resume" : needStart ? "Start tests" : "Pause";
            ui["PauseText"].Visibility = isPaused || needStart ? Visibility.Visible : Visibility.Collapsed;
            ui["BtnPause"].ToolTip = isPaused ? "Resume the queue" : needStart ? "Start the waiting tests (Windows asks for its permission)" : "Pause the queue: the run going on finishes, the next does not start";
            TB("PauseIcon").Text = isPaused || needStart ? "" : "";
            runnerDown = !Runner.Running;

            var evPath = Lab.R("runner-events.txt");
            var changed = File.GetLastWriteTimeUtc(evPath);
            if (changed != lastEventsWrite)
            {
                cachedEvents = U.Tail(evPath, 400);
                lastEventsWrite = changed;
            }
            var ev = cachedEvents;
            var evBox = E<TextBox>("Events"); var evText = string.Join("\r\n", ev.Skip(Math.Max(0, ev.Length - 40)));
            if (evBox.Text != evText) { evBox.Text = evText; evBox.ScrollToEnd(); }
            string current = Runner.Current;
            if (current != null)
            {
                bool tool = Runner.CurrentBuild == "";
                TB("NowLabel").Text = tool ? "Maintenance" : current.StartsWith("add-") ? "Adding " + Runner.CurrentBuild : current; TB("NowWhy").Text = Runner.CurrentWhy;
                ui["NowBarBox"].Visibility = Visibility.Visible; ui["NowPills"].Visibility = tool ? Visibility.Collapsed : Visibility.Visible; TB("NowMode").Text = "Series " + Runner.CurrentMode; TB("NowBuild").Text = Runner.CurrentBuild;
                var phase = U.Read(Lab.R(current + "-status.txt")).Trim();
                TB("NowPhase").Text = phase;
                int pct = 0; var pm = Regex.Match(phase, @"\((\d+)%"); if (pm.Success) pct = int.Parse(pm.Groups[1].Value);
                var bar = ui["NowBar"]; var parent = bar.Parent as FrameworkElement; if (parent != null && parent.ActualWidth > 0) bar.Width = parent.ActualWidth * pct / 100;
            }
            else
            {
                TB("NowLabel").Text = "Nothing running";
                TB("NowWhy").Text = isPaused ? "The queue is paused. Press Resume to start the tests that are waiting." : needStart ? "Tests are waiting: press Start tests and allow Windows' prompt (measuring fps needs it; only the frame timer gets the rights)." : "Pick a build and press Benchmark.";
                TB("NowPhase").Text = ""; ui["NowBar"].Width = 0; ui["NowPills"].Visibility = Visibility.Collapsed; ui["NowBarBox"].Visibility = Visibility.Collapsed;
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
                catch { }
            }
            // Nothing running, queued or paused: the two top cards fold into one thin line.
            // (paused tests do not need the big cards either: the line says how many wait, with Resume beside it)
            // The status row only while something runs (a test, the queue, a game played); paused with nothing running: one line
            // with Resume; idle: nothing at all, and the view below moves up.
            bool busy = current != null || qFiles.Length > 0 || (playProc != null && !playProc.HasExited), pausedOnly = !busy && pFiles.Length > 0;
            ui["IdlePaused"].Visibility = ui["IdleResume"].Visibility = pausedOnly ? Visibility.Visible : Visibility.Collapsed;
            if (pFiles.Length > 0) TB("IdlePaused").Text = $"Paused · {pFiles.Length} test{(pFiles.Length == 1 ? "" : "s")} waiting";
            ui["IdleStrip"].Visibility = pausedOnly ? Visibility.Visible : Visibility.Collapsed; ui["NowCard"].Visibility = busy ? Visibility.Visible : Visibility.Collapsed; ui["NextCard"].Visibility = Visibility.Collapsed;

            var next = (qFiles.Length > 0 ? qFiles : pFiles).Select(f => { var l = U.Lines(f); var o = new NextRow { Name = l.Length > 0 ? l[0].Trim('﻿') : "", Why = l.Length > 1 ? Regex.Replace(l[1], "^WHY=", "") : "" }; if (o.Name.StartsWith("a-")) o.Name = "Maintenance"; return o; }).ToList();
            E<ItemsControl>("NextList").ItemsSource = next; ui["NextEmpty"].Visibility = next.Count == 0 ? Visibility.Visible : Visibility.Collapsed; TB("NextTitle").Text = isPaused ? $"PAUSED · {pFiles.Length} waiting" : qFiles.Length == 0 ? "UP NEXT" : $"UP NEXT · {qFiles.Length} queued (about {Math.Round(qFiles.Length * 3.0)} min)";

            Mark("queue and events"); FillBuildBox(); Mark("build list");
            // The results (leaderboards, recent): only read again when a file in Results\Internal changed.
            long stamp = 0; try { stamp = Directory.GetLastWriteTimeUtc(Lab.Results).Ticks ^ File.GetLastWriteTimeUtc(Lab.R("summary.csv")).Ticks ^ new FileInfo(Lab.R("summary.csv")).Length; } catch { }
            foreach (var nf in new[] { "notes.txt", "archived.txt", "baseline-label.txt", "visual.csv" }) { try { if (File.Exists(Lab.R(nf))) stamp ^= File.GetLastWriteTimeUtc(Lab.R(nf)).Ticks * 31; } catch { } }
            var chosenSet = BoardSet; long dataStamp = stamp; stamp ^= (long)chosenSet.GetHashCode() * 7919;   // (the board switched, here or by an agent's set_tool)
            // (never while a test runs; in a queue the next one starts at once, so the results are also read when another test has started)
            bool nextTest = current != null && testSeen != null && current != testSeen; testSeen = current;
            if (((current == null || nextTest) && stamp != resultsStamp) || resultsStamp == -1 || refChanged)
            {
            resultsStamp = stamp; refChanged = false;
            refKey = "";   // (the reference is gone: Compare and the fair A/B test do its job)
            // The runs are read again only when the results changed: switching leaderboards (deck spin / camera flight,
            // capture tools) or a note or archive changing reuses them, so a switch is instant.
            List<Row> rows;
            if (dataStamp == rowsStamp && cachedRows != null) rows = cachedRows;
            else
            {
            Data.ResetIndex();
            lock (readAsked) readAsked.Clear();   // (new results: runs not read in full before may be now)
            var vis = new Dictionary<string, string>(); foreach (var v in U.Csv(Lab.R("visual.csv"))) vis[v.Get("label")] = v.Get("verdict");
            rows = new List<Row>();
            foreach (var r in SavedResult.Ranked())
            {
                bool route = r.Method == "RouteBench";
                var boardName = !route ? r.Tools : !r.Tools.Contains(RunTools.GenFrames) ? Measurement.RouteBoard(r.Label, r.Tools) : null;
                bool external = r.Result.Contains("external:");
                bool offSpot = r.Result.Contains("deck was not recognised") || (external && !r.Result.Contains("from the deck") && Regex.IsMatch(r.Label, @"^xcl|-(warm|auto)$"));
                rows.Add(new Row { Label = r.Label, Board = boardName, ToolSet = r.Tools, Fps = r.Fps, Low = r.Low,
                    Method = r.Method, Mode = r.Mode, Build = r.Build, Why = r.Why, When = r.When, Ext = external, OffSpot = offSpot,
                    Pic = vis.TryGetValue(r.Label, out var pv) ? pv : null });
            }
            // A test's purpose (its WHY line): "Repeat of x" is read through to x's own purpose; no "claude-" in it.
            var whyOf = new Dictionary<string, string>(); foreach (var r0 in rows) if (!string.IsNullOrEmpty(r0.Why)) whyOf[r0.Label] = r0.Why;
            Func<string, string> purpose = w0 =>
            {
                var w = w0 ?? "";
                for (int hop = 0; hop < 4; hop++) { var mr = Regex.Match(w, @"^\s*Repeat of (\S+?)[.,;:]?\s*$", RegexOptions.IgnoreCase); if (!mr.Success || !whyOf.TryGetValue(mr.Groups[1].Value, out var w2)) break; w = w2; }
                return Regex.Replace(w, @"\bclaude-", "").Trim();
            };
            foreach (var r0 in rows) r0.Why = purpose(r0.Why);
            cachedRows = rows; rowsStamp = dataStamp;
            }
            runInfo = rows.GroupBy(r0 => r0.Label).ToDictionary(gr => gr.Key, gr => gr.Last()); runsRead = true;
            // (repeats named by hand, "name-a", "name-b": one setup where all they ran with is the same. Only names with such a
            //  letter are read for it.)
            if (rows != repeatsOf)
            {
                repeatsOf = rows; var kept = Data.ArchivedKept(); var hidden = new HashSet<string>(rows.Where(r => Data.ArchivedRun(r.Mode, r.Label, kept)).Select(r => r.Label)); var lettered = rows.Where(r => Regex.IsMatch(r.Label, @"-[a-z](-r\d+|-round\d+)?$")).ToList();
                Data.SetHandRepeats(Data.HandRepeats(lettered.GroupBy(r => Regex.Replace(r.Label, @"-[a-z](-r\d+|-round\d+)?$", "")).Where(g => g.Select(r => r.Label).Distinct().Count() > 1).SelectMany(g => g).Select(r =>
                {
                    var work = Measurement.ForRun(r.Label); var set = Setups.SettingsOf(new Setup { Labels = r.Label });
                    return new KeyValuePair<string, string>(r.Label, work == null || set.Count == 0 ? null : string.Join("|", new[] { r.Mode, r.Build, r.Board, r.ToolSet, r.Method, work }.Concat(set.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value))));
                }), hidden.Contains));
            }
            var ref0 = refKey == "" ? new List<Row>() : rows.Where(r => Data.GroupKey(r.Label) == refKey || (refKey.EndsWith("-r") && r.Label.StartsWith(refKey))).ToList();
            ref0 = ref0.Skip(Math.Max(0, ref0.Count - 4)).ToList(); double refMed0 = ref0.Count > 0 ? U.Median(ref0.Select(r => r.Fps)) : 0; string refMode0 = ref0.Count > 0 ? ref0[ref0.Count - 1].Mode : "";
            Mark("  runs"); var idx = Data.Index(); Mark("  picture index");
            // One leaderboard per set of capture tools (captures cost frames: only like with like); the chosen one is shown.
            boardable = rows.Where(r => r.Board != null && !r.OffSpot && !Regex.IsMatch(r.Label, @"-warm\d*$|prewarm|profile|nsys") && !Regex.IsMatch(r.Why, "first play|first start")).ToList();
            // (the camera flight leaderboard last looked at may have no run left: the flights from before 3.0.1 moved to "older runs", or its runs were removed)
            bool gone = IsFlightBoard(chosenSet) && chosenSet != NoFlights && !boardable.Any(r => r.Board == chosenSet);
            boardSets = boardable.Select(r => r.Board).Concat(new[] { "", gone ? NoFlights : chosenSet }).Distinct().OrderBy(x => x == "" ? "" : "~" + x).ToList();
            // (a camera flight queued from Run a test: its route's leaderboard once its first run is on it)
            var nextRoute = Lab.Get("BoardRouteNext", "");
            if (nextRoute != "" && FlightBoardFor(nextRoute) is string nb) { Lab.Set("BoardRouteNext", ""); if (nb != chosenSet) win.Dispatcher.BeginInvoke(new Action(() => ShowBoard(nb))); }
            else if (gone || (chosenSet == NoFlights && boardSets.Any(b => IsFlightBoard(b) && b != NoFlights))) win.Dispatcher.BeginInvoke(new Action(() => ShowKind(true)));
            foreach (var m0 in new[] { "S", "X" })
            {
                var sb0 = E<Button>("Set" + m0); if (sb0 == null) continue;
                // ("No tools", short: the Series S header is narrow)
                sb0.Content = (chosenSet == "" ? "No tools" : BoardShown(chosenSet)) + "  \u25BE"; sb0.Visibility = boardSets.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                sb0.Foreground = Brush(chosenSet == "" ? "#A39AB3" : "#FFB36B");
            }
            var board = boardable.Where(r => r.Board == chosenSet)
                .GroupBy(r => r.Mode + "|" + Data.GroupKey(r.Label))
                .Select(g =>
                {
                    var lows = g.Where(x => x.Low != null).Select(x => x.Low.Value).ToList(); var methods = g.Select(x => x.Method).Distinct().ToList(); var first = g.First();
                    return new { Why = g.Select(x => x.Why ?? "").LastOrDefault(x => x != "") ?? "", Low = lows.Count > 0 ? Data.OfRuns(lows) : (double?)null, Method = methods.Count == 1 ? methods[0] : "mixed timers", first.Mode, first.ToolSet, Key = Data.GroupKey(first.Label), first.Build, Med = Data.OfRuns(g.Select(x => x.Fps)), Sd = Data.Sd(g.Select(x => x.Fps)), Fpss = g.Select(x => x.Fps).ToList(), N = g.Count(), first.Ext, Labels = g.Select(x => x.Label).ToList() };
                }).ToList();
            Mark("  board groups");
            // Noise: how much a setup's own runs differ; the usual of all setups stands in for one with a single run.
            var notes = Data.Notes(); var arch = Data.Archived();
            var sds = board.Where(b => b.Sd != null).Select(b => b.Sd.Value).ToList(); typicalNoise = sds.Count >= 3 ? Math.Max(0.2, U.Median(sds)) : 0.5;
            Func<string, string, string> noteOf = (m0, k0) => notes.TryGetValue(m0 + "|" + k0, out var nn) ? nn : "";
            foreach (var m in new[] { "S", "X" })
            {
                var every = board.Where(b => b.Mode == m).OrderByDescending(b => b.Med).ToList();
                boardEvery[m] = every.Select(b => Tuple.Create(b.Build, b.Med)).ToList();
                // (only the newest version of each build is shown: an older one goes with the archived, kept, not deleted)
                var older = new HashSet<string>(every.Where(b => every.Any(o => BuildVersion.Newer(o.Build, b.Build))).Select(b => b.Key));
                int nArch = every.Count(b => arch.Contains(m + "|" + b.Key) || older.Contains(b.Key));
                var ab = E<Button>("Arch" + m); ab.Visibility = nArch > 0 ? Visibility.Visible : Visibility.Collapsed; ab.Content = showArchived ? "hide archived" : $"archived ({nArch})";
                var filter = filters[m];
                var list = every.Where(b => showArchived || !(arch.Contains(m + "|" + b.Key) || older.Contains(b.Key)))
                    .Where(b => filter == "" || (b.Key + " " + b.Build + " " + noteOf(m, b.Key)).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();   // (all of them: a build's average, its Play card and the agents' lists are made from these rows)
                double top = list.Count > 0 ? list[0].Med : 1, bl = list.Count > 0 ? list[list.Count - 1].Med : 0;
                int i = 0; var items = new List<BoardRow>();
                var allRuns = list.SelectMany(b => b.Fpss).ToList(); double axLo = allRuns.Count > 0 ? allRuns.Min() : 0, axHi = allRuns.Count > 0 ? allRuns.Max() : 1; if (axHi - axLo < 1) { axLo -= 0.5; axHi += 0.5; }
                Func<double, double> ax = v => 4 + 132 * (v - axLo) / (axHi - axLo);
                foreach (var b in list)
                {
                    i++;
                    var labs = b.Labels.Where(idx.ContainsKey).Reverse().ToList(); var note = noteOf(m, b.Key); bool isRef = b.Key == Regex.Replace(refKey, "-r$", ""); bool archived = arch.Contains(m + "|" + b.Key);
                    string plain = $"{b.Build} · {b.N} run{(b.N != 1 ? "s" : "")}{(b.Method != "PresentMon" ? " · " + b.Method : "")}";
                    var dots = Paint.Dots(b.Fpss.Select(v => new Point(ax(v), 9)), 3);
                    double gap = b.Med - refMed0; bool vsRef = refMed0 > 0 && m == refMode0 && !isRef;
                    items.Add(new BoardRow
                    {
                        Tools = b.ToolSet, Rank = i, SystemGlyph = SystemGlyph(SavedResult.SystemOfRuns(string.Join("|", b.Labels))), SystemTip = SystemTip(SavedResult.SystemOfRuns(string.Join("|", b.Labels))), RankColor = Brush(i == 1 ? "#FFD24A" : i == 2 ? "#D5D8E0" : i == 3 ? "#CD8A4B" : "#877D98"), Name = Shown(b.Key), Fps = U.F(b.Med, "0.0"),
                        RefVisible = isRef ? Visibility.Visible : Visibility.Collapsed, BarStar = new GridLength(Math.Max(0.02, b.Med / Math.Max(top, 0.1)), GridUnitType.Star), RestStar = new GridLength(Math.Max(0, 1 - b.Med / Math.Max(top, 0.1)), GridUnitType.Star), BarOpacity = i == 1 ? 0.22 : 0.16,
                        Detail = (archived ? "archived · " : "") + (note != "" ? note : b.Build + (b.Method != "PresentMon" ? " · " + b.Method : "")), RunsText = b.N + (b.N == 1 ? " run" : " runs"), Dots = dots, Tick = ax(b.Med) - 1, NoiseText = b.Sd != null ? "±" + U.F(b.Sd.Value, "0.0") : "–",
                        VsRef = vsRef ? (100 * gap / refMed0).ToString("+0;-0;0", U.Inv) + "%" : "", VsRefColor = Brush(Math.Abs(gap) < Math.Max(b.Sd ?? typicalNoise, typicalNoise) ? "#877D98" : gap > 0 ? "#4FD1C5" : "#FF8A8A"), DetailColor = Brush(note != "" ? "#B9A4DE" : "#A39AB3"), Note = note, Archived = archived, Dim = archived ? 0.45 : 1.0,
                        Tip = $"{b.Key}\n{plain}" + (b.Why != "" ? "\n" + b.Why : "") + (note != "" ? "\nNote: " + note : "") + (b.Sd != null ? $"\nIts runs differ by about ±{U.F(b.Sd.Value, "0.0")} fps" : "\nOne run: how much it varies is not known yet") + "\n\nClick: compare. Right-click: more.",
                        Samples = b.Fpss.ToArray(), Noise = b.Sd ?? typicalNoise, NoiseKnown = b.Sd != null, LowText = (b.Sd != null ? "±" + U.F(b.Sd.Value, "0.0") + " · " : "") + "low " + (b.Low != null ? U.F(b.Low.Value, "0.0") : "-"), Key = b.Key, Mode = m, Build = b.Build, Runs = b.N, Method = b.Method, Med = b.Med,
                        Low = b.Low != null ? U.F(b.Low.Value, "0.0") : "-", Labels = string.Join("|", b.Labels),
                        Bar = 3 + 43 * (b.Med - bl) / Math.Max(top - bl, 0.1), BarColor = i == 1 ? Grad("#FFA45C", "#FFC48A") : Grad("#5E4F8F", "#8E7BC4"),
                        Picture = string.Join("|", labs), PicVisible = labs.Count > 0 ? Visibility.Visible : Visibility.Hidden
                    });
                }
                // Only when something changed: refilling would remake the rows under the pointer.
                var sig = chosenSet + ";" + refKey + ";" + string.Join(";", items.Select(x => $"{x.Key}|{x.Fps}|{x.Low}|{x.Runs}|{x.Bar}|{x.Picture}|{x.Detail}|{x.LowText}|{x.Dim}|{x.VsRef}|{x.Tick}"));
                Mark("  board rows " + m); var lv = E<ItemsControl>(m == "S" ? "BoardS" : "BoardX");
                if (!(lv.Tag is string ts && ts == sig)) { lv.ItemsSource = items; lv.Tag = sig; remark = true; }
            }
            // Recent tests: runs of one setup made in a row are one line.
            var groups = new List<List<Row>>();
            foreach (var r in rows.Skip(Math.Max(0, rows.Count - 120)))
            {
                if (groups.Count > 0 && groups[groups.Count - 1][0].Mode == r.Mode && groups[groups.Count - 1][0].Board == r.Board && Data.GroupKey(groups[groups.Count - 1][0].Label) == Data.GroupKey(r.Label)) groups[groups.Count - 1].Add(r);
                else groups.Add(new List<Row> { r });
            }
            var recent = groups.Skip(Math.Max(0, groups.Count - 30)).Select(g =>
            {
                var r = g[g.Count - 1]; double fps = Data.OfRuns(g.Select(x => x.Fps)); var withPic = g.Select(x => x.Label).Where(idx.ContainsKey).Reverse().ToList();
                return new RecentRow
                {
                    Name = Shown(g.Count > 1 ? Data.GroupKey(r.Label) : r.Label), Detail = $"{r.When} · {r.Build}" + (g.Count > 1 ? $" · {g.Count} runs" : "") + (r.ToolSet != "" ? " · " + r.ToolSet : "") + (g.All(x => x.OffSpot) ? " · not at the benchmark spot" : ""), Mode = r.Mode, Fps = U.F(fps, "0.0"), Pic = "-", Why = string.IsNullOrEmpty(r.Why) ? null : r.Why, Dim = g.All(x => x.OffSpot) || Regex.IsMatch(r.Label, @"-warm\d*$|prewarm") ? 0.5 : 1, ModeText = "Series " + r.Mode, ModeTip = "Run on Series " + r.Mode + " settings",
                    Range = g.Count > 1 ? U.F(g.Min(x => x.Fps), "0.0") + " – " + U.F(g.Max(x => x.Fps), "0.0") : "", RangeVisible = g.Count > 1 ? Visibility.Visible : Visibility.Collapsed,
                    ModeBg = Brush(r.Mode == "S" ? "#2A2238" : "#15292B"), ModeFg = Brush(r.Mode == "S" ? "#C6A7FF" : "#4FD1C5"),
                    Delta = refMed0 > 0 && r.Mode == refMode0 ? (fps - refMed0).ToString("+0.0;-0.0;0.0", U.Inv) : "",
                    DeltaColor = Brush(Math.Abs(fps - refMed0) < typicalNoise ? "#877D98" : fps > refMed0 ? "#4FD1C5" : "#FF8A8A"),
Labels = string.Join("|", g.Select(x => x.Label)),
                                        Picture = string.Join("|", withPic), PicVisible = withPic.Count > 0 ? Visibility.Visible : Visibility.Hidden
                };
            }).Reverse().ToList();
            E<ItemsControl>("Recent").ItemsSource = recent; Mark("  recent");
            if (remark)
            {
                // New results: A and B in Compare follow their setups.
                remark = false; bool moved = false;
                for (int ci = 0; ci < 2; ci++)
                {
                    if (cmp[ci] == null) continue; var nw = AllRows().FirstOrDefault(x => Same(x, cmp[ci]));
                    if (nw != null && !ReferenceEquals(nw, cmp[ci])) { moved |= nw.Labels != cmp[ci].Labels || nw.Fps != cmp[ci].Fps || nw.Note != cmp[ci].Note; cmp[ci] = nw; }
                }
                if (cmpC != null) { var nc = AllRows().FirstOrDefault(x => Same(x, cmpC)); if (nc != null && !ReferenceEquals(nc, cmpC)) { cmpC = nc; benchSig = null; } }   // (C follows its setup too)
                MarkSlots(); if (moved) ShowCompare();
            }

            // The reference: the setup picked with a right-click on a leaderboard (median of its last 4 runs).
            refKey = "";
            var refs = refKey == "" ? new List<double>() : rows.Where(r => Data.GroupKey(r.Label) == refKey || (refKey.EndsWith("-r") && r.Label.StartsWith(refKey))).Select(r => r.Fps).ToList();
            refs = refs.Skip(Math.Max(0, refs.Count - 4)).ToList();
            /* (the best build is shown instead: ShowBest) */
            TB("RefInfo").Text = refs.Count > 0 ? $"{Regex.Replace(refKey, "-r$", "")}\nmedian of its last {refs.Count} run{(refs.Count != 1 ? "s" : "")}" : "Right-click a build on a leaderboard to set it.";
            measured = rows.Count;
            }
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
            else hi.Text = needStart ? "tests waiting · press Start tests" : runnerDown && qFiles.Length > 0 ? "the test runner is not running" : $"{measured} runs{(isPaused ? " · paused" : "")}";
            hi.ToolTip = $"{measured} measured runs." + (storage != "" ? " Results take " + storage + "." : "") + (storageTip == "" ? "" : "\n\n" + storageTip);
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
        bool headFitQueued; double headWordW, headRightPlay, headRightBench;
        void FitHeader()
        {
            if (headFitQueued) return; headFitQueued = true;
            win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                headFitQueued = false;
                var bar = (Panel)win.FindName("HeadBar"); var left = (Panel)win.FindName("HeadLeft"); var search = (FrameworkElement)win.FindName("HeadSearchBox"); var word = (FrameworkElement)win.FindName("HeadWord");
                if (bar.ActualWidth <= 0 || !left.IsVisible) return;
                // Read from the last layout (the right part is docked first and gets what it asks: these are its real needs).
                const double searchFull = 170, searchMin = 110;
                double right = 0; foreach (UIElement c in bar.Children) if (!ReferenceEquals(c, left)) right += c.DesiredSize.Width;
                double rightFull = right + (searchFull - search.Width);   // (the right part with the full search box)
                if (playMode) headRightPlay = rightFull; else headRightBench = rightFull;
                bool wordOn = word.Visibility == Visibility.Visible; if (wordOn && word.DesiredSize.Width > 0) headWordW = word.DesiredSize.Width;
                double leftNeed = left.Margin.Left + left.Margin.Right; foreach (UIElement c in left.Children) leftNeed += c.DesiredSize.Width;
                double leftFull = leftNeed + (wordOn ? 0 : headWordW), leftBare = leftFull - headWordW;
                double room = bar.ActualWidth - rightFull;
                bool showWord = leftFull + (wordOn ? 0 : 6) <= room;   // (6 px to spare to bring the name back)
                double width = Math.Max(searchMin, Math.Min(searchFull, Math.Floor(searchFull - ((showWord ? leftFull : leftBare) - room))));
                if (wordOn != showWord) word.Visibility = showWord ? Visibility.Visible : Visibility.Collapsed;
                if (search.Width != width) search.Width = width;
                // the window no narrower than the title bar at its smallest, in either mode (name gone, search box at its narrowest)
                double minW = Math.Max(980, Math.Ceiling(win.ActualWidth - bar.ActualWidth + Math.Max(headRightPlay, headRightBench) - (searchFull - searchMin) + leftBare));
                if (win.MinWidth != minW) win.MinWidth = minW;
            }));
        }

        // ---------------- buttons and menus ----------------
        void Wire()
        {
            E<Button>("IdleResume").Click += (s, e) => E<Button>("BtnPause").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            E<Button>("BtnPause").Click += (s, e) =>
            {
                if (isPaused) MoveAll(Lab.Paused, Lab.Queue);
                else if (Runner.NeedsAdmin) { EnsureRunner(true); return; }
                else MoveAll(Lab.Queue, Lab.Paused);
                SafeRefresh(); EnsureRunner(false);
            };
            E<Button>("BtnSkip").Click += (s, e) =>
            {
                // (Skip ends a test's game only: a game started with Play is the person's, closed from the game itself)
                if (Runner.Current == null) { Box(playProc != null ? "No test is running. The game started with Play is closed from the game itself." : "Nothing is running.", "Skip run"); return; }
                if (Box("Close the game of the current run? It is recorded as skipped and the next test starts.", "Skip run", "Skip it")) Skip();
            };
            E<Button>("BtnFolder").Click += (s, e) => { var m = E<Button>("BtnFolder").ContextMenu; m.PlacementTarget = ui["BtnFolder"]; m.Placement = PlacementMode.Bottom; Shell.OpenMenu(m); };
            menuOpen.Click += (s, e) => { Directory.CreateDirectory(Lab.Export); Os.Desktop.OpenFolder(Lab.Export); };
            menuReport.Click += (s, e) => { var rep = System.IO.Path.Combine(Lab.Export, "Report.md"); if (File.Exists(rep)) Os.Desktop.OpenText(rep); else Msg("No report yet: it is written after the first run.", "Report"); };
            menuCopy.Click += (s, e) => CopyReport();
            E<Button>("WinMin").Click += (s, e) => win.WindowState = WindowState.Minimized;
            E<Button>("WinMax").Click += (s, e) => win.WindowState = win.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            E<Button>("WinClose").Click += (s, e) => win.Close();
            // (no title bar of Windows' own: kept off the taskbar when maximized)
            win.MaxHeight = SystemParameters.MaximizedPrimaryScreenHeight; win.MaxWidth = SystemParameters.MaximizedPrimaryScreenWidth;
            win.StateChanged += (s, e) =>
            {
                ((FrameworkElement)win.Content).Margin = new Thickness(win.WindowState == WindowState.Maximized ? 10 + Shell.PastScreen(win) : 10);
                E<Button>("WinMax").Content = win.WindowState == WindowState.Maximized ? "" : "";
            };
            // (a window that opens maximized gets no StateChanged: the same step-in at start)
            win.Loaded += (s, e) => { if (win.WindowState == WindowState.Maximized) ((FrameworkElement)win.Content).Margin = new Thickness(10 + Shell.PastScreen(win)); };
            RoutedEventHandler openPic = (s, e) =>
            {
                DependencyObject d = e.OriginalSource as DependencyObject;
                while (d != null && !(d is Button)) d = VisualTreeHelper.GetParent(d);
                var btn = d as Button; if (btn?.Tag == null) return;
                win.Cursor = Cursors.Wait;
                try { foreach (var l in btn.Tag.ToString().Split('|')) { var p = Data.Picture(l); if (p != "" && File.Exists(p)) { win.Cursor = null; ShowPicture(p, l); return; } } }
                finally { win.Cursor = null; }
            };
            foreach (var n in new[] { "BoardS", "BoardX", "Recent" }) ui[n].AddHandler(ButtonBase.ClickEvent, openPic);
            WireCompare();
            E<ComboBox>("BuildBox").SelectionChanged += (s, e) => { if (E<ComboBox>("BuildBox").SelectedItem is KnownBuild k) { try { U.Write(Lab.R("selected-build.txt"), k.Dir); } catch { } } };
            E<Button>("BtnPlay").Click += (s, e) =>
            {
                var k = E<ComboBox>("BuildBox").SelectedItem as KnownBuild;
                if (k == null) { Msg("No build yet: benchmark one first (the Test Lab learns how it is started).", "Play"); return; }
                if (playProc != null && !playProc.HasExited && Environment.TickCount64 - playAt < 5000) return;   // (a double click: it is starting)
                if (U.GameRunning()) { Msg("The game is already running (a benchmark run, or a game you started). Wait for the run to finish, or Skip it, then press Play.", "Play"); return; }
                try { StartPlay(k, E<RadioButton>("PlayS").IsChecked == true ? "series-s" : "series-x"); SafeRefresh(); }
                catch (Exception ex) { Msg($"Could not start {k.Name}: {ex.Message}", "Play"); }
            };
            E<Button>("BtnNewBuild").Click += (s, e) => AddBuildDialog();
            menu0().Items.OfType<MenuItem>().Last().Click += (s, e) => CleanupDialog();   // (Free up space: in the Results menu)
            // One leaderboard at a time: the X/S switch in the title bar picks it (and the series Play starts).
            E<RadioButton>("PlayX").Checked += (s, e) => ShowSeries(); E<RadioButton>("PlayS").Checked += (s, e) => ShowSeries();
            E<Button>("FlipX").Click += (s, e) => E<RadioButton>("PlayS").IsChecked = true; E<Button>("FlipS").Click += (s, e) => E<RadioButton>("PlayX").IsChecked = true;
            E<ComboBox>("BuildBox").SelectionChanged += (s, e) => ShowBest();
            WireHome(); ShowSeries();
            E<Button>("BtnSettings").Click += (s, e) => SettingsDialog(); UpdateLater();
            E<Button>("BtnAdd").Click += (s, e) => BenchmarkDialog();
            // the header's search filters the leaderboard (the board's own box shows the same text)
            var headTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };   // (filtered once typing pauses)
            headTimer.Tick += (s, e) => { headTimer.Stop(); var q = E<TextBox>("HeadSearch").Text; if (playMode) { cardsSig = null; SafeRefresh(); return; }   /* (in Play the search filters only the cards: the boards, which the big panel reads, stay whole) */ foreach (var m in new[] { "S", "X" }) if (E<TextBox>("Search" + m).Text != q) E<TextBox>("Search" + m).Text = q; };
            E<TextBox>("HeadSearch").TextChanged += (s, e) => { ui["HeadSearchHint"].Visibility = E<TextBox>("HeadSearch").Text == "" ? Visibility.Visible : Visibility.Collapsed; headTimer.Stop(); headTimer.Start(); };
            E<TextBox>("HeadSearch").KeyDown += (s, e) => { if (e.Key == Key.Escape) E<TextBox>("HeadSearch").Text = ""; };
            // narrow window: the left part of the title bar gives way (FitHeader); the runs counter, Update and the window
            // buttons sit on the right and keep their room. Fitted again when the window or the right part changes size.
            win.SizeChanged += (s, e) => FitHeader();
            ((FrameworkElement)win.FindName("HeadRight")).SizeChanged += (s, e) => FitHeader();   // (the runs counter's text; not the left part, which this changes)
            ui["BenchBar"].IsVisibleChanged += (s, e) => FitHeader();
            FitHeader();
            E<TabControl>("Tabs").SelectionChanged += (s, e) => { if (e.OriginalSource == s) FitCompare(); }; FitCompare(); WireSplitters();
            // Analysis (advanced mode): the build marked A, else the newest test.
            E<Button>("BtnAnalysis").Click += (s, e) =>
            {
                // The build or test clicked last (on a leaderboard or in Recent tests); else A; else the newest test.
                bool run = true; string last = (lastPicked ?? "").Split('|').Last(); if (last != "") run = lastPickedRun;
                if (last == "" && cmp[0] != null) { last = cmp[0].Labels.Split('|').Last(); run = false; }
                if (last == "") last = ((E<ItemsControl>("Recent").ItemsSource as List<RecentRow>)?.FirstOrDefault()?.Labels ?? "").Split('|').Last();
                if (string.IsNullOrEmpty(last)) { Msg("No test yet: benchmark a build first.", "Analysis"); return; }
                ShowAnalysis(Report.BuildName(last), run ? Report.RunName(last) : null);
            };
            E<TabControl>("Tabs").SelectionChanged += (s, e) => { if (e.OriginalSource == ui["Tabs"]) ui["CmpBtns"].Visibility = E<TabControl>("Tabs").SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed; if (E<TabControl>("Tabs").SelectedIndex == 1) FillDiffs(); if (e.OriginalSource == ui["Tabs"] && ((E<TabControl>("Tabs").SelectedItem as TabItem)?.Header as string) == "COMMUNITY") ShowCommunity(); };
            foreach (var m in new[] { "S", "X" })
            {
                var box = E<TextBox>("Search" + m);
                box.TextChanged += (s, e) =>
                {
                    filters[m] = box.Text.Trim(); ui["SearchHint" + m].Visibility = filters[m] == "" ? Visibility.Visible : Visibility.Collapsed;
                    refChanged = true; SafeRefresh();
                };
                box.KeyDown += (s, e) => { if (e.Key == Key.Escape) box.Text = ""; };
                E<Button>("Arch" + m).Click += (s, e) => { showArchived = !showArchived; refChanged = true; SafeRefresh(); };
                // The leaderboard's set of capture tools: a short menu of the sets that have runs.
                var setBtn = E<Button>("Set" + m);
                setBtn.Click += (s, e) =>
                {
                    var menu = new ContextMenu { PlacementTarget = setBtn, Placement = PlacementMode.Bottom };
                    foreach (var ts in boardSets)
                    {
                        var mi = new MenuItem { Header = BoardShown(ts), IsCheckable = true, IsChecked = ts == BoardSet };
                        mi.Click += (s2, e2) => ShowBoard(ts); menu.Items.Add(mi);
                    }
                    Shell.OpenMenu(menu);
                };
            }
        }

        void Skip() => Runner.Skip();

        // (Windows refuses while another program has the clipboard open)
        bool Copied(string text)
        {
            try { Clipboard.SetText(text); return true; }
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
                var items = (E<ItemsControl>("Board" + m).ItemsSource as IEnumerable<BoardRow>)?.ToList(); if (items == null || items.Count == 0) continue;
                t.AppendLine(); t.AppendLine($"**Series {m}**"); t.AppendLine("| # | Setup | Build | Fps | 1% low | Runs | Timed with |"); t.AppendLine("|---|---|---|---|---|---|---|");
                foreach (var r in items.Take(12)) t.AppendLine($"| {r.Rank} | {r.Key} | {r.Build} | {r.Fps} | {r.Low} | {r.Runs} | {r.Method} |");
            }
            if (Copied(t.ToString())) Msg("Copied: the leaderboards and this PC's details, ready to paste.", "Copy results");
        }

        void SysInfo()
        {
            string folders = $"\n\nGame folder: {Lab.GameDir}\nBuilds: {Lab.Builds}\nResults: {Lab.Results}\nTools: {Lab.Tools}";
            TB("SysInfo").Text = "Reading this PC's details..." + folders;
            // (Windows takes a second or two to answer: read in the background.)
            System.Threading.Tasks.Task.Run(() =>
            {
                try { var h = Os.Pc.Hardware(); sysText = $"CPU: {h.Get("cpu")}\nGPU: {h.Get("gpu")} (driver {h.Get("gpu_driver")})\nRAM: {h.Get("ram_gb")} GB\nOS: {Words.SystemOf(h)}"; }
                catch (Exception e) { sysText = "Could not read this PC's details: " + e.Message; }
                try { win.Dispatcher.BeginInvoke(new Action(() => TB("SysInfo").Text = sysText + folders)); } catch { }
            });
        }

        // ---------------- builds, Play ----------------
        ContextMenu menu0() => E<Button>("BtnFolder").ContextMenu;
        // A setup's name as shown: without the "claude-" every agent-queued run starts with (files and tools keep the full name).
        static string Shown(string key) => Regex.Replace(key ?? "", "^claude-", "");
        // A name people can read: the build, with the test's short name after it when that adds something.
        static string Nice(BoardRow r) => string.IsNullOrEmpty(r.Build) || r.Build == r.Name ? r.Name : U.PrettyFull(r.Build) + " (" + r.Name + ")";
        string Series => E<RadioButton>("PlayS")?.IsChecked == true ? "S" : "X";
        // The best build: the top of the leaderboard shown, in the thin line when idle and beside the run going on;
        // with the build picked in the BUILD menu against it.
        void ShowBest()
        {
            try
            {
                var m = Series; var rows = (E<ItemsControl>("Board" + m).ItemsSource as List<BoardRow>) ?? new List<BoardRow>();
                var best = rows.Where(r => !r.Archived).OrderByDescending(r => r.Med).FirstOrDefault();
                HomeExtras(rows, best, m);
            }
            catch (Exception ex) { DrawError("the page", ex); }
        }

        List<KnownBuild> allBuilds;   // (every build the menu knows, also the folders it shows as one)
        string buildsStamp; DateTime buildsAt;
        void FillBuildBox()
        {
            var box = E<ComboBox>("BuildBox");
            // (read again only when a build folder, what is known of a build or the results changed, another test started, or every 5 min: reading
            // every build takes about a second, and the window stood still that long every 3 s)
            var bst = ""; try { bst = Directory.GetLastWriteTimeUtc(Lab.Builds).Ticks + "|" + Directory.GetLastWriteTimeUtc(Lab.R("launchers")).Ticks + "|" + resultsStamp + "|" + testSeen; } catch { }
            if (box.ItemsSource != null && bst == buildsStamp && (DateTime.Now - buildsAt).TotalMinutes < 5) return;
            buildsStamp = bst; buildsAt = DateTime.Now;
            // One line per build: source trees left out, folders with the same clean name as one (the one with results, else a
            // launcher); by name, the newest version of a build first (KnownBuild.ByName).
            allBuilds = Data.KnownBuilds(); BuildSettings.Notice(allBuilds);   // (a build that is new here, or updated, has its settings read)
            var fps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in BoardRows().Where(r => !r.Archived && r.Build != null)) if (!fps.TryGetValue(r.Build, out var v) || r.Med > v) fps[r.Build] = r.Med;
            double best(KnownBuild b) => fps.TryGetValue(b.Name, out var v) ? v : fps.TryGetValue(U.BuildName(b.Dir) ?? "", out var w) ? w : 0;
            var builds = allBuilds.Where(b => !b.Source).GroupBy(b => U.PrettyFull(b.Name), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(best).ThenBy(b => (b.Info ?? "").StartsWith("not benchmarked") ? 1 : 0).First()).ToList();
            foreach (var b in builds) b.New = best(b) <= 0;
            builds = KnownBuild.ByName(builds); var fastest = builds.OrderByDescending(best).FirstOrDefault();   // (picked until the person picks one)
            var sig = string.Join(";", builds.Select(b => b.Name + "|" + b.Dir + "|" + best(b)));
            int added = selectWhenAdded == null ? -1 : builds.FindIndex(b => b.Name == selectWhenAdded); if (added >= 0) selectWhenAdded = null;
            if (box.Tag is string ts && ts == sig) { if (added >= 0) box.SelectedIndex = added; return; }   // (added again: it was in the list already)
            var had = box.SelectedItem as KnownBuild; var want = had != null ? had.Dir : U.First(Lab.R("selected-build.txt"));
            box.ItemsSource = builds; box.Tag = sig;
            int i = added >= 0 ? added : had == null ? -1 : builds.FindIndex(b => b.Dir == want && b.Name == had.Name);   // (a preset has the folder of its build)
            if (i < 0) i = builds.FindIndex(b => b.Dir == want);
            box.SelectedIndex = i >= 0 ? i : builds.IndexOf(fastest);
            ui["BtnPlay"].IsEnabled = builds.Count > 0;
        }

        long playAt;   // (when Play last started a game: Environment.TickCount64)
        string runtimesFor;   // (the build whose runtimes are being downloaded before it starts)
        // Play: the picked build as its own launcher starts it; the player's controller, keyboard and
        // save (My save). Benchmarks wait while it is open.
        void StartPlay(KnownBuild k, string mode)
        {
            if (Runner.Cleaning) { Msg("Wait for Free up space to finish.", "Play"); return; }
            if (playProc != null && !playProc.HasExited) return;   // (one Play at a time: a second press while the first starts does nothing)
            if (warming != null) { Toast("Not now", $"{U.Pretty(warming)[0]}'s shaders are being warmed up: play when that is done, or stop it", Txt2C, null); return; }   // (also while it still downloads: else the game and the warm-up started together)
            if (runtimesFor != null && (runtimesFor == k.Name || Runtimes.Missing(k.Exe))) { Toast("Still downloading runtimes", $"{runtimesFor} starts when they are there.", Txt2C, null); return; }
            if (Runtimes.Missing(k.Exe))
            {
                runtimesFor = k.Name;
                var rtLog = Lab.R(System.IO.Path.Combine("play", k.Name + "-runtimes.log"));
                Toast("Downloading runtimes before Play…", Runtimes.ComponentsFor(Os.Cards.Main()), Txt2C, null);
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    string err; try { err = Runtimes.Ensure(k.Exe, rtLog); } catch (Exception ex) { err = ex.Message; }
                    win.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        runtimesFor = null;
                        if (err != null) Toast("Runtime download failed", err.Length > 90 ? err.Substring(0, 90) + "…" : err, BadC, () => ShowLabText("Runtimes log", () => U.Read(rtLog)));
                        if (err != null && Runtimes.Missing(k.Exe)) return;   // (without its upscaler alone the game still starts; downloaded and "missing" again: Get runtimes was pressed since, and StartPlay waits for that)
                        if (U.GameRunning()) { Toast("Runtimes downloaded", $"The game is running (a test, or one you started), so {k.Name} was not started. Press Play when it is closed.", WarnC, null); return; }
                        try { StartPlay(k, mode); SafeRefresh(); } catch (Exception ex) { Msg($"Could not start {k.Name}: {ex.Message}", "Play"); }
                    }));
                });
                return;
            }
            if (Os.Processes.Lacks(k.Exe) is string lacks) { Box($"{k.Name} cannot start on this PC: {lacks}.", "Play"); return; }
            Runner.ClearInputStubs();
            var mySave = Lab.MySave;
            if (!Directory.Exists(mySave))
            {
                // (copied beside it and then given its name: a copy cut off, by a full disk or a closed Lab, is never taken for a save)
                var bench = Lab.BenchSave; var part = mySave + ".part";
                if (Directory.Exists(part)) Directory.Delete(part, true);
                Directory.CreateDirectory(part); if (Directory.Exists(bench)) U.CopyDir(bench, part);
                Directory.Move(part, mySave);
            }
            var eng = Engine.OfExe(k.Exe) ?? Engine.Victory;
            if (!eng.GameOk) { Box("This build is " + eng.Shown + ": " + eng.Missing + ".", "Play"); return; }
            // One --console only, as in the runner: VIctory stops at once when given two, and a `victory play` build's saved
            // launch already has one (--console series-x). Play's own (the X/S picked in the window) wins.
            var savedArgs = string.Join(" ", Runner.DropConsole(k.Args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)));
            var psi = new ProcessStartInfo(k.Exe, eng == Engine.Victory ? $"run \"{System.IO.Path.Combine(Lab.GameDir, "game_scarlett_master.exe")}\" --console {mode} --execute {savedArgs}".Trim() : eng.Args(null, Runner.DropConsole(k.Args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)).Concat(eng.Console ? new[] { "--console", mode } : new string[0]).ToList()))
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = k.Dir };
            foreach (var key in psi.EnvironmentVariables.Keys.Cast<string>().Where(x => x.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)).ToList()) psi.EnvironmentVariables.Remove(key);
            foreach (var l in k.Settings) { var kv = l.Split(new[] { '=' }, 2); if (kv.Length == 2 && (kv[0].StartsWith("VICTORY_") || kv[0].StartsWith(eng.Env))) psi.EnvironmentVariables[kv[0]] = kv[1]; }
            // For Larp/Popstar builds with an options.ini beside the build folder, apply its defaults when not already set by a preset.
            if (eng.Env == "LARP_")
            {
                var optFile = new[] { System.IO.Path.Combine(k.Dir, "options.ini"), System.IO.Path.Combine(System.IO.Path.GetDirectoryName(k.Exe) ?? k.Dir, "..", "options.ini") }.FirstOrDefault(File.Exists);
                if (optFile != null)
                {
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["frame_rate"] = "LARP_FRAME_RATE", ["upscaler"] = "LARP_UPSCALER", ["resolution"] = "LARP_RESOLUTION",
                        ["rr_model"] = "LARP_RR_MODEL", ["stream_budget"] = "LARP_STREAM_BUDGET", ["upscaler_scale"] = "LARP_UPSCALER_SCALE",
                    };
                    foreach (var raw in U.Lines(optFile))
                    {
                        var line = raw.Split(';')[0].Split('#')[0].Trim();
                        var kv = line.Split(new[] { '=' }, 2);
                        if (kv.Length == 2 && map.TryGetValue(kv[0].Trim(), out var envKey))
                        {
                            var val = kv[1].Trim();
                            if (val != "" && !val.Equals("default", StringComparison.OrdinalIgnoreCase) && !psi.EnvironmentVariables.ContainsKey(envKey))
                                psi.EnvironmentVariables[envKey] = val;
                        }
                    }
                }
            }
            // the player's own play settings for this build (Play mode's PLAY SETTINGS; empty value: not passed)
            foreach (var kv in PlayOverrides(k.Name)) { if (!(kv.Key.StartsWith("VICTORY_") || kv.Key.StartsWith(eng.Env))) continue; if (kv.Value == "") psi.EnvironmentVariables.Remove(kv.Key); else psi.EnvironmentVariables[kv.Key] = kv.Value; }
            // (where the build's downloaded DLSS, FSR, XeSS and Streamline files are, as its own launcher tells the game)
            foreach (var kv in Runtimes.Folders(k.Exe, eng.Env)) if (!psi.EnvironmentVariables.ContainsKey(kv.Key)) psi.EnvironmentVariables[kv.Key] = kv.Value;
            // The save folder under the build's own prefix too (bandaid and the other packs read LARP_DATA_DIR, not
            // VICTORY_DATA_DIR). A DATA_DIR from the build's play settings wins (e.g. a copy of the test save).
            var ownDir = eng.Env + "DATA_DIR";
            string playDir = null; foreach (var kv in PlayOverrides(k.Name)) if (kv.Key == ownDir && kv.Value != "") playDir = kv.Value;
            if (playDir == null) playDir = mySave;
            psi.EnvironmentVariables["VICTORY_DATA_DIR"] = playDir; psi.EnvironmentVariables[ownDir] = playDir;
            // The game's own settings that Play sets (INI:<key>, e.g. motion blur): written into the game's settings file in that save.
            // A key Play wrote before and no longer sets goes back to the game's default.
            try
            {
                var gameIni = System.IO.Path.Combine(playDir, "7952987A", "settings.ini"); var over = PlayOverrides(k.Name); var spec = new List<string>();
                foreach (var key in over.Keys.Where(x => x.StartsWith("INI:", StringComparison.OrdinalIgnoreCase)).Concat(Lab.Get("PlayIniKeys." + k.Name, "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
                {
                    var v = over.TryGetValue(key, out var ov) ? ov : ""; v = Regex.IsMatch(v, "^(1|on|true|yes)$", RegexOptions.IgnoreCase) ? "on" : Regex.IsMatch(v, "^(0|off|false|no)$", RegexOptions.IgnoreCase) ? "off" : v == "" ? "default" : v;
                    spec.Add(key.Substring(4).ToLowerInvariant() + " = " + v);
                }
                if (spec.Count > 0) Ini.Set(gameIni, string.Join("; ", spec), null);
                Lab.Set("PlayIniKeys." + k.Name, string.Join(",", over.Keys.Where(x => x.StartsWith("INI:", StringComparison.OrdinalIgnoreCase))));
            }
            catch { }
            // (the cog's "Skip the intro videos")
            if (Lab.Get("SkipIntros", "0") == "1")
            {
                // A build with its own switch for it skips the videos itself; one without gets Enter pressed
                // through them (every 2 s for the first 40 s), as the benchmarks do.
                if (ExeWords.Has(k.Exe, "VICTORY_SKIP_BINK", true)) psi.EnvironmentVariables["VICTORY_SKIP_BINK"] = "1";
                else if (!psi.EnvironmentVariables.ContainsKey("VICTORY_KEYS")) psi.EnvironmentVariables["VICTORY_KEYS"] = string.Join(",", Enumerable.Range(2, 19).Select(i => $"{i * 2}:Enter"));
            }
            // (HOME=user, from a preset: the player's own victory folder, where a launcher release keeps its warmed shaders)
            string playCache = null; if (!k.Settings.Any(l => l.Trim().Equals("HOME=user", StringComparison.OrdinalIgnoreCase))) { var cache = playCache = eng.CacheDir(k.Folder == null ? k.Name : Engine.CacheName(k.Dir)); psi.EnvironmentVariables["LOCALAPPDATA"] = cache; }
            // (a fork that renamed its settings, LARP_ or VCRR_: every VICTORY_ setting is passed under its own name too, as
            //  the runner does: the key presses through the intro videos, the intro skip)
            if (eng.VictoryKin) foreach (var key in psi.EnvironmentVariables.Keys.Cast<string>().Where(x => x.StartsWith("VICTORY_")).ToList()) { var k2 = eng.Env + key.Substring(8); if (!psi.EnvironmentVariables.ContainsKey(k2)) psi.EnvironmentVariables[k2] = psi.EnvironmentVariables[key]; }
            if (eng.Save != "" && psi.EnvironmentVariables.ContainsKey("VICTORY_DATA_DIR") && SaveLayout.Make(eng, k.Exe, psi.EnvironmentVariables["VICTORY_DATA_DIR"]) is string noSave)
            { Box($"Your save could not be given to {k.Name}, which keeps saves in its own layout: {noSave}", "Play"); return; }
            if (eng.Save != "" && psi.EnvironmentVariables.ContainsKey("VICTORY_DATA_DIR")) psi.EnvironmentVariables[eng.Save] = psi.EnvironmentVariables["VICTORY_DATA_DIR"];   // (the save picked for Play, under the name this kind of build knows)
            foreach (var d in eng.Defaults) { var dv = d.Split(new[] { '=' }, 2); if (!psi.EnvironmentVariables.ContainsKey(dv[0])) psi.EnvironmentVariables[dv[0]] = dv[1]; }
            string fill = null; foreach (var (name, value, screen) in eng.PlaySettings(Engine.MainScreen)) if (!psi.EnvironmentVariables.ContainsKey(name)) { psi.EnvironmentVariables[name] = value; fill = screen ?? fill; } else if (screen != null) fill = Engine.ScreenNamed(psi.EnvironmentVariables[name]);   // (full screen on the main screen, where the build does not do that itself)
            foreach (var key in Engine.OwnPanelSwitches(psi.FileName)) psi.EnvironmentVariables[key] = "0";   // (only the Lab's overlay: Engine.OwnPanels)
            // Picture shape (PictureShape.cs): 4:3 or wider through the build's built-in ultrawide add-on
            string shapeNote = null; try { shapeNote = ApplyShape(k, eng, psi, PlayOverrides(k.Name)); } catch (Exception ex) { shapeNote = "Picture shape: not applied (" + ex.Message + ")"; }
            // The game's own log is kept (Results\Internal\play\<build>-<time>.log, the last 5 of each build; PlayRecord), with how it ended, so a
            // crash while playing can be explained afterwards. Agents read it with get_play_log.
            string logFile = null; System.IO.StreamWriter log = null; var started = DateTime.Now; var clock = Stopwatch.StartNew(); var gate = new object(); var passed = new List<string>();
            try
            {
                var dir = Lab.R("play"); Directory.CreateDirectory(dir);
                PlayRecord.Trim(dir, k.Name);   // (the newest sessions of each build are kept, with their records)
                logFile = System.IO.Path.Combine(dir, $"{k.Name}-{started:yyyyMMdd-HHmmss}.log"); log = new System.IO.StreamWriter(logFile, false, new UTF8Encoding(false)) { AutoFlush = true };
                log.WriteLine($"Play: {k.Name} ({mode}), started {started:s} by Test Lab {Report.Version}"); log.WriteLine("Program: " + psi.FileName + " " + psi.Arguments);
                passed = psi.EnvironmentVariables.Keys.Cast<string>().Where(x => x.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase) || x.StartsWith(eng.Env)).OrderBy(x => x).Select(x => x + "=" + psi.EnvironmentVariables[x]).ToList();
                log.WriteLine("Settings: " + string.Join(" ", passed)); if (shapeNote != null) log.WriteLine(shapeNote); log.WriteLine();
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true; psi.CreateNoWindow = true;
            }
            catch { log = null; }
            psi.EnvironmentVariables["LTL_HOOK"] = "1";   // (the Lab hook, hook\SPEC.md: the overlay reads it; a build without it ignores this)
            var timerDll = Os.Processes.CardTimer();   // (the Lab's card timer: the overlay's card rows in any build; costs nothing unless read in detail)
            if (timerDll != null) { psi.EnvironmentVariables["LTL_TIMER_LOG"] = Lab.R(System.IO.Path.Combine("play", k.Name + "-timer.log")); psi.EnvironmentVariables["LTL_GPU_CRASH"] = Lab.R(System.IO.Path.Combine("play", k.Name + "-gpu-crash.txt")); }
            Os.Cards.PreferFast(psi.FileName);
            long cacheBefore = shaderSize.TryGetValue(k.Name, out var cb) ? cb : -1; string exe = k.Exe, tree = k.Dir;   // (the cache size is measured in the background for the Play page; never read here)
            // (the start reads the game's lines itself; the lock is held over the start, so the timer's line comes before the game's own)
            var ansi = new Regex(@"\x1b\[[0-9;]*m");
            Action<string> said = log == null ? null : new Action<string>(l => { lock (gate) { try { log.WriteLine(ansi.Replace(l, "")); } catch { } } });
            try { lock (gate) { playProc = Os.Processes.StartPlay(psi, timerDll, said); if (timerDll != null) log?.WriteLine("Card timer: " + (Os.Processes.LoadQueued ? "put into the game" : "could not be put into the game")); } }
            catch (Exception ex) { try { log?.Dispose(); } catch { } Box($"{k.Name} could not be started: {ex.Message}", "Play"); return; }
            if (fill != null) { var gamePid = (uint)playProc.Id; System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { Os.Windows.FillScreen(gamePid, fill); } catch { } }); }   // (on the main screen, also where the desktop opened it on another)
            // A game the Lab starts while it is not the window in front (an agent's Play request, a shortcut's --play) opens
            // behind the window in front: Windows lets only the program in front put a new window there. Its first window
            // is brought to the front once. (A click on Play needs nothing: the Lab is in front then.)
            if (Os.Windows.FrontProcess() != (uint)Environment.ProcessId)
            {
                var game = playProc;
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        for (int i = 0; i < 240 && !game.HasExited; i++)
                        {
                            var w = Os.Windows.Largest((uint)game.Id);
                            if (w != IntPtr.Zero) { if (Os.Windows.FrontProcess() != (uint)game.Id) Os.Windows.GiveFocus(w); break; }
                            System.Threading.Thread.Sleep(500);
                        }
                    }
                    catch { }
                });
            }
            playAt = Environment.TickCount64; playName = k.Name; OverlayStart(playProc, null, Engine.OfExe(k.Exe) is { } drawn && string.IsNullOrEmpty(drawn.Ultrawide) && !string.IsNullOrEmpty(drawn.ShapeSize));   // (Ui\Overlay.cs: hidden until its mode is on)
            if (!isPaused) { playMoved.AddRange(MoveAll(Lab.Queue, Lab.Paused)); playPaused = true; }   // (only once it runs: a failed start leaves the queue as it was)
            if (Lab.Get("MinPlay", "0") == "1") win.WindowState = WindowState.Minimized;
            Runner.PlayStarted(playProc.Id, k.Name);   // (tests queued from now on wait until it is closed; it is never closed for them)
            if (log != null)
            {
                var p = playProc; var name = k.Name;
                p.Exited += (s2, e2) =>
                {
                    try
                    {
                        System.Threading.Thread.Sleep(300); int secs = (int)clock.Elapsed.TotalSeconds; int code = 0; try { code = p.ExitCode; } catch { }
                        double cm, lim, free; string mem = Os.Pc.Memory(out cm, out lim, out free) ? $"{Os.Name} had {cm / 1024:0.0} of {lim / 1024:0.0} GB committed and {free / 1024:0.0} GB of RAM free" : "";
                        string end = $"Ended after {secs / 60}:{secs % 60:00} with exit code {code} ({PlayRecord.Why(code)}). " + mem + ".";
                        lock (gate) { log.WriteLine(); log.WriteLine(end); log.Dispose(); }
                        Runner.Event($"play: {name} {char.ToLower(end[0]) + end.Substring(1)} Log: {logFile}");
                        PlayRecord.Save(name, logFile, passed, started, secs, code, end, exe, tree, playCache, cacheBefore);
                        var lf = logFile; win.Dispatcher.BeginInvoke(new Action(() => PlayClosed(name, started, secs, code, end, lf)));
                    }
                    catch { }
                };
                p.EnableRaisingEvents = true;   // (after Exited is set: a game that ended at once is told of too)
            }
        }
        // Does the game's program know this setting? (its name is in the file)
        // ---------------- AI agents' requests ----------------
        bool inAgent;
        void DoAgentRequests()
        {
            try { U.Ascii(Lab.R("window-heartbeat.txt"), DateTime.Now.ToString("s")); } catch { }
            // (a message box open inside a request lets the timer fire again: the requests are never read twice at once,
            //  or that same request is done again every 3 s; the heartbeat and the rest of the tick go on as always)
            if (inAgent) return;
            inAgent = true; try { AgentRequestsOnce(); } finally { inAgent = false; }
        }
        void AgentRequestsOnce()
        {
            var rq = Lab.R("agent-requests"); if (!Directory.Exists(rq)) return;
            foreach (var f in Directory.GetFiles(rq, "*.json").OrderBy(x => x, StringComparer.Ordinal))
            {
                object r = null; try { r = Json.Parse(U.Read(f)); } catch { }
                var done = System.IO.Path.Combine(rq, "done"); Directory.CreateDirectory(done);
                // (taken before it is done: a request whose action waits on a message box is never read again meanwhile)
                try { var d = System.IO.Path.Combine(done, System.IO.Path.GetFileName(f)); if (File.Exists(d)) File.Delete(d); File.Move(f, d); } catch { continue; }
                string note = "ignored"; var data = Json.At(r, "data");
                try
                {
                    switch (Json.S(r, "action"))
                    {
                        case "skip": if (Runner.Current == null) { note = "nothing to skip: no test is running"; break; } Skip(); note = "skipped the run going on"; break;
                        case "restart":
                            // Never while a game started with Play is running: restarting must not end the person's game.
                            if ((playProc != null && !playProc.HasExited) || (Runner.Current == null && U.PlayingNow())) { note = "not restarted: a game is being played. Ask again when it is closed"; break; }
                            // "with": the full path of a newer Test Lab program. The window then puts it in its own place (its own exe
                            // is kept beside it as .old-<time>.exe) and starts that. Only between tests, and only a Test Lab program.
                            // Never during a test (it would be cut off) or a shader warm-up (it would be stopped).
                            if (Runner.Current != null) { note = "not restarted: a test is running. Ask again when it is over"; break; }
                            if (Runner.Warming != null) { note = "not restarted: a shader warm-up is running. Ask again when it is over"; break; }
                            updateWith = Json.S(data, "with");
                            if (!string.IsNullOrEmpty(updateWith))
                            {
                                if (Shell.VersionOf(updateWith) == null) { note = "not updated: that file is not a Test Lab program"; updateWith = null; break; }
                            }
                            restarting = true; note = string.IsNullOrEmpty(updateWith) ? "restarting the window" : "updating to " + updateWith + " and restarting"; break;
                        case "warm":
                            {
                                // the Warm up button for a build (Builds\ folder name): one warm-up at a time, stopped with the Test Lab
                                var wb = Json.S(data, "build"); var wk = Data.KnownBuilds().FirstOrDefault(x => x.Name == wb);
                                if (wk == null) note = $"no build '{wb}'";
                                else if (Runner.Current != null) note = "not warmed: a test is running";
                                else if (warming != null) note = $"not warmed: {warming} is being warmed";
                                else { WarmShaders(wk); note = warming == wk.Name ? "warming " + wk.Name : "not warmed: this build has no warm-up"; }
                                break;
                            }
                        case "agent_test":
                            {
                                // (Maintenance) The agent interface tried as an AI tool uses it: through pipes.
                                var exe = Process.GetCurrentProcess().MainModule.FileName; var o = new StringBuilder();
                                Func<string, string, string> run = (args, input) =>
                                {
                                    using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = Lab.Root }))
                                    { var rd = p.StandardOutput.ReadToEndAsync(); p.StandardInput.Write(input); p.StandardInput.Close(); if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } } return rd.Result; }
                                };
                                o.AppendLine("== mcp"); o.AppendLine(run("agent mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"t\",\"version\":\"1\"}}}\n{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}\n{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"lab_status\",\"arguments\":{\"events\":3}}}\n{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"get_picture\",\"arguments\":{\"label\":\"foxhound-1127-0152-r1\"}}}\n"));
                                o.AppendLine("== cli leaderboard"); o.AppendLine(run("agent leaderboard \"{\\\"console\\\":\\\"series-x\\\",\\\"limit\\\":2}\"", ""));
                                o.AppendLine("== cli compare"); o.AppendLine(run("agent compare \"{\\\"a\\\":\\\"fox\\\",\\\"b\\\":\\\"foxhound-link2\\\"}\"", ""));
                                o.AppendLine("== cli what_differs"); o.AppendLine(run("agent what_differs \"{\\\"a\\\":\\\"fox\\\",\\\"b\\\":\\\"foxhound-link2\\\"}\"", ""));
                                o.AppendLine("== cli background_check"); o.AppendLine(run("agent background_check \"{}\"", ""));
                                // "cli": more calls to try, one per line: "<tool> <json>"
                                foreach (var line in (Json.S(data, "cli") ?? "").Split('\n').Select(x => x.Trim()).Where(x => x != ""))
                                {
                                    var sp = line.IndexOf(' '); var tool = sp < 0 ? line : line.Substring(0, sp); var js = sp < 0 ? "{}" : line.Substring(sp + 1);
                                    o.AppendLine("== cli " + tool); o.AppendLine(run("agent " + tool + " \"" + js.Replace("\"", "\\\"") + "\"", ""));
                                }
                                U.Write(Lab.R("agent-test.txt"), o.ToString()); note = "agent interface tried (agent-test.txt)"; break;
                            }
                        case "analyze":
                            {
                                // Every run of a build (or of every build) analysed again; "show": the Analysis window opened on it.
                                var b = Json.S(data, "build") ?? ""; int n = 0; var errs = new List<string>();
                                // (a leaderboard name works too: its newest run's results folder)
                                if (b != "" && !Directory.Exists(System.IO.Path.Combine(Lab.Export, b)))
                                {
                                    var row = ((E<ItemsControl>("BoardX").ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).Concat((E<ItemsControl>("BoardS").ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).FirstOrDefault(x => string.Equals(x.Key, b, StringComparison.OrdinalIgnoreCase) || string.Equals(U.Pretty(x.Build)[0], b, StringComparison.OrdinalIgnoreCase));
                                    if (row != null) b = Report.BuildName(row.Labels.Split('|').Last());
                                }
                                // (in the background: every run's files are read and charts drawn, which held the window half a minute)
                                var reqName = System.IO.Path.GetFileName(f); bool show = Json.B(data, "show"); string run0 = Json.S(data, "run"), cat0 = Json.S(data, "category");
                                System.Threading.Tasks.Task.Run(() =>
                                {
                                    try { foreach (var bd in Directory.GetDirectories(Lab.Export)) { if (b != "" && System.IO.Path.GetFileName(bd) != b) continue; foreach (var rd in Directory.GetDirectories(bd)) if (File.Exists(System.IO.Path.Combine(rd, "run.json"))) { try { Analysis.Write(rd); n++; } catch (Exception ex) { errs.Add(rd + ": " + ex.Message); } } } } catch (Exception ex) { errs.Add(ex.Message); }
                                    win.Dispatcher.BeginInvoke(new Action(() =>
                                    {
                                        string showErr = null; if (show && b != "") ShowAnalysis(b, run0, cat0, m => showErr = m);   // (never a box that waits for a click)
                                        U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} {reqName}: analysed {n} runs of {(b == "" ? "every build" : b)}" + (showErr != null ? "; not shown: " + showErr : "") + (errs.Count > 0 ? "; errors: " + string.Join(" | ", errs.Take(3)) : ""));
                                    }));
                                });
                                note = "analysing in the background: a line saying how many runs follows when done"; break;
                            }
                        case "set": { var k = Json.S(data, "key"); if (k == "Advanced") { Lab.Set(k, Json.S(data, "value") == "1" ? "1" : "0"); note = "set " + k; } else note = "only Advanced can be set this way"; break; }
                        case "selftest": Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--selftest") { UseShellExecute = false, WorkingDirectory = Lab.Root }); note = "self-check started (selftest.txt)"; break;
                        case "start_tests": EnsureRunner(true); note = "tests started"; break;
                        // For documentation and for an agent that wants to see the window: mark A and B, open a window, save pictures, close.
                        case "compare":
                            {
                                var all = ((E<ItemsControl>("BoardX").ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).Concat((E<ItemsControl>("BoardS").ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).ToList();
                                Func<string, BoardRow> find = n => string.IsNullOrEmpty(n) ? null : all.FirstOrDefault(x => string.Equals(x.Key, n, StringComparison.OrdinalIgnoreCase));
                                cmp[0] = find(Json.S(data, "a")); cmp[1] = find(Json.S(data, "b")); MarkSlots(); E<TabControl>("Tabs").SelectedIndex = 0; ShowCompare();
                                note = $"A: {cmp[0]?.Key ?? "(none)"}, B: {cmp[1]?.Key ?? "(none)"}"; break;
                            }
                        case "tab": { int ti; if (int.TryParse(Json.S(data, "index"), out ti)) { E<TabControl>("Tabs").SelectedIndex = ti; if (ti == 1) FillDiffs(); } note = "tab " + E<TabControl>("Tabs").SelectedIndex; break; }
                        case "open":
                            {
                                var what = Json.S(data, "what") ?? ""; Action act = null;
                                switch (what) { case "add": act = AddBuildDialog; break; case "benchmark": act = BenchmarkDialog; break; case "tutorial": act = () => BenchmarkDialog(true); break; case "how-benchmark": act = () => Box(HowBenchmark, "How a benchmark runs", "Show tutorial", no: "Close"); break; case "settings": act = SettingsDialog; break; case "cleanup": act = CleanupDialog; break; case "share": act = ShareCard; break; case "pictures": act = PictureSlider; break; case "tools": act = () => ToolsDialog(); break; case "first-run": act = () => FirstRunOffer(true); break; case "update-offer": act = () => { var n = NotesSince("2.0.9"); OfferUpdate(System.Text.RegularExpressions.Regex.Match(n, @"Version (\S+)").Groups[1].Value, n); }; break;   /* (a preview: the start box with the notes since 2.0.9) */ case "bug-form": act = BugForm; break; case "bug-reports-ask": act = AskReports; break; case "report-example": act = () => ReportView("An example bug report", "One report, exactly as it is sent.", new[] { (Dictionary<string, object>)Json.Parse(BugReport.Sample()) }); break; case "reports": act = ReportsWindow; break; case "events": act = EventsWindow; break; case "thispc": act = ThisPcWindow; break; }
                                if (act == null) { note = "open: add, benchmark, tutorial, settings, cleanup, share, pictures, tools, events, thispc, first-run, how-benchmark, bug-form, bug-reports-ask, report-example or reports"; break; }
                                win.Dispatcher.BeginInvoke(act, DispatcherPriority.Background); note = "opening " + what; break;
                            }
                        case "slider": { double at; if (sliderAt != null && double.TryParse(Json.S(data, "at"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out at)) { sliderAt(Math.Max(0, Math.Min(1, at))); note = "divider at " + at; } else note = "no Compare pictures window open (or no \"at\")"; break; }
                        case "clickable": note = ListClickable(Json.N(data, "bring")); break;
                        case "close": { int n = 0; foreach (Window w in Application.Current.Windows.Cast<Window>().ToList()) if (w != win && w.IsVisible) { try { w.Close(); n++; } catch { } } note = $"closed {n} windows"; break; }
                        // "click": a left click at a point of a window's picture (x, y in the pixels of the "picture" request's PNG),
                        // raised inside the app, so the person's mouse is never moved. For cards, rows and arrows; a real Button
                        // wants a real mouse (use Windows' UI Automation for those).
                        case "click":
                            {
                                var title = Json.S(data, "window") ?? win.Title; double? cx = Json.N(data, "x"), cy = Json.N(data, "y");
                                var root = Application.Current.Windows.Cast<Window>().FirstOrDefault(x => x.IsVisible && x.Title == title)?.Content as FrameworkElement;
                                var hit = root == null || cx == null || cy == null ? null : Shell.Click(root, new Point(cx.Value / 1.5, cy.Value / 1.5));
                                note = hit == null ? "click: window (its title), x and y (numbers, as in its picture): nothing there" : hit + " in " + title; break;
                            }
                        case "picture":
                            {
                                var dir = Lab.R("ui-shots"); Directory.CreateDirectory(dir); var name = Regex.Replace(Json.S(data, "name") ?? "window", @"[^A-Za-z0-9_-]", ""); int n = 0; var made = new List<string>();
                                foreach (Window w in Application.Current.Windows.Cast<Window>().ToList())
                                {
                                    if (!w.IsVisible || w.ActualWidth < 50) continue;
                                    var root = w.Content as FrameworkElement; if (root == null) continue;
                                    var bmp = Paint.Snapshot(root, 1.5, Color.FromRgb(0x10, 0x12, 0x16));
                                    var p = System.IO.Path.Combine(dir, name + (w == win ? "-main" : "-" + (++n)) + ".png"); Paint.SavePng(bmp, p); made.Add(System.IO.Path.GetFileName(p) + " (" + w.Title + ")");
                                }
                                note = "pictures: " + string.Join(", ", made); break;
                            }
                        case "select":
                            {
                                var b = Json.S(data, "build"); var box = E<ComboBox>("BuildBox");
                                var k = (box.ItemsSource as IEnumerable<KnownBuild>)?.FirstOrDefault(x => x.Name == b);
                                if (k != null) { box.SelectedItem = k; note = "picked " + k.Name; } else note = $"no build '{b}' in the BUILD menu";
                                break;
                            }
                        case "play":
                            {
                                var b = Json.S(data, "build"); var k = Data.KnownBuilds().FirstOrDefault(x => x.Name == b);
                                if (k == null) note = $"no build '{b}' in the BUILD menu";
                                else if (U.GameRunning()) note = "the game is already running";
                                else { StartPlay(k, Json.S(data, "console") == "series-s" ? "series-s" : "series-x"); note = "playing " + k.Name; }
                                break;
                            }
                    }
                }
                catch (Exception ex) { note = "failed: " + (ex.InnerException ?? ex).Message + " " + (ex.InnerException ?? ex).StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
                U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} {System.IO.Path.GetFileName(f)}: {note}");

            }
            if (restarting)
            {
                Runner.Stop();
                var exe = ProgramPath;   // (this very program: another exe in the folder may be an older one)
                if (!string.IsNullOrEmpty(updateWith))
                {
                    // (a running program's file can be renamed, not overwritten: it steps aside and the new one takes its name)
                    // (only the version before this one is kept: older ones go)
                    var err = SwapProgram(updateWith);
                    if (err != null) U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} update failed, restarting as it was: {err}");
                }
                try { Process.Start(new ProcessStartInfo(exe, Shell.RestartWith) { UseShellExecute = true, WorkingDirectory = Lab.Root }); win.Close(); }
                catch (Exception ex) { restarting = false; U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} restart failed, the Test Lab goes on as it was: {ex.Message}"); EnsureRunner(false); }   // (never left half-restarted: no refresh, no tests)
            }
        }
    }

    public partial class MainUi
    {
        // Puts a newer Test Lab program in this one's place. The new file is copied in full beside it first and checked; only
        // then do two renames in one folder swap them (a running program can be renamed, not overwritten), so a copy that fails
        // part-way (a full disk, a virus scanner holding the file) never leaves a broken program. The one before is kept as
        // .old-<time> until the new one runs. null: done; otherwise why nothing was changed.
        static readonly string ProgramPath = Process.GetCurrentProcess().MainModule.FileName;   // (read before any rename)
        internal static string SwapProgram(string newExe) => SwapProgram(newExe, out _);
        internal static string SwapProgram(string newExe, out string old)
        {
            old = null; var exe = ProgramPath; var folder = Path.GetDirectoryName(exe); var stem = Path.GetFileNameWithoutExtension(exe); var end = Path.GetExtension(exe);   // (none on Linux)
            var next = Path.Combine(folder, stem + ".new" + end);
            try
            {
                ForgetOld();
                File.Copy(newExe, next, true);
                if (Shell.VersionOf(next) == null || new FileInfo(next).Length != new FileInfo(newExe).Length) throw new Exception("the copied program is not whole");
                var kept = Path.Combine(folder, stem + $".old-{DateTime.Now:HHmmss}" + end);
                File.Move(exe, kept);
                try { File.Move(next, exe); } catch { File.Move(kept, exe); throw; }
                old = kept; return null;
            }
            catch (Exception ex) { try { File.Delete(next); } catch { } return ex.Message; }
        }
        // Deletes the programs earlier updates replaced.
        internal static void ForgetOld()
        {
            try { foreach (var o in Directory.GetFiles(Path.GetDirectoryName(ProgramPath), Path.GetFileNameWithoutExtension(ProgramPath) + ".old-*" + Path.GetExtension(ProgramPath))) try { File.Delete(o); } catch { } } catch { }
        }
        // What goes beside the program: its four texts and Data/App (never Settings.txt, builds, saves or results).
        internal static void CopyParts(string from)
        {
            var here = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var name in new[] { "CHANGELOG.md", "README.txt", "AGENTS.md", "LICENSE.txt" })
                if (File.Exists(Path.Combine(from, name))) File.Copy(Path.Combine(from, name), Path.Combine(here, name), true);
            var app = Path.Combine(from, "Data", "App"); if (Directory.Exists(app)) U.CopyDir(app, Path.Combine(here, "Data", "App"));
        }
        // At the start: the download an update came from (about 150 MB) is deleted. When this version came from it, its parts are
        // copied once more first: an update cut off after the program was swapped (a power cut) left the version before's.
        internal static void FinishUpdate()
        {
            try
            {
                var dir = Path.Combine(Lab.Cache, "LabUpdate"); var files = Path.Combine(dir, "files");
                if (Directory.Exists(files))
                {
                    var exe = Directory.GetFiles(files, Updates.Program, SearchOption.AllDirectories).FirstOrDefault();
                    if (exe != null && Shell.VersionOf(exe)?.ToString(3) == Report.Version) CopyParts(Path.GetDirectoryName(exe));
                    Directory.Delete(files, true);
                }
                foreach (var f in new[] { "update.zip", "update.tar.gz" }) File.Delete(Path.Combine(dir, f));
            }
            catch (DirectoryNotFoundException) { }   // (no update yet)
            catch (Exception e) { Diagnostics.Log("finish an update", e); }   // (kept: the next start tries again)
        }
        // Puts it back: the program kept as .old-* takes its name again (an install that could not finish).
        internal static void UnswapProgram(string old)
        {
            var exe = ProgramPath; var bad = Path.Combine(Path.GetDirectoryName(exe), Path.GetFileNameWithoutExtension(exe) + ".new" + Path.GetExtension(exe)); try { File.Delete(bad); } catch { }
            File.Move(exe, bad); File.Move(old, exe); try { File.Delete(bad); } catch { }
        }
    }

    public static class DictExt { public static string Get(this Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) ? Convert.ToString(v, U.Inv) : ""; }
}
