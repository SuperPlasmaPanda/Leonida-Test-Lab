// Checks of the test runner from the deep dive of 23 Dec 2026.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class DeepRunningChecks
    {
        internal static void Run(Action<string, Action> step, List<string> notes)
        {
            step("running: a run of over an hour is told with all its minutes", () =>
            {
                foreach (var (t, want) in new[] { (new TimeSpan(0, 2, 22), "02:22"), (new TimeSpan(1, 15, 12), "75:12"), (new TimeSpan(2, 0, 5), "120:05") })
                    if (Runner.Minutes(t) != want) throw new Exception($"{t} is told as {Runner.Minutes(t)}");
            });
            step("running: a build downloaded again is compiled again when its code changed, whatever time its files say", () =>
            {
                var root = Lab.R("selftest-fetch-" + Guid.NewGuid().ToString("N")); string dest = Path.Combine(root, "build"), exe = Path.Combine(dest, "target", "release", "victory");
                var longAgo = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
                void Unpacked(string to, string code, string shader)
                {
                    foreach (var (name, text) in new[] { ("downloaded-from.txt", Runner.TimesTold + "\r\n"), ("Cargo.toml", "[workspace]"), (Path.Combine("src", "main.rs"), code), (Path.Combine("src", "sky.slang"), shader) }) { var f = Path.Combine(to, name); U.Write(f, text); File.SetLastWriteTimeUtc(f, longAgo); }
                }
                void Again(string code, string shader)
                {
                    var fresh = Path.Combine(root, "new"); Unpacked(fresh, code, shader); Runner.PutInPlace(fresh, dest, Path.Combine(root, "before")); Directory.Delete(fresh, true);
                    if (Directory.Exists(Path.Combine(root, "before")) || !File.Exists(exe)) throw new Exception("the game compiled before is gone, or the old code stayed behind");
                }
                try
                {
                    Unpacked(dest, "one", "blue"); U.Write(exe, "built"); File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddMinutes(-5));
                    if (Runner.ChangedSince(dest, exe) != null) throw new Exception("compiled again with nothing changed");
                    Again("one", "blue"); if (Runner.ChangedSince(dest, exe) != null) throw new Exception("the same code again counts as changed");
                    U.Write(Path.Combine(dest, "downloaded-from.txt"), "link: x\r\n"); Again("one", "blue"); if (Runner.ChangedSince(dest, exe) == null) throw new Exception("a game an older Test Lab may have left behind its code is not compiled");
                    File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddSeconds(5)); Again("one", "blue"); if (Runner.ChangedSince(dest, exe) != null) throw new Exception("compiled again every time");
                    File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddMinutes(-5)); foreach (var f in Directory.GetFiles(dest, "*", SearchOption.AllDirectories)) if (f != exe) File.SetLastWriteTimeUtc(f, longAgo);
                    Again("two", "blue"); if (Path.GetFileName(Runner.ChangedSince(dest, exe)) != "main.rs") throw new Exception("new code with an old time is not compiled: the old game is tested");
                    File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddSeconds(5));
                    Again("two", "red"); File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddMinutes(-5)); File.SetLastWriteTimeUtc(Path.Combine(dest, "src", "main.rs"), longAgo);
                    if (Path.GetFileName(Runner.ChangedSince(dest, exe)) != "sky.slang") throw new Exception("a changed shader is not compiled");
                    // a new build that cannot be put in place: the one that was there stays whole
                    var gone = Path.Combine(root, "nothing"); bool failed = false; try { Runner.PutInPlace(gone, dest, Path.Combine(root, "before")); } catch (DirectoryNotFoundException) { failed = true; }
                    if (!failed || File.ReadAllText(Path.Combine(dest, "src", "main.rs")) != "two" || !File.Exists(exe)) throw new Exception("the build that was there is damaged");
                    // cut off in the middle: before the new one was whole the old one comes back, after it the new one stays; one going on is left alone
                    string left = Path.Combine(root, "_download-1"), was = Path.Combine(left, "before"); void Cut() { Directory.CreateDirectory(left); Directory.Move(dest, was); U.Write(Path.Combine(dest, "half"), "x"); U.Write(Path.Combine(left, "build.txt"), "build"); }
                    Cut(); using (new FileStream(Path.Combine(left, "going-on"), FileMode.Create, FileAccess.Write, FileShare.None)) { Runner.PutBack(root); if (!Directory.Exists(was)) throw new Exception("a download going on is cleared away"); }
                    Runner.PutBack(root); if (Directory.Exists(left) || File.Exists(Path.Combine(dest, "half")) || !File.Exists(exe)) throw new Exception("the build before is not back");
                    Cut(); U.Write(Path.Combine(left, "placed.txt"), ""); Runner.PutBack(root); if (Directory.Exists(left) || !File.Exists(Path.Combine(dest, "half"))) throw new Exception("a new version that was whole is taken away");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            step("running: one locked queue file does not stop a cut-off warm-up from being set aside", () =>
            {
                var root = Lab.R("selftest-hold-" + Guid.NewGuid().ToString("N")); string cur = Path.Combine(root, "current.txt"), queue = Path.Combine(root, "q"), paused = Path.Combine(root, "p"), stuck = new string('1', 251) + ".txt";
                try
                {
                    // (a file that cannot be moved, on every system: its name is taken there, and _02 makes it longer than a name may be)
                    U.Write(cur, "zq-warm\r\n"); U.Write(Path.Combine(queue, stuck), "zq-a\r\n"); U.Write(Path.Combine(paused, stuck), "zq-c\r\n"); U.Write(Path.Combine(queue, "2.txt"), "zq-b\r\n");
                    if (RunRecovery.HoldWarmUp(cur, queue, paused) != 2 || File.Exists(cur) || File.Exists(Path.Combine(queue, "2.txt")) || !File.Exists(Path.Combine(queue, stuck))) throw new Exception("the warm-up, or the tests that need it, would start");
                    U.Write(cur, "zq-warm\r\n"); U.Write(Path.Combine(queue, "a-retry-zq-warm.txt"), "zq-warm\r\nRETRY=1\r\n");
                    if (RunRecovery.HoldWarmUp(cur, queue, paused) != 1 || File.Exists(cur) || !File.Exists(Path.Combine(paused, "a-retry-zq-warm.txt"))) throw new Exception("a warm-up whose next try was queued would start by itself");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            step("running: a test that was queued again before it was cut off runs once more, not twice", () =>
            {
                var root = Lab.R("selftest-again-" + Guid.NewGuid().ToString("N")); string q = Path.Combine(root, "q"), p = Path.Combine(root, "p");
                try
                {
                    U.Write(Path.Combine(q, "a-redo-zq-r1.txt"), "zq-r1\r\nREDO=1\r\n"); U.Write(Path.Combine(q, "1.txt"), "zq-r2\r\n"); U.Write(Path.Combine(p, "a-retry-zq-r3.txt"), "zq-r3\r\nRETRY=1\r\n");
                    foreach (var (label, want) in new[] { ("zq-r1", true), ("zq-r2", false), ("zq-r3", true), ("zq-r", false), (null, false) })
                        if (RunRecovery.QueuedAgain(label, q, p) != want) throw new Exception($"{label ?? "(none)"}: {(want ? "run twice" : "lost")}");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            step("running: the second try of a test that crashed does not write over what tells why", () =>
            {
                string id = "selftest-first-" + Guid.NewGuid().ToString("N").Substring(0, 8), dir = Path.Combine(Lab.Export, id, "r1"), kept = Path.Combine(dir, FirstTry.Folder);
                try
                {
                    FirstTry.Keep(id + "-r1"); if (Directory.Exists(dir)) throw new Exception("a folder for a test with no first try");
                    foreach (var text in new[] { "older", "0x80000003" }) { U.Write(Path.Combine(dir, "game-log.txt"), text); U.Write(Path.Combine(dir, "run.json"), "{}"); FirstTry.Keep(id + "-r1"); }
                    RunExport.Replace(dir, id + "-r1", stage =>
                    {
                        U.Write(Path.Combine(stage, "game-log.txt"), "all went well"); U.Write(Path.Combine(stage, "run.md"), "# run");
                        U.Write(Path.Combine(stage, "run.json"), "{\"label\":\"" + id + "-r1\"}");
                    });
                    if (File.ReadAllText(Path.Combine(kept, "game-log.txt")).Trim() != "0x80000003") throw new Exception("the first try's log is not there");
                    if (Directory.GetFiles(dir, "run.json", SearchOption.AllDirectories).Length != 1) throw new Exception("the first try would be taken for a run of its own");
                }
                finally { if (Directory.Exists(Path.Combine(Lab.Export, id))) Directory.Delete(Path.Combine(Lab.Export, id), true); }
            });
            step("running: a test that takes the PC down twice in a row no longer starts by itself", () =>
            {
                var note = Lab.R("selftest-cut-" + Guid.NewGuid().ToString("N") + ".txt");
                void Is(int got, int want) { if (got != want) throw new Exception($"cut off {got} times instead of {want}"); }
                try
                {
                    Is(RunRecovery.CutOff(note, "zq-r1"), 1); Is(RunRecovery.CutOff(note, "zq-r1"), 2); Is(RunRecovery.CutOff(note, "zq-r2"), 1);
                    // (closed by the person, however often: it always goes on)
                    for (int i = 0; i < 3; i++) { RunRecovery.Closed(note, "zq-r2"); Is(RunRecovery.CutOff(note, "zq-r2"), 1); }
                    File.Delete(note); for (int i = 0; i < 3; i++) { RunRecovery.Closed(note, "zq-r3"); Is(RunRecovery.CutOff(note, "zq-r3"), 0); }
                }
                finally { File.Delete(note); }
            });
            if (Os.Name == "Linux") step("running: the game is not listed among the other programs that used the CPU", () =>
            {
                var log = Lab.R("selftest-busy-" + Guid.NewGuid().ToString("N") + ".log");
                // (a program of its own name: another shell at work on this PC is not counted with it)
                var program = Lab.R("busy-" + Guid.NewGuid().ToString("N").Substring(0, 6)); File.Copy("/bin/sh", program); int Busy(bool own) => Os.Processes.Start(program, "-c \"while :; do :; done\"", Lab.Results, log, log + ".err", own: own);
                int game = Busy(true), other = Busy(false);
                try
                {
                    // (until both had a second of the CPU, however long this PC takes for it)
                    var before = Runner.CpuTimes(); var after = before; double Used(int pid) => after[pid] - before[pid]; var t = System.Diagnostics.Stopwatch.StartNew();
                    while (Used(other) < 1 || Used(game) < 1) { if (t.ElapsedMilliseconds > 60000) throw new Exception("this PC gave two programs no second of its CPU in a minute"); System.Threading.Thread.Sleep(50); after = Runner.CpuTimes(); }
                    double least = Used(other); string name = System.Diagnostics.Process.GetProcessById(other).ProcessName;
                    // (told for a time so short that both count, on a PC busy with other work too)
                    // (it names the five that used most: asked again while others are ahead of this one)
                    string said = null, line = null; CoreChecks.Soon(() => (line = (said = Runner.Background(before, 1)).Split("\r\n").FirstOrDefault(l => l.StartsWith("- " + name + ":"))) != null);
                    after = Runner.CpuTimes();   // (what it told lies between the two readings around it: the game's second would be far beyond)
                    double told = line == null ? 0 : U.D(System.Text.RegularExpressions.Regex.Match(line, @": ([\d.]+)%").Groups[1].Value) * Environment.ProcessorCount / 100;
                    if (told < least - 0.1 || told > Used(other) + 0.1) throw new Exception($"told: {said}; the other program used {U.F(Used(other), "0.0")} s, the game {U.F(Used(game), "0.0")} s");
                }
                finally { Os.Processes.EndTree(game); Os.Processes.EndTree(other); foreach (var f in new[] { log, log + ".err", program }) File.Delete(f); }
            });
            step("running: the events have their time as the Events window reads it, in every language of Windows", () =>
            {
                var was = System.Globalization.CultureInfo.CurrentCulture; var file = Lab.R("runner-events.txt"); var mark = "selftest " + Guid.NewGuid().ToString("N");
                try
                {
                    // (Finnish writes 14.05.06; made here, as a system may have no language data)
                    var other = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone(); other.DateTimeFormat.TimeSeparator = ".";
                    System.Globalization.CultureInfo.CurrentCulture = other; Runner.Event(mark);
                    var line = U.Lines(file).Last(l => l.Contains(mark)); if (!System.Text.RegularExpressions.Regex.IsMatch(line, @"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\] ")) throw new Exception(line);
                }
                finally { System.Globalization.CultureInfo.CurrentCulture = was; }
            });
            step("running: a second try is known by its own lines", () =>
            {
                var first = new List<string> { "x-r1", "LAUNCHER=1" };
                if (RunAgain.Is(first) || !RunAgain.Is(RunAgain.Of("x-r1", first, "REDO", 1).Lines) || RunAgain.Is(RunAgain.Of("x-r1", first, "RETRY", 1).Lines)) throw new Exception("a second try is not told from a first one");
            });
            step("settings check: motion blur asked off under two names is off, in the log and in the game", () =>
            {
                bool? blur(string log, params string[] asked) => SettingsCheck.Run(asked, new[] { log }).Items.First(i => i.Name == "Motion blur").Ok;
                string on = "settings  x.toml: 3 of 130 options set: motion_blur=on, hdr=off", off = on.Replace("=on", "=off"); var two = new[] { "A_MOTION_BLUR=0", "A_BLUR=off" };
                if (blur(off, two) != true || blur(on, two) != false || blur(off, "A_MOTION_BLUR=no") != true || blur(off, "A_MOTION_BLUR=1") != false) throw new Exception("off twice: " + blur(off, two) + " where the log says off, " + blur(on, two) + " where it says on");
                if (HeldSettings.Confirms("Motion blur", "0 off", new Dictionary<string, string> { ["motion blur"] = "off" }) == null) throw new Exception("the game's own word on it is not taken");
            });
            step("settings check: an upscaler only named in the settings, or another one at work, does not confirm the one asked for", () =>
            {
                SettingsCheck.Item of(string asked, params string[] log) => SettingsCheck.Run(new[] { asked }, log).Items.First(i => i.Name == "Upscaler / RR");
                foreach (var k in new[] { "dlss", "fsr", "xess" }) if (of("A_UPSCALER=" + k, "settings  x.toml: 3 of 130 options set: resolution=2560x1440, upscaler=" + k + ", hdr=off").Ok != null) throw new Exception(k + ": the settings file's own word is taken for the upscaler at work");
                var log = new[] { "INFO x: FidelityFX FSR render_size=1706x960 upscale_size=2560x1440", "INFO x: picture made upscaler=\"DLSS\"" }; var u = Upscale.Read(log);
                if (u?.Kind != "fsr" || u.By != "dlss") throw new Exception($"the log is read as {u?.Kind}, made by {u?.By}");
                if (of("A_UPSCALER=fsr", log).Ok != false || of("A_UPSCALER=dlss", log).Ok != true) throw new Exception("FSR asked, DLSS at work: " + of("A_UPSCALER=fsr", log).Said + ", " + of("A_UPSCALER=fsr", log).Ok);
            });
            step("compare: a test that was not the same every time is told, also where its settings say nothing of it", () =>
            {
                string label = "zz-lab-side-" + Guid.NewGuid().ToString("N").Substring(0, 8) + "-r1", dir = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)), sw = Lab.R(label + "-switches.txt");
                try
                {
                    string told() => Setups.LabSide(label).First(x => x.Name == "The same test every time").Value;
                    U.Write(sw, "TIMED=44\r\n"); if (told() != "on") throw new Exception("without a report: " + told());
                    foreach (var (locked, want) in new[] { (true, "on"), (false, "off") }) { U.Write(Path.Combine(dir, "run.json"), Json.Write(new Dictionary<string, object> { ["label"] = label, ["locked"] = locked })); if (told() != want) throw new Exception($"locked {locked}: {told()}"); }
                }
                finally { File.Delete(sw); try { Directory.Delete(Path.GetDirectoryName(dir), true); } catch (DirectoryNotFoundException) { } }
            });
            step("settings check: DLSS at the size the world is drawn at, enlarged by the game afterwards, is the mode asked for and no DLAA (Water 3.1.0)", () =>
            {
                string set = @"settings       C:\x\settings.ini: 12 of 356 options set: resolution=2560x1440, display_mode=borderless, frame_rate=1000, upscaler=dlss, upscaler_mode=quality",
                    world = "INFO hustler_pc::scale: the title draws its world at 0.6666667 (DLSS Quality matches title default 0.6666667)",
                    made = "INFO hustler_pc::render::dlss_sr: DLSS 4 SR: SuperSampling feature created render=1706x960 output=1706x960 perf_quality=5 preset=K flags=0xb";
                string told(string scale, params string[] log) { var items = SettingsCheck.Run(new[] { "LARP_RESOLUTION=2560x1440", "LARP_UPSCALER_SCALE=" + scale }, log).Items; bool? of(string n) => items.First(i => i.Name == n).Ok; return of("Picture size") + " " + of("Upscaler mode"); }
                void Is(string got, string want, string what) { if (got != want) throw new Exception($"{what}: {got}, not {want}"); }
                Is(told("0.6667", set, world, made), "True True", "Quality asked, the world at two thirds");
                Is(told("0.5", set, world, made), "True False", "Performance asked, the world at two thirds");
                Is(told("0.6667", set, made), "False False", "the build doesn't say what it draws at");
                Is(told("0.6667", set.Replace("2560x1440", "1706x960"), world, made), "False False", "the game shows a smaller picture");
                Is(told("0.6667", set, world, made.Replace("1706x960", "2560x1440")), "True False", "DLAA at the full size");
                Is(told("0.58", set, "INFO hustler_pc::scale: the title draws its world at 0.58 of the output's width and height (its own: 0.6666667)", made.Replace("1706x960", "1484x835")), "True True", "Balanced");
            });
            //--next
        }
    }
}
