// The steps of one test (see Runner.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ltl
{
    public static partial class Runner
    {
        class Launch { public string From = "", Exe = "", Args = "", Dir = ""; public string[] Lines = new string[0]; }

        // Returns the run's facts when a game run happened (its results folder is then written).
        static RunFacts OneTest(Run r)
        {
            bool prepare = r.Has("PREPARE=1");
            if (r.Lines.Any(l => l.StartsWith("ENGINE="))) { r.Done("not run: this kind of test is no longer supported"); return null; }
            // (GET=advanced: the files for advanced frame analysis, asked for in Settings: Microsoft's whole
            // C++ compiler and the Tracy tools. No game is run.)
            if (r.Key("GET") == "advanced")
            {
                Event("started: " + r.Label);
                bool okT = Toolchain.Ensure(s => r.Progress(s, 30), Event, false, true);
                try { r.Progress("Getting the Tracy profiler's tools", 80); Tracy.Ensure(); } catch (Exception e) { okT = false; Event("the Tracy tools could not be got: " + e.Message); }
                r.Done(okT ? "done (the files for advanced frame analysis are in place)" : "not done: the files could not be got (see toolchain-install.txt)"); Event("done: " + r.Label); return null;
            }
            // Timing needs the helper (Windows asks once per session): asked before anything else.
            if (!prepare && !Helper.Ensure()) throw new NeedAdmin();
            Event("started: " + r.Label);
            r.Progress("Getting ready", 1);
            r.Tree = (r.Key("REPO") ?? "").Trim();
            int limit = int.TryParse(r.Key("MAXSECONDS"), out var lm) ? lm : 420;
            var extraArgs = (r.Key("ARGS") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            U.Append(Lab.R("run-notes.csv"), $"{r.Label},\"{CurrentWhy.Replace('"', '\'')}\"");

            // 1. Get the build.
            var fetch = r.Key("FETCH");
            if (!string.IsNullOrEmpty(fetch))
            {
                try { Fetch(fetch, r.Tree, r); Event("downloaded: " + fetch); }
                catch (StopRunner) { throw; }
                catch (Exception e) { r.Done($"not run: download failed ({fetch}): {e.Message}"); Event($"download failed for {r.Label}: {e.Message}"); return null; }
            }
            if (r.Has("AUTO=1"))
            {
                var src = FindSource(r.Tree);
                if (src != null) r.Tree = src;
                else
                {
                    var found = Directory.Exists(r.Tree) ? Directory.GetFiles(r.Tree, "victory.exe", SearchOption.AllDirectories).OrderBy(f => f.Length).FirstOrDefault() : null;
                    if (found != null) { r.Lines.Add("PREBUILT=1"); r.Lines.Add("EXE=" + found); r.Tree = Path.GetDirectoryName(found); }
                }
            }
            CurrentBuild = U.Leaf(Data.TreeOf(r.Tree));
            bool prebuilt = r.Has("PREBUILT=1");
            bool hasSource = File.Exists(Path.Combine(r.Tree, "Cargo.toml"));
            var exeLine = (r.Key("EXE") ?? "").Trim('"');
            if (!hasSource && !(prebuilt && (File.Exists(Path.Combine(r.Tree, @"target\release\victory.exe")) || File.Exists(exeLine)))) { r.Done($"not run: no source (Cargo.toml) or victory.exe found in {r.Tree}"); return null; }
            if (r.Has("TRACY_PATCH=1") && hasSource)
            {
                var log = new List<string>(); bool ok = false;
                try { ok = Tracy.AddMarkers(r.Tree, log); } catch (Exception e) { log.Add("failed: " + e.Message); }
                U.Write(Lab.R(r.Label + "-tracy-patch.txt"), string.Join("\r\n", log) + "\r\n");
                Event(ok ? $"{r.Label}: Tracy timing markers added to its source" : $"{r.Label}: Tracy markers could not be added (this build's code differs too much; see {r.Label}-tracy-patch.txt). It is added without them.");
            }

            // 2. Build it.
            bool tracy = false; var tk = (r.Key("TRACY") ?? "").Trim();
            if (tk != "" && tk != "0")
            {
                if (prebuilt || !Data.TracyCapable(r.Tree)) Event($"{r.Label}: this build has no Tracy markers: run without a Tracy capture");
                else if (!Toolchain.HasFullCpp()) Event($"{r.Label}: a Tracy capture needs the files for advanced frame analysis (Settings > Advanced frame analysis > Download): run without it");
                else tracy = true;
            }
            string tracyTarget = tracy ? Path.Combine(r.Tree, "target-tracy") : r.Key("TARGET") != null ? Path.Combine(r.Tree, Regex.Replace(r.Key("TARGET"), "[^A-Za-z0-9_-]", "")) : null;
            var buildLog = Lab.R(r.Label + "-build.txt");
            // Compiling: only when it is needed (never built, or its source code or features changed since
            // it was built), and only when it is allowed (the cog's "Compile source code when it is new or
            // changed", or COMPILE=1 on the test). Otherwise the game as built is run.
            bool mayCompile = r.Key("COMPILE") != null ? r.Has("COMPILE=1") : Lab.Get("Compile", "0") == "1";
            var features = (r.Key("FEATURES") ?? "").Trim(); if (tracy) features = features == "" ? "tracy" : "tracy," + features;
            var builtExe = Path.Combine(tracyTarget ?? Path.Combine(r.Tree, "target"), @"release\victory.exe"); var builtNote = builtExe + ".features.txt";
            if (prebuilt) U.Write(buildLog, "prebuilt: no build");
            else
            {
                string need = null;
                if (!File.Exists(builtExe)) need = "it was never built";
                else if ((File.Exists(builtNote) ? U.Read(builtNote).Trim() : "") != features && (File.Exists(builtNote) || features != "")) need = "its features changed";
                else
                {
                    try
                    {
                        var built = File.GetLastWriteTimeUtc(builtExe);
                        var files = new[] { "src", "crates", "apps", "xtask" }.Select(d => Path.Combine(r.Tree, d)).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".rs") || f.EndsWith(".toml")))
                            .Concat(new[] { "Cargo.toml", "Cargo.lock", "build.rs", "rust-toolchain.toml" }.Select(f => Path.Combine(r.Tree, f)).Where(File.Exists));
                        var changed = files.FirstOrDefault(f => File.GetLastWriteTimeUtc(f) > built);
                        if (changed != null) need = "its source code changed (" + Path.GetFileName(changed) + ")";
                    }
                    catch { }
                }
                if (need == null) U.Write(buildLog, "not compiled: nothing changed since it was built");
                else if (!mayCompile)
                {
                    if (!File.Exists(builtExe) || tracy)
                    {
                        // (a ready game somewhere in the download: that one is used)
                        var ready = tracy ? null : Directory.GetFiles(r.Tree, "victory.exe", SearchOption.AllDirectories).OrderBy(f => f.Length).FirstOrDefault();
                        if (ready == null) { r.Done("not run: this build is source code and has to be compiled first. Tick \"Compile it from source code\" when adding it (or turn compiling on in Settings), or add a ready victory.exe"); Event($"{r.Label}: not run: {need}, and compiling is off"); return null; }
                        r.Lines.Add("PREBUILT=1"); r.Lines.Add("EXE=" + ready); prebuilt = true; exeLine = ready;
                        U.Write(buildLog, "not compiled: the ready game in its folder is used");
                    }
                    else
                    {
                        Event($"{r.Label}: {need}, and compiling is off: the game as built before is tested (turn on compiling in Settings to test the change)");
                        U.Write(buildLog, "not compiled: " + need + ", but compiling is off; the game as built before is used");
                    }
                }
                else
                {
                    Event($"{r.Label}: compiling ({need})");
                    if (!Toolchain.Ensure(s => r.Progress(s, 3), Event, r.Has("PORTABLE_CPP=1"), tracy, r.Has("MINIMAL_CPP=1"))) { r.Done("not run: Rust could not be installed (see toolchain-install.txt)"); return null; }
                    Toolchain.RustFor(r.Tree);
                    var cargoArgs = "build --release -p victory" + (features != "" ? " --features " + features : "");
                    if (Cargo(cargoArgs, r.Tree, tracyTarget, buildLog, r) != 0) { r.Done("build failed"); Event($"done: {r.Label} (build failed: see its build log)"); return null; }
                    // (so "nothing changed" holds from now: the built game is at least as new as its source)
                    try { if (File.Exists(builtExe)) { File.SetLastWriteTimeUtc(builtExe, DateTime.UtcNow); U.Write(builtNote, features); } } catch { }
                }
            }

            // (BUILD_ONLY=1: a check of the compiler's files; nothing is started.)
            if (r.Has("BUILD_ONLY=1")) { r.Done(File.Exists(builtExe) ? "done (built: " + builtExe + ")" : "not done: no game was built"); Event("done: " + r.Label); return null; }
            // 3. How its launcher starts the game.
            var cacheDir = Path.Combine(Lab.Cache, CurrentBuild); Directory.CreateDirectory(cacheDir);
            if (prepare)
            {
                var exeP = exeLine != "" ? exeLine : Path.Combine(r.Tree, @"target\release\victory.exe");
                var lr = LauncherSetup(r, true, cacheDir);
                if (lr == null) SaveLaunch(r.Tree, new Launch { From = "its own defaults (no launcher found)", Exe = exeP, Dir = Data.TreeOf(Path.GetDirectoryName(exeP)) + "\\" });
                r.Done($"done (added {CurrentBuild}{(lr != null ? ", started as " + lr.From : ", with its own defaults")})");
                Event($"added: {CurrentBuild} (in the BUILD menu)"); Event("done: " + r.Label);
                return null;
            }
            Launch launch = null;
            if (r.Has("LAUNCHER=1") || r.Has("LAUNCHER=capture"))
            {
                launch = LauncherSetup(r, r.Has("LAUNCHER=capture"), cacheDir);
                Event(launch != null ? $"{r.Label}: runs as {launch.From} runs it: {launch.Lines.Length} settings{(launch.Args != "" ? ", arguments " + launch.Args : "")}" : $"{r.Label}: no launcher found, run with the build's own defaults");
            }

            // 4. The game, from a fresh copy of the benchmark save.
            var saveCopies = Path.Combine(Lab.Cache, "Save copy");
            try { if (Directory.Exists(saveCopies)) foreach (var d in Directory.GetDirectories(saveCopies)) Directory.Delete(d, true); } catch { }
            var data = Path.Combine(saveCopies, $"{r.Label}-{DateTime.Now:HHmmss}");
            var bench = Lab.BenchSave;
            if (Directory.Exists(bench)) MainUi.CopyDir(bench, data);
            var saveCheck = Path.Combine(data, @"7952987A\saves\0009000000000001\00000000-0000-0000-0000-00007952987a");
            if (!File.Exists(saveCheck) && !Directory.Exists(saveCheck)) { r.Done("not run: the benchmark save is missing (Benchmark save folder)"); return null; }
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // The launcher's settings, then the test's own; the benchmark's (save, skipped intro, Enter and
            // the pad's A through the start screens) are kept over a launcher's.
            var benchKeys = new[] { "VICTORY_DATA_DIR", "VICTORY_KEYS", "VICTORY_SKIP_BINK", "VICTORY_FRAMETIME_DUMP" };
            env["VICTORY_AUTO_A"] = "150";
            var launcherLines = launch?.Lines ?? new string[0];
            foreach (var l in launcherLines.Where(l => !benchKeys.Contains(l.Split('=')[0])).Concat(r.Lines.Skip(1)))
            {
                if (!Regex.IsMatch(l, @"^VICTORY_\w+=")) continue;
                var kv = l.Split(new[] { '=' }, 2); env[kv[0]] = kv[1];
            }
            env["VICTORY_DATA_DIR"] = data; env["VICTORY_SKIP_BINK"] = "1";
            env["VICTORY_KEYS"] = string.Join(",", Enumerable.Range(2, 74).Select(i => $"{i * 2}:Enter"));
            env["LOCALAPPDATA"] = cacheDir;
            U.Write(Lab.R(r.Label + "-switches.txt"), string.Join("\r\n", r.Lines.Skip(1).Concat(launcherLines.Select(l => l + "   (from its launcher)"))) + "\r\n");

            var exe = tracyTarget != null ? Path.Combine(tracyTarget, @"release\victory.exe") : Path.Combine(r.Tree, @"target\release\victory.exe");
            if (exeLine != "") exe = exeLine;
            var workDir = r.Tree;
            if (launch != null)
            {
                if (launch.Exe != "" && File.Exists(launch.Exe) && !tracy && exeLine == "") exe = launch.Exe;
                if (launch.Dir != "" && Directory.Exists(launch.Dir)) workDir = launch.Dir.TrimEnd('\\');
                extraArgs.AddRange(launch.Args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            }
            if (!File.Exists(exe)) { r.Done($"not run: no victory.exe at {exe}"); return null; }
            var facts = new RunFacts { Label = r.Label, Lines = r.Lines.ToArray(), Tree = r.Tree, Exe = exe, Started = r.Start, ExternalAt = "0", Background = "",
                LaunchFrom = launch?.From, LaunchArgs = launch?.Args, LaunchLines = launcherLines };
            if (Helper.PresentMon() == null) GetPresentMon(r);
            TracyTools tt = null;
            if (tracy) { try { r.Progress("Getting the Tracy profiler's tools", 9); tt = Tracy.Ensure(); } catch (Exception e) { Event($"{r.Label}: the Tracy tools could not be got: {e.Message}"); tracy = false; } }
            RemoveInputStubs();
            if (!r.Has("GUARD=0")) PlaceInputStub(exe);
            try { Toolchain.PlaceVcRuntime(exe, StubList); } catch (Exception e) { Event($"{r.Label}: the Visual C++ runtime could not be put beside the game: {e.Message}"); }
            U.KillGame();
            r.Progress("Starting the game", 10);
            var prevFront = ZWin.GetForegroundWindow();
            var gameArgs = $"run \"{Path.Combine(Lab.GameDir, "game_scarlett_master.exe")}\" --execute {string.Join(" ", extraArgs)}".Trim();
            int pid;
            if (tracy)
            {
                // With administrator rights (the helper): Tracy's thread-switch and call-stack samples need it.
                var a = Helper.Request("game", new[] { exe, workDir, r.Label, gameArgs }.Concat(env.Select(kv => kv.Key + "=" + kv.Value)), 15000);
                if (!a.StartsWith("ok ") || !int.TryParse(a.Substring(3), out pid)) { r.Done($"not run: the game did not start ({a})"); return null; }
            }
            else
            {
                try { pid = LabProc.Start(exe, gameArgs, workDir, Lab.R(r.Label + "-ztrx.log"), Lab.R(r.Label + "-ztrx.err"), LabProc.EnvBlock(env)); }
                catch (Exception e) { r.Done($"not run: the game did not start ({exe}): {e.Message}"); return null; }
            }
            var tracyFile = Lab.R(r.Label + ".tracy"); int tracyPid = 0;
            if (tracy)
            {
                try { File.Delete(tracyFile); } catch { }
                Event($"{r.Label}: Tracy capture of the whole run");
                tracyPid = LabProc.Start(tt.Capture, $"-o \"{tracyFile}\" -f -m 20", Lab.Results, Lab.R(r.Label + "-tracy-capture.txt"), Lab.R(r.Label + "-tracy-capture.err"));
                lock (tools) tools.Add(tracyPid);
            }

            // 5. Find the deck, time 30 s, take pictures.
            bool byDeck = true; int extAt = 240;
            // (TIMED=: how many seconds are timed; 30 unless the test says otherwise)
            int timedSecs = int.TryParse(r.Key("TIMED"), out var tsec) ? Math.Max(10, Math.Min(180, tsec)) : 30; limit += Math.Max(0, timedSecs - 30);
            var ext = r.Key("EXTERNAL"); if (int.TryParse(ext, out var fixedAt)) { byDeck = false; extAt = fixedAt; }
            bool deckOk = Data.DeckOk();
            var started = DateTime.Now; var shots = new HashSet<int>(); string why = $"stopped after {limit} s";
            double? deckSeen = null; int timedFrom = -1; bool touched = false, focusBack = false; double timingStart = 0;
            Thread tele = null; int smiPid = 0; Dictionary<int, double> cpuA = null; long skip0 = Interlocked.Read(ref skipAsked);
            var doneFile = Lab.R(r.Label + "-presentmon.done"); double[] ms = null;
            while (true)
            {
                Sleep(1000);
                double secs = (DateTime.Now - started).TotalSeconds;
                if (!LabProc.Alive(pid)) { why = Interlocked.Read(ref skipAsked) != skip0 ? "skipped" : $"the game closed by itself after {(int)secs} s"; break; }
                if (timedFrom < 0) r.Progress(deckSeen != null ? "On the deck: timing starts in a moment" : "Loading (about 2 min)", 10 + 75 * Math.Min(1, secs / 150));
                else r.Progress($"Timing: {(int)Math.Min(timedSecs, secs - timingStart)} of {timedSecs} s", 86 + 12 * Math.Min(1, (secs - timingStart) / timedSecs));
                var gw = ZWin.Largest((uint)pid);
                // The window that was in front before the game opened gets the focus back (once).
                if (!focusBack && gw != IntPtr.Zero) { focusBack = true; if (prevFront != IntPtr.Zero && ZWin.IsWindow(prevFront)) ZWin.GiveFocus(prevFront); }
                int every = byDeck && timedFrom < 0 ? 5 : 15;
                int tick = (int)(Math.Floor(secs / every) * every);
                if (tick >= 10 && shots.Add(tick))
                {
                    var sp = Lab.R($"{r.Label}-shot-t{tick:D4}.jpg"); SaveShot(pid, sp);
                    if (File.Exists(sp) && deckOk)
                    {
                        // While timed: still a view of the idle game? If not, the player was moved.
                        try
                        {
                            if (byDeck && timedFrom >= 0 && deckSeen != null && !touched && !LabDeck.InScene(sp, 0.04)) { touched = true; Event($"{r.Label}: the game left the benchmark's spot at {(int)secs} s (the player was moved): this run will be done again"); }
                            if (byDeck && deckSeen == null && timedFrom < 0 && LabDeck.IsDeck(sp, 0.04)) { deckSeen = secs; Event($"{r.Label}: on the deck at {(int)secs} s; timing in 5 s"); }
                        }
                        catch { }
                    }
                }
                if (timedFrom < 0 && (secs >= extAt || (deckSeen != null && secs >= deckSeen + 5)))
                {
                    if (byDeck) SaveShot(pid, Lab.R(r.Label + "-deck.jpg"));
                    try { File.Delete(doneFile); } catch { }
                    var a = Helper.Request("time", new[] { pid.ToString(), timedSecs.ToString(), r.Label }, 15000);
                    if (!a.StartsWith("ok")) { why = "not timed: " + a; Event($"{r.Label}: {why}"); break; }
                    secs = (DateTime.Now - started).TotalSeconds; timedFrom = (int)secs; timingStart = secs; facts.ExternalAt = timedFrom.ToString();
                    cpuA = CpuTimes();
                    tele = PcCounters.Start(pid, timedSecs, Lab.R(r.Label + "-telemetry.csv"), () => stop);
                    var smi = Path.Combine(Environment.GetEnvironmentVariable("windir"), @"System32\nvidia-smi.exe");
                    if (File.Exists(smi))
                    {
                        try { smiPid = LabProc.Start(smi, "--query-gpu=timestamp,power.draw,power.limit,temperature.gpu,clocks.gr,clocks.mem,utilization.gpu,utilization.memory,memory.used,memory.total,fan.speed,pstate --format=csv,nounits -lms 1000", Lab.Results, Lab.R(r.Label + "-nvidia.csv"), Lab.R(r.Label + "-nvidia.err")); lock (tools) tools.Add(smiPid); } catch { }
                    }
                }
                if (timedFrom >= 0 && (File.Exists(doneFile) || secs > timingStart + timedSecs + 30))
                {
                    try { if (smiPid != 0) Process.GetProcessById(smiPid).Kill(); } catch { }
                    tele?.Join(8000);
                    facts.Background = Background(cpuA, timedSecs);
                    var endShot = Lab.R(r.Label + "-shot-end.jpg"); SaveShot(pid, endShot);
                    try { if (byDeck && deckSeen != null && deckOk && !touched && File.Exists(endShot) && !LabDeck.InScene(endShot, 0.04)) { touched = true; Event($"{r.Label}: the game was not at the benchmark's spot when the timing ended (the player was moved): this run will be done again"); } } catch { }
                    why = byDeck ? (deckSeen != null ? $"external: timed by PresentMon for {timedSecs} s from the deck ({timedFrom} s)" : $"external: timed by PresentMon from {timedFrom} s (the deck was not recognised)") : $"external: timed by PresentMon from {timedFrom} s";
                    if (tracy) why += "; Tracy profile (not on the leaderboard)";
                    var t = PmTable.Load(Lab.R(r.Label + "-presentmon.csv"));
                    ms = t == null ? new double[0] : Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).Where(v => v > 0).OrderBy(v => v).ToArray();
                    if (touched)
                    {
                        int redo = int.TryParse(r.Key("REDO"), out var rd) ? rd : 0;
                        if (redo < 2) Data.Enqueue($"a-redo-{r.Label}.txt", r.Lines.Where(l => !Regex.IsMatch(l, "^(REDO|FETCH)=") && l != "LAUNCHER=capture").Concat(new[] { "REDO=" + (redo + 1) }));
                        why = "not counted: the player was moved during the timing" + (redo < 2 ? ", run again" : ""); ms = null;
                    }
                    else if (ms.Length == 0) why = "not timed: PresentMon recorded no frames (see " + r.Label + "-presentmon.err)";
                    break;
                }
                if (secs >= limit) { SaveShot(pid, Lab.R(r.Label + "-shot-end.jpg")); break; }
            }
            U.KillGame();
            try { if (smiPid != 0) Process.GetProcessById(smiPid).Kill(); } catch { }

            // 6. Results.
            if (tracyPid != 0) SaveTracy(r, tracyPid, tracyFile, tt, timedFrom >= 0 ? new[] { timingStart, timingStart + timedSecs } : null);
            if (ms != null && ms.Length > 0)
            {
                double med = ms[ms.Length / 2];
                U.Append(Lab.R("summary.csv"), $"{r.Label},{DateTime.Now:HH:mm},0,{U.F(Math.Round(1000 / med, 1), "0.#")},{U.F(Math.Round(med, 1), "0.#")},{U.F(Math.Round(ms[ms.Length - 1], 1), "0.#")},,,,,,{why.Replace(',', ';')}");
            }
            // The loading pictures of a timed run go (the deck, the timed ones and the end are kept).
            if (timedFrom >= 0 && File.Exists(Lab.R(r.Label + "-deck.jpg")))
                foreach (var t in shots.Where(t => t < timedFrom)) { try { File.Delete(Lab.R($"{r.Label}-shot-t{t:D4}.jpg")); } catch { } }
            facts.Result = $"done ({why}, {DateTime.Now - r.Start:mm\\:ss} in all)";
            Event($"done: {r.Label} ({why})");
            return facts;
        }

        // ---------------- building ----------------
        static int Cargo(string args, string tree, string targetDir, string log, Run r)
        {
            if (!File.Exists(Toolchain.Cargo)) { U.Write(log, "cargo not found"); return 1; }
            var psi = new ProcessStartInfo(Toolchain.Cargo, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = tree };
            if (targetDir != null) psi.EnvironmentVariables["CARGO_TARGET_DIR"] = targetDir;
            var sb = new StringBuilder(); string last = "";
            using (var p = Process.Start(psi))
            {
                lock (tools) tools.Add(p.Id);
                int partsDone = 0;
                DataReceivedEventHandler h = (s, e) => { if (e.Data == null) return; lock (sb) { sb.AppendLine(e.Data); last = e.Data.Trim(); if (last.StartsWith("Compiling ")) partsDone++; } };
                p.OutputDataReceived += h; p.ErrorDataReceived += h; p.BeginOutputReadLine(); p.BeginErrorReadLine();
                var t0 = DateTime.Now;
                try
                {
                    // How far it is: the parts compiled so far against the last full build of this folder
                    // (Results\Internal\build-times.txt: folder, seconds, parts).
                    var key = (targetDir ?? tree).ToLowerInvariant(); double lastSecs = 0; int lastParts = 0;
                    foreach (var bl in U.Lines(Lab.R("build-times.txt"))) { var bp = bl.Split('\t'); if (bp.Length == 3 && bp[0] == key) { double.TryParse(bp[1], System.Globalization.NumberStyles.Float, U.Inv, out lastSecs); int.TryParse(bp[2], out lastParts); } }
                    // (never built here: another build's last full build is the guide; they are close to the same size)
                    if (lastParts == 0) foreach (var bl in U.Lines(Lab.R("build-times.txt"))) { var bp = bl.Split('\t'); int op; double os; if (bp.Length == 3 && int.TryParse(bp[2], out op) && op > lastParts && double.TryParse(bp[1], System.Globalization.NumberStyles.Float, U.Inv, out os)) { lastParts = op; lastSecs = os; } }
                    bool first = !File.Exists(Path.Combine(targetDir ?? Path.Combine(tree, "target"), @"release\victory.exe"));
                    while (!p.WaitForExit(1000))
                    {
                        string l; int parts; lock (sb) { l = last; parts = partsDone; }
                        double el = (DateTime.Now - t0).TotalSeconds; string what = l != "" ? Regex.Replace(l, @"\s*\(.*$", "") : "";
                        string msg; double pct = 4;
                        if (parts > 20 && lastParts >= parts) { double f = (double)parts / lastParts, left = Math.Max(0, lastSecs * (1 - f)); msg = $"Building: part {parts} of about {lastParts}, {(left >= 90 ? "about " + Math.Round(left / 60) + " min left" : "under 2 min left")}"; pct = 4 + 5 * f; }
                        else if (first && (parts > 20 || el > 20)) msg = $"First build: {parts} parts done (a few minutes, once)";
                        else if (parts > 20) msg = $"Building: {parts} parts done";
                        else msg = "Building" + (what != "" ? ": " + what : "");
                        r.Progress(msg, pct);
                    }
                    int done; lock (sb) done = partsDone;
                    if (p.ExitCode == 0 && done > 20)
                    {
                        var keep = U.Lines(Lab.R("build-times.txt")).Where(x => !x.StartsWith(key + "\t")).ToList(); keep.Add($"{key}\t{(DateTime.Now - t0).TotalSeconds.ToString("0", U.Inv)}\t{done}");
                        try { U.Write(Lab.R("build-times.txt"), string.Join("\r\n", keep) + "\r\n"); } catch { }
                    }
                }
                catch (StopRunner) { try { p.Kill(); } catch { } throw; }
                p.WaitForExit();
                lock (sb) U.Write(log, sb.ToString());
                return p.ExitCode;
            }
        }

        // FETCH=<link>: a GitHub repo page, a branch (/tree/<branch>), a release page, or a direct link to
        // a .zip or a victory.exe, downloaded into the build's folder. Its target folder is kept.
        static void Fetch(string url, string dest, Run r)
        {
            r.Progress("Downloading the build", 1);
            string u = url.Trim().Trim('"'), get = u, commit = "";
            var m = Regex.Match(u, @"^https?://github\.com/([^/]+)/([^/#?]+?)(?:\.git)?/releases/(?:tag/([^/#?]+)|(latest))/?$");
            var m2 = Regex.Match(u, @"^https?://github\.com/([^/]+)/([^/#?]+?)(?:\.git)?(?:/tree/(.+?))?/?$");
            if (m.Success)
            {
                string o = m.Groups[1].Value, rp = m.Groups[2].Value;
                var rel = Json.Parse(Net.Get(m.Groups[4].Success ? $"https://api.github.com/repos/{o}/{rp}/releases/latest" : $"https://api.github.com/repos/{o}/{rp}/releases/tags/{m.Groups[3].Value}"));
                var asset = Json.L(rel, "assets").FirstOrDefault(a => (Json.S(a, "name") ?? "").EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
                get = asset != null ? Json.S(asset, "browser_download_url") : Json.S(rel, "zipball_url");
            }
            else if (m2.Success)
            {
                string o = m2.Groups[1].Value, rp = m2.Groups[2].Value, br = m2.Groups[3].Value;
                try
                {
                    var cm = Json.Parse(Net.Get($"https://api.github.com/repos/{o}/{rp}/commits/{(br != "" ? br : "HEAD")}"));
                    var sha = Json.S(cm, "sha"); var c2 = Json.At(cm, "commit");
                    if (!string.IsNullOrEmpty(sha)) { commit = $"{sha} ({Json.S(Json.At(c2, "committer"), "date")}) {(Json.S(c2, "message") ?? "").Split('\n')[0].Trim()}"; get = $"https://codeload.github.com/{o}/{rp}/zip/{sha}"; }
                }
                catch { }
                if (commit == "") get = br != "" ? $"https://codeload.github.com/{o}/{rp}/zip/refs/heads/{br}" : $"https://github.com/{o}/{rp}/archive/HEAD.zip";
            }
            var tmp = Path.Combine(Lab.Tools, "Downloads", "build-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);
            var file = Path.Combine(tmp, "download.bin"); Net.Download(get, file);
            Check();
            string keep = null;
            if (Directory.Exists(Path.Combine(dest, "target"))) { keep = Path.Combine(tmp, "target-kept"); Directory.Move(Path.Combine(dest, "target"), keep); }
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            Directory.CreateDirectory(dest);
            byte[] head = new byte[2]; using (var fs = File.OpenRead(file)) fs.Read(head, 0, 2);
            if (head[0] == 0x4D && head[1] == 0x5A) File.Move(file, Path.Combine(dest, "victory.exe"));
            else
            {
                r.Progress("Unpacking the build", 2);
                var x = Path.Combine(tmp, "x"); ZipFile.ExtractToDirectory(file, x);
                var root = x; var dirs = Directory.GetDirectories(root);
                if (dirs.Length == 1 && Directory.GetFiles(root).Length == 0) root = dirs[0];
                foreach (var d in Directory.GetDirectories(root)) Directory.Move(d, Path.Combine(dest, Path.GetFileName(d)));
                foreach (var f in Directory.GetFiles(root)) File.Move(f, Path.Combine(dest, Path.GetFileName(f)));
            }
            if (keep != null) Directory.Move(keep, Path.Combine(dest, "target"));
            try { Directory.Delete(tmp, true); } catch { }
            U.Write(Path.Combine(dest, "downloaded-from.txt"), $"link: {u}\r\ncommit: {commit}\r\ndownloaded: {DateTime.Now:s}\r\n");
        }

        // The source's workspace: the folder itself, or the first folder below (two levels) with one.
        static string FindSource(string tree)
        {
            if (File.Exists(Path.Combine(tree, "Cargo.toml"))) return tree;
            if (!Directory.Exists(tree)) return null;
            var c = new List<string>();
            foreach (var d1 in Directory.GetDirectories(tree)) { c.Add(d1); try { c.AddRange(Directory.GetDirectories(d1)); } catch { } }
            return c.Where(d => !d.Contains("\\target") && File.Exists(Path.Combine(d, "Cargo.toml")) && U.Read(Path.Combine(d, "Cargo.toml")).Contains("[workspace]")).OrderBy(d => d.Length).FirstOrDefault();
        }

        static void GetPresentMon(Run r)
        {
            try
            {
                r.Progress("Getting PresentMon (Intel's frame timer, one time)", 8);
                var d = Path.Combine(Lab.Tools, "PresentMon"); Directory.CreateDirectory(d); var f = Path.Combine(d, "PresentMon-2.6.0-x64.exe");
                Net.Download("https://github.com/GameTechDev/PresentMon/releases/download/v2.6.0/PresentMon-2.6.0-x64.exe", f);
                if (!Signed.By(f, "Intel")) { File.Delete(f); Event("PresentMon: the download was not signed by Intel: not kept"); }
            }
            catch (StopRunner) { throw; }
            catch (Exception e) { Event("PresentMon could not be downloaded: " + e.Message); }
        }

        // ---------------- the build's launcher ----------------
        static string LaunchFile(string tree) => Path.Combine(Lab.R("launchers"), Regex.Replace(tree, @"[:\\/ ]+", "_") + ".txt");
        static void SaveLaunch(string tree, Launch l)
        {
            Directory.CreateDirectory(Lab.R("launchers"));
            U.Write(LaunchFile(tree), string.Join("\r\n", new[] { l.From, l.Exe, l.Args, l.Dir }.Concat(l.Lines)) + "\r\n");
        }
        static string PickLauncher(string tree)
        {
            if (!Directory.Exists(tree)) return null;
            var readme = Directory.GetFiles(tree, "README*").FirstOrDefault();
            if (readme != null)
                foreach (Match m in Regex.Matches(U.Read(readme), @"(?i)[\w./\\-]*?([\w-]+\.(?:cmd|bat|ps1))"))
                {
                    var rel = m.Value.TrimStart('.', '\\', '/').Replace('/', '\\');
                    foreach (var c in new[] { Path.Combine(tree, rel), Path.Combine(tree, m.Groups[1].Value) })
                        if (File.Exists(c) && !Regex.IsMatch(Path.GetFileName(c), "(?i)build|install|setup|bench|test")) return c;
                }
            var top = Directory.GetFiles(tree).Where(f => Regex.IsMatch(f, @"(?i)\.(cmd|bat)$") && Regex.IsMatch(Path.GetFileName(f), "(?i)play|launch|run|start")).FirstOrDefault();
            if (top != null) return top;
            var sc = Path.Combine(tree, "scripts");
            return Directory.Exists(sc) ? Directory.GetFiles(sc, "play*.ps1").OrderBy(f => Path.GetFileName(f).Length).FirstOrDefault() : null;
        }
        static string[] LauncherFromText(string f)
        {
            var set = new Dictionary<string, string>(); var order = new List<string>();
            Action<string, string> put = (k, v) => { k = k.ToUpperInvariant(); if (!set.ContainsKey(k)) order.Add(k); set[k] = v; };
            foreach (var l in U.Lines(f))
            {
                if (Regex.IsMatch(l, @"^\s*(rem|::|#)")) continue;
                var m = Regex.Match(l, "(?i)\\bset\\s+\"?(VICTORY_[A-Z0-9_]+)=([^\"\\r\\n]*)\"?");
                if (m.Success) { put(m.Groups[1].Value, m.Groups[2].Value.Trim()); continue; }
                m = Regex.Match(l, "(?i)\\$env:(VICTORY_[A-Z0-9_]+)\\s*=\\s*[\"']?([^\"'\\r\\n]*)");
                if (m.Success) { put(m.Groups[1].Value, m.Groups[2].Value.Trim()); continue; }
                foreach (Match x in Regex.Matches(l, "(?i)\\b(VICTORY_[A-Z0-9_]+)\\s*=\\s*['\"]([^'\"]*)['\"]")) put(x.Groups[1].Value, x.Groups[2].Value);
            }
            var dir = Path.GetDirectoryName(f).TrimEnd('\\') + "\\";
            return order.Where(k => k != "VICTORY_GAME_DIR").Select(k => k + "=" + Environment.ExpandEnvironmentVariables(set[k].Replace("%~dp0", dir))).ToArray();
        }
        // A .ps1 launcher's parameters that take the game's path or folder (from its param(...) block).
        static string Ps1Args(string f)
        {
            var s = U.Read(f); int i = s.IndexOf("param(", StringComparison.OrdinalIgnoreCase); if (i < 0) return "";
            int depth = 0, j = i + 5; for (; j < s.Length; j++) { if (s[j] == '(') depth++; else if (s[j] == ')' && --depth == 0) break; }
            var block = s.Substring(i, Math.Min(s.Length, j + 1) - i); var a = new List<string>();
            var game = Path.Combine(Lab.GameDir, "game_scarlett_master.exe");
            foreach (Match m in Regex.Matches(block, @"\$(\w+)"))
            {
                var n = m.Groups[1].Value; if (a.Contains("-" + n)) continue;
                if (Regex.IsMatch(n, "^(Exe|Game|GameExe|GamePath|Title)$", RegexOptions.IgnoreCase)) { a.Add("-" + n); a.Add($"\"{game}\""); }
                else if (Regex.IsMatch(n, "^(GameDir|Dump|DumpDir)$", RegexOptions.IgnoreCase)) { a.Add("-" + n); a.Add($"\"{Lab.GameDir}\""); }
            }
            return string.Join(" ", a);
        }
        // The build's own launcher is started once for real; when it has started victory.exe, that
        // process's settings, exe, extra arguments and folder are read and the game is closed. Kept in
        // Results\Internal\launchers for the build's next runs. If that fails, its text is read instead.
        static Launch LauncherSetup(Run r, bool fresh, string cacheDir)
        {
            var cache = LaunchFile(r.Tree);
            if (!fresh && File.Exists(cache)) { var c = U.Lines(cache); if (c.Length >= 4) return new Launch { From = c[0], Exe = c[1], Args = c[2], Dir = c[3], Lines = c.Skip(4).ToArray() }; }
            var f = PickLauncher(r.Tree); if (f == null) return null;
            Launch res = null; int lid = 0;
            try
            {
                r.Progress($"Reading how its launcher ({Path.GetFileName(f)}) starts the game", 6);
                U.KillGame();
                var env = LabProc.EnvBlock(new Dictionary<string, string> { ["VICTORY_GAME_DIR"] = Lab.GameDir, ["LOCALAPPDATA"] = cacheDir });
                var win = Environment.GetEnvironmentVariable("windir"); var dir = Path.GetDirectoryName(f);
                // (A launcher written as a PowerShell script is not run: the Test Lab starts no PowerShell. Its text is read instead.)
                if (f.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException("a .ps1 launcher is read, not run");
                if (false) lid = LabProc.Start(Path.Combine(win, @"System32\WindowsPowerShell\v1.0\powershell.exe"), $"-NoProfile -ExecutionPolicy Bypass -File \"{f}\" {Ps1Args(f)}", dir, Lab.R("launcher-run.log"), Lab.R("launcher-run.err"), env);
                else lid = LabProc.Start(Path.Combine(win, @"System32\cmd.exe"), $"/c \"\"{f}\"\"", dir, Lab.R("launcher-run.log"), Lab.R("launcher-run.err"), env);
                Process g = null; var t0 = DateTime.Now;
                while ((DateTime.Now - t0).TotalSeconds < 180 && g == null)
                {
                    Sleep(500);
                    g = Process.GetProcessesByName("victory").FirstOrDefault();
                    if (g == null && !LabProc.Alive(lid)) break;
                }
                if (g != null)
                {
                    Sleep(800);
                    var envs = LabProcEnv.Get(g.Id); var cl = LabProcEnv.CommandLine(g.Id).Split('\n');
                    var mm = Regex.Match(cl[0], "(?i)game_scarlett_master\\.exe\"?\\s*(.*)$");
                    var rest = mm.Success ? Regex.Replace(Regex.Replace(mm.Groups[1].Value, @"(?i)--console\s+\S+", ""), "(?i)--execute", "").Trim() : "";
                    if (envs != null)
                        res = new Launch { From = Path.GetFileName(f) + " (as it ran)", Exe = cl.Length > 1 ? cl[1].Trim() : "", Args = rest, Dir = envs[0],
                            Lines = envs.Skip(1).Where(x => Regex.IsMatch(x, "^VICTORY_[A-Za-z0-9_]+=") && !Regex.IsMatch(x, "^VICTORY_(GAME_DIR|DATA_DIR)=")).ToArray() };
                }
            }
            catch (StopRunner) { throw; }
            catch (NotSupportedException) { }
            catch (Exception e) { Event($"{r.Label}: reading the launcher failed: {e.Message}"); }
            finally
            {
                U.KillGame();
                if (lid != 0 && LabProc.Alive(lid)) U.Run("taskkill.exe", $"/T /F /PID {lid}", null, 10000);
                Thread.Sleep(1500);
            }
            if (res == null) res = new Launch { From = Path.GetFileName(f) + " (its text)", Lines = LauncherFromText(f) };
            SaveLaunch(r.Tree, res);
            return res;
        }

        // ---------------- during the run ----------------
        // No gamepad reaches the game: a stand-in xinput1_4.dll (every pad reads as unplugged) beside the
        // game's exe for the run only.
        static void PlaceInputStub(string exe)
        {
            var src = Path.Combine(Lab.AppDir, "xinput1_4.dll"); var dst = Path.Combine(Path.GetDirectoryName(exe), "xinput1_4.dll");
            if (!File.Exists(src)) return;
            // (One left from an earlier run is ours too: listed, so it is taken away after this run.)
            if (File.Exists(dst)) { if (new FileInfo(dst).Length == new FileInfo(src).Length) U.Append(StubList, dst); return; }
            File.Copy(src, dst); U.Append(StubList, dst);
        }
        // A picture of the game: its window's own content (App\Capture\capture-window.exe, right even when
        // other windows cover it); if that can't be had, PrintWindow, and last the screen where it is.
        static void SaveShot(int pid, string path)
        {
            try
            {
                var h = ZWin.Largest((uint)pid);
                var tool = Path.Combine(Lab.AppDir, @"Capture\capture-window.exe");
                if (h != IntPtr.Zero && File.Exists(tool))
                {
                    var bmpFile = path + ".capture.bmp";
                    using (var cp = Process.Start(new ProcessStartInfo(tool, $"{h.ToInt64()} \"{bmpFile}\"") { UseShellExecute = false, CreateNoWindow = true }))
                    {
                        if (cp.WaitForExit(6000) && cp.ExitCode == 0 && File.Exists(bmpFile))
                        {
                            using (var img = Image.FromFile(bmpFile)) img.Save(path, ImageFormat.Jpeg);
                            File.Delete(bmpFile); return;
                        }
                        try { if (!cp.HasExited) cp.Kill(); } catch { }
                    }
                    try { File.Delete(bmpFile); } catch { }
                }
                var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                if (h != IntPtr.Zero && ZWin.GetWindowRect(h, out var rc) && rc.R - rc.L > 320) b = new Rectangle(rc.L, rc.T, rc.R - rc.L, rc.B - rc.T);
                using (var bmp = new Bitmap(b.Width, b.Height)) using (var g = Graphics.FromImage(bmp))
                {
                    bool printed = false;
                    if (h != IntPtr.Zero)
                    {
                        var hdc = g.GetHdc(); try { printed = ZWin.PrintWindow(h, hdc, 2); } finally { g.ReleaseHdc(hdc); }
                        if (printed)
                        {
                            int dark = 0, n = 0;
                            for (int y = (int)(b.Height * 0.2); y < b.Height; y += Math.Max(1, b.Height / 12)) for (int x = 0; x < b.Width; x += Math.Max(1, b.Width / 16)) { var c = bmp.GetPixel(x, y); n++; if (c.R + c.G + c.B < 15) dark++; }
                            if (n > 0 && (double)dark / n > 0.95) printed = false;
                        }
                    }
                    if (!printed) g.CopyFromScreen(b.Location, Point.Empty, b.Size);
                    bmp.Save(path, ImageFormat.Jpeg);
                }
            }
            catch (Exception e) { Err($"screenshot {Path.GetFileName(path)}: {e.Message}"); }
        }
        static Dictionary<int, double> CpuTimes()
        {
            var d = new Dictionary<int, double>();
            foreach (var p in Process.GetProcesses()) { try { d[p.Id] = p.TotalProcessorTime.TotalSeconds; } catch { } }
            return d;
        }
        // Other programs that used the CPU during the timing (they lower the numbers).
        static string Background(Dictionary<int, double> a, int secs)
        {
            if (a == null) return "";
            try
            {
                var used = new Dictionary<string, double>(); int me = Process.GetCurrentProcess().Id;
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (!a.TryGetValue(p.Id, out var before) || p.Id == me || Regex.IsMatch(p.ProcessName, "^(victory|PresentMon.*|nvidia-smi|Idle|System|tracy-capture)$")) continue;
                        used.TryGetValue(p.ProcessName, out var s); used[p.ProcessName] = s + p.TotalProcessorTime.TotalSeconds - before;
                    }
                    catch { }
                }
                return string.Join("\r\n", used.OrderByDescending(k => k.Value).Take(5).Where(k => k.Value >= 0.6).Select(k => $"- {k.Key}: {Math.Round(100 * k.Value / secs / Environment.ProcessorCount, 1).ToString(U.Inv)}% of the CPU"));
            }
            catch { return ""; }
        }
        // The game is closed: tracy-capture saves what it recorded, then the capture is summed up.
        static void SaveTracy(Run r, int tracyPid, string file, TracyTools tt, double[] window)
        {
            var tw = DateTime.Now;
            while (LabProc.Alive(tracyPid))
            {
                double w = (DateTime.Now - tw).TotalSeconds;
                r.Progress($"Saving the Tracy capture ({(int)w} s)", 99);
                if (w > 900) { try { Process.GetProcessById(tracyPid).Kill(); } catch { } Event($"{r.Label}: the Tracy capture was not saved within 15 min (stopped)"); break; }
                // Never connected (the game's Tracy client did not start): nothing to save.
                if (w > 15 && !U.Read(Lab.R(r.Label + "-tracy-capture.txt")).Contains("Timer resolution") && !(File.Exists(file) && new FileInfo(file).Length > 0))
                {
                    bool linked = false; try { linked = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections().Any(c => c.RemoteEndPoint.Port == 8086 && c.State == System.Net.NetworkInformation.TcpState.Established); } catch { }
                    if (!linked) { try { Process.GetProcessById(tracyPid).Kill(); } catch { } Event($"{r.Label}: Tracy never connected to the game (no capture)"); break; }
                }
                Sleep(1000);
            }
            if (File.Exists(file) && new FileInfo(file).Length > 0)
            {
                r.Progress("Reading the Tracy capture", 99);
                try { Tracy.WriteSummary(file, Lab.R(r.Label + "-tracy"), tt.CsvExport, r.Label, window); Event($"Tracy capture saved: {r.Label} ({new FileInfo(file).Length / 1048576} MB, summary {r.Label}-tracy.md)"); }
                catch (Exception e) { Err($"{r.Label} tracy summary: {e.Message}"); }
            }
            else Event($"{r.Label}: no Tracy capture was written (see {r.Label}-tracy-capture.txt)");
        }
    }
}
