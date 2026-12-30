// Benchmark: memory (RAM, VRAM), what holds a build back (CPU or GPU), the test's conditions, and the tools under the
// leaderboard: frame times, bottleneck, fast vs smooth, memory over the run, progress over time, test conditions.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ltl
{
    public partial class MainUi
    {
        // ---------- memory: the timed seconds of pc-activity.csv (as ab_summary), GB ----------
        class MemInfo
        {
            public double? Ram, RamPeak, Commit, VramGame, VramUsed, RamFree, Card, Shared, SharedPeak, CpuAll, CpuBusiest; public List<double> SharedS = new List<double>();   // (Card: the card's own memory, from the run's nvidia-smi or its PC record)
            public List<double> T = new List<double>(), RamS = new List<double>(), VramS = new List<double>(), FreeS = new List<double>(), UsedS = new List<double>();
            public double? Vram => VramGame ?? VramUsed;
            public bool Spill => VramUsed != null && Card != null && VramUsed.Value >= Card.Value - 0.5;
        }
        readonly Dictionary<string, MemInfo> memCache = new Dictionary<string, MemInfo>();
        static double? Avg(IEnumerable<double?> v) { var l = v.Where(x => x != null).Select(x => x.Value).ToList(); return l.Count > 0 ? l.Average() : (double?)null; }
        static double? Med(IEnumerable<double?> v) { var l = v.Where(x => x != null).Select(x => x.Value).OrderBy(x => x).ToArray(); return l.Length > 0 ? U.Median(l) : (double?)null; }
        MemInfo MemOf(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;
            lock (memCache) if (memCache.TryGetValue(label, out var c)) return c; if (Data.Defer?.Invoke(label) == true) return null;
            MemInfo m = null;
            try
            {
                var dir = Report.RunDir(label); var pc = dir != null ? System.IO.Path.Combine(dir, "pc-activity.csv") : null; if (pc == null || !File.Exists(pc)) pc = Lab.R(label + "-telemetry.csv");
                if (File.Exists(pc))
                {
                    var tel = U.Csv(pc); m = new MemInfo();
                    for (int i = 0; i < tel.Count; i++)
                    {
                        var r = tel[i]; m.T.Add(DeepView.Dn(r, "time_s") ?? i);
                        m.RamS.Add((DeepView.Dn(r, "game_ram_mb") ?? double.NaN) / 1024); m.VramS.Add((DeepView.Dn(r, "game_vram_mb") ?? DeepView.Dn(r, "vram_used_mb") ?? double.NaN) / 1024);
                        m.UsedS.Add((DeepView.Dn(r, "vram_used_mb") ?? double.NaN) / 1024); m.SharedS.Add((DeepView.Dn(r, "game_shared_gpu_mb") ?? double.NaN) / 1024); m.FreeS.Add((DeepView.Dn(r, "ram_free_mb") ?? double.NaN) / 1024);
                    }
                    Func<string, double?> avg = col => Avg(tel.Select(x => DeepView.Dn(x, col))); Func<string, double?> max = col => tel.Select(x => DeepView.Dn(x, col)).Where(x => x != null).Select(x => x.Value).DefaultIfEmpty(-1).Max() is double v && v >= 0 ? v : (double?)null;
                    m.CpuAll = avg("cpu_use_pct"); m.CpuBusiest = avg("cpu_busiest_logical_cpu_pct");   // (read with the rest: the bottleneck card shows them)
                    m.Ram = avg("game_ram_mb") / 1024; m.RamPeak = (max("game_peak_in_ram_mb") ?? max("game_ram_mb")) / 1024;
                    m.Shared = avg("game_shared_gpu_mb") / 1024; m.SharedPeak = max("game_shared_gpu_mb") / 1024; m.VramGame = avg("game_vram_mb") / 1024; m.VramUsed = avg("vram_used_mb") / 1024; m.RamFree = avg("ram_free_mb") / 1024;
                    var mem = U.Csv(Lab.R(label + "-memory.csv")); if (mem.Count > 0 && DeepView.Dn(mem[mem.Count - 1], "game_committed_mb") is double cm) m.Commit = cm / 1024;
                    var nv = Data.CardCsv(label, dir);
                    var nt = NvCol(nv, "memory.total"); if (nt.Count > 0) m.Card = nt[0] / 1024;
                    else { var rj = dir != null ? System.IO.Path.Combine(dir, "run.json") : null; if (rj != null && File.Exists(rj) && Json.At(Json.At(Json.Parse(U.Read(rj)), "pc"), "gpu_vram_gb") is object gv && U.TryD(Convert.ToString(gv, U.Inv), out var gvd) && gvd > 0) m.Card = gvd; }
                    if (m.Ram == null && m.Vram == null) m = null;
                }
            }
            catch { m = null; }
            if (m != null || Data.Done(label)) lock (memCache) memCache[label] = m;   // (nothing found is an answer only once the run is over)
            return m;
        }
        // nvidia-smi's csv: "timestamp, power.draw [W], ..." (spaces after the commas)
        static List<double> NvCol(string path, string name)
        {
            var o = new List<double>(); if (path == null || !File.Exists(path)) return o;
            var lines = U.Lines(path); if (lines.Length < 2) return o;
            var head = lines[0].Split(',').Select(x => x.Trim()).ToList(); int i = head.FindIndex(h => h.StartsWith(name, StringComparison.OrdinalIgnoreCase)); if (i < 0) return o;
            foreach (var l in lines.Skip(1)) { var p = l.Split(','); if (p.Length > i && U.TryD(p[i].Trim(), out var d)) o.Add(d); }
            return o;
        }
        // a setup's memory: the median of its timed runs
        Tuple<double?, double?, bool> SetupMem(BoardRow r)
        {
            var ms = Timed(r).Select(MemOf).Where(x => x != null).ToList();
            return Tuple.Create(Med(ms.Select(x => x.Ram)), Med(ms.Select(x => x.Vram)), ms.Any(x => x.Spill));
        }
        string MemTip(MemInfo m, bool ram)
        {
            if (m == null) return "No memory counters for this run";
            return ram ? $"Game's RAM: {G(m.Ram)} GB (peak {G(m.RamPeak)})" + (m.Commit != null ? $" · committed {G(m.Commit)} GB" : "")
                       : $"Game's VRAM: {G(m.Vram)} GB" + (m.Card != null ? $" of the card's {m.Card:0} GB" : "") + $" (card total used {G(m.VramUsed)} GB)" + (m.Shared != null ? $"\nSpilled to shared GPU memory (system RAM the card reads over PCIe): {G(m.Shared)} GB, peak {G(m.SharedPeak)} GB" : "") + (m.Spill ? "\nThe card is nearly full: textures may spill into system memory" : "");
        }
        static string G(double? v) => v != null ? v.Value.ToString("0.0", U.Inv) : "–";

        // ---------- what holds it back: the card's busy share of each frame (PresentMon GPU busy / frame time) ----------
        static string BoundOf(RunFrames f, out double gpuPct)
        {
            gpuPct = 0; var gpu = StatOf(f, "gpu_busy_ms_median"); var ft = StatOf(f, "frametime_median_ms") ?? (StatOf(f, "fps_median") is double fm && fm > 0 ? 1000 / fm : (double?)null);
            if (gpu == null || ft == null || ft <= 0) return null;
            gpuPct = Math.Min(1, gpu.Value / ft.Value);
            return gpuPct >= 0.9 ? "GPU" : gpuPct < 0.75 ? "CPU" : "Mixed";
        }
        string BoundOfRow(BoardRow r) { var l = MiddleRun(r); return l == null ? null : BoundOfRun(l, out _); }
        // the verdict, sharpened by PresentMon's waits where it has them: a card that waits a fifth of each frame for the CPU is CPU-bound
        string BoundOfRun(string label, out double gpuPct)
        {
            var b = BoundOf(Data.FramesOf(label), out gpuPct); var d = DeepView.DeepOf(label);
            if (b != null && d?.GpuWaitMs != null && d.FrameMs > 0) { double w = d.GpuWaitMs.Value / d.FrameMs.Value; if (w >= 0.2 && b != "CPU") b = gpuPct >= 0.9 ? "Mixed" : "CPU"; else if (w < 0.05 && b == "Mixed" && gpuPct >= 0.85) b = "GPU"; }
            return b;
        }
        static string BoundTip(string b, double pct) => b == null ? "No GPU busy time for this run" :
            $"The card is busy {pct * 100:0}% of each frame" + (b == "GPU" ? ": the card holds it back (GPU-bound)" : b == "CPU" ? ": the card waits for work, so the CPU side (the game or the layer) holds it back (CPU-bound)" : ": both take turns holding it back (mixed)");

        FrameworkElement BoundChip(string b, double pct)
        {
            if (b == null) { var n = Num("–", 13, Txt3C); n.Margin = new Thickness(0, 0, 8, 0); n.ToolTip = BoundTip(null, 0); return n; }
            var c = Chip(b, b == "GPU" ? ColB : b == "CPU" ? "#C6A7FF" : Txt2C, b == "GPU" ? "#123331" : b == "CPU" ? "#2A2140" : RaisedC);
            c.HorizontalAlignment = HorizontalAlignment.Right; c.VerticalAlignment = VerticalAlignment.Center; c.Margin = new Thickness(0, 0, 8, 0); c.ToolTip = BoundTip(b, pct); return c;
        }
        // ---------- the test's conditions ----------
        class Cond { public string Driver, Power, Temp, Clock; public double? TempV, ClockV; public List<string> Others = new List<string>(); }
        readonly Dictionary<string, Cond> condCache = new Dictionary<string, Cond>();
        Cond CondOf(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;
            lock (condCache) if (condCache.TryGetValue(label, out var c0)) return c0; if (Data.Defer?.Invoke(label) == true) return null;
            Cond c = null;
            try
            {
                var dir = Report.RunDir(label); if (dir != null)
                {
                    c = new Cond();
                    var rj = System.IO.Path.Combine(dir, "run.json"); string exe = "";
                    if (File.Exists(rj)) { var j = Json.Parse(U.Read(rj)); c.Driver = Json.At(Json.At(j, "pc"), "gpu_driver") as string; c.Power = (Json.At(Json.At(j, "windows"), "power_plan") ?? Json.At(Json.At(j, "pc"), "power_plan")) as string; exe = System.IO.Path.GetFileNameWithoutExtension(U.Leaf(Json.At(j, "exe") as string ?? "")); }
                    var nv = Data.CardCsvIn(dir); var t = NvCol(nv, "temperature.gpu"); var k = NvCol(nv, "clocks.current.graphics");
                    if (t.Count > 0) { c.TempV = t.Average(); c.Temp = c.TempV.Value.ToString("0", U.Inv) + " °C"; }
                    if (k.Count > 0) { c.ClockV = k.Average(); c.Clock = c.ClockV.Value.ToString("0", U.Inv) + " MHz"; }
                    bool inSec = false; bool first = true;
                    foreach (var l in U.Lines(System.IO.Path.Combine(dir, "run.md")))
                    {
                        if (l.StartsWith("## ")) { inSec = l.StartsWith("## Other programs"); continue; }
                        if (!inSec) continue; var m = Regex.Match(l, @"^- (.+?): ([\d.]+)% of the CPU"); if (!m.Success) continue;
                        var name = m.Groups[1].Value; double pct = double.Parse(m.Groups[2].Value, U.Inv);
                        bool game = IsGame(name, pct, first, exe); first = false;
                        if (!game && pct >= 1) c.Others.Add($"{name} {pct:0}%");
                    }
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (Data.Done(label)) lock (condCache) condCache[label] = c;   // (kept once the run is finished: before that its results folder may not be written)
            return c;
        }

        // ---------- the tools under the leaderboard ----------
        List<BuildLine> benchLines = new List<BuildLine>(), foundLines = new List<BuildLine>();   // (every build of the board, and those the search leaves, both by their places)
        BoardRow DashPick() => cmp[0] ?? foundLines.FirstOrDefault()?.Best;
        UIElement Dashboard()
        {
            var sel = DashPick(); var first = First;
            if (sel == null) return new Border();
            var selRun = MiddleRun(sel); if (selRun == null) return new Border();   // (a setup with no timed run yet)
            var refRun = first != null && first.Line != sel.Line ? MiddleRun(first) : null;
            var all = benchLines.Select(l => l.Best).ToList(); var who = NameAmong(sel, all);
            var panels = new List<Tuple<FrameworkElement, bool>>();   // (panel, full width)
            panels.Add(Tuple.Create(Panel("Frame times · " + who + (refRun != null ? "  vs #1" : ""), FrameTimesTool(selRun, who, refRun, first == null ? null : NameAmong(first, all))), true));
            panels.Add(Tuple.Create(Panel("What holds it back · " + who, BottleneckTool(selRun)), false));
            panels.Add(Tuple.Create(Panel("Memory · " + who, MemoryTool(selRun)), false));
            panels.Add(Tuple.Create(Panel("Fast or smooth", TradeOff()), false));
            panels.Add(Tuple.Create(Panel("Progress", ProgressTool()), false));
            panels.Add(Tuple.Create(Panel("Test conditions · " + who + (refRun != null ? "  vs #1" : ""), ConditionsTool(selRun, refRun ?? (first != null ? MiddleRun(first) : null), refRun == null)), false));
            // Wide (1500+): frame times over two thirds with the bottleneck and memory beside it, then three across.
            // Middle (1100+, or 860+ beside the table): two columns. Narrow: one.
            var grid = new Grid { Margin = new Thickness(0, 8, 0, 12) }; var side = new StackPanel();
            Action lay = () =>
            {
                int mode = DashMode(grid.ActualWidth, dashBeside);
                grid.Children.Clear(); grid.RowDefinitions.Clear(); grid.ColumnDefinitions.Clear(); side.Children.Clear();
                int cols = mode == 3 ? 3 : mode;
                for (int i = 0; i < cols; i++) { if (i > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) }); grid.ColumnDefinitions.Add(new ColumnDefinition()); }
                Action<UIElement, int, int, int> put = (el, r, c, span) => { while (grid.RowDefinitions.Count <= r) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Grid.SetRow(el, r); Grid.SetColumn(el, c * 2); Grid.SetColumnSpan(el, span * 2 - 1); grid.Children.Add(el); };
                if (mode == 3)
                {
                    put(panels[0].Item1, 0, 0, 2); side.Children.Add(panels[1].Item1); side.Children.Add(panels[2].Item1); put(side, 0, 2, 1);
                    for (int k = 3; k < panels.Count; k++) put(panels[k].Item1, 1 + (k - 3) / 3, (k - 3) % 3, 1);
                    return;
                }
                int row = -1, col = cols;
                foreach (var p in panels)
                {
                    if (p.Item2 || col >= cols) { row++; col = 0; }
                    put(p.Item1, row, col, p.Item2 ? cols : 1);
                    col = p.Item2 ? cols : col + 1;
                }
            };
            int lastMode = -1;
            grid.SizeChanged += (s, e) => { int c = DashMode(grid.ActualWidth, dashBeside); if (c != lastMode) { lastMode = c; lay(); } };
            return grid;
        }
        bool dashBeside;   // the tools stand beside the leaderboard (very wide windows)
        static int DashMode(double w, bool beside) => w >= 1500 ? 3 : w >= (beside ? 860 : 1100) ? 2 : 1;
        FrameworkElement Panel(string title, UIElement body)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
            var t = Caps(title); t.Margin = new Thickness(0, 0, 0, 8); sp.Children.Add(t); sp.Children.Add(body);
            return sp;
        }
        UIElement FrameTimesTool(string sel, string who, string refRun, string first)
        {
            if (sel == null) return Tx("No frame times for this build.", 13, Txt3C);
            var runs = new List<Tuple<string, string, string>> { Tuple.Create(sel, cmp[0] != null ? ColA : AccC, who) };
            if (refRun != null) runs.Add(Tuple.Create(refRun, "#8A8199", "#1 " + first));
            return FrameChart(runs, Math.Max(220, Math.Min(320, (win.ActualHeight - 300) / 3)), true, true);
        }
        // Where each dot's name goes: beside it, above or under it, else a little farther (a thin line leads there); never on another name or
        // a dot, nor out of the picture. Null: no room. Marked ones choose first.
        internal static Rect?[] NameSpots(IReadOnlyList<Rect> dots, IReadOnlyList<double> widths, IReadOnlyList<bool> marked, Rect room, Rect taken)
        {
            const double high = 13; var spots = new Rect?[dots.Count]; var used = new List<Rect> { taken };
            foreach (var i in Enumerable.Range(0, dots.Count).OrderByDescending(i => marked[i]))
            {
                var d = dots[i]; double wide = widths[i], cx = d.X + d.Width / 2, mid = d.Y + d.Height / 2 - high / 2, right = d.Right + 3, before = d.X - 3 - wide;
                var tries = new List<(double X, double Y)> { (right, mid), (before, mid), (cx - wide / 2, d.Y - high - 1), (cx - wide / 2, d.Bottom + 1) };
                for (double far = high; far <= high * 5; far += high) tries.AddRange(new[] { (right, mid - far), (right, mid + far), (before, mid - far), (before, mid + far) });
                foreach (var (x, y) in tries)
                {
                    var at = new Rect(x, y, wide, high); if (at.Left < room.Left || at.Right > room.Right || at.Top < room.Top || at.Bottom > room.Bottom) continue;
                    if (used.Any(u => u.IntersectsWith(at)) || dots.Any(o => o.IntersectsWith(at))) continue;
                    spots[i] = at; used.Add(at); break;
                }
            }
            return spots;
        }
        // every build: fps across, 1% low up; dot size: VRAM; A and B in their colours
        UIElement TradeOff()
        {
            var pts = benchLines.Where(x => x.Fps > 0 && x.Low > 0).ToList(); if (pts.Count == 0) return Tx("Nothing timed yet.", 13, Txt3C);
            var cv = new Canvas { Height = 220, ClipToBounds = true, Background = Brushes.Transparent };
            Action draw = () =>
            {
                cv.Children.Clear(); double w = cv.ActualWidth, h = cv.ActualHeight; if (w < 80) return;
                double x0 = 30, pw = w - x0 - 10, ph = h - 20;
                double yPad = (pts.Max(p => p.Low) - pts.Min(p => p.Low)) * 0.12 + 1; double xLo = Math.Floor(pts.Min(p => p.Fps) * 0.9 / 5) * 5, xHi = Math.Ceiling(pts.Max(p => p.Fps) * 1.05 / 5) * 5, yLo = Math.Max(0, Math.Floor((pts.Min(p => p.Low) - yPad) / 5) * 5), yHi = Math.Ceiling(pts.Max(p => p.Low) * 1.08 / 5) * 5;
                if (xHi - xLo < 5) xHi = xLo + 5; if (yHi - yLo < 5) yHi = yLo + 5;
                Func<double, double> X = v => x0 + pw * (v - xLo) / (xHi - xLo); Func<double, double> Y = v => ph - ph * (v - yLo) / (yHi - yLo);
                foreach (var t in NiceTicks(yLo, yHi, 4)) { var y = Y(t); cv.Children.Add(new Line { X1 = x0, X2 = w - 4, Y1 = y, Y2 = y, Stroke = Brush("#241F2D") }); var lb = Tx(t.ToString("0", U.Inv), 11, Txt3C); Canvas.SetLeft(lb, 0); Canvas.SetTop(lb, y - 8); cv.Children.Add(lb); }
                foreach (var t in NiceTicks(xLo, xHi, 5)) { var x = X(t); if (x < x0 + 6 || x > w - 16) continue; var lb = Tx(t.ToString("0", U.Inv), 11, Txt3C); Canvas.SetLeft(lb, x - 6); Canvas.SetTop(lb, ph + 3); cv.Children.Add(lb); }
                var ax = Tx("fps →", 11, Txt3C); Canvas.SetLeft(ax, w - 40); Canvas.SetTop(ax, ph + 3); cv.Children.Add(ax);
                var ay = Tx("1% low ↑", 11, Txt3C); Canvas.SetLeft(ay, x0 + 4); Canvas.SetTop(ay, 0); cv.Children.Add(ay);
                var dots = new List<Rect>(); var names = new List<(TextBlock Text, bool Marked)>(); var all = pts.Select(p => p.Best).ToList(); var vr = pts.Select(p => p.Vram).Where(v => v != null).Select(v => v.Value).ToList(); double vLo = vr.Count > 0 ? vr.Min() : 0, vHi = vr.Count > 0 ? vr.Max() : 1;
                foreach (var p in pts.OrderBy(p => Same(cmp[0], p.Best) || Same(cmp[1], p.Best) ? 1 : 0))
                {
                    bool a = p.Setups.Any(s => Same(cmp[0], s)), b = p.Setups.Any(s => Same(cmp[1], s));
                    double size = p.Vram != null && vHi > vLo ? 8 + 10 * (p.Vram.Value - vLo) / (vHi - vLo) : 10;
                    var col = a ? ColA : b ? ColB : p.Rank == 1 ? AccC : "#8A8199";
                    var e = new Ellipse { Width = size, Height = size, Fill = Brush(col), Opacity = a || b || p.Rank == 1 ? 1 : 0.75, Stroke = Brush(BgC), StrokeThickness = 1, Cursor = Cursors.Hand,
                        ToolTip = $"{NameAmong(p.Best, all, true, true)}: {p.Fps:0.0} fps, 1% low {p.Low:0.0}" + (p.Vram != null ? $", VRAM {p.Vram:0.0} GB" : "") + (p.Best.Older ? "\n" + LockedTip(p.Best.Spin) : "") + "\n" + (a || b ? "Click: take the mark off" : cmp[0] == null ? "Click: mark it A" : "Click: mark it B") };
                    var bb = p.Best; e.MouseLeftButtonUp += (s, ev) => { ToggleRow(bb); benchSig = null; ShowBench(); };
                    Canvas.SetLeft(e, X(p.Fps) - size / 2); Canvas.SetTop(e, Y(p.Low) - size / 2); cv.Children.Add(e);
                    var nm = Tx(NameAmong(p.Best, all), 11, a ? ColA : b ? ColB : Txt2C); nm.IsHitTestVisible = false; nm.Measure(new Size(300, 30));
                    dots.Add(new Rect(X(p.Fps) - size / 2, Y(p.Low) - size / 2, size, size)); names.Add((nm, a || b));
                }
                var spots = NameSpots(dots, names.Select(n => n.Text.DesiredSize.Width).ToList(), names.Select(n => n.Marked).ToList(), new Rect(x0, 0, w - x0, ph), new Rect(x0, 0, 60, 15));
                for (int i = 0; i < names.Count; i++)
                {
                    if (spots[i] is not Rect at) continue;   // (no room: its tooltip has the name)
                    double cx = dots[i].X + dots[i].Width / 2, cy = dots[i].Y + dots[i].Height / 2, ex = Math.Max(at.Left, Math.Min(cx, at.Right)), ey = Math.Max(at.Top, Math.Min(cy, at.Bottom));
                    if (Math.Abs(cy - (at.Y + at.Height / 2)) > dots[i].Height / 2 + 9) cv.Children.Add(new Line { X1 = cx, Y1 = cy, X2 = ex, Y2 = ey, Stroke = Brush(Txt3C), StrokeThickness = 1, Opacity = 0.6, IsHitTestVisible = false });
                    Canvas.SetLeft(names[i].Text, at.X); Canvas.SetTop(names[i].Text, at.Y - 1); cv.Children.Add(names[i].Text);
                }
            };
            cv.SizeChanged += (s, e) => draw(); cv.Loaded += (s, e) => draw();
            var sp = new StackPanel(); sp.Children.Add(new Border { Background = Brush("#141119"), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Child = cv });
            sp.Children.Add(Tx("Up and right is better. Far right but low: fast, not smooth. Bigger dot: more VRAM.", 11, Txt3C)); ((TextBlock)sp.Children[1]).Margin = new Thickness(0, 6, 0, 0);
            return sp;
        }
        // A line chart: (x, y) series, horizontal marks, y from 0.
        FrameworkElement Lines(List<Tuple<List<Point>, string, bool, string>> series, List<Tuple<double, string, string>> marks, string xUnit, string yUnit, double height, Func<double, string> xFmt = null)
        {
            var cv = new Canvas { Height = height, ClipToBounds = true, Background = Brushes.Transparent };
            Action draw = () =>
            {
                cv.Children.Clear(); double w = cv.ActualWidth, h = cv.ActualHeight; if (w < 80) return;
                var all = series.SelectMany(s => s.Item1).Where(p => !double.IsNaN(p.Y)).ToList(); if (all.Count == 0) return;
                double xLo = all.Min(p => p.X), xHi = Math.Max(all.Max(p => p.X), xLo + 1), yHi = Math.Max(all.Max(p => p.Y), marks.Select(m => m.Item1).DefaultIfEmpty(0).Max()) * 1.1;
                if (yHi <= 0) yHi = 1;
                double x0 = 34, pw = w - x0 - 6, ph = h - 18;
                Func<double, double> X = v => x0 + pw * (v - xLo) / (xHi - xLo); Func<double, double> Y = v => ph - ph * v / yHi;
                foreach (var t in NiceTicks(0, yHi, 4)) { var y = Y(t); cv.Children.Add(new Line { X1 = x0, X2 = w - 4, Y1 = y, Y2 = y, Stroke = Brush("#241F2D") }); var lb = Tx(t.ToString("0", U.Inv), 11, Txt3C); Canvas.SetLeft(lb, 0); Canvas.SetTop(lb, y - 8); cv.Children.Add(lb); }
                var un = Tx(yUnit, 11, Txt3C); Canvas.SetLeft(un, 0); Canvas.SetTop(un, ph + 3); cv.Children.Add(un);
                foreach (var t in NiceTicks(xLo, xHi, 5)) { var x = X(t); if (x < x0 + 14 || x > w - 30) continue; var lb = Tx(xFmt != null ? xFmt(t) : t.ToString("0", U.Inv) + xUnit, 11, Txt3C); Canvas.SetLeft(lb, x - 8); Canvas.SetTop(lb, ph + 3); cv.Children.Add(lb); }
                foreach (var m in marks)
                {
                    var y = Y(m.Item1); cv.Children.Add(new Line { X1 = x0, X2 = w - 4, Y1 = y, Y2 = y, Stroke = Brush(m.Item3), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 } });
                    var lb = Tx(m.Item2, 11, m.Item3); lb.Measure(new Size(400, 40)); Canvas.SetLeft(lb, w - 6 - lb.DesiredSize.Width); Canvas.SetTop(lb, y - 15); cv.Children.Add(lb);
                }
                foreach (var s in series)
                {
                    var pc = new PointCollection(); foreach (var p in s.Item1) if (!double.IsNaN(p.Y)) pc.Add(new Point(X(p.X), Y(p.Y)));
                    var pl = new Polyline { Points = pc, Stroke = Brush(s.Item2), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
                    if (s.Item3) pl.StrokeDashArray = new DoubleCollection { 2, 2 };
                    cv.Children.Add(pl);
                    if (s.Item1.Count <= 15) foreach (var p in pc) { var e = new Ellipse { Width = 6, Height = 6, Fill = Brush(s.Item2) }; Canvas.SetLeft(e, p.X - 3); Canvas.SetTop(e, p.Y - 3); cv.Children.Add(e); }
                }
            };
            cv.SizeChanged += (s, e) => draw(); cv.Loaded += (s, e) => draw();
            var sp = new StackPanel(); sp.Children.Add(new Border { Background = Brush("#141119"), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Child = cv });
            var legend = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var s in series.Where(s => s.Item4 != null))
            {
                var it = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 2) };
                it.Children.Add(new Border { Width = 14, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Brush(s.Item2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }); it.Children.Add(Tx(s.Item4, 11, Txt2C)); legend.Children.Add(it);
            }
            sp.Children.Add(legend);
            return sp;
        }
        UIElement MemoryTool(string sel)
        {
            var m = MemOf(sel); if (m == null || m.T.Count < 2) return Tx(OrReading("No memory counters for this run."), 13, Txt3C);
            double t0 = m.T[0]; Func<List<double>, List<Point>> pts = v => v.Select((y, i) => new Point(m.T[i] - t0, y)).ToList();
            var series = new List<Tuple<List<Point>, string, bool, string>>
            {
                Tuple.Create(pts(m.VramS), ColB, false, $"VRAM {G(m.Vram)} GB" + (m.VramGame != null ? " (the game's)" : "")),
                Tuple.Create(pts(m.RamS), "#C6A7FF", false, $"RAM {G(m.Ram)} GB"),
            };
            if (m.SharedS.Any(x => !double.IsNaN(x) && x > 0)) series.Add(Tuple.Create(pts(m.SharedS), WarnC, false, $"shared GPU {G(m.Shared)} GB (spilled)"));
            if (m.FreeS.Any(x => !double.IsNaN(x))) series.Add(Tuple.Create(pts(m.FreeS), "#6B6478", true, $"RAM free {G(m.RamFree)} GB"));
            var marks = new List<Tuple<double, string, string>>(); if (m.Card != null) marks.Add(Tuple.Create(m.Card.Value, $"the card's {m.Card:0} GB", m.Spill ? WarnC : "#8A8199"));
            var el = Lines(series, marks, " s", "GB", 170);
            if (m.Spill) { var sp = new StackPanel(); sp.Children.Add(el); var w = Tx("⚠ The card was nearly full while timed: textures may spill into system memory.", 11, WarnC); w.Margin = new Thickness(0, 4, 0, 0); sp.Children.Add(w); return sp; }
            return el;
        }
        UIElement BottleneckTool(string sel)
        {
            var f = Data.FramesOf(sel); var b = BoundOfRun(sel, out var pct); if (b == null) return Tx(OrReading($"No GPU busy time for this run ({SystemWords.Of(sel).Timer}'s GPU columns are missing)."), 13, Txt3C);
            var sp = new StackPanel();
            var line = new TextBlock { FontSize = 13, Foreground = Brush(Txt2C), TextWrapping = TextWrapping.Wrap };
            line.Inlines.Add(new Run(b == "GPU" ? "GPU-bound" : b == "CPU" ? "CPU-bound" : "Mixed") { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) });
            sp.Children.Add(line);
            var ft = StatOf(f, "frametime_median_ms") ?? 0;
            var bar = new Grid { Height = 14, Margin = new Thickness(0, 10, 0, 4) }; bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.01, pct), GridUnitType.Star) }); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.01, 1 - pct), GridUnitType.Star) });
            var busy = new Border { Background = Brush(ColB), CornerRadius = new CornerRadius(4, 0, 0, 4) }; bar.Children.Add(busy);
            var idle = new Border { Background = Brush("#3A3346"), CornerRadius = new CornerRadius(0, 4, 4, 0) }; Grid.SetColumn(idle, 1); bar.Children.Add(idle);
            sp.Children.Add(bar);
            var lg = new DockPanel(); var r = Tx($"waiting {(1 - pct) * 100:0}%", 11, Txt3C); DockPanel.SetDock(r, Dock.Right); lg.Children.Add(r); lg.Children.Add(Tx($"GPU busy {pct * 100:0}% of each {ft:0.0} ms frame", 11, Txt2C)); sp.Children.Add(lg);
            var why = Tx(b == "GPU" ? "The card is the limit: a lighter picture (render scale, upscaler) or a faster card path helps most." : b == "CPU" ? "The card waits for work: the CPU side (game threads, translation, submission) is the limit." : "Neither side is the clear limit: the card is busy most of the frame but waits some of it.", 13, Txt2C);
            why.TextWrapping = TextWrapping.Wrap; why.TextTrimming = TextTrimming.None; why.Margin = new Thickness(0, 10, 0, 0); sp.Children.Add(why);
            var dk = DeepView.DeepOf(sel);
            if (dk?.GpuWaitMs != null || dk?.CpuWaitMs != null) { var wl = Tx($"Each frame: the card waited {F1(dk.GpuWaitMs)} ms for the CPU · the CPU waited {F1(dk.CpuWaitMs)} ms for the card", 11, Txt3C); wl.Margin = new Thickness(0, 6, 0, 0); wl.ToolTip = "PresentMon's GPU wait and CPU wait (medians): the side that waits is not the limit"; sp.Children.Add(wl); }
            var m = MemOf(sel); var dir = Report.RunDir(sel);
            if (m != null)
            {
                var busiest = m.CpuBusiest; var cpu = m.CpuAll;
                if (busiest != null || cpu != null) { var c = Tx($"CPU {G(cpu)}% in all · busiest core {G(busiest)}%", 11, Txt3C); c.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(c); }
            }
            return sp;
        }
        // When a test was made. (its files can be younger: analysed again, or copied from another system)
        static readonly Dictionary<string, DateTime> startCache = new Dictionary<string, DateTime>();
        static DateTime StartedOf(string label)
        {
            lock (startCache) if (startCache.TryGetValue(label, out var c)) return c;
            var t = DateTime.MinValue;
            try { var d = Report.RunDir(label); var rj = d == null ? null : System.IO.Path.Combine(d, "run.json"); if (rj != null && File.Exists(rj) && Json.At(Json.Parse(U.Read(rj)), "started") is string s && DateTime.TryParse(s, U.Inv, DateTimeStyles.AssumeLocal, out var v)) t = v; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (t == DateTime.MinValue) t = FileTime(label);
            lock (startCache) startCache[label] = t; return t;
        }
        // each build family's tests over time (fps of each timed test)
        UIElement ProgressTool() => ProgressChart(BoardRows());
        // The family a build's tests are drawn with: its first word. What is another game or another test has a line of its own: a second
        // program, path tracing, the other system (only named so where there are both), the older version of the test.
        static string FamilyOf(BoardRow r, bool systems) => U.Pretty(r.Build)[0].Split(' ')[0] + Regex.Match(r.Build, @" \([^)]*\)$").Value + (systems ? SystemSaid(r) : "") + (r.Older ? ", older test" : "");
        UIElement ProgressChart(IEnumerable<BoardRow> of)
        {
            var palette = new[] { AccC, ColB, ColA, "#C6A7FF", "#FFD24A", "#7FB2FF", "#9BE37A", "#FF9F9F" };
            var fam = new Dictionary<string, List<Point>>(); DateTime t0 = DateTime.MaxValue;
            var rows = of.Where(x => !x.Archived).ToList(); bool systems = rows.Select(r => RunTools.OnLinux(r.Tools)).Distinct().Count() > 1;
            foreach (var r in rows)
                foreach (var l in Timed(r))
                {
                    if (!runInfo.TryGetValue(l, out var ri) || ri.Fps <= 0) continue; var t = StartedOf(l); if (t == DateTime.MinValue) continue;
                    var name = FamilyOf(r, systems); if (!fam.TryGetValue(name, out var list)) fam[name] = list = new List<Point>();
                    list.Add(new Point(t.ToOADate(), ri.Fps)); if (t < t0) t0 = t;
                }
            if (fam.Count == 0) return Tx("Nothing timed yet.", 13, Txt3C);
            int i = 0; bool oneDay = fam.Values.SelectMany(v => v).Select(p => DateTime.FromOADate(p.X).Date).Distinct().Count() <= 1;
            var series = fam.OrderByDescending(kv => kv.Value.Max(p => p.Y)).Take(8).Select(kv => Tuple.Create(kv.Value.OrderBy(p => p.X).ToList(), palette[i++ % palette.Length], false, kv.Key + " " + kv.Value.Max(p => p.Y).ToString("0.0", U.Inv))).ToList();
            var allX = series.SelectMany(s => s.Item1).Select(p => p.X).ToList(); double span = allX.Max() - allX.Min();
            return Lines(series, new List<Tuple<double, string, string>>(), "", "fps", 170, x => DateTime.FromOADate(x).ToString(oneDay ? "HH:mm" : span <= 3 ? "ddd HH:mm" : "d MMM", U.Inv));
        }
        static string ProgramOf(string other) => Regex.Replace(other, @" [\d.]+%$", "");   // ("Steam Client 4%": all of its name, not its first word)
        UIElement ConditionsTool(string sel, string first, bool isFirst)
        {
            var c = CondOf(sel); if (c == null) return Tx(OrReading("No record of this run's conditions."), 13, Txt3C);
            var r = isFirst ? null : CondOf(first);
            var wrap = new WrapPanel();
            Action<string, string, bool, string> item = (cap, val, differs, tip) =>
            {
                var s = new StackPanel { Margin = new Thickness(0, 0, 28, 8), ToolTip = tip }; s.Children.Add(Caps(cap));
                var v = Tx((differs ? "⚠ " : "") + (val ?? "–"), 13, differs ? WarnC : TxtC); v.TextTrimming = TextTrimming.None; v.Margin = new Thickness(0, 2, 0, 0); s.Children.Add(v); wrap.Children.Add(s);
            };
            if (runInfo.TryGetValue(sel, out var timed) && timed.Spin.Seconds > 0)
            {
                int? other = r != null && runInfo.TryGetValue(first, out var ft) && ft.Spin.Seconds > 0 ? ft.Spin.Seconds : (int?)null;
                item("Timed for", timed.Spin.Seconds + " s", other != null && other != timed.Spin.Seconds, LengthTip(timed.Spin.Seconds) + (other != null ? $"\n#1: {other} s" : ""));
            }
            if (timed != null)
            {
                string version(Row x) => x.Spin.Age == 0 ? "the same every run" : "older version" + (x.Spin.MayBlur ? "" : ", no motion blur"); var one = r != null && runInfo.TryGetValue(first, out var fv) ? fv : null;
                item("Test", version(timed), one != null && one.Spin.Age != timed.Spin.Age, LockedTip(timed.Spin) + (one != null ? "\n#1: " + version(one) : ""));
            }
            item("GPU driver", c.Driver, r != null && r.Driver != null && c.Driver != r.Driver, r != null ? "#1 ran on " + (r.Driver ?? "?") : null);
            item("GPU temp", c.Temp, r != null && c.TempV != null && r.TempV != null && Math.Abs(c.TempV.Value - r.TempV.Value) > 5, r != null ? "#1: " + (r.Temp ?? "?") + " (a hotter card may clock lower)" : "Average while timed");
            item("GPU clock", c.Clock, r != null && c.ClockV != null && r.ClockV > 0 && Math.Abs(c.ClockV.Value - r.ClockV.Value) / r.ClockV.Value > 0.03, r != null ? "#1: " + (r.Clock ?? "?") : "Average while timed");
            item("Power plan", c.Power, r != null && r.Power != null && c.Power != r.Power, r != null ? "#1: " + (r.Power ?? "?") : null);
            var dd = DeepView.DeepOf(sel); var dr = isFirst ? null : DeepView.DeepOf(first);
            if (dd != null)
            {
                if (dd.PresentMode != null) item("Display mode", ModeShort(dd.PresentMode), dr?.PresentMode != null && dr.PresentMode != dd.PresentMode, $"{SystemWords.Of(sel).Timer}: {dd.PresentMode}" + (dd.SlowMode ? "\n" + (dd.SlowWhy ?? $"Composed flip goes through {SystemWords.Of(sel).Its} compositor: slower than independent flip") : "") + (dr != null ? $"\n#1: {dr.PresentMode ?? "?"}" : ""));
                if (dd.ThrottlePct != null) item("Throttled", dd.ThrottlePct < 0.5 ? "never" : $"{dd.ThrottlePct:0}% of the time", dd.ThrottlePct >= 5 && (dr?.ThrottlePct == null || dd.ThrottlePct > dr.ThrottlePct + 5), (dd.ThrottleWhy != "" ? "Why: " + dd.ThrottleWhy + "\n" : "") + "Seconds where the card slowed itself (power, heat, hardware), from the card's own readings" + (dr?.ThrottlePct != null ? $"\n#1: {dr.ThrottlePct:0}%" : ""));
                if (dd.Pcie != null) item("PCIe", dd.Pcie, dd.PcieLow, dd.PcieLow ? $"Below the card's maximum (Gen {dd.PcieMax}) while timed" : "The card's link while timed");
                if (dd.DpcPct != null) item("Driver time", $"{dd.DpcPct:0.0}%", dd.DpcPct >= 2 && (dr?.DpcPct == null || dd.DpcPct > dr.DpcPct * 2), "CPU time in drivers (DPC and interrupts) while timed" + (dr?.DpcPct != null ? $"\n#1: {dr.DpcPct:0.0}%" : ""));
                if (dd.CompileEvents > 0 || LogTells(sel)) item("Warm-up", dd.CompileEvents == 0 ? "done" : dd.CompileEvents + " shader lines", dd.CompileEvents > 0, dd.CompileEvents == 0 ? "No shader or pipeline work in the game's log while timed" : "Shader or pipeline work while timed: not fully warmed up\n" + string.Join("\n", dd.CompileLines));
            }
            var extra = r == null ? new List<string>() : c.Others.Where(o => !r.Others.Any(x => ProgramOf(x) == ProgramOf(o))).ToList();
            item("Also running", c.Others.Count == 0 ? "nothing over 1% CPU" : string.Join(", ", c.Others), extra.Count > 0, extra.Count > 0 ? "Not running during #1's test: " + string.Join(", ", extra) : "Programs using 1% of the CPU or more while timed");
            var sp = new StackPanel(); sp.Children.Add(wrap);
            int diffs = wrap.Children.OfType<StackPanel>().Count(s => ((TextBlock)s.Children[1]).Text.StartsWith("⚠"));
            if (!isFirst && diffs == 0 && r?.Driver == null && r?.TempV == null) sp.Children.Add(Tx("#1's test has no record of its conditions: it can't be told whether the comparison is fair.", 11, Txt3C));
            else if (!isFirst) sp.Children.Add(Tx(diffs == 0 ? "The same as #1's test: a fair comparison." : diffs + (diffs == 1 ? " thing differs" : " things differ") + " from #1's test: the comparison is less fair.", 11, diffs == 0 ? GoodC : WarnC));
            return sp;
        }

        // ---------- the queue, under Recent tests ----------
        UIElement QueueTool()
        {
            var sp = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
            var q = Lab.QueueFiles(Lab.Queue).OrderBy(f => f, StringComparer.Ordinal).ToList();
            var paused = Directory.Exists(Lab.Paused) ? Directory.GetFiles(Lab.Paused, "*.txt").OrderBy(f => f, StringComparer.Ordinal).ToList() : new List<string>();
            var files = q.Count > 0 ? q : paused; bool isPaused = q.Count == 0 && paused.Count > 0, needStart = Runner.NeedsAdmin && q.Count > 0;
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            if (files.Count > 0)
            {
                var pb = Flat(isPaused ? "Resume" : needStart ? "Start tests" : "Pause", isPaused ? "" : "", () => { E<Button>("BtnPause").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); benchSig = null; }, isPaused ? "Start the tests that are waiting" : needStart ? "Start the waiting tests (Windows asks for its permission)" : "The run going on finishes; the next waits");
                pb.Height = 26; pb.Margin = new Thickness(0); DockPanel.SetDock(pb, Dock.Right); head.Children.Add(pb);
            }
            head.Children.Add(Tx("Queue", 13, TxtC, FontWeights.SemiBold));
            if (files.Count > 0) { var n = Tx($"  {files.Count} · ~ {Math.Round(SpinLength.Minutes(files))} min" + (isPaused ? " · paused" : ""), 13, isPaused ? WarnC : Txt3C); head.Children.Add(n); }
            sp.Children.Add(head);
            if (files.Count == 0) { sp.Children.Add(Tx("Nothing queued.", 11, Txt3C)); return sp; }
            var list = new StackPanel(); sp.Children.Add(list); Border dragging = null;
            int i = 0;
            foreach (var f in files.Take(20))
            {
                var l = U.Lines(f); var name = l.Length > 0 ? l[0].Trim('﻿') : System.IO.Path.GetFileNameWithoutExtension(f); var why = l.Skip(1).FirstOrDefault(x => x.StartsWith("WHY=")); i++;
                var g = new DockPanel { Height = 34 };
                var rm = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Take it out of the queue", Width = 24, Child = new TextBlock { Text = "", FontFamily = LabFont.Icons, FontSize = 10, Foreground = Brush(Txt3C), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                var file = f; rm.MouseLeftButtonUp += (s, e) => { e.Handled = true; try { var dest = Lab.R("queue-cancelled"); Directory.CreateDirectory(dest); var to = System.IO.Path.Combine(dest, System.IO.Path.GetFileName(file)); if (File.Exists(to)) File.Delete(to); File.Move(file, to); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } benchSig = null; SafeRefresh(); };
                DockPanel.SetDock(rm, Dock.Right); g.Children.Add(rm);
                var eta = Tx("~" + Math.Max(1, Math.Round(SpinLength.Minutes(files.Take(i).ToList()))) + " min", 11, Txt3C); eta.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(eta, Dock.Right); g.Children.Add(eta);
                var grip = new TextBlock { Text = "", FontFamily = LabFont.Icons, FontSize = 11, Foreground = Brush(Txt3C), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.SizeNS, ToolTip = "Drag to reorder" };
                DockPanel.SetDock(grip, Dock.Left); g.Children.Add(grip);
                var nm = Tx(name, 13, TxtC); nm.ToolTip = why != null ? why.Substring(4) : null; g.Children.Add(nm);
                var row = new Border { Child = g, Tag = f, Background = Brushes.Transparent, CornerRadius = new CornerRadius(6), Padding = new Thickness(4, 0, 0, 0), AllowDrop = true };
                row.MouseEnter += (s, e) => { if (dragging == null) row.Background = Brush("#1C1824"); }; row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
                grip.MouseLeftButtonDown += (s, e) => { dragging = row; var tip = grip.ToolTip; grip.ToolTip = null; DragDrop.DoDragDrop(row, file, DragDropEffects.Move); grip.ToolTip = tip; dragging = null; };   // (its tip would stay open over the next row, and take the drop on Linux)
                row.DragOver += (s, e) => { row.Background = Brush("#2E2639"); e.Effects = DragDropEffects.Move; e.Handled = true; };
                row.DragLeave += (s, e) => row.Background = Brushes.Transparent;
                row.Drop += (s, e) =>
                {
                    var from = e.Data.GetData(typeof(string)) as string; if (from == null || from == file || !files.Contains(from)) return;   // (only a row of this list: text dragged in from elsewhere is no file)
                    var order = files.ToList(); order.Remove(from); order.Insert(files.IndexOf(file), from);   // (it takes the place of the row it is dropped on: before it going up, behind it going down)
                    Reorder(order); benchSig = null; SafeRefresh();
                };
                list.Children.Add(row);
            }
            if (files.Count > 20) sp.Children.Add(Tx($"and {files.Count - 20} more", 11, Txt3C));
            return sp;
        }
        // The queue runs in file-name order: new names "1-NN-<name>" in the order wanted (the runner reads only .txt files, so
        // a rename is seen whole). Behind every "0-" name: a test put first later still goes first.
        static void Reorder(List<string> order)
        {
            // (as one step for the runner, which takes no test meanwhile. One that can't be renamed: all get their names back)
            lock (Runner.admitLock)
            {
            var done = new List<(string Was, string Is)>(); int n = 0; var wide = "D" + Math.Max(2, order.Count.ToString().Length);   // (as many digits as the last one needs: "100" sorts before "11")
            foreach (var f in order)
            {
                try
                {
                    n++; var dir = System.IO.Path.GetDirectoryName(f); var bare = Regex.Replace(System.IO.Path.GetFileName(f), @"^[01]-\d{2,4}-", "");
                    var to = System.IO.Path.Combine(dir, $"1-{n.ToString(wide)}-{bare}"); if (!string.Equals(to, f, StringComparison.OrdinalIgnoreCase) && File.Exists(f) && !File.Exists(to)) { File.Move(f, to); done.Add((f, to)); }
                }
                catch (Exception skipped)
                {
                    Diagnostics.Skipped(skipped);
                    foreach (var d in Enumerable.Reverse(done)) try { File.Move(d.Is, d.Was); } catch (Exception again) { Diagnostics.Skipped(again); }
                    return;
                }
            }
            }
        }
    }
}
