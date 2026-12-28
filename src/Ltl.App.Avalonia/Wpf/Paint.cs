// What the screens draw beyond the plain controls: gradients, pictures from files and of windows, shapes, a text's width.
// (The WPF app has the same calls in its own Paint.cs.)
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Ltl
{
    static class Paint
    {
        // A colour gradient across what it paints: from the top left corner towards (x, y), in parts of its width and height.
        // A brush of one colour that any thread may make and use, and the colour of such a brush.
        public static Brush Solid(Color c) => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(c);
        public static Color ColorOf(Brush b) => ((ISolidColorBrush)b).Color;
        public static Brush Gradient(double x, double y, params (Color Color, double At)[] stops)
        {
            var g = new Avalonia.Media.LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(x, y, RelativeUnit.Relative) };
            foreach (var s in stops) g.GradientStops.Add(new GradientStop(s.Color, s.At));
            return g.ToImmutable();
        }

        // ---------------- pictures ----------------
        // A picture file, read whole (the file is free again at once); width: decoded at this width, 0: its own.
        public static BitmapSource Picture(string file, int width = 0)
        {
            using var s = File.OpenRead(file); return width > 0 ? Bitmap.DecodeToWidth(s, width) : new Bitmap(s);
        }
        static byte[] Bytes(Bitmap b, PixelRect part)
        {
            var bytes = new byte[part.Width * part.Height * 4]; var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try { b.CopyPixels(part, pin.AddrOfPinnedObject(), bytes.Length, part.Width * 4); } finally { pin.Free(); }
            return bytes;
        }
        // Its pixels, 0xRRGGBB each (the top byte means nothing), row by row.
        public static int[] Pixels(BitmapSource b)
        {
            var bytes = Bytes(b, new PixelRect(b.PixelSize)); var px = new int[bytes.Length / 4]; Buffer.BlockCopy(bytes, 0, px, 0, bytes.Length);
            if (b.Format == PixelFormat.Rgba8888) for (int i = 0; i < px.Length; i++) { int p = px[i]; px[i] = (p & 0xFF00) | ((p & 0xFF) << 16) | ((p >> 16) & 0xFF); }
            else if (b.Format != PixelFormat.Bgra8888) throw new NotSupportedException("a picture with pixels of the kind " + b.Format);
            return px;
        }
        public static BitmapSource Cut(BitmapSource b, int x, int y, int width, int height)
        {
            var bytes = Bytes(b, new PixelRect(x, y, width, height)); var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try { return new Bitmap(b.Format.Value, b.AlphaFormat ?? AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new PixelSize(width, height), b.Dpi, width * 4); } finally { pin.Free(); }
        }
        // A picture from such pixels, this many a row.
        public static BitmapSource Of(int[] px, int width)
        {
            // (whole: the top byte is drawn as how see-through a pixel is, also in a picture called opaque: it came out white)
            px = Array.ConvertAll(px, p => p | unchecked((int)0xFF000000)); var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
            try { return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new PixelSize(width, px.Length / width), new Vector(96, 96), width * 4); } finally { pin.Free(); }
        }
        // A picture that changes: put its pixels in again, from column `from` up to `to` only. on: where it is shown (told to draw it again).
        public sealed class Live
        {
            readonly WriteableBitmap b; public BitmapSource Source => b;
            public Live(int width, int height) { b = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque); }
            public void Put(int[] px, int from, int to, Image on = null)
            {
                int w = b.PixelSize.Width; if (to <= from) return; var row = new int[to - from];
                // (whole: the top byte is drawn as how see-through a pixel is, also in a picture called opaque)
                using (var f = b.Lock()) for (int y = 0; y < b.PixelSize.Height; y++) { for (int x = 0; x < row.Length; x++) row[x] = px[y * w + from + x] | unchecked((int)0xFF000000); Marshal.Copy(row, 0, f.Address + y * f.RowBytes + from * 4, row.Length); }
                on?.InvalidateVisual();
            }
        }
        // What an element looks like now, at this scale, on a colour (null: see-through).
        public static BitmapSource Snapshot(FrameworkElement e, double scale, Color? behind)
        {
            var on = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(e.ActualWidth * scale), (int)Math.Ceiling(e.ActualHeight * scale)), new Vector(96 * scale, 96 * scale)); var all = new Rect(0, 0, e.ActualWidth, e.ActualHeight);
            // (letters where they belong, not moved to whole points: at another size than the screen's their gaps came out uneven)
            var hinting = Avalonia.Media.TextOptions.GetTextHintingMode(e); Avalonia.Media.TextOptions.SetTextHintingMode(e, Avalonia.Media.TextHintingMode.None);
            try { using (var dc = on.CreateDrawingContext()) { if (behind != null) dc.DrawRectangle(new SolidColorBrush(behind.Value), null, all); dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, all); } }
            finally { Avalonia.Media.TextOptions.SetTextHintingMode(e, hinting); }
            return on;
        }
        public static void SavePng(BitmapSource b, string file) { using var s = File.Create(file); b.Save(s, new PngBitmapEncoderOptions()); }

        // ---------------- shapes and text ----------------
        public static Geometry Rounded(double width, double height, double radius) => new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
        // A sheet of this size with a rounded opening in it.
        public static Geometry WithOpening(double width, double height, Rect opening, double radius)
        {
            var g = new GeometryGroup { FillRule = FillRule.EvenOdd }; g.Children.Add(new RectangleGeometry(new Rect(0, 0, width, height))); g.Children.Add(new RectangleGeometry(opening, radius, radius)); return g;
        }
        // Made bigger by zoom, its top left corner moved to (x, y).
        public static Transform Zoomed(double zoom, double x, double y) => new MatrixTransform(new Matrix(zoom, 0, 0, zoom, x, y));
        // A text drawn at any size, not on whole points (the overlay's).
        public static void FreeText(TextBlock t) => WholePixels.Free(t);
        // How wide a line of text is, spaces at its end counted.
        public static double TextWidth(string text, Typeface face, double size, Visual on) =>
            new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.White).WidthIncludingTrailingWhitespace;
    }
}
