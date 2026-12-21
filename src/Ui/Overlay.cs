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
        // What kind of stutter a told cause is, for its mark on the graph: shader, streaming, cpu, card or other.
        public static string Kind(string why)
        {
            var w = (why ?? "").ToLowerInvariant();
            return w.Contains("shader") || w.Contains("pipeline") || w.Contains("compil") ? "shader"
                : w.Contains("stream") || w.Contains("disk") || w.Contains("load") || w.Contains("memory made") || w.Contains("video memory") ? "streaming"
                : w.Contains("cpu") ? "cpu" : w.Contains("card") || w.Contains("graphics") || w.Contains("present") ? "card" : "other";
        }
        // The best earlier result of the same test (its label without the last "-a", "-b" or number), warm-ups left out; NaN when none.
        public static double BestEarlier(string label)
        {
            var stem = System.Text.RegularExpressions.Regex.Replace(label, @"-(?:[a-z]|\d+)$", "");
            double best = double.NaN;
            foreach (var l in U.Lines(Lab.R("summary.csv")).Skip(1))
            {
                var c = l.Split(','); if (c.Length < 4 || c[0] == label || c[0].Contains("warm")) continue;
                if (!(c[0] == stem || c[0].StartsWith(stem + "-"))) continue;
                if (double.TryParse(c[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f > 0 && !(f <= best)) best = f;
            }
            return best;
        }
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
        public static string StutterCause(bool compiling, bool loading, double vramFrac, double cpuMs, double gpuMs, bool streaming = false)
        {
            if (compiling) return "shader compile";
            if (loading) return "loading";
            if (streaming) return "streaming";
            if (vramFrac >= 0.97) return "video memory full";
            if (!double.IsNaN(gpuMs) && !double.IsNaN(cpuMs) && gpuMs > cpuMs * 1.15) return "graphics card spike";
            return "CPU stall";
        }

        // 1% low as benchmarks count it: 1000 over the 99th percentile frame time.
        public static double Low1(IList<double> ms) => Low(ms, 0.99, 10);
        // 0.1% low the same way (1000 over the 99.9th percentile), once there are enough frames for it to mean something.
        public static double Low01(IList<double> ms) => Low(ms, 0.999, 1000);
        static double Low(IList<double> ms, double pct, int min)
        {
            if (ms.Count < min) return double.NaN;
            var s = ms.OrderBy(v => v).ToArray(); return 1000 / s[Math.Min(s.Length - 1, (int)Math.Floor(s.Length * pct))];
        }
    }

    // PresentMon's live file, read as it grows.
    sealed class LiveFrames
    {
        public struct F { public double T, Ms, Cpu, Gpu, ToScreen, Shown, Latency, CpuWait, GpuWait, AnimErr; public bool Dropped, Generated; }
        readonly string path; long pos; string partial = ""; Encoding enc = Encoding.UTF8; double tScale = 1; int iT = -1, iMs = -1, iCpu = -1, iGpu = -1, iShow = -1, iDisp = -1, iLat = -1, iCw = -1, iGw = -1, iAe = -1, iType = -1, iMode = -1, iSync = -1, iTear = -1;
        // How the frames reach the screen, from the last frame read: PresentMon's present mode, sync interval and tearing.
        public string PresentMode = "", Sync = "", Tearing = "";
        public readonly List<F> Frames = new List<F>();   // (the last 60 s)
        public LiveFrames(string path) { this.path = path; }

        // New frames since the last call; false when the file is not there yet.
        public bool Update(List<F> added)
        {
            if (!File.Exists(path)) return false;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length < pos) { pos = 0; partial = ""; iT = -1; tScale = 1; enc = Encoding.UTF8; Frames.Clear(); }   // (rewritten: a flight run's capture is cut to the flight when it ends)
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
                    if (iT < 0) { var h = c.ToList(); iT = h.IndexOf("TimeInMs"); iMs = h.IndexOf("MsBetweenPresents"); iCpu = h.IndexOf("MsCPUBusy"); iGpu = h.IndexOf("MsGPUBusy"); iShow = h.IndexOf("MsUntilDisplayed");
                        iDisp = h.IndexOf("MsBetweenDisplayChange"); iLat = h.IndexOf("MsAllInputToPhotonLatency"); iCw = h.IndexOf("MsCPUWait"); iGw = h.IndexOf("MsGPUWait"); iAe = h.IndexOf("MsAnimationError");
                        iType = h.IndexOf("FrameType"); iMode = h.IndexOf("PresentMode"); iSync = h.IndexOf("SyncInterval"); iTear = h.IndexOf("AllowsTearing"); if (iT < 0) { iT = h.IndexOf("TimeInSeconds"); tScale = 1000; }
                        // (a flight run's capture is in QPC ticks, --qpc_time: TimeInMs is then missing, and without a time every
                        // frame's was NaN, so the overlay said "Waiting for frames" for the whole flight)
                        if (iT < 0) { iT = h.IndexOf("TimeInQPC"); tScale = 1000.0 / System.Diagnostics.Stopwatch.Frequency; }
                        continue; }
                    if (c.Length <= Math.Max(iT, iMs)) continue;
                    double N(int i) => i >= 0 && i < c.Length && double.TryParse(c[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
                    string S(int i) => i >= 0 && i < c.Length ? c[i] : "";
                    var f = new F { T = N(iT) * tScale, Ms = N(iMs), Cpu = N(iCpu), Gpu = N(iGpu), ToScreen = N(iShow), Shown = N(iDisp), Latency = N(iLat), CpuWait = N(iCw), GpuWait = N(iGw), AnimErr = N(iAe) };
                    if (!(f.Ms > 0)) continue;
                    f.Dropped = iShow >= 0 && double.IsNaN(f.ToScreen);   // (never reached the screen: PresentMon writes NA)
                    var ty = S(iType); f.Generated = ty != "" && ty != "Application" && ty != "NotSet" && ty != "NA";
                    if (S(iMode) != "") PresentMode = S(iMode); if (S(iSync) != "") Sync = S(iSync); if (S(iTear) != "") Tearing = S(iTear);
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
        // Over benchmark runs: on (detailed) unless turned off; it reads only what the run records anyway.
        public static string BenchOverlayMode => Lab.Get("BenchOverlay", "detailed");

        // Play started: the overlay's (hidden) window and its key, for as long as the game runs.
        void OverlayStart(Process game, string bench = null) { try { overlay?.Close(); overlay = new Overlay(game, bench); } catch (Exception ex) { Runner.Event("overlay: not started: " + ex.Message); } }
        void OverlayStop() { try { overlay?.Close(); } catch { } overlay = null; }

        // Over a benchmark run's game, from the runner (BenchOverlay: detailed unless set off), and gone when it ends. The run is
        // marked in its tools file, so its results say the overlay was on.
        internal static void BenchOverlayOn(int pid, string label)
        {
            var ui = Current; if (ui == null || ui.win == null || BenchOverlayMode == "off") return;
            try
            {
                var p = Process.GetProcessById(pid);
                ui.win.Dispatcher.BeginInvoke(new Action(() => ui.OverlayStart(p, label)));
                U.Write(Lab.R(label + "-overlay.txt"), BenchOverlayMode == "detailed" ? "overlay=on (detailed: shown over the game; the hook read in detail for the card's heaviest work, about 1% fps; frame times from the run's own PresentMon)" : "overlay=on (small: shown over the game; reads the run's own frame times, nothing more captured)");   // (into its tools file: WriteTools)
            }
            catch (Exception ex) { Runner.Event($"{label}: overlay: not started: {ex.Message}"); }
        }
        // A picture of the screen (the last way the runner has of the game's own) is taken without the overlay on it.
        internal static void WithoutOverlay(Action take)
        {
            var ui = Current; Overlay o = ui?.overlay; bool hid = false;
            try { if (o != null) ui.win.Dispatcher.Invoke(new Action(() => { if (o.IsVisible) { o.Opacity = 0; hid = true; } })); } catch { }
            if (hid) Thread.Sleep(60);   // (the screen as it is once the window has gone)
            try { take(); } finally { if (hid) try { ui.win.Dispatcher.BeginInvoke(new Action(() => o.Opacity = 1)); } catch { } }
        }
        internal static void BenchOverlayOff() { var ui = Current; if (ui?.win == null) return; try { ui.win.Dispatcher.BeginInvoke(new Action(() => { if (ui.overlay != null && Runner.PlayPid == 0) ui.OverlayStop(); })); } catch { } }
    }

    // The overlay's key in Play: "~", "F8", "Ctrl+Shift+O"... (setting OverlayKey).
    static class OverlayKey
    {
        public static string Shown() { var k = Lab.Get("OverlayKey", "~").Trim(); return k == "`" ? "~" : k; }
        public static bool Parse(string text, out uint mods, out uint vk)
        {
            mods = 0; vk = 0; if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Trim() == "+" ? new[] { "+" } : text.Split('+').Select(x => x.Trim()).ToArray();
            for (int i = 0; i < parts.Length - 1; i++)
                switch (parts[i].ToLowerInvariant()) { case "ctrl": case "control": mods |= 2; break; case "shift": mods |= 4; break; case "alt": mods |= 1; break; case "win": mods |= 8; break; default: return false; }
            var k = parts[parts.Length - 1];
            if (k == "~" || k == "`" || k.Equals("tilde", StringComparison.OrdinalIgnoreCase)) { vk = 0xC0; return true; }
            if (k.Length == 1 && char.IsLetterOrDigit(k[0])) { vk = char.ToUpperInvariant(k[0]); return true; }
            var fm = System.Text.RegularExpressions.Regex.Match(k, @"^[Ff](\d{1,2})$"); if (fm.Success && int.TryParse(fm.Groups[1].Value, out var fn) && fn >= 1 && fn <= 24) { vk = (uint)(0x6F + fn); return true; }
            if (Enum.TryParse<System.Windows.Input.Key>(k, true, out var key)) { vk = (uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(key); return vk != 0; }
            return false;
        }
    }

    public sealed class Overlay : Window
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        const int HotId = 0x4C54, GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000;

        // bench: the benchmark run it is over (null: Play). In a benchmark it reads the run's own PresentMon file and the hook
        // along with the run's own reader: nothing more is captured, and the hook stays at the run's level.
        readonly string bench;
        // (Settings read at most twice a second: every row asks, and a timed run's disk should stay quiet)
        string Mode { get { var n = DateTime.UtcNow; if (n > modeAt) { modeNow = bench != null ? MainUi.BenchOverlayMode : MainUi.OverlayMode; modeAt = n.AddMilliseconds(500); } return modeNow; } }
        volatile string modeNow = "off"; DateTime modeAt = DateTime.MinValue;
        // The sections a person switched off in Settings (OverlayHide, a comma list of their ids: OverlaySections).
        public static readonly string[][] OverlaySections = {
            new[] { "graph", "Frame-time graph" }, new[] { "limits", "What limits the frame" }, new[] { "screen", "On the screen" }, new[] { "card", "Graphics card" },
            new[] { "given", "What the game asks of the card" }, new[] { "cpu", "CPU and memory" }, new[] { "cores", "Each CPU thread" }, new[] { "build", "The build's own counts" },
            new[] { "cardtime", "Card time per frame" }, new[] { "stutters", "Stutters" } };
        // (read from Settings once a second, not per row: the overlay must not keep the disk busy while a run is timed)
        static volatile string hide = "," + Lab.Get("OverlayHide", "") + ",";
        static bool Show(string id) => !hide.Contains("," + id + ",");
        readonly Process game; readonly int pid; readonly StackPanel lines = new StackPanel { Width = PanelW };   // (a fixed width: one long line never stretches the panel and pushes the values off the screen)
        const double PanelW = 330;
        readonly DispatcherTimer tick; Thread reader; volatile bool closing; volatile string[] text = new string[0];
        bool liveAsked, liveOk, keyOn; string[] shown; string hiddenWhy = "";

        public Overlay(Process game, string bench = null)
        {
            this.game = game; pid = game.Id; this.bench = bench;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize; Focusable = false; IsHitTestVisible = false;
            Content = new Border { Background = Panel, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 9, 14, 12), Child = lines };
            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE);
                HwndSource.FromHwnd(h).AddHook((IntPtr hw, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
                {
                    if (msg == 0x0312 && wp.ToInt32() == HotId) { Cycle(); handled = true; }
                    return IntPtr.Zero;
                });
            };
            Closed += (s, e) => { closing = true; shownHwnd = null; try { if (keyOn) UnregisterHotKey(new WindowInteropHelper(this).Handle, HotId); } catch { } if (liveAsked) try { Helper.Request("live_stop", new string[0], 5000); } catch { } };
            Opacity = 0; Show(); Hide();   // (made now so its key works; shown when the mode is on and the game is in front)
            tick = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
            tick.Tick += (s, e) => Place(); tick.Start();
            reader = new Thread(Read) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "overlay" }; reader.Start();
        }

        void Cycle()
        {
            if (bench != null) return;
            var next = MainUi.OverlayMode == "off" ? "small" : MainUi.OverlayMode == "small" ? "detailed" : "off";
            Lab.Set("Overlay", next); modeAt = DateTime.MinValue; Runner.Event("overlay: " + next + " (" + OverlayKey.Shown() + ")");
        }

        // Over the game's top left corner while it is in front and the mode is on; hidden otherwise.
        void Place()
        {
            if (closing) { tick.Stop(); return; }
            IntPtr gw = IntPtr.Zero; try { game.Refresh(); if (game.HasExited) { Close(); return; } gw = ZWin.Largest((uint)pid); } catch { }   // (the game's own window: VODKA puts a larger black, untitled backdrop behind it, and that is often MainWindowHandle)
            // Shown while the game is in front, or while what is in front is on another screen (playing on one screen
            // with a chat on another): never over another window on the game's own screen.
            var fg = GetForegroundWindow(); GetWindowThreadProcessId(fg, out int fgPid);
            // Play: the overlay's key (OverlayKey, ~ unless changed) is taken only while the game has the keyboard, so it
            // types as usual everywhere else.
            if (bench == null && (fgPid == pid) != keyOn)
            {
                var h = new WindowInteropHelper(this).Handle;
                if (keyOn) { UnregisterHotKey(h, HotId); keyOn = false; }
                else if (OverlayKey.Parse(Lab.Get("OverlayKey", "~"), out var mods, out var vk)) keyOn = RegisterHotKey(h, HotId, mods | 0x4000, vk);
            }
            bool front = fgPid == pid || (fg != IntPtr.Zero && gw != IntPtr.Zero && MonitorFromWindow(fg, 2) != MonitorFromWindow(gw, 2));
            if (bench != null) front = true;   // (a benchmark keeps its game above the other windows: the overlay goes with it)
            string why = Mode == "off" ? null : gw == IntPtr.Zero ? "the game has no window yet" : IsIconic(gw) ? "the game is minimized" : !front ? "another window is in front on the game's screen" : text.Length == 0 ? "no readings yet" : null;
            if (why != hiddenWhy) { if (Mode != "off") Runner.Event(why == null ? "overlay: shown" : "overlay: hidden: " + why); hiddenWhy = why; }
            bool show = Mode != "off" && why == null;
            if (!show) { if (IsVisible) Hide(); shownHwnd = null; return; }
            var t = text; if (shown == null || !shown.SequenceEqual(t)) { Fill(t); shown = t; }
            var p = new POINT(); ClientToScreen(gw, ref p); var dpi = VisualTreeHelper.GetDpi(this);
            // Below the game's health and stamina bars, placed against the game's picture, not its window: a 16:9 picture in
            // a 4:3 window (Max's 2048x1536) has black bars above and below, and the HUD sits on the picture. The picture's
            // shape is the card timer's output size when it is read; else the game's own 16:9.
            GetClientRect(gw, out var cr); int cw = cr.R - cr.L, ch = cr.B - cr.T;
            double aspect = outAspect > 0.5 ? outAspect : 16.0 / 9, picW = Math.Min(cw, ch * aspect), picH = picW / aspect, offX = (cw - picW) / 2, offY = (ch - picH) / 2;
            // (measured at 1152 high: the icons' left edge 34 px in, the third bar's foot at 114 px, 15 px between bars:
            // the panel starts one such gap below it)
            Left = (p.X + offX + Math.Max(12, picH * 0.0295)) / dpi.DpiScaleX; Top = (p.Y + offY + Math.Max(12, picH * 0.112)) / dpi.DpiScaleY; 
            // Never past the picture's foot: with every section on, the panel is shrunk to the room left below the bars.
            if (Content is FrameworkElement body)
            {
                double room = (picH - Math.Max(12, picH * 0.112) - Math.Max(12, picH * 0.03)) / dpi.DpiScaleY;
                body.LayoutTransform = Transform.Identity; body.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double need = body.DesiredSize.Height, f = need > room && room > 100 ? Math.Max(0.6, room / need) : 1;
                body.LayoutTransform = f < 1 ? new ScaleTransform(f, f) : Transform.Identity;
            }
            Opacity = 1;
            if (!IsVisible) Show();
            shownHwnd = new WindowInteropHelper(this).Handle;
            if (bench != null) SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);   // (above the game, which the runner keeps on top: topmost, no move, size or focus)
        }

        // Look: one quiet ink panel; numbers right-aligned in even-width figures so they line up from row to row; colour
        // only where it means something (blue CPU, orange graphics card, amber a problem); sections parted by a hairline.
        static readonly FontFamily Ui = new FontFamily("Segoe UI Variable Text, Segoe UI"), Display = new FontFamily("Segoe UI Variable Display, Segoe UI");
        static SolidColorBrush Br(byte r, byte g, byte b, byte a = 0xFF) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
        static readonly SolidColorBrush Ink = Br(0xF3, 0xF0, 0xF7), Soft = Br(0xB8, 0xB1, 0xC6), Muted = Br(0x80, 0x79, 0x91), Rule = Br(0xFF, 0xFF, 0xFF, 0x16),
            Track = Br(0xFF, 0xFF, 0xFF, 0x12), Panel = Br(0x17, 0x14, 0x1E, 0xE0), Edge = Br(0xFF, 0xFF, 0xFF, 0x1C),
            Cpu = Br(0x8F, 0xB8, 0xFF), CpuLine = Br(0x8F, 0xB8, 0xFF, 0xB0), Card = Br(0xFF, 0xA4, 0x5C), CardFill = Br(0xFF, 0xA4, 0x5C, 0x2A), Warn = Br(0xFF, 0xC8, 0x6B), Bad = Br(0xFF, 0x6B, 0x6B),
            Shader = Br(0xC9, 0xA2, 0xFF), Stream = Br(0x6F, 0xD3, 0xC0);
        static Brush KindBrush(string k) => k == "shader" ? Shader : k == "streaming" ? Stream : k == "cpu" ? Cpu : k == "card" ? Card : Muted;
        static readonly string[] KindNames = { "shader", "streaming", "cpu", "card", "other" };
        TextBlock Tx(string s, double size, Brush b, FontWeight? w = null)
        {
            var x = new TextBlock { Text = s, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = Ui, FontSize = size, Foreground = b, FontWeight = w ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Bottom };
            System.Windows.Documents.Typography.SetNumeralAlignment(x, FontNumeralAlignment.Tabular); return x;
        }
        UIElement Pair(UIElement l, UIElement r, double top)
        {
            var d = new DockPanel { LastChildFill = true, Margin = new Thickness(0, top, 0, 0) };
            if (r != null) { DockPanel.SetDock(r, Dock.Right); d.Children.Add(r); ((FrameworkElement)r).Margin = new Thickness(12, 0, 0, 0); }
            d.Children.Add(l); return d;
        }
        // The fps line: the number large, then the 30 s average and lows as three small columns on the right.
        UIElement Head(string[] c)
        {
            var g = new DockPanel { LastChildFill = true };
            if (c.Length > 2 && c[2] != "")
            {
                var stats = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3) };
                void Stat(string v, string label) { if (v == "") return; var p = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
                    var n = Tx(v, 14, Ink, FontWeights.SemiBold); n.HorizontalAlignment = HorizontalAlignment.Right; var l = Tx(label, 10.5, Muted); l.HorizontalAlignment = HorizontalAlignment.Right;
                    p.Children.Add(n); p.Children.Add(l); stats.Children.Add(p); }
                Stat(c[2], "avg"); Stat(c.Length > 3 ? c[3] : "", "1% low"); Stat(c.Length > 4 ? c[4] : "", "0.1% low");
                DockPanel.SetDock(stats, Dock.Right); g.Children.Add(stats);
            }
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            if (double.TryParse(c[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                var n = Tx(c[1], 32, Ink, FontWeights.SemiBold); n.FontFamily = Display; left.Children.Add(n);
                var u = Tx("fps", 13, Muted); u.Margin = new Thickness(5, 0, 0, 7); left.Children.Add(u);
            }
            else left.Children.Add(Tx(c[1], 15, Soft));
            g.Children.Add(left); return g;
        }
        void Fill(string[] t)
        {
            lines.Children.Clear();
            foreach (var line in t)
            {
                var c = line.Split('|');
                string R(int i) => c.Length > i ? c[i] : "";
                switch (c[0])
                {
                    case "T": lines.Children.Add(Head(c)); break;
                    case "H":
                        {
                            var h = Pair(Tx(c[1], 11.5, Muted, FontWeights.SemiBold), R(2) != "" ? Tx(R(2), 11, Muted) : null, 0);
                            lines.Children.Add(new Border { BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 9, 0, 1), Padding = new Thickness(0, 6, 0, 0), Child = h });
                            break;
                        }
                    case "R":
                        {
                            var sev = R(3); var v = R(2) != "" ? Tx(R(2), 12.5, sev == "b" ? Bad : sev == "w" ? Warn : Ink, sev != "" ? FontWeights.SemiBold : (FontWeight?)null) : null;
                            var row = (DockPanel)Pair(Tx(c[1], 12.5, Soft), v, 2);
                            if (v != null && R(4) != "" && spark.TryGetValue(R(4), out var hs) && hs.Length > 5) { var sp = Spark(hs, sev == "b" ? Bad : sev == "w" ? Warn : Soft, R(4) == "vram" ? 512 : R(4) == "temp" ? 6 : R(4) == "ram" ? 0.5 : 0); DockPanel.SetDock(sp, Dock.Right); row.Children.Insert(1, sp); }
                            lines.Children.Add(row); break;
                        }
                    case "P":
                        {
                            lines.Children.Add(Pair(Tx(c[1], 12, Soft), R(2) != "" ? Tx(R(2), 12, R(4) == "w" ? Warn : Ink) : null, 6));
                            double.TryParse(R(3), NumberStyles.Float, CultureInfo.InvariantCulture, out var done);
                            var bar = new Grid { Height = 2, Margin = new Thickness(0, 4, 0, 0) };
                            bar.Children.Add(new Border { Background = Track }); bar.Children.Add(new Border { Background = Soft, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(2, PanelW * Math.Min(1, done)) });
                            lines.Children.Add(bar); break;
                        }
                    case "C":
                        {
                            // One thin bar per CPU thread, filled from the bottom by its load; amber at 95% and over.
                            var vals = R(2).Split(',').Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0).ToArray();
                            lines.Children.Add(Pair(Tx(c[1], 12.5, Soft), Tx($"{vals.Count(x => x >= 95)} near full", 11, Muted), 4));
                            var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 18, Margin = new Thickness(0, 4, 0, 1) };
                            foreach (var x in vals)
                            {
                                var cell = new Grid { Margin = new Thickness(1, 0, 1, 0) };
                                cell.Children.Add(new Border { Background = Track, CornerRadius = new CornerRadius(1) });
                                cell.Children.Add(new Border { Background = x >= 95 ? Warn : Cpu, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Bottom, Height = Math.Max(1, 18 * x / 100) });
                                g.Children.Add(cell);
                            }
                            lines.Children.Add(g); break;
                        }
                    case "W": { var w = Tx(c[1], 12.5, Warn); w.TextWrapping = TextWrapping.Wrap; lines.Children.Add(Pair(w, R(2) != "" ? Tx(R(2), 11, Muted) : null, 3)); break; }
                    case "B":
                        {
                            lines.Children.Add(Pair(Tx(c[1], 12.5, Soft), Tx(c[2], 12.5, Ink), 3));
                            double.TryParse(c[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var fill);
                            var bar = new Grid { Height = 3, Margin = new Thickness(0, 4, 0, 2) };
                            bar.Children.Add(new Border { Background = Track, CornerRadius = new CornerRadius(1.5) });
                            bar.Children.Add(new Border { Background = c[4] == "0" ? Cpu : Card, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(3, PanelW * Math.Min(1, fill)) });
                            lines.Children.Add(bar); break;
                        }
                    case "G": lines.Children.Add(Graph(graph)); break;
                }
            }
        }
        // The last 10 s of frame times, newest on the right; its scale fits the worst frame, with a line at 2x the median.
        // The last minute of a reading as a small line (its own scale: only the shape matters).
        UIElement Spark(double[] v, Brush b, double minSpan)
        {
            const double W = 44, H = 12; var cv = new Canvas { Width = W, Height = H, Margin = new Thickness(10, 0, 0, 3), VerticalAlignment = VerticalAlignment.Bottom };
            double lo = v.Min(), hi = v.Max(); if (hi - lo < Math.Max(1e-6, minSpan)) { double mid = (hi + lo) / 2, half = Math.Max(1e-6, minSpan) / 2; lo = mid - half; hi = mid + half; }   // (a steady reading stays a flat line: the noise is not blown up)
            var pl = new System.Windows.Shapes.Polyline { Stroke = b, StrokeThickness = 1.2, Opacity = 0.85, StrokeLineJoin = PenLineJoin.Round };
            for (int i = 0; i < v.Length; i++) pl.Points.Add(new Point(W * i / (v.Length - 1), H - 1 - (H - 2) * (v[i] - lo) / (hi - lo)));
            cv.Children.Add(pl); return cv;
        }
        // The last 10 s of frame times, newest on the right: the frame (orange, filled) over the CPU's time (blue), a dashed
        // line at 2x the median, and a tick over each spike coloured by its cause, with a key of the causes shown.
        UIElement Graph(double[] ms)
        {
            const double W = PanelW, H = 46, Top = 14; var cv = new Canvas { Width = W, Height = H, Margin = new Thickness(0, 4, 0, 0), ClipToBounds = true };
            var box = new StackPanel(); box.Children.Add(cv);
            if (ms.Length < 2) return box;
            var cpu = graphCpu; var marks = graphMarks;
            var sorted = ms.OrderBy(v => v).ToArray(); double med = sorted[sorted.Length / 2], max = Math.Max(med * 2.5, sorted[sorted.Length - 1]) * 1.05;
            double Y(double v) => H - (H - Top) * Math.Min(v, max) / max;
            double X(int i) => W * i / (ms.Length - 1);
            double y2 = Y(2 * med);
            cv.Children.Add(new System.Windows.Shapes.Line { X1 = 0, X2 = W, Y1 = y2, Y2 = y2, Stroke = Rule, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 2, 3 } });
            var lbl = Tx($"{2 * med:0} ms", 10, Muted); lbl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(lbl, W - lbl.DesiredSize.Width); Canvas.SetTop(lbl, Math.Max(0, y2 - lbl.DesiredSize.Height - 1)); cv.Children.Add(lbl);
            var area = new System.Windows.Shapes.Polygon { Fill = CardFill }; var pl = new System.Windows.Shapes.Polyline { Stroke = Card, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round };
            area.Points.Add(new Point(0, H));
            for (int i = 0; i < ms.Length; i++) { var p = new Point(X(i), Y(ms[i])); pl.Points.Add(p); area.Points.Add(p); }
            area.Points.Add(new Point(W, H));
            cv.Children.Add(area);
            if (cpu.Length == ms.Length)
            {
                var cl = new System.Windows.Shapes.Polyline { Stroke = CpuLine, StrokeThickness = 1, StrokeLineJoin = PenLineJoin.Round };
                for (int i = 0; i < cpu.Length; i++) if (!double.IsNaN(cpu[i])) cl.Points.Add(new Point(X(i), Y(cpu[i])));
                cv.Children.Add(cl);
            }
            cv.Children.Add(pl);
            foreach (var m in marks.Where(m => m.Key < ms.Length))
                cv.Children.Add(new System.Windows.Shapes.Rectangle { Width = 3, Height = 5, RadiusX = 1, RadiusY = 1, Fill = KindBrush(m.Value), Margin = new Thickness(Math.Max(0, Math.Min(W - 3, X(m.Key) - 1.5)), Math.Max(0, Y(ms[m.Key]) - 8), 0, 0) });
            // the key: the two lines, then each cause marked
            var key = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            void K(Brush b, string n) { key.Children.Add(new System.Windows.Shapes.Rectangle { Width = 8, Height = 3, Fill = b, Margin = new Thickness(0, 0, 4, 4), VerticalAlignment = VerticalAlignment.Center }); var t = Tx(n, 10.5, Muted); t.Margin = new Thickness(0, 0, 10, 0); key.Children.Add(t); }
            K(Card, "frame time"); K(CpuLine, "CPU time");
            foreach (var k in KindNames.Where(k => marks.Any(m => m.Value == k))) K(KindBrush(k), k == "cpu" ? "CPU stall" : k == "card" ? "card spike" : k);
            box.Children.Add(key); return box;
        }

        // The readings, four times a second, off the window's thread. Lines: "T|big|right" (the fps line), "H|section|right",
        // "R|left|right", "B|left|right|fill 0-1|colour 0 CPU 1 card", "W|warning", "G" (the frame-time graph: graph[]).
        volatile double[] graph = new double[0], graphCpu = new double[0]; volatile KeyValuePair<int, string>[] graphMarks = new KeyValuePair<int, string>[0];
        // The overlay window on screen now (the runner keeps a benchmark's game on top just below it), or zero.
        public static IntPtr Shown { get { var h = shownHwnd; return h != null ? (IntPtr)h : IntPtr.Zero; } }
        static volatile object shownHwnd;
        volatile float outAspect;   // (the game's picture shape, from the card timer's output size; 0 until read)
        volatile Dictionary<string, double[]> spark = new Dictionary<string, double[]>();
        [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr h, out IoCounters c);
        [StructLayout(LayoutKind.Sequential)] struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
        // The CPU's name as Windows has it, shortened ("AMD Ryzen 7 9800X3D 8-Core Processor" -> "Ryzen 7 9800X3D").
        static readonly string CpuName = ReadCpuName();
        static string ReadCpuName()
        {
            try
            {
                var n = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "") as string ?? "";
                n = System.Text.RegularExpressions.Regex.Replace(n, @"\((R|TM)\)|\b\d+-Core Processor\b|\bProcessor\b|\bCPU\b|@.*$|^(AMD|Intel)\s+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                return System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " ").Trim();
            }
            catch { return ""; }
        }
        // The mean of the numbers that are there (PresentMon writes NA where it has none), NaN when none are.
        static double Avg(IEnumerable<double> xs) { double sum = 0; int n = 0; foreach (var x in xs) if (!double.IsNaN(x)) { sum += x; n++; } return n > 0 ? sum / n : double.NaN; }
        void Read()
        {
            // Frame times: the Lab's live capture until a benchmark's own begins (the runner ends the live one first), then the benchmark's.
            string benchCsv = bench != null ? Lab.R(bench + "-presentmon.csv") : null; bool onBench = false;
            var live = new LiveFrames(Lab.R("live-presentmon.csv"));
            HookReader hook = null, timer = null; HookSnapshot tsnap = null; DateTime hookTry = DateTime.MinValue, slowAt = DateTime.MinValue, hideAt = DateTime.MinValue; var timerSeen = new HashSet<ulong>();
            double vram = -1, cardMb = 0; var vramHist = new Queue<KeyValuePair<DateTime, double>>(); HookSnapshot snap = null;
            int stutterTotal = 0, stutterSeen = 0;
            var stutters = new List<KeyValuePair<DateTime, string>>(); var added = new List<LiveFrames.F>();
            Card card = null; CardReading cr = null; var keep = new Dictionary<string, PerformanceCounter>();
            var hist = new Dictionary<string, Queue<double>>(); var cores = new List<PerformanceCounter>(); double[] coreNow = null; double bestFps = double.NaN; DateTime bestAt = DateTime.MinValue;
            void Keep(string k, double v) { if (!hist.TryGetValue(k, out var q)) hist[k] = q = new Queue<double>(); q.Enqueue(v); while (q.Count > 120) q.Dequeue(); }   // (a minute of half-second readings)
            double cpuPct = -1, threadPct = -1, ramGb = -1, readMbS = -1; DateTime lastSlow = DateTime.UtcNow; TimeSpan lastCpu = TimeSpan.Zero; ulong lastRead = 0; var lastThreads = new Dictionary<int, TimeSpan>();
            try { card = Gpu.GameCard(pid); cardMb = card?.VramMb ?? 0; } catch { }
            try
            {
                while (!closing)
                {
                    Thread.Sleep(250);
                    if (Mode == "off") { text = new string[0]; continue; }
                    if (benchCsv != null && !onBench && File.Exists(benchCsv)) { onBench = true; liveOk = true; live = new LiveFrames(benchCsv); }
                    if (!liveAsked && !onBench) { liveAsked = true; var a = Helper.Ensure() ? Helper.Request("live", new[] { pid.ToString() }, 15000) : "error: the Test Lab's helper did not start"; liveOk = a.StartsWith("ok"); if (!liveOk) Runner.Event("overlay: no live frame times: " + a); }
                    if (hook == null && DateTime.UtcNow > hookTry) { hook = HookReader.Open(pid); hookTry = DateTime.UtcNow.AddSeconds(5); }
                    if (hook != null) { hook.Passive = bench != null && HookRecord.Recording == pid; hook.Level = Mode == "detailed" ? HookReader.Detail : HookReader.Frames; }   // (a benchmark's Detailed overlay too: about 1% fps, the run marked)
                    var s2 = hook?.Read(); if (s2 != null) snap = s2;
                    // The Lab's card timer: the readings that need no names (in a build with its own hook, read beside it).
                    if (hook != null && hook.Outside) tsnap = snap;
                    else if (hook != null) { if (timer == null && DateTime.UtcNow > hookTry.AddSeconds(-4)) timer = HookReader.OpenTimer(pid); if (timer != null) { timer.Passive = true; var ts = timer.Read(); if (ts != null) tsnap = ts; } }
                    // Twice a second: the card, the game's CPU, its busiest thread, its memory and how fast it reads from disk
                    // (the settings once a second).
                    if (DateTime.UtcNow > slowAt)
                    {
                        var now = DateTime.UtcNow; double dt = (now - lastSlow).TotalSeconds; slowAt = now.AddMilliseconds(500);
                        if (now > hideAt) { hide = "," + Lab.Get("OverlayHide", "") + ","; hideAt = now.AddSeconds(1); }
                        vram = PcCounters.GameVramMb(pid); if (vram > 0) { vramHist.Enqueue(new KeyValuePair<DateTime, double>(now, vram)); while (vramHist.Count > 0 && (now - vramHist.Peek().Key).TotalSeconds > 30) vramHist.Dequeue(); }
                        if (Mode == "detailed")
                        {
                            try { cr = Gpu.Read(card, keep); } catch { }
                            try
                            {
                                game.Refresh(); var cpu = game.TotalProcessorTime; ramGb = game.WorkingSet64 / 1073741824.0;   // (what it holds in RAM: its committed memory counts the console memory it reserves)
                                if (lastCpu != TimeSpan.Zero && dt > 0) cpuPct = (cpu - lastCpu).TotalSeconds / dt / Environment.ProcessorCount * 100; lastCpu = cpu;
                                double best = 0; var seen = new Dictionary<int, TimeSpan>();
                                foreach (ProcessThread th in game.Threads) try { var tt = th.TotalProcessorTime; seen[th.Id] = tt; if (lastThreads.TryGetValue(th.Id, out var was) && dt > 0) best = Math.Max(best, (tt - was).TotalSeconds / dt * 100); } catch { }
                                if (lastThreads.Count > 0) threadPct = Math.Min(100, best); lastThreads = seen;
                                if (GetProcessIoCounters(game.Handle, out var io)) { if (lastRead > 0 && dt > 0) readMbS = (io.ReadBytes - lastRead) / 1048576.0 / dt; lastRead = io.ReadBytes; }
                            }
                            catch { }
                            // Each logical CPU's load (Windows' own counters), and a minute of the readings that drift.
                            try
                            {
                                if (cores.Count == 0 && Show("cores"))
                                    for (int i = 0; i < Environment.ProcessorCount; i++) { var pc = new PerformanceCounter("Processor", "% Processor Time", i.ToString()); pc.NextValue(); cores.Add(pc); }
                                if (cores.Count > 0) coreNow = cores.Select(pc => (double)Math.Min(100, pc.NextValue())).ToArray();
                            }
                            catch { cores.Clear(); coreNow = null; }
                            if (vram > 0) Keep("vram", vram); if (cr?.Temp > 0) Keep("temp", cr.Temp.Value); if (ramGb > 0) Keep("ram", ramGb);
                        }
                        lastSlow = now;
                    }
                    added.Clear(); bool have = liveOk && live.Update(added);   // (never a file left from another game)
                    var sec = live.Last(1000).ToList(); var all = live.Frames.Select(f => f.Ms).ToList();
                    double med = all.Count > 0 ? all.OrderBy(v => v).ElementAt(all.Count / 2) : double.NaN;
                    if (tsnap != null)   // (the card timer says what happened in each stutter: its word, not a guess)
                        foreach (var m in tsnap.Messages.Where(m => m.Value.StartsWith("stutter: ") && timerSeen.Add(m.Key)))
                        {
                            var why = m.Value.Substring(m.Value.IndexOf("): ") + 3); var ms = System.Text.RegularExpressions.Regex.Match(m.Value, @"stutter: (\d+) ms");
                            stutters.Add(new KeyValuePair<DateTime, string>(DateTime.UtcNow, why + (ms.Success ? $" ({ms.Groups[1].Value} ms)" : "")));
                        }
                    foreach (var f in added.Where(f => tsnap == null && all.Count >= 30 && f.Ms > 2 * med && f.Ms > med + 8))
                    {
                        bool loading = snap != null && snap.World == false && snap.Menu == false && hook != null && hook.Level == HookReader.Detail;
                        stutters.Add(new KeyValuePair<DateTime, string>(DateTime.UtcNow, OverlayMath.StutterCause(snap?.Compiling == true, loading, cardMb > 0 && vram > 0 ? vram / cardMb : 0, f.Cpu, f.Gpu, readMbS > 200) + $" ({f.Ms:0} ms)"));
                    }
                    stutterTotal += stutters.Count - stutterSeen;
                    stutters.RemoveAll(x => (DateTime.UtcNow - x.Key).TotalMinutes > 5); stutterSeen = stutters.Count;
                    var t = new List<string>();
                    spark = hist.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
                    var outE = tsnap?.Entries.FirstOrDefault(x => x.Kind == HookReader.PlotValue && x.Name == "output size");
                    if (outE != null && outE.A > 0 && outE.B > 0) outAspect = outE.A / outE.B;
                    var w30 = live.Last(30000).Select(f => f.Ms).ToList();
                    if (sec.Count > 0)
                    {
                        // Now (the last second), then the average and lows of the same last 30 s: a low is never set
                        // against a different stretch of time than its average.
                        double fps = sec.Count * 1000 / Math.Max(1, sec.Sum(f => f.Ms)), avg = w30.Count * 1000 / Math.Max(1, w30.Sum()), low = OverlayMath.Low1(w30), low01 = OverlayMath.Low01(w30);
                        bool lows = !double.IsNaN(low) && w30.Count >= 100;
                        t.Add($"T|{fps:0}|" + (lows ? $"{avg:0}|{low:0}|" + (double.IsNaN(low01) ? "" : $"{low01:0}") : "||"));
                    }
                    else if (snap != null && snap.FrameMsAvg > 0) t.Add($"T|{1000 / snap.FrameMsAvg:0}|||");
                    else t.Add("T|" + (have ? "Waiting for frames\u2026" : bench != null ? "Starting frame timing\u2026" : "Starting frame timing\u2026") + "|");
                    // A benchmark's timing: how far it is, and this run so far against the best earlier run of the same test.
                    if (bench != null && onBench)
                    {
                        // (a flight: its zone's own length, not PresentMon's capture, which is only a limit; "Flying" before the
                        // zone starts and after it ends)
                        var rf = Lab.R(bench + "-route-now.txt"); bool flight = File.Exists(rf) || File.Exists(Lab.R(bench + "-route.txt"));
                        var tf = U.Lines(flight ? rf : Lab.R(bench + "-timed.txt")); var sk = U.Key(tf, "start_utc"); double.TryParse(U.Key(tf, "seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var secsD); int secs = (int)Math.Round(secsD);
                        string what = flight ? "Flight, " + (U.Key(tf, "zone") ?? "") : "Timing";
                        if (sk != null && secs > 0 && DateTime.TryParse(sk, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var st))
                        {
                            double el = Math.Max(0, Math.Min(secs, (DateTime.UtcNow - st).TotalSeconds));
                            if (DateTime.UtcNow > bestAt) { bestAt = DateTime.UtcNow.AddSeconds(10); bestFps = OverlayMath.BestEarlier(bench); }
                            var fr = live.Frames.Select(f => f.Ms).OrderBy(v => v).ToList(); double now = fr.Count > 30 ? 1000 / fr[fr.Count / 2] : double.NaN;
                            string vs = double.IsNaN(bestFps) || double.IsNaN(now) ? "" : $"{(now / bestFps - 1) * 100:+0;-0;0}% vs best ({bestFps:0.0})";
                            t.Add($"P|{what.Trim()} {el:0} of {secs} s|{vs}|{el / secs:0.000}|" + (vs.StartsWith("-") ? "w" : ""));
                        }
                    }
                    if (Mode == "detailed")
                    {
                        var f10 = live.Last(10000).ToArray(); var g10 = f10.Select(f => f.Ms).ToArray();
                        if (Show("graph"))
                        {
                            // Spikes marked by what caused them (the stutter told nearest in time), and the CPU's time under the frame's.
                            double lastT = f10.Length > 0 ? f10[f10.Length - 1].T : 0, gm = g10.Length > 0 ? g10.OrderBy(v => v).ElementAt(g10.Length / 2) : 0;
                            var marks = new List<KeyValuePair<int, string>>();
                            for (int i = 0; i < f10.Length; i++)
                                if (f10[i].Ms > Math.Max(2.5 * gm, gm + 15))
                                {
                                    var at = DateTime.UtcNow.AddMilliseconds(-(lastT - f10[i].T));
                                    var near = stutters.OrderBy(x => Math.Abs((x.Key - at).TotalMilliseconds)).FirstOrDefault();
                                    marks.Add(new KeyValuePair<int, string>(i, near.Value != null && Math.Abs((near.Key - at).TotalSeconds) < 2 ? OverlayMath.Kind(near.Value) : "other"));
                                }
                            graph = g10; graphCpu = f10.Select(f => f.Cpu).ToArray(); graphMarks = marks.ToArray();
                            if (g10.Length > 10) t.Add("G");
                        }
                        if (Show("limits") && sec.Count > 0)
                        {
                            double fm = sec.Average(f => f.Ms), cpu = sec.Average(f => f.Cpu), gpu = sec.Average(f => f.Gpu), scr = sec.Where(f => f.ToScreen > 0).Select(f => f.ToScreen).DefaultIfEmpty(double.NaN).Average();
                            var by = OverlayMath.HeldBackBy(fm, cpu, gpu); double top = Math.Max(fm, Math.Max(cpu, gpu));
                            t.Add("H|What limits the frame|" + (by ?? ""));
                            if (!double.IsNaN(cpu)) t.Add($"B|CPU|{cpu:0.0} ms|{cpu / top:0.000}|0");
                            if (!double.IsNaN(gpu)) t.Add($"B|Graphics card|{gpu:0.0} ms|{gpu / top:0.000}|1");
                            double cw = Avg(sec.Select(f => f.CpuWait)), gw = Avg(sec.Select(f => f.GpuWait));
                            if (!double.IsNaN(cw) || !double.IsNaN(gw)) t.Add("R|Idle: CPU on card · card on CPU|" + (double.IsNaN(cw) ? "-" : $"{cw:0.0}") + " · " + (double.IsNaN(gw) ? "-" : $"{gw:0.0}") + " ms");
                        }
                        // What reaches the screen: frames shown, dropped and generated, pacing, latency and how they get there.
                        var s10 = live.Last(10000).ToList();
                        if (s10.Count > 20 && Show("screen"))
                        {
                            t.Add("H|On the screen|last 10 s");
                            double span = Math.Max(1, s10.Sum(f => f.Ms)); int dropped = s10.Count(f => f.Dropped), gen = s10.Count(f => f.Generated);
                            t.Add($"R|Frames shown per second|{(s10.Count - dropped) * 1000 / span:0}");
                            if (dropped > 0) t.Add($"R|Frames never shown|{dropped}|" + (dropped > s10.Count * 0.05 ? "w" : ""));
                            if (gen > 0) t.Add($"R|Generated frames|{100.0 * gen / s10.Count:0}%");
                            var ms = s10.Select(f => f.Ms).OrderBy(v => v).ToList(); double medMs = ms[ms.Count / 2];
                            double onTime = 100.0 * s10.Count(f => Math.Abs(f.Ms - medMs) <= Math.Max(2, medMs * 0.1)) / s10.Count;
                            t.Add($"R|Evenly paced|{onTime:0}%, worst {ms[ms.Count - 1]:0} ms|" + (onTime < 60 ? "b" : onTime < 80 ? "w" : ""));
                            double ae = Avg(s10.Select(f => Math.Abs(f.AnimErr))); if (!double.IsNaN(ae) && ae > 0) t.Add($"R|Animation error|{ae:0.0} ms");
                            double lat = Avg(s10.Select(f => f.Latency)); if (!double.IsNaN(lat) && lat > 0) t.Add($"R|Input latency|{lat:0} ms|" + (lat > 100 ? "b" : lat > 60 ? "w" : ""));
                            double scr10 = Avg(s10.Select(f => f.ToScreen)); if (!double.IsNaN(scr10)) t.Add($"R|Present to screen|{scr10:0} ms");
                            var pm = live.PresentMode; string how = pm.Contains("Independent Flip") ? "direct" : pm.Contains("Composed") ? "via compositor" : pm;
                            if (how != "") t.Add($"R|Presented|{how}" + (live.Sync == "" ? "" : $", V-Sync {(live.Sync == "0" ? "off" : "on")}"));
                        }
                        if (Show("card")) {
                        t.Add("H|Graphics card|" + (card?.Name ?? "").Replace("NVIDIA GeForce ", "").Replace("AMD Radeon ", ""));
                        if (cr?.Busy != null) t.Add($"R|Load|{cr.Busy:0}%" + (cr.CoreMhz > 0 ? $" at {cr.CoreMhz / 1000:0.00} GHz" : ""));
                        if (cr?.Temp > 0) t.Add($"R|Temperature|{cr.Temp:0}\u00B0C" + (cr.Hotspot > 0 ? $", hotspot {cr.Hotspot:0}\u00B0C" : "") + (cr.MemTemp > 0 ? $", memory {cr.MemTemp:0}\u00B0C" : "") + "|" + (cr.Temp >= 90 || cr.Hotspot >= 105 ? "b" : cr.Temp >= 83 || cr.Hotspot >= 100 || cr.MemTemp >= 100 ? "w" : "") + "|temp");
                        if (cr?.PowerW > 0) t.Add($"R|Power|{cr.PowerW:0} W" + (cr.PowerLimitW > 0 ? $" of {cr.PowerLimitW:0} W" : ""));
                        else if (cr?.PowerShare > 0) t.Add($"R|Power|{cr.PowerShare:0}% of its limit");
                        if (cr?.FanPct > 0) t.Add($"R|Fan|{cr.FanPct:0}%"); else if (cr?.FanRpm > 0) t.Add($"R|Fan|{cr.FanRpm:0} rpm");
                        if (cr?.Throttle is int thr && (thr & 0x6C) != 0) t.Add("W|Card slowing itself down|" + string.Join(", ", new[] { (thr & 0x4) != 0 ? "power limit" : null, (thr & 0x60) != 0 ? "heat" : null, (thr & 0x8) != 0 ? "current" : null }.Where(x => x != null)));
                        if (vram > 0)
                        {
                            var old = vramHist.Count > 0 ? vramHist.Peek().Value : vram; var trend = vram - old > 256 ? " \u2191" : old - vram > 256 ? " \u2193" : "";
                            double share = cardMb > 0 ? vram / cardMb : 0;
                            t.Add($"R|Video memory, game|{vram / 1024:0.0}" + (cardMb > 0 ? $" of {cardMb / 1024:0} GB" : " GB") + trend + "|" + (share >= 0.97 ? "b" : share >= 0.9 ? "w" : "") + "|vram");
                        }
                        }
                        if (tsnap != null && Show("given"))
                        {
                            // The Lab's card timer: what the card was given, read the same way in every build.
                            float P(string n, int i = 0) { var e = tsnap.Entries.FirstOrDefault(x => x.Kind == HookReader.PlotValue && x.Name == n); return e == null ? 0 : i == 0 ? e.A : i == 1 ? e.B : e.C; }
                            t.Add("H|What the game asks of the card|");
                            if (P("render size") > 0 && P("output size") > 0) t.Add($"R|Render \u2192 output|{P("render size"):0}x{P("render size", 1):0} \u2192 {P("output size"):0}x{P("output size", 1):0} ({100 * P("render size") / P("output size"):0}%)");
                            bool rt = P("ray tracing", 1) > 0 || P("ray tracing") > 0;
                            double handed = tsnap.PeriodMs > 0 ? tsnap.Presents * 1000.0 / tsnap.PeriodMs : 0, shownFps = sec.Count > 0 ? sec.Count * 1000 / Math.Max(1, sec.Sum(f => f.Ms)) : 0;
                            bool fg = sec.Any(f => f.Generated) || (handed > 0 && shownFps > handed * 1.6);
                            t.Add("R|Ray tracing, frame generation|" + (rt ? "on" : "off") + ", " + (handed > 0 && shownFps > 0 ? (fg ? "on" : "off") : "?"));
                            var kinds = tsnap.Entries.Where(x => x.Kind == HookReader.PlotValue && x.Name.StartsWith("video memory: ") && x.Name != "video memory: pools" && x.A >= 16).OrderByDescending(x => x.A).Select(x => $"{x.Name.Substring(14)} {x.A / 1024:0.0}").ToList();
                            foreach (var k in kinds.Take(3)) { int sp = k.LastIndexOf(' '); t.Add($"R|Video memory, {k.Substring(0, sp)}|{k.Substring(sp + 1)} GB"); }
                            float made = P("memory made"); if (made >= 1) t.Add($"R|Video memory added|{made:0} MB/s");
                            float pipes = P("pipelines made"); t.Add("R|Shaders built|" + (pipes > 0 ? $"{pipes:0.#}/s" + (P("pipelines made", 2) >= 1 ? $", longest {P("pipelines made", 2):0} ms" : "") : "none"));
                            t.Add($"R|Waiting on the card|{P("waits"):0.0} ms|" + (P("waits") > 2 ? "w" : ""));
                            if (P("waits on other threads") >= 0.1) t.Add($"R|Other threads waiting|{P("waits on other threads"):0.0} ms");
                            if (P("waits", 1) >= 1) t.Add($"R|Presenting a frame|{P("waits", 1):0.0} ms");
                            if (P("waits", 2) >= 1) t.Add($"R|Submitting work|{P("waits", 2):0.0} ms");
                        }
                        if ((cpuPct >= 0 || ramGb > 0) && Show("cpu"))
                        {
                            t.Add("H|CPU and memory|" + CpuName);
                            if (cpuPct >= 0) t.Add($"R|Game CPU|{Math.Min(100, cpuPct):0}%" + (threadPct >= 0 ? $", busiest thread {threadPct:0}%" : "") + "|" + (threadPct >= 95 ? "w" : ""));
                            if (ramGb > 0) t.Add($"R|Game RAM|{ramGb:0.0} GB||ram");
                            if (ZWin.Memory(out var commitMb, out var limitMb, out var freeMb)) t.Add($"R|PC RAM free|{freeMb / 1024:0.0} GB|" + (freeMb < 1024 ? "b" : freeMb < 2048 ? "w" : ""));
                        }
                        if (readMbS >= 0 && Show("cpu")) t.Add($"R|Disk reads|{readMbS:0} MB/s");
                        if (coreNow != null && Show("cores")) t.Add("C|Each CPU thread, whole PC|" + string.Join(",", coreNow.Select(v => v.ToString("0", CultureInfo.InvariantCulture))));
                        if (snap != null && hook != null && !hook.Outside && Show("build"))
                        {
                            t.Add("H|The build's own counts|");
                            t.Add("R|Shaders being made|" + (snap.Plot("pipelines being made") is float pm ? $"{pm:0}" : snap.Compiling ? "yes" : "0"));
                            if (snap.Plot("draws dropped") is float dd) t.Add($"R|Draws skipped|{dd:0}");
                            if (snap.GameFrames > 0 && snap.PeriodMs > 0) t.Add($"R|Game frames / shown|{snap.GameFrames * 1000 / snap.PeriodMs:0} / {snap.Presents * 1000 / snap.PeriodMs:0}");
                        }

                        // The heaviest work on the card: only while the hook is read in detail (Play's Detailed, or a HOOK=2 run).
                        // The card's time by the game's own passes, then the build's additions by tag, then "other": the same
                        // rows in every build (CardNames), adding up to the card's busy time.
                        double cardBusy = sec.Count > 0 ? sec.Average(f => f.Gpu) : 0; if (double.IsNaN(cardBusy)) cardBusy = 0;
                        var rows = snap == null ? null : CardNames.Breakdown(snap.Entries, cardBusy);
                        if (rows != null && rows.Count > 0 && rows.Any(r => r.Kind != "other") && Show("cardtime"))
                        {
                            t.Add("H|Card time per frame|");
                            var shown = rows.Where(r => r.Kind != "other").Take(5).ToList();
                            foreach (var r in shown) t.Add($"R|{r.Name}" + (r.Top != null ? $"  \u00B7  {r.Top}" : "") + $"|{r.Ms:0.0} ms");
                            double rest = rows.Except(shown).Sum(r => r.Ms);
                            if (rest > 0.05) t.Add($"R|Everything else|{rest:0.0} ms");
                        }
                        if (stutters.Count > 0 && Show("stutters"))
                        {
                            t.Add($"H|Stutters|{stutters.Count} in 5 min, {stutterTotal} total");
                            // By kind (shaders built, video memory made, present took ...), the most often first: each stutter's own
                            // numbers differ, so grouping the whole text would list every stutter once.
                            var causes = stutters.SelectMany(x => x.Value.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries)
                                    .Select(p => System.Text.RegularExpressions.Regex.Replace(p, @"\([^)]*\)|\d[\d.,]*\s*(ms|MB|GB|s)?\b", "").Replace("  ", " ").Trim()).Where(p => p != "").Distinct())
                                .GroupBy(k => k).OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Count()}\u00D7 {g.Key}");
                            t.Add("W|" + string.Join(" \u00B7 ", causes) + $"|{(DateTime.UtcNow - stutters[stutters.Count - 1].Key).TotalSeconds:0} s ago");
                        }
                    }
                    text = t.ToArray();
                }
            }
            catch (Exception ex) { Runner.Event("overlay: stopped reading: " + ex.Message); }
            finally { hook?.Dispose(); timer?.Dispose(); foreach (var k in keep.Values) try { k.Dispose(); } catch { } }
        }
    }
}
