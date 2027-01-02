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
    public class PlaySession { public string Build, System; public DateTime Start; public int Secs, Code; public string End; string Os => System == "linux" ? "Linux" : "Windows"; public bool Ok => PlayRecord.NoCrash(Code, End, Os); public bool NotStarted => Ok && !PlayRecord.NormalEnd(Code, Os); }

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
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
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
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            sessionsAt = t; return sessions = list;
        }
        static string Dur(int secs) => secs >= 3600 ? $"{secs / 3600} h {secs % 3600 / 60} min" : secs >= 60 ? $"{secs / 60} min" : $"{secs} s";
        static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            return d.TotalMinutes < 2 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago" : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago" : d.TotalDays < 2 ? "yesterday" : d.TotalDays < 30 ? $"{(int)d.TotalDays} days ago" : t.ToString("d MMM");
        }

        // Called on the UI thread when a game started with Play closes.
        internal void PlayClosed(string build, DateTime start, int secs, int code, string end, string logFile, string refused = null, Action again = null)
        {
            OverlayStop();
            SaveSession(build, start, secs, code, end); sessions = null;
            if (Lab.Get("RestorePlay", "1") == "1" && win.WindowState == WindowState.Minimized) { win.WindowState = WindowState.Normal; win.Activate(); }
            if (refused != null)
            {
                Toast(U.Pretty(build)[0] + (again != null ? " starts once more" : " closed at its start"), RefusedAtStart.Said(refused, again != null), again != null ? WarnC : BadC, () => ShowSession(build, logFile), 12);
                playMoreSig = null;
                if (again != null) try { again(); SafeRefresh(); } catch (Exception ex) { Msg($"Could not start {build}: {ex.Message}", "Play"); }
                return;
            }
            bool ok = PlayRecord.NormalEnd(code);
            Toast($"Played {U.Pretty(build)[0]} for {Dur(secs)}", ok ? "Closed normally" : Regex.Replace(end ?? "", @"^Ended after [0-9:]+ with ", "Ended with "), ok ? GoodC : BadC,
                () => ShowSession(build, logFile));
            if (logFile != null && Noticed.ToTell(PlayRecord.DirOf(logFile), build) is { } saw) Toast("The Lab noticed something", saw.Words, WarnC, () => ShowSession(build, logFile), 12);
            playMoreSig = null;
        }

        // A session: how the game's own log ended, then what the Lab saw (the window opens at its end).
        void ShowSession(string build, string logFile)
        {
            if (logFile == null || !File.Exists(logFile)) return;
            ShowLabText("Play session: " + U.Pretty(build)[0], () => string.Join("\r\n", U.Tail(logFile, 400).Concat(new[] { "", "" }).Concat(PlayTimeline.Story(logFile).Split('\n'))));
        }

        // On opening: the last build played, one click to pick it.
        bool continueShown;
        void ContinueToast()
        {
            if (continueShown || !ListsIn) return; continueShown = true;
            var last = Sessions().OrderByDescending(s => s.Start).FirstOrDefault(); if (last == null || !(FindBuild(last.Build) is { } k) || IsHidden(last.Build, k)) return;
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
                var mine = Sessions().Where(s => s.Build == build || k?.Is(s.Build) == true).OrderByDescending(s => s.Start).ToList();
                var sig = build + "|" + mine.Count + "|" + (DateTime.UtcNow.Ticks / TimeSpan.FromSeconds(20).Ticks) + "|" + shaderSize + "|" + warming + "|" + warmStep;
                if (sig == playMoreSig) return; playMoreSig = sig;
                // last played · total · health
                playMeta.Inlines.Clear(); playMeta.Visibility = Visibility.Visible;
                if (mine.Count == 0) playMeta.Inlines.Add(new Run("Not played from here yet") { Foreground = Brush("#B5ACC4") });
                else
                {
                    var last = mine[0];
                    playMeta.Inlines.Add(new Run($"Last played {Ago(last.Start)}  ·  {Dur(mine.Sum(s => s.Secs))} in all  ·  "));
                    if (!last.Ok) playMeta.Inlines.Add(new Run($"crashed after {last.Secs / 60}:{last.Secs % 60:00} last time") { Foreground = Brush(BadC), FontWeight = FontWeights.SemiBold });
                    else if (last.NotStarted) playMeta.Inlines.Add(new Run("the build called off its own start last time") { Foreground = Brush(WarnC) });
                    else { int run = mine.TakeWhile(s => s.Ok && !s.NotStarted).Count(); playMeta.Inlines.Add(new Run(run == 1 ? "closed normally last time" : $"stable, {run} sessions") { Foreground = Brush(GoodC) }); }
                    if (PlayRecord.CrashRate(mine.Count(s => !s.Ok), mine.Sum(s => (long)s.Secs)) is string rate) playMeta.Inlines.Add(new Run("  ·  " + rate));
                    playMeta.ToolTip = "Sessions started with Play:\n" + string.Join("\n", mine.Take(8).Select(s => $"{s.Start:d MMM HH:mm}   {(s.System == "linux" ? "Linux" : "Windows")}   {Dur(s.Secs)}   {(s.Ok && !s.NotStarted ? "closed normally" : s.End)}"));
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
                    sh.MinWidth = ShadersWidth;   // (its size comes a moment later: room for it from the start, or the buttons after it jump to another line)
                    sh.Click += (s, e) => ShaderMenu(k, (Button)s); playTools.Children.Add(sh);
                    if (VersionTool(k) is { } other) playTools.Children.Add(other);
                    if (File.Exists(k.Exe)) BuildHelpers(k);
                    var log = Changelog(k); if (log != null) playTools.Children.Add(Tool("What's new", "\uE7BC", () => ShowNotes("What's new in " + U.Pretty(build)[0], U.Read(log)), "This build's release notes"));
                }
                if (k != null) playTools.Children.Add(Tool("Saves", "\uE823", () => SavesWindow(k), "The last versions of your save. Go back to one if something went wrong"));
                playTools.Children.Add(Tool("Notes", "\uE70B", () => { playNote.Visibility = Visibility.Visible; playNote.Focus(); playNote.CaretIndex = playNote.Text.Length; }, note.Trim() != "" ? "Your notes for this build" : "Write your own notes for this build"));
                var more = Tool(pinned ? "\u2605" : "More", pinned ? "\uE712" : "\uE712", null, "Pin, desktop shortcut, its folder");
                ((StackPanel)more.Content).Children.RemoveAt(1);   // (just the … icon)
                more.Click += (s, e) =>
                {
                    var m = new ContextMenu { PlacementTarget = more, Placement = PlacementMode.Bottom };
                    var pi = new MenuItem { Header = pinned ? "Pinned first in the library" : "Pin first in the library", IsCheckable = true, IsChecked = pinned }; pi.Click += (s2, e2) => { TogglePin(build); playMoreSig = null; FillPlayMore(k, build); }; m.Items.Add(pi);
                    var sc = new MenuItem { Header = "Desktop shortcut", ToolTip = "A shortcut on the desktop that starts this build through the Test Lab (same settings and save as Play)" }; sc.Click += (s2, e2) => DesktopShortcut(build); m.Items.Add(sc);
                    if (mine.Count > 0 && Lab.R(System.IO.Path.Combine("play", $"{mine[0].Build}-{mine[0].Start:yyyyMMdd-HHmmss}.log")) is string lastLog && File.Exists(lastLog)) { var ls = new MenuItem { Header = "Last session", ToolTip = "Its fps, memory and card while you played, the last two minutes second by second, and the end of the game's log" }; ls.Click += (s2, e2) => ShowSession(build, lastLog); m.Items.Add(ls); }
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
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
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
            box.ToolTip = "Warming " + U.Pretty(build)[0] + "'s shaders: finding them in the game's files, translating each one, then making the pipelines the game drew before. Click for the details.\nThe Test Lab stops it when it closes.";
        }
        void StopWarm()
        {
            if (warming == null) return;
            warmStopped = true; warmCopy?.Cancel(); HushReady(); if (warmPid <= 0) return; try { System.Diagnostics.Process.GetProcessById(warmPid).Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
        // Release notes as a page to read: headings, lists and paragraphs in the window's own look (not a log in code type)
        Window ShowNotes(string title, string text)
        {
            var w = LabFrame(title, 720, 640);
            var sp = NotesPanel(text); sp.Margin = new Thickness(36, 28, 36, 36); sp.MaxWidth = 680;
            SetFrame(w, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp, Background = Brush(BgC) });
            w.Show(); return w;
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
        const double ShadersWidth = 134;   // (as wide as "Shaders 18.3 GB" makes it)
        static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : $"{b / (double)(1L << 20):0} MB";

        // ---------------- pins ----------------
        // Builds hidden on this page (HiddenBuild), as of the last refresh; and whether a card's build is one: by its name on the results, or
        // by its name among the builds.
        List<HiddenBuild> hidden = new List<HiddenBuild>();
        bool IsHidden(string build, KnownBuild k) => HiddenBuild.Has(hidden, build) || HiddenBuild.Has(hidden, k?.Name);
        void HideBuild(string build, IEnumerable<Tuple<string, string>> setups)
        {
            // (the others in its folder, "x (bin)" or a preset of x, have no card of their own while x has results: they go along, or they would take its place)
            var along = BoardRows().Any(r => r.Build == build && !r.Archived) ? (allBuilds ?? new List<KnownBuild>()).Where(b => b.Is(build)).Select(b => b.Name) : new string[0];
            HiddenBuild.Hide(build, new[] { FindBuild(build)?.Name }.Concat(along), setups); hidden = HiddenBuild.All();
            if (IsHidden(playPick, playPick == null ? null : FindBuild(playPick))) { playPicked = false; Lab.Set("PlayPick", ""); }
            cardsSig = null; refChanged = true; SafeRefresh();
        }
        // "Show hidden builds": the one there is comes back, of more the person picks.
        void ShowHidden()
        {
            Action<List<HiddenBuild>> back = l => { foreach (var h in l) HiddenBuild.Show(h.Build); cardsSig = null; refChanged = true; SafeRefresh(); };
            var all = HiddenBuild.All(); if (all.Count < 2) { back(all); return; }
            var m = new ContextMenu { PlacementTarget = (UIElement)ui["ShowHidden"], Placement = PlacementMode.Top };
            foreach (var h in all) { var one = h; var i = new MenuItem { Header = U.PrettyFull(h.Build), ToolTip = h.Build }; i.Click += (s, e) => back(new List<HiddenBuild> { one }); m.Items.Add(i); }
            m.Items.Add(new Separator()); var every = new MenuItem { Header = $"All {all.Count}" }; every.Click += (s, e) => back(all); m.Items.Add(every);
            Shell.OpenMenu(m);
        }
        HashSet<string> Pins() => new HashSet<string>((Lab.Get("Pins", "") ?? "").Split('|').Where(x => x != ""));
        void TogglePin(string build) { var p = Pins(); if (!p.Remove(build)) p.Add(build); Lab.Set("Pins", string.Join("|", p)); cardsSig = null; ShowBest(); }

        // ---------------- before Play: warnings only, from this PC as it is now ----------------
        List<Tuple<string, string>> preWarn; DateTime preAt; string preFor;
        // As last looked at; looked at again (in the background: every program running, the disk, the newest test) every 20 s and for
        // another build, and the page is filled again when that says something else.
        List<Tuple<string, string>> PreLaunch(KnownBuild k)
        {
            bool known = preWarn != null && preFor == k?.Name; if (known && (DateTime.UtcNow - preAt).TotalSeconds < 20) return preWarn;
            var ran = runInfo; Reads.Ask("the PC before Play", () => LookBeforePlay(k, ran), w =>
            {
                bool other = preWarn == null || preFor != k?.Name || !w.SequenceEqual(preWarn); preFor = k?.Name; preAt = DateTime.UtcNow; preWarn = w;
                if (other) { playMoreSig = null; FillPlayMore(playPick == null ? null : FindBuild(playPick), playPick); }
            });
            return known ? preWarn : new List<Tuple<string, string>>();
        }
        static List<Tuple<string, string>> LookBeforePlay(KnownBuild k, Dictionary<string, Row> ran)
        {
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
                if (k != null && Runtimes.LacksDirectX(k.Exe)) w.Add(Tuple.Create("its DirectX file is missing", $"{Runtimes.DirectXFile} is not beside this build's program. Some builds run without it, others close at the start. The build's own launcher or its whole download brings it"));
                if (k != null && File.Exists(k.Exe) && DlssFile.Note(k.Exe, Engine.OfExe(k.Exe)?.Env) is string noDlss) w.Add(Tuple.Create(DlssFile.None, noDlss));
                var heap = k != null ? Os.Cards.ShaderHeap(k.Exe) : null;
                if (heap?.StartsWith("missing") == true) w.Add(Tuple.Create("NVIDIA shader memory not raised", "This build asks NVIDIA's driver for more shader memory than it has now, and may crash without it. To set it: Helpers, \"Fix NVIDIA crash (shader heap)\". A driver update can take it back"));
                var nvf = k != null && heap == null ? (Lab.Get("NvFix:" + k.Name, "") ?? "").Split('|')[0] : ""; if (nvf != "" && CurrentDriver() != null && nvf != CurrentDriver()) w.Add(Tuple.Create("re-apply NVIDIA fix", $"The NVIDIA crash fix was applied on driver {nvf}; the driver is {CurrentDriver()} now and may have reset it (Helpers menu)"));
                var drv = CurrentDriver(); var last = LastTestedDriver(ran);
                if (drv != null && !string.IsNullOrEmpty(driverWin) && last != null && driverWin != last)
                    w.Add(Tuple.Create("driver changed", $"The graphics driver is {drv} now; the newest test used {(driverMaker == "nvidia" ? NvVersion(last) ?? last : last)}. Results may differ"));
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return w;
        }
        // The driver of the card games draw on (Gpu.Main: any maker), as its maker numbers it (NVIDIA 560.94, AMD 24.12.1),
        // and as every run's run.json keeps it (InResults). Asked on a worker (WMI can take seconds): until then none.
        static string driverNow, driverWin, driverMaker; static DateTime driverAt; static int driverAsking;
        internal static string NvVersion(string windows) => CardFacts.NvVersion(windows);
        // (Windows' own number; on Linux the maker's version: the driver alone is only a name there, "amdgpu", that no result holds and no update changes)
        internal static string InResults(Card c, bool linux) => (linux ? c.DriverShown : c.Driver) ?? "";
        static string InResults(Card c) => InResults(c, Os.Name == "Linux");
        static string CurrentDriver()
        {
            if ((driverNow == null || (DateTime.UtcNow - driverAt).TotalMinutes >= 10) && System.Threading.Interlocked.Exchange(ref driverAsking, 1) == 0)
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    Card c = null; try { c = Os.Cards.Main(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    driverWin = c == null ? "" : InResults(c); driverMaker = c?.Vendor ?? ""; driverNow = c?.DriverShown ?? ""; driverAt = DateTime.UtcNow; driverAsking = 0;
                });
            return string.IsNullOrEmpty(driverNow) ? null : driverNow;
        }
        // The newest run's driver, as run.json has it (compared with driverWin).
        static string LastTestedDriver(Dictionary<string, Row> ran)
        {
            try
            {
                var l = ran.Keys.Where(x => !x.EndsWith("-warm")).OrderByDescending(StartedOf).FirstOrDefault(); var dir = l != null ? Report.RunDir(l) : null;
                var rj = dir != null ? Path.Combine(dir, "run.json") : null; if (rj == null || !File.Exists(rj)) return null;
                return Json.At(Json.At(Json.Parse(U.Read(rj)), "pc"), "gpu_driver") as string;
            }
            catch { return null; }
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
        // One Test Lab is open at a time, whatever folder it is in; beside that, the open one holds its folder's own name. A request
        // written in another folder than the open one's would lie there and start its game some other day.
        internal static string FolderName { get { using (var sha = System.Security.Cryptography.SHA256.Create()) return "LeonidaTestLab.Folder." + Convert.ToHexString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(Os.Name == "Linux" ? Paths.Bare(Lab.Root) : Paths.Bare(Lab.Root).ToLowerInvariant())), 0, 8); } }
        internal const string OtherOpen = "Another Leonida Test Lab is open, from another folder. Close it first, then start this one again.";
        static string PlayRequestFile => Lab.R("play-request.txt");
        internal static void RequestPlay(string build) { try { U.Write(PlayRequestFile, build); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        void PlayRequests()
        {
            // (asked while a test runs: kept, and started when it is over; meanwhile no further test starts, see Runner.GameHold)
            if (!ListsIn) return;   // (just started: the builds are being read)
            string b = pendingPlay;
            if (b == null && PlayArg != null) { b = PlayArg; PlayArg = null; }
            else if (b == null && File.Exists(PlayRequestFile)) { try { b = U.Read(PlayRequestFile).Trim(); Runner.PlayAsked = b == "" ? null : b; File.Delete(PlayRequestFile); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            if (string.IsNullOrEmpty(b)) return;
            if (FindBuild(b) == null) { pendingPlay = Runner.PlayAsked = null; Toast("Shortcut: build not found", b, BadC, null); return; }
            if (pendingPlay == null) { if (!playMode) E<RadioButton>("ModePlay").IsChecked = true; playPick = b; playPicked = true; ShowBest(); }
            if (Runner.Current == null && (playProc == null || playProc.HasExited)) { pendingPlay = null; try { PlayBuild(b); } finally { Runner.PlayAsked = null; } }
            else pendingPlay = b;
        }
    }
}
