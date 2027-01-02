// The test runner: a background worker inside the window. It takes the tests in Results\Internal\queue
// one at a time, each down one straight path: get the build, build it, read how its launcher starts
// the game, start the game from the benchmark save, find the benchmark's spot (the deck), time 30 s
// (the helper runs PresentMon), write the results. Nothing here has administrator rights.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ltl
{
    class StopRunner : Exception { }
    class SkipTest : StopRunner { }   // (this test only: every step puts its own things away as when the runner stops)
    class NeedAdmin : Exception { }

    public static partial class Runner
    {
        // What the window shows.
        public static volatile string Current, CurrentBuild = "", CurrentMode = "X", CurrentWhy = "";
        public static volatile bool NeedsAdmin;   // Windows' prompt was declined: tests wait until "Start tests"
        static volatile bool stop; static Thread thread; static long skipAsked;
        static readonly List<KeyValuePair<int, long>> tools = new List<KeyValuePair<int, long>>();   // (process id, its start time: a reused id is never killed)
        static volatile RunLifetime lifetime;
        static string ToolJournal => lifetime?.Tools ?? Lab.R("runner-tools.txt");
        static void AddTool(int pid)
        {
            lock (tools)
            {
                var ticks = Os.Processes.StartTicks(pid);
                if (ticks == 0) return;
                tools.Add(new KeyValuePair<int, long>(pid, ticks));
                try { File.AppendAllText(ToolJournal, $"{pid} {ticks}" + Environment.NewLine); }
                catch (Exception e) { Diagnostics.Log("record tool ownership", e); }
            }
        }

        static bool StopTool(int pid)
        {
            lock (tools)
            {
                var ticks = tools.LastOrDefault(t => t.Key == pid).Value;
                if (ticks == 0) return true;
                try
                {
                    using (var p = Process.GetProcessById(pid))
                    {
                        // Hold the handle while checking identity and stopping the process.
                        if (p.Handle != IntPtr.Zero && Os.Processes.StartTicks(pid) == ticks) p.Kill();
                    }
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                catch (Exception e) { Diagnostics.Log("stop tool " + pid, e); return false; }
                return true;
            }
        }

        static void RecoverTools()
        {
            lock (tools)
            {
                foreach (var line in U.Lines(ToolJournal))
                {
                    var fields = line.Split(' ');
                    if (fields.Length == 2 && int.TryParse(fields[0], out int pid) && long.TryParse(fields[1], out long ticks)
                        && ticks != 0 && Os.Processes.StartTicks(pid) == ticks)
                        tools.Add(new KeyValuePair<int, long>(pid, ticks));
                }
                StopChildren();
            }
        }
        static string StubList => lifetime?.Files ?? Lab.R("input-stubs-placed.txt");

        public static bool Running => thread != null && thread.IsAlive;
        // One runner for each Lab folder, the window's or `ltl run`'s: a second one would take the first one's game for a left-over, close it
        // and run its test again. Held while the runner's thread lives. False: another program runs the tests here (tried again at the window's next look).
        static bool toldOther;
        public static bool Start()
        {
            if (Running) return true;
            FileStream one;
            try { Directory.CreateDirectory(Lab.Results); one = new FileStream(Lab.R("runner.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { if (!toldOther) Event("another Test Lab program is already running this folder's tests: this one waits until it is done"); toldOther = true; return false; }
            toldOther = false; stop = false;
            try { Os.OwnGames.Keep(Lab.R("runner-games.txt")); } catch { one.Dispose(); throw; }   // (games of an earlier window's run that still run are the runner's)
            thread = new Thread(() => { try { Loop(); } catch (StopRunner) { } catch (Exception e) { Err("runner: " + e); Event("the test runner stopped on an error and starts again: " + e.Message); BugReport.FromLabError(e.ToString()); } finally { Current = null; one.Dispose(); } }) { IsBackground = true, Name = "runner", CurrentCulture = System.Globalization.CultureInfo.InvariantCulture };   // (numbers and times as the Lab reads them back, whatever Windows' language: "3.4 GB", "14:05", not "3,4 GB", "14.05")
            thread.Start();
            if (scanTimer == null) scanTimer = new Timer(_ => { if (stop) return; ScanQueue(); BuildRules.Settle(Idle, Event); }, null, 3000, 3000);
            BuildRules.Refresh(Event);
            new Thread(() => { try { Packs.Refresh(Event); } catch (Exception e) { Event("build packs: not checked for a newer copy: " + e.Message); } }) { IsBackground = true, Name = "packs" }.Start();   // (the packs agreed to: GitHub's newer copy)
            return true;
        }
        // Nothing runs, waits to run or is being played.
        static bool Idle() => Current == null && !File.Exists(Lab.R("current-run.txt")) && Lab.QueueFiles(Lab.Queue).Length == 0 && GameHold() == null;
        static string CutNote => Lab.R("cut-off.txt");
        public static void Stop() { stop = true; var going = Current; if (going != null) { RunRecovery.Closed(CutNote, going); U.KillGame(); } try { File.Delete(Lab.R("runner-waiting.txt")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }

        // ---- the person's game comes first ----
        // While a game started with the window's Play runs (its process id and start time), or any game the Test Lab did
        // not start itself (U.ForeignGame: one started by hand, or the game a Play launcher started), no test starts: the
        // runner waits, and never closes that game (U.KillGame closes only the runner's own). One event line when tests
        // start to wait and one when they go on; runner-waiting.txt says why while they wait (lab_status shows it).
        static volatile int playPid; static long playTicks; static volatile string playName = "";
        public static void PlayStarted(int pid, string name)
        {
            Interlocked.Exchange(ref playTicks, Os.Processes.StartTicks(pid)); playName = name; playPid = pid;
            try { U.Write(Lab.R("play-open.txt"), $"{name}\r\n{pid}\r\n{DateTime.Now:s}\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
        public static int PlayPid => playPid;
        public static void PlayEnded() { playPid = 0; try { File.Delete(Lab.R("play-open.txt")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        // Why no test may start now, or null.
        public static string GameHold()
        {
            if (Cleaning) return CleaningFor + " is running";
            int pp = playPid; long t = Interlocked.Read(ref playTicks);
            if (pp != 0 && (t == 0 ? Os.Processes.Alive(pp) : Os.Processes.StartTicks(pp) == t)) return $"{playName} is being played (started with Play)";
            // (a desktop shortcut's Play, from the moment the Test Lab was started with it until the game starts)
            var a = PlayAsked; if (a != null || File.Exists(Lab.R("play-request.txt"))) return $"{a ?? "a build"} is about to be played (a desktop shortcut)";
            var w = Warming; if (w != null) return $"{w}'s shaders are being warmed up (Warm up in Play)";
            var g = Fetching; if (g != null) return $"{g}'s runtimes are being downloaded (Get runtimes in Play)";
            var f = U.ForeignGame(); return f == null ? null : $"a game the Test Lab did not start is running ({f})";
        }
        // The build whose shaders Play's Warm up is making now, or null: no test starts while it runs (it uses every core).
        public static volatile string Warming, PlayAsked, Fetching;   // (Fetching: the build whose runtimes Get runtimes is copying into its folder)
        static string held;
        // why: what holds the tests, or null when nothing does (quiet: no "go on" line, as when the queue is empty).
        internal const string UntilClosed = ". They start when it is closed; the Test Lab never closes it", UntilAway = " (they run while you're away)";
        static void Hold(string why, bool quiet = false)
        {
            if (why == held) return;
            var was = held; held = why;
            if (why != null)
            {
                try { U.Write(Lab.R("runner-waiting.txt"), why); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (was == null || was.EndsWith(UntilAway) && why.EndsWith(UntilAway)) Event($"queued tests wait: {why}" + (why.EndsWith(UntilAway) ? "" : UntilClosed));
            }
            else
            {
                try { File.Delete(Lab.R("runner-waiting.txt")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (was != null && !quiet) Event(was.EndsWith(UntilAway) ? "queued tests go on: nobody is at the PC" : "queued tests go on: the game is closed");
            }
        }
        // Before the runner starts a game (or a program that starts one): it waits while the person's game runs, or until the test is skipped.
        static void WaitForThePlayer(Run r, double pct)
        {
            bool waited = false;
            for (string why; (why = GameHold()) != null; waited = true) { Hold(why); r.Progress($"Waiting: {why}; this test starts when it is closed", pct); if (r.Skipped) break; Sleep(2000); }
            if (waited) Hold(null, r.Skipped);
            if (r.Skipped) throw new SkipTest();
        }

        // ---- queue files are checked when they come in (QueueCheck.cs) ----
        // Every 3 s while the runner is on, each new or changed file in queue\ (2 s after its last change, so a file
        // being written is left alone) is checked; the runner checks a file again when it takes it. A refused file
        // goes to queue-refused\ with an event line and "not run: queue file refused: ..." as its status.
        internal static readonly object admitLock = new object();
        internal static volatile bool Cleaning; internal static volatile string CleaningFor = "Clean up space";   // (or "the update": while it puts its files in place)

        // Reserve the runner between queue claims. The current file covers the short
        // interval between moving a queue item and publishing Current.
        internal static bool BeginCleanup(string what = "Clean up space")
        {
            if (!Monitor.TryEnter(admitLock)) return false;
            try
            {
                if (Cleaning || Current != null || Warming != null || File.Exists(Lab.R("current-run.txt"))) return false;
                CleaningFor = what; Cleaning = true;
                return true;
            }
            finally { Monitor.Exit(admitLock); }
        }
        static readonly Dictionary<string, DateTime> admitted = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static Timer scanTimer;
        static void ScanQueue()
        {
            if (!Monitor.TryEnter(admitLock)) return;
            try
            {
                if (!Directory.Exists(Lab.Queue)) return;
                foreach (var f in Lab.QueueFiles(Lab.Queue))   // (*.txt only: <name>.tmp is a file still being written)
                {
                    DateTime w; try { w = File.GetLastWriteTimeUtc(f); } catch { continue; }
                    if (JustWritten(w) || (admitted.TryGetValue(f, out var was) && was == w)) continue;
                    var lines = ReadQueue(f); if (lines == null) continue;   // (not readable right now: the next scan tries again)
                    Admit(f, lines);
                }
            }
            catch (Exception e) { Err("queue check: " + e.Message); }
            finally { Monitor.Exit(admitLock); }
        }
        // A queue file's lines, trimmed, without blank ones; null when the file cannot be read right now (held by its
        // writer, access denied, gone): that is "try later", never "the file is empty" (U.Read would give "").
        static List<string> ReadQueue(string file)
        {
            string t;
            try { using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(fs, true)) t = r.ReadToEnd(); }
            catch { return null; }
            return t.TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l != "").ToList();
        }
        // Queue files the runner passes over for a while, so one stuck file does not hold the queue or spin the runner
        // (path -> until when): refused but not movable (a minute each time), or not readable. They are tried again after it.
        static readonly Dictionary<string, double> passOver = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        // A file that cannot be read is passed over at once (its place in the order is not worth a stalled queue), for longer
        // each time it is still unreadable: 1 min, then 10 min, then 1 h (path -> failed reads so far; cleared once it is read).
        static readonly Dictionary<string, int> unreadTimes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly int[] unreadWait = { 60, 600, 3600 };
        static readonly HashSet<string> told = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // (each stuck file's error is written once)
        static bool PassedOver(string f) { lock (passOver) { if (!passOver.TryGetValue(f, out var until)) return false; if (Clock < until) return true; passOver.Remove(f); return false; } }
        static void PassOver(string f, string why, int seconds = 60, string again = "it is tried again every minute")
        {
            bool first;
            lock (passOver) { if (passOver.Count > 500) passOver.Clear(); passOver[f] = Clock + seconds; if (told.Count > 500) told.Clear(); first = told.Add(f); }
            if (first) { Err($"queue file {Path.GetFileName(f)} {why}"); Event($"queue file {Path.GetFileName(f)} {why}: the queue goes on without it, and {again}"); }
        }
        // Changed less than 2 s ago, so maybe still being written. A time in the future (a zip made on a machine in
        // another time zone, a copy from a machine whose clock is ahead, the clock set back) counts as old: waiting
        // for it would hold the whole queue, without a word, for hours.
        static bool JustWritten(DateTime lastWriteUtc) { var age = (DateTime.UtcNow - lastWriteUtc).TotalSeconds; return age >= 0 && age < 2; }
        // True: the file may run (its notes, once, as event lines). False: refused and moved aside.
        static bool Admit(string file, List<string> lines)
        {
            DateTime w = DateTime.MinValue; try { w = File.GetLastWriteTimeUtc(file); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            // (only the file's own check is kept for an unchanged file: whether its name is free is looked at every time,
            // since a run of the same name can finish between the scan and the runner taking the file)
            bool known = admitted.TryGetValue(file, out var was) && was == w;
            List<string> notes = null; var bad = known ? new List<string>() : QueueCheck.Problems(lines, out notes);
            var label = lines.Count > 0 ? lines[0] : Path.GetFileNameWithoutExtension(file);
            // A name a finished run has: running it again would write over that run's results (a redo or a retry is meant to).
            bool taken = Data.LabelTaken(label) && !lines.Any(l => l.StartsWith("REDO=") || l.StartsWith("RETRY="));
            if (taken) bad.Add($"the name {label} was used by a finished run: pick another (its results would be written over)");
            if (bad.Count == 0)
            {
                if (known) return true;
                admitted[file] = w; if (admitted.Count > 500) admitted.Clear();
                foreach (var n in notes) Event($"{label}: {n}");
                return true;
            }
            admitted.Remove(file);
            var dir = Lab.R("queue-refused"); Directory.CreateDirectory(dir);
            var to = Data.FreePath(dir, Path.GetFileName(file));
            try { File.Move(file, to); } catch (Exception e) { PassOver(file, $"was refused ({string.Join("; ", bad)}) but could not be moved to queue-refused: {e.Message}"); return false; }
            lock (passOver) told.Remove(file);
            var why = string.Join("; ", bad);
            Event($"refused: {label} (queue file {Path.GetFileName(file)}, now in queue-refused): {why}");
            // (the status says so only when the name has no run of its own: a run going on or an earlier one keeps its status,
            //  so wait_for_runs on it is not ended early; the event above says what was refused)
            if (!taken && !Regex.IsMatch(label, "[\\\\/:*?\"<>|=]"))
            {
                try
                {
                    var st = Lab.R(label + "-status.txt");
                    if (label != Current && (!File.Exists(st) || U.Read(st).StartsWith("not run: queue file refused"))) U.Write(st, "not run: queue file refused: " + why);
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            return false;
        }
        public static void AllowAdmin() { NeedsAdmin = false; }
        public static void Skip() { Interlocked.Increment(ref skipAsked); U.KillGame(); }

        static void Err(string s) => U.Log(Lab.R("runner-errors.txt"), DateTime.Now.ToString("s") + " " + s);
        public static void Event(string text) => U.Log(Lab.R("runner-events.txt"), $"[{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", U.Inv)}] {text}");
        // A run's last line in the events: "done: label (how it ended, mm:ss in all)".
        // (a timed run's result is itself "done (how, mm:ss in all)": its inside is what the line says. The whole of it went in
        //  from 2.x until 22 Dec 2026, "done: label (done (...))", and the Events window read every such run as failed.)
        public static string DoneLine(string label, string result)
        {
            var m = Regex.Match(result ?? "", @"^done \((.*)\)$");
            return "done: " + label + " (" + (m.Success ? m.Groups[1].Value : result) + ")";
        }
        // 02:22; a run of over an hour in minutes too, 75:12 (it was told as 15:12).
        internal static string Minutes(TimeSpan t) => $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";
        static double awakeAt;
        // (asked in every wait of the runner. While it works on a test the PC does not go to sleep: shaders and builds are made for hours with nobody there)
        static void Check()
        {
            if (stop) throw new StopRunner();
            if (Current != null && Thread.CurrentThread == thread && Clock - awakeAt > 30) { awakeAt = Clock; try { Os.Windows.KeepAwake(false); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            if (ForAway && Thread.CurrentThread == thread && (Away.LastTouch() != touchedAt || TurnedOff())) throw new PersonBack();
        }
        // (the settings file is read every 3 s only: this is asked many times a second while a test is timed)
        static long askedOff; static bool TurnedOff() { if (Environment.TickCount64 - askedOff < 3000) return false; askedOff = Environment.TickCount64; return !Away.On; }
        // A test that runs only while the person is away (Away.cs), until its game is over; touchedAt: when the PC was last used before it began.
        internal static volatile bool ForAway; static uint touchedAt;
        // Seconds on a clock that only goes forward: whatever is waited for or measured here is told by it, never by the PC's time of
        // day (set back or forward by an hour twice a year, or to the right time by the internet: a wait of a second then lasted an hour).
        internal static double Clock => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        static void Sleep(int ms) { double end = Clock + ms / 1000.0, left; while ((left = end - Clock) > 0) { Check(); Thread.Sleep((int)Math.Min(200, Math.Max(1, left * 1000))); } }
        static void StopChildren()
        {
            // Only a game this runner started is closed: one started with Play (no test going on) is the person's and is left alone.
            if (Current != null) U.KillGame();
            lock (tools)
            {
                tools.RemoveAll(t => Os.Processes.StartTicks(t.Key) != t.Value || StopTool(t.Key));
                try
                {
                    if (tools.Count == 0) File.Delete(ToolJournal);
                    else RunExport.WriteIndex(ToolJournal, string.Join(Environment.NewLine, tools.Select(t => $"{t.Key} {t.Value}")) + Environment.NewLine);
                }
                catch (Exception e) { Diagnostics.Log("update tool journal", e); }
            }
        }
        // The stand-in files put beside a game for its run are taken away again (a file the closing game
        // still holds is tried for a few seconds, and stays on the list if it could not be removed).
        static void RemoveInputStubs()
        {
            Hustler.TakeBack();
            var journal = StubList;
            var left = U.Lines(journal).Where(f => f != "").Distinct().ToList();
            for (int i = 0; i < 16 && left.Count > 0; i++)
            {
                left = left.Where(record =>
                {
                    try
                    {
                        if (!StagedFile.Remove(record)) Err("Kept an unverified or changed file: " + record);
                        return false;
                    }
                    catch (Exception e) { if (i == 15) Err("Could not remove staged file: " + e.Message); return true; }
                }).ToList();
                if (left.Count > 0) Thread.Sleep(250);
            }
            try { if (left.Count > 0) File.WriteAllLines(journal, left); else File.Delete(journal); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }

        static void CleanRun(RunLifetime run)
        {
            string label = run?.Label;
            if (label != null && Os.Helper.Running())
            {
                try { Os.Helper.Request("cancel_capture", new[] { label }, 2500); }
                catch (Exception ex) { Diagnostics.Log("stop captures", ex, label); }
            }
            StopChildren();
            if (run != null)
            {
                if (Current == null) U.KillGame();
                if (SpinWait.SpinUntil(() => !Os.OwnGames.Pids().Any(Os.Processes.Alive), 2000))
                    File.Delete(run.Games);
            }
            RemoveInputStubs();
        }

        static void RecoverLifetimes()
        {
            if (!Directory.Exists(RunLifetime.Root)) return;
            try { CleanupPlan.CheckPath(RunLifetime.Root); } catch (IOException e) { Diagnostics.Log("recover runs", e); return; }
            foreach (var dir in Directory.GetDirectories(RunLifetime.Root))
            {
                try
                {
                    CleanupPlan.CheckPath(dir);
                    var run = RunLifetime.Open(Path.GetFileName(dir));
                    lifetime = run;
                    Os.OwnGames.Keep(run.Games);
                    RecoverTools();
                    CleanRun(run);
                    run.Retire();
                }
                catch (Exception ex) { Diagnostics.Log("recover run resources", ex, Path.GetFileName(dir)); }
                finally { lifetime = null; }
            }
            Os.OwnGames.Keep(Lab.R("runner-games.txt"));
        }

        // Play: the player's own controller. Any stand-in left beside this exe goes first.
        public static void ClearInputStubs() { if (lifetime == null) RemoveInputStubs(); }

        class Run
        {
            public (string Args, List<string> Settings) Given = ("", new List<string>());   // (what the game was started with: RefusedAtStart.cs)
            public string Label, Status, Tree; public List<string> Lines; public DateTime Start = DateTime.Now, Queued = DateTime.UtcNow;   // (Queued: when its queue file was written)
            public CompileProgress.View Shaders;   // (Shaders: what its preparation made, as last seen; null: it had none)
            readonly double begun = Clock; public TimeSpan Took => TimeSpan.FromSeconds(Clock - begun);
            readonly long skips = Interlocked.Read(ref skipAsked); public bool Skipped => Interlocked.Read(ref skipAsked) != skips;   // (Skip pressed since the test was taken)
            public bool Has(string l) => Lines.Contains(l);
            public string Key(string k) => U.Key(Lines, k);
            public void Progress(string phase, double pct)
            {
                int p = (int)Math.Max(0, Math.Min(100, pct));
                try { U.Write(Status, $"{phase} ({p}%, {Minutes(Took)})"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                Check();
            }
            // (a test that never started is written to the events too, so nothing waits for a "done" that will not come)
            // (said: how the events tell it, when not as the status does)
            public void Done(string s, string said = null) { try { U.Write(Status, s); } catch (Exception e) { Diagnostics.Log("write status", e, Label); } if (s != null && s.StartsWith("not run")) { try { Event($"done: {Label} ({said ?? s})"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } }
        }

        // current-run.txt removed (read-only too); false when it is still there.
        static bool DropCur(string cur)
        {
            try { if (File.Exists(cur)) { File.SetAttributes(cur, FileAttributes.Normal); File.Delete(cur); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return !File.Exists(cur);
        }

        // The test taken last whose game is over (it ran, or could not be started). Its queue claim is only waiting to be
        // given back: whatever goes wrong after this, its game is not played again. Null while a test is going on.
        static volatile string over;

        // A finished game: its report is written and the queue claim (cur) given back. The claim goes once the run is safe in
        // its pending file. When even that file cannot be written the claim goes too, and the report is written straight away
        // or the run is lost with a line that says why: until 3.0.0 the claim stayed, the runner stopped on the error, was
        // started again by the window, and played the same game again without end.
        internal static void Finish(RunFacts facts, string cur, Action<string> status, Action writing = null)
        {
            bool kept = true;
            try { RunRecovery.Save(facts); }
            catch (Exception e) { kept = false; Diagnostics.Log("keep the finished run", e, facts.Label); BugReport.FromLabError(e.ToString()); }
            // (not removable and not kept: the report is written first, or the result would be lost with the claim still there)
            bool gone = DropCur(cur); if (!gone && kept) throw new IOException("Cannot release completed run " + facts.Label);
            try
            {
                writing?.Invoke();
                RunRecovery.Publish(facts);
                Event(DoneLine(facts.Label, facts.Result));
            }
            catch (StopRunner) { throw; }
            catch (Exception e)
            {
                Diagnostics.Log("publish report", e, facts.Label);
                status((kept ? "Report pending after an error: " : "not saved: its result could not be written: ") + e.Message);
                Event($"done: {facts.Label} (failed: " + (kept ? "its report is tried again every 5 minutes: " : "its result could not be written: ") + e.Message + ")");
                BugReport.FromLabError(e.ToString());
            }
            if (!Trial.Is(facts.Lines)) BugReport.FromRun(facts);
            if (!gone && !DropCur(cur)) throw new IOException("Cannot release completed run " + facts.Label);
        }

        // A finished run whose report could not be written (its folder open in another program, a full disk) is tried again between
        // tests, not only when the Lab starts: whoever waits for the run waited for that. Never while a game is played or room is made.
        static double retryAt;
        static void RetryReports()
        {
            if (Clock < retryAt) return; retryAt = Clock + 300;
            if (!Directory.EnumerateFiles(Lab.Results, "*-pending-export.json").Any() || GameHold() != null) return;
            lock (admitLock) if (!Cleaning) RunRecovery.Retry();
        }

        static void Loop()
        {
            Directory.CreateDirectory(Lab.Export); Directory.CreateDirectory(Lab.Queue);
            RecoverTools();
            RecoverLifetimes();
            RunExport.RecoverPending(Lab.Export);
            var sum = Lab.R("summary.csv");
            if (!File.Exists(sum)) U.Write(sum, "label,when,world_rows,fps,ms_per_frame,frame_ms_max,gpu_ms,cpu_prepare_ms,copyback_ms,dropped,tables_refused,result\r\n");
            var cur = Lab.R("current-run.txt");
            if (File.Exists(cur))
            {
                U.KillGame(); // OwnGames restores only matching process IDs and creation times.
                var label = File.ReadLines(cur).FirstOrDefault();
                if ((label != null && label == over || RunRecovery.Completed(label, sum, U.Lines(cur)) || !IsWarmUp(label) && RunRecovery.QueuedAgain(label, Lab.Queue, Lab.Paused)) && !DropCur(cur)) throw new IOException("Cannot release completed run " + label);
            }
            RemoveInputStubs();
            PutBack(Lab.Builds);
            RunRecovery.Retry(); retryAt = Clock + 300;
            try { var cut = U.First(cur); int n = RunRecovery.HoldWarmUp(cur, Lab.Queue, Lab.Paused); if (n > 0) Event($"{cut}: this shader warm-up was cut off when the Test Lab closed. It does not start by itself: {RunRecovery.Resume}. {n} waiting."); } catch (Exception e) { Diagnostics.Log("hold a warm-up", e); throw; }
            // A run cut off (the window closed in the middle) goes back in the queue.
            held = null; try { File.Delete(Lab.R("runner-waiting.txt")); if (playPid == 0) File.Delete(Lab.R("play-open.txt")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (an earlier window's)
            try { File.Delete(Lab.R("person-here.txt")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (File.Exists(cur))
                try
                {
                    var again = U.First(cur); bool wait = RunRecovery.CutOff(CutNote, again) > 1; var to = wait ? Lab.Paused : QueuePause.FolderFor(again); Directory.CreateDirectory(to);
                    File.Move(cur, Data.FreePath(to, $"0-again-{DateTime.Now:HHmmss}.txt"));
                    if (!wait) Event($"{again}: run again from the start: the Test Lab was closed or stopped before this test had finished");
                    else
                    {
                        File.Delete(CutNote); try { U.Write(Lab.R(again + "-status.txt"), RunRecovery.CutTwice); } catch (Exception e) { Diagnostics.Log("write status", e, again); }
                        Event($"{again}: cut off for the second time in a row without the Test Lab being closed (did the PC freeze or go off?). It does not start by itself again: {RunRecovery.Resume}. The other tests go on.");
                    }
                }
                catch (Exception e) { Diagnostics.Log("recover interrupted run", e); throw; }
            while (true)
            {
                Check(); RetryReports();
                bool alone = PcTurns.Look().Now.Any(t => t.Holds);   // (somebody has the PC for themselves: the tests agents queued wait, the person's go on)
                bool on = Away.On; string here = on ? Away.Here() : null; Away.Tell(on, here); bool kept = false;
                bool Kept(string f) { bool k = here != null && Away.Waits(ReadQueue(f)); kept |= k; return k; }
                var item = NeedsAdmin ? null : Lab.QueueFiles(Lab.Queue).Where(f => !PassedOver(f) && !(alone && ReadQueue(f)?.Contains("FROM=agent") == true)).OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).FirstOrDefault(f => !Kept(f));
                if (item == null || !(Lab.GameOk(Lab.GameDir) || Lab.Ps5Ok(Lab.Ps5Dir))) { Hold(item == null && kept ? here + UntilAway : null, true); Sleep(1000); continue; }
                // (the person is playing: nothing starts, nothing of theirs is closed)
                var hold = GameHold(); if (hold != null) { Hold(hold); Sleep(2000); continue; }
                Hold(null);
                // (a file written straight into queue\ by hand may still be being written: it is taken 2 s after its last change)
                try { if (JustWritten(File.GetLastWriteTimeUtc(item))) { Sleep(1000); continue; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                List<string> lines; bool wait = false;
                lock (admitLock)
                {
                    if (Cleaning) continue;
                    lines = ReadQueue(item);
                    if (lines == null && !File.Exists(item)) { }   // (taken away in the meantime: nothing to wait for)
                    else if (lines == null)
                    {
                        // (not readable right now: passed over at once, so the tests behind it go on; tried again after 1 min, 10 min, then every hour)
                        int n; lock (passOver) { unreadTimes.TryGetValue(item, out n); if (unreadTimes.Count > 500) unreadTimes.Clear(); unreadTimes[item] = n + 1; }
                        PassOver(item, "could not be read (held open by another program, or access denied)", unreadWait[Math.Min(n, unreadWait.Length - 1)], "it is tried again after 1 min, 10 min, then every hour");
                    }
                    else
                    {
                        lock (passOver) unreadTimes.Remove(item);
                        // (a refused file that could not be moved: a pause, and it is passed over for a while)
                        bool admitted; try { admitted = Admit(item, lines); } catch (Exception e) { Err("queue file " + Path.GetFileName(item) + " could not be checked: " + e.Message); admitted = false; PassOver(item, "could not be checked (" + e.Message + ")", unreadWait[1], "it is tried again in 10 min"); }   // (one bad file never ends the runner)
                        if (!admitted) { wait = File.Exists(item); lines = null; }
                        else
                        {
                            // Taken by one rename (queue\<file> -> current-run.txt): the file is either still queued or taken, never
                            // both, so a file that cannot be taken out never leaves a copy behind that would run it twice after a restart.
                            try
                            {
                                if (!DropCur(cur)) throw new IOException("current-run.txt (a stale copy) could not be removed");
                                File.Move(item, cur);
                                try { File.SetAttributes(cur, FileAttributes.Normal); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (read-only: it must not stay behind after its run)
                                lock (passOver) told.Remove(item);
                            }
                            catch (Exception e)
                            {
                                lines = null;
                                if (File.Exists(item)) { if (File.Exists(cur)) DropCur(cur); PassOver(item, $"could not be taken out of the queue ({e.Message})"); }
                            }
                        }
                    }
                }
                if (lines == null) { if (wait) Sleep(2000); continue; }
                if (lines.Count == 0) { DropCur(cur); continue; }
                var r = new Run { Label = lines[0], Lines = lines }; r.Status = Lab.R(r.Label + "-status.txt"); try { r.Queued = File.GetLastWriteTimeUtc(cur); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                CurrentBuild = U.BuildName(r.Key("REPO") ?? "") ?? ""; CurrentMode = (r.Key("ARGS") ?? "").Contains("series-s") ? "S" : "X"; CurrentWhy = r.Key("WHY") ?? ""; touchedAt = Away.LastTouch(); ForAway = Away.Waits(lines); Current = r.Label;
                RunFacts facts = null; RunLifetime run = null; over = null;
                try
                {
                    lifetime = run = RunLifetime.Open(r.Label);
                    run.Advance(RunLifetime.Phase.Prepare);
                    Os.OwnGames.Keep(run.Games);
                    if (r.Lines.LastOrDefault(l => l.StartsWith("RETRY=") || l.StartsWith("REDO=")) == "RETRY=1") FirstTry.Keep(r.Label);   // (the newest reason stands last, RunAgain.Of: a third go for another reason must not put the second over the crash that was kept)
                    facts = OneTest(r);
                }
                catch (SkipTest) { r.Done("not run: skipped before its game started", "skipped before its game started"); }
                catch (PersonBack)
                {
                    // (its game is closed and its things put away in CleanRun; back in line under its own file's name, so before what waited behind it)
                    ForAway = false; var to = Away.On ? QueuePause.FolderFor(r.Label) : Lab.Paused; Directory.CreateDirectory(to); File.Move(cur, Data.FreePath(to, Path.GetFileName(item)));
                    r.Done("waiting: stopped because somebody came back to the PC; it runs again from its start"); Event($"{r.Label}: stopped, somebody came back to the PC. It does not count and runs again from its start when they are away");
                }
                catch (StopRunner) { throw; }   // the run stays in current-run.txt: queued again next time
                catch (NeedAdmin)
                {
                    // (back in the queue under its own name; if the file cannot be moved, its lines are queued again instead)
                    try { File.Move(cur, Data.FreePath(Lab.Queue, Path.GetFileName(item))); } catch { try { Data.Enqueue(Path.GetFileName(item), lines); } catch (Exception e) { Err($"{r.Label} could not be queued again: {e.Message}"); } }
                    r.Done($"waiting: {Os.Helper.Problem ?? "fps timing needs Windows' permission"} (press Start tests)"); NeedsAdmin = true;
                }
                catch (Exception e) { Err($"{r.Label}: {e}"); r.Done("not run: " + e.Message); }
                finally
                {
                    ForAway = false;
                    try { CleanRun(run); }
                    catch (Exception ex) { Diagnostics.Log("clean benchmark resources", ex, r.Label); }
                    finally { lifetime = null; }
                }
                over = r.Label; try { File.Delete(CutNote); } catch (Exception e) { Diagnostics.Log("note the end", e, r.Label); }
                if (facts == null && !DropCur(cur)) throw new IOException("Cannot release current-run.txt");
                if (facts != null)
                {
                    try { run.Advance(RunLifetime.Phase.Publish); } catch (Exception e) { Diagnostics.Log("run journal", e, r.Label); }
                    Finish(facts, cur, s => r.Done(s), () => { if (!stop) r.Progress("Writing the results", 99); });
                }
                try { run?.Retire(); } catch (Exception e) { Diagnostics.Log("run journal", e, r.Label); }
                Current = null;
            }
        }
    }
}
