// What the screens draw beyond WPF's own controls: gradients, pictures from files and of windows, shapes, a text's width.
// (The Avalonia app has the same calls in its own Wpf/Paint.cs.)
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ltl
{
    static class Paint
    {
        // A colour gradient across what it paints: from the top left corner towards (x, y), in parts of its width and height.
        // A brush of one colour that any thread may make and use, and the colour of such a brush.
        public static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        public static Color ColorOf(Brush b) => ((SolidColorBrush)b).Color;
        public static Brush Gradient(double x, double y, params (Color Color, double At)[] stops)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(x, y) };
            foreach (var s in stops) g.GradientStops.Add(new GradientStop(s.Color, s.At));
            g.Freeze(); return g;
        }

        // ---------------- pictures ----------------
        // A picture file, read whole (the file is free again at once); width: decoded at this width, 0: its own.
        public static BitmapSource Picture(string file, int width = 0)
        {
            var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            if (width > 0) bi.DecodePixelWidth = width; bi.UriSource = new Uri(file); bi.EndInit(); bi.Freeze(); return bi;
        }
        // Its pixels, 0xRRGGBB each (the top byte means nothing), row by row.
        public static int[] Pixels(BitmapSource src)
        {
            var b = new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0); var px = new int[b.PixelWidth * b.PixelHeight]; b.CopyPixels(px, b.PixelWidth * 4, 0); return px;
        }
        public static BitmapSource Cut(BitmapSource src, int x, int y, int width, int height) { var c = new CroppedBitmap(src, new Int32Rect(x, y, width, height)); c.Freeze(); return c; }
        // A picture from such pixels, this many a row.
        public static BitmapSource Of(int[] px, int width) { var b = BitmapSource.Create(width, px.Length / width, 96, 96, PixelFormats.Bgr32, null, px, width * 4); b.Freeze(); return b; }
        // A picture that changes: put its pixels in again, from column `from` up to `to` only.
        public sealed class Live
        {
            readonly WriteableBitmap b; public BitmapSource Source => b;
            public Live(int width, int height) { b = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null); }
            public void Put(int[] px, int from, int to, System.Windows.Controls.Image on = null) { if (to > from) b.WritePixels(new Int32Rect(from, 0, to - from, b.PixelHeight), px, b.PixelWidth * 4, from, 0); }
        }
        // What an element looks like now, at this scale, on a colour (null: see-through).
        public static BitmapSource Snapshot(FrameworkElement e, double scale, Color? behind)
        {
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(e.ActualWidth * scale), (int)Math.Ceiling(e.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            if (behind == null) { bmp.Render(e); return bmp; }
            // (the brush's own idea of what to show is everything drawn, put in the middle: a part that sticks out past the element's edge shifted the whole picture. Its places are told from the element's parent, so from where the element stands in it)
            var all = new Rect(0, 0, e.ActualWidth, e.ActualHeight); var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) { dc.DrawRectangle(new SolidColorBrush(behind.Value), null, all); dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = Rect.Offset(all, VisualTreeHelper.GetOffset(e)) }, null, all); }
            bmp.Render(dv); return bmp;
        }
        public static void SavePng(BitmapSource b, string file) { var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b)); using (var fs = File.Create(file)) enc.Save(fs); }

        // ---------------- shapes and text ----------------
        public static Geometry Rounded(double width, double height, double radius) => new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
        // A sheet of this size with a rounded opening in it.
        public static Geometry WithOpening(double width, double height, Rect opening, double radius)
        {
            var g = new GeometryGroup { FillRule = FillRule.EvenOdd }; g.Children.Add(new RectangleGeometry(new Rect(0, 0, width, height))); g.Children.Add(new RectangleGeometry(opening, radius, radius)); return g;
        }
        // Made bigger by zoom, its top left corner moved to (x, y).
        public static Transform Zoomed(double zoom, double x, double y) => new MatrixTransform(zoom, 0, 0, zoom, x, y);
        // A text drawn at any size, not on whole points: WPF does so wherever the window does not ask for Display text (the Linux app has to be told).
        public static void FreeText(System.Windows.Controls.TextBlock t) { }
        // How wide a line of text is, spaces at its end counted.
        public static double TextWidth(string text, Typeface face, double size, Visual on) =>
            new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.White, VisualTreeHelper.GetDpi(on).PixelsPerDip).WidthIncludingTrailingWhitespace;
    }
}
