// The Lab's start-up self-test: a few quick checks of its own pure parts (no game, no files but its result), run in the
// background each time the window opens. The result is Results\Internal\startup-check.txt; a bug report carries it.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    static class StartupCheck
    {
        static string File0 => Lab.R("startup-check.txt");
        public static readonly List<KeyValuePair<string, Action>> Checks = new List<KeyValuePair<string, Action>>
        {
            new KeyValuePair<string, Action>("settings check", () =>
            {
                var log = new[] { "INFO dlss: upscaler: made render=1485x835 output=2560x1440 ray_reconstruction=true" };
                var r = SettingsCheck.Run(new[] { "VICTORY_UPSCALER=dlss-rr", "VICTORY_UPSCALER_MODE=quality" }, log);
                if (r.Ok != false || r.Items.First(i => i.Name == "Upscaler mode").Ok != false || r.Items.First(i => i.Name == "Upscaler / RR").Ok != true) throw new Exception("a Balanced log passed as Quality: " + r.Why);
            }),
            new KeyValuePair<string, Action>("upscaler modes", () => { if (Upscale.RatioOf("balanced") != 0.58 || Upscale.ModeOf(0.667) != "quality" || Upscale.RatioOf("dlss") != 0) throw new Exception("mode table"); }),
            new KeyValuePair<string, Action>("pc state changes", () => { var c = PcState.Changes(new Dictionary<string, object> { ["gpu_driver"] = "1" }, new Dictionary<string, object> { ["gpu_driver"] = "2" }); if (c.Count != 1) throw new Exception("driver change missed"); }),
            new KeyValuePair<string, Action>("crash cause", () => { if (!(Crash.Cause("exception: 0xc0000005 in larp.exe (12:00:00)") ?? "").Contains("access violation")) throw new Exception("access violation not named"); }),
        };
        // Runs every check; writes and returns "ok 4/4" or the failures. Never throws.
        public static string Run()
        {
            var bad = new List<string>();
            foreach (var c in Checks) try { c.Value(); } catch (Exception e) { bad.Add(c.Key + ": " + e.Message); }
            var line = bad.Count == 0 ? $"ok {Checks.Count}/{Checks.Count}" : $"FAILED {bad.Count}/{Checks.Count}: " + string.Join("; ", bad);
            try { U.Write(File0, $"{DateTime.Now:s} {Report.Version} {line}\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return line;
        }
        public static string Last() => U.First(File0);
    }
}
