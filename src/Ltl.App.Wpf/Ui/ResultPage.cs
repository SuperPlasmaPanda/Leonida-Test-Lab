// How a first test did: its fps with pictures of the run, what to do next, the fps over time, how other builds do on the same
// graphics card, and what the run used and ran with. The numbers besides the fps are read behind the scenes (RunGlance), and
// each part shows only when the run has it. The test itself: FirstTest.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        string glanceFor, sharedItself; bool glanceIn; RunGlance glance;   // (the run at a glance, read once a result)
        void AskGlance(string label)
        {
            if (glanceFor == label) return; glanceFor = label; glanceIn = false; glance = null; sharedItself = null;
            Reads.Ask("the first test's result", () => { var g = RunGlance.Of(label); foreach (var p in g?.Pictures ?? new List<string>()) BigPic(p, true); return (Run: g, Shared: Community.WhereItIs(label)); },
                x => { if (glanceFor != label) return; glance = x.Run; sharedItself = x.Shared; glanceIn = true; SafeRefresh(); }, e => { Diagnostics.Log("the first test's result", e); if (glanceFor == label) { glanceIn = true; SafeRefresh(); } });
        }

        UIElement ResultPage(string name, string build, Row row)
        {
            var p = U.Pretty(build); var left = new StackPanel(); var title = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }; title.Inlines.Add(new Run(p[0])); if (p[1] != "") title.Inlines.Add(new Run("  " + p[1]) { FontSize = 14, FontWeight = FontWeights.Normal, Foreground = Brush(Txt2C) }); left.Children.Add(title);
            var fps = new TextBlock { Margin = new Thickness(0, 14, 0, 0) }; fps.Inlines.Add(new Run(U.F(row.Fps, "0.0")) { FontSize = 60, FontWeight = FontWeights.SemiBold, Foreground = Brush(AccC) }); fps.Inlines.Add(new Run(" fps") { FontSize = 18, Foreground = Brush(Txt2C) }); left.Children.Add(fps);
            if (row.Low != null) { var low = new TextBlock { FontSize = 13.5, Foreground = Brush(Txt2C), ToolTip = "The 1% low: 99 of 100 frames were at least this fast" }; low.Inlines.Add(new Run(U.F(row.Low.Value, "0.0") + " fps") { FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }); low.Inlines.Add(new Run(" in the slowest moments")); left.Children.Add(low); }
            if (glance?.Parts.Count > 1) left.Children.Add(Gap(Para($"The average of {glance.Parts.Count} places. Each one's fps is below."), 4));
            if (glance?.Steady != null) left.Children.Add(Gap(Para(glance.Steady), 4));
            var near = CloseTo(row); var better = others.FirstOrDefault(o => o.Fps > row.Fps * 1.03 && !(o.Name == p[0] && o.Version == p[1]));
            if (near != null) left.Children.Add(Gap(Hint((U.Pretty(near.Build)[0] == p[0] ? $"{U.PrettyFull(build)} and {U.PrettyFull(near.Build)}" : $"{p[0]} and {U.Pretty(near.Build)[0]}") + " are too close to call.", "One run each can't tell which is faster. A fair test runs both in turns.", ("Fair A/B test", () => FairTestOf(row, near))), 18));
            else if (better != null) left.Children.Add(Gap(Hint($"{better.Name}{(better.Name == p[0] ? " " + better.Version : "")} could be {(better.Fps > row.Fps * 1.15 ? "faster" : "a bit faster")} for you.", $"It got {U.F(better.Fps, "0.0")} fps on a PC with your graphics card."), 18));
            var next = NextBuild(build); var foot = new List<UIElement>();
            foot.Add(next != null ? Big($"Test {U.Pretty(next.Name)[0]} next", "\uE768", () => StartFirstTest(next)) : Big("Test another build", "\uE768", OpenPick));
            if (FindBuild(build) is KnownBuild same) foot.Add(Side("Test it again", () => StartFirstTest(same), "\uE72C"));
            if (FindBuild(build) != null) foot.Add(Side("Play " + p[0], () => PlayBuild(build), "\uE7FC"));
            if ((sharedSays ?? sharedItself ?? (Community.VersionIn(build) == "" ? "Can't be shared: the build's name has no version. Right-click the build, pick Rename and add it, such as 1.2.0." : null)) is not string shared) foot.Add(Side("Share my result", () => ShareResult(row.Label), "\uE774")); else { var said = Tx(shared, 13, Txt2C); said.Margin = new Thickness(6, 0, 0, 0); said.MaxWidth = 380; said.TextWrapping = TextWrapping.Wrap; foot.Add(said); }
            // From top to bottom: how it did, what next, over time, and beside others with the facts. A run without pictures or facts leaves its room to the others.
            const double apart = 32; var beside = OthersPart(build, p, row); var pictures = glance == null ? null : RunPictures(glance.Pictures); bool facts = glance?.Facts.Count > 0;
            var page = Stack(Columns(40, (left, new GridLength(320)), (pictures ?? beside, Rest)), Foot(Link("All numbers", () => { Follow(null, null); SafeRefresh(); }), foot.ToArray()));
            if (glance?.Line.Count > 3) page.Children.Add(Gap(FpsLine(glance), apart));
            if (pictures != null) page.Children.Add(Gap<FrameworkElement>(facts ? Columns(40, (beside, Rest), (FactsPart(glance.Facts), Rest)) : beside, apart)); else if (facts) page.Children.Add(Gap(FactsPart(glance.Facts), apart));
            return page;
        }
        static TextBlock Title(string text) => new TextBlock { Text = text, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) };
        static Grid Columns(double gap, params (FrameworkElement Part, GridLength Width)[] parts)
        {
            var g = new Grid();
            foreach (var (part, width) in parts)
            {
                if (g.Children.Count > 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
                Grid.SetColumn(part, g.ColumnDefinitions.Count); g.ColumnDefinitions.Add(new ColumnDefinition { Width = width }); g.Children.Add(part);
            }
            return g;
        }
        static readonly GridLength Rest = new GridLength(1, GridUnitType.Star);

        // One large picture, and two more of the same run beside it, all in the shape of the game's own picture.
        FrameworkElement RunPictures(List<string> files)
        {
            var shown = files.Select(f => (File: f, Source: BigPic(f, true) as BitmapSource)).Where(p => p.Source != null).ToList(); if (shown.Count == 0) return null;
            FrameworkElement One((string File, BitmapSource Source) p)
            {
                var img = new Image { Source = p.Source, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand };
                AutomationProperties.SetName(img, "A picture of this test"); img.SizeChanged += (s, e) => img.Clip = Paint.Rounded(img.ActualWidth, img.ActualHeight, 8); img.MouseLeftButtonUp += (s, e) => ShowPicture(p.File, "A picture of this test"); return img;
            }
            if (shown.Count == 2) return Columns(8, (One(shown[0]), Rest), (One(shown[1]), Rest));
            if (shown.Count < 3) { var one = One(shown[0]); one.MaxWidth = 560; return one; }
            // (the two small ones and the space between them are together as high as the large one)
            const double gap = 8; var side = Stack(One(shown[1]), Gap(One(shown[2]), gap)); double shape = shown[0].Source.PixelWidth / (double)shown[0].Source.PixelHeight;
            var g = Columns(gap, (One(shown[0]), new GridLength(2, GridUnitType.Star)), (side, Rest));
            g.SizeChanged += (s, e) => { double small = Math.Max(0, (e.NewSize.Width - gap - gap * shape) / 3); g.ColumnDefinitions[2].Width = new GridLength(small); };
            return g;
        }

        // The fps over the timed seconds, from zero up, with a dot where it stuttered.
        FrameworkElement FpsLine(RunGlance run)
        {
            var head = new DockPanel(); head.Children.Add(Title("Fps during the test"));
            if (run.Stutters.Count > 0)
            {
                var key = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                key.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = Brush(TxtC), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }); key.Children.Add(Tx("a stutter", 11.5, Txt2C)); head.Children.Add(key);
            }
            bool parts = run.Parts.Count > 1; var cv = new Canvas { Height = parts ? 158 : 130, Background = Brushes.Transparent };
            void Draw()
            {
                cv.Children.Clear(); double w = cv.ActualWidth, h = cv.ActualHeight - (parts ? 40 : 18); const double x0 = 30; if (w < 80) return;
                var ticks = NiceTicks(0, run.Line.Max(p => p.Fps) * 1.1, 3).ToList(); double top = Math.Max(run.Line.Max(p => p.Fps) * 1.1, ticks[^1]);
                double X(double at) => x0 + (w - x0) * at / run.Seconds; double Y(double fps) => h - h * fps / top;
                void Label(string text, double x, double y, bool middle) { var t = Tx(text, 11, Txt3C); t.Measure(new Size(200, 40)); Canvas.SetLeft(t, middle ? x - t.DesiredSize.Width / 2 : x); Canvas.SetTop(t, y); cv.Children.Add(t); }
                foreach (var t in ticks) { cv.Children.Add(new Line { X1 = x0, X2 = w, Y1 = Y(t), Y2 = Y(t), Stroke = Brush(LineC), StrokeThickness = 1 }); Label(U.F(t, "0"), 0, Y(t) - 8, false); }
                // (a benchmark: under each part its name and its own fps, and a line where the next begins)
                foreach (var p in run.Parts)
                {
                    double from = X(p.From), to = X(p.To); if (p.From > 0) cv.Children.Add(new Line { X1 = from, X2 = from, Y1 = 0, Y2 = h + 36, Stroke = Brush(LineC), StrokeThickness = 1 });
                    foreach (var (said, y) in new[] { (Tx(p.Name, 11.5, Txt2C), h + 5), (Tx(U.F(p.Fps, "0.0") + " fps", 12.5, TxtC, FontWeights.SemiBold), h + 20) }) { said.Measure(new Size(200, 40)); Canvas.SetLeft(said, (from + to - said.DesiredSize.Width) / 2); Canvas.SetTop(said, y); cv.Children.Add(said); }
                }
                if (!parts) foreach (var t in NiceTicks(0, run.Seconds, 5)) if (t > 0 && X(t) < w - 20) Label(U.F(t, "0") + " s", X(t), h + 4, true);
                var line = new PointCollection(); foreach (var p in run.Line) line.Add(new Point(X(p.At), Y(p.Fps)));
                cv.Children.Add(new Polyline { Points = line, Stroke = Brush(AccC), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round });
                foreach (var s in run.Stutters)
                {
                    var on = run.Line.OrderBy(p => Math.Abs(p.At - s.At)).First();
                    var dot = new Ellipse { Width = 9, Height = 9, Fill = Brush(TxtC), Stroke = Brush(BgC), StrokeThickness = 2, ToolTip = $"The picture stood still for {U.F(s.Ms / 1000, "0.00")} s" };
                    ToolTipService.SetInitialShowDelay(dot, 80); Canvas.SetLeft(dot, X(on.At) - 4.5); Canvas.SetTop(dot, Y(on.Fps) - 4.5); cv.Children.Add(dot);
                }
            }
            // (after the layout that changed its size: on Linux what is put in during one that is done twice, as when a scroll bar comes, was left without a place)
            cv.SizeChanged += (s, e) => cv.Dispatcher.BeginInvoke(new Action(Draw), DispatcherPriority.Loaded); cv.Loaded += (s, e) => Draw();
            return Stack(head, Gap(cv, 14));
        }

        static FrameworkElement FactsPart(List<RunGlance.Fact> facts)
        {
            var sp = new StackPanel(); sp.Children.Add(Title("On your PC")); sp.Children.Add(new Border { Height = 8 });
            foreach (var f in facts)
            {
                var name = Para(f.Name); var says = Para(f.Says, f.Wrong ? WarnC : TxtC); var row = Columns(12, (name, new GridLength(150)), (says, Rest)); row.Margin = new Thickness(0, 6, 0, 6); row.Background = Brushes.Transparent; row.ToolTip = f.Tip; sp.Children.Add(row);
            }
            return sp;
        }

        StackPanel OthersPart(string build, string[] p, Row row)
        {
            var sp = new StackPanel(); var head = new DockPanel(); var site = Link(SiteName, () => U.Open(CommunitySite)); site.ToolTip = SiteTip; site.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(site, Dock.Right); head.Children.Add(site); head.Children.Add(Title("Builds on your graphics card")); sp.Children.Add(head);
            if (!othersIn) { sp.Children.Add(Gap(Para("Looking for others with your card…"), 6)); return sp; }
            var card = ownRow == null ? null : ShortCard(Json.S(ownRow, "gpu")); int pcs = others.Count == 0 ? 0 : others.Max(o => o.Pcs);
            // (two of this PC's with one name: each says its version)
            string Versioned(string b, string says) { var n = U.Pretty(b); return n[1] != "" && alsoMine.Select(m => m.Build).Append(build).Count(x => U.Pretty(x)[0] == n[0]) > 1 ? n[1] + " · " + says : says; }
            // (one line a build: this PC's own number stands for a build it has tested)
            var bars = others.Where(o => !(o.Name == p[0] && o.Version == p[1]) && alsoMine.All(m => !(U.Pretty(m.Build)[0] == o.Name && U.Pretty(m.Build)[1] == o.Version))).Select(o => (o.Name, Note: o.Version, o.Fps, Own: 0))
                .Concat(alsoMine.Select(m => (Name: U.Pretty(m.Build)[0], Note: Versioned(m.Build, "tested here"), m.Fps, Own: 1))).Append((Name: p[0], Note: Versioned(build, "this test"), row.Fps, Own: 2)).OrderByDescending(b => b.Fps).ToList();
            string setup = card == null ? "" : $"{card}, {Json.S(ownRow, "height")}p";
            if (others.Count == 0)
            {
                sp.Children.Add(Gap(Para(row.Mode == "S" ? "The board is for Series X, so a Series S result can't be put next to others." : card == null ? "This build's log doesn't say its picture size or upscaler, so its result can't be put next to others." : $"Nobody with {An(card)} {card} has shared a test like this yet. Yours would be the first.", TxtC), 6));
                if (alsoMine.Count == 0) { sp.Children.Add(Gap(Para("Test another build to see which one runs best on your PC."), 2)); return sp; }
            }
            else sp.Children.Add(Gap(Para($"{setup} · shared by {(pcs == 1 ? "1 PC" : pcs + " PCs")} so far"), 3));
            // (the seven nearest to the top, and always this test)
            var shown = bars.Take(7).ToList(); if (shown.All(b => b.Own != 2)) shown[^1] = bars.First(b => b.Own == 2);
            double top = shown.Max(b => b.Fps); var list = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
            foreach (var b in shown)
            {
                var g = new Grid { Height = 38 }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
                var n = new TextBlock { FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; n.Inlines.Add(new Run(b.Name) { FontWeight = FontWeights.SemiBold, Foreground = Brush(b.Own == 2 ? AccC : TxtC) }); n.Inlines.Add(new Run("  " + b.Note) { FontSize = 11.5, Foreground = Brush(Txt2C) }); g.Children.Add(n);
                var bar = new Grid { Height = 14, Margin = new Thickness(8, 0, 8, 0) }; bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(b.Fps, GridUnitType.Star) }); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, top - b.Fps), GridUnitType.Star) }); bar.Children.Add(new Border { Background = Brush(b.Own == 2 ? AccC : "#4A3F5E"), CornerRadius = new CornerRadius(3) }); Grid.SetColumn(bar, 1); g.Children.Add(bar);
                var v = Num(U.F(b.Fps, "0.0"), 14, b.Own == 2 ? AccC : TxtC, FontWeights.SemiBold); Grid.SetColumn(v, 2); g.Children.Add(v); list.Children.Add(g);
            }
            sp.Children.Add(list); return sp;
        }
    }
}
