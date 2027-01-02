// Stand-ins for real builds (tools/fake-builds, made from the fact sheets in tools/build-sheets) are started with exactly what the Lab
// would give the real ones, and tell what became of it: refused, held at a cap, shaders made a second time. So a start problem shows here
// and not on a tester's PC. Nothing of a build or the game is in them.
// It needs the source tree, python and gcc, so it is for the GitHub build and whoever changes how a build is started; anywhere else it says
// that it was left out. LTL_FAKE_CHECK=1 (the GitHub build sets it): being left out is a failure.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class FakeBuildsChecks
    {
        const string Name = "stand-in builds: ";
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }

        sealed class Fake { public string Key, Program, Starts, Launcher, Tool, Kind; public int Ceiling; public KnownBuild Build => new KnownBuild { Name = "selftest-" + Key, Dir = Path.GetDirectoryName(Program), Exe = Program, Args = "", Settings = new string[0] }; }

        // One start, with the arguments and settings the Lab gives. Its line of fake-report.json, beside the program that was started.
        static JsonElement Start(Fake f, string program, string args, IDictionary<string, string> env)
        {
            var psi = new ProcessStartInfo(f.Starts ?? program, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(program) };
            psi.Environment.Clear(); foreach (var kv in env) psi.Environment[kv.Key] = kv.Value; psi.Environment["FAKE_SECONDS"] = "0.1"; psi.Environment["FAKE_SELF"] = program;
            using var p = Process.Start(psi); var error = p.StandardError.ReadToEndAsync(); var said = p.StandardOutput.ReadToEnd() + error.Result; Must(p.WaitForExit(60000), f.Key + " did not end");
            var report = Path.Combine(Path.GetDirectoryName(program), "fake-report.json"); Must(File.Exists(report), $"{f.Key} left no report: {said}");
            using var all = JsonDocument.Parse(File.ReadAllText(report)); var last = all.RootElement.EnumerateArray().Last().Clone(); File.Delete(report);
            Must(last.GetProperty("refused").ValueKind == JsonValueKind.Null, $"{f.Key} refused to start: {last.GetProperty("refused")} (exit code {p.ExitCode}; {args})"); Must(p.ExitCode == 0, $"{f.Key} ended with {p.ExitCode}: {said}");
            Must(last.GetProperty("ignored").ValueKind == JsonValueKind.Null, $"{f.Key} left out what the Lab set: {last.GetProperty("ignored")}"); Must(!last.GetProperty("asks_first").GetBoolean(), f.Key + " waits for a click before play"); return last;
        }
        static JsonElement Start(Fake f, GameStart g) => Start(f, g.Program, g.Args, g.Env);

        static List<Fake> Made(string into, out string no)
        {
            no = null; var here = Source(); if (here == null) { no = "the source tree is not here (run it from there)"; return null; }
            foreach (var python in new[] { "python3", "python" })
                try
                {
                    var psi = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }; foreach (var a in new[] { Path.Combine(here, "make.py"), into }) psi.ArgumentList.Add(a);
                    using var p = Process.Start(psi); var error = p.StandardError.ReadToEndAsync(); p.StandardOutput.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) { no = "they could not be made: " + error.Result.Substring(Math.Max(0, error.Result.Length - 300)); continue; }
                    using var all = JsonDocument.Parse(File.ReadAllText(Path.Combine(into, "builds.json"))); no = null; string at(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() : null;
                    return all.RootElement.EnumerateArray().Select(e => new Fake { Key = at(e, "key"), Program = at(e, "program"), Starts = at(e, "starts"), Launcher = at(e, "launcher"), Tool = at(e, "tool"), Kind = at(e, "kind"), Ceiling = e.GetProperty("ceiling").GetInt32() }).ToList();
                }
                catch (System.ComponentModel.Win32Exception) { no ??= "no python on this PC"; }
            return null;
        }
        static string Source()
        {
            foreach (var from in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory }) for (var d = new DirectoryInfo(from); d != null; d = d.Parent) if (Path.Combine(d.FullName, "tools", "fake-builds") is var at && File.Exists(Path.Combine(at, "make.py"))) return at;
            return null;
        }

        internal static void Run(Action<string, Action> step, List<string> log)
        {
            string real = Lab.Root, top = Directory.CreateTempSubdirectory("ltl-fakes-").FullName;
            try
            {
                var fakes = Made(Path.Combine(top, "builds"), out var no);
                if (no != null)
                {
                    if (Environment.GetEnvironmentVariable("LTL_FAKE_CHECK") == "1") step(Name + "made", () => throw new Exception("left out: " + no)); else log?.Add($"left out, not checked: {Name}{no}");
                    return;
                }
                Lab.Init(Path.Combine(top, "Lab")); BuildNames.Forget(); U.ForgetNames(); Hustler.AnySystem = true;
                var game = Path.Combine(top, "game"); Directory.CreateDirectory(game); File.WriteAllText(Path.Combine(game, "game_scarlett_master.exe"), ""); Lab.GameDir = game;
                // (a person's own folders are never the ones of whoever runs this)
                var from = new Dictionary<string, string>(); foreach (var n in new[] { "PATH", "SystemRoot", "TEMP", "TMP" }) if (Environment.GetEnvironmentVariable(n) is string v) from[n] = v;
                from["LOCALAPPDATA"] = Path.Combine(top, "local"); from["APPDATA"] = Path.Combine(top, "roaming");
                foreach (var f in fakes)
                {
                    if (f.Kind == "game") { step($"{Name}{f.Key}: added, played and tested like a person would, with its own pack", () => GameAlone(f, top, from)); continue; }
                    step($"{Name}{f.Key}: known for what it is, and Play starts it", () => Play(f, from));
                    step($"{Name}{f.Key}: a benchmark starts it, uncapped", () => Bench(f, top, from));
                }
                step(Name + "vcrr: of its two engines in one folder the one its launcher made ready is taken", () =>
                {
                    Fake old = fakes.First(f => f.Key == "vcrr"), made = fakes.First(f => f.Key == "vcrr-native"); var bin = Path.GetDirectoryName(made.Program); var beside = Path.Combine(bin, Path.GetFileName(old.Program)); File.Copy(old.Program, beside);
                    var tree = Path.GetDirectoryName(bin); Must(Engine.FindExe(tree) == made.Program, "taken: " + Engine.FindExe(tree)); File.Delete(Path.Combine(tree, "cache", "render.pack")); Must(Engine.FindExe(tree) == beside, "without its shader pack: " + Engine.FindExe(tree));
                });
                // (Visix 1.0.8: the second engine's maker lies ready in the download, but its render.pack comes only when that engine is first opened)
                step(Name + "visix: added before its second engine was ever opened, the engine that can start is taken", () =>
                {
                    if (OperatingSystem.IsWindows()) return;   // (its maker here is a small Linux script)
                    Fake first = fakes.First(f => f.Key == "visix"), second = fakes.First(f => f.Key == "darner"); var tree = Path.Combine(top, "two engines"); string bin = Path.Combine(tree, "bin"), native = Path.Combine(tree, "VisixHustler", "native"); Directory.CreateDirectory(bin); Directory.CreateDirectory(native);
                    var classic = Path.Combine(bin, Path.GetFileName(first.Program)); File.Copy(first.Program, classic); var library = Hustler.Library(second.Program); File.Copy(library, Path.Combine(native, Path.GetFileName(library)));
                    var maker = Path.Combine(native, "darner-native.exe"); File.WriteAllText(maker, $"#!/bin/sh\n# {Path.GetFileName(library)}\n[ \"$1\" = pc-program ] && cp \"{second.Program}\" \"$3\"\n"); File.SetUnixFileMode(maker, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    Must(Hustler.Maker(tree) != null, "its maker isn't seen, so this proves nothing"); var (exe, status) = Runner.AddedAs(tree, "AUTO=1", "PACK_OK=1", "BUILD_ONLY=1"); Must(exe == classic, $"taken: {exe} ({status}); it lacks: {Hustler.Lacks(exe ?? "")}");
                });
            }
            finally { Hustler.AnySystem = false; Lab.Init(real); BuildNames.Forget(); U.ForgetNames(); Directory.Delete(top, true); }
        }

        static void Play(Fake f, Dictionary<string, string> from)
        {
            var kind = Engine.OfExe(f.Program); Must(kind != null && Engine.IsGame(f.Program), "not known as a game's program"); Must(Hustler.Lacks(f.Program) == null, "said to lack a part: " + Hustler.Lacks(f.Program)); var build = f.Build;
            if (f.Launcher != null)
            {
                // (set up by its own launcher, with 120 picked there: the Lab takes over that program)
                var library = Hustler.Maker(Path.GetDirectoryName(f.Tool)).Value.Library; var mine = SetUp.Ready(f.Tool, library, Path.Combine(f.Launcher, "cache")); Must(mine != null, "its launcher's program is not found");
                build = new KnownBuild { Name = "selftest-" + f.Key, Dir = Path.GetDirectoryName(mine), Exe = mine, Args = "", Settings = new string[0] };
            }
            var g = GameStart.Of(build, StartFor.Play, "series-x", from, false, () => "DP-1"); var r = Start(f, g);
            if (f.Launcher != null) { Must(r.GetProperty("cap").GetInt32() == 120, $"120 picked in its launcher, held at {r.GetProperty("cap")}"); Must(r.GetProperty("shaders_made").GetInt32() == 0, $"{r.GetProperty("shaders_made")} shaders made again although its launcher had finished them"); }
            Must(Start(f, GameStart.Of(build, StartFor.Play, "series-x", from, false, () => "DP-1")).GetProperty("shaders_made").GetInt32() == 0, "its shaders are made again at the second start");
        }

        // The same steps as in RunnerSteps.cs, without what only a game needs.
        static void Bench(Fake f, string top, Dictionary<string, string> from)
        {
            var eng = Engine.OfExe(f.Program); string save = Path.Combine(top, "save-" + f.Key), cache = Path.Combine(top, "cache-" + f.Key); Directory.CreateDirectory(Path.Combine(save, "7952987A")); File.WriteAllText(Path.Combine(save, "7952987A", "save"), "benchmark");
            var uncapped = Community.NoCapLines(eng.Env, w => ExeWords.Has(f.Program, w, true)); var t = new TestEnv(eng, new string[0], uncapped);
            t.Bench(save, cache, 4, false); t.OwnProgram(f.Program, cache, "series-x"); foreach (var l in uncapped) { var kv = l.Split('=', 2); t.Env[kv[0]] = kv[1]; }
            if (eng.VictoryKin) t.Env[eng.Env + "GAME_DIR"] = Lab.GameDir;
            t.ForBuild(save, uncapped, new Dictionary<string, string>(), s => s); t.Guards(false, true); Rest(eng, f, t.Env, save, cache);
            var env = new Dictionary<string, string>(from); foreach (var kv in t.Env) env[kv.Key] = kv.Value;
            var r = Start(f, f.Program, eng.Args(null, Console(eng, f.Program) ? new List<string> { "--console", "series-x" } : new List<string>()), env);
            Must(!r.GetProperty("asks_admin").GetBoolean(), "Windows asks for administrator rights in a benchmark");
            Must(!ExeWords.Names(f.Program, eng.Env + "SAFE_MODE", true) || env.TryGetValue(eng.Env + "SAFE_MODE", out var safe) && safe == "0", "it would ask about safe mode after a test the Lab ended");
            // (a build that holds itself at a rate no setting lifts: its own bug, the Lab still has to ask for no cap)
            var cap = r.GetProperty("cap").GetInt32(); Must(uncapped.Count > 0 && (cap is 0 or >= 1000 || cap == f.Ceiling), $"held at {r.GetProperty("cap")} fps (given: {string.Join(" ", uncapped)})"); Must(r.GetProperty("save_there").GetBoolean(), "it doesn't see the benchmark's save: " + r.GetProperty("data_dir"));
        }

        // A build that takes the game's program and nothing else and keeps everything in a folder of the person's own (cnf ee424ca0e9), with its
        // real pack and in the order of RunnerSteps.cs. Each part says one thing a person would
        // run into, and they build on each other: one check, as checks can be made in several processes.
        static void GameAlone(Fake f, string top, Dictionary<string, string> from)
        {
            var wrong = new List<string>(); void part(string what, Action check) { try { check(); } catch (Exception e) { wrong.Add($"{what}: {e.Message}"); } }
            string person = Path.Combine(top, "person"), tree = Path.GetDirectoryName(Path.GetDirectoryName(f.Program)), ours = Path.GetFileName(f.Program);
            from = new Dictionary<string, string>(from) { ["USERPROFILE"] = person, ["HOME"] = person };
            // (the stand-in's program has this system's kind of name.)
            string pack(string text) => Regex.Replace(text, @"(?m)^(system=).*", "$1" + Os.Name.ToLowerInvariant()).Replace(f.Key + ".exe", ours);
            string theirs = null, before = null; Engine eng = null; JsonElement? play = null, bench = null, again = null; var env = new Dictionary<string, string>(); var told = new List<string>();
            string theirFiles() => string.Join("\n", Directory.EnumerateFiles(theirs, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).Select(x => x + " " + File.GetLastWriteTimeUtc(x).Ticks + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(x)))));
            part("its pack is found for its folder, and its program in it", () =>
            {
                var packs = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Source())), "packs"); Directory.CreateDirectory(Packs.Dir); File.WriteAllText(Path.Combine(Packs.Dir, "index-cache.txt"), pack(File.ReadAllText(Path.Combine(packs, "index.txt"))));
                var wanted = Packs.Wanted(tree, null)?.Name; File.WriteAllText(Path.Combine(Packs.Dir, f.Key + ".txt"), pack(File.ReadAllText(Path.Combine(packs, f.Key + ".txt")))); Engine.Reload(); eng = Engine.OfExe(f.Program); Must(wanted == f.Key, "the list of packs offers " + (wanted ?? "none"));
                var got = Engine.FindExe(tree); Must(got == f.Program && Engine.IsGame(f.Program) && eng?.Name == f.Key, $"found: {got ?? "nothing"}; said: {Engine.WhyNone(tree)}"); theirs = Path.Combine(eng.Home.Split('/').Prepend(person).ToArray());
            });
            if (!OperatingSystem.IsWindows()) part("a test asks it for no command of its own", () =>
            {
                // (its program holds the word "prepare"; started with it, CNF took it for a game file and crashed in the person's folder)
                string copy = Path.Combine(top, "asked", ours), ran = copy + ".ran"; Directory.CreateDirectory(Path.GetDirectoryName(copy)); File.WriteAllText(copy, $"#!/bin/sh\necho \"$@\" > '{ran}'\n# \0prepare\0\n");
                File.SetUnixFileMode(copy, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                Must(Engine.OfExe(copy)?.Name == f.Key, "the copy is not known"); Must(Runner.PrepKind(copy, eng.Env) == "" && !File.Exists(ran), "it was started");
            });
            Must(wrong.Count == 0, string.Join("; ", wrong));
            string cache = eng.CacheDir("selftest-" + f.Key), save = Path.Combine(top, "save-" + f.Key); // (a save in the Lab's layout: its name, the name shown, its parts)
            var box = Path.Combine(save, "7952987A", "saves", "u", "00000000", "1", "v1"); Directory.CreateDirectory(box); File.WriteAllText(Path.Combine(box, "0"), "benchmark"); File.WriteAllText(Path.Combine(box, "1"), "its header");
            using (var list = new BinaryWriter(File.Create(Path.Combine(box, "manifest")))) foreach (var word in new[] { "SGTA60001", "A mission", "SaveData", "SaveHeader" }) { var b = System.Text.Encoding.UTF8.GetBytes(word); list.Write(b.Length); list.Write(b); }
            JsonElement go()
            {
                var lines = new string[0]; var uncapped = Community.NoCapLines(eng.Env, w => ExeWords.Has(f.Program, w, true)); var t = new TestEnv(eng, lines, uncapped); t.Bench(save, cache, 4, false); t.OwnProgram(f.Program, cache, "series-x"); foreach (var l in uncapped) { var kv = l.Split('=', 2); t.Env[kv[0]] = kv[1]; }
                if (OwnHome.Make(eng, cache, save, TestBlur.Options(lines), theirs, (_, _) => null, _ => { }, _ => { }, out var settings) is string not) throw new Exception(not);
                Must(SaveLayout.Make(eng, f.Program, save) == null, "its save could not be made"); t.ForBuild(save, uncapped, new Dictionary<string, string>(), s => s); Rest(eng, f, t.Env, save, cache);
                t.NoBlur(name => ExeWords.Names(f.Program, name, true)); t.Home(OwnHome.Places(cache), settings); t.Guards(true, true, true); told = t.PackLines.ToList();
                env = new Dictionary<string, string>(from); foreach (var kv in t.Env) env[kv.Key] = kv.Value; return Start(f, f.Program, eng.Args(null, new List<string>()), env);
            }
            string why() { try { go(); return "it was started"; } catch (Exception e) { return e.Message; } }
            part("a test before the first start with Play says what to do", () => { var said = why(); Must(said.Contains("Press Play once"), said); });
            part("Play starts it on the person's own folder", () => { play = Start(f, GameStart.Of(f.Build, StartFor.Play, "series-x", from, false, () => "DP-1")); Must(Paths.Bare(There(play).GetProperty("data_dir").GetString()) == Paths.Bare(theirs), "it used " + There(play).GetProperty("data_dir")); });
            part("Play changes nothing in it before the game runs", () =>
            {
                There(play); foreach (var (name, text) in new[] { ("settings.ini", "frame_rate_cap = 60\n"), ("gamertag.txt", "a player"), ("game.txt", "x"), ("PersistentLocalStorage/terms", "accepted"), ("D/x", "1"), ("T/x", "1"), ("GameSave/mine", "the person's own save") }) { var at = Path.Combine(theirs, name); Directory.CreateDirectory(Path.GetDirectoryName(at)); File.WriteAllText(at, text); }
                before = theirFiles(); GameStart.Of(f.Build, StartFor.Play, "series-x", from, false, () => "DP-1"); Must(theirFiles() == before, "changed");
            });
            part("a benchmark starts it, and a second one", () => { There(play); bench = go(); again = go(); });
            part("benchmarks keep its files in the Lab's folder and the person's stay as they are", () =>
            {
                var data = There(bench).GetProperty("data_dir").GetString(); Must(Paths.In(data, Lab.Root), "they are in " + data); Must(theirFiles() == before, "the person's own folder was changed"); Must(!File.Exists(Path.Combine(data, "GameSave", "mine")), "the person's save was taken into the test");
                foreach (var k in new[] { "TEMP", "TMP", "APPDATA", "LOCALAPPDATA" }) Must(Paths.In(env[k], Lab.Root), k + "=" + env[k]);
            });
            part("the person's finished shaders and sounds are used", () => { foreach (var r in new[] { bench, again }) Must(There(r).GetProperty("shaders_made").GetInt32() == 0 && !There(r).GetProperty("sounds_made").GetBoolean(), "made again"); });
            part("each benchmark has the benchmark's save alone", () =>
            {
                foreach (var r in new[] { bench, again }) { Must(There(r).GetProperty("save_there").GetBoolean(), "no save in " + There(r).GetProperty("data_dir")); Must(!There(r).GetProperty("own_save").GetBoolean(), "it finds a save it made by itself, which its menu goes on with"); }
                Must(Directory.EnumerateFiles(Path.Combine(There(bench).GetProperty("data_dir").GetString(), eng.HomeSaves), "*", SearchOption.AllDirectories).Any(x => File.ReadAllText(x) == "benchmark"), "the save there is another one");
            });
            part("a benchmark gives it the highest cap it takes, and no motion blur", () =>
            {
                Must(There(bench).GetProperty("cap").GetInt32() == f.Ceiling, $"held at {There(bench).GetProperty("cap")} fps, it can do {f.Ceiling}"); var file = Path.Combine(There(bench).GetProperty("data_dir").GetString(), eng.IniFile);
                Must(Regex.IsMatch(File.ReadAllText(file), @"(?m)^motion_blur\s*=\s*off"), "not in " + file);
            });
            part("the folder with its shaders is watched", () => { var its = There(bench).GetProperty("shader_dir").GetString(); var seen = Runner.ShaderFolders(env); Must(seen.Any(d => Paths.Bare(d) == Paths.Bare(its) || Paths.In(its, d)), $"they are in {its}, watched: {string.Join(", ", seen)}"); });
            part("what a benchmark asked of it is found in its log", () =>
            {
                // (lines as it writes them, the values from our flight of 1 Jan 2027, where the driver put model L in the place of M)
                There(bench); string line(string part, string text) => $"    1.683378 INFO  {part,-7} [18336] {text}";
                var log = new[] { line("host", @"settings file C:\x\cnf\settings.ini: dlss_ray_reconstruction off, reflex on, hdr off, resolution 2560x1440, upscaler dlss, upscaler_quality quality, dlss_model m, sharpening off, frame_generation off, frame_rate_cap 120, picture.motion_blur off, picture.motion_blur_scale 0; every other key of a section at its default"), line("d3d12x", "CNF_RESOLUTION: display and output 2560x1440"),
                    line("d3d12x", "Streamline 2.14.16: DLSS supported, Reflex supported, DLSS Ray Reconstruction supported, NVIDIA Image Scaling supported, DLSS Frame Generation left out (CNF_NO_FRAME_GENERATION=1)"), line("d3d12x", "upscaler: DLSS Quality"), line("d3d12x", "Reflex: low latency, frame limit 8333 us, 0 for none (8333 us a title frame, 1 shown for each)"), line("d3d12x", "DLSS: renders at 1704x960 for the 2560x1440 output") };
                foreach (var drivers in new[] { false, true })
                {
                    var r = SettingsCheck.Run(told, drivers ? log.Append(line("d3d12x", "DLSS's model: (Quality) Using DRS Overridden Preset L")).ToArray() : log); var off = r.Items.Where(i => i.Asked.Count > 0 && i.Ok == false).Select(i => $"{i.Name}: said to be wrong (\"{i.Said}\")").ToList();
                    foreach (var name in new[] { "Upscaler / RR", "Frame generation", "Motion blur", "Frame cap", "Picture size" }) if (r.Items.First(i => i.Name == name) is { Ok: null }) off.Add(name + ": not confirmed");
                    Must(off.Count == 0, (drivers ? "with the driver's own DLSS model: " : "") + string.Join("; ", off));
                }
            });
            part("it's never put on the list of builds that get through the start screens by key alone", () => { OwnWayIn.Remember(f.Program); Must(!OwnWayIn.NotFor(f.Program), "it is on it: a key does nothing there"); });
            Must(wrong.Count == 0, string.Join("; ", wrong));
        }
        static JsonElement There(JsonElement? start) => start ?? throw new Exception("it didn't start, see above");
        static bool Console(Engine eng, string exe) => ForkTakes.Console(eng, exe);
        static void Rest(Engine eng, Fake f, IDictionary<string, string> env, string save, string cache)
        {
            ForkTakes.Home(eng, f.Program, env, save, cache);
            // (a player who has 60 picked in the build's own menu)
            var players = Path.Combine(save, "graphics.json"); File.WriteAllText(players, "{ \"frame_rate_cap\": 60 }"); CapFile.Give(eng.Env, w => ExeWords.Has(f.Program, w, true), env, cache, test: true, players)?.Invoke();
        }
    }
}
