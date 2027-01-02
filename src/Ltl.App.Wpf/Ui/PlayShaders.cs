// A build's shader cache on the Play page: its size, warming it up, clearing it; and the runtimes a build needs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ltl
{
    public partial class MainUi
    {
        // ---------------- shader cache: size, warm up (the benchmark's preload step), clear (asks first) ----------------
        readonly Dictionary<string, long> shaderSize = new Dictionary<string, long>(); readonly Dictionary<string, DateTime> shaderAt = new Dictionary<string, DateTime>(); string warming, warmStep = ""; double warmPct = -1;   // (warmStep: how far the warm-up is, from its log)
        string CacheOf(KnownBuild k) => GameStart.CacheOf(k, make: false);   // (a preset keeps its own; a build the same cache as its tests)
        void ShaderSizeLater(KnownBuild k)
        {
            if (shaderAt.TryGetValue(k.Name, out var at) && (DateTime.UtcNow - at).TotalSeconds < 60) return; shaderAt[k.Name] = DateTime.UtcNow;
            string dir; try { dir = CacheOf(k); } catch { return; }
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                long n = 0; try { if (Directory.Exists(dir)) n = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                win.Dispatcher.BeginInvoke(new Action(() => { if (!shaderSize.TryGetValue(k.Name, out var o) || o != n) { shaderSize[k.Name] = n; playMoreSig = null; cardsSig = null; FillPlayMore(FindBuild(playPick), playPick); } }));
            });
        }
        string ShaderTip(KnownBuild k)
        {
            var w = Lab.Get("ShaderWarm:" + k.Name, null);
            return "Its shader cache (the game's compiled shaders and pipelines)" + (w != null && DateTime.TryParse(w, out var wd) ? $"\nLast warmed up {Ago(wd)}" : "") + "\nClick for: warm up, clear, open folder";
        }
        void ShaderMenu(KnownBuild k, Button at)
        {
            var m = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.Bottom };
            Action<string, Action, bool, string> add = (h, a, on, tip) => { var i = new MenuItem { Header = h, IsEnabled = on, ToolTip = tip }; i.Click += (s, e) => a(); m.Items.Add(i); };
            bool canWarm = WarmCmd(k.Exe, () => { }) != null && warming == null;   // (not known yet: asked on a worker, never on the window's thread)
            bool busy = Runner.Current != null || (playProc != null && !playProc.HasExited) || warming != null;
            add("Warm up shaders", () => AskShaders(k, () => WarmShaders(k)), canWarm && !busy, warming != null && warming != k.Name ? $"{U.Pretty(warming)[0]}'s shaders are being made: wait until they are done" : WarmAsked(k.Exe) ? "The build is being asked whether it can: open this menu again in a moment" : canWarm ? "Builds every shader and pipeline now with no window (the benchmark's preload step), so the first minutes of play don't stutter" : "This build has no preload command");
            if (Runtimes.ScriptOf(k.Exe) != null) add("Get runtimes (D3D12 / upscaler / SDL3)", () => FetchRuntimes(k), !busy, "Downloads or repairs this build's DirectX 12, FSR/DLSS and SDL3 files using its own verified script");
            if (TakeOver.MayPick(k)) add("Use shaders from another folder…", () => ShadersFrom(k), !busy, "For shaders the Lab didn't find by itself, such as those of another copy of this build. They are copied, and nothing in that folder is changed");
            add("Clear shader cache…", () =>
            {
                string dir = CacheOf(k);
                if (!Box($"Delete the shader cache of {U.Pretty(k.Name)[0]}?\n\n{dir}\n\nThe game builds it again as you play (expect stutters at first). Saves are not touched.", "Clear shader cache", "Clear", true)) return;
                ClearShaders(k.Name, dir);
            }, !busy, "Deletes it after asking. Never done on its own");
            add("Open its folder", () => { var d = CacheOf(k); Directory.CreateDirectory(d); Os.Desktop.OpenFolder(d); }, true, null);
            Shell.OpenMenu(m);
        }
        // (asked for by the person: nothing else calls it)
        void ClearShaders(string build, string dir, List<KnownBuild> known = null)
        {
            if (!Runner.BeginCleanup("clearing the shader cache")) { Toast("Not now", "The Test Lab is busy. Try again in a moment.", Txt2C, null); return; }   // (no game starts in a folder that is being emptied)
            // (thousands of files: deleted on a worker, the window answers meanwhile; no cache yet is nothing to delete)
            Toast("Clearing the shader cache…", U.Pretty(build)[0], Txt2C, null);
            System.Threading.Tasks.Task.Run(() =>
            {
                string err = null; var all = known ?? allBuilds ?? new List<KnownBuild>();
                try { if (Directory.Exists(dir)) SavePlaces.ClearShaders(dir, all); if (known == null || TakeOver.Of(build) != null) TakeOver.Told(build, TakeOver.Of(build)?.From, "done");   // (cleared by the person: not copied again by itself)
                } catch (Exception ex) { err = ex.Message; } finally { Runner.Cleaning = false; }
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (err != null) Msg("Some files could not be deleted: " + err, "Clear shader cache"); else Toast("Shader cache cleared", U.Pretty(build)[0], Txt2C, null);
                    shaderAt.Remove(build); if (FindBuild(build) is { } k) ShaderSizeLater(k);
                }));
            });
        }
        // Warm-ups of builds in Builds\ still going with no Test Lab following them (the Lab was closed, crashed or
        // updated): stopped. A warm-up runs only while the Test Lab that started it is open.
        static void StopLeftWarmups()
        {
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcesses())
                    using (p)
                    {
                    try
                    {
                        if (!Engine.ProcNames.Contains(p.ProcessName) || !U.GameProc(p)) continue;
                        var said = Os.Processes.CommandLine(p.Id).Split('\n'); var line = said[0].Trim();
                        // (the game's own program warms up with no argument, by a setting: Hustler.cs)
                        if (Regex.IsMatch(line, @"\s(prepare-shaders|preload|precompile)\b") || Regex.IsMatch(line, @"^(""[^""]+""|\S+)$") && Hustler.IsWarmUp(said[^1].Trim(), Os.Processes.EnvironmentOf(p.Id))) p.Kill();
                    }
                    catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
        int warmPid; volatile bool warmStopped; System.Threading.CancellationTokenSource warmCopy; string warmPhase = "", warmNums = "";
        // The warm-up a build's program offers, read from its own command list (its --help), once per program:
        //   prepare-shaders (larp forks), preload (VIctory), precompile (frontier, dilih: the game's shader archive and programs).
        //   null: none (the build makes its shaders while the game runs).
        // The first and the last come as the bare command: how each build's is called is read from its own help as it starts (Runner.PrepArgs).
        static readonly Dictionary<string, string> warmCmds = new Dictionary<string, string>(); static readonly Dictionary<string, List<Action>> warmAsking = new Dictionary<string, List<Action>>();   // (the programs being asked, and who wants to know)
        // later: not asked yet: asked on a worker (it can take seconds), later() called when known, null returned for now.
        void CardsAgain() => win.Dispatcher.BeginInvoke(new Action(() => { cardsSig = null; SafeRefresh(); }));
        // Is this program being asked now?
        static bool WarmAsked(string exe) { lock (warmCmds) return warmAsking.Keys.Any(a => a.StartsWith("WarmCmd:" + exe + "|")); }
        internal static string WarmCmd(string exe, Action later = null)
        {
            try
            {
                if (!File.Exists(exe)) return null;
                if (Hustler.Library(exe) != null) return Hustler.CanWarmUp(exe) ? "" : null;   // (no command: the setting GameStart gives it)
                if (Engine.OfExe(exe) is Engine pack && pack.Prepare != "") return pack.Args(pack.Prepare, null);   // (its pack says how)
                if (Engine.OfExe(exe) is { Home: not "" }) return null;   // (it takes no commands: asked for help it starts as the game, in the person's own folder)
                var key = "WarmCmd:" + exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks;
                string cmds; lock (warmCmds) if (!warmCmds.TryGetValue(key, out cmds)) { cmds = Lab.Get(key, null); if (cmds != null) warmCmds[key] = cmds; }
                if (cmds == null && later != null)
                {
                    lock (warmCmds) { if (warmAsking.TryGetValue(key, out var others)) { others.Add(later); return null; } warmAsking[key] = new List<Action> { later }; }   // (one question per program at a time, and all who asked are told)
                    System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { WarmCmd(exe); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } List<Action> tell; lock (warmCmds) { if (!warmCmds.ContainsKey(key)) warmCmds[key] = ""; warmAsking.Remove(key, out tell); } foreach (var t in tell) try { t(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } });
                    return null;
                }
                if (cmds == null && OperatingSystem.IsWindows() && !GameHooks.IsProgram(exe)) return null;
                if (cmds == null)
                {
                    var psi = new ProcessStartInfo(exe, "--help") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe) };
                    string text = ""; bool answered; using (var p = Process.Start(psi)) { var t = p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync(); answered = p.WaitForExit(15000); if (!answered) try { p.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } text = t.Wait(2000) ? t.Result : ""; }
                    var sec = Regex.Match(text, @"Commands:\s*\r?\n((?:[ \t]+\S.*\r?\n?)+)");
                    cmds = string.Join(",", Regex.Matches(sec.Groups[1].Value, @"^[ \t]{1,4}([a-z][a-z0-9-]*)\b", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value));
                    lock (warmCmds) warmCmds[key] = cmds; if (answered) { Lab.Forget(l => l.StartsWith("WarmCmd:", StringComparison.OrdinalIgnoreCase) && (Regex.Match(l, @"^WarmCmd:(.+)\|\d+=").Groups[1].Value is var its && (its == exe || !File.Exists(its)))); Lab.Set(key, cmds); }   // (no answer in time: asked again next start)
                }
                var has = new HashSet<string>(cmds.Split(',')); var g = Lab.GameDir;
                if (has.Contains("prepare-shaders")) return "prepare-shaders";
                if (has.Contains("preload")) return "preload " + U.Quote(g);
                return has.Contains("precompile") ? "precompile" : null;
            }
            catch { return null; }
        }
        void WarmShaders(KnownBuild k, bool line = false)
        {
            if (Runner.Cleaning) { Toast("Not now", $"Wait for {Runner.CleaningFor} to finish", Txt2C, null); return; }
            if (WarmCmd(k.Exe, () => { }) == null && WarmAsked(k.Exe)) { Toast("One moment", "The build is being asked how it makes its shaders: press it again in a few seconds", Txt2C, null); return; }
            if (WarmCmd(k.Exe, () => { }) == null) { Toast("No warm-up in this build", "It makes its shaders while you play", Txt2C, null); return; }
            if (warming != null) return;
            if (runtimesFor != null) { Toast("Not now", $"{runtimesFor} starts when its runtimes are downloaded: warm up when it is closed", Txt2C, null); return; }
            if (Runner.Current != null || (playProc != null && !playProc.HasExited)) { Toast("Not now", Runner.Current != null ? "A benchmark is running: warm up when it is done" : "A game is running: warm up when it is closed", Txt2C, null); return; }
            var log = Lab.R(System.IO.Path.Combine("play", k.Name + "-preload.log")); Directory.CreateDirectory(Path.GetDirectoryName(log));
            warming = k.Name; Runner.Warming = k.Name; warmPid = 0; warmStopped = false; warmCopy = new System.Threading.CancellationTokenSource(); warmLine = line; linePaused = false; playMoreSig = null; FillPlayMore(k, k.Name);
            int copied = -1; void Copying(double part) { int now = (int)(part * 100); if (now == copied) return; copied = now; warmPhase = part < 0 ? "" : "Copying shaders this PC has"; warmPct = part < 0 ? -1 : now; win.Dispatcher.BeginInvoke(new Action(() => { playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); })); }
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var t0 = DateTime.Now; long awakeAt = 0; bool ok = false; string first = null, missing = null;   // (first: what the person has to do before a warm-up can work)
                try
                {
                    if (Runtimes.Missing(k.Exe))
                    {
                        win.Dispatcher.BeginInvoke(new Action(() => { warmPhase = "Downloading runtimes"; warmNums = Runtimes.ComponentsFor(Os.Cards.Main()); playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); }));
                        var rtErr = Runtimes.Ensure(k.Exe, Lab.R(System.IO.Path.Combine("play", k.Name + "-runtimes.log")));
                        if (rtErr != null) { File.AppendAllText(log + ".err", "Runtime download failed: " + rtErr + "\r\n"); if (Runtimes.Missing(k.Exe)) throw new Exception(rtErr); }   // (without its upscaler alone the game still starts)
                    }
                    // The same settings Play passes, so the shaders made are the ones Play reads (after the download: it names the runtimes' folders).
                    var start = GameStart.Of(k, StartFor.WarmUp);
                    // (after that: it copies the set of the build's own launcher by itself, and one copy is enough)
                    if (TakeOver.MayBegin(k)) { TakeOver.Begin(k, allBuilds ?? new List<KnownBuild>(), part => Copying(part), stop: warmCopy.Token); Copying(-1); if (warmStopped) throw new OperationCanceledException(); }
                    if (!start.WarmArgs(WarmCmd(k.Exe))) { first = "Play this build once first: it warms up the shaders its first start lists"; throw new Exception(first); }
                    using var progress = new CompileProgress(k.Name, log, log + ".err", new[] { CacheOf(k) }.Where(Directory.Exists));
                    string threads = null; double mostMb = 0;
                    if (Hustler.Lacks(k.Exe, warmUp: true, cache: start.Env.TryGetValue(start.Kind.Env + "CACHE_DIR", out var kept) ? kept : null) is string parts) { first = parts; throw new Exception(parts); }
                    if (!start.Kind.OwnProgram && ShaderThreads.Give(k.Exe, string.IsNullOrEmpty(start.Kind.Env) ? "VICTORY_" : start.Kind.Env, start.Env, withGame: false) is { Length: > 0 } given && (threads = given) != null) Runner.Event($"{k.Name}: warm-up: {given}, as this PC's memory allows");
                    Hustler.Give(k.Exe, start.Env);
                    BugReport.ToolStarted(log.Substring(0, log.Length - 4), k.Exe, start.Args);
                    int id = Os.Processes.Start(k.Exe, start.Args, start.Dir, log, log + ".err", start.Block(), own: true); warmPid = id;
                    System.Diagnostics.Process wp = null; try { wp = System.Diagnostics.Process.GetProcessById(id); var _h = wp.Handle; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    if (warmStopped) try { wp?.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (Stop pressed while it was starting)   // (its handle held: the exit code is read at the end)
                    while (Os.Processes.Alive(id))
                    {
                        if (line) Gently(wp); System.Threading.Thread.Sleep(2000);
                        try { if (wp != null) { wp.Refresh(); mostMb = Math.Max(mostMb, wp.PrivateMemorySize64 / 1048576.0); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                        if (Environment.TickCount64 - awakeAt > 30000) { awakeAt = Environment.TickCount64; try { Os.Windows.KeepAwake(false); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }   // (hours with nobody there: the PC does not go to sleep over it)
                        // the newest "N / M" or "processed: N" the build wrote, shown on the Shaders button
                        try
                        {
                            var v = progress.Follow(id); string ph = CompileProgress.Words(v.At.Step), nums = CompileProgress.Numbers(v.At); double pct = v.At.Percent;
                            nums = (nums != "" ? nums + " · " : "") + (v.MinutesLeft != null ? CompileProgress.Left(v.MinutesLeft.Value) + " left in this step · " : "") + (v.Minutes < 1 ? "under a minute" : $"{v.Minutes:0} min") + (v.LowMemory ? " · Low RAM (1 worker)" : "");
                            var step = ph + " " + nums;
                            if (step != warmStep) { if (line) U.Write(ShaderLine.NowFile, $"{k.Name}: {(pct >= 0 ? $"{pct:0}%, " : "")}{step}"); warmStep = step; warmPhase = ph; warmNums = nums; warmPct = pct; win.Dispatcher.BeginInvoke(new Action(() => { ShaderSizeLater(k); playMoreSig = null; FillPlayMore(FindBuild(playPick), playPick); })); }
                        }
                        catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    }
                    warmStep = warmPhase = warmNums = ""; warmPct = -1; ShaderThreads.Keep(k.Exe, threads, mostMb, (DateTime.Now - t0).TotalSeconds);
                    // done only when it ended by itself without an error
                    int code = -1; try { if (wp != null) { wp.WaitForExit(5000); code = wp.ExitCode; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    BugReport.ToolEnded(log.Substring(0, log.Length - 4), $"{(warmStopped ? "stopped by the person" : "ended by itself")}, exit code {code}, after {(DateTime.Now - t0).TotalMinutes:0.0} min");
                    wp?.Dispose(); ok = code == 0 && !warmStopped && Lab.GameOk(Lab.GameDir) && (missing = Runner.NotAllMade(U.Read(log) + "\n" + U.Read(log + ".err"))) == null; progress.Failed = !ok; if (ok) Lab.Set("ShaderWarm:" + k.Name, DateTime.Now.ToString("s"));
                }
                catch (OperationCanceledException) { }   // (Stop pressed while shaders were copied)
                catch (Exception ex) { try { File.AppendAllText(log + ".err", "\r\nTest Lab warm-up error: " + ex + "\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                try { Hustler.TakeBack(); } catch (Exception ex) { Diagnostics.Log("take the Lab's lines out of env.ini", ex); }   // (off the window's thread, where an error nobody takes closes the Lab, and a test with it)
                Runner.Warming = null;
                Func<string> fullLog = () =>
                {
                    var a = U.Read(log).Trim(); var b = U.Read(log + ".err").Trim();
                    return a != "" && b != "" ? a + "\r\n--- stderr ---\r\n" + b : b != "" ? b : a;
                };
                string whyFail = first ?? missing ?? $"{(DateTime.Now - t0).TotalMinutes:0.0} min";
                if (!ok && !warmStopped && first == null && missing == null)
                {
                    var lastErr = fullLog().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault(l => Regex.IsMatch(l, @"(?i)error|fail|missing|cannot|panic|not found|denied"))
                        ?? fullLog().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                    if (Runner.PlayFirst(fullLog())) whyFail = "Play this build once first: it warms up the shaders its first start lists";   // (RYUKI: "nothing to make yet: play once so the game lists its pipelines")
                    else if (!string.IsNullOrEmpty(lastErr) && lastErr.Contains("0x887E0003")) whyFail = "Missing D3D12Core.dll — run Get runtimes or the build's launcher once";
                    else if (!string.IsNullOrEmpty(lastErr)) whyFail = lastErr.Length > 90 ? lastErr.Substring(0, 90) + "…" : lastErr;
                }
                Stats.Warmup(k.Name, (DateTime.Now - t0).TotalSeconds, ok ? "done" : warmStopped ? "stopped" : "failed", whyFail);   // (only when the person turned anonymous stats on)
                win.Dispatcher.BeginInvoke(new Action(() => { warming = null; shaderAt.Remove(k.Name); playMoreSig = null; bool pause = line && linePaused; if (line) LineEnded(k.Name, ok, warmStopped, whyFail, (DateTime.Now - t0).TotalMinutes); if (!pause) Toast(ok ? $"Shaders warmed: {U.Pretty(k.Name)[0]}" : warmStopped ? "Warm-up stopped: what it made is kept" : "Shader warm-up failed", whyFail, ok ? GoodC : warmStopped ? Txt2C : BadC, () => ShowLabText("Preload log", fullLog)); if (!ok && !warmStopped) CopiedAndFailed(k); FillPlayMore(FindBuild(playPick), playPick); }));
            });
        }

        string fetching;   // (the build whose runtimes "Get runtimes" is downloading now)
        void FetchRuntimes(KnownBuild k)
        {
            if (warming != null || Runner.Current != null || (playProc != null && !playProc.HasExited)) return;
            if (runtimesFor != null) { Toast("Already downloading", "The runtimes of " + runtimesFor, Txt2C, null); return; }
            if (fetching != null) { Toast("Already downloading", "The runtimes of " + fetching, Txt2C, null); return; }
            fetching = Runner.Fetching = k.Name;
            var log = Lab.R(System.IO.Path.Combine("play", k.Name + "-runtimes.log"));
            Toast("Downloading runtimes…", Runtimes.ComponentsFor(Os.Cards.Main()), Txt2C, null);
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string err; try { err = Runtimes.Ensure(k.Exe, log, null, force: true); } catch (Exception ex) { err = ex.Message; }
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    fetching = Runner.Fetching = null;
                    if (err == null) Toast("Runtimes ready", U.Pretty(k.Name)[0], GoodC, () => ShowLabText("Runtimes log", () => U.Read(log)));
                    else Toast("Runtime download failed", err.Length > 90 ? err.Substring(0, 90) + "…" : err, BadC, () => ShowLabText("Runtimes log", () => U.Read(log)));
                }));
            });
        }
    }
}
