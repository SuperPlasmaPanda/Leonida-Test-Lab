// One picture, or two over each other with a line to drag: left of it is A, right of it is B. Zoomed (wheel) and moved (drag) together.
// The two can be of different sizes; they are shown at the same size.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ltl
{
    sealed class SplitView
    {
        public readonly Image A = Picture(), B; readonly Grid host, layerB; readonly Rectangle line; readonly Border knob;
        double shape = 16 / 9.0, zoom = 1, ox, oy, part = 0.5, fw = 1, fh = 1;
        public Action Changed;   // (what is seen of each changed: Cut)
        static Image Picture() => new Image { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

        public SplitView(Grid host, bool two)
        {
            this.host = host; host.ClipToBounds = true; host.Background ??= Brushes.Transparent; host.Children.Add(A);
            if (two)
            {
                B = Picture(); layerB = new Grid(); layerB.Children.Add(B); host.Children.Add(layerB);
                line = new Rectangle { Width = 2, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0.9 };
                knob = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.SizeWE,
                    Child = new TextBlock { Text = "\uE76B \uE76C", FontFamily = LabFont.Icons, FontSize = 9, Foreground = MainUi.Brush("#120F18"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                host.Children.Add(line); host.Children.Add(knob);
            }
            host.SizeChanged += (s, e) => { zoom = 1; Lay(); };   // (another size: all of the picture again)
            host.MouseWheel += (s, e) => { Zoom(e.Delta > 0 ? 1.25 : 0.8, e.GetPosition(host)); e.Handled = true; };
            bool onLine = false; Point? from = null; double fx = 0, fy = 0;
            host.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount >= 2) { Fit(); return; }
                var p = e.GetPosition(host); onLine = two && (zoom == 1 || Math.Abs(p.X - part * host.ActualWidth) < 20);   // (nothing to move in a picture that is seen whole)
                from = p; fx = ox; fy = oy; host.CaptureMouse(); if (onLine) Divide(p.X / host.ActualWidth);
            };
            host.MouseMove += (s, e) => { if (from == null || !host.IsMouseCaptured) return; var p = e.GetPosition(host); if (onLine) { Divide(p.X / host.ActualWidth); return; } ox = fx + p.X - from.Value.X; oy = fy + p.Y - from.Value.Y; Lay(); };
            host.MouseLeftButtonUp += (s, e) => { from = null; host.ReleaseMouseCapture(); };
        }

        public double Shape { set { if (Math.Abs(value - shape) < 1e-6) return; shape = value; Lay(); } }   // (width by height)
        public void Fit() { zoom = 1; Lay(); }
        public double Zoomed => zoom;
        public void Divide(double at) { part = Math.Max(0, Math.Min(1, at)); Lay(); }
        public void Zoom(double by, Point p) { double was = zoom; zoom = Math.Max(1, Math.Min(16, zoom * by)); ox = p.X - (p.X - ox) * zoom / was; oy = p.Y - (p.Y - oy) * zoom / was; Lay(); }
        // Where the line crosses the picture: a share of the picture's width.
        public double Cut => B == null ? 1 : Math.Max(0, Math.Min(1, (part * host.ActualWidth - ox) / (fw * zoom)));

        void Lay()
        {
            double w = host.ActualWidth, h = host.ActualHeight; if (w <= 0 || h <= 0) return;
            fw = Math.Min(w, h * shape); fh = fw / shape;
            double inside(double o, double size, double room) => size <= room ? (room - size) / 2 : Math.Max(room - size, Math.Min(0, o));
            ox = inside(ox, fw * zoom, w); oy = inside(oy, fh * zoom, h);
            foreach (var i in new[] { A, B }) if (i != null) { i.Width = fw; i.Height = fh; i.RenderTransform = Paint.Zoomed(zoom, ox, oy); }
            if (B != null)
            {
                double x = part * w; layerB.Clip = new RectangleGeometry(new Rect(x, 0, Math.Max(0, w - x), h));   // (a new one each time: on Linux a changed one is not drawn again)
                line.Margin = new Thickness(x - 1, 0, 0, 0); knob.Margin = new Thickness(x - 17, 0, 0, 0);
            }
            Changed?.Invoke();
        }
    }
}
