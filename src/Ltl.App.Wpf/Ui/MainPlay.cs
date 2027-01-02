// Play as the window does it (see MainWindow.cs): starting a build, what is watched while it runs, and how it ended.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Path = System.IO.Path;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        // While a game started with Play runs: is the PC short of memory? Told from Windows alone (free RAM, and committed
        // memory against its limit), the same for every build. Under 2 GB of free RAM Windows starts moving memory to the
        // disk, and builds that make shaders while playing make them more slowly (VODKA, for one, drops to 2 threads), so
        // the game stutters and loads slowly. One toast says so and what helps, at most every 10 minutes; the events get
        // the numbers.
        long playMemCheck, playMemWarned = -600000;   // (Environment.TickCount64: the PC's clock may be set back while a game is played, at the end of summer time)
        void PlayMemoryCheck()
        {
            if (playProc == null || playProc.HasExited || Environment.TickCount64 - playMemCheck < 10000) return;
            playMemCheck = Environment.TickCount64; try { Os.Windows.KeepAwake(false); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (a controller does not count as use: without this the screens go off in the middle of a game)
            if (!Os.Pc.Memory(out var cm, out var lim, out var free) || Environment.TickCount64 - playMemWarned < 600000) return;
            bool lowRam = free < 2048, lowCommit = lim > 0 && cm / lim > 0.9;
            if (!lowRam && !lowCommit) return;
            playMemWarned = Environment.TickCount64;
            string what = lowRam ? $"Only {free / 1024:0.0} GB of RAM is free" : $"{Os.Name} has {cm / 1024:0.0} of its {lim / 1024:0.0} GB committed";
            Runner.Event($"play: {playName}: the PC is short of memory ({what}; {free / 1024:0.0} GB of RAM free, {cm / 1024:0.0} of {lim / 1024:0.0} GB committed)");
            Toast("Your PC is low on memory", what + ": the game makes its shaders more slowly and may stutter. Closing other programs (browser, Discord, music) helps.", WarnC, null);
        }

        // A moment of the game being played, as its card's picture: 4 minutes in (past the start screens and loading), then
        // every 15 minutes while it is played (the newest wins). Taken from the game's own window, on a worker.
        DateTime playShotAt; int playShotPid;
        void PlayPicture()
        {
            if (playProc == null || playProc.HasExited || playName == null) return;
            int pid; DateTime started; try { pid = playProc.Id; started = playProc.StartTime; } catch { return; }
            if (pid != playShotPid) { playShotPid = pid; playShotAt = started.AddMinutes(4); }
            if (DateTime.Now < playShotAt) return;
            playShotAt = DateTime.Now.AddMinutes(15); var build = playName;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var tmp = CardPicFile(build) + ".new.jpg"; Directory.CreateDirectory(CardPicDir); Runner.SaveShot(pid, tmp);
                    if (File.Exists(tmp) && new FileInfo(tmp).Length > 20000) { File.Copy(tmp, CardPicFile(build), true); win.Dispatcher.BeginInvoke(new Action(() => { cardsSig = null; })); }
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
                catch (Exception ex) { Diagnostics.Log("play picture", ex, build); }
            });
        }

        // ---------------- builds, Play ----------------
        ContextMenu menu0() => E<Button>("BtnFolder").ContextMenu;
        // A setup's name as shown: without the "claude-" every agent-queued run starts with (files and tools keep the full name).
        static string Shown(string key) => Regex.Replace(key ?? "", "^claude-", "");
        // A name people can read: the build, with the test's short name after it when that adds something.
        static string Nice(BoardRow r) => string.IsNullOrEmpty(r.Build) || r.Build == r.Name ? r.Name : U.PrettyFull(r.Build) + " (" + r.Name + ")";
        string Series => E<RadioButton>("PlayS")?.IsChecked == true ? "S" : "X";
        // The best build: the top of the leaderboard shown, in the thin line when idle and beside the run going on;
        // with the build picked in the BUILD menu against it.
        void ShowBest()
        {
            var was = StandstillWatch.Doing;   // (asked for outside a refresh as well)
            try
            {
                var m = Series; var rows = boards[m];
                var best = rows.Where(r => !r.Archived).OrderBy(r => r.Older).ThenByDescending(r => r.Med).FirstOrDefault();
                HomeExtras(rows, best, m);
            }
            catch (Exception ex) { DrawError("the page", ex); }
            finally { StandstillWatch.Doing = was; }
        }

        // The build started itself anew (StartedAnew): the game is played on in its new program.
        string playExe; DateTime playBegun; bool playBarsStay; Action<string> playSaid;
        bool PlayGoesOn()
        {
            var next = StartedAnew.Of(playExe, playProc.Id, playBegun); if (next == null) return false;
            playProc = next; Runner.Event($"play: {playName} started itself anew: the new one is followed");
            if (StraightIn.On) StraightIn.Follow(next, playExe, playSaid); OverlayStart(next, null, playBarsStay); Runner.PlayStarted(next.Id, playName); return true;
        }

        long playAt;   // (when Play last started a game: Environment.TickCount64)
        string runtimesFor;   // (the build whose runtimes are being downloaded before it starts)
        string notPlayed;   // (why the last Play started no game, or not yet)
        // Play that starts no game says why. An agent's request gets a message that goes by itself: a box would wait for a click, and no
        // other request, nor the restart of an update, was done until somebody came.
        void NotPlayed(string why) { notPlayed = why; if (inAgent) Toast("Not started", why, BadC, null, 60); else Box(why, "Play"); }
        // An agent's Play: started, or why not.
        string PlayFor(KnownBuild k, string mode)
        {
            notPlayed = null; StartPlay(k, mode);
            return notPlayed != null ? "not started: " + notPlayed : playProc is { HasExited: false } ? "playing " + k.Name : k.Name + " was started and closed at once";
        }
        // Play: the picked build as its own launcher starts it; the player's controller, keyboard and
        // save (My save). Benchmarks wait while it is open.
        // again: once more, without what the build just refused (RefusedAtStart.cs).
        void StartPlay(KnownBuild k, string mode, bool again = false)
        {
            if (Runner.Cleaning) { NotPlayed($"Wait for {Runner.CleaningFor} to finish."); return; }
            if (SaveBackups.GoingBack) { NotPlayed("Your save is being put back. Press Play again in a moment."); return; }
            if (playProc != null && !playProc.HasExited) return;   // (one Play at a time: a second press while the first starts does nothing)
            if (cardVideo != null) { StopCardVideo(); VideosChanged(); }   // (a video on a card would cost the game fps)
            videoWin?.Close();
            if (PlayAfterLine(k, mode)) { notPlayed = "it starts in a moment, when the shaders being warmed up have paused"; return; }
            if (warming != null) { notPlayed = warming + "'s shaders are being warmed up"; Toast("Not now", $"{U.Pretty(warming)[0]}'s shaders are being warmed up: play when that is done, or stop it", Txt2C, null); return; }   // (also while it still downloads: else the game and the warm-up started together)
            if (fetching != null && (fetching == k.Name || Runtimes.Missing(k.Exe))) { notPlayed = "the runtimes of " + fetching + " are being downloaded"; Toast("Still downloading runtimes", $"Play {k.Name} when they are there.", Txt2C, null); return; }
            if (runtimesFor != null && (runtimesFor == k.Name || Runtimes.Missing(k.Exe))) { notPlayed = "the runtimes " + runtimesFor + " needs are still being downloaded"; Toast("Still downloading runtimes", $"{runtimesFor} starts when they are there.", Txt2C, null); return; }
            if (Runtimes.Missing(k.Exe))
            {
                runtimesFor = k.Name; notPlayed = "its runtimes are downloaded first, then it starts";
                var rtLog = Lab.R(System.IO.Path.Combine("play", k.Name + "-runtimes.log"));
                Toast("Downloading runtimes before Play…", Runtimes.ComponentsFor(Os.Cards.Main()), Txt2C, null);
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    string err; try { err = Runtimes.Ensure(k.Exe, rtLog); } catch (Exception ex) { err = ex.Message; }
                    win.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        runtimesFor = null;
                        if (err != null) Toast("Runtime download failed", err.Length > 90 ? err.Substring(0, 90) + "…" : err, BadC, () => ShowLabText("Runtimes log", () => U.Read(rtLog)));
                        if (err != null && Runtimes.Missing(k.Exe)) return;   // (without its upscaler alone the game still starts; downloaded and "missing" again: Get runtimes was pressed since, and StartPlay waits for that)
                        if (U.GameRunning()) { Toast("Runtimes downloaded", $"The game is running (a test, or one you started), so {k.Name} was not started. Press Play when it is closed.", WarnC, null); return; }
                        try { StartPlay(k, mode); SafeRefresh(); } catch (Exception ex) { Msg($"Could not start {k.Name}: {ex.Message}", "Play"); }
                    }));
                });
                return;
            }
            if ((Hustler.Lacks(k.Exe) ?? Os.Processes.Lacks(k.Exe)) is string lacks) { NotPlayed($"{k.Name} cannot start on this PC: {lacks}."); return; }
            if (ShadersFirst(k, mode)) { notPlayed = "shaders that are on this PC already are copied for it first, then it starts"; return; }
            Runner.ClearInputStubs();
            var mySave = Lab.MySave; SaveBackups.Recover(mySave);
            if (!Directory.Exists(mySave))
            {
                // (copied beside it and then given its name: a copy cut off, by a full disk or a closed Lab, is never taken for a save)
                var bench = Lab.BenchSave; var part = mySave + ".part";
                if (Directory.Exists(part)) Directory.Delete(part, true);
                Directory.CreateDirectory(part); if (Directory.Exists(bench)) U.CopyDir(bench, part);
                Directory.Move(part, mySave);
            }
            var eng = Engine.OfExe(k.Exe) ?? Engine.Victory;
            if (!eng.GameOk) { NotPlayed("This build is " + eng.Shown + ": " + eng.Missing + "."); return; }
            // (its settings, arguments and folder: GameStart.cs, the same for the shader warm-up)
            var start = GameStart.Of(k, StartFor.Play, mode); string save = start.SaveDir; SaveBackups.Recover(save); SaveKept(SaveBackups.Keep(save, "before playing " + U.PrettyFull(k.Name)));
            if (start.Write() is string noSave) { NotPlayed($"Your save could not be given to {k.Name}, which keeps saves in its own layout: {noSave}"); return; }
            var psi = start.Info(); string playCache = start.Cache, fill = start.Fill, shapeNote = start.ShapeNote;
            // The game's own log is kept (Results\Internal\play\<build>-<time>.log, the last 5 of each build; PlayRecord), with how it ended, so a
            // crash while playing can be explained afterwards. Agents read it with get_play_log.
            string logFile = null; System.IO.StreamWriter log = null; var started = DateTime.Now; var clock = Stopwatch.StartNew(); var gate = new object(); var passed = new List<string>();
            try
            {
                var dir = Lab.R("play"); Directory.CreateDirectory(dir);
                PlayRecord.Trim(dir, k.Name);   // (the newest sessions of each build are kept, with their records)
                logFile = System.IO.Path.Combine(dir, $"{k.Name}-{started:yyyyMMdd-HHmmss}.log"); log = new System.IO.StreamWriter(logFile, false, new UTF8Encoding(false)) { AutoFlush = true };
                log.WriteLine($"Play: {k.Name} ({mode}), started {started:s} by Test Lab {Report.Version}"); log.WriteLine("Program: " + psi.FileName + " " + psi.Arguments);
                passed = start.Passed();
                log.WriteLine("Settings: " + string.Join(" ", passed)); if (shapeNote != null) log.WriteLine(shapeNote); if (start.LeftOut.Count > 0) log.WriteLine("Left out, because this build refused it at an earlier start: " + string.Join(" ", start.LeftOut)); log.WriteLine();
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true; psi.CreateNoWindow = true;
            }
            catch { try { log?.Dispose(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } log = null; logFile = null; }   // (played without one: a full disk)
            psi.EnvironmentVariables["LTL_HOOK"] = "1";   // (the Lab hook, hook\SPEC.md: the overlay reads it; a build without it ignores this)
            var timerDll = Os.Processes.CardTimer();   // (the Lab's card timer: the overlay's card rows in any build, and what the card was doing when it crashed)
            if (timerDll != null) { psi.EnvironmentVariables["LTL_TIMER_LOG"] = Lab.R(System.IO.Path.Combine("play", k.Name + "-timer.log")); psi.EnvironmentVariables["LTL_GPU_CRASH"] = Lab.R(System.IO.Path.Combine("play", k.Name + "-gpu-crash.txt")); }
            Os.Cards.PreferFast(psi.FileName);
            string exe = start.Program, tree = k.Dir;
            // (how big the shader folders are before it makes any: read beside its start, not while it is played)
            var caches = System.Threading.Tasks.Task.Run(() => (Own: playCache == null ? -1 : PlayRecord.SizeOf(playCache), Driver: PlayRecord.DriverCache()));
            // (the start reads the game's lines itself; the lock is held over the start, so the timer's line comes before the game's own)
            var ansi = new Regex(@"\x1b\[[0-9;]*m"); long heard = 0; bool closed = false;
            Action<string> said = log == null ? null : new Action<string>(l => { lock (gate) { heard = Environment.TickCount64; if (closed) return; try { log.WriteLine(ansi.Replace(l, "")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } });
            try { lock (gate) { playProc = Os.Processes.StartPlay(psi, timerDll, said); if (timerDll != null) log?.WriteLine("Card timer: " + (Os.Processes.LoadQueued ? "put into the game" : "could not be put into the game")); } }
            catch (Exception ex) { Hustler.TakeBack(); try { log?.Dispose(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } NotPlayed($"{k.Name} could not be started: {ex.Message}"); return; }
            {
                var p = playProc; var name = k.Name;
                int told = 0;
                EventHandler over = null; over = (s2, e2) =>
                {
                    if (!ReferenceEquals(s2, p) || System.Threading.Interlocked.Exchange(ref told, 1) != 0) return;   // (the end of one that started itself anew can be said twice)
                    try
                    {
                        // (started itself anew: its end is told when the new one ends)
                        if (StartedAnew.Of(exe, p.Id, started) is { } next) { p = next; told = 0; Watch(); return; }
                        Hustler.TakeBack(); int secs = (int)clock.Elapsed.TotalSeconds; System.Threading.Thread.Sleep(300);
                        // (its last words may still be on their way, and they say most about a crash: until none came for 0.3 s, 3 s at the most)
                        for (long until = Environment.TickCount64 + 3000; Environment.TickCount64 < until; System.Threading.Thread.Sleep(50)) lock (gate) if (Environment.TickCount64 - heard >= 300) break;
                        int code = 0; try { code = p.ExitCode; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                        double cm, lim, free; string mem = Os.Pc.Memory(out cm, out lim, out free) ? $"{Os.Name} had {cm / 1024:0.0} of {lim / 1024:0.0} GB committed and {free / 1024:0.0} GB of RAM free" : "";
                        string why; lock (gate) why = logFile == null ? PlayRecord.Why(code) : PlayRecord.Why(code, logFile, 20);
                        // (its own words say it doesn't know something the Lab gave it: no crash, and it is started once more without that)
                        bool drew = logFile != null && PlayTimeline.Rows(PlayRecord.DirOf(logFile)).Any(r => r.Fps > 0);
                        var refused = logFile == null ? null : RefusedAtStart.In(code, secs, drew, Crash.Tail(logFile, 14), psi.Arguments, passed.Select(l => l.Split('=')[0]));
                        if (refused != null) why = $"{Crash.CalledOff}: it doesn't know {refused}";
                        string end = $"Ended after {secs / 60}:{secs % 60:00} with exit code {code} ({why}). " + mem + ".";
                        if (log != null) try { lock (gate) { log.WriteLine(); log.WriteLine(end); closed = true; log.Dispose(); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (the disk is full: the rest is done all the same)
                        Runner.Event($"play: {name} {char.ToLower(end[0]) + end.Substring(1)}{(logFile == null ? "" : " Log: " + logFile)}");
                        bool goes = RefusedAtStart.Remember(exe, refused) && !again; if (refused != null) Runner.Event($"play: {name}: {RefusedAtStart.Said(refused, goes)}");
                        if (logFile != null) PlayRecord.Save(name, logFile, passed, started, secs, code, end, exe, tree, playCache, caches.Result.Own, caches.Result.Driver, refused, goes);
                        var lf = logFile; win.Dispatcher.BeginInvoke(new Action(() => PlayClosed(name, started, secs, code, end, lf, refused, goes ? () => StartPlay(k, mode, true) : null)));
                        // (started once more: that start keeps the save when it is over)
                        var no = goes ? null : SaveBackups.KeepAfter(save, $"after {Dur(secs)} in {U.PrettyFull(name)}"); if (no != null) win.Dispatcher.BeginInvoke(new Action(() => SaveKept(no)));
                    }
                    catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                };
                // (.NET raises Exited once, also when nobody listens yet: whoever asked HasExited of a game that closed at once took it away, and its end
                //  was never told. So it is listened to before anything else looks at the game, and asked once more here)
                void Watch() { p.Exited += over; p.EnableRaisingEvents = true; if (p.HasExited) System.Threading.ThreadPool.QueueUserWorkItem(_ => over(p, EventArgs.Empty)); }
                Watch();
            }
            if (fill != null) { var gamePid = (uint)playProc.Id; System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { Os.Windows.FillScreen(gamePid, fill); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }); }   // (on the main screen, also where the desktop opened it on another)
            // A game the Lab starts while it is not the window in front (an agent's Play request, a shortcut's --play) opens
            // behind the window in front: Windows lets only the program in front put a new window there. Its first window
            // is brought to the front once. (A click on Play needs nothing: the Lab is in front then.)
            if (Os.Windows.FrontProcess() != (uint)Environment.ProcessId)
            {
                var game = playProc;
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        for (int i = 0; i < 240 && !game.HasExited; i++)
                        {
                            var w = Os.Windows.Largest((uint)game.Id);
                            if (w != IntPtr.Zero) { if (Os.Windows.FrontProcess() != (uint)game.Id) Os.Windows.GiveFocus(w); break; }
                            System.Threading.Thread.Sleep(500);
                        }
                    }
                    catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                });
            }
            if (StraightIn.On) StraightIn.Follow(playProc, exe, said);
            if (logFile != null) PlayTimeline.Start(playProc.Id, PlayRecord.DirOf(logFile), gone => { using var on = StartedAnew.Of(exe, gone, started); return on?.Id; });
            playBarsStay = Engine.OfExe(k.Exe) is { } drawn && string.IsNullOrEmpty(drawn.Ultrawide) && !string.IsNullOrEmpty(drawn.ShapeSize); playExe = exe; playBegun = started; playSaid = said;
            playAt = Environment.TickCount64; playName = k.Name; OverlayStart(playProc, null, playBarsStay);   // (Ui\Overlay.cs: hidden until its mode is on)
            if (!isPaused) { playMoved.AddRange(MoveAll(Lab.Queue, Lab.Paused)); playPaused = true; if (playMoved.Count > 0) try { File.WriteAllLines(PlayMovedFile, playMoved); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }   // (only once it runs: a failed start leaves the queue as it was)
            if (Lab.Get("MinPlay", "0") == "1") win.WindowState = WindowState.Minimized;
            Runner.PlayStarted(playProc.Id, k.Name);   // (tests queued from now on wait until it is closed; it is never closed for them)
        }
    }
}
