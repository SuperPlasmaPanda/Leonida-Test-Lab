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
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        internal const string BgC = "#0F0D14", SurfC = "#17141E", RaisedC = "#1F1B28", LineC = "#2A2533", TxtC = "#EEE8F2", Txt2C = "#B5ACC4", Txt3C = "#7E7590", AccC = "#FFA45C", GoodC = "#4FD1A5", WarnC = "#FFB36B", BadC = "#FF7A7A", ColC = "#C9A2FF";
        Dictionary<string, Row> runInfo = new Dictionary<string, Row>(); bool runsRead;   // (toasts start once the runs and builds were read: the ones there at start are not new)
        BoardRow cmpC;   // (a third line on the frame-time chart: ctrl-click a row)
        string benchSort = "fps"; bool benchDesc = true; readonly HashSet<string> benchOpen = new HashSet<string>();
        string benchDetail; string benchSig; int benchReady;
        readonly Dictionary<string, Fair> fairs = new Dictionary<string, Fair>();

        class Fair { public bool? Ok; public string Why = ""; public Dictionary<string, bool?> State = new Dictionary<string, bool?>(); public Dictionary<string, string> Said = new Dictionary<string, string>(); public List<CmpRow> Rows = new List<CmpRow>(); public string RunDir, Upscaler; }
        class BuildLine { public string Build; public BoardRow Best; public string Line => Best.Line; public List<BoardRow> Setups; public int Rank; public double Fps, Low; public double? Low01, Stutters; public int Runs; public double Noise; public bool NoiseKnown; public double? Ram, Vram; public bool Spill; public string Bound; public double BoundPct; public string Tie, Picture; public double? Lat, Smooth; }

        // Deck spins of different lengths are never averaged or called better and worse than each other (SpinLength). By console:
        // the results of another length than the one a build is on the board with.
        readonly Dictionary<string, List<BoardRow>> otherLength = new Dictionary<string, List<BoardRow>>();
        List<BoardRow> OtherLength(string line) => !otherLength.TryGetValue(Series, out var l) ? new List<BoardRow>() : l.Where(r => r.Line == line).ToList();
        // Older versions of a build stand on the leaderboard too, each in its own place (off: only the newest). hasOlder, by console: there are any.
        static bool OlderVersions => Lab.Get("OlderVersions", "0") == "1"; readonly Dictionary<string, bool> hasOlder = new Dictionary<string, bool>();
        void ShowOlderVersions(bool on) { Lab.Set("OlderVersions", on ? "1" : "0"); benchSig = cardsSig = null; refChanged = true; SafeRefresh(); }
        bool picturesDiffer;   // (the board shows builds with other picture settings: each has places of its own, under a heading)
        const string PictureTip = "Builds are ranked only against others with the same resolution, upscaler mode and Ray Reconstruction setting. Each of these changes the fps a lot";
        bool lengthsDiffer;   // (the board shows builds timed for different lengths: each says its own)
        static string LengthTip(int seconds) => $"Its deck spin was timed for {seconds} s" + (seconds >= SpinLength.Default ? "" : seconds < SpinLength.Turn ? $", less than one full turn of the camera ({SpinLength.Turn} s)" : "") + ". Compare it with tests of the same length only";
        static string LockedTip(SpinKind of) => of.Age == 0 ? "Cars, people, wind, clouds, time and the starting moment are the same in every run of this test, and motion blur is off"
            : of.Flight && !SingleTests ? "The cars and people were different in this run. That's a bug we're fixing. So it has no place among the others, and is never averaged with them"
            : "Timed with the older version of this test: " + (of.Locked ? "" : "cars, people, wind and clouds were different in every run" + (of.MayBlur ? ", and " : "")) + (of.MayBlur ? "motion blur was on or isn't known" : "") + ". It is never ranked or averaged with results of the version of today";
        // A build's number, the same on every page: the average of all its counted runs on the board, each run once. (Older: all of
        // them are of the older version of the test.) Best: its best setup, for what belongs to one setup.
        class BuildNumber { public string Build; public BoardRow Best; public double Fps; public double? Low; public List<Row> Runs; public bool Older => Best.Older; public string FpsText => U.F(Fps, "0.0"); public string LowText => Low == null ? "-" : U.F(Low.Value, "0.0"); }
        BuildNumber NumberOf(IEnumerable<BoardRow> setups)
        {
            var best = setups.OrderByDescending(b => b.Med).First();
            var known = setups.SelectMany(Timed).Distinct().Select(l => runInfo.TryGetValue(l, out var ri) ? ri : null).Where(ri => ri != null).ToList();
            var lows = known.Where(ri => ri.Low != null).Select(ri => ri.Low.Value).ToList();
            return new BuildNumber { Build = best.Build, Best = best, Runs = known, Fps = known.Count > 0 ? Data.OfRuns(known.Select(ri => ri.Fps)) : best.Med, Low = lows.Count > 0 ? Data.OfRuns(lows) : U.TryD(best.Low, out var l1) ? l1 : null };
        }
        // Every build of a board that is not archived, in the leaderboard's order (one tested on both systems is there twice).
        List<BuildNumber> NumbersOf(IEnumerable<BoardRow> rows) => rows.Where(r => !r.Archived).GroupBy(r => r.Line).Select(NumberOf).OrderBy(n => n.Older).ThenByDescending(n => n.Fps).ToList();
        // A row's build in words, as short as tells it from the others among them: its version where another has its title, its system where
        // the same build is there from both. full: always its version. systems: its system wherever the others hold both.
        static string NameAmong(BoardRow r, IEnumerable<BoardRow> among, bool full = false, bool systems = false)
        {
            var title = U.Pretty(r.Build)[0]; bool linux = RunTools.OnLinux(r.Tools); var others = among.Where(o => o != null && o.Line != r.Line).ToList();
            bool version = full || others.Any(o => o.Build != r.Build && U.Pretty(o.Build)[0] == title), system = others.Any(o => RunTools.OnLinux(o.Tools) != linux && (systems || o.Build == r.Build));
            return (version ? U.PrettyFull(r.Build) : title) + (system ? SystemSaid(r) : "");
        }
        static string SystemSaid(BoardRow r) => RunTools.OnLinux(r.Tools) ? " on Linux" : " on Windows";
        BoardRow First => benchLines.FirstOrDefault(l => l.Rank == 1)?.Best;   // (the build with place 1; the older ones have no place, however fast)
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
            foreach (var l0 in BugReport.AskedOf(label)) { var l = Regex.Replace(l0.Trim('\uFEFF').Trim(), @"\s*\((from its launcher|the Lab's own)\)\s*$", ""); var p = l.Split(new[] { '=' }, 2); if (p.Length == 2 && Regex.IsMatch(p[0], @"^[A-Z0-9_]+$")) d[p[0]] = p[1].Trim(); }
            return d;
        }
        // The settings that matter at a glance, short: "DLSS RR", "60 cap", "1440p · Q 0.667", "Blur off".
        static List<string> Chips(string label)
        {
            var s = Switches(label); var o = new List<string>(); string get(string rx) => s.FirstOrDefault(kv => Regex.IsMatch(kv.Key, rx)).Value;
            var up = (get(SettingName.Upscaler) ?? "").ToLowerInvariant();
            if (up != "") o.Add(up == "dlss-rr" ? "DLSS RR" : up == "dlss" ? "DLSS" : up == "dlaa" ? "DLAA" : up == "fsr" ? "FSR" : up == "xess" ? "XeSS" : up == "off" || up == "none" ? "No upscaler" : up);
            var cap = s.FirstOrDefault(kv => Community.CapName(kv.Key)).Value; if (!string.IsNullOrEmpty(cap)) o.Add(Community.NoCap(cap) ? "Uncapped" : cap + " cap");
            var res = get(SettingName.Resolution); var sc = get(SettingName.Scale); string pic = "";
            var rm = Regex.Match(res ?? "", @"(\d{3,4})\s*[x×]\s*(\d{3,4})"); if (rm.Success) pic = rm.Groups[2].Value + "p";
            if (U.TryD(sc, out var scv) && up != "dlaa" && up != "off") { var nm = Math.Abs(scv - 0.6667) < 0.01 ? "Q" : Math.Abs(scv - 0.58) < 0.01 ? "B" : Math.Abs(scv - 0.5) < 0.01 ? "P" : Math.Abs(scv - 0.333) < 0.01 ? "UP" : ""; pic += (pic == "" ? "" : " ") + (nm != "" ? nm : "×" + scv.ToString("0.##", U.Inv)); }
            if (pic != "") o.Add(pic);
            var blur = get(SettingName.Blur); if (blur != null && Regex.IsMatch(blur, "^(0|off|false)$", RegexOptions.IgnoreCase)) o.Add("Blur off");
            var fg = get(@"FRAME_GEN(ERATION)?$"); if (fg != null && Regex.IsMatch(fg, "^(1|on|true)$", RegexOptions.IgnoreCase)) o.Add("Frame gen");
            return o;
        }
        static string ChipRule(string chip) => Regex.IsMatch(chip, "cap$|^Uncapped") ? "Frame cap" : Regex.IsMatch(chip, "DLSS|DLAA|FSR|XeSS|upscaler", RegexOptions.IgnoreCase) ? "Upscaler / RR" : Regex.IsMatch(chip, @"^\d+p|^(Q|B|P|UP)$|^×") ? "Picture size" : chip == "Blur off" ? "Motion blur" : null;
        // The upscaler that made a run's picture, short; null: none, not known, or still being read.
        string UpscalerUsed(string label) { var f = label == null ? null : FairCached(label); if (f == null && label != null) ReadLater(label); return BoardFacts.Short(f?.Upscaler); }
        // A run's chips: the upscaler its log shows at work first, then what was asked for. (An upscaler asked for that did not run has no chip:
        // the Fair column says so. One the log is silent on keeps its dashed chip.)
        IEnumerable<FrameworkElement> RunChips(string label)
        {
            if (label == null) yield break;
            var used = UpscalerUsed(label); bool refused = FairCached(label) is Fair f && f.State.TryGetValue("Upscaler / RR", out var ok) && ok == false;
            if (used != null) { var c = Chip(used); c.ToolTip = "The upscaler that made this test's picture, by the game's log: " + FairCached(label).Upscaler; yield return c; }
            foreach (var c in Chips(label))
            {
                bool upscaler = ChipRule(c) == "Upscaler / RR"; if (upscaler && (used != null || refused)) continue;
                yield return CheckedChip(used != null ? Regex.Replace(c, @"^(\d+p) (Q|B|P|UP)$", "$1") : c, label);
            }
        }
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
            var r = SettingsCheck.Run(SettingsCheck.AsGiven(U.Lines(Lab.R(label + "-switches.txt")), U.Lines(Lab.R(label + "-uncapped.txt")), U.Lines(Lab.R(label + "-pack-settings.txt"))), SettingsCheck.Window(whole), Measured.OfRun(dir, label, whole), null, SettingsCheck.HeapInRun(dir));
            foreach (var i in r.Items)
            {
                if (i.Asked.Count > 0) { f.State[i.Name] = i.Ok; f.Said[i.Name] = i.Said; }
                f.Rows.Add(new CmpRow { Name = i.Name, A = i.Asked.Count > 0 ? string.Join(", ", i.Asked) : "not asked", B = i.Said == "" ? "not in the log" : i.Said, Diff = i.Ok == true ? "took effect" : i.Ok == false ? "NOT in effect" : i.Asked.Count == 0 ? "build's own" : "can't tell", DiffColor = Brush(i.Ok == true ? GoodC : i.Ok == false ? BadC : Txt3C) });
            }
            f.Ok = r.Ok; f.Why = r.Why; f.Upscaler = BoardFacts.Upscaler(SavedResult.ReadReport(label), Json.Parse(Json.Write(SettingsCheck.ToJson(r))));
            return f;
        }
        Fair FairCached(string label) { lock (fairs) return fairs.TryGetValue(label, out var f) ? f : null; }
        // A run's files (PresentMon, telemetry, memory, conditions, the game's log) are never read on the window's thread: asked
        // there, a run not read yet answers "not yet", is read in the background (all of it at once), and the view is drawn
        // again when every run asked for is in. Data.Defer is this; asked on another thread, the reads happen as before.
        readonly Dictionary<string, object> readAsked = new Dictionary<string, object>(); int readPending;   // (each asking has a mark of its own: one overtaken by ForgetRun keeps nothing of the run's earlier attempt)
        // (a card of a page that has nothing to show yet: still being read is not "there is none")
        string OrReading(string none) => Runner.Current != null ? "Read when the test that is running is over." : readPending > 0 ? "Reading\u2026" : none;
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
            object mine = new object(); lock (readAsked) if (!readAsked.TryAdd(label, mine)) return true;   // (asked already: in the background, or read and not kept as the run is not finished)
            System.Threading.Interlocked.Increment(ref readPending);
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    bool Newest() { lock (readAsked) return readAsked.TryGetValue(label, out var its) && its == mine; }
                    if (Runner.Current != null) { lock (readAsked) if (Newest()) readAsked.Remove(label); return; }   // (a test started first: asked again when it is over, never left empty)
                    try { Data.FramesOf(label); } catch (Exception ex) { Diagnostics.Log("read frames", ex, label); }
                    try { DeepView.DeepOf(label); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    try { MemOf(label); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    try { CondOf(label); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    // (a run with no status file is not under way: its files were moved out, so there is nothing to check)
                    if (FairCached(label) == null && !Data.Done(label) && !File.Exists(Lab.R(label + "-status.txt"))) lock (fairs) fairs[label] = new Fair { Why = "Not checked: this run's files are not in the results any more." };
                    if (FairCached(label) == null && Data.Done(label)) { Fair f; try { f = FairOf(label); } catch (Exception e) { f = new Fair { Why = "Not checked: its log could not be read (" + e.Message + ")." }; } lock (fairs) if (Newest()) fairs[label] = f; }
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
        public const string CommunitySite = "https://leonidatestlab.online/";   // (the community board: a website, not a page of this window. The way to it has one name wherever it is)
        internal const string SiteName = "Results website", SiteTip = "How builds run on other PCs: the results website, " + CommunitySite;
        void ShowBench()
        {
            if (playMode) return;
            var host = E<Border>("BenchView"); if (host == null) return;
            if (buildPage == null || benchDetail != null) StopPageFilm();
            if ((benchDetail == null && buildPage == null || start.Setup) && StartPage(host)) { SeatNowCard(null); return; }   // (the first start and the first test: FirstTest.cs)
            var seen = SeenNow; BarFor(seen, false);
            var board = BoardRows();
            var sig = seen + "|" + (hasOlder.TryGetValue(Series, out var past) && past) + "|" + BoardSet + "|" + Series + "|" + filters[Series] + "|" + string.Join(";", board.Select(b => b.Key + b.Fps + b.Runs + b.Spin + b.Note + b.Archived)) + "|" + Shown(cmp[0]?.Key) + "|" + Shown(cmp[1]?.Key) + "|" + cmpC?.Key + "|" + benchSort + benchDesc + "|" + string.Join(",", benchOpen) + "|" + picked + "|" + (int)win.ActualHeight / 40 + "|" + benchDetail + "|" + buildPage + pageReads + "|" + benchReady + "|" + (recentTests.FirstOrDefault()?.Labels) + "|" + sayBlock.Text + "|" + resultsIn + "|" + (int)win.ActualWidth / 40;
            // (and the queue the right rail shows: what is queued, paused or running now)
            try { sig += "|" + string.Join(",", Lab.QueueFiles(Lab.Queue).Select(Path.GetFileName)) + "|" + (Directory.Exists(Lab.Paused) ? string.Join(",", Directory.GetFiles(Lab.Paused, "*.txt").Select(Path.GetFileName)) : "") + "|" + Runner.Current; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (sig == benchSig) return; benchSig = sig;
            if (benchDetail != null) { SeatNowCard(null); host.Child = DetailPage(benchDetail); return; }
            if (buildPage != null) { MakeLines(board); if (benchLines.FirstOrDefault(l => l.Line == buildPage) is BuildLine its) { SeatNowCard(null); host.Child = null; host.Child = Plain(BuildPage(its)); return; } buildPage = null; StopPageFilm(); }   // (its last result was archived: the leaderboard)
            bool h2h = cmp[0] != null || cmp[1] != null;
            if (seen != Seen.All && !h2h)
            {
                tableRoom = win.ActualWidth - 63; dashBeside = false; host.Child = Plain(ShortBoard(seen, board)); return;
            }
            SeatNowCard(null); double sideWide = h2h ? Math.Max(340, Math.Min(460, win.ActualWidth * 0.3)) : railShut ? 26 : 250; tableRoom = win.ActualWidth - sideWide - (h2h ? 71 : 63);   // (less the margins and the scroll bar)
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(sideWide) });
            // the leaderboard, and the tools under it, scroll together
            dashBeside = !h2h && win.ActualWidth >= 1900;
            Panel left;
            if (dashBeside)
            {
                var lg = new Grid(); lg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); lg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) }); lg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                // (the first graph's heading beside the word Leaderboard)
                var tv = TableView(board); lg.Children.Add(tv); var db = Dashboard(); Grid.SetColumn(db, 2); ((FrameworkElement)db).Margin = new Thickness(0, -12, 0, 12); lg.Children.Add(db); left = lg;
            }
            else { var st = new StackPanel(); st.Children.Add(TableView(board)); Mark("   table"); st.Children.Add(Dashboard()); Mark("   dashboard"); left = st; }
            var table = Plain(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Child = left, Padding = new Thickness(0, 0, 12, 0) } }); table.Margin = new Thickness(0, 0, h2h ? 20 : 12, 0); g.Children.Add(table);
            var side = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Padding = new Thickness(0, 0, h2h ? 12 : 6, 0), Child = h2h ? HeadToHead() : railShut ? RailStrip() : Timeline() } };
            Mark("   rail"); var sc = cmp[0] != null || cmp[1] != null ? Card(side) : Plain(side); Grid.SetColumn(sc, 1); g.Children.Add(sc);
            host.Child = g; TourIfWaiting();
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
            if (!Report.Preview && ri != null) { var at = Community.WhereItIs(label); var send = Flat(at == null ? "Share result" : "Shared", "\uE774", () => ShareResult(label)); send.IsEnabled = at?.StartsWith("Shared") != true; send.ToolTip = at ?? "Send this result to the results website. You see what is sent first"; acts.Children.Add(send); }
            acts.Children.Add(Flat("Diagnostic bundle", "\uE8B7", () => DiagnosticDialog(label)));
            acts.Children.Add(Flat("Analysis", "\uE9D9", () => ShowAnalysis(Report.BuildName(label), Report.RunName(label)), null, true));
            bar.Children.Add(acts);
            var p = U.Pretty(ri?.Build ?? Report.BuildName(label)); var title = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            var tt = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }; tt.Inlines.Add(new Run(Shown(label))); tt.Inlines.Add(new Run("   " + p[0] + (p[1] != "" ? " " + p[1] : "")) { FontSize = 13, FontWeight = FontWeights.Normal, Foreground = Brush(Txt2C) });
            title.Children.Add(tt); title.Children.Add(Tx("Series " + (ri?.Mode ?? "?") + " · " + When(label) + (string.IsNullOrEmpty(ri?.Why) ? "" : " · " + ri.Why), 13, Txt3C));
            bar.Children.Add(title); outer.Children.Add(bar);
            var body = new StackPanel();
            // picture (where there is one) and numbers
            var top = new Grid(); top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.6, GridUnitType.Star) }); top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); top.ColumnDefinitions.Add(new ColumnDefinition());
            var picPath = RunPicture(label) ?? ""; var picBox = new Border { CornerRadius = new CornerRadius(10), Background = Brush(RaisedC), ClipToBounds = true, MinHeight = 180 };
            if (VideoOf(label) is RunVideo video)
            {
                var both = new Grid { Width = 640, Height = 360, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Watch the video of this run" }; var still = StillOf(video) ?? (picPath != "" && File.Exists(picPath) ? BigPic(picPath, true) : null); if (still != null) both.Children.Add(new Image { Source = still, Stretch = Stretch.UniformToFill });
                both.Children.Add(VideoMark(72)); both.MouseLeftButtonUp += (s, e) => ShowVideo(video); picBox.Child = new Viewbox { Stretch = Stretch.UniformToFill, Child = both };
            }
            else if (picPath != "" && File.Exists(picPath)) { var img = new Image { Source = BigPic(picPath, true), Stretch = Stretch.UniformToFill, Cursor = Cursors.Hand, ToolTip = "Open the picture" }; img.MouseLeftButtonUp += (s, e) => ShowPicture(picPath, label); picBox.Child = new Viewbox { Stretch = Stretch.UniformToFill, Child = new Grid { Width = 640, Height = 360, Children = { img } } }; }
            bool shown = picBox.Child != null; if (shown) top.Children.Add(picBox);
            var stats = new UniformGrid { Columns = shown ? 3 : 5, VerticalAlignment = VerticalAlignment.Top }; if (shown) Grid.SetColumn(stats, 2); else Grid.SetColumnSpan(stats, 3);
            Action<string, string, string, string> stat = (cap, val, unit, col) =>
            {
                var s = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; s.Children.Add(Caps(cap));
                var v = new TextBlock { Margin = new Thickness(0, 2, 0, 0) }; Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
                v.Inlines.Add(new Run(val) { FontSize = cap == "fps" ? 32 : 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(col ?? TxtC) }); if (unit != "") v.Inlines.Add(new Run(" " + unit) { FontSize = 13, Foreground = Brush(Txt2C) });
                s.Children.Add(v); stats.Children.Add(s);
            };
            Func<string, string, string> fmt = (k, fm) => StatOf(f, k) is double d ? d.ToString(fm, U.Inv) : "–";
            void tip(string text) => ((FrameworkElement)stats.Children[stats.Children.Count - 1]).ToolTip = text;
            stat("fps", ri != null ? U.F(ri.Fps, "0.0") : fmt("fps_median", "0.0"), "", AccC); tip("Median fps: the middle frame of the timed seconds");
            stat("1% low", ri?.Low != null ? U.F(ri.Low.Value, "0.0") : fmt("fps_1pct_low", "0.0"), "", null); tip($"99% of its frames took less than {fmt("frametime_p99_ms", "0.0")} ms.\nThe slowest 1% of frames taken together: {fmt("fps_slowest_1pct", "0.0")} fps. A rare long freeze pulls that down, where the 1% low can miss it");
            // (a number this run doesn't have is left out)
            if (StatOf(f, "fps_01pct_low") != null) stat("0.1% low", fmt("fps_01pct_low", "0.0"), "", null);
            if (StatOf(f, "hitches") != null) { stat("stutters", fmt("hitches", "0"), "", StatOf(f, "hitches") > 20 ? WarnC : null); tip($"Frames that took over twice as long as the ones just before; neighbours count as one.\nFrames over 50 ms: {fmt("frames_over_50ms", "0")}, over 100 ms: {fmt("frames_over_100ms", "0")}, over 250 ms: {fmt("frames_over_250ms", "0")}"); }
            if (StatOf(f, "gpu_busy_ms_median") != null) stat("CPU · GPU busy", fmt("cpu_busy_ms_median", "0.0") + " · " + fmt("gpu_busy_ms_median", "0.0"), "ms", null);
            if (StatOf(f, "cpu_total_ms") != null) { stat("CPU total", fmt("cpu_total_ms", "0"), "ms a frame", null); tip(Frames.CpuTotalSays); }
            if (StatOf(f, "update_ms") != null) { stat("game update", fmt("update_ms", "0.0"), "ms a frame", null); tip(FlightPlaces.UpdateSays); }
            var mem = MemOf(label); if (mem?.Ram != null || mem?.Vram != null) { stat("RAM · VRAM", G(mem?.Ram) + " · " + G(mem?.Vram), "GB", mem?.Spill == true ? WarnC : null); tip(MemTip(mem, true) + "\n" + MemTip(mem, false)); }
            var fb = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; fb.Children.Add(Caps("fair")); var fbb = FairBadge(label, true); fbb.HorizontalAlignment = HorizontalAlignment.Left; fbb.Margin = new Thickness(0, 4, 0, 0); fb.Children.Add(fbb); stats.Children.Add(fb);
            top.Children.Add(stats); body.Children.Add(top);
            if (PartCells(label) is UIElement parts) { var pc = Caps("Its five places"); pc.Margin = new Thickness(0, shown ? 18 : 4, 0, 6); if (((UniformGrid)parts).Children.Count != 5) pc.Text = "ITS PLACES"; body.Children.Add(pc); body.Children.Add(parts); }
            // frame times
            var fc = Caps("Frame times"); fc.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(fc);
            if (f != null) { body.Children.Add(FrameChart(new List<Tuple<string, string, string>> { Tuple.Create(label, AccC, "") }, 200, false, true)); } else body.Children.Add(Tx(Runner.Current != null ? "Its frame times are read when the test that is running is over." : readPending > 0 ? "Reading its frame times…" : "No frame times for this run (not timed by " + (Os.Name == "Linux" ? "the Lab's frame timer" : "PresentMon") + ").", 13, Txt3C));
            if (f != null)
            {
                var two = new Grid { Margin = new Thickness(0, 18, 0, 0) }; two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) }); two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) }); two.ColumnDefinitions.Add(new ColumnDefinition());
                var st1 = new StackPanel(); var sc0 = Caps("Stutters, and what was going on"); sc0.Margin = new Thickness(0, 0, 0, 6); st1.Children.Add(sc0); st1.Children.Add(StutterTable(label)); two.Children.Add(st1);
                var st2 = new StackPanel(); var dc0 = Caps("How the frame times spread"); dc0.Margin = new Thickness(0, 0, 0, 6); st2.Children.Add(dc0); st2.Children.Add(Distribution(label)); Grid.SetColumn(st2, 2); two.Children.Add(st2);
                body.Children.Add(two);
                var refL = First is { } firstRow ? MiddleRun(firstRow) : null;
                var rc0 = Caps("This run" + (refL != null && refL != label ? " · amber: less fair than #1's test" : "")); rc0.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(rc0); body.Children.Add(DeepFacts(label, refL));
            }
            if (mem != null && mem.T.Count > 1) { var mc = Caps("Memory"); mc.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(mc); body.Children.Add(MemoryTool(label)); }
            if (f != null) { var bc = Caps("What holds it back"); bc.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(bc); body.Children.Add(BottleneckTool(label)); }
            // its settings, and whether the game's log shows them
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) }; foreach (var c in RunChips(label)) chips.Children.Add(c);
            if (chips.Children.Count + fair.Rows.Count > 0) { var sc = Caps("Settings, checked in the game's log"); sc.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(sc); body.Children.Add(chips); }
            foreach (var r in fair.Rows)
            {
                var g = new Grid { MinHeight = 30 }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                g.Children.Add(Tx(r.Name, 13, TxtC));
                var a = Tx(r.A, 11, Txt2C); a.FontFamily = new FontFamily("Consolas"); a.ToolTip = r.A; a.Margin = new Thickness(0, 0, 10, 0); Grid.SetColumn(a, 1); g.Children.Add(a);
                var lg = Tx(r.B, 11, Txt3C); lg.FontFamily = new FontFamily("Consolas"); lg.ToolTip = r.B; lg.Margin = new Thickness(0, 0, 10, 0); Grid.SetColumn(lg, 2); g.Children.Add(lg);
                var st = Num(r.Diff, 13, Paint.ColorOf(r.DiffColor).ToString(), FontWeights.SemiBold); Grid.SetColumn(st, 3); g.Children.Add(st);
                body.Children.Add(new Border { Child = g, BorderBrush = Brush("#221E2B"), BorderThickness = new Thickness(0, 0, 0, 1) });
            }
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

        void ShowLabText(string title, Func<string> text, bool fromTop = false)
        {
            var w = LabFrame(title, 860, 560);
            var box = new TextBox { Text = text(), IsReadOnly = true, Background = Brush(BgC), Foreground = Brush("#C4BBD1"), BorderThickness = new Thickness(0), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, Padding = new Thickness(12), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap };
            SetFrame(w, box); w.Loaded += (s, e) => { if (!fromTop) box.ScrollToEnd(); }; w.Show();
        }
        // A window's place as it fits today's screens: another resolution or a smaller screen since then would put its right side, with the button
        // that closes it, where nobody can reach it. (Windows' own invisible borders reach a few pixels over the edge.)
        internal static Rect OnScreen(Rect place, Rect screen)
        {
            double wide = Math.Min(place.Width, screen.Width), high = Math.Min(place.Height, screen.Height);
            return new Rect(place.Right > screen.Right + 16 ? screen.Right - wide : place.Left, place.Bottom > screen.Bottom + 16 ? screen.Bottom - high : place.Top, place.Right > screen.Right + 16 ? wide : place.Width, place.Bottom > screen.Bottom + 16 ? high : place.Height);
        }
        void WireBench()
        {
            // Remembered between starts: where the window was (and maximized or not), the build picked, the table's sort.
            var pl = Lab.Get("WindowPlace", "").Split(',').Select(x => U.TryD(x, out var d) ? d : double.NaN).ToArray();
            if (pl.Length == 5 && !pl.Any(double.IsNaN) && pl[2] >= 640 && pl[3] >= 420)
            {
                var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                var place = OnScreen(new Rect(pl[0], pl[1], pl[2], pl[3]), screen);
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
                    item("Picture quality", "Two builds' pictures of the same spots, one over the other", () => PictureQuality());
                    m.Items.Add(new Separator());
                }
                item(SiteName, SiteTip, () => U.Open(CommunitySite));
                item("Events", "The test runner's log: what it did and why", () => EventsWindow());
                item("This PC", $"The hardware and {Os.Name} settings the numbers come from", () => ThisPcWindow());
                m.Items.Add(new Separator());
                item("Check for updates", "Look for a newer Test Lab (this is " + Report.Version + ")", () => UpdateLab());
                if (WayBack.To is string before) item("Go back to " + before + "…", $"Puts the version before this one back. {Stays}", GoBack);
                item("What's new in this version", "This version's patch notes", () => LabNotes());
                Shell.OpenMenu(m);
            };
            win.SizeChanged += (s, e) => { if (!playMode) ShowBench(); };
            win.KeyDown += (s, e) => { if (e.Key == Key.Escape && !playMode) LeavePage(); };
        }
    }
}
