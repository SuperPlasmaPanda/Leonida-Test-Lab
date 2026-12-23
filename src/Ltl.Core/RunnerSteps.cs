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

        internal sealed class RouteProgress
        {
            internal string Status, Finished;
            internal int Tries;   // (how often the first zone has begun: again after its picture went black)
            internal bool Started, Flying;   // (Flying: between a zone's start and its end, the part the result is made of)
            // InWorld: the world is shown and the flight is about to start (PresentMon starts then); About: the route's own
            // "about N s once in the world"
            internal bool InWorld;
            internal int About;
            internal RouteResult Result;
            string zoneSecs, zoneName;
            string source;
            long lastLength = -1;
            int seen;

            internal void Poll(string label, string file)
            {
                var path = File.Exists(file) ? file : Lab.R(label + "-ztrx.err");
                if (source != path) { source = path; seen = 0; lastLength = -1; }
                long length;
                try { length = new FileInfo(path).Length; }
                catch (IOException) { return; }
                if (length == lastLength) return;
                var raw = U.Read(path);
                if (raw.Length == 0) return;
                lastLength = length;
                var lines = raw.Split('\n').Where(l => l.Contains("bench route:")).ToArray();
                if (lines.Length < seen) seen = 0;
                while (seen < lines.Length)
                {
                    var line = Regex.Replace(lines[seen], @"^\S+Z\s+\w+\s+\S+:\s*", "").Trim();
                    if (line.Contains("bench route: result-v1|"))
                    {
                        Result = RouteResult.Parse(line);
                        if (Result != null) Finished = Result.Summary();
                        else if (seen == lines.Length - 1) break; // writer may still be appending
                    }
                    else
                    {
                        if (line.Contains("the world is shown") || line.Contains("zone ")) Started = true;
                        if (line.Contains("the world is shown") || line.Contains("screen faded in")) InWorld = true;
                        var ab = Regex.Match(line, @"about (\d+) s once in the world"); if (ab.Success) About = int.Parse(ab.Groups[1].Value);
                        if (line.Contains("bench route: clock ")) { seen++; continue; }   // (the zones' clocks: for cutting PresentMon's capture, not for the events)
                        if (line.Contains("bench route: finished:") && Result == null)
                        {
                            if (seen == lines.Length - 1 && !line.EndsWith(" ms") && !raw.EndsWith("\n")) break;
                            Finished = line;
                        }
                        if (line.Contains("bench route: FAILED:") || line.Contains("bench route: STOPPED:"))
                        {
                            Result = null;
                            Finished = line;
                        }
                        Status = line;
                        // (the flight's own timed part, for the overlay's progress: a zone announces its length ("zone 1
                        // downtown: loading (7 s), then 67 s") and its start; PresentMon's capture is longer only as a
                        // limit, and is cut to the flight when it ends)
                        var zl = Regex.Match(line, @"zone (\d+) ([^:]+): loading \([\d.]+ s\), then ([\d.]+) s");
                        if (zl.Success) { zoneName = "zone " + zl.Groups[1].Value + " " + zl.Groups[2].Value.Trim(); zoneSecs = zl.Groups[3].Value; }
                        if (zoneSecs != null && Regex.IsMatch(line, @"zone \d+ .* start$"))
                            try { U.Write(Lab.R(label + "-route-now.txt"), $"start_utc={DateTime.UtcNow:o}\r\nseconds={zoneSecs}\r\nzone={zoneName}\r\n"); } catch { }
                        if (Regex.IsMatch(line, @"zone \d+ .* start$")) { Flying = true; if (Regex.IsMatch(line, @"zone 1 ")) Tries++; }
                        if (Regex.IsMatch(line, @"zone \d+ .* end:") || Finished != null) Flying = false;
                        if (Finished != null) try { File.Delete(Lab.R(label + "-route-now.txt")); } catch { }
                        if (line.Contains("zone ") || Finished != null) Event($"{label}: {line}");
                    }
                    seen++;
                }
            }
        }

        static void StageRoute(Run r, string exe, string workDir, string routeDir, string routeFile,
            Dictionary<string, string> env, out string routeResultsFile, out ScriptFlight scriptFlight)
        {
            scriptFlight = null;
            // ROUTE=<name|path>: universal fixed-route camera benchmark.
            // - Builds with built-in script-host (e.g. Frontier): native LARP_BENCH_ROUTE, normal input stub.
            // - Builds with VISE already installed (xinput1_4.dll + plugins\): stage larp-bench-route.asi in plugins\.
            // - Builds with a Lua console (a pack with flight=): the same flight as a script (ScriptFlight.cs).
            // - All other builds (Popstar, VODKA, Bandaid, popstar-best, etc.): stage universal ltl-route-bench.dll
            //   as xinput1_4.dll (embeds visecore + bench.rs + LTL_INPUT_GUARD) — works with ZERO VISE install!
            //   On Linux the same flight is libltl-flight.so (bench.rs with linux_host.cpp in VISE's place), put into the game by LD_PRELOAD.
            // FLIGHT=lab: the Lab's own flight even in a build that has a console of its own (to compare the two ways).
            string stagedRouteFile = null;
            bool routeMode = routeFile != null;
            routeResultsFile = null;
            if (routeMode)
            {
                routeResultsFile = Lab.R(r.Label + "-route.txt");
                File.Delete(routeResultsFile); // A stale finish line would end the new run immediately.
                env["LARP_BENCH_ROUTE"] = routeFile;
                env["LARP_BENCH_RESULTS"] = routeResultsFile;
                var exeDir = Path.GetDirectoryName(exe) ?? workDir;
                bool hasBuiltinHost = Directory.Exists(Path.Combine(exeDir, "script-host")) || Directory.Exists(Path.Combine(workDir, "script-host"));
                var existingXinput = Path.Combine(exeDir, "xinput1_4.dll");
                var pluginsDir = new[] { Path.Combine(exeDir, "plugins"), Path.Combine(workDir, "plugins"), Path.Combine(exeDir, "mods", "plugins") }.FirstOrDefault(Directory.Exists);
                string routeModeNote;
                var eng = Engine.OfExe(exe);
                bool labsOwn = r.Has("FLIGHT=lab");
                if (eng != null && eng.Flight != "" && !labsOwn)
                {
                    var say = eng.Flight.Split(' '); var folder = Lab.R(r.Label + "-control");
                    env[say[0]] = folder; foreach (var s in say.Skip(1)) { var kv = s.Split(new[] { '=' }, 2); env[kv[0]] = kv[1]; }
                    scriptFlight = new ScriptFlight(folder, routeFile, routeResultsFile, t => Event($"{r.Label}: {t}"));
                    routeModeNote = eng.Shown + "'s Lua console";
                }
                else if (Os.Processes.FlightHost() is string flight)
                {
                    if (!RouteBench.HasProfiles()) throw new FileNotFoundException("The game profiles of the camera flight are missing: " + Path.Combine(RouteBench.Shipped, "script-host", "profiles"));
                    env["LD_PRELOAD"] = env.TryGetValue("LD_PRELOAD", out var pre) && pre != "" ? pre + ":" + flight : flight;
                    env["LARP_ROUTE_HOST_DIR"] = RouteBench.PrepareHost(); env["LTL_FLIGHT"] = "1";
                    var hostLog = Path.Combine(RouteBench.HostDir, "ltl-flight.log"); try { File.Delete(hostLog); } catch (IOException) { }
                    routeModeNote = "the Lab's own flight add-on" + (labsOwn && eng?.Flight != "" ? $", not {eng.Shown}'s console (FLIGHT=lab)" : "");
                }
                else if (hasBuiltinHost && !labsOwn)
                {
                    if (!r.Has("GUARD=0")) PlaceInputStub(exe);
                    routeModeNote = "built-in script-host";
                }
                else if (File.Exists(existingXinput) && pluginsDir != null)
                {
                    var dstAsi = Path.Combine(pluginsDir, "larp-bench-route.asi");
                    if (!File.Exists(dstAsi))
                    {
                        StagedFile.Copy(Path.Combine(routeDir, "larp-bench-route.asi"), dstAsi, StubList);
                        stagedRouteFile = dstAsi;
                    }
                    routeModeNote = stagedRouteFile != null ? "VISE larp-bench-route.asi" : "existing VISE plugin";
                }
                else
                {
                    Os.OnlyWindows("flying the camera in a build that has no script host of its own (the Lab's is a Windows library)");
                    var dllSrc = RouteBench.Host() ?? throw new FileNotFoundException("The camera-flight benchmark (ltl-route-bench.dll) is not in this Test Lab: " + Path.Combine(RouteBench.Shipped, "ltl-route-bench.dll"));
                    if (!RouteBench.HasProfiles()) throw new FileNotFoundException("VISE's game profiles are missing: " + Path.Combine(RouteBench.Shipped, "script-host", "profiles"));
                    if (File.Exists(existingXinput)) throw new IOException("Cannot stage RouteBench over an existing " + existingXinput);
                    var hostDir = RouteBench.PrepareHost();
                    StagedFile.Copy(dllSrc, existingXinput, StubList);
                    env["LARP_ROUTE_HOST_DIR"] = hostDir;
                    if (!r.Has("GUARD=0")) env["LTL_INPUT_GUARD"] = "1";
                    routeModeNote = "universal ltl-route-bench.dll";
                }
                Event($"{r.Label}: route benchmark enabled ({Path.GetFileName(routeFile)}, {routeModeNote})");
            }
            else if (!r.Has("GUARD=0")) PlaceInputStub(exe);
        }

        // Returns the run's facts when a game run happened (its results folder is then written).
        static RunFacts OneTest(Run r)
        {
            bool prepare = r.Has("PREPARE=1");
            if (r.Lines.Any(l => l.StartsWith("ENGINE="))) { r.Done("not run: this kind of test is no longer supported"); return null; }
            // (GET=advanced, queued by versions before Tracy was taken out: nothing to get any more.)
            if (r.Key("GET") == "advanced") { r.Done("not run: nothing to get (Tracy was taken out of the Test Lab)"); return null; }
            var routeSpec = (r.Key("ROUTE") ?? "").Trim();
            var routeDir = RouteBench.Own;
            string routeFile = null;
            if (!prepare && routeSpec != "")
            {
                routeFile = RouteFile(routeSpec);
                if (!File.Exists(routeFile)) throw new FileNotFoundException("Route not found: " + routeFile);
            }
            var preflight = CheckBenchmark(r.Lines);
            if (!preflight.Ready) { r.Done("not run: " + string.Join(". ", preflight.Errors)); return null; }
            foreach (var warning in preflight.Warnings) Event($"{r.Label}: preflight — {warning}");
            // Timing needs the helper (Windows asks once per session): asked before anything else.
            if (!prepare && !Os.Helper.Ensure()) throw new NeedAdmin();
            // (the same for the recorder on Linux, which asks for its rights by itself: never in the middle of a run, behind the game)
            if (!prepare && (r.Key("AFTER") ?? "0") != "0" && Os.Helper.Recorder() is string noRecorder) Event($"{r.Label}: no recording: {noRecorder}");
            Event("started: " + r.Label);
            r.Progress("Getting ready", 1);
            r.Tree = (r.Key("REPO") ?? "").Trim();

            var extraArgs = (r.Key("ARGS") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            U.Append(Lab.R("run-notes.csv"), $"{r.Label},\"{CurrentWhy.Replace('"', '\'')}\"");

            var build = PrepareBuild(r, prepare);
            if (!build.HasValue) return null;
            var (eng, target, exeLine, deep, plan) = build.Value;
            // 3. How its launcher starts the game.
            var cacheDir = eng.CacheDir(Engine.CacheName(r.Tree), o => Event($"{r.Label}: {eng.Shown} cannot keep its files inside the game's folder; its cache was moved to {o}"));
            // A launcher that keeps its shaders in the player's own %LOCALAPPDATA%\victory (VIctoryLauncher): run with that
            // home, so the shaders and pipelines its players already warmed are used, as its launcher would.
            bool userHome = UserHome(r);
            // (never a disk filled by its shaders: not started with too little room where they go or where its results go)
            if (!prepare && DiskRoom.Short(new[] { userHome ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory") : cacheDir, Lab.Results }, DiskRoom.StartGb) is string noRoom) { r.Done("not run: " + noRoom); return null; }
            if (userHome) { cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory"); Event($"{r.Label}: uses the player's own victory folder ({cacheDir}), where its launcher keeps the warmed shaders"); }
            if (prepare)
            {
                var exeP = exeLine != "" ? exeLine : eng.Built(r.Tree);
                if (Runtimes.Missing(exeP))
                {
                    r.Progress("Downloading runtimes", 9);
                    var rtErr = Runtimes.Ensure(exeP, Lab.R(r.Label + "-runtimes.log"));
                    Event(rtErr == null ? $"{r.Label}: downloaded runtimes ({Runtimes.ComponentsFor(Os.Cards.Main())})" : $"{r.Label}: runtime download failed: {rtErr}");
                }
                var lr = LauncherSetup(r, true, cacheDir);
                if (lr == null) SaveLaunch(r.Tree, new Launch { From = "its own defaults (no launcher found)", Exe = exeP, Dir = Data.TreeOf(Path.GetDirectoryName(exeP)) + Paths.Sep });
                // (A launcher read from its text (launch.ps1) names no exe: the build's own is kept with it, or the BUILD menu,
                // which lists a build outside Builds\ only by its exe, would never show it.)
                else if (string.IsNullOrEmpty(lr.Exe) && lr.From.IndexOf("(its text)", StringComparison.OrdinalIgnoreCase) >= 0 && File.Exists(exeP))
                    SaveLaunch(r.Tree, new Launch { From = lr.From, Exe = exeP, Args = lr.Args ?? "", Dir = string.IsNullOrEmpty(lr.Dir) ? Data.TreeOf(Path.GetDirectoryName(exeP)) + Paths.Sep : lr.Dir, Lines = lr.Lines ?? new string[0] });
                if (ShownFor(r.Key("REPO"), r.Tree, r.Key("SHOWN")) is string shown) U.SetName(U.BuildName(r.Tree), shown);
                r.Done($"done (added {U.BuildName(r.Tree)}{(lr != null ? ", started as " + lr.From : ", with its own defaults")})");
                Event($"added: {U.BuildName(r.Tree)} (in the BUILD menu)");
                // (how it handles its settings, known from the start: BuildSettings)
                try { var prog = lr != null && File.Exists(lr.Exe) ? lr.Exe : exeP; var picked = (r.Key("REPO") ?? "").Trim().Trim('"'); var bn = U.BuildName(r.Tree);
                    if (File.Exists(prog)) Event($"{bn}: its settings were read. {BuildSettings.Read(bn, SettingsInfo.TopDir(r.Tree) ?? (picked != "" && BuildSettings.Inside(r.Tree, picked) ? picked : Data.TreeOf(r.Tree)), prog)}"); }
                catch (Exception ex) { Err($"{r.Label}: its settings could not be read: {ex.Message}"); }
                Event("done: " + r.Label);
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
            var rtExe = launch != null && !string.IsNullOrEmpty(launch.Exe) ? launch.Exe : eng.Built(r.Tree, target);
            if (Runtimes.Missing(rtExe))
            {
                r.Progress("Downloading runtimes", 8);
                var rtErr = Runtimes.Ensure(rtExe, Lab.R(r.Label + "-runtimes.log"));
                Event(rtErr == null ? $"{r.Label}: downloaded runtimes ({Runtimes.ComponentsFor(Os.Cards.Main())})" : $"{r.Label}: runtime download failed: {rtErr}");
            }
            // (only a VIctory build has `victory preload`: another kind's program would be started with words it does not know.
            //  Its own shader preparation, its pack's prepare step, runs before every game start anyway: step 4 below)
            if (r.Has("PRELOAD=1") && eng != Engine.Victory) Event($"{r.Label}: PRELOAD=1 left out: it is VIctory's own preload, and this build is {eng.Shown}; its own shader preparation runs instead (its pack's prepare step)");
            else if (r.Has("PRELOAD=1")) Preload(r, rtExe, cacheDir, userHome);

            // (Skip pressed while it was being built, its launcher read or its shaders preloaded: the game is not started)
            if (r.Skipped) throw new SkipTest();
            // 4. The game, from a fresh copy of the benchmark save.
            var saveCopies = Path.Combine(Lab.Cache, "Save copy");
            try { if (Directory.Exists(saveCopies)) foreach (var d in Directory.GetDirectories(saveCopies)) Directory.Delete(d, true); } catch { }
            var data = Path.Combine(saveCopies, Guid.NewGuid().ToString("N").Substring(0, 8));
            var bench = BenchmarkSave(!string.IsNullOrWhiteSpace(r.Key("ROUTE")));
            if (Directory.Exists(bench)) U.CopyDir(bench, data);
            var saveCheck = SaveEntry(data);
            if (!File.Exists(saveCheck) && !Directory.Exists(saveCheck)) { r.Done("not run: the benchmark save is missing (Benchmark save folder)"); return null; }
            string save = null; try { save = Community.SaveFingerprint(data); } catch (Exception ex) { Err($"{r.Label}: the save's fingerprint could not be made: {ex.Message}"); }   // (now: the game writes into this copy)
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
            // (a launcher's cap for a game in the background is left out, as the benchmark's own keys are: the Test Lab gives
            //  the keyboard back to the person, so a timed game is often a background window. LarpMoreBetter's
            //  background_fps = 30 held its flights at 30 fps, 20 Dec 2026. A test's own line still counts.)
            foreach (var l in launcherLines.Where(l => !benchKeys.Contains(asVictory(l.Split('=')[0])) && !BackgroundCapKey(l.Split('=')[0])).Concat(r.Lines.Skip(1)))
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
                var treeFull = Paths.Folder(Path.GetFullPath(r.Tree));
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
            // Every timed benchmark runs uncapped (the owner, 20 Dec 2026): the build's no-cap lines (Community.NoCapLines: frame rate
            // unlimited, V-sync and frame pacing off, by what its program knows) over its launcher's, and a launcher's other cap
            // keys left out, the test's own too unless it says CAP=keep (a cap explored on purpose). Not for a warm-up (<setup>-warm),
            // which is there to make shaders.
            var uncapped = Uncapped(r, own ?? "VICTORY_", exeLine != "" ? exeLine : rtExe, env);
            // No generated frames in a test (nor in its warm-up, so both make the same shaders), whatever the build or its launcher
            // chose: Thanos ships with FSR 2x on (23 Dec 2026). Kept with the no-cap lines: the Lab's own, over the launcher's.
            {
                var program = exeLine != "" ? exeLine : rtExe; var off = FrameGenOff.Put(own ?? "VICTORY_", w => !string.IsNullOrEmpty(program) && File.Exists(program) && ExeWords.Has(program, w, true), r.Lines.Skip(1), env);
                uncapped.AddRange(off); if (off.Count > 0) Event($"{r.Label}: frame generation is kept off for the test ({string.Join(", ", off.Select(l => l.EndsWith("=") ? l.TrimEnd('=') + " taken out" : l))})");
            }
            env["VICTORY_DATA_DIR"] = data; env["VICTORY_SKIP_BINK"] = "1";
            if (!env.ContainsKey("LARP_GAMERTAG")) env["LARP_GAMERTAG"] = "Benchmark";
            // CARDTIMES=1: the build's own timer of each pass on the card (CardTimes.cs), under the build's prefix like the rest
            // (only VIctory and its forks have that timer: another kind of build is not given a switch it does not know, and the run says so)
            //  (written down for the run's tools, so it is not put on the Card times leaderboard: RunTools.Of)
            if (r.Has("CARDTIMES=1") && eng != Engine.Victory && !eng.VictoryKin) { Event($"{r.Label}: CARDTIMES=1 left out: the pass timer is VIctory's and its forks' own, and {eng.Shown} has none"); U.Write(Lab.R(r.Label + "-cardtimes.txt"), $"card_times=left out ({eng.Shown} has no pass timer)"); }
            else { try { File.Delete(Lab.R(r.Label + "-cardtimes.txt")); } catch { } if (r.Has("CARDTIMES=1")) env["VICTORY_CARD_TIMES"] = "1"; }   // (an earlier try's note of the same name goes)
            // ENTERFROM=<seconds>: the first automatic Enter comes this late (a test of whether an early press upsets loading)
            int enterFrom = EnterFrom(r, 4);
            env["VICTORY_KEYS"] = string.Join(",", Enumerable.Range(2, 74).Select(i => i * 2).Where(t => t >= enterFrom).Select(t => $"{t}:Enter"));
            if (!userHome) env["LOCALAPPDATA"] = cacheDir;
            U.Write(Lab.R(r.Label + "-switches.txt"), string.Join("\r\n", r.Lines.Skip(1).Concat(launcherLines.Select(l => l + "   (from its launcher)"))) + "\r\n");
            // (the uncapped lines in a file of their own: a settings file's lines are read back as the test's own or its launcher's)
            U.Write(Lab.R(r.Label + "-uncapped.txt"), string.Join("\r\n", uncapped) + (uncapped.Count > 0 ? "\r\n" : ""));

            var exe = eng.Built(r.Tree, target);
            if (exeLine != "") exe = exeLine;
            var workDir = r.Tree;
            if (launch != null)
            {
                if (launch.Exe != "" && File.Exists(launch.Exe) && exeLine == "") exe = launch.Exe;
                if (launch.Dir != "" && Directory.Exists(launch.Dir)) workDir = Paths.Bare(launch.Dir);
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
            // them with PIPELINE_WORKERS threads at the start and only IN_WORLD_PIPELINE_WORKERS (2 on 12 threads) once the game
            // is past its startup, which is where a long compile spends most of its time: VODKA 0.7.3 kept 2 of 12 threads busy
            // and went 2.5x faster with more (15 Dec 2026). The in-world limit is there to keep gameplay smooth, which a warm-up
            // does not need, so a warm-up of a build that has both switches (found in its program, any build) gets the in-world
            // limit lifted to every thread but two. PIPELINE_WORKERS is left to the build: it sizes its total by the PC's
            // installed and free RAM (each compile thread holds ~0.5-1.5 GB) and by the graphics driver, and the in-world
            // number is clamped to that total, so a 16 GB PC keeps the few threads its memory allows (setting PIPELINE_WORKERS
            // would bypass all of that: 10 threads on 16 GB). Unless the test or its launcher sets them. Timed runs and Play
            // keep the build's own numbers: workers change how fast shaders are made, not which, and a timed run makes none.
            if (IsWarmUp(r.Label))
            {
                string px = own ?? "VICTORY_", all = px + "PIPELINE_WORKERS", inWorld = px + "IN_WORLD_PIPELINE_WORKERS";
                HashSet<string> has; try { has = BuildMap.SwitchesIn(exe, px); } catch { has = new HashSet<string>(); }
                if (has.Contains(all) && has.Contains(inWorld) && !env.ContainsKey(inWorld))
                {
                    int n = Math.Max(1, Environment.ProcessorCount - 2); env[inWorld] = n.ToString();
                    Event($"{r.Label}: warm-up: {inWorld}={n} (shaders made in the world on up to {n} of {Environment.ProcessorCount} threads, as many as the build's own {all} allows for this PC's memory; the timed runs keep the build's own)");
                }
            }
            var facts = new RunFacts { Label = r.Label, Lines = r.Lines.ToArray(), Save = save, Tree = r.Tree, Exe = exe, Started = r.Start, ExternalAt = "0", Background = "",
                LaunchFrom = launch?.From, LaunchArgs = launch?.Args, LaunchLines = launcherLines };
            if (Os.Helper.PresentMon() == null) GetPresentMon(r);
            var smiDeepFields = r.Has("DEEP=1") ? DeepSmiFields(r) : "";
            var smiLight = LightSmiFields();   // (throttle reasons and the PCIe link: checked once per driver, before the game starts)   // (before the game starts: not inside the timed seconds)
            WriteTools(r, plan, deep, plan.Wpr != "", plan.Rgp);
            RemoveInputStubs();
            bool routeMode = routeFile != null;
            StageRoute(r, exe, workDir, routeDir, routeFile, env, out var routeResultsFile, out var scriptFlight);
            try { Toolchain.PlaceVcRuntime(exe, StubList); } catch (Exception e) { Event($"{r.Label}: the Visual C++ runtime could not be put beside the game: {e.Message}"); }
            if (Os.Processes.Lacks(exe) is string lacks) { r.Done($"not run: {Path.GetFileName(exe)} cannot start on this PC: {lacks}"); return null; }
            var detour = Os.Cards.Detour(); if (detour != null) Event($"{r.Label}: {detour}");
            if (Os.Windows.Locked()) Event($"{r.Label}: {LockedNote}");
            if (Os.Cards.PreferFast(exe)) Event($"{r.Label}: Windows is told to run {Path.GetFileName(exe)} on the fast graphics card (its Settings, Display, Graphics)");
            WaitForThePlayer(r, 10); U.KillGame();   // (only a game of the runner's own: one left from an earlier run)
            r.Progress("Starting the game", 10);
            File.Delete(Lab.R(r.Label + "-timed.txt"));   // (a redo's earlier window)
            // (and everything else an earlier try of this name left: never read or exported as this try's)
            foreach (var old in new[] { "-started-with.txt", "-crash.txt", "-pack-settings.txt", "-overlay.txt", "-timer.txt", "-timer.log", "-gpu-crash.txt", "-presentmon.csv", "-presentmon.done", "-route-now.txt", "-captures-interrupted.txt", "-caption.csv", "-telemetry.csv", "-thread-waits.csv", "-nvidia.csv", "-gpu.csv", "-gpu-card.txt", "-rgp.log", "-memory.csv", "-deck.jpg", "-state.csv", "-presentmon-whole.csv", "-hook.csv", "-hook.json", "-after-cpu.txt", "-after-threads.txt", "-framegen.txt" }) File.Delete(Lab.R(r.Label + old));
            try { foreach (var old in Directory.GetFiles(Lab.Results, r.Label + "-shot-*.jpg")) File.Delete(old); } catch { }
            Data.Forget(r.Label);
            var prevFront = Os.Windows.Front();
            if (!eng.Console) extraArgs = extraArgs.Where((x, i) => !(x == "--console" || (i > 0 && extraArgs[i - 1] == "--console"))).ToList();   // (a VIctory-only argument)
            var gameArgs = eng.Args(r.Key("RUN"), extraArgs);
            // (other engines: their own NAME=value settings from the test are passed on as they are)
            // (a VIctory fork that renamed its settings, SCARLETT_ or VILOCITY_: every VICTORY_ setting the Test Lab or the
            //  test made is passed under the fork's own name too: the save folder, the key presses, the intro skip)
            if (eng.VictoryKin) foreach (var kv in env.Where(p => p.Key.StartsWith("VICTORY_")).ToList()) { var k2 = eng.Env + kv.Key.Substring(8); if (!env.ContainsKey(k2) || r.Lines.Any(l => l.StartsWith(kv.Key + "="))) env[k2] = kv.Value; }   // (the test's own line wins over its launcher's)
            foreach (var d in eng.Defaults) { var kv = d.Split(new[] { '=' }, 2); if (!r.Lines.Any(l => l.StartsWith(kv[0] + "="))) env[kv[0]] = kv[1]; }   // (the pack's own defaults)
            if (SaveLayout.Make(eng, exe, data) is string noSave) { r.Done("not run: the benchmark save could not be given to this build"); Event($"{r.Label}: the benchmark save could not be put into this build's own layout: {noSave}"); return null; }
            if (eng.Save != "") env[eng.Save] = data;   // (this run's copy of the benchmark save, under the name this kind of build knows)
            if (eng != Engine.Victory) foreach (var l in r.Lines.Skip(1)) { if (Regex.IsMatch(l, "^" + eng.Env + @"\w+=")) { var kv = l.Split(new[] { '=' }, 2); env[kv[0]] = kv[1]; } }
            // (where the build's downloaded DLSS, FSR, XeSS and Streamline files are, as its own launcher tells the game: a test's or its launcher's own line wins)
            var runtimeDirs = Runtimes.Folders(exe, eng.Env).Where(kv => !env.ContainsKey(kv.Key)).ToList();
            foreach (var kv in runtimeDirs) env[kv.Key] = kv.Value;
            if (runtimeDirs.Count > 0) Event($"{r.Label}: the game is told where its upscaler files are, as its own launcher tells it: {string.Join(", ", runtimeDirs.Select(kv => kv.Key))}");
            // (a setting of a build nobody told the Test Lab about: passed on as written, and said in the events)
            var asIs = r.Lines.Skip(1).Where(l => QueueCheck.Key(l) != null && QueueCheck.PassedAsIs(QueueCheck.Key(l))).ToList();
            foreach (var l in asIs) env[QueueCheck.Key(l)] = QueueCheck.Value(l);
            // (written down beside the run, as the uncapped lines are: over a launcher's own choice of the same, such as nativ64's adaptive resolution)
            var packLines = new List<string>(); string exactScreen = null;   // (the screen the pack's settings name to the game)
            foreach (var (name, value) in eng.TestSettings(n => env.TryGetValue(n, out var v) ? v : null, size => exactScreen = U.Key(r.Lines, "SCREEN") is { Length: > 0 } chosen ? chosen : size.Split('x') is { Length: 2 } wh && int.TryParse(wh[0], out var sw) && int.TryParse(wh[1], out var sh) ? Os.Desktop.ScreenOfSize(sw, sh) : null)) if (!r.Lines.Any(l => l.StartsWith(name + "="))) { env[name] = value; packLines.Add(name + "=" + value); }
            U.Write(Lab.R(r.Label + "-pack-settings.txt"), string.Join("\r\n", packLines) + (packLines.Count > 0 ? "\r\n" : ""));   // (after the test's own settings: one of the pack's may name one of those)
            if (asIs.Count > 0) Event($"{r.Label}: {asIs.Count} setting{(asIs.Count == 1 ? "" : "s")} the Test Lab does not know, passed to the game as written: {string.Join(", ", asIs.Select(QueueCheck.Key))}");
            // The build's own shader preparation (precompile / prepare-shaders / preload), once per program and cache, before
            // its first benchmark (BuildPrep.cs). With the run's environment so far: its switches and caches, no input script.
            { var prepWhy = PrepareBuild(r, exe, gameArgs, workDir, env, eng.Env); if (r.Skipped) throw new SkipTest(); if (prepWhy != null) { r.Done(prepWhy); return null; } }   // (Skip closes the program that prepares them)
            var presetScript = r.Key("INPUT_SCRIPT");
            if (presetScript != null && !string.IsNullOrEmpty(eng.Env) && !env.Keys.Any(k => k.EndsWith("_INPUT_SCRIPT", StringComparison.OrdinalIgnoreCase)))
            {
                if (presetScript != "" && !File.Exists(presetScript)) throw new FileNotFoundException("Preset input script was not found.", presetScript);
                env[eng.Env + "INPUT_SCRIPT"] = presetScript;
            }
            SetDefaultInput(r.Label, r.Key("EXTERNAL"), routeMode, !r.Has("PRESS=0"), eng.Env, env);
            // The build's NVIDIA shader-heap setting (0x001abc0f) in the driver's profile, written by the helper (NvHeap.cs)
            // once per exe per session; every outcome but "already there" is an event.
            try
            {
                if (string.Equals(Os.Cards.Main()?.Vendor, "nvidia", StringComparison.OrdinalIgnoreCase) && EnsureNvProfile(exe) is string nv
                    && !nv.StartsWith("ok already", StringComparison.OrdinalIgnoreCase) && !nv.StartsWith("skip", StringComparison.OrdinalIgnoreCase))
                    Event($"{r.Label}: NVIDIA shader-heap profile: {nv}");
            }
            catch (Exception ex) { Event($"{r.Label}: NVIDIA shader-heap profile: error: {ex.Message}"); }
            // No controller reaches the game: the larp forks read pads through SDL (a DualSense over USB or Bluetooth), which the
            // stand-in xinput1_4.dll does not cover, and their DUALSENSE=0 only turns haptics off. With this, SDL skips every device.
            if (!r.Has("GUARD=0")) env["SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT"] = "0x0000/0x0001";
            // The Lab hook (hook\SPEC.md): a build that carries it keeps its block for the Lab; one without it ignores this.
            // HOOK=0: not asked (what the hook costs when a build carries it and nothing reads it). HOOK=2 (or CARDTIMES=1): read in detail.
            if (!r.Has("HOOK=0")) env["LTL_HOOK"] = "1";
            // WPR=<profiles>: a Windows Performance Recorder trace of the whole run (the helper runs wpr.exe, which comes
            // with Windows): Results\Internal\<run>-wpr.etl. VirtualAllocation records every VirtualAlloc/VirtualFree
            // with its call stack (who holds the big blocks); ReferenceSet/ResidentSet the pages in memory.
            var wprProfiles = plan.Wpr; bool wprOn = false;
            if (wprProfiles != "" && Captures.MakeRoom(Captures.TraceMbPerSecond * 300L, r.Label, Event) is string noWpr) { Event($"{r.Label}: no recording of the run: {noWpr}"); wprProfiles = ""; }
            if (wprProfiles != "")
            {
                var a = Os.Helper.Request("wpr", new[] { "start", r.Label, wprProfiles }, 130000);
                wprOn = a.StartsWith("ok"); Event($"{r.Label}: {(Os.Name == "Linux" ? "recording" : "WPR trace")} {(wprOn ? "started (" + a.Substring(2).Trim() + ")" : "not started: " + a)}");
            }
            // RGP=1: AMD's panel must be waiting before the game starts (its driver connects when the game makes its device).
            Rgp.Session rgpSession = null;
            if (plan.Rgp && Captures.MakeRoom(RgpMb, r.Label, Event) is string noRgp) { Event($"{r.Label}: no Radeon GPU Profiler capture: {noRgp}"); plan.Rgp = false; }
            if (plan.Rgp)
            {
                rgpSession = Rgp.Start(r.Label, exe, out var rgpWhy);
                if (rgpSession != null) { AddTool(rgpSession.P.Id); Event($"{r.Label}: AMD's Radeon Developer Panel is waiting for the game (one frame is captured after the timed seconds)"); }
                else { plan.Rgp = false; Event($"{r.Label}: no Radeon GPU Profiler capture: {rgpWhy}"); }
            }
            facts.Measurement = Measurement.Capture(routeFile, workDir, env, !r.Has("PRESS=0"));
            KeyScripts.ForBuild(eng, env);   // (after the measurement: it keeps the script file's checksum)
            lifetime.Advance(RunLifetime.Phase.Launch);
            if (r.Skipped) throw new SkipTest();
            var game = LaunchGame(r, exe, gameArgs, workDir, env);
            // (as Play does: a desktop that opens a full-screen game beside the Lab, whichever screen the game asked for; nothing on Windows)
            if (game is int started && exactScreen != null) { var fill = exactScreen; System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { Os.Windows.FillScreen((uint)started, fill); } catch { } }); }
            if (!game.HasValue) return null;
            if (wprOn && Os.Name == "Linux") { var g = Os.Helper.Request("wpr", new[] { "game", r.Label, game.Value.ToString() }, 15000); if (!g.StartsWith("ok")) Event($"{r.Label}: the recorder was not told which program is the game: {g}"); }
            var session = new BenchmarkSession
            {
                Run = r, Facts = facts, Plan = plan, Rgp = rgpSession, Wpr = wprOn,
                Cache = cacheDir, Environment = env, Prefix = own, PreviousWindow = prevFront,
                RouteLog = routeResultsFile, Flight = scriptFlight, SmiDeep = smiDeepFields, SmiLight = smiLight
            };
            lifetime.Advance(RunLifetime.Phase.Capture);
            return MeasureGame(session, game.Value);
        }

        sealed class BenchmarkSession
        {
            public Run Run;
            public RunFacts Facts;
            public ToolPlan Plan;
            public Rgp.Session Rgp;
            public ScriptFlight Flight;   // (a build that flies by a Lua script: null for every other)
            public bool Wpr;
            public Dictionary<string, string> Environment;
            public IntPtr PreviousWindow;
            public string Cache, Prefix, RouteLog, SmiDeep, SmiLight;
        }

        // ENTERFROM=<seconds> (4 to 140), else first: when the first automatic Enter comes, by the build's own key list or in its window
        static int EnterFrom(Run r, int first)
        {
            var ef = r.Lines.Skip(1).FirstOrDefault(l => l.StartsWith("ENTERFROM=", StringComparison.OrdinalIgnoreCase));
            return ef != null && int.TryParse(ef.Substring(10).Trim(), out var v) ? Math.Max(first, Math.Min(140, v)) : first;
        }

        static RunFacts MeasureGame(BenchmarkSession session, int pid)
        {
            var r = session.Run;
            var facts = session.Facts;
            var exe = facts.Exe;
            var plan = session.Plan;
            var rgpSession = session.Rgp;
            var wprOn = session.Wpr;
            var deep = r.Has("DEEP=1");
            var cacheDir = session.Cache;
            LabScreen.Now.BenchOverlayOn(pid, r.Label);
            var own = session.Prefix;
            var env = session.Environment;
            var prevFront = session.PreviousWindow;
            var routeResultsFile = session.RouteLog;
            bool routeMode = routeResultsFile != null;
            var smiDeepFields = session.SmiDeep;
            int pressFrom = EnterFrom(r, 8);
            var smiLight = session.SmiLight;
            int limit = int.TryParse(r.Key("MAXSECONDS"), out var lm) ? lm : 420;
            // 5. Find the deck, time 30 s, take pictures (or run the fixed camera route when ROUTE= is set).
            bool byDeck = !routeMode; int extAt = routeMode ? int.MaxValue : 240;
            if (routeMode) limit = Math.Max(limit, 1200);
            RouteResult routeResult = null;
            var flight = new RouteProgress();
            // (TIMED=: how many seconds are timed; 30 unless the test says otherwise)
            int timedSecs = Report.TimedSeconds(r.Key("TIMED")); limit += Math.Max(0, timedSecs - 30);
            var ext = routeMode ? null : r.Key("EXTERNAL"); if (int.TryParse(ext, out var fixedAt)) { byDeck = false; extAt = fixedAt; limit = Math.Max(limit, fixedAt); }   // (asked to be timed later than its limit: it was always closed before)
            // EXTERNAL=world[:N]: for any engine. The world is told by GameWatch.CheckWorld; timing starts when nothing is
            // being compiled any more, min(N, 30) s after the world at the earliest, max(N, 180) s at the latest.
            bool byWorld = false; int worldWait = 30; double? worldSeen = null; bool worldTimed = false;   // (worldTimed: a deck run timed from the world, its deck not recognised)
            if (ext != null && ext.StartsWith("world")) { byWorld = true; byDeck = false; extAt = int.MaxValue; var wm = Regex.Match(ext, @"^world:(\d+)$"); if (wm.Success) worldWait = int.Parse(wm.Groups[1].Value); }
            bool deckOk = Data.DeckOk();
            var started = DateTime.Now; double begun = Clock; var shots = new HashSet<int>(); string why = $"stopped after {limit} s"; double pastLimitBusy = -1; bool pastLimitNoted = false, agentRun = r.Has("FROM=agent");
            // A warm-up is there to make the shaders: no time limit ends it while they are still being made (nativ64 1.8.6 made them
            // for far longer than the 240 s after which a run is timed without its deck, behind a black screen, 21 Dec 2026).
            bool warmUp = IsWarmUp(r.Label), patient = agentRun || warmUp, warmWaits = false;
            double? deckSeen = null; int timedFrom = -1; bool focusBack = false; double timingStart = 0;
            Thread tele = null, cardRec = null, hookT = null; bool cardStop = false; int smiPid = 0; Dictionary<int, double> cpuA = null;
            var doneFile = Lab.R(r.Label + "-presentmon.done"); double[] ms = null; var captionMs = new List<double>(); bool adopted = false;
            // A build without VICTORY_KEYS cannot press through its own start screens: Enter is then sent to
            // the game's window (to that window only) every 2 s until the deck is seen, 150 s at most.
            bool ownKeys = !r.Has("PRESS=0"); int lastPress = 0, pressed = 0; bool unsettled = false, moreKeys = false;   // (any build: the Test Lab presses, whatever the build's own key script does)
            // Memory through the whole run, every 5 s: <run>-memory.csv. "Committed" is memory Windows has promised to programs
            // (RAM plus the page file); when it reaches its limit, programs are closed. One warning at 90% of the limit.
            var memRows = new List<string> { "time_s,game_committed_mb,game_in_ram_mb,windows_committed_mb,windows_commit_limit_mb,ram_free_mb,memory_stall_pct" };   // (the last: Linux only, see MemoryStall)
            double memGamePeak = 0, memSysPeak = 0, memLimit = 0, memLastPct = 0; int memTick = -5; bool memWarned = false; var memRecent = new Queue<double>();
            // How far the game got: started -> window -> drawing -> in the world -> on the deck -> timed.
            int stage = 0; var draws = new List<double>(); double drawsMax = 0; var stageAt = new double[6]; Thread waitsT = null;
            // (the driver's own shader cache too: a game that fills it while timed is still making shaders)
            Card dcCard = null; long dc0 = 0; try { dcCard = Os.Cards.Main(); dc0 = Os.Cards.DriverCacheBytes(dcCard); } catch { }
            long cache0 = 0; int cacheN0 = 0; try { if (Directory.Exists(cacheDir)) { var fi = new DirectoryInfo(cacheDir).GetFiles("*", SearchOption.AllDirectories); cache0 = fi.Sum(x => x.Length); cacheN0 = fi.Length; } } catch { }
            if (ownKeys) Event($"{r.Label}: the Test Lab presses Enter in the game's window through the start screens (PRESS=0 turns this off)");
            // What the game is doing, from signals every build gives off (GameWatch): kept in <run>-state.csv and told when it
            // changes (after three readings in a row). It only watches for now: nothing is decided from it yet.
            // Whether the game is still making shaders, from its shader caches (CacheWatch): the build's own and the driver's.
            var cacheFolders = new List<string> { cacheDir }; foreach (var ck in new[] { "VICTORY_CACHE_DIR", (own ?? "VICTORY_") + "CACHE_DIR" }) if (env.TryGetValue(ck, out var cdw)) cacheFolders.Add(cdw);
            foreach (var cf in cacheFolders) if (!string.IsNullOrEmpty(cf)) try { Directory.CreateDirectory(cf); } catch { }
            string[] driverFolders = null; try { driverFolders = Os.Cards.DriverCacheDirs(dcCard); } catch { }
            var cacheWatch = new CacheWatch(cacheFolders, driverFolders);
            Event($"{r.Label}: shaders being made are told from writes in " + (cacheWatch.Watching ? string.Join(", ", cacheWatch.Folders) : "no folder (none to watch): the game's CPU and disk writes are used"));
            var watch = new GameWatch { ShaderBytes = () => cacheWatch.ShaderBytes }; var watchRows = new List<string> { GameWatch.Header }; int watchTick = -2, watchSame = 0; bool cardFullSaid = false; string watchTold = "starting", watchLast = "starting";
            Action watchSave = () => { try { File.WriteAllLines(Lab.R(r.Label + "-state.csv"), watchRows); } catch (Exception ex) { Err($"{r.Label}: could not save state.csv: {ex.Message}"); } };
            // Was the player moved while timed? Only a person can move them: the Test Lab's own key presses stop before the
            // timing, a build's input script is the benchmark itself, and controllers are kept from the game (GUARD). A person's
            // keyboard and mouse reach the game only while its window has the keyboard. So: Windows saw a key or the mouse
            // while the game's window was in front. What the pictures show is not used: the camera turns and the player idles,
            // so a picture can fail to match the reference views of the spot with nobody touching anything (issue #1).
            uint inputTick = 0; double? inputAt = null;
            void WatchInput(double secs)
            {
                if (inputAt != null || secs > timingStart + timedSecs) return;
                uint now = Os.Windows.LastInputTick();
                if (now != inputTick && Os.Windows.FrontProcess() == (uint)pid) { inputAt = secs; Event($"{r.Label}: a person's keyboard or mouse reached the game's window at {(int)secs} s, while timed: not counted"); }
                inputTick = now;
            }
            // Was the game the window in front while timed? (the Test Lab gives the keyboard back to the person once the game's
            // window opens: a person using the PC leaves the game in the background, and some builds slow down there)
            double focusAt = -1;
            void WatchFocus(double secs)
            {
                if (secs > timingStart + timedSecs) return;
                double dt = focusAt < 0 ? 0 : Math.Min(5, secs - focusAt); focusAt = secs;
                if (facts.ShownOn == null) try { facts.ShownOn = Os.Windows.ShownOn(Os.Windows.Largest((uint)pid)); if (facts.ShownOn != null) Event($"{r.Label}: shown on {facts.ShownOn}"); } catch { }
                facts.TimedSeenS = (facts.TimedSeenS ?? 0) + dt;
                if (Os.Windows.FrontProcess() == (uint)pid) facts.InFrontS = (facts.InFrontS ?? 0) + dt;
                else if (dt > 0) try { if (Os.Windows.Over(Os.Windows.Front(), Os.Windows.Largest((uint)pid))) facts.CoveredS = (facts.CoveredS ?? 0) + dt; } catch { }
            }
            // What the build says it started with, once, as soon as its log has it; and frame generation at work, the moment the
            // log shows it (<run>-started-with.txt; the finished run's settings check has the last word).
            string startedWith = null; bool fgSaid = false; int logTick = -5;
            void WatchSettings(double secs)
            {
                if ((int)secs - logTick < 5 || (startedWith != null && fgSaid) || timedFrom >= 0) return; logTick = (int)secs;
                try
                {
                    var log = new[] { "-ztrx.log", "-ztrx.err" }.SelectMany(x => U.Head(Lab.R(r.Label + x), 1 << 20)).ToList();
                    if (startedWith == null && StartedWith.Read(log) is { Count: > 0 } said)
                    {
                        startedWith = StartedWith.Words(said); U.Write(Lab.R(r.Label + "-started-with.txt"), string.Join("\r\n", said.Select(x => $"{x.Key}={x.Value} ({x.From})")) + "\r\n");
                        Event($"{r.Label}: the build says it started with {(startedWith == "" ? "its default picture settings" : startedWith)}");
                    }
                    if (!fgSaid && FrameGen.FromLog(log) is string on) { fgSaid = true; Event($"{r.Label}: frame generation is ON in this game ({on}): a result with generated frames is not counted"); }
                }
                catch (Exception ex) { Err($"{r.Label}: could not read its settings from its log: {ex.Message}"); logTick = int.MaxValue - 10; }
            }
            void ObserveScene(double secs, IntPtr gw)
            {
                WatchSettings(secs);
                if ((int)secs - memTick >= 5)
                {
                    memTick = (int)secs;
                    try
                    {
                        var gp = Process.GetProcessById(pid); double gc = gp.PrivateMemorySize64 / 1048576.0, gws = gp.WorkingSet64 / 1048576.0;
                        if (Os.Pc.Memory(out var sysUsed, out var sysLimit, out var ramFree))
                        {
                            memRows.Add($"{(int)secs},{gc:0},{gws:0},{sysUsed:0},{sysLimit:0},{ramFree:0},{(Os.Pc.MemoryStall() is double st ? st.ToString("0.##", U.Inv) : "")}");
                            memGamePeak = Math.Max(memGamePeak, gc); memSysPeak = Math.Max(memSysPeak, sysUsed); memLimit = sysLimit;
                            // (the highest of the last half minute: the sample after a game has died is already low again)
                            memRecent.Enqueue(sysLimit > 0 ? 100 * sysUsed / sysLimit : 0); while (memRecent.Count > 6) memRecent.Dequeue(); memLastPct = memRecent.Max();
                            if (!memWarned && memLastPct >= 90) { memWarned = true; Event($"{r.Label}: {Os.Name} is nearly out of memory at {(int)secs} s: {sysUsed / 1024:0.0} of {sysLimit / 1024:0.0} GB committed (the game holds {gc / 1024:0.0} GB). A bigger {Words.PageFile} gives more room"); }
                        }
                    }
                    catch { }
                }
                {
                    var cap0 = Os.Windows.Caption(gw); var dm = Regex.Match(cap0, @"(\d+)\s*draws/frame"); double dv = 0;
                    if (dm.Success && double.TryParse(dm.Groups[1].Value, out dv)) { drawsMax = Math.Max(drawsMax, dv); if (timedFrom >= 0 && secs <= timingStart + timedSecs) draws.Add(dv); }
                    int st = gw == IntPtr.Zero ? 0 : 1; if (dm.Success && dv > 0 || Regex.IsMatch(cap0, @"\d\s*fps")) st = 2; if (drawsMax >= 1000 || worldSeen != null) st = 3; if (deckSeen != null) st = 4; if (timedFrom >= 0 && deckSeen != null) st = 5;
                    for (int si = stage + 1; si <= st; si++) stageAt[si] = secs;
                    stage = Math.Max(stage, st);
                }
            }

            bool StartTiming()
            {
                if (byDeck) SaveShot(pid, Lab.R(r.Label + "-deck.jpg"));
                File.Delete(doneFile);
                inputTick = Os.Windows.LastInputTick();
                // (a flight's capture has each frame's start on Windows' performance counter, to be cut to the zones: FlightTrim)
                var a = Os.Helper.Request("time", routeMode ? new[] { pid.ToString(), timedSecs.ToString(), r.Label, "qpc" } : new[] { pid.ToString(), timedSecs.ToString(), r.Label }, 15000);
                if (!a.StartsWith("ok")) { why = "not timed: " + a; Event($"{r.Label}: {why}"); return false; }
                double secs = Clock - begun; timedFrom = (int)secs; timingStart = secs; facts.ExternalAt = timedFrom.ToString();
                facts.Measurement.Trigger = byWorld || worldTimed ? "world:" + worldWait : !byDeck ? "fixed:" + extAt : deckSeen != null ? "deck" : "deck-timeout";
                facts.Measurement.Seconds = timedSecs; facts.ScreenHz = Os.Windows.PrimaryHz();
                // (the timed window, for checks against the game's log and memory.csv: ab_summary)
                try { U.Write(Lab.R(r.Label + "-timed.txt"), $"start_utc={DateTime.UtcNow:o}\r\nseconds={timedSecs}\r\nfrom_s={timedFrom}\r\n{(Os.Windows.Locked() ? "pc_locked=1\r\n" : "")}"); } catch (Exception ex) { Err($"{r.Label}: could not save timed.txt: {ex.Message}"); }
                cpuA = CpuTimes();
                tele = Os.Counters.Record(pid, timedSecs, Lab.R(r.Label + "-telemetry.csv"), () => stop || Volatile.Read(ref cardStop), () => cacheWatch.ShaderBytes);
                if (!routeMode) waitsT = Os.Counters.RecordWaits(pid, timedSecs, Lab.R(r.Label + "-thread-waits.csv"), () => stop || Volatile.Read(ref cardStop));   // (a flight's: from its own start, WatchFlight)
                // A build with the Lab hook (HookReader) tells its own timings: <run>-hook.csv and .json.
                hookT = HookRecord.Start(pid, timedSecs, r.Label, r.Has("HOOK=2") || r.Has("CARDTIMES=1") || (LabScreen.Now.BenchOverlayMode == "detailed" && LabScreen.Now.Open && !r.Has("HOOK=1")) ? HookReader.Detail : HookReader.Frames, () => stop || Volatile.Read(ref cardStop), Event);   // (cardStop: the timing is over, also when a flight ends before its capture's length)   // (the Detailed overlay shows the card's heaviest work: in detail; HOOK=1 keeps it light)
                // The card the game draws on (where its video memory is), and its readings once a second: nvidia-smi for an
                // NVIDIA card (told which card), the Test Lab's own reader for any other (Gpu.cs), into one file of nvidia-smi's columns.
                // (a driver that does not tell what a game uses, such as nouveau: on a PC with one card it is that one)
                var meant = Os.Cards.Main(); var card = Os.Cards.GameCard(pid) ?? (Os.Cards.All().Count == 1 ? meant : null); cardStop = false;
                if (card != null && meant != null && card.BusId != meant.BusId) Event($"{r.Label}: the game draws on {card.Name}, not on {meant.Name}: its result is that card's");
                try { if (card == null) File.Delete(Lab.R(r.Label + "-gpu-card.txt")); else U.Write(Lab.R(r.Label + "-gpu-card.txt"), $"name={card.Name}\r\nmaker={card.Vendor}\r\ndriver={card.DriverShown}\r\ndriver_windows={card.Driver}\r\nluid={card.Luid}\r\npci_bus={card.Bus}\r\nvram_mb={Math.Round(card.VramMb)}\r\n"); } catch (Exception ex) { Err($"{r.Label}: could not save gpu-card.txt: {ex.Message}"); }
                var smi = Os.Cards.NvidiaSmi;
                bool readCard = plan.Smi || r.Has("DEEP=1");
                if (readCard && card != null && (card.Vendor != "nvidia" || smi == null))   // (an NVIDIA card with the free driver, nouveau, has no nvidia-smi)
                {
                    cardRec = Os.Cards.Record(card, timedSecs + 5, r.Has("DEEP=1") ? 100 : 1000, Lab.R(r.Label + "-gpu.csv"), () => stop || Volatile.Read(ref cardStop));
                    Event($"{r.Label}: the game draws on {card.Name}: its readings from {(Os.Name != "Windows" ? "its driver" : card.Vendor == "amd" ? "AMD's display library and Windows" : card.Vendor == "intel" ? "Intel's graphics library and Windows" : "Windows")}");
                }
                else if (smi != null && readCard)
                {
                    const string basic = "timestamp,power.draw,power.limit,temperature.gpu,clocks.gr,clocks.mem,utilization.gpu,utilization.memory,memory.used,memory.total,fan.speed,pstate";
                    bool deepSmi = r.Has("DEEP=1"); var extra = (deepSmi ? smiDeepFields : "") + string.Concat(smiLight.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Where(f => !(deepSmi ? smiDeepFields : "").Contains(f)).Select(f => "," + f));   // (DEEP=1: its extra fields, checked before the game started)
                    try
                    {
                        smiPid = Os.Processes.Start(smi, $"--query-gpu={basic}{extra} --format=csv,nounits -lms {(deepSmi ? 100 : 1000)}{(card != null && card.Vendor == "nvidia" && card.BusId != "" ? " --id=" + card.BusId : "")}", Lab.Results, Lab.R(r.Label + "-gpu.csv"), Lab.R(r.Label + "-gpu.err"));
                        AddTool(smiPid);
                    }
                    catch { }
                }
                return true;
            }

            // What the game's threads wait for is one sum, not one row a second, so a flight's cannot be cut to it afterwards as the other
            // readings are: it begins when the camera flies, not with the loading before it, and again when the flight does.
            int waitsFor = 0;
            void WatchFlight()
            {
                int now = flight.Tries; if (timedFrom < 0 || now == waitsFor) return;
                Volatile.Write(ref waitsFor, now); waitsT?.Join(3000);
                waitsT = Os.Counters.RecordWaits(pid, timedSecs, Lab.R(r.Label + "-thread-waits.csv"), () => stop || Volatile.Read(ref cardStop) || Volatile.Read(ref waitsFor) != now);
            }

            void ReadTiming()
            {
                if (smiPid != 0) { StopTool(smiPid); smiPid = 0; }
                Volatile.Write(ref cardStop, true); cardRec?.Join(3000);
                tele?.Join(8000); waitsT?.Join(3000); hookT?.Join(3000);
                facts.Background = Background(cpuA, routeMode ? Math.Max(1, (int)(Clock - begun - timingStart)) : timedSecs);
                if (!routeMode) WatchInput(timingStart + timedSecs);   // (the last second of the timing. A flight is over already: whoever moves the mouse then has not touched it)
                var endShot = Lab.R(r.Label + "-shot-end.jpg"); SaveShot(pid, endShot);
                why = byDeck ? (deckSeen != null ? $"external: timed by {FrameTimer.Name} for {timedSecs} s from the deck ({timedFrom} s)" : worldTimed ? $"external: timed by {FrameTimer.Name} from {timedFrom} s, once the game was in its world with nothing being compiled (the deck was not recognised in the pictures)" : $"external: timed by {FrameTimer.Name} from {timedFrom} s (the deck was not recognised)") : $"external: timed by {FrameTimer.Name} from {timedFrom} s";
                // (runs with capture tools go on a leaderboard of their own: one per set of tools)
                var setNow = RunTools.SetName(new[] { deep ? "Deep" : null, wprOn ? RunTools.Recorder : null, rgpSession != null ? "RGP" : null, env.ContainsKey("VICTORY_CARD_TIMES") ? "Card times" : null });
                if (setNow != "") why += $"; with {setNow} (its own leaderboard)";
                if (r.Has("GUARD=0")) why += "; controllers could reach the game (GUARD=0), so a moved player is not ruled out";
                var completion = U.Read(doneFile).Trim();
                if (completion != "done") facts.Rejection = completion == "" ? "capture timed out" : completion;
                // (a flight that failed or was stopped has its reason in its own last line; what was captured of it is no result)
                bool noFlight = routeMode && routeResult == null, sawFrames = routeMode && FlightTrim.LastQpc(Lab.R(r.Label + "-presentmon.csv")) > 0;
                if (noFlight) { facts.Rejection = null; try { File.Delete(Lab.R(r.Label + "-presentmon.csv")); } catch { } }
                else if (routeMode)
                {
                    // (a flight: PresentMon's capture is cut to the zones' own frames; the flight's own length is what was timed)
                    var flightLog = routeResultsFile != null && File.Exists(routeResultsFile) ? routeResultsFile : Lab.R(r.Label + "-ztrx.err");
                    var cutWhy = FlightTrim.CutFile(Lab.R(r.Label + "-presentmon.csv"), flightLog, out var flown);
                    if (cutWhy != null) { Event($"{r.Label}: {FrameTimer.Name}'s capture could not be cut to the flight: {cutWhy}"); facts.Rejection = facts.Rejection ?? FrameTimer.Name + "'s capture could not be cut to the flight: " + cutWhy; try { File.Delete(Lab.R(r.Label + "-presentmon.csv")); } catch { } }
                    else { Event($"{r.Label}: {FrameTimer.Name}'s capture cut to the flight's own {flown:0.0} s"); timedSecs = (int)Math.Round(flown); facts.Measurement.Seconds = timedSecs; if (FlightTrim.CutReadings(r.Label, flightLog) is string kept) Event($"{r.Label}: the PC's and the card's readings could not be cut to the flight: {kept}"); }
                }
                var t = PmTable.Load(Lab.R(r.Label + "-presentmon.csv"));
                ms = t == null ? new double[0] : Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).Where(v => v > 0).OrderBy(v => v).ToArray();
                if (inputAt != null)
                {
                    int redo = int.TryParse(r.Key("REDO"), out var rd) ? rd : 0;
                    if (redo < 2) Data.Enqueue($"a-redo-{r.Label}.txt", r.Lines.Where(l => !Regex.IsMatch(l, "^(REDO|FETCH)=")).Select(l => l == "LAUNCHER=capture" ? "LAUNCHER=1" : l).Concat(new[] { "REDO=" + (redo + 1) }));
                    why = $"not counted: the game's window had a person's keyboard or mouse while timed ({(int)inputAt.Value} s)" + (redo < 2 ? ", run again" : ""); ms = null;
                }
                else if (noFlight) ms = null;
                else if (ms.Length == 0 && captionMs.Count >= Math.Max(8, timedSecs / 2))
                {
                    ms = captionMs.OrderBy(v => v).ToArray();
                    try { File.WriteAllLines(Lab.R(r.Label + "-caption.csv"), new[] { "ms_per_frame_from_window_title" }.Concat(captionMs.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)))); } catch { }
                    why = $"external: timed from the game's window title for {timedSecs} s" + (deckSeen != null ? $" from the deck ({timedFrom} s)" : $" from {timedFrom} s") + " (" + FrameTimer.Name + " saw no frames: the PC is locked or its screen is off; one value a second, so lows are not comparable)";
                    Event($"{r.Label}: {FrameTimer.Name} saw no frames, so the game's own ms/frame from its window title is used ({captionMs.Count} values)");
                    if (!sawFrames) PauseForNoFrames(r.Label);
                }
                else if (ms.Length == 0) { why = "not timed: " + FrameTimer.Name + " recorded no frames (see " + r.Label + "-presentmon.err)"; if (!sawFrames && !Crash.CardLost(r.Label, started)) PauseForNoFrames(r.Label); }   // (a crash of this game says nothing of the next one, nor does a flight whose frames were seen and could not be cut)
                // A start screen or menu, not the game: a flat 30 fps where the deck was never recognised, with next to nothing
                // drawn (or, for a build whose title gives no draw count, nothing to say it was the game). Not counted.
                if (ms != null && ms.Length > 0 && deckSeen == null && worldSeen == null && !routeMode)   // (a run the watch saw in the world is the game, whatever its frame rate; a flight's own route says it was in the world)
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
            }

            double flyFrom = -1, flyTo = -1;
            void CheckTimedScene()
            {
                // Shaders made while timed (the game was settled when the timing started, then wrote to disk again): the frame
                // times have compile hitches in them. Not counted, and run once more; a second time it is kept, with a note.
                if (ms != null && ms.Length > 0 && (byWorld || worldTimed) && timedFrom >= 0)
                {
                    string wr = watch.Written(timingStart, timingStart + timedSecs);
                    if (unsettled) why += $" (still writing to disk when timed, {wr}: shaders may have been compiled)";
                    else if (watch.Compiled(timingStart, timingStart + timedSecs))
                    {
                        int redo = int.TryParse(r.Key("REDO"), out var rd2) ? rd2 : 0;
                        if (redo < 1) { Data.Enqueue($"a-redo-{r.Label}.txt", r.Lines.Where(l => !Regex.IsMatch(l, "^(REDO|FETCH)=")).Select(l => l == "LAUNCHER=capture" ? "LAUNCHER=1" : l).Concat(new[] { "REDO=" + (redo + 1) })); why = $"not counted: shaders were compiled while timed ({wr}), run again"; Event($"{r.Label}: {why}"); ms = null; }
                        else why += $" (shaders compiled while timed, {wr}, a second time: kept)";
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
            }

            try
            {
                while (true)
                {
                    Sleep(1000);
                    double secs = Clock - begun;
                    if ((int)secs - watchTick >= 2)
                    {
                        watchTick = (int)secs; var ww = Os.Windows.Largest((uint)pid); watchRows.Add(watch.Row(watch.Take(pid, ww, secs, timedFrom >= 0), cacheWatch.Changes));   // (light while timed: see GameWatch.Take)
                        // (a game, or a warm-up, making so many shaders that a disk is nearly full: stopped before it fills it)
                        if (DiskRoom.Short(cacheFolders.Concat(new[] { Lab.Results }), DiskRoom.StopGb) is string full) { why = "stopped: " + full; Event($"{r.Label}: {why}"); SaveShot(pid, Lab.R(r.Label + "-shot-end.jpg")); break; }
                        if (!cardFullSaid && GameWatch.CardNearlyFull(watch.Last?.Vram ?? 0, Os.Cards.Main()?.VramMb ?? 0)) { cardFullSaid = true; Event($"{r.Label}: the game holds {watch.Last.Vram / 1024:0.0} GB of the card's {Os.Cards.Main().VramMb / 1024:0.0} GB of video memory: nearly full. It gets slower from here" + (Os.Name == "Linux" ? ", and some of NVIDIA's Linux drivers (620) stop the whole desktop when it is full" : "") + ". Lower textures or resolution help"); }
                        // (a deck run watches for the world too: when its pictures never match the deck's, at another size, window
                        //  mode or lighting, or with the camera already turning, it is timed from the world instead of a fixed time)
                        if ((byWorld || byDeck) && timedFrom < 0 && worldSeen == null)
                        {
                            var capW = Regex.Match(Os.Windows.Caption(ww), @"(\d+)\s*draws/frame");   // (a bonus sign, for builds whose window title has it)
                            watch.CheckWorld(capW.Success, capW.Success && int.Parse(capW.Groups[1].Value) >= 1000);
                            if (watch.WorldAt != null) { worldSeen = secs; Event($"{r.Label}: in the world at {(int)secs} s ({watch.WorldWhy}); timing " + (byDeck ? "5 s after the deck is recognised, else " : "") + $"when nothing is being compiled any more, {Math.Min(worldWait, 30)} s at the earliest"); }
                        }
                        watchSame = watch.State == watchLast ? watchSame + 1 : 1; watchLast = watch.State;
                        if (watch.State != watchTold && (watchSame >= 3 || watch.State == "closed")) { watchTold = watch.State; Event($"{r.Label}: the game is {watchTold} ({(int)secs} s)"); watchSave(); }
                        else if (watchRows.Count % 15 == 0) watchSave();
                    }
                    if (r.Skipped) U.KillGame();   // (pressed just as the game was started: Skip had none to close)
                    Os.Processes.WatchExit(pid);   // (a game adopted from its launcher gets its handle here)
                    if (!Os.Processes.Alive(pid)) { watchSave(); if (!r.Skipped) Crash.Collect(Lab.R(r.Label + "-crash.txt"), r.Label, exe, r.Tree, started, new[] { Lab.R(r.Label + "-ztrx.err"), Lab.R(r.Label + "-ztrx.log") }, watch.Last, memLastPct, Os.Processes.ExitCode(pid)); why = r.Skipped ? "skipped" : $"the game closed by itself after {(int)secs} s" + (memLastPct >= 90 ? $" (Windows was nearly out of memory: {memSysPeak / 1024:0.0} of {memLimit / 1024:0.0} GB committed)" : ""); break; }
                    if (routeMode)
                    {
                        session.Flight?.Poll();
                        flight.Poll(r.Label, routeResultsFile);
                        // The flight is timed like a deck spin: PresentMon (and the PC's, card's and threads' readings) from when
                        // the world is shown, for the route's own length and a margin; its capture is then cut to the zones'
                        // own frames (FlightTrim, from the clocks the route benchmark logs).
                        if (timedFrom < 0 && flight.InWorld && flight.Finished == null)
                        {
                            timedSecs = Math.Max(60, Math.Min(600, (flight.About > 0 ? flight.About : 120) + 150));   // (its longest: the timing ends with the flight, and one whose picture went black is held, and flown from its start, again)
                            if (!StartTiming()) break;
                            facts.Measurement.Trigger = "route";
                        }
                        // (the route says when its world is shown: the watch is told, so its states and "how it went" are the
                        //  world's; a camera that flies a fixed path never shows the signs the watch looks for itself)
                        if (flight.InWorld && watch.WorldAt == null) { watch.WorldAt = secs; watch.WorldWhy = "the route benchmark showed its world"; worldSeen = secs; }
                        WatchFlight();
                        // (the flight's own seconds, for the compile check when it ends)
                        if (flight.Flying) { if (flyFrom < 0) flyFrom = secs; flyTo = secs; }
                        var routeFinishedLine = flight.Finished;
                        if (routeFinishedLine != null)
                        {
                            routeResult = flight.Result ?? RouteResult.Parse(routeFinishedLine);
                            why = routeFinishedLine;
                            if (routeResult == null && why.Contains("bench route: finished:")) why = "not counted: invalid route summary: " + why;
                            if (timedFrom >= 0)
                            {
                                // (the timing ends with the route: PresentMon's session is stopped, so its file ends now, and the
                                //  PC's, card's, threads' and hook readings stop with it; the game is not left on the route's last view)
                                r.Progress("Flight done: " + FrameTimer.Name + " finishing", 96);
                                Volatile.Write(ref cardStop, true);
                                // (PresentMon tells a frame once it has been shown, a few frames after it started: the session is
                                //  stopped once a frame that started after the flight's end is in its file, so none of the flight's own is lost)
                                var flightEnd = FlightTrim.Clocks(File.Exists(routeResultsFile) ? File.ReadAllLines(routeResultsFile) : null).Select(z => z.Item2).DefaultIfEmpty(0).Max();
                                for (int w = 0; w < 40 && flightEnd > 0 && FlightTrim.LastQpc(Lab.R(r.Label + "-presentmon.csv")) <= flightEnd && Os.Processes.Alive(pid); w++) Sleep(250);
                                var ended = Os.Helper.Request("time_end", new string[0], 20000);
                                if (!ended.StartsWith("ok")) Event($"{r.Label}: {FrameTimer.Name} could not be stopped at the end of the flight ({ended}): its capture runs its full {timedSecs} s");
                                while (!File.Exists(doneFile) && Clock - begun < timingStart + timedSecs + 30 && Os.Processes.Alive(pid)) Sleep(250);
                                var flew = why;   // (the route's last line, or that it makes no sense)
                                ReadTiming();
                                FlightOutcome(flew, inputAt != null, ref routeResult, ref ms, ref why);
                            }
                            else { SaveShot(pid, Lab.R(r.Label + "-shot-end.jpg")); timedFrom = (int)secs; }
                            // Shaders made while the camera flew: the result has compile hitches in it. As a world or deck run:
                            // not counted and run once more; a second time it is kept, with a note. (At least 5 s of it: a
                            // pipeline or two is not a compile.)
                            // Shaders made while the camera flew: the result has compile hitches in it. Told as for a world or deck
                            // run (CheckTimedScene), over the flight's own seconds: GameWatch.Compiled. Not counted and
                            // run once more; a second time it is kept, with a note.
                            if (routeResult != null && flyFrom >= 0 && flyTo > flyFrom && watch.Compiled(flyFrom, flyTo))
                            {
                                int redo = int.TryParse(r.Key("REDO"), out var rdF) ? rdF : 0;
                                string what = $"shaders were compiled while it flew ({watch.Written(flyFrom, flyTo)})";
                                if (redo < 1) { Data.Enqueue($"a-redo-{r.Label}.txt", r.Lines.Where(l => !Regex.IsMatch(l, "^(REDO|FETCH)=")).Select(l => l == "LAUNCHER=capture" ? "LAUNCHER=1" : l).Concat(new[] { "REDO=" + (redo + 1) })); why = $"not counted: {what}; run once more (" + why + ")"; routeResult = null; ms = null; Event($"{r.Label}: {why}"); }
                                else why += $" ({what}, a second time: kept)";
                            }
                            break;
                        }
                        // (a flight that never says it ended: its capture is over, so it has no result any more, and nothing else would end the test)
                        if (timedFrom >= 0 && secs > timingStart + timedSecs + 60)
                        {
                            why = $"not counted: the camera flight did not end in {(int)(secs - timingStart)} s"; Event($"{r.Label}: {why}; the game is closed");
                            SaveShot(pid, Lab.R(r.Label + "-shot-end.jpg")); break;
                        }
                        r.Progress(flight.Status ?? "Loading route benchmark", Math.Min(95, 10 + 80 * Math.Min(1, secs / 360)));
                    }
                    else if (timedFrom < 0) r.Progress(deckSeen != null ? "On the deck: timing starts in a moment" : "Loading (about 2 min)", 10 + 75 * Math.Min(1, secs / 150));
                    else r.Progress($"Timing: {(int)Math.Min(timedSecs, secs - timingStart)} of {timedSecs} s", 86 + 12 * Math.Min(1, (secs - timingStart) / timedSecs));
                    var gw = Os.Windows.Largest((uint)pid);
                    ObserveScene(secs, gw);
                    if (timedFrom >= 0) { WatchInput(secs); WatchFocus(secs); }
                    // A build whose program is a launcher (AnyXboxX builds and starts a VIctory of its own): the game is then
                    // another process. The one with a window, started after this run began, from the Builds folder, is followed instead.
                    if (gw == IntPtr.Zero && timedFrom < 0 && secs >= 6 && !adopted)
                    {
                        try
                        {
                            foreach (var n in Engine.ProcNames) foreach (var p in Os.Processes.Named(n))
                            {
                                // (only a game of the runner's own: one started by the build's program, in the runner's job; never the person's)
                                if (p.Id == pid || p.StartTime < started.AddSeconds(-2) || !U.GameProc(p) || !Os.OwnGames.Is(p.Id) || Os.Windows.Largest((uint)p.Id) == IntPtr.Zero) continue;
                                Event($"{r.Label}: the game runs as a second process ({p.ProcessName}.exe) started by the build's own program; that one is timed");
                                pid = p.Id; adopted = true; gw = Os.Windows.Largest((uint)pid); Os.OwnGames.Add(pid); LabScreen.Now.BenchOverlayOn(pid, r.Label); break;
                            }
                        }
                        catch { }
                    }
                    // The game's own "N ms/frame" in its window title, once a second while timed: used only when PresentMon
                    // sees no frames (it sees none while the PC is locked or its screen is off).
                    if (timedFrom >= 0 && secs <= timingStart + timedSecs) { var cm = Regex.Match(Os.Windows.Caption(gw), @"([\d.]+)\s*ms/frame"); if (cm.Success && double.TryParse(cm.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cms) && cms > 0) captionMs.Add(cms); }
                    // For as long as the game is not in its world (compiling can take half an hour): no time window. From 8 s,
                    // or later when the test says ENTERFROM (as the build's own key list does: a build pressed in its window is told the same)
                    if (ownKeys && deckSeen == null && worldSeen == null && !flight.Started && timedFrom < 0 && secs >= pressFrom && (int)secs - lastPress >= 2)
                    {
                        lastPress = (int)secs; Os.Windows.PressEnter(gw); if (moreKeys && pressed % 2 == 1) Os.Windows.PressKey(gw, 0x20, 0x39);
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
                        else if (quiet >= giveUp) stuck = (gw == IntPtr.Zero ? "stuck: the game never opened a window, and " : "stuck on a menu: ") + $"nothing loaded, compiled or moved for {giveUp / 60} min ({(int)secs} s)";
                        if (stuck != null) { SaveShot(pid, Lab.R(r.Label + "-shot-stuck.jpg")); watchSave(); if (stuck.StartsWith("the game froze")) Crash.Collect(Lab.R(r.Label + "-crash.txt"), r.Label, exe, r.Tree, started, new[] { Lab.R(r.Label + "-ztrx.err"), Lab.R(r.Label + "-ztrx.log") }, watch.Last, memLastPct); U.KillGame(); why = stuck; Stats.Problem(stuck.StartsWith("the game froze") ? "run froze" : "run stuck on a menu", stuck, U.BuildName(r.Tree) ?? Report.BuildName(r.Label)); Event($"{r.Label}: {stuck}; the game is closed"); break; }
                    }
                    Os.Windows.KeepAwake();   // (the PC and its screen stay awake while a game is tested: system + display required)
                    // The window that was in front before the game opened gets the focus back (once).
                    if (!focusBack && gw != IntPtr.Zero) { focusBack = true; if (prevFront != IntPtr.Zero && Os.Windows.Exists(prevFront) && !Os.Windows.Over(prevFront, gw)) Os.Windows.GiveFocus(prevFront); }
                    // (the keyboard goes back to the person's window, but the game stays visible above it: covered, 96% of its
                    //  frames never reached the screen and the recording showed one-second gaps, 12 Dec 2026. ONTOP=0: not kept above.)
                    if (gw != IntPtr.Zero && !r.Has("ONTOP=0") && (int)secs % 10 == 0) Os.Windows.KeepOnTop(Os.Windows.Largest((uint)pid), LabScreen.Now.OverlayWindow);   // (asked again each time: a build can open its game window after a first one)
                    int every = byDeck && timedFrom < 0 ? (worldSeen != null && deckSeen == null ? 2 : 5) : 15;   // (in the world: the close view of the deck lasts only a few seconds once the camera turns)
                    int tick = (int)(Math.Floor(secs / every) * every);
                    if (tick >= 10 && shots.Add(tick))
                    {
                        var sp = Lab.R($"{r.Label}-shot-t{tick:D4}.jpg"); SaveShot(pid, sp); if (File.Exists(sp)) watch.Shot(sp);
                        if (File.Exists(sp) && deckOk)
                        {
                            try
                            {
                                if (byDeck && deckSeen == null && timedFrom < 0 && LabDeck.IsDeck(sp, 0)) { deckSeen = secs; Event($"{r.Label}: on the deck at {(int)secs} s; timing in 5 s"); }
                            }
                            catch { }
                        }
                    }
                    if (byWorld && timedFrom < 0) r.Progress(worldSeen != null ? $"In the world: timing in {Math.Max(0, (int)(worldSeen.Value + worldWait - secs))} s" : $"The game is {watch.State} (game video memory {Math.Max(0, watch.Last?.Vram ?? 0) / 1024:0.0} GB)", 10 + 75 * Math.Min(1, secs / 300));
                    // In the world: ready when nothing is being compiled any more (30 s in the world at least, so a full turn has been
                    // seen). Still writing after 3 min: timed anyway, and the result says so.
                    bool worldReady = false;
                    if (worldSeen != null && timedFrom < 0 && deckSeen == null)
                    {
                        double inWorld = secs - worldSeen.Value; bool settled = watch.Settled(worldSeen.Value);
                        if (inWorld >= Math.Min(worldWait, 30) && settled) { worldReady = true; Event($"{r.Label}: nothing is being compiled {(int)inWorld} s after reaching the world: timing starts"); }
                        else if (inWorld >= Math.Max(worldWait, 180)) { worldReady = unsettled = true; Event($"{r.Label}: still writing to disk {(int)inWorld} s after reaching the world ({watch.MedianWrite(secs - 20, secs):0.0} MB/s): timed anyway"); }
                    }
                    bool atFallback = secs >= extAt && worldSeen == null && timedFrom < 0;
                    if (atFallback && warmUp && StillMaking(cacheWatch.Watching, cacheWatch.QuietSeconds, watch.State))
                    {
                        atFallback = false;
                        if (!warmWaits) { warmWaits = true; Event($"{r.Label}: no deck or world after {(int)secs} s, but the game is still making shaders: the warm-up goes on until it has made none for a minute"); }
                    }
                    if (timedFrom < 0 && (atFallback || (deckSeen != null && secs >= deckSeen + 5) || worldReady))
                    {
                        worldTimed = byDeck && deckSeen == null && worldReady;
                        if (!StartTiming()) break;
                        secs = timingStart;
                    }
                    if (timedFrom >= 0 && !routeMode && (File.Exists(doneFile) || secs > timingStart + timedSecs + 30))   // (a flight's timing is read when the route has finished, above)
                    {
                        ReadTiming();
                        CheckTimedScene();
                        break;
                    }
                    if (secs >= limit && timedFrom < 0)   // (never in the middle of the timed seconds: that part ends by itself)
                    {
                        // Queued by an agent (FROM=agent): MAXSECONDS is not a wall while the game is still working. Past it, the run goes
                        // on as long as the game is making shaders and ends once it has made none for 5 min in a row (a slow first start
                        // was cut at 90 min while still compiling, 12 Dec 2026). Making shaders = a file in its shader caches was written
                        // in the last few seconds (CacheWatch). Not the CPU alone: a start screen stuck for good kept 1.6 threads busy
                        // (LMB 0.4.1, 14 Dec 2026), as much as a slow compile. When no cache folder can be watched: GameWatch's state.
                        // A warm-up is treated the same, whoever queued it. Another run queued by hand: the limit as before. The stuck and frozen checks above apply either way.
                        if (patient && cacheWatch.Watching) { var q = cacheWatch.QuietSeconds; if (q != null) pastLimitBusy = Math.Max(pastLimitBusy, secs - q.Value); }
                        else if (patient && (watch.State == "compiling" || watch.State.EndsWith("still compiling"))) pastLimitBusy = secs;
                        if (patient && !pastLimitNoted) { pastLimitNoted = true; Event($"{r.Label}: past its {limit} s limit; " + (warmUp ? "a warm-up" : "queued by an agent") + ", so it goes on while the game is still " + (cacheWatch.Watching ? "making shaders (files written in its shader caches)" : "compiling")); }
                        if (!patient || secs - Math.Max(pastLimitBusy, limit) >= 300)
                        {
                            if (patient) why = $"stopped after {(int)secs} s: past its {limit} s limit and " + (cacheWatch.Watching ? "no shader made for 5 min (its shader caches unchanged)" : "not compiling for 5 min");
                            SaveShot(pid, Lab.R(r.Label + "-shot-end.jpg")); break;
                        }
                    }
                }
            }
            finally
            {
                LabScreen.Now.BenchOverlayOff();
                Volatile.Write(ref cardStop, true);
                try { watchSave(); }
                finally { try { watch.Close(); } finally { cacheWatch.Dispose(); } }
            }
            { var went = GameWatch.Summary(watchRows); if (went != null) Event($"{r.Label}: how it went: {went}"); }
            bool interrupted = r.Skipped;
            if (!interrupted && !File.Exists(Lab.R(r.Label + "-crash.txt")) && (ms == null || ms.Length == 0) && Crash.CardLost(r.Label, started))
            {
                why = "the graphics card crashed, and the game hung"; Event($"{r.Label}: {why}");
                Crash.Collect(Lab.R(r.Label + "-crash.txt"), r.Label, exe, r.Tree, started, new[] { Lab.R(r.Label + "-ztrx.err"), Lab.R(r.Label + "-ztrx.log") }, watch.Last, memLastPct);
            }
            if (interrupted && rgpSession != null) Rgp.Stop(rgpSession);
            bool rgpOn = !interrupted && AfterTiming(r, exe, pid, timedFrom, rgpSession);
            if (smiPid != 0) StopTool(smiPid);
            Volatile.Write(ref cardStop, true);
            if (interrupted)
            {
                U.Write(Lab.R(r.Label + "-captures-interrupted.txt"), "Capture was interrupted. Any raw capture files may be incomplete.");
                var cancelled = Os.Helper.Request("cancel_capture", new[] { r.Label }, 65000);
                Event($"{r.Label}: cancelled captures ({cancelled})");
                why = "skipped";
                routeResult = null;
                ms = null;
            }
            else FinishCaptures(r, wprOn, routeMode);
            // 6. Results.
            // (what the run really had: a capture that did not start cost nothing, so it is not in the run's set of tools)
            WriteTools(r, plan, deep, wprOn, rgpOn);
            if (Os.Crashes.DriverHurt(started) is string hurt) Event($"{r.Label}: {hurt}");
            lifetime.Advance(RunLifetime.Phase.Validate);
            RecordTiming(r, facts, routeResult, ms, timedSecs, ref why);
            // The loading pictures of a timed run go (the deck, the timed ones and the end are kept).
            if (timedFrom >= 0 && File.Exists(Lab.R(r.Label + "-deck.jpg")))
                foreach (var t in shots.Where(t => t < timedFrom)) { try { File.Delete(Lab.R($"{r.Label}-shot-t{t:D4}.jpg")); } catch { } }
            try { if (memRows.Count > 1) File.WriteAllLines(Lab.R(r.Label + "-memory.csv"), memRows); } catch { }
            facts.Stage = routeResult != null ? "route completed" : new[] { "started, no window", "window opened, nothing drawn", "start screens or loading", "in the world", "on the deck", "on the deck and timed" }[stage];
            facts.StageTimes = string.Join(", ", new[] { "", "window", "first picture", "in the world", "on the deck", "timing" }.Select((nm, i) => i > 0 && i <= stage ? $"{nm} at {stageAt[i]:0} s" : null).Where(x => x != null));
            try { string cd = env.TryGetValue("VICTORY_CACHE_DIR", out var cdx) && Directory.Exists(cdx) ? cdx : cacheDir; if (Directory.Exists(cd)) { var fi = new DirectoryInfo(cd).GetFiles("*", SearchOption.AllDirectories); long c1 = fi.Sum(x => x.Length); facts.Cache = $"{c1 / 1048576.0:0} MB in {fi.Length} files at the end" + (cd == cacheDir ? $"; this run added {(c1 - cache0) / 1048576.0:0.#} MB and {fi.Length - cacheN0} files" : "") + $" ({cd})"; } } catch { }
            try { var dcd = Os.Cards.DriverCacheDirs(dcCard); if (dcd.Length > 0) { long dc1 = Os.Cards.DriverCacheBytes(dcCard); facts.Cache = (facts.Cache ?? "") + (string.IsNullOrEmpty(facts.Cache) ? "" : "; ") + $"{CardFacts.MakerName(dcCard)} driver's own shader cache: {dc1 / 1048576.0:0} MB, this run added {(dc1 - dc0) / 1048576.0:0.#} MB ({string.Join(", ", dcd)})"; } } catch { }
            if (memRows.Count > 1) facts.Memory = $"game {memGamePeak / 1024:0.0} GB committed at most; {Os.Name} {memSysPeak / 1024:0.0} of {memLimit / 1024:0.0} GB committed at most ({(memLimit > 0 ? 100 * memSysPeak / memLimit : 0):0}%)";
            // The game closed by itself before it was timed (often a crash while loading that does not come back on the
            // next try): run it once more. Not for Play, a fixed-length run or a test that is a retry already.
            bool failedEarly = timedFrom < 0 && !r.Has("PREPARE=1") && (why.StartsWith("the game closed by itself") || why.StartsWith("the game froze") || why.StartsWith("stuck") || (why.StartsWith("stopped after") && byWorld && worldSeen == null));
            if (failedEarly && r.Has("RETRY=1")) SetAside(r, exe, why);
            if (failedEarly && !r.Has("RETRY=1"))
            {
                Data.Enqueue($"a-retry-{r.Label}.txt", r.Lines.Where(l => !Regex.IsMatch(l, "^(RETRY|FETCH)=")).Select(l => l == "LAUNCHER=capture" ? "LAUNCHER=1" : l).Concat(new[] { "RETRY=1" }));
                why += "; run once more"; Event($"{r.Label}: the game did not get as far as being timed: it is run once more");
            }
            facts.Result = $"done ({why}, {Minutes(r.Took)} in all)";

            return facts;
        }

        // The name to show for a build just added, null when it is known by the same one anyway. The Lab knows a build by the folder its
        // program was found in, which can lie deeper than the folder picked: the name given goes with that one (issue #46: Nerr 6.0
        // was added as "runtime", and its name was kept for the folder above).
        internal static string ShownFor(string picked, string tree, string given)
        {
            given = (given ?? "").Trim(); picked = (picked ?? "").Trim().Trim('"'); if (given == "") return null;
            var own = U.BuildName(tree); if (given.Equals(own, StringComparison.OrdinalIgnoreCase)) return null;
            return own.Equals(U.BuildName(picked), StringComparison.OrdinalIgnoreCase) && given.Equals(Data.NameFrom(picked), StringComparison.OrdinalIgnoreCase) ? null : given;   // (the name the window fills in by itself is no name of the person's)
        }

        static (Engine engine, string target, string exe, bool deep, ToolPlan plan)? PrepareBuild(Run r, bool prepare)
        {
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
            // A kind of build other than a VIctory fork needs its build pack (a small file from the Test Lab's GitHub repo);
            // the packs agreed to get GitHub's newer copy first (at most every 6 hours).
            try { Packs.Refresh(Event); } catch (Exception e) { Event("build packs: not checked for a newer copy: " + e.Message); }
            if (Engine.Named(r.Key("KIND")) == null)
            {
                Engine want = null; try { want = Packs.Wanted(r.Tree, exeLine); } catch { }
                if (want != null)
                {
                    if (!r.Has("PACK_OK=1") && !Packs.Approved(want.Name) && !LabScreen.Now.AskPack(want))
                    { r.Done($"not run: this is a {want.Shown} build, which needs its build pack, and that was not agreed to (agree when asked, or add PACK_OK=1 to the test)"); return null; }
                    try { if (Packs.Install(want.Name) == null) throw new Exception("the pack file could not be read"); Packs.Approve(want.Name); Event($"{r.Label}: got the build pack for {want.Shown} ({Words.Folder("Data\\App\\packs\\")}{want.Name}.txt)"); }
                    catch (Exception e) { r.Done($"not run: the build pack for {want.Shown} could not be downloaded ({e.Message})"); return null; }
                }
            }
            var eng = Engine.OfTree(r.Tree, r.Key("KIND"), exeLine);
            if (!hasSource && !(prebuilt && (File.Exists(eng.Built(r.Tree)) || File.Exists(exeLine))))
            {
                bool cmake = File.Exists(Path.Combine(r.Tree, "CMakeLists.txt"));
                var other = Os.Name == "Windows" || !Directory.Exists(r.Tree) ? null : Directory.EnumerateFiles(r.Tree, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
                r.Done(other != null ? $"not run: this is the build's Windows version ({Path.GetFileName(other)}). On {Os.Name} the Test Lab runs native {Os.Name} builds: add the build's {Os.Name} download instead"
                             : cmake ? $"not run: {CurrentBuild} is C++ source code (CMake), which the Test Lab does not compile. Build it as its own guide says, then add the folder with its exe"
                             : $"not run: no source (Cargo.toml) or game exe ({string.Join(", ", Engine.All.SelectMany(e => e.Exes).Select(x => Os.Name == "Windows" ? x : Path.GetFileNameWithoutExtension(x)))}) found in {r.Tree}"); return null;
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
                    if (Os.Name == "Linux" && (r.Has("PORTABLE_CPP=1") || r.Has("MINIMAL_CPP=1"))) Event($"{r.Label}: PORTABLE_CPP and MINIMAL_CPP choose which of Microsoft's compiler files a Windows build uses; on Linux the system's own C compiler is used, so they change nothing here");
                    if (!Toolchain.Ensure(s => r.Progress(s, 3), Event, r.Has("PORTABLE_CPP=1"), false, r.Has("MINIMAL_CPP=1"))) { r.Done("not run: " + Toolchain.Why); return null; }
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
            return (eng, target, exeLine, deep, plan);
        }

        static int? LaunchGame(Run r, string exe, string gameArgs, string workDir, Dictionary<string, string> env)
        {
            Os.Windows.KeepAwake();   // (a screen that is off comes on before the game opens its window)
            foreach (var k in Engine.OwnPanelSwitches(exe)) env[k] = "0";   // (only the Lab's overlay: Engine.OwnPanels)
            // The Lab's card timer goes into every game it starts (timer\cardtimer.cpp): the card's work timed in any build,
            // about 1% of fps while read in detail, nothing otherwise. TIMER=0 leaves it out.
            string timer = r.Has("TIMER=0") ? null : Os.Processes.CardTimer();
            // On Linux the card timer has the Lab hook's other half beside it: the Lab's flight add-on, which times the
            // game's render phases on the CPU while the Lab reads in detail (the hook's CPU jobs and the game's own frames).
            // It hooks the game's program only where its profile knows it; PHASES=0 leaves it out.
            if (timer != null && !r.Has("PHASES=0") && Os.Processes.FlightHost() is string addOn && RouteBench.HasProfiles()
                && !(env.TryGetValue("LD_PRELOAD", out var preloaded) && preloaded.Split(':').Contains(addOn)))
            {
                env["LD_PRELOAD"] = !string.IsNullOrEmpty(preloaded) ? preloaded + ":" + addOn : addOn; env["LTL_PHASES"] = "1";
                if (!env.ContainsKey("LARP_ROUTE_HOST_DIR")) env["LARP_ROUTE_HOST_DIR"] = RouteBench.PrepareHost();
            }
            else if (timer != null && env.TryGetValue("LD_PRELOAD", out var withFlight) && Os.Processes.FlightHost() is string inFlight && withFlight.Split(':').Contains(inFlight)) env["LTL_PHASES"] = "1";
            if (timer != null) { env["LTL_TIMER_LOG"] = Lab.R(r.Label + "-timer.log"); env["LTL_GPU_CRASH"] = Lab.R(r.Label + "-gpu-crash.txt"); if (r.Has("DRED=0")) env["LTL_DRED"] = "0"; if (r.Has("HOOK=2") || r.Has("CARDTIMES=1")) env["LTL_LABELS"] = "1"; var ct = r.Key("GPUCRASHTEST"); if (!string.IsNullOrEmpty(ct)) env["LTL_TEST_REMOVE_DEVICE"] = ct; }
            int pid; try { pid = Os.Processes.Start(exe, gameArgs, workDir, Lab.R(r.Label + "-ztrx.log"), Lab.R(r.Label + "-ztrx.err"), EnvBlock.With(env), own: true, load: timer); }
            catch (Exception e) { r.Done($"not run: the game did not start ({exe}): {e.Message}"); return null; }
            if (timer != null)
            {
                Event($"{r.Label}: card timer " + (Os.Processes.LoadQueued ? "put into the game" : "could not be put into the game"));
                if (Os.Processes.LoadQueued) U.Write(Lab.R(r.Label + "-timer.txt"), "card-timer=on (the Lab's timer in the game: the card's work timed on one frame in four while read in detail)");
            }

            Os.Processes.WatchExit(pid);   // (its exit code for a crash record: readable only through a handle opened while it runs)
            return pid;
        }

        static bool AfterTiming(Run r, string exe, int pid, int timedFrom, Rgp.Session rgpSession)
        {
            bool rgpOn = false;
            // RGP=1: one frame, after the timed seconds (the timed numbers never pay for the capture itself).
            if (rgpSession != null)
            {
                if (timedFrom >= 0 && Os.Processes.Alive(pid))
                {
                    r.Progress("Taking the Radeon GPU Profiler capture", 98);
                    var res = Rgp.Capture(rgpSession, () => Os.Processes.Alive(pid)); rgpOn = res == "saved";
                    Event($"{r.Label}: Radeon GPU Profiler capture {(rgpOn ? $"saved: {r.Label}.rgp ({new FileInfo(rgpSession.Output).Length / 1048576} MB)" : "not saved: " + res + $" (see {r.Label}-rgp.log)")}");
                }
                Rgp.Stop(rgpSession);
            }
            // AFTER=<seconds> (1 = 10 s): a diagnostic recording made after the timed seconds, while the game still runs, so
            // the timed numbers never pay for it. Windows' own recorder (CPU, card, disk: any card): <run>-after-wpr.etl. Any step that fails is said and the run goes on.
            if (int.TryParse(r.Key("AFTER"), out var afterSecs) && afterSecs > 0 && timedFrom >= 0 && Os.Processes.Alive(pid))
            {
                afterSecs = afterSecs == 1 ? 10 : Math.Min(afterSecs, 60); r.Progress("Recording for diagnosis, after the timed seconds", 98);
                try
                {
                    if (Captures.MakeRoom(Captures.TraceMbPerSecond * afterSecs, r.Label, Event) is string noAfter) throw new Exception("not recorded after the timed seconds: " + noAfter);   // about 150 MB a second for Windows' recorder, as measured
                    var ws = Os.Helper.Request("wpr", new[] { "start", r.Label + "-after", "CPU,GPU,DiskIO", pid.ToString() }, 130000); bool wOn = ws.StartsWith("ok");
                    for (int i = 0; i < afterSecs && Os.Processes.Alive(pid); i++) Sleep(1000);
                    string wsaved = "not started: " + ws; if (wOn) { var a = Os.Helper.Request("wpr", new[] { "stop", r.Label + "-after", "etl-only" }, 660000); wsaved = a.StartsWith("ok") ? $"{Path.GetFileName(Captures.NewTrace(r.Label + "-after"))} ({long.Parse(a.Substring(3)) / 1048576} MB)" : "not saved: " + a; }
                    AfterReadout(r.Label, exe, r.Tree);
                    Event($"{r.Label}: recorded {afterSecs} s after the timed seconds. {(Os.Name == "Linux" ? "Recorder" : "Windows recorder")}: {wsaved}.");
                }
                catch (StopRunner) { throw; }
                catch (Exception e) { Event($"{r.Label}: the recording after the timed seconds failed ({e.Message}); the run's result is not affected"); }
            }
            return rgpOn;
        }

        internal static string[] WprStopArguments(string label, bool exportCsv) =>
            new[] { "stop", label, exportCsv ? "csv" : "etl-only" };

        // A run whose frames PresentMon did not see: the next ones would not be timed either until the cause is
        // fixed, so the queue waits (pause_queue resume, or the window) instead of running them all for nothing.
        static void PauseForNoFrames(string label)
        {
            int n = 0;
            try
            {
                Directory.CreateDirectory(Lab.Paused);
                if (Directory.Exists(Lab.Queue)) foreach (var f in Directory.GetFiles(Lab.Queue, "*.txt")) { try { File.Move(f, Data.FreePath(Lab.Paused, Path.GetFileName(f))); n++; } catch (IOException) { } }
            }
            catch (Exception e) { Diagnostics.Log("pause the queue", e); }
            if (n > 0) Event($"{label}: the queue is paused ({n} tests) because {FrameTimer.Name} saw no frames: the next runs would not be timed either. Resume it once frames are seen again.");
        }

        static void FinishCaptures(Run r, bool wprOn, bool routeMode)
        {
            U.KillGame();
            if (routeMode) RemoveInputStubs();
            if (wprOn)
            {
                r.Progress("Saving the recording", 99);
                bool exportCsv = r.Has("WPR_CSV=1");
                var a = Os.Helper.Request("wpr", WprStopArguments(r.Label, exportCsv), exportCsv ? 1560000 : 660000);
                Event($"{r.Label}: {(Os.Name == "Linux" ? "recording" : "WPR trace")} {(a.StartsWith("ok") ? $"saved: {Path.GetFileName(Captures.NewTrace(r.Label))} ({long.Parse(a.Substring(3)) / 1048576} MB)" : "not saved: " + a)}");
            }

        }

        // How the deck test starts unless a test says otherwise: timed from the world, with the script that turns the camera.
        // (EXTERNAL=deck waits for a still picture of the deck and gives the menu script, so its camera stands still: a way to
        // look at one view, never a result, RunValid)
        internal const string TurningStart = "world:30";

        internal static bool UsesMenuInput(string timing, bool route) =>
            route || string.IsNullOrWhiteSpace(timing) || timing.Equals("deck", StringComparison.OrdinalIgnoreCase);

        internal static bool IsWarmUp(string label) => Regex.IsMatch(label ?? "", @"-warm\d*$", RegexOptions.IgnoreCase);
        // Whether shaders are being made: a file written in the shader caches in the last minute (one heavy shader can take most of
        // that on one thread); with no cache folder to watch, what the game looks like (GameWatch).
        internal static bool StillMaking(bool watching, double? quietSeconds, string state) =>
            watching ? quietSeconds != null && quietSeconds < 60 : state == "compiling" || state.EndsWith("still compiling", StringComparison.Ordinal);

        internal static string MenuInputScript() =>
            "# Menu input for LTL benchmarks. No camera or movement commands.\r\n" +
            string.Join("\r\n", Enumerable.Range(1, 300).Select(i => $"{4 * i}s press a")) + "\r\n";

        static void SetDefaultInput(string label, string timing, bool route, bool press, string prefix, Dictionary<string, string> env)
        {
            if (!press || string.IsNullOrEmpty(prefix) ||
                env.Keys.Any(k => k.EndsWith("_INPUT_SCRIPT", StringComparison.OrdinalIgnoreCase))) return;

            if (UsesMenuInput(timing, route))
            {
                var script = Lab.R("menu-input-v1.txt");
                var contents = MenuInputScript();
                if (U.Read(script) != contents) RunExport.WriteIndex(script, contents);
                env[prefix + "INPUT_SCRIPT"] = script;
                Event($"{label}: using menu-only controller input");
                return;
            }
            var spin = Path.Combine(Lab.Data, "Presets", "world-spin.txt");
            if (!File.Exists(spin)) spin = Path.Combine(Lab.AppDir, "world-spin.txt");
            if (File.Exists(spin)) env[prefix + "INPUT_SCRIPT"] = spin;
        }

        // A frame cap, V-sync or frame pacing setting, by its name (any prefix)
        internal static bool CapKey(string key) => Engine.All.Any(e => e.NoCap.Any(l => l.Split('=')[0].Equals(key, StringComparison.OrdinalIgnoreCase))) || Regex.IsMatch(key ?? "", @"^[A-Z][A-Z0-9]*_(FRAME_RATE|FRAME_CAP|FPS_LIMIT|FPS_CAP|MAX_FPS|VSYNC|FRAME_PACING)$", RegexOptions.IgnoreCase);

        // Uncapped: the build's no-cap lines put into env (prefix: the build's own, exe: its program, for what it knows), and a
        // launcher's or test's other cap keys (FRAME_CAP, FPS_LIMIT, ...) taken out of it; with CAP=keep the test's own stay.
        // Answers what it did, as lines (KEY=value, or KEY= for one taken out). Nothing for a warm-up (<setup>-warm).
        static List<string> Uncapped(Run r, string prefix, string exe, Dictionary<string, string> env)
        {
            var did = new List<string>();
            if (r.Label.EndsWith("-warm", StringComparison.OrdinalIgnoreCase)) return did;
            // (CAP=keep: the test's own cap lines are meant, as the settings explorer's are, and kept; else they are replaced too)
            var mine = new HashSet<string>(r.Has("CAP=keep") ? r.Lines.Skip(1).Where(l => l.Contains("=")).Select(l => l.Split('=')[0].Trim()) : new string[0], StringComparer.OrdinalIgnoreCase);
            Func<string, bool> has = w => !string.IsNullOrEmpty(exe) && File.Exists(exe) && ExeWords.Has(exe, w, true);
            foreach (var l in Community.NoCapLines(prefix, has))
            {
                var kv = l.Split(new[] { '=' }, 2);
                if (mine.Contains(kv[0])) continue;
                env[kv[0]] = kv[1]; did.Add(l);
            }
            foreach (var k in env.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(k.Substring(prefix.Length), "^(FRAME_CAP|FPS_LIMIT|FPS_CAP|MAX_FPS)$", RegexOptions.IgnoreCase) && !mine.Contains(k)).ToList())
            { env.Remove(k); did.Add(k + "="); }
            return did;
        }

        // A setting that caps a game whose window is in the background (LARP_UNFOCUSED_FPS, ..._BACKGROUND_FPS), any prefix.
        internal static bool BackgroundCapKey(string key) => Regex.IsMatch((key ?? "").Trim(), @"^[A-Z0-9]+_(UNFOCUSED|BACKGROUND)_(FPS|FRAME_RATE|FRAME_CAP)$", RegexOptions.IgnoreCase);

        // A flown and timed flight's outcome, from the route's own last line and what ReadTiming found (why, ms).
        // person: a person's keyboard or mouse reached the game while timed. ReadTiming has said so and queued the test again
        // under the same name, so it is not counted by the route's own numbers either: until 3.0.0 it was, and the next try
        // then removed that counted run's files (a row with fps and no stutters, memory or frame times).
        internal static void FlightOutcome(string finished, bool person, ref RouteResult result, ref double[] ms, ref string why)
        {
            if (person) { result = null; ms = null; return; }
            why = finished;
            if (result == null) ms = null;
        }

        static void RecordTiming(Run r, RunFacts facts, RouteResult routeResult, double[] ms, int timedSecs, ref string why)
        {
            bool caption = why.Contains("window title");
            bool route = !string.IsNullOrWhiteSpace(r.Key("ROUTE"));
            facts.Method = route ? "RouteBench" : caption ? "Window title" : FrameTimer.Name;
            facts.Eligible = false;
            // (a flight with PresentMon's capture cut to it is measured as a deck spin is; RouteBench's own numbers are kept
            //  beside them in run.json as route_bench. Without the capture, RouteBench's numbers as before)
            bool flightPm = route && ms != null && ms.Length > 0 && !caption;
            facts.FrameStats = route && !flightPm ? routeResult?.Stats() : caption && ms != null && ms.Length > 0
                ? new Dictionary<string, object> { ["fps_median"] = Math.Round(1000 / ms[ms.Length / 2], 2) }
                : Frames.Stats(Lab.R(r.Label + "-presentmon.csv"));
            if (routeResult == null && (ms == null || ms.Length == 0)) facts.Rejection = facts.Rejection ?? why;
            if (facts.Measurement?.Trigger == "deck-timeout")
                facts.Rejection = facts.Rejection ?? "the deck was not recognised";
            facts.ToolLines = U.Lines(Lab.R(r.Label + "-tools.txt")).ToArray();
            if (routeResult != null || (ms != null && ms.Length > 0))
            {
                facts.Rejection = facts.Rejection ?? (facts.CoveredS > 1.5 ? $"another window was over the game for {U.F(facts.CoveredS.Value, "0")} s while timed: run it again with the game left in view" : null) ?? Frames.Unseen(facts.FrameStats)
                    ?? RunQuality.Check(ms, timedSecs, why.Contains("window title"), routeResult)
                    ?? (flightPm ? RunQuality.Check(ms, timedSecs, false, null) : null)   // (a flight timed by PresentMon: its frames checked as a deck spin's are)
                    ?? (caption ? null : RunQuality.Focus((facts.TimedSeenS ?? 0) - (facts.InFrontS ?? 0), ms, facts.ScreenHz, r.Lines.Skip(1), IsWarmUp(r.Label)));   // (in the background and held at a rate not asked for)
                if (facts.Rejection != null)
                {
                    why = "not counted: " + facts.Rejection;
                    Event($"{r.Label}: {why}");
                    facts.ToolSet = RunTools.Of(r.Label);
                    return;
                }
                double med = flightPm || routeResult == null ? ms[ms.Length / 2] : routeResult.Median;
                double worst = flightPm || routeResult == null ? ms[ms.Length - 1] : routeResult.Worst;
                // (generated frames are not a result: the run is kept, on a list of its own, and says why)
                var gen = FrameGen.Check(r.Label); if (gen != null) { why += "; frame generation was on: not counted"; Event($"{r.Label}: frame generation was on ({gen}). The run is not counted among real results. build_settings_study shows how this build sets it"); RunTools.ResetCache(); }
                facts.Eligible = gen == null && Report.RunName(r.Label) != "warm" && facts.FrameStats != null;
                if (gen != null) facts.Rejection = "frame generation was on";
                facts.SummaryRow = $"{r.Label},{DateTime.Now:HH:mm},0,{U.F(Math.Round(1000 / med, 1), "0.#")},{U.F(Math.Round(med, 1), "0.#")},{U.F(Math.Round(worst, 1), "0.#")},,,,,,{why.Replace(',', ';')}";
            }
            facts.ToolSet = RunTools.Of(r.Label); // Include any frame generation marker written above.
        }

        static readonly HashSet<string> NvProfileDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The helper's answer, or null when this exe was already done this session.
        static string EnsureNvProfile(string exe)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return null;
            lock (NvProfileDone) if (NvProfileDone.Contains(exe)) return null;
            var said = Os.Helper.Request("nvprofile", new[] { exe }, 20000);
            if (!said.StartsWith("error", StringComparison.OrdinalIgnoreCase) || said.Contains("not a known game")) lock (NvProfileDone) NvProfileDone.Add(exe);   // (one that failed is tried again before the next test)
            return said;
        }

    }
}
