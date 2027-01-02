// The self-checks of what the window makes from the results (part of --selftest, SelfTest.cs): on a made-up history in folders of its own,
// so they say the same on every PC, whatever was tested there.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        // A Lab with a history of its own for a while: results, builds and settings in a folder that goes when it is over.
        sealed class MadeUpLab : IDisposable
        {
            readonly string results = Lab.Results, export = Lab.Export, builds = Lab.Builds, cfg = Lab.CfgFile, dir = Path.Combine(Lab.Data, "selftest-history"); readonly MainUi ui; DateTime at = new DateTime(2026, 12, 1, 12, 0, 0);
            public MadeUpLab(MainUi window)
            {
                ui = window; Data.QuietSeconds = 0; if (Directory.Exists(dir)) Directory.Delete(dir, true);   // (what a check puts in is whole)
                Lab.Results = Path.Combine(dir, "Results", "Internal"); Lab.Export = Path.Combine(dir, "Results"); Lab.Builds = Path.Combine(dir, "Builds"); Lab.CfgFile = Path.Combine(dir, "Settings.txt"); Community.Dir = Path.Combine(dir, "Community"); ShaderPlaces.Local = Path.Combine(dir, "local");
                Directory.CreateDirectory(Lab.Results); Directory.CreateDirectory(Lab.Builds); File.WriteAllText(Lab.CfgFile, "SingleTests=1\r\nUiMode=" + (ui.playMode ? "play" : "bench") + "\r\n");
                File.WriteAllText(Lab.R("summary.csv"), "label,when,world_rows,fps,ms_per_frame,result\r\n"); Data.ResetIndex(); ui.resultsStamp = -1; ui.buildsStamp = null; ui.toastRuns = null; ui.runsRead = false;
            }
            // One finished run, as the runner leaves it.
            public void Run(string label, string build, double fps, string mode = "X", string why = "", params string[] lines)
            {
                at = at.AddMinutes(5); var home = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)); Directory.CreateDirectory(home);
                File.WriteAllText(Path.Combine(home, "run.json"), $"{{\"label\":\"{label}\",\"motion_blur\":\"{(TestBlur.Asked(lines) ?? "")}\",\"result_schema\":\"1\",\"console\":\"Series {mode}\",\"benchmark_build\":\"{build}\",\"why\":\"{why}\",\"ended\":\"{at:s}\",\"result\":\"done\",\"method\":\"PresentMon\",\"tool_set\":\"\",\"counted\":true,\"frames\":{{\"fps_median\":{U.F(fps, "0.00")},\"fps_1pct_low\":{U.F(fps * 0.7, "0.00")}}}}}");
                File.WriteAllLines(Lab.R(label + "-switches.txt"), new[] { "WHY=" + why, "TIMED=20", "ARGS=--console series-" + mode.ToLowerInvariant() }.Concat(lines)); File.WriteAllText(Lab.R(label + "-status.txt"), "done");
                File.AppendAllText(Lab.R("summary.csv"), $"{label},{at:yyyy-MM-dd HH:mm:ss},1,{U.F(fps, "0.00")},{U.F(1000 / fps, "0.00")},done\r\n");
            }
            // One finished run of the benchmark: its parts and their average. locked: false, one whose cars differed every run.
            public void Both(string label, string build, double flight, double deck, bool locked = true) => Parts(label, build, locked, ("downtown", flight, flight * 0.7), ("deck", deck, deck * 0.7));
            public void Parts(string label, string build, bool locked, params (string Name, double Fps, double Low)[] parts)
            {
                double fpsAll = parts.Average(p => p.Fps);
                Run(label, build, fpsAll, lines: "ROUTE=" + LockedTest.Benchmark); var f = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "run.json");
                string part((string Name, double Fps, double Low) p) => $"{{\"name\":\"{p.Name}\",\"fps_median\":{U.F(p.Fps, "0.00")},\"fps_1pct_low\":{U.F(p.Low, "0.00")}}}";
                File.WriteAllText(f, File.ReadAllText(f).Replace($"\"fps_1pct_low\":{U.F(fpsAll * 0.7, "0.00")}", $"\"fps_1pct_low\":{U.F(parts.Average(p => p.Low), "0.00")}").Replace("\"motion_blur\":\"\"", $"\"motion_blur\":\"off\",\"locked\":{(locked ? "true" : "false")},\"route\":\"{LockedTest.Benchmark}\",\"measurement\":{{\"key\":\"{(locked ? "v3" : "v2")}/route/104/AB//1/blur-off\"}},\"places\":[{string.Join(",", parts.Select(part))}]"));
            }
            // A build in the Builds folder: a program that looks like the first kind of build the Lab knows.
            public void Build(string name)
            {
                var home = Path.Combine(Lab.Builds, name); Directory.CreateDirectory(home); var f = Path.Combine(home, Os.Name == "Windows" ? "victory.exe" : "victory"); var b = new byte[(1 << 20) + 256];
                using (var s = File.OpenRead(Environment.ProcessPath)) s.ReadExactly(b, 0, 64); System.Text.Encoding.ASCII.GetBytes(" --execute VICTORY_GAME_DIR ").CopyTo(b, 4096); File.WriteAllBytes(f, b); if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(f, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            public void Dispose()
            {
                Lab.Results = results; Lab.Export = export; Lab.Builds = builds; Lab.CfgFile = cfg; Community.Dir = null; Data.ResetIndex(); Array.Clear(ui.cmp); ui.cmpC = null; ui.resultsStamp = -1; ui.buildsStamp = null; ui.toastRuns = null; ui.runsRead = false;
                Directory.Delete(dir, true); ui.Settle(); Data.QuietSeconds = 10;
            }
        }

        // Every piece of text under a part of the window, in order.
        static List<string> TextIn(object part)
        {
            var o = new List<string>(); if (part is TextBlock t) { o.Add(string.IsNullOrEmpty(t.Text) && t.Inlines != null ? string.Concat(t.Inlines.OfType<Run>().Select(r => r.Text)) : t.Text); return o; }
            if (part is Panel p) foreach (var c in p.Children) o.AddRange(TextIn(c)); else if (part is Border d) o.AddRange(TextIn(d.Child)); else if (part is ContentControl k) o.AddRange(TextIn(k.Content));
            return o;
        }
        // Every button or field (T) under a part of the window, in order.
        static IEnumerable<T> PartsIn<T>(object part) where T : class
        {
            if (part is T it) yield return it;
            var under = part is Panel p ? p.Children.Cast<object>() : part is Border d ? new object[] { d.Child } : part is ContentControl k ? new[] { k.Content } : new object[0];
            foreach (var c in under.ToList()) foreach (var i in PartsIn<T>(c)) yield return i;
        }
        // A refresh, and everything it had read in the background taken in.
        void Settle()
        {
            Refresh(); for (var t = System.Diagnostics.Stopwatch.StartNew(); Reads.Busy;)
            {
                if (t.ElapsedMilliseconds > 60000) throw new Exception("the reads do not end");
                System.Threading.Thread.Sleep(2); win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
            }
        }

        // Settings: a tab shows its own page and no other, a page fits its window without scrolling, and no mark is without its words.
        internal static void CheckSettingsPages(MainUi ui) => ui.SettingsDialog(d =>
        {
            var tabs = ((Panel)d.FindName("Tabs")).Children.OfType<RadioButton>().ToList(); var pages = ((Panel)d.FindName("Pages")).Children.OfType<FrameworkElement>().ToList();
            if (tabs.Count != pages.Count) throw new Exception($"{tabs.Count} tabs, {pages.Count} pages");
            foreach (var tab in tabs)
            {
                tab.IsChecked = true; d.UpdateLayout(); var shown = pages.Where(p => p.Visibility == Visibility.Visible).ToList();
                if (shown.Count != 1 || shown[0].Name != (string)tab.Tag) throw new Exception($"{tab.Content}: shows {string.Join(", ", shown.Select(p => p.Name))}");
                if (shown[0].ActualHeight < 100 || shown[0].ActualHeight > 382) throw new Exception($"{tab.Content}: {shown[0].ActualHeight} high");   // (Settings.xaml: 406 less 12 above and below)
            }
            var marks = Marks((Panel)d.FindName("Pages"), (Style)d.FindResource("Why")).ToList(); if (marks.Count < 12) throw new Exception($"{marks.Count} marks");
            foreach (var m in marks) if (!(m.ToolTip is string words) || words.Length < 20 || words.Contains("{")) throw new Exception("a mark says: " + m.ToolTip);
        });

        static void WindowChecks(Action<string, Action> step, MainUi ui)
        {
            void Is(string got, string want, string what) { if (got != want) throw new Exception($"{what}: \"{got}\", not \"{want}\""); }
            step("the Lab's own windows get the main window's scroll bars, buttons' room and drop-down", () =>
            {
                if (!LabResources().Contains("TargetType=\"ScrollBar\"") || !BuildBoxStyle().Contains("ComboBox")) throw new Exception("cut out of the main window's layout: " + LabResources().Length + " and " + BuildBoxStyle().Length + " letters");
            });
            step("leaderboard: one page with the benchmark alone, its runs and parts in an open row, and one whose cars differed without a place", () =>
            {
                using var lab = new MadeUpLab(ui); Lab.Set("SingleTests", "0"); bool play = ui.playMode; ui.playMode = false;
                void Late() { ui.Settle(); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); ui.Settle(); }
                string Text() => string.Join("|", TextIn(ui.TableView(ui.boards["X"])));
                try
                {
                    lab.Run("both-c-r1", "both-c 1.0", 70); Late(); if (BoardSet != NoBenchmark || ui.boards["X"].Count != 0) throw new Exception("a deck spin by itself is on the page");
                    lab.Both("both-d-r1", "both-d 1.0", 80, 80, false); Late(); Is(string.Join(" ", ui.boards["X"].Select(r => $"{r.Rank}:{r.Key}")), "1:both-d", "only one whose cars differed"); if (!Text().Contains("cars differ every run")) throw new Exception("not marked");
                    lab.Both("both-a-r1", "both-a 1.0", 40, 50); lab.Both("both-a-r2", "both-a 1.0", 42, 52); lab.Both("both-b-r1", "both-b 1.0", 60, 30); Late();
                    Is(string.Join(" ", ui.boards["X"].Select(r => $"{r.Rank}:{r.Key}={r.Fps}{(r.Older ? " older" : "")}")), "1:both-a=46.0 2:both-b=45.0 0:both-d=80.0 older", "the rows");
                    if (Text().Contains("CITY") || Text().Contains("Separate tests")) throw new Exception("parts under a closed row, or a second page: " + Text());
                    ui.benchOpen.Add("both-a 1.0"); foreach (var want in new[] { "RUN|FPS|1% LOW|CITY|DECK|Average|46.0|32.2|41.0|51.0|", "|47.0|32.9|42.0|52.0|" }) if (!System.Text.RegularExpressions.Regex.Replace(Text(), @" / \d+\.\d", "").Contains(want)) throw new Exception($"{want} is not in " + Text());
                    Is(string.Join("|", TextIn(PartCells("both-b-r1"))), "City|60.0|1% low 42.0|Deck|30.0|1% low 21.0", "a run's parts on its page");
                    if (PartCells("both-c-r1") != null) throw new Exception("a deck spin has parts");
                }
                finally { ui.benchOpen.Remove("both-a 1.0"); ui.playMode = play; }
            });
            step("leaderboard: a benchmark made on Linux stands among Windows' ones, and a build tested on both has a line for each", () =>
            {
                using var lab = new MadeUpLab(ui); Lab.Set("SingleTests", "0"); bool play = ui.playMode; ui.playMode = false;
                void Ran(string label, string build, double fps, bool linux, bool locked = true)
                {
                    lab.Both(label, build, fps, fps, locked); if (!linux) return;
                    var f = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "run.json"); File.WriteAllText(f, File.ReadAllText(f).Replace("\"tool_set\":\"\"", $"\"tool_set\":\"{RunTools.LinuxRun}\"")); File.WriteAllText(Lab.R(label + "-tools.txt"), "os=Linux\r\nset=Linux\r\n");
                }
                try
                {
                    Ran("sys-l-r1", "sys-l 1.0", 50, true); Ran("sys-w-r1", "sys-w 1.0", 40, false); Ran("sys-b-r1", "sys-b 1.0", 30, false); Ran("sys-c-r1", "sys-b 1.0", 60, true); Ran("sys-f-r1", "sys-f 1.0", 90, true, false);
                    ui.Settle(); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); ui.Settle();
                    Is(string.Join(" ", ui.boards["X"].Select(r => $"{r.Rank}:{r.Line}={r.Fps}")), "1:sys-b 1.0 on Linux=60.0 2:sys-l 1.0 on Linux=50.0 3:sys-w 1.0=40.0 4:sys-b 1.0=30.0 0:sys-f 1.0 on Linux=90.0", "the rows of " + BoardSet);
                    Is(string.Join(" ", ui.NumbersOf(ui.boards["X"]).Select(n => n.Best.Line + "=" + n.FpsText)), "sys-b 1.0 on Linux=60.0 sys-l 1.0 on Linux=50.0 sys-w 1.0=40.0 sys-b 1.0=30.0 sys-f 1.0 on Linux=90.0", "the numbers");
                    if (RunTools.OnLinux(FlightBoardRx.Match(BoardSet).Groups[4].Value)) throw new Exception("Linux' own board is open: " + BoardSet);
                    ui.TableView(ui.boards["X"]); Is(string.Join(" ", ui.benchLines.Select(l => $"{l.Rank}:{l.Line}={l.Runs}")), "1:sys-b 1.0 on Linux=1 2:sys-l 1.0 on Linux=1 3:sys-w 1.0=1 4:sys-b 1.0=1 0:sys-f 1.0 on Linux=1", "the lines");
                    // (sys-f is the fastest and has no place: nothing holds a build against it as "#1")
                    Is(ui.First.Line + " " + ui.DashPick().Line, "sys-b 1.0 on Linux sys-b 1.0 on Linux", "the first");
                    BuildLine line(string of) => ui.benchLines.First(l => l.Line == of); var windows = line("sys-b 1.0");
                    Is(string.Join("|", ui.CompareWith(windows.Best, windows.Build).Select(m => m.Header)), "Sys B on Linux   60.0 fps|Sys L on Linux   50.0 fps|Sys W on Windows   40.0 fps|Sys F on Linux   90.0 fps", "Compare's menu");
                    var said = string.Join("|", TextIn(ui.PickedView(windows, 200, 800))); foreach (var t in new[] { "Sys B  1.0 on Windows|", "|Sys B on Windows|", "|Sys B on Linux|" }) if (!said.Contains(t)) throw new Exception($"{t} is not in the picked build: {said}");
                    string Tips(params string[] of) => string.Join("|", TextIn(ui.NextTips(Seen.TwoBuilds, of.Select(line).ToList())));
                    if (!Tips("sys-b 1.0 on Linux", "sys-w 1.0", "sys-b 1.0", "sys-f 1.0 on Linux").Contains("Is Sys W really faster?")) throw new Exception("a fair test of two systems: " + Tips("sys-b 1.0 on Linux", "sys-w 1.0", "sys-b 1.0", "sys-f 1.0 on Linux"));
                    if (Tips("sys-l 1.0 on Linux", "sys-f 1.0 on Linux").Contains("faster?")) throw new Exception("a fair test with a build that has no place");
                    said = string.Join("|", TextIn(ui.ProgressChart(ui.boards["X"]))); foreach (var t in new[] { "Sys on Linux 60.0", "Sys on Windows 40.0", "Sys on Linux, older test 90.0" }) if (!said.Contains(t)) throw new Exception($"{t} is not in Progress: {said}");
                    Is(string.Join("|", new[] { "tequila-0.8.1", "tequila-0.8.1 (native)", "tequila-0.8.1 (native, path tracing)" }.Select(b => FamilyOf(new BoardRow { Build = b }, false))), "Tequila|Tequila (native)|Tequila (native, path tracing)", "Progress' lines");
                    var a = ui.boards["X"][0]; Is(SystemOnCard(a, a, windows.Best) + "|" + SystemOnCard(windows.Best, a, windows.Best), "on Linux|on Windows", "the shared picture");
                }
                finally { ui.playMode = play; }
            });
            step("two versions of one build are told apart in Recent tests and on a test's result; the picture of two results is made in the background", () =>
            {
                using var lab = new MadeUpLab(ui); bool play = ui.playMode, quiet = ui.shareQuiet; ui.playMode = false; ui.shareQuiet = true; var (mine, there) = (ui.alsoMine, ui.othersIn);
                try
                {
                    lab.Run("vv-1.0-r1", "vv-1.0", 40); lab.Run("vv-2.0-r1", "vv-2.0", 50); lab.Run("ww-1.0-r1", "ww-1.0", 30); ui.Settle();
                    var said = string.Join("|", TextIn(ui.Timeline())); foreach (var t in new[] { "|Vv 1.0|", "|Vv 2.0|", "|Ww|" }) if (!said.Contains(t)) throw new Exception($"{t} is not in {said}");
                    ui.alsoMine = new List<(string, double)> { ("vv-2.0", 50), ("ww-1.0", 30) }; ui.othersIn = true; said = string.Join("|", TextIn(ui.OthersPart("vv-1.0", U.Pretty("vv-1.0"), ui.runInfo["vv-1.0-r1"])));
                    foreach (var t in new[] { "Vv  1.0 · this test", "Vv  2.0 · tested here", "Ww  tested here" }) if (!said.Contains(t)) throw new Exception($"{t} is not in {said}");
                    var rows = ui.AllRows().OrderBy(r => r.Med).ToList(); ui.cmp[0] = rows[0]; ui.cmp[1] = rows[1]; ui.lastShare = null; ui.ShareCard(); if (ui.lastShare != null) throw new Exception("made on the window's thread"); ui.Settle();
                    if (ui.lastShare == null || !File.Exists(ui.lastShare)) throw new Exception("no picture");
                }
                finally { ui.playMode = play; ui.shareQuiet = quiet; ui.alsoMine = mine; ui.othersIn = there; }
            });
            step("leaderboard: a build's row, its runs and Compare say the upscaler that ran, not the one asked for", () =>
            {
                using var lab = new MadeUpLab(ui); Lab.Set("SingleTests", "0"); bool play = ui.playMode; ui.playMode = false;
                void Ran(string label, string build, double fps, string asked, params string[] log) { lab.Both(label, build, fps, fps); File.AppendAllLines(Lab.R(label + "-switches.txt"), new[] { asked, "X_UPSCALER_SCALE=0.6667" }); File.WriteAllLines(Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "game-log.txt"), log); }
                try
                {
                    Ran("up-a-r1", "up-a 1.0", 50, "X_UPSCALER=dlss", "INFO x: upscaler=\"FSR\" max_render=1712x960 max_upscale=2560x1440"); Ran("up-b-r1", "up-b 1.0", 40, "X_UPSCALER=dlss", "INFO x: upscaler=\"DLSS\" max_render=1712x960 max_upscale=2560x1440"); Ran("up-c-r1", "up-c 1.0", 30, "X_UPSCALER=dlss", "dlss           DLSS not there: no NVIDIA card");
                    ui.benchOpen.Add("up-a 1.0"); string text = ""; // (the logs are read beside the window: until all three are, "DLSS" stands there as asked for. On a busy PC that took longer than three looks)
                    for (int i = 0; i < 3 || i < 200 && (text.Contains("|DLSS|") || !text.Contains("FSR Quality")); i++) { if (i >= 3) System.Threading.Thread.Sleep(50); ui.Settle(); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); text = string.Join("|", TextIn(ui.TableView(ui.boards["X"]))); }
                    string row(int rank) => text.Substring(text.IndexOf($"|{rank}|")).Split($"|{rank + 1}|")[0];
                    if (!row(1).Contains("FSR Quality") || row(1).Contains("DLSS") || !row(2).Contains("DLSS Quality") || System.Text.RegularExpressions.Regex.IsMatch(row(3), "DLSS|FSR")) throw new Exception(text);
                    if (System.Text.RegularExpressions.Regex.Matches(row(1), "FSR Quality").Count != 2) throw new Exception("not in its open run too: " + text);
                    ui.cmp[0] = ui.boards["X"][0]; ui.cmp[1] = ui.boards["X"][1]; var side = string.Join("|", TextIn(ui.HeadToHead())); if (!side.Contains("1.0 · 1 run · FSR Quality") || !side.Contains("1.0 · 1 run · DLSS Quality")) throw new Exception(side);
                }
                finally { ui.benchOpen.Remove("up-a 1.0"); ui.playMode = play; }
            });
            step("leaderboard: Share makes one picture of it, each build with its places, and what differs under the build", () =>
            {
                using var lab = new MadeUpLab(ui); Lab.Set("SingleTests", "0"); bool play = ui.playMode; ui.playMode = false; var names = new[] { "downtown", "night", "deck", "road", "coast" };
                void Made(string build, bool locked, double low, params double[] fps) => lab.Parts(build.Replace(' ', '-') + "-r1", build, locked, fps.Select((f, i) => (names[i], f, low)).ToArray());
                try
                {
                    Made("wc-one 5", true, 38, 41.3, 41.3, 45, 54.8, 49.3); Made("wc-two 0.1.9", true, 33.8, 41.1, 39.9, 44.7, 53, 47.6); Made("wc-free 1.0", false, 50, 60, 60, 60, 60, 60);
                    ui.Settle(); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); ui.Settle(); ui.TableView(ui.boards["X"]);
                    string[] fact(string size) => new[] { "RTX 5070 Ti", "Ryzen 5 5600X3D", "32 GB RAM", "Windows", size, "DLSS Quality", "no fps cap", null, "Lab 3.2.0" };
                    var picture = BoardPicture(ui.benchLines, new[] { new[] { fact("1440p") }, new[] { fact("1440p") }, new[] { fact("2160p") } }, BoardSet, "X"); var said = string.Join("|", TextIn(picture));
                    foreach (var want in new[] { "RTX 5070 Ti · Ryzen 5 5600X3D · 32 GB RAM · Windows|", "|1|Wc One  5|46.3|38.0|City|41.3|Night|41.3|Deck|45.0|Road|54.8|Coast|49.3|1440p|2|", "|–|Wc Free  1.0|60.0|", "|cars differ every run · 2160p|", "five places in the benchmark.\nDLSS Quality · no fps cap · 1 run each\nLab 3.2.0 · benchmark · " }) if (!said.Contains(want)) throw new Exception($"{want} is not in {said}");
                    bool quiet = ui.shareQuiet; ui.shareQuiet = true; try { ui.GivePicture(picture, 2, "Leaderboard"); var first = ui.lastShare; ui.ShareBoard(); ui.Settle(); if (ui.lastShare == first || !File.Exists(ui.lastShare)) throw new Exception("the button made no picture"); } finally { ui.shareQuiet = quiet; }
                    if (picture.ActualWidth != 540 || new FileInfo(ui.lastShare).Length < 20000) throw new Exception($"{picture.ActualWidth} wide, {new FileInfo(ui.lastShare).Length} bytes");
                }
                finally { ui.playMode = play; }
            });
            step("window: runs copied in later stand among the recent tests by when they were made", () =>
            {
                Row at(string label, int hour) => new Row { Label = label, Started = hour == 0 ? DateTime.MinValue : new DateTime(2026, 12, 27, hour, 0, 0) };
                var got = string.Join(" ", InOrder(new[] { at("a", 9), at("b", 12), at("b2", 0), at("copied", 10), at("copied2", 0) }).Select(r => r.Label)); if (got != "a copied copied2 b b2") throw new Exception(got);
                // (an old run that tells only the time of day is not one of today)
                var old = at("old", 0); old.When = "09:15"; got = string.Join(" ", InOrder(new[] { at("a", 9), old, at("b", 12) }).Select(r => r.Label)); if (got != "a old b") throw new Exception(got);
            });
            step("window: names beside dots lie on no other name and no dot", () =>
            {
                var dots = new List<Rect>(); for (int i = 0; i < 12; i++) dots.Add(new Rect(200 + i % 4 * 12, 90 + i / 4 * 10, 10, 10)); dots.Add(new Rect(385, 5, 10, 10)); var room = new Rect(30, 0, 370, 200);
                var spots = NameSpots(dots, dots.Select(_ => 70.0).ToList(), dots.Select((_, i) => i == 6).ToList(), room, new Rect(30, 0, 60, 15)); var put = spots.Where(s => s != null).Select(s => s.Value).ToList();
                if (put.Count < 9 || spots[6] == null || spots[12] == null) throw new Exception($"{put.Count} of 13 have a name");
                for (int i = 0; i < put.Count; i++) if (put[i].Right > room.Right || put[i].Bottom > room.Bottom || dots.Any(d => d.IntersectsWith(put[i])) || put.Skip(i + 1).Any(o => o.IntersectsWith(put[i]))) throw new Exception("name " + i + " lies on something");
            });
            step("window: one that stood still is written down with what it did, one that answers is not", () =>
            {
                var had = File.Exists(StandstillWatch.Log) ? File.ReadAllBytes(StandstillWatch.Log) : null; File.Delete(StandstillWatch.Log); int asks = 0; var work = StandstillWatch.Work;
                try
                {
                    // (answers at once, then after 2.6 s, then at once)
                    StandstillWatch.Watch(run => { if (++asks == 2) { StandstillWatch.Doing = "a long read"; StandstillWatch.Work = () => "a reader"; System.Threading.Tasks.Task.Run(() => { System.Threading.Thread.Sleep(2600); StandstillWatch.Doing = "the next thing"; run(); }); } else run(); }, () => asks >= 3, () => "12:00:00 Events");
                    var said = U.Lines(StandstillWatch.Log); if (said.Length != 2 || !System.Text.RegularExpressions.Regex.IsMatch(said[0], @"the window stood still for [23]\.\d s; it was at: a long read; work: a reader$") || !said[1].EndsWith("last buttons: 12:00:00 Events")) throw new Exception(string.Join(" / ", said));
                }
                finally { StandstillWatch.Doing = ""; StandstillWatch.Work = work; File.Delete(StandstillWatch.Log); if (had != null) File.WriteAllBytes(StandstillWatch.Log, had); }
            });
            step("window: it does not wait for Windows to say which games run, and that wait is written down", () =>
            {
                var had = File.Exists(StandstillWatch.Log) ? File.ReadAllBytes(StandstillWatch.Log) : null; File.Delete(StandstillWatch.Log); var (look, was) = (ui.anyGame, ui.gameOn);
                try
                {
                    System.Threading.SpinWait.SpinUntil(() => !ui.lookingForGame, 5000); ui.gameOn = false; ui.anyGame = () => { System.Threading.Thread.Sleep(2200); return true; }; ui.gameCheck = DateTime.MinValue;
                    var held = System.Diagnostics.Stopwatch.StartNew(); ui.LookForGame(); if (held.ElapsedMilliseconds > 1000 || ui.GameOn) throw new Exception($"the window waited {held.ElapsedMilliseconds} ms");
                    if (!System.Threading.SpinWait.SpinUntil(() => !ui.lookingForGame && File.Exists(StandstillWatch.Log) && U.Lines(StandstillWatch.Log).Length > 0, 5000) || !ui.GameOn) throw new Exception("no answer came");
                    var said = U.Lines(StandstillWatch.Log); if (said.Length != 1 || !System.Text.RegularExpressions.Regex.IsMatch(said[0], @"looking for a running game took 2\.\d s")) throw new Exception(string.Join(" / ", said));
                }
                finally { ui.anyGame = look; ui.gameOn = was; File.Delete(StandstillWatch.Log); if (had != null) File.WriteAllBytes(StandstillWatch.Log, had); }
            });
            step("window: it does not wait for the disk to take its heartbeat, and a long wait is written down", () =>
            {
                var had = File.Exists(StandstillWatch.Log) ? File.ReadAllBytes(StandstillWatch.Log) : null; File.Delete(StandstillWatch.Log); var was = ui.beat; int beats = 0;
                try
                {
                    System.Threading.SpinWait.SpinUntil(() => !ui.beating, 5000); ui.beat = now => { beats++; System.Threading.Thread.Sleep(2200); };
                    var held = System.Diagnostics.Stopwatch.StartNew(); ui.DoAgentRequests(); ui.DoAgentRequests(); if (held.ElapsedMilliseconds > 1000) throw new Exception($"the window waited {held.ElapsedMilliseconds} ms");
                    if (!System.Threading.SpinWait.SpinUntil(() => !ui.beating && File.Exists(StandstillWatch.Log) && U.Lines(StandstillWatch.Log).Length > 0, 5000) || beats != 1) throw new Exception($"{beats} writes at once");
                    var said = U.Lines(StandstillWatch.Log); if (said.Length != 1 || !System.Text.RegularExpressions.Regex.IsMatch(said[0], @"writing the window's heartbeat took 2\.\d s")) throw new Exception(string.Join(" / ", said));
                }
                finally { ui.beat = was; File.Delete(StandstillWatch.Log); if (had != null) File.WriteAllBytes(StandstillWatch.Log, had); }
            });
            step("window: a result with motion blur, or one that doesn't say, has no place among those without", () =>
            {
                using var lab = new MadeUpLab(ui); string older(string m) => string.Join(" ", ui.boards[m].Select(r => $"{r.Rank}:{r.Key}{(r.Older ? " older" : "")}"));
                lab.Run("wc-had-1.0-r1", "wc-had-1.0", 60, "X"); lab.Run("wc-both-1.0-r1", "wc-both-1.0", 50, "X"); ui.Settle(); Is(older("X"), "1:wc-had-1.0 2:wc-both-1.0", "only results that don't say");
                lab.Run("wc-both-1.0-r2", "wc-both-1.0", 45, "X", "", TestBlur.Line); ui.Settle(); Is(older("X") + " " + ui.boards["X"][0].Fps + "x" + ui.boards["X"][0].Runs, "1:wc-both-1.0 0:wc-had-1.0 older 45.0x1", "beside one without");
            });
            step("window: the leaderboards, the newest tests and a comparison are made from the results alone", () =>
            {
                using var lab = new MadeUpLab(ui);
                foreach (var (l, b, f, m) in new[] { ("wc-slow-1.0-r1", "wc-slow-1.0", 40.0, "X"), ("wc-slow-1.0-r2", "wc-slow-1.0", 42.0, "X"), ("wc-fast-2.0-r1", "wc-fast-2.0", 61.0, "X"), ("wc-fast-1.0-r1", "wc-fast-1.0", 50.0, "X"), ("wc-small-1.0-r1", "wc-small-1.0", 80.0, "S"), ("wc-slow-1.0-t-r1", "wc-slow-1.0", 39.0, "X") }) lab.Run(l, b, f, m);
                ui.Settle();
                string Board(string m) => string.Join(" ", ui.boards[m].Select(r => $"{r.Rank}:{r.Key}={r.Fps}x{r.Runs}"));
                Is(Board("X"), "1:wc-fast-2.0=61.0x1 2:wc-slow-1.0=41.0x2 3:wc-slow-1.0-t=39.0x1", "Series X, the older version left out"); Is(Board("S"), "1:wc-small-1.0=80.0x1", "Series S");
                if (!ui.hasOlder["X"] || ui.hasOlder["S"]) throw new Exception("the switch for older versions is there where there are none, or missing where there are some");
                try { ui.ShowOlderVersions(true); ui.Settle(); Is(Board("X"), "1:wc-fast-2.0=61.0x1 2:wc-fast-1.0=50.0x1 3:wc-slow-1.0=41.0x2 4:wc-slow-1.0-t=39.0x1", "with the older version"); ui.TableView(ui.boards["X"]); } finally { ui.ShowOlderVersions(false); ui.Settle(); }
                Is(Board("X"), "1:wc-fast-2.0=61.0x1 2:wc-slow-1.0=41.0x2 3:wc-slow-1.0-t=39.0x1", "without it again");
                Is(string.Join(" ", ui.recentTests.Select(r => r.Labels + "=" + r.Fps)), "wc-slow-1.0-t-r1=39.0 wc-small-1.0-r1=80.0 wc-fast-1.0-r1=50.0 wc-fast-2.0-r1=61.0 wc-slow-1.0-r1|wc-slow-1.0-r2=41.0", "newest tests");
                Is(ui.TB("HeaderInfo").Text, "6 runs", "the runs counter");
                // (rows stay the same ones while nothing in them changed; A and B follow their setups when one has a new run)
                var fast = ui.boards["X"][0]; ui.cmp[0] = fast; ui.cmp[1] = ui.boards["X"][1]; ui.refChanged = true; ui.Refresh(); if (!ReferenceEquals(ui.boards["X"][0], fast)) throw new Exception("the rows were made again though nothing changed");
                lab.Run("wc-slow-1.0-r3", "wc-slow-1.0", 45); ui.resultsStamp = -1; ui.Settle(); if (!ReferenceEquals(ui.cmp[1], ui.boards["X"][1]) || ui.cmp[1].Runs != 3 || ui.cmp[0].Key != "wc-fast-2.0") throw new Exception($"A is {ui.cmp[0].Key}, B {ui.cmp[1].Key} with {ui.cmp[1].Runs} runs");
                var text = CompareExport.ChatText(ui.cmp[0], ui.cmp[1]); foreach (var want in new[] { "(wc-fast-2.0, Series X, 1 run)", "(wc-slow-1.0, Series X, 3 runs)", ui.Verdict(ui.cmp[0], ui.cmp[1], out _), "Leonida Test Lab " + Report.Version }) if (!text.Contains(want)) throw new Exception("the comparison as text lacks \"" + want + "\":\n" + text);
                ui.filters["X"] = "wc-slow"; if (ui.boards["X"].Count != 3) throw new Exception("a search took rows off the leaderboard the cards and agents read"); ui.filters["X"] = "";
            });
            step("window: while the builds and results are read it says so, never that there are none, and requests that pick from them wait", () =>
            {
                using var lab = new MadeUpLab(ui); lab.Build("wc-new-1.0"); lab.Build("wc-old-1.0"); lab.Run("wc-old-1.0-r1", "wc-old-1.0", 40);
                var play = ui.playMode; var box = ui.E<ComboBox>("BuildBox"); var asked = Lab.R("agent-requests"); Directory.CreateDirectory(asked); File.WriteAllText(Path.Combine(asked, "1.json"), "{\"action\":\"select\",\"data\":{\"build\":\"wc-new-1.0\"}}");
                void Start() { ui.runs = null; ui.allBuilds = null; ui.resultsIn = ui.buildsIn = ui.runsRead = false; ui.boards["X"] = new List<BoardRow>(); ui.boards["S"] = new List<BoardRow>(); ui.recentTests = new List<RecentRow>(); box.ItemsSource = null; box.Tag = null; ui.playPick = null; ui.playPicked = false; ui.resultsStamp = -1; ui.buildsStamp = null; ui.benchSig = ui.cardsSig = null; }
                try
                {
                    foreach (var mode in new[] { true, false })
                    {
                        ui.playMode = mode; Start(); ui.Refresh(); ui.DoAgentRequests(); if (ui.ListsIn) throw new Exception("read on the window's thread");
                        if (mode) Is(ui.TB("PlayName").Text + "|" + ui.TB("PlayInfo").Text + "|" + ((ui.E<ItemsControl>("BuildCards").ItemsSource as IEnumerable<BuildCard>)?.Count() ?? 0), "Reading your builds...||0", "Play while reading");
                        else { var words = TextIn(ui.E<Border>("BenchView").Child); if (words.Any(w => w.StartsWith("No ")) || words.Count(w => w == "Reading your results...") != 2) throw new Exception("Benchmark while reading: " + string.Join("; ", words)); }
                        if (File.Exists(Path.Combine(asked, "done", "1.json"))) throw new Exception("a request was done before the lists were in");
                        ui.Settle(); if (box.Items.Count != 2 || ui.boards["X"].Count != 1) throw new Exception($"{box.Items.Count} builds, {ui.boards["X"].Count} rows");
                        if (mode) Is(ui.TB("PlayName").ToolTip + " " + string.Join(" ", ((IEnumerable<BuildCard>)ui.E<ItemsControl>("BuildCards").ItemsSource).Select(c => c.Build + "=" + c.Fps)), "wc-old-1.0 wc-old-1.0=40.0 wc-new-1.0=" + ((IEnumerable<BuildCard>)ui.E<ItemsControl>("BuildCards").ItemsSource).Last().Fps, "Play when read: the build with a result first");
                    }
                    ui.DoAgentRequests(); Is((box.SelectedItem as KnownBuild)?.Name, "wc-new-1.0", "the request, once they are in");
                    // (the build picked stays picked when the lists are read again, and one just added is picked when it is there)
                    ui.buildsStamp = null; lab.Run("wc-old-1.0-r2", "wc-old-1.0", 41); ui.Settle(); Is((box.SelectedItem as KnownBuild)?.Name, "wc-new-1.0", "after new results");
                    ui.selectWhenAdded = "wc-third-1.0"; ui.Settle(); Is((box.SelectedItem as KnownBuild)?.Name, "wc-new-1.0", "before the added one is there"); lab.Build("wc-third-1.0"); ui.buildsStamp = null; ui.Settle(); Is((box.SelectedItem as KnownBuild)?.Name + " " + ui.start.Picked, "wc-third-1.0 wc-third-1.0", "the build just added, here and on the first test's page");
                }
                finally { ui.playMode = play; ui.selectWhenAdded = null; ui.playPick = null; ui.playPicked = false; }
            });
            step("window: a build put in or taken out while the Lab is open shows by itself, whole, and never during a test", () =>
            {
                using var lab = new MadeUpLab(ui); lab.Build("wc-one-1.0"); ui.Settle(); ui.Settle(); var host = ui.E<StackPanel>("ToastHost"); host.Children.Clear(); var was = Runner.Current;
                string Listed() => string.Join(" ", ui.E<ComboBox>("BuildBox").Items.Cast<KnownBuild>().Select(b => b.Name)); void Later() { ui.arrivedAt = default; ui.Settle(); ui.Settle(); }
                try
                {
                    Data.QuietSeconds = 3600; lab.Build("wc-two-1.0"); Later(); Is(Listed(), "wc-one-1.0", "while it is copied"); ui.LookForBuilds(); ui.Settle(); if (!TextIn(host).Contains("A build is still being copied")) throw new Exception("the button said: " + string.Join("; ", TextIn(host)));
                    Data.QuietSeconds = 0; host.Children.Clear(); Later(); Is(Listed(), "wc-one-1.0 wc-two-1.0", "once it is whole"); if (!TextIn(host).Any(t => t.StartsWith("Build added"))) throw new Exception("not told of: " + string.Join("; ", TextIn(host)));
                    ui.LookForBuilds(); ui.Settle(); if (!TextIn(host).Contains("No new builds")) throw new Exception("the button said nothing");
                    Runner.Current = "wc-test-r1"; ui.buildsReadIn = "wc-test-r1"; lab.Build("wc-three-1.0"); Later(); ui.LookForBuilds(); Later(); Is(Listed(), "wc-one-1.0 wc-two-1.0", "during a test");
                    Runner.Current = was; Later(); Is(Listed(), "wc-one-1.0 wc-three-1.0 wc-two-1.0", "after the test");
                    Directory.Delete(Path.Combine(Lab.Builds, "wc-two-1.0"), true); Later(); Is(Listed(), "wc-one-1.0 wc-three-1.0", "one deleted");
                }
                finally { Runner.Current = was; host.Children.Clear(); }
            });
            step("window: \"driver changed\" compares the driver as the results keep it", () =>
            {
                var c = new Card { Name = "made up", Vendor = "amd", Driver = "amdgpu", DriverShown = "Mesa 25.2.8 (amdgpu)" }; Is(InResults(c, true), "Mesa 25.2.8 (amdgpu)", "on Linux"); Is(InResults(c, false), "amdgpu", "on Windows");
                if (Os.Name == "Linux" && Os.Cards.Main() is { } main) Is(InResults(main), Os.Pc.Hardware().Get("gpu_driver"), "this PC's card, in its results");
            });
            step("window: a version added beside another is offered its shaders, and once it has worked the other one may go", () =>
            {
                using var lab = new MadeUpLab(ui); var cache = Lab.Cache; Lab.Cache = Path.Combine(Lab.Builds, "..", "Cache"); var local = ShaderPlaces.Local; ShaderPlaces.Local = Path.Combine(Lab.Builds, "none"); bool play = ui.playMode; var host = ui.E<StackPanel>("ToastHost"); ui.TakeAnew(); ui.takeTell.Clear();
                void Until(Func<bool> so, string what) { for (var t = System.Diagnostics.Stopwatch.StartNew(); !so();) { if (t.ElapsedMilliseconds > 10000) throw new Exception("never " + what + ": " + string.Join("; ", TextIn(host).Concat(TextIn(ui.playTools)))); System.Threading.Thread.Sleep(20); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); } }
                bool Button(string word) { ui.PlayMoreAgain(); return TextIn(ui.playTools).Any(t => t == word); }
                try
                {
                    lab.Build("wc-fork-1.0"); var f = Path.Combine(Lab.Cache, "wc-fork-1.0", "a.bin"); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, new byte[21 << 20]); ui.playMode = true; ui.Settle(); ui.Settle(); host.Children.Clear();
                    lab.Build("wc-fork-1.1"); ui.arrivedAt = default; ui.Settle(); ui.Settle(); Until(() => TextIn(host).Any(t => t.EndsWith("1.0 already")), "asked");
                    var k = ui.FindBuild("wc-fork-1.1"); var old = U.PrettyFull("wc-fork-1.0"); ui.playPick = k.Name; ui.playPicked = true; if (!Button("Copy from " + old)) throw new Exception("no button: " + string.Join("; ", TextIn(ui.playTools)));
                    Is(TakeOver.Take(k, ui.takeOffers[k.Name]) ?? "done", "done", "the copy"); ui.TakeAnew(); host.Children.Clear(); ui.TakenOverTick(); if (host.Children.Count > 0 || Button("Remove " + old)) throw new Exception("asked to remove it before the new one worked");
                    Lab.Set("ShaderWarm:" + k.Name, DateTime.Now.AddMinutes(1).ToString("s")); ui.TakenOverTick(); if (!TextIn(host).Contains(U.PrettyFull(k.Name) + " works") || !Button("Remove " + old)) throw new Exception("not asked: " + string.Join("; ", TextIn(host).Concat(TextIn(ui.playTools))));
                    host.Children.Clear(); ui.TakenOverTick(); if (host.Children.Count > 0) throw new Exception("asked twice"); if (!Directory.Exists(Path.Combine(Lab.Builds, "wc-fork-1.0")) || !File.Exists(f)) throw new Exception("removed by itself");
                }
                finally { Lab.Cache = cache; ShaderPlaces.Local = local; ui.playMode = play; ui.playPick = null; ui.playPicked = false; host.Children.Clear(); ui.TakeAnew(); ui.takeTell.Clear(); }
            });
            step("this PC: what the system did not tell has no line, so none has a gap in it", () =>
            {
                List<string> Shown(Dictionary<string, object> pc, Dictionary<string, object> facts) { var w = new Window(); var list = new StackPanel(); ui.FillPc(w, list, pc, facts, new List<Tuple<string, double, string>>()); return TextIn(list).ToList(); }
                var none = Shown(new Dictionary<string, object> { ["cpu"] = "Test CPU", ["ram_gb"] = 16 }, new Dictionary<string, object>()); var gap = new[] { "MHz", "MT/s", "used", "Committed", "cores,", ", ," }.Where(g => none.Any(t => t.Contains(g))).ToList();
                if (gap.Count > 0 || !none.Contains("Test CPU, 16 GB") || none.Contains("Base clock") || !none.Contains("Not known on this PC")) throw new Exception(string.Join(", ", gap) + ": " + string.Join("; ", none));
                var all = Shown(new Dictionary<string, object> { ["cpu"] = "Test CPU", ["cpu_max_mhz"] = 3300, ["ram_gb"] = 32, ["ram_sticks"] = 2, ["ram_mts"] = 3200 }, new Dictionary<string, object>()); if (!all.Contains("3300 MHz") || !all.Contains("2 sticks at 3200 MT/s")) throw new Exception("known ones: " + string.Join("; ", all));
            });
            step("window: a full drive is said once, not written down as a mistake of the Lab", () =>
            {
                var host = ui.E<StackPanel>("ToastHost"); host.Children.Clear(); ui.fullSaid = default; var full = new IOException("full", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
                try
                {
                    if (ui.FullDrive(new IOException("in use")) || host.Children.Count > 0) throw new Exception("another mistake was taken for a full drive"); if (!ui.FullDrive(new InvalidOperationException("saving", full)) || !ui.FullDrive(full)) throw new Exception("not seen as a full drive");
                    Is(TextIn(host).Count(t => t == "The drive is full").ToString(), "1", "how often it is said");
                }
                finally { host.Children.Clear(); ui.fullSaid = default; }
            });
            step("window: opened again on a smaller screen it fits, and its place is kept where it does", () =>
            {
                string at(double x, double y, double w, double h, Rect screen) { var r = OnScreen(new Rect(x, y, w, h), screen); return $"{r.Left} {r.Top} {r.Width} {r.Height}"; }
                Rect hd = new Rect(0, 0, 1920, 1080), two = new Rect(-1920, 0, 4480, 1440);
                Is(at(0, 0, 2500, 1400, hd), "0 0 1920 1080", "a window of a larger screen"); Is(at(900, 100, 1200, 800, hd), "720 100 1200 800", "half of it outside"); Is(at(300, 100, 1200, 800, hd), "300 100 1200 800", "one that fits");
                Is(at(-7, 0, 974, 1087, hd), "-7 0 974 1087", "put to one side by Windows"); Is(at(-1900, 50, 1500, 900, two), "-1900 50 1500 900", "on a second screen left of the first");
            });
            step("window: a build that could not be added is told at once, with why; one that was added is no failed test", () =>
            {
                using var lab = new MadeUpLab(ui); lab.Build("wc-one-1.0"); ui.Settle(); ui.Settle(); var host = ui.E<StackPanel>("ToastHost"); host.Children.Clear(); ui.toastWait.Clear(); var was = Runner.Current;
                List<string> Ended(string label, string status)
                {
                    host.Children.Clear(); ui.adding[label] = "VODKA 0.9"; Runner.Current = label; File.WriteAllText(Lab.R(label + "-status.txt"), "Getting the build (3%, 00:12)"); ui.Settle(); if (host.Children.Count > 0) throw new Exception("told before its end: " + string.Join("; ", TextIn(host)));
                    Runner.Current = was; File.WriteAllText(Lab.R(label + "-status.txt"), status); ui.Settle(); foreach (var k in ui.toastWait.Keys.ToList()) ui.toastWait[k] = DateTime.UtcNow.AddMinutes(-1); ui.Settle(); return TextIn(host).ToList();
                }
                try
                {
                    var said = Ended("add-wc-a-1", "not run: no game exe found in /x"); if (said.Count(t => t == "VODKA 0.9 could not be added") != 1 || !said.Contains("No game exe found in /x. (E12)") || said.Any(t => t.StartsWith("Test failed"))) throw new Exception("a failed one: " + string.Join("; ", said));
                    said = Ended("add-wc-b-1", "done"); if (said.Count > 0) throw new Exception("one that was added: " + string.Join("; ", said));
                    said = Ended("add-wc-c-1", "not run: skipped before its game started"); if (said.Count > 0) throw new Exception("a skipped one: " + string.Join("; ", said));
                }
                finally { Runner.Current = was; ui.adding.Clear(); ui.toastWait.Clear(); host.Children.Clear(); }
            });
            step("window: a failed test is told with its reason and code, stays with the offer to report it, and nothing is sent by that", () =>
            {
                using var lab = new MadeUpLab(ui); lab.Build("wc-one-1.0"); ui.Settle(); ui.Settle(); var host = ui.E<StackPanel>("ToastHost"); ui.toastWait.Clear(); ui.offered.Clear(); var was = Runner.Current; string wasOn = Lab.Get("SendBugReports", "0"); Lab.Set("SendBugReports", "0");
                int Out() => new[] { BugReport.Outbox, BugReport.Sent }.Where(Directory.Exists).Sum(d => Directory.GetFiles(d).Length); int before = Out();
                List<string> Ended(string label, string status, string crash = null)
                {
                    host.Children.Clear(); Runner.Current = label; ui.Settle(); if (crash != null) File.WriteAllText(Lab.R(label + "-crash.txt"), crash); File.WriteAllText(Lab.R(label + "-status.txt"), status);
                    Runner.Current = was; ui.Settle(); foreach (var k in ui.toastWait.Keys.ToList()) ui.toastWait[k] = DateTime.UtcNow.AddMinutes(-1); ui.Settle(); return TextIn(host).ToList();
                }
                Button Offer() => PartsIn<Button>(host).FirstOrDefault(b => b.Content as string == "Send this report");
                try
                {
                    var said = Ended("wc-one-1.0-r1", "done (stuck on a menu: nothing loaded, compiled or moved for 5 min (400 s), 6:40 in all)"); if (!said.Any(t => t.Contains("Stuck on a menu") && t.EndsWith("(E41)")) || Offer() == null) throw new Exception("stuck: " + string.Join("; ", said));
                    Offer().RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); if (ui.bugForm == null) throw new Exception("the button opened nothing"); var form = string.Join("\n", PartsIn<TextBox>(ui.bugForm.Content).Select(t => t.Text)); ui.bugForm.Close(); if (!form.StartsWith("E41: the game stood still on a menu\nThe test of ")) throw new Exception("the form: " + form);
                    said = Ended("wc-one-1.0-r2", "done (stuck on a menu: nothing loaded, compiled or moved for 5 min (410 s), 6:50 in all)"); if (!said.Any(t => t.Contains("(E41)")) || Offer() != null) throw new Exception("the same again: " + string.Join("; ", said));
                    said = Ended("wc-one-1.0-r3", "not run: only 3.0 GB free on E:, where Cache is (at least 10 GB must stay free there: make room, then queue it again)"); if (!said.Any(t => t.EndsWith("(E18)")) || Offer() != null) throw new Exception("no room: " + string.Join("; ", said));
                    said = Ended("wc-one-1.0-r4", "not run: skipped before its game started"); if (said.Count > 0) throw new Exception("a skipped one: " + string.Join("; ", said));
                    said = Ended("wc-one-1.0-warm", "done (stopped after 900 s, 15:00 in all)"); if (said.Count > 0) throw new Exception("a warm-up that ran to its limit: " + string.Join("; ", said));
                    if (Out() != before) throw new Exception("a report was made without a press on Send");
                }
                finally { Runner.Current = was; Lab.Set("SendBugReports", wasOn); ui.toastWait.Clear(); ui.offered.Clear(); host.Children.Clear(); ui.bugForm?.Close(); }
            });
            step("window: a build has one number, on its Play page, its card and the leaderboard", () =>
            {
                using var lab = new MadeUpLab(ui); bool play = ui.playMode;
                try
                {
                    // (two tests of one build under names of their own, as "Run a test" makes them, and a build between the best and the average of those)
                    lab.Run("wc-a-1.0-1223-r1", "wc-a-1.0", 40); lab.Run("wc-a-1.0-1224-r1", "wc-a-1.0", 44); lab.Run("wc-b-1.0-r1", "wc-b-1.0", 43);
                    ui.playMode = true; ui.Settle(); ui.Settle(); ui.playPick = "wc-a-1.0"; ui.playPicked = true; ui.ShowBest();
                    Is(string.Join(" ", ((IEnumerable<BuildCard>)ui.E<ItemsControl>("BuildCards").ItemsSource).Where(c => !c.IsAdd).Select(c => c.RankText + c.Build + "=" + c.Fps)), "#1wc-b-1.0=43.0 #2wc-a-1.0=42.0", $"the cards (runs {ui.runs?.Count}, on a board {ui.boardable.Count}, shown {ui.boards["X"].Count}, board \"{BoardSet}\", running {Runner.Current}, wrong {ui.resultsWrong})");   // (they were empty once on GitHub, 28 Dec 2026, and never again in 41 tries: this tells why)
                    var hero = string.Join("", ui.TB("PlayStat").Inlines.OfType<Run>().Skip(1).Select(r => r.Text)); if (!hero.Contains("#2 of 2")) throw new Exception("its place on its own page: " + hero);
                    Is(ui.NumberOf(ui.BoardRows().Where(r => r.Build == "wc-a-1.0")).FpsText, "42.0", "its number");
                    ui.playMode = false; ui.benchSig = null; ui.ShowBench(); Is(string.Join(" ", ui.benchLines.Select(l => l.Rank + l.Build + "=" + U.F(l.Fps, "0.0"))), "1wc-b-1.0=43.0 2wc-a-1.0=42.0", "the leaderboard");
                }
                finally { ui.playMode = play; ui.playPick = null; ui.playPicked = false; }
            });
            step("window: asking how big a build's shader cache is leaves no empty folder, and a setting of a program that is gone goes", () =>
            {
                var name = "wc-gone-1.0"; var exe = Path.Combine(Lab.Builds, name, "game.exe"); GameStart.CacheOf(new KnownBuild { Name = name, Dir = Path.GetDirectoryName(exe), Exe = exe }, Engine.Victory, false);
                if (Directory.Exists(Path.Combine(Lab.Cache, name))) throw new Exception("an empty folder in Cache");
                Lab.Set("WcGone:" + exe, "a,b"); Lab.Forget(l => l.StartsWith("WcGone:")); if (Lab.Get("WcGone:" + exe, null) != null) throw new Exception("the setting is still there");
            });
            step("window: a test that ends is told, once, with its place, and the picked build stays", () =>
            {
                using var lab = new MadeUpLab(ui); lab.Run("wc-a-1.0-r1", "wc-a-1.0", 40); var host = ui.E<StackPanel>("ToastHost"); host.Children.Clear(); ui.Settle(); ui.Settle();
                if (host.Children.Count != 0) throw new Exception("told of what was there at the start: " + string.Join("; ", TextIn(host)));
                lab.Run("wc-b-1.0-r1", "wc-b-1.0", 50); ui.Settle(); ui.Settle(); var said = TextIn(host); host.Children.Clear();
                Is(string.Join("; ", said.Where(w => w.Contains("Test") || w.Contains("fps"))), "Test finished: wc-b-1.0-r1; 50.0 fps on Series X  \u00B7  new best", "the notice");
            });
            step("window: \"Slower than before\", and a card's change since the version before, only against the same test at the same settings", () =>
            {
                using var lab = new MadeUpLab(ui); var host = ui.E<StackPanel>("ToastHost"); bool play = ui.playMode; string at4K = "VICTORY_RES=3840x2160", at1440 = "VICTORY_RES=2560x1440";
                // (told: what a test that just ended says of its build)
                void Told(string label, double fps, string want, params string[] lines) { lab.Run(label, "wc-a-1.1", fps, "X", "", lines); ui.Settle(); ui.Settle(); var said = string.Join("; ", TextIn(host).SkipWhile(w => !w.StartsWith("Slower")).Take(2)); host.Children.Clear(); Is(said, want, label); }
                string Change(string build) => ((IEnumerable<BuildCard>)ui.E<ItemsControl>("BuildCards").ItemsSource).First(c => c.Build == build).DeltaText ?? "";
                try
                {
                    ui.playMode = true; lab.Run("wc-a-1.0-r1", "wc-a-1.0", 80, "X", "", at1440); lab.Run("wc-a-1.0-uhd-r1", "wc-a-1.0", 45, "X", "", at4K); lab.Run("wc-a-1.1-q-r1", "wc-a-1.1", 82, "X", "", at1440); host.Children.Clear(); ui.Settle(); ui.Settle();
                    Is(Change("wc-a-1.1"), "+2.0 fps vs 1.0", "the version before, at 1440p both");
                    Told("wc-a-1.1-uhd-r1", 44, "", at4K);   // (its first at 4K, half of what it had at 1440p)
                    Told("wc-a-1.1-long-r1", 60, "", at1440, "ROUTE=other.txt");   // (another test: a camera flight's file)
                    Told("wc-a-1.1-uhd2-r1", 40, "Slower than before: Wc A; 40.0 fps vs its best 44.0 (-9.1%). Open to see what changed", at4K); Told("wc-a-1.1-uhd3-r1", 43.5, "", at4K); Told("wc-a-1.1-uhd-r2", 60, "", at4K);
                    // two that end at once: the later one is held against the earlier one, not the other way round
                    lab.Run("wc-a-1.1-mid-r1", "wc-a-1.1", 30, "X", "", "VICTORY_RES=1920x1080"); Told("wc-a-1.1-mid-r2", 50, "", "VICTORY_RES=1920x1080");
                    // (no result of the version before with the settings of this one's best: no change shown)
                    lab.Run("wc-b-1.0-r1", "wc-b-1.0", 80, "X", "", at1440); lab.Run("wc-b-1.1-r1", "wc-b-1.1", 40, "X", "", at4K); ui.Settle(); Is(Change("wc-b-1.1"), "", "4K against 1440p");
                }
                finally { ui.playMode = play; ui.playPick = null; ui.playPicked = false; host.Children.Clear(); }
            });
            step("window: an agent presses a button, a tick, a box and a drop-down by name, and nothing greyed out", () =>
            {
                string said = ""; var go = new Button { Name = "WcGo", Content = new TextBlock { Text = "Wc go" } }; go.Click += (s, e) => said += "go "; var off = new Button { Content = new TextBlock { Text = "Wc off" }, IsEnabled = false }; off.Click += (s, e) => said += "off ";
                var tick = new CheckBox { Name = "WcTick" }; var box = new TextBox { Name = "WcBox", Width = 80 }; var list = new ComboBox { Name = "WcList", Width = 80, ItemsSource = new[] { "one", "two" } };
                var all = new StackPanel(); foreach (var x in new UIElement[] { go, off, tick, box, list }) all.Children.Add(x); var w = new Window { Title = "Wc press", Width = 200, Height = 220, Content = all, ShowInTaskbar = false, ShowActivated = false }; w.Show();
                void Press(string words, string text, string want) { var got = ui.PressOne(null, words, "wc press", text); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ContextIdle); if (!got.StartsWith(want)) throw new Exception($"{words}: {got}"); }
                try
                {
                    w.UpdateLayout(); Press("wc GO", null, "pressed"); Press("WcTick", null, "pressed"); Press("WcBox", "hello", "set"); Press("WcList", "TWO", "set"); Press("Wc off", null, "not pressed"); Press("Wc none", null, "not pressed"); Press("WcList", "three", "not picked: its lines are one | two");
                    Is(said + tick.IsChecked + " " + box.Text + " " + list.SelectedItem, "go True hello two", "what was pressed");
                }
                finally { w.Close(); }
            });
            step("window: a build hidden on the Play page stays hidden until \"Show hidden builds\" brings it back", () =>
            {
                using var lab = new MadeUpLab(ui); bool play = ui.playMode; var button = ui.E<Button>("ShowHidden");
                string Cards() => string.Join(" ", ((IEnumerable<BuildCard>)ui.E<ItemsControl>("BuildCards").ItemsSource).Select(c => c.IsAdd ? "(" + c.AddTitle + ")" : c.Build + "=" + c.Fps)) + (button.Visibility == Visibility.Visible ? " +button" : "");
                void Hide(string build) => ui.BuildMenu(build, null).Items.OfType<MenuItem>().Single(i => (i.Header as string) == "Hide").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                void ReadAgain() { ui.hidden = new List<HiddenBuild>(); ui.runs = null; ui.allBuilds = null; ui.resultsStamp = -1; ui.buildsStamp = null; ui.cardsSig = null; ui.Settle(); }   // (as a new start does)
                try
                {
                    ui.playMode = true; foreach (var b in new[] { "wc-one-1.0", "wc-two-1.0", "wc-untested-1.0" }) lab.Build(b);
                    lab.Run("wc-one-1.0-r1", "wc-one-1.0", 40); lab.Run("wc-one-1.0-b-r1", "wc-one-1.0", 30); lab.Run("wc-one-1.0-own-r1", "wc-one-1.0", 90); lab.Run("wc-two-1.0-r1", "wc-two-1.0", 60); Data.ToggleArchived("X", "wc-one-1.0-own"); ReadAgain();
                    Is(Cards(), "wc-two-1.0=60.0 wc-one-1.0=35.0 wc-untested-1.0=", "before anything is hidden");
                    Hide("wc-one-1.0"); ui.Settle(); Is(Cards(), "wc-two-1.0=60.0 wc-untested-1.0= +button", "hidden"); ui.buildsStamp = null; ui.Settle(); Is(Cards(), "wc-two-1.0=60.0 wc-untested-1.0= +button", "the build list read again"); ReadAgain(); Is(Cards(), "wc-two-1.0=60.0 wc-untested-1.0= +button", "after a restart");
                    if (!File.Exists(Path.Combine(Lab.Export, "wc-one-1.0", "r1", "run.json")) || Data.ArchivedKept().Count != 3) throw new Exception("archived: " + string.Join(", ", Data.ArchivedKept()));
                    lab.Build("wc-one-1.1"); ReadAgain(); if (!Cards().Contains("wc-one-1.1=")) throw new Exception("a new version of a hidden build: " + Cards());
                    // the picked one hidden: another is picked; every one hidden: that is what it says, not that there is none
                    ui.playPick = "wc-two-1.0"; ui.playPicked = true; Lab.Set("PlayPick", "wc-two-1.0"); Hide("wc-two-1.0"); ui.Settle(); if (ui.playPick == "wc-two-1.0" || ui.IsHidden(ui.playPick, null) || Lab.Get("PlayPick", "") != "") throw new Exception("picked: " + ui.playPick);
                    Hide("wc-untested-1.0"); Hide("wc-one-1.1"); ReadAgain(); Is(Cards() + " " + ui.TB("PlayName").Text, "(Add a build) +button Every build is hidden", "every build hidden");
                    foreach (var b in new[] { "wc-two-1.0", "wc-untested-1.0", "wc-one-1.1" }) HiddenBuild.Show(b); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); ui.Settle();
                    ReadAgain(); Is(string.Join(" ", Cards().Split(' ').OrderBy(x => x, StringComparer.Ordinal)), "wc-one-1.0=35.0 wc-one-1.1= wc-two-1.0=60.0 wc-untested-1.0=", "all brought back, without what was archived by hand"); Is(string.Join(" ", Data.ArchivedKept()), "X|wc-one-1.0-own", "archived in the end");
                }
                finally { ui.playMode = play; ui.playPick = null; ui.playPicked = false; }
            });
            step("window: a build's runs at 4K and at 1440p are never averaged, Compare takes the ticked ones, and a build in the person's own folder can't be deleted", () =>
            {
                using var lab = new MadeUpLab(ui); bool play = ui.playMode; var own = Path.Combine(Lab.Data, "selftest-own");
                void Run(string label, string build, double fps, int width, int height)
                {
                    lab.Run(label, build, fps); File.WriteAllText(Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "settings-check.json"), $"{{\"items\":[],\"upscaler\":{{\"kind\":\"dlss\",\"mode\":\"quality\",\"ratio\":0.67,\"output_width\":{width},\"output_height\":{height}}}}}");
                }
                string Lines() { ui.benchSig = null; ui.ShowBench(); return string.Join(" ", ui.benchLines.Select(l => $"{l.Build}={U.F(l.Fps, "0.0")} of {l.Runs} at {l.Best.Size}")); }
                try
                {
                    ui.playMode = false; Run("wc-a-1.0-r1", "wc-a-1.0", 30, 3840, 2160); Run("wc-a-1.0-r2", "wc-a-1.0", 40, 2560, 1440); Run("wc-a-1.0-r3", "wc-a-1.0", 42, 2560, 1440); lab.Run("wc-a-1.0-r4", "wc-a-1.0", 44); Run("wc-b-1.0-r1", "wc-b-1.0", 35, 3840, 2160);
                    ui.Settle(); Is(Lines(), "wc-a-1.0=42.0 of 3 at 1440p wc-b-1.0=35.0 of 1 at 2160p", "the leaderboard"); if (!ui.picturesDiffer) throw new Exception("the sizes are not told");
                    var ln = ui.benchLines[0]; if (!TextIn(ui.RunsView(ln, 900)).Any(t => t.Contains("2160p") && t.Contains("other picture settings, not in the average"))) throw new Exception("its runs: " + string.Join("; ", TextIn(ui.RunsView(ln, 900))));
                    ui.SetSlot(0, ln.Best); Is(ui.cmp[0].Labels + " " + ui.cmp[0].Fps, "wc-a-1.0-r2|wc-a-1.0-r3|wc-a-1.0-r4 42.0", "compared by itself");
                    ui.Tick(ln, "wc-a-1.0-r4", false); Is(ui.cmp[0].Labels + " " + ui.cmp[0].Fps, "wc-a-1.0-r2|wc-a-1.0-r3 41.0", "one taken out"); ui.resultsStamp = -1; ui.Settle(); Is(ui.cmp[0].Fps, "41.0", "after the results were read again"); Is(U.F(ui.benchLines[0].Fps, "0.0"), "42.0", "the leaderboard's own number");
                    ui.Tick(ln, "wc-a-1.0-r1", true); Is(ui.cmp[0].Labels, "wc-a-1.0-r1|wc-a-1.0-r2|wc-a-1.0-r3", "one of the others put in"); ui.Tick(ln, "wc-a-1.0-r1", false); ui.Tick(ln, "wc-a-1.0-r4", true); Is(ui.cmp[0].Fps + " " + ui.ticks.Count, "42.0 0", "as it was");
                    Directory.CreateDirectory(own); lab.Build("wc-a-1.0"); ui.playMode = true; ui.buildsStamp = null; ui.Settle(); var box = ui.E<ComboBox>("BuildBox"); box.ItemsSource = ((IEnumerable<KnownBuild>)box.ItemsSource).Append(new KnownBuild { Name = "wc-mine-1.0", Dir = own, Exe = Path.Combine(own, "victory.exe") }).ToList();
                    string Label(string build) => ui.BuildMenu(build, null).Items.OfType<MenuItem>().Select(i => i.Header as string).Single(h => h is "Delete build…" or "Remove build…");
                    Is(Label("wc-mine-1.0") + " " + Label("wc-a-1.0"), "Remove build… Delete build…", "the menu");
                    HiddenBuild.Hide("wc-mine-1.0", new string[0], new Tuple<string, string>[0]); HiddenBuild.Back("wc-mine-1.0"); Is(HiddenBuild.All().Count.ToString(), "0", "added again after it was removed");
                }
                finally { ui.ticks.Clear(); ui.playMode = play; if (Directory.Exists(own)) Directory.Delete(own, true); }
            });
            step("window: builds are ranked only against those with the same resolution, upscaler mode and Ray Reconstruction setting", () =>
            {
                using var lab = new MadeUpLab(ui); bool play = ui.playMode;
                void Run(string build, double fps, int height, string mode, bool rr = false)
                {
                    var label = build + "-r1"; lab.Run(label, build, fps); File.WriteAllText(Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "settings-check.json"), $"{{\"items\":[],\"upscaler\":{{\"kind\":\"dlss\",\"mode\":\"{mode}\",\"ray_reconstruction\":{(rr ? "true" : "false")},\"output_width\":{height * 16 / 9},\"output_height\":{height}}}}}");
                }
                string Lines() { ui.benchSig = null; ui.ShowBench(); return string.Join(" ", ui.benchLines.Select(l => l.Rank + ":" + l.Build)); }
                try
                {
                    ui.playMode = false; Run("wp-a-1.0", 40, 2160, "quality"); Run("wp-b-1.0", 60, 1440, "quality"); Run("wp-c-1.0", 45, 2160, "quality"); ui.Settle(); Is(Lines(), "1:wp-c-1.0 2:wp-a-1.0 1:wp-b-1.0", "the places");
                    Run("wp-d-1.0", 70, 2160, "performance"); Run("wp-e-1.0", 20, 2160, "quality", true); lab.Run("wp-f-1.0-r1", "wp-f-1.0", 42); ui.resultsStamp = -1; ui.Settle(); var said = Lines();
                    if (!said.StartsWith("1:wp-c-1.0 2:wp-f-1.0 3:wp-a-1.0 1:")) throw new Exception("one that doesn't say its picture goes with the most: " + said);
                    var texts = TextIn(ui.Table(ui.boards[ui.Series])).ToList(); foreach (var want in new[] { "4K, DLSS Quality", "1440p, DLSS Quality", "4K, DLSS Performance", "4K, DLSS Quality with Ray Reconstruction" }) Is(texts.Count(t => t == want).ToString(), "1", "the heading " + want);
                    ui.benchSort = "build"; ui.benchDesc = false; Lines(); if (ui.Against(ui.benchLines.First(l => l.Build == "wp-b-1.0")) != null) throw new Exception("held against another picture"); Is(ui.Against(ui.benchLines[1]).Build, "wp-c-1.0", "held against");
                    var picture = string.Join("|", TextIn(BoardPicture(ui.benchLines, ui.benchLines.Select(l => (IReadOnlyList<string[]>)new[] { new string[9] }).ToList(), BoardSet, "X"))); if (!picture.Contains("4K, DLSS Performance|")) throw new Exception("the shared picture: " + picture);
                }
                finally { ui.benchSort = "fps"; ui.benchDesc = true; ui.playMode = play; }
            });
            step("window: Clean up space lists each build with what it takes, and deletes only what was picked", () =>
            {
                using var lab = new MadeUpLab(ui); var (data, cache) = (Lab.Data, Lab.Cache); var home = Path.GetDirectoryName(Lab.Export);
                string Put(int mb, params string[] at) { var f = Path.Combine(new[] { home }.Concat(at).ToArray()); Directory.CreateDirectory(Path.GetDirectoryName(f)); using var s = File.Create(f); s.SetLength((long)mb << 20); return f; }
                try
                {
                    Lab.Data = home; Lab.Cache = Path.Combine(home, "Cache"); foreach (var b in new[] { "wc-a-1.0", "wc-b-1.0" }) lab.Build(b); lab.Run("wc-a-1.0-r1", "wc-a-1.0", 50);
                    var big = Put(300, "Builds", "wc-a-1.0", "data.bin"); var a = Put(40, "Cache", "wc-a-1.0", "pipelines", "1"); var two = Put(20, "Cache", "wc-b-1.0", "pipelines", "1"); var driver = Put(9, "Cache", "NVIDIA-DXCache", "1"); ui.allBuilds = null; ui.Settle(); ui.Settle();
                    ui.CleanupDialog((w, rows, other, show) =>
                    {
                        try
                        {
                            Is(string.Join(" ", rows.OrderByDescending(r => r.Bytes).Select(r => r.Name + "=" + KeptDownloads.Size(r.Bytes))), "Wc A 1.0=342 MB Wc B 1.0=22 MB", "the builds"); Is(string.Join("|", other.Where(p => p.CanGo).Select(p => p.Name)), "The graphics driver's shaders|Game logs of old runs", "the rest");
                            var text = string.Join("|", TextIn(w.FindName("Head")).Concat(TextIn(w.FindName("List")))); foreach (var word in new[] { "Your builds take 363 MB", "Results and saves always stay.", "SHADERS", "Wc A 1.0", "302 MB", "Other files" }) if (!text.Contains(word)) throw new Exception($"no \"{word}\" in: {text}");
                            if (PickedSpace(rows, other).Count != 0) throw new Exception("something is picked from the start");
                            rows.Single(r => r.Name == "Wc A 1.0")[SpaceKind.Build].Picked = true; rows.Single(r => r.Name == "Wc B 1.0")[SpaceKind.Shaders].Picked = true; show(); var picked = PickedSpace(rows, other); Is(string.Join("|", picked.Select(x => x.Plan.Path)), Path.Combine(Lab.Builds, "wc-a-1.0") + "|" + Path.Combine(Lab.Cache, "wc-b-1.0"), "picked");
                            var asked = CleanupAsks(rows, other, picked.Sum(x => x.Plan.Bytes)); foreach (var word in new[] { "Delete 322 MB for good?", "Wc A 1.0. The Lab keeps no download", "Shaders: Wc B 1.0", "Results and saves stay" }) if (!asked.Contains(word)) throw new Exception($"no \"{word}\" in: {asked}");
                            Is(string.Join("|", DeleteSpace(picked)), "", "what went wrong"); if (Directory.Exists(Path.GetDirectoryName(big)) || File.Exists(two) || !File.Exists(a) || !File.Exists(driver) || !File.Exists(Path.Combine(Lab.Export, "wc-a-1.0", "r1", "run.json"))) throw new Exception("not what was picked is gone");
                        }
                        finally { w.Close(); }
                    });
                }
                finally { (Lab.Data, Lab.Cache) = (data, cache); }
            });
            step("window: the fps so far of a test being timed, and a comparison exported away from the window's thread", () =>
            {
                ui.DrawLive((DateTime.UtcNow.AddSeconds(-10), 44, new List<double> { 40, 41.5, 39.25 })); Is(ui.TB("NowFps").Text + "|" + ui.E<FrameworkElement>("NowLive").Visibility, "39.3 fps|Visible", "a test being timed"); if (!ui.TB("NowLeft").Text.EndsWith("s left of 44")) throw new Exception(ui.TB("NowLeft").Text);
                ui.ShowLive(); Is(ui.E<FrameworkElement>("NowLive").Visibility.ToString(), "Collapsed", "no test going on");
                using var lab = new MadeUpLab(ui); foreach (var b in new[] { "wc-a-1.0", "wc-b-1.0" }) { lab.Run(b + "-r1", b, 50); File.WriteAllLines(Lab.R(b + "-r1-presentmon.csv"), new[] { "Application,CPUStartTimeInMs,MsBetweenPresents" }.Concat(Enumerable.Range(0, 900).Select(i => $"game,{i * 20},{20 + i % 7}"))); }
                ui.Settle(); var (x, y) = (ui.boards["X"][0], ui.boards["X"][1]); string dir = null;
                ui.Reads.Ask("a check", () => CompareExport.Export(CompareExport.Spec(x.Key, x.Mode, x.Labels), CompareExport.Spec(y.Key, y.Mode, y.Labels), Setups.ComparisonMismatch(x, y)), d => dir = d); ui.Settle();
                try { foreach (var n in new[] { "Compare.md", "compare.png" }) if (dir == null || new FileInfo(Path.Combine(dir, n)).Length < 100) throw new Exception(n + " is not there: " + dir); }
                finally { if (dir != null && !dir.StartsWith(Lab.Export)) Directory.Delete(dir, true); }
            });
            step("window: a build's video is offered in its picture's place, two are compared with a line between them, and without any nothing is", () =>
            {
                using var lab = new MadeUpLab(ui); bool play = ui.playMode; var was = ui.videos; var stills = ui.stills;
                bool Has(object part, string word) => TextIn(part).Any(t => t.Contains(word)); BuildCard Card(string build) { ui.cardsSig = null; ui.ShowBest(); return ((IEnumerable<BuildCard>)ui.E<ItemsControl>("BuildCards").ItemsSource).First(c => c.Build == build); }
                try
                {
                    foreach (var b in new[] { "wc-a-1.0", "wc-b-1.0", "wc-c-1.0" }) { lab.Build(b); lab.Run(b + "-r1", b, 50); } ui.playMode = true; ui.videos = new Dictionary<string, RunVideo>(); ui.stills = new Dictionary<string, BitmapSource>(); ui.Settle(); ui.playPick = "wc-a-1.0"; ui.playPicked = true;
                    if (Card("wc-a-1.0").HasVideo || ui.E<StackPanel>("PlayVideoBox").Children.Count != 0) throw new Exception("a video offered where there is none");
                    foreach (var b in new[] { "wc-a-1.0", "wc-b-1.0" }) { var home = Path.Combine(Lab.Export, Report.BuildName(b + "-r1"), Report.RunName(b + "-r1")); var f = Path.Combine(Lab.Root, b + ".mp4"); File.WriteAllText(f, ""); try { File.WriteAllLines(Path.Combine(home, "video.txt"), new[] { "FILE=" + f, "START=1", "SECONDS=4" }); ui.videos[home] = RunVideo.Of(home); } finally { File.Delete(f); } }
                    ui.stills[ui.NewestVideo("wc-a-1.0").File] = Paint.Of(new int[64 * 36], 64);
                    var card = Card("wc-a-1.0"); if (!card.HasVideo || !ReferenceEquals(card.Pic, ui.stills.Values.First()) || !Has(ui.E<StackPanel>("PlayVideoBox"), "Video")) throw new Exception("not offered"); if (Card("wc-c-1.0").HasVideo) throw new Exception("offered for another build");
                    ui.cmp[0] = ui.AllRows().First(r => r.Build == "wc-a-1.0"); ui.cmp[1] = ui.AllRows().First(r => r.Build == "wc-c-1.0"); if (ui.VideoPair() != null) throw new Exception("a pair with one video"); ui.cmp[1] = ui.AllRows().First(r => r.Build == "wc-b-1.0"); var (a, two) = ui.VideoPair().Value;
                    ui.ShowVideo(a, two, 0, v =>
                    {
                        // (the window's thread takes what the player shows)
                        void Until(Func<bool> so, string what) { for (var t = System.Diagnostics.Stopwatch.StartNew(); !so();) { if (t.ElapsedMilliseconds > 10000) throw new Exception("never " + what + ": " + v.Said()); System.Threading.Thread.Sleep(5); win(); } }
                        void win() => ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
                        Until(() => v.Split.A.Source != null && v.Split.B.Source != null, "shown"); v.Press(Key.Right); Until(() => v.Player.At > 0, "one picture on"); v.Press(Key.Left); Until(() => v.Player.At < 0.001, "back");
                        v.Split.Divide(0.25); if (Math.Abs(v.Split.Cut(0) - 0.25) > 0.1) throw new Exception("the line crosses at " + v.Split.Cut(0)); v.Split.Zoom(4, new Point(0, 0)); if (v.Split.Cut(0) > 0.1) throw new Exception("zoomed in, it crosses at " + v.Split.Cut(0));
                        // (A 16:9, B 4:3: equally high, B in the middle, and beside B nothing of A)
                        v.Split.Fit(); v.Split.Divide(0); v.Host.UpdateLayout(); double left(Image i) => i.RenderTransform.Value.Transform(new Point(0, 0)).X; double middle(Image i) => left(i) + i.Width / 2; Image ia = v.Split.A, ib = v.Split.B; double w = v.Host.ActualWidth, h = v.Host.ActualHeight;
                        if (ia.Height != ib.Height || Math.Abs(ia.Width / ia.Height - 16 / 9.0) > 0.01 || Math.Abs(ib.Width / ib.Height - 4 / 3.0) > 0.01 || Math.Abs(middle(ia) - middle(ib)) > 0.5) throw new Exception($"two shapes: A {ia.Width} x {ia.Height} at {middle(ia)}, B {ib.Width} x {ib.Height} at {middle(ib)}");
                        int beside() => Paint.Pixels(Paint.Snapshot(v.Host, 1, null))[(int)(h * 0.6) * (int)Math.Ceiling(w) + (int)(left(ia) + ia.Width * 0.05)] & 0xFFFFFF;
                        if (beside() != 0x120F18) throw new Exception($"beside B is {beside():X6}"); v.Split.Divide(1); v.Host.UpdateLayout(); if (beside() == 0x120F18) throw new Exception("A is not seen there");
                        v.W.Width += 40; Until(() => v.Split.Zoomed == 1, "whole again in a window of another size");
                        v.Press(Key.Space); Until(() => v.Player.At > 0.2, "playing"); v.Press(Key.Space); Until(() => !v.Player.Playing, "paused"); if (v.Said() != "") throw new Exception(v.Said());
                    }, r => new MadeUpVideo(MadeUpVideo.Uneven(6), r == two ? 48 : 64, 36));
                    // (its own run's frame times under the film: a stutter 2.6 s into the test plays from a second before it, elsewhere the film shows that second)
                    ui.ShowVideo(a, null, 0, v =>
                    {
                        var ms = Enumerable.Repeat(20.0, 200).ToArray(); ms[130] = 200; var g = new Moments(v.Player); double to = -1; bool plays = false; g.Pressed = (at, on) => { to = at; plays = on; }; g.Add(ms, null, new List<double> { ms.Sum() / 1000 }, AccC); g.View.Width = 400; ((StackPanel)((Border)v.W.FindName("Foot")).Child).Children.Add(g.View); v.W.UpdateLayout();
                        var on = g.Stutters.ToList(); if (on.Count != 1) throw new Exception(on.Count + " stutters under the film"); g.Press(on[0] + 3); if (!plays || Math.Abs(to - 1.6) > 0.03) throw new Exception($"a stutter at 2.6 s: from {to}, playing {plays}"); g.Press(100); if (plays || Math.Abs(to - 1) > 0.03) throw new Exception($"a quarter along: {to}, playing {plays}");
                    }, r => new MadeUpVideo(MadeUpVideo.Uneven(6), 64, 36));
                }
                finally { ui.videos = was; ui.stills = stills; ui.playMode = play; ui.playPick = null; ui.playPicked = false; }
            });
            step("window: two builds' pictures are laid over each other part by part, cut at the line, zoomed and moved as one", () =>
            {
                string named(string buildA, string buildB, string toolsB = null) { var (x, y) = SliderNames(new BoardRow { Key = "test-1", Build = buildA }, new BoardRow { Key = "test-2", Build = buildB, Tools = toolsB }); return x + "|" + y; }
                Is(named("nerr-7.2", "vodka-0.9.2"), "Nerr 7.2|VODKA 0.9.2", "the builds' names"); Is(named("nerr-7.2", "nerr-7.2"), "Nerr 7.2 (test-1)|Nerr 7.2 (test-2)", "two tests of one build");
                Is(named("nerr-7.2", "nerr-7.2", RunTools.LinuxRun), "Nerr 7.2 on Windows|Nerr 7.2 on Linux", "one build on both systems"); Is(named("", "nerr-7.2"), "test-1|Nerr 7.2", "a build not known");
                Func<ImageSource> of(int colour, int width) => () => Paint.Of(Enumerable.Repeat(colour, width * width * 9 / 16).ToArray(), width);
                ui.PictureSlider("a against b", "A", "B", new List<(string, Func<ImageSource>, Func<ImageSource>)> { ("City", of(0xFF0000, 64), of(0x00FF00, 64)), ("Night", of(0x0000FF, 64), of(0xFFFF00, 32)) }, v =>
                {
                    void Must(bool ok, string said) { if (!ok) throw new Exception(said); }
                    int[] Seen() { v.Host.UpdateLayout(); return Paint.Pixels(Paint.Snapshot(v.Host, 1, null)); } int w = (int)v.Host.ActualWidth, h = (int)v.Host.ActualHeight; int At(double x, double y) => Seen()[(int)(y * h) * w + (int)(x * w)] & 0xFFFFFF;
                    Is(string.Join("|", v.Parts.Select(AutomationProperties.GetName)), "City|Night", "the parts' names for a screen reader"); Must(v.Parts.Count == 2 && At(0.25, 0.7) == 0xFF0000 && At(0.75, 0.7) == 0x00FF00, $"the first part: {At(0.25, 0.7):X6} {At(0.75, 0.7):X6}"); v.Divide(w * 0.1); Must(At(0.25, 0.7) == 0x00FF00, "the line moved");
                    v.Zoom(4, new Point(w * 0.5, h * 0.5)); Must(At(0.05, 0.7) == 0xFF0000 && At(0.25, 0.7) == 0x00FF00, "zoomed: the line stays"); Must(v.A.RenderTransform.Value == v.B.RenderTransform.Value && v.A.RenderTransform.Value.M11 == 4, "not zoomed as one");
                    v.Parts[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Must(At(0.05, 0.7) == 0x0000FF && At(0.25, 0.7) == 0xFFFF00 && v.Note.Text.Contains("different sizes"), "the second part");
                });
            });
            step("window: picture quality shows two builds' spots, changes sides, and marks what differs", () =>
            {
                var dir = Path.Combine(Lab.Results, "selftest-pictures"); Directory.CreateDirectory(dir);
                try
                {
                    // (the first build's picture has a square of another colour)
                    PictureTest.Taken made(string name, bool square, params string[] spots)
                    {
                        const int wide = 640; var px = new int[wide * 360]; for (int i = 0; i < px.Length; i++) px[i] = square && i % wide >= 480 && i / wide >= 240 ? 0xE08020 : 0x303030;
                        return new PictureTest.Taken { Label = name, Build = name, Quality = "DLAA", At = DateTime.Now, Files = spots.Select(s => { var f = Path.Combine(dir, name + s + ".png"); Paint.SavePng(Paint.Of(px, wide), f); return (s, f); }).ToList() };
                    }
                    ui.PictureQuality(new List<PictureTest.Taken>(), (v, a, b) => { if (v.Parts.Count != 0 || !v.Note.Text.StartsWith("No pictures yet")) throw new Exception("without a run: " + v.Note.Text); });
                    ui.PictureQuality(new List<PictureTest.Taken> { made("one-1.0", true, "Street", "Beach"), made("two-1.0", false, "Beach", "Street"), made("three-1.0", false, "Street") }, (v, a, b) =>
                    {
                        int Seen(double x, double y) { v.Host.UpdateLayout(); var px = Paint.Pixels(Paint.Snapshot(v.Host, 1, null)); int w = (int)v.Host.ActualWidth, h = (int)v.Host.ActualHeight; return px[(int)(y * h) * w + (int)(x * w)] & 0xFFFFFF; }
                        Is(string.Join("|", v.Parts.Select(AutomationProperties.GetName)), "Beach|Street", "the spots both have"); Is($"{Seen(0.9, 0.9):X6}", "E08020", "B, right of the line"); if (!v.Note.Text.Contains("B: DLAA")) throw new Exception(v.Note.Text);
                        v.Parts[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Shell.Press(v.Changes);
                        for (var t = System.Diagnostics.Stopwatch.StartNew(); v.Busy() && t.ElapsedMilliseconds < 10000;) { System.Threading.Thread.Sleep(10); v.W.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); }
                        if (!v.Note.Text.Contains("In colour")) throw new Exception("marked: " + v.Note.Text); Is($"{Seen(0.9, 0.9):X6}", "E08020", "what differs"); if ((Seen(0.2, 0.7) & 255) >= 0x30) throw new Exception("what is the same is not darker");
                        a.SelectedIndex = 2; if (v.Parts.Count != 0 || v.A.Source == null) throw new Exception($"one spot in common: {v.Parts.Count} buttons");
                    });
                }
                finally { Directory.Delete(dir, true); }
            });
            step("window: while an update puts its files in place no test, game or request starts and the window stays open", () =>
            {
                if (!Runner.BeginCleanup("the update")) throw new Exception("the runner is busy");
                var asked = Lab.R("agent-requests"); var f = Path.Combine(asked, "selftest-installing.json"); Directory.CreateDirectory(asked); File.WriteAllText(f, "{\"action\":\"clickable\"}");
                try
                {
                    ui.installing = true; Is(Runner.GameHold(), "the update is running", "what holds the tests"); ui.DoAgentRequests(); if (!File.Exists(f)) throw new Exception("a request was taken");
                    var running = Runner.Running; ui.EnsureRunner(false); if (Runner.Running != running) throw new Exception("the runner was started"); var e = new System.ComponentModel.CancelEventArgs(); ui.Closing(ui, e); if (!e.Cancel) throw new Exception("the window closes between two files"); if (Runner.BeginCleanup()) throw new Exception("Clean up space starts too");
                }
                finally { ui.installing = false; Runner.Cleaning = false; File.Delete(f); ui.E<StackPanel>("ToastHost").Children.Clear(); }
            });
            step("window: an update brings every licence and Data/App, keeps Settings.txt, and one that fails gives the old files back", () =>
            {
                var dir = Path.Combine(Lab.Data, "selftest-update"); string from = Path.Combine(dir, "new"), here = Path.Combine(dir, "here"), kept = Path.Combine(dir, "kept"); if (Directory.Exists(dir)) Directory.Delete(dir, true);
                void Put(string at, string name, string text) { var f = Path.Combine(at, name); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); }
                string Has(string name) { var f = Path.Combine(here, name); return File.Exists(f) ? File.ReadAllText(f) : "none"; }
                try
                {
                    var tool = Path.Combine("Data", "App", "tool.txt"); var font = Path.Combine("font-licenses", "One-LICENSE.txt");
                    foreach (var name in new[] { "CHANGELOG.md", "LICENSE.txt", "VISE-LICENSE.txt", "Settings.txt", tool, font }) Put(from, name, "new"); foreach (var name in new[] { "CHANGELOG.md", "LICENSE.txt", "Settings.txt", tool }) Put(here, name, "old");
                    KeepParts(from, here, kept); CopyParts(from, here);
                    Is(string.Join(" ", new[] { "CHANGELOG.md", "LICENSE.txt", "VISE-LICENSE.txt", font, tool, "Settings.txt" }.Select(Has)), "new new new new new old", "after the update");
                    WayBack.PutBack(kept, here); Is(string.Join(" ", new[] { "CHANGELOG.md", "LICENSE.txt", "VISE-LICENSE.txt", font, tool, "Settings.txt", "new-files.txt" }.Select(Has)), "old old none none old old none", "after one that failed");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("window: an agent's Play that cannot start says so, and leaves no box that waits for a click", () =>
            {
                bool busy = Runner.Cleaning; var toasts = ui.E<StackPanel>("ToastHost").Children;
                try { Runner.Cleaning = true; ui.inAgent = true; var said = ui.PlayFor(new KnownBuild { Name = "WcPlay" }, "series-x"); if (!said.StartsWith("not started: Wait for ")) throw new Exception(said); if (toasts.Count == 0) throw new Exception("the window says nothing"); }
                finally { Runner.Cleaning = busy; ui.inAgent = false; toasts.Clear(); }
            });
            step("window: Saves lists the copies, marks the one the save is now, and Go back changes the save and the mark", () => SaveBackupsChecks.InFolder((root, save) =>
            {
                var mine = Lab.MySave; Lab.MySave = save;
                try
                {
                    var k = new KnownBuild { Name = "WcSaves", Exe = Path.Combine(root, "x") }; List<string> Rows(Window w) => TextIn(((DockPanel)w.Content).Children[1]);
                    ui.SavesWindow(k, w => { if (!Rows(w).Any(t => t.StartsWith("No copies yet"))) throw new Exception(string.Join("|", Rows(w))); });
                    var one = SaveBackupsChecks.Of(save); SaveBackups.Keep(save, "before playing A"); SaveBackupsChecks.Put(save, "two"); SaveBackups.Keep(save, "after 5 min in A");
                    ui.SavesWindow(k, w =>
                    {
                        string Said() => string.Join("|", Rows(w).Where(t => t.StartsWith("Your save now") || t.Contains(" A") || t.StartsWith("Done")));
                        Is(Said(), "Your save now|After 5 min in A|Before playing A", "the list"); var list = (Panel)((ScrollViewer)((Panel)((Border)((DockPanel)w.Content).Children[1]).Child).Children[1]).Content;
                        Shell.Press((Button)((Panel)((Border)list.Children[1]).Child).Children[0]); Is(SaveBackupsChecks.Of(save), one, "the save"); if (!Said().StartsWith("After 5 min in A|Your save now|Before playing A|Done. Play goes on from Today")) throw new Exception(Said());
                    });
                }
                finally { Lab.MySave = mine; }
            }));
            step("window: closed while a game is played, it takes the Lab's lines out of the build's env.ini, unless the game only starts", () =>
            {
                using var lab = new MadeUpLab(ui); var ini = Path.Combine(Lab.Builds, "env.ini"); long at = ui.playAt;
                try
                {
                    File.WriteAllText(ini, "x = 1\r\n" + Hustler.Mark + "\r\n"); File.WriteAllText(Lab.R("env-lines-placed.txt"), ini + "\r\n");
                    ui.playAt = Environment.TickCount64; ui.LinesBack(); if (!File.ReadAllText(ini).Contains(Hustler.Mark)) throw new Exception("taken out before the game has read them");
                    ui.playAt -= 60000; ui.LinesBack(); Is(File.ReadAllText(ini), "x = 1", "after closing");
                }
                finally { ui.playAt = at; }
            });
        }
    }
}
