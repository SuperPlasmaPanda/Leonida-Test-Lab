// A picture of the game: its window's own content (App\Capture\capture-window.exe, right even when other windows cover
// it); if that can't be had, PrintWindow, and last the screen where it is.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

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
                            using (var img = new Bitmap(bmpFile)) { var cut = Cut(img, ZWin.ClientIn(h)); (cut ?? img).Save(path, ImageFormat.Jpeg); cut?.Dispose(); }
                            File.Delete(bmpFile); return;
                        }
                        try { if (!cp.HasExited) cp.Kill(); } catch { }
                        why = cp.HasExited && err.Wait(1000) && err.Result.Trim() != "" ? err.Result.Trim() : "the capture tool did not answer in 6 s";
                    }
                    try { File.Delete(bmpFile); } catch { }
                }
                var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                bool ofWindow = false; if (h != IntPtr.Zero && ZWin.GetWindowRect(h, out var rc) && rc.R - rc.L > 320) { b = new Rectangle(rc.L, rc.T, rc.R - rc.L, rc.B - rc.T); ofWindow = true; }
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
        static Bitmap Cut(Bitmap b, Rectangle client)
        {
            var g = ShotCrop.GameIn(new GdiPicture(b, false), client); if (g.Width < 16 || g.Height < 16) return null; if (g.X == 0 && g.Y == 0 && g.Width == b.Width && g.Height == b.Height) return null;
            return b.Clone(g, b.PixelFormat);
        }
    }
}
