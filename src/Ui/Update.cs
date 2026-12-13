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
            if (seen != "" && seen != Report.Version) win.Dispatcher.BeginInvoke(new Action(() => LabNotes(seen)), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Task.Run(async () =>
            {
                await Task.Delay(8000);
                try { var v = NewerVersion(out _); win.Dispatcher.Invoke(() => { newerLab = v; UpdateDot(); }); } catch { }
            });
        }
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
            if (win.FindName("BtnUpdate") is Button b) b.ToolTip = newerLab != null ? $"Version {newerLab} is out (this is {Report.Version}): click to update" : $"Look for a newer Test Lab (this is {Report.Version}). Right-click: what's new in this version";
        }

        void UpdateLab()
        {
            // the window that shows each step
            var w = new Window { Title = "Update the Test Lab", Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Owner = win, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush(BgC) };
            var sp = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            var head = new TextBlock { Text = "Update the Test Lab", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) };
            var steps = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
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
            sp.Children.Add(head); sp.Children.Add(steps); sp.Children.Add(bar); sp.Children.Add(msg); sp.Children.Add(close);
            w.Content = sp;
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
                    var j = Json.Parse(Net.Get("https://api.github.com/repos/" + Repo + "/releases/latest"));
                    var tm = System.Text.RegularExpressions.Regex.Match(Json.S(j, "tag_name") ?? "", @"\d+(\.\d+){1,3}");
                    if (!tm.Success) { end("The newest release has no version number in its name.", false); return; }
                    Version mine, theirs; Version.TryParse(Report.Version, out mine); Version.TryParse(tm.Value.Contains(".") ? tm.Value : tm.Value + ".0", out theirs);
                    if (mine != null && theirs != null && theirs <= mine) { step(1, null); w.Dispatcher.Invoke(() => { foreach (var x in marks) x.Item2.Foreground = Brush(Txt3C); marks[0].Item1.Text = ""; marks[0].Item1.Foreground = Brush(GoodC); marks[0].Item3.Text = "none"; }); end($"This is the newest version ({Report.Version}).", true); w.Dispatcher.Invoke(() => { newerLab = null; UpdateDot(); }); return; }
                    object asset = null; if (Json.At(j, "assets") is System.Collections.IList al) foreach (var a in al) if ((Json.S(a, "name") ?? "").EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { asset = a; break; }
                    if (asset == null) { end($"Version {tm.Value} has no zip to download yet. Try again later.", false); return; }
                    var url = Json.S(asset, "browser_download_url"); var digest = (Json.S(asset, "digest") ?? "").Replace("sha256:", "");
                    step(0, tm.Value);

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
                    if (digest != "")
                    {
                        string h; using (var f = File.OpenRead(zip)) using (var sha = SHA256.Create()) h = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
                        if (!h.Equals(digest, StringComparison.OrdinalIgnoreCase)) { end("The download did not match the checksum GitHub publishes for it. Nothing was changed.", false); return; }
                    }
                    var unz = Path.Combine(dir, "files"); if (Directory.Exists(unz)) Directory.Delete(unz, true);
                    ZipFile.ExtractToDirectory(zip, unz);
                    var newExe = Directory.GetFiles(unz, "Leonida Test Lab.exe", SearchOption.AllDirectories).FirstOrDefault();
                    string theirsName = null; try { theirsName = System.Reflection.AssemblyName.GetAssemblyName(newExe).Name; } catch { }
                    if (newExe == null || theirsName != System.Reflection.Assembly.GetExecutingAssembly().GetName().Name) { end("The download does not hold a Test Lab program. Nothing was changed.", false); return; }
                    step(2, "ok");
                    if (cancel) { end("Stopped. Nothing was changed.", false); return; }

                    // install: the notes and Data\App beside the program (never Settings.txt, builds, saves or results); the program itself on restart
                    step(3, null);
                    var root = Path.GetDirectoryName(newExe); var here = AppDomain.CurrentDomain.BaseDirectory;
                    foreach (var name in new[] { "CHANGELOG.md", "README.txt", "AGENTS.md", "LICENSE.txt" })
                        if (File.Exists(Path.Combine(root, name))) File.Copy(Path.Combine(root, name), Path.Combine(here, name), true);
                    var app = Path.Combine(root, "Data", "App"); if (Directory.Exists(app)) CopyDir(app, Path.Combine(here, "Data", "App"));
                    step(3, "ok");

                    // restart: the Test Lab swaps its program and opens again (refused while a game or a test runs)
                    w.Dispatcher.Invoke(() =>
                    {
                        if ((playProc != null && !playProc.HasExited) || U.PlayingNow()) { end("The new version is ready. A game is running: close it, then press Update again.", false); return; }
                        if (Runner.Current != null) { end("The new version is ready. A benchmark is running: press Update again when it is over.", false); return; }
                        step(4, $"to {tm.Value}"); over = true; close.IsEnabled = false;
                        var rq = Lab.R("agent-requests"); Directory.CreateDirectory(rq);
                        var tmp = Path.Combine(rq, "update.tmp"); File.WriteAllText(tmp, Json.Write(new System.Collections.Generic.Dictionary<string, object> { ["action"] = "restart", ["data"] = new System.Collections.Generic.Dictionary<string, object> { ["with"] = newExe } }));
                        File.Move(tmp, Path.Combine(rq, $"restart-update-{DateTime.Now:HHmmss}.json"));
                    });
                }
                catch (Exception ex) { end("Could not update: " + ex.Message, false); }
            });
        }
    }
}
