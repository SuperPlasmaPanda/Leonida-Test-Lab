// What a run did not draw (LeftOut.cs), on the lines builds print: taken from their sources, one of each shape.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    static class LeftOutChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            const string Haze = "0ae87df57872cddb,a9f81cb27f8acf70,731a39171b568298", T = "2026-12-24T17:00:10.000000Z  INFO x::pipeline: ";
            static void Same(string got, string want, string what) { if (got != want) throw new Exception($"{what}: \"{got}\", not \"{want}\""); }
            static string row(string[] asked, string[] log, string name = LeftOut.Name, string[] timed = null, bool kept = true) => LeftOut.Rows(LeftOut.Read(asked, log, timed), kept).FirstOrDefault(r => r.Name == name) is { } x ? x.Got + "|" + x.State : "no row";

            step("left out: by a setting, under any prefix", () =>
            {
                foreach (var (ask, want) in new[] {
                    ("LARP_SKIP_PIPELINES=" + Haze, "Heat haze"), ("VCRR_LEAVE_OUT=456F02B52910AABC,03c01507703d7449", "Depth of field"), ("A_LEAVE_OUT=0123456789abcdef", "Shader 0123456789abcdef"),
                    ("A_SKIP_PIPELINES=0123456789abcde1,0123456789abcde2,0123456789abcde3," + Haze, "Heat haze, 3 shaders we have no name for"),
                    ("A_NO_VIGNETTE=1", "Vignette"), ("A_VIGNETTE=0", "Vignette"), ("A_NO_SCREEN_GRADIENT=1", "Dark screen edges"), ("A_NO_LENS_FLARE=1", "Lens flares"), ("LARP_DISABLE_DOF=1", "Depth of field"), ("NATIV64_VKX_HEAT_HAZE=off", "Heat haze"), ("A_WATER_LIGHT=0", "Light in water"), ("A_MENU_RT=off", "Ray tracing"),
                    ("A_REFLECT_SKIP=1", "Smoothing of reflections"), ("A_CROWD_DENSITY=0.5", "People, 50 % of the game's"), ("A_TRAFFIC_DENSITY=35", "Traffic, 35 % of the game's") })
                    Same(row(new[] { ask }, new[] { "nothing" }), want + " (set, the log doesn't confirm it)|warn", ask);
                // (drawn all the same: only not prepared, set to on, empty, all of the people, another setting's name, or its shader replaced by one written by hand)
                foreach (var ask in new[] { "COROQ_SKIP_SHADERS=" + Haze, "A_NO_VIGNETTE=0", "A_VIGNETTE=1", "A_SKIP_PIPELINES=", "A_CROWD_DENSITY=1", "A_CROWD_DENSITY=100%", "A_HDR_VIGNETTE=0", "A_AMD_LEAVE_OUT=default", "A_SHADER_REPLACE=1", "A_WATER_LIGHT=1", "A_DOF=on" })
                    Same(row(new[] { ask }, new[] { "nothing" }), "Nothing found|info", ask);
                Same(row(new string[0], new string[0], kept: false), "Not in the log|info", "no log");
            });
            step("left out: in a build's own words", () =>
            {
                foreach (var (log, want) in new[] {
                    (T + "pipeline: left out pipeline=[compute 5dc3b25986622949] reason=\"the water's tiled light, left out (DARNER_WATER_LIGHT=0)\"", "Light in water|warn"),
                    (T + "pipeline: left out pipeline=[vertex 1111111111111111, pixel 456f02b52910aabc] reason=\"named in LARP_LEAVE_OUT\"", "Depth of field|warn"),
                    (T + "pipeline: left out pipeline=[mesh 06a8af4c912176a2, pixel 2222222222222222] reason=\"AMD Windows RDNA 3/4 explosion mesh TDR workaround (LARP_AMD_LEAVE_OUT=off keeps it)\"", "Explosions, one shader (because of the card's driver)|info"),
                    (T + "pipeline: left out pipeline=[compute a29ef015ff98409c] reason=\"Intel igc compiler crash workaround\"", "Shader a29ef015ff98409c (because of the card's driver)|info"),
                    (T + "PC renderer: nothing is drawn with 731a39171b568298, cad3ecfdcdcf2a7d", "Heat haze; Breaking glass, one pass (because of the card's driver)|warn"),
                    (T + "PC renderer: the driver's compiler falls over 1111111111111111 with 2222222222222222: nothing is drawn with them", "Shader 1111111111111111, Shader 2222222222222222 (because of the card's driver)|info"),
                    (T + "depth of field: off at the start (the default; BEER_DOF=1 or its row turns it on)", "Depth of field|warn"), (T + "depth of field: disabled at startup (LARP_DOF=0)", "Depth of field|warn"), ("heat haze      off", "Heat haze|warn"),
                    (T + "pipelines: the heat-haze pass (731a39171b568298) is left out (LARP_HEAT_HAZE)", "Heat haze|warn"), (T + "pipelines: the heat-haze pass (731a39171b568298) is drawn (LARP_HEAT_HAZE)", "Nothing found|info"),
                    (T + "screen effects left out of the translations that have them (F1 > Screen effects) asked=Strips { vignette: true, overlay: true, gradient: true, dof: true, heat_haze: false }", "Vignette, Screen overlay, Dark screen edges, Depth of field|warn"),
                    (T + "screen effects left out: the programs that draw them are translated from edited copies effects=depth_of_field heat_haze", "Depth of field, Heat haze|warn"),
                    (T + "screen effects: some are left out (F10, picture); the programs they change are translated without them depth_of_field=true vignette=true heat_haze=false", "Heat haze|warn"),
                    (T + "screen effects left out (F10 depth_of_field / vignette / dark_edges / heat_haze, LARP_DEPTH_OF_FIELD / LARP_VIGNETTE / LARP_DARK_EDGES / LARP_HEAT_HAZE = 0): the programs they change are translated without them depth_of_field=true vignette=false dark_edges=true heat_haze=true", "Vignette|warn"),
                    ("settings       C:\\s\\settings.ini: 3 of 131 options set: motion_blur=off, depth_of_field=off, vignette=on", "Depth of field|warn"), (T + "settings: water_light = off", "Light in water|warn"), (T + "settings: crowd_density = 50%", "People, 50 % of the game's|warn"),
                    // (lines of real runs, 28 Dec 2026: "left out" is said of many things that are no part of the picture)
                    (T + "shader replacement left out on an NVIDIA GPU: projected decals came out on the wrong surfaces; the translation is used (LARP_SHADER_REPLACE_NVIDIA) hash=\"191ecaed66eea3b1\"", "Nothing found|info"),
                    (T + "vehicle repair guard: repeated repairs of a whole vehicle are left out (LARP_VEHICLE_REPAIR_GUARD=0 turns it off)", "Nothing found|info"),
                    (T + "screen effects: hook installed (F10: vignette, film grain, lens flares)", "Nothing found|info"), ("settings       beer.toml: BEER_VIGNETTE=1", "Nothing found|info"),
                    (T + "PC renderer: recorded: 1665 draws, 641 dispatches; left out 2 (2 of them because the engine has no pipeline for them yet) and 0 by their quad mask", "Nothing found|info"),
                    // (not a part of the picture, or only not there yet)
                    (T + "PC renderer: left out, as its pipeline was not there after 2.0 s: 1111111111111111", "Nothing found|info"), (T + "pads: 054C:0CE6 left out (a pad of ours)", "Nothing found|info") })
                    Same(row(new string[0], new[] { log }), want, log);
                Same(row(new string[0], new[] { T + "depth of field: off at the start (the default)", T + "depth of field: toggled live enabled=true" }), "Nothing found|info", "turned on again");
                Same(row(new[] { "A_HEAT_HAZE=off" }, new[] { T + "settings: heat_haze = on" }), "Nothing found|info", "asked off, the build has it on");
                Same(row(new[] { "A_SKIP_PIPELINES=" + Haze }, new[] { T + "settings: heat_haze = default" }), "Heat haze (set, the log doesn't confirm it)|warn", "its shader is left out, whatever the menu has");
                Same(row(new[] { "A_LEAVE_OUT=" + Haze }, new[] { T + "pipeline: left out pipeline=[compute 731a39171b568298] reason=\"named in A_LEAVE_OUT\"" }), "Heat haze|warn", "asked, and confirmed");
            });
            step("left out: the draws a build counted while timed, and never a word of blame", () =>
            {
                string frame(int s, int draws, string missing) => $"2026-12-24T17:00:{s:00}.000000Z  INFO x::host: 60.0 fps, 16.7 ms/frame (5.4 ms preparing), {draws} draws/frame; dropped per frame: {missing} without a host pipeline (0 being made), 0 indirect executions";
                var timed = new[] { "start_utc=2026-12-24T17:00:10.0000000Z", "seconds=30" }; var none = new string[0];
                Same(row(none, new[] { frame(5, 90, "50"), frame(15, 9000, "0"), frame(20, 10391, "0"), frame(25, 11000, "0"), frame(50, 10, "0") }, "Draws a frame", timed), "10,391|info", "draws");
                Same(row(none, new[] { frame(15, 9000, "10"), frame(20, 9000, "20") }, "Draws a frame", timed), "9,000, 15 missing while their shaders were made|info", "missing ones");
                Same(row(none, new[] { frame(15, 9000, "0") }, "Draws a frame"), "no row", "no timed part"); Same(row(none, new[] { "nothing" }, "Draws a frame", timed), "no row", "a log that counts none");
                foreach (var r in LeftOut.Rows(LeftOut.Read(new[] { "A_LEAVE_OUT=" + Haze }, new[] { frame(15, 9000, "10") }, timed), true)) if ((r.Got + r.Tip).ToLowerInvariant() is var t && (t.Contains("cheat") || t.Contains("trick")) || r.State == "bad") throw new Exception(r.Name + " blames the build");
            });
        }
    }
}
