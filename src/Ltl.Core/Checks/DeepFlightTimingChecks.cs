using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class DeepFlightTimingChecks
    {
        // A picture of one grey each, by place.
        sealed class Drawn : IPicture
        {
            readonly Func<int, int, int> grey;
            public Drawn(int w, int h, Func<int, int, int> grey) { Width = w; Height = h; this.grey = grey; }
            public int Width { get; }
            public int Height { get; }
            public Color Pixel(int x, int y) { int g = grey(x, y); return Color.FromArgb(g, g, g); }
            public IPicture Small(int w, int h, Shrink how, double cropTop) => throw new NotSupportedException();
            public byte[] Jpeg() => throw new NotSupportedException();
            public void Dispose() { }
        }

        internal static void Run(Action<string, Action> step)
        {
            step("flight: the last frame is read from the file as PresentMon writes it on Windows (UTF-16)", () =>
            {
                var path = Path.Combine(Path.GetTempPath(), "ltl-deepflight-" + Guid.NewGuid().ToString("N") + ".csv");
                try
                {
                    // (a header of an odd number of characters, and more than is read from the end)
                    foreach (var enc in new Encoding[] { Encoding.Unicode, new UTF8Encoding(false) })
                        foreach (int rows in new[] { 3, 5000 })
                        {
                            File.WriteAllText(path, "Application,TimeInQPC,CPUStartQPC,MsBetweenPresents\r\n" + string.Concat(Enumerable.Range(1, rows).Select(i => $"game.exe,{i + 7},{i},20\r\n")) + "game.ex", enc);
                            long got = FlightTrim.LastQpc(path); if (got != rows) throw new Exception($"{enc.WebName}, {rows} frames: read {got}");
                        }
                }
                finally { File.Delete(path); }
            });
            step("overlay: the best earlier run of a test is found by its repeats' numbers", () =>
            {
                var sum = Lab.R("summary.csv"); var was = File.Exists(sum) ? File.ReadAllBytes(sum) : null;
                try
                {
                    U.Write(sum, "label,when,world_rows,fps\r\nx-warm,,,90\r\nx-r1,,,40.5\r\nx-r2,,,42\r\nx-r3,,,99\r\nx-dlss-r1,,,80\r\ny-a,,,30\r\n");
                    double best = OverlayMath.BestEarlier("x-r3"); if (best != 42) throw new Exception("x-r3: " + best);
                    best = OverlayMath.BestEarlier("y-b"); if (best != 30) throw new Exception("y-b: " + best);
                    best = OverlayMath.BestEarlier("x-dlss-r1"); if (!double.IsNaN(best)) throw new Exception("another test's run: " + best);
                }
                finally { if (was != null) File.WriteAllBytes(sum, was); else File.Delete(sum); }
            });
            step("hook: only the timed seconds are averaged, and only their stutters listed", () =>
            {
                HookSnapshot At(float ms, int frames, params int[] said)
                {
                    var s = new HookSnapshot { PeriodMs = 250, Presents = frames, GameFrames = frames }; s.Entries.Add(new HookEntry { Name = "phase 22: cascade shadows", A = ms, B = 1, C = ms, Kind = HookReader.Phase });
                    foreach (var t in said) s.Messages.Add(new KeyValuePair<ulong, string>((ulong)t, "stutter")); return s;
                }
                // a reading every quarter of a second, on a clock of 1000 a second; loading, two of the flight, one that begins in it and ends after
                var read = new[] { At(0.1f, 500, 1), At(0.1f, 500, 1, 2), At(4, 10, 1, 2, 3), At(6, 10, 1, 2, 3), At(0.1f, 500, 1, 2, 3, 4) };
                var timed = HookRecord.Timed(read, new long[] { 1250, 1500, 2300, 2550, 2800 }, 1000, new List<Tuple<long, long>> { Tuple.Create(2000L, 2700L) }, 1000);
                var sum = HookRecord.Summarize(read, timed);
                if (Math.Abs(sum.Phases.Single().Ms - 5) > 1e-6 || sum.GameFrames != 20) throw new Exception($"{sum.Phases.Single().Ms} ms over {sum.GameFrames} frames");
                if (string.Join(" ", sum.Events.Select(e => e.Key.ToString(U.Inv))) != "0.003") throw new Exception("stutters: " + string.Join(" ", sum.Events.Select(e => e.Key.ToString(U.Inv))));
                // no flight: every reading counts, and what was said before the first one does not
                timed = HookRecord.Timed(read, new long[] { 1250, 1500, 2300, 2550, 2800 }, 1000, new List<Tuple<long, long>> { Tuple.Create(100L, 200L) }, 1000); sum = HookRecord.Summarize(read, timed);
                if (sum.GameFrames != 1520 || sum.Events.Count != 3) throw new Exception($"{sum.GameFrames} frames, {sum.Events.Count} stutters");
            });
            step("camera flight by a Lua script: black pictures are never timed", () =>
            {
                var lua = ScriptFlight.Script(new[] { "zone a 60", "p 0 1 2 3 0 0", "p 60 2 2 3 0 0" });
                if (lua.Contains("t < 10 and") || !lua.Contains("went black again and again")) throw new Exception("a black picture after the first seconds is timed");
            });
            step("screenshots: a dark picture is not all black bars", () =>
            {
                var whole = new Rectangle(0, 0, 1000, 600);
                if (ShotCrop.GameIn(new Drawn(1000, 600, (x, y) => 0), Rectangle.Empty) != whole) throw new Exception("a black loading screen was cut");
                var got = ShotCrop.GameIn(new Drawn(1000, 600, (x, y) => x >= 100 && x < 900 ? 120 : 0), Rectangle.Empty);
                if (got != new Rectangle(100, 0, 800, 600)) throw new Exception("bars: " + got);
            });
        }
    }
}
