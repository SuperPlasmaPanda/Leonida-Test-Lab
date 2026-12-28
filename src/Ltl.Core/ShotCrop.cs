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
        public static Rectangle GameIn(IPicture b, Rectangle client)
        {
            var r = new Rectangle(0, 0, b.Width, b.Height);
            if (client.Width > 320 && client.Height > 180) { var keep = r; r.Intersect(client); if (r.Width < 320 || r.Height < 180) r = keep; }   // (a client area off the picture: the whole picture)
            Func<int, int, int> lum = (x, y) => { var c = b.Pixel(x, y); return (c.R * 3 + c.G * 6 + c.B) / 10; };
            Func<int, bool> blackCol = x => { for (int y = r.Top; y < r.Bottom; y += Math.Max(1, r.Height / 120)) if (lum(x, y) > 22) return false; return true; };
            Func<int, bool> blackRow = y => { for (int x = r.Left; x < r.Right; x += Math.Max(1, r.Width / 160)) if (lum(x, y) > 22) return false; return true; };
            int l = r.Left, rt = r.Right - 1, tp = r.Top, bt = r.Bottom - 1;
            while (l < r.Left + r.Width * 0.2 && blackCol(l)) l++;
            while (rt > r.Right - r.Width * 0.2 && blackCol(rt)) rt--;
            while (tp < r.Top + r.Height * 0.2 && blackRow(tp)) tp++;
            while (bt > r.Bottom - r.Height * 0.2 && blackRow(bt)) bt--;
            // (a dark picture, a black loading screen, is not all bars: black as far as was looked from every side, and only the client area is cut)
            if (l >= r.Left + r.Width * 0.2 && rt <= r.Right - r.Width * 0.2 && tp >= r.Top + r.Height * 0.2 && bt <= r.Bottom - r.Height * 0.2) return r;
            return new Rectangle(l, tp, rt - l + 1, bt - tp + 1);
        }
        // Where in the window the game's picture is, when the window has another shape than what the game draws: all of it (stretched), or
        // between black bars. A dark street is no bar: every point looked at has to be black, on both sides.
        internal static Rectangle Shown(IPicture b, Rectangle window, Size drawn)
        {
            double k = Math.Min((double)window.Width / drawn.Width, (double)window.Height / drawn.Height); int w = (int)Math.Round(drawn.Width * k), h = (int)Math.Round(drawn.Height * k);
            if (window.Width - w < 8 && window.Height - h < 8) return window;
            var middle = new Rectangle(window.X + (window.Width - w) / 2, window.Y + (window.Height - h) / 2, w, h); var clear = Rectangle.Inflate(middle, 2, 2);
            for (int y = window.Top; y < window.Bottom; y += Math.Max(1, window.Height / 120)) for (int x = window.Left; x < window.Right; x += Math.Max(1, window.Width / 160))
                if (!clear.Contains(x, y)) { var c = b.Pixel(x, y); if (c.R + c.G + c.B > 6) return window; }
            return middle;
        }
        // What to leave out at the top when comparing a stored shot: 0.04 for one taken before 13 Dec 2026 (a title bar:
        // its top row one flat colour), 0 for one cut to the game.
        public static double TopOf(string path)
        {
            try { using (var b = Os.Pictures.Open(path)) { int lo = 255, hi = 0; for (int x = 0; x < b.Width; x += Math.Max(1, b.Width / 160)) { var c = b.Pixel(x, 0); int v = (c.R * 3 + c.G * 6 + c.B) / 10; lo = Math.Min(lo, v); hi = Math.Max(hi, v); } return hi - lo < 12 && lo > 22 ? 0.04 : 0; } }
            catch { return 0.04; }
        }
    }
}