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
        class Th { public string Name = ""; public double Last = -1, Sum, Max; public int Seen; public List<double> BySec = new List<double>(); }

        static PerformanceCounter Ctr(string cat, string name, string inst) { try { var c = new PerformanceCounter(cat, name, inst, true); c.NextValue(); return c; } catch { return null; } }
        static double? V(PerformanceCounter c) { if (c == null) return null; try { return c.NextValue(); } catch { return null; } }
        static string[] Instances(string cat) { try { return new PerformanceCounterCategory(cat).GetInstanceNames(); } catch { return new string[0]; } }

        public static Thread Start(int gamePid, int seconds, string outFile, Func<bool> stop)
        {
            var t = new Thread(() => { try { Record(gamePid, seconds, outFile, stop); } catch { } }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.Start(); return t;
        }
        static void Record(int gamePid, int seconds, string outFile, Func<bool> stop)
        {
            // (Busy time, not "Processor Utility": that one is scaled by the turbo clock and reads 100% on a CPU that is three quarters busy.)
            var cpuTotU = Ctr("Processor Information", "% Processor Time", "_Total");
            var cpuPerf = Ctr("Processor Information", "% Processor Performance", "_Total");
            var cpuFreq = Ctr("Processor Information", "Processor Frequency", "_Total");
            var perCpu = Instances("Processor Information").Where(n => !n.Contains("_Total")).Select(n => Ctr("Processor Information", "% Processor Time", n)).Where(c => c != null).ToList();
            var memFree = Ctr("Memory", "Available MBytes", "");
            var dpc = Ctr("Processor Information", "% DPC Time", "_Total"); var intr = Ctr("Processor Information", "% Interrupt Time", "_Total");
            var ctx = Ctr("System", "Context Switches/sec", ""); var hardFaults = Ctr("Memory", "Pages/sec", ""); var softFaults = Ctr("Memory", "Page Faults/sec", "");
            var disk = Ctr("PhysicalDisk", "% Disk Time", "_Total"); var diskQ = Ctr("PhysicalDisk", "Current Disk Queue Length", "_Total");
            var ths = new Dictionary<int, Th>(); IO_COUNTERS io0 = new IO_COUNTERS(); bool ioOk = false;
            var tag = $"pid_{gamePid}_";
            var gpuEng = new Dictionary<string, PerformanceCounter>(); var gpuMem = new Dictionary<string, PerformanceCounter[]>();
            Action refreshGpu = () =>
            {
                foreach (var n in Instances("GPU Engine")) if (n.StartsWith(tag) && !gpuEng.ContainsKey(n)) { var c = Ctr("GPU Engine", "Utilization Percentage", n); if (c != null) gpuEng[n] = c; }
                foreach (var n in Instances("GPU Process Memory")) if (n.StartsWith(tag) && !gpuMem.ContainsKey(n)) gpuMem[n] = new[] { Ctr("GPU Process Memory", "Dedicated Usage", n), Ctr("GPU Process Memory", "Shared Usage", n) };
            };
            var adMem = Instances("GPU Adapter Memory").Select(n => Ctr("GPU Adapter Memory", "Dedicated Usage", n)).Where(c => c != null).ToList();
            refreshGpu();
            Process game = null; try { game = Process.GetProcessById(gamePid); } catch { }
            var lines = new List<string> { "time_s,cpu_use_pct,cpu_busiest_logical_cpu_pct,cpu_clock_pct_of_base,cpu_clock_mhz,game_cpu_pct_of_one_core,game_threads,game_ram_mb,ram_free_mb,gpu_3d_pct,gpu_copy_pct,gpu_compute_pct,game_vram_mb,vram_used_mb,game_shared_gpu_mb,game_disk_read_mb_s,game_disk_write_mb_s,game_handles,game_busiest_thread_pct,game_threads_over_50pct,cpu_each_logical_pct,cpu_dpc_pct,cpu_interrupt_pct,context_switches_per_s,hard_page_faults_per_s,page_faults_per_s,disk_busy_pct,disk_queue" };
            try { ioOk = GetProcessIoCounters(game.Handle, out io0); } catch { }
            Func<double?> gameCpuS = () => { try { game.Refresh(); return game.TotalProcessorTime.TotalSeconds; } catch { return null; } };
            var t0 = DateTime.Now; var lastCpu = gameCpuS(); var lastT = t0; var lastT2 = t0;
            for (int i = 1; i <= seconds && !stop(); i++)
            {
                var wait = (t0.AddSeconds(i) - DateTime.Now).TotalMilliseconds; if (wait > 0) Thread.Sleep((int)wait);
                if (!LabProc.Alive(gamePid)) break;
                if (i % 10 == 0) refreshGpu();
                var now = DateTime.Now; var cpuNow = gameCpuS();
                double? gameCpu = cpuNow != null && lastCpu != null ? 100 * (cpuNow - lastCpu) / Math.Max(0.001, (now - lastT).TotalSeconds) : null; lastCpu = cpuNow; lastT = now;
                Func<string, double> eng = ty => Math.Min(100, gpuEng.Where(k => k.Key.EndsWith("engtype_" + ty)).Sum(k => V(k.Value) ?? 0));
                double ded = 0, sh = 0; foreach (var k in gpuMem.Values) { ded += V(k[0]) ?? 0; sh += V(k[1]) ?? 0; }
                var perf = V(cpuPerf); var freq = V(cpuFreq);
                double? busiest = null; var each = new List<string>(); foreach (var c in perCpu) { var v = V(c); if (v != null && (busiest == null || v > busiest)) busiest = v; each.Add(v == null ? "" : Math.Round(Math.Min(100, v.Value)).ToString(U.Inv)); }
                double? vram = null; foreach (var c in adMem) { var v = V(c); if (v != null && (vram == null || v > vram)) vram = v; }
                int? threads = null; double? ram = null; try { threads = game.Threads.Count; ram = Math.Round(game.PrivateMemorySize64 / 1048576.0); } catch { }
                // Each of the game's threads: its share of one core this second (which thread holds the frames back).
                double el = Math.Max(0.001, (now - lastT2).TotalSeconds); lastT2 = now; double topTh = 0; int hot = 0; int? handles = null;
                try
                {
                    handles = game.HandleCount;
                    foreach (ProcessThread pt in game.Threads)
                    {
                        double cpu; try { cpu = pt.TotalProcessorTime.TotalSeconds; } catch { continue; }
                        Th th; if (!ths.TryGetValue(pt.Id, out th)) { th = new Th(); ths[pt.Id] = th; }
                        if (th.Name == "" && th.Seen < 3) th.Name = ThreadName(pt.Id);
                        if (th.Last >= 0) { double pc = Math.Max(0, 100 * (cpu - th.Last) / el); th.Sum += pc; th.Max = Math.Max(th.Max, pc); th.BySec.Add(Math.Round(pc, 1)); if (pc > topTh) topTh = pc; if (pc >= 50) hot++; }
                        th.Last = cpu; th.Seen++;
                    }
                }
                catch { }
                double? rd = null, wr = null; IO_COUNTERS io1;
                try { if (ioOk && GetProcessIoCounters(game.Handle, out io1)) { rd = Math.Round((io1.ReadBytes - io0.ReadBytes) / 1048576.0 / el, 2); wr = Math.Round((io1.WriteBytes - io0.WriteBytes) / 1048576.0 / el, 2); io0 = io1; } } catch { }
                var extra = string.Join(",", new[] { rd, wr, handles, R1(topTh), hot }.Select(x => x == null ? "" : x.Value.ToString(U.Inv))) + "," + string.Join(";", each) + ","
                    + string.Join(",", new[] { R1(V(dpc)), R1(V(intr)), R0(V(ctx)), R1(V(hardFaults)), R0(V(softFaults)), R1(Cap(V(disk))), R1(V(diskQ)) }.Select(x => x == null ? "" : x.Value.ToString(U.Inv)));
                var row = new double?[] {
                    Math.Round((now - t0).TotalSeconds, 1), R1(Cap(V(cpuTotU))), R1(Cap(busiest)), R1(perf), perf > 0 && freq > 0 ? Math.Round(freq.Value * perf.Value / 100) : (double?)null,
                    R1(gameCpu), threads, ram, V(memFree), R1(eng("3D")), R1(eng("Copy")), R1(eng("Compute")),
                    Math.Round(ded / 1048576), vram != null ? Math.Round(vram.Value / 1048576) : (double?)null, Math.Round(sh / 1048576) };
                lines.Add(string.Join(",", row.Select(x => x == null ? "" : x.Value.ToString(U.Inv))) + "," + extra);
            }
            File.WriteAllLines(outFile, lines);
            // The game's threads over the timed seconds: <run>-threads.csv (each thread) and
            // <run>-threads-by-second.csv (the twelve busiest, second by second).
            try
            {
                var baseName = outFile.Replace("-telemetry.csv", "");
                var busy = ths.Where(k => k.Value.BySec.Count > 0).OrderByDescending(k => k.Value.Sum / k.Value.BySec.Count).ToList();
                Func<string, string> q = s => "\"" + (s ?? "").Replace("\"", "'") + "\"";
                File.WriteAllLines(baseName + "-threads.csv", new[] { "thread_id,name,average_pct_of_one_core,highest_pct,seconds_seen" }.Concat(busy.Select(k => $"{k.Key},{q(k.Value.Name)},{(k.Value.Sum / k.Value.BySec.Count).ToString("0.0", U.Inv)},{k.Value.Max.ToString("0.0", U.Inv)},{k.Value.BySec.Count}")));
                var top = busy.Take(12).ToList(); int rowsN = top.Count > 0 ? top.Max(k => k.Value.BySec.Count) : 0; var bs = new List<string> { "second," + string.Join(",", top.Select(k => q(k.Value.Name != "" ? k.Value.Name + " (" + k.Key + ")" : "thread " + k.Key))) };
                for (int i = 0; i < rowsN; i++) bs.Add((i + 1) + "," + string.Join(",", top.Select(k => i < k.Value.BySec.Count ? k.Value.BySec[i].ToString(U.Inv) : "")));
                File.WriteAllLines(baseName + "-threads-by-second.csv", bs);
            }
            catch { }
        }
        static double? Cap(double? v) => v == null ? (double?)null : Math.Min(100, v.Value);
        static double? R0(double? v) => v == null ? (double?)null : Math.Round(v.Value);
        static double? R1(double? v) => v == null ? (double?)null : Math.Round(v.Value, 1);
    }
}
