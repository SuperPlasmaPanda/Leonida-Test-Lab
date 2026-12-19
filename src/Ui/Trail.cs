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
        internal static void WindowError(string what) => U.Log(Lab.R("window-errors.txt"), DateTime.Now.ToString("s") + " " + what + (Trail() != "" ? "\r\n    last buttons: " + Trail() : ""));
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
    }
}
