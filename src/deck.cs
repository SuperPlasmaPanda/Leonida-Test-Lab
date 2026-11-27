// Leonida Test Lab: is this picture the benchmark's spot (the close view on the deck after
// loading, before the camera pulls back)? It is compared with reference pictures of that view
// (deck\deck-*.jpg, different builds' lighting) two ways, both unaffected by brightness:
//  - the picture's shape in grey (48x27, each brightness normalised), and
//  - where its edges are (64x36).
// The right sixth of the screen (money, phone messages) is left out. Both must match.
// Also: is a picture taken while the run is timed still one of the views the game shows when nobody
// plays (the deck, then the camera pulling back: deck\idle-*.jpg)? If not, the player was moved.
using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging;
public static class LabDeck {
    static List<double[]> refGray = new List<double[]>(), refEdge = new List<double[]>(), sceneGray = new List<double[]>(), sceneEdge = new List<double[]>();
    public const double SceneGrayMin = 0.70, SceneEdgeMin = 0.36;
    public const double GrayMin = 0.78, EdgeMin = 0.34;
    public static int References { get { return refGray.Count; } }
    // cropTop: the share of the picture's height to leave out at the top (a window's title bar).
    public static void AddReference(string path) { refGray.Add(Gray(path, 0)); refEdge.Add(Edges(path, 0)); AddScene(path); }
    public static void AddScene(string path) { sceneGray.Add(Gray(path, 0)); sceneEdge.Add(Edges(path, 0)); }
    static double[,] Small(string path, double cropTop, int w, int h) {
        using (var src = new Bitmap(path)) {
            int top = (int)(src.Height * cropTop);
            using (var dst = new Bitmap(w, h, PixelFormat.Format24bppRgb)) {
                using (var g = Graphics.FromImage(dst)) {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, w, h), new Rectangle(0, top, src.Width, src.Height - top), GraphicsUnit.Pixel);
                }
                var a = new double[h, w];
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { Color c = dst.GetPixel(x, y); a[y, x] = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B; }
                return a;
            }
        }
    }
    static double[] Norm(List<double> v) {
        double m = 0, s = 0; foreach (var x in v) m += x; m /= v.Count;
        foreach (var x in v) s += (x - m) * (x - m); s = Math.Sqrt(s / v.Count) + 1e-6;
        var r = new double[v.Count]; for (int i = 0; i < v.Count; i++) r[i] = (v[i] - m) / s; return r;
    }
    static double[] Gray(string path, double cropTop) {
        int w = 48, h = 27, keep = (int)(w * 0.8); var a = Small(path, cropTop, w, h); var v = new List<double>();
        for (int y = 0; y < h; y++) for (int x = 0; x < keep; x++) v.Add(a[y, x]);
        return Norm(v);
    }
    static double[] Edges(string path, double cropTop) {
        int w = 64, h = 36, keep = (int)(w * 0.8); var a = Small(path, cropTop, w, h); var m = new double[h, w]; double mean = 0;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
            double gx = (x > 0 && x < w - 1) ? a[y, x + 1] - a[y, x - 1] : 0, gy = (y > 0 && y < h - 1) ? a[y + 1, x] - a[y - 1, x] : 0;
            m[y, x] = Math.Sqrt(gx * gx + gy * gy); mean += m[y, x];
        }
        mean = mean / (w * h) + 1e-6; var v = new List<double>();
        for (int y = 0; y < h; y++) for (int x = 0; x < keep; x++) v.Add(Math.Sqrt(m[y, x] / mean));
        return Norm(v);
    }
    static double Best(double[] d, List<double[]> refs) { double best = -1; foreach (var r in refs) { double s = 0; for (int i = 0; i < d.Length; i++) s += d[i] * r[i]; best = Math.Max(best, s / d.Length); } return best; }
    // [grey match, edge match], each -1..1.
    public static double[] Score(string path, double cropTop) { return new double[] { Best(Gray(path, cropTop), refGray), Best(Edges(path, cropTop), refEdge) }; }
    public static bool IsDeck(string path, double cropTop) { var s = Score(path, cropTop); return s[0] >= GrayMin && s[1] >= EdgeMin; }
    // [grey, edge] against every view of the idle game (the deck and the camera pulling back).
    public static double[] SceneScore(string path, double cropTop) { return new double[] { Best(Gray(path, cropTop), sceneGray), Best(Edges(path, cropTop), sceneEdge) }; }
    public static bool InScene(string path, double cropTop) { var s = SceneScore(path, cropTop); return s[0] >= SceneGrayMin && s[1] >= SceneEdgeMin; }
}
