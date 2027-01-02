// The Lab menu's own windows: Events (the runner's log as one card per run) and This PC (the hardware, Windows settings
// and folders a benchmark depends on). Both in the Analysis window's frame (Dialog.xaml).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        // A window in the Test Lab's frame. body: XAML for the area under the title bar; extra: more resources.
        Window Framed(string title, double w, double h, string body, string extra = "")
        {
            w = Math.Min(w, SystemParameters.WorkArea.Width); h = Math.Min(h, SystemParameters.WorkArea.Height);   // (a small screen, or everything shown large)
            var xaml = Res("Dialog.xaml").Replace("{TITLE}", SecurityElement.Escape(title))
                .Replace("Width=\"640\" SizeToContent=\"Height\"", $"Width=\"{(int)w}\" Height=\"{(int)h}\" MinWidth=\"720\" MinHeight=\"460\"").Replace("ResizeMode=\"NoResize\"", "ResizeMode=\"CanResize\"").Replace("ResizeBorderThickness=\"0\"", "ResizeBorderThickness=\"6\"").Replace("ShowInTaskbar=\"False\"", "ShowInTaskbar=\"True\"")
                .Replace("</Window.Resources>", LabResources() + extra + "</Window.Resources>");
            int b0 = xaml.IndexOf("<StackPanel Margin=\"20,16,20,18\">", StringComparison.Ordinal), b1 = xaml.LastIndexOf("</StackPanel>", StringComparison.Ordinal);
            xaml = xaml.Substring(0, b0) + body + xaml.Substring(b1 + "</StackPanel>".Length);
            var w2 = (Window)XamlReader.Parse(xaml); if (win.IsVisible) w2.Owner = win; else w2.WindowStartupLocation = WindowStartupLocation.CenterScreen; w2.FontFamily = LabFont.Family; try { w2.Icon = win.Icon; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            Shell.FitWhenMaximized(w2); var max = (Button)w2.FindName("DlgMax"); max.Visibility = Visibility.Visible;
            max.Click += (s, e) => w2.WindowState = w2.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            w2.StateChanged += (s, e) => { max.Content = MaxIcon(w2); max.ToolTip = w2.WindowState == WindowState.Maximized ? "Back to its size" : "Maximize"; };
            ((Button)w2.FindName("DlgClose")).Click += (s, e) => w2.Close();
            w2.KeyDown += (s, e) => { if (e.Key == Key.Escape) w2.Close(); };
            return w2;
        }
        static string MaxIcon(Window w) => w.WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        // the main window's scroll bars, for the windows here
        static string LabResources() => Between(Res("MainWindow.xaml"), "<Style TargetType=\"ScrollBar\">", "<Style TargetType=\"Button\">");
        // and its drop-down
        static string BuildBoxStyle() => Between(Res("MainWindow.xaml"), "<Style x:Key=\"BuildBox\"", "<Style x:Key=\"Seg\"").Replace("Text=\"BUILD\"", "Text=\"\"");
        static readonly FontFamily Mdl2 = LabFont.Icons, MonoF = new FontFamily("Cascadia Mono, Consolas"), DisplayF = LabFont.Family;
        static Brush Tint(string hex, byte a) { var c = (Color)ColorConverter.ConvertFromString(hex); return Paint.Solid(Color.FromArgb(a, c.R, c.G, c.B)); }
        // A status pill: icon and word in its colour on a faint wash of it. pulse: a breathing dot (a run going on).
        static Border Pill(string text, string color, string icon, bool pulse = false, string tip = null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            if (pulse)
            {
                var dot = new Ellipse { Width = 7, Height = 7, Fill = Brush(color), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                dot.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
                sp.Children.Add(dot);
            }
            else if (icon != null) sp.Children.Add(new TextBlock { Text = icon, FontFamily = Mdl2, FontSize = 10, Foreground = Brush(color), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            sp.Children.Add(new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brush(color), VerticalAlignment = VerticalAlignment.Center });
            return new Border { Background = Tint(color, 0x26), BorderBrush = Tint(color, 0x55), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(9, 2, 10, 3), Child = sp, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip };
        }
        // A value over its small label (number strips, run cards).
        static StackPanel Stat(string value, string label, double size = 15, string color = TxtC, string tip = null)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 22, 0), ToolTip = tip };
            var v = Tx(value, size, color, FontWeights.SemiBold); v.FontFamily = DisplayF; Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular); sp.Children.Add(v);
            sp.Children.Add(Tx(label, 11.5, Txt3C)); return sp;
        }

        // ---------------- Events ----------------
        class EvRun { public string Label, Day = "", Start, End, Result, Status, Color, Icon, Reason, Kind, Name, Ver, World, Vram, Busy, Total, Fps, Low, Dir; public bool Named; public List<string> Lines = new List<string>(); public List<Tuple<string, string>> Steps = new List<Tuple<string, string>>(); public EvRun Copy() => (EvRun)MemberwiseClone(); }

        // runner-events.txt as runs (newest first) and the lines that belong to no run.
        static List<EvRun> EventRuns(string[] lines, List<string> lab)
        {
            var byLabel = new Dictionary<string, EvRun>(); var order = new List<EvRun>();
            foreach (var l in lines)
            {
                var m = Regex.Match(l, @"^\[(?:(\d{4}-\d\d-\d\d) )?(\d\d:\d\d:\d\d)\] (.*)$");   // (dated since 2.0.8)
                if (!m.Success) { if (l.Trim() != "") lab.Add(l); continue; }
                string t = m.Groups[2].Value, x = m.Groups[3].Value;
                var s = Regex.Match(x, @"^started: (\S+)$");
                if (s.Success) { var r = new EvRun { Label = s.Groups[1].Value, Day = m.Groups[1].Value, Start = t }; r.Steps.Add(Tuple.Create(t, "Started")); byLabel[r.Label] = r; order.Add(r); r.Lines.Add(l); continue; }
                var d = Regex.Match(x, @"^done: (\S+)(?: \((.*)\))?$");   // (no brackets: a build added, or only built)
                if (d.Success && byLabel.TryGetValue(d.Groups[1].Value, out var rd) && rd.Result == null)
                {
                    // (events written from 2.x until 22 Dec 2026 hold the result whole: "done: label (done (how, mm:ss in all))")
                    var whole = Regex.Match(d.Groups[2].Value, @"^done \((.*)\)$");
                    rd.End = t; rd.Result = whole.Success ? whole.Groups[1].Value : d.Groups[2].Value; rd.Lines.Add(l); rd.Steps.Add(Tuple.Create(t, "Done")); continue;
                }
                var o = Regex.Match(x, @"^([\w.+-]+): (.*)$");
                if (o.Success && byLabel.TryGetValue(o.Groups[1].Value, out var ro) && ro.Result == null)
                {
                    ro.Lines.Add(l); var body = o.Groups[2].Value;
                    var w = Regex.Match(body, @"in the world at (\d+) s \(the game holds ([\d.]+) GB of video memory(?:, its graphics card (\d+)% busy)?");
                    if (w.Success) { ro.World = w.Groups[1].Value + " s"; ro.Vram = w.Groups[2].Value + " GB"; if (w.Groups[3].Success) ro.Busy = w.Groups[3].Value + "%"; ro.Steps.Add(Tuple.Create(t, "In the world")); }
                    else if (Regex.IsMatch(body, @"^on the deck at")) ro.Steps.Add(Tuple.Create(t, "On the deck"));
                    else if (body.StartsWith("compiling")) ro.Steps.Add(Tuple.Create(t, "Compiling"));
                    continue;
                }
                lab.Add(l);
            }
            order.Reverse(); return order;
        }
        // Status, colour and reason of a run from its "done" result.
        static void Classify(EvRun r, bool newest)
        {
            var res = r.Result ?? ""; r.Kind = Regex.IsMatch(r.Label, @"-warm\d*$") ? "Warm-up" : "Timed";
            var tot = Regex.Match(res, @"(\d+:\d\d) in all"); if (tot.Success) r.Total = tot.Groups[1].Value;
            if (r.Result == null)
            {
                if (newest && r.Label == Runner.Current) { r.Status = "Running"; r.Color = AccC; return; }
                r.Status = "No end"; r.Color = BadC; r.Icon = "\uE711"; r.Reason = "No result was written: the Test Lab closed or restarted during this run."; return;
            }
            Func<string, string> cap = s => s.Length > 0 ? char.ToUpper(s[0]) + s.Substring(1) : s;
            if (res.StartsWith("skipped") || res.StartsWith("not run: skipped")) { r.Status = "Skipped"; r.Color = Txt2C; r.Icon = "\uE893"; }
            else if (res.StartsWith("not counted")) { r.Status = "Rejected"; r.Color = WarnC; r.Icon = "\uE7BA"; r.Reason = cap(res.Substring(res.IndexOf(':') + 1).Trim()); }
            else if (res == "" || res.StartsWith("external:") || res.StartsWith("stopped with") || res.StartsWith("bench route: finished:")) { r.Status = "Done"; r.Color = GoodC; r.Icon = "\uE73E"; }   // (nothing to tell: a build added or only built; timed on the deck, an older untimed run, a camera flight flown to its end)
            else { r.Status = "Failed"; r.Color = BadC; r.Icon = "\uE711"; r.Reason = cap(Regex.Replace(res, @",? \d+:\d\d in all$", "")); }
            if (r.Reason != null && FailCode.OfTest(r.Label) is { } code) r.Reason += $" ({code.Code})";
        }
        // (from WindowsChecks)
        internal static void CheckEvents()
        {
            var lab = new List<string>(); var lines = new[] { "[2026-12-22 11:00:00] started: add-a", "[2026-12-22 11:00:09] done: add-a", "[2026-12-22 11:01:00] started: b-r1", "[2026-12-22 11:01:09] done: b-r1 (not run: skipped before its game started)", "[2026-12-22 11:01:09] done: b-r1 (skipped)", "", "a line with no time" };
            var got = string.Join(" ", EventRuns(lines, lab).Select(r => { Classify(r, false); return r.Label + "=" + r.Status; })); if (got != "b-r1=Skipped add-a=Done") throw new Exception(got);
            if (lab.Count != 2 || lab[1] != "a line with no time") throw new Exception("the Lab's own lines: " + string.Join(" | ", lab));
        }
        // Build name, version and the run's numbers (results folder, then the results list).
        static void Fill(EvRun r, Dictionary<string, string> fps)
        {
            if (r.Name != null) return;
            string src = U.Key(U.Lines(Lab.R(r.Label + "-switches.txt")), "REPO"), ran = null;
            try
            {
                var rd = Report.RunDir(r.Label);   // Results\<build>\<run>: the label without its -warm / -rN end, then that end
                if (rd != null && File.Exists(System.IO.Path.Combine(rd, "run.json")))
                {
                    r.Dir = rd; var j = Json.Parse(U.Read(System.IO.Path.Combine(rd, "run.json"))); var f = Json.At(j, "frames");
                    if (Json.N(f, "fps_median") > 0) { r.Fps = Json.N(f, "fps_median").Value.ToString("0.0", U.Inv); r.Low = (Json.N(f, "fps_1pct_low") ?? 0).ToString("0.0", U.Inv); }
                    if (string.IsNullOrEmpty(src)) src = Json.S(j, "source"); if (Json.S(j, "benchmark_build") is { Length: > 0 }) ran = BuildProgram.NameOf(j);
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (r.Fps == null && fps.TryGetValue(r.Label, out var fv) && U.D(fv) > 0 && r.Status == "Done") r.Fps = fv;
            r.Named = !string.IsNullOrEmpty(src);   // (a run that ended before its game started has no build on record: its own name stands in)
            var p = U.Pretty(r.Named ? ran ?? U.BuildName(src) : r.Label); r.Name = p[0]; r.Ver = p[1];
        }

        Window eventsWin;
        void EventsWindow()
        {
            if (eventsWin != null && eventsWin.IsVisible) { eventsWin.Activate(); return; }
            var w = Framed("Events", 1180, 860, "<DockPanel><Border x:Name=\"Bar\" DockPanel.Dock=\"Top\" Background=\"#17131F\" BorderBrush=\"#2A2433\" BorderThickness=\"0,0,0,1\" Padding=\"18,10\"/>"
                + "<ScrollViewer x:Name=\"Scroll\" VerticalScrollBarVisibility=\"Auto\" Background=\"#120F18\"><StackPanel x:Name=\"List\" Margin=\"18,12,22,20\"/></ScrollViewer></DockPanel>", BuildBoxStyle());
            eventsWin = w; var bar = (Border)w.FindName("Bar"); var list = (StackPanel)w.FindName("List"); var scroll = (ScrollViewer)w.FindName("Scroll");
            var file = Lab.R("runner-events.txt");
            // the top bar: search, what to show, which build, the raw log
            var top = new DockPanel(); bar.Child = top;
            var search = new TextBox { Width = 240, Height = 30, VerticalContentAlignment = VerticalAlignment.Center, Background = Brush(BgC), Foreground = Brush(TxtC), BorderBrush = Brush(LineC), CaretBrush = Brush(TxtC), Padding = new Thickness(8, 0, 8, 0), ToolTip = "Search run names, builds and what the runner said" };
            var hint = new TextBlock { Text = "Search", Foreground = Brush(Txt3C), IsHitTestVisible = false, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var sg = new Grid(); sg.Children.Add(search); sg.Children.Add(hint); top.Children.Add(sg);
            var seg = new StackPanel { Orientation = Orientation.Horizontal }; var segBox = new Border { Style = (Style)w.FindResource("SegBox"), Child = seg, Margin = new Thickness(12, 0, 0, 0) };
            string filter = "All"; foreach (var f in new[] { "All", "Problems", "Timed", "Warm-ups" }) { var rb = new RadioButton { Content = f, GroupName = "ev", IsChecked = f == "All" }; seg.Children.Add(rb); }
            top.Children.Add(segBox);
            var buildBox = new ComboBox { Style = (Style)w.FindResource("BuildBox"), Width = 230, Height = 30, Margin = new Thickness(12, 0, 0, 0), ToolTip = "Only this build's runs" }; top.Children.Add(buildBox);
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; DockPanel.SetDock(right, Dock.Right); top.Children.Insert(0, right);
            var raw = new CheckBox { Content = "Raw log", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0), ToolTip = "The runner's own lines, as written" }; right.Children.Add(raw);
            right.Children.Add(Flat("Open file", "\uE8E5", () => Os.Desktop.OpenText(file), file));
            int shown = 120; var open = new HashSet<EvRun>(); var openLabels = new HashSet<string>(); bool labOpen = false; List<EvRun> runs = new List<EvRun>(); var lab = new List<string>(); string[] rawLines = new string[0]; bool read = false;
            var fps = new Dictionary<string, string>();
            // (a finished run's card facts are read once: the log grows every few seconds during a run, and each read made
            //  new cards whose run.json files were all read again on the window's thread)
            var filled = new Dictionary<string, EvRun>();
            Action<EvRun, Dictionary<string, string>> FillWith = (r, fp) =>
            {
                if (r.Name != null) return; var k = r.Label + "|" + r.Day + "|" + r.Start;
                lock (filled) if (r.End != null && filled.TryGetValue(k, out var o)) { r.Name = o.Name; r.Ver = o.Ver; r.Named = o.Named; r.Dir = o.Dir; r.Fps = o.Fps; r.Low = o.Low; return; }
                Fill(r, fp); if (r.End != null) lock (filled) filled[k] = r;
            };
            Action<EvRun> FillC = r => FillWith(r, fps);
            bool swapping = false;
            Action render = null;
            render = () =>
            {
                double at = scroll.VerticalOffset; list.Children.Clear();
                if (raw.IsChecked == true)
                {
                    list.Children.Add(new TextBox { Text = string.Join("\n", rawLines), IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brush("#C4BBD1"), FontFamily = MonoF, FontSize = 12, TextWrapping = TextWrapping.Wrap });
                    w.Dispatcher.BeginInvoke(new Action(() => scroll.ScrollToEnd()), DispatcherPriority.ContextIdle); return;
                }
                string q = search.Text.Trim(); string only = (buildBox.SelectedItem as RunItem)?.Name;
                var pick = runs.Where(r =>
                {
                    if (filter == "Problems" && !(r.Status == "Rejected" || r.Status == "Failed" || r.Status == "No end")) return false;
                    if (filter == "Timed" && r.Kind != "Timed") return false; if (filter == "Warm-ups" && r.Kind != "Warm-up") return false;
                    if ((only != null && only != "All builds") || q != "") FillC(r);
                    if (only != null && only != "All builds" && r.Name != only) return false;
                    return q == "" || r.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (r.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || r.Lines.Any(l => l.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                }).ToList();
                // the lines that belong to no run (queue, packs, Play, maintenance), folded
                if (filter == "All" && q == "" && lab.Count > 0)
                {
                    var lh = new DockPanel { Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(2, 0, 0, 10) };
                    lh.Children.Add(new TextBlock { Text = labOpen ? "\uE70D" : "\uE76C", FontFamily = Mdl2, FontSize = 10, Foreground = Brush(Txt3C), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                    lh.Children.Add(Tx($"Lab: {lab.Count} lines about the queue, packs, Play and upkeep", 12.5, Txt2C));
                    lh.MouseLeftButtonUp += (s, e) => { labOpen = !labOpen; render(); }; list.Children.Add(lh);
                    if (labOpen) list.Children.Add(new Border { Background = Brush(BgC), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 12), Child = new TextBox { Text = string.Join("\n", lab.Skip(Math.Max(0, lab.Count - 80)).Reverse()), IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brush("#C4BBD1"), FontFamily = MonoF, FontSize = 11.5, TextWrapping = TextWrapping.Wrap } });
                }
                if (pick.Count == 0) list.Children.Add(Tx(!read ? "Reading the events..." : runs.Count == 0 ? "No runs yet. Benchmarked runs show here as they go." : "No runs match.", 13, Txt2C));
                string day = null;
                foreach (var r in pick.Take(shown))
                {
                    // (a heading per day, as Recent tests has: the cards themselves tell only the time)
                    var d = Day(DateTime.TryParse(r.Day, U.Inv, System.Globalization.DateTimeStyles.None, out var on) ? on : DateTime.MinValue);
                    if (d != day) { var c = Caps(d); c.Margin = new Thickness(2, day == null ? 0 : 14, 0, 8); day = d; list.Children.Add(c); }
                    FillC(r); list.Children.Add(EventCard(r, openLabels, render));
                }
                if (pick.Count > shown) { var more = Flat($"Show {Math.Min(120, pick.Count - shown)} older runs", null, () => { shown += 120; render(); }); more.HorizontalAlignment = HorizontalAlignment.Left; more.Margin = new Thickness(0, 8, 0, 0); list.Children.Add(more); }
                if (at > 0) w.Dispatcher.BeginInvoke(new Action(() => scroll.ScrollToVerticalOffset(at)), DispatcherPriority.ContextIdle);
            };
            // (the log is read and its runs' facts gathered in the background, only the lines new since the last look: it grows every few
            //  seconds during a run. log and lines are used by that read alone.)
            var log = new GrowingFile(file); var lines = new List<string>(); bool first = true;
            Action reload = () => Reads.Ask("the events", () =>
            {
                var more = log.Read(out var fresh); if (more.Count == 0 && !fresh && !first) return null;
                if (fresh) lines.Clear(); lines.AddRange(more); first = false;
                var labN = new List<string>(); var fpsN = new Dictionary<string, string>();
                var runsN = EventRuns(lines.ToArray(), labN); for (int i = 0; i < runsN.Count; i++) Classify(runsN[i], i == 0);
                foreach (var l in U.Lines(Lab.R("summary.csv")).Skip(1)) { var c = l.Split(','); if (c.Length > 3) fpsN[c[0]] = c[3]; }
                var namesN = runsN.Take(400).Where(r => { FillWith(r, fpsN); return r.Named; }).Select(r => r.Name).Distinct().OrderBy(n => n).ToList();
                return Tuple.Create(runsN, labN, fpsN, namesN, lines.Skip(Math.Max(0, lines.Count - 600)).ToArray());
            }, now =>
            {
                if (now == null || !ReferenceEquals(eventsWin, w)) return;
                runs = now.Item1; lab = now.Item2; fps = now.Item3; rawLines = now.Item5; read = true;
                var names = new[] { "All builds" }.Concat(now.Item4).Select(n => new RunItem { Name = n }).ToList();
                var keep = (buildBox.SelectedItem as RunItem)?.Name; swapping = true; buildBox.ItemsSource = names; buildBox.SelectedItem = names.FirstOrDefault(n => n.Name == keep) ?? names[0]; swapping = false; render();
                // (the facts of the runs further down too, for a search, which looks through all of them)
                var older = now.Item1.Skip(400).Where(r => r.End != null).Select(r => r.Copy()).ToList(); if (older.Count > 0) Reads.Ask("the events' older runs", () => { foreach (var r in older) FillWith(r, now.Item3); return true; }, _ => { });
            });
            foreach (RadioButton rb in seg.Children) rb.Checked += (s, e) => { filter = (string)((RadioButton)s).Content; shown = 120; render(); };
            search.TextChanged += (s, e) => { hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Collapsed; shown = 120; render(); };
            buildBox.SelectionChanged += (s, e) => { if (read && !swapping) render(); };   // (not while the list itself is swapped: render() follows)
            raw.Checked += (s, e) => render(); raw.Unchecked += (s, e) => render();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; timer.Tick += (s, e) => StandstillWatch.While("the events' list", reload); w.Closed += (s, e) => { timer.Stop(); if (ReferenceEquals(eventsWin, w)) eventsWin = null; };
            reload(); timer.Start(); w.Show();
        }
        UIElement EventCard(EvRun r, HashSet<string> openLabels, Action render)
        {
            bool isOpen = openLabels.Contains(r.Label + r.Day + r.Start);
            var g = new Grid(); foreach (var cw in new[] { 116.0, -1, -2, 120, 28 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = cw == -1 ? new GridLength(1, GridUnitType.Star) : cw == -2 ? GridLength.Auto : new GridLength(cw) });
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(Pill(r.Status, r.Color, r.Icon, r.Status == "Running"));
            var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 16, 0) };
            var nm = new StackPanel { Orientation = Orientation.Horizontal };
            var n1 = Tx(r.Name, 15, TxtC, FontWeights.SemiBold); n1.FontFamily = DisplayF; nm.Children.Add(n1);
            if (!string.IsNullOrEmpty(r.Ver)) nm.Children.Add(new TextBlock { Text = r.Ver, FontSize = 13, Foreground = Brush(Txt2C), Margin = new Thickness(7, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            if (r.Kind == "Warm-up") nm.Children.Add(new Border { Margin = new Thickness(10, 1, 0, 0), Child = Chip("Warm-up", ColC, Tint(ColC, 0x22).ToString()) });
            who.Children.Add(nm); var lb = Tx(r.Label, 11.5, Txt3C); lb.FontFamily = MonoF; lb.Margin = new Thickness(0, 2, 0, 0); who.Children.Add(lb);
            Grid.SetColumn(who, 1); g.Children.Add(who);
            var nums = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // fixed widths, so the numbers line up from card to card; a missing one keeps its place
            Action<string, string, double, double, string, string> stat = (v, l, wd, size, col, tip) => { var st = v == null ? new StackPanel() : Stat(v, l, size, col, tip); st.Width = wd; st.Margin = new Thickness(0); nums.Children.Add(st); };
            stat(r.Fps, "median fps", 76, 17, r.Kind == "Warm-up" ? Txt2C : AccC, r.Kind == "Warm-up" ? "A warm-up is never counted" : "Median fps of the timed seconds");
            stat(r.Low, "1% low", 72, 15, TxtC, null);
            stat(r.World, "to the world", 108, 15, TxtC, "Seconds from the game's start until the world was loaded");
            stat(r.Vram, "video memory", 112, 15, TxtC, "The game's own video memory when the world was loaded");
            stat(r.Busy, "card busy", 84, 15, TxtC, "The graphics card's 3D engine when the world was loaded");
            Grid.SetColumn(nums, 2); g.Children.Add(nums);
            var when = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            var span = Num(r.Start.Substring(0, 5) + (r.End != null ? " – " + r.End.Substring(0, 5) : ""), 12.5, Txt2C); span.ToolTip = r.Start + (r.End != null ? " to " + r.End : ""); when.Children.Add(span); if (r.Total != null) when.Children.Add(Num(r.Total + " in all", 11.5, Txt3C));
            Grid.SetColumn(when, 3); g.Children.Add(when);
            var chev = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = isOpen ? "Hide its lines" : "Show its steps and lines", Child = new TextBlock { Text = isOpen ? "\uE70E" : "\uE70D", FontFamily = Mdl2, FontSize = 11, Foreground = Brush(Txt2C), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            chev.MouseLeftButtonUp += (s, e) => { e.Handled = true; if (!openLabels.Remove(r.Label + r.Day + r.Start)) openLabels.Add(r.Label + r.Day + r.Start); render(); };
            Grid.SetColumn(chev, 4); g.Children.Add(chev);
            var below = new StackPanel { Margin = new Thickness(120, 0, 0, 0) }; Grid.SetRow(below, 1); Grid.SetColumnSpan(below, 5); g.Children.Add(below);
            if (r.Reason != null) { var rs = Tx(r.Reason, 12.5, r.Color); rs.TextWrapping = TextWrapping.Wrap; rs.TextTrimming = TextTrimming.None; rs.Margin = new Thickness(0, 8, 0, 0); below.Children.Add(rs); }
            if (isOpen)
            {
                var steps = new WrapPanel { Margin = new Thickness(0, 10, 0, 6) };
                foreach (var st in r.Steps) { var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 2) }; sp.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = Brush(st.Item2 == "Done" ? r.Color : AccC), Margin = new Thickness(0, 0, 6, 0) }); sp.Children.Add(Tx(st.Item2, 12, TxtC)); var tm = Tx(" " + st.Item1, 12, Txt3C); Typography.SetNumeralAlignment(tm, FontNumeralAlignment.Tabular); sp.Children.Add(tm); steps.Children.Add(sp); }
                below.Children.Add(steps);
                below.Children.Add(new Border { Background = Brush(BgC), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Child = new TextBox { Text = string.Join("\n", r.Lines), IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brush("#C4BBD1"), FontFamily = MonoF, FontSize = 11.5, TextWrapping = TextWrapping.Wrap } });
                if (r.Dir != null) { var ab = Flat("Open its analysis", "\uE9D9", () => ShowAnalysis(Report.BuildName(r.Label), Report.RunName(r.Label))); ab.HorizontalAlignment = HorizontalAlignment.Left; ab.Margin = new Thickness(0, 8, 0, 0); below.Children.Add(ab); }
            }
            var card = new Border { Background = Brush(SurfC), BorderBrush = Brush(r.Status == "Running" ? "#5A4330" : LineC), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 10, 10), Margin = new Thickness(0, 0, 0, 6), Child = g };
            if (r.Dir != null) { card.Cursor = Cursors.Hand; card.ToolTip = "Open its analysis"; card.MouseLeftButtonUp += (s, e) => { if (Up<TextBox>(e.OriginalSource as DependencyObject) == null && !e.Handled) ShowAnalysis(Report.BuildName(r.Label), Report.RunName(r.Label)); }; }
            card.MouseEnter += (s, e) => card.Background = Brush(RaisedC); card.MouseLeave += (s, e) => card.Background = Brush(SurfC);
            return card;
        }

        // ---------------- This PC ----------------
        Window pcWin;
        void ThisPcWindow()
        {
            if (pcWin != null && pcWin.IsVisible) { pcWin.Activate(); return; }
            var w = Framed("This PC", 1180, 820, "<DockPanel><ScrollViewer VerticalScrollBarVisibility=\"Auto\" Background=\"#120F18\"><StackPanel x:Name=\"List\" Margin=\"20,14,22,20\"/></ScrollViewer></DockPanel>");
            pcWin = w; w.Closed += (s, e) => { if (ReferenceEquals(pcWin, w)) pcWin = null; }; var list = (StackPanel)w.FindName("List");
            list.Children.Add(Tx("Reading this PC's details...", 13, Txt2C));
            System.Threading.Tasks.Task.Run(() =>
            {
                Dictionary<string, object> h = null, wf = null; List<Tuple<string, double, string>> gpus = null;
                try { h = Os.Pc.Hardware(); wf = Os.Pc.SystemFacts(); gpus = Os.Pc.Gpus().Select(x => Tuple.Create(x.Item1, x.Item2, x.Item3)).ToList(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                w.Dispatcher.BeginInvoke(new Action(() => FillPc(w, list, h ?? new Dictionary<string, object>(), wf ?? new Dictionary<string, object>(), gpus ?? new List<Tuple<string, double, string>>())));
            });
            w.Show();
        }
        void FillPc(Window w, StackPanel list, Dictionary<string, object> h, Dictionary<string, object> wf, List<Tuple<string, double, string>> gpus)
        {
            list.Children.Clear(); var text = new StringBuilder();
            Func<string, string> H = k => h.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, U.Inv) : "";
            Func<string, string> W = k => wf.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, U.Inv) : "";
            string With(string text, params string[] known) => known.All(k => k != "") ? text : "";   // (a sentence with a gap in it is left out)
            // a card: title and rows of label, value; a row's colour and tooltip say when a value can lower the numbers
            Func<string, string, List<string[]>, UIElement> card = (title, icon, rows) =>
            {
                text.AppendLine(title); var sp = new StackPanel();
                var hd = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
                hd.Children.Add(new TextBlock { Text = icon, FontFamily = Mdl2, FontSize = 14, Foreground = Brush(AccC), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                var t = Tx(title, 16, TxtC, FontWeights.SemiBold); t.FontFamily = DisplayF; hd.Children.Add(t); sp.Children.Add(hd);
                var known = rows.Where(r => !string.IsNullOrWhiteSpace(r[r.Length == 1 ? 0 : 1])).ToList(); if (rows.Count > 0 && known.Count == 0) known.Add(new[] { "Not known on this PC" });
                foreach (var r in known)   // (what the system didn't tell has no row)
                {
                    if (r.Length == 1) { var sub = Tx(r[0], 13.5, TxtC, FontWeights.SemiBold); sub.Margin = new Thickness(0, 6, 0, 2); sub.TextWrapping = TextWrapping.Wrap; sub.TextTrimming = TextTrimming.None; sp.Children.Add(sub); text.AppendLine("  " + r[0]); continue; }
                    var g = new Grid { Margin = new Thickness(0, 3, 0, 3) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                    g.Children.Add(Tx(r[0], 12.5, Txt3C)); var v = Tx(r[1], 13, r.Length > 2 && r[2] != null ? r[2] : TxtC); v.TextWrapping = TextWrapping.Wrap; v.TextTrimming = TextTrimming.None; Grid.SetColumn(v, 1); g.Children.Add(v);
                    if (r.Length > 3) g.ToolTip = r[3]; sp.Children.Add(g); text.AppendLine($"  {r[0]}: {r[1]}");
                }
                text.AppendLine(); return new Border { Background = Brush(SurfC), BorderBrush = Brush(LineC), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 10, 10), Child = sp };
            };
            var head = new DockPanel { Margin = new Thickness(0, 0, 10, 14) };
            var copy = Flat("Copy all", "\uE8C8", () => { try { Clipboard.SetText(BugReport.ForSharing(text.ToString())); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }, "Everything on this page as plain text, to paste in a message", true); DockPanel.SetDock(copy, Dock.Right); head.Children.Add(copy);
            var ht = Tx(string.Join(", ", new[] { H("cpu"), H("gpu") != "" ? H("gpu") : gpus.Count > 0 ? gpus[0].Item1 : "", With(H("ram_gb") + " GB", H("ram_gb")) }.Where(x => x != "")), 13.5, Txt2C); head.Children.Add(ht); list.Children.Add(head);
            // What this system sets that can change a game's speed: its page file, or swap, and its own card.
            List<string[]> PagingRows() => Os.Name == "Linux"
                ? new List<string[]> { new[] { "Swap space", With(W("swap_gb") + " GB", W("swap_gb")), U.D(W("swap_gb")) == 0 ? WarnC : TxtC, "Where Linux puts memory when the RAM is full. None: a program is closed when it runs out" }, new[] { "Swap now", With(W("swap_used_gb") + " GB used", W("swap_used_gb")) } }
                : new List<string[]> { new[] { "Page file", string.Join(", ", W("page_file_setting").Split(';').Select(x => Regex.Match(x.Trim(), @"^(\w):\\\S+ (\d+) (\d+)$")).Where(m => m.Success).Select(m => m.Groups[1].Value.ToUpper() + ": " + (m.Groups[3].Value == "0" ? "Windows decides" : $"{U.D(m.Groups[2].Value) / 1024:0}-{U.D(m.Groups[3].Value) / 1024:0} GB"))), null, "Where the page file is and its size; it limits how much memory games can commit. " + W("page_file_setting") }, new[] { "Page file now", With($"{W("page_file_size_mb")} MB, at most {W("page_file_peak_use_mb")} MB used", W("page_file_size_mb"), W("page_file_peak_use_mb")) } };
            UIElement SystemCard()
            {
                if (Os.Name == "Linux")
                {
                    string power = W("power_plan"), pref = W("cpu_energy_preference");
                    return card("Linux", "\uE7F8", new List<string[]> { new[] { W("system") }, new[] { "Kernel", W("kernel") }, new[] { "Desktop", W("desktop") }, new[] { "GameMode", W("game_mode"), TxtC, "Feral's GameMode: gives a game the CPU's full clock while it runs" },
                        new[] { "Power profile", power, power.StartsWith("Performance", StringComparison.OrdinalIgnoreCase) ? TxtC : WarnC, "Balanced or a battery profile can hold the CPU clock back" },
                        new[] { "CPU governor", W("cpu_governor") + (pref != "" ? ", " + pref.Replace('_', ' ') : ""), TxtC, "How fast the CPU raises its clock, and what the system asks it to favour" }, new[] { "Huge pages", W("huge_pages"), TxtC, "Bigger pieces of memory for programs with much of it: madvise = only those that ask" },
                        new[] { "CPU guards", W("cpu_mitigations"), TxtC, "The kernel's guards against Spectre and its kin (Linux' nearest to Windows' virtualization security): on costs a few percent of CPU, and is the safe choice" } });
                }
                string hags = W("hardware_accelerated_gpu_scheduling"), plan = W("power_plan"), vbs = W("virtualization_based_security"), gm = W("game_mode");
                return card("Windows", "\uE7F8", new List<string[]> { new[] { H("windows") }, new[] { "Build", W("windows_build") }, new[] { "Game Mode", gm, gm.StartsWith("off") ? WarnC : TxtC, "Off lets background work take CPU time during a run" },
                    new[] { "GPU scheduling", hags, hags == "on" ? TxtC : WarnC, "Hardware-accelerated GPU scheduling: needed for DLSS frame generation; changes frame pacing" }, new[] { "Power plan", plan, plan == "Balanced" || plan == "Power saver" ? WarnC : TxtC, "Balanced or Power saver can hold the CPU clock back" },
                    new[] { "Virtualization security", vbs, vbs == "on" ? WarnC : TxtC, "On costs a few percent of CPU" } });
            }
            var grid = new UniformGrid { Columns = w.Width >= 1100 ? 3 : 2 }; list.Children.Add(grid);
            grid.Children.Add(card("Processor", "\uE950", new List<string[]> { new[] { H("cpu") }, new[] { "Cores, threads", With($"{H("cpu_cores")} cores, {H("cpu_threads")} threads", H("cpu_cores"), H("cpu_threads")) }, new[] { "Base clock", With(H("cpu_max_mhz") + " MHz", H("cpu_max_mhz")) }, new[] { "Motherboard", H("motherboard") } }));
            var gr = new List<string[]>(); int gameCard = Math.Max(0, gpus.FindIndex(x => x.Item1 == H("gpu")));
            for (int i = 0; i < gpus.Count; i++) { gr.Add(new[] { gpus[i].Item1 }); if (gpus[i].Item2 > 0) gr.Add(new[] { "Video memory", gpus[i].Item2.ToString("0", U.Inv) + " GB" }); gr.Add(new[] { "Driver", gpus[i].Item3 }); gr.Add(i == gameCard ? new[] { "Used by the game", "Yes", GoodC, "The card the last game ran on, or the one with the most video memory" } : new[] { "Used by the game", "No", Txt2C, "A second card: not used by the game, but it can take a PCIe lane or the display" }); }
            if (gpus.Count == 0) gr.Add(new[] { H("gpu") });
            grid.Children.Add(card("Graphics", "\uE7F4", gr));
            double ram = U.D(H("ram_gb")), free = U.D(W("ram_free_now_gb"));
            grid.Children.Add(card("Memory", "\uE964", new List<string[]> { new[] { With($"{H("ram_gb")} GB RAM", H("ram_gb")) }, new[] { "Sticks, speed", With($"{H("ram_sticks")} sticks at {H("ram_mts")} MT/s", H("ram_sticks"), H("ram_mts")) }, new[] { "Free now", With(free.ToString("0.0", U.Inv) + " GB", W("ram_free_now_gb")), free < 4 ? WarnC : TxtC, "Under 4 GB free: the game pages to disk; close other programs before a run" },
                new[] { "Committed now", With($"{W("committed_now_gb")} of {W("commit_limit_gb")} GB", W("committed_now_gb"), W("commit_limit_gb")) } }.Concat(PagingRows()).ToList()));
            grid.Children.Add(SystemCard());
            grid.Children.Add(card("Display", "\uE7F4", new List<string[]> { new[] { H("display").Replace("x", "×") }, new[] { "Driven by", H("display_gpu") != "" ? H("display_gpu") : gpus.Count > 0 ? gpus[0].Item1 : H("gpu") } }.Concat(H("desktop_gpu") == "" ? new string[0][] : new[] { new[] { "Desktop drawn by", H("desktop_gpu"), H("desktop_gpu") == H("gpu") ? TxtC : WarnC, "The card that puts all windows on the screen. When it is not the game's card, every picture is copied across: fewer reach the screen at high fps, each a few ms later" } }).ToList()));
            // disks: the drives the Test Lab's folders are on
            var folders = new[] { Tuple.Create("Game", Lab.GameDir), Tuple.Create("Test Lab", Lab.Root), Tuple.Create("Builds", Lab.Builds), Tuple.Create("Results", Lab.Export), Tuple.Create("Shader caches", Lab.Cache), Tuple.Create("Tools", Lab.Tools) }.Where(f => !string.IsNullOrEmpty(f.Item2)).ToList();
            var dsp = new StackPanel(); var drives = folders.Select(f => Paths.Drive(f.Item2)).Concat(new[] { Os.Name == "Linux" ? "/" : Paths.Drive(Environment.SystemDirectory) }).Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var drows = new List<string[]>(); if (!string.IsNullOrEmpty(H("game_drive"))) drows.Add(new[] { "Game drive", H("game_drive") });
            var dcard = (Border)card("Disks", "\uEDA2", drows); var dstack = (StackPanel)dcard.Child;
            foreach (var d in drives)
            {
                try
                {
                    var di = new DriveInfo(d); if (!di.IsReady) continue; double tot = di.TotalSize / 1e9, fr = di.AvailableFreeSpace / 1e9; string col = fr < 50 ? BadC : fr < 150 ? WarnC : GoodC;
                    var row = new Grid { Margin = new Thickness(0, 8, 0, 0), ToolTip = "Under 50 GB free: builds, shader caches and the " + Words.PageFile + " can run out of room" }; row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(drives.Max(x => x.Length) > 3 ? 110 : 40) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.Children.Add(Tx(d.TrimEnd('\\'), 13, TxtC, FontWeights.SemiBold));
                    var track = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }; track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.01, tot - fr), GridUnitType.Star) }); track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.01, fr), GridUnitType.Star) });
                    track.Children.Add(new Border { Background = Brush(col), CornerRadius = new CornerRadius(3, 0, 0, 3) }); var rest = new Border { Background = Brush(RaisedC), CornerRadius = new CornerRadius(0, 3, 3, 0) }; Grid.SetColumn(rest, 1); track.Children.Add(rest);
                    Grid.SetColumn(track, 1); row.Children.Add(track); var lab2 = Tx($"{fr:0} GB free of {tot:0}", 12.5, Txt2C); Grid.SetColumn(lab2, 2); row.Children.Add(lab2); dstack.Children.Add(row);
                    text.AppendLine($"  {d}: {fr:0} GB free of {tot:0} GB");
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            // raw recordings (WPR, AMD's profiler, crash dumps; PIX and Tracy files of older runs) and their limit: the oldest go first when a new one needs room
            try
            {
                double used = Captures.Used() / 1e9; int cap = Captures.BudgetGb;
                var rrow = Tx($"Recordings: {used:0.0} of {cap} GB allowed", 12.5, used > cap * 0.9 ? WarnC : Txt2C); rrow.Margin = new Thickness(0, 12, 0, 0);
                rrow.ToolTip = (Os.Name == "Linux" ? "Raw recordings (captures, crash dumps)" : "Raw recordings (Windows' recorder, AMD's profiler, crash dumps)") + ". The oldest are deleted when a new one needs room. Change the limit with the CaptureBudgetGB setting.";
                dstack.Children.Add(rrow); text.AppendLine($"  recordings: {used:0.0} of {cap} GB allowed");
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            grid.Children.Add(dcard);
            // folders: open or copy each
            var fl = new StackPanel(); text.AppendLine("Folders");
            var fh = Tx("Folders", 16, TxtC, FontWeights.SemiBold); fh.FontFamily = DisplayF; fh.Margin = new Thickness(0, 0, 0, 8); fl.Children.Add(fh);
            foreach (var f in folders)
            {
                var g = new Grid { Margin = new Thickness(0, 2, 0, 2) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(Tx(f.Item1, 13, TxtC)); var p = Tx(f.Item2, 12, Txt2C); p.FontFamily = MonoF; p.ToolTip = f.Item2; Grid.SetColumn(p, 1); g.Children.Add(p);
                var bs = new StackPanel { Orientation = Orientation.Horizontal }; var path = f.Item2;
                bs.Children.Add(Flat("Open", "\uE838", () => Os.Desktop.OpenFolder(path), "Open in " + Words.FolderWindow)); bs.Children.Add(Flat("", "\uE8C8", () => { try { Clipboard.SetText(path); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }, "Copy the path"));
                Grid.SetColumn(bs, 2); g.Children.Add(bs); fl.Children.Add(g); text.AppendLine($"  {f.Item1}: {f.Item2}");
            }
            list.Children.Add(new Border { Background = Brush(SurfC), BorderBrush = Brush(LineC), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 14, 16, 12), Margin = new Thickness(0, 0, 10, 0), Child = fl });
        }
    }
}
