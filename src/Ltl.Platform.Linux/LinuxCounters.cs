// What a running game and the PC do while a run is timed, once a second, into the same files with the same columns as on
// Windows (<run>-telemetry.csv, -threads.csv, -threads-by-second.csv, -thread-waits.csv). From /proc, /sys and nvidia-smi;
// nothing is put into the game. A column Linux has nothing for (Windows' standby list, its handles) is left empty.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ltl
{
    public sealed class LinuxGameCounters : IGameCounters
    {
        readonly ICards cards;
        public LinuxGameCounters(ICards cards) { this.cards = cards; }
        public IGameMeter Meter() => new LinuxGameMeter(cards);
        public Thread Record(int pid, int seconds, string outFile, Func<bool> stop, Func<long> shaderBytes) => Run("what the PC does during a run", () => Seconds(pid, seconds, outFile, stop, shaderBytes));
        public Thread RecordWaits(int pid, int seconds, string outFile, Func<bool> stop) => Run("what the game's threads wait for", () => Waits(pid, seconds, outFile, stop));
        static Thread Run(string what, Action job)
        {
            var t = new Thread(() => { try { job(); } catch (Exception e) { Diagnostics.Log("recording " + what, e); } }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.Start(); return t;
        }

        // ---- one thread of the game ----
        internal sealed class Task { public int Id; public string Name; public char State; public double CpuS, WaitedS; public long Switches; }
        static readonly double Tick = 100;   // (clock ticks a second in /proc: 100 on every PC kernel)
        internal static List<Task> Tasks(int pid, bool switches = false)
        {
            var l = new List<Task>();
            foreach (var d in Sys.Folders($"/proc/{pid}/task"))
            {
                var s = Sys.Text(d + "/stat"); if (s == null) continue;   // (it ended meanwhile)
                int a = s.IndexOf('('), b = s.LastIndexOf(')'); var f = s.Substring(b + 2).Split(' '); if (f.Length < 13) continue;
                var t = new Task { Id = int.Parse(Path.GetFileName(d)), Name = s.Substring(a + 1, b - a - 1), State = f[0][0], CpuS = (double.Parse(f[11], CultureInfo.InvariantCulture) + double.Parse(f[12], CultureInfo.InvariantCulture)) / Tick };
                // (the scheduler's own count, in nanoseconds: time on a CPU, time waiting for one)
                var q = (Sys.Text(d + "/schedstat") ?? "").Split(' '); if (q.Length == 3 && U.TryD(q[0], out var ran) && ran > 0 && U.TryD(q[1], out var waited)) { t.CpuS = ran / 1e9; t.WaitedS = waited / 1e9; }
                if (switches) { var n = Sys.Numbers(d + "/status"); t.Switches = n.GetValueOrDefault("voluntary_ctxt_switches") + n.GetValueOrDefault("nonvoluntary_ctxt_switches"); }
                l.Add(t);
            }
            return l;
        }

        // ---- once a second ----
        const string Columns = "time_s,cpu_use_pct,cpu_busiest_logical_cpu_pct,cpu_clock_pct_of_base,cpu_clock_mhz,game_cpu_pct_of_one_core,game_threads,game_ram_mb,ram_free_mb,gpu_3d_pct,gpu_copy_pct,gpu_compute_pct,game_vram_mb,vram_used_mb,game_shared_gpu_mb,game_disk_read_mb_s,game_disk_write_mb_s,game_handles,game_busiest_thread_pct,game_threads_over_50pct,cpu_each_logical_pct,cpu_dpc_pct,cpu_interrupt_pct,context_switches_per_s,hard_page_faults_per_s,page_faults_per_s,disk_busy_pct,disk_queue,pages_read_from_disk_per_s,pages_written_to_page_file_per_s,disk_reads_for_paging_per_s,page_file_use_pct,standby_cache_mb,modified_pages_mb,threads_waiting_for_a_cpu,game_page_faults_per_s,game_peak_in_ram_mb,game_shader_write_mb_s";

        // (time since the PC started: the clock on the wall goes back an hour in autumn, and is set right now and then)
        internal static TimeSpan Clock() => Stopwatch.GetElapsedTime(0);
        sealed class Snapshot
        {
            public TimeSpan At = Clock(); public Dictionary<string, long[]> Cpu; public long Switches, WaitingNow; public Dictionary<string, long> Vm, Mem, Status; public LinuxGameMeter.Io Io; public List<Task> Tasks; public long Faults; public long? DiskBusyMs, DiskQueue;   // (null: not told of this drive)
           
            public Snapshot(int pid, string disk)
            {
                var stat = Sys.Lines("/proc/stat");
                Cpu = stat.Where(l => l.StartsWith("cpu")).Select(l => l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)).ToDictionary(p => p[0], p => p.Skip(1).Select(long.Parse).ToArray());
                long one(string name) => stat.Where(l => l.StartsWith(name + " ")).Select(l => long.Parse(l.Split(' ')[1])).FirstOrDefault();
                Switches = one("ctxt"); WaitingNow = Math.Max(0, one("procs_running") - Environment.ProcessorCount);
                Vm = Sys.Numbers("/proc/vmstat"); Mem = Sys.Numbers("/proc/meminfo"); Status = Sys.Numbers($"/proc/{pid}/status"); Io = LinuxGameMeter.IoOf(pid); Tasks = LinuxGameCounters.Tasks(pid);
                var own = Sys.Text($"/proc/{pid}/stat"); if (own != null) { var f = own.Substring(own.LastIndexOf(')') + 2).Split(' '); Faults = long.Parse(f[7]) + long.Parse(f[9]); }
                var d = (Sys.Text($"/sys/class/block/{disk}/stat") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (d.Length > 9) { DiskQueue = long.Parse(d[8]); DiskBusyMs = long.Parse(d[9]); }
            }
        }
        // (share of the time that a CPU, or all of them, did anything; that it served interrupts, at once or put off)
        static double Busy(long[] a, long[] b) => Part(a, b, 0, 1, 2, 5, 6, 7);
        static double Part(long[] a, long[] b, params int[] which) { double all = 0, part = 0; for (int i = 0; i < 8; i++) { var d = b[i] - a[i]; all += d; if (which.Contains(i)) part += d; } return all > 0 ? 100 * part / all : 0; }

        void Seconds(int pid, int seconds, string outFile, Func<bool> stop, Func<long> shaderBytes)
        {
            var card = cards.GameCard(pid) ?? cards.Main(); var lines = new List<string> { Columns };
            var disk = DiskOf(Lab.GameDir); var names = new Dictionary<int, string>(); var perThread = new Dictionary<int, List<double>>();
            long sh0 = shaderBytes?.Invoke() ?? -1; var a = new Snapshot(pid, disk); var t0 = a.At; var drm0 = LinuxCards.Drm(pid, card);
            using (var smi = LinuxCards.ByNvidia(card) ? new NvidiaByProgram(pid) : null) using (var ring = FrameRing.OfGame(pid))
            {
                var counted = ring?.Counted() ?? default;
                for (int i = 1; i <= seconds && !stop(); i++)
                {
                    var wait = (t0 + TimeSpan.FromSeconds(i) - Clock()).TotalMilliseconds; if (wait > 0) Thread.Sleep((int)wait);
                    if (!Os.Processes.Alive(pid)) break;
                    var b = new Snapshot(pid, disk); double s = Math.Max(0.001, (b.At - a.At).TotalSeconds);
                    double? rate(string name) => b.Vm.TryGetValue(name, out var y) && a.Vm.TryGetValue(name, out var x) ? (y - x) / s : (double?)null;
                    var each = b.Cpu.Where(c => c.Key != "cpu" && a.Cpu.ContainsKey(c.Key)).Select(c => Busy(a.Cpu[c.Key], c.Value)).ToList();
                    var before = a.Tasks.ToDictionary(t => t.Id, t => t.CpuS); double top = 0; int hot = 0;
                    foreach (var t in b.Tasks)
                    {
                        names[t.Id] = t.Name; if (!before.TryGetValue(t.Id, out var c0)) continue; double pct = Math.Max(0, 100 * (t.CpuS - c0) / s);
                        if (!perThread.TryGetValue(t.Id, out var l)) perThread[t.Id] = l = new List<double>(); l.Add(Math.Round(pct, 1)); top = Math.Max(top, pct); if (pct >= 50) hot++;
                    }
                    double game = b.Tasks.Where(t => before.ContainsKey(t.Id)).Sum(t => Math.Max(0, t.CpuS - before[t.Id])) * 100 / s;
                    double? gpu, vram, vramAll, shared = null; if (smi != null) { smi.Now(out gpu, out vram); vramAll = smi.CardUsedMb; }
                    else if (card == null) { gpu = vram = vramAll = null; }
                    else { var d = LinuxCards.Drm(pid, card); gpu = LinuxCards.Busy(drm0, d, s); drm0 = d; vram = d.Mb; shared = d.Shared; vramAll = LinuxCards.Reading(card).MemUsedMb; }
                    // (from inside the game, by the Lab's own layer: each kind of engine's time, as Windows' counters tell it, and what NVIDIA's driver tells only there)
                    var told = ring?.Counted() ?? default; var engines = FrameRing.Shares(counted, told); counted = told; if (engines != null) gpu = engines[0]; if (shared == null && told.MemoryAt > 0 && FrameRing.Now() - told.MemoryAt < 3000000000L) shared = told.InRam / 1048576.0;
                    double? shader = null; long sh1 = shaderBytes?.Invoke() ?? -1; if (sh0 >= 0 && sh1 >= 0) shader = Math.Round((sh1 - sh0) / 1048576.0 / s, 4); sh0 = sh1;
                    long m(string n) => b.Mem.GetValueOrDefault(n); double? io(ulong x, ulong y) => a.Io.Ok && b.Io.Ok ? Math.Round((y - x) / 1048576.0 / s, 2) : (double?)null;
                    int? files = null; try { files = Directory.GetFileSystemEntries($"/proc/{pid}/fd").Length; } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    string w(double? v, int digits = 1) => v == null ? "" : Math.Round(v.Value, digits).ToString(U.Inv);
                    lines.Add(string.Join(",", w((b.At - t0).TotalSeconds), w(Busy(a.Cpu["cpu"], b.Cpu["cpu"])), w(each.DefaultIfEmpty(0).Max()), "", w(ClockMhz(), 0), w(game), b.Tasks.Count, w((b.Status.GetValueOrDefault("RssAnon") + b.Status.GetValueOrDefault("VmSwap")) / 1024.0, 0), w(m("MemAvailable") / 1024.0, 0),
                        w(gpu), w(engines?[2]), w(engines?[1]), w(vram, 0), w(vramAll, 0), w(shared, 0), w(io(a.Io.Read, b.Io.Read), 2), w(io(a.Io.Written, b.Io.Written), 2), files, w(top), hot, string.Join(";", each.Select(x => w(x, 0))),
                        w(Part(a.Cpu["cpu"], b.Cpu["cpu"], 6)), w(Part(a.Cpu["cpu"], b.Cpu["cpu"], 5)), w((b.Switches - a.Switches) / s, 0), w(rate("pgmajfault")), w(rate("pgfault"), 0), w(b.DiskBusyMs - a.DiskBusyMs is long ms ? Math.Min(100, ms / 10.0 / s) : null), b.DiskQueue,
                        w(rate("pswpin")), w(rate("pswpout")), w(rate("pgmajfault")), m("SwapTotal") > 0 ? w(100.0 * (m("SwapTotal") - m("SwapFree")) / m("SwapTotal")) : "", w((m("Cached") + m("Buffers")) / 1024.0, 0), w(m("Dirty") / 1024.0, 0), b.WaitingNow, w((b.Faults - a.Faults) / s, 0), w(b.Status.GetValueOrDefault("VmHWM") / 1024.0, 0), w(shader, 4)));
                    a = b;
                }
            }
            File.WriteAllLines(outFile, lines);
            var stem = outFile.Replace("-telemetry.csv", ""); var busiest = perThread.Where(k => k.Value.Count > 0).OrderByDescending(k => k.Value.Average()).ToList();
            File.WriteAllLines(stem + "-threads.csv", new[] { "thread_id,name,average_pct_of_one_core,highest_pct,seconds_seen" }.Concat(busiest.Select(k => FormattableString.Invariant($"{k.Key},{Quoted(names[k.Key])},{k.Value.Average():0.0},{k.Value.Max():0.0},{k.Value.Count}"))));
            var twelve = busiest.Take(12).ToList(); var rows = new List<string> { "second," + string.Join(",", twelve.Select(k => Quoted(names[k.Key] + " (" + k.Key + ")"))) };
            for (int i = 0; i < twelve.Select(k => k.Value.Count).DefaultIfEmpty(0).Max(); i++) rows.Add((i + 1) + "," + string.Join(",", twelve.Select(k => i < k.Value.Count ? k.Value[i].ToString(U.Inv) : "")));
            File.WriteAllLines(stem + "-threads-by-second.csv", rows);
        }
        static string Quoted(string s) => "\"" + (s ?? "").Replace("\"", "'") + "\"";
        static double? ClockMhz() { var l = Sys.Folders("/sys/devices/system/cpu", "cpu*").Select(d => Sys.Whole(d + "/cpufreq/scaling_cur_freq")).Where(v => v != null).Select(v => v.Value / 1000.0).ToList(); return l.Count > 0 ? l.Average() : (double?)null; }
        static string DiskOf(string folder) { var at = (Sys.Ask("findmnt", $"-no SOURCE -T {U.Quote(folder ?? "/")}") ?? "").Trim().Split('\n')[0]; return LinuxPcFacts.Block(at); }

        // ---- what the threads wait for, ten looks a second ----
        // The kernel tells where a waiting thread sleeps (wchan). Locks of the C++ and Rust kind sleep
        // in a futex, waits for an event in eventfd, a pipe or a poll; a thread without a CPU is told by the scheduler's own count of that time.
        static readonly string[] Groups = { "running", "wanting_a_cpu", "lock", "signal", "idle_no_work", "sleeping", "memory", "inside_windows", "another_program", "other" };   // (the Windows columns, so one reader reads both)
        internal static string Group(char state, string where)
        {
            if (state == 'R') return "running";
            if (state == 'D') return where.Contains("page") || where.Contains("fault") || where.Contains("swap") ? "memory" : "inside_windows";   // (inside the system: a disk or a driver)
            bool In(params string[] names) { foreach (var n in names) if (where.Contains(n)) return true; return false; }
            if (where == "" || where == "0") return "running";   // (it woke between the two looks: the kernel names no place for a thread that is awake)
            if (In("futex")) return "lock";   // (locks and conditions alike, as in Windows' own group)
            if (In("cqring_wait", "wq_worker", "worker_thread")) return "idle_no_work";   // (a worker whose queue is empty: io_uring's)
            if (In("unix_stream", "unix_dgram", "skb_wait", "wait_for_more_packets", "sk_wait", "tcp_recv", "mq_timed")) return "another_program";   // (an answer on a line to another program: the desktop, the sound server)
            if (In("userfault", "folio", "page_", "migration", "mmap_lock")) return "memory";
            if (In("dma_fence", "syncobj", "drm_", "nvidia", "nvkms", "nv_", "os_acquire", "rm_", "uvm_", "amdgpu", "i915", "xe_")) return "inside_windows";   // (a graphics driver)
            if (In("eventfd", "pipe", "poll", "do_wait", "sigtimedwait", "sigwait", "do_select")) return "signal";
            if (In("nanosleep", "pause")) return "sleeping";
            return "other";
        }
        static void Waits(int pid, int seconds, string outFile, Func<bool> stop)
        {
            var seen = new Dictionary<int, Dictionary<string, int>>(); var first = Tasks(pid, true).ToDictionary(t => t.Id); var last = new Dictionary<int, Task>(first); var t0 = Clock(); var end = t0 + TimeSpan.FromSeconds(seconds);
            while (Clock() < end && !stop() && Os.Processes.Alive(pid))
            {
                foreach (var d in Sys.Folders($"/proc/{pid}/task"))
                {
                    var s = Sys.Text(d + "/stat"); if (s == null) continue; int id = int.Parse(Path.GetFileName(d)); char state = s[s.LastIndexOf(')') + 2];
                    if (!seen.TryGetValue(id, out var g)) seen[id] = g = new Dictionary<string, int>(); var k = Group(state, state == 'R' ? "" : Sys.Text(d + "/wchan") ?? ""); g[k] = g.GetValueOrDefault(k) + 1;
                }
                Thread.Sleep(100);
            }
            foreach (var t in Tasks(pid, true)) { last[t.Id] = t; if (!first.ContainsKey(t.Id)) first[t.Id] = new Task { Id = t.Id }; }
            double secs = Math.Max(0.5, (Clock() - t0).TotalSeconds); var rows = new List<string> { "thread_id,name,cpu_seconds,looks,context_switches_per_s," + string.Join(",", Groups.Select(g => g + "_pct")) + ",source" };
            foreach (var k in seen.Where(k => last.ContainsKey(k.Key)).OrderByDescending(k => last[k.Key].CpuS - first[k.Key].CpuS))
            {
                Task a = first[k.Key], b = last[k.Key]; int looks = k.Value.Values.Sum(); double wanted = Math.Min(100, 100 * Math.Max(0, b.WaitedS - a.WaitedS) / secs);
                // (a look cannot tell "on a CPU" from "ready but without one": the scheduler's time splits the two)
                double share(string g) => 100.0 * k.Value.GetValueOrDefault(g) / looks; double run = share("running"), noCpu = Math.Min(run, wanted);
                rows.Add(FormattableString.Invariant($"{k.Key},{Quoted(b.Name)},{b.CpuS - a.CpuS:0.00},{looks},{(b.Switches - a.Switches) / secs:0},") + string.Join(",", Groups.Select(g => (g == "running" ? run - noCpu : g == "wanting_a_cpu" ? noCpu : share(g)).ToString("0.#", U.Inv))) + ",linux");
            }
            File.WriteAllLines(outFile, rows);
        }
    }

    // nvidia-smi's own list of programs on the card, once a second, from one nvidia-smi that stays open.
    sealed class NvidiaByProgram : IDisposable
    {
        readonly Process p; double? busy, mb; DateTime at; readonly object one = new object(); readonly Dictionary<(string Card, string Pid), (double Mb, DateTime At)> each = new(); string card;   // (card: the one the game holds most memory on)
        // (all programs on the game's card together)
        public double? CardUsedMb { get { lock (one) { var now = each.Where(x => x.Key.Card == card && (DateTime.Now - x.Value.At).TotalSeconds < 5).ToList(); return now.Count > 0 ? now.Sum(x => x.Value.Mb) : (double?)null; } } }
        public NvidiaByProgram(int pid)
        {
            var tool = Sys.Program("nvidia-smi"); if (tool == null) return;   // (a package of its own on some systems: its readings stay empty)
            var psi = new ProcessStartInfo(tool, "pmon -s um -d 1") { UseShellExecute = false, RedirectStandardOutput = true }; Sys.EndsWithItsReader(psi); p = Process.Start(psi);
            var told = pid.ToString(); p.OutputDataReceived += (s, e) => { if (e.Data != null) Line(e.Data, told); }; p.BeginOutputReadLine();
        }
        internal NvidiaByProgram() { }   // (for the checks: lines given to it by hand)
        string[] names;
        internal void Line(string line, string pid)
        {
                var f = line.TrimStart('#', ' ').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (line.StartsWith("# gpu")) { names = f; return; }
                int at(string n) => names == null ? -1 : Array.IndexOf(names, n); if (line.StartsWith("#") || at("pid") < 0 || at("fb") < 0 || f.Length < names.Length) return;
                bool held = U.TryD(f[at("fb")], out var used); lock (one) if (held) each[(f[0], f[at("pid")])] = (used, DateTime.Now); if (f[at("pid")] != pid) return;
                // (on a PC with two NVIDIA cards a game has a line for each, with next to nothing on the one it does not draw on)
                lock (one) { if (f[0] != card && card != null && each.TryGetValue((card, pid), out var most) && (DateTime.Now - most.At).TotalSeconds < 5 && most.Mb >= used) return; card = f[0]; this.at = DateTime.Now; busy = at("sm") >= 0 && U.TryD(f[at("sm")], out var b) ? b : 0; mb = at("fb") >= 0 && U.TryD(f[at("fb")], out var m) ? m : (double?)null; }
        }
        public void Now(out double? busyPct, out double? vramMb) { lock (one) { bool fresh = (DateTime.Now - at).TotalSeconds < 5; busyPct = fresh ? busy : null; vramMb = fresh ? mb : null; } }
        public void Dispose() { if (p == null) return; try { p.Kill(); } catch (InvalidOperationException) { } p.Dispose(); }
    }

    sealed class LinuxGameMeter : IGameMeter
    {
        internal struct Io { public bool Ok; public ulong Read, Written; }
        // (rchar: every byte it asked to read, from the disk or from memory, as Windows counts them. Written: write_bytes is what goes to a
        // file on a disk; wchar also counts every picture a program sends to the screen through a socket, and is taken only where the
        // Lab's drive is run by a program (FUSE, as ntfs-3g): the system counts nothing as written by the game there)
        static readonly Lazy<string> WrittenIn = new Lazy<string>(() => { try { return new DriveInfo(Lab.Root).DriveFormat.StartsWith("fuse") ? "wchar" : "write_bytes"; } catch (IOException) { return "write_bytes"; } });
        internal static Io IoOf(int pid) { var n = Sys.Numbers($"/proc/{pid}/io"); return new Io { Ok = n.ContainsKey("rchar"), Read = (ulong)n.GetValueOrDefault("rchar"), Written = (ulong)n.GetValueOrDefault(WrittenIn.Value) }; }
        readonly ICards cards; NvidiaByProgram smi; int smiPid; LinuxCards.Use drm; DateTime drmAt;
        public LinuxGameMeter(ICards cards) { this.cards = cards; }
        public bool Used(int pid, out GameUse use)
        {
            use = default(GameUse); var io = IoOf(pid); var s = Sys.Text($"/proc/{pid}/stat"); if (s == null || !io.Ok) return false;
            var f = s.Substring(s.LastIndexOf(')') + 2).Split(' '); use = new GameUse { CpuTicks = (long.Parse(f[11]) + long.Parse(f[12])) * 100000, ReadBytes = io.Read, WriteBytes = io.Written }; return true;
        }
        void Smi(int pid, out double? busy, out double? mb) { if (smi == null || smiPid != pid) { smi?.Dispose(); smi = new NvidiaByProgram(pid); smiPid = pid; } smi.Now(out busy, out mb); }
        public double GpuBusy(int pid)
        {
            var c = cards.Main(); if (c == null) return 0; if (LinuxCards.ByNvidia(c)) { Smi(pid, out var b, out _); return b ?? 0; }
            var now = LinuxCards.Drm(pid, c); double s = (DateTime.Now - drmAt).TotalSeconds, pct = drmAt == default(DateTime) || drm == null ? 0 : LinuxCards.Busy(drm, now, s); drm = now; drmAt = DateTime.Now; return pct;
        }
        public double VramMb(int pid) { var c = cards.Main(); if (c == null) return 0; if (!LinuxCards.ByNvidia(c)) return LinuxCards.Drm(pid, c).Mb ?? 0; Smi(pid, out _, out var mb); return mb ?? 0; }
        Dictionary<string, (double busy, double all)> cpusBefore;
        public double[] CpuLoads()
        {
            // ("cpu0 user nice system idle iowait irq softirq steal", in ticks since the start)
            var now = Sys.Lines("/proc/stat").Select(l => l.Split(' ')).Where(f => f[0].StartsWith("cpu") && f[0].Length > 3).ToDictionary(f => f[0], f => { var v = f.Skip(1).Take(8).Select(double.Parse).ToArray(); return (v.Sum() - v[3] - v[4], v.Sum()); });
            var before = cpusBefore; cpusBefore = now; if (before == null) return null;
            return now.Where(c => before.ContainsKey(c.Key)).Select(c => { var b = before[c.Key]; double all = c.Value.Item2 - b.all; return all > 0 ? Math.Min(100, Math.Max(0, 100 * (c.Value.Item1 - b.busy) / all)) : 0; }).ToArray();
        }
        public void Dispose() { smi?.Dispose(); smi = null; }
    }
}
