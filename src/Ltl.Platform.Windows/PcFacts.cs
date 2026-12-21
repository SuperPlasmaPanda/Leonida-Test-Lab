// This PC as Windows describes it (WMI and the registry): the hardware, and the settings that change how a game runs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Ltl
{
    public sealed class WindowsPcFacts : IPcFacts
    {
        Dictionary<string, object> IPcFacts.Hardware() => Hardware();
        Dictionary<string, object> IPcFacts.SystemFacts() => WindowsFacts();
        string IPcFacts.CpuName() => Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "") as string;
        public List<Tuple<string, double, string>> Gpus() => Displays().Select(x => Tuple.Create(x.Item1, x.Item2, x.Item3)).ToList();
        double IPcFacts.CardMemoryMb() => CardMemoryMb();
        public bool Memory(out double committedMb, out double limitMb, out double ramFreeMb) => ZWin.Memory(out committedMb, out limitMb, out ramFreeMb);
        public double? MemoryStall() => null;

        static string Wmi(string cls, string prop, string ns = null, string where = null)
        {
            try
            {
                using (var s = new ManagementObjectSearcher(ns ?? "root\\cimv2", $"SELECT {prop} FROM {cls}" + (where != null ? " WHERE " + where : "")))
                    foreach (ManagementObject o in s.Get()) return Convert.ToString(o[prop])?.Trim();
            }
            catch { }
            return null;
        }
        static List<ManagementObject> WmiAll(string cls, string ns = null, string where = null)
        {
            var l = new List<ManagementObject>();
            try { using (var s = new ManagementObjectSearcher(ns ?? "root\\cimv2", "SELECT * FROM " + cls + (where != null ? " WHERE " + where : ""))) foreach (ManagementObject o in s.Get()) l.Add(o); } catch { }
            return l;
        }

        static Dictionary<string, object> hwCache; static DateTime hwAt;
        // Every graphics card, the one with the most video memory first (the one the game uses): name, video memory GB, driver.
        public static List<Tuple<string, double, string, ManagementObject>> Displays()
        {
            var vr = new Dictionary<string, double>();
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    foreach (var sk in k.GetSubKeyNames()) { try { using (var s = k.OpenSubKey(sk)) { var d = s?.GetValue("DriverDesc") as string; var m = CardFacts.Bytes(s?.GetValue("HardwareInformation.qwMemorySize")) ?? CardFacts.Bytes(s?.GetValue("HardwareInformation.MemorySize")); if (d != null && m > 0) vr[d] = m.Value; } } catch { } }
            }
            catch { }
            return WmiAll("Win32_VideoController").Where(g => !Regex.IsMatch(Convert.ToString(g["Name"]), "Basic|Virtual|Parsec|Remote|Meta"))
                .Select(g => { var n = Convert.ToString(g["Name"]); return Tuple.Create(n, (vr.TryGetValue(n, out var v) ? v : Convert.ToDouble(g["AdapterRAM"] ?? 0)) / (1L << 30), Convert.ToString(g["DriverVersion"]), g); })
                .OrderByDescending(t => t.Item2).ToList();
        }
        // This PC: everything that changes a benchmark. Read only.
        public static Dictionary<string, object> Hardware()
        {
            if (hwCache != null && (DateTime.Now - hwAt).TotalMinutes < 10) return hwCache;
            var h = new Dictionary<string, object>();
            try
            {
                var cpu = WmiAll("Win32_Processor").FirstOrDefault();
                if (cpu != null) { h["cpu"] = Convert.ToString(cpu["Name"]).Trim(); h["cpu_cores"] = cpu["NumberOfCores"]; h["cpu_threads"] = cpu["NumberOfLogicalProcessors"]; h["cpu_max_mhz"] = cpu["MaxClockSpeed"]; }
                // (the card games draw on first: the one the last run drew on, else the one with the most memory; Gpu.Main)
                var gl = Displays(); Card main = null; try { main = Gpu.Main(); } catch { }
                var mi = main == null ? -1 : gl.FindIndex(x => string.Equals(Convert.ToString(x.Item4["PNPDeviceID"]), main.Pnp, StringComparison.OrdinalIgnoreCase));
                if (mi > 0) { var x0 = gl[mi]; gl.RemoveAt(mi); gl.Insert(0, x0); }
                var g0 = gl.Count > 0 ? gl[0].Item4 : null;
                if (main != null) { h["gpu_maker"] = main.Vendor; h["gpu_driver_maker"] = main.DriverShown; }
                if (g0 != null)
                {
                    string gn = Convert.ToString(g0["Name"]);
                    h["gpu"] = gn; h["gpu_driver"] = g0["DriverVersion"];
                    { var dd = Convert.ToString(g0["DriverDate"]); if (dd.Length >= 8) h["gpu_driver_date"] = $"{dd.Substring(0, 4)}-{dd.Substring(4, 2)}-{dd.Substring(6, 2)}"; }
                    h["gpu_vram_gb"] = gl[0].Item2 > 0 ? (object)Math.Round(gl[0].Item2) : null;
                    if (gl.Count > 1) h["other_gpus"] = string.Join(", ", gl.Skip(1).Select(x => x.Item1));
                    h["display"] = $"{g0["CurrentHorizontalResolution"]}x{g0["CurrentVerticalResolution"]} at {g0["CurrentRefreshRate"]} Hz";
                }
                var mem = WmiAll("Win32_PhysicalMemory");
                h["ram_gb"] = Math.Round(mem.Sum(m => Convert.ToDouble(m["Capacity"] ?? 0)) / (1L << 30));
                h["ram_sticks"] = mem.Count;
                h["ram_mts"] = mem.Select(m => Convert.ToInt32(m["ConfiguredClockSpeed"] ?? 0)).DefaultIfEmpty(0).Max();
                // (the full build number changes with every Windows update: a result that moved can be traced to one)
                var ubr = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", null);
                h["windows"] = $"{Wmi("Win32_OperatingSystem", "Caption")} (build {Wmi("Win32_OperatingSystem", "BuildNumber")}{(ubr != null ? "." + ubr : "")})";
                try { var fix = WmiAll("Win32_QuickFixEngineering").Select(q => new { id = Convert.ToString(q["HotFixID"]), on = DateTime.TryParse(Convert.ToString(q["InstalledOn"]), U.Inv, System.Globalization.DateTimeStyles.None, out var d) ? d : DateTime.MinValue }).OrderByDescending(q => q.on).FirstOrDefault(); if (fix != null && fix.on > DateTime.MinValue) h["windows_last_update"] = $"{fix.id} on {fix.on:yyyy-MM-dd}"; } catch (Exception e) { h["windows_last_update"] = "not read: " + e.Message; }
                var hw = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null);
                h["gpu_scheduling"] = hw is int i1 ? (i1 == 2 ? "on" : i1 == 1 ? "off" : "default") : "default";
                var gm = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AutoGameModeEnabled", null);
                h["game_mode"] = gm is int i2 && i2 == 0 ? "off" : "on";
                var pp = U.Run("powercfg.exe", "/getactivescheme", null, 10000);
                var mm = Regex.Match(pp, @"\((.+)\)"); if (mm.Success) h["power_plan"] = mm.Groups[1].Value;
                try
                {
                    var drive = Path.GetPathRoot(Lab.GameDir).TrimEnd('\\', ':');
                    var ns = "root\\Microsoft\\Windows\\Storage";
                    var part = WmiAll("MSFT_Partition", ns, $"DriveLetter='{drive}'").FirstOrDefault();
                    var num = part != null ? Convert.ToString(part["DiskNumber"]) : null;
                    var disk = num != null ? WmiAll("MSFT_Disk", ns, $"Number={num}").FirstOrDefault() : null;
                    var pd = num != null ? WmiAll("MSFT_PhysicalDisk", ns, $"DeviceId='{num}'").FirstOrDefault() : null;
                    string media = pd == null ? "" : (Convert.ToInt32(pd["MediaType"] ?? 0) == 4 ? "SSD" : Convert.ToInt32(pd["MediaType"] ?? 0) == 3 ? "HDD" : "Unspecified");
                    int bt = disk != null ? Convert.ToInt32(disk["BusType"] ?? 0) : 0;
                    string bus = bt == 17 ? "NVMe" : bt == 11 ? "SATA" : bt == 7 ? "USB" : bt == 8 ? "RAID" : bt.ToString();
                    h["game_drive"] = $"{drive}: {disk?["FriendlyName"]} ({media}, {bus})";
                }
                catch { }
                h["motherboard"] = $"{Wmi("Win32_BaseBoard", "Manufacturer")} {Wmi("Win32_BaseBoard", "Product")}";
            }
            catch (Exception e) { h["error"] = e.Message; }
            hwCache = h; hwAt = DateTime.Now;
            return h;
        }

        // Windows settings that change how a game runs (read only; nothing is changed).
        public static Dictionary<string, object> WindowsFacts()
        {
            var d = new Dictionary<string, object>();
            Func<Microsoft.Win32.RegistryKey, string, string, object> rg = (root, key, name) => { try { using (var k = root.OpenSubKey(key)) return k?.GetValue(name); } catch { return null; } };
            try
            {
                var hags = rg(Microsoft.Win32.Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"); d["hardware_accelerated_gpu_scheduling"] = hags == null ? "not set" : Convert.ToInt32(hags) == 2 ? "on" : "off";
                var gm = rg(Microsoft.Win32.Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled"); d["game_mode"] = gm == null ? "on (default)" : Convert.ToInt32(gm) == 1 ? "on" : "off";
                var plan = Convert.ToString(rg(Microsoft.Win32.Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes", "ActivePowerScheme"));
                var pname = Convert.ToString(rg(Microsoft.Win32.Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\" + plan, "FriendlyName")); if (pname.Contains(",")) pname = pname.Substring(pname.LastIndexOf(',') + 1);
                d["power_plan"] = plan == "381b4222-f694-41f0-9685-ff5bb260df2e" ? "Balanced" : plan == "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" ? "High performance" : plan == "a1841308-3541-4fab-bc81-f71556f20b4a" ? "Power saver" : pname != "" ? pname : plan;
                var vbs = rg(Microsoft.Win32.Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity"); d["virtualization_based_security"] = vbs != null && Convert.ToInt32(vbs) == 1 ? "on" : "off";
                var pfs = rg(Microsoft.Win32.Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles") as string[]; d["page_file_setting"] = pfs == null ? "" : string.Join("; ", pfs);
                double cm, lim, free; if (ZWin.Memory(out cm, out lim, out free)) { d["commit_limit_gb"] = Math.Round(lim / 1024, 1); d["committed_now_gb"] = Math.Round(cm / 1024, 1); d["ram_free_now_gb"] = Math.Round(free / 1024, 1); }
                d["page_file_size_mb"] = Wmi("Win32_PageFileUsage", "AllocatedBaseSize"); d["page_file_peak_use_mb"] = Wmi("Win32_PageFileUsage", "PeakUsage");
                d["windows_build"] = Convert.ToString(rg(Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild")) + "." + Convert.ToString(rg(Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR"));
            }
            catch (Exception e) { d["error"] = e.Message; }
            return d;
        }

        // The largest graphics card's own memory, from where Windows keeps it for every make of card. 0: not known.
        static double CardMemoryMb()
        {
            double best = 0;
            try
            {
                using (var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    if (cls != null)
                        foreach (var n in cls.GetSubKeyNames().Where(x => Regex.IsMatch(x, @"^\d{4}$")))
                            using (var k = cls.OpenSubKey(n))
                            {
                                var mb = CardFacts.Bytes(k?.GetValue("HardwareInformation.qwMemorySize")) ?? CardFacts.Bytes(k?.GetValue("HardwareInformation.MemorySize"));
                                if (mb > 0) best = Math.Max(best, mb.Value / 1048576.0);
                            }
            }
            catch { }
            return best;
        }
    }
}
