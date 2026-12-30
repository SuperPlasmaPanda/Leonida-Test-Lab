// What the PC does while a run is timed, once a second, from Windows' own performance counters (any
// CPU, any graphics card; nothing loaded into the game): <run>-telemetry.csv.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ltl
{
    public static class PcCounters
    {
        [DllImport("kernel32.dll")] static extern IntPtr OpenThread(int access, bool inherit, int tid);
        [DllImport("kernel32.dll")] static extern int GetThreadDescription(IntPtr h, out IntPtr text);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct IO_COUNTERS { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
        [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr h, out IO_COUNTERS io);
        // The name a thread gave itself (the translation layers name theirs), or "".
        static string ThreadName(int tid)
        {
            var h = OpenThread(0x0800, false, tid); if (h == IntPtr.Zero) return "";
            try { IntPtr p; if (GetThreadDescription(h, out p) < 0 || p == IntPtr.Zero) return ""; try { return Marshal.PtrToStringUni(p) ?? ""; } finally { LocalFree(p); } }
            catch { return ""; } finally { CloseHandle(h); }
        }
        internal static List<GameThread> Threads(int pid)
        {
            var all = new List<GameThread>();
            using (var game = Process.GetProcessById(pid)) foreach (ProcessThread t in game.Threads)
                try { all.Add(new GameThread { Id = t.Id, CpuS = t.TotalProcessorTime.TotalSeconds, Name = ThreadName(t.Id) }); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (it ended meanwhile)
            return all;
        }
        // The whole PC at one moment, from Windows' own counters (null: not told).
        sealed class PcNow { public double? Cpu, Speed, Mhz, Dpc, Interrupts, Free, Pages, Faults, PagesIn, PagesOut, PageReads, Standby, Modified, Switches, Queue, PageFile, Disk, DiskQueue; public List<double?> Each; }
        class Th { public string Name = ""; public double Last = -1; public int Asked; }


        // The game's own dedicated video memory (MB), from Windows' GPU counters: the same for every engine.
        // A start screen holds 1-2 GB; the world several GB. -1 when Windows has no counter for the game.
        public static double GameVramMb(int gamePid)
        {
            var tag = $"pid_{gamePid}_"; var held = GpuCounters.Bytes("GPU Process Memory", "Dedicated Usage", n => n.StartsWith(tag));
            return held.Count > 0 ? held.Values.Sum() / 1048576.0 : -1;
        }

        // The game's busiest graphics engine, % (Windows' GPU Engine counters, summed per engine type, highest type).
        // A start screen or a compile screen keeps the card nearly idle; the world keeps it busy. Call every few
        // seconds with the same engines (rates need two readings; the first call gives 0).
        public static double GameGpuBusy(int gamePid, GpuEngines keep)
        {
            var tag = $"pid_{gamePid}_";
            var byType = new Dictionary<string, double>();
            foreach (var kv in keep.Read(n => n.StartsWith(tag))) { var v = kv.Value; var m = System.Text.RegularExpressions.Regex.Match(kv.Key, @"engtype_(\w+)"); var t = m.Success ? m.Groups[1].Value : "?"; byType[t] = (byType.TryGetValue(t, out var s) ? s : 0) + v; }
            return byType.Count == 0 ? 0 : byType.Values.Max();
        }

        // An engine counter's kind: "..._engtype_3D". A card with several compute engines numbers them ("Compute_0" on NVIDIA,
        // "Compute 0" on AMD).
        internal static bool EngineIs(string instance, string kind) => System.Text.RegularExpressions.Regex.IsMatch(instance, "engtype_" + kind + @"([_ ]\d+)?$");
        public static Thread Start(int gamePid, int seconds, string outFile, Func<bool> stop, Func<long> shaderBytes = null)
        {
            var t = new Thread(() => { try { Record(gamePid, seconds, outFile, stop, shaderBytes); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.Start(); return t;
        }
        static void Record(int gamePid, int seconds, string outFile, Func<bool> stop, Func<long> shaderBytes)
        {
            long sb0 = shaderBytes?.Invoke() ?? -1;
            // (Busy time, not "Processor Utility": that one is scaled by the turbo clock and reads 100% on a CPU that is three quarters busy.)
            var kinds = new KindsOfCounters(); uint pf0 = 0; bool pfOk = false;
            double? Cpu(string counter, string which = "_Total") => kinds.Value("Processor Information", counter, which);
            var cpus = kinds.Instances("Processor Information", "% Processor Time").Where(n => !n.Contains("_Total")).ToList();
            void Whole(PcNow n)
            {
                kinds.Again();
                n.Cpu = Cpu("% Processor Time"); n.Speed = Cpu("% Processor Performance"); n.Mhz = Cpu("Processor Frequency"); n.Dpc = Cpu("% DPC Time"); n.Interrupts = Cpu("% Interrupt Time"); n.Each = cpus.Select(c => Cpu("% Processor Time", c)).ToList();
                n.Free = kinds.Value("Memory", "Available MBytes"); n.Pages = kinds.Value("Memory", "Pages/sec"); n.Faults = kinds.Value("Memory", "Page Faults/sec"); n.PagesIn = kinds.Value("Memory", "Pages Input/sec"); n.PagesOut = kinds.Value("Memory", "Pages Output/sec"); n.PageReads = kinds.Value("Memory", "Page Reads/sec");
                n.Standby = new[] { "Standby Cache Normal Priority Bytes", "Standby Cache Reserve Bytes", "Standby Cache Core Bytes" }.Select(c => kinds.Value("Memory", c)).Aggregate((double?)null, (sum, v) => v == null ? sum : (sum ?? 0) + v); n.Modified = kinds.Value("Memory", "Modified Page List Bytes");
                n.Switches = kinds.Value("System", "Context Switches/sec"); n.Queue = kinds.Value("System", "Processor Queue Length"); n.PageFile = kinds.Value("Paging File", "% Usage", "_Total");
                n.Disk = kinds.Value("PhysicalDisk", "% Disk Time", "_Total"); n.DiskQueue = kinds.Value("PhysicalDisk", "Current Disk Queue Length", "_Total");
            }
            Whole(new PcNow());   // (what the first second counts from)
            var ths = new Dictionary<int, Th>(); var use = new GameThreads(); IO_COUNTERS io0 = new IO_COUNTERS(); bool ioOk = false;
            var tag = $"pid_{gamePid}_";
            // (only the card the game draws on: on a PC with two cards, the other's engines and memory are not the game's)
            List<string> luids = null; try { luids = Gpu.GameCard(gamePid)?.Luids; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            Func<string, bool> mine = n => luids == null || luids.Count == 0 || luids.Any(l => n.IndexOf(l, StringComparison.OrdinalIgnoreCase) >= 0);
            Func<string, bool> games = n => n.StartsWith(tag) && mine(n); var gpuEng = new GpuEngines(); gpuEng.Read(games);
            using var game = TryGetProcess(gamePid);
            var lines = new List<string> { "time_s,cpu_use_pct,cpu_busiest_logical_cpu_pct,cpu_clock_pct_of_base,cpu_clock_mhz,game_cpu_pct_of_one_core,game_threads,game_ram_mb,ram_free_mb,gpu_3d_pct,gpu_copy_pct,gpu_compute_pct,game_vram_mb,vram_used_mb,game_shared_gpu_mb,game_disk_read_mb_s,game_disk_write_mb_s,game_handles,game_busiest_thread_pct,game_threads_over_50pct,cpu_each_logical_pct,cpu_dpc_pct,cpu_interrupt_pct,context_switches_per_s,hard_page_faults_per_s,page_faults_per_s,disk_busy_pct,disk_queue,pages_read_from_disk_per_s,pages_written_to_page_file_per_s,disk_reads_for_paging_per_s,page_file_use_pct,standby_cache_mb,modified_pages_mb,threads_waiting_for_a_cpu,game_page_faults_per_s,game_peak_in_ram_mb,game_shader_write_mb_s" };
            try { PMC c0; if (GetProcessMemoryInfo(game.Handle, out c0, Marshal.SizeOf(typeof(PMC)))) { pf0 = c0.PageFaultCount; pfOk = true; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            try { ioOk = GetProcessIoCounters(game.Handle, out io0); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            Func<double?> gameCpuS = () => { try { game.Refresh(); return game.TotalProcessorTime.TotalSeconds; } catch { return null; } };
            var ran = Stopwatch.StartNew(); double lastT = 0, lastT2 = 0; var lastCpu = gameCpuS();   // (seconds since the start; never the PC's clock: summer time moves it by an hour)
            for (int i = 1; i <= seconds && !stop(); i++)
            {
                var wait = i * 1000.0 - ran.Elapsed.TotalMilliseconds; if (wait > 0) Thread.Sleep((int)wait);
                if (!LabProc.Alive(gamePid)) break;
                var now = ran.Elapsed.TotalSeconds; var cpuNow = gameCpuS();
                double? gameCpu = cpuNow != null && lastCpu != null ? 100 * (cpuNow - lastCpu) / Math.Max(0.001, now - lastT) : null; lastCpu = cpuNow; lastT = now;
                var engNow = gpuEng.Read(games); Func<string, double> eng = ty => Math.Min(100, engNow.Where(k => EngineIs(k.Key, ty)).Sum(k => k.Value));
                double ded = 0, sh = 0; foreach (var k in GpuCounters.Memory(games).Values) { ded += k.Dedicated; sh += k.Shared; }
                var all = new PcNow(); Whole(all); var perf = all.Speed; var freq = all.Mhz;
                double? busiest = null; var each = new List<string>(); foreach (var v in all.Each) { if (v != null && (busiest == null || v > busiest)) busiest = v; each.Add(v == null ? "" : Math.Round(Math.Min(100, v.Value)).ToString(U.Inv)); }
                double? vram = null; foreach (var v in GpuCounters.Bytes("GPU Adapter Memory", "Dedicated Usage", mine).Values) if (vram == null || v > vram) vram = v;
                int? threads = null; double? ram = null; try { threads = game.Threads.Count; ram = Math.Round(game.PrivateMemorySize64 / 1048576.0); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                // Each of the game's threads: its share of one core this second (which thread holds the frames back).
                double el = Math.Max(0.001, now - lastT2); lastT2 = now; double topTh = 0; int hot = 0; int? handles = null;
                try
                {
                    handles = game.HandleCount;
                    foreach (ProcessThread pt in game.Threads)
                    {
                        double cpu; try { cpu = pt.TotalProcessorTime.TotalSeconds; } catch { continue; }
                        Th th; if (!ths.TryGetValue(pt.Id, out th)) { th = new Th(); ths[pt.Id] = th; }
                        if (th.Name == "" && th.Asked++ < 3) th.Name = ThreadName(pt.Id);
                        if (th.Last >= 0) { double pc = Math.Max(0, 100 * (cpu - th.Last) / el); use.Add(lines.Count - 1, pt.Id, th.Name, pc); if (pc > topTh) topTh = pc; if (pc >= 50) hot++; }
                        th.Last = cpu;
                    }
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                double? rd = null, wr = null, shd = null; IO_COUNTERS io1;
                long sb1 = shaderBytes?.Invoke() ?? -1; if (sb0 >= 0 && sb1 >= 0) shd = Math.Round((sb1 - sb0) / 1048576.0 / el, 4); sb0 = sb1;
                try { if (ioOk && GetProcessIoCounters(game.Handle, out io1)) { rd = Math.Round((io1.ReadBytes - io0.ReadBytes) / 1048576.0 / el, 2); wr = Math.Round((io1.WriteBytes - io0.WriteBytes) / 1048576.0 / el, 2); io0 = io1; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                var extra = string.Join(",", new[] { rd, wr, handles, R1(topTh), hot }.Select(x => x == null ? "" : x.Value.ToString(U.Inv))) + "," + string.Join(";", each) + ","
                    + string.Join(",", new[] { R1(all.Dpc), R1(all.Interrupts), R0(all.Switches), R1(all.Pages), R0(all.Faults), R1(Cap(all.Disk)), R1(all.DiskQueue) }.Select(x => x == null ? "" : x.Value.ToString(U.Inv)));
                var row = new double?[] {
                    Math.Round(now, 1), R1(Cap(all.Cpu)), R1(Cap(busiest)), R1(perf), perf > 0 && freq > 0 ? Math.Round(freq.Value * perf.Value / 100) : (double?)null,
                    R1(gameCpu), threads, ram, all.Free, R1(eng("3D")), R1(eng("Copy")), R1(eng("Compute")),
                    Math.Round(ded / 1048576), vram != null ? Math.Round(vram.Value / 1048576) : (double?)null, Math.Round(sh / 1048576) };
                double? gpf = null, gpeak = null; try { PMC c1; if (pfOk && GetProcessMemoryInfo(game.Handle, out c1, Marshal.SizeOf(typeof(PMC)))) { gpf = Math.Round((c1.PageFaultCount - pf0) / el); pf0 = c1.PageFaultCount; gpeak = Math.Round((double)c1.PeakWorkingSetSize / 1048576); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                var more = string.Join(",", new[] { R1(all.PagesIn), R1(all.PagesOut), R1(all.PageReads), R1(all.PageFile), R0(all.Standby / 1048576), R0(all.Modified / 1048576), R0(all.Queue), gpf, gpeak }.Select(x => x == null ? "" : x.Value.ToString(U.Inv)));
                lines.Add(string.Join(",", row.Select(x => x == null ? "" : x.Value.ToString(U.Inv))) + "," + extra + "," + more + "," + (shd == null ? "" : shd.Value.ToString(U.Inv)));
            }
            File.WriteAllLines(outFile, lines);
            try { use.Save(outFile.Replace("-telemetry.csv", "")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
        static Process TryGetProcess(int pid) { try { return Process.GetProcessById(pid); } catch (Exception skipped) { Diagnostics.Skipped(skipped); return null; } }
        [StructLayout(LayoutKind.Sequential)] struct PMC { public uint cb, PageFaultCount; public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage; }
        [DllImport("psapi.dll")] static extern bool GetProcessMemoryInfo(IntPtr h, out PMC c, int cb);

        // What each of the game's threads is doing, looked at about ten times a second while the frames are timed:
        // running, ready (wants a CPU and has none), or waiting, and for what. <run>-thread-waits.csv.
        // Windows tells this for any program without anything being loaded into it.
        public static Thread StartWaits(int gamePid, int seconds, string outFile, Func<bool> stop)
        {
            var t = new Thread(() => { try { Waits(gamePid, seconds, outFile, stop); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.Start(); return t;
        }
        // Windows' own record of every thread (NtQuerySystemInformation): its state, the exact reason it waits, and its
        // context switches. .NET's thread list folds the newer wait reasons into "Unknown", so the raw record is read.
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
        class NtThread { public int Id, State, Reason; public uint Switches; public long CpuTicks; }
        static IntPtr ntBuf = IntPtr.Zero; static int ntLen = 0; static readonly object ntGate = new object();
        // (one at a time: a skipped test's last look and the next test's first share the memory, and one may have to make it anew)
        static List<NtThread> NtThreads(int pid) { lock (ntGate) return NtThreadsNow(pid); }
        static List<NtThread> NtThreadsNow(int pid)
        {
            if (IntPtr.Size != 8) return null;
            for (int tries = 0; tries < 4; tries++)
            {
                if (ntBuf == IntPtr.Zero) { ntLen = Math.Max(ntLen, 1 << 20); ntBuf = Marshal.AllocHGlobal(ntLen); }
                int need; int st = NtQuerySystemInformation(5, ntBuf, ntLen, out need);
                if (st == unchecked((int)0xC0000004)) { Marshal.FreeHGlobal(ntBuf); ntBuf = IntPtr.Zero; ntLen = need + (1 << 18); continue; }
                if (st != 0) return null;
                long at = 0;
                while (true)
                {
                    IntPtr p = new IntPtr(ntBuf.ToInt64() + at); int next = Marshal.ReadInt32(p, 0), n = Marshal.ReadInt32(p, 4); long upid = Marshal.ReadInt64(p, 0x50);
                    if (upid == pid)
                    {
                        var l = new List<NtThread>(n);
                        for (int k = 0; k < n; k++)
                        {
                            IntPtr t = new IntPtr(p.ToInt64() + 0x100 + k * 0x50);
                            if (Marshal.ReadInt64(t, 0x28) != pid) return null;   // (the layout is not the one expected: the caller falls back)
                            l.Add(new NtThread { CpuTicks = Marshal.ReadInt64(t, 0) + Marshal.ReadInt64(t, 8), Id = (int)Marshal.ReadInt64(t, 0x30), Switches = (uint)Marshal.ReadInt32(t, 0x40), State = Marshal.ReadInt32(t, 0x44), Reason = Marshal.ReadInt32(t, 0x48) });
                        }
                        return l;
                    }
                    if (next == 0) return new List<NtThread>(); at += next;
                }
            }
            return null;
        }
        // What a thread was doing at one look, in plain groups.
        static string WaitGroup(int state, int reason)
        {
            if (state == 2) return "running";
            if (state == 1 || state == 3 || state == 7) return "wanting_a_cpu";
            if (state != 5) return "other";
            switch (reason)
            {
                case 30: case 31: case 32: case 33: case 38: return "wanting_a_cpu";                                 // pushed off its CPU, or gave it up
                case 37: case 21: case 27: case 28: case 29: case 34: case 35: return "lock";                        // a lock or condition held by another thread (Rust and C++ locks)
                case 6: case 13: return "signal";                                                                    // an event, semaphore or thread it asked to wait for
                case 15: return "idle_no_work";                                                                      // a worker with nothing queued
                case 4: case 11: return "sleeping";
                case 1: case 2: case 3: case 8: case 9: case 10: case 18: case 19: case 39: return "memory";         // a page from disk, a free page, memory bookkeeping
                case 0: case 7: case 26: case 25: return "inside_windows";                                           // a wait inside Windows itself (disk, a driver)
                case 16: case 17: return "another_program";
                default: return "other";
            }
        }
        static readonly string[] WaitCols = { "running", "wanting_a_cpu", "lock", "signal", "idle_no_work", "sleeping", "memory", "inside_windows", "another_program", "other" };

        static void Waits(int gamePid, int seconds, string outFile, Func<bool> stop)
        {
            var count = new Dictionary<int, Dictionary<string, int>>(); var names = new Dictionary<int, string>(); var cpu = new Dictionary<int, long[]>(); var sw = new Dictionary<int, uint[]>();
            int samples = 0; var ran = Stopwatch.StartNew(); bool exact = true;
            // (the layout is checked once against .NET's own thread list)
            try { var probe = NtThreads(gamePid); var ids = new HashSet<int>(); using (var p = Process.GetProcessById(gamePid)) foreach (ProcessThread pt in p.Threads) ids.Add(pt.Id); exact = probe != null && probe.Count > 0 && probe.Count(x => ids.Contains(x.Id)) >= probe.Count * 0.8; } catch { exact = false; }
            while (ran.Elapsed.TotalSeconds < seconds && !stop())
            {
                if (!LabProc.Alive(gamePid)) break;
                var list = exact ? NtThreads(gamePid) : null;
                if (list == null)
                {
                    // Fallback: .NET's list (newer wait reasons come out as "other").
                    list = new List<NtThread>();
                    try { using (var p = Process.GetProcessById(gamePid)) foreach (ProcessThread pt in p.Threads) { try { var s0 = pt.ThreadState; int st = s0 == System.Diagnostics.ThreadState.Running ? 2 : s0 == System.Diagnostics.ThreadState.Wait ? 5 : s0 == System.Diagnostics.ThreadState.Ready || s0 == System.Diagnostics.ThreadState.Standby ? 1 : 0; int rs = 99; if (st == 5) { var wr = pt.WaitReason; rs = wr == ThreadWaitReason.UserRequest ? 6 : wr == ThreadWaitReason.Executive ? 0 : wr == ThreadWaitReason.PageIn ? 2 : wr == ThreadWaitReason.FreePage ? 1 : wr == ThreadWaitReason.ExecutionDelay ? 4 : wr == ThreadWaitReason.VirtualMemory ? 18 : 99; } list.Add(new NtThread { Id = pt.Id, State = st, Reason = rs, CpuTicks = pt.TotalProcessorTime.Ticks }); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } } catch { break; }
                }
                samples++;
                foreach (var t in list)
                {
                    Dictionary<string, int> d; if (!count.TryGetValue(t.Id, out d)) { count[t.Id] = d = new Dictionary<string, int>(); names[t.Id] = ThreadName(t.Id); }
                    var key = WaitGroup(t.State, t.Reason); int n; d.TryGetValue(key, out n); d[key] = n + 1;
                    long[] a; if (!cpu.TryGetValue(t.Id, out a)) cpu[t.Id] = new[] { t.CpuTicks, t.CpuTicks }; else a[1] = t.CpuTicks;
                    uint[] b; if (!sw.TryGetValue(t.Id, out b)) sw[t.Id] = new[] { t.Switches, t.Switches }; else b[1] = t.Switches;
                }
                Thread.Sleep(100);
            }
            double secs = Math.Max(0.5, ran.Elapsed.TotalSeconds);
            Func<string, string> q = x => "\"" + (x ?? "").Replace("\"", "'") + "\"";
            var rows = new List<string> { "thread_id,name,cpu_seconds,looks,context_switches_per_s," + string.Join(",", WaitCols.Select(k => k + "_pct")) + ",source" };
            foreach (var k in count.OrderByDescending(k => cpu.ContainsKey(k.Key) ? cpu[k.Key][1] - cpu[k.Key][0] : 0))
            {
                int tot = k.Value.Values.Sum(); if (tot == 0) continue;
                rows.Add($"{k.Key},{q(names[k.Key])},{((cpu[k.Key][1] - cpu[k.Key][0]) / 1e7).ToString("0.00", U.Inv)},{tot},{(exact ? ((sw[k.Key][1] - sw[k.Key][0]) / secs).ToString("0", U.Inv) : "")}," + string.Join(",", WaitCols.Select(x => { int n; k.Value.TryGetValue(x, out n); return (100.0 * n / tot).ToString("0.#", U.Inv); })) + "," + (exact ? "exact" : "approximate"));
            }
            File.WriteAllLines(outFile, rows);
        }
        static double? Cap(double? v) => v == null ? (double?)null : Math.Min(100, v.Value);
        static double? R0(double? v) => v == null ? (double?)null : Math.Round(v.Value);
        static double? R1(double? v) => v == null ? (double?)null : Math.Round(v.Value, 1);
    }
}
