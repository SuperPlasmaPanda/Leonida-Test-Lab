// Checks for the picture test (PictureTest.cs). Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    static class PictureTestChecks
    {
        static void Same(object got, object want, string what) { if (!Equals(got, want)) throw new Exception($"{what}: {got ?? "nothing"}, not {want ?? "nothing"}"); }
        static Dictionary<string, string> Game(string shown, string drawn, params (string, string)[] more) => new[] { ("picture size", shown), ("drawn at", drawn) }.Concat(more).ToDictionary(x => x.Item1, x => x.Item2);

        internal static void Run(Action<string, Action> step)
        {
            step("pictures: every build in 4K with DLAA where it can, in its own names and words", () =>
            {
                SameSettings.Build made(string names, string words, string upscaler = "") => new SameSettings.Build { Prefix = "G_", Names = n => names.Split(' ').Contains(n), Has = w => words.Split(' ').Contains(w), Now = k => k == "G_UPSCALER" ? upscaler : "" };
                string of(SameSettings.Build b, bool dlss) => string.Join(" ", PictureTest.Lines(b, dlss)); var scale = "G_" + SettingName.Scales[0];
                var full = made("G_RESOLUTION G_UPSCALER " + scale, "dlss");
                Same(of(full, true), $"G_RESOLUTION=3840x2160 G_UPSCALER=dlss {scale}=1", "a build with a scale"); Same(of(full, false), $"G_RESOLUTION=3840x2160 G_UPSCALER=off {scale}=1", "a card without DLSS");
                Same(of(made("G_RESOLUTION G_UPSCALER " + scale, "dlss", "dlss-rr"), true), $"G_RESOLUTION=3840x2160 G_UPSCALER=dlss-rr {scale}=1", "a build that comes with Ray Reconstruction");
                Same(of(made("G_RESOLUTION G_UPSCALER", "dlaa"), true), "G_RESOLUTION=3840x2160 G_UPSCALER=dlaa", "a build that only knows the word"); Same(of(made("G_UPSCALER", "dlss"), true), "G_UPSCALER=off", "a build that can only upscale"); Same(of(made("", ""), true), "", "a build with no settings");
                foreach (var l in PictureTest.Queued("zq", "b", "t", "series-x", new string[0]).Skip(1)) if (!QueueCheck.Known.Contains(QueueCheck.Key(l))) throw new Exception("the queue does not know " + l);
            });
            step("pictures: what a picture was drawn with is told", () =>
            {
                string q(Dictionary<string, string> g, string kind, double ratio) => PictureTest.Quality(g, kind, ratio); var none = new Dictionary<string, string>(); var good = Game("3840x2160", "3840x2160");
                Same(q(good, "dlss", 1) , "DLAA, 3840 × 2160", "DLAA"); Same(q(good, "fsr", 1), "FSR at full resolution, no DLAA, 3840 × 2160", "FSR");
                Same(q(Game("3840x2160", "2560x1440"), "dlss", 1), "NOT full resolution: drawn at 2560 × 1440, shown at 3840 × 2160", "upscaled, whatever its log says"); Same(q(none, "dlss", 0.667), "NOT full resolution: drawn at 67% of the size", "by the log alone"); Same(q(none, null, 0), "not known if DLAA was on", "nothing told");
            });
            step("pictures: only what differs is marked, and grain is not", () =>
            {
                var a = Enumerable.Range(0, 64 * 36).Select(i => 0x505050 + i % 3 * 0x010101).ToArray(); var b = (int[])a.Clone(); for (int y = 8; y < 16; y++) for (int x = 16; x < 32; x++) b[y * 64 + x] = 0xC08040; b[0] = 0xFFFFFF;
                var o = PictureTest.Marked(a, b, 64, out var share); Same(share, 128 / 2304.0, "how much is marked"); Same(o[9 * 64 + 20], 0xC08040, "a changed place"); if ((o[0] & 255) > 60 || (o[0] >> 16 & 255) != (o[0] & 255)) throw new Exception("one bright pixel was marked");
                PictureTest.Marked(a, a, 64, out share); Same(share, 0.0, "the same picture"); try { PictureTest.Marked(a, new int[10], 64, out _); } catch (ArgumentException) { return; } throw new Exception("two sizes were compared");
            });
            step("pictures: a picture test is known by its route's name, has two spots or more, and flies that very file", () =>
            {
                foreach (var (route, want) in new[] { (PictureTest.Route, true), ("C:/x/picture-scout-locked.txt", true), ("picture-spots", false), (LockedTest.Benchmark + LockedTest.Suffix, false), ("", false), (null, false) }) Same(PictureTest.Is(route), want, "a picture test: " + route);
                var file = System.IO.Path.Combine("x", PictureTest.Route + ".txt"); Same(LockedTest.FileOf("zq-r1", new[] { "zq-r1", "TRIAL=1" }, file), file, "the file it flies");
                if (System.IO.File.Exists(RouteBench.Route(PictureTest.Route)) && (PictureTest.Spots() < 2 || PictureTest.Minutes() is < 5 or > 20)) throw new Exception($"{PictureTest.Spots()} spots in {PictureTest.Minutes()} minutes");
            });
        }
    }
}
