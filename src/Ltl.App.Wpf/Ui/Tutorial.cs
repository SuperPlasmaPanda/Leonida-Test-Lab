// The tutorial of a person's first test: three short steps over the Benchmark window, each lighting up what it speaks of.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ltl
{
    public partial class MainUi
    {
        // From, To: the names (Benchmark.xaml) of the first and the last thing lit up. Room: how far around them the light goes.
        class TourStep { public string From, To, Title, Text; public double Room = 8; }
        static readonly TourStep[] TourSteps =
        {
            new TourStep { From = "BuildLabel", To = "TestRow", Title = "Pick a build and a test", Text = "Deck spin stays in one spot. Camera flight crosses the city." },
            new TourStep { From = "First", To = "First", Title = "Keep the warm-up on", Text = "A build is slow while it makes its shaders. The warm-up gets that done before the timed run." },
            new TourStep { From = "Ok", To = "Ok", Room = 4, Title = "Queue it, then hands off", Text = "Tests run one after another. The game opens and closes by itself. Leave the mouse and keyboard alone while it's open." },
        };
        const double TourWidth = 288, TourGap = 12;

        void Tutorial(Dlg d)
        {
            if (d.W.Content is not DockPanel page) return;   // (it is showing already)
            const string cardColour = "#2A2438";
            var dim = new ShapePath { Fill = Brush("#B808060C") };
            var ring = new Border { BorderBrush = Brush("#FFA45C"), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var title = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brush("#EEE8F2") };
            var text = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Brush("#C4BBD1"), Margin = new Thickness(0, 5, 0, 14) };
            var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var _ in TourSteps) dots.Children.Add(new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 0, 5, 0) });
            var look = (Style)d.W.FindResource("Btn");
            var skip = new Button { Style = look, Content = "Skip", Background = Brushes.Transparent, Foreground = Brush("#C4BBD1") };
            var next = new Button { Style = look, Background = Brush("#FFA45C"), Foreground = Brush("#120F18"), FontWeight = FontWeights.SemiBold };
            var foot = new DockPanel(); DockPanel.SetDock(next, Dock.Right); DockPanel.SetDock(skip, Dock.Right);
            foreach (var x in new UIElement[] { next, skip, dots }) foot.Children.Add(x);
            var said = new StackPanel(); foreach (var x in new UIElement[] { title, text, foot }) said.Children.Add(x);
            var card = new Border { Width = TourWidth, Background = Brush(cardColour), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 14, 16, 14), HorizontalAlignment = HorizontalAlignment.Left, Child = said };
            var arrow = new Polygon { Fill = Brush(cardColour), HorizontalAlignment = HorizontalAlignment.Left };

            var over = new Grid(); foreach (var x in new UIElement[] { dim, ring, arrow, card }) over.Children.Add(x);
            d.W.Content = null; var both = new Grid(); both.Children.Add(page); both.Children.Add(over); d.W.Content = both;

            int at = 0; bool done = false;
            void Lay()
            {
                double w = both.ActualWidth, h = both.ActualHeight; if (w < 1 || h < 1) return;
                Rect Of(string name) { var e = d.Get<FrameworkElement>(name); var p = e.TransformToAncestor(both).Transform(new Point(0, 0)); return new Rect(p.X, p.Y, e.ActualWidth, e.ActualHeight); }
                Rect a = Of(TourSteps[at].From), b = Of(TourSteps[at].To); double pad = TourSteps[at].Room;
                double left = Math.Min(a.X, b.X) - pad, top = a.Y - pad, right = Math.Max(a.Right, b.Right) + pad, bottom = b.Bottom + pad;
                dim.Data = Paint.WithOpening(w, h, new Rect(left, top, right - left, bottom - top), 9);
                ring.Margin = new Thickness(left, top, 0, 0); ring.Width = right - left; ring.Height = bottom - top;
                // under what it speaks of, or over it in the window's lower half; the arrow points at its start, or the middle of something small
                bool above = top > h / 2; double x = Math.Max(16, Math.Min(left, w - TourWidth - 16)), tip = left + Math.Min(40, (right - left) / 2);
                card.VerticalAlignment = arrow.VerticalAlignment = above ? VerticalAlignment.Bottom : VerticalAlignment.Top;
                card.Margin = above ? new Thickness(x, 0, 0, h - top + TourGap) : new Thickness(x, bottom + TourGap, 0, 0);
                arrow.Margin = above ? new Thickness(tip - 8, 0, 0, h - top + TourGap - 7) : new Thickness(tip - 8, bottom + TourGap - 7, 0, 0);
                arrow.Points = new PointCollection(above ? new[] { new Point(0, 0), new Point(16, 0), new Point(8, 8) } : new[] { new Point(0, 8), new Point(16, 8), new Point(8, 0) });
            }
            void Show()
            {
                bool last = at == TourSteps.Length - 1;
                title.Text = TourSteps[at].Title; text.Text = TourSteps[at].Text; next.Content = last ? "Got it" : "Next"; skip.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
                for (int i = 0; i < TourSteps.Length; i++) { var dot = (Border)dots.Children[i]; dot.Width = i == at ? 14 : 5; dot.Background = Brush(i == at ? "#EEE8F2" : "#5A516B"); }
                Lay();
            }
            void End() { done = true; both.Children.Clear(); d.W.Content = page; Lab.Set("BenchmarkExplained", "1"); }
            void Next() { if (++at < TourSteps.Length) Show(); else End(); }
            // The keyboard: Enter or Space goes on, Esc skips, and no key reaches the window behind. A key still held down from
            // before (the Enter that opened the window repeats itself) is not an answer.
            var pressed = DateTime.UtcNow;
            void Keys(object s, KeyEventArgs e)
            {
                if (done || e.Key == Key.System) return;   // (Alt+F4)
                e.Handled = true; var now = DateTime.UtcNow; bool held = (now - pressed).TotalMilliseconds < 600; pressed = now;
                if (e.Key == Key.Escape) End(); else if ((e.Key == Key.Enter || e.Key == Key.Space) && !held) Next();
            }
            d.W.PreviewKeyDown += Keys; both.SizeChanged += (s, e) => { if (!done) Lay(); };
            next.Click += (s, e) => Next(); skip.Click += (s, e) => End();
            d.Get<Button>("Ok").Click += (s, e) => { if (!done) End(); };   // (Queue it itself, lit up in the last step: the tutorial was seen, and what the window says about the test is not under it)
            Show();
        }
    }
}
