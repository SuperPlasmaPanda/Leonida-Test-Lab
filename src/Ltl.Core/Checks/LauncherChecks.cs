// Checks of how a build's own launcher is read: run in a copy with a stand-in for the game (LauncherCopy.cs), asked
// (LauncherAsk.cs), or read as text (LauncherText.cs); and which program and start file of a build are taken.
// Run by --selftest and --regression. The start files are made up after those of real builds.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class LauncherChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
        static void InFolder(Action<string> work)
        {
            var root = Path.Combine(Path.GetTempPath(), "ltl-launcher-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            try { work(root); } finally { Directory.Delete(root, true); }
        }
        static string Put(string root, string name, string text) { var f = Path.Combine(root, Paths.Local(name)); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); return f; }
        static byte[] Words(params string[] w) => Encoding.ASCII.GetBytes(string.Join("\0", w));
        // (a made-up VIctory fork's program: the start of a Linux one, which Windows does not look at)
        internal static string Program(string root, string name, params string[] more)
        {
            var b = new byte[(1 << 20) + 4096]; b[0] = 0x7F; b[1] = (byte)'E'; b[2] = (byte)'L'; b[3] = (byte)'F'; b[16] = 2; Words(new[] { "run --execute", "NEWGAME_GAME_DIR" }.Concat(more).ToArray()).CopyTo(b, 4096);
            var f = Path.Combine(root, Paths.Local(name) + (OperatingSystem.IsWindows() ? ".exe" : "")); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, b);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(f, (UnixFileMode)0b111_101_101);
            return f;
        }

        internal static void Run(Action<string, Action> step, List<string> log)
        {
            step("a launcher's text: only what a plain start surely sets is taken", () =>
            {
                void Is(string name, string text, string lines, string unsure)
                {
                    var t = LauncherText.Of(text, Path.Combine(Path.GetTempPath(), name), "NEWGAME_"); string a = string.Join(" ", t.Lines), b = string.Join(" ", t.Unsure);
                    Must(a == lines && b == unsure, $"{name}: \"{a}\" and unsure \"{b}\", not \"{lines}\" and \"{unsure}\"");
                }
                // (Sauce: HDR only for who asks, switches for one card only, a line that is only shown)
                Is("a.ps1", "param([switch]$Hdr, [switch]$SeriesS)\n$env:NEWGAME_TRAINER = '1'\nif ($Hdr) { $env:NEWGAME_HDR = '1' }\n$card = (Get-CimInstance Win32_VideoController).Name\nif ($card -match 'RX 7') {\n  $env:NEWGAME_FAST_FP = 'safe'\n}\n# $env:NEWGAME_NOTE = '1'\nWrite-Host \"set `$env:NEWGAME_SHOWN = '1' for more\"\n", "NEWGAME_TRAINER=1", "NEWGAME_FAST_FP");
                Is("b.ps1", "if (-not $env:NEWGAME_WAIT) { $env:NEWGAME_WAIT = '8' } else { $env:NEWGAME_WAIT = '9' }\n$env:NEWGAME_OLD = '1'\n$env:NEWGAME_OLD = ''\n$env:NEWGAME_CORES = [Environment]::ProcessorCount\n$env:NEWGAME_GAME_DIR = 'D:\\g'\nexit 0\n$env:NEWGAME_LATE = '1'\n", "NEWGAME_WAIT=8", "NEWGAME_CORES");
                Is("c.cmd", "@echo off\r\nrem set NEWGAME_NOTE=1\r\necho set NEWGAME_SHOWN=1\r\nif not defined NEWGAME_WAIT set \"NEWGAME_WAIT=8\"\r\nif \"%~1\"==\"-debug\" set NEWGAME_DEBUG=1\r\nset NEWGAME_RR=on\r\n", "NEWGAME_WAIT=8 NEWGAME_RR=on", "");
                // (brackets on one line, a chain of else ifs, a bracket that ends with its last command)
                Is("e.cmd", "if \"1\"==\"1\" (set NEWGAME_A=1) else (set NEWGAME_A=2)\r\nif \"1\"==\"2\" (set NEWGAME_B=1 & set NEWGAME_C=1) else (set \"NEWGAME_B=(2)\" & set NEWGAME_D=4)\r\nset NEWGAME_E=5\r\n", "NEWGAME_A=1 NEWGAME_B=(2) NEWGAME_D=4 NEWGAME_E=5", "");
                Is("f.cmd", "if \"1\"==\"1\" (\r\n  set NEWGAME_A=1\r\n) else if \"1\"==\"2\" (\r\n  set NEWGAME_A=2\r\n) else (\r\n  set NEWGAME_A=3\r\n)\r\nif \"1\"==\"2\" (\r\n  set NEWGAME_B=1)\r\nset NEWGAME_C=1\r\n", "NEWGAME_A=1 NEWGAME_C=1", "");
                // (what comes after || or a search, a menu's answer, a part called by its name)
                Is("g.cmd", "cd /d \"%~dp0\" || exit /b 1\r\nwhere foo >nul 2>&1 || set NEWGAME_A=1\r\ntasklist | find \"x\" >nul && set NEWGAME_B=1\r\nset NEWGAME_C=1 2>nul\r\necho a & if \"1\"==\"1\" (set NEWGAME_D=1)\r\n", "NEWGAME_C=1 NEWGAME_D=1", "NEWGAME_A NEWGAME_B");
                Is("h.cmd", "set NEWGAME_Z=1\r\ncall :card\r\nchoice /c 12\r\nif errorlevel 2 set NEWGAME_A=1\r\ngoto run\r\n:card\r\nset NEWGAME_Z=2\r\nset NEWGAME_Y=2\r\nexit /b\r\n:run\r\nset NEWGAME_R=1\r\n", "NEWGAME_R=1", "NEWGAME_Z NEWGAME_Y NEWGAME_A");
                Is("i.ps1", "$env:NEWGAME_A = 'x'\n$env:NEWGAME_A += ',y'\n$env:NEWGAME_B += $unknown\n", "NEWGAME_A=x,y", "NEWGAME_B");
                Is("d.sh", "#!/bin/sh\n# export NEWGAME_NOTE=1\nexport NEWGAME_RR=on\nexport NEWGAME_WAIT=\"${NEWGAME_WAIT:-8}\"\n", "NEWGAME_RR=on NEWGAME_WAIT=8", "");
            });
            step("the start file for the test's console is taken, and none that does something else", () => InFolder(root =>
            {
                var ps1 = Put(root, "bin/launch.ps1", "$env:NEWGAME_A = '1'\n"); string to(string more) => "@echo off\r\npowershell -File \"%~dp0bin\\launch.ps1\"" + more + " %*\r\npause\r\n";
                Put(root, "ask.cmd", to(" -ChooseCache")); Put(root, "play-safe.cmd", to(" -Safe")); Must(Runner.CmdFor(ps1, root, "series-x") == null, "a start file with every option off, or that asks something, is run");
                Put(root, "s.cmd", to(" -SeriesS")); Put(root, "series-x.cmd", to(""));
                string of(string console) => Path.GetFileName(Runner.CmdFor(ps1, root, console)); Must(of("series-x") == "series-x.cmd" && of("series-s") == "s.cmd", of("series-x") + " for X, " + of("series-s") + " for S");
                var plain = Put(root, "run-a.bat", "rem --console series-x is not used\r\nlarp.exe run --execute --console series-s\r\n"); var over = Put(root, "run-a-fast.bat", "call \"%~dp0run-a.bat\" %*\r\n");
                Must(Runner.OtherConsole(plain, "series-x") && Runner.OtherConsole(over, "series-x") && !Runner.OtherConsole(over, "series-s"), "the console a start file hands on is not seen");
            }));
            step("a build's start file is run in a copy, and the player's folder stays as it was", () =>
            {
                foreach (var l in new[] { "<\"%~dp0game-dir.txt\"", "\"$here/game-dir.txt\"", "'game-dir.txt'" }) Must(LauncherCopy.GameFile.Match(l).Groups[1].Value == "game-dir.txt", "no game folder file seen in " + l);
                Must(!LauncherCopy.GameFile.IsMatch("mygame-dir.txt"), "another file is taken for the game folder's");
                if (LauncherCopy.Missing() is string missing) { if (File.Exists(LauncherCopy.Tool)) throw new Exception(missing); log?.Add("left out, not checked: a build's start file is run in a copy: " + missing); return; }   // (a build of the Lab without its tools)
                InFolder(root =>
                {
                    bool win = OperatingSystem.IsWindows(); var game = Program(root, "bin/newgame"); var name = Path.GetFileName(game);
                    // (another call of the program first, as Sauce's prewarm; a game folder asked for by a file; a log and a setting written)
                    var start = win ? Put(root, "play.cmd", "@echo off\r\nset /p NEWGAME_GAME_DIR=<\"%~dp0game-dir.txt\"\r\nif \"%NEWGAME_GAME_DIR%\"==\"\" exit /b 1\r\necho used> \"%~dp0used.txt\"\r\nset NEWGAME_RR=on\r\nset \"NEWGAME_REPLACE=%~dp0bin\\new\"\r\n\"%~dp0bin\\" + name + "\" prewarm\r\n\"%~dp0bin\\" + name + "\" run \"%NEWGAME_GAME_DIR%\\game_scarlett_master.exe\" --execute --console series-x --mods \"\"\r\n")
                        : Put(root, "play.sh", "#!/bin/sh\nhere=\"$(cd \"$(dirname \"$0\")\" && pwd)\"\nread -r NEWGAME_GAME_DIR < \"$here/game-dir.txt\" || exit 1\nexport NEWGAME_GAME_DIR NEWGAME_RR=on NEWGAME_REPLACE=\"$here/bin/new\"\necho used > \"$here/used.txt\"\n\"$here/bin/" + name + "\" prewarm\n\"$here/bin/" + name + "\" run \"$NEWGAME_GAME_DIR/game_scarlett_master.exe\" --execute --console series-x\n");
                    var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f).ToArray();
                    using (var copy = new LauncherCopy(root))
                    {
                        copy.NameGame(Path.Combine(root, "the game")); var at = copy.InCopy(start);
                        var ask = new ProcessStartInfo(win ? "cmd.exe" : "/bin/sh") { WorkingDirectory = Path.GetDirectoryName(at), UseShellExecute = false, CreateNoWindow = true }; if (win) ask.ArgumentList.Add("/c"); ask.ArgumentList.Add(at);
                        using (var p = Process.Start(ask)) { if (!p.WaitForExit(30000)) { p.Kill(true); throw new Exception("the start file did not end"); } }
                        var calls = copy.NewCalls(); Must(calls.Count == 2 && !LauncherCopy.StartsGame(calls[0].Args, true) && LauncherCopy.StartsGame(calls[1].Args, true), calls.Count + " calls noted: " + string.Join("; ", calls.Select(c => string.Join(" ", c.Args))));
                        Must(calls[1].Exe == game && calls[1].Args[1].StartsWith(Path.Combine(root, "the game")), "started " + calls[1].Exe + " with " + string.Join(" ", calls[1].Args));
                        Must(calls[1].Env.Contains("NEWGAME_RR=on") && calls[1].Env.Contains("NEWGAME_REPLACE=" + Path.Combine(root, "bin", "new")), "its settings: " + string.Join(" ", calls[1].Env.Where(e => e.StartsWith("NEWGAME_"))));
                    }
                    Must(Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f).SequenceEqual(before), "a file was made in the player's folder");
                    Must(!Directory.Exists(Path.Combine(Lab.Cache, "Launcher copy")), "the copy was left behind");
                });
            });
            step("a launcher that tells its settings is understood", () => InFolder(root =>
            {
                var exe = Program(root, "newgame"); string q(string s) => s.Replace("\\", "\\\\");
                var c = LauncherAsk.Read("note\n{\"localWarm\":{\"program\":\"" + q(exe) + "\",\"cwd\":\"" + q(root) + "\",\"args\":[\"run\",\"--execute\",\"--console\",\"series-x\"],\"env\":{\"NEWGAME_RR\":\"on\",\"NEWGAME_OLD\":null}}}", root);
                Must(c.Exe == exe && c.Args.Length == 4 && c.Env.SequenceEqual(new[] { "NEWGAME_RR=on" }), string.Join(" ", c.Env));
                bool refused = false; try { LauncherAsk.Read("{\"localWarm\":{\"program\":\"" + q(exe) + "\"}}", Path.Combine(root, "other")); } catch (Exception) { refused = true; } Must(refused, "another build's settings are taken");
                // (each fork of that launcher has a folder of settings in the player's profile: the one that names this build)
                string build = Path.Combine(root, "builds", "one"), a = Path.Combine(root, "p1"), b = Path.Combine(root, "p2");
                Put(root, "p1/launcher-config.json", "{\"exe\":\"" + q(Path.Combine(root, "builds", "one more", "x")) + "\"}"); Put(root, "p2/launcher-config.json", "{\"exe\":\"" + q(Path.Combine(build, "x")) + "\"}");
                Must(LauncherAsk.SettingsFolder(Path.Combine(build, "launcher"), build, new[] { a, b }) == b, "another build's folder of settings is taken");
            }));
            step("a launcher is not taken for the game, and a setting's name is found among others", () =>
            {
                string p(params string[] w) => Engine.PrefixIn(Words(w));
                Must(p("--execute", "NEWGAME_GAME_DIR") == "NEWGAME_", "a plain program");
                Must(p("--execute", "NEWGAME_GAME_DIR", "WebView2") == "" && p("--execute", "NEWGAME_GAME_DIR", "egui") == "", "a launcher's window is taken for the game");
                Must(p("--execute", "NEWGAME_GAME_DIR", "WebView2", "VirtualAlloc2") == "NEWGAME_", "a game's program with a window of settings is not taken");
                Must(p("--execute", "NEWGAME_CACHE_DIRNEWGAME_GAME_DIRNEWGAME_ALLOW", "NEWGAME_RR", "NEWGAME_HDR", "NEWGAME_LOG") == "NEWGAME_", "names that lie end to end: " + p("--execute", "NEWGAME_CACHE_DIRNEWGAME_GAME_DIRNEWGAME_ALLOW", "NEWGAME_RR", "NEWGAME_HDR", "NEWGAME_LOG"));
                Must(p("NEWGAME_GAME_DIR") == "", "a program that starts no game");
            });
            step("the build's program made for this PC's processor is taken", () => InFolder(root =>
            {
                string has(string maker, int family, bool avx512, bool vnni) => string.Join(" ", Processor.For(maker, family, avx512, vnni, true));
                Must(has("AuthenticAMD", 26, true, true) == "znver5 avx2" && has("AuthenticAMD", 25, true, true) == "avx2" && has("GenuineIntel", 6, false, true) == "alderlake avx2" && has("GenuineIntel", 6, false, false) == "avx2", "the processors' kinds");
                Must(Processor.Family(0x00B40F40) == 26 && Processor.Family(0x000B06F2) == 6, "the family");
                var exe = Program(root, "newgame"); var z = Program(root, "newgame-znver5"); var now = File.GetLastWriteTimeUtc(exe);
                Must(Engine.ForProcessor(exe, new[] { "znver5", "avx2" }) == z && Engine.ForProcessor(exe, new[] { "avx2" }) == exe, "the wrong program");
                File.SetLastWriteTimeUtc(z, now.AddDays(-9)); Must(Engine.ForProcessor(exe, new[] { "znver5" }) == exe, "one left from an older version is taken");
            }));
            step("a build's own settings file is handed on as a copy", () => InFolder(root =>
            {
                var exe = Program(root, "bin/newgame", "NEWGAME_CONFIG", "new.toml"); var f = Put(root, "new.toml", "fps = 60\nbackground_fps = 30\n"); Put(root, "other.toml", "");
                Func<string, bool> knows = w => w == "NEWGAME_CONFIG" || w == "new.toml"; Must(BuildConfig.Of(exe, root, "NEWGAME_", knows) == f, "not found"); Must(BuildConfig.Of(exe, root, "NEWGAME_", w => w == "new.toml") == null, "taken for a program that does not read one");
                var copy = BuildConfig.CopyFor(f, Path.Combine(root, "test")); Must(copy != f && File.ReadAllLines(copy).SequenceEqual(new[] { "fps = 60" }), string.Join("; ", File.ReadAllLines(copy)));
            }));
            step("a launcher's --config gets the copy also where the Lab's folder has spaces in its name", () =>
            {
                foreach (var (args, to, want) in new[] { ("--play --config new.toml --x 1", "/a b/new.toml", "--play|--config|" + U.Quote("/a b/new.toml") + "|--x|1"), ("--config=new.toml", "/a b/new.toml", "--config=" + U.Quote("/a b/new.toml")), ("--config \"my own.toml\" --x", "/a/new.toml", "--config|/a/new.toml|--x"), ("--config gone.toml", null, "--config|gone.toml") })
                { var said = BuildConfig.InArgs(args, _ => to, out var with); var got = string.Join("|", said.Split(' ').Select(x => BuildConfig.Said(x, with))); Must(got == want, got); }
            });
            step("frame generation counts as on only where a file surely turns it on", () =>
            {
                string says(params (string File, string Value)[] files) => SettingsStudy.FrameGeneration(SettingsStudy.Rows("NEWGAME_", new[] { "NEWGAME_FRAME_GENERATION" }, files.Select(x => new SettingsStudy.Found { File = x.File, Key = "frame_generation", Value = x.Value }))[0]);
                foreach (var on in new[] { "2x", "on", "1", "true", "FSR 2x", "4x" }) Must(says(("a.ini", on)).Contains("ships with frame generation on"), on + " is not on");
                foreach (var no in new[] { "default", "auto", "Off while frame generation runs.", "off" }) Must(!says(("a.ini", no)).Contains("ships with"), no + " is on");
                Must(says(("bin/presets/High End.ini", "2x"), ("a.ini", "off")) is var s && !s.Contains("ships with") && s.Contains("presets turn it on (High End)"), "a preset nobody picked is on");
            });
            step("the shader commands of more builds are known, called as their help says", () =>
            {
                string args(string c, string help) => Runner.PrepArgs(c, help, () => null, () => new[] { "G/shaders.rpf", "G/game.exe" });
                Must(args("precompile", "Usage: enginehook.exe precompile <EXE>\n\nArguments:\n  <EXE>  The title executable\n") == "precompile \"G/game.exe\"", args("precompile", "Usage: enginehook.exe precompile <EXE>\n"));
                Must(args("precompile", "Usage: larp.exe precompile --title <TITLE>\n") == "precompile", "an option's value taken for the game");
                Must(Runner.Refused(2, "error: the following required arguments were not provided:\n  <EXE>\n\nFor more information, try '--help'.") && !Runner.Refused(1, "error: no room") && !Runner.Refused(2, "error: no room"), "refused");
                Must(args("prewarm", "Usage: larp.exe prewarm [OPTIONS]\n\nOptions:\n      --scan <SCAN>\n") == "prewarm --scan \"G/shaders.rpf\"", args("prewarm", "Usage: larp.exe prewarm [OPTIONS]\n\nOptions:\n      --scan <SCAN>\n"));
            });
        }
    }
}
