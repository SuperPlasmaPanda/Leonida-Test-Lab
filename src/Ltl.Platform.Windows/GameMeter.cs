// What a running game uses, read from outside: its processor time and disk bytes (two cheap calls on its process), and
// the card's work and memory from Windows' counters.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ltl
{
    public sealed class WindowsGameCounters : IGameCounters
    {
        public IGameMeter Meter() => new WindowsGameMeter();
        public Thread Record(int pid, int seconds, string outFile, Func<bool> stop, Func<long> shaderBytes) => PcCounters.Start(pid, seconds, outFile, stop, shaderBytes);
        public Thread RecordWaits(int pid, int seconds, string outFile, Func<bool> stop) => PcCounters.StartWaits(pid, seconds, outFile, stop);
    }

    sealed class WindowsGameMeter : IGameMeter
    {
        [StructLayout(LayoutKind.Sequential)] struct IO { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr h, out IO io);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long create, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        readonly Dictionary<string, PerformanceCounter> gpu = new Dictionary<string, PerformanceCounter>();
        public bool Used(int pid, out GameUse use)
        {
            use = default(GameUse);
            var h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return false;
            try
            {
                if (!GetProcessTimes(h, out _, out _, out var k, out var u) || !GetProcessIoCounters(h, out var io)) return false;
                use = new GameUse { CpuTicks = k + u, ReadBytes = io.ReadBytes, WriteBytes = io.WriteBytes }; return true;
            }
            finally { CloseHandle(h); }
        }
        public double GpuBusy(int pid) => PcCounters.GameGpuBusy(pid, gpu);
        public double VramMb(int pid) => PcCounters.GameVramMb(pid);
        // (Windows' own counters)
        readonly List<PerformanceCounter> cpus = new List<PerformanceCounter>();
        public double[] CpuLoads()
        {
            try
            {
                if (cpus.Count == 0) for (int i = 0; i < Environment.ProcessorCount; i++) { var pc = new PerformanceCounter("Processor", "% Processor Time", i.ToString()); pc.NextValue(); cpus.Add(pc); }
                return cpus.Select(pc => (double)Math.Min(100, pc.NextValue())).ToArray();
            }
            catch { cpus.Clear(); return null; }
        }
        public void Dispose() { foreach (var c in gpu.Values.Concat(cpus)) { try { c.Dispose(); } catch { } } gpu.Clear(); cpus.Clear(); }
    }
}
