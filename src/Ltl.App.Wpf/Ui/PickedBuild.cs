// The leaderboard before advanced mode is on: a short list, and the build picked in it: its fps through the benchmark beside
// another build's, its runs, and what can be done with it (see Bench.cs and BenchTable.cs).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        const double PickedRoom = 1080;   // (from this width on the picked build stands beside the list, else under its row)
        double ListWide => Math.Max(440, Math.Min(620, tableRoom * 0.39));
        string picked;   // (its Line; null: none, which beside the list means the fastest)

        void PickLine(BuildLine ln)
        {
            picked = picked == ln.Line && !beside ? null : ln.Line; benchOpen.Clear(); lastPicked = ln.Best.Labels; lastPickedRun = false;
            if (FindBuild(ln.Build) is { } k) E<ComboBox>("BuildBox").SelectedItem = k; ShowBench();
        }
        UIElement ShortBoard(Seen seen, List<BoardRow> board)
        {
            // (the title stays in place while the list scrolls: the running test stands in it)
            var page = new DockPanel(); var head = BoardHead(board); head.Margin = new Thickness(0, 0, 12, 10); head.MinHeight = 30; DockPanel.SetDock(head, Dock.Top); page.Children.Add(head); SeatNowCard(head);
            ScrollViewer scroll(UIElement what) => new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Child = what, Padding = new Thickness(0, 0, 12, 0) } };
            if (tableRoom >= PickedRoom && !board.Any(b => b.Line == picked)) { MakeLines(board); picked = benchLines.FirstOrDefault()?.Line; }
            var table = Table(board); var list = scroll(Stack(table, NextTips(seen, benchLines)));
            var shown = beside ? benchLines.FirstOrDefault(l => l.Line == picked) : null; if (shown == null) { page.Children.Add(list); return page; }
            var both = new Grid(); both.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ListWide + 24) }); both.ColumnDefinitions.Add(new ColumnDefinition()); both.Children.Add(list);
            // (the graph takes the height the list has, as far as the window goes)
            double high = Math.Max(200, Math.Min(Math.Min(400, win.ActualHeight - 380), benchLines.Count * 42 - 190)); var side = scroll(PickedView(shown, high, tableRoom - ListWide - 24)); Grid.SetColumn(side, 1); both.Children.Add(side);
            page.Children.Add(both); return page;
        }
        // The build it is held against: the fastest with the same picture settings, or for the fastest itself the next.
        BuildLine Against(BuildLine ln) => benchLines.FirstOrDefault(l => l != ln && l.Picture == ln.Picture && l.Best.Older == ln.Best.Older);

        // What can be done with a build: beside its name on the leaderboard and on its page (onPage).
        StackPanel BuildActs(BuildLine ln, bool onPage)
        {
            var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var play = Flat("Play", "\uE768", () => PlayBuild(ln.Build), null, true); play.IsEnabled = FindBuild(ln.Build) != null && Runner.Current == null; acts.Children.Add(play);
            var again = Flat("Test again", null, () => BenchAgain(ln.Best), "Runs this test once more, with the same settings"); again.IsEnabled = CanAgain(ln.Best); acts.Children.Add(again);
            if (!onPage) acts.Children.Add(Flat("Open page", null, () => OpenBuildPage(ln.Line), "Everything about this build on one page"));
            if (!onPage && NewestVideo(ln.Build) is RunVideo video) acts.Children.Add(Flat("Watch", null, () => ShowVideo(video), "This build's newest benchmark video"));
            if (benchLines.Count > 1)
            {
                Button compare = null; compare = Flat("Compare", null, () => { var menu = new ContextMenu { PlacementTarget = compare }; foreach (var item in CompareWith(ln.Best, ln.Build)) menu.Items.Add(item); Shell.OpenMenu(menu); }, "Puts it next to another build, number by number"); acts.Children.Add(compare);
            }
            ((FrameworkElement)acts.Children[^1]).Margin = new Thickness(0);
            return acts;
        }
        Border PickedView(BuildLine ln, double high, double room)
        {
            const string otherC = "#7E7590"; var other = Against(ln); var name = U.Pretty(ln.Build); string runA = MiddleRun(ln.Best), runB = other == null ? null : MiddleRun(other.Best);
            var acts = BuildActs(ln, false);
            var title = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            title.Inlines.Add(new Run(name[0])); if (NameAmong(ln.Best, benchLines.Select(l => l.Best), true).Substring(name[0].Length).Trim() is { Length: > 0 } rest) title.Inlines.Add(new Run("  " + rest) { FontSize = 13, FontWeight = FontWeights.Normal, Foreground = Brush(Txt2C) });
            var top = new DockPanel(); DockPanel.SetDock(acts, Dock.Right); top.Children.Add(acts); top.Children.Add(title);

            RunGlance timed(string run) { if (run == null || Data.FramesOf(run) is not { } f) return null; var g = new RunGlance(); g.Time(f.Ms, f.Places); return g.Line.Count > 1 ? g : null; }
            List<(string Name, double Fps, double Low)> places(BuildLine l) => l == null ? new List<(string, double, double)>() : FlightPlaces.Averages(string.Join("|", l.Setups.Select(s => s.Labels)));
            var a = timed(runA); var b = timed(runB);
            var key = new DockPanel(); var says = Tx("Fps through the benchmark", 13, Txt2C); says.ToolTip = "The line is the middle one of its runs, half a second a point. The numbers are the average of all its runs";
            var marks = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(marks, Dock.Right); key.Children.Add(marks); key.Children.Add(says);
            void mark(UIElement sign, string text) { var t = Tx(text, 13, Txt2C); t.Margin = new Thickness(7, 0, 0, 0); var m = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0) }; m.Children.Add(sign); m.Children.Add(t); marks.Children.Add(m); }
            Border dash(string color) => new Border { Width = 16, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Brush(color), VerticalAlignment = VerticalAlignment.Center };
            if (a?.Stutters.Count > 0) mark(new Ellipse { Width = 7, Height = 7, Fill = Brush(TxtC), VerticalAlignment = VerticalAlignment.Center }, "a stutter");
            var two = new[] { ln.Best, other?.Best }; mark(dash(AccC), NameAmong(ln.Best, two, false, true)); if (other != null) mark(dash(otherC), NameAmong(other.Best, two, false, true));

            var body = Stack(top, Gap(key, 14), Gap(FpsGraph(a, b, places(ln), places(other), high, otherC, SeeStutter(runA)), 12));
            if (a == null) body.Children.Add(Gap(Tx(OrReading("No frame times were kept of its runs."), 13, Txt3C), 6));
            body.Children.Add(Gap(RunsLine(ln), 14)); if (benchOpen.Contains(ln.Line)) body.Children.Add(RunsView(ln, room - 160));
            return new Border { Background = Brush(SurfC), CornerRadius = new CornerRadius(10), Padding = new Thickness(20, 18, 20, 16), Margin = new Thickness(0, 0, 0, 6), VerticalAlignment = VerticalAlignment.Top, Child = body };
        }
        // Its runs in a line, each a way to its page, and all of them with their places under it when asked for.
        DockPanel RunsLine(BuildLine ln)
        {
            var runs = ln.Setups.SelectMany(Timed).Distinct().Where(runInfo.ContainsKey).OrderBy(StartedOf).ToList(); bool open = benchOpen.Contains(ln.Line);
            var d = new DockPanel(); var all = Link(open ? "Hide its runs" : "See every run", () => { if (!benchOpen.Remove(ln.Line)) benchOpen.Add(ln.Line); ShowBench(); }); DockPanel.SetDock(all, Dock.Right); d.Children.Add(all);
            var line = new WrapPanel { VerticalAlignment = VerticalAlignment.Center }; var says = Tx(runs.Count == 1 ? "Its run" : $"Its {runs.Count} runs", 13, Txt2C); says.Margin = new Thickness(0, 0, 18, 0); line.Children.Add(says);
            foreach (var run in runs.TakeLast(8))
            {
                var t = Tx(U.F(runInfo[run].Fps, "0.0"), 13, TxtC, FontWeights.SemiBold); t.Margin = new Thickness(0, 0, 18, 0); t.Cursor = Cursors.Hand; t.Background = Brushes.Transparent; t.ToolTip = When(run) + "\nOpen this test's page";
                Pressable(t, "Open the test with " + t.Text + " fps", () => { benchDetail = run; ShowBench(); }); line.Children.Add(t);
            }
            d.Children.Add(line); return d;
        }
        // Where a moment of a run stands on the graph, 0 to 1: every part of the benchmark has the same width, whatever its length, so
        // two builds stand under each other and a part's numbers have their room. null: a part the graph doesn't have.
        internal static double? AlongGraph(RunGlance run, double at, IList<string> parts)
        {
            if (parts.Count < 2 || run.Parts.Count == 0) return parts.Count < 2 && run.Parts.Count == 0 ? at / run.Seconds : null;
            var p = run.Parts.FirstOrDefault(x => at < x.To); if (p.Name == null) p = run.Parts[^1];
            int i = parts.IndexOf(p.Name); return i < 0 ? null : (i + Math.Clamp((at - p.From) / Math.Max(p.To - p.From, 0.01), 0, 1)) / parts.Count;
        }
        // The other way: the second of a run at a place on the graph.
        internal static double? FromGraph(RunGlance run, double along, IList<string> parts)
        {
            along = Math.Clamp(along, 0, 1); if (parts.Count < 2 || run.Parts.Count == 0) return parts.Count < 2 && run.Parts.Count == 0 ? along * run.Seconds : null;
            int i = Math.Min(parts.Count - 1, (int)(along * parts.Count)); var p = run.Parts.FirstOrDefault(x => x.Name == parts[i]); return p.Name == null ? null : p.From + (along * parts.Count - i) * (p.To - p.From);
        }
        const double GraphLeft = 30; static double GraphHead(int parts) => parts > 1 ? 52 : 8;   // (room for the fps beside it, and for the parts' names over it)
        // Two runs' fps through the benchmark. Over each part, where it starts: its name, its fps, and the other build's.
        // see: what a click on a stutter does (the second it ended at, its ms), go: what a click on a moment of the graph does (its second of run a). null: nothing.
        static FrameworkElement FpsGraph(RunGlance a, RunGlance b, List<(string Name, double Fps, double Low)> partsA, List<(string Name, double Fps, double Low)> partsB, double high, string otherC, Action<double, double> see, Action<double> go = null)
        {
            var names = partsA.Select(p => p.Name).ToList(); bool parts = names.Count > 1; double headHigh = GraphHead(names.Count); var cv = new Canvas { Height = high + headHigh, Background = Brushes.Transparent, ClipToBounds = true };
            List<(double X, double Fps)> along(RunGlance g) => g == null ? new List<(double, double)>() : g.Line.Select(p => (X: AlongGraph(g, p.At, names), p.Fps)).Where(p => p.X != null).Select(p => (p.X.Value, p.Fps)).ToList();
            var lineA = along(a); var lineB = along(b); var fps = lineA.Concat(lineB).Select(p => p.Fps).DefaultIfEmpty(0).ToList();
            double lo = Math.Floor(Math.Max(0, fps.Min() - 2) / 10) * 10, hi = Math.Max(lo + 20, Math.Ceiling((fps.Max() + 2) / 10) * 10);
            void Draw()
            {
                cv.Children.Clear(); double w = cv.ActualWidth; const double x0 = GraphLeft; if (w < 80) return;
                double X(double along01) => x0 + (w - x0) * along01; double Y(double v) => headHigh + (high - 8) * (1 - (v - lo) / (hi - lo));
                void Put(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); cv.Children.Add(e); }
                if (lineA.Count + lineB.Count > 0) foreach (var t in NiceTicks(lo, hi, 4).Where(t => t >= lo && t <= hi)) { cv.Children.Add(new Line { X1 = x0, X2 = w, Y1 = Y(t), Y2 = Y(t), Stroke = Brush(LineC), StrokeThickness = 1 }); Put(Tx(U.F(t, "0"), 11, Txt3C), 0, Y(t) - 8); }
                for (int i = 0; parts && i < names.Count; i++)
                {
                    double x = X((double)i / names.Count), at = i == 0 ? x : x + 10; if (i > 0) cv.Children.Add(new Line { X1 = x, X2 = x, Y1 = 0, Y2 = headHigh + high, Stroke = Brush("#3A3446"), StrokeThickness = 1 });
                    Put(Tx(names[i], 13, Txt2C), at, 0); var n = new TextBlock { Foreground = Brush(TxtC), ToolTip = $"{names[i]}: {U.F(partsA[i].Fps, "0.0")} fps, slowest moments {U.F(partsA[i].Low, "0.0")}" }; n.Inlines.Add(new Run(U.F(partsA[i].Fps, "0.0")) { FontSize = 18, FontWeight = FontWeights.SemiBold });
                    var o = partsB.FirstOrDefault(p => p.Name == names[i]); if (o.Name != null && w / names.Count > 95) n.Inlines.Add(new Run("  " + U.F(o.Fps, "0.0")) { FontSize = 13, Foreground = Brush(otherC) }); Put(n, at, 17);
                }
                foreach (var (line, color, thick) in new[] { (lineB, otherC, 1.3), (lineA, AccC, 2.0) })
                {
                    if (line.Count < 2) continue; var pts = new PointCollection(); foreach (var p in line) pts.Add(new Point(X(p.X), Y(p.Fps)));
                    cv.Children.Add(new Polyline { Points = pts, Stroke = Brush(color), StrokeThickness = thick, StrokeLineJoin = PenLineJoin.Round });
                }
                foreach (var s in a?.Stutters ?? new List<(double At, double Ms)>())
                {
                    if (AlongGraph(a, s.At, names) is not double x || lineA.Count == 0) continue; var on = lineA.OrderBy(p => Math.Abs(p.X - x)).Take(2).OrderBy(p => p.Fps).First();   // (a stutter ends the half second it is in: its point is the lower one beside it)
                    var dot = new Ellipse { Width = 7, Height = 7, Fill = Brush(TxtC), Stroke = Brush(SurfC), StrokeThickness = 1, ToolTip = $"The picture stood still for {U.F(s.Ms / 1000, "0.00")} s" }; ToolTipService.SetInitialShowDelay(dot, 80); Put(dot, X(on.X) - 3.5, Y(on.Fps) - 3.5); if (see == null) continue;
                    // (a dot is small: around it a click still means it)
                    var hit = new Border { Width = 21, Height = 21, Background = Brushes.Transparent, ToolTip = dot.ToolTip }; ToolTipService.SetInitialShowDelay(hit, 80); ToFilm(hit, see, s.At, s.Ms); Put(hit, X(on.X) - 10.5, Y(on.Fps) - 10.5);
                }
            }
            if (go != null) { cv.Cursor = Cursors.Hand; cv.MouseLeftButtonUp += (s, e) => { double x = e.GetPosition(cv).X; if (a != null && x >= GraphLeft && FromGraph(a, (x - GraphLeft) / (cv.ActualWidth - GraphLeft), names) is double at) { e.Handled = true; go(at); } }; }
            // (after the layout that changed its size, as in ResultPage.cs)
            cv.SizeChanged += (s, e) => cv.Dispatcher.BeginInvoke(new Action(Draw), DispatcherPriority.Loaded); cv.Loaded += (s, e) => Draw();
            return cv;
        }
        // The running test's row: beside the leaderboard's title (head) where the room between that and its buttons is enough, else, and on
        // every other page, a row of its own over the page.
        DockPanel nowBeside;
        void SeatNowCard(DockPanel head)
        {
            nowBeside = head; if (head == null) { Seat(0, 0, false); return; }
            // (once it is laid out: its buttons have no width before)
            void Now() { if (!ReferenceEquals(nowBeside, head) || head.ActualWidth <= 0) return; double before = 0, after = 0; foreach (UIElement e in head.Children) if (e.Visibility == Visibility.Visible) { if (DockPanel.GetDock(e) == Dock.Right) after += e.DesiredSize.Width; else before += e.DesiredSize.Width; } Seat(before, after, head.ActualWidth - before - after >= 520); }
            head.Loaded += (s, e) => Now(); head.SizeChanged += (s, e) => head.Dispatcher.BeginInvoke(new Action(Now), DispatcherPriority.Loaded);
        }
        void Seat(double before, double after, bool up)
        {
            var card = (Border)win.FindName("NowCard"); Grid.SetRow(card, up ? 2 : 1); card.VerticalAlignment = up ? VerticalAlignment.Top : VerticalAlignment.Stretch;
            card.Margin = up ? new Thickness(4 + before + 26, 16, after + 34, 0) : new Thickness(0, 0, 0, 6); card.Padding = up ? new Thickness(0) : new Thickness(2, 6, 2, 10); card.BorderThickness = new Thickness(0, 0, 0, up ? 0 : 1);
        }
    }
}
