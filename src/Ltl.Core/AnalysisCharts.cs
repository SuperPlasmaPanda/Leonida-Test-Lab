// Chart drawing, formatting, and category helpers for Analysis (see Analysis.cs).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static partial class Analysis
    {
        static readonly string[] Colours = { "#F2709C", "#4FD1C5", "#C6A7FF", "#FFB36B", "#7FD36B", "#6BA8FF", "#E8E06B", "#B0A6BE", "#FF8A6B", "#6BE0D0", "#D08BFF", "#9FE08A" };
        // The beat of a list of moments (seconds or frame numbers): the gap that most of the gaps between neighbours are a
        // whole multiple of. 0 when there are under five moments or no steady beat (under 70% of the gaps fit within 8%).
        public static double Rhythm(IList<double> at)
        {
            if (at.Count < 5) return 0; var gaps = Enumerable.Range(1, at.Count - 1).Select(i => at[i] - at[i - 1]).Where(g => g > 0).OrderBy(g => g).ToList(); if (gaps.Count < 4) return 0;
            double unit = gaps[gaps.Count / 4]; if (unit <= 0) return 0;
            var close = gaps.Where(g => g < 1.5 * unit).ToList(); unit = close.Average();
            int fit = gaps.Count(g => { double k = Math.Round(g / unit); return k >= 1 && k <= 6 && Math.Abs(g - k * unit) <= 0.08 * unit * k; });
            return fit >= 0.7 * gaps.Count && close.Count >= 0.5 * gaps.Count ? unit : 0;
        }

        internal static double?[] Col(List<Dictionary<string, string>> t, string c) => t.Select(r => U.TryD(r.Get(c), out var d) ? d : (double?)null).ToArray();
        internal static double Med(IEnumerable<double> v) { var a = v.OrderBy(x => x).ToArray(); return a.Length == 0 ? 0 : a[a.Length / 2]; }
        static double Nice(double max) { if (max <= 0) return 1; double p = Math.Pow(10, Math.Floor(Math.Log10(max))); foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (m * p >= max) return m * p; return 10 * p; }

        // What a chart was drawn from: the Analysis window draws it again itself from this, so it can answer the mouse.
        public class ChartSpec { public string Kind, Title, Unit = ""; public double[] Xs; public List<Tuple<string, double?[]>> Series; public double YMax; public List<Tuple<string, double>> Rows; public int More; public double[] Ms; }
        [ThreadStatic] internal static Dictionary<string, ChartSpec> specs;
        static void Keep(string path, ChartSpec c) { if (specs != null) specs[Path.GetFileName(path)] = c; }
        public static readonly string[] Palette = { "#F2709C", "#4FD1C5", "#C6A7FF", "#FFB36B", "#7FD36B", "#6BA8FF", "#E8E06B", "#B0A6BE", "#FF8A6B", "#6BE0D0", "#D08BFF", "#9FE08A" };
        public static string NumText(double v) => Num(v);

        // Charts are drawn at the size the Analysis window shows them (no shrinking), with large type.
        const int CW = 1040;
        static string Num(double v) => Math.Abs(v) >= 100 ? v.ToString("0", U.Inv) : Math.Abs(v) >= 10 ? v.ToString("0.#", U.Inv) : v.ToString("0.##", U.Inv);

        // A line chart: several series over seconds. Title, a legend with each line's average, big axis numbers.
        internal static void LineChart(string path, string title, double[] xs, List<Tuple<string, double?[]>> series, string unit, double? fixedMax = null)
        {
            series = series.Where(sr => sr.Item2.Any(v => v != null)).ToList(); if (xs.Length < 2 || series.Count == 0) return;
            {
                // Legend rows are laid out first: they decide the chart's height.
                var legend = series.Select((sr, i) => { var v = sr.Item2.Where(x => x != null).Select(x => x.Value).ToArray(); return sr.Item1 + (series.Count <= 8 ? $"  {Num(v.Average())}{(unit != "" ? " " + unit : "")}  ({Num(v.Min())}–{Num(v.Max())})" : ""); }).ToList();
                float lx = 84, ly = 46; var pos = new List<PointF>(); foreach (var l in legend) { float wd = 34 + Os.Pictures.TextWidth(l, 14, false) + 18; if (lx + wd > CW - 20) { lx = 84; ly += 26; } pos.Add(new PointF(lx, ly)); lx += wd; }
                float y0 = ly + 36, h = 180, x0 = 84, w = CW - x0 - 28;
                using (var g = Os.Pictures.Chart(CW, (int)(y0 + h + 40)))
                {
                    double xmax = Math.Max(1, xs[xs.Length - 1]); double ymax = fixedMax ?? Nice(series.SelectMany(sr => sr.Item2).Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(1).Max() * 1.05);
                    Keep(path, new ChartSpec { Kind = "line", Title = title, Unit = unit, Xs = xs, Series = series, YMax = ymax });
                    g.TextPx(title, 20, 10, "#EEE8F2", 18, true);
                    for (int i = 0; i < series.Count; i++) { var c = Colours[i % Colours.Length]; g.Fill(c, pos[i].X, pos[i].Y + 5, 22, 10); g.TextPx(legend[i], pos[i].X + 30, pos[i].Y, "#D6CEDF", 14); }
                    int div = Math.Abs(ymax - 100) < 0.01 ? 4 : 3; for (int k = 0; k <= div; k++) { float y = y0 + h - h * k / div; g.Line("#2A2433", 1, x0, y, x0 + w, y); g.TextPx(Num(ymax * k / div) + (unit != "" ? " " + unit : ""), x0 - 10, y - 10, "#C4BBD1", 15, false, true); }
                    int step = xmax > 600 ? 120 : xmax > 240 ? 60 : xmax > 90 ? 30 : xmax > 40 ? 10 : xmax > 12 ? 5 : 2;
                    for (int sx = 0; sx <= xmax; sx += step) { float x = (float)(x0 + w * sx / xmax); g.TextPx(sx + " s", Math.Min(x - 12, CW - 44), y0 + h + 10, "#C4BBD1", 15); }
                    for (int i = 0; i < series.Count; i++) Frames.Lines(g, xs, series[i].Item2, x0, y0, w, h, xmax, ymax, Colours[i % Colours.Length], series.Count > 8 ? 1.4f : 2f);
                    // The highest point of each line (up to four lines) is marked with its value and second.
                    if (series.Count <= 4) for (int i = 0; i < series.Count; i++)
                    {
                        var ys = series[i].Item2; int at = -1; double top = double.MinValue, low = double.MaxValue; for (int k = 0; k < ys.Length && k < xs.Length; k++) if (ys[k] != null) { if (ys[k] > top) { top = ys[k].Value; at = k; } low = Math.Min(low, ys[k].Value); }
                        if (at < 0 || top - low < ymax * 0.08) continue;
                        float px = (float)(x0 + w * xs[at] / xmax), py = (float)(y0 + h - h * Math.Min(top, ymax) / ymax);
                        g.Dot(Colours[i % Colours.Length], px - 4, py - 4, 8);
                        var lab = $"{Num(top)} at {xs[at]:0.#} s"; float lw = g.TextWidth(lab, 13); g.TextPx(lab, Math.Min(px + 8, x0 + w - lw), Math.Max(y0, py - 8), "#EEE8F2", 13);
                    }
                    g.Save(path);
                }
            }
        }
        // A bar chart: one compact line per name (name, bar, value), largest first; the ten largest, the rest as one line.
        internal static void BarChart(string path, string title, List<Tuple<string, double>> rows, string unit)
        {
            rows = rows.Where(r => r.Item2 > 0).OrderByDescending(r => r.Item2).ToList(); if (rows.Count == 0) return;
            int more = Math.Max(0, rows.Count - 10); rows = rows.Take(10).ToList();
            Keep(path, new ChartSpec { Kind = "bar", Title = title, Unit = unit, Rows = rows, More = more });
            const int rowH = 28;
            using (var g = Os.Pictures.Chart(CW, 52 + rows.Count * rowH + (more > 0 ? 34 : 10)))
            {
                g.TextPx(title, 20, 10, "#EEE8F2", 18, true); double max = rows.Max(r => r.Item2);
                float nameW = Math.Min(430, rows.Max(r => Os.Pictures.TextWidth(r.Item1, 14, false)) + 10), x0 = 20 + nameW + 10, w = CW - x0 - 130;
                for (int i = 0; i < rows.Count; i++)
                {
                    float y = 50 + i * rowH; var name = rows[i].Item1; while (name.Length > 12 && g.TextWidth(name, 14) > nameW) name = name.Substring(0, name.Length - 4) + "…";
                    g.TextPx(name, 20, y, "#D6CEDF", 14);
                    float bw = Math.Max(3, (float)(w * rows[i].Item2 / max));
                    g.Fill(Colours[i % Colours.Length], x0, y + 4, bw, 13);
                    g.TextPx(Num(rows[i].Item2) + " " + unit, x0 + bw + 10, y - 1, "#EEE8F2", 15, true);
                }
                if (more > 0) g.TextPx($"and {more} smaller ones, in the table below", 20, 52 + rows.Count * rowH + 2, "#A39AB3", 13);
                g.Save(path);
            }
        }

        // A histogram: how many frames fell in each band of frame time.
        internal static void Histogram(string path, string title, double[] ms)
        {
            if (ms.Length < 10) return; Keep(path, new ChartSpec { Kind = "hist", Title = title, Unit = "ms", Ms = ms }); var sorted = ms.OrderBy(v => v).ToArray(); double hi = Math.Min(sorted[sorted.Length - 1], sorted[(int)(sorted.Length * 0.995)] * 1.15), lo = sorted[0]; int bins = 50; var count = new int[bins];
            foreach (var v in ms) { int i = (int)Math.Min(bins - 1, Math.Max(0, (v - lo) / Math.Max(0.001, hi - lo) * bins)); count[i]++; }
            using (var g = Os.Pictures.Chart(CW, 270))
            {
                g.TextPx(title, 20, 10, "#EEE8F2", 18, true); float x0 = 30, y0 = 62, w = CW - 60, h = 160; int max = Math.Max(1, count.Max());
                for (int i = 0; i < bins; i++) { float bh = h * count[i] / max; g.Fill("#F2709C", x0 + w * i / bins + 1, y0 + h - bh, w / bins - 2, bh); }
                g.Line("#3A3247", 1, x0, y0 + h, x0 + w, y0 + h);
                foreach (var mk in new[] { Tuple.Create(0.5, "Median", "#4FD1C5"), Tuple.Create(0.9, "90%", "#FFB36B"), Tuple.Create(0.99, "99%", "#C6A7FF") })
                {
                    double v = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * mk.Item1))]; if (v > hi) continue; float x = (float)(x0 + w * (v - lo) / Math.Max(0.001, hi - lo));
                    g.Line(mk.Item3, 2, x, y0 - 18, x, y0 + h); g.TextPx($"{mk.Item2} {v:0.0} ms", Math.Min(x + 5, x0 + w - 110), y0 - 22 + (mk.Item1 == 0.9 ? 16 : mk.Item1 == 0.99 ? 32 : 0), mk.Item3, 13, true);
                }
                for (int k = 0; k <= 5; k++) { double v = lo + (hi - lo) * k / 5; g.TextPx($"{v:0} ms · {1000 / v:0} fps", x0 + w * k / 5 - (k == 5 ? 110 : k == 0 ? 0 : 50), y0 + h + 12, "#C4BBD1", 15); }
                g.Save(path);
            }
        }
        static string Pc(double[] sorted, double q) => sorted.Length == 0 ? "" : sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * q))].ToString("0.00", U.Inv);

        // A column or key name as people write it: "cpu_busy_ms_median" -> "CPU busy, median (ms)".
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            ["cpu_use_pct"] = "CPU use (%)", ["modified_pages_mb"] = "Pages waiting to be written (MB)", ["standby_cache_mb"] = "Standby cache (MB)", ["game_peak_in_ram_mb"] = "Game peak in RAM (MB)", ["game_page_faults_per_s"] = "Game page faults per second", ["threads_waiting_for_a_cpu"] = "Threads waiting for a CPU", ["pages_read_from_disk_per_s"] = "Pages read from disk per second", ["gpu_compute_pct"] = "Card compute use (%)", ["gpu_copy_pct"] = "Card copy use (%)", ["gpu_3d_pct"] = "Card 3D use (%)", ["cpu_busiest_logical_cpu_pct"] = "Busiest logical CPU (%)", ["cpu_clock_mhz"] = "CPU clock (MHz)", ["cpu_clock_pct_of_base"] = "CPU clock (% of base)",
            ["game_cpu_pct_of_one_core"] = "Game CPU (% of one core)", ["game_threads"] = "Game threads", ["game_threads_over_50pct"] = "Game threads over 50% busy", ["game_busiest_thread_pct"] = "Busiest game thread (%)",
            ["game_handles"] = "Game handles", ["game_ram_mb"] = "Game memory (MB)", ["ram_free_mb"] = "Free RAM (MB)", ["game_vram_mb"] = "Game video memory (MB)", ["vram_used_mb"] = "Video memory in use (MB)", ["game_shared_gpu_mb"] = "Game shared video memory (MB)",
            ["context_switches_per_s"] = "Context switches per second", ["cpu_dpc_pct"] = "Driver work, DPC (%)", ["cpu_interrupt_pct"] = "Interrupts (%)", ["page_faults_per_s"] = "Page faults per second", ["hard_page_faults_per_s"] = "Hard page faults per second",
            ["disk_busy_pct"] = "Disk busy (%)", ["disk_queue"] = "Disk queue", ["game_disk_read_mb_s"] = "Game disk read (MB/s)", ["game_disk_write_mb_s"] = "Game disk write (MB/s)",
            ["hardware_accelerated_gpu_scheduling"] = "GPU scheduling (HAGS)", ["game_mode"] = "Game Mode", ["power_plan"] = "Power plan", ["virtualization_based_security"] = "Virtualization security (VBS)", ["page_file_setting"] = "Page file setting",
            ["committed_now_gb"] = "Memory committed now (GB)", ["ram_free_now_gb"] = "Free RAM now (GB)", ["page_file_size_mb"] = "Page file size (MB)", ["page_file_peak_use_mb"] = "Page file peak use (MB)", ["windows_build"] = "Windows build",
            ["program_mb"] = "Program size (MB)", ["program_built"] = "Built on", ["features"] = "Features", ["release_profile"] = "Release profile", ["rustflags"] = "Compiler flags", ["rust_version"] = "Rust version",
            ["cpu"] = "CPU", ["gpu"] = "Graphics card", ["gpu_driver"] = "Graphics driver", ["ram_gb"] = "RAM (GB)", ["os"] = "Operating system", ["system"] = "System", ["motherboard"] = "Motherboard",
            ["running_pct"] = "Running", ["ready_pct"] = "Wanting a CPU", ["wanting_a_cpu_pct"] = "Wanting a CPU", ["lock_pct"] = "Lock held by another thread", ["signal_pct"] = "Signal from another thread", ["idle_no_work_pct"] = "Idle, no work queued", ["sleeping_pct"] = "Sleeping", ["memory_pct"] = "Memory", ["inside_windows_pct"] = "Inside Windows (disk, driver)", ["another_program_pct"] = "Another program", ["other_pct"] = "Other", ["context_switches_per_s"] = "Switches per second", ["waiting_UserRequest_pct"] = "Lock, signal or sleep", ["waiting_Executive_pct"] = "Inside Windows", ["waiting_PageIn_pct"] = "Memory from disk", ["waiting_FreePage_pct"] = "Free memory", ["waiting_VirtualMemory_pct"] = "Memory", ["waiting_Unknown_pct"] = "Other (usually a lock)", ["unknown_pct"] = "Not known", ["waiting_LpcReceive_pct"] = "Message from a program", ["waiting_LpcReply_pct"] = "Reply from a program", ["waiting_ExecutionDelay_pct"] = "Sleep", ["waiting_Suspended_pct"] = "Suspended", ["waiting_SystemAllocation_pct"] = "System memory", ["waiting_EventPairHigh_pct"] = "Event", ["waiting_EventPairLow_pct"] = "Event", ["waiting_PageOut_pct"] = "Memory to disk"
        };
        [ThreadStatic] internal static string pageFile;   // (of the run being written: SystemWords.PageFile)
        internal static string Pretty(string key)
        {
            string swap = pageFile ?? Words.PageFile;
            if (key == "page_file_use_pct") return $"{char.ToUpperInvariant(swap[0])}{swap.Substring(1)} in use (%)"; if (key == "commit_limit_gb") return $"Memory limit, RAM + {swap} (GB)";
            if (string.IsNullOrEmpty(key)) return ""; string v; if (Names.TryGetValue(key, out v)) return v;
            string unit = ""; var k = key;
            foreach (var u in new[] { Tuple.Create("_pct", "%"), Tuple.Create("_mb", "MB"), Tuple.Create("_gb", "GB"), Tuple.Create("_ms", "ms"), Tuple.Create("_mhz", "MHz"), Tuple.Create("_per_s", "per second") }) if (k.EndsWith(u.Item1)) { k = k.Substring(0, k.Length - u.Item1.Length); unit = u.Item2; break; }
            k = k.Replace('_', ' ').Trim(); k = Regex.Replace(k, @"\b(cpu|gpu|ram|vram|fps|dlss|hdr|os|vbs|lto)\b", m => m.Value.ToUpperInvariant().Replace("FPS", "fps"));
            if (k.Length > 0 && char.IsLower(k[0])) k = char.ToUpper(k[0]) + k.Substring(1);
            return unit == "" ? k : $"{k} ({unit})";
        }
        // A few values as people would write them.
        internal static string Tidy(string key, string v)
        {
            if (key == "release_profile") { var keep = v.Split(';').Select(x => x.Trim()).Where(x => x != "" && !x.StartsWith("#") && Regex.IsMatch(x, @"^[\w-]+\s*=")).ToList(); return keep.Count > 0 ? string.Join("; ", keep) : v; }
            if (key == "page_file_setting") return string.Join("; ", v.Split(';').Select(x => x.Trim()).Where(x => x != "").Select(x => { var m = Regex.Match(x, @"^(\w):\\pagefile\.sys (\d+) (\d+)$"); return !m.Success ? x : m.Groups[2].Value == "0" ? $"{m.Groups[1].Value.ToUpper()}: sized by Windows" : $"{m.Groups[1].Value.ToUpper()}: {U.D(m.Groups[2].Value) / 1024:0.#} to {U.D(m.Groups[3].Value) / 1024:0.#} GB"; }));
            return v;
        }
        internal static string Cap(string t) => string.IsNullOrEmpty(t) || !char.IsLower(t[0]) ? t : char.ToUpper(t[0]) + t.Substring(1);
        internal static string Val(object o) { var t = Convert.ToString(o, U.Inv) ?? ""; double d; if (U.TryD(t, out d) && t.Contains(".")) return Num(d); return t.Length > 0 && char.IsLower(t[0]) && !t.Contains("\\") && !t.Contains("=") ? char.ToUpper(t[0]) + t.Substring(1) : t; }

        public class Part { public string Category = "", Title, Text; public List<string> Table = new List<string>(); public string Chart; public ChartSpec Spec; }
        // The categories the parts are grouped in (the window's left column, analysis.json, the get_analysis tool), in order.
        public static readonly string[] Categories = { "Summary", "Frames", "CPU", "Memory and disk", "Graphics card", "Inside the frame", "Picture", "Problems", "Tracy", "Setup" };
        internal static string CategoryOf(string title)
        {
            Func<string[], bool> any = a => a.Any(x => title.StartsWith(x, StringComparison.OrdinalIgnoreCase));
            if (any(new[] { "Summary", "Top findings" })) return "Summary";
            if (any(new[] { "Tracy" })) return "Tracy";
            if (any(new[] { "Frames", "Frame times", "fps second", "Where the frame's time goes", "The worst frames", "How the frames were shown", "Frame pacing", "Frame time by camera", "Hitch autopsy", "The same views twice", "What the stutter time", "Frame anatomy", "Frame delivery", "Stutter rhythm", "Stutters and what happened" })) return "Frames";
            if (any(new[] { "CPU,", "CPU counters", "The game's threads", "What the game's threads", "Where the CPU time went", "Why the card went hungry", "Whose code", "Who the game's threads", "Who took the CPU", "Slowest code", "Threads woken by a timer", "Busiest locks" })) return "CPU";
            if (any(new[] { "The graphics card crashed" })) return "Problems";
            if (any(new[] { "Memory", "Disk", "Shader cache", "Files the game read" })) return "Memory and disk";
            if (any(new[] { "Graphics card", "NVIDIA", "Where the card's time goes", "The card's time by", "What the card was given" })) return "Graphics card";   // (the last three: the Lab's card timer)
            if (any(new[] { "Where a frame goes", "Data moved", "Upload traffic", "Against the fastest", "Shaders being", "Shaders compiled", "Slowest shaders", "How the run got", "Loading breakdown", "Everything the build" })) return "Inside the frame";
            if (any(new[] { "The picture" })) return "Picture";
            if (any(new[] { "Why it closed", "The build's warnings", "Shortcuts the build" })) return "Problems";
            return "Setup";
        }

        // A stutter cause as the end of the sentence "N% of the stutter time is ...", with what to do about it.
        internal static string StutterWords(string cause) => cause == "shaders compiled" ? "shaders being compiled (a longer warm-up or a fuller shader cache removes it)" : cause == "video memory full" ? "video memory being full (the card moves data to the PC's memory: lower textures or resolution)" : cause == "memory paged in" ? "memory read back from the page file (the PC was short of RAM)" : cause == "loading from disk" ? "the game loading from disk (streaming: a faster drive, or the build's loading)" : cause == "a busy drive" ? "the drive being busy while the game likely waited for it (a hard disk does this; keep the Lab and the build on an SSD)" : cause == "CPU spike" ? "CPU spikes in the game itself (see the hitch autopsy and the busiest threads)" : cause == "graphics card" ? "the graphics card taking long (a heavy view, or the driver)" : "of unknown cause";
        // A module of the game's process in plain words (the name stays in brackets).
        internal static string ModuleName(string m, string program = null)
        {
            string what = Regex.IsMatch(m, @"(?i)-image-|image.*\.dll$") ? "the game's own code, translated" : Regex.IsMatch(m, @"(?i)^(nvwgf|nvoglv|amdxc(?!ffx)|amdxx|amdihk|atidx|atiu|igd|igc)") ? "the graphics driver" : Regex.IsMatch(m, @"(?i)^(nvlddmkm|amdkmdag|atikmdag|igdkmd)") ? "the graphics driver, in Windows' core" : Regex.IsMatch(m, @"(?i)^d3d12|^dxgi|^dxgkrnl|^dxgmms") ? "DirectX" : Regex.IsMatch(m, @"(?i)^ntoskrnl") ? "Windows' core (memory, threads, waiting)" : Regex.IsMatch(m, @"(?i)^(ntdll|kernelbase|kernel32|ucrtbase|vcruntime|msvcp)") ? "Windows' and C runtime helpers (memory copies, locks)" : Regex.IsMatch(m, @"(?i)nvngx|dlss|^sl\.|ffx|fsr|fidelityfx|xess") ? "the upscaler" : Regex.IsMatch(m, @"(?i)\.exe$") ? "the build's own program (the translation layer)" : m == "Unknown" ? "code made while running (not in a file)" : "";
            if (what == "" && program != null && m == program) what = "the build's own program (the translation layer)";
            // (Linux: the driver's and the system's libraries by their own names; "[...]" is a part of the kernel)
            if (what == "") what = Regex.IsMatch(m, @"^(libnvidia|libGLX_nvidia|libvulkan_(radeon|intel|nouveau|lvp|virtio)|libgallium|amdvlk|libLLVM)") ? "the graphics driver" : Regex.IsMatch(m, @"^\[(nvidia|amdgpu|i915|xe|drm|ttm|gpu_sched)") ? "the graphics driver, in Linux' kernel" : Regex.IsMatch(m, @"^libvulkan\.so") ? "Vulkan" : m == "Linux kernel" ? "Linux' kernel (memory, threads, waiting)"
                : m.StartsWith("[") ? "Linux' kernel" : Regex.IsMatch(m, @"^(libc|libm|libpthread|librt|libstdc\+\+|libc\+\+|libgcc_s|ld-linux.*)([.-]|$)") ? "Linux' and C runtime helpers (memory copies, locks)" : Regex.IsMatch(m, @"^libltl-timer") ? "the Test Lab's frame timer" : "";
            return what == "" ? m : $"{what} ({m})";
        }
    }
}
