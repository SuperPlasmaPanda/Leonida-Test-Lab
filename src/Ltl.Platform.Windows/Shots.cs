// A picture of the game: its window's own content (App\Capture\capture-window.exe, right even when other windows cover
// it); if that can't be had, PrintWindow, and last the screen where it is.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace Ltl
{
    static class Shots
    {
        public static void Save(int pid, string path, Action<Action> withoutOverlay, Action<string> say, Action<string> error)
        {
            try
            {
                var h = ZWin.Largest((uint)pid);
                // First the window's own picture (Data\App\Capture\capture-window.exe, built from tools\ltl-capture: Windows'
                // window capture, right also when another window covers the game); else PrintWindow, else the screen.
                var tool = Path.Combine(Lab.AppDir, @"Capture\capture-window.exe"); string why = File.Exists(tool) ? null : "no capture tool in Data\\App\\Capture";
                if (h != IntPtr.Zero && File.Exists(tool))
                {
                    var bmpFile = path + ".capture.bmp";
                    using (var cp = Process.Start(new ProcessStartInfo(tool, $"{h.ToInt64()} \"{bmpFile}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true }))
                    {
                        var err = cp.StandardError.ReadToEndAsync();
                        if (cp.WaitForExit(6000) && cp.ExitCode == 0 && File.Exists(bmpFile))
                        {
                            using (var img = new Bitmap(bmpFile)) { var cut = Cut(img, ZWin.ClientIn(h, true)); (cut ?? img).Save(path, ImageFormat.Jpeg); cut?.Dispose(); }
                            File.Delete(bmpFile); return;
                        }
                        try { if (!cp.HasExited) cp.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                        why = cp.HasExited && err.Wait(1000) && err.Result.Trim() != "" ? err.Result.Trim() : "the capture tool did not answer in 6 s";
                    }
                    try { File.Delete(bmpFile); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
                var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                bool ofWindow = false; if (h != IntPtr.Zero && ZWin.GetWindowRect(h, out var rc) && rc.R - rc.L > 320 && rc.B - rc.T > 0) { b = new Rectangle(rc.L, rc.T, rc.R - rc.L, rc.B - rc.T); ofWindow = true; }
                using (var bmp = new Bitmap(b.Width, b.Height)) using (var g = Graphics.FromImage(bmp))
                {
                    bool printed = false;
                    if (h != IntPtr.Zero)
                    {
                        // (a window that is not answering, a game busy compiling for one, would hold PrintWindow, and with it the whole run, until it answers: the screen is copied instead)
                        if (!ZWin.IsHungAppWindow(h)) { var hdc = g.GetHdc(); try { printed = ZWin.PrintWindow(h, hdc, 2); } finally { g.ReleaseHdc(hdc); } }
                        if (printed)
                        {
                            // (a window that cannot be printed comes out all black or all white, XCL's for one: the screen is copied instead)
                            int dark = 0, white = 0, n = 0;
                            for (int y = (int)(b.Height * 0.2); y < b.Height; y += Math.Max(1, b.Height / 12)) for (int x = 0; x < b.Width; x += Math.Max(1, b.Width / 16)) { var c = bmp.GetPixel(x, y); n++; if (c.R + c.G + c.B < 15) dark++; else if (c.R + c.G + c.B > 750) white++; }
                            if (n > 0 && ((double)dark / n > 0.95 || (double)white / n > 0.98)) printed = false;
                        }
                    }
                    // (the screen is copied only while the game is the window in front: behind another window it would be a
                    //  picture of the person's own programs. Then there is no picture, and one line in the errors.)
                    if (!printed && why != null) say($"screenshot {Path.GetFileName(path)}: the screen copied ({why}), the overlay hidden for it");   // (rare once the window capture waits past black frames; each one is a blink of the overlay)
                    if (!printed) { if (h != IntPtr.Zero && ZWin.GetForegroundWindow() == h) withoutOverlay(() => g.CopyFromScreen(b.Location, Point.Empty, b.Size)); else { error($"screenshot {Path.GetFileName(path)}: the game's window could not be captured ({why ?? "no game window"}; then black, white or not answering) and it is not in front: no picture"); return; } }
                    // (the game's picture alone here too: the window's title bar, borders and black bars cut, as from capture-window)
                    var cut = Cut(bmp, ofWindow ? ZWin.ClientIn(h) : Rectangle.Empty);
                    (cut ?? bmp).Save(path, ImageFormat.Jpeg); cut?.Dispose();
                }
            }
            catch (Exception e) { error($"screenshot {Path.GetFileName(path)}: {e.Message}"); }
        }
        // The game's own frame, out of the Lab's card timer in it (timer/picture.h): in the size the game draws, whatever the window makes of it.
        // null: no such timer is in the game (TIMER=0), the window is captured. false: it was asked and there is none (why).
        static bool? Own(int pid, string bmp, Func<int> moment, out string why)
        {
            why = null; MemoryMappedFile block; try { block = MemoryMappedFile.OpenExisting("Local\\LTL-picture-" + pid); } catch (FileNotFoundException) { return null; }
            using (block) using (var v = block.CreateViewAccessor())
            {
                if (v.ReadInt32(4) != 0x504C544C) return null;   // "LTLP": it is ready
                var path = Encoding.Unicode.GetBytes(Path.GetFullPath(bmp) + "\0"); if (path.Length > 2000) return null;
                v.Write(0, 0); v.WriteArray(16, path, 0, path.Length); int limitMs = moment(); if (limitMs <= 0) { why = "its moment was missed"; return false; }
                v.Write(0, 1); for (var t = Stopwatch.StartNew(); v.ReadInt32(0) is 1 or 2 && t.ElapsedMilliseconds < limitMs;) System.Threading.Thread.Sleep(2);
                int state = v.ReadInt32(0); if (state == 3) return true;
                var said = new byte[512]; v.ReadArray(2048, said, 0, said.Length); why = state == 4 ? Encoding.UTF8.GetString(said).Split('\0')[0] : $"the game gave no picture in {limitMs} ms"; if (state == 1) v.Write(0, 0); return false;
            }
        }
        // Only by the window's own content: what a picture is laid over another for has to be the game's alone. Cut to the window's inside and no
        // further (Cut takes black edges away too: a dark street would be cut otherwise in each build, and the pictures no longer fit).
        public static Action Keep(int pid, string png, Size drawn, Func<int> moment, out string why)
        {
            var bmp = png + ".bmp"; if (Own(pid, bmp, moment, out why) is bool own) return !own ? null : () => { using (var b = new Bitmap(bmp)) using (var game = b.Clone(new Rectangle(0, 0, b.Width, b.Height), PixelFormat.Format24bppRgb)) game.Save(png, ImageFormat.Png); File.Delete(bmp); };
            var h = ZWin.Largest((uint)pid); var tool = Path.Combine(Lab.AppDir, @"Capture\capture-window.exe");
            if (h == IntPtr.Zero || !File.Exists(tool)) { why = h == IntPtr.Zero ? "the game has no window" : "no capture tool in Data\\App\\Capture"; return null; }
            using (var cp = Process.Start(new ProcessStartInfo(tool, $"{h.ToInt64()} \"{bmp}\" when-told") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true }))
            {
                // (it starts up and captures while there is time: its first frame takes 0.2 s or 1.5 s, and the cars drive on)
                int limitMs = moment(); try { cp.StandardInput.WriteLine(); cp.StandardInput.Flush(); } catch (IOException gone) { Diagnostics.Skipped(gone); }
                if (!cp.WaitForExit(Math.Max(0, limitMs)))
                {
                    try { cp.Kill(); cp.WaitForExit(1000); File.Delete(bmp); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    why = $"the capture tool did not answer in {limitMs} ms"; return null;
                }
                else if (cp.ExitCode != 0 || !File.Exists(bmp)) { why = "the window could not be captured"; return null; }
            }
            why = null; var inside = ZWin.ClientIn(h, true);
            return () =>
            {
                using (var all = new Bitmap(bmp))
                {
                    var part = Rectangle.Intersect(inside, new Rectangle(0, 0, all.Width, all.Height)); if (part.Width < 16 || part.Height < 16) part = new Rectangle(0, 0, all.Width, all.Height);
                    // (a 16:9 picture that fills a 4:3 screen: back to its own shape and size, or the pictures of another screen would be others)
                    if (!drawn.IsEmpty && part.Size != drawn) using (var g = new GdiPicture(all, false)) part = ShotCrop.Shown(g, part, drawn); else drawn = part.Size;
                    using (var game = new Bitmap(drawn.Width, drawn.Height, PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(game)) using (var edge = new ImageAttributes())
                        {
                            g.InterpolationMode = part.Size == drawn ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; edge.SetWrapMode(WrapMode.TileFlipXY);
                            g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(all, new Rectangle(Point.Empty, drawn), part.X, part.Y, part.Width, part.Height, GraphicsUnit.Pixel, edge);
                        }
                        using (var f = File.Create(png)) game.Save(f, ImageFormat.Png);
                    }
                }
                File.Delete(bmp);
            };
        }
        static Bitmap Cut(Bitmap b, Rectangle client)
        {
            var g = ShotCrop.GameIn(new GdiPicture(b, false), client); if (g.Width < 16 || g.Height < 16) return null; if (g.X == 0 && g.Y == 0 && g.Width == b.Width && g.Height == b.Height) return null;
            return b.Clone(g, b.PixelFormat);
        }
    }
}
