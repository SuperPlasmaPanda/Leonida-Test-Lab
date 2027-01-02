// The programs that run GTA VI on a PC ("engines"). VIctory and its forks are built into the Test Lab.
// Every other kind (XCL, ScarlettPort, Vilocity, AnyXboxX, Kelvaroq, the PS5 ones) is a "build pack": a small
// text file in the Test Lab's GitHub repo (packs\<name>.txt) that is downloaded only when a build of that kind
// is added and the user agrees. A pack says what the program is called, how it is started, which tools it needs
// and, when its own guide has extra build steps, those steps from a short fixed list (see Packs.cs).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    class Engine
    {
        public string Name = "", Shown = "", Exe = "", Package, Run = "", Env = "", Note = "", Size = "", Ultrawide, ShapeSize, Settings = "", Prepare = "", Save = "", SavesConvert = "", SavesInto = "", StorageInto = "", Flight = "", Starter = "";
        // The pack's settings for a test: name and value. One written {OTHER} takes the value of that setting of the run, and is left out without it.
        // screenOf: the screen that is exactly as large as a size ("2560x1440"), by name; null: none. A window with a title bar
        // does not fit on such a screen, and the desktop makes it smaller (COSMIC: 1706x896 for 2560x1440, 21 Dec 2026), so the
        // picture fills that screen instead of getting a window its size (exact_screen).
        public string ExactScreen;
        public IEnumerable<(string Name, string Value)> TestSettings(Func<string, string> run, Func<string, string> screenOf = null)
        {
            var size = ExactScreen != null && ShapeSize != null ? run(ShapeSize) : null; var screen = string.IsNullOrEmpty(size) ? null : screenOf?.Invoke(size);
            if (screen != null) foreach (var d in ExactScreen.Split(' ')) { var kv = d.Split(new[] { '=' }, 2); if (kv.Length < 2) continue; yield return (kv[0], kv[1].Replace("{screen}", screen).Replace("{screen_sdl}", kv[1].Contains("{screen_sdl}") ? Os.Desktop.ScreenSdlName(screen) : "")); }
            foreach (var d in InTests)
            {
                if (screen != null && d.EndsWith("={" + ShapeSize + "}")) continue;
                var kv = d.Split(new[] { '=' }, 2); if (kv.Length < 2) continue; var other = System.Text.RegularExpressions.Regex.Match(kv[1], @"^\{([A-Z][A-Z0-9_]*)\}$");
                var value = other.Success ? run(other.Groups[1].Value) : kv[1]; if (!other.Success || !string.IsNullOrEmpty(value)) yield return (kv[0], value);
            }
        }
        // The pack's settings for Play, where neither the build nor the person sets them (play): a build that opens in a small
        // window by itself fills the main screen, as the Windows builds do. {main_screen}, {main_screen_sdl}: that screen's name.
        public string[] InPlay = new string[0];
        public IEnumerable<(string Name, string Value, string Screen)> PlaySettings(Func<string> mainScreen)
        {
            foreach (var d in InPlay)
            {
                var kv = d.Split(new[] { '=' }, 2); if (kv.Length < 2) continue; var v = kv[1]; string on = null;
                if (v.Contains("{main_screen")) { var s = mainScreen?.Invoke(); if (string.IsNullOrEmpty(s)) continue; on = s; v = v.Replace("{main_screen}", s).Replace("{main_screen_sdl}", v.Contains("_sdl}") ? Os.Desktop.ScreenSdlName(s) : ""); }
                yield return (kv[0], v, on);
            }
        }
        // The screen a person set for the game themselves, by its name alone (DP-2 27" is DP-2); null: none.
        public static string ScreenNamed(string value) { var s = (value ?? "").Trim().Split(' ')[0]; return s == "" ? null : s; }
        public static string MainScreen() { var s = Os.Desktop.ScreenSize(); return s.Width > 0 ? Os.Desktop.ScreenOfSize(s.Width, s.Height) : null; }
        public string[] Exes = new string[0], Detect = new string[0], Needs = new string[0], Steps = new string[0], Defaults = new string[0], NoCap = new string[0], InTests = new string[0], Own = new string[0], Values = new string[0];
        public bool Ps5, Console, VictoryKin, CacheOutside, PressEnter, PressPad, KeyMasks, LockedTests;   // (LockedTests: the locked tests were seen to work in this kind of build)
        // A build that keeps everything in a folder of the person's own, and its settings in a file there (OwnHome.cs)
        public string Home = "", HomeSaves = "", IniFile = "", SavesLayout = "";
        public string[] HomeCopy = new string[0], HomeFresh = new string[0], HomeNeeds = new string[0], Ini = new string[0];
        public bool OwnProgram;   // (the game's own program made to run on Windows, not one that runs the game: Hustler.cs)
        // {gamefile} the Xbox game's exe, {game} its folder, {eboot} the PS5 game's eboot.bin, {ps5} its folder, {args} the test's own arguments
        public static readonly Engine Victory = new Engine { Name = "victory", Shown = "VIctory", Exe = "victory.exe", Exes = new[] { "victory.exe" }, Package = "victory", Env = "VICTORY_", Console = true,
            Run = "run \"{gamefile}\" --execute {args}", Note = "Xbox Series files; VIctory and every fork of it (built into the Test Lab)", Detect = new[] { "package:victory" }, Needs = new[] { "rust" } };

        static Engine[] all; static string packsSeen; static long packsLooked;
        // (a pack put in, changed or taken away while the Lab is open counts too: its folder is looked at again every 2 s at most)
        internal static int LookAgainMs = 2000;   // (a check looks sooner)
        public static Engine[] All
        {
            get
            {
                var now = all; if (now != null && Environment.TickCount64 - packsLooked < LookAgainMs) return now;
                var packs = Packs.Stamp(); bool changed = packsSeen != null && packs != packsSeen; packsLooked = Environment.TickCount64;
                if (now != null && !changed) return now;
                packsSeen = packs; all = now = new[] { Victory }.Concat(Packs.Installed()).ToArray(); if (changed) WriteList();
                return now;
            }
        }
        public static void Reload() { all = null; }
        // Which packs All was made from: another text once a pack came, changed or went.
        public static string PacksSeen { get { _ = All; return packsSeen; } }

        // Only the Test Lab's overlay on screen, in tests and in Play: every build's own fps/stats panel is turned off by its
        // own switch. The switch names are the family's (every larp-family build reads <prefix>PERF_OVERLAY; some also show
        // a specs line or performance alerts), set to 0 under the program's own prefix (OfExe, so a renamed fork's too) and
        // VICTORY_'s. A build that reads none of them is not changed (a name nobody reads does nothing). Set last, over the
        // launcher's and the person's own Play settings.
        public static readonly string[] OwnPanels = { "PERF_OVERLAY", "HUD_SPECS", "PERF_ALERTS" };
        public static IEnumerable<string> OwnPanelSwitches(string exe)
        {
            var pre = new[] { "VICTORY_", OfExe(exe)?.Env }.Concat(Prefixes).Where(x => !string.IsNullOrEmpty(x)).Distinct();
            return pre.SelectMany(p => OwnPanels.Select(n => p + n));
        }
        public static Engine Named(string n) => All.FirstOrDefault(e => string.Equals(e.Name, (n ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        // (a program of the Hustler family is told by what it is, also when a pack on this PC names a file like it)
        public static Engine OfExe(string exe) { var f = U.Leaf(exe ?? ""); if (Hustler.Library(exe) != null) return Probe(exe); return All.FirstOrDefault(e => e.Exes.Any(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase))) ?? Probe(exe); }
        public static bool IsGameExe(string exe) => OfExe(exe) != null;
        public static IEnumerable<string> ProcNames => All.SelectMany(e => e.Exes).Concat(Probed().Where(p => p[3] != "").Select(p => p[0])).Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase);
        // A game's program: of a name known here, or one that is a game by what is in it (a new build, or a new name for one, that this Lab has not met yet).
        public static bool KnownGame(string exe) => ProcNames.Contains(Path.GetFileNameWithoutExtension(exe ?? ""), StringComparer.OrdinalIgnoreCase) || IsGameExe(exe);
        // The settings prefixes of every kind of build known here (VICTORY_, the packs', the recognised forks').
        public static IEnumerable<string> Prefixes => All.Select(e => e.Env).Concat(Probed().Select(p => p[3])).Where(x => !string.IsNullOrEmpty(x)).Distinct();

        // A VIctory fork with no pack of its own (larp, Darner, VODKA, Legend and whatever comes next) is recognised from its
        // program: every fork keeps VIctory's `run <game> --execute` and names its settings <PREFIX>_GAME_DIR. The prefix is
        // read from the exe once and kept in Data\App\programs-2.txt (path|size|date|prefix; no prefix: not a game), which
        // the window, the helper and agents share. So a new fork needs no pack and no change here.
        static string ProbedFile => Path.Combine(Lab.P("App"), "programs-2.txt");   // (probed.txt until 3.0.2, when a launcher could be taken for the game; programs.txt until 4.0.7, when VISE could be)
        static DateTime probedAt; static string[][] probedRows = new string[0][];
        static readonly Dictionary<string, Engine> kin = new Dictionary<string, Engine>(StringComparer.OrdinalIgnoreCase);
        static string[][] Probed()
        {
            lock (kin)
            {
                try { var t = File.GetLastWriteTimeUtc(ProbedFile); if (t != probedAt) { probedRows = U.Lines(ProbedFile).Select(l => l.Split('|')).Where(p => p.Length == 4).ToArray(); probedAt = t; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                return probedRows;
            }
        }
        public static string PrefixIn(byte[] program) => PrefixIn(new ProgramText(program));
        static string PrefixIn(ProgramText program) { var words = program.Which(LauncherWords); return words.Contains(Executes) && !IsLauncherWindow(words) ? SettingsPrefix(program) : ""; }
        // VISE, the script host for mods, is built into some games' programs and brings its own VISE_GAME_DIR: never the game's own name
        // where there is another (Engine Hook Enhanced 3.3, 1 Jan 2027: taken for VISE_, so none of a test's settings reached it).
        const string ScriptHost = "VISE";
        // The prefix of the settings a program or library reads, by its <PREFIX>_GAME_DIR; "": it has none.
        internal static string SettingsPrefix(ProgramText program)
        {
            const string end = "_GAME_DIR"; var best = program.All(new Regex($"(?<![A-Z0-9_])[A-Z][A-Z0-9]{{2,14}}{end}(?![A-Z0-9_])")).GroupBy(m => m.Substring(0, m.Length - end.Length)).OrderBy(g => g.Key == ScriptHost).ThenByDescending(g => g.Count()).FirstOrDefault();
            // (a name of two words, SUSPECT_NATIVE_: only one that its other settings have too)
            var two = program.All(new Regex($"(?<![A-Z0-9_])[A-Z][A-Z0-9]{{2,14}}_[A-Z][A-Z0-9]{{2,14}}{end}(?![A-Z0-9_])")).GroupBy(m => m.Substring(0, m.Length - end.Length)).OrderByDescending(g => g.Count()).FirstOrDefault();
            // (both kinds in one library: Xiaohu Native also names the settings of the older engine beside it. Its own is the one it speaks of most)
            if (two != null && two.Count() > (best?.Count() ?? 0) && program.Count(new List<Regex> { new Regex("(?<![A-Z0-9_])" + two.Key + "_[A-Z]") })[0] >= 3) return two.Key + "_";
            if (best != null) return best.Key + "_";
            // (texts lie end to end in a program, so the name may have another's end in front of it, and the next behind: DIRLARP_GAME_DIRLARP. The right
            //  start is the one the program's other settings have, standing by themselves)
            var glued = program.First(new Regex("[A-Z0-9]{3,25}" + end)); if (glued == null) return "";
            var w = glued.Substring(0, glued.Length - end.Length);
            var names = Enumerable.Range(0, w.Length - 2).Select(i => w.Substring(i)).Where(p => char.IsLetter(p[0])).ToList(); var times = program.Count(names.Select(p => new Regex("(?<![A-Z0-9_])" + p + "_[A-Z]")).ToList());
            var own = names.Zip(times, (name, n) => (Name: name, Times: n)).OrderByDescending(p => p.Times).FirstOrDefault();
            return own.Times >= 3 ? own.Name + "_" : "";
        }
        // A launcher with a window of its own that starts the game's program: it knows `run <game> --execute` and <PREFIX>_GAME_DIR
        // too (Arc VI, VIBox, Fortuna). Told by what only one of them has: the launcher what draws its window (a web page, egui),
        // the game's program the Windows calls with which it lays out the console's memory.
        static bool IsLauncherWindow(ICollection<string> words) => DrawsWindow.Any(words.Contains) && !LaysOutMemory.Any(words.Contains);
        const string Executes = "--execute"; static readonly string[] DrawsWindow = { "WebView2", "tauri", "egui" };
        static string[] LauncherWords => DrawsWindow.Concat(LaysOutMemory).Append(Executes).ToArray();
        static readonly string[] LaysOutMemory = { "VirtualAlloc2", "MapViewOfFile3" };
        // The program that is the game itself, not another that only knows how to start it (a pack's own: by its name).
        public static bool IsGame(string exe) { var e = OfExe(exe); return e != null && (!e.VictoryKin || RunsGame(exe)); }
        // Does this program run the game (`run <game> --execute`, its settings named <PREFIX>_GAME_DIR), as every VIctory
        // fork's does? A launcher window that only starts such a program does not.
        public static bool RunsGame(string exe) => Probe(exe) != null;
        public static Engine Probe(string exe)
        {
            try
            {
                if (Hustler.Library(exe) is string library) return OwnProgramOf(exe, library);
                var fi = new FileInfo(exe ?? ""); if (!fi.Exists || !Os.Processes.IsProgram(fi.FullName) || fi.Length < (1 << 20) || fi.Length > (500L << 20)) return null;
                string size = fi.Length.ToString(), date = fi.LastWriteTimeUtc.Ticks.ToString();
                var row = Probed().FirstOrDefault(p => string.Equals(p[0], fi.FullName, StringComparison.OrdinalIgnoreCase) && p[1] == size && p[2] == date);
                var env = row != null ? row[3] : PrefixIn(new ProgramText(fi.FullName));
                if (row == null) lock (kin) try { Directory.CreateDirectory(Path.GetDirectoryName(ProbedFile)); File.AppendAllText(ProbedFile, $"{fi.FullName}|{size}|{date}|{env}\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (env == "") return null;
                // (the VI-Ultrawide add-on built into a fork: its program names the add-on's options file and its own switch,
                //  <PREFIX>ULTRAWIDE. So Play's Picture shape needs no pack for VODKA, Beer, Tequila or the next one.)
                string wide = AddOnSwitch(fi.FullName, env);
                lock (kin)
                {
                    if (!kin.TryGetValue(fi.Name + "|" + env + "|" + wide, out var e))
                        kin[fi.Name + "|" + env + "|" + wide] = e = new Engine { Ultrawide = wide, Name = Path.GetFileNameWithoutExtension(fi.Name).ToLowerInvariant(), Shown = Path.GetFileNameWithoutExtension(fi.Name), Exe = fi.Name, Exes = new[] { fi.Name }, Env = env, Console = true, VictoryKin = true, Run = Victory.Run, Note = "A VIctory fork, recognised from its program (" + env + " settings)" };
                    return e;
                }
            }
            catch { return null; }
        }

        // One of the Hustler family (Hustler.cs), kept like the forks: one Engine for a program and its settings names, and a row in
        // programs-2.txt, so the helper knows its process for a game too.
        static Engine OwnProgramOf(string exe, string library)
        {
            var fi = new FileInfo(exe); var env = Hustler.PrefixOf(library); string row = $"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{env}";
            lock (kin)
            {
                if (!Probed().Any(p => string.Join("|", p).Equals(row, StringComparison.OrdinalIgnoreCase))) try { Directory.CreateDirectory(Path.GetDirectoryName(ProbedFile)); File.AppendAllText(ProbedFile, row + "\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            var wide = AddOnSwitch(fi.FullName, env); var key = fi.Name + "|" + env + "|own program|" + wide;
            lock (kin) { if (kin.TryGetValue(key, out var e)) return e; e = Hustler.Kind(fi.Name, env); e.Ultrawide = wide; return kin[key] = e; }
        }
        static string AddOnSwitch(string exe, string env) => ExeWords.Has(exe, "uw-options.ini") && ExeWords.Has(exe, env + "ULTRAWIDE") ? env + "ULTRAWIDE" : null;

        // Does a folder hold this kind of build? Rules: "package:<name>" (a Rust project with a folder apps\<name> or
        // crates\<name>, or whose own package is <name>) and "exe:<file>" (that file somewhere in it).
        public bool Matches(string tree)
        {
            if (!Directory.Exists(tree ?? "")) return false;
            foreach (var rule in Detect)
            {
                var kv = rule.Split(new[] { ':' }, 2); if (kv.Length != 2) continue; var v = kv[1].Trim();
                try
                {
                    if (kv[0] == "package")
                    {
                        var cargo = Path.Combine(tree, "Cargo.toml"); if (!File.Exists(cargo)) continue;
                        if (Directory.Exists(Path.Combine(tree, "apps", v)) || Directory.Exists(Path.Combine(tree, "crates", v)) || Regex.IsMatch(File.ReadAllText(cargo), "(?m)^name\\s*=\\s*\"" + Regex.Escape(v) + "\"")) return true;
                    }
                    else if (kv[0] == "exe" && FindFile(tree, v) != null) return true;
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            return false;
        }
        // Whether the pack says that a setting takes a value: for a build whose small starter doesn't hold the words itself.
        public bool Takes(string setting, string value) => Values.Any(l => l.StartsWith(setting + "=", StringComparison.OrdinalIgnoreCase) && l.Substring(setting.Length + 1).Split(',').Contains(value, StringComparer.OrdinalIgnoreCase));
        // A build that is started with a file of the Lab's own (a pack's starter), which isn't in its folder: what to do. Null: nothing is missing.
        public static string NoStarter(string tree, IEnumerable<Engine> kinds)
        {
            foreach (var e in kinds.Where(e => e.Starter != ""))
            {
                var file = U.Leaf(e.Starter); if (FindFile(tree, file) != null) continue;
                if (e.Exes.Where(x => x != file).Select(x => FindFile(tree, x)).FirstOrDefault(p => p != null) is string program)
                    return $"this is {e.Shown}, and the Test Lab starts it with a small file that is not there: {file}. Get it from github.com/{Report.Repo}/blob/main/{e.Starter}, put it into {Path.GetDirectoryName(program)}, allow it to run as a program (chmod +x {file}), then add the folder again";
            }
            return null;
        }
        static string FindFile(string tree, string name)
        {
            try { return Directory.GetFiles(tree, name, SearchOption.AllDirectories).Where(p => !Paths.Has(p, @"\deps\") && !Paths.Has(p, @"\build\CMakeFiles")).OrderBy(p => p.Length).FirstOrDefault(); } catch { return null; }
        }
        // A ready game exe somewhere in a folder (the shortest path wins), of this engine or of any.
        public static string FindExe(string tree, Engine only = null)
        {
            if (!Directory.Exists(tree ?? "")) return null;
            if (only == null && SetUp.ProgramIn(tree) is string made) return made;   // (got ready by the build's own tool: over the parts it was made from)
            // (one walk of the folder for every name, not one per name: a source tree with its build output is big)
            var exes = ExesIn(tree);
            // (a finished program made for Windows before a VIctory fork beside it: the build's launcher only makes it where it plays with it, VCRR 0.7)
            string Newer(string fork) => only == null && Hustler.Library(fork) == null && exes.FirstOrDefault(p => Hustler.Library(p) != null && Hustler.Lacks(p) == null) is string finished ? finished : fork;
            // (a VIctory fork's pack names its program, but a build may ship a launcher window of the same name beside the
            //  program: bandaid 1.0.7's game was bandaid.exe, 0.0.4's Bandaid.exe is its launcher and bin\larp.exe the game.
            //  A fork's program is the one that runs the game, `run <game> --execute`: a file of that name that does not is passed over.)
            foreach (var e in only != null ? new[] { only } : All) foreach (var x in e.Exes) { var f = exes.FirstOrDefault(p => string.Equals(Path.GetFileName(p), x, StringComparison.OrdinalIgnoreCase) && (!e.VictoryKin || RunsGame(p))); if (f != null) return ForThisPc(e.VictoryKin ? Newer(f) : f); }
            if (only != null) return null;
            // (no program of a known name: one that is a VIctory fork by its own contents, the shortest path first; one that lays
            //  out the console's memory before one that does not, such as a tool of the build's that also starts the game)
            try { var forks = exes.Where(p => Probe(p) != null).ToList(); return forks.Count == 0 ? null : ForThisPc(Newer(forks.FirstOrDefault(p => LaysOutMemory.Any(w => ExeWords.Has(p, w, true))) ?? forks[0])); } catch { return null; }
        }
        // What to say of a folder with programs in it but none the Test Lab can start: a game's program of a kind it does not know,
        // or only the build's launcher, which brings the game's program itself (Fortuna). Null: neither is there.
        public static string WhyNone(string tree)
        {
            try
            {
                if (Hustler.NotSetUp(tree) is string launcher) return $"this build isn't set up yet: it makes its game program from your own copy of the game. Open its launcher ({launcher}) once, let it set itself up, then add the folder again";
                foreach (var p in ExesIn(tree ?? "").Where(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && new FileInfo(p).Length is > (1 << 20) and < (500L << 20)))
                {
                    var s = new ProgramText(p).Which(LauncherWords);
                    if (LaysOutMemory.All(s.Contains)) return $"its game program ({Path.GetFileName(p)}) is of a kind the Test Lab does not know how to start: it runs from the build's own launcher only";
                    if (s.Contains(Executes) && IsLauncherWindow(s)) return $"only the build's launcher ({Path.GetFileName(p)}) is there, not the game's program. Start the launcher once and let it get its files, then add the folder again";
                }
                return Directory.Exists(tree ?? "") ? NoGame(Directory.EnumerateFiles(tree, "*", SearchOption.AllDirectories).Select(Path.GetFileName)) : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return null;
        }
        // The same of a folder with nothing of the kind, from the names of its files: a download still packed, or programs that are no
        // game's. Null: neither.
        internal static string NoGame(IEnumerable<string> files)
        {
            var all = files.ToList(); string[] of(string pattern) => all.Where(f => System.Text.RegularExpressions.Regex.IsMatch(f, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Distinct().ToArray();
            var programs = of(@"\.exe$"); var packed = of(@"\.(zip|7z|rar|tar\.\w+|tgz)$");
            if (programs.Length == 0 && packed.Length > 0) return $"the folder holds no program, only a packed download ({packed[0]}). Unpack it first and add the unpacked folder, or add that file itself";
            return programs.Length == 0 ? null : $"none of its programs is one the Test Lab knows as a GTA VI build ({string.Join(", ", programs.Take(4))}{(programs.Length > 4 ? $" and {programs.Length - 4} more" : "")}). Add the game's own program with \"File...\", or check that the download is whole";
        }
        // A build may ship its program more than once, made for newer processors (larp-znver5.exe, larp-avx2.exe beside larp.exe).
        // Its launcher starts the one for this PC, so a test does too.
        public static string ForThisPc(string exe) => exe == null ? null : ForProcessor(exe, Processor.Kinds());
        internal static string ForProcessor(string exe, IEnumerable<string> kinds)
        {
            try
            {
                string dir = Path.GetDirectoryName(exe), name = Path.GetFileNameWithoutExtension(exe), ext = Path.GetExtension(exe);
                foreach (var k in kinds)
                {
                    var other = Path.Combine(dir, name + "-" + k + ext); if (!File.Exists(other) || !IsGame(other)) continue;
                    // (one far older than the plain program is left from another version, unpacked over)
                    if ((File.GetLastWriteTimeUtc(exe) - File.GetLastWriteTimeUtc(other)).TotalHours < 24) return other;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return exe;
        }
        // Every program of this system in a folder, the shortest path first. Folders that hold only compiler leftovers or source control are not
        // walked (deps, incremental, .fingerprint, build\CMakeFiles, .git): they are most of a source tree's files and never the game.
        static readonly HashSet<string> notWalked = new HashSet<string>(new[] { "deps", "incremental", ".fingerprint", "CMakeFiles", ".git", "node_modules" }, StringComparer.OrdinalIgnoreCase);
        static List<string> ExesIn(string tree)
        {
            // (a Linux pack may name a script as the build's program: one that gives the program its own libraries, say)
            var named = new HashSet<string>(All.SelectMany(e => e.Exes).Where(x => !x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);
            var l = new List<string>(); var todo = new Stack<string>(); todo.Push(tree);
            while (todo.Count > 0)
            {
                var d = todo.Pop();
                try { l.AddRange(Directory.GetFiles(d).Where(f => Os.Processes.IsProgram(f) || Hustler.AnySystem && f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || named.Contains(Path.GetFileName(f)))); foreach (var s in Directory.GetDirectories(d)) if (!notWalked.Contains(Path.GetFileName(s))) todo.Push(s); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            return l.OrderBy(p => p.Length).ToList();
        }
        // The engine of a build's folder, among the built-in one and the packs already on this PC.
        public static Engine OfTree(string tree, string kind = null, string exe = null)
        {
            if (Hustler.Library(exe) != null) return OfExe(exe);   // (over a pack that names a file like it: OfExe)
            var k = Named(kind); if (k != null) return k;
            if (!string.IsNullOrEmpty(exe) && OfExe(exe) != null) return OfExe(exe);
            if (Victory.Matches(tree)) return Victory;
            foreach (var e in All) if (e != Victory && e.Matches(tree)) return FindExe(tree, e) is string own && Hustler.Library(own) != null ? OfExe(own) : e;
            var f = FindExe(tree); return f != null ? OfExe(f) : Victory;
        }
        // The kind of a source folder that no pack and no VIctory name fits: a VIctory fork under a name of its own (RYUKI: apps\larp), whose
        // package and program are named in the source itself. Until it is compiled its settings' names are not known; asked again after
        // that, they are read from the program (Probe). Null: the folder's kind is known, or its program can't be told (SourcePrograms).
        public static Engine OfSource(string tree, string target = null)
        {
            if (All.Any(e => e.Package != null && e.Matches(tree))) return null;
            var programs = SourcePrograms(tree); if (programs.Length != 1) return null;
            var (package, program) = programs[0]; var e = new Engine { Name = program.ToLowerInvariant(), Shown = program, Exe = program + ".exe", Exes = new[] { program + ".exe" }, Console = true, VictoryKin = true, Run = Victory.Run, Note = "A VIctory fork, named by its source code" };
            if (Probe(e.Built(tree, target)) is { OwnProgram: false } known) { e = (Engine)known.MemberwiseClone(); e.Exe = program + ".exe"; }
            e.Package = package; return e;
        }
        // The packages of a Rust source that make a program, with the program's name: those in apps\, else in crates\, else the source's own.
        // Of several, the ones that run the game (`--execute`).
        internal static (string Package, string Program)[] SourcePrograms(string tree)
        {
            try
            {
                (string, string)? of(string dir)
                {
                    var file = Path.Combine(dir, "Cargo.toml"); if (!File.Exists(file)) return null; var toml = File.ReadAllText(file);
                    string named(string table) => Regex.Match(toml, @"(?ms)^\[" + table + @"\]\s*$(?:(?!^\[).)*?^name\s*=\s*""([\w-]+)""") is { Success: true } m ? m.Groups[1].Value : null;
                    var bin = named(@"\[bin\]"); return named("package") is string p && (bin != null || File.Exists(Path.Combine(dir, "src", "main.rs"))) ? (p, bin ?? p) : null;
                }
                foreach (var dirs in new[] { "apps", "crates" }.Select(d => Path.Combine(tree, d)).Select(d => Directory.Exists(d) ? Directory.GetDirectories(d) : new string[0]).Append(new[] { tree }))
                {
                    var all = dirs.Select(d => (Dir: d, Made: of(d))).Where(x => x.Made != null).ToList(); if (all.Count == 0) continue;
                    var run = all.Count == 1 ? all : all.Where(x => Directory.EnumerateFiles(x.Dir, "*.rs", SearchOption.AllDirectories).Any(f => Regex.IsMatch(File.ReadAllText(f), @"\bexecute\b"))).ToList();
                    return (run.Count > 0 ? run : all).Select(x => x.Made.Value).ToArray();
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }
            return new (string, string)[0];
        }
        // Where a build keeps its own files (shader caches, saves of its own). Normally Data\Cache\<build>. An engine that
        // treats the game's folder as read-only (XCL) cannot load its files from inside it: when the Test Lab itself sits
        // inside the game's folder, that engine's cache is kept beside the game's folder ("<the folder above the game>\
        // Leonida Test Lab cache\<build>"); one made inside before is moved there. `moved`: told when that happened.
        // The name of a build's cache folder (Data\Cache\<name>): the build's own name, so every build has a folder of its own.
        // Before 2.0.1 it was the last folder of the build's path ("bin" for <release>\bin\game.exe), which builds could
        // share. A build with no folder of its own yet takes that old folder over (renamed to its own name), so an update
        // never makes it compile its shaders again and the next build with the same old name starts its own. The old one is
        // only used as it is when it cannot be renamed (a game still has it open), and never taken from a build of that name.
        public static string CacheName(string dir)
        {
            var now = U.BuildName(Data.TreeOf(dir ?? "")) ?? ""; if (SetUp.IsMade(dir)) return now;   // (new: no folder of before is its own)
            try
            {
                // (each folder the name passes over, from the program's up: "bin" first, then "runtime", which was a build's name until 3.0.2)
                for (var at = Data.TreeOf(dir ?? ""); U.Leaf(at) is { Length: > 0 } old && now != "" && !string.Equals(old, now, StringComparison.OrdinalIgnoreCase); at = Path.GetDirectoryName(at))
                {
                    string o = Path.Combine(Lab.Cache, old), n = Path.Combine(Lab.Cache, now);
                    if (Directory.Exists(n)) return now;
                    if (!Directory.Exists(o) || Directory.Exists(Path.Combine(Lab.Builds, old))) continue;
                    lock (typeof(Engine)) { if (Directory.Exists(o) && !Directory.Exists(n)) { try { Directory.Move(o, n); } catch { return old; } } }
                    return now;
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return now;
        }
        public string CacheDir(string build, Action<string> moved = null, bool make = true)
        {
            var inside = Path.Combine(Lab.Cache, build);
            try
            {
                var gf = Paths.Bare(GameFolder);
                if (CacheOutside && gf != "" && Paths.In(inside, gf) && Path.GetDirectoryName(gf) != null)
                {
                    var outside = Path.Combine(Path.GetDirectoryName(gf), "Leonida Test Lab cache", build);
                    if (Directory.Exists(inside) && !Directory.Exists(outside)) { Directory.CreateDirectory(Path.GetDirectoryName(outside)); Directory.Move(inside, outside); moved?.Invoke(outside); }
                    if (make) Directory.CreateDirectory(outside); return outside;
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (make) Directory.CreateDirectory(inside); return inside;
        }
        // The settings the build's own launcher would start the game with, asked of a program of the build that prints them (a pack's
        // `settings`): its NAME=value lines, this kind of build's own only. A value with a <place> in it is one it fills in as it starts.
        public string[] AskSettings(string tree, Func<string, string, string> run)
        {
            var words = Args(Settings, null).Split(new[] { ' ' }, 2); var file = FindFile(tree, words[0]);
            // (the folder of the game's program may be deep in the build: the launcher then lies above it)
            for (var up = Path.GetDirectoryName(Paths.Bare(tree)); file == null && up != null && !Paths.Bare(Lab.Builds).Equals(up, StringComparison.OrdinalIgnoreCase); up = Path.GetDirectoryName(up)) if (File.Exists(Path.Combine(up, words[0]))) file = Path.Combine(up, words[0]);
            if (file == null) throw new FileNotFoundException("the build has no " + words[0]);
            return SettingsIn(run(file, words.Length > 1 ? words[1] : ""));
        }
        internal string[] SettingsIn(string said) => (said ?? "").Split('\n').Select(l => l.Trim()).Where(l => Regex.IsMatch(l, "^" + Regex.Escape(Env) + @"[A-Z0-9_]+=[^<>]*$")).ToArray();
        public string Built(string tree, string target = null) => Path.Combine(target ?? Path.Combine(tree, "target"), "release", Os.Name == "Linux" ? Regex.Replace(Exe, @"\.exe$", "") : Exe);
        public string GameFolder => Ps5 ? Lab.Ps5Dir : Lab.GameDir;
        public bool GameOk => Ps5 ? Lab.Ps5Ok(Lab.Ps5Dir) : Lab.GameOk(Lab.GameDir);
        public string Missing => Ps5 ? "the PS5 game folder is not set (the cog, \"PS5 game folder\": the folder with eboot.bin in it)" : "the game folder is not set (the folder with game_scarlett_master.exe in it)";
        public string Args(string template, IEnumerable<string> extra)
        {
            var t = string.IsNullOrWhiteSpace(template) ? Run : template; var x = (extra ?? new string[0]).ToList();
            if (OwnProgram) x.RemoveAll(t.Split(' ').Contains);   // (its launcher passes the same word)
            // (a launcher's own arguments may end with the game's, after "--" (bandaid: `-- -skipToIIS`): the program's
            //  --console goes before that "--", or the game, not the program, would get it)
            int sep = x.IndexOf("--");
            if (sep >= 0)
                for (int i = sep + 1; i < x.Count - 1; i++)
                    if (x[i] == "--console") { var v = x[i + 1]; x.RemoveRange(i, 2); x.InsertRange(sep, new[] { "--console", v }); sep += 2; i++; }
            var a = string.Join(" ", x);
            bool had = t.Contains("{args}");
            t = t.Replace("{gamefile}", Path.Combine(Lab.GameDir ?? "", "game_scarlett_master.exe")).Replace("{game}", U.InQuotes(Lab.GameDir ?? ""))
                 .Replace("{eboot}", Path.Combine(Lab.Ps5Dir ?? "", "eboot.bin")).Replace("{ps5}", U.InQuotes(Lab.Ps5Dir ?? "")).Replace("{args}", a);
            return (had ? t : t + " " + a).Trim();
        }
        // What a pack brings, in plain words (for the question before it is downloaded).
        public string NeedsText()
        {
            var l = new List<string>();
            foreach (var n in Needs)
            {
                if (n == "rust") l.Add(Os.Name == "Linux" ? $"Rust ({Words.CompilerSize}, from rust-lang.org; skipped if already here)" : $"Rust and the Microsoft C++ libraries ({Words.CompilerSize}, from rust-lang.org and Microsoft; skipped if already here)");
                else if (n == "git") l.Add(Os.Name == "Linux" ? "Git (this PC's own)" : "Git (about 40 MB, from Git for Windows' own releases; skipped if Git is already on this PC)");
                else l.Add(n);
            }
            return l.Count == 0 ? "nothing else" : string.Join("; ", l);
        }
        public static void WriteList()
        {
            try
            {
                var l = new List<string> { "Engines on this PC (read-only: written by the app when it starts).", "VIctory is built in. Every other kind is a build pack from the Test Lab's GitHub repo (packs\\<name>.txt), downloaded when a build of that kind is added.",
                    "A build's engine is found from its files. A test can override it with KIND=<name>, EXE=<full path> and RUN=<arguments>.", "A VIctory fork with no pack (larp, Darner, VODKA, Legend, a new one) is recognised from its program: started the way VIctory is, with the settings prefix its exe names (<PREFIX>_GAME_DIR).",
                    "In RUN: {gamefile} = the Xbox game's exe, {game} = its folder, {eboot} = the PS5 game's eboot.bin, {ps5} = its folder, {args} = the test's ARGS.", "" };
                foreach (var e in All) { l.Add("[" + e.Name + "] " + e.Shown + (e == Victory ? "" : "  (build pack)")); l.Add("  exe: " + string.Join(", ", e.Exes)); l.Add("  starts as: <exe> " + e.Run); l.Add("  settings: " + e.Env + "NAME=value lines"); l.Add("  compiled by the Test Lab: " + (e.Package != null ? "yes (cargo build --release -p " + e.Package + ")" : "no, add a ready exe")); if (e.Steps.Length > 0) l.Add("  extra build steps: " + e.Steps.Length); l.Add("  " + e.Note); l.Add(""); }
                var dir = Lab.P("App"); if (Directory.Exists(dir)) File.WriteAllLines(Path.Combine(dir, "engines.txt"), l);
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
    }
}
