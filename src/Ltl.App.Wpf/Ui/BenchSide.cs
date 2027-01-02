// Benchmark mode's right side (see Bench.cs): recent tests by day, or head-to-head for the builds picked, with their frame times.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ltl
{
    public partial class MainUi
    {
        // ---------- the right side: recent tests by day ----------
        bool railShut; int railCount = 10;   // the rail starts at the last 10 tests each launch
        // The right rail: recent tests, one line each (time, build, fps), then the queue. It can shut to a thin strip.
        UIElement Timeline()
        {
            var sp = new StackPanel();
            var h = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var shut = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Hide recent tests and the queue", Width = 22, Child = new TextBlock { Text = "\uE76C", FontFamily = LabFont.Icons, FontSize = 11, Foreground = Brush(Txt3C), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            shut.MouseLeftButtonUp += (s, e) => { railShut = true; Lab.Set("RailShut", "1"); benchSig = null; ShowBench(); };
            DockPanel.SetDock(shut, Dock.Right); h.Children.Add(shut);
            h.Children.Add(Tx("Recent tests", 13, TxtC, FontWeights.SemiBold)); sp.Children.Add(h);
            var recent = recentTests;
            var shown = recent.Take(railCount).ToList(); string day = null;
            bool manyDays = shown.Select(r => Day(StartedOf((r.Labels ?? "").Split('|').Last()))).Distinct().Count() > 1;
            if (recent.Count == 0) sp.Children.Add(Tx(resultsIn ? "No tests yet." : "Reading your results...", 11, Txt3C));
            string buildOf(string label) => runInfo.TryGetValue(label, out var ri) && !string.IsNullOrEmpty(ri.Build) ? ri.Build : Report.BuildName(label);   // (an old run can lack its build: the test's own name then)
            var twice = shown.Select(r => buildOf((r.Labels ?? "").Split('|').Last())).Distinct().GroupBy(b => U.Pretty(b)[0]).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();   // (versions or programs of one build: each says which)
            bool firstRow = true;
            foreach (var r in shown)
            {
                var last = (r.Labels ?? "").Split('|').Last(); var t = StartedOf(last); var d = Day(t);
                if (manyDays && d != day) { day = d; var c = Caps(d); c.Margin = new Thickness(0, sp.Children.Count > 1 ? 8 : 0, 0, 2); sp.Children.Add(c); }
                var build = buildOf(last); var name = U.Pretty(build)[0]; if (twice.Contains(name)) name = U.PrettyFull(build);
                var g = new Grid { Height = 24 }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(Num(t == DateTime.MinValue ? "" : t.ToString("HH:mm", U.Inv), 11, Txt3C)); ((TextBlock)g.Children[0]).HorizontalAlignment = HorizontalAlignment.Left;
                var nm = Tx(name, 13, r.Mode == "S" ? "#C6A7FF" : TxtC); nm.Opacity = r.Dim; var nmLine = new DockPanel(); var sm = SystemMark(SavedResult.SystemOfRun(last), 10); DockPanel.SetDock(sm, Dock.Left); nmLine.Children.Add(sm); nmLine.Children.Add(nm); Grid.SetColumn(nmLine, 1); g.Children.Add(nmLine);
                var f = Num(r.Fps, 13, TxtC, FontWeights.SemiBold); f.Opacity = r.Dim; f.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(f, 2); g.Children.Add(f);
                var tip = U.PrettyFull(build) + "\n" + Shown(last) + (r.Mode == "S" ? " · Series S" : "") + (string.IsNullOrEmpty(r.Why) ? "" : "\n" + r.Why) + (firstRow && !string.IsNullOrEmpty(sayBlock.Text) && !sayBlock.Text.StartsWith("Pick a build") ? "\n" + sayBlock.Text : "") + "\nClick: the test's page";
                var row = new Border { Child = g, Background = Brushes.Transparent, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(5), Padding = new Thickness(4, 0, 4, 0), ToolTip = tip };
                row.MouseEnter += (s, e) => row.Background = Brush("#1C1824"); row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
                Pressable(row, $"{U.PrettyFull(build)}, {r.Fps} fps", () => { lastPicked = r.Labels; lastPickedRun = true; benchDetail = last; benchSig = null; ShowBench(); });
                sp.Children.Add(row); firstRow = false;
            }
            if (recent.Count > 10)
            {
                var links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 4, 0, 0) };
                Func<string, Action, TextBlock> link = (s, go) => { var l = Tx(s, 11, Txt3C); l.Cursor = Cursors.Hand; l.Margin = new Thickness(0, 0, 14, 0); l.MouseEnter += (a, e) => l.Foreground = Brush(AccC); l.MouseLeave += (a, e) => l.Foreground = Brush(Txt3C); l.MouseLeftButtonUp += (a, e) => { go(); benchSig = null; ShowBench(); }; return l; };
                if (recent.Count > railCount) links.Children.Add(link("Show more", () => railCount += 10));
                if (railCount > 10) links.Children.Add(link("Show less", () => railCount = 10));
                sp.Children.Add(links);
            }
            sp.Children.Add(QueueTool());
            return sp;
        }
        UIElement RailStrip()
        {
            var b = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Show recent tests and the queue", Padding = new Thickness(0, 4, 0, 0),
                Child = new TextBlock { Text = "\uE76B", FontFamily = LabFont.Icons, FontSize = 11, Foreground = Brush(Txt3C), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top } };
            b.MouseLeftButtonUp += (s, e) => { railShut = false; Lab.Set("RailShut", "0"); benchSig = null; ShowBench(); };
            return b;
        }

        // ---------- the right side: head-to-head ----------
        UIElement HeadToHead()
        {
            var a = cmp[0]; var b = cmp[1]; var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var clear = Flat("Clear", "\uE711", () => { cmp[0] = cmp[1] = null; cmpC = null; benchSig = null; ShowBench(); }, "Unmark A, B and C"); clear.Margin = new Thickness(0); DockPanel.SetDock(clear, Dock.Right); top.Children.Add(clear);
            top.Children.Add(Tx("Head to head", 20, TxtC, FontWeights.SemiBold)); sp.Children.Add(top);
            // the two sides
            var sides = new Grid(); sides.ColumnDefinitions.Add(new ColumnDefinition()); sides.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) }); sides.ColumnDefinitions.Add(new ColumnDefinition());
            int col = 0;
            foreach (var x in new[] { Tuple.Create(a, "A", ColA), Tuple.Create(b, "B", ColB) })
            {
                var box = new Border { Background = Brush(RaisedC), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), BorderBrush = Brush(x.Item3), BorderThickness = new Thickness(0, 2, 0, 0) };
                var st = new StackPanel(); box.Child = st;
                if (x.Item1 == null) { st.Children.Add(Tx(x.Item2, 13, x.Item3, FontWeights.Bold)); st.Children.Add(new TextBlock { Text = "Click a row to mark " + x.Item2, FontSize = 13, Foreground = Brush(Txt3C), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) }); }
                else
                {
                    var p = U.Pretty(x.Item1.Build); var n = new TextBlock { FontSize = 13, Foreground = Brush(TxtC), TextTrimming = TextTrimming.CharacterEllipsis };
                    n.Inlines.Add(new Run(x.Item2 + "  ") { Foreground = Brush(x.Item3), FontWeight = FontWeights.Bold }); n.Inlines.Add(new Run(p[0]) { FontWeight = FontWeights.SemiBold }); n.ToolTip = U.PrettyFull(x.Item1.Build) + "\n" + x.Item1.Key;
                    var nl = new DockPanel(); var sm = SystemMark(SavedResult.SystemOfRuns(x.Item1.Labels)); DockPanel.SetDock(sm, Dock.Left); nl.Children.Add(sm); nl.Children.Add(n); st.Children.Add(nl);
                    // (two tests of one build are told apart by the tests' own names)
                    var under = Tx(string.Concat(new[] { p[1], a?.Build == b?.Build ? Shown(x.Item1.Key) : "" }.Where(s => s != "").Select(s => s + " · ")) + x.Item1.Runs + (x.Item1.Runs == 1 ? " run" : " runs") + (UpscalerUsed(Timed(x.Item1).LastOrDefault()) is string used ? " · " + used : ""), 11, Txt2C); under.ToolTip = under.Text; st.Children.Add(under);
                    var f = new TextBlock { Margin = new Thickness(0, 4, 0, 0) }; Typography.SetNumeralAlignment(f, FontNumeralAlignment.Tabular);
                    f.Inlines.Add(new Run(x.Item1.Fps) { FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }); f.Inlines.Add(new Run(" median fps") { FontSize = 13, Foreground = Brush(Txt2C) }); st.Children.Add(f);
                }
                Grid.SetColumn(box, col); sides.Children.Add(box); col += 2;
            }
            sp.Children.Add(sides);
            if (a != null && b != null)
            {
                bool real; var verdict = Verdict(a, b, out real); double d = Setups.GapPct(a, b);
                var v = new Border { Background = Brush(!real ? RaisedC : d >= 0 ? "#14302A" : "#3A2326"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 10, 0, 0) };
                var vt = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Brush(Txt2C) };
                vt.Inlines.Add(new Run("B " + d.ToString("+0.0;-0.0;0.0", U.Inv) + "%  ") { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(!real ? TxtC : d >= 0 ? GoodC : BadC) });
                vt.Inlines.Add(new Run(verdict));
                v.Child = vt; sp.Children.Add(v);
                if (!real && Setups.ComparisonMismatch(a, b) == null && a.Method != "RouteBench" && !a.Spin.Flight)
                {
                    var sa = Spread(a) ?? a.Med * 0.02; var sb = Spread(b) ?? b.Med * 0.02; var need = RunsNeeded(Math.Abs(b.Med - a.Med), sa, sb, a.Runs, b.Runs, out var more);
                    if (need != null)
                    {
                        var cf = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                        if (more > 0)
                        {
                            var go = Flat($"Run more", "\uE768", () => { var k = FindBuild(a.Build); if (k != null) E<ComboBox>("BuildBox").SelectedItem = k; BenchmarkDialog(); }, $"Opens Run a test for A ({U.Pretty(a.Build)[0]}); pick {Math.Min(5, more)} runs there, then the same for B");
                            DockPanel.SetDock(go, Dock.Right); cf.Children.Add(go);
                        }
                        var ct = Tx(char.ToUpper(need[0]) + need.Substring(1), 11, Txt3C); ct.VerticalAlignment = VerticalAlignment.Center; ct.ToolTip = $"From each side's run-to-run spread (A ±{sa:0.0}, B ±{sb:0.0} fps) and the gap ({Math.Abs(b.Med - a.Med):0.0} fps): runs needed for a ~95% sure answer";
                        cf.Children.Add(ct); sp.Children.Add(cf);
                    }
                }
                // every number, B against A
                var rows = CompareRows(a, b, real);
                var mt = new Grid { Margin = new Thickness(0, 12, 0, 0) }; foreach (var w in new[] { 1.4, 1, 1, 0.8 }) mt.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
                int ri = 0; Action<UIElement, int, int> at = (e, r0, c0) => { Grid.SetRow(e, r0); Grid.SetColumn(e, c0); mt.Children.Add(e); };
                mt.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) }); at(Caps(""), 0, 0); at(Num("A", 11, ColA, FontWeights.Bold), 0, 1); at(Num("B", 11, ColB, FontWeights.Bold), 0, 2); at(Num("B vs A", 11, Txt3C, FontWeights.SemiBold), 0, 3);
                foreach (var r in rows)
                {
                    ri++; mt.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
                    at(Tx(r.Name, 13, Txt2C), ri, 0); at(Num(r.A, 13), ri, 1); at(Num(r.B, 13), ri, 2); at(Num(r.Diff, 13, Paint.ColorOf(r.DiffColor) == Paint.ColorOf(Brush("#A39AB3")) ? Txt3C : r.DiffColor.ToString(), FontWeights.SemiBold), ri, 3);
                }
                // memory: lower is better
                Func<BoardRow, Tuple<double?, double?, bool>> sm = SetupMem; var ma = sm(a); var mb = sm(b);
                foreach (var x in new[] { Tuple.Create("RAM GB", ma.Item1, mb.Item1), Tuple.Create("VRAM GB", ma.Item2, mb.Item2) })
                {
                    ri++; mt.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
                    at(Tx(x.Item1, 13, Txt2C), ri, 0); at(Num(G(x.Item2), 13), ri, 1); at(Num(G(x.Item3), 13), ri, 2);
                    string dtx = "", dc = Txt3C; if (x.Item2 > 0 && x.Item3 != null) { var pd = (x.Item3.Value - x.Item2.Value) / x.Item2.Value * 100; dtx = pd.ToString("+0;-0;0", U.Inv) + "%"; dc = Math.Abs(pd) < 2 ? Txt3C : pd < 0 ? GoodC : BadC; }
                    at(Num(dtx, 13, dc, FontWeights.SemiBold), ri, 3);
                }
                // from the runs' own records (the middle run of each)
                var la = MiddleRun(a); var lb2 = MiddleRun(b); var da = DeepView.DeepOf(la); var db = DeepView.DeepOf(lb2); bool unlike = da?.LatencyMs != null && db?.LatencyMs != null && da.LatencyKind != db.LatencyKind;
                foreach (var x in new[] {
                    // (each over its own stretch: input to screen and present to screen are not the same, no difference is told between them)
                    Tuple.Create("latency ms", da?.LatencyMs, db?.LatencyMs, false, "0", unlike ? $"A: {da.LatencyKind}. B: {db.LatencyKind}. These are not the same thing, so they are not compared" : da?.LatencyKind ?? db?.LatencyKind ?? ""),
                    Tuple.Create("smooth %", da?.SmoothPct, db?.SmoothPct, true, "0", "Frames within ±10% of the median frame time"),
                    // (only like with like: a chip's power (older AMD cards) is less than a whole card's, so those are not compared)
                    Tuple.Create("fps per watt", da?.PowerKind == db?.PowerKind || da?.FpsPerWatt == null || db?.FpsPerWatt == null ? da?.FpsPerWatt : null, da?.PowerKind == db?.PowerKind || da?.FpsPerWatt == null || db?.FpsPerWatt == null ? db?.FpsPerWatt : null, true, "0.00",
                        "fps for each watt the card drew" + $" ({CardFacts.PowerOf(new[] { da?.PowerKind, db?.PowerKind }.FirstOrDefault(k => k is "chip" or "processor"))})" + (da?.PowerKind != db?.PowerKind && da?.FpsPerWatt != null && db?.FpsPerWatt != null ? ". Not shown: the two cards' power is not measured the same way" : "")),
                    Tuple.Create("shared GPU GB", da?.SharedMb / 1024, db?.SharedMb / 1024, false, "0.0", "The game's memory spilled out of the card into shared GPU memory (lower is better)") })
                {
                    if (x.Item2 == null && x.Item3 == null) continue;
                    ri++; mt.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
                    var nmx = Tx(x.Item1, 13, Txt2C); nmx.ToolTip = x.Item6; at(nmx, ri, 0); at(Num(F1(x.Item2, x.Item5), 13), ri, 1); at(Num(F1(x.Item3, x.Item5), 13), ri, 2);
                    string dtx = "", dc = Txt3C; if (x.Item2 > 0 && x.Item3 != null && !(unlike && x.Item1 == "latency ms")) { var pd = (x.Item3.Value - x.Item2.Value) / x.Item2.Value * 100; dtx = pd.ToString("+0;-0;0", U.Inv) + "%"; dc = Math.Abs(pd) < 2 ? Txt3C : (pd > 0) == x.Item4 ? GoodC : BadC; }
                    at(Num(dtx, 13, dc, FontWeights.SemiBold), ri, 3);
                }
                sp.Children.Add(mt);
                var dla = la != null ? DeepView.DlssOf(la) : new Dictionary<string, string>(); var dlb = lb2 != null ? DeepView.DlssOf(lb2) : new Dictionary<string, string>();
                var dlDiff = dla.Keys.Union(dlb.Keys).Where(k0 => !(dla.TryGetValue(k0, out var va) && dlb.TryGetValue(k0, out var vb) && va == vb)).ToList();
                if (dlDiff.Count > 0) { var dw = Tx("DLSS files differ: " + string.Join(" · ", dlDiff.Select(k0 => $"{k0} A {(dla.TryGetValue(k0, out var va) ? va : "none")}, B {(dlb.TryGetValue(k0, out var vb) ? vb : "none")}")), 11, WarnC); dw.TextWrapping = TextWrapping.Wrap; dw.TextTrimming = TextTrimming.None; dw.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(dw); }
            }
            // frame times of A, B (and C): one run each, the one with the middle fps
            var chartRuns = new[] { Tuple.Create(a, ColA, "A"), Tuple.Create(b, ColB, "B"), Tuple.Create(cmpC, ColC, "C") }.Where(x => x.Item1 != null).ToList();
            if (chartRuns.Count > 0)
            {
                var ch = Caps("Frame times, one run each"); ch.Margin = new Thickness(0, 16, 0, 6); sp.Children.Add(ch);
                sp.Children.Add(FrameChart(chartRuns.Select(x => Tuple.Create(MiddleRun(x.Item1), x.Item2, x.Item3 + "  " + U.PrettyFull(x.Item1.Build))).Where(x => x.Item1 != null).ToList(), 170));
            }
            if (a != null && b != null)
            {
                // the settings that differ
                var switches = Setups.SideBySide(Setups.SettingsOf(a), Setups.SettingsOf(b)).Where(s => s.A != s.B);
                // (what the game itself held first: it has plain names, and counts whatever a build calls its switches)
                var differ = HeldSettings.Between(a.Labels, b.Labels, out var unread).Select(o => (o.Name, o.A, o.B, Switch: false)).Concat(switches.Select(s => (s.Name, s.A, s.B, true))).ToList();
                var sh = Caps(differ.Count > 0 ? "Settings that differ · " + differ.Count : unread == null ? "Same settings" : "No difference known"); sh.Margin = new Thickness(0, 16, 0, 4); sp.Children.Add(sh);
                foreach (var (name, inA, inB, isSwitch) in differ.Take(14))
                {
                    var g = new Grid { MinHeight = 24 }; foreach (var w in new[] { 1.5, 1, 1 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
                    var kt = Tx(name, 11, Txt2C); if (isSwitch) kt.FontFamily = new FontFamily("Consolas"); kt.ToolTip = isSwitch ? name : "What the game itself held while it was timed: " + name; g.Children.Add(kt);
                    var va = Tx(inA, 11, ColA); va.ToolTip = va.Text; Grid.SetColumn(va, 1); g.Children.Add(va);
                    var vb = Tx(inB, 11, ColB); vb.ToolTip = vb.Text; Grid.SetColumn(vb, 2); g.Children.Add(vb);
                    sp.Children.Add(g);
                }
                if (differ.Count > 14) sp.Children.Add(Tx($"and {differ.Count - 14} more: Export has them all", 11, Txt3C));
                if (unread != null) { var u = Tx(unread, 11, Txt3C); u.TextWrapping = TextWrapping.Wrap; sp.Children.Add(u); }
                var btns = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
                var fair = Flat("Fair A/B test", "\uE8AB", () => AbTest(), "Run A and B again in turns (A, B, B, A), so heat and background work hit both the same"); fair.IsEnabled = CanAgain(a) && CanAgain(b); btns.Children.Add(fair);
                btns.Children.Add(Flat("Pictures", "\uE8B9", PictureSlider, "The same moment of each part in both builds, with a line to drag"));
                if (VideoPair() != null) btns.Children.Add(Flat("Videos", "\uE768", ShowVideoPair, "The two benchmark videos over each other, in step, with a line to drag"));
                if (VideoPair() != null && Os.Name == "Windows") btns.Children.Add(Flat("Make a video", "\uE7F4", ShareVideo, "One finished video of both builds side by side, with their fps and a graph, to post"));
                btns.Children.Add(Flat("Share", "\uE72D", ShareCard, "A picture of A against B to share"));
                btns.Children.Add(Flat("Export", "\uEDE1", ExportCompare, "Compare.md and compare.png: every number"));
                btns.Children.Add(Flat("Copy", "\uE8C8", CopyText, "The comparison as text"));
                foreach (UIElement x in btns.Children) ((FrameworkElement)x).Margin = new Thickness(0, 0, 6, 6);
                sp.Children.Add(btns);
            }
            return sp;
        }
        static string MiddleRun(BoardRow r)
        {
            var ls = Timed(r).Select(l => new { l, f = Data.FramesOf(l) }).Where(x => x.f != null && x.f.Ms.Length > 10).OrderBy(x => StatOf(x.f, "fps_median") ?? 0).ToList();
            return ls.Count == 0 ? null : ls[ls.Count / 2].l;
        }
        // Frame time over the timed seconds: a line per run (the slowest frame of each slice, so spikes stay), stutters as dots.
        FrameworkElement FrameChart(List<Tuple<string, string, string>> runs, double height, bool fpsLines = false, bool clock = false)
        {
            var outer = new StackPanel();
            var cv = new Canvas { Height = height, ClipToBounds = true, Background = Brushes.Transparent };
            Action draw = () =>
            {
                cv.Children.Clear(); double w = cv.ActualWidth, h = cv.ActualHeight; if (w < 80) return;
                var data = runs.Select(x => new { x, f = Data.FramesOf(x.Item1) }).Where(x => x.f != null && x.f.Ms.Length > 10).ToList(); if (data.Count == 0) return;
                double x0 = 30, pw = w - x0 - 4, ph = h - 18;
                double secs = data.Max(d => d.f.Ms.Sum() / 1000.0);
                var allMs = data.SelectMany(d => d.f.Ms).OrderBy(v => v).ToArray(); double yMax = Math.Max(20, Math.Ceiling(allMs[(int)((allMs.Length - 1) * 0.999)] * 1.15 / 5) * 5);
                foreach (var t in NiceTicks(0, yMax, 4)) { double y = ph - ph * t / yMax; cv.Children.Add(new Line { X1 = x0, X2 = w - 4, Y1 = y, Y2 = y, Stroke = Brush("#241F2D"), StrokeThickness = 1 }); var lb = new TextBlock { Text = t.ToString("0", U.Inv), FontSize = 11, Foreground = Brush(Txt3C) }; Canvas.SetLeft(lb, 0); Canvas.SetTop(lb, Math.Max(0, y - 7)); cv.Children.Add(lb); }
                var unit = new TextBlock { Text = "ms", FontSize = 11, Foreground = Brush(Txt3C) }; Canvas.SetLeft(unit, 0); Canvas.SetTop(unit, ph + 3); cv.Children.Add(unit);
                foreach (var t in NiceTicks(0, secs, 5)) { double x = x0 + pw * t / Math.Max(secs, 0.1); if (x > x0 + 10 && x < w - 20) { var lb = new TextBlock { Text = t.ToString("0", U.Inv) + " s", FontSize = 11, Foreground = Brush(Txt3C) }; Canvas.SetLeft(lb, x - 8); Canvas.SetTop(lb, ph + 3); cv.Children.Add(lb); } }
                if (fpsLines) foreach (var fl in new[] { Tuple.Create(1000 / 60.0, "60 fps"), Tuple.Create(1000 / 30.0, "30 fps") })
                {
                    if (fl.Item1 >= yMax) continue; double y = ph - ph * fl.Item1 / yMax;
                    cv.Children.Add(new Line { X1 = x0, X2 = w - 4, Y1 = y, Y2 = y, Stroke = Brush("#5A5068"), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 } });
                    var lb = new TextBlock { Text = fl.Item2, FontSize = 11, Foreground = Brush(Txt3C) }; lb.Measure(new Size(200, 40)); Canvas.SetLeft(lb, w - 6 - lb.DesiredSize.Width); Canvas.SetTop(lb, y - 15); cv.Children.Add(lb);
                }
                foreach (var d in data)
                {
                    var ms = d.f.Ms; var slow = Frames.Slow(ms, d.f.Places); int buckets = Math.Max(50, (int)pw); var pts = new PointCollection(); double tAt = 0; int bi = -1; double bmax = 0, bt = 0;
                    var dots = new List<Tuple<Point, int>>();
                    for (int i = 0; i < ms.Length; i++)
                    {
                        tAt += ms[i] / 1000.0; int k = (int)(tAt / Math.Max(secs, 0.1) * buckets);
                        if (k != bi) { if (bi >= 0) pts.Add(new Point(x0 + pw * bt / Math.Max(secs, 0.1), ph - ph * Math.Min(bmax, yMax) / yMax)); bi = k; bmax = 0; }
                        if (ms[i] > bmax) { bmax = ms[i]; bt = tAt; }
                        if (slow[i]) dots.Add(Tuple.Create(new Point(x0 + pw * tAt / Math.Max(secs, 0.1), ph - ph * Math.Min(ms[i], yMax) / yMax), i));
                    }
                    if (bi >= 0) pts.Add(new Point(x0 + pw * bt / Math.Max(secs, 0.1), ph - ph * Math.Min(bmax, yMax) / yMax));
                    bool faint = d.x.Item3.StartsWith("#1 "); cv.Children.Add(new Polyline { Points = pts, Stroke = Brush(d.x.Item2), StrokeThickness = faint ? 1 : 1.4, Opacity = faint ? 0.5 : 0.9, StrokeLineJoin = PenLineJoin.Round });
                    if (!faint) { var deep = DeepView.DeepOf(d.x.Item1); var byIdx = deep?.Spikes.ToDictionary(s => s.Index) ?? new Dictionary<int, Spike>(); var see = SeeStutter(d.x.Item1);
                        foreach (var dp in dots.Take(300)) { var p = dp.Item1; var e = new Ellipse { Width = 7, Height = 7, Fill = Brush(d.x.Item2), Stroke = Brush(BgC), StrokeThickness = 1, Cursor = Cursors.Help, ToolTip = byIdx.TryGetValue(dp.Item2, out var sk) ? sk.Text : $"Spike {ms[dp.Item2]:0} ms" }; ToolTipService.SetInitialShowDelay(e, 80); var spot = DotToFilm(e, see, (p.X - x0) / pw * Math.Max(secs, 0.1), ms[dp.Item2]); Canvas.SetLeft(spot, p.X - spot.Width / 2); Canvas.SetTop(spot, p.Y - spot.Height / 2); cv.Children.Add(spot); } }
                }
            };
            cv.SizeChanged += (s, e) => draw(); cv.Loaded += (s, e) => draw();
            outer.Children.Add(new Border { Background = Brush("#141119"), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 8, 8, 4), Child = cv });
            if (clock && runs.Count > 0 && ClockStrip(runs[0].Item1) is FrameworkElement stripX) outer.Children.Add(stripX);
            var legend = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var r in runs)
            {
                var f = Data.FramesOf(r.Item1); var st = StatOf(f, "hitches");
                var it = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 2) };
                it.Children.Add(new Border { Width = 14, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Brush(r.Item2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                it.Children.Add(Tx((r.Item3 == "" ? Shown(r.Item1) : r.Item3 + " (" + Shown(r.Item1) + ")") + (st != null ? " · " + U.F(st.Value, "0") + (U.F(st.Value, "0") == "1" ? " stutter" : " stutters") : ""), 11, Txt2C)); legend.Children.Add(it);
            }
            legend.Children.Add(Tx("dots: frames over 2× the usual just before (hover one: what caused it)", 11, Txt3C));
            outer.Children.Add(legend);
            return outer;
        }
    }
}
