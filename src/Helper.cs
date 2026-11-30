// The helper (Leonida Test Lab.exe --helper <window pid>): the only part that runs with administrator
// rights. Windows asks once per session, when the first benchmark starts. It does three things, asked
// through small request files in Results\Internal\helper:
//   time  PresentMon (Intel-signed) times a game for N seconds into Results\Internal\<run>-presentmon.csv
//         (Windows lets only an administrator read its frame events)
//   game  starts a build's victory.exe for a Tracy run (Tracy's thread-switch and call-stack samples
//         need the game itself to have administrator rights); every other game start is a normal one
//   kill  ends such a game
//   wpr   starts or stops a Windows Performance Recorder trace (WPR=<profiles> on a test): wpr.exe comes with
//         Windows and needs administrator rights; the trace is Results\Internal\<run>-wpr.etl
//   pix   a PIX timing capture of the running game for the timed seconds (PIX=1): pixtool.exe (signed by Microsoft)
//         attaches to the game; the capture is Results\Internal\<run>.wpix
//   nsys  NVIDIA Nsight Systems (NSYS=1): nsys.exe (signed by NVIDIA; NVIDIA: "run the CLI on Windows as
//         administrator") starts the game in a session (launch), records the timed seconds (start, stop) into
//         Results\Internal\<run>.nsys-rep, and ends the session (shutdown)
// It ends with the window.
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
        const string MutexName = "Local\\LeonidaTestLab.Helper";
        static string Dir => Lab.R("helper");
        static int seq;

        public static bool Running()
        {
            try { using (Mutex.OpenExisting(MutexName, System.Security.AccessControl.MutexRights.Synchronize)) return true; }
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
                while (DateTime.Now < end)
                {
                    if (File.Exists(res)) { Thread.Sleep(30); var a = U.Read(res).Trim(); try { File.Delete(res); } catch { } return a; }
                    Thread.Sleep(50);
                }
                try { File.Delete(req); } catch { }
                return "error: the helper did not answer";
            }
            catch (Exception e) { return "error: " + e.Message; }
        }

        // PresentMon: the copy that comes with the Test Lab (App\PresentMon), else one in Tools.
        public static string PresentMon()
        {
            foreach (var d in new[] { Path.Combine(Lab.AppDir, "PresentMon"), Path.Combine(Lab.Tools, "PresentMon") })
                if (Directory.Exists(d)) { var f = Directory.GetFiles(d, "PresentMon*.exe").FirstOrDefault(); if (f != null) return f; }
            return null;
        }

        // ---------------- the elevated side ----------------
        public static int Main(string[] args)
        {
            int windowPid = 0; if (args.Length > 1) int.TryParse(args[1], out windowPid);
            using (var m = new Mutex(true, MutexName, out bool mine))
            {
                if (!mine) return 0;
                var kids = new List<Tuple<Process, string>>();   // PresentMon runs and the file that says each is over
                Directory.CreateDirectory(Dir);
                foreach (var f in Directory.GetFiles(Dir)) { try { if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalSeconds > 20) File.Delete(f); } catch { } }
                try
                {
                    while (windowPid == 0 || LabProc.Alive(windowPid))
                    {
                        foreach (var k in kids.ToArray()) if (k.Item1.HasExited) { try { File.WriteAllText(k.Item2, "done"); } catch { } kids.Remove(k); }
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
                    foreach (var k in kids) { try { if (!k.Item1.HasExited) k.Item1.Kill(); } catch { } }
                    U.KillGame();
                }
            }
            return 0;
        }
        // WPR's built-in profiles a test may ask for (wpr -profiles lists them all).
        static readonly string[] WprProfiles = { "VirtualAllocation", "ReferenceSet", "ResidentSet", "Pool", "CPU", "GPU", "DiskIO", "FileIO" };
        static readonly Regex SafeName = new Regex(@"^[A-Za-z0-9._-]{1,120}$");
        static string Do(string kind, string[] l, List<Tuple<Process, string>> kids)
        {
            switch (kind)
            {
                case "time":
                    {
                        // pid, seconds, run name
                        if (l.Length < 3 || !int.TryParse(l[0], out var pid) || !int.TryParse(l[1], out var secs) || secs < 1 || secs > 600 || !SafeName.IsMatch(l[2])) return "error: bad request";
                        var pm = PresentMon(); if (pm == null) return "error: PresentMon is missing (App\\PresentMon)";
                        if (!Signed.By(pm, "Intel")) return "error: PresentMon is not signed by Intel: not run";
                        var csv = Lab.R(l[2] + "-presentmon.csv"); var done = Lab.R(l[2] + "-presentmon.done");
                        try { File.Delete(done); File.Delete(csv); } catch { }
                        int id = LabProc.Start(pm, $"--process_id {pid} --output_file \"{csv}\" --timed {secs} --terminate_after_timed --no_console_stats --track_gpu_video --stop_existing_session --session_name LeonidaTestLab", Lab.Results, Lab.R(l[2] + "-presentmon.log"), Lab.R(l[2] + "-presentmon.err"));
                        kids.Add(Tuple.Create(Process.GetProcessById(id), done));
                        return "ok";
                    }
                case "game":
                    {
                        // exe, folder, run name, arguments, then NAME=value settings
                        if (l.Length < 4 || !SafeName.IsMatch(l[2])) return "error: bad request";
                        if (!Engine.IsGameExe(l[0]) || !File.Exists(l[0])) return "error: not a game exe the Test Lab knows";
                        var env = l.Skip(4).Select(x => x.Split(new[] { '=' }, 2)).Where(x => x.Length == 2).Select(x => new KeyValuePair<string, string>(x[0], x[1]));
                        int id = LabProc.Start(l[0], l[3], l[1], Lab.R(l[2] + "-ztrx.log"), Lab.R(l[2] + "-ztrx.err"), LabProc.EnvBlock(env), own: true);
                        return "ok " + id;
                    }
                case "kill":
                    // Only the games named ("<id> <start>" lines from the window's own list, both checked) and those this
                    // helper started: never another game, such as the person's.
                    U.KillGame();
                    foreach (var x in l)
                    {
                        var pr = x.Split(' ');
                        if (pr.Length != 2 || !int.TryParse(pr[0], out var kp) || !long.TryParse(pr[1], out var kt) || kt == 0 || OwnGames.StartTicks(kp) != kt) continue;
                        try { var gp = Process.GetProcessById(kp); if (Engine.ProcNames.Contains(gp.ProcessName, StringComparer.OrdinalIgnoreCase)) gp.Kill(); } catch { }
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
                                if (!p.WaitForExit(ms)) { try { p.Kill(); } catch { } U.Append(Lab.R(l[1] + "-nsys.txt"), $"{DateTime.Now:s} nsys {args}\r\ntimeout: no answer in {ms / 60000} min"); return "timeout"; }
                                return $"exit {p.ExitCode}: {o.Result.Trim()} {e.Result.Trim()}".Trim();
                            }
                        }
                        if (l[0] == "start")
                        {
                            var profiles = (l.Length > 2 ? l[2] : "VirtualAllocation").Split(',').Select(x => x.Trim()).Where(x => WprProfiles.Contains(x)).ToList();
                            if (profiles.Count == 0) return "error: no known profile (" + string.Join(", ", WprProfiles) + ")";
                            Run("-cancel", 60000);
                            var a = Run(string.Join(" ", profiles.Select(x => "-start " + x)) + " -filemode", 60000);
                            return a.StartsWith("exit 0") ? "ok " + string.Join(",", profiles) : "error: wpr " + a;
                        }
                        if (l[0] == "stop")
                        {
                            var etl = Lab.R(l[1] + "-wpr.etl"); try { File.Delete(etl); } catch { }
                            var a = Run($"-stop \"{etl}\"", 600000);
                            if (!(a.StartsWith("exit 0") && File.Exists(etl))) return "error: wpr " + a;
                            // Also as text for reading anywhere: tracerpt (with Windows) writes every event, stacks included.
                            try
                            {
                                var tr = Path.Combine(Environment.SystemDirectory, "tracerpt.exe"); var csv = Lab.R(l[1] + "-wpr.csv");
                                var psi = new ProcessStartInfo(tr, $"\"{etl}\" -o \"{csv}\" -of CSV -y") { UseShellExecute = false, CreateNoWindow = true };
                                using (var p = Process.Start(psi)) { if (!p.WaitForExit(900000)) { try { p.Kill(); } catch { } } }
                            }
                            catch { }
                            return "ok " + new FileInfo(etl).Length;
                        }
                        return "error: start or stop";
                    }
                case "pix":
                    {
                        // start, run name, the game's process id, milliseconds
                        if (l.Length < 4 || l[0] != "start" || !SafeName.IsMatch(l[1]) || !int.TryParse(l[2], out var gpid) || !int.TryParse(l[3], out var ms) || ms < 1000 || ms > 600000) return "error: bad request";
                        try { var gp = Process.GetProcessById(gpid); if (!Engine.ProcNames.Contains(gp.ProcessName, StringComparer.OrdinalIgnoreCase)) return "error: that process is not a game"; } catch { return "error: the game is not running"; }
                        var px = Tools.PixTool(); if (px == null) return "error: pixtool.exe was not found (PIX on Windows is not installed)";
                        if (!Signed.By(px, "Microsoft")) return "error: pixtool.exe is not signed by Microsoft: not run";
                        var wpix = Lab.R(l[1] + ".wpix"); var done = Lab.R(l[1] + "-pix.done");
                        try { File.Delete(wpix); File.Delete(done); } catch { }
                        int id = LabProc.Start(px, string.Format(PixArgs, gpid, wpix, ms), Path.GetDirectoryName(px), Lab.R(l[1] + "-pix.log"), Lab.R(l[1] + "-pix.err"));
                        kids.Add(Tuple.Create(Process.GetProcessById(id), done));
                        return "ok " + id;
                    }
                case "nsys":
                    {
                        // launch, run name, exe, folder, arguments, then NAME=value settings | start|stop|shutdown, run name
                        if (l.Length < 2 || !SafeName.IsMatch(l[1])) return "error: bad request";
                        var ns = Tools.Nsys(); if (ns == null) return "error: nsys.exe was not found (NVIDIA Nsight Systems is not installed)";
                        if (!Signed.By(ns, "NVIDIA")) return "error: nsys.exe is not signed by NVIDIA: not run";
                        var session = "ltl-" + Regex.Replace(l[1], "[^A-Za-z0-9_-]", "_");
                        string Run(string args, int ms)
                        {
                            var psi = new ProcessStartInfo(ns, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Lab.Results };
                            using (var p = Process.Start(psi))
                            {
                                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                                if (!p.WaitForExit(ms)) { try { p.Kill(); } catch { } return "timeout"; }
                                var text = $"exit {p.ExitCode}: {o.Result.Trim()} {e.Result.Trim()}".Trim();
                                U.Append(Lab.R(l[1] + "-nsys.txt"), $"{DateTime.Now:s} nsys {args}\r\n{text}");
                                return text;
                            }
                        }
                        switch (l[0])
                        {
                            case "launch":
                                {
                                    if (l.Length < 5) return "error: bad request";
                                    if (!Engine.IsGameExe(l[2]) || !File.Exists(l[2])) return "error: not a game exe the Test Lab knows";
                                    var env = l.Skip(5).Select(x => x.Split(new[] { '=' }, 2)).Where(x => x.Length == 2).Select(x => new KeyValuePair<string, string>(x[0], x[1]));
                                    try { File.Delete(Lab.R(l[1] + "-nsys.txt")); } catch { }
                                    // (the game gets the run's settings from nsys's own environment: NVIDIA's launch inherits it by default)
                                    int id = LabProc.Start(ns, $"launch --session-new={session} {NsysLaunch} \"{l[2]}\" {l[4]}", l[3], Lab.R(l[1] + "-ztrx.log"), Lab.R(l[1] + "-ztrx.err"), LabProc.EnvBlock(env), own: true);
                                    return "ok " + id;
                                }
                            case "start":
                                {
                                    var rep = Lab.R(l[1] + ".nsys-rep"); try { File.Delete(rep); } catch { }
                                    // ("metrics=0": a run's NSYS_METRICS=0, without the card's metrics: far less to save)
                                    bool metrics = !(l.Length > 2 && l[2] == "metrics=0");
                                    var a = metrics ? Run($"start --session={session} --output=\"{rep}\" --force-overwrite=true {NsysGpuMetrics}", 120000) : "";
                                    if (a.StartsWith("exit 0")) return "ok with the card's metrics";
                                    // (no GPU metrics on this card or driver: the rest is still recorded)
                                    a = Run($"start --session={session} --output=\"{rep}\" --force-overwrite=true", 120000);
                                    return a.StartsWith("exit 0") ? "ok without the card's metrics" : "error: nsys " + a;
                                }
                            case "stop":
                                {
                                    var a = Run($"stop --session={session}", 1200000);
                                    var rep = Lab.R(l[1] + ".nsys-rep");
                                    // (in case nsys adds its own extension to the name it was given)
                                    var other = Directory.GetFiles(Lab.Results, l[1] + ".nsys-rep*").FirstOrDefault(f => f != rep && f.EndsWith(".nsys-rep"));
                                    if (!File.Exists(rep) && other != null) { try { File.Move(other, rep); } catch { } }
                                    // (a report of 0 bytes is one nsys had not finished writing)
                                    if (a == "timeout") return "error: Nsight Systems did not finish saving its report in 20 minutes";
                                    return File.Exists(rep) && new FileInfo(rep).Length > 0 ? "ok " + new FileInfo(rep).Length : "error: no report (nsys " + a + ")";
                                }
                            case "shutdown":
                                return "ok " + Run($"shutdown --session={session} --kill=true", 60000);
                        }
                        return "error: launch, start, stop or shutdown";
                    }
            }
            return "error: unknown request";
        }
        // The command lines, from the makers' own documentation (see the note in research and AGENTS.md):
        // PIX, https://learn.microsoft.com/windows/pix/gpu-captures/pixtool : "attach <targetProcessId>" then
        //   "take-new-timing-capture <filename> --duration=<n>" (milliseconds; the folder must exist).
        const string PixArgs = "attach {0} take-new-timing-capture \"{1}\" --duration={2}";
        // Nsight Systems, https://docs.nvidia.com/nsight-systems/UserGuide/index.html (CLI: launch, start, stop, shutdown):
        //   launch --session-new=<name> --trace=<apis> <application> [arguments]. dx12 and wddm are the Windows traces;
        //   (osrt, OS runtime calls, is Linux only: the Windows nsys refuses it.) --dx12-gpu-workload=individual is its default, so not given.
        const string NsysLaunch = "--trace=dx12,wddm";
        //   start --gpu-metrics-devices=all: the card's metrics (default none); retried without it when nsys refuses it.
        const string NsysGpuMetrics = "--gpu-metrics-devices=all";
    }
}
