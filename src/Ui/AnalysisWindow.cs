// The Analysis window (advanced mode): every chart and breakdown of one run, from Analysis.Write, in the Test
// Lab's own window style, grouped by category (left column). The same content is analysis.md / analysis.json
// in the run's folder and the get_analysis tool, for AI agents.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ltl
{
    public partial class MainUi
    {
        public static bool AdvancedMode => Lab.Get("Advanced", "0") == "1";
        class RunItem { public string Name { get; set; } public override string ToString() => Name; }

        // "done (external: timed by PresentMon for 20 s from the deck (95 s), 01:56 in all)" -> "Timed for 20 s by PresentMon, from the deck (95 s) · 01:56 in all"
        static string NiceResult(string r, string label = null)
        {
            r = (r ?? "").Trim();
            // An older run whose folder was written while it still ran holds a progress line; its end is in the results list.
            if (System.Text.RegularExpressions.Regex.IsMatch(r, @"\(\d+%, \d\d:\d\d\)$") && label != null) { var line = U.Lines(Lab.R("summary.csv")).LastOrDefault(l => l.StartsWith(label + ",")); if (line != null) { var c = line.Split(','); if (c.Length >= 12) r = string.Join(",", c.Skip(11)).Trim(); } }
            var m = System.Text.RegularExpressions.Regex.Match(r, @"^done \((.*), (\d\d:\d\d) in all\)$"); if (m.Success) r = m.Groups[1].Value;
            r = r.Replace("external: ", "").Replace("timed by PresentMon for", "timed for").Replace(" s from", " s by PresentMon, from"); if (m.Success) r += " · " + m.Groups[2].Value + " in all";
            return r.Length > 0 && char.IsLower(r[0]) ? char.ToUpper(r[0]) + r.Substring(1) : r;
        }
        static string Between(string s, string from, string to) { int i = s.IndexOf(from, StringComparison.Ordinal); if (i < 0) return ""; int j = s.IndexOf(to, i, StringComparison.Ordinal); return j < 0 ? "" : s.Substring(i, j - i); }

        // The viewer of a capture kind (pix: WinPix.exe, wpr: wpa.exe), or null when it is not on this PC.
        public static string CaptureViewer(string kind) => kind == "pix" ? Tools.WinPix() : kind == "wpr" ? Tools.Wpa() : kind == "tracy" ? Tracy.Viewer() : null;
        // Opens a capture file in its viewer: "opened ..." or why not.
        public static string OpenFile(string kind, string file)
        {
            if (!File.Exists(file)) return "The capture file is not there any more (" + file + ").";
            var v = CaptureViewer(kind);
            if (v == null) return (kind == "pix" ? "PIX on Windows" : kind == "wpr" ? "Windows Performance Analyzer" : "The Tracy profiler") + " is not on this PC.";
            // (WPA: -i <trace>, as Microsoft's answers show; PIX takes the file as its argument)
            U.Open(v, (kind == "wpr" ? "-i " : "") + U.Quote(file)); return "opened " + file;
        }
        // A run's capture (agents' show_to_user): pix (.wpix), wpr (-wpr.etl).
        public static string OpenCapture(string kind, string label)
        {
            var f = Lab.R(label + (kind == "pix" ? ".wpix" : "-wpr.etl"));
            if (!File.Exists(f)) return $"No {(kind == "pix" ? "PIX capture" : "WPR trace")} for {label}.";
            return OpenFile(kind, f);
        }

        // build: a results folder name (Results\<build>). run: one of its runs, or null for the newest. category: opened on it.
        Window analysisWin;   // one Analysis window: opening another replaces it
        void ShowAnalysis(string build, string run = null, string category = null, Action<string> fail = null)
        {
            var bdir = Path.Combine(Lab.Export, build);
            if (!Directory.Exists(bdir)) { if (fail != null) fail($"no results folder {build}"); else Msg(U.Lines(Lab.R("summary.csv")).Any(l => l.StartsWith(build + "-")) ? "This setup's runs are older than the Analysis window: they have no results folder to analyse. Benchmark it again (right-click > Benchmark again) to get one." : "This setup has no results folder yet: benchmark it first.", "Analysis"); return; }
            var runs = Directory.GetDirectories(bdir).Where(d => File.Exists(Path.Combine(d, "run.json"))).OrderByDescending(d => File.GetLastWriteTime(Path.Combine(d, "run.json"))).Select(d => new RunItem { Name = Path.GetFileName(d) }).ToList();
            if (runs.Count == 0) { if (fail != null) fail($"no runs in {build}"); else Msg("This setup has no runs yet.", "Analysis"); return; }
            // The dialog's frame (title bar, colours, buttons) with the main window's scroll bars, cards and drop-down.
            var main = Res("MainWindow.xaml");
            var extra = Between(main, "<Style TargetType=\"ScrollBar\">", "<Style x:Key=\"H\"") + Between(main, "<Style x:Key=\"BuildBox\"", "<Style x:Key=\"Seg\"").Replace("Text=\"BUILD\"", "Text=\"\"")
                + "<Style x:Key=\"Nav\" TargetType=\"RadioButton\"><Setter Property=\"Foreground\" Value=\"#ADA4BC\"/><Setter Property=\"Cursor\" Value=\"Hand\"/><Setter Property=\"FontSize\" Value=\"14\"/><Setter Property=\"Margin\" Value=\"0,1\"/>"
                + "<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"RadioButton\"><Border x:Name=\"s\" Background=\"Transparent\" CornerRadius=\"7\" Padding=\"12,7\"><ContentPresenter/></Border>"
                + "<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"s\" Property=\"Background\" Value=\"#241E2E\"/></Trigger><Trigger Property=\"IsChecked\" Value=\"True\"><Setter TargetName=\"s\" Property=\"Background\" Value=\"#2A2238\"/><Setter Property=\"Foreground\" Value=\"#FFA45C\"/><Setter Property=\"FontWeight\" Value=\"SemiBold\"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";
            var body = "<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"228\"/><ColumnDefinition/></Grid.ColumnDefinitions>"
                + "<Border Grid.Column=\"0\" Background=\"#17131F\" BorderBrush=\"#2A2433\" BorderThickness=\"0,0,1,0\"><DockPanel Margin=\"12,14,12,12\">"
                + "<StackPanel DockPanel.Dock=\"Top\"><TextBlock Style=\"{StaticResource Lbl}\" Text=\"RUN\" Margin=\"4,0,0,6\"/><ComboBox x:Name=\"Pick\" Style=\"{StaticResource BuildBox}\" Height=\"32\"/><TextBlock Style=\"{StaticResource Lbl}\" Text=\"CATEGORY\" Margin=\"4,18,0,6\"/></StackPanel>"
                + "<StackPanel DockPanel.Dock=\"Bottom\"><Button x:Name=\"BTracy\" Content=\"Open in the Tracy profiler\" Style=\"{StaticResource Btn}\" Margin=\"0,4\"/>"
                + "<Button x:Name=\"BPix\" Content=\"Open in PIX\" Style=\"{StaticResource Btn}\" Margin=\"0,4\" Visibility=\"Collapsed\"/><Button x:Name=\"BWpa\" Content=\"Open in Windows Performance Analyzer\" Style=\"{StaticResource Btn}\" Margin=\"0,4\" Visibility=\"Collapsed\"/>"
                + "<Button x:Name=\"BFolder\" Content=\"Open the run's folder\" Style=\"{StaticResource Btn}\" Margin=\"0,4\"/><Button x:Name=\"BText\" Content=\"Open as text\" Style=\"{StaticResource Btn}\" Margin=\"0,4\"/></StackPanel>"
                + "<ScrollViewer VerticalScrollBarVisibility=\"Auto\"><StackPanel x:Name=\"Nav\"/></ScrollViewer></DockPanel></Border>"
                + "<ScrollViewer Grid.Column=\"1\" x:Name=\"Scroll\" VerticalScrollBarVisibility=\"Auto\" HorizontalScrollBarVisibility=\"Disabled\" Background=\"#120F18\"><StackPanel x:Name=\"Body\" Margin=\"22,16,26,24\"/></ScrollViewer></Grid>";
            var xaml = Res("Dialog.xaml").Replace("{TITLE}", SecurityElement.Escape("Analysis · " + build))
                .Replace("Width=\"640\" SizeToContent=\"Height\"", "Width=\"1372\" Height=\"920\" MinWidth=\"900\" MinHeight=\"560\"").Replace("ResizeMode=\"NoResize\"", "ResizeMode=\"CanResize\"").Replace("ResizeBorderThickness=\"0\"", "ResizeBorderThickness=\"6\"").Replace("ShowInTaskbar=\"False\"", "ShowInTaskbar=\"True\"")
                .Replace("</Window.Resources>", extra + "</Window.Resources>");
            int b0 = xaml.IndexOf("<StackPanel Margin=\"20,16,20,18\">", StringComparison.Ordinal), b1 = xaml.LastIndexOf("</StackPanel>", StringComparison.Ordinal);
            xaml = xaml.Substring(0, b0) + body + xaml.Substring(b1 + "</StackPanel>".Length);
            try { analysisWin?.Close(); } catch { } var w = (Window)XamlReader.Parse(xaml); analysisWin = w; w.Owner = win; w.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); var display = new FontFamily("Segoe UI Variable Display, Segoe UI"); try { w.Icon = win.Icon; } catch { }
            ((Button)w.FindName("DlgClose")).Click += (s, e) => w.Close();
            w.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) w.Close(); };
            var pick = (ComboBox)w.FindName("Pick"); var nav = (StackPanel)w.FindName("Nav"); var bodyP = (StackPanel)w.FindName("Body"); var scroll = (ScrollViewer)w.FindName("Scroll");
            var bTracy = (Button)w.FindName("BTracy"); var bPix = (Button)w.FindName("BPix"); var bWpa = (Button)w.FindName("BWpa"); var bFolder = (Button)w.FindName("BFolder"); var bText = (Button)w.FindName("BText");
            pick.ItemsSource = runs;
            Func<string> dirNow = () => Path.Combine(bdir, (pick.SelectedItem as RunItem ?? runs[0]).Name);
            Func<string> capture = () => { var l = U.Read(Path.Combine(dirNow(), "tracy-capture-location.txt")).Trim(); return l.StartsWith("Tracy capture: ") ? l.Substring(15).Trim() : ""; };
            List<Analysis.Part> parts = new List<Analysis.Part>(); string cat = category ?? "Summary";
            Action show = () =>
            {
                bodyP.Children.Clear(); var dir = dirNow();
                object run = null; try { run = Json.Parse(U.Read(Path.Combine(dir, "run.json"))); } catch { }
                bodyP.Children.Add(new TextBlock { Text = $"{build} · {Path.GetFileName(dir)} · {cat}", Foreground = Brush("#EEE8F2"), FontSize = 24, FontWeight = FontWeights.SemiBold, FontFamily = display });
                bodyP.Children.Add(new TextBlock { Text = NiceResult(Json.S(run, "result"), Json.S(run, "label")) + (string.IsNullOrEmpty(Json.S(run, "reached")) ? "" : $"\nGot as far as: {Json.S(run, "reached")}") + (string.IsNullOrEmpty(Json.S(run, "memory")) ? "" : $"\nMemory: {Json.S(run, "memory")}"), Foreground = Brush("#ADA4BC"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10), LineHeight = 19 });
                foreach (var p in parts.Where(x => x.Category == cat))
                {
                    var card = new Border { Background = Brush("#1A1623"), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(0, 6, 0, 6), BorderBrush = Brush("#2A2433"), BorderThickness = new Thickness(1) };
                    var sp = new StackPanel(); card.Child = sp; bodyP.Children.Add(card);
                    sp.Children.Add(new TextBlock { Text = p.Title, Foreground = Brush("#FFA45C"), FontSize = 17, FontWeight = FontWeights.SemiBold, FontFamily = display, Margin = new Thickness(0, 0, 0, 6) });
                    if (p.Text != "") sp.Children.Add(new TextBlock { Text = p.Text, Foreground = Brush("#EEE8F2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), LineHeight = 22, FontSize = 14.5, MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left });
                    UIElement chartEl = null; if (p.Spec != null) { try { chartEl = ChartView.Make(p.Spec); sp.Children.Add(chartEl); } catch { p.Spec = null; } }
                    if (p.Chart != null && p.Spec == null)
                    {
                        try
                        {
                            var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache; bi.UriSource = new Uri(Path.Combine(dir, p.Chart)); bi.EndInit(); bi.Freeze();
                            chartEl = new Border { CornerRadius = new CornerRadius(8), Background = Brush("#120F18"), Padding = new Thickness(4), Margin = new Thickness(0, 2, 0, 8), Child = new Image { Source = bi, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left } }; sp.Children.Add(chartEl);
                        }
                        catch { }
                    }
                    foreach (var bl in p.Table.Where(l => l.StartsWith("- "))) sp.Children.Add(new TextBlock { Text = "•  " + bl.Substring(2), Foreground = Brush("#EEE8F2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 5), FontSize = 15.5, LineHeight = 23, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left });
                    var rows = p.Table.Where(l => l.StartsWith("|") && !l.StartsWith("|---")).Select(l => l.Trim('|').Split('|').Select(c => c.Trim()).ToArray()).ToList();
                    if (rows.Count > 0)
                    {
                        bool header = p.Table[0].Trim() != "| | |"; if (!header) rows.RemoveAt(0);
                        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 2) }; int cols = rows.Count > 0 ? rows.Max(r => r.Length) : 0;
                        for (int c = 0; c < cols; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        int limit = rows.Count > 16 ? 12 + (header ? 1 : 0) : rows.Count; var hidden = new List<UIElement>();
                        for (int r = 0; r < rows.Count; r++)
                        {
                            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                            if (r % 2 == 1) { var stripe = new Border { Background = Brush("#1F1A29"), CornerRadius = new CornerRadius(4) }; Grid.SetRow(stripe, r); Grid.SetColumnSpan(stripe, Math.Max(1, cols)); g.Children.Add(stripe); if (r >= limit) { stripe.Visibility = Visibility.Collapsed; hidden.Add(stripe); } }
                            for (int c = 0; c < rows[r].Length; c++)
                            {
                                bool head = header && r == 0; bool num = !head && c > 0 && System.Text.RegularExpressions.Regex.IsMatch(rows[r][c], @"^[+-]?\d[\d.,]*( ?(fps|ms|MB|GB|%|W|MHz|s))?( \(.*\))?$");
                                var cell = rows[r][c]; if ((head || (!header && c == 0)) && cell.Length > 0 && char.IsLower(cell[0])) cell = char.ToUpper(cell[0]) + cell.Substring(1);
                                var tb = new TextBlock { Text = cell, Foreground = Brush(head ? "#877D98" : c == 0 ? "#C4BBD1" : "#EEE8F2"), FontWeight = head || num ? FontWeights.SemiBold : FontWeights.Normal, FontSize = head ? 12 : 14, Margin = new Thickness(10, 6, 26, 6), TextWrapping = TextWrapping.Wrap, MaxWidth = cols > 5 ? 200 : 600, TextAlignment = num ? TextAlignment.Right : TextAlignment.Left };
                                Grid.SetRow(tb, r); Grid.SetColumn(tb, c); g.Children.Add(tb); if (r >= limit) { tb.Visibility = Visibility.Collapsed; hidden.Add(tb); }
                            }
                        }
                        // A short table of numbers goes beside its chart (no scrolling to read them), when the window is wide enough.
                        if (chartEl != null && cols <= 3 && rows.Count <= 20 && (w.ActualWidth > 0 ? w.ActualWidth : w.Width) >= 1150)
                        {
                            int at = sp.Children.IndexOf(chartEl); sp.Children.Remove(chartEl);
                            var side = new Grid(); side.ColumnDefinitions.Add(new ColumnDefinition()); side.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                            side.Children.Add(chartEl); Grid.SetColumn(g, 1); g.Margin = new Thickness(16, 0, 0, 0); g.VerticalAlignment = VerticalAlignment.Top; side.Children.Add(g);
                            sp.Children.Insert(Math.Max(0, at), side);
                        }
                        else sp.Children.Add(g);
                        if (hidden.Count > 0)
                        {
                            var more = new TextBlock { Text = $"Show all {rows.Count - (header ? 1 : 0)} rows", Foreground = Brush("#FFA45C"), FontSize = 13, Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(10, 6, 0, 2) };
                            more.MouseLeftButtonUp += (s3, e3) => { foreach (var h in hidden) h.Visibility = Visibility.Visible; more.Visibility = Visibility.Collapsed; };
                            sp.Children.Add(more);
                        }
                    }
                    var code = p.Table.Where(l => !l.StartsWith("|") && !l.StartsWith("- ") && l != "```").ToList();
                    if (code.Count > 0) sp.Children.Add(new Border { Background = Brush("#120F18"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Child = new TextBlock { Text = string.Join("\n", code), Foreground = Brush("#C4BBD1"), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5, LineHeight = 19, TextWrapping = TextWrapping.Wrap } });
                }
                if (!parts.Any(x => x.Category == cat)) bodyP.Children.Add(new TextBlock { Text = "This run has nothing in this category.", Foreground = Brush("#ADA4BC"), Margin = new Thickness(0, 12, 0, 0) });
                scroll.ScrollToTop(); w.Dispatcher.BeginInvoke(new Action(() => scroll.ScrollToTop()), System.Windows.Threading.DispatcherPriority.ContextIdle);
            };
            Action fill = () =>
            {
                var dir = dirNow();
                try { parts = Analysis.Write(dir); } catch (Exception e) { parts = new List<Analysis.Part> { new Analysis.Part { Category = "Summary", Title = "The analysis could not be made", Text = e.Message } }; }
                nav.Children.Clear(); var have = Analysis.Categories.Where(c => parts.Any(p => p.Category == c)).ToList(); if (!have.Contains(cat)) cat = have.FirstOrDefault() ?? "Summary";
                foreach (var c in have)
                {
                    var rb = new RadioButton { Content = c, Style = (Style)w.FindResource("Nav"), GroupName = "cat", IsChecked = c == cat, Tag = c };
                    rb.Checked += (s, e) => { cat = (string)((RadioButton)s).Tag; show(); }; nav.Children.Add(rb);
                }
                bTracy.IsEnabled = capture() != "" && File.Exists(capture()) && Tracy.Viewer() != null; bTracy.Opacity = bTracy.IsEnabled ? 1 : 0.4;
                bTracy.ToolTip = bTracy.IsEnabled ? "The whole timeline: every thread, the call-stack samples (which functions) and the waits." : "This run has no Tracy capture. Benchmark with 'Tracy capture' ticked to get one."; ToolTipService.SetShowOnDisabled(bTracy, true);
                // The other captures a run can have (captures.txt in its folder): a button each, only when the run has one.
                var caps = U.Lines(Path.Combine(dirNow(), "captures.txt")).Select(l => l.Split(new[] { ": " }, 2, StringSplitOptions.None)).Where(x => x.Length == 2).ToDictionary(x => x[0], x => x[1]);
                foreach (var bc in new[] { Tuple.Create(bPix, "pix", "The PIX timing capture of the timed seconds: every thread, the card's work and the waits."), Tuple.Create(bWpa, "wpr", "The Windows Performance Recorder trace of the whole run, as graphs and tables.") })
                {
                    bool has = caps.TryGetValue(bc.Item2, out var cf) && File.Exists(cf);
                    bc.Item1.Visibility = has ? Visibility.Visible : Visibility.Collapsed; bc.Item1.Tag = bc.Item2;
                    bc.Item1.ToolTip = bc.Item3 + (CaptureViewer(bc.Item2) == null ? " Its viewer is not on this PC: Settings > All tools > Get it." : "");
                }
                show();
            };
            pick.SelectionChanged += (s, e) => fill();
            bFolder.Click += (s, e) => U.Open("explorer.exe", U.Quote(dirNow()));
            bText.Click += (s, e) => U.Open("notepad.exe", U.Quote(Path.Combine(dirNow(), "analysis.md")));
            bTracy.Click += (s, e) => { var v = Tracy.Viewer(); var c = capture(); if (v != null && File.Exists(c)) U.Open(v, U.Quote(c)); };
            foreach (var bc in new[] { bPix, bWpa })
                bc.Click += (s, e) =>
                {
                    var kind = (string)((Button)s).Tag; var caps = U.Lines(Path.Combine(dirNow(), "captures.txt")).Select(l => l.Split(new[] { ": " }, 2, StringSplitOptions.None)).Where(x => x.Length == 2).ToDictionary(x => x[0], x => x[1]);
                    if (!caps.TryGetValue(kind, out var f)) return;
                    var r = OpenFile(kind, f); if (r.StartsWith("opened")) return;
                    // (after the click is over: a window opened inside a button's own click handler did not take mouse clicks)
                    w.Dispatcher.BeginInvoke(new Action(() => { if (!r.EndsWith("is not on this PC.")) Box(r, "Open the capture", null, false, w); else if (Box(r + "\n\nOpen the Tools window to get it?", "Open the capture", "Open Tools", false, w)) ToolsDialog(w); }));
                };
            pick.SelectedItem = runs.FirstOrDefault(r => r.Name == run) ?? runs[0];
            w.Show();
        }
    }
}
