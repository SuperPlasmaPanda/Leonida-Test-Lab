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
            // Tracy (deep runs).
            var zones = U.Csv(F("tracy-self.csv")); if (zones.Count == 0) zones = U.Csv(F("tracy-zones.csv"));
            if (zones.Count > 0)
            {
                var z = zones.Select(r => Tuple.Create(r.Get("name") ?? "", U.D(r.Get("total_ns")) / 1e6)).Where(t => t.Item1 != "").GroupBy(t => t.Item1).Select(gp => Tuple.Create(gp.Key, gp.Sum(t => t.Item2))).ToList();
                BarChart(F("analysis-tracy.png"), "Tracy: total milliseconds in each marked section of the code over the capture (its own time, without the sections inside it).", z, "ms");
                add("Tracy: marked sections", "From this run's Tracy capture. The whole timeline, the call-stack samples (which functions) and the thread waits are in the capture: open it in the Tracy profiler (the button below). Summary: tracy.md.", "analysis-tracy.png", null, "tracy");
            }

            var md = new List<string> { "# Analysis: " + Json.S(run, "build") + ", " + Json.S(run, "run"), "", "- Result: " + result, "- Got as far as: " + Json.S(run, "reached"), "" };
            foreach (var p in parts) { md.Add("## " + p.Title); md.Add(""); if (p.Text != "") { md.Add(p.Text); md.Add(""); } if (p.Chart != null) { md.Add("Chart: " + p.Chart); md.Add(""); } if (p.Table.Count > 0) { md.AddRange(p.Table); md.Add(""); } }
            U.Write(F("analysis.md"), string.Join("\r\n", md) + "\r\n");
            try { U.Write(F("analysis.json"), Json.Write(json)); } catch { }
            return parts;
        }
    }
}
