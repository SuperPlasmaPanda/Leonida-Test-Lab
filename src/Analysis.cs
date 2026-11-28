// Advanced analysis of one run, from the files the run already left in its results folder (nothing is
// measured again): analysis.md with every breakdown, analysis.json with the same for agents, and charts
// (analysis-*.png). Written for every run; the Test Lab shows it in its Analysis window in advanced mode.
//   memory        memory.csv            the game's and Windows' committed memory against the limit
//   cores         pc-activity.csv       every logical CPU, second by second
//   threads       game-threads*.csv     the game's busiest threads, second by second
//   card          pc-activity.csv       graphics card use and video memory
//   disk          pc-activity.csv       the game's disk reads/writes and hard page faults
//   frame parts   game-log.txt          every "N ms ..." the build's own log gives per frame (medians)
//   shaders       game-log.txt          pipelines made per second (still warming up?)
//   picture       game-log.txt          resolution, upscaling, frame generation (like for like?)
//   crash         game-log.txt          why a game that closed by itself did
//   Tracy         tracy-zones.csv       where the frame goes by marked section (Tracy runs)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class Analysis
    {
        static readonly string[] Colours = { "#F2709C", "#4FD1C5", "#C6A7FF", "#FFB36B", "#7FD36B", "#6BA8FF", "#E8E06B", "#B0A6BE", "#FF8A6B", "#6BE0D0", "#D08BFF", "#9FE08A" };
        static double?[] Col(List<Dictionary<string, string>> t, string c) => t.Select(r => U.TryD(r.Get(c), out var d) ? d : (double?)null).ToArray();
        static double Med(IEnumerable<double> v) { var a = v.OrderBy(x => x).ToArray(); return a.Length == 0 ? 0 : a[a.Length / 2]; }
        static double Nice(double max) { if (max <= 0) return 1; double p = Math.Pow(10, Math.Floor(Math.Log10(max))); foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (m * p >= max) return m * p; return 10 * p; }

        // A line chart: several series over seconds, with a legend line.
        static void LineChart(string path, string title, double[] xs, List<Tuple<string, double?[]>> series, string unit, double? fixedMax = null)
        {
            if (xs.Length < 2 || series.Count == 0) return;
            using (var b = new Bitmap(1400, 460)) using (var g = Frames.NewChart(b))
            {
                float x0 = 90, y0 = 62, w = 1280, h = 350; double xmax = Math.Max(1, xs[xs.Length - 1]);
                double ymax = fixedMax ?? Nice(series.SelectMany(s => s.Item2).Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(1).Max() * 1.05);
                Frames.Txt(g, title, x0, 6, "#EEE8F2", 11);
                float lx = x0; for (int i = 0; i < series.Count; i++) { var c = Colours[i % Colours.Length]; using (var p = Frames.P(c, 3)) g.DrawLine(p, lx, 42, lx + 18, 42); Frames.Txt(g, series[i].Item1, lx + 22, 33, "#B0A6BE", 8.5f); lx += 30 + g.MeasureString(series[i].Item1, new Font("Segoe UI", 8.5f)).Width; }
                Frames.Axes(g, x0, y0, w, h, xmax, ymax, new[] { 0, ymax / 4, ymax / 2, ymax * 3 / 4, ymax }, m => m.ToString(ymax >= 20 ? "0" : "0.#", U.Inv) + " " + unit);
                for (int i = 0; i < series.Count; i++) Frames.Lines(g, xs, series[i].Item2, x0, y0, w, h, xmax, ymax, Colours[i % Colours.Length], 1.5f);
                b.Save(path, ImageFormat.Png);
            }
        }
        // A bar chart: names with one value each, largest first.
        static void BarChart(string path, string title, List<Tuple<string, double>> rows, string unit)
        {
            rows = rows.Where(r => r.Item2 > 0).OrderByDescending(r => r.Item2).Take(24).ToList(); if (rows.Count == 0) return;
            using (var b = new Bitmap(1400, 60 + rows.Count * 26)) using (var g = Frames.NewChart(b))
            {
                Frames.Txt(g, title, 20, 6, "#EEE8F2", 11); double max = rows[0].Item2; float x0 = 620, w = 660;
                for (int i = 0; i < rows.Count; i++)
                {
                    float y = 40 + i * 26; var name = rows[i].Item1.Length > 86 ? rows[i].Item1.Substring(0, 86) + "…" : rows[i].Item1;
                    Frames.Txt(g, name, 20, y + 2, "#B0A6BE", 8.5f);
                    using (var br = new SolidBrush(ColorTranslator.FromHtml(Colours[i % Colours.Length]))) g.FillRectangle(br, x0, y + 3, (float)(w * rows[i].Item2 / max), 16);
                    Frames.Txt(g, rows[i].Item2.ToString(rows[i].Item2 >= 100 ? "0" : "0.0#", U.Inv) + " " + unit, x0 + (float)(w * rows[i].Item2 / max) + 6, y + 2, "#EEE8F2", 8.5f);
                }
                b.Save(path, ImageFormat.Png);
            }
        }

        // A histogram: how many frames fell in each band of frame time.
        static void Histogram(string path, string title, double[] ms)
        {
            if (ms.Length < 10) return; var sorted = ms.OrderBy(v => v).ToArray(); double hi = Math.Min(sorted[sorted.Length - 1], sorted[(int)(sorted.Length * 0.995)] * 1.15), lo = sorted[0]; int bins = 60; var count = new int[bins];
            foreach (var v in ms) { int i = (int)Math.Min(bins - 1, Math.Max(0, (v - lo) / Math.Max(0.001, hi - lo) * bins)); count[i]++; }
            using (var b = new Bitmap(1400, 380)) using (var g = Frames.NewChart(b))
            {
                Frames.Txt(g, title, 90, 6, "#EEE8F2", 11); float x0 = 90, y0 = 40, w = 1280, h = 290; int max = Math.Max(1, count.Max());
                using (var br = new SolidBrush(ColorTranslator.FromHtml("#F2709C"))) for (int i = 0; i < bins; i++) { float bh = h * count[i] / max; g.FillRectangle(br, x0 + w * i / bins + 1, y0 + h - bh, w / bins - 2, bh); }
                using (var ax = Frames.P("#3A3247", 1)) g.DrawLine(ax, x0, y0 + h, x0 + w, y0 + h);
                for (int k = 0; k <= 8; k++) { double v = lo + (hi - lo) * k / 8; Frames.Txt(g, $"{v:0.0} ms ({1000 / v:0} fps)", x0 + w * k / 8 - 30, y0 + h + 6, "#6A6078", 8); }
                b.Save(path, ImageFormat.Png);
            }
        }
        static string Pc(double[] sorted, double q) => sorted.Length == 0 ? "" : sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * q))].ToString("0.00", U.Inv);

        public class Part { public string Title, Text; public List<string> Table = new List<string>(); public string Chart; }

        // Writes the analysis into the run's folder and gives its parts (for the window).
        public static List<Part> Write(string dir)
        {
            var parts = new List<Part>(); var json = new Dictionary<string, object>();
            Func<string, string> F = n => Path.Combine(dir, n);
            Action<string, string, string, List<string>, string> add = (title, text, chart, table, key) =>
            {
                var p = new Part { Title = title, Text = text ?? "", Chart = chart != null && File.Exists(F(chart)) ? chart : null }; if (table != null) p.Table = table; parts.Add(p);
            };
            foreach (var old in Directory.GetFiles(dir, "analysis-*.png")) { try { File.Delete(old); } catch { } }
            var run = new Dictionary<string, object>(); try { run = Json.Parse(U.Read(F("run.json"))) as Dictionary<string, object> ?? run; } catch { }
            string result = Json.S(run, "result") ?? "";
            var log = File.Exists(F("game-log.txt")) ? File.ReadAllLines(F("game-log.txt")) : new string[0];

            // Frames (charts made with the run).
            var fr = Json.At(run, "frames") as Dictionary<string, object>;
            if (fr != null)
            {
                var keys = new[] { "fps_median", "fps_average", "fps_1pct_low", "fps_01pct_low", "frametime_median_ms", "frametime_p99_ms", "frametime_max_ms", "stutters", "cpu_busy_ms_median", "gpu_busy_ms_median", "gpu_wait_ms_median", "limited_by" };
                var tb = new List<string> { "| | |", "|---|---|" }; foreach (var k in keys) if (fr.ContainsKey(k)) tb.Add($"| {k.Replace('_', ' ')} | {Convert.ToString(fr[k], U.Inv)} |");
                add("Frames", "Every frame of the timed seconds, from PresentMon. The higher of CPU busy and graphics card busy is what limits the fps. Every number: frames.md.", null, tb, "frames");
                if (File.Exists(F("frametimes.png"))) parts[parts.Count - 1].Chart = "frametimes.png";
                json["frames"] = fr;
            }
            var pm = PmTable.Load(F("frametimes.csv"));
            if (pm != null && pm.Count > 20)
            {
                var times = pm.Times(); var ft = Enumerable.Range(0, pm.Count).Select(i => pm.N(i, "MsBetweenPresents") ?? 0).ToArray(); var ok = ft.Where(v => v > 0).ToArray(); var so = ok.OrderBy(v => v).ToArray(); double med = so[so.Length / 2];
                Histogram(F("analysis-frame-histogram.png"), "How the frame times are spread: a narrow hill is even motion, a long tail to the right is stutter.", ok);
                var pt = new List<string> { "| share of frames faster than | frame time ms | fps |", "|---|---|---|" };
                foreach (var q in new[] { 0.01, 0.05, 0.25, 0.5, 0.75, 0.9, 0.95, 0.99, 0.999 }) { var v = so[Math.Min(so.Length - 1, (int)(so.Length * q))]; pt.Add($"| {q * 100:0.#}% | {v:0.00} | {1000 / v:0.0} |"); }
                double mean = ok.Average(), sd = Math.Sqrt(ok.Select(v => (v - mean) * (v - mean)).Average());
                add("Frame times: how they are spread", $"{ok.Length} frames. Mean {mean:0.00} ms, standard deviation {sd:0.00} ms ({100 * sd / mean:0}% of the mean: under 10% feels even, over 25% feels rough). Frame after frame the time changed by {Enumerable.Range(1, ok.Length - 1).Select(i => Math.Abs(ok[i] - ok[i - 1])).Average():0.00} ms on average.", "analysis-frame-histogram.png", pt, "spread");
                // fps second by second.
                var bySec = new SortedDictionary<int, List<double>>(); for (int i = 0; i < pm.Count; i++) { if (ft[i] <= 0) continue; int sec = (int)Math.Floor(times[i]); if (!bySec.TryGetValue(sec, out var l)) bySec[sec] = l = new List<double>(); l.Add(ft[i]); }
                if (bySec.Count > 3)
                {
                    var xs = bySec.Keys.Select(k => (double)k).ToArray();
                    LineChart(F("analysis-fps-by-second.png"), "fps second by second: average, and the slowest frame of each second.", xs, new List<Tuple<string, double?[]>> { Tuple.Create("average fps", bySec.Values.Select(l => (double?)(1000 / l.Average())).ToArray()), Tuple.Create("slowest frame, as fps", bySec.Values.Select(l => (double?)(1000 / l.Max())).ToArray()) }, "fps");
                    var avg = bySec.Values.Select(l => 1000 / l.Average()).ToArray();
                    add("fps second by second", $"Best second {avg.Max():0.0} fps, worst second {avg.Min():0.0} fps.", "analysis-fps-by-second.png", null, "fps_by_second");
                }
                // Where each frame's time went (PresentMon's own split), averages.
                var split = new List<Tuple<string, double>>();
                foreach (var c in new[] { Tuple.Create("MsCPUBusy", "CPU busy: the game and translation layer working"), Tuple.Create("MsCPUWait", "CPU wait: the CPU side waiting (for the card or a lock)"), Tuple.Create("MsGPUBusy", "graphics card busy"), Tuple.Create("MsGPUWait", "graphics card idle, waiting for the CPU"), Tuple.Create("MsInPresentAPI", "inside the present call"), Tuple.Create("MsUntilDisplayed", "from present until on screen"), Tuple.Create("MsGPULatency", "from frame start until the card starts on it"), Tuple.Create("MsAnimationError", "animation error (unevenness of motion)") })
                    if (pm.Has(c.Item1)) { var v = Enumerable.Range(0, pm.Count).Select(i => pm.N(i, c.Item1)).Where(x => x != null).Select(x => Math.Abs(x.Value)).ToArray(); if (v.Length > 0) split.Add(Tuple.Create(c.Item2, v.Average())); }
                if (split.Count > 0)
                {
                    BarChart(F("analysis-frame-split.png"), "PresentMon's split of the average frame, milliseconds (CPU and card overlap in time).", split, "ms");
                    add("Where the frame's time goes (PresentMon)", "Measured from outside the game for every frame. 'CPU busy' close to the whole frame time with the card waiting means the CPU side limits the fps; the reverse means the card does.", "analysis-frame-split.png", new[] { "| | average ms |", "|---|---|" }.Concat(split.Select(t => $"| {t.Item1} | {t.Item2:0.00} |")).ToList(), "split");
                }
                // The worst frames, with what the PC was doing that second.
                var telRows = U.Csv(F("pc-activity.csv")); double t0 = times.Length > 0 ? times[0] : 0;
                var worst = Enumerable.Range(0, pm.Count).Where(i => ft[i] > 2 * med).OrderByDescending(i => ft[i]).Take(12).OrderBy(i => times[i]).ToList();
                if (worst.Count > 0)
                {
                    var wt = new List<string> { "| at second | frame ms | CPU busy ms | card busy ms | free RAM MB | hard page faults /s | disk read MB/s | busiest game thread % |", "|---|---|---|---|---|---|---|---|" };
                    foreach (var i in worst) { int sec = (int)Math.Round(times[i] - t0); var tr = telRows.Count > 0 ? telRows[Math.Max(0, Math.Min(telRows.Count - 1, sec - 1))] : null; wt.Add($"| {times[i] - t0:0.0} | {ft[i]:0.0} | {pm.N(i, "MsCPUBusy"):0.0} | {pm.N(i, "MsGPUBusy"):0.0} | {tr?.Get("ram_free_mb")} | {tr?.Get("hard_page_faults_per_s")} | {tr?.Get("game_disk_read_mb_s")} | {tr?.Get("game_busiest_thread_pct")} |"); }
                    add("The worst frames (stutters)", $"{Enumerable.Range(0, pm.Count).Count(i => ft[i] > 2 * med)} frames took more than twice the median ({med:0.0} ms). The longest, in order, with what the PC was doing in that second:", null, wt, "stutters");
                }
            }
            json["reached"] = Json.S(run, "reached"); json["result"] = result;

            // Memory through the whole run.
            var mem = U.Csv(F("memory.csv"));
            if (mem.Count > 1)
            {
                var xs = mem.Select(r => U.D(r.Get("time_s"))).ToArray(); Func<string, double?[]> gb = c => Col(mem, c).Select(v => v / 1024).ToArray();
                LineChart(F("analysis-memory.png"), "Memory through the whole run, GB. Committed = promised to programs (RAM plus page file). At its limit, Windows closes programs.", xs,
                    new List<Tuple<string, double?[]>> { Tuple.Create("game, committed", gb("game_committed_mb")), Tuple.Create("game, in RAM", gb("game_in_ram_mb")), Tuple.Create("Windows, committed", gb("windows_committed_mb")), Tuple.Create("Windows' commit limit", gb("windows_commit_limit_mb")), Tuple.Create("free RAM", gb("ram_free_mb")) }, "GB");
                double gPeak = Col(mem, "game_committed_mb").Max() ?? 0, sPeak = Col(mem, "windows_committed_mb").Max() ?? 0, lim = Col(mem, "windows_commit_limit_mb").Max() ?? 0, freeMin = Col(mem, "ram_free_mb").Min() ?? 0;
                double g0 = U.D(mem[Math.Min(mem.Count - 1, 6)].Get("game_committed_mb")), g1 = U.D(mem[mem.Count - 1].Get("game_committed_mb")); double mins = Math.Max(0.1, (xs[xs.Length - 1] - xs[Math.Min(xs.Length - 1, 6)]) / 60);
                var txt = $"The game committed {gPeak / 1024:0.0} GB at most; Windows {sPeak / 1024:0.0} of {lim / 1024:0.0} GB ({(lim > 0 ? 100 * sPeak / lim : 0):0}% of its limit); free RAM fell to {freeMin / 1024:0.0} GB."
                    + (lim > 0 && sPeak / lim >= 0.9 ? " Windows was nearly out of memory: a bigger page file gives more room." : "") + (freeMin < 1024 ? " Under 1 GB of RAM was free: Windows was paging, which makes frames uneven." : "");
                add("Memory", txt, "analysis-memory.png", new List<string> { "| | |", "|---|---|", $"| game committed, highest | {gPeak / 1024:0.00} GB |", $"| game committed, growth after the first 30 s | {(g1 - g0) / 1024 / mins:0.00} GB a minute |", $"| Windows committed, highest | {sPeak / 1024:0.00} GB |", $"| Windows' commit limit | {lim / 1024:0.00} GB |", $"| free RAM, lowest | {freeMin / 1024:0.00} GB |" }, "memory");
                json["memory"] = new Dictionary<string, object> { ["game_committed_peak_mb"] = gPeak, ["windows_committed_peak_mb"] = sPeak, ["windows_commit_limit_mb"] = lim, ["ram_free_min_mb"] = freeMin, ["game_growth_mb_per_min"] = Math.Round((g1 - g0) / mins) };
            }

            // The PC during the timed seconds.
            var tel = U.Csv(F("pc-activity.csv"));
            if (tel.Count > 1)
            {
                var xs = tel.Select(r => U.D(r.Get("time_s"))).ToArray();
                var each = tel.Select(r => (r.Get("cpu_each_logical_pct") ?? "").Split(';')).ToList(); int n = each.Max(e => e.Length);
                if (n > 1)
                {
                    var ser = new List<Tuple<string, double?[]>>(); var avg = new List<Tuple<string, double>>();
                    for (int c = 0; c < n; c++) { var col = each.Select(e => c < e.Length && U.TryD(e[c], out var d) ? d : (double?)null).ToArray(); ser.Add(Tuple.Create("CPU " + c, col)); avg.Add(Tuple.Create("CPU " + c, col.Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average())); }
                    LineChart(F("analysis-cores.png"), "Every logical CPU during the timed seconds, percent busy. One at 100% with the rest low: one thread limits the game.", xs, ser, "%", 100);
                    int full = avg.Count(a => a.Item2 >= 90);
                    add("CPU, every logical CPU", $"{full} of {n} logical CPUs were at 90% or more on average." + (full >= n - 1 ? " The whole CPU was busy: shaders being built, another program, or a build that spreads its work." : full <= 2 ? " Most of the CPU was idle: the game waits on one or two threads." : ""),
                        "analysis-cores.png", new[] { "| logical CPU | average % |", "|---|---|" }.Concat(avg.Select(a => $"| {a.Item1} | {a.Item2:0} |")).ToList(), "cores");
                }
                LineChart(F("analysis-card.png"), "Graphics card during the timed seconds: use in percent.", xs, new List<Tuple<string, double?[]>> { Tuple.Create("3D", Col(tel, "gpu_3d_pct")), Tuple.Create("copy", Col(tel, "gpu_copy_pct")), Tuple.Create("compute", Col(tel, "gpu_compute_pct")) }, "%", 100);
                double g3 = Col(tel, "gpu_3d_pct").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average(), vr = Col(tel, "game_vram_mb").Max() ?? 0, vt = Col(tel, "vram_used_mb").Max() ?? 0;
                add("Graphics card", $"3D use {g3:0}% on average; the game held {vr / 1024:0.0} GB of video memory ({vt / 1024:0.0} GB in use on the card in all)." + (g3 < 70 ? " The card had time to spare: the CPU side limits the fps." : " The card was close to full use."), "analysis-card.png", null, "card");
                LineChart(F("analysis-disk.png"), "The game's disk traffic (MB a second) and Windows' hard page faults (pages a second, divided by 100).", xs, new List<Tuple<string, double?[]>> { Tuple.Create("disk read MB/s", Col(tel, "game_disk_read_mb_s")), Tuple.Create("disk write MB/s", Col(tel, "game_disk_write_mb_s")), Tuple.Create("hard faults /100", Col(tel, "hard_page_faults_per_s").Select(v => v / 100).ToArray()) }, "");
                double hf = Col(tel, "hard_page_faults_per_s").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average();
                add("Disk and paging", $"Hard page faults: {hf:0} a second on average." + (hf > 500 ? " That is a lot: Windows was reading memory back from disk during the timing (the page file, or game files it maps), which happens when too little RAM is free. Threads stop while they wait for it." : ""), "analysis-disk.png", null, "disk");
                LineChart(F("analysis-system.png"), "The system during the timed seconds: context switches (thousands a second), time in driver work (DPC + interrupts, %), disk busy (%), disk queue.", xs, new List<Tuple<string, double?[]>> { Tuple.Create("context switches, thousands/s", Col(tel, "context_switches_per_s").Select(v => v / 1000).ToArray()), Tuple.Create("DPC %", Col(tel, "cpu_dpc_pct")), Tuple.Create("interrupt %", Col(tel, "cpu_interrupt_pct")), Tuple.Create("disk busy %", Col(tel, "disk_busy_pct")), Tuple.Create("disk queue", Col(tel, "disk_queue")) }, "");
                Func<string, string> av = c => { var v = Col(tel, c).Where(x => x != null).Select(x => x.Value).ToArray(); return v.Length == 0 ? "" : v.Average().ToString(v.Average() >= 100 ? "0" : "0.0", U.Inv); };
                Func<string, string> mx = c => { var v = Col(tel, c).Where(x => x != null).Select(x => x.Value).ToArray(); return v.Length == 0 ? "" : v.Max().ToString(v.Max() >= 100 ? "0" : "0.0", U.Inv); };
                var sysT = new List<string> { "| | average | highest |", "|---|---|---|" };
                foreach (var c in new[] { "cpu_use_pct", "cpu_busiest_logical_cpu_pct", "cpu_clock_mhz", "cpu_clock_pct_of_base", "game_cpu_pct_of_one_core", "game_threads", "game_threads_over_50pct", "game_busiest_thread_pct", "game_handles", "game_ram_mb", "ram_free_mb", "game_vram_mb", "vram_used_mb", "game_shared_gpu_mb", "context_switches_per_s", "cpu_dpc_pct", "cpu_interrupt_pct", "page_faults_per_s", "hard_page_faults_per_s", "disk_busy_pct", "disk_queue", "game_disk_read_mb_s", "game_disk_write_mb_s" })
                    if (tel[0].ContainsKey(c)) sysT.Add($"| {c.Replace('_', ' ')} | {av(c)} | {mx(c)} |");
                add("The system, every counter", "Windows' own counters, once a second while the frames were timed. A high DPC or interrupt share points at a driver; a busy disk or queue at loading during play; many context switches at threads handing work back and forth.", "analysis-system.png", sysT, "system");
                var nv = U.Csv(F("nvidia.csv"));
                if (nv.Count > 2)
                {
                    Func<string, double?[]> nc = key => { var k = nv[0].Keys.FirstOrDefault(x => x.Trim().StartsWith(key)); return k == null ? new double?[0] : nv.Select(r => U.TryD((r.Get(k) ?? "").Replace("MiB", "").Replace("W", "").Replace("%", "").Replace("MHz", "").Trim(), out var d) ? d : (double?)null).ToArray(); };
                    var nx = Enumerable.Range(0, nv.Count).Select(i => (double)i).ToArray();
                    LineChart(F("analysis-nvidia.png"), "NVIDIA card, from its driver: power (W), temperature (°C), use (%), memory controller use (%), fan (%).", nx, new List<Tuple<string, double?[]>> { Tuple.Create("power W", nc("power.draw")), Tuple.Create("temperature °C", nc("temperature.gpu")), Tuple.Create("use %", nc("utilization.gpu")), Tuple.Create("memory controller %", nc("utilization.memory")), Tuple.Create("fan %", nc("fan.speed")) }, "");
                    Func<string, string> na = key => { var v = nc(key).Where(x => x != null).Select(x => x.Value).ToArray(); return v.Length == 0 ? "" : $"{v.Average():0} (highest {v.Max():0})"; };
                    add("NVIDIA card", "A card held under its power limit or at a high temperature is being throttled; a low clock with low use means the card was not asked for more.", "analysis-nvidia.png", new List<string> { "| | average (highest) |", "|---|---|", "| power W | " + na("power.draw") + " |", "| power limit W | " + na("power.limit") + " |", "| temperature °C | " + na("temperature.gpu") + " |", "| core clock MHz | " + na("clocks.gr") + " |", "| memory clock MHz | " + na("clocks.mem") + " |", "| use % | " + na("utilization.gpu") + " |", "| video memory used MiB | " + na("memory.used") + " |", "| fan % | " + na("fan.speed") + " |" }, "nvidia");
                }
                json["pc"] = new Dictionary<string, object> { ["gpu_3d_pct_avg"] = Math.Round(g3, 1), ["game_vram_peak_mb"] = vr, ["hard_page_faults_per_s_avg"] = Math.Round(hf) };
            }
            var ths = U.Csv(F("game-threads-by-second.csv"));
            if (ths.Count > 1)
            {
                var names = ths[0].Keys.Where(k => k != "second").Take(8).ToList(); var xs = ths.Select(r => U.D(r.Get("second"))).ToArray();
                LineChart(F("analysis-threads.png"), "The game's busiest threads, percent of one CPU core. A thread near 100% is flat out: the frames wait for it.", xs, names.Select(nm => Tuple.Create(nm, Col(ths, nm))).ToList(), "%", 100);
                var all = U.Csv(F("game-threads.csv")).Take(12).ToList();
                add("The game's threads", all.Count > 0 ? $"Busiest: {(all[0].Get("name") != "" ? all[0].Get("name") : "thread " + all[0].Get("thread_id"))} at {all[0].Get("average_pct_of_one_core")}% of one core." : "", "analysis-threads.png",
                    new[] { "| thread | average % of one core | highest % |", "|---|---|---|" }.Concat(all.Select(t => $"| {(t.Get("name") != "" ? t.Get("name") : "thread " + t.Get("thread_id"))} | {t.Get("average_pct_of_one_core")} | {t.Get("highest_pct")} |")).ToList(), "threads");
            }

            var allTh = U.Csv(F("game-threads.csv"));
            if (allTh.Count > 3)
            {
                var fam = allTh.GroupBy(t => { var nme = t.Get("name") ?? ""; return nme == "" ? "(unnamed threads)" : Regex.Replace(nme, @"[-_ ]?\d+$", "") ; }).Select(gp => Tuple.Create($"{gp.Key} ({gp.Count()} thread{(gp.Count() > 1 ? "s" : "")})", gp.Sum(t => U.D(t.Get("average_pct_of_one_core"))))).ToList();
                BarChart(F("analysis-thread-groups.png"), "The game's CPU time by kind of thread: percent of one core, summed over the threads of each kind.", fam, "%");
                double tot = fam.Sum(t => t.Item2);
                add("The game's threads by kind", $"The game used {tot / 100:0.0} cores' worth of CPU in all, on {allTh.Count} threads; {allTh.Count(t => U.D(t.Get("average_pct_of_one_core")) < 1)} of them did next to nothing.", "analysis-thread-groups.png", new[] { "| kind | % of one core |", "|---|---|" }.Concat(fam.OrderByDescending(t => t.Item2).Take(20).Select(t => $"| {t.Item1} | {t.Item2:0.0} |")).ToList(), "thread_groups");
            }

            // The build's own log: where a frame goes, by every "N ms ..." it reports per frame (medians of the last 30 reports).
            var info = log.Where(l => l.Contains(" INFO ")).ToArray();
            var partsMs = new Dictionary<string, List<double>>(); var order = new List<string>();
            foreach (var l in info.Where(l => l.IndexOf("per frame", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var m0 = Regex.Match(l, @"INFO\s+([\w:]+):\s+(.*)$"); if (!m0.Success) continue;
                string body = m0.Groups[2].Value; string topic = Regex.Replace(Regex.Split(body, @"[:(]")[0], @"\s+", " ").Trim(); topic = Regex.Replace(topic, @"\d+(\.\d+)?", "#"); if (topic.Length > 70) topic = topic.Substring(0, 70);
                if (Regex.IsMatch(body, @"fps,? [\d.]+ ms/frame")) continue;   // (the window title repeated in the log: the frame itself, not a part of it)
                foreach (Match m in Regex.Matches(body, @"(\d+(?:\.\d+)?) ms\b\s*((?:[a-z][\w'-]*\s*){0,9})"))
                {
                    var what = m.Groups[2].Value.Trim(); var key = topic + (what != "" ? " › " + what : "");
                    if (!partsMs.TryGetValue(key, out var lst)) { partsMs[key] = lst = new List<double>(); order.Add(key); }
                    lst.Add(U.D(m.Groups[1].Value));
                }
            }
            var fp = partsMs.Select(k => Tuple.Create(k.Key, Med(k.Value.Skip(Math.Max(0, k.Value.Count - 30))))).Where(t => t.Item2 >= 0.05).OrderByDescending(t => t.Item2).ToList();
            if (fp.Count > 0)
            {
                BarChart(F("analysis-frame-parts.png"), "Where a frame goes, from the build's own log: milliseconds per frame (medians of its last 30 reports). Parts overlap; they do not add up.", fp, "ms");
                add("Where a frame goes (the build's own log)", "Every time the build's log reports per frame, largest first. These are the build's own words; parts on different threads overlap, so they do not add up to the frame time. Compare two builds line by line with this table.",
                    "analysis-frame-parts.png", new[] { "| part | ms per frame |", "|---|---|" }.Concat(fp.Take(40).Select(t => $"| {t.Item1} | {t.Item2:0.00} |")).ToList(), "frame_parts");
                U.Write(F("frame-parts.csv"), "part,ms_per_frame\r\n" + string.Join("\r\n", fp.Select(t => "\"" + t.Item1.Replace("\"", "'") + "\"," + t.Item2.ToString("0.###", U.Inv))) + "\r\n");
                json["frame_parts_ms"] = fp.Take(40).ToDictionary(t => t.Item1, t => (object)Math.Round(t.Item2, 3));
            }
            // Data moved per frame (every "N MB" the log reports per frame).
            var mbs = new Dictionary<string, List<double>>();
            foreach (var l in info.Where(l => l.IndexOf("per frame", StringComparison.OrdinalIgnoreCase) >= 0 && l.Contains(" MB")))
            {
                var m0 = Regex.Match(l, @"INFO\s+([\w:]+):\s+(.*)$"); if (!m0.Success) continue; string body = m0.Groups[2].Value; string topic = Regex.Replace(Regex.Replace(Regex.Split(body, @"[:(]")[0], @"\s+", " ").Trim(), @"\d+(\.\d+)?", "#"); if (topic.Length > 70) topic = topic.Substring(0, 70);
                foreach (Match m in Regex.Matches(body, @"(\d+(?:\.\d+)?) MB\b\s*((?:[a-z][\w'-]*\s*){0,7})")) { var key = topic + (m.Groups[2].Value.Trim() != "" ? " › " + m.Groups[2].Value.Trim() : ""); if (!mbs.TryGetValue(key, out var lst)) mbs[key] = lst = new List<double>(); lst.Add(U.D(m.Groups[1].Value)); }
            }
            var mbp = mbs.Select(k => Tuple.Create(k.Key, Med(k.Value.Skip(Math.Max(0, k.Value.Count - 30))))).Where(t => t.Item2 >= 0.01).OrderByDescending(t => t.Item2).ToList();
            if (mbp.Count > 0)
            {
                BarChart(F("analysis-data-per-frame.png"), "Data the build moves every frame, from its own log: megabytes per frame (medians of its last 30 reports).", mbp, "MB");
                add("Data moved per frame (the build's own log)", "Copying memory is what these translation layers spend most of their time on. Fewer megabytes a frame is the most direct way to a shorter frame.", "analysis-data-per-frame.png", new[] { "| what | MB per frame |", "|---|---|" }.Concat(mbp.Take(30).Select(t => $"| {t.Item1} | {t.Item2:0.00} |")).ToList(), "data_per_frame");
                json["data_mb_per_frame"] = mbp.Take(30).ToDictionary(t => t.Item1, t => (object)Math.Round(t.Item2, 3));
            }
            // Against the fastest build on this PC: the same parts side by side.
            try
            {
                string me = Json.S(run, "build"), best = null, bestDir = null; double bestFps = 0;
                foreach (var r in U.Csv(Path.Combine(Lab.Export, "results.csv")))
                {
                    if (r.Get("counted") != "True" || r.Get("build") == me || !U.TryD(r.Get("fps_median"), out var f0) || f0 <= bestFps) continue;
                    var d0 = Path.Combine(Lab.Export, r.Get("build"), r.Get("run")); if (r.Get("console") != Json.S(run, "console") || !File.Exists(Path.Combine(d0, "frame-parts.csv"))) continue;
                    bestFps = f0; best = r.Get("build") + " " + r.Get("run"); bestDir = d0;
                }
                if (bestDir != null && fp.Count > 0 && File.Exists(Path.Combine(bestDir, "frame-parts.csv")))
                {
                    var other = U.Csv(Path.Combine(bestDir, "frame-parts.csv")).ToDictionary(r => r.Get("part") ?? "", r => U.D(r.Get("ms_per_frame")));
                    var both = fp.Where(t => other.ContainsKey(t.Item1)).Select(t => new { t.Item1, Mine = t.Item2, Theirs = other[t.Item1], D = t.Item2 - other[t.Item1] }).OrderByDescending(x => Math.Abs(x.D)).Take(25).ToList();
                    if (both.Count > 0)
                    {
                        BarChart(F("analysis-vs-fastest.png"), $"Parts of the frame where this run is SLOWER than {best} ({bestFps:0.0} fps): extra milliseconds per frame.", both.Where(x => x.D > 0).Select(x => Tuple.Create(x.Item1, x.D)).ToList(), "ms more");
                        add($"Against the fastest build on this PC ({best}, {bestFps:0.0} fps)", "The same lines of both builds' logs, largest difference first. Positive: this run spends more there. Only lines both builds report can be compared.", "analysis-vs-fastest.png",
                            new[] { "| part | this run ms | fastest ms | difference ms |", "|---|---|---|---|" }.Concat(both.Select(x => $"| {x.Item1} | {x.Mine:0.00} | {x.Theirs:0.00} | {x.D:+0.00;-0.00} |")).ToList(), "vs_fastest");
                    }
                }
            }
            catch { }
            // Shaders (pipelines) made per second.
            var pl = info.Select(l => Regex.Match(l, @"pipelines per second: ([\d.]+) used by the title for the first time.*?made ([\d.]+) that a draw")).Where(m => m.Success).ToList();
            if (pl.Count > 3)
            {
                var xs = Enumerable.Range(0, pl.Count).Select(i => (double)i).ToArray(); var made = pl.Select(m => (double?)U.D(m.Groups[2].Value)).ToArray(); var first = pl.Select(m => (double?)U.D(m.Groups[1].Value)).ToArray();
                LineChart(F("analysis-shaders.png"), "Shaders (pipelines) per second through the run, one point per report of the build's log.", xs, new List<Tuple<string, double?[]>> { Tuple.Create("made", made), Tuple.Create("first used by the game", first) }, "/s");
                double late = made.Skip(Math.Max(0, made.Length - 20)).Select(v => v.Value).Average(); bool warming = late >= 1;
                add("Shaders being built", $"In the last 20 reports {late:0.0} pipelines a second were still being made." + (warming ? " The build was still warming up while it was timed: its fps is lower than it will be once they are made. Run it again (or longer)." : " The build was warm when it was timed."), "analysis-shaders.png", null, "shaders");
                json["shaders"] = new Dictionary<string, object> { ["made_per_s_at_the_end"] = Math.Round(late, 2), ["still_warming_up"] = warming };
            }
            // The picture: like for like?
            Func<string, string> line = key => { var l = log.FirstOrDefault(x => Regex.IsMatch(x, @"^\s*" + key + @"\s{2,}")); return l == null ? "" : Regex.Replace(l.Trim(), @"^\S+\s+", ""); };
            string disp = line("display"), ups = line("upscaling"), con = line("console");
            if (disp != "" || ups != "")
            {
                var dm = Regex.Match(disp, @"(\d+)x(\d+).*?scene (\d+)x(\d+)"); bool native = !dm.Success || (dm.Groups[1].Value == dm.Groups[3].Value && dm.Groups[2].Value == dm.Groups[4].Value);
                bool dlss = Regex.IsMatch(ups, @"(?i)DLSS (on|active|enabled|quality|balanced|performance|dlaa)") && !Regex.IsMatch(ups, @"(?i)DLSS asked, not available"); bool fg = Regex.IsMatch(ups, @"(?i)frame generation (on|active|enabled|\dx)") ;
                var note = native && !dlss && !fg ? "Like for like: the scene is drawn at the display's size, with no upscaling and no generated frames." : "NOT like for like with a native run:" + (!native ? " the scene is drawn smaller than the display;" : "") + (dlss ? " DLSS upscaling is on;" : "") + (fg ? " frame generation is on (PresentMon counts generated frames too);" : "");
                add("The picture (like for like?)", note, null, new List<string> { "| | |", "|---|---|", "| display | " + disp + " |", "| upscaling | " + ups + " |", "| console | " + (con != "" ? con : Json.S(run, "console")) + " |" }, "picture");
                json["picture"] = new Dictionary<string, object> { ["display"] = disp, ["upscaling"] = ups, ["native"] = native, ["dlss"] = dlss, ["frame_generation"] = fg, ["like_for_like"] = native && !dlss && !fg };
            }
            // Why a game that closed did.
            if (result.Contains("closed by itself") || result.Contains("not timed"))
            {
                var errs = log.Where(l => Regex.IsMatch(l, @"^Error:|panicked|\bERROR\b|refusing|DEVICE_REMOVED|DEVICE_HUNG|OUTOFMEMORY|out of memory|unhandled exception")).ToList(); string last = errs.LastOrDefault() ?? ""; string all = string.Join("\n", errs);
                string kind = Regex.IsMatch(all, "DEVICE_REMOVED|DEVICE_HUNG|device removed") ? "the graphics card's driver dropped the game (device removed)"
                    : Regex.IsMatch(all, "(?i)OUTOFMEMORY|out of memory|commit") || result.Contains("out of memory") ? "out of memory"
                    : Regex.IsMatch(all, "refusing to use") ? "the build refused a folder it was given (cache or game data inside its own folder)"
                    : Regex.IsMatch(all, "not a size|not a value|unknown value|invalid value|cannot parse") ? "the build refused a setting's value"
                    : Regex.IsMatch(all, "(?i)no such file|cannot find|not found") ? "a file the build needs is missing"
                    : Regex.IsMatch(all, "panicked") ? "the build's own code stopped (a panic)" : last != "" ? "an error in its log" : "no error in its log (closed without saying why)";
                add("Why it closed", "Reason: " + kind + ".", null, errs.Count > 0 ? new[] { "```" }.Concat(errs.Skip(Math.Max(0, errs.Count - 6)).Select(e => e.Length > 300 ? e.Substring(0, 300) + " …" : e)).Concat(new[] { "```" }).ToList() : null, "crash");
                json["closed_because"] = kind; json["last_errors"] = errs.Skip(Math.Max(0, errs.Count - 6)).ToArray();
            }
            // What the build complained about.
            var wl = File.Exists(F("game-warnings.txt")) ? File.ReadAllLines(F("game-warnings.txt")).Where(l => l.Trim() != "").Take(25).ToList() : new List<string>();
            if (wl.Count > 0) add("The build's warnings and errors", "Most frequent first (numbers and addresses replaced by #, so the same message counts once). The whole log: game-log.txt.", null, new[] { "```" }.Concat(wl.Select(l => l.Length > 260 ? l.Substring(0, 260) + " …" : l)).Concat(new[] { "```" }).ToList(), "warnings");
            // How it was started.
            var st = new List<string> { "| | |", "|---|---|", "| launcher | " + Json.S(run, "launcher") + " " + Json.S(run, "launcher_arguments") + " |", "| source | " + Json.S(run, "source") + " |", "| commit | " + Json.S(run, "commit") + " |", "| program | " + Json.S(run, "exe") + " |", "| other programs using the CPU | " + (Json.S(run, "background") ?? "").Replace("|", "/") + " |" };
            var ls = Json.L(run, "launcher_settings").Select(o => Convert.ToString(o)).ToList(); var es = Json.L(run, "extra_settings").Select(o => Convert.ToString(o)).ToList();
            add("How it was started", $"{ls.Count} settings from the build's own launcher, {es.Count} added by the test.", null, st.Concat(es.Select(x => "| test setting | " + x + " |")).Concat(ls.Select(x => "| launcher setting | " + x + " |")).ToList(), "started");
            var hw = Json.At(run, "pc") as Dictionary<string, object>;
            if (hw != null) add("This PC at the time", "", null, new[] { "| | |", "|---|---|" }.Concat(hw.Select(k => $"| {k.Key.Replace('_', ' ')} | {Convert.ToString(k.Value, U.Inv)} |")).ToList(), "pc_facts");
            foreach (var shot in new[] { "screenshot-deck.jpg", "screenshot-end.jpg" }) if (File.Exists(F(shot))) { add(shot == "screenshot-deck.jpg" ? "The picture when the timing started" : "The picture when the timing ended", "", null, null, "shot"); parts[parts.Count - 1].Chart = shot; }

            // Tracy (deep runs).
            var zones = U.Csv(F("tracy-self.csv")); if (zones.Count == 0) zones = U.Csv(F("tracy-zones.csv"));
            if (zones.Count > 0)
            {
                var z = zones.Select(r => Tuple.Create(r.Get("name") ?? "", U.D(r.Get("total_ns")) / 1e6)).Where(t => t.Item1 != "").GroupBy(t => t.Item1).Select(gp => Tuple.Create(gp.Key, gp.Sum(t => t.Item2))).ToList();
                BarChart(F("analysis-tracy.png"), "Tracy: total milliseconds in each marked section of the code over the capture (its own time, without the sections inside it).", z, "ms");
                var zt = new[] { "| section | total ms | calls | mean ms | max ms |", "|---|---|---|---|---|" }.Concat(zones.OrderByDescending(r => U.D(r.Get("total_ns"))).Take(40).Select(r => $"| {r.Get("name")} | {U.D(r.Get("total_ns")) / 1e6:0.0} | {r.Get("counts")} | {U.D(r.Get("mean_ns")) / 1e6:0.000} | {U.D(r.Get("max_ns")) / 1e6:0.00} |")).ToList();
                add("Tracy: marked sections", "From this run's Tracy capture. The whole timeline, the call-stack samples (which functions) and the thread waits are in the capture: open it in the Tracy profiler (the button below). Summary: tracy.md.", "analysis-tracy.png", zt, "tracy");
                var gz = U.Csv(F("tracy-gpu.csv")); if (gz.Count > 0) add("Tracy: the graphics card's sections", $"{gz.Count} card sections recorded (tracy-gpu.csv).", null, null, "tracy_gpu");
                if (File.Exists(F("tracy.md"))) add("Tracy: the capture's own summary", "", null, new[] { "```" }.Concat(File.ReadAllLines(F("tracy.md")).Take(120)).Concat(new[] { "```" }).ToList(), "tracy_md");
            }

            var md = new List<string> { "# Analysis: " + Json.S(run, "build") + ", " + Json.S(run, "run"), "", "- Result: " + result, "- Got as far as: " + Json.S(run, "reached"), "" };
            foreach (var p in parts) { md.Add("## " + p.Title); md.Add(""); if (p.Text != "") { md.Add(p.Text); md.Add(""); } if (p.Chart != null) { md.Add("Chart: " + p.Chart); md.Add(""); } if (p.Table.Count > 0) { md.AddRange(p.Table); md.Add(""); } }
            U.Write(F("analysis.md"), string.Join("\r\n", md) + "\r\n");
            try { U.Write(F("analysis.json"), Json.Write(json)); } catch { }
            return parts;
        }
    }
}
