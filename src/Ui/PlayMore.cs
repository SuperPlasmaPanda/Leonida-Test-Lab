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
    public class PlaySession { public string Build; public DateTime Start; public int Secs, Code; public string End; public bool Ok => Code == 0 || Code == 1 || Code == -1; }

    public partial class MainUi
    {
        // ---------------- sessions: Results\Internal\play-sessions.csv, one line a session ----------------
        static string SessionsFile => Lab.R("play-sessions.csv");
        internal static void SaveSession(string build, DateTime start, int secs, int code, string end)
        {
            try
            {
                var f = SessionsFile; bool fresh = !File.Exists(f);
                File.AppendAllText(f, (fresh ? "build,start,seconds,exit_code,end\r\n" : "") + string.Join(",", new[] { build, start.ToString("s"), secs.ToString(), code.ToString(), (end ?? "").Replace(",", ";") }) + "\r\n");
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
                    list.Add(new PlaySession { Build = r.Get("build"), Start = st, Secs = s, Code = c, End = r.Get("end") });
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
            SaveSession(build, start, secs, code, end); sessions = null;
            if (Lab.Get("RestorePlay", "1") == "1" && win.WindowState == WindowState.Minimized) { win.WindowState = WindowState.Normal; win.Activate(); }
            bool ok = code == 0 || code == 1 || code == -1;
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
            playNote.LostFocus += (s, e) => { if (playNote.Tag is string b) { Lab.Set("Note:" + b, playNote.Text.Replace("\r", "").Replace("\n", "\\n")); if (playNote.Text.Trim() == "") playNote.Visibility = Visibility.Collapsed; } };
            outer.Children.Insert(outer.Children.IndexOf(playTools) + 1, playNote);
        }

        void FillPlayMore(KnownBuild k, string build)
        {
            try
            {
                EnsurePlayMore();
                if (build == null) { playMeta.Visibility = playWarn.Visibility = playTools.Visibility = playNote.Visibility = Visibility.Collapsed; return; }
                var mine = Sessions().Where(s => s.Build == build).OrderByDescending(s => s.Start).ToList();
                var sig = build + "|" + mine.Count + "|" + (DateTime.UtcNow.Ticks / TimeSpan.FromSeconds(20).Ticks) + "|" + shaderSize + "|" + warming + "|" + warmStep + "|" + updateNote;
                if (sig == playMoreSig) return; playMoreSig = sig;
                // last played · total · health
                playMeta.Inlines.Clear(); playMeta.Visibility = Visibility.Visible;
                if (mine.Count == 0) playMeta.Inlines.Add(new System.Windows.Documents.Run("Not played from here yet") { Foreground = Brush("#B5ACC4") });
                else
                {
                    var last = mine[0];
                    playMeta.Inlines.Add(new System.Windows.Documents.Run($"Last played {Ago(last.Start)}  ·  {Dur(mine.Sum(s => s.Secs))} in all  ·  "));
                    if (!last.Ok) playMeta.Inlines.Add(new System.Windows.Documents.Run($"crashed after {last.Secs / 60}:{last.Secs % 60:00} last time") { Foreground = Brush(BadC), FontWeight = FontWeights.SemiBold });
                    else { int run = mine.TakeWhile(s => s.Ok).Count(); playMeta.Inlines.Add(new System.Windows.Documents.Run(run == 1 ? "closed normally last time" : $"stable, {run} sessions") { Foreground = Brush(GoodC) }); }
                    playMeta.ToolTip = "Sessions started with Play:\n" + string.Join("\n", mine.Take(8).Select(s => $"{s.Start:d MMM HH:mm}   {Dur(s.Secs)}   {(s.Ok ? "closed normally" : s.End)}"));
                }
                // the check before Play (never blocks it)
                var warn = PreLaunch(k); playWarn.Text = warn.Count == 0 ? "" : "⚠ " + string.Join("  ·  ", warn.Select(w => w.Item1));
                playWarn.ToolTip = warn.Count == 0 ? null : string.Join("\n", warn.Select(w => w.Item2)) + "\n\nPlay still starts: these are only warnings.";
                playWarn.Visibility = warn.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                // tools
                playTools.Children.Clear(); playTools.Visibility = Visibility.Visible;
                bool pinned = Pins().Contains(build);
                playTools.Children.Add(Tool(pinned ? "Pinned" : "Pin", pinned ? "" : "", () => { TogglePin(build); playMoreSig = null; FillPlayMore(k, build); }, pinned ? "Unpin: it goes back to its place in the library" : "Keep this build first in the library"));
                var note = (Lab.Get("Note:" + build, "") ?? "").Replace("\\n", "\n");
                playNote.Tag = build; if (!playNote.IsKeyboardFocusWithin) playNote.Text = note; playNote.Visibility = note.Trim() != "" || playNote.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Collapsed;
                playTools.Children.Add(Tool("Notes", "", () => { playNote.Visibility = Visibility.Visible; playNote.Focus(); playNote.CaretIndex = playNote.Text.Length; }, "Your own notes for this build"));
                if (k != null)
                {
                    ShaderSizeLater(k);
                    var sh = Tool(warming == build ? "Warming shaders" + (warmStep != "" ? ": " + warmStep : "…") : shaderSize.TryGetValue(build, out var sz) && sz > 0 ? $"Shaders {Bytes(sz)}" : "Shaders", "", null, ShaderTip(k));
                    // the warm-up under Play: offered for every build that has one, louder when never done for this build
            // Warm up, the small button beside Play: its label short (or how far it is), the rest in its tooltip; a dot
            // when this build was never warmed
            if (warming == null && k != null && File.Exists(k.Exe) && warmLooked.Add(k.Name) && RunningWarm(k.Exe) != null) { WarmShaders(k); return; }
            if (win.FindName("PlayWarm") is Button pw) try
            {
                bool can = File.Exists(k.Exe) && (ExeHas(k.Exe, "preload") || ExeHas(k.Exe, "prepare-shaders"));
                var at = Lab.Get("ShaderWarm:" + build, "");
                pw.Visibility = can ? Visibility.Visible : Visibility.Collapsed; pw.Tag = build; pw.IsEnabled = warming == null || warming == build;
                ((TextBlock)win.FindName("PlayWarmText")).Text = warming == build ? (warmPct >= 0 ? $"{warmPct:0}%" : "Warming…") : "Warm up";
                ((UIElement)win.FindName("PlayWarmDot")).Visibility = warming == null && at == "" ? Visibility.Visible : Visibility.Collapsed;
                pw.ToolTip = warming == build ? "Warming shaders" + (warmStep != "" ? "\n" + warmStep : "")
                    : warming != null ? $"Waiting: {U.Pretty(warming)[0]}'s shaders are being warmed"
                    : "Warm up shaders: makes them all now, on every core, so the game does not stop to make them while you play.\n"
                      + (at == "" ? "Not done yet for this build." : $"Last done {(DateTime.TryParse(at, out var wd) ? Ago(wd) : at)}.");
                var bar = (ProgressBar)win.FindName("PlayWarmBar"); bar.Visibility = warming == build && warmPct >= 0 ? Visibility.Visible : Visibility.Collapsed; bar.Value = Math.Max(0, warmPct);
            }
            catch { }
            if (warming == build && warmPct >= 0)
                {
                    // (a bar under the count: how far the warm-up is)
                    var row = (UIElement)sh.Content; var v = new StackPanel(); sh.Content = null; v.Children.Add(row);
                    v.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = warmPct, Height = 4, Margin = new Thickness(0, 4, 0, 0), Foreground = Brush(GoodC), Background = Brush("#33FFFFFF"), BorderThickness = new Thickness(0) });
                    sh.Content = v; sh.Height = 40;
                }
            sh.Click += (s, e) => ShaderMenu(k, (Button)s); playTools.Children.Add(sh);
                    playTools.Children.Add(Tool("Shortcut", "", () => DesktopShortcut(build), "Put a shortcut on the desktop that starts this build through the Test Lab (same settings and save as Play)"));
                    var log = Changelog(k); if (log != null) playTools.Children.Add(Tool("What's new", "", () => ShowLabText("What's new: " + U.Pretty(build)[0], () => U.Read(log)), Path.GetFileName(log)));
                    var upd = UpdateFor(k); if (upd != null) { var ub = Tool("Update: " + upd.Item1, "", () => AddBuildDialog(upd.Item2), $"A newer release is out: {upd.Item1}\nGet it as a new build (this one stays)\n{upd.Item2}"); ub.Foreground = Brush(GoodC); playTools.Children.Add(ub); }
                }
                if (k != null && File.Exists(k.Exe)) BuildHelpers(k);
                var pad = Pad.Describe();
                var pc = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 6), Background = Brushes.Transparent, ToolTip = pad == "" ? "No DualSense, DualShock 4 or Xbox controller found. Keyboard and mouse still work" : "Connected (read only: nothing is sent to it)" };
                pc.Children.Add(new TextBlock { Text = "\uE7FC", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, Foreground = Brush(pad == "" ? Txt3C : GoodC), VerticalAlignment = VerticalAlignment.Center });
                pc.Children.Add(new TextBlock { Text = pad == "" ? "no controller" : pad, FontSize = 11, Foreground = Brush(pad == "" ? Txt3C : Txt2C), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                playTools.Children.Add(pc);
            }
            catch { }
        }
        Button Tool(string text, string icon, Action click, string tip)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = icon, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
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
                if (ZWin.Memory(out var cm, out var lim, out var free) && free < 4096) w.Add(Tuple.Create($"{free / 1024:0.0} GB RAM free", $"Only {free / 1024:0.0} GB of RAM is free (committed {cm / 1024:0.0} of {lim / 1024:0.0} GB). Close something big for smoother play"));
                if (lim > 0 && cm / lim > 0.85) w.Add(Tuple.Create("page file nearly full", $"Windows has committed {cm / 1024:0.0} of its {lim / 1024:0.0} GB (RAM + page file): the game may fail to get memory"));
                var drive = k != null ? Path.GetPathRoot(k.Dir ?? k.Exe) : null;
                if (!string.IsNullOrEmpty(drive)) { var di = new DriveInfo(drive); if (di.IsReady && di.AvailableFreeSpace < 5L << 30) w.Add(Tuple.Create($"{Bytes(di.AvailableFreeSpace)} free on {drive.TrimEnd('\\')}", $"Low disk space on {drive}: shader caches and saves need room")); }
                var heavy = Process.GetProcesses().Where(p => { try { return p.Id != Process.GetCurrentProcess().Id && p.WorkingSet64 > 1.5 * (1L << 30) && !Engine.ProcNames.Contains(p.ProcessName); } catch { return false; } }).Select(p => p.ProcessName).Distinct().Take(3).ToList();
                if (heavy.Count > 0) w.Add(Tuple.Create("heavy programs open", "Using more than 1.5 GB of RAM each: " + string.Join(", ", heavy)));
                var nvf = k != null ? (Lab.Get("NvFix:" + k.Name, "") ?? "").Split('|')[0] : ""; if (nvf != "" && CurrentDriver() != null && nvf != CurrentDriver()) w.Add(Tuple.Create("re-apply NVIDIA fix", $"The NVIDIA crash fix was applied on driver {nvf}; the driver is {CurrentDriver()} now and may have reset it (Helpers menu)"));
                var drv = CurrentDriver(); var last = LastTestedDriver();
                if (drv != null && last != null && drv != last) w.Add(Tuple.Create("driver changed", $"The graphics driver is {drv} now; the newest test used {last}. Results may differ"));
            }
            catch { }
            preFor = k?.Name; preAt = DateTime.UtcNow; return preWarn = w;
        }
        static string driverNow; static DateTime driverAt;
        static string CurrentDriver()
        {
            if (driverNow != null && (DateTime.UtcNow - driverAt).TotalMinutes < 10) return driverNow == "" ? null : driverNow;
            driverAt = DateTime.UtcNow; driverNow = "";
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController"))
                    foreach (System.Management.ManagementObject o in s.Get()) if (((o["Name"] as string) ?? "").IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) { var v = (o["DriverVersion"] as string) ?? ""; var m = Regex.Match(v, @"(\d)\.(\d{2})\.(\d{2})\.(\d{2})$"); if (m.Success) { var digits = (v.Replace(".", "")); digits = digits.Substring(digits.Length - 5); driverNow = digits.Substring(0, 3) + "." + digits.Substring(3); } }
            }
            catch { }
            return driverNow == "" ? null : driverNow;
        }
        string LastTestedDriver()
        {
            try
            {
                var l = runInfo.Keys.Where(x => !x.EndsWith("-warm")).OrderByDescending(FileTime).FirstOrDefault(); var dir = l != null ? RunDir(l) : null;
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
                win.Dispatcher.BeginInvoke(new Action(() => { if (!shaderSize.TryGetValue(k.Name, out var o) || o != n) { shaderSize[k.Name] = n; playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); } }));
            });
        }
        string ShaderTip(KnownBuild k)
        {
            var w = Lab.Get("ShaderWarm:" + k.Name, null);
            return "Its shader cache (the game's compiled shaders and pipelines)" + (w != null ? $"\nLast warmed up {Ago(DateTime.Parse(w))}" : "") + "\nClick for: warm up, clear, open folder";
        }
        void ShaderMenu(KnownBuild k, Button at)
        {
            var m = new ContextMenu { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            Action<string, Action, bool, string> add = (h, a, on, tip) => { var i = new MenuItem { Header = h, IsEnabled = on, ToolTip = tip }; i.Click += (s, e) => a(); m.Items.Add(i); };
            bool canWarm = File.Exists(k.Exe) && (ExeHas(k.Exe, "preload") || ExeHas(k.Exe, "prepare-shaders")) && warming == null;
            bool busy = Runner.Current != null || (playProc != null && !playProc.HasExited);
            add("Warm up shaders", () => WarmShaders(k), canWarm && !busy, canWarm ? "Builds every shader and pipeline now with no window (the benchmark's preload step), so the first minutes of play don't stutter" : "This build has no preload command");
            add("Clear shader cache…", () =>
            {
                string dir = CacheOf(k);
                if (!Box($"Delete the shader cache of {U.Pretty(k.Name)[0]}?\n\n{dir}\n\nThe game builds it again as you play (expect stutters at first). Saves are not touched.", "Clear shader cache", "Clear", true)) return;
                try { foreach (var f in Directory.GetFiles(dir)) File.Delete(f); foreach (var d in Directory.GetDirectories(dir)) Directory.Delete(d, true); } catch (Exception ex) { Msg("Some files could not be deleted: " + ex.Message, "Clear shader cache"); }
                shaderAt.Remove(k.Name); ShaderSizeLater(k);
            }, !busy, "Deletes it after asking. Never done on its own");
            add("Open its folder", () => { var d = CacheOf(k); Directory.CreateDirectory(d); U.Open("explorer.exe", U.Quote(d)); }, true, null);
            m.IsOpen = true;
        }
        // How far a warm-up is, from the last lines its program wrote: "N / M" or "N of M" (any build), or a larp fork's
        // "unique shaders: M, processed: N" while it still finds shaders. Gives the text for the button and a percent (-1: none).
        internal static (string, double) WarmProgress(string tail)
        {
            double n(string s) => double.Parse(s.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture);
            var a = Regex.Matches(tail ?? "", @"(\d[\d,]*)\s*(?:/|of)\s*(\d[\d,]*)(?!\s*(?:ms|s|MB|GB|fps)\b)");
            var u = Regex.Matches(tail ?? "", @"unique shaders:\s*(\d+),\s*processed:\s*(\d+)");
            var f = Regex.Matches(tail ?? "", @"files scanned:\s*(\d+)");
            int ia = a.Count == 0 ? -1 : a[a.Count - 1].Index, iu = u.Count == 0 ? -1 : u[u.Count - 1].Index;
            if (iu > ia)
            {
                double tot = n(u[u.Count - 1].Groups[1].Value), done = n(u[u.Count - 1].Groups[2].Value); if (tot <= 0) return ("finding shaders" + (f.Count > 0 ? $", {n(f[f.Count - 1].Groups[1].Value):N0} files read" : ""), -1);
                // (while it still reads files the total keeps growing: no percent until it is known)
                if (f.Count > 0 && f[f.Count - 1].Index >= iu - 200) return ($"Finding shaders: {n(f[f.Count - 1].Groups[1].Value):N0} files read, {tot:N0} found, {done:N0} translated", -1);
                return ($"{done / tot * 100:0}%: {done:N0} of {tot:N0} shaders", done / tot * 100);
            }
            if (ia >= 0) { double done = n(a[a.Count - 1].Groups[1].Value), tot = n(a[a.Count - 1].Groups[2].Value); if (tot > 0 && done <= tot) return ($"{done / tot * 100:0}%: {done:N0} of {tot:N0}", done / tot * 100); }
            return ("", -1);
        }
        // A warm-up of this exe already going (started by an earlier window, or twice): its process, so it is followed, not started again
        static System.Diagnostics.Process RunningWarm(string exe)
        {
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                {
                    var cl = LabProcEnv.CommandLine(p.Id);
                    if (cl.IndexOf(exe, StringComparison.OrdinalIgnoreCase) >= 0 && Regex.IsMatch(cl, @"\s(prepare-shaders|preload)\b")) return p;
                }
            }
            catch { }
            return null;
        }
        readonly HashSet<string> warmLooked = new HashSet<string>(); int warmPid;
        void WarmShaders(KnownBuild k)
        {
            string dir = CacheOf(k); warming = k.Name; playMoreSig = null; FillPlayMore(k, k.Name);
            var log = Lab.R("play\\" + k.Name + "-preload.log"); Directory.CreateDirectory(Path.GetDirectoryName(log));
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var t0 = DateTime.Now; bool ok = false;
                try
                {
                    var already = RunningWarm(k.Exe); if (already != null) try { t0 = already.StartTime; } catch { }
                    var env = new Dictionary<string, string> { ["VICTORY_GAME_DIR"] = Lab.GameDir }; if (!k.Settings.Any(l => l.Trim().Equals("HOME=user", StringComparison.OrdinalIgnoreCase))) env["LOCALAPPDATA"] = dir;
                    // (larp forks have no `preload`: theirs is prepare-shaders; balanced = the shaders and the pipelines drawn before, all cores)
                    var eng = Engine.OfExe(k.Exe); if (!string.IsNullOrEmpty(eng?.Env)) env[eng.Env + "GAME_DIR"] = Lab.GameDir;
                    var how = ExeHas(k.Exe, "prepare-shaders") ? "prepare-shaders --prepare-mode balanced" : $"preload \"{Lab.GameDir}\"";
                    int id = already?.Id ?? LabProc.Start(k.Exe, how, Path.GetDirectoryName(k.Exe), log, log + ".err", LabProc.EnvBlock(env), own: true); warmPid = id;
                    System.Diagnostics.Process wp = null; try { wp = System.Diagnostics.Process.GetProcessById(id); var _h = wp.Handle; } catch { }   // (its handle held: the exit code is read at the end)
                    while (LabProc.Alive(id) && (DateTime.Now - t0).TotalMinutes < 120)
                    {
                        System.Threading.Thread.Sleep(2000);
                        // the newest "N / M" or "processed: N" the build wrote, shown on the Shaders button
                        try
                        {
                            string last = ""; using (var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { if (fs.Length > 4096) fs.Seek(-4096, SeekOrigin.End); last = new StreamReader(fs).ReadToEnd(); }
                            var (step, pct) = WarmProgress(last);
                            step = (step != "" ? step + " · " : "") + $"{(DateTime.Now - t0).TotalMinutes:0} min";
                            if (step != warmStep) { warmStep = step; warmPct = pct; win.Dispatcher.BeginInvoke(new Action(() => { playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); })); }
                        }
                        catch { }
                    }
                    warmStep = ""; warmPct = -1;
                    // done only when it ended by itself without an error (stopped, crashed or over at once: not warmed)
                    int code = -1; try { if (wp != null) { wp.WaitForExit(5000); code = wp.ExitCode; } } catch { }
                    ok = code == 0 && Lab.GameOk(Lab.GameDir) && (DateTime.Now - t0).TotalSeconds > 20; if (ok) Lab.Set("ShaderWarm:" + k.Name, DateTime.Now.ToString("s"));
                }
                catch { }
                win.Dispatcher.BeginInvoke(new Action(() => { warming = null; shaderAt.Remove(k.Name); playMoreSig = null; Toast(ok ? $"Shaders warmed: {U.Pretty(k.Name)[0]}" : "Shader warm-up failed", $"{(DateTime.Now - t0).TotalMinutes:0.0} min", ok ? GoodC : BadC, () => ShowLabText("Preload log", () => U.Read(log))); FillPlayMore(FindBuild(playPick), playPick); }));
            });
        }

        // ---------------- desktop shortcut: the Test Lab with --play <build> ----------------
        void DesktopShortcut(string build)
        {
            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName; var name = Regex.Replace(U.Pretty(build)[0] + (U.Pretty(build)[1] != "" ? " " + U.Pretty(build)[1] : ""), @"[\\/:*?""<>|]", "");
                var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + ".lnk");
                var shellType = Type.GetTypeFromProgID("WScript.Shell"); var shell = Activator.CreateInstance(shellType);
                var sc = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                var st = sc.GetType();
                st.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { exe });
                st.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "--play " + U.Quote(build) });
                st.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(exe) });
                st.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "Play " + build + " through Leonida Test Lab" });
                st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
                Toast("Shortcut on the desktop", name, GoodC, null);
            }
            catch (Exception e) { Msg("Could not make the shortcut: " + e.Message, "Desktop shortcut"); }
        }
        // (--play from a shortcut: the window plays it once it is up; a second start hands it over through a file)
        internal static string PlayArg;
        static string PlayRequestFile => Lab.R("play-request.txt");
        internal static void RequestPlay(string build) { try { U.Write(PlayRequestFile, build); } catch { } }
        void PlayRequests()
        {
            string b = null;
            if (PlayArg != null) { b = PlayArg; PlayArg = null; }
            else if (File.Exists(PlayRequestFile)) { try { b = U.Read(PlayRequestFile).Trim(); File.Delete(PlayRequestFile); } catch { } }
            if (string.IsNullOrEmpty(b)) return;
            if (FindBuild(b) == null) { Toast("Shortcut: build not found", b, BadC, null); return; }
            if (!playMode) E<RadioButton>("ModePlay").IsChecked = true; playPick = b; playPicked = true; ShowBest();
            if (Runner.Current == null && (playProc == null || playProc.HasExited)) PlayBuild(b);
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
        Tuple<string, string> UpdateFor(KnownBuild k)
        {
            try
            {
                string link = null; DateTime got = DateTime.MinValue;
                foreach (var l in U.Lines(Path.Combine(Data.TreeOf(k.Dir), "downloaded-from.txt"))) { if (l.StartsWith("link: ")) link = l.Substring(6).Trim(); if (l.StartsWith("downloaded: ")) DateTime.TryParse(l.Substring(12), out got); }
                if (link == null) return null;
                var m = Regex.Match(link, @"^(?:https?://)?([^/]+)/([^/]+)/([^/#?]+)"); if (!m.Success) return null;
                var repo = $"https://{m.Groups[1].Value}/{m.Groups[2].Value}/{Regex.Replace(m.Groups[3].Value, @"\.git$", "")}";
                var key = "UpdChk:" + repo; var known = Lab.Get(key, null)?.Split('|');
                if (known == null || known.Length < 4 || !DateTime.TryParse(known[0], out var when) || (DateTime.Now - when).TotalHours >= 24) { CheckReleasesLater(repo, key); if (known == null || known.Length < 4) return null; }
                DateTime.TryParse(known[2], out var rel);
                if (rel <= got || got == DateTime.MinValue) return null;
                var ver = U.Pretty(k.Name)[1]; if (ver != "" && known[1].IndexOf(ver, StringComparison.OrdinalIgnoreCase) >= 0) return null;
                updateNote = known[1]; return Tuple.Create(known[1], known[3]);
            }
            catch { return null; }
        }
        string updateNote; readonly HashSet<string> checking = new HashSet<string>();
        void CheckReleasesLater(string repo, string key)
        {
            if (!checking.Add(repo)) return;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                    using (var wc = new System.Net.WebClient()) { wc.Headers["User-Agent"] = "LeonidaTestLab"; var atom = wc.DownloadString(repo + "/releases.atom");
                        var e = Regex.Match(atom, @"<entry>.*?<updated>([^<]+)</updated>.*?<link[^>]*href=""([^""]+)"".*?<title>([^<]*)</title>", RegexOptions.Singleline);
                        Lab.Set(key, DateTime.Now.ToString("s") + "|" + (e.Success ? System.Net.WebUtility.HtmlDecode(e.Groups[3].Value).Replace("|", "/") + "|" + e.Groups[1].Value + "|" + e.Groups[2].Value : "|||")); }
                }
                catch { Lab.Set(key, DateTime.Now.ToString("s") + "||||"); }
                win.Dispatcher.BeginInvoke(new Action(() => { playMoreSig = null; }));
            });
        }
    
        // ---------------- what the build's own launcher offers, found in its program (DESIGN.md: "GTA build launchers") ----------------
        void SetOverride(string build, string key, string value)
        {
            try
            {
                var f = PlaySetFile(build); var lines = U.Lines(f).Where(l => !l.Trim().StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)).ToList();
                if (value != null) lines.Add(key + "=" + value);
                if (!lines.Any(l => l.Trim() != "" && !l.Trim().StartsWith("#"))) { if (File.Exists(f)) File.Delete(f); }
                else { if (!lines.Any(l => l.StartsWith("#"))) lines.Insert(0, "# Play settings for " + build + " (Test Lab, Play mode). KEY=value; empty value: not passed."); U.Write(f, string.Join("\r\n", lines) + "\r\n"); }
                setsFor = null; playMoreSig = null; ShowBest();
            }
            catch (Exception e) { Msg("Could not save: " + e.Message, "Play settings"); }
        }
        static string Family(string exe) => ExeHas(exe, "DARNER_ASPECT") ? "darner" : ExeHas(exe, "LARP_") ? "larp" : ExeHas(exe, "VICTORY_") ? "victory" : "";
        void BuildHelpers(KnownBuild k)
        {
            var exe = k.Exe; var fam = Family(exe); var ov = PlayOverrides(k.Name);
            // warm-up mode (larp family, bandaid's warm_up): how many pipelines are made before play
            if (ExeHas(exe, "LARP_WARM"))
            {
                ov.TryGetValue("LARP_WARM", out var w); w = string.IsNullOrEmpty(w) ? "off" : w;
                var wb = Tool("Warm-up: " + (w == "all" ? "all" : w == "used" ? "used" : "off") + (w == "off" ? " (Default)" : ""), "\uE945", null, "Pipelines made before the game starts (LARP_WARM)\nused: the ones this game has used before. all: every one (longest wait, fewest stutters; bandaid's advice)\nThe game's default: off");
                wb.Click += (s, e) => { var m = new ContextMenu { PlacementTarget = wb, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                    foreach (var o in new[] { Tuple.Create("off", "Off (Default)"), Tuple.Create("used", "Used: the ones it has used before"), Tuple.Create("all", "All: every pipeline (fewest stutters)") })
                    { var i = new MenuItem { Header = o.Item2, IsCheckable = true, IsChecked = o.Item1 == w }; var v = o.Item1; i.Click += (s2, e2) => SetOverride(k.Name, "LARP_WARM", v == "off" ? null : v); m.Items.Add(i); }
                    m.IsOpen = true; };
                playTools.Children.Add(wb);
            }
            // NVIDIA shader heap fix for the 0x887A0005 (-2005270523) device-lost crash: the build's own nv-profile, as administrator, after asking
            bool nv = ExeHas(exe, "nv-profile") && (GpuIsNvidia());
            var keys = Controls(exe, fam);
            var hb = Tool("Helpers", "\uE90F", null, "What this build's own program offers" + (keys != "" ? "\n\nKeys in game:\n" + keys : ""));
            hb.Click += (s, e) =>
            {
                var m = new ContextMenu { PlacementTarget = hb, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                Action<string, Action, bool, string> add = (h, a, on, tip) => { var i = new MenuItem { Header = h, IsEnabled = on, ToolTip = tip }; i.Click += (s2, e2) => a(); m.Items.Add(i); };
                if (nv)
                {
                    add("Fix NVIDIA crash (shader heap 2048 MB)…", () => NvProfile(k, "--mb 2048"), true, "For the \"device lost\" crash (0x887A0005 / -2005270523): raises the NVIDIA driver's shader heap for this game. Re-apply after a driver update");
                    add("Undo the NVIDIA fix…", () => NvProfile(k, "--remove"), true, "Puts the driver's setting back to its default");
                    m.Items.Add(new Separator());
                }
                string dred = fam == "darner" ? "DARNER_D3D12_DRED" : "LARP_D3D12_DRED";
                if (ExeHas(exe, dred)) { var on = PlayOverrides(k.Name).TryGetValue(dred, out var dv) && dv == "1"; var i = new MenuItem { Header = "Crash breadcrumbs (DRED)", IsCheckable = true, IsChecked = on, ToolTip = "When the card crashes, the log says what it was drawing. A little slower: for chasing a crash, then turn it off" }; i.Click += (s2, e2) => SetOverride(k.Name, dred, on ? null : "1"); m.Items.Add(i); }
                if (ExeHas(exe, "LARP_KEEP_GRAPHICS_PIPELINES")) { var on = PlayOverrides(k.Name).TryGetValue("LARP_KEEP_GRAPHICS_PIPELINES", out var kv) && kv == "1"; var i = new MenuItem { Header = "Keep graphics pipelines", IsCheckable = true, IsChecked = on, ToolTip = "LARP_KEEP_GRAPHICS_PIPELINES=1: pipelines stay made for the whole session (fewer repeat stutters, more memory)" }; i.Click += (s2, e2) => SetOverride(k.Name, "LARP_KEEP_GRAPHICS_PIPELINES", on ? null : "1"); m.Items.Add(i); }
                if (ExeHas(exe, "zip-logs")) add("Logs for a bug report (zip)", () => ZipLogs(k), Runner.Current == null, "The build's own zip-logs: its logs in one zip, for its makers");
                if (keys != "") { m.Items.Add(new Separator()); foreach (var l in keys.Split('\n')) m.Items.Add(new MenuItem { Header = l, IsEnabled = false }); }
                if (m.Items.Count == 0) m.Items.Add(new MenuItem { Header = "Nothing extra found in this build's program", IsEnabled = false });
                m.IsOpen = true;
            };
            playTools.Children.Add(hb);
        }
        static bool GpuIsNvidia() => CurrentDriver() != null;
        static string Controls(string exe, string fam)
        {
            var l = new List<string>();
            if (fam == "darner") { l.Add("F1  settings menu (aspect ratio, shader heap, preload)"); l.Add("F2  what limits fps"); }
            else if (fam == "victory") { l.Add("F1  settings menu"); l.Add("F3  stats panel"); }
            else if (fam == "larp") { l.Add("F10  settings"); l.Add("F9  performance panel"); if (ExeHas(exe, "first_person") || ExeHas(exe, "LARP_FIRST_PERSON")) l.Add("F7  first person"); if (ExeHas(exe, "LARP_VEHICLE_CAMERA")) l.Add("F8  vehicle camera"); }
            return string.Join("\n", l);
        }
        void NvProfile(KnownBuild k, string args)
        {
            bool undo = args.Contains("--remove");
            if (!Box(undo ? $"Put the NVIDIA driver's shader heap for {U.Pretty(k.Name)[0]} back to its default?\n\nRuns: {Path.GetFileName(k.Exe)} nv-profile --remove\nWindows will ask for administrator rights."
                : $"Raise the NVIDIA driver's shader heap for {U.Pretty(k.Name)[0]} to 2048 MB?\n\nThis is the build's own fix for the \"device lost\" crash (0x887A0005 / -2005270523). It changes one setting in the NVIDIA driver's profile for the game (setting 0x001ABC0F), nothing else.\n\nRuns: {Path.GetFileName(k.Exe)} nv-profile {args}\nWindows will ask for administrator rights.\nA driver update can reset it: apply it again after one.", "NVIDIA fix", undo ? "Undo" : "Apply")) return;
            try
            {
                var p = Process.Start(new ProcessStartInfo(k.Exe, "nv-profile " + args) { Verb = "runas", UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(k.Exe), WindowStyle = ProcessWindowStyle.Hidden });
                System.Threading.ThreadPool.QueueUserWorkItem(_ => { bool ok = p.WaitForExit(60000) && p.ExitCode == 0; win.Dispatcher.BeginInvoke(new Action(() => { if (ok) Lab.Set("NvFix:" + k.Name, undo ? "" : (CurrentDriver() ?? "") + "|" + DateTime.Now.ToString("s")); Toast(ok ? (undo ? "NVIDIA fix undone" : "NVIDIA fix applied") : "NVIDIA fix didn't finish", ok ? U.Pretty(k.Name)[0] + (undo ? "" : ": re-apply after a driver update") : "Exit code " + (p.HasExited ? p.ExitCode.ToString() : "still running"), ok ? GoodC : BadC, null); })); });
            }
            catch (System.ComponentModel.Win32Exception) { Toast("NVIDIA fix not applied", "Windows' administrator prompt was declined", WarnC, null); }
            catch (Exception e) { Msg("Could not run it: " + e.Message, "NVIDIA fix"); }
        }
        void ZipLogs(KnownBuild k)
        {
            var log = Lab.R("play\\" + k.Name + "-zip-logs.log"); Directory.CreateDirectory(Path.GetDirectoryName(log));
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                int id = LabProc.Start(k.Exe, "zip-logs", Path.GetDirectoryName(k.Exe), log, log + ".err", null, own: true); var t0 = DateTime.Now;
                while (LabProc.Alive(id) && (DateTime.Now - t0).TotalSeconds < 120) System.Threading.Thread.Sleep(500);
                win.Dispatcher.BeginInvoke(new Action(() => Toast("Logs zipped: " + U.Pretty(k.Name)[0], "Click to see where", GoodC, () => ShowLabText("zip-logs", () => U.Read(log) + "\r\n" + U.Read(log + ".err")))));
            });
        }
    }
}
