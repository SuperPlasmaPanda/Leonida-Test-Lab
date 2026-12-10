// Toasts (bottom right, inside the window) and the small motions (DESIGN.md: 120 to 200 ms, eased, off when Windows
// turns animations off).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        static bool Motion => SystemParameters.ClientAreaAnimation;
        static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        static void Animate(IAnimatable target, DependencyProperty p, double from, double to, int ms, Action done = null)
        {
            if (!Motion) { ((DependencyObject)target).SetValue(p, to); done?.Invoke(); return; }
            var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease, FillBehavior = FillBehavior.HoldEnd };
            if (done != null) a.Completed += (s, e) => done();
            target.BeginAnimation(p, a);
        }

        // A view coming in: fades in and rises 8 px.
        static void Enter(FrameworkElement e)
        {
            if (e == null || !Motion) return;
            var t = e.RenderTransform as TranslateTransform; if (t == null) e.RenderTransform = t = new TranslateTransform();
            Animate(e, UIElement.OpacityProperty, 0, 1, 180); Animate(t, TranslateTransform.YProperty, 8, 0, 180);
        }

        // A number counting up to its value when it first shows (the hero's fps).
        DispatcherTimer countTimer;
        void CountUp(System.Windows.Documents.Run run, double to, string fmt)
        {
            countTimer?.Stop(); run.Text = to.ToString(fmt, U.Inv);
            if (!Motion || to <= 0) return;
            var start = DateTime.UtcNow; const double ms = 320;
            countTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            countTimer.Tick += (s, e) =>
            {
                double k = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / ms); k = 1 - Math.Pow(1 - k, 3);
                run.Text = (to * (0.6 + 0.4 * k)).ToString(fmt, U.Inv); if (k >= 1) { run.Text = to.ToString(fmt, U.Inv); countTimer.Stop(); }
            };
            countTimer.Start();
        }

        // Library cards lift 3 px with a soft shadow under the pointer.
        Border lifted;
        void WireCardLift()
        {
            var ic = (UIElement)ui["BuildCards"];
            Action<Border, bool> lift = (b, up) =>
            {
                if (b == null) return;
                var t = b.RenderTransform as TranslateTransform; if (t == null) b.RenderTransform = t = new TranslateTransform();
                var sh = b.Effect as DropShadowEffect; if (sh == null) b.Effect = sh = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Color = Colors.Black, Opacity = 0 };
                Animate(t, TranslateTransform.YProperty, t.Y, up ? -3 : 0, 150); Animate(sh, DropShadowEffect.OpacityProperty, sh.Opacity, up ? 0.45 : 0, 150);
            };
            ic.MouseMove += (s, e) =>
            {
                var card = Up<Border>(e.OriginalSource as DependencyObject, x => x.Tag is string);
                if (ReferenceEquals(card, lifted)) return; lift(lifted, false); lifted = card; lift(card, true);
            };
            ic.MouseLeave += (s, e) => { lift(lifted, false); lifted = null; };
        }

        // ---- toasts: "Test finished", "Test failed", "Build added"; 5 s each, newest at the bottom, a click opens it ----
        HashSet<string> toastRuns, toastBuilds; string toastCur; readonly Dictionary<string, DateTime> toastWait = new Dictionary<string, DateTime>();

        void Toast(string title, string meta, string color, Action click)
        {
            var host = E<StackPanel>("ToastHost"); if (host == null) return;
            while (host.Children.Count >= 4) host.Children.RemoveAt(0);
            var g = new DockPanel();
            g.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = Brush(color), Margin = new Thickness(0, 5, 12, 0), VerticalAlignment = VerticalAlignment.Top });
            DockPanel.SetDock(g.Children[0], Dock.Left);
            var x = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10, Foreground = Brush(Txt3C), Margin = new Thickness(10, 3, 0, 0), VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand, ToolTip = "Close" };
            DockPanel.SetDock(x, Dock.Right); g.Children.Add(x);
            var sp = new StackPanel(); sp.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(meta)) sp.Children.Add(new TextBlock { Text = meta, FontSize = 11, Foreground = Brush(Txt2C), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
            g.Children.Add(sp);
            var b = new Border { Child = g, Background = Brush(RaisedC), BorderBrush = Brush("#3A3346"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 12, 11), Margin = new Thickness(0, 8, 0, 0), Cursor = click != null ? Cursors.Hand : Cursors.Arrow,
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.5, Color = Colors.Black } };
            var t = new TranslateTransform(); b.RenderTransform = t;
            Action close = null; bool gone = false;
            close = () => { if (gone) return; gone = true; Animate(b, UIElement.OpacityProperty, b.Opacity, 0, 160, () => host.Children.Remove(b)); };
            x.MouseLeftButtonUp += (s, e) => { e.Handled = true; close(); };
            b.MouseLeftButtonUp += (s, e) => { if (click != null) { click(); close(); } };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; timer.Tick += (s, e) => { if (b.IsMouseOver) return; timer.Stop(); close(); };
            host.Children.Add(b); timer.Start();
            Animate(b, UIElement.OpacityProperty, 0, 1, 180); Animate(t, TranslateTransform.YProperty, 10, 0, 180);
        }

        // Called on every refresh: what is new since the last one.
        void ToastTick()
        {
            var builds = ((E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>) ?? new List<KnownBuild>()).Select(k => k.Name).ToList();
            var cur = Runner.Current;
            if (toastRuns == null) { toastRuns = new HashSet<string>(runInfo.Keys); toastBuilds = new HashSet<string>(builds); toastCur = cur; return; }
            foreach (var l in runInfo.Keys.Where(l => !toastRuns.Contains(l)).ToList())
            {
                toastRuns.Add(l); toastWait.Remove(l); if (l.EndsWith("-warm")) continue;
                var r = runInfo[l];
                var others = runInfo.Values.Where(o => o.Mode == r.Mode && o.Label != l && o.Method == r.Method && !o.Label.EndsWith("-warm")).Select(o => o.Fps).ToList();
                double best = others.Count > 0 ? others.Max() : 0;
                string vs = best <= 0 ? "" : r.Fps > best ? "  ·  new best" : "  ·  " + ((r.Fps / best - 1) * 100).ToString("+0.0;-0.0;0.0", U.Inv) + "% vs the best";
                var label = l;
                Toast($"Test finished: {Shown(l)}", r.Fps.ToString("0.0", U.Inv) + " fps on Series " + r.Mode + vs, GoodC, () => { if (playMode) E<RadioButton>("ModeBench").IsChecked = true; benchDetail = label; benchSig = null; ShowBench(); });
            }
            // a run that stopped without a timed result (given 30 s for its results to be written)
            if (toastCur != null && toastCur != cur && !runInfo.ContainsKey(toastCur) && !toastCur.EndsWith("-warm")) toastWait[toastCur] = DateTime.UtcNow;
            toastCur = cur;
            foreach (var w in toastWait.Where(w => (DateTime.UtcNow - w.Value).TotalSeconds > 30).ToList())
            {
                toastWait.Remove(w.Key); if (runInfo.ContainsKey(w.Key)) continue; toastRuns.Add(w.Key);
                Toast($"Test failed: {Shown(w.Key)}", "No timed result. Events has why.", BadC, () => ShowLabText("Events", () => string.Join("\r\n", U.Tail(Lab.R("runner-events.txt"), 400))));
            }
            foreach (var n in builds.Where(n => !toastBuilds.Contains(n)).ToList())
            {
                toastBuilds.Add(n); var name = n;
                Toast($"Build added: {U.Pretty(n)[0]}", U.Pretty(n)[1], AccC, () => { if (!playMode) E<RadioButton>("ModePlay").IsChecked = true; playPick = name; playPicked = true; Lab.Set("PlayPick", name); SafeRefresh(); });
            }
        }
    }
}
