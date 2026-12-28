// Regression checks for the length of a deck spin (SpinLength.cs): 44 s by default, a length that was saved, queued or measured
// stays as it is, and results of different lengths are kept apart. Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class SpinLengthChecks
    {
        static void Same(object got, object want, string what) { if (!Equals(got, want)) throw new Exception($"{what}: {got ?? "nothing"}, not {want}"); }
        static Dictionary<string, object> D(params object[] kv) { var d = new Dictionary<string, object>(); for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1]; return d; }

        // With the person's own length set (or none), and put back as it was.
        static void With(string own, Action check)
        {
            var were = File.Exists(Lab.CfgFile) ? File.ReadAllBytes(Lab.CfgFile) : null;
            try
            {
                File.WriteAllLines(Lab.CfgFile, U.Lines(Lab.CfgFile).Where(l => !l.StartsWith("TimedSeconds")).Concat(own == null ? new string[0] : ("TimedSeconds=" + own).Split(' ')));
                check();
            }
            finally { if (were != null) File.WriteAllBytes(Lab.CfgFile, were); else File.Delete(Lab.CfgFile); }
        }

        internal static void Run(Action<string, Action> step)
        {
            step("a card crash told by the card timer: its steps are in the crash record", () =>
            {
                string label = "selftest-card-steps", file = Lab.R(label + "-gpu-crash.txt"), record = Lab.R(label + "-crash.txt");
                try
                {
                    File.WriteAllText(file, "The graphics card crashed at 11.2 s: the card stopped responding (0x887A0006).\n\nA list the card had not finished: 2 of its 6 steps done. The step it was on: ray tracing.\n");
                    Crash.Collect(record, label, Environment.ProcessPath, null, DateTime.Now.AddMinutes(-1), new string[0], null, 0, 3); Same(File.ReadAllText(record).Contains("The step it was on: ray tracing") || File.ReadAllText(record).Contains("It was on: ray tracing"), true, "the step in the record");
                    Crash.Collect(record, label, Environment.ProcessPath, null, DateTime.Now.AddMinutes(1), new string[0], null, 0, 3); Same(File.ReadAllText(record).Contains("ray tracing"), false, "an older crash in the record");
                }
                finally { File.Delete(file); File.Delete(record); }
            });
            step("a new deck spin is timed for two full turns of the camera, a warm-up as before, and a length of one's own is kept", () =>
            {
                Same(SpinLength.Default, 44, "the default");
                With(null, () =>
                {
                    Same(SpinLength.For("x-r1"), 44, "a run"); Same(SpinLength.For("x-warm"), 20, "a warm-up");
                    Same(U.Key(BenchmarkPreset.WithDefaults(new List<string>(), false), "TIMED"), "44", "the Benchmark window");
                    Same(U.Key(BenchmarkPreset.WithDefaults(new List<string> { "TIMED=20" }, false), "TIMED"), "20", "a saved preset of 20 s");
                    foreach (var env in Engine.Prefixes) Same(U.Key(BenchmarkPreset.WithDefaults(Community.CommunityLines(env, w => true), false), "TIMED"), "44", "the Community test of " + env);
                });
                With("60", () => { Same(SpinLength.For("x-r1") + "/" + SpinLength.For("x-warm"), "60/60", "a length saved in Settings"); }); With("20 TimedSecondsChosen=1", () => { Same(SpinLength.For("x-r1") + "/" + SpinLength.For("x-warm"), "20/20", "20 s, chosen"); });
                With("20", () => { Same(SpinLength.For("x-r1") + "/" + SpinLength.For("x-warm"), "44/20", "the 20 s an older window wrote down by itself"); });
            });
            step("a test's own length, a camera flight and a build's preparation get no other length written in", () =>
            {
                With(null, () =>
                {
                    string added(params string[] more) { var l = new List<string> { "x-r1", "REPO=x" }; l.AddRange(more); int n = l.Count; SpinLength.Write(l, l[0]); return string.Join(" ", l.Skip(n)); }
                    Same(added(), "TIMED=44", "a deck spin that says no length"); Same(added("ROUTE="), "TIMED=44", "a deck spin with an empty route");
                    foreach (var own in new[] { "TIMED=20", "ROUTE=virage-downtown-60s", "PREPARE=1" }) Same(added(own), "", own);
                    var warm = new List<string> { "x-warm" }; SpinLength.Write(warm, "x-warm"); Same(warm[1], "TIMED=20", "a warm-up");
                });
            });
            step("a run's length is read from its report, else from its settings; a flight has none", () =>
            {
                string label = "selftest-length-" + Guid.NewGuid().ToString("N").Substring(0, 8), kept = Lab.R(label + "-switches.txt");
                try
                {
                    File.WriteAllLines(kept, new[] { "REPO=x", "TIMED=20" }); Same(SpinLength.Of(null, label), 20, "settings of 20 s");
                    Same(SpinLength.Of(D("measurement", D("requested_seconds", 44.0)), label), 44, "a report of 44 s"); Same(SpinLength.Of(D("route", "virage", "measurement", D("requested_seconds", 44.0)), label), 0, "a flight's report");
                    File.WriteAllLines(kept, new[] { "REPO=x" }); Same(SpinLength.Of(null, label), 30, "settings with no length (30 s, as they were timed)");
                    File.WriteAllLines(kept, new[] { "REPO=x", "ROUTE=virage", "TIMED=44" }); Same(SpinLength.Of(null, label), 0, "a flight's settings");
                }
                finally { File.Delete(kept); }
            });
            step("of a build's runs the ones as long as its newest make its number", () =>
            {
                string of(params int[] s) => string.Join(" ", SpinLength.LikeNewest(s, x => x));
                Same(of(20, 20, 44, 44), "44 44", "44 s after 20 s"); Same(of(44, 20), "20", "20 s after 44 s"); Same(of(20, 20), "20 20", "one length"); Same(of(), "", "no runs");
            });
            step("spins of 20 s and of 44 s get no verdict, and a fair A/B of the two times both for 44 s", () =>
            {
                string id = "selftest-ab-" + Guid.NewGuid().ToString("N").Substring(0, 8), build = Path.Combine(Lab.Builds, id); var made = new List<string>(); Directory.CreateDirectory(build);
                Setup of(string name, int seconds)
                {
                    var labels = new[] { name + "-r1", name + "-r2" };
                    foreach (var l in labels) { made.Add(Lab.R(l + "-switches.txt")); File.WriteAllLines(made.Last(), new[] { "REPO=" + build, "EXTERNAL=" + Runner.TurningStart, "TIMED=" + seconds }); }
                    return new Setup { Key = name, Mode = "X", Method = "PresentMon", Labels = string.Join("|", labels), Samples = new[] { 40.0, 40.1 } };
                }
                try
                {
                    Setup a = of(id + "-a", 20), b = of(id + "-b", 44), c = of(id + "-c", 44); b.Samples = c.Samples = new[] { 60.0, 60.1 };
                    if (Setups.ComparisonMismatch(a, b) == null || !Setups.VerdictOf(a, b, out var real).Contains("No performance verdict") || real) throw new Exception("20 s against 44 s got a verdict");
                    if (Setups.ComparisonMismatch(b, c) != null) throw new Exception("two of 44 s are not compared: " + Setups.ComparisonMismatch(b, c));
                    Same(U.Key(Setups.AgainLines(a, 3, "x", out var problem), "TIMED"), "20", "tested again (" + problem + ")");
                    var la = Setups.AgainLines(a, 3, "x", out problem); var lb = Setups.AgainLines(b, 3, "x", out problem); SpinLength.Same(la, lb);
                    Same(string.Join(" ", la.Concat(lb).Where(l => l.StartsWith("TIMED="))), "TIMED=44 TIMED=44", "a fair A/B");
                }
                finally { foreach (var f in made) File.Delete(f); Directory.Delete(build, true); }
            });
            step("the time a queue takes counts a spin longer than 20 s, not a flight's line that is not used", () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "ltl-minutes-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    string file(string n, params string[] l) { var f = Path.Combine(dir, n); File.WriteAllLines(f, l); return f; }
                    Same(Math.Round(SpinLength.Minutes(new[] { file("a", "a", "TIMED=20"), file("b", "b", "TIMED=80"), file("c", "c", "ROUTE=virage", "TIMED=80") }), 2), 10.0, "minutes");
                }
                finally { Directory.Delete(dir, true); }
            });
        }
    }
}
