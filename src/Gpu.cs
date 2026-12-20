// The graphics cards of this PC, the one a game draws on, and its readings, for every maker.
//
// Cards are listed by Windows' own graphics kernel (D3DKMT: each card's LUID, the id Windows' GPU counters name it by,
// its PCI ids and bus), matched to their names and drivers (WMI, the display class in the registry). The card a game
// draws on is the one holding its video memory (Windows' "GPU Process Memory" counters, per LUID), so on a PC with two
// cards every reading is of that card.
//
// Readings, once a second while a run is timed, written as <run>-gpu.csv with nvidia-smi's column names, whatever the
// maker, so every page reads one file:
//   NVIDIA: nvidia-smi itself, told which card (its PCI bus id).
//   AMD:    AMD's display library (atiadlxx.dll, part of every AMD driver): board or chip power in watts, temperatures,
//           clocks, fan, activity and why the card held its clock back; for older cards its Overdrive 5/6 calls.
//   Intel:  Intel's Graphics Control Library (ControlLib.dll, part of every Intel Arc / Iris Xe driver): chip or board
//           power in watts (from its energy counters), temperatures, clocks, fan, activity and why the card held its clock back.
//   Any:    Windows' graphics kernel (temperature, fan, clocks, power as a share of the card's limit) and its counters
//           (how busy the 3D engine is, memory in use), for a card whose maker gives nothing more.
// Power is not the same thing on every card: "board" (the whole card, as nvidia-smi and newer AMD cards give it), "chip"
// (the graphics chip alone, older AMD cards: less than board power) or "share" (a percent of the card's limit). Each run
// records which (power.kind), and fps per watt is only compared between runs whose power is of the same kind.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Ltl
{
    public sealed class Card
    {
        public string Luid = "";            // "0x00000000_0x0000EB92": as Windows' GPU counters write it
        public List<string> Luids = new List<string>();   // (a card Windows lists twice, display and render, has two)
        public int Bus = -1, Slot, Function, VendorId, DeviceId;
        public string Vendor = "other", Name = "", Driver = "", DriverShown = "", Pnp = "";
        public double VramMb;
        public bool Software;
        public string BusId => Bus < 0 ? "" : $"00000000:{Bus:X2}:{Slot:X2}.{Function:X}";   // (nvidia-smi's --id: domain, bus, device, function)
        public override string ToString() => Name;
    }

    public sealed class CardReading
    {
        public double? PowerW, PowerLimitW, PowerShare, Temp, Hotspot, MemTemp, CoreMhz, MemMhz, Busy, MemBusy, MemUsedMb, FanPct, FanRpm, Volts;
        public int? Throttle;   // nvidia-smi's clocks_event_reasons bits: 0x4 power cap, 0x20 too hot (software), 0x40 too hot (hardware), 0x8 current
        public string PowerKind = "";
    }

    public static class Gpu
    {
        // ---------------- the cards ----------------
        static List<Card> cards; static DateTime cardsAt;
        public static List<Card> Cards()
        {
            if (cards != null && (DateTime.UtcNow - cardsAt).TotalMinutes < 5) return cards;
            var list = new List<Card>();
            try
            {
                foreach (var a in Kmt.Adapters())
                {
                    var c = list.FirstOrDefault(x => x.Bus >= 0 && x.Bus == a.Bus && x.VendorId == a.Vendor && x.DeviceId == a.Device);
                    if (c != null) { c.Luids.Add(a.Luid); continue; }
                    c = new Card { Luid = a.Luid, Bus = a.Bus, Slot = a.Slot, Function = a.Function, VendorId = a.Vendor, DeviceId = a.Device };
                    c.Luids.Add(a.Luid);
                    c.Vendor = a.Vendor == 0x10DE ? "nvidia" : a.Vendor == 0x1002 ? "amd" : a.Vendor == 0x8086 ? "intel" : a.Vendor == 0x1414 ? "microsoft" : "other";
                    c.Software = a.Vendor == 0x1414 || a.Vendor == 0;
                    list.Add(c);
                }
            }
            catch { }
            // (an entry Windows gives without a bus, of the same kind as exactly one card with a bus, is that card again)
            foreach (var c in list.Where(x => x.Bus < 0 && x.VendorId != 0).ToList())
            {
                var same = list.Where(x => x != c && x.Bus >= 0 && x.VendorId == c.VendorId && x.DeviceId == c.DeviceId).ToList();
                if (same.Count == 1) { same[0].Luids.Add(c.Luid); list.Remove(c); }
            }
            // names and drivers: the display class's entries, by PCI ids (and by bus, for two cards of one kind)
            try
            {
                var wmi = new List<Dictionary<string, string>>();
                using (var s = new System.Management.ManagementObjectSearcher("SELECT Name, PNPDeviceID, DriverVersion, AdapterRAM FROM Win32_VideoController"))
                    foreach (System.Management.ManagementObject o in s.Get())
                        wmi.Add(new Dictionary<string, string> { ["name"] = Convert.ToString(o["Name"]), ["pnp"] = Convert.ToString(o["PNPDeviceID"]), ["drv"] = Convert.ToString(o["DriverVersion"]) });
                foreach (var c in list)
                {
                    var ids = $"VEN_{c.VendorId:X4}&DEV_{c.DeviceId:X4}";
                    var m = wmi.Where(w => w["pnp"].IndexOf(ids, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                    if (m.Count > 1) m = m.Where(w => BusOf(w["pnp"]) == c.Bus).DefaultIfEmpty(m[0]).ToList();
                    var w0 = m.FirstOrDefault(); if (w0 == null) continue;
                    c.Name = w0["name"]; c.Pnp = w0["pnp"]; c.Driver = w0["drv"];
                }
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    foreach (var sk in k?.GetSubKeyNames() ?? new string[0])
                        try
                        {
                            using (var s = k.OpenSubKey(sk))
                            {
                                var id = s?.GetValue("MatchingDeviceId") as string; if (id == null) continue;
                                foreach (var c in list.Where(x => id.IndexOf($"ven_{x.VendorId:x4}&dev_{x.DeviceId:x4}", StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    var mb = Bytes(s.GetValue("HardwareInformation.qwMemorySize")) ?? Bytes(s.GetValue("HardwareInformation.MemorySize"));
                                    if (mb > 0) c.VramMb = mb.Value / 1048576;
                                    if (c.Vendor == "amd" && s.GetValue("RadeonSoftwareVersion") is string rs) c.DriverShown = rs;
                                }
                            }
                        }
                        catch { }
            }
            catch { }
            foreach (var c in list)
            {
                if (c.Name == "") c.Name = c.Software ? "Microsoft Basic Render Driver" : $"{c.Vendor} card {c.VendorId:X4}:{c.DeviceId:X4}";
                if (c.DriverShown == "") c.DriverShown = c.Vendor == "nvidia" ? (NvVersion(c.Driver) ?? c.Driver) : c.Driver;
                if (Regex.IsMatch(c.Name, "Basic Render|Basic Display|Virtual|Parsec|Remote|Meta|Mirror|IddCx", RegexOptions.IgnoreCase)) c.Software = true;
            }
            cardsAt = DateTime.UtcNow; return cards = list;
        }
        // A memory size as drivers write it: a 64-bit or 32-bit number, or the same as raw bytes (REG_BINARY), by maker and age.
        public static double? Bytes(object v)
        {
            if (v is byte[] b) return b.Length >= 8 ? BitConverter.ToUInt64(b, 0) : b.Length >= 4 ? BitConverter.ToUInt32(b, 0) : (double?)null;
            if (v is long l) return (ulong)l; if (v is int i) return (uint)i;
            return null;
        }
        static int BusOf(string pnp)
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + pnp)) { var m = Regex.Match(k?.GetValue("LocationInformation") as string ?? "", @"bus (\d+)"); return m.Success ? int.Parse(m.Groups[1].Value) : -1; } }
            catch { return -1; }
        }
        // The NVIDIA driver as NVIDIA numbers it (560.94), from Windows' driver version (32.0.15.6094: its last five digits).
        public static string NvVersion(string windows)
        {
            var d = new string((windows ?? "").Where(char.IsDigit).ToArray()); if (d.Length < 5 || !(windows ?? "").Contains(".")) return null;
            d = d.Substring(d.Length - 5); return d.Substring(0, 3).TrimStart('0') + "." + d.Substring(3);
        }
        public static Card ByLuid(string luid) => Cards().FirstOrDefault(c => c.Luids.Any(l => string.Equals(l, luid, StringComparison.OrdinalIgnoreCase)));

        // The card games draw on before one has run: the one the last run drew on; else the real card with the most memory
        // (what Windows gives a game that does not ask for a card).
        public static Card Main()
        {
            var real = Cards().Where(c => !c.Software).ToList();
            var last = Lab.Get("GameCard", ""); var byLast = real.FirstOrDefault(c => c.Pnp != "" && c.Pnp == last);
            return byLast ?? real.OrderByDescending(c => c.VramMb).FirstOrDefault() ?? Cards().FirstOrDefault();
        }

        // The card a running game draws on: where its video memory is (most dedicated memory, then the busiest 3D engine).
        public static Card GameCard(int pid)
        {
            var tag = $"pid_{pid}_"; var by = new Dictionary<string, double>();
            try
            {
                var cat = new PerformanceCounterCategory("GPU Process Memory");
                foreach (var n in cat.GetInstanceNames().Where(n => n.StartsWith(tag)))
                    try { using (var c = new PerformanceCounter("GPU Process Memory", "Dedicated Usage", n, true)) { var l = LuidIn(n); if (l != null) by[l] = (by.TryGetValue(l, out var v) ? v : 0) + c.RawValue; } } catch { }
            }
            catch { }
            var best = by.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Select(kv => ByLuid(kv.Key)).FirstOrDefault(c => c != null);
            if (best != null) { try { Lab.Set("GameCard", best.Pnp); } catch { } return best; }
            return Main();
        }
        internal static string LuidIn(string instance) { var m = Regex.Match(instance ?? "", @"luid_(0x[0-9a-fA-F]{8}_0x[0-9a-fA-F]{8})"); return m.Success ? m.Groups[1].Value : null; }

        // ---------------- readings ----------------
        public static CardReading Read(Card c, Dictionary<string, PerformanceCounter> keep = null)
        {
            var r = new CardReading();
            if (c == null) return r;
            try
            {
                var p = Kmt.Perf(c.Luid);
                if (p != null)
                {
                    if (p.Temp > 0) r.Temp = p.Temp; if (p.FanRpm > 0) r.FanRpm = p.FanRpm;
                    if (p.PowerShare > 0) { r.PowerShare = p.PowerShare; r.PowerKind = "share"; }
                    r.CoreMhz = p.CoreMhz; r.MemMhz = p.MemMhz; if (p.MilliVolts > 0) r.Volts = p.MilliVolts / 1000.0;
                }
            }
            catch { }
            if (c.Vendor == "amd") try { Adl.Read(c, r); } catch { }
            if (c.Vendor == "intel") try { Igcl.Read(c, r); } catch { }
            // how busy its 3D engine is (every process), and its memory in use: Windows' counters for this card
            if (keep != null)
                try
                {
                    foreach (var n in Instances("GPU Engine")) if (n.EndsWith("engtype_3D") && c.Luids.Any(l => n.Contains(l)) && !keep.ContainsKey(n)) try { var pc = new PerformanceCounter("GPU Engine", "Utilization Percentage", n, true); pc.NextValue(); keep[n] = pc; } catch { }
                    foreach (var n in Instances("GPU Adapter Memory")) if (c.Luids.Any(l => n.Contains(l)) && !keep.ContainsKey("mem:" + n)) try { keep["mem:" + n] = new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", n, true); } catch { }
                    double busy = 0, mem = 0; bool anyB = false, anyM = false;
                    foreach (var kv in keep.ToList())
                        try { if (kv.Key.StartsWith("mem:")) { mem += kv.Value.RawValue; anyM = true; } else { busy += kv.Value.NextValue(); anyB = true; } } catch { keep.Remove(kv.Key); }
                    if (r.Busy == null && anyB) r.Busy = Math.Min(100, busy);
                    if (anyM) r.MemUsedMb = mem / 1048576;
                }
                catch { }
            return r;
        }
        static string[] Instances(string cat) { try { return new PerformanceCounterCategory(cat).GetInstanceNames(); } catch { return new string[0]; } }

        // The columns of <run>-gpu.csv, as nvidia-smi names them (with its units), then the ones only other makers give.
        public const string Columns = "timestamp, power.draw [W], power.limit [W], temperature.gpu, clocks.current.graphics [MHz], clocks.current.memory [MHz], utilization.gpu [%], utilization.memory [%], memory.used [MiB], memory.total [MiB], fan.speed [%], pstate, clocks_event_reasons.active, temperature.hotspot, temperature.memory, fan.rpm, power.share [%], voltage [V], power.kind, card";
        public static string Row(DateTime t, CardReading r, Card c)
        {
            Func<double?, string> f = v => v == null ? "[N/A]" : Math.Round(v.Value, 2).ToString(CultureInfo.InvariantCulture);
            return string.Join(", ", new[] { t.ToString("yyyy/MM/dd HH:mm:ss.fff", CultureInfo.InvariantCulture), f(r.PowerW), f(r.PowerLimitW), f(r.Temp), f(r.CoreMhz), f(r.MemMhz), f(r.Busy), f(r.MemBusy),
                f(r.MemUsedMb), f(c.VramMb > 0 ? c.VramMb : (double?)null), f(r.FanPct), "[N/A]", r.Throttle == null ? "[N/A]" : "0x" + r.Throttle.Value.ToString("X16"),
                f(r.Hotspot), f(r.MemTemp), f(r.FanRpm), f(r.PowerShare), f(r.Volts), r.PowerKind == "" ? "[N/A]" : r.PowerKind, c.Name.Replace(",", " ") });
        }
        // Readings of one card once a second (or every ms) into a file of the columns above, until stop or seconds.
        public static Thread Record(Card c, int seconds, int everyMs, string file, Func<bool> stop)
        {
            var t = new Thread(() =>
            {
                try
                {
                    var keep = new Dictionary<string, PerformanceCounter>(); Read(c, keep);
                    using (var w = new StreamWriter(file, false, new UTF8Encoding(false)) { AutoFlush = true })
                    {
                        w.WriteLine(Columns);
                        var t0 = DateTime.Now;
                        for (int i = 1; !stop() && (DateTime.Now - t0).TotalSeconds < seconds + 1; i++)
                        {
                            var wait = (t0.AddMilliseconds((double)i * everyMs) - DateTime.Now).TotalMilliseconds; if (wait > 0) Thread.Sleep((int)wait);
                            w.WriteLine(Row(DateTime.Now, Read(c, keep), c));
                        }
                    }
                }
                catch (Exception e) { try { File.AppendAllText(Path.ChangeExtension(file, ".err"), DateTime.Now.ToString("s") + " " + e + "\r\n"); } catch { } }   // (beside the readings, as nvidia-smi's errors are)
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.Start(); return t;
        }

        // ---------------- Windows' graphics kernel (any maker) ----------------
        internal static class Kmt
        {
            [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }
            [StructLayout(LayoutKind.Sequential)] struct ADAPTERINFO { public uint hAdapter; public LUID Luid; public uint NumOfSources; public int Precise; }
            [StructLayout(LayoutKind.Sequential)] struct ENUM2 { public uint NumAdapters; public IntPtr pAdapters; }
            [StructLayout(LayoutKind.Sequential)] struct QAI { public uint hAdapter; public int Type; public IntPtr pData; public uint Size; }
            [StructLayout(LayoutKind.Sequential, Pack = 8)] struct APERF { public uint PhysicalAdapterIndex; public ulong MemoryFrequency, MaxMemoryFrequency, MaxMemoryFrequencyOC, MemoryBandwidth, PCIEBandwidth; public uint FanRPM, Power, Temperature; public byte PowerStateOverride; }
            [StructLayout(LayoutKind.Sequential, Pack = 8)] struct NPERF { public uint NodeOrdinal, PhysicalAdapterIndex; public ulong Frequency, MaxFrequency, MaxFrequencyOC; public uint Voltage, VoltageMax, VoltageMaxOC; public ulong MaxTransitionLatency; }
            [StructLayout(LayoutKind.Sequential)] struct ADDR { public uint Bus, Device, Function; }
            [StructLayout(LayoutKind.Sequential)] struct DEVIDS { public uint PhysicalAdapterIndex, VendorID, DeviceID, SubVendorID, SubSystemID, RevisionID, BusType; }
            [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref ENUM2 e);
            [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref QAI q);

            static bool Query<T>(uint h, int type, ref T v) where T : struct
            {
                var hd = GCHandle.Alloc(v, GCHandleType.Pinned);
                try { var q = new QAI { hAdapter = h, Type = type, pData = hd.AddrOfPinnedObject(), Size = (uint)Marshal.SizeOf(typeof(T)) }; var ok = D3DKMTQueryAdapterInfo(ref q) == 0; if (ok) v = (T)hd.Target; return ok; }
                finally { hd.Free(); }
            }
            public sealed class A { public string Luid; public int Bus = -1, Slot, Function, Vendor, Device; }
            // Every handle Windows opens for a card is closed again once read (a listing opens every card, a reading opens
            // its card by LUID): none is left open, and a card whose driver restarted is simply opened again.
            [StructLayout(LayoutKind.Sequential)] struct CLOSE { public uint hAdapter; }
            [StructLayout(LayoutKind.Sequential)] struct OPENLUID { public LUID Luid; public uint hAdapter; }
            [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref CLOSE c);
            [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromLuid(ref OPENLUID o);
            static void Close(uint h) { var c = new CLOSE { hAdapter = h }; D3DKMTCloseAdapter(ref c); }
            public static List<A> Adapters()
            {
                var o = new List<A>(); var e = new ENUM2();
                if (D3DKMTEnumAdapters2(ref e) != 0 || e.NumAdapters == 0) return o;
                int sz = Marshal.SizeOf(typeof(ADAPTERINFO)); e.pAdapters = Marshal.AllocHGlobal(sz * (int)e.NumAdapters);
                try
                {
                    if (D3DKMTEnumAdapters2(ref e) != 0) return o;
                    for (int i = 0; i < e.NumAdapters; i++)
                    {
                        var a = (ADAPTERINFO)Marshal.PtrToStructure(e.pAdapters + i * sz, typeof(ADAPTERINFO));
                        var x = new A { Luid = $"0x{(uint)a.Luid.High:X8}_0x{a.Luid.Low:X8}" };
                        var ad = new ADDR(); if (Query(a.hAdapter, 6, ref ad) && ad.Bus != uint.MaxValue) { x.Bus = (int)ad.Bus; x.Slot = (int)ad.Device; x.Function = (int)ad.Function; }
                        var id = new DEVIDS(); if (Query(a.hAdapter, 31, ref id)) { x.Vendor = (int)id.VendorID; x.Device = (int)id.DeviceID; }
                        Close(a.hAdapter); o.Add(x);
                    }
                }
                finally { Marshal.FreeHGlobal(e.pAdapters); }
                return o;
            }
            public sealed class P { public double Temp, FanRpm, PowerShare, MilliVolts; public double? CoreMhz, MemMhz; }
            public static P Perf(string luid)
            {
                var m = Regex.Match(luid ?? "", @"^0x([0-9A-Fa-f]{8})_0x([0-9A-Fa-f]{8})$"); if (!m.Success) return null;
                var o = new OPENLUID { Luid = new LUID { High = (int)Convert.ToUInt32(m.Groups[1].Value, 16), Low = Convert.ToUInt32(m.Groups[2].Value, 16) } };
                if (D3DKMTOpenAdapterFromLuid(ref o) != 0) return null;
                try
                {
                    var h = o.hAdapter;
                    var ap = new APERF(); if (!Query(h, 62, ref ap)) return null;
                    var np = new NPERF(); bool node = Query(h, 61, ref np);
                    var p = new P { Temp = ap.Temperature / 10.0, FanRpm = ap.FanRPM, PowerShare = ap.Power / 10.0, MilliVolts = node ? np.Voltage : 0 };
                    p.CoreMhz = node ? Mhz(np.Frequency, np.MaxFrequency) : null; p.MemMhz = Mhz(ap.MemoryFrequency, ap.MaxMemoryFrequency);
                    return p;
                }
                finally { Close(o.hAdapter); }
            }
            // Hz to MHz. Some drivers (AMD's for older cards) give these in units of 10 kHz, as their own Overdrive calls do:
            // a top clock under 20 MHz is no graphics card's, so it is read as 10 kHz units.
            static double? Mhz(ulong v, ulong max) { if (max == 0 && v == 0) return null; double div = max > 0 && max < 20_000_000 ? 100 : 1_000_000; return Math.Round(v / div, 1); }
        }

        // ---------------- AMD's display library (atiadlxx.dll, installed with every AMD driver) ----------------
        internal static class Adl
        {
            delegate IntPtr Malloc(int size);
            static readonly Malloc alloc = n => Marshal.AllocCoTaskMem(n);   // (kept: the library calls it later)
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Main_Control_Create(Malloc cb, int connectedOnly, out IntPtr ctx);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr ctx, out int n);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr ctx, IntPtr info, int size);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Overdrive_Caps(IntPtr ctx, int adapter, out int supported, out int enabled, out int version);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_New_QueryPMLogData_Get(IntPtr ctx, int adapter, IntPtr output);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Overdrive5_Temperature_Get(IntPtr ctx, int adapter, int sensor, ref Temperature t);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Overdrive5_CurrentActivity_Get(IntPtr ctx, int adapter, ref Activity a);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Overdrive5_FanSpeed_Get(IntPtr ctx, int adapter, int sensor, ref Fan f);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Overdrive6_CurrentPower_Get(IntPtr ctx, int adapter, int type, out int power);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_OverdriveN_PerformanceStatus_Get(IntPtr ctx, int adapter, ref OdnStatus s);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_OverdriveN_Temperature_Get(IntPtr ctx, int adapter, int type, out int milliC);
            [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_OverdriveN_FanControl_Get(IntPtr ctx, int adapter, ref OdnFan f);
            // (adl_structures.h: ADLODNPerformanceStatus, ADLODNFanControl)
            [StructLayout(LayoutKind.Sequential)] struct OdnStatus { public int CoreClock, MemoryClock, DCEFClock, GFXClock, UVDClock, VCEClock, ActivityPercent, CoreLevel, MemoryLevel, DCEFLevel, GFXLevel, UVDLevel, VCELevel, BusSpeed, BusLanes, MaxBusLanes, Vddc, Vddci; }
            [StructLayout(LayoutKind.Sequential)] struct OdnFan { public int Mode, FanControlMode, CurrentFanSpeedMode, CurrentFanSpeed, TargetFanSpeed, TargetTemperature, MinPerformanceClock, MinFanLimit; }
            [StructLayout(LayoutKind.Sequential)] struct Temperature { public int Size, MilliC; }
            [StructLayout(LayoutKind.Sequential)] struct Activity { public int Size, EngineClock, MemoryClock, Vddc, ActivityPercent, PerformanceLevel, BusSpeed, BusLanes, MaxBusLanes, Reserved; }
            [StructLayout(LayoutKind.Sequential)] struct Fan { public int Size, SpeedType, Speed, Flags; }
            const int InfoSize = 1572, PmSensors = 256;   // (AdapterInfo: 4 ints, 6 strings of 256, 4 ints and 2 at the start)

            static IntPtr ctx; static bool tried; static readonly object gate = new object();
            static readonly Dictionary<int, int> byBus = new Dictionary<int, int>(); static readonly Dictionary<int, int> odVersion = new Dictionary<int, int>();
            public static string Problem;   // (why AMD's library could not be used, for the run's events)
            public static readonly Dictionary<int, string> Diag = new Dictionary<int, string>();   // (per PCI bus: Overdrive version and supported PMLog sensor ids)
            static bool Ready()
            {
                if (tried) return ctx != IntPtr.Zero; tried = true;
                try
                {
                    if (ADL2_Main_Control_Create(alloc, 0, out ctx) != 0) { ctx = IntPtr.Zero; Problem = "AMD's display library did not start"; return false; }
                    if (ADL2_Adapter_NumberOfAdapters_Get(ctx, out int n) != 0 || n <= 0) return true;
                    var buf = Marshal.AllocHGlobal(InfoSize * n);
                    try
                    {
                        for (int i = 0; i < InfoSize * n; i += 4) Marshal.WriteInt32(buf, i, 0);
                        for (int i = 0; i < n; i++) Marshal.WriteInt32(buf, i * InfoSize, InfoSize);
                        if (ADL2_Adapter_AdapterInfo_Get(ctx, buf, InfoSize * n) != 0) return true;
                        for (int i = 0; i < n; i++)
                        {
                            var at = buf + i * InfoSize; int index = Marshal.ReadInt32(at, 4), bus = Marshal.ReadInt32(at, 8 + 256);
                            if (!byBus.ContainsKey(bus)) byBus[bus] = index;
                        }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                    return true;
                }
                catch (DllNotFoundException) { ctx = IntPtr.Zero; Problem = "AMD's display library (atiadlxx.dll) is not on this PC"; return false; }
                catch (Exception e) { ctx = IntPtr.Zero; Problem = "AMD's display library: " + e.Message; return false; }
            }
            public static void Read(Card c, CardReading r)
            {
                lock (gate)
                {
                    if (!Ready() || !byBus.TryGetValue(c.Bus, out int a)) { Diag[c.Bus] = Problem ?? $"bus {c.Bus} not in ADL ({string.Join(",", byBus.Keys)})"; return; }
                    if (!odVersion.TryGetValue(a, out int ver)) { ver = ADL2_Overdrive_Caps(ctx, a, out _, out _, out int v) == 0 ? v : 0; odVersion[a] = ver; }
                    Diag[c.Bus] = $"od={ver}";
                    // Overdrive 8 and later (Vega and newer, every card since 2017): one call gives every sensor
                    if (ver >= 8 && PmLog(a, c.Bus, r)) return;
                    // OverdriveN (version 7: Polaris RX 400/500 and Vega 56/64), as AMD's OverdriveN sample reads it: clocks in
                    // units of 10 kHz, temperature in thousandths of a degree (type 1: the core), fan in percent or RPM
                    if (ver == 7 && OverdriveN(a, r)) { ChipPower(a, r); return; }
                    // Overdrive 5 and 6 (older cards): temperature, clocks, activity, fan; power where the card gives it
                    var t = new Temperature { Size = 8 }; if (ADL2_Overdrive5_Temperature_Get(ctx, a, 0, ref t) == 0 && t.MilliC > 0) r.Temp = t.MilliC / 1000.0;
                    var act = new Activity { Size = Marshal.SizeOf(typeof(Activity)) };
                    if (ADL2_Overdrive5_CurrentActivity_Get(ctx, a, ref act) == 0)
                    {
                        if (act.EngineClock > 0) r.CoreMhz = act.EngineClock / 100.0; if (act.MemoryClock > 0) r.MemMhz = act.MemoryClock / 100.0;
                        r.Busy = act.ActivityPercent; if (act.Vddc > 0) r.Volts = act.Vddc / 1000.0;
                    }
                    var f = new Fan { Size = 16, SpeedType = 1 }; if (ADL2_Overdrive5_FanSpeed_Get(ctx, a, 0, ref f) == 0 && f.Speed >= 0 && f.Speed <= 100) r.FanPct = f.Speed;
                    if (ver >= 6) ChipPower(a, r);
                }
            }
            // Overdrive 6's power reading: the graphics chip's (ASIC) power in 1/256 W, not the whole card's
            static void ChipPower(int a, CardReading r)
            {
                try { if (ADL2_Overdrive6_CurrentPower_Get(ctx, a, 0, out int pw) == 0 && pw > 0) { var w = pw / 256.0; if (w > 0.5 && w < 1500) { r.PowerW = w; r.PowerKind = "chip"; } } } catch (EntryPointNotFoundException) { }
            }
            static bool OverdriveN(int a, CardReading r)
            {
                try
                {
                    var st = new OdnStatus(); bool ok = ADL2_OverdriveN_PerformanceStatus_Get(ctx, a, ref st) == 0;
                    if (ok)
                    {
                        if (st.CoreClock > 0) r.CoreMhz = st.CoreClock / 100.0; if (st.MemoryClock > 0) r.MemMhz = st.MemoryClock / 100.0;
                        r.Busy = st.ActivityPercent; if (st.Vddc > 0) r.Volts = st.Vddc / 1000.0;
                    }
                    if (ADL2_OverdriveN_Temperature_Get(ctx, a, 1, out int mc) == 0 && mc > 0) r.Temp = mc / 1000.0;
                    var f = new OdnFan(); if (ADL2_OverdriveN_FanControl_Get(ctx, a, ref f) == 0 && f.CurrentFanSpeed > 0) { if (f.CurrentFanSpeedMode == 2) r.FanRpm = f.CurrentFanSpeed; else if (f.CurrentFanSpeed <= 100) r.FanPct = f.CurrentFanSpeed; }
                    return ok;
                }
                catch (EntryPointNotFoundException) { return false; }
            }
            static bool PmLog(int a, int bus, CardReading r)
            {
                var buf = Marshal.AllocHGlobal(4 + PmSensors * 8);
                try
                {
                    // (zeroed first, as AMD's own sample does: an entry the driver does not fill must read "not supported", not leftovers)
                    for (int i = 0; i < 4 + PmSensors * 8; i += 4) Marshal.WriteInt32(buf, i, 0);
                    Marshal.WriteInt32(buf, 0, 4 + PmSensors * 8);
                    int rc = ADL2_New_QueryPMLogData_Get(ctx, a, buf);
                    if (rc != 0) { Diag[bus] = $"od={odVersion[a]} pmlog_rc={rc}"; return false; }
                    double? s(int i) { int on = Marshal.ReadInt32(buf, 4 + i * 8), v = Marshal.ReadInt32(buf, 8 + i * 8); return on != 0 ? v : (double?)null; }
                    var active = new List<string>(); for (int i = 0; i < PmSensors; i++) { var v = s(i); if (v != null) active.Add($"{i}={v.Value:0}"); }
                    Diag[bus] = $"od={odVersion[a]} pmlog=[{string.Join(",", active)}]";
                    double? deg(params int[] ids) { foreach (var i in ids) { var v = s(i); if (v > 0) return v; } return null; }   // (0 degrees: not read)
                    // (a sensor this card does not give keeps what Windows' graphics kernel read: APUs give fewer)
                    r.CoreMhz = s(1) ?? r.CoreMhz; r.MemMhz = s(2) ?? r.MemMhz; r.Temp = deg(8, 28) ?? r.Temp; r.MemTemp = deg(9); r.Hotspot = deg(27, 50);
                    r.FanRpm = s(14) ?? r.FanRpm; r.FanPct = s(15); r.Busy = s(19); r.MemBusy = s(20);
                    var gv = s(21); if (gv > 0) r.Volts = gv / 1000.0;
                    // board power where the card gives it (RX 7000 and newer), else the chip's (older cards: less than the board)
                    var board = s(73); var chip = s(23);
                    if (board > 0) { r.PowerW = board; r.PowerKind = "board"; } else if (chip > 0) { r.PowerW = chip; r.PowerKind = "chip"; }
                    var th = s(35); if (th != null) { int b = (int)th.Value, o = 0; if ((b & 1) != 0) o |= 0x4; if ((b & 2) != 0) o |= 0x20; if ((b & 4) != 0) o |= 0x8; r.Throttle = o; }
                    return r.CoreMhz != null || r.Temp != null || r.PowerW != null;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }

        // ---------------- Intel's Graphics Control Library (ControlLib.dll, installed with every Intel graphics driver) ----------------
        // As Intel's own PresentMon reads it (IntelPresentMon/ControlLib/igcl/IgclTelemetryProvider.cpp, MIT): ctlInit with
        // Level Zero, each device matched to its card by LUID (ctlGetDeviceProperties fills it), then ctlPowerTelemetryGet.
        // Power and activity are counters (joules, busy seconds): the change since the last reading over the time between them.
        // The structures are read by offset (igcl_api.h, x64): ctl_power_telemetry_t is 1024 bytes, version 1.
        internal static class Igcl
        {
            [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ctlInit(IntPtr args, out IntPtr api);
            [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ctlEnumerateDevices(IntPtr api, ref uint count, IntPtr handles);
            [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ctlGetDeviceProperties(IntPtr device, IntPtr props);
            [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)] static extern int ctlPowerTelemetryGet(IntPtr device, IntPtr telemetry);
            // offsets (igcl_api.h): init args 36 bytes; device properties 320; telemetry 1024; a telemetry item is 24 bytes
            // (bSupported at 0, units at 4, type at 8, value at 16)
            const int InitSize = 36, PropsSize = 320, TeleSize = 1024, ItemSize = 24;
            const int TypeInt64 = 6, TypeUInt64 = 7, TypeDouble = 9, DeviceGraphics = 1;
            const int TimeStamp = 8, GpuEnergy = 32, GpuVoltage = 56, GpuClock = 80, GpuTemp = 104, GlobalBusy = 128, RenderBusy = 152,
                PowerLimited = 200, TempLimited = 201, CurrentLimited = 202, VramClock = 256, VramEffective = 280, VramTemp = 352, CardEnergy = 384, Fans = 688, FanCount = 5;

            static IntPtr api; static bool tried; static readonly object gate = new object();
            static readonly Dictionary<string, IntPtr> byLuid = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
            internal sealed class Last { public double Time, GpuJ, CardJ, Busy, Render; public bool HasGpuJ, HasCardJ, HasBusy, HasRender; }
            static readonly Dictionary<IntPtr, Last> last = new Dictionary<IntPtr, Last>();
            public static string Problem;   // (why Intel's library could not be used, for the run's events)
            public static readonly Dictionary<string, string> Diag = new Dictionary<string, string>();   // (per card LUID: what the library gave)

            static bool Ready()
            {
                if (tried) return api != IntPtr.Zero; tried = true;
                var args = Marshal.AllocHGlobal(InitSize);
                try
                {
                    for (int i = 0; i < InitSize; i++) Marshal.WriteByte(args, i, 0);
                    Marshal.WriteInt32(args, 0, InitSize);
                    Marshal.WriteInt32(args, 8, (1 << 16) | 1);   // AppVersion: CTL_MAKE_VERSION(1, 1)
                    Marshal.WriteInt32(args, 12, 1);               // flags: CTL_INIT_FLAG_USE_LEVEL_ZERO (needed for telemetry)
                    int rc = ctlInit(args, out api);
                    if (rc != 0 || api == IntPtr.Zero) { api = IntPtr.Zero; Problem = $"Intel's graphics control library did not start (ctlInit 0x{rc:X})"; return false; }
                    uint n = 0; if (ctlEnumerateDevices(api, ref n, IntPtr.Zero) != 0 || n == 0) return true;
                    var hs = Marshal.AllocHGlobal(IntPtr.Size * (int)n);
                    try
                    {
                        if (ctlEnumerateDevices(api, ref n, hs) != 0) return true;
                        for (int i = 0; i < n; i++)
                        {
                            var h = Marshal.ReadIntPtr(hs, i * IntPtr.Size); var luid = LuidOf(h);
                            if (luid != null && !byLuid.ContainsKey(luid)) byLuid[luid] = h;
                        }
                    }
                    finally { Marshal.FreeHGlobal(hs); }
                    return true;
                }
                catch (DllNotFoundException) { api = IntPtr.Zero; Problem = "Intel's graphics control library (ControlLib.dll) is not on this PC"; return false; }
                catch (EntryPointNotFoundException e) { api = IntPtr.Zero; Problem = "Intel's graphics control library is too old: " + e.Message; return false; }
                catch (Exception e) { api = IntPtr.Zero; Problem = "Intel's graphics control library: " + e.Message; return false; }
                finally { Marshal.FreeHGlobal(args); }
            }
            // The device's LUID as Windows' counters write it ("0x<high>_0x<low>"), for graphics devices only.
            static string LuidOf(IntPtr h)
            {
                var p = Marshal.AllocHGlobal(PropsSize); var id = Marshal.AllocHGlobal(8);
                try
                {
                    for (int i = 0; i < PropsSize; i++) Marshal.WriteByte(p, i, 0); Marshal.WriteInt64(id, 0);
                    Marshal.WriteInt32(p, 0, PropsSize); Marshal.WriteIntPtr(p, 8, id); Marshal.WriteInt32(p, 16, 8);
                    if (ctlGetDeviceProperties(h, p) != 0 || Marshal.ReadInt32(p, 20) != DeviceGraphics) return null;
                    return Luid((uint)Marshal.ReadInt32(id, 4), (uint)Marshal.ReadInt32(id, 0));
                }
                finally { Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(id); }
            }
            internal static string Luid(uint high, uint low) => $"0x{high:X8}_0x{low:X8}";

            public static void Read(Card c, CardReading r)
            {
                lock (gate)
                {
                    if (!Ready()) { Diag[c.Luid] = Problem; return; }
                    var h = c.Luids.Concat(new[] { c.Luid }).Select(l => byLuid.TryGetValue(l, out var x) ? x : IntPtr.Zero).FirstOrDefault(x => x != IntPtr.Zero);
                    if (h == IntPtr.Zero) { Diag[c.Luid] = $"{c.Luid} not among Intel's devices ({string.Join(",", byLuid.Keys)})"; return; }
                    var t = Marshal.AllocHGlobal(TeleSize);
                    try
                    {
                        for (int i = 0; i < TeleSize; i++) Marshal.WriteByte(t, i, 0);
                        Marshal.WriteInt32(t, 0, TeleSize); Marshal.WriteByte(t, 4, 1);
                        int rc = ctlPowerTelemetryGet(h, t);
                        if (rc != 0) { Diag[c.Luid] = $"telemetry_rc=0x{rc:X}"; return; }
                        Diag[c.Luid] = Fill(t, last.TryGetValue(h, out var prev) ? prev : null, out var now, r);
                        last[h] = now;
                    }
                    finally { Marshal.FreeHGlobal(t); }
                }
            }
            // One telemetry block into a reading (pure: the self test feeds it made-up blocks). prev: the last block's counters.
            internal static string Fill(IntPtr t, Last prev, out Last now, CardReading r)
            {
                now = new Last(); var seen = new List<string>();
                double? item(int at)
                {
                    if (Marshal.ReadByte(t, at) == 0) return null;
                    int type = Marshal.ReadInt32(t, at + 8);
                    if (type == TypeDouble) return BitConverter.Int64BitsToDouble(Marshal.ReadInt64(t, at + 16));
                    if (type == TypeInt64 || type == TypeUInt64) return (double)(ulong)Marshal.ReadInt64(t, at + 16);
                    return null;
                }
                double? time = item(TimeStamp); now.Time = time ?? 0;
                double dt = time != null && prev != null && prev.Time > 0 ? time.Value - prev.Time : 0;
                double? rate(double? v, bool had, double was) => v != null && had && dt > 0 && v.Value >= was ? (v.Value - was) / dt : (double?)null;
                var gj = item(GpuEnergy); var cj = item(CardEnergy); var gb = item(GlobalBusy); var rb = item(RenderBusy);
                if (gj != null) { now.GpuJ = gj.Value; now.HasGpuJ = true; seen.Add("gpu_energy"); }
                if (cj != null) { now.CardJ = cj.Value; now.HasCardJ = true; seen.Add("card_energy"); }
                if (gb != null) { now.Busy = gb.Value; now.HasBusy = true; seen.Add("busy"); }
                if (rb != null) { now.Render = rb.Value; now.HasRender = true; seen.Add("render_busy"); }
                // board power where the card gives it, else the chip's (less than the board)
                var card = rate(cj, prev?.HasCardJ == true, prev?.CardJ ?? 0); var chip = rate(gj, prev?.HasGpuJ == true, prev?.GpuJ ?? 0);
                if (card > 0.5 && card < 1500) { r.PowerW = card; r.PowerKind = "board"; } else if (chip > 0.5 && chip < 1500) { r.PowerW = chip; r.PowerKind = "chip"; }
                // how busy: the 3D/compute engines (what Windows' 3D counter means), else any engine
                var busy = rate(rb, prev?.HasRender == true, prev?.Render ?? 0) ?? rate(gb, prev?.HasBusy == true, prev?.Busy ?? 0);
                if (busy != null) r.Busy = Math.Max(0, Math.Min(100, busy.Value * 100));
                var v = item(GpuClock); if (v > 0) { r.CoreMhz = Math.Round(v.Value, 1); seen.Add("clock"); }
                v = item(VramEffective) ?? item(VramClock); if (v > 0) { r.MemMhz = Math.Round(v.Value, 1); seen.Add("vram_clock"); }
                v = item(GpuTemp); if (v > 0) { r.Temp = v; seen.Add("temp"); }
                v = item(VramTemp); if (v > 0) { r.MemTemp = v; seen.Add("vram_temp"); }
                v = item(GpuVoltage); if (v > 0) { r.Volts = v; seen.Add("volts"); }
                for (int i = 0; i < FanCount; i++) { v = item(Fans + i * ItemSize); if (v > 0) { r.FanRpm = v; seen.Add("fan"); break; } }
                // why the card held its clock back, in nvidia-smi's bits: power 0x4, heat 0x20, current 0x8 (hardware slowdown)
                int o = 0; if (Marshal.ReadByte(t, PowerLimited) != 0) o |= 0x4; if (Marshal.ReadByte(t, TempLimited) != 0) o |= 0x20; if (Marshal.ReadByte(t, CurrentLimited) != 0) o |= 0x8;
                r.Throttle = o;
                return "igcl=[" + string.Join(",", seen) + "]";
            }
        }

        // The driver's own shader cache of a card's maker (the compiled shaders the driver keeps for every game), and its size.
        public static string[] DriverCacheDirs(Card c)
        {
            var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var dirs = new List<string>();
            if (c?.Vendor == "nvidia") dirs.AddRange(new[] { Path.Combine(la, @"NVIDIA\DXCache"), Path.Combine(la, @"NVIDIA\GLCache") });
            else if (c?.Vendor == "amd")
            {
                dirs.AddRange(new[] { Path.Combine(la, @"AMD\DxCache"), Path.Combine(la, @"AMD\DxcCache"), Path.Combine(la, @"AMD\VkCache"), Path.Combine(la, @"AMD\GLCache") });
                var ll = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow");
                dirs.AddRange(new[] { Path.Combine(ll, @"AMD\DxCache"), Path.Combine(ll, @"AMD\DxcCache") });
            }
            else if (c?.Vendor == "intel")
            {
                // Intel's driver keeps its D3D12 cache in LocalLow (AppData\LocalLow\Intel\ShaderCache), and a shared one in ProgramData
                var ll = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow");
                dirs.AddRange(new[] { Path.Combine(ll, @"Intel\ShaderCache"), Path.Combine(la, @"Intel\ShaderCache"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Intel\ShaderCache") });
            }
            return dirs.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        public static long DriverCacheBytes(Card c)
        {
            long n = 0; foreach (var d in DriverCacheDirs(c)) try { n += new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => { try { return f.Length; } catch { return 0L; } }); } catch { }
            return n;
        }
        public static string MakerName(Card c) => c?.Vendor == "nvidia" ? "NVIDIA" : c?.Vendor == "amd" ? "AMD" : c?.Vendor == "intel" ? "Intel" : "the driver";

        // One line per card, with a reading now (the agent tool gpu_cards and the self test).
        public static List<Dictionary<string, object>> Describe()
        {
            var o = new List<Dictionary<string, object>>();
            foreach (var c in Cards())
            {
                var keep = new Dictionary<string, PerformanceCounter>(); Read(c, keep); Thread.Sleep(300); var r = Read(c, keep);
                o.Add(new Dictionary<string, object>
                {
                    ["name"] = c.Name, ["maker"] = c.Vendor, ["luids"] = c.Luids.Cast<object>().ToList(), ["pci_bus"] = c.Bus, ["software"] = c.Software,
                    ["driver_windows"] = c.Driver, ["driver"] = c.DriverShown, ["vram_mb"] = Math.Round(c.VramMb),
                    ["now"] = new Dictionary<string, object> { ["power_w"] = r.PowerW, ["power_kind"] = r.PowerKind, ["power_share_pct"] = r.PowerShare, ["temperature_c"] = r.Temp, ["hotspot_c"] = r.Hotspot,
                        ["core_mhz"] = r.CoreMhz, ["memory_mhz"] = r.MemMhz, ["busy_pct"] = r.Busy, ["memory_used_mb"] = r.MemUsedMb == null ? null : (object)Math.Round(r.MemUsedMb.Value), ["fan_pct"] = r.FanPct, ["fan_rpm"] = r.FanRpm, ["volts"] = r.Volts, ["throttle"] = r.Throttle },
                    ["amd_adl"] = c.Vendor == "amd" && Adl.Diag.TryGetValue(c.Bus, out var dg) ? dg : null,
                    ["intel_igcl"] = c.Vendor == "intel" && Igcl.Diag.TryGetValue(c.Luid, out var ig) ? ig : null,
                });
            }
            if (Adl.Problem != null && Cards().Any(c => c.Vendor == "amd")) o.Add(new Dictionary<string, object> { ["note"] = Adl.Problem });
            if (Igcl.Problem != null && Cards().Any(c => c.Vendor == "intel")) o.Add(new Dictionary<string, object> { ["note"] = Igcl.Problem });
            return o;
        }
    }
}
