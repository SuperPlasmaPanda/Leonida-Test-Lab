// The window's own record of what went wrong:
//   Trail      the last 20 buttons pressed (written with each window error, so an error says what led to it)
//   WindowError one line in window-errors.txt, with the trail
//   ErrorsSinceSeen  window errors written since the person last looked (a small warning on start)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ltl
{
    public partial class MainUi
    {
        static readonly Queue<string> trail = new Queue<string>();
        internal static string Trail() { lock (trail) return string.Join(" > ", trail); }
        static void TrackClicks()
        {
            EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = s as FrameworkElement; string name = (b as ContentControl)?.Content as string ?? (b?.ToolTip as string)?.Split('\n')[0] ?? b?.Name ?? b?.GetType().Name;
                if (string.IsNullOrWhiteSpace(name)) name = b?.GetType().Name ?? "?"; if (name.Length > 40) name = name.Substring(0, 40) + "…";
                lock (trail) { trail.Enqueue($"{DateTime.Now:HH:mm:ss} {name}"); while (trail.Count > 20) trail.Dequeue(); }
            }), true);
        }
        internal static void WindowError(string what)
        {
            U.Log(Lab.R("window-errors.txt"), DateTime.Now.ToString("s") + " " + what + (Trail() != "" ? "\r\n    last buttons: " + Trail() : ""));
            System.Threading.Tasks.Task.Run(() => BugReport.FromLabError(what));   // (only when the person turned bug reports on)
        }
        // Error lines (each starts with a date) written since the person last saw them; Seen marks them seen.
        static int ErrorsSinceSeen(out long size)
        {
            var f = Lab.R("window-errors.txt"); size = File.Exists(f) ? new FileInfo(f).Length : 0;
            long seen; long.TryParse(Lab.Get("WindowErrorsSeen", "0"), out seen); if (seen > size) seen = 0;   // (the log was started again)
            if (size <= seen) return 0;
            try { using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { fs.Seek(seen, SeekOrigin.Begin); return new StreamReader(fs).ReadToEnd().Split('\n').Count(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\d{4}-\d\d-\d\dT")); } } catch { return 0; }
        }
        // On start: a small warning when the window wrote errors since last time (click: read them; they count as seen).
        void ErrorsWarning()
        {
            int n = ErrorsSinceSeen(out var size); if (n == 0) return;
            Toast($"{n} window error{(n == 1 ? "" : "s")} since last time", "Written to window-errors.txt. Click to read", WarnC, () => { Lab.Set("WindowErrorsSeen", size.ToString()); ShowLabText("Window errors", () => string.Join("\r\n", U.Tail(Lab.R("window-errors.txt"), 300))); });
        }
    
        // Bug reports, for Settings > Show me: what waits, what was sent, where they go.
        static string ReportsText()
        {
            var o = new List<string> { "Bug reports are " + (BugReport.On ? "ON" : "OFF") + ". Relay: " + (BugReport.Relay == "" ? "not set yet (reports wait in the outbox)" : BugReport.Relay) + $". Sent today: {BugReport.SentToday()} of {BugReport.MaxPerDay}.", "" };
            foreach (var d in new[] { BugReport.Outbox, BugReport.Sent })
            {
                var files = Directory.Exists(d) ? Directory.GetFiles(d, "*.json").OrderByDescending(f => f).ToList() : new List<string>();
                o.Add((d == BugReport.Outbox ? "WAITING TO BE SENT" : "SENT") + $" ({files.Count})"); o.Add("");
                foreach (var f in files.Take(30)) { o.Add("--- " + Path.GetFileName(f)); o.Add(U.Read(f)); o.Add(""); }
            }
            return string.Join("\r\n", o);
        }
        // On start, off the window's thread: send what waits, read GitHub's issues, and say which of this PC's reports were fixed.
        void ReportsOnStart() => System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                BugReport.SendPending(); BugReport.Refresh();
                foreach (var i in BugReport.FixedNews())
                    win.Dispatcher.BeginInvoke(new Action(() => Toast("A bug you reported was fixed" + (i.FixedIn != null ? " in " + i.FixedIn : ""), i.Title, GoodC, () => U.Open($"https://github.com/{BugReport.Repo}/issues/{i.Number}", ""))));
                win.Dispatcher.BeginInvoke(new Action(() => { cardsSig = null; SafeRefresh(); }));   // (a build with a confirmed bug gets its card's tag)
            }
            catch { }
        });

        // Once, the first time this Lab starts: may it send bug reports? (ReportsAsked=1 once Yes or No thanks is picked;
        // closing the window answers nothing, so it asks again next start.) Waits while a test, a warm-up or a game runs,
        // and while another of the Lab's windows is open; never in the way of the window coming up.
        Window reportsAsk;
        void AskReportsLater()
        {
            if (Lab.Get("ReportsAsked", "0") == "1" || BugReport.On) return;
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            t.Tick += (s, e) =>
            {
                if (Lab.Get("ReportsAsked", "0") == "1" || BugReport.On) { t.Stop(); return; }
                if (reportsAsk != null || Runner.Current != null || Runner.Warming != null || (playProc != null && !playProc.HasExited) || U.PlayingNow() || win.OwnedWindows.Count > 0 || !win.IsVisible || win.WindowState == WindowState.Minimized) return;
                t.Stop(); AskReports();
            };
            t.Start();
        }
        void AskReports()
        {
            var w = LabFrame("Bug reports", 460, 0, false); reportsAsk = w; w.Closed += (s, e) => reportsAsk = null;
            var sp = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            sp.Children.Add(new TextBlock { Text = "Help fix bugs?", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) });
            sp.Children.Add(new TextBlock { Text = "Send short, anonymous reports when a setting doesn't apply or the game crashes. They never hold your name, your PC's name, your folders, saves or pictures. You can change this any time in Settings.", FontSize = 12.5, Foreground = Brush(Txt2C), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            Func<string, bool, Button> btn = (text, main) => { var b = new Button { Content = text, Style = (Style)win.TryFindResource("Tool"), Height = 32, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(8, 0, 0, 0) }; if (main) { b.Background = Brush("#FFA45C"); b.Foreground = Brush("#120F18"); b.FontWeight = FontWeights.SemiBold; b.IsDefault = true; } return b; };
            var example = btn("Show me an example", false); var no = btn("No thanks", false); var yes = btn("Yes", true);
            example.Click += (s, e) => ShowLabText("An example bug report", BugReport.Sample);   // (the question stays open behind it)
            no.Click += (s, e) => { Lab.SetMany(new Dictionary<string, string> { ["ReportsAsked"] = "1", ["SendBugReports"] = "0" }); w.Close(); };
            yes.Click += (s, e) => { Lab.SetMany(new Dictionary<string, string> { ["ReportsAsked"] = "1", ["ReportsExplained"] = "1", ["SendBugReports"] = "1" }); w.Close(); System.Threading.Tasks.Task.Run(() => BugReport.SendPending()); };
            row.Children.Add(example); row.Children.Add(no); row.Children.Add(yes); sp.Children.Add(row);
            SetFrame(w, sp); w.Show(); yes.Focus();
        }
}
}
