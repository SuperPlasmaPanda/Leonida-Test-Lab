using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    // Builds, their packs, settings and presets.
    static class DeepBuildsChecks
    {
        internal static void Run(Action<string, Action> step, List<string> log)
        {
            static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            step("build packs: every block of the list is one pack, and reads like that pack's own file", () =>
            {
                string dir = null; for (var d = AppDomain.CurrentDomain.BaseDirectory; d != null && dir == null; d = Path.GetDirectoryName(d)) if (File.Exists(Path.Combine(d, "packs", "index.txt"))) dir = Path.Combine(d, "packs");
                if (dir == null) { log?.Add("left out, not checked: every block of the build packs' list: no packs folder here"); return; }   // (not beside its source: nothing to compare)
                var list = Regex.Split(File.ReadAllText(Path.Combine(dir, "index.txt")), @"(?m)^\s*---\s*$").Select(b => Packs.Parse(b, anySystem: true)).ToList();
                Must(list.All(e => e != null), "a block of the list does not read as a pack");
                foreach (var f in Directory.GetFiles(dir, "*.txt").Where(f => Path.GetFileName(f) != "index.txt"))
                {
                    var own = Packs.Parse(File.ReadAllText(f), anySystem: true); var said = list.Where(e => e.Name == own.Name).ToList();
                    Must(said.Count == 1 && said[0].Exe == own.Exe && said[0].Env == own.Env && said[0].Run == own.Run && said[0].Detect.SequenceEqual(own.Detect), own.Name + " is not in the list as its own file has it");
                }
            });
            step("a release's files: never the one for another kind of processor", () =>
                Must(BuildFile.Pick(new[] { "game-windows-arm64.zip", "game-windows-x64.zip", "game-linux-aarch64.tar.gz", "game-linux-x64.tar.gz" }, "nvidia") == (Os.Name == "Linux" ? "game-linux-x64.tar.gz" : "game-windows-x64.zip"), "the wrong file was picked"));
            step("build versions: a release candidate named by its date does not stop the list", () => Must(BuildVersion.Of("game-1.3-rc202512231200").Item1 == "game", "its name was not read"));
            step("a build's source: what the compiler made is left out, on both systems", () =>
            {
                var tree = Path.Combine(Path.GetTempPath(), "ltl-source-" + Guid.NewGuid().ToString("N")); var made = Path.Combine(tree, "target", "release"); Directory.CreateDirectory(made); Directory.CreateDirectory(Path.Combine(tree, "crates", "a"));
                try
                {
                    File.WriteAllText(Path.Combine(tree, "crates", "a", "lib.rs"), "// How sharp the picture is drawn.\nvar(\"NEWGAME_SHARP\")"); File.WriteAllText(Path.Combine(made, "made.rs"), "var(\"NEWGAME_LEFTOVER\")");
                    Must(string.Join(" ", BuildMap.SourceFiles(tree).Keys) == Path.Combine("crates", "a", "lib.rs"), "source files: " + string.Join(" ", BuildMap.SourceFiles(tree).Keys));
                    var read = new System.Threading.ManualResetEventSlim(); if (SettingsInfo.FromSource(tree, "NEWGAME_", read.Set) == null) read.Wait(10000);
                    Must(string.Join(" ", SettingsInfo.FromSource(tree, "NEWGAME_", null).Keys) == "NEWGAME_SHARP", "settings from what the compiler made: " + string.Join(" ", SettingsInfo.FromSource(tree, "NEWGAME_", null).Keys));
                }
                finally { Directory.Delete(tree, true); }
            });
            step("setting names: capital letters are the same whatever the PC's language", () =>
            {
                var was = System.Globalization.CultureInfo.CurrentCulture;
                try { System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR"); Must(SettingsInfo.Readable("NEW_INI_PATH") == "Ini path", SettingsInfo.Readable("NEW_INI_PATH")); }
                finally { System.Globalization.CultureInfo.CurrentCulture = was; }
            });
            step("frame generation: a test that asks for it in the settings file or as an argument means it", () =>
            {
                string put(string line) => string.Join(" ", FrameGenOff.Put("NEW_", w => w == "NEW_FRAME_GENERATION", new[] { "TIMED=30", line }, new Dictionary<string, string>()));
                foreach (var l in new[] { "INI=hdr = off; frame_generation = 2x", "INI=frame_generation=3x", "ARGS=--console series-x --frame-generation 2x" }) Must(put(l) == "", "overruled: " + l);
                foreach (var l in new[] { "INI=frame_generation = off", "INI=frame_generator = fsr", "INI=hdr = off", "ARGS=--console series-x", "ARGS=--frame-generation off" }) Must(put(l) == "NEW_FRAME_GENERATION=off", "not kept off: " + l);
            });
            step("settings study: a note after a value is not part of it", () =>
            {
                string value(string l) => string.Join("|", SettingsStudy.Pairs("x", new[] { l }).Select(p => p.Value));
                foreach (var (l, want) in new[] { ("frame_generation = off  # 2x, 3x or off", "off"), ("frame_generation = \"off\" # 2x", "off"), ("  \"fg\": false, // not yet", "false"), ("FrameGen=FSR 2x", "FSR 2x"), ("set \"NEW_FG=2\"", "2"), ("x = 'a b' ; c", "a b") }) Must(value(l) == want, l + " gave " + value(l));
            });
            step("settings study: a build picked straight from Downloads reads only its own files", () =>
            {
                var all = Path.Combine(Path.GetTempPath(), "ltl-downloads-" + Guid.NewGuid().ToString("N")); var bin = Path.Combine(all, "Game", "bin"); Directory.CreateDirectory(bin); Directory.CreateDirectory(Path.Combine(all, "Other"));
                try
                {
                    var exe = Path.Combine(bin, "game.exe"); File.WriteAllText(exe, ""); File.WriteAllText(Path.Combine(all, "loose.exe"), "");
                    File.WriteAllText(Path.Combine(all, "Game", "game.ini"), "frame_generation = off"); File.WriteAllText(Path.Combine(all, "Other", "other.ini"), "frame_generation = 2x");
                    SettingsStudy.Everyones.Add(all);
                    Must(SettingsStudy.Own(all, exe) == Path.Combine(all, "Game") && SettingsStudy.Own(Path.Combine(all, "Game"), exe) == Path.Combine(all, "Game") && SettingsStudy.Own(all, Path.Combine(all, "loose.exe")) == all, "the build's own folder: " + SettingsStudy.Own(all, exe));
                    Must(SettingsStudy.Of(all, Path.Combine(all, "loose.exe"), "NEW_")[0].Shipped.Count == 0, "another program's settings were taken for this build's");
                    var name = "check-" + Path.GetFileName(all);
                    try { Must(!BuildSettings.Read(name, all, exe).Contains("ships with frame generation on") && BuildSettings.TreeOf(name, bin) == Path.Combine(all, "Game"), "what was kept: " + Json.S(BuildSettings.Kept(name), "frame_generation")); }
                    finally { File.Delete(BuildSettings.FileOf(name)); }
                }
                finally { SettingsStudy.Everyones.Remove(all); Directory.Delete(all, true); }
            });
            step("settings check: the Lab's own line leaves no doubt about what the test asked", () =>
            {
                SettingsCheck.Result run(string log, string pack = "") => SettingsCheck.Run(SettingsCheck.AsGiven(new[] { "NEW_UPSCALER=dlss" + pack }, new[] { "NEW_XESS_FG=", "NEW_FRAME_GENERATION=off" }, null), new[] { "dlss: upscaler: made render=1485x835 output=2560x1440", log });
                Must(run("nothing more").Ok == true, "a silent log: " + run("nothing more").Why);
                Must(run("frame generation by DLSS: 1 generated to each frame of the title (2x)").Ok == false, "generated frames were missed");
            });
            step("settings check: a setting is judged by its own rule only", () =>
            {
                bool? of(string asked, string rule, string log) => SettingsCheck.Run(new[] { asked }, new[] { log }).Items.First(i => i.Name == rule) is var i && i.Asked.Count > 0 ? i.Ok : true;
                Must(of("NEW_CAPTURE=1", "Frame cap", "frame_rate = 60") == true, "a capture setting was judged as a frame cap");
                Must(of("NEW_XESS_FG=off", "Upscaler / RR", "upscaler: dlss") == true, "a frame generation setting was judged as an upscaler");
                Must(of("NEW_FPSCAP=30", "Frame cap", "frame_rate = 60") == false && of("NEW_FRAME_CAP=30", "Frame cap", "frame_rate = 60") == false, "a frame cap is not judged any more");
            });
            step("settings check: a size in the log is not proof of another way to ask for one", () =>
            {
                bool? of(string asked, string log) => SettingsCheck.Run(new[] { asked }, new[] { log }).Items.First(i => i.Name == "Picture size").Ok;
                Must(of("NEW_RESOLUTION=4k", "output=1920x1080") == null, "4k was confirmed by a 1080p picture");
                Must(of("NEW_RENDER_SCALE=quality", "display  drawn at 1280x720 output=2560x1440") == false && of("NEW_RENDER_SCALE=0.5", "display  1280x720 of 2560x1440") == true, "a render scale is not judged by the sizes");
            });
            step("settings check: the size the world is drawn at before the upscaler is not the picture's (Warp 0.1.6)", () =>
            {
                // (as Warp 0.1.6 said it on 30 Dec 2026: its first benchmark was refused for "drawn at another size")
                var log = new[] { "feature: the picture: 2560x1440", "feature: upscaler: DLSS, the world is to be drawn at 1712x960", "the world is drawn at 1712x960, and DLSS makes 2560x1440 of it" };
                SettingsCheck.Result run(string[] lines, string size) => SettingsCheck.Run(new[] { "WARP_RESOLUTION=" + size, "WARP_UPSCALER=dlss", "WARP_UPSCALER_SCALE=0.6667" }, lines);
                bool? of(SettingsCheck.Result r, string rule) => r.Items.First(i => i.Name == rule).Ok;
                var r = run(log, "2560x1440"); Must(of(r, "Picture size") == true && of(r, "Upscaler mode") == true && of(r, "Upscaler / RR") == true, "refused as it was asked: " + r.Why);
                Must(r.Upscaler.OutW == 2560 && r.Upscaler.OutH == 1440 && r.Upscaler.Drawn == "1712×960" && r.Upscaler.Kind == "dlss", $"the sizes: {r.Upscaler.Drawn} to {r.Upscaler.OutW}x{r.Upscaler.OutH}, {r.Upscaler.Kind}");
                Must(of(run(log, "3840x2160"), "Picture size") == false && of(run(log, "1712x960"), "Picture size") == false, "another picture than asked passed");
                Must(of(run(log.Take(1).ToArray(), "3840x2160"), "Picture size") == false && of(run(log.Take(1).ToArray(), "2560x1440"), "Picture size") == true, "without an upscaler the picture's own line is not read");
                Must(of(run(log.Skip(1).Take(1).ToArray(), "2560x1440"), "Picture size") == null, "a size before the upscaler alone says nothing of the picture's");
            });
            step("settings check: a DLSS feature gives the render and output sizes, not the window or a limit", () =>
            {
                var log = new[] { "Ray Reconstruction: to be had", "upscaler: the engine begins with it: at most [1920, 1080], to [3840, 2160], marks 0x29",
                    "DLSS: made for [1920, 1080] to [3840, 2160], model not chosen, number 1" };
                var r = SettingsCheck.Run(new[] { "NEW_UPSCALER=dlss", "NEW_UPSCALER_MODE=performance", "NEW_RESOLUTION=3840x2160" }, log);
                var u = r.Upscaler;
                Must(r.Ok == true && u?.Kind == "dlss" && u.Mode == "performance" && u.Ratio == 0.5 && u.OutW == 3840 && u.OutH == 2160, r.Why);
                Must(u.Line == log[2] && u.Rr == null && u.Preset == null, "the feature must not invent a preset or RR");
                var wrong = SettingsCheck.Run(new[] { "NEW_RESOLUTION=1920x1080", "NEW_UPSCALER_MODE=quality" }, log);
                Must(wrong.Items.Count(i => i.Ok == false) == 2, "the render size passed as output or Performance passed as Quality");
                Must(SettingsCheck.Run(new[] { "NEW_UPSCALER=dlss-rr" }, log).Ok != true, "RR availability was read as RR in use");
                Must(Upscale.Read(log.Take(2).ToArray())?.Ratio is null or 0, "the maximum sizes passed as a picture");
            });
            step("settings check: Ray Reconstruction's own feature gives the sizes, and is in use once it makes the pictures", () =>
            {
                var log = new[] { "Ray Reconstruction: to be had", "upscaler: the engine begins with it: at most [1712, 960], to [2560, 1440], marks 0x29",
                    "Ray Reconstruction: made for [1712, 960] to [2560, 1440], mode 2, model E, number 1", "Ray Reconstruction: makes the pictures now" };
                var r = SettingsCheck.Run(new[] { "NEW_UPSCALER=dlss", "NEW_RR=on", "NEW_UPSCALER_MODE=quality", "NEW_RESOLUTION=2560x1440" }, log); var u = r.Upscaler;
                Must(r.Ok == true && u?.Kind == "dlss" && u.Mode == "quality" && u.Rr == true && u.OutW == 2560 && u.OutH == 1440, r.Why);
                Must(Upscale.Read(log.Take(3).ToArray())?.Rr == null, "a feature only made passed as one in use");
            });
            step("settings check: \"DLSS made in N ms\" gives the sizes too, a limit before it doesn't", () =>
            {
                var log = new[] { "the upscaler: the engine makes one for up to 1920x1080 to 3840x2160 (0x29)", "the upscaler: DLSS made in 144 ms: 1712x960 to 2560x1440 (mode 2, flags 0xb)" };
                var r = SettingsCheck.Run(new[] { "NEW_UPSCALER=dlss", "NEW_UPSCALER_MODE=quality", "NEW_RESOLUTION=2560x1440" }, log); var u = r.Upscaler;
                Must(r.Ok == true && u?.Kind == "dlss" && u.Mode == "quality" && u.OutW == 2560 && u.OutH == 1440, r.Why);
                Must(Upscale.Read(log.Take(1).ToArray())?.Ratio is null or 0, "the largest sizes passed as a picture");
            });
            step("sharing: a run whose settings check couldn't read the upscaler is read again from its log", () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "ltl-reread-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    foreach (var old in new[] { "null", "{\"ratio\":null,\"mode\":null}" })
                    {
                        File.WriteAllText(Path.Combine(dir, "settings-check.json"), "{\"ok\":true,\"upscaler\":" + old + "}"); File.Delete(Path.Combine(dir, "game-log.txt"));
                        Must(Community.Upscale(Community.CheckOf(dir)) == null, "a mode out of nothing");
                        File.WriteAllText(Path.Combine(dir, "game-log.txt"), "DLSS: made for [1704, 960] to [2560, 1440], model M, number 1\n");
                        Must(Community.Upscale(Community.CheckOf(dir)) == "quality", "not read from the log");
                    }
                    File.WriteAllText(Path.Combine(dir, "settings-check.json"), "{\"upscaler\":{\"ratio\":0.5,\"mode\":\"performance\"}}");
                    Must(Community.Upscale(Community.CheckOf(dir)) == "performance", "what the check knew was replaced");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("settings check: styled feature fields after an earlier upscaler message", () =>
            {
                var log = new[] { "upscaler: the title's own upscaler keeps its two thirds of the output",
                    "upscaler: the title made its FidelityFX context upscaler=\"DLSS\" max_render=2560x1440 max_upscale=3840x2160",
                    "DLSS: feature made render\u001b[0m\u001b[2m=\u001b[0m1920x1088 output\u001b[2m=\u001b[0m3840x2160 preset=\"M\"" };
                var r = SettingsCheck.Run(new[] { "NEW_UPSCALER=dlss", "NEW_UPSCALER_MODE=performance", "NEW_RESOLUTION=3840x2160" }, log);
                Must(r.Ok == true && r.Upscaler?.Preset == "M" && r.Upscaler.Changed == null, r.Why);
                var actual = log.Append("dlss_first_dispatch=1 render=1707x960 output=2560x1440").ToArray();
                var live = SettingsCheck.Run(new[] { "NEW_RESOLUTION=2560x1440", "NEW_UPSCALER_MODE=quality" }, actual);
                Must(live.Ok == true && live.Upscaler?.OutW == 2560, "feature size won over the first dispatch");
                Must(log[2].Contains('\u001b'), "checking the log changed it");
            });
            step("settings check: DLSS behind FidelityFX's interface, and motion blur in a line that sums up the settings", () =>
            {
                string[] Log(string by, string blur) => new[] { $"config: read config.toml -> win=Fullscreen res=2560x1440 fps=Uncapped vsync=0 ups={by} q=Quality (67%) fg=2x fg_backend=Off hdr=0 blur={blur}/1",
                    $"ultrawide: FidelityFX FSR render_size output=2560x1440 -> render=1696x960 (backend={by}, quality=Quality (67%))", "graphics settings: 2 written over the preset (motionBlur, sharpenEnabled)" };
                var asked = new[] { "NEW_UPSCALER=dlss", "NEW_MOTION_BLUR=0" };
                var r = SettingsCheck.Run(asked, Log("NVIDIA DLSS", "0")); Must(r.Ok == true && r.Upscaler?.Kind == "dlss", r.Why);
                var other = SettingsCheck.Run(asked, Log("AMD FSR 3", "1")); Must(other.Items.Count(i => i.Ok == false) == 2, "FSR or blur left on passed: " + other.Why);
            });
            step("settings check: DLSS in a build whose part for it is named after FSR (EngineHook Revamped)", () =>
            {
                string line(string from, string what) => "   44.663 #000728  INFO [boot] enginehook_adapter::" + from + ": " + what; var asked = new[] { "ENGINEHOOK_UPSCALER=dlss" }; const string size = "render=[1706, 960] output=[2560, 1440] ";
                var given = line("fsr4::hooks", "upscale: fsr4 inputs dispatch=1 resets=1 " + size + "optional_inputs=[] sharpness=None"); var made = line("fsr4::hooks::dlss", "DLSS feature created " + size + "model=13 effective=13");
                var r = SettingsCheck.Run(asked, new[] { given, made, given.Replace("dispatch=1 ", "dispatch=600 ") }); Must(r.Ok == true && r.Upscaler is { Kind: "dlss", By: "dlss", Mode: "quality", Preset: "M", OutW: 2560, Changed: null }, r.Upscaler?.Kind + " " + r.Upscaler?.Preset + ": " + r.Why);
                r = SettingsCheck.Run(asked, new[] { given }); Must(r.Ok == false && r.Upscaler?.Kind == "fsr", "FSR passed for DLSS: " + r.Why);
            });
            step("settings check: a DLSS feature made far into a long log is still read", () => { var made = "DLSS: made for [1920, 1080] to [3840, 2160], model not chosen"; Must(SettingsCheck.Window(Enumerable.Repeat("x", 6000).Append(made).Concat(Enumerable.Repeat("x", 1000)).ToArray()).Contains(made), "left out"); });
            step("settings check: a log in colour gives the same page as a plain one", () =>
            {
                var file = Path.Combine(Path.GetTempPath(), "ltl-colour-" + Guid.NewGuid().ToString("N") + ".log"); var asked = new[] { "NEW_UPSCALER=dlss", "NEW_UPSCALER_MODE=performance", "NEW_RESOLUTION=3840x2160" };
                string Page(string e, string m) { File.WriteAllLines(file, new[] { $"DLSS: feature made render{e}{m}={e}1920x1080 output{m}={e}3840x2160 preset{m}={e}\"M\" ray_reconstruction{m}={e}true" }); var r = SettingsCheck.Of("", asked, file, "none"); return Json.Write(SettingsRows.ToJson(r.Page)) + r.Why; }
                try { string plain = Page("", ""), colour = Page("\u001b[0m", "\u001b[2m"); Must(plain == colour && plain.Contains("1920"), plain + " / " + colour); } finally { File.Delete(file); }
            });
            step("settings check: a DLSS preset the log writes small", () => Must(SettingsCheck.Run(new[] { "NEW_DLSS_PRESET=k" }, new[] { "dlss: started preset=k" }).Items.First(i => i.Name == "DLSS preset").Ok == true, "preset k was called not applied"));
            step("runtimes: a second Play waits for the download the first one started", () =>
            {
                int times = 0; var on = new System.Threading.ManualResetEventSlim(); var go = new System.Threading.ManualResetEventSlim();
                Func<string> get = () => { System.Threading.Interlocked.Increment(ref times); on.Set(); go.Wait(5000); return "said"; };
                var a = System.Threading.Tasks.Task.Run(() => Runtimes.Once("game.exe", get)); on.Wait(5000);
                var second = new System.Threading.ManualResetEventSlim(); var b = System.Threading.Tasks.Task.Run(() => { second.Set(); return Runtimes.Once("GAME.exe", get); }); second.Wait(5000); System.Threading.Thread.Sleep(100);   // (a busy PC may start it late)
                Must(!b.IsCompleted, "the second did not wait"); go.Set();
                Must(a.Result == "said" && b.Result == "said" && times == 1, $"downloaded {times} times");
                Must(Runtimes.Once("game.exe", () => null) == null, "a later download was not run");
            });
            step("benchmark presets: they still load after the Lab's folder was moved", () =>
            {
                var name = "selftest-" + Guid.NewGuid().ToString("N").Substring(0, 12); var file = Path.Combine(Lab.Data, "Benchmark presets", name + ".json"); var script = Lab.R(name + "-input.txt"); string kept = null;
                try
                {
                    File.WriteAllText(script, name); var saved = BenchmarkPreset.Save(name, "series-s", new[] { "INPUT_SCRIPT=" + script, "TIMED=44" }, Lab.Root); kept = U.Key(saved.Settings, "INPUT_SCRIPT");
                    foreach (var before in new[] { @"Z:\Old place\Data", "/old place/Data" })
                    {
                        var parts = kept.Split('\\', '/'); var was = string.Join(before[0] == '/' ? "/" : "\\", new[] { before, "Benchmark presets", "files" }.Concat(parts.Skip(parts.Length - 2)));
                        File.WriteAllText(file, Json.Write(new Dictionary<string, object> { ["version"] = 1, ["console"] = "series-s", ["settings"] = new[] { "TIMED=44", "INPUT_SCRIPT=" + was } }));
                        Must(U.Key(BenchmarkPreset.Load(name).Settings, "INPUT_SCRIPT") == kept, "not found after a move from " + before);
                    }
                }
                finally { File.Delete(script); File.Delete(file); if (kept != null) Directory.Delete(Path.GetDirectoryName(kept), true); }
            });
            step("a setup tested again after the Lab's folder was moved: its build is found, in a bin folder too", () =>
            {
                var name = "selftest-moved-" + Guid.NewGuid().ToString("N").Substring(0, 8); var bin = Path.Combine(Lab.Builds, name, "bin"); var kept = Lab.R(name + "-r1-switches.txt"); Directory.CreateDirectory(bin);
                try
                {
                    var exe = Path.Combine(bin, "game.exe"); File.WriteAllText(exe, ""); File.WriteAllLines(kept, new[] { @"REPO=Z:\Old\Data\Builds\" + name + @"\bin", @"EXE=Z:\Old\Data\Builds\" + name + @"\bin\game.exe", "TIMED=30" });
                    var lines = Setups.AgainLines(new Setup { Key = name, Labels = name + "-r1" }, 2, "x", out var problem);
                    Must(lines != null && lines.Contains("REPO=" + bin) && lines.Contains("EXE=" + exe), problem ?? string.Join("; ", lines));
                }
                finally { File.Delete(kept); Directory.Delete(Path.Combine(Lab.Builds, name), true); }
            });
            step("a setting that knows only on and off is given the word, not 1 or 0", () =>
            {
                var tree = Path.Combine(Path.GetTempPath(), "ltl-words-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tree);
                try
                {
                    File.WriteAllText(Path.Combine(tree, "s.rs"), "const T: &[Choice] = &[c(\"on\", x), c(\"off\", y)];\nSetting { label: \"Haze\", about: \"a\", page: Page::Picture, choices: T, env: Some(\"NEWGAME_HAZE\") }\n");
                    File.WriteAllText(Path.Combine(tree, "a.rs"), "match var(\"NEWGAME_WORD\") {\n\"off\" => 0,\n\"on\" => 1,\n_ => 2 }\nmatch var(\"NEWGAME_BOTH\") {\n\"0\" | \"off\" => 0,\n\"1\" | \"on\" => 1,\n_ => 2 }\n");
                    var read = new System.Threading.ManualResetEventSlim(); if (SettingsInfo.FromSource(tree, "NEWGAME_", read.Set) == null) read.Wait(10000);
                    string kind(string k) { var i = SettingsInfo.Of(k, SettingsInfo.FromSource(tree, "NEWGAME_", null)); return i.Kind + " " + string.Join("/", i.Choices.Select(c => c.Key)); }
                    Must(kind("NEWGAME_HAZE") == "choice on/off" && kind("NEWGAME_WORD") == "choice on/off" && kind("NEWGAME_BOTH") == "bool ", kind("NEWGAME_HAZE") + ", " + kind("NEWGAME_WORD") + ", " + kind("NEWGAME_BOTH"));
                }
                finally { Directory.Delete(tree, true); }
            });
            step("deleting a build takes that build only, not its other versions", () =>
            {
                KnownBuild B(string dir, string info = "local build") => new KnownBuild { Name = dir, Info = info, Dir = Path.Combine(Lab.Builds, Paths.Local(dir)), Exe = Path.Combine(Lab.Builds, Paths.Local(dir), "game.exe") };
                var v9 = B("Darner/0.9"); var v10 = B("Darner/1.0"); var alone = B("Beer/bin/x64"); var top = B("Vodka"); var under = B("Vodka/old");
                var all = new List<KnownBuild> { v9, v10, alone, top, under, B("Beer/bin", "preset of Beer") };
                Must(KnownBuild.FolderOf(v10, all) == v10.Dir && KnownBuild.AlsoIn(v10.Dir, v10, all) == null, "one of two versions: " + KnownBuild.FolderOf(v10, all));
                Must(KnownBuild.FolderOf(alone, all) == Path.Combine(Lab.Builds, "Beer"), "a build alone in its folder: " + KnownBuild.FolderOf(alone, all));
                Must(KnownBuild.AlsoIn(KnownBuild.FolderOf(top, all), top, all) == under, "a build with another one inside it could be deleted whole");
            });
            step("a build unpacked into Builds is noticed once its program is there", () =>
            {
                var root = Path.Combine(Path.GetTempPath(), "ltl-arrive-" + Guid.NewGuid().ToString("N")); var none = new List<KnownBuild>();
                try
                {
                    var tree = Path.Combine(root, "newgame-1.0"); var bin = Path.Combine(tree, "bin"); Directory.CreateDirectory(bin); Directory.CreateDirectory(Path.Combine(root, "_work"));
                    bool At(List<KnownBuild> l, double minutes = 0) => Data.BuildArrived(l, root, DateTime.UtcNow.AddMinutes(minutes));
                    Must(!At(none), "an empty folder is taken for a build");
                    var exe = Path.Combine(bin, OperatingSystem.IsWindows() ? "newgame.exe" : "newgame");
                    // (a made-up VIctory fork's program: the start of a Linux one, which Windows does not look at)
                    var b = new byte[(1 << 20) + 4096]; b[0] = 0x7F; b[1] = (byte)'E'; b[2] = (byte)'L'; b[3] = (byte)'F'; b[16] = 2; System.Text.Encoding.ASCII.GetBytes("run --execute\0NEWGAME_GAME_DIR\0").CopyTo(b, 4096);
                    File.WriteAllBytes(Path.Combine(root, "_work", Path.GetFileName(exe)), b); Must(!At(none), "a work folder is taken for a build"); File.WriteAllBytes(exe, b);
                    if (Engine.FindExe(tree) == null) throw new Exception("the stand-in is not taken for a game's program");
                    Must(At(none), "it is not noticed"); Must(!At(none, 31), "an old folder is looked through for ever");
                    Must(!At(new List<KnownBuild> { new KnownBuild { Name = "other", Dir = bin } }), "a build that is listed is read again and again");
                }
                finally { Directory.Delete(root, true); }
            });
            step("a build still being copied is not taken for a whole one", () =>
            {
                var tree = Path.Combine(Path.GetTempPath(), "ltl-whole-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path.Combine(tree, "bin")); var file = Path.Combine(tree, "bin", "data.pack");
                try
                {
                    File.WriteAllText(file, "x"); Must(!Data.Settled(tree, DateTime.UtcNow), "just written"); Must(Data.Settled(tree, DateTime.UtcNow.AddSeconds(60)), "quiet for a minute");
                    File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddYears(1)); Must(Data.Settled(tree, DateTime.UtcNow.AddSeconds(60)), "a file dated next year holds it back for ever");
                    if (OperatingSystem.IsWindows()) using (File.Open(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) Must(!Data.Settled(tree, DateTime.UtcNow.AddSeconds(60)), "a file still open for writing");
                }
                finally { Directory.Delete(tree, true); }
            });
            step("a build pack put in while the Lab is open counts without a restart", () =>
            {
                Directory.CreateDirectory(Packs.Dir); var file = Path.Combine(Packs.Dir, "selftest-late.txt"); string seen = Engine.PacksSeen; int again = Engine.LookAgainMs;
                try
                {
                    Engine.LookAgainMs = 100; Must(Engine.Named("selftest-late") == null, "there already"); File.WriteAllText(file, "name=selftest-late\nexe=selftest-late.exe\nrun=x\n"); System.Threading.Thread.Sleep(150);
                    Must(Engine.Named("selftest-late") != null && Engine.PacksSeen != seen, "not noticed"); File.Delete(file); System.Threading.Thread.Sleep(150); Must(Engine.Named("selftest-late") == null, "still there once deleted");
                }
                finally { Engine.LookAgainMs = again; File.Delete(file); Engine.Reload(); }
            });
            step("the first build of a kind: its program is found once its build pack is here, not only when it is added again", () =>
            {
                string program = Os.Name == "Windows" ? "selftest-first-run.exe" : "selftest-first-run", pack = $"name=selftest-first\nsystem={Os.Name.ToLowerInvariant()}\nexe={program}\ndetect=exe:{program}\nrun=x\n";
                var tree = Path.Combine(Path.GetTempPath(), "ltl-first-" + Guid.NewGuid().ToString("N")); var index = Path.Combine(Packs.Dir, "index-cache.txt"); Directory.CreateDirectory(Packs.Dir); Directory.CreateDirectory(Path.Combine(tree, "bin"));
                var before = File.Exists(index) ? File.ReadAllText(index) : null; var get = Packs.Download; var agreed = Lab.Get("PacksApproved", "");
                try
                {
                    File.WriteAllText(Path.Combine(tree, "bin", program), "x"); File.WriteAllText(index, pack); Packs.Download = name => pack;
                    var (exe, status) = Runner.AddedAs(tree, "AUTO=1", "PACK_OK=1", "BUILD_ONLY=1");
                    Must(exe == Path.Combine(tree, "bin", program), $"found {exe ?? "nothing"}: {status}");
                }
                finally
                {
                    Packs.Download = get; Lab.Set("PacksApproved", agreed); Directory.Delete(tree, true); foreach (var f in Directory.GetFiles(Packs.Dir, "selftest-first*")) File.Delete(f);
                    if (before != null) File.WriteAllText(index, before); else File.Delete(index);
                    Engine.Reload(); Engine.WriteList();
                }
            });
            step("a build pack: values a setting takes, and the file the Lab starts the build with", () =>
            {
                var e = Packs.Parse("name=selftest-starter\nshown=Zq\nenv=ZQ_\nexe=zq-run.exe,zq.exe\ndetect=exe:zq-run.exe\nstarter=tools/zq/zq-run.exe\nvalues=ZQ_UPSCALER=dlss,xess\nvalues=OTHER_UPSCALER=fsr\n");
                Must(e.Takes("ZQ_UPSCALER", "dlss") && !e.Takes("ZQ_UPSCALER", "fsr") && !e.Takes("ZQ_UPSCALER_SCALE", "dlss") && !e.Takes("OTHER_UPSCALER", "fsr"), "the values it takes");
                Must(Packs.Parse("name=selftest-starter\nexe=zq.exe\nstarter=../zq-run.exe\n").Starter == "", "a starter outside the repository");
                var tree = Path.Combine(Path.GetTempPath(), "ltl-starter-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tree);
                try
                {
                    string said() => Engine.NoStarter(tree, new[] { e }); Must(said() == null, "an empty folder");
                    File.WriteAllText(Path.Combine(tree, "zq.exe"), "x"); Must(said()?.Contains("this is Zq") == true && said().Contains("/tools/zq/zq-run.exe, put it into " + tree), "not named: " + said());
                    File.WriteAllText(Path.Combine(tree, "zq-run.exe"), "x"); Must(said() == null, "it is there");
                }
                finally { Directory.Delete(tree, true); }
            });
            step("a build's parts and settings are read whatever the folders above it are called", () =>
            {
                var root = Path.Combine(Path.GetTempPath(), "ltl-above-" + Guid.NewGuid().ToString("N"));
                try
                {
                    foreach (var above in new[] { "tools", "linux", "vendor", "target", "targets-old" })
                    {
                        var tree = Path.Combine(root, above, "game"); Directory.CreateDirectory(Path.Combine(tree, "crates")); Directory.CreateDirectory(Path.Combine(tree, "target"));
                        File.WriteAllText(Path.Combine(tree, "crates", "a.rs"), "var(\"ABOVE_ONE\")"); File.WriteAllText(Path.Combine(tree, "target", "b.rs"), "var(\"ABOVE_TWO\")");
                        File.WriteAllText(Path.Combine(tree, "Cargo.toml"), "[profile.release]\nlto = true\n"); File.WriteAllText(Path.Combine(tree, "libpart.so.1.2.3"), "");
                        var src = BuildMap.SourceFiles(tree); Must(src.Count == 2 && src.ContainsKey(Path.Combine("crates", "a.rs")), above + ": sources " + string.Join(", ", src.Keys));
                        Must(BuildMap.Bundled(tree).Count == 1 && BuildMap.HowBuilt(tree, null).ContainsKey("lto"), above + ": parts or release settings not found");
                        var read = new System.Threading.ManualResetEventSlim(); if (SettingsInfo.FromSource(tree, "ABOVE_", read.Set) == null) read.Wait(10000); var set = SettingsInfo.FromSource(tree, "ABOVE_", null);
                        Must(set.ContainsKey("ABOVE_ONE") && !set.ContainsKey("ABOVE_TWO"), above + ": settings " + string.Join(", ", set.Keys));
                    }
                }
                finally { Directory.Delete(root, true); }
            });
            step("frame generation written as off in quotes, or with a note, does not ask for it", () =>
            {
                foreach (var (line, asks) in new[] { ("INI=frame_generation = \"off\"", false), ("INI=frame_gen=off # 2x", false), ("ARGS=--frame-generation=\"off\"", false), ("INI=frame_generation = \"fsr\"", true), ("INI=frame_gen=2x # on", true) })
                {
                    var env = new Dictionary<string, string> { ["X_FRAME_GENERATION"] = "on" }; bool put = FrameGenOff.Put("X_", k => true, new[] { line }, env).Count > 0;
                    Must(put == !asks, line);
                }
            });
        }
    }
}
