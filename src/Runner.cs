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
    class NeedAdmin : Exception { }

    public static partial class Runner
    {
        // What the window shows.
        public static volatile string Current, CurrentBuild = "", CurrentMode = "X", CurrentWhy = "";
        public static volatile bool NeedsAdmin;   // Windows' prompt was declined: tests wait until "Start tests"
        static volatile bool stop; static Thread thread; static long skipAsked;
        static readonly List<int> tools = new List<int>();
        static string StubList => Lab.R("input-stubs-placed.txt");

        public static bool Running => thread != null && thread.IsAlive;
        public static void Start()
        {
            if (Running) return;
            stop = false;
            thread = new Thread(() => { try { Loop(); } catch (StopRunner) { } catch (Exception e) { Err("runner: " + e); } finally { Current = null; } }) { IsBackground = true, Name = "runner" };
            thread.Start();
            if (scanTimer == null) scanTimer = new Timer(_ => { if (!stop) ScanQueue(); }, null, 3000, 3000);
        }
        public static void Stop() { stop = true; StopChildren(); }

        // ---- queue files are checked when they come in (QueueCheck.cs) ----
        // Every 3 s while the runner is on, each new or changed file in queue\ (2 s after its last change, so a file
        // being written is left alone) is checked; the runner checks a file again when it takes it. A refused file
        // goes to queue-refused\ with an event line and "not run: queue file refused: ..." as its status.
        static readonly object admitLock = new object();
        static readonly Dictionary<string, DateTime> admitted = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static Timer scanTimer;
        static void ScanQueue()
        {
            if (!Monitor.TryEnter(admitLock)) return;
            try
            {
                if (!Directory.Exists(Lab.Queue)) return;
                foreach (var f in Directory.GetFiles(Lab.Queue, "*.txt"))
                {
                    DateTime w; try { w = File.GetLastWriteTimeUtc(f); } catch { continue; }
                    if (JustWritten(w) || (admitted.TryGetValue(f, out var was) && was == w)) continue;
                    List<string> lines; try { lines = U.Lines(f).Select(l => l.Trim()).Where(l => l != "").ToList(); } catch { continue; }
                    Admit(f, lines);
                }
            }
            catch (Exception e) { Err("queue check: " + e.Message); }
            finally { Monitor.Exit(admitLock); }
        }
        // Changed less than 2 s ago, so maybe still being written. A time in the future (a zip made on a machine in
        // another time zone, a copy from a machine whose clock is ahead, the clock set back) counts as old: waiting
        // for it would hold the whole queue, without a word, for hours.
        static bool JustWritten(DateTime lastWriteUtc) { var age = (DateTime.UtcNow - lastWriteUtc).TotalSeconds; return age >= 0 && age < 2; }
        // True: the file may run (its notes, once, as event lines). False: refused and moved aside.
        static bool Admit(string file, List<string> lines)
        {
            DateTime w = DateTime.MinValue; try { w = File.GetLastWriteTimeUtc(file); } catch { }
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
            var to = Path.Combine(dir, Path.GetFileName(file)); if (File.Exists(to)) to = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(file)}-{DateTime.Now:yyyyMMddHHmmss}.txt");
            try { File.Move(file, to); } catch (Exception e) { Err($"queue file {Path.GetFileName(file)} refused but not moved: {e.Message}"); return false; }
            var why = string.Join("; ", bad);
            Event($"refused: {label} (queue file {Path.GetFileName(file)}, now in queue-refused): {why}");
            if (!taken && !Regex.IsMatch(label, "[\\\\/:*?\"<>|=]")) { try { U.Write(Lab.R(label + "-status.txt"), "not run: queue file refused: " + why); } catch { } }
            return false;
        }
        public static void AllowAdmin() { NeedsAdmin = false; }
        public static void Skip() { Interlocked.Increment(ref skipAsked); U.KillGame(); }

        static void Err(string s) => U.Append(Lab.R("runner-errors.txt"), DateTime.Now.ToString("s") + " " + s);
        public static void Event(string text) => U.Append(Lab.R("runner-events.txt"), $"[{DateTime.Now:HH:mm:ss}] {text}");
        static void Check() { if (stop) throw new StopRunner(); }
        static void Sleep(int ms) { var end = DateTime.Now.AddMilliseconds(ms); while (DateTime.Now < end) { Check(); Thread.Sleep((int)Math.Min(200, Math.Max(1, (end - DateTime.Now).TotalMilliseconds))); } }
        static void StopChildren()
        {
            // Only a game this runner started is closed: one started with Play (no test going on) is the person's and is left alone.
            if (Current != null) U.KillGame();
            lock (tools) { foreach (var id in tools) { try { Process.GetProcessById(id).Kill(); } catch { } } tools.Clear(); }
        }
        // The stand-in files put beside a game for its run are taken away again (a file the closing game
        // still holds is tried for a few seconds, and stays on the list if it could not be removed).
        static void RemoveInputStubs()
        {
            var left = U.Lines(StubList).Where(f => f != "").Distinct().ToList();
            for (int i = 0; i < 16 && left.Count > 0; i++)
            {
                left = left.Where(f => { try { if (File.Exists(f)) File.Delete(f); return false; } catch { return true; } }).ToList();
                if (left.Count > 0) Thread.Sleep(250);
            }
            try { if (left.Count > 0) File.WriteAllLines(StubList, left); else File.Delete(StubList); } catch { }
        }

        // Play: the player's own controller. Any stand-in left beside this exe goes first.
        public static void ClearInputStubs(string exe)
        {
            RemoveInputStubs();
            try
            {
                string src = Path.Combine(Lab.AppDir, "xinput1_4.dll"), dst = Path.Combine(Path.GetDirectoryName(exe), "xinput1_4.dll");
                if (File.Exists(src) && File.Exists(dst) && new FileInfo(dst).Length == new FileInfo(src).Length) File.Delete(dst);
            }
            catch { }
        }

        class Run
        {
            public string Label, Status, Tree; public List<string> Lines; public DateTime Start = DateTime.Now;
            public bool Has(string l) => Lines.Contains(l);
            public string Key(string k) => U.Key(Lines, k);
            public void Progress(string phase, double pct)
            {
                int p = (int)Math.Max(0, Math.Min(100, pct));
                try { U.Write(Status, $"{phase} ({p}%, {DateTime.Now - Start:mm\\:ss})"); } catch { }
                Check();
            }
            // (a test that never started is written to the events too, so nothing waits for a "done" that will not come)
            public void Done(string s) { try { U.Write(Status, s); } catch { } if (s != null && s.StartsWith("not run")) { try { Event($"done: {Label} ({s})"); } catch { } } }
        }

        static void Loop()
        {
            Directory.CreateDirectory(Lab.Export); Directory.CreateDirectory(Lab.Queue);
            var sum = Lab.R("summary.csv");
            if (!File.Exists(sum)) U.Write(sum, "label,when,world_rows,fps,ms_per_frame,frame_ms_max,gpu_ms,cpu_prepare_ms,copyback_ms,dropped,tables_refused,result\r\n");
            RemoveInputStubs();
            // A run cut off (the window closed in the middle) goes back in the queue.
            var cur = Lab.R("current-run.txt");
            if (File.Exists(cur)) { try { File.Move(cur, Path.Combine(Lab.Queue, $"0-again-{DateTime.Now:HHmmss}.txt")); } catch { } }
            while (true)
            {
                Check();
                var item = NeedsAdmin ? null : Directory.GetFiles(Lab.Queue, "*.txt").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).FirstOrDefault();
                if (item == null || !(Lab.GameOk(Lab.GameDir) || Lab.Ps5Ok(Lab.Ps5Dir))) { Sleep(1000); continue; }
                // (a file written straight into queue\ by hand may still be being written: it is taken 2 s after its last change)
                try { if (JustWritten(File.GetLastWriteTimeUtc(item))) { Sleep(1000); continue; } } catch { }
                List<string> lines;
                lock (admitLock)
                {
                    try { lines = U.Lines(item).Select(l => l.Trim()).Where(l => l != "").ToList(); }
                    catch (Exception e) { Err($"queue file {Path.GetFileName(item)} not read: {e.Message}"); Sleep(2000); continue; }
                    if (!Admit(item, lines)) continue;
                    try { File.Copy(item, cur, true); File.Delete(item); }
                    catch (Exception e) { Err($"queue file {Path.GetFileName(item)} not read: {e.Message}"); Sleep(2000); continue; }
                }
                if (lines.Count == 0) { try { File.Delete(cur); } catch { } continue; }
                var r = new Run { Label = lines[0], Lines = lines }; r.Status = Lab.R(r.Label + "-status.txt");
                CurrentBuild = U.Leaf(r.Key("REPO") ?? ""); CurrentMode = (r.Key("ARGS") ?? "").Contains("series-s") ? "S" : "X"; CurrentWhy = r.Key("WHY") ?? ""; Current = r.Label;
                RunFacts facts = null;
                try { facts = OneTest(r); }
                catch (StopRunner) { throw; }   // the run stays in current-run.txt: queued again next time
                catch (NeedAdmin)
                {
                    try { File.Move(cur, Path.Combine(Lab.Queue, Path.GetFileName(item))); } catch { }
                    r.Done("waiting: fps timing needs Windows' permission (press Start tests)"); NeedsAdmin = true;
                }
                catch (Exception e) { Err($"{r.Label}: {e}"); r.Done("not run: " + e.Message); Event($"done: {r.Label} (failed: {e.Message})"); }
                finally { if (!stop) { StopChildren(); RemoveInputStubs(); } }
                try { File.Delete(cur); } catch { }
                if (facts != null) { r.Progress("Writing the results", 99); try { Report.ExportRun(facts); } catch (Exception e) { Err($"export of {r.Label}: {e.Message}"); } r.Done(facts.Result); }
                Current = null;
            }
        }
    }
}
