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
            bool prepare = r.Has("PREPARE=1"); long skipStart = Interlocked.Read(ref skipAsked);
            if (r.Lines.Any(l => l.StartsWith("ENGINE="))) { r.Done("not run: this kind of test is no longer supported"); return null; }
            // (GET=advanced, queued by versions before Tracy was taken out: nothing to get any more.)
            if (r.Key("GET") == "advanced") { r.Done("not run: nothing to get (Tracy was taken out of the Test Lab)"); return null; }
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
                catch (Exception e) { try { if (Directory.Exists(r.Tree) && !Directory.EnumerateFileSystemEntries(r.Tree).Any()) Directory.Delete(r.Tree); } catch { } r.Done($"not run: download failed ({fetch}): {e.Message}"); Event($"download failed for {r.Label}: {e.Message}"); return null; }
            }
            if (r.Has("AUTO=1"))
            {
                var src = FindSource(r.Tree);
                if (src != null) r.Tree = src;
                else
                {
                    var found = Engine.FindExe(r.Tree, Engine.Named(r.Key("KIND")));
                    if (found != null) { r.Lines.RemoveAll(l => l == "PREBUILT=1" || l.StartsWith("EXE=")); r.Lines.Add("PREBUILT=1"); r.Lines.Add("EXE=" + found); r.Tree = Path.GetDirectoryName(found); }   // (once: a redo of a redo carries them already)
                }
            }
            CurrentBuild = U.BuildName(Data.TreeOf(r.Tree));
            bool prebuilt = r.Has("PREBUILT=1");
            bool hasSource = File.Exists(Path.Combine(r.Tree, "Cargo.toml"));
            var exeLine = (r.Key("EXE") ?? "").Trim('"');
            // A kind of build other than a VIctory fork needs its build pack (a small file from the Test Lab's GitHub repo).
            if (Engine.Named(r.Key("KIND")) == null)
            {
                Engine want = null; try { want = Packs.Wanted(r.Tree, exeLine); } catch { }
                if (want != null)
                {
                    if (!r.Has("PACK_OK=1") && !Packs.Approved(want.Name) && !MainUi.AskPack(want))
                    { r.Done($"not run: this is a {want.Shown} build, which needs its build pack, and that was not agreed to (agree when asked, or add PACK_OK=1 to the test)"); return null; }
                    try { if (Packs.Install(want.Name) == null) throw new Exception("the pack file could not be read"); Packs.Approve(want.Name); Event($"{r.Label}: got the build pack for {want.Shown} (Data\\App\\packs\\{want.Name}.txt)"); }
                    catch (Exception e) { r.Done($"not run: the build pack for {want.Shown} could not be downloaded ({e.Message})"); return null; }
                }
            }
            var eng = Engine.OfTree(r.Tree, r.Key("KIND"), exeLine);
            if (!hasSource && !(prebuilt && (File.Exists(eng.Built(r.Tree)) || File.Exists(exeLine))))
            {
                bool cmake = File.Exists(Path.Combine(r.Tree, "CMakeLists.txt"));
                r.Done(cmake ? $"not run: {CurrentBuild} is C++ source code (CMake), which the Test Lab does not compile. Build it as its own guide says, then add the folder with its exe"
                             : $"not run: no source (Cargo.toml) or game exe ({string.Join(", ", Engine.All.SelectMany(e => e.Exes))}) found in {r.Tree}"); return null;
            }
            if (!prepare && !eng.GameOk) { r.Done("not run: " + eng.Missing); return null; }
            // A pack is found by its exe, so every fork that shares it (larp.exe: dilih, larp-winner, GIMZZY...) matches the same
            // pack: name the pack only for its own build, else the family, never another build's name.
            if (eng != Engine.Victory) Event($"{r.Label}: " + (CurrentBuild.IndexOf(eng.Name, StringComparison.OrdinalIgnoreCase) >= 0 || Engine.All.Count(e => e.Exes.Intersect(eng.Exes, StringComparer.OrdinalIgnoreCase).Any()) == 1
                ? $"this build is {eng.Shown}" : $"a {Path.GetFileNameWithoutExtension(eng.Exe)} fork ({eng.Exe}, {eng.Env} settings)"));

            // 2. Build it.
            // DEEP=1: everything the run can record at once (a run to learn why, not to time: the recording costs frames):
            // the diagnostics build's log lines and nvidia-smi's every field 10 times a second. Built in a folder of its own.
            bool deep = r.Has("DEEP=1");
            // The tools this run uses: the queue file's own keys, else what Settings has on (ToolOn.<id>; TOOLS=0: not
            // Settings).
            var plan = PlanTools(r);
            string target = r.Key("TARGET") != null ? Path.Combine(r.Tree, Regex.Replace(r.Key("TARGET"), "[^A-Za-z0-9_-]", "")) : null;
            if (deep && target == null && !prebuilt) target = Path.Combine(r.Tree, "target-deep");
            var buildLog = Lab.R(r.Label + "-build.txt");
            // Compiling: only when it is needed (never built, or its source code or features changed since
            // it was built), and only when it is allowed (the cog's "Compile source code when it is new or
            // changed", or COMPILE=1 on the test). Otherwise the game as built is run.
            bool mayCompile = r.Key("COMPILE") != null ? r.Has("COMPILE=1") : Lab.Get("Compile", "0") == "1";
            var features = (r.Key("FEATURES") ?? "").Trim();
            if (deep && !Regex.IsMatch(features, @"\bdiagnostics\b")) features = features == "" ? "diagnostics" : features + ",diagnostics";
            var builtExe = eng.Built(r.Tree, target); var builtNote = builtExe + ".features.txt";
            if (prebuilt) U.Write(buildLog, "prebuilt: no build");
            else
            {
                string need = null;
                if (!File.Exists(builtExe)) need = "it was never built";
                else if ((File.Exists(builtNote) ? U.Read(builtNote).Trim() : "") != features && (File.Exists(builtNote) || features != "")) need = "its features changed";
                else
                {
                    var changed = ChangedSince(r.Tree, builtExe);
                    if (changed != null) need = "its source code changed (" + Path.GetFileName(changed) + ")";
                }
                if (need == null) U.Write(buildLog, "not compiled: nothing changed since it was built");
                else if (!mayCompile)
                {
                    if (!File.Exists(builtExe))
                    {
                        // (a ready game somewhere in the download: that one is used)
                        var ready = Engine.FindExe(r.Tree, eng);
                        if (ready == null) { r.Done("not run: this build is source code and has to be compiled first. Tick \"Compile it from source code\" when adding it (or turn compiling on in Settings), or add a ready " + eng.Exe); Event($"{r.Label}: not run: {need}, and compiling is off"); return null; }
                        // (an EXE= the test had goes first, as for AUTO=1 above: a redo or retry with EXE twice is refused at the door)
                        r.Lines.RemoveAll(l => l == "PREBUILT=1" || l.StartsWith("EXE=")); r.Lines.Add("PREBUILT=1"); r.Lines.Add("EXE=" + ready); prebuilt = true; exeLine = ready;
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
                    if (!Toolchain.Ensure(s => r.Progress(s, 3), Event, r.Has("PORTABLE_CPP=1"), false, r.Has("MINIMAL_CPP=1"))) { r.Done("not run: Rust could not be installed (see toolchain-install.txt)"); return null; }
                    Toolchain.RustFor(r.Tree);
                    var cargoArgs = "build --release -p " + eng.Package + (features != "" ? " --features " + features : "");
                    int rc = Cargo(cargoArgs, r.Tree, target, buildLog, r);
                    if (rc != 0) { r.Done("build failed"); Event($"done: {r.Label} (build failed: see its build log)"); return null; }
                    // (so "nothing changed" holds from now: the built game is at least as new as its source)
                    try { if (File.Exists(builtExe)) { File.SetLastWriteTimeUtc(builtExe, DateTime.UtcNow); U.Write(builtNote, features); } } catch { }
                }
            }

            // The pack's own extra build steps (Kelvaroq's engine, for one), once: when they are done a note is left.
            if (eng.Steps.Length > 0 && hasSource && (Lab.Get("Compile", "0") == "1" || r.Has("COMPILE=1")) && !r.Has("COMPILE=0"))
            {
                try { if (!PackSteps(eng, r, buildLog)) { r.Done("build failed (the build pack's steps: see its build log)"); Event($"done: {r.Label} (build failed in the build pack's steps: see its build log)"); return null; } }
                catch (StopRunner) { throw; }
                catch (Exception e) { U.Append(buildLog, "\r\nbuild pack step failed: " + e.Message); r.Done("build failed (the build pack's steps: " + e.Message + ")"); Event($"done: {r.Label} (build pack step failed: {e.Message})"); return null; }
            }

            // (BUILD_ONLY=1: a check of the compiler's files; nothing is started.)
            if (r.Has("BUILD_ONLY=1")) { r.Done(File.Exists(builtExe) ? "done (built: " + builtExe + ")" : "not done: no game was built"); Event("done: " + r.Label); return null; }
            // 3. How its launcher starts the game.
            var cacheDir = eng.CacheDir(Engine.CacheName(r.Tree), o => Event($"{r.Label}: {eng.Shown} cannot keep its files inside the game's folder; its cache was moved to {o}"));
            // A launcher that keeps its shaders in the player's own %LOCALAPPDATA%\victory (VIctoryLauncher): run with that
            // home, so the shaders and pipelines its players already warmed are used, as its launcher would.
            bool userHome = UserHome(r);
            if (userHome) { cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory"); Event($"{r.Label}: uses the player's own victory folder ({cacheDir}), where its launcher keeps the warmed shaders"); }
            if (prepare)
            {
                var exeP = exeLine != "" ? exeLine : eng.Built(r.Tree);
                var lr = LauncherSetup(r, true, cacheDir);
                if (lr == null) SaveLaunch(r.Tree, new Launch { From = "its own defaults (no launcher found)", Exe = exeP, Dir = Data.TreeOf(Path.GetDirectoryName(exeP)) + "\\" });
                // (A launcher read from its text (launch.ps1) names no exe: the build's own is kept with it, or the BUILD menu,
                // which lists a build outside Builds\ only by its exe, would never show it.)
                else if (string.IsNullOrEmpty(lr.Exe) && lr.From.IndexOf("(its text)", StringComparison.OrdinalIgnoreCase) >= 0 && File.Exists(exeP))
                    SaveLaunch(r.Tree, new Launch { From = lr.From, Exe = exeP, Args = lr.Args ?? "", Dir = string.IsNullOrEmpty(lr.Dir) ? Data.TreeOf(Path.GetDirectoryName(exeP)) + "\\" : lr.Dir, Lines = lr.Lines ?? new string[0] });
                r.Done($"done (added {U.BuildName(r.Tree)}{(lr != null ? ", started as " + lr.From : ", with its own defaults")})");
                Event($"added: {U.BuildName(r.Tree)} (in the BUILD menu)"); Event("done: " + r.Label);
                return null;
            }
            Launch launch = null;
            if (r.Has("LAUNCHER=1") || r.Has("LAUNCHER=capture"))
            {
                launch = LauncherSetup(r, r.Has("LAUNCHER=capture"), cacheDir);
                Event(launch != null ? $"{r.Label}: runs as {launch.From} runs it: {launch.Lines.Length} settings{(launch.Args != "" ? ", arguments " + launch.Args : "")}" : $"{r.Label}: no launcher found, run with the build's own defaults");
            }

            // 3b. PRELOAD=1: `victory preload` first, as the build's own launcher does with "PRELOAD SHADERS": every shader
            // translated and the pipelines made into the driver's cache, so the timed run does not make them on the spot.
            // By the same victory.exe the run starts (the driver keeps pipelines by program path), in the same home.
            if (r.Has("PRELOAD=1")) Preload(r, launch != null && !string.IsNullOrEmpty(launch.Exe) ? launch.Exe : builtExe, cacheDir, userHome);

            // (Skip pressed while it was being built, its launcher read or its shaders preloaded: the game is not started)
            if (Interlocked.Read(ref skipAsked) != skipStart) { r.Done("not run: skipped before its game started"); Event($"done: {r.Label} (skipped)"); return null; }
            // 4. The game, from a fresh copy of the benchmark save.
            var saveCopies = Path.Combine(Lab.Cache, "Save copy");
            try { if (Directory.Exists(saveCopies)) foreach (var d in Directory.GetDirectories(saveCopies)) Directory.Delete(d, true); } catch { }
            var data = Path.Combine(saveCopies, $"{r.Label}-{DateTime.Now:HHmmss}");
            var bench = Lab.BenchSave;
            if (Directory.Exists(bench)) MainUi.CopyDir(bench, data);
            var saveCheck = Path.Combine(data, @"7952987A\saves\0009000000000001\00000000-0000-0000-0000-00007952987a");
            if (!File.Exists(saveCheck) && !Directory.Exists(saveCheck)) { r.Done("not run: the benchmark save is missing (Benchmark save folder)"); return null; }
            // INI=key = value; key = value: options for builds that read them only from their settings file (settings.ini beside
            // the title's saves, e.g. CNF 1.0.9 dropped its LARP_ switches). Written into this run's own save copy, never the benchmark save.
            if (!string.IsNullOrWhiteSpace(r.Key("INI"))) Ini.Set(Path.Combine(data, "7952987A", "settings.ini"), r.Key("INI"), Event);
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // The launcher's settings, then the test's own; the benchmark's (save, skipped intro, Enter and
            // the pad's A through the start screens) are kept over a launcher's.
            var benchKeys = new[] { "VICTORY_DATA_DIR", "VICTORY_KEYS", "VICTORY_SKIP_BINK", "VICTORY_FRAMETIME_DUMP" };
            env["VICTORY_AUTO_A"] = "150";
            var launcherLines = launch?.Lines ?? new string[0];
            // (a fork's launcher writes its settings under the fork's own prefix, LARP_ or DARNER_: those count too)
            string own = eng != Engine.Victory && !string.IsNullOrEmpty(eng.Env) ? eng.Env : null;
            Func<string, string> asVictory = k => own != null && k.StartsWith(own) ? "VICTORY_" + k.Substring(own.Length) : k;
            foreach (var l in launcherLines.Where(l => !benchKeys.Contains(asVictory(l.Split('=')[0]))).Concat(r.Lines.Skip(1)))
            {
                if (!Regex.IsMatch(l, @"^VICTORY_\w+=") && !(own != null && Regex.IsMatch(l, "^" + Regex.Escape(own) + @"\w+="))) continue;
                var kv = l.Split(new[] { '=' }, 2); env[kv[0]] = kv[1];
            }
            // A launcher that keeps its cache inside the build's own folder (Neptune: %~dp0cache): some builds refuse game data
            // inside their source folder and close at once, so that cache goes to Data\Cache\<build>\<same name> instead.
            // A test's own VICTORY_CACHE_DIR line is left as written.
            foreach (var ck in new[] { "VICTORY_CACHE_DIR", (own ?? "VICTORY_") + "CACHE_DIR" }.Distinct())
            if (env.TryGetValue(ck, out var cdir) && !r.Lines.Skip(1).Any(l => l.StartsWith(ck + "=", StringComparison.OrdinalIgnoreCase)))
            {
                var treeFull = Path.GetFullPath(r.Tree).TrimEnd('\\') + "\\";
                try
                {
                    var cfull = Path.GetFullPath(cdir);
                    if (cfull.StartsWith(treeFull, StringComparison.OrdinalIgnoreCase))
                    {
                        var to = Path.Combine(cacheDir, cfull.Substring(treeFull.Length)); env[ck] = to;
                        // The shaders the build came with (or that Warm up / Play made there) are used too: copied over, new files only.
                        int n = SeedCache(cfull, to); if (n > 0) Event($"{r.Label}: {n:N0} shader cache files the build keeps in its own folder copied to its test cache");
                    }
                }
                catch { }
            }
            env["VICTORY_DATA_DIR"] = data; env["VICTORY_SKIP_BINK"] = "1";
            // CARDTIMES=1: the build's own timer of each pass on the card (CardTimes.cs), under the build's prefix like the rest
            if (r.Has("CARDTIMES=1")) env["VICTORY_CARD_TIMES"] = "1";
            // ENTERFROM=<seconds>: the first automatic Enter comes this late (a test of whether an early press upsets loading)
            int enterFrom = 4; { var ef = r.Lines.Skip(1).FirstOrDefault(l => l.StartsWith("ENTERFROM=", StringComparison.OrdinalIgnoreCase)); int v; if (ef != null && int.TryParse(ef.Substring(10).Trim(), out v)) enterFrom = Math.Max(4, Math.Min(140, v)); }
            env["VICTORY_KEYS"] = string.Join(",", Enumerable.Range(2, 74).Select(i => i * 2).Where(t => t >= enterFrom).Select(t => $"{t}:Enter"));
            if (!userHome) env["LOCALAPPDATA"] = cacheDir;
            U.Write(Lab.R(r.Label + "-switches.txt"), string.Join("\r\n", r.Lines.Skip(1).Concat(launcherLines.Select(l => l + "   (from its launcher)"))) + "\r\n");

            var exe = eng.Built(r.Tree, target);
            if (exeLine != "") exe = exeLine;
            var workDir = r.Tree;
            if (launch != null)
            {
                if (launch.Exe != "" && File.Exists(launch.Exe) && exeLine == "") exe = launch.Exe;
                if (launch.Dir != "" && Directory.Exists(launch.Dir)) workDir = launch.Dir.TrimEnd('\\');
                // One --console only: VIctory stops at once when it is given twice (`victory play` builds' launchers pass
                // their console, and a test's ARGS=--console ... came on top). The test's own wins: it is what the run is named for.
                var lArgs = launch.Args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                if (ConsoleArg(extraArgs) != null && ConsoleArg(lArgs) != null)
                {
                    Event($"{r.Label}: its ARGS has --console {ConsoleArg(extraArgs)} and its launcher passes --console {ConsoleArg(lArgs)}: the launcher's is left out (a second --console stops the game)");
                    lArgs = DropConsole(lArgs);
                }
                extraArgs.AddRange(lArgs);
            }
            if (!File.Exists(exe)) { r.Done($"not run: no {eng.Exe} at {exe}"); return null; }
            // A warm-up (a run named <setup>-warm) is there to make every shader before the timed runs. larp-family builds make
            // them with PIPELINE_WORKERS threads at the start and only IN_WORLD_PIPELINE_WORKERS (2 by default) once the game is
            // past its startup, which is where a long compile spends most of its time: VODKA 0.7.3 kept 2 of 12 threads busy and
            // went 2.5x faster with 10 (15 Dec 2026). So a warm-up of a build that has both switches (found in its program, any
            // build) gets every thread but two for both, unless the test or its launcher sets them. Timed runs and Play keep
            // the build's own numbers: workers change how fast shaders are made, not which, and a timed run makes none.
            if (Regex.IsMatch(r.Label, @"-warm\d*$", RegexOptions.IgnoreCase))
            {
                string px = own ?? "VICTORY_", all = px + "PIPELINE_WORKERS", inWorld = px + "IN_WORLD_PIPELINE_WORKERS";
                HashSet<string> has; try { has = BuildMap.SwitchesIn(exe, px); } catch { has = new HashSet<string>(); }
                if (has.Contains(all) && has.Contains(inWorld))
                {
                    int n = Math.Max(1, Environment.ProcessorCount - 2); var set = new List<string>();
                    foreach (var k in new[] { all, inWorld }) if (!env.ContainsKey(k)) { env[k] = n.ToString(); set.Add($"{k}={n}"); }
                    if (set.Count > 0) Event($"{r.Label}: warm-up: shaders made on {n} of {Environment.ProcessorCount} threads ({string.Join(", ", set)}; the timed runs keep the build's own)");
                }
            }
            var facts = new RunFacts { Label = r.Label, Lines = r.Lines.ToArray(), Tree = r.Tree, Exe = exe, Started = r.Start, ExternalAt = "0", Background = "",
                LaunchFrom = launch?.From, LaunchArgs = launch?.Args, LaunchLines = launcherLines };
            if (Helper.PresentMon() == null) GetPresentMon(r);
            var smiDeepFields = r.Has("DEEP=1") ? DeepSmiFields(r) : "";
            var smiLight = LightSmiFields();   // (throttle reasons and the PCIe link: checked once per driver, before the game starts)   // (before the game starts: not inside the timed seconds)
            WriteTools(r, plan, deep, plan.Wpr != "", plan.Pix || r.Has("PIXGPU=1"), plan.Rgp);
            RemoveInputStubs();
            if (!r.Has("GUARD=0")) PlaceInputStub(exe);
            try { Toolchain.PlaceVcRuntime(exe, StubList); } catch (Exception e) { Event($"{r.Label}: the Visual C++ runtime could not be put beside the game: {e.Message}"); }
            if (U.FastGpu(exe)) Event($"{r.Label}: Windows is told to run {Path.GetFileName(exe)} on the fast graphics card (its Settings, Display, Graphics)");
            WaitForThePlayer(r, 10); U.KillGame();   // (only a game of the runner's own: one left from an earlier run)
            r.Progress("Starting the game", 10);
            try { File.Delete(Lab.R(r.Label + "-timed.txt")); } catch { }   // (a redo's earlier window)
            // (and everything else an earlier try of this name left: never read or exported as this try's)
            foreach (var old in new[] { "-crash.txt", "-presentmon.csv", "-caption.csv", "-telemetry.csv", "-thread-waits.csv", "-nvidia.csv", "-gpu.csv", "-gpu-card.txt", "-rgp.log", "-memory.csv", "-deck.jpg" }) { try { File.Delete(Lab.R(r.Label + old)); } catch { } }
            try { foreach (var old in Directory.GetFiles(Lab.Results, r.Label + "-shot-*.jpg")) File.Delete(old); } catch { }
            var prevFront = ZWin.GetForegroundWindow();
            if (!eng.Console) extraArgs = extraArgs.Where((x, i) => !(x == "--console" || (i > 0 && extraArgs[i - 1] == "--console"))).ToList();   // (a VIctory-only argument)
            var gameArgs = eng.Args(r.Key("RUN"), extraArgs);
            // (other engines: their own NAME=value settings from the test are passed on as they are)
            // (a VIctory fork that renamed its settings, SCARLETT_ or VILOCITY_: every VICTORY_ setting the Test Lab or the
            //  test made is passed under the fork's own name too: the save folder, the key presses, the intro skip)
            if (eng.VictoryKin) foreach (var kv in env.Where(p => p.Key.StartsWith("VICTORY_")).ToList()) { var k2 = eng.Env + kv.Key.Substring(8); if (!env.ContainsKey(k2) || r.Lines.Any(l => l.StartsWith(kv.Key + "="))) env[k2] = kv.Value; }   // (the test's own line wins over its launcher's)
            foreach (var d in eng.Defaults) { var kv = d.Split(new[] { '=' }, 2); if (!r.Lines.Any(l => l.StartsWith(kv[0] + "="))) env[kv[0]] = kv[1]; }   // (the pack's own defaults)
            if (eng != Engine.Victory) foreach (var l in r.Lines.Skip(1)) { if (Regex.IsMatch(l, "^" + eng.Env + @"\w+=")) { var kv = l.Split(new[] { '=' }, 2); env[kv[0]] = kv[1]; } }
            // A test that names no key-press script gets the Test Lab's own (controller A every 4 s, camera turning): these
            // games read only a controller on their start screens, so Enter sent to the window does not pass them (tried
            // on Legend 0.2.0, 12 Dec 2026: stuck). A build that does not know the setting ignores it.
            if (!r.Has("PRESS=0") && !string.IsNullOrEmpty(eng.Env) && !env.Keys.Any(k => k.EndsWith("_INPUT_SCRIPT")))
            {
                var ownScript = Path.Combine(Lab.Data, @"Presets\world-spin.txt"); if (!File.Exists(ownScript)) ownScript = Path.Combine(Lab.AppDir, "world-spin.txt");   // (a copy in Presets wins; the one that comes with the Test Lab otherwise)
                if (File.Exists(ownScript)) { env[eng.Env + "INPUT_SCRIPT"] = ownScript; Event($"{r.Label}: no key-press script was given, so the Test Lab's own is used ({eng.Env}INPUT_SCRIPT = Presets\\world-spin.txt)"); }
                else Event($"{r.Label}: no key-press script was given and Presets\\world-spin.txt is not there: only Enter is sent to the window, which some builds do not read");
            }
            // (a setting of a build nobody told the Test Lab about: passed on as written, and said in the events)
            var asIs = r.Lines.Skip(1).Where(l => QueueCheck.Key(l) != null && QueueCheck.PassedAsIs(QueueCheck.Key(l))).ToList();
            foreach (var l in asIs) env[QueueCheck.Key(l)] = QueueCheck.Value(l);
            if (asIs.Count > 0) Event($"{r.Label}: {asIs.Count} setting{(asIs.Count == 1 ? "" : "s")} the Test Lab does not know, passed to the game as written: {string.Join(", ", asIs.Select(QueueCheck.Key))}");
            // No controller reaches the game: the larp forks read pads through SDL (a DualSense over USB or Bluetooth), which the
            // stand-in xinput1_4.dll does not cover, and their DUALSENSE=0 only turns haptics off. With this, SDL skips every device.
            if (!r.Has("GUARD=0")) env["SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT"] = "0x0000/0x0001";
            // WPR=<profiles>: a Windows Performance Recorder trace of the whole run (the helper runs wpr.exe, which comes
            // with Windows): Results\Internal\<run>-wpr.etl. VirtualAllocation records every VirtualAlloc/VirtualFree
            // with its call stack (who holds the big blocks); ReferenceSet/ResidentSet the pages in memory.
            var wprProfiles = plan.Wpr; bool wprOn = false;
            if (wprProfiles != "" && Captures.MakeRoom(150L * 300, r.Label, Event) is string noWpr) { Event($"{r.Label}: no WPR trace: {noWpr}"); wprProfiles = ""; }
            if (wprProfiles != "")
            {
                var a = Helper.Request("wpr", new[] { "start", r.Label, wprProfiles }, 130000);
                wprOn = a.StartsWith("ok"); Event($"{r.Label}: WPR trace {(wprOn ? "started (" + a.Substring(2).Trim() + ")" : "not started: " + a)}");
            }
            // RGP=1: AMD's panel must be waiting before the game starts (its driver connects when the game makes its device).
            Rgp.Session rgpSession = null; bool rgpOn = false;
            if (plan.Rgp && Captures.MakeRoom(RgpMb, r.Label, Event) is string noRgp) { Event($"{r.Label}: no Radeon GPU Profiler capture: {noRgp}"); plan.Rgp = false; }
            if (plan.Rgp)
            {
                rgpSession = Rgp.Start(r.Label, exe, out var rgpWhy);
                if (rgpSession != null) { AddTool(rgpSession.P.Id); Event($"{r.Label}: AMD's Radeon Developer Panel is waiting for the game (one frame is captured after the timed seconds)"); }
                else { plan.Rgp = false; Event($"{r.Label}: no Radeon GPU Profiler capture: {rgpWhy}"); }
            }
            int pid, pixGpuTool = 0; bool pixGpu = r.Has("PIXGPU=1");
            if (pixGpu && Tools.PixTool() == null) { pixGpu = false; Event($"{r.Label}: a PIX graphics capture was asked for, but PIX is not on this PC (Settings > All tools > Get it): run without it"); }
            if (pixGpu && Captures.MakeRoom(PixGpuMb, r.Label, Event) is string noGpu) { pixGpu = false; Event($"{r.Label}: no PIX graphics capture: {noGpu}"); }
            if (pixGpu)
            {
                // PIXGPU=1: PIX takes a graphics capture only of a game it started itself (pixtool attach: "Process not launched
                // for GPU Capture"), so pixtool starts the game and stays with it; the capture is asked for after the timed seconds.
                try { pid = PixGpuStart(r, exe, gameArgs, workDir, env, out pixGpuTool); Event($"{r.Label}: started through PIX for a graphics capture (experimental: expect it not to work correctly; the game runs slower under it: this run's fps is not to be compared)"); }
                catch (Exception e) { r.Done($"not run: PIX did not start the game ({e.Message})"); return null; }
            }
            else
            {
                try { pid = LabProc.Start(exe, gameArgs, workDir, Lab.R(r.Label + "-ztrx.log"), Lab.R(r.Label + "-ztrx.err"), LabProc.EnvBlock(env), own: true); }
                catch (Exception e) { r.Done($"not run: the game did not start ({exe}): {e.Message}"); return null; }
            }

            // 5. Find the deck, time 30 s, take pictures.
            bool byDeck = true; int extAt = 240;
            // (TIMED=: how many seconds are timed; 30 unless the test says otherwise)
            int timedSecs = int.TryParse(r.Key("TIMED"), out var tsec) ? Math.Max(10, Math.Min(180, tsec)) : 30; limit += Math.Max(0, timedSecs - 30);
            var ext = r.Key("EXTERNAL"); if (int.TryParse(ext, out var fixedAt)) { byDeck = false; extAt = fixedAt; }
            // EXTERNAL=world[:N]: for any engine. The world is told by GameWatch.CheckWorld; timing starts when nothing is
            // being compiled any more, min(N, 30) s after the world at the earliest, max(N, 180) s at the latest.
            bool byWorld = false; int worldWait = 30; double? worldSeen = null;
            if (ext != null && ext.StartsWith("world")) { byWorld = true; byDeck = false; extAt = int.MaxValue; var wm = Regex.Match(ext, @"^world:(\d+)$"); if (wm.Success) worldWait = int.Parse(wm.Groups[1].Value); }
            bool deckOk = Data.DeckOk();
            var started = DateTime.Now; var shots = new HashSet<int>(); string why = $"stopped after {limit} s"; double pastLimitBusy = -1; bool pastLimitNoted = false, agentRun = r.Has("FROM=agent");
            double? deckSeen = null; int timedFrom = -1; bool touched = false, focusBack = false; double timingStart = 0; bool pixOn = false;
            Thread tele = null, cardRec = null; bool cardStop = false; int smiPid = 0; Dictionary<int, double> cpuA = null; long skip0 = Interlocked.Read(ref skipAsked);
            var doneFile = Lab.R(r.Label + "-presentmon.done"); double[] ms = null; var captionMs = new List<double>(); bool adopted = false;
            // A build without VICTORY_KEYS cannot press through its own start screens: Enter is then sent to
            // the game's window (to that window only) every 2 s until the deck is seen, 150 s at most.
            bool ownKeys = !r.Has("PRESS=0"); int lastPress = 0, pressed = 0; bool unsettled = false, moreKeys = false;   // (any build: the Test Lab presses, whatever the build's own key script does)
            // Memory through the whole run, every 5 s: <run>-memory.csv. "Committed" is memory Windows has promised to programs
            // (RAM plus the page file); when it reaches its limit, programs are closed. One warning at 90% of the limit.
            var memRows = new List<string> { "time_s,game_committed_mb,game_in_ram_mb,windows_committed_mb,windows_commit_limit_mb,ram_free_mb" };
            double memGamePeak = 0, memSysPeak = 0, memLimit = 0, memLastPct = 0; int memTick = -5; bool memWarned = false; var memRecent = new Queue<double>();
            // How far the game got: started -> window -> drawing -> in the world -> on the deck -> timed.
            int stage = 0; var draws = new List<double>(); double drawsMax = 0; var stageAt = new double[6]; Thread waitsT = null;
            // (the driver's own shader cache too: a game that fills it while timed is still making shaders)
            Card dcCard = null; long dc0 = 0; try { dcCard = Gpu.Main(); dc0 = Gpu.DriverCacheBytes(dcCard); } catch { }
            long cache0 = 0; int cacheN0 = 0; try { if (Directory.Exists(cacheDir)) { var fi = new DirectoryInfo(cacheDir).GetFiles("*", SearchOption.AllDirectories); cache0 = fi.Sum(x => x.Length); cacheN0 = fi.Length; } } catch { }
            if (ownKeys) Event($"{r.Label}: the Test Lab presses Enter in the game's window through the start screens (PRESS=0 turns this off)");
            // What the game is doing, from signals every build gives off (GameWatch): kept in <run>-state.csv and told when it
            // changes (after three readings in a row). It only watches for now: nothing is decided from it yet.
            // Whether the game is still making shaders, from its shader caches (CacheWatch): the build's own and the driver's.
            var cacheFolders = new List<string> { cacheDir }; foreach (var ck in new[] { "VICTORY_CACHE_DIR", (own ?? "VICTORY_") + "CACHE_DIR" }) if (env.TryGetValue(ck, out var cdw)) cacheFolders.Add(cdw);
            foreach (var cf in cacheFolders) if (!string.IsNullOrEmpty(cf)) try { Directory.CreateDirectory(cf); } catch { }
            try { cacheFolders.AddRange(Gpu.DriverCacheDirs(dcCard)); } catch { }
            var cacheWatch = new CacheWatch(cacheFolders);
            Event($"{r.Label}: shaders being made are told from writes in " + (cacheWatch.Watching ? string.Join(", ", cacheWatch.Folders) : "no folder (none to watch): the game's CPU and disk writes are used"));
            var watch = new GameWatch(); var watchRows = new List<string> { GameWatch.Header }; int watchTick = -2, watchSame = 0; string watchTold = "starting", watchLast = "starting";
            Action watchSave = () => { try { File.WriteAllLines(Lab.R(r.Label + "-state.csv"), watchRows); } catch { } };
            try
            {
            while (true)
            {
                Sleep(1000);
                double secs = (DateTime.Now - started).TotalSeconds;
                if ((int)secs - watchTick >= 2)
                {
                    watchTick = (int)secs; var ww = ZWin.Largest((uint)pid); watchRows.Add(watch.Row(watch.Take(pid, ww, secs, timedFrom >= 0), cacheWatch.Changes));   // (light while timed: see GameWatch.Take)
                    if (byWorld && timedFrom < 0 && worldSeen == null)
                    {
                        var capW = Regex.Match(ZWin.Caption(ww), @"(\d+)\s*draws/frame");   // (a bonus sign, for builds whose window title has it)
                        watch.CheckWorld(capW.Success, capW.Success && int.Parse(capW.Groups[1].Value) >= 1000);
                        if (watch.WorldAt != null) { worldSeen = secs; Event($"{r.Label}: in the world at {(int)secs} s ({watch.WorldWhy}); timing when nothing is being compiled any more, {Math.Min(worldWait, 30)} s at the earliest"); }
                    }
                    watchSame = watch.State == watchLast ? watchSame + 1 : 1; watchLast = watch.State;
                    if (watch.State != watchTold && (watchSame >= 3 || watch.State == "closed")) { watchTold = watch.State; Event($"{r.Label}: the game is {watchTold} ({(int)secs} s)"); watchSave(); }
                    else if (watchRows.Count % 15 == 0) watchSave();
                }
                if (!LabProc.Alive(pid)) { watchSave(); if (Interlocked.Read(ref skipAsked) == skip0) Crash.Collect(Lab.R(r.Label + "-crash.txt"), r.Label, exe, r.Tree, started, new[] { Lab.R(r.Label + "-ztrx.err"), Lab.R(r.Label + "-ztrx.log") }, watch.Last, memLastPct); watch.Close(); why = Interlocked.Read(ref skipAsked) != skip0 ? "skipped" : $"the game closed by itself after {(int)secs} s" + (memLastPct >= 90 ? $" (Windows was nearly out of memory: {memSysPeak / 1024:0.0} of {memLimit / 1024:0.0} GB committed)" : ""); break; }
                if (timedFrom < 0) r.Progress(deckSeen != null ? "On the deck: timing starts in a moment" : "Loading (about 2 min)", 10 + 75 * Math.Min(1, secs / 150));
                else r.Progress($"Timing: {(int)Math.Min(timedSecs, secs - timingStart)} of {timedSecs} s", 86 + 12 * Math.Min(1, (secs - timingStart) / timedSecs));
                var gw = ZWin.Largest((uint)pid);
                if ((int)secs - memTick >= 5)
                {
                    memTick = (int)secs;
                    try
                    {
                        var gp = Process.GetProcessById(pid); double gc = gp.PrivateMemorySize64 / 1048576.0, gws = gp.WorkingSet64 / 1048576.0;
                        if (ZWin.Memory(out var sysUsed, out var sysLimit, out var ramFree))
                        {
                            memRows.Add($"{(int)secs},{gc:0},{gws:0},{sysUsed:0},{sysLimit:0},{ramFree:0}");
                            memGamePeak = Math.Max(memGamePeak, gc); memSysPeak = Math.Max(memSysPeak, sysUsed); memLimit = sysLimit;
                            // (the highest of the last half minute: the sample after a game has died is already low again)
                            memRecent.Enqueue(sysLimit > 0 ? 100 * sysUsed / sysLimit : 0); while (memRecent.Count > 6) memRecent.Dequeue(); memLastPct = memRecent.Max();
                            if (!memWarned && memLastPct >= 90) { memWarned = true; Event($"{r.Label}: Windows is nearly out of memory at {(int)secs} s: {sysUsed / 1024:0.0} of {sysLimit / 1024:0.0} GB committed (the game holds {gc / 1024:0.0} GB). A bigger page file gives more room"); }
                        }
                    }
                    catch { }
                }
                {
                    var cap0 = ZWin.Caption(gw); var dm = Regex.Match(cap0, @"(\d+)\s*draws/frame"); double dv = 0;
                    if (dm.Success && double.TryParse(dm.Groups[1].Value, out dv)) { drawsMax = Math.Max(drawsMax, dv); if (timedFrom >= 0 && secs <= timingStart + timedSecs) draws.Add(dv); }
                    int st = gw == IntPtr.Zero ? 0 : 1; if (dm.Success && dv > 0 || Regex.IsMatch(cap0, @"\d\s*fps")) st = 2; if (drawsMax >= 1000) st = 3; if (deckSeen != null) st = 4; if (timedFrom >= 0 && deckSeen != null) st = 5;
                    for (int si = stage + 1; si <= st; si++) stageAt[si] = secs;
                    stage = Math.Max(stage, st);
                }
                // A build whose program is a launcher (AnyXboxX builds and starts a VIctory of its own): the game is then
                // another process. The one with a window, started after this run began, from the Builds folder, is followed instead.
                if (gw == IntPtr.Zero && timedFrom < 0 && secs >= 6 && !adopted)
                {
                    try
                    {
                        foreach (var n in Engine.ProcNames) foreach (var p in Process.GetProcessesByName(n))
                        {
                            // (only a game of the runner's own: one started by the build's program, in the runner's job; never the person's)
                            if (p.Id == pid || p.StartTime < started.AddSeconds(-2) || !U.GameProc(p) || !OwnGames.Is(p.Id) || ZWin.Largest((uint)p.Id) == IntPtr.Zero) continue;
                            Event($"{r.Label}: the game runs as a second process ({p.ProcessName}.exe) started by the build's own program; that one is timed");
                            pid = p.Id; adopted = true; gw = ZWin.Largest((uint)pid); OwnGames.Add(pid); break;
                        }
                    }
                    catch { }
                }
                // The game's own "N ms/frame" in its window title, once a second while timed: used only when PresentMon
                // sees no frames (it sees none while the PC is locked or its screen is off).
                if (timedFrom >= 0 && secs <= timingStart + timedSecs) { var cm = Regex.Match(ZWin.Caption(gw), @"([\d.]+)\s*ms/frame"); if (cm.Success && double.TryParse(cm.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cms) && cms > 0) captionMs.Add(cms); }
                // For as long as the game is not in its world (compiling can take half an hour): no time window.
                if (ownKeys && deckSeen == null && worldSeen == null && timedFrom < 0 && secs >= 8 && (int)secs - lastPress >= 2)
                {
                    lastPress = (int)secs; ZWin.PressEnter(gw); if (moreKeys && pressed % 2 == 1) ZWin.PressKey(gw, 0x20, 0x39);
                    if (++pressed == 1) Event($"{r.Label}: the Test Lab presses Enter in the game's window every 2 s until the game is in its world");
                }
                // A game that does nothing before its world. Quiet (little CPU, nothing written, a still picture) for a minute:
                // Space is pressed as well. For 5 min: it is stuck on a menu; closed and run once more (the second try gets
                // 15 min, in case a slow build really is working). Its window dead and no CPU for a minute: frozen, the same.
                if (timedFrom < 0 && worldSeen == null && deckSeen == null && !r.Has("PREPARE=1"))
                {
                    double quiet = watch.QuietFor(), dead = watch.DeadFor(); int giveUp = 300 /* quiet is strict (no CPU, disk or picture change at all), so 5 min is never a slow load */; string stuck = null;
                    if (quiet >= 60 && !moreKeys && ownKeys) { moreKeys = true; Event($"{r.Label}: the game has done nothing for a minute ({(int)secs} s): the Test Lab presses Space as well as Enter"); }
                    if (dead >= 60) stuck = $"the game froze: its window stopped answering and it used no CPU for a minute ({(int)secs} s)";
                    else if (quiet >= giveUp) stuck = $"stuck on a menu: nothing loaded, compiled or moved for {giveUp / 60} min ({(int)secs} s)";
                    if (stuck != null) { SaveShot(pid, Lab.R(r.Label + "-shot-stuck.jpg")); watchSave(); if (stuck.StartsWith("the game froze")) Crash.Collect(Lab.R(r.Label + "-crash.txt"), r.Label, exe, r.Tree, started, new[] { Lab.R(r.Label + "-ztrx.err"), Lab.R(r.Label + "-ztrx.log") }, watch.Last, memLastPct); watch.Close(); U.KillGame(); why = stuck; Event($"{r.Label}: {stuck}; the game is closed"); break; }
                }
                ZWin.SetThreadExecutionState(3);   // (the PC and its screen stay awake while a game is tested: system + display required)
                // The window that was in front before the game opened gets the focus back (once).
                if (!focusBack && gw != IntPtr.Zero) { focusBack = true; if (prevFront != IntPtr.Zero && ZWin.IsWindow(prevFront)) ZWin.GiveFocus(prevFront); }
                // (the keyboard goes back to the person's window, but the game stays visible above it: covered, 96% of its
                //  frames never reached the screen and the recording showed one-second gaps, 12 Dec 2026. ONTOP=0: not kept above.)
                if (gw != IntPtr.Zero && !r.Has("ONTOP=0") && (int)secs % 10 == 0) ZWin.KeepOnTop(ZWin.Largest((uint)pid));   // (asked again each time: a build can open its game window after a first one)
                int every = byDeck && timedFrom < 0 ? 5 : 15;
                int tick = (int)(Math.Floor(secs / every) * every);
                if (tick >= 10 && shots.Add(tick))
                {
                    var sp = Lab.R($"{r.Label}-shot-t{tick:D4}.jpg"); SaveShot(pid, sp); if (File.Exists(sp)) watch.Shot(sp);
                    if (File.Exists(sp) && deckOk)
                    {
                        // While timed: still a view of the idle game? If not, the player was moved.
                        try
                        {
                            if (byDeck && timedFrom >= 0 && deckSeen != null && !touched && !LabDeck.InScene(sp, 0)) { touched = true; Event($"{r.Label}: the game left the benchmark's spot at {(int)secs} s (the player was moved): this run will be done again"); }
                            if (byDeck && deckSeen == null && timedFrom < 0 && LabDeck.IsDeck(sp, 0)) { deckSeen = secs; Event($"{r.Label}: on the deck at {(int)secs} s; timing in 5 s"); }
                        }
                        catch { }
                    }
                }
                if (byWorld && timedFrom < 0) r.Progress(worldSeen != null ? $"In the world: timing in {Math.Max(0, (int)(worldSeen.Value + worldWait - secs))} s" : $"The game is {watch.State} (game video memory {Math.Max(0, watch.Last?.Vram ?? 0) / 1024:0.0} GB)", 10 + 75 * Math.Min(1, secs / 300));
                // In the world: ready when nothing is being compiled any more (30 s in the world at least, so a full turn has been
                // seen). Still writing after 3 min: timed anyway, and the result says so.
                bool worldReady = false;
                if (worldSeen != null && timedFrom < 0)
                {
                    double inWorld = secs - worldSeen.Value; bool settled = watch.Settled(worldSeen.Value);
                    if (inWorld >= Math.Min(worldWait, 30) && settled) { worldReady = true; Event($"{r.Label}: nothing is being compiled {(int)inWorld} s after reaching the world: timing starts"); }
                    else if (inWorld >= Math.Max(worldWait, 180)) { worldReady = unsettled = true; Event($"{r.Label}: still writing to disk {(int)inWorld} s after reaching the world ({watch.MedianWrite(secs - 20, secs):0.0} MB/s): timed anyway"); }
                }
                if (timedFrom < 0 && (secs >= extAt || (deckSeen != null && secs >= deckSeen + 5) || worldReady))
                {
                    if (byDeck) SaveShot(pid, Lab.R(r.Label + "-deck.jpg"));
                    try { File.Delete(doneFile); } catch { }
                    // PIX's timing capture starts just before PresentMon (pixtool attaches to the game; a few seconds more
                    // than the timed seconds, as attaching takes a moment).
                    if (plan.Pix && Captures.MakeRoom(40L * (timedSecs + 5), r.Label, Event) is string noPix) { Event($"{r.Label}: no PIX capture: {noPix}"); plan.Pix = false; }
                    if (plan.Pix)
                    {
                        var pa = Helper.Request("pix", new[] { "start", r.Label, pid.ToString(), (timedSecs * 1000 + PixMarginMs).ToString() }, 15000);
                        pixOn = pa.StartsWith("ok "); Event($"{r.Label}: PIX timing capture {(pixOn ? "of the timed seconds started" : "not started: " + pa)}");
                    }
                    var a = Helper.Request("time", new[] { pid.ToString(), timedSecs.ToString(), r.Label }, 15000);
                    if (!a.StartsWith("ok")) { why = "not timed: " + a; Event($"{r.Label}: {why}"); break; }
                    secs = (DateTime.Now - started).TotalSeconds; timedFrom = (int)secs; timingStart = secs; facts.ExternalAt = timedFrom.ToString();
                    // (the timed window, for checks against the game's log and memory.csv: ab_summary)
                    try { U.Write(Lab.R(r.Label + "-timed.txt"), $"start_utc={DateTime.UtcNow:o}\r\nseconds={timedSecs}\r\nfrom_s={timedFrom}\r\n"); } catch { }
                    cpuA = CpuTimes();
                    tele = PcCounters.Start(pid, timedSecs, Lab.R(r.Label + "-telemetry.csv"), () => stop);
                    waitsT = PcCounters.StartWaits(pid, timedSecs, Lab.R(r.Label + "-thread-waits.csv"), () => stop);
                    // The card the game draws on (where its video memory is), and its readings once a second: nvidia-smi for an
                    // NVIDIA card (told which card), the Test Lab's own reader for any other (Gpu.cs), into one file of nvidia-smi's columns.
                    var card = Gpu.GameCard(pid); cardStop = false;
                    try { U.Write(Lab.R(r.Label + "-gpu-card.txt"), $"name={card?.Name}\r\nmaker={card?.Vendor}\r\ndriver={card?.DriverShown}\r\ndriver_windows={card?.Driver}\r\nluid={card?.Luid}\r\npci_bus={card?.Bus}\r\nvram_mb={Math.Round(card?.VramMb ?? 0)}\r\n"); } catch { }
                    var smi = Path.Combine(Environment.GetEnvironmentVariable("windir"), @"System32\nvidia-smi.exe");
                    bool readCard = plan.Smi || r.Has("DEEP=1");
                    if (readCard && card != null && card.Vendor != "nvidia")
                    {
                        cardRec = Gpu.Record(card, timedSecs + 5, r.Has("DEEP=1") ? 100 : 1000, Lab.R(r.Label + "-gpu.csv"), () => stop || cardStop);
                        Event($"{r.Label}: the game draws on {card.Name}: its readings from {(card.Vendor == "amd" ? "AMD's display library and Windows" : "Windows")}");
                    }
                    else if (File.Exists(smi) && readCard)
                    {
                        const string basic = "timestamp,power.draw,power.limit,temperature.gpu,clocks.gr,clocks.mem,utilization.gpu,utilization.memory,memory.used,memory.total,fan.speed,pstate";
                        bool deepSmi = r.Has("DEEP=1"); var extra = (deepSmi ? smiDeepFields : "") + string.Concat(smiLight.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Where(f => !(deepSmi ? smiDeepFields : "").Contains(f)).Select(f => "," + f));   // (DEEP=1: its extra fields, checked before the game started)
                        try
                        {
                            smiPid = LabProc.Start(smi, $"--query-gpu={basic}{extra} --format=csv,nounits -lms {(deepSmi ? 100 : 1000)}{(card != null && card.Vendor == "nvidia" && card.BusId != "" ? " --id=" + card.BusId : "")}", Lab.Results, Lab.R(r.Label + "-gpu.csv"), Lab.R(r.Label + "-gpu.err"));
                            AddTool(smiPid);
                        }
                        catch { }
                    }
                }
                if (timedFrom >= 0 && (File.Exists(doneFile) || secs > timingStart + timedSecs + 30))
                {
                    try { if (smiPid != 0) Process.GetProcessById(smiPid).Kill(); } catch { }
                    cardStop = true; cardRec?.Join(3000);
                    tele?.Join(8000); waitsT?.Join(3000);
                    facts.Background = Background(cpuA, timedSecs);
                    var endShot = Lab.R(r.Label + "-shot-end.jpg"); SaveShot(pid, endShot);
                    try { if (byDeck && deckSeen != null && deckOk && !touched && File.Exists(endShot) && !LabDeck.InScene(endShot, 0)) { touched = true; Event($"{r.Label}: the game was not at the benchmark's spot when the timing ended (the player was moved): this run will be done again"); } } catch { }
                    why = byDeck ? (deckSeen != null ? $"external: timed by PresentMon for {timedSecs} s from the deck ({timedFrom} s)" : $"external: timed by PresentMon from {timedFrom} s (the deck was not recognised)") : $"external: timed by PresentMon from {timedFrom} s";
                    // (runs with capture tools go on a leaderboard of their own: one per set of tools)
                    var setNow = RunTools.SetName(new[] { deep ? "Deep" : null, wprOn ? "WPR" : null, pixOn || pixGpu ? "PIX" : null, rgpSession != null ? "RGP" : null, r.Has("CARDTIMES=1") ? "Card times" : null });
                    if (setNow != "") why += $"; with {setNow} (its own leaderboard)";
                    var t = PmTable.Load(Lab.R(r.Label + "-presentmon.csv"));
                    ms = t == null ? new double[0] : Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).Where(v => v > 0).OrderBy(v => v).ToArray();
                    if (touched)
                    {
                        int redo = int.TryParse(r.Key("REDO"), out var rd) ? rd : 0;
                        if (redo < 2) Data.Enqueue($"a-redo-{r.Label}.txt", r.Lines.Where(l => !Regex.IsMatch(l, "^(REDO|FETCH)=")).Select(l => l == "LAUNCHER=capture" ? "LAUNCHER=1" : l).Concat(new[] { "REDO=" + (redo + 1) }));
                        why = "not counted: the player was moved during the timing" + (redo < 2 ? ", run again" : ""); ms = null;
                    }
                    else if (ms.Length == 0 && captionMs.Count >= Math.Max(8, timedSecs / 2))
                    {
                        ms = captionMs.OrderBy(v => v).ToArray();
                        try { File.WriteAllLines(Lab.R(r.Label + "-caption.csv"), new[] { "ms_per_frame_from_window_title" }.Concat(captionMs.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)))); } catch { }
                        why = $"external: timed from the game's window title for {timedSecs} s" + (deckSeen != null ? $" from the deck ({timedFrom} s)" : $" from {timedFrom} s") + " (PresentMon saw no frames: the PC is locked or its screen is off; one value a second, so lows are not comparable)";
                        Event($"{r.Label}: PresentMon saw no frames, so the game's own ms/frame from its window title is used ({captionMs.Count} values)");
                    }
                    else if (ms.Length == 0) why = "not timed: PresentMon recorded no frames (see " + r.Label + "-presentmon.err)";
                    // A start screen or menu, not the game: a flat 30 fps where the deck was never recognised, with next to nothing
                    // drawn (or, for a build whose title gives no draw count, nothing to say it was the game). Not counted.
                    if (ms != null && ms.Length > 0 && deckSeen == null && worldSeen == null)   // (a run the watch saw in the world is the game, whatever its frame rate)
                    {
                        double medMs = ms[ms.Length / 2]; double dmed = draws.Count > 0 ? draws.OrderBy(v => v).ElementAt(draws.Count / 2) : -1;
                        if (medMs >= 32.8 && medMs <= 33.9 && dmed < 500)
                        {
                            why = "not counted: this was a start screen or menu, not the game (a flat 30 fps" + (dmed >= 0 ? $" with {dmed:0} draws a frame" : ", and the deck was never seen") + ")";
                            Event($"{r.Label}: {why}"); ms = null;
                        }
                        else
                        {
                            // Also not the game: next to nothing drawn at any frame rate, faster than the run's own frame cap,
                            // or the card's memory far below what any build uses in the world.
                            double fpsMed = 1000.0 / medMs; string bad = null;
                            double cap = 0; foreach (var l in r.Lines) { var m = Regex.Match(l, @"^[A-Z0-9]+_(FRAME_RATE|FPS_CAP|FPS_LIMIT)=(\d+)$"); if (m.Success) cap = double.Parse(m.Groups[2].Value); }
                            double vram = -1;
                            try
                            {
                                var nv = Data.CardCsv(r.Label);
                                if (File.Exists(nv))
                                {
                                    var rows = File.ReadAllLines(nv); var head = rows.Length > 0 ? rows[0].Split(',').Select(h => h.Trim()).ToList() : null;
                                    int ci = head == null ? -1 : head.FindIndex(h => h.StartsWith("memory.used"));
                                    var vals = ci < 0 ? new List<double>() : rows.Skip(1).Select(x => x.Split(',')).Where(p => p.Length > ci && double.TryParse(p[ci].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)).Select(p => double.Parse(p[ci].Trim(), System.Globalization.CultureInfo.InvariantCulture)).OrderBy(v => v).ToList();
                                    if (vals.Count > 0) vram = vals[vals.Count / 2];
                                }
                            }
                            catch { }
                            if (dmed >= 0 && dmed < 500) bad = $"only {dmed:0} draws a frame";
                            else if (cap > 0 && fpsMed > cap * 1.05) bad = $"{fpsMed:0.0} fps, above its own {cap:0} fps cap";
                            else if (vram >= 0 && vram < 3000) bad = $"the graphics card held only {vram / 1024:0.0} GB";
                            if (bad != null)
                            {
                                why = $"not counted: this was a start screen or menu, not the game ({bad}, and the deck was never seen)";
                                Event($"{r.Label}: {why}"); ms = null;
                            }
                        }
                    }
                    // Shaders made while timed (the game was settled when the timing started, then wrote to disk again): the frame
            // times have compile hitches in them. Not counted, and run once more; a second time it is kept, with a note.
            if (ms != null && ms.Length > 0 && byWorld && timedFrom >= 0)
            {
                double wr = watch.MedianWrite(timingStart, timingStart + timedSecs);
                if (unsettled) why += $" (still writing to disk when timed, {wr:0.0} MB/s: shaders may have been compiled)";
                else if (wr >= GameWatch.CompileWrite)
                {
                    int redo = int.TryParse(r.Key("REDO"), out var rd2) ? rd2 : 0;
                    if (redo < 1) { Data.Enqueue($"a-redo-{r.Label}.txt", r.Lines.Where(l => !Regex.IsMatch(l, "^(REDO|FETCH)=")).Select(l => l == "LAUNCHER=capture" ? "LAUNCHER=1" : l).Concat(new[] { "REDO=" + (redo + 1) })); why = $"not counted: shaders were compiled while timed ({wr:0.0} MB/s written to disk), run again"; Event($"{r.Label}: {why}"); ms = null; }
                    else why += $" (wrote {wr:0.0} MB/s to disk while timed, a second time: kept)";
                }
            }
            // A broken picture (a flat wash of one colour, or black): next to no detail in the pictures taken while
                    // timed. A real scene has a neighbour-to-neighbour difference of 3+; a broken one under 1.5. Not counted.
                    if (ms != null && ms.Length > 0 && timedFrom >= 0)
                    {
                        try
                        {
                            var det = Directory.GetFiles(Lab.Results, r.Label + "-shot-t*.jpg").Select(p => new { p, t = int.TryParse(Regex.Match(Path.GetFileName(p), @"-t(\d+)\.jpg$").Groups[1].Value, out var tt) ? tt : -1 })
                                .Where(x => x.t >= timedFrom).Select(x => PictureDetail(x.p)).Where(v => v >= 0).OrderBy(v => v).ToList();
                            if (det.Count > 0 && det[det.Count / 2] < 1.5)
                            {
                                why = $"not counted: the picture was broken while timed (flat or black, detail {det[det.Count / 2]:0.0} where a real scene has 3+): look at the pictures";
                                Event($"{r.Label}: {why}"); ms = null;
                            }
                        }
                        catch { }
                    }
                    break;
                }
                if (secs >= limit && timedFrom < 0)   // (never in the middle of the timed seconds: that part ends by itself)
                {
                    // Queued by an agent (FROM=agent): MAXSECONDS is not a wall while the game is still working. Past it, the run goes
                    // on as long as the game is making shaders and ends once it has made none for 5 min in a row (a slow first start
                    // was cut at 90 min while still compiling, 12 Dec 2026). Making shaders = a file in its shader caches was written
                    // in the last few seconds (CacheWatch). Not the CPU alone: a start screen stuck for good kept 1.6 threads busy
                    // (LMB 0.4.1, 14 Dec 2026), as much as a slow compile. When no cache folder can be watched: GameWatch's state.
                    // Queued by hand: the limit as before. The stuck and frozen checks above apply either way.
                    if (agentRun && cacheWatch.Watching) { var q = cacheWatch.QuietSeconds; if (q != null) pastLimitBusy = Math.Max(pastLimitBusy, secs - q.Value); }
                    else if (agentRun && (watch.State == "compiling" || watch.State.EndsWith("still compiling"))) pastLimitBusy = secs;
                    if (agentRun && !pastLimitNoted) { pastLimitNoted = true; Event($"{r.Label}: past its {limit} s limit; queued by an agent, so it goes on while the game is still " + (cacheWatch.Watching ? "making shaders (files written in its shader caches)" : "compiling")); }
                    if (!agentRun || secs - Math.Max(pastLimitBusy, limit) >= 300)
                    {
                        if (agentRun) why = $"stopped after {(int)secs} s: past its {limit} s limit and " + (cacheWatch.Watching ? "no shader made for 5 min (its shader caches unchanged)" : "not compiling for 5 min");
                        SaveShot(pid, Lab.R(r.Label + "-shot-end.jpg")); break;
                    }
                }
            }
            }
            finally { watchSave(); watch.Close(); cacheWatch.Dispose(); }
            { var went = GameWatch.Summary(watchRows); if (went != null) Event($"{r.Label}: how it went: {went}"); }
            // PIXGPU=1: one frame of everything the game asked of the card (every draw, pass and resource), after the timed seconds.
            // PIX's capture key (F11) is pressed with the game's window in front for a moment.
            if (pixGpu && LabProc.Alive(pid))
            {
                r.Progress("Taking the PIX graphics capture", 98);
                // (tried 12 Dec 2026: PIX does not see a key posted to the window, only a real press with the game in front)
                var gh = ZWin.Largest((uint)pid); var wasFront = ZWin.GetForegroundWindow(); if (wasFront != gh) { ZWin.GiveFocus(gh); Sleep(500); }
                // (a real key press goes to whatever is in front: never to the person's own window)
                if (ZWin.GetForegroundWindow() != gh) Event($"{r.Label}: no PIX graphics capture: Windows did not bring the game to the front, so F11 was not pressed");
                else { ZWin.TapKey(0x7A); Sleep(1000); if (wasFront != gh && wasFront != IntPtr.Zero) ZWin.GiveFocus(wasFront); for (int i = 0; i < 45 && LabProc.Alive(pid); i++) Sleep(1000); }
            }
            // RGP=1: one frame, after the timed seconds (the timed numbers never pay for the capture itself).
            if (rgpSession != null)
            {
                if (timedFrom >= 0 && LabProc.Alive(pid))
                {
                    r.Progress("Taking the Radeon GPU Profiler capture", 98);
                    var res = Rgp.Capture(rgpSession, () => LabProc.Alive(pid)); rgpOn = res == "saved";
                    Event($"{r.Label}: Radeon GPU Profiler capture {(rgpOn ? $"saved: {r.Label}.rgp ({new FileInfo(rgpSession.Output).Length / 1048576} MB)" : "not saved: " + res + $" (see {r.Label}-rgp.log)")}");
                }
                Rgp.Stop(rgpSession);
            }
            // AFTER=<seconds> (1 = 10 s): a diagnostic recording made after the timed seconds, while the game still runs, so
            // the timed numbers never pay for it. Windows' own recorder (CPU, card, disk: any card) and PIX when it is
            // on this PC: <run>-after-wpr.etl and <run>-after.wpix. Any step that fails is said and the run goes on.
            if (int.TryParse(r.Key("AFTER"), out var afterSecs) && afterSecs > 0 && timedFrom >= 0 && LabProc.Alive(pid))
            {
                afterSecs = afterSecs == 1 ? 10 : Math.Min(afterSecs, 60); r.Progress("Recording for diagnosis, after the timed seconds", 98);
                try
                {
                    if (Captures.MakeRoom(185L * afterSecs, r.Label, Event) is string noAfter) throw new Exception("not recorded after the timed seconds: " + noAfter);   // about 150 MB a second for Windows' recorder and 35 for PIX, as measured
                    var ws = Helper.Request("wpr", new[] { "start", r.Label + "-after", "CPU,GPU,DiskIO" }, 130000); bool wOn = ws.StartsWith("ok");
                    bool pOn = false; if (Tools.PixTool() != null) pOn = Helper.Request("pix", new[] { "start", r.Label + "-after", pid.ToString(), (afterSecs * 1000).ToString() }, 15000).StartsWith("ok ");
                    for (int i = 0; i < afterSecs && LabProc.Alive(pid); i++) Sleep(1000);
                    string wsaved = "not started: " + ws; if (wOn) { var a = Helper.Request("wpr", new[] { "stop", r.Label + "-after", "etl-only" }, 660000); wsaved = a.StartsWith("ok") ? $"{r.Label}-after-wpr.etl ({long.Parse(a.Substring(3)) / 1048576} MB)" : "not saved: " + a; }
                    if (pOn) for (int i = 0; i < 120 && !File.Exists(Lab.R(r.Label + "-after-pix.done")) && LabProc.Alive(pid); i++) Sleep(1000);
                    AfterReadout(r.Label, exe, r.Tree);
                    Event($"{r.Label}: recorded {afterSecs} s after the timed seconds. Windows recorder: {wsaved}. PIX: {(Tools.PixTool() == null ? "not on this PC" : File.Exists(Lab.R(r.Label + "-after.wpix")) ? r.Label + "-after.wpix" : "not saved (see " + r.Label + "-after-pix.log)")}");
                }
                catch (Exception e) { Event($"{r.Label}: the recording after the timed seconds failed ({e.Message}); the run's result is not affected"); }
            }
            try { if (smiPid != 0) Process.GetProcessById(smiPid).Kill(); } catch { }
            cardStop = true;
            // pixtool turns its recording into a .wpix after its seconds are over (waited for here up to 3 minutes while
            // the game still runs, then after the game is closed).
            var pixDone = Lab.R(r.Label + "-pix.done");
            if (pixOn) { r.Progress("Saving the PIX capture", 99); for (int i = 0; i < 180 && !File.Exists(pixDone) && LabProc.Alive(pid); i++) Sleep(1000); }
            U.KillGame();
            if (pixGpu) Event($"{r.Label}: PIX graphics capture {PixGpuSave(r.Label, pixGpuTool)}");
            if (pixOn)
            {
                for (int i = 0; i < 600 && !File.Exists(pixDone); i++) Sleep(1000);
                var wpix = Lab.R(r.Label + ".wpix"); pixOn = File.Exists(wpix);
                Event($"{r.Label}: PIX timing capture {(pixOn ? $"saved: {r.Label}.wpix ({new FileInfo(wpix).Length / 1048576} MB)" : $"not saved (see {r.Label}-pix.log and -pix.err)")}");
            }
            if (wprOn)
            {
                r.Progress("Saving the WPR trace", 99);
                var a = Helper.Request("wpr", new[] { "stop", r.Label }, 1560000);
                Event($"{r.Label}: WPR trace {(a.StartsWith("ok") ? $"saved: {r.Label}-wpr.etl ({long.Parse(a.Substring(3)) / 1048576} MB)" : "not saved: " + a)}");
            }

            // 6. Results.
            // (what the run really had: a capture that did not start cost nothing, so it is not in the run's set of tools)
            WriteTools(r, plan, deep, wprOn, pixOn || pixGpu, rgpOn);
            facts.ToolSet = RunTools.Of(r.Label); facts.ToolLines = U.Lines(Lab.R(r.Label + "-tools.txt")).ToArray();
            if (ms != null && ms.Length > 0)
            {
                double med = ms[ms.Length / 2];
                // (generated frames are not a result: the run is kept, on a list of its own, and says why)
                var gen = FrameGen.Check(r.Label); if (gen != null) { why += "; frame generation was on: not counted"; Event($"{r.Label}: frame generation was on ({gen}). The run is not counted among real results. Set the build's frame generation switch to off in the queue file"); RunTools.ResetCache(); }
                U.Append(Lab.R("summary.csv"), $"{r.Label},{DateTime.Now:HH:mm},0,{U.F(Math.Round(1000 / med, 1), "0.#")},{U.F(Math.Round(med, 1), "0.#")},{U.F(Math.Round(ms[ms.Length - 1], 1), "0.#")},,,,,,{why.Replace(',', ';')}");
            }
            // The loading pictures of a timed run go (the deck, the timed ones and the end are kept).
            if (timedFrom >= 0 && File.Exists(Lab.R(r.Label + "-deck.jpg")))
                foreach (var t in shots.Where(t => t < timedFrom)) { try { File.Delete(Lab.R($"{r.Label}-shot-t{t:D4}.jpg")); } catch { } }
            try { if (memRows.Count > 1) File.WriteAllLines(Lab.R(r.Label + "-memory.csv"), memRows); } catch { }
            facts.Stage = new[] { "started, no window", "window opened, nothing drawn", "start screens or loading", "in the world", "on the deck", "on the deck and timed" }[stage];
            facts.StageTimes = string.Join(", ", new[] { "", "window", "first picture", "in the world", "on the deck", "timing" }.Select((nm, i) => i > 0 && i <= stage ? $"{nm} at {stageAt[i]:0} s" : null).Where(x => x != null));
            try { string cd = env.TryGetValue("VICTORY_CACHE_DIR", out var cdx) && Directory.Exists(cdx) ? cdx : cacheDir; if (Directory.Exists(cd)) { var fi = new DirectoryInfo(cd).GetFiles("*", SearchOption.AllDirectories); long c1 = fi.Sum(x => x.Length); facts.Cache = $"{c1 / 1048576.0:0} MB in {fi.Length} files at the end" + (cd == cacheDir ? $"; this run added {(c1 - cache0) / 1048576.0:0.#} MB and {fi.Length - cacheN0} files" : "") + $" ({cd})"; } } catch { }
            try { var dcd = Gpu.DriverCacheDirs(dcCard); if (dcd.Length > 0) { long dc1 = Gpu.DriverCacheBytes(dcCard); facts.Cache = (facts.Cache ?? "") + (string.IsNullOrEmpty(facts.Cache) ? "" : "; ") + $"{Gpu.MakerName(dcCard)} driver's own shader cache: {dc1 / 1048576.0:0} MB, this run added {(dc1 - dc0) / 1048576.0:0.#} MB ({string.Join(", ", dcd)})"; } } catch { }
            if (memRows.Count > 1) facts.Memory = $"game {memGamePeak / 1024:0.0} GB committed at most; Windows {memSysPeak / 1024:0.0} of {memLimit / 1024:0.0} GB committed at most ({(memLimit > 0 ? 100 * memSysPeak / memLimit : 0):0}%)";
            // The game closed by itself before it was timed (often a crash while loading that does not come back on the
            // next try): run it once more. Not for Play, a fixed-length run or a test that is a retry already.
            bool failedEarly = timedFrom < 0 && !r.Has("PREPARE=1") && (why.StartsWith("the game closed by itself") || why.StartsWith("the game froze") || why.StartsWith("stuck on a menu") || (why.StartsWith("stopped after") && byWorld && worldSeen == null));
            if (failedEarly && r.Has("RETRY=1")) SetAside(r, exe, why);
            if (failedEarly && !r.Has("RETRY=1"))
            {
                Data.Enqueue($"a-retry-{r.Label}.txt", r.Lines.Where(l => !Regex.IsMatch(l, "^(RETRY|FETCH)=")).Select(l => l == "LAUNCHER=capture" ? "LAUNCHER=1" : l).Concat(new[] { "RETRY=1" }));
                why += "; run once more"; Event($"{r.Label}: the game did not get as far as being timed: it is run once more");
            }
            facts.Result = $"done ({why}, {DateTime.Now - r.Start:mm\\:ss} in all)";
            Event($"done: {r.Label} ({why})");
            return facts;
        }

        // ---------------- the tools of a run ----------------
        class ToolPlan { public bool Pix, Smi, Rgp; public string Wpr = ""; public Dictionary<string, string> Why = new Dictionary<string, string>(); }
        // A Radeon GPU Profiler capture of one frame: room kept for it (instruction tracing off; AMD's default trace buffers).
        const long RgpMb = 1024;
        // PIX's capture runs this much longer than the timed seconds (pixtool attaches first, which takes a moment).
        const int PixMarginMs = 5000;
        // Each usable tool on or off for this run, and why: the queue file's own key wins; without one, Settings (ToolOn.<id>),
        // unless the file has TOOLS=0 (then the defaults: nvidia-smi on, every capture off). PIX is checked for being on
        // this PC before the game starts.
        // (NVIDIA Nsight Systems was tried for 1.2 and left out: on the test PC its report never finished saving.)
        static ToolPlan PlanTools(Run r)
        {
            var p = new ToolPlan(); bool settings = !r.Has("TOOLS=0");
            string from(string id) => settings ? $"Settings (ToolOn.{id}={(RunTools.On(id) ? 1 : 0)})" : "the default (TOOLS=0: Settings not used)";
            bool global(string id) => settings ? RunTools.On(id) : RunTools.Default(id);
            Func<string, string> val = k => r.Key(k)?.Trim();

            // WPR
            if (val("WPR") != null) { p.Wpr = val("WPR") == "0" ? "" : val("WPR"); p.Why["wpr"] = (p.Wpr != "" ? "on" : "off") + " (queue file)"; }
            else { p.Wpr = global("wpr") ? RunTools.WprProfiles : ""; p.Why["wpr"] = (p.Wpr != "" ? "on" : "off") + " (" + from("wpr") + ")"; }
            // PIX, nvidia-smi
            Action<string, string, Action<bool>> one = (key, id, set) =>
            {
                bool on; string why;
                if (val(key) != null) { on = val(key) != "0" && val(key) != ""; why = "queue file"; } else { on = global(id); why = from(id); }
                set(on); p.Why[id] = (on ? "on" : "off") + " (" + why + ")";
            };
            one("PIX", "pix", v => p.Pix = v); one("NVSMI", "nvidia-smi", v => p.Smi = v); one("RGP", "rgp", v => p.Rgp = v);
            if (r.Has("DEEP=1") && !p.Smi) { p.Smi = true; p.Why["nvidia-smi"] = "on (DEEP=1: every field, 10 times a second)"; }
            // A capture that is not on this PC is left out here, before the game's exe is chosen: such a run is then what it
            // would be without it.
            if (p.Rgp && Rgp.Cli() == null) { p.Rgp = false; p.Why["rgp"] = "off (Radeon GPU Profiler is not on this PC)"; Event($"{r.Label}: an AMD Radeon GPU Profiler capture was asked for, but AMD's tools are not on this PC (Settings > All tools > Get it): run without it"); }
            if (p.Rgp && !Rgp.CardIsAmd()) { p.Rgp = false; p.Why["rgp"] = "off (the game's card is not AMD's)"; Event($"{r.Label}: an AMD Radeon GPU Profiler capture was asked for, but the card games draw on here is not AMD's: run without it"); }
            if (p.Pix && Tools.PixTool() == null) { p.Pix = false; p.Why["pix"] = "off (PIX is not on this PC)"; Event($"{r.Label}: a PIX capture was asked for, but PIX is not on this PC (Settings > All tools > Get it): run without it"); }
            return p;
        }
        // Results\Internal\<run>-tools.txt: the run's set of capture tools (its leaderboard), each tool on or off and why.
        static void WriteTools(Run r, ToolPlan p, bool deep, bool wpr, bool pix, bool rgp)
        {
            var set = RunTools.SetName(new[] { deep ? "Deep" : null, wpr ? "WPR" : null, pix ? "PIX" : null, rgp ? "RGP" : null });
            Func<string, bool, string> line = (id, on) => { var w = p.Why.TryGetValue(id, out var x) ? x : ""; var why = Regex.Match(w, @"\((.*)\)$").Groups[1].Value; if (w.StartsWith("on") && !on) why += "; asked for, but it did not run: see the events"; return $"{id}={(on ? "on" : "off")}" + (why != "" ? $" ({why})" : ""); };
            var lines = new List<string> { "set=" + set, "presentmon=on (always)", line("nvidia-smi", p.Smi), line("wpr", wpr), line("pix", pix), line("rgp", rgp) };
            if (wpr) lines.Add("wpr_profiles=" + p.Wpr);
            try { U.Write(Lab.R(r.Label + "-tools.txt"), string.Join("\r\n", lines) + "\r\n"); } catch { }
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
                AddTool(p.Id);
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
                    bool first = !Engine.All.Any(en => en.Package != null && File.Exists(en.Built(tree, targetDir)));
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

        // The first source file (.rs, .toml, Cargo.lock, build.rs) newer than this built exe, or null.
        static string ChangedSince(string tree, string exe)
        {
            try
            {
                var built = File.GetLastWriteTimeUtc(exe);
                var files = new[] { "src", "crates", "apps", "xtask" }.Select(d => Path.Combine(tree, d)).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".rs") || f.EndsWith(".toml")))
                    .Concat(new[] { "Cargo.toml", "Cargo.lock", "build.rs", "rust-toolchain.toml" }.Select(f => Path.Combine(tree, f)).Where(File.Exists));
                return files.FirstOrDefault(f => File.GetLastWriteTimeUtc(f) > built);
            }
            catch { return null; }
        }

        // FETCH=<link>: a GitHub repo page, a branch (/tree/<branch>), a release page, or a direct link to
        // a .zip or a victory.exe, downloaded into the build's folder. Its target folder is kept.
        static void Fetch(string url, string dest, Run r)
        {
            r.Progress("Downloading the build", 1);
            string u = url.Trim().Trim('"'), get = u, commit = "";
            var m = Regex.Match(u, @"^https?://github\.com/([^/]+)/([^/#?]+?)(?:\.git)?/releases(?:/tag/([^/#?]+)|/(latest))?/?$");   // (/releases alone: the newest release)
            var m2 = Regex.Match(u, @"^https?://github\.com/([^/]+)/([^/#?]+?)(?:\.git)?(?:/tree/(.+?))?/?$");
            if (m.Success)
            {
                string o = m.Groups[1].Value, rp = m.Groups[2].Value;
                var rel = Json.Parse(Net.Get(!m.Groups[3].Success ? $"https://api.github.com/repos/{o}/{rp}/releases/latest" : $"https://api.github.com/repos/{o}/{rp}/releases/tags/{m.Groups[3].Value}"));
                // The build's .zip (or .exe): of several, the one for this PC's graphics card and Windows, never sources or symbols.
                var assets = Json.L(rel, "assets").Select(a => new { N = Json.S(a, "name") ?? "", U = Json.S(a, "browser_download_url") }).ToList();
                // (the maker of the card games draw on, from its PCI id: on a PC with two cards, not the other one)
                string vendor = ""; try { vendor = Gpu.Main()?.Vendor ?? ""; } catch { } if (vendor != "nvidia" && vendor != "amd" && vendor != "intel") vendor = "";
                int score(string n)
                {
                    n = n.ToLowerInvariant(); int s = 0;
                    if (Regex.IsMatch(n, @"source|\bsrc\b|symbol|pdb|debug")) s -= 100;
                    if (Regex.IsMatch(n, @"linux|macos|\bmac\b|darwin|android")) s -= 50;
                    // (the maker as a word of its own: "amd64" is any 64-bit PC, not an AMD card)
                    foreach (var v in new[] { "nvidia", "amd", "intel" }) if (Regex.IsMatch(n, $@"(?<![a-z]){v}(?![a-z0-9])") || (v == "amd" && Regex.IsMatch(n, @"(?<![a-z])radeon(?![a-z])"))) s += v == vendor ? 20 : -20;
                    if (Regex.IsMatch(n, @"win|x64|x86_64")) s += 5;
                    return s;
                }
                var asset = assets.Where(a => Regex.IsMatch(a.N, @"\.(zip|exe)$", RegexOptions.IgnoreCase)).OrderByDescending(a => score(a.N)).FirstOrDefault();
                if (asset == null && assets.Any(a => Regex.IsMatch(a.N, @"\.(7z|rar)$", RegexOptions.IgnoreCase)))
                    throw new Exception($"this release has its build as {assets.First(a => Regex.IsMatch(a.N, @"\.(7z|rar)$", RegexOptions.IgnoreCase)).N}, and the Test Lab can only unpack .zip. Unpack it yourself, then add its folder");
                get = asset != null ? asset.U : Json.S(rel, "zipball_url");
                if (asset != null) r.Progress("Downloading " + asset.N, 1);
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
            var file = Path.Combine(tmp, "download.bin"); Net.DownloadBuild(get, file);
            Check();
            byte[] head = new byte[2]; using (var fs = File.OpenRead(file)) fs.Read(head, 0, 2);
            bool isExe = head[0] == 0x4D && head[1] == 0x5A, isZip = head[0] == 0x50 && head[1] == 0x4B;
            if ((head[0] == 0x37 && head[1] == 0x7A) || (head[0] == 0x52 && head[1] == 0x61)) { try { Directory.Delete(tmp, true); } catch { } throw new Exception("the link gave a .7z or .rar file, and the Test Lab can only unpack .zip. Unpack it yourself, then add its folder"); }
            // (Checked before the build's folder is touched: a link to a web page leaves nothing behind.)
            if (!isExe && !isZip) { try { Directory.Delete(tmp, true); } catch { } throw new Exception("the link gave a web page, not a build (.zip or .exe). Use the GitHub page of the release, or the link of its .zip"); }
            // (unpacked first, beside it: a cut-off or broken zip fails here, while the build that was there is still whole)
            string x = null; if (isZip) { r.Progress("Unpacking the build", 2); x = Path.Combine(tmp, "x"); try { ZipFile.ExtractToDirectory(file, x); } catch { try { Directory.Delete(tmp, true); } catch { } throw; } }
            string keep = null;
            if (Directory.Exists(Path.Combine(dest, "target"))) { keep = Path.Combine(tmp, "target-kept"); Directory.Move(Path.Combine(dest, "target"), keep); }
            try
            {
                if (Directory.Exists(dest)) Directory.Delete(dest, true);
                Directory.CreateDirectory(dest);
                if (isExe)
                {
                    // (named as in the link, vodka.exe stays vodka.exe: the name and its contents say which fork it is)
                    string name = ""; try { name = Path.GetFileName(new Uri(get).AbsolutePath); } catch { }
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = "victory.exe";
                    File.Move(file, Path.Combine(dest, name));
                }
                else
                {
                    var root = x; var dirs = Directory.GetDirectories(root);
                    if (dirs.Length == 1 && Directory.GetFiles(root).Length == 0) root = dirs[0];
                    foreach (var d in Directory.GetDirectories(root)) Directory.Move(d, Path.Combine(dest, Path.GetFileName(d)));
                    foreach (var f in Directory.GetFiles(root)) File.Move(f, Path.Combine(dest, Path.GetFileName(f)));
                }
            }
            // (it failed while unpacking or was stopped: the kept build output goes back, never left behind in Tools\Downloads)
            catch { if (keep != null) { try { Directory.CreateDirectory(dest); if (!Directory.Exists(Path.Combine(dest, "target"))) Directory.Move(keep, Path.Combine(dest, "target")); } catch { } } throw; }
            if (keep != null) Directory.Move(keep, Path.Combine(dest, "target"));
            try { Directory.Delete(tmp, true); } catch { }
            U.Write(Path.Combine(dest, "downloaded-from.txt"), $"link: {u}\r\ncommit: {commit}\r\ndownloaded: {DateTime.Now:s}\r\n");
            if (m2.Success) { try { FetchNested(m2.Groups[1].Value, m2.Groups[2].Value, commit.Split(' ')[0], dest, r); } catch (StopRunner) { throw; } catch (Exception e) { Event($"{r.Label}: a project nested in this one could not be downloaded ({e.Message})"); } }
        }

        // Projects nested inside the downloaded one (git submodules, listed in .gitmodules): a plain download leaves their
        // folders empty. Each is downloaded at the commit the outer project pins (GitHub only, one level).
        static void FetchNested(string owner, string repo, string sha, string dest, Run r)
        {
            var gm = Path.Combine(dest, ".gitmodules"); if (!File.Exists(gm)) return;
            string path = null;
            foreach (var raw in U.Lines(gm).Concat(new[] { "[end]" }))
            {
                var l = raw.Trim();
                var mp = Regex.Match(l, @"^path\s*=\s*(.+)$"); if (mp.Success) { path = mp.Groups[1].Value.Trim(); continue; }
                var mu = Regex.Match(l, @"^url\s*=\s*https?://github\.com/([^/]+)/([^/\s]+?)(?:\.git)?/?$");
                if (!mu.Success || path == null) continue;
                var into = Path.Combine(dest, path.Replace('/', '\\')); var rel = path; path = null;
                if (!Path.GetFullPath(into).StartsWith(Path.GetFullPath(dest) + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(into) && Directory.EnumerateFileSystemEntries(into).Any()) continue;
                string pin = "";
                try { if (sha != "") pin = Json.S(Json.Parse(Net.Get($"https://api.github.com/repos/{owner}/{repo}/contents/{rel}?ref={sha}")), "sha") ?? ""; } catch { }
                r.Progress("Downloading a project nested in this one: " + rel, 2);
                var tmp = Path.Combine(Lab.Tools, "Downloads", "nested-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);
                var file = Path.Combine(tmp, "download.bin");
                Net.DownloadBuild(pin != "" ? $"https://codeload.github.com/{mu.Groups[1].Value}/{mu.Groups[2].Value}/zip/{pin}" : $"https://github.com/{mu.Groups[1].Value}/{mu.Groups[2].Value}/archive/HEAD.zip", file);
                Check();
                var x = Path.Combine(tmp, "x"); ZipFile.ExtractToDirectory(file, x);
                var root = x; var dirs = Directory.GetDirectories(root); if (dirs.Length == 1 && Directory.GetFiles(root).Length == 0) root = dirs[0];
                Directory.CreateDirectory(into);
                foreach (var d in Directory.GetDirectories(root)) Directory.Move(d, Path.Combine(into, Path.GetFileName(d)));
                foreach (var f in Directory.GetFiles(root)) File.Move(f, Path.Combine(into, Path.GetFileName(f)));
                try { Directory.Delete(tmp, true); } catch { }
                Event($"{r.Label}: downloaded the nested project {rel}" + (pin != "" ? " at the commit this build pins" : " (latest: the pinned commit could not be read)"));
            }
        }

        // A build pack's extra steps: only the verbs listed in Packs.cs, only inside the build's folder and a scratch folder.
        static bool PackSteps(Engine eng, Run r, string buildLog)
        {
            var build = Path.GetFullPath(r.Tree).TrimEnd('\\'); var work = Path.Combine(Lab.Tools, "pw", eng.Name);
            var vars = new Dictionary<string, string> { ["build"] = build, ["work"] = work };
            Func<string, string> fill = s => Regex.Replace(s, @"\{(\w+)\}", m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
            Func<string, string> inside = p =>
            {
                var full = Path.GetFullPath(fill(p));
                if (!(full + "\\").StartsWith(build + "\\", StringComparison.OrdinalIgnoreCase) && !(full + "\\").StartsWith(work + "\\", StringComparison.OrdinalIgnoreCase)) throw new Exception("a step's path leaves the build's folder: " + p);
                return full;
            };
            int n = 0;
            foreach (var step in eng.Steps)
            {
                Check(); n++;
                var a = Regex.Matches(step, "\"([^\"]*)\"|(\\S+)").Cast<Match>().Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToArray();
                if (a.Length == 0) continue;
                U.Append(buildLog, $"\r\n[build pack {eng.Name}, step {n}] {step}\r\n");
                r.Progress($"{eng.Shown}: build step {n} of {eng.Steps.Length} ({a[0].Replace('_', ' ')})", 4);
                switch (a[0])
                {
                    case "skip_if_exists": if (File.Exists(inside(a[1]))) { U.Append(buildLog, "already there: nothing to do\r\n"); return true; } break;
                    case "read":
                    {
                        var m = Regex.Match(File.ReadAllText(inside(a[1])), string.Join(" ", a.Skip(3)));
                        if (!m.Success || !Regex.IsMatch(m.Groups[1].Value, @"^[\w.\-/]{1,80}$")) throw new Exception("could not read " + a[2] + " from " + a[1]);
                        vars[a[2]] = m.Groups[1].Value; break;
                    }
                    case "github_zip":
                    {
                        var repo = fill(a[1]); var at = fill(a[2]); var dir = inside(a[3]);
                        if (!Regex.IsMatch(repo, @"^[\w.-]+/[\w.-]+$") || !Regex.IsMatch(at, @"^[\w.\-/]{1,80}$")) throw new Exception("not a GitHub project or version: " + repo + " " + at);
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                        var tmp = Path.Combine(work, "dl"); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); Directory.CreateDirectory(tmp);
                        Net.DownloadBuild($"https://codeload.github.com/{repo}/zip/{at}", Path.Combine(tmp, "d.zip")); Check();
                        ZipFile.ExtractToDirectory(Path.Combine(tmp, "d.zip"), Path.Combine(tmp, "x"));
                        var root = Path.Combine(tmp, "x"); var ds = Directory.GetDirectories(root); if (ds.Length == 1 && Directory.GetFiles(root).Length == 0) root = ds[0];
                        Directory.CreateDirectory(Path.GetDirectoryName(dir)); Directory.Move(root, dir); try { Directory.Delete(tmp, true); } catch { }
                        break;
                    }
                    case "git_apply":
                    {
                        var dir = inside(a[1]); var patches = Directory.GetFiles(inside(a[2]), "*.patch").OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal).ToArray();
                        var git = Packs.Git(s => r.Progress(s, 4));
                        foreach (var p in patches)
                        {
                            Check();
                            var psi = new ProcessStartInfo(git, "-c core.autocrlf=false apply --whitespace=nowarn \"" + p + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = dir };
                            using (var pr = Process.Start(psi)) { var err = pr.StandardError.ReadToEnd(); pr.StandardOutput.ReadToEnd(); pr.WaitForExit(); U.Append(buildLog, Path.GetFileName(p) + (pr.ExitCode == 0 ? ": applied\r\n" : ": FAILED\r\n" + err + "\r\n")); if (pr.ExitCode != 0) throw new Exception("the patch " + Path.GetFileName(p) + " does not apply"); }
                        }
                        break;
                    }
                    case "copy_dir": MainUi.CopyDir(inside(a[1]), inside(a[2])); break;
                    case "copy_file": { var to = inside(a[2]); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(inside(a[1]), to, true); break; }
                    case "cargo":
                    {
                        var dir = inside(a[1]);
                        if (!Toolchain.Ensure(s => r.Progress(s, 3), Event, false, false, false)) throw new Exception("Rust could not be installed");
                        Toolchain.RustFor(dir);
                        var log2 = buildLog + ".pack"; int code = Cargo(string.Join(" ", a.Skip(2).Select(fill)), dir, null, log2, r);
                        try { U.Append(buildLog, U.Read(log2)); File.Delete(log2); } catch { }
                        if (code != 0) throw new Exception("compiling failed");
                        break;
                    }
                    default: throw new Exception("a step this Test Lab does not know: " + a[0] + " (a newer Test Lab may be needed)");
                }
            }
            return true;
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

        // DEEP=1: nvidia-smi's extra fields (SM and video clocks, the PCIe link, why clocks are held back, encoder/decoder
        // use) that this driver gives, as ",a,b,...". Each is asked once on its own (a driver that does not know one refuses
        // the whole query): up to nine short nvidia-smi starts, so this is done before the game starts, never while it is timed.
        // Fields every timed run records next to the basic ones, when this driver's nvidia-smi gives them: why the card
        // slowed itself (power, heat) and its PCIe link. Checked once per driver version (a few short nvidia-smi starts,
        // before any game starts) and remembered; one value a second, so nothing is added inside the timed path.
        static string LightSmiFields()
        {
            try
            {
                var smi = Path.Combine(Environment.GetEnvironmentVariable("windir") ?? @"C:\Windows", @"System32\nvidia-smi.exe");
                if (!File.Exists(smi)) return "";
                var drv = (U.Run(smi, "--query-gpu=driver_version --format=csv,noheader", null, 8000) ?? "").Trim();
                if (drv == "") return "";
                var key = "SmiLight:" + drv; var known = Lab.Get(key, null); if (known != null) return known;
                var ok = new List<string>(); string reasons = null;
                foreach (var f in new[] { "clocks_event_reasons.active", "clocks_throttle_reasons.active" })
                { var o = U.Run(smi, $"--query-gpu={f} --format=csv,noheader", null, 8000) ?? ""; if (Regex.IsMatch(o.Trim(), "^0x[0-9a-fA-F]+")) { reasons = f; break; } }
                if (reasons != null) ok.Add(reasons);
                foreach (var f in new[] { "pcie.link.gen.current", "pcie.link.width.current", "pcie.link.gen.max", "pcie.link.width.max" })
                { var o = (U.Run(smi, $"--query-gpu={f} --format=csv,noheader", null, 8000) ?? "").Trim(); if (Regex.IsMatch(o, @"^\d+$")) ok.Add(f); }
                var s = string.Join(",", ok); Lab.Set(key, s); return s;
            }
            catch { return ""; }
        }
        static string DeepSmiFields(Run r)
        {
            const string more = "clocks.sm,clocks.video,pcie.link.gen.current,pcie.link.width.current,clocks_throttle_reasons.active,utilization.encoder,utilization.decoder,memory.reserved,temperature.memory";
            var smi = Path.Combine(Environment.GetEnvironmentVariable("windir") ?? @"C:\Windows", @"System32\nvidia-smi.exe");
            if (!File.Exists(smi)) return "";
            r.Progress("Checking which graphics card counters nvidia-smi gives", 9);
            var extra = ""; var refused = new List<string>();
            foreach (var fld in more.Split(','))
            {
                var o = U.Run(smi, $"--query-gpu={fld} --format=csv,noheader", null, 8000) ?? "";
                if (o.StartsWith("error:") || Regex.IsMatch(o, @"(?i)not a valid field|invalid|unknown|not supported")) refused.Add(fld); else extra += "," + fld;
            }
            if (refused.Count > 0) Event($"{r.Label}: this driver's nvidia-smi does not give {string.Join(", ", refused)}: the other fields are recorded");
            return extra;
        }
        static void GetPresentMon(Run r)
        {
            try
            {
                r.Progress("Getting PresentMon (Intel's frame timer, one time)", 8);
                var d = Path.Combine(Lab.Tools, "PresentMon"); Directory.CreateDirectory(d); var f = Path.Combine(d, "PresentMon-2.6.0-x64.exe");
                Net.DownloadRelease("https://github.com/GameTechDev/PresentMon/releases/download/v2.6.0/PresentMon-2.6.0-x64.exe", f);
                if (!Signed.By(f, "Intel")) { File.Delete(f); Event("PresentMon: the download was not signed by Intel: not kept"); }
            }
            catch (StopRunner) { throw; }
            catch (Exception e) { Event("PresentMon could not be downloaded: " + e.Message); }
        }

        // ---------------- the build's launcher ----------------
        // The value of the first --console in a list of arguments ("--console series-x" or "--console=series-x"), or null.
        internal static string ConsoleArg(IList<string> a)
        {
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] == "--console") return i + 1 < a.Count ? a[i + 1] : "";
                if (a[i].StartsWith("--console=")) return a[i].Substring(10);
            }
            return null;
        }
        // The arguments without any --console (and its value).
        internal static List<string> DropConsole(IList<string> a)
        {
            var o = new List<string>();
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] == "--console") { i++; continue; }
                if (a[i].StartsWith("--console=")) continue;
                o.Add(a[i]);
            }
            return o;
        }
        static string LaunchFile(string tree) => Path.Combine(Lab.R("launchers"), Regex.Replace(tree, @"[:\\/ ]+", "_") + ".txt");
        // Files in `from` that `to` does not have yet, copied (nothing overwritten). Returns how many.
        internal static int SeedCache(string from, string to)
        {
            if (!Directory.Exists(from)) return 0; int n = 0;
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var d = Path.Combine(to, f.Substring(from.TrimEnd('\\').Length + 1));
                if (File.Exists(d)) continue;
                try { Directory.CreateDirectory(Path.GetDirectoryName(d)); File.Copy(f, d); n++; } catch { }
            }
            return n;
        }
        static void SaveLaunch(string tree, Launch l)
        {
            Directory.CreateDirectory(Lab.R("launchers"));
            U.Write(LaunchFile(tree), string.Join("\r\n", new[] { l.From, l.Exe, l.Args, l.Dir }.Concat(l.Lines)) + "\r\n");
        }
        // The file that starts the game, among what the README names, the top folder and scripts\. Files that fetch, build
        // or warm things (Get-NVIDIA-DLSS.cmd, setup, install, build, warm, update...) are never it. A "play" file wins over
        // "launch / start / run", a plain one over a frame-generation or debug variant, then the README's order.
        // The settings names a launcher may set: VICTORY_ and every known fork's or pack's own (LARP_, VCRR_, XCL_...).
        static string Pfx => "(?:" + string.Join("|", Engine.Prefixes.Concat(new[] { "VICTORY_", "XCL_", "KYTY_", "ANYPS5_" }).Distinct().Select(Regex.Escape)) + ")";
        static string PickLauncher(string tree)
        {
            if (!Directory.Exists(tree)) return null;
            var c = new List<string>();
            var readme = Directory.GetFiles(tree, "README*").FirstOrDefault();
            if (readme != null)
                foreach (Match m in Regex.Matches(U.Read(readme), @"(?i)[\w./\\-]*?([\w-]+\.(?:cmd|bat|ps1))"))
                {
                    var rel = m.Value.TrimStart('.', '\\', '/').Replace('/', '\\');
                    foreach (var p in new[] { Path.Combine(tree, rel), Path.Combine(tree, m.Groups[1].Value), Path.Combine(tree, "scripts", m.Groups[1].Value) }) if (File.Exists(p)) c.Add(p);
                }
            c.AddRange(Directory.GetFiles(tree).Where(f => Regex.IsMatch(f, @"(?i)\.(cmd|bat|ps1)$")).OrderBy(f => f));
            var sc = Path.Combine(tree, "scripts"); if (Directory.Exists(sc)) c.AddRange(Directory.GetFiles(sc).Where(f => Regex.IsMatch(f, @"(?i)\.(cmd|bat|ps1)$")).OrderBy(f => Path.GetFileName(f).Length));
            c = c.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase)
                 .Where(p => !Regex.IsMatch(Path.GetFileNameWithoutExtension(p), @"(?i)^get[-_]|build|install|setup|bench|test|download|update|warm|precompile|shader|clean|uninstall|monitor|hud|status|package|release")).ToList();
            Func<string, int> rank = p =>
            {
                var n = Path.GetFileNameWithoutExtension(p).ToLowerInvariant();
                int r = n.Contains("play") ? 0 : Regex.IsMatch(n, "launch|start|run") ? 10 : 100;
                if (Regex.IsMatch(n, "framegen|frame-gen|fg|debug|diag|trace|profile|safe")) r += 5;
                var txt = U.Read(p);   // a file that only opens another program (a launcher window) sets nothing itself: the one that sets the game's settings or starts it wins
                if (txt.IndexOf("--execute", StringComparison.OrdinalIgnoreCase) < 0 && Regex.Matches(txt, "(?i)" + Pfx + "[A-Z0-9_]+\\s*=").Count < 2) r += 4;
                if (!string.Equals(Path.GetDirectoryName(p).TrimEnd('\\'), Path.GetFullPath(tree).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) r += 2;   // the file in the top folder is the one people click
                return r;
            };
            // A .cmd that only hands over to a script of the build (powershell -File scripts\play-x.ps1) stands for that
            // script: the script is what sets the game's settings. Among equals, the file with more settings wins (a
            // fork's own start file sets more than the one it inherited).
            Func<string, string> behind = p =>
            {
                if (!Regex.IsMatch(p, @"(?i)\.(cmd|bat)$")) return p; var t = U.Read(p); if (Regex.Matches(t, "(?i)" + Pfx + "[A-Z0-9_]+\\s*=").Count >= 2) return p;
                var m = Regex.Match(t, @"(?i)-File\s+""?(?:%~dp0)?([\w\\./-]+\.ps1)"); if (!m.Success) return p; var q = Path.Combine(Path.GetDirectoryName(p), m.Groups[1].Value.Replace('/', '\\')); return File.Exists(q) ? q : p;
            };
            Func<string, int> settings = p => Regex.Matches(U.Read(p), "(?i)" + Pfx + "[A-Z0-9_]+\\s*=").Count;
            var ranked = c.Select((p, k) => new { p, k, r = rank(p) }).Where(x => x.r < 100).Select(x => { var q = behind(x.p); return new { p = q, x.k, r = q == x.p ? x.r : x.r - (x.r % 10 >= 4 ? 4 : 0) }; }).ToList();
            return ranked.OrderBy(x => x.r).ThenByDescending(x => settings(x.p)).ThenBy(x => x.k).Select(x => x.p).FirstOrDefault();
        }
        static string[] LauncherFromText(string f)
        {
            var set = new Dictionary<string, string>(); var order = new List<string>();
            Action<string, string> put = (k, v) => { k = k.ToUpperInvariant(); if (!set.ContainsKey(k)) order.Add(k); set[k] = v; };
            // A PowerShell launcher's options that are off unless asked for ([switch]$RayTracing, [switch]$Hooks...): what
            // sits in "if ($RayTracing) { ... }" is NOT what a plain start sets, so it is left out. "if (-not $NoX)" is the
            // default and stays. Only a condition made of switches is judged; anything else is read as before.
            var whole = U.Read(f); var switches = new HashSet<string>(Regex.Matches(whole, @"(?i)\[switch\]\s*\$(\w+)").Cast<Match>().Select(x => x.Groups[1].Value), StringComparer.OrdinalIgnoreCase);
            Func<string, bool?> offByDefault = cond =>
            {
                // true: the block does not run on a plain start; false: it does; null: cannot tell
                bool all = true;
                foreach (var part in Regex.Split(cond, @"(?i)\s+-and\s+"))
                {
                    var m1 = Regex.Match(part.Trim(), @"^(?i)(-not\s+|!)?\$(\w+)$"); if (!m1.Success || !switches.Contains(m1.Groups[2].Value)) return null;
                    bool neg = m1.Groups[1].Success && m1.Groups[1].Value != ""; if (!neg) return true;   // a plain switch is false: the whole "and" is false
                    all = all && neg;
                }
                return !all ? (bool?)null : false;
            };
            int skipDepth = 0;
            foreach (var l in U.Lines(f))
            {
                if (Regex.IsMatch(l, @"^\s*(rem|::|#)")) continue;
                if (skipDepth > 0) { skipDepth += l.Count(ch => ch == '{') - l.Count(ch => ch == '}'); if (skipDepth < 0) skipDepth = 0; continue; }
                if (switches.Count > 0)
                {
                    var mi = Regex.Match(l, @"^\s*if\s*\((.+?)\)\s*\{(.*)$");
                    if (mi.Success && offByDefault(mi.Groups[1].Value) == true) { int d = 1 + mi.Groups[2].Value.Count(ch => ch == '{') - mi.Groups[2].Value.Count(ch => ch == '}'); skipDepth = Math.Max(0, d); continue; }
                }
                if (Regex.IsMatch(l, @"(?i)\bfindstr\b|/c:""VICTORY_")) continue;   // a line that searches a settings file for names sets nothing
                var m = Regex.Match(l, "(?i)\\bset\\s+\"?(" + Pfx + "[A-Z0-9_]+)=([^\"\\r\\n]*)\"?");
                if (m.Success) { put(m.Groups[1].Value, m.Groups[2].Value.Trim()); continue; }
                m = Regex.Match(l, "(?i)\\$env:(" + Pfx + "[A-Z0-9_]+)\\s*=\\s*[\"']?([^\"'\\r\\n]*)");
                if (m.Success) { put(m.Groups[1].Value, m.Groups[2].Value.Trim()); continue; }
                foreach (Match x in Regex.Matches(l, "(?i)\\b(" + Pfx + "[A-Z0-9_]+)\\s*=\\s*['\"]([^'\"]*)['\"]")) put(x.Groups[1].Value, x.Groups[2].Value);
                foreach (Match x in Regex.Matches(l, @"(?i)\b(" + Pfx + @"[A-Z0-9_]+)\s*=\s*(?:\[\w+\])?\$(\w+)\b(?!\s*[\.\[])")) put(x.Groups[1].Value, "$" + x.Groups[2].Value);   // = [string]$BackMaxKB: the variable's own value, found below
            }
            var dir = Path.GetDirectoryName(f).TrimEnd('\\') + "\\";
            // A PowerShell launcher's own variables in a value ($CardBuffersMB): their plain number or text, when the script
            // gives one ($Name = 1024, or a default in its param block). A value that still holds a variable is left out:
            // the script works it out as it runs, and passing the name itself would be a wrong setting.
            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match v in Regex.Matches(U.Read(f), @"\$(\w+)\s*=\s*(?:(-?\d+(?:\.\d+)?)\b|'([^'$\r\n]*)'|""([^""$\r\n]*)"")"))
                if (!vars.ContainsKey(v.Groups[1].Value)) vars[v.Groups[1].Value] = v.Groups[2].Success ? v.Groups[2].Value : v.Groups[3].Success ? v.Groups[3].Value : v.Groups[4].Value;
            foreach (var k in order.ToList())
            {
                var val = Regex.Replace(set[k], @"\$\{?(\w+)\}?", m => vars.TryGetValue(m.Groups[1].Value, out var x) ? x : m.Value);
                if (val.Contains("$")) { order.Remove(k); continue; }
                set[k] = val;
            }
            return order.Where(k => k != "VICTORY_GAME_DIR").Select(k => k + "=" + Environment.ExpandEnvironmentVariables(set[k].Replace("%~dp0", dir))).ToArray();
        }
        // The build's own launcher is started once for real; when it has started victory.exe, that
        // process's settings, exe, extra arguments and folder are read and the game is closed. Kept in
        // Results\Internal\launchers for the build's next runs. If that fails, its text is read instead.
        // PIX graphics capture (PIXGPU=1). pixtool, https://learn.microsoft.com/windows/pix/gpu-captures/pixtool : "launch <exe>"
        // starts the game for capture and "programmatic-capture --until-exit save-all-captures <dir>" keeps pixtool with it
        // and saves what was captured when the game closes. One frame is about PixGpuMb on disk (the storage limit is asked).
        const long PixGpuMb = 3000;
        static int PixGpuStart(Run r, string exe, string gameArgs, string workDir, Dictionary<string, string> env, out int tool)
        {
            var dir = Lab.R(r.Label + "-gpu"); try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } Directory.CreateDirectory(dir);
            Func<string, string> q = s => "\"" + s.Replace("\"", "\\\"") + "\"";
            var a = new StringBuilder($"set-gpu-capture-parameters --frames=1 --capture-key=F11 launch {q(exe)} --command-line={q(gameArgs)} --working-directory={q(workDir)}");
            foreach (var kv in env) if (!string.IsNullOrEmpty(kv.Value)) a.Append(" --setenv=" + q(kv.Key + "=" + kv.Value));
            a.Append($" programmatic-capture --until-exit save-all-captures {q(dir)}");
            var t0 = DateTime.Now.AddSeconds(-2);
            tool = LabProc.Start(Tools.PixTool(), a.ToString(), workDir, Lab.R(r.Label + "-gpu-pix.log"), Lab.R(r.Label + "-gpu-pix.err"));
            for (int i = 0; i < 60; i++)
            {
                Sleep(500);
                foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                    try { if (p.StartTime >= t0 && string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase)) { OwnGames.Add(p.Id); return p.Id; } } catch { }
            }
            throw new Exception($"no {Path.GetFileName(exe)} after 30 s: see {r.Label}-gpu-pix.log");
        }
        // After the game is closed: pixtool saves its captures and ends; the largest becomes <run>-gpu.wpix.
        static string PixGpuSave(string label, int tool)
        {
            for (int i = 0; i < 600 && LabProc.Alive(tool); i++) Sleep(1000);
            var dir = Lab.R(label + "-gpu"); var got = Directory.Exists(dir) ? new DirectoryInfo(dir).GetFiles("*.wpix").OrderByDescending(f => f.Length).FirstOrDefault() : null;
            if (got == null) return $"not saved (see {label}-gpu-pix.log)";
            var to = Lab.R(label + "-gpu.wpix"); try { File.Delete(to); File.Move(got.FullName, to); Directory.Delete(dir, true); } catch (Exception e) { return "taken, but not moved: " + e.Message; }
            // (the table of every call with the card's time for it: the helper runs pixtool, since PIX times calls only with administrator rights)
            var list = Helper.Request("pixlist", new[] { label }, 1260000);
            return $"saved: {label}-gpu.wpix ({new FileInfo(to).Length / 1048576} MB); its event list: {(list.StartsWith("ok") ? label + "-gpu-events.csv" : list)}";
        }
        static Launch LauncherSetup(Run r, bool fresh, string cacheDir)
        {
            var cache = LaunchFile(r.Tree);
            // (What was read from a launcher's text is read again each time: it costs nothing and follows a better reader or an edited file.)
            if (!fresh && File.Exists(cache)) { var c = U.Lines(cache); if (c.Length >= 4 && c[0].IndexOf("(its text)", StringComparison.OrdinalIgnoreCase) < 0) return new Launch { From = c[0], Exe = c[1], Args = c[2], Dir = c[3], Lines = c.Skip(4).ToArray() }; }
            // A fork whose launcher is built into victory.exe (`victory play`, VIctory-NVIDIA and its launchers): that is what
            // its players start, so it is started the same way once, and the settings it puts into its own environment are read.
            if (PlayExe(r.Tree) != null) { var p = CapturePlay(r, cacheDir); if (p != null) { SaveLaunch(r.Tree, p); return p; } }
            var f = PickLauncher(r.Tree);
            // (none beside the exe: the folders above it, up to the one added; a release keeps play-x.cmd at its top, larp.exe in bin\)
            var top = (r.Key("REPO") ?? "").Trim('"').TrimEnd('\\');
            for (var up = Path.GetDirectoryName(r.Tree.TrimEnd('\\')); f == null && top != "" && up != null && up.StartsWith(top, StringComparison.OrdinalIgnoreCase); up = Path.GetDirectoryName(up)) f = PickLauncher(up);
            if (f == null) return null;
            Launch res = null; int lid = 0;
            try
            {
                r.Progress($"Reading how its launcher ({Path.GetFileName(f)}) starts the game", 6);
                WaitForThePlayer(r, 6); U.KillGame();
                var env = LabProc.EnvBlock(OwnSave(new Dictionary<string, string> { ["VICTORY_GAME_DIR"] = Lab.GameDir, ["LOCALAPPDATA"] = cacheDir }));
                var win = Environment.GetEnvironmentVariable("windir"); var dir = Path.GetDirectoryName(f);
                // (A launcher written as a PowerShell script is not run: the Test Lab starts no PowerShell. Its text is read instead.)
                if (f.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException("a .ps1 launcher is read, not run");
                lid = LabProc.Start(Path.Combine(win, @"System32\cmd.exe"), $"/c \"\"{f}\"\"", dir, Lab.R("launcher-run.log"), Lab.R("launcher-run.err"), env, own: true);
                Process g = null; var t0 = DateTime.Now;
                while ((DateTime.Now - t0).TotalSeconds < 180 && g == null)
                {
                    Sleep(500);
                    // (the game this launcher started: in the runner's job; never a game the person runs)
                    g = Engine.ProcNames.SelectMany(n => Process.GetProcessesByName(n)).FirstOrDefault(p => (p.ProcessName.Equals("victory", StringComparison.OrdinalIgnoreCase) || U.GameProc(p)) && OwnGames.Is(p.Id));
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
                            Lines = envs.Skip(1).Where(x => Regex.IsMatch(x, "^" + Pfx + "[A-Za-z0-9_]+=") && !Regex.IsMatch(x, "^" + Pfx + "(GAME_DIR|DATA_DIR)=")).ToArray() };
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

        // `victory preload <game folder>` with no window, up to PRELOAD_MINUTES (default 120); its output in
        // Results\Internal\<run>-preload.log/.err. A build without the command ends at once and says so there.
        static void Preload(Run r, string exe, string cacheDir, bool userHome)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) { Event($"{r.Label}: no preload: no victory.exe to run it with"); return; }
            r.Progress("Preloading shaders and pipelines (victory preload)", 7);
            WaitForThePlayer(r, 7); U.KillGame();
            var e0 = new Dictionary<string, string> { ["VICTORY_GAME_DIR"] = Lab.GameDir };
            if (!userHome) e0["LOCALAPPDATA"] = cacheDir; OwnSave(e0);
            // PRELOAD_SETTINGS=1: the run's own VICTORY_* lines go to the preload too (a switch that changes what the
            // preload writes, such as VICTORY_PRECOMPILED's index, then takes effect in the same run). Off: as before.
            if (r.Has("PRELOAD_SETTINGS=1"))
                foreach (var l in r.Lines)
                {
                    var t = l.Trim();
                    var mm = Regex.Match(t, "^(VICTORY_[A-Za-z0-9_]+)=(.*)$");
                    if (mm.Success && !Regex.IsMatch(mm.Groups[1].Value, "^VICTORY_(GAME_DIR|HOME|CACHE_DIR|DATA_DIR|LOG_FILE)$", RegexOptions.IgnoreCase))
                        e0[mm.Groups[1].Value] = mm.Groups[2].Value;
                }
            int limit = int.TryParse(r.Key("PRELOAD_MINUTES"), out var m) && m > 0 ? m : 120;
            var t0 = DateTime.Now; int lid = 0;
            try
            {
                Event($"{r.Label}: preloading shaders and pipelines with {exe} (at most {limit} min)");
                lid = LabProc.Start(exe, $"preload \"{Lab.GameDir}\"", Path.GetDirectoryName(exe), Lab.R(r.Label + "-preload.log"), Lab.R(r.Label + "-preload.err"), LabProc.EnvBlock(e0), own: true);
                while (LabProc.Alive(lid) && (DateTime.Now - t0).TotalMinutes < limit) Sleep(2000);
                if (LabProc.Alive(lid)) { U.Run("taskkill.exe", $"/T /F /PID {lid}", null, 10000); Event($"{r.Label}: preload stopped at {limit} min (it goes on where it was next time)"); }
                else Event($"{r.Label}: preload done in {(DateTime.Now - t0).TotalMinutes:0.0} min");
            }
            catch (StopRunner) { if (lid != 0 && LabProc.Alive(lid)) U.Run("taskkill.exe", $"/T /F /PID {lid}", null, 10000); throw; }
            catch (Exception e) { Event($"{r.Label}: preload failed: {e.Message}"); }
        }

        // `victory play` (apps\victory\src\play.rs with its own SETTINGS): the program is its own launcher.
        static bool PlayLauncher(string tree)
        {
            try { var p = Path.Combine(tree, @"apps\victory\src\play.rs"); if (!File.Exists(p)) return false; var t = U.Read(p); return t.Contains("fn prepare(") && t.Contains("const SETTINGS"); }
            catch { return false; }
        }
        // Starts `victory.exe play <game> --dlss off` (the Test Lab's picture: no DLSS) as its players would, waits until it
        // has put its settings into its own environment (the log file it names is the last one set), reads them and ends it.
        // Its own bookkeeping (menu file, log file, restart, warm-up mark) is left out: the Test Lab runs the game itself.
        // The victory.exe that is its own launcher: one built from source with `victory play`, or the one shipped beside
        // VIctoryLauncher.exe (a launcher release: VIctoryLauncher runs that victory.exe as `victory play`).
        static string PlayExe(string tree)
        {
            if (PlayLauncher(tree)) { var b = Engine.Victory.Built(tree); return File.Exists(b) ? b : null; }
            var v = Path.Combine(tree, "victory.exe");
            return File.Exists(v) && File.Exists(Path.Combine(tree, "VIctoryLauncher.exe")) ? v : null;
        }
        // HOME=user: the player's own %LOCALAPPDATA%\victory (its warmed shaders, its F1 settings); HOME=lab: the Test Lab's
        // own cache for the build. A launcher release (VIctoryLauncher.exe in the folder) uses the player's by default.
        static bool UserHome(Run r) => r.Has("HOME=user") || (!r.Has("HOME=lab") && File.Exists(Path.Combine(r.Tree, "VIctoryLauncher.exe")));
        // A game started only to read its launcher or to preload gets a throwaway copy of the benchmark save as its save
        // folder, under every settings prefix: never the player's own saves (HOME=user leaves LOCALAPPDATA as the player's).
        static Dictionary<string, string> OwnSave(Dictionary<string, string> e)
        {
            var d = Path.Combine(Lab.Cache, "Save copy", "start-" + DateTime.Now.ToString("HHmmssfff"));
            try { if (Directory.Exists(Lab.BenchSave)) MainUi.CopyDir(Lab.BenchSave, d); else Directory.CreateDirectory(d); } catch { }
            foreach (var p in Engine.Prefixes.Concat(new[] { "VICTORY_" }).Distinct()) e[p + "DATA_DIR"] = d;
            return e;
        }
        static Launch CapturePlay(Run r, string cacheDir)
        {
            var exe = PlayExe(r.Tree); if (exe == null) return null;
            bool userHome = UserHome(r);
            int lid = 0; Launch res = null;
            try
            {
                r.Progress("Reading how `victory play` starts the game", 6);
                WaitForThePlayer(r, 6); U.KillGame();
                var e0 = new Dictionary<string, string> { ["VICTORY_GAME_DIR"] = Lab.GameDir };
                if (!userHome) e0["LOCALAPPDATA"] = cacheDir; OwnSave(e0);
                var env = LabProc.EnvBlock(e0);
                // (In the player's own home its F1 settings decide, DLSS included, as its launcher starts it.)
                var args = $"play \"{Path.Combine(Lab.GameDir ?? "", "game_scarlett_master.exe")}\"" + (userHome ? "" : " --dlss off");
                lid = LabProc.Start(exe, args, Path.GetDirectoryName(exe), Lab.R("launcher-run.log"), Lab.R("launcher-run.err"), env, own: true);
                var t0 = DateTime.Now; string[] envs = null;
                while ((DateTime.Now - t0).TotalSeconds < 60 && LabProc.Alive(lid))
                {
                    Sleep(500);
                    var e = LabProcEnv.Get(lid); if (e != null && e.Any(x => x.StartsWith("VICTORY_LOG_FILE=", StringComparison.OrdinalIgnoreCase))) { envs = e; break; }
                }
                if (envs != null)
                    res = new Launch { From = userHome ? "victory play (as it ran, with the player's own shaders and settings)" : "victory play (as it ran)", Exe = PlayLauncher(r.Tree) ? "" : exe,
                        // (the console its settings picked, Series X or S, as `victory play` passes it on)
                        Args = envs.Where(x => x.StartsWith("VICTORY_MENU_CONSOLE=", StringComparison.OrdinalIgnoreCase)).Select(x => "--console " + x.Substring(21)).FirstOrDefault() ?? "", Dir = "",
                        Lines = envs.Skip(1).Where(x => Regex.IsMatch(x, "^VICTORY_[A-Za-z0-9_]+=") && !Regex.IsMatch(x, "^VICTORY_(GAME_DIR|DATA_DIR|MENU_[A-Z_]+|LOG_FILE|WARMUP_[A-Z_]+|HOME|CACHE_DIR)=", RegexOptions.IgnoreCase)).ToArray() };
                else Event($"{r.Label}: `victory play` did not get as far as its settings ({(LabProc.Alive(lid) ? "60 s" : "it ended")}); its launcher scripts are read instead");
            }
            catch (StopRunner) { throw; }
            catch (Exception e) { Event($"{r.Label}: reading `victory play` failed: {e.Message}"); }
            finally
            {
                if (lid != 0 && LabProc.Alive(lid)) U.Run("taskkill.exe", $"/T /F /PID {lid}", null, 10000);
                U.KillGame(); Thread.Sleep(1500);
            }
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
        // How much detail a picture has: the mean colour difference between pixels 2 apart, over the middle of the
        // picture (the HUD's corners left out). -1 when it cannot be read.
        static double PictureDetail(string path)
        {
            try
            {
                using (var b = new System.Drawing.Bitmap(path))
                {
                    double sum = 0; int n = 0;
                    for (int y = (int)(b.Height * 0.15); y < (int)(b.Height * 0.8); y += 8)
                        for (int x = (int)(b.Width * 0.2); x < (int)(b.Width * 0.75); x += 8)
                        { var a = b.GetPixel(x, y); var c = b.GetPixel(x + 2, y); sum += (Math.Abs(a.R - c.R) + Math.Abs(a.G - c.G) + Math.Abs(a.B - c.B)) / 3.0; n++; }
                    return n == 0 ? -1 : sum / n;
                }
            }
            catch { return -1; }
        }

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
                            using (var img = new Bitmap(bmpFile)) { var cut = ShotCrop.Cut(img, ZWin.ClientIn(h)); (cut ?? img).Save(path, ImageFormat.Jpeg); cut?.Dispose(); }
                            File.Delete(bmpFile); return;
                        }
                        try { if (!cp.HasExited) cp.Kill(); } catch { }
                    }
                    try { File.Delete(bmpFile); } catch { }
                }
                var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                bool ofWindow = false; if (h != IntPtr.Zero && ZWin.GetWindowRect(h, out var rc) && rc.R - rc.L > 320) { b = new Rectangle(rc.L, rc.T, rc.R - rc.L, rc.B - rc.T); ofWindow = true; }
                using (var bmp = new Bitmap(b.Width, b.Height)) using (var g = Graphics.FromImage(bmp))
                {
                    bool printed = false;
                    if (h != IntPtr.Zero)
                    {
                        // (a window that is not answering, a game busy compiling for one, would hold PrintWindow, and with it the whole run, until it answers: the screen is copied instead)
                        if (!ZWin.IsHungAppWindow(h)) { var hdc = g.GetHdc(); try { printed = ZWin.PrintWindow(h, hdc, 2); } finally { g.ReleaseHdc(hdc); } }
                        if (printed)
                        {
                            // (a window that cannot be printed comes out all black or all white, XCL's for one: the screen is copied instead)
                            int dark = 0, white = 0, n = 0;
                            for (int y = (int)(b.Height * 0.2); y < b.Height; y += Math.Max(1, b.Height / 12)) for (int x = 0; x < b.Width; x += Math.Max(1, b.Width / 16)) { var c = bmp.GetPixel(x, y); n++; if (c.R + c.G + c.B < 15) dark++; else if (c.R + c.G + c.B > 750) white++; }
                            if (n > 0 && ((double)dark / n > 0.95 || (double)white / n > 0.98)) printed = false;
                        }
                    }
                    // (the screen is copied only while the game is the window in front: behind another window it would be a
                    //  picture of the person's own programs. Then there is no picture, and one line in the errors.)
                    if (!printed) { if (h != IntPtr.Zero && ZWin.GetForegroundWindow() == h) g.CopyFromScreen(b.Location, Point.Empty, b.Size); else { Err($"screenshot {Path.GetFileName(path)}: the game's window could not be captured (black, white or not answering) and it is not in front: no picture"); return; } }
                    // (the game's picture alone here too: the window's title bar, borders and black bars cut, as from capture-window)
                    var cut = ShotCrop.Cut(bmp, ofWindow ? ZWin.ClientIn(h) : Rectangle.Empty);
                    (cut ?? bmp).Save(path, ImageFormat.Jpeg); cut?.Dispose();
                }
            }
            catch (Exception e) { Err($"screenshot {Path.GetFileName(path)}: {e.Message}"); }
        }
        // A build that failed twice the same way before it was timed: its other queued tests would fail too. They go to
        // queue-held\set-aside (kept, not deleted), so the queue carries on with the next build.
        // The Windows recording made after the timed seconds, as a plain list: which program and which of its parts
        // (modules) used the CPU (<run>-after-cpu.txt, read by the analysis). Then the raw recordings of older runs are
        // removed: each is 1 to 2 GB, and the four newest are kept.
        internal static void AfterReadout(string label, string exe, string tree)
        {
            try
            {
                var etl = Lab.R(label + "-after-wpr.etl"); var xp = Tools.Xperf();
                if (File.Exists(etl) && xp != null)
                {
                    // (function names, where the build ships its symbol file beside its program or in its folder: no build is asked for one)
                    string pdbDir = null; try { string pn = Path.GetFileNameWithoutExtension(exe) + ".pdb"; // (also the build's whole folder under Builds: a build made from source keeps its symbol file beside the source, not beside the copy that runs)
                        string top = string.IsNullOrEmpty(tree) ? null : Path.GetDirectoryName(tree.TrimEnd('\\')); if (top != null && (Path.GetPathRoot(top) == top || string.Equals(top.TrimEnd('\\'), Lab.Builds.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || Path.GetFileName(top) == "Builds")) top = null;
                        pdbDir = new[] { Path.GetDirectoryName(exe), tree, top }.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).SelectMany(d => Directory.EnumerateFiles(d, pn, SearchOption.AllDirectories)).Where(f => f.IndexOf("\\deps\\", StringComparison.OrdinalIgnoreCase) < 0).OrderByDescending(f => File.GetLastWriteTime(f)).Select(Path.GetDirectoryName).FirstOrDefault(); } catch { }
                    var psi = new ProcessStartInfo(xp, $"-i \"{etl}\" -o \"{Lab.R(label + "-after-cpu.txt")}\" {(pdbDir != null ? "-symbols " : "")}-a profile -detail") { UseShellExecute = false, CreateNoWindow = true };
                    if (pdbDir != null) { psi.EnvironmentVariables["_NT_SYMBOL_PATH"] = pdbDir; psi.EnvironmentVariables["_NT_SYMCACHE_PATH"] = Path.Combine(Lab.Data, "Cache", "symcache"); }
                    using (var p = Process.Start(psi)) if (!p.WaitForExit(180000)) { try { p.Kill(); } catch { } }
                    EtlRead.Write(xp, etl, Path.GetFileName(exe), Lab.R(label + "-after-threads.txt"));
                }
                var old = Directory.GetFiles(Lab.Results, "*-after-wpr.etl").Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTime).Skip(4).ToList();
                foreach (var f in old)
                {
                    string stem = f.FullName.Substring(0, f.FullName.Length - "-wpr.etl".Length);
                    foreach (var x in new[] { f.FullName, f.FullName + ".NGENPDB", stem + ".wpix" }) { try { if (File.Exists(x)) File.Delete(x); else if (Directory.Exists(x)) Directory.Delete(x, true); } catch { } }
                }
                if (old.Count > 0) Event($"{label}: the raw recordings of {old.Count} older run(s) were removed (the four newest are kept; their readouts stay)");
            }
            catch (Exception e) { Event($"{label}: the readout of the recording failed ({e.Message})"); }
        }
        static void SetAside(Run r, string exe, string why)
        {
            try
            {
                var dir = Path.Combine(Lab.Results, "queue-held", "set-aside"); int n = 0;
                foreach (var f in Lab.QueueFiles(Lab.Queue))
                {
                    var lines = U.Lines(f); bool same = lines.Any(l => string.Equals(l.Trim(), "EXE=" + exe, StringComparison.OrdinalIgnoreCase)) || (!lines.Any(l => l.StartsWith("EXE=")) && lines.Any(l => string.Equals(l.Trim(), "REPO=" + r.Tree, StringComparison.OrdinalIgnoreCase)));
                    if (!same) continue;
                    Directory.CreateDirectory(dir); File.Move(f, Data.FreePath(dir, Path.GetFileName(f))); n++;
                }
                Event($"{r.Label}: this build failed twice before it was timed ({why}). " + (n > 0 ? $"Its {n} other queued test{(n == 1 ? "" : "s")} are set aside (in queue-held\\set-aside), and the queue goes on" : "It has no other queued tests"));
            }
            catch (Exception e) { Err($"{r.Label}: the build's other queued tests could not be set aside: {e.Message}"); }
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
                        if (!a.TryGetValue(p.Id, out var before) || p.Id == me || Regex.IsMatch(p.ProcessName, "^(victory|xcl|kyty|KytyPS5|PresentMon.*|nvidia-smi|Idle|System)$")) continue;
                        used.TryGetValue(p.ProcessName, out var s); used[p.ProcessName] = s + p.TotalProcessorTime.TotalSeconds - before;
                    }
                    catch { }
                }
                return string.Join("\r\n", used.OrderByDescending(k => k.Value).Take(5).Where(k => k.Value >= 0.6).Select(k => $"- {k.Key}: {Math.Round(100 * k.Value / secs / Environment.ProcessorCount, 1).ToString(U.Inv)}% of the CPU"));
            }
            catch { return ""; }
        }
    }
}
