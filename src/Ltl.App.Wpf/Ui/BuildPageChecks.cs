// The self-checks of a build's page (BuildPage.cs), on a made-up history (MadeUpLab, WindowChecks.cs) with made-up films.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        static readonly string[] MadeUpParts = { "downtown", "night", "deck", "road", "coast" };
        // A finished benchmark with its frame times: five parts of 300 frames, and the frames (of all 1500) at which the picture stood still for 0.4 s.
        static void TimedRun(MadeUpLab lab, string label, string build, double fps, params int[] still)
        {
            lab.Parts(label, build, true, MadeUpParts.Select(p => (p, fps, fps * 0.7)).ToArray()); var f = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "run.json"); File.WriteAllText(f, File.ReadAllText(f).Replace("{\"name\":", "{\"frames\":300,\"name\":"));
            var ms = Enumerable.Range(0, 1500).Select(i => still.Contains(i) ? 400 : 1000 / fps).ToList(); File.WriteAllLines(Lab.R(label + "-presentmon.csv"), new[] { "Application,MsBetweenPresents,MsCPUBusy,MsGPUBusy" }.Concat(ms.Select(v => "ft," + U.F(v, "0.000") + ",5,8")));
            double at = 0; var zones = new List<string>(); for (int i = 0; i < 5; i++) { double from = at; at += ms.Skip(i * 300).Take(300).Sum() / 1000; zones.Add(FormattableString.Invariant($"{from:0.000}-{at:0.000}")); } File.WriteAllLines(Lab.R(label + "-timed.txt"), new[] { "from_s=0", FormattableString.Invariant($"seconds={at:0.000}"), "zones=" + string.Join(" ", zones) });
        }
        // A film of a build's benchmark, every part of it as long: for the window, no file is read.
        static RunVideo MadeUpFilm(string label, string build, double part) => new RunVideo { File = Path.Combine(Lab.Results, label + ".mp4"), Label = label, Build = build, Test = LockedTest.Benchmark, When = new DateTime(2026, 12, 2), Parts = Enumerable.Range(0, 5).Select(i => (2 + i * (part + 1), 2 + i * (part + 1) + part)).ToList() };

        static void BuildPageChecks(Action<string, Action> step, MainUi ui)
        {
            void Must(bool ok, string said) { if (!ok) throw new Exception(said); }
            IEnumerable<T> All<T>(object part) where T : class
            {
                if (part is T t) yield return t; var inside = part switch { Panel p => p.Children.Cast<object>(), Border d => new object[] { d.Child }, ContentControl k => new[] { k.Content }, _ => new object[0] };
                foreach (var c in inside) if (c != null) foreach (var x in All<T>(c)) yield return x;
            }
            void Late() { for (int i = 0; i < 3; i++) { ui.Settle(); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); } }
            void OnPage(Action<MadeUpLab, Func<string, string>> check)
            {
                using var lab = new MadeUpLab(ui); Lab.Set("SingleTests", "0"); bool play = ui.playMode; var (videos, stills, at) = (ui.videos, ui.stills, ui.videosAt); var open = PageFilm.Open; ui.playMode = false; ui.videos = new Dictionary<string, RunVideo>(); ui.stills = new Dictionary<string, BitmapSource>(); ui.videosAt = DateTime.MaxValue.AddYears(-1);
                // Opens a build's page as the button does and says everything written on it.
                string Page(string build) { Late(); ui.MakeLines(ui.boards[ui.Series]); ui.OpenBuildPage(ui.benchLines.First(l => l.Build == build).Line); Late(); return string.Join("|", TextIn(ui.E<Border>("BenchView").Child)); }
                try { check(lab, Page); } finally { ui.StopPageFilm(); ui.buildPage = null; ui.playMode = play; (ui.videos, ui.stills, ui.videosAt) = (videos, stills, at); PageFilm.Open = open; }
            }
            step("a build's page: versions in their order, only of the same settings", () =>
            {
                VersionFps v(string build, int day) => new VersionFps { Build = build, When = new DateTime(2026, 12, day) };
                var got = string.Join(" ", InVersionOrder(new List<VersionFps> { v("nerr-7.2", 1), v("nerr-6.0.1", 9), v("nerr-7.10", 2), v("nerr-6.0", 9) }, BuildVersion.Newer).Select(x => x.Build)); Must(got == "nerr-6.0 nerr-6.0.1 nerr-7.2 nerr-7.10", got);
            });
            step("a build's page: with one run, no film and no other version it shows what there is, and goes when its result is archived", () => OnPage((lab, page) =>
            {
                TimedRun(lab, "bp-one-1.0-r1", "bp-one-1.0", 50); var said = page("bp-one-1.0"); Must(ui.buildPage != null && said.Contains("|50.0 fps|") && said.Contains("Fps through the benchmark"), said);
                Must(!said.Contains("Fps of each version") && !said.Contains("#1") && ui.pageFilm == null && !said.Contains("stutter, click"), "says what it doesn't have: " + said); Must(All<Image>(ui.E<Border>("BenchView").Child).Count() == 0, "an empty picture");
                var row = ui.AllRows().First(r => r.Build == "bp-one-1.0"); Data.ToggleArchived(row.Mode, Data.GroupKey("bp-one-1.0-r1")); Late(); Must(ui.buildPage == null, "still open"); 
                // (a run without frame times, and a test of one part)
                lab.Run("bp-old-1.0-r1", "bp-old-1.0", 40, lines: "ROUTE=" + LockedTest.Benchmark); lab.Both("bp-two-1.0-r1", "bp-two-1.0", 40, 50); said = page("bp-two-1.0"); Must(said.Contains("No frame times were kept"), said);
            }));
            step("a build's page: its versions, also one that was deleted, but none of another setting", () => OnPage((lab, page) =>
            {
                Lab.Set("OlderVersions", "0"); TimedRun(lab, "nerr-7.0-r1", "nerr-7.0", 40); TimedRun(lab, "nerr-7.1-r1", "nerr-7.1", 45); TimedRun(lab, "nerr-7.2-r1", "nerr-7.2", 50); TimedRun(lab, "nerr-7.2-r2", "nerr-7.2", 52); lab.Run("nerr-6.0-r1", "nerr-6.0", 90); TimedRun(lab, "vodka-0.9.2-r1", "vodka-0.9.2", 47);
                Late(); Data.ToggleArchived("X", Data.GroupKey("nerr-7.1-r1")); var said = page("nerr-7.2"); var ln = ui.benchLines.First(l => l.Line == ui.buildPage);
                var got = string.Join(" ", ui.VersionsOf(ln).Select(v => $"{v.Version}={U.F(v.Fps, "0.0")}/{v.Runs}")); Must(got == "7.0=40.0/1 7.1=45.0/1 7.2=51.0/2", got); Must(said.Contains("Fps of each version") && said.Contains("#1 of your 2 builds"), said);
                foreach (var w in new[] { 760.0, 1500 }) { ui.win.Width = w; Late(); Must(ui.buildPage != null, $"gone at {w}"); }
                Must(ui.LeavePage() && ui.buildPage == null && !ui.LeavePage(), "Escape leaves it open");
            }));
            step("a build's page: the graph's line of the version before is of the same settings, as the chart of the versions is", () => OnPage((lab, page) =>
            {
                // (7.1 was tested a second time, much smaller: its picture's size is in the check of its settings)
                void size(string label, int width, int height) => File.WriteAllText(Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "settings-check.json"), $"{{\"items\":[],\"upscaler\":{{\"kind\":\"dlss\",\"mode\":\"quality\",\"ratio\":0.67,\"output_width\":{width},\"output_height\":{height}}}}}");
                TimedRun(lab, "nerr-7.1-r1", "nerr-7.1", 45); size("nerr-7.1-r1", 2560, 1440); TimedRun(lab, "nerr-7.1-small-r1", "nerr-7.1", 91); size("nerr-7.1-small-r1", 1280, 720); TimedRun(lab, "nerr-7.2-r1", "nerr-7.2", 50); size("nerr-7.2-r1", 2560, 1440);
                var said = page("nerr-7.2"); var ln = ui.benchLines.First(l => l.Line == ui.buildPage); var got = string.Join(" ", ui.VersionsOf(ln).Select(v => $"{v.Version}={U.F(v.Fps, "0.0")}")); Must(got == "7.1=45.0 7.2=50.0", got); Must(string.Join(" ", ui.HeldAgainst) == "nerr-7.1-r1", "the graph is held against " + string.Join(" ", ui.HeldAgainst));
            }));
            step("a build's page: a click on a stutter or on the graph shows the same place in its film", () => OnPage((lab, page) =>
            {
                // (another build than above: a run's frame times are kept by its name. It stands still in its second part, 0.4 s; the film's parts are longer than the run's)
                TimedRun(lab, "nerr-8.0-r1", "nerr-8.0", 50, 450); const double part = 8; var film = MadeUpFilm("nerr-8.0-video", "nerr-8.0", part); ui.videos["film"] = film; ui.stills[film.File] = Paint.Of(new int[64 * 36], 64); PageFilm.Open = v => new MadeUpVideo(MadeUpVideo.Uneven(50), 64, 36);
                var said = page("nerr-8.0"); Must(ui.pageFilm != null && said.Contains("a stutter, click to see"), "no film: " + said); var shown = ui.pageFilm;
                void Until(Func<bool> so, string what) { for (var t = System.Diagnostics.Stopwatch.StartNew(); !so();) { if (t.ElapsedMilliseconds > 10000) throw new Exception($"never {what}: at {shown.At}, says {shown.Said}"); System.Threading.Thread.Sleep(5); ui.win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); } }
                // it began 150 frames into the second part, 3 s: the film from a second before that, playing
                var run = new RunGlance(); var f = Data.FramesOf("nerr-8.0-r1"); run.Time(f.Ms, f.Places); Must(run.Stutters.Count == 1, run.Stutters.Count + " stutters"); Must(!shown.Touched, "read before a click"); shown.See(run.Stutters[0].At, run.Stutters[0].Ms); Must(Math.Abs(shown.At - (part + 2)) < 0.03, $"the stutter is shown from {shown.At}"); Must(shown.Said.Contains("0.40 s") && shown.Said.Contains("counted run"), shown.Said); Until(() => shown.At > part + 2.2 && shown.Playing, "played");
                shown.Play(); Until(() => !shown.Playing, "paused at it"); Must(shown.Said != "", "paused, it no longer says what is there");
                // (the third part begins 12.4 s into the run, 16 s into the film)
                shown.Go(run.Parts[2].From + 1); Must(Math.Abs(shown.At - (2 * part + 1)) < 0.03 && shown.Said == "", $"the deck is shown at {shown.At}, says {shown.Said}"); Until(() => Math.Abs(shown.At - (2 * part + 1)) < 0.5, "there");
                // a new result: the page is made anew around the film, which stays where it is. Another page: it ends
                double was = shown.At; TimedRun(lab, "nerr-8.0-r2", "nerr-8.0", 51); Late(); Must(ReferenceEquals(ui.pageFilm, shown) && shown.Touched && Math.Abs(shown.At - was) < 0.03 && string.Join("|", TextIn(ui.E<Border>("BenchView").Child)).Contains("50.5"), "a new result: the film is not the same");
                ui.LeavePage(); Must(ui.pageFilm == null, "the film goes on behind the leaderboard");
                // its film was deleted: the page goes on without
                said = page("nerr-8.0"); ui.videos.Clear(); ui.VideosChanged(); Late(); said = string.Join("|", TextIn(ui.E<Border>("BenchView").Child)); Must(ui.buildPage != null && ui.pageFilm == null && !said.Contains("click to see"), "a deleted film: " + said); ui.videos["film"] = film;
                // a film of fewer parts is not of the same places: nothing jumps
                film.Parts.RemoveAt(4); said = page("nerr-8.0"); Must(ui.pageFilm != null && ui.pageFilm.See == null && ui.pageFilm.Go == null, "jumps in a film that broke off: " + said);
            }));
        }
    }
}
