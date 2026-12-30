// Pictures read and charts drawn with Skia. The charts are laid out for Windows' drawing library (GDI+), which leaves a
// sixth of the letters' size free on each side of a text and counts from its top: the same is done here.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace Ltl
{
    sealed class LinuxPictures : IPictures
    {
        public IPicture Open(string path) => new SkiaPicture(SKBitmap.Decode(path) ?? throw new IOException("not a picture this PC can read: " + path));
        public ICanvas Chart(int width, int height) => new SkiaCanvas(width, height);
        public float TextWidth(string text, float px, bool bold) => SkiaCanvas.Width(text, px, bold);
    }

    sealed class SkiaPicture : IPicture
    {
        readonly SKBitmap b;
        internal SkiaPicture(SKBitmap b) { this.b = b; }
        public int Width => b.Width;
        public int Height => b.Height;
        public Color Pixel(int x, int y) { var c = b.GetPixel(x, y); return Color.FromArgb(c.Alpha, c.Red, c.Green, c.Blue); }
        public IPicture Small(int width, int height, Shrink how, double cropTop = 0)
        {
            int top = (int)(b.Height * cropTop); var to = new SKBitmap(width, height);
            using (var c = new SKCanvas(to)) using (var from = SKImage.FromBitmap(b))
                c.DrawImage(from, new SKRect(0, top, b.Width, b.Height), new SKRect(0, 0, width, height),
                    how == Shrink.Smooth ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear) : new SKSamplingOptions(SKFilterMode.Linear));
            return new SkiaPicture(to);
        }
        public byte[] Jpeg() { using (var data = b.Encode(SKEncodedImageFormat.Jpeg, 75)) return data.ToArray(); }   // (75: what Windows uses)
        public void Dispose() => b.Dispose();
    }

    sealed class SkiaCanvas : ICanvas
    {
        // (Segoe UI is Windows' own: the Lab's stand-in for it, as in its window)
        static readonly SKTypeface plain = Shipped("Regular"), bold = Shipped("Bold");
        static SKTypeface Shipped(string which) { using (var s = typeof(SkiaCanvas).Assembly.GetManifestResourceStream("Ltl.LtlSans-" + which + ".ttf")) return SKTypeface.FromStream(s); }
        // A line in pieces of one typeface each: Skia draws a box for a sign that a typeface lacks, where Windows takes it from another one.
        internal static List<(string Text, SKTypeface Face)> Pieces(string text, bool heavy)
        {
            var o = new List<(string, SKTypeface)>(); var own = heavy ? bold : plain;
            foreach (var r in text.EnumerateRunes())
            {
                var face = own.ContainsGlyph(r.Value) ? own : other.GetOrAdd((r.Value, heavy), k => SKFontManager.Default.MatchCharacter(null, heavy ? SKFontStyle.Bold : SKFontStyle.Normal, null, k.Item1) ?? own);
                if (o.Count > 0 && o[^1].Item2.Handle == face.Handle) o[^1] = (o[^1].Item1 + r, face); else o.Add((r.ToString(), face));
            }
            return o;
        }
        static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, bool), SKTypeface> other = new();
        readonly SKBitmap b; readonly SKCanvas c;
        internal SkiaCanvas(int width, int height) { b = new SKBitmap(width, height); c = new SKCanvas(b); c.Clear(new SKColor(18, 15, 24)); }

        static SKFont Font(float px, bool heavy) => new SKFont(heavy ? bold : plain, px);
        internal static float Width(string text, float px, bool heavy) => text.Split('\n').Max(l => Pieces(l.TrimEnd('\r'), heavy).Sum(p => { using (var f = new SKFont(p.Face, px)) return f.MeasureText(p.Text); })) + px / 3;
        static SKPaint Paint(string colour)
        {
            var k = ColorTranslator.FromHtml(colour); return new SKPaint { Color = new SKColor(k.R, k.G, k.B, k.A), IsAntialias = true };
        }
        static SKPaint Pen(string colour, float width) { var p = Paint(colour); p.Style = SKPaintStyle.Stroke; p.StrokeWidth = width; return p; }

        public void Fill(string colour, float x, float y, float w, float h) { using (var p = Paint(colour)) c.DrawRect(x, y, w, h, p); }
        public void Dot(string colour, float x, float y, float size) { using (var p = Paint(colour)) c.DrawOval(new SKRect(x, y, x + size, y + size), p); }
        public void Line(string colour, float width, float x1, float y1, float x2, float y2, bool dashed = false)
        {
            using (var p = Pen(colour, width)) using (var dash = dashed ? SKPathEffect.CreateDash(new[] { 3 * width, width }, 0) : null) { p.PathEffect = dash; c.DrawLine(x1, y1, x2, y2, p); }
        }
        public void Lines(string colour, float width, PointF[] points)
        {
            if (points == null || points.Length == 0) return;
            using (var p = Pen(colour, width)) using (var path = new SKPath())
            {
                p.StrokeJoin = SKStrokeJoin.Miter; path.MoveTo(points[0].X, points[0].Y);
                for (int i = 1; i < points.Length; i++) path.LineTo(points[i].X, points[i].Y);
                c.DrawPath(path, p);
            }
        }
        public void Text(string text, float x, float y, string colour, float points) => TextPx(text, x, y, colour, points * 96 / 72);
        public void TextPx(string text, float x, float y, string colour, float px, bool bold = false, bool right = false)
        {
            using (var f = Font(px, bold)) using (var p = Paint(colour))
            {
                if (right) x -= Width(text, px, bold);
                var line = f.Spacing;   // (a text may have several lines)
                foreach (var part in text.Split('\n')) { float at = x + px / 6; foreach (var (piece, face) in Pieces(part.TrimEnd('\r'), bold)) using (var g = new SKFont(face, px)) { c.DrawText(piece, at, y - f.Metrics.Ascent, SKTextAlign.Left, g, p); at += g.MeasureText(piece); } y += line; }
            }
        }
        public float TextWidth(string text, float px, bool bold = false) => Width(text, px, bold);
        public void Save(string path)
        {
            using (var data = b.Encode(SKEncodedImageFormat.Png, 100)) using (var file = File.Create(path)) data.SaveTo(file);
        }
        public void Dispose() { c.Dispose(); b.Dispose(); }
    }
}
