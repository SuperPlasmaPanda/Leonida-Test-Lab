// Pictures are shown as the game alone: the game window's title bar and any black bars round the picture are cut off
// when a picture is shown. The stored pictures are never changed (the runner compares them with the reference pictures
// of the benchmark's spot).
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ltl
{
    static class GameCrop
    {
        // the game's part of a picture, as fractions of its width and height (so any decode size can use it)
        static readonly Dictionary<string, (long at, Rect part)> found = new Dictionary<string, (long at, Rect part)>(StringComparer.OrdinalIgnoreCase);

        public static Rect Area(string path, BitmapSource have = null)
        {
            long at = 0; try { at = File.GetLastWriteTimeUtc(path).Ticks; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            lock (found) if (found.TryGetValue(path, out var r) && r.at == at) return r.part;   // (a card's picture is written anew at the same path)
            var full = new Rect(0, 0, 1, 1);
            try
            {
                var src = have != null && have.PixelWidth >= 400 ? have : Paint.Picture(path, 640);
                full = Find(src);
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            lock (found) found[path] = (at, full);
            return full;
        }
        static Rect Find(BitmapSource src)
        {
            int w = src.PixelWidth, h = src.PixelHeight; var px = Paint.Pixels(src);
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
            var bi = Paint.Picture(path, width);
            var a = Area(path, bi.PixelWidth >= 400 ? bi : null);
            if (a.Width >= 0.999 && a.Height >= 0.999) return bi;
            int x = (int)Math.Round(a.X * bi.PixelWidth), y = (int)Math.Round(a.Y * bi.PixelHeight);
            return Paint.Cut(bi, x, y, Math.Max(1, Math.Min(bi.PixelWidth - x, (int)Math.Round(a.Width * bi.PixelWidth))), Math.Max(1, Math.Min(bi.PixelHeight - y, (int)Math.Round(a.Height * bi.PixelHeight))));
        }
    }
}
