// The home line and buttons, builds as cards, the live graph of a run going on, and the settings check.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace Ltl
{
    public class BuildCard
    {
        public string Build { get; set; } public BoardRow Row { get; set; } public string RankText { get; set; } public Brush RankColor { get; set; } public string Tests { get; set; }
    }

    public partial class MainUi
    {
        bool playMode;
        void SetMode(bool play)
        {
            playMode = play; Lab.Set("UiMode", play ? "play" : "bench"); ShowSeries(); SafeRefresh();
        }

        void WireHome()
        {
            // The two halves: Play (launcher) and Benchmark (the technical side); remembered.
            playMode = Lab.Get("UiMode", "play") != "bench";
            E<RadioButton>(playMode ? "ModePlay" : "ModeBench").IsChecked = true;
            E<RadioButton>("ModePlay").Checked += (s, e) => SetMode(true); E<RadioButton>("ModeBench").Checked += (s, e) => SetMode(false);
            E<Button>("PlayBig").Click += (s, e) => E<Button>("BtnPlay").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            // A card's Play button plays that build; a click anywhere else on the card shows its tests on the leaderboard.
            ui["BuildCards"].AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = Up<Button>(e.OriginalSource as DependencyObject); if (b?.Tag is string build) { e.Handled = true; PlayBuild(build); }
            }));
            // A click on a card picks that build (the big panel on the left shows it).
            ui["BuildCards"].MouseLeftButtonUp += (s, e) =>
            {
                var card = Up<Border>(e.OriginalSource as DependencyObject, x => x.Tag is string); if (card == null) return;
                var k = FindBuild((string)card.Tag); if (k != null) E<ComboBox>("BuildBox").SelectedItem = k;
            };
            E<Button>("HomeTest").Click += (s, e) => BenchmarkDialog();
            E<Button>("HomeCompare").Click += (s, e) =>
            {
                var top = BoardRows().Where(r => !r.Archived).OrderByDescending(r => r.Med).Take(2).ToList(); if (top.Count < 2) { Msg("Compare needs two setups on the leaderboard.", "Compare"); return; }
                cmp[0] = top[0]; cmp[1] = top[1]; MarkSlots(); E<TabControl>("Tabs").SelectedIndex = 0; ShowCompare();
            };
        }
        static T Up<T>(DependencyObject d, Func<T, bool> ok = null) where T : DependencyObject
        {
            while (d != null && !(d is T t && (ok == null || ok(t)))) d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as T;
        }
        List<BoardRow> BoardRows() => (E<ItemsControl>("Board" + Series).ItemsSource as List<BoardRow>) ?? new List<BoardRow>();
        BoardRow BestRow() => BoardRows().Where(r => !r.Archived).OrderByDescending(r => r.Med).FirstOrDefault();

        KnownBuild FindBuild(string build)
        {
            var items = (E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>)?.ToList() ?? new List<KnownBuild>();
            return items.FirstOrDefault(x => x.Name == build) ?? items.FirstOrDefault(x => string.Equals(Path.GetFileName((x.Dir ?? "").TrimEnd('\\')), build, StringComparison.OrdinalIgnoreCase));
        }
        void PlayBuild(string build)
        {
            var box = E<ComboBox>("BuildBox"); var k = FindBuild(build);
            if (k == null) { Msg($"{build} is not in the BUILD menu, so the Test Lab does not know how to start it.", "Play"); return; }
            box.SelectedItem = k; E<Button>("BtnPlay").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        // Called on every refresh (from ShowBest), for the board shown.
        void HomeExtras(List<BoardRow> rows, BoardRow best, string m)
        {
            TB("BuildsTitle").Text = $"YOUR BUILDS · BEST RESULT ON SERIES {m}";
            FillBuildCards(rows);
            ShowSay();
            ShowLive();
            var pick = ShowPlayView(rows, m);
            FillSettingsCheck(playMode ? pick : cmp[0] ?? best);
            // Play mode: the benchmark side is tucked away (Refresh shows its top cards again each time)
            if (playMode) foreach (var n in new[] { "IdleStrip", "NowCard", "NextCard" }) ui[n].Visibility = Visibility.Collapsed;
        }

        void ShowSeries()
        {
            var m = Series;
            ui["PlayView"].Visibility = playMode ? Visibility.Visible : Visibility.Collapsed;
            foreach (var n in new[] { "RecentCard", "CmpCard", "SplitXR", "SplitCmp", "BtnAdd" }) if (ui[n] != null) ui[n].Visibility = playMode ? Visibility.Collapsed : Visibility.Visible;
            ui["CardS"].Visibility = !playMode && m == "S" ? Visibility.Visible : Visibility.Collapsed; ui["CardX"].Visibility = !playMode && m == "X" ? Visibility.Visible : Visibility.Collapsed;
            ShowBest();
        }

        // The build picked in the BUILD menu, big: its picture, its best result, Play.
        BoardRow ShowPlayView(List<BoardRow> rows, string m)
        {
            var k = E<ComboBox>("BuildBox").SelectedItem as KnownBuild;
            var mine = k == null ? null : rows.Where(r => !r.Archived && (r.Build == k.Name || string.Equals(r.Build, Path.GetFileName((k.Dir ?? "").TrimEnd('\\')), StringComparison.OrdinalIgnoreCase))).OrderByDescending(r => r.Med).FirstOrDefault();
            var ranked = rows.Where(r => !r.Archived).GroupBy(r => r.Build).Select(g => g.Max(r => r.Med)).OrderByDescending(v => v).ToList();
            TB("PlayName").Text = k?.Name ?? "No build yet";
            TB("PlayInfo").Text = k == null ? "Add a build with the + button at the top." : mine == null ? $"Not benchmarked on Series {m} yet. Switch to Benchmark to test it." :
                $"Best result on Series {m}: {mine.Fps} fps, 1% low {mine.Low}. Number {ranked.IndexOf(mine.Med) + 1} of {ranked.Count} builds.";
            TB("PlayBigText").Text = k == null ? "Play" : "Play " + k.Name;
            var pic = E<Image>("PlayPic"); var th = mine?.Thumb; if (!ReferenceEquals(pic.Source, th)) pic.Source = th; ui["PlayNoPic"].Visibility = th == null ? Visibility.Visible : Visibility.Collapsed;
            var cur = Runner.Current; ui["PlayRunningBox"].Visibility = cur != null ? Visibility.Visible : Visibility.Collapsed;
            if (cur != null) TB("PlayRunning").Text = $"A test is running ({Shown(cur)}). Play waits until it is done; Benchmark shows how it is going.";
            ui["PlayBig"].IsEnabled = k != null;
            return mine;
        }

        string cardsSig;
        void FillBuildCards(List<BoardRow> rows)
        {
            var groups = rows.Where(r => !r.Archived).GroupBy(r => r.Build).Select(g => new { Build = g.Key, Best = g.OrderByDescending(r => r.Med).First(), N = g.Sum(r => r.Runs) }).OrderByDescending(x => x.Best.Med).ToList();
            var sig = string.Join(";", groups.Select(g => g.Build + "|" + g.Best.Key + "|" + g.Best.Fps + "|" + g.N));
            if (sig == cardsSig) return; cardsSig = sig;
            int i = 0;
            E<ItemsControl>("BuildCards").ItemsSource = groups.Select(g => { i++; return new BuildCard { Build = g.Build, Row = g.Best, RankText = "#" + i, RankColor = Brush(i == 1 ? "#FFD24A" : i == 2 ? "#D5D8E0" : i == 3 ? "#CD8A4B" : "#C4BBD1"), Tests = $"{g.N} run{(g.N == 1 ? "" : "s")} · best: {g.Best.Name}" }; }).ToList();
        }

        // The newest test in plain words, against the best on its leaderboard.
        void ShowSay()
        {
            var say = TB("IdleSay"); var r0 = (E<ItemsControl>("Recent").ItemsSource as List<RecentRow>)?.FirstOrDefault();
            if (r0 == null) { say.Text = "Pick a build and press Benchmark."; return; }
            var board = (E<ItemsControl>("Board" + r0.Mode).ItemsSource as List<BoardRow>) ?? new List<BoardRow>();
            var last = (r0.Labels ?? "").Split('|').LastOrDefault() ?? "";
            var br = board.FirstOrDefault(x => (x.Labels ?? "").Split('|').Contains(last)); var top = board.Where(x => !x.Archived).OrderByDescending(x => x.Med).FirstOrDefault();
            string text;
            if (br == null || top == null) text = $"Newest test: {r0.Name}, {r0.Fps} fps.";
            else if (ReferenceEquals(br, top)) text = $"Newest test: {br.Name} ({br.Build}) is the best so far.";
            else
            {
                double gap = top.Med - br.Med; bool noise = gap < Math.Max(br.Noise, top.Noise);
                text = $"Newest test: {br.Name} ({br.Build}) got {br.Fps} fps, " + (noise ? $"as fast as the best ({top.Name}, {top.Build}) within the noise" : $"{gap:0.0} fps slower than the best ({top.Name}, {top.Build})");
                if (U.TryD(br.Low, out var l1) && U.TryD(top.Low, out var l2) && Math.Abs(l1 - l2) >= 1) text += l1 > l2 ? $", and steadier (1% low {br.Low} against {top.Low})." : $", and less steady (1% low {br.Low} against {top.Low}).";
                else text += ".";
            }
            say.Text = text; say.ToolTip = text;
        }

        // While a run is timed: its fps second by second so far, and the time left.
        void ShowLive()
        {
            var live = ui["NowLive"]; var cur = Runner.Current; var timed = cur == null ? null : Lab.R(cur + "-timed.txt");
            if (cur == null || !File.Exists(timed)) { live.Visibility = Visibility.Collapsed; return; }
            DateTime start = DateTime.MinValue; double secs = 30;
            foreach (var l in U.Lines(timed)) { if (l.StartsWith("start_utc=")) DateTime.TryParse(l.Substring(10), null, System.Globalization.DateTimeStyles.RoundtripKind, out start); if (l.StartsWith("seconds=")) U.TryD(l.Substring(8), out secs); }
            if (start == DateTime.MinValue) { live.Visibility = Visibility.Collapsed; return; }
            live.Visibility = Visibility.Visible;
            double left = (start.ToUniversalTime().AddSeconds(secs) - DateTime.UtcNow).TotalSeconds;
            TB("NowLeft").Text = left > 0 ? $"{Math.Ceiling(left):0} s left of {secs:0}" : "timed, finishing";
            // fps per second from PresentMon's frames so far
            var perSec = new List<double>();
            try
            {
                var f = Lab.R(cur + "-presentmon.csv");
                if (File.Exists(f))
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var sr = new StreamReader(fs))
                    {
                        var head = (sr.ReadLine() ?? "").Trim('﻿').Split(','); int col = Array.IndexOf(head, "MsBetweenPresents"); string line; double t = 0; int n = 0;
                        while (col >= 0 && (line = sr.ReadLine()) != null)
                        {
                            var cc = line.Split(','); if (cc.Length <= col || !U.TryD(cc[col], out var ms) || ms <= 0) continue;
                            t += ms; n++; if (t >= 1000) { perSec.Add(n * 1000 / t); t = 0; n = 0; }
                        }
                    }
            }
            catch { }
            var cv = E<Canvas>("NowGraph"); cv.Children.Clear();
            TB("NowFps").Text = perSec.Count > 0 ? U.F(perSec[perSec.Count - 1], "0.0") + " fps" : "";
            double w = cv.ActualWidth, h = cv.ActualHeight; if (perSec.Count < 2 || w < 20 || h < 10) return;
            double hi = Math.Max(10, perSec.Max() * 1.15); int total = Math.Max(perSec.Count, (int)Math.Ceiling(secs));
            var pts = new PointCollection(); for (int i = 0; i < perSec.Count; i++) pts.Add(new Point(w * i / Math.Max(1, total - 1), h - h * perSec[i] / hi));
            var pl = new Polyline { Stroke = Brush("#FFA45C"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, Points = pts };
            cv.Children.Add(pl);
        }

        // The settings that matter most, as the test asked for them and as the game's own log reports them.
        string checkFor;
        void FillSettingsCheck(BoardRow row)
        {
            var note = TB("CheckNote"); var table = E<ItemsControl>("CheckTable");
            if (row == null) { note.Text = "Mark a build A on the leaderboard (or run a test) to check its settings."; table.ItemsSource = null; E<ItemsControl>("PlayCheck").ItemsSource = null; TB("PlayCheckNote").Text = "Not tested yet: a benchmark of this build makes the check."; checkFor = null; return; }
            var label = (row.Labels ?? "").Split('|').Where(l => l != "" && !l.EndsWith("-warm")).LastOrDefault() ?? "";
            var dir = Path.Combine(Lab.Export, row.Key);
            var runDir = Directory.Exists(dir) ? Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "game-log.txt"))).OrderByDescending(d => File.GetLastWriteTime(Path.Combine(d, "game-log.txt"))).FirstOrDefault() : null;
            var sw = Lab.R(label + "-switches.txt"); var key = label + "|" + runDir + "|" + (File.Exists(sw) ? File.GetLastWriteTimeUtc(sw).Ticks : 0);
            if (key == checkFor) return; checkFor = key;
            var asked = U.Lines(sw).Select(l => Regex.Replace(l.Trim('﻿').Trim(), @"\s*\(from its launcher\)\s*$", "")).Where(l => Regex.IsMatch(l, @"^[A-Z0-9_]+=") && !Regex.IsMatch(l, @"^[A-Z0-9_]*(PATH|DIR|FILE|HOME)=|=[A-Za-z]:\\")).ToList();
            var log = runDir == null ? new string[0] : File.ReadLines(Path.Combine(runDir, "game-log.txt")).Take(5000).ToArray();
            // the log's own summary lines ("upscaling   DLSS ...", "frame cap   60", ...) and any line naming the topic
            Func<string, string> fromLog = rx => string.Join("  |  ", log.Where(l => Regex.IsMatch(l, rx, RegexOptions.IgnoreCase)).Select(l => Regex.Replace(Regex.Replace(l.Trim(), @"^\S+\s+\S+\s+(INFO|WARN|DEBUG)\s+[\w:]+:\s*", ""), @"\s{2,}", "  ")).Distinct().Take(2));
            string L(string l) => Regex.Replace(Regex.Replace(l.Trim(), @"^\S+\s+\S+\s+(INFO|WARN|DEBUG|ERROR)\s+[\w:]+:\s*", ""), @"\s{2,}", "  ");
            // the first line matching rx (lines matching prefer first, if any); quoted around the match, not the whole line
            string First(string rx, string not = null, string prefer = null)
            {
                Func<string, bool> okL = x => Regex.IsMatch(x, rx, RegexOptions.IgnoreCase) && (not == null || !Regex.IsMatch(x, not, RegexOptions.IgnoreCase));
                var l = (prefer == null ? null : log.FirstOrDefault(x => okL(x) && Regex.IsMatch(x, prefer, RegexOptions.IgnoreCase))) ?? log.FirstOrDefault(okL); if (l == null) return "";
                var t = L(l); var mm = Regex.Match(t, rx, RegexOptions.IgnoreCase); if (t.Length <= 170 || !mm.Success) return t;
                int a0 = Math.Max(0, mm.Index - 70); return (a0 > 0 ? "…" : "") + t.Substring(a0, Math.Min(170, t.Length - a0)) + (a0 + 170 < t.Length ? "…" : "");
            }
            string val(List<string> a) => string.Join(" ", a.Select(l => l.Substring(l.IndexOf('=') + 1).Trim().ToLowerInvariant()));
            var rows = new List<CmpRow>();
            Action<string, string, string, Func<string, string, bool?>> add = (name, keyRx, said, judge) =>
            {
                var a = asked.Where(l => Regex.IsMatch(l.Split('=')[0], keyRx)).ToList(); string status, color;
                if (said == "") { status = a.Count > 0 ? "can't tell: not in the log" : "–"; color = a.Count > 0 ? "#FFB36B" : "#877D98"; }
                else
                {
                    var ok = judge(val(a), said.ToLowerInvariant());
                    if (ok == null) { status = a.Count > 0 ? "see the log" : "the build's default"; color = "#ADA4BC"; }
                    else { status = ok.Value ? "yes" : "NO: check the log"; color = ok.Value ? "#4FD1C5" : "#FF8A8A"; }
                }
                rows.Add(new CmpRow { Name = name, A = a.Count > 0 ? string.Join(", ", a) : "–", B = said == "" ? "–" : said, Diff = status, DiffColor = Brush(color) });
            };
            // upscaler and ray reconstruction: the game says ray_reconstruction=true/false, or names its upscaler
            add("Upscaler / RR", @"UPSCAL|DLSS|_RR\b|RAY_?RECON|FSR|XESS", First(@"ray_?reconstruction\s*=|ray reconstruction|^\s*upscaling\s{2,}|upscal(er|ing)\s*[=:]", @"shader|replac", @"ray_?reconstruction\s*=\s*true"),
                (v, lo) => v.Contains("rr") ? Regex.IsMatch(lo, @"ray_?reconstruction\s*=\s*true|ray reconstruction") && !Regex.IsMatch(lo, @"ray_?reconstruction\s*=\s*false") : v.Contains("dlss") ? lo.Contains("dlss") : v.Contains("fsr") ? lo.Contains("fsr") : (bool?)null);
            // frame cap: "a cap of 30 frames a second: made 60", "frame cap 60", ...
            add("Frame cap", @"CAP|FPS_?LIMIT|MAX_?FPS|FRAME_?RATE|FRAME_?PACING", First(@"frames a second|frame ?cap|fps cap|fps limit|frame limit|frame_?rate"),
                (v, lo) => { var n = Regex.Match(v, @"\d+"); return n.Success ? Regex.IsMatch(lo, @"\b" + n.Value + @"\b") : (bool?)null; });
            add("Motion blur", @"BLUR", First(@"motion ?blur"), (v, lo) => v == "" ? (bool?)null : (v == "0" || v == "off" || v == "false") ? Regex.IsMatch(lo, @"\b(off|disabled|false|0)\b") : Regex.IsMatch(lo, @"\b(on|enabled|true|1)\b"));
            // picture size: the drawn size against the output size gives the scale (0.6667 = 1712x960 of 2560x1440)
            add("Picture size", @"RESOLUTION|SCALE|RENDER_?SCALE", First(@"output\s*=\s*\d+x\d+|^\s*display\s{2,}|drawn at \d+\s*[x×]\s*\d+", null, @"ray_?reconstruction\s*=\s*true"),
                (v, lo) =>
                {
                    var sizes = Regex.Matches(lo, @"(\d{3,4})\s*[x×]\s*(\d{3,4})").Cast<Match>().Select(m => double.Parse(m.Groups[1].Value)).ToList();
                    var sc = Regex.Match(v, @"0?\.\d+|1(\.0+)?\b");
                    if (sc.Success && sizes.Count >= 2) { double want = double.Parse(sc.Value, System.Globalization.CultureInfo.InvariantCulture); double got = sizes.Min() / sizes.Max(); return Math.Abs(got - want) < 0.02; }
                    return sc.Success || sizes.Count == 0 ? (bool?)null : true;
                });
            table.ItemsSource = rows; E<ItemsControl>("PlayCheck").ItemsSource = rows; TB("PlayCheckNote").Text = runDir == null ? "No game log was kept for its newest test, so nothing can be checked." : "What its newest test asked for, and whether the game's own log shows it took effect. Hover a row for the log line.";
            note.Text = $"{Shown(row.Key)} ({row.Build}), its newest run" + (runDir == null ? ": no game log was kept for it, so nothing can be checked." : ". Mark another build A on the leaderboard to check that one instead.");
        }
    }
}
