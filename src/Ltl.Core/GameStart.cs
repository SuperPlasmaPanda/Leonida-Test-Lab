// What a build is started with for a person: its program, arguments, folder and environment. Play and the shader warm-up both take it
// from here, so the shaders a warm-up makes are the ones Play reads. (A test's settings are its own: RunnerSteps.cs.)
//   StartFor    what differs between the two, each by its name
//   GameStart   Of (nothing written; the cache folder is made), then Write (Play: the game's settings file, the save's layout, the add-on's size)
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class StartFor
    {
        public bool GameByName;     // the game's folder as a setting (a warm-up command takes no path; Play's arguments have it)
        public bool Save;           // the save picked for Play, and the game's own settings in it (a warm-up opens no save)
        public bool SkipIntros;     // the cog's "Go straight into the city": the videos, by the build's own switch (the start screens: StraightIn.cs)
        public bool Screen;         // the build kind's settings for a window on the main screen (a warm-up has none)
        public bool PanelsOff;      // the build's own fps panels off: only the Lab's overlay
        public bool Shape;          // Play's Picture shape
        public bool ProgramFolder;  // started in its program's folder, one whose pack has a prepare command in the game's (else in the build's)
        public static readonly StartFor Play = new StartFor { Save = true, SkipIntros = true, Screen = true, PanelsOff = true, Shape = true };
        public static readonly StartFor WarmUp = new StartFor { GameByName = true, ProgramFolder = true };
    }

    sealed class GameStart
    {
        public string Program, Args = "", Dir, SaveDir, Fill, ShapeNote;   // (Fill: the screen the game is put on; ShapeNote: a line for the play log)
        public List<string> LeftOut = new List<string>();   // (what this program refused at an earlier start: RefusedAtStart.cs)
        public string Cache;   // the build's cache folder; null: the player's own victory folder (HOME=user, from a preset)
        public Dictionary<string, string> Set = new Dictionary<string, string>(NameCase);   // what the Lab passes
        public Dictionary<string, string> Env;                                              // all the game gets: that over the Lab's own environment
        public Engine Kind; string build; Dictionary<string, string> mine, uwSize; Action capFile;
        static StringComparer NameCase => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        // A setting of this kind of build (or VIctory's, which its forks read too).
        public bool Ours(string key) => key.StartsWith("VICTORY_", StringComparison.Ordinal) || !string.IsNullOrEmpty(Kind.Env) && key.StartsWith(Kind.Env, StringComparison.Ordinal);
        // The cache of a build (a preset keeps its own; a build the same cache as its tests). make: false only asks where it is.
        public static string CacheOf(KnownBuild k, Engine kind = null, bool make = true) => (kind ?? Engine.OfExe(k.Exe) ?? Engine.Victory).CacheDir(k.Folder == null ? k.Name : Engine.CacheName(k.Dir), make: make);

        // The save folder a build plays with: My save, or the one its play settings name.
        public static string SaveOf(KnownBuild k) => SaveOf(PlaySets.Of(k.Name), Engine.OfExe(k.Exe) ?? Engine.Victory);
        static string SaveOf(Dictionary<string, string> mine, Engine kind) => mine.TryGetValue(kind.Env + "DATA_DIR", out var d) && d != "" ? d : Lab.MySave;

        // mode: the console Play starts it as (series-x). The rest is for the checks: the environment it starts from, the cog's switch, the
        // main screen's name and the kind of build, all this PC's own when left out.
        public static GameStart Of(KnownBuild k, StartFor what, string mode = null, IDictionary from = null, bool? skipIntros = null, Func<string> mainScreen = null, Engine kind = null)
        {
            var eng = kind ?? Engine.OfExe(k.Exe) ?? Engine.Victory; var g = new GameStart { Kind = eng, build = k.Name, Program = k.Exe, mine = PlaySets.Of(k.Name) }; var set = g.Set;
            // (no setting of any build from the Lab's own environment, as in tests)
            var env = g.Env = new Dictionary<string, string>(NameCase); foreach (DictionaryEntry e in from ?? Environment.GetEnvironmentVariables()) if (((string)e.Key).ToUpperInvariant() is var name && !QueueCheck.GameSetting(name) && !g.Ours(name)) env[(string)e.Key] = (string)e.Value;
            bool has(string key) => set.ContainsKey(key) || env.ContainsKey(key); void put(string key, string value) { if (value == "") set.Remove(key); else set[key] = value; }

            // the values in its launcher's options.ini, then its saved ones, then the player's own for this build: the later one wins, an empty one is not passed
            //  (a build whose game reads that file itself is not given it: those values are the game's to read)
            foreach (var l in (eng.OwnProgram ? LauncherSettings.Of(k, true) : PlaySets.FromLauncher(k)).Concat(k.Settings)) { var kv = l.Split(new[] { '=' }, 2); if (kv.Length == 2 && g.Ours(kv[0])) put(kv[0], kv[1]); }
            var rules = BuildRules.For(eng, k.Exe); foreach (var l in rules.Play) { var kv = l.Split('='); put(kv[0], kv[1]); }
            foreach (var kv in g.mine) if (g.Ours(kv.Key)) put(kv.Key, kv.Value);
            if (what.GameByName) { set["VICTORY_GAME_DIR"] = Lab.GameDir; if (!string.IsNullOrEmpty(eng.Env)) set[eng.Env + "GAME_DIR"] = Lab.GameDir; }
            // The save folder under the build's own prefix too (bandaid and the other packs read LARP_DATA_DIR, not VICTORY_DATA_DIR).
            // A DATA_DIR from the build's play settings wins (e.g. a copy of the test save).
            if (what.Save) { g.SaveDir = SaveOf(g.mine, eng); set["VICTORY_DATA_DIR"] = set[eng.Env + "DATA_DIR"] = g.SaveDir; }
            // A build with its own switch for it skips the videos itself, whatever it calls it; one without is given the game's own argument for it, below.
            if (what.SkipIntros && (skipIntros ?? StraightIn.On)
                && StraightIn.Switch(k.Exe, eng) is string skip) set[skip] = "1";
            // (HOME=user, from a preset: the player's own victory folder, where a launcher release keeps its warmed shaders)
            if (eng.OwnProgram)
            {
                g.Cache = CacheOf(k, eng); string ownCache = Path.Combine(g.Cache, "hustler"), shaders = null;
                // (Play: the program and the shaders the build's own launcher made, if they are finished. The warm-up: they are the first ones of the Lab's copy)
                if (!g.mine.ContainsKey(eng.Env + "CACHE_DIR"))
                    try { if (!what.Save) SetUp.Shaders(k.Exe, ownCache); else if (SetUp.InPlace(k.Exe, ownCache) is { } theirs) (g.Program, shaders) = theirs; }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }
                foreach (var (name, value) in Hustler.Folders(eng, g.Program, g.Cache, mode, shaders: shaders)) if (name.EndsWith("CONSOLE") || !g.mine.ContainsKey(name)) set[name] = value;
                // (its shader warm-up is the game started with one more setting, so it needs a save folder too: Play's, or one of its own while there is none)
                if (!what.Save) { foreach (var (name, value) in Hustler.WarmUpWith(eng)) set[name] = value; if (!g.mine.ContainsKey(eng.Save)) set[eng.Save] = Directory.Exists(Lab.MySave) ? Lab.MySave : Path.Combine(g.Cache, "warm-up save"); }
            }
            else if (!k.Settings.Any(l => l.Trim().Equals("HOME=user", StringComparison.OrdinalIgnoreCase))) set["LOCALAPPDATA"] = g.Cache = CacheOf(k, eng);
            // (a fork that renamed its settings, LARP_ or VCRR_: every VICTORY_ setting is passed under its own name too, as the runner does)
            if (eng.VictoryKin) foreach (var key in set.Keys.Where(x => x.StartsWith("VICTORY_", StringComparison.Ordinal)).ToList()) { var k2 = eng.Env + key.Substring(8); if (!set.ContainsKey(k2)) set[k2] = set[key]; }
            if (what.Save && eng.Save != "") set[eng.Save] = g.SaveDir;   // (the save picked for Play, under the name this kind of build knows)
            foreach (var d in eng.Defaults) { var dv = d.Split(new[] { '=' }, 2); if (dv.Length == 2 && !has(dv[0])) set[dv[0]] = dv[1]; }
            // (where the build's downloaded DLSS, FSR, XeSS and Streamline files are, as its own launcher tells the game)
            foreach (var kv in Runtimes.Folders(g.Program, eng.Env)) if (!has(kv.Key)) set[kv.Key] = kv.Value;
            // (full screen on the main screen, where the build does not do that itself)
            if (what.Screen) foreach (var (name, value, screen) in eng.PlaySettings(mainScreen ?? Engine.MainScreen)) if (!has(name)) { set[name] = value; g.Fill = screen ?? g.Fill; } else if (screen != null) g.Fill = Engine.ScreenNamed(set.TryGetValue(name, out var v) ? v : env[name]);
            if (what.PanelsOff) foreach (var key in Engine.OwnPanelSwitches(k.Exe)) set[key] = "0";   // (Engine.OwnPanels)
            // (no cap as the number every build takes: "unlimited" out of a launcher or an older pick is refused by most, which then stay at 30 fps)
            if (eng.NoCap.Length == 0 && set.TryGetValue(eng.Env + "FRAME_RATE", out var rate) && Community.NoCap(rate)) set[eng.Env + "FRAME_RATE"] = Community.Uncapped;
            // (a build with its cap in a file: Write makes the Lab's copy of it. A warm-up has no use for a cap)
            Community.OffIsOff(eng.Env, w => ExeWords.Has(g.Program, w, true), set);
            var cap = CapFile.Give(eng.Env, w => ExeWords.Has(g.Program, w, true), set, g.Cache ?? CacheOf(k, eng), test: false); if (what.Save) g.capFile = cap;
            // (a fork that refuses the setting for the save folder plays with its own saves, where its launcher has them)
            ForkTakes.Folders(eng, k.Exe, set, g.Cache); rules.Folders(set, g.Cache);
            if (what.Shape) g.ShapeNote = PictureShape.Apply(eng, k.Exe, set, g.mine, out g.uwSize);
            rules.Without(set);
            foreach (var kv in set) if (string.IsNullOrEmpty(kv.Value)) env.Remove(kv.Key); else env[kv.Key] = kv.Value;

            // One --console only, as in the runner: VIctory stops at once when given two, and a `victory play` build's saved launch
            // already has one (--console series-x). Play's own (the X/S picked in the window) wins.
            if (mode != null)
            {
                var saved = Runner.DropConsole(k.Args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
                if (what.SkipIntros && (skipIntros ?? StraightIn.On)) saved = StraightIn.PastVideos(eng, k.Exe, saved);
                g.Args = eng == Engine.Victory ? $"run \"{Path.Combine(Lab.GameDir, "game_scarlett_master.exe")}\" {string.Join(" ", rules.Without(new[] { "--console", mode, "--execute" }.Concat(saved)))}".Trim()
                    : eng.Args(null, rules.Without(saved.Concat(ForkTakes.Console(eng, k.Exe) ? new[] { "--console", mode } : new string[0])));
            }
            g.LeftOut = RefusedAtStart.For(g.Program); if (g.LeftOut.Count > 0) g.Args = RefusedAtStart.LeaveOut(g.LeftOut, g.Args, set, env);
            g.Dir = !what.ProgramFolder ? k.Dir : eng.Prepare != "" ? Lab.GameDir : Path.GetDirectoryName(k.Exe);
            return g;
        }

        // The arguments of the build's own warm-up command (WarmCmd says which it has), asked of the program with these settings: on a
        // worker. false: it needs its cache folder and the build has none yet (its first start makes it).
        public bool WarmArgs(string command)
        {
            Args = command; if (command != "prepare-shaders" && command != "precompile") return true;
            var at = new Dictionary<string, string>(Set, StringComparer.OrdinalIgnoreCase);
            if (Cache == null) at["LOCALAPPDATA"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
            Args = Runner.PrepArgs(Program, command, at); return Args != null;
        }

        // Before Play: what the game reads from files. Returns why the save could not be given to the build; null: all is ready.
        public string Write()
        {
            // The game's own settings that Play sets (INI:<key>, e.g. motion blur): written into the game's settings file in that save.
            // A key Play wrote before and no longer sets goes back to the game's default.
            try
            {
                bool ini(string x) => x.StartsWith("INI:", StringComparison.OrdinalIgnoreCase); var spec = new List<string>();
                foreach (var key in mine.Keys.Where(ini).Concat(Lab.Get("PlayIniKeys." + build, "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
                {
                    var v = mine.TryGetValue(key, out var ov) ? ov : ""; v = Regex.IsMatch(v, "^(1|on|true|yes)$", RegexOptions.IgnoreCase) ? "on" : Regex.IsMatch(v, "^(0|off|false|no)$", RegexOptions.IgnoreCase) ? "off" : v == "" ? "default" : v;
                    spec.Add(key.Substring(4).ToLowerInvariant() + " = " + v);
                }
                if (spec.Count > 0) foreach (var file in Ini.InSave(SaveDir, Program)) Ini.Set(file, string.Join("; ", spec), null);
                Lab.Set("PlayIniKeys." + build, string.Join(",", mine.Keys.Where(ini)));
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (Kind.Save != "" && SaveLayout.Make(Kind, Program, SaveDir) is string noSave) return noSave;
            if (uwSize != null) try { foreach (var file in PictureShape.UwInis(Program).ToList()) PictureShape.SetUwOptions(file, uwSize); } catch (Exception ex) { ShapeNote = "Picture shape: not applied (" + ex.Message + ")"; }
            try { capFile?.Invoke(); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }
            Hustler.Give(Program, Env); return null;
        }

        public ProcessStartInfo Info()
        {
            var psi = new ProcessStartInfo(Program, Args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Dir };
            psi.Environment.Clear(); foreach (var kv in Env) psi.Environment[kv.Key] = kv.Value; return psi;
        }
        // The same as the block a tracked start takes (Os.Processes.Start).
        public string Block() { var sb = new StringBuilder(); foreach (var kv in Env.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)) sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0'); return sb.Append('\0').ToString(); }
        // The settings passed, as lines (the play log's, and what a session's settings check goes by).
        public List<string> Passed() => Env.Keys.Where(Ours).OrderBy(x => x).Select(x => x + "=" + Env[x]).ToList();
    }
}
