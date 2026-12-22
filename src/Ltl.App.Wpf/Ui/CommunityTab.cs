// The COMMUNITY tab (Benchmark page): the community leaderboard, one row per build and PC setup (graphics card AND
// processor: on a CPU-bound build the processor decides the fps), sortable by any column, with what held each back.
// From the community board (Community.Board; the website shows the same rows). Read when the tab is opened.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ltl
{
    public partial class MainUi
    {
        public const string CommunitySite = "https://leonidatestlab.online/";
        bool communityBusy;
        List<object> commRows, commMine; string commWhen, commGpu, commCpu;
        string commScope = "all", commTest = "deck-spin", commSort = "fps"; bool commDesc = true; readonly HashSet<string> commOpen = new HashSet<string>();   // (commOpen: the rows opened to their runs)

        void ShowCommunity()
        {
            var box = (StackPanel)win.FindName("CommunityBox"); if (box == null || communityBusy) return;
            communityBusy = true; box.Children.Clear(); box.Children.Add(Tx("Reading the community board...", 13, Txt2C));
            System.Threading.Tasks.Task.Run(() =>
            {
                object rows = null; string when = null, gpu = null, cpu = null; var mine = new List<object>();
                try
                {
                    rows = Community.Board(out when);
                    try { var h = Os.Pc.Hardware(); gpu = Convert.ToString(h["gpu"]); cpu = Convert.ToString(h["cpu"]); } catch { }
                    if (Directory.Exists(Community.Sent)) foreach (var f in Directory.GetFiles(Community.Sent, "*.json")) { try { mine.Add(Json.Parse(U.Read(f))); } catch { } }
                }
                catch (Exception e) { Diagnostics.Log("community tab", e); }
                win.Dispatcher.BeginInvoke(new Action(() => { communityBusy = false; commRows = rows as List<object>; commWhen = when; commGpu = gpu; commCpu = cpu; commMine = mine; FillCommunity(box); }));
            });
        }

        static bool Same(object a, string k, string v) => string.Equals(Json.S(a, k) ?? "", v ?? "", StringComparison.OrdinalIgnoreCase);
        static string SetupKey(object r) => string.Join("\u0001", Community.Setup.Select(k => Community.SetupValue(r, k)).Concat(new[] { Community.ChangeKey(r) }));

        void FillCommunity(StackPanel box)
        {
            box.Children.Clear();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var acts = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(acts, Dock.Right);
            acts.Children.Add(Flat("Refresh", "\uE72C", ShowCommunity));
            acts.Children.Add(Flat("Open the website", "\uE774", () => U.Open(CommunitySite), "The same leaderboard on the web: " + CommunitySite));
            head.Children.Add(acts);
            var seg = new StackPanel { Orientation = Orientation.Horizontal };
            var fill = Guid.NewGuid().ToString("N");   // (groups of this filling alone: by one name the choices being replaced were in them too)
            void choice(string group, string label, string value, string now, Action<string> set, string tip)
            {
                var rb = new RadioButton { Content = label, GroupName = "comm" + group + fill, Style = (Style)win.FindResource("ModeTab"), IsChecked = value == now, ToolTip = tip };
                rb.Checked += (s, e) => { set(value); FillCommunity(box); };
                seg.Children.Add(rb);
            }
            choice("test", "Deck spin", "deck-spin", commTest, v => commTest = v, "The camera turns on the deck of Jason's house");
            choice("test", "Camera flight", "camera-flight", commTest, v => commTest = v, "The camera flies a set route over the city");
            seg.Children.Add(new Border { Width = 18 });
            choice("scope", "Everyone", "all", commScope, v => commScope = v, "Every PC on the board");
            choice("scope", "My card + CPU", "pair", commScope, v => commScope = v, "PCs with your graphics card and your processor");
            choice("scope", "My card", "gpu", commScope, v => commScope = v, "PCs with your graphics card, any processor");
            choice("scope", "My CPU", "cpu", commScope, v => commScope = v, "PCs with your processor, any graphics card (what matters for a CPU-bound build)");
            head.Children.Add(seg);
            box.Children.Add(head);

            if (!Community.On) box.Children.Add(Note("Your results aren't shared. To add them: Settings > Share my benchmark results, then Run a test > Community test."));
            if (commRows == null) { box.Children.Add(Note("The board can't be reached right now, and none was kept from before.")); return; }
            if (commWhen != "now") box.Children.Add(Note("Offline: the board as it was on " + commWhen + "."));

            var inTest = commRows.Where(r => Same(r, "test", commTest)).ToList();
            bool inScope(object r) => commScope == "all" || (commScope == "pair" && Same(r, "gpu", commGpu) && Same(r, "cpu", commCpu))
                || (commScope == "gpu" && Same(r, "gpu", commGpu)) || (commScope == "cpu" && Same(r, "cpu", commCpu));
            var board = Community.Group(inTest.Where(inScope)).ToList();
            var mineKeys = new HashSet<string>(commMine.Where(m => Same(m, "test", commTest)).Select(SetupKey));

            // you against PCs like yours: the exact card + processor pair, else the same processor, else the same card (said plainly)
            foreach (var g in commMine.Where(m => Same(m, "test", commTest)).GroupBy(SetupKey))
            {
                var f = g.First(); double myFps = Data.OfRuns(g.Select(m => Json.N(m, "fps_median") ?? 0));   // (your runs as your own board shows them: their average)
                bool sameRun(object r) => new[] { "test", "save_fingerprint", "width", "height", "upscaler", "dlss_mode", "rr", "build_name", "build_version" }.All(k => (Json.S(r, k) ?? (k == "upscaler" ? "dlss" : "")) == (Json.S(f, k) ?? (k == "upscaler" ? "dlss" : "")));
                var pool = inTest.Where(sameRun).ToList();
                string like = "with your card and processor"; var peers = pool.Where(r => Same(r, "gpu", commGpu) && Same(r, "cpu", commCpu)).ToList();
                if (peers.Count < 2) { var c = pool.Where(r => Same(r, "cpu", commCpu)).ToList(); if (c.Count >= 2) { peers = c; like = "with your processor (no other PC with your exact pair yet)"; } }
                if (peers.Count < 2) { var c = pool.Where(r => Same(r, "gpu", commGpu)).ToList(); if (c.Count >= 2) { peers = c; like = "with your card (no other PC with your exact pair or processor yet)"; } }
                var what = $"{Json.S(f, "build_name")} {Json.S(f, "build_version")}";
                if (peers.Count < 2) { box.Children.Add(Note($"You: {myFps:0.0} fps on {what}. No other PC like yours has run it yet.", TxtC)); continue; }
                var fps = peers.SelectMany(Community.RunsOf).Select(r => r.Fps).ToList();
                box.Children.Add(Note($"You: {myFps:0.0} fps on {what}. {peers.Count} PCs {like}, yours included: average of their runs {Community.RunAverage(peers, "fps_median") ?? 0:0.0}, range {fps.Min():0.0} to {fps.Max():0.0}.", TxtC));
            }

            if (board.Count == 0) { box.Children.Add(Note(commScope == "all" ? "No results for this test yet." : "No PC like yours on the board for this test yet. Try Everyone.")); return; }
            Func<Community.Row, IComparable> key = commSort == "build" ? r => Json.S(r.Key, "build_name") + " " + Json.S(r.Key, "build_version")
                : commSort == "gpu" ? r => Json.S(r.Key, "gpu") : commSort == "cpu" ? r => Json.S(r.Key, "cpu") : commSort == "ram" ? r => r.Ram
                : commSort == "low" ? r => r.Low1 : commSort == "lim" ? r => r.LimitedBy ?? "" : commSort == "pcs" ? r => r.Pcs : (Func<Community.Row, IComparable>)(r => r.Fps);
            board = (commDesc ? board.OrderByDescending(key) : board.OrderBy(key)).ToList();

            var grid = new Grid(); // (a column with nothing in it is left out: no slowest-fastest with one PC a row)
            bool anyRange = board.Any(r => r.Pcs > 1), anyLim = board.Any(r => r.LimitedBy != null);
            foreach (var w in new[] { 1.5, 1.7, 1.7, 0.6, 1.3, 0.7, 0.7, anyLim ? 0.9 : 0, 0.7, anyRange ? 1.0 : 0, 0.8, 0.2 }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
            int ri = 0;
            void cell(int c, string t, string col = TxtC, bool bold = false, string tip = null) { var x = Tx(t, 12.5, col, bold ? FontWeights.SemiBold : FontWeights.Normal); x.Margin = new Thickness(0, 3, 8, 3); x.ToolTip = tip ?? t; Grid.SetRow(x, ri); Grid.SetColumn(x, c); grid.Children.Add(x); }
            grid.RowDefinitions.Add(new RowDefinition());
            foreach (var (h, c, k, tip) in new[] { ("BUILD", 0, "build", ""), ("GRAPHICS CARD", 1, "gpu", ""), ("PROCESSOR", 2, "cpu", ""), ("RAM", 3, "ram", "GB, the middle PC"), ("PICTURE", 4, "", "Size, DLSS mode, ray reconstruction"), ("MEDIAN FPS", 5, "fps", "The average of every run in the row (each run's median fps), each run once, on both systems and for both tests. Click a row to see its runs"), ("1% LOW", 6, "low", "fps of the slowest 1% of frames, the average of the row's runs"), ("HELD BACK BY", 7, "lim", "CPU: the processor was busy longer than the card each frame, so a faster card won't help. GPU: the card was. Both: about the same"), ("TESTERS", 8, "pcs", "How many people (different PCs) sent results for this row"), ("SLOWEST-FASTEST TESTER", 9, "", "The fps of the slowest and the fastest tester in this row"), ("LAB VERSION", 10, "", "The Test Lab version the testers measured with") }.Where(x => (x.Item2 != 7 || anyLim) && (x.Item2 != 9 || anyRange)))
            {
                var on = k != "" && commSort == k;
                var t = Tx(h + (on ? (commDesc ? " ↓" : " ↑") : ""), 11, on ? TxtC : Txt3C, FontWeights.SemiBold); t.Margin = new Thickness(0, 3, 8, 3); t.ToolTip = (tip == "" ? "" : tip + "\n") + (k == "" ? "" : "Click to sort");
                if (k != "") { t.Cursor = Cursors.Hand; t.MouseLeftButtonUp += (s, e) => { if (commSort == k) commDesc = !commDesc; else { commSort = k; commDesc = k == "fps" || k == "low" || k == "pcs" || k == "ram"; } FillCommunity(box); }; }
                Grid.SetColumn(t, c); grid.Children.Add(t);
            }
            foreach (var r in board.Take(300))
            {
                grid.RowDefinitions.Add(new RowDefinition()); ri++; int firstCell = grid.Children.Count;
                bool you = mineKeys.Contains(SetupKey(r.Key));
                cell(0, Json.S(r.Key, "build_name") + " " + Json.S(r.Key, "build_version") + (you ? "  · you" : ""), you ? AccC : TxtC, true);
                { var last = (FrameworkElement)grid.Children[grid.Children.Count - 1]; grid.Children.Remove(last); var sm = SystemMark(Community.SystemOf(r.Key)); var nl = new DockPanel { Margin = ((TextBlock)last).Margin }; ((TextBlock)last).Margin = new Thickness(0); DockPanel.SetDock(sm, Dock.Left); nl.Children.Add(sm); nl.Children.Add(last); Grid.SetRow(nl, ri); Grid.SetColumn(nl, 0); grid.Children.Add(nl); }
                if (Community.ChangesText(r.Key) is string changed) ChangesMark(grid, ri, changed);
                cell(1, Json.S(r.Key, "gpu")); cell(2, Json.S(r.Key, "cpu"));
                cell(3, double.IsNaN(r.Ram) ? "" : r.Ram.ToString("0", U.Inv), Txt2C);
                var ups = Upscale.Name(Json.S(r.Key, "upscaler") ?? "dlss");
                cell(4, $"{Json.S(r.Key, "height")}p {(ups == "DLSS" ? "" : ups + " ")}{Json.S(r.Key, "dlss_mode")}{(Json.S(r.Key, "rr") == "true" ? " + RR" : "")}", Txt2C, false, $"{Json.S(r.Key, "width")}x{Json.S(r.Key, "height")}, {ups} {Json.S(r.Key, "dlss_mode")}{(Json.S(r.Key, "rr") == "true" ? ", ray reconstruction on" : "")}");
                cell(5, r.Fps.ToString("0.0", U.Inv), AccC, true); cell(6, r.Low1.ToString("0.0", U.Inv));
                if (anyLim) cell(7, r.LimitedBy ?? "-", Txt2C); cell(8, r.Pcs.ToString()); if (anyRange) cell(9, r.Pcs > 1 ? $"{r.FpsMin:0.0} to {r.FpsMax:0.0}" : "", Txt2C); cell(10, string.IsNullOrEmpty(r.LabVersions) ? "-" : r.LabVersions, Txt2C);
                // a click on the row opens it to every run behind its average, newest first (and closes it again)
                var rowKey = SetupKey(r.Key) + "\u0001" + Json.S(r.Key, "gpu") + "\u0001" + Json.S(r.Key, "cpu"); bool open = commOpen.Contains(rowKey);
                for (int ci = firstCell; ci < grid.Children.Count; ci++)
                {
                    var fe = (FrameworkElement)grid.Children[ci]; fe.Cursor = Cursors.Hand;
                    fe.MouseLeftButtonUp += (s, e) => { if (!commOpen.Remove(rowKey)) commOpen.Add(rowKey); FillCommunity(box); };
                }
                cell(11, open ? "\u25B4" : "\u25BE", Txt3C, false, open ? "Close" : $"Show its {r.RunList.Count} run{(r.RunList.Count == 1 ? "" : "s")}");
                if (open) foreach (var run in r.RunList.OrderByDescending(x => x.At ?? "", StringComparer.Ordinal))
                {
                    grid.RowDefinitions.Add(new RowDefinition()); ri++;
                    var when = DateTime.TryParse(run.At, U.Inv, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at.ToLocalTime().ToString("d MMM yyyy, HH:mm", U.Inv) : "";
                    cell(0, "      " + (when == "" ? "a run" : when), Txt2C, false, "One run of this row");
                    cell(1, "PC " + run.Pc + (run.Of > 1 ? $" (its {run.Of} runs as one number: this board was read before it listed each run)" : ""), Txt3C, false, "The PC's short code on the board: the same code is the same PC");
                    cell(5, run.Fps.ToString("0.0", U.Inv), Txt2C); cell(6, run.Low1?.ToString("0.0", U.Inv) ?? "-", Txt2C); cell(10, string.IsNullOrEmpty(run.LabVersion) ? "-" : run.LabVersion, Txt3C);
                }
            }
            box.Children.Add(grid);
            box.Children.Add(Note("One row per build and PC setup (graphics card and processor). Each number is the average of every run in the row, and each run counts once. Click a row to see its runs. Only fair, uncapped runs are on the board."));
        }

        // The * after a build that ran with settings changed from its defaults: a click (or Enter) opens the list of them.
        void ChangesMark(Grid grid, int row, string text)
        {
            var name = grid.Children.OfType<TextBlock>().Last(); grid.Children.Remove(name);
            var star = Tx(" *", 12.5, AccC, FontWeights.Bold); star.Cursor = Cursors.Hand; star.ToolTip = "Changed from the build's defaults: click to see what"; star.Focusable = true;
            var list = new TextBlock { Text = text.Replace(": ", ":\n").Replace("; ", "\n"), FontSize = 12.5, Foreground = Brush(Txt2C), TextWrapping = TextWrapping.Wrap, MaxWidth = 360 };
            var pop = new Popup { PlacementTarget = star, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
                Child = new Border { Background = Brush(RaisedC), BorderBrush = Brush(LineC), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Child = list } };
            star.MouseLeftButtonUp += (s, e) => pop.IsOpen = !pop.IsOpen;
            star.KeyUp += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) pop.IsOpen = !pop.IsOpen; };
            name.ToolTip = text;
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = name.Margin }; name.Margin = new Thickness(0); line.Children.Add(name); line.Children.Add(star); line.Children.Add(pop);
            Grid.SetRow(line, row); Grid.SetColumn(line, 0); grid.Children.Add(line);
        }

        static TextBlock Note(string text, string color = Txt2C) => new TextBlock { Text = text, FontSize = 13, Foreground = Brush(color), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
    }
}
