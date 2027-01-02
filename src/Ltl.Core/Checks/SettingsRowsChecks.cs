// The settings check as the only judge: the Analysis window's Summary page shows its verdicts, for a new run from the file kept with
// it, for an old one worked out from its log without touching its files.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class SettingsRowsChecks
    {
        // The lines Beer 0.13.2 prints for a test (from its source), and one of an upscaler's name.
        internal static readonly string[] Beer =
        {
            "settings       C:\\s\\settings.ini: 3 of 131 options set: motion_blur=on, upscaler=dlss; fixed by the environment: resolution=2560x1440 (BEER_RESOLUTION), frame_rate=60 (BEER_FRAME_RATE), motion_blur=off (BEER_MOTION_BLUR), upscaler=dlss-rr (BEER_UPSCALER), upscaler_mode=0.6667 (BEER_UPSCALER_SCALE)",
            "resolution     the title's output size this run: 2560x1440 from BEER_RESOLUTION",
            "frame rate     the title's settings held a cap of 30 frames a second: made 60 (BEER_FRAME_RATE)",
            "settings       the title's first settings apply: ours put in: resolution 2560x1440 (the title's 1920x1080), frame_rate 60 (the title's 30), motion_blur off (the title's on)",
            "2026-12-22T17:07:55.920701Z  INFO beer_gpu::dlss: DLSS: feature made render=1712x960 output=2560x1440 perf_quality=2 preset=\"E\" flags=0x4b ray_reconstruction=true packed_roughness=Some(true)",
            "2026-12-22T17:07:56.920701Z  INFO beer_hle::sdl: host pads: connected: DualSense Wireless Controller slot=0 is_playstation=true",
        };
        internal static readonly string[] BeerAsked = { "BEER_RESOLUTION=2560x1440", "BEER_FRAME_RATE=60", "BEER_MOTION_BLUR=off", "BEER_UPSCALER=dlss-rr", "BEER_UPSCALER_SCALE=0.6667" };
        const string BeerRows = "Resolution|2560×1440|2560×1440|ok Upscaler|dlss-rr, 0.67|DLSS, 0.67 (1712×960)|ok Ray Reconstruction|On|On|ok Frame cap|60 fps|60 fps|ok Frame generation||Not in the log|info Motion blur|off|Off|ok Left out||Nothing found|info Controller||DualSense connected|warn";
        static string Said(SettingsRows.Page p) => string.Join(" ", p.Rows.Select(r => r.Name + "|" + r.Asked + "|" + r.Got + "|" + r.State));

        internal static void Run(Action<string, Action> step)
        {
            static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            static SettingsRows.Page page(string[] asked, params string[] log) => SettingsRows.Of(SettingsCheck.Run(asked, SettingsCheck.Window(log)), asked, log, true, null);
            static string row(string name, string[] asked, params string[] log) { var r = page(asked, log).Rows.FirstOrDefault(x => x.Name == name); return r == null ? "no row" : r.Got + "|" + r.State; }

            step("settings rows: a build's own lines, also far into a long log", () =>
            {
                Must(Said(page(BeerAsked, Beer)) == BeerRows, Said(page(BeerAsked, Beer)));
                var far = Enumerable.Repeat("x", 7000).Concat(Beer).Concat(Enumerable.Repeat("x", 1000)).ToArray(); Must(Said(page(BeerAsked, far)) == BeerRows, "far into the log: " + Said(page(BeerAsked, far)));
            });
            step("settings rows: what the page and the check used to say differently", () =>
            {
                foreach (var (name, ask, log, want) in new[] {
                    ("Frame cap", "A_FRAME_RATE=30", Beer[2], "60 fps|bad"),   // (its line names 30 too: the cap the game had)
                    ("Frame cap", "A_FRAME_RATE=unlimited", "frame rate     the title's settings held a cap of 30 frames a second: made 1000 (A_FRAME_RATE)", "Uncapped|ok"),
                    ("Frame cap", "A_THIN_BOOST_CAP_STREAMING=1", Beer[2], "60 fps|info"),
                    ("Frame cap", "A_FPS_CAP=30", "frame_rate = 60", "60 fps|bad"),
                    ("Frame cap", "A_FRAME_PACING=off", "frame rate     the title's settings hold a cap of 30 frames a second", "30 fps|info"),
                    ("Motion blur", "A_MOTION_BLUR=1", Beer[3], "Off|bad"), ("Motion blur", "A_MOTION_BLUR=off", Beer[0], "Off|ok"),
                    ("Ray Reconstruction", "A_DLSS_RR=off", Beer[4], "On|bad"), ("Ray Reconstruction", "A_UPSCALER=dlss-rr", "dlss   DLSS: preset K; Ray Reconstruction available", "Not in the log|info"),
                    ("Upscaler", "A_UPSCALER=dlss", "dlss           DittoSR not there: no x.dll", "Not in the log|info"), ("Upscaler", "A_UPSCALER=xess", "dlss           XeSS not there: no libxess.dll", "XeSS not available|bad"),
                    ("Upscaler", "A_UPSCALER=xess", Beer[4], "DLSS, 0.67 (1712×960)|bad"), ("Upscaler", "A_UPSCALER=xess", "INFO a::dlss: upscaler: made render=1706x960 output=2560x1440", "DLSS, 0.67|info"),   // (named by its module alone)
                    ("Upscaler", "A_UPSCALER_MODE=quality", "INFO a::dlss: made render=1485x835 output=2560x1440", "DLSS, 0.58|bad"),
                    ("Frame generation", "A_FRAME_GENERATION=off", "dlss   frame generation by DLSS at the start, 1 generated to each frame (2x)", "On, DLSS (2x)|bad"), ("Frame generation", "A_X=1", "INFO FSR frame generation: on, 1 generated to each frame", "On (2x)|warn"),
                    ("Resolution", "A_RESOLUTION=3840x2160", Beer[1], "2560×1440|bad"), ("Resolution", "A_RESOLUTION=2560x1440", "upscaler: FidelityFX context max_render=2560x1440 max_upscale=3840x2160", "3840×2160|info"),
                    ("NVIDIA profile", "A_X=1", "nothing", "no row"), ("DLSS preset", "A_DLSS_PRESET=k", "dlss: started preset=J", "preset J|bad") })
                    Must(row(name, new[] { ask }, log) == want, $"{name}, {ask}, \"{log}\": {row(name, new[] { ask }, log)}, not {want}");
            });
            step("settings rows: a log that names no size: the game's own", () =>
            {
                string rows(string log) => Said(new SettingsRows.Page { Rows = SettingsRows.Of(SettingsCheck.Run(new string[0], new[] { log }), new string[0], new[] { log }, true, null, new Dictionary<string, string> { ["picture size"] = "3840x2160", ["drawn at"] = "2560x1440" }).Rows.Take(2).ToList() });
                Must(rows("nothing") == "Resolution||3840×2160|info Upscaler||0.67 (2560×1440)|info", rows("nothing"));
                Must(rows(Beer[4]) == "Resolution||2560×1440|info Upscaler||DLSS, 0.67 (1712×960)|info", "the log's own come first: " + rows(Beer[4]));
            });
            step("settings rows: no row says anything but the check", () =>
            {
                var rule = new Dictionary<string, string> { ["Resolution"] = "Picture size", ["Frame cap"] = "Frame cap", ["Frame generation"] = "Frame generation", ["Motion blur"] = "Motion blur" };
                foreach (var asked in new[] { BeerAsked, new[] { "BEER_RESOLUTION=1920x1080", "BEER_FRAME_RATE=240", "BEER_MOTION_BLUR=1", "BEER_FRAME_GENERATION=off", "BEER_UPSCALER=fsr" } })
                    foreach (var log in new[] { Beer, new[] { "nothing" }, Beer.Take(2).ToArray(), Beer.Skip(3).ToArray() })
                    {
                        var r = SettingsCheck.Run(asked, log); var p = SettingsRows.Of(r, asked, log, true, null);
                        foreach (var kv in rule) { var ok = r.Items.First(i => i.Name == kv.Value).Ok; var st = p.Rows.First(x => x.Name == kv.Key).State; Must(st == (ok == null ? "info" : ok.Value ? "ok" : "bad"), $"{kv.Key}: {st}, the check says {ok}"); }
                        bool bad = p.Rows.Any(x => x.State == "bad"); Must(bad == (r.Ok == false), $"the page has a wrong setting: {bad}, the check says {r.Ok}");
                    }
            });
            step("which lines of a game's log are shader work", () =>
            {
                string frame(string without, string being) => $"2026-12-24T17:00:01Z  INFO larp_gpu::host: 68.0 fps, 12 of 400 draws dropped per frame: {without} without a host pipeline ({being} being made), 0 indirect executions";
                foreach (var no in new[] { frame("0", "0"), "2026-12-24T17:00:01Z  INFO x: 0 pipelines made, making=0", "2026-12-24T17:00:01Z  INFO x: 0 pipelines not made yet", "2026-12-24T17:00:01Z  INFO x: pipeline cache opened", "", null }) Must(!ShaderLines.Work(no), "taken for shader work: " + no);
                foreach (var yes in new[] { frame("3", "0"), frame("0", "2"), "2026-12-24T17:00:01Z  INFO larp_gpu::pipeline: shader translated in 3 ms", "2026-12-24T17:00:01Z  INFO larp_gpu::pipeline::host: host pipeline 12 in 40 ms", "2026-12-24T17:00:01Z  WARN x: a draw waited for its pipeline", "2026-12-24T17:00:01Z  INFO x: 40 pipelines made" }) Must(ShaderLines.Work(yes), "not taken for shader work: " + yes);
                Must(ShaderLines.Made("2026-12-24T17:00:01Z  INFO larp_gpu::pipeline::host: host pipeline 12 in 40 ms") && !ShaderLines.Made("2026-12-24T17:00:01Z  WARN larp_gpu::pipeline::host: host pipeline 12 failed"), "one made");
            });
            step("timed part: the loading between two places of a flight is not in it", () =>
            {
                var timed = new[] { "start_utc=2026-12-24T17:00:00.0000000Z", "seconds=100", "zones=0.000-30.000 60.000-100.000" }; var part = new TimedPart(timed);
                string at(int s, double slack = 0) => part.At(TimedPart.Moment($"2026-12-24T17:0{s / 60}:{s % 60:00}.500Z INFO x"), slack) is double d ? U.F(d, "0.0") : "-";
                var got = string.Join(" ", at(0), at(29), at(45), at(60), at(99), at(100), at(100, 1)); Must(got == "0.5 29.5 - 30.5 69.5 - 70.5", got);
                Must(TimedPart.Moment("no time here, but a long line") == null && TimedPart.Moment("") == null && !new TimedPart(null).Has(DateTime.UtcNow), "a moment out of nothing");
                string Hitch(int s) => $"2026-12-24T17:0{s / 60}:{s % 60:00}.000000Z  WARN beer: hitch: 80 ms"; var log = new[] { Hitch(10), Hitch(40), Hitch(50), Hitch(70), "2026-12-24T17:00:45.000000Z  INFO beer: shader translated", Hitch(130) };
                var p = SettingsRows.Of(SettingsCheck.Run(BeerAsked, log), BeerAsked, log, true, timed); Must(p.Hitches == 2 && p.Shaders == 0, $"{p.Hitches} hitches and {p.Shaders} shader lines counted");
            });
            step("settings rows: a new run's page comes from its file, an old run's is worked out and its files stay as they are", () =>
            {
                var label = "selftest-rows-" + Guid.NewGuid().ToString("N"); var dir = Lab.R(label + "-dir"); var file = Path.Combine(dir, "settings-check.json"); Directory.CreateDirectory(dir);
                try
                {
                    File.WriteAllLines(Lab.R(label + "-switches.txt"), BeerAsked); File.WriteAllLines(Lab.R(label + "-timed.txt"), new[] { "start_utc=2026-12-22T17:07:50.0000000Z", "seconds=30" });
                    File.WriteAllLines(Path.Combine(dir, "game-log.txt"), Beer.Concat(new[] { "2026-12-22T17:08:00.000000Z  WARN beer: hitch: 80 ms", "2026-12-22T17:09:00.000000Z  WARN beer: hitch: 80 ms" }));
                    // (from before the check, and from a version whose rows were others)
                    foreach (var old in new[] { null, "{\"ok\":false,\"why\":\"old\",\"items\":[]}", "{\"ok\":false,\"page\":{\"version\":0,\"rows\":[]}}" })
                    {
                        if (old != null) File.WriteAllText(file, old);
                        Must(SettingsRows.Ready(dir, label) == null, "an old run's page was taken from its file"); var p = SettingsRows.Load(dir, label);
                        Must(Said(p) == BeerRows && p.Hitches == 1 && p.Shaders == 0, $"{p.Hitches} {p.Shaders} {Said(p)}");
                        Must(ReferenceEquals(SettingsRows.Ready(dir, label), p) && ReferenceEquals(SettingsRows.Load(dir, label), p), "worked out twice");
                        Must(old == null ? !File.Exists(file) : File.ReadAllText(file) == old, "the old run's file was written");
                    }
                    SettingsCheck.Save(dir, SettingsCheck.AsGiven(BeerAsked, null, null), Path.Combine(dir, "game-log.txt"), label);
                    File.Delete(Path.Combine(dir, "game-log.txt"));   // (cleaned up since: the page needs only the file)
                    var kept = SettingsRows.Ready(dir, label); Must(kept != null && Said(kept) == BeerRows && kept.Hitches == 1 && kept.Rows[0].Tip != null, "the new run's page is not in its file");
                    File.Delete(file); var none = SettingsRows.Load(dir, label); Must(none.Hitches == -1 && none.Shaders == -1 && none.Rows.All(r => r.State == "info" && r.Got == "Not in the log"), "no log at all: " + Said(none));
                }
                finally { foreach (var f in new[] { "-switches.txt", "-timed.txt" }) File.Delete(Lab.R(label + f)); Directory.Delete(dir, true); }
            });
        }
    }
}
