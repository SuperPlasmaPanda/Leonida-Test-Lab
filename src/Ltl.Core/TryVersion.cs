// A new version of the Lab tried beside this one (try_version): Data\Versions\<name>, a whole Lab of its own. Its self-checks run
// in the empty copy; only then is it given this Lab's game, builds, shader caches and a copy of the benchmark save, for one short test.
// Sharing and reports are off in it. Its window opens beside this one (LTL_PREVIEW), and only what was started here is closed.
// Only the newest try is kept.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    static class TryVersion
    {
        public static string Folder => Path.Combine(Lab.Data, "Versions");
        internal static bool Linux => Os.Name == "Linux";
        // (on Linux `ltl` where there is one, as in a build made here: it needs no screen. A release has only the window's program, which answers agents as Windows' does)
        static string Program(string dir) => (Linux ? new[] { "ltl", "leonida-test-lab" } : new[] { "Leonida Test Lab.exe" }).Select(n => Directory.EnumerateFiles(dir, n, SearchOption.AllDirectories).OrderBy(f => f.Length).FirstOrDefault()).FirstOrDefault(f => f != null);
        internal static bool Ltl(string exe) => Path.GetFileName(exe) == "ltl";
        const int TestMinutes = 20;

        // One at a time: another call (each agent is a program of its own) would delete the copy this one is still unpacking or checking.
        public static object Run(string from, string name, string build, string turn, int seconds, Func<int, bool> stopped)
        {
            var until = DateTime.Now.AddSeconds(seconds);
            if (from == null) { if (name == null) return "Give from (a new version), or the name of a try going on."; var going = Path.Combine(Folder, name, "try.json"); return File.Exists(going) ? Wait(Path.GetDirectoryName(going), until, stopped) : $"No try named '{name}'."; }
            FileStream one; try { Directory.CreateDirectory(Lab.Data); one = new FileStream(Folder + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose); } catch (IOException) { return "Another try is being prepared right now: call again in some minutes."; }
            string dir; object said;
            using (one)
            {
                string own = null;   // (a turn asked for here is given back here, unless the test goes on with it)
                if (turn == null)
                {
                    own = turn = Guid.NewGuid().ToString("N").Substring(0, 8); bool test = build != null;
                    var no = PcTurns.Change((l, now) => { l.Ask(new PcTurns.Turn { Id = own, Who = "Test Lab", What = "trying a new version" + (test ? ", one short test" : ": its self-checks"), Kind = test ? "alone" : "share", Minutes = test ? TestMinutes + 15 : 15, Holds = test }, now); var w = l.Testing ? "the Lab is testing " + Agent.CurrentRun() : l.Start(own, now); if (w != null) l.Done(own, now); return w; });
                    if (no != null) return "Nothing was done yet: " + no + ". Call again when the PC is free.";
                }
                bool on = false;
                try { said = Prepare(from, name, build, own, stopped, out dir); on = said == null; }
                finally { if (own != null && !on) PcTurns.Change((l, now) => { l.Done(own, now); return 0; }); }
            }
            return said ?? Wait(dir, until, stopped);
        }
        // null: its test goes on (in at). own: the turn on the PC to give back after it.
        static object Prepare(string from, string name, string build, string own, Func<int, bool> stopped, out string at)
        {
            at = null; if (build != null && !Directory.Exists(Path.Combine(Lab.Builds, build))) return $"No build '{build}' in {Lab.Builds} (see list_builds).";
            if (Place(from, ref name, out var dir) is string not) return not;
            // ---- its files and its self-checks ----
            if (Unpack(from, dir, out var exe) is string unpacked) return unpacked; var root = Path.GetDirectoryName(exe); var (ok, checks, failed, version) = SelfChecks(exe, root, name);
            var state = new D { ["name"] = name, ["folder"] = root, ["program"] = exe, ["version"] = version, ["self_checks"] = checks, ["failed_checks"] = failed, ["build"] = build };
            if (!ok || build == null) { state["verdict"] = ok ? "The self-checks are fine. No test was asked for (build)." : "NOT GOOD: its self-checks failed, so no game was started."; Keep(dir, state); return Shown(state); }
            // ---- one short test ----
            // (the checks take minutes: the caller may have given up, and the person may have started a test or a game meanwhile)
            var hold = stopped(0) ? "the call was stopped" : Agent.CurrentRun() is string run ? "the Lab is testing " + run : U.GameRunning() ? "a game is open" : null;
            if (hold != null) { state["verdict"] = "The self-checks are fine. The test was not started: " + hold + "."; Keep(dir, state); return Shown(state); }
            if (own != null) state["turn"] = own;
            try
            {
                Settle(root);
                var label = Json.S(Json.Parse(Ask(exe, root, name, "queue_benchmark", new D { ["build"] = build, ["name"] = "try-" + name, ["warmup"] = false, ["runs"] = 1, ["why"] = "Trying this version", ["settings_tools"] = false })), "setup"); if (label == null) throw new Exception("its test could not be queued");
                state["run"] = label + "-r1"; state["started"] = DateTime.Now.ToString("s");
                var p = Start(exe, root, name, Ltl(exe) ? new[] { "run" } : new string[0], false); state["pid"] = p.Id; state["pid_started"] = p.StartTime.ToUniversalTime().ToString("o"); Keep(dir, state);
                // (its window runs what is queued by itself; asked once more, for a PC where Windows' permission was declined before)
                if (!Ltl(exe)) { var open = Path.Combine(root, "Data", "Results", "Internal", "window-heartbeat.txt"); for (int i = 0; i < 60 && !File.Exists(open) && !stopped(1000); i++) { } Ask(exe, root, name, "start_tests", null); }
            }
            catch (Exception e) { state["verdict"] = "NOT GOOD: the self-checks are fine, but its test could not be started: " + e.Message; Close(state); Keep(dir, state); return Shown(state); }
            at = dir; return null;
        }

        // Where a new version is put to be tried: its name, and the folder, empty (an earlier try's is taken away). null: fine.
        internal static string Place(string from, ref string name, out string dir)
        {
            dir = null; if (!File.Exists(from) && !Directory.Exists(from)) return "Not there: " + from;
            name = name ?? Regex.Replace(Path.GetFileName(from.TrimEnd('/', '\\')), @"(\.zip|\.tar\.gz|\.tgz)$", "", RegexOptions.IgnoreCase); name = Regex.Replace(name, "[^A-Za-z0-9._-]", "-").Trim('-', '.'); if (name == "") return "Give the try a name.";
            dir = Path.Combine(Folder, name); if (Inside(Lab.Root, from) || Inside(from, Folder)) return "from: not this Lab's own folder nor an earlier try's (tries are deleted), but the new version's.";
            if (Directory.Exists(Folder)) foreach (var old in Directory.GetDirectories(Folder)) { if (Going(old)) return $"The try '{Path.GetFileName(old)}' is still going on: call try_version with only its name."; if (FullCheck.Going(old)) return $"The check '{Path.GetFileName(old)}' is still going on: call full_check with only its name."; FullCheck.CloseLeft(old); TakeOut(Path.Combine(old, "Data", "Results", "Internal")); Directory.Delete(old, true); }
            return null;
        }
        internal static string Unpack(string from, string dir, out string exe)
        {
            exe = null; try { if (Directory.Exists(from)) CopyProgram(from, dir); else BuildFile.Unpack(from, BuildFile.Of(from), dir); } catch (Exception e) { return "It could not be unpacked: " + e.Message; }
            exe = Program(dir); if (exe == null) return $"There is no {(Linux ? "leonida-test-lab" : "Leonida Test Lab.exe")} in it."; if (Linux) BuildFile.Startable(exe);
            var settings = Path.Combine(Path.GetDirectoryName(exe), "Settings.txt"); if (File.Exists(settings)) File.Delete(settings); return null;   // (another Lab's folders: never the checks' to use)
        }
        // What a download answers when it is asked for its self-checks: they are left out of it (Directory.Build.props, Checks).
        const string LeftOut = "left out of the downloads. Build the Lab from its source to run them";
        internal static int NoChecks() { File.WriteAllText(Lab.R("selftest.txt"), $"Leonida Test Lab {Report.Version} self-check: {LeftOut}\n"); return 0; }
        internal static (bool Ok, string Said, List<string> Failed, string Version) SelfChecks(string exe, string root, string name)
        {
            var said = Say(exe, root, name, 600000, out int code, Ltl(exe) ? "selftest" : "--selftest"); var checks = Ltl(exe) ? said.Split('\n') : U.Lines(Path.Combine(root, "Data", "Results", "Internal", "selftest.txt"));
            var failed = checks.Where(l => l.StartsWith("FAIL")).Select(l => l.Trim()).ToList(); int fine = checks.Count(l => l.StartsWith("ok ")); bool none = checks.Any(l => l.Contains(LeftOut)), ok = code == 0 && failed.Count == 0 && (fine > 0 || none);
            return (ok, ok && none ? "none: they are left out of the downloads" : ok ? $"all {fine} ok" : failed.Count > 0 ? $"{failed.Count} FAILED" : $"DID NOT FINISH (exit code {code})", failed, checks.Select(l => Regex.Match(l, @"^Leonida Test Lab (\S+) self-check")).Where(m => m.Success).Select(m => m.Groups[1].Value).FirstOrDefault());
        }

        // The test going on in the copy, until it is over or the caller's time is up. Then the copy is closed and the turn given back.
        static object Wait(string dir, DateTime until, Func<int, bool> stopped)
        {
            var state = (D)Json.Parse(U.Read(Path.Combine(dir, "try.json"))); if (Json.S(state, "verdict") != null) return Shown(state);
            string root = Json.S(state, "folder"), run = Json.S(state, "run"), inside = Path.Combine(root, "Data", "Results", "Internal"); string status;
            while (true)
            {
                var f = Path.Combine(inside, run + "-status.txt"); status = File.Exists(f) ? U.Read(f).Trim() : ""; bool late = DateTime.Now > DateTime.Parse(Json.S(state, "started"), U.Inv).AddMinutes(TestMinutes);
                if (late && Runs(state) && !Data.Over(status)) EndTest(state, () => Data.Over(File.Exists(f) ? U.Read(f).Trim() : ""));
                if (Data.Over(status) || late || !Runs(state)) break;
                if (DateTime.Now >= until || stopped(2000)) return new D { ["name"] = Json.S(state, "name"), ["going_on"] = status == "" ? "its test has not started yet" : status, ["self_checks"] = Json.S(state, "self_checks"), ["note"] = "Call try_version with only the name to go on waiting." };
            }
            stopped(3000);   // (its report is written right after)
            var file = Path.Combine(root, "Data", "Results", Report.BuildName(run), Report.RunName(run), "run.json"); var report = File.Exists(file) ? Json.Parse(U.Read(file)) : null; double? fps = Json.N(Json.At(report, "frames"), "fps_median");
            state["test"] = new D { ["run"] = run, ["result"] = status == "" ? "it never started" : status, ["counted"] = Json.B(report, "counted"), ["fps_median"] = fps, ["fps_1pct_low"] = Json.N(Json.At(report, "frames"), "fps_1pct_low"), ["results"] = Path.GetDirectoryName(file) };
            bool Same(string l) { var r = SavedResult.ReadReport(l); return Json.S(r, "route") == Json.S(report, "route") && Json.B(r, "locked") == Json.B(report, "locked"); }   // (the same test only: a deck spin says nothing of a benchmark)
            var here = SavedResult.Ranked().Where(r => r.Counted && r.Fps > 0 && r.Tools == RunTools.Plain && string.Equals(r.Build, Json.S(state, "build"), StringComparison.OrdinalIgnoreCase) && Same(r.Label)).ToList(); if (here.Count > 0) state["this_lab"] = new D { ["newest_run"] = here[here.Count - 1].Label, ["fps"] = Math.Round(here[here.Count - 1].Fps, 1), ["runs"] = here.Count };
            state["its_errors"] = U.Tail(Path.Combine(inside, "runner-errors.txt"), 20).Concat(U.Tail(Path.Combine(inside, "window-errors.txt"), 20)).ToList(); state["its_events"] = U.Tail(Path.Combine(inside, "runner-events.txt"), 25).ToList();
            state["verdict"] = Json.B(report, "counted") ? $"GOOD: its self-checks are fine and its test counted ({U.F(fps ?? 0, "0.0")} fps)." + (here.Count > 0 ? $" This Lab's newest run of the build in the same test: {U.F(here[here.Count - 1].Fps, "0.0")} fps (its settings may differ; one run each says little)." : "") : "NOT GOOD: its self-checks are fine, but its test did not count.";
            Close(state); Keep(dir, state); return Shown(state);
        }

        // ---- the copy ----
        // This Lab's own Settings.txt goes along (so nothing is asked again), with its folders named in full and everything that sends turned off (sharing with a no: without an answer the copy would ask).
        internal static void Settle(string root)
        {
            var lines = Quiet(U.Lines(Lab.CfgFile));
            foreach (var (key, dir) in new[] { ("GameDir", Lab.GameDir), ("BuildsDir", Lab.Builds), ("ToolsDir", Lab.Tools), ("CacheDir", Lab.Cache), ("Ps5Dir", Lab.Ps5Dir) }) Lab.SetFolderIn(lines, key, dir, Linux);
            U.Write(Path.Combine(root, "Settings.txt"), string.Join("\r\n", lines) + "\r\n");
            if (Directory.Exists(Lab.BenchSave)) CopyAll(Lab.BenchSave, Path.Combine(root, "Data", "Benchmark save"));
        }
        // A Lab's settings for a copy of it: nothing is sent, and its results are its own.
        internal static List<string> Quiet(IEnumerable<string> settings)
        {
            var off = new[] { "SendBugReports", "ShareStats", "ShareResults", "ResultsDir", "WatchBaseline", Away.Setting };
            return settings.Where(l => !off.Any(k => Regex.IsMatch(l, @"^\s*(Linux)?" + k + @"\s*=", RegexOptions.IgnoreCase))).Append("ShareResults=0").ToList();
        }
        // A folder with a new version in it: without the results, builds and caches it may have made there (Data, but for its own parts in Data\App).
        internal static void CopyProgram(string from, string to)
        {
            var exe = Program(from) ?? throw new Exception("no Test Lab in " + from); var top = Path.GetDirectoryName(exe); Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(top)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(top).Where(d => !Path.GetFileName(d).Equals("Data", StringComparison.OrdinalIgnoreCase))) CopyAll(d, Path.Combine(to, Path.GetFileName(d)));
            var app = Path.Combine(top, "Data", "App"); if (Directory.Exists(app)) CopyAll(app, Path.Combine(to, "Data", "App"));   // (its own parts: the camera add-on, the launcher stand-in)
        }
        static void CopyAll(string from, string to)
        {
            Directory.CreateDirectory(to); foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true); foreach (var d in Directory.GetDirectories(from)) CopyAll(d, Path.Combine(to, Path.GetFileName(d)));
        }
        static bool Inside(string file, string folder) => Paths.Folder(Path.GetFullPath(file)).StartsWith(Paths.Folder(Path.GetFullPath(folder)), StringComparison.OrdinalIgnoreCase);

        internal static Process Start(string exe, string root, string name, string[] args, bool read)
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = root, CreateNoWindow = read, RedirectStandardOutput = read, RedirectStandardError = read }; foreach (var a in args) psi.ArgumentList.Add(a);
            psi.Environment["LTL_PREVIEW"] = "try-" + name; psi.Environment["LTL_BEHIND"] = "1"; psi.Environment.Remove(FullCheck.Worker); return Process.Start(psi);
        }
        static string Say(string exe, string root, string name, int ms, out int code, params string[] args)
        {
            using (var p = Start(exe, root, name, args, true))
            {
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync(); if (!p.WaitForExit(ms)) { p.Kill(true); p.WaitForExit(); code = -1; return ""; }
                code = p.ExitCode; return o.Result + e.Result;
            }
        }
        internal static string Ask(string exe, string root, string name, string tool, D args)
        {
            var words = new List<string>(); if (!Ltl(exe)) words.Add("agent"); words.Add(tool); if (args != null) words.Add(Json.Write(args, false)); var said = Say(exe, root, name, 60000, out int code, words.ToArray());
            if (code != 0) throw new Exception(said.Trim()); return said;
        }
        static void Keep(string dir, D state) => U.Write(Path.Combine(dir, "try.json"), Json.Write(state));
        static object Shown(D state) => state.Where(k => k.Value != null && !k.Key.StartsWith("pid") && k.Key != "turn" && k.Key != "program").ToDictionary(k => k.Key, k => k.Value);
        // The program started for the try, if it still runs (never another one that got its number since).
        internal static Process Open(D state)
        {
            if (Json.N(state, "pid") is not double pid) return null;
            Process p = null; try { p = Process.GetProcessById((int)pid); if (Math.Abs((p.StartTime.ToUniversalTime() - DateTime.Parse(Json.S(state, "pid_started"), U.Inv, System.Globalization.DateTimeStyles.RoundtripKind)).TotalSeconds) < 2) return p; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            p?.Dispose(); return null;
        }
        static bool Going(string dir) { var f = Path.Combine(dir, "try.json"); if (!File.Exists(f)) return false; var s = Json.Parse(U.Read(f)) as D; return s != null && Json.S(s, "verdict") == null && Runs(s); }
        internal static bool Runs(D state) { using var p = Open(state); return p != null; }
        // A test that takes too long is ended by the copy itself, which then takes its own files out of the build again.
        static void EndTest(D state, Func<bool> over)
        {
            try { Ask(Json.S(state, "program"), Json.S(state, "folder"), Json.S(state, "name"), "skip_run", null); } catch (Exception e) { Diagnostics.Skipped(e); }
            for (int i = 0; i < 60 && !over(); i++) System.Threading.Thread.Sleep(1000);
        }
        // What a copy that had to be killed left in the build it shares with this Lab (the controller stub, the flight add-on, its lines in env.ini): out, where
        // it is still the very file the copy put there.
        internal static void TakeOut(string inside)
        {
            Hustler.TakeBack(Path.Combine(inside, Hustler.JournalName));
            var lists = new List<string> { Path.Combine(inside, "input-stubs-placed.txt") }; var runs = Path.Combine(inside, "run-lifetime"); if (Directory.Exists(runs)) lists.AddRange(Directory.GetDirectories(runs).Select(d => Path.Combine(d, "files.txt")));
            foreach (var l in lists.Where(File.Exists))
            {
                bool all = true; foreach (var record in U.Lines(l).Where(x => x.Trim() != "")) try { StagedFile.Remove(record); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { all = false; Diagnostics.Skipped(e); }
                if (all) File.Delete(l);
            }
        }
        static void Close(D state)
        {
            if (Open(state) is Process p) using (p) { try { if (!Linux) p.CloseMainWindow(); if (!p.WaitForExit(15000)) p.Kill(true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            if (!Runs(state)) TakeOut(Path.Combine(Json.S(state, "folder"), "Data", "Results", "Internal"));
            if (Json.S(state, "turn") is string turn) PcTurns.Change((l, now) => { l.Done(turn, now); return 0; });
        }
    }
}
