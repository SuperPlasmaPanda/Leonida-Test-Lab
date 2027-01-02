// Regression checks for the tester's report of 30 Dec 2026: Vodka Continued was added, Coroq got its name and was gone. Both have their
// program in a folder called "native", which was the name of both, whichever folder had been picked.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class ReportNativeChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            Names(step); Alike(step); Broken(step);
            step("a bug report has the end of the last shader preparation, without the person's folders", () =>
            {
                string at = Lab.R("selftest-prep-r1-prep"), home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                try
                {
                    File.WriteAllText(at + ".log", "reading\n"); File.WriteAllText(at + ".err", "error: the following required arguments were not provided:\n  <EXE>\n" + Path.Combine(home, "Games", "x.exe") + "\n");
                    foreach (var f in new[] { ".log", ".err" }) File.SetLastWriteTimeUtc(at + f, DateTime.UtcNow.AddMinutes(1));
                    var logs = BugReport.RecentLogs("", ""); var said = string.Join("\n", logs.Select(l => l.Value));
                    Must(said.Contains("selftest-prep-r1") && said.Contains("required arguments were not provided"), "not in the report"); Must(!said.Contains(Path.Combine(home, "Games")), "with the person's folder"); Must(logs.Count <= BugReport.LogsMax, logs.Count + " parts");
                }
                finally { File.Delete(at + ".log"); File.Delete(at + ".err"); }
            }); Ready(step); Real(step);
            Told(step);
            step("one start that failed never takes the Benchmark from a build it worked in, nor does the Lab's own add-on beside it", () =>
            {
                var dir = Lab.R("selftest-gaveup"); Directory.CreateDirectory(dir); var exe = Path.Combine(dir, "game.exe"); File.WriteAllText(exe, "1"); string[] world = { "bench route: the world is shown" }, nothing = { "bench route: x loaded, 5 zones" };
                void Is(bool gaveUp, string when) { if (LockedTest.GaveUp(exe) != null != gaveUp) throw new Exception(when + ": " + (gaveUp ? "still tried" : "given up")); }
                try
                {
                    string[] closed(int code) => new[] { "crash record of a", "likely cause: x", Crash.ExitLine(code) };
                    foreach (var code in new[] { 0, 1, -1, 0, 1 }) LockedTest.Flown(exe, nothing, record: closed(code)); Is(false, "the person closed the game five times before its first good run");
                    LockedTest.Flown(exe, nothing, record: closed(unchecked((int)0xC0000005))); LockedTest.Flown(exe, nothing, again: true); Is(false, "one crash and the runner's own second go");
                    LockedTest.Flown(exe, nothing); Is(true, "a second start that failed"); LockedTest.Flown(exe, world); Is(false, "it got there");
                    for (int i = 0; i < 4; i++) LockedTest.Flown(exe, nothing); Is(false, "it worked once, then failed four times");
                    File.WriteAllText(exe, "another"); LockedTest.Flown(exe, nothing); LockedTest.Flown(exe, nothing); Is(true, "a new program that never worked");
                    if (RouteBench.Host() is string ours) { File.Copy(ours, Path.Combine(dir, "xinput1_4.dll")); if (LockedTest.HostOfItsOwn(exe, dir)) throw new Exception("the Lab's own add-on is taken for the build's script host"); }
                }
                finally { Directory.Delete(dir, true); }
            });
        }
        // Everything this tester was asked for, in one report: the mixed-up names, the build that had only its deck timed, three closed games,
        // the build that isn't ready and the shader command that was refused. Nothing private in it, and never more than the relay takes.
        static void Told(Action<string, Action> step) => step("a bug report alone tells what was wrong in the tester's Lab of 30 Dec, holds nothing private and fits", () =>
        {
            string real = Lab.Root, top = Directory.CreateTempSubdirectory("ltl-told-").FullName, me = Environment.UserName.Length >= 3 ? Environment.UserName : "someone";
            try
            {
                Lab.Init(Path.Combine(top, "Users", me, "My secret folder", "Lab")); BuildNames.Forget(); U.ForgetNames(); Hustler.AnySystem = true; Directory.CreateDirectory(Lab.R("launchers")); Directory.CreateDirectory(Lab.R("before-repair"));
                string Add(string build, string folder, string exe)
                {
                    var dir = Path.Combine(top, "Users", me, "games", build, folder); Directory.CreateDirectory(dir); var at = Path.Combine(dir, exe); if (!File.Exists(at)) File.WriteAllText(at, build);
                    File.WriteAllText(Runner.LaunchFile(dir), string.Join("\r\n", "its own defaults", at, "", dir) + "\r\n"); return at;
                }
                var vodka = Path.Combine(top, "Users", me, "games", "vodka-continued", "native"); HustlerChecks.Unready(vodka, Path.Combine(top, "made")); File.Copy(Path.Combine(top, "made", "newgame.exe"), Path.Combine(vodka, "newgame.exe")); Add("vodka-continued", "native", "newgame.exe");
                Add("coroq-1.6.1", "native", "coroq-engine.exe"); var larp = Add("LarpSandwich_2", "", "larp.exe"); for (int i = 0; i < 2; i++) LockedTest.Flown(larp, new[] { "bench route: x loaded, 5 zones" });
                File.WriteAllText(Lab.R("display-names.txt"), "native=VODKA\r\n"); File.WriteAllText(Lab.R(Path.Combine("before-repair", "display-names.txt")), "native=VODKA\r\n");
                foreach (var (k, v) in new[] { ("ReportLabId", "0123456789abcdef"), ("PlayIniKeys.native", "secretvalue"), ("Note:native", "secretnote"), ("CommunityName", "secretname"), ("WarmUp", "1") }) Lab.Set(k, v);
                for (int i = 1; i <= 3; i++)
                {
                    var at = Lab.R($"LarpSandwich_2-r{i}"); File.WriteAllText(at + "-status.txt", "failed: the game closed after 9 s"); File.WriteAllLines(at + "-crash.txt", new[] { "crash record of LarpSandwich_2", "likely cause: x", i == 1 ? "exception: 0xc0000005 in larp.dll (21:43:10)" : "", Crash.ExitLine(i == 1 ? unchecked((int)0xC0000005) : 1) });
                }
                File.WriteAllText(Lab.R("EngineHook-warm-status.txt"), "not run: the build's shader preparation did not finish (it ended with code 2)");
                BugReport.ToolStarted(BugReport.PrepAt("EngineHook-warm"), Path.Combine(top, "Users", me, "hook.exe"), "precompile --jobs 8 \"" + Path.Combine(top, "Users", me, "x y", "game.exe") + "\""); BugReport.ToolEnded(BugReport.PrepAt("EngineHook-warm"), "ended by itself with exit code 2 after 0.1 min"); File.WriteAllText(Lab.R("EngineHook-warm-prep.err"), "error: the following required arguments were not provided:\n  <EXE>\n");
                Directory.CreateDirectory(Path.Combine(Lab.Cache, "LarpSandwich_2", "data")); File.WriteAllText(Path.Combine(Lab.Cache, "LarpSandwich_2", "data", "crashes.log"), "larp: panic on thread main in " + Path.Combine(top, "Users", me, "a.rs"));
                var play = Lab.R(Path.Combine("play", "coroq-1.6.1-20261229-230000")); Directory.CreateDirectory(play); File.WriteAllText(Path.Combine(play, "session.json"), "{\"build\":\"coroq-1.6.1\",\"started\":\"2026-12-29T23:00:00\",\"seconds\":8,\"exit_code\":1,\"end\":\"closed\"}");

                BugReport.ToolStarted(Lab.R("build-setup"), "vodka-native.exe", "prepare --fetch"); BugReport.ToolEnded(Lab.R("build-setup"), "ended by itself with exit code 7"); File.WriteAllText(Lab.R("build-setup.err"), "could not download it"); var warm = Lab.R(Path.Combine("play", "beer-preload"));
                BugReport.ToolStarted(warm, "beer.exe", "prepare-shaders"); BugReport.ToolEnded(warm, "ended by itself, exit code 5"); File.WriteAllText(warm + ".log", "warm said"); File.WriteAllText(warm + ".log.err", "warm wrong");
                File.WriteAllText(MixedUp.Done, "nobody can tell which one it was meant for"); File.WriteAllText(Lab.R("lab-updates.txt"), "from 4.0.1 to 4.0.2: installed, restarting");

                Dictionary<string, object> Sent(string words) => BugReport.MakeUser(true, "t", words, "coroq-1.6.1", null, BugReport.RecentLogs("coroq-1.6.1", "")); var r = Sent("m"); var said = string.Join("\n", Json.L(r, "logs").Select(l => Json.S(l, "text")));
                foreach (var w in new[] { "coroq-1.6.1: shown as", "coroq-engine.exe in \"native\"", "a name kept for no build: native, shown as \"VODKA\"", "display-names: native=VODKA", "PlayIniKeys is kept for: native", "ONLY THE DECK IS TIMED", "NOT READY: ", "LarpSandwich_2-r1: E91, failed: the game closed after 9 s; ended by itself with exit code -1073741819", "LarpSandwich_2-r3: E96, failed: the game closed after 9 s; exit code 1: closed from outside", "EngineHook-warm: E27, not run: ", "hook.exe precompile --jobs 8", "ended by itself with exit code 2", "required arguments were not provided", "panic on thread main", "8 s, exit code 1: closed", "exception: 0xc0000005 in larp.dll", "exit code 7", "could not download it", "beer.exe prepare-shaders", "exit code 5", "warm said", "warm wrong", "nobody can tell which", "4.0.1 to 4.0.2: installed", "WarmUp=1" })
                    Must(said.Contains(w), $"not in the report: {w}\n{said}");
                var whole = Json.Write(r); Must(!said.Contains("0123456789abcdef"), "the Lab's ID stands in the logs"); foreach (var w in new[] { "secret", top }) Must(!whole.Contains(w), $"left in the report: {w}\n{said}"); Must(!System.Text.RegularExpressions.Regex.IsMatch(said, @"[\\/]" + System.Text.RegularExpressions.Regex.Escape(me) + @"[\\/]"), "the person's name: " + said);
                // the same Lab with every log as long as it gets, in letters that take three bytes: what tells most stays
                var much = string.Join("\r\n", Enumerable.Range(0, 400).Select(i => $"{i} " + new string('\u4e16', 250))); foreach (var f in new[] { "runner-events.txt", "runner-errors.txt", "rejected-runs.txt", "skipped-errors.txt", "window-errors.txt", "window-freezes.txt", "x-r1-ztrx.log", "x-r1-ztrx.err" }) File.WriteAllText(Lab.R(f), much);
                File.WriteAllText(play + ".log", much); File.WriteAllText(Path.Combine(play, "crash.txt"), much); File.WriteAllText(Path.Combine(play, "settings.txt"), much);
                r = Sent(new string('\u4e16', BugReport.MessageMax)); int size = System.Text.Encoding.UTF8.GetByteCount(Json.Write(r)); said = string.Join("\n", Json.L(r, "logs").Select(l => Json.S(l, "text")));
                Must(size <= BugReport.BytesMax && Json.L(r, "logs").Count <= BugReport.LogsMax && Json.L(r, "logs").All(l => Json.S(l, "name").Length <= 80 && Json.S(l, "text").Length <= BugReport.LogMax), $"{size} bytes, {Json.L(r, "logs").Count} logs");
                foreach (var w in new[] { "coroq-1.6.1: shown as", "LarpSandwich_2-r1: E91, failed", "hook.exe precompile" }) Must(said.Contains(w), "lost when it is long: " + w);
            }
            finally { Hustler.AnySystem = false; Lab.Init(real); BuildNames.Forget(); U.ForgetNames(); Directory.Delete(top, true); }
        });
        // (the files themselves: Vodka Continued's download unpacked in the folder VODKA_CONTINUED names, by hand only)
        internal static void Real(Action<string, Action> step)
        {
            if (Environment.GetEnvironmentVariable("VODKA_CONTINUED") is not { Length: > 0 } dir) return;
            step("Vodka Continued's own files: its ready program is found, its helper is no game", () =>
            {
                // (its bytes only: Linux takes no Windows program for one)
                var games = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories).Where(f => Engine.PrefixIn(File.ReadAllBytes(f)) != "").Select(Path.GetFileName).ToArray();
                if (string.Join(" ", games) != "vodka-continued.exe") throw new Exception("taken for games: " + string.Join(" ", games));
                Hustler.AnySystem = true; try { if (Path.GetFileName(SetUp.Tool(Hustler.Maker(dir)?.Tool ?? "")) != "vodka-native.exe") throw new Exception("the tool that gets it ready is not found"); } finally { Hustler.AnySystem = false; }
                if (U.BuildName(Path.Combine(dir, "native")) != Path.GetFileName(dir)) throw new Exception("named " + U.BuildName(Path.Combine(dir, "native")));
            });
        }
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
        // A Lab as 4.0.1 left it (public issue 75): three builds with their program in "native", one name for all, one of them removed.
        static void Broken(Action<string, Action> step) => step("a Lab whose builds were mixed up puts itself right once, and touches neither builds nor results", () =>
        {
            string real = Lab.Root, top = Directory.CreateTempSubdirectory("ltl-mixed-").FullName;
            try
            {
                Lab.Init(Path.Combine(top, "Lab")); BuildNames.Forget(); U.ForgetNames(); Directory.CreateDirectory(Lab.R("launchers"));
                string Add(string build, string folder, string exe)
                {
                    var dir = Path.Combine(top, "games", build, folder); Directory.CreateDirectory(dir); var at = Path.Combine(dir, exe); File.WriteAllText(at, build);
                    File.WriteAllText(Runner.LaunchFile(dir), string.Join("\r\n", "its own defaults", at, "", dir) + "\r\n"); return at;
                }
                string coroq = Add("coroq-1.6.1", "native", "coroq-engine.exe"), tequila = Add("tequila", "native", "tequila.exe"), vodka = Add("vodka-continued-win64", "native", "larp.exe"), alone = Add("beer", "", "game.exe");
                File.WriteAllText(Lab.R("display-names.txt"), "native=Vodka Continued\r\nbeer=My beer\r\n"); File.WriteAllText(Lab.R("hidden-builds.txt"), "native\r\n");
                var result = Path.Combine(Lab.Results, "native-1229-2200-r1.json"); File.WriteAllText(result, "{}");
                string Files(string dir) => string.Join("\n", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f).Select(f => f + "|" + File.GetLastWriteTimeUtc(f).Ticks + "|" + File.ReadAllText(f)));
                string games = Files(Path.Combine(top, "games")), lists = File.ReadAllText(Lab.R("display-names.txt"));
                var did = MixedUp.Once(); string Of(string exe) => U.BuildName(Path.GetDirectoryName(exe));
                Must(did.Count > 0 && Of(coroq) == "coroq-1.6.1" && Of(tequila) == "tequila" && Of(vodka) == "vodka-continued-win64" && Of(alone) == "beer", "names: " + string.Join(" ", new[] { coroq, tequila, vodka, alone }.Select(Of)));
                Must(U.Names().TryGetValue(Of(vodka), out var shown) && shown == "Vodka Continued" && !U.Names().ContainsKey(Of(coroq)) && !U.Names().ContainsKey(Of(tequila)) && U.Names()["beer"] == "My beer", "the names shown: " + File.ReadAllText(Lab.R("display-names.txt")));
                Must(HiddenBuild.All().Count == 0, "the builds are still hidden"); Must(File.ReadAllText(Lab.R(Path.Combine("before-repair", "display-names.txt"))) == lists, "the copy of its lists");
                Must(Files(Path.Combine(top, "games")) == games && File.ReadAllText(result) == "{}", "a build or a result was touched");
                Must(BuildProgram.NameOf(new Dictionary<string, object> { ["benchmark_build"] = "native", ["exe"] = tequila }) == "tequila", "its old result is not Tequila's"); Must(BuildProgram.NameOf(new Dictionary<string, object> { ["benchmark_build"] = "beer", ["exe"] = alone }) == "beer", "a right result was renamed");
                var now = Files(Lab.R("")); Must(MixedUp.Once().Count == 0 && Files(Lab.R("")) == now, "a second start changed something");
                Lab.Set("NamesPutRight", ""); did.Clear(); did = MixedUp.Once(); Must(U.Names()[Of(vodka)] == "Vodka Continued" && HiddenBuild.All().Count == 0 && File.ReadAllText(Lab.R(Path.Combine("before-repair", "display-names.txt"))) == lists, "done twice, it went wrong");
            }
            finally { Lab.Init(real); BuildNames.Forget(); U.ForgetNames(); Directory.Delete(top, true); }
        });
        // Folders that are written alike, a name two builds would share, and a build an earlier version wrote over (tools/build-mix has them all in one Lab).
        static void Alike(Action<string, Action> step) => step("builds in folders written alike each keep their own record, name and results, and one that was written over comes back", () =>
        {
            string real = Lab.Root, top = Directory.CreateTempSubdirectory("ltl-alike-").FullName;
            try
            {
                Lab.Init(Path.Combine(top, "Lab")); BuildNames.Forget(); U.ForgetNames(); Directory.CreateDirectory(Lab.R("launchers")); File.WriteAllText(Lab.R("display-names.txt"), "files=My bandaid\r\n");
                string Folder(params string[] at) { var d = Path.Combine(at.Prepend(top).ToArray()); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "game1.exe"), ""); return d; }
                void Record(string file, string dir) => File.WriteAllText(file, string.Join("\r\n", "its own defaults", Path.Combine(dir, "game1.exe"), "", dir) + "\r\n");
                string one = Folder("mine", "fork 2"), two = Folder("mine", "fork", "2"), files = Folder("bandaid 1", "files");
                Record(Runner.LaunchFile(one), one); Must(Runner.LaunchFile(two) != Runner.LaunchFile(one), "two builds, one record"); Must(Runner.LaunchFile(two) == Runner.LaunchFile(two), "another file each time"); Record(Runner.LaunchFile(files), files);
                Must(Data.BuildThere("fork-2") && !Data.BuildThere("fork-3"), "a download could take a name that is there"); Must(Data.FolderFor(Path.Combine(Lab.Builds, "fork-2"), false) == Path.Combine(Lab.Builds, "fork-2-2"), "its folder: " + Data.FolderFor(Path.Combine(Lab.Builds, "fork-2"), false));
                Must(Data.ShownAlready("Fork 2", "x") && !Data.ShownAlready("Fork 2", "fork 2"), "a name shown for another build");
                File.WriteAllText(Lab.R("builds-found.txt"), $"2026-12-30T06:00:00 2: program {Path.Combine(two, "game1.exe")}, larp, launcher none, 0 settings\r\n");
                MixedUp.Once(); Must(Data.KnownBuilds().Any(b => b.Exe == Path.Combine(two, "game1.exe")) && Data.KnownBuilds().Any(b => b.Exe == Path.Combine(one, "game1.exe")), "the one written over isn't back"); Must(U.Names()["bandaid 1"] == "My bandaid", "a name kept under \"files\" is lost");
                Must(BuildProgram.NameOf(new Dictionary<string, object> { ["benchmark_build"] = "files", ["exe"] = Path.Combine(files, "game1.exe") }) == "bandaid 1", "its results are lost");
            }
            finally { Lab.Init(real); BuildNames.Forget(); U.ForgetNames(); Directory.Delete(top, true); }
        });
        // The program its own tool made, found by the build's library, kept in the Lab's folder, and the list of shaders it writes itself.
        static void Ready(Action<string, Action> step) => step("a build whose own tool gets it ready: the finished program is found, kept and started without its first window", () =>
        {
            string real = Lab.Root, top = Directory.CreateTempSubdirectory("ltl-ready-").FullName;
            try
            {
                Lab.Init(Path.Combine(top, "Lab")); BuildNames.Forget(); U.ForgetNames(); Hustler.AnySystem = true; string own = Path.Combine(top, "games", "new-win64", "native"), players = Path.Combine(top, "players"), made = Path.Combine(players, "New", "Native", "0abc");
                HustlerChecks.Unready(own, made); var tool = Path.Combine(own, "new-native.exe"); File.WriteAllText(tool, "pc-program newgame_game.dll --fetch LOCALAPPDATA new-native plan|prepare|play <game folder>"); var maker = Hustler.Maker(own); var library = maker.Value.Library;
                Must(SetUp.Tool(Path.Combine(own, "maker.exe")) == tool, "the tool"); Must(!SetUp.Does(System.Text.Encoding.ASCII.GetBytes("pc-program --fetch LOCALAPPDATA prepare it")), "another tool is taken for one");
                Must(SetUp.Ready(tool, library, players) == null, "taken before it was whole"); File.WriteAllText(Path.Combine(players, "New", "Native", "current"), "0abc\n");
                var exe = SetUp.Ready(tool, library, players); Must(exe != null && Paths.In(exe, Path.Combine(Lab.Builds, "new-win64")) && Hustler.Lacks(exe) == null, "kept as " + exe);
                Must(File.Exists(Path.Combine(made, "newgame.exe")), "the launcher's own copy is gone"); Must(U.BuildName(Path.GetDirectoryName(exe)) == "new-win64" && Engine.FindExe(Path.Combine(Lab.Builds, "new-win64")) == exe, "named " + U.BuildName(Path.GetDirectoryName(exe)));
                Must(SetUp.Ready(tool, library, Path.Combine(top, "none")) == exe, "made a second time"); File.AppendAllText(library, "2"); Must(SetUp.Ready(tool, library, players) == null, "an earlier version's program is used");
                var cache = Path.Combine(top, "hustler"); string First() => Hustler.Folders(Engine.OfExe(exe), exe, top, "").Where(e => e.Item1 == "NEWG_PC_RENDER_PREPARE").Select(e => e.Item2).FirstOrDefault(); Must(First() == "0", "its first window is not left out");
                var list = Path.Combine(cache, "pipelines", "pc", "created.bin"); Directory.CreateDirectory(Path.GetDirectoryName(list));
                void Write(int n) { using var b = new BinaryWriter(File.Create(list)); b.Write(System.Text.Encoding.ASCII.GetBytes("VICPSOS1")); for (int i = 0; i < n; i++) { b.Write(3); b.Write(new byte[3]); } b.Write(9); b.Write((byte)1); }
                Write(100); Must(Hustler.Counted(list) == 100 && First() == "0" && Hustler.Lacks(exe, true, cache) != null, "a list that has just begun is taken as whole"); Write(Hustler.Whole); Must(First() == null && Hustler.Lacks(exe, true, cache) == null, "its whole list isn't used");
            }
            finally { Hustler.AnySystem = false; Lab.Init(real); BuildNames.Forget(); U.ForgetNames(); Directory.Delete(top, true); }
        });
        static void Names(Action<string, Action> step) => step("two builds with their program in a folder \"native\" stay two builds, each with its own name and cache", () =>
        {
            var root = Lab.R("selftest-native"); var files = new[] { "build-names.txt", "display-names.txt" }.Select(Lab.R).ToArray(); var before = files.Select(f => File.Exists(f) ? File.ReadAllText(f) : null).ToArray(); var known = new List<KnownBuild>();
            string Game(string build, string exe) { var d = Path.Combine(root, build, "native"); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, exe), ""); return d; }
            void Add(string build, string exe, bool program)
            {
                string tree = Game(build, exe), picked = program ? tree : Path.Combine(root, build);
                BuildNames.Keep(picked, tree, () => known); if (Runner.ShownFor(picked, tree, build) is string shown) U.SetName(U.BuildName(tree), shown);
                known.Add(new KnownBuild { Name = U.BuildName(tree), Dir = tree, Exe = Path.Combine(tree, exe) });
            }
            try
            {
                foreach (var program in new[] { false, true })
                {
                    Add("coroq" + program, "coroq-engine.exe", program); Add("vodka-continued" + program, "larp.exe", program);
                    var names = known.TakeLast(2).Select(k => U.BuildName(k.Dir)).ToList();
                    if (names[0] != "coroq" + program || names[1] != "vodka-continued" + program) throw new Exception("named " + string.Join(" and ", names));
                    if (names.Any(n => U.Names().ContainsKey(n))) throw new Exception("a name for show was needed");
                }
                // any other name two builds share: the first one keeps it, the second is named after the folder picked, or the one above
                string one = Named("a", "engine"), two = Named("b", "engine"), three = Path.Combine(root, "c", "engine"); Directory.CreateDirectory(three);
                known.Add(new KnownBuild { Name = "engine", Dir = one, Exe = Path.Combine(one, "x.exe") });
                foreach (var (picked, tree, want) in new[] { (Path.Combine(root, "a"), one, "engine"), (Path.Combine(root, "b"), two, "b"), (three, three, "c-engine") })
                    if (BuildNames.For(picked, tree, () => known, out _) is var got && got != want) throw new Exception($"{picked}: named {got}, not {want}");
                string Named(string build, string folder) { var d = Path.Combine(root, build, folder); Directory.CreateDirectory(d); return d; }
                // a result saved under "native" goes to the build its program belongs to
                var run = new Dictionary<string, object> { ["benchmark_build"] = "native", ["exe"] = Path.Combine(root, "coroqFalse", "native", "coroq-engine.exe") };
                if (BuildProgram.NameOf(run) is var now && now != "coroqFalse") throw new Exception("its old result is " + now + "'s");
            }
            finally { for (int i = 0; i < files.Length; i++) if (before[i] == null) File.Delete(files[i]); else File.WriteAllText(files[i], before[i]); BuildNames.Forget(); U.ForgetNames(); if (Directory.Exists(root)) Directory.Delete(root, true); }
        });
    }
}
