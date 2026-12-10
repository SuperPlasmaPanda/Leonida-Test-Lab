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
        bool buildsView;

        void WireHome()
        {
            foreach (var m in new[] { "S", "X" }) E<Button>("ViewBuilds" + m).Click += (s, e) => { buildsView = true; ShowSeries(); };
            E<Button>("ViewRuns").Click += (s, e) => { buildsView = false; ShowSeries(); };
            // A card's Play button plays that build; a click anywhere else on the card shows its tests on the leaderboard.
            ui["BuildCards"].AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = Up<Button>(e.OriginalSource as DependencyObject); if (b?.Tag is string build) { e.Handled = true; PlayBuild(build); }
            }));
            ui["BuildCards"].MouseLeftButtonUp += (s, e) =>
            {
                var card = Up<Border>(e.OriginalSource as DependencyObject, x => x.Tag is string); if (card == null) return;
                buildsView = false; ShowSeries(); var box = E<TextBox>("Search" + Series); if (box != null) { box.Text = (string)card.Tag; box.Focus(); box.CaretIndex = box.Text.Length; }
            };
            E<Button>("HomePlay").Click += (s, e) => { var best = BestRow(); if (best == null) Msg("Nothing on the leaderboard yet: run a test first.", "Play"); else PlayBuild(best.Build); };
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

        void PlayBuild(string build)
        {
            var box = E<ComboBox>("BuildBox"); var items = (box.ItemsSource as IEnumerable<KnownBuild>)?.ToList() ?? new List<KnownBuild>();
            var k = items.FirstOrDefault(x => x.Name == build) ?? items.FirstOrDefault(x => string.Equals(Path.GetFileName((x.Dir ?? "").TrimEnd('\\')), build, StringComparison.OrdinalIgnoreCase));
            if (k == null) { Msg($"{build} is not in the BUILD menu, so the Test Lab does not know how to start it.", "Play"); return; }
            box.SelectedItem = k; E<Button>("BtnPlay").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        // Called on every refresh (from ShowBest), for the board shown.
        void HomeExtras(List<BoardRow> rows, BoardRow best, string m)
        {
            TB("BuildsTitle").Text = "BUILDS · SERIES " + m;
            TB("HomePlayText").Text = best != null ? "Play " + best.Build : "Play the best build";
            FillBuildCards(rows);
            ShowSay();
            ShowLive();
            FillSettingsCheck(cmp[0] ?? best);
        }

        void ShowSeries()
        {
            var m = Series;
            ui["CardBuilds"].Visibility = buildsView ? Visibility.Visible : Visibility.Collapsed;
            ui["CardS"].Visibility = !buildsView && m == "S" ? Visibility.Visible : Visibility.Collapsed; ui["CardX"].Visibility = !buildsView && m == "X" ? Visibility.Visible : Visibility.Collapsed;
            ShowBest();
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
            else if (ReferenceEquals(br, top)) text = $"Newest test: {br.Name} ({br.Build}) is the best on Series {r0.Mode}, {br.Fps} fps with a 1% low of {br.Low}.";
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
            if (row == null) { note.Text = "Mark a build A on the leaderboard (or run a test) to check its settings."; table.ItemsSource = null; checkFor = null; return; }
            var label = (row.Labels ?? "").Split('|').Where(l => l != "" && !l.EndsWith("-warm")).LastOrDefault() ?? "";
            var dir = Path.Combine(Lab.Export, row.Key);
            var runDir = Directory.Exists(dir) ? Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "game-log.txt"))).OrderByDescending(d => File.GetLastWriteTime(Path.Combine(d, "game-log.txt"))).FirstOrDefault() : null;
            var sw = Lab.R(label + "-switches.txt"); var key = label + "|" + runDir + "|" + (File.Exists(sw) ? File.GetLastWriteTimeUtc(sw).Ticks : 0);
            if (key == checkFor) return; checkFor = key;
            var asked = U.Lines(sw).Select(l => Regex.Replace(l.Trim('﻿').Trim(), @"\s*\(from its launcher\)\s*$", "")).Where(l => Regex.IsMatch(l, @"^[A-Z0-9_]+=")).ToList();
            var log = runDir == null ? new string[0] : File.ReadLines(Path.Combine(runDir, "game-log.txt")).Take(400).ToArray();
            // the log's own summary lines ("upscaling   DLSS ...", "frame cap   60", ...) and any line naming the topic
            Func<string, string> fromLog = rx => string.Join("  |  ", log.Where(l => Regex.IsMatch(l, rx, RegexOptions.IgnoreCase)).Select(l => Regex.Replace(Regex.Replace(l.Trim(), @"^\S+\s+\S+\s+(INFO|WARN|DEBUG)\s+[\w:]+:\s*", ""), @"\s{2,}", "  ")).Distinct().Take(2));
            var topics = new[]
            {
                Tuple.Create("Upscaler / RR", @"UPSCAL|DLSS|_RR\b|RAY_?RECON|FSR|XESS", @"upscal|dlss|ray reconstruction|\brr\b|fsr|xess"),
                Tuple.Create("Frame cap", @"CAP|FPS_?LIMIT|MAX_?FPS|FRAME_?PACING|VSYNC", @"frame cap|fps cap|fps limit|frame limit|frame pacing|vsync|present interval"),
                Tuple.Create("Motion blur", @"BLUR", @"motion blur|blur"),
                Tuple.Create("Ray tracing / quality", @"QUALITY|_RT\b|RAYTRAC|HWRT|PRESET", @"ray trac|hwrt|quality|preset"),
                Tuple.Create("Picture size", @"RESOLUTION|SCALE|RENDER_?SCALE|WIDTH|HEIGHT", @"^\s*display\s{2,}|resolution|render scale"),
            };
            var rows = new List<CmpRow>();
            foreach (var t in topics)
            {
                var a = asked.Where(l => Regex.IsMatch(l.Split('=')[0], t.Item2)).ToList(); var said = fromLog(t.Item3);
                string status, color;
                if (said == "") { status = a.Count > 0 ? "can't tell: not in the log" : "–"; color = a.Count > 0 ? "#FFB36B" : "#877D98"; }
                else if (a.Count == 0) { status = "the build's default"; color = "#ADA4BC"; }
                else
                {
                    // each asked value should appear in what the log says (on/off and numbers; "rr" as ray reconstruction)
                    bool ok = a.All(l =>
                    {
                        var v = l.Substring(l.IndexOf('=') + 1).Trim().ToLowerInvariant(); if (v == "") return true;
                        var lo = said.ToLowerInvariant();
                        if (Regex.IsMatch(v, @"rr\b") && !Regex.IsMatch(lo, @"ray reconstruction|\brr\b")) return false;
                        if ((v == "0" || v == "off" || v == "false") && Regex.IsMatch(t.Item1, "blur")) return Regex.IsMatch(lo, @"\b(off|disabled|0)\b");
                        foreach (Match n in Regex.Matches(v, @"\d+(\.\d+)?")) if (!lo.Contains(n.Value)) return false;
                        return true;
                    });
                    status = ok ? "yes" : "NO: check the log"; color = ok ? "#4FD1C5" : "#FF8A8A";
                }
                rows.Add(new CmpRow { Name = t.Item1, A = a.Count > 0 ? string.Join(", ", a) : "–", B = said == "" ? "–" : said, Diff = status, DiffColor = Brush(color) });
            }
            table.ItemsSource = rows;
            note.Text = $"{Shown(row.Key)} ({row.Build}), its newest run" + (runDir == null ? ": no game log was kept for it, so nothing can be checked." : ". Mark another build A on the leaderboard to check that one instead.");
        }
    }
}
