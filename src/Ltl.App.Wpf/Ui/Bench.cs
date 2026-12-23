// Benchmark mode: one sortable table (a row per build, its runs on a chevron), a fair badge per setup, head-to-head
// for A and B (with C on a ctrl-click) and their frame times, recent tests by day, and a page per test.
// The old leaderboards, Recent tests and the Compare tabs are still filled (agents, sharing and export read them): they are only hidden.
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
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        const string BgC = "#0F0D14", SurfC = "#17141E", RaisedC = "#1F1B28", LineC = "#2A2533", TxtC = "#EEE8F2", Txt2C = "#B5ACC4", Txt3C = "#7E7590", AccC = "#FFA45C", GoodC = "#4FD1A5", WarnC = "#FFB36B", BadC = "#FF7A7A", ColC = "#C9A2FF";
        Dictionary<string, Row> runInfo = new Dictionary<string, Row>(); bool runsRead;   // (toasts start once the runs and builds were read: the ones there at start are not new)
        BoardRow cmpC;   // (a third line on the frame-time chart: ctrl-click a row)
        string benchSort = "fps"; bool benchDesc = true; readonly HashSet<string> benchOpen = new HashSet<string>();
        string benchDetail; string benchSig; int benchReady;
        readonly Dictionary<string, Fair> fairs = new Dictionary<string, Fair>();

        class Fair { public bool? Ok; public string Why = ""; public Dictionary<string, bool?> State = new Dictionary<string, bool?>(); public Dictionary<string, string> Said = new Dictionary<string, string>(); public List<CmpRow> Rows = new List<CmpRow>(); public string RunDir; }
        class BuildLine { public string Build; public BoardRow Best; public List<BoardRow> Setups; public int Rank; public double Fps, Low; public double? Low01, Stutters; public int Runs; public double Noise; public bool NoiseKnown; public double? Ram, Vram; public bool Spill; public string Bound; public double BoundPct; public string Tie; public double? Lat, Smooth; }

        // ---------- data ----------
        static List<string> Timed(BoardRow r) => (r?.Labels ?? "").Split('|').Where(l => l != "" && !l.EndsWith("-warm")).ToList();
        static double? StatOf(RunFrames f, string k) => f?.Stats != null && f.Stats.TryGetValue(k, out var v) && v != null ? Convert.ToDouble(v, U.Inv) : (double?)null;
        double? SetupStat(BoardRow r, string k) => RunsStat(Timed(r), k);
        // a number of the runs' frame records, as a row shows it: the average of the runs that have it
        static double? RunsStat(IEnumerable<string> labels, string k)
        {
            var v = labels.Select(Data.FramesOf).Select(f => StatOf(f, k)).Where(x => x != null).Select(x => x.Value).ToArray();
            return v.Length == 0 ? (double?)null : Data.OfRuns(v);
        }
        // ± : half the gap between the fastest and slowest timed run of a setup (2 runs or more)
        double? Spread(BoardRow r)
        {
            var v = Timed(r).Select(Data.FramesOf).Select(f => StatOf(f, "fps_median")).Where(x => x != null).Select(x => x.Value).ToArray();
            return v.Length < 2 ? (double?)null : (v.Max() - v.Min()) / 2;
        }
        // the short tag a fair badge shows for a setting that didn't take (the whole reason is in its tooltip)
        static string FairTag(string why)
        {
            var bad = Regex.Replace(why ?? "", "^.*?: ", "").Split(',').Select(x => x.Trim()).Where(x => x != "").ToList();
            if (bad.Count == 0) return "";
            Func<string, string> tag = n => { var l = n.ToLowerInvariant(); return l.Contains("cap") || l.Contains("frame rate") ? "Cap" : l.Contains("upscal") || l.Contains("rr") || l.Contains("dlss") ? "RR" : l.Contains("blur") ? "Blur" : l.Contains("resolution") ? "Size" : l.Contains("scale") ? "Scale" : l.Contains("frame gen") ? "FG" : l.Contains("console") ? "Cons" : n.Length <= 5 ? n : n.Substring(0, 4); };
            return tag(bad[0]) + (bad.Count > 1 ? " +" + (bad.Count - 1) : "");
        }
        static Dictionary<string, string> Switches(string label)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l0 in U.Lines(Lab.R(label + "-switches.txt"))) { var l = Regex.Replace(l0.Trim('\uFEFF').Trim(), @"\s*\(from its launcher\)\s*$", ""); var p = l.Split(new[] { '=' }, 2); if (p.Length == 2 && Regex.IsMatch(p[0], @"^[A-Z0-9_]+$")) d[p[0]] = p[1].Trim(); }
            return d;
        }
        // The settings that matter at a glance, short: "DLSS RR", "60 cap", "1440p · Q 0.667", "Blur off".
        static List<string> Chips(string label)
        {
            var s = Switches(label); var o = new List<string>(); string get(string rx) => s.FirstOrDefault(kv => Regex.IsMatch(kv.Key, rx)).Value;
            var up = (get(@"(^|_)UPSCALER$") ?? "").ToLowerInvariant();
            if (up != "") o.Add(up == "dlss-rr" ? "DLSS RR" : up == "dlss" ? "DLSS" : up == "dlaa" ? "DLAA" : up == "fsr" ? "FSR" : up == "xess" ? "XeSS" : up == "off" || up == "none" ? "No upscaler" : up);
            var cap = s.FirstOrDefault(kv => Community.CapName(kv.Key)).Value; if (!string.IsNullOrEmpty(cap)) o.Add(Community.NoCap(cap) ? "Uncapped" : cap + " cap");
            var res = get(@"(^|_)RESOLUTION$"); var sc = get(@"(UPSCALER_SCALE|RENDER_SCALE)$"); string pic = "";
            var rm = Regex.Match(res ?? "", @"(\d{3,4})\s*[x×]\s*(\d{3,4})"); if (rm.Success) pic = rm.Groups[2].Value + "p";
            if (U.TryD(sc, out var scv) && up != "dlaa" && up != "off") { var nm = Math.Abs(scv - 0.6667) < 0.01 ? "Q" : Math.Abs(scv - 0.58) < 0.01 ? "B" : Math.Abs(scv - 0.5) < 0.01 ? "P" : Math.Abs(scv - 0.333) < 0.01 ? "UP" : ""; pic += (pic == "" ? "" : " ") + (nm != "" ? nm : "×" + scv.ToString("0.##", U.Inv)); }
            if (pic != "") o.Add(pic);
            var blur = get(@"MOTION_BLUR$"); if (blur != null && Regex.IsMatch(blur, "^(0|off|false)$", RegexOptions.IgnoreCase)) o.Add("Blur off");
            var fg = get(@"FRAME_GEN(ERATION)?$"); if (fg != null && Regex.IsMatch(fg, "^(1|on|true)$", RegexOptions.IgnoreCase)) o.Add("Frame gen");
            return o;
        }
        static string ChipRule(string chip) => Regex.IsMatch(chip, "cap$|^Uncapped") ? "Frame cap" : Regex.IsMatch(chip, "DLSS|DLAA|FSR|XeSS|upscaler", RegexOptions.IgnoreCase) ? "Upscaler / RR" : Regex.IsMatch(chip, @"^\d+p|^(Q|B|P|UP)$|^×") ? "Picture size" : chip == "Blur off" ? "Motion blur" : null;
        // A settings chip coloured by its check in the game's log: plain = shows in the log, amber with ⚠ = the log shows
        // it didn't apply, grey dashed = the log doesn't say (so the badge, which sums the chips, can't disagree with them).
        FrameworkElement CheckedChip(string chip, string label)
        {
            var f = label == null ? null : FairCached(label); var rule = ChipRule(chip); bool? st = null; bool known = f != null && rule != null && f.State.TryGetValue(rule, out st);
            if (!known) return Chip(chip);
            if (st == true) { var c = Chip(chip); c.ToolTip = "Asked for " + chip + "; the game's log confirms it:\n" + f.Said[rule]; return c; }
            if (st == false) { var c = Chip("⚠ " + chip, WarnC, "#33261A"); c.BorderBrush = Brush(WarnC); c.BorderThickness = new Thickness(1); c.ToolTip = "Asked for " + chip + "; the game's log shows it didn't apply:\n" + f.Said[rule]; return c; }
            var g = new Grid { Margin = new Thickness(0, 0, 4, 2), ToolTip = "Asked for " + chip + "; " + (runInfo.TryGetValue(label, out var ri) ? U.Pretty(ri.Build)[0] : "this build") + "'s log doesn't report it, so it can't be confirmed" };
            g.Children.Add(new Rectangle { Stroke = Brush("#5A5068"), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 2 }, RadiusX = 5, RadiusY = 5 });
            g.Children.Add(new Border { Padding = new Thickness(6, 1, 6, 2), Child = NoTrim(Tx(chip, 11, Txt3C)) });
            return g;
        }
        // Was the run like it says? What it asked for against what the game's own log shows (the same rules as the settings check).
        static Fair FairOf(string label)
        {
            var f = new Fair(); var dir = Report.RunDir(label); var logPath = dir == null ? null : Path.Combine(dir, "game-log.txt");
            if (logPath == null || !File.Exists(logPath)) { f.Why = "No game log was kept for this run, so its settings can't be checked."; return f; }
            f.RunDir = dir;
            // (what the game was really given, and its frames where the log is silent: as the check saved with the run)
            var whole = File.ReadAllLines(logPath);
            var r = SettingsCheck.Run(SettingsCheck.AsGiven(U.Lines(Lab.R(label + "-switches.txt")), U.Lines(Lab.R(label + "-uncapped.txt")), U.Lines(Lab.R(label + "-pack-settings.txt"))), SettingsCheck.Window(whole), Measured.OfRun(dir, label, whole));
            foreach (var i in r.Items)
            {
                if (i.Asked.Count > 0) { f.State[i.Name] = i.Ok; f.Said[i.Name] = i.Said; }
                f.Rows.Add(new CmpRow { Name = i.Name, A = i.Asked.Count > 0 ? string.Join(", ", i.Asked) : "not asked", B = i.Said == "" ? "not in the log" : i.Said, Diff = i.Ok == true ? "took effect" : i.Ok == false ? "NOT in effect" : i.Asked.Count == 0 ? "build's own" : "can't tell", DiffColor = Brush(i.Ok == true ? GoodC : i.Ok == false ? BadC : Txt3C) });
            }
            f.Ok = r.Ok; f.Why = r.Why;
            return f;
        }
        Fair FairCached(string label) { lock (fairs) return fairs.TryGetValue(label, out var f) ? f : null; }
        // A run's files (PresentMon, telemetry, memory, conditions, the game's log) are never read on the window's thread: asked
        // there, a run not read yet answers "not yet", is read in the background (all of it at once), and the view is drawn
        // again when every run asked for is in. Data.Defer is this; asked on another thread, the reads happen as before.
        readonly HashSet<string> readAsked = new HashSet<string>(); int readPending;
        string Pending() => readPending > 0 ? "…" : "–";   // (still being read, or read and not there: older runs have no PresentMon file)
        // A run that starts again or has just ended: what was read of it before is not its answer any more (Data.Forget).
        void ForgetRun(string label)
        {
            lock (memCache) memCache.Remove(label); lock (condCache) condCache.Remove(label); lock (startCache) startCache.Remove(label);
            lock (fairs) fairs.Remove(label); lock (readAsked) readAsked.Remove(label);
        }
        bool ReadLater(string label)
        {
            if (string.IsNullOrEmpty(label) || !win.Dispatcher.CheckAccess()) return false;
            if (Runner.Current != null) return true;
            lock (readAsked) if (!readAsked.Add(label)) return true;   // (asked already: in the background, or read and not kept as the run is not finished)
            System.Threading.Interlocked.Increment(ref readPending);
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    if (Runner.Current != null) { lock (readAsked) readAsked.Remove(label); return; }   // (a test started first: asked again when it is over, never left empty)
                    try { Data.FramesOf(label); } catch (Exception ex) { Diagnostics.Log("read frames", ex, label); }
                    try { DeepView.DeepOf(label); } catch { }
                    try { MemOf(label); } catch { }
                    try { CondOf(label); } catch { }
                    // (a run with no status file is not under way: its files were moved out, so there is nothing to check)
                    if (FairCached(label) == null && !Data.Done(label) && !File.Exists(Lab.R(label + "-status.txt"))) lock (fairs) fairs[label] = new Fair { Why = "Not checked: this run's files are not in the results any more." };
                    if (FairCached(label) == null && Data.Done(label)) { Fair f; try { f = FairOf(label); } catch (Exception e) { f = new Fair { Why = "Not checked: its log could not be read (" + e.Message + ")." }; } lock (fairs) fairs[label] = f; }
                }
                catch (Exception ex) { Diagnostics.Log("read benchmark details", ex, label); }
                finally
                {
                    if (System.Threading.Interlocked.Decrement(ref readPending) == 0 && !win.Dispatcher.HasShutdownStarted)
                        win.Dispatcher.BeginInvoke(new Action(() => { benchReady++; benchSig = null; cardsSig = null; if (playMode) ShowBest(); else ShowBench(); }), DispatcherPriority.Background);
                }
            });
            return true;
        }
        // ---------- the view ----------
        void ShowBench()
        {
            if (playMode) return;
            var host = E<Border>("BenchView"); if (host == null) return;
            var board = BoardRows();
            var sig = BoardSet + "|" + Series + "|" + filters[Series] + "|" + string.Join(";", board.Select(b => b.Key + b.Fps + b.Runs + b.Note + b.Archived)) + "|" + Shown(cmp[0]?.Key) + "|" + Shown(cmp[1]?.Key) + "|" + cmpC?.Key + "|" + benchSort + benchDesc + "|" + string.Join(",", benchOpen) + "|" + benchDetail + "|" + benchReady + "|" + ((E<ItemsControl>("Recent").ItemsSource as List<RecentRow>)?.FirstOrDefault()?.Labels) + "|" + sayBlock.Text + "|" + (int)win.ActualWidth / 40;
            // (and the queue the right rail shows: what is queued, paused or running now)
            try { sig += "|" + string.Join(",", Lab.QueueFiles(Lab.Queue).Select(Path.GetFileName)) + "|" + (Directory.Exists(Lab.Paused) ? string.Join(",", Directory.GetFiles(Lab.Paused, "*.txt").Select(Path.GetFileName)) : "") + "|" + Runner.Current; } catch { }
            if (sig == benchSig) return; benchSig = sig;
            if (benchDetail != null) { host.Child = DetailPage(benchDetail); return; }
            bool h2h = cmp[0] != null || cmp[1] != null;
            double beside = h2h ? Math.Max(340, Math.Min(460, win.ActualWidth * 0.3)) : railShut ? 26 : 250; tableRoom = win.ActualWidth - beside - (h2h ? 71 : 63);   // (less the margins and the scroll bar)
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(beside) });
            // the leaderboard, and the tools under it, scroll together
            dashBeside = !h2h && win.ActualWidth >= 1900;
            Panel left;
            if (dashBeside)
            {
                var lg = new Grid(); lg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); lg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) }); lg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var tv = TableView(board); lg.Children.Add(tv); var db = Dashboard(); Grid.SetColumn(db, 2); ((FrameworkElement)db).Margin = new Thickness(0, 46, 0, 12); lg.Children.Add(db); left = lg;
            }
            else { var st = new StackPanel(); st.Children.Add(TableView(board)); Mark("   table"); st.Children.Add(Dashboard()); Mark("   dashboard"); left = st; }
            var table = Plain(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Child = left, Padding = new Thickness(0, 0, 12, 0) } }); table.Margin = new Thickness(0, 0, h2h ? 20 : 12, 0); g.Children.Add(table);
            var side = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Padding = new Thickness(0, 0, h2h ? 12 : 6, 0), Child = h2h ? HeadToHead() : railShut ? RailStrip() : Timeline() } };
            Mark("   rail"); var sc = cmp[0] != null || cmp[1] != null ? Card(side) : Plain(side); Grid.SetColumn(sc, 1); g.Children.Add(sc);
            host.Child = g;
        }
        // Fewer boxes: only what groups something (head to head) gets a surface; the rest is set apart by space.
        static Border Plain(UIElement child) => new Border { Padding = new Thickness(4, 10, 4, 0), Child = child };
        Border Card(UIElement child) => new Border { Background = Brush(SurfC), BorderBrush = Brush(LineC), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12), Child = child };
        static TextBlock Tx(string text, double size = 13, string color = TxtC, FontWeight? w = null) => new TextBlock { Text = text, FontSize = size, Foreground = Brush(color), FontWeight = w ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        static TextBlock Caps(string text) { var t = Tx(text.ToUpperInvariant(), 11, Txt3C, FontWeights.SemiBold); return t; }
        static TextBlock Num(string text, double size = 13, string color = TxtC, FontWeight? w = null) { var t = Tx(text, size, color, w); t.HorizontalAlignment = HorizontalAlignment.Right; t.TextAlignment = TextAlignment.Right; Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular); return t; }
        // An empty state: one short line, and an action where the page has no button for it already.
        UIElement Empty(string line, string action = null, Action click = null)
        {
            var sp = new StackPanel { Margin = new Thickness(4, 28, 4, 0), HorizontalAlignment = HorizontalAlignment.Left };
            sp.Children.Add(Tx(line, 13, Txt2C)); if (action == null) return sp; var b = Flat(action, null, click, null, true); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 12, 0, 0); sp.Children.Add(b);
            return sp;
        }
        static TextBlock NoTrim(TextBlock t) { t.TextTrimming = TextTrimming.None; return t; }
        Border Chip(string text, string fg = Txt2C, string bg = RaisedC) => new Border { Background = Brush(bg), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 4, 2), Child = NoTrim(Tx(text, 11, fg)) };
        Button Flat(string text, string icon, Action click, string tip = null, bool primary = false)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            if (icon != null) sp.Children.Add(new TextBlock { Text = icon, FontFamily = LabFont.Icons, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, text == "" ? 0 : 6, 0), Foreground = Brush(primary ? "#17131F" : Txt2C) });
            if (text != "") sp.Children.Add(new TextBlock { Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush(primary ? "#17131F" : TxtC), FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal });
            var b = new Button { Style = (Style)win.FindResource("Tool"), Content = sp, Height = 30, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 0), ToolTip = tip, Background = Brush(primary ? AccC : RaisedC) };
            b.Click += (s, e) => click(); return b;
        }

        // The table: rank, picture, build (its best setup and settings under it), fps, 1% low, 0.1% low, stutters, ±, runs, fair.
        static readonly string[] Cols = { "rank", "pic", "build", "fps", "low", "low01", "stut", "noise", "smooth", "lat", "ram", "vram", "bound", "runs", "fair", "chev" };
        static readonly double[] ColW = { 34, 66, -1, 84, 60, 68, 64, 54, 62, 62, 56, 60, 58, 46, 78, 28 };
        // Columns that go, in this order and one at a time, when there is no room for them all (they are in the row's tooltip).
        static readonly string[] Spare = { "smooth", "lat", "runs", "low01", "bound", "vram", "ram", "stut" };
        double buildMin = 230;   // (the build's own column gives way last, so "Fair" and the arrow stay in view)
        HashSet<string> left = new HashSet<string>();
        internal static HashSet<string> LeftOut(double room, bool noise)
        {
            var o = new HashSet<string>(); if (!noise) o.Add("noise");
            foreach (var c in Spare) if (Needs(o) > room) o.Add(c);
            return o;
        }
        internal static double Needs(HashSet<string> without) => Cols.Select((c, i) => without.Contains(c) ? 0 : ColW[i] < 0 ? 230 : ColW[i]).Sum();
        double tableRoom = 1200;
        string NotShown(BuildLine ln)
        {
            string f(double? v, string how, string unit) => v == null ? "–" : U.F(v.Value, how) + unit;
            var say = new Dictionary<string, string> { ["low01"] = "0.1% low " + f(ln.Low01, "0.0", ""), ["smooth"] = "smooth " + f(ln.Smooth, "0", "%"), ["lat"] = "latency " + f(ln.Lat, "0", " ms"), ["runs"] = ln.Runs + (ln.Runs == 1 ? " run" : " runs"),
                ["bound"] = "bound " + (string.IsNullOrEmpty(ln.Bound) ? "–" : ln.Bound), ["vram"] = "VRAM " + f(ln.Vram, "0.0", " GB"), ["ram"] = "RAM " + f(ln.Ram, "0.0", " GB"), ["stut"] = "stutters " + f(ln.Stutters, "0", "") };
            var o = say.Where(x => left.Contains(x.Key)).Select(x => x.Value).ToList(); return o.Count == 0 ? "" : "\n" + string.Join(" · ", o);
        }
        bool ColHidden(string c) => (c == "noise" && !showNoise) || left.Contains(c);
        Grid ColGrid()
        {
            var g = new Grid(); for (int i = 0; i < ColW.Length; i++) { var w = ColHidden(Cols[i]) ? 0 : ColW[i]; g.ColumnDefinitions.Add(w < 0 ? new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star), MinWidth = buildMin } : w == 0 || Cols[i] == "rank" || Cols[i] == "pic" || Cols[i] == "chev" ? new ColumnDefinition { Width = new GridLength(w) } : new ColumnDefinition { Width = new GridLength(w / 60.0, GridUnitType.Star), MinWidth = w }); }
            return g;
        }
        bool showNoise = true;   // (the ± column only when some build has 2 or more runs of one setup)
        void Put(Grid g, UIElement e, string col) { Grid.SetColumn(e, Array.IndexOf(Cols, col)); if (ColHidden(col)) e.Visibility = Visibility.Collapsed; g.Children.Add(e); }
        UIElement TableView(List<BoardRow> board)
        {
            showNoise = board.Any(b => Spread(b) != null || b.NoiseKnown); double room = dashBeside ? (tableRoom - 24) / 2 : tableRoom; left = LeftOut(room, showNoise); buildMin = Math.Max(150, Math.Min(230, 230 - (Needs(left) - room)));
            var dock = new DockPanel();
            // title
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; DockPanel.SetDock(head, Dock.Top);
            
            // Deck spin | Camera flight: two kinds of test, never on one leaderboard. The picker beside it chooses within
            // the kind: the set of capture tools for the deck spin, the route for a camera flight.
            var selected = BoardSet; bool flight = IsFlightBoard(selected);
            var mine = boardSets.Where(set => IsFlightBoard(set) == flight && set != NoFlights).ToList();
            var picker = new Button { Content = BoardPart(selected) + "  ▾", Style = (Style)win.FindResource("Tool"), MaxWidth = 320,
                ToolTip = flight ? "Choose the camera flight's route" : "Choose the set of capture tools (each set has a leaderboard of its own)",
                Visibility = mine.Count > 1 ? Visibility.Visible : Visibility.Collapsed };
            picker.Click += (s, e) =>
            {
                var menu = new ContextMenu { PlacementTarget = picker };
                foreach (var set in mine)
                {
                    var item = new MenuItem { Header = BoardPart(set), IsCheckable = true, IsChecked = set == BoardSet };
                    item.Click += (sender, args) => { benchSig = null; ShowBoard(set); };
                    menu.Items.Add(item);
                }
                Shell.OpenMenu(menu);
            };
            DockPanel.SetDock(picker, Dock.Right);
            head.Children.Add(picker);
            var title = Tx("Leaderboard", 20, TxtC, FontWeights.SemiBold); title.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(title, Dock.Left); head.Children.Add(title);
            var kinds = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var (label, isFlight) in new[] { ("Deck spin", false), ("Camera flight", true) })
            {
                var tab = new RadioButton { Content = label, Style = (Style)win.FindResource("ModeTab"), IsChecked = flight == isFlight,
                    ToolTip = isFlight ? "Camera flight: the camera flies a set route over the city. Run a test > Test > Camera flight"
                                       : "Deck spin: the camera turns on the deck of Jason's house" };
                // (no GroupName: the pair is one group by its panel. By name, the tabs of the view being replaced were in it too, and on Linux took the light from the new one)
                tab.Checked += (s, e) => { if (isFlight != IsFlightBoard(BoardSet)) { benchSig = null; ShowKind(isFlight); } };
                kinds.Children.Add(tab);
            }
            head.Children.Add(new Border { Background = Brush("#211B2B"), CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Height = 32,
                Margin = new Thickness(16, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Child = kinds });
            // (the community board is the website: the way to it from the page that makes its results)
            var site = Flat("Community results", "\uE774", () => U.Open(CommunitySite), "How builds run on other PCs: the community leaderboard on the web, " + CommunitySite + "\nYour own fair runs go there when Settings > Share my benchmark results is on");
            DockPanel.SetDock(site, Dock.Right); head.Children.Insert(1, site);
            if (BaselineWatch.Setup != "")
            {
                var watch = Flat("Baseline watch", "\uE7BA", () => ShowLabText("Baseline watch", () =>
                    BaselineWatch.LastFinding == "" ? "Waiting for a finished benchmark." : BaselineWatch.LastFinding));
                watch.ToolTip = "Baseline setup " + BaselineWatch.Setup;
                DockPanel.SetDock(watch, Dock.Right);
                head.Children.Insert(1, watch);
            }
            dock.Children.Add(head);
            // header row (click: sort)
            var hg = ColGrid(); hg.Height = 28; DockPanel.SetDock(hg, Dock.Top);
            var hb = new Border { Child = hg, BorderBrush = Brush(LineC), BorderThickness = new Thickness(0, 0, 0, 1), ToolTip = "Click a row: A, then B · Ctrl-click: C · right-click: more · click a heading: sort" }; DockPanel.SetDock(hb, Dock.Top);
            foreach (var c in new[] { Tuple.Create("rank", "#", "fps", "Rank by fps"), Tuple.Create("build", "BUILD", "build", "The build, its best setup and what it ran with"), Tuple.Create("fps", "MEDIAN FPS", "fps", "Median fps of a run: the middle frame of its timed seconds. A build's row shows the average of all its runs: open the row to see each one"), Tuple.Create("low", "1% LOW", "low", "fps of the slowest 1% of frames (the average of its runs)"), Tuple.Create("low01", "0.1% LOW", "low01", "fps of the slowest 0.1% of frames (the average of its runs)"), Tuple.Create("stut", "STUTTERS", "stut", "Frames over twice the median frame time, per run (the average of its runs)"), Tuple.Create("noise", "±", "noise", "How much its runs differ (fps)"), Tuple.Create("ram", "RAM", "ram", "The game's RAM while timed, GB (median of its runs)"), Tuple.Create("vram", "VRAM", "vram", "The game's video memory while timed, GB (median of its runs). Amber: the card is nearly full"), Tuple.Create("smooth", "SMOOTH", "smooth", "Frames within ±10% of the median frame time: higher is steadier (its best setup)"), Tuple.Create("lat", "LATENCY", "lat", "PC latency in ms (approx where input is not measured): from the game handing over a frame until it is on screen. Lower is better"), Tuple.Create("bound", "BOUND", "bound", "What holds it back: GPU (the card is busy almost all of each frame), CPU (the card waits for work) or mixed"), Tuple.Create("runs", "RUNS", "runs", "Timed runs"), Tuple.Create("fair", "FAIR", "fair", "Do the settings it asked for show in the game's log?") })
            {
                var key = c.Item3; bool on = benchSort == key && c.Item1 != "rank";
                var t = c.Item1 == "build" || c.Item1 == "rank" ? Tx(c.Item2 + (on ? (benchDesc ? " ↓" : " ↑") : ""), 11, on ? TxtC : Txt3C, FontWeights.SemiBold) : Num(c.Item2 + (on ? (benchDesc ? " ↓" : " ↑") : ""), 11, on ? TxtC : Txt3C, FontWeights.SemiBold);
                if (c.Item1 == "fair") { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; }
                var hit = new Border { Background = Brushes.Transparent, Child = t, Cursor = Cursors.Hand, ToolTip = c.Item4, Padding = new Thickness(0, 0, on || c.Item1 == "build" || c.Item1 == "rank" || c.Item1 == "fair" ? 0 : 8, 0) };   // (the sort arrow stands in the gap beside the column: a narrow one cut it off)
                hit.MouseLeftButtonUp += (s, e) => { if (benchSort == key) benchDesc = !benchDesc; else { benchSort = key; benchDesc = key != "build" && key != "stut" && key != "noise" && key != "ram" && key != "vram" && key != "lat"; } Lab.Set("BenchSort", benchSort + "|" + (benchDesc ? "1" : "0")); benchSig = null; ShowBench(); };
                Put(hg, hit, c.Item1);
            }
            dock.Children.Add(hb);
            // one line per build: the average of every counted run of the build on this board, each run once (the row opens
            // to the runs); memory, latency and what bounds it stay those of its best setup
            var lines = board.GroupBy(b => b.Build).Select(gr =>
            {
                var best = gr.OrderByDescending(b => b.Med).First();
                var runs = gr.SelectMany(Timed).Distinct().ToList(); var known = runs.Select(l => runInfo.TryGetValue(l, out var ri) ? ri : null).Where(ri => ri != null).ToList();
                var fpsAll = known.Select(ri => ri.Fps).ToList(); var lowAll = known.Where(ri => ri.Low != null).Select(ri => ri.Low.Value).ToList();
                double? spread = fpsAll.Count >= 2 ? (fpsAll.Max() - fpsAll.Min()) / 2 : (double?)null;
                var ln = new BuildLine { Build = gr.Key, Best = best, Setups = gr.OrderByDescending(b => b.Med).ToList(), Fps = fpsAll.Count > 0 ? Data.OfRuns(fpsAll) : best.Med, Low = lowAll.Count > 0 ? Data.OfRuns(lowAll) : U.TryD(best.Low, out var lw) ? lw : 0, Low01 = RunsStat(runs, "fps_01pct_low"), Stutters = RunsStat(runs, "stutters"), Runs = gr.Sum(b => b.Runs), Noise = spread ?? best.Noise, NoiseKnown = spread != null || best.NoiseKnown };
                var mem = SetupMem(best); ln.Ram = mem.Item1; ln.Vram = mem.Item2; ln.Spill = mem.Item3; var mr = MiddleRun(best); var dmr = mr != null ? DeepView.DeepOf(mr) : null; ln.Lat = dmr?.LatencyMs; ln.Smooth = dmr?.SmoothPct; ln.Bound = mr == null ? null : BoundOfRun(mr, out ln.BoundPct);
                return ln;
            }).OrderByDescending(x => x.Fps).ToList();
            for (int i = 0; i < lines.Count; i++) lines[i].Rank = i + 1;
            // close calls: a build within the noise of the one above it (its runs' spread, else the usual 2%) is a tie
            for (int i = 1; i < lines.Count; i++)
            {
                double gap = lines[i - 1].Fps - lines[i].Fps, noise = Math.Max(lines[i - 1].NoiseKnown ? lines[i - 1].Noise : lines[i - 1].Fps * 0.02, lines[i].NoiseKnown ? lines[i].Noise : lines[i].Fps * 0.02);
                if (gap <= noise) lines[i].Tie = $"Within the noise of #{lines[i - 1].Rank} ({gap:0.0} fps apart, noise about ±{noise:0.0}): treat them as a tie" + (lines[i].NoiseKnown && lines[i - 1].NoiseKnown ? "" : "\n(one run: the usual 2% noise is assumed)");
            }
            benchLines = lines.ToList(); var find = filters[Series];
            lines = foundLines = find == "" ? lines : lines.Where(l => l.Setups.Any(b => (b.Key + " " + b.Build + " " + b.Note).IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();   // (after the averages and places are made: the one build found is not #1 for that)
            Func<BuildLine, double> sortBy = benchSort == "low" ? (x => x.Low) : benchSort == "low01" ? (x => x.Low01 ?? -1) : benchSort == "stut" ? (x => x.Stutters ?? 1e9) : benchSort == "noise" ? (x => x.NoiseKnown ? x.Noise : 1e9) : benchSort == "runs" ? (x => (double)x.Runs) : benchSort == "ram" ? (x => x.Ram ?? 1e9) : benchSort == "vram" ? (x => x.Vram ?? 1e9) : benchSort == "smooth" ? (x => x.Smooth ?? -1) : benchSort == "lat" ? (x => x.Lat ?? 1e9) : benchSort == "bound" ? (x => x.Bound == "GPU" ? 2 : x.Bound == "Mixed" ? 1 : x.Bound == "CPU" ? 0 : -1) : benchSort == "fair" ? (x => { var f = FairCached(Timed(x.Best).LastOrDefault() ?? ""); return f?.Ok == true ? 2 : f?.Ok == null ? 1 : 0; }) : (Func<BuildLine, double>)(x => x.Fps);
            if (benchSort == "build") lines = (benchDesc ? lines.OrderByDescending(x => U.Pretty(x.Build)[0]) : lines.OrderBy(x => U.Pretty(x.Build)[0])).ToList();
            else lines = (benchDesc ? lines.OrderByDescending(sortBy) : lines.OrderBy(sortBy)).ThenByDescending(x => x.Fps).ToList();
            var list = new StackPanel();
            double top = benchLines.Count > 0 ? benchLines.Max(x => x.Fps) : 1;
            foreach (var ln in lines) { list.Children.Add(BuildRowView(ln, top)); if (benchOpen.Contains(ln.Build)) list.Children.Add(RunsView(ln)); }
            if (lines.Count == 0) list.Children.Add(filters[Series] != ""
                ? Empty("No build matches \"" + filters[Series] + "\".", "Clear the search", () => { var hs = E<TextBox>("HeadSearch"); if (hs != null) hs.Text = ""; filters[Series] = ""; SafeRefresh(); })
                : Empty(IsFlightBoard(BoardSet) ? "No camera flights on Series " + Series + " yet." : board.Count == 0 && BoardRows().Count == 0 ? "No tests on Series " + Series + " yet." : "Nothing timed on Series " + Series + " yet."));
            dock.Children.Add(list); return dock;
        }
        UIElement BuildRowView(BuildLine ln, double top)
        {
            var b = ln.Best; bool isA = Same(cmp[0], b) || ln.Setups.Any(x => Same(cmp[0], x)), isB = Same(cmp[1], b) || ln.Setups.Any(x => Same(cmp[1], x)), isC = ln.Setups.Any(x => Same(cmpC, x));
            var g = ColGrid(); g.MinHeight = 50;
            var mark = isA ? "#F2709C" : isB ? "#4FD1C5" : isC ? ColC : null;
            var rank = Tx(ln.Rank.ToString(), 13, ln.Rank == 1 ? AccC : Txt3C, ln.Rank <= 3 ? FontWeights.SemiBold : FontWeights.Normal); rank.Margin = new Thickness(8, 0, 0, 0);
            if (ln.Tie != null) { var rk = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, ToolTip = ln.Tie }; rk.Children.Add(rank); var tie = Tx("≈", 13, Txt3C); tie.Margin = new Thickness(3, 0, 0, 0); rk.Children.Add(tie); Put(g, rk, "rank"); }
            else Put(g, rank, "rank");
            // picture 56×32 (the newest deck picture of its runs, else its colours)
            var pic = new Border { Width = 56, Height = 32, CornerRadius = new CornerRadius(5), Background = Placeholder(ln.Build), HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
            var th = BigPic(NewestDeck(ln.Setups)); if (th != null) pic.Child = new Image { Source = th, Stretch = Stretch.UniformToFill };
            Put(g, pic, "pic");
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var p = U.Pretty(ln.Build); var nt = new TextBlock { FontSize = 13, Foreground = Brush(TxtC), TextTrimming = TextTrimming.CharacterEllipsis };
            if (mark != null) nt.Inlines.Add(new Run((isA ? "A" : isB ? "B" : "C") + "  ") { Foreground = Brush(mark), FontWeight = FontWeights.Bold });
            nt.Inlines.Add(new Run(p[0]) { FontWeight = FontWeights.SemiBold }); if (p[1] != "") nt.Inlines.Add(new Run("  " + p[1]) { Foreground = Brush(Txt3C), FontSize = 11 });
            var nameLine = new DockPanel(); var sm = SystemMark(SavedResult.SystemOfRuns(ln.Best?.Labels)); DockPanel.SetDock(sm, Dock.Left); nameLine.Children.Add(sm); nameLine.Children.Add(nt); name.Children.Add(nameLine);
            // (one line: a chip that does not fit whole is left off, never cut)
            var chips = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Height = 19, ClipToBounds = true };
            chips.Children.Add(Tx(Shown(b.Key), 11, Txt3C)); ((TextBlock)chips.Children[0]).Margin = new Thickness(0, 0, 8, 0);
            var chipRun = Timed(b).LastOrDefault(); foreach (var c in Chips(chipRun ?? "")) chips.Children.Add(CheckedChip(c, chipRun));
            if (!string.IsNullOrEmpty(b.Note)) chips.Children.Add(Tx("· " + b.Note, 11, "#B9A4DE"));
            name.Children.Add(chips); Put(g, name, "build");
            // fps with a thin bar under it (against the best)
            var fp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            fp.Children.Add(Num(U.F(ln.Fps, "0.0"), 15, ln.Rank == 1 ? AccC : TxtC, FontWeights.SemiBold));
            fp.Children.Add(new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = Brush(ln.Rank == 1 ? AccC : "#4A3F5E"), Width = Math.Max(4, 50 * ln.Fps / Math.Max(top, 0.1)), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 3, 0, 0) });
            Put(g, fp, "fps");
            Func<string, TextBlock> cell = s => { var t = Num(s, 13, Txt2C); t.Margin = new Thickness(0, 0, 8, 0); return t; };
            Put(g, cell(ln.Low > 0 ? U.F(ln.Low, "0.0") : b.Low), "low"); Put(g, cell(ln.Low01 != null ? U.F(ln.Low01.Value, "0.0") : Pending()), "low01");
            var st = Num(ln.Stutters != null ? U.F(ln.Stutters.Value, "0") : Pending(), 13, ln.Stutters > 20 ? WarnC : Txt2C); st.Margin = new Thickness(0, 0, 8, 0); Put(g, st, "stut");
            var nz = Num(ln.NoiseKnown ? "±" + U.F(ln.Noise, "0.0") : "–", 13, Txt3C); nz.Margin = new Thickness(0, 0, 8, 0); nz.ToolTip = ln.NoiseKnown ? "Its runs differ by about this much" : "One run: how much it varies isn't known yet"; Put(g, nz, "noise");
            var mm = MemOf(MiddleRun(b));
            var rc = cell(ln.Ram != null ? U.F(ln.Ram.Value, "0.0") : "–"); rc.ToolTip = MemTip(mm, true); Put(g, rc, "ram");
            var vc = (TextBlock)cell(ln.Vram != null ? U.F(ln.Vram.Value, "0.0") : "–"); if (ln.Spill) vc.Foreground = Brush(WarnC); vc.ToolTip = MemTip(mm, false); Put(g, vc, "vram");
            var smc = (TextBlock)cell(ln.Smooth != null ? U.F(ln.Smooth.Value, "0") + "%" : "–"); smc.ToolTip = "Frames within ±10% of the median frame time"; Put(g, smc, "smooth");
            var lac = (TextBlock)cell(ln.Lat != null ? U.F(ln.Lat.Value, "0") : "–"); lac.ToolTip = "PC latency, ms (approx)"; Put(g, lac, "lat");
            Put(g, BoundChip(ln.Bound, ln.BoundPct), "bound");
            // (the number of runs opens the row to them too, as its arrow does: every run of the build, one a line)
            Action openRuns = () => { if (!benchOpen.Remove(ln.Build)) benchOpen.Add(ln.Build); benchSig = null; ShowBench(); };
            var runsCell = cell(ln.Runs.ToString()); runsCell.Cursor = Cursors.Hand; runsCell.Background = Brushes.Transparent; runsCell.ToolTip = benchOpen.Contains(ln.Build) ? "Hide its runs" : ln.Runs == 1 ? "Show its run" : $"Show all {ln.Runs} runs";
            runsCell.MouseLeftButtonUp += (s, e) => { e.Handled = true; openRuns(); };
            Put(g, runsCell, "runs");
            Put(g, FairBadge(Timed(b).LastOrDefault()), "fair");
            var chev = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = benchOpen.Contains(ln.Build) ? "Hide its runs" : "Show its runs", Child = new TextBlock { Text = benchOpen.Contains(ln.Build) ? "\uE70E" : "\uE70D", FontFamily = LabFont.Icons, FontSize = 11, Foreground = Brush(Txt2C), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            chev.MouseLeftButtonUp += (s, e) => { e.Handled = true; openRuns(); };
            Put(g, chev, "chev");
            var row = new Border { Child = g, BorderBrush = Brush("#221E2B"), BorderThickness = new Thickness(0, 0, 0, 1), Cursor = Cursors.Hand, CornerRadius = new CornerRadius(6), Padding = new Thickness(0, 4, 0, 4), ToolTip = b.Tip + NotShown(ln) };
            if (mark != null) { row.Background = Tint(mark, 0x16); row.BorderBrush = Brush(mark); row.BorderThickness = new Thickness(2, 0, 0, 1); }
            else { row.Background = Brushes.Transparent; row.MouseEnter += (s, e) => row.Background = Brush("#1C1824"); row.MouseLeave += (s, e) => row.Background = Brushes.Transparent; }
            row.MouseLeftButtonUp += (s, e) =>
            {
                lastPicked = b.Labels; lastPickedRun = false; var k = FindBuild(b.Build); if (k != null) E<ComboBox>("BuildBox").SelectedItem = k;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { cmpC = Same(cmpC, b) ? null : b; benchSig = null; ShowBench(); return; }
                ToggleRow(b); benchSig = null; ShowBench();
            };
            row.ContextMenu = new ContextMenu(); row.ContextMenuOpening += (s0, e0) => row.ContextMenu = RowMenu(b);   // (made when opened: it looks through the results and the queue)
            return row;
        }
        ContextMenu RowMenu(BoardRow r) => BuildMenu(r.Build, r);
        // One menu for a build, the same on a library card and a leaderboard row: Play, Run a test, Compare with,
        // Delete a build's files (to the Recycle Bin, so it can be brought back) after asking; its results stay, hidden with the archived.
        void DeleteBuild(string build, KnownBuild k, List<Tuple<string, string>> setups)
        {
            var dir = BuildFolder(k); if (dir == null) return;
            if (playProc != null && !playProc.HasExited && playName == k.Name) { Msg("Close the game first: it is being played.", "Delete build"); return; }
            if (warming == k.Name || Runner.Current != null) { Msg("Wait until the warm-up or the test going on is over.", "Delete build"); return; }
            var keep = NotOnlyThisBuild(k, dir); if (keep != null) { Msg($"{U.Pretty(build)[0]} is not deleted: {keep}.\n\nIts files are in {dir}", "Delete build"); return; }
            var bin = Os.Name == "Linux" ? "Trash" : "Recycle Bin";
            long size = 0; try { size = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch { }
            if (!Box($"Delete {U.Pretty(build)[0]} {U.Pretty(build)[1]}?\n\nIts folder ({dir}, {Bytes(size)}) goes to the {bin}, where you can restore it. Its test results are kept, hidden with the archived.", "Delete build", "Delete", true)) return;
            try
            {
                if (Os.Name == "Linux") LinuxTrash(dir);
                else Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                foreach (var a in setups) Data.ToggleArchived(a.Item1, a.Item2);
                if (playPick == build) playPicked = false; cardsSig = null; buildsStamp = null; refChanged = true; SafeRefresh();
                Toast("Build deleted", U.Pretty(build)[0] + " is in the " + bin, Txt2C, null);
            }
            catch (Exception e) { Msg("Could not delete it: " + e.Message, "Delete build"); }
        }
        // The folder that is a build: its own under Builds, whole (its program may lie deep in it, in bin or target); elsewhere the folder it was added from.
        static string BuildFolder(KnownBuild k)
        {
            if (string.IsNullOrEmpty(k?.Dir)) return null;
            var dir = Paths.In(k.Dir, Lab.Builds) ? SettingsInfo.TopDir(k.Dir) : k.Dir; return Directory.Exists(dir ?? "") ? dir : null;
        }
        // Why a build's folder may not be deleted: it holds more than that build (a program picked straight from Downloads has that whole
        // folder as its own). Null: it may.
        string NotOnlyThisBuild(KnownBuild k, string dir)
        {
            if ((k.Info ?? "").StartsWith("preset of ")) return "it is a " + k.Info + ", with no files of its own";
            bool holds(string f) => !string.IsNullOrEmpty(f) && Paths.In(f, dir);
            if (holds(Lab.Root) || holds(Lab.Data) || holds(Lab.Builds) || holds(Lab.MySave) || holds(Lab.BenchSave)) return "its folder also holds the Test Lab's files";
            if (holds(Lab.GameDir) || holds(Lab.Ps5Dir)) return "its folder also holds the game's files";
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (Path.GetDirectoryName(dir) == null || new[] { home, Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) }.Any(holds)) return "its folder also holds other files of yours";
            var other = (allBuilds ?? new List<KnownBuild>()).FirstOrDefault(b => b.Name != k.Name && U.BuildName(b.Dir) != U.BuildName(k.Dir) && holds(b.Dir));
            return other == null ? null : $"its folder also holds {U.PrettyFull(other.Name)}";
        }
        // (gio is part of GLib, which every desktop has; it says itself why it could not)
        static void LinuxTrash(string dir)
        {
            var psi = new System.Diagnostics.ProcessStartInfo("gio") { UseShellExecute = false, RedirectStandardError = true }; foreach (var a in new[] { "trash", "--", dir }) psi.ArgumentList.Add(a);
            using (var p = System.Diagnostics.Process.Start(psi)) { var said = p.StandardError.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) throw new IOException(said.Trim()); }
        }
        // Open folder, Rename, Archive; a row adds what is about that setup.
        ContextMenu BuildMenu(string build, BoardRow r)
        {
            var m = new ContextMenu(); Func<string, Action, bool, MenuItem> add = (t, a, on) => { var mi = new MenuItem { Header = t, IsEnabled = on }; mi.Click += (s, e) => a(); m.Items.Add(mi); return mi; };
            var k = FindBuild(build); var shown = U.Pretty(build)[0];
            var best = r ?? BoardRows().Where(x => x.Build == build && !x.Archived).OrderByDescending(x => x.Med).FirstOrDefault();
            add("Play", () => PlayBuild(build), k != null && Runner.Current == null);
            add("Run a test…", () => { E<ComboBox>("BuildBox").SelectedItem = k; BenchmarkDialog(); }, k != null);
            if (r != null)
            {
                add("Use this setup as the watch baseline", () => { Lab.Set("WatchBaseline", r.Key); RunExport.WriteIndex(Lab.R("baseline-watch.txt"), ""); benchSig = null; ShowBench(); Box("Watching against " + r.Key, "Baseline watch"); }, true);
                add("Check against baseline", () => ShowLabText("Baseline watch", () => BaselineWatch.Check(BaselineWatch.Setup, r.Key)), true);
            }
            var with = new MenuItem { Header = "Compare with", IsEnabled = best != null }; m.Items.Add(with);
            foreach (var o in BoardRows().Where(x => !x.Archived && x.Build != build).GroupBy(x => x.Build).Select(g => g.OrderByDescending(x => x.Med).First()).OrderByDescending(x => x.Med))
            {
                var oi = new MenuItem { Header = U.Pretty(o.Build)[0] + "   " + o.Fps + " fps" }; var other = o;
                oi.Click += (s, e) => { cmp[0] = null; cmp[1] = null; SetSlot(0, best); SetSlot(1, other); benchDetail = null; if (playMode) E<RadioButton>("ModeBench").IsChecked = true; benchSig = null; ShowBench(); };
                with.Items.Add(oi);
            }
            m.Items.Add(new Separator());
            if (playMode && k != null)
            {
                // (Play's own: the shader warm-up and the build's release notes, as beside the Play button)
                if (!string.IsNullOrEmpty(k.Exe) && WarmCmd(k.Exe) != null) add(warming == k.Name ? "Stop the warm-up" : "Warm up shaders", () => { if (warming == null) WarmShaders(k); else if (warming == k.Name) StopWarm(); }, warming == null || warming == k.Name);
                var log = Changelog(k); add("What's new", () => { if (log != null) ShowNotes("What's new in " + U.Pretty(build)[0], U.Read(log)); }, log != null);
            }
            add("Open folder", () => { var d = k?.Dir; if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) Os.Desktop.OpenFolder(d); }, !string.IsNullOrEmpty(k?.Dir));
            add(Pins().Contains(build) ? "Unpin" : "Pin to the top", () => TogglePin(build), true);
            add("Desktop shortcut", () => DesktopShortcut(build), k != null);
            add("Rename…", () => { var t = Ask($"The name shown for {build}. Empty: its own name.", "Rename", U.Names().TryGetValue(build, out var cur) ? cur : shown, "Save"); if (t == null) return; U.SetName(build, t); benchSig = null; refChanged = true; SafeRefresh(); }, true);
            var all = new[] { "X", "S" }.SelectMany(s => (E<ItemsControl>("Board" + s).ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).ToList();
            var arch = all.Where(x => x.Build == build).Select(x => Tuple.Create(x.Mode, x.Key)).Distinct().ToList(); bool isArch = all.Any(x => x.Build == build) && all.Where(x => x.Build == build).All(x => x.Archived);
            add(isArch ? "Bring back" : playMode ? "Hide" : "Archive", () => { foreach (var a in arch) if (all.First(x => x.Mode == a.Item1 && x.Key == a.Item2).Archived == isArch) Data.ToggleArchived(a.Item1, a.Item2); refChanged = true; SafeRefresh(); }, arch.Count > 0);
            if (playMode) add("Delete build…", () => DeleteBuild(build, k, arch.Where(a => !all.First(x => x.Mode == a.Item1 && x.Key == a.Item2).Archived).ToList()), BuildFolder(k) != null);
            if (r == null) return m;
            // about this setup
            m.Items.Add(new Separator());
            var last = Timed(r).LastOrDefault();
            add("Open its newest test", () => { if (last != null) { benchDetail = last; benchSig = null; ShowBench(); } }, last != null);
            add("Analysis…", () => ShowAnalysis(Report.BuildName((r.Labels ?? "").Split('|')[0])), true);
            add(Same(cmpC, r) ? "Take off the chart (C)" : "Add to the frame-time chart as C", () => { cmpC = Same(cmpC, r) ? null : r; benchSig = null; ShowBench(); }, true);
            add("Benchmark again", () => BenchAgain(r), CanAgain(r));
            add(string.IsNullOrEmpty(r.Note) ? "Add a note…" : "Change the note…", () => { var t = Ask($"A line about {r.Key}: what it changes or why it exists. Empty: no note.", "Note", r.Note, "Save"); if (t == null) return; Data.SetNote(r.Mode, r.Key, t); refChanged = true; SafeRefresh(); }, true);
            return m;
        }
        FrameworkElement FairBadge(string label, bool big = false)
        {
            var f = label == null ? null : FairCached(label);
            string text = f == null ? "…" : f.Ok == true ? "\uE73E" : f.Ok == false ? "\uE7BA" : "?", fg = f == null ? Txt3C : f.Ok == true ? GoodC : f.Ok == false ? WarnC : Txt3C;
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = text, FontFamily = f != null && f.Ok != null ? LabFont.Icons : LabFont.Family, FontSize = f?.Ok != null ? 12 : 12, Foreground = Brush(fg), VerticalAlignment = VerticalAlignment.Center });
            if (f?.Ok == false && big) sp.Children.Add(new TextBlock { Text = " " + (big ? Regex.Replace(f.Why, "^.*?: ", "") : FairTag(f.Why)), FontSize = 11, Foreground = Brush(WarnC), VerticalAlignment = VerticalAlignment.Center });
            else if (big && f != null) sp.Children.Add(new TextBlock { Text = "  " + (f.Ok == true ? "Fair: its settings show in the log" : f.Ok == null ? "Can't confirm every setting" : ""), FontSize = 13, Foreground = Brush(fg), VerticalAlignment = VerticalAlignment.Center });
            var b = new Border { Child = sp, Background = Brush(f?.Ok == true ? "#14302A" : f?.Ok == false ? "#33261A" : RaisedC), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            b.ToolTip = f == null ? "Checking…" : f.Ok == null ? f.Why : f.Why + "\n" + string.Join("\n", f.Rows.Where(r => r.Diff != "build's own").Select(r => $"{r.Name}: {r.Diff}")) + "\n\nClick: the test's page";
            if (!big) b.MouseLeftButtonUp += (s, e) => { e.Handled = true; if (label != null) { benchDetail = label; benchSig = null; ShowBench(); } };
            return b;
        }
        UIElement RunsView(BuildLine ln)
        {
            var sp = new StackPanel { Margin = new Thickness(96, 2, 28, 8) };
            var labels = ln.Setups.SelectMany(s => (s.Labels ?? "").Split('|').Where(l => l != "").Select(l => new { l, s })).OrderByDescending(x => FileTime(x.l)).ToList();
            var hg = ColGrid(); hg.Margin = new Thickness(-96, 0, -28, 2);
            foreach (var h in new[] { Tuple.Create("build", "RUN"), Tuple.Create("fps", "MEDIAN FPS"), Tuple.Create("low", "1% LOW"), Tuple.Create("low01", "0.1% LOW"), Tuple.Create("stut", "STUTTERS"), Tuple.Create("ram", "RAM"), Tuple.Create("vram", "VRAM"), Tuple.Create("smooth", "SMOOTH"), Tuple.Create("lat", "LATENCY"), Tuple.Create("bound", "BOUND"), Tuple.Create("fair", "FAIR") })
            { var t = h.Item1 == "build" ? Tx(h.Item2, 11, Txt3C, FontWeights.SemiBold) : Num(h.Item2, 11, Txt3C, FontWeights.SemiBold); if (h.Item1 != "build" && h.Item1 != "fair") t.Margin = new Thickness(0, 0, 8, 0); if (h.Item1 == "fair") t.HorizontalAlignment = HorizontalAlignment.Center; Put(hg, t, h.Item1); }
            sp.Children.Add(hg);
            foreach (var x in labels)
            {
                var g = ColGrid(); g.Margin = new Thickness(-96, 0, -28, 0); g.Height = 30; runInfo.TryGetValue(x.l, out var ri); var fr = Data.FramesOf(x.l); bool warm = x.l.EndsWith("-warm");
                var nm = new TextBlock { FontSize = 13, Foreground = Brush(warm ? Txt3C : Txt2C), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                nm.Inlines.Add(new Run(Shown(x.l))); nm.Inlines.Add(new Run("   " + When(x.l) + (warm ? " · warm-up, not counted" : "") + (ln.Setups.Count > 1 ? " · " + Shown(x.s.Key) : "")) { Foreground = Brush(Txt3C), FontSize = 11 });
                Put(g, nm, "build");
                Func<string, TextBlock> c = s => { var t = Num(s, 13, warm ? Txt3C : Txt2C); t.Margin = new Thickness(0, 0, 8, 0); return t; };
                Put(g, c(ri != null ? U.F(ri.Fps, "0.0") : "–"), "fps"); Put(g, c(ri?.Low != null ? U.F(ri.Low.Value, "0.0") : "–"), "low");
                Put(g, c(StatOf(fr, "fps_01pct_low") is double l01 ? U.F(l01, "0.0") : "–"), "low01"); Put(g, c(StatOf(fr, "stutters") is double stv ? U.F(stv, "0") : "–"), "stut");
                var xm = MemOf(x.l); var rr = c(G(xm?.Ram)); rr.ToolTip = MemTip(xm, true); Put(g, rr, "ram"); var vv = c(G(xm?.Vram)); if (xm?.Spill == true) vv.Foreground = Brush(WarnC); vv.ToolTip = MemTip(xm, false); Put(g, vv, "vram");
                var dx = DeepView.DeepOf(x.l); Put(g, c(dx?.SmoothPct != null ? U.F(dx.SmoothPct.Value, "0") + "%" : "–"), "smooth"); Put(g, c(dx?.LatencyMs != null ? U.F(dx.LatencyMs.Value, "0") : "–"), "lat");
                Put(g, BoundChip(BoundOfRun(x.l, out var bpx), bpx), "bound");
                Put(g, FairBadge(x.l), "fair");
                var open = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Open this test's page", Child = new TextBlock { Text = "\uE8A7", FontFamily = LabFont.Icons, FontSize = 11, Foreground = Brush(Txt2C), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }; Put(g, open, "chev");
                var row = new Border { Child = g, Background = Brushes.Transparent, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(5) };
                row.MouseEnter += (s, e) => row.Background = Brush("#1C1824"); row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
                var lab = x.l; row.MouseLeftButtonUp += (s, e) => { e.Handled = true; benchDetail = lab; benchSig = null; ShowBench(); };
                sp.Children.Add(row);
            }
            return new Border { Child = sp, Background = Brush("#141119"), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 2, 0, 6) };
        }
        static DateTime FileTime(string label)
        {
            try { var idx = Data.Index(); if (idx.TryGetValue(label, out var files) && files.Count > 0) return files.Max(f => f.LastWriteTime); } catch { }
            var st = Lab.R(label + "-status.txt"); return File.Exists(st) ? File.GetLastWriteTime(st) : DateTime.MinValue;
        }
        static string Day(DateTime t) => t == DateTime.MinValue ? "Earlier" : t.Date == DateTime.Today ? "Today" : t.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : t.ToString("ddd d MMM", U.Inv);
        string When(string label) { var t = FileTime(label); return t == DateTime.MinValue ? (runInfo.TryGetValue(label, out var r) ? r.When : "") : Day(t) + " " + t.ToString("HH:mm", U.Inv); }

        // ---------- the right side: recent tests by day ----------
        bool railShut; int railCount = 10;   // the rail starts at the last 10 tests each launch
        // The right rail: recent tests, one line each (time, build, fps), then the queue. It can shut to a thin strip.
        UIElement Timeline()
        {
            var sp = new StackPanel();
            var h = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var shut = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Hide recent tests and the queue", Width = 22, Child = new TextBlock { Text = "\uE76C", FontFamily = LabFont.Icons, FontSize = 11, Foreground = Brush(Txt3C), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            shut.MouseLeftButtonUp += (s, e) => { railShut = true; Lab.Set("RailShut", "1"); benchSig = null; ShowBench(); };
            DockPanel.SetDock(shut, Dock.Right); h.Children.Add(shut);
            h.Children.Add(Tx("Recent tests", 13, TxtC, FontWeights.SemiBold)); sp.Children.Add(h);
            var recent = (E<ItemsControl>("Recent").ItemsSource as List<RecentRow>) ?? new List<RecentRow>();
            var shown = recent.Take(railCount).ToList(); string day = null;
            bool manyDays = shown.Select(r => Day(FileTime((r.Labels ?? "").Split('|').Last()))).Distinct().Count() > 1;
            if (recent.Count == 0) sp.Children.Add(Tx("No tests yet.", 11, Txt3C));
            bool firstRow = true;
            foreach (var r in shown)
            {
                var last = (r.Labels ?? "").Split('|').Last(); var t = FileTime(last); var d = Day(t);
                if (manyDays && d != day) { day = d; var c = Caps(d); c.Margin = new Thickness(0, sp.Children.Count > 1 ? 8 : 0, 0, 2); sp.Children.Add(c); }
                runInfo.TryGetValue(last, out var ri); var name = U.Pretty(ri?.Build ?? Report.BuildName(last))[0];
                var g = new Grid { Height = 24 }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(Num(t == DateTime.MinValue ? "" : t.ToString("HH:mm", U.Inv), 11, Txt3C)); ((TextBlock)g.Children[0]).HorizontalAlignment = HorizontalAlignment.Left;
                var nm = Tx(name, 13, r.Mode == "S" ? "#C6A7FF" : TxtC); nm.Opacity = r.Dim; var nmLine = new DockPanel(); var sm = SystemMark(SavedResult.SystemOfRun(last), 10); DockPanel.SetDock(sm, Dock.Left); nmLine.Children.Add(sm); nmLine.Children.Add(nm); Grid.SetColumn(nmLine, 1); g.Children.Add(nmLine);
                var f = Num(r.Fps, 13, TxtC, FontWeights.SemiBold); f.Opacity = r.Dim; f.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(f, 2); g.Children.Add(f);
                var tip = Shown(last) + (r.Mode == "S" ? " · Series S" : "") + (string.IsNullOrEmpty(r.Why) ? "" : "\n" + r.Why) + (firstRow && !string.IsNullOrEmpty(sayBlock.Text) && !sayBlock.Text.StartsWith("Pick a build") ? "\n" + sayBlock.Text : "") + "\nClick: the test's page";
                var row = new Border { Child = g, Background = Brushes.Transparent, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(5), Padding = new Thickness(4, 0, 4, 0), ToolTip = tip };
                row.MouseEnter += (s, e) => row.Background = Brush("#1C1824"); row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
                row.MouseLeftButtonUp += (s, e) => { lastPicked = r.Labels; lastPickedRun = true; benchDetail = last; benchSig = null; ShowBench(); };
                sp.Children.Add(row); firstRow = false;
            }
            if (recent.Count > 10)
            {
                var links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 4, 0, 0) };
                Func<string, Action, TextBlock> link = (s, go) => { var l = Tx(s, 11, Txt3C); l.Cursor = Cursors.Hand; l.Margin = new Thickness(0, 0, 14, 0); l.MouseEnter += (a, e) => l.Foreground = Brush(AccC); l.MouseLeave += (a, e) => l.Foreground = Brush(Txt3C); l.MouseLeftButtonUp += (a, e) => { go(); benchSig = null; ShowBench(); }; return l; };
                if (recent.Count > railCount) links.Children.Add(link("Show more", () => railCount += 10));
                if (railCount > 10) links.Children.Add(link("Show less", () => railCount = 10));
                sp.Children.Add(links);
            }
            sp.Children.Add(QueueTool());
            return sp;
        }
        UIElement RailStrip()
        {
            var b = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Show recent tests and the queue", Padding = new Thickness(0, 4, 0, 0),
                Child = new TextBlock { Text = "\uE76B", FontFamily = LabFont.Icons, FontSize = 11, Foreground = Brush(Txt3C), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top } };
            b.MouseLeftButtonUp += (s, e) => { railShut = false; Lab.Set("RailShut", "0"); benchSig = null; ShowBench(); };
            return b;
        }

        // ---------- the right side: head-to-head ----------
        UIElement HeadToHead()
        {
            var a = cmp[0]; var b = cmp[1]; var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var clear = Flat("Clear", "\uE711", () => { cmp[0] = cmp[1] = null; cmpC = null; MarkSlots(); ShowCompare(); benchSig = null; ShowBench(); }, "Unmark A, B and C"); clear.Margin = new Thickness(0); DockPanel.SetDock(clear, Dock.Right); top.Children.Add(clear);
            top.Children.Add(Tx("Head to head", 20, TxtC, FontWeights.SemiBold)); sp.Children.Add(top);
            // the two sides
            var sides = new Grid(); sides.ColumnDefinitions.Add(new ColumnDefinition()); sides.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) }); sides.ColumnDefinitions.Add(new ColumnDefinition());
            int col = 0;
            foreach (var x in new[] { Tuple.Create(a, "A", ColA), Tuple.Create(b, "B", ColB) })
            {
                var box = new Border { Background = Brush(RaisedC), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), BorderBrush = Brush(x.Item3), BorderThickness = new Thickness(0, 2, 0, 0) };
                var st = new StackPanel(); box.Child = st;
                if (x.Item1 == null) { st.Children.Add(Tx(x.Item2, 13, x.Item3, FontWeights.Bold)); st.Children.Add(new TextBlock { Text = "Click a row to mark " + x.Item2, FontSize = 13, Foreground = Brush(Txt3C), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) }); }
                else
                {
                    var p = U.Pretty(x.Item1.Build); var n = new TextBlock { FontSize = 13, Foreground = Brush(TxtC), TextTrimming = TextTrimming.CharacterEllipsis };
                    n.Inlines.Add(new Run(x.Item2 + "  ") { Foreground = Brush(x.Item3), FontWeight = FontWeights.Bold }); n.Inlines.Add(new Run(p[0]) { FontWeight = FontWeights.SemiBold });
                    var nl = new DockPanel(); var sm = SystemMark(SavedResult.SystemOfRuns(x.Item1.Labels)); DockPanel.SetDock(sm, Dock.Left); nl.Children.Add(sm); nl.Children.Add(n); st.Children.Add(nl);
                    st.Children.Add(Tx(Shown(x.Item1.Key) + " · " + x.Item1.Runs + (x.Item1.Runs == 1 ? " run" : " runs"), 11, Txt3C));
                    var f = new TextBlock { Margin = new Thickness(0, 4, 0, 0) }; Typography.SetNumeralAlignment(f, FontNumeralAlignment.Tabular);
                    f.Inlines.Add(new Run(x.Item1.Fps) { FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }); f.Inlines.Add(new Run(" median fps") { FontSize = 13, Foreground = Brush(Txt2C) }); st.Children.Add(f);
                }
                Grid.SetColumn(box, col); sides.Children.Add(box); col += 2;
            }
            sp.Children.Add(sides);
            if (a != null && b != null)
            {
                bool real; var verdict = Verdict(a, b, out real); double d = (b.Med - a.Med) / Math.Max(a.Med, 0.1) * 100;
                var v = new Border { Background = Brush(!real ? RaisedC : d >= 0 ? "#14302A" : "#3A2326"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 10, 0, 0) };
                var vt = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Brush(Txt2C) };
                vt.Inlines.Add(new Run("B " + d.ToString("+0.0;-0.0;0.0", U.Inv) + "%  ") { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(!real ? TxtC : d >= 0 ? GoodC : BadC) });
                vt.Inlines.Add(new Run(verdict));
                v.Child = vt; sp.Children.Add(v);
                if (!real && Setups.ComparisonMismatch(a, b) == null && a.Method != "RouteBench")
                {
                    var sa = Spread(a) ?? a.Med * 0.02; var sb = Spread(b) ?? b.Med * 0.02; var need = RunsNeeded(Math.Abs(b.Med - a.Med), sa, sb, a.Runs, b.Runs, out var more);
                    if (need != null)
                    {
                        var cf = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                        if (more > 0)
                        {
                            var go = Flat($"Run more", "\uE768", () => { var k = FindBuild(a.Build); if (k != null) E<ComboBox>("BuildBox").SelectedItem = k; BenchmarkDialog(); }, $"Opens Run a test for A ({U.Pretty(a.Build)[0]}); pick {Math.Min(5, more)} runs there, then the same for B");
                            DockPanel.SetDock(go, Dock.Right); cf.Children.Add(go);
                        }
                        var ct = Tx(char.ToUpper(need[0]) + need.Substring(1), 11, Txt3C); ct.VerticalAlignment = VerticalAlignment.Center; ct.ToolTip = $"From each side's run-to-run spread (A ±{sa:0.0}, B ±{sb:0.0} fps) and the gap ({Math.Abs(b.Med - a.Med):0.0} fps): runs needed for a ~95% sure answer";
                        cf.Children.Add(ct); sp.Children.Add(cf);
                    }
                }
                // every number, B against A
                FillCmpTable(); var rows = (E<ItemsControl>("CmpTable").ItemsSource as List<CmpRow>) ?? new List<CmpRow>();
                var mt = new Grid { Margin = new Thickness(0, 12, 0, 0) }; foreach (var w in new[] { 1.4, 1, 1, 0.8 }) mt.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
                int ri = 0; Action<UIElement, int, int> at = (e, r0, c0) => { Grid.SetRow(e, r0); Grid.SetColumn(e, c0); mt.Children.Add(e); };
                mt.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) }); at(Caps(""), 0, 0); at(Num("A", 11, ColA, FontWeights.Bold), 0, 1); at(Num("B", 11, ColB, FontWeights.Bold), 0, 2); at(Num("B vs A", 11, Txt3C, FontWeights.SemiBold), 0, 3);
                foreach (var r in rows)
                {
                    ri++; mt.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
                    at(Tx(r.Name, 13, Txt2C), ri, 0); at(Num(r.A, 13), ri, 1); at(Num(r.B, 13), ri, 2); at(Num(r.Diff, 13, Paint.ColorOf(r.DiffColor) == Paint.ColorOf(Brush("#A39AB3")) ? Txt3C : r.DiffColor.ToString(), FontWeights.SemiBold), ri, 3);
                }
                // memory: lower is better
                Func<BoardRow, Tuple<double?, double?, bool>> sm = SetupMem; var ma = sm(a); var mb = sm(b);
                foreach (var x in new[] { Tuple.Create("RAM GB", ma.Item1, mb.Item1), Tuple.Create("VRAM GB", ma.Item2, mb.Item2) })
                {
                    ri++; mt.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
                    at(Tx(x.Item1, 13, Txt2C), ri, 0); at(Num(G(x.Item2), 13), ri, 1); at(Num(G(x.Item3), 13), ri, 2);
                    string dtx = "", dc = Txt3C; if (x.Item2 > 0 && x.Item3 != null) { var pd = (x.Item3.Value - x.Item2.Value) / x.Item2.Value * 100; dtx = pd.ToString("+0;-0;0", U.Inv) + "%"; dc = Math.Abs(pd) < 2 ? Txt3C : pd < 0 ? GoodC : BadC; }
                    at(Num(dtx, 13, dc, FontWeights.SemiBold), ri, 3);
                }
                // from the runs' own records (the middle run of each)
                var la = MiddleRun(a); var lb2 = MiddleRun(b); var da = DeepView.DeepOf(la); var db = DeepView.DeepOf(lb2);
                foreach (var x in new[] {
                    Tuple.Create("latency ms", da?.LatencyMs, db?.LatencyMs, false, "0", da?.LatencyKind ?? db?.LatencyKind ?? ""),
                    Tuple.Create("smooth %", da?.SmoothPct, db?.SmoothPct, true, "0", "Frames within ±10% of the median frame time"),
                    // (only like with like: a chip's power (older AMD cards) is less than a whole card's, so those are not compared)
                    Tuple.Create("fps per watt", da?.PowerKind == db?.PowerKind || da?.FpsPerWatt == null || db?.FpsPerWatt == null ? da?.FpsPerWatt : null, da?.PowerKind == db?.PowerKind || da?.FpsPerWatt == null || db?.FpsPerWatt == null ? db?.FpsPerWatt : null, true, "0.00",
                        "fps for each watt the card drew" + (da?.PowerKind == "chip" || db?.PowerKind == "chip" ? " (the graphics chip's power, not the whole card's: AMD gives no more for this card)" : " (the whole card)") + (da?.PowerKind != db?.PowerKind && da?.FpsPerWatt != null && db?.FpsPerWatt != null ? ". Not shown: one card's power is the whole card's, the other's only its chip's" : "")),
                    Tuple.Create("shared GPU GB", da?.SharedMb / 1024, db?.SharedMb / 1024, false, "0.0", "The game's memory spilled out of the card into shared GPU memory (lower is better)") })
                {
                    if (x.Item2 == null && x.Item3 == null) continue;
                    ri++; mt.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
                    var nmx = Tx(x.Item1, 13, Txt2C); nmx.ToolTip = x.Item6; at(nmx, ri, 0); at(Num(F1(x.Item2, x.Item5), 13), ri, 1); at(Num(F1(x.Item3, x.Item5), 13), ri, 2);
                    string dtx = "", dc = Txt3C; if (x.Item2 > 0 && x.Item3 != null) { var pd = (x.Item3.Value - x.Item2.Value) / x.Item2.Value * 100; dtx = pd.ToString("+0;-0;0", U.Inv) + "%"; dc = Math.Abs(pd) < 2 ? Txt3C : (pd > 0) == x.Item4 ? GoodC : BadC; }
                    at(Num(dtx, 13, dc, FontWeights.SemiBold), ri, 3);
                }
                sp.Children.Add(mt);
                var dla = la != null ? DeepView.DlssOf(la) : new Dictionary<string, string>(); var dlb = lb2 != null ? DeepView.DlssOf(lb2) : new Dictionary<string, string>();
                var dlDiff = dla.Keys.Union(dlb.Keys).Where(k0 => !(dla.TryGetValue(k0, out var va) && dlb.TryGetValue(k0, out var vb) && va == vb)).ToList();
                if (dlDiff.Count > 0) { var dw = Tx("DLSS files differ: " + string.Join(" · ", dlDiff.Select(k0 => $"{k0} A {(dla.TryGetValue(k0, out var va) ? va : "none")}, B {(dlb.TryGetValue(k0, out var vb) ? vb : "none")}")), 11, WarnC); dw.TextWrapping = TextWrapping.Wrap; dw.TextTrimming = TextTrimming.None; dw.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(dw); }
            }
            // frame times of A, B (and C): one run each, the one with the middle fps
            var chartRuns = new[] { Tuple.Create(a, ColA, "A"), Tuple.Create(b, ColB, "B"), Tuple.Create(cmpC, ColC, "C") }.Where(x => x.Item1 != null).ToList();
            if (chartRuns.Count > 0)
            {
                var ch = Caps("Frame times, one run each"); ch.Margin = new Thickness(0, 16, 0, 6); sp.Children.Add(ch);
                sp.Children.Add(FrameChart(chartRuns.Select(x => Tuple.Create(MiddleRun(x.Item1), x.Item2, x.Item3 + "  " + U.Pretty(x.Item1.Build)[0])).Where(x => x.Item1 != null).ToList(), 170));
            }
            if (a != null && b != null)
            {
                // the settings that differ
                var sa = Setups.SettingsOf(a); var sb = Setups.SettingsOf(b); var keys = sa.Keys.Union(sb.Keys).Where(k => (sa.TryGetValue(k, out var x) ? x : "") != (sb.TryGetValue(k, out var y) ? y : "")).OrderBy(k => k).ToList();
                var sh = Caps(keys.Count == 0 ? "Same settings" : "Settings that differ · " + keys.Count); sh.Margin = new Thickness(0, 16, 0, 4); sp.Children.Add(sh);
                foreach (var k in keys.Take(14))
                {
                    var g = new Grid { MinHeight = 24 }; foreach (var w in new[] { 1.5, 1, 1 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
                    var kt = Tx(k, 11, Txt2C); kt.FontFamily = new FontFamily("Consolas"); kt.ToolTip = k; g.Children.Add(kt);
                    var va = Tx(sa.TryGetValue(k, out var x1) && x1 != "" ? x1 : "not set", 11, ColA); va.ToolTip = va.Text; Grid.SetColumn(va, 1); g.Children.Add(va);
                    var vb = Tx(sb.TryGetValue(k, out var x2) && x2 != "" ? x2 : "not set", 11, ColB); vb.ToolTip = vb.Text; Grid.SetColumn(vb, 2); g.Children.Add(vb);
                    sp.Children.Add(g);
                }
                if (keys.Count > 14) sp.Children.Add(Tx($"and {keys.Count - 14} more: Export has them all", 11, Txt3C));
                var btns = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
                var fair = Flat("Fair A/B test", "\uE8AB", AbTest, "Run A and B again in turns (A, B, A, B), so heat and background work hit both the same"); fair.IsEnabled = CanAgain(a) && CanAgain(b); btns.Children.Add(fair);
                btns.Children.Add(Flat("Pictures", "\uE8B9", PictureSlider, "The two deck pictures, with a slider"));
                btns.Children.Add(Flat("Share", "\uE72D", ShareCard, "A picture of A against B to share"));
                btns.Children.Add(Flat("Export", "\uEDE1", ExportCompare, "Compare.md and compare.png: every number"));
                btns.Children.Add(Flat("Copy", "\uE8C8", CopyText, "The comparison as text"));
                foreach (UIElement x in btns.Children) ((FrameworkElement)x).Margin = new Thickness(0, 0, 6, 6);
                sp.Children.Add(btns);
            }
            return sp;
        }
        static string MiddleRun(BoardRow r)
        {
            var ls = Timed(r).Select(l => new { l, f = Data.FramesOf(l) }).Where(x => x.f != null && x.f.Ms.Length > 10).OrderBy(x => StatOf(x.f, "fps_median") ?? 0).ToList();
            return ls.Count == 0 ? null : ls[ls.Count / 2].l;
        }
        // Frame time over the timed seconds: a line per run (the slowest frame of each slice, so spikes stay), stutters as dots.
        FrameworkElement FrameChart(List<Tuple<string, string, string>> runs, double height, bool fpsLines = false, bool clock = false)
        {
            var outer = new StackPanel();
            var cv = new Canvas { Height = height, ClipToBounds = true, Background = Brushes.Transparent };
            Action draw = () =>
            {
                cv.Children.Clear(); double w = cv.ActualWidth, h = cv.ActualHeight; if (w < 80) return;
                var data = runs.Select(x => new { x, f = Data.FramesOf(x.Item1) }).Where(x => x.f != null && x.f.Ms.Length > 10).ToList(); if (data.Count == 0) return;
                double x0 = 30, pw = w - x0 - 4, ph = h - 18;
                double secs = data.Max(d => d.f.Ms.Sum() / 1000.0);
                var allMs = data.SelectMany(d => d.f.Ms).OrderBy(v => v).ToArray(); double yMax = Math.Max(20, Math.Ceiling(allMs[(int)((allMs.Length - 1) * 0.999)] * 1.15 / 5) * 5);
                foreach (var t in NiceTicks(0, yMax, 4)) { double y = ph - ph * t / yMax; cv.Children.Add(new Line { X1 = x0, X2 = w - 4, Y1 = y, Y2 = y, Stroke = Brush("#241F2D"), StrokeThickness = 1 }); var lb = new TextBlock { Text = t.ToString("0", U.Inv), FontSize = 11, Foreground = Brush(Txt3C) }; Canvas.SetLeft(lb, 0); Canvas.SetTop(lb, Math.Max(0, y - 7)); cv.Children.Add(lb); }
                var unit = new TextBlock { Text = "ms", FontSize = 11, Foreground = Brush(Txt3C) }; Canvas.SetLeft(unit, 0); Canvas.SetTop(unit, ph + 3); cv.Children.Add(unit);
                foreach (var t in NiceTicks(0, secs, 5)) { double x = x0 + pw * t / Math.Max(secs, 0.1); if (x > x0 + 10 && x < w - 20) { var lb = new TextBlock { Text = t.ToString("0", U.Inv) + " s", FontSize = 11, Foreground = Brush(Txt3C) }; Canvas.SetLeft(lb, x - 8); Canvas.SetTop(lb, ph + 3); cv.Children.Add(lb); } }
                if (fpsLines) foreach (var fl in new[] { Tuple.Create(1000 / 60.0, "60 fps"), Tuple.Create(1000 / 30.0, "30 fps") })
                {
                    if (fl.Item1 >= yMax) continue; double y = ph - ph * fl.Item1 / yMax;
                    cv.Children.Add(new Line { X1 = x0, X2 = w - 4, Y1 = y, Y2 = y, Stroke = Brush("#5A5068"), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 } });
                    var lb = new TextBlock { Text = fl.Item2, FontSize = 11, Foreground = Brush(Txt3C) }; lb.Measure(new Size(200, 40)); Canvas.SetLeft(lb, w - 6 - lb.DesiredSize.Width); Canvas.SetTop(lb, y - 15); cv.Children.Add(lb);
                }
                foreach (var d in data)
                {
                    var ms = d.f.Ms; double med = U.Median(ms); int buckets = Math.Max(50, (int)pw); var pts = new PointCollection(); double tAt = 0; int bi = -1; double bmax = 0, bt = 0;
                    var dots = new List<Tuple<Point, int>>();
                    for (int i = 0; i < ms.Length; i++)
                    {
                        tAt += ms[i] / 1000.0; int k = (int)(tAt / Math.Max(secs, 0.1) * buckets);
                        if (k != bi) { if (bi >= 0) pts.Add(new Point(x0 + pw * bt / Math.Max(secs, 0.1), ph - ph * Math.Min(bmax, yMax) / yMax)); bi = k; bmax = 0; }
                        if (ms[i] > bmax) { bmax = ms[i]; bt = tAt; }
                        if (ms[i] > 2 * med) dots.Add(Tuple.Create(new Point(x0 + pw * tAt / Math.Max(secs, 0.1), ph - ph * Math.Min(ms[i], yMax) / yMax), i));
                    }
                    bool faint = d.x.Item3.StartsWith("#1 "); cv.Children.Add(new Polyline { Points = pts, Stroke = Brush(d.x.Item2), StrokeThickness = faint ? 1 : 1.4, Opacity = faint ? 0.5 : 0.9, StrokeLineJoin = PenLineJoin.Round });
                    if (!faint) { var deep = DeepView.DeepOf(d.x.Item1); var byIdx = deep?.Spikes.ToDictionary(s => s.Index) ?? new Dictionary<int, Spike>();
                        foreach (var dp in dots.Take(300)) { var p = dp.Item1; var e = new Ellipse { Width = 7, Height = 7, Fill = Brush(d.x.Item2), Stroke = Brush(BgC), StrokeThickness = 1, Cursor = Cursors.Help, ToolTip = byIdx.TryGetValue(dp.Item2, out var sk) ? sk.Text : $"Spike {ms[dp.Item2]:0} ms" }; ToolTipService.SetInitialShowDelay(e, 80); Canvas.SetLeft(e, p.X - 3.5); Canvas.SetTop(e, p.Y - 3.5); cv.Children.Add(e); } }
                }
            };
            cv.SizeChanged += (s, e) => draw(); cv.Loaded += (s, e) => draw();
            outer.Children.Add(new Border { Background = Brush("#141119"), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 8, 8, 4), Child = cv });
            if (clock && runs.Count > 0 && ClockStrip(runs[0].Item1) is FrameworkElement stripX) outer.Children.Add(stripX);
            var legend = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var r in runs)
            {
                var f = Data.FramesOf(r.Item1); var st = StatOf(f, "stutters");
                var it = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 2) };
                it.Children.Add(new Border { Width = 14, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Brush(r.Item2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                it.Children.Add(Tx((r.Item3 == "" ? Shown(r.Item1) : r.Item3 + " (" + Shown(r.Item1) + ")") + (st != null ? " · " + U.F(st.Value, "0") + " stutters" : ""), 11, Txt2C)); legend.Children.Add(it);
            }
            legend.Children.Add(Tx("dots: frames over 2× the median (hover one: what caused it)", 11, Txt3C));
            outer.Children.Add(legend);
            return outer;
        }

        // ---------- a test's page ----------
        UIElement DetailPage(string label)
        {
            runInfo.TryGetValue(label, out var ri); var f = Data.FramesOf(label); var fair = FairCached(label); if (fair == null && Data.Defer?.Invoke(label) != true) { try { fair = FairOf(label); } catch { fair = new Fair(); } lock (fairs) fairs[label] = fair; }   // (read once, in the background)
            if (fair == null) fair = new Fair { Why = "Checking…" };
            var outer = new DockPanel();
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) }; DockPanel.SetDock(bar, Dock.Top);
            var back = Flat("Back", "\uE72B", () => { benchDetail = null; benchSig = null; ShowBench(); }); DockPanel.SetDock(back, Dock.Left); bar.Children.Add(back);
            var acts = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(acts, Dock.Right);
            var dir = Report.RunDir(label);
            var of = Flat("Open folder", "\uE838", () => { if (dir != null) Os.Desktop.OpenFolder(dir); }); of.IsEnabled = dir != null; acts.Children.Add(of);
            var logF = dir == null ? null : Path.Combine(dir, "game-log.txt");
            var ol = Flat("Open log", "\uE7C3", () => { if (logF != null && File.Exists(logF)) Os.Desktop.OpenText(logF); }); ol.IsEnabled = logF != null && File.Exists(logF); acts.Children.Add(ol);
            acts.Children.Add(Flat("Diagnostic bundle", "\uE8B7", () => DiagnosticDialog(label)));
            acts.Children.Add(Flat("Analysis", "\uE9D9", () => ShowAnalysis(Report.BuildName(label), Report.RunName(label)), null, true));
            bar.Children.Add(acts);
            var p = U.Pretty(ri?.Build ?? Report.BuildName(label)); var title = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            var tt = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }; tt.Inlines.Add(new Run(Shown(label))); tt.Inlines.Add(new Run("   " + p[0] + (p[1] != "" ? " " + p[1] : "")) { FontSize = 13, FontWeight = FontWeights.Normal, Foreground = Brush(Txt2C) });
            title.Children.Add(tt); title.Children.Add(Tx("Series " + (ri?.Mode ?? "?") + " · " + When(label) + (ri != null ? " · " + ri.Method : "") + (string.IsNullOrEmpty(ri?.Why) ? "" : " · " + ri.Why), 13, Txt3C));
            bar.Children.Add(title); outer.Children.Add(bar);
            var body = new StackPanel();
            // picture and numbers
            var top = new Grid(); top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) }); top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); top.ColumnDefinitions.Add(new ColumnDefinition());
            var picPath = Data.Picture(label); var picBox = new Border { CornerRadius = new CornerRadius(10), Background = Placeholder(ri?.Build ?? label), ClipToBounds = true, MinHeight = 180 };
            if (picPath != "" && File.Exists(picPath)) { var img = new Image { Source = BigPic(picPath, true), Stretch = Stretch.UniformToFill, Cursor = Cursors.Hand, ToolTip = "Open the picture" }; img.MouseLeftButtonUp += (s, e) => ShowPicture(picPath, label); picBox.Child = new Viewbox { Stretch = Stretch.UniformToFill, Child = new Grid { Width = 640, Height = 360, Children = { img } } }; }
            else picBox.Child = Tx("No picture of this run", 13, "#B3FFFFFF");
            top.Children.Add(picBox);
            var stats = new UniformGrid { Columns = 2 }; Grid.SetColumn(stats, 2);
            Action<string, string, string, string> stat = (cap, val, unit, col) =>
            {
                var s = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; s.Children.Add(Caps(cap));
                var v = new TextBlock { Margin = new Thickness(0, 2, 0, 0) }; Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
                v.Inlines.Add(new Run(val) { FontSize = cap == "fps" ? 32 : 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(col ?? TxtC) }); if (unit != "") v.Inlines.Add(new Run(" " + unit) { FontSize = 13, Foreground = Brush(Txt2C) });
                s.Children.Add(v); stats.Children.Add(s);
            };
            Func<string, string, string> fmt = (k, fm) => StatOf(f, k) is double d ? d.ToString(fm, U.Inv) : "–";
            stat("median fps", ri != null ? U.F(ri.Fps, "0.0") : fmt("fps_median", "0.0"), "", AccC); stat("1% low", ri?.Low != null ? U.F(ri.Low.Value, "0.0") : fmt("fps_1pct_low", "0.0"), "fps", null);
            stat("0.1% low", fmt("fps_01pct_low", "0.0"), "fps", null); stat("stutters", fmt("stutters", "0"), "", StatOf(f, "stutters") > 20 ? WarnC : null);
            stat("99% frame time", fmt("frametime_p99_ms", "0.0"), "ms", null); stat("CPU · GPU busy", fmt("cpu_busy_ms_median", "0.0") + " · " + fmt("gpu_busy_ms_median", "0.0"), "ms", null);
            var mem = MemOf(label); stat("RAM · VRAM", G(mem?.Ram) + " · " + G(mem?.Vram), "GB", mem?.Spill == true ? WarnC : null); ((FrameworkElement)stats.Children[stats.Children.Count - 1]).ToolTip = MemTip(mem, true) + "\n" + MemTip(mem, false);
            var fb = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; fb.Children.Add(Caps("fair")); var fbb = FairBadge(label, true); fbb.HorizontalAlignment = HorizontalAlignment.Left; fbb.Margin = new Thickness(0, 4, 0, 0); fb.Children.Add(fbb); stats.Children.Add(fb);
            top.Children.Add(stats); body.Children.Add(top);
            // frame times
            var fc = Caps("Frame times"); fc.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(fc);
            if (f != null) { body.Children.Add(FrameChart(new List<Tuple<string, string, string>> { Tuple.Create(label, AccC, "") }, 200, false, true)); } else body.Children.Add(Tx(Runner.Current != null ? "Its frame times are read when the test that is running is over." : readPending > 0 ? "Reading its frame times…" : "No frame times for this run (not timed by " + (Os.Name == "Linux" ? "the Lab's frame timer" : "PresentMon") + ").", 13, Txt3C));
            if (f != null)
            {
                var two = new Grid { Margin = new Thickness(0, 18, 0, 0) }; two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) }); two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) }); two.ColumnDefinitions.Add(new ColumnDefinition());
                var st1 = new StackPanel(); var sc0 = Caps("Stutters, and what was going on"); sc0.Margin = new Thickness(0, 0, 0, 6); st1.Children.Add(sc0); st1.Children.Add(StutterTable(label)); two.Children.Add(st1);
                var st2 = new StackPanel(); var dc0 = Caps("How the frame times spread"); dc0.Margin = new Thickness(0, 0, 0, 6); st2.Children.Add(dc0); st2.Children.Add(Distribution(label)); Grid.SetColumn(st2, 2); two.Children.Add(st2);
                body.Children.Add(two);
                var firstRow = benchLines.OrderByDescending(x => x.Fps).FirstOrDefault()?.Best; var refL = firstRow != null ? MiddleRun(firstRow) : null;
                var rc0 = Caps("This run" + (refL != null && refL != label ? " · amber: less fair than #1's test" : "")); rc0.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(rc0); body.Children.Add(DeepFacts(label, refL));
            }
            if (mem != null && mem.T.Count > 1) { var mc = Caps("Memory"); mc.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(mc); body.Children.Add(MemoryTool(label)); }
            var bc = Caps("What holds it back"); bc.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(bc); body.Children.Add(BottleneckTool(label));
            // its settings, and whether the game's log shows them
            var sc = Caps("Settings, checked in the game's log"); sc.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(sc);
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) }; foreach (var c in Chips(label)) chips.Children.Add(CheckedChip(c, label)); body.Children.Add(chips);
            foreach (var r in fair.Rows)
            {
                var g = new Grid { MinHeight = 30 }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                g.Children.Add(Tx(r.Name, 13, TxtC));
                var a = Tx(r.A, 11, Txt2C); a.FontFamily = new FontFamily("Consolas"); a.ToolTip = r.A; a.Margin = new Thickness(0, 0, 10, 0); Grid.SetColumn(a, 1); g.Children.Add(a);
                var lg = Tx(r.B, 11, Txt3C); lg.FontFamily = new FontFamily("Consolas"); lg.ToolTip = r.B; lg.Margin = new Thickness(0, 0, 10, 0); Grid.SetColumn(lg, 2); g.Children.Add(lg);
                var st = Num(r.Diff, 13, Paint.ColorOf(r.DiffColor).ToString(), FontWeights.SemiBold); Grid.SetColumn(st, 3); g.Children.Add(st);
                body.Children.Add(new Border { Child = g, BorderBrush = Brush("#221E2B"), BorderThickness = new Thickness(0, 0, 0, 1) });
            }
            // the end of the game's log
            var lc = Caps("The game's log, last 40 lines"); lc.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(lc);
            string tail = "No game log was kept for this run.";
            try { if (logF != null && File.Exists(logF)) tail = string.Join("\n", U.Tail(logF, 40)); } catch { }
            body.Children.Add(new Border { Background = Brush("#0B0A10"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Child = new TextBox { Text = tail, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Brush("#C4BBD1"), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11, TextWrapping = TextWrapping.NoWrap, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto } });
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Padding = new Thickness(0, 0, 6, 0) };
            outer.Children.Add(sv);
            return Plain(outer);
        }

        // ---------- the Lab menu: events and this PC, in a window of their own ----------
        void DiagnosticDialog(string label)
        {
            var body = new StackPanel { Margin = new Thickness(16) };
            var dialog = new Window { Title = "Diagnostic bundle", Owner = win, Width = 760, Height = 620,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = body, Background = Brush(RaisedC), FontFamily = LabFont.Family };
            var filter = new CheckBox { Content = "Filter paths, URLs and common credentials", IsChecked = true, Foreground = Brush(TxtC) };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush(TxtC), Margin = new Thickness(0, 8, 0, 8) };
            var preview = new TextBox { Height = 420, IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas"),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            var save = new Button { Content = "Save ZIP", Margin = new Thickness(0, 12, 0, 0) };
            Dictionary<string, string> entries = null;
            void Preview()
            {
                try
                {
                    entries = DiagnosticBundle.Prepare(label, filter.IsChecked == true);
                    preview.Text = string.Join("\r\n\r\n", entries.Select(kv => "=== " + kv.Key + " ===\r\n" + kv.Value));
                    status.Text = "Review this exact text for sensitive data before sharing. Long files include their most recent lines.";
                    save.IsEnabled = true;
                }
                catch (Exception ex) { status.Text = ex.Message; preview.Clear(); save.IsEnabled = false; }
            }
            filter.Checked += (s, e) => Preview();
            filter.Unchecked += (s, e) => Preview();
            save.Click += (s, e) =>
            {
                var file = Shell.SaveFile(dialog, Lab.Export, label + "-diagnostics.zip", "ZIP archive (*.zip)", "*.zip");
                if (file == null) return;
                try { DiagnosticBundle.Write(file, entries); dialog.Close(); }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            body.Children.Add(filter);
            body.Children.Add(status);
            body.Children.Add(preview);
            body.Children.Add(save);
            Preview();
            dialog.ShowDialog();
        }

        void ShowLabText(string title, Func<string> text)
        {
            var w = LabFrame(title, 860, 560);
            var box = new TextBox { Text = text(), IsReadOnly = true, Background = Brush(BgC), Foreground = Brush("#C4BBD1"), BorderThickness = new Thickness(0), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, Padding = new Thickness(12), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap };
            SetFrame(w, box); w.Loaded += (s, e) => box.ScrollToEnd(); w.Show();
        }
        void WireBench()
        {
            // Remembered between starts: where the window was (and maximized or not), the build picked, the table's sort.
            var pl = Lab.Get("WindowPlace", "").Split(',').Select(x => U.TryD(x, out var d) ? d : double.NaN).ToArray();
            if (pl.Length == 5 && !pl.Any(double.IsNaN) && pl[2] >= 640 && pl[3] >= 420)
            {
                var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                var place = new Rect(pl[0], pl[1], pl[2], pl[3]);
                if (screen.Contains(new Point(place.Left + 60, place.Top + 20)))
                { win.WindowStartupLocation = WindowStartupLocation.Manual; win.Left = place.Left; win.Top = place.Top; win.Width = place.Width; win.Height = place.Height; if (pl[4] == 1) win.WindowState = WindowState.Maximized; }
            }
            win.Closing += (s, e) =>
            {
                var b = win.WindowState == WindowState.Normal ? new Rect(win.Left, win.Top, win.ActualWidth, win.ActualHeight) : win.RestoreBounds;
                if (!b.IsEmpty && b.Width > 0) Lab.Set("WindowPlace", string.Join(",", new[] { b.Left, b.Top, b.Width, b.Height }.Select(v => ((int)v).ToString())) + "," + (win.WindowState == WindowState.Maximized ? "1" : "0"));
            };
            var pick = Lab.Get("PlayPick", ""); if (pick != "") { playPick = pick; playPicked = true; }
            railShut = Lab.Get("RailShut", "0") == "1";
            var so = Lab.Get("BenchSort", "").Split('|'); if (so.Length == 2 && Cols.Contains(so[0])) { benchSort = so[0]; benchDesc = so[1] == "1"; }
            var lab = E<Button>("BtnLab");
            lab.Click += (s, e) =>
            {
                var m = new ContextMenu { PlacementTarget = lab, Placement = PlacementMode.Bottom };
                var ev = new MenuItem { Header = "Events", ToolTip = "The test runner's log: what it did and why" }; ev.Click += (s2, e2) => EventsWindow(); m.Items.Add(ev);
                var pc = new MenuItem { Header = "This PC", ToolTip = $"The hardware and {Os.Name} settings the numbers come from" }; pc.Click += (s2, e2) => ThisPcWindow(); m.Items.Add(pc);
                Shell.OpenMenu(m);
            };
            // More (⋯), in both modes: what used to be Analysis, Results and Lab in Benchmark's bar, and the updates
            var more = (Button)win.FindName("BtnMore");
            more.Click += (s, e) =>
            {
                var m = new ContextMenu { PlacementTarget = more, Placement = PlacementMode.Bottom };
                MenuItem item(string head, string tip, Action go) { var mi = new MenuItem { Header = head, ToolTip = tip }; mi.Click += (s2, e2) => go(); m.Items.Add(mi); return mi; }
                var runs = TB("HeaderInfo").Text;
                if (!playMode && !string.IsNullOrWhiteSpace(runs)) { m.Items.Add(new MenuItem { Header = runs, IsEnabled = false }); m.Items.Add(new Separator()); }
                if (!playMode)
                {
                    item("Analysis", (string)E<Button>("BtnAnalysis").ToolTip, () => E<Button>("BtnAnalysis").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
                    item("Results…", (string)E<Button>("BtnFolder").ToolTip, () => { var rm = E<Button>("BtnFolder").ContextMenu; rm.PlacementTarget = more; rm.Placement = PlacementMode.Bottom; Shell.OpenMenu(rm); });
                    m.Items.Add(new Separator());
                }
                item("Events", "The test runner's log: what it did and why", () => EventsWindow());
                item("This PC", $"The hardware and {Os.Name} settings the numbers come from", () => ThisPcWindow());
                m.Items.Add(new Separator());
                item("Check for updates", "Look for a newer Test Lab (this is " + Report.Version + ")", () => UpdateLab());
                item("What's new in this version", "This version's patch notes", () => LabNotes());
                Shell.OpenMenu(m);
            };
            win.SizeChanged += (s, e) => { if (!playMode) ShowBench(); };
            win.KeyDown += (s, e) => { if (e.Key == Key.Escape && benchDetail != null && !playMode) { benchDetail = null; benchSig = null; ShowBench(); } };
        }
    }
}
