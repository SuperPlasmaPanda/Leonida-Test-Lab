// Pictures read and charts drawn with Windows' own drawing library (GDI+).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace Ltl
{
    public sealed class WindowsPictures : IPictures
    {
        public IPicture Open(string path) => new GdiPicture(new Bitmap(path), true);
        public ICanvas Chart(int width, int height) => new GdiCanvas(width, height);
        public float TextWidth(string text, float px, bool bold)
        {
            using (var probe = new Bitmap(1, 1)) using (var g = Graphics.FromImage(probe)) return GdiCanvas.Width(g, text, px, bold);
        }
    }

    public sealed class GdiPicture : IPicture
    {
        readonly Bitmap b; readonly bool own;   // (own: let go of with this)
        public GdiPicture(Bitmap b, bool own) { this.b = b; this.own = own; }
        public int Width => b.Width;
        public int Height => b.Height;
        public Color Pixel(int x, int y) => b.GetPixel(x, y);
        public IPicture Small(int w, int h, Shrink how, double cropTop = 0)
        {
            if (how == Shrink.Plain && cropTop == 0) return new GdiPicture(new Bitmap(b, w, h), true);
            int top = (int)(b.Height * cropTop); var to = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(to))
            {
                if (how == Shrink.Smooth) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.HighQuality; }
                g.DrawImage(b, new Rectangle(0, 0, w, h), new Rectangle(0, top, b.Width, b.Height - top), GraphicsUnit.Pixel);
            }
            return new GdiPicture(to, true);
        }
        public byte[] Jpeg() { using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Jpeg); return ms.ToArray(); } }
        public void Dispose() { if (own) b.Dispose(); }
    }

    sealed class GdiCanvas : ICanvas
    {
        readonly Bitmap b; readonly Graphics g;
        internal GdiCanvas(int width, int height)
        {
            b = new Bitmap(width, height); g = Graphics.FromImage(b);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; g.Clear(Color.FromArgb(18, 15, 24));
        }
        static Color C(string hex) => ColorTranslator.FromHtml(hex);
        // The Lab's own letters, as in its window and on Linux; a text with a sign they lack (arrows and what comes after them) in Segoe UI.
        static readonly PrivateFontCollection own = Own();
        static PrivateFontCollection Own()
        {
            var all = new PrivateFontCollection();
            foreach (var which in new[] { "Regular", "Bold" })
                using (var s = typeof(GdiCanvas).Assembly.GetManifestResourceStream("Ltl.LtlSans-" + which + ".ttf"))
                {
                    var b = new byte[s.Length]; s.ReadExactly(b); var at = System.Runtime.InteropServices.Marshal.AllocCoTaskMem(b.Length);   // (GDI+ reads it as long as the program runs)
                    System.Runtime.InteropServices.Marshal.Copy(b, 0, at, b.Length); all.AddMemoryFont(at, b.Length);
                }
            return all;
        }
        static Font Face(string s, float size, bool bold, GraphicsUnit unit)
        {
            var style = bold ? FontStyle.Bold : FontStyle.Regular; foreach (var c in s) if (c >= 0x2190) return new Font("Segoe UI", size, style, unit);
            return new Font(own.Families[0], size, style, unit);
        }
        internal static string FaceOf(string s) { using (var f = Face(s, 12, false, GraphicsUnit.Pixel)) return f.FontFamily.Name; }
        static Font Px(string s, float px, bool bold) => Face(s, px, bold, GraphicsUnit.Pixel);
        internal static float Width(Graphics g, string s, float px, bool bold) { using (var f = Px(s, px, bold)) return g.MeasureString(s, f).Width; }

        public void Fill(string colour, float x, float y, float w, float h) { using (var br = new SolidBrush(C(colour))) g.FillRectangle(br, x, y, w, h); }
        public void Dot(string colour, float x, float y, float size) { using (var br = new SolidBrush(C(colour))) g.FillEllipse(br, x, y, size, size); }
        public void Line(string colour, float width, float x1, float y1, float x2, float y2, bool dashed = false)
        {
            using (var p = new Pen(C(colour), width)) { if (dashed) p.DashStyle = DashStyle.Dash; g.DrawLine(p, x1, y1, x2, y2); }
        }
        public void Lines(string colour, float width, PointF[] points) { using (var p = new Pen(C(colour), width)) g.DrawLines(p, points); }
        public void Text(string s, float x, float y, string colour, float points)
        {
            using (var f = Face(s, points, false, GraphicsUnit.Point)) using (var br = new SolidBrush(C(colour))) g.DrawString(s, f, br, x, y);
        }
        public void TextPx(string s, float x, float y, string colour, float px, bool bold = false, bool right = false)
        {
            using (var f = Px(s, px, bold)) using (var br = new SolidBrush(C(colour))) { if (right) x -= g.MeasureString(s, f).Width; g.DrawString(s, f, br, x, y); }
        }
        public float TextWidth(string s, float px, bool bold = false) => Width(g, s, px, bold);
        // (through a file of our own: GDI+ takes no path of 260 letters or more)
        public void Save(string path) { using (var f = File.Create(path)) b.Save(f, ImageFormat.Png); }
        public void Dispose() { g.Dispose(); b.Dispose(); }
    }
}
