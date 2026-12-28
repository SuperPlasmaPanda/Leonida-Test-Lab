// The videos of runs, without one: which run has a video (video.txt), and the player on made-up videos whose pictures say their own number.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ltl
{
    // A video whose picture number n came at times[n] and is all of the color n. Every 30th is whole by itself, as in a real one.
    sealed class MadeUpVideo : IVideo
    {
        readonly double[] times; int next; public bool Closed;
        public MadeUpVideo(double[] times, int width = 4, int height = 2) { this.times = times; Width = width; Height = height; }
        // Pictures at every tick of a 60th, without each third one: they come unevenly, as in a real recording.
        public static double[] Uneven(double seconds) => Enumerable.Range(0, (int)(seconds * 60)).Where(i => i % 3 != 2).Select(i => i / 60.0).ToArray();
        public static int At(double[] times, double second) => Math.Max(0, Array.FindLastIndex(times, t => t <= second + 0.0005));
        public int Width { get; } public int Height { get; }
        public IVideoPicture Next() => next < times.Length ? new Picture { N = next, At = times[next++] } : null;
        public void Seek(double second) => next = At(times, second) / 30 * 30;
        public void Dispose() => Closed = true;
        sealed class Picture : IVideoPicture { public int N; public double At { get; set; } public void CopyTo(int[] pixels) => Array.Fill(pixels, N); public void Dispose() { } }
    }

    static class VideoChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            step("video: which file and which seconds a run's video.txt names", () =>
            {
                var root = Path.Combine(Path.GetTempPath(), "lab"); RunVideo Read(params string[] l) => RunVideo.Read(l, root);
                string Parts(RunVideo v) => v == null ? "none" : string.Join(" ", v.Parts.Select(p => U.F(p.From, "0.0") + "-" + U.F(p.To, "0.0")));
                void Is(string got, string want) { if (got != want) throw new Exception($"{got}, not {want}"); }
                var v = Read(@"FILE=..\videos\A 1.0 (2) - deck.mp4", "START=2.5", "SECONDS=115", "ZONES=0-60 71-115"); Is(Parts(v), "2.5-62.5 73.5-117.5"); Is(v.File, Path.GetFullPath(Path.Combine(root, "..", "videos", "A 1.0 (2) - deck.mp4")));
                Is(Parts(Read("FILE=a.mp4", "START=1", "SECONDS=20")), "1.0-21.0"); Is(Parts(Read("FILE=a.mp4", "START=1", "SECONDS=65", "ZONES=0-60 71-115")), "1.0-61.0");
                Is(Parts(Read("FILE=a.mp4", "START=1", "SECONDS=80", "ZONES=0-60 71-115")), "1.0-61.0 72.0-81.0");
                foreach (var bad in new[] { new[] { "START=1", "SECONDS=20" }, new[] { "FILE=a.exe", "START=1", "SECONDS=20" }, new[] { "FILE=a.mp4", "START=-1", "SECONDS=20" }, new[] { "FILE=a.mp4", "START=1", "SECONDS=0" }, new[] { "FILE=a.mp4", "START=1" }, new[] { @"FILE=\\pc\share\a.mp4", "START=1", "SECONDS=20" } }) Is(Parts(Read(bad)), "none");
            });
            step("video: two play in step, also paused, slowed down and moved by one picture", () =>
            {
                double[] a = MadeUpVideo.Uneven(20), b = Enumerable.Range(0, 1000).Select(i => i / 50.0).ToArray(); bool held = false; Exception wrong = null; int pictures = 0; var gate = new object(); var opened = new List<MadeUpVideo>();
                var runs = new[] { new RunVideo { File = "a", Parts = { (1, 5), (11, 15) } }, new RunVideo { File = "b", Parts = { (3, 7.5), (9, 13) } } }; VideoPlayer p = null;
                (int, int) Shown() { int x = -1, y = -1; p.Look(0, (px, w, h) => x = px[^1]); p.Look(1, (px, w, h) => y = px[^1]); return (x, y); }
                (int, int) Right(double at) => at < 4 ? (MadeUpVideo.At(a, 1 + at), MadeUpVideo.At(b, 3 + at)) : (MadeUpVideo.At(a, 11 + at - 4), MadeUpVideo.At(b, 9 + at - 4));
                using (p = new VideoPlayer(runs, r => { CoreChecks.Soon(() => p != null); var v = new MadeUpVideo(r.File == "a" ? a : b); lock (gate) opened.Add(v); return v; },
                    () => { try { if (Shown() != Right(p.At)) throw new Exception($"at {p.At}: {Shown()}, not {Right(p.At)}"); } catch (Exception e) { wrong ??= e; } lock (gate) { pictures++; Monitor.PulseAll(gate); } p.Taken(); }, e => wrong ??= e, () => held))
                {
                    // (waited for: what an order leads to)
                    void Until(Func<bool> so, string what) { var t = Stopwatch.StartNew(); lock (gate) while (!so() && wrong == null) { if (t.ElapsedMilliseconds > 5000) throw new Exception($"never {what}: at {p.At}, {Shown()}"); Monitor.Wait(gate, 20); } if (wrong != null) throw wrong; }
                    void Go(double to) { p.Seek(to); Until(() => Shown() == Right(to), "at " + to); }
                    Until(() => pictures > 0, "opened"); if (Math.Abs(p.Length - 8) > 1e-9) throw new Exception("length " + p.Length);
                    Go(2.5); var was = Shown(); var seen = new List<(int, int)> { was };
                    for (int i = 0; i < 12; i++) { var from = Shown(); p.Step(1); Until(() => Shown() != from, "one on"); var now = Shown(); if (now.Item1 - from.Item1 > 1 || now.Item2 - from.Item2 > 1) throw new Exception($"one left out: {from} to {now}"); seen.Add(now); }
                    for (int i = 11; i >= 0; i--) { p.Step(-1); Until(() => Shown() == seen[i], "back at " + seen[i]); }
                    Go(3.999); p.Step(1); Until(() => p.At >= 4, "in the second part"); p.Step(-1); Until(() => p.At < 4, "back in the first part"); Go(0.5);
                    p.Speed(0.5); p.Play(true); var clock = Stopwatch.StartNew(); Until(() => p.At > 0.8, "playing"); if (clock.ElapsedMilliseconds < 400) throw new Exception("too fast: " + clock.ElapsedMilliseconds + " ms"); p.Play(false); Until(() => !p.Playing, "paused");
                    held = true; p.Play(true); Until(() => !p.Playing, "waiting while a test runs"); held = false;
                    p.Speed(1); Go(7.9); p.Play(true); Until(() => !p.Playing && p.At > 7.99, "at its end"); p.Play(true); Until(() => p.At < 1, "from the start again");
                }
                if (!CoreChecks.Soon(() => opened.All(v => v.Closed))) throw new Exception("a video is still open"); if (wrong != null) throw wrong;
            });
            step("video: one that ends before its test does shows its last picture, one that ends before the test begins says so", () =>
            {
                string Opened(double seconds)
                {
                    string said = null; VideoPlayer p = null; var times = MadeUpVideo.Uneven(seconds); int last = -1;
                    using (p = new VideoPlayer(new[] { new RunVideo { File = "a", Parts = { (3, 9) } } }, r => { CoreChecks.Soon(() => p != null); return new MadeUpVideo(times); }, () => { p.Look(0, (px, w, h) => last = px[0]); if (last == times.Length - 1) said ??= "its last picture"; p.Taken(); }, e => said = e is NotSupportedException ? "nothing in it" : e.ToString(), () => false))
                    { p.Seek(5.9); if (!CoreChecks.Soon(() => said != null && (seconds > 3 || said != "its last picture"))) said ??= "nothing happens"; }
                    return said;
                }
                if (Opened(5) is var late && late != "its last picture") throw new Exception("ends early: " + late); if (Opened(0.02) is var none && none != "nothing in it") throw new Exception("one picture: " + none);
            });
        }
    }
}
