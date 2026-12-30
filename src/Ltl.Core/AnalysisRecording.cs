// The recording taken after the timed seconds, as the lists EtlRead and PerfData write: after-threads.txt (who waits for whom, locks,
// who took a core, memory, files) and after-cpu.txt (which programs and which code used the CPU).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static Ltl.Analysis;

namespace Ltl
{
    sealed partial class AnalysisRun
    {
        List<string[]> recorded; double recordedS, recordedFrames, gameRanMs; HashSet<string> busyThreads; Dictionary<string, string> threadNames;
        string ThreadName(string x) { var xm = Regex.Match(x, @"^thread (\d+)$"); return xm.Success && threadNames.TryGetValue(xm.Groups[1].Value, out var nn) ? nn + " (" + xm.Groups[1].Value + ")" : x; }

        // Windows' recording as lists (after-threads.txt, written by EtlRead): who the game's threads wait for, who took
        // a core from the game, and the files it read.
        void AfterThreads()
        {
            if (!Has("after-threads.txt")) return;
            recorded = Lines("after-threads.txt").Select(x => x.Split(',')).Where(c => c.Length > 1).ToList();   // (a line cut off holds nothing)
             recordedS = recorded.Where(c => c[0] == "seconds").Select(c => U.D(c[1])).FirstOrDefault(); double fpsA = json.TryGetValue("frames", out var fo) && fo is Dictionary<string, object> fd && fd.TryGetValue("fps_median", out var fm) ? Convert.ToDouble(fm, U.Inv) : 0; recordedFrames = Math.Max(1, recordedS * (fpsA > 0 ? fpsA : 30));
            // (names from the Test Lab's own thread list where the recording has none; only threads that work at least a tenth of the time: an idle worker waiting is not a finding)
            threadNames = new Dictionary<string, string>(); try { foreach (var h in (Lines("game-threads-by-second.csv").FirstOrDefault() ?? "").Split(',')) { var hm = Regex.Match(h.Trim('"'), @"^(.*) \((\d+)\)$"); if (hm.Success) threadNames[hm.Groups[2].Value] = hm.Groups[1].Value; else { hm = Regex.Match(h.Trim('"'), @"^thread (\d+)$"); } } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            busyThreads = new HashSet<string>(recorded.Where(c => c[0] == "thread" && c.Length >= 6 && U.D(c[3]) >= 100 * recordedS).Select(c => c[1])); gameRanMs = recorded.Where(c => c[0] == "thread" && c.Length >= 6).Sum(c => U.D(c[3]));
            if (recordedS > 0) { WaitsBetweenThreads(); TimerWakeups(); BusiestLocks(); CpuTaken(); MemoryAsked(); FilesRead(); }
        }

        void WaitsBetweenThreads()
        {
            var wl = recorded.Where(c => c[0] == "wait" && c.Length >= 6 && busyThreads.Contains(c[1])).Select(c => new { T = ThreadName(c[2]), By = ThreadName(c[3]), Ms = U.D(c[4]), N = U.D(c[5]) }).Where(w => w.Ms / recordedFrames >= 0.2).Take(15).ToList();
            if (wl.Count > 0 && recordedS > 0)
            {
                var tq = new List<string> { "| The game's thread | waits for | ms a frame | Times a frame |", "|---|---|---|---|" }; foreach (var w in wl) tq.Add($"| {w.T} | {w.By} | {w.Ms / recordedFrames:0.0} | {w.N / recordedFrames:0.0} |");
                Add("Who the game's threads wait for", $"A thread can be slow because it waits, not because it works. Of the game's threads that do real work (running a tenth of the time or more), the longest wait: {wl[0].T} stands still {wl[0].Ms / recordedFrames:0.0} ms of every frame until {wl[0].By} wakes it. Waits on another of the game's threads can often be shortened (work done earlier or side by side); waits on a timer are a pause the code asked for. From {recordedS:0.0} s of the recording after the timed seconds, worked out per frame at the run's fps.", null, tq);
                json["waits_between_threads"] = wl.Select(w => (object)new Dictionary<string, object> { ["thread"] = w.T, ["waits_for"] = w.By, ["ms_per_frame"] = Math.Round(w.Ms / recordedFrames, 1) }).ToArray();
            }
        }

        // Lost wake-ups: a busy thread woken many times a second by a timer (not by another thread) sleeps or waits with a time limit
        // where a signal would wake it at once; waits of about the same length each time are the time limit running out.
        void TimerWakeups()
        {
            var tw2 = recorded.Where(c => c[0] == "timer" && c.Length >= 6 && busyThreads.Contains(c[1])).Select(c => new { T = ThreadName(c[2]), N = U.D(c[3]) / Math.Max(0.1, recordedS), Ms = U.D(c[4]) / recordedFrames, Med = U.D(c[5]) }).Where(x => x.N >= 20).ToList();
            if (tw2.Count > 0 && recordedS > 0)
            {
                var tt2 = new List<string> { "| The game's thread | Woken by a timer (times a second) | Usual wait (ms) | ms a frame |", "|---|---|---|---|" }; foreach (var x in tw2) tt2.Add($"| {x.T} | {x.N:0} | {x.Med:0.00} | {x.Ms:0.0} |");
                Add("Threads woken by a timer (lost wake-ups)", $"{tw2[0].T} is woken {tw2[0].N:0} times a second by a timer, not by the thread that has its work, after a usual wait of {tw2[0].Med:0.00} ms. A thread that sleeps or waits with a time limit instead of being told its work is ready loses up to that wait each time; when the waits are about the same length, the time limit is what wakes it (a missed signal or a polling loop). Worth a look in the build's code where this thread sleeps or waits with a timeout.", null, tt2);
                json["timer_wakeups"] = tw2.Select(x => (object)new Dictionary<string, object> { ["thread"] = x.T, ["times_per_s"] = Math.Round(x.N), ["usual_wait_ms"] = Math.Round(x.Med, 2), ["ms_per_frame"] = Math.Round(x.Ms, 1) }).ToArray();
            }
        }

        // Busiest locks: where in the game's own code its working threads called into Windows to wait, and with which call
        // (from the call stacks Windows records with each switch). One place many threads wait at is a lock they queue for.
        void BusiestLocks()
        {
            var lk = recorded.Where(c => c[0] == "lock" && c.Length >= 6 && busyThreads.Contains(c[1])).GroupBy(c => c[2] + "|" + c[3])
                .Select(g => new { Site = g.First()[2], Api = g.First()[3], Ms = g.Sum(c => U.D(c[4])), N = g.Sum(c => U.D(c[5])), T = g.Select(c => c[1]).Distinct().Count() })
                .Where(x => x.Ms / recordedFrames >= 0.2).OrderByDescending(x => x.Ms).Take(12).ToList();
            if (lk.Count > 0 && recordedS > 0)
            {
                Func<string, string> kindOf = a => Regex.IsMatch(a, "(?i)WaitOnAddress") ? "a wait on a memory word (a lock or a job queue)" : Regex.IsMatch(a, "(?i)CriticalSection") ? "a critical section (lock)" : Regex.IsMatch(a, "(?i)SRWLock") ? "a reader/writer lock" : Regex.IsMatch(a, "(?i)ConditionVariable") ? "a condition variable"
                    : Regex.IsMatch(a, "(?i)WaitFor(Single|Multiple)Object|NtWaitFor") ? "an event or handle" : Regex.IsMatch(a, "^(pthread_)?cond_|^pthread_cond") ? "a condition variable" : Regex.IsMatch(a, "^pthread_mutex|lll_lock") ? "a lock (mutex)" : Regex.IsMatch(a, "^pthread_rwlock") ? "a reader/writer lock" : Regex.IsMatch(a, "^sem_") ? "a semaphore" : a == "syscall" || a.Contains("futex") ? "a wait on a memory word (a lock or a job queue)" : Regex.IsMatch(a, "^(__)?(p?poll|p?select|epoll_p?wait)") ? "an event or a device" : a == "ioctl" ? "the graphics driver" : Regex.IsMatch(a, "(?i)Sleep|DelayExecution") ? "a sleep" : Regex.IsMatch(a, "(?i)WorkerFactory|CompletionStatus|IoCompletion") ? "a thread pool waiting for work" : a;
                var lq = new List<string> { "| Place in the program | Waits in | Kind | Threads | ms a frame (all its threads) | Times a frame |", "|---|---|---|---|---|---|" }; foreach (var x in lk) lq.Add($"| {x.Site} | {x.Api} | {kindOf(x.Api)} | {x.T} | {x.Ms / recordedFrames:0.0} | {x.N / recordedFrames:0.0} |");
                Add("Busiest locks", $"Where the game's working threads stand still, by the place in its code that asked {sys.Name} to wait. The longest: {lk[0].Site}, waiting in {lk[0].Api} ({kindOf(lk[0].Api)}), {lk[0].Ms / recordedFrames:0.0} ms of every frame added up over its {lk[0].T} thread(s) (threads wait side by side, so this can be more than a frame). A place several threads wait at is a lock they queue for: shorter work while holding it, or splitting it, frees them. Places are module+offset (the same in every run of this build; another build's places differ).", null, lq);
                json["busiest_locks"] = lk.Select(x => (object)new Dictionary<string, object> { ["place"] = x.Site, ["call"] = x.Api, ["kind"] = kindOf(x.Api), ["threads"] = x.T, ["ms_per_frame"] = Math.Round(x.Ms / recordedFrames, 1) }).ToArray();
            }
        }

        void CpuTaken()
        {
            var sl = recorded.Where(c => c[0] == "stolen" && c.Length >= 4).Select(c => new { P = c[1], N = U.D(c[2]), Ms = U.D(c[3]) }).ToList();
            double lostMs = sl.Sum(x => x.Ms); var real = sl.Where(x => !Regex.IsMatch(x.P, "(?i)^(System$|WinPixEngineHost|wpr|xperf|PresentMon|Leonida Test Lab|ltl-recorder|leonida-test-la|Linux \\(|the graphics card \\(|a device \\()")).ToList(); double lostPct = gameRanMs > 0 ? 100 * lostMs / gameRanMs : 0; var tsn = new List<string> { "| Program that took a core from the game | Times a second | Time the game's threads lost (ms a second) |", "|---|---|---|" }; foreach (var x in sl.Take(10)) tsn.Add($"| {x.P} | {x.N / recordedS:0.0} | {x.Ms / recordedS:0.0} |");
            Add("Who took the CPU from the game", sl.Count == 0 ? "No other program pushed a thread of the game off its core in the seconds recorded." : $"Other programs pushed the game's threads off their core {sl.Sum(x => x.N) / recordedS:0} times a second, costing them {lostMs / recordedS:0.0} ms a second in all, {lostPct:0.0}% of the time they ran. {(sys.Name == "Linux" ? "\"Linux (...)\" is the system itself, and \"the graphics card (...)\" its driver answering the card" : "\"System\" is Windows itself (drivers and devices)")}; the recorders (WPR, the Test Lab's) do not run while a test is timed" + (real.Count > 0 ? $". The most costly other program: {real[0].P} ({real[0].Ms / recordedS:0.0} ms a second)" + (gameRanMs > 0 && 100 * real[0].Ms / gameRanMs >= 2 ? ": enough to cost frames; close it for a fair test." : ": too little to matter.") : "."), null, sl.Count > 0 ? tsn : null);
            json["cpu_taken"] = sl.Take(10).Select(x => (object)new Dictionary<string, object> { ["program"] = x.P, ["times_per_s"] = Math.Round(x.N / recordedS, 1), ["ms_lost_per_s"] = Math.Round(x.Ms / recordedS, 1) }).ToArray();
        }

        // Memory taken while recorded, by the place that asked (Linux; on Windows the same is seen in the recording itself, in WPA).
        void MemoryAsked()
        {
            var ml = recorded.Where(c => c[0] == "memory" && c.Length >= 6).Select(c => new { Site = c[1], Taken = U.D(c[2]), Given = U.D(c[3]), Held = U.D(c[4]), N = U.D(c[5]) }).ToList(); var mall = recorded.FirstOrDefault(c => c[0] == "memory_all" && c.Length >= 3);
            if (ml.Count > 0 && mall != null && recordedS > 0)
            {
                var tml = new List<string> { "| Place in the program | Taken (MB) | Given back (MB) | Still held (MB) | Times |", "|---|---|---|---|---|" }; foreach (var x in ml.Take(15)) tml.Add($"| {x.Site} | {x.Taken:0.0} | {x.Given:0.0} | {x.Held:0.0} | {x.N:0} |");
                Add("Memory the game asked for", $"In the {recordedS:0} seconds recorded the game took {ml.Sum(x => x.Taken):0} MB from the system and gave {ml.Sum(x => x.Given):0} MB back; at most {U.D(mall[1]):0} MB of it was held at once. The place that holds most of it: {ml[0].Site}, {ml[0].Held:0} MB. Taking and giving back big blocks again and again costs time each time (the system clears every page), so a place with much of both is worth a look. Memory from before the recording, files and the graphics card's memory are not in it.", null, tml);
                json["memory_asked"] = ml.Take(15).Select(x => (object)new Dictionary<string, object> { ["place"] = x.Site, ["taken_mb"] = Math.Round(x.Taken, 1), ["given_back_mb"] = Math.Round(x.Given, 1), ["still_held_mb"] = Math.Round(x.Held, 1), ["times"] = x.N }).ToArray();
            }
        }

        void FilesRead()
        {
            var fl = recorded.Where(c => c[0] == "file" && c.Length >= 6).Select(c => new { File = c[1], N = U.D(c[2]), Mb = U.D(c[3]), Max = U.D(c[4]), All = U.D(c[5]) }).ToList();
            if (fl.Count > 0 && recordedS > 0)
            {
                var tfl = new List<string> { "| File | Reads | MB | Slowest read (ms) | All its reads (ms) |", "|---|---|---|---|---|" }; foreach (var x in fl.Take(15)) tfl.Add($"| {U.Leaf(x.File)} | {x.N:0} | {x.Mb:0.0} | {x.Max:0.0} | {x.All:0} |");
                double fmbs = fl.Sum(x => x.Mb) / recordedS, slow = fl.Max(x => x.Max); var worstF = fl.OrderByDescending(x => x.Max).First();
                Add("Files the game read", $"The game read {fmbs:0.0} MB a second from {fl.Count} files. The slowest single read took {slow:0.0} ms ({U.Leaf(worstF.File)})" + (slow >= 30 ? ": a read that long is a stutter if a frame waits for it." : ": the disk answers fast, so a streaming stutter in this build is the unpacking or the upload, not the disk.") + " From the recording after the timed seconds; the stutters of the timed part are lined up with reads second by second under Upload traffic.", null, tfl);
                json["files_read"] = new Dictionary<string, object> { ["mb_per_s"] = Math.Round(fmbs, 1), ["slowest_read_ms"] = Math.Round(slow, 1), ["slowest_file"] = U.Leaf(worstF.File), ["files"] = fl.Count };
            }
        }

        sealed record Sampled(string P, string Pid, double Pct, string M);   // (one line of after-cpu.txt: program, its id, % of the PC, module!function)

        // The recording after the timed seconds, as a plain list (after-cpu.txt, from Windows' recorder): which
        // programs used the CPU, and which parts of the game. The slowest parts first.
        void AfterCpu()
        {
            if (!Has("after-cpu.txt")) return;
            var rowsA = Lines("after-cpu.txt").Select(x => Regex.Match(x, @"^\s*(.+?) \(\s*(\d+)\),\s*(\d+),\s*([\d.]+),\s*""?(.+?)""?\s*$")).Where(m => m.Success).Select(m => new Sampled(m.Groups[1].Value.Trim(), m.Groups[2].Value, U.D(m.Groups[4].Value), m.Groups[5].Value.Trim())).ToList();
            var procs = rowsA.Where(x => x.P != "Idle").GroupBy(x => x.P + " (" + x.Pid + ")").Select(g => new { Name = g.Key, Pct = g.Sum(x => x.Pct), Rows = g.ToList() }).OrderByDescending(g => g.Pct).ToList();
            if (procs.Count == 0) return;
            // (a Windows recording is taken with the game as the busiest program; one that names the game's program is asked for it)
            string runs = sys.Name == "Linux" ? Path.GetFileName(U.Key(U.Lines(Lab.R(Json.S(run, "label") + "-switches.txt")), "EXE") ?? "") : ""; var game = procs.FirstOrDefault(g => runs != "" && g.Name.StartsWith(runs + " (")) ?? procs[0]; string program = game.Name.Substring(0, game.Name.LastIndexOf(" (")); var mods = game.Rows.GroupBy(x => x.M.Split('!')[0]).Select(g => new { M = g.Key, Pct = g.Sum(x => x.Pct) }).OrderByDescending(x => x.Pct).ToList(); var tba = new List<string> { "| Part of the game | Share of the PC's CPU time | Share of the game's |", "|---|---|---|" };
            foreach (var mrow in mods.Take(10)) tba.Add($"| {ModuleName(mrow.M, program)} | {mrow.Pct:0.0}% | {(game.Pct > 0 ? 100 * mrow.Pct / game.Pct : 0):0}% |");
            tba.Add("| | |"); tba.Add("| **Other programs at the same time** | | |"); foreach (var o in procs.Where(o => o != game && o.Pct >= 0.1).Take(8)) tba.Add($"| {o.Name} | {o.Pct:0.0}% | |");
            var top = mods.First(); double others = procs.Where(o => o != game && !Regex.IsMatch(o.Name, "(?i)^(System|WinPixEngineHost|wpr|xperf|PresentMon|Leonida Test Lab|ltl-recorder|leonida-test-la|Linux \\(|the graphics card \\(|a device \\()")).Sum(o => o.Pct);
            Add("Where the CPU time went (recorded after the timing)", $"Recorded for a few seconds after the timed part, with the game still running. {game.Name} used {game.Pct:0}% of the PC's CPU time; most of it in {ModuleName(top.M, program)} ({(game.Pct > 0 ? 100 * top.Pct / game.Pct : 0):0}% of the game's). Other programs took {others:0.0}%" + (others >= 5 ? ": enough to disturb a result. See the list." : ": not enough to disturb the result.") + " The raw recordings open in " + (sys.Name == "Linux" ? "perf, Hotspot and Firefox' profiler" : "Windows Performance Analyzer") + " (see the run's captures).", null, tba);
            json["after_cpu"] = new Dictionary<string, object> { ["game"] = game.Name, ["game_pct_of_pc"] = Math.Round(game.Pct, 1), ["other_programs_pct"] = Math.Round(others, 1), ["parts"] = mods.Take(10).Select(x => (object)new Dictionary<string, object> { ["module"] = x.M, ["pct_of_pc"] = x.Pct }).ToArray(), ["others"] = procs.Where(o => o != game && o.Pct >= 0.1).Take(8).Select(o => (object)new Dictionary<string, object> { ["program"] = o.Name, ["pct_of_pc"] = Math.Round(o.Pct, 1) }).ToArray() };
            WhoseCode(game.Rows, game.Pct, program);
        }

        // Whose code is it: the game's CPU time by owner, so it is plain where a fix belongs.
        void WhoseCode(List<Sampled> rows, double pct, string program)
        {
            Func<string, string> owner = m0 => { string w = ModuleName(m0.Split('!')[0], program); return w.StartsWith("the game's own code") ? "The game's own code (translated)" : w.StartsWith("the build's own program") ? "The build's own code (the translation layer)" : w.StartsWith("the graphics driver") ? "The graphics driver" : w.StartsWith("DirectX") ? "DirectX (Windows' graphics layer)" : w.StartsWith("Vulkan") ? "Vulkan (the graphics layer)" : w.StartsWith("Windows") ? "Windows" : w.StartsWith("Linux") ? "Linux" : w.StartsWith("code made while running") ? "Code made while running" : "Other libraries"; };
            var byOwner = rows.GroupBy(x => owner(x.M)).Select(g => new { Who = g.Key, Pct = g.Sum(x => x.Pct) }).OrderByDescending(g => g.Pct).ToList();
            var twc = new List<string> { "| Whose code | Share of the game's CPU time | Where a fix belongs |", "|---|---|---|" };
            Func<string, string> fix = who => who.StartsWith("The game's") ? "in how the build translates the game's code, or in what it asks the game to do" : who.StartsWith("The build's") ? "in the build (the fork's own code)" : who.StartsWith("The graphics driver") ? "in what the build asks of the driver (fewer, larger calls), or a driver setting" : who.StartsWith("DirectX") ? "in how the build uses DirectX" : who.StartsWith("Vulkan") ? "in how the build uses Vulkan" : who == "Windows" || who == "Linux" ? "in memory use, waiting and thread hand-overs of the build" : "";
            foreach (var o in byOwner) twc.Add($"| {o.Who} | {(pct > 0 ? 100 * o.Pct / pct : 0):0}% | {fix(o.Who)} |");
            Add("Whose code is it", $"{byOwner[0].Who} takes {(pct > 0 ? 100 * byOwner[0].Pct / pct : 0):0}% of the game's CPU time" + (byOwner.Count > 1 ? $", {byOwner[1].Who.ToLowerInvariant()} {(pct > 0 ? 100 * byOwner[1].Pct / pct : 0):0}%" : "") + ". From the recording after the timed seconds.", null, twc);
            json["whose_code"] = byOwner.Select(o => (object)new Dictionary<string, object> { ["owner"] = o.Who, ["pct_of_game_cpu"] = Math.Round(pct > 0 ? 100 * o.Pct / pct : 0) }).ToArray();
            // Slowest code by name: only where the recording could name functions (the build ships its symbol file).
            var fn = rows.Where(x => x.M.Contains("!") && !Regex.IsMatch(x.M.Split('!')[1], "(?i)^\"?unknown")).OrderByDescending(x => x.Pct).Take(20).ToList();
            if (fn.Count >= 3)
            {
                var tf = new List<string> { "| Function | In | Share of the game's CPU time |", "|---|---|---|" }; foreach (var x in fn) tf.Add($"| {x.M.Split('!')[1].Trim('"').Replace("|", "/")} | {x.M.Split('!')[0]} | {(pct > 0 ? 100 * x.Pct / pct : 0):0.0}% |");
                Add("Slowest code by name", $"The function that takes the most CPU time is {fn[0].M.Split('!')[1].Trim('"')} ({(pct > 0 ? 100 * fn[0].Pct / pct : 0):0.0}% of the game's). The top of this list is the code to speed up or to port from a faster build.", null, tf);
                json["slowest_code"] = fn.Select(x => (object)new Dictionary<string, object> { ["function"] = x.M.Split('!')[1].Trim('"'), ["module"] = x.M.Split('!')[0], ["pct_of_game_cpu"] = Math.Round(pct > 0 ? 100 * x.Pct / pct : 0, 1) }).ToArray();
            }
            else json["slowest_code_note"] = "no function names: this build ships no symbol file (.pdb) beside its program, so code is named by module only";
        }
    }
}
