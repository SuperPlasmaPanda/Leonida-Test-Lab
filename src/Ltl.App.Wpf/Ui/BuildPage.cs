// One build's page: its newest film, how fast it is and whether each version got faster, and its fps through the benchmark with a picture of
// each part. A click on that graph shows the same place in the film. What a build doesn't have (a film, an earlier version, pictures) is left
// out and the rest takes its room. Opened from the leaderboard and from a build's menu; the leaderboard's own numbers are used (MakeLines).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        string buildPage;   // (the build whose page is open: its Line; null: none)
        void OpenBuildPage(string line)
        {
            buildPage = line; benchDetail = null; cmp[0] = cmp[1] = null; if (playMode) E<RadioButton>("ModeBench").IsChecked = true; benchSig = null; ShowBench();
        }

        // Out of a test's page or a build's, back to where it was opened from.
        bool LeavePage() { if ((benchDetail ?? buildPage) == null) return false; if (benchDetail != null) benchDetail = null; else buildPage = null; benchSig = null; ShowBench(); return true; }

        UIElement BuildPage(BuildLine ln)
        {
            var run = MiddleRun(ln.Best); var test = TestOf(run); var shown = VideosOf(ln.Build).OrderByDescending(v => v.Test == test).FirstOrDefault(); var parts = FlightPlaces.Averages(string.Join("|", ln.Setups.Select(s => s.Labels)));
            RunGlance timed(string label) { if (label == null || Data.FramesOf(label) is not { } f) return null; var g = new RunGlance(); g.Time(f.Ms, f.Places); return g.Line.Count > 1 ? g : null; }
            var a = timed(run); AskPage(ln, run, shown, parts.Select(p => p.Name).ToList()); var versions = VersionsOf(ln); double room = Math.Max(400, win.ActualWidth - 74);

            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 16) }; var back = Flat("Back", "\uE72B", () => LeavePage(), "Back to the leaderboard"); DockPanel.SetDock(back, Dock.Left); bar.Children.Add(back);
            var acts = BuildActs(ln, true); DockPanel.SetDock(acts, Dock.Right); bar.Children.Add(acts); var name = U.Pretty(ln.Build);
            var title = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), Margin = new Thickness(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; title.Inlines.Add(new Run(name[0]));
            if (NameAmong(ln.Best, benchLines.Select(l => l.Best), true).Substring(name[0].Length).Trim() is { Length: > 0 } rest) title.Inlines.Add(new Run("  " + rest) { FontSize = 13, FontWeight = FontWeights.Normal, Foreground = Brush(Txt2C) }); bar.Children.Add(title);

            // its film, else a picture where the parts have none; beside it (in a narrow window under it) the numbers
            bool wide = room >= 900; FrameworkElement look = null; double lookWide = wide ? room * 0.54 : room;
            if (shown != null) { var film = FilmOf(shown); double shape = film.Shape, high = Math.Min(Math.Min(lookWide / shape, 500), Math.Max(260, win.ActualHeight * 0.46)); lookWide = high * shape; film.Fit(lookWide, high); look = film.Box; }
            else StopPageFilm();
            if (shown == null && pagePics == null && !pageReading && run != null && RunPicture(run) is string own && File.Exists(own) && BigPic(own, true) is BitmapSource pic)
            {
                double shape = pic.PixelWidth / (double)pic.PixelHeight, high = Math.Min(Math.Min(lookWide / shape, 500), Math.Max(260, win.ActualHeight * 0.46)); lookWide = high * shape;
                look = new Image { Source = pic, Width = lookWide, Height = high, HorizontalAlignment = HorizontalAlignment.Left, Clip = Paint.Rounded(lookWide, high, 10) };
            }
            var numbers = PageNumbers(ln); FrameworkElement more = versions.Count > 1 ? VersionChart(versions, ln.Build, look != null && wide ? Math.Max(140, look.Height - 196) : 200) : pageFacts?.Count > 0 ? FactsPart(pageFacts) : null;
            FrameworkElement top;
            if (look != null && wide) top = Columns(32, (look, new GridLength(lookWide)), (more == null ? numbers : Stack(numbers, Gap(more, 26)), Rest));
            else if (more == null) top = look == null ? numbers : Stack(look, Gap(numbers, 14));
            else if (wide) top = Columns(40, (numbers, new GridLength(room * 0.36)), (more, Rest));
            else top = look == null ? Stack(numbers, Gap(more, 22)) : Stack(look, Gap(numbers, 14), Gap(more, 22));

            var page = Stack(bar, top); AddGraph(page, ln, run, a, parts, versions, timed);
            page.Children.Add(Gap(RunsLine(ln), 14)); if (benchOpen.Contains(ln.Line)) page.Children.Add(RunsView(ln, room));
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Child = page, Padding = new Thickness(0, 0, 12, 12) } };
            // (made anew when something changes, as a new result: it stays where it was scrolled to)
            if (scrolledPage == ln.Line && pageScroll > 0) { double to = pageScroll; scroll.Loaded += (s, e) => scroll.ScrollToVerticalOffset(to); } else { scrolledPage = ln.Line; pageScroll = 0; }
            scroll.ScrollChanged += (s, e) => { if (scroll.IsLoaded) pageScroll = scroll.VerticalOffset; };
            return scroll;
        }
        string scrolledPage; double pageScroll;
        static string TestOf(string run) => run == null ? null : Json.S(SavedResult.ReadReport(run), "route") is { Length: > 0 } route ? route : "deck-spin";

        StackPanel PageNumbers(BuildLine ln)
        {
            var fps = new TextBlock { Margin = new Thickness(0, -10, 0, 0), ToolTip = ln.Runs == 1 ? "The fps of its run" : $"The average of its {ln.Runs} runs" }; fps.Inlines.Add(new Run(U.F(ln.Fps, "0.0")) { FontSize = 60, FontWeight = FontWeights.SemiBold, Foreground = Brush(AccC) }); fps.Inlines.Add(new Run(" fps") { FontSize = 18, Foreground = Brush(Txt2C) });
            var facts = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            void fact(string number, string says, string tip) { var t = new TextBlock { FontSize = 13.5, Foreground = Brush(Txt2C), Margin = new Thickness(0, 0, 26, 4), ToolTip = tip }; t.Inlines.Add(new Run(number) { FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }); t.Inlines.Add(new Run(" " + says)); facts.Children.Add(t); }
            int placed = benchLines.Count(l => l.Rank > 0 && l.Picture == ln.Picture); if (ln.Rank > 0 && placed > 1) fact("#" + ln.Rank, $"of your {placed} builds" + (picturesDiffer ? " with " + ln.Picture : ""), ln.Tie ?? "Its place on the leaderboard, by fps");
            if (ln.Low > 0) fact(U.F(ln.Low, "0.0"), "in the slowest moments", "The 1% low: 99 of 100 frames were at least this fast");
            if (ln.Stutters is double st) fact(U.F(st, "0"), U.F(st, "0") == "1" ? "stutter" : "stutters", "Per run, the average of its runs");
            return Stack(fps, facts);
        }

        // ---------------- its versions ----------------
        internal sealed class VersionFps { public string Build, Version; public double Fps; public int Runs; public DateTime When; public List<string> Labels; }
        // The tested versions of a build, the oldest first, each with the average of its runs: only runs of the same test, console, system, size and
        // upscaler as the page's own, or the line would show another setting and not another version. A deleted version's results are kept with
        // the archived and still count here; of a build that is on the leaderboard the archived ones don't.
        List<VersionFps> VersionsOf(BuildLine ln)
        {
            var none = new List<VersionFps>(); var best = ln.Best; var family = BuildVersion.Of(ln.Build)?.Item1; if (family == null || boardable == null) return none; var gone = Data.Archived(); bool linux = RunTools.OnLinux(best.Tools);
            bool like(string has, string want) => has == null || want == null || has == want;
            var all = boardable.Where(r => r.Mode == best.Mode && OnBoard(r.Board, BoardSet) && r.Spin == best.Spin && RunTools.OnLinux(r.ToolSet) == linux && like(r.Picture.Size, best.Size) && like(r.Picture.Upscaler, best.Upscaler) && BuildVersion.Of(r.Build)?.Item1 == family)
                .GroupBy(r => r.Build).Select(g =>
                {
                    var kept = g.Where(r => !gone.Contains(r.Mode + "|" + Data.GroupKey(r.Label))).ToList(); if (kept.Count == 0) kept = g.ToList(); bool own = g.Key == ln.Build;
                    return new VersionFps { Build = g.Key, Version = U.Pretty(g.Key)[1], Fps = own ? ln.Fps : Data.OfRuns(kept.Select(r => r.Fps)), Runs = own ? ln.Runs : kept.Count, When = kept.Max(r => StartedOf(r.Label)), Labels = kept.Select(r => r.Label).ToList() };
                }).Where(v => v.Version != "").ToList();
            return all.Any(v => v.Build == ln.Build) ? InVersionOrder(all, BuildVersion.Newer) : none;
        }
        internal static List<VersionFps> InVersionOrder(List<VersionFps> all, Func<string, string, bool> newer) => all.OrderBy(v => all.Count(o => newer(v.Build, o.Build))).ThenBy(v => v.When).ToList();

        FrameworkElement VersionChart(List<VersionFps> all, string own, double high)
        {
            // (as many as have room for their names: the page's own is always one of them)
            var cv = new Canvas { Height = high + 46, Background = Brushes.Transparent };
            void Draw()
            {
                cv.Children.Clear(); double w = cv.ActualWidth; if (w < 120) return; int most = Math.Max(2, (int)((w - 60) / 78)), at = all.FindIndex(v => v.Build == own), from = Math.Max(0, Math.Min(all.Count - most, at)); var some = all.Skip(from).Take(most).ToList();
                double min = some.Min(v => v.Fps), max = some.Max(v => v.Fps), pad = Math.Max(3, (max - min) * 0.35), lo = Math.Max(0, min - pad), hi = max + pad;
                double X(int i) => 58 + (w - 58 - 32) * i / (some.Count - 1.0); double Y(double v) => 8 + (high - 8) * (1 - (v - lo) / (hi - lo));
                void Put(FrameworkElement e, double middle, double y) { e.Measure(new Size(300, 60)); Canvas.SetLeft(e, middle - e.DesiredSize.Width / 2); Canvas.SetTop(e, y); cv.Children.Add(e); }
                foreach (var t in NiceTicks(lo, hi, 4).Where(t => t >= lo && t <= hi)) { cv.Children.Add(new Line { X1 = GraphLeft, X2 = w, Y1 = Y(t), Y2 = Y(t), Stroke = Brush(LineC), StrokeThickness = 1 }); var l = Tx(U.F(t, "0"), 11, Txt3C); Canvas.SetLeft(l, 0); Canvas.SetTop(l, Y(t) - 8); cv.Children.Add(l); }
                var line = new PointCollection(); for (int i = 0; i < some.Count; i++) line.Add(new Point(X(i), Y(some[i].Fps))); cv.Children.Add(new Polyline { Points = line, Stroke = Brush(AccC), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round });
                for (int i = 0; i < some.Count; i++)
                {
                    var v = some[i]; bool now = v.Build == own; string tip = $"{U.PrettyFull(v.Build)}: {U.F(v.Fps, "0.0")} fps, {(v.Runs == 1 ? "1 run" : v.Runs + " runs")}" + (v.When == DateTime.MinValue ? "" : ", last tested " + v.When.ToString("d MMM yyyy", U.Inv));
                    Put(new Ellipse { Width = now ? 13 : 11, Height = now ? 13 : 11, Fill = Brush(AccC), Stroke = Brush(BgC), StrokeThickness = 2, ToolTip = tip }, X(i), Y(v.Fps) - (now ? 6.5 : 5.5));
                    var fps = Tx(U.F(v.Fps, "0.0"), 14, now ? AccC : TxtC, FontWeights.SemiBold); fps.Background = win.Background; fps.Padding = new Thickness(4, 0, 4, 0); fps.ToolTip = tip; Put(fps, X(i), Y(v.Fps) - 28);
                    var named = Tx(v.Version, 13, now ? TxtC : Txt2C, now ? FontWeights.SemiBold : null); named.MaxWidth = (w - 90) / (some.Count - 1.0) - 6; named.ToolTip = tip; Put(named, X(i), high + 8); if (v.When != DateTime.MinValue) Put(Tx(v.When.ToString("d MMM", U.Inv), 11, Txt3C), X(i), high + 26);
                }
            }
            cv.SizeChanged += (s, e) => cv.Dispatcher.BeginInvoke(new Action(Draw), DispatcherPriority.Loaded); cv.Loaded += (s, e) => Draw();
            var head = Title("Fps of each version"); head.ToolTip = "Only tests with the same settings. The day under each is when it was last tested"; return Stack(head, Gap(cv, 10));
        }

        // ---------------- its fps through the benchmark ----------------
        internal List<string> HeldAgainst;   // (the runs behind the graph's second line)
        void AddGraph(StackPanel page, BuildLine ln, string run, RunGlance a, List<(string Name, double Fps, double Low)> parts, List<VersionFps> versions, Func<string, RunGlance> timed)
        {
            // (held against the version before it; the first one against the fastest other build, as on the leaderboard)
            int at = versions.FindIndex(v => v.Build == ln.Build); var before = at > 0 ? versions[at - 1] : null; var other = at > 0 ? null : Against(ln); const string otherC = "#7E7590";
            var labels = HeldAgainst = before != null ? before.Labels : other?.Setups.SelectMany(Timed).ToList() ?? new List<string>();
            var b = timed(MiddleRun(new BoardRow { Labels = string.Join("|", labels) })); var partsB = FlightPlaces.Averages(string.Join("|", labels));
            if (a == null) { page.Children.Add(Gap(Tx(OrReading("No frame times were kept of its runs."), 13, Txt3C), 24)); return; }

            var own = RunVideo.PartsOf(run, a.Seconds); bool jumps = pageFilm != null && a != null && pageFilm.Of.Test == TestOf(run) && pageFilm.Parts.Count == own.Count;
            var key = new DockPanel(); var marks = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(marks, Dock.Right); key.Children.Add(marks); var says = Title(parts.Count > 1 ? "Fps through the benchmark" : "Fps during the test"); says.ToolTip = "The line is the middle one of its runs, half a second a point. The numbers are the average of all its runs"; key.Children.Add(says);
            void mark(UIElement sign, string text) { var t = Tx(text, 13, Txt2C); t.Margin = new Thickness(7, 0, 0, 0); marks.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0), Children = { sign, t } }); }
            Border dash(string color) => new Border { Width = 16, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Brush(color), VerticalAlignment = VerticalAlignment.Center };
            if (a.Stutters.Count > 0) mark(new Ellipse { Width = 7, Height = 7, Fill = Brush(TxtC), VerticalAlignment = VerticalAlignment.Center }, jumps ? "a stutter, click to see the place" : "a stutter");
            if (b != null) { mark(dash(AccC), before != null ? U.Pretty(ln.Build)[1] : NameAmong(ln.Best, new[] { ln.Best, other.Best }, false, true)); mark(dash(otherC), before != null ? before.Version : NameAmong(other.Best, new[] { ln.Best, other.Best }, false, true)); }
            page.Children.Add(Gap(key, 24));

            var names = parts.Select(p => p.Name).ToList(); if (pagePics?.Count == names.Count && names.Count > 1) page.Children.Add(Gap(PartStrip(pagePics, names), 12));
            const double high = 190; var film = jumps ? pageFilm : null; Action<double> go = film == null ? null : second => { if (RunVideo.Same(own, film.Parts, second) is var (_, to)) film.To(to); };
            Action<double, double> see = film == null ? null : (ended, ms) => { if (RunVideo.Same(own, film.Parts, Math.Max(0, ended - ms / 1000)) is var (part, to)) film.ToStutter(Moments.Start(part, to), ms, run == film.Of.Label); }; if (pageFilm != null) (pageFilm.Go, pageFilm.See) = (go, see);
            var head = new Canvas { IsHitTestVisible = false }; var both = new Grid { Children = { FpsGraph(a, b, parts, partsB, high, otherC, see, go), head } }; page.Children.Add(Gap(both, 12)); if (film == null) return;
            // (where the film is: a line over the graph)
            var line = new Line { Y1 = GraphHead(names.Count), Y2 = GraphHead(names.Count) + high - 8, Stroke = Brush(TxtC), StrokeThickness = 1.5 }; var knob = new Ellipse { Width = 11, Height = 11, Fill = Brush(TxtC) }; head.Children.Add(line); head.Children.Add(knob);
            void Now() { double? x = film.Touched && RunVideo.Same(film.Parts, own, film.At) is var (_, second) ? AlongGraph(a, second, names) : null; head.Visibility = x == null || head.ActualWidth < 80 ? Visibility.Hidden : Visibility.Visible; if (x == null) return; line.X1 = line.X2 = GraphLeft + (head.ActualWidth - GraphLeft) * x.Value; Canvas.SetLeft(knob, line.X1 - 5.5); Canvas.SetTop(knob, line.Y2 - 5.5); }
            film.Moved = Now; head.SizeChanged += (s, e) => Now(); head.Loaded += (s, e) => Now();
        }
        // A picture over each part of the graph, as wide as that part.
        static Grid PartStrip(List<BitmapSource> pictures, List<string> names)
        {
            var g = new Grid { Margin = new Thickness(GraphLeft, 0, 0, 0) };
            for (int i = 0; i < pictures.Count; i++)
            {
                var img = new Image { Source = pictures[i], Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(img, names[i]); var box = new Grid { Margin = new Thickness(i == 0 ? 0 : 10, 0, i == pictures.Count - 1 ? 0 : 10, 0), Children = { img } };
                box.SizeChanged += (s, e) => box.Clip = Paint.Rounded(box.ActualWidth, box.ActualHeight, 8); g.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(box, i); g.Children.Add(box);
            }
            g.Height = 128; g.SizeChanged += (s, e) => { double want = Math.Round(Math.Min(128, (e.NewSize.Width / pictures.Count - 20) * 9 / 16)); if (want > 20 && Math.Abs(g.Height - want) > 1) g.Height = want; }; return g;
        }

        // ---------------- what is read for it, behind the scenes ----------------
        string pageReadFor; bool pageReading; int pageReads; List<BitmapSource> pagePics; List<RunGlance.Fact> pageFacts;
        void AskPage(BuildLine ln, string run, RunVideo film, List<string> names)
        {
            var labels = ln.Setups.SelectMany(Timed).Distinct().OrderBy(StartedOf).ToList(); string now = ln.Line + "|" + string.Join("|", labels) + "|" + run + "|" + (film == null ? "" : film.File + film.When.Ticks + (NoVideoNow == null)); if (pageReadFor == now) return;
            if (pageReadFor?.StartsWith(ln.Line + "|") != true) { pagePics = null; pageFacts = null; } pageReadFor = now; pageReading = true;
            void Done() { if (pageReadFor != now) return; pageReading = false; pageReads++; if (buildPage != null) ShowBench(); }
            Reads.Ask("a build's page", () => (Pics: names.Count > 1 ? PartsLook(labels, film, names) : null, Facts: run == null ? null : RunGlance.Of(run)?.Facts), x => { if (pageReadFor == now) { pagePics = x.Pics; pageFacts = x.Facts; } Done(); }, e => { Diagnostics.Log("a build's page", e, ln.Line); Done(); });
        }
        // A picture of every part, or null: those taken for Compare, else from its film, else from the pictures of a run.
        static List<BitmapSource> PartsLook(List<string> labels, RunVideo film, List<string> names)
        {
            List<BitmapSource> Whole(IEnumerable<string> files) { var l = files.Select(f => f == null ? null : BigPic(f, true) as BitmapSource).ToList(); return l.Count == names.Count && l.All(p => p != null) ? l : null; }
            var own = PartPictures.Of(string.Join("|", labels)); if (Whole(names.Select(n => own.FirstOrDefault(p => p.Name == n).File)) is { } taken) return taken;
            if (film != null && film.Parts.Count == names.Count && NoVideoNow == null) try { return FromFilm(film, f => Os.Videos.Open(f, StillWidth)); } catch (Exception e) { Diagnostics.Skipped(e); }
            foreach (var l in Enumerable.Reverse(labels)) if (Report.RunDir(l) is string dir && Whole(RunGlance.PictureOfEachPart(dir, U.Lines(Lab.R(l + "-timed.txt")))) is { } during) return during;
            return null;
        }
        // (from the middle of each part)
        internal static List<BitmapSource> FromFilm(RunVideo film, Func<string, IVideo> open)
        {
            using var video = open(film.File); var all = new List<BitmapSource>();
            foreach (var (from, to) in film.Parts)
            {
                double at = (from + to) / 2; video.Seek(at); IVideoPicture pic = null; while (video.Next() is { } next) { if (pic != null && next.At > at) { next.Dispose(); break; } pic?.Dispose(); pic = next; }
                if (pic == null) return null; var px = new int[video.Width * video.Height]; using (pic) pic.CopyTo(px); all.Add(Paint.Of(px, video.Width));
            }
            return all;
        }

        // ---------------- its film ----------------
        // It stays while the page is made anew around it, as when a new result comes in.
        PageFilm pageFilm;
        PageFilm FilmOf(RunVideo v)
        {
            if (pageFilm == null || pageFilm.Of.File != v.File || pageFilm.Of.When != v.When) { StopPageFilm(); pageFilm = new PageFilm(this, v); }
            pageFilm.Moved = null; (pageFilm.Box.Parent as Panel)?.Children.Remove(pageFilm.Box); return pageFilm;
        }
        void StopPageFilm() { pageFilm?.Stop(); pageFilm = null; }

        // The film in the page: opened by the first click on it, before that its first picture stands there.
        internal sealed class PageFilm
        {
            const int Wide = 1280; internal static Func<RunVideo, IVideo> Open = v => Os.Videos.Open(v.File, Wide);   // (the checks put another one here)
            readonly MainUi ui; public readonly RunVideo Of; public readonly Grid Box = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = Brush("#17141E") }; public Action Moved; public Action<double> Go; public Action<double, double> See;   // (what the graph does with it)
            readonly Image picture = new Image { Stretch = Stretch.Uniform, Cursor = Cursors.Hand }; readonly Border mark = VideoMark(64), note, done, dot; readonly TextBlock said = Tx("", 13), time = Num("", 13); readonly Grid track; readonly double length; double? asked;
            VideoPlayer player; Paint.Live live; bool stopped, waits; double saidTo = double.MaxValue;   // (waits: it says that a test is running. saidTo: the moment of the film what it says is over)
            public List<double> Parts => Of.Parts.Select(p => p.To - p.From).ToList();   // (how long each part is on the film's clock)
            public double Shape => picture.Source is BitmapSource b && b.PixelHeight > 0 ? b.PixelWidth / (double)b.PixelHeight : 16 / 9.0;
            public bool Touched => player != null; public double At => asked ?? player?.At ?? 0; public bool Playing => player?.Playing == true; public string Said => note.Visibility == Visibility.Visible ? said.Text : "";

            public PageFilm(MainUi ui, RunVideo of)
            {
                this.ui = ui; Of = of; length = of.Parts.Sum(p => p.To - p.From); picture.Source = ui.StillOf(of); AutomationProperties.SetName(picture, "Its newest film: play or pause"); Box.Children.Add(picture);
                Box.Children.Add(new Border { Height = 84, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Background = Paint.Gradient(0, 1, (Color.FromArgb(0, 0x0F, 0x0D, 0x14), 0), (Color.FromArgb(0xE6, 0x0F, 0x0D, 0x14), 1)) }); Box.Children.Add(mark);
                note = new Border { Background = Brush("#D90F0D14"), CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 6, 12, 7), Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, Child = said }; said.TextWrapping = TextWrapping.Wrap; Box.Children.Add(note);
                var bar = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 6, 8) }; Box.Children.Add(bar);
                var large = ui.Flat("", "\uE740", () => { player?.Play(false); ui.ShowVideo(Of, null, At); }, "Open it large: slow motion, one picture at a time, zoom"); AutomationProperties.SetName(large, "Open the film large"); large.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(large, Dock.Right); bar.Children.Add(large);
                time.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(time, Dock.Right); bar.Children.Add(time);
                track = new Grid { Height = 30, Background = Brushes.Transparent, Cursor = Cursors.Hand }; AutomationProperties.SetName(track, "The moment of the film"); Border Bar(string color) => new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Brush(color), VerticalAlignment = VerticalAlignment.Center };
                done = Bar(AccC); done.HorizontalAlignment = HorizontalAlignment.Left; dot = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Brush(AccC), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }; foreach (var x in new[] { Bar("#66EEE8F2"), done, dot }) track.Children.Add(x); bar.Children.Add(track);
                void Drag(MouseEventArgs e) => To((e.GetPosition(track).X - 7) / Math.Max(1, track.ActualWidth - 14) * length);
                track.MouseLeftButtonDown += (s, e) => { track.CaptureMouse(); Drag(e); e.Handled = true; }; track.MouseMove += (s, e) => { if (track.IsMouseCaptured) Drag(e); }; track.MouseLeftButtonUp += (s, e) => { track.ReleaseMouseCapture(); e.Handled = true; }; track.SizeChanged += (s, e) => Now();
                Pressable(picture, "Its newest film: play or pause", () => Play()); Now();
            }
            public void Fit(double width, double height) { Box.Width = width; Box.Height = height; Box.Clip = Paint.Rounded(width, height, 10); note.MaxWidth = width - 24; }
            public void Play() { if (!Ready()) return; if (!player.Playing) Say(null); player.Play(!player.Playing); Now(); }
            public void To(double at)
            {
                if (!Ready()) return; Say(null); asked = Math.Clamp(at, 0, Math.Max(0, length - 0.001)); player.Seek(asked.Value); Now();
            }
            // From a moment before a stutter of the counted run whose graph was clicked. own: the film is of that very run.
            public void ToStutter(double from, double ms, bool own)
            {
                To(from); if (player == null || stopped || NoVideoNow != null) return; player.Play(true);
                Say($"A stutter of {U.F(ms / 1000, "0.00")} s here" + (own ? "" : " in the counted run"), own ? null : "This film is of another run of the same test. You see the same place, but a stutter that came by chance may not be in it"); saidTo = from + 6; Now();
            }
            bool Ready()
            {
                if (stopped) return false; if (NoVideoNow is string busy) { Say(busy); waits = true; return false; } if (player != null) return true;
                // (a player that was stopped still ends its last picture: no longer this film's)
                void OnWindow(Action a) { if (!ui.win.Dispatcher.HasShutdownStarted) ui.win.Dispatcher.BeginInvoke(new Action(() => { if (!stopped) a(); }), DispatcherPriority.Render); }
                player = new VideoPlayer(new[] { Of }, Open, () => OnWindow(Shown), e => OnWindow(() => { Diagnostics.Log("a build's film", e, Of.File); Say((e as NotSupportedException)?.Message ?? "The video could not be read: " + e.Message); }), () => NoVideoNow != null || ui.playMode); return true;
            }
            void Shown()
            {
                player.Look(0, (px, w, h) => { bool first = live == null; live ??= new Paint.Live(w, h); live.Put(px, 0, w, picture); if (first) picture.Source = live.Source; }); player.Taken(); if (asked is double to && Math.Abs(player.At - to) < 0.1) asked = null; if (NoVideoNow is string busy) { Say(busy); waits = true; } else if (waits || At > saidTo) Say(null); Now();
            }
            void Say(string text, string tip = null) { waits = false; saidTo = double.MaxValue; said.Text = text ?? ""; note.ToolTip = tip; note.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible; }
            void Now()
            {
                double share = length <= 0 ? 0 : Math.Clamp(At / length, 0, 1), room = Math.Max(0, track.ActualWidth - 14); done.Width = share * room + 7; dot.Margin = new Thickness(share * room, 0, 0, 0);
                static string Clock(double s) => $"{(int)s / 60}:{(int)s % 60:00}"; time.Text = Clock(At) + " / " + Clock(length); mark.Visibility = Playing ? Visibility.Collapsed : Visibility.Visible; Moved?.Invoke();
            }
            public void Stop() { stopped = true; player?.Dispose(); }
        }
    }
}
