// The COMMUNITY tab (Benchmark page): this PC against others with the same graphics card, and the fastest builds on
// that card, from the community board (Community.Board; the website shows the same rows). Read when the tab is opened.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ltl
{
    public partial class MainUi
    {
        public const string CommunitySite = "https://superplasmapanda.github.io/Leonida-Test-Lab/";
        bool communityBusy;

        void ShowCommunity()
        {
            var box = (StackPanel)win.FindName("CommunityBox"); if (box == null || communityBusy) return;
            communityBusy = true; box.Children.Clear(); box.Children.Add(Tx("Reading the community board...", 13, Txt2C));
            System.Threading.Tasks.Task.Run(() =>
            {
                object rows = null; string when = null, gpu = null; var mine = new List<object>();
                try
                {
                    rows = Community.Board(out when);
                    try { gpu = Convert.ToString(Report.Hardware()["gpu"]); } catch { }
                    if (Directory.Exists(Community.Sent)) foreach (var f in Directory.GetFiles(Community.Sent, "*.json")) { try { mine.Add(Json.Parse(U.Read(f))); } catch { } }
                }
                catch (Exception e) { Diagnostics.Log("community tab", e); }
                win.Dispatcher.BeginInvoke(new Action(() => { communityBusy = false; FillCommunity(box, rows as List<object>, when, gpu, mine); }));
            });
        }

        void FillCommunity(StackPanel box, List<object> rows, string when, string gpu, List<object> mine)
        {
            box.Children.Clear();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var acts = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(acts, Dock.Right);
            acts.Children.Add(Flat("Refresh", "\uE72C", ShowCommunity));
            acts.Children.Add(Flat("Open the website", "\uE774", () => U.Open(CommunitySite), "Every card, CPU and build: " + CommunitySite));
            head.Children.Add(acts);
            head.Children.Add(Tx(gpu == null ? "Community board" : "Community board · your card: " + gpu, 15, TxtC, FontWeights.SemiBold));
            box.Children.Add(head);
            if (!Community.On) box.Children.Add(Note("Your results aren't shared. To add them: Settings > Share my benchmark results, then Run a test > Community test (no frame cap)."));
            if (rows == null) { box.Children.Add(Note("The board can't be reached right now, and none was kept from before.")); return; }
            if (when != "now") box.Children.Add(Note("Offline: the board as it was on " + when + "."));
            var board = Community.Group(rows);
            var card = board.Where(r => gpu != null && string.Equals(Convert.ToString(r.Key["gpu"]), gpu, StringComparison.OrdinalIgnoreCase)).ToList();

            // you against others with your card: each setup you shared
            var you = mine.GroupBy(m => string.Join("\u0001", Community.Setup.Select(k => Json.S(m, k) ?? ""))).ToList();
            box.Children.Add(Tx("YOUR PC AGAINST OTHERS WITH YOUR CARD", 11, Txt3C, FontWeights.SemiBold));
            if (you.Count == 0) box.Children.Add(Note("Nothing shared from this PC yet."));
            foreach (var g in you)
            {
                var f = g.First(); double myFps = Community.Median(g.Select(m => Json.N(m, "fps_median") ?? 0));
                var same = card.FirstOrDefault(r => Community.Setup.All(k => (Json.S(r.Key, k) ?? "") == (Json.S(f, k) ?? "")));
                var what = $"{Json.S(f, "build_name")} {Json.S(f, "build_version")} ({Json.S(f, "test")}, {Json.S(f, "width")}x{Json.S(f, "height")} DLSS {Json.S(f, "dlss_mode")}{(Json.B(f, "rr") ? " + RR" : "")})";
                var text = same == null ? $"You: {myFps:0.0} fps on {what}. Not on the board yet (it refreshes every 5 minutes)."
                    : $"You: {myFps:0.0} fps on {what}. {same.Pcs} PC{(same.Pcs == 1 ? "" : "s")} with this card (yours included): middle {same.Fps:0.0}, range {same.FpsMin:0.0} to {same.FpsMax:0.0}.";
                box.Children.Add(Note(text, TxtC));
            }

            // the fastest builds on your card (each build's best setup, by its middle PC)
            box.Children.Add(Tx("FASTEST BUILDS ON YOUR CARD", 11, Txt3C, FontWeights.SemiBold)); ((FrameworkElement)box.Children[box.Children.Count - 1]).Margin = new Thickness(0, 14, 0, 4);
            if (card.Count == 0) { box.Children.Add(Note(gpu == null ? "Your graphics card couldn't be read." : "No results for this card yet.")); return; }
            var grid = new Grid(); foreach (var w in new[] { 2.4, 1.6, 0.8, 0.8, 0.6, 1.0 }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
            void cell(int r, int c, string t, string col = TxtC, bool bold = false) { var x = Tx(t, 12.5, col, bold ? FontWeights.SemiBold : FontWeights.Normal); x.Margin = new Thickness(0, 3, 8, 3); Grid.SetRow(x, r); Grid.SetColumn(x, c); grid.Children.Add(x); }
            grid.RowDefinitions.Add(new RowDefinition()); int ri = 0;
            foreach (var (h, c) in new[] { ("BUILD", 0), ("SETUP", 1), ("FPS", 2), ("1% LOW", 3), ("PCS", 4), ("RANGE", 5) }) cell(0, c, h, Txt3C, true);
            foreach (var r in card.GroupBy(r => Json.S(r.Key, "build_name") + " " + Json.S(r.Key, "build_version")).Select(g => g.OrderByDescending(x => x.Pcs).ThenByDescending(x => x.Fps).First()).OrderByDescending(r => r.Fps).Take(30))
            {
                grid.RowDefinitions.Add(new RowDefinition()); ri++;
                cell(ri, 0, Json.S(r.Key, "build_name") + " " + Json.S(r.Key, "build_version"), TxtC, true);
                cell(ri, 1, $"{Json.S(r.Key, "test")}, {Json.S(r.Key, "height")}p {Json.S(r.Key, "dlss_mode")}{(Json.S(r.Key, "rr") == "true" ? " + RR" : "")}", Txt2C);
                cell(ri, 2, r.Fps.ToString("0.0", U.Inv), AccC, true); cell(ri, 3, r.Low1.ToString("0.0", U.Inv)); cell(ri, 4, r.Pcs.ToString()); cell(ri, 5, $"{r.FpsMin:0.0} to {r.FpsMax:0.0}", Txt2C);
            }
            box.Children.Add(grid);
            box.Children.Add(Note("Each number is the middle PC (each PC's own middle run first), never the best one. Only fair, uncapped runs are on the board."));
        }

        static TextBlock Note(string text, string color = Txt2C) => new TextBlock { Text = text, FontSize = 13, Foreground = Brush(color), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
    }
}
