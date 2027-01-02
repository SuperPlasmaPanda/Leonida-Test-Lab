// One test's build (see RunnerSteps.cs): found or made, its game file picked, its tools planned, and the game started.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static partial class Runner
    {
        // ENTERFROM=<seconds> (4 to 140), else first: when the first automatic Enter comes, by the build's own key list or in its window
        static int EnterFrom(Run r, int first)
        {
            var ef = r.Lines.Skip(1).FirstOrDefault(l => l.StartsWith("ENTERFROM=", StringComparison.OrdinalIgnoreCase));
            return ef != null && int.TryParse(ef.Substring(10).Trim(), out var v) ? Math.Max(first, Math.Min(140, v)) : first;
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

        // The ready program somewhere in the folder added becomes the test's own (PREBUILT, EXE), its folder the build's. False: none is there.
        static bool TakeReadyProgram(Run r)
        {
            var found = Engine.FindExe(r.Tree, Engine.Named(r.Key("KIND"))); if (found == null) return false;
            r.Lines.RemoveAll(l => l == "PREBUILT=1" || l.StartsWith("EXE=")); r.Lines.Add("PREBUILT=1"); r.Lines.Add("EXE=" + found); r.Tree = Path.GetDirectoryName(found);   // (once: a redo of a redo carries them already)
            return true;
        }

        // For the self-check: a build added with these queue lines, the program found for it, and what its status says.
        internal static (string exe, string status) AddedAs(string tree, params string[] lines)
        {
            var status = Path.Combine(tree, "status.txt"); var r = new Run { Label = "selftest-add", Tree = tree, Status = status, Lines = lines.ToList() };
            PrepareBuild(r, true); return (r.Key("EXE"), U.Read(status));
        }

        static (Engine engine, string target, string exe, bool deep, ToolPlan plan)? PrepareBuild(Run r, bool prepare)
        {
            // 1. Get the build.
            var fetch = r.Key("FETCH");
            if (!string.IsNullOrEmpty(fetch))
            {
                if (Data.FolderFor(r.Tree, !prepare) is var free && free != r.Tree) { Event($"{r.Label}: there is a build named {U.Leaf(r.Tree)} already, so this one is {U.Leaf(free)}"); r.Tree = free; r.Lines.RemoveAll(l => l.StartsWith("REPO=")); r.Lines.Add("REPO=" + free); }
                try { Fetch(fetch, r.Tree, r); Event("downloaded: " + fetch); }
                catch (StopRunner) { throw; }
                catch (Exception e) { try { if (Directory.Exists(r.Tree) && !Directory.EnumerateFileSystemEntries(r.Tree).Any()) Directory.Delete(r.Tree); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } r.Done($"not run: download failed ({fetch}): {e.Message}"); Event($"download failed for {r.Label}: {e.Message}"); return null; }
            }
            // A build that makes its program on this PC, from the player's own game (Hustler.cs): made when it is added, and when it is gone.
            // (also when its launcher's program was picked, which is not the game's)
            var named = (r.Key("EXE") ?? "").Trim('"'); var has = File.Exists(named) && Engine.IsGameExe(named) ? named : named == "" && !prepare ? Engine.FindExe(r.Tree) : null;
            // (one that is there but can't start: the build's own tool may get it ready. A build added by another program of its own, an older renderer, gets the one that tool makes)
            bool whole = has != null && Hustler.Lacks(has) == null && (!prepare || Hustler.Library(has) != null || !SetUp.CanMake(r.Tree, true));
            var maker = (r.Has("AUTO=1") || r.Has("PREBUILT=1")) && !whole ? Hustler.Maker(r.Tree) : null; var tool = maker == null ? null : SetUp.Tool(maker.Value.Tool);
            if (tool != null || maker != null && has == null)
            {
                string made;
                if (tool != null) { made = MadeWhole(r, tool, maker.Value.Library); if (made == null) return null; MixedUp.Replaced(Path.GetDirectoryName(tool)); }
                else
                {
                    r.Progress("Making the build's program from your game", 3);
                    var before = DateTime.UtcNow.AddSeconds(-2); var (own, why) = Hustler.Make(r.Tree, maker.Value); if (own == null) { r.Done("not run: " + why); return null; }
                    // (two engines in one download, and the new one gets its shader pack only when it is first opened: the one that can start now, Visix 1.0.8, VCRR 0.7)
                    if (Hustler.Lacks(own) != null && Engine.FindExe(r.Tree) is string starts && starts != own && Hustler.Lacks(starts) == null)
                    {
                        if (File.GetLastWriteTimeUtc(own) >= before) File.Delete(own);
                        made = starts; Event($"{r.Label}: {Path.GetFileName(starts)} is taken, the build's other engine has never been opened and can't start yet");
                    }
                    else { made = own; Event($"{r.Label}: " + (File.GetLastWriteTimeUtc(made) < before ? $"{Path.GetFileName(made)}, made from your own copy of the game, is there already" : $"made {Path.GetFileName(made)} from your own copy of the game, as the build's own setup does")); }
                }
                r.Lines.RemoveAll(l => l == "PREBUILT=1" || l.StartsWith("EXE=")); r.Lines.Add("PREBUILT=1"); r.Lines.Add("EXE=" + made); r.Tree = Path.GetDirectoryName(made);
            }
            else if (r.Has("AUTO=1"))
            {
                var src = FindSource(r.Tree);
                if (src != null) r.Tree = src; else TakeReadyProgram(r);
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
                Engine want = null; try { want = Packs.Wanted(r.Tree, exeLine); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (want != null)
                {
                    if (!r.Has("PACK_OK=1") && !Packs.Approved(want.Name) && !SetUp.MayFetch("pack " + want.Name, r.Queued, () => LabScreen.Now.AskPack(want)))
                    { r.Done($"not run: this is a {want.Shown} build, which needs its build pack, and that was not agreed to (agree when asked, or add PACK_OK=1 to the test)"); return null; }
                    try { if (Packs.Install(want.Name) == null) throw new Exception("the pack file could not be read"); Packs.Approve(want.Name); Event($"{r.Label}: got the build pack for {want.Shown} ({Words.Folder("Data\\App\\packs\\")}{want.Name}.txt)"); }
                    catch (Exception e) { r.Done($"not run: the build pack for {want.Shown} could not be downloaded ({e.Message})"); return null; }
                }
            }
            // (the first build of its kind: only the pack that just came names its program, so it is looked for once more)
            if (r.Has("AUTO=1") && !hasSource && !prebuilt && TakeReadyProgram(r)) { CurrentBuild = U.BuildName(Data.TreeOf(r.Tree)); prebuilt = true; exeLine = r.Key("EXE"); }
            if (!hasSource && Engine.NoStarter(r.Tree, Engine.All.Concat(Packs.Index())) is string starter) { r.Done("not run: " + starter); return null; }
            var eng = Engine.OfTree(r.Tree, r.Key("KIND"), exeLine);
            string targetNamed = r.Key("TARGET") != null ? Path.Combine(r.Tree, Regex.Replace(r.Key("TARGET"), "[^A-Za-z0-9_-]", "")) : null;
            bool bySource = hasSource && !prebuilt && Engine.Named(r.Key("KIND")) == null; if (bySource) eng = Engine.OfSource(r.Tree, targetNamed) ?? eng;
            if (!hasSource && !(prebuilt && (File.Exists(eng.Built(r.Tree)) || File.Exists(exeLine))))
            {
                bool cmake = File.Exists(Path.Combine(r.Tree, "CMakeLists.txt"));
                var other = Os.Name == "Windows" || !Directory.Exists(r.Tree) ? null : Directory.EnumerateFiles(r.Tree, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
                r.Done(other != null ? $"not run: this is the build's Windows version ({Path.GetFileName(other)}). On {Os.Name} the Test Lab runs native {Os.Name} builds: add the build's {Os.Name} download instead"
                             : cmake ? $"not run: {CurrentBuild} is C++ source code (CMake), which the Test Lab does not compile. Build it as its own guide says, then add the folder with its exe"
                             : Engine.WhyNone(r.Tree) is string none ? $"not run: {none}"
                             : $"not run: no source (Cargo.toml) or game exe ({string.Join(", ", Engine.All.SelectMany(e => e.Exes).Select(x => Os.Name == "Windows" ? x : Path.GetFileNameWithoutExtension(x)))}) found in {r.Tree}"); return null;
            }
            if (!prepare && !eng.GameOk) { r.Done("not run: " + eng.Missing); return null; }
            // A pack is found by its exe, so every fork that shares it (larp.exe: dilih, larp-winner, GIMZZY...) matches the same
            // pack: name the pack only for its own build, else the family, never another build's name.
            if (eng != Engine.Victory) Event($"{r.Label}: " + (CurrentBuild.IndexOf(eng.Name, StringComparison.OrdinalIgnoreCase) >= 0 || Engine.All.Count(e => e.Exes.Intersect(eng.Exes, StringComparer.OrdinalIgnoreCase).Any()) == 1
                ? $"this build is {eng.Shown}" : $"a {Path.GetFileNameWithoutExtension(eng.Exe)} fork ({eng.Exe}{(string.IsNullOrEmpty(eng.Env) ? "" : ", " + eng.Env + " settings")})"));

            // 2. Build it.
            // DEEP=1: everything the run can record at once (a run to learn why, not to time: the recording costs frames):
            // the diagnostics build's log lines and nvidia-smi's every field 10 times a second. Built in a folder of its own.
            bool deep = r.Has("DEEP=1");
            // The tools this run uses: the queue file's own keys, else what Settings has on (ToolOn.<id>; TOOLS=0: not
            // Settings).
            var plan = PlanTools(r);
            string target = targetNamed;
            if (deep && target == null && !prebuilt) target = Path.Combine(r.Tree, "target-deep");
            var buildLog = Lab.R(r.Label + "-build.txt");
            // Compiling: only when it is needed (never built, or its source code or features changed since
            // it was built), and only when it is allowed (the cog's "Make the game again when its code is new or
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
                        if (ready == null) { r.Done("not run: this build is source code and has to be made into a game first. Tick \"It is source code\" when adding it (or turn on \"Make a game again when its source code changes\" in Settings > Advanced), or add a ready " + eng.Exe); Event($"{r.Label}: not run: {need}, and compiling is off"); return null; }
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
                    if (bySource && (eng.Package == null || eng == Engine.Victory && !eng.Matches(r.Tree)))
                    {
                        var several = Engine.SourcePrograms(r.Tree).Select(p => p.Program).ToArray();
                        r.Done("not run: this source code " + (several.Length == 0 ? "has no program in it that the Test Lab could compile" : "makes several programs (" + string.Join(", ", several) + "), and none of them is known as the game's") + ". Add the build's ready download instead"); return null;
                    }
                    Event($"{r.Label}: compiling ({need})");
                    if (Os.Name == "Linux" && (r.Has("PORTABLE_CPP=1") || r.Has("MINIMAL_CPP=1"))) Event($"{r.Label}: PORTABLE_CPP and MINIMAL_CPP choose which of Microsoft's compiler files a Windows build uses; on Linux the system's own C compiler is used, so they change nothing here");
                    if (!Toolchain.Ensure(s => r.Progress(s, 3), Event, r.Has("PORTABLE_CPP=1"), false, r.Has("MINIMAL_CPP=1"))) { r.Done("not run: " + Toolchain.Why); return null; }
                    Toolchain.RustFor(r.Tree);
                    var cargoArgs = "build --release -p " + eng.Package + (features != "" ? " --features " + features : "");
                    int rc = Cargo(cargoArgs, r.Tree, target, buildLog, r);
                    if (rc != 0 && Toolchain.LacksWhole(U.Lines(buildLog)))
                    {
                        Event($"{r.Label}: this source needs Microsoft's whole C++ compiler and Windows SDK, which this PC has not");
                        if (Toolchain.EnsureWhole(s => r.Progress(s, 3), Event)) rc = Cargo(cargoArgs, r.Tree, target, buildLog, r);
                    }
                    if (rc != 0) { var said = CompilerSays(U.Lines(buildLog)); r.Done("build failed" + (said == null ? "" : ": " + said)); Event($"done: {r.Label} (build failed: {said ?? "see its build log"})"); return null; }
                    // (so "nothing changed" holds from now: the built game is at least as new as its source)
                    try { if (File.Exists(builtExe)) { File.SetLastWriteTimeUtc(builtExe, DateTime.UtcNow); U.Write(builtNote, features); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
            }

            if (bySource) eng = Engine.OfSource(r.Tree, target) ?? eng;   // (just compiled: now its settings' names can be read)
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

        static int? LaunchGame(Run r, string exe, string gameArgs, string workDir, Dictionary<string, string> env, RulesHere rules, string beside = null)
        {
            Os.Windows.KeepAwake();   // (a screen that is off comes on before the game opens its window)
            foreach (var k in Engine.OwnPanelSwitches(exe)) env[k] = "0";   // (only the Lab's overlay: Engine.OwnPanels)
            rules.Without(env); if (rules.Used.Count > 0) Event($"{r.Label}: changed by the build's rules: {string.Join(", ", rules.Used)}");
            // The Lab's card timer goes into every game it starts (timer\cardtimer.cpp): the card's work timed in any build,
            // about 2% of the fps, for the crash breadcrumbs. TIMER=0 leaves it out.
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
            if (RefusedAtStart.For(exe) is { Count: > 0 } refused) gameArgs = RefusedAtStart.LeaveOut(refused, gameArgs, env);
            r.Given = (gameArgs, env.Keys.Where(QueueCheck.GameSetting).ToList());
            int pid; try { Hustler.Give(exe, env, test: true); pid = Os.Processes.Start(exe, gameArgs, workDir, Lab.R(r.Label + "-ztrx.log"), Lab.R(r.Label + "-ztrx.err"), EnvBlock.With(env), own: true, load: new[] { timer, beside }.Where(l => l != null).ToArray()); }
            catch (Exception e) { r.Done($"not run: the game did not start ({exe}): {e.Message}"); return null; }
            if (beside != null) Event($"{r.Label}: the Lab's camera add-on " + (Os.Processes.LoadQueued ? "put into the game, beside the build's own files" : "could not be put into the game"));
            if (timer != null)
            {
                Event($"{r.Label}: card timer " + (Os.Processes.LoadQueued ? "put into the game" : "could not be put into the game"));
                if (Os.Processes.LoadQueued) U.Write(Lab.R(r.Label + "-timer.txt"), "card-timer=on (the Lab's timer in the game: the card's work timed on one frame in " + HookReader.TimedFrames + " while read in detail)");
            }

            Os.Processes.WatchExit(pid);   // (its exit code for a crash record: readable only through a handle opened while it runs)
            return pid;
        }
    }
}
