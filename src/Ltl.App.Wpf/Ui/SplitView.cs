// One picture, or two over each other with a line to drag: left of it is A, right of it is B. Zoomed (wheel) and moved (drag) together.
// The two can be of different sizes and shapes: they are shown equally high, each in its own shape.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ltl
{
    sealed class SplitView
    {
        public readonly Image A = Picture(), B; readonly Grid host, layerA, layerB; readonly Rectangle line; readonly Border knob;
        readonly double[] shapes = new double[2]; double zoom = 1, ox, oy, part = 0.5, fw = 1, fh = 1;
        public Action Changed;   // (what is seen of each changed: Cut)
        static Image Picture() => new Image { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

        public SplitView(Grid host, bool two)
        {
            this.host = host; host.ClipToBounds = true; host.Background ??= Brushes.Transparent; layerA = new Grid(); layerA.Children.Add(A); host.Children.Add(layerA);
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

        public void Shape(int side, double value) { if (Math.Abs(value - shapes[side]) < 1e-6) return; shapes[side] = value; Lay(); }   // (width by height)
        public void Fit() { zoom = 1; Lay(); }
        public double Zoomed => zoom;
        public void Divide(double at) { part = Math.Max(0, Math.Min(1, at)); Lay(); }
        public void Zoom(double by, Point p) { double was = zoom; zoom = Math.Max(1, Math.Min(16, zoom * by)); ox = p.X - (p.X - ox) * zoom / was; oy = p.Y - (p.Y - oy) * zoom / was; Lay(); }
        // Where the line crosses A (0) or B (1): a share of that picture's width.
        public double Cut(int side) => B == null ? 1 : Math.Max(0, Math.Min(1, (part * host.ActualWidth - Left(side)) / (fh * ShapeOf(side) * zoom)));
        double ShapeOf(int side) => shapes[side] > 0 ? shapes[side] : shapes[1 - side] > 0 ? shapes[1 - side] : 16 / 9.0;   // (not opened yet: as the other)
        double Left(int side) => ox + (fw - fh * ShapeOf(side)) / 2 * zoom;

        void Lay()
        {
            double w = host.ActualWidth, h = host.ActualHeight; if (w <= 0 || h <= 0) return;
            // (two of different shapes: equally high, in the middle over each other, so what is in both lies in one place)
            double wide = B == null ? ShapeOf(0) : Math.Max(ShapeOf(0), ShapeOf(1)); fw = Math.Min(w, h * wide); fh = fw / wide;
            double inside(double o, double size, double room) => size <= room ? (room - size) / 2 : Math.Max(room - size, Math.Min(0, o));
            ox = inside(ox, fw * zoom, w); oy = inside(oy, fh * zoom, h);
            for (int n = 0; n < 2; n++) if ((n == 0 ? A : B) is Image i) { i.Width = fh * ShapeOf(n); i.Height = fh; i.RenderTransform = Paint.Zoomed(zoom, Left(n), oy); }
            if (B != null)
            {
                double x = part * w; layerA.Clip = new RectangleGeometry(new Rect(0, 0, x, h)); layerB.Clip = new RectangleGeometry(new Rect(x, 0, Math.Max(0, w - x), h));   // (a new one each time: on Linux a changed one is not drawn again)
                line.Margin = new Thickness(x - 1, 0, 0, 0); knob.Margin = new Thickness(x - 17, 0, 0, 0);
            }
            Changed?.Invoke();
        }
    }
}
