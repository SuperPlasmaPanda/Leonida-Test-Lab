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
                if (Runtimes.Missing(exeP))
                {
                    r.Progress("Downloading runtimes", 9);
                    var rtErr = Runtimes.Ensure(exeP, Lab.R(r.Label + "-runtimes.log"));
                    Event(rtErr == null ? $"{r.Label}: downloaded runtimes ({Runtimes.ComponentsFor(Gpu.Main())})" : $"{r.Label}: runtime download failed: {rtErr}");
                }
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
            var rtExe = launch != null && !string.IsNullOrEmpty(launch.Exe) ? launch.Exe : builtExe;
            if (Runtimes.Missing(rtExe))
            {
                r.Progress("Downloading runtimes", 8);
                var rtErr = Runtimes.Ensure(rtExe, Lab.R(r.Label + "-runtimes.log"));
                Event(rtErr == null ? $"{r.Label}: downloaded runtimes ({Runtimes.ComponentsFor(Gpu.Main())})" : $"{r.Label}: runtime download failed: {rtErr}");
            }
            if (r.Has("PRELOAD=1")) Preload(r, rtExe, cacheDir, userHome);

            // (Skip pressed while it was being built, its launcher read or its shaders preloaded: the game is not started)
            if (Interlocked.Read(ref skipAsked) != skipStart) { r.Done("not run: skipped before its game started"); Event($"done: {r.Label} (skipped)"); return null; }
            // 4. The game, from a fresh copy of the benchmark save.
            var saveCopies = Path.Combine(Lab.Cache, "Save copy");
            try { if (Directory.Exists(saveCopies)) foreach (var d in Directory.GetDirectories(saveCopies)) Directory.Delete(d, true); } catch { }
            var data = Path.Combine(saveCopies, $"{r.Label}-{DateTime.Now:HHmmss}");
            var routeSaveDir = Path.Combine(Lab.Data, "Route save");
            var bench = !string.IsNullOrWhiteSpace(r.Key("ROUTE")) && Directory.Exists(routeSaveDir) ? routeSaveDir : Lab.BenchSave;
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
            if (!env.ContainsKey("LARP_GAMERTAG")) env["LARP_GAMERTAG"] = "Benchmark";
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
            // ROUTE=<name|path>: universal fixed-route camera benchmark.
            // - Builds with built-in script-host (e.g. Frontier): native LARP_BENCH_ROUTE, normal input stub.
            // - Builds with VISE already installed (xinput1_4.dll + plugins\): stage larp-bench-route.asi in plugins\.
            // - All other builds (Popstar, VODKA, Bandaid, popstar-best, etc.): stage universal ltl-route-bench.dll
            //   as xinput1_4.dll (embeds visecore + bench.rs + LTL_INPUT_GUARD) — works with ZERO VISE install!
            string stagedRouteFile = null;
            bool routeMode = false;
            string routeResultsFile = null;
            var routeSpec = (r.Key("ROUTE") ?? "").Trim();
            if (routeSpec != "")
            {
                var routeDir = Path.Combine(Lab.Tools, "RouteBench");
                var routeFile = File.Exists(routeSpec) ? routeSpec : Path.Combine(routeDir, routeSpec.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? routeSpec : routeSpec + ".txt");
                if (File.Exists(routeFile))
                {
                    routeMode = true;
                    routeResultsFile = Lab.R(r.Label + "-route.txt");
                    try { File.Delete(routeResultsFile); } catch { }
                    env["LARP_BENCH_ROUTE"] = routeFile;
                    env["LARP_BENCH_RESULTS"] = routeResultsFile;
                    var exeDir = Path.GetDirectoryName(exe) ?? workDir;
                    bool hasBuiltinHost = Directory.Exists(Path.Combine(exeDir, "script-host")) || Directory.Exists(Path.Combine(workDir, "script-host"));
                    var existingXinput = Path.Combine(exeDir, "xinput1_4.dll");
                    var pluginsDir = new[] { Path.Combine(exeDir, "plugins"), Path.Combine(workDir, "plugins"), Path.Combine(exeDir, "mods", "plugins") }.FirstOrDefault(Directory.Exists);
                    string routeModeNote;
                    if (hasBuiltinHost)
                    {
                        if (!r.Has("GUARD=0")) PlaceInputStub(exe);
                        routeModeNote = "built-in script-host";
                    }
                    else if (File.Exists(existingXinput) && pluginsDir != null)
                    {
                        var asiSrc = Path.Combine(routeDir, "larp-bench-route.asi");
                        if (File.Exists(asiSrc))
                        {
                            var dstAsi = Path.Combine(pluginsDir, "larp-bench-route.asi");
                            if (!File.Exists(dstAsi))
                            {
                                try { File.Copy(asiSrc, dstAsi, false); stagedRouteFile = dstAsi; U.Append(StubList, dstAsi); } catch { }
                            }
                        }
                        routeModeNote = stagedRouteFile != null ? "VISE larp-bench-route.asi" : "existing VISE plugin";
                    }
                    else
                    {
                        var dllSrc = Path.Combine(routeDir, "ltl-route-bench.dll");
                        var hostDir = Path.Combine(routeDir, "script-host");
                        if (File.Exists(dllSrc) && Directory.Exists(hostDir) && !File.Exists(existingXinput))
                        {
                            try
                            {
                                File.Copy(dllSrc, existingXinput, false);
                                stagedRouteFile = existingXinput;
                                U.Append(StubList, existingXinput);
                                env["LARP_ROUTE_HOST_DIR"] = hostDir;
                                if (!r.Has("GUARD=0")) env["LTL_INPUT_GUARD"] = "1";
                                routeModeNote = "universal ltl-route-bench.dll";
                            }
                            catch (Exception ex)
                            {
                                if (!r.Has("GUARD=0")) PlaceInputStub(exe);
                                routeModeNote = $"universal DLL copy failed ({ex.Message})";
                            }
                        }
                        else
                        {
                            if (!r.Has("GUARD=0")) PlaceInputStub(exe);
                            routeModeNote = "universal DLL missing (Tools\\RouteBench\\ltl-route-bench.dll)";
                        }
                    }
                    Event($"{r.Label}: route benchmark enabled ({Path.GetFileName(routeFile)}, {routeModeNote})");
                }
                else
                {
                    if (!r.Has("GUARD=0")) PlaceInputStub(exe);
                    Event($"{r.Label}: ROUTE={routeSpec} not found in Tools\\RouteBench");
                }
            }
            else if (!r.Has("GUARD=0")) PlaceInputStub(exe);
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
                if (routeMode)
                {
                    var menuOnly = Path.Combine(Lab.Tools, @"RouteBench\route-menu-only.txt");
                    if (File.Exists(menuOnly)) { env[eng.Env + "INPUT_SCRIPT"] = menuOnly; Event($"{r.Label}: route benchmark uses menu-only key script (no camera spin)"); }
                }
                else
                {
                    var ownScript = Path.Combine(Lab.Data, @"Presets\world-spin.txt"); if (!File.Exists(ownScript)) ownScript = Path.Combine(Lab.AppDir, "world-spin.txt");   // (a copy in Presets wins; the one that comes with the Test Lab otherwise)
                    if (File.Exists(ownScript)) { env[eng.Env + "INPUT_SCRIPT"] = ownScript; Event($"{r.Label}: no key-press script was given, so the Test Lab's own is used ({eng.Env}INPUT_SCRIPT = Presets\\world-spin.txt)"); }
                    else Event($"{r.Label}: no key-press script was given and Presets\\world-spin.txt is not there: only Enter is sent to the window, which some builds do not read");
                }
            }
            // (a setting of a build nobody told the Test Lab about: passed on as written, and said in the events)
            var asIs = r.Lines.Skip(1).Where(l => QueueCheck.Key(l) != null && QueueCheck.PassedAsIs(QueueCheck.Key(l))).ToList();
            foreach (var l in asIs) env[QueueCheck.Key(l)] = QueueCheck.Value(l);
            if (asIs.Count > 0) Event($"{r.Label}: {asIs.Count} setting{(asIs.Count == 1 ? "" : "s")} the Test Lab does not know, passed to the game as written: {string.Join(", ", asIs.Select(QueueCheck.Key))}");
            // Auto-apply NVIDIA 2048 MiB shader-heap profile (0x001abc0f) via the elevated helper once per exe per session.
            try
            {
                if (string.Equals(Gpu.Main()?.Vendor, "nvidia", StringComparison.OrdinalIgnoreCase) && EnsureNvProfile(exe))
                    Event($"{r.Label}: NVIDIA shader-heap profile ensured for {Path.GetFileName(exe)}");
            }
            catch { }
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

            // 5. Find the deck, time 30 s, take pictures (or run the fixed camera route when ROUTE= is set).
            bool byDeck = !routeMode; int extAt = routeMode ? int.MaxValue : 240;
            if (routeMode) limit = Math.Max(limit, 1200);
            int routeSeenLines = 0; bool routeStarted = false; string routeStatus = null; string routeFinishedLine = null;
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
            Action watchSave = () => { try { File.WriteAllLines(Lab.R(r.Label + "-state.csv"), watchRows); } catch (Exception ex) { Err($"{r.Label}: could not save state.csv: {ex.Message}"); } };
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
                if (routeMode)
                {
                    try
                    {
                        var rsrc = !string.IsNullOrEmpty(routeResultsFile) && File.Exists(routeResultsFile) ? routeResultsFile : Lab.R(r.Label + "-ztrx.err");
                        if (File.Exists(rsrc))
                        {
                            var rlines = U.Lines(rsrc).Where(l => l.Contains("bench route:")).ToList();
                            while (routeSeenLines < rlines.Count)
                            {
                                var rl = Regex.Replace(rlines[routeSeenLines++], @"^\S+Z\s+\w+\s+\S+:\s*", "").Trim();
                                if (rl.Contains("the world is shown") || rl.Contains("zone ")) routeStarted = true;
                                routeStatus = rl;
                                if (rl.Contains("zone ") || rl.Contains("finished:") || rl.Contains("FAILED:") || rl.Contains("STOPPED:")) Event($"{r.Label}: {rl}");
                                if (rl.Contains("bench route: finished:")) routeFinishedLine = rl;
                                else if (rl.Contains("bench route: FAILED:") || rl.Contains("bench route: STOPPED:")) { routeFinishedLine = rl; }
                            }
                        }
                    }
                    catch { }
                    if (routeFinishedLine != null)
                    {
                        SaveShot(pid, Lab.R(r.Label + "-shot-end.jpg"));
                        timedFrom = (int)secs;
                        why = routeFinishedLine;
                        var fm = Regex.Match(routeFinishedLine, @"([\d.]+)\s*fps average,\s*1% low\s*([\d.]+)\s*fps");
                        if (fm.Success && double.TryParse(fm.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ravg) && ravg > 0)
                        {
                            ms = new[] { 1000.0 / ravg };
                        }
                        break;
                    }
                    r.Progress(routeStatus != null ? routeStatus : "Loading route benchmark", Math.Min(95, 10 + 80 * Math.Min(1, secs / 360)));
                }
                else if (timedFrom < 0) r.Progress(deckSeen != null ? "On the deck: timing starts in a moment" : "Loading (about 2 min)", 10 + 75 * Math.Min(1, secs / 150));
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
                if (ownKeys && deckSeen == null && worldSeen == null && !routeStarted && timedFrom < 0 && secs >= 8 && (int)secs - lastPress >= 2)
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
                    try { U.Write(Lab.R(r.Label + "-timed.txt"), $"start_utc={DateTime.UtcNow:o}\r\nseconds={timedSecs}\r\nfrom_s={timedFrom}\r\n"); } catch (Exception ex) { Err($"{r.Label}: could not save timed.txt: {ex.Message}"); }
                    cpuA = CpuTimes();
                    tele = PcCounters.Start(pid, timedSecs, Lab.R(r.Label + "-telemetry.csv"), () => stop);
                    waitsT = PcCounters.StartWaits(pid, timedSecs, Lab.R(r.Label + "-thread-waits.csv"), () => stop);
                    // The card the game draws on (where its video memory is), and its readings once a second: nvidia-smi for an
                    // NVIDIA card (told which card), the Test Lab's own reader for any other (Gpu.cs), into one file of nvidia-smi's columns.
                    var card = Gpu.GameCard(pid); cardStop = false;
                    try { U.Write(Lab.R(r.Label + "-gpu-card.txt"), $"name={card?.Name}\r\nmaker={card?.Vendor}\r\ndriver={card?.DriverShown}\r\ndriver_windows={card?.Driver}\r\nluid={card?.Luid}\r\npci_bus={card?.Bus}\r\nvram_mb={Math.Round(card?.VramMb ?? 0)}\r\n"); } catch (Exception ex) { Err($"{r.Label}: could not save gpu-card.txt: {ex.Message}"); }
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
            if (stagedRouteFile != null) { try { File.Delete(stagedRouteFile); } catch { } }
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

        static readonly HashSet<string> NvProfileDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static bool EnsureNvProfile(string exe)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
            lock (NvProfileDone) { if (!NvProfileDone.Add(exe)) return false; }
            var res = Helper.Request("nvprofile", new[] { exe }, 20000);
            return res.StartsWith("ok", StringComparison.OrdinalIgnoreCase);
        }

    }
}
