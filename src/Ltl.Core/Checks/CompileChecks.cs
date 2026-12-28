// How far a build is with its shaders (CompileProgress.cs), and which results stand beside a first test's (Community.LikeOwn).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class CompileChecks
    {
        static void Is(object got, object want, string what) { if (!Equals(got, want)) throw new Exception($"{what}: {got ?? "nothing"}, not {want ?? "nothing"}"); }

        internal static void Run(Action<string, Action> step)
        {
            step("compiling: the step and its numbers are read from what a build writes", () =>
            {
                string Said(string tail) { var s = CompileProgress.Read(tail); return $"{s.Step} {s.Done:0}/{s.Total:0} {Math.Floor(s.Percent):0}%"; }
                Is(Said(""), "Starting 0/0 -1%", "nothing written"); Is(Said("files scanned: 120, unique shaders: 900, processed: 0"), "Finding 0/900 -1%", "still finding");
                Is(Said("unique shaders: 34120, processed: 8530"), "Translating 8530/34120 25%", "translating"); Is(Said("translated shader 5 / 20\nbuilding pipelines 1,250 / 5,000"), "Pipelines 1250/5000 25%", "pipelines");
                Is(Said("[12:00:01] 3 of 4"), "Making 3/4 75%", "a count of nothing named"); Is(Said("frame 12 / 16 ms"), "Starting 0/0 -1%", "milliseconds are no count");
            });
            step("compiling: time left is of the step going on, from how fast it goes, and nothing is guessed without a total", () =>
            {
                using var p = new CompileProgress("Test 1.0", "", "", new string[0]); double t = Runner.Clock;
                if (!ReferenceEquals(CompileProgress.Now, p)) throw new Exception("it is not the one going on");
                p.Add(t, "unique shaders: 6000, processed: 0", 0, 0, 100); var v = p.Add(t + 10, "unique shaders: 6000, processed: 200", 40, 1 << 20, 100); Is(v.MinutesLeft, null, "time left after 10 s");
                v = p.Add(t + 60, "unique shaders: 6000, processed: 1200", 240, 50 << 20, 99); Is(Math.Round(v.PerMinute.Value), 1200.0, "shaders a minute"); Is(Math.Round(v.MinutesLeft.Value, 1), 4.0, "minutes left");
                Is(Math.Round(v.ThreadsBusy.Value, 1), Math.Min(4.0, v.Threads), "threads busy"); Is(Math.Round(v.MadeMbLastMinute.Value), 50.0, "MB in the last minute");
                v = p.Add(t + 63, "warning: a driver said something", 250, 51 << 20, 99); Is(v.At.Step, ShaderStep.Translating, "a line with no count");
                v = p.Add(t + 66, "building pipelines 10 / 500", 260, 51 << 20, 99); Is(v.MinutesLeft, null, "a new step starts its own time"); Is(string.Join(" ", v.Steps.Select(s => s.Step)), "Translating Pipelines", "the steps seen");
                using var q = new CompileProgress("Test 2.0", "", "", new string[0]); q.Add(t, "warming up", 0, 0, 100); v = q.Add(t + 90, "warming up", 90, 300 << 20, 90); Is(v.MinutesLeft, null, "time left with no total"); Is(v.At.Percent, -1.0, "percent with no total"); Is(CompileProgress.Line(v).EndsWith(" min"), true, "its line");
            });
            step("compiling: a game that tells only what is left (VODKA 0.9.1's own lines)", () =>
            {
                string Host(string time, string left) => $"2026-12-24T{time}Z  INFO larp_gpu::host: 68.0 fps, structure_views=t248=1/48, 12 of 400 draws dropped per frame: 0 without a host pipeline ({left} being made), 0 indirect executions; textures 3/9";
                var said = CompileProgress.Read(Host("03:42:00.704254", "50749"), true); Is(said.Step, ShaderStep.Pipelines, "the step"); Is(said.Left, 50749.0, "left");
                Is(CompileProgress.Read("PROGRESS 6464/25985\nstructure_views=t248=1/48 on 2026/12/24").Total, 25985.0, "a number inside another value"); Is(CompileProgress.Read("progress=5/20").Done, 5.0, "a count with its name");
                Is(CompileProgress.Read("loaded 5 of 20 tiles", true).Step, ShaderStep.Starting, "a game's count of something else"); Is(CompileProgress.Read("3,436 of 83,489 pipelines ready", true).Total, 83489.0, "a game's count of pipelines");
                var before = new CompileProgress.View { Begun = Runner.Clock - 160, MadeGb = 1.5 }; using var p = new CompileProgress("VODKA 0.9.1", "", "", (CacheWatch)null, before); double t = Runner.Clock; Is(CompileProgress.Now, null, "before the game tells anything");
                p.Add(t, Host("03:41:50", "0"), 0, 0, 100); Is(CompileProgress.Now, null, "none to make");
                p.Add(t + 5, Host("03:42:00", "50749"), 0, 0, 100); if (!ReferenceEquals(CompileProgress.Now, p)) throw new Exception("50,749 to make, and it is not shown");
                p.Add(t + 10, Host("03:42:06", "57395"), 0, 0, 100); var v = p.Add(t + 45, Host("03:42:41", "80164"), 0, 1 << 30, 100); Is(v.At.Total, 80164.0, "the most there was"); Is(v.At.Done, 0.0, "done"); Is(v.MinutesLeft, null, "time left while it still finds more"); Is(Math.Round(v.MadeGb.Value, 1), 2.5, "GB made, with what was made before"); Is(Math.Floor(v.Minutes), 3.0, "minutes, from the first shader on");
                for (int i = 1; i <= 24; i++) v = p.Add(t + 45 + 5 * i, Host("03:43:00", (80164 - 17 * i).ToString()), 0, 1 << 30, 100);
                Is(Math.Round(v.PerMinute.Value), 204.0, "pipelines a minute"); Is(v.At.Done, 408.0, "done"); Is(v.InGame, true, "in the game");
                v = p.Add(t + 170, Host("03:44:55", "77056"), 0, 1 << 30, 100); if (v.PerMinute > 250) throw new Exception($"2,700 at once were taken for speed: {v.PerMinute:0} a minute"); Is(v.At.Done, 3108.0, "done, with those at once");
                p.Add(t + 270, Host("03:46:30", "77056"), 0, 1 << 30, 100); Is(CompileProgress.Now, null, "nothing made for 90 s"); p.Add(t + 275, Host("03:46:35", "77000"), 0, 1 << 30, 100); if (CompileProgress.Now == null) throw new Exception("it goes on, and is not shown");
                using var q = new CompileProgress("Beer 1.0", "", "", (CacheWatch)null, null); q.Add(t, "running", 0, 5 << 20, 100); Is(ReferenceEquals(CompileProgress.Now, q), false, "a few shaders of a game that has them"); q.Add(t + 30, "running", 0, 40 << 20, 100); Is(ReferenceEquals(CompileProgress.Now, q), true, "many, with no count");
            });
            step("compiling: a line with several counts, and how much of the work is done (Hustler's own lines)", () =>
            {
                string Line(int made, int work) => $"\u001b[2m2026-12-24T20:55:44.684736Z\u001b[0m \u001b[32m INFO\u001b[0m \u001b[2mhustler_pc::render::prepare\u001b[0m\u001b[2m:\u001b[0m PC renderer: compiling before play: {made} of 108694 compiled in 3.5 minutes, {work} % of the work (1196160 ms expected, 1247975 on 6 threads), 2787 of 111481 were there, 0 cannot be; 126613 kept on disk; 0 found there (0 refused by the driver, 0 damaged), 15131 written (463 MiB), 0 not\n";
                using var p = new CompileProgress("Hustler", "", "", new string[0]); double t = Runner.Clock; var v = p.Add(t, "PC renderer: 55 programs are Fidelity's, 0 more could not be, 0 are being translated\n", 0, 0, 100); Is(v.At.Step, ShaderStep.Starting, "before its first count");
                foreach (var (min, made, work) in new[] { (0.2, 30, 0), (3.5, 15131, 15), (3.7, 15155, 16), (3.8, 15182, 16), (8.2, 16506, 30) }) v = p.Add(t + 60 * min, Line(made, work), 0, 0, 100);
                Is(v.At.Done, 16506.0, "done"); Is(v.At.Total, 108694.0, "of"); Is(v.At.Percent, 30.0, "percent, of the work"); Is(v.MinutesLeft, null, "a time left that can't be told yet"); Is(v.PerMinute, null, "a speed of a count that jumps");
                // Two whole runs (seconds, percent of the work, seconds they took): nothing is told early, and what is told is near.
                void Run(string what, double end, params (double At, int Work)[] lines)
                {
                    using var r = new CompileProgress("Hustler", "", "", new string[0]); int told = 0;
                    foreach (var (at, work) in lines)
                    {
                        var got = r.Add(t + at, Line(1, work), 0, 0, 100).MinutesLeft; double real = (end - at) / 60; if (got != null) told++;
                        if (work < 75 ? got != null : got == null || Math.Abs(got.Value - real) > 2) throw new Exception($"{what}, {work}%: {got?.ToString("0.0") ?? "nothing"} told, {real:0.0} were left");
                    }
                    if (told < 3) throw new Exception(what + ": the time left was hardly told");
                }
                Run("12 threads", 503, (13, 0), (63, 3), (113, 6), (164, 9), (214, 12), (264, 16), (315, 19), (365, 22), (385, 26), (395, 30), (405, 38), (415, 45), (425, 50), (435, 54), (445, 60), (455, 69), (465, 78), (475, 80), (485, 81), (496, 100));
                Run("6 threads", 1116, (17, 0), (107, 6), (207, 15), (307, 19), (408, 25), (508, 31), (608, 39), (708, 48), (788, 59), (809, 60), (849, 64), (899, 69), (929, 72), (949, 74), (959, 75), (969, 76), (979, 77), (989, 78), (999, 79), (1009, 80), (1019, 81), (1029, 82), (1039, 84), (1049, 86), (1059, 89), (1069, 91), (1079, 94), (1090, 96), (1100, 98), (1110, 100));
            });
            step("compiling: it is over once it ends", () => { using (new CompileProgress("Test 1.0", "", "", new string[0])) { } Is(CompileProgress.Now, null, "going on"); });
            step("compiling: a build's own cache folder is watched from its first time, the person's AppData never", () =>
            {
                var home = Path.Combine(Lab.Cache, "selftest-" + Guid.NewGuid().ToString("N")); var away = Path.GetTempPath();
                try
                {
                    var got = Runner.ShaderFolders(new Dictionary<string, string> { ["LOCALAPPDATA"] = home, ["X_CACHE_DIR"] = Path.Combine(home, "x") }); Is(string.Join("|", got), home, "the folders"); if (!Directory.Exists(home)) throw new Exception("not made");
                    Is(Runner.ShaderFolders(new Dictionary<string, string> { ["LOCALAPPDATA"] = Path.Combine(away, "no-such-folder") }).Count, 0, "a home outside the Lab");
                }
                finally { if (Directory.Exists(home)) Directory.Delete(home, true); }
            });
            step("first test: only results of the same card, picture and upscaler, with nothing changed, stand beside it", () =>
            {
                object R(string build, double fps, string pc, string gpu = "NVIDIA GeForce RTX 5070 Ti", string height = "1440", string changes = "[]", string more = "") =>
                    Json.Parse($"{{\"pc\":\"{pc}\",\"system\":\"{Community.OwnSystem}\",\"test\":\"deck-spin\",\"save_fingerprint\":\"s\",\"width\":2560,\"height\":{height},\"upscaler\":\"dlss\",\"dlss_mode\":\"quality\",\"rr\":true,\"gpu\":\"{gpu}\",\"build_name\":\"{build}\",\"build_version\":\"1.0\",\"changes\":{changes},\"fps_median\":{U.F(fps, "0.0")},\"low_1\":20,\"runs\":1{more}}}");
                var own = R("Mine", 30, "me");
                var got = Community.LikeOwn(new[] { R("Slow", 28, "a"), R("Fast", 38, "a"), R("Fast", 40, "b"), R("OtherCard", 90, "a", "NVIDIA GeForce RTX 5090"), R("OtherSize", 60, "a", height: "1080"), R("Changed", 70, "a", changes: "[{\"setting\":\"X_A\",\"value\":\"1\"}]"), R("Waits", 99, "a", more: ",\"unconfirmed\":true"), R("Locked", 80, "a", more: ",\"timing\":\"locked\"") }, own);
                Is(string.Join(" ", got.Select(b => $"{b.Name}={U.F(b.Fps, "0")}x{b.Pcs}")), "Fast=39x2 Slow=28x1", "the builds");
                Is(Community.LikeOwn(new[] { R("Older", 28, "a"), R("Locked", 38, "a", more: ",\"timing\":\"locked\"") }, R("Mine", 30, "me", more: ",\"locked\":true,\"motion_blur\":\"off\"")).Single().Name, "Locked", "beside a locked test");
            });
        }
    }
}
