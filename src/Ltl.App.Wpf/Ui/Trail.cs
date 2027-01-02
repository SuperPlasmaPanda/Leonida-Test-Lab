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
        // Something could not be saved because the drive is full: no mistake of the Lab's, and the person has to know. Said once a minute.
        DateTime fullSaid;
        internal bool FullDrive(Exception e)
        {
            if (!DiskRoom.Full(e)) return false; if (DateTime.UtcNow - fullSaid < TimeSpan.FromMinutes(1)) return true;
            fullSaid = DateTime.UtcNow; Toast("The drive is full", "The Test Lab can't save its settings, notes or results until there is room. Click to clean up space", BadC, () => CleanupDialog(null), 30); return true;
        }
        internal static void WindowError(string what)
        {
            U.Log(Lab.R("window-errors.txt"), DateTime.Now.ToString("s") + " " + what + (Trail() != "" ? "\r\n    last buttons: " + Trail() : ""));
            System.Threading.Tasks.Task.Run(() => { BugReport.FromLabError(what); Stats.Problem("lab error", (what ?? "").Split('\n')[0], null); });   // (only when the person turned bug reports / stats on)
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
    
        // On start, off the window's thread: send what waits, read GitHub's issues, and say which of this PC's reports were fixed.
        void ReportsOnStart() => System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                Community.LookForWaiting(); Community.SendPending(); BugReport.SendPending(); Stats.SendPending(); BugReport.Refresh();
                foreach (var i in BugReport.FixedNews())
                    win.Dispatcher.BeginInvoke(new Action(() => Toast(BugReport.FixedWords(i).Head, BugReport.FixedWords(i).Text, GoodC, () => U.Open($"https://github.com/{BugReport.Repo}/issues/{i.Number}", ""), 60)));
                win.Dispatcher.BeginInvoke(new Action(() => { cardsSig = null; SafeRefresh(); }));   // (a build with a confirmed bug gets its card's tag)
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        });

        // Once, the first time this Lab starts: may it send bug reports? (ReportsAsked=1 once Yes or No thanks is picked;
        // closing the window answers nothing, so it asks again next start.) Waits while a test, a warm-up or a game runs,
        // and while another of the Lab's windows is open; never in the way of the window coming up.
        Window reportsAsk;
        // (stats: asked once of a person who already said yes to bug reports; one who said no is not asked again)
        static bool NeedReportsAsk => Lab.Get("ReportsAsked", "0") != "1" && !BugReport.On;
        static bool NeedStatsAsk => !Report.Preview && BugReport.On && Lab.Get("StatsAsked", "0") != "1" && !Stats.On;
        // (more in a crash report: asked once of a person whose yes was to a few log lines)
        static bool NeedFullAsk => BugReport.On && (!BugReport.Full ? Lab.Get("ReportsFullAsked", "0") != "1" : !BugReport.More && Lab.Get("ReportsMoreAsked", "0") != "1");   // (and once more in 4.0, of a person whose yes was to 3.1.0's list)
        // Bug reports are asked about once there is something to report: a game that crashed, or a mistake in the Lab itself. (looked at once a minute)
        long wrongAt = long.MinValue; bool wrong;
        bool SomethingWrong()
        {
            if (wrong || wrongAt != long.MinValue && Environment.TickCount64 - wrongAt < 60000) return wrong; wrongAt = Environment.TickCount64;
            try { wrong = File.Exists(Lab.R("window-errors.txt")) || Directory.EnumerateFiles(Lab.Results, "*-crash.txt").Any() || Directory.Exists(Lab.R("play")) && Directory.EnumerateFiles(Lab.R("play"), "*crash.txt", SearchOption.AllDirectories).Any(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return wrong;
        }
        // Nothing going on that a question would be in the way of.
        bool CanAsk => reportsAsk == null && Runner.Current == null && Runner.Warming == null && !GameOn && win.OwnedWindows.Count == 0 && win.IsVisible && win.WindowState != WindowState.Minimized;
        // Once a Community test is there that could be shared: may they be? (ShareResults is written by the answer; closing the window
        // answers nothing, so it asks again next start.) A copy under test never asks, and so never shares.
        void AskShareLater()
        {
#if !TESTCOPY
            if (Community.Answered || Environment.GetEnvironmentVariable("LTL_PREVIEW") != null) return;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            t.Tick += (s, e) => StandstillWatch.While("the question about sharing", () =>
            {
                if (Community.Answered) { t.Stop(); return; }
                if (Community.SomethingWaits && CanAsk) { t.Stop(); AskShare(); }
            });
            t.Start();
#endif
        }
        void AskReportsLater()
        {
            if (!NeedReportsAsk && !NeedStatsAsk && !NeedFullAsk) return;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            t.Tick += (s, e) => StandstillWatch.While("the question about bug reports", () =>
            {
                if (!NeedReportsAsk && !NeedStatsAsk && !NeedFullAsk) { t.Stop(); return; }
                if (NeedReportsAsk && !Report.Preview && !SomethingWrong()) return;   // (a preview is there to be reported on: asked at its start)
                if (!CanAsk) return;
                t.Stop(); if (NeedReportsAsk) AskReports(); else if (NeedFullAsk) AskFullReports(); else AskStats();
            });
            t.Start();
        }
    }
}
