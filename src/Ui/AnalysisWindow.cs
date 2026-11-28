// The Analysis window (advanced mode): every chart and breakdown of one run, from Analysis.Write.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ltl
{
    public partial class MainUi
    {
        public static bool AdvancedMode => Lab.Get("Advanced", "0") == "1";

        // build: a results folder name (Results\<build>). run: one of its runs, or null for the newest counted one.
        void ShowAnalysis(string build, string run = null)
        {
            var bdir = Path.Combine(Lab.Export, build);
            if (!Directory.Exists(bdir)) { Msg("This setup has no results folder yet: benchmark it first.", "Analysis"); return; }
            var runs = Directory.GetDirectories(bdir).Where(d => File.Exists(Path.Combine(d, "run.json"))).OrderByDescending(d => Directory.GetLastWriteTime(d)).Select(Path.GetFileName).ToList();
            if (runs.Count == 0) { Msg("This setup has no runs yet.", "Analysis"); return; }
            var w = new Window { Title = "Analysis: " + build, Width = 1180, Height = 860, Background = Brush("#120F18"), Owner = win, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            try { w.Icon = win.Icon; } catch { }
            var root = new DockPanel(); w.Content = root;
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 14, 18, 8) }; DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
            top.Children.Add(new TextBlock { Text = "Run", Foreground = Brush("#8D839C"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            var pick = new ComboBox { MinWidth = 120, ItemsSource = runs }; top.Children.Add(pick);
            Func<string, Button> btn = t => { var b = new Button { Content = t, Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) }; top.Children.Add(b); return b; };
            var bFolder = btn("Open the run's folder"); var bTracy = btn("Open in the Tracy profiler"); var bText = btn("Open as text (analysis.md)");
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; root.Children.Add(scroll);
            var body = new StackPanel { Margin = new Thickness(18, 4, 18, 18) }; scroll.Content = body;
            Func<string> dirNow = () => Path.Combine(bdir, (string)pick.SelectedItem ?? runs[0]);
            Func<string> capture = () => { var l = U.Read(Path.Combine(dirNow(), "tracy-capture-location.txt")).Trim(); return l.StartsWith("Tracy capture: ") ? l.Substring(15).Trim() : ""; };
            Action fill = () =>
            {
                body.Children.Clear(); var dir = dirNow();
                List<Analysis.Part> parts; try { parts = Analysis.Write(dir); } catch (Exception e) { body.Children.Add(new TextBlock { Text = "The analysis could not be made: " + e.Message, Foreground = Brush("#F2709C"), TextWrapping = TextWrapping.Wrap }); return; }
                var run = Json.Parse(U.Read(Path.Combine(dir, "run.json")));
                body.Children.Add(new TextBlock { Text = $"{build}, {Path.GetFileName(dir)}", Foreground = Brush("#EEE8F2"), FontSize = 20, FontWeight = FontWeights.SemiBold });
                body.Children.Add(new TextBlock { Text = $"{Json.S(run, "result")}\nGot as far as: {Json.S(run, "reached")}   Memory: {Json.S(run, "memory")}", Foreground = Brush("#B0A6BE"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) });
                foreach (var p in parts)
                {
                    body.Children.Add(new TextBlock { Text = p.Title, Foreground = Brush("#F2709C"), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 4) });
                    if (p.Text != "") body.Children.Add(new TextBlock { Text = p.Text, Foreground = Brush("#EEE8F2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
                    if (p.Chart != null)
                    {
                        try
                        {
                            var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache; bi.UriSource = new Uri(Path.Combine(dir, p.Chart)); bi.EndInit(); bi.Freeze();
                            body.Children.Add(new Image { Source = bi, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 1400, Margin = new Thickness(0, 2, 0, 6) });
                        }
                        catch { }
                    }
                    var rows = p.Table.Where(l => l.StartsWith("|") && !l.StartsWith("|---")).Select(l => l.Trim('|').Split('|').Select(c => c.Trim()).ToArray()).ToList();
                    if (rows.Count > 0)
                    {
                        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 4) }; int cols = rows.Max(r => r.Length);
                        for (int c = 0; c < cols; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        for (int r = 0; r < rows.Count; r++)
                        {
                            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                            for (int c = 0; c < rows[r].Length; c++)
                            {
                                var tb = new TextBlock { Text = rows[r][c], Foreground = Brush(r == 0 && rows[r].Any(x => x != "") && p.Table[0].Trim() != "| | |" ? "#8D839C" : c == 0 ? "#B0A6BE" : "#EEE8F2"), Margin = new Thickness(0, 2, 28, 2), TextWrapping = TextWrapping.Wrap, MaxWidth = 760 };
                                Grid.SetRow(tb, r); Grid.SetColumn(tb, c); g.Children.Add(tb);
                            }
                        }
                        body.Children.Add(g);
                    }
                    var code = p.Table.Where(l => !l.StartsWith("|") && l != "```").ToList();
                    if (code.Count > 0) body.Children.Add(new TextBlock { Text = string.Join("\n", code), Foreground = Brush("#B0A6BE"), FontFamily = new FontFamily("Consolas"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
                }
                if (parts.Count == 0) body.Children.Add(new TextBlock { Text = "This run left nothing to analyse (it did not get far enough).", Foreground = Brush("#B0A6BE"), Margin = new Thickness(0, 12, 0, 0) });
                bTracy.IsEnabled = capture() != "" && File.Exists(capture()) && Tracy.Viewer() != null;
                bTracy.ToolTip = bTracy.IsEnabled ? "The whole timeline: every thread, the call-stack samples (which functions) and the waits." : "This run has no Tracy capture. Benchmark with 'Tracy capture' ticked (advanced mode) to get one.";
                scroll.ScrollToTop();
            };
            pick.SelectionChanged += (s, e) => fill();
            bFolder.Click += (s, e) => U.Open("explorer.exe", U.Quote(dirNow()));
            bText.Click += (s, e) => U.Open("notepad.exe", U.Quote(Path.Combine(dirNow(), "analysis.md")));
            bTracy.Click += (s, e) => { var v = Tracy.Viewer(); var c = capture(); if (v != null && File.Exists(c)) U.Open(v, U.Quote(c)); };
            pick.SelectedItem = run != null && runs.Contains(run) ? run : runs[0];
            w.Show();
        }
    }
}
