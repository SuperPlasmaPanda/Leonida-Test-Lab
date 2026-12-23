// Checks of the test runner from the deep dive of 23 Dec 2026.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class DeepRunningChecks
    {
        internal static void Run(Action<string, Action> step)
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
                var log = Lab.R("selftest-busy-" + Guid.NewGuid().ToString("N") + ".log"); int Busy(bool own) => Os.Processes.Start("/bin/sh", "-c \"while :; do :; done\"", Lab.Results, log, log + ".err", own: own);
                int game = Busy(true), other = Busy(false);
                try
                {
                    System.Threading.Thread.Sleep(200); var before = Runner.CpuTimes(); System.Threading.Thread.Sleep(1500); var after = Runner.CpuTimes();
                    double Used(int pid) => after[pid] - before[pid]; string name = System.Diagnostics.Process.GetProcessById(other).ProcessName;
                    // (told for a time so short that both count, on a PC busy with other work too)
                    var said = Runner.Background(before, 1); var line = said.Split("\r\n").FirstOrDefault(l => l.StartsWith("- " + name + ":"));
                    if (Used(other) < 0.7) return;   // (this PC gave them no time: nothing to tell)
                    double told = line == null ? 0 : U.D(System.Text.RegularExpressions.Regex.Match(line, @": ([\d.]+)%").Groups[1].Value) * Environment.ProcessorCount / 100;
                    if (told < 0.6 || told > Used(other) + 0.6 * Used(game)) throw new Exception($"told: {said}; the other program used {U.F(Used(other), "0.0")} s, the game {U.F(Used(game), "0.0")} s");
                }
                finally { Os.Processes.EndTree(game); Os.Processes.EndTree(other); foreach (var f in new[] { log, log + ".err" }) File.Delete(f); }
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
            //--next
        }
    }
}
