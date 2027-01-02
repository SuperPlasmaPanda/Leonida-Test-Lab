// Checks: what counts, settings and results kept or cleaned up, the camera flight and its route protocol.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class ResultFileChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            Report5Checks.Run(step);   // (GitHub issue #5: A/B summary)
            Report18Checks.Run(step);   // (GitHub issue #18: the guard and ab_summary compare only like with like)
            step("integrity and confidence", () =>
            {
                var good = Enumerable.Repeat(20.0, 1500).ToArray();
                if (RunQuality.Check(good, 30, false, null) != null || RunQuality.Check(good, 60, false, null) == null ||
                    RunQuality.Check(new[] { double.NaN }, 30, true, null) == null ||
                    RunQuality.Check(null, 0, false, new RouteResult { Frames = 80, Average = 100, Low = 20, Seconds = 30 }) == null)
                    throw new Exception("Invalid timing accepted or full capture rejected");
                var a = new[] { 30.0, 31, 29, 30 };
                RunQuality.Verdict(a, new[] { 60.0 }, out var real);
                if (real) throw new Exception("One repeat considered conclusive");
                RunQuality.Verdict(a, a, out real);
                if (real) throw new Exception("Identical samples considered different");
                RunQuality.Verdict(a, new[] { 50.0, 51, 49, 50 }, out real);
                if (!real) throw new Exception("Large repeated difference missed");
            });
            step("one Lab folder for both systems", () =>
            {
                var l = new List<string> { @"GameDir=E:\Games\GTA 6", "MinPlay=1", @"Ps5Dir=ps5\files" };
                if (Lab.FolderIn(l, "GameDir", true) != null || Lab.FolderIn(l, "GameDir", false) != @"E:\Games\GTA 6" || Lab.FolderIn(l, "Ps5Dir", true) != "ps5/files") throw new Exception("a folder of the other system is used");
                Lab.SetFolderIn(l, "GameDir", "/mnt/Games/GTA 6", true); if (Lab.FolderIn(l, "GameDir", true) != "/mnt/Games/GTA 6" || Lab.FolderIn(l, "GameDir", false) != @"E:\Games\GTA 6") throw new Exception("after Linux: " + string.Join(" | ", l));
                Lab.SetFolderIn(l, "GameDir", @"D:\GTA", false); if (Lab.FolderIn(l, "GameDir", true) != "/mnt/Games/GTA 6" || Lab.FolderIn(l, "GameDir", false) != @"D:\GTA" || l.Count != 4) throw new Exception("after Windows: " + string.Join(" | ", l));
                var old = new List<string> { "GameDir=/home/a/game" }; if (Lab.FolderIn(old, "GameDir", true) != "/home/a/game") throw new Exception("an earlier Linux line"); Lab.SetFolderIn(old, "GameDir", "/b", true); if (string.Join("|", old) != "LinuxGameDir=/b") throw new Exception("replaced: " + string.Join("|", old));
            });
            step("settings migration", () =>
            {
                var lines = new List<string> { "# custom", "TimedSeconds=37", "TimedSeconds=90", "BusyCheck=no",
                    "DefaultRuns=99", "ArchiveDays=-1", "FutureThing=preserve" };
                Lab.Normalize(lines);
                var once = lines.ToArray();
                Lab.Normalize(lines);
                if (!once.SequenceEqual(lines) || !lines.Contains("TimedSeconds=37") || lines.Contains("TimedSeconds=90") ||
                    !lines.Contains("DefaultRuns=5") || !lines.Contains("ArchiveDays=1") || !lines.Contains("BusyCheck=1") ||
                    !lines.Contains("FutureThing=preserve") || !lines.Contains("# custom")) throw new Exception("Migration changed valid data");
            });
            step("pending export checkpoint", () =>
            {
                var label = "selftest-recovery-" + Guid.NewGuid().ToString("N");
                var path = Lab.R(label + "-pending-export.json");
                var facts = new RunFacts { Label = label, Lines = new[] { label }, Started = DateTime.Now,
                    Result = "done", SummaryRow = label + ",time", Measurement = new Measurement { Trigger = "deck", ScriptHash = "", RouteHash = "", Seconds = 37 } };
                try
                {
                    RunRecovery.Save(facts);
                    var saved = RunRecovery.Read(path);
                    if (!RunRecovery.Completed(label, Lab.R("summary.csv")) || saved.Measurement.Key != facts.Measurement.Key ||
                        saved.SummaryRow != facts.SummaryRow || saved.Result != "done") throw new Exception("Recovery lost run data");
                }
                finally { File.Delete(path); }
            });
            step("a finished game is never played again", () =>
            {
                // Its result cannot be written (a folder has its file's name, and its row is wrong): the claim on the queue goes all the same, and the status says why.
                var label = "selftest-over-" + Guid.NewGuid().ToString("N"); var cur = Lab.R(label + "-current.txt"); string said = null;
                var blocked = Lab.R(label + "-pending-export.json");
                var facts = new RunFacts { Label = label, Lines = new[] { label }, Started = DateTime.Now, Result = "done", SummaryRow = "another run,time" };
                try
                {
                    U.Write(cur, label); Directory.CreateDirectory(blocked);
                    Runner.Finish(facts, cur, s => said = s);
                    if (File.Exists(cur)) throw new Exception("the test stayed claimed: its game would be played again");
                    if (said == null || !said.StartsWith("not saved")) throw new Exception("the person is not told: " + said);
                }
                finally { if (Directory.Exists(blocked)) Directory.Delete(blocked); File.Delete(cur); }
                RunFacts no(string rejection, string result = "done") => new RunFacts { Label = label, Rejection = rejection, Result = result };
                if (BugReport.NoResult(no("not timed: PresentMon recorded no frames (see x)")) == null) throw new Exception("a test with no frames is not reported");
                foreach (var x in new[] { no(null), no("skipped"), no("the game's window had a person's keyboard or mouse"), no("not counted: shaders were compiled while it flew", "done (not counted: shaders were compiled while it flew; run once more)") })
                    if (BugReport.NoResult(x) != null) throw new Exception("reported, and no bug: " + (x.Rejection ?? "a good run"));
            });
            step("archive retention", () =>
            {
                var root = Lab.R("selftest-storage-" + Guid.NewGuid().ToString("N"));
                var build = Path.Combine(root, "sample");
                var history = Path.Combine(build, ".ltl-export");
                var backup = Path.Combine(history, "run.previous-" + Guid.NewGuid().ToString("N"));
                try
                {
                    U.Write(Path.Combine(build, "run", "run.json"), "{}");
                    U.Write(Path.Combine(backup, "run.json"), "{}");
                    U.Write(Path.Combine(history, "run.previous", "run.json"), "{}");
                    if (Storage.Expired(root, DateTime.UtcNow.AddDays(-30)).Any()) throw new Exception("Recent backup selected");
                    Directory.SetLastWriteTimeUtc(backup, DateTime.UtcNow.AddDays(-31));
                    if (Storage.Expired(root, DateTime.UtcNow.AddDays(-30)).Single() != backup) throw new Exception("Old backup missed");
                    U.Write(Path.Combine(backup, "note.txt"), "keep");
                    if (Storage.Expired(root, DateTime.UtcNow.AddDays(1)).Any()) throw new Exception("Protected backup selected");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            step("staged file ownership", () =>
            {
                var dir = Lab.R("selftest-stage-" + Guid.NewGuid().ToString("N"));
                var src = Path.Combine(dir, "source");
                var dst = Path.Combine(dir, "copy");
                var journal = Path.Combine(dir, "journal");
                try
                {
                    U.Write(src, "ours");
                    StagedFile.Copy(src, dst, journal);
                    var record = File.ReadAllLines(journal).Single();
                    U.Write(dst, "user");
                    if (StagedFile.Remove(record) || U.Read(dst) != "user") throw new Exception("Same-size replacement removed");
                    try { StagedFile.Copy(src, dst, journal); throw new Exception("Existing file overwritten"); }
                    catch (IOException) { }
                    File.Delete(dst);
                    StagedFile.Copy(src, dst, journal);
                    if (!StagedFile.Remove(record) || File.Exists(dst)) throw new Exception("Owned file remains");
                    try { StagedFile.Copy(src, dst, dir); throw new Exception("Unrecorded file staged"); }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                    if (File.Exists(dst)) throw new Exception("Unrecorded file left behind");
                    var never = Path.Combine(dir, "no folder", "copy"); try { StagedFile.Copy(src, never, journal); } catch (IOException) { }
                    if (!File.ReadAllText(journal).Contains(never) || !StagedFile.Remove(File.ReadAllLines(journal).Last())) throw new Exception("The list is written after the copy: a Lab that ends in between leaves a file nobody knows of");
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
            step("cleanup snapshot", () =>
            {
                var dir = Lab.R("selftest-clean-" + Guid.NewGuid().ToString("N"));
                var file = Path.Combine(dir, "nested", "file.txt");
                try
                {
                    U.Write(file, "test");
                    var plan = new CleanupPlan(dir, true);
                    U.Write(Path.Combine(dir, "new.txt"), "new");
                    try { plan.Delete(); throw new Exception("New file ignored"); } catch (IOException) { }
                    if (!File.Exists(file)) throw new Exception("Partial cleanup after a folder change");
                    plan = new CleanupPlan(dir, true);
                    U.Write(file, "new content");
                    try { plan.Delete(); throw new Exception("Changed file removed"); } catch (IOException) { }
                    new CleanupPlan(dir, true).Delete();
                    if (Directory.Exists(dir)) throw new Exception("Clean folder remains");
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
            step("report replacement and recovery", () =>
            {
                var root = Lab.R("selftest-export-" + Guid.NewGuid().ToString("N"));
                var dir = Path.Combine(root, "example", "run");
                var note = Path.Combine(dir, "note.txt");
                var report = Path.Combine(dir, "run.md");
                try
                {
                    U.Write(note, "keep me");
                    U.Write(report, "old");
                    try { RunExport.Replace(dir, "example", stage => { throw new IOException("simulated"); }); }
                    catch (IOException) { }
                    if (U.Read(report) != "old") throw new Exception("Old report lost");
                    Action<string> write = stage =>
                    {
                        U.Write(Path.Combine(stage, "run.json"), "{\"label\":\"example\"}");
                        U.Write(Path.Combine(stage, "run.md"), "new");
                    };
                    try { RunExport.Replace(dir, "example", stage => { write(stage); U.Write(note, "edited"); }); }
                    catch (IOException) { }
                    if (U.Read(note) != "edited" || U.Read(report) != "old") throw new Exception("Note edit lost");
                    RunExport.Replace(dir, "example", write);
                    Directory.Move(dir, Path.Combine(root, "example", ".ltl-export", "run.previous"));
                    RunExport.RecoverPending(root);
                    if (U.Read(note) != "edited" || U.Read(report) != "new") throw new Exception("Recovery failed");
                    RunExport.WriteIndex(report, "updated");
                    if (U.Read(report) != "updated") throw new Exception("Index replacement failed");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            step("cleanup boundaries", () =>
            {
                if (!CleanupRules.CompilerTool("Rust") || !CleanupRules.CompilerTool("Microsoft C++ libraries") ||
                    new[] { "RouteBench", "PIX", "PresentMon", "Downloads" }.Any(CleanupRules.CompilerTool))
                    throw new Exception("Compiler cleanup targets changed");
                if (!CleanupRules.CleanupBuild("old", "latest") || CleanupRules.CleanupBuild("old", "") ||
                    new[] { "Latest", "POPSTAR-RR", "vodka-0.7.3", "_port-src" }.Any(b => CleanupRules.CleanupBuild(b, "latest")))
                    throw new Exception("Protected build in cleanup");
                if (!Runner.BeginCleanup()) throw new Exception("Idle cleanup blocked");
                try
                {
                    if (Runner.GameHold() == null || Runner.BeginCleanup()) throw new Exception("Cleanup failed to reserve the runner");
                }
                finally { Runner.Cleaning = false; }
            });
            SavePlacesChecks.Run(step);
            BuildSpaceChecks.Run(step);
            Report7Checks.Run(step);   // (GitHub issue #7: time alignment)
            Report19Checks.Run(step);   // (GitHub issue #19: seconds, freezes and files without times)
            Report27Checks.Run(step);   // (GitHub issue #27: exact seconds from microsecond times)
            step("measurement fingerprints", () =>
            {
                var dir = Lab.R("selftest-input-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    var env = new Dictionary<string, string> { ["LARP_INPUT_SCRIPT"] = "keys.txt" };
                    Func<string> key = () => Measurement.Capture("route.txt", dir, env, true).Key;
                    if (key() != null) throw new Exception("Missing route or input accepted");
                    U.Write(Path.Combine(dir, "route.txt"), "one");
                    U.Write(Path.Combine(dir, "keys.txt"), "enter");
                    var first = key();
                    U.Write(Path.Combine(dir, "route.txt"), "two");
                    var second = key();
                    U.Write(Path.Combine(dir, "keys.txt"), "spin");
                    if (first == null || second == null || first == second || second == key()) throw new Exception("Input changes missed");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("a warm-up goes on while shaders are made", () =>
            {
                if (!Runner.IsWarmUp("vodka-warm") || Runner.IsWarmUp("x-warm2") || Runner.IsWarmUp("warm-r1")) throw new Exception("Warm-ups not told from runs");
                if (!Runner.StillMaking(true, 12, "menu") || Runner.StillMaking(true, 61, "compiling") || Runner.StillMaking(true, null, "compiling")
                    || !Runner.StillMaking(false, null, "compiling") || Runner.StillMaking(false, null, "menu")) throw new Exception("Shader making misjudged");
            });
            step("key scripts in a build's own words", () =>
            {
                var said = KeyScripts.Masks(new[] { "# a comment", "5s stick r 0.6 0", "8s press a", "12.5s press menu", "15s stick r 0 0", "20s stick l 0 -1" });
                if (said.Presses != "4@8,1@12.5" || said.Sticks != "R0.6:0@5+10,L0:-1@20+36000") throw new Exception("Said as: " + said);
                try { KeyScripts.Masks(new[] { "5s dance" }); } catch (InvalidDataException) { return; }
                throw new Exception("An unknown line was dropped without a word");
            });
            step("presses in a file, for a build that takes keys only in front", () =>
            {
                var d = Path.Combine(Path.GetTempPath(), "ltl-keys-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d);
                try
                {
                    string knows = Path.Combine(d, "knows.exe"), not = Path.Combine(d, "not.exe"), file = Path.Combine(d, "x-keys.txt");
                    File.WriteAllText(knows, "MZ\0ENGINEHOOK_KEYS_FILE\0" + new string('x', 4096)); File.WriteAllText(not, "MZ\0ENGINEHOOK_KEYS\0" + new string('y', 4096));
                    var env = new Dictionary<string, string>();
                    if (KeyScripts.GiveFile(not, "ENGINEHOOK_", file, env) || env.Count != 0 || File.Exists(file)) throw new Exception("given to a build that doesn't read it");
                    if (!KeyScripts.GiveFile(knows, "ENGINEHOOK_", file, env) || env["ENGINEHOOK_KEYS_FILE"] != file) throw new Exception("not given");
                    KeyScripts.Press(file); KeyScripts.Press(file);
                    if (File.ReadAllText(file) != "Enter 0.12 0\nEnter 0.12 0\n") throw new Exception("written as: " + File.ReadAllText(file));
                    env["ENGINEHOOK_KEYS_FILE"] = "mine"; if (KeyScripts.GiveFile(knows, "ENGINEHOOK_", file, env) || env["ENGINEHOOK_KEYS_FILE"] != "mine") throw new Exception("a test's own file was replaced");
                }
                finally { Directory.Delete(d, true); }
            });
            step("camera flight by a Lua script", () =>
            {
                var dir = Path.Combine(Lab.Data, "selftest-flight-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    var route = Path.Combine(dir, "route.txt"); var results = Path.Combine(dir, "said.txt"); var told = new List<string>(); var ctl = Path.Combine(dir, "control", "ctl");
                    U.Write(route, "route test\nstart 0\nsettle 2\nzone a 60 # one\nclock 0 10\nweather 0 1632247697\np 0 1 2 3 0 170\np 60 11 2 3 0 -170\n");
                    var flight = new ScriptFlight(Path.Combine(dir, "control"), route, results, told.Add) { AgainS = 0.1 };
                    flight.Poll();
                    var asked = Directory.GetFiles(ctl, "*.req").Single();
                    if (!U.Read(asked).StartsWith("script start ltl-flight.lua alone\n") || !U.Read(asked).Contains("{ 60, 11, 2, 3, 0, -170 }")) throw new Exception("The script was not sent as the game reads it");
                    File.Delete(asked); U.Write(Path.ChangeExtension(asked, ".done"), "refused the title is loading\n"); flight.Poll();
                    System.Threading.Thread.Sleep(150); flight.Poll();
                    asked = Directory.GetFiles(ctl, "*.req").Single(); File.Delete(asked); U.Write(Path.ChangeExtension(asked, ".done"), "ok\n"); flight.Poll();
                    U.Write(Path.Combine(dir, "control", "events.jsonl"), "{\"t\":5.0,\"kind\":\"note\",\"text\":\"bench route: screen faded in; starting zone 1\"}\n{\"t\":10.5,\"kind\":\"section_begin\",\"name\":\"zone-1\"}\n{\"t\":70.5,\"kind\":\"section_end\",\"name\":\"zone-1\"}\n{\"t\":70.6,\"ki");
                    flight.Poll();
                    var clocks = FlightTrim.Clocks(File.ReadAllLines(results));
                    if (clocks.Count != 1 || clocks[0].Item2 - clocks[0].Item1 != 60 * System.Diagnostics.Stopwatch.Frequency) throw new Exception("The zone's clock was not carried over: " + File.ReadAllText(results));
                    File.AppendAllText(Path.Combine(dir, "control", "events.jsonl"), "nd\":\"script_end\",\"file\":\"ltl-flight.lua\",\"reason\":\"error\"}\n"); flight.Poll();
                    if (!File.ReadAllText(results).Contains("bench route: FAILED: the game ended the flight's script: error")) throw new Exception("A flight that broke off was not told");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("route protocol", () =>
            {
                const string record = "bench route: result-v1|1|100|2.0|50.0|50.0|20|20.0|20.0|end";
                var label = "selftest-flight-" + Guid.NewGuid().ToString("N");
                var file = Lab.R(label + "-route.txt");
                var fallback = Lab.R(label + "-ztrx.err");
                try
                {
                    var flight = new Runner.RouteProgress();
                    U.Write(fallback, "bench route: the world is shown\n");
                    flight.Poll(label, file);
                    string Told() => flight.Told(300).Phase; if (new Runner.RouteProgress().Told(5).Phase != "The game is loading its shaders and the world" || Told() != "In the world: timing starts in a moment") throw new Exception("before it: " + Told());
                    U.Write(fallback, "bench route: the world is shown\n2026-12-24T04:33:02Z  INFO ltl: bench route: zone 1 deck: loading (5 s), then 44 s\nbench route: zone 1 deck start\nbench route: look 6: a person of the game's, visible false, model 24, kind 6\n");
                    flight.Poll(label, file); if (!System.Text.RegularExpressions.Regex.IsMatch(Told(), "^Timing: [01] of 44 s$")) throw new Exception("while timed: " + Told());
                    // Several parts: in the wait before one it says which comes and when, there, on the overlay and never as if the last were still timed.
                    var parts = new Runner.RouteProgress(); (string Text, double Share, double Ms, string Part)? Now(double later = 0) => OverlayMath.FlightNow(U.Lines(Lab.R(label + "-route-now.txt")), DateTime.UtcNow.AddSeconds(later));
                    const string first = "bench route: benchmark loaded, 2 zones, about 200 s once in the world\nbench route: the world is shown\nbench route: zone 1 downtown: loading (62 s), then 67 s\n", flown = first + "bench route: zone 1 downtown start\n";
                    void Say(string log) { U.Write(fallback, log); parts.Poll(label, file); } bool Is(string text, string rx) => System.Text.RegularExpressions.Regex.IsMatch(text, rx);
                    Say(first); if (Now()?.Ms != 0 || !Is(Now().Value.Text, "^Next: city in 6[12] s$")) throw new Exception("before the first part: " + Now()?.Text);
                    Say(flown); if (Now(30) is not { Ms: > 29000 and < 32000 } mid || !Is(mid.Text, "^City 3[01] of 67 s$") || !Is(parts.Told(300).Phase, @"^Timing: [01] of 67 s, city \(part 1 of 2\)$")) throw new Exception("the first part: " + Now(30)?.Text + " / " + parts.Told(300).Phase);
                    double done = parts.Told(300).Percent; Say(flown + "bench route: zone 1 downtown end: 3000 frames\nbench route: zone 2 deck: loading (45 s), then 44 s\n");
                    if (Now()?.Ms != 0 || !Is(Now().Value.Text, "^Next: deck in 4[45] s$") || !Is(parts.Told(300).Phase, "^Next: deck in 4[45] s$") || parts.Told(300).Percent < done) throw new Exception("between the parts: " + Now()?.Text + " / " + parts.Told(300).Phase);
                    if (Now(60).Value.Text != "Next: deck in a moment") throw new Exception("late: " + Now(60).Value.Text);
                    Say(U.Read(fallback) + "bench route: zone 2 deck: loading (at most 45 s), then 44 s\n"); if (Now().Value.Text != "Next: deck in a moment" || parts.Told(300).Phase != "Next: deck in a moment") throw new Exception("a wait of unknown length: " + Now()?.Text + " / " + parts.Told(300).Phase);
                    Say(U.Read(fallback) + "bench route: zone 2 deck: timed in 10 s\n"); if (!Is(Now().Value.Text, "^Next: deck in (9|10) s$")) throw new Exception("its moment known: " + Now().Value.Text);
                    Say(U.Read(fallback) + "bench route: zone 2 deck start\n"); if (Now(10) is not { Ms: > 9000 and < 12000, Part: "deck" }) throw new Exception("the second part: " + Now(10)?.Text);
                    parts = new Runner.RouteProgress { Again = true }; if (parts.Told(5).Phase != "The game is loading its shaders and the world. Second try: the first one does not count") throw new Exception("a second try: " + parts.Told(5).Phase);
                    Say(first); if (!Is(Now()?.Text, "^Second try. Next: city in 6[12] s$")) throw new Exception("a second try: " + Now()?.Text); Say(flown); if (!Is(Now(1)?.Text, "^City ")) throw new Exception("a second try, timed: " + Now(1)?.Text);
                    if (OverlayMath.FlightNow(new string[0], DateTime.UtcNow) != null) throw new Exception("nothing told");
                    U.Write(file, record.Substring(0, record.Length - 3));
                    flight.Poll(label, file);
                    if (!flight.Started || flight.Finished != null) throw new Exception("Partial route record accepted");
                    U.Write(file, record + "\n");
                    flight.Poll(label, file);
                    if (flight.Result?.Frames != 100 || RouteResult.Parse(flight.Finished)?.Average != 50)
                        throw new Exception("Route record missed after switching log sources");
                }
                finally { File.Delete(file); File.Delete(fallback); File.Delete(Lab.R(label + "-route-now.txt")); }
            });
            step("report #49: Tequila's NVIDIA shader heap is written as the size it asks for", () =>
            {
                var exe = System.Text.Encoding.ASCII.GetBytes(@"MZ..crates\larp-gpu\src\nvprofile.rs..NVIDIA driver profile: the shader heap / DXCache settings are not set, and writing them needs administrator rights..");
                var kind = NvHeapSetting.KindOf(exe);
                // (0x40000000: what the Lab wrote for it before, which must not count as done)
                if (NvHeapSetting.Wanted(kind, 0x40000000) || NvHeapSetting.Target(kind, 0x40000000) != 0x80000000) throw new Exception("read as " + kind);
            });
            step("a build's NVIDIA shader heap is told by the name of the driver profile it makes, whatever the build", () =>
            {
                void Is(string program, NvHeapSetting.Kind kind, string profile)
                {
                    var exe = System.Text.Encoding.ASCII.GetBytes("MZ.." + program + ".."); var got = (NvHeapSetting.KindOf(exe), NvHeapSetting.ProfileName(exe, "hustler"));
                    if (got != (kind, profile)) throw new Exception($"{program}: {got}");
                    if (profile != null && !NvHeapSetting.BuildsOwn(profile)) throw new Exception(profile + " can't be undone");
                }
                Is("Larp (shader heap)", NvHeapSetting.Kind.Size, "Larp (shader heap)"); Is("Beer (shader heap)", NvHeapSetting.Kind.Size, "Beer (shader heap)");
                Is("not foundBeer (shader heap)NVIDIA", NvHeapSetting.Kind.Size, "Beer (shader heap)"); Is("SaveSettingsBeer (shader heap)", NvHeapSetting.Kind.Size, "Beer (shader heap)");
                Is(@"larp-gpu\src\nvprofile.rs", NvHeapSetting.Kind.Bit, "larp"); Is("the driver's heap (shader heap)", NvHeapSetting.Kind.None, null); Is("shader heap: 512 MiB", NvHeapSetting.Kind.None, null);
                Is("VIctory Suspect (shader heap)", NvHeapSetting.Kind.Size, "Suspect (shader heap)");
                const string room = "PC renderer: the driver should keep more room for this program's programs, and only an administrator may say so (NvAPI_DRS_SetSetting: -137): start it as administrator once";
                const string only = "PC renderer: the driver keeps only 512 MiB for this program's programs, with which it has been seen to end the game";
                Is(only, NvHeapSetting.Kind.Size, "Hustler (shader heap)"); if (!HeapNote.LogSaysMissing(only)) throw new Exception("Xiaohu's log line");
                Is(room, NvHeapSetting.Kind.Size, "Hustler (shader heap)"); Is("the shader heap / DXCache settings are not set", NvHeapSetting.Kind.Size, "Hustler (shader heap)");
                foreach (var odd in new[] { "darner", "my-build_2", "6build", "" }) if (NvHeapSetting.ProfileName(System.Text.Encoding.ASCII.GetBytes(room), odd) is var named && (!NvHeapSetting.BuildsOwn(named) || named == NvHeapSetting.LarpProfile)) throw new Exception(odd + ": " + named);
                if (!HeapNote.LogSaysMissing(room) || HeapNote.LogSaysMissing("PC renderer: the driver keeps 2048 MiB for this program's programs")) throw new Exception("Hustler's log line");
                foreach (var said in new[] { "ok already: hustler.exe in profile \"Larp (shader heap)\", shader heap 2048 MiB (0x80000000)", "ok set: hustler.exe added to profile \"Larp (shader heap)\", shader heap not set (the driver's 512 MiB) -> 2048 MiB (0x80000000) (applies from the game's next start)" })
                    if (HeapNote.SizeIn(said) != "2048 MiB (0x80000000)") throw new Exception("read as " + HeapNote.SizeIn(said));
                if (HeapNote.SizeIn("skip: this build has no NVIDIA shader-heap setting of its own") != null || HeapNote.SizeIn(null) != null) throw new Exception("a size out of nothing");
                if (NvHeapSetting.BuildsOwn("My games") || NvHeapSetting.BuildsOwn("Grand Theft Auto VI")) throw new Exception("a person's own profile would be undone");
            });
        }
    }
}
