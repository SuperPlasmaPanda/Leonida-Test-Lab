// Regression checks for the community board (Community.cs): only fair, uncapped runs are shared, an upload holds only
// what the design lists, and the board shows the middle PC. Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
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
            step("community: a fair uncapped run may be shared", () =>
            {
                var why = Community.Why(RunOf(41.2), Check(), Spread(41.2), 144); if (why != null) throw new Exception("refused: " + why);
            });
            step("community: unfair runs are not shared", () =>
            {
                if (Community.Why(RunOf(41.2, counted: false), Check(), Spread(41.2), 144) == null) throw new Exception("an uncounted run (rejected, warm-up or frame generation) was shared");
                var shortRun = RunOf(41.2); ((Dictionary<string, object>)shortRun["frames"])["seconds"] = 15.0;
                if (Community.Why(shortRun, Check(), Spread(41.2), 144) == null) throw new Exception("a 15 s run was shared (the relay refuses under 20 s)");
                if (Community.Why(RunOf(41.2), Check(capOk: false), Spread(41.2), 144) == null) throw new Exception("a run whose setting didn't apply was shared");
                if (Community.Why(RunOf(41.2), Check(mode: null), Spread(41.2), 144) == null) throw new Exception("a run with no DLSS mode in the log was shared");
                if (Community.Why(RunOf(59.8, cap: "60"), Check(), Spread(59.8), 144) == null) throw new Exception("a run held by its 60 cap was shared");
                if (Community.Why(RunOf(41.2, cap: "60"), Check(), Spread(41.2), 144) != null) throw new Exception("a run well under its cap was refused");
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
            step("community: a run with the Lab's card timer in it is not shared", () =>
            {
                var r = RunOf(41.2); r["tools"] = D("card-timer", "on (the Lab's timer in the game)");
                var why = Community.Why(r, Check(), Spread(41.2), 144); if (why == null || !why.Contains("card timer")) throw new Exception("a run with the card timer on was shared: " + why);
                r["tools"] = D("nvidia-smi", "on (default)"); if (Community.Why(r, Check(), Spread(41.2), 144) != null) throw new Exception("a run without the timer was refused");
            });
            step("community: only Community tests go out on their own", () =>
            {
                // (every timed benchmark has the no-cap line now: a Community test is the run with COMMUNITY=1, run.json "community")
                if (Community.IsCommunityTest(RunOf(41.2))) throw new Exception("a plain run counted as a Community test");
                if (Community.IsCommunityTest(RunOf(41.2, cap: "unlimited"))) throw new Exception("an uncapped run without COMMUNITY=1 counted as a Community test");
                var c = RunOf(41.2, cap: "unlimited"); c["community"] = true; if (!Community.IsCommunityTest(c)) throw new Exception("a Community test was not seen");
            });
            step("community: ray reconstruction is seen whichever DLSS context comes first", () =>
            {
                var plainFirst = new[] { "INFO dlss: made render=1707x960 output=2560x1440 preset=K ray_reconstruction=false", "INFO dlss: made render=1707x960 output=2560x1440 preset=F ray_reconstruction=true" };
                foreach (var log in new[] { plainFirst, plainFirst.Reverse().ToArray() })
                {
                    var u = Upscale.Read(log);
                    if (u?.Rr != true || u.Preset != "F") throw new Exception($"RR {u?.Rr}, preset {u?.Preset} from: " + string.Join(" / ", log));
                }
                if (Upscale.Read(new[] { "INFO dlss: made render=1707x960 output=2560x1440 preset=K ray_reconstruction=false" })?.Rr != false) throw new Exception("plain DLSS read as RR");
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
                if (l != "LARP_FRAME_RATE=unlimited LARP_VSYNC=0 LARP_FRAME_PACING=off") throw new Exception("bandaid/LMB: " + l);
                l = string.Join(" ", Community.NoCapLines("LARP_", w => false));
                if (l != "LARP_FRAME_RATE=1000") throw new Exception("VODKA: " + l);
                l = string.Join(" ", Community.NoCapLines("BEER_", w => w == "unlimited" || w == "BEER_VSYNC" || w == "BEER_FRAME_PACING"));
                if (l != "BEER_FRAME_RATE=unlimited BEER_VSYNC=0 BEER_FRAME_PACING=off") throw new Exception("Beer: " + l);
                l = string.Join(" ", Community.CommunityLines("LARP_", w => false));
                if (l != "LARP_FRAME_RATE=1000 TIMER=0 COMMUNITY=1") throw new Exception("the Community tick: " + l);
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
                if ((string)r["upscaler"] != "dlss") throw new Exception("a log that doesn't name its upscaler was not counted as DLSS: " + r["upscaler"]);
                var x = Community.Make(RunOf(41.2, route: ""), Check(kind: "xess"), "fedcba9876543210", null);
                if ((string)x["upscaler"] != "xess" || (string)x["dlss_mode"] != "quality") throw new Exception("XeSS Quality run: " + Json.Write(x));
            });
            step("community: the board shows the middle PC, one PC counts once", () =>
            {
                object pc(string id, double fps, int runs = 1) => D("pc", id, "runs", (double)runs, "fps_median", fps, "low_1", fps * 0.7, "low_01", fps * 0.5,
                    "test", "deck-spin", "save_fingerprint", "s", "width", 2560.0, "height", 1440.0, "dlss_mode", "quality", "rr", true, "gpu", "RTX 5070 Ti", "cpu", "Ryzen 7 7800X3D", "cpu_busy_ms", 30.0, "gpu_busy_ms", 20.0, "build_name", "VODKA", "build_version", "0.8.1");
                var g = Community.Group(new[] { pc("a", 90, 20), pc("b", 30), pc("c", 31) });
                if (g.Count != 1 || g[0].Pcs != 3 || g[0].Fps != 31 || g[0].FpsMax != 90 || g[0].Runs != 22) throw new Exception($"board: {g.Count} rows, {g[0].Pcs} PCs, {g[0].Fps} fps");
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
                if (Community.LimitedBy(20, 21) != "both" || Community.LimitedBy(20, 30) != "GPU") throw new Exception("limited by rule");
            });
        }
    }
}
