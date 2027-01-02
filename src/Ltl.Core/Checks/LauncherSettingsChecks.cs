// A tester's report, 30 Dec 2026: Vodka Continued stood at 60 fps in the Lab with 120 picked in its own launcher, the cap could not be
// changed on the Play page, and it made a second set of shaders. Everything here is made up; no name is a real build's.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class LauncherSettingsChecks
    {
        internal static void Run(Action<string, Action> step) { Cap(step); Launcher(step); Asked(step); }
        static void Asked(Action<string, Action> step) => step("a download refused for a warm-up is not asked for again by the test behind it", () =>
        {
            int asked = 0; bool May(DateTime queued, bool answer, string tool = "refused-by-the-check") => SetUp.MayFetch(tool, queued, () => { asked++; return answer; });
            var together = DateTime.UtcNow; bool first = May(together, false), behind = May(together, true); int once = asked;
            bool other = May(together, true, "another-of-the-check"), later = May(DateTime.UtcNow.AddSeconds(1), true);
            if (first || behind || once != 1) throw new Exception($"asked {once} times for two tests put in line together"); if (!other || !later || asked != 3) throw new Exception("another build, or one started after the no, is not asked for");
        });
        static void Launcher(Action<string, Action> step) => step("reported bug: Play takes the cap and the finished shaders of the build's own launcher (Vodka Continued)", () =>
        {
            void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            string real = Lab.Root, top = Directory.CreateTempSubdirectory("ltl-launcher-").FullName;
            try
            {
                Lab.Init(Path.Combine(top, "Lab")); BuildNames.Forget(); U.ForgetNames(); Hustler.AnySystem = true;
                string build = Path.Combine(top, "games", "new-win64"), own = Path.Combine(build, "native"), roaming = Path.Combine(top, "roaming"), home = Path.Combine(roaming, "app.someone.new"), native = Path.Combine(home, "cache", "native"), made = Path.Combine(native, "0abc"), save = Lab.MySave;
                HustlerChecks.Unready(own, made); File.WriteAllText(Path.Combine(native, "current"), "0abc\n"); var tool = Path.Combine(own, "new-native.exe"); File.WriteAllText(tool, "pc-program newgame_game.dll --fetch LOCALAPPDATA new-native plan|prepare|play <game folder>");
                File.WriteAllText(Path.Combine(build, "New.exe"), "launcher app.someone.new\0"); var library = Hustler.Maker(own).Value.Library; string players = Path.Combine(home, "cache");
                var exe = SetUp.Ready(tool, library, players); Must(SetUp.MadeFrom(exe) == tool && SetUp.MadeFrom(tool) == null, "the tool it was made with: " + SetUp.MadeFrom(exe));
                var k = new KnownBuild { Name = "new-win64", Dir = Path.GetDirectoryName(exe), Exe = exe, Args = "", Settings = new string[0] };
                string ini = Path.Combine(home, "data", "7952987A", "settings.ini"), mine = Path.Combine(save, "7952987A", "settings.ini"), config = Path.Combine(home, "launcher-config.json"); foreach (var f in new[] { ini, mine }) Directory.CreateDirectory(Path.GetDirectoryName(f));
                string got() => string.Join(" ", LauncherSettings.Of(k, true, roaming));
                const string text = "# mine\r\nframe_rate = 60\r\nframe_rate = 120 ; fps\r\nvsync = default\r\n\r\n; V-Sync. NEWG_VSYNC wins over it.\r\nlive_vsync = off\r\nupscaler = dlss\r\nvolume = 3\r\n"; File.WriteAllText(ini, text);
                Must(got() == "", "without a launcher's config: " + got()); File.WriteAllText(config, "{\"paths\":{\"dataDir\":\"\",\"cacheDir\":null}}");
                Must(got() == "NEWG_FRAME_RATE=120 NEWG_VSYNC=off", "only what is picked and the program knows: " + got()); Must(LauncherSettings.Folders(tool, true, roaming)?.Cache == players, "where its shaders are");
                File.WriteAllText(mine, "frame_rate = 60\r\n"); Must(got() == "NEWG_FRAME_RATE=120 NEWG_VSYNC=off", "a cap another build left in the Lab's save hides it (still 60 fps in 4.0.4): " + got()); File.Delete(mine);
                var data = Path.Combine(top, "elsewhere"); Directory.CreateDirectory(Path.Combine(data, "7952987A")); File.WriteAllText(Path.Combine(data, "7952987A", "settings.ini"), "Frame_Rate=144");
                File.WriteAllText(Path.Combine(build, "launcher-config.json"), System.Text.Json.JsonSerializer.Serialize(new { paths = new { dataDir = data } })); Must(got() == "NEWG_FRAME_RATE=144", "a portable launcher's own folder: " + got()); File.WriteAllText(Path.Combine(build, "launcher-config.json"), "{ not"); Must(got() == "", "a broken config"); File.Delete(Path.Combine(build, "launcher-config.json"));
                File.WriteAllText(Path.Combine(build, "New.exe"), "another"); File.SetLastWriteTimeUtc(Path.Combine(build, "New.exe"), DateTime.UtcNow.AddMinutes(-9)); Must(got() == "", "another program's settings are taken: " + got()); Must(File.ReadAllText(ini) == text, "the player's file was changed");

                // the shaders: finished for the launcher's own program, so that one is played; a test gets a copy of them, also where the Lab's own are half finished
                string theirs = Path.Combine(native, "cache"), pc = Path.Combine(theirs, "pipelines", "pc"), ours = Path.Combine(top, "ours"); Directory.CreateDirectory(pc); void Finished(string cache, int n) { Directory.CreateDirectory(Path.Combine(cache, "pipelines", "pc")); File.WriteAllBytes(Path.Combine(cache, "pipelines", "pc", "finished-a1.bin"), new byte[n * 16]); }
                Must(SetUp.InPlace(exe, ours, players) == null, "started before any shader is finished"); Must(SetUp.Shaders(exe, ours, players) == null, "copied without a list");
                // (Play begins with a copy of what the launcher has, unless that is finished: then its own program is started)
                var beside = Path.Combine(build, "launcher-config.json"); File.WriteAllText(beside, System.Text.Json.JsonSerializer.Serialize(new { paths = new { cacheDir = players } })); using (var big = File.Create(Path.Combine(pc, "created.bin"))) big.SetLength(21 << 20);
                var kept = Path.Combine(GameStart.CacheOf(k), "hustler", "pipelines", "pc", "created.bin"); Finished(theirs, Hustler.Whole); File.WriteAllText(Path.Combine(pc, "collected.txt"), ""); Must(TakeOver.Begin(k, new[] { k }, players: players) == null && !File.Exists(kept), "a finished set is copied for nothing");
                Finished(theirs, 5); Must(TakeOver.Begin(k, new[] { k }, players: players) != null && File.Exists(kept), "the launcher's unfinished set is not found"); foreach (var f in new[] { beside, Path.Combine(pc, "created.bin"), Path.Combine(pc, "finished-a1.bin"), Path.Combine(pc, "collected.txt") }) File.Delete(f);
                int madeFiles = Directory.GetFiles(made).Length; Finished(theirs, Hustler.Whole); File.WriteAllText(Path.Combine(pc, "collected.txt"), ""); File.WriteAllText(Path.Combine(pc, "card.bin"), "half"); File.WriteAllText(Path.Combine(pc, "ready-1.bin"), "");
                Must(SetUp.InPlace(exe, ours, players) == (Path.Combine(made, "newgame.exe"), theirs), "the launcher's own is not played: " + SetUp.InPlace(exe, ours, players));
                Must(SetUp.Shaders(exe, ours, players) != null && string.Join(" ", Directory.GetFiles(Path.Combine(ours, "pipelines", "pc")).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal)) == "card.bin collected.txt finished-a1.bin ready-1.bin", "the test's copy"); Must(SetUp.Shaders(exe, ours, players) == null, "copied again");
                string oursPc = Path.Combine(ours, "pipelines", "pc"); Finished(ours, 900); File.WriteAllText(Path.Combine(oursPc, "stopped.bin"), ""); Must(SetUp.Shaders(exe, ours, players) != null && new FileInfo(Path.Combine(oursPc, "finished-a1.bin")).Length == Hustler.Whole * 16 && !File.Exists(Path.Combine(oursPc, "stopped.bin")) && Directory.GetDirectories(ours).Length == 1, "a half finished set is not replaced");
                Finished(ours, Hustler.Whole - 50); Must(SetUp.Shaders(exe, ours, players) == null, "copied for a handful"); Finished(ours, Hustler.Whole + 500); Must(SetUp.Shaders(exe, ours, players) == null, "a fuller set of the Lab's is lost");
                void List(string cache, int n, byte driver) { var b = new byte[64 + n * 48]; b[24] = driver; File.WriteAllBytes(Path.Combine(cache, "pipelines", "pc", "pipelines.list"), b); }
                List(theirs, Hustler.Whole, 1); Finished(ours, Hustler.Whole / 4); List(ours, Hustler.Whole / 4, 7); Must(SetUp.Shaders(exe, ours, players) == null, "a set of the newer driver is lost");
                File.SetLastWriteTimeUtc(Path.Combine(oursPc, "pipelines.list"), DateTime.UtcNow.AddDays(-1)); Must(SetUp.Shaders(exe, ours, players) != null, "a set of the older driver stays"); Must(File.Exists(Path.Combine(pc, "ready-1.bin")) && Directory.GetFiles(made).Length == madeFiles, "the launcher's folder was changed");
                // (seen on a PC, 30 Dec 2026, Vodka Continued 1.1.4: all 99,611 were finished, finished-*.bin still had the 8,232 of a run stopped halfway, and
                //  ready-*.bin said the rest with the length of pipelines.list, 4,781,392)
                Finished(theirs, 8232); List(theirs, 99611, 1); void Ready(long length) => File.WriteAllBytes(Path.Combine(pc, "ready-0123456789abcdef.bin"), Encoding.ASCII.GetBytes("HPCDONE4").Concat(new byte[16]).Concat(BitConverter.GetBytes(length)).Concat(new byte[16]).ToArray());
                Finished(ours, 0); File.Delete(Path.Combine(oursPc, "ready-1.bin")); List(ours, 0, 1); Must(SetUp.InPlace(exe, ours, players) == null, "a set stopped halfway is played"); Ready(4781392); Must(SetUp.InPlace(exe, ours, players) != null, "a finished set isn't seen"); Ready(4781392 + 48); Must(SetUp.InPlace(exe, ours, players) == null, "a set that lost some is played");
                Ready(4781392); Must(SetUp.Shaders(exe, ours, players) != null && SetUp.Shaders(exe, ours, players) == null, "the finished set isn't copied once"); File.Delete(Path.Combine(oursPc, "ready-0123456789abcdef.bin")); File.Delete(Path.Combine(oursPc, "pipelines.list")); Finished(theirs, Hustler.Whole); File.Delete(Path.Combine(pc, "ready-0123456789abcdef.bin"));
                Finished(ours, Hustler.Whole + 1); Must(SetUp.InPlace(exe, ours, players) == null, "the Lab's fuller set is left"); File.AppendAllText(Path.Combine(made, "newgame_game.dll"), "2"); Finished(ours, 0); Must(SetUp.InPlace(exe, ours, players) == null, "another version's program is played");
                Must(Hustler.Folders(Engine.OfExe(exe), exe, top, "", shaders: theirs).Contains(("NEWG_CACHE_DIR", theirs)), "its shader folder is not passed");
            }
            finally { Hustler.AnySystem = false; Lab.Init(real); BuildNames.Forget(); U.ForgetNames(); Directory.Delete(top, true); }
        });

        static void Cap(Action<string, Action> step) => step("reported bug: a build with its frame cap in its own settings file is not held at 60 fps (Coroq)", () =>
        {
            void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            var top = Directory.CreateTempSubdirectory("ltl-cap-").FullName;
            try
            {
                string own = Path.Combine(top, "graphics.json"), cache = Path.Combine(top, "cache"), copy = Path.Combine(cache, "settings", "play-graphics.json"), tests = Path.Combine(cache, "settings", "test-graphics.json");
                const string text = "{\"format\": \"newg-graphics\", \"frame_rate_cap\": 60, \"frame_rate_vrr\": true, \"upscaler\": \"xess\"}"; File.WriteAllText(own, text); File.SetLastWriteTimeUtc(own, DateTime.UtcNow.AddHours(-1));
                bool has(string w) => new[] { "NEWG_GRAPHICS_FILE", "newg-graphics", "frame_rate_vrr", "unlimited" }.Contains(w);
                Dictionary<string, string> Start(string rate, bool test, Func<string, bool> knows = null, string named = null) { var set = new Dictionary<string, string>(); if (rate != null) set["NEWG_FRAME_RATE"] = rate; if (named != null) set["NEWG_GRAPHICS_FILE"] = named; CapFile.Give("NEWG_", knows ?? has, set, cache, test, own)?.Invoke(); return set; }
                System.Text.Json.Nodes.JsonNode In(string f, string key) => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))[key];
                string said(Dictionary<string, string> set) => string.Join(" ", set.Select(x => x.Key + "=" + x.Value));
                var l = said(Start(null, false)); Must(l == "", "Play without a cap picked: " + l);
                l = said(Start("120", false)); Must(l == "NEWG_GRAPHICS_FILE=" + copy && (int)In(copy, "frame_rate_cap") == 120 && (string)In(copy, "upscaler") == "xess" && (bool)In(copy, "frame_rate_vrr"), "Play at 120: " + l);
                File.WriteAllText(copy, File.ReadAllText(copy).Replace("xess", "fsr")); foreach (var off in new[] { "unlimited", "1000", "0" }) { Start(off, false); Must((int)In(copy, "frame_rate_cap") == 0 && (string)In(copy, "upscaler") == "fsr", "Off (" + off + "), and what was changed in the game's menu stays"); }
                File.SetLastWriteTimeUtc(own, DateTime.UtcNow.AddHours(1)); Start("30", false); Must((string)In(copy, "upscaler") == "xess" && (int)In(copy, "frame_rate_cap") == 30, "the player's newer file");
                l = said(Start(null, true)); Must(l == "NEWG_GRAPHICS_FILE=" + tests && (int)In(tests, "frame_rate_cap") == 0 && !(bool)In(tests, "frame_rate_vrr") && In(tests, "background_frame_cap") == null, "a test is capped: " + l);
                Must(File.ReadAllText(own) == text, "the player's file was changed"); File.Delete(own); Start(null, true); Must((string)In(tests, "format") == "newg-graphics" && (int)In(tests, "frame_rate_cap") == 0, "without a file of the player's");
                l = said(Start("60", false, named: "mine")); Must(l == "NEWG_GRAPHICS_FILE=mine", "a file somebody named: " + l); l = said(Start("60", false, w => w == "unlimited")); Must(l == "NEWG_FRAME_RATE=60", "another build: " + l);
            }
            finally { Directory.Delete(top, true); }
        });
    }
}
