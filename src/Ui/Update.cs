// Update, in the top bar: the newest Test Lab release on GitHub, downloaded and put in place with one click.
//   Shows each step while it happens: checking, downloading (MB and %), verifying, installing, restarting.
//   Only the Test Lab's own files are replaced (its program, its notes, Data\App); builds, results and settings stay.
using System;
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
        string newerLab;   // (a newer release's version, found at start: the Update button gets a dot)

        void UpdateLater()
        {
            if (!(win.FindName("BtnUpdate") is Button b)) return;
            b.Click += (s, e) => UpdateLab(); b.MouseRightButtonUp += (s, e) => LabNotes();
            // the first start of a new version (after an update): its own patch notes, once
            var seen = Lab.Get("LabVersionSeen", ""); Lab.Set("LabVersionSeen", Report.Version);
            if (seen != "" && seen != Report.Version) U.Log(Lab.R("lab-updates.txt"), $"{DateTime.Now:s} now running {Report.Version} (was {seen}): ok");
            // (--wait: the Update button of the version before started this one. The person asked for the newest version, and that
            //  one could go no further than here: so this one goes on by itself, once. Unzipped by hand: the box below asks.)
            bool goOn = Environment.GetCommandLineArgs().Contains("--wait");
            if (seen != "" && seen != Report.Version) win.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (goOn) { UpdateLab(seen); return; }
                LabNotes(seen);
                // (the box that offers the newest version stays away while the notes are open: it comes when they are closed)
                foreach (Window n in win.OwnedWindows) n.Closed += (s, e) => win.Dispatcher.BeginInvoke(new Action(() => { if (newerLab != null) OfferUpdate(newerLab); }));
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Task.Run(async () =>
            {
                await Task.Delay(8000);
                try { var v = NewerVersion(out _); win.Dispatcher.Invoke(() => { newerLab = v; UpdateDot(); if (v != null) OfferUpdate(v); }); } catch { }
            });
        }
        // At start, when a newer version is out: a box that says so, with Update now (the Update button's own steps) and
        // Not now (asked again at the next start; the Update button keeps its dot). Not while a test, a warm-up or a game
        // runs, or while another of the Test Lab's windows is open (the first-start question, a dialog): the dot is enough
        // then. It does not hold the window up (the queue, agents and timers go on while it is open).
        Window offer;
        void OfferUpdate(string v)
        {
            if (offer != null || updating != null || Runner.Current != null || Runner.Warming != null || (playProc != null && !playProc.HasExited) || U.PlayingNow()) return;
            if (win.OwnedWindows.Count > 0 || !win.IsVisible) return;
            var w = LabFrame("Update available", 440, 0, false); offer = w; w.Closed += (s, e) => offer = null;
            var sp = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            sp.Children.Add(new TextBlock { Text = $"Version {v} of the Test Lab is out", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) });
            sp.Children.Add(new TextBlock { Text = $"This is {Report.Version}. Update now downloads it from the Test Lab's GitHub page, checks it and restarts the Test Lab. Your builds, results and settings stay.", FontSize = 12.5, Foreground = Brush(Txt2C), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            var later = new Button { Content = "Not now", Style = (Style)win.TryFindResource("Tool"), Height = 32, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
            var now = new Button { Content = "Update now", Style = (Style)win.TryFindResource("Tool"), Height = 32, Padding = new Thickness(16, 6, 16, 6), Background = Brush("#FFA45C"), Foreground = Brush("#120F18"), FontWeight = FontWeights.SemiBold, IsDefault = true };
            later.Click += (s, e) => w.Close(); now.Click += (s, e) => { w.Close(); UpdateLab(); };
            row.Children.Add(later); row.Children.Add(now); sp.Children.Add(row);
            SetFrame(w, sp); w.Show(); now.Focus();
        }
        // A window in the Test Lab's own frame (as its dialogs: the dark bar with the LTL mark, its title and a close
        // button; no Windows title bar). Resizable ones keep a border to drag. The content goes in with SetFrame.
        internal Window LabFrame(string title, double width, double height, bool resize = true)
        {
            var w = new Window { Title = title, Width = width, Owner = win, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush("#1A1623"), Foreground = Brush(TxtC),
                FontFamily = new FontFamily("Segoe UI"), WindowStyle = WindowStyle.None, ResizeMode = resize ? ResizeMode.CanResize : ResizeMode.NoResize, BorderBrush = Brush("#3A3048"), BorderThickness = new Thickness(1), UseLayoutRounding = true };
            if (height > 0) w.Height = height; else w.SizeToContent = SizeToContent.Height;
            System.Windows.Shell.WindowChrome.SetWindowChrome(w, new System.Windows.Shell.WindowChrome { CaptionHeight = 44, ResizeBorderThickness = new Thickness(resize ? 6 : 0), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            var dock = new DockPanel();
            var bar = new Grid { Height = 44, Background = Brush("#17131F") }; DockPanel.SetDock(bar, Dock.Top);
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            left.Children.Add(new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(7), Background = Brush(AccC), Child = new TextBlock { Text = "LTL", FontSize = 9.5, FontWeight = FontWeights.Black, Foreground = Brush("#17131F"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            left.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            bar.Children.Add(left);
            var x = new Button { HorizontalAlignment = HorizontalAlignment.Right, Width = 44, Cursor = System.Windows.Input.Cursors.Hand, Foreground = Brush("#C4BBD1"), ToolTip = "Close",
                Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate TargetType=\"Button\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><Border x:Name=\"b\" Background=\"Transparent\"><TextBlock Text=\"&#xE8BB;\" FontFamily=\"Segoe MDL2 Assets\" FontSize=\"10\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" Foreground=\"{TemplateBinding Foreground}\"/></Border><ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"b\" Property=\"Background\" Value=\"#C42B1C\"/></Trigger></ControlTemplate.Triggers></ControlTemplate>") };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(x, true); x.Click += (s, e) => w.Close(); bar.Children.Add(x);
            dock.Children.Add(bar); w.Content = dock;
            w.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) w.Close(); };
            return w;
        }
        internal static void SetFrame(Window w, UIElement content) => ((DockPanel)w.Content).Children.Add(content);

        // The Test Lab's own CHANGELOG.md (beside the program): the sections newer than "from" (or this version's alone)
        void LabNotes(string from = null)
        {
            var f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CHANGELOG.md"); if (!File.Exists(f)) return;
            var text = File.ReadAllText(f).Replace("\r", ""); var parts = System.Text.RegularExpressions.Regex.Split(text, @"(?m)^(?=## )");
            Version fv = null; if (from != null) Version.TryParse(from, out fv);
            var keep = parts.Where(p => { var m = System.Text.RegularExpressions.Regex.Match(p, @"^## \D*(\d+(\.\d+){1,3})"); if (!m.Success) return false; Version v; return Version.TryParse(m.Groups[1].Value, out v) && (fv != null ? v > fv : m.Groups[1].Value == Report.Version); })
                .GroupBy(p => p.Split('\n')[0].Trim()).Select(g => g.First()).ToList();   // (a version written twice is shown once)
            if (keep.Count == 0) return;
            ShowNotes($"What's new in the Test Lab {Report.Version}", string.Join("\n", keep));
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
            if (win.FindName("BtnUpdate") is Button b) b.ToolTip =newerLab != null ? $"Version {newerLab} is out (this is {Report.Version}): click to update" : $"Look for a newer Test Lab (this is {Report.Version}). Right-click: what's new in this version";
        }

        Window updating;   // (one update at a time: a second press brings its window forward)
        // from: this version was itself put in place a moment ago by an update from that one, and goes on to the newest.
        void UpdateLab(string from = null)
        {
            if (updating != null) { updating.Activate(); return; }
            // the window that shows each step
            var w = LabFrame("Update the Test Lab", 460, 0, false); updating = w; w.Closed += (s, e) => updating = null;
            var sp = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            var steps = new StackPanel();
            var names = new[] { "Checking for a newer version", "Downloading", "Verifying the download", "Installing", "Restarting" };
            var marks = names.Select(n =>
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var m = new TextBlock { Width = 22, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, Foreground = Brush(Txt3C), VerticalAlignment = VerticalAlignment.Center, Text = "" };
                var d = new TextBlock { FontSize = 12, Foreground = Brush(Txt2C), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(d, Dock.Right);
                row.Children.Add(m); row.Children.Add(d); row.Children.Add(new TextBlock { Text = n, FontSize = 13, Foreground = Brush(Txt3C), VerticalAlignment = VerticalAlignment.Center });
                steps.Children.Add(row); return Tuple.Create(m, (TextBlock)row.Children[2], d);
            }).ToArray();
            var bar = new ProgressBar { Height = 4, Margin = new Thickness(0, 14, 0, 0), Maximum = 100, Foreground = Brush(GoodC), Background = Brush(LineC), IsIndeterminate = true };
            var msg = new TextBlock { Margin = new Thickness(0, 12, 0, 0), FontSize = 12.5, Foreground = Brush(Txt2C), TextWrapping = TextWrapping.Wrap };
            var close = new Button { Content = "Cancel", Style = (Style)win.TryFindResource("Tool"), Height = 32, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(16, 6, 16, 6) };
            if (from != null) sp.Children.Add(new TextBlock { Text = $"Version {Report.Version} is in place. It now goes on to the newest version by itself. Your builds, results and settings stay.", FontSize = 12.5, Foreground = Brush(Txt2C), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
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
                if (from != null && !good) text = text.TrimEnd('.') + $".\n\nVersion {Report.Version} is installed and works as usual. " + (newerLab != null ? $"To go on to {newerLab}, press Update at the top." : "It looks for the newest version again at the next start.");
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
                    if (Runner.Current != null) { end("A benchmark is running. Update when it is over.", false); return; }
                    var newest = LabReleases.Get(Repo, LabReleases.IsWindowsFile).FirstOrDefault();
                    if (newest == null) { end("There is no release to install on the Test Lab's GitHub page.", false); return; }
                    Version.TryParse(Report.Version, out var mine); var theirs = newest.Version;
                    if (from != null && theirs <= mine) { w.Dispatcher.Invoke(() => { over = true; w.Close(); LabNotes(from); }); return; }   // (nothing newer yet: an ordinary first start)
                    if (theirs > mine) w.Dispatcher.Invoke(() => { newerLab = newest.Number; UpdateDot(); });
                    if (mine != null && theirs != null && theirs <= mine) { step(0, null); w.Dispatcher.Invoke(() => { foreach (var x in marks) { x.Item2.Foreground = Brush(Txt3C); x.Item2.FontWeight = FontWeights.Normal; }   // (nothing after the check is done: its steps stay plain)
                     marks[0].Item1.Text = ""; marks[0].Item1.Foreground = Brush(GoodC); marks[0].Item3.Text = "none"; }); end($"This is the newest version ({Report.Version}).", true); w.Dispatcher.Invoke(() => { newerLab = null; UpdateDot(); }); return; }
                    var url = newest.Url; var digest = newest.Sha256;
                    step(0, newest.Number);

                    // download, with MB and percent
                    Directory.CreateDirectory(dir); var zip = Path.Combine(dir, "update.zip");
                    step(1, "starting");
                    var req = (HttpWebRequest)WebRequest.Create(url); req.UserAgent = "Leonida-Test-Lab";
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
                    if (cancel) { end("Stopped. Nothing was changed.", false); return; }
                    step(2, null); pct(-1);

                    // verify: the checksum GitHub publishes for the file (when it has one), then that it holds a Test Lab program
                    if (digest == "") { end("GitHub publishes no checksum for this download, so it cannot be checked. Nothing was changed.", false); return; }
                    {
                        string h; using (var f = File.OpenRead(zip)) using (var sha = SHA256.Create()) h = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
                        if (!h.Equals(digest, StringComparison.OrdinalIgnoreCase)) { end("The download did not match the checksum GitHub publishes for it. Nothing was changed.", false); return; }
                    }
                    var unz = Path.Combine(dir, "files"); if (Directory.Exists(unz)) Directory.Delete(unz, true);
                    ZipFile.ExtractToDirectory(zip, unz);
                    var newExe = Directory.GetFiles(unz, "Leonida Test Lab.exe", SearchOption.AllDirectories).FirstOrDefault();
                    var inside = LabExe.VersionOf(newExe);   // (null: not a Test Lab program)
                    if (inside == null) { end("The download does not hold a Test Lab program. Nothing was changed.", false); return; }
                    // (the program itself must be the newer version, not only the release's name: else it would be offered again after every restart)
                    if (inside < theirs || (mine != null && inside <= mine)) { end($"The program in version {newest.Number}'s download says it is {inside.ToString(3)}. Nothing was changed.", false); return; }
                    step(2, "ok");
                    if (cancel) { end("Stopped. Nothing was changed.", false); return; }

                    // install: the notes and Data\App beside the program (never Settings.txt, builds, saves or results); the program itself on restart
                    // (refused while a game or a test runs: then nothing is copied, so the running program and its Data\App stay matched)
                    w.Dispatcher.Invoke(() =>
                    {
                        if ((playProc != null && !playProc.HasExited) || U.PlayingNow()) { end("The new version is ready. A game is running: close it, then press Update again.", false); return; }
                        if (Runner.Current != null) { end("The new version is ready. A benchmark is running: press Update again when it is over.", false); return; }
                        if (Runner.Warming != null) { end("The new version is ready. Shaders are being warmed up: press Update again when that is done (or Stop it).", false); return; }
                        step(3, null);
                        // (here, on the window's thread, right after the checks: no test can start in between, as a request read
                        //  seconds later could find. The program first, then its files: one that fails puts the program back.)
                        Runner.Stop();
                        var swapErr = SwapProgram(newExe, out var kept);
                        if (swapErr != null) { EnsureRunner(false); end("Could not put the new program in place (" + swapErr + "). Nothing was changed.", false); return; }
                        try
                        {
                            var root = Path.GetDirectoryName(newExe); var here = AppDomain.CurrentDomain.BaseDirectory;
                            foreach (var name in new[] { "CHANGELOG.md", "README.txt", "AGENTS.md", "LICENSE.txt" })
                                if (File.Exists(Path.Combine(root, name))) File.Copy(Path.Combine(root, name), Path.Combine(here, name), true);
                            var app = Path.Combine(root, "Data", "App"); if (Directory.Exists(app)) CopyDir(app, Path.Combine(here, "Data", "App"));
                        }
                        catch (Exception ex) { try { UnswapProgram(kept); } catch { } EnsureRunner(false); end("Could not install its files (" + ex.Message + "). The program in use was kept.", false); return; }
                        step(3, "ok");
                        // restart: the Test Lab swaps its program and opens again
                        step(4, $"to {newest.Number}"); over = true; close.IsEnabled = false; U.Log(Lab.R("lab-updates.txt"), $"{DateTime.Now:s} from {Report.Version} to {newest.Number}: installed, restarting");
                        updateWith = null; restarting = true; Directory.CreateDirectory(Lab.R("agent-requests"));   // (the window restarts on its next tick, already as the new program)
                    });
                }
                catch (Exception ex) { try { Directory.Delete(dir, true); } catch { } end("Could not update: " + ex.Message, false); }   // (a full disk: what was downloaded goes)
            });
        }
    }
}
