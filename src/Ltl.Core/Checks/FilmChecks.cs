// Filming a run (Film.cs) without a game: what FFmpeg is told, which seconds are kept, what the run's note says, and which videos go.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class FilmChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            void Is(object got, object want) { if (!Equals(got, want)) throw new Exception($"{got}, not {want}"); }
            step("film: a run made for its video never counts, any other does", () =>
            {
                Is(RunValid.Why(null, null, null, new[] { "a-video", "VIDEO=1" }) != null, true); Is(RunValid.Why(null, null, null, new[] { "a-r1" }), null); Is(RunValid.Why(null, null, null, new[] { "a-r1", "VIDEO=0" }), null);
                Is(Report.BuildName("b-1.0-video") + "|" + Report.RunName("b-1.0-video"), "b-1.0|video"); Is(QueueCheck.Problems(new List<string> { "a-video", "REPO=x", "VIDEO=1" }).Any(p => p.Contains("VIDEO")), false);
            });
            step("film: what FFmpeg is told for each maker's card", () =>
            {
                var at = DateTime.UnixEpoch.AddSeconds(12.5);
                foreach (var (maker, device, encoder) in new[] { ("nvidia", "d3d11va=card:,vendor_id=0x10de", "h264_nvenc"), ("amd", "d3d11va=card:,vendor_id=0x1002", "h264_amf"), ("intel", "d3d11va=card:,vendor_id=0x8086", "h264_qsv"), ("", "d3d11va=card:", "libx264") })
                { var w = Film.Words(maker, new IntPtr(77), at); Is(w[w.IndexOf("-init_hw_device") + 1], device); Is(w[w.IndexOf("-c:v") + 1], encoder); Is(w.Any(x => x.Contains("hwnd=77:") && x.Contains("RTCSTART-12500000)")), true); }
            });
            // (the first film made on a PC: FFmpeg writes the window's own colors, RGB, into the file around the pictures unless told otherwise)
            step("film: the video's file names the colors its pictures have, or none", () =>
            {
                string Cut(bool marked) => string.Join(" ", Film.CutWords("a", "b", new Film.Part(1, 2, 60, false), marked));
                Is(Cut(true).Contains("matrix_coefficients=5 -color_range tv -colorspace bt470bg -movflags"), true); Is(Cut(false).Contains("-color_primaries unknown -movflags"), true);
            });
            // (29 Dec 2026: a 16:9 game squeezed into a 4:3 screen; the same between bars, with an fps counter on them; the loading screen with that counter)
            step("film: a picture squeezed or between bars gets its own shape", () =>
            {
                var whole = new Rectangle(0, 0, 2064, 1574); var hd = new Size(2560, 1440); var full = new Painted((x, y) => Color.Gray); bool Counter(int x, int y) => x < 200 && y < 40;
                Painted Bars(bool counter) => new Painted((x, y) => y >= 206 && y < 1367 || counter && Counter(x, y) ? Color.Gray : Color.Black);
                Is(ShotCrop.Shape(full, hd), (whole, new Size(2798, 1574))); Is(ShotCrop.Shape(Bars(false), hd), (new Rectangle(0, 206, 2064, 1160), new Size(2064, 1160))); Is(ShotCrop.Shape(Bars(true), hd), null);
                Is(ShotCrop.Shape(full, new Size(2064, 1574)), null); Is(ShotCrop.Shape(full, Size.Empty), null); Is(ShotCrop.Shape(full, new Size(1200, 1600)).Value.As, new Size(2064, 2752));
                Is(ShotCrop.Dark(new Painted((x, y) => Counter(x, y) ? Color.Gray : Color.Black), whole), true); Is(ShotCrop.Dark(Bars(false), whole), false);
            });
            step("film: which seconds of a recording are kept", () =>
            {
                var all = Enumerable.Range(0, 100 * 50).Select(i => (0.4 + i / 50.0, i % 30 == 0)).ToList(); string why;
                var p = Film.Part.Of(all, 20, 60, 101, out why); Is(why, null); Is(p.Early, false); Is(p.Seconds, 60.0); Is(p.First <= 20 && p.First > 19.3 && all.Any(x => x.Item2 && x.Item1 == p.First), true);
                p = Film.Part.Of(all, 20, 300, 100.4, out why); Is(p.Early, true); Is(p.Seconds < 80.4 && p.Seconds > 80, true);   // (the game crashed, or the recording was as large as it may be)
                p = Film.Part.Of(all, -3, 300, 100.4, out why); Is(p.Start, 0.4); Is(p.First, 0.4); Is(p.Seconds > 99 && p.Seconds <= 100, true);   // (a flight that crashed: timed from before the film began)
                Is(Film.Part.Of(all, 0.1, 60, 101, out why), null); Is(Film.Part.Of(all, 99.9, 60, 100.4, out why), null); Is(Film.Part.Of(all.Take(1).ToList(), 1, 60, 101, out why), null); Is(why.Contains("not in what was filmed"), true);   // (began too late; nearly nothing; one picture only)
                Is(Film.Part.Of(new List<(double, bool)>(), 1, 60, 101, out why), null);
            });
            step("film: the note beside a run says what the player reads", () =>
            {
                var root = Path.Combine(Path.GetTempPath(), "lab"); var file = Path.Combine(root, "Data", "Videos", Film.Named("nerr 7.2", "whole benchmark", new DateTime(2026, 12, 29, 17, 5, 0)));
                Is(Path.GetFileName(file), "nerr 7.2 - whole benchmark - Dec 29 5.05 PM.mp4"); Is(Film.Named("a/b:c", "x", new DateTime(2026, 1, 2)), "a_b_c - x - Jan 2 12.00 AM.mp4");
                var note = RunVideo.Lines(file, root, 0.52, 116, new List<(double, double)> { (0, 60), (71, 116) }).Concat(new[] { "BUILD=nerr 7.2", "TEST=whole benchmark" }).ToArray(); Is(note[0].Contains(root), false);
                var v = RunVideo.Read(note, root); Is(v.File, file); Is(v.Start, 0.52); Is(string.Join(" ", v.Parts.Select(p => FormattableString.Invariant($"{p.From:0.00}-{p.To:0.00}"))), "0.52-60.52 71.52-116.52");
            });
            step("film: the newest three of each build and test stay, and all of them together stay small enough", () =>
            {
                var t = new DateTime(2026, 12, 1); string Gone(long most, params (string, string, long, int)[] v) => string.Join(" ", Film.TooMany(v.Select(x => (x.Item1, x.Item2, x.Item3, t.AddHours(x.Item4))), most).OrderBy(x => x));
                Is(Gone(100, ("a1", "a", 1, 1), ("a2", "a", 1, 2), ("a3", "a", 1, 3), ("a4", "a", 1, 4), ("b1", "b", 1, 0)), "a1"); Is(Gone(10, ("a", "a", 6, 1), ("b", "b", 6, 2), ("c", "c", 3, 3)), "a"); Is(Gone(10, ("a", "a", 60, 1)), "");
            });
            step("film: a second of one run is the same second of the same part in another run's film", () =>
            {
                var a = new List<double> { 67.02, 30, 44 }; var b = new List<double> { 67, 30.03, 44.02 };
                Is(RunVideo.Same(a, b, 10), (0.0, 10.0)); Is(RunVideo.Same(a, b, 67.015), (0.0, 67.0)); var (from, at) = RunVideo.Same(a, b, 67.02 + 30 + 5).Value; Is(Math.Round(from, 6), 97.03); Is(Math.Round(at, 6), 102.03);
                Is(Math.Round(RunVideo.Same(a, b, 500).Value.At, 6), 141.05); Is(RunVideo.Same(a, new List<double> { 67 }, 10), null);
            });
            step("film: two videos made at once don't take each other's files", () =>
            {
                var beside = Path.Combine(Path.GetTempPath(), "ltl-two-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var one = SideBySide.OwnFolder(beside); File.WriteAllText(Path.Combine(one, "video.mp4"), "x"); var left = Directory.CreateDirectory(Path.Combine(beside, "side-by-side.tmp")).FullName; Directory.SetLastWriteTimeUtc(left, DateTime.UtcNow.AddDays(-2));
                    var two = SideBySide.OwnFolder(beside); Is(one == two, false); Is(File.Exists(Path.Combine(one, "video.mp4")), true); Is(Directory.Exists(left), false);
                }
                finally { Directory.Delete(beside, true); }
            });
            step("film: a video of two builds shows the same seconds of both, and each one's own frames", () =>
            {
                var a = new List<(double, double)> { (0.3, 67.3), (79.8, 109.8) }; var b = new List<(double, double)> { (1, 68.01), (80, 109.99) };
                Is(string.Join(" ", SideBySide.Clips(a, b, false)), "Clip { Part = 0, From = 0, Seconds = 67 } Clip { Part = 1, From = 0, Seconds = 29.983333333333334 }"); var brief = SideBySide.Clips(a, b, true); Is(brief.Count, 2); Is(brief[0], new SideBySide.Clip(0, 26, 15));
                // (20 ms a frame in the first part, 10 ms in the second; the piece begins 2 s into the second)
                var ms = Enumerable.Repeat(20.0, 500).Concat(Enumerable.Repeat(10.0, 1000)).ToArray(); var f = SideBySide.FramesIn(ms, new[] { 10.0, 10.0 }, new SideBySide.Clip(1, 2, 3)); Is(f.All(x => x.Ms == 10), true); Is(Math.Abs(f.Count - 300) <= 1 && f[0].At < 0.011, true);
                Is(Math.Round(SideBySide.FpsAt(f, 2).Value, 3), 100.0); Is(SideBySide.FpsAt(f, 0), null);
                var v = new RunVideo { File = "a.mp4", Start = 1, Parts = a }; foreach (var by in Film.Encoders.Keys) { var w = SideBySide.Words(v, v, brief, "d", by, 5000, "to.mp4"); Is(w[w.IndexOf("-c:v") + 1], Film.Encoders[by].Encoder.Split(' ')[0]); Is(w[w.IndexOf("-ss") + 1], "26.3"); Is(w[^1], "to.mp4"); }
            });
            // (the maker's own site deletes a version as soon as the next one is out: then nobody could film any more)
            step("a tool taken as one certain version comes from where its maker keeps every version", () => { foreach (var t in Tools.Every.Where(t => t.Zip != null)) Is(System.Text.RegularExpressions.Regex.IsMatch(t.Zip, "^https://github\\.com/[^/]+/[^/]+/releases/download/") && t.Sha256?.Length == 64 ? "" : t.Zip, ""); });
            step("film: only the named files are taken out of a download", () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "ltl-only-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    var zip = Path.Combine(dir, "a.zip"); using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create)) foreach (var n in new[] { "x/bin/a.exe", "x/bin/b.exe", "x/LICENSE" }) using (var s = z.CreateEntry(n).Open()) s.WriteByte(1);
                    var to = Path.Combine(dir, "out"); Tools.TakeOnly(zip, to, new[] { "a.exe", "LICENSE" }); Is(string.Join(" ", Directory.GetFiles(to, "*", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)), "LICENSE a.exe");
                    bool refused = false; try { Tools.TakeOnly(zip, Path.Combine(dir, "2"), new[] { "c.exe" }); } catch (InvalidDataException) { refused = true; } Is(refused, true);
                }
                finally { Directory.Delete(dir, true); }
            });
        }
    }
}
