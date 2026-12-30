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
                    var hook = program("hooked", "ENGINEHOOK_DATA_DIR is no longer read: ENGINEHOOK_HOME names the whole data folder enginehook-settings.ini fps_cap uncapped first_start upscaler", refuses); var hooked = kin("hooked", "ENGINEHOOK_");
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
                    Must(File.ReadAllText(Path.Combine(env["ENGINEHOOK_HOME"], "enginehook-settings.ini")) == "fps_cap = uncapped\nupscaler = first_start\n", "a test is held at its own 60 fps");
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
