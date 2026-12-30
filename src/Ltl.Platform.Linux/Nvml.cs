// An NVIDIA card's readings now, from the library that comes with NVIDIA's driver (NVML, what nvidia-smi itself asks).
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Ltl
{
    sealed class NvidiaNow : ICardReader
    {
        const string N = "libnvidia-ml.so.1";
        [StructLayout(LayoutKind.Sequential)] struct Use { public uint Card, Memory; }
        [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong Total, Free, Used; }
        [DllImport(N)] static extern int nvmlInit_v2(); [DllImport(N)] static extern int nvmlShutdown(); [DllImport(N)] static extern int nvmlDeviceGetHandleByPciBusId_v2(string bus, out IntPtr device);
        [DllImport(N)] static extern int nvmlDeviceGetTemperature(IntPtr d, int sensor, out uint c); [DllImport(N)] static extern int nvmlDeviceGetPowerUsage(IntPtr d, out uint mw); [DllImport(N)] static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr d, out uint mw);
        [DllImport(N)] static extern int nvmlDeviceGetClockInfo(IntPtr d, int which, out uint mhz); [DllImport(N)] static extern int nvmlDeviceGetUtilizationRates(IntPtr d, out Use u); [DllImport(N)] static extern int nvmlDeviceGetMemoryInfo(IntPtr d, out Mem m);
        [DllImport(N)] static extern int nvmlDeviceGetFanSpeed(IntPtr d, out uint pct); [DllImport(N)] static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr d, out ulong bits);
        readonly IntPtr card; bool disposed;
        public NvidiaNow(string pci) { int e = nvmlInit_v2(); if (e != 0) throw new InvalidOperationException("NVIDIA's driver library gives no readings (error " + e + ")"); e = nvmlDeviceGetHandleByPciBusId_v2(pci, out card); if (e != 0) { nvmlShutdown(); throw new InvalidOperationException("NVIDIA's driver library gives no readings (error " + e + ")"); } }
        public CardReading Now()
        {
            // (what the card does not tell stays empty)
            var r = new CardReading(); uint v;
            if (nvmlDeviceGetTemperature(card, 0, out v) == 0) r.Temp = v; if (nvmlDeviceGetPowerUsage(card, out v) == 0) r.PowerW = v / 1000.0; if (nvmlDeviceGetEnforcedPowerLimit(card, out v) == 0) r.PowerLimitW = v / 1000.0;
            if (nvmlDeviceGetClockInfo(card, 0, out v) == 0) r.CoreMhz = v; if (nvmlDeviceGetClockInfo(card, 2, out v) == 0) r.MemMhz = v; if (nvmlDeviceGetFanSpeed(card, out v) == 0) r.FanPct = v;
            if (nvmlDeviceGetUtilizationRates(card, out var u) == 0) { r.Busy = u.Card; r.MemBusy = u.Memory; } if (nvmlDeviceGetMemoryInfo(card, out var m) == 0) r.MemUsedMb = m.Used / 1048576.0;
            if (nvmlDeviceGetCurrentClocksThrottleReasons(card, out var bits) == 0) r.Throttle = (int)bits; r.PowerKind = "the driver's (NVML)"; return r;
        }
        public void Dispose() { if (disposed) return; disposed = true; nvmlShutdown(); }
    }
}
