// The graphics cards on Linux. Which there are: /sys/class/drm. NVIDIA's readings come from nvidia-smi, as on Windows;
// AMD's and Intel's from the files their drivers keep in /sys. Which card a game draws on: the one it holds memory on.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ltl
{
    public sealed class LinuxCards : ICards
    {
        static readonly Dictionary<string, string> numbers = new Dictionary<string, string>();   // (PCI address: the number nvidia-smi's lists give the card)
        static string NumberOf(Card c) { lock (numbers) return c.Pnp is { Length: >= 12 } at ? numbers.GetValueOrDefault(at.Substring(at.Length - 12)) : null; }
        List<Card> cards; DateTime cardsAt; readonly object once = new object();
        public string NvidiaSmi => Sys.Program("nvidia-smi");

        // The most video memory first. An NVIDIA card whose driver did not answer this time (busy, or the PC only just started) is asked
        // again after a while: kept without its memory it would stand behind any other card, and games would start on that one.
        public List<Card> All() { lock (once) { if (cards == null || Unanswered(cards) && (DateTime.UtcNow - cardsAt).TotalSeconds > 20) { cards = InOrder(Read()); cardsAt = DateTime.UtcNow; } return cards; } }
        internal static bool Unanswered(List<Card> all) => all.Any(c => c.Vendor == "nvidia" && c.VramMb <= 0 && c.Driver == "nvidia");
        // (one that did not answer comes first: its driver is NVIDIA's own, which no card of the processor's has)
        internal static List<Card> InOrder(List<Card> all) => all.OrderByDescending(c => Unanswered(new List<Card> { c })).ThenBy(c => c.Integrated).ThenByDescending(c => c.VramMb).ToList();   // (one inside the processor last: some PCs lend it more memory than a small card has)
        static string Device(Card c) => c.Pnp;   // (its folder in /sys)
        // Read by NVIDIA's own driver and nvidia-smi: not a card of theirs that the kernel's free driver runs.
        internal static bool ByNvidia(Card c) => c?.Vendor == "nvidia" && !Regex.IsMatch(c.Driver ?? "", "(?i)^(nouveau|nova)");

        List<Card> Read()
        {
            var smi = new Dictionary<string, string[]>();   // (by the whole PCI address: two cards can sit on buses of the same number)
            foreach (var l in (Sys.Ask("nvidia-smi", "--query-gpu=pci.bus_id,name,driver_version,memory.total,index --format=csv,noheader,nounits") ?? "").Split('\n').Select(x => x.Split(',').Select(y => y.Trim()).ToArray()).Where(x => x.Length == 5))
                if (l[0].Length >= 12) { var address = l[0].Substring(l[0].Length - 12).ToLowerInvariant(); smi[address] = l; lock (numbers) numbers[address] = l[4]; }
            var found = new List<Card>();
            foreach (var d in Sys.Folders("/sys/class/drm", "card*").Where(x => Regex.IsMatch(Path.GetFileName(x), @"^card\d+$")))
            {
                var dev = Sys.Link(Path.Combine(d, "device")); var at = Regex.Match(dev ?? "", @"([0-9a-f]{4}):([0-9a-f]{2}):([0-9a-f]{2})\.([0-7])$"); if (!at.Success) continue;
                int hex(string file) => Convert.ToInt32(Sys.Text(Path.Combine(dev, file)) ?? "0", 16);
                var c = new Card { Pnp = dev, VendorId = hex("vendor"), DeviceId = hex("device"), Bus = Convert.ToInt32(at.Groups[2].Value, 16), Slot = Convert.ToInt32(at.Groups[3].Value, 16), Function = int.Parse(at.Groups[4].Value) };
                c.Vendor = c.VendorId == 0x10de ? "nvidia" : c.VendorId == 0x1002 ? "amd" : c.VendorId == 0x8086 ? "intel" : "other";
                if (c.Vendor == "nvidia" && smi.TryGetValue(at.Value, out var n)) { c.Name = n[1]; c.Driver = c.DriverShown = n[2]; U.TryD(n[3], out c.VramMb); }
                else
                {
                    c.Name = (c.Vendor == "amd" ? AmdName(Sys.Text("/usr/share/libdrm/amdgpu.ids"), c.DeviceId, hex("revision")) ?? AmdCard.KnownName(c.DeviceId, hex("revision")) : null) ?? PciName(at.Value) ?? $"{CardFacts.MakerName(c)} card {c.DeviceId:x4}"; c.VramMb = (Sys.Whole(Path.Combine(dev, "mem_info_vram_total")) ?? 0) / 1048576.0;
                    c.Driver = Path.GetFileName(Sys.Link(Path.Combine(dev, "driver")) ?? ""); if (c.Vendor == "amd") c.Integrated = InProcessor(dev);
                    if (c.Vendor == "intel" && Sys.Folders(Path.Combine(dev, "drm"), "renderD*").FirstOrDefault() is string node) c.VramMb = IntelMb("/dev/dri/" + Path.GetFileName(node), c.Driver); c.DriverShown = c.Driver == "nvidia" ? Sys.Text("/sys/module/nvidia/version") ?? "NVIDIA (version not told)" : $"Mesa {MesaVersion() ?? "(version not told)"} ({c.Driver})";
                }
                found.Add(c);
            }
            return found;
        }
        // The memory of an Intel card: its driver keeps the size in no file, and is asked as Mesa asks it (the kernel's drm/xe_drm.h and
        // drm/i915_drm.h). Without it an Arc card stood behind the processor's own one, and games started on that. 0: none of its own.
        [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)] static extern unsafe int ioctl(int file, nuint what, void* with);
        internal static unsafe double IntelMb(string node, string driver)
        {
            try
            {
                using var f = File.OpenHandle(node, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite); int file = (int)f.DangerousGetHandle(); var b = new byte[4096]; const int region = 88, size = 8; int head;
                fixed (byte* to = b)
                {
                    if (driver == "xe") { var q = stackalloc ulong[5]; ((uint*)q)[2] = 1; if (ioctl(file, 0xc0286440, q) != 0 || ((uint*)q)[3] > b.Length) return 0; q[2] = (ulong)to; if (ioctl(file, 0xc0286440, q) != 0) return 0; head = 8; }   // (first how long the answer is, then the answer)
                    else if (driver == "i915") { var item = stackalloc ulong[3]; item[0] = 4; ((int*)item)[2] = b.Length; item[2] = (ulong)to; var q = stackalloc ulong[2]; q[0] = 1; q[1] = (ulong)item; if (ioctl(file, 0xc0106479, q) != 0 || ((int*)item)[2] <= 0) return 0; head = 16; }
                    else return 0;
                }
                double mb = 0; for (int i = 0, n = BitConverter.ToInt32(b, 0); i < n && head + (i + 1) * region <= b.Length; i++) if (BitConverter.ToUInt16(b, head + i * region) == 1) mb += BitConverter.ToUInt64(b, head + i * region + size) / 1048576.0;   // (1: the card's own, 0: the PC's)
                return mb;
            }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }
        // AMD's own name for it, from the list that Mesa's drivers read too (libdrm's amdgpu.ids: "747E, C8, AMD Radeon RX 7800 XT"). AMD gives
        // one number to several cards, told apart by their revision only: lspci calls that card "Radeon RX 7700 XT / 7800 XT".
        internal static string AmdName(string list, int device, int revision)
        {
            var n = Regex.Match(list ?? "", $@"(?mi)^{device:X4},\s*{revision:X2},\s*(\S[^\r\n]*)"); return n.Success ? AmdCard.Name(n.Groups[1].Value.Trim()) : null;
        }
        // lspci's name for it, the marketing one in square brackets when it has one.
        static string PciName(string at)
        {
            var n = Regex.Match(Sys.Ask("lspci", "-mm -s " + at) ?? "", "^\\S+ \"[^\"]*\" \"([^\"]*)\" \"([^\"]*)\""); if (!n.Success) return null;
            string maker = Regex.Match(n.Groups[1].Value, @"\[([^\]/]*)").Groups[1].Value, name = Regex.Match(n.Groups[2].Value, @"\[(.*)\]").Groups[1].Value;
            return ((maker != "" ? maker : n.Groups[1].Value) + " " + (name != "" ? name : n.Groups[2].Value)).Trim();
        }
        static string mesa; static string MesaVersion() => mesa ??= MesaIn(Sys.Ask("vulkaninfo", "--summary", 15000)) ?? MesaDriver();
        internal static string MesaIn(string text) => Regex.Match(text ?? "", @"\bMesa (\d+\.\d+[\d.]*)") is { Success: true } m ? m.Groups[1].Value.TrimEnd('.') : null;
        // (few systems have vulkaninfo from the start: then the version that stands in the driver's own file)
        static string MesaDriver()
        {
            foreach (var dir in new[] { "/usr/lib/x86_64-linux-gnu", "/usr/lib64", "/usr/lib" }) foreach (var kind in new[] { "radeon", "intel", "nouveau" })
                try { var f = Path.Combine(dir, $"libvulkan_{kind}.so"); if (File.Exists(f) && MesaIn(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(f))) is string v) return v; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return null;
        }

        // Games are always started on this one (GameSettings.OnCard): the card with the most memory of its own.
        public Card Main() => All().FirstOrDefault();
        // The card a screen's cable is in (screen: its connector, as xrandr names it). Two cards can have a connector of the same name: the one with a picture on it.
        public Card Drives(string screen)
        {
            if (string.IsNullOrEmpty(screen)) return null;
            var on = Sys.Folders("/sys/class/drm", "card*-" + screen).FirstOrDefault(d => Sys.Text(Path.Combine(d, "enabled")) == "enabled"); if (on == null) return null;
            var card = Path.GetFileName(Sys.Link(Path.Combine(on, "device", "device")) ?? ""); return All().FirstOrDefault(c => string.Equals(c.BusId, "0000" + card, StringComparison.OrdinalIgnoreCase));
        }
        public Card GameCard(int pid)
        {
            // (by its open device files: Vulkan opens every card while it looks for one, so the card with most memory in use by the game counts)
            var use = All().Select(c => (Card: c, Mb: VramMb(c, pid) ?? 0)).ToList(); var most = use.OrderByDescending(x => x.Mb).FirstOrDefault(); if (most.Mb > 0) return most.Card;
            // (a card of the processor's has no memory of its own: what it uses of the PC's)
            return All().Where(c => !ByNvidia(c)).Select(c => (Card: c, Mb: Drm(pid, c).Shared ?? 0)).Where(x => x.Mb > 0).OrderByDescending(x => x.Mb).FirstOrDefault().Card;
        }

        // What one program uses of a card. NVIDIA: nvidia-smi's process list. Others: the driver's counters in the program's own files.
        internal static double? VramMb(Card c, int pid)
        {
            if (!ByNvidia(c)) return Drm(pid, c).Mb;
            var row = PmonRows(Sys.Ask("nvidia-smi", "pmon -c 1 -s m")).LastOrDefault(r => r[1] == pid.ToString() && (NumberOf(c) is not string its || r[0] == its)); return row != null && U.TryD(row[3], out var mb) ? mb : (double?)null;
        }
        internal static IEnumerable<string[]> PmonRows(string text) => (text ?? "").Split('\n').Where(l => !l.TrimStart().StartsWith("#")).Select(l => l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)).Where(r => r.Length > 4);
        // (nanoseconds its drawing engine worked for this program, MB of the card's memory it holds, MB of the PC's memory the card
        // uses for it: "shared"); a file opened twice is counted once.
        // (cycles, total: xe tells its engine's work in the card's cycles, out of the cycles that went by: then the share is the difference of the two)
        internal sealed class Use { public double Ns, Cycles, Total; public double? Mb, Shared; }
        // How busy the drawing engine was between two readings `s` seconds apart, in percent.
        internal static double Busy(Use a, Use b, double s) => Math.Min(100, Math.Max(0, b.Total > a.Total ? 100 * (b.Cycles - a.Cycles) / (b.Total - a.Total) : (b.Ns - a.Ns) / 1e7 / Math.Max(0.001, s)));
        internal static Use Drm(int pid, Card c) => Drm(CardFiles.Lines(pid), c);
        internal static Use Drm(IEnumerable<string> files, Card c)
        {
            var u = new Use(); double busy = 0; double? mb = null, shared = null; var seen = new HashSet<string>();
            foreach (var t in files)
            {
                if (!t.Contains("drm-pdev:") || !t.Contains($":{c.Bus:x2}:{c.Slot:x2}.{c.Function}")) continue;
                var one = DrmOf(t); if (one == null || !seen.Add(one.Item1)) continue;
                busy += one.Item2; if (one.Item3 is double m) mb = (mb ?? 0) + m; if (one.Item4 is double sm) shared = (shared ?? 0) + sm;
                if (one.Item6 > 0) { u.Cycles += one.Item5; u.Total = Math.Max(u.Total, one.Item6); }   // (the cycles that went by are the card's: the same for each file)
            }
            u.Ns = busy; u.Mb = mb; u.Shared = shared; return u;
        }
        // One open file of a card, as the kernel's DRM usage lines tell it (Documentation/gpu/drm-usage-stats): (its client, ns its
        // 3D engine worked, MB of the card's own memory it holds, MB of the PC's memory it holds through the card: Windows' "shared").
        // Engine and memory names differ by driver: amdgpu gfx, vram and gtt; Intel's i915 render, local0 and system0, xe vram0 and
        // gtt; values are in bytes, KiB or MiB. null: not a card's file.
        internal static Tuple<string, double, double?, double?, double, double> DrmOf(string t)
        {
            string client = Regex.Match(t, @"(?m)^drm-client-id:\s*(\d+)").Groups[1].Value; if (client == "") return null;
            double? num(string name, bool size)
            {
                var m = Regex.Match(t, "(?m)^" + Regex.Escape(name) + @":\s*(\d+)\s*(KiB|MiB|GiB|ns)?\s*$"); if (!m.Success || !U.TryD(m.Groups[1].Value, out var v)) return null;
                if (!size) return v; var unit = m.Groups[2].Value; return v * (unit == "KiB" ? 1024 : unit == "MiB" ? 1048576 : unit == "GiB" ? 1073741824 : 1) / 1048576;
            }
            double ns = num("drm-engine-gfx", false) ?? num("drm-engine-render", false) ?? 0;
            var mb = num("drm-resident-vram", true) ?? num("drm-memory-vram", true) ?? num("drm-resident-vram0", true) ?? num("drm-resident-local0", true) ?? num("drm-total-local0", true);
            var shared = num("drm-resident-gtt", true) ?? num("drm-memory-gtt", true) ?? num("drm-resident-system0", true) ?? num("drm-total-system0", true);
            double cycles = num("drm-cycles-rcs", false) ?? 0, total = num("drm-total-cycles-rcs", false) ?? 0;   // (xe)
            return Tuple.Create(client, ns, mb, shared, cycles, total);
        }

        // The driver's readings while a game is timed, for a card nvidia-smi does not know (see CardFacts.Columns).
        public Thread Record(Card c, int seconds, int everyMs, string file, Func<bool> stop)
        {
            var t = new Thread(() =>
            {
                try
                {
                    var rows = new List<string> { CardFacts.Columns }; var end = LinuxGameCounters.Clock() + TimeSpan.FromSeconds(seconds);
                    while (LinuxGameCounters.Clock() < end && !stop()) { rows.Add(CardFacts.Row(DateTime.Now, Reading(c), c)); Thread.Sleep(everyMs); }
                    File.WriteAllLines(file, rows);
                }
                catch (Exception e) { Diagnostics.Log("the card's readings", e); }
            }) { IsBackground = true };
            t.Start(); return t;
        }
        // NVIDIA's driver tells through its own library, the others in /sys.
        public ICardReader Reader(Card c) => ByNvidia(c) ? new NvidiaNow(c.BusId) : new FromSys(c);
        sealed class FromSys : ICardReader { readonly Card card; public FromSys(Card c) { card = c; } public CardReading Now() => Reading(card); public void Dispose() { } }
        // Graphics inside a Ryzen processor: only those tell a voltage of the processor's (hwmon's in1, "vddnb"), and their gpu_metrics file has its own format.
        static bool InProcessor(string dev) => AmdCard.InProcessor(Metrics(dev)) ?? Sys.Folders(Path.Combine(dev, "hwmon")).Any(h => File.Exists(Path.Combine(h, "in1_input")));
        static byte[] Metrics(string dev) { try { return File.ReadAllBytes(Path.Combine(dev, "gpu_metrics")); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; } }
        static readonly Dictionary<string, uint[]> heldBack = new Dictionary<string, uint[]>();   // (a processor's graphics count how long: the reading before)
        internal static CardReading Reading(Card c)
        {
            var dev = Device(c);
            // (a second card that sleeps tells nothing, and asking could wake it)
            if (c.Vendor == "amd" && Sys.Text(Path.Combine(dev, "power", "runtime_status")) == "suspended") { CardNotes.Say($"{c.Name}: it was asleep, so there were no readings"); return new CardReading(); }
            var hw = Sys.Folders(Path.Combine(dev, "hwmon")).FirstOrDefault() ?? "";
            double? n(string dir, string f, double by) => Sys.Whole(Path.Combine(dir, f)) is long v ? v / by : (double?)null;
            string label(int i) => Sys.Text(Path.Combine(hw, $"temp{i}_label"));
            double? temp(string name) => Enumerable.Range(1, 3).Where(i => label(i) == name).Select(i => n(hw, $"temp{i}_input", 1000)).FirstOrDefault();
            var r = new CardReading
            {
                PowerW = n(hw, "power1_average", 1e6) ?? n(hw, "power1_input", 1e6), PowerLimitW = (n(hw, "power1_max", 1e6) is > 0 and var max ? max : (double?)null) ?? n(hw, "power1_cap", 1e6), Temp = temp("edge") ?? temp("pkg") ?? n(hw, "temp1_input", 1000), Hotspot = temp("junction"), MemTemp = temp("mem") ?? temp("vram"),
                CoreMhz = n(hw, "freq1_input", 1e6) ?? IntelMhz(dev), MemMhz = n(hw, "freq2_input", 1e6), Busy = n(dev, "gpu_busy_percent", 1), MemBusy = n(dev, "mem_busy_percent", 1), MemUsedMb = n(dev, "mem_info_vram_used", 1048576),
                FanRpm = n(hw, "fan1_input", 1), Volts = n(hw, "in0_input", 1000) ?? (c.Vendor == "intel" ? n(hw, "in1_input", 1000) : null)
            };
            if (r.PowerW == null && n(hw, "energy1_input", 1e6) is double j) r.PowerW = Watts(hw, j);   // (Intel's cards count energy, not power)
            var pwm = n(hw, "pwm1", 1); if (pwm != null) r.FanPct = 100 * pwm / (n(hw, "pwm1_max", 1) is > 0 and var pwmMax ? pwmMax : 255); if (r.PowerW != null) r.PowerKind = "the driver's (hwmon)";
            if (c.Vendor == "amd")
            {
                // (the kernel gives the chip's power, not the whole card's; for one inside the processor, the processor's)
                if (r.PowerW != null) r.PowerKind = c.Integrated ? "processor" : "chip"; r.Busy = AmdCard.Percent(r.Busy); r.MemBusy = AmdCard.Percent(r.MemBusy);
                var b = Metrics(dev); lock (heldBack) { heldBack.TryGetValue(dev, out var was); r.Throttle = AmdCard.Throttle(b, r.Hotspot, n(hw, "temp2_crit", 1000), ref was); heldBack[dev] = was; }
                AmdCard.OnlyPossible(r, what => CardNotes.Say($"{c.Name}: an impossible {what} was left out"));
            }
            if (hw == "") CardNotes.Say($"{c.Name}: its driver ({c.Driver}) has no readings folder (hwmon)");
            CardNotes.Missing(c, r); return r;
        }

        // Intel: i915 tells its clock in drm/cardN/gt_cur_freq_mhz, xe in tile0/gt0/freq0/cur_freq.
        static double? IntelMhz(string dev)
        {
            foreach (var f in Sys.Folders(Path.Combine(dev, "drm"), "card*").Select(x => Path.Combine(x, "gt_cur_freq_mhz")).Append(Path.Combine(dev, "tile0", "gt0", "freq0", "cur_freq")))
                if (Sys.Whole(f) is long v) return v;
            return null;
        }
        // Watts from a counter of joules: the energy since the last reading of the same counter, over the time between.
        static readonly Dictionary<string, (double j, DateTime at)> energy = new Dictionary<string, (double, DateTime)>();
        internal static double? Watts(string key, double joules, DateTime? now = null)
        {
            var t = now ?? DateTime.UtcNow;
            lock (energy)
            {
                double? w = energy.TryGetValue(key, out var was) && joules >= was.j && (t - was.at).TotalSeconds > 0.05 ? (joules - was.j) / (t - was.at).TotalSeconds : (double?)null;
                energy[key] = (joules, t); return w;
            }
        }

        // On Linux the driver is told to keep each build's shaders in that build's own cache folder (GameSettings.Shaders), which is
        // watched and measured with the build's: there is no shared folder besides.
        public string[] DriverCacheDirs(Card c) => new string[0];
        public long DriverCacheBytes(Card c) => 0;
        public List<Dictionary<string, object>> Describe() => All().Select(c =>
        {
            var d = new Dictionary<string, object> { ["name"] = c.Name, ["maker"] = c.Vendor, ["vram_mb"] = Math.Round(c.VramMb), ["driver"] = c.DriverShown, ["pci"] = c.BusId, ["games_start_on_it"] = c == Main() };
            if (!ByNvidia(c)) { var r = Reading(c); d["temperature_c"] = r.Temp; d["power_w"] = r.PowerW; d["core_mhz"] = r.CoreMhz; d["busy_pct"] = r.Busy;
                d["power_kind"] = r.PowerKind; d["hotspot_c"] = r.Hotspot; d["memory_c"] = r.MemTemp; d["memory_mhz"] = r.MemMhz; d["memory_used_mb"] = r.MemUsedMb == null ? null : Math.Round(r.MemUsedMb.Value); d["power_limit_w"] = r.PowerLimitW; d["fan_rpm"] = r.FanRpm; d["throttle"] = r.Throttle; d["in_processor"] = c.Integrated;
                if (c.Vendor == "amd") d["amd_raw"] = Raw(Device(c)); return d; }
            var v = (Sys.Ask("nvidia-smi", $"--id={c.BusId} --query-gpu=temperature.gpu,power.draw,clocks.gr,utilization.gpu --format=csv,noheader,nounits") ?? "").Split(',').Select(x => U.TryD(x.Trim(), out var y) ? y : (double?)null).ToArray();
            if (v.Length == 4) { d["temperature_c"] = v[0]; d["power_w"] = v[1]; d["core_mhz"] = v[2]; d["busy_pct"] = v[3]; }
            return d;
        }).ToList();
        // Every number the driver has in its files, as it stands there, for a card we don't have.
        internal static string Raw(string dev)
        {
            var o = new List<string>(); void add(string dir, string f) { if (Sys.Text(Path.Combine(dir, f)) is { Length: > 0 and < 60 } v) o.Add($"{f}={v}"); }
            add(dev, "revision"); add(Path.Combine(dev, "power"), "runtime_status"); if (o.Contains("runtime_status=suspended")) return string.Join(" ", o);
            foreach (var f in new[] { "gpu_busy_percent", "mem_busy_percent", "mem_info_vram_used", "mem_info_vram_total", "mem_info_vis_vram_total", "mem_info_gtt_used", "power_dpm_force_performance_level", "current_link_speed", "current_link_width" }) add(dev, f);
            foreach (var h in Sys.Folders(Path.Combine(dev, "hwmon"))) foreach (var f in Directory.GetFiles(h).Select(Path.GetFileName).Where(x => Regex.IsMatch(x, @"^(temp|power|freq|fan|pwm|in)\d+(_(input|average|cap|cap_default|label|crit|max|enable))?$")).OrderBy(x => x, StringComparer.Ordinal)) add(h, f);
            var b = Metrics(dev); o.Add("gpu_metrics=" + (b == null ? "none" : $"v{(b.Length > 3 ? b[2] : 0)}.{(b.Length > 3 ? b[3] : 0)}:{Convert.ToHexString(b, 0, Math.Min(b.Length, 264))}")); return string.Join(" ", o);
        }
        // What a game's way to the card looks like: who may open it, and what Vulkan says each driver is and lacks. (No ids of this PC.)
        static readonly string[] Wanted = { "VK_EXT_mesh_shader", "VK_KHR_ray_tracing_pipeline", "VK_KHR_ray_query", "VK_EXT_descriptor_buffer", "VK_EXT_shader_object", "VK_EXT_graphics_pipeline_library", "VK_KHR_fragment_shading_rate", "VK_KHR_cooperative_matrix", "VK_KHR_calibrated_timestamps", "VK_EXT_calibrated_timestamps", "VK_EXT_device_fault", "VK_AMD_buffer_marker", "VK_EXT_memory_budget", "VK_KHR_present_wait", "VK_AMD_anti_lag" };
        public IEnumerable<string> DriverSays()
        {
            yield return "kernel " + (Sys.Text("/proc/sys/kernel/osrelease") ?? "?") + ", kernel driver: " + string.Join(", ", All().Select(c => c.Driver).Distinct());
            foreach (var f in Directory.Exists("/dev/dri") ? Directory.GetFiles("/dev/dri", "renderD*") : new string[0])
            {
                string no = null; try { using var open = File.OpenHandle(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { no = e.Message; }
                yield return f + (no == null ? ": opens" : ": does NOT open: " + no);
            }
            foreach (var v in new[] { "AMD_VULKAN_ICD", "VK_ICD_FILENAMES", "VK_DRIVER_FILES", "RADV_PERFTEST", "RADV_DEBUG", "MESA_VK_VERSION_OVERRIDE", "DRI_PRIME", "MESA_VK_DEVICE_SELECT" })
                if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } set) yield return $"set on this PC: {v}={set}";
            var all = Sys.Ask("vulkaninfo", "", 15000); if (string.IsNullOrWhiteSpace(all)) { yield return "vulkaninfo is not on this PC or gave no answer"; yield break; }
            foreach (var l in VulkanSays(Sys.Ask("vulkaninfo", "--summary", 15000), all)) yield return l;
        }
        internal static IEnumerable<string> VulkanSays(string summary, string all)
        {
            foreach (var l in (summary ?? "").Split('\n').Select(x => x.Trim()).Where(x => Regex.IsMatch(x, @"^(GPU\d+:|Vulkan Instance|(apiVersion|driverVersion|vendorID|deviceID|deviceType|deviceName|driverID|driverName|driverInfo)\b)|(?i:error|warning|failed)"))) yield return Regex.Replace(l, @"\s*=\s*", " = ");
            // (each card's own part of the long answer begins with "GPU0:" on a line of its own, further down than the lists of all cards)
            foreach (Match g in Regex.Matches(all ?? "", @"(?ms)^GPU(\d+):\s*$(.*?)(?=^GPU\d+:\s*$|\z)"))
                if (g.Groups[2].Value.Contains("Device Extensions")) yield return $"GPU{g.Groups[1].Value} lacks: " + (string.Join(", ", Wanted.Where(w => !Regex.IsMatch(g.Groups[2].Value, w + @"\b"))) is { Length: > 0 } no ? no : "nothing that games ask for");
        }
        // The card that draws the desktop; null: not told (no Wayland desktop).
        public Card DesktopCard() { var maker = GameSettings.DesktopCard(); return maker == null ? null : All().FirstOrDefault(c => c.VendorId == Convert.ToInt32(maker, 16)); }
        // On a PC with two cards the desktop is drawn by one of them; a game on the other has every picture copied across.
        // Measured 21 Dec 2026, RTX 5070 Ti drawing at 2560x1440, desktop and screen on an old AMD card: 68 fps stayed 68 with every picture
        // shown; at 145-150 fps 91-100 pictures a second were shown, on a 144 Hz screen.
        public string Detour()
        {
            var game = Main(); var desktop = DesktopCard(); if (game == null || desktop == null || desktop.VendorId == game.VendorId) return null;
            return $"Games draw on {game.Name}, and the desktop is drawn by {desktop.Name}, so every picture is copied from one to the other. That hardly changes the fps, but above about 90 fps fewer pictures reach the screen, and each comes a few ms later. The run's report shows both; compare only runs with the same setup.";
        }
        public void ForgetFast() { }
        public bool PreferFast(string exe) => false;   // (nothing to set in the system: every start names its card, GameSettings.OnCard)
    }
}
