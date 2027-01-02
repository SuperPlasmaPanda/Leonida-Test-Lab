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
        // The system a run ran on, as a small mark beside its build: Windows' four panes, Linux' penguin (drawn here, in the
        // Lab's quiet grey: neither is in the icon font). The same marks are on the website's board (site/index.html).
        internal static readonly Geometry WindowsGlyph = Geometry.Parse("M0,0 H7.3 V7.3 H0 Z M8.7,0 H16 V7.3 H8.7 Z M0,8.7 H7.3 V16 H0 Z M8.7,8.7 H16 V16 H8.7 Z");
        internal static readonly Geometry LinuxGlyph = Geometry.Parse("F0 M8,0.4 C5.7,0.4 4.7,2.4 4.8,4.9 C4.9,6.2 4.3,7.2 3.4,8.6 C2.3,10.3 1.9,12.1 2.8,13.5 L1.5,15.1 L5.3,15.6 C6.3,15.9 9.7,15.9 10.7,15.6 L14.5,15.1 L13.2,13.5 C14.1,12.1 13.7,10.3 12.6,8.6 C11.7,7.2 11.1,6.2 11.2,4.9 C11.3,2.4 10.3,0.4 8,0.4 Z M8,6.8 C6.5,6.8 5.4,9.1 5.4,11.2 C5.4,13.1 6.5,14.3 8,14.3 C9.5,14.3 10.6,13.1 10.6,11.2 C10.6,9.1 9.5,6.8 8,6.8 Z M6.7,2.7 C6.2,2.7 5.9,3.2 5.9,3.7 C5.9,4.2 6.2,4.6 6.7,4.6 C7.2,4.6 7.5,4.2 7.5,3.7 C7.5,3.2 7.2,2.7 6.7,2.7 Z M9.3,2.7 C8.8,2.7 8.5,3.2 8.5,3.7 C8.5,4.2 8.8,4.6 9.3,4.6 C9.8,4.6 10.1,4.2 10.1,3.7 C10.1,3.2 9.8,2.7 9.3,2.7 Z");
        internal static Geometry SystemGlyph(string system) => system == "linux" ? LinuxGlyph : WindowsGlyph;
        internal static string SystemTip(string system) => system == "linux" ? "Ran on Linux" : "Ran on Windows";
        internal static FrameworkElement SystemMark(string system, double size = 11) =>
            new ShapePath { Data = SystemGlyph(system), Fill = Brush("#877D98"), Stretch = Stretch.Uniform, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0), ToolTip = SystemTip(system) };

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
        void CountUp(Run run, double to, string fmt)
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
        static T Down<T>(DependencyObject d, Func<T, bool> ok) where T : DependencyObject
        {
            for (int i = 0; d != null && i < VisualTreeHelper.GetChildrenCount(d); i++) { var c = VisualTreeHelper.GetChild(d, i); if (c is T t && ok(t)) return t; var r = Down(c, ok); if (r != null) return r; }
            return null;
        }
        // The card a thing belongs to. The card's resting place counts too: with the pointer on a card's lower edge the card lifted away from
        // it, came back, lifted again and so on for good, which kept two processor cores busy and the rest of the window waiting.
        static Border CardOver(DependencyObject at) => at is Border { Name: "CardPlace" } place ? ((Panel)place.Parent).Children.OfType<Border>().Last() : Up<Border>(at, x => x.Tag is string);
        void WireCardLift()
        {
            var ic = (UIElement)ui["BuildCards"];
            Action<Border, bool> lift = (b, up) =>
            {
                if (b == null) return;
                var t = b.RenderTransform as TranslateTransform; if (t == null) b.RenderTransform = t = new TranslateTransform();
                var sh = b.Effect as DropShadowEffect; if (sh == null) b.Effect = sh = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Color = Colors.Black, Opacity = 0 };
                Animate(t, TranslateTransform.YProperty, t.Y, up ? -3 : 0, 150); Animate(sh, DropShadowEffect.OpacityProperty, sh.Opacity, up ? 0.45 : 0, 150);
                // (and its picture zooms in a little, inside its frame)
                var pic = Down<Image>(b, x => x.Tag as string == "zoom"); if (pic != null && (!(pic.RenderTransform is ScaleTransform) || pic.RenderTransform.IsFrozen)) pic.RenderTransform = new ScaleTransform(); if (pic?.RenderTransform is ScaleTransform z)
                { Animate(z, ScaleTransform.ScaleXProperty, z.ScaleX, up ? 1.05 : 1, 200); Animate(z, ScaleTransform.ScaleYProperty, z.ScaleY, up ? 1.05 : 1, 200); }
            };
            ic.MouseMove += (s, e) =>
            {
                var card = CardOver(e.OriginalSource as DependencyObject);
                if (ReferenceEquals(card, lifted)) return; lift(lifted, false); lifted = card; lift(card, true);
            };
            ic.MouseLeave += (s, e) => { lift(lifted, false); lifted = null; };
        }

        // ---- toasts: "Test finished", "Test failed", "Build added"; 5 s each, newest at the bottom, a click opens it ----
        HashSet<string> toastRuns, toastBuilds; string toastCur; readonly Dictionary<string, DateTime> toastWait = new Dictionary<string, DateTime>();

        void Toast(string title, string meta, string color, Action click, int seconds = 5) => ShowToast(title, meta, color, click, seconds, null);
        // One with a button under its words: it stays until it is closed or the button is pressed.
        void ToastWithReport(FailedTest bad, string text, Action click)
        {
            var send = Act("Send this report"); send.Height = 28; send.Margin = new Thickness(0, 10, 0, 2); send.HorizontalAlignment = HorizontalAlignment.Left;
            send.Click += (s, e) => BugForm(bad); ShowToast(bad.Head, text, BadC, click, 0, send);
        }
        // seconds 0: it stays. under: a button below the words; pressing it closes the message too.
        void ShowToast(string title, string meta, string color, Action click, int seconds, Button under)
        {
            var host = E<StackPanel>("ToastHost"); if (host == null) return;
            while (host.Children.Count >= 4) host.Children.RemoveAt(0);
            var g = new DockPanel();
            g.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = Brush(color), Margin = new Thickness(0, 5, 12, 0), VerticalAlignment = VerticalAlignment.Top });
            DockPanel.SetDock(g.Children[0], Dock.Left);
            var x = new TextBlock { Text = "", FontFamily = LabFont.Icons, FontSize = 10, Foreground = Brush(Txt3C), Margin = new Thickness(10, 3, 0, 0), VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand, ToolTip = "Close" };
            DockPanel.SetDock(x, Dock.Right); g.Children.Add(x);
            var sp = new StackPanel(); sp.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(meta)) sp.Children.Add(new TextBlock { Text = meta, FontSize = 11, Foreground = Brush(Txt2C), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
            if (under != null) sp.Children.Add(under);
            g.Children.Add(sp);
            var b = new Border { Child = g, Background = Brush(RaisedC), BorderBrush = Brush("#3A3346"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 12, 11), Margin = new Thickness(0, 8, 0, 0), Cursor = click != null ? Cursors.Hand : Cursors.Arrow,
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.5, Color = Colors.Black } };
            var t = new TranslateTransform(); b.RenderTransform = t;
            Action close = null; bool gone = false;
            close = () => { if (gone) return; gone = true; Animate(b, UIElement.OpacityProperty, b.Opacity, 0, 160, () => host.Children.Remove(b)); };
            x.MouseLeftButtonUp += (s, e) => { e.Handled = true; close(); };
            b.MouseLeftButtonUp += (s, e) => { if (click != null) { click(); close(); } };
            if (under != null) under.Click += (s, e) => { e.Handled = true; close(); };
            host.Children.Add(b); if (seconds > 0) CloseLater(b, seconds, close);
            Animate(b, UIElement.OpacityProperty, 0, 1, 180); Animate(t, TranslateTransform.YProperty, 10, 0, 180);
        }

        // (not while the mouse is on it)
        static void CloseLater(Border message, int seconds, Action close)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += (s, e) => StandstillWatch.While("a message going", () => { if (message.IsMouseOver) return; timer.Stop(); close(); }); timer.Start();
        }

        // The run is in the index with its fps. (the boards are read again only when nothing runs, so between two tests of a
        // queue a finished one is not in runInfo yet: its "Test finished" comes then)
        static bool TimedInIndex(string label) => U.Csv(Lab.R("summary.csv")).LastOrDefault(r => r.Get("label") == label) is { } row && U.D(row.Get("fps")) > 0;
        // Called on every refresh: what is new since the last one.
        void ToastTick()
        {
            var builds = ((E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>) ?? new List<KnownBuild>()).Select(k => k.Name).ToList();
            var cur = Runner.Current; TellNotAdded(cur);
            foreach (var n in BuildIds.TakeNotices()) Toast(n.Head, n.Text, BadC, EventsWindow, 60);   // (a build that is gone, or lacks a file it needs)
            if (toastRuns == null && (!runsRead || E<ComboBox>("BuildBox").ItemsSource == null)) return;
            if (toastRuns == null) { toastRuns = new HashSet<string>(runInfo.Keys); toastBuilds = new HashSet<string>(builds); toastCur = cur; return; }
            foreach (var l in runInfo.Keys.Where(l => !toastRuns.Contains(l)).ToList())
            {
                toastRuns.Add(l); toastWait.Remove(l); if (l.EndsWith("-warm") || l == Following.Name + "-r1") continue;   // (the first test has a page of its own)
                var r = runInfo[l];
                var others = runInfo.Values.Where(o => r.Board != null && o.Board == r.Board && o.Mode == r.Mode && o.Spin.AnyRules == r.Spin.AnyRules && o.Label != l && o.Method == r.Method && !o.Label.EndsWith("-warm")).Select(o => o.Fps).ToList();
                double best = others.Count > 0 ? others.Max() : 0;
                string vs = best <= 0 ? "" : r.Fps > best ? "  ·  new best" : "  ·  " + ((r.Fps / best - 1) * 100).ToString("+0.0;-0.0;0.0", U.Inv) + "% vs the best";
                var label = l;
                Toast($"Test finished: {Shown(l)}", r.Fps.ToString("0.0", U.Inv) + " fps on Series " + r.Mode + vs, GoodC, () => { if (playMode) E<RadioButton>("ModeBench").IsChecked = true; benchDetail = label; benchSig = null; ShowBench(); });
                // a regression: slower than this build was before, in the same test at the same settings
                if (SlowerThan(runs, r) is double prev)
                    Toast($"Slower than before: {U.Pretty(r.Build)[0]}", $"{r.Fps:0.0} fps vs its best {prev:0.0} ({(r.Fps / prev - 1) * 100:+0.0;-0.0}%). Open to see what changed", BadC, () => { if (playMode) E<RadioButton>("ModeBench").IsChecked = true; benchDetail = label; benchSig = null; ShowBench(); });
            }
            // a run that stopped without a timed result (given 30 s for its results to be written)
            if (toastCur != null && toastCur != cur && !runInfo.ContainsKey(toastCur) && !toastCur.StartsWith("add-") && !(Following.Name is { } first && toastCur.StartsWith(first + "-"))) toastWait[toastCur] = DateTime.UtcNow;
            toastCur = cur;
            foreach (var w in toastWait.Where(w => (DateTime.UtcNow - w.Value).TotalSeconds > 30).ToList())
            {
                toastWait.Remove(w.Key); if (runInfo.ContainsKey(w.Key) || w.Key == cur || ComesAgainOrSkipped(w.Key)) continue;
                var bad = FailedTest.Of(w.Key, w.Key.EndsWith("-warm")); if (bad == null && (TimedInIndex(w.Key) || w.Key.EndsWith("-warm"))) continue;
                TellFailed(w.Key, bad);
            }
            foreach (var n in builds.Where(n => !toastBuilds.Contains(n)).ToList())
            {
                toastBuilds.Add(n); var name = n;
                Toast($"Build added: {U.Pretty(n)[0]}", U.Pretty(n)[1], AccC, () => { if (!playMode) E<RadioButton>("ModePlay").IsChecked = true; playPick = name; playPicked = true; Lab.Set("PlayPick", name); SafeRefresh(); });
                TakeAnew(); if (FindBuild(name) is { } k) TakeOfferLater(k, tell: true);
            }
            foreach (var name in takeTell.ToList()) if (FindBuild(name) is { } k) TakeOfferLater(k, tell: true);   // (one added during a test)
            TakenOverTick();
        }

        // A failed test: why, with its code, and the offer to send that one report. Nothing is sent before the person presses Send in the window that
        // opens. In a long queue the same build failing in the same way is offered once, then only said.
        readonly HashSet<string> offered = new HashSet<string>();
        void TellFailed(string label, FailedTest bad)
        {
            if (bad == null) { Toast($"Test failed: {Shown(label)}", "No timed result. Events has why.", BadC, EventsWindow, 20); return; }
            Action click = EventsWindow; var text = bad.Text;
            if (Setups.CrashedWithoutTrail(label)) { text += "\nClick to run it once more and record what the graphics card was doing. That test is not shared."; click = () => RunWithTrail(label); }
            if (!bad.Code.Theirs && offered.Add(bad.Build + "|" + bad.Code.Code)) ToastWithReport(bad, text, click); else Toast(bad.Head, text, BadC, click, 20);
        }

        // A build that could not be added: said as soon as that is over, with why (one that was added shows by itself).
        void TellNotAdded(string cur)
        {
            foreach (var (label, name) in adding.Where(a => a.Key != cur).ToList())
            {
                var end = U.First(Lab.R(label + "-status.txt")) ?? ""; if (!System.Text.RegularExpressions.Regex.IsMatch(end, "^(not run|not done|build failed|done|skipped)")) continue;   // (still waiting for its turn)
                adding.Remove(label); if (end.StartsWith("done") || ComesAgainOrSkipped(label)) continue;
                var bad = FailedTest.OfAdding(label, name, end);
                if (bad == null) Toast(FailedTest.NotAdded(name), FailedTest.WentWrong(name, null, end, null).Why, BadC, EventsWindow, 60);
                else if (bad.Code.Theirs) Toast(bad.Head, bad.Text, BadC, EventsWindow, 60); else ToastWithReport(bad, bad.Text, EventsWindow);
            }
        }

        void RunWithTrail(string label)
        {
            var lines = Setups.TrailLines(label, Shown(label), out var problem); if (lines == null) { Box(problem, "Once more with the crash trail"); return; }
            lines.Add(LockedTest.FromWindow);
            BusyThen(() => { Data.Enqueue($"t{DateTime.Now:yyyyMMddHHmmssfff}-01.txt", lines); SafeRefresh(); EnsureRunner(false); });
        }

        // A test back in the queue (it waits for a permission, or runs once more) or skipped by the person has not failed.
        static bool ComesAgainOrSkipped(string label) => new[] { Lab.Queue, Lab.Paused }.SelectMany(Lab.QueueFiles).Any(f => U.First(f) == label) || System.Text.RegularExpressions.Regex.IsMatch(U.First(Lab.R(label + "-status.txt")), @"^(not run: )?skipped");

        // ---- Ctrl+K: the quick switcher. Type a build's name: Enter picks it, Ctrl+Enter plays it (Play) or opens its
        // row (Benchmark); "Run a test on …" and "Compare … with …" are in the list too ("a vs b" compares those two). ----
        class KItem { public string Title, Meta, Icon; public Action Pick, Ctrl; }
        void WireSwitcher()
        {
            var host = E<Grid>("KHost");
            var box = new TextBox { FontSize = 15, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brush(TxtC), CaretBrush = Brush(TxtC), Padding = new Thickness(36, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center, Height = 46 };
            var hint = new TextBlock { Text = "Find a build, or type an action…", FontSize = 15, Foreground = Brush(Txt3C), Margin = new Thickness(38, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            var icon = new TextBlock { Text = "\uE721", FontFamily = LabFont.Icons, FontSize = 14, Foreground = Brush(Txt3C), Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            var top = new Grid(); top.Children.Add(icon); top.Children.Add(hint); top.Children.Add(box);
            var list = new StackPanel { Margin = new Thickness(6) };
            var foot = new TextBlock { Text = "↑↓ move   Enter pick   Ctrl+Enter play / open its row   Esc close", FontSize = 11, Foreground = Brush(Txt3C), Margin = new Thickness(16, 2, 16, 10) };
            var panel = new DockPanel(); DockPanel.SetDock(top, Dock.Top); panel.Children.Add(top);
            var line = new Border { Height = 1, Background = Brush(LineC) }; DockPanel.SetDock(line, Dock.Top); panel.Children.Add(line);
            DockPanel.SetDock(foot, Dock.Bottom); panel.Children.Add(foot); panel.Children.Add(list);
            var card = new Border { Width = 560, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 90, 0, 0), Background = Brush(RaisedC), BorderBrush = Brush("#3A3346"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = panel,
                Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Direction = 270, Opacity = 0.6, Color = Colors.Black } };
            host.Children.Add(card);
            List<KItem> items = new List<KItem>(); int sel = 0;
            Action close = () => { host.Visibility = Visibility.Collapsed; win.Focus(); };
            Func<string, List<KnownBuild>> find = q =>
            {
                var all = ((E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>) ?? new List<KnownBuild>()).ToList();
                q = (q ?? "").Trim().ToLowerInvariant(); if (q == "") return all;
                Func<string, bool> sub = s => { int i = 0; foreach (var ch in s) if (i < q.Length && ch == q[i]) i++; return i == q.Length; };
                return all.Select(k => new { k, n = U.PrettyFull(k.Name).ToLowerInvariant() }).Where(x => x.n.Contains(q) || x.k.Name.ToLowerInvariant().Contains(q) || sub(x.n))
                          .OrderBy(x => x.n.StartsWith(q) ? 0 : x.n.Contains(q) ? 1 : 2).Select(x => x.k).ToList();
            };
            Func<KnownBuild, BoardRow> bestOf = b => BoardRows().Where(x => b.Is(x.Build) && !x.Archived).OrderByDescending(x => x.Med).FirstOrDefault();
            string fpsOf(BoardRow r) => NumberOf(BoardRows().Where(x => x.Line == r.Line && !x.Archived)).FpsText;
            Action<BoardRow, BoardRow> compare = (a, b) => { cmp[0] = null; cmp[1] = null; SetSlot(0, a); SetSlot(1, b); benchDetail = buildPage = null; if (playMode) E<RadioButton>("ModeBench").IsChecked = true; benchSig = null; ShowBench(); };
            Action render = null;
            Action fill = () =>
            {
                items.Clear(); var q = box.Text;
                var vs = System.Text.RegularExpressions.Regex.Split(q, @"\s+(?:vs\.?|with|against)\s+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (vs.Length == 2 && vs[0].Trim() != "" && vs[1].Trim() != "")
                {
                    var a = find(vs[0]).Select(k => bestOf(k)).FirstOrDefault(r => r != null); var b = find(vs[1]).Select(k => bestOf(k)).FirstOrDefault(r => r != null && r.Build != a?.Build);
                    if (a != null && b != null) items.Add(new KItem { Icon = "\uE8F1", Title = $"Compare {U.Pretty(a.Build)[0]} with {U.Pretty(b.Build)[0]}", Meta = $"{fpsOf(a)} vs {fpsOf(b)} fps", Pick = () => compare(a, b) });
                }
                var found = find(vs[0]).Take(6).ToList();
                foreach (var k in found)
                {
                    var kk = k; var r = bestOf(k); var p = U.Pretty(k.Name);
                    items.Add(new KItem { Icon = "\uE7FC", Title = p[0] + (p[1] != "" ? "  " + p[1] : ""), Meta = r != null ? fpsOf(r) + " fps" : "not tested yet",
                        Pick = () => { E<ComboBox>("BuildBox").SelectedItem = kk; if (playMode) { playPick = kk.Name; playPicked = true; Lab.Set("PlayPick", kk.Name); SafeRefresh(); } else if (r != null) { ToggleRow(r); benchSig = null; ShowBench(); } },
                        Ctrl = () => { if (playMode) PlayBuild(kk.Name); else if (r != null) { benchOpen.Add(r.Line); benchSig = null; ShowBench(); } else Toast(p[0], "Not tested yet: there are no runs to show", WarnC, null); } });
                }
                if (found.Count > 0 && box.Text.Trim() != "")
                {
                    var k = found[0]; var r = bestOf(k); var n = U.Pretty(k.Name)[0];
                    items.Add(new KItem { Icon = "\uE768", Title = "Run a test on " + n, Meta = "Benchmark", Pick = () => { E<ComboBox>("BuildBox").SelectedItem = k; BenchmarkDialog(); } });
                    var other = BoardRows().Where(x => !x.Archived && !k.Is(x.Build)).OrderByDescending(x => x.Med).FirstOrDefault();
                    if (r != null && other != null) items.Add(new KItem { Icon = "\uE8F1", Title = $"Compare {n} with {U.Pretty(other.Build)[0]}", Meta = "the best other build", Pick = () => compare(r, other) });
                }
                if (items.Count == 0 || q == "" || "add a build".Contains(q.ToLowerInvariant())) items.Add(new KItem { Icon = "\uE710", Title = "Add a build…", Meta = !ListsIn ? "still reading your builds" : items.Count == 0 ? "nothing matches" : "a link, a folder or " + Words.AnExe, Pick = AddBuildDialog });
                sel = 0; render();
            };
            render = () =>
            {
                list.Children.Clear();
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i]; int idx = i;
                    var row = new DockPanel { Margin = new Thickness(0) };
                    row.Children.Add(new TextBlock { Text = it.Icon, FontFamily = LabFont.Icons, FontSize = 13, Foreground = Brush(i == sel ? AccC : Txt2C), Width = 26, VerticalAlignment = VerticalAlignment.Center });
                    var meta = new TextBlock { Text = it.Meta, FontSize = 11, Foreground = Brush(Txt3C), VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(meta, Dock.Right); row.Children.Add(meta);
                    row.Children.Add(new TextBlock { Text = it.Title, FontSize = 13, Foreground = Brush(TxtC), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                    var b = new Border { Child = row, Padding = new Thickness(10, 9, 12, 9), CornerRadius = new CornerRadius(8), Background = i == sel ? Brush("#2E2639") : Brushes.Transparent, Cursor = Cursors.Hand };
                    b.MouseLeftButtonUp += (s, e) => { close(); it.Pick?.Invoke(); };
                    b.MouseEnter += (s, e) => { if (sel != idx) { sel = idx; render(); } };
                    list.Children.Add(b);
                }
            };
            box.TextChanged += (s, e) => { hint.Visibility = box.Text == "" ? Visibility.Visible : Visibility.Collapsed; fill(); };
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { close(); e.Handled = true; }
                else if (e.Key == Key.Down) { sel = Math.Min(items.Count - 1, sel + 1); render(); e.Handled = true; }
                else if (e.Key == Key.Up) { sel = Math.Max(0, sel - 1); render(); e.Handled = true; }
                else if (e.Key == Key.Enter && items.Count > 0)
                {
                    var it = items[sel]; close(); e.Handled = true;
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && it.Ctrl != null) it.Ctrl(); else it.Pick?.Invoke();
                }
            };
            host.MouseLeftButtonDown += (s, e) => { if (ReferenceEquals(e.OriginalSource, host)) close(); };
            win.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    e.Handled = true; box.Text = ""; fill(); host.Visibility = Visibility.Visible; Enter(card);
                    win.Dispatcher.BeginInvoke(new Action(() => { box.Focus(); Keyboard.Focus(box); }), DispatcherPriority.Input);
                }
            };
        }
    }
}
