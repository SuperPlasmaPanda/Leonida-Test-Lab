// The tours: three short steps over a window, each lighting up what it speaks of. One over the leaderboard, the first time advanced mode
// is turned on; one over the Benchmark window, from its ? button.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        // From, To: the names in the window's layout ("TableHead": the leaderboard's headings) of the first and the last thing lit up. Room: how far around them the light goes.
        class TourStep { public string From, To, Title, Text; public double Room = 8; }
        static readonly TourStep[] TourSteps =
        {
            new TourStep { From = "BuildLabel", To = "TestTime", Title = "Pick a build", Text = "The game is timed in five places: the city, a street at night, the deck of Jason's house, a road and the coast. Every build gets the same test." },
            new TourStep { From = "First", To = "First", Title = "Keep the warm-up on", Text = "A build is slow while it makes its shaders. The warm-up gets that done before the timed run." },
            new TourStep { From = "Ok", To = "Ok", Room = 4, Title = "Queue it, then hands off", Text = "Tests run one after another. The game opens and closes by itself. Leave the mouse and keyboard alone while it's open." },
        };
        static readonly TourStep[] AdvancedSteps =
        {
            new TourStep { From = "BtnAdd", To = "BtnAdd", Room = 4, Title = "Test the way you want", Text = "Under More options: a warm-up or not, presets, recordings and every setting of the build." },
            new TourStep { From = "TableHead", To = "TableHead", Room = 4, Title = "Every number of a build", Text = "Memory, delay, what holds it back and if the test was fair. Point at a heading to see what it means." },
            new TourStep { From = "BtnMore", To = "BtnMore", Room = 4, Title = "Look inside a test", Text = "Analysis shows the processor, the graphics card, memory and what caused each stutter. It's in this menu, or right-click a build." },
        };
        const double TourWidth = 288, TourGap = 12;

        void Tutorial(Dlg d)
        {
            if (d.W.Content is not DockPanel page) return;   // (it is showing already)
            d.W.Content = null; var both = new Grid(); both.Children.Add(page); d.W.Content = both;
            var end = Tour(d.W, both, TourSteps, d.Get<FrameworkElement>, (Style)d.W.FindResource("Btn"), () => { both.Children.Clear(); d.W.Content = page; });
            d.Get<Button>("Ok").Click += (s, e) => end();   // (Queue it itself, lit up in the last step: the tutorial was seen, and what the window says about the test is not under it)
        }
        bool touring;
        void AdvancedTour()
        {
            if (touring || win.Content is not Grid page) return; touring = true; Lab.Set("AdvancedTour", "1");
            Tour(win, page, AdvancedSteps, n => n == "TableHead" ? tableHead : (FrameworkElement)win.FindName(n), (Style)win.FindResource("Tool"), () => touring = false, true);
        }
        // Advanced mode was turned on for the first time and its leaderboard is in view, with no window over it: now. Asked when the
        // leaderboard was drawn, and when Settings, where it can be turned on, was closed.
        void TourIfWaiting()
        {
            if (!AdvancedMode || Lab.Get("AdvancedTour", null) != "waits") return;
            win.Dispatcher.BeginInvoke(new Action(() => { if (!playMode && benchDetail == null && start.Key == null && win.IsVisible && win.OwnedWindows.Count == 0 && tableHead?.IsVisible == true) AdvancedTour(); }), DispatcherPriority.Background);
        }

        // both: the grid that holds the window's page. Find: a step's thing by its name. look: the buttons' style. shut: what is lit up can't be
        // pressed meanwhile. Gives what ends it early.
        Action Tour(Window w, Grid both, TourStep[] steps, Func<string, FrameworkElement> find, Style look, Action ended, bool shut = false)
        {
            const string cardColour = "#2A2438";
            var dim = new ShapePath { Fill = Brush("#B808060C") };
            var ring = new Border { BorderBrush = Brush("#FFA45C"), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var title = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brush("#EEE8F2") };
            var text = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Brush("#C4BBD1"), Margin = new Thickness(0, 5, 0, 14) };
            var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var _ in steps) dots.Children.Add(new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 0, 5, 0) });
            var skip = new Button { Style = look, Content = "Skip", Background = Brushes.Transparent, Foreground = Brush("#C4BBD1") };
            var next = new Button { Style = look, Background = Brush("#FFA45C"), Foreground = Brush("#120F18"), FontWeight = FontWeights.SemiBold };
            var foot = new DockPanel(); DockPanel.SetDock(next, Dock.Right); DockPanel.SetDock(skip, Dock.Right);
            foreach (var x in new UIElement[] { next, skip, dots }) foot.Children.Add(x);
            var said = new StackPanel(); foreach (var x in new UIElement[] { title, text, foot }) said.Children.Add(x);
            var card = new Border { Width = TourWidth, Background = Brush(cardColour), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 14, 16, 14), HorizontalAlignment = HorizontalAlignment.Left, Child = said };
            var arrow = new Polygon { Fill = Brush(cardColour), HorizontalAlignment = HorizontalAlignment.Left };

            var over = new Grid(); foreach (var x in new UIElement[] { dim, ring, arrow, card }) over.Children.Add(x);
            if (shut) over.Background = Brushes.Transparent; if (both.RowDefinitions.Count > 0) Grid.SetRowSpan(over, both.RowDefinitions.Count); both.Children.Add(over);
            var edge = both.Margin; over.Margin = new Thickness(-edge.Left, -edge.Top, -edge.Right, -edge.Bottom);   // (over the window's edge too)

            int at = 0; bool done = false;
            void Lay()
            {
                double width = over.ActualWidth, h = over.ActualHeight; if (width < 1 || h < 1) return;
                Rect Of(string name) { var e = find(name); var p = e.TransformToAncestor(both).Transform(new Point(0, 0)); return new Rect(p.X + edge.Left, p.Y + edge.Top, e.ActualWidth, e.ActualHeight); }
                Rect a = Of(steps[at].From), b = Of(steps[at].To); double pad = steps[at].Room;
                double left = Math.Min(a.X, b.X) - pad, top = a.Y - pad, right = Math.Max(a.Right, b.Right) + pad, bottom = b.Bottom + pad;
                dim.Data = Paint.WithOpening(width, h, new Rect(left, top, right - left, bottom - top), 9);
                ring.Margin = new Thickness(left, top, 0, 0); ring.Width = right - left; ring.Height = bottom - top;
                // under what it speaks of, or over it in the window's lower half; the arrow points at its start, or the middle of something small
                bool above = top > h / 2; double x = Math.Max(16, Math.Min(left, width - TourWidth - 16)), tip = left + Math.Min(40, (right - left) / 2);
                card.VerticalAlignment = arrow.VerticalAlignment = above ? VerticalAlignment.Bottom : VerticalAlignment.Top;
                card.Margin = above ? new Thickness(x, 0, 0, h - top + TourGap) : new Thickness(x, bottom + TourGap, 0, 0);
                arrow.Margin = above ? new Thickness(tip - 8, 0, 0, h - top + TourGap - 7) : new Thickness(tip - 8, bottom + TourGap - 7, 0, 0);
                arrow.Points = new PointCollection(above ? new[] { new Point(0, 0), new Point(16, 0), new Point(8, 8) } : new[] { new Point(0, 8), new Point(16, 8), new Point(8, 0) });
            }
            void Show()
            {
                bool last = at == steps.Length - 1;
                title.Text = steps[at].Title; text.Text = steps[at].Text; next.Content = last ? "Got it" : "Next"; skip.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
                for (int i = 0; i < steps.Length; i++) { var dot = (Border)dots.Children[i]; dot.Width = i == at ? 14 : 5; dot.Background = Brush(i == at ? "#EEE8F2" : "#5A516B"); }
                Lay();
            }
            void End() { if (done) return; done = true; both.Children.Remove(over); ended(); }
            void Next() { if (++at < steps.Length) Show(); else End(); }
            // The keyboard: Enter or Space goes on, Esc skips, and no key reaches the window behind. A key still held down from
            // before (the Enter that opened the window repeats itself) is not an answer.
            var pressed = DateTime.UtcNow;
            void Keys(object s, KeyEventArgs e)
            {
                if (done || e.Key == Key.System) return;   // (Alt+F4)
                e.Handled = true; var now = DateTime.UtcNow; bool held = (now - pressed).TotalMilliseconds < 600; pressed = now;
                if (e.Key == Key.Escape) End(); else if ((e.Key == Key.Enter || e.Key == Key.Space) && !held) Next();
            }
            w.PreviewKeyDown += Keys; over.SizeChanged += (s, e) => { if (!done) Lay(); };
            next.Click += (s, e) => Next(); skip.Click += (s, e) => End();
            Show(); return End;
        }
    }
}
