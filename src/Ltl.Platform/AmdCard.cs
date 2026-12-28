// What AMD's cards tell, the same on every system: which sensor is which, what holds the card back, and which values can't be true.
// The numbers themselves come from AMD's display library (Windows, Gpu.cs) and the kernel's amdgpu driver (Linux, LinuxCards.cs).
// Sources: AMD's adl_defines.h and adl_structures.h (GPUOpen display-library), the kernel's kgd_pp_interface.h and amdgpu_smu.h.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    public static class AmdCard
    {
        // ---------------- Windows: AMD's sensors by number (ADL_PMLOG_...) ----------------
        // s: a sensor's value; null: this card does not have it. What is missing keeps what was read before (Windows' graphics kernel).
        public static void Sensors(Func<int, double?> s, CardReading r, bool integrated)
        {
            double? some(params int[] ids) => ids.Select(s).FirstOrDefault(v => v > 0);   // (0: not read)
            r.CoreMhz = s(1) ?? r.CoreMhz; r.MemMhz = s(2) ?? r.MemMhz; r.Temp = some(8, 28) ?? r.Temp; r.MemTemp = some(9) ?? r.MemTemp; r.Hotspot = some(27, 50) ?? r.Hotspot;
            r.FanRpm = s(14) ?? r.FanRpm; r.FanPct = s(15) ?? r.FanPct; r.Busy = s(19) ?? r.Busy; r.MemBusy = s(20) ?? r.MemBusy; r.Volts = some(21) / 1000 ?? r.Volts;
            // the whole card's power where it is given (RX 7000 and newer), else the chip's (older cards: less than the whole card's)
            if (some(73) is double board) { r.PowerW = board; r.PowerKind = "board"; } else if (some(23) is double chip) { r.PowerW = chip; r.PowerKind = integrated ? "processor" : "chip"; }
            if (s(35) is double th) { int b = (int)(long)th; r.Throttle = ((b & 1) != 0 ? 0x4 : 0) | ((b & 2) != 0 ? 0x20 : 0) | ((b & 4) != 0 ? 0x8 : 0); }   // (ADL_PMLOG_THROTTLER_STATUS: 1 power, 2 heat, 4 current)
        }
        // The driver's log (ADLPMLogData): version, its pace in ms, when it was last written, then pairs of sensor and value up to a 0.
        public const int LogSize = 16 + 256 * 8;
        public static Dictionary<int, double> Log(byte[] b, out ulong written)
        {
            written = b.Length >= LogSize ? BitConverter.ToUInt64(b, 8) : 0; var o = new Dictionary<int, double>(); if (written == 0) return o;
            for (int at = 16; at < LogSize && BitConverter.ToUInt32(b, at) is > 0 and var id; at += 8) o[(int)id] = BitConverter.ToUInt32(b, at + 4);
            return o;
        }

        // ---------------- Linux: the driver's gpu_metrics file ----------------
        // Its first four bytes: length, format, content. Format 1: a card, 2 and 3: a chip in the processor.
        public static bool? InProcessor(byte[] b) => b == null || b.Length < 4 || b[2] < 1 || b[2] > 3 ? null : b[2] > 1;
        // What holds the card back, in nvidia-smi's bits; null: not told. was: the counters of the reading before (format 3 counts up).
        // Only the newer files say it the same way for every card (indep_throttle_status): bits 0-15 power, 16-31 current, 32-55 heat.
        public static int? Throttle(byte[] b, double? hotspot, double? hotspotLimit, ref uint[] was)
        {
            if (b == null || b.Length < 4 || BitConverter.ToUInt16(b, 0) > b.Length) return null;
            if (b[2] == 3 && b[3] == 0 && b.Length >= 256)
            {
                // how long each reason has held it: prochot, spl, fppt, sppt, core, graphics and soc heat
                var now = Enumerable.Range(0, 7).Select(i => BitConverter.ToUInt32(b, 228 + i * 4)).ToArray(); var old = was; was = now; if (old == null || now.All(x => x == uint.MaxValue)) return null;
                bool more(int i) => now[i] != uint.MaxValue && now[i] > old[i];
                return (more(1) || more(2) || more(3) ? 0x4 : 0) | (more(0) || more(4) || more(5) || more(6) ? 0x20 : 0);
            }
            int at = b[2] == 1 && b[3] == 3 ? 112 : b[2] == 2 && b[3] >= 2 && b[3] <= 4 ? 120 : 0; if (at == 0 || b.Length < at + 8) return null;
            ulong t = BitConverter.ToUInt64(b, at); if (t == ulong.MaxValue) return null;
            // (RX 7000 cards say "hotspot" nearly all the time, also when cool: it counts only near the limit)
            const ulong hot = 1ul << 36; if (!(hotspot >= (hotspotLimit ?? 110) - 5)) t &= ~hot;
            return ((t & 0xFFFF) != 0 ? 0x4 : 0) | ((t & 0xFFFF0000) != 0 ? 0x8 : 0) | ((t & 0x00FFFFFF00000000) != 0 ? 0x20 : 0);
        }
        // How busy, in percent: some kernels give hundredths of it.
        public static double? Percent(double? v) => v > 100 ? v / 100 : v;

        // ---------------- any system ----------------
        // Values no card has (after sleep some drivers give 65535 or worse): left out, and told.
        public static void OnlyPossible(CardReading r, Action<string> say)
        {
            double? ok(double? v, double most, string what) { if (v == null || v >= 0 && v <= most) return v; say(what); return null; }
            r.PowerW = ok(r.PowerW, 1500, "power"); r.PowerLimitW = ok(r.PowerLimitW, 1500, "power limit"); if (r.PowerW == null && r.PowerKind != "share") r.PowerKind = "";
            r.Temp = ok(r.Temp, 150, "temperature"); r.Hotspot = ok(r.Hotspot, 150, "hotspot"); r.MemTemp = ok(r.MemTemp, 150, "memory temperature");
            r.CoreMhz = ok(r.CoreMhz, 10000, "clock"); r.MemMhz = ok(r.MemMhz, 30000, "memory clock"); r.Busy = ok(r.Busy, 100, "how busy it is"); r.MemBusy = ok(r.MemBusy, 100, "how busy its memory is");
            r.FanPct = ok(r.FanPct, 100, "fan %"); r.FanRpm = ok(r.FanRpm, 20000, "fan rpm"); r.Volts = ok(r.Volts, 3, "voltage");
        }
        // Its name without the trademark sign, which only Windows writes ("AMD Radeon(TM) Graphics").
        public static string Name(string name) => (name ?? "").Replace("Radeon(TM)", "Radeon");

        // Names by device and revision, from the list Mesa's drivers read (libdrm's amdgpu.ids, MIT), for a system whose own list is older than the card.
        const string Known =
            "73A5 C0 RX 6950 XT;73AF C0 RX 6900 XT;73BF C0 RX 6900 XT;73BF C1 RX 6800 XT;73BF C3 RX 6800;73DF C0 RX 6750 XT;73DF C1 RX 6700 XT;73DF C2 RX 6800M;" +
            "73DF C3 RX 6800M;73DF C5 RX 6700 XT;73DF CF RX 6700M;73DF D5 RX 6750 GRE 12GB;73DF DF RX 6700;73DF E5 RX 6750 GRE 12GB;73DF FF RX 6700;" +
            "73E0 00 RX 6600M;73EF C0 RX 6800S;73EF C1 RX 6650 XT;73EF C2 RX 6700S;73EF C3 RX 6650M;73EF C4 RX 6650M XT;73FF C1 RX 6600 XT;73FF C3 RX 6600M;" +
            "73FF C7 RX 6600;73FF CB RX 6600S;73FF CF RX 6600 LE;73FF DF RX 6750 GRE 10GB;7424 00 RX 6300;743F C1 RX 6500 XT;743F C3 RX 6500M;743F C7 RX 6400;" +
            "743F C8 RX 6500M;743F CE RX 6450M;743F CF RX 6300M;743F D3 RX 6550M;743F D7 RX 6400;744C C8 RX 7900 XTX;744C CC RX 7900 XT;744C CE RX 7900 GRE;" +
            "744C CF RX 7900M;747E C8 RX 7800 XT;747E D8 RX 7800M;747E DB RX 7700;747E FF RX 7700 XT;7480 C0 RX 7600 XT;7480 C1 RX 7700S;7480 C2 RX 7650 GRE;" +
            "7480 C3 RX 7600S;7480 C7 RX 7600M XT;7480 CF RX 7600;7483 CF RX 7600M;7499 C0 RX 7400;7499 C1 RX 7300;7550 C0 RX 9070 XT;7550 C2 RX 9070 GRE;" +
            "7550 C3 RX 9070;7590 C0 RX 9060 XT;7590 C1 RX 9060 XT LP;7590 C7 RX 9060;7590 CF RX 9050;7590 DF RX 9050 4GB;";
        public static string KnownName(int device, int revision)
        {
            var id = $"{device:X4} {revision:X2} "; var n = Known.Split(';').FirstOrDefault(x => x.StartsWith(id, StringComparison.Ordinal)); return n == null ? null : "AMD Radeon " + n.Substring(id.Length);
        }
    }
}
