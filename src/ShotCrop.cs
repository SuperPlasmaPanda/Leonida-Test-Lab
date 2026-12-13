// A screenshot is stored as the game's picture alone: the window's title bar and borders, and any black bars round the
// picture (a window bigger than the picture), are cut off when it is taken. The reference pictures of the benchmark's
// spot are the game alone too, so a stored shot is compared as it is.
using System;
using System.Drawing;

namespace Ltl
{
    public static class ShotCrop
    {
        // The game's part of a whole-window picture: the client area (when known), then black bars cut off.
        public static Rectangle GameIn(Bitmap b, Rectangle client)
        {
            var r = new Rectangle(0, 0, b.Width, b.Height);
            if (client.Width > 320 && client.Height > 180) { var keep = r; r.Intersect(client); if (r.Width < 320 || r.Height < 180) r = keep; }   // (a client area off the picture: the whole picture)
            Func<int, int, int> lum = (x, y) => { var c = b.GetPixel(x, y); return (c.R * 3 + c.G * 6 + c.B) / 10; };
            Func<int, bool> blackCol = x => { for (int y = r.Top; y < r.Bottom; y += Math.Max(1, r.Height / 120)) if (lum(x, y) > 22) return false; return true; };
            Func<int, bool> blackRow = y => { for (int x = r.Left; x < r.Right; x += Math.Max(1, r.Width / 160)) if (lum(x, y) > 22) return false; return true; };
            int l = r.Left, rt = r.Right - 1, tp = r.Top, bt = r.Bottom - 1;
            while (l < r.Left + r.Width * 0.2 && blackCol(l)) l++;
            while (rt > r.Right - r.Width * 0.2 && blackCol(rt)) rt--;
            while (tp < r.Top + r.Height * 0.2 && blackRow(tp)) tp++;
            while (bt > r.Bottom - r.Height * 0.2 && blackRow(bt)) bt--;
            // (a dark picture, a black loading screen, is not all bars: then only the client area is cut)
            if (rt - l < r.Width / 2 || bt - tp < r.Height / 2) return r;
            return new Rectangle(l, tp, rt - l + 1, bt - tp + 1);
        }
        // What to leave out at the top when comparing a stored shot: 0.04 for one taken before 13 Dec 2026 (a title bar:
        // its top row one flat colour), 0 for one cut to the game.
        public static double TopOf(string path)
        {
            try { using (var b = new Bitmap(path)) { int lo = 255, hi = 0; for (int x = 0; x < b.Width; x += Math.Max(1, b.Width / 160)) { var c = b.GetPixel(x, 0); int v = (c.R * 3 + c.G * 6 + c.B) / 10; lo = Math.Min(lo, v); hi = Math.Max(hi, v); } return hi - lo < 12 && lo > 22 ? 0.04 : 0; } }
            catch { return 0.04; }
        }
        public static Bitmap Cut(Bitmap b, Rectangle client)
        {
            var g = GameIn(b, client); if (g.Width < 16 || g.Height < 16) return null; if (g.X == 0 && g.Y == 0 && g.Width == b.Width && g.Height == b.Height) return null;
            return b.Clone(g, b.PixelFormat);
        }
    }
}