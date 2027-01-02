// "Make a video" in the comparison: one finished video of A and B side by side (SideBySide.cs), short for a chat or the whole test.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        static string ComparisonVideos => Path.Combine(Film.Folder, "Comparisons");

        // Both sides of the video. Their fps come from counted runs of the same test and settings as the films; when one build has none, both show the
        // filmed runs' own, which are lower. (Reads files: not on the window's thread)
        static (SideBySide.Side A, SideBySide.Side B, List<string> Parts) SidesOf(BoardRow a, BoardRow b, RunVideo filmA, RunVideo filmB)
        {
            static string look(string label) { var p = BoardFacts.Picture(SavedResult.ReadReport(label), label); return string.Join(", ", new[] { p.Upscaler ?? BoardFacts.UpscalerOf(label), p.Size }.Where(x => !string.IsNullOrEmpty(x))); }
            static List<string> counted(BoardRow r, RunVideo film) { var key = Measurement.ForRun(film.Label); return key == null ? new List<string>() : Timed(r).Where(l => l != film.Label && Measurement.ForRun(l) == key && look(l) == look(film.Label) && Data.FramesOf(l) != null).ToList(); }
            var runsA = counted(a, filmA); var runsB = counted(b, filmB); bool filmed = runsA.Count == 0 || runsB.Count == 0;
            SideBySide.Side side(BoardRow r, RunVideo film, List<string> runs)
            {
                if (filmed) runs = new List<string> { film.Label }; runs = runs.OrderBy(l => StatOf(Data.FramesOf(l), "fps_median") ?? 0).ToList(); var run = runs[runs.Count / 2];
                var f = Data.FramesOf(run) ?? throw new InvalidDataException($"No frame times were kept of the film of {VideoName(film)}."); var parts = RunVideo.PartsOf(run, f.Ms.Sum() / 1000);
                if (parts.Count != film.Parts.Count) throw new InvalidDataException($"The film of {VideoName(film)} doesn't have every part of the test.");
                return new SideBySide.Side(string.Join(" ", U.Pretty(r.Build)).Trim(), look(run), film, f.Ms, parts, RunsStat(runs, "fps_median") ?? 0, RunsStat(runs, "fps_1pct_low") ?? 0, filmed);
            }
            var names = SavedResult.PlacesOf(filmA.Label).Select(p => FlightPlaces.Shown(Json.S(p, "name"))).ToList(); return (side(a, filmA, runsA), side(b, filmB, runsB), names.Count == filmA.Parts.Count ? names : new List<string> { TestShown(filmA.Test) });
        }

        void ShareVideo()
        {
            if (VideoPair() is not { } pair || cmp[0] is not { } a || cmp[1] is not { } b) return; if (NoVideoNow is string busy) { Msg(busy, "Make a video"); return; }
            var w = Framed("Make a video", 720, 460, "<Border x:Name=\"Host\" Padding=\"24,20\"/>"); var host = (Border)w.FindName("Host"); var stop = new CancellationTokenSource(); bool open = true; w.Closed += (s, e) => { open = false; stop.Cancel(); };
            var page = new StackPanel(); host.Child = page; TextBlock Say(string t, double size, string color) { var x = Tx(t, size, color); x.TextWrapping = TextWrapping.Wrap; x.Margin = new Thickness(0, 0, 0, 10); page.Children.Add(x); return x; }
            static string Long(double s) => s < 90 ? $"{s:0} seconds" : $"{(int)s / 60}:{s % 60:00} minutes";
            Say($"{VideoName(pair.A)} and {VideoName(pair.B)} side by side", 18, TxtC); Say("Both show the same second of the test, with their fps and a graph of their frame times below.", 13, Txt2C);
            if (Setups.ComparisonMismatch(a, b) is string apart) Say("These two weren't tested the same way: " + apart + ". The fps in the video can't be compared fairly.", 13, WarnC);
            void Choice(bool brief, string name, string about) { var x = Flat(name + ", " + Long(SideBySide.Length(pair.A, pair.B, brief)), null, () => Make(brief), null, brief); x.HorizontalAlignment = HorizontalAlignment.Left; x.Margin = new Thickness(0, 10, 0, 4); page.Children.Add(x); Say(about, 13, Txt3C); }
            Choice(true, "Short", "A few seconds of each part. Under 25 MB, so it can be posted in a chat."); Choice(false, "Whole test", "Every second of the test, in better quality. For YouTube.");
            w.Show();

            void Make(bool brief)
            {
                page.Children.Clear(); Say("Making the video", 18, TxtC); var now = Say("Reading the runs\u2026", 13, Txt2C); var bar = new ProgressBar { Height = 8, Maximum = 1, Foreground = Brush(AccC), Background = Brush(LineC), BorderThickness = new Thickness(0), Margin = new Thickness(0, 4, 0, 16) }; page.Children.Add(bar);
                var end = Flat("Cancel", null, w.Close); end.HorizontalAlignment = HorizontalAlignment.Left; page.Children.Add(end); string busyNow = null; var vendor = Os.Cards.Main()?.Vendor ?? "";
                void On(Action x) => w.Dispatcher.BeginInvoke(new Action(() => { if (open) x(); }));
                new Thread(() =>
                {
                    try
                    {
                        Directory.CreateDirectory(ComparisonVideos); if (DiskRoom.Short(new[] { ComparisonVideos }, 3) is string full) throw new IOException(full);
                        var ffmpeg = Ltl.Tools.Get("ffmpeg"); if (!ffmpeg.Here) Ltl.Tools.Install(ffmpeg, t => On(() => now.Text = t), out _);
                        var x = SidesOf(a, b, pair.A, pair.B); var file = Path.Combine(ComparisonVideos, Film.Named(x.A.Name + " vs " + x.B.Name, brief ? "short" : "whole test", DateTime.Now)); On(() => now.Text = "This can take a few minutes. You can keep using the Lab.");
                        // (a test or a game that starts meanwhile goes first: this would cost it fps)
                        SideBySide.Make(x.A, x.B, x.Parts, brief, vendor, file, done => { if (busyNow == null && NoVideoNow is string no) { busyNow = no; stop.Cancel(); } On(() => bar.Value = done); }, stop.Token);
                        On(() => Done(file, x.A.Filmed));
                    }
                    catch (OperationCanceledException) { On(() => Failed(busyNow ?? "It was stopped.")); }
                    catch (Exception e) { Diagnostics.Log("a comparison video", e, a.Build + " " + b.Build); On(() => Failed("The video could not be made: " + e.Message)); }
                }) { IsBackground = true, Name = "comparison video" }.Start();
            }
            void Failed(string why) { page.Children.Clear(); Say("No video was made", 18, TxtC); Say(why, 13, WarnC); }
            void Done(string file, bool filmed)
            {
                page.Children.Clear(); Say("The video is ready", 18, TxtC); Say($"{Path.GetFileName(file)}, {new FileInfo(file).Length / 1048576.0:0} MB", 13, Txt2C);
                if (filmed) Say("Its fps are from the filmed runs, and filming costs some fps. After a counted test of both builds with the same settings, a new video shows those.", 13, WarnC);
                var row = new WrapPanel(); page.Children.Add(row); row.Children.Add(Flat("Play it", "\uE768", () => U.Open(file), null, true)); row.Children.Add(Flat("Open its folder", "\uE838", () => Os.Desktop.OpenFolder(ComparisonVideos))); foreach (FrameworkElement x in row.Children) x.Margin = new Thickness(0, 6, 8, 0);
            }
        }
    }
}
