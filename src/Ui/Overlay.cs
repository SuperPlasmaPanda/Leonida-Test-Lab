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
        readonly string path; long pos; string partial = ""; Encoding enc = Encoding.UTF8; int iT = -1, iMs = -1, iCpu = -1, iGpu = -1, iShow = -1, iDisp = -1, iLat = -1, iCw = -1, iGw = -1, iAe = -1, iType = -1, iMode = -1, iSync = -1, iTear = -1;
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
                if (fs.Length < pos) { pos = 0; partial = ""; iT = -1; enc = Encoding.UTF8; }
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
                        iType = h.IndexOf("FrameType"); iMode = h.IndexOf("PresentMode"); iSync = h.IndexOf("SyncInterval"); iTear = h.IndexOf("AllowsTearing"); if (iT < 0) iT = h.IndexOf("TimeInSeconds"); continue; }
                    if (c.Length <= Math.Max(iT, iMs)) continue;
                    double N(int i) => i >= 0 && i < c.Length && double.TryParse(c[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
                    string S(int i) => i >= 0 && i < c.Length ? c[i] : "";
                    var f = new F { T = N(iT), Ms = N(iMs), Cpu = N(iCpu), Gpu = N(iGpu), ToScreen = N(iShow), Shown = N(iDisp), Latency = N(iLat), CpuWait = N(iCw), GpuWait = N(iGw), AnimErr = N(iAe) };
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
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        const int HotId = 0x4C54, GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000;

        // bench: the benchmark run it is over (null: Play). In a benchmark it reads the run's own PresentMon file and the hook
        // along with the run's own reader: nothing more is captured, and the hook stays at the run's level.
        readonly string bench;
        string Mode => bench != null ? MainUi.BenchOverlayMode : MainUi.OverlayMode;
        readonly Process game; readonly int pid; readonly StackPanel lines = new StackPanel { Width = PanelW };   // (a fixed width: one long line never stretches the panel and pushes the values off the screen)
        const double PanelW = 330;
        readonly DispatcherTimer tick; Thread reader; volatile bool closing; volatile string[] text = new string[0];
        bool liveAsked, liveOk, keyOn; string[] shown; string hiddenWhy = "";

        public Overlay(Process game, string bench = null)
        {
            this.game = game; pid = game.Id; this.bench = bench;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize; Focusable = false; IsHitTestVisible = false;
            Content = new Border { Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x12, 0x0F, 0x18)), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 7), Child = lines };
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
            Closed += (s, e) => { closing = true; try { if (keyOn) UnregisterHotKey(new WindowInteropHelper(this).Handle, HotId); } catch { } if (liveAsked) try { Helper.Request("live_stop", new string[0], 5000); } catch { } };
            Opacity = 0; Show(); Hide();   // (made now so its key works; shown when the mode is on and the game is in front)
            tick = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
            tick.Tick += (s, e) => Place(); tick.Start();
            reader = new Thread(Read) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "overlay" }; reader.Start();
        }

        void Cycle()
        {
            if (bench != null) return;
            var next = MainUi.OverlayMode == "off" ? "small" : MainUi.OverlayMode == "small" ? "detailed" : "off";
            Lab.Set("Overlay", next); Runner.Event("overlay: " + next + " (" + OverlayKey.Shown() + ")");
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
            if (!show) { if (IsVisible) Hide(); return; }
            var t = text; if (shown == null || !shown.SequenceEqual(t)) { Fill(t); shown = t; }
            var p = new POINT(); ClientToScreen(gw, ref p); var dpi = VisualTreeHelper.GetDpi(this);
            // Below the game's health and stamina bars in its top left corner, wherever the window is and whatever its shape:
            // from its own picture's size (a 4:3 picture is as tall as a 16:9 one, so the height decides how far down).
            GetClientRect(gw, out var cr); int cw = cr.R - cr.L, ch = cr.B - cr.T;
            // (measured on Max's picture at 1152 high: the icons' left edge 34 px in, the third bar's foot at 114 px, 15 px
            // between bars: the panel starts one such gap below it)
            Left = (p.X + Math.Max(12, ch * 0.0295)) / dpi.DpiScaleX; Top = (p.Y + Math.Max(12, ch * 0.112)) / dpi.DpiScaleY; Opacity = 1;
            if (!IsVisible) Show();
            if (bench != null) SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);   // (above the game, which the runner keeps on top: topmost, no move, size or focus)
        }

        static readonly FontFamily Ui = new FontFamily("Segoe UI");
        static SolidColorBrush Br(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
        static readonly SolidColorBrush Ink = Br(0xEE, 0xE8, 0xF2), Soft = Br(0xC9, 0xC1, 0xD6), Muted = Br(0x8E, 0x85, 0xA0), Rule = Br(0x3A, 0x33, 0x46), Cpu = Br(0x8F, 0xB8, 0xFF), Card = Br(0xFF, 0xA4, 0x5C), Warn = Br(0xFF, 0xC8, 0x6B);
        TextBlock Tx(string s, double size, Brush b, FontWeight? w = null) => new TextBlock { Text = s, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = Ui, FontSize = size, Foreground = b, FontWeight = w ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Bottom };
        UIElement Pair(UIElement l, UIElement r, double top)
        {
            var d = new DockPanel { LastChildFill = true, Margin = new Thickness(0, top, 0, 0) };
            if (r != null) { DockPanel.SetDock(r, Dock.Right); d.Children.Add(r); ((FrameworkElement)r).Margin = new Thickness(14, 0, 0, 0); }
            d.Children.Add(l); return d;
        }
        void Fill(string[] t)
        {
            lines.Children.Clear();
            foreach (var line in t)
            {
                var c = line.Split('|');
                switch (c[0])
                {
                    case "T": lines.Children.Add(Pair(Tx(c[1], 17, Ink, FontWeights.SemiBold), c.Length > 2 && c[2] != "" ? Tx(c[2], 12, Soft) : null, 0)); break;
                    case "H": lines.Children.Add(Pair(Tx(c[1].ToUpperInvariant(), 10, Muted, FontWeights.SemiBold), c.Length > 2 && c[2] != "" ? Tx(c[2], 10.5, Muted) : null, 8)); break;
                    case "R": lines.Children.Add(Pair(Tx(c[1], 12.5, Soft), c.Length > 2 && c[2] != "" ? Tx(c[2], 12.5, Ink) : null, 1)); break;
                    case "W": { var w = Tx(c[1], 12.5, Warn); w.TextWrapping = TextWrapping.Wrap; lines.Children.Add(Pair(w, c.Length > 2 && c[2] != "" ? Tx(c[2], 11.5, Muted) : null, 1)); break; }
                    case "B":
                        {
                            lines.Children.Add(Pair(Tx(c[1], 12.5, Soft), Tx(c[2], 12.5, Ink), 1));
                            double.TryParse(c[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var fill);
                            var bar = new Grid { Height = 4, Margin = new Thickness(0, 2, 0, 3) };
                            bar.Children.Add(new Border { Background = Rule, CornerRadius = new CornerRadius(2) });
                            bar.Children.Add(new Border { Background = c[4] == "0" ? Cpu : Card, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(2, PanelW * Math.Min(1, fill)) });
                            lines.Children.Add(bar); break;
                        }
                    case "G": lines.Children.Add(Graph(graph)); break;
                }
            }
        }
        // The last 10 s of frame times, newest on the right; its scale fits the worst frame, with a line at 2x the median.
        UIElement Graph(double[] ms)
        {
            const double W = PanelW, H = 40; var cv = new Canvas { Width = W, Height = H, Margin = new Thickness(0, 6, 0, 2), ClipToBounds = true };
            if (ms.Length < 2) return cv;
            var sorted = ms.OrderBy(v => v).ToArray(); double med = sorted[sorted.Length / 2], max = Math.Max(med * 2.5, sorted[sorted.Length - 1]) * 1.05;
            double y2 = H - H * (2 * med) / max;
            cv.Children.Add(new System.Windows.Shapes.Line { X1 = 0, X2 = W, Y1 = y2, Y2 = y2, Stroke = Rule, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 } });
            var lbl = Tx($"{2 * med:0} ms", 9, Muted); Canvas.SetLeft(lbl, 0); Canvas.SetTop(lbl, Math.Max(0, y2 - 12)); cv.Children.Add(lbl);
            var pl = new System.Windows.Shapes.Polyline { Stroke = Card, StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round };
            for (int i = 0; i < ms.Length; i++) pl.Points.Add(new Point(W * i / (ms.Length - 1), H - H * Math.Min(ms[i], max) / max));
            cv.Children.Add(pl); return cv;
        }

        // The readings, four times a second, off the window's thread. Lines: "T|big|right" (the fps line), "H|section|right",
        // "R|left|right", "B|left|right|fill 0-1|colour 0 CPU 1 card", "W|warning", "G" (the frame-time graph: graph[]).
        volatile double[] graph = new double[0];
        [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr h, out IoCounters c);
        [StructLayout(LayoutKind.Sequential)] struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
        // The mean of the numbers that are there (PresentMon writes NA where it has none), NaN when none are.
        static double Avg(IEnumerable<double> xs) { double sum = 0; int n = 0; foreach (var x in xs) if (!double.IsNaN(x)) { sum += x; n++; } return n > 0 ? sum / n : double.NaN; }
        void Read()
        {
            // Frame times: the Lab's live capture until a benchmark's own begins (the runner ends the live one first), then the benchmark's.
            string benchCsv = bench != null ? Lab.R(bench + "-presentmon.csv") : null; bool onBench = false;
            var live = new LiveFrames(Lab.R("live-presentmon.csv"));
            HookReader hook = null, timer = null; HookSnapshot tsnap = null; DateTime hookTry = DateTime.MinValue, slowAt = DateTime.MinValue; var timerSeen = new HashSet<ulong>();
            double vram = -1, cardMb = 0; var vramHist = new Queue<KeyValuePair<DateTime, double>>(); HookSnapshot snap = null;
            int stutterTotal = 0, stutterSeen = 0;
            var stutters = new List<KeyValuePair<DateTime, string>>(); var added = new List<LiveFrames.F>();
            Card card = null; CardReading cr = null; var keep = new Dictionary<string, PerformanceCounter>();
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
                    // Once a second: the card, the game's CPU, its busiest thread, its memory and how fast it reads from disk.
                    if (DateTime.UtcNow > slowAt)
                    {
                        var now = DateTime.UtcNow; double dt = (now - lastSlow).TotalSeconds; slowAt = now.AddSeconds(1);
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
                    var w30 = live.Last(30000).Select(f => f.Ms).ToList();
                    if (sec.Count > 0)
                    {
                        // Now (the last second), then the average and lows of the same last 30 s: a low is never set
                        // against a different stretch of time than its average.
                        double fps = sec.Count * 1000 / Math.Max(1, sec.Sum(f => f.Ms)), avg = w30.Count * 1000 / Math.Max(1, w30.Sum()), low = OverlayMath.Low1(w30), low01 = OverlayMath.Low01(w30);
                        t.Add($"T|{fps:0} fps|" + (double.IsNaN(low) || w30.Count < 100 ? "" : $"30 s: avg {avg:0} \u00B7 1% {low:0}" + (double.IsNaN(low01) ? "" : $" \u00B7 0.1% {low01:0}")));
                    }
                    else if (snap != null && snap.FrameMsAvg > 0) t.Add($"T|{1000 / snap.FrameMsAvg:0} fps|the build's count");
                    else t.Add("T|" + (have ? "Waiting for frames\u2026" : bench != null ? "Starting frame timing\u2026" : "Starting frame timing\u2026") + "|");
                    if (Mode == "detailed")
                    {
                        var g10 = live.Last(10000).Select(f => f.Ms).ToArray(); graph = g10; if (g10.Length > 10) t.Add("G");
                        if (sec.Count > 0)
                        {
                            double fm = sec.Average(f => f.Ms), cpu = sec.Average(f => f.Cpu), gpu = sec.Average(f => f.Gpu), scr = sec.Where(f => f.ToScreen > 0).Select(f => f.ToScreen).DefaultIfEmpty(double.NaN).Average();
                            var by = OverlayMath.HeldBackBy(fm, cpu, gpu); double top = Math.Max(fm, Math.Max(cpu, gpu));
                            t.Add("H|Holding the frame back|" + (by ?? ""));
                            if (!double.IsNaN(cpu)) t.Add($"B|CPU busy|{cpu:0.0} ms|{cpu / top:0.000}|0");
                            if (!double.IsNaN(gpu)) t.Add($"B|Graphics card busy|{gpu:0.0} ms|{gpu / top:0.000}|1");
                            double cw = Avg(sec.Select(f => f.CpuWait)), gw = Avg(sec.Select(f => f.GpuWait));
                            if (!double.IsNaN(cw) || !double.IsNaN(gw)) t.Add("R|Waiting: CPU for the card · card for the CPU|" + (double.IsNaN(cw) ? "-" : $"{cw:0.0}") + " · " + (double.IsNaN(gw) ? "-" : $"{gw:0.0}") + " ms");
                        }
                        // What reaches the screen: frames shown, dropped and generated, pacing, latency and how they get there.
                        var s10 = live.Last(10000).ToList();
                        if (s10.Count > 20)
                        {
                            t.Add("H|On the screen|last 10 s");
                            double span = Math.Max(1, s10.Sum(f => f.Ms)); int dropped = s10.Count(f => f.Dropped), gen = s10.Count(f => f.Generated);
                            t.Add($"R|Frames shown a second|{(s10.Count - dropped) * 1000 / span:0}" + (dropped > 0 ? $" · {dropped} never shown" : ""));
                            if (gen > 0) t.Add($"R|Made by frame generation|{100.0 * gen / s10.Count:0}% of frames");
                            var ms = s10.Select(f => f.Ms).OrderBy(v => v).ToList(); double medMs = ms[ms.Count / 2];
                            double onTime = 100.0 * s10.Count(f => Math.Abs(f.Ms - medMs) <= Math.Max(2, medMs * 0.1)) / s10.Count;
                            t.Add($"R|Frame pacing (within 10% of usual)|{onTime:0}% · worst {ms[ms.Count - 1]:0} ms");
                            double ae = Avg(s10.Select(f => Math.Abs(f.AnimErr))); if (!double.IsNaN(ae) && ae > 0) t.Add($"R|Animation error (smoothness)|{ae:0.0} ms");
                            double lat = Avg(s10.Select(f => f.Latency)); if (!double.IsNaN(lat) && lat > 0) t.Add($"R|Input to screen (latency)|{lat:0} ms");
                            double scr10 = Avg(s10.Select(f => f.ToScreen)); if (!double.IsNaN(scr10)) t.Add($"R|From present to the screen|{scr10:0} ms");
                            var pm = live.PresentMode; string how = pm.Contains("Independent Flip") ? "straight to the screen" : pm.Contains("Composed") ? "through Windows' compositor (more latency)" : pm;
                            if (how != "") t.Add($"R|{how}|V-Sync {(live.Sync == "0" ? "off" : live.Sync == "" ? "?" : "on")}" + (live.Tearing == "1" ? " · tearing allowed" : ""));
                        }
                        t.Add("H|Graphics card|" + (card?.Name ?? "").Replace("NVIDIA GeForce ", "").Replace("AMD Radeon ", ""));
                        var parts = new List<string>();
                        if (cr?.Busy != null) parts.Add($"busy {cr.Busy:0}%"); if (cr?.CoreMhz > 0) parts.Add($"{cr.CoreMhz / 1000:0.00} GHz"); if (cr?.Temp > 0) parts.Add($"{cr.Temp:0}\u00B0C"); if (cr?.PowerW > 0) parts.Add($"{cr.PowerW:0} W"); else if (cr?.PowerShare > 0) parts.Add($"power {cr.PowerShare:0}%");
                        if (parts.Count > 0) t.Add("R|" + string.Join(" \u00B7 ", parts) + "|");
                        var p2 = new List<string>();
                        if (cr?.Hotspot > 0) p2.Add($"hotspot {cr.Hotspot:0}\u00B0C"); if (cr?.MemTemp > 0) p2.Add($"memory {cr.MemTemp:0}\u00B0C"); if (cr?.MemMhz > 0) p2.Add($"memory {cr.MemMhz / 1000:0.00} GHz"); if (cr?.FanPct > 0) p2.Add($"fan {cr.FanPct:0}%"); else if (cr?.FanRpm > 0) p2.Add($"fan {cr.FanRpm:0} rpm");
                        if (cr?.PowerW > 0 && cr?.PowerLimitW > 0) p2.Add($"power {100 * cr.PowerW / cr.PowerLimitW:0}% of its limit");
                        if (p2.Count > 0) t.Add("R|" + string.Join(" \u00B7 ", p2) + "|");
                        if (cr?.Throttle is int thr && (thr & 0x6C) != 0) t.Add("W|Slowed down by the card itself|" + string.Join(", ", new[] { (thr & 0x4) != 0 ? "power limit" : null, (thr & 0x60) != 0 ? "heat" : null, (thr & 0x8) != 0 ? "current" : null }.Where(x => x != null)));
                        if (vram > 0)
                        {
                            var old = vramHist.Count > 0 ? vramHist.Peek().Value : vram; var trend = vram - old > 256 ? " \u2191" : old - vram > 256 ? " \u2193" : "";
                            t.Add($"R|Video memory (the game's)|{vram / 1024:0.0}" + (cardMb > 0 ? $" of {cardMb / 1024:0} GB" : " GB") + trend);
                        }
                        if (tsnap != null)
                        {
                            // The Lab's card timer: what the card was given, read the same way in every build.
                            float P(string n, int i = 0) { var e = tsnap.Entries.FirstOrDefault(x => x.Kind == HookReader.PlotValue && x.Name == n); return e == null ? 0 : i == 0 ? e.A : i == 1 ? e.B : e.C; }
                            t.Add("H|What the card is given|card timer");
                            if (P("render size") > 0 && P("output size") > 0) t.Add($"R|Drawn at \u2192 shown at|{P("render size"):0}x{P("render size", 1):0} \u2192 {P("output size"):0}x{P("output size", 1):0} ({100 * P("render size") / P("output size"):0}%)");
                            bool rt = P("ray tracing", 1) > 0 || P("ray tracing") > 0;
                            double handed = tsnap.PeriodMs > 0 ? tsnap.Presents * 1000.0 / tsnap.PeriodMs : 0, shownFps = sec.Count > 0 ? sec.Count * 1000 / Math.Max(1, sec.Sum(f => f.Ms)) : 0;
                            bool fg = sec.Any(f => f.Generated) || (handed > 0 && shownFps > handed * 1.6);
                            t.Add("R|Ray tracing \u00B7 frame generation|" + (rt ? "on" : "off") + " \u00B7 " + (handed > 0 && shownFps > 0 ? (fg ? "on" : "off") : "?"));
                            var kinds = tsnap.Entries.Where(x => x.Kind == HookReader.PlotValue && x.Name.StartsWith("video memory: ") && x.Name != "video memory: pools" && x.A >= 16).OrderByDescending(x => x.A).Select(x => $"{x.Name.Substring(14)} {x.A / 1024:0.0}").ToList();
                            if (kinds.Count > 0) t.Add("R|Video memory, GB|" + string.Join(" \u00B7 ", kinds));
                            float made = P("memory made"); if (made >= 1) t.Add($"R|Video memory being made|{made:0} MB a second");
                            float pipes = P("pipelines made"); t.Add("R|Shaders built|" + (pipes > 0 ? $"{pipes:0.#} a second" + (P("pipelines made", 2) >= 1 ? $" \u00B7 longest {P("pipelines made", 2):0} ms" : "") : "none"));
                            t.Add($"R|Waiting for the card: frame's thread \u00B7 others|{P("waits"):0.0} \u00B7 {P("waits on other threads"):0.0} ms");
                            if (P("waits", 1) >= 1 || P("waits", 2) >= 1) t.Add($"R|Showing a frame \u00B7 handing work to the card|{P("waits", 1):0.0} \u00B7 {P("waits", 2):0.0} ms");
                        }
                        if (cpuPct >= 0 || ramGb > 0)
                        {
                            t.Add("H|CPU and memory|");
                            if (cpuPct >= 0) t.Add($"R|Game CPU {Math.Min(100, cpuPct):0}%" + (threadPct >= 0 ? $" \u00B7 busiest thread {threadPct:0}%" : "") + "|" + (ramGb > 0 ? $"in RAM {ramGb:0.0} GB" : ""));
                            if (ZWin.Memory(out var commitMb, out var limitMb, out var freeMb)) t.Add($"R|PC: RAM free \u00B7 memory in use|{freeMb / 1024:0.0} GB \u00B7 {100 * commitMb / Math.Max(1, limitMb):0}% of its limit");
                        }
                        t.Add("H|The build|" + (snap != null && hook != null && !hook.Outside ? "Lab-ready" : ""));
                        if (snap != null)
                        {
                            if (hook != null && !hook.Outside) t.Add("R|Shaders being made (the build's count)|" + (snap.Plot("pipelines being made") is float pm ? $"{pm:0}" : snap.Compiling ? "yes" : "0"));
                            if (snap.Plot("draws dropped") is float dd) t.Add($"R|Draws dropped (missing shaders)|{dd:0}");
                            if (snap.GameFrames > 0 && snap.PeriodMs > 0) t.Add($"R|Game frames / shown|{snap.GameFrames * 1000 / snap.PeriodMs:0} / {snap.Presents * 1000 / snap.PeriodMs:0}");
                        }
                        if (readMbS >= 0) t.Add($"R|Reading from disk|{readMbS:0} MB/s");
                        // The heaviest work on the card: only while the hook is read in detail (Play's Detailed, or a HOOK=2 run).
                        // The card's time by the game's own passes, then the build's additions by tag, then "other": the same
                        // rows in every build (CardNames), adding up to the card's busy time.
                        double cardBusy = sec.Count > 0 ? sec.Average(f => f.Gpu) : 0; if (double.IsNaN(cardBusy)) cardBusy = 0;
                        var rows = snap == null ? null : CardNames.Breakdown(snap.Entries, cardBusy);
                        if (rows != null && rows.Count > 0 && rows.Any(r => r.Kind != "other"))
                        {
                            t.Add("H|Where the card's time goes|per frame");
                            var shown = rows.Where(r => r.Kind != "other").Take(5).ToList();
                            foreach (var r in shown) t.Add($"R|{r.Name}" + (r.Top != null ? $"  \u00B7  {r.Top}" : "") + $"|{r.Ms:0.0} ms");
                            double rest = rows.Except(shown).Sum(r => r.Ms);
                            if (rest > 0.05) t.Add($"R|Everything else|{rest:0.0} ms");
                        }
                        if (stutters.Count > 0)
                        {
                            t.Add($"H|Stutters, last 5 min: {stutters.Count}|{stutterTotal} since the start");
                            // By kind (shaders built, video memory made, present took ...), the most often first: each stutter's own
                            // numbers differ, so grouping the whole text would list every stutter once.
                            var causes = stutters.SelectMany(x => x.Value.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries)
                                    .Select(p => System.Text.RegularExpressions.Regex.Replace(p, @"\([^)]*\)|\d[\d.,]*\s*(ms|MB|GB|s)?\b", "").Replace("  ", " ").Trim()).Where(p => p != "").Distinct())
                                .GroupBy(k => k).OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Count()}\u00D7 {g.Key}");
                            t.Add("W|" + string.Join(" \u00B7 ", causes) + $"|last {(DateTime.UtcNow - stutters[stutters.Count - 1].Key).TotalSeconds:0} s ago");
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
