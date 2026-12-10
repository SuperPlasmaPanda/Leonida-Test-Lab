// Pictures are shown as the game alone: the game window's title bar and any black bars round the picture are cut off
// when a picture is shown. The stored pictures are never changed (the runner compares them with the reference pictures
// of the benchmark's spot).
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ltl
{
    static class GameCrop
    {
        // the game's part of a picture, as fractions of its width and height (so any decode size can use it)
        static readonly Dictionary<string, Rect> found = new Dictionary<string, Rect>(StringComparer.OrdinalIgnoreCase);

        static BitmapImage Load(string path, int width)
        {
            var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; if (width > 0) bi.DecodePixelWidth = width; bi.UriSource = new Uri(path); bi.EndInit(); bi.Freeze(); return bi;
        }
        public static Rect Area(string path, BitmapSource have = null)
        {
            lock (found) if (found.TryGetValue(path, out var r)) return r;
            var full = new Rect(0, 0, 1, 1);
            try
            {
                var src = have != null && have.PixelWidth >= 400 ? have : Load(path, 640);
                full = Find(src);
            }
            catch { }
            lock (found) found[path] = full;
            return full;
        }
        static Rect Find(BitmapSource src)
        {
            var b = new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0); int w = b.PixelWidth, h = b.PixelHeight;
            var px = new int[w * h]; b.CopyPixels(px, w * 4, 0);
            Func<int, int, int> lum = (x, y) => { int p = px[y * w + x]; return (((p >> 16) & 255) * 3 + ((p >> 8) & 255) * 6 + (p & 255)) / 10; };
            Func<int, int[]> row = y => { var v = new int[Math.Min(w, 160)]; for (int i = 0; i < v.Length; i++) v[i] = lum(i * w / v.Length, y); Array.Sort(v); return v; };
            // a title bar: the top row is one flat colour, and the rows under it keep that colour (text aside) for a few %
            int top = 0; var r0 = row(0);
            if (r0[r0.Length - 1] - r0[0] < 12)
            {
                int c0 = r0[r0.Length / 2], cap = (int)(h * 0.05) + 1, y = 1;
                while (y < cap) { var r = row(y); if (Math.Abs(r[r.Length / 2] - c0) > 10) break; y++; }
                if (y < cap && y >= (int)(h * 0.015)) top = y;
            }
            // black bars on any side (the window bigger than the picture)
            Func<int, bool> blackCol = x => { for (int y = top; y < h; y += Math.Max(1, h / 120)) if (lum(x, y) > 22) return false; return true; };
            Func<int, bool> blackRow = y => { for (int x = 0; x < w; x += Math.Max(1, w / 160)) if (lum(x, y) > 22) return false; return true; };
            int l = 0, rt = w - 1, bt = h - 1, tp = top;
            while (l < w * 0.2 && blackCol(l)) l++;
            while (rt > w * 0.8 && blackCol(rt)) rt--;
            while (bt > h * 0.8 && blackRow(bt)) bt--;
            while (tp < top + h * 0.2 && blackRow(tp)) tp++;
            if (rt - l < w / 2 || bt - tp < h / 2) return new Rect(0, top / (double)h, 1, 1 - top / (double)h);
            return new Rect(l / (double)w, tp / (double)h, (rt - l + 1) / (double)w, (bt - tp + 1) / (double)h);
        }
        // The picture decoded at this width, cut to the game.
        public static BitmapSource Pic(string path, int width)
        {
            var bi = Load(path, width);
            var a = Area(path, bi.PixelWidth >= 400 ? bi : null);
            if (a.Width >= 0.999 && a.Height >= 0.999) return bi;
            var rc = new Int32Rect((int)Math.Round(a.X * bi.PixelWidth), (int)Math.Round(a.Y * bi.PixelHeight), 0, 0);
            rc.Width = Math.Max(1, Math.Min(bi.PixelWidth - rc.X, (int)Math.Round(a.Width * bi.PixelWidth)));
            rc.Height = Math.Max(1, Math.Min(bi.PixelHeight - rc.Y, (int)Math.Round(a.Height * bi.PixelHeight)));
            var cb = new CroppedBitmap(bi, rc); cb.Freeze(); return cb;
        }
    }
}
