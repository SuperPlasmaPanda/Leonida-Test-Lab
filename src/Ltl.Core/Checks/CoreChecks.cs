// The checks that need neither a window nor Windows: the same ones run in the Lab's --selftest and --regression on
// Windows and in `ltl selftest` on Linux. (What only Windows can check: WindowsChecks in the window's program.)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class CoreChecks
    {
        // Every check; log: what a check has to tell beside passing.
        // In a new, empty Lab folder: the window's self-check runs in the person's own, and what the checks make up (runs, notes, reports) must never be among real results.
        internal static void Run(Action<string, Action> step, List<string> log)
        {
            string real = Lab.Root, local = ShaderPlaces.Local, own = Directory.CreateTempSubdirectory("ltl-checks-").FullName;
            try
            {
                // (the Lab's own capture tool, as this Lab has it: launchers are run in a copy with it)
                var tool = LauncherCopy.Tool; Lab.Init(own); ShaderPlaces.Local = Path.Combine(own, "local"); if (File.Exists(tool)) { Directory.CreateDirectory(Path.GetDirectoryName(LauncherCopy.Tool)); File.Copy(tool, LauncherCopy.Tool); }
                Lab.Set("ReportRelay", "");   // (no relay: reports, results and stats a check makes up go nowhere, whichever of them it turns on)
                RegressionChecks(step, log); WatchChecks(step, log); FlightTwinChecks.Run(step, log); FakeBuildsChecks.Run(step, log);
            }
            finally { ShaderPlaces.Local = local; Lab.Init(real); RunTools.ResetCache(); try { Directory.Delete(own, true); } catch { } }
        }
        // What a watcher is told of comes when the system gets round to it: looked at again until it is so, at most 10 s.
        internal static bool Soon(Func<bool> so) { for (int i = 0; i < 200; i++) { if (so()) return true; System.Threading.Thread.Sleep(50); } return so(); }

        static void RegressionChecks(Action<string, Action> step, List<string> log)
        {
            CheckPartsChecks.Run(step);   // (`ltl selftest` by several processes)
            OverlayChecks.Run(step);
            ReportingChecks.Run(step);
            QueueFileChecks.Run(step);
            OwnHomeChecks.Run(step);
            DeepAcrossChecks.Run(step);
            ResultFileChecks.Run(step);
            Report6Checks.Run(step);   // (GitHub issue #6: frame generation and comparisons)
            Report20Checks.Run(step);   // (GitHub issue #20: the deep view's card seconds and real fps)
            BuildSettingsChecks.Run(step);
            Report28Checks.Run(step);   // (GitHub issue #28: blank card timestamps)
            TesterChecks.Run(step);
            ReportNativeChecks.Run(step); BuildIdChecks.Run(step); FailCodeChecks.Run(step);   // (public issue 75: two builds with their program in a folder "native")
            WayBackChecks.Run(step); TakeOverChecks.Run(step);
            Report68Checks.Run(step);   // (GitHub issue #68: builds side by side in one folder each have their own name)
            Report75Checks.Run(step); ForkTakesChecks.Run(step); LauncherSettingsChecks.Run(step); NoticedChecks.Run(step); BuildRulesChecks.Run(step);
            DlssFileChecks.Run(step);   // (Suspect Native 3.2.2 and VOID 2.0.5: a build without NVIDIA's DLSS file, or with it in another folder)
            Report70Checks.Run(step);   // (GitHub issues #49, #70, #71 and #72: NVIDIA's shader heap in Play, a build without its DirectX file)
            Report69Checks.Run(step);   // (GitHub issue #69: a build that calls off its own start did not crash)
            Report38Checks.Run(step);   // (GitHub issue #38: a memory setting with CAP in its name is no frame cap)
            Report46Checks.Run(step);   // (GitHub issue #46: an added build has the name given to it)
            CommunityChecks.Run(step);   // (the community board: what is shared, and the middle PC)
            CompileChecks.Run(step);   // (how far a build is with its shaders, and what a first test stands beside)
            UploadChecks.Run(step);   // (example uploads, which the relay is tried with too)
            BoardChecks.Run(step);   // (the leaderboard: the Lab shows the numbers the relay sends)
            FlightTrimChecks.Run(step);   // (a camera flight's PresentMon capture cut to the flight's own frames)
            FocusChecks.Run(step);   // (a game timed in the background and held at a rate not asked for; a launcher's background cap)
            DeepRunningChecks.Run(step, log);
            MeasureChecks.Run(step);   // (whole tests played over a made-up game)
            DeepResultsChecks.Run(step);
            DeepAgentChecks.Run(step);
            DeepBuildsChecks.Run(step, log);
            DeepSharedCoreChecks.Run(step);
            DeepFlightTimingChecks.Run(step);
            DeepQueueChecks.Run(step);
            BenchmarkIdeasChecks.Run(step);
            AgentToolsChecks.Run(step);   // (trials, turns on the PC, two runs laid over each other, memory from the start)
            SettingsRowsChecks.Run(step);
            LeftOutChecks.Run(step);
            GameStartChecks.Run(step);
            BinDeleteChecks.Run(step);   // (Delete build asks before a folder is gone for good)
            OwnFolderChecks.Run(step);   // (a build that lies loose in Downloads is not added)
            BuildLinkChecks.Run(step, log);   // (which links are a project of a Forgejo site, and what a build from one is called)
            PortableChecks.Run(step);
            LockedTestChecks.Run(step);   // (the tests that are the same every run, and the older version of them)
            SpinLengthChecks.Run(step);   // (a deck spin of 44 s, and results of different lengths kept apart)
            ReadingChecks.Run(step);   // (what a window reads in the background)
            Report47Checks.Run(step);   // (GitHub issue #47: Warm up calls a build's shader command by its help)
            LauncherChecks.Run(step, log);   // (how a build's own launcher is read)
            CardReportChecks.Run(step);
            AmdCardChecks.Run(step);
            AmdChecks.Run(step);
            RunGlanceChecks.Run(step);   // (what a first test's result page tells of the run)
            KeptDownloadsChecks.Run(step);   // (a build's download is kept, and the build put back from it)
            SaveBackupsChecks.Run(step);   // (the person's save: its last versions, and back to one)
            HustlerChecks.Run(step);   // (builds that are the game's own program made for Windows)
            BoardFactsChecks.Run(step);
            SameSettingsChecks.Run(step);   // (the same settings for every build)
            AnalysisChecks.Run(step);
            PartPicturesChecks.Run(step);
            FilmChecks.Run(step);    // (filming a run: what is kept of it, and which videos go)
            PictureTestChecks.Run(step);
            VideoChecks.Run(step);   // (which run has a video, and two of them in step)
        }

        // What the runner decides a game is doing, and whether it is making shaders: in both the regression checks and the self test.
        static void WatchChecks(Action<string, Action> step, List<string> log)
        {
            step("a run is over only when its last status says so, never while a camera flight's capture is finishing", () =>
            {
                foreach (var (st, over) in new[] { ("done (external: timed by PresentMon from 117 s, 02:22 in all)", true), ("external: timed by PresentMon for 30 s", true), ("not run: no game", true), ("build failed", true), ("not done: no game was built", true),
                    ("Flight done: PresentMon finishing (96%, 04:10)", false), ("Timed: finishing the recording (96%, 04:10)", false), ("Writing the results (99%, 04:20)", false), ("waiting: fps timing needs Windows' permission (press Start tests)", false), ("Report pending after an error: the disk is full, not done", false), ("", false) })
                    if (Data.Over(st) != over) throw new Exception($"\"{st}\" is read as {(over ? "still going" : "over")}");
            });
            step("a run done again under its name is read again, never shown with its earlier try's frames", () =>
            {
                // (each run's answers were kept until the Lab closed, also when the run was repeated and its files were new)
                var label = "selftest-again-" + Guid.NewGuid().ToString("N"); var pm = Lab.R(label + "-presentmon.csv"); var sum = Lab.R("summary.csv"); bool made = !File.Exists(sum);
                void Try(double ms)
                {
                    File.WriteAllLines(pm, new[] { "CPUStartTimeInMs,MsBetweenPresents" }.Concat(Enumerable.Range(0, 100).Select(i => U.F(i * ms, "0.0") + "," + U.F(ms, "0.0"))));
                    RunRecovery.Publish(new RunFacts { Label = label, Lines = new[] { label }, Started = DateTime.Now, Result = "done (external: timed)" });
                }
                try
                {
                    if (made) U.Write(sum, "label,when\r\n");
                    foreach (var ms in new[] { 20.0, 40.0 })
                    {
                        Try(ms); var f = Data.FramesOf(label); var p = Data.PmStats(label);
                        if (f == null || f.Ms[0] != ms) throw new Exception($"frames of {ms} ms are shown as {(f == null ? "none" : U.F(f.Ms[0], "0.0"))}");
                        if (p == null || Math.Abs(p[0] - 1000 / ms) > 0.01) throw new Exception($"{1000 / ms} fps is shown as {(p == null ? "none" : U.F(p[0], "0.0"))}");
                    }
                }
                finally
                {
                    foreach (var f in Directory.GetFiles(Lab.Results, label + "*")) File.Delete(f); if (made) File.Delete(sum);
                    var kept = Lab.R("pm-cache.csv"); if (File.Exists(kept)) File.WriteAllLines(kept, File.ReadAllLines(kept).Where(l => !l.StartsWith(label + ",")));
                    var dir = Path.Combine(Lab.Export, Report.BuildName(label)); if (dir.Contains("selftest-again-") && Directory.Exists(dir)) Directory.Delete(dir, true);
                }
            });
            step("a name the Test Lab makes itself is always free, also for a second test in the same minute", () =>
            {
                // (the name is the build and the time to the minute: "Queue it" refused the Lab's own name for the second test)
                var name = "selftest-name-" + Guid.NewGuid().ToString("N"); var held = Lab.R("queue-held"); bool made = !Directory.Exists(held); var f = Path.Combine(held, name + ".txt");
                void Is(string want) { var got = Data.FreeName(name); if (got != want) throw new Exception($"{got} instead of {want}"); }
                try
                {
                    Is(name);
                    File.WriteAllText(Lab.R(name + "-r1-status.txt"), "done"); Is(name + "_2");
                    if (Data.NameUsed(name + "_2")) throw new Exception("a free name counts as used");
                    Directory.CreateDirectory(held); File.WriteAllText(f, name + "_2-warm\r\n"); Is(name + "_3");
                    if (!Data.NameUsed(name)) throw new Exception("a used name counts as free");
                }
                finally { File.Delete(Lab.R(name + "-r1-status.txt")); if (File.Exists(f)) File.Delete(f); if (made && Directory.Exists(held)) Directory.Delete(held); }
            });
            step("benchmark again: a repeated run's own marks are not copied to the new test", () =>
            {
                // (REDO=2 or RETRY=1 copied along: the new test is never run again after a touched mouse, and one crash sets the build aside)
                var key = "selftest-marks-" + Guid.NewGuid().ToString("N"); var sw = Lab.R(key + "-r1-switches.txt"); var tree = Path.Combine(Path.GetTempPath(), key); Directory.CreateDirectory(tree);
                try
                {
                    File.WriteAllLines(sw, new[] { "REPO=" + tree, "ARGS=--console series-x", "VODKA_VSYNC=0", "LAUNCHER=capture", "FROM=x", "RETRY=1", "REDO=2" });
                    var lines = Setups.AgainLines(new Setup { Key = key, Mode = "X", Labels = key + "-r1" }, 2, "again", out var problem);
                    if (lines == null) throw new Exception(problem);
                    if (lines.FirstOrDefault(l => Regex.IsMatch(l, "^(REDO|RETRY|FROM)=")) is string mark) throw new Exception(mark + " was copied");
                    if (!lines.Contains("LAUNCHER=1") || !lines.Contains("VODKA_VSYNC=0")) throw new Exception("settings lost: " + string.Join(" ", lines));
                }
                finally { File.Delete(sw); Directory.Delete(tree, true); }
            });
            // (1000 frames: 985 of 10 ms, 10 of 25 ms and 5 of 50 ms; every other check only used even runs, where any wrong low passes)
            step("1% low, 0.1% low and stutters are counted from the slow frames", () =>
            {
                var csv = Path.Combine(Lab.Root, "lows.csv"); var t = 0.0;
                File.WriteAllLines(csv, new[] { "Application,TimeInMs,MsBetweenPresents" }.Concat(Enumerable.Range(0, 1000).Select(i => { var ms = i % 200 == 199 ? 50 : i % 100 == 50 ? 25 : 10; t += ms; return $"game.exe,{t.ToString(U.Inv)},{ms}"; })));
                var st = Frames.Stats(csv); var got = string.Join(" ", new[] { "frames", "fps_median", "fps_1pct_low", "fps_01pct_low", "stutters" }.Select(k => Convert.ToString(st[k], U.Inv)));
                if (got != "1000 100 40 20 15") throw new Exception("1000 frames with 15 slow ones read as " + got);
                // (the slowest ten are the five of 50 ms and five of 25: 37.5 ms)
                if (Convert.ToString(st["fps_slowest_1pct"], U.Inv) != "26.67" || (int)st["frames_over_100ms"] != 0) throw new Exception("slowest 1%: " + st["fps_slowest_1pct"]);
            });
            step("the 0.1% low needs 1,000 frames, in a new run and in one kept with it", () =>
            {
                PmTable timed(int n) { var csv = Path.Combine(Lab.Root, "low01.csv"); File.WriteAllLines(csv, new[] { "Application,TimeInMs,MsBetweenPresents" }.Concat(Enumerable.Range(1, n).Select(i => $"game.exe,{i * 20},20"))); return PmTable.Load(csv); }
                if (Frames.Stats(timed(999)).ContainsKey("fps_01pct_low") || !Frames.Stats(timed(1000)).ContainsKey("fps_01pct_low")) throw new Exception("not decided at 1,000 frames");
                bool kept(double n) => Json.S(Json.At(RunValid.Judge(Json.Parse("{\"counted\":false,\"frames\":{\"frames\":" + U.F(n, "0") + ",\"fps_01pct_low\":20.5}}"), Lab.Root), "frames"), "fps_01pct_low") != null;
                if (kept(999) || !kept(1000)) throw new Exception("an older run's 0.1% low");
            });
            step("stutters: against the frames just before, neighbours as one, and a lasting slowdown once", () =>
            {
                int count(params (int frames, double ms)[] parts) => Frames.Hitches(Frames.Slow(parts.SelectMany(p => Enumerable.Repeat(p.ms, p.frames)).ToArray()));
                void want(int n, string what, params (int, double)[] parts) { var got = count(parts); if (got != n) throw new Exception($"{what}: {got} stutters, not {n}"); }
                want(0, "an even game", (300, 20)); want(1, "one freeze of three frames", (100, 20), (3, 90), (100, 20)); want(2, "two apart", (100, 20), (1, 90), (5, 20), (1, 90), (100, 20));
                want(1, "a game that settles at a third of its pace", (200, 10), (600, 30));
                want(2, "a slowdown, then a stutter in the slow part", (200, 10), (200, 30), (1, 100), (100, 30));
                want(0, "a fast game's small wobble", (100, 4), (1, 11), (100, 4)); want(1, "one in the first frames", (5, 20), (1, 200), (100, 20)); want(0, "nothing timed", (50, 0));
            });
            step("quotes, backslashes and line breaks come back from json as written", () =>
            {
                var said = "a \"quoted\" C:\\new\\tab\nline two\t\u0001 \u00e9"; var back = Json.S(Json.Parse(Json.Write(new Dictionary<string, object> { { "said", said } })), "said");
                if (back != said) throw new Exception("came back as " + back);
                if (Json.Write(new object[] { float.NaN, float.PositiveInfinity, double.NaN, -0f, 1.5f }, false) != "[null,null,null,0,1.5]") throw new Exception("numbers json does not have: " + Json.Write(new object[] { float.NaN, -0f, 1.5f }, false));
            });
            step("a run file that says a setting twice, two ways, is refused", () =>
            {
                List<string> bad(params string[] more) => QueueCheck.Problems(new[] { "twice-r1", "REPO=C:\\build" }.Concat(more).ToArray());
                if (bad("RGP=0", "RGP=0").Count > 0) throw new Exception("the same line twice was refused: " + bad("RGP=0", "RGP=0")[0]);
                if (!bad("RGP=0", "RGP=1").Any(x => x.StartsWith("RGP is there twice"))) throw new Exception("RGP=0 and RGP=1 in one file went through");
                if (!bad("ARGS=--console=series-x --console=series-s").Any(x => x.Contains("--console twice"))) throw new Exception("--console twice went through (the game stops at once)");
            });
            step("recorded runs", () =>
            {
                // Five real runs played back: the world must be told when it was (GIMZZY's warm-up sat 3 min on a start
                // screen that holds 3.4 GB with a half-busy card: not the world), and "settled" 30 s later.
                var expect = new Dictionary<string, int> { ["gimzzy47-warm"] = 265, ["vodka060-warm"] = 148, ["winner162-b"] = 62, ["legend020-a"] = 40, ["legend020-warm"] = 93 };
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                foreach (var kv in expect)
                {
                    using (var rd = new StreamReader(asm.GetManifestResourceStream("Ltl.rec." + kv.Key + ".csv") ?? throw new Exception("no recording " + kv.Key)))
                    {
                        var got = GameWatch.Replay(rd.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries));
                        if (Math.Abs(got[0] - kv.Value) > 6) throw new Exception($"{kv.Key}: the world was reached at {kv.Value} s, told at {got[0]:0} s");
                        if (got[1] < got[0] + 30 || got[1] > got[0] + 40) throw new Exception($"{kv.Key}: settled at {got[1]:0} s, expected 30-40 s after the world ({got[0]:0} s)");
                    }
                }
                // (loading pictures taking turns over an idle card: nowhere in this one is the world)
                using (var rd = new StreamReader(asm.GetManifestResourceStream("Ltl.rec.nativ64-loading.csv") ?? throw new Exception("no recording nativ64-loading")))
                    if (GameWatch.Replay(rd.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))[0] is double at && at >= 0) throw new Exception($"nativ64-loading: its loading pictures were taken for the world at {at:0} s");
                using (var rd = new StreamReader(asm.GetManifestResourceStream("Ltl.rec.light-world.csv") ?? throw new Exception("no recording light-world")))   // (a world that keeps a strong card only a tenth busy: the test game, nothing being loaded)
                    if (!(GameWatch.Replay(rd.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))[0] is double seen && seen > 0 && seen < 60)) throw new Exception("light-world: the world was not seen");
                log.Add($"      {expect.Count + 2} recorded runs: world and settled told at the right moments");
            });
            step("repeats named by hand (name-a, name-b, name-c) are one setup where all they ran with is the same", () =>
            {
                KeyValuePair<string, string> R(string label, string same) => new KeyValuePair<string, string>(label, same);
                string Told(params KeyValuePair<string, string>[] runs) { var m = Data.HandRepeats(runs); return string.Join(",", m.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + ">" + k.Value)); }
                var got = Told(R("nb-deck-vodka-a", "x"), R("nb-deck-vodka-b", "x"), R("nb-deck-vodka-c-r1", "x"), R("other-a", "x"), R("lone", "x"));
                if (got != "nb-deck-vodka-a>nb-deck-vodka,nb-deck-vodka-b>nb-deck-vodka,nb-deck-vodka-c>nb-deck-vodka") throw new Exception("three repeats: " + got);
                if (Told(R("ab-a-round1", "A"), R("ab-b-round1", "B"), R("ab-a-round2", "A"), R("ab-b-round2", "B")) != "") throw new Exception("an A/B test's two sides were made one setup");
                if (Told(R("t-a", "x"), R("t-b", "x"), R("t-c", "y")) != "") throw new Exception("a letter name with other settings: none of them may be merged");
                if (Told(R("t-a", "x"), R("t-b", "x"), R("t", "x")) != "") throw new Exception("a run already has the name without a letter");
                if (Told(R("t-a", null), R("t-b", null)) != "") throw new Exception("runs that do not tell what they ran with were merged");
                try
                {
                    Data.SetHandRepeats(Data.HandRepeats(new[] { R("zz-a", "x"), R("zz-b-r2", "x") }));
                    if (Data.GroupKey("zz-a") != "zz" || Data.GroupKey("zz-b-r2") != "zz" || Data.GroupKey("zz-c") != "zz-c" || Data.GroupKey("yy-r3") != "yy") throw new Exception("GroupKey: " + Data.GroupKey("zz-a") + ", " + Data.GroupKey("zz-b-r2") + ", " + Data.GroupKey("zz-c") + ", " + Data.GroupKey("yy-r3"));
                }
                finally { Data.SetHandRepeats(null); }
            });
            step("archived runs and notes stay with their runs when name-a and name-b become one row", () =>
            {
                KeyValuePair<string, string> R(string label) => new KeyValuePair<string, string>(label, "x");
                var files = new[] { Lab.R("archived.txt"), Lab.R("notes.txt") }; var were = files.Select(f => File.Exists(f) ? File.ReadAllBytes(f) : null).ToArray();
                void Group(params string[] labels) => Data.SetHandRepeats(Data.HandRepeats(labels.Select(R), l => Data.ArchivedRun("X", l)));
                void Is(bool ok, string what) { if (!ok) throw new Exception(what + " | " + string.Join(", ", U.Lines(files[0])) + " | " + string.Join(", ", U.Lines(files[1]))); }
                bool Arch(string key) => Data.Archived().Contains("X|" + key);
                try
                {
                    // archived and noted run by run (all of 2.0): the one row they are now is archived and has the note
                    U.Write(files[0], "X|zq-a\r\nX|zq-b\r\n"); U.Write(files[1], "X|zq-a\tthe first\r\nX|zq-b\tthe first\r\n");
                    Group("zq-a", "zq-b"); Is(Data.GroupKey("zq-a") == "zq" && Arch("zq"), "archived run by run, and the row is back"); Is(Data.Note("X", "zq") == "the first", "the note is gone: " + Data.Note("X", "zq"));
                    // one of them archived: it stays away and is not in the others' average
                    U.Write(files[0], "X|zq-a\r\n"); Group("zq-a", "zq-b", "zq-c");
                    Is(Data.GroupKey("zq-a") == "zq-a" && Arch("zq-a") && Data.GroupKey("zq-b") == "zq" && Data.GroupKey("zq-c") == "zq" && !Arch("zq"), "one archived run of three");
                    // the row archived, noted and brought back: kept by the runs' own names, so it holds however they are grouped
                    U.Write(files[0], ""); U.Write(files[1], ""); Group("zq-a", "zq-b"); Data.ToggleArchived("X", "zq"); Data.SetNote("X", "zq", "both");
                    Is(Arch("zq"), "the row is not archived"); Data.SetHandRepeats(null); Is(Arch("zq-a") && Arch("zq-b") && Data.Note("X", "zq-b") == "both", "lost once they are rows of their own");
                    Group("zq-a", "zq-b"); Data.ToggleArchived("X", "zq"); Data.SetNote("X", "zq", ""); Is(!Arch("zq") && !Arch("zq-a") && !Arch("zq-b") && Data.Note("X", "zq") == "", "not brought back whole");
                    // archived as a row by 3.0.0 (the row's name in the file)
                    U.Write(files[0], "X|zq\r\n"); Is(Arch("zq"), "archived by 3.0.0"); Data.ToggleArchived("X", "zq"); Is(!Arch("zq"), "archived by 3.0.0, not brought back");
                }
                finally { Data.SetHandRepeats(null); for (int i = 0; i < files.Length; i++) if (were[i] == null) File.Delete(files[i]); else File.WriteAllBytes(files[i], were[i]); }
            });
            step("a run's settings: its own line holds over its launcher's, as in the game", () =>
            {
                var f = Lab.R("selftest-own-line-switches.txt");
                try
                {
                    File.WriteAllLines(f, new[] { "TIMED=44", "VICTORY_RES=3840x2160", "VICTORY_RES=2560x1440   (from its launcher)", "VICTORY_FSR=1   (from its launcher)" });
                    var got = string.Join(" ", Setups.SettingsOf(new Setup { Labels = "selftest-own-line" }).OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value)); if (got != "TIMED=44 VICTORY_FSR=1 VICTORY_RES=3840x2160") throw new Exception(got);
                }
                finally { File.Delete(f); }
            });
            step("a hidden build takes its results along to the archived ones and brings back only those", () =>
            {
                var files = new[] { Lab.R("archived.txt"), Lab.R("hidden-builds.txt") }; var were = files.Select(f => File.Exists(f) ? File.ReadAllBytes(f) : null).ToArray();
                void Is(string want) { var got = string.Join(", ", U.Lines(files[0]).Where(l => l != "")) + " / " + string.Join(", ", HiddenBuild.All().Select(h => h.Build)); if (got != want) throw new Exception(got + ", not " + want); }
                try
                {
                    U.Write(files[0], "X|zq-old\r\n"); File.Delete(files[1]); Data.SetHandRepeats(new Dictionary<string, string> { ["zq-a"] = "zq", ["zq-b"] = "zq" });
                    HiddenBuild.Hide("popstar-rr", new[] { "popstar-rr (bin)", null }, new[] { Tuple.Create("X", "zq"), Tuple.Create("S", "zq-c"), Tuple.Create("X", "zq-old") }); Is("X|zq-old, X|zq-a, X|zq-b, S|zq-c / popstar-rr");
                    HiddenBuild.Hide("larp-1.0", new string[0], new Tuple<string, string>[0]); var all = HiddenBuild.All();
                    foreach (var (name, want) in new[] { ("popstar-rr", true), ("popstar-rr (bin)", true), ("Larp_1.0", true), ("larp-1.1", false), ("larp", false), ("larp-1.0.1", false), ("popstar-rr-2", false), (null, false) }) if (HiddenBuild.Has(all, name) != want) throw new Exception($"{name}: hidden {!want}");
                    HiddenBuild.Hide("popstar-rr", new string[0], new Tuple<string, string>[0]); HiddenBuild.Show("popstar-rr"); Is("X|zq-old / larp-1.0"); HiddenBuild.Show("larp-1.0"); HiddenBuild.Show("not there"); Is("X|zq-old / ");
                }
                finally { Data.SetHandRepeats(null); for (int i = 0; i < files.Length; i++) if (were[i] == null) File.Delete(files[i]); else File.WriteAllBytes(files[i], were[i]); }
            });
            step("a shader warm-up cut off by closing the Lab waits, and never starts by itself", () =>
            {
                var root = Lab.R("selftest-hold-" + Guid.NewGuid().ToString("N")); string cur = Path.Combine(root, "current.txt"), queue = Path.Combine(root, "q"), paused = Path.Combine(root, "p");
                try
                {
                    U.Write(cur, "zq-warm\r\nWHY=x\r\n"); U.Write(Path.Combine(queue, "1.txt"), "zq-a\r\n");
                    if (RunRecovery.HoldWarmUp(cur, queue, paused) != 2 || File.Exists(cur) || Directory.GetFiles(queue).Length != 0) throw new Exception("the warm-up, or the tests that need it, would start");
                    var held = Lab.QueueFiles(paused).OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).Select(U.First).ToArray(); if (string.Join(",", held) != "zq-warm,zq-a") throw new Exception("waiting: " + string.Join(",", held));
                    U.Write(cur, "zq-b\r\n"); if (RunRecovery.HoldWarmUp(cur, queue, paused) != 0 || !File.Exists(cur)) throw new Exception("a benchmark is not a warm-up");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            step("builds: a result belongs to the build under its name in the list and under its folder's", () =>
            {
                var b = new KnownBuild { Name = "popstar-rr (bin)", Dir = Path.Combine(Lab.Builds, "popstar-rr", "bin") };
                if (!b.Is("popstar-rr (bin)") || !b.Is("Popstar-RR") || b.Is("popstar") || b.Is("") || b.Is(null) || new KnownBuild { Name = "x" }.Is(null)) throw new Exception("tested as " + b.Tested);
            });
            step("the build list goes by name, the newest version of a build first", () =>
            {
                var got = string.Join(",", KnownBuild.ByName(new[] { "vodka-0.9.1", "bandaid-0.0.4", "vodka-0.9.0-rc.2", "beer-0.13.2", "vodka-0.10.0", "tequila-0.5.1", "vodka-0.9.0", "dilih-1.5-rc6", "CNF-1.0.17" }.Select(n => new KnownBuild { Name = n })).Select(b => b.Name));
                if (got != "bandaid-0.0.4,beer-0.13.2,CNF-1.0.17,dilih-1.5-rc6,tequila-0.5.1,vodka-0.10.0,vodka-0.9.1,vodka-0.9.0,vodka-0.9.0-rc.2") throw new Exception(got);
            });
            step("a build is listed once, and a work folder (_name) is no build", () =>
            {
                var id = "zq" + Guid.NewGuid().ToString("N").Substring(0, 8); var made = new List<string>(); string one = Path.Combine(Lab.Builds, id), work = Path.Combine(Lab.Builds, "_" + id);
                void Record(string name, string folder, string set) { var exe = Path.Combine(folder, "bin", "larp.exe"); U.Write(exe, "x"); var f = Lab.R(Path.Combine("launchers", name + ".txt")); made.Add(f); U.Write(f, $"launch.ps1\r\n{exe}\r\n\r\n{folder}{Path.DirectorySeparatorChar}\r\n{set}\r\n"); }
                try
                {
                    Record(id, one, "LARP_RR=off"); Record(id + "_bin", one, "LARP_RR=on"); File.SetLastWriteTimeUtc(made[0], DateTime.UtcNow.AddHours(-1)); Record("_" + id, work, "LARP_RR=on");
                    var all = Data.KnownBuilds(); var mine = all.Where(b => (b.Dir ?? "").Contains(id)).ToList();
                    if (mine.Count != 1 || mine[0].Name != id || !mine[0].Settings.Contains("LARP_RR=on")) throw new Exception("listed: " + string.Join(", ", mine.Select(b => b.Name + " " + string.Join(" ", b.Settings))));
                }
                finally { foreach (var f in made) File.Delete(f); foreach (var d in new[] { one, work }) if (Directory.Exists(d)) Directory.Delete(d, true); }
            });
            step("game watch", () =>
            {
                // each state from made-up readings (20 s of them, 2 s apart)
                Func<bool, bool, double, double, double, double, double[], string> st = (alive, hung, cpu, gpu, vram, write, shots) =>
                    GameWatch.Classify(Enumerable.Range(0, 11).Select(i => new GameSample { T = i * 2, Alive = alive, Window = true, Hung = hung, Cpu = cpu, Threads = 12, Gpu = gpu, Vram = vram, Write = write }).ToList(), shots);
                var turning = new double[] { 58, 30, 40, 42, 39, 45 }; var still = new double[] { 0, 0, 0, 0, 0, 0 }; var loop = new double[] { 2, 27, 63, 53, 33, 8 };   // (as recorded: VODKA in the world, a still screen, GIMZZY's start screen video)
                var cases = new[] {
                    Tuple.Create("closed", st(false, false, 0, 0, 0, 0, still)), Tuple.Create("frozen", st(true, true, 30, 50, 9000, 0, turning)), Tuple.Create("frozen", st(true, false, 0.2, 0, 2000, 0, still)),
                    Tuple.Create("in game", st(true, false, 70, 90, 9500, 0.03, turning)), Tuple.Create("in game and still compiling", st(true, false, 75, 45, 9400, 0.9, turning)),
                    Tuple.Create("compiling", st(true, false, 90, 5, 1500, 2, still)), Tuple.Create("compiling", st(true, false, 85, 60, 4000, 1.5, loop)),   // (a start screen that holds 3 GB+ with a busy card)
                    Tuple.Create("menu", st(true, false, 8, 30, 3500, 0, loop)), Tuple.Create("menu", st(true, false, 5, 10, 1500, 0.01, still)) };
                foreach (var c in cases) if (c.Item1 != c.Item2) throw new Exception($"expected \"{c.Item1}\", got \"{c.Item2}\"");
                log.Add($"      {cases.Length} states told apart");
            });
            step("compiling told by busy threads and shader caches", () =>
            {
                // as recorded (VODKA 0.7.3, 15 Dec 2026): compiling with two workers = 20% of a 12-thread PC, bursty writes; a start screen waiting = 4%
                Func<double, double, string> st = (cpu, threads) => GameWatch.Classify(Enumerable.Range(0, 11).Select(i => new GameSample { T = i * 2, Window = true, Cpu = cpu, Threads = threads, Gpu = 44, Vram = 1450, Write = 0.05 }).ToList(), new double[] { 0, 0, 0, 0, 0, 0 });
                if (st(20, 12) != "compiling") throw new Exception("2.4 busy threads: " + st(20, 12));
                if (st(4, 12) != "menu") throw new Exception("0.5 busy threads: " + st(4, 12));
                if (st(4, 64) != "compiling" || st(1, 64) != "menu") throw new Exception("threads, not a share of the PC: 64 threads");
                // a program's switch names lie end to end; PIPELINE_WORKERS must be told apart from IN_WORLD_PIPELINE_WORKERS
                var exe = Path.Combine(Lab.Root, "selftest-switches.bin");
                File.WriteAllBytes(exe, System.Text.Encoding.ASCII.GetBytes("\0LARP_LAZY_PIPELINESLARP_IN_WORLD_PIPELINE_WORKERS\0LARP_DSTORAGE_WORKERS\0"));
                var sw = BuildMap.SwitchesIn(exe, "LARP_");
                if (!sw.Contains("LARP_IN_WORLD_PIPELINE_WORKERS") || sw.Contains("LARP_PIPELINE_WORKERS") || !sw.Contains("LARP_LAZY_PIPELINES")) throw new Exception("switches: " + string.Join(" ", sw));
                File.Delete(exe);
                // a file written in a watched cache folder is seen
                var dir = Path.Combine(Lab.Root, "selftest-cache"); Directory.CreateDirectory(Path.Combine(dir, "sub"));
                using (var cw = new CacheWatch(new[] { dir, Path.Combine(dir, "missing") }))
                {
                    if (!cw.Watching || cw.Folders.Count != 1 || cw.QuietSeconds != null) throw new Exception("watch start");
                    File.WriteAllText(Path.Combine(dir, "sub", "p.bin"), "x"); Soon(() => cw.QuietSeconds != null);
                    if (cw.QuietSeconds == null || cw.QuietSeconds.Value > 5) throw new Exception("a cache write was not seen");
                }
                Directory.Delete(dir, true);
                // not shaders: the DirectStorage cache, logs, and null/empty paths
                if (!CacheWatch.NotShaders(@"E:\c\larp\cache\dstorage\data.bin") || !CacheWatch.NotShaders(@"E:\c\vodka.log") || !CacheWatch.NotShaders(@"E:\c\run.err") || !CacheWatch.NotShaders(@"E:\c\larp\cache\images\larp-image-2d3f.dll") || !CacheWatch.NotShaders(null) || !CacheWatch.NotShaders("")) throw new Exception("dstorage, logs and empty paths must not count");
                if (CacheWatch.NotShaders(@"E:\c\larp\cache\pipelines\blobs\00\0fed78") || CacheWatch.NotShaders(@"C:\u\NVIDIA\DXCache\a_b.toc")) throw new Exception("shader files must count");
                var dir2 = Path.Combine(Lab.Root, "selftest-cache2"); Directory.CreateDirectory(Path.Combine(dir2, "dstorage"));
                // (a shader file is written after it: what is told comes in order, so once that one is seen the other one was told of too. The short
                // sleep: a file's time may be a few ms behind the clock, and one from before the watch is no new file)
                using (var cw = new CacheWatch(new[] { dir2 }))
                {
                    System.Threading.Thread.Sleep(30); File.WriteAllText(Path.Combine(dir2, "dstorage", "data.bin"), "x"); File.WriteAllText(Path.Combine(dir2, "p.bin"), "x"); bool Told(string file) => cw.ShaderBytes >= -1 && cw.Grown().Any(l => l.EndsWith("," + file));
                    if (!Soon(() => cw.QuietSeconds != null && Told("p.bin"))) throw new Exception("a shader file beside dstorage was not seen"); if (Told("data.bin")) throw new Exception("a dstorage write was counted");
                }
                if (Analysis.ShortOfRam(new double?[] { 8443.5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }) || !Analysis.ShortOfRam(new double?[] { 900, 0, 1200, 700, null, 0, 800, 0, 0, 0 }) || Analysis.ShortOfRam(new double?[0])) throw new Exception("short of RAM: one burst was taken for a shortage, or a shortage was not seen");
                { double?[] u = { 99, 99, 99, 99, 99, 99 }, pw = { 65, 66, 64, 250, 260, 255 }, lim = { 300, 300, 300, 300, 300, 300 };
                  if (Math.Abs(Analysis.BusyAtLowPower(u, pw, lim) - 50) > 0.1 || Analysis.BusyAtLowPower(u, new double?[] { 250, 260, 255, 250, 260, 255 }, lim) != 0 || Analysis.BusyAtLowPower(new double?[] { 99 }, new double?[] { 60 }, new double?[] { 300 }) != 0) throw new Exception("a card busy at low power is not told right"); }
                if (!GameWatch.CardNearlyFull(15400, 16303) || GameWatch.CardNearlyFull(8700, 16303) || GameWatch.CardNearlyFull(500, 0)) throw new Exception("a nearly full card is not told right");
                if (!CacheWatch.NotShaders("/c/hustler/drawn.bin") || !CacheWatch.NotShaders("/c/hustler/drawn.bin.tmp") || !CacheWatch.NotShaders("/c/nativ64/inflated-reads/a10a-1.seg.tmp") || CacheWatch.NotShaders("/c/nativ64/vkx-pipelines/a.bin")) throw new Exception("nativ64's store of unpacked game data was taken for shaders, or its shaders were not");
                Directory.Delete(dir2, true);
                // how much of what a game writes is shaders: its data cache (VODKA 0.9's zlib-*.dat) is none of it; new files,
                // files renamed into place and an older file that grows are, once each
                var dir3 = Path.Combine(Lab.Root, "selftest-cache3");
                foreach (var sub in new[] { "dstorage", "pipelines" }) Directory.CreateDirectory(Path.Combine(dir3, sub));
                using (var cw = new CacheWatch(new[] { dir3 })) if (cw.ShaderBytes != -1) throw new Exception("a cache that is not there yet was taken as known");
                var pack = Path.Combine(dir3, "pipelines", "old.pack"); File.WriteAllBytes(pack, new byte[21 << 20]); File.SetCreationTimeUtc(pack, DateTime.UtcNow.AddDays(-1));
                using (var cw = new CacheWatch(new[] { dir3 }))
                {
                    if (cw.ShaderBytes != 0) throw new Exception("shader bytes at the start: " + cw.ShaderBytes);
                    File.WriteAllBytes(Path.Combine(dir3, "dstorage", "zlib-0000000000000038.dat"), new byte[8 << 20]); System.Threading.Thread.Sleep(30);
                    // (counted, it would be in the first number below: what is told comes in order)
                    var tmp = Path.Combine(dir3, "pipelines", "a.tmp"); File.WriteAllBytes(tmp, new byte[1000]); Soon(() => cw.ShaderBytes >= 1000); var mid = cw.ShaderBytes; File.Move(tmp, Path.Combine(dir3, "pipelines", "a.bin"));
                    using (var f = File.Open(pack, FileMode.Append)) { f.Write(new byte[10], 0, 10); f.Flush(true); } Soon(() => cw.ShaderBytes >= 1010); var first = cw.ShaderBytes;
                    using (var f = File.Open(pack, FileMode.Append)) f.Write(new byte[500], 0, 500); Soon(() => cw.ShaderBytes >= 1510);
                    // a pack kept open and written to: grows without Windows telling
                    using (var f = new FileStream(pack, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { f.Write(new byte[7000], 0, 7000); f.Flush(); Soon(() => cw.ShaderBytes >= 8510); if (cw.ShaderBytes != 8510) throw new Exception("an open pack's growth: " + cw.ShaderBytes); }
                    if (mid != 1000 || first != 1010) throw new Exception($"shader bytes: {mid}, {first}, expected 1000, 1010");
                }
                Directory.Delete(dir3, true);
                // as measured on real flights (MB/s written, of it shaders): VODKA 0.9.0 rc.2, Tequila 0.5.1, then CNF 1.0.17 and Beer 0.13.2 while they compiled
                if (GameWatch.Making(63.2, 0.045) || GameWatch.Making(2.79, 0.024) || !GameWatch.Making(1.88, 0.33) || !GameWatch.Making(2.72, 0.16) || !GameWatch.Making(2, -1) || GameWatch.Making(0.05, 0.05)) throw new Exception("compiling told wrong from the writes");
                Func<double, string> fly = shader => GameWatch.Classify(Enumerable.Range(0, 11).Select(i => new GameSample { T = i * 2, Window = true, Cpu = 75, Threads = 12, Gpu = 90, Vram = 8119, Write = 63, Shader = shader }).ToList(), new double[0], true);
                if (fly(0.01) != "in game" || fly(0.5) != "in game and still compiling" || fly(-1) != "in game and still compiling") throw new Exception("state: " + fly(0.01) + ", " + fly(0.5) + ", " + fly(-1));
                if (Frames.StutterCause(30, 10, 63, 5, 5, 0, 0, 0, 0) == "shaders compiled" || Frames.StutterCause(30, 10, 63, 5, 5, 0, 0, 0, 0.01) != "shaders compiled" || Frames.StutterCause(30, 10, 63, 5, 5, 0, 0, 0) != "shaders compiled") throw new Exception("stutter cause from a data cache");
                // as measured on 30 Dec 2026: a hard disk kept busy (100% and 31%, usually 4%) while the game saved; pages read with 11 GB of RAM free are the game's files
                string slow(double busy, double pages, double free) => Frames.StutterCause(690, 12, 0, 1, 1, pages, 0, 0, 0, free, busy, 4);
                if (slow(100, 0, 11000) != "a busy drive" || slow(31, 0, 11000) != "a busy drive" || slow(8, 0, 11000) != "CPU spike" || slow(8, 900, 11000) != "loading from disk" || slow(8, 900, 600) != "memory paged in" || slow(8, 900, -1) != "memory paged in") throw new Exception("stutter cause with a busy drive or RAM to spare");
            });
        }
    }
}
