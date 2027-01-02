// This PC as Linux describes it, for the reports: /proc, /sys, udev's copy of the memory modules' own data (no
// administrator rights are needed for any of it), and the screens from X11.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Ltl
{
    public sealed class LinuxPcFacts : IPcFacts
    {
        readonly LinuxCards cards;
        public LinuxPcFacts(LinuxCards cards) { this.cards = cards; }
        Dictionary<string, object> known; DateTime knownAt;

        public string CpuName() => Hardware().TryGetValue("cpu", out var n) ? n as string : null;
        public Dictionary<string, object> Hardware()
        {
            if (known != null && (DateTime.Now - knownAt).TotalMinutes < 10) return known;
            var h = new Dictionary<string, object> { ["os"] = "Linux", ["system"] = $"{Release("PRETTY_NAME")} (kernel {Kernel()})", ["kernel"] = Kernel() };
            var cpu = Sys.Lines("/proc/cpuinfo").Select(l => l.Split(new[] { ':' }, 2)).Where(p => p.Length == 2).ToLookup(p => p[0].Trim(), p => p[1].Trim());
            h["cpu"] = cpu["model name"].FirstOrDefault(); h["cpu_cores"] = int.TryParse(cpu["cpu cores"].FirstOrDefault(), out var cores) ? cores : (object)null;
            h["cpu_threads"] = Environment.ProcessorCount;
            h["cpu_max_mhz"] = BaseMhz();
            var all = cards.All(); var main = cards.Main();
            if (main != null)
            {
                h["gpu"] = main.Name; h["gpu_maker"] = main.Vendor; h["gpu_driver"] = h["gpu_driver_maker"] = main.DriverShown; h["gpu_vram_gb"] = main.VramMb > 0 ? Math.Round(main.VramMb / 1024) : (object)null;
                if (all.Count > 1) h["other_gpus"] = string.Join(", ", all.Where(c => c != main).Select(c => c.Name));
            }
            var screen = XScreens.Main(); if (screen != null) h["display"] = $"{screen.Width}x{screen.Height}" + (screen.Hz > 0 ? $" at {Math.Round(screen.Hz)} Hz" : "");
            h["display_gpu"] = cards.Drives(screen?.Name)?.Name;
            if (all.Count > 1) h["desktop_gpu"] = cards.DesktopCard()?.Name;   // (every picture goes over this card on its way to the screen)
            h["ram_gb"] = Math.Round(Sys.Numbers("/proc/meminfo").GetValueOrDefault("MemTotal") / 1048576.0);
            var sticks = Memory("SIZE"); if (sticks.Count > 0) { h["ram_gb"] = Math.Round(sticks.Sum() / (1L << 30)); h["ram_sticks"] = sticks.Count; h["ram_mts"] = Memory("CONFIGURED_SPEED_MTS").DefaultIfEmpty(0).Max(); }
            h["system_last_update"] = LastUpdate(); if (DriverDate(main?.Vendor) is string made) h["gpu_driver_date"] = made;
            h["power_plan"] = Power(); h["game_drive"] = Drive(Lab.GameDir);
            h["motherboard"] = $"{Sys.Text("/sys/devices/virtual/dmi/id/board_vendor")} {Sys.Text("/sys/devices/virtual/dmi/id/board_name")}".Trim();
            known = h; knownAt = DateTime.Now; return h;
        }

        // The newest thing the system's packages changed: a result that moved can be traced to it. Debian's family writes every change
        // down; of the others the day is told, by the file that every change writes to.
        static string LastUpdate()
        {
            try
            {
                var last = File.Exists("/var/log/dpkg.log") ? U.Tail("/var/log/dpkg.log", 400).Select(l => Regex.Match(l, @"^(\d{4}-\d\d-\d\d) \S+ status installed ([^\s:]+)\S* (\S+)")).LastOrDefault(m => m.Success) : null;
                if (last != null) return $"{last.Groups[2].Value} {last.Groups[3].Value} on {last.Groups[1].Value}";
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            var file = new[] { "/var/lib/dpkg/status", "/var/lib/rpm/rpmdb.sqlite", "/usr/lib/sysimage/rpm/rpmdb.sqlite", "/usr/lib/sysimage/rpm/Packages.db", "/var/log/pacman.log" }.FirstOrDefault(File.Exists);
            return file == null ? null : "packages changed on " + File.GetLastWriteTime(file).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        // The day the card's driver was made: NVIDIA's says it itself, of Mesa's the file's own day is told.
        internal static string DriverDate(string vendor, string version = null)
        {
            if (vendor == "nvidia") { var m = Regex.Match(version ?? Sys.Text("/proc/driver/nvidia/version") ?? "", @" \w{3} (\w{3}) +(\d+) [\d:]+ \w+ (\d{4})"); return m.Success && DateTime.TryParseExact($"{m.Groups[2].Value} {m.Groups[1].Value} {m.Groups[3].Value}", "d MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null; }
            var name = vendor == "amd" ? "libvulkan_radeon.so" : vendor == "intel" ? "libvulkan_intel.so" : null; if (name == null) return null;
            var file = new[] { "/usr/lib/x86_64-linux-gnu", "/usr/lib64", "/usr/lib" }.Select(f => Path.Combine(f, name)).FirstOrDefault(File.Exists); return file == null ? null : File.GetLastWriteTime(file).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        // What of this system changes how a game runs (read only).
        public Dictionary<string, object> SystemFacts()
        {
            var d = new Dictionary<string, object> { ["os"] = "Linux", ["system"] = Release("PRETTY_NAME"), ["kernel"] = Kernel(), ["power_plan"] = Power() };
            d["desktop"] = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") + (Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") is { Length: > 0 } kind ? $" ({kind})" : "");
            d["cpu_energy_preference"] = Sys.Text("/sys/devices/system/cpu/cpu0/cpufreq/energy_performance_preference");
            d["huge_pages"] = Chosen(Sys.Text("/sys/kernel/mm/transparent_hugepage/enabled"));
            d["game_drive"] = Drive(Lab.GameDir);
            if (Memory(out var used, out var limit, out var free)) { d["commit_limit_gb"] = Math.Round(limit / 1024, 1); d["committed_now_gb"] = Math.Round(used / 1024, 1); d["ram_free_now_gb"] = Math.Round(free / 1024, 1); }
            d["swap_gb"] = Math.Round(Sys.Numbers("/proc/meminfo").GetValueOrDefault("SwapTotal") / 1048576.0, 1);
            d["swap_used_gb"] = Math.Round((Sys.Numbers("/proc/meminfo").GetValueOrDefault("SwapTotal") - Sys.Numbers("/proc/meminfo").GetValueOrDefault("SwapFree")) / 1048576.0, 1);
            d["cpu_governor"] = Sys.Text("/sys/devices/system/cpu/cpu0/cpufreq/scaling_governor");
            // (the CPU's guards against Spectre and its kin: Linux' nearest to Windows' virtualization security, a few percent of CPU)
            d["cpu_mitigations"] = System.Text.RegularExpressions.Regex.IsMatch(" " + (Sys.Text("/proc/cmdline") ?? "") + " ", @"\smitigations=off\s") ? "off" : "on";
            d["game_mode"] = GameMode(Sys.Ask("gamemoded", "--status"));
            return d;
        }
        // (its answer may be an error, such as with no session to ask: that is not "in use")
        internal static string GameMode(string said) => said == null ? "not installed" : said.Contains("inactive") ? "installed, not in use now" : said.Contains("is active") ? "in use now" : "installed, not told whether it is in use";
        public List<Tuple<string, double, string>> Gpus() => cards.All().Select(c => Tuple.Create(c.Name, c.VramMb / 1024, c.DriverShown)).ToList();
        public double CardMemoryMb() => cards.All().Select(c => c.VramMb).DefaultIfEmpty(0).Max();
        // In use: RAM and swap that are taken and cannot simply be dropped. (Linux's own "Committed_AS" counts memory programs
        // only reserved, and it does not close programs at a limit of it, so it says nothing about running out.)
        public bool Memory(out double usedMb, out double limitMb, out double freeMb)
        {
            var m = Sys.Numbers("/proc/meminfo"); long total = m.GetValueOrDefault("MemTotal"), left = m.GetValueOrDefault("MemAvailable"), swap = m.GetValueOrDefault("SwapTotal"), swapLeft = m.GetValueOrDefault("SwapFree");
            usedMb = (total - left + swap - swapLeft) / 1024.0; limitMb = (total + swap) / 1024.0; freeMb = left / 1024.0; return total > 0;
        }
        // Linux' own measure of running short (pressure stall information): "some avg10" is the share of the last 10 s in which
        // at least one program waited for memory (pages read back from swap or files, memory freed for it).
        public double? MemoryStall()
        {
            var m = System.Text.RegularExpressions.Regex.Match(Sys.Text("/proc/pressure/memory") ?? "", @"^some avg10=([\d.]+)");
            return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : (double?)null;
        }

        // The processor's base clock, as Windows tells it (not its boost). AMD: its nominal clock; Intel: its base; neither told: its highest.
        static long? BaseMhz()
        {
            const string cpu = "/sys/devices/system/cpu/cpu0/";
            return Sys.Whole(cpu + "cpufreq/base_frequency") / 1000 ?? (Sys.Whole(cpu + "acpi_cppc/nominal_freq") is > 0 and var nominal ? nominal : (long?)null) ?? Sys.Whole(cpu + "cpufreq/cpuinfo_max_freq") / 1000;
        }
        static string Kernel() => Sys.Text("/proc/sys/kernel/osrelease");
        static string Release(string name) => Sys.Lines("/etc/os-release").Where(l => l.StartsWith(name + "=")).Select(l => l.Substring(name.Length + 1).Trim('"')).FirstOrDefault();
        static string Power()
        {
            var plan = Regex.Match(Sys.Ask("system76-power", "profile") ?? "", @"Power Profile:\s*(\S+)"); if (plan.Success) return plan.Groups[1].Value;
            var other = Sys.Ask("powerprofilesctl", "get")?.Trim(); if (!string.IsNullOrEmpty(other)) return other;
            var governor = Sys.Text("/sys/devices/system/cpu/cpu0/cpufreq/scaling_governor"); return string.IsNullOrEmpty(governor) ? "" : "CPU governor " + governor;
        }
        static string Chosen(string choices) => Regex.Match(choices ?? "", @"\[(\w+)\]") is { Success: true } m ? m.Groups[1].Value : choices;   // ("always [madvise] never")
        // One number of each memory module, as the modules told the mainboard (udev reads it once at the start).
        static List<double> Memory(string what) => Regex.Matches(Sys.Ask("udevadm", "info /sys/devices/virtual/dmi/id") ?? "", $@"MEMORY_DEVICE_\d+_{what}=(\d+)").Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Where(v => v > 0).ToList();
        // The kernel's name for what a folder is on, from findmnt's: of a btrfs drive it adds the folder in it ("/dev/nvme0n1p3[/home]"), and an
        // encrypted drive or a volume is a link to its real name (/dev/mapper/luks-... to /dev/dm-0).
        internal static string Block(string source) { var s = Regex.Replace((source ?? "").Trim(), @"\[.*\]$", ""); return Path.GetFileName(s.StartsWith("/") ? Sys.Link(s) ?? s : s); }
        // The disk's own part below such layers.
        static string Under(string block) { for (int i = 0; i < 8; i++) { var s = Sys.Folders($"/sys/class/block/{block}/slaves").OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault(); if (s == null) break; block = Path.GetFileName(s); } return block; }
        // The drive a folder is on: its name, kind and file system. (A Windows drive is read through a program of its own on Linux, which loading times show.)
        internal static string Drive(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
            var at = (Sys.Ask("findmnt", $"-no SOURCE,FSTYPE -T {U.Quote(folder)}") ?? "").Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries); if (at.Length < 2) return null;
            var part = Sys.Link("/sys/class/block/" + Under(Block(at[0]))); if (part == null) return $"{at[0]} ({at[1]})";
            var disk = File.Exists(Path.Combine(part, "partition")) ? Path.GetDirectoryName(part) : part;
            var kind = Path.GetFileName(disk).StartsWith("nvme") ? "NVMe" : Sys.Text(Path.Combine(disk, "queue", "rotational")) == "1" ? "HDD" : "SSD";
            return $"{(Sys.Text(Path.Combine(disk, "device", "model")) is { Length: > 0 } model ? model : at[0])} ({kind}, {(at[1] == "fuseblk" ? "a Windows drive (NTFS)" : at[1])})";
        }
    }

    sealed class XScreen { public string Name; public int X, Y, Width, Height; public double Hz; public bool Primary; public (int Width, int Height) Mm; }
    // The screens as programs under X11 see them, a game among them.
    static class XScreens
    {
        // The one marked primary, else the largest.
        public static XScreen Main() { var all = All(); return all.FirstOrDefault(s => s.Primary) ?? all.OrderByDescending(s => (long)s.Width * s.Height).FirstOrDefault(); }
        static readonly X11Windows own = new X11Windows(); internal static bool ByItself;   // (ByItself: for the check)
        // What xrandr says, or the same words from the X server itself where that program is missing.
        internal static string[] Said()
        {
            var said = ByItself ? null : Sys.Ask("xrandr", "--current");
            if (said == null && X11Windows.Here) try { said = own.Screens(); } catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException || e is InvalidOperationException) { Diagnostics.Skipped(e); }
            return (said ?? "").Split('\n');
        }
        public static List<XScreen> All()
        {
            var l = new List<XScreen>(); XScreen now = null;
            foreach (var line in Said())
            {
                var m = Regex.Match(line, @"^(\S+) connected (primary )?(\d+)x(\d+)\+(-?\d+)\+(-?\d+)");
                if (m.Success) { var mm = Regex.Match(line, @"(\d+)mm x (\d+)mm"); l.Add(now = new XScreen { Mm = mm.Success ? (int.Parse(mm.Groups[1].Value), int.Parse(mm.Groups[2].Value)) : default, Name = m.Groups[1].Value, Primary = m.Groups[2].Success, Width = int.Parse(m.Groups[3].Value), Height = int.Parse(m.Groups[4].Value), X = int.Parse(m.Groups[5].Value), Y = int.Parse(m.Groups[6].Value) }); continue; }
                var hz = Regex.Match(line, @"^\s+\d+x\d+\S*\s.*?([\d.]+)\*"); if (hz.Success && now != null && now.Hz == 0) now.Hz = double.Parse(hz.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            return l;
        }
    }
}
