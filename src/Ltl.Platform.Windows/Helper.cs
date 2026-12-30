// The helper (Leonida Test Lab.exe --helper <window pid>): the only part that runs with administrator
// rights. Windows asks once per session, when the first benchmark starts. It runs from the Lab's folder, like all of the Lab, and
// starts PresentMon from a folder there that administrators alone can change (SafeFolder.cs). It does these things, asked through small request files in Results\Internal\helper:
//   time  PresentMon (Intel-signed) times a game for N seconds into Results\Internal\<run>-presentmon.csv
//         (Windows lets only an administrator read its frame events)
//   kill  ends a game process the window may not end itself
//   nvprofile  writes a build's NVIDIA shader-heap setting into the driver's profile (NvHeap.cs); the build's
//         program is read to tell which value it wants, never run: no build gets administrator rights
//   nvprofile-remove  takes a build's program out of that profile again (the Play menu's undo)
//   wpr   starts or stops a Windows Performance Recorder trace (WPR=<profiles> on a test): wpr.exe comes with
//         Windows and needs administrator rights; the trace is Results\Internal\<run>-wpr.etl
// It ends with the window (a window that restarts keeps it: see NextWindow).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ltl
{
    public static class Helper
    {
        // one helper per results folder (it answers the requests in its helper folder): a second copy of the Test Lab gets its own
        static string MutexName => "Local\\LeonidaTestLab.Helper." + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(Lab.R("helper")).ToLowerInvariant()))).Substring(0, 16);
        static string Dir => Lab.R("helper");
        static int seq;

        public static bool Running()
        {
            try { using (MutexAcl.OpenExisting(MutexName, System.Security.AccessControl.MutexRights.Synchronize)) return true; }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (UnauthorizedAccessException) { return true; }
            catch { return false; }
        }
        // Why it did not start the last time, other than declined (null).
        public static string Problem { get; private set; }
        static string ProblemFile => Path.Combine(Dir, "problem.txt"); static readonly object asking = new object();
        const int Told = 3;   // (its exit code when the reason is in that file)
        // Started if it is not running (Windows' prompt). False: declined, or it could not be started safely (Problem).
        public static bool Ensure()
        {
            lock (asking)
            {
                Problem = null; if (Running()) return true;
                var why = Ask(); if (why == "") return true; if (why == null) return false;
                Problem = "the helper with administrator rights did not start: " + why; Runner.Event(Problem); return false;
            }
        }
        // "": it runs. null: declined. Else what went wrong.
        static string Ask()
        {
            try { File.Delete(ProblemFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Process first = null; var own = Environment.ProcessPath;
            try { first = Process.Start(new ProcessStartInfo(own, "--helper " + Environment.ProcessId) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetDirectoryName(own) }); }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { return null; }
            catch (System.ComponentModel.Win32Exception e) { return e.Message; }
            using (first)
                for (var waited = Stopwatch.StartNew(); waited.ElapsedMilliseconds < 60000; Thread.Sleep(100))   // (a virus scanner may read the program whole first)
                {
                    if (Running()) return "";
                    if (first != null && first.HasExited && first.ExitCode != 0) return Reason() ?? "it ended with code " + first.ExitCode;
                    if (Reason() is string r) return r;
                }
            return "it did not answer within a minute";
        }
        static string Reason() { try { var t = File.Exists(ProblemFile) ? File.ReadAllText(ProblemFile).Trim() : ""; return t == "" ? null : t; } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; } }
        // Answer: "ok ..." or "error ...".
        public static string Request(string kind, IEnumerable<string> lines, int timeoutMs)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var id = $"{Process.GetCurrentProcess().Id}-{Interlocked.Increment(ref seq)}";
                var tmp = Path.Combine(Dir, id + ".tmp"); var req = Path.Combine(Dir, id + ".req"); var res = Path.Combine(Dir, id + ".res");
                File.WriteAllLines(tmp, new[] { kind }.Concat(lines).ToArray()); File.Move(tmp, req);
                var waited = Stopwatch.StartNew();   // (never the PC's clock: summer time moves it by an hour)
                for (int i = 0; waited.ElapsedMilliseconds < timeoutMs; i++)
                {
                    if (File.Exists(res)) { Thread.Sleep(30); var a = U.Read(res).Trim(); try { File.Delete(res); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } return a; }
                    // (a helper that is gone answers nothing: said within seconds, not after the whole wait)
                    if (i % 40 == 39 && !Running()) { try { File.Delete(req); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } return "error: the helper is not running any more"; }
                    Thread.Sleep(50);
                }
                try { File.Delete(req); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                return "error: the helper did not answer";
            }
            catch (Exception e) { return "error: " + e.Message; }
        }

        // PresentMon: the copy that comes with the Test Lab (App\PresentMon), else one in Tools.
        // PresentMon's standard output is UTF-16 (with its mark); every reader of a run's CSV expects the UTF-8 its own file was.
        internal static void Utf8Csv(string csv)
        {
            try
            {
                if (!File.Exists(csv)) return; byte[] head = new byte[2];
                using (var f = File.OpenRead(csv)) if (f.Read(head, 0, 2) < 2 || head[0] != 0xFF || head[1] != 0xFE) return;
                var tmp = csv + ".utf8"; File.WriteAllText(tmp, File.ReadAllText(csv, System.Text.Encoding.Unicode), new System.Text.UTF8Encoding(false));
                File.Copy(tmp, csv, true); File.Delete(tmp);
            }
            catch (Exception e) { Diagnostics.Log("PresentMon CSV to UTF-8", e); }
        }
        const string RunSession = "LeonidaTestLab", LiveSession = "LeonidaTestLabLive";   // (Live: the Play overlay's, Ui\Overlay.cs)
        // Ends a PresentMon trace session. Killing PresentMon leaves its session running in Windows with nothing reading it
        // (until the PC restarts), and a later capture then gets no frames.
        static void EndSession(string name)
        {
            try
            {
                var pm = SafePresentMon(out _); if (pm == null) return;
                using (var p = Process.Start(new ProcessStartInfo(pm, "--terminate_existing_session --session_name " + name) { WorkingDirectory = Path.GetDirectoryName(pm), UseShellExecute = false, CreateNoWindow = true }))
                    if (!p.WaitForExit(10000)) try { p.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            catch (Exception e) { Diagnostics.Log("end the PresentMon session " + name, e); }
        }

        static bool IsLive(string done) => string.Equals(done, Lab.R("live-presentmon.done"), StringComparison.OrdinalIgnoreCase);   // (the whole name: a run may be called "...-live")
        // The overlay's live capture ended, its file free again.
        static void EndLive(List<Tuple<LabProc.Child, string>> kids)
        {
            EndSession(LiveSession);
            foreach (var k in kids.Where(k => IsLive(k.Item2)).ToArray())
            {
                try { if (!k.Item1.HasExited) k.Item1.Kill(); for (int i = 0; i < 20 && !k.Item1.HasExited; i++) Thread.Sleep(100); } catch (Exception e) { Diagnostics.Log("stop live PresentMon", e); }
                kids.Remove(k); k.Item1.Dispose();
            }
        }

        // The one this helper runs: a copy that only administrators can change. null: none, with the answer that says why.
        static string SafePresentMon(out string error)
        {
            var from = PresentMon(); if (from == null) { error = "error: PresentMon is missing (App\\PresentMon)"; return null; }
            var pm = safe.PresentMon(from, out var why); error = why == null ? null : "error: " + why; return pm;
        }

        public static string PresentMon()
        {
            foreach (var d in new[] { Path.Combine(Lab.AppDir, "PresentMon"), Path.Combine(Lab.Tools, "PresentMon") })
                if (Directory.Exists(d)) { var f = Directory.GetFiles(d, "PresentMon*.exe").FirstOrDefault(); if (f != null) return f; }
            return null;
        }

        // A Test Lab that restarts (an update, its own restart) opens a new window within seconds: the helper stays for it,
        // so a queued benchmark does not wait for Windows' prompt again. Only the Test Lab program in this same folder.
        static int NextWindow()
        {
            var exe = Path.Combine(Lab.Root, "Leonida Test Lab.exe"); int me = Environment.ProcessId;
            for (var waited = Stopwatch.StartNew(); waited.ElapsedMilliseconds < 60000; Thread.Sleep(500))
            {
                var found = 0;
                foreach (var p in Process.GetProcessesByName("Leonida Test Lab"))
                    using (p)
                    {
                        if (found != 0) continue;
                        try { if (p.Id != me && string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(LabProcEnv.CommandLine(p.Id) ?? "", @"\s(--helper|agent|--selftest)\b")) found = p.Id; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    }
                if (found != 0) return found;
            }
            return 0;
        }

        // ---------------- the elevated side ----------------
        static SafeFolder safe;   // (where it runs PresentMon from)
        public static int Main(string[] args)
        {
            // (nothing of the person's settings, nor a DLL beside the program, gets into what runs with these rights from here on)
            SetDefaultDllDirectories(0x800); var env = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value); var were = env.Keys.ToList();
            SafeFolder.Clean(env, Environment.GetFolderPath(Environment.SpecialFolder.Windows)); foreach (var k in were.Where(k => !env.ContainsKey(k))) Environment.SetEnvironmentVariable(k, null); foreach (var (k, v) in env) Environment.SetEnvironmentVariable(k, v);
            if (Running()) return 0;
            try { safe = SafeFolder.Make(Lab.Results); }
            catch (Exception e) when (e is SafeFolder.Refused || e is IOException || e is UnauthorizedAccessException) { Directory.CreateDirectory(Dir); File.WriteAllText(ProblemFile, e.Message); return Told; }
            using (safe) { Environment.SetEnvironmentVariable("TEMP", safe.Dir); Environment.SetEnvironmentVariable("TMP", safe.Dir); return Run(args); }
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetDefaultDllDirectories(uint which);   // (0x800: Windows' own folder only)
        static int Run(string[] args)
        {
            int windowPid = 0; if (args.Length > 1) int.TryParse(args[1], out windowPid);
            using (var m = new Mutex(true, MutexName, out bool mine))
            {
                if (!mine) return 0;
                safe.Sweep(Lab.Results, StopLeftWpr);
                var kids = new List<Tuple<LabProc.Child, string>>();   // PresentMon runs and the file that says each is over
                Directory.CreateDirectory(Dir);
                foreach (var f in Directory.GetFiles(Dir)) { try { if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalSeconds > 20) File.Delete(f); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                // The program this helper runs, as it is now. An update puts a new program in its place (the old one is kept as
                // .old-<time>.exe while this runs from it): then this helper ends with the window instead of staying for the next
                // one, so the new version's own helper starts with its first test (and the old program can be deleted).
                var exe = Path.Combine(Lab.Root, "Leonida Test Lab.exe");
                Func<string> stamp = () => { try { var fi = new FileInfo(exe); return fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; } catch { return ""; } };
                var mine0 = stamp();
                try
                {
                    // (the window held by its process, not its number: a number Windows gives to another program later keeps nothing alive)
                    Process wp = null; Func<bool> alive = () => { try { if (wp == null) wp = Process.GetProcessById(windowPid); return !wp.HasExited; } catch { return false; } };
                    while (windowPid == 0 || alive() || (WprOver() && stamp() == mine0 && (windowPid = NextWindow()) != 0 && (wp = null) == null))
                    {
                        foreach (var k in kids.ToArray())
                        {
                            if (!k.Item1.HasExited) continue;
                            try
                            {
                                int code = k.Item1.ExitCode;
                                if (k.Item2.EndsWith("-presentmon.done", StringComparison.OrdinalIgnoreCase) && !IsLive(k.Item2)) Utf8Csv(k.Item2.Substring(0, k.Item2.Length - 5) + ".csv");
                                RunExport.WriteIndex(k.Item2, code == 0 ? "done" : "Capture process exited with code " + code);
                            }
                            catch (Exception e) { Diagnostics.Log("finish " + k.Item2, e); }
                            finally { kids.Remove(k); k.Item1.Dispose(); }
                        }
                        foreach (var req in Directory.GetFiles(Dir, "*.req").OrderBy(f => File.GetCreationTimeUtc(f)))
                        {
                            string answer;
                            try { var l = File.ReadAllLines(req); answer = Do(l[0], l.Skip(1).ToArray(), kids); }
                            catch (Exception e) { answer = "error: " + e.Message; }
                            try { File.Delete(req); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                            try { var res = Path.ChangeExtension(req, ".res"); File.WriteAllText(res + ".tmp", answer); File.Move(res + ".tmp", res); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                        }
                        Thread.Sleep(100);
                    }
                }
                finally
                {
                    foreach (var k in kids) { try { if (!k.Item1.HasExited) k.Item1.Kill(); } catch (Exception e) { Diagnostics.Log("close capture", e); } finally { k.Item1.Dispose(); } }
                    foreach (var s in kids.Select(k => IsLive(k.Item2) ? LiveSession : RunSession).Distinct()) EndSession(s);
                    WprOver();
                    U.KillGame();
                }
            }
            return 0;
        }
        // WPR's built-in profiles a test may ask for (wpr -profiles lists them all).
        static string activeWpr;
        static readonly string Wpr = Path.Combine(Environment.SystemDirectory, "wpr.exe");
        // The note that a recording of this helper's runs. It is in the folder only administrators can change, so the next helper can
        // believe it (StopLeftWpr): a recording goes on in Windows, onto the disk, also when the helper is ended.
        static string WprNote => Path.Combine(safe.Dir, SafeFolder.WprNote);
        static string RunWpr(string args, int ms)
        {
            var psi = new ProcessStartInfo(Wpr, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(ms)) { try { p.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } return "timeout"; }
                return $"exit {p.ExitCode}: {o.Result.Trim()} {e.Result.Trim()}".Trim();
            }
        }
        // This helper's recording, if one still runs, thrown away: whoever asked for it is gone. (Always true, for the loop that asks.)
        static bool WprOver()
        {
            if (activeWpr == null) return true;
            try { var said = Do("wpr", new[] { "cancel", activeWpr }, null); if (said != "ok") Diagnostics.Log("close WPR", new Exception(said)); }
            catch (Exception ex) { Diagnostics.Log("close WPR", ex); }
            return true;
        }
        // The same for the recording of a helper that was ended before it could do so.
        static void StopLeftWpr()
        {
            try { if (File.Exists(Wpr)) Runner.Event("A Windows recording that an earlier helper left running was ended: wpr " + RunWpr("-cancel", 60000)); }
            catch (Exception ex) { Diagnostics.Log("end the WPR recording left behind", ex); }
        }
        static readonly string[] WprProfiles = { "VirtualAllocation", "ReferenceSet", "ResidentSet", "Pool", "CPU", "GPU", "DiskIO", "FileIO" };
        static readonly Regex SafeName = new Regex(@"^[A-Za-z0-9._-]{1,120}$");
        static string Do(string kind, string[] l, List<Tuple<LabProc.Child, string>> kids)
        {
            switch (kind)
            {
                case "cancel_capture":
                    {
                        if (l.Length != 1 || !SafeName.IsMatch(l[0])) return "error: bad request";
                        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        {
                            Lab.R(l[0] + "-presentmon.done")
                        };
                        foreach (var child in kids.Where(k => names.Contains(k.Item2)).ToArray())
                            if (!child.Item1.HasExited) { child.Item1.Kill(); EndSession(RunSession); }
                        if (activeWpr == l[0] || activeWpr == l[0] + "-after")
                            return Do("wpr", new[] { "cancel", activeWpr }, kids);
                        return "ok";
                    }
                case "live":
                    {
                        // pid: PresentMon on the game for the Play overlay (Ui\Overlay.cs) until it closes or live_stop, into Results\Internal\live-presentmon.csv
                        if (l.Length < 1 || !int.TryParse(l[0], out var pid)) return "error: bad request";
                        var pm = SafePresentMon(out var no); if (pm == null) return no;
                        // (never beside a benchmark's own capture: the second would leave the first with no frames)
                        if (kids.Any(k => !k.Item1.HasExited && k.Item2.EndsWith("-presentmon.done", StringComparison.OrdinalIgnoreCase) && !IsLive(k.Item2)))
                            return "error: a benchmark's frame timing is running";
                        EndLive(kids);
                        var csv = Lab.R("live-presentmon.csv"); var done = Lab.R("live-presentmon.done");
                        File.Delete(done); File.Delete(csv);
                        // (through this helper, which keeps the file small. Into a pipe PresentMon writes plain letters instead of UTF-16, and
                        //  would lose the rows of a game whose program has others in its name: that one writes the file itself, as it grows)
                        bool small; try { using (var game = Process.GetProcessById(pid)) small = game.ProcessName.All(c => c < 128); } catch (ArgumentException) { return "error: the game is not running"; }
                        // (to its standard output, which goes to a file others may read while it is written: its own
                        // --output_file is opened for it alone until it closes, so it cannot be read live)
                        var child = LabProc.StartTracked(pm, $"--process_id {pid} --output_stdout --terminate_on_proc_exit --no_console_stats --stop_existing_session --session_name {LiveSession}", Path.GetDirectoryName(pm), csv, Lab.R("live-presentmon.err"), to: small ? new LiveFile(csv) : null);
                        kids.Add(Tuple.Create(child, done));
                        return "ok";
                    }
                case "live_stop":
                    {
                        EndLive(kids);
                        return "ok";
                    }
                case "time":
                    {
                        // pid, seconds, run name
                        if (l.Length < 3 || !int.TryParse(l[0], out var pid) || !int.TryParse(l[1], out var secs) || secs < 1 || secs > 600 || !SafeName.IsMatch(l[2])) return "error: bad request";
                        var pm = SafePresentMon(out var no); if (pm == null) return no;
                        var csv = Lab.R(l[2] + "-presentmon.csv"); var done = Lab.R(l[2] + "-presentmon.done");
                        File.Delete(done);
                        File.Delete(csv);
                        // The overlay's live capture (Play's, or a benchmark's own overlay before its timing) is ended first:
                        // it takes the graphics events this one needs (it would then see no frames at all).
                        EndLive(kids);
                        // (its CSV through its standard output, into a file others may read while it is written: the overlay over
                        //  the run reads it live; PresentMon's own --output_file is held shut. Made UTF-8 when it ends: Utf8Csv)
                        var child = LabProc.StartTracked(pm, $"--process_id {pid} --output_stdout --timed {secs} --terminate_after_timed --no_console_stats --track_gpu_video --track_frame_type --track_pc_latency" + (Lab.Get("PresentMonHw", "0") == "1" ? " --track_hw_measurements" : "") + (l.Length > 3 && l[3] == "qpc" ? " --qpc_time" : "") + " --stop_existing_session --session_name " + RunSession, Path.GetDirectoryName(pm), csv, Lab.R(l[2] + "-presentmon.err"));
                        kids.Add(Tuple.Create(child, done));
                        return "ok";
                    }
                case "time_end":
                    {
                        // A capture ended before its time is up (a camera flight ends when its route does): PresentMon's own way,
                        // its trace session stopped, so the PresentMon timing the run ends as it would at the end of --timed (its
                        // file complete, its done file written).
                        var pm = SafePresentMon(out var no); if (pm == null) return no;
                        using (var stopper = LabProc.StartTracked(pm, "--terminate_existing_session --session_name " + RunSession, Path.GetDirectoryName(pm), Lab.R("presentmon-stop.log"), Lab.R("presentmon-stop.err")))
                        {
                            for (int i = 0; i < 150 && !stopper.HasExited; i++) Thread.Sleep(100);
                            return stopper.HasExited ? "ok" : "error: PresentMon did not stop its session";
                        }
                    }
                // (no "game" request any more: games are started by the window, never as administrator for whoever asks)
                case "kill":
                    // Only the games named ("<id> <start>" lines from the window's own list, both checked) and those this
                    // helper started: never another game, such as the person's.
                    U.KillGame();
                    foreach (var x in l)
                    {
                        var pr = x.Split(' ');
                        if (pr.Length != 2 || !int.TryParse(pr[0], out var kp) || !long.TryParse(pr[1], out var kt) || kt == 0 || OwnGames.StartTicks(kp) != kt) continue;
                        try { using (var gp = Process.GetProcessById(kp)) if (Engine.ProcNames.Contains(gp.ProcessName, StringComparer.OrdinalIgnoreCase) && OwnGames.StartTicks(kp) == kt && !U.Close(gp)) Diagnostics.Log("close owned process", new Exception($"process {kp} ({gp.ProcessName}) is still there 3 s after it was told to close")); }
                        catch (ArgumentException) { }
                        catch (Exception e) { Diagnostics.Log("close owned process", e); }
                    }
                    return "ok";
                case "wpr":
                    {
                        // start|stop, run name, profiles (start only: a comma list of WPR's built-in profiles)
                        if (l.Length < 2 || !SafeName.IsMatch(l[1])) return "error: bad request";
                        if (!File.Exists(Wpr)) return "error: wpr.exe is not in " + Environment.SystemDirectory;
                        if (l[0] == "start")
                        {
                            var profiles = (l.Length > 2 ? l[2] : "VirtualAllocation").Split(',').Select(x => x.Trim()).Where(x => WprProfiles.Contains(x)).ToList();
                            if (profiles.Count == 0) return "error: no known profile (" + string.Join(", ", WprProfiles) + ")";
                            // Leave existing Windows trace sessions alone. A conflict is reported by -start.
                            // (One of this helper's own that was never ended goes first: with it every start would fail.)
                            WprOver(); if (activeWpr != null) return "error: the recording of " + activeWpr + " could not be ended"; File.WriteAllText(WprNote, l[1]);
                            var a = RunWpr(string.Join(" ", profiles.Select(x => "-start " + x)) + " -filemode", 60000);
                            if (!a.StartsWith("exit 0")) { File.Delete(WprNote); return "error: wpr " + a; }
                            activeWpr = l[1];
                            return "ok " + string.Join(",", profiles);
                        }
                        if (l[0] == "cancel" && activeWpr == l[1])
                        {
                            var cancelled = RunWpr("-cancel", 60000);
                            if (!cancelled.StartsWith("exit 0")) return "error: wpr " + cancelled;
                            activeWpr = null; File.Delete(WprNote);
                            return "ok";
                        }
                        if (l[0] == "stop" && activeWpr == l[1])
                        {
                            var etl = Lab.R(l[1] + "-wpr.etl"); try { File.Delete(etl); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                            var a = RunWpr($"-stop \"{etl}\"", 600000);
                            if (a.StartsWith("exit 0")) { activeWpr = null; File.Delete(WprNote); }
                            if (!(a.StartsWith("exit 0") && File.Exists(etl))) return "error: wpr " + a;
                            // Keep the raw trace by default. CSV conversion can exceed the trace size several times over.
                            if (l.Length > 2 && l[2] == "csv")
                            {
                                var csv = Lab.R(l[1] + "-wpr.csv");
                                var partial = csv + ".partial";
                                try
                                {
                                    var tr = Path.Combine(Environment.SystemDirectory, "tracerpt.exe");
                                    var psi = new ProcessStartInfo(tr, $"\"{etl}\" -o \"{partial}\" -of CSV -y")
                                        { UseShellExecute = false, CreateNoWindow = true };
                                    using (var p = Process.Start(psi))
                                    {
                                        if (!p.WaitForExit(900000))
                                        {
                                            p.Kill();
                                            throw new TimeoutException("WPR CSV export timed out.");
                                        }
                                        if (p.ExitCode != 0 || !File.Exists(partial))
                                            throw new IOException("WPR CSV export failed with exit code " + p.ExitCode);
                                    }
                                    if (File.Exists(csv)) File.Replace(partial, csv, null);
                                    else File.Move(partial, csv);
                                    Runner.Event($"{l[1]}: WPR CSV saved");
                                }
                                catch (Exception ex) { Diagnostics.Log("export WPR CSV", ex, l[1]); }
                            }
                            return "ok " + new FileInfo(etl).Length;
                        }
                        return "error: start or stop";
                    }
                case "nvprofile":
                    {
                        // exe path: the build's NVIDIA shader-heap setting (0x001ABC0F) written into the driver's profile for
                        // its program by the Test Lab's own code (NvHeap.cs). The build's program is read, never run.
                        if (l.Length < 1) return "error: bad request";
                        var exe = l[0].Trim();
                        if (!File.Exists(exe)) return "error: exe not found";
                        if (!Engine.KnownGame(exe)) return "error: not a known game exe";
                        try { return NvHeap.Ensure(exe); }
                        catch (Exception ex) { return "error: " + ex.Message; }
                    }
                case "nvprofile-remove":
                    {
                        // exe path: the Play menu's undo (NvHeap.Remove): the program out of a build's profile, nothing run
                        if (l.Length < 1) return "error: bad request";
                        var exe = l[0].Trim();
                        if (!Engine.KnownGame(exe)) return "error: not a known game exe";
                        try { return NvHeap.Remove(exe); }
                        catch (Exception ex) { return "error: " + ex.Message; }
                    }
            }
            return "error: unknown request";
        }
    }
}
