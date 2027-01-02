// The overlay: a small see-through box of the Test Lab's own over the game's corner, while playing and over a benchmark (where
// its window also takes the key that stops the test, with the box itself switched off too). Off, Small (fps and 1% low) or Detailed (also what holds the frame back, video memory and its trend, the last
// stutter and its cause, and with the Lab hook the heaviest game phase on the card and game frames against frames shown).
// Ctrl+Shift+O cycles Off > Small > Detailed while playing and remembers it (Settings > Overlay while playing).
// The frames come from PresentMon (the helper, as for benchmarks), so the numbers are the benchmarks' numbers.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ltl
{
    public sealed class Overlay : Window
    {
        // bench: the benchmark run it is over (null: Play). In a benchmark it reads the run's own PresentMon file and the hook
        // along with the run's own reader: nothing more is captured, and the hook stays at the run's level.
        readonly string bench;
        // (Settings read at most twice a second: every row asks, and a timed run's disk should stay quiet)
        string Mode { get { var n = DateTime.UtcNow; if (n > modeAt) { modeNow = bench != null ? MainUi.BenchOverlayMode : OverlayModes.InGame(MainUi.OverlayMode, pressed, pressedOver); modeAt = n.AddMilliseconds(500); } return modeNow; } }
        // (the key is for this game alone: the next one starts as Settings says. A change in Settings meanwhile wins.)
        volatile string pressed, pressedOver;
        volatile string modeNow = "off"; DateTime modeAt = DateTime.MinValue;
        // (read from Settings once a second, not per row: the overlay must not keep the disk busy while a run is timed)
        static volatile string hide = "," + Lab.Get("OverlayHide", "") + ",";
        static bool Show(string id) => !hide.Contains("," + id + ",");
        readonly Process game; readonly int pid; readonly StackPanel lines = new StackPanel { Width = PanelW };   // (a fixed width: one long line never stretches the panel and pushes the values off the screen)
        internal const double PanelW = 330;
        readonly DispatcherTimer tick; Thread reader; static Thread lastReader; volatile bool closing; readonly AutoResetEvent wake = new AutoResetEvent(false); volatile string[] text = new string[0]; readonly OverGame over;
        volatile bool drawn; volatile int height; readonly StartWindow.Game begun = new StartWindow.Game();   // (the game itself draws: not over a small window its build opens before it)
        bool liveAsked, liveOk; string[] shown; string hiddenWhy = "";

        readonly bool barsStay;   // (the build leaves the game's bars in the middle 16:9 of a taller picture: OverlayMath.Place)
        public Overlay(Process game, string bench = null, bool barsStay16x9 = false)
        {
            this.game = game; barsStay = barsStay16x9; pid = game.Id; this.bench = bench;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize; Focusable = false; IsHitTestVisible = false;
            over = bench == null ? new OverGame(this, pid, Cycle) : new OverGame(this, pid, HoldToStop, MainUi.StopKey);
            Content = over.Body(new Border { Background = Panel, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 9, 14, 12), Child = lines });
            Closed += (s, e) => { closing = true; wake.Set(); shownHwnd = null; try { over.Dispose(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } };
            Opacity = 0; Show(); Hide();   // (made now so its key works; shown when the mode is on and the game is in front)
            tick = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
            tick.Tick += (s, e) => StandstillWatch.While("the overlay", Place); tick.Start();
            // (the one before may still be ending its frame times: this one begins its own after that)
            var before = lastReader; lastReader = reader = new Thread(() => { before?.Join(); Read(); }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "overlay" }; reader.Start();
        }

        void Cycle()
        {
            var set = MainUi.OverlayMode; var next = OverlayModes.Next(OverlayModes.InGame(set, pressed, pressedOver));
            pressedOver = set; pressed = next; modeAt = DateTime.MinValue; wake.Set(); if (Trace != null) try { File.AppendAllText(Trace, DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "\tKEY\t" + next + "\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } Runner.Event("overlay: " + next + " (" + OverlayKey.InUse() + ")");
        }

        // A test is stopped by holding the key; a tap is let pass.
        volatile int hold;
        void HoldToStop()
        {
            int mine = ++hold;
            new Thread(() => { if (Held(() => mine == hold && over.KeyDown, MainUi.StopHoldMs)) MainUi.StopByKey(bench); }) { IsBackground = true, Name = "stop key" }.Start();
        }
        internal static bool Held(Func<bool> down, int ms)
        {
            var since = Stopwatch.StartNew(); while (down()) { if (since.ElapsedMilliseconds >= ms) return true; Thread.Sleep(30); } return false;
        }

        // While the screen is photographed (MainUi.WithoutOverlay): seen by no one, whatever the tick does meanwhile.
        public volatile bool Aside;

        // Over the game's top left corner while it is in front and the mode is on; hidden otherwise.
        void Place()
        {
            if (closing) { tick.Stop(); return; }
            var at = over.None; try { game.Refresh(); if (game.HasExited) { Close(); return; } at = over.See(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            // Play: the overlay's key (OverlayKey, ~ unless changed) is taken only while the game has the keyboard, so it
            // types as usual everywhere else.
            // A test: the key that stops it, also while the keyboard is in a window that the game covers (the Lab gives it back to the
            // person's window when the game opens; with one screen that one can't be seen). Never while a window in sight has it.
            over.Key(at.HasKeyboard || (bench != null && at.CoversKeyboard));
            // Shown while the game is in front, or while what is in front is on another screen (playing on one screen
            // with a chat on another): never over another window on the game's own screen.
            bool front = at.HasKeyboard || at.OtherScreen;
            if (bench != null) front = true;   // (a benchmark keeps its game above the other windows: the overlay goes with it)
            height = (int)at.Height; string why = Mode == "off" ? null : at.Window == IntPtr.Zero ? "the game has no window yet" : at.Minimized ? "the game is minimized" : !front ? "another window is in front on the game's screen" : text.Length == 0 ? "no readings yet" : !drawn ? "the game draws no picture yet" : null;
            if (why != hiddenWhy) { if (Mode != "off") Runner.Event(why == null ? "overlay: shown" : "overlay: hidden: " + why); hiddenWhy = why; }
            bool show = Mode != "off" && why == null;
            if (!show) { if (IsVisible) Hide(); shownHwnd = null; return; }
            var t = text; if (shown == null || !shown.SequenceEqual(t)) { Fill(t); shown = t; }
            // Below the game's health and stamina bars, placed against the game's picture, not its window: a 16:9 picture in
            // a 4:3 window (the owner's 2048x1536) has black bars above and below, and the HUD sits on the picture. The picture's
            // shape is the card timer's output size when it is read; else the game's own 16:9.
            var spot = OverlayMath.Place(at.Width, at.Height, outAspect, barsStay); double scale = over.Scale;
            Left = (at.X + spot.Left) / scale; Top = (at.Y + spot.Top) / scale;
            // Never past the picture's foot: with every section on, the panel is shrunk to the room left below the bars.
            over.Fit(spot.Room / scale);
            Opacity = Aside ? 0 : 1;
            if (!IsVisible) Show();
            shownHwnd = over.Handle;
            if (bench != null) over.Raise();   // (above the game, which the runner keeps on top)
            if (Trace != null) Dispatcher.BeginInvoke(new Action(Traced), DispatcherPriority.Background);
        }
        // For tests of the overlay itself (LTL_OVERLAY_TRACE names a file): its size on the screen and what it says, at every change.
        static readonly string Trace = Environment.GetEnvironmentVariable("LTL_OVERLAY_TRACE"); string traced;
        void Traced()
        {
            var now = $"{ActualWidth:0.0}x{ActualHeight:0.0}\t{Mode}\t" + string.Join("\t", shown ?? new string[0]); if (now == traced) return; traced = now;
            try { File.AppendAllText(Trace, DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "\t" + now + "\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }

        // Look: one quiet ink panel; numbers right-aligned in even-width figures so they line up from row to row; colour
        // only where it means something (blue CPU, orange graphics card, amber a problem); sections parted by a hairline.
        static readonly FontFamily Ui = LabFont.Family, Display = LabFont.Family;
        static Brush Br(byte r, byte g, byte b, byte a = 0xFF) => Paint.Solid(Color.FromArgb(a, r, g, b));
        static readonly Brush Ink = Br(0xF3, 0xF0, 0xF7), Soft = Br(0xB8, 0xB1, 0xC6), Muted = Br(0x80, 0x79, 0x91), Rule = Br(0xFF, 0xFF, 0xFF, 0x16),
            Track = Br(0xFF, 0xFF, 0xFF, 0x12), Panel = Br(0x17, 0x14, 0x1E, 0xE0), Edge = Br(0xFF, 0xFF, 0xFF, 0x1C),
            Cpu = Br(0x8F, 0xB8, 0xFF), CpuLine = Br(0x8F, 0xB8, 0xFF, 0xB0), Card = Br(0xFF, 0xA4, 0x5C), CardFill = Br(0xFF, 0xA4, 0x5C, 0x2A), Warn = Br(0xFF, 0xC8, 0x6B), Bad = Br(0xFF, 0x6B, 0x6B),
            Shader = Br(0xC9, 0xA2, 0xFF), Stream = Br(0x6F, 0xD3, 0xC0);
        static Brush KindBrush(string k) => k == "shader" ? Shader : k == "streaming" ? Stream : k == "cpu" ? Cpu : k == "card" ? Card : Muted;
        internal static readonly string[] KindNames = { "shader", "streaming", "cpu", "card", "other" };
        static TextBlock Tx(string s, double size, Brush b, FontWeight? w = null)
        {
            var x = new TextBlock { Text = s, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = Ui, FontSize = size, Foreground = b, FontWeight = w ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Bottom };
            Typography.SetNumeralAlignment(x, FontNumeralAlignment.Tabular); Paint.FreeText(x); return x;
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
            var g = new DockPanel { LastChildFill = true, MinHeight = 43 };   // (as high while it only waits)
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
                var u = Tx(c.Length > 5 ? c[5] : "fps", c.Length > 5 ? 11 : 13, Muted); u.Margin = new Thickness(5, 0, 0, 7); left.Children.Add(u);
            }
            else left.Children.Add(Tx(c[1], 15, Soft));
            g.Children.Add(left); return g;
        }
        // What does come later (a second line of causes under the graph, a first frame that was never shown) keeps its room from then on.
        string roomFor; double room;
        void Fill(string[] t)
        {
            var now = Mode + hide; if (now != roomFor) { roomFor = now; room = 0; }
            PutLines(t); lines.MinHeight = 0; lines.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); lines.MinHeight = room = Math.Max(room, lines.DesiredSize.Height);
        }
        void PutLines(string[] t)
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
                    case "E": lines.Children.Add(Pair(Tx("\u00A0", 12.5, Soft), null, 2)); break;   // (room for a row)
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
                            var vals = (R(2) == "" ? string.Join(",", Enumerable.Repeat("0", Environment.ProcessorCount)) : R(2)).Split(',').Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0).ToArray();
                            lines.Children.Add(Pair(Tx(c[1], 12.5, Soft), Tx(R(2) == "" ? OverlayLines.None : $"{vals.Count(x => x >= 95)} near full", 11, Muted), 4));
                            var g = new UniformGrid { Rows = 1, Height = 18, Margin = new Thickness(0, 4, 0, 1) };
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
            var pl = new Polyline { Stroke = b, StrokeThickness = 1.2, Opacity = 0.85, StrokeLineJoin = PenLineJoin.Round };
            for (int i = 0; i < v.Length; i++) pl.Points.Add(new Point(W * i / (v.Length - 1), H - 1 - (H - 2) * (v[i] - lo) / (hi - lo)));
            cv.Children.Add(pl); return cv;
        }
        // The last 10 s of frame times, newest on the right: the frame (orange, filled) over the CPU's time (blue), a dashed
        // line at 2x the median, and a tick over each spike coloured by its cause, with a key of the causes shown.
        UIElement Graph(Drawn of)
        {
            var ms = of.Ms;
            const double W = PanelW, H = 46, Top = 14; var cv = new Canvas { Width = W, Height = H, Margin = new Thickness(0, 4, 0, 0), ClipToBounds = true };
            var box = new StackPanel(); box.Children.Add(cv);
            var cpu = of.Cpu; var marks = of.Marks;
            box.Children.Add(Key(ms.Length < 2 ? new string[0] : KindNames.Where(k => marks.Any(m => m.Value == k)))); if (ms.Length < 2) return box;
            var sorted = ms.OrderBy(v => v).ToArray(); double med = sorted[sorted.Length / 2], max = Math.Max(med * 2.5, sorted[sorted.Length - 1]) * 1.05;
            double Y(double v) => H - (H - Top) * Math.Min(v, max) / max;
            double X(int i) => W * i / (ms.Length - 1);
            double y2 = Y(2 * med);
            cv.Children.Add(new Line { X1 = 0, X2 = W, Y1 = y2, Y2 = y2, Stroke = Rule, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 2, 3 } });
            var lbl = Tx($"{2 * med:0} ms", 10, Muted); lbl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(lbl, W - lbl.DesiredSize.Width); Canvas.SetTop(lbl, Math.Max(0, y2 - lbl.DesiredSize.Height - 1)); cv.Children.Add(lbl);
            var area = new Polygon { Fill = CardFill }; var pl = new Polyline { Stroke = Card, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round };
            area.Points.Add(new Point(0, H));
            for (int i = 0; i < ms.Length; i++) { var p = new Point(X(i), Y(ms[i])); pl.Points.Add(p); area.Points.Add(p); }
            area.Points.Add(new Point(W, H));
            cv.Children.Add(area); cv.Children.Add(pl);
            if (cpu.Length == ms.Length)
            {
                // (over the frame time's line and in dashes: where the CPU takes the whole frame the two lie on each other, and
                //  the blue one was hidden under the orange one; now both show)
                var cl = new Polyline { Stroke = CpuLine, StrokeThickness = 1, StrokeLineJoin = PenLineJoin.Round, StrokeDashArray = new DoubleCollection { 3, 3 } };
                for (int i = 0; i < cpu.Length; i++) if (!double.IsNaN(cpu[i])) cl.Points.Add(new Point(X(i), Y(cpu[i])));
                cv.Children.Add(cl);
            }
            foreach (var m in marks.Where(m => m.Key < ms.Length))
                cv.Children.Add(new Rectangle { Width = 3, Height = 5, RadiusX = 1, RadiusY = 1, Fill = KindBrush(m.Value), Margin = new Thickness(Math.Max(0, Math.Min(W - 3, X(m.Key) - 1.5)), Math.Max(0, Y(ms[m.Key]) - 8), 0, 0) });
            return box;
        }
        // What the graph's colours mean: the two lines, then each cause marked. Always as high as its two lines, which hold every
        // cause: it took its second line only while it needed it, and everything below it moved down and up (Max, 1 Jan 2027).
        internal static FrameworkElement Key(IEnumerable<string> kinds)
        {
            var key = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            TextBlock K(Brush b, string n) { key.Children.Add(new Rectangle { Width = 8, Height = 3, Fill = b, Margin = new Thickness(0, 0, 4, 4), VerticalAlignment = VerticalAlignment.Center }); var t = Tx(n, 10.5, Muted); t.Margin = new Thickness(0, 0, 10, 0); key.Children.Add(t); return t; }
            var first = K(Card, "frame time"); K(CpuLine, "CPU time");
            foreach (var k in kinds) K(KindBrush(k), k == "cpu" ? "CPU stall" : k == "card" ? "card spike" : k);
            first.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); key.MinHeight = 2 * first.DesiredSize.Height;
            return key;
        }

        // The readings, four times a second, off the window's thread. Lines: "T|big|right" (the fps line), "H|section|right",
        // "R|left|right", "B|left|right|fill 0-1|colour 0 CPU 1 card", "W|warning", "G" (the frame-time graph: graph[]).
        sealed record Drawn(double[] Ms, double[] Cpu, KeyValuePair<int, string>[] Marks);   // (of one reading: a frame is never drawn with another reading's CPU time or mark)
        volatile Drawn graph = new Drawn(new double[0], new double[0], new KeyValuePair<int, string>[0]);
        // The overlay window on screen now (the runner keeps a benchmark's game on top just below it), or zero.
        public static IntPtr Shown { get { var h = shownHwnd; return h != null ? (IntPtr)h : IntPtr.Zero; } }
        static volatile object shownHwnd;
        volatile float outAspect;   // (the game's picture shape, from the card timer's output size; 0 until read)
        volatile Dictionary<string, double[]> spark = new Dictionary<string, double[]>();
        // The CPU's name, shortened ("AMD Ryzen 7 9800X3D 8-Core Processor" -> "Ryzen 7 9800X3D").
        static readonly string CpuName = ReadCpuName();
        static string ReadCpuName()
        {
            try
            {
                var n = System.Text.RegularExpressions.Regex.Replace(Os.Pc.CpuName() ?? "", @"\((R|TM)\)|\b\d+-Core Processor\b|\bProcessor\b|\bCPU\b|@.*$|^(AMD|Intel)\s+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                return System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " ").Trim();
            }
            catch { return ""; }
        }
        // The mean of the numbers that are there (PresentMon writes NA where it has none), NaN when none are.
        static double Avg(IEnumerable<double> xs) { double sum = 0; int n = 0; foreach (var x in xs) if (!double.IsNaN(x)) { sum += x; n++; } return n > 0 ? sum / n : double.NaN; }
        void Read()
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;   // (the lines are read back: with a comma in "0,5" the benchmark's bar never moved)
            // Frame times: the Lab's live capture until a benchmark's own begins (the runner ends the live one first), then the benchmark's.
            string benchCsv = bench != null ? Lab.R(bench + "-presentmon.csv") : null; bool onBench = false;
            string liveCsv = Lab.R("live-presentmon.csv"); var live = new LiveFrames(liveCsv); var liveStart = new LiveStart(); var liveSince = new Stopwatch();
            HookReader hook = null, timer = null; HookSnapshot tsnap = null; DateTime hookTry = DateTime.MinValue, timerTry = DateTime.MinValue, onSince = DateTime.MinValue, drawnAt = DateTime.MinValue, processAt = DateTime.MinValue, lastProcess = DateTime.MinValue, slowAt = DateTime.MinValue, hideAt = DateTime.MinValue; var timerSeen = new HashSet<ulong>(); DateTime timerRead = DateTime.MinValue, timerZero = DateTime.MinValue;
            try { timerZero = game.StartTime.ToUniversalTime(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            double vram = -1, cardMb = 0; var vramHist = new Queue<KeyValuePair<DateTime, double>>(); HookSnapshot snap = null;
            var timerSaid = new List<(DateTime When, double Ms, string Why)>(); bool world = false;   // (what the card timer said of stutters not seen among the frames yet)
            DateTime framesAt = DateTime.UtcNow; int stutterTotal = 0, stutterSeen = 0, ownTries = 0; DateTime ownTry = DateTime.MinValue;
            var stutters = new List<KeyValuePair<DateTime, string>>(); var handed = new Queue<HookSnapshot>(); var added = new List<LiveFrames.F>();
            Card card = null; CardReading cr = null; ICardReader cardNow = null; var meter = Os.Counters.Meter();
            var hist = new Dictionary<string, Queue<double>>(); double[] coreNow = null; string bestOf = null; double bestFps = double.NaN; DateTime bestAt = DateTime.MinValue;
            var o = new OverlayLines(); var cardTimes = new CardSplit(); var memoryKinds = new SteadyOrder(); string was = "off", failed = null; bool ready = false;
            void Keep(string k, double v) { if (!hist.TryGetValue(k, out var q)) hist[k] = q = new Queue<double>(); q.Enqueue(v); while (q.Count > 120) q.Dequeue(); }   // (a minute of half-second readings)
            double cpuPct = -1, threadPct = -1, ramGb = -1, readMbS = -1; TimeSpan lastCpu = TimeSpan.Zero; ulong lastRead = 0; var lastThreads = new Dictionary<int, TimeSpan>();
            try { card = Os.Cards.GameCard(pid) ?? Os.Cards.Main(); cardMb = card?.VramMb ?? 0; if (card != null) cardNow = Os.Cards.Reader(card); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            try
            {
                while (!closing)
                try
                {
                    wake.WaitOne(250); var mode = Mode; bool detailed = mode == "detailed";   // (at once when the key is pressed)
                    if (mode == "off") { text = new string[0]; was = mode; ready = false; continue; }
                    if (was == "off") onSince = DateTime.UtcNow;
                    if (benchCsv != null && !onBench && File.Exists(benchCsv)) { onBench = true; liveOk = true; live = new LiveFrames(benchCsv); stutters.Clear(); stutterTotal = stutterSeen = 0; }   // (the loading before it: hundreds of uneven frames that are no stutters of the test)
                    if (!liveAsked && !onBench) { liveAsked = true; var a = Os.Helper.Ensure() ? Os.Helper.Request("live", new[] { pid.ToString() }, 15000) : "error: the Test Lab's helper did not start"; liveOk = a.StartsWith("ok"); liveSince.Restart(); if (!liveOk) Runner.Event("overlay: no live frame times: " + a); }
                    if (hook == null && DateTime.UtcNow > hookTry) { hook = HookReader.Open(pid); hookTry = DateTime.UtcNow.AddSeconds(1); }
                    // (the Lab's card timer is there before a build's own hook: that one is looked for a while longer)
                    if (hook != null && hook.Outside && !hook.Passive && DateTime.UtcNow > ownTry && ownTries < 90)
                    {
                        ownTry = DateTime.UtcNow.AddSeconds(2); ownTries++; var own = HookReader.Open(pid, hook.Level);
                        if (own != null && !own.Outside) { hook.Dispose(); hook = own; snap = null; } else own?.Dispose();
                    }
                    if (hook != null) { hook.Passive = bench != null && HookRecord.Recording == pid; hook.Level = detailed ? HookReader.Detail : HookReader.Frames; }   // (during a benchmark the run's own reader asks: HookRecord.Start)
                    var s2 = hook?.Read(); if (s2 != null) snap = s2;
                    // The Lab's card timer: the readings that need no names (in a build with its own hook, read beside it).
                    var tnew = hook != null && hook.Outside ? s2 : null;
                    if (hook != null && hook.Outside) tsnap = snap;
                    else if (hook != null) { if (timer == null && DateTime.UtcNow > timerTry) { timerTry = DateTime.UtcNow.AddSeconds(1); timer = HookReader.OpenTimer(pid); } if (timer != null) { timer.Passive = true; var ts = timer.Read(); if (ts != null) tsnap = tnew = ts; } }
                    if (!detailed) cardTimes.Clear(); else if (s2 != null) cardTimes.Add(s2);
                    if (tnew != null && tnew.FrameMsAvg > 0) drawnAt = DateTime.UtcNow;
                    if (tnew != null) { handed.Enqueue(tnew); while (handed.Count > 0 && handed.Sum(h => h.PeriodMs) - handed.Peek().PeriodMs >= 5000) handed.Dequeue(); }
                    // Twice a second: the card, the game's CPU, its busiest thread, its memory and how fast it reads from disk
                    // (the settings once a second).
                    if (DateTime.UtcNow > slowAt)
                    {
                        var now = DateTime.UtcNow; slowAt = now.AddMilliseconds(500);
                        if (now > hideAt) { hide = "," + Lab.Get("OverlayHide", "") + ","; hideAt = now.AddSeconds(1); }
                        vram = meter.VramMb(pid); if (vram > 0) { vramHist.Enqueue(new KeyValuePair<DateTime, double>(now, vram)); while (vramHist.Count > 0 && (now - vramHist.Peek().Key).TotalSeconds > 30) vramHist.Dequeue(); }
                        // (every two seconds under the small strip, so the panel opens with these numbers instead of waiting for its second reading)
                        if (detailed || now > processAt)
                        {
                            double dt = (now - lastProcess).TotalSeconds; processAt = now.AddSeconds(2); lastProcess = now;
                            if (dt > 5) { lastCpu = TimeSpan.Zero; lastThreads.Clear(); lastRead = 0; if (detailed) slowAt = now.AddMilliseconds(200); }   // (too old to count from)
                            try { cr = cardNow?.Now(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                            try
                            {
                                game.Refresh(); var cpu = game.TotalProcessorTime; ramGb = game.WorkingSet64 / 1073741824.0;   // (what it holds in RAM: its committed memory counts the console memory it reserves)
                                if (lastCpu != TimeSpan.Zero && dt > 0) cpuPct = (cpu - lastCpu).TotalSeconds / dt / Environment.ProcessorCount * 100; lastCpu = cpu;
                                double best = 0; var seen = new Dictionary<int, TimeSpan>();
                                foreach (ProcessThread th in game.Threads) try { var tt = th.TotalProcessorTime; seen[th.Id] = tt; if (lastThreads.TryGetValue(th.Id, out var had) && dt > 0) best = Math.Max(best, (tt - had).TotalSeconds / dt * 100); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                                if (lastThreads.Count > 0) threadPct = Math.Min(100, best); lastThreads = seen;
                                if (meter.Used(pid, out var io)) { if (lastRead > 0 && dt > 0) readMbS = (io.ReadBytes - lastRead) / 1048576.0 / dt; lastRead = io.ReadBytes; }
                            }
                            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                            // Each logical CPU's load (the system's own counters), and a minute of the readings that drift.
                            coreNow = Show("cores") ? meter.CpuLoads() : null;
                            if (!detailed) { }
                            else { if (vram > 0) Keep("vram", vram); if (cr?.Temp > 0) Keep("temp", cr.Temp.Value); if (ramGb > 0) Keep("ram", ramGb); }
                        }
                    }
                    added.Clear(); bool have = liveOk && live.Update(added);   // (never a file left from another game)
                    if (have && !onBench && liveStart.Look(liveSince.Elapsed.TotalSeconds, added, new FileInfo(liveCsv).Length, tsnap?.FrameMsAvg > 0 ? 1000 / tsnap.FrameMsAvg : 0) is string lateRows) Runner.Event(lateRows);
                    if (added.Count > 0 || was == "off") framesAt = DateTime.UtcNow; bool still = (DateTime.UtcNow - framesAt).TotalSeconds > 5;   // (a frozen game: its last fps is not its fps now)
                    if (!drawn) drawn = begun.Look((DateTime.UtcNow - onSince).TotalSeconds, have && added.Count > 0 || onBench || tsnap?.FrameMsAvg > 0 || snap?.FrameMsAvg > 0, vram, height);
                    var sec = live.Last(1000).ToList(); var all = live.Frames.Select(f => f.Ms).ToList();
                    double med = all.Count > 0 ? all.OrderBy(v => v).ElementAt(all.Count / 2) : double.NaN;
                    if (tnew != null)   // (the card timer says what happened in each stutter: its word, not a guess)
                    {
                        // (it keeps its last 64, each with its milliseconds since it was loaded: in the first reading they may be old. One
                        //  that comes while it is being read is new, and tells when it was loaded, closer than the game's start does)
                        var read = DateTime.UtcNow; bool following = (read - timerRead).TotalSeconds < 2; timerRead = read;
                        foreach (var m in tnew.Messages.Where(m => m.Value.StartsWith("stutter: ") && timerSeen.Add(m.Key)))
                        {
                            var why = m.Value.Substring(m.Value.IndexOf("): ") + 3); var ms = System.Text.RegularExpressions.Regex.Match(m.Value, @"stutter: (\d+) ms");
                            if (following) timerZero = read.AddMilliseconds(-(double)m.Key);
                            var when = following || timerZero == DateTime.MinValue ? read : timerZero.AddMilliseconds(m.Key); if (when > read) when = read;
                            // (which frames are stutters is told by the frames themselves, as the result tells it: the timer names only those over 40 ms.
                            //  Its word is the cause of the one it means, whichever of the two comes first. Without the frames it is all there is)
                            double long_ = ms.Success ? double.Parse(ms.Groups[1].Value, U.Inv) : 0;
                            if (all.Count >= 30 && liveOk) { int its = OverlayMath.Meant(stutters, when, long_); if (its >= 0) stutters[its] = new KeyValuePair<DateTime, string>(stutters[its].Key, $"{why} ({long_:0} ms)"); else timerSaid.Add((when, long_, why)); }
                            else stutters.Add(new KeyValuePair<DateTime, string>(when, why + (ms.Success ? $" ({long_:0} ms)" : "")));
                        }
                    }
                    timerSaid.RemoveAll(c => (DateTime.UtcNow - c.When).TotalSeconds > 6);
                    // (menus and what comes before the world are no play: where the build says so, their frames are left out)
                    if (!onBench && !world && snap?.World == true) { world = true; stutters.Clear(); timerSaid.Clear(); stutterTotal = stutterSeen = 0; } bool playing = onBench || snap?.Menu != true;
                    foreach (var f in added.Where(f => playing && f.T >= added[added.Count - 1].T - 1000 && all.Count >= 30 && f.Ms > 2 * med && f.Ms > med + 8))
                    {
                        bool loading = snap != null && snap.World == false && snap.Menu == false && hook != null && hook.Level == HookReader.Detail;
                        int c = timerSaid.FindIndex(x => Math.Abs(x.Ms - f.Ms) <= 3); if (c >= 0) { stutters.Add(new KeyValuePair<DateTime, string>(DateTime.UtcNow, $"{timerSaid[c].Why} ({f.Ms:0} ms)")); timerSaid.RemoveAt(c); continue; }
                        stutters.Add(new KeyValuePair<DateTime, string>(DateTime.UtcNow, OverlayMath.StutterCause(snap?.Compiling == true, loading, cardMb > 0 && vram > 0 ? vram / cardMb : 0, f.Cpu, f.Gpu, readMbS > 200) + $" ({f.Ms:0} ms)"));
                    }
                    stutterTotal += stutters.Count - stutterSeen;
                    stutters.RemoveAll(x => (DateTime.UtcNow - x.Key).TotalMinutes > 5); stutterSeen = stutters.Count;
                    o.Begin(); var t = o.All;
                    spark = hist.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
                    var outE = tsnap?.Entries.FirstOrDefault(x => x.Kind == HookReader.PlotValue && x.Name == "output size");
                    if (outE != null && outE.A > 0 && outE.B > 0) outAspect = outE.A / outE.B;
                    // (a flight: the part being timed and nothing else, and no average in the wait before a part, as in its result)
                    var part = bench != null && onBench ? OverlayMath.FlightNow(U.Lines(Lab.R(bench + "-route-now.txt")), DateTime.UtcNow) : null;
                    var w30 = part?.Ms == 0 ? new List<double>() : live.Last(Math.Min(30000, part?.Ms ?? 30000)).Select(f => f.Ms).ToList();
                    bool draws = still && drawnAt > DateTime.UtcNow.AddSeconds(-1.5);   // (the card timer sees frames that PresentMon has not handed over yet: not a frozen game)
                    if (still && sec.Count > 0 && !draws) t.Add("T|No new frames|");
                    else if (sec.Count > 0 && !draws)
                    {
                        // Now (the last second), then the average and lows of the same last 30 s: a low is never set
                        // against a different stretch of time than its average.
                        double fps = sec.Count * 1000 / Math.Max(1, sec.Sum(f => f.Ms)), avg = w30.Count * 1000 / Math.Max(1, w30.Sum()), low = OverlayMath.Low1(w30), low01 = OverlayMath.Low01(w30);
                        bool lows = !double.IsNaN(low) && w30.Count >= 100;   // (each keeps its place while there are too few frames for it)
                        t.Add($"T|{fps:0}|" + (w30.Count == 0 ? OverlayLines.None : $"{avg:0}") + "|" + (lows ? $"{low:0}|" : OverlayLines.None + "|") + (double.IsNaN(low01) ? OverlayLines.None : $"{low01:0}"));
                    }
                    else if (snap != null && snap.FrameMsAvg > 0) t.Add($"T|{1000 / snap.FrameMsAvg:0}|{OverlayLines.None}|{OverlayLines.None}|{OverlayLines.None}|" + (hook?.Outside == true ? "fps, card timer" : "fps, the build's own"));   // (not PresentMon's count: it says whose it is)
                    else t.Add("T|" + (have ? "Waiting for frames\u2026" : liveAsked && !liveOk && bench == null ? "No frame times" : "Starting frame timing\u2026") + "|");
                    // A benchmark's timing: how far it is, and this run so far against the best earlier run of the same test.
                    if (bench != null && onBench)
                    {
                        // (a flight: its part's own length, not PresentMon's capture, which is only a limit; in the wait before a part, what comes)
                        if (part?.Ms == 0) t.Add($"P|{OverlayMath.Named(bench, part.Value.Text)}||0|");
                        bool flight = part != null || File.Exists(Lab.R(bench + "-route.txt"));
                        var tf = U.Lines(flight ? Lab.R(bench + "-route-now.txt") : Lab.R(bench + "-timed.txt")); var sk = U.Key(tf, "start_utc"); double.TryParse(U.Key(tf, "seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var secsD); int secs = (int)Math.Round(secsD);
                        if (sk != null && secs > 0 && DateTime.TryParse(sk, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var st))
                        {
                            double el = Math.Max(0, Math.Min(secs, (DateTime.UtcNow - st).TotalSeconds));
                            if (part?.Part != bestOf) { bestOf = part?.Part; bestAt = DateTime.MinValue; }
                            if (DateTime.UtcNow > bestAt) { bestAt = DateTime.UtcNow.AddSeconds(10); bestFps = OverlayMath.BestEarlier(bench, bestOf); }
                            var fr = live.Last((int)(el * 1000)).Select(f => f.Ms).OrderBy(v => v).ToList(); double now = fr.Count > 30 ? 1000 / fr[fr.Count / 2] : double.NaN;
                            string vs = Runner.IsWarmUp(bench) ? "not counted" : double.IsNaN(bestFps) || double.IsNaN(now) ? "" : $"{(now / bestFps - 1) * 100:+0;-0;0}% vs best ({bestFps:0.0})";
                            t.Add($"P|{OverlayMath.Named(bench, part?.Text ?? $"Timing {el:0} of {secs} s")}|{vs}|{el / secs:0.000}|" + (vs.StartsWith("-") ? "w" : ""));
                        }
                    }
                    if (bench != null && over.KeyWorks) t.Add($"R|Stop the test|Hold {MainUi.StopKey} for {MainUi.StopHoldMs / 1000} seconds||");
                    if (detailed)
                    {
                        const string No = OverlayLines.None; string Num(double v, string unit) => double.IsNaN(v) ? null : v.ToString("0.0", CultureInfo.InvariantCulture) + unit;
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
                            graph = new Drawn(g10, f10.Select(f => f.Cpu).ToArray(), marks.ToArray());
                            t.Add("G");
                        }
                        if (Show("limits"))
                        {
                            double fm = Avg(sec.Select(f => f.Ms)), cpu = Avg(sec.Select(f => f.Cpu)), gpu = Avg(sec.Select(f => f.Gpu)), top = new[] { fm, cpu, gpu }.Where(v => v > 0).DefaultIfEmpty(1).Max();
                            t.Add("H|What limits the frame|" + (sec.Count > 0 ? OverlayMath.HeldBackBy(fm, cpu, gpu) ?? "" : ""));
                            string Bar(double v) => double.IsNaN(v) ? "0" : (v / top).ToString("0.000", CultureInfo.InvariantCulture);
                            t.Add($"B|CPU|{Num(cpu, " ms") ?? No}|{Bar(cpu)}|0"); t.Add($"B|Graphics card|{Num(gpu, " ms") ?? No}|{Bar(gpu)}|1");
                            o.Row("CPU total, all threads", OverlayMath.CpuTotal(cpuPct, Environment.ProcessorCount, fm) is double all1 ? $"{all1:0} ms" : null, always: true);
                            double cw = Avg(sec.Select(f => f.CpuWait)), gw = Avg(sec.Select(f => f.GpuWait));
                            o.Row("Idle: CPU on card \u00B7 card on CPU", double.IsNaN(cw) && double.IsNaN(gw) ? null : (Num(cw, "") ?? No) + " \u00B7 " + (Num(gw, "") ?? No) + " ms", always: true);
                        }
                        // What reaches the screen: frames shown, dropped and generated, pacing, latency and how they get there.
                        var s10 = live.Last(10000).ToList();
                        if (Show("screen"))
                        {
                            t.Add("H|On the screen|last 10 s"); bool some = s10.Count > 5;
                            int dropped = s10.Count(f => f.Dropped), gen = s10.Count(f => f.Generated);
                            var on = live.OnScreen(10000); o.Row("Frames shown per second", on is { } n ? $"{n.Shown:0}" : null, on is { } m && m.Shown < m.Made * 0.5 ? "b" : "", always: true);
                            o.Row("Frames never shown", some && dropped > 0 ? $"{dropped}" : null, dropped > s10.Count * 0.05 ? "w" : "", none: "none");
                            o.Row("Generated frames", some && gen > 0 ? $"{100.0 * gen / s10.Count:0}%" : null, none: "none");
                            var ms = s10.Select(f => f.Ms).OrderBy(v => v).ToList(); double medMs = some ? ms[ms.Count / 2] : 0;
                            double onTime = some ? 100.0 * s10.Count(f => Math.Abs(f.Ms - medMs) <= Math.Max(2, medMs * 0.1)) / s10.Count : 100;
                            o.Row("Evenly paced", some ? $"{onTime:0}%, worst {ms[ms.Count - 1]:0} ms" : null, onTime < 60 ? "b" : onTime < 80 ? "w" : "", always: true);
                            double ae = Avg(s10.Select(f => Math.Abs(f.AnimErr))); o.Row("Animation error", ae > 0 ? Num(ae, " ms") : null);
                            double lat = Avg(s10.Select(f => f.Latency)); o.Row("Input latency", lat > 0 ? $"{lat:0} ms" : null, lat > 100 ? "b" : lat > 60 ? "w" : "", always: true);
                            double scr10 = Avg(s10.Select(f => f.ToScreen)); o.Row("Present to screen", double.IsNaN(scr10) ? null : $"{scr10:0} ms");
                            var pm = live.PresentMode; string how = pm == "X11: Flip" ? "without a copy" : pm == "X11: Copy" ? "copied" : pm.Contains("Independent Flip") ? "direct" : pm.Contains("Composed") ? "via compositor" : pm;
                            o.Row("Presented", how != "" ? how + (live.Sync == "" ? "" : $", V-Sync {(live.Sync == "0" ? "off" : "on")}") : null, always: true);
                        }
                        if (Show("card"))
                        {
                            t.Add("H|Graphics card|" + (card?.Name ?? "").Replace("NVIDIA GeForce ", "").Replace("AMD Radeon ", ""));
                            o.Row("Load", cr?.Busy != null ? $"{cr.Busy:0}%" + (cr.CoreMhz > 0 ? $" at {cr.CoreMhz / 1000:0.00} GHz" : "") : null, always: true);
                            o.Row("Temperature", cr?.Temp > 0 ? $"{cr.Temp:0}\u00B0C" + (cr.Hotspot > 0 ? $", hotspot {cr.Hotspot:0}\u00B0C" : "") + (cr.MemTemp > 0 ? $", memory {cr.MemTemp:0}\u00B0C" : "") : null, cr?.Temp >= 90 || cr?.Hotspot >= 105 ? "b" : cr?.Temp >= 83 || cr?.Hotspot >= 100 || cr?.MemTemp >= 100 ? "w" : "", "temp", always: true);
                            o.Row("Power", cr?.PowerW > 0 ? $"{cr.PowerW:0} W" + (cr.PowerLimitW > 0 ? $" of {cr.PowerLimitW:0} W" : "") : cr?.PowerShare > 0 ? $"{cr.PowerShare:0}% of its limit" : null, always: true);
                            o.Row("Fan", cr?.FanPct > 0 ? $"{cr.FanPct:0}%" : cr?.FanRpm > 0 ? $"{cr.FanRpm:0} rpm" : null, always: true, none: cr?.FanPct == 0 || cr?.FanRpm == 0 ? "stopped" : null);   // (a card that does not tell: a dash)
                            int slow = (cr?.Throttle ?? 0) & 0x6C;
                            o.Row("Card slowed down by", slow == 0 ? null : string.Join(", ", new[] { (slow & 0x4) != 0 ? "power limit" : null, (slow & 0x60) != 0 ? "heat" : null, (slow & 0x8) != 0 ? "current" : null }.Where(x => x != null)), "w", none: "nothing now");
                            var old = vramHist.Count > 0 ? vramHist.Peek().Value : vram; var trend = vram - old > 256 ? " \u2191" : old - vram > 256 ? " \u2193" : ""; double share = cardMb > 0 ? vram / cardMb : 0;
                            o.Row("Video memory, game", vram > 0 ? $"{vram / 1024:0.0}" + (cardMb > 0 ? $" of {cardMb / 1024:0} GB" : " GB") + trend : null, share >= 0.97 ? "b" : share >= 0.9 ? "w" : "", "vram", always: true);
                        }
                        if ((tsnap != null || hook != null) && Show("given"))
                        {
                            // The Lab's card timer: what the card was given, read the same way in every build.
                            bool told = tsnap != null; float P(string n, int i = 0) { var e = tsnap?.Entries.FirstOrDefault(x => x.Kind == HookReader.PlotValue && x.Name == n); return e == null ? 0 : i == 0 ? e.A : i == 1 ? e.B : e.C; }
                            string Ms(float v) => told ? $"{v:0.0} ms" : null;
                            t.Add("H|What the game asks of the card|");
                            o.Row("Render \u2192 output", P("render size") > 0 && P("output size") > 0 ? $"{P("render size"):0}x{P("render size", 1):0} \u2192 {P("output size"):0}x{P("output size", 1):0} ({100 * P("render size") / P("output size"):0}%)" : null, always: true);
                            bool rt = P("ray tracing", 1) > 0 || P("ray tracing") > 0;
                            var s5 = live.Last(5000).ToList(); var fg = OverlayMath.FramesAdded(s5.Any(f => f.Generated), handed.Sum(h => h.Presents), handed.Sum(h => h.PeriodMs), s5.Count, s5.Sum(f => f.Ms));
                            o.Row("Ray tracing, frame generation", told ? (rt ? "on" : "off") + ", " + (fg == null ? No : fg.Value ? "on" : "off") : null, always: true);
                            var kinds = (tsnap?.Entries ?? new List<HookEntry>()).Where(x => x.Kind == HookReader.PlotValue && x.Name.StartsWith("video memory: ") && x.Name != "video memory: pools" && x.A >= 16).GroupBy(x => x.Name.Substring(14)).ToDictionary(g => g.Key, g => (double)g.Sum(x => x.A));
                            var most = memoryKinds.Of(kinds).Take(3).ToList(); foreach (var k in most) t.Add($"R|Video memory, {k}|{kinds[k] / 1024:0.0} GB"); o.Empty(3 - most.Count);
                            o.Row("Video memory added", told ? $"{P("memory made"):0} MB/s" : null, always: true);
                            float pipes = P("pipelines made"); o.Row("Shaders built", !told ? null : pipes > 0 ? $"{pipes:0.#}/s" + (P("pipelines made", 2) >= 1 ? $", longest {P("pipelines made", 2):0} ms" : "") : "none", always: true);
                            o.Row("Waiting on the card", Ms(P("waits")), P("waits") > 2 ? "w" : "", always: true);
                            o.Row("Other threads waiting", Ms(P("waits on other threads")), always: true);
                            o.Row("Presenting a frame", Ms(P("waits", 1)), always: true);
                            o.Row("Submitting work", Ms(P("waits", 2)), always: true);
                        }
                        if (Show("cpu"))
                        {
                            t.Add("H|CPU and memory|" + CpuName);
                            o.Row("Game CPU", cpuPct >= 0 ? $"{Math.Min(100, cpuPct):0}%" + (threadPct >= 0 ? $", busiest thread {threadPct:0}%" : "") : null, threadPct >= 95 ? "w" : "", always: true);
                            o.Row("Game RAM", ramGb > 0 ? $"{ramGb:0.0} GB" : null, "", "ram", always: true);
                            bool mem = Os.Pc.Memory(out var commitMb, out var limitMb, out var freeMb); o.Row("PC RAM free", mem ? $"{freeMb / 1024:0.0} GB" : null, freeMb < 1024 ? "b" : freeMb < 2048 ? "w" : "", always: true);
                            o.Row("Disk reads", readMbS >= 0 ? $"{readMbS:0} MB/s" : null, always: true);
                        }
                        if (Show("cores")) t.Add("C|Each CPU thread, whole PC|" + (coreNow == null ? "" : string.Join(",", coreNow.Select(v => v.ToString("0", CultureInfo.InvariantCulture)))));
                        if (snap != null && hook != null && !hook.Outside && Show("build"))
                        {
                            t.Add("H|The build's own counts|");
                            t.Add("R|Shaders being made|" + (snap.Plot("pipelines being made") is float pm ? $"{pm:0}" : snap.Compiling ? "yes" : "0"));
                            o.Row("Draws skipped", snap.Plot("draws dropped") is float dd ? $"{dd:0}" : null);
                            o.Row("Game frames / shown", snap.GameFrames > 0 && snap.PeriodMs > 0 ? $"{snap.GameFrames * 1000 / snap.PeriodMs:0} / {snap.Presents * 1000 / snap.PeriodMs:0}" : null);
                        }

                        // The heaviest work on the card: only while the hook is read in detail (Play's Detailed, or a HOOK=2 run).
                        // The card's time by the game's own passes, then the build's additions by tag, then what is left: the same
                        // rows in every build (CardNames), adding up to the card's busy time.
                        if (hook != null && Show("cardtime"))
                        {
                            const int Most = 5; double cardBusy = Avg(sec.Select(f => f.Gpu)); var now = cardTimes.Now(Most, double.IsNaN(cardBusy) ? 0 : cardBusy);
                            t.Add("H|Card time per frame|"); int put = 0;
                            if (now is { } ct) foreach (var c in ct.Top) { t.Add($"R|{c.Name}|{c.Ms:0.0} ms"); put++; }
                            t.Add("R|Everything else|" + (now is { } rest ? $"{rest.Left:0.0} ms" : No)); o.Empty(Most - put);
                        }
                        if (Show("stutters"))
                        {
                            t.Add("H|Stutters|" + (stutterTotal == 0 ? "none so far" : $"{stutters.Count} in 5 min, {stutterTotal} total"));
                            t.Add("R|Last one|" + (stutters.Count > 0 ? $"{(DateTime.UtcNow - stutters[stutters.Count - 1].Key).TotalSeconds:0} s ago" : No));
                            // By kind (shaders built, video memory made, present took ...), the most often first: each stutter's own
                            // numbers differ, so grouping the whole text would list every stutter once.
                            // A stutter often has two causes, so the counts may add up to more than there were: "9 of 14".
                            var causes = stutters.SelectMany(x => OverlayMath.Causes(x.Value)).GroupBy(k => k).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(3).ToList();
                            foreach (var g in causes) t.Add($"R|{g.Key}|{g.Count()} of {stutters.Count}|w"); o.Empty(3 - causes.Count);
                        }
                    }
                    // Shown first with its numbers in it, and at the place of the game's real picture shape: for a second at most it waits for both.
                    if (!ready && !(sec.Count > 0 && (outAspect > 0 || hook == null)) && (DateTime.UtcNow - onSince).TotalSeconds < 1) { was = mode; continue; }
                    bool first = !ready || was != mode; ready = true; was = mode;
                    text = t.ToArray(); if (first && !closing) Dispatcher.BeginInvoke(new Action(Place));
                }
                catch (Exception ex) { text = new string[0]; ready = false; if (ex.Message != failed) Runner.Event("overlay: a reading failed: " + (failed = ex.Message)); }   // (hidden until the next good one: never old numbers)
            }
            finally
            {
                hook?.Dispose(); timer?.Dispose(); try { cardNow?.Dispose(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } try { meter.Dispose(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                // (here, not as the window closes: ending PresentMon takes seconds, and the Lab's window would stand still for them)
                if (liveAsked) try { Os.Helper.Request("live_stop", new string[0], 5000); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
        }
    }
}
