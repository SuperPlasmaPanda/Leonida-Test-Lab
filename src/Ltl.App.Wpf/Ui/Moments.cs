// From a stutter to the film: the frame times of a film's own run under its picture, where a click on a spike shows what led to it, and the way from a
// stutter in the Lab's other graphs to the same second of the build's film.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ltl
{
    // The graph under a film (or two): its clock is the player's.
    sealed class Moments
    {
        const double Before = 1;   // (seconds of film before a stutter, to see what led to it)
        public readonly Canvas View = new Canvas { Height = 72, ClipToBounds = true, Background = Paint.Solid(Color.FromRgb(0x14, 0x11, 0x19)), Cursor = Cursors.Hand };
        public Action<double, bool> Pressed;   // (the second to show, and whether to play from there)
        readonly VideoPlayer player; readonly List<(List<(double At, double Ms)> Frames, List<(double From, double At, double Ms)> Stutters, string Color)> lines = new();
        readonly Line now = new Line { Stroke = MainUi.Brush("#F4F1F8"), StrokeThickness = 1.5, IsHitTestVisible = false }; double top;

        // null: no frame times were kept of these films' runs.
        public static Moments Of(RunVideo[] runs, RunFrames[] frames, VideoPlayer player)
        {
            var m = new Moments(player);
            for (int i = 0; i < runs.Length; i++) if (frames[i] is { } f) m.Add(f.Ms, f.Places, RunVideo.PartsOf(runs[i].Label, f.Ms.Sum() / 1000), runs.Length == 1 ? MainUi.AccC : i == 0 ? MainUi.ColA : MainUi.ColB);
            return m.lines.Count == 0 ? null : m;
        }
        internal Moments(VideoPlayer player)
        {
            this.player = player; View.SizeChanged += (s, e) => Draw(); View.Loaded += (s, e) => Draw(); AutomationProperties.SetName(View, "Frame times of the film. Click a spike to see it");
            View.MouseLeftButtonDown += (s, e) => { View.CaptureMouse(); Press(e.GetPosition(View).X); e.Handled = true; };
            View.MouseMove += (s, e) => { if (View.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed && Math.Abs(e.GetPosition(View).X - pressedAt) > 3) Pressed?.Invoke(Second(e.GetPosition(View).X), false); }; View.MouseLeftButtonUp += (s, e) => View.ReleaseMouseCapture();
        }
        internal void Add(double[] ms, IList<object> places, List<double> parts, string color)
        {
            var there = player.Parts; var g = new RunGlance(); g.Time(ms, places); double at = 0; var frames = new List<(double, double)>();
            foreach (var x in ms) { if (RunVideo.Same(parts, there, at += x / 1000) is var (_, on)) frames.Add((on, x)); }
            var stutters = new List<(double, double, double)>(); foreach (var s in g.Stutters) if (RunVideo.Same(parts, there, Math.Max(0, s.At - s.Ms / 1000)) is var (from, on)) stutters.Add((from, on, s.Ms));
            if (frames.Count > 1) lines.Add((frames, stutters, color)); var all = lines.SelectMany(l => l.Frames).Select(f => f.Ms).OrderBy(v => v).ToArray(); top = all.Length == 0 ? 50 : Math.Max(20, all[(int)((all.Length - 1) * 0.999)] * 1.15);
        }
        double pressedAt; double Second(double x) => Math.Clamp(x / Math.Max(1, View.ActualWidth), 0, 1) * player.Length;
        double X(double at) => at / Math.Max(0.001, player.Length) * View.ActualWidth; double Y(double ms) => 4 + (View.Height - 8) * (1 - Math.Min(1, ms / top));
        // On a stutter's dot or right beside it: the film from a moment before it. Anywhere else: that moment.
        internal void Press(double x)
        {
            pressedAt = x; var near = lines.SelectMany(l => l.Stutters).Where(s => Math.Abs(X(s.At) - x) <= 6).OrderBy(s => Math.Abs(X(s.At) - x)).Take(1).ToList();
            if (near.Count > 0) Pressed?.Invoke(Start(near[0].From, near[0].At), true); else Pressed?.Invoke(Second(x), false);
        }
        internal static double Start(double part, double at) => Math.Max(part, at - Before);
        internal IEnumerable<double> Stutters => lines.SelectMany(l => l.Stutters).Select(s => X(s.At));
        public void Now() { now.X1 = now.X2 = X(player.At); now.Y1 = 0; now.Y2 = View.Height; }
        void Draw()
        {
            View.Children.Clear(); double w = View.ActualWidth; if (w < 80) return; double at = 0;
            foreach (var part in player.Parts.SkipLast(1)) { at += part; View.Children.Add(new Line { X1 = X(at), X2 = X(at), Y1 = 0, Y2 = View.Height, Stroke = MainUi.Brush("#3A3446"), StrokeThickness = 1 }); }
            foreach (var l in lines)
            {
                // (the longest frame of each pixel: no spike is lost)
                var pts = new PointCollection(); foreach (var px in l.Frames.GroupBy(f => (int)X(f.At))) pts.Add(new Point(px.Key, Y(px.Max(f => f.Ms)))); View.Children.Add(new Polyline { Points = pts, Stroke = MainUi.Brush(l.Color), StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false });
            }
            foreach (var l in lines) foreach (var s in l.Stutters)
            {
                var dot = new Ellipse { Width = 8, Height = 8, Fill = MainUi.Brush("#F4F1F8"), Stroke = MainUi.Brush(l.Color), StrokeThickness = 1.5, ToolTip = $"The picture stood still for {U.F(s.Ms / 1000, "0.00")} s. Click to see it" };
                ToolTipService.SetInitialShowDelay(dot, 80); Canvas.SetLeft(dot, X(s.At) - 4); Canvas.SetTop(dot, Math.Clamp(Y(s.Ms) - 4, 0, View.Height - 8)); View.Children.Add(dot);
            }
            View.Children.Add(now); Now();
        }
    }

    public partial class MainUi
    {
        // What a click on a stutter of this run does: the second it ended at, and how long it was (ms). null: there is no film of this test of its build.
        Action<double, double> SeeStutter(string run)
        {
            if (run == null || videos.Count == 0 || Data.FramesOf(run) is not { } f) return null; var parts = RunVideo.PartsOf(run, f.Ms.Sum() / 1000); var film = VideoOf(run);
            if (film == null) { var report = SavedResult.ReadReport(run); var test = Json.S(report, "route") is { Length: > 0 } route ? route : "deck-spin"; film = VideosOf(BugReport.UsedBuild(report)).FirstOrDefault(v => v.Test == test); }
            if (film == null || film.Parts.Count != parts.Count) return null; var there = film.Parts.Select(p => p.To - p.From).ToList(); bool own = film.Label == run;
            return (at, ms) => { if (RunVideo.Same(parts, there, Math.Max(0, at - ms / 1000)) is var (part, on)) ShowVideo(film, null, Moments.Start(part, on), play: true, note: own ? null : "This film is of another run of the same test. You see the same place, but a stutter that came by chance may not be in it. The dots under the film are the stutters of the filmed run."); };
        }
        // A stutter's dot in a graph: with room around it to hit it.
        static FrameworkElement DotToFilm(FrameworkElement dot, Action<double, double> see, double at, double ms)
        {
            if (see == null) return dot; var hit = new Border { Width = 19, Height = 19, Background = Brushes.Transparent, Child = dot, ToolTip = dot.ToolTip }; dot.ToolTip = null; dot.IsHitTestVisible = false; dot.HorizontalAlignment = HorizontalAlignment.Center; dot.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetInitialShowDelay(hit, 80); ToFilm(hit, see, at, ms); return hit;
        }
        // Whatever stands for a stutter, clickable.
        static void ToFilm(FrameworkElement dot, Action<double, double> see, double at, double ms)
        {
            if (see == null) return; dot.Cursor = Cursors.Hand; if (dot.ToolTip is string t) dot.ToolTip = t + "\nClick to see it in the film"; else dot.ToolTip = "Click to see it in the film"; Pressable(dot, $"See the stutter at {U.F(at, "0")} s in the film", () => see(at, ms));
        }
    }
}
