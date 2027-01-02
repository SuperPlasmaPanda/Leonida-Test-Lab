// Regression checks for a game timed while it was not the window in front (RunQuality.Focus) and for leaving a launcher's
// background cap out (Runner.BackgroundCapKey). Run by --regression (tests\regression.ps1); no game needed.
using System;
using System.Linq;

namespace Ltl
{
    static class FocusChecks
    {
        // Frame times around `ms` (a little spread, as real frames have).
        static double[] Frames(double ms, int n = 2000) => Enumerable.Range(0, n).Select(i => ms + (i % 7 - 3) * 0.05).ToArray();

        internal static void Run(Action<string, Action> step)
        {
            var asked60 = new[] { "LARP_FRAME_RATE=60", "LARP_FRAME_CAP=60", "ROUTE=virage-downtown-60s" };
            step("focus: in the background and held at 30 fps it was not asked for: refused", () =>
            {
                var why = RunQuality.Focus(60, Frames(33.33), 60, asked60);
                if (why == null || !why.Contains("held at 30 fps")) throw new Exception("why: " + why);
            });
            step("focus: a warm-up at the build's own 30 fps is not told it was held in the background", () =>
            {
                if (RunQuality.Focus(42, Frames(33.33), 60, new[] { "LARP_UPSCALER=dlss" }, ownCaps: true) is string w) throw new Exception(w);
            });
            step("focus: in front all the time: not refused", () =>
            {
                if (RunQuality.Focus(0, Frames(33.33), 60, asked60) is string w) throw new Exception(w);
                if (RunQuality.Focus(2, Frames(33.33), 60, asked60) is string w2) throw new Exception("2 s is a moment: " + w2);
            });
            step("focus: in the background but at its own speed: not refused", () =>
            {
                // (22 to 45 ms spread widely: not held at one rate)
                var free = Enumerable.Range(0, 2000).Select(i => 22.0 + (i % 40) * 0.6).ToArray();
                if (RunQuality.Focus(60, free, 60, asked60) is string w) throw new Exception(w);
            });
            step("focus: held at the cap the test asked for: not refused", () =>
            {
                if (RunQuality.Focus(60, Frames(16.667), 60, asked60) is string w) throw new Exception(w);
                if (RunQuality.Focus(60, Frames(25.0), 0, new[] { "VODKA_FRAME_CAP=40" }) is string w2) throw new Exception("cap 40: " + w2);
            });
            step("focus: held at the screen's refresh (V-sync): not refused", () =>
            {
                if (RunQuality.Focus(60, Frames(1000 / 75.0), 75, new string[0]) is string w) throw new Exception(w);
            });
            step("launcher: a background cap is left out, other settings kept", () =>
            {
                foreach (var k in new[] { "LARP_UNFOCUSED_FPS", "BEER_BACKGROUND_FPS", "VICTORY_UNFOCUSED_FPS", "darner_background_frame_cap" })
                    if (!Runner.BackgroundCapKey(k)) throw new Exception("kept: " + k);
                var caps = string.Join(" ", Runner.BackgroundCaps("BEER_", w => w == "BEER_UNFOCUSED_FPS"));
                if (caps != "BEER_UNFOCUSED_FPS=1000" || Runner.BackgroundCaps("LARP_", w => false).Any() || Runner.BackgroundCaps("LARP_", w => w == "LARP_BACKGROUND_FPS").Single() != "LARP_BACKGROUND_FPS=off") throw new Exception("a build's own background cap: " + caps);
                foreach (var k in new[] { "LARP_FRAME_CAP", "LARP_FRAME_RATE", "LARP_UNFOCUSED", "LARP_RESOLUTION" })
                    if (Runner.BackgroundCapKey(k)) throw new Exception("left out: " + k);
            });
        }
    }
}
