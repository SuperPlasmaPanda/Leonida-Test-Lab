// The helper (Leonida Test Lab.exe --helper <window pid>): the only part that runs with administrator
// rights. Windows asks once per session, when the first benchmark starts. It does these things, asked
// through small request files in Results\Internal\helper:
//   time  PresentMon (Intel-signed) times a game for N seconds into Results\Internal\<run>-presentmon.csv
//         (Windows lets only an administrator read its frame events)
//   kill  ends a game process the window may not end itself
//   nvprofile  writes a build's NVIDIA shader-heap setting into the driver's profile (NvHeap.cs); the build's
//         program is read to tell which value it wants, never run: no build gets administrator rights
//   nvprofile-remove  takes a build's program out of that profile again (the Play menu's undo)
//   wpr   starts or stops a Windows Performance Recorder trace (WPR=<profiles> on a test): wpr.exe comes with
//         Windows and needs administrator rights; the trace is Results\Internal\<run>-wpr.etl
//   pix   a PIX timing capture of the running game for the timed seconds (PIX=1): pixtool.exe (signed by Microsoft)
//         attaches to the game; the capture is Results\Internal\<run>.wpix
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
        static string MutexName => "Local\\LeonidaTestLab.Helper." + BitConverter.ToString(System.Security.Cryptography.SHA1.Create().ComputeHash(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(Lab.R("helper")).ToLowerInvariant()))).Replace("-", "").Substring(0, 16);
        static string Dir => Lab.R("helper");
        static int seq;

        public static bool Running()
        {
            try { using (MutexAcl.OpenExisting(MutexName, System.Security.AccessControl.MutexRights.Synchronize)) return true; }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (UnauthorizedAccessException) { return true; }
            catch { return false; }
        }
        // Started if it is not running (Windows' prompt). False: declined.
        public static bool Ensure()
        {
            if (Running()) return true;
            try
            {
                Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--helper " + Process.GetCurrentProcess().Id)
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Lab.Root });
            }
            catch { return false; }
            for (int i = 0; i < 100; i++) { if (Running()) return true; Thread.Sleep(100); }
            return false;
        }
        // Answer: "ok ..." or "error ...".
        public static string Request(string kind, IEnumerable<string> lines, int timeoutMs)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var id = $"{Process.GetCurrentProcess().Id}-{Interlocked.Increment(ref seq)}";
                var tmp = Path.Combine(Dir, id + ".tmp"); var req = Path.Combine(Dir, id + ".req"); var res = Path.Combine(Dir, id + ".res");
                File.WriteAllLines(tmp, new[] { kind }.Concat(lines).ToArray()); File.Move(tmp, req);
                var end = DateTime.Now.AddMilliseconds(timeoutMs);
                for (int i = 0; DateTime.Now < end; i++)
                {
                    if (File.Exists(res)) { Thread.Sleep(30); var a = U.Read(res).Trim(); try { File.Delete(res); } catch { } return a; }
                    // (a helper that is gone answers nothing: said within seconds, not after the whole wait)
                    if (i % 40 == 39 && !Running()) { try { File.Delete(req); } catch { } return "error: the helper is not running any more"; }
                    Thread.Sleep(50);
                }
                try { File.Delete(req); } catch { }
                return "error: the helper did not answer";
            }
            catch (Exception e) { return "error: " + e.Message; }
        }

        // PresentMon: the copy that comes with the Test Lab (App\PresentMon), else one in Tools.
        // Ends the Play overlay's PresentMon capture (Ui\Overlay.cs) and its trace session. Killing PresentMon leaves the
        // session running in Windows with nothing reading it, and a later capture then gets no frames.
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
        static void EndLiveSession()
        {
            var pm = PresentMon(); if (pm == null) return;
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(pm, "--terminate_existing_session --session_name LeonidaTestLabLive") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
                    if (!p.WaitForExit(10000)) try { p.Kill(); } catch { }
            }
            catch (Exception e) { Diagnostics.Log("end the live PresentMon session", e); }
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
            var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Leonida Test Lab.exe"); int me = Process.GetCurrentProcess().Id;
            for (var end = DateTime.Now.AddSeconds(60); DateTime.Now < end; Thread.Sleep(500))
                foreach (var p in Process.GetProcessesByName("Leonida Test Lab"))
                    try { if (p.Id != me && string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(LabProcEnv.CommandLine(p.Id) ?? "", @"\s(--helper|agent|--selftest)\b")) return p.Id; } catch { }
            return 0;
        }

        // ---------------- the elevated side ----------------
        public static int Main(string[] args)
        {
            int windowPid = 0; if (args.Length > 1) int.TryParse(args[1], out windowPid);
            using (var m = new Mutex(true, MutexName, out bool mine))
            {
                if (!mine) return 0;
                var kids = new List<Tuple<LabProc.Child, string>>();   // PresentMon runs and the file that says each is over
                Directory.CreateDirectory(Dir);
                foreach (var f in Directory.GetFiles(Dir)) { try { if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalSeconds > 20) File.Delete(f); } catch { } }
                // The program this helper runs, as it is now. An update puts a new program in its place (the old one is kept as
                // .old-<time>.exe while this runs from it): then this helper ends with the window instead of staying for the next
                // one, so the new version's own helper starts with its first test (and the old program can be deleted).
                var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Leonida Test Lab.exe");
                Func<string> stamp = () => { try { var fi = new FileInfo(exe); return fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; } catch { return ""; } };
                var mine0 = stamp();
                try
                {
                    // (the window held by its process, not its number: a number Windows gives to another program later keeps nothing alive)
                    Process wp = null; Func<bool> alive = () => { try { if (wp == null) wp = Process.GetProcessById(windowPid); return !wp.HasExited; } catch { return false; } };
                    while (windowPid == 0 || alive() || (stamp() == mine0 && (windowPid = NextWindow()) != 0 && (wp = null) == null))
                    {
                        foreach (var k in kids.ToArray())
                        {
                            if (!k.Item1.HasExited) continue;
                            try
                            {
                                int code = k.Item1.ExitCode;
                                if (k.Item2.EndsWith("-presentmon.done", StringComparison.OrdinalIgnoreCase)) Utf8Csv(k.Item2.Substring(0, k.Item2.Length - 5) + ".csv");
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
                            try { File.Delete(req); } catch { }
                            try { var res = Path.ChangeExtension(req, ".res"); File.WriteAllText(res + ".tmp", answer); File.Move(res + ".tmp", res); } catch { }
                        }
                        Thread.Sleep(100);
                    }
                }
                finally
                {
                    foreach (var k in kids) { try { if (!k.Item1.HasExited) k.Item1.Kill(); } catch (Exception e) { Diagnostics.Log("close capture", e); } finally { k.Item1.Dispose(); } }
                    if (activeWpr != null)
                        try { Do("wpr", new[] { "cancel", activeWpr }, kids); }
                        catch (Exception ex) { Diagnostics.Log("close WPR", ex); }
                    U.KillGame();
                }
            }
            return 0;
        }
        // WPR's built-in profiles a test may ask for (wpr -profiles lists them all).
        static string activeWpr;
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
                            Lab.R(l[0] + "-presentmon.done"), Lab.R(l[0] + "-pix.done"), Lab.R(l[0] + "-after-pix.done")
                        };
                        foreach (var child in kids.Where(k => names.Contains(k.Item2)).ToArray())
                            if (!child.Item1.HasExited) child.Item1.Kill();
                        if (activeWpr == l[0] || activeWpr == l[0] + "-after")
                            return Do("wpr", new[] { "cancel", activeWpr }, kids);
                        return "ok";
                    }
                case "live":
                    {
                        // pid: PresentMon on the game for the Play overlay (Ui\Overlay.cs) until it closes or live_stop, into Results\Internal\live-presentmon.csv
                        if (l.Length < 1 || !int.TryParse(l[0], out var pid)) return "error: bad request";
                        var pm = PresentMon(); if (pm == null) return "error: PresentMon is missing (App\\PresentMon)";
                        if (!Signed.By(pm, "Intel")) return "error: PresentMon is not signed by Intel: not run";
                        // (never beside a benchmark's own capture: the second would leave the first with no frames)
                        if (kids.Any(k => !k.Item1.HasExited && k.Item2.EndsWith("-presentmon.done", StringComparison.OrdinalIgnoreCase) && !k.Item2.EndsWith("live-presentmon.done", StringComparison.OrdinalIgnoreCase)))
                            return "error: a benchmark's frame timing is running";
                        Do("live_stop", new string[0], kids);
                        var csv = Lab.R("live-presentmon.csv"); var done = Lab.R("live-presentmon.done");
                        File.Delete(done); File.Delete(csv);
                        // (to its standard output, which goes to a file others may read while it is written: its own
                        // --output_file is opened for it alone until it closes, so it cannot be read live)
                        var child = LabProc.StartTracked(pm, $"--process_id {pid} --output_stdout --terminate_on_proc_exit --no_console_stats --stop_existing_session --session_name LeonidaTestLabLive", Lab.Results, csv, Lab.R("live-presentmon.err"));
                        kids.Add(Tuple.Create(child, done));
                        return "ok";
                    }
                case "live_stop":
                    {
                        var done = Lab.R("live-presentmon.done");
                        EndLiveSession();
                        foreach (var child in kids.Where(k => string.Equals(k.Item2, done, StringComparison.OrdinalIgnoreCase)).ToArray())
                        {
                            try { if (!child.Item1.HasExited) child.Item1.Kill(); } catch (Exception e) { Diagnostics.Log("stop live PresentMon", e); }
                            kids.Remove(child);
                        }
                        return "ok";
                    }
                case "time":
                    {
                        // pid, seconds, run name
                        if (l.Length < 3 || !int.TryParse(l[0], out var pid) || !int.TryParse(l[1], out var secs) || secs < 1 || secs > 600 || !SafeName.IsMatch(l[2])) return "error: bad request";
                        var pm = PresentMon(); if (pm == null) return "error: PresentMon is missing (App\\PresentMon)";
                        if (!Signed.By(pm, "Intel")) return "error: PresentMon is not signed by Intel: not run";
                        var csv = Lab.R(l[2] + "-presentmon.csv"); var done = Lab.R(l[2] + "-presentmon.done");
                        File.Delete(done);
                        File.Delete(csv);
                        // The overlay's live capture (Play's, or a benchmark's own overlay before its timing) is ended first:
                        // it takes the graphics events this one needs (it would then see no frames at all).
                        EndLiveSession();
                        var liveDone = Lab.R("live-presentmon.done");
                        foreach (var k in kids.Where(k => string.Equals(k.Item2, liveDone, StringComparison.OrdinalIgnoreCase)).ToArray()) { try { if (!k.Item1.HasExited) k.Item1.Kill(); } catch { } kids.Remove(k); }
                        // (its CSV through its standard output, into a file others may read while it is written: the overlay over
                        //  the run reads it live; PresentMon's own --output_file is held shut. Made UTF-8 when it ends: Utf8Csv)
                        var child = LabProc.StartTracked(pm, $"--process_id {pid} --output_stdout --timed {secs} --terminate_after_timed --no_console_stats --track_gpu_video --track_frame_type --track_pc_latency" + (Lab.Get("PresentMonHw", "0") == "1" ? " --track_hw_measurements" : "") + (l.Length > 3 && l[3] == "qpc" ? " --qpc_time" : "") + " --stop_existing_session --session_name LeonidaTestLab", Lab.Results, csv, Lab.R(l[2] + "-presentmon.err"));
                        kids.Add(Tuple.Create(child, done));
                        return "ok";
                    }
                case "time_end":
                    {
                        // A capture ended before its time is up (a camera flight ends when its route does): PresentMon's own way,
                        // its trace session stopped, so the PresentMon timing the run ends as it would at the end of --timed (its
                        // file complete, its done file written).
                        var pm = PresentMon(); if (pm == null) return "error: PresentMon is missing (App\\PresentMon)";
                        if (!Signed.By(pm, "Intel")) return "error: PresentMon is not signed by Intel: not run";
                        using (var stopper = LabProc.StartTracked(pm, "--terminate_existing_session --session_name LeonidaTestLab", Lab.Results, Lab.R("presentmon-stop.log"), Lab.R("presentmon-stop.err")))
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
                        var wpr = Path.Combine(Environment.SystemDirectory, "wpr.exe"); if (!File.Exists(wpr)) return "error: wpr.exe is not in " + Environment.SystemDirectory;
                        string Run(string args, int ms)
                        {
                            var psi = new ProcessStartInfo(wpr, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                            using (var p = Process.Start(psi))
                            {
                                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                                if (!p.WaitForExit(ms)) { try { p.Kill(); } catch { } return "timeout"; }
                                return $"exit {p.ExitCode}: {o.Result.Trim()} {e.Result.Trim()}".Trim();
                            }
                        }
                        if (l[0] == "start")
                        {
                            var profiles = (l.Length > 2 ? l[2] : "VirtualAllocation").Split(',').Select(x => x.Trim()).Where(x => WprProfiles.Contains(x)).ToList();
                            if (profiles.Count == 0) return "error: no known profile (" + string.Join(", ", WprProfiles) + ")";
                            // Leave existing Windows trace sessions alone. A conflict is reported by -start.
                            var a = Run(string.Join(" ", profiles.Select(x => "-start " + x)) + " -filemode", 60000);
                            if (!a.StartsWith("exit 0")) return "error: wpr " + a;
                            activeWpr = l[1];
                            return "ok " + string.Join(",", profiles);
                        }
                        if (l[0] == "cancel" && activeWpr == l[1])
                        {
                            var cancelled = Run("-cancel", 60000);
                            if (!cancelled.StartsWith("exit 0")) return "error: wpr " + cancelled;
                            activeWpr = null;
                            return "ok";
                        }
                        if (l[0] == "stop" && activeWpr == l[1])
                        {
                            var etl = Lab.R(l[1] + "-wpr.etl"); try { File.Delete(etl); } catch { }
                            var a = Run($"-stop \"{etl}\"", 600000);
                            if (a.StartsWith("exit 0")) activeWpr = null;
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
                        var name = Path.GetFileNameWithoutExtension(exe);
                        if (!Engine.ProcNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return "error: not a known game exe";
                        try { return NvHeap.Ensure(exe); }
                        catch (Exception ex) { return "error: " + ex.Message; }
                    }
                case "nvprofile-remove":
                    {
                        // exe path: the Play menu's undo (NvHeap.Remove): the program out of a build's profile, nothing run
                        if (l.Length < 1) return "error: bad request";
                        var exe = l[0].Trim();
                        if (!Engine.ProcNames.Contains(Path.GetFileNameWithoutExtension(exe), StringComparer.OrdinalIgnoreCase)) return "error: not a known game exe";
                        try { return NvHeap.Remove(exe); }
                        catch (Exception ex) { return "error: " + ex.Message; }
                    }
                case "pix":
                    {
                        // start, run name, the game's process id, milliseconds
                        if (l.Length < 4 || l[0] != "start" || !SafeName.IsMatch(l[1]) || !int.TryParse(l[2], out var gpid) || !int.TryParse(l[3], out var ms) || ms < 1000 || ms > 600000) return "error: bad request";
                        try { var gp = Process.GetProcessById(gpid); if (!Engine.ProcNames.Contains(gp.ProcessName, StringComparer.OrdinalIgnoreCase)) return "error: that process is not a game"; } catch { return "error: the game is not running"; }
                        var px = Tools.PixTool(); if (px == null) return "error: pixtool.exe was not found (PIX on Windows is not installed)";
                        if (!Signed.By(px, "Microsoft")) return "error: pixtool.exe is not signed by Microsoft: not run";
                        var wpix = Lab.R(l[1] + ".wpix"); var done = Lab.R(l[1] + "-pix.done");
                        // Clear prior output before starting. A file created by PIX before exit is still incomplete.
                        File.Delete(wpix);
                        RunExport.WriteIndex(done, "started");
                        var child = LabProc.StartTracked(px, string.Format(PixArgs, gpid, wpix, ms), Path.GetDirectoryName(px), Lab.R(l[1] + "-pix.log"), Lab.R(l[1] + "-pix.err"));
                        kids.Add(Tuple.Create(child, done));
                        return "ok " + child.Id;
                    }
            }
            if (kind == "pixlist")
            {
                // run name: a graphics capture's event list as a table, with the card's time for every call (PIX needs administrator rights to time them)
                if (l.Length < 1 || !SafeName.IsMatch(l[0])) return "error: bad request";
                var px = Tools.PixTool(); if (px == null) return "error: pixtool.exe was not found (PIX on Windows is not installed)";
                if (!Signed.By(px, "Microsoft")) return "error: pixtool.exe is not signed by Microsoft: not run";
                var wpix = Lab.R(l[0] + "-gpu.wpix"); var csv = Lab.R(l[0] + "-gpu-events.csv"); if (!File.Exists(wpix)) return "error: no capture " + wpix;
                try { File.Delete(csv); } catch { }
                int id = LabProc.Start(px, $"open-capture \"{wpix}\" save-event-list \"{csv}\" --counters=*", Path.GetDirectoryName(px), Lab.R(l[0] + "-gpu-list.log"), Lab.R(l[0] + "-gpu-list.err"));
                try { using (var p = Process.GetProcessById(id)) if (!p.WaitForExit(1200000)) { p.Kill(); return "error: the event list took over 20 minutes"; } } catch { }
                return File.Exists(csv) ? "ok " + new FileInfo(csv).Length : "error: no event list (see " + l[0] + "-gpu-list.log)";
            }
            return "error: unknown request";
        }
        // The command lines, from the makers' own documentation (see the note in research and AGENTS.md):
        // PIX, https://learn.microsoft.com/windows/pix/gpu-captures/pixtool : "attach <targetProcessId>" then
        //   "take-new-timing-capture <filename> --duration=<n>" (milliseconds; the folder must exist).
        const string PixArgs = "attach {0} take-new-timing-capture \"{1}\" --duration={2}";
    }
}
