// The steps of one test (see Runner.cs).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static partial class Runner
    {
        internal class Launch { public string From = "", Exe = "", Args = "", Dir = ""; public string[] Lines = new string[0]; }

        internal sealed class RouteProgress
        {
            internal string Finished;
            internal int Tries;   // (how often the first zone has begun: again after its picture went black)
            internal bool Started, Flying;   // (Flying: between a zone's start and its end, the part the result is made of)
            // InWorld: the world is shown and the flight is about to start (PresentMon starts then); About: the route's own
            // "about N s once in the world"
            internal bool InWorld;
            // HostUp: the Lab's add-on is in the game; Known: it found the game's code and read its route (before that it does nothing, and waits for good in a game it doesn't know)
            internal bool HostUp, Known;
            internal int About;
            internal RouteResult Result;
            // Trying: a trial flies on whatever is wrong with its scene; StopTrial: but is stopped where its route tells of a fault.
            internal bool Trying, StopTrial;
            // The game was closed and started anew, for its first try does not count (REDO): said until the first part is timed.
            internal bool Again;
            string zoneSecs, zoneName; int zone, zones = 1; double zoneBegan, zoneBegins; bool flew;
            string source;
            long lastLength = -1;
            int seen;

            // How far it is, for the window: never the flight's own log lines, which are for the run's files.
            internal (string Phase, double Percent) Told(double secs)
            {
                if (Flying && U.TryD(zoneSecs, out var of) && of > 0)
                {
                    double s = Math.Max(0, Math.Min(of, Clock - zoneBegan)); 
                    return ($"Timing: {(int)s} of {of:0} s" + (zones == 1 ? "" : $", {FlightPlaces.Shown(zoneName).ToLowerInvariant()} (part {zone} of {zones})"), 86 + 9 * (zone - 1 + s / of) / Math.Max(zone, zones));
                }
                if (Flying) return ("Timing", 90);
                var second = Again ? ". Second try: the first one does not count" : "";
                if (flew && !(zoneBegins <= Clock)) return ($"Next: {FlightPlaces.Shown(zoneName).ToLowerInvariant()} in " + (double.IsNaN(zoneBegins) ? "a moment" : $"{Math.Ceiling(zoneBegins - Clock):0} s"), 86 + 9.0 * (zone - 1) / Math.Max(zone, zones));
                return flew ? ("One moment", 95) : InWorld ? ("In the world: timing starts in a moment" + second, 86) : ("The game is loading its shaders and the world" + second, Math.Min(85, 10 + 75 * Math.Min(1, secs / 150)));
            }
            // Where it is, for the overlay (OverlayMath.FlightNow) and the window's line of a running test.
            void Now(string label, string at) { try { U.Write(Lab.R(label + "-route-now.txt"), $"{at}\r\npart={zoneName}\r\n" + (Again && !flew ? "again=1\r\n" : "")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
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
                        if (line.Contains("universal host started")) HostUp = true; if (Regex.IsMatch(line, @" loaded, \d+ zone")) Known = true;
                        if (line.Contains("the world is shown") || line.Contains("zone ")) Started = true;
                        if (line.Contains("the world is shown") || line.Contains("screen faded in")) InWorld = true;
                        var ab = Regex.Match(line, @"about (\d+) s once in the world"); if (ab.Success) About = int.Parse(ab.Groups[1].Value);
                        var many = Regex.Match(line, @" loaded, (\d+) zones"); if (many.Success) zones = Math.Max(1, int.Parse(many.Groups[1].Value));
                        if (line.Contains("bench route: clock ") || line.Contains("bench route: second ") || line.Contains("bench route: places ")) { seen++; continue; }   // (the zones' clocks and what each second showed: for cutting PresentMon's capture and for SceneLog, not for the events)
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
                        else if (StopTrial && line.Contains("bench route: trial:")) { Result = null; Finished = "bench route: STOPPED: " + line.Substring(line.IndexOf("trial:")); }
                        // (the flight's own timed part, for the overlay's progress: a zone announces its length ("zone 1
                        // downtown: loading (7 s), then 67 s") and its start; PresentMon's capture is longer only as a
                        // limit, and is cut to the flight when it ends)
                        var zl = Regex.Match(line, @"zone (\d+) ([^:]+): loading \((?:at most )?[\d.]+ s\), then ([\d.]+) s");
                        if (zl.Success) { zone = int.Parse(zl.Groups[1].Value); zoneName = zl.Groups[2].Value.Trim(); zoneSecs = zl.Groups[3].Value; }
                        // (the wait before a zone: how long; or "at most 45 s", and told once more when its moment is known: "zone 2 deck: timed in 10 s")
                        var wait = Regex.Match(line, @"zone \d+ [^:]+: (?:loading \((at most )?|timed in )([\d.]+) s");
                        if (wait.Success && zoneSecs != null) { bool open = wait.Groups[1].Success; double s = open ? 0 : U.D(wait.Groups[2].Value); zoneBegins = open ? double.NaN : Clock + s; Now(label, $"next_utc={DateTime.UtcNow.AddSeconds(s):o}"); }
                        if (zoneSecs != null && Regex.IsMatch(line, @"zone \d+ .* start$"))
                            Now(label, $"start_utc={DateTime.UtcNow:o}\r\nseconds={zoneSecs}");
                        if (Regex.IsMatch(line, @"zone \d+ .* start$")) { Flying = flew = true; zoneBegan = Clock; if (Regex.IsMatch(line, @"zone 1 ")) Tries++; }
                        if (line.Contains(" begins again: ")) Flying = false;   // (it loads and waits again: not flown until its start is told anew)
                        if (Regex.IsMatch(line, @"zone \d+ .* end:") || Finished != null) Flying = false;
                        if (Finished != null) try { File.Delete(Lab.R(label + "-route-now.txt")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                        if (line.Contains("zone ") || Finished != null) Event($"{label}: {line}");
                    }
                    seen++;
                }
                // (cars or people the route made are missing: the rest of the flight would be for nothing)
                if (Flying && Finished == null && (!Trying || StopTrial) && SceneLog.Broken(lines) is string broken)
                {
                    Finished = "bench route: STOPPED: " + broken; Flying = false; Event($"{label}: {Finished}");
                    try { File.Delete(Lab.R(label + "-route-now.txt")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
            }
        }

        static void StageRoute(Run r, string exe, string workDir, string routeDir, string routeFile,
            Dictionary<string, string> env, out string routeResultsFile, out ScriptFlight scriptFlight, out string beside)
        {
            scriptFlight = null; beside = null;
            // ROUTE=<name|path>: universal fixed-route camera benchmark.
            // - A locked test, or a route with cars and people of its own: the Lab's add-on in every build, also in one with a script host
            //   or console of its own. Its hook goes in front of the other's (near_hook.cpp), which keeps working. Where the build has an
            //   xinput1_4.dll of its own, that file stays and the add-on is loaded into the game beside it (beside).
            //   shortcut: the controller is then not unplugged, as in every test of such a build; when its loader can be told to do it.
            //   The same for a route whose zones have a wait or field of view of their own (the benchmark), but a Lua console flies that too.
            // Any other route:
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
                // (a build's own console or script host doesn't know the words for a route's own cars and people)
                bool ownTraffic = RouteBench.OwnTraffic(routeFile), labsOwn = ownTraffic || LockedTest.Is(routeFile) || r.Has("FLIGHT=lab"); var addon = Trial.AddOn(r.Label, r.Lines, routeFile); labsOwn |= addon != null;
                bool othersCan = !labsOwn && !RouteBench.ZoneWords(routeFile);
                if (eng != null && eng.Flight != "" && !labsOwn)
                {
                    var say = eng.Flight.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); var folder = Lab.R(r.Label + "-control");
                    env[say[0]] = folder; foreach (var s in say.Skip(1)) { var kv = s.Split(new[] { '=' }, 2); if (kv.Length == 2) env[kv[0]] = kv[1]; }
                    scriptFlight = new ScriptFlight(folder, routeFile, routeResultsFile, t => Event($"{r.Label}: {t}"));
                    routeModeNote = eng.Shown + "'s Lua console";
                }
                else if (Os.Processes.FlightHost() is string flight)
                {
                    flight = addon ?? flight; OnlyOurs();
                    if (!RouteBench.HasProfiles()) throw new FileNotFoundException("The game profiles of the camera flight are missing: " + Path.Combine(RouteBench.Shipped, "script-host", "profiles"));
                    env["LD_PRELOAD"] = env.TryGetValue("LD_PRELOAD", out var pre) && pre != "" ? pre + ":" + flight : flight;
                    env["LARP_ROUTE_HOST_DIR"] = RouteBench.PrepareHost(exe); env["LTL_FLIGHT"] = "1";
                    var hostLog = Path.Combine(RouteBench.HostDir, "ltl-flight.log"); try { File.Delete(hostLog); } catch (IOException) { }
                    routeModeNote = "the Lab's own flight add-on" + (labsOwn && eng?.Flight != "" ? $", not {eng.Shown}'s console (FLIGHT=lab)" : "");
                }
                else if (hasBuiltinHost && othersCan)
                {
                    if (!r.Has("GUARD=0")) PlaceInputStub(exe, env);
                    routeModeNote = "built-in script-host";
                }
                else if (File.Exists(existingXinput) && pluginsDir != null && othersCan)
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
                    var dllSrc = addon ?? RouteBench.Host() ?? throw new FileNotFoundException("The camera-flight benchmark (ltl-route-bench.dll) is not in this Test Lab: " + Path.Combine(RouteBench.Shipped, "ltl-route-bench.dll"));
                    if (!RouteBench.HasProfiles()) throw new FileNotFoundException("VISE's game profiles are missing: " + Path.Combine(RouteBench.Shipped, "script-host", "profiles"));
                    env["LARP_ROUTE_HOST_DIR"] = RouteBench.PrepareHost(exe); OnlyOurs();
                    bool ownLoader = File.Exists(existingXinput) || LockedTest.LooksIntoIt(exe, eng); if (ownLoader || hasBuiltinHost) env["LTL_OTHER_HOST"] = "1";
                    if (ownLoader) beside = dllSrc;
                    else { StagedFile.Copy(dllSrc, existingXinput, StubList); BesideInner(exe, dllSrc); if (!r.Has("GUARD=0")) env["LTL_INPUT_GUARD"] = "1"; }
                    routeModeNote = addon != null ? "the trial's add-on " + Path.GetFileName(addon) : "universal ltl-route-bench.dll";
                }
                // (some builds fly LARP_BENCH_ROUTE by themselves: they are not told of it, or two would move the camera. A trial's add-on may
                // be from before 3.2 and know only that name)
                void OnlyOurs() { env["LTL_BENCH_ROUTE"] = routeFile; if (addon == null) env.Remove("LARP_BENCH_ROUTE"); }
                Event($"{r.Label}: route benchmark enabled ({Path.GetFileName(routeFile)}, {routeModeNote})");
            }
            else if (!r.Has("GUARD=0")) PlaceInputStub(exe, env);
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
            foreach (var warning in preflight.Warnings.Concat(preflight.Board == null ? new string[0] : new[] { preflight.Board })) Event($"{r.Label}: preflight — {warning}");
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
            bool userHome = UserHome(r) && eng.Home == "";   // (never the person's own folder for a build that gets a home of its own: its saves are in there too)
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
                var filledIn = Data.NameFrom((r.Key("REPO") ?? r.Tree).Trim().Trim('"'));   // (the name the window gives by itself, before the build is looked at)
                BuildNames.Keep((r.Key("REPO") ?? r.Tree).Trim().Trim('"'), r.Tree);
                var lr = LauncherSetup(r, true, cacheDir, out var whyNot);
                if (lr == null) SaveLaunch(r.Tree, new Launch { From = "its own defaults (" + (whyNot ?? "no launcher found") + ")", Exe = exeP, Dir = Data.TreeOf(Path.GetDirectoryName(exeP)) + Paths.Sep });
                // (A launcher read from its text (launch.ps1) names no exe: the build's own is kept with it, or the BUILD menu,
                // which lists a build outside Builds\ only by its exe, would never show it.)
                else if (string.IsNullOrEmpty(lr.Exe) && lr.From.IndexOf("(its text)", StringComparison.OrdinalIgnoreCase) >= 0 && File.Exists(exeP))
                    SaveLaunch(r.Tree, new Launch { From = lr.From, Exe = exeP, Args = lr.Args ?? "", Dir = string.IsNullOrEmpty(lr.Dir) ? Data.TreeOf(Path.GetDirectoryName(exeP)) + Paths.Sep : lr.Dir, Lines = lr.Lines ?? new string[0] });
                bool known = BuildIds.Settle(added: r.Tree).Count > 0;   // (one the Lab knew at another place is that build again, and keeps its name)
                if (!(known && filledIn.Equals((r.Key("SHOWN") ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) && ShownFor(r.Key("REPO"), r.Tree, r.Key("SHOWN")) is string shown)
                { if (!Data.ShownAlready(shown, U.BuildName(r.Tree))) U.SetName(U.BuildName(r.Tree), shown); else Event($"{r.Label}: another build is called \"{shown}\" already, so this one is shown as {U.PrettyFull(U.BuildName(r.Tree))}"); }
                if ((Hustler.Lacks(exeP) ?? Os.Processes.Lacks(exeP)) is string parts) { Event($"{U.BuildName(r.Tree)} was added but can't start yet: {parts}"); BuildIds.Tell($"{U.PrettyFull(U.BuildName(r.Tree))} was added but can't start yet", char.ToUpper(parts[0]) + parts.Substring(1)); }
                else if (Hustler.Lacks(exeP, warmUp: true, cache: Path.Combine(cacheDir, "hustler")) is string list) Event($"{U.BuildName(r.Tree)} was added and can be played, but its shaders can't be made beforehand: {list}");
                r.Done($"done (added {U.BuildName(r.Tree)}{(lr != null ? ", started as " + lr.From : ", with its own defaults")})");
                HiddenBuild.Back(U.BuildName(r.Tree));   // (one removed or hidden before, added again: to be seen again)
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
                launch = LauncherSetup(r, r.Has("LAUNCHER=capture"), cacheDir, out var whyNot);
                Event(launch != null ? $"{r.Label}: runs as {launch.From} runs it: {launch.Lines.Length} settings{(launch.Args != "" ? ", arguments " + launch.Args : "")}" : $"{r.Label}: {whyNot ?? "no launcher found"}: run with the build's own defaults");
            }

            // 3b. PRELOAD=1: `victory preload` first, as the build's own launcher does with "PRELOAD SHADERS": every shader
            // translated and the pipelines made into the driver's cache, so the timed run does not make them on the spot.
            // By the same victory.exe the run starts (the driver keeps pipelines by program path), in the same home.
            var rtExe = exeLine != "" ? exeLine : launch != null && !string.IsNullOrEmpty(launch.Exe) ? launch.Exe : eng.Built(r.Tree, target);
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
            var saveCopies = Path.Combine(Lab.Scratch, "Save copy");
            try { if (Directory.Exists(saveCopies)) foreach (var d in Directory.GetDirectories(saveCopies)) Directory.Delete(d, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var data = Path.Combine(saveCopies, Guid.NewGuid().ToString("N").Substring(0, 8));
            var bench = BenchmarkSave(!string.IsNullOrWhiteSpace(r.Key("ROUTE")));
            if (Directory.Exists(bench)) U.CopyDir(bench, data);
            var saveCheck = SaveEntry(data);
            if (!File.Exists(saveCheck) && !Directory.Exists(saveCheck)) { r.Done("not run: the benchmark save is missing (Benchmark save folder)"); return null; }
            string save = null; try { save = Community.SaveFingerprint(data); } catch (Exception ex) { Err($"{r.Label}: the save's fingerprint could not be made: {ex.Message}"); }   // (now: the game writes into this copy)
            // INI=key = value; key = value: options for builds that read them only from their settings file (settings.ini beside
            // the title's saves, e.g. CNF 1.0.9 dropped its LARP_ switches). Written into this run's own save copy, never the benchmark save.
            // (motion blur off is always among them: TestBlur.cs)
            if (TestBlur.Options(r.Lines) is { Length: > 0 } options) foreach (var file in Ini.InSave(data, rtExe)) Ini.Set(file, options, Event);
            // (put together in TestEnv.cs, step by step; what needs files is done here in between)
            var launcherLines = launch?.Lines ?? new string[0];
            var start = new TestEnv(eng, launcherLines, r.Lines.Skip(1)); var env = start.Env; string own = start.Own;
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
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            string launchArgs = launch?.Args;
            // The build's own settings file, where its launcher hands one to the game: the test gets a copy. What the test and the
            // Test Lab set themselves wins over it (a switch in the environment does, in the game).
            string configCopy = null;
            if (r.Has("LAUNCHER=1") || r.Has("LAUNCHER=capture"))
                try
                {
                    string px = own ?? "VICTORY_", program = exeLine != "" ? exeLine : rtExe, config = null; bool asked = r.Lines.Skip(1).Any(l => l.Contains("--config") || l.StartsWith(px + "CONFIG="));
                    // (one its launcher names itself is the player's: the game writes into the file it is given)
                    string named(string f) { try { f = Path.GetFullPath(Path.Combine(string.IsNullOrEmpty(launch?.Dir) ? r.Tree : launch.Dir, f.Trim('"'))); return File.Exists(f) ? BuildConfig.CopyFor(f, data + "-config") : null; } catch (ArgumentException) { return null; } }
                    if (!asked && launch != null) launchArgs = BuildConfig.InArgs(launch.Args, named, out configCopy);
                    if (!asked && env.TryGetValue(px + "CONFIG", out var theirs)) { if (named(theirs) is string to) env[px + "CONFIG"] = to; }
                    else if (!asked && launchArgs?.Contains("--config") != true) config = BuildConfig.Of(program, TopOf(r), px);
                    if (config != null) { env[px + "CONFIG"] = BuildConfig.CopyFor(config, data + "-config"); Event($"{r.Label}: the build's own settings file is passed on: {Path.GetFileName(config)}"); }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Event($"{r.Label}: the build's own settings file could not be passed on: {ex.Message}"); }
            // Every timed benchmark runs uncapped (the owner, 20 Dec 2026): the build's no-cap lines (Community.NoCapLines: frame rate
            // unlimited, V-sync and frame pacing off, by what its program knows) over its launcher's, and a launcher's other cap
            // keys left out, the test's own too unless it says CAP=keep (a cap explored on purpose). A warm-up (<setup>-warm) too: it
            // flies the same way with the same overlay, and Vodka Continued's 60 there was taken for the test's (a tester, 30 Dec 2026).
            var rules = BuildRules.For(eng, exeLine != "" ? exeLine : rtExe); if (rules.Rules.Count > 0) Event($"{r.Label}: build rules number {rules.Number} for {string.Join(", ", rules.Rules.Select(x => x.Build).Distinct())}");
            var withoutRule = new Dictionary<string, string>(env, env.Comparer); if (rules.NoCap != null) Uncapped(r, own ?? "VICTORY_", exeLine != "" ? exeLine : rtExe, withoutRule);
            var uncapped = Uncapped(r, own ?? "VICTORY_", exeLine != "" ? exeLine : rtExe, env, rules.NoCap); rules.Capped(withoutRule, env);
            // (a build with its cap in a file of its own: a copy of it without a cap, unless the test names a file itself)
            try
            {
                string px = own ?? "VICTORY_", program = exeLine != "" ? exeLine : rtExe; bool named = r.Lines.Skip(1).Any(l => l.StartsWith(px + "GRAPHICS_FILE=", StringComparison.OrdinalIgnoreCase));
                string theirs = null; if (!named && env.Remove(px + "GRAPHICS_FILE", out var its) && File.Exists(its)) theirs = its;
                if (CapFile.Give(px, w => !string.IsNullOrEmpty(program) && File.Exists(program) && ExeWords.Has(program, w, true), env, cacheDir, test: true, theirs) is { } write) { write(); Event($"{r.Label}: the build's frame cap is set in a copy of its own settings file"); }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Event($"{r.Label}: the copy of the build's own settings file could not be written: {ex.Message}"); }
            // No generated frames in a test (nor in its warm-up, so both make the same shaders), whatever the build or its launcher
            // chose: Thanos ships with FSR 2x on (23 Dec 2026). Kept with the no-cap lines: the Lab's own, over the launcher's.
            {
                var program = exeLine != "" ? exeLine : rtExe; var off = FrameGenOff.Put(own ?? "VICTORY_", w => !string.IsNullOrEmpty(program) && File.Exists(program) && ExeWords.Has(program, w, true), r.Lines.Skip(1), env);
                uncapped.AddRange(off); if (off.Count > 0) Event($"{r.Label}: frame generation is kept off for the test ({string.Join(", ", off.Select(l => l.EndsWith("=") ? l.TrimEnd('=') + " taken out" : l))})");
            }
            // (kept with those lines for the same reason: over the launcher's, and the run's check knows what was asked)
            {
                var program = exeLine != "" ? exeLine : rtExe; Func<string, bool> has = w => !string.IsNullOrEmpty(program) && File.Exists(program) && ExeWords.Has(program, w, true);
                var fsr = CardUpscaler.Put(CardUpscaler.OnAmd(Os.Cards.Main(), Os.Cards.All()), has, r.Lines.Skip(1), env); uncapped.AddRange(fsr);
                if (fsr.Count > 0) Event($"{r.Label}: the build's launcher asks for DLSS, which this AMD card can't run: FSR is used in its place ({string.Join(", ", fsr)})");
            }
            // CARDTIMES=1: the build's own timer of each pass on the card (CardTimes.cs), under the build's prefix like the rest
            // (only VIctory and its forks have that timer: another kind of build is not given a switch it does not know, and the run says so)
            //  (written down for the run's tools, so it is not put on the Card times leaderboard: RunTools.Of)
            if (r.Has("CARDTIMES=1") && eng != Engine.Victory && !eng.VictoryKin) { Event($"{r.Label}: CARDTIMES=1 left out: the pass timer is VIctory's and its forks' own, and {eng.Shown} has none"); U.Write(Lab.R(r.Label + "-cardtimes.txt"), $"card_times=left out ({eng.Shown} has no pass timer)"); }
            else { try { File.Delete(Lab.R(r.Label + "-cardtimes.txt")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }   // (an earlier try's note of the same name goes)
            // ENTERFROM=<seconds>: the first automatic Enter comes this late (a test of whether an early press upsets loading)
            start.Bench(data, userHome ? null : cacheDir, EnterFrom(r, 4), r.Has("CARDTIMES=1") && (eng == Engine.Victory || eng.VictoryKin));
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
                var lArgs = launchArgs.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => BuildConfig.Said(x, configCopy)).ToList();
                if (ConsoleArg(extraArgs) != null && ConsoleArg(lArgs) != null)
                {
                    Event($"{r.Label}: its ARGS has --console {ConsoleArg(extraArgs)} and its launcher passes --console {ConsoleArg(lArgs)}: the launcher's is left out (a second --console stops the game)");
                    lArgs = DropConsole(lArgs);
                }
                extraArgs.AddRange(lArgs);
            }
            if (!File.Exists(exe)) { r.Done($"not run: no {eng.Exe} at {exe}"); return null; }
            var facts = new RunFacts { Label = r.Label, Lines = r.Lines.ToArray(), Save = save, Tree = r.Tree, Exe = exe, Rules = rules, Started = r.Start, ExternalAt = "0", Background = "",
                LaunchFrom = launch?.From, LaunchArgs = launch?.Args, LaunchLines = launcherLines };
            if (Os.Helper.PresentMon() == null) GetPresentMon(r);
            if (r.Has("VIDEO=1")) GetFfmpeg(r);
            var smiDeepFields = r.Has("DEEP=1") ? DeepSmiFields(r) : "";
            var smiLight = LightSmiFields();   // (throttle reasons and the PCIe link: checked once per driver, before the game starts)   // (before the game starts: not inside the timed seconds)
            WriteTools(r, plan, deep, plan.Wpr != "", plan.Rgp);
            RemoveInputStubs();
            if (!r.Has(LockedTest.FromWindow) && LockedTest.WhyOlder(r.Label, r.Lines, Engine.OfExe(exe), exe) is string older) { r.Done("not run: " + LockedTest.Refusal(older)); return null; }
            // (the locked test in place of the one asked for, wherever the add-on can go into the game: LockedTest.cs)
            if (LockedTest.FileOf(r.Label, r.Lines, routeFile) is string locked)
            {
                var not = LockedTest.WhyNotHere(locked, r.Lines, Engine.OfExe(exe), exe, out var tried); facts.LockedTry = tried;
                if (not == null) { routeFile = locked; facts.Locked = true; facts.Pictures = PictureTest.Is(locked); }
                Event(not == null ? $"{r.Label}: everything in this test is the same as in every other run of it" : $"{r.Label}: the older version of this test, its cars, people, wind and clouds not the same every run: {not}");
            }
            else if (routeFile != null && RouteBench.CantFly(routeFile, Engine.OfExe(exe), r.Lines, exe) is string cant) { r.Done("not run: " + cant); return null; }
            if (routeFile != null && !facts.Locked && LockedTest.NoWay(Os.Name, exe, workDir, routeFile, Engine.OfExe(exe), r.Lines) is string noWay) { r.Done("not run: " + noWay); return null; }
            bool routeMode = routeFile != null;
            StageRoute(r, exe, workDir, routeDir, routeFile, env, out var routeResultsFile, out var scriptFlight, out var beside);
            try { Toolchain.PlaceVcRuntime(exe, StubList); } catch (Exception e) { Event($"{r.Label}: the Visual C++ runtime could not be put beside the game: {e.Message}"); }
            if ((Hustler.Lacks(exe) ?? Os.Processes.Lacks(exe)) is string lacks) { r.Done($"not run: {Path.GetFileName(exe)} cannot start on this PC: {lacks}"); return null; }
            var detour = Os.Cards.Detour(); if (detour != null) Event($"{r.Label}: {detour}");
            if (Os.Windows.Locked()) Event($"{r.Label}: {LockedNote}");
            if (Os.Cards.PreferFast(exe)) Event($"{r.Label}: Windows is told to run {Path.GetFileName(exe)} on the fast graphics card (its Settings, Display, Graphics)");
            WaitForThePlayer(r, 10); U.KillGame();   // (only a game of the runner's own: one left from an earlier run)
            r.Progress("Starting the game", 10);
            File.Delete(Lab.R(r.Label + "-timed.txt"));   // (a redo's earlier window)
            foreach (var old in new[] { Captures.Trace(r.Label), Captures.Trace(r.Label + "-after"), Lab.R(r.Label + ".rgp") }) if (old != null) File.Delete(old);   // (and its recordings, which would be shown as this one's)
            // (and everything else an earlier try of this name left: never read or exported as this try's)
            foreach (var old in new[] { "-started-with.txt", "-game-settings.txt", "-crash.txt", "-pack-settings.txt", "-overlay.txt", "-timer.txt", "-timer.log", "-gpu-crash.txt", "-presentmon.csv", "-presentmon.done", "-route-now.txt", "-captures-interrupted.txt", "-caption.csv", "-telemetry.csv", "-threads.csv", "-threads-by-second.csv", "-thread-waits.csv", "-nvidia.csv", "-gpu.csv", "-gpu-card.txt", "-rgp.log", "-memory.csv", "-from-start.csv", "-start-threads.csv", "-shader-files.csv", "-deck.jpg", "-state.csv", "-presentmon-whole.csv", "-hook.csv", "-hook.json", "-after-cpu.txt", "-after-threads.txt", "-framegen.txt" }) File.Delete(Lab.R(r.Label + old));
            try { foreach (var old in Directory.GetFiles(Lab.Results, r.Label + "-shot-*.jpg")) File.Delete(old); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            try { PartPictures.Forget(r.Label, Path.Combine(Lab.Export, Report.BuildName(r.Label), Report.RunName(r.Label))); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            Data.Forget(r.Label);
            var prevFront = Os.Windows.Front();
            if (eng.OwnProgram && !PlaySets.Of(U.BuildName(r.Tree)).ContainsKey(eng.Env + "CACHE_DIR"))
                try { if (SetUp.Shaders(exe, Path.Combine(cacheDir, "hustler")) is string took) Event($"{r.Label}: uses a copy of the shaders the build's own launcher made ({took})"); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Event($"{r.Label}: the shaders the build's own launcher made could not be copied: {e.Message}"); }
            // (a build without shaders: a copy of those that are on this PC already, so only the missing ones are made)
            if (!userHome) { var its = Data.KnownBuilds(); if (its.FirstOrDefault(b => string.Equals(b.Exe, exe, StringComparison.OrdinalIgnoreCase)) is { } me && TakeOver.MayBegin(me)) { using var ended = new System.Threading.CancellationTokenSource(); TakeOver.Begin(me, its, part => { if (stop) ended.Cancel(); r.Progress($"Copying shaders this PC has already, {part * 100:0}%", 10); }, stop: ended.Token); } }
            start.OwnProgram(exe, cacheDir, ConsoleArg(extraArgs), PlaySets.Of(U.BuildName(r.Tree)));
            if (!ForkTakes.Console(eng, exe)) extraArgs = extraArgs.Where((x, i) => !(x == "--console" || (i > 0 && extraArgs[i - 1] == "--console"))).ToList();   // (an argument not every kind of build knows)
            extraArgs = rules.Without(extraArgs);
            var gameArgs = eng.Args(r.Key("RUN"), StraightIn.PastVideos(eng, exe, extraArgs));   // (no opening videos in a test, as in Play)
            if (OwnHome.Make(eng, cacheDir, data, TestBlur.Options(r.Lines), part => r.Progress(part, 10), say => Event($"{r.Label}: {say}"), out var homeSettings) is string noHome) { r.Done("not run: " + noHome); return null; }
            if (SaveLayout.Make(eng, exe, data) is string noSave) { r.Done("not run: the benchmark save could not be given to this build"); Event($"{r.Label}: the benchmark save could not be put into this build's own layout: {noSave}"); return null; }
            string exactScreen = null;   // (the screen the pack's settings name to the game)
            start.ForBuild(data, uncapped, Runtimes.Folders(exe, eng.Env), size => exactScreen = U.Key(r.Lines, "SCREEN") is { Length: > 0 } chosen ? chosen : size.Split('x') is { Length: 2 } wh && int.TryParse(wh[0], out var sw) && int.TryParse(wh[1], out var sh) ? Os.Desktop.ScreenOfSize(sw, sh) : null);
            // (a pack that asks for DLSS where nobody else named an upscaler: the card may not have it)
            foreach (var l in CardUpscaler.Put(CardUpscaler.OnAmd(Os.Cards.Main(), Os.Cards.All()), w => ExeWords.Has(exe, w, true), r.Lines.Skip(1), env)) { start.PackLines.RemoveAll(x => x.StartsWith(l.Split('=')[0] + "=")); start.PackLines.Add(l); }
            if (DlssFile.Borrowed(exe, eng.Env, env) is string lent) Event($"{r.Label}: {lent}");
            ForkTakes.Home(eng, exe, env, data, userHome ? null : cacheDir, TestBlur.Asked(r.Lines.Skip(1)));
            rules.PutTest(env, r.Lines.Skip(1), uncapped); rules.Folders(env, userHome ? null : cacheDir, data); rules.Without(env);
            // (what this program refused before, of all that is put together so far; what is added later goes in LaunchGame)
            facts.LeftOut = RefusedAtStart.For(exe);
            if (facts.LeftOut.Count > 0) { gameArgs = RefusedAtStart.LeaveOut(facts.LeftOut, gameArgs, env); Event($"{r.Label}: left out, because this build refused it at an earlier start: {string.Join(", ", facts.LeftOut)}"); }
            facts.AskedScreen = exactScreen;
            if (exactScreen != null) Event($"{r.Label}: the game is asked to open on {exactScreen}, {(U.Key(r.Lines, "SCREEN") == exactScreen ? "the screen this test names" : exactScreen == Engine.MainScreen() ? "the main screen, or the largest where the desktop marks none" : "a screen of exactly the picture's size")} (SCREEN=<name> in a test names another)");
            start.NoBlur(name => ExeWords.Names(exe, name, true));
            if (eng.Home != "") start.Home(OwnHome.Places(cacheDir), homeSettings);
            if (start.RuntimeKeys.Count > 0) Event($"{r.Label}: the game is told where its upscaler files are, as its own launcher tells it: {string.Join(", ", start.RuntimeKeys)}");
            // (written down beside the run, as the uncapped lines are: over a launcher's own choice of the same, such as nativ64's adaptive resolution)
            U.Write(Lab.R(r.Label + "-pack-settings.txt"), string.Join("\r\n", start.PackLines) + (start.PackLines.Count > 0 ? "\r\n" : ""));
            if (start.AsIs.Count > 0) Event($"{r.Label}: {start.AsIs.Count} setting{(start.AsIs.Count == 1 ? "" : "s")} the Test Lab does not know, passed to the game as written: {string.Join(", ", start.AsIs)}");
            // The build's own shader preparation (precompile / prepare-shaders / preload), once per program and cache, before
            // its first benchmark (BuildPrep.cs). With the run's environment so far: its switches and caches, no input script.
            { var prepWhy = PrepareBuild(r, exe, gameArgs, workDir, env, eng.Env); if (r.Skipped) throw new SkipTest(); if (prepWhy != null) { r.Done(prepWhy); return null; } }   // (Skip closes the program that prepares them)
            // A warm-up (a run named <setup>-warm) is there to make every shader before the timed runs: on as many threads as the PC's memory can
            // hold beside the game (ShaderThreads.cs), unless the test or its launcher says how many. Timed runs and Play keep the build's own
            // numbers (after its preparation, which has no game beside it and picks its own): they change how fast shaders are made, not which, and a timed run makes none.
            if (IsWarmUp(r.Label) && ShaderThreads.Give(exe, own ?? "VICTORY_", env, withGame: true) is { Length: > 0 } given)
                Event($"{r.Label}: warm-up: {given} (shaders made on up to {Environment.ProcessorCount} threads, as this PC's memory allows; the timed runs keep the build's own)");
            var presetScript = facts.Locked ? null : r.Key("INPUT_SCRIPT");   // (a locked test's camera is the add-on's)
            if (presetScript != null && !string.IsNullOrEmpty(eng.Env) && !env.Keys.Any(k => k.EndsWith("_INPUT_SCRIPT", StringComparison.OrdinalIgnoreCase)))
            {
                if (presetScript != "" && !File.Exists(presetScript)) throw new FileNotFoundException("Preset input script was not found.", presetScript);
                env[eng.Env + "INPUT_SCRIPT"] = presetScript;
            }
            SetDefaultInput(r.Label, r.Key("EXTERNAL"), routeMode, !r.Has("PRESS=0"), eng.Env, env);
            if (!r.Has("PRESS=0") && KeyScripts.GiveFile(exe, eng.Env, Lab.R(r.Label + "-keys.txt"), env)) Event($"{r.Label}: this build takes keys only in front, so it also gets the Test Lab's presses in a file");
            // The build's NVIDIA shader-heap setting (0x001abc0f) in the driver's profile, written by the helper (NvHeap.cs)
            // once per exe per session; every outcome but "already there" is an event.
            try
            {
                if (string.Equals(Os.Cards.Main()?.Vendor, "nvidia", StringComparison.OrdinalIgnoreCase) && EnsureNvProfile(exe) is string nv
                    && !nv.StartsWith("ok already", StringComparison.OrdinalIgnoreCase) && !nv.StartsWith("skip", StringComparison.OrdinalIgnoreCase))
                    Event($"{r.Label}: NVIDIA shader-heap profile: {nv}");
            }
            catch (Exception ex) { Event($"{r.Label}: NVIDIA shader-heap profile: error: {ex.Message}"); }
            facts.ShaderHeap = ShaderHeapOf(exe);
            // (HOOK=0: not asked, what the hook costs when a build carries it and nothing reads it. HOOK=2 or CARDTIMES=1: read in detail)
            start.Guards(!r.Has("GUARD=0"), !r.Has("HOOK=0"), !r.Has("PRESS=0"));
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
            facts.Measurement = Measurement.Capture(routeFile, workDir, env, !r.Has("PRESS=0")); facts.Measurement.Locked = facts.Locked;
            KeyScripts.ForBuild(eng, env);   // (after the measurement: it keeps the script file's checksum)
            lifetime.Advance(RunLifetime.Phase.Launch);
            // (no game: what records already is ended, nobody else would)
            void NothingToRecord() { if (rgpSession != null) Rgp.Stop(rgpSession); if (wprOn) Event($"{r.Label}: the recording was thrown away, the game did not start ({Os.Helper.Request("cancel_capture", new[] { r.Label }, 65000)})"); }
            if (r.Skipped) { NothingToRecord(); throw new SkipTest(); }
            int? game; try { game = LaunchGame(r, exe, gameArgs, workDir, env, rules, beside); } catch { NothingToRecord(); throw; }
            // (as Play does: a desktop that opens a full-screen game beside the Lab, whichever screen the game asked for; nothing on Windows)
            if (game is int started && exactScreen != null) { var fill = exactScreen; System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { Os.Windows.FillScreen((uint)started, fill); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }); }
            if (!game.HasValue) { NothingToRecord(); return null; }
            if (wprOn && Os.Name == "Linux") { var g = Os.Helper.Request("wpr", new[] { "game", r.Label, game.Value.ToString() }, 15000); if (!g.StartsWith("ok")) Event($"{r.Label}: the recorder was not told which program is the game: {g}"); }
            var session = new BenchmarkSession
            {
                Run = r, Facts = facts, Plan = plan, Rgp = rgpSession, Wpr = wprOn,
                Cache = cacheDir, Environment = env, Prefix = own, PreviousWindow = prevFront,
                RouteLog = routeResultsFile, RouteFile = routeFile, Flight = scriptFlight, SmiDeep = smiDeepFields, SmiLight = smiLight
            };
            lifetime.Advance(RunLifetime.Phase.Capture);
            var measured = MeasureGame(session, game.Value);
            if (facts.Locked && !r.Skipped && LockedTest.MayFail(Os.Name, exe, workDir, Engine.OfExe(exe))) LockedTest.Flown(exe, U.Lines(routeResultsFile), r.Has("RETRY=1"), U.Lines(Lab.R(r.Label + "-crash.txt")));
            return measured;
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
            public string Cache, Prefix, RouteLog, RouteFile, SmiDeep, SmiLight;
        }
    }
}
