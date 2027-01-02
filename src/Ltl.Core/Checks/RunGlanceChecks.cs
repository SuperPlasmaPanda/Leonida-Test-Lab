// A run at a glance (RunGlance.cs): how steady it was in words, its fps over time, the facts beside it and which pictures are its own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class RunGlanceChecks
    {
        static void Is(object got, object want, string what) { if (!Equals(got, want)) throw new Exception($"{what}: {got ?? "nothing"}, not {want ?? "nothing"}"); }

        internal static void Run(Action<string, Action> step)
        {
            step("run at a glance: its fps by half seconds, and slow frames in a row are one stutter", () =>
            {
                var ms = Enumerable.Repeat(20.0, 500).ToArray(); ms[200] = 60; ms[201] = 90; ms[400] = 70; var g = new RunGlance(); g.Time(ms);
                Is(g.Stutters.Count, 2, "stutters"); Is(g.Stutters.Count, Frames.Hitches(Frames.Slow(ms)), "stutters as every other page counts them"); Is(g.Stutters[0].Ms, 90.0, "the longest frame of the first");
                Is(Math.Round(g.Seconds, 2), 10.16, "seconds"); Is(Math.Round(g.Line[0].Fps, 1), 50.0, "fps of the first half second"); if (g.Line.Count < 18 || g.Line.Min(p => p.Fps) >= 50) throw new Exception("the line: " + string.Join(" ", g.Line.Select(p => p.Fps)));
            });
            step("run at a glance: a benchmark's parts, each with its own fps, and a picture of the first, the middle and the last", () =>
            {
                var ms = Enumerable.Repeat(20.0, 100).Concat(Enumerable.Repeat(10.0, 100)).ToArray(); var g = new RunGlance(); g.Time(ms, Json.Parse("[{\"name\":\"downtown\",\"frames\":100,\"fps_median\":50},{\"name\":\"night\",\"frames\":100,\"fps_median\":100}]") as IList<object>);
                Is(string.Join(" / ", g.Parts.Select(p => FormattableString.Invariant($"{p.Name} {p.From:0.0}-{p.To:0.0} {p.Fps:0}"))), "City 0.0-2.0 50 / Night 2.0-3.0 100", "its parts"); g = new RunGlance(); g.Time(ms); Is(g.Parts.Count, 0, "one place only");
                var dir = Path.Combine(Lab.Data, "selftest-glance-parts"); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir);
                try
                {
                    foreach (var at in Enumerable.Range(4, 18)) File.WriteAllText(Path.Combine(dir, $"screenshot-at-{at * 15}s.jpg"), "");
                    var got = RunGlance.TimedPictures(dir, new[] { "seconds=200", "from_s=60", "zones=0.000-60.000 75.000-105.000 120.000-160.000 170.000-200.000" }); Is(string.Join(" ", got.Select(Path.GetFileName)), "screenshot-at-90s.jpg screenshot-at-195s.jpg screenshot-at-240s.jpg", "its pictures");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("run at a glance: how steady it was, in words", () =>
            {
                string W(double seconds, params double[] ms) => RunGlance.InWords(ms.Select(m => (1.0, m)).ToList(), seconds);
                Is(W(44), "Steady: no stutters in 44 seconds.", "none"); Is(W(44, 58, 50, 51, 52), "Mostly steady: 4 short stutters in 44 seconds.", "a few short ones"); Is(W(44, 60), "Mostly steady: 1 short stutter in 44 seconds.", "one");
                Is(W(44, 200, 60), "A bit uneven: 2 stutters in 44 seconds, the longest 0.2 s.", "a long one"); Is(W(44, 700), "Not steady: 1 stutter in 44 seconds, the longest 0.7 s.", "a very long one"); Is(W(20, Enumerable.Repeat(60.0, 12).ToArray()), "Not steady: 12 short stutters in 20 seconds.", "many");
            });
            step("run at a glance: only what the run left behind is told", () =>
            {
                var dir = Path.Combine(Lab.Data, "selftest-glance"); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir);
                try
                {
                    string Said(RunGlance g) => string.Join(" / ", g.Facts.Select(f => f.Name + ": " + f.Says + (f.Wrong ? " !" : "")));
                    var g = new RunGlance(); g.Held(null); g.Memory(dir, null); g.Settings(null); Is(Said(g), "", "a run with nothing"); Is(RunGlance.TimedPictures(dir, new string[0]).Count, 0, "its pictures");
                    File.WriteAllText(Path.Combine(dir, "gpu.csv"), "timestamp, memory.used [MiB], memory.total [MiB]\n1, 9000, 16303\n2, 9626, 16303\n"); File.WriteAllText(Path.Combine(dir, "pc-activity.csv"), "time_s,ram_free_mb\n1,13000\n2,12800\n");
                    g.Held("GPU"); g.Memory(dir, Json.Parse("{\"ram_gb\":32}")); Is(Said(g), "What limits the fps: The graphics card / Graphics memory used: 9.4 of 16 GB / RAM used: 19.5 of 32 GB", "memory");
                    SettingsRows.Row R(string name, string got, string state = "ok") => new SettingsRows.Row { Name = name, Got = got, State = state }; SettingsRows.Page P(params SettingsRows.Row[] rows) => new SettingsRows.Page { Rows = rows.ToList() };
                    g = new RunGlance(); g.Settings(P(R("Resolution", "3840×2160"), R("Upscaler", "DLSS, 0.50 (1920×1088)"), R("Ray Reconstruction", "Off"), R("Frame cap", "Uncapped"), R("Frame generation", "Off"), R("Motion blur", "Off"), R("Controller", "None")));
                    Is(Said(g), "Resolution: 3840×2160 / Drawn at: 1920×1088, enlarged by DLSS / Turned off: Frame cap, frame generation, motion blur", "settings");
                    g = new RunGlance(); g.Settings(P(R("Resolution", "3840×2160", "info"), R("Upscaler", "0.67 (2560×1440)", "info"))); Is(Said(g), "Resolution: 3840×2160 / Drawn at: 2560×1440", "sizes only the game held");
                    g = new RunGlance(); g.Settings(P(R("Resolution", SettingsRows.Silent, "info"), R("Upscaler", "FSR", "info"), R("Frame cap", "60 fps", "bad"), R("Motion blur", "On", "bad"))); Is(Said(g), "Upscaler: FSR / Frame cap: 60 fps ! / Motion blur: On !", "what did not take");
                    foreach (var at in new[] { "60", "105", "150", "165", "180", "195" }) File.WriteAllText(Path.Combine(dir, $"screenshot-at-{at}s.jpg"), ""); File.WriteAllText(Path.Combine(dir, "screenshot-end.jpg"), "");
                    string Pics(params string[] timed) => string.Join(" ", RunGlance.TimedPictures(dir, timed).Select(f => Path.GetFileNameWithoutExtension(f).Substring(11)));
                    Is(Pics("seconds=44", "from_s=146"), "at-150s at-165s at-180s", "of the timed seconds"); Is(Pics("seconds=20", "from_s=146"), "at-150s", "only two in time"); Is(Pics(), "end", "not told when it was timed");
                    string Each(params string[] timed) => string.Join(" ", RunGlance.PictureOfEachPart(dir, timed).Select(f => f == null ? "none" : Path.GetFileNameWithoutExtension(f).Substring(11)));
                    Is(Each("seconds=60", "from_s=146", "zones=0-21 21-30 30-60"), "at-150s none at-195s", "one of each part"); Is(Each("seconds=44", "from_s=146"), "", "a test of one part");
                }
                finally { Directory.Delete(dir, true); }
            });
        }
    }
}
