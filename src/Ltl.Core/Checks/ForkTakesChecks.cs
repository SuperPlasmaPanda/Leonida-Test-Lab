// A tester's log, 30 Dec 2026: EngineHook ended at once with "unexpected argument '--console'". The next start would have ended at
// ENGINEHOOK_DATA_DIR, which it refuses too. The words below are its own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class ForkTakesChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            step("a build's tool that is cut short is not started: Windows would open a box and wait for a click", () =>
            {
                var f = Path.Combine(Lab.Scratch, "selftest-cut-short.exe"); var b = new byte[1024]; b[0] = (byte)'M'; b[1] = (byte)'Z';
                try
                {
                    Directory.CreateDirectory(Lab.Scratch); File.WriteAllBytes(f, b[..20]); Must(!U.Starts(f), "20 bytes");
                    File.WriteAllBytes(f, b); Must(!U.Starts(f), "no program behind its first letters");
                    if (OperatingSystem.IsWindows()) Must(U.Run(f, "").StartsWith("error: selftest-cut-short.exe is not a whole program"), "said why");
                    b[60] = 128; b[128] = (byte)'P'; b[129] = (byte)'E'; File.WriteAllBytes(f, b); Must(U.Starts(f), "a whole one");
                }
                finally { File.Delete(f); }
            });
            step("reported bug: a warm-up runs without the build's own cap, as the timed run after it, and its overlay says what it is (Vodka Continued)", () =>
            {
                var f = Path.Combine(Lab.Scratch, "selftest-warm-cap" + (OperatingSystem.IsWindows() ? ".exe" : ""));
                try
                {
                    Directory.CreateDirectory(Lab.Scratch); File.WriteAllBytes(f, Encoding.ASCII.GetBytes("MZ\0LARP_FRAME_RATE\0unlimited\0LARP_VSYNC\0").Concat(new byte[1 << 20]).ToArray());
                    string given(string label) { var env = new Dictionary<string, string> { ["LARP_FRAME_RATE"] = "60", ["LARP_MAX_FPS"] = "60" }; Runner.CapsGivenTo(label, "LARP_", f, env, null); return string.Join(" ", env.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value)); }
                    Must(given("a-1.0-r1").Contains("LARP_FRAME_RATE=1000") && !given("a-1.0-r1").Contains("=60"), "the timed run: " + given("a-1.0-r1"));
                    Must(given("a-1.0-warm") == given("a-1.0-r1"), "the warm-up: " + given("a-1.0-warm"));
                    Must(OverlayMath.Named("a-1.0-warm", "City 19 of 67 s") == "Warm-up: City 19 of 67 s" && OverlayMath.Named("a-1.0-r1", "City 19 of 67 s") == "City 19 of 67 s", "the overlay");
                }
                finally { File.Delete(f); }
            });
            step("reported bug: a fork is only given the start options and the save folder setting it knows (EngineHook)", () =>
            {
                const string refuses = "Runs a title\n\nUsage: enginehook.exe run --execute <EXE> [-- <TITLE_ARGS>...]\n\nOptions:\n      --strict\n      --execute\n  -h, --help\n";
                const string knows = "Usage: larp.exe run [OPTIONS] <EXE>\n\nOptions:\n      --execute\n      --console <CONSOLE>\n";
                Must(ForkTakes.InHelp(refuses) == false && ForkTakes.InHelp(knows) == true, "read from the help");
                foreach (var unclear in new[] { null, "", "error: not started", "Usage: larp.exe <COMMAND>\n  run\n", "error: unexpected argument '--help' found\nUsage: larp.exe run <EXE>" }) Must(ForkTakes.InHelp(unclear) == null, "no answer in: " + unclear);

                var root = Path.Combine(Lab.Scratch, "selftest-fork-takes"); if (Directory.Exists(root)) Directory.Delete(root, true);
                try
                {
                    string program(string name, string words, string help)
                    {
                        var dir = Path.Combine(root, name); Directory.CreateDirectory(dir); var f = Path.Combine(dir, name + (OperatingSystem.IsWindows() ? ".exe" : ""));
                        var text = (OperatingSystem.IsWindows() ? "MZ" : "#!/bin/sh\ncat <<'END'\n" + help + "END\nexit 0\n") + "\0" + words + "\0"; File.WriteAllBytes(f, Encoding.ASCII.GetBytes(text).Concat(new byte[1 << 20]).ToArray());
                        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(f, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                        return f;
                    }
                    Engine kin(string name, string env) => new Engine { Name = name, Shown = name, Exe = name, Exes = new[] { name }, Env = env, Console = true, VictoryKin = true, Run = Engine.Victory.Run };
                    var hook = program("hooked", "ENGINEHOOK_DATA_DIR is no longer read: ENGINEHOOK_HOME names the whole data folder enginehook-settings.ini fps_cap uncapped first_start upscaler internal_resolution render_scale 1440p perf_overlay title. motion_blur ENGINEHOOK_FULLSCREEN The title's own arguments, after `--`", refuses); var hooked = kin("hooked", "ENGINEHOOK_");
                    var other = program("usual", "LARP_DATA_DIR", knows); var usual = kin("usual", "LARP_");
                    KnownBuild build(string exe) => new KnownBuild { Name = "selftest-" + Path.GetFileName(exe), Dir = Path.GetDirectoryName(exe), Exe = exe, Args = "", Settings = new string[0] };
                    var from = new Dictionary<string, string> { ["PATH"] = Environment.GetEnvironmentVariable("PATH") };
                    // (a made-up program can't be started on Windows, so its answer is written down for it there)
                    if (OperatingSystem.IsWindows()) foreach (var (f, takes) in new[] { (hook, "0"), (other, "1") }) { var fi = new FileInfo(f); Directory.CreateDirectory(Lab.AppDir); File.AppendAllText(Path.Combine(Lab.AppDir, "takes-console.txt"), $"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{takes}\r\n"); }

                    var play = GameStart.Of(build(hook), StartFor.Play, "series-x", from, false, () => "DP-1", hooked); var warm = GameStart.Of(build(hook), StartFor.WarmUp, null, from, false, () => "DP-1", hooked);
                    Must(!play.Args.Contains("--console") && play.Args.Contains("--execute"), "Play: " + play.Args);
                    foreach (var g in new[] { play, warm }) Must(!g.Env.ContainsKey("ENGINEHOOK_DATA_DIR") && !g.Env.ContainsKey("ENGINEHOOK_HOME") && g.Env["ENGINEHOOK_CACHE_DIR"] == Path.Combine(g.Cache, "hooked"), "its folders: " + string.Join(" ", g.Passed()));
                    var same = GameStart.Of(build(other), StartFor.Play, "series-x", from, false, () => "DP-1", usual);
                    Must(same.Args.Contains("--console series-x") && same.Env["LARP_DATA_DIR"] == Lab.MySave && !same.Env.ContainsKey("LARP_CACHE_DIR"), "a fork that knows them: " + same.Args + " " + string.Join(" ", same.Passed()));

                    // a test: a copy of the save where it looks for it, and the same shaders as Play
                    var save = Path.Combine(root, "save"); Directory.CreateDirectory(Path.Combine(save, "7952987A", "saves")); File.WriteAllText(Path.Combine(save, "7952987A", "saves", "x"), "1");
                    var env = new Dictionary<string, string> { ["ENGINEHOOK_DATA_DIR"] = save }; ForkTakes.Home(hooked, hook, env, save, play.Cache);
                    Must(!env.ContainsKey("ENGINEHOOK_DATA_DIR") && File.Exists(Path.Combine(env["ENGINEHOOK_HOME"], "saves", "7952987A", "saves", "x")) && env["ENGINEHOOK_CACHE_DIR"] == play.Env["ENGINEHOOK_CACHE_DIR"], "a test: " + string.Join(" ", env));
                    Must(File.ReadAllText(Path.Combine(env["ENGINEHOOK_HOME"], "enginehook-settings.ini")) is var file && file == "fps_cap = uncapped\nperf_overlay = off\ninternal_resolution = first_start\nupscaler = first_start\nrender_scale = first_start\ntitle.motion_blur = Off\n", "its settings in a test: " + file);
                    Must(env["ENGINEHOOK_FULLSCREEN"] == "1", "a test opens in a window");
                    // what the test asks for, in the file's own words; a value it doesn't have is left to it (one it doesn't know voids the file)
                    var asks = new Dictionary<string, string> { ["ENGINEHOOK_RESOLUTION"] = "2560x1440", ["ENGINEHOOK_UPSCALER"] = "dlss", ["ENGINEHOOK_RENDER_SCALE"] = "0.6667", ["ENGINEHOOK_HDR"] = "1", ["ENGINEHOOK_FULLSCREEN"] = "0" }; ForkTakes.Home(hooked, hook, asks, save, play.Cache, "on");
                    file = File.ReadAllText(Path.Combine(asks["ENGINEHOOK_HOME"], "enginehook-settings.ini")); Must(file == "fps_cap = uncapped\nperf_overlay = off\ninternal_resolution = 1440p\nupscaler = first_start\nrender_scale = 67\ntitle.motion_blur = On\n" && asks["ENGINEHOOK_FULLSCREEN"] == "0", "what the test asks for: " + file);
                    asks["ENGINEHOOK_RESOLUTION"] = "3840x2160"; asks["ENGINEHOOK_UPSCALER"] = "fsr"; asks["ENGINEHOOK_RENDER_SCALE"] = "0.9"; ForkTakes.Home(hooked, hook, asks, save, play.Cache);
                    file = File.ReadAllText(Path.Combine(asks["ENGINEHOOK_HOME"], "enginehook-settings.ini")); Must(file.Contains("internal_resolution = first_start\nupscaler = fsr\nrender_scale = first_start\n"), "a size and a scale it does not have: " + file);
                    // rows the test itself names: first, in place of the Lab's own of that name, and not handed to the program
                    asks["ENGINEHOOK_ROWS"] = "defaults = 2; upscaler = dlss;dlss_model=m; "; ForkTakes.Home(hooked, hook, asks, save, play.Cache);
                    file = File.ReadAllText(Path.Combine(asks["ENGINEHOOK_HOME"], "enginehook-settings.ini")); Must(file == "defaults = 2\nupscaler = dlss\ndlss_model=m\nfps_cap = uncapped\nperf_overlay = off\ninternal_resolution = first_start\nrender_scale = first_start\ntitle.motion_blur = Off\n" && !asks.ContainsKey("ENGINEHOOK_ROWS"), "rows of the test's own: " + file);
                    Must(ForkTakes.Offers(hooked, hook, "ENGINEHOOK_RENDER_SCALE") && !ForkTakes.Offers(hooked, hook, "ENGINEHOOK_MAGIC") && !ForkTakes.Offers(usual, other, "LARP_RENDER_SCALE"), "what the settings for every build can reach");
                    // without the game's own argument it can start itself anew after its start screens, and the test has to begin again
                    foreach (var g in new[] { GameStart.Of(build(hook), StartFor.Play, "series-x", from, true, () => "DP-1", hooked).Args, hooked.Args(null, StraightIn.PastVideos(hooked, hook, new List<string>())) }) Must(g.TrimEnd().EndsWith("-- " + StraightIn.Argument), "past its videos: " + g);
                    // shaders its own launcher made already: used where they are, by all three, unless the Lab's set is the fuller one (4.0.4 made them again)
                    string Uses(StartFor what) => GameStart.Of(build(hook), what, what == StartFor.Play ? "series-x" : null, from, false, () => "DP-1", hooked).Env["ENGINEHOOK_CACHE_DIR"]; string At(string dir, int bytes) { Directory.CreateDirectory(Path.Combine(dir, "p2")); File.WriteAllBytes(Path.Combine(dir, "p2", "pack"), new byte[bytes]); return dir; }
                    string beside = Path.GetDirectoryName(hook), ours = play.Env["ENGINEHOOK_CACHE_DIR"], theirs = At(Path.Combine(beside, "data", "cache"), 900), toml = Path.Combine(beside, "enginehook.toml"); if (Directory.Exists(ours)) Directory.Delete(ours, true);
                    env = new Dictionary<string, string>(); ForkTakes.Home(hooked, hook, env, save, play.Cache); Must(Uses(StartFor.Play) == theirs && Uses(StartFor.WarmUp) == theirs && env["ENGINEHOOK_CACHE_DIR"] == theirs, "its finished shaders are made again: " + Uses(StartFor.Play));
                    At(ours, 100); Must(Uses(StartFor.Play) == theirs, "a set stopped halfway is used"); At(ours, 1000); Must(Uses(StartFor.Play) == ours, "the Lab's fuller set is left");
                    var moved = At(Path.Combine(root, "elsewhere", "cache"), 5000); File.WriteAllText(toml, "cache_dir = 'no'\n[paths]\n# data_dir = 'no'\ndata_dir = '" + Path.GetDirectoryName(moved) + "' # mine\n[other]\ncache_dir = 'no'\n"); Must(Uses(StartFor.Play) == moved, "a data folder named in its toml: " + Uses(StartFor.Play));
                    File.WriteAllText(toml, "[paths]\ndata_dir = 'no'\ncache_dir = \"" + moved.Replace("\\", "\\\\") + "\"\n"); Must(Uses(StartFor.Play) == moved, "a cache folder named in its toml: " + Uses(StartFor.Play)); Directory.Delete(ours, true);
                    env = new Dictionary<string, string> { ["LARP_DATA_DIR"] = save }; ForkTakes.Home(usual, other, env, save, play.Cache); Must(env.Count == 1 && env["LARP_DATA_DIR"] == save, "a fork that takes the save folder: " + string.Join(" ", env));
                }
                finally { try { Directory.Delete(root, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            });
        }
    }
}
