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
        }
        public static void Stop() { stop = true; StopChildren(); }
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
                List<string> lines;
                try { lines = U.Lines(item).Select(l => l.Trim()).Where(l => l != "").ToList(); File.Copy(item, cur, true); File.Delete(item); }
                catch (Exception e) { Err($"queue file {Path.GetFileName(item)} not read: {e.Message}"); Sleep(2000); continue; }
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
