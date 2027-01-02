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
        // The size a picture has to be shown at when the window squeezes it (a 16:9 game over a whole 4:3 screen): as the game drew it, and no side
        // smaller than in the window. Empty: it has its shape. Bars with something small on them, an fps counter, are not a squeezed picture.
        internal static Size Unsqueezed(IPicture b, Rectangle shown, Size drawn)
        {
            if (drawn.IsEmpty) return Size.Empty; double want = (double)drawn.Width / drawn.Height, has = (double)shown.Width / shown.Height; if (Math.Abs(want / has - 1) < 0.02) return Size.Empty;
            int w = want > has ? shown.Width : (int)(shown.Height * want), h = want > has ? (int)(shown.Width / want) : shown.Height; var middle = new Rectangle(shown.X + (shown.Width - w) / 2, shown.Y + (shown.Height - h) / 2, w, h); int points = 0, lit = 0;
            for (int y = shown.Top; y < shown.Bottom; y += Math.Max(1, shown.Height / 120)) for (int x = shown.Left; x < shown.Right; x += Math.Max(1, shown.Width / 160))
                if (!middle.Contains(x, y)) { points++; var c = b.Pixel(x, y); if (c.R + c.G + c.B > 6) lit++; }
            if (lit * 2 < points) return Size.Empty;
            int Even(double n) => (int)Math.Round(n / 2) * 2; return want > has ? new Size(Even(shown.Height * want), Even(shown.Height)) : new Size(Even(shown.Width), Even(shown.Width / want));
        }
        // Whether nothing is drawn yet: a loading screen, maybe with an fps counter on it, shows no bars that could be told from it.
        internal static bool Dark(IPicture b, Rectangle r)
        {
            int points = 0, lit = 0;
            for (int y = r.Top; y < r.Bottom; y += Math.Max(1, r.Height / 120)) for (int x = r.Left; x < r.Right; x += Math.Max(1, r.Width / 160)) { points++; var c = b.Pixel(x, y); if (c.R + c.G + c.B > 6) lit++; }
            return lit * 4 < points;
        }
        // How a film of a whole window becomes one of the game's picture: what is kept of it, and the size that is shown at. Null: as it is.
        // Even numbers, for a video's colors are kept for two by two points.
        internal static (Rectangle Keep, Size As)? Shape(IPicture b, Size drawn)
        {
            var whole = new Rectangle(0, 0, b.Width, b.Height); if (drawn.IsEmpty || whole.Size == drawn) return null; var shown = Shown(b, whole, drawn);
            if (shown != whole) { int x = (shown.X + 1) & ~1, y = (shown.Y + 1) & ~1; var keep = new Rectangle(x, y, (shown.Right - x) & ~1, (shown.Bottom - y) & ~1); return (keep, keep.Size); }
            var size = Unsqueezed(b, whole, drawn); return size.IsEmpty ? null : (whole, size);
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