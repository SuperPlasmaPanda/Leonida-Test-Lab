// Update, in the top bar: the newest Test Lab release on GitHub, downloaded and put in place with one click.
//   Shows each step while it happens: checking, downloading (MB and %), verifying, installing, restarting.
//   Only the Test Lab's own files are replaced (its program, its notes, Data\App); builds, results and settings stay.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ltl
{
    public partial class MainUi
    {
        System.Threading.ManualResetEventSlim notesRead;   // (an update's patch notes, once closed: a question that comes with the first start waits for that; null: none)
        string newerLab;   // (a newer release's version, found at start: the Update button gets a dot)

        void UpdateLater()
        {
            if (!(win.FindName("BtnUpdate") is Button b)) return;
            b.Click += (s, e) => UpdateLab(); b.MouseRightButtonUp += (s, e) => LabNotes();
            // the first start of a new version (after an update): its own patch notes, once
            var seen = Lab.Get("LabVersionSeen", ""); Lab.Set("LabVersionSeen", Report.Version);
            if (seen != "" && seen != Report.Version) U.Log(Lab.R("lab-updates.txt"), $"{DateTime.Now:s} now running {Report.Version} (was {seen}): ok");
            if (seen != "" && seen != Report.Version) { var read = notesRead = new System.Threading.ManualResetEventSlim(); win.Dispatcher.BeginInvoke(new Action(() => { var w = LabNotes(seen); if (w == null) read.Set(); else w.Closed += (s, e) => read.Set(); }), DispatcherPriority.ApplicationIdle); }
            Task.Run(async () =>
            {
                await Task.Delay(8000);
                for (bool first = true; ; first = false, await Task.Delay(TimeSpan.FromDays(1)))   // (a Lab left open for days hears of a new version too: by the button alone, never a box)
                try
                {
                    var v = Updates.NewerVersion(out _); string notes = null;
                    if (v != null && first) try { notes = NotesSince(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (no notes: the box shows without them)
                    win.Dispatcher.Invoke(() => { newerLab = v; UpdateDot(); if (v != null && first && v != Lab.Get("WentBackFrom", "")) OfferUpdate(v, notes);   /* (one the person went back from: the button alone) */ });
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            });
        }
        // At start, when a newer version is out: a box that says so, with Update now (the Update button's own steps) and
        // Not now (asked again at the next start; the Update button keeps its dot). Not while a test, a warm-up or a game
        // runs, or while another of the Test Lab's windows is open (the first-start question, a dialog): the dot is enough
        // then. It does not hold the window up (the queue, agents and timers go on while it is open).
        Window offer;
        void OfferUpdate(string v, string notes = null)
        {
            if (offer != null || updating != null || Runner.Current != null || Runner.Warming != null || (playProc != null && !playProc.HasExited) || U.PlayingNow()) return;
            if (win.OwnedWindows.Count > 0 || !win.IsVisible) return;
            var w = LabFrame("Update available", string.IsNullOrEmpty(notes) ? 440 : 560, 0, false); offer = w; w.Closed += (s, e) => offer = null;
            var sp = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            sp.Children.Add(new TextBlock { Text = $"Version {v} of the Test Lab is out", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) });
            sp.Children.Add(new TextBlock { Text = $"This is {Updates.Mine}. Update now downloads it from the Test Lab's GitHub page, checks it and restarts the Test Lab. Your builds, results and settings stay.", FontSize = 12.5, Foreground = Brush(Txt2C), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            if (!string.IsNullOrEmpty(notes))
            {
                // Patch notes: every release since this one, from GitHub, in a box of its own that scrolls
                sp.Children.Add(new TextBlock { Text = "Patch notes", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), Margin = new Thickness(0, 18, 0, 6) });
                var np = NotesPanel(notes); np.Margin = new Thickness(16, 4, 16, 12);
                sp.Children.Add(new Border { Background = Brush(BgC), BorderBrush = Brush(LineC), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                    Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 340, Content = np } });
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            var later = new Button { Content = "Not now", Style = (Style)win.TryFindResource("Tool"), Height = 32, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
            var now = new Button { Content = "Update now", Style = (Style)win.TryFindResource("Tool"), Height = 32, Padding = new Thickness(16, 6, 16, 6), Background = Brush("#FFA45C"), Foreground = Brush("#120F18"), FontWeight = FontWeights.SemiBold };   // (never the default button: the box opens by itself, and a key meant for something else must not start an update)
            later.Click += (s, e) => w.Close(); now.Click += (s, e) => { w.Close(); UpdateLab(); };
            row.Children.Add(later); row.Children.Add(now); sp.Children.Add(row);
            SetFrame(w, sp); w.Show();
        }
        // A window in the Test Lab's own frame (as its dialogs: the dark bar with the LTL mark, its title and a close
        // button; no Windows title bar). Resizable ones keep a border to drag. The content goes in with SetFrame.
        internal Window LabFrame(string title, double width, double height, bool resize = true)
        {
            var w = new Window { Title = title, Width = width, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush("#1A1623"), Foreground = Brush(TxtC),
                FontFamily = LabFont.Family, WindowStyle = WindowStyle.None, ResizeMode = resize ? ResizeMode.CanResize : ResizeMode.NoResize, BorderBrush = Brush("#3A3048"), BorderThickness = new Thickness(1), UseLayoutRounding = true };
            if (win.IsVisible) w.Owner = win; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;   // (Windows refuses an owner that was never shown)
            try { w.Icon = win.Icon; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (the Lab's own icon, as its other dialogs have)
            if (resize) Shell.FitWhenMaximized(w);
            if (height > 0) w.Height = height; else w.SizeToContent = SizeToContent.Height;
            WindowChrome.SetWindowChrome(w, new WindowChrome { CaptionHeight = 44, ResizeBorderThickness = new Thickness(resize ? 6 : 0), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            var dock = new DockPanel();
            var bar = new Grid { Height = 44, Background = Brush("#17131F") }; DockPanel.SetDock(bar, Dock.Top);
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            left.Children.Add(new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(7), Background = Brush(AccC), Child = new TextBlock { Text = "LTL", FontSize = 9.5, FontWeight = FontWeights.Black, Foreground = Brush("#17131F"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            left.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            bar.Children.Add(left);
            var x = new Button { HorizontalAlignment = HorizontalAlignment.Right, Width = 44, Cursor = Cursors.Hand, Foreground = Brush("#C4BBD1"), ToolTip = "Close",
                Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate TargetType=\"Button\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><Border x:Name=\"b\" Background=\"Transparent\"><TextBlock Text=\"&#xE8BB;\" FontFamily=\"" + LabFont.IconsName + "\" FontSize=\"10\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" Foreground=\"{TemplateBinding Foreground}\"/></Border><ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"b\" Property=\"Background\" Value=\"#C42B1C\"/></Trigger></ControlTemplate.Triggers></ControlTemplate>") };
            WindowChrome.SetIsHitTestVisibleInChrome(x, true); x.Click += (s, e) => w.Close(); bar.Children.Add(x);
            dock.Children.Add(bar); w.Content = dock;
            w.KeyDown += (s, e) => { if (e.Key == Key.Escape) w.Close(); };
            return w;
        }
        internal static void SetFrame(Window w, UIElement content) => ((DockPanel)w.Content).Children.Add(content);

        // The Test Lab's own CHANGELOG.md (beside the program): the sections newer than "from" (or this version's alone)
        Window LabNotes(string from = null)
        {
            var f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CHANGELOG.md");
            // (asked for by a click: never nothing. After an update, with nothing to tell, no window.)
            if (!File.Exists(f)) { if (from == null) Box("The patch notes (CHANGELOG.md) are not beside the Test Lab's program.", "What's new"); return null; }
            var keep = NotesFor(File.ReadAllText(f), from, Report.Version);
            if (keep.Count == 0) { if (from == null) Box("The patch notes have nothing on version " + Report.Version + ".", "What's new"); return null; }
            return ShowNotes($"What's new in the Test Lab {Report.Version}", string.Join("\n", keep));
        }
        // The sections of the patch notes to show: after an update from version "from" those of every newer version, on a
        // click (from null) this version's own.
        internal static List<string> NotesFor(string notes, string from, string version)
        {
            var parts = System.Text.RegularExpressions.Regex.Split(notes.Replace("\r", ""), @"(?m)^(?=## )");
            Version fv = null; if (from != null) Version.TryParse(from, out fv);
            // (the version in the heading's own line: read past the line's end, a number in the text below, a file's name, was taken
            //  for the section's version, and an "Unreleased" section came up after an update, 22 Dec 2026)
            var keep = parts.Where(p => { var m = System.Text.RegularExpressions.Regex.Match(p, @"^## [^\d\n]*(\d+(\.\d+){1,3})"); if (!m.Success) return false; Version v; return Version.TryParse(m.Groups[1].Value, out v) && (fv != null ? v > fv : m.Groups[1].Value == version); })
                .GroupBy(p => p.Split('\n')[0].Trim()).Select(g => g.First()).ToList();   // (a version written twice is shown once)
            // (a version before its release has no section of its own yet: its notes are the newest section, "Unreleased")
            if (keep.Count == 0 && from == null) keep = parts.Where(p => p.StartsWith("## ")).Take(1).ToList();
            return keep;
        }
        void UpdateDot()
        {
            if (win.FindName("BtnUpdateDot") is UIElement d) d.Visibility = newerLab != null ? Visibility.Visible : Visibility.Collapsed;
            // a newer Lab is out: the button turns orange and names it; up to date it stays plain
            if (win.FindName("BtnUpdateLbl") is TextBlock l) l.Text = newerLab != null ? "Update to " + newerLab : "Update";
            if (win.FindName("BtnUpdate") is Button ub)
            {
                ub.Visibility = newerLab != null ? Visibility.Visible : Visibility.Collapsed;   // (only when there is one: More has "Check for updates")
                if (newerLab != null) { ub.Foreground = Brush("#FFA45C"); ub.Background = Brush("#2E2219"); }
                else { ub.ClearValue(Control.ForegroundProperty); ub.ClearValue(Control.BackgroundProperty); }
            }
            if (win.FindName("BtnUpdate") is Button b) b.ToolTip =newerLab != null ? $"Version {newerLab} is out (this is {Updates.Mine}): click to update" : $"Look for a newer Test Lab (this is {Report.Version}). Right-click: what's new in this version";
        }

        Window updating;   // (one update at a time: a second press brings its window forward)
        // back: the older version to go back to, where none was kept (GoBack.cs).
        void UpdateLab(string back = null)
        {
            if (updating != null) { updating.Activate(); return; }
            // the window that shows each step
            var w = LabFrame(back == null ? "Update the Test Lab" : "Go back to " + back, 460, 0, false); updating = w; w.Closed += (s, e) => updating = null;
            var sp = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            var steps = new StackPanel();
            var names = new[] { back == null ? "Checking for a newer version" : "Looking for version " + back, "Downloading", "Verifying the download", "Installing", "Restarting" };
            var marks = names.Select(n =>
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var m = new TextBlock { Width = 22, FontFamily = LabFont.Icons, FontSize = 12, Foreground = Brush(Txt3C), VerticalAlignment = VerticalAlignment.Center, Text = "" };
                var d = new TextBlock { FontSize = 12, Foreground = Brush(Txt2C), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(d, Dock.Right);
                row.Children.Add(m); row.Children.Add(d); row.Children.Add(new TextBlock { Text = n, FontSize = 13, Foreground = Brush(Txt3C), VerticalAlignment = VerticalAlignment.Center });
                steps.Children.Add(row); return Tuple.Create(m, (TextBlock)row.Children[2], d);
            }).ToArray();
            var bar = new ProgressBar { Height = 4, Margin = new Thickness(0, 14, 0, 0), Maximum = 100, Foreground = Brush(GoodC), Background = Brush(LineC), IsIndeterminate = true };
            var msg = new TextBlock { Margin = new Thickness(0, 12, 0, 0), FontSize = 12.5, Foreground = Brush(Txt2C), TextWrapping = TextWrapping.Wrap };
            var close = new Button { Content = "Cancel", Style = (Style)win.TryFindResource("Tool"), Height = 32, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(16, 6, 16, 6) };
            sp.Children.Add(steps); sp.Children.Add(bar); sp.Children.Add(msg); sp.Children.Add(close);
            SetFrame(w, sp);
            bool cancel = false, over = false; close.Click += (s, e) => { if (over) w.Close(); else { cancel = true; close.IsEnabled = false; msg.Text = "Stopping…"; } };
            w.Closing += (s, e) => { if (!over) cancel = true; };

            int at = -1;
            Action<int, string> step = (i, detail) => w.Dispatcher.Invoke(() =>
            {
                for (int n = 0; n < marks.Length; n++)
                {
                    var (m, t, d) = (marks[n].Item1, marks[n].Item2, marks[n].Item3);
                    m.Text = n < i ? "" : n == i ? "" : ""; m.Foreground = Brush(n < i ? GoodC : n == i ? AccC : Txt3C);
                    t.Foreground = Brush(n <= i ? TxtC : Txt3C); t.FontWeight = n == i ? FontWeights.SemiBold : FontWeights.Normal;
                    if (n == i && detail != null) d.Text = detail; else if (n > i) d.Text = "";
                }
                at = i;
            });
            Action<double> pct = p => w.Dispatcher.Invoke(() => { bar.IsIndeterminate = p < 0; if (p >= 0) bar.Value = p; });
            Action<string, bool> end = (text, good) => w.Dispatcher.Invoke(() =>
            {
                U.Log(Lab.R("lab-updates.txt"), $"{DateTime.Now:s} from {Report.Version}: {(good ? "ok" : "FAILED")}: {text}");   // (the Lab's own update log)
                over = true; msg.Text = text; msg.Foreground = Brush(good ? Txt2C : BadC); close.Content = "Close"; close.IsEnabled = true;
                bar.IsIndeterminate = false; if (!good) { bar.Foreground = Brush(BadC); if (at >= 0) { marks[at].Item1.Text = ""; marks[at].Item1.Foreground = Brush(BadC); } }
            });
            w.Show();

            var dir = Path.Combine(Lab.Cache, "LabUpdate");
            Task.Run(() =>
            {
                try
                {
                    step(0, null);
                    if (Report.TestCopy && !Report.Preview) { end("This is a test copy: it is not updated.", true); return; }
                    if (Runner.Current != null) { end("A benchmark is running. Update when it is over.", false); return; }
                    var newest = back == null ? Updates.Releases().FirstOrDefault() : Updates.Release(back); string ready = back == null ? "The new version is ready." : $"Version {back} is ready.", again = back == null ? "press Update again" : "go back again";
                    if (newest == null) { end(back == null ? "There is no release to install on the Test Lab's GitHub page." : $"Version {back} is not on the Test Lab's GitHub page.", false); return; }
                    var theirs = newest.Version;
                    if (back == null && !Updates.IsNewer(theirs)) { step(0, null); w.Dispatcher.Invoke(() => { foreach (var x in marks) { x.Item2.Foreground = Brush(Txt3C); x.Item2.FontWeight = FontWeights.Normal; }   // (nothing after the check is done: its steps stay plain)
                     marks[0].Item1.Text = ""; marks[0].Item1.Foreground = Brush(GoodC); marks[0].Item3.Text = "none"; }); end($"This is the newest version ({Updates.Mine}).", true); w.Dispatcher.Invoke(() => { newerLab = null; UpdateDot(); }); return; }
                    var url = newest.Url; var digest = newest.Sha256;
                    step(0, newest.Number);

                    // download, with MB and percent
                    Directory.CreateDirectory(dir); var zip = Path.Combine(dir, "update" + (Os.Name == "Linux" ? ".tar.gz" : ".zip"));
                    // (one downloaded before and not installed, a game was running: not downloaded again)
                    if (digest != "" && Sha256Of(zip).Equals(digest, StringComparison.OrdinalIgnoreCase)) { step(1, "already here"); pct(100); }
                    else
                    {
                    step(1, "starting");
                    var req = (HttpWebRequest)WebRequest.Create(url); req.UserAgent = "Leonida-Test-Lab"; req.ReadWriteTimeout = 30000;   // (5 minutes else)
                    using (var resp = req.GetResponse())
                    using (var src = resp.GetResponseStream())
                    using (var dst = File.Create(zip))
                    {
                        long total = resp.ContentLength, got = 0; var buf = new byte[1 << 16]; int n; var last = DateTime.MinValue;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (cancel) break;
                            dst.Write(buf, 0, n); got += n;
                            if ((DateTime.Now - last).TotalMilliseconds > 150)
                            {
                                last = DateTime.Now;
                                step(1, total > 0 ? $"{got / 1048576.0:0.0} of {total / 1048576.0:0.0} MB · {got * 100 / total}%" : $"{got / 1048576.0:0.0} MB");
                                pct(total > 0 ? got * 100.0 / total : -1);
                            }
                        }
                        if (!cancel) { step(1, $"{got / 1048576.0:0.0} MB"); pct(100); }
                        if (!cancel && total > 0 && got != total) { end($"The download stopped early ({got / 1048576.0:0.0} of {total / 1048576.0:0.0} MB). Try again.", false); return; }
                    }
                    }
                    if (cancel) { end("Stopped. Nothing was changed.", false); return; }
                    step(2, null); pct(-1);

                    // verify: the checksum GitHub publishes for the file (when it has one), then that it holds a Test Lab program
                    if (digest == "") { end("GitHub publishes no checksum for this download, so it cannot be checked. Nothing was changed.", false); return; }
                    if (!Sha256Of(zip).Equals(digest, StringComparison.OrdinalIgnoreCase)) { end("The download did not match the checksum GitHub publishes for it. Nothing was changed.", false); return; }
                    var unz = Path.Combine(dir, "files"); if (Directory.Exists(unz)) Directory.Delete(unz, true);
                    Updates.Unpack(zip, unz);
                    var newExe = Directory.GetFiles(unz, Updates.Program, SearchOption.AllDirectories).FirstOrDefault();
                    var inside = Shell.VersionOf(newExe);   // (null: not a Test Lab program)
                    if (inside == null) { end("The download does not hold a Test Lab program. Nothing was changed.", false); return; }
                    // (the program itself must be the newer version, not only the release's name: else it would be offered again after every restart)
                    if (back != null ? inside != newest.Version3 : inside < theirs || !Updates.IsNewer(inside)) { end($"The program in version {newest.Number}'s download says it is {inside.ToString(3)}. Nothing was changed.", false); return; }
                    step(2, "ok");
                    if (cancel) { end("Stopped. Nothing was changed.", false); return; }

                    // install: the notes and Data\App beside the program (never Settings.txt, builds, saves or results); the program itself on restart
                    // (refused while a game or a test runs: then nothing is copied, so the running program and its Data\App stay matched)
                    bool go = w.Dispatcher.Invoke(() =>
                    {
                        if (cancel) { end("Stopped. Nothing was changed.", false); return false; }
                        if ((playProc != null && !playProc.HasExited) || U.PlayingNow()) { end($"{ready} A game is running: close it, then {again}.", false); return false; }
                        if (Runner.Current != null) { end($"{ready} A benchmark is running: {again} when it is over.", false); return false; }
                        if (Runner.Warming != null) { end($"{ready} Shaders are being warmed up: {again} when that is done (or Stop it).", false); return false; }
                        // (from here no test, warm-up or game starts until the files are in place: held right after the checks, so none can in between)
                        if (!Runner.BeginCleanup("the update")) { end($"{ready} The Test Lab is busy: {again} in a moment.", false); return false; }
                        installing = true; Runner.Stop(); close.IsEnabled = false; step(3, null); return true;
                    });
                    if (!go) return;
                    string wrong; try { wrong = Install(newExe, back != null); } catch (Exception ex) { Diagnostics.Log("install an update", ex); wrong = "Could not install it: " + ex.Message; }
                    w.Dispatcher.Invoke(() =>
                    {
                        installing = false; if (wrong != null) { Runner.Cleaning = false; EnsureRunner(false); end(wrong, false); return; }
                        step(3, "ok");
                        // restart: the Test Lab swaps its program and opens again
                        step(4, $"to {newest.Number}"); over = true; close.IsEnabled = false; U.Log(Lab.R("lab-updates.txt"), $"{DateTime.Now:s} from {Report.Version} to {newest.Number}: installed, restarting");
                        updateWith = null; restarting = true; Directory.CreateDirectory(Lab.R("agent-requests"));   // (the window restarts on its next tick, already as the new program)
                    });
                }
                catch (Exception ex) { end(cancel ? "Stopped. Nothing was changed." : "Could not update: " + ex.Message, false); }
            });
        }
        static string Sha256Of(string file) { if (!File.Exists(file)) return ""; using (var f = File.OpenRead(file)) using (var sha = SHA256.Create()) return Convert.ToHexString(sha.ComputeHash(f)); }
        // The new program and its files in the place of the ones in use (not on the window's thread: over 100 MB). Null: done; else what
        // to say. What is replaced is kept first: an install that fails half-way puts all of it back.
        static string Install(string newExe, bool back)
        {
            var from = Path.GetDirectoryName(newExe); var here = AppDomain.CurrentDomain.BaseDirectory; var before = WayBack.Folder + ".new";
            try { KeepParts(from, here, before); } catch (Exception ex) { return "Could not keep a copy of the files in use (" + ex.Message + "). Nothing was changed."; }
            // (the program first, then its files: one that fails puts the program back)
            WayBack.LoadParts(); var swapErr = SwapProgram(newExe, out var kept); if (swapErr != null) return "Could not put the new program in place (" + swapErr + "). Nothing was changed.";
            try { CopyParts(from); }
            catch (Exception ex)
            {
                // (the new program stays when the old one's name cannot be given back: it puts its own files in at its first start, FinishUpdate)
                Exception stays = null; try { UnswapProgram(kept); } catch (Exception e) { stays = e; }
                if (WayBack.PutBack(before, here) == null) try { Directory.Delete(before, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                return "Could not install its files (" + ex.Message + "). " + (stays == null ? "The program in use was kept." : "The new program is in place already (" + stays.Message + "): close the Test Lab and open it again, and it finishes the update.");
            }
            // (kept to go back to; not a preview, whose number is that of the version it comes before)
            try { if (back) WayBack.End(); else if (!Report.Preview) { WayBack.Keep(kept, ProgramPath, before, Shell.VersionOf(newExe).ToString(3)); updated = true; } }
            catch (Exception ex) { Diagnostics.Log(back ? "forget the version gone back to" : "keep the version before this update", ex); }   // (the update itself is in place)
            try { if (Directory.Exists(before)) Directory.Delete(before, true); if (Report.Preview) File.Delete(Path.Combine(here, "PREVIEW, READ THIS FIRST.txt")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (its note no longer holds)
            return null;
        }
        // The files beside the program that an update replaces (as CopyParts), copied to "kept" and, when it fails, back again, and
        // those it brought new taken away (Brought): else the version in use went on with some of the new version's parts.
        internal static void KeepParts(string from, string here, string kept)
        {
            if (Directory.Exists(kept)) Directory.Delete(kept, true); Directory.CreateDirectory(kept);
            foreach (var name in PartsOf(from))
            {
                var old = Path.Combine(here, name); if (!File.Exists(old)) { U.Append(Path.Combine(kept, WayBack.Brought), name); continue; }
                var to = Path.Combine(kept, name); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(old, to, true);
            }
        }
    }
}
