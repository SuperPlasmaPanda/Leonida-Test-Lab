// Checks of the builds that are the game's own program made for Windows (Hustler.cs): on a made-up build, its names changed too, so
// nothing goes by the name of one build. No game file is needed. Run by --selftest and --regression.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class HustlerChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
        // A program with one section, as Windows' headers say it.
        static byte[] Program(string section, string contents, uint size)
        {
            var b = new byte[2048]; void U32(int at, uint v) => BitConverter.GetBytes(v).CopyTo(b, at);
            b[0] = (byte)'M'; b[1] = (byte)'Z'; U32(60, 128); U32(128, 0x4550); U32(134, 1); U32(148, 240); U32(152 + 56, size);
            Encoding.ASCII.GetBytes(section).CopyTo(b, 392); U32(392 + 16, 1024); U32(392 + 20, 1024); Encoding.ASCII.GetBytes(contents).CopyTo(b, 1024); return b;
        }
        // The made-up build: START.cmd and its settings on top, the program and its library in bin. Its program's path.
        internal static string Build(string root, string name = "newgame", string env = "NEWG_")
        {
            var bin = Path.Combine(root, "bin"); Directory.CreateDirectory(Path.Combine(bin, "D3D12")); var exe = Path.Combine(bin, name + ".exe");
            File.WriteAllBytes(exe, Program(".pcdata", "HUSTLER2\0\0" + name + "_game.dll\0", 185020416));
            File.WriteAllText(Path.Combine(bin, name + "_game.dll"), string.Join("\0", new[] { "GAME_DIR", "DATA_DIR", "SKIP_BINK", "PC_RENDER_COMPILE", "VSYNC", "FRAME_RATE", "INPUT_SCRIPT" }.Select(k => env + k)) + "\0render.pack");
            File.WriteAllText(Path.Combine(bin, "other.dll"), "OTHER_GAME_DIR"); foreach (var part in new[] { "render.pack", "render.pipelines" }) File.WriteAllText(Path.Combine(bin, part), ""); File.WriteAllText(Path.Combine(bin, "D3D12", "D3D12Core.dll"), "");
            return exe;
        }
        // The same, as a download without its program (own), and as the build's own tool left it (made).
        internal static void Unready(string own, string made)
        {
            var from = Path.GetDirectoryName(Build(Path.Combine(made, "x"))); File.AppendAllText(Path.Combine(from, "newgame_game.dll"), "\0NEWG_PC_RENDER_PREPARE\0created.bin"); File.Delete(Path.Combine(from, "render.pipelines"));
            Directory.CreateDirectory(own); File.Copy(Path.Combine(from, "newgame_game.dll"), Path.Combine(own, "newgame_game.dll")); File.WriteAllText(Path.Combine(own, "maker.exe"), "pc-program\0newgame_game.dll");
            Directory.CreateDirectory(Path.Combine(made, "D3D12")); foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Move(f, Path.Combine(made, Path.GetRelativePath(from, f))); Directory.Delete(Path.Combine(made, "x"), true);
        }
        static void InFolder(Action<string> work)
        {
            var root = Path.Combine(Path.GetTempPath(), "ltl-own-program-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            try { work(root); } finally { Hustler.TakeBack(); Directory.Delete(root, true); }
        }

        internal static void Run(Action<string, Action> step)
        {
            step("the game's own program made for Windows is known by what it is, whatever its names", () => InFolder(root =>
            {
                var exe = Build(root); var kind = Engine.OfExe(exe);
                Must(kind != null && kind.OwnProgram && kind.Env == "NEWG_" && kind.Exe == "newgame.exe" && Engine.IsGame(exe) && ReferenceEquals(kind, Engine.OfExe(exe)), "not known: " + kind?.Env);
                Must(Engine.ProcNames.Contains("newgame"), "its process is not taken for a game"); Must(ExeWords.Has(exe, "NEWG_VSYNC", true) && !ExeWords.Has(exe, "NEWG_NOTHING", true), "its settings are not read from its library");
                Must(kind.Args(null, new[] { "-skipToIIS", "-x" }) == "-skipToIIS -x", "its arguments: " + kind.Args(null, new[] { "-skipToIIS", "-x" }));
                Must(Hustler.Lacks(exe, warmUp: true) == null, "said to lack a part"); var list = Path.Combine(root, "bin", "render.pipelines"); File.Delete(list);
                Must(Hustler.Lacks(exe) == null && Hustler.Lacks(exe, warmUp: true)?.StartsWith("render.pipelines is not in ") == true, "without its list it plays, and has no warm-up: " + Hustler.Lacks(exe));
                File.WriteAllText(list + ".zlib", ""); Must(Hustler.Lacks(exe, warmUp: true) == null, "its packed list is not seen"); File.Delete(list + ".zlib"); File.WriteAllText(list, "");
                File.Delete(Path.Combine(root, "bin", "render.pack")); Must(Hustler.Lacks(exe)?.StartsWith("render.pack is not in ") == true, "a part that is missing: " + Hustler.Lacks(exe));
                File.Delete(Path.Combine(root, "bin", "render.pipelines")); File.Delete(Path.Combine(root, "bin", "D3D12", "D3D12Core.dll"));
                Must(Hustler.Lacks(exe).StartsWith($"render.pack, render.pipelines and {Path.Combine("D3D12", "D3D12Core.dll")} are not in "), "all parts missing: " + Hustler.Lacks(exe));
                var plain = Path.Combine(root, "bin", "plain.exe"); File.WriteAllBytes(plain, Program(".text", "HUSTLER2 newgame_game.dll", 4096)); Must(Hustler.Library(plain) == null && Engine.OfExe(plain) == null, "another program is taken for one");
                File.WriteAllBytes(plain, Program(".pcdata", "HUSTLER2 gone.dll", 4096)); File.SetLastWriteTimeUtc(plain, DateTime.UtcNow.AddMinutes(-5)); Must(Hustler.Library(plain) == null, "one without its library is started");
                // (another mark in front, and the names of an older engine's settings beside its own: Xiaohu Native)
                File.WriteAllText(Path.Combine(root, "bin", "two_words.dll"), "OLDER_GAME_DIR\0OLDEST_GAME_DIR\0NEWER_ONE_GAME_DIR or NEWER_ONE_GAME_DIR\0NEWER_ONE_DATA_DIR\0NEWER_ONE_CACHE_DIR");
                var marked = Path.Combine(root, "bin", "marked.exe"); File.WriteAllBytes(marked, Program(".pcdata", "XNATIVE2\0two_words.dll", 185020416)); Must(Engine.OfExe(marked) is { OwnProgram: true, Env: "NEWER_ONE_" }, "another mark, two names: " + Engine.OfExe(marked)?.Env);
                // (Xiaohu Native 4.3.0, 1 Jan 2027: "its saves must be apart from Classic's", with both told the same folder it didn't start)
                File.WriteAllText(Path.Combine(root, "bin", "beside.dll"), "XIA_NATIVE_GAME_DIR or XIA_NATIVE_GAME_DIR\0XIA_NATIVE_DATA_DIR\0XIA_NATIVE_CACHE_DIR\0XIA_DATA_DIR\0XIA_NATIVE_XINPUT_BESIDE"); var beside = Path.Combine(root, "bin", "beside.exe"); File.WriteAllBytes(beside, Program(".pcdata", "XNATIVE2\0beside.dll", 185020416));
                string Of(string program, string name) => Hustler.Folders(Engine.OfExe(program), program, root, "").Where(x => x.Name == name).Select(x => x.Value).FirstOrDefault(); Must(Of(beside, "XIA_DATA_DIR") == Path.Combine(root, "other engine") && Of(beside, "VICTORY_DATA_DIR") == Of(beside, "XIA_DATA_DIR") && Of(marked, "VICTORY_DATA_DIR") == null && Of(marked, "NEWER_DATA_DIR") == null && LockedTest.LooksIntoIt(beside, Engine.OfExe(beside)) && !LockedTest.LooksIntoIt(marked, Engine.OfExe(marked)), "the engine beside it has no folder of its own: " + Of(beside, "XIA_DATA_DIR"));
            }));
            step("a download without that program: the tool that makes it is found, with the names its own start files give", () => InFolder(root =>
            {
                var exe = Build(root); var bin = Path.GetDirectoryName(exe); var library = Hustler.Library(exe);
                File.SetLastWriteTimeUtc(library, DateTime.UtcNow.AddDays(-1)); Must(Hustler.Ready(bin, library) == exe, "the program its launcher made is not used"); File.SetLastWriteTimeUtc(library, DateTime.UtcNow.AddDays(1)); Must(Hustler.Ready(bin, library) == null, "a program older than its library is used");
                File.Delete(exe); Hustler.AnySystem = true;
                try
                {
                    Must(Hustler.Maker(root) == null, "a tool is found where there is none"); File.WriteAllText(Path.Combine(bin, "maker.exe"), "pc-program\0newgame_game.dll"); File.WriteAllText(Path.Combine(root, "launcher.exe"), "egui newgame_game.dll");
                    var m = Hustler.Maker(root); Must(m?.Tool == Path.Combine(bin, "maker.exe") && m?.Library == Path.Combine(bin, "newgame_game.dll"), "the tool: " + m);
                }
                finally { Hustler.AnySystem = false; }
                Must(Hustler.Asked(new[] { root, bin }) == ("hustler.exe", ""), "no start file: " + Hustler.Asked(new[] { root, bin }));
                File.WriteAllText(Path.Combine(root, "SETUP.cmd"), "\"%HERE%bin\\maker.exe\" pc-program \"%GAME%\\game_scarlett_master.exe\" \"%HERE%bin\\newgame.exe\" \"v7\"\r\n");
                Must(Hustler.Asked(new[] { root, bin }) == ("newgame.exe", "v7"), "its start file: " + Hustler.Asked(new[] { root, bin }));
                Must(Hustler.ProgramAt(bin, "hustler.exe", Path.Combine(bin, "Hustler.exe")) == Path.Combine(bin, "larp.exe") && Hustler.ProgramAt(bin, "newgame.exe", Path.Combine(bin, "maker.exe")) == Path.Combine(bin, "newgame.exe"), "the program goes over the tool that makes it");
            }));
            step("what the Lab sets counts over such a build's settings files, which are as they were afterwards", () => InFolder(root =>
            {
                var exe = Build(root); var ini = Path.Combine(root, "env.ini"); var env = new Dictionary<string, string> { ["NEWG_VSYNC"] = "0", ["NEWG_CAP"] = "", ["PATH"] = "x" };
                Hustler.Give(exe, env); Must(!File.Exists(ini), "a file is made in a build that has none");
                File.WriteAllText(Path.Combine(root, "options.ini"), "vsync = 1"); Hustler.Give(exe, env); var got = File.ReadAllText(ini);
                Must(got.EndsWith("NEWG_CAP = \r\nNEWG_VSYNC = 0\r\n") && !got.Contains("PATH"), got); Hustler.TakeBack(); Must(!File.Exists(ini), "the Lab's own file stays");
                foreach (var letters in new Encoding[] { new UTF8Encoding(false), Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.Latin1 })
                {
                    var was = letters.GetPreamble().Concat(letters.GetBytes("# caf\u00e9\nNEWG_VSYNC = 1")).ToArray(); File.WriteAllBytes(ini, was);
                    Hustler.Give(exe, env); Hustler.Give(exe, env); var text = letters.GetString(File.ReadAllBytes(ini)); Must(text.EndsWith("NEWG_VSYNC = 0\r\n") && text.Split("NEWG_VSYNC").Length == 3, letters.WebName + ": " + text);
                    Hustler.TakeBack(); Must(File.ReadAllBytes(ini).SequenceEqual(was), letters.WebName + ": not as it was");
                }
                File.WriteAllText(ini, ""); Hustler.Give(exe, env); Hustler.TakeBack(); Must(File.Exists(ini) && new FileInfo(ini).Length == 0, "the build's own empty file is gone");
                Must(!File.Exists(Lab.R("env-lines-placed.txt")), "the list of files stays");
            }));
            step("a fork that reads an env.ini beside its program over its start settings is given the test's too, and Play leaves that file alone", () => InFolder(root =>
            {
                var exe = Path.Combine(root, OperatingSystem.IsWindows() ? "forky.exe" : "forky"); var ini = Path.Combine(root, "env.ini"); var b = new byte[(1 << 20) + 64]; Encoding.ASCII.GetBytes("\u007fELF\u0002\u0001\u0001\0\0\0\0\0\0\0\0\0\u0002\0 --execute\0FORKY_GAME_DIR\0FORKY_DATA_DIR\0env.ini\0").CopyTo(b, 0); File.WriteAllBytes(exe, b);
                var env = new Dictionary<string, string> { ["FORKY_DATA_DIR"] = "copy" }; const string was = "FORKY_DATA_DIR=real save"; if (Engine.OfExe(exe)?.Env != "FORKY_") throw new Exception("the made-up fork is not known");
                Hustler.Give(exe, env, test: true); Must(!File.Exists(ini), "a file is made where there is none"); File.WriteAllText(ini, was);
                Hustler.Give(exe, env); Must(File.ReadAllText(ini) == was, "Play wrote into it"); Hustler.Give(exe, env, test: true); Must(File.ReadAllText(ini).EndsWith("\r\nFORKY_DATA_DIR = copy\r\n"), "the test's save is not the last word: " + File.ReadAllText(ini));
                Hustler.TakeBack(); Must(File.ReadAllText(ini) == was, "not as it was");
            }));
            step("a test looks for the shaders where Play keeps them, and tells such a build of its own folder and NVIDIA's files if it asks", () => InFolder(root =>
            {
                using var none = new DlssFileChecks.Pc(false); var exe = Build(root); var kind = Engine.OfExe(exe); var bin = Path.GetDirectoryName(exe); string said(string program, Dictionary<string, string> play) => string.Join(" ", Hustler.Folders(Engine.OfExe(program), program, "home", null, play).Skip(1).Select(p => p.Name + "=" + p.Value));
                foreach (var f in new[] { "dlss/nvngx_dlss.dll", "dlss/sl.interposer.dll" }) { var to = Path.Combine(bin, f.Replace('/', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.WriteAllText(to, ""); }
                var play = new Dictionary<string, string> { ["NEWG_CACHE_DIR"] = "mine", ["NEWG_DATA_DIR"] = "real save", ["NEWG_HOME"] = "my home" }; Must(said(exe, play) == "NEWG_CACHE_DIR=mine", "one that asks for nothing: " + said(exe, play));
                var other = Path.Combine(root, "other"); var more = Build(other, "askgame", "ASKG_"); var lib = Path.Combine(Path.GetDirectoryName(more), "askgame_game.dll"); File.AppendAllText(lib, "\0ASKG_HOME\0ASKG_PC_DLSS\0ASKG_DLSS_PATH\0ASKG_PC_STREAMLINE\0ASKG_STREAMLINE_DIR");
                string nothing = $"ASKG_CACHE_DIR={Path.Combine("home", "hustler")} ASKG_HOME={Path.Combine("home", "home")}"; Must(said(more, null) == nothing, "without NVIDIA's files: " + said(more, null));
                var dlss = Path.Combine(Path.GetDirectoryName(more), "dlss"); Directory.CreateDirectory(dlss); foreach (var f in new[] { "nvngx_dlss.dll", "sl.interposer.dll" }) File.WriteAllText(Path.Combine(dlss, f), "");
                Must(said(more, null) == nothing + $" ASKG_PC_DLSS=1 ASKG_DLSS_PATH={dlss} ASKG_PC_STREAMLINE=1 ASKG_STREAMLINE_DIR={dlss}", "with them: " + said(more, null));
                var picked = new Dictionary<string, string> { ["ASKG_CACHE_DIR"] = "mine", ["ASKG_HOME"] = "my home" }; Must(said(more, picked).StartsWith($"ASKG_CACHE_DIR=mine ASKG_HOME={Path.Combine("home", "test home")} "), "a test in the person's own folder: " + said(more, picked));
                Must(ReferenceEquals(Engine.OfTree(root, "victory", exe), kind), "a pack's or another kind's name counts over what the program is");
            }));
            step("a shader warm-up uses as many threads as the memory holds, and never fewer than the build would by itself", () =>
            {
                int fit(double freeGb, bool withGame, int threads = 12) => ShaderThreads.Fit(threads, freeGb, withGame);
                Must(fit(60, false) == 12 && fit(60, true) == 12 && fit(200, true, 24) == 24 && fit(200, true, 32) == 28 && ShaderThreads.Fit(32, 200, false, intel: true) == 16 && fit(23, false, 32) == 20 && fit(17, false, 32) == 14 && fit(13, false, 32) == 12, "a PC with much memory: not every thread"); Must(fit(2, false) == 1 && fit(0, true) == 1 && fit(11, true) == 1, "a PC with little is asked for more than one");
                Must(fit(23.9, true) == 9 && fit(23.9, false) == 12, "32 GB with 24 free: all 12 without the game, 9 beside it");
                Must(ShaderThreads.Jobs(12, 12, false) == 12 && ShaderThreads.Jobs(12, 9, false) == 0 && ShaderThreads.Jobs(12, 12, true) == 0 && ShaderThreads.Jobs(48, 30, false) == 30, "a command's --jobs");
                string jobs(string help) => Runner.PrepArgs("prepare-shaders", help, () => null, () => Array.Empty<string>(), 12);
                Must(jobs("--jobs <JOBS>  Worker threads") == "prepare-shaders --jobs 12" && jobs("--procs <PROCS>") == "prepare-shaders", "--jobs only where the command has it");
                for (double g = 0; g < 100; g += 0.5) foreach (var game in new[] { false, true }) { int n = fit(g, game); if (n > 1 && n * ShaderThreads.PerThreadGb + ShaderThreads.KeepGb + (game ? ShaderThreads.GameGb : 0) > g) throw new Exception($"{n} threads in {g} GB"); }
                string set(string knows, int n, double installed, params string[] had) => string.Join(" ", ShaderThreads.Of(knows.Split(' ').Select(k => "NEWG_" + k).ToHashSet(), "NEWG_", had.Select(h => h.Split('=')).ToDictionary(h => "NEWG_" + h[0], h => h[1]), n, 12, installed).Select(s => s.Name.Substring(5) + "=" + s.Value));
                const string larp = "PIPELINE_WORKERS IN_WORLD_PIPELINE_WORKERS", all = larp + " IN_PLAY_WORKERS";
                Must(set(all, 12, 64) == "IN_PLAY_WORKERS=12 IN_WORLD_PIPELINE_WORKERS=10", "the build's own number is every thread: " + set(all, 12, 64)); Must(set(all, 12, 32) == "PIPELINE_WORKERS=12 IN_PLAY_WORKERS=12 IN_WORLD_PIPELINE_WORKERS=12", "32 GB: " + set(all, 12, 32));
                Must(set(all, 3, 15.9) == "IN_PLAY_WORKERS=4 IN_WORLD_PIPELINE_WORKERS=10", "16 GB: " + set(all, 3, 15.9)); Must(set(larp, 1, 8) == "IN_WORLD_PIPELINE_WORKERS=10", "8 GB: " + set(larp, 1, 8));
                Must(set(all, 12, 32, "PIPELINE_WORKERS=5", "IN_WORLD_PIPELINE_WORKERS=3") == "IN_PLAY_WORKERS=5", "the test's own number: " + set(all, 12, 32, "PIPELINE_WORKERS=5", "IN_WORLD_PIPELINE_WORKERS=3"));
                Must(set("PC_COMPILE_THREADS PRELOAD_THREADS DSTORAGE_WORKERS", 9, 32) == "PC_COMPILE_THREADS=9 PRELOAD_THREADS=9" && set("PC_COMPILE_THREADS", 6, 32) == "" && set("DSTORAGE_WORKERS LOG", 12, 32) == "", "other builds' names");
            });
            step("a shader warm-up left behind is told from a game the person started without any argument", () => InFolder(root =>
            {
                var exe = Build(root); var own = new[] { root, "PATH=x", "NEWG_VSYNC=1" };
                Must(Hustler.IsWarmUp(exe, own.Append("newg_pc_render_compile=8").ToArray()), "a warm-up is not known"); Must(!Hustler.IsWarmUp(exe, own) && !Hustler.IsWarmUp(exe, null) && !Hustler.IsWarmUp(exe, own.Append("NEWG_PC_RENDER_COMPILE=").ToArray()), "a game being played would be closed");
            }));
            step("Play, the shader warm-up and a test start such a build by its settings, and leave %LOCALAPPDATA% alone", () => InFolder(root =>
            {
                var exe = Build(root); File.WriteAllText(Path.Combine(root, "options.ini"), "frame_rate = 60"); var k = new KnownBuild { Name = Path.GetFileName(root), Dir = root, Exe = exe, Args = "-skipToIIS", Settings = new[] { "NEWG_VSYNC=1" } }; var from = new Hashtable { ["LOCALAPPDATA"] = "own" };
                var play = GameStart.Of(k, StartFor.Play, "series-s", from, true); var cache = Path.Combine(play.Cache, "hustler"); string of(GameStart g, string key) => g.Env.TryGetValue("NEWG_" + key, out var v) ? v : null;
                Must(play.Args == "-skipToIIS" && play.Env["LOCALAPPDATA"] == "own" && of(play, "GAME_DIR") == Lab.GameDir && of(play, "CACHE_DIR") == cache && of(play, "DATA_DIR") == Lab.MySave && of(play, "CONSOLE") == "series-s" && of(play, "SKIP_BINK") == "1"
                    && of(play, "FIDELITY_DIR") == "none" && of(play, "VSYNC") == "1" && of(play, "PC_RENDER_COMPILE") == null && !play.Env.ContainsKey("LARP_FRAME_RATE"), "Play: " + play.Args + " " + string.Join(" ", play.Passed()));
                var warm = GameStart.Of(k, StartFor.WarmUp, null, from); Must(warm.WarmArgs("") && warm.Args == "" && of(warm, "LOG") == "info" && of(play, "LOG") == null && of(warm, "DRIVER_ROOM") == "0" && of(play, "DRIVER_ROOM") == null && of(warm, "NV_HEAP_OFFER") == "0" && of(play, "NV_HEAP_OFFER") == null && int.TryParse(of(warm, "PC_RENDER_COMPILE"), out int onThreads) && onThreads >= 1 && onThreads <= Environment.ProcessorCount && of(warm, "CACHE_DIR") == cache && of(warm, "DATA_DIR") != null && warm.Env["LOCALAPPDATA"] == "own", "the warm-up: " + string.Join(" ", warm.Passed()));
                Must(Runner.PrepKind(exe, "NEWG_") == "own:NEWG_PC_RENDER_COMPILE", "a test's shader preparation: " + Runner.PrepKind(exe, "NEWG_"));
                var t = new TestEnv(Engine.OfExe(exe), new[] { "NEWG_CACHE_DIR=launcher" }, new[] { "NEWG_DUALSENSE=1" }); t.Bench("save", "cache", 4, false); t.OwnProgram(exe, "cache", "series-x"); t.ForBuild("save", new string[0], new KeyValuePair<string, string>[0], null);
                Must(t.Env["NEWG_DATA_DIR"] == "save" && t.Env["NEWG_CACHE_DIR"] == Path.Combine("cache", "hustler") && t.Env["NEWG_CONSOLE"] == "series-x" && t.Env["NEWG_SKIP_BINK"] == "1" && t.Env["NEWG_DUALSENSE"] == "1" && t.Env["NEWG_DRIVER_ROOM"] == "0" && t.Env["NEWG_NV_HEAP_OFFER"] == "0" && !t.Env.ContainsKey("LOCALAPPDATA"), "a test: " + string.Join(" ", t.Env.Select(e => e.Key + "=" + e.Value)));
                Must(LockedTest.WhyNot(Engine.OfExe(exe), true) == null, "its tests are not the locked ones");
                if (Directory.Exists(play.Cache) && !Directory.EnumerateFileSystemEntries(play.Cache).Any()) Directory.Delete(play.Cache);
            }));
            step("the flight add-on knows the game in such a program by its size too", () => InFolder(root =>
            {
                var size = Hustler.ImageSize(Build(root)); Must(size == 185020416, "its size: " + size); var f = Path.Combine(root, "1.json"); File.WriteAllText(f, "{ \"pe_image_size\": 184995840, \"coff_timestamp\": \"0x6AF783D4\" }"); File.WriteAllText(Path.Combine(root, "natives.1.json"), "{}");
                RouteBench.ProfileFor(size, root); RouteBench.ProfileFor(size, root); var made = Directory.GetFiles(root, "*.json").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal); Must(string.Join(" ", made) == "1-size-185020416.json 1.json natives.1.json", string.Join(" ", made));
                Must(File.ReadAllText(Path.Combine(root, "1-size-185020416.json")) == "{ \"pe_image_size\": 185020416, \"coff_timestamp\": \"0x6AF783D4\" }", "the profile's text");
                File.Delete(Path.Combine(root, "1-size-185020416.json")); File.WriteAllText(Path.Combine(root, "own.json"), "{ \"pe_image_size\": 185020416 }"); RouteBench.ProfileFor(size, root); Must(!File.Exists(Path.Combine(root, "1-size-185020416.json")), "a second one beside the person's own");
            }));
        }
    }
}
