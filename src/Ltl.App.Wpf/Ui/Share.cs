// Share: a picture of a result (one setup, or A against B) to post anywhere: the fps and lows, where the
// frame time goes, this PC's parts, and the settings the build ran with. Copied to the clipboard and kept
// in Results\Shared.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ltl
{
    public partial class MainUi
    {
        static TextBlock T(string text, double size, string hex, FontWeight? w = null, double top = 0) =>
            new TextBlock { Text = text, FontSize = size, Foreground = Brush(hex), FontWeight = w ?? FontWeights.Normal, FontFamily = LabFont.Family, Margin = new Thickness(0, top, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        static string Num(double? v, string fmt) => v == null ? "-" : v.Value.ToString(fmt, U.Inv);

        ImageSource PicOf(BoardRow r)
        {
            foreach (var l in r.Labels.Split('|').Reverse())
            {
                var p = Data.Picture(l); if (p == "" || !File.Exists(p)) continue;
                return GameCrop.Pic(p, 1280);   // the game alone: no title bar or black bars
            }
            return null;
        }
        // The numbers of one setup (medians of its runs), as name/value pairs.
        static List<string[]> StatList(CompareExport.Side s, BoardRow r, bool all = false)
        {
            Func<string, double?> m = n => CompareExport.Mid(s, CompareExport.Rows.First(x => x.Item1 == n).Item2);
            double? cb = m("CPU busy ms per frame"), gb = m("GPU busy ms per frame");
            var l = new List<string[]> {
                new[] { "1% low", r.Low }, new[] { "0.1% low", Num(m("0.1% low fps"), "0.0") }, new[] { "average fps", Num(m("fps (average)"), "0.0") },
                new[] { "frame time", Num(m("frame time median ms"), "0.0") + " ms" }, new[] { "99% of frames under", Num(m("frame time 99% ms"), "0") + " ms" }, new[] { "stutters per run", Num(m("stutters per run"), "0") },
                new[] { "CPU per frame", Num(cb, "0.0") + " ms" }, new[] { "GPU per frame", Num(gb, "0.0") + " ms" },
                new[] { "limited by", cb == null || gb == null ? "-" : cb > gb * 1.15 ? "CPU" : gb > cb * 1.15 ? "GPU" : "both" },
                new[] { "GPU use", Num(m("GPU 3D use %"), "0") + "%" }, new[] { "video memory", m("game video memory MB") == null ? "-" : Num(m("game video memory MB") / 1024, "0.0") + " GB" }, new[] { "game memory", m("game memory MB") == null ? "-" : Num(m("game memory MB") / 1024, "0.0") + " GB" } };
            return all ? l : l.Where(x => !x[1].StartsWith("-")).ToList();
        }
        static FrameworkElement StatGrid(List<string[]> stats, int cols, double valSize)
        {
            var g = new UniformGrid { Columns = cols };
            foreach (var s in stats) { var sp = new StackPanel { Margin = new Thickness(0, 0, 10, 14) }; sp.Children.Add(T(s[1], valSize, "#EEE8F2", FontWeights.SemiBold)); sp.Children.Add(T(s[0], 13, "#A39AB3")); g.Children.Add(sp); }
            return g;
        }
        static FrameworkElement Section(string title, IEnumerable<string[]> rows, double keyWidth)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            sp.Children.Add(T(title, 12, "#ADA4BC", FontWeights.SemiBold));
            foreach (var r in rows)
            {
                var dp = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
                var k = T(r[0], 13.5, "#A39AB3"); k.Width = keyWidth; DockPanel.SetDock(k, Dock.Left); dp.Children.Add(k);
                dp.Children.Add(T(r[1], 13.5, "#D9CFE3")); sp.Children.Add(dp);
            }
            return sp;
        }
        static List<string[]> SpecRows()
        {
            var h = Os.Pc.Hardware();
            return new List<string[]> {
                new[] { "CPU", $"{Regex.Replace(h.Get("cpu"), @" \d+-Core Processor| Processor|\(R\)|\(TM\)", "").Trim()} ({h.Get("cpu_cores")}C/{h.Get("cpu_threads")}T)" },
                new[] { "Graphics", $"{h.Get("gpu")}{(h.Get("gpu_vram_gb") != "" ? ", " + h.Get("gpu_vram_gb") + " GB" : "")}" }, new[] { "Driver", h.Get("gpu_driver") },
                new[] { "Memory", $"{h.Get("ram_gb")} GB{(h.Get("ram_mts") != "" && h.Get("ram_mts") != "0" ? " at " + h.Get("ram_mts") + " MT/s" : "")}" },
                new[] { "Display", h.Get("display") }, new[] { Os.Name, Regex.Replace(Words.SystemOf(h), "^Microsoft ", "") }, new[] { "Game drive", Regex.Replace(h.Get("game_drive"), @"^\w: ", "") } };
        }
        // A setting's value as anyone may see it: no folders of this PC. (Only that: a preset called "max" is no person's name.)
        static string NoPath(string value) => BugReport.Scrub(value, "", "");
        // How a setup ran: its console mode, where the build is from, its launcher, and the settings the
        // test added on top (settings left empty in a test only switch a launcher's setting off: not shown).
        static List<string[]> SettingRows(CompareExport.Side s, BoardRow r, int max)
        {
            var l = new List<string[]> { new[] { "Console mode", "Xbox Series " + r.Mode }, new[] { "Build", r.Build } };
            var src = Regex.Replace(s.Source ?? "", @"^https?://(github\.com/)?", ""); if (src != "" && !src.Contains(":\\") && !src.StartsWith("/") && !src.StartsWith("\\\\")) l.Add(new[] { "Source", src });
            if (!string.IsNullOrEmpty(s.Commit)) l.Add(new[] { "Version", s.Commit.Split(' ')[0].Substring(0, Math.Min(10, s.Commit.Split(' ')[0].Length)) });
            var last = r.Labels.Split('|').LastOrDefault(x => x != "" && !x.EndsWith("-warm")) ?? "";
            var lines = U.Lines(Lab.R(last + "-switches.txt")).Select(x => x.Trim()).Where(QueueCheck.GameSetting).ToList();
            int fromLauncher = lines.Count(x => x.EndsWith("(from its launcher)"));
            string launcher = ""; try { launcher = Json.S(Json.Parse(U.Read(Path.Combine(Lab.Export, Report.BuildName(last), Report.RunName(last), "run.json"))), "launcher") ?? ""; } catch { }
            if (launcher != "") l.Add(new[] { "Started as", Regex.Replace(launcher, @" \(.*$", "") });
            if (fromLauncher > 0) l.Add(new[] { "Launcher settings", fromLauncher.ToString() });
            var st = U.Read(Lab.R(last + "-status.txt")); var dm = Regex.Match(st, @"from the deck \((\d+) s\)"); if (dm.Success) l.Add(new[] { "Reached the deck", dm.Groups[1].Value + " s after the start" });
            var own = lines.Where(x => !x.EndsWith("(from its launcher)")).Select(x => x.Split(new[] { '=' }, 2)).Where(x => x.Length == 2 && x[1] != "" && !Regex.IsMatch(x[0], "DIR$|_PATH$|_KEYS$|SKIP_BINK|AUTO_A|FRAMETIME_DUMP|SHOT_|SHADER_REPLACE|INPUT_SCRIPT"))
                .Select(x => new[] { Regex.Replace(x[0], "^[A-Z0-9]+?_", "").Replace('_', ' ').ToLowerInvariant(), NoPath(x[1]) }).ToList();
            l.Add(new[] { "Added settings", own.Count == 0 ? "none" : own.Count.ToString() });
            l.AddRange(own.Take(max)); if (own.Count > max) l.Add(new[] { "", $"and {own.Count - max} more" });
            return l;
        }

        // Where the rows of a share picture were timed, and with what: every run of both rows.
        static string ShareHeader(IEnumerable<BoardRow> rows)
        {
            var shown = rows.Where(r => r != null).ToList(); Func<IEnumerable<string>, string> and = s => string.Join(" and ", s.Distinct());
            return "GTA VI on PC · timed " + and(shown.Select(r => r.Method == "RouteBench" ? "on a camera flight" : "on the deck")) + " with " + and(shown.SelectMany(r => r.Labels.Split('|')).Where(l => l != "").Select(SavedResult.TimedWith));
        }

        void ShareCard()
        {
            var a = cmp[0] ?? cmp[1]; var b = cmp[0] != null ? cmp[1] : null; if (a == null) return;
            win.Cursor = Cursors.Wait;
            try
            {
                const int W = 1280, H = 800;
                var sa = CompareExport.Load(CompareExport.Spec(a.Key, a.Mode, a.Labels)); var sb = b != null ? CompareExport.Load(CompareExport.Spec(b.Key, b.Mode, b.Labels)) : null;
                var root = new Grid { Width = W, Height = H, Background = Brush("#120F18") };
                // Behind everything: the build's picture on the deck, darkened towards the text.
                Func<Color, Color, bool, Brush> fade = (c0, c1, horiz) => Paint.Gradient(horiz ? 1 : 0, horiz ? 0 : 1, (c0, 0), (c1, 1));
                Func<byte, Color> ink = al => Color.FromArgb(al, 0x12, 0x0F, 0x18);
                var picA = PicOf(a); var picB = b != null ? PicOf(b) : null;
                if (b == null) { if (picA != null) root.Children.Add(new Image { Source = picA, Stretch = Stretch.UniformToFill, Width = W, Height = H }); }
                else
                {
                    if (picA != null) root.Children.Add(new Image { Source = picA, Stretch = Stretch.UniformToFill, Width = W / 2, Height = H, HorizontalAlignment = HorizontalAlignment.Left });
                    if (picB != null) root.Children.Add(new Image { Source = picB, Stretch = Stretch.UniformToFill, Width = W / 2, Height = H, HorizontalAlignment = HorizontalAlignment.Right });
                }
                root.Children.Add(new Rectangle { Fill = b == null ? fade(ink(0xE8), ink(0x38), true) : Paint.Solid(ink(0x50)) });
                root.Children.Add(new Rectangle { Fill = fade(ink(0x30), ink(0xD0), false) });
                var body = new DockPanel { Margin = new Thickness(48, 36, 48, 30) };
                // header
                var head = new DockPanel(); DockPanel.SetDock(head, Dock.Top);
                var date = T(DateTime.Now.ToString("yyyy-MM-dd", U.Inv), 16, "#A39AB3"); date.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(date, Dock.Right); head.Children.Add(date);
                var hl = new StackPanel { Orientation = Orientation.Horizontal };
                hl.Children.Add(new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Background = Brush("#FFA45C"), Child = new TextBlock { Text = "LTL", FontSize = 14.5, FontWeight = FontWeights.Black, Foreground = Brush("#17131F"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
                var title = new TextBlock { FontSize = 22, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("#EEE8F2") };
                title.Inlines.Add(new Run("Leonida") { FontWeight = FontWeights.Bold }); title.Inlines.Add(new Run(" Test Lab") { Foreground = Brush("#FFA45C") });
                hl.Children.Add(title); var sub = T(ShareHeader(new[] { a, b }), 15, "#A39AB3"); sub.VerticalAlignment = VerticalAlignment.Center; sub.Margin = new Thickness(18, 3, 0, 0); hl.Children.Add(sub);
                head.Children.Add(hl); body.Children.Add(head);

                Func<BoardRow, string, double, FrameworkElement> hero = (r, col, size) =>
                {
                    var sp = new StackPanel();
                    sp.Children.Add(T(r.Key, size * 0.3, col, FontWeights.Bold));
                    sp.Children.Add(T($"Series {r.Mode} · {r.Build} · {(r.Runs != 1 ? $"average of {r.Runs} runs" : "1 run")}", 15, "#ADA4BC", null, 2));
                    if (!string.IsNullOrEmpty(r.Note)) sp.Children.Add(T(r.Note, 15, "#C6A7FF", null, 2));
                    var fps = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
                    fps.Children.Add(T(r.Fps, size, "#EEE8F2", FontWeights.Bold)); fps.Children.Add(new TextBlock { Text = " median fps", FontSize = size * 0.3, Foreground = Brush("#ADA4BC"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4, 0, 0, size * 0.19) });
                    sp.Children.Add(fps); return sp;
                };
                Func<ImageSource, double, double, FrameworkElement> photo = (src, w, h) => new Border { Width = w, Height = h, CornerRadius = new CornerRadius(10), BorderBrush = Brush("#2E2639"), BorderThickness = new Thickness(1),
                    Background = src == null ? (Brush)Brush("#1A1623") : new ImageBrush(src) { Stretch = Stretch.UniformToFill }, HorizontalAlignment = HorizontalAlignment.Left };
                Func<FrameworkElement, FrameworkElement> card = inner => new Border { Background = Brush("#D01A1623"), BorderBrush = Brush("#2A2433"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(20, 16, 20, 6), Child = inner };

                var grid = new Grid { Margin = new Thickness(0, 24, 0, 0) };
                if (b == null)
                {
                    // The fps over the picture, then the numbers, then this PC and the settings.
                    var col = new StackPanel();
                    var h1 = hero(a, "#FFB36B", 150); h1.Margin = new Thickness(0, 0, 0, 22); col.Children.Add(h1);
                    col.Children.Add(card(StatGrid(StatList(sa, a), 6, 22)));
                    var low = new Grid { Margin = new Thickness(0, 14, 0, 0) }; low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(470) }); low.ColumnDefinitions.Add(new ColumnDefinition());
                    low.Children.Add(card(Section("THIS PC", SpecRows(), 96)));
                    var set = SettingRows(sa, a, 6); var two = new Grid(); two.ColumnDefinitions.Add(new ColumnDefinition()); two.ColumnDefinitions.Add(new ColumnDefinition());
                    int half = (set.Count + 1) / 2; var s1 = Section("SETTINGS", set.Take(half), 150); var s2 = Section(" ", set.Skip(half), 150); Grid.SetColumn(s2, 1); s2.Margin = new Thickness(16, 0, 0, 14); two.Children.Add(s1); two.Children.Add(s2);
                    var sc = card(two); sc.Margin = new Thickness(14, 0, 0, 0); Grid.SetColumn(sc, 1); low.Children.Add(sc);
                    col.Children.Add(low); grid.Children.Add(col);
                }
                else
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    // The two results, with the difference between them.
                    var hg = new Grid(); hg.ColumnDefinitions.Add(new ColumnDefinition()); hg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) }); hg.ColumnDefinitions.Add(new ColumnDefinition());
                    var ha = hero(a, ColA, 112); var hb = hero(b, ColB, 112); Grid.SetColumn(hb, 2); hb.HorizontalAlignment = HorizontalAlignment.Right; hg.Children.Add(ha); hg.Children.Add(hb);
                    // (the winner only when the comparison's own verdict says so: comparable runs and a gap beyond their noise)
                    var verdict = Setups.VerdictOf(a, b, out var real); bool faster = verdict.StartsWith("B faster");
                    double d = (b.Med - a.Med) / Math.Max(a.Med, 0.1) * 100; string dcol = !real ? "#EEE8F2" : faster ? "#4FD1C5" : "#FF8A8A";
                    var pill = new Border { CornerRadius = new CornerRadius(16), Background = Brush("#D01A1623"), BorderBrush = Brush(dcol), BorderThickness = new Thickness(1.5), Padding = new Thickness(18, 8, 18, 10), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    var mid = new StackPanel(); var dt = T(d.ToString("+0;-0;0", U.Inv) + "%", 44, dcol, FontWeights.Bold); dt.HorizontalAlignment = HorizontalAlignment.Center;
                    var dl = T(RunQuality.WinnerWords(verdict, real), 13, "#ADA4BC"); dl.HorizontalAlignment = HorizontalAlignment.Center; mid.Children.Add(dt); mid.Children.Add(dl); pill.Child = mid;
                    Grid.SetColumn(pill, 1); hg.Children.Add(pill); grid.Children.Add(hg);
                    // Every number of both in one card: A in its colour, B in its; the better one bright.
                    var la = StatList(sa, a, true); var lb = StatList(sb, b, true);
                    var better = new Dictionary<string, bool> { ["1% low"] = true, ["0.1% low"] = true, ["average fps"] = true, ["frame time"] = false, ["99% of frames under"] = false, ["stutters per run"] = false, ["CPU per frame"] = false, ["GPU per frame"] = false };
                    var tiles = new UniformGrid { Columns = 6 };
                    for (int q = 0; q < la.Count; q++)
                    {
                        string va = la[q][1], vb = lb[q][1]; if (va.StartsWith("-") && vb.StartsWith("-")) continue;
                        double na = U.D(Regex.Match(va, @"[\d.]+").Value, double.NaN), nb = U.D(Regex.Match(vb, @"[\d.]+").Value, double.NaN);
                        int win2 = 0; if (better.TryGetValue(la[q][0], out var hi) && !double.IsNaN(na) && !double.IsNaN(nb) && Math.Abs(na - nb) > 0.02 * Math.Max(Math.Abs(na), 0.01)) win2 = (nb > na) == hi ? 2 : 1;
                        var tile = new StackPanel { Margin = new Thickness(0, 0, 10, 14) };
                        tile.Children.Add(T(la[q][0], 12.5, "#A39AB3"));
                        var ta = T(va.StartsWith("-") ? "–" : va, 19, ColA, win2 == 1 ? FontWeights.Bold : FontWeights.Normal, 2); ta.Opacity = win2 == 2 ? 0.6 : 1;
                        var tb2 = T(vb.StartsWith("-") ? "–" : vb, 19, ColB, win2 == 2 ? FontWeights.Bold : FontWeights.Normal); tb2.Opacity = win2 == 1 ? 0.6 : 1;
                        tile.Children.Add(ta); tile.Children.Add(tb2); tiles.Children.Add(tile);
                    }
                    var tc = card(tiles); tc.Margin = new Thickness(0, 14, 0, 0); Grid.SetRow(tc, 1); grid.Children.Add(tc);
                    // below: this PC, and the settings that differ
                    var low = new Grid { Margin = new Thickness(0, 14, 0, 0) }; low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(470) }); low.ColumnDefinitions.Add(new ColumnDefinition());
                    low.Children.Add(card(Section("THIS PC", SpecRows(), 96)));
                    // How each ran, side by side: what differs is bright, what is the same is dim.
                    Func<CompareExport.Side, string, string> val = (sd, k) => sd.Settings.TryGetValue(k, out var v) && v != "" ? v : "not set";
                    var fa = SettingRows(sa, a, 0).Where(x => x[0] != "").ToDictionary(x => x[0], x => x[1]); var fb = SettingRows(sb, b, 0).Where(x => x[0] != "").ToDictionary(x => x[0], x => x[1]);
                    var rows = fa.Keys.Concat(fb.Keys).Distinct().Select(k => new[] { k, fa.TryGetValue(k, out var x1) ? x1 : "-", fb.TryGetValue(k, out var x2) ? x2 : "-" }).ToList();
                    rows.Insert(2, new[] { "Runs", a.Runs.ToString(), b.Runs.ToString() });
                    var keys = sa.Settings.Keys.Concat(sb.Settings.Keys).Distinct().Where(k => QueueCheck.GameSetting(k) && !Regex.IsMatch(k, "DIR$|_PATH$|_KEYS$|FRAMETIME_DUMP|SHOT_|SHADER_REPLACE|INPUT_SCRIPT")).OrderBy(k => k).Where(k => val(sa, k) != val(sb, k)).ToList();
                    int room = Math.Max(0, 8 - rows.Count);
                    rows.AddRange(keys.Take(room).Select(k => new[] { Regex.Replace(k, "^[A-Z0-9]+?_", "").Replace('_', ' ').ToLowerInvariant(), NoPath(val(sa, k)), NoPath(val(sb, k)) }));
                    var tbl = new Grid(); tbl.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) }); tbl.ColumnDefinitions.Add(new ColumnDefinition()); tbl.ColumnDefinitions.Add(new ColumnDefinition());
                    Action<int, int, TextBlock> put = (r0, c0, tb) => { while (tbl.RowDefinitions.Count <= r0) tbl.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); tb.Margin = new Thickness(0, r0 == 0 ? 0 : 3, 10, 0); Grid.SetRow(tb, r0); Grid.SetColumn(tb, c0); tbl.Children.Add(tb); };
                    put(0, 0, T("HOW THEY RAN", 12, "#ADA4BC", FontWeights.SemiBold)); put(0, 1, T("A", 12, ColA, FontWeights.Bold)); put(0, 2, T("B", 12, ColB, FontWeights.Bold));
                    int ri = 1;
                    foreach (var r0 in rows) { bool diff = r0[1] != r0[2]; put(ri, 0, T(r0[0], 13.5, "#A39AB3")); put(ri, 1, T(r0[1], 13.5, diff ? "#FFFFFF" : "#ADA4BC", diff ? FontWeights.SemiBold : FontWeights.Normal)); put(ri, 2, T(r0[2], 13.5, diff ? "#FFFFFF" : "#ADA4BC", diff ? FontWeights.SemiBold : FontWeights.Normal)); ri++; }
                    var note = T(keys.Count == 0 ? "Same settings on both." : keys.Count > room ? $"{keys.Count - room} more settings differ." : "", 12.5, "#A39AB3"); Grid.SetColumnSpan(note, 3); put(ri, 0, note); note.Margin = new Thickness(0, 6, 0, 8);
                    var df = card(tbl); df.Margin = new Thickness(14, 0, 0, 0); Grid.SetColumn(df, 1); low.Children.Add(df);
                    Grid.SetRow(low, 2); grid.Children.Add(low);
                }
                body.Children.Add(grid); root.Children.Add(body);
                root.Measure(new Size(W, H)); root.Arrange(new Rect(0, 0, W, H)); root.UpdateLayout();
                var picture = Paint.Snapshot(root, 1, null);
                var dir = System.IO.Path.Combine(Lab.Export, "Shared"); Directory.CreateDirectory(dir);
                var file = System.IO.Path.Combine(dir, Regex.Replace(b == null ? a.Key : $"{a.Key} vs {b.Key}", "[^A-Za-z0-9._() -]", "-") + ".png");
                Paint.SavePng(picture, file);
                lastShare = file;
                if (shareQuiet) return;
                try { Clipboard.SetImage(picture); }
                catch (Exception ex) { Msg($"The picture is saved as {file}\n\nIt could not be copied (another program may be using the clipboard): {ex.Message}", "Share result"); return; }
                Msg($"Copied: paste it into Discord, a chat or a post.\n\nAlso saved as {file}", "Share result");
            }
            catch (Exception ex) { if (shareQuiet) throw; Msg("The picture could not be made:\n" + ex.Message, "Share result"); }
            finally { if (win != null) win.Cursor = null; }
        }
        bool shareQuiet; string lastShare;
    }
}
