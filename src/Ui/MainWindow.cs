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
        bool refChanged; string refKey = ""; bool isPaused, runnerDown, remark, restarting; string updateWith; string storage = "", storageTip = ""; bool storageBusy; string storageFor = "-"; long resultsStamp = -1; int measured;
        string playName; Process playProc; bool playPaused; List<string> playMoved = new List<string>();   // (the queued tests Play set aside: only these go back)
        BoardRow[] cmp = new BoardRow[2];
        string selectWhenAdded;
        string sysText = "";
        bool wasTesting;
        readonly Dictionary<string, string> filters = new Dictionary<string, string> { ["S"] = "", ["X"] = "" }; bool showArchived; double typicalNoise = 0.5;
        IEnumerable<BoardRow> AllRows() => new[] { "BoardS", "BoardX" }.SelectMany(n => (E<ItemsControl>(n).ItemsSource as IEnumerable<BoardRow>) ?? new BoardRow[0]);

        T E<T>(string n) where T : class => ui.TryGetValue(n, out var e) ? e as T : null;
        TextBlock TB(string n) => E<TextBlock>(n);
        static Brush Brush(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
        static Brush Grad(string a, string b) { var g = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a), (Color)ColorConverter.ConvertFromString(b), 0.0); g.Freeze(); return g; }
        static string Res(string name)
        {
            using (var s = typeof(MainUi).Assembly.GetManifestResourceStream("Ltl." + name)) using (var r = new StreamReader(s)) return r.ReadToEnd();
        }
        void Msg(string text, string title) => Box(text, title);

        static bool tipTimeSet;
        public void Run()
        {
            // Tooltips close after 60 s. WPF's own default (int.MaxValue ms, "stays until dismissed") makes the tooltip's timer
            // due 24.8 days ahead, past the int tick counter: next to any timer already due, the window's timer list then takes
            // it for the soonest and sets the Windows timer 24 days out, so every DispatcherTimer (refresh, requests, toasts,
            // controller) stops until some other message comes. Seen 13 Dec 2026 with the pointer resting on a build card.
            if (!tipTimeSet) { tipTimeSet = true; foreach (var t in new[] { typeof(FrameworkElement), typeof(FrameworkContentElement) }) ToolTipService.ShowDurationProperty.OverrideMetadata(t, new FrameworkPropertyMetadata(60000)); }
            Native.SetCurrentProcessExplicitAppUserModelID("LeonidaTestLab.App");
            if (!File.Exists(Lab.CfgFile) || !(Lab.GameOk(Lab.GameDir) || Lab.Ps5Ok(Lab.Ps5Dir))) AskGameFolder();
            Build();
            Data.Defer = ReadLater; ExeKnown = () => { playMoreSig = null; cardsSig = null; ShowBest(); };
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (s, e) => Tick();
            // (the first refresh before the window is first drawn: it opens with its builds, never empty)
            // (the timer and the runner start when the window is loaded, not when it is first drawn: with the screen off or
            //  asleep Windows may not draw it for hours, and requests, queued tests and warm-ups must go on meanwhile)
            win.Loaded += (s, e) => { SafeRefresh(); timer.Start(); EnsureRunner(false); };
            win.ContentRendered += (s, e) => { win.Activate(); FirstRunOffer(); };
            win.Closing += Closing;
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            try { app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Res("Menus.xaml"))); } catch (Exception ex) { U.Append(Lab.R("window-errors.txt"), DateTime.Now.ToString("s") + " menus: " + ex.Message); }
            // A mistake in the window is written down (Results\Internal\window-errors.txt) and the window carries on.
            app.DispatcherUnhandledException += (s, e) => { U.Append(Lab.R("window-errors.txt"), DateTime.Now.ToString("s") + " " + e.Exception); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => U.Append(Lab.R("window-errors.txt"), DateTime.Now.ToString("s") + " (fatal) " + e.ExceptionObject);
            app.Run(win);
        }
        // Shows the leaderboards of one set of capture tools ("" = plain runs), remembered in Settings.txt.
        public void ShowBoard(string set) { Lab.Set("BoardTools", set ?? ""); refChanged = true; SafeRefresh(); }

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

        // --selftest: everything that can be checked without a person: the window and its dialogs are
        // built, every result on this PC is read, a comparison and the agent's tools are tried. The
        // findings go to Results\Internal\selftest.txt.
        public static int SelfTest()
        {
            var log = new List<string> { "Leonida Test Lab " + Report.Version + " self-check, " + DateTime.Now.ToString("s") }; int bad = 0;
            Action<string, Action> step = (name, a) => { var sw = Stopwatch.StartNew(); try { a(); log.Add($"ok    {name} ({sw.ElapsedMilliseconds} ms)"); } catch (Exception e) { bad++; log.Add($"FAIL  {name}: {e}"); } };
            var ui = new MainUi();
            step("window", () => { ui.Build(); foreach (var kv in ui.ui) if (kv.Value == null) throw new Exception("missing in the window: " + kv.Key); });
            step("dialogs", () => { foreach (var b in new[] { "AddBuild.xaml", "Benchmark.xaml" }) XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", "t").Replace("{BODY}", Res(b))); });
            step("refresh", () => { ui.Refresh(); foreach (var m in new[] { "S", "X" }) log.Add($"      Series {m}: {(ui.E<ItemsControl>("Board" + m).ItemsSource as List<BoardRow>)?.Count} setups"); log.Add($"      recent: {(ui.E<ItemsControl>("Recent").ItemsSource as List<RecentRow>)?.Count}, builds: {ui.E<ComboBox>("BuildBox").Items.Count}, header: {ui.TB("HeaderInfo").Text}"); });
            step("compare", () =>
            {
                var rows = ((ui.E<ItemsControl>("BoardX").ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).Concat((ui.E<ItemsControl>("BoardS").ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).Where(r => r.Method == "PresentMon").Take(2).ToList();
                if (rows.Count < 2) { log.Add("      (fewer than two PresentMon setups: skipped)"); return; }
                ui.cmp[0] = rows[0]; ui.cmp[1] = rows[1]; ui.ShowCompare();
                log.Add($"      {rows[0].Key} vs {rows[1].Key}: {ui.TB("CmpDelta").Text}; table rows {(ui.E<ItemsControl>("CmpTable").ItemsSource as List<CmpRow>)?.Count}; pictures {(ui.E<Image>("CmpAPic").Source != null)}/{(ui.E<Image>("CmpBPic").Source != null)}");
                var a = CompareExport.Load(CompareExport.Spec(rows[0].Key, rows[0].Mode, rows[0].Labels)); log.Add($"      A: {a.Runs.Count} runs, {a.AllFt.Count} frames, {a.Settings.Count} settings");
                bool real; log.Add("      verdict: " + ui.Verdict(rows[0], rows[1], out real)); ui.FillDiffs(); log.Add($"      what differs: {(ui.E<ItemsControl>("SetTable").ItemsSource as List<DiffRow>)?.Count} lines; {ui.TB("SetNote").Text}"); foreach (var dr in ((ui.E<ItemsControl>("SetTable").ItemsSource as List<DiffRow>) ?? new List<DiffRow>()).Where(x => x.HeadVis == Visibility.Visible)) log.Add("        " + dr.Name);
                log.Add("      as text: " + ui.CompareText().Split('\n').Length + " lines");
                string pr; var again = AgainLines(rows[0], NextRun(rows[0]), "check", out pr); log.Add("      benchmark again: " + (again != null ? again[0] + ", " + again.Count + " lines" : pr));
                ui.shareQuiet = true; ui.ShareCard(); log.Add("      share picture (A against B): " + ui.lastShare); ui.cmp[1] = null; ui.ShareCard(); log.Add("      share picture (one build): " + ui.lastShare);
            });
            step("settings window", () => { var keep = U.Read(Lab.CfgFile); ui.shareQuiet = true; ui.SettingsDialog(); if (U.Read(Lab.CfgFile) == "") throw new Exception("Settings.txt emptied"); log.Add($"      rounds {Lab.GetInt("AbRounds", 3, 2, 5)}, runs {Lab.GetInt("DefaultRuns", 1, 1, 5)}, warm-up {Lab.Get("WarmUp", "1")}, busy check {Lab.Get("BusyCheck", "1")}"); });
            step("agent files", () => { WriteAgentFiles(); if (Json.Parse(U.Read(Path.Combine(Lab.Root, ".mcp.json"))) == null) throw new Exception(".mcp.json not readable"); log.Add("      " + U.Read(Path.Combine(Lab.Root, ".mcp.json")).Replace("\n", " ").Replace("  ", " ")); log.Add("      AGENTS.md has this PC's path: " + U.Read(Path.Combine(Lab.Root, "AGENTS.md")).Contains(Path.Combine(Lab.Root, "Leonida Test Lab.exe"))); });
            step("frame detail", () =>
            {
                var pm = new DirectoryInfo(Lab.Results).GetFiles("*-presentmon.csv").OrderByDescending(f => f.LastWriteTime).FirstOrDefault(f => f.Length > 10000); if (pm == null) { log.Add("      (no PresentMon file)"); return; }
                var l = pm.Name.Replace("-presentmon.csv", ""); var d = Path.Combine(Lab.Results, "selftest-frames"); Directory.CreateDirectory(d);
                Frames.WriteDetail(pm.FullName, Lab.R(l + "-telemetry.csv"), Data.CardCsv(l), d);
                var st = Frames.Stats(pm.FullName); log.Add($"      {l}: {st?["fps_median"]} fps, frames.md {new FileInfo(Path.Combine(d, "frames.md")).Length} bytes, chart {File.Exists(Path.Combine(d, "frametimes.png"))}");
            });
            step("this PC", () => { foreach (var kv in Report.Hardware()) log.Add($"      {kv.Key}: {kv.Value}"); });
            step("deck pictures", () => log.Add($"      recognition ready: {Data.DeckOk()} ({LabDeck.References} references)"));
            step("tools", () => { log.Add($"      PresentMon: {Helper.PresentMon()}; signed by Intel: {(Helper.PresentMon() != null && Signed.By(Helper.PresentMon(), "Intel"))}"); log.Add($"      capture tool: {File.Exists(Path.Combine(Lab.AppDir, @"Capture\capture-window.exe"))}; pad stand-in: {File.Exists(Path.Combine(Lab.AppDir, "xinput1_4.dll"))}; cargo: {File.Exists(Toolchain.Cargo)}"); });
            step("agent", () => log.Add("      " + Agent.SelfTest()));
            step("fork recognised", () =>
            {
                Func<string, string> pre = t => Engine.PrefixIn(System.Text.Encoding.ASCII.GetBytes(t));
                if (pre("x\0ZZTOP_GAME_DIR\0y ZZTOP_GAME_DIR --execute NOPE_GAME_DIR") != "ZZTOP_" || pre("ZZTOP_GAME_DIR") != "" || pre("--execute MY_ZZTOP_GAME_DIRS") != "") throw new Exception("a fork's settings prefix is not read from its program");
            });
            step("own programs", () =>
            {
                // a stand-in "game" under a name no pack knows, which starts a second program: both must be listed as ours (and are then closed)
                var before = OwnGames.Pids(); var cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\cmd.exe");
                int id = LabProc.Start(cmd, "/c ping -n 30 127.0.0.1", Lab.Results, Lab.R("selftest-own.log"), Lab.R("selftest-own.err"), null, own: true); System.Threading.Thread.Sleep(1500);
                var mine = OwnGames.Pids().Except(before).ToList();
                foreach (var m in mine) { try { Process.GetProcessById(m).Kill(); } catch { } }
                if (!mine.Contains(id) || mine.Count < 2) throw new Exception($"started {id}, listed as ours: {string.Join(", ", mine)}");
                log.Add($"      {mine.Count} programs listed and closed");
            });
            step("recorded runs", () =>
            {
                // Five real runs played back: the world must be told when it was (GIMZZY's warm-up sat 3 min on a start
                // screen that holds 3.4 GB with a half-busy card: not the world), and "settled" 30 s later.
                var expect = new Dictionary<string, int> { ["gimzzy47-warm"] = 265, ["vodka060-warm"] = 148, ["winner162-b"] = 62, ["legend020-a"] = 40, ["legend020-warm"] = 93 };
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                foreach (var kv in expect)
                {
                    using (var rd = new StreamReader(asm.GetManifestResourceStream("Ltl.rec." + kv.Key + ".csv") ?? throw new Exception("no recording " + kv.Key)))
                    {
                        var got = GameWatch.Replay(rd.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries));
                        if (Math.Abs(got[0] - kv.Value) > 6) throw new Exception($"{kv.Key}: the world was reached at {kv.Value} s, told at {got[0]:0} s");
                        if (got[1] < got[0] + 30 || got[1] > got[0] + 40) throw new Exception($"{kv.Key}: settled at {got[1]:0} s, expected 30-40 s after the world ({got[0]:0} s)");
                    }
                }
                log.Add($"      {expect.Count} recorded runs: world and settled told at the right moments");
            });
            step("game watch", () =>
            {
                // each state from made-up readings (20 s of them, 2 s apart), then two real readings of this program
                Func<bool, bool, double, double, double, double, double[], string> st = (alive, hung, cpu, gpu, vram, write, shots) =>
                    GameWatch.Classify(Enumerable.Range(0, 11).Select(i => new GameSample { T = i * 2, Alive = alive, Window = true, Hung = hung, Cpu = cpu, Threads = 12, Gpu = gpu, Vram = vram, Write = write }).ToList(), shots);
                var turning = new double[] { 58, 30, 40, 42, 39, 45 }; var still = new double[] { 0, 0, 0, 0, 0, 0 }; var loop = new double[] { 2, 27, 63, 53, 33, 8 };   // (as recorded: VODKA in the world, a still screen, GIMZZY's start screen video)
                var cases = new[] {
                    Tuple.Create("closed", st(false, false, 0, 0, 0, 0, still)), Tuple.Create("frozen", st(true, true, 30, 50, 9000, 0, turning)), Tuple.Create("frozen", st(true, false, 0.2, 0, 2000, 0, still)),
                    Tuple.Create("in game", st(true, false, 70, 90, 9500, 0.03, turning)), Tuple.Create("in game and still compiling", st(true, false, 75, 45, 9400, 0.9, turning)),
                    Tuple.Create("compiling", st(true, false, 90, 5, 1500, 2, still)), Tuple.Create("compiling", st(true, false, 85, 60, 4000, 1.5, loop)),   // (a start screen that holds 3 GB+ with a busy card)
                    Tuple.Create("menu", st(true, false, 8, 30, 3500, 0, loop)), Tuple.Create("menu", st(true, false, 5, 10, 1500, 0.01, still)) };
                foreach (var c in cases) if (c.Item1 != c.Item2) throw new Exception($"expected \"{c.Item1}\", got \"{c.Item2}\"");
                var w = new GameWatch(); int me = Process.GetCurrentProcess().Id; w.Take(me, IntPtr.Zero, 0); System.Threading.Thread.Sleep(600); var s = w.Take(me, IntPtr.Zero, 1); w.Close();
                if (!s.Alive || s.Cpu < 0 || s.Write < 0) throw new Exception("a running program could not be read");
                log.Add($"      {cases.Length} states told apart; this program: {s.Cpu:0.0}% of the PC, {s.Write:0.00} MB/s written, {s.Vram:0} MB of video memory");
            });
            step("crash causes", () =>
            {
                Action<string, string> must = (rec, part) => { var c = Crash.Cause(rec) ?? "(none)"; if (!c.Contains(part)) throw new Exception($"expected '{part}', got '{c}'"); };
                must("display driver (Display 4101, 10:00:00): Display driver nvlddmkm stopped responding and has successfully recovered.", "driver reset");
                must("card at the end: 90% busy, the game held 16000 MB of video memory (98% of the card's 16303 MB)\nexception: 0x887a0005 in d3d12.dll (10:00:00)", "video memory ran out");
                must("exception: 0xc0000005 in nvwgf2umx.dll (10:00:00)", "the graphics driver (nvwgf2umx.dll) read or wrote");
                must("exception: 0xc0000005 in game-image-1.dll (10:00:00)", "the build's own code (game-image-1.dll)");
                must("windows memory at the end: 97% of the commit limit", "ran out of memory");
                must("last lines of the game's own output:\n  thread 'main' panicked at src/x.rs", "panic");
                if (Crash.Cause("card at the end: 50% busy, the game held 8000 MB of video memory (49% of the card's 16303 MB)\nlast lines of the game's own output:\n  all fine") != null) throw new Exception("a cause without a sign");
            });
            step("build map", () =>
            {
                if (BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 3) != "host: preparing") throw new Exception("name 3: " + BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 3));
                if (BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 1) != null) throw new Exception("fps taken for ms");
                if (BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 5) != null) throw new Exception("MB taken for ms");
                var t = BuildMap.Table("ours", new Dictionary<string, Dictionary<string, double>> { ["ours"] = new Dictionary<string, double> { ["shadows"] = 6.0, ["prep"] = 3.0, ["same"] = 2.0 }, ["theirs"] = new Dictionary<string, double> { ["shadows"] = 4.0, ["prep"] = 5.0, ["same"] = 2.05 }, ["third"] = new Dictionary<string, double> { ["only-here"] = 1.0 } });
                if (t.Count != 2 || t[0].Metric != "shadows" || t[0].Best != "theirs" || Math.Abs(t[0].RefMs - 6) > 1e-9 || t[1].Best != "ours") throw new Exception("table: " + string.Join(", ", t.Select(r => r.Metric + ">" + r.Best)));
                if (Math.Abs(Analysis.Rhythm(new double[] { 1, 3, 5.02, 7, 11, 13 }) - 2) > 0.1 || Analysis.Rhythm(new double[] { 1, 1.7, 5, 6.1, 11, 19 }) != 0) throw new Exception("stutter rhythm");
                var etl = EtlRead.Parse(new[] {
                    "             ThreadName,  10,   game.exe (  77),      5, \"render\"",
                    "            ReadyThread,  100,   game.exe (  77),      6,   game.exe (  77),      5,       Unwait,               0,   8,      ",
                    "                CSwitch,  200,   game.exe (  77),      5,   16,   -1,        4000,      100,   other.exe (  9),      1,    0,   -1,         Waiting,        Executive,  NonSwap,      0,   0,   0,          0,    0,    0,     Utility,   Important",
                    "                CSwitch,  1200,   thief.exe (  8),      2,   16,   -1,        0,      0,   game.exe (  77),      5,    0,   -1,         Ready,        Executive,  NonSwap,      0,   0,   0,          0,    0,    0,     Utility,   Important",
                    "                CSwitch,  3200,   game.exe (  77),      5,   16,   -1,        2000,      2000,   thief.exe (  8),      2,    0,   -1,         Waiting,        Executive,  NonSwap,      0,   0,   0,          0,    0,    0,     Utility,   Important",
                    "               DiskRead,  3300,   game.exe (  77),      5,   3, 0xffff, 0x1f0, 0x00100000,         5000,        1, 0x060043,         164,       3, Original, 0xffffc1, \"E:\\g\\world.pak\"" }, "game.exe");
                if (!etl.Contains("wait,5,render,thread 6,3.9,1") || !etl.Contains("stolen,thief.exe,1,2.0") || !etl.Contains("file,E:\\g\\world.pak,1,1.00,5.0,5.0") || !etl.Any(l => l.StartsWith("thread,5,render,1.0,"))) throw new Exception("recording lists: " + string.Join(" / ", etl));
                {   // frame generation: starts of new frames twice as far apart as frames shown give it away; a plain run does not
                    var pres = Enumerable.Repeat(17.0, 300).ToList(); var sim2 = Enumerable.Repeat(34.0, 150).ToList(); var sim1 = Enumerable.Repeat(34.0, 300).ToList(); var pres1 = Enumerable.Repeat(34.0, 300).ToList();
                    if (FrameGen.FromPresents(pres, sim2, 300) == null || FrameGen.FromPresents(pres1, sim1, 300) != null || FrameGen.FromLog(new[] { "frame generation by DLSS available: at most 5 generated (6x)" }) != null || FrameGen.FromLog(new[] { "frame generation by DLSS at the start, 1 generated to each frame (2x)" }) == null || FrameGen.FromLog(new[] { "DLSS frame generation: multi frame generation unlock (up to 4x on RTX 40) on=false" }) != null || FrameGen.FromLog(new[] { "settings frame_generation = 2x (now default)" }) != null) throw new Exception("frame generation: a wrong verdict");
                }
                {   // the build's own pass timer: two reports averaged, a kind missing from one counts 0 there
                    var cl = new[] { "2026-01-01T00:00:01Z  INFO larp_gpu::cardzones: the card's time by what ran (LARP_CARD_TIMES), per frame over 60 frames: graphics queue 20.00 ms in 50 kinds, compute queue 4.00 ms in 9 kinds, 0.0 marks not taken (list full); the heaviest as ms a frame (stretches a frame, the longest stretch in ms): rt shadows 6.000 (1.0, 7.500); upscaler 2.000 (1.0, 2.100); the draws of all pipelines by their last stage's program (the pixel program where there is one), the heaviest thirty of 3 as ms a frame: ps1 1.000",
                        "2026-01-01T00:00:02Z  INFO larp_gpu::cardzones: the card's time by what ran (LARP_CARD_TIMES), per frame over 60 frames: graphics queue 22.00 ms in 50 kinds, compute queue 4.00 ms in 9 kinds, 0.0 marks not taken (list full); the heaviest as ms a frame (stretches a frame, the longest stretch in ms): rt shadows 8.000 (1.0, 9.000)" };
                    var cr = CardTimes.Read(cl, null, null); if (cr.Lines != 2 || Math.Abs(cr.Graphics - 21) > 1e-9 || cr.Kinds[0].Name != "rt shadows" || Math.Abs(cr.Kinds[0].Ms - 7) > 1e-9 || Math.Abs(cr.Kinds[1].Ms - 1) > 1e-9 || cr.Kinds[0].Longest != 9) throw new Exception("card times: wrong sums");
                }
                {   // screenshots: the title bar and black bars are cut off when the shot is taken
                    using (var sb = new System.Drawing.Bitmap(1000, 600)) { using (var sg = System.Drawing.Graphics.FromImage(sb)) { sg.Clear(System.Drawing.Color.Black); sg.FillRectangle(System.Drawing.Brushes.DimGray, 0, 0, 1000, 30); sg.FillRectangle(System.Drawing.Brushes.SkyBlue, 100, 30, 800, 570); sg.FillRectangle(System.Drawing.Brushes.Red, 300, 200, 50, 50); }
                        var gr = ShotCrop.GameIn(sb, new System.Drawing.Rectangle(0, 30, 1000, 570)); if (gr != new System.Drawing.Rectangle(100, 30, 800, 570)) throw new Exception("screenshot cut: " + gr); }
                }
                // (Windows' own notepad imports kernel32's GetProcAddress on every Windows version)
                if (!GameHooks.Imports(Environment.ExpandEnvironmentVariables(@"%WINDIR%\System32\notepad.exe")).Any(x => x.EndsWith("!GetProcAddress"))) throw new Exception("game hooks: the import table was not read");
                { var hd = Lab.R("selftest-hot"); Directory.CreateDirectory(Path.Combine(hd, "crates", "a-b", "src")); File.WriteAllText(Path.Combine(hd, "crates", "a-b", "src", "m.rs"), "fn y() {}\nimpl S { pub fn x(&self) {\n  if t { 1 }\n}\n}\n"); var hb = HotSpots.Body(hd, "a_b::m::S::x"); Directory.Delete(hd, true); if (hb != "fnx(&self){ift{1}}") throw new Exception("hot spots: function text read as " + hb); }
                { var el = EtlRead.Parse(new[] { "CSwitch, 1000, larp.exe (5), 7, 8, 0, 3000, 0, Idle (0), 0, 0, 0, Waiting, 0, 0", "ReadyThread, 1990, Idle (0), 0, larp.exe (5), 7", "CSwitch, 2000, larp.exe (5), 7, 8, 0, 1000, 0, Idle (0), 0, 0, 0, Waiting, 0, 0" }, "larp.exe"); if (!el.Any(l => l.StartsWith("timer,7,"))) throw new Exception("lost wake-ups: a wake by a timer was not counted: " + string.Join(" / ", el)); }
                // A fork shipped as <release>\Larp\bin\larp.exe is named after its release folder, not "Larp": two such forks added from
                // their own folders must not become one build in the menu.
                { var bd = Lab.R("selftest-names"); var b1 = Path.Combine(bd, "LarpCity-1.3.1", "Larp", "bin"); var b2 = Path.Combine(bd, "funk-larp", "Larp", "bin"); Directory.CreateDirectory(b1); Directory.CreateDirectory(b2); File.WriteAllText(Path.Combine(b1, "larp.exe"), ""); File.WriteAllText(Path.Combine(b2, "larp.exe"), "");
                  string n1 = U.BuildName(b1), n2 = U.BuildName(b2), n3 = U.BuildName(@"E:\x\Data\Builds\popstar-rr\Larp\bin"); Directory.Delete(bd, true);
                  if (n1 != "LarpCity-1.3.1" || n2 != "funk-larp" || n3 != "popstar-rr") throw new Exception($"build names: {n1}, {n2}, {n3}"); }
                { var inf = Lab.R("selftest.ini"); File.WriteAllLines(inf, new[] { "; note", "[picture]", "upscaler = default" }); Ini.Set(inf, "upscaler = dlss-rr; frame_rate=60", null); var il = File.ReadAllLines(inf); File.Delete(inf); if (il.Length != 4 || il[2] != "upscaler = dlss-rr" || il[3] != "frame_rate = 60") throw new Exception("settings file: written as " + string.Join(" / ", il)); }
                try { U.Pretty("(source)"); U.Pretty("-"); } catch (Exception e) { throw new Exception("U.Pretty with no words: " + e.Message); }
                if (QueueCheck.NearMiss("PRELOAD_MINUTE") != "PRELOAD_MINUTES" || QueueCheck.NearMiss("VICTROY_UPSCALER") != "VICTORY_UPSCALER" || QueueCheck.NearMiss("LARP_UPSCALER") != null || QueueCheck.NearMiss("XYZZY_THING") != null) throw new Exception("QueueCheck.NearMiss: typos of Test Lab keys and prefixes");
                if (!BuildVersion.Newer("vodka-0.7.0", "vodka-0.6.3") || BuildVersion.Newer("vodka-0.6.3", "vodka-0.7.0") || !BuildVersion.Newer("dilih-1.4", "dilih-1.3.2") || !BuildVersion.Newer("frontier-rc12.1", "frontier-rc11.2") || !BuildVersion.Newer("dilih-1.4", "dilih-1.3-rc4") || !BuildVersion.Newer("dilih-1.3", "dilih-1.3-rc4") || BuildVersion.Newer("dilih-1.3-rc4", "dilih-1.3") || !BuildVersion.Newer("dilih-1.3-rc5", "dilih-1.3-rc4") || BuildVersion.Newer("larpception-1.2.0-rea-super3", "larpception-1.2.0") || !BuildVersion.Newer("darner-2026.12.12.03", "darner-2026.12.11.02") || BuildVersion.Newer("popstar-2026.12.09.1", "popstar-rr") || BuildVersion.Newer("popstar-rr-plus", "popstar-rr") || BuildVersion.Newer("legend-0.2.1", "vodka-0.2.0")) throw new Exception("build versions: a wrong order");
                {   // the guard on our own build: a drop past the allowance is worse, a gap inside it is ok
                    var gw = Guard.Higher("fps", 36.0, 37.5, 0.75); var go = Guard.Higher("fps", 37.2, 37.5, 0.75); var gs = Guard.Lower("stutters", 4, 0, 1);
                    if (gw.Verdict != "worse" || go.Verdict != "ok" || gs.Verdict != "worse" || !Guard.Overall(new[] { go, Guard.Lower("stutters", 0, 0, 1) }).StartsWith("ok") || !Guard.Overall(new[] { gw }).StartsWith("worse")) throw new Exception("guard: a wrong verdict");
                }
                {   // the storage limit: the oldest go first, the run's own stay, and what cannot fit is refused
                    var d0 = new DateTime(2026, 1, 1); var fs = new List<Tuple<string, long, DateTime>> { Tuple.Create("old.etl", 4L << 30, d0), Tuple.Create("mid.etl", 4L << 30, d0.AddDays(1)), Tuple.Create("mine.etl", 1L << 30, d0.AddDays(2)) };
                    var del = Captures.ToDelete(fs, 10L << 30, 3L << 30, 100L << 30, 15L << 30, f => f == "mine.etl", out bool fits); if (!fits || del.Count != 1 || del[0] != "old.etl") throw new Exception("storage limit: oldest first");
                    Captures.ToDelete(fs, 10L << 30, 11L << 30, 100L << 30, 15L << 30, null, out fits); if (fits) throw new Exception("storage limit: over the limit must not fit");
                    Captures.ToDelete(new List<Tuple<string, long, DateTime>>(), 10L << 30, 2L << 30, 16L << 30, 15L << 30, null, out fits); if (fits) throw new Exception("storage limit: a nearly full drive must not fit");
                }
                var chg = BuildMap.Changes(new Dictionary<string, double> { ["host: reflections"] = 3.0, ["x"] = 2.0 }, new Dictionary<string, double> { ["host: reflections"] = 4.5, ["x"] = 2.01 }, new[] { "- Reworked the reflection pass for quality", "- Fixed audio crackle" });
                if (chg.Count != 1 || Math.Abs(chg[0].ChangeMs - 1.5) > 1e-9 || chg[0].Notes.Count != 1 || !chg[0].Notes[0].Contains("reflection")) throw new Exception("changes");
                if (BuildMap.Page("ours", t, new Dictionary<string, Tuple<string, double>> { ["ours"] = Tuple.Create("a", 30.0), ["theirs"] = Tuple.Create("b", 29.0) }).Count < 10) throw new Exception("page");
            });
            step("settings explorer verdict", () =>
            {
                var cpu = Agent.ExploreVerdict(new List<Tuple<string, double[]>> { Tuple.Create("0.3333", new[] { 30.5, 30.9 }), Tuple.Create("0.6667", new[] { 30.0, 30.4 }) });
                if (!Convert.ToString(cpu["held_back_by"]).StartsWith("The CPU")) throw new Exception("cpu: " + cpu["held_back_by"]);
                var card = Agent.ExploreVerdict(new List<Tuple<string, double[]>> { Tuple.Create("1280x720", new[] { 60.0, 61.0 }), Tuple.Create("2560x1440", new[] { 30.0, 30.4 }) });
                if (!Convert.ToString(card["held_back_by"]).StartsWith("The graphics card") || !Convert.ToString(card["verdict"]).StartsWith("REAL")) throw new Exception("card: " + card["held_back_by"] + " / " + card["verdict"]);
                var noise = Agent.ExploreVerdict(new List<Tuple<string, double[]>> { Tuple.Create("on", new[] { 30.0, 31.0 }), Tuple.Create("off", new[] { 30.4, 30.8 }) });
                if (!Convert.ToString(noise["verdict"]).StartsWith("NOISE") || noise.ContainsKey("held_back_by")) throw new Exception("noise: " + noise["verdict"]);
            });
            // the graphics cards (any maker): listed, and a reading's row has every column of the card file, with the right units
            step("graphics cards", () =>
            {
                var cs = Gpu.Cards(); if (!cs.Any(c => !c.Software)) throw new Exception("no graphics card found");
                var c0 = cs.First(c => !c.Software); var row = Gpu.Row(DateTime.Now, Gpu.Read(c0), c0);
                if (row.Split(',').Length != Gpu.Columns.Split(',').Length) throw new Exception("a reading's row does not match the columns");
                if (Gpu.NvVersion("32.0.15.6094") != "560.94") throw new Exception("NVIDIA driver numbering");
                var tmp = Lab.R("selftest-gpu.csv"); File.WriteAllText(tmp, Gpu.Columns + "\r\n" + row + "\r\n"); var t = Telemetry.Load("", tmp); try { File.Delete(tmp); } catch { }
                if (!t.NCols.Contains("clocks.current.graphics") || !t.NCols.Contains("power.kind")) throw new Exception("the card file's columns are not read as nvidia-smi's");
            });
            // AMD's profiler: the CLI's arguments as AMD's manual has them, its own leaderboard, its queue key, offered only with an AMD card
            step("radeon gpu profiler", () =>
            {
                var a = Rgp.Args(@"C:\g\victory.exe", @"C:\r\x.rgp");
                if (a != "--mode profiling --process \"victory\" --output \"C:\\r\\x.rgp\" --rgp-capture-mode frame") throw new Exception("CLI arguments: " + a);
                if (!RunTools.KeysFor("RGP").Contains("RGP=1") || !RunTools.ToolKey.IsMatch("RGP=1")) throw new Exception("queue key");
                if (RunTools.SetName(new[] { "RGP", "PIX", "WPR" }) != "WPR + PIX + RGP") throw new Exception("tool set order");
                if (!RunTools.IsCapture("rgp") || RunTools.Offered("rgp") != Rgp.CardIsAmd()) throw new Exception("offered only with an AMD card");
                if (!System.Text.RegularExpressions.Regex.IsMatch("https://gpuopen.com/download/RadeonDeveloperToolSuite-2026-10-02-1872.zip", Tools.Get("rgp").LinkPattern)) throw new Exception("download link pattern");
            });
            step("env block", () => { var b = LabProc.EnvBlock(new Dictionary<string, string> { ["VICTORY_X"] = "1" }); if (!b.Contains("VICTORY_X=1")) throw new Exception("bad"); });
            step("compiling told by busy threads and shader caches", () =>
            {
                // as recorded (VODKA 0.7.3, 15 Dec 2026): compiling with two workers = 20% of a 12-thread PC, bursty writes; a start screen waiting = 4%
                Func<double, double, string> st = (cpu, threads) => GameWatch.Classify(Enumerable.Range(0, 11).Select(i => new GameSample { T = i * 2, Window = true, Cpu = cpu, Threads = threads, Gpu = 44, Vram = 1450, Write = 0.05 }).ToList(), new double[] { 0, 0, 0, 0, 0, 0 });
                if (st(20, 12) != "compiling") throw new Exception("2.4 busy threads: " + st(20, 12));
                if (st(4, 12) != "menu") throw new Exception("0.5 busy threads: " + st(4, 12));
                if (st(4, 64) != "compiling" || st(1, 64) != "menu") throw new Exception("threads, not a share of the PC: 64 threads");
                // a program's switch names lie end to end; PIPELINE_WORKERS must be told apart from IN_WORLD_PIPELINE_WORKERS
                var exe = Path.Combine(Path.GetTempPath(), "ltl-selftest-switches.bin");
                File.WriteAllBytes(exe, System.Text.Encoding.ASCII.GetBytes("\0LARP_LAZY_PIPELINESLARP_IN_WORLD_PIPELINE_WORKERS\0LARP_DSTORAGE_WORKERS\0"));
                var sw = BuildMap.SwitchesIn(exe, "LARP_");
                if (!sw.Contains("LARP_IN_WORLD_PIPELINE_WORKERS") || sw.Contains("LARP_PIPELINE_WORKERS") || !sw.Contains("LARP_LAZY_PIPELINES")) throw new Exception("switches: " + string.Join(" ", sw));
                File.Delete(exe);
                // a file written in a watched cache folder is seen
                var dir = Path.Combine(Path.GetTempPath(), "ltl-selftest-cache"); Directory.CreateDirectory(Path.Combine(dir, "sub"));
                using (var cw = new CacheWatch(new[] { dir, Path.Combine(dir, "missing") }))
                {
                    if (!cw.Watching || cw.Folders.Count != 1 || cw.QuietSeconds != null) throw new Exception("watch start");
                    File.WriteAllText(Path.Combine(dir, "sub", "p.bin"), "x"); for (int i = 0; i < 40 && cw.QuietSeconds == null; i++) System.Threading.Thread.Sleep(50);
                    if (cw.QuietSeconds == null || cw.QuietSeconds.Value > 5) throw new Exception("a cache write was not seen");
                }
                Directory.Delete(dir, true);
                // not shaders: the DirectStorage cache, logs, and null/empty paths
                if (!CacheWatch.NotShaders(@"E:\c\larp\cache\dstorage\data.bin") || !CacheWatch.NotShaders(@"E:\c\vodka.log") || !CacheWatch.NotShaders(@"E:\c\run.err") || !CacheWatch.NotShaders(null) || !CacheWatch.NotShaders("")) throw new Exception("dstorage, logs and empty paths must not count");
                if (CacheWatch.NotShaders(@"E:\c\larp\cache\pipelines\blobs\00\0fed78") || CacheWatch.NotShaders(@"C:\u\NVIDIA\DXCache\a_b.toc")) throw new Exception("shader files must count");
                var dir2 = Path.Combine(Path.GetTempPath(), "ltl-selftest-cache2"); Directory.CreateDirectory(Path.Combine(dir2, "dstorage"));
                using (var cw = new CacheWatch(new[] { dir2 })) { File.WriteAllText(Path.Combine(dir2, "dstorage", "data.bin"), "x"); System.Threading.Thread.Sleep(400); if (cw.QuietSeconds != null) throw new Exception("a dstorage write was counted"); }
                Directory.Delete(dir2, true);
            });
            step("frame gen log and driver caches", () =>
            {
                if (FrameGen.FromLog(new[] { "frame generation: 1 generated to each frame" }) == null) throw new Exception("active frame gen missed");
                if (FrameGen.FromLog(new[] { "frame generation available: up to 3x", "frame generation: off" }) != null) throw new Exception("inactive frame gen flagged");
                foreach (var v in new[] { "nvidia", "amd", "intel", "other" }) { var d = Gpu.DriverCacheDirs(new Card { Vendor = v }); if (d.Any(x => !Directory.Exists(x))) throw new Exception("non-existent cache dir for " + v); }
            });
            log.Add(bad == 0 ? "ALL OK" : bad + " FAILED");
            U.Write(Lab.R("selftest.txt"), string.Join("\r\n", log) + "\r\n");
            return bad;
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

        void SafeRefresh() { try { Refresh(); } catch (Exception ex) { TB("HeaderInfo").Text = "refresh error: " + ex.Message; } }

        void Tick()
        {
            try { DoAgentRequests(); } catch { }
            if (restarting) return;
            PlayRequests(); ContinueToast();
            if (playProc != null && playProc.HasExited)
            {
                playProc = null; Runner.PlayEnded();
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
        class Row { public string Label, Mode, Build, Why, When, Pic, Method, ToolSet = ""; public double Fps; public double? Low; public bool Ext, OffSpot; }
        // The leaderboards show one set of capture tools at a time (RunTools: "" = plain runs); Settings.txt BoardTools.
        static string BoardSet => Lab.Get("BoardTools", "");
        List<string> boardSets = new List<string>();

        // (the first refresh after start: how long each part took, in Results\Internal\startup-timing.txt, to find what is slow)
        int refreshes; System.Diagnostics.Stopwatch rsw;
        void Mark(string what) { if (refreshes <= 5 && rsw != null) try { File.AppendAllText(Lab.R("startup-timing.txt"), $"{DateTime.Now:HH:mm:ss.fff} refresh {refreshes} {what}: {rsw.ElapsedMilliseconds} ms\r\n"); } catch { } }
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
            var ev = U.Tail(evPath, 400);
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
                    if (Lab.Get("DoneFlash", "1") != "0" && !win.IsActive) Native.Flash(new System.Windows.Interop.WindowInteropHelper(win).Handle);
                    if (Lab.Get("DoneSound", "0") == "1") System.Media.SystemSounds.Asterisk.Play();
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
            foreach (var nf in new[] { "notes.txt", "archived.txt", "baseline-label.txt" }) { try { if (File.Exists(Lab.R(nf))) stamp ^= File.GetLastWriteTimeUtc(Lab.R(nf)).Ticks * 31; } catch { } }
            var chosenSet = BoardSet; stamp ^= (long)chosenSet.GetHashCode() * 7919;   // (the board switched, here or by an agent's set_tool)
            if (stamp != resultsStamp || current != null || refChanged)
            {
            resultsStamp = stamp; refChanged = false; Data.ResetIndex();
            lock (readAsked) readAsked.Clear();   // (new results: runs not read in full before may be now)
            refKey = "";   // (the reference is gone: Compare and the fair A/B test do its job)
            var vis = new Dictionary<string, string>(); foreach (var v in U.Csv(Lab.R("visual.csv"))) vis[v.Get("label")] = v.Get("verdict");
            var rows = new List<Row>();
            foreach (var r in U.Csv(Lab.R("summary.csv")))
            {
                if (!U.TryD(r.Get("fps"), out var fps) || fps <= 0) continue;
                var label = r.Get("label"); var info = Data.Info(label);
                var pmS = Data.PmStats(label); double? low = null; string method = "built-in timer";
                if (pmS != null) { fps = pmS[0]; low = pmS[1]; method = "PresentMon"; }
                rows.Add(new Row { Label = label, ToolSet = RunTools.Of(label), Fps = fps, Low = low, Method = method, Mode = info.Mode, Build = info.Build, Why = info.Why, When = r.Get("when"), Ext = r.Get("result").StartsWith("external"), OffSpot = r.Get("result").Contains("deck was not recognised") || (r.Get("result").StartsWith("external") && !r.Get("result").Contains("from the deck") && Regex.IsMatch(label, @"^xcl|-(warm|auto)$")), Pic = vis.TryGetValue(label, out var pv) ? pv : null });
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
            runInfo = rows.GroupBy(r0 => r0.Label).ToDictionary(gr => gr.Key, gr => gr.Last()); runsRead = true;
            var ref0 = refKey == "" ? new List<Row>() : rows.Where(r => Data.GroupKey(r.Label) == refKey || (refKey.EndsWith("-r") && r.Label.StartsWith(refKey))).ToList();
            ref0 = ref0.Skip(Math.Max(0, ref0.Count - 4)).ToList(); double refMed0 = ref0.Count > 0 ? U.Median(ref0.Select(r => r.Fps)) : 0; string refMode0 = ref0.Count > 0 ? ref0[ref0.Count - 1].Mode : "";
            var idx = Data.Index();
            // One leaderboard per set of capture tools (captures cost frames: only like with like); the chosen one is shown.
            var boardable = rows.Where(r => !r.OffSpot && !Regex.IsMatch(r.Label, "warm|prewarm|profile|nsys") && !Regex.IsMatch(r.Why, "first play|first start")).ToList();
            boardSets = boardable.Select(r => r.ToolSet).Concat(new[] { "", chosenSet }).Distinct().OrderBy(x => x == "" ? "" : "~" + x).ToList();
            foreach (var m0 in new[] { "S", "X" })
            {
                var sb0 = E<Button>("Set" + m0); if (sb0 == null) continue;
                // ("No tools", short: the Series S header is narrow)
                sb0.Content = (chosenSet == "" ? "No tools" : chosenSet) + "  \u25BE"; sb0.Visibility = boardSets.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                sb0.Foreground = Brush(chosenSet == "" ? "#A39AB3" : "#FFB36B");
            }
            var board = boardable.Where(r => r.ToolSet == chosenSet)
                .GroupBy(r => r.Mode + "|" + Data.GroupKey(r.Label))
                .Select(g =>
                {
                    var lows = g.Where(x => x.Low != null).Select(x => x.Low.Value).ToList(); var methods = g.Select(x => x.Method).Distinct().ToList(); var first = g.First();
                    return new { Why = g.Select(x => x.Why ?? "").LastOrDefault(x => x != "") ?? "", Low = lows.Count > 0 ? U.Median(lows) : (double?)null, Method = methods.Count == 1 ? methods[0] : "mixed timers", first.Mode, Key = Data.GroupKey(first.Label), first.Build, Med = U.Median(g.Select(x => x.Fps)), Sd = Data.Sd(g.Select(x => x.Fps)), Fpss = g.Select(x => x.Fps).ToList(), N = g.Count(), first.Ext, Labels = g.Select(x => x.Label).ToList() };
                }).ToList();
            // Noise: how much a setup's own runs differ; the usual of all setups stands in for one with a single run.
            var notes = Data.Notes(); var arch = Data.Archived();
            var sds = board.Where(b => b.Sd != null).Select(b => b.Sd.Value).ToList(); typicalNoise = sds.Count >= 3 ? Math.Max(0.2, U.Median(sds)) : 0.5;
            Func<string, string, string> noteOf = (m0, k0) => notes.TryGetValue(m0 + "|" + k0, out var nn) ? nn : "";
            foreach (var m in new[] { "S", "X" })
            {
                var every = board.Where(b => b.Mode == m).OrderByDescending(b => b.Med).ToList();
                // (only the newest version of each build is shown: an older one goes with the archived, kept, not deleted)
                var older = new HashSet<string>(every.Where(b => every.Any(o => BuildVersion.Newer(o.Build, b.Build))).Select(b => b.Key));
                int nArch = every.Count(b => arch.Contains(m + "|" + b.Key) || older.Contains(b.Key));
                var ab = E<Button>("Arch" + m); ab.Visibility = nArch > 0 ? Visibility.Visible : Visibility.Collapsed; ab.Content = showArchived ? "hide archived" : $"archived ({nArch})";
                var filter = filters[m];
                var list = every.Where(b => showArchived || !(arch.Contains(m + "|" + b.Key) || older.Contains(b.Key)))
                    .Where(b => filter == "" || (b.Key + " " + b.Build + " " + noteOf(m, b.Key)).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).Take(filter == "" ? 40 : 200).ToList();
                double top = list.Count > 0 ? list[0].Med : 1, bl = list.Count > 0 ? list[list.Count - 1].Med : 0;
                int i = 0; var items = new List<BoardRow>();
                var allRuns = list.SelectMany(b => b.Fpss).ToList(); double axLo = allRuns.Count > 0 ? allRuns.Min() : 0, axHi = allRuns.Count > 0 ? allRuns.Max() : 1; if (axHi - axLo < 1) { axLo -= 0.5; axHi += 0.5; }
                Func<double, double> ax = v => 4 + 132 * (v - axLo) / (axHi - axLo);
                foreach (var b in list)
                {
                    i++;
                    var labs = b.Labels.Where(idx.ContainsKey).Reverse().ToList(); var note = noteOf(m, b.Key); bool isRef = b.Key == Regex.Replace(refKey, "-r$", ""); bool archived = arch.Contains(m + "|" + b.Key);
                    string plain = $"{b.Build} · {b.N} run{(b.N != 1 ? "s" : "")}{(b.Method != "PresentMon" ? " · " + b.Method : "")}";
                    var dots = new GeometryGroup { FillRule = FillRule.Nonzero }; foreach (var v in b.Fpss) dots.Children.Add(new EllipseGeometry(new Point(ax(v), 9), 3, 3)); dots.Freeze();
                    double gap = b.Med - refMed0; bool vsRef = refMed0 > 0 && m == refMode0 && !isRef;
                    items.Add(new BoardRow
                    {
                        Tools = chosenSet, Rank = i, RankColor = Brush(i == 1 ? "#FFD24A" : i == 2 ? "#D5D8E0" : i == 3 ? "#CD8A4B" : "#877D98"), Name = Shown(b.Key), Fps = U.F(b.Med, "0.0"),
                        RefVisible = isRef ? Visibility.Visible : Visibility.Collapsed, BarStar = new GridLength(Math.Max(0.02, b.Med / Math.Max(top, 0.1)), GridUnitType.Star), RestStar = new GridLength(Math.Max(0, 1 - b.Med / Math.Max(top, 0.1)), GridUnitType.Star), BarOpacity = i == 1 ? 0.22 : 0.16,
                        Detail = (archived ? "archived · " : "") + (note != "" ? note : b.Build + (b.Method != "PresentMon" ? " · " + b.Method : "")), RunsText = b.N + (b.N == 1 ? " run" : " runs"), Dots = dots, Tick = ax(b.Med) - 1, NoiseText = b.Sd != null ? "±" + U.F(b.Sd.Value, "0.0") : "–",
                        VsRef = vsRef ? (100 * gap / refMed0).ToString("+0;-0;0", U.Inv) + "%" : "", VsRefColor = Brush(Math.Abs(gap) < Math.Max(b.Sd ?? typicalNoise, typicalNoise) ? "#877D98" : gap > 0 ? "#4FD1C5" : "#FF8A8A"), DetailColor = Brush(note != "" ? "#B9A4DE" : "#A39AB3"), Note = note, Archived = archived, Dim = archived ? 0.45 : 1.0,
                        Tip = $"{b.Key}\n{plain}" + (b.Why != "" ? "\n" + b.Why : "") + (note != "" ? "\nNote: " + note : "") + (b.Sd != null ? $"\nIts runs differ by about ±{U.F(b.Sd.Value, "0.0")} fps" : "\nOne run: how much it varies is not known yet") + "\n\nClick: compare. Right-click: more.",
                        Noise = b.Sd ?? typicalNoise, NoiseKnown = b.Sd != null, LowText = (b.Sd != null ? "±" + U.F(b.Sd.Value, "0.0") + " · " : "") + "low " + (b.Low != null ? U.F(b.Low.Value, "0.0") : "-"), Key = b.Key, Mode = m, Build = b.Build, Runs = b.N, Method = b.Method, Med = b.Med,
                        Low = b.Low != null ? U.F(b.Low.Value, "0.0") : "-", Labels = string.Join("|", b.Labels),
                        Bar = 3 + 43 * (b.Med - bl) / Math.Max(top - bl, 0.1), BarColor = i == 1 ? Grad("#FFA45C", "#FFC48A") : Grad("#5E4F8F", "#8E7BC4"),
                        Picture = string.Join("|", labs), PicVisible = labs.Count > 0 ? Visibility.Visible : Visibility.Hidden
                    });
                }
                // Only when something changed: refilling would remake the rows under the pointer.
                var sig = refKey + ";" + string.Join(";", items.Select(x => $"{x.Key}|{x.Fps}|{x.Low}|{x.Runs}|{x.Bar}|{x.Picture}|{x.Detail}|{x.LowText}|{x.Dim}|{x.VsRef}|{x.Tick}"));
                var lv = E<ItemsControl>(m == "S" ? "BoardS" : "BoardX");
                if (!(lv.Tag is string ts && ts == sig)) { lv.ItemsSource = items; lv.Tag = sig; remark = true; }
            }
            // Recent tests: runs of one setup made in a row are one line.
            var groups = new List<List<Row>>();
            foreach (var r in rows.Skip(Math.Max(0, rows.Count - 120)))
            {
                if (groups.Count > 0 && groups[groups.Count - 1][0].Mode == r.Mode && groups[groups.Count - 1][0].ToolSet == r.ToolSet && Data.GroupKey(groups[groups.Count - 1][0].Label) == Data.GroupKey(r.Label)) groups[groups.Count - 1].Add(r);
                else groups.Add(new List<Row> { r });
            }
            var recent = groups.Skip(Math.Max(0, groups.Count - 30)).Select(g =>
            {
                var r = g[g.Count - 1]; double fps = U.Median(g.Select(x => x.Fps)); var withPic = g.Select(x => x.Label).Where(idx.ContainsKey).Reverse().ToList();
                return new RecentRow
                {
                    Name = Shown(g.Count > 1 ? Data.GroupKey(r.Label) : r.Label), Detail = $"{r.When} · {r.Build}" + (g.Count > 1 ? $" · {g.Count} runs" : "") + (r.ToolSet != "" ? " · " + r.ToolSet : "") + (g.All(x => x.OffSpot) ? " · not at the benchmark spot" : ""), Mode = r.Mode, Fps = U.F(fps, "0.0"), Pic = "-", Why = string.IsNullOrEmpty(r.Why) ? null : r.Why, Dim = g.All(x => x.OffSpot) || Regex.IsMatch(r.Label, "warm|prewarm") ? 0.5 : 1, ModeText = "Series " + r.Mode, ModeTip = "Run on Series " + r.Mode + " settings",
                    Range = g.Count > 1 ? U.F(g.Min(x => x.Fps), "0.0") + " – " + U.F(g.Max(x => x.Fps), "0.0") : "", RangeVisible = g.Count > 1 ? Visibility.Visible : Visibility.Collapsed,
                    ModeBg = Brush(r.Mode == "S" ? "#2A2238" : "#15292B"), ModeFg = Brush(r.Mode == "S" ? "#C6A7FF" : "#4FD1C5"),
                    Delta = refMed0 > 0 && r.Mode == refMode0 ? (fps - refMed0).ToString("+0.0;-0.0;0.0", U.Inv) : "",
                    DeltaColor = Brush(Math.Abs(fps - refMed0) < typicalNoise ? "#877D98" : fps > refMed0 ? "#4FD1C5" : "#FF8A8A"),
Labels = string.Join("|", g.Select(x => x.Label)),
                                        Picture = string.Join("|", withPic), PicVisible = withPic.Count > 0 ? Visibility.Visible : Visibility.Hidden
                };
            }).Reverse().ToList();
            E<ItemsControl>("Recent").ItemsSource = recent;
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
            if (storageFor != (current ?? "") && current == null && !storageBusy)
            {
                storageBusy = true; storageFor = "";
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        Func<string, long> size = d => { long n = 0; try { foreach (var f in new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories)) { try { n += f.Length; } catch { } } } catch { } return n; };
                        var parts = new[] { "Builds", "Cache", "Tools", "Results", "App" }.Select(n => new { n, b = size(n == "Builds" ? Lab.Builds : n == "Cache" ? Lab.Cache : n == "Tools" ? Lab.Tools : n == "Results" ? Lab.Export : Lab.AppDir) }).ToList();
                        Func<long, string> gb = b => b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0", U.Inv) + " GB" : (b / 1048576.0).ToString("0", U.Inv) + " MB";
                        storage = gb(parts.Sum(x => x.b));
                        storageTip = "On the disk, in the Test Lab's Data folder:\n" + string.Join("\n", parts.Select(x => $"{(x.n == "Builds" ? "Builds (source and built games)" : x.n == "Cache" ? "Cache (each build's shaders)" : x.n == "Tools" ? "Tools (Rust, compiler)" : x.n == "Results" ? "Results (runs, pictures, logs)" : "App")}: {gb(x.b)}")) + "\nDelete the folder and it is all gone.";
                    }
                    catch { }
                    storageBusy = false;
                });
            }
            else if (current != null) storageFor = current;
            Mark("results"); ShowBest(); Mark("Play view and cards");
            var hi = TB("HeaderInfo");
            { var ba = E<Button>("BtnAnalysis"); var want = Visibility.Visible; if (ba != null && ba.Visibility != want) ba.Visibility = want; }
            if (playProc != null && !playProc.HasExited) { hi.Text = $"playing {playName}"; }
            else hi.Text = needStart ? "tests waiting · press Start tests" : runnerDown && qFiles.Length > 0 ? "the test runner is not running" : $"{measured} runs{(isPaused ? " · paused" : "")}";
            hi.ToolTip = $"{measured} measured runs." + (storage != "" ? " Results take " + storage + "." : "") + (storageTip == "" ? "" : "\n\n" + storageTip);
            hi.Foreground = Brush(runnerDown && qFiles.Length > 0 || needStart ? "#FF8A8A" : isPaused ? "#FFB36B" : "#A39AB3");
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
            E<Button>("BtnFolder").Click += (s, e) => { var m = E<Button>("BtnFolder").ContextMenu; m.PlacementTarget = ui["BtnFolder"]; m.Placement = PlacementMode.Bottom; m.IsOpen = true; };
            menuOpen.Click += (s, e) => { Directory.CreateDirectory(Lab.Export); U.Open("explorer.exe", U.Quote(Lab.Export)); };
            menuReport.Click += (s, e) => { var rep = System.IO.Path.Combine(Lab.Export, "Report.md"); if (File.Exists(rep)) U.Open("notepad.exe", U.Quote(rep)); else Msg("No report yet: it is written after the first run.", "Report"); };
            menuCopy.Click += (s, e) => CopyReport();
            E<Button>("WinMin").Click += (s, e) => win.WindowState = WindowState.Minimized;
            E<Button>("WinMax").Click += (s, e) => win.WindowState = win.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            E<Button>("WinClose").Click += (s, e) => win.Close();
            // (no title bar of Windows' own: kept off the taskbar when maximized)
            win.MaxHeight = SystemParameters.MaximizedPrimaryScreenHeight; win.MaxWidth = SystemParameters.MaximizedPrimaryScreenWidth;
            win.StateChanged += (s, e) =>
            {
                ((FrameworkElement)win.Content).Margin = new Thickness(win.WindowState == WindowState.Maximized ? 17 : 10);
                E<Button>("WinMax").Content = win.WindowState == WindowState.Maximized ? "" : "";
            };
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
            var headTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };   // (filtered once typing pauses)
            headTimer.Tick += (s, e) => { headTimer.Stop(); var q = E<TextBox>("HeadSearch").Text; foreach (var m in new[] { "S", "X" }) if (E<TextBox>("Search" + m).Text != q) E<TextBox>("Search" + m).Text = q; };
            E<TextBox>("HeadSearch").TextChanged += (s, e) => { ui["HeadSearchHint"].Visibility = E<TextBox>("HeadSearch").Text == "" ? Visibility.Visible : Visibility.Collapsed; headTimer.Stop(); headTimer.Start(); };
            E<TextBox>("HeadSearch").KeyDown += (s, e) => { if (e.Key == Key.Escape) E<TextBox>("HeadSearch").Text = ""; };
            // narrow window: the quieter tools keep their icons, their names go to tooltips
            Action fitBar = () => { var vis = win.ActualWidth >= 1380 ? Visibility.Visible : Visibility.Collapsed; foreach (var n in new[] { "LblAnalysis", "LblResults", "LblNewBuild", "LblLab" }) if (ui[n].Visibility != vis) ui[n].Visibility = vis; };
            win.SizeChanged += (s, e) => fitBar(); fitBar();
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
            E<TabControl>("Tabs").SelectionChanged += (s, e) => { if (e.OriginalSource == ui["Tabs"]) ui["CmpBtns"].Visibility = E<TabControl>("Tabs").SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed; if (E<TabControl>("Tabs").SelectedIndex == 1) FillDiffs(); };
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
                        var mi = new MenuItem { Header = RunTools.Shown(ts), IsCheckable = true, IsChecked = ts == BoardSet };
                        mi.Click += (s2, e2) => ShowBoard(ts); menu.Items.Add(mi);
                    }
                    menu.IsOpen = true;
                };
            }
        }

        void Skip() => Runner.Skip();

        void CopyReport()
        {
            var rep = System.IO.Path.Combine(Lab.Export, "Report.md");
            if (File.Exists(rep))
            {
                Clipboard.SetText(U.Read(rep));
                Msg("Copied Report.md: this PC, how runs are measured, every build and run, and any problems. Paste it into a chat or an AI.\n\nThe logs, frame times and screenshots of each run are in the Results folder.", "Copy report");
                return;
            }
            var t = new StringBuilder();
            t.AppendLine($"**Leonida Test Lab results** ({DateTime.Now:yyyy-MM-dd})"); t.AppendLine(sysText.Replace("\n", " | "));
            foreach (var m in new[] { "S", "X" })
            {
                var items = (E<ItemsControl>("Board" + m).ItemsSource as IEnumerable<BoardRow>)?.ToList(); if (items == null || items.Count == 0) continue;
                t.AppendLine(); t.AppendLine($"**Series {m}**"); t.AppendLine("| # | Setup | Build | fps | 1% low | Runs | Timed with |"); t.AppendLine("|---|---|---|---|---|---|---|");
                foreach (var r in items.Take(12)) t.AppendLine($"| {r.Rank} | {r.Key} | {r.Build} | {r.Fps} | {r.Low} | {r.Runs} | {r.Method} |");
            }
            Clipboard.SetText(t.ToString());
            Msg("Copied: the leaderboards and this PC's details, ready to paste.", "Copy results");
        }

        void SysInfo()
        {
            string folders = $"\n\nGame folder: {Lab.GameDir}\nBuilds: {Lab.Builds}\nResults: {Lab.Results}\nTools: {Lab.Tools}";
            TB("SysInfo").Text = "Reading this PC's details..." + folders;
            // (Windows takes a second or two to answer: read in the background.)
            System.Threading.Tasks.Task.Run(() =>
            {
                try { var h = Report.Hardware(); sysText = $"CPU: {h.Get("cpu")}\nGPU: {h.Get("gpu")} (driver {h.Get("gpu_driver")})\nRAM: {h.Get("ram_gb")} GB\nOS: {h.Get("windows")}"; }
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
                try { HomeExtras(rows, best, m); } catch { }
            }
            catch { }
        }

        List<KnownBuild> allBuilds;   // (every build the menu knows, also the folders it shows as one)
        string buildsStamp; DateTime buildsAt;
        void FillBuildBox()
        {
            var box = E<ComboBox>("BuildBox");
            // (read again only when a build folder or the results changed, a build was just added, or every 5 min: reading
            // every build takes about a second, and the window stood still that long every 3 s)
            var bst = ""; try { bst = Directory.GetLastWriteTimeUtc(Lab.Builds).Ticks + "|" + resultsStamp; } catch { }
            if (box.ItemsSource != null && selectWhenAdded == null && bst == buildsStamp && (DateTime.Now - buildsAt).TotalMinutes < 5) return;
            buildsStamp = bst; buildsAt = DateTime.Now;
            // One line per build: source trees left out, folders with the same clean name as one (the one with results, else a
            // launcher); best first by its best fps on this series, never benchmarked after (a "new" tag), by name.
            allBuilds = Data.KnownBuilds();
            var fps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in BoardRows().Where(r => !r.Archived && r.Build != null)) if (!fps.TryGetValue(r.Build, out var v) || r.Med > v) fps[r.Build] = r.Med;
            double best(KnownBuild b) => fps.TryGetValue(b.Name, out var v) ? v : fps.TryGetValue(U.BuildName(b.Dir) ?? "", out var w) ? w : 0;
            var builds = allBuilds.Where(b => !b.Source).GroupBy(b => U.PrettyFull(b.Name), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(best).ThenBy(b => (b.Info ?? "").StartsWith("not benchmarked") ? 1 : 0).First()).ToList();
            foreach (var b in builds) b.New = best(b) <= 0;
            builds = builds.OrderBy(b => b.New).ThenByDescending(best).ThenBy(b => b.Title, StringComparer.OrdinalIgnoreCase).ToList();
            var sig = string.Join(";", builds.Select(b => b.Name + "|" + b.Dir + "|" + best(b)));
            if (box.Tag is string ts && ts == sig) return;
            var want = box.SelectedItem is KnownBuild sel ? sel.Dir : U.First(Lab.R("selected-build.txt"));
            box.ItemsSource = builds; box.Tag = sig;
            int i = builds.FindIndex(b => b.Dir == want);
            if (selectWhenAdded != null) { int j = builds.FindIndex(b => b.Name == selectWhenAdded); if (j >= 0) { i = j; selectWhenAdded = null; } }
            box.SelectedIndex = i >= 0 ? i : builds.Count > 0 ? 0 : -1;
            ui["BtnPlay"].IsEnabled = builds.Count > 0;
        }

        // Play: the picked build as its own launcher starts it; the player's controller, keyboard and
        // save (My save). Benchmarks wait while it is open.
        void StartPlay(KnownBuild k, string mode)
        {
            if (playProc != null && !playProc.HasExited) return;   // (one Play at a time: a second press while the first starts does nothing)
            Runner.ClearInputStubs(k.Exe);
            var mySave = Lab.MySave;
            if (!Directory.Exists(mySave))
            {
                Directory.CreateDirectory(mySave);
                var bench = Lab.BenchSave;
                if (Directory.Exists(bench)) CopyDir(bench, mySave);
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
            // the player's own play settings for this build (Play mode's PLAY SETTINGS; empty value: not passed)
            foreach (var kv in PlayOverrides(k.Name)) { if (!(kv.Key.StartsWith("VICTORY_") || kv.Key.StartsWith(eng.Env))) continue; if (kv.Value == "") psi.EnvironmentVariables.Remove(kv.Key); else psi.EnvironmentVariables[kv.Key] = kv.Value; }
            // The save folder under the build's own prefix too (bandaid and the other packs read LARP_DATA_DIR, not
            // VICTORY_DATA_DIR). A DATA_DIR from the build's play settings wins (e.g. a copy of the test save).
            var ownDir = eng.Env + "DATA_DIR";
            string playDir = null; foreach (var kv in PlayOverrides(k.Name)) if (kv.Key == ownDir && kv.Value != "") playDir = kv.Value;
            if (playDir == null) playDir = mySave;
            psi.EnvironmentVariables["VICTORY_DATA_DIR"] = playDir; psi.EnvironmentVariables[ownDir] = playDir;
            // (the cog's "Skip the intro videos")
            if (Lab.Get("SkipIntros", "0") == "1")
            {
                // A build with its own switch for it skips the videos itself; one without gets Enter pressed
                // through them (every 2 s for the first 40 s), as the benchmarks do.
                if (ExeHas(k.Exe, "VICTORY_SKIP_BINK", true)) psi.EnvironmentVariables["VICTORY_SKIP_BINK"] = "1";
                else if (!psi.EnvironmentVariables.ContainsKey("VICTORY_KEYS")) psi.EnvironmentVariables["VICTORY_KEYS"] = string.Join(",", Enumerable.Range(2, 19).Select(i => $"{i * 2}:Enter"));
            }
            // (HOME=user, from a preset: the player's own victory folder, where a launcher release keeps its warmed shaders)
            if (!k.Settings.Any(l => l.Trim().Equals("HOME=user", StringComparison.OrdinalIgnoreCase))) { var cache = eng.CacheDir(k.Folder == null ? k.Name : Engine.CacheName(k.Dir)); psi.EnvironmentVariables["LOCALAPPDATA"] = cache; }
            // (a fork that renamed its settings, LARP_ or VCRR_: every VICTORY_ setting is passed under its own name too, as
            //  the runner does: the key presses through the intro videos, the intro skip)
            if (eng.VictoryKin) foreach (var key in psi.EnvironmentVariables.Keys.Cast<string>().Where(x => x.StartsWith("VICTORY_")).ToList()) { var k2 = eng.Env + key.Substring(8); if (!psi.EnvironmentVariables.ContainsKey(k2)) psi.EnvironmentVariables[k2] = psi.EnvironmentVariables[key]; }
            foreach (var d in eng.Defaults) { var dv = d.Split(new[] { '=' }, 2); if (!psi.EnvironmentVariables.ContainsKey(dv[0])) psi.EnvironmentVariables[dv[0]] = dv[1]; }
            // The game's own log is kept (Results\Internal\play\<build>-<time>.log, the last 12), with how it ended, so a
            // crash while playing can be explained afterwards. Agents read it with get_play_log.
            string logFile = null; System.IO.StreamWriter log = null; var started = DateTime.Now; var gate = new object();
            try
            {
                var dir = Lab.R("play"); Directory.CreateDirectory(dir);
                foreach (var old in new DirectoryInfo(dir).GetFiles("*.log").OrderByDescending(x => x.LastWriteTimeUtc).Skip(11)) { try { old.Delete(); } catch { } }
                logFile = System.IO.Path.Combine(dir, $"{k.Name}-{started:yyyyMMdd-HHmmss}.log"); log = new System.IO.StreamWriter(logFile, false, new UTF8Encoding(false)) { AutoFlush = true };
                log.WriteLine($"Play: {k.Name} ({mode}), started {started:s} by Test Lab {Report.Version}"); log.WriteLine("Program: " + psi.FileName + " " + psi.Arguments);
                log.WriteLine("Settings: " + string.Join(" ", psi.EnvironmentVariables.Keys.Cast<string>().Where(x => x.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase) || x.StartsWith(eng.Env)).OrderBy(x => x).Select(x => x + "=" + psi.EnvironmentVariables[x]))); log.WriteLine();
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true; psi.CreateNoWindow = true;
            }
            catch { log = null; }
            U.FastGpu(psi.FileName);
            try { playProc = Process.Start(psi); } catch (Exception ex) { try { log?.Dispose(); } catch { } Box($"{k.Name} could not be started: {ex.Message}", "Play"); return; }
            playName = k.Name;
            if (!isPaused) { playMoved.AddRange(MoveAll(Lab.Queue, Lab.Paused)); playPaused = true; }   // (only once it runs: a failed start leaves the queue as it was)
            if (Lab.Get("MinPlay", "0") == "1") win.WindowState = WindowState.Minimized;
            Runner.PlayStarted(playProc.Id, k.Name);   // (tests queued from now on wait until it is closed; it is never closed for them)
            if (log != null)
            {
                var p = playProc; var name = k.Name; var ansi = new Regex(@"\x1b\[[0-9;]*m");
                DataReceivedEventHandler line = (s2, e2) => { if (e2.Data != null) lock (gate) { try { log.WriteLine(ansi.Replace(e2.Data, "")); } catch { } } };
                p.OutputDataReceived += line; p.ErrorDataReceived += line; p.EnableRaisingEvents = true;
                p.Exited += (s2, e2) =>
                {
                    try
                    {
                        System.Threading.Thread.Sleep(300); int secs = (int)(DateTime.Now - started).TotalSeconds; int code = 0; try { code = p.ExitCode; } catch { }
                        double cm, lim, free; string mem = ZWin.Memory(out cm, out lim, out free) ? $"Windows had {cm / 1024:0.0} of {lim / 1024:0.0} GB committed and {free / 1024:0.0} GB of RAM free" : "";
                        string end = $"Ended after {secs / 60}:{secs % 60:00} with exit code {code}" + (code == 0 ? " (closed normally)" : unchecked((uint)code) == 0xC0000005 ? " (the game crashed: access violation)" : code == -1 || code == 1 ? " (closed from outside, or by an error)" : " (not a normal close)") + ". " + mem + ".";
                        lock (gate) { log.WriteLine(); log.WriteLine(end); log.Dispose(); }
                        Runner.Event($"play: {name} {char.ToLower(end[0]) + end.Substring(1)} Log: {logFile}");
                        var lf = logFile; win.Dispatcher.BeginInvoke(new Action(() => PlayClosed(name, started, secs, code, end, lf)));
                    }
                    catch { }
                };
                try { p.BeginOutputReadLine(); p.BeginErrorReadLine(); } catch { }
            }
        }
        // Does the game's program know this setting? (its name is in the file)
        // Whether a build's program mentions a word (an option, a variable). Answers are kept in Results\Internal\exe-words.txt
        // (path|time|word=0/1), so a start reads no program; a program not yet asked about is read once for all its words.
        static Dictionary<string, bool> exeHas; static readonly object exeLock = new object(); static string exeBytesKey; static byte[] exeBytes;
        // On the window's thread a word not known yet is "no" for now: the program (up to a few hundred MB) is read on a worker
        // for every word asked meanwhile, and ExeKnown redraws what asked. wait: read now (starting a game needs the real answer).
        internal static Action ExeKnown; static readonly Dictionary<string, HashSet<string>> exeAsk = new Dictionary<string, HashSet<string>>();
        internal static bool ExeHas(string exe, string word, bool wait = false)
        {
            try
            {
                lock (exeLock)
                {
                    if (exeHas == null)
                    {
                        exeHas = new Dictionary<string, bool>();
                        try { foreach (var l in File.ReadAllLines(Lab.R("exe-words.txt"))) { int e = l.LastIndexOf('='); if (e > 0) exeHas[l.Substring(0, e)] = l.EndsWith("1"); } } catch { }
                    }
                    var stamp = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks; var key = stamp + "|" + word; if (exeHas.TryGetValue(key, out var known)) return known;
                    if (!wait && Application.Current?.Dispatcher.CheckAccess() == true)
                    {
                        bool first = !exeAsk.TryGetValue(exe, out var words); if (first) exeAsk[exe] = words = new HashSet<string>(); words.Add(word);
                        if (first) System.Threading.Tasks.Task.Run(() =>
                        {
                            System.Threading.Thread.Sleep(50);   // (the words the same redraw asks for, read in one go)
                            HashSet<string> all; lock (exeLock) { all = exeAsk[exe]; exeAsk.Remove(exe); }
                            foreach (var x in all) try { ExeHas(exe, x, true); } catch { }
                            Application.Current?.Dispatcher.BeginInvoke(new Action(() => ExeKnown?.Invoke()), System.Windows.Threading.DispatcherPriority.Background);
                        });
                        return false;
                    }
                    if (exeBytesKey != stamp) { exeBytes = File.ReadAllBytes(exe); exeBytesKey = stamp; }
                    var data = exeBytes; var w = Encoding.ASCII.GetBytes(word); bool found = false;
                    for (int i = 0; i <= data.Length - w.Length && !found; i++) { if (data[i] != w[0]) continue; int j = 1; while (j < w.Length && data[i + j] == w[j]) j++; found = j == w.Length; }
                    exeHas[key] = found; try { File.AppendAllText(Lab.R("exe-words.txt"), key + "=" + (found ? "1" : "0") + "\r\n"); } catch { }
                    return found;
                }
            }
            catch { return false; }
        }
        public static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, System.IO.Path.Combine(to, System.IO.Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, System.IO.Path.Combine(to, System.IO.Path.GetFileName(d)));
        }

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
                                string mine = System.Reflection.Assembly.GetExecutingAssembly().GetName().Name, theirs = null;
                                try { theirs = System.Reflection.AssemblyName.GetAssemblyName(updateWith).Name; } catch { }
                                if (theirs != mine) { note = "not updated: that file is not a Test Lab program"; updateWith = null; break; }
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
                                        U.Append(Lab.R("agent-log.txt"), $"{DateTime.Now:s} {reqName}: analysed {n} runs of {(b == "" ? "every build" : b)}" + (showErr != null ? "; not shown: " + showErr : "") + (errs.Count > 0 ? "; errors: " + string.Join(" | ", errs.Take(3)) : ""));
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
                                switch (what) { case "add": act = AddBuildDialog; break; case "benchmark": act = BenchmarkDialog; break; case "how-benchmark": act = () => Box(HowBenchmark, "How a benchmark runs", "Queue it"); break; case "settings": act = SettingsDialog; break; case "cleanup": act = CleanupDialog; break; case "share": act = ShareCard; break; case "pictures": act = PictureSlider; break; case "tools": act = () => ToolsDialog(); break; case "first-run": act = () => FirstRunOffer(true); break; case "events": act = EventsWindow; break; case "thispc": act = ThisPcWindow; break; }
                                if (act == null) { note = "open: add, benchmark, settings, cleanup, share, pictures, tools, events, thispc or first-run, how-benchmark"; break; }
                                win.Dispatcher.BeginInvoke(act, System.Windows.Threading.DispatcherPriority.Background); note = "opening " + what; break;
                            }
                        case "slider": { double at; if (sliderAt != null && double.TryParse(Json.S(data, "at"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out at)) { sliderAt(Math.Max(0, Math.Min(1, at))); note = "divider at " + at; } else note = "no Compare pictures window open (or no \"at\")"; break; }
                        case "close": { int n = 0; foreach (Window w in Application.Current.Windows.Cast<Window>().ToList()) if (w != win && w.IsVisible) { try { w.Close(); n++; } catch { } } note = $"closed {n} windows"; break; }
                        // "click": a left click at a point of a window's picture (x, y in the pixels of the "picture" request's PNG),
                        // raised inside the app, so the person's mouse is never moved. For cards, rows and arrows; a real Button
                        // wants a real mouse (use Windows' UI Automation for those).
                        case "click":
                            {
                                var title = Json.S(data, "window") ?? win.Title; double? cx = Json.N(data, "x"), cy = Json.N(data, "y");
                                var root = Application.Current.Windows.Cast<Window>().FirstOrDefault(x => x.IsVisible && x.Title == title)?.Content as FrameworkElement;
                                var hit = root == null || cx == null || cy == null ? null : root.InputHitTest(new Point(cx.Value / 1.5, cy.Value / 1.5));
                                if (hit == null) { note = "click: window (its title), x and y (numbers, as in its picture): nothing there"; break; }
                                // (a button is pressed as a button: its own Click, the way a person's click ends)
                            DependencyObject up = hit as DependencyObject; while (up != null && !(up is System.Windows.Controls.Primitives.ButtonBase)) up = up is Visual || up is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(up) : LogicalTreeHelper.GetParent(up);
                            if (up is System.Windows.Controls.Primitives.ButtonBase bb) { typeof(System.Windows.Controls.Primitives.ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(bb, null); note = $"pressed {(bb as FrameworkElement)?.Name ?? bb.GetType().Name} in {title}"; break; }
                            foreach (var ev in new[] { Mouse.MouseDownEvent, Mouse.MouseUpEvent }) hit.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = ev });
                                note = $"clicked {hit.GetType().Name} in {title}"; break;
                            }
                        case "picture":
                            {
                                var dir = Lab.R("ui-shots"); Directory.CreateDirectory(dir); var name = Regex.Replace(Json.S(data, "name") ?? "window", @"[^A-Za-z0-9_-]", ""); int n = 0; var made = new List<string>();
                                foreach (Window w in Application.Current.Windows.Cast<Window>().ToList())
                                {
                                    if (!w.IsVisible || w.ActualWidth < 50) continue;
                                    var root = w.Content as FrameworkElement; if (root == null) continue;
                                    double sc = 1.5; var bmp = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * sc), (int)Math.Ceiling(root.ActualHeight * sc), 96 * sc, 96 * sc, PixelFormats.Pbgra32);
                                    var dv = new DrawingVisual(); using (var dc = dv.RenderOpen()) { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x10, 0x12, 0x16)), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight)); dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None }, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight)); }
                                    bmp.Render(dv);
                                    var p = System.IO.Path.Combine(dir, name + (w == win ? "-main" : "-" + (++n)) + ".png"); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp)); using (var fs = File.Create(p)) enc.Save(fs); made.Add(System.IO.Path.GetFileName(p) + " (" + w.Title + ")");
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
                U.Append(Lab.R("agent-log.txt"), $"{DateTime.Now:s} {System.IO.Path.GetFileName(f)}: {note}");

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
                    if (err != null) U.Append(Lab.R("agent-log.txt"), $"{DateTime.Now:s} update failed, restarting as it was: {err}");
                }
                try { Process.Start(new ProcessStartInfo(exe, "--wait") { UseShellExecute = true, WorkingDirectory = Lab.Root }); win.Close(); }
                catch (Exception ex) { restarting = false; U.Append(Lab.R("agent-log.txt"), $"{DateTime.Now:s} restart failed, the Test Lab goes on as it was: {ex.Message}"); EnsureRunner(false); }   // (never left half-restarted: no refresh, no tests)
            }
        }
    }

    public partial class MainUi
    {
        // Puts a newer Test Lab program in this one's place. The new file is copied in full beside it first and checked; only
        // then do two renames in one folder swap them (a running program can be renamed, not overwritten), so a copy that fails
        // part-way (a full disk, a virus scanner holding the file) never leaves a broken program. The one before is kept as
        // .old-<time>.exe until the new one runs. null: done; otherwise why nothing was changed.
        static readonly string ProgramPath = Process.GetCurrentProcess().MainModule.FileName;   // (read before any rename)
        internal static string SwapProgram(string newExe) => SwapProgram(newExe, out _);
        internal static string SwapProgram(string newExe, out string old)
        {
            old = null; var exe = ProgramPath; var folder = Path.GetDirectoryName(exe); var stem = Path.GetFileNameWithoutExtension(exe);
            var next = Path.Combine(folder, stem + ".new.exe");
            try
            {
                foreach (var o in Directory.GetFiles(folder, stem + ".old-*.exe")) try { File.Delete(o); } catch { }
                File.Copy(newExe, next, true);
                string theirs = null; try { theirs = System.Reflection.AssemblyName.GetAssemblyName(next).Name; } catch { }
                if (theirs != System.Reflection.Assembly.GetExecutingAssembly().GetName().Name || new FileInfo(next).Length != new FileInfo(newExe).Length) throw new Exception("the copied program is not whole");
                var kept = Path.Combine(folder, stem + $".old-{DateTime.Now:HHmmss}.exe");
                File.Move(exe, kept);
                try { File.Move(next, exe); } catch { File.Move(kept, exe); throw; }
                old = kept; return null;
            }
            catch (Exception ex) { try { File.Delete(next); } catch { } return ex.Message; }
        }
        // Puts it back: the program kept as .old-*.exe takes its name again (an install that could not finish).
        internal static void UnswapProgram(string old)
        {
            var exe = ProgramPath; var bad = Path.Combine(Path.GetDirectoryName(exe), Path.GetFileNameWithoutExtension(exe) + ".new.exe"); try { File.Delete(bad); } catch { }
            File.Move(exe, bad); File.Move(old, exe); try { File.Delete(bad); } catch { }
        }
    }

    public static class DictExt { public static string Get(this Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) ? Convert.ToString(v, U.Inv) : ""; }
}
