// Play, the launcher side: what other launchers show next to Play (DESIGN.md has the list).
//   last played, total time, how the last sessions ended; a summary after each session
//   a check before Play (warnings only); pin and notes; shader cache; desktop shortcut; changelog; update; controller
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ltl
{
    public class PlaySession { public string Build, System; public DateTime Start; public int Secs, Code; public string End; public bool Ok => PlayRecord.NormalEnd(Code); }

    public partial class MainUi
    {
        // ---------------- sessions: Results\Internal\play-sessions.csv, one line a session ----------------
        static string SessionsFile => Lab.R("play-sessions.csv");
        internal static void SaveSession(string build, DateTime start, int secs, int code, string end)
        {
            try
            {
                var f = SessionsFile; bool fresh = !File.Exists(f);
                // (3.0: a column for the system; a file from before gets it in its first line, its old sessions count as Windows ones)
                if (!fresh) { var all = File.ReadAllText(f); int nl = all.IndexOf('\n'); var head = (nl < 0 ? all : all.Substring(0, nl)).TrimEnd('\r'); if (!head.EndsWith(",system")) File.WriteAllText(f, head + ",system" + (nl < 0 ? "\r\n" : all.Substring(nl).StartsWith("\n") && nl > 0 && all[nl - 1] == '\r' ? "\r" + all.Substring(nl) : all.Substring(nl))); }
                File.AppendAllText(f, (fresh ? "build,start,seconds,exit_code,end,system\r\n" : "") + string.Join(",", new[] { U.CsvField(build), start.ToString("s"), secs.ToString(), code.ToString(), (end ?? "").Replace(",", ";"), Community.OwnSystem }) + "\r\n");
            }
            catch { }
        }
        List<PlaySession> sessions; DateTime sessionsAt;
        List<PlaySession> Sessions()
        {
            var f = SessionsFile; var t = File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue;
            if (sessions != null && t == sessionsAt) return sessions;
            var list = new List<PlaySession>();
            try
            {
                foreach (var r in U.Csv(f))
                {
                    DateTime.TryParse(r.Get("start"), out var st); int.TryParse(r.Get("seconds"), out var s); int.TryParse(r.Get("exit_code"), out var c);
                    list.Add(new PlaySession { Build = r.Get("build"), System = r.Get("system") is { Length: > 0 } sy ? sy : "windows", Start = st, Secs = s, Code = c, End = r.Get("end") });
                }
            }
            catch { }
            sessionsAt = t; return sessions = list;
        }
        static string Dur(int secs) => secs >= 3600 ? $"{secs / 3600} h {secs % 3600 / 60} min" : secs >= 60 ? $"{secs / 60} min" : $"{secs} s";
        static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            return d.TotalMinutes < 2 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago" : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago" : d.TotalDays < 2 ? "yesterday" : d.TotalDays < 30 ? $"{(int)d.TotalDays} days ago" : t.ToString("d MMM");
        }

        // Called on the UI thread when a game started with Play closes.
        internal void PlayClosed(string build, DateTime start, int secs, int code, string end, string logFile)
        {
            OverlayStop();
            SaveSession(build, start, secs, code, end); sessions = null;
            if (Lab.Get("RestorePlay", "1") == "1" && win.WindowState == WindowState.Minimized) { win.WindowState = WindowState.Normal; win.Activate(); }
            bool ok = PlayRecord.NormalEnd(code);
            Toast($"Played {U.Pretty(build)[0]} for {Dur(secs)}", ok ? "Closed normally" : Regex.Replace(end ?? "", @"^Ended after [0-9:]+ with ", "Ended with "), ok ? GoodC : BadC,
                () => { if (logFile != null && File.Exists(logFile)) ShowLabText("Play log: " + U.Pretty(build)[0], () => string.Join("\r\n", U.Tail(logFile, 400))); });
            playMoreSig = null;
        }

        // On opening: the last build played, one click to pick it.
        bool continueShown;
        void ContinueToast()
        {
            if (continueShown) return; continueShown = true;
            var last = Sessions().OrderByDescending(s => s.Start).FirstOrDefault(); if (last == null || FindBuild(last.Build) == null) return;
            Toast($"Continue: {U.Pretty(last.Build)[0]}", $"Last played {Ago(last.Start)} for {Dur(last.Secs)}", AccC, () => { if (!playMode) E<RadioButton>("ModePlay").IsChecked = true; playPick = last.Build; playPicked = true; ShowBest(); });
        }

        // ---------------- the hero's extra lines and tools row ----------------
        TextBlock playMeta, playWarn; WrapPanel playTools; TextBox playNote; string playMoreSig;
        void EnsurePlayMore()
        {
            if (playMeta != null) return;
            var stat = TB("PlayStat"); var heroStack = (StackPanel)stat.Parent;
            playMeta = new TextBlock { FontSize = 12, Foreground = Brush("#D9D2E2"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            heroStack.Children.Insert(heroStack.Children.IndexOf(stat) + 1, playMeta);
            var big = (FrameworkElement)ui["PlayBig"]; if (big.Parent is Grid row) big = row;   // (Play sits in a row with Warm up)
            playWarn = new TextBlock { FontSize = 11, Foreground = Brush(WarnC), Margin = new Thickness(0, 10, 0, -8), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            heroStack.Children.Insert(heroStack.Children.IndexOf(big), playWarn);
            var hero = (FrameworkElement)ui["PlayHero"]; var outer = (StackPanel)hero.Parent;
            playTools = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            outer.Children.Insert(outer.Children.IndexOf(hero) + 1, playTools);
            playNote = new TextBox { Background = Brush(SurfC), Foreground = Brush(TxtC), CaretBrush = Brush(TxtC), BorderThickness = new Thickness(0), FontSize = 12, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 34, Visibility = Visibility.Collapsed, ToolTip = "Your notes for this build (saved as you leave the box)" };
            playNote.LostFocus += (s, e) => { if (playNote.Tag is string b) { KeepNote(b); if (playNote.Text.Trim() == "") playNote.Visibility = Visibility.Collapsed; } };
            // (closing the window raises no LostFocus: a note being typed is kept then too)
            win.Closing += (s, e) => { if (playNote.IsKeyboardFocusWithin && playNote.Tag is string b) KeepNote(b); };
            outer.Children.Insert(outer.Children.IndexOf(playTools) + 1, playNote);
        }

        // A note is one line of Settings.txt: a new line in it is written \n and a \ is written \\ (an older note's single \ stays one).
        void KeepNote(string build) => Lab.Set("Note:" + build, playNote.Text.Replace("\r", "").Replace("\\", "\\\\").Replace("\n", "\\n"));
        static string NoteText(string kept) => Regex.Replace(kept ?? "", @"\\([\\n])", m => m.Groups[1].Value == "n" ? "\n" : "\\");

        void FillPlayMore(KnownBuild k, string build)
        {
            try
            {
                EnsurePlayMore();
                if (k == null) PlayWarmFill(null, build);   // (no build on this PC to warm: the button must not stay from the one picked before)
                if (build == null) { playMeta.Visibility = playWarn.Visibility = playTools.Visibility = playNote.Visibility = Visibility.Collapsed; return; }
                var mine = Sessions().Where(s => s.Build == build || s.Build == k?.Name).OrderByDescending(s => s.Start).ToList();
                var sig = build + "|" + mine.Count + "|" + (DateTime.UtcNow.Ticks / TimeSpan.FromSeconds(20).Ticks) + "|" + shaderSize + "|" + warming + "|" + warmStep + "|" + updateNote;
                if (sig == playMoreSig) return; playMoreSig = sig;
                // last played · total · health
                playMeta.Inlines.Clear(); playMeta.Visibility = Visibility.Visible;
                if (mine.Count == 0) playMeta.Inlines.Add(new Run("Not played from here yet") { Foreground = Brush("#B5ACC4") });
                else
                {
                    var last = mine[0];
                    playMeta.Inlines.Add(new Run($"Last played {Ago(last.Start)}  ·  {Dur(mine.Sum(s => s.Secs))} in all  ·  "));
                    if (!last.Ok) playMeta.Inlines.Add(new Run($"crashed after {last.Secs / 60}:{last.Secs % 60:00} last time") { Foreground = Brush(BadC), FontWeight = FontWeights.SemiBold });
                    else { int run = mine.TakeWhile(s => s.Ok).Count(); playMeta.Inlines.Add(new Run(run == 1 ? "closed normally last time" : $"stable, {run} sessions") { Foreground = Brush(GoodC) }); }
                    playMeta.ToolTip = "Sessions started with Play:\n" + string.Join("\n", mine.Take(8).Select(s => $"{s.Start:d MMM HH:mm}   {(s.System == "linux" ? "Linux" : "Windows")}   {Dur(s.Secs)}   {(s.Ok ? "closed normally" : s.End)}"));
                }
                // the check before Play (never blocks it)
                var warn = PreLaunch(k); playWarn.Text = warn.Count == 0 ? "" : "⚠ " + string.Join("  ·  ", warn.Select(w => w.Item1));
                playWarn.ToolTip = warn.Count == 0 ? null : string.Join("\n", warn.Select(w => w.Item2)) + "\n\nPlay still starts: these are only warnings.";
                playWarn.Visibility = warn.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                // tools: one quiet row (what the build has, what it offers), the rest in More; the warm-up lives beside Play
                playTools.Children.Clear(); playTools.Visibility = Visibility.Visible;
                bool pinned = Pins().Contains(build);
                var note = NoteText(Lab.Get("Note:" + build, ""));
                if (playNote.Tag is string was && was != build && playNote.IsKeyboardFocusWithin) { KeepNote(was); playNote.Text = note; }   // (the note being typed is the old build's: kept there, not carried to this one)
                playNote.Tag = build; if (!playNote.IsKeyboardFocusWithin) playNote.Text = note; playNote.Visibility = note.Trim() != "" || playNote.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Collapsed;
                if (k != null)
                {
                    ShaderSizeLater(k);
                    PlayWarmFill(k, k.Name);   // (the build as its warm-up, shader size and sessions are kept: a merged folder shows under another name)
                    var sh = Tool(shaderSize.TryGetValue(k.Name, out var sz) && sz > 0 ? $"Shaders {Bytes(sz)}" : "Shaders", "\uE9F5", null, ShaderTip(k));
                    sh.Click += (s, e) => ShaderMenu(k, (Button)s); playTools.Children.Add(sh);
                    if (File.Exists(k.Exe)) BuildHelpers(k);
                    var log = Changelog(k); if (log != null) playTools.Children.Add(Tool("What's new", "\uE7BC", () => ShowNotes("What's new in " + U.Pretty(build)[0], U.Read(log)), "This build's release notes"));
                    var upd = UpdateFor(k); if (upd != null) { var ub = Tool("Update: " + upd.Item1, "\uE896", () => AddBuildDialog(upd.Item2), $"A newer release is out: {upd.Item1}\nGet it as a new build (this one stays)\n{upd.Item2}"); ub.Foreground = Brush(GoodC); playTools.Children.Add(ub); }
                }
                playTools.Children.Add(Tool("Notes", "\uE70B", () => { playNote.Visibility = Visibility.Visible; playNote.Focus(); playNote.CaretIndex = playNote.Text.Length; }, note.Trim() != "" ? "Your notes for this build" : "Write your own notes for this build"));
                var more = Tool(pinned ? "\u2605" : "More", pinned ? "\uE712" : "\uE712", null, "Pin, desktop shortcut, its folder");
                ((StackPanel)more.Content).Children.RemoveAt(1);   // (just the … icon)
                more.Click += (s, e) =>
                {
                    var m = new ContextMenu { PlacementTarget = more, Placement = PlacementMode.Bottom };
                    var pi = new MenuItem { Header = pinned ? "Pinned first in the library" : "Pin first in the library", IsCheckable = true, IsChecked = pinned }; pi.Click += (s2, e2) => { TogglePin(build); playMoreSig = null; FillPlayMore(k, build); }; m.Items.Add(pi);
                    var sc = new MenuItem { Header = "Desktop shortcut", ToolTip = "A shortcut on the desktop that starts this build through the Test Lab (same settings and save as Play)" }; sc.Click += (s2, e2) => DesktopShortcut(build); m.Items.Add(sc);
                    if (k != null && Directory.Exists(k.Dir ?? "")) { var of = new MenuItem { Header = "Open its folder" }; of.Click += (s2, e2) => Os.Desktop.OpenFolder(k.Dir); m.Items.Add(of); }
                    Shell.OpenMenu(m);
                };
                playTools.Children.Add(more);
                // the controller Play will hand to the game: a quiet status at the end of the row
                var pad = Pad.Describe();
                var pc = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 6), Background = Brushes.Transparent, ToolTip = pad == "" ? "No DualSense, DualShock 4 or Xbox controller found. Keyboard and mouse work." : "The controller the game gets: " + pad };
                pc.Children.Add(new TextBlock { Text = "\uE7FC", FontFamily = LabFont.Icons, FontSize = 12, Foreground = Brush(pad == "" ? Txt3C : GoodC), VerticalAlignment = VerticalAlignment.Center });
                pc.Children.Add(new TextBlock { Text = pad == "" ? "no controller" : pad, FontSize = 11, Foreground = Brush(pad == "" ? Txt3C : Txt2C), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                playTools.Children.Add(pc);
            }
            catch { }
        }
        // Warm up beside Play: "Warm up" (a dot: never done for this build), "Stop" while it runs; under the two buttons
        // the step it is on, its numbers and a bar (moving only, until the total is known)
        void PlayWarmFill(KnownBuild k, string build)
        {
            if (!(win.FindName("PlayWarm") is Button pw)) return;
            bool can = k != null && WarmCmd(k.Exe, () => win.Dispatcher.BeginInvoke(new Action(() => { playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); }))) != null;
            bool mineNow = build != null && warming == build; var at = Lab.Get("ShaderWarm:" + build, "");
            pw.Visibility = can || mineNow ? Visibility.Visible : Visibility.Collapsed; pw.Tag = build; pw.IsEnabled = warming == null || mineNow;
            ((TextBlock)win.FindName("PlayWarmText")).Text = mineNow ? "Stop" : "Warm up";
            ((TextBlock)win.FindName("PlayWarmIcon")).Text = mineNow ? "\uE71A" : "\uE9F5";
            ((UIElement)win.FindName("PlayWarmDot")).Visibility = warming == null && at == "" ? Visibility.Visible : Visibility.Collapsed;
            pw.ToolTip = mineNow ? "Stop the warm-up. What it made so far is kept: Warm up goes on from there."
                : warming != null ? $"{U.Pretty(warming)[0]}'s shaders are being warmed: one at a time"
                : "Warm up shaders: makes them all now, on every core, so the game does not stop to make them while you play. Stopped or not, what it makes is kept.\n"
                  + (at == "" ? "Not done yet for this build." : $"Last done {(DateTime.TryParse(at, out var wd) ? Ago(wd) : at)}.");
            var box = (FrameworkElement)win.FindName("PlayWarmBox"); box.Visibility = mineNow ? Visibility.Visible : Visibility.Collapsed;
            if (!mineNow) return;
            ((TextBlock)win.FindName("PlayWarmPhase")).Text = (warmPhase == "" ? "Starting" : warmPhase) + (warmPct >= 0 ? $"  {warmPct:0}%" : "");
            ((TextBlock)win.FindName("PlayWarmNums")).Text = warmNums;
            var bar = (ProgressBar)win.FindName("PlayWarmBar"); bar.IsIndeterminate = warmPct < 0; if (warmPct >= 0) bar.Value = warmPct;
            box.ToolTip = "Warming " + U.Pretty(build)[0] + "'s shaders: finding them in the game's files, translating each one, then making the pipelines the game drew before.\nThe Test Lab stops it when it closes.";
        }
        void StopWarm()
        {
            if (warming == null) return;
            warmStopped = true; if (warmPid <= 0) return; try { System.Diagnostics.Process.GetProcessById(warmPid).Kill(); } catch { }
        }
        // Release notes as a page to read: headings, lists and paragraphs in the window's own look (not a log in code type)
        void ShowNotes(string title, string text)
        {
            var w = LabFrame(title, 720, 640);
            var sp = NotesPanel(text); sp.Margin = new Thickness(36, 28, 36, 36); sp.MaxWidth = 680;
            SetFrame(w, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp, Background = Brush(BgC) });
            w.Show();
        }
        StackPanel NotesPanel(string text)
        {
            var sp = new StackPanel();
            Func<string, TextBlock> para = s =>
            {
                var tb = new TextBlock { FontSize = 13.5, Foreground = Brush("#D9D2E2"), TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
                // **bold** and `code` kept simple: bold as semibold, code as a quieter colour
                foreach (Match m in Regex.Matches(s, @"\*\*(.+?)\*\*|`([^`]+)`|[^*`]+|[*`]"))
                    tb.Inlines.Add(m.Groups[1].Success ? new Run(m.Groups[1].Value) { FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }
                        : m.Groups[2].Success ? new Run(m.Groups[2].Value) { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5, Foreground = Brush(ColC) }
                        : new Run(m.Value));
                return tb;
            };
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var l = raw.TrimEnd(); var h = Regex.Match(l, @"^(#{1,6})\s+(.*)$"); var b = Regex.Match(l, @"^(\s*)[-*+]\s+(.*)$");
                if (l.Trim() == "" ) { sp.Children.Add(new Border { Height = 6 }); continue; }
                if (Regex.IsMatch(l, @"^\s*(-{3,}|={3,})\s*$")) { sp.Children.Add(new Border { Height = 1, Background = Brush(LineC), Margin = new Thickness(0, 10, 0, 10) }); continue; }
                if (h.Success)
                {
                    int lv = h.Groups[1].Value.Length;
                    sp.Children.Add(new TextBlock { Text = h.Groups[2].Value.Trim('#', ' '), FontSize = lv <= 1 ? 19 : lv == 2 ? 16.5 : 14.5, FontWeight = FontWeights.SemiBold, Foreground = Brush(lv <= 2 ? AccC : TxtC), Margin = new Thickness(0, lv <= 2 ? 16 : 10, 0, 6), TextWrapping = TextWrapping.Wrap });
                    continue;
                }
                if (b.Success)
                {
                    var g = new Grid { Margin = new Thickness(b.Groups[1].Value.Length >= 2 ? 22 : 4, 2, 0, 2) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                    g.Children.Add(new TextBlock { Text = "\u2022", Foreground = Brush(AccC), FontSize = 13.5 });
                    var t = para(b.Groups[2].Value); Grid.SetColumn(t, 1); g.Children.Add(t); sp.Children.Add(g); continue;
                }
                var p = para(l.Trim()); p.Margin = new Thickness(0, 2, 0, 2); sp.Children.Add(p);
            }
            return sp;
        }
        Button Tool(string text, string icon, Action click, string tip)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = icon, FontFamily = LabFont.Icons, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Content = sp, Style = (Style)win.FindResource("Tool"), Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 6), Background = Brush(SurfC), Foreground = Brush(Txt2C), ToolTip = tip, Cursor = Cursors.Hand };
            if (click != null) b.Click += (s, e) => click();
            return b;
        }
        static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : $"{b / (double)(1L << 20):0} MB";

        // ---------------- pins ----------------
        HashSet<string> Pins() => new HashSet<string>((Lab.Get("Pins", "") ?? "").Split('|').Where(x => x != ""));
        void TogglePin(string build) { var p = Pins(); if (!p.Remove(build)) p.Add(build); Lab.Set("Pins", string.Join("|", p)); cardsSig = null; ShowBest(); }

        // ---------------- before Play: warnings only, from this PC as it is now ----------------
        List<Tuple<string, string>> preWarn; DateTime preAt; string preFor;
        List<Tuple<string, string>> PreLaunch(KnownBuild k)
        {
            if (preWarn != null && preFor == k?.Name && (DateTime.UtcNow - preAt).TotalSeconds < 20) return preWarn;
            var w = new List<Tuple<string, string>>();
            try
            {
                if (k != null && !File.Exists(k.Exe)) w.Add(Tuple.Create("its program is missing", "Not found: " + k.Exe));
                if (!Directory.Exists(Lab.GameDir) || !Directory.EnumerateFileSystemEntries(Lab.GameDir).Any()) w.Add(Tuple.Create("game folder missing", "The game folder isn't there or is empty: " + Lab.GameDir));
                if (Os.Pc.Memory(out var cm, out var lim, out var free) && free < 4096) w.Add(Tuple.Create($"{free / 1024:0.0} GB RAM free", $"Only {free / 1024:0.0} GB of RAM is free (committed {cm / 1024:0.0} of {lim / 1024:0.0} GB). Close something big for smoother play"));
                if (lim > 0 && cm / lim > 0.85) w.Add(Tuple.Create(Words.PageFile + " nearly full", $"{Os.Name} has committed {cm / 1024:0.0} of its {lim / 1024:0.0} GB (RAM + {Words.PageFile}): the game may fail to get memory"));
                var drive = k != null ? Paths.Drive(k.Dir ?? k.Exe) : null;
                if (!string.IsNullOrEmpty(drive)) { var di = new DriveInfo(drive); if (di.IsReady && di.AvailableFreeSpace < 5L << 30) w.Add(Tuple.Create($"{Bytes(di.AvailableFreeSpace)} free on {drive.TrimEnd('\\')}", $"Low disk space on {drive}: shader caches and saves need room")); }
                var heavy = Process.GetProcesses().Where(p => { try { return p.Id != Process.GetCurrentProcess().Id && p.WorkingSet64 > 1.5 * (1L << 30) && !Engine.ProcNames.Contains(p.ProcessName); } catch { return false; } }).Select(p => p.ProcessName).Distinct().Take(3).ToList();
                if (heavy.Count > 0) w.Add(Tuple.Create("heavy programs open", "Using more than 1.5 GB of RAM each: " + string.Join(", ", heavy)));
                var nvf = k != null ? (Lab.Get("NvFix:" + k.Name, "") ?? "").Split('|')[0] : ""; if (nvf != "" && CurrentDriver() != null && nvf != CurrentDriver()) w.Add(Tuple.Create("re-apply NVIDIA fix", $"The NVIDIA crash fix was applied on driver {nvf}; the driver is {CurrentDriver()} now and may have reset it (Helpers menu)"));
                var drv = CurrentDriver(); var last = LastTestedDriver();
                if (drv != null && !string.IsNullOrEmpty(driverWin) && last != null && driverWin != last)
                    w.Add(Tuple.Create("driver changed", $"The graphics driver is {drv} now; the newest test used {(driverMaker == "nvidia" ? NvVersion(last) ?? last : last)}. Results may differ"));
            }
            catch { }
            preFor = k?.Name; preAt = DateTime.UtcNow; return preWarn = w;
        }
        // The driver of the card games draw on (Gpu.Main: any maker), as its maker numbers it (NVIDIA 560.94, AMD 24.12.1),
        // and as Windows does (which every run's run.json keeps). Asked on a worker (WMI can take seconds): until then none.
        static string driverNow, driverWin, driverMaker; static DateTime driverAt; static int driverAsking;
        internal static string NvVersion(string windows) => CardFacts.NvVersion(windows);
        static string CurrentDriver()
        {
            if ((driverNow == null || (DateTime.UtcNow - driverAt).TotalMinutes >= 10) && System.Threading.Interlocked.Exchange(ref driverAsking, 1) == 0)
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    Card c = null; try { c = Os.Cards.Main(); } catch { }
                    driverWin = c?.Driver ?? ""; driverMaker = c?.Vendor ?? ""; driverNow = c?.DriverShown ?? ""; driverAt = DateTime.UtcNow; driverAsking = 0;
                });
            return string.IsNullOrEmpty(driverNow) ? null : driverNow;
        }
        // The newest run's driver, as Windows numbers it (compared with driverWin: the same numbering for every maker).
        string LastTestedDriver()
        {
            try
            {
                var l = runInfo.Keys.Where(x => !x.EndsWith("-warm")).OrderByDescending(FileTime).FirstOrDefault(); var dir = l != null ? Report.RunDir(l) : null;
                var rj = dir != null ? Path.Combine(dir, "run.json") : null; if (rj == null || !File.Exists(rj)) return null;
                return Json.At(Json.At(Json.Parse(U.Read(rj)), "pc"), "gpu_driver") as string;
            }
            catch { return null; }
        }
        // ---------------- shader cache: size, warm up (the benchmark's preload step), clear (asks first) ----------------
        readonly Dictionary<string, long> shaderSize = new Dictionary<string, long>(); readonly Dictionary<string, DateTime> shaderAt = new Dictionary<string, DateTime>(); string warming, warmStep = ""; double warmPct = -1;   // (warmStep: how far the warm-up is, from its log)
        string CacheOf(KnownBuild k) { var eng = Engine.OfExe(k.Exe) ?? Engine.Victory; return eng.CacheDir(k.Folder == null ? k.Name : Engine.CacheName(k.Dir)); }   // (a preset keeps its own; a build the same cache as its tests)
        void ShaderSizeLater(KnownBuild k)
        {
            if (shaderAt.TryGetValue(k.Name, out var at) && (DateTime.UtcNow - at).TotalSeconds < 60) return; shaderAt[k.Name] = DateTime.UtcNow;
            string dir; try { dir = CacheOf(k); } catch { return; }
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                long n = 0; try { if (Directory.Exists(dir)) n = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch { }
                win.Dispatcher.BeginInvoke(new Action(() => { if (!shaderSize.TryGetValue(k.Name, out var o) || o != n) { shaderSize[k.Name] = n; playMoreSig = null; cardsSig = null; FillPlayMore(FindBuild(playPick), playPick); } }));
            });
        }
        string ShaderTip(KnownBuild k)
        {
            var w = Lab.Get("ShaderWarm:" + k.Name, null);
            return "Its shader cache (the game's compiled shaders and pipelines)" + (w != null ? $"\nLast warmed up {Ago(DateTime.Parse(w))}" : "") + "\nClick for: warm up, clear, open folder";
        }
        void ShaderMenu(KnownBuild k, Button at)
        {
            var m = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.Bottom };
            Action<string, Action, bool, string> add = (h, a, on, tip) => { var i = new MenuItem { Header = h, IsEnabled = on, ToolTip = tip }; i.Click += (s, e) => a(); m.Items.Add(i); };
            bool canWarm = WarmCmd(k.Exe, () => { }) != null && warming == null;   // (not known yet: asked on a worker, never on the window's thread)
            bool busy = Runner.Current != null || (playProc != null && !playProc.HasExited) || warming != null;
            add("Warm up shaders", () => WarmShaders(k), canWarm && !busy, canWarm ? "Builds every shader and pipeline now with no window (the benchmark's preload step), so the first minutes of play don't stutter" : "This build has no preload command");
            if (Runtimes.ScriptOf(k.Exe) != null) add("Get runtimes (D3D12 / upscaler / SDL3)", () => FetchRuntimes(k), !busy, "Downloads or repairs this build's DirectX 12, FSR/DLSS and SDL3 files using its own verified script");
            add("Clear shader cache…", () =>
            {
                string dir = CacheOf(k);
                if (!Box($"Delete the shader cache of {U.Pretty(k.Name)[0]}?\n\n{dir}\n\nThe game builds it again as you play (expect stutters at first). Saves are not touched.", "Clear shader cache", "Clear", true)) return;
                // (thousands of files: deleted on a worker, the window answers meanwhile; no cache yet is nothing to delete)
                Toast("Clearing the shader cache…", U.Pretty(k.Name)[0], Txt2C, null);
                System.Threading.Tasks.Task.Run(() =>
                {
                    string err = null;
                    try { if (Directory.Exists(dir)) { foreach (var f in Directory.GetFiles(dir)) File.Delete(f); foreach (var d in Directory.GetDirectories(dir)) Directory.Delete(d, true); } } catch (Exception ex) { err = ex.Message; }
                    win.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (err != null) Msg("Some files could not be deleted: " + err, "Clear shader cache"); else Toast("Shader cache cleared", U.Pretty(k.Name)[0], Txt2C, null);
                        shaderAt.Remove(k.Name); ShaderSizeLater(k);
                    }));
                });
            }, !busy, "Deletes it after asking. Never done on its own");
            add("Open its folder", () => { var d = CacheOf(k); Directory.CreateDirectory(d); Os.Desktop.OpenFolder(d); }, true, null);
            Shell.OpenMenu(m);
        }
        // How far a warm-up is, from the last lines its program wrote: "N / M" or "N of M" (any build), or a larp fork's
        // "unique shaders: M, processed: N" (and "files scanned" while it still finds them). Gives the step it is on, its
        // numbers (short) and a percent (-1: not known yet, the bar then only moves).
        internal static (string, string, double) WarmProgress(string tail)
        {
            tail = tail ?? "";
            double n(string s) => double.Parse(s.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture);
            string K(double v) => v >= 10000 ? (v / 1000).ToString(v >= 100000 ? "0" : "0.#", U.Inv) + "k" : v.ToString("N0", U.Inv);
            var a = Regex.Matches(tail, @"(\d[\d,]*)\s*(?:/|of)\s*(\d[\d,]*)(?![\d,])(?!\s*(?:ms|s|MB|GB|fps)\b)");
            var u = Regex.Matches(tail, @"unique shaders:\s*(\d+),\s*processed:\s*(\d+)");
            var f = Regex.Matches(tail, @"files scanned:\s*(\d+)");
            int ia = a.Count == 0 ? -1 : a[a.Count - 1].Index, iu = u.Count == 0 ? -1 : u[u.Count - 1].Index;
            if (iu > ia)
            {
                double tot = n(u[u.Count - 1].Groups[1].Value), done = n(u[u.Count - 1].Groups[2].Value);
                double files = f.Count > 0 ? n(f[f.Count - 1].Groups[1].Value) : 0;
                // (while it still reads files the total keeps growing: no percent until it is known)
                if (tot <= 0 || (f.Count > 0 && f[f.Count - 1].Index >= iu - 200)) return ("Finding shaders", (files > 0 ? $"{K(files)} files read · " : "") + $"{K(tot)} found", -1);
                return ("Translating shaders", $"{K(done)} of {K(tot)}", done / tot * 100);
            }
            if (ia >= 0)
            {
                var m = a[a.Count - 1]; double done = n(m.Groups[1].Value), tot = n(m.Groups[2].Value);
                int ls = tail.LastIndexOf('\n', m.Index) + 1; var line = tail.Substring(ls, m.Index - ls);
                if (tot > 0 && done <= tot) return (Regex.IsMatch(line, "pipeline", RegexOptions.IgnoreCase) ? "Making pipelines" : Regex.IsMatch(line, "shader", RegexOptions.IgnoreCase) ? "Translating shaders" : "Warming shaders", $"{K(done)} of {K(tot)}", done / tot * 100);
            }
            return ("Starting", "", -1);
        }
        // Warm-ups of builds in Builds\ still going with no Test Lab following them (the Lab was closed, crashed or
        // updated): stopped. A warm-up runs only while the Test Lab that started it is open.
        static void StopLeftWarmups()
        {
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcesses())
                {
                    try
                    {
                        if (!Engine.ProcNames.Contains(p.ProcessName) || !U.GameProc(p)) continue;
                        if (Regex.IsMatch(Os.Processes.CommandLine(p.Id), @"\s(prepare-shaders|preload|precompile)\b")) p.Kill();
                    }
                    catch { }
                }
            }
            catch { }
        }
        int warmPid; bool warmStopped; string warmPhase = "", warmNums = "";
        // The warm-up a build's program offers, read from its own command list (its --help), once per program:
        //   prepare-shaders (larp forks), preload (VIctory), precompile (frontier, dilih: the game's shader archive and programs).
        //   null: none (the build makes its shaders while the game runs).
        // The first and the last come as the bare command: how each build's is called is read from its own help as it starts (Runner.PrepArgs).
        static readonly Dictionary<string, string> warmCmds = new Dictionary<string, string>(); static readonly HashSet<string> warmAsking = new HashSet<string>();
        // later: not asked yet: asked on a worker (it can take seconds), later() called when known, null returned for now.
        internal static string WarmCmd(string exe, Action later = null)
        {
            try
            {
                if (!File.Exists(exe)) return null;
                if (Engine.OfExe(exe) is Engine pack && pack.Prepare != "") return pack.Args(pack.Prepare, null);   // (its pack says how)
                var key = "WarmCmd:" + exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks;
                string cmds; lock (warmCmds) if (!warmCmds.TryGetValue(key, out cmds)) { cmds = Lab.Get(key, null); if (cmds != null) warmCmds[key] = cmds; }
                if (cmds == null && later != null)
                {
                    lock (warmCmds) { if (!warmAsking.Add(key)) return null; }   // (one question per program at a time)
                    System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { WarmCmd(exe); } catch { } lock (warmCmds) { if (!warmCmds.ContainsKey(key)) warmCmds[key] = ""; warmAsking.Remove(key); } try { later(); } catch { } });
                    return null;
                }
                if (cmds == null)
                {
                    var psi = new ProcessStartInfo(exe, "--help") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe) };
                    string text = ""; bool answered; using (var p = Process.Start(psi)) { var t = p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync(); answered = p.WaitForExit(15000); if (!answered) try { p.Kill(); } catch { } text = t.Wait(2000) ? t.Result : ""; }
                    var sec = Regex.Match(text, @"Commands:\s*\r?\n((?:[ \t]+\S.*\r?\n?)+)");
                    cmds = string.Join(",", Regex.Matches(sec.Groups[1].Value, @"^[ \t]{1,4}([a-z][a-z0-9-]*)\b", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value));
                    lock (warmCmds) warmCmds[key] = cmds; if (answered) Lab.Set(key, cmds);   // (no answer in time: asked again next start)
                }
                var has = new HashSet<string>(cmds.Split(',')); var g = Lab.GameDir;
                if (has.Contains("prepare-shaders")) return "prepare-shaders";
                if (has.Contains("preload")) return $"preload \"{g}\"";
                return has.Contains("precompile") ? "precompile" : null;
            }
            catch { return null; }
        }
        void WarmShaders(KnownBuild k)
        {
            if (Runner.Cleaning) { Toast("Not now", "Wait for Free up space to finish", Txt2C, null); return; }
            if (WarmCmd(k.Exe, () => { }) == null) { Toast("No warm-up in this build", "It makes its shaders while you play", Txt2C, null); return; }
            if (warming != null) return;
            if (runtimesFor != null) { Toast("Not now", $"{runtimesFor} starts when its runtimes are downloaded: warm up when it is closed", Txt2C, null); return; }
            if (Runner.Current != null || (playProc != null && !playProc.HasExited)) { Toast("Not now", Runner.Current != null ? "A benchmark is running: warm up when it is done" : "A game is running: warm up when it is closed", Txt2C, null); return; }
            var log = Lab.R(System.IO.Path.Combine("play", k.Name + "-preload.log")); Directory.CreateDirectory(Path.GetDirectoryName(log)); string dir = CacheOf(k);
            warming = k.Name; Runner.Warming = k.Name; warmPid = 0; warmStopped = false; playMoreSig = null; FillPlayMore(k, k.Name);
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var t0 = DateTime.Now; bool ok = false; string first = null;   // (first: what the person has to do before a warm-up can work)
                try
                {
                    // The same settings Play passes (MainWindow.Play), so the shaders made are the ones Play reads: the build's saved
                    // settings, then its Play settings (empty: not passed), the game folder, its cache, its own names, its defaults.
                    var eng = Engine.OfExe(k.Exe) ?? Engine.Victory; bool ours(string key) => key.StartsWith("VICTORY_") || (!string.IsNullOrEmpty(eng.Env) && key.StartsWith(eng.Env));
                    var env = new Dictionary<string, string>();
                    foreach (var l in LauncherOptions(k).Concat(k.Settings)) { var kv = l.Split(new[] { '=' }, 2); if (kv.Length == 2 && ours(kv[0])) env[kv[0]] = kv[1]; }
                    foreach (var kv in PlayOverrides(k.Name)) { if (!ours(kv.Key)) continue; if (kv.Value == "") env.Remove(kv.Key); else env[kv.Key] = kv.Value; }
                    env["VICTORY_GAME_DIR"] = Lab.GameDir; if (!string.IsNullOrEmpty(eng.Env)) env[eng.Env + "GAME_DIR"] = Lab.GameDir;
                    if (!k.Settings.Any(l => l.Trim().Equals("HOME=user", StringComparison.OrdinalIgnoreCase))) { Directory.CreateDirectory(dir); env["LOCALAPPDATA"] = dir; }
                    if (eng.VictoryKin) foreach (var key in env.Keys.Where(x => x.StartsWith("VICTORY_")).ToList()) { var k2 = eng.Env + key.Substring(8); if (!env.ContainsKey(k2)) env[k2] = env[key]; }
                    foreach (var d in eng.Defaults) { var dv = d.Split(new[] { '=' }, 2); if (dv.Length == 2 && !env.ContainsKey(dv[0])) env[dv[0]] = dv[1]; }
                    if (Runtimes.Missing(k.Exe))
                    {
                        win.Dispatcher.BeginInvoke(new Action(() => { warmPhase = "Downloading runtimes"; warmNums = Runtimes.ComponentsFor(Os.Cards.Main()); playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); }));
                        var rtErr = Runtimes.Ensure(k.Exe, Lab.R(System.IO.Path.Combine("play", k.Name + "-runtimes.log")));
                        if (rtErr != null) { File.AppendAllText(log + ".err", "Runtime download failed: " + rtErr + "\r\n"); if (Runtimes.Missing(k.Exe)) throw new Exception(rtErr); }   // (without its upscaler alone the game still starts)
                    }
                    foreach (var kv in Runtimes.Folders(k.Exe, eng.Env)) if (!env.ContainsKey(kv.Key)) env[kv.Key] = kv.Value;   // (after the download: as in Play)
                    var how = WarmCmd(k.Exe);
                    if (how == "prepare-shaders" || how == "precompile")
                    {
                        // (HOME=user, not passed on: the player's own victory folder, where such a launcher keeps its shaders)
                        var at = new Dictionary<string, string>(env, StringComparer.OrdinalIgnoreCase);
                        if (!at.ContainsKey("LOCALAPPDATA")) at["LOCALAPPDATA"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
                        how = Runner.PrepArgs(k.Exe, how, at);
                        if (how == null) { first = "Play this build once first: it warms up the shaders its first start lists"; throw new Exception(first); }
                    }
                    int id = Os.Processes.Start(k.Exe, how, eng.Prepare != "" ? Lab.GameDir : Path.GetDirectoryName(k.Exe), log, log + ".err", EnvBlock.With(env), own: true); warmPid = id;
                    System.Diagnostics.Process wp = null; try { wp = System.Diagnostics.Process.GetProcessById(id); var _h = wp.Handle; } catch { }
                    if (warmStopped) try { wp?.Kill(); } catch { }   // (Stop pressed while it was starting)   // (its handle held: the exit code is read at the end)
                    while (Os.Processes.Alive(id))
                    {
                        System.Threading.Thread.Sleep(2000);
                        // the newest "N / M" or "processed: N" the build wrote, shown on the Shaders button
                        try
                        {
                            // (some builds write their progress to the error stream: the file written last is read)
                            var src = new[] { log, log + ".err" }.Where(File.Exists).OrderByDescending(f => new FileInfo(f).Length > 0 ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue).First();
                            string last = ""; using (var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { if (fs.Length > 4096) fs.Seek(-4096, SeekOrigin.End); last = new StreamReader(fs).ReadToEnd().Replace("\r", "\n"); }
                            var (ph, nums, pct) = WarmProgress(last); var mins = (int)(DateTime.Now - t0).TotalMinutes;
                            bool lowRam = last.IndexOf("Low available RAM", StringComparison.OrdinalIgnoreCase) >= 0;
                            nums = (nums != "" ? nums + " · " : "") + (mins < 1 ? "under a minute" : $"{mins} min") + (lowRam ? " · Low RAM (1 worker)" : "");
                            var step = ph + " " + nums;
                            if (step != warmStep) { warmStep = step; warmPhase = ph; warmNums = nums; warmPct = pct; win.Dispatcher.BeginInvoke(new Action(() => { playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); })); }
                        }
                        catch { }
                    }
                    warmStep = warmPhase = warmNums = ""; warmPct = -1;
                    // done only when it ended by itself without an error
                    int code = -1; try { if (wp != null) { wp.WaitForExit(5000); code = wp.ExitCode; } } catch { }
                    wp?.Dispose(); ok = code == 0 && !warmStopped && Lab.GameOk(Lab.GameDir); if (ok) Lab.Set("ShaderWarm:" + k.Name, DateTime.Now.ToString("s"));
                }
                catch (Exception ex) { try { File.AppendAllText(log + ".err", "\r\nTest Lab warm-up error: " + ex + "\r\n"); } catch { } }
                Runner.Warming = null;
                Func<string> fullLog = () =>
                {
                    var a = U.Read(log).Trim(); var b = U.Read(log + ".err").Trim();
                    return a != "" && b != "" ? a + "\r\n--- stderr ---\r\n" + b : b != "" ? b : a;
                };
                string whyFail = first ?? $"{(DateTime.Now - t0).TotalMinutes:0.0} min";
                if (!ok && !warmStopped && first == null)
                {
                    var lastErr = fullLog().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault(l => Regex.IsMatch(l, @"(?i)error|fail|missing|cannot|panic|not found|denied"))
                        ?? fullLog().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                    if (!string.IsNullOrEmpty(lastErr) && lastErr.Contains("0x887E0003")) whyFail = "Missing D3D12Core.dll — run Get runtimes or the build's launcher once";
                    else if (!string.IsNullOrEmpty(lastErr)) whyFail = lastErr.Length > 90 ? lastErr.Substring(0, 90) + "…" : lastErr;
                }
                Stats.Warmup(k.Name, (DateTime.Now - t0).TotalSeconds, ok ? "done" : warmStopped ? "stopped" : "failed", whyFail);   // (only when the person turned anonymous stats on)
                win.Dispatcher.BeginInvoke(new Action(() => { warming = null; shaderAt.Remove(k.Name); playMoreSig = null; Toast(ok ? $"Shaders warmed: {U.Pretty(k.Name)[0]}" : warmStopped ? "Warm-up stopped: what it made is kept" : "Shader warm-up failed", whyFail, ok ? GoodC : warmStopped ? Txt2C : BadC, () => ShowLabText("Preload log", fullLog)); FillPlayMore(FindBuild(playPick), playPick); }));
            });
        }

        void FetchRuntimes(KnownBuild k)
        {
            if (warming != null || Runner.Current != null || (playProc != null && !playProc.HasExited)) return;
            var log = Lab.R(System.IO.Path.Combine("play", k.Name + "-runtimes.log"));
            Toast("Downloading runtimes…", Runtimes.ComponentsFor(Os.Cards.Main()), Txt2C, null);
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var err = Runtimes.Ensure(k.Exe, log, null, force: true);
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (err == null) Toast("Runtimes ready", U.Pretty(k.Name)[0], GoodC, () => ShowLabText("Runtimes log", () => U.Read(log)));
                    else Toast("Runtime download failed", err.Length > 90 ? err.Substring(0, 90) + "…" : err, BadC, () => ShowLabText("Runtimes log", () => U.Read(log)));
                }));
            });
        }

        // ---------------- desktop shortcut: the Test Lab with --play <build> ----------------
        void DesktopShortcut(string build)
        {
            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName; var name = Regex.Replace(U.Pretty(build)[0] + (U.Pretty(build)[1] != "" ? " " + U.Pretty(build)[1] : ""), @"[\\/:*?""<>|]", "");
                Os.Desktop.Shortcut(name, exe, "--play " + U.Quote(build), "Play " + build + " through Leonida Test Lab");
                Toast("Shortcut on the desktop", name, GoodC, null);
            }
            catch (Exception e) { Msg("Could not make the shortcut: " + e.Message, "Desktop shortcut"); }
        }
        // (--play from a shortcut: the window plays it once it is up; a second start hands it over through a file)
        internal static string PlayArg; string pendingPlay;
        static string PlayRequestFile => Lab.R("play-request.txt");
        internal static void RequestPlay(string build) { try { U.Write(PlayRequestFile, build); } catch { } }
        void PlayRequests()
        {
            // (asked while a test runs: kept, and started when it is over; meanwhile no further test starts, see Runner.GameHold)
            string b = pendingPlay;
            if (b == null && PlayArg != null) { b = PlayArg; PlayArg = null; }
            else if (b == null && File.Exists(PlayRequestFile)) { try { b = U.Read(PlayRequestFile).Trim(); Runner.PlayAsked = b; File.Delete(PlayRequestFile); } catch { } }
            if (string.IsNullOrEmpty(b)) return;
            if (FindBuild(b) == null) { pendingPlay = Runner.PlayAsked = null; Toast("Shortcut: build not found", b, BadC, null); return; }
            if (pendingPlay == null) { if (!playMode) E<RadioButton>("ModePlay").IsChecked = true; playPick = b; playPicked = true; ShowBest(); }
            if (Runner.Current == null && (playProc == null || playProc.HasExited)) { pendingPlay = null; try { PlayBuild(b); } finally { Runner.PlayAsked = null; } }
            else pendingPlay = b;
        }

        // ---------------- changelog: a notes file shipped with the build ----------------
        static string Changelog(KnownBuild k)
        {
            try
            {
                foreach (var d in new[] { k.Dir, Data.TreeOf(k.Dir), Path.GetDirectoryName(k.Exe) }.Where(x => !string.IsNullOrEmpty(x) && Directory.Exists(x)).Distinct())
                    foreach (var f in Directory.GetFiles(d)) if (Regex.IsMatch(Path.GetFileName(f), @"^(changelog|changes|release[-_ ]?notes|patch[-_ ]?notes|whats[-_ ]?new)(\.(md|txt))?$", RegexOptions.IgnoreCase)) return f;
            }
            catch { }
            return null;
        }

        // ---------------- update: only for a build downloaded from a GitHub or Forgejo/Gitea link, checked at most once a day ----------------
        Tuple<string, string> UpdateFor(KnownBuild k) { var u = UpdateOf(k); if (u != null) updateNote = u.Item1; return u; }
        // The repo a build was downloaded from (downloaded-from.txt), or null.
        static string UpdateRepo(KnownBuild k)
        {
            try
            {
                string link = null; foreach (var l in U.Lines(Path.Combine(Data.TreeOf(k.Dir), "downloaded-from.txt"))) if (l.StartsWith("link: ")) link = l.Substring(6).Trim();
                var m = link == null ? Match.Empty : Regex.Match(link, @"^(?:https?://)?([^/]+)/([^/]+)/([^/#?]+)"); if (!m.Success) return null;
                return $"https://{m.Groups[1].Value}/{m.Groups[2].Value}/{Regex.Replace(m.Groups[3].Value, @"\.git$", "")}";
            }
            catch { return null; }
        }
        // A newer release of the build than the one on this PC (its name, its page), or null; asked at most once a day.
        Tuple<string, string> UpdateOf(KnownBuild k)
        {
            try
            {
                DateTime got = DateTime.MinValue;
                foreach (var l in U.Lines(Path.Combine(Data.TreeOf(k.Dir), "downloaded-from.txt"))) if (l.StartsWith("downloaded: ")) DateTime.TryParse(l.Substring(12), out got);
                var repo = UpdateRepo(k); if (repo == null) return null;
                var key = "UpdChk:" + repo; var known = Lab.Get(key, null)?.Split('|');
                if (known == null || known.Length < 4 || !DateTime.TryParse(known[0], out var when) || (DateTime.Now - when).TotalHours >= 24) { CheckReleasesLater(repo, key, known != null && known.Length >= 4 ? string.Join("|", known.Skip(1)) : "|||"); if (known == null || known.Length < 4) return null; }
                DateTime.TryParse(known[2], out var rel);
                if (rel <= got || got == DateTime.MinValue) return null;
                var ver = U.Pretty(k.Name)[1]; if (ver != "" && known[1].IndexOf(ver, StringComparison.OrdinalIgnoreCase) >= 0) return null;
                return Tuple.Create(known[1], known[3]);
            }
            catch { return null; }
        }
        string updateNote; readonly HashSet<string> checking = new HashSet<string>();
        void CheckReleasesLater(string repo, string key, string known)
        {
            if (!checking.Add(repo)) return;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                    using (var wc = new System.Net.WebClient()) { wc.Headers["User-Agent"] = "LeonidaTestLab"; var atom = wc.DownloadString(repo + "/releases.atom");
                        var e = Data.NewestRelease(atom);
                        Lab.Set(key, DateTime.Now.ToString("s") + "|" + (e != null ? e.Name.Replace("|", "/") + "|" + e.Updated + "|" + e.Page : "|||")); }
                }
                catch { Lab.Set(key, DateTime.Now.ToString("s") + "|" + known); }   // (no answer: what was known stays)
                win.Dispatcher.BeginInvoke(new Action(() => { checking.Remove(repo); playMoreSig = null; cardsSig = null; }));   // (asked again when its answer is a day old)
            });
        }
    
        // ---------------- what the build's own launcher offers, found in its program (DESIGN.md: "GTA build launchers") ----------------
        void SetOverride(string build, string key, string value)
        {
            try
            {
                var f = PlaySetFile(build);
                // (no file of its own yet: it starts from what it inherits from its older version, which writing one would end)
                var start = File.Exists(f) ? U.Lines(f).ToList() : MainUi.PlayOverrides(build).Select(kv => kv.Key + "=" + kv.Value).ToList();
                var lines = start.Where(l => l.Trim() != "" && !l.Trim().StartsWith("#") && !l.Trim().StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)).ToList();
                if (value != null) lines.Add(key + "=" + value);
                WritePlaySets(build, lines);
                setsFor = null; playMoreSig = null; ShowBest();
            }
            catch (Exception e) { Msg("Could not save: " + e.Message, "Play settings"); }
        }
        static string Family(string exe) => ExeWords.Has(exe, "DARNER_ASPECT") ? "darner" : ExeWords.Has(exe, "LARP_") ? "larp" : ExeWords.Has(exe, "VICTORY_") ? "victory" : "";
        void BuildHelpers(KnownBuild k)
        {
            var exe = k.Exe; var fam = Family(exe);
            // (what the game gets: the player's pick, else the build's own launcher's; a pick that is the build's own is not kept)
            string own(string key) => U.Key(k.Settings, key); string now(string key) => PlayOverrides(k.Name).TryGetValue(key, out var v) ? v : own(key) ?? "";
            void pick(string key, string value, string none) => SetOverride(k.Name, key, value == (own(key) ?? none) ? null : value);
            // NVIDIA shader heap fix for the 0x887A0005 (-2005270523) device-lost crash, after asking: the Test Lab's helper
            // writes the build's setting into the driver's profile (NvHeap.cs); the build's program is never run as administrator
            bool nv = Os.Name == "Windows" && GpuIsNvidia() && NvKind(exe, () => win.Dispatcher.BeginInvoke(new Action(() => { playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); }))) != NvHeapSetting.Kind.None;
            var keys = Controls(exe, fam);
            var hb = Tool("Helpers", "\uE90F", null, "What this build's own program offers: crash fixes, start-up choices, its keys in game");
            hb.Click += (s, e) =>
            {
                var m = new ContextMenu { PlacementTarget = hb, Placement = PlacementMode.Bottom };
                Action<string, Action, bool, string> add = (h, a, on, tip) => { var i = new MenuItem { Header = h, IsEnabled = on, ToolTip = tip }; i.Click += (s2, e2) => a(); m.Items.Add(i); };
                if (nv)
                {
                    add("Fix NVIDIA crash (shader heap)…", () => NvFix(k, false), true, "For the \"device lost\" crash (0x887A0005 / -2005270523): raises the NVIDIA driver's shader heap for this game. Re-apply after a driver update");
                    add("Undo the NVIDIA fix…", () => NvFix(k, true), true, "Puts the driver's setting back to its default");
                    m.Items.Add(new Separator());
                }
                string dred = fam == "darner" ? "DARNER_D3D12_DRED" : "LARP_D3D12_DRED";
                if (ExeWords.Has(exe, dred)) { var on = now(dred) == "1"; var i = new MenuItem { Header = "Crash breadcrumbs (DRED)", IsCheckable = true, IsChecked = on, ToolTip = "When the card crashes, the log says what it was drawing. A little slower: for chasing a crash, then turn it off" }; i.Click += (s2, e2) => pick(dred, on ? "0" : "1", "0"); m.Items.Add(i); }
                if (ExeWords.Has(exe, "LARP_KEEP_GRAPHICS_PIPELINES")) { var on = now("LARP_KEEP_GRAPHICS_PIPELINES") == "1"; var i = new MenuItem { Header = "Keep graphics pipelines", IsCheckable = true, IsChecked = on, ToolTip = "LARP_KEEP_GRAPHICS_PIPELINES=1: pipelines stay made for the whole session (fewer repeat stutters, more memory)" }; i.Click += (s2, e2) => pick("LARP_KEEP_GRAPHICS_PIPELINES", on ? "0" : "1", "0"); m.Items.Add(i); }
                if (ExeWords.Has(exe, "zip-logs")) add("Logs for a bug report (zip)", () => ZipLogs(k), Runner.Current == null, "The build's own zip-logs: its logs in one zip, for its makers");
                // what is made before the game starts (larp family: LARP_WARM), a choice of three
                if (ExeWords.Has(exe, "LARP_WARM"))
                {
                    if (m.Items.Count > 0) m.Items.Add(new Separator());
                    var cur = now("LARP_WARM") is { Length: > 0 } w0 ? w0 : "off";
                    m.Items.Add(new MenuItem { Header = new TextBlock { Text = "BEFORE THE GAME STARTS", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Brush(Txt3C) }, IsHitTestVisible = false, Cursor = Cursors.Arrow });
                    foreach (var o in new[] { Tuple.Create("off", "Make nothing (default)", "The game makes pipelines as it needs them"), Tuple.Create("used", "Make the pipelines used before", "A short wait at start, fewer stutters"), Tuple.Create("all", "Make every pipeline", "The longest wait, the fewest stutters") })
                    { var v = o.Item1; var i = new MenuItem { Header = o.Item2, ToolTip = o.Item3 + " (LARP_WARM=" + v + ")", IsCheckable = true, IsChecked = v == cur }; i.Click += (s2, e2) => pick("LARP_WARM", v, "off"); m.Items.Add(i); }
                }
                // the keys in game: a quiet list, not greyed-out menu items
                if (keys != "")
                {
                    if (m.Items.Count > 0) m.Items.Add(new Separator());
                    var kp = new StackPanel { Margin = new Thickness(8, 2, 8, 4) };
                    kp.Children.Add(new TextBlock { Text = "KEYS IN GAME", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Brush(Txt3C), Margin = new Thickness(0, 0, 0, 6) });
                    foreach (var l in keys.Split('\n'))
                    {
                        var km = Regex.Match(l, @"^(\S+)\s+(.*)$"); if (!km.Success) continue;
                        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                        row.Children.Add(new Border { Background = Brush("#2E2839"), BorderBrush = Brush("#3A3346"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), MinWidth = 34, Child = new TextBlock { Text = km.Groups[1].Value, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), HorizontalAlignment = HorizontalAlignment.Center } });
                        row.Children.Add(new TextBlock { Text = km.Groups[2].Value, FontSize = 12.5, Foreground = Brush(Txt2C), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                        kp.Children.Add(row);
                    }
                    m.Items.Add(new MenuItem { Header = kp, IsHitTestVisible = false, Cursor = Cursors.Arrow, Padding = new Thickness(0) });
                }
                if (m.Items.Count == 0) m.Items.Add(new MenuItem { Header = "Nothing extra found in this build's program", IsEnabled = false });
                Shell.OpenMenu(m);
            };
            playTools.Children.Add(hb);
        }
        static bool GpuIsNvidia() { CurrentDriver(); return driverMaker == "nvidia"; }   // (the card games draw on, not any card of the PC)
        static string Controls(string exe, string fam)
        {
            var l = new List<string>();
            if (fam == "darner") { l.Add("F1  settings menu (aspect ratio, shader heap, preload)"); l.Add("F2  what limits fps"); }
            else if (fam == "victory") { l.Add("F1  settings menu"); l.Add("F3  stats panel"); }
            else if (fam == "larp") { l.Add("F10  settings"); l.Add("F9  performance panel"); if (ExeWords.Has(exe, "first_person") || ExeWords.Has(exe, "LARP_FIRST_PERSON")) l.Add("F7  first person"); if (ExeWords.Has(exe, "LARP_VEHICLE_CAMERA")) l.Add("F8  vehicle camera"); }
            return string.Join("\n", l);
        }
        // Which NVIDIA fix a build's program has. The whole program (a few hundred MB) is searched for it, so once per program and,
        // with later, on a worker: None for now, and later() when it is known.
        static readonly Dictionary<string, NvHeapSetting.Kind?> nvKinds = new Dictionary<string, NvHeapSetting.Kind?>();
        static NvHeapSetting.Kind NvKind(string exe, Action later = null)
        {
            try
            {
                var key = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks;
                lock (nvKinds) { if (nvKinds.TryGetValue(key, out var known) && (known != null || later != null)) return known ?? NvHeapSetting.Kind.None; nvKinds[key] = null; }   // (null: being read)
                NvHeapSetting.Kind read() { NvHeapSetting.Kind kind; try { kind = NvHeapSetting.KindOf(File.ReadAllBytes(exe)); } catch { kind = NvHeapSetting.Kind.None; } lock (nvKinds) nvKinds[key] = kind; return kind; }
                if (later == null) return read();
                System.Threading.ThreadPool.QueueUserWorkItem(_ => { if (read() != NvHeapSetting.Kind.None) later(); });
            }
            catch { }
            return NvHeapSetting.Kind.None;
        }
        void NvFix(KnownBuild k, bool undo)
        {
            var name = U.Pretty(k.Name)[0]; var file = Path.GetFileName(k.Exe);
            var size = NvKind(k.Exe) == NvHeapSetting.Kind.Bit ? "the larger size this build asks for" : "2048 MB";
            if (!Box(undo ? $"Put the NVIDIA driver's shader heap for {name} back to its default?\n\nThe Test Lab takes {file} out of the driver profile a build made for it. The driver goes by the program's name, so this is for every build whose program is {file}."
                : $"Raise the NVIDIA driver's shader heap for {name} to {size}?\n\nThis is the build's own fix for the \"device lost\" crash (0x887A0005 / -2005270523). It changes one setting in the NVIDIA driver's profile for the game (setting 0x001ABC0F), nothing else. The Test Lab writes it itself; the build's program is not run. The driver goes by the program's name, so it is for every build whose program is {file}.\nA driver update can reset it: apply it again after one.", "NVIDIA fix", undo ? "Undo" : "Apply")) return;
            var exe = k.Exe;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string res;
                try { res = Os.Helper.Ensure() ? Os.Helper.Request(undo ? "nvprofile-remove" : "nvprofile", new[] { exe }, 20000) : "error: the Test Lab's helper did not start"; }
                catch (Exception e) { res = "error: " + e.Message; }
                bool ok = res.StartsWith("ok", StringComparison.OrdinalIgnoreCase);
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (ok) Lab.Set("NvFix:" + k.Name, undo ? "" : (CurrentDriver() ?? "") + "|" + DateTime.Now.ToString("s"));
                    Toast(ok ? (undo ? "NVIDIA fix undone" : "NVIDIA fix applied") : "NVIDIA fix not done", ok ? name + (undo ? "" : ": re-apply after a driver update") : res, ok ? GoodC : res.StartsWith("skip") ? WarnC : BadC, null);
                }));
            });
        }
        void ZipLogs(KnownBuild k)
        {
            var log = Lab.R(System.IO.Path.Combine("play", k.Name + "-zip-logs.log")); Directory.CreateDirectory(Path.GetDirectoryName(log));
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                int id; try { id = Os.Processes.Start(k.Exe, "zip-logs", Path.GetDirectoryName(k.Exe), log, log + ".err", null, own: true); }
                catch (Exception e) { win.Dispatcher.BeginInvoke(new Action(() => Toast("Logs not zipped", e.Message, WarnC, null))); return; }   // (a worker's error would close the Test Lab)
                var t0 = DateTime.Now;
                while (Os.Processes.Alive(id) && (DateTime.Now - t0).TotalSeconds < 120) System.Threading.Thread.Sleep(500);
                win.Dispatcher.BeginInvoke(new Action(() => Toast("Logs zipped: " + U.Pretty(k.Name)[0], "Click to see where", GoodC, () => ShowLabText("zip-logs", () => U.Read(log) + "\r\n" + U.Read(log + ".err")))));
            });
        }
    }
}
