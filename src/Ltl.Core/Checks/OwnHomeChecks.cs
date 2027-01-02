// Checks: a build that keeps everything in the person's own folder (OwnHome.cs), its pack, and its log read like every other's. CNF's.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class OwnHomeChecks
    {
        static void Must(bool ok, string why) { if (!ok) throw new Exception(why); }
        static Engine Cnf() { using var s = typeof(Packs).Assembly.GetManifestResourceStream("Ltl.pack.cnf.txt"); using var r = new StreamReader(s); return Packs.Parse(r.ReadToEnd(), anySystem: true); }

        internal static void Run(Action<string, Action> step)
        {
            step("CNF's pack reads whole, here and in the list, and no name in it leads out of its folder", () =>
            {
                var e = Cnf(); Must(e != null && e.Env == "CNF_" && e.PressEnter && e.PressPad && e.LockedTests, "the pack");
                Must(e.Home == "AppData/Local/cnf" && e.HomeSaves == "GameSave" && e.IniFile == "settings.ini" && e.Ini.Length == 16, $"its home: {e.Home}, {e.HomeSaves}, {e.Ini.Length} settings");
                Must(!e.HomeCopy.Contains("GameSave") && !e.HomeCopy.Contains("settings.ini") && e.HomeNeeds.All(e.HomeCopy.Contains), "what is copied from the person");
                // (an older Lab knows none of these keys: it would test on the person's own saves, so its packs must not read there, for want of an exe)
                foreach (var name in new[] { "cnf", "index" }) using (var s = typeof(Packs).Assembly.GetManifestResourceStream($"Ltl.pack.{name}.txt")) using (var r = new StreamReader(s))
                    foreach (var b in r.ReadToEnd().Replace("\r", "").Split("---\n").Where(b => b.Contains("\nhome="))) Must(!b.Contains("\nexe="), "a Lab before 4.1 would take the pack too: " + name);
                Must(OwnHome.CapsItself(e) && !OwnHome.CapsItself(new Engine()), "its own cap line");
                using (var s = typeof(Packs).Assembly.GetManifestResourceStream("Ltl.pack.index.txt")) using (var r = new StreamReader(s))
                    Must(r.ReadToEnd().Replace("\r", "").Split("---\n").Select(b => Packs.Parse(b, true)).Any(x => x?.Name == "cnf" && x.Exe == "cnf.exe" && x.Ini.SequenceEqual(e.Ini) && x.Detect.SequenceEqual(e.Detect)), "it is not in the list of packs");
                var bad = Packs.Parse("name=zz\nexe=zz.exe\nhome=../other\nhome_copy=..,a/b,C:\\x,good.bin\nhome_saves=..\nini_file=../x.ini\nini=no setting\n", true);
                Must(bad.Home == "" && bad.HomeSaves == "" && bad.IniFile == "" && bad.Ini.Length == 0 && bad.HomeCopy.Single() == "good.bin", "a path out of the folder was taken");
            });
            step("a settings file with sections: the test's own line goes over the pack's, in its section", () =>
            {
                var text = OwnHome.Text(OwnHome.Settings(new[] { "a = 1", "[picture] motion_blur = off", "[picture] scale = 0", "b = 2" }, "motion_blur = on; c = 3; [other] a = 9")).Replace("\r", "");
                Must(text == "a = 1\nb = 2\nc = 3\n\n[picture]\nmotion_blur = on\nscale = 0\n\n[other]\na = 9\n", text);
            });
            step("a test's own home: copied once without the saves, as it first was before each start, the benchmark save alone in it", () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "ltl-home-" + Guid.NewGuid().ToString("N")); var writers = new Dictionary<string, Func<string, string, string, string>>(SaveLayout.Writers);
                try
                {
                    string cache = Path.Combine(dir, "cache"), theirs = Path.Combine(dir, "person", "cnf"), save = Path.Combine(dir, "save"); var said = new List<string>(); long asked = 0; string full = null;
                    void put(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, text); }
                    var e = Cnf(); e.SavesLayout = ""; string home = OwnHome.Folder(e, cache), kept = Path.Combine(cache, "home", "kept", "GameSave", "s1"); List<string> told = null;
                    string make(string ini = "motion_blur = off") => OwnHome.Make(e, cache, save, ini, theirs, (f, gb) => { asked = gb; return full; }, _ => { }, said.Add, out told);
                    Must(make()?.Contains("Press Play once") == true, "a build nobody set up was started");
                    put(Path.Combine(theirs, "gamertag.txt"), "Me"); put(Path.Combine(theirs, "xma", "1.bin"), "sound"); put(Path.Combine(theirs, "PersistentLocalStorage", "p"), "accepted");
                    put(Path.Combine(theirs, "GameSave", "mine"), "my save"); put(Path.Combine(theirs, "settings.ini"), "hdr = on"); put(Path.Combine(theirs, "texture_cache", "t"), "big");
                    full = "only 1 GB free"; Must(make() == full && asked == DiskRoom.StartGb + 1 && !Directory.Exists(Path.Combine(home, "xma")), "no room, and copied all the same"); full = null;
                    Must(make()?.Contains("Import the benchmark save once") == true, "started without the benchmark save");
                    put(kept, "benchmark"); Must(make() == null, "not made ready");
                    Must(File.ReadAllText(Path.Combine(home, "xma", "1.bin")) == "sound" && !Directory.Exists(Path.Combine(home, "texture_cache")), "what was copied");
                    Must(Directory.GetFiles(Path.Combine(home, "GameSave")).Select(Path.GetFileName).Single() == "s1", "another save than the benchmark's is in it");
                    Must(File.ReadAllText(Path.Combine(home, "settings.ini")).Contains("[picture]\r\n") && !File.ReadAllText(Path.Combine(home, "settings.ini")).Contains("hdr = on") && told.Contains("FRAME_RATE_CAP=120") && told.Contains("MOTION_BLUR=off"), "its settings: " + string.Join(", ", told));
                    // what the build leaves behind is gone at the next start; the person's folder is not read again
                    put(Path.Combine(home, "GameSave", "autosave"), "newer"); put(Path.Combine(home, "PersistentLocalStorage", "p"), "changed"); put(Path.Combine(home, "running"), ""); put(Path.Combine(theirs, "xma", "2.bin"), "later");
                    Must(make("motion_blur = on") == null && !File.Exists(Path.Combine(home, "GameSave", "autosave")) && !File.Exists(Path.Combine(home, "running")) && File.ReadAllText(Path.Combine(home, "PersistentLocalStorage", "p")) == "accepted" && !File.Exists(Path.Combine(home, "xma", "2.bin")), "the last start's files are still there");
                    Must(told.Contains("MOTION_BLUR=on") && File.ReadAllText(Path.Combine(theirs, "GameSave", "mine")) == "my save" && Directory.GetFiles(theirs, "*", SearchOption.AllDirectories).Length == 7, "the person's own folder was changed");
                    // a layout the Lab can write needs nothing imported
                    e.SavesLayout = "check"; SaveLayout.Writers["check"] = (from, into, _) => { put(Path.Combine(into, "made"), from); return null; };
                    Must(make() == null && File.ReadAllText(Path.Combine(home, "GameSave", "made")) == Path.Combine(save, "7952987A", "saves"), "the layout's writer was not used");
                    SaveLayout.Writers["check"] = (from, into, _) => "it is broken"; Must(make()?.Contains("it is broken") == true && !Directory.Exists(Path.Combine(home, "GameSave")), "a save that was not made was played on");
                }
                finally { SaveLayout.Writers.Clear(); foreach (var w in writers) SaveLayout.Writers[w.Key] = w.Value; try { Directory.Delete(dir, true); } catch (IOException) { } }
            });
            step("the benchmark save in the layout of a build's GameSave folder: header first, its parts counted, under the person's own number", () =>
            {
                // (numbers and bytes as on the PC, 1 Jan 2027: cnf-results/cnf-saves.md)
                Must(SaveLayout.Number("SARC0000") == "f3a9b4e1a0576c96" && SaveLayout.Number("SettingsProfileSettings") == "0b4e25fca06268d0", "a name's number");
                var dir = Path.Combine(Path.GetTempPath(), "ltl-layout-" + Guid.NewGuid().ToString("N"));
                try
                {
                    byte[] list(params object[] parts) => parts.SelectMany(p => p is string w ? BitConverter.GetBytes(w.Length).Concat(System.Text.Encoding.ASCII.GetBytes(w)) : BitConverter.GetBytes((int)p)).ToArray();
                    string title = "00000000-0000-0000-0000-00007952987a", box = Path.Combine(dir, "saves", "0009000000000001", title, "SARC0015~f3ad35e1a05a7da0"), into = Path.Combine(dir, "made"), theirs = Path.Combine(dir, "theirs"); Directory.CreateDirectory(Path.Combine(theirs, "000900000000ABCD"));
                    foreach (var (v, text) in new[] { ("v2", "old"), ("v10", "data") }) { var d = Path.Combine(box, v); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "0"), text); File.WriteAllText(Path.Combine(d, "1"), "head"); File.WriteAllBytes(Path.Combine(d, "manifest"), list("SARC0015", "SARC0015", "Save Game Data", "Save Game Header")); }
                    var write = SaveLayout.Writers[Cnf().SavesLayout]; Must(write(Path.Combine(dir, "saves"), into, theirs) == null, "not written");
                    var to = Path.Combine(into, "000900000000ABCD", "scid-" + title, "f3ad35e1a05a7da0", "v1"); Must(File.ReadAllText(Path.Combine(to, "0")) == "head" && File.ReadAllText(Path.Combine(to, "1")) == "data", "its parts");
                    Must(File.ReadAllBytes(Path.Combine(to, "manifest")).SequenceEqual(list("SARC0015", "SARC0015", 2, "Save Game Header", "Save Game Data")), "its list");
                    Must(write(Path.Combine(dir, "none"), into, theirs) != null, "no save, and nothing said"); File.WriteAllText(Path.Combine(box, "v10", "manifest"), "broken"); Must(write(Path.Combine(dir, "saves"), into + "2", theirs) != null, "a broken list, and nothing said");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("a test's own home: the game is told it under every name, and the pad only where the pack asks", () =>
            {
                var e = Cnf(); var start = new TestEnv(e, new string[0], new[] { "REPO=x" }); var cache = Path.Combine(Path.GetTempPath(), "c");
                start.Bench("save", cache, 4, false); start.ForBuild("save", new string[0], new Dictionary<string, string>(), null); start.Home(OwnHome.Places(cache), new[] { "FRAME_RATE_CAP=120" }); start.Guards(true, true, true);
                foreach (var k in new[] { "USERPROFILE", "LOCALAPPDATA", "APPDATA", "TEMP", "TMP" }) Must(start.Env[k].StartsWith(Path.Combine(cache, "home")), k + "=" + start.Env[k]);
                Must(OwnHome.Folder(e, cache) == Path.Combine(start.Env["LOCALAPPDATA"], "cnf"), "the folder made ready is not the one the game looks in");
                Must(start.Env["LTL_PAD_PRESS"] == "1" && start.PackLines.Contains("FRAME_RATE_CAP=120") && start.Env["CNF_UPSCALE"] == "quality", "pad, settings");
                foreach (var (engine, guard, press) in new[] { (e, false, true), (e, true, false), (new Engine(), true, true) }) { var other = new TestEnv(engine, new string[0], new string[0]); other.Guards(guard, true, press); Must(!other.Env.ContainsKey("LTL_PAD_PRESS"), "a pad nobody asked for"); }
            });
            step("keys and a build's own small windows: one that takes a controller alone never gets a key there", () =>
            {
                var w = new RunWatching("check", new GameWatch()); for (int t = 0; t <= 200; t += 2) w.Game.Add(new GameSample { T = t, Vram = 40, Cpu = 1, Threads = 8, Window = true }, 0.0);
                Must(w.Opening(300) && w.PressHeld(300, padOnly: true) && !w.PressHeld(1440, padOnly: true), "pad only");
                Must(!w.PressHeld(300), "a build that takes keys is held for good in a window that waits for one");
            });
            step("a store of unpacked textures, sound or saves in a build's cache is no shader being made", () =>
            {
                foreach (var p in new[] { @"home\AppData\Local\cnf\texture_cache\a.bin", @"home/AppData/Local/cnf/zlib_cache/1", @"home\AppData\Local\cnf\xma\3", @"home\AppData\Local\cnf\GameSave\x" }) Must(CacheWatch.NotShaders(p), p);
                foreach (var p in new[] { @"home\AppData\Local\cnf\pipelines.blobs", @"home\AppData\Local\NVIDIA\DXCache\x.nvph", @"D:\photos\Lab\Data\Cache\b\home\AppData\Local\cnf\pipelines.blobs", "/home/me/photos/Lab/Data/Cache/b/shaders.bin" }) Must(!CacheWatch.NotShaders(p), p);
            });
            step("settings check: CNF's own log lines (its settings in one line, its size, its cap, the model the driver chose)", () =>
            {
                // (real lines of cnf ee424ca0e9, 1 Jan 2027; the folder's name shortened)
                var log = new[] {
                    @"    0.040530 INFO  host    [14748] settings file E:\x\cnf\settings.ini: dlss_ray_reconstruction off, dlss_ray_reconstruction_model default, reflex on, hdr off, resolution 2560x1440, upscaler dlss, upscaler_quality quality, dlss_model m, sharpening off, frame_generation off, frame_generator auto, frame_rate_cap 120, picture.hair_look soft, picture.motion_blur off, picture.motion_blur_scale 0; every other key of a section at its default",
                    "    5.364916 INFO  d3d12x  [14748] Streamline 2.14.16: DLSS supported, Reflex supported, DLSS Ray Reconstruction supported, NVIDIA Image Scaling supported, DLSS Frame Generation left out (CNF_NO_FRAME_GENERATION=1)",
                    "    5.543259 INFO  d3d12x  [14748] upscaler: DLSS Quality",
                    "    5.650698 INFO  d3d12x  [12244] Reflex: low latency, frame limit 8333 us, 0 for none (8333 us a title frame, 1 shown for each)",
                    "    5.993342 INFO  d3d12x  [12244] DLSS: renders at 1704x960 for the 2560x1440 output",
                    "    9.544464 INFO  d3d12x  [20168] DLSS: viewport 0 in mode 3, output 2560x1440, render size 1707x960 (at least 1280x720, at most 2560x1440), model M asked for",
                    "   72.783461 INFO  d3d12x  [17036 sl.log] DLSS's model: (Quality) Using DRS Overridden Preset L",
                    "  134.796701 INFO  title   [14748] game speed over 60.0 s of play at a cap of 120: true speed but for the long ticks; 48.6 frames a second" };
                var asked = new[] { "CNF_RESOLUTION=2560x1440", "CNF_UPSCALER=dlss", "CNF_UPSCALE=quality", "FRAME_RATE_CAP=120", "FRAME_GENERATION=off", "DLSS_RAY_RECONSTRUCTION=off", "MOTION_BLUR=off", "MOTION_BLUR_SCALE=0" };
                var r = SettingsCheck.Run(asked, log); string said() => string.Join(" | ", r.Items.Where(i => i.Asked.Count > 0).Select(i => i.Name + ": " + i.Ok + " (" + i.Said + ")"));
                Must(r.Ok == true, r.Why + " " + said());
                Must(r.Upscaler.Kind == "dlss" && r.Upscaler.Mode == "quality" && r.Upscaler.Drawn == "1704×960" && r.Upscaler.OutW == 2560 && r.Upscaler.Rr == false && r.Upscaler.Preset == "L", $"upscaler {r.Upscaler.Kind} {r.Upscaler.Mode} {r.Upscaler.Drawn} {r.Upscaler.OutW} {r.Upscaler.Rr} {r.Upscaler.Preset}");
                bool? of(string line, string name) => SettingsCheck.Run(new[] { line }, log).Items.First(i => i.Name == name).Ok;
                Must(of("FRAME_RATE_CAP=60", "Frame cap") == false && of("MOTION_BLUR=on", "Motion blur") == false && of("FRAME_GENERATION=on", "Frame generation") == false && of("CNF_RESOLUTION=3840x2160", "Picture size") == false && of("CNF_UPSCALER=fsr", "Upscaler / RR") == false, "a setting that did not apply passed");
                Must(of("DLSS_MODEL=m", "DLSS preset") == null && of("DLSS_MODEL=l", "DLSS preset") == true, "the model the driver put in the place of the one asked for");
                var other = SettingsCheck.Run(asked.Append("DLSS_MODEL=m"), log); Must(other.Ok == true && other.Why.Contains("DLSS used preset L, set in the NVIDIA driver"), "the driver's own model is no fault of the run, and it is told: " + other.Why);
                Must(!FrameGenOff.Key("CNF_NO_FRAME_GENERATION") && FrameGenOff.Key("CNF_FRAME_GENERATION"), "a switch that turns frame generation off taken for one that turns it on");
            });
        }
    }
}
