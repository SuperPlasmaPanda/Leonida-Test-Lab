// Compare: A and B, picked on the leaderboards (a click: A, then B; again: out; or drag a row onto a
// slot), with two charts (zoom with the wheel, drag to move, double click to fit) and the numbers.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Ltl
{
    public partial class MainUi
    {
        const string ColA = "#F2709C", ColB = "#4FD1C5";
        Dictionary<string, double[]> views = NewViews();
        double[] curveFit; bool curveSet;
        static Dictionary<string, double[]> NewViews() => new Dictionary<string, double[]> { ["Curve"] = new[] { 0.0, 1, 0, 1 }, ["Secs"] = new[] { 0.0, 1, 0, 1 } };
        Point? panFrom; double[] panView; bool dragged; BoardRow dragRow; Point? dragFrom;

        void WireCompare()
        {
            foreach (var n in new[] { "BoardS", "BoardX" })
            {
                var board = ui[n];
                // Right-click: the row's menu.
                BoardRow menuRow = null;
                var menu = new ContextMenu();
                var items = new Dictionary<string, MenuItem>();
                Action<string, Action<BoardRow>> item = (text, act) => { var mi = new MenuItem { Header = text }; mi.Click += (s2, e2) => { if (menuRow != null) act(menuRow); }; menu.Items.Add(mi); items[text] = mi; };
                item("Benchmark again", r => BenchAgain(r));
                item("Add a note…", r => { var t = Ask($"A line about {r.Key}: what it changes or why it exists. It shows on the leaderboard, in Compare and on the share picture. Empty: no note.", "Note", r.Note, "Save"); if (t == null) return; Data.SetNote(r.Mode, r.Key, t); refChanged = true; SafeRefresh(); });
                item("Archive / bring back", r => { Data.ToggleArchived(r.Mode, r.Key); refChanged = true; SafeRefresh(); });
                menu.Items.Add(new Separator());
                item("Compare as A", r => SetSlot(0, r)); item("Compare as B", r => SetSlot(1, r));
                item("Share picture", r => { var keep = cmp; cmp = new[] { r, null }; try { ShareCard(); } finally { cmp = keep; } });
                item("Analysis…", r => { if (!AdvancedMode) { Msg("The Analysis window is part of advanced mode: turn it on in Settings (the cog) > Mode.", "Analysis"); return; } ShowAnalysis(Report.BuildName(r.Labels.Split('|')[0])); });
                item("Open its results folder", r => { var d = System.IO.Path.Combine(Lab.Export, Report.BuildName(r.Labels.Split('|')[0])); if (Directory.Exists(d)) Os.Desktop.OpenFolder(d); else Msg("This setup has no results folder (it was measured before the Test Lab kept one).", "Results"); });
                { var an = items["Analysis…"]; menu.Items.Remove(an); menu.Items.Insert(0, an); menu.Items.Insert(1, new Separator()); }
                board.ContextMenu = menu;
                board.PreviewMouseRightButtonDown += (s2, e2) => { menuRow = RowAt(e2); };
                board.ContextMenuOpening += (s2, e2) =>
                {
                    if (menuRow == null) { e2.Handled = true; return; }
                    // Only what can be done is offered; the rest is greyed out, with the reason.
                    bool again = CanAgain(menuRow);
                    items["Benchmark again"].IsEnabled = again; items["Benchmark again"].ToolTip = again ? "One more run with the settings of its last run; it joins this setup" : "Not possible for this one: its settings were not kept, or its build is not on this PC any more";
                    items["Archive / bring back"].Header = menuRow.Archived ? "Bring back from the archive" : "Archive (hide from the leaderboard)";
                    items["Add a note…"].Header = string.IsNullOrEmpty(menuRow.Note) ? "Add a note…" : "Change the note…";
                };
                board.PreviewMouseLeftButtonUp += (s, e) =>
                {
                    if (dragged) { dragged = false; return; }
                    var row = RowAt(e); if (row != null) { lastPicked = row.Labels; lastPickedRun = false; ToggleRow(row); }
                };
                board.PreviewMouseLeftButtonDown += (s, e) => { dragRow = RowAt(e); dragFrom = e.GetPosition(null); dragged = false; };
                board.PreviewMouseMove += (s, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed || dragRow == null || dragFrom == null) return;
                    var p = e.GetPosition(null);
                    if (Math.Abs(p.X - dragFrom.Value.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - dragFrom.Value.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                    var row = dragRow; dragRow = null; dragFrom = null; dragged = true;
                    DragDrop.DoDragDrop((DependencyObject)s, new DataObject("LabBoardRow", row), DragDropEffects.Copy);
                };
            }
            // Recent tests: right-click a line for its own menu. A line whose setup is on a leaderboard gets that row's actions too.
            {
                var rec = ui["Recent"]; RecentRow recRow = null; var rmenu = new ContextMenu(); var ritems = new Dictionary<string, MenuItem>();
                Func<RecentRow, BoardRow> boardOf = rr =>
                {
                    var mine = new HashSet<string>((rr.Labels ?? "").Split('|'));
                    foreach (var bn in new[] { "BoardS", "BoardX" }) { var hit = (E<ItemsControl>(bn).ItemsSource as List<BoardRow>)?.FirstOrDefault(br => (br.Labels ?? "").Split('|').Any(mine.Contains)); if (hit != null) return hit; }
                    return null;
                };
                Action<string, Action<RecentRow>> ritem = (text, act) => { var mi = new MenuItem { Header = text }; mi.Click += (s2, e2) => { if (recRow != null) act(recRow); }; rmenu.Items.Add(mi); ritems[text] = mi; };
                ritem("Analysis…", rr => { if (!AdvancedMode) { Msg("The Analysis window is part of advanced mode: turn it on in Settings (the cog) > Mode.", "Analysis"); return; } var last = (rr.Labels ?? "").Split('|').Last(); ShowAnalysis(Report.BuildName(last), Report.RunName(last)); });
                ritem("Open its results folder", rr => { var last = (rr.Labels ?? "").Split('|').Last(); var d = System.IO.Path.Combine(Lab.Export, Report.BuildName(last)); if (Directory.Exists(d)) Os.Desktop.OpenFolder(d); else Msg("This test has no results folder.", "Results"); });
                rmenu.Items.Add(new Separator());
                ritem("Benchmark again", rr => { var b = boardOf(rr); if (b != null) BenchAgain(b); });
                ritem("Compare as A", rr => { var b = boardOf(rr); if (b != null) SetSlot(0, b); }); ritem("Compare as B", rr => { var b = boardOf(rr); if (b != null) SetSlot(1, b); });
                rec.ContextMenu = rmenu;
                // A click on a recent test makes it the one the Analysis button opens.
                rec.PreviewMouseLeftButtonUp += (s2, e2) =>
                {
                    var el = e2.OriginalSource as DependencyObject;
                    for (int n = 0; el != null && n < 20; n++) { if (el is FrameworkElement fe && fe.DataContext is RecentRow rr1) { lastPicked = rr1.Labels; lastPickedRun = true; break; } if (!(el is Visual)) break; el = VisualTreeHelper.GetParent(el); }
                };
                rec.PreviewMouseRightButtonDown += (s2, e2) =>
                {
                    recRow = null; var el = e2.OriginalSource as DependencyObject;
                    for (int n = 0; el != null && n < 20; n++) { if (el is FrameworkElement fe && fe.DataContext is RecentRow rr0) { recRow = rr0; break; } if (!(el is Visual)) break; el = VisualTreeHelper.GetParent(el); }
                };
                rec.ContextMenuOpening += (s2, e2) =>
                {
                    if (recRow == null) { e2.Handled = true; return; }
                    var b = boardOf(recRow); bool again = b != null && CanAgain(b);
                    ritems["Benchmark again"].IsEnabled = again; ritems["Compare as A"].IsEnabled = ritems["Compare as B"].IsEnabled = b != null;
                    foreach (var k in new[] { "Benchmark again", "Compare as A", "Compare as B" }) { ritems[k].ToolTip = ritems[k].IsEnabled ? null : "Only for tests whose setup is on a leaderboard."; ToolTipService.SetShowOnDisabled(ritems[k], true); }
                };
            }
            foreach (var t in new[] { Tuple.Create("CmpASlot", "CmpAFrame", 0, ColA), Tuple.Create("CmpBSlot", "CmpBFrame", 1, ColB) })
            {
                var slot = ui[t.Item1]; var frame = E<Border>(t.Item2); int i = t.Item3; var col = t.Item4;
                slot.DragEnter += (s, e) => { if (e.Data.GetDataPresent("LabBoardRow")) { e.Effects = DragDropEffects.Copy; frame.BorderBrush = Brush(col); } else e.Effects = DragDropEffects.None; e.Handled = true; };
                slot.DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent("LabBoardRow") ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
                slot.DragLeave += (s, e) => frame.BorderBrush = Brush("#2E2639");
                slot.Drop += (s, e) =>
                {
                    frame.BorderBrush = Brush("#2E2639");
                    if (!(e.Data.GetData("LabBoardRow") is BoardRow row)) return;
                    if (Same(cmp[i], row)) return;
                    SetSlot(i, row);
                };
            }
            E<Button>("CmpFull").Click += (s, e) => ExportCompare();
            E<Button>("CmpShare").Click += (s, e) => ShareCard();
            E<Button>("CmpPics").Click += (s, e) => PictureSlider();
            E<Button>("CmpAb").Click += (s, e) => AbTest();
            E<Button>("CmpText").Click += (s, e) => CopyText();
            foreach (var n in new[] { "CmpCurve", "CmpSecs" })
            {
                var cv = E<Canvas>(n); var key = n == "CmpCurve" ? "Curve" : "Secs";
                cv.SizeChanged += (s, e) => DrawCompare();
                cv.MouseWheel += (s, e) =>
                {
                    var v = views[key]; double pw = cv.ActualWidth - 34, ph = cv.ActualHeight - 16; if (pw <= 0 || ph <= 0) return;
                    var pos = e.GetPosition(cv); double fx = Math.Min(1, Math.Max(0, (pos.X - 30) / pw)), fy = Math.Min(1, Math.Max(0, 1 - pos.Y / ph));
                    double z = e.Delta > 0 ? 0.8 : 1.25;
                    double cx = v[0] + (v[1] - v[0]) * fx, cy = v[2] + (v[3] - v[2]) * fy;
                    double wx = Math.Min(1, Math.Max(0.005, (v[1] - v[0]) * z)), wy = Math.Min(1, Math.Max(0.02, (v[3] - v[2]) * z));
                    double nx0 = Math.Min(1 - wx, Math.Max(0, cx - wx * fx)), ny0 = Math.Min(1 - wy, Math.Max(0, cy - wy * fy));
                    views[key] = new[] { nx0, nx0 + wx, ny0, ny0 + wy }; e.Handled = true; DrawCompare();
                };
                cv.MouseLeftButtonDown += (s, e) =>
                {
                    if (e.ClickCount >= 2) { views[key] = key == "Curve" && curveFit != null ? curveFit : new[] { 0.0, 1, 0, 1 }; DrawCompare(); return; }
                    panFrom = e.GetPosition(cv); panView = views[key]; cv.CaptureMouse();
                };
                cv.MouseMove += (s, e) =>
                {
                    if (!cv.IsMouseCaptured || panFrom == null) return;
                    var v = panView; double pw = cv.ActualWidth - 34, ph = cv.ActualHeight - 16; var p = e.GetPosition(cv);
                    double dx = (p.X - panFrom.Value.X) / pw * (v[1] - v[0]), dy = (p.Y - panFrom.Value.Y) / ph * (v[3] - v[2]);
                    double wx = v[1] - v[0], wy = v[3] - v[2];
                    double nx0 = Math.Min(1 - wx, Math.Max(0, v[0] - dx)), ny0 = Math.Min(1 - wy, Math.Max(0, v[2] + dy));
                    views[key] = new[] { nx0, nx0 + wx, ny0, ny0 + wy }; DrawCompare();
                };
                cv.MouseLeftButtonUp += (s, e) => { panFrom = null; cv.ReleaseMouseCapture(); };
            }
            foreach (var n in new[] { "CmpAPicBox", "CmpBPicBox" })
                ui[n].MouseLeftButtonUp += (s, e) => { if (((Border)s).Child is Image img && img.Tag is string p) ShowPicture(p, System.IO.Path.GetFileNameWithoutExtension(p).Replace("-deck", "")); };
        }

        static bool Same(BoardRow x, BoardRow y) => x != null && y != null && x.Key == y.Key && x.Mode == y.Mode && (x.Tools ?? "") == (y.Tools ?? "");
        BoardRow RowAt(MouseButtonEventArgs e) => RowAt(e.OriginalSource as DependencyObject);
        BoardRow RowAt(DependencyObject el)
        {
            for (int n = 0; el != null && n < 16; n++)
            {
                if (el is ButtonBase) return null;
                if (el is ListViewItem lvi) return lvi.DataContext as BoardRow;
                if (!(el is Visual)) return null;
                el = VisualTreeHelper.GetParent(el);
            }
            return null;
        }
        void MarkSlots()
        {
            foreach (var n in new[] { "BoardS", "BoardX" })
                if (E<ItemsControl>(n).ItemsSource is IEnumerable<BoardRow> items)
                    foreach (var it in items) { it.IsA = Same(cmp[0], it); it.IsB = Same(cmp[1], it); }
        }
        void SetSlot(int i, BoardRow row)
        {
            if (Same(cmp[i], row)) cmp[i] = null; else { if (Same(cmp[1 - i], row)) cmp[1 - i] = null; cmp[i] = row; }
            MarkSlots(); E<TabControl>("Tabs").SelectedIndex = 0; ShowCompare();
        }
        void ToggleRow(BoardRow row)
        {
            if (Same(cmp[0], row)) cmp[0] = null;
            else if (Same(cmp[1], row)) cmp[1] = null;
            else if (cmp[0] == null) cmp[0] = row;
            else cmp[1] = row;
            MarkSlots(); E<TabControl>("Tabs").SelectedIndex = 0; ShowCompare();
        }

        void LoadPic(Image img, string labels)
        {
            img.Source = null; img.Tag = null;
            foreach (var l in labels.Split('|'))
            {
                var p = Data.Picture(l);
                if (p == "" || !File.Exists(p)) continue;
                var bi = GameCrop.Pic(p, 600);
                img.Source = bi; img.Tag = p; return;
            }
        }
        List<RunFrames> TestFrames(BoardRow row) => row == null ? new List<RunFrames>() : row.Labels.Split('|').Where(l => l != "" && !l.EndsWith("-warm")).Select(Data.FramesOf).Where(f => f != null).ToList();

        // The bottom panel has one height, the one the person dragged it to (240 to start with), whatever tab is open and
        // whether builds are marked or not: the line they drag never moves by itself. What is inside fits that height.
        string growBack;
        void FitCompare()
        {
            try
            {
                var row = win.FindName("CmpRow") as RowDefinition; if (row == null) return;
                int h = Lab.GetInt("PanelHeight", 300, 200, 900); if (Math.Abs(row.Height.Value - h) > 0.5) row.Height = new GridLength(h);
                bool none = cmp[0] == null && cmp[1] == null;
                // The pictures keep 16:9 and leave room for the build's name under them at every panel height.
                // (a tall panel, from the grow button or a drag: bigger pictures)
                double ph = h >= 420 ? Math.Min(230, h - 190) : Math.Max(90, Math.Min(133, h - 132)), pw = Math.Round(ph * 16 / 9);
                foreach (var n in new[] { "CmpASlot", "CmpBSlot" }) { var g = ui[n] as FrameworkElement; if (g != null) { g.Height = ph; g.Width = pw; } }
                foreach (var n in new[] { "CmpAName", "CmpBName" }) { var t = ui[n] as FrameworkElement; if (t != null) t.MaxWidth = pw; }
                // (the big fps under each picture only when the panel is tall enough for it; the table has the same number)
                foreach (var n in new[] { "CmpAFps", "CmpBFps" }) { var t = ui[n] as FrameworkElement; if (t != null) t.Visibility = h >= 290 && !none ? Visibility.Visible : Visibility.Collapsed; }
                // (nothing marked: no empty name lines under the boxes, so a box's middle is the column's middle)
                foreach (var n in new[] { "CmpAName", "CmpBName", "CmpAInfo", "CmpBInfo" }) { var t = ui[n] as FrameworkElement; if (t != null) t.Visibility = none ? Visibility.Collapsed : Visibility.Visible; }
                // (nothing marked: the empty A and B boxes sit level with the "Compare two builds" text between them)
                foreach (var n in new[] { "CmpASlot", "CmpBSlot" }) { var col = (ui[n] as FrameworkElement)?.Parent as FrameworkElement; if (col != null) col.VerticalAlignment = none ? VerticalAlignment.Center : VerticalAlignment.Top; }
                var gi = win.FindName("CmpGrowIcon") as TextBlock; if (gi != null) gi.Text = h >= 420 ? "\uE73F" : "\uE740";
                var hint = ui["CmpHint"] as StackPanel; if (hint != null && hint.Children.Count > 0) hint.Children[0].Visibility = none && h < 250 ? Visibility.Collapsed : Visibility.Visible;   // (the A vs B badges: the slots already show them)
            }
            catch { }
        }
        void WireSplitters()
        {
            try
            {
                var cols = new[] { "ColS", "ColX", "ColR" }.Select(n => win.FindName(n) as ColumnDefinition).ToArray(); var row = win.FindName("CmpRow") as RowDefinition;
                var w = (Lab.Get("ColumnWidths", "") ?? "").Split(';').Select(x => U.TryD(x, out var d) ? d : 0).ToArray();
                if (w.Length == 3 && w.All(x => x >= 0.5 && x <= 2)) for (int i = 0; i < 3; i++) cols[i].Width = new GridLength(w[i], GridUnitType.Star);
                // The three always fill the window and never go under their smallest width: after any drag or window resize
                // the widths are put back in range (a panel squeezed thin, or pushed off the edge, could not be read).
                Action tidy = () =>
                {
                    double tot = cols.Sum(c => c.ActualWidth); if (tot < 100) return; var share = cols.Select(c => Math.Max(c.MinWidth, c.ActualWidth)).ToArray(); double sum = share.Sum();
                    if (sum > tot + 1) { double over = sum - tot; for (int i = 0; i < 3 && over > 0; i++) { double room = share[i] - cols[i].MinWidth; double take = Math.Min(room, over); share[i] -= take; over -= take; } sum = share.Sum(); }
                    for (int i = 0; i < 3; i++) cols[i].Width = new GridLength(share[i] / sum * 3, GridUnitType.Star);
                };
                win.SizeChanged += (s, e) => win.Dispatcher.BeginInvoke(tidy, DispatcherPriority.Background);
                Action saveCols = () => { double tot = cols.Sum(c => c.ActualWidth); if (tot > 0) Lab.Set("ColumnWidths", string.Join(";", cols.Select(c => (c.ActualWidth / tot * 3).ToString("0.###", U.Inv)))); };
                foreach (var n in new[] { "SplitSX", "SplitXR" })
                {
                    var sp = win.FindName(n) as GridSplitter; if (sp == null) continue;
                    sp.DragCompleted += (s, e) => { tidy(); win.Dispatcher.BeginInvoke(saveCols, DispatcherPriority.Background); };
                    sp.MouseDoubleClick += (s, e) => { foreach (var c in cols) c.Width = new GridLength(1, GridUnitType.Star); Lab.Set("ColumnWidths", ""); };
                }
                var sc = win.FindName("SplitCmp") as GridSplitter;
                // The bottom panel can never take the leaderboards' room: they always keep 220 pixels of height.
                Action cap = () =>
                {
                    var g = sc?.Parent as Grid; if (g == null || g.ActualHeight < 200) return;
                    double above = g.RowDefinitions.Take(2).Sum(r0 => r0.ActualHeight); double max = Math.Max(row.MinHeight, g.ActualHeight - above - 220);
                    if (Math.Abs(row.MaxHeight - max) > 0.5) row.MaxHeight = max; if (row.Height.Value > max) row.Height = new GridLength(max);
                };
                win.SizeChanged += (s, e) => win.Dispatcher.BeginInvoke(cap, DispatcherPriority.Background);
                win.Loaded += (s, e) => cap(); win.LayoutUpdated += (s, e) => { if (double.IsInfinity(row.MaxHeight)) cap(); };
                if (sc != null)
                {
                    sc.DragStarted += (s, e) => cap();
                    sc.DragCompleted += (s, e) => { Lab.Set("PanelHeight", ((int)row.ActualHeight).ToString()); FitCompare(); };
                    sc.MouseDoubleClick += (s, e) => { Lab.Set("PanelHeight", ""); FitCompare(); };
                }
                // The grow button: the panel as tall as it may be (the leaderboard keeps its 220 pixels), and back.
                var grow = win.FindName("CmpGrow") as Button;
                if (grow != null) grow.Click += (s, e) =>
                {
                    cap(); bool big = row.ActualHeight >= Math.Min(row.MaxHeight, 900) - 4;
                    if (!big) { growBack = Lab.Get("PanelHeight", ""); Lab.Set("PanelHeight", ((int)Math.Min(double.IsInfinity(row.MaxHeight) ? 600 : row.MaxHeight, 900)).ToString()); }
                    else Lab.Set("PanelHeight", growBack ?? "");
                    FitCompare();
                };
            }
            catch { }
        }
        void ShowCompare()
        {
            views = NewViews(); curveSet = false; curveFit = null;
            var a = cmp[0]; var b = cmp[1];
            foreach (var side in new[] { new { R = a, L = "A" }, new { R = b, L = "B" } })
            {
                var r = side.R; var l = side.L;
                // The slot's letter stays small in the top-left corner (dim while empty).
                ui[$"Cmp{l}Empty"].Visibility = r != null ? Visibility.Collapsed : Visibility.Visible;
                ui[$"Cmp{l}Badge"].Opacity = r != null ? 1.0 : 0.35;
                var img = E<Image>($"Cmp{l}Pic");
                if (r == null) { img.Source = null; img.Tag = null; TB($"Cmp{l}Name").Text = ""; TB($"Cmp{l}Info").Text = ""; TB($"Cmp{l}Fps").Text = ""; continue; }
                TB($"Cmp{l}Name").Text = Shown(r.Key); TB($"Cmp{l}Info").Text = $"Series {r.Mode} · {r.Build} · {r.Runs} run{(r.Runs != 1 ? "s" : "")} · {r.Method}" + (string.IsNullOrEmpty(r.Note) ? "" : "\n" + r.Note);
                TB($"Cmp{l}Fps").Text = r.Fps + " median fps";
                LoadPic(img, r.Labels);
            }
            ui["CmpFull"].IsEnabled = ui["CmpPics"].IsEnabled = ui["CmpText"].IsEnabled = a != null && b != null;
            bool canAb = a != null && b != null && CanAgain(a) && CanAgain(b); ui["CmpAb"].IsEnabled = canAb;
            ui["CmpAb"].ToolTip = canAb || a == null || b == null ? "The fair way to test a change: A and B are run again in turns (A, B, A, B, ...), so heat and background work hit both the same. Compare then says if the gap is real or noise." : $"Not possible for these two: {(CanAgain(a) ? b.Key : a.Key)} can't be run again (its settings were not kept, or its build is not on this PC any more).";
            ToolTipService.SetShowOnDisabled(ui["CmpAb"], true); ui["CmpShare"].IsEnabled = a != null || b != null;
            FitCompare();
            ui["CmpHint"].Visibility = a != null || b != null ? Visibility.Collapsed : Visibility.Visible; ui["CmpCurveT"].Visibility = ui["CmpSecsT"].Visibility = a != null || b != null ? Visibility.Visible : Visibility.Hidden;
            if (a != null && b != null)
            {
                double d = (b.Med - a.Med) / Math.Max(a.Med, 0.1) * 100;
                TB("CmpDelta").Text = d.ToString("+0;-0;0", U.Inv) + "%";
                bool real; var verdict = Verdict(a, b, out real);
                TB("CmpDelta").Foreground = Brush(!real ? "#EEE8F2" : d >= 0 ? "#4FD1C5" : "#FF8A8A");
                TB("CmpDeltaInfo").Text = verdict + (a.Method != b.Method ? "; timed differently" : "");
                ((Border)ui["CmpDeltaPill"]).Background = Brush(!real ? "#241E2E" : d >= 0 ? "#173032" : "#3A2326");
            }
            else { TB("CmpDelta").Text = ""; TB("CmpDeltaInfo").Text = ""; }
            ui["CmpDeltaPill"].Visibility = a != null && b != null ? Visibility.Visible : Visibility.Collapsed; ui["CmpHead"].Visibility = a != null || b != null ? Visibility.Visible : Visibility.Collapsed;
            diffsFor = null; if (E<TabControl>("Tabs").SelectedIndex == 1) FillDiffs();
            FillCmpTable(); DrawCompare();
        }

        void FillCmpTable()
        {
            var fa = TestFrames(cmp[0]); var fb = TestFrames(cmp[1]);
            // (the middle of the runs as the leaderboard takes it, U.Median: with an even number of runs, the mean of the two middle ones)
            Func<List<RunFrames>, Func<RunFrames, double?>, double?> mid = (runs, get) => { var v = runs.Select(get).Where(x => x != null).Select(x => x.Value).ToList(); return v.Count > 0 ? U.Median(v) : (double?)null; };
            Func<RunFrames, string, double?> st = (r, k) => r.Stats != null && r.Stats.TryGetValue(k, out var v) && v != null ? Convert.ToDouble(v, U.Inv) : (double?)null;
            var defs = new List<Tuple<string, Func<RunFrames, double?>, bool, string>> {
                Tuple.Create("median fps", (Func<RunFrames, double?>)(r => st(r, "fps_median")), true, "0.0"), Tuple.Create("average fps", (Func<RunFrames, double?>)(r => st(r, "fps_average")), true, "0.0"), Tuple.Create("1% low fps", (Func<RunFrames, double?>)(r => st(r, "fps_1pct_low")), true, "0.0"),
                Tuple.Create("0.1% low fps", (Func<RunFrames, double?>)(r => st(r, "fps_01pct_low")), true, "0.0"), Tuple.Create("99% frame ms", (Func<RunFrames, double?>)(r => st(r, "frametime_p99_ms")), false, "0"),
                Tuple.Create("stutters / run", (Func<RunFrames, double?>)(r => st(r, "stutters")), false, "0"), Tuple.Create("CPU busy ms", (Func<RunFrames, double?>)(r => st(r, "cpu_busy_ms_median")), false, "0.0"),
                Tuple.Create("GPU busy ms", (Func<RunFrames, double?>)(r => st(r, "gpu_busy_ms_median")), false, "0.0"), Tuple.Create("game memory GB", (Func<RunFrames, double?>)(r => r.Ram / 1024), false, "0.0") };
            var rows = new List<CmpRow>();
            foreach (var d in defs)
            {
                var va = mid(fa, d.Item2); var vb = mid(fb, d.Item2);
                var o = new CmpRow { Name = d.Item1, A = va != null ? va.Value.ToString(d.Item4, U.Inv) : "-", B = vb != null ? vb.Value.ToString(d.Item4, U.Inv) : "-", Diff = "", DiffColor = Brush("#A39AB3") };
                if (va != null && vb != null && Math.Abs(va.Value) > 0.0001)
                {
                    double pc = 100 * (vb.Value - va.Value) / Math.Abs(va.Value); o.Diff = pc.ToString("+0;-0;0", U.Inv) + "%";
                    if (Math.Abs(pc) >= 2 && !(d.Item1.EndsWith(" fps") && !d.Item1.Contains("low") && !cmpReal)) o.DiffColor = Brush((pc > 0) == d.Item3 ? "#4FD1C5" : "#FF8A8A");
                }
                if (va != null || vb != null) rows.Add(o);
            }
            E<ItemsControl>("CmpTable").ItemsSource = rows;
        }

        // ---- the charts ----
        static IEnumerable<double> NiceTicks(double lo, double hi, int want)
        {
            double span = Math.Max(hi - lo, 1e-9), raw = span / Math.Max(1, want);
            double mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), step = mag;
            foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (raw <= m * mag) { step = m * mag; break; }
            for (double t = Math.Ceiling(lo / step) * step; t <= hi + 1e-9; t += step) yield return t;
        }
        void Label(Canvas c, string text, double x, double y) { var t = new TextBlock { Text = text, FontSize = 10, Foreground = Brush("#877D98") }; Canvas.SetLeft(t, x); Canvas.SetTop(t, y); c.Children.Add(t); }
        void DrawChart(Canvas cv, string key, List<Tuple<List<Point>, string, double>> series, double xHi, double yHi, Func<double, string> xFmt, string yUnit)
        {
            double w = cv.ActualWidth, h = cv.ActualHeight; if (w < 60 || h < 40) return;
            var v = views[key]; double x0 = 30, pw = w - x0 - 4, ph = h - 16;
            double xa = xHi * v[0], xb = xHi * v[1], ya = yHi * v[2], yb = yHi * v[3];
            Func<double, double> px = x => pw * (x - xa) / Math.Max(xb - xa, 1e-9);
            Func<double, double> py = y => ph - ph * (y - ya) / Math.Max(yb - ya, 1e-9);
            var plot = new Canvas { Width = pw, Height = ph, ClipToBounds = true }; Canvas.SetLeft(plot, x0); Canvas.SetTop(plot, 0);
            foreach (var t in NiceTicks(ya, yb, 5)) { double y = py(t); plot.Children.Add(new Line { X1 = 0, X2 = pw, Y1 = y, Y2 = y, Stroke = Brush("#2A2433"), StrokeThickness = 1 }); Label(cv, t.ToString("0.#", U.Inv), 0, Math.Max(0, y - 7)); }
            foreach (var t in NiceTicks(xa, xb, 5)) { double lx = x0 + px(t) - 8; if (lx > x0 + 6 && lx < w - 26) Label(cv, xFmt(t), lx, ph + 2); }
            Label(cv, yUnit, 0, ph + 2);
            foreach (var sr in series)
            {
                if (sr.Item1.Count < 2) continue;
                // (thickness 0: a filled band, the spread of the runs)
                if (sr.Item3 == 0) { plot.Children.Add(new Polygon { Fill = Brush(sr.Item2), Opacity = 0.16, Points = new PointCollection(sr.Item1.Select(p => new Point(px(p.X), py(p.Y)))) }); continue; }
                var pl = new Polyline { Stroke = Brush(sr.Item2), StrokeThickness = sr.Item3, StrokeLineJoin = PenLineJoin.Round, Opacity = sr.Item3 < 2 ? 0.75 : 1.0, Points = new PointCollection(sr.Item1.Select(p => new Point(px(p.X), py(p.Y)))) };
                plot.Children.Add(pl);
            }
            cv.Children.Add(plot);
            cv.Cursor = v[0] > 0 || v[1] < 1 || v[2] > 0 || v[3] < 1 ? Cursors.SizeAll : Cursors.Cross;
        }
        void DrawCompare()
        {
            var cc = E<Canvas>("CmpCurve"); var cs = E<Canvas>("CmpSecs"); cc.Children.Clear(); cs.Children.Clear();
            var sides = new List<Tuple<List<RunFrames>, string>>();
            if (cmp[0] != null) sides.Add(Tuple.Create(TestFrames(cmp[0]), ColA));
            if (cmp[1] != null) sides.Add(Tuple.Create(TestFrames(cmp[1]), ColB));
            if (sides.Count == 0) return;
            var all = sides.SelectMany(s => s.Item1).SelectMany(r => r.Ms).OrderBy(x => x).ToArray();
            if (all.Length > 0)
            {
                double ymax = Math.Max(40, Math.Ceiling(all[all.Length - 1] * 1.05 / 10) * 10);
                double fit = Math.Max(40, Math.Ceiling(all[(int)((all.Length - 1) * 0.995)] * 1.1 / 10) * 10);
                if (!curveSet) { views["Curve"] = new[] { 0.0, 1, 0, Math.Min(1.0, fit / ymax) }; curveSet = true; curveFit = views["Curve"]; }
                var v = views["Curve"]; var series = new List<Tuple<List<Point>, string, double>>();
                foreach (var sd in sides)
                {
                    var arr = sd.Item1.SelectMany(r => r.Ms).OrderBy(x => x).ToArray(); int n = arr.Length; if (n == 0) continue;
                    int i0 = Math.Max(0, (int)Math.Floor(v[0] * (n - 1)) - 1), i1 = Math.Min(n - 1, (int)Math.Ceiling(v[1] * (n - 1)) + 1);
                    int step = Math.Max(1, (i1 - i0) / 500); var pts = new List<Point>();
                    for (int i = i0; i <= i1; i += step) pts.Add(new Point(100.0 * i / Math.Max(1, n - 1), arr[i]));
                    pts.Add(new Point(100.0 * i1 / Math.Max(1, n - 1), arr[i1]));
                    series.Add(Tuple.Create(pts, sd.Item2, 2.0));
                }
                DrawChart(cc, "Curve", series, 100, ymax, t => Math.Round(t, 1).ToString(U.Inv) + "%", "ms");
            }
            double fmax = 5, smax = 1;
            foreach (var sd in sides) foreach (var r in sd.Item1) { foreach (var q in r.PerSec) if (q > fmax) fmax = q; if (r.PerSec.Length - 1 > smax) smax = r.PerSec.Length - 1; }
            fmax = Math.Ceiling(fmax * 1.15 / 5) * 5;
            var s2 = new List<Tuple<List<Point>, string, double>>();
            // One line per build: each second's middle value of its runs, with a band from the lowest to the highest.
            foreach (var sd in sides)
            {
                var runs = sd.Item1.Where(r => r.PerSec.Length >= 2).ToList(); if (runs.Count == 0) continue;
                int len = runs.Max(r => r.PerSec.Length); var mid = new List<Point>(); var lo = new List<Point>(); var hi = new List<Point>();
                for (int i = 0; i < len; i++)
                {
                    var v = runs.Where(r => r.PerSec.Length > i).Select(r => (double)r.PerSec[i]).ToList(); if (v.Count == 0) continue;
                    mid.Add(new Point(i, U.Median(v))); lo.Add(new Point(i, v.Min())); hi.Add(new Point(i, v.Max()));
                }
                if (runs.Count > 1) { hi.Reverse(); s2.Add(Tuple.Create(lo.Concat(hi).ToList(), sd.Item2, 0.0)); }
                s2.Add(Tuple.Create(mid, sd.Item2, 2.0));
            }
            DrawChart(cs, "Secs", s2, smax, fmax, t => Math.Round(t).ToString(U.Inv) + " s", "fps");
        }

        void ExportCompare()
        {
            var a = cmp[0]; var b = cmp[1]; if (a == null || b == null) return;
            win.Cursor = Cursors.Wait;
            try
            {
                var dir = CompareExport.Export(CompareExport.Spec(a.Key, a.Mode, a.Labels), CompareExport.Spec(b.Key, b.Mode, b.Labels), Setups.ComparisonMismatch(a, b));
                if (dir != null && File.Exists(System.IO.Path.Combine(dir, "Compare.md")))
                {
                    bool copied = true; try { Clipboard.SetText(U.Read(System.IO.Path.Combine(dir, "Compare.md"))); } catch { copied = false; }   // (another program has it open)
                    Os.Desktop.OpenFolder(dir);
                    Msg($"Exported to {dir} (Compare.md and the charts as compare.png)" + (copied ? ", and copied: paste it into a chat or an AI." : ". It was not copied: another program is using the clipboard."), "Export comparison");
                }
                else Msg("The comparison could not be exported.", "Export comparison");
            }
            catch (Exception ex) { Msg("The comparison could not be exported:\n" + ex.Message, "Export comparison"); }
            finally { win.Cursor = null; }
        }
    }
}
