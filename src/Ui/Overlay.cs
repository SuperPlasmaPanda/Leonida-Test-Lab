// The overlay while playing: a small see-through box of the Test Lab's own over the game's corner, never during a
// benchmark. Off, Small (fps and 1% low) or Detailed (also what holds the frame back, video memory and its trend, the last
// stutter and its cause, and with the Lab hook the heaviest game phase on the card and game frames against frames shown).
// Ctrl+Shift+O cycles Off > Small > Detailed while playing and remembers it (Settings > Overlay while playing).
// The frames come from PresentMon (the helper, as for benchmarks), so the numbers are the benchmarks' numbers.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ltl
{
    // The overlay's rules, apart from the window (the regression checks call these).
    public static class OverlayMath
    {
        // What holds the frame back, by PresentMon's busy times over the last second: the same rule as a run's analysis
        // (one side more than 15% busier than the other), and the frame limit when neither is near the frame's time.
        public static string HeldBackBy(double frameMs, double cpuMs, double gpuMs)
        {
            if (frameMs <= 0 || double.IsNaN(cpuMs) || double.IsNaN(gpuMs)) return null;
            if (cpuMs < 0.8 * frameMs && gpuMs < 0.8 * frameMs) return "the frame limit";
            if (gpuMs > cpuMs * 1.15) return "graphics card";
            if (cpuMs > gpuMs * 1.15) return "CPU";
            return "CPU and graphics card equally";
        }

        // Why one frame took long: what the build said it was doing (with the hook), else memory, else which side was busy.
        public static string StutterCause(bool compiling, bool loading, double vramFrac, double cpuMs, double gpuMs)
        {
            if (compiling) return "shader compile";
            if (loading) return "loading";
            if (vramFrac >= 0.97) return "video memory full";
            if (!double.IsNaN(gpuMs) && !double.IsNaN(cpuMs) && gpuMs > cpuMs * 1.15) return "graphics card spike";
            return "CPU stall";
        }

        // 1% low as benchmarks count it: 1000 over the 99th percentile frame time.
        public static double Low1(IList<double> ms)
        {
            if (ms.Count < 10) return double.NaN;
            var s = ms.OrderBy(v => v).ToArray(); return 1000 / s[Math.Min(s.Length - 1, (int)Math.Floor(s.Length * 0.99))];
        }
    }

    // PresentMon's live file, read as it grows.
    sealed class LiveFrames
    {
        public struct F { public double T, Ms, Cpu, Gpu; }
        readonly string path; long pos; string partial = ""; Encoding enc = Encoding.UTF8; int iT = -1, iMs = -1, iCpu = -1, iGpu = -1;
        public readonly List<F> Frames = new List<F>();   // (the last 60 s)
        public LiveFrames(string path) { this.path = path; }

        // New frames since the last call; false when the file is not there yet.
        public bool Update(List<F> added)
        {
            if (!File.Exists(path)) return false;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length < pos) { pos = 0; partial = ""; iT = -1; }
                fs.Seek(pos, SeekOrigin.Begin); var buf = new byte[fs.Length - pos]; int got = fs.Read(buf, 0, buf.Length);
                // PresentMon writes its standard output as UTF-16 (with its mark): whole characters only, then
                int skip = 0;
                if (pos == 0 && got >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) { enc = Encoding.Unicode; skip = 2; }
                if (enc == Encoding.Unicode) got -= (got - skip) % 2;
                pos += got;
                var text = partial + enc.GetString(buf, skip, got - skip); int last = text.LastIndexOf('\n');
                partial = last < 0 ? text : text.Substring(last + 1); if (last < 0) return true;
                foreach (var raw in text.Substring(0, last).Split('\n'))
                {
                    var l = raw.TrimEnd('\r').Trim('\uFEFF'); if (l == "") continue; var c = l.Split(',');
                    if (iT < 0) { var h = c.ToList(); iT = h.IndexOf("TimeInMs"); iMs = h.IndexOf("MsBetweenPresents"); iCpu = h.IndexOf("MsCPUBusy"); iGpu = h.IndexOf("MsGPUBusy"); if (iT < 0) iT = h.IndexOf("TimeInSeconds"); continue; }
                    if (c.Length <= Math.Max(iT, iMs)) continue;
                    double N(int i) => i >= 0 && i < c.Length && double.TryParse(c[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
                    var f = new F { T = N(iT), Ms = N(iMs), Cpu = N(iCpu), Gpu = N(iGpu) }; if (!(f.Ms > 0)) continue;
                    Frames.Add(f); added?.Add(f);
                }
            }
            if (Frames.Count > 0) { var cut = Frames[Frames.Count - 1].T - 60000; int drop = Frames.FindIndex(x => x.T >= cut); if (drop > 0) Frames.RemoveRange(0, drop); }
            return true;
        }
        public IEnumerable<F> Last(double ms) { if (Frames.Count == 0) return Enumerable.Empty<F>(); var from = Frames[Frames.Count - 1].T - ms; return Frames.Where(x => x.T >= from); }
    }

    public partial class MainUi
    {
        Overlay overlay;
        public static string OverlayMode => Lab.Get("Overlay", "off");

        // Play started: the overlay's (hidden) window and its key, for as long as the game runs.
        void OverlayStart(Process game) { try { overlay?.Close(); overlay = new Overlay(game); } catch (Exception ex) { Runner.Event("overlay: not started: " + ex.Message); } }
        void OverlayStop() { try { overlay?.Close(); } catch { } overlay = null; }
    }

    sealed class Overlay : Window
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        const int HotId = 0x4C54, GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000;

        readonly Process game; readonly int pid; readonly StackPanel lines = new StackPanel();
        readonly DispatcherTimer tick; Thread reader; volatile bool closing; volatile string[] text = new string[0];
        bool liveAsked, liveOk; string hiddenWhy = "";

        public Overlay(Process game)
        {
            this.game = game; pid = game.Id;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize; Focusable = false; IsHitTestVisible = false;
            Content = new Border { Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x12, 0x0F, 0x18)), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 7), Child = lines };
            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE);
                RegisterHotKey(h, HotId, 0x2 | 0x4 | 0x4000, 0x4F);   // Ctrl+Shift+O (no repeat)
                HwndSource.FromHwnd(h).AddHook((IntPtr hw, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
                {
                    if (msg == 0x0312 && wp.ToInt32() == HotId) { Cycle(); handled = true; }
                    return IntPtr.Zero;
                });
            };
            Closed += (s, e) => { closing = true; try { UnregisterHotKey(new WindowInteropHelper(this).Handle, HotId); } catch { } if (liveAsked) try { Helper.Request("live_stop", new string[0], 5000); } catch { } };
            Opacity = 0; Show(); Hide();   // (made now so its key works; shown when the mode is on and the game is in front)
            tick = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
            tick.Tick += (s, e) => Place(); tick.Start();
            reader = new Thread(Read) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "overlay" }; reader.Start();
        }

        void Cycle()
        {
            var next = MainUi.OverlayMode == "off" ? "small" : MainUi.OverlayMode == "small" ? "detailed" : "off";
            Lab.Set("Overlay", next); Runner.Event("overlay: " + next + " (Ctrl+Shift+O)");
        }

        // Over the game's top left corner while it is in front and the mode is on; hidden otherwise.
        void Place()
        {
            if (closing) { tick.Stop(); return; }
            IntPtr gw = IntPtr.Zero; try { game.Refresh(); if (game.HasExited) { Close(); return; } gw = ZWin.Largest((uint)pid); } catch { }   // (the game's own window: VODKA puts a larger black, untitled backdrop behind it, and that is often MainWindowHandle)
            // Shown while the game is in front, or while what is in front is on another screen (playing on one screen
            // with a chat on another): never over another window on the game's own screen.
            var fg = GetForegroundWindow(); GetWindowThreadProcessId(fg, out int fgPid);
            bool front = fgPid == pid || (fg != IntPtr.Zero && gw != IntPtr.Zero && MonitorFromWindow(fg, 2) != MonitorFromWindow(gw, 2));
            string why = MainUi.OverlayMode == "off" ? null : gw == IntPtr.Zero ? "the game has no window yet" : IsIconic(gw) ? "the game is minimized" : !front ? "another window is in front on the game's screen" : text.Length == 0 ? "no readings yet" : null;
            if (why != hiddenWhy) { if (MainUi.OverlayMode != "off") Runner.Event(why == null ? "overlay: shown" : "overlay: hidden: " + why); hiddenWhy = why; }
            bool show = MainUi.OverlayMode != "off" && why == null;
            if (!show) { if (IsVisible) Hide(); return; }
            var t = text; if (lines.Children.Count != t.Length || !lines.Children.OfType<TextBlock>().Select(b => b.Text).SequenceEqual(t)) Fill(t);
            var p = new POINT(); ClientToScreen(gw, ref p); var dpi = VisualTreeHelper.GetDpi(this);
            Left = p.X / dpi.DpiScaleX + 12; Top = p.Y / dpi.DpiScaleY + 12; Opacity = 1;
            if (!IsVisible) Show();
        }

        void Fill(string[] t)
        {
            lines.Children.Clear();
            for (int i = 0; i < t.Length; i++)
                lines.Children.Add(new TextBlock { Text = t[i], FontFamily = new FontFamily("Segoe UI"), FontSize = i == 0 ? 15 : 12.5, FontWeight = i == 0 ? FontWeights.SemiBold : FontWeights.Normal, Foreground = new SolidColorBrush(i == 0 ? Color.FromRgb(0xEE, 0xE8, 0xF2) : Color.FromRgb(0xC9, 0xC1, 0xD6)), Margin = new Thickness(0, i == 0 ? 0 : 2, 0, 0) });
        }

        // The readings, four times a second, off the window's thread.
        void Read()
        {
            var live = new LiveFrames(Lab.R("live-presentmon.csv")); HookReader hook = null; DateTime hookTry = DateTime.MinValue, vramAt = DateTime.MinValue;
            double vram = -1, cardMb = 0; var vramHist = new Queue<KeyValuePair<DateTime, double>>(); HookSnapshot snap = null;
            DateTime? stutterAt = null; string stutterWhy = null; var added = new List<LiveFrames.F>();
            try { cardMb = Gpu.GameCard(pid)?.VramMb ?? 0; } catch { }
            try
            {
                while (!closing)
                {
                    Thread.Sleep(250);
                    if (MainUi.OverlayMode == "off") { text = new string[0]; continue; }
                    if (!liveAsked) { liveAsked = true; var a = Helper.Ensure() ? Helper.Request("live", new[] { pid.ToString() }, 15000) : "error: the Test Lab's helper did not start"; liveOk = a.StartsWith("ok"); if (!liveOk) Runner.Event("overlay: no live frame times: " + a); }
                    if (hook == null && DateTime.UtcNow > hookTry) { hook = HookReader.Open(pid); hookTry = DateTime.UtcNow.AddSeconds(5); }
                    if (hook != null) hook.Level = MainUi.OverlayMode == "detailed" ? HookReader.Detail : HookReader.Frames;
                    var s2 = hook?.Read(); if (s2 != null) snap = s2;
                    if (DateTime.UtcNow > vramAt) { vramAt = DateTime.UtcNow.AddSeconds(2); vram = PcCounters.GameVramMb(pid); if (vram > 0) { vramHist.Enqueue(new KeyValuePair<DateTime, double>(DateTime.UtcNow, vram)); while (vramHist.Count > 0 && (DateTime.UtcNow - vramHist.Peek().Key).TotalSeconds > 30) vramHist.Dequeue(); } }
                    added.Clear(); bool have = liveOk && live.Update(added);   // (never a file left from another game)
                    var sec = live.Last(1000).ToList(); var all = live.Frames.Select(f => f.Ms).ToList();
                    double med = all.Count > 0 ? all.OrderBy(v => v).ElementAt(all.Count / 2) : double.NaN;
                    foreach (var f in added.Where(f => all.Count >= 30 && f.Ms > 2 * med && f.Ms > med + 8))
                    {
                        stutterAt = DateTime.UtcNow; bool loading = snap != null && !snap.World && !snap.Menu;
                        stutterWhy = OverlayMath.StutterCause(snap?.Compiling == true, loading, cardMb > 0 && vram > 0 ? vram / cardMb : 0, f.Cpu, f.Gpu) + $" ({f.Ms:0} ms)";
                    }
                    var t = new List<string>();
                    if (sec.Count > 0)
                    {
                        // Now (the last second), then the average and 1% low of the same last 30 s: a low is never set
                        // against a different stretch of time than its average.
                        var w30 = live.Last(30000).Select(f => f.Ms).ToList();
                        double fps = sec.Count * 1000 / Math.Max(1, sec.Sum(f => f.Ms)), avg = w30.Count * 1000 / Math.Max(1, w30.Sum()), low = OverlayMath.Low1(w30);
                        t.Add($"{fps:0} fps" + (double.IsNaN(low) || w30.Count < 100 ? "" : $"  \u00B7  30 s: avg {avg:0}, 1% low {low:0}"));
                    }
                    else if (snap != null && snap.FrameMsAvg > 0) t.Add($"{1000 / snap.FrameMsAvg:0} fps (the build's count)");
                    else t.Add(have ? "Waiting for frames\u2026" : "Starting frame timing\u2026");
                    if (MainUi.OverlayMode == "detailed")
                    {
                        if (sec.Count > 0)
                        {
                            double fm = sec.Average(f => f.Ms), cpu = sec.Average(f => f.Cpu), gpu = sec.Average(f => f.Gpu);
                            var by = OverlayMath.HeldBackBy(fm, cpu, gpu);
                            var top = snap?.Entries.Where(e => e.Kind == HookReader.Phase || e.Kind == HookReader.Work).OrderByDescending(e => e.A).FirstOrDefault();   // (the heaviest on the card: a game phase, or a kind of work where the build records the phases elsewhere)
                            if (by != null) t.Add("Held back by: " + by + (by == "graphics card" && top != null ? $" (heaviest: {HookSnapshot.Plain(top.Name).Replace("layer: ", "")} {top.A:0.0} ms)" : ""));
                        }
                        if (snap != null && snap.GameFrames > 0 && snap.Presents > snap.GameFrames * 1.2 && snap.PeriodMs > 0) t.Add($"Game frames {snap.GameFrames * 1000 / snap.PeriodMs:0}/s, shown {snap.Presents * 1000 / snap.PeriodMs:0}/s");
                        if (snap != null && snap.Compiling) t.Add("Shaders compiling" + (snap.Plot("pipelines being made") is float pm ? $" ({pm:0} being made)" : ""));
                        if (vram > 0)
                        {
                            var old = vramHist.Count > 0 ? vramHist.Peek().Value : vram; var trend = vram - old > 256 ? " climbing \u2191" : old - vram > 256 ? " falling \u2193" : "";
                            t.Add($"Video memory {vram / 1024:0.0}" + (cardMb > 0 ? $" / {cardMb / 1024:0} GB" : " GB") + trend);
                        }
                        if (stutterAt != null) t.Add($"Last stutter {(DateTime.UtcNow - stutterAt.Value).TotalSeconds:0} s ago: {stutterWhy}");
                    }
                    text = t.ToArray();
                }
            }
            catch (Exception ex) { Runner.Event("overlay: stopped reading: " + ex.Message); }
            finally { hook?.Dispose(); }
        }
    }
}
