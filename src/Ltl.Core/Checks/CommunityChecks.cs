// Regression checks for the community board (Community.cs): only fair, uncapped runs are shared, an upload holds only
// what the design lists, and the board shows the middle PC. Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class CommunityChecks
    {
        static Dictionary<string, object> D(params object[] kv) { var d = new Dictionary<string, object>(); for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1]; return d; }
        static Dictionary<string, object> RunOf(double fps, bool counted = true, string cap = null, string route = "") => D(
            "counted", counted, "route", route, "build", "vodka-0.8.1", "benchmark_build", "vodka-0.8.1", "exe", "",
            "frames", D("fps_median", fps, "fps_average", fps - 0.3, "fps_1pct_low", fps * 0.7, "fps_01pct_low", fps * 0.5, "stutters", 3.0, "frametime_p99_ms", 1000 / (fps * 0.7), "seconds", 44.0, "cpu_busy_ms_median", 18.0, "gpu_busy_ms_median", 24.0),
            "extra_settings", (cap == null ? new List<object>() : new List<object> { "LARP_FRAME_RATE=" + cap }),
            "pc", D("gpu", "NVIDIA GeForce RTX 5070 Ti", "gpu_vram_gb", 16.0, "cpu", "AMD Ryzen 7 7800X3D", "ram_gb", 32.0, "gpu_driver", "617.14", "windows", "Windows 11 Pro 26100", "display", "2560x1440 at 144 Hz", "motherboard", "SECRET-BOARD"),
            "gpu_card", D("name", "NVIDIA GeForce RTX 5070 Ti"), "launcher", @"E:\Games\GTA 6\x.exe");
        static Dictionary<string, object> Check(bool? capOk = true, string mode = "quality", string kind = null) => D(
            "upscaler", mode == null ? null : D("mode", mode, "ratio", 0.667, "ray_reconstruction", kind == null, "output_width", 2560.0, "output_height", 1440.0, "kind", kind),
            "items", new List<object> { D("name", "Frame cap", "ok", capOk), D("name", "Motion blur", "ok", true) });
        static double[] Spread(double fps) { var r = new Random(1); return Enumerable.Range(0, 1000).Select(i => 1000 / fps * (0.8 + 0.4 * r.NextDouble())).ToArray(); }

        internal static void Run(Action<string, Action> step)
        {
            step("caps: 1000 and up, off, unlimited and 0 all read Uncapped; a lower cap keeps its number", () =>
            {
                foreach (var v in new[] { "1000", "1200", "unlimited", "Off", "0", "none" }) if (Community.Shown("LARP_FRAME_RATE", v) != "Uncapped") throw new Exception(v + " is shown as " + Community.Shown("LARP_FRAME_RATE", v));
                foreach (var v in new[] { "60", "999", "30", "" }) if (Community.Shown("BEER_FRAME_RATE", v) != v) throw new Exception("a cap of " + v + " is shown as " + Community.Shown("BEER_FRAME_RATE", v));
                if (Community.Shown("LARP_UPSCALER_SCALE", "0") != "0" || Community.Shown("LARP_FRAME_RATE_SMOOTH", "off") != "off") throw new Exception("a setting that is no cap was reworded");
                foreach (var k in new[] { "FRAME_RATE", "X_FRAME_CAP", "VODKA_FPS_LIMIT", "A_FPS_CAP", "B_MAX_FPS" }) if (!Community.CapName(k)) throw new Exception(k + " is not seen as a cap");
            });
            step("community: a fair uncapped run may be shared", () =>
            {
                var why = Community.Why(RunOf(41.2), Check(), Spread(41.2), 144); if (why != null) throw new Exception("refused: " + why);
            });
            step("community: a run on an AMD or Intel card is never called DLSS", () =>
            {
                object on(string maker, string kind, out string why) { var r = RunOf(30.5); r["gpu_card"] = D("name", "a card", "maker", maker); why = Community.Why(r, Check(kind: kind), Spread(30.5), 144); return Community.Make(r, Check(kind: kind), "0123456789abcdef", "save")["upscaler"]; }
                foreach (var maker in new[] { "amd", "intel" })
                {
                    var none = on(maker, null, out var why); if (none as string == "dlss" || why == null) throw new Exception($"{maker}, a log that names no upscaler: sent as {none}, {why}");
                    if (on(maker, "fsr", out why) as string != "fsr" || why != null) throw new Exception($"{maker} with FSR: {why}");
                }
                if (on("nvidia", null, out var nv) as string != "dlss" || nv != null) throw new Exception("NVIDIA changed: " + nv);
            });
            step("community: a PC with two cards sends the memory and driver of the card the game drew on", () =>
            {
                object[] of(params object[] card) { var r = RunOf(30.5); r["gpu_card"] = D(card); var m = Community.Make(r, Check(kind: "fsr"), "0123456789abcdef", "save"); return new[] { m["gpu"], m["gpu_vram_gb"], m["driver"] }; }
                var two = string.Join(" | ", of("name", "AMD Radeon RX 6800 XT", "maker", "amd", "driver", "25.9.1", "driver_windows", "32.0.21013.1000", "vram_mb", "12272"));
                if (two != "AMD Radeon RX 6800 XT | 12 | 32.0.21013.1000") throw new Exception("sent: " + two);
                var one = string.Join(" | ", of("name", "NVIDIA GeForce RTX 5070 Ti", "maker", "nvidia", "driver", "617.14", "driver_windows", "32.0.16.1714", "vram_mb", "16303"));
                if (one != "NVIDIA GeForce RTX 5070 Ti | 16 | 617.14") throw new Exception("one card changed: " + one);
            });
            step("throttling: a card that tells no reason is not said to be free of it", () =>
            {
                Analysis.HeldBack(new[] { "[N/A]", "[N/A]" }, out var say); if (say != "") throw new Exception("claimed:" + say);
                Analysis.HeldBack(new[] { "0x0000000000000000", "[N/A]" }, out say); if (!say.Contains("not held back")) throw new Exception("not said: " + say);
                var why = Analysis.HeldBack(new[] { "0x0000000000000004", "0x0000000000000000", "[N/A]", "[N/A]" }, out say); if (why.Count != 1 || !say.Contains("50%")) throw new Exception("share of the readings: " + say);
            });
            step("community: unfair runs are not shared", () =>
            {
                var build = Path.Combine(Lab.Builds, "own-lines-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(build);
                try
                {
                    // (a value longer than the board takes is refused as a change, not as a line of the build's own launcher: Visix, 28 Dec 2026)
                    var lights = "GAME_LIGHTS=" + new string('a', 300); var own = RunOf(41.2); own["exe"] = Path.Combine(build, "game.exe"); own["extra_settings"] = new List<object> { lights };
                    if (Community.Why(own, Check(), Spread(41.2), 144)?.Contains("GAME_LIGHTS") != true) throw new Exception("a long change passed");
                    File.WriteAllText(Path.Combine(build, "launcher-defaults.txt"), lights);
                    if (Community.Why(own, Check(), Spread(41.2), 144) is string no) throw new Exception("the launcher's own long line was refused: " + no);
                }
                finally { Directory.Delete(build, true); }
                if (Community.Why(RunOf(41.2, counted: false), Check(), Spread(41.2), 144) == null) throw new Exception("an uncounted run (rejected, warm-up or frame generation) was shared");
                var shortRun = RunOf(41.2); ((Dictionary<string, object>)shortRun["frames"])["seconds"] = 15.0;
                if (Community.Why(shortRun, Check(), Spread(41.2), 144) == null) throw new Exception("a 15 s run was shared (the relay refuses under 20 s)");
                if (Community.Why(RunOf(41.2), Check(capOk: false), Spread(41.2), 144) == null) throw new Exception("a run whose setting didn't apply was shared");
                if (Community.Why(RunOf(41.2), Check(mode: null), Spread(41.2), 144) == null) throw new Exception("a run with no DLSS mode in the log was shared");
                if (Community.Why(RunOf(59.8, cap: "60"), Check(), Spread(59.8), 144) == null) throw new Exception("a run held by its 60 cap was shared");
                if (Community.Why(RunOf(41.2, cap: "60"), Check(), Spread(41.2), 144) != null) throw new Exception("a run well under its cap was refused");
            });
            step("community: what keeps a test off the board is said before it is run", () =>
            {
                string of(params string[] more) => Runner.CheckBenchmark(new[] { "zq-r1", "REPO=Zq-1.2.0", "COMMUNITY=1" }.Concat(more)).Board;
                if (of() != null || of("TIMED=20") != null || of("ROUTE=" + LockedTest.Flight) != null) throw new Exception("a test for the board was refused before it ran: " + of());
                foreach (var (line, says) in new[] { ("ARGS=--console series-s", "Series S"), ("TIMED=15", "20 s or more"), ("ROUTE=four-places", "another camera flight") }) if (of(line)?.Contains(says) != true) throw new Exception(line + " was not told: " + of(line));
                if (Community.NotOnBoard(false, "", 44, "")?.Contains("no version") != true) throw new Exception("a build without a version was not told");
                if (Runner.CheckBenchmark(new[] { "zq-r1", "REPO=Zq-1.2.0", "TIMED=15" }).Board != null) throw new Exception("said for a test that is no Community test");
            });
            step("community: a flight timed before 3.0.1 (through a black screen) is not shared, and is on a leaderboard of its own", () =>
            {
                var flight = new Measurement { Trigger = "fixed:0", Seconds = 60, RouteHash = "r", ScriptHash = "" };
                var now = RunOf(41.2, route: LockedTest.Flight); now["measurement"] = D("key", flight.Key);
                var why = Community.Why(now, Check(), Spread(41.2), 144); if (why != null) throw new Exception("a flight timed now was refused: " + why);
                now["locked_try"] = true; if (Community.Why(now, null, null, 60)?.Contains("LOCKED=1") != true) throw new Exception("a try of the locked test may be shared"); now.Remove("locked_try");
                var before = RunOf(41.2, route: LockedTest.Flight); before["measurement"] = D("key", "v1/fixed:0/60/r//0");
                if (Community.Why(before, Check(), Spread(41.2), 144) == null) throw new Exception("a flight of the old timing was shared");
                now["route"] = "four-places"; if (Community.Why(now, Check(), Spread(41.2), 144)?.Contains("Four places") != true) throw new Exception("another flight was shared as the board's");
                if (flight.Key == "v1/fixed:0/60/r//0") throw new Exception("old and new flights are one kind of test");
                var spin = new Measurement { Trigger = "deck", Seconds = 44, RouteHash = "", ScriptHash = "" };
                if (spin.Key != "v1/deck/44///0") throw new Exception("a deck spin's kind changed: " + spin.Key);
            });
            step("community: the picture size is the game's, never the monitor's", () =>
            {
                var noLog = D("upscaler", D("mode", "quality", "ratio", 0.667, "ray_reconstruction", true), "items", new List<object>());
                var r = RunOf(41.2); if (Community.Why(r, noLog, Spread(41.2), 144) == null) throw new Exception("a run with no size in the log or its settings was shared (the monitor's size is not the game's)");
                ((List<object>)r["extra_settings"]).Add("LARP_RESOLUTION=2560x1440");
                if (Community.Why(r, noLog, Spread(41.2), 144) == null) throw new Exception("a size the run only asked for was taken as proof");
                if (Community.Size(r, noLog) != null) throw new Exception("the size the run asked for was used for a log that shows none");
                var r2 = RunOf(41.2); ((List<object>)r2["extra_settings"]).Add("LARP_RESOLUTION=1920x1080");
                if (Community.Why(r2, Check(), Spread(41.2), 144) == null) throw new Exception("a log size unlike the size the run set was shared");
            });
            step("community: a build that ignores its switches (CNF 1.0.9) is refused, and labels come from the game's log", () =>
            {
                // asked: 1440p, DLSS Quality + RR; the game's log: Performance (half size inside, 1280x720), no RR
                var r = RunOf(30.5); foreach (var l in new[] { "LARP_RESOLUTION=2560x1440", "LARP_UPSCALER=dlss", "LARP_RR=on", "UPSCALER_SCALE=0.6667" }) ((List<object>)r["extra_settings"]).Add(l);
                var log = D("mode", "performance", "ratio", 0.5, "ray_reconstruction", false, "output_width", 2560.0, "output_height", 1440.0, "render_width", 1280.0, "render_height", 720.0);
                var check = D("upscaler", log, "items", new List<object> { D("name", "Upscaler / RR", "ok", false), D("name", "Picture size", "ok", false), D("name", "Upscaler mode", "ok", false) });
                var why = Community.Why(r, check, Spread(30.5), 144);
                if (why == null || !why.Contains("didn't apply")) throw new Exception("a run whose settings didn't apply was shared: " + why);
                // even with no verdicts in the check, what goes up is what the game did, never what was asked
                var up = Community.Make(r, D("upscaler", log, "items", new List<object>()), "0123456789abcdef", "save");
                if ((string)up["dlss_mode"] != "performance" || (bool)up["rr"]) throw new Exception($"labels from the queue, not the game: {up["dlss_mode"]} rr={up["rr"]}");
                if (Community.Why(r, D("upscaler", null, "items", new List<object>()), Spread(30.5), 144) == null) throw new Exception("a run whose log shows no upscaler was shared on what it asked for");
            });
            step("community: a run recorded with a capture tool is not shared", () =>
            {
                foreach (var (set, shared) in new[] { ("", true), ("Linux", true), ("WPR (CPU)", false), ("Linux + Recorder", false), ("RGP", false) })
                { var r = RunOf(41.2); r["tool_set"] = set; var why = Community.Why(r, Check(), Spread(41.2), 144); if ((why == null) != shared) throw new Exception($"\"{set}\": {why ?? "shared"}"); }
            });
            step("community: a run with the Lab's card timer in it is not shared", () =>
            {
                var r = RunOf(41.2); r["tools"] = D("card-timer", "on (the Lab's timer in the game)");
                var why = Community.Why(r, Check(), Spread(41.2), 144); if (why == null || !why.Contains("card timer")) throw new Exception("a run with the card timer on was shared: " + why);
                r["tools"] = D("nvidia-smi", "on (default)"); if (Community.Why(r, Check(), Spread(41.2), 144) != null) throw new Exception("a run without the timer was refused");
            });
            // The Linux runs of 21 Dec 2026 that were counted and were no results, by what their files say.
            step("valid runs: a camera that stood still, a flight that stayed on the porch", () =>
            {
                var deck = RunOf(37.2); var flight = RunOf(47.9, route: "virage-downtown-60s");
                string why(object run, double moved) => RunValid.Why(run, Check(), moved, new string[0]);
                foreach (var still in new[] { 10.8, 9.1, 6.9, 11.8, 12.9 }) if (why(deck, still) == null) throw new Exception($"a deck run whose picture changed by {still} was counted");
                foreach (var porch in new[] { 8.0, 6.6, 10.2, 8.5 }) if (why(flight, porch)?.Contains("route") != true) throw new Exception($"a flight on the porch ({porch}) was counted");
                foreach (var turned in new[] { 57.1, 63.3, 75.05, 78.1 }) if (why(deck, turned) != null) throw new Exception($"a deck run that turned ({turned}) was refused");
                foreach (var flew in new[] { 33.0, 43.5, 49.9 }) if (why(flight, flew) != null) throw new Exception($"a flight that flew ({flew}) was refused");
                if (RunValid.Why(deck, null, null, new string[0]) != null) throw new Exception("an old run with nothing recorded against it was refused");
            });
            step("valid runs: only the pictures of the timed seconds are read", () =>
            {
                Dictionary<string, string> at(double t, double c) => new Dictionary<string, string> { ["time_s"] = U.F(t, "0"), ["picture_change"] = c < 0 ? "" : U.F(c, "0.0") };
                var rows = new[] { at(10, 90), at(20, 95), at(72, 10), at(76, 11), at(80, 9), at(84, 10), at(88, -1), at(120, 90), at(130, 90) };
                if (RunValid.Moved(rows, 70, 30, false) != 10) throw new Exception("the loading or the end was taken for the timing");
                if (RunValid.Moved(rows.Take(4), 70, 30, false) != null) throw new Exception("two pictures were enough to judge a run");
                if (RunValid.Moved(rows, 100, 30, true) != null) throw new Exception("a flight's few pictures were enough");
            });
            step("valid runs: another window size, and tests of the Lab's own tools", () =>
            {
                var log = new[] { "I +0001.668402 f-      nativ64-run/439432         gpu.swapchain          extent=1706x896 surface_extent=1706x896 format=44 colour_space=0 mode=immediate images=3 window_px=1706x896 flags=focus" };
                object check(string size) => Json.Parse(Json.Write(SettingsCheck.ToJson(SettingsCheck.Run(new[] { "NATIV64_VKX_RESOLUTION=" + size }, log))));
                var why = RunValid.Why(RunOf(30.3, route: "virage-downtown-60s"), check("2560x1440"), 46.75, new string[0]);
                if (why == null || !why.Contains("1706x896")) throw new Exception("a flight in a 1706x896 window set to 2560x1440 was counted: " + why);
                if (RunValid.Why(RunOf(30.3), check("1706x896"), 60, new string[0]) != null) throw new Exception("a run at the size it asked for was refused");
                // the same window, the upscaler at work: the picture is made at 2560x1440 and only shown smaller (lx19, 21 Dec 2026)
                var live = log.Concat(new[] { "I +0001.615553 f-      nativ64-run/439432         gpu.dlss_status        what=sr_active mode=quality quality=Quality present=1706x896 optimal_render=1137x597 sharpness=0.350",
                    "I +0029.166537 f2842   gfx_submit/439494          gpu.dlss_status        what=rr_live render=1712x960 max=1712x960 output=2560x1440 rr_preset=0" }).ToArray();
                var full = SettingsCheck.Run(new[] { "NATIV64_VKX_RESOLUTION=2560x1440", "NATIV64_VKX_UPSCALER_SCALE=0.6667" }, live);
                if (full.Items.First(i => i.Name == "Picture size").Ok != true || full.Items.First(i => i.Name == "Upscaler mode").Ok != true || full.Upscaler.OutW != 2560 || full.Upscaler.OutH != 1440 || full.Upscaler.Changed != null) throw new Exception("a 2560x1440 picture shown in a smaller window was not told: " + full.Why + " " + full.Upscaler.OutW + " " + full.Upscaler.Changed);
                var far = SettingsCheck.Window(Enumerable.Repeat("x", 9000).Concat(live).Concat(Enumerable.Repeat("x", 900)).ToArray()); if (!far.Any(l => l.Contains("what=rr_live")) || far.Length > 5410) throw new Exception("the upscaler's line in the middle of a long log was cut away");
                if (SettingsCheck.Run(new[] { "NATIV64_VKX_RESOLUTION=1712x960" }, live).Items.First(i => i.Name == "Picture size").Ok != false) throw new Exception("the size before the upscaler was taken for the picture's");
                foreach (var l in new[] { "HOOK=2", "DEEP=1", "CARDTIMES=1", "FLIGHT=lab" }) if (RunValid.Why(RunOf(33), Check(), 60, new[] { "TIMED=44", l }) == null) throw new Exception(l + " was counted");
                if (RunValid.Why(RunOf(33), Check(), 60, new[] { "HOOK=0", "TIMER=0", "DEEP=0" }) != null) throw new Exception("a run without the tools was refused");
                var r = RunOf(33); r["why"] = "the same flight with today's code. Not ranked"; if (RunValid.Why(r, Check(), 60, new string[0]) == null) throw new Exception("a run whose purpose says Not ranked was counted");
            });
            step("valid runs: a refused run cannot be shared, and says why", () =>
            {
                var r = RunOf(41.2, counted: false); r["integrity_issue"] = "the camera did not turn";
                var why = Community.Why(r, Check(), Spread(41.2), 144); if (why == null || !why.Contains("did not turn")) throw new Exception("shared, or no reason: " + why);
                if (Runner.UsesMenuInput(Runner.TurningStart, false)) throw new Exception("the default deck test does not turn the camera");
            });
            step("community: the benchmark's own settings are no changes, whatever the build calls them", () =>
            {
                var own = new[] { "NATIV64_VKX_PRESET=medium" }; var r = RunOf(35); r["extra_settings"] = new List<object> { "NATIV64_VKX_PRESET=medium", "NATIV64_VKX_RESOLUTION=2560x1440", "NATIV64_VKX_UPSCALER=dlss", "NATIV64_VKX_UPSCALER_SCALE=0.6667",
                    "NATIV64_VKX_DLSS_RR=on", "NATIV64_VKX_DLSS_FG=off", "NATIV64_VKX_MOTION_FG=off", "NATIV64_VKX_MOTION_BLUR=off", "NATIV64_VKX_FRAME_RATE=240", "NATIV64_VKX_VSYNC=off" };
                var c = Community.Changes(r, own); if (c.Count > 0) throw new Exception("marked as changes: " + string.Join(", ", c.Select(x => Json.S(x, "setting"))));
                ((List<object>)r["extra_settings"])[0] = "NATIV64_VKX_PRESET=ps5_pro"; ((List<object>)r["extra_settings"]).Add("NATIV64_VKX_SHADOW_RESOLUTION=512");
                c = Community.Changes(r, own); if (string.Join(",", c.Select(x => Json.S(x, "setting"))) != "NATIV64_VKX_PRESET,NATIV64_VKX_SHADOW_RESOLUTION") throw new Exception("a real change was left out: " + string.Join(", ", c.Select(x => Json.S(x, "setting"))));
                // (chosen in the build's own launcher, not in the Lab: a change too, unless the test sets it back)
                r["launcher_settings"] = new List<object> { "NATIV64_VKX_PRESET=high", "NATIV64_VKX_GRASS=1" }; r["extra_settings"] = new List<object>();
                foreach (var (set, want) in new[] { ("", "high"), ("NATIV64_VKX_PRESET=high", "high"), ("NATIV64_VKX_PRESET=ps5_pro", "ps5_pro"), ("NATIV64_VKX_PRESET=medium", "") })
                { if (set != "") r["extra_settings"] = new List<object> { set }; var got = string.Join(",", Community.Changes(r, own).Select(x => Json.S(x, "value"))); if (got != want) throw new Exception($"the launcher's choice with \"{set}\": \"{got}\", not \"{want}\""); }
            });
            step("settings check: only a cap on the frames is checked against the log's cap (Nerr's other settings with CAP or PACING in the name)", () =>
            {
                var log = new[] { "INFO larp_gpu::frame: frame interval: applied live frame_rate setting frame_rate=1000" };
                foreach (var l in new[] { "LARP_BOOST_CAP=4", "LARP_THIN_BOOST_CAP_STREAMING=1", "LARP_AUDIO_LOGICAL_CAP=8", "LARP_TTAS_SPIN_CAP=64", "LARP_FRAME_PACING_FPS=60" })
                    if (SettingsCheck.Run(new[] { l }, log).Items.Any(i => i.Name == "Frame cap" && i.Asked.Count > 0)) throw new Exception(l + " is taken for the frame cap");
                bool? cap(string l) => SettingsCheck.Run(new[] { l }, log).Items.First(i => i.Name == "Frame cap").Ok;
                if (cap("LARP_FRAME_RATE=1000") != true || cap("LARP_FRAME_RATE=60") != false) throw new Exception("the real cap: " + cap("LARP_FRAME_RATE=1000") + ", " + cap("LARP_FRAME_RATE=60"));
            });
            step("settings check: frame generation off is read from the build's own word on it (LMB, VODKA 0.8, Beer)", () =>
            {
                Func<string, string[], bool?> fg = (ask, log) => SettingsCheck.Run(new[] { ask }, log).Items.First(i => i.Name == "Frame generation").Ok;
                var lmb = new[] { @"2026-12-20T21:55:09.906996Z  INFO larp_gpu::present_queue: presents: on the graphics queue dedicated_mib=15995 frame_generation=false frame_warp=false requested=""auto""",
                    "dlss           frame generation by DLSS available: at most 5 generated to each frame of the title (6x)",
                    "settings       lab-lmb.toml: 12 of 130 options set: resolution=2560x1440, frame_rate=60, upscaler=dlss-rr, frame_generation=off, frame_generator=dlss, reflex=on" };
                if (fg("LARP_FRAME_GENERATION=off", lmb) != true) throw new Exception("LMB: off was not confirmed (" + fg("LARP_FRAME_GENERATION=off", lmb) + ")");
                // (a settings line names its file's value first, then what the environment fixed: the last one is in effect)
                var beer = new[] { "dlss           frame generation by DLSS not there: no streamline\\sl.interposer.dll",
                    "settings       settings.ini: 15 of 131 options set: hdr=off, frame_generation=2x, frame_generator=dlss, reflex=on; fixed by the environment: frame_rate=1000 (BEER_FRAME_RATE), frame_generation=off (BEER_FRAME_GENERATION)" };
                if (fg("BEER_FRAME_GENERATION=off", beer) != true) throw new Exception("Beer: off was not confirmed");
                var on = new[] { "settings       settings.ini: 3 of 131 options set: frame_generation=2x, frame_generator=dlss" };
                if (fg("LARP_FRAME_GENERATION=off", on) != false) throw new Exception("asked off, the log says 2x: not marked");
                if (fg("LARP_FRAME_GENERATION=2x", on) != null) throw new Exception("asked 2x: a settings line alone does not show frames were generated");
                if (fg("LARP_FRAME_GENERATION=2x", lmb) != false) throw new Exception("asked 2x, the log says off: not marked");
                var atWork = new[] { "settings       x.ini: frame_generation=off", "dlss           frame generation: 1 generated to each frame of the title (2x)" };
                if (fg("LARP_FRAME_GENERATION=off", atWork) != false) throw new Exception("a line of frame generation at work must win over the settings line");
                if (fg("LARP_FRAME_GENERATION=off", new[] { "nothing about it" }) != null) throw new Exception("a silent log was judged");
            });
            step("settings check: the ultrawide add-on asked off is confirmed by a log without its line", () =>
            {
                Func<string, string[], bool?> uw = (ask, log) => SettingsCheck.Run(new[] { ask }, log).Items.First(i => i.Name.StartsWith("Picture shape")).Ok;
                var plain = new[] { "hook: back-buffer block of 0x5e00000 bytes for a 2560x1440 output, 2 of 2 budgets patched ultrawide_ui=None", "bench route: env LARP_ULTRAWIDE=0" };
                if (uw("LARP_ULTRAWIDE=0", plain) != true) throw new Exception("off with a silent log was not confirmed");
                if (uw("LARP_ULTRAWIDE=0", new[] { "uw: patched the game for 4:3" }) != false) throw new Exception("asked off, the add-on patched the game: not marked");
                if (uw("LARP_ULTRAWIDE=1", plain) != null) throw new Exception("asked on with a silent log was judged");
                var native = new[] { "INFO tequila_pc::engine::wide: the engine: 2048x1536 is made one of its sizes (116 changes); its interface is laid out for 3840x2880" };
                if (uw("LARP_ULTRAWIDE=1", native) != true || uw("LARP_ULTRAWIDE=0", native) != null) throw new Exception("a native game that does the add-on's work itself");
                if (uw("LARP_ULTRAWIDE=1", new[] { "uw: patched the game for 4:3" }) != true) throw new Exception("asked on and patched: not confirmed");
            });
            step("settings check: a shape asked for beside the size is judged by the picture the build made", () =>
            {
                bool? size(string made, params string[] ask) => SettingsCheck.Run(ask, new[] { "hook: back-buffer block for output=" + made }).Items.First(i => i.Name == "Picture size").Ok;
                string at = "DARNER_RESOLUTION=2560x1440", four = "DARNER_ASPECT=4:3";
                if (size("1920x1440", at, four) != true || size("3440x1440", at, "DARNER_ASPECT=21:9") != true) throw new Exception("the shape asked for was marked");
                var line = "INFO darner_pc::render::dlss: DLSS: made for [1280, 960] to [1920, 1440], model M, number 1"; var row = SettingsRows.Of(SettingsCheck.Run(new[] { at, four }, new[] { line }), new[] { at, four }, new[] { line }, true, null).Rows.First(r => r.Name == "Resolution");
                if (row.Asked != "1920×1440" || row.Got != "1920×1440" || row.State != "ok") throw new Exception($"the page's row at 4:3: {row.Asked}, {row.Got}, {row.State}");
                if (size("2560x1440", at, four) != false || size("1920x1440", at) != false || size("1920x1440", at, "DARNER_ASPECT=16:9") != false) throw new Exception("another shape than the one asked for passed");
            });
            step("settings check: the cap and frame generation from the run's frames, never guessed", () =>
            {
                var asked = new[] { "NATIV64_VKX_FRAME_RATE=240", "NATIV64_VKX_DLSS_FG=off", "NATIV64_VKX_MOTION_FG=off", "NATIV64_VKX_MOTION_BLUR=off" };
                string line(int s, double perSecond) => $"I +{100 + s:0000}.000000 f{s * perSecond:0}   gfx_present/1         metrics.frames         n={s} fps=35.0 interval_frames=35 frames={s * perSecond:0} last_present_us=1 src=x.cpp:1";
                Measured of(double shown, double drawn) => Measured.Of(Spread(shown), 144, Measured.GameFrames(Enumerable.Range(0, 25).Select(s => line(s, drawn)), 100, 130), null);
                SettingsCheck.Item item(Measured m, string name) => SettingsCheck.Run(asked, new[] { "a log that says nothing" }, m).Items.First(i => i.Name == name);
                if (item(of(35, 35), "Frame cap").Ok != true || item(of(35, 35), "Frame generation").Ok != true) throw new Exception("an uncapped run without frame generation was not confirmed");
                if (item(of(70, 35), "Frame generation").Ok != false) throw new Exception("twice the frames the game drew passed for no frame generation");
                if (item(Measured.Of(Enumerable.Repeat(1000 / 60.0, 900).ToArray(), 144, null, null), "Frame cap").Ok != false) throw new Exception("frames held at 60 passed for a cap of 240");
                if (item(Measured.Of(Spread(35), 144, null, null), "Frame generation").Ok != null) throw new Exception("frame generation was called off with nothing to show it");
                if (item(null, "Frame cap").Ok != null || item(of(35, 35), "Motion blur").Ok != null) throw new Exception("a setting nothing shows was called confirmed");
                if (!SettingsCheck.Run(asked, new[] { "x" }, of(35, 35)).Why.Contains("not confirmed")) throw new Exception("it does not say what is not confirmed");
                if (SettingsCheck.Run(asked, new[] { "I x what=fg_active mode=2x multiplier=2x" }).Items.First(i => i.Name == "Frame generation").Ok != false) throw new Exception("frame generation on in the log was missed");
                // (VODKA 0.9 says what its card can do, with a factor: "available: at most 3 generated to each frame" is not "on", 22 Dec 2026)
                var can = new[] { "dlss           frame generation by DLSS available: at most 3 generated to each frame of the title (4x)", "dlss           frame generation by FSR available: at most 1 generated to each frame of the title (2x); versions 3.1.6" };
                if (SettingsCheck.Run(new[] { "LARP_FRAME_GENERATION=off" }, can).Items.First(i => i.Name == "Frame generation").Ok != null) throw new Exception("frame generation the build only can do was read as on (or as off)");
                if (SettingsCheck.Run(new[] { "LARP_FRAME_GENERATION=off" }, can.Concat(new[] { "dlss           frame generation by DLSS: 1 generated to each frame of the title (2x)" }).ToList()).Items.First(i => i.Name == "Frame generation").Ok != false) throw new Exception("frame generation on, after a line of what the build can do, was missed");
            });
            step("overlay: a setting that is no mode is the default one", () => { foreach (var (set, want) in new[] { ("1", "detailed"), ("", "detailed"), ("0", "off"), ("Off", "off"), ("small", "small"), ("detailed", "detailed") }) if (OverlayModes.Pick(set, "detailed") != want) throw new Exception($"\"{set}\" gave {OverlayModes.Pick(set, "detailed")}, not {want}"); });
            step("overlay: its key steps through in one game, and the next starts as Settings says", () =>
            {
                string set = "off", pressed = null, over = null, seen = "";
                for (int i = 0; i < 4; i++) { pressed = OverlayModes.Next(OverlayModes.InGame(set, pressed, over)); over = set; seen += OverlayModes.InGame(set, pressed, over) + " "; }
                if (seen != "small detailed off small ") throw new Exception("the key gave " + seen);
                if (OverlayModes.InGame(set, null, null) != "off") throw new Exception("the next game does not start as set");
                if (OverlayModes.InGame("detailed", pressed, over) != "detailed") throw new Exception("a change in Settings did not win");
                foreach (var start in new[] { "off", "small", "detailed" }) if (!OverlayModes.KeyHint(start, "F8").Contains("Press F8")) throw new Exception("no key told for " + start);
            });
            step("community: only Community tests go out on their own", () =>
            {
                // (every timed benchmark has the no-cap line now: a Community test is the run with COMMUNITY=1, run.json "community")
                if (Community.IsCommunityTest(RunOf(41.2))) throw new Exception("a plain run counted as a Community test");
                if (Community.IsCommunityTest(RunOf(41.2, cap: "unlimited"))) throw new Exception("an uncapped run without COMMUNITY=1 counted as a Community test");
                var c = RunOf(41.2, cap: "unlimited"); c["community"] = true; if (!Community.IsCommunityTest(c)) throw new Exception("a Community test was not seen");
            });
            step("community: nothing is shared before the person answers, and the answer counts for what waited", () =>
            {
                string cfg = Lab.CfgFile, export = Lab.Export, home = Path.Combine(Path.GetTempPath(), "ltl-share-" + Guid.NewGuid().ToString("N").Substring(0, 8)); bool waits = Community.SomethingWaits;
                try
                {
                    Lab.CfgFile = Path.Combine(home, "Settings.txt"); Lab.Export = Path.Combine(home, "Results"); Directory.CreateDirectory(home);
                    int starts = 0; void Start(string settings) { Community.Dir = Path.Combine(home, "Community " + ++starts); File.WriteAllText(Lab.CfgFile, "ReportRelay=http://localhost:9/\r\n" + settings); Community.LookForWaiting(); }   // (a relay that isn't there: what goes out stays in the outbox)
                    void Ends(string label, bool community, double fps = 41.2)
                    {
                        var dir = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)); Directory.CreateDirectory(dir); var run = RunOf(fps); run["community"] = community;
                        U.Write(Path.Combine(dir, "run.json"), Json.Write(run)); U.Write(Path.Combine(dir, "settings-check.json"), Json.Write(Check()));
                        File.WriteAllLines(Path.Combine(dir, "frametimes.csv"), new[] { "Application,MsBetweenPresents,MsCPUBusy,MsGPUBusy" }.Concat(Spread(fps).Select(m => "x," + U.F(m, "0.000") + ",20,20"))); Community.FromRun(dir, label);
                    }
                    int Out() => new[] { Community.Outbox, Community.Sent }.Where(Directory.Exists).Sum(d => Directory.GetFiles(d).Length);
                    string log() => U.Read(Path.Combine(Community.Dir, "community-log.txt"));
                    Start(""); if (Community.Answered || Community.On) throw new Exception("an answer nobody gave");
                    Ends("zq-r1", true); Ends("zq-r2", false); Ends("zq-r3", true, 60 / 4.0);
                    if (Out() != 0) throw new Exception("a run went out before there was an answer"); if (!Community.SomethingWaits || Community.Waiting().First() != "zq-r1" || Community.Waiting().Contains("zq-r2")) throw new Exception("waiting: " + string.Join(" ", Community.Waiting()) + " " + log());
                    if (Community.Upload("zq-r1")?.Contains("fps_median") != true) throw new Exception("what would be sent can't be shown");
                    Community.Answer(true); Community.FollowAnswer(); if (Community.WhereItIs("zq-r1") == null || Community.WhereItIs("zq-r2") != null || Community.SomethingWaits || Community.Waiting().Count > 0) throw new Exception("after a yes: " + log());
                    Start(""); Ends("zq-r1", true); Community.Answer(false); Community.FollowAnswer(); Ends("zq-r4", true); if (Out() != 0 || Community.SomethingWaits || Community.Waiting().Count > 0) throw new Exception("shared, or asked again, after a no");
                    Start(""); Ends("zq-r1", true); Community.Answer(true); Community.Answer(false); Community.FollowAnswer(); if (Out() != 0) throw new Exception("shared after a yes that was taken back");
                    Start("ShareResults=0\r\n"); Ends("zq-r1", true); if (Out() != 0 || Community.SomethingWaits) throw new Exception("a person who had sharing off was asked, or shared"); Start("ShareResults=1\r\n"); Ends("zq-r1", true); if (Out() != 1) throw new Exception("a person who had sharing on no longer shares: " + log());
                }
                finally { Lab.CfgFile = cfg; Lab.Export = export; Community.Dir = null; Community.SomethingWaits = waits; for (int i = 0; ; i++) try { Directory.Delete(home, true); break; } catch (IOException) when (i < 20) { System.Threading.Thread.Sleep(100); } }   // (the sending behind the scenes may still write its log)
            });
            step("community: ray reconstruction is seen whichever DLSS context comes first", () =>
            {
                var plainFirst = new[] { "INFO dlss: made render=1707x960 output=2560x1440 preset=K ray_reconstruction=false", "INFO dlss: made render=1707x960 output=2560x1440 preset=F ray_reconstruction=true" };
                foreach (var log in new[] { plainFirst, plainFirst.Reverse().ToArray() })
                {
                    var u = Upscale.Read(log);
                    if (u?.Rr != true || u.Preset != "F") throw new Exception($"RR {u?.Rr}, preset {u?.Preset} from: " + string.Join(" / ", log));
                }
                // (Vodka Continued 1.1.4: the preset of a ray reconstruction that is not there comes first)
                var notThere = Upscale.Read(new[] { "INFO dlss: DLSS RR: available false, preset D", "INFO dlss: DLSS feature 1: 1712x960 becomes 2560x1440, mode 2, preset M" });
                if (notThere?.Preset != "M" || notThere.Rr == true) throw new Exception("a preset of ray reconstruction that isn't there was taken: " + notThere?.Preset);
                if (Upscale.Read(new[] { "INFO dlss: made render=1707x960 output=2560x1440 preset=K ray_reconstruction=false" })?.Rr != false) throw new Exception("plain DLSS read as RR");
                // (the list of what the settings file holds is what was saved, not what ran: Beer 0.13.2 with no DLSS files, 22 Dec 2026, was read as DLSS Quality with Ray Reconstruction)
                var none = Upscale.Read(new[] { "settings       E:\\x\\7952987A\\settings.ini: 15 of 131 options set: hdr=off, upscaler=dlss, upscaler_mode=quality, upscaler_sharpening=0.2, ray_reconstruction=on, frame_generation=2x, frame_generator=dlss, reflex=on",
                    "dlss           DLSS not there: DLSS is not available (SuperSampling.Available Some(0), FeatureInitResult Some(-1160773628); model folder none: BEER_DLSS_PATH unset)", "dlss           not used: none of DLSS, FSR and XeSS is there" });
                if (none == null || none.Rr == true || none.Mode != null || none.Kind != null || none.NoDlss == null) throw new Exception($"saved settings read as the upscaler at work: mode {none?.Mode}, kind {none?.Kind}, RR {none?.Rr}, DLSS missing {none?.NoDlss != null}");
            });
            step("community: frames held at one rate are found", () =>
            {
                var held = Enumerable.Range(0, 1000).Select(i => i % 10 == 0 ? 25.0 : 16.67).ToArray();
                if (Community.Pinned(60, held, 144) != 60) throw new Exception("V-sync at 60 not found");
                if (Community.Pinned(72, Enumerable.Repeat(1000 / 72.0, 500).ToArray(), 144) != 72) throw new Exception("half of 144 Hz not found");
                if (Community.Pinned(60, Spread(60), 144) != null) throw new Exception("a free run that happens to give 60 was called held");
                if (Community.Pinned(41.2, Enumerable.Repeat(1000 / 41.2, 500).ToArray(), 144) != null) throw new Exception("a steady 41 fps was called held");
                if (Community.Pinned(138, Enumerable.Repeat(1000 / 138.0, 500).ToArray(), 144) != 144) throw new Exception("a variable-refresh cap under 144 Hz not found");
                if (Community.Pinned(60, null, 144) != 60) throw new Exception("a flight (no frame times) at 60 was not called held");
            });
            step("community: a community test asks for no cap", () =>
            {
                var l = string.Join(" ", Community.NoCapLines("LARP_", w => w == "unlimited" || w == "LARP_VSYNC" || w == "LARP_FRAME_PACING"));
                if (l != "LARP_FRAME_RATE=1000 LARP_VSYNC=0 LARP_FRAME_PACING=off") throw new Exception("bandaid/LMB: " + l);
                l = string.Join(" ", Community.NoCapLines("LARP_", w => false));
                if (l != "LARP_FRAME_RATE=1000") throw new Exception("VODKA: " + l);
                l = string.Join(" ", Community.NoCapLines("BEER_", w => w == "unlimited" || w == "BEER_VSYNC" || w == "BEER_FRAME_PACING"));
                if (l != "BEER_FRAME_RATE=1000 BEER_VSYNC=0 BEER_FRAME_PACING=off") throw new Exception("Beer: " + l);
                l = string.Join(" ", Community.NoCapLines("LARP_", w => w == "LARP_FRAME_CAP_AUTO"));
                if (l != "LARP_FRAME_RATE=1000 LARP_FRAME_CAP_AUTO=off") throw new Exception("LarpSandwich 0.2.3: " + l);
                string play(string rate, string auto, bool knows = true) { var set = new Dictionary<string, string>(); if (rate != null) set["LARP_FRAME_RATE"] = rate; if (auto != null) set["LARP_FRAME_CAP_AUTO"] = auto; Community.OffIsOff("LARP_", w => knows && w == "LARP_FRAME_CAP_AUTO", set); return set.TryGetValue("LARP_FRAME_CAP_AUTO", out var v) ? v : ""; }
                if (play("1000", null) != "off" || play("60", null) != "" || play(null, null) != "" || play("1000", "on") != "on" || play("1000", null, false) != "") throw new Exception("Off in Play and a build's second limit");
                l = string.Join(" ", Community.NoCapLines("COROQ_", w => w == "unlimited" || w == "COROQ_GRAPHICS_FILE" || w == "COROQ_FRAME_PACING"));
                if (l != "COROQ_FRAME_PACING=off") throw new Exception("Coroq, capped by its settings file only: " + l);
                l = string.Join(" ", Community.CommunityLines("LARP_", w => false));
                if (l != "LARP_FRAME_RATE=1000 TIMER=0 COMMUNITY=1") throw new Exception("the Community tick: " + l);
            });
            step("reported bug: no build is asked for no cap with a word, LarpCity and Mandy refuse it and stay at 30 fps (report 88)", () =>
            {
                // (LarpCity 1.4.2, its log: ignored 2 invalid environment overrides: LARP_FRAME_RATE="unlimited" (accepted: a whole number from 1 to 1000))
                foreach (var env in new[] { "LARP_", "LEONIDA_", "DARNER_", "VCRR_", "NEWG_" })
                    foreach (var says in new[] { "unlimited", "accepted: ", "is not a value this option takes", "can be; the file counts", "" })
                        if (Community.NoCapLines(env, w => w == "unlimited" || w == says) is var l && string.Join(" ", l) != env + "FRAME_RATE=1000") throw new Exception(says + ": " + string.Join(" ", l));
            });
            step("community: Queue it and Save preset take every line the Benchmark window writes", () =>
            {
                // (as in Dialogs.cs: the box's text through Parse and WithDefaults, then the queue's own check)
                var name = "selftest-" + Guid.NewGuid().ToString("N").Substring(0, 12);
                try
                {
                    foreach (var env in Engine.Prefixes.Concat(new[] { "VICTORY_", "LARP_" }).Distinct())
                        foreach (var takes in new[] { true, false })
                        {
                            var tick = Community.CommunityLines(env, w => takes);
                            foreach (var more in new[] { new[] { "WPR=0" }, new[] { "ROUTE=virage-downtown-60s", "WPR=CPU", "WPR_CSV=1" } })
                            {
                                var box = tick.Concat(more).ToList();
                                var settings = BenchmarkPreset.WithDefaults(BenchmarkPreset.Parse(string.Join("\r\n", box)), false);
                                var bad = QueueCheck.Problems(new[] { "test-r1", "REPO=" + Lab.Root, "ARGS=--console series-x" }.Concat(settings).ToList());
                                if (bad.Count > 0 || box.Any(l => !settings.Contains(l))) throw new Exception(env + ": " + string.Join("; ", bad.Concat(box.Except(settings))));
                            }
                            BenchmarkPreset.Save(name, "series-x", BenchmarkPreset.Parse(string.Join("\r\n", tick)), Lab.Root);
                            var back = BenchmarkPreset.Load(name).Settings;
                            if (tick.Any(l => !back.Contains(l))) throw new Exception(env + ": lost in a saved preset: " + string.Join("; ", tick.Except(back)));
                        }
                }
                finally { File.Delete(Path.Combine(Lab.Data, "Benchmark presets", name + ".json")); }
                // (what the window decides itself, and typos, stay refused)
                foreach (var l in new[] { "REPO=C:\\x", "EXE=C:\\x.exe", "ARGS=--console series-s", "FETCH=x", "LAUNCHER=0", "TIMR=0", "COMUNITY=1" })
                {
                    try { BenchmarkPreset.Parse(l); } catch (InvalidDataException) { continue; }
                    throw new Exception("taken: " + l);
                }
            });
            step("community: a run's changes from its build's defaults are worked out", () =>
            {
                var r = RunOf(41.2, cap: "unlimited"); r["build"] = "beer-0.13.2";
                r["extra_settings"] = new List<object> { "BEER_UPSCALER=dlss", "BEER_RR=on", "BEER_RESOLUTION=2560x1440", "BEER_UPSCALER_SCALE=0.6667", "BEER_FRAME_RATE=unlimited",
                    "BEER_DLSS_PATH=E:\\x\\dlss", "BEER_TEXPACK=E:\\x\\texpack.bin", "BEER_INPUT_SCRIPT=E:\\x\\spin.txt", "BEER_PERF_OVERLAY=0", "BEER_FRAME_GENERATION=off",
                    "BEER_DIRECT_BINDINGS=1", "BEER_GI_STEADY=0", "BEER_PRESENT_QUEUE=0" };
                r["launcher_settings"] = new List<object>();
                if (Community.Changes(r).Count != 3) throw new Exception("without the build's defaults: " + Json.Write(Community.Changes(r)));
                var ch = Community.Changes(r, new[] { "BEER_DIRECT_BINDINGS=1", "BEER_GI_STEADY=0" });
                if (ch.Count != 1 || Json.S(ch[0], "setting") != "BEER_PRESENT_QUEUE" || Json.S(ch[0], "value") != "0" || Json.At(ch[0], "why") != null) throw new Exception("Beer: " + Json.Write(ch));
                r["board_why"] = "BEER_PRESENT_QUEUE: crashes when on (Beer bug); BEER_NOPE: x";
                ch = Community.Changes(r, new[] { "BEER_DIRECT_BINDINGS=1", "BEER_GI_STEADY=0" });
                if (Json.S(ch[0], "why") != "crashes when on (Beer bug)") throw new Exception("why: " + Json.Write(ch));
                // (a default given another value is a change; the launcher's own lines are the build's)
                r["extra_settings"] = new List<object> { "BEER_GI_STEADY=1", "BEER_RAIN_FIX=on" }; r["launcher_settings"] = new List<object> { "BEER_RAIN_FIX=on" };
                ch = Community.Changes(r, new[] { "BEER_GI_STEADY=0" });
                if (ch.Count != 1 || Json.S(ch[0], "setting") != "BEER_GI_STEADY") throw new Exception("defaults: " + Json.Write(ch));
                // (as its launcher has it, in another word for the same; and an extra asked off that is off anyway. On, it is a change)
                r["extra_settings"] = new List<object> { "BEER_GI_STEADY=off", "BEER_SHARPNESS=0.50", "BEER_RR_RAW=off", "BEER_HDR=0", "BEER_THIN=1", "BEER_MIXED_INPUT=1", "BEER_PROMPTS=auto" };
                ch = Community.Changes(r, new[] { "BEER_GI_STEADY=0", "BEER_SHARPNESS=0.5" });
                if (ch.Count != 1 || Json.S(ch[0], "setting") != "BEER_THIN") throw new Exception("the same in another word: " + Json.Write(ch));
                r["extra_settings"] = new List<object> { "BEER_RR_RAW=on" }; if (Community.Changes(r).Count != 1) throw new Exception("raw reflections on are no change");
                // (an upload carries changes only when there are some: a base run's upload is as before)
                if (Community.Make(RunOf(41.2), Check(), "fedcba9876543210", "0011223344556677").ContainsKey("changes")) throw new Exception("a base run sent changes");
            });
            step("community: the upload holds only what the design lists", () =>
            {
                var r = Community.Make(RunOf(41.2, route: ""), Check(), "fedcba9876543210", "0011223344556677");
                var want = "schema lab_id lab_version system test save_fingerprint width height dlss_mode upscaler rr build_name build_version build_fingerprint gpu gpu_vram_gb cpu ram_gb driver windows_build fps_median fps_average low_1 low_01 stutters frametime_p99_ms seconds cpu_busy_ms gpu_busy_ms frame_hist";
                var got = string.Join(" ", r.Keys); if (got != want) throw new Exception("fields: " + got);
                var text = Json.Write(r); foreach (var bad in new[] { "SECRET", "Games", "E:" }) if (text.Contains(bad)) throw new Exception("sent " + bad);
                if ((int)r["width"] != 2560 || (string)r["dlss_mode"] != "quality" || (bool)r["rr"] != true || (string)r["test"] != "deck-spin" || (string)r["windows_build"] != "26100") throw new Exception("setup: " + text);
                if ((string)Community.Make(RunOf(41.2, route: "virage"), Check(), "fedcba9876543210", null)["test"] != "camera-flight") throw new Exception("a flight was not called camera-flight");
                if (r.ContainsKey("locked")) throw new Exception("a run of the older version was sent as a locked one");
                var held = RunOf(41.2, route: ""); held["locked"] = true; held = Community.Make(held, Check(), "fedcba9876543210", null);
                if (!Equals(held.TryGetValue("locked", out var lk) ? lk : null, true) || (string)held["test"] != "deck-spin") throw new Exception("a locked deck spin was sent as: " + Json.Write(held));
                if ((string)r["upscaler"] != "dlss") throw new Exception("a log that doesn't name its upscaler was not counted as DLSS: " + r["upscaler"]);
                var x = Community.Make(RunOf(41.2, route: ""), Check(kind: "xess"), "fedcba9876543210", null);
                if ((string)x["upscaler"] != "xess" || (string)x["dlss_mode"] != "quality") throw new Exception("XeSS Quality run: " + Json.Write(x));
            });
            step("community: a row is the average of every run in it, as the website shows it, and lists the runs", () =>
            {
                object run(double fps, string at) => D("at", at, "lab_version", "3.0.0", "fps_median", fps, "low_1", fps - 10, "low_01", fps - 20, "cpu_busy_ms", 20.0, "gpu_busy_ms", 30.0);
                Dictionary<string, object> pc(string id, double mid, params object[] all)
                {
                    var d = (Dictionary<string, object>)D("pc", id, "runs", (double)Math.Max(1, all.Length), "fps_median", mid, "low_1", mid - 10, "low_01", mid - 20, "last", "2026-12-22T10:00:00Z", "lab_version", "2.0.12",
                        "test", "deck-spin", "save_fingerprint", "s", "width", 2560.0, "height", 1440.0, "dlss_mode", "quality", "rr", true, "gpu", "RTX 5070 Ti", "cpu", "Ryzen 7 7800X3D", "cpu_busy_ms", 20.0, "gpu_busy_ms", 30.0, "build_name", "VODKA", "build_version", "0.9.0");
                    if (all.Length > 0) d["all"] = all.ToList(); return d;
                }
                // (one PC with three runs, one with one: four runs, each once; a PC's own "middle" number is not used when it lists its runs)
                var g = Community.Group(new object[] { pc("a", 36.3, run(36.3, "2026-12-22T13:16:00Z"), run(36.1, "2026-12-22T13:13:00Z"), run(36.8, "2026-12-22T13:10:00Z")), pc("b", 30.0, run(30.0, "2026-12-21T09:00:00Z")) });
                if (g.Count != 1 || g[0].Runs != 4 || g[0].Pcs != 2 || g[0].Fps != 34.8 || g[0].Low1 != 24.8 || g[0].FpsMin != 30 || g[0].FpsMax != 36.8) throw new Exception($"four runs: {g[0].Fps} fps, low {g[0].Low1}, {g[0].FpsMin} to {g[0].FpsMax}, {g[0].Runs} runs");
                if (g[0].RunList.Count != 4 || g[0].RunList[0].Fps != 36.3 || g[0].RunList[0].Pc != "a" || g[0].RunList[3].Pc != "b" || g[0].LimitedBy != "GPU") throw new Exception("the row's run list: " + string.Join(", ", g[0].RunList.Select(x => x.Pc + " " + x.Fps)));
                // (a tenth is rounded as the website's toFixed does it: 33.7 and 32 are 32.85, shown as 32.9, not 32.8)
                var half = Community.Group(new object[] { pc("e", 32.9, run(33.7, "2026-12-20T10:00:00Z"), run(32.0, "2026-12-20T09:00:00Z")) });
                if (half[0].Fps != 32.9) throw new Exception("32.85 fps is shown as " + half[0].Fps.ToString(U.Inv));
                // (a feed with no run lists: each PC's own number stands for its runs, as the website falls back)
                var old = pc("c", 40.0); old["runs"] = 3.0; var o = Community.Group(new object[] { old, pc("d", 20.0) });
                if (o[0].Fps != 35 || o[0].RunList.Count != 2 || o[0].RunList.First(x => x.Pc == "c").Of != 3) throw new Exception($"no lists: {o[0].Fps} fps, {o[0].RunList.Count} lines");
            });
            step("community: one row per setup, systems and changed settings apart, an unconfirmed PC is not counted", () =>
            {
                object pc(string id, double fps, int runs = 1) => D("pc", id, "runs", (double)runs, "fps_median", fps, "low_1", fps * 0.7, "low_01", fps * 0.5,
                    "test", "deck-spin", "save_fingerprint", "s", "width", 2560.0, "height", 1440.0, "dlss_mode", "quality", "rr", true, "gpu", "RTX 5070 Ti", "cpu", "Ryzen 7 7800X3D", "cpu_busy_ms", 11.0, "gpu_busy_ms", 7.0, "build_name", "VODKA", "build_version", "0.8.1");
                var g = Community.Group(new[] { pc("a", 90, 20), pc("b", 30), pc("c", 31) });
                if (g.Count != 1 || g[0].Pcs != 3 || g[0].Fps != 84.6 || g[0].FpsMax != 90 || g[0].Runs != 22) throw new Exception($"board: {g.Count} rows, {g[0].Pcs} PCs, {g[0].Fps} fps");   // ((90 x 20 + 30 + 31) / 22: every run once)
                var other = (Dictionary<string, object>)pc("d", 50); other["dlss_mode"] = "balanced";
                if (Community.Group(new[] { pc("a", 30), other }).Count != 2) throw new Exception("two setups were mixed");
                var cpu2 = (Dictionary<string, object>)pc("e", 40); cpu2["cpu"] = "Core i9-14900K";
                if (Community.Group(new[] { pc("a", 30), cpu2 }).Count != 2) throw new Exception("two processors were mixed");
                // (Linux and Windows results are never on one board: a row of the other system is a setup of its own, and each Lab
                //  shows only its own system's rows; a row with no system is a Windows one, from a Lab before 3.0)
                var lin = (Dictionary<string, object>)pc("h", 30); lin["system"] = "linux"; var win = (Dictionary<string, object>)pc("i", 30); win["system"] = "windows";
                if (Community.Group(new[] { pc("a", 30), lin }).Count != 2 || Community.Group(new[] { pc("a", 30), win }).Count != 1) throw new Exception("Linux and Windows rows were mixed, or an old row was not Windows");
                var ours = (List<object>)Community.Ours(new List<object> { pc("a", 30), lin, win });
                if (ours.Count != (Community.OwnSystem == "linux" ? 1 : 2) || ours.Any(o => Community.SystemOf(o) != Community.OwnSystem)) throw new Exception("the Lab showed another system's rows");
                if ((string)Community.Make(RunOf(41.2), Check(), "fedcba9876543210", null)["system"] != Community.OwnSystem) throw new Exception("the upload does not say its system");
                if (g[0].LimitedBy != "CPU") throw new Exception("limited by: " + g[0].LimitedBy);
                var held = (Dictionary<string, object>)pc("f", 99); held["unconfirmed"] = true;
                if (Community.Group(new[] { pc("a", 30), held })[0].Fps != 30) throw new Exception("an unconfirmed outlier was counted");
                // (a run with settings changed from its build's defaults is a row of its own, its * listing them; a note alone splits nothing)
                var ch = (Dictionary<string, object>)pc("g", 35); ch["changes"] = new List<object> { D("setting", "BEER_PRESENT_QUEUE", "value", "0", "why", "crashes when on (Beer bug)") };
                var ch2 = (Dictionary<string, object>)pc("h", 36); ch2["changes"] = new List<object> { D("setting", "BEER_PRESENT_QUEUE", "value", "0", "why", "another note") };
                var gc = Community.Group(new[] { pc("a", 30), ch, ch2 }); var edited = gc.FirstOrDefault(x => Community.ChangesText(x.Key) != null);
                if (gc.Count != 2 || edited == null || edited.Pcs != 2) throw new Exception("changed runs mixed with base runs: " + gc.Count);
                if (Community.ChangesText(edited.Key) != "Changed from the build's defaults: BEER_PRESENT_QUEUE = 0, crashes when on (Beer bug)") throw new Exception("the * says: " + Community.ChangesText(edited.Key));
                var h = Community.Hist(new[] { 16.6, 16.7, 16.9, 33.4 });
                if (Json.Write(h, false) != "[[33,3],[66,1]]") throw new Exception("frame times: " + Json.Write(h, false));
                if (Community.LimitedBy(51.6, 17.78, 18.99) != "GPU" || Community.LimitedBy(46.8, 20.35, 19.53) != "both" || Community.LimitedBy(34.7, 28.11, 22.04) != "CPU" || Community.LimitedBy(60, 5, 6) != "cap" || Community.LimitedBy(60, null, 6) != null) throw new Exception("limited by rule");
            });
            step("community: a build with no version is refused here, and a 20 s test timed for 19.6 s is not", () =>
            {
                var none = RunOf(41.2); none["build"] = none["benchmark_build"] = "mybuild";
                if (!(Community.Why(none, Check(), Spread(41.2), 144) ?? "").Contains("no version")) throw new Exception("a build with no version is sent, and refused by the board");
                var brief = RunOf(41.2); ((Dictionary<string, object>)brief["frames"])["seconds"] = 19.6; var why = Community.Why(brief, Check(), Spread(41.2), 144); if (why != null) throw new Exception(why);
            });
            step("community: a result names the build as it was when tested", () =>
            {
                var r = RunOf(41.2); r["build_fingerprint"] = "0123456789abcdef"; if ((string)Community.Make(r, Check(), "fedcba9876543210", null)["build_fingerprint"] != "0123456789abcdef") throw new Exception("read from the build there now");
            });
        }
    }
}
