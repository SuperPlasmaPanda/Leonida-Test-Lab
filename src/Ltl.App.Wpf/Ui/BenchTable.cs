// Benchmark mode's table (see Bench.cs): a row per build with its best setup, its columns, menu and badge, and its runs under it.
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
        // The table: rank, its newest video (only when a build has one), build (its settings under it), fps, 1% low, stutters,
        // runs, fair. The rest is in a row's tooltip and on a run's page. (No pictures: every build shows the same beach.)
        static readonly string[] Cols = { "rank", "video", "build", "fps", "low", "stut", "runs", "fair", "chev" };
        static readonly double[] ColW = { 34, 30, -1, 64, 68, 80, 54, 78, 28 };
        // Columns that go, in this order and one at a time, when there is no room for them all (they are in the row's tooltip).
        static readonly string[] Spare = { "runs", "stut" };
        double buildMin = 230;   // (the build's own column gives way last, so "Fair" and the arrow stay in view)
        HashSet<string> left = new HashSet<string>();
        internal static HashSet<string> LeftOut(double room, bool videos)
        {
            var o = new HashSet<string>(); if (!videos) o.Add("video");
            foreach (var c in Spare) if (Needs(o) > room) o.Add(c);
            return o;
        }
        internal static double Needs(HashSet<string> without) => Cols.Select((c, i) => without.Contains(c) ? 0 : ColW[i] < 0 ? 230 : ColW[i]).Sum();
        double tableRoom = 1200; string heldRow; Border tableHead;   // (tableHead: the row of headings, for the tour)
        string NotShown(BuildLine ln)
        {
            string f(double? v, string how, string unit) => v == null ? "–" : U.F(v.Value, how) + unit;
            var o = new List<string> { "0.1% low " + f(ln.Low01, "0.0", ""), "its runs differ by " + (ln.NoiseKnown ? "±" + U.F(ln.Noise, "0.0") : "–"), "smooth " + f(ln.Smooth, "0", "%"), "latency " + f(ln.Lat, "0", " ms"),
                "held back by " + (string.IsNullOrEmpty(ln.Bound) ? "–" : ln.Bound), "RAM " + f(ln.Ram, "0.0", " GB"), "VRAM " + f(ln.Vram, "0.0", " GB") }.Where(x => !x.EndsWith("–")).ToList();
            if (left.Contains("stut") && ln.Stutters != null) o.Add("stutters " + f(ln.Stutters, "0", "")); if (left.Contains("runs")) o.Add(ln.Runs + (ln.Runs == 1 ? " run" : " runs"));
            return o.Count == 0 ? "" : "\n" + string.Join(" · ", o);
        }
        bool ColHidden(string c) => left.Contains(c);
        Grid ColGrid()
        {
            var g = new Grid();
            for (int i = 0; i < Cols.Length; i++)
                g.ColumnDefinitions.Add(ColHidden(Cols[i]) ? new ColumnDefinition { Width = new GridLength(0) } : Cols[i] == "build" ? new ColumnDefinition { MinWidth = buildMin } : new ColumnDefinition { Width = new GridLength(WidthOf(i)) });
            return g;
        }
        // The short table before advanced mode is on (FirstTest.cs), in plain words. picking: a row shows its build (PickedBuild.cs), beside the
        // table where there is room, else under the row. Not while two builds stand head to head: a row marks A and B there.
        static readonly string[] FewCols = { "rank", "video", "build", "fps", "low", "stut", "runs", "chev" }, PickCols = { "rank", "build", "fps", "low", "stut" };
        bool few, picking, beside; double WidthOf(int i) => few && Cols[i] == "low" ? 84 : ColW[i];
        void Put(Grid g, UIElement e, string col) { Grid.SetColumn(e, Array.IndexOf(Cols, col)); if (ColHidden(col)) e.Visibility = Visibility.Collapsed; g.Children.Add(e); }
        UIElement TableView(List<BoardRow> board)
        {
            var dock = new DockPanel(); var head = BoardHead(board); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head); dock.Children.Add(Table(board)); return dock;
        }
        // Over the table: its title, and what can be done with the whole of it.
        DockPanel BoardHead(List<BoardRow> board)
        {
            var seen = SeenNow; var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            // (which benchmarks are never averaged together: another set of capture tools, or cars that differ every run)
            var selected = BoardSet; var mine = boardSets.Where(set => set != NoBenchmark && (set == selected || HasRuns(set) && !OnBoard(set, selected) && !boardSets.Any(o => o != set && HasRuns(o) && OnBoard(set, o)))).ToList();
            string named(string set) => SingleTests ? BoardShown(set) : BoardPart(set);
            var picker = new Button { Content = named(selected) + "  ▾", Style = (Style)win.FindResource("Tool"), MaxWidth = 320,
                ToolTip = "Choose the leaderboard: each set of capture tools has its own",
                Visibility = mine.Count > 1 ? Visibility.Visible : Visibility.Collapsed };
            picker.Click += (s, e) =>
            {
                var menu = new ContextMenu { PlacementTarget = picker };
                foreach (var set in mine)
                {
                    var item = new MenuItem { Header = named(set), IsCheckable = true, IsChecked = set == BoardSet };
                    item.Click += (sender, args) => { benchSig = null; ShowBoard(set); };
                    menu.Items.Add(item);
                }
                Shell.OpenMenu(menu);
            };
            DockPanel.SetDock(picker, Dock.Right);
            head.Children.Add(picker);
            var title = Tx("Leaderboard", 20, TxtC, FontWeights.SemiBold); title.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(title, Dock.Left); head.Children.Add(title);
            // (the community board is the website: the way to it from the page that makes its results)
            var site = Flat(SiteName, "\uE774", () => U.Open(CommunitySite), SiteTip + "\nYour own fair runs go there when Settings > Share my benchmark results is on");
            DockPanel.SetDock(site, Dock.Right); if (seen >= Seen.TwoBuilds) head.Children.Insert(1, site);
            if (board.Count > 0) { var share = Flat("Share", "\uE72D", ShareBoard, "A picture of this leaderboard to paste into a chat"); DockPanel.SetDock(share, Dock.Right); head.Children.Insert(1, share); }
            if (hasOlder.TryGetValue(Series, out var past) && past)
            {
                var versions = new CheckBox { Style = (Style)win.FindResource("Tick"), FontSize = 13, Content = "Show older versions", IsChecked = OlderVersions, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
                    ToolTip = "Off: only the newest version of each build is here. On: the older ones you tested stand here too, each in its own place" };
                versions.Click += (s, e) => ShowOlderVersions(versions.IsChecked == true); DockPanel.SetDock(versions, Dock.Right); head.Children.Insert(head.Children.IndexOf(title), versions);   // (left of the buttons)
            }
            if (BaselineWatch.Setup != "")
            {
                var watch = Flat("Baseline watch", "\uE7BA", () => ShowLabText("Baseline watch", () =>
                    BaselineWatch.LastFinding == "" ? "Waiting for a finished benchmark." : BaselineWatch.LastFinding));
                watch.ToolTip = "Baseline setup " + BaselineWatch.Setup;
                DockPanel.SetDock(watch, Dock.Right);
                head.Children.Insert(1, watch);
            }
            return head;
        }
        // The builds of a board as the leaderboard and a build's page show them, by their places.
        void MakeLines(List<BoardRow> board)
        {
            // one line per build (and system): the average of every counted run of the build on this board, each run once (the row opens
            // to the runs); memory, latency and what bounds it stay those of its best setup
            var lines = board.GroupBy(b => b.Line).Select(gr =>
            {
                var number = NumberOf(gr); var best = number.Best;
                var runs = gr.SelectMany(Timed).Distinct().ToList(); var fpsAll = number.Runs.Select(ri => ri.Fps).ToList();
                double? spread = fpsAll.Count >= 2 ? (fpsAll.Max() - fpsAll.Min()) / 2 : (double?)null;
                var ln = new BuildLine { Build = best.Build, Best = best, Setups = gr.OrderByDescending(b => b.Med).ToList(), Fps = number.Fps, Low = number.Low ?? 0, Low01 = RunsStat(runs, "fps_01pct_low"), Stutters = RunsStat(runs, "hitches"), Runs = gr.Sum(b => b.Runs), Noise = spread ?? best.Noise, NoiseKnown = spread != null || best.NoiseKnown };
                var mem = SetupMem(best); ln.Ram = mem.Item1; ln.Vram = mem.Item2; ln.Spill = mem.Item3; var mr = MiddleRun(best); var dmr = mr != null ? DeepView.DeepOf(mr) : null; ln.Lat = dmr?.LatencyMs; ln.Smooth = dmr?.SmoothPct; ln.Bound = mr == null ? null : BoundOfRun(mr, out ln.BoundPct);
                return ln;
            }).ToList();
            // (only builds with the same picture settings are ranked together, those most builds have first: 4K costs far more than 1440p)
            var pictures = BoardFacts.Pictures(lines.Select(l => (l.Best.Size, l.Best.Upscaler)).ToList()); for (int i = 0; i < lines.Count; i++) lines[i].Picture = pictures[i];
            var alike = lines.GroupBy(l => l.Picture).OrderByDescending(g => g.Count(l => !l.Best.Older)).ThenByDescending(g => g.Sum(l => l.Runs)).Select(g => g.OrderBy(x => x.Best.Older).ThenByDescending(x => x.Fps).ToList()).ToList();
            foreach (var g in alike) for (int i = 0; i < g.Count; i++) g[i].Rank = g[i].Best.Older ? 0 : i + 1;
            lines = alike.SelectMany(g => g).ToList(); picturesDiffer = alike.Count > 1;
            // close calls: a build within the noise of the one above it (its runs' spread, else the usual 2%) is a tie
            for (int i = 1; i < lines.Count; i++)
            {
                if (lines[i - 1].Best.Spin.AnyRules != lines[i].Best.Spin.AnyRules || lines[i - 1].Picture != lines[i].Picture) continue;
                double gap = lines[i - 1].Fps - lines[i].Fps, noise = Math.Max(lines[i - 1].NoiseKnown ? lines[i - 1].Noise : lines[i - 1].Fps * 0.02, lines[i].NoiseKnown ? lines[i].Noise : lines[i].Fps * 0.02);
                if (gap <= noise) lines[i].Tie = $"Within the noise of #{lines[i - 1].Rank} ({gap:0.0} fps apart, noise about ±{noise:0.0}): treat them as a tie" + (lines[i].NoiseKnown && lines[i - 1].NoiseKnown ? "" : "\n(one run: the usual 2% noise is assumed)");
            }
            lengthsDiffer = lines.Select(l => l.Best.Spin.Seconds).Distinct().Count() > 1;
            benchLines = lines;
        }
        UIElement Table(List<BoardRow> board)
        {
            few = SeenNow != Seen.All; picking = few && cmp[0] == null && cmp[1] == null; beside = picking && tableRoom >= PickedRoom; bool videos = board.Any(b => NewestVideo(b.Build) != null); double room = beside ? ListWide : dashBeside ? (tableRoom - 24) / 2 : tableRoom;
            left = picking ? Cols.Where(c => !PickCols.Contains(c) && !(c == "chev" && !beside)).ToHashSet() : few ? Cols.Where(c => !FewCols.Contains(c) || c == "video" && !videos).ToHashSet() : LeftOut(room, videos); buildMin = Math.Max(150, Math.Min(230, 230 - (Needs(left) - room)));
            var dock = new DockPanel();
            // (sorted by a column the short table leaves out, from when it was the whole one: by fps, so the order is always one that shows)
            var (sort, down) = few && ColHidden(benchSort) ? ("fps", true) : (benchSort, benchDesc);
            // header row (click: sort)
            var hg = ColGrid(); hg.Height = 28; DockPanel.SetDock(hg, Dock.Top);
            var hb = new Border { Child = hg, BorderBrush = Brush(LineC), BorderThickness = new Thickness(0, 0, 0, 1), ToolTip = picking ? "Click a build to see more of it · right-click: more · click a heading: sort" : "Click a row: A, then B · Ctrl-click: C · right-click: more · click a heading: sort" }; tableHead = hb; DockPanel.SetDock(hb, Dock.Top);
            foreach (var c in new[] { Tuple.Create("rank", "#", "fps", "Rank by fps"), Tuple.Create("build", "BUILD", "build", "The build, its best setup and what it ran with"), Tuple.Create("fps", "FPS", "fps", "Median fps of a run: the middle frame of its timed seconds. A build's row shows the average of all its runs: open the row to see each one"), Tuple.Create("low", "1% LOW", "low", "fps of the slowest 1% of frames (the average of its runs)"), Tuple.Create("stut", "STUTTERS", "stut", "Frames that took over twice as long as the ones just before, neighbours counted as one, per run (the average of its runs)"), Tuple.Create("runs", "RUNS", "runs", "Timed runs"), Tuple.Create("fair", "FAIR", "fair", "Do the settings it asked for show in the game's log?") })
            {
                var key = c.Item3; bool on = sort == key && c.Item1 != "rank"; var says = few && c.Item1 == "low" ? "SLOWEST" : c.Item2;
                var t = c.Item1 == "build" || c.Item1 == "rank" ? Tx(says + (on ? (down ? " ↓" : " ↑") : ""), 11, on ? TxtC : Txt3C, FontWeights.SemiBold) : Num(says + (on ? (down ? " ↓" : " ↑") : ""), 11, on ? TxtC : Txt3C, FontWeights.SemiBold);
                if (c.Item1 == "rank") t.HorizontalAlignment = HorizontalAlignment.Center;
                if (c.Item1 == "fair") { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; }
                var hit = new Border { Background = Brushes.Transparent, Child = t, Cursor = Cursors.Hand, ToolTip = c.Item4, Padding = new Thickness(0, 0, on || c.Item1 == "build" || c.Item1 == "rank" || c.Item1 == "fair" ? 0 : 8, 0) };   // (the sort arrow stands in the gap beside the column: a narrow one cut it off)
                hit.MouseLeftButtonUp += (s, e) => { if (sort == key) { benchSort = key; benchDesc = !down; } else { benchSort = key; benchDesc = key != "build" && key != "stut"; } Lab.Set("BenchSort", benchSort + "|" + (benchDesc ? "1" : "0")); benchSig = null; ShowBench(); };
                Put(hg, hit, c.Item1);
            }
            dock.Children.Add(hb);
            MakeLines(board); var lines = benchLines.ToList();
            var find = filters[Series];
            lines = foundLines = find == "" ? lines : lines.Where(l => l.Setups.Any(b => (b.Key + " " + b.Build + " " + b.Note).IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();   // (after the averages and places are made: the one build found is not #1 for that)
            Func<BuildLine, double> sortBy = sort == "low" ? (x => x.Low) : sort == "stut" ? (x => x.Stutters ?? 1e9) : sort == "runs" ? (x => (double)x.Runs) : sort == "fair" ? (x => { var f = FairCached(Timed(x.Best).LastOrDefault() ?? ""); return f?.Ok == true ? 2 : f?.Ok == null ? 1 : 0; }) : (Func<BuildLine, double>)(x => x.Fps);
            if (sort == "build") lines = (down ? lines.OrderByDescending(x => U.Pretty(x.Build)[0]) : lines.OrderBy(x => U.Pretty(x.Build)[0])).ToList();
            else lines = (down ? lines.OrderByDescending(sortBy) : lines.OrderBy(sortBy)).ThenByDescending(x => x.Fps).ToList();
            var pictures = benchLines.Select(l => l.Picture).Distinct().ToList(); lines = lines.OrderBy(x => pictures.IndexOf(x.Picture)).ThenBy(x => x.Best.Older).ToList();   // (whatever it is sorted by, as on the website)
            var list = new StackPanel();
            (double, double?) bestsOf(string picture) { var placed = benchLines.Where(x => !x.Best.Older && x.Picture == picture).ToList(); return placed.Count > 1 ? (placed.Max(x => x.Low), placed.Min(x => x.Stutters)) : (0, null); }
            bool systems = lines.Select(x => SavedResult.SystemOfRuns(x.Best.Labels)).Distinct().Count() > 1;
            for (int i = 0; i < lines.Count; i++)
            {
                var ln = lines[i];
                if (picturesDiffer && (i == 0 || lines[i - 1].Picture != ln.Picture)) { var its = Tx(ln.Picture, 13, TxtC, FontWeights.SemiBold); its.Margin = new Thickness(8, i == 0 ? 10 : 20, 0, 6); its.ToolTip = PictureTip; list.Children.Add(its); }
                list.Children.Add(BuildRowView(ln, bestsOf(ln.Picture), systems));
                if (picking) { if (!beside && picked == ln.Line) list.Children.Add(Gap(PickedView(ln, 170, tableRoom), 4)); } else if (benchOpen.Contains(ln.Line)) list.Children.Add(RunsView(ln, room));
            }
            if (lines.Count == 0) list.Children.Add(filters[Series] != ""
                ? Empty("No build matches \"" + filters[Series] + "\".", "Clear the search", () => { var hs = E<TextBox>("HeadSearch"); if (hs != null) hs.Text = ""; filters[Series] = ""; SafeRefresh(); })
                : Empty(!resultsIn ? "Reading your results..." : IsBenchmarkBoard(BoardSet) ? "No benchmark on Series " + Series + " yet. Press Run a test." : IsFlightBoard(BoardSet) ? "No camera flights on Series " + Series + " yet." : board.Count == 0 && BoardRows().Count == 0 ? "No tests on Series " + Series + " yet." : "Nothing timed on Series " + Series + " yet."));
            dock.Children.Add(list); return dock;
        }
        // bests: the best 1% low and the fewest stutters of those it is ranked with. systems: it holds results of Windows and of Linux.
        UIElement BuildRowView(BuildLine ln, (double Low, double? Stutters) bests, bool systems)
        {
            var b = ln.Best; bool isA = Same(cmp[0], b) || ln.Setups.Any(x => Same(cmp[0], x)), isB = Same(cmp[1], b) || ln.Setups.Any(x => Same(cmp[1], x)), isC = ln.Setups.Any(x => Same(cmpC, x));
            var g = ColGrid(); g.MinHeight = picking ? 33 : 42;
            var mark = isA ? "#F2709C" : isB ? "#4FD1C5" : isC ? ColC : null;
            var rank = Tx(b.Older ? "–" : ln.Rank.ToString(), 13, ln.Rank == 1 ? AccC : Txt2C, ln.Rank <= 3 && !b.Older ? FontWeights.SemiBold : FontWeights.Normal); rank.HorizontalAlignment = HorizontalAlignment.Center;
            var place = new Grid { Background = Brushes.Transparent }; if (ln.Tie != null) place.ToolTip = ln.Tie; place.Children.Add(rank);
            Put(g, place, "rank");
            if (NewestVideo(ln.Build) is RunVideo video)
            {
                var play = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Watch this build's newest benchmark video", Child = VideoMark(22) }; AutomationProperties.SetName(play, "Watch the video");
                play.MouseLeftButtonUp += (s, e) => { e.Handled = true; ShowVideo(video); }; Put(g, play, "video");
            }
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var p = U.Pretty(ln.Build); var nt = new TextBlock { FontSize = 13, Foreground = Brush(TxtC), TextTrimming = TextTrimming.CharacterEllipsis };
            if (mark != null) nt.Inlines.Add(new Run((isA ? "A" : isB ? "B" : "C") + "  ") { Foreground = Brush(mark), FontWeight = FontWeights.Bold });
            nt.Inlines.Add(new Run(p[0]) { FontWeight = FontWeights.SemiBold }); if (p[1] != "") nt.Inlines.Add(new Run("  " + p[1]) { Foreground = Brush(Txt2C), FontSize = 11 });
            var nameLine = new DockPanel(); if (systems) { var sm = SystemMark(SavedResult.SystemOfRuns(ln.Best?.Labels)); DockPanel.SetDock(sm, Dock.Left); nameLine.Children.Add(sm); } nameLine.Children.Add(nt); name.Children.Add(nameLine);
            // (one line: a chip that does not fit whole is left off, never cut)
            var chips = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Height = 19, ClipToBounds = true };
            string bare(string s) => Regex.Replace(s, "[^A-Za-z0-9]", "").ToLowerInvariant();
            if (!bare(ln.Build).StartsWith(bare(Shown(b.Key))) && bare(Shown(b.Key)) != bare(p[0] + p[1])) { var kt = Tx(Shown(b.Key), 11, Txt3C); kt.Margin = new Thickness(0, 0, 8, 0); chips.Children.Add(kt); }   // (its setup, where that says more than the build's name)
            if (b.Older || b.Spin.Flight && !b.Spin.Locked) { var oc = Chip(b.Spin.Flight && !SingleTests ? "cars differ every run" : "older version"); oc.ToolTip = LockedTip(b.Spin); chips.Children.Add(oc); }
            if (lengthsDiffer && b.Spin.Seconds > 0) { var lc = Chip(b.Spin.Seconds + " s"); lc.ToolTip = LengthTip(b.Spin.Seconds); chips.Children.Add(lc); }
            var chipRun = Timed(b).LastOrDefault(); foreach (var c in RunChips(chipRun)) chips.Children.Add(c);
            if (!string.IsNullOrEmpty(b.Note)) chips.Children.Add(Tx("· " + b.Note, 11, "#B9A4DE"));
            if (Setups.GameChanged(b) is string changed) { var gc = Tx("· game file changed", 11, WarnC); gc.ToolTip = $"The game's file was replaced under the same name: {changed} ran another one than the newest run. Archive or delete the older runs, or test the new file under its own name"; chips.Children.Add(gc); }
            if (!few && chips.Children.Count > 0) name.Children.Add(chips); Put(g, name, "build");
            var fps = Num(U.F(ln.Fps, "0.0"), 15, ln.Rank == 1 ? AccC : TxtC, FontWeights.SemiBold); fps.Margin = new Thickness(0, 0, 8, 0); Put(g, fps, "fps");
            // (the best of a column in the colour of the best, whichever build has it)
            Func<string, bool, TextBlock> cell = (s, best) => { var t = Num(s, 13, best ? AccC : Txt2C, best ? FontWeights.SemiBold : FontWeights.Normal); t.Margin = new Thickness(0, 0, 8, 0); return t; };
            Put(g, cell(ln.Low > 0 ? U.F(ln.Low, "0.0") : b.Low, !b.Older && bests.Low > 0 && U.F(ln.Low, "0.0") == U.F(bests.Low, "0.0")), "low");
            var st = cell(ln.Stutters != null ? U.F(ln.Stutters.Value, "0") : Pending(), !b.Older && ln.Stutters != null && bests.Stutters != null && U.F(ln.Stutters.Value, "0") == U.F(bests.Stutters.Value, "0"));
            if (ln.Stutters > 20) st.Foreground = Brush(BadC); Put(g, st, "stut");
            // (the number of runs opens the row to them too, as its arrow does: every run of the build, one a line)
            bool open = picking ? !beside && picked == ln.Line : benchOpen.Contains(ln.Line); Action openRuns = () => { if (picking) { PickLine(ln); return; } if (!benchOpen.Remove(ln.Line)) benchOpen.Add(ln.Line); benchSig = null; ShowBench(); };
            var runsCell = cell(ln.Runs.ToString(), false); runsCell.Cursor = Cursors.Hand; runsCell.Background = Brushes.Transparent; runsCell.ToolTip = open ? "Hide its runs" : (ln.Runs == 1 ? "Show its run" : $"Show all {ln.Runs} runs") + (OtherLength(ln.Line).Sum(r => Timed(r).Count) is > 0 and var more ? $", and {more} of another length or picture, not in its average" : "");
            runsCell.MouseLeftButtonUp += (s, e) => { e.Handled = true; openRuns(); };
            Put(g, runsCell, "runs");
            Put(g, FairBadge(Timed(b).LastOrDefault()), "fair");
            var chev = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = picking ? open ? "Close" : "See more of this build" : open ? "Hide its runs" : "Show its runs", Child = new TextBlock { Text = open ? "\uE70E" : "\uE70D", FontFamily = LabFont.Icons, FontSize = 11, Foreground = Brush(Txt2C), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            chev.MouseLeftButtonUp += (s, e) => { e.Handled = true; openRuns(); };
            Put(g, chev, "chev");
            var row = new Border { Child = g, BorderBrush = Brush("#221E2B"), BorderThickness = new Thickness(0, 0, 0, 1), Cursor = Cursors.Hand, CornerRadius = new CornerRadius(6), Padding = new Thickness(0, 4, 0, 4), ToolTip = b.Tip + NotShown(ln) };
            if (picking && picked == ln.Line) row.Background = Brush(RaisedC);
            else if (mark != null) { row.Background = Tint(mark, 0x16); row.BorderBrush = Brush(mark); row.BorderThickness = new Thickness(2, 0, 0, 1); }
            else { row.Background = Brushes.Transparent; row.MouseEnter += (s, e) => row.Background = Brush("#1C1824"); row.MouseLeave += (s, e) => row.Background = Brushes.Transparent; }
            void press()
            {
                if (picking) { PickLine(ln); return; }
                lastPicked = b.Labels; lastPickedRun = false; var k = FindBuild(b.Build); if (k != null) E<ComboBox>("BuildBox").SelectedItem = k;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { cmpC = Same(cmpC, b) ? null : b; benchSig = null; ShowBench(); return; }
                ToggleRow(b); benchSig = null; ShowBench();
            }
            // (the page is made anew by a press: with the keyboard the same row is the one held after it)
            Pressable(row, NameAmong(b, benchLines.Select(l => l.Best), true) + ", " + U.F(ln.Fps, "0.0") + " fps", press); row.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) heldRow = ln.Line; };
            row.Loaded += (s, e) => { if (heldRow == ln.Line) { heldRow = null; if (Keyboard.FocusedElement is not TextBox) row.Focus(); } };
            row.ContextMenu = new ContextMenu(); row.ContextMenuOpening += (s0, e0) => row.ContextMenu = RowMenu(b);   // (made when opened: it looks through the results and the queue)
            return row;
        }
        // An entry for every other build on the board: a click puts the two head to head.
        IEnumerable<MenuItem> CompareWith(BoardRow best, string build)
        {
            var rows = BoardRows().Where(x => !x.Archived).ToList();
            foreach (var o in NumbersOf(rows.Where(x => x.Line != (best?.Line ?? build))))
            {
                var item = new MenuItem { Header = NameAmong(o.Best, rows, systems: true) + "   " + o.FpsText + " fps" }; var other = o.Best;
                item.Click += (s, e) => { cmp[0] = null; cmp[1] = null; SetSlot(0, best); SetSlot(1, other); benchDetail = buildPage = null; if (playMode) E<RadioButton>("ModeBench").IsChecked = true; benchSig = null; ShowBench(); };
                yield return item;
            }
        }
        ContextMenu RowMenu(BoardRow r) => BuildMenu(r.Build, r);
        // One menu for a build, the same on a library card and a leaderboard row: Play, Run a test, Compare with,
        // Delete a build's files (to the Recycle Bin, so it can be brought back; for good only after asking for that) after asking; its results stay, hidden with the archived.
        void DeleteBuild(string build, KnownBuild k, List<Tuple<string, string>> setups)
        {
            var dir = BuildFolder(k); if (dir == null) return;
            // (a build added from where it lies stays where it is: that folder is the person's, not the Lab's)
            if (Theirs(dir))
            {
                if (!Box($"Remove {U.PrettyFull(build)} from the Lab?\n\nIts folder ({dir}) is yours and stays as it is. The Lab only stops showing the build. Its test results are kept, hidden with the archived.\n\n\"Show hidden builds\" below the builds brings it back.", "Remove build", "Remove", true)) return;
                HideBuild(build, setups); Toast("Build removed", U.Pretty(build)[0] + " is no longer shown. Its folder is untouched", Txt2C, null); return;
            }
            if (playProc != null && !playProc.HasExited && playName == k.Name) { Msg("Close the game first: it is being played.", "Delete build"); return; }
            if (warming == k.Name || Runner.Current != null) { Msg("Wait until the warm-up or the test going on is over.", "Delete build"); return; }
            var keep = NotOnlyThisBuild(k, dir); if (keep != null) { Msg($"{U.Pretty(build)[0]} is not deleted: {keep}.\n\nIts files are in {dir}", "Delete build"); return; }
            var bin = Os.Name == "Linux" ? "Trash" : "Recycle Bin";
            long size = 0; try { size = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var kept = KeptDownloads.All().FirstOrDefault(x => x.Build.Equals(U.Leaf(dir), StringComparison.OrdinalIgnoreCase));
            var back = kept == null ? "" : $" Its download from {kept.When.ToString("d MMM yyyy", U.Inv)} is kept: Add build can put it back.";
            bool ask(string why) => why == null
                ? Box($"Delete {U.Pretty(build)[0]} {U.Pretty(build)[1]}?\n\nIts folder ({dir}, {Bytes(size)}) goes to the {bin}, where you can restore it.{back} Its test results are kept, hidden with the archived.", "Delete build", "Delete", true)
                : Box($"Delete {U.Pretty(build)[0]} {U.Pretty(build)[1]} for good?\n\nIts folder ({dir}, {Bytes(size)}) can't go to the {bin}: {why}.{(kept == null ? " If you delete it, it can't be brought back." : back)} Its test results are kept, hidden with the archived.", "Delete build", "Delete for good", true);
            try
            {
                var gone = BinDelete.Run(dir, () => Os.Desktop.BinRefuses(dir, size), () => Os.Desktop.ToBin(dir), ask, BinDelete.ForGood); if (gone == Deleted.No) return; TakeOver.Forget(k.Name);   // (added again, it is a new one)
                foreach (var a in setups) Data.ToggleArchived(a.Item1, a.Item2);
                if (playPick == build) playPicked = false; cardsSig = null; buildsStamp = null; refChanged = true; SafeRefresh();
                Toast("Build deleted", U.Pretty(build)[0] + (gone == Deleted.InBin ? " is in the " + bin : " is deleted for good"), Txt2C, null);
            }
            catch (Exception e) { Msg("Could not delete it: " + e.Message, "Delete build"); }
        }
        // Whether a build lies in a folder of the person's own, not in the Lab's Builds folder or only linked there: the Lab never deletes that one.
        static bool Theirs(string dir) => !Paths.In(dir, Lab.Builds) || new DirectoryInfo(dir.TrimEnd('\\', '/')).LinkTarget != null;
        string BuildFolder(KnownBuild k) { var dir = KnownBuild.FolderOf(k, allBuilds ?? new List<KnownBuild>()); return Directory.Exists(dir ?? "") ? dir : null; }
        // Why a build's folder may not be deleted: it holds more than that build (a program picked straight from Downloads has that whole
        // folder as its own). Null: it may.
        string NotOnlyThisBuild(KnownBuild k, string dir)
        {
            if (OtherLab.Borrowed(dir)) return OtherLab.NotHere;
            if ((k.Info ?? "").StartsWith("preset of ")) return "it is a " + k.Info + ", with no files of its own";
            bool holds(string f) => !string.IsNullOrEmpty(f) && Paths.In(f, dir);
            if (holds(Lab.Root) || holds(Lab.Data) || holds(Lab.Builds) || holds(Lab.MySave) || holds(Lab.BenchSave)) return "its folder also holds the Test Lab's files";
            if (holds(Lab.GameDir) || holds(Lab.Ps5Dir)) return "its folder also holds the game's files";
            if (OwnFolder.Shared(dir) != null || Os.Desktop.PersonFolders().Any(f => holds(f.Dir)) || holds(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"))) return "its folder also holds other files of yours";
            var other = KnownBuild.AlsoIn(dir, k, allBuilds ?? new List<KnownBuild>());
            return other == null || BuildProgram.OneDownload(k, other) ? null : $"its folder also holds {U.PrettyFull(other.Name)}";
        }
        // Open folder, Rename, Archive; a row adds what is about that setup.
        ContextMenu BuildMenu(string build, BoardRow r)
        {
            var m = new ContextMenu(); Func<string, Action, bool, MenuItem> add = (t, a, on) => { var mi = new MenuItem { Header = t, IsEnabled = on }; mi.Click += (s, e) => a(); m.Items.Add(mi); return mi; };
            var k = FindBuild(build); var shown = U.Pretty(build)[0];
            var best = r ?? BoardRows().Where(x => x.Build == build && !x.Archived).OrderByDescending(x => x.Med).FirstOrDefault();
            add("Play", () => PlayBuild(build), k != null && Runner.Current == null);
            add("Run a test…", () => { E<ComboBox>("BuildBox").SelectedItem = k; BenchmarkDialog(); }, k != null);
            add("Open its page", () => OpenBuildPage(best.Line), best != null);
            if (VideosOf(build, r).FirstOrDefault() is RunVideo video) add("Watch video", () => ShowVideo(video), true);
            if (r != null)
            {
                add("Use this setup as the watch baseline", () => { Lab.Set("WatchBaseline", r.Key); RunExport.WriteIndex(Lab.R("baseline-watch.txt"), ""); benchSig = null; ShowBench(); Box("Watching against " + r.Key, "Baseline watch"); }, true);
                add("Check against baseline", () => ShowLabText("Baseline watch", () => BaselineWatch.Check(BaselineWatch.Setup, r.Key)), true);
            }
            var with = new MenuItem { Header = "Compare with", IsEnabled = best != null }; m.Items.Add(with);
            foreach (var other in CompareWith(best, build)) with.Items.Add(other);
            m.Items.Add(new Separator());
            if (playMode && k != null)
            {
                // (Play's own: the shader warm-up and the build's release notes, as beside the Play button)
                if (!string.IsNullOrEmpty(k.Exe) && WarmCmd(k.Exe, () => { }) != null) add(warming == k.Name ? "Stop the warm-up" : "Warm up shaders", () => { if (warming == null) AskShaders(k, () => WarmShaders(k)); else if (warming == k.Name) StopWarm(); }, warming == null || warming == k.Name);
                var log = Changelog(k); add("What's new", () => { if (log != null) ShowNotes("What's new in " + U.Pretty(build)[0], U.Read(log)); }, log != null);
            }
            add("Open folder", () => { var d = k?.Dir; if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) Os.Desktop.OpenFolder(d); }, !string.IsNullOrEmpty(k?.Dir));
            add(Pins().Contains(build) ? "Unpin" : "Pin to the top", () => TogglePin(build), true);
            add("Desktop shortcut", () => DesktopShortcut(build), k != null);
            add("Rename…", () => { var t = Ask($"The name shown for {build}. Empty: its own name.", "Rename", U.Names().TryGetValue(build, out var cur) ? cur : shown, "Save"); if (t == null) return; if (t.Trim() != "" && Data.ShownAlready(t, build)) { Toast("That name is taken", $"Another build is shown as {t.Trim()} already. Give this one a name of its own.", BadC, null); return; } U.SetName(build, t); benchSig = null; refChanged = true; SafeRefresh(); }, true);
            var all = new[] { "X", "S" }.SelectMany(s => boards[s]).ToList();
            var arch = all.Where(x => x.Build == build).Select(x => Tuple.Create(x.Mode, x.Key)).Distinct().ToList(); bool isArch = all.Any(x => x.Build == build) && all.Where(x => x.Build == build).All(x => x.Archived);
            if (playMode) add("Hide", () => HideBuild(build, arch.Where(a => !all.First(x => x.Mode == a.Item1 && x.Key == a.Item2).Archived)), true);
            else add(isArch ? "Bring back" : "Archive", () => { foreach (var a in arch) if (all.First(x => x.Mode == a.Item1 && x.Key == a.Item2).Archived == isArch) Data.ToggleArchived(a.Item1, a.Item2); refChanged = true; SafeRefresh(); }, arch.Count > 0);
            if (playMode) add(BuildFolder(k) is string at && Theirs(at) ? "Remove build…" : "Delete build…", () => DeleteBuild(build, k, arch.Where(a => !all.First(x => x.Mode == a.Item1 && x.Key == a.Item2).Archived).ToList()), BuildFolder(k) != null);
            if (r == null) return m;
            // about this setup
            m.Items.Add(new Separator());
            var last = Timed(r).LastOrDefault();
            if (last != null) add("Share its newest result…", () => ShareResult(last), Community.WhereItIs(last)?.StartsWith("Shared") != true && !Report.Preview);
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
        // One run's parts on its page: each place with its fps and 1% low; null: a test of one part.
        static UIElement PartCells(string label)
        {
            var parts = FlightPlaces.Averages(label); if (parts.Count == 0) return null;
            var g = new UniformGrid { Columns = 5 };
            foreach (var (name, fps, low) in parts)
            {
                var s = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; s.Children.Add(Tx(name, 13, Txt2C));
                var v = Tx(U.F(fps, "0.0"), 20, TxtC, FontWeights.SemiBold); v.Margin = new Thickness(0, 2, 0, 0); s.Children.Add(v); s.Children.Add(Tx("1% low " + U.F(low, "0.0"), 13, Txt3C)); g.Children.Add(s);
            }
            return g;
        }
        // A build's runs under its row: one line each, a column for each part of the benchmark. Their average stands on top.
        UIElement RunsView(BuildLine ln, double room)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
            var other = OtherLength(ln.Line); var labels = ln.Setups.Concat(other).SelectMany(s => (s.Labels ?? "").Split('|').Where(l => l != "").Select(l => new { l, s })).OrderByDescending(x => StartedOf(x.l)).ToList();
            var average = FlightPlaces.Averages(string.Join("|", ln.Setups.Select(s => s.Labels)));
            var names = average.Concat(labels.SelectMany(x => FlightPlaces.Averages(x.l))).Select(p => p.Name).Distinct().ToList();
            bool lows = room >= 800;   // (each part's 1% low goes first where there is little room: it is in the tooltip)
            Grid line(double height, UIElement first, Func<int, UIElement> cell, UIElement last)
            {
                var g = new Grid { Height = height };
                void put(UIElement e, GridLength w) { if (e != null) { Grid.SetColumn(e, g.ColumnDefinitions.Count); g.Children.Add(e); } g.ColumnDefinitions.Add(new ColumnDefinition { Width = w }); }
                put(null, new GridLength(picking ? 0 : ColHidden("video") ? 34 : 64)); put(first, new GridLength(2.4, GridUnitType.Star));
                for (int i = 0; i < names.Count + 2; i++) put(cell(i), new GridLength(i < 2 ? 0.8 : 1.1, GridUnitType.Star));
                put(last, new GridLength(40)); return g;
            }
            Grid numbers(double height, UIElement first, double? fps, double? low, List<(string Name, double Fps, double Low)> parts, string color, UIElement last) => line(height, first, i =>
            {
                if (i < 2) return Num((i == 0 ? fps : low) is double v ? U.F(v, "0.0") : "–", 13, color, i == 0 ? FontWeights.SemiBold : FontWeights.Normal);
                var at = parts.FindIndex(p => p.Name == names[i - 2]); if (at < 0) return Num("–", 13, Txt3C);
                var t = Num("", 13, color); t.Inlines.Clear(); t.Inlines.Add(new Run(U.F(parts[at].Fps, "0.0"))); if (lows) t.Inlines.Add(new Run(" / " + U.F(parts[at].Low, "0.0")) { Foreground = Brush(Txt3C), FontSize = 11 });
                t.ToolTip = $"{parts[at].Name}: {U.F(parts[at].Fps, "0.0")} fps, 1% low {U.F(parts[at].Low, "0.0")}"; return t;
            }, last);
            sp.Children.Add(line(24, Tx("RUN", 11, Txt3C, FontWeights.SemiBold), i => Num(i == 0 ? "FPS" : i == 1 ? "1% LOW" : names[i - 2].ToUpperInvariant(), 11, Txt3C, FontWeights.SemiBold), null));
            if (ln.Runs > 1) sp.Children.Add(numbers(28, Tx("Average", 13, TxtC, FontWeights.SemiBold), ln.Fps, ln.Low > 0 ? ln.Low : null, average, TxtC, null));
            foreach (var x in labels)
            {
                runInfo.TryGetValue(x.l, out var ri); bool warm = x.l.EndsWith("-warm");
                var nm = new TextBlock { FontSize = 13, Foreground = Brush(warm ? Txt3C : Txt2C), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                nm.Inlines.Add(new Run(Shown(x.l))); nm.Inlines.Add(new Run("   " + When(x.l) + (x.s.Size != null ? " · " + x.s.Size : "") + (UpscalerUsed(x.l) is string used ? " · " + used : "") + (warm ? " · warm-up, not counted" : other.Contains(x.s) ? x.s.Spin.Seconds != ln.Best.Spin.Seconds ? $" · timed for {x.s.Spin.Seconds} s, not in the average" : x.s.Spin.Age < ln.Best.Spin.Age ? " · the newer version of the test, not in the average" : x.s.Spin.AnyRules == ln.Best.Spin.AnyRules && x.s.Spin != ln.Best.Spin ? " · the Lab's rules for this build changed, not in the average" : x.s.Spin == ln.Best.Spin ? " · other picture settings, not in the average" : x.s.Spin.Flight && !SingleTests ? " · cars differed, not in the average" : " · older version of the test, not in the average" : "") + (ln.Setups.Count > 1 ? " · " + Shown(x.s.Key) : "")) { Foreground = Brush(Txt3C), FontSize = 11 });
                // (a run whose settings didn't apply says so; else the sign that its page opens)
                UIElement last = FairCached(x.l)?.Ok == false ? FairBadge(x.l) : new TextBlock { Text = "\uE8A7", FontFamily = LabFont.Icons, FontSize = 11, Foreground = Brush(Txt2C), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var row = new Border { Child = numbers(30, nm, ri?.Fps, ri?.Low, FlightPlaces.Averages(x.l), warm ? Txt3C : Txt2C, last), Background = Brushes.Transparent, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(5), ToolTip = "Open this test's page" };
                row.MouseEnter += (s, e) => row.Background = Brush("#1C1824"); row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
                if (!warm && !picking)
                {
                    var tick = new CheckBox { IsChecked = IsTicked(ln, x.l), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Compare (A/B) takes the ticked runs. The leaderboard's own number stays as it is" };
                    var its = x.l; AutomationProperties.SetName(tick, "Use " + Shown(its) + " in Compare"); tick.Click += (s, e) => { e.Handled = true; Tick(ln, its, tick.IsChecked == true); };
                    ((Grid)row.Child).Children.Add(tick);   // (in the first column, which is empty in this list)
                }
                var lab = x.l; Pressable(row, "Open the test " + Shown(lab), () => { benchDetail = lab; benchSig = null; ShowBench(); });
                sp.Children.Add(row);
            }
            return new Border { Child = sp, Background = Brush("#141119"), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 2, 0, 6) };
        }
        static DateTime FileTime(string label)
        {
            try { var idx = Data.Index(); if (idx.TryGetValue(label, out var files) && files.Count > 0) return files.Max(f => f.LastWriteTime); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var st = Lab.R(label + "-status.txt"); return File.Exists(st) ? File.GetLastWriteTime(st) : DateTime.MinValue;
        }
        static string Day(DateTime t) => t == DateTime.MinValue ? "Earlier" : t.Date == DateTime.Today ? "Today" : t.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : t.ToString("ddd d MMM", U.Inv);
        string When(string label) { var t = StartedOf(label); return t == DateTime.MinValue ? (runInfo.TryGetValue(label, out var r) ? r.When : "") : Day(t) + " " + t.ToString("HH:mm", U.Inv); }
    }
}
