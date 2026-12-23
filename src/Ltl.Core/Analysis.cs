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
    public static partial class Analysis
    {
        // Read once before frame anatomy. Never use a previous export as input.
        static List<string> ReadLogMetrics(string[] info, string path, Dictionary<string, double> logTimes)
        {
            var shapes = new Dictionary<string, List<double[]>>();
            foreach (var l in info)
            {
                var m0 = Regex.Match(l, @"INFO\s+([\w:]+):\s+(.*)$"); if (!m0.Success) continue; string body = m0.Groups[2].Value; if (body.Contains("0x") && !body.Contains("per ")) continue;
                var nums = Regex.Matches(body, @"(?<![\w.])\d+(?:\.\d+)?(?![\w])").Cast<Match>().Select(m => U.D(m.Value)).Take(12).ToArray(); if (nums.Length == 0) continue;
                string shape = m0.Groups[1].Value.Replace("victory_", "") + ": " + Regex.Replace(body, @"(?<![\w.])\d+(?:\.\d+)?(?![\w])", "#"); if (shape.Length > 150) shape = shape.Substring(0, 150);
                if (!shapes.TryGetValue(shape, out var lst)) shapes[shape] = lst = new List<double[]>(); lst.Add(nums);
            }
            var lm = new List<string> { "line,occurrences,number,median,first_third_median,last_third_median" }; var lt = new List<string> { "| Log line (numbers shown as #) | Times | Median of each number |", "|---|---|---|" };
            foreach (var k in shapes.Where(k => k.Value.Count >= 8).OrderByDescending(k => k.Value.Count).Take(120))
            {
                int n = k.Value.Min(a => a.Length); var meds = new List<string>();
                for (int i = 0; i < n; i++)
                {
                    var col = k.Value.Select(a => a[i]).ToArray(); int third = Math.Max(1, col.Length / 3); double mdv = Med(col), a1 = Med(col.Take(third)), a3 = Med(col.Skip(col.Length - third));
                    var name = BuildMap.NumberName(k.Key, i + 1);
                    if (name != null) logTimes[name] = Math.Round(mdv, 3, MidpointRounding.AwayFromZero);
                    meds.Add(mdv.ToString("0.##", U.Inv)); lm.Add($"\"{k.Key.Replace("\"", "'")}\",{k.Value.Count},{i + 1},{mdv.ToString("0.###", U.Inv)},{a1.ToString("0.###", U.Inv)},{a3.ToString("0.###", U.Inv)}");
                }
                if (lt.Count < 62) lt.Add($"| {k.Key.Replace("|", "/")} | {k.Value.Count} | {string.Join(", ", meds)} |");
            }
            try { File.WriteAllLines(path, lm); }
            catch (IOException ex) { System.Diagnostics.Trace.WriteLine(ex); }
            catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.WriteLine(ex); }
            return lm.Count > 1 ? lt : null;
        }

        // What held the card back, from the reason flags of each reading ("0x0000000000000004"), and the sentence that says so.
        // Only readings that have flags count: an older AMD card, and any AMD or Intel card on Linux, tells none ("[N/A]"), and then nothing is said.
        internal static List<string> HeldBack(IEnumerable<string> flags, out string say)
        {
            var names = new[] { Tuple.Create(0x4L, "power limit"), Tuple.Create(0x8L, "hardware slowdown"), Tuple.Create(0x20L, "heat"), Tuple.Create(0x40L, "heat (hardware)"), Tuple.Create(0x80L, "power supply") };
            var seen = flags.Select(f => long.TryParse((f ?? "").Trim().Replace("0x", ""), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : (long?)null).Where(v => v != null).Select(v => v.Value).ToList();
            say = ""; if (seen.Count == 0) return new List<string>();
            var why = names.Select(x => Tuple.Create(x.Item2, seen.Count(v => (v & x.Item1) != 0))).Where(x => x.Item2 > 0).ToList();
            say = why.Count == 0 ? " The card was not held back by heat or power at any moment." : " Held back by " + string.Join(", ", why.Select(x => $"{x.Item1} in {100.0 * x.Item2 / seen.Count:0}% of the readings")) + ": the fps is below what the card can do.";
            return why.Select(x => x.Item1).ToList();
        }
        // Writes the analysis into the run's folder and gives its parts (for the window).
        // MB written to the shader caches in one second of pc-activity.csv; -1: not known (runs before 20 Dec 2026 too).
        // Memory going out to the page file second after second. One burst is the system making room once (33 MB in one of 20 seconds, with 10 GB free), not a shortage.
        // The share (%) of a card's readings at 95% use or more but under 40% of its power limit, when that is 20% of them or more (else 0):
        // fully busy and yet cold is a card waiting on memory over the PCIe bus, as when its video memory spilled into the PC's RAM (players of
        // NVIDIA's Linux drivers saw 100% at about 65 W, 3 Dec 2026). Five readings at least.
        internal static double BusyAtLowPower(double?[] use, double?[] power, double?[] limit)
        {
            int n = 0, low = 0;
            for (int i = 0; i < Math.Min(use.Length, Math.Min(power.Length, limit.Length)); i++)
            {
                if (use[i] == null || power[i] == null || limit[i] == null || limit[i] <= 0) continue;
                n++; if (use[i] >= 95 && power[i] < 0.4 * limit[i]) low++;
            }
            return n >= 5 && low >= 0.2 * n ? 100.0 * low / n : 0;
        }

        internal static bool ShortOfRam(IEnumerable<double?> writtenPages)
        {
            var w = writtenPages.Where(v => v != null).Select(v => v.Value).ToList(); return w.Count > 0 && w.Average() > 200 && w.Count(v => v > 200) >= Math.Max(2, w.Count / 10.0);
        }
        // How much a reading (MB) grew in each second since the last second that had one. A second without one, and the first that has
        // one, is 0: on Linux the first second can be blank, and all the game held then read as 6 GB loaded in one second.
        internal static double[] Grown(double?[] v)
        {
            var o = new double[v.Length]; double? last = null;
            for (int i = 0; i < v.Length; i++) { if (v[i] == null) continue; o[i] = last == null ? 0 : Math.Max(0, v[i].Value - last.Value); last = v[i]; }
            return o;
        }
        static double Shader(Dictionary<string, string> second) => U.TryD(second.Get("game_shader_write_mb_s"), out var v) ? v : -1;
        public static List<Part> Write(string dir)
        {
            var parts = new List<Part>(); var json = new Dictionary<string, object>(); specs = new Dictionary<string, ChartSpec>();
            Func<string, string> F = n => Path.Combine(dir, n);
            Action<string, string, string, List<string>, string> add = (title, text, chart, table, key) =>
            {
                var p = new Part { Title = title, Text = text ?? "", Chart = chart != null && File.Exists(F(chart)) ? chart : null }; if (table != null) p.Table = table.Where(l => !Regex.IsMatch(l, @"^\|[^|]+\|\s*\|\s*$") || l.Trim() == "| | |").ToList(); parts.Add(p);
            };
            foreach (var old in Directory.GetFiles(dir, "analysis-*.png")) { try { File.Delete(old); } catch { } }
            var run = new Dictionary<string, object>(); try { run = Json.Parse(U.Read(F("run.json"))) as Dictionary<string, object> ?? run; } catch { }
            var sys = SystemWords.Of(Json.S(run, "label")); pageFile = sys.PageFile;
            string result = Json.S(run, "result") ?? "";
            var log = File.Exists(F("game-log.txt")) ? File.ReadAllLines(F("game-log.txt")) : new string[0];

            var info = log.Where(l => l.Contains(" INFO ")).ToArray();
            var logTimes = new Dictionary<string, double>();
            var logTable = ReadLogMetrics(info, F("log-metrics.csv"), logTimes);

            // Frames (charts made with the run).
            var fr = Json.At(run, "frames") as Dictionary<string, object>;
            if (fr != null)
            {
                Func<string, string, string> fv = (k, unit) => fr.ContainsKey(k) && U.TryD(Convert.ToString(fr[k], U.Inv), out var dv) ? dv.ToString(unit == "" ? "0" : "0.0", U.Inv) + (unit != "" ? " " + unit : "") : null;
                var tb = new List<string> { "| | |", "|---|---|" };
                foreach (var r in new[] { Tuple.Create("Median fps", fv("fps_median", "fps")), Tuple.Create("Average fps", fv("fps_average", "fps")), Tuple.Create("1% low", fv("fps_1pct_low", "fps")), Tuple.Create("0.1% low", fv("fps_01pct_low", "fps")),
                    Tuple.Create("Median frame time", fv("frametime_median_ms", "ms")), Tuple.Create("99% of frames under", fv("frametime_p99_ms", "ms")), Tuple.Create("Longest frame", fv("frametime_max_ms", "ms")), Tuple.Create("Stutters", fv("stutters", "")),
                    Tuple.Create("CPU busy per frame", fv("cpu_busy_ms_median", "ms")), Tuple.Create("Card busy per frame", fv("gpu_busy_ms_median", "ms")), Tuple.Create("Card waiting per frame", fv("gpu_wait_ms_median", "ms")), Tuple.Create("Limited by", fr.ContainsKey("limited_by") ? Val(fr["limited_by"]) : null) })
                    if (r.Item2 != null) tb.Add($"| {r.Item1} | {r.Item2} |");
                add("Frames", Json.S(run, "method") == "RouteBench" && Json.At(run, "route_bench") != null
                    ? "Every frame of the camera flight, from PresentMon (the zones' own frames; the route benchmark's own numbers are in run.json as route_bench). Whichever is higher, CPU busy or card busy, limits the fps."
                    : Json.S(run, "method") == "RouteBench"
                    ? "RouteBench script ticks during the camera flight. The 1% low uses the mean of the slowest 1% of tick times."
                    : $"Every timed frame, from {sys.Timer}." + (Json.N(Json.At(run, "frames"), "gpu_busy_ms") > 0 || sys.Name == "Windows" ? " Whichever is higher, CPU busy or card busy, limits the fps." : ""), null, tb, "frames");
                if (File.Exists(F("frametimes.png"))) parts[parts.Count - 1].Chart = "frametimes.png";
                json["frames"] = fr;
            }
            var pm = PmTable.Load(F("frametimes.csv"));
            if (pm != null && pm.Count > 20 && Enumerable.Range(0, pm.Count).Any(i => pm.N(i, "MsBetweenPresents") > 0))
            {
                var times = pm.Times(); var ft = Enumerable.Range(0, pm.Count).Select(i => pm.N(i, "MsBetweenPresents") ?? 0).ToArray(); var ok = ft.Where(v => v > 0).ToArray(); var so = ok.OrderBy(v => v).ToArray(); double med = so[so.Length / 2];
                {
                    double top = Math.Max(50, Math.Ceiling(so[Math.Min(so.Length - 1, (int)(so.Length * 0.998))] * 1.1 / 10) * 10); var tx = times.Select(t => t - times[0]).ToArray();
                    LineChart(F("analysis-frametime.png"), "Frame time (ms, lower is better)", tx, new List<Tuple<string, double?[]>> { Tuple.Create("Frame time", ft.Select(v => v > 0 ? v : (double?)null).ToArray()), Tuple.Create("Median", ft.Select(v => (double?)med).ToArray()) }, "ms", top);
                    if (parts.Count > 0 && parts[parts.Count - 1].Title == "Frames" && File.Exists(F("analysis-frametime.png"))) parts[parts.Count - 1].Chart = "analysis-frametime.png";
                    if (pm.Has("MsCPUBusy") && pm.Has("MsGPUBusy"))
                    {
                        LineChart(F("analysis-cpu-gpu.png"), "CPU and card time per frame (ms)", tx, new List<Tuple<string, double?[]>> { Tuple.Create("CPU busy", Enumerable.Range(0, pm.Count).Select(i => pm.N(i, "MsCPUBusy")).ToArray()), Tuple.Create("Card busy", Enumerable.Range(0, pm.Count).Select(i => pm.N(i, "MsGPUBusy")).ToArray()) }, "ms", top);
                        add("Frames: CPU against the card", "The higher line is what limits the fps.", "analysis-cpu-gpu.png", null, "cpu_gpu");
                    }
                }
                Histogram(F("analysis-frame-histogram.png"), "Frame time spread", ok);
                var pt = new List<string> { "| Share of frames faster than | Frame time (ms) | fps |", "|---|---|---|" };
                foreach (var q in new[] { 0.01, 0.05, 0.25, 0.5, 0.75, 0.9, 0.95, 0.99, 0.999 }) { var v = so[Math.Min(so.Length - 1, (int)(so.Length * q))]; pt.Add($"| {q * 100:0.#}% | {v:0.00} | {1000 / v:0.0} |"); }
                double mean = ok.Average(), sd = Math.Sqrt(ok.Select(v => (v - mean) * (v - mean)).Average());
                add("Frame times: how they are spread", $"{ok.Length} frames · mean {mean:0.0} ms · spread {100 * sd / mean:0}% of the mean. Under 10% is smooth, over 25% is rough. A long tail to the right is stutter.", "analysis-frame-histogram.png", pt, "spread");
                // fps second by second: the frames shown in each whole second of the run (PerSecond.Whole), so a second with no
                // frame at all is a 0 in its place, not left out. Only with a timeline (no time column: no seconds).
                var perSec = pm.HasTimes ? PerSecond.Whole(times) : new int[0];
                if (perSec.Length > 3)
                {
                    var slowest = new double?[perSec.Length]; for (int i = 0; i < pm.Count; i++) { int sec = (int)Math.Floor(times[i]); if (ft[i] > 0 && sec < perSec.Length) slowest[sec] = Math.Max(slowest[sec] ?? 0, ft[i]); }
                    var xs = Enumerable.Range(0, perSec.Length).Select(k => (double)k).ToArray();
                    LineChart(F("analysis-fps-by-second.png"), "fps each second", xs, new List<Tuple<string, double?[]>> { Tuple.Create("Frames shown", perSec.Select(n => (double?)n).ToArray()), Tuple.Create("Slowest frame, as fps", slowest.Select(v => v == null ? (double?)null : 1000 / v.Value).ToArray()) }, "fps");
                    add("fps second by second", PerSecond.Words(perSec), "analysis-fps-by-second.png", null, "fps_by_second");
                }
                // Where each frame's time went (PresentMon's own split), averages.
                var split = new List<Tuple<string, double>>();
                foreach (var c in new[] { Tuple.Create("MsCPUBusy", "CPU busy"), Tuple.Create("MsCPUWait", "CPU waiting"), Tuple.Create("MsGPUBusy", "Card busy"), Tuple.Create("MsGPUWait", "Card waiting for the CPU"), Tuple.Create("MsInPresentAPI", "In the present call"), Tuple.Create("MsUntilDisplayed", "Present to screen"), Tuple.Create("MsGPULatency", "Frame start to card start"), Tuple.Create("MsAnimationError", "Animation error") })
                    if (pm.Has(c.Item1)) { var v = Enumerable.Range(0, pm.Count).Select(i => pm.N(i, c.Item1)).Where(x => x != null).Select(x => Math.Abs(x.Value)).ToArray(); if (v.Length > 0) split.Add(Tuple.Create(c.Item2, v.Average())); }
                if (split.Count > 0)
                {
                    BarChart(F("analysis-frame-split.png"), "Average frame split (ms)", split, "ms");
                    add($"Where the frame's time goes ({sys.Timer})", "CPU busy near the whole frame time: the CPU limits the fps. Card busy near it: the card does. CPU waiting is the CPU side held up by the card or a lock. Animation error is how uneven motion looks.", "analysis-frame-split.png", new[] { "| | Average (ms) |", "|---|---|" }.Concat(split.Select(t => $"| {t.Item1} | {t.Item2:0.00} |")).ToList(), "split");
                }
                // How frames reach the screen, in plain words (from PresentMon's own columns).
                {
                    Func<string, string> most = c => pm.Has(c) ? Enumerable.Range(0, pm.Count).Select(i => pm.S(i, c) ?? "").GroupBy(v => v).OrderByDescending(gp => gp.Count()).First().Key : null;
                    string mode = most("PresentMode"), tear = most("AllowsTearing"), sync = most("SyncInterval");
                    var shown = new List<string> { "| | |", "|---|---|" }; bool fast = mode != null && (mode.Contains("Independent Flip") || mode.Contains("Hardware Composed") || mode.Contains("Legacy Flip")); var ftypes = pm.Has("FrameType") ? FrameGen.Classify(Enumerable.Range(0, pm.Count).Select(i => pm.S(i, "FrameType"))) : null; var genWhy = FrameGen.Find(pm); bool gen = genWhy != null;   // (FrameGen: the same reading as the frame-generation check)
                    bool x11 = mode != null && mode.StartsWith("X11: "), flip = mode == "X11: Flip";
                    if (sys.Name == "Linux") shown.Add($"| Path to the screen | {(flip ? "Passed on by the X server without a copy; whether the desktop then draws it again is not told" : x11 ? "Copied by the X server (slower)" : "Not told under Wayland")} |");
                    else if (mode != null) shown.Add($"| Path to the screen | {(fast ? "Direct (fast)" : "Through Windows' compositor (slower)")} |");
                    if (sync != null) shown.Add($"| V-sync | {(sync == "0" ? "Off" : "On, every " + sync + " refresh" + (sync == "1" ? "" : "es"))} |");
                    if (tear != null) shown.Add($"| Tearing allowed | {(tear == "1" ? "Yes" : "No")} |");
                    if (ftypes != null || gen) shown.Add($"| Generated frames counted | {(gen ? "Yes: " + genWhy : ftypes.Unknown > 0 ? $"No ({ftypes.Unknown} frames of a type PresentMon did not know)" : "No")} |");
                    if (shown.Count > 2) add("How the frames were shown", (sys.Name == "Linux" ? (flip ? "The X server passes the frames on without a copy, its fastest way." : x11 ? "The X server copies every frame, which costs a little. Fullscreen at the desktop's resolution usually avoids it." : "Wayland does not tell which way the frames take.") : fast ? "Frames go straight to the screen, the fastest way." : ("Frames pass through " + sys.Its + " compositor, which costs a little. Fullscreen or borderless at the desktop's resolution usually avoids it.")) + (gen ? " Generated frames are being counted, so the fps is not like for like." : ""), null, shown, "shown");
                }
                var telRows = U.Csv(F("pc-activity.csv")); double t0 = times.Length > 0 ? times[0] : 0;
                // Frame anatomy: one usual frame laid out as its fparts, in the order they happen (medians, so one odd frame
                // does not show). The same columns for every build, so two builds can be laid side by side.
                {
                    // (under X11 on Linux: until the desktop took the frame; null: nobody tells when frames are shown)
                    string toScreen = pm.Has("MsUntilDisplayed") ? "MsUntilDisplayed" : pm.Has("MsUntilTaken") ? "MsUntilTaken" : null, taken = toScreen == "MsUntilTaken" ? "the desktop taking it for the screen" : null;
                    Func<string, double> mdc = c => c == null ? 0 :  pm.Has(c) ? Med(Enumerable.Range(0, pm.Count).Select(i => pm.N(i, c)).Where(x => x != null).Select(x => x.Value)) : 0;
                    double cb = mdc("MsCPUBusy"), cw = mdc("MsCPUWait"), gl = mdc("MsGPULatency"), gb = mdc("MsGPUBusy"), gw = mdc("MsGPUWait"), ud = mdc(toScreen), pa = mdc("MsInPresentAPI"), dc = mdc("MsBetweenDisplayChange");
                    if (cb > 0 && gb > 0)
                    {
                        var fparts = new List<Tuple<string, double>> { Tuple.Create("CPU: the game and the build prepare the frame", cb), Tuple.Create("CPU: waiting in the present call", cw), Tuple.Create("Card: waits for its work to arrive", gl), Tuple.Create("Card: draws the frame", gb), Tuple.Create("Card: idle inside the frame", gw) }; if (toScreen != null) fparts.Add(Tuple.Create("Finished frame: from present to " + (taken ?? "the screen"), ud));
                        // (the build's own split of the frame, where its log gives one: every repeated ms number, by its own name)
                        var fown = logTimes.Where(k => k.Key.Contains(": ") && !Regex.IsMatch(k.Key, @"(?i)shortest|longest|median|percentile|: th$|change from")).OrderByDescending(k => k.Value).Take(12).Select(k => Tuple.Create(k.Key, k.Value)).ToList();
                        var ta = new List<string> { "| Part of a usual frame | ms | Share of the frame |", "|---|---|---|" }; ta.AddRange(fparts.Select(p => $"| {p.Item1} | {p.Item2:0.00} | {100 * p.Item2 / med:0}% |"));
                        if (fown.Count > 0) { ta.Add("| | | |"); ta.Add("| **The build's own count of its steps (from its log)** | | |"); ta.AddRange(fown.Select(p => $"| {p.Item1} | {p.Item2:0.00} | {100 * p.Item2 / med:0}% |")); }
                        BarChart(F("analysis-frame-anatomy.png"), "One usual frame, part by part (ms)", fparts, "ms");
                        add("Frame anatomy: one usual frame", $"A usual frame takes {med:0.0} ms. The CPU side works {cb:0.0} ms on it and the card {gb:0.0} ms; the two overlap, and the longer one sets the fps." + (toScreen == null ? "" : toScreen == "MsUntilTaken" ? $" The desktop takes the finished frame {ud:0.0} ms after it is handed over." : $" The finished frame then takes {ud:0.0} ms to reach the screen.") + (fown.Count > 0 ? " Below the line: the steps the build itself counts in its log." : " This build's log does not split the frame into its own steps."), "analysis-frame-anatomy.png", ta, "anatomy");
                        json["frame_anatomy"] = fparts.Concat(fown).Select(p => (object)new Dictionary<string, object> { ["part"] = p.Item1, ["ms"] = Math.Round(p.Item2, 2) }).ToArray();
                        // Frame delivery: from "drawn" to "on the screen". Late and discarded frames cost smoothness at a good fps.
                        if (toScreen != null && pm.Has("MsBetweenDisplayChange"))
                        {
                            var dcv = Enumerable.Range(0, pm.Count).Select(i => pm.N(i, "MsBetweenDisplayChange")).Where(x => x != null && x > 0).Select(x => x.Value).ToArray(); var udv = Enumerable.Range(0, pm.Count).Select(i => pm.N(i, toScreen)).Where(x => x != null).Select(x => x.Value).OrderBy(x => x).ToArray();
                            int never = pm.Count - udv.Length - Enumerable.Range(0, pm.Count).Count(i => pm.S(i, toScreen) == ""), late = dcv.Count(v => v > 1.5 * dc), early = dcv.Count(v => v < 0.5 * dc);
                            if (udv.Length > 10)
                            {
                                double ud99 = udv[(int)(udv.Length * 0.99)];
                                var td = new List<string> { "| | |", "|---|---|", $"| Frames drawn | {pm.Count} |", $"| Never reached the screen | {never} ({100.0 * never / pm.Count:0.0}%) |", $"| Shown late (a gap over 1.5 times the usual on screen) | {late} ({100.0 * late / Math.Max(1, dcv.Length):0.0}%) |", $"| Shown early (two frames close together) | {early} ({100.0 * early / Math.Max(1, dcv.Length):0.0}%) |", $"| In the present call | {pa:0.00} ms |", $"| Present to {taken ?? "screen"}, usual | {ud:0.0} ms |", $"| Present to {taken ?? "screen"}, slowest 1% | {ud99:0.0} ms |", $"| Between two frames on screen, usual | {dc:0.00} ms |" };
                                string verdict = Frames.Covered(fr) ? "Most frames never reached the screen: the window was covered, so this says nothing about smoothness." : late + early > 0.05 * dcv.Length ? $"{100.0 * (late + early) / dcv.Length:0}% of the frames came to the screen off the beat: the fps looks better than the motion does." : "Frames reach the screen on a steady beat." + (never > 0.5 * pm.Count ? " Most are never shown: the game makes more than the screen can show." : "");
                                add("Frame delivery: from drawn to on screen", verdict + $" A finished frame waits {ud:0.0} ms before " + (toScreen == "MsUntilTaken" ? "the desktop takes it" : "it is shown") + (ud > 1.5 * med && never <= 0.5 * pm.Count ? ", more than a whole frame: frames queue up, which adds delay to the controls." : "."), null, td, "delivery");
                                json["frame_delivery"] = new Dictionary<string, object> { ["never_shown"] = never, ["shown_late"] = late, ["shown_early"] = early, ["off_beat_pct"] = Math.Round(100.0 * (late + early) / Math.Max(1, dcv.Length), 1), ["present_to_screen_ms"] = Math.Round(ud, 1), ["present_to_screen_1pct_ms"] = Math.Round(ud99, 1), ["on_screen_interval_ms"] = Math.Round(dc, 2) };
                            }
                        }
                        // Why the card went hungry: the frames in which the card worked under three quarters of the frame, and
                        // what the CPU side did in them. A card with spare power and a falling fps is a CPU-side problem.
                        if (pm.Has("MsGPUBusy") && pm.Has("MsCPUBusy"))
                        {
                            int hungry = 0, cpuFull = 0, bothIdle = 0; var secs = new Dictionary<int, int>();
                            for (int i = 0; i < ft.Length; i++)
                            {
                                var g = pm.N(i, "MsGPUBusy"); var c = pm.N(i, "MsCPUBusy"); if (ft[i] <= 0 || g == null || c == null || g >= 0.75 * ft[i]) continue;
                                hungry++; if (c >= 0.85 * ft[i]) cpuFull++; else bothIdle++; int sec = (int)Math.Floor(times[i] - t0) + 1; secs[sec] = (secs.TryGetValue(sec, out var sv) ? sv : 0) + 1;
                            }
                            double hp = 100.0 * hungry / Math.Max(1, ft.Length); string busyThread = null;
                            try
                            {   // (the game's thread that was busiest in the seconds with the most such frames)
                                var th = U.Csv(F("game-threads-by-second.csv")); var top = secs.OrderByDescending(k => k.Value).Take(5).Select(k => k.Key).ToList();
                                if (th.Count > 0 && top.Count > 0) { var best = th[0].Keys.Where(k => k != "second").Select(k => new { k, v = th.Where(r => top.Contains((int)U.D(r.Get("second")))).Select(r => U.D(r.Get(k))).DefaultIfEmpty(0).Average() }).OrderByDescending(x => x.v).First(); if (best.v > 0) busyThread = $"{best.k} (running {best.v:0}% of those seconds)"; }
                            } catch { }
                            if (hungry > 0)
                                add("Why the card went hungry", hp < 5 ? $"The card had work for nearly every frame: only {hp:0.0}% of the frames left it idle for a quarter of the frame or more." :
                                    $"In {hp:0}% of the frames the card worked less than three quarters of the frame. " + (cpuFull >= bothIdle ? $"In {100.0 * cpuFull / hungry:0}% of those the CPU side was busy the whole frame: the card was waiting for the CPU, so a faster card would not help there." : $"In {100.0 * bothIdle / hungry:0}% of those the CPU side was not busy either: both waited, which is a frame cap, v-sync, or one thread waiting on a lock or on the disk.") + (busyThread != null ? $" The game's busiest thread in the worst of those seconds: {busyThread}." : ""),
                                    null, new List<string> { "| | |", "|---|---|", $"| Frames with the card under three quarters busy | {hungry} ({hp:0.0}%) |", $"| of those, CPU side busy the whole frame | {cpuFull} |", $"| of those, CPU side waiting too | {bothIdle} |" }, "hungry");
                            json["card_hungry"] = new Dictionary<string, object> { ["frames_pct"] = Math.Round(hp, 1), ["cpu_busy_all_frame"] = cpuFull, ["cpu_waiting_too"] = bothIdle, ["busiest_thread"] = busyThread };
                        }
                    }
                }
                // Stutter rhythm: stutters that come on a beat point at a timer or a regular job in the code, which is far easier
                // to find than a random one.
                {
                    var at = new List<double>(); var atFrame = new List<double>();
                    for (int i = 0; i < ft.Length; i++) if (ft[i] > 2 * med && (at.Count == 0 || times[i] - t0 - at[at.Count - 1] > 0.2)) { at.Add(times[i] - t0); atFrame.Add(i); }
                    double beat = Rhythm(at), beatF = Rhythm(atFrame);
                    if (beat > 0)
                    {
                        add("Stutter rhythm", $"The stutters come on a beat: one about every {beat:0.00} s" + (beatF > 0 ? $" (every {beatF:0} frames)" : "") + $", {at.Count} in all. A steady beat means a timer or a regular job in the game or the build (a flush, a cleanup, a save, a stream step), not chance: look for something that runs every {beat:0.0} s.", null, null, "rhythm");
                        json["stutter_rhythm"] = new Dictionary<string, object> { ["every_s"] = Math.Round(beat, 2), ["every_frames"] = Math.Round(beatF), ["stutters"] = at.Count };
                    }
                    else if (at.Count >= 5) json["stutter_rhythm"] = new Dictionary<string, object> { ["every_s"] = 0, ["stutters"] = at.Count, ["note"] = "no steady beat" };
                }
                // Upload traffic, second by second: what the game read from disk and how its memory on the card grew, against
                // the seconds that stuttered. Bursts that line up with stutters are streaming stutters.
                if (telRows.Count > 5)
                {
                    var rd = Col(telRows, "game_disk_read_mb_s").Select(v => v ?? 0).ToArray(); var grow = Grown(Col(telRows, "game_vram_mb"));
                    var stSec = new HashSet<int>(); for (int i = 0; i < ft.Length; i++) if (ft[i] > 2 * med) stSec.Add(Math.Max(0, Math.Min(telRows.Count - 1, (int)Math.Round(times[i] - t0) - 1)));
                    double rmed = Med(rd); Func<int, bool> burst = i => (rd[i] > 2 * rmed && rd[i] >= 20) || grow[i] >= 50; var bursts = Enumerable.Range(0, rd.Length).Where(burst).ToList(); int both = bursts.Count(stSec.Contains);
                    add("Upload traffic: data loaded while timed", $"The game read {rd.Average():0.0} MB a second from disk on average ({rd.Max():0} MB in its heaviest second) and its memory on the card grew by {grow.Sum():0} MB in all. " + (bursts.Count == 0 ? "No bursts: nothing large was loaded while it was timed." : $"{bursts.Count} seconds had a burst (a read over twice the usual, or 50 MB more on the card)" + (stSec.Count > 0 ? $"; {both} of the {stSec.Count} seconds that stuttered were burst seconds" + (both >= 0.5 * stSec.Count ? ": the stutters are streaming stutters." : ": most stutters have another cause.") : "; none of them stuttered: the build streams without hitching.")), null, null, "upload");
                    json["upload_traffic"] = new Dictionary<string, object> { ["disk_read_mb_s"] = Math.Round(rd.Average(), 1), ["disk_read_peak_mb_s"] = Math.Round(rd.Max()), ["card_memory_growth_mb"] = Math.Round(grow.Sum()), ["burst_seconds"] = bursts.Count, ["stutter_seconds"] = stSec.Count, ["stutter_seconds_in_bursts"] = both };
                }

                // Frame time by camera direction: while the camera turns at a steady rate, the frame time repeats once a turn.
                // The turn's length is found from the run itself (the lag at which the frame-time curve matches itself best).
                {
                    double span = times[times.Length - 1] - t0; int nb = (int)(span / 0.5);
                    if (nb >= 40)
                    {
                        var sum = new double[nb]; var cnt = new int[nb];
                        for (int i = 0; i < ft.Length; i++) { int b = (int)((times[i] - t0) / 0.5); if (b < nb && ft[i] > 0 && ft[i] < 4 * med) { sum[b] += ft[i]; cnt[b]++; } }
                        var curve = Enumerable.Range(0, nb).Select(b => cnt[b] > 0 ? sum[b] / cnt[b] : med).ToArray(); double cmean = curve.Average(), var0 = curve.Sum(v => (v - cmean) * (v - cmean));
                        int best = 0; double bestR = 0;
                        for (int lag = 16; lag <= nb * 6 / 10; lag++) /* a turn of 8 s or more; the run must hold one and two thirds of it */ { double r = 0; for (int b = 0; b + lag < nb; b++) r += (curve[b] - cmean) * (curve[b + lag] - cmean); r = var0 > 0 ? r / var0 * nb / (nb - lag) : 0; if (r > bestR) { bestR = r; best = lag; } }
                        if (best > 0 && bestR >= 0.5)
                        {
                            var part = new double[8]; var pn = new int[8];
                            for (int b = 0; b < nb; b++) { int k = (int)(8.0 * (b % best) / best); part[k] += curve[b]; pn[k]++; }
                            var avg = Enumerable.Range(0, 8).Select(k => pn[k] > 0 ? part[k] / pn[k] : cmean).ToArray(); int hi = Array.IndexOf(avg, avg.Max()), lo = Array.IndexOf(avg, avg.Min());
                            var tb8 = new List<string> { "| Part of the turn | Frame (ms) | fps |", "|---|---|---|" }; for (int k = 0; k < 8; k++) tb8.Add($"| {k + 1} of 8 (from {k * best * 0.5 / 8:0.0} s into each turn) | {avg[k]:0.0} | {1000 / avg[k]:0.0} |");
                            add("Frame time by camera direction", $"The camera makes one full turn every {best * 0.5:0.0} s, and the frame time follows it. The heaviest view takes {avg[hi]:0.0} ms ({1000 / avg[hi]:0.0} fps), the lightest {avg[lo]:0.0} ms ({1000 / avg[lo]:0.0} fps): {100 * (avg[hi] - avg[lo]) / avg[lo]:0}% apart. What is in the heaviest view is what costs the most. The screenshots show which way the camera faced at their second.", null, tb8, "by_direction");
                            json["by_direction"] = new Dictionary<string, object> { ["turn_s"] = best * 0.5, ["heaviest_ms"] = Math.Round(avg[hi], 1), ["lightest_ms"] = Math.Round(avg[lo], 1), ["heaviest_from_s_into_turn"] = Math.Round(hi * best * 0.5 / 8, 1) };
                        // Repeat-spot check: with two full turns timed, every view is seen twice. A steady game gives the same fps both times.
                        if (nb >= 2 * best)
                        {
                            double lap1 = curve.Take(best).Average(), lap2 = curve.Skip(best).Take(best).Average(), dpc = 100 * (lap2 - lap1) / lap1;
                            add("The same views twice", $"The camera passed every view twice. First pass {1000 / lap1:0.0} fps, second pass {1000 / lap2:0.0} fps: " + (Math.Abs(dpc) < 3 ? $"{Math.Abs(dpc):0.0}% apart. Steady: the run repeats itself, so small differences between builds can be trusted." : $"{Math.Abs(dpc):0.0}% {(dpc > 0 ? "slower" : "faster")} the second time. Not steady: something changed while it was timed (still loading or compiling, heat, or another program). A difference between builds smaller than that means nothing from this run."), null, null, "repeat");
                            json["same_views_twice"] = new Dictionary<string, object> { ["first_pass_fps"] = Math.Round(1000 / lap1, 1), ["second_pass_fps"] = Math.Round(1000 / lap2, 1), ["second_pass_slower_pct"] = Math.Round(dpc, 1), ["steady"] = Math.Abs(dpc) < 3 };
                        }
                        }
                    }
                }
                // Frame pacing: how evenly the frames arrive. Two runs with the same fps can feel different.
                {
                    var steps = Enumerable.Range(1, ft.Length - 1).Where(i => ft[i] > 0 && ft[i - 1] > 0).Select(i => Math.Abs(ft[i] - ft[i - 1])).OrderBy(v => v).ToArray();
                    if (steps.Length > 20)
                    {
                        double step = steps[steps.Length / 2], even = 100.0 * ok.Count(v => Math.Abs(v - med) <= 0.1 * med) / ok.Length, uneven = 100 * step / med;
                        add("Frame pacing", $"{even:0}% of the frames arrive within 10% of the usual frame time ({med:0.0} ms). From one frame to the next the time changes by {step:0.0} ms ({uneven:0}% of a frame). " + (uneven < 5 && even >= 90 ? "Even: it looks as smooth as its fps." : uneven < 15 && even >= 70 ? "A little uneven." : "Uneven: it looks rougher than its fps says."), null, null, "pacing");
                        json["pacing"] = new Dictionary<string, object> { ["frames_within_10pct"] = Math.Round(even, 1), ["frame_to_frame_change_ms"] = Math.Round(step, 2) };
                    }
                }
                // Shaders compiled while timed: the seconds in which the game wrote to disk (a warmed-up game writes nothing).
                if (telRows.Count > 5)
                {
                    var secs = Enumerable.Range(0, telRows.Count).Where(i => GameWatch.Making(U.D(telRows[i].Get("game_disk_write_mb_s")), Shader(telRows[i]))).ToList();
                    int hit = secs.Count(sx => Enumerable.Range(0, pm.Count).Any(i => ft[i] > 2 * med && (int)Math.Round(times[i] - t0) - 1 == sx));
                    bool always = secs.Count >= 0.8 * telRows.Count;
                    add("Shaders compiled while timed", secs.Count == 0 ? "None: the game wrote nothing to disk while timed. It was warmed up." : always ? $"The game wrote to disk in {secs.Count} of {telRows.Count} seconds, evenly: more likely a log it always writes than shaders." : $"The game wrote to disk in {secs.Count} of {telRows.Count} seconds (at second {string.Join(", ", secs.Take(20).Select(sx => sx + 1))}{(secs.Count > 20 ? ", ..." : "")}); {hit} of those seconds had a stutter. Shaders this build still compiles after its warm-up are not being kept: warm it longer, or its cache is not saved.", null, null, "shader_tracker");
                    json["compiled_while_timed"] = new Dictionary<string, object> { ["seconds"] = secs.Count, ["of_seconds"] = telRows.Count, ["seconds_with_a_stutter"] = hit, ["looks_like_a_log"] = always };
                }
                // The worst frames, with what the PC was doing that second.
                var worst = Enumerable.Range(0, pm.Count).Where(i => ft[i] > 2 * med).OrderByDescending(i => ft[i]).Take(12).OrderBy(i => times[i]).ToList();
                if (worst.Count > 0)
                {
                    var wt = new List<string> { "| At second | Frame (ms) | Likely cause | CPU busy (ms) | Card busy (ms) | Free RAM (MB) | Hard page faults /s | Disk read (MB/s) | Busiest thread (%) |", "|---|---|---|---|---|---|---|---|---|" };
                    // What each second of the run usually looks like: a stutter's second is judged against it.
                    Func<string, double> usual = c => { var v = telRows.Select(x => U.D(x.Get(c))).OrderBy(x => x).ToList(); return v.Count > 0 ? v[v.Count / 2] : 0; };
                    double uRead = usual("game_disk_read_mb_s"), uPage = usual("pages_read_from_disk_per_s"); var causes = new List<string>();
                    foreach (var i in worst) { int sec = (int)Math.Round(times[i] - t0); var tr = telRows.Count > 0 ? telRows[Math.Max(0, Math.Min(telRows.Count - 1, sec - 1))] : null; var before = tr != null && sec >= 2 && telRows.Count >= sec - 1 ? telRows[Math.Max(0, sec - 2)] : null; var cause = Frames.StutterCause(pm.N(i, "MsCPUBusy"), pm.N(i, "MsGPUBusy"), tr == null ? -1 : U.D(tr.Get("game_disk_write_mb_s")), tr == null ? -1 : U.D(tr.Get("game_disk_read_mb_s")), uRead, tr == null ? -1 : U.D(tr.Get("pages_read_from_disk_per_s")), uPage, tr == null || before == null ? 0 : U.D(tr.Get("game_shared_gpu_mb")) - U.D(before.Get("game_shared_gpu_mb")), tr == null ? -1 : Shader(tr)); causes.Add(cause); wt.Add($"| {times[i] - t0:0.0} | {ft[i]:0.0} | {cause} | {pm.N(i, "MsCPUBusy"):0.0} | {pm.N(i, "MsGPUBusy"):0.0} | {tr?.Get("ram_free_mb")} | {tr?.Get("hard_page_faults_per_s")} | {tr?.Get("game_disk_read_mb_s")} | {(tr != null && U.D(tr.Get("game_busiest_thread_pct")) > 0 ? tr.Get("game_busiest_thread_pct") : "")} |"); }
                    add("The worst frames (stutters)", $"{Enumerable.Range(0, pm.Count).Count(i => ft[i] > 2 * med)} stutters (over twice the median, {med:0.0} ms). The longest, with the PC's state that second. Likely causes of these: {string.Join(", ", causes.GroupBy(c => c).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()})"))}." + (worst.Count > 0 && times[worst[0]] - t0 < 0.3 ? " The one at the very start is the first frame after timing began and may be a measuring artifact." : ""), null, wt, "stutters");
                        // Stutter to cause: every stutter of the run (not only the longest) is given its cause, and the time lost to
                    // each cause is added up: the cause at the top is the one fix to aim at.
                    {
                        var lost = new Dictionary<string, double>(); var cnt = new Dictionary<string, int>();
                        for (int i = 0; i < ft.Length; i++)
                        {
                            if (ft[i] <= 2 * med) continue; int sec = (int)Math.Round(times[i] - t0);
                            var tr = telRows.Count > 0 ? telRows[Math.Max(0, Math.Min(telRows.Count - 1, sec - 1))] : null; var before = tr != null && sec >= 2 && telRows.Count >= sec - 1 ? telRows[Math.Max(0, sec - 2)] : null;
                            var cause = Frames.StutterCause(pm.N(i, "MsCPUBusy"), pm.N(i, "MsGPUBusy"), tr == null ? -1 : U.D(tr.Get("game_disk_write_mb_s")), tr == null ? -1 : U.D(tr.Get("game_disk_read_mb_s")), uRead, tr == null ? -1 : U.D(tr.Get("pages_read_from_disk_per_s")), uPage, tr == null || before == null ? 0 : U.D(tr.Get("game_shared_gpu_mb")) - U.D(before.Get("game_shared_gpu_mb")), tr == null ? -1 : Shader(tr));
                            lost[cause] = (lost.TryGetValue(cause, out var lv) ? lv : 0) + ft[i] - med; cnt[cause] = (cnt.TryGetValue(cause, out var cv) ? cv : 0) + 1;
                        }
                        double all = lost.Values.Sum();
                        if (all > 0)
                        {
                            var rank = lost.OrderByDescending(k => k.Value).ToList(); var rt = new List<string> { "| Cause | Share of the stutter time | Stutters | Time lost (ms) |", "|---|---|---|---|" };
                            foreach (var k in rank) rt.Add($"| {k.Key} | {100 * k.Value / all:0}% | {cnt[k.Key]} | {k.Value:0} |");
                            add("What the stutter time was spent on", $"{100 * rank[0].Value / all:0}% of the stutter time is {StutterWords(rank[0].Key)}. In all the stutters cost {all:0} ms beyond the usual frame time ({100 * all / ft.Where(v => v > 0).Sum():0.0}% of the timed seconds).", null, rt, "stutter_causes");
                            json["stutter_causes"] = rank.Select(k => (object)new Dictionary<string, object> { ["cause"] = k.Key, ["share_pct"] = Math.Round(100 * k.Value / all), ["stutters"] = cnt[k.Key], ["lost_ms"] = Math.Round(k.Value) }).ToArray();
                        }
                    }
                    // Hitch autopsy: the half second round each of the three longest frames, frame by frame.
                        var at = new List<string>();
                        foreach (var w in worst.OrderByDescending(i => ft[i]).Take(3).OrderBy(i => times[i]))
                        {
                            at.Add($"**At {times[w] - t0:0.0} s: a {ft[w]:0.0} ms frame ({causes[worst.IndexOf(w)]})**"); at.Add(""); at.Add("| ms from the hitch | Frame (ms) | CPU busy | CPU waiting | Card busy | Card waiting | In Present |"); at.Add("|---|---|---|---|---|---|---|");
                            for (int i = 0; i < pm.Count; i++) if (Math.Abs(times[i] - times[w]) <= 0.25) at.Add($"| {1000 * (times[i] - times[w]):+0;-0;0} | {(i == w ? "**" + ft[i].ToString("0.0") + "**" : ft[i].ToString("0.0"))} | {pm.N(i, "MsCPUBusy"):0.0} | {pm.N(i, "MsCPUWait"):0.0} | {pm.N(i, "MsGPUBusy"):0.0} | {pm.N(i, "MsGPUWait"):0.0} | {pm.N(i, "MsInPresentAPI"):0.0} |");
                            at.Add("");
                        }
                        add("Hitch autopsy", ("The half second round each of the three longest frames. CPU busy long with the card waiting: the game or its shader compiler held the frame. Card busy long: the card did. Long in Present or CPU waiting: the frame was held up handing over to the card or " + sys.Name + "."), null, at, "autopsy");
                }
            }
            json["reached"] = Json.S(run, "reached"); json["result"] = result;

            // Memory through the whole run.
            var mem = U.Csv(F("memory.csv"));
            if (mem.Count > 1)
            {
                var xs = mem.Select(r => U.D(r.Get("time_s"))).ToArray(); Func<string, double?[]> gb = c => Col(mem, c).Select(v => v / 1024).ToArray();
                LineChart(F("analysis-memory.png"), "Memory through the run (GB)", xs,
                    new List<Tuple<string, double?[]>> { Tuple.Create("Game, committed", gb("game_committed_mb")), Tuple.Create("Game, in RAM", gb("game_in_ram_mb")), Tuple.Create(sys.Name + ", committed", gb("windows_committed_mb")), Tuple.Create(sys.Its + " commit limit", gb("windows_commit_limit_mb")), Tuple.Create("Free RAM", gb("ram_free_mb")) }, "GB");
                double? stall = Col(mem, "memory_stall_pct").Max();   // (Linux only: how much of 10 s programs waited for memory)
                double gPeak = Col(mem, "game_committed_mb").Max() ?? 0, sPeak = Col(mem, "windows_committed_mb").Max() ?? 0, lim = Col(mem, "windows_commit_limit_mb").Max() ?? 0, freeMin = Col(mem, "ram_free_mb").Min() ?? 0;
                // Growth is judged over the last third of the run only (loading always grows), and only when that is half a minute or more.
                var dk = Regex.Match(Json.S(run, "loading") ?? "", @"on the deck at (\d+) s"); double fromS = dk.Success ? U.D(dk.Groups[1].Value) + 10 : double.MaxValue;
                int gi = Array.FindIndex(xs, x => x >= fromS); if (gi < 0) gi = mem.Count - 1; double g0 = U.D(mem[gi].Get("game_committed_mb")), g1 = U.D(mem[mem.Count - 1].Get("game_committed_mb")); double span = xs[xs.Length - 1] - xs[gi]; double mins = Math.Max(0.1, span / 60); if (span < 60) g1 = g0;
                var txt = $"Game {gPeak / 1024:0.0} GB · {sys.Name} {sPeak / 1024:0.0} of {lim / 1024:0.0} GB ({(lim > 0 ? 100 * sPeak / lim : 0):0}% of its limit) · free RAM down to {(freeMin < 1024 ? freeMin.ToString("0") + " MB" : (freeMin / 1024).ToString("0.0") + " GB")}."
                    + (lim > 0 && sPeak / lim >= 0.9 ? (" Nearly out of memory: a bigger " + sys.PageFile + " gives more room.") : "") + (freeMin < 1024 ? (" Under 1 GB of RAM free: " + sys.Name + " was paging, which makes frames uneven.") : "")
                    + (stall >= 10 ? $" Programs waited for memory up to {stall:0}% of the time: {sys.Name} was short of RAM, which makes frames uneven." : "");
                add("Memory", txt, "analysis-memory.png", new List<string> { "| | |", "|---|---|", $"| Game committed, highest | {gPeak / 1024:0.00} GB |", $"| Game memory growth once in the game | {(span < 60 ? "needs a minute in the game to tell" : ((g1 - g0) / 1024 / mins).ToString("0.00", U.Inv) + " GB a minute")} |", $"| {sys.Name} committed, highest | {sPeak / 1024:0.00} GB |", $"| {sys.Its} commit limit | {lim / 1024:0.00} GB |", $"| Free RAM, lowest | {(freeMin < 1024 ? freeMin.ToString("0") + " MB" : (freeMin / 1024).ToString("0.00") + " GB")} |" }.Concat(stall == null ? new string[0] : new[] { $"| Time programs waited for memory, highest (of 10 s) | {stall:0.#}% |" }).ToList(), "memory");
                json["memory"] = new Dictionary<string, object> { ["memory_stall_peak_pct"] = stall, ["game_committed_peak_mb"] = gPeak, ["windows_committed_peak_mb"] = sPeak, ["windows_commit_limit_mb"] = lim, ["ram_free_min_mb"] = freeMin, ["game_growth_mb_per_min"] = Math.Round((g1 - g0) / mins) };
            }

            // Memory on the graphics card through the timed seconds (Windows' own counters: any make of card).
            var vtel = U.Csv(F("pc-activity.csv"));
            if (vtel.Count > 5)
            {
                var vr = Col(vtel, "game_vram_mb").Where(v => v != null).Select(v => v.Value).ToArray(); var sh = Col(vtel, "game_shared_gpu_mb").Where(v => v != null).Select(v => v.Value).ToArray();
                if (vr.Length > 5 && vr.Max() > 0)
                {
                    double v0 = vr.Take(3).Average(), v1 = vr.Skip(vr.Length - 3).Average(), s0 = sh.Length > 0 ? sh[0] : 0, sp = sh.Length > 0 ? sh.Max() : 0;
                    add("Memory on the graphics card through the run", $"The game held {v0 / 1024:0.0} GB when the timing began, {vr.Max() / 1024:0.0} GB at most and {v1 / 1024:0.0} GB at the end. Shared with the PC's memory (slow; used when the card's own is full): {s0:0} MB at the start, {sp:0} MB at most."
                        + (v1 - v0 > 300 ? " Still growing: the game was still loading textures while it was timed." : v0 - v1 > 300 ? " It shrank: the game let memory go while it was timed." : " Level: nothing was being loaded.") + (sp - s0 >= 300 ? " The shared part grew: the card's own memory was full, which costs speed." : ""), null, null, "vram");
                    json["video_memory"] = new Dictionary<string, object> { ["start_mb"] = Math.Round(v0), ["peak_mb"] = Math.Round(vr.Max()), ["end_mb"] = Math.Round(v1), ["shared_start_mb"] = Math.Round(s0), ["shared_peak_mb"] = Math.Round(sp) };
                }
            }
            // How the run got to the game: the states the Test Lab saw, second by second (states.csv).
            if (File.Exists(F("states.csv")))
            {
                var stl = File.ReadAllLines(F("states.csv")); var went = GameWatch.Summary(stl);
                if (went != null)
                {
                    var per = new Dictionary<string, double>(); double lastT = 0, wr = 0, wrWorld = 0; bool inWorld = false;
                    foreach (var sline in stl.Skip(1)) { var c = sline.Split(','); if (c.Length < 7 || !U.TryD(c[0], out var t)) continue; double dt = Math.Max(0, t - lastT); lastT = t; per[c[1]] = (per.TryGetValue(c[1], out var s) ? s : 0) + dt; if (c[1].StartsWith("in game")) inWorld = true; if (U.TryD(c[6], out var w)) { wr += w * dt; if (inWorld) wrWorld += w * dt; } }
                    var tbs = new List<string> { "| State | Seconds |", "|---|---|" }; tbs.AddRange(per.OrderByDescending(k => k.Value).Select(k => $"| {k.Key} | {k.Value:0} |"));
                    add("How the run got to the game", "The run, as the Test Lab saw it: " + went + $". {wrWorld:0} of the {wr:0} MB were written after the game was in its world" + (wrWorld >= 20 ? ": shaders were still being compiled in the game, so its cache was not full before this run." : ": its shader cache was ready."), null, tbs, "states");
                    json["how_it_went"] = went; json["states_seconds"] = per.ToDictionary(k => k.Key, k => (object)Math.Round(k.Value)); json["written_mb"] = Math.Round(wr); json["written_in_world_mb"] = Math.Round(wrWorld);
                    // Loading breakdown: the seconds before the game was in its world, by what the game did in them.
                    {
                        double tPrev = 0, tComp = 0, tRead = 0, tWaitL = 0, readMb = 0; bool reached = false;
                        foreach (var sline in stl.Skip(1)) { var c = sline.Split(','); if (c.Length < 8 || !U.TryD(c[0], out var t)) continue; double dt = Math.Max(0, t - tPrev); tPrev = t; if (c[1].StartsWith("in game")) { reached = true; break; } double rdl = U.TryD(c[7], out var rr) ? rr : 0; readMb += rdl * dt; if (c[1].StartsWith("compiling")) tComp += dt; else if (rdl >= 20) tRead += dt; else tWaitL += dt; }
                        double tAll = tComp + tRead + tWaitL;
                        if (reached && tAll > 0)
                        {
                            add("Loading breakdown", $"From start to being in the world took {tAll:0} s: {tComp:0} s compiling or loading shaders ({100 * tComp / tAll:0}%), {tRead:0} s reading files ({100 * tRead / tAll:0}%; {readMb / 1024:0.0} GB read in all) and {tWaitL:0} s of plain waiting such as starting up and menus ({100 * tWaitL / tAll:0}%)." + (tComp > 0.5 * tAll ? " Most of the load is shader work: a full shader cache is what shortens it." : tRead > 0.5 * tAll ? " Most of the load is reading files: the disk and the unpacking set its length." : ""), null, new List<string> { "| | Seconds |", "|---|---|", $"| Compiling or loading shaders | {tComp:0} |", $"| Reading files | {tRead:0} |", $"| Waiting (starting up, menus) | {tWaitL:0} |" }, "loading");
                            json["loading_breakdown"] = new Dictionary<string, object> { ["seconds"] = Math.Round(tAll), ["shaders_s"] = Math.Round(tComp), ["reading_s"] = Math.Round(tRead), ["waiting_s"] = Math.Round(tWaitL), ["read_gb"] = Math.Round(readMb / 1024, 1) };
                        }
                    }
                }
            }
            // Windows' recording as lists (after-threads.txt, written by EtlRead): who the game's threads wait for, who took
            // a core from the game, and the files it read.
            if (File.Exists(F("after-threads.txt")))
            {
                var al = File.ReadAllLines(F("after-threads.txt")).Select(x => x.Split(',')).ToList(); double secsA = al.Where(c => c[0] == "seconds").Select(c => U.D(c[1])).FirstOrDefault(); double fpsA = json.TryGetValue("frames", out var fo) && fo is Dictionary<string, object> fd && fd.TryGetValue("fps_median", out var fm) ? Convert.ToDouble(fm, U.Inv) : 0; double framesA = Math.Max(1, secsA * (fpsA > 0 ? fpsA : 30));
                // (names from the Test Lab's own thread list where the recording has none; only threads that work at least a tenth of the time: an idle worker waiting is not a finding)
                var tn = new Dictionary<string, string>(); try { foreach (var h in (File.ReadLines(F("game-threads-by-second.csv")).FirstOrDefault() ?? "").Split(',')) { var hm = Regex.Match(h.Trim('"'), @"^(.*) \((\d+)\)$"); if (hm.Success) tn[hm.Groups[2].Value] = hm.Groups[1].Value; else { hm = Regex.Match(h.Trim('"'), @"^thread (\d+)$"); } } } catch { }
                Func<string, string> nameT = x => { var xm = Regex.Match(x, @"^thread (\d+)$"); return xm.Success && tn.TryGetValue(xm.Groups[1].Value, out var nn) ? nn + " (" + xm.Groups[1].Value + ")" : x; };
                var busyT = new HashSet<string>(al.Where(c => c[0] == "thread" && c.Length >= 6 && U.D(c[3]) >= 100 * secsA).Select(c => c[1])); double gameRunMs = al.Where(c => c[0] == "thread" && c.Length >= 6).Sum(c => U.D(c[3]));
                var wl = al.Where(c => c[0] == "wait" && c.Length >= 6 && busyT.Contains(c[1])).Select(c => new { T = nameT(c[2]), By = nameT(c[3]), Ms = U.D(c[4]), N = U.D(c[5]) }).Where(w => w.Ms / framesA >= 0.2).Take(15).ToList();
                if (wl.Count > 0 && secsA > 0)
                {
                    var tq = new List<string> { "| The game's thread | waits for | ms a frame | Times a frame |", "|---|---|---|---|" }; foreach (var w in wl) tq.Add($"| {w.T} | {w.By} | {w.Ms / framesA:0.0} | {w.N / framesA:0.0} |");
                    add("Who the game's threads wait for", $"A thread can be slow because it waits, not because it works. Of the game's threads that do real work (running a tenth of the time or more), the longest wait: {wl[0].T} stands still {wl[0].Ms / framesA:0.0} ms of every frame until {wl[0].By} wakes it. Waits on another of the game's threads can often be shortened (work done earlier or side by side); waits on a timer are a pause the code asked for. From {secsA:0.0} s of the recording after the timed seconds, worked out per frame at the run's fps.", null, tq, "thread_waits");
                    json["waits_between_threads"] = wl.Select(w => (object)new Dictionary<string, object> { ["thread"] = w.T, ["waits_for"] = w.By, ["ms_per_frame"] = Math.Round(w.Ms / framesA, 1) }).ToArray();
                }
                // Lost wake-ups: a busy thread woken many times a second by a timer (not by another thread) sleeps or waits with a time limit
                // where a signal would wake it at once; waits of about the same length each time are the time limit running out.
                var tw2 = al.Where(c => c[0] == "timer" && c.Length >= 6 && busyT.Contains(c[1])).Select(c => new { T = nameT(c[2]), N = U.D(c[3]) / Math.Max(0.1, secsA), Ms = U.D(c[4]) / framesA, Med = U.D(c[5]) }).Where(x => x.N >= 20).ToList();
                if (tw2.Count > 0 && secsA > 0)
                {
                    var tt2 = new List<string> { "| The game's thread | Woken by a timer (times a second) | Usual wait (ms) | ms a frame |", "|---|---|---|---|" }; foreach (var x in tw2) tt2.Add($"| {x.T} | {x.N:0} | {x.Med:0.00} | {x.Ms:0.0} |");
                    add("Threads woken by a timer (lost wake-ups)", $"{tw2[0].T} is woken {tw2[0].N:0} times a second by a timer, not by the thread that has its work, after a usual wait of {tw2[0].Med:0.00} ms. A thread that sleeps or waits with a time limit instead of being told its work is ready loses up to that wait each time; when the waits are about the same length, the time limit is what wakes it (a missed signal or a polling loop). Worth a look in the build's code where this thread sleeps or waits with a timeout.", null, tt2, "timer_wakeups");
                    json["timer_wakeups"] = tw2.Select(x => (object)new Dictionary<string, object> { ["thread"] = x.T, ["times_per_s"] = Math.Round(x.N), ["usual_wait_ms"] = Math.Round(x.Med, 2), ["ms_per_frame"] = Math.Round(x.Ms, 1) }).ToArray();
                }
                // Busiest locks: where in the game's own code its working threads called into Windows to wait, and with which call
                // (from the call stacks Windows records with each switch). One place many threads wait at is a lock they queue for.
                var lk = al.Where(c => c[0] == "lock" && c.Length >= 6 && busyT.Contains(c[1])).GroupBy(c => c[2] + "|" + c[3])
                    .Select(g => new { Site = g.First()[2], Api = g.First()[3], Ms = g.Sum(c => U.D(c[4])), N = g.Sum(c => U.D(c[5])), T = g.Select(c => c[1]).Distinct().Count() })
                    .Where(x => x.Ms / framesA >= 0.2).OrderByDescending(x => x.Ms).Take(12).ToList();
                if (lk.Count > 0 && secsA > 0)
                {
                    Func<string, string> kindOf = a => Regex.IsMatch(a, "(?i)WaitOnAddress") ? "a wait on a memory word (a lock or a job queue)" : Regex.IsMatch(a, "(?i)CriticalSection") ? "a critical section (lock)" : Regex.IsMatch(a, "(?i)SRWLock") ? "a reader/writer lock" : Regex.IsMatch(a, "(?i)ConditionVariable") ? "a condition variable"
                        : Regex.IsMatch(a, "(?i)WaitFor(Single|Multiple)Object|NtWaitFor") ? "an event or handle" : Regex.IsMatch(a, "^(pthread_)?cond_|^pthread_cond") ? "a condition variable" : Regex.IsMatch(a, "^pthread_mutex|lll_lock") ? "a lock (mutex)" : Regex.IsMatch(a, "^pthread_rwlock") ? "a reader/writer lock" : Regex.IsMatch(a, "^sem_") ? "a semaphore" : a == "syscall" || a.Contains("futex") ? "a wait on a memory word (a lock or a job queue)" : Regex.IsMatch(a, "^(__)?(p?poll|p?select|epoll_p?wait)") ? "an event or a device" : a == "ioctl" ? "the graphics driver" : Regex.IsMatch(a, "(?i)Sleep|DelayExecution") ? "a sleep" : Regex.IsMatch(a, "(?i)WorkerFactory|CompletionStatus|IoCompletion") ? "a thread pool waiting for work" : a;
                    var lq = new List<string> { "| Place in the program | Waits in | Kind | Threads | ms a frame (all its threads) | Times a frame |", "|---|---|---|---|---|---|" }; foreach (var x in lk) lq.Add($"| {x.Site} | {x.Api} | {kindOf(x.Api)} | {x.T} | {x.Ms / framesA:0.0} | {x.N / framesA:0.0} |");
                    add("Busiest locks", $"Where the game's working threads stand still, by the place in its code that asked {sys.Name} to wait. The longest: {lk[0].Site}, waiting in {lk[0].Api} ({kindOf(lk[0].Api)}), {lk[0].Ms / framesA:0.0} ms of every frame added up over its {lk[0].T} thread(s) (threads wait side by side, so this can be more than a frame). A place several threads wait at is a lock they queue for: shorter work while holding it, or splitting it, frees them. Places are module+offset (the same in every run of this build; another build's places differ).", null, lq, "busiest_locks");
                    json["busiest_locks"] = lk.Select(x => (object)new Dictionary<string, object> { ["place"] = x.Site, ["call"] = x.Api, ["kind"] = kindOf(x.Api), ["threads"] = x.T, ["ms_per_frame"] = Math.Round(x.Ms / framesA, 1) }).ToArray();
                }
                var sl = al.Where(c => c[0] == "stolen" && c.Length >= 4).Select(c => new { P = c[1], N = U.D(c[2]), Ms = U.D(c[3]) }).ToList();
                if (secsA > 0)
                {
                    double lostMs = sl.Sum(x => x.Ms); var real = sl.Where(x => !Regex.IsMatch(x.P, "(?i)^(System$|WinPixEngineHost|wpr|xperf|PresentMon|Leonida Test Lab|ltl-recorder|leonida-test-la|Linux \\(|the graphics card \\(|a device \\()")).ToList(); double lostPct = gameRunMs > 0 ? 100 * lostMs / gameRunMs : 0; var tsn = new List<string> { "| Program that took a core from the game | Times a second | Time the game's threads lost (ms a second) |", "|---|---|---|" }; foreach (var x in sl.Take(10)) tsn.Add($"| {x.P} | {x.N / secsA:0.0} | {x.Ms / secsA:0.0} |");
                    add("Who took the CPU from the game", sl.Count == 0 ? "No other program pushed a thread of the game off its core in the seconds recorded." : $"Other programs pushed the game's threads off their core {sl.Sum(x => x.N) / secsA:0} times a second, costing them {lostMs / secsA:0.0} ms a second in all, {lostPct:0.0}% of the time they ran. {(sys.Name == "Linux" ? "\"Linux (...)\" is the system itself, and \"the graphics card (...)\" its driver answering the card" : "\"System\" is Windows itself (drivers and devices)")}; the recorders (WPR, the Test Lab's) do not run while a test is timed" + (real.Count > 0 ? $". The most costly other program: {real[0].P} ({real[0].Ms / secsA:0.0} ms a second)" + (gameRunMs > 0 && 100 * real[0].Ms / gameRunMs >= 2 ? ": enough to cost frames; close it for a fair test." : ": too little to matter.") : "."), null, sl.Count > 0 ? tsn : null, "cpu_stolen");
                    json["cpu_taken"] = sl.Take(10).Select(x => (object)new Dictionary<string, object> { ["program"] = x.P, ["times_per_s"] = Math.Round(x.N / secsA, 1), ["ms_lost_per_s"] = Math.Round(x.Ms / secsA, 1) }).ToArray();
                }
                // Memory taken while recorded, by the place that asked (Linux; on Windows the same is seen in the recording itself, in WPA).
                var ml = al.Where(c => c[0] == "memory" && c.Length >= 6).Select(c => new { Site = c[1], Taken = U.D(c[2]), Given = U.D(c[3]), Held = U.D(c[4]), N = U.D(c[5]) }).ToList(); var mall = al.FirstOrDefault(c => c[0] == "memory_all" && c.Length >= 3);
                if (ml.Count > 0 && mall != null && secsA > 0)
                {
                    var tml = new List<string> { "| Place in the program | Taken (MB) | Given back (MB) | Still held (MB) | Times |", "|---|---|---|---|---|" }; foreach (var x in ml.Take(15)) tml.Add($"| {x.Site} | {x.Taken:0.0} | {x.Given:0.0} | {x.Held:0.0} | {x.N:0} |");
                    add("Memory the game asked for", $"In the {secsA:0} seconds recorded the game took {ml.Sum(x => x.Taken):0} MB from the system and gave {ml.Sum(x => x.Given):0} MB back; at most {U.D(mall[1]):0} MB of it was held at once. The place that holds most of it: {ml[0].Site}, {ml[0].Held:0} MB. Taking and giving back big blocks again and again costs time each time (the system clears every page), so a place with much of both is worth a look. Memory from before the recording, files and the graphics card's memory are not in it.", null, tml, "memory_asked");
                    json["memory_asked"] = ml.Take(15).Select(x => (object)new Dictionary<string, object> { ["place"] = x.Site, ["taken_mb"] = Math.Round(x.Taken, 1), ["given_back_mb"] = Math.Round(x.Given, 1), ["still_held_mb"] = Math.Round(x.Held, 1), ["times"] = x.N }).ToArray();
                }
                var fl = al.Where(c => c[0] == "file" && c.Length >= 6).Select(c => new { File = c[1], N = U.D(c[2]), Mb = U.D(c[3]), Max = U.D(c[4]), All = U.D(c[5]) }).ToList();
                if (fl.Count > 0 && secsA > 0)
                {
                    var tfl = new List<string> { "| File | Reads | MB | Slowest read (ms) | All its reads (ms) |", "|---|---|---|---|---|" }; foreach (var x in fl.Take(15)) tfl.Add($"| {U.Leaf(x.File)} | {x.N:0} | {x.Mb:0.0} | {x.Max:0.0} | {x.All:0} |");
                    double fmbs = fl.Sum(x => x.Mb) / secsA, slow = fl.Max(x => x.Max); var worstF = fl.OrderByDescending(x => x.Max).First();
                    add("Files the game read", $"The game read {fmbs:0.0} MB a second from {fl.Count} files. The slowest single read took {slow:0.0} ms ({U.Leaf(worstF.File)})" + (slow >= 30 ? ": a read that long is a stutter if a frame waits for it." : ": the disk answers fast, so a streaming stutter in this build is the unpacking or the upload, not the disk.") + " From the recording after the timed seconds; the stutters of the timed part are lined up with reads second by second under Upload traffic.", null, tfl, "files_read");
                    json["files_read"] = new Dictionary<string, object> { ["mb_per_s"] = Math.Round(fmbs, 1), ["slowest_read_ms"] = Math.Round(slow, 1), ["slowest_file"] = U.Leaf(worstF.File), ["files"] = fl.Count };
                }
            }

            // The recording after the timed seconds, as a plain list (after-cpu.txt, from Windows' recorder): which
            // programs used the CPU, and which parts of the game. The slowest parts first.
            if (File.Exists(F("after-cpu.txt")))
            {
                var rowsA = File.ReadAllLines(F("after-cpu.txt")).Select(x => Regex.Match(x, @"^\s*(.+?) \(\s*(\d+)\),\s*(\d+),\s*([\d.]+),\s*""?(.+?)""?\s*$")).Where(m => m.Success).Select(m => new { P = m.Groups[1].Value.Trim(), Pid = m.Groups[2].Value, Pct = U.D(m.Groups[4].Value), M = m.Groups[5].Value.Trim() }).ToList();
                var procs = rowsA.Where(x => x.P != "Idle").GroupBy(x => x.P + " (" + x.Pid + ")").Select(g => new { Name = g.Key, Pct = g.Sum(x => x.Pct), Rows = g.ToList() }).OrderByDescending(g => g.Pct).ToList();
                if (procs.Count > 0)
                {
                    // (a Windows recording is taken with the game as the busiest program; one that names the game's program is asked for it)
                    string runs = sys.Name == "Linux" ? Path.GetFileName(U.Key(U.Lines(Lab.R(Json.S(run, "label") + "-switches.txt")), "EXE") ?? "") : ""; var game = procs.FirstOrDefault(g => runs != "" && g.Name.StartsWith(runs + " (")) ?? procs[0]; string program = game.Name.Substring(0, game.Name.LastIndexOf(" (")); var mods = game.Rows.GroupBy(x => x.M.Split('!')[0]).Select(g => new { M = g.Key, Pct = g.Sum(x => x.Pct) }).OrderByDescending(x => x.Pct).ToList(); var tba = new List<string> { "| Part of the game | Share of the PC's CPU time | Share of the game's |", "|---|---|---|" };
                    foreach (var mrow in mods.Take(10)) tba.Add($"| {ModuleName(mrow.M, program)} | {mrow.Pct:0.0}% | {(game.Pct > 0 ? 100 * mrow.Pct / game.Pct : 0):0}% |");
                    tba.Add("| | |"); tba.Add("| **Other programs at the same time** | | |"); foreach (var o in procs.Skip(1).Where(o => o.Pct >= 0.1).Take(8)) tba.Add($"| {o.Name} | {o.Pct:0.0}% | |");
                    var top = mods.First(); double others = procs.Skip(1).Where(o => !Regex.IsMatch(o.Name, "(?i)^(System|WinPixEngineHost|wpr|xperf|PresentMon|Leonida Test Lab|ltl-recorder|leonida-test-la|Linux \\(|the graphics card \\(|a device \\()")).Sum(o => o.Pct);
                    add("Where the CPU time went (recorded after the timing)", $"Recorded for a few seconds after the timed part, with the game still running. {game.Name} used {game.Pct:0}% of the PC's CPU time; most of it in {ModuleName(top.M, program)} ({(game.Pct > 0 ? 100 * top.Pct / game.Pct : 0):0}% of the game's). Other programs took {others:0.0}%" + (others >= 5 ? ": enough to disturb a result. See the list." : ": not enough to disturb the result.") + " The raw recordings open in " + (sys.Name == "Linux" ? "perf, Hotspot and Firefox' profiler" : "Windows Performance Analyzer") + " (see the run's captures).", null, tba, "after_cpu");
                    json["after_cpu"] = new Dictionary<string, object> { ["game"] = game.Name, ["game_pct_of_pc"] = Math.Round(game.Pct, 1), ["other_programs_pct"] = Math.Round(others, 1), ["parts"] = mods.Take(10).Select(x => (object)new Dictionary<string, object> { ["module"] = x.M, ["pct_of_pc"] = x.Pct }).ToArray(), ["others"] = procs.Skip(1).Where(o => o.Pct >= 0.1).Take(8).Select(o => (object)new Dictionary<string, object> { ["program"] = o.Name, ["pct_of_pc"] = Math.Round(o.Pct, 1) }).ToArray() };
                    // Whose code is it: the game's CPU time by owner, so it is plain where a fix belongs.
                    {
                        Func<string, string> owner = m0 => { string w = ModuleName(m0.Split('!')[0], program); return w.StartsWith("the game's own code") ? "The game's own code (translated)" : w.StartsWith("the build's own program") ? "The build's own code (the translation layer)" : w.StartsWith("the graphics driver") ? "The graphics driver" : w.StartsWith("DirectX") ? "DirectX (Windows' graphics layer)" : w.StartsWith("Vulkan") ? "Vulkan (the graphics layer)" : w.StartsWith("Windows") ? "Windows" : w.StartsWith("Linux") ? "Linux" : w.StartsWith("code made while running") ? "Code made while running" : "Other libraries"; };
                        var byOwner = game.Rows.GroupBy(x => owner(x.M)).Select(g => new { Who = g.Key, Pct = g.Sum(x => x.Pct) }).OrderByDescending(g => g.Pct).ToList();
                        var twc = new List<string> { "| Whose code | Share of the game's CPU time | Where a fix belongs |", "|---|---|---|" };
                        Func<string, string> fix = who => who.StartsWith("The game's") ? "in how the build translates the game's code, or in what it asks the game to do" : who.StartsWith("The build's") ? "in the build (the fork's own code)" : who.StartsWith("The graphics driver") ? "in what the build asks of the driver (fewer, larger calls), or a driver setting" : who.StartsWith("DirectX") ? "in how the build uses DirectX" : who.StartsWith("Vulkan") ? "in how the build uses Vulkan" : who == "Windows" || who == "Linux" ? "in memory use, waiting and thread hand-overs of the build" : "";
                        foreach (var o in byOwner) twc.Add($"| {o.Who} | {(game.Pct > 0 ? 100 * o.Pct / game.Pct : 0):0}% | {fix(o.Who)} |");
                        add("Whose code is it", $"{byOwner[0].Who} takes {(game.Pct > 0 ? 100 * byOwner[0].Pct / game.Pct : 0):0}% of the game's CPU time" + (byOwner.Count > 1 ? $", {byOwner[1].Who.ToLowerInvariant()} {(game.Pct > 0 ? 100 * byOwner[1].Pct / game.Pct : 0):0}%" : "") + ". From the recording after the timed seconds.", null, twc, "whose_code");
                        json["whose_code"] = byOwner.Select(o => (object)new Dictionary<string, object> { ["owner"] = o.Who, ["pct_of_game_cpu"] = Math.Round(game.Pct > 0 ? 100 * o.Pct / game.Pct : 0) }).ToArray();
                        // Slowest code by name: only where the recording could name functions (the build ships its symbol file).
                        var fn = game.Rows.Where(x => x.M.Contains("!") && !Regex.IsMatch(x.M.Split('!')[1], "(?i)^\"?unknown")).OrderByDescending(x => x.Pct).Take(20).ToList();
                        if (fn.Count >= 3)
                        {
                            var tf = new List<string> { "| Function | In | Share of the game's CPU time |", "|---|---|---|" }; foreach (var x in fn) tf.Add($"| {x.M.Split('!')[1].Trim('"').Replace("|", "/")} | {x.M.Split('!')[0]} | {(game.Pct > 0 ? 100 * x.Pct / game.Pct : 0):0.0}% |");
                            add("Slowest code by name", $"The function that takes the most CPU time is {fn[0].M.Split('!')[1].Trim('"')} ({(game.Pct > 0 ? 100 * fn[0].Pct / game.Pct : 0):0.0}% of the game's). The top of this list is the code to speed up or to port from a faster build.", null, tf, "slowest_code");
                            json["slowest_code"] = fn.Select(x => (object)new Dictionary<string, object> { ["function"] = x.M.Split('!')[1].Trim('"'), ["module"] = x.M.Split('!')[0], ["pct_of_game_cpu"] = Math.Round(game.Pct > 0 ? 100 * x.Pct / game.Pct : 0, 1) }).ToArray();
                        }
                        else json["slowest_code_note"] = "no function names: this build ships no symbol file (.pdb) beside its program, so code is named by module only";
                    }
                }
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
                    LineChart(F("analysis-cores.png"), "Each logical CPU (% busy)", xs, ser, "%", 100);
                    int full = avg.Count(a => a.Item2 >= 90);
                    // Runs made before 1.1's counter fix used a counter scaled by the turbo clock: every CPU reads 100% when it is about three quarters busy.
                    double clk = Col(tel, "cpu_clock_pct_of_base").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(100).Average(), gameShare = Col(tel, "game_cpu_pct_of_one_core").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average() / n;
                    bool overstated = clk > 108 && avg.Average(a => a.Item2) >= 97 && gameShare < 88;
                    if (overstated) add("CPU, every logical CPU", $"This run was recorded with an older counter that can read 100% on every CPU when the CPU runs above its base clock ({clk:0}% here), so its per-CPU numbers are not shown. The game itself used {gameShare:0}% of the whole CPU. New runs record each CPU correctly.", null, null, "cores");
                    else
                    add("CPU, every logical CPU", $"The game used {gameShare:0}% of the whole CPU; {sys.Name} and other programs used about {Math.Max(0, avg.Average(a => a.Item2) - gameShare):0}%. {full} of {n} logical CPUs at 90% or more." + (full >= n - 1 ? " Whole CPU busy: shaders building, another program, or work spread well." : full <= 2 ? " CPU mostly idle: the game waits on one or two threads." : ""),
                        "analysis-cores.png", new[] { "| Logical CPU | Average % |", "|---|---|" }.Concat(avg.Select(a => $"| {a.Item1} | {a.Item2:0} |")).ToList(), "cores");
                }
                LineChart(F("analysis-card.png"), "Graphics card use (%)", xs, new List<Tuple<string, double?[]>> { Tuple.Create("3D", Col(tel, "gpu_3d_pct")), Tuple.Create("Copy", Col(tel, "gpu_copy_pct")), Tuple.Create("Compute", Col(tel, "gpu_compute_pct")) }, "%", 100);
                double g3 = Col(tel, "gpu_3d_pct").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average(), vr = Col(tel, "game_vram_mb").Max() ?? 0, vt = Col(tel, "vram_used_mb").Max() ?? 0;
                add("Graphics card", $"3D use {g3:0}% · game video memory {vr / 1024:0.0} GB · all programs {vt / 1024:0.0} GB." + (g3 < 70 ? " The card has room: the CPU limits the fps." : g3 < 93 ? " The card is busy but not at its limit." : " The card is at its limit."), "analysis-card.png", null, "card");
                LineChart(F("analysis-disk.png"), "Disk and paging (MB/s)", xs, new List<Tuple<string, double?[]>> { Tuple.Create("Disk read MB/s", Col(tel, "game_disk_read_mb_s")), Tuple.Create("Disk write MB/s", Col(tel, "game_disk_write_mb_s")), Tuple.Create("Paged in from disk", Col(tel, "hard_page_faults_per_s").Select(v => v * 4 / 1024).ToArray()) }, "MB/s");
                double hf = Col(tel, "hard_page_faults_per_s").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average();
                add("Disk", $"The game read {Col(tel, "game_disk_read_mb_s").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average():0.0} MB a second from disk; {sys.Name} paged in {hf * 4 / 1024:0.0} MB a second." + (hf > 500 ? " That much paging means too little free RAM: threads stop while they wait for it." : ""), "analysis-disk.png", null, "disk");
                LineChart(F("analysis-system.png"), "Driver work and disk (%)", xs, new List<Tuple<string, double?[]>> { Tuple.Create("DPC %", Col(tel, "cpu_dpc_pct")), Tuple.Create("Interrupt %", Col(tel, "cpu_interrupt_pct")), Tuple.Create("Disk busy %", Col(tel, "disk_busy_pct")) }, "%");
                Func<string, string> av = c => { var v = Col(tel, c).Where(x => x != null).Select(x => x.Value).ToArray(); return v.Length == 0 ? "" : v.Average().ToString(v.Average() >= 100 ? "0" : "0.0", U.Inv); };
                Func<string, string> mx = c => { var v = Col(tel, c).Where(x => x != null).Select(x => x.Value).ToArray(); return v.Length == 0 ? "" : v.Max().ToString(v.Max() >= 100 ? "0" : "0.0", U.Inv); };
                Func<string[], List<string>> grp = cs => { var t = new List<string> { "| | Average | Highest |", "|---|---|---|" }; foreach (var c in cs) if (tel[0].ContainsKey(c) && av(c) != "") t.Add($"| {Pretty(c)} | {av(c)} | {mx(c)} |"); return t; };
                add("CPU counters", "High DPC or interrupt time points at a driver. Many context switches mean threads handing work back and forth.", "analysis-system.png", grp(new[] { "cpu_use_pct", "cpu_busiest_logical_cpu_pct", "cpu_clock_mhz", "cpu_clock_pct_of_base", "game_cpu_pct_of_one_core", "game_threads", "game_threads_over_50pct", "game_busiest_thread_pct", "context_switches_per_s", "cpu_dpc_pct", "cpu_interrupt_pct", "threads_waiting_for_a_cpu" }), "system");
                add("Memory counters", "", null, grp(new[] { "game_ram_mb", "game_peak_in_ram_mb", "ram_free_mb", "page_faults_per_s", "hard_page_faults_per_s", "game_page_faults_per_s", "page_file_use_pct", "standby_cache_mb", "modified_pages_mb" }), "mem_counters");
                add("Disk counters", "A busy disk during play means the game is still loading things.", null, grp(new[] { "disk_busy_pct", "disk_queue", "game_disk_read_mb_s", "game_disk_write_mb_s" }), "disk_counters");
                add("Graphics card counters", "", null, grp(new[] { "gpu_3d_pct", "gpu_copy_pct", "gpu_compute_pct", "game_vram_mb", "vram_used_mb", "game_shared_gpu_mb" }), "card_counters");
                var nv = U.Csv(Data.CardCsvIn(dir));
                if (nv.Count > 2)
                {
                    Func<string, double?[]> nc = key => { var k = nv[0].Keys.FirstOrDefault(x => x.Trim().StartsWith(key)); return k == null ? new double?[0] : nv.Select(r => U.TryD((r.Get(k) ?? "").Replace("MiB", "").Replace("W", "").Replace("%", "").Replace("MHz", "").Trim(), out var d) ? d : (double?)null).ToArray(); };
                    var nx = Enumerable.Range(0, nv.Count).Select(i => (double)i).ToArray();
                    LineChart(F("analysis-nvidia.png"), "Graphics card", nx, new List<Tuple<string, double?[]>> { Tuple.Create("Power W", nc("power.draw")), Tuple.Create("Temperature °C", nc("temperature.gpu")), Tuple.Create("Use %", nc("utilization.gpu")), Tuple.Create("Memory controller %", nc("utilization.memory")), Tuple.Create("Fan %", nc("fan.speed")) }, "");
                    Func<string, string> na = key => { var v = nc(key).Where(x => x != null).Select(x => x.Value).ToArray(); return v.Length == 0 ? "" : $"{v.Average():0} ({v.Max():0})"; };
                    // Why the card held its clock back, from its driver's reason flags (NVIDIA's own, or AMD's and Intel's written as NVIDIA's: CardReading.Throttle).
                    var rk = nv[0].Keys.FirstOrDefault(x => x.Trim().StartsWith("clocks_event_reasons")) ?? nv[0].Keys.FirstOrDefault(x => x.Trim().StartsWith("clocks_throttle_reasons")); string held = "";
                    if (rk != null)
                    {
                        var why = HeldBack(nv.Select(r => r.Get(rk)), out held);
                        if (held != "") json["card_held_back_by"] = why.Select(x => (object)x).ToList();
                    }
                    { var used = nc("memory.used").Max() ?? 0; var total = nc("memory.total").Max() ?? 0; if (total > 0 && used >= 0.95 * total) held += $" Video memory was full ({used / 1024:0.0} of {total / 1024:0.0} GB): textures spill into slower shared memory."; }
                    { var share = BusyAtLowPower(nc("utilization.gpu"), nc("power.draw"), nc("power.limit")); if (share > 0) { held += $" Fully busy at low power in {share:0}% of the readings: the card waits on memory it reads over the PCIe bus, which is what it does when its own video memory overflowed into the PC's RAM."; json["card_busy_at_low_power_pct"] = Math.Round(share); } }
                    add("Graphics card", "At its power limit or hot: throttled. Low clock with low use: the card wasn't asked for more." + held, "analysis-nvidia.png", new List<string> { "| | Average (highest) |", "|---|---|", "| Power (W) | " + na("power.draw") + " |", "| Power limit (W) | " + na("power.limit") + " |", "| Temperature (°C) | " + na("temperature.gpu") + " |", "| Core clock (MHz) | " + na("clocks.current.graphics") + " |", "| Memory clock (MHz) | " + na("clocks.current.memory") + " |", "| Use (%) | " + na("utilization.gpu") + " |", "| Video memory used (MB) | " + na("memory.used") + " |", "| Fan (%) | " + na("fan.speed") + " |" }, "nvidia");
                }
                json["pc"] = new Dictionary<string, object> { ["gpu_3d_pct_avg"] = Math.Round(g3, 1), ["game_vram_peak_mb"] = vr, ["hard_page_faults_per_s_avg"] = Math.Round(hf) };
            }
            var ths = U.Csv(F("game-threads-by-second.csv"));
            if (ths.Count > 1)
            {
                var names = ths[0].Keys.Where(k => k != "second").Take(8).ToList(); var xs = ths.Select(r => U.D(r.Get("second"))).ToArray();
                LineChart(F("analysis-threads.png"), "Busiest game threads (% of one core)", xs, names.Select(nm => Tuple.Create(nm, Col(ths, nm))).ToList(), "%", 100);
                var all = U.Csv(F("game-threads.csv")).Take(12).ToList();
                add("The game's threads", all.Count > 0 ? $"Busiest: {(all[0].Get("name") != "" ? all[0].Get("name") : "thread " + all[0].Get("thread_id"))} at {all[0].Get("average_pct_of_one_core")}% of one core." : "", "analysis-threads.png",
                    new[] { "| Thread | Average % of one core | Highest % |", "|---|---|---|" }.Concat(all.Select(t => $"| {(t.Get("name") != "" ? t.Get("name") : "thread " + t.Get("thread_id"))} | {t.Get("average_pct_of_one_core")} | {t.Get("highest_pct")} |")).ToList(), "threads");
            }

            var allTh = U.Csv(F("game-threads.csv"));
            if (allTh.Count > 3)
            {
                var fam = allTh.GroupBy(t => { var nme = t.Get("name") ?? ""; return nme == "" ? "The game's own code (unnamed)" : Regex.Replace(nme, @"[-_ ]?\d+$", "") ; }).Select(gp => Tuple.Create($"{gp.Key} ({gp.Count()} thread{(gp.Count() > 1 ? "s" : "")})", gp.Sum(t => U.D(t.Get("average_pct_of_one_core"))))).ToList();
                BarChart(F("analysis-thread-groups.png"), "CPU by kind of thread (% of one core)", fam, "%");
                double tot = fam.Sum(t => t.Item2);
                add("The game's threads by kind", $"{tot / 100:0.0} cores used across {allTh.Count} threads; {allTh.Count(t => U.D(t.Get("average_pct_of_one_core")) < 1)} idle.", "analysis-thread-groups.png", new[] { "| Kind of thread | % of one core |", "|---|---|" }.Concat(fam.Where(t => t.Item2 >= 0.05).OrderByDescending(t => t.Item2).Take(20).Select(t => $"| {t.Item1} | {t.Item2:0.0} |")).ToList(), "thread_groups");
            }

            var tw = U.Csv(F("thread-waits.csv"));
            if (tw.Count > 0)
            {
                var top = tw.Take(14).ToList(); bool exact = tw[0].ContainsKey("source") && tw[0].Get("source") == "exact"; string readyCol = tw[0].ContainsKey("wanting_a_cpu_pct") ? "wanting_a_cpu_pct" : "ready_pct";
                var cols = tw[0].Keys.Where(k => k.EndsWith("_pct") && top.Any(t => U.D(t.Get(k)) >= 0.5)).ToList(); bool sw = tw[0].ContainsKey("context_switches_per_s") && top.Any(t => t.Get("context_switches_per_s") != "");
                Func<Dictionary<string, string>, string> nm = t => t.Get("name") != "" ? t.Get("name") : "Thread " + t.Get("thread_id");
                var tt = new List<string> { "| Thread | CPU seconds | " + (sw ? "Switches per second | " : "") + string.Join(" | ", cols.Select(c => Regex.Replace(Pretty(c), @" \(%\)$", ""))) + " |", "|---|---|" + (sw ? "---|" : "") + string.Join("", cols.Select(c => "---|")) };
                foreach (var t in top) tt.Add($"| {nm(t)} | {t.Get("cpu_seconds")} | " + (sw ? t.Get("context_switches_per_s") + " | " : "") + string.Join(" | ", cols.Select(c => t.Get(c))) + " |");
                var busiest = top[0]; Func<Dictionary<string, string>, string, double> pc = (t, c) => U.D(t.Get(c));
                var why = cols.Where(c => c != "running_pct").Select(c => new { c, v = pc(busiest, c) }).Where(x => x.v >= 3).OrderByDescending(x => x.v).Select(x => { var l = Regex.Replace(Pretty(x.c), @" \(%\)$", ""); return $"{char.ToLower(l[0]) + l.Substring(1)} {x.v:0}%"; }).ToList();
                var txt = $"Each thread was checked {busiest.Get("looks")} times during the timing; figures are % of those checks. {nm(busiest)} (the busiest) was running {pc(busiest, "running_pct"):0}%" + (why.Count > 0 ? "; the rest: " + string.Join(", ", why) + "." : ".")
                    + (exact ? "" : " This run recorded the reasons approximately: locks show as 'Other'.")
                    + string.Concat(top.Where(t => pc(t, readyCol) >= 25).Take(2).Select(t => $" {nm(t)} wanted a CPU {pc(t, readyCol):0}% of the time and had none: threads are competing for the CPU."))
                    + (top.Take(10).Sum(t => pc(t, "memory_pct") + pc(t, "waiting_PageIn_pct")) >= 3 ? " Threads were seen waiting for memory: the PC is short of RAM for this build." : "");
                double lockAvg = top.Take(10).Average(t => pc(t, "lock_pct")); if (exact && lockAvg >= 15) txt += $" The ten busiest threads spent {lockAvg:0}% of the time waiting on locks held by each other.";
                BarChart(F("analysis-thread-waits.png"), "Time actually running (%)", top.Select(t => Tuple.Create(nm(t), pc(t, "running_pct"))).ToList(), "% running");
                add("What the game's threads wait for", txt, "analysis-thread-waits.png", tt, "thread_waits");
                json["thread_waits"] = top.Select(t => (object)t.ToDictionary(k => k.Key, k => (object)k.Value)).ToList();
            }
            if (tel.Count > 1 && tel[0].ContainsKey("pages_read_from_disk_per_s"))
            {
                var xs = tel.Select(r => U.D(r.Get("time_s"))).ToArray();
                LineChart(F("analysis-paging.png"), "Memory pressure", xs, new List<Tuple<string, double?[]>> { Tuple.Create("Read from disk, thousands/s", Col(tel, "pages_read_from_disk_per_s").Select(v => v / 1000).ToArray()), Tuple.Create("Written to the page file, thousands/s", Col(tel, "pages_written_to_page_file_per_s").Select(v => v / 1000).ToArray()), Tuple.Create("Page file in use %", Col(tel, "page_file_use_pct")), Tuple.Create("Threads waiting for a CPU", Col(tel, "threads_waiting_for_a_cpu")) }, "");
                Func<string, double> a2 = c => Col(tel, c).Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average();
                double wr = a2("pages_written_to_page_file_per_s"), rd = a2("pages_read_from_disk_per_s");
                bool shortOfRam = ShortOfRam(Col(tel, "pages_written_to_page_file_per_s"));
                add("Memory pressure", $"Read from disk {rd * 4 / 1024:0.0} MB/s · written to the {sys.PageFile} {wr * 4 / 1024:0.0} MB/s · {sys.PageFile} {a2("page_file_use_pct"):0}% used." + (shortOfRam ? (" Short of RAM: " + sys.Name + " was moving memory to the " + sys.PageFile + " while the game ran. Close other programs (browsers first).") : rd > 2000 ? " Mostly game files being read in, not a RAM shortage." : " No sign of a RAM shortage."), "analysis-paging.png",
                    new List<string> { "| | Average |", "|---|---|", $"| Pages read from disk per second | {rd:0} |", $"| Pages written to the {sys.PageFile} per second | {wr:0} |", $"| Disk reads for paging per second | {a2("disk_reads_for_paging_per_s"):0} |", $"| {char.ToUpperInvariant(sys.PageFile[0]) + sys.PageFile.Substring(1)} in use (%) | {a2("page_file_use_pct"):0.0} |", $"| Standby cache (MB) | {a2("standby_cache_mb"):0} |", $"| Pages waiting to be written (MB) | {a2("modified_pages_mb"):0} |", $"| Game page faults per second | {a2("game_page_faults_per_s"):0} |", $"| Threads waiting for a CPU | {a2("threads_waiting_for_a_cpu"):0.0} |" }, "paging");
                json["paging"] = new Dictionary<string, object> { ["pages_read_per_s"] = Math.Round(rd), ["pages_written_to_page_file_per_s"] = Math.Round(wr), ["short_of_ram"] = shortOfRam };
            }

            // The build's own log: where a frame goes, by every "N ms ..." it reports per frame (medians of the last 30 reports).

            var partsMs = new Dictionary<string, List<double>>(); var order = new List<string>();
            foreach (var l in info.Where(l => l.IndexOf("per frame", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var m0 = Regex.Match(l, @"INFO\s+([\w:]+):\s+(.*)$"); if (!m0.Success) continue;
                string body = m0.Groups[2].Value; string topic = Regex.Replace(Regex.Split(body, @"[:(]")[0], @"\s+", " ").Trim(); topic = Regex.Replace(topic, @"\d+(\.\d+)?", "#"); topic = Cap(topic); if (topic.Length > 70) topic = topic.Substring(0, 70);
                if (Regex.IsMatch(body, @"fps,? [\d.]+ ms/frame")) continue;   // (the window title repeated in the log: the frame itself, not a part of it)
                if (Regex.IsMatch(topic, @"(?i)per second|since the start")) continue;   // (a rate or a running total, not time inside one frame)
                foreach (Match m in Regex.Matches(body, @"(\d+(?:\.\d+)?) ms\b\s*((?:[a-z][\w'-]*\s*){0,9})"))
                {
                    var what = m.Groups[2].Value.Trim(); if (Regex.IsMatch(what, @"^(counted of|of the clock|of its clock)")) continue;   // (a thread's own bookkeeping, not a part of the frame)
                    var key = topic + (what != "" ? " › " + what : "");
                    if (!partsMs.TryGetValue(key, out var lst)) { partsMs[key] = lst = new List<double>(); order.Add(key); }
                    lst.Add(U.D(m.Groups[1].Value));
                }
            }
            var fp = partsMs.Select(k => Tuple.Create(k.Key, Med(k.Value.Skip(Math.Max(0, k.Value.Count - 30))))).Where(t => t.Item2 >= 0.05).OrderByDescending(t => t.Item2).ToList();
            // A part longer than the frame itself is several threads' time added together: kept in the table, marked, and left out of the chart and the summary.
            double frameMs = fr != null && U.TryD(Json.S(fr, "frametime_median_ms"), out var fms) ? fms : 0;
            var summed = fp.Where(t => frameMs > 0 && t.Item2 > frameMs * 1.1).ToList(); fp = fp.Where(t => !summed.Contains(t)).ToList();
            if (fp.Count > 0)
            {
                BarChart(F("analysis-frame-parts.png"), "Frame parts from the build's log (ms)", fp, "ms");
                add("Where a frame goes (the build's own log)", "The build's own per-frame timings, largest first. Parts on different threads overlap, so they don't add up.",
                    "analysis-frame-parts.png", new[] { "| Part of the frame | ms per frame |", "|---|---|" }.Concat(fp.Take(40).Select(t => $"| {t.Item1} | {t.Item2:0.00} |")).Concat(summed.Select(t => $"| {t.Item1} (several threads added together) | {t.Item2:0.00} |")).ToList(), "frame_parts");
                U.Write(F("frame-parts.csv"), "part,ms_per_frame\r\n" + string.Join("\r\n", fp.Select(t => "\"" + t.Item1.Replace("\"", "'") + "\"," + t.Item2.ToString("0.###", U.Inv))) + "\r\n");
                json["frame_parts_ms"] = fp.Take(40).ToDictionary(t => t.Item1, t => (object)Math.Round(t.Item2, 3));
            }
            // Data moved per frame (every "N MB" the log reports per frame).
            var mbs = new Dictionary<string, List<double>>();
            foreach (var l in info.Where(l => l.IndexOf("per frame", StringComparison.OrdinalIgnoreCase) >= 0 && l.Contains(" MB")))
            {
                var m0 = Regex.Match(l, @"INFO\s+([\w:]+):\s+(.*)$"); if (!m0.Success) continue; string body = m0.Groups[2].Value; string topic = Regex.Replace(Regex.Replace(Regex.Split(body, @"[:(]")[0], @"\s+", " ").Trim(), @"\d+(\.\d+)?", "#"); topic = Cap(topic); if (topic.Length > 70) topic = topic.Substring(0, 70);
                if (Regex.IsMatch(body, @"fps,? [\d.]+ ms/frame")) continue;
                foreach (Match m in Regex.Matches(body, @"(\d+(?:\.\d+)?) MB\b\s*((?:[a-z][\w'-]*\s*){0,7})")) { if (m.Groups[2].Value.Trim() == "" || U.D(m.Groups[1].Value) > 1000) continue; var key = topic + " › " + m.Groups[2].Value.Trim(); if (!mbs.TryGetValue(key, out var lst)) mbs[key] = lst = new List<double>(); lst.Add(U.D(m.Groups[1].Value)); }
            }
            var mbp = mbs.Select(k => Tuple.Create(k.Key, Med(k.Value.Skip(Math.Max(0, k.Value.Count - 30))))).Where(t => t.Item2 >= 0.01).OrderByDescending(t => t.Item2).ToList();
            if (mbp.Count > 0)
            {
                BarChart(F("analysis-data-per-frame.png"), "Data moved per frame (MB)", mbp, "MB");
                add("Data moved per frame (the build's own log)", "Copying memory is where these layers spend most time. Fewer MB per frame means shorter frames.", "analysis-data-per-frame.png", new[] { "| What is moved | MB per frame |", "|---|---|" }.Concat(mbp.Take(30).Select(t => $"| {t.Item1} | {t.Item2:0.00} |")).ToList(), "data_per_frame");
                json["data_mb_per_frame"] = mbp.Take(30).ToDictionary(t => t.Item1, t => (object)Math.Round(t.Item2, 3));
            }
            // Against the fastest build on this PC: the same parts side by side.
            try
            {
                string me = Json.S(run, "build"), best = null, bestDir = null; double bestFps = 0;
                foreach (var r in U.Csv(Path.Combine(Lab.Export, "results.csv")))
                {
                    if (Json.S(run, "method") == "RouteBench" || r.Get("method") == "RouteBench") continue;
                    var measurement = Json.At(run, "measurement");
                    var key = Json.S(measurement, "key");
                    if (measurement != null && string.IsNullOrEmpty(key)) continue;
                    if ((r.Get("workload") ?? "") != (key ?? "") || (r.Get("tool_set") ?? "") != (Json.S(run, "tool_set") ?? "")) continue;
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
                        BarChart(F("analysis-vs-fastest.png"), $"Slower than {best} by (ms)", both.Where(x => x.D > 0).Select(x => Tuple.Create(x.Item1, x.D)).ToList(), "ms more");
                        add($"Against the fastest build on this PC ({best}, {bestFps:0.0} fps)", "The same log lines in both builds, biggest difference first. Positive: this run is slower there.", "analysis-vs-fastest.png",
                            new[] { "| Part of the frame | This run (ms) | Fastest (ms) | Difference (ms) |", "|---|---|---|---|" }.Concat(both.Select(x => $"| {x.Item1} | {x.Mine:0.00} | {x.Theirs:0.00} | {x.D:+0.00;-0.00} |")).ToList(), "vs_fastest");
                    }
                }
            }
            catch { }
            // Where the card's time goes, by the build's own timer (a run with CARDTIMES=1): the passes of the timed seconds.
            try
            {
                DateTime? cf = null, ct = null; var tl = U.Lines(Lab.R((Json.S(run, "label") ?? "") + "-timed.txt"));
                if (DateTime.TryParse(U.Key(tl, "start_utc") ?? "", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var t0) && int.TryParse(U.Key(tl, "seconds") ?? "", out var secs)) { cf = t0; ct = t0.AddSeconds(secs + 5); }
                // (none in the timed seconds: the whole log is read instead, and the text says so, not "in the timed seconds")
                var ctr = CardTimes.Read(log, cf, ct); bool whole = cf == null; if (ctr.Lines == 0 && cf != null) { ctr = CardTimes.Read(log, null, null); whole = true; }
                if (ctr.Lines > 0)
                {
                    File.WriteAllLines(F("card-times.csv"), new[] { "pass,ms_per_frame,times_per_frame,longest_ms" }.Concat(ctr.Kinds.Select(k => $"\"{k.Name.Replace("\"", "'")}\",{k.Ms.ToString("0.###", U.Inv)},{k.PerFrame.ToString("0.#", U.Inv)},{k.Longest.ToString("0.###", U.Inv)}")));
                    BarChart(F("analysis-card-passes.png"), "The card's time by pass (ms a frame)", ctr.Kinds.Take(20).Select(k => Tuple.Create(k.Name.Length > 60 ? k.Name.Substring(0, 60) : k.Name, k.Ms)).ToList(), "ms");
                    add("Where the card's time goes, pass by pass", $"From the build's own timer, {ctr.Lines} reports{(!whole ? " in the timed seconds" : cf != null ? " from the whole log (none fell in the timed seconds, so these are not the timed seconds' passes)" : " from the whole log (the timed seconds are not known)")}: " + (ctr.QueuesKnown ? $"the graphics queue was busy {ctr.Graphics:0.0} ms a frame and the compute queue {ctr.Compute:0.0} ms (the two run at once, so a pass's time holds what the other queue took from it)" : "the reports did not give the queues' busy times") + ". Every pass: card-times.csv.", "analysis-card-passes.png",
                        new[] { "| Pass | ms a frame | Times a frame | Longest (ms) |", "|---|---|---|---|" }.Concat(ctr.Kinds.Take(25).Select(k => $"| {k.Name.Replace("|", "/")} | {k.Ms:0.00} | {k.PerFrame:0.#} | {k.Longest:0.00} |")).ToList(), "card_passes");
                }
            }
            catch { }
            // The build's own timings through the Lab hook (hook\SPEC.md), when it carries it: <run>-hook.json (HookRecord).
            try
            {
                var hk = HookRecord.Load(Json.S(run, "label") ?? "");
                if (hk != null)
                {
                    Func<string, List<Dictionary<string, object>>> items = key => (Json.At(hk, key) as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
                    Func<Dictionary<string, object>, string> nm = d => (Json.S(d, "name") ?? "").Replace("|", "/");
                    Func<Dictionary<string, object>, double> ms = d => Json.N(d, "ms_a_frame") ?? 0;
                    var card = items("card_by_game_phase").Concat(items("card_work")).OrderByDescending(ms).ToList(); var cpu = items("cpu_jobs").Where(d => nm(d) != "idle").ToList();
                    bool labTimer = Json.S(hk, "build") == "card timer";   // (the Lab's own card timer, put into the game: it knows the game's frames only with the Lab's add-on beside it, on Linux)
                    string hkFrames = labTimer && (Json.N(hk, "game_frames_per_s") ?? 0) <= 0 ? $"{Json.N(hk, "frames_shown_per_s") ?? 0:0.0} frames shown a second" : $"{Json.N(hk, "game_frames_per_s") ?? 0:0.0} game frames and {Json.N(hk, "frames_shown_per_s") ?? 0:0.0} frames shown a second";
                    if (card.Count > 0)
                    {
                        BarChart(F("analysis-hook-card.png"), "The card's time, as the build tells it (ms a frame)", card.Take(20).Select(d => Tuple.Create(nm(d).Length > 60 ? nm(d).Substring(0, 60) : nm(d), ms(d))).ToList(), "ms");
                        add(labTimer ? "Where the card's time goes (the Lab's card timer)" : "Where the card's time goes, as the build tells it (Lab hook)", labTimer ? $"The Lab's card timer was put into the game and timed the card's work on one frame in four, over the timed seconds ({hkFrames}): by the game's own names for its work where it gives them (its debug labels), else by the kind of work (its targets' size)." : $"The build carries the Lab hook: its own timer, over the timed seconds ({hkFrames}). Game phases where the build records them on the game's thread, else the kind of work (its targets' size).", "analysis-hook-card.png",
                            new[] { "| On the card | ms a frame | Times a frame | Longest (ms) |", "|---|---|---|---|" }.Concat(card.Take(25).Select(d => $"| {nm(d)} | {ms(d):0.00} | {Json.N(d, "count_a_frame") ?? 0:0.#} | {Json.N(d, "longest_ms") ?? 0:0.00} |")).ToList(), "hook_card");
                    }
                    var rows = items("card_rows");
                    if (rows.Count > 0)
                        add("The card's time by the game's own passes (Lab hook)", "The same rows in every build: the game's passes by their number in the game, the build's additions by a standard tag, the rest by the game's shader or by what it draws into (\"probably\": a guess from its shape). Each pass shows its heaviest work.", null,
                            new[] { "| On the card | What | Heaviest in it | ms a frame |", "|---|---|---|---|" }.Concat(rows.Take(25).Select(d => $"| {nm(d)} | {Json.S(d, "kind")} | {(Json.S(d, "top") ?? "").Replace("|", "/")} | {ms(d):0.00} |")).ToList(), "lab_hook_rows");
                    if (cpu.Count > 0)
                        add(labTimer ? "The game's render phases on the CPU (the Lab's add-on)" : "The build's own CPU jobs (Lab hook)", labTimer ? "Time a frame the game spent recording each of its render phases, as the Lab's add-on timed them in the game (the same as a build's Lab hook names them, \"title records phase …\"), summed over all its threads (so phases recorded on several threads can add up to more than a frame)." : "Time a frame in each named job of the build, summed over all its threads (so jobs on several threads can add up to more than a frame).", null,
                            new[] { "| Job | ms a frame | Times a frame | Longest (ms) |", "|---|---|---|---|" }.Concat(cpu.Take(25).Select(d => $"| {nm(d)} | {ms(d):0.00} | {Json.N(d, "count_a_frame") ?? 0:0.#} | {Json.N(d, "longest_ms") ?? 0:0.00} |")).ToList(), "hook_cpu");
                    var tr = Json.At(hk, "timer_readings") as Dictionary<string, object>;
                    if (tr != null && tr.Count > 0)
                    {
                        Func<string, string, double> v = (n, k) => Json.N(Json.At(tr, n) as Dictionary<string, object>, k) ?? 0;
                        var lines = new List<string> { "| Reading | Value |", "|---|---|" };
                        double rw = v("render size", "a"), rh = v("render size", "b"), ow = v("output size", "a"), oh = v("output size", "b");
                        if (rw > 0) lines.Add($"| Render size (what the game draws its scene at) | {rw:0}x{rh:0}{(ow > 0 ? $" ({100 * rw / ow:0}% of the output's width)" : "")} |");
                        if (ow > 0) lines.Add($"| Output size (what's shown) | {ow:0}x{oh:0} |");
                        lines.Add($"| Ray tracing | {(v("ray tracing", "b") > 0 ? $"on: {v("ray tracing", "b"):0.#} ray passes and {v("ray tracing", "a"):0.#} scene structure builds a frame" : v("ray tracing", "a") > 0 ? $"on: {v("ray tracing", "a"):0.#} scene structure builds a frame (its rays are traced inside other shaders)" : "off (no ray tracing structures built)")} |");
                        // Frame generation: frames shown (PresentMon) against the frames the game hands over (the timer's present count).
                        double shownFps = Json.N(fr ?? new Dictionary<string, object>(), "fps_average") ?? 0, handed = Json.N(hk, "frames_shown_per_s") ?? 0;
                        bool blind = Os.Name == "Linux" && tr.Keys.Any(k => k.StartsWith("loaded: ") && Regex.IsMatch(k, "(?i)dlssg|framegen|libxess_fg"));   // (both counts are taken at the same place there: generated frames would be in both)
                        if (blind) lines.Add("| Frame generation | not told: the game loaded its files, and on Linux the Lab cannot tell a generated frame from the game's own |");
                        else if (shownFps > 0 && handed > 0) lines.Add($"| Frame generation | {(shownFps > handed * 1.6 ? $"on: {shownFps:0} frames shown a second from {handed:0} the game made" : "off: every frame shown was one the game made")} |");
                        var loaded = tr.Keys.Where(k => k.StartsWith("loaded: ")).Select(k => k.Substring(8)).ToList();
                        if (loaded.Count > 0) lines.Add($"| Upscaler and frame generation files the game loaded (loaded is not the same as switched on) | {string.Join(", ", loaded)} |");
                        lines.Add($"| The frame's own thread waiting for the card | {v("waits", "a"):0.00} ms a frame |");
                        if (tr.ContainsKey("waits on other threads")) lines.Add($"| Other threads waiting for the card (does not hold the frame back by itself) | {v("waits on other threads", "a"):0.00} ms a frame |");
                        lines.Add($"| Showing frames (present) | {v("waits", "b"):0.00} ms a frame |");
                        lines.Add($"| Handing work to the card (submit) | {v("waits", "c"):0.00} ms a frame |");
                        lines.Add($"| Shader pipelines made | {v("pipelines made", "a"):0.0} a second, {v("pipelines made", "b"):0.0} ms a second, longest {v("pipelines made", "c"):0} ms |");
                        lines.Add($"| Video memory made | {v("memory made", "a"):0.0} MB a second |");
                        foreach (var k in tr.Keys.Where(k => k.StartsWith("video memory: ") || k.StartsWith("memory: ")))
                            lines.Add($"| {char.ToUpper(k[0]) + k.Substring(1)} | {v(k, "a"):0} MB (most {v(k, "most_a"):0}) |");
                        add("What the card was given (Lab's card timer)", "Read the same way in every build, with no names needed: settings as the card saw them, memory by kind, and where the CPU waited.", null, lines, "card_readings");
                    }
                    var ev = (Json.At(hk, "events") as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
                    if (ev.Count > 0)
                        add("Stutters and what happened in them (Lab's card timer)", "Each frame that took much longer than the frames before it, with what the card timer saw in that frame.", null,
                            new[] { "| At (s) | What |", "|---|---|" }.Concat(ev.Take(40).Select(d => $"| {Json.N(d, "t") ?? 0:0.0} | {(Json.S(d, "text") ?? "").Replace("|", "/")} |")).ToList(), "stutters");
                    json["lab_hook"] = hk;
                }
            }
            catch { }
            try
            {
                var crash = Lab.R((Json.S(run, "label") ?? "") + "-gpu-crash.txt");
                if (File.Exists(crash)) add("The graphics card crashed", Os.Name == "Windows" ? "Windows' own breadcrumbs, turned on by the Lab's card timer before the game made its device." : "What the card had finished and what it was on, noted on the card itself by the Lab's card timer, and what the graphics driver says of it.", null, File.ReadAllLines(crash).Where(l => l.Trim() != "").Select(l => "    " + l).ToList(), "gpu_crash");
            }
            catch { }
            if (logTable != null)
                add("Everything the build's log counts", "Repeated log lines and the median of each number. Full list with early and late values in log-metrics.csv.", null, logTable, "log_metrics");
            // Shaders (pipelines) made per second.
            var pl = info.Select(l => Regex.Match(l, @"pipelines per second: ([\d.]+) used by the title for the first time.*?made ([\d.]+) that a draw")).Where(m => m.Success).ToList();
            if (pl.Count > 3)
            {
                var xs = Enumerable.Range(0, pl.Count).Select(i => (double)i).ToArray(); var made = pl.Select(m => (double?)U.D(m.Groups[2].Value)).ToArray(); var first = pl.Select(m => (double?)U.D(m.Groups[1].Value)).ToArray();
                LineChart(F("analysis-shaders.png"), "Shaders built per second", xs, new List<Tuple<string, double?[]>> { Tuple.Create("Made", made), Tuple.Create("First used by the game", first) }, "/s");
                double late = made.Skip(Math.Max(0, made.Length - 20)).Select(v => v.Value).Average(); bool warming = late >= 1;
                add("Shaders being built", $"{late:0.0} shaders a second were still being built at the end." + (warming ? " Still warming up: the fps is below the build's real speed. Run it again." : " Warm when timed."), "analysis-shaders.png", null, "shaders");
                json["shaders"] = new Dictionary<string, object> { ["made_per_s_at_the_end"] = Math.Round(late, 2), ["still_warming_up"] = warming };
            }
            // The picture: like for like?
            Func<string, string> line = key => { var l = log.FirstOrDefault(x => Regex.IsMatch(x, @"^\s*" + key + @"\s{2,}")); return l == null ? "" : Regex.Replace(l.Trim(), @"^\S+\s+", ""); };
            string disp = line("display"), ups = line("upscaling"), con = line("console");
            if (disp != "" || ups != "")
            {
                var dm = Regex.Match(disp, @"(\d+)x(\d+).*?scene (\d+)x(\d+)"); bool native = !dm.Success || (dm.Groups[1].Value == dm.Groups[3].Value && dm.Groups[2].Value == dm.Groups[4].Value);
                bool dlss = Regex.IsMatch(ups, @"(?i)DLSS (on|active|enabled|quality|balanced|performance|dlaa)") && !Regex.IsMatch(ups, @"(?i)DLSS asked, not available");
                bool fsr = Regex.IsMatch(ups, @"(?i)FSR\s*\d*\s*(on|active|enabled|quality|balanced|performance|native|ultra)") && !Regex.IsMatch(ups, @"(?i)FSR asked, not available");
                bool xess = Regex.IsMatch(ups, @"(?i)XeSS\s*\d*\s*(on|active|enabled|quality|balanced|performance|native|ultra)") && !Regex.IsMatch(ups, @"(?i)XeSS asked, not available");
                bool upOn = dlss || fsr || xess; string upKind = dlss ? "DLSS" : fsr ? "FSR" : xess ? "XeSS" : "";
                bool fg = Regex.IsMatch(ups, @"(?i)frame generation (on|active|enabled|\dx)");
                var note = native && !upOn && !fg ? "Like for like: the scene is drawn at the display's size, with no upscaling and no generated frames." : "NOT like for like with a native run:" + (!native ? " the scene is drawn smaller than the display;" : "") + (upOn ? $" {upKind} upscaling is on;" : "") + (fg ? " frame generation is on (PresentMon counts generated frames too);" : "");
                string upRow = upOn ? $"| {(dlss ? "DLSS" : "Upscaling")} | {(dlss ? "On" : upKind + " on")} |" : Regex.IsMatch(ups, "(?i)DLSS asked, not available") ? "| DLSS | Asked for, but its files are missing: off |" : "| Upscaling | Off |";
                add("The picture (like for like?)", note, null, new List<string> { "| | |", "|---|---|", "| Display | " + Regex.Replace(disp, @",?\s*scene.*$", "").Replace("x", "×") + " |", "| Scene drawn at | " + (dm.Success ? dm.Groups[3].Value + "×" + dm.Groups[4].Value : "") + " |", upRow, "| Frame generation | " + (fg ? "On" : Regex.IsMatch(ups, "(?i)frame generation asked, not available") ? "Asked for, but its files are missing: off" : "Off") + " |", "| Console | " + (con != "" ? con : Json.S(run, "console")) + " |" }, "picture");
                json["picture"] = new Dictionary<string, object> { ["display"] = disp, ["upscaling"] = ups, ["native"] = native, ["dlss"] = dlss, ["fsr"] = fsr, ["xess"] = xess, ["frame_generation"] = fg, ["like_for_like"] = native && !upOn && !fg };
            }
            // Why a game that closed did.
            if (result.Contains("closed by itself") || result.Contains("not timed") || File.Exists(F("crash.txt")))
            {
                var errs = log.Where(l => Regex.IsMatch(l, @"^Error:|panicked|\bERROR\b|refusing|DEVICE_REMOVED|DEVICE_HUNG|OUTOFMEMORY|out of memory|unhandled exception") && !l.Contains("BacktraceBreakpad")).ToList(); string last = errs.LastOrDefault() ?? ""; string all = string.Join("\n", errs);
                double memAtEnd = 0; { var mm = U.Csv(F("memory.csv")); foreach (var r0 in mm.Skip(Math.Max(0, mm.Count - 6))) { double l0 = U.D(r0.Get("windows_commit_limit_mb")); if (l0 > 0) memAtEnd = Math.Max(memAtEnd, 100 * U.D(r0.Get("windows_committed_mb")) / l0); } }
                if (memAtEnd >= 95 && !errs.Any(l => Regex.IsMatch(l, "unhandled exception|panicked|refusing|not a size"))) { errs.Clear(); all = "out of memory"; }
                string kind = Regex.IsMatch(all, "DEVICE_REMOVED|DEVICE_HUNG|device removed") ? "the graphics card's driver dropped the game (device removed)"
                    : Regex.IsMatch(all, "(?i)OUTOFMEMORY|out of memory|commit") || result.Contains("out of memory") ? (memAtEnd >= 95 ? $"very likely out of memory: Windows had {memAtEnd:0}% of its memory limit committed in the last half minute, and the log shows no other error" : "out of memory")
                    : Regex.IsMatch(all, "refusing to use") ? "the build refused a folder it was given (cache or game data inside its own folder)"
                    : Regex.IsMatch(all, "not a size|not a value|unknown value|invalid value|cannot parse") ? "the build refused a setting's value"
                    : Regex.IsMatch(all, "(?i)no such file|cannot find|not found") ? "a file the build needs is missing"
                    : log.Any(l => Regex.IsMatch(l, @"unhandled exception 0x[0-9a-f]+ at victory-image")) ? "the game's own code crashed while running (not the translation layer's code). This happens now and then during loading: run it again"
                    : Regex.IsMatch(all, "panicked") ? "the build's own code stopped (a panic)" : last != "" ? "an error in its log" : "no error in its log (closed without saying why)";
                // (crash.txt: what Windows itself recorded, the same for every build. Its cause comes before the log's.)
                var crashRec = File.Exists(F("crash.txt")) ? File.ReadAllLines(F("crash.txt")) : null; var sure = crashRec != null ? Crash.Cause(string.Join("\n", crashRec)) : null; if (sure != null) kind = sure;
                if (crashRec != null) { errs = crashRec.Where(l => !l.StartsWith("likely cause:") && !l.StartsWith("crash record of")).Take(40).ToList(); json["crash_record"] = "crash.txt"; }
                add("Why it closed", "Reason: " + kind + ".", null, errs.Count > 0 ? new[] { "```" }.Concat(errs.Skip(crashRec != null ? 0 : Math.Max(0, errs.Count - 6)).Select(e => e.Length > 300 ? e.Substring(0, 300) + " …" : e)).Concat(new[] { "```" }).ToList() : null, "crash");
                json["closed_because"] = kind; json["last_errors"] = errs.Skip(Math.Max(0, errs.Count - 6)).ToArray();
            }
            // Shortcuts and slowest shader builds, from the build's own log (every larp-family build writes the same wording).
            if (File.Exists(F("game-log.txt")))
            {
                var gl = File.ReadAllLines(F("game-log.txt"));
                // Fallback counter: a build that quietly takes a simpler or slower path. Hand-written replacement shaders are
                // not counted (the owner: fine when accurate); only what is dropped, skipped, not supported or replaced by a slower way.
                var shortcuts = new[] {
                    new { Re = @"(?i)does not translate.*draws are dropped|draws are dropped", Kind = "Picture", What = "A shader the build cannot translate: the draws that use it are left out" },
                    new { Re = @"(?i)dropped per frame: [1-9]\d* without a host pipeline", Kind = "Picture", What = "Draws left out for a frame while their pipeline was still being made (pop-in)" },
                    new { Re = @"(?i)prologue differs, skipped", Kind = "Speed", What = "A speed-up hook not applied (the game's code there differs): the slower original runs" },
                    new { Re = @"(?i)\bfallbacks=[1-9]|\bfalls? back\b|\bfalling back\b|\bfell back\b", Kind = "Speed", What = "A faster way given up for a fallback" },
                    new { Re = @"(?i)is not allowed.*\busing\b|not supported|(?<!\b0 )unsupported(?!\w|\s*[:=]\s*0\b)", Kind = "Setting", What = "A setting or feature not supported here: something else is used" },
                    new { Re = @"(?i)running without(?! (?:errors?|problems?|issues?|warnings?)\b)|\bwithout it\b", Kind = "Setting", What = "A part the build looked for is missing: it runs without it" },
                    new { Re = @"(?i)\b(simplified|approximat\w+|lower quality|reduced quality)\b", Kind = "Picture", What = "A simplified or approximate way of drawing" },
                };
                var hits = new List<string[]>(); var counted = new HashSet<int>();   // (a line counts once, for the first kind it fits)
                foreach (var s in shortcuts)
                {
                    var hi = Enumerable.Range(0, gl.Length).Where(i => !counted.Contains(i) && Regex.IsMatch(gl[i], s.Re) && !Regex.IsMatch(gl[i], @"(?i)\bmovies?\b")).ToList(); if (hi.Count == 0) continue;
                    foreach (var i in hi) counted.Add(i); var hl = hi.Select(i => gl[i]).ToList();
                    var ex = Regex.Replace(Regex.Replace(hl[0], @"^\S+\s+(INFO|WARN|ERROR|DEBUG)\s+", ""), @"\s+", " ").Trim(); if (ex.Length > 140) ex = ex.Substring(0, 140) + "...";
                    hits.Add(new[] { s.Kind, s.What, hl.Count.ToString(), ex.Replace("|", "/") });
                }
                var ft = new List<string> { "| Kind | What the build did | Times in the log | Example line |", "|---|---|---|---|" }; foreach (var h in hits) ft.Add($"| {h[0]} | {h[1]} | {h[2]} | {h[3]} |");
                add("Shortcuts the build took (fallback counter)", hits.Count == 0 ? "The build's log names no dropped draws, skipped speed-ups, fallbacks or unsupported settings in this run. Hand-written replacement shaders are not counted: they are fine when they draw the same picture." : $"The build's own log names {hits.Count} kind(s) of shortcut in this run. \"Picture\" ones can change what is drawn (compare the screenshots); \"Speed\" ones run a slower way; \"Setting\" ones mean something asked for was not used. Hand-written replacement shaders are not counted: they are fine when they draw the same picture.", null, hits.Count == 0 ? null : ft, "shortcuts");
                json["shortcuts"] = hits.Select(h => (object)new Dictionary<string, object> { ["kind"] = h[0], ["what"] = h[1], ["times"] = int.Parse(h[2]), ["example"] = h[3] }).ToArray();
                // Slowest shaders to build: "a making took long ms=N ... shaders=[stage HASH, ...]"; asked=true: the game was waiting for it (a hitch).
                var mk = gl.Select(l => Regex.Match(l, @"took long\b(?=.*?\bms=(\d+(?:\.\d+)?))(?=(?:.*?\basked=(true|false))?)(?=.*?\bshaders=\[([^\]]*)\])")).Where(m => m.Success).ToList();
                if (mk.Count > 0)
                {
                    var bySh = new Dictionary<string, double[]>();
                    foreach (var m in mk) foreach (var sh in m.Groups[3].Value.Split(',').Select(x => x.Trim()).Where(x => x != ""))
                    { if (!bySh.TryGetValue(sh, out var v)) bySh[sh] = v = new double[4]; double msv = U.D(m.Groups[1].Value); v[0]++; v[1] += msv; v[2] = Math.Max(v[2], msv); if (m.Groups[2].Value == "true") v[3]++; }
                    var top = bySh.OrderByDescending(x => x.Value[2]).Take(12).ToList(); if (top.Count > 0) { int askedN = mk.Count(m => m.Groups[2].Value == "true");
                    var st2 = new List<string> { "| Shader (stage and hash) | Slowest build (ms) | Builds that took long | All of them (ms) | The game waited for it |", "|---|---|---|---|---|" };
                    foreach (var x in top) st2.Add($"| {x.Key} | {x.Value[2]:0} | {x.Value[0]:0} | {x.Value[1]:0} | {x.Value[3]:0} |");
                    add("Slowest shaders to build", $"{mk.Count} pipeline builds took long in this run ({askedN} while the game waited for one, which is a hitch). The slowest: {top[0].Key}, {top[0].Value[2]:0} ms. Hashes are the game's own shaders, the same in every build, so the same slow shader can be compared between builds.", null, st2, "slowest_shaders");
                    json["slowest_shaders"] = top.Select(x => (object)new Dictionary<string, object> { ["shader"] = x.Key, ["slowest_ms"] = Math.Round(x.Value[2]), ["times_long"] = (int)x.Value[0], ["game_waited"] = (int)x.Value[3] }).ToArray(); }
                }
            }
            // What the build complained about.
            // Warnings grouped by what they say (the build repeats one message with different numbers).
            {
                var groups = new Dictionary<string, int>(); var orderW = new List<string>();
                foreach (var l in File.Exists(F("game-warnings.txt")) ? File.ReadAllLines(F("game-warnings.txt")) : new string[0])
                {
                    var m = Regex.Match(l, @"^\s*(\d+)x\s+(.*)$"); if (!m.Success) continue; string msg = m.Groups[2].Value;
                    msg = Regex.Replace(msg, @"^(WARN|ERROR)\s+[\w:]+:\s*", x => x.Groups[1].Value == "ERROR" ? "Error: " : ""); msg = Regex.Replace(msg, @"\s+\w+=.*$", ""); msg = Regex.Replace(msg, @"\s*[:;(]\s*$", "").Trim(); if (msg.Length > 150) msg = msg.Substring(0, 150) + "..."; msg = Cap(msg);
                    if (!groups.ContainsKey(msg)) { groups[msg] = 0; orderW.Add(msg); } groups[msg] += int.Parse(m.Groups[1].Value);
                }
                if (groups.Count > 0) add("The build's warnings and errors", "Grouped by message, most frequent first. Full log: game-log.txt.", null, new[] { "| Message | Times |", "|---|---|" }.Concat(groups.OrderByDescending(k => k.Value).Take(20).Select(k => $"| {k.Key.Replace("|", "/")} | {k.Value} |")).ToList(), "warnings");
            }
            // How it was started.
            var st = new List<string> { "| | |", "|---|---|", "| Launcher | " + (Json.S(run, "launcher") ?? "").Replace("best settings (was PLAY best build)", "The Test Lab's saved best settings").Replace("(its text)", "(settings read from the file)").Replace("(as it ran)", "(settings captured by running it)").Trim() + " " + Json.S(run, "launcher_arguments") + " |", "| Source | " + Json.S(run, "source") + " |", "| Commit | " + Json.S(run, "commit") + " |", "| Program | " + Json.S(run, "exe") + " |", "| Other programs using the CPU | " + Regex.Replace((Json.S(run, "background") ?? "").Replace("|", "/").Trim(), @"\s*\r?\n\s*-?\s*", "; ").TrimStart('-', ' ') + " |" };
            var ls = Json.L(run, "launcher_settings").Select(o => Convert.ToString(o)).ToList(); var es = Json.L(run, "extra_settings").Select(o => Convert.ToString(o)).ToList();
            add("How it was started", $"{ls.Count} settings from the build's own launcher, {es.Count} added by the test.", null, st.Concat(es.Count > 0 ? new[] { "Test settings:" }.Concat(es) : new string[0]).Concat(ls.Count > 0 ? new[] { "", "Launcher settings:" }.Concat(ls) : new string[0]).ToList(), "started");
            foreach (var kv in new[] { Tuple.Create("windows", sys.Name + " settings that matter", ("Read only. A small " + sys.PageFile + " limits memory. 'Balanced' power can hold the CPU clock back. " + (sys.Name == "Windows" ? "Virtualization security costs a few percent of CPU." : "") + "")), Tuple.Create("built", "How it was built", "From the build's Cargo files. LTO, one codegen unit and target-cpu=native usually add a few percent.") })
            {
                var d0 = Json.At(run, kv.Item1) as Dictionary<string, object>; if (d0 != null && d0.Count > 0) add(kv.Item2, kv.Item3, null, new[] { "| | |", "|---|---|" }.Concat(d0.Where(k => k.Key != "committed_now_gb" && k.Key != "ram_free_now_gb" && k.Key != "page_file_size_mb" && k.Key != "page_file_peak_use_mb").Select(k => $"| {Pretty(k.Key)} | {Tidy(k.Key, Val(k.Value)).Replace("|", "/")} |")).ToList(), kv.Item1);
            }
            if (!string.IsNullOrEmpty(Json.S(run, "loading")) || !string.IsNullOrEmpty(Json.S(run, "shader_cache"))) add("Loading and the shader cache", "", null, new List<string> { "| | |", "|---|---|", "| Loading | " + Json.S(run, "loading") + " |", "| Shader cache | " + (Json.S(run, "shader_cache") ?? "").Replace("|", "/") + " |" }, "loading");
            var hw = Json.At(run, "pc") as Dictionary<string, object>;
            if (hw != null) add("This PC at the time", "", null, new[] { "| | |", "|---|---|" }.Concat(hw.Select(k => $"| {Pretty(k.Key)} | {Val(k.Value)} |")).ToList(), "pc_facts");
            foreach (var shot in new[] { "screenshot-deck.jpg", "screenshot-end.jpg" }) if (File.Exists(F(shot))) { add(shot == "screenshot-deck.jpg" ? "The picture when the timing started" : "The picture when the timing ended", "", null, null, "shot"); parts[parts.Count - 1].Chart = shot; }

            // Tracy (deep runs).
            var zones = U.Csv(F("tracy-self.csv")); bool own = zones.Count > 0; if (!own) zones = U.Csv(F("tracy-zones.csv"));
            if (zones.Count > 0)
            {
                var z = zones.Select(r => Tuple.Create(r.Get("name") ?? "", U.D(r.Get("total_ns")) / 1e6)).Where(t => t.Item1 != "").GroupBy(t => t.Item1).Select(gp => Tuple.Create(gp.Key, gp.Sum(t => t.Item2))).ToList();
                BarChart(F("analysis-tracy.png"), own ? "Tracy sections (ms, own time)" : "Tracy sections (ms, total time)", z, "ms");
                var zt = new[] { (own ? "| Section | Own time (ms) | Calls | Mean own (ms) | Longest own (ms) |" : "| Section | Total (ms) | Calls | Mean (ms) | Longest (ms) |"), "|---|---|---|---|---|" }.Concat(zones.OrderByDescending(r => U.D(r.Get("total_ns"))).Take(40).Select(r => $"| {r.Get("name")} | {U.D(r.Get("total_ns")) / 1e6:0.0} | {r.Get("counts")} | {U.D(r.Get("mean_ns")) / 1e6:0.000} | {U.D(r.Get("max_ns")) / 1e6:0.00} |")).ToList();
                add("Tracy: marked sections", "Marked code sections from the Tracy capture, over the whole run (loading included). " + (own ? "Own time: the time spent in the section itself, without the sections inside it, so the rows do not overlap. " : "Total time: a section includes the sections inside it, so rows overlap. ") + "For function samples and thread waits, open the capture in the Tracy profiler.", "analysis-tracy.png", zt, "tracy");
                var gz = U.Csv(F("tracy-gpu.csv")); if (gz.Count > 0) add("Tracy: the graphics card's sections", $"{gz.Count} card sections recorded (tracy-gpu.csv).", null, null, "tracy_gpu");
                if (File.Exists(F("tracy.md"))) add("Tracy: the capture's own summary", "", null, new[] { "```" }.Concat(File.ReadAllLines(F("tracy.md")).Take(120)).Concat(new[] { "```" }).ToList(), "tracy_md");
            }

            // A Tracy capture without marked sections still has every thread's waits and the function samples.
            if (File.Exists(F("tracy-capture-location.txt")) && !parts.Any(p => p.Title.StartsWith("Tracy")))
            {
                var loc = U.Read(F("tracy-capture-location.txt")).Trim().Replace("Tracy capture: ", ""); double mb = File.Exists(loc) ? new FileInfo(loc).Length / 1048576.0 : 0;
                add("Tracy capture", $"This run has a Tracy capture{(mb > 0 ? $" ({mb:0} MB)" : "")}. This build's code has no Tracy markers, so there are no section timings to show here. The capture still holds what every thread was doing, what it waited for and which functions the time went to: open it with the Tracy profiler button.", null, new List<string> { "| | |", "|---|---|", "| Capture file | " + loc + " |", "| Card sections recorded | " + Math.Max(0, U.Csv(F("tracy-gpu.csv")).Count) + " |", "| Plot lines recorded | " + Math.Max(0, U.Csv(F("tracy-plots.csv")).Count) + " |" }, "tracy");
            }
            // The summary: what stands out, in plain words.
            {
                var pts = new List<string>(); Func<string, object> J = k => json.ContainsKey(k) ? json[k] : null;
                var busiest = U.Csv(F("game-threads.csv")).FirstOrDefault();
                var bn = Frames.Bottleneck(fr, c => Col(tel, c).Where(v => v != null).Select(v => v.Value).ToArray(), busiest == null ? null : busiest.Get("name") != "" ? busiest.Get("name") : "thread " + busiest.Get("thread_id"), busiest == null ? 0 : U.D(busiest.Get("average_pct_of_one_core")));
                if (fr != null) pts.Add($"{U.D(Json.S(fr, "fps_median")):0.0} fps, 1% low {U.D(Json.S(fr, "fps_1pct_low")):0.0}." + (bn == null ? "" : $" Held back by: {bn[0]} ({bn[1]})."));
                if (bn != null) { json["bottleneck"] = bn[0]; json["bottleneck_evidence"] = bn[1]; }
                if (File.Exists(F("note.txt"))) { var note = U.Read(F("note.txt")).Trim(); if (note != "") { pts.Insert(0, "Note: " + note); json["note"] = note; } }
                if (U.Key(U.Lines(Lab.R((Json.S(run, "label") ?? "") + "-timed.txt")), "pc_locked") == "1") { json["pc_locked"] = true; pts.Add("The PC was locked during the timing: the locked screen can hold the game up about once a second. The usual fps is the game's own, but the 1% low and the stutters may not be."); }
                string desktopCard = Json.S(Json.At(run, "pc"), "desktop_gpu") ?? "", gameCard = U.Key(U.Lines(F("gpu-card.txt")), "name") is string drew && drew != "" ? drew : Json.S(Json.At(run, "pc"), "gpu") ?? "";
                if (desktopCard != "" && desktopCard != gameCard)
                {
                    json["pictures_copied_over"] = desktopCard; double? shownPerS = Json.N(fr, "shown_per_s"), later = Json.N(fr, "until_shown_ms_median");
                    pts.Add($"The game drew on {gameCard} and the desktop on {desktopCard}: every picture was copied across." + (shownPerS == null ? "" : $" {shownPerS:0} pictures a second reached the screen" + (later == null ? "." : $", each {later:0.0} ms after it was handed over.")) + " Compare it only with runs made the same way.");
                }
                if (Frames.Covered(fr)) pts.Add($"The game's window was covered or the screen was off: {U.D(Json.S(fr, "never_shown_pct")):0}% of the frames never reached the screen. The fps is still the game's own, but gaps of about a second in the recording are not real stutters.");
                if (tel.Count > 1) { double fmin = Col(tel, "ram_free_mb").Min() ?? 99999, hfa = Col(tel, "hard_page_faults_per_s").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average(); if (fmin < 1024 && !Json.B(J("paging"), "short_of_ram")) pts.Add($"Only {fmin / 1024:0.0} GB of RAM was free and {hfa * 4 / 1024:0} MB a second was being paged in from disk: the PC is short of RAM for this build. Closing other programs should help."); }
                if (Json.B(J("shaders"), "still_warming_up")) pts.Add("Shaders were still being built while it was timed: the fps is lower than the build's real speed. Run it again.");
                if (J("picture") != null && !Json.B(J("picture"), "like_for_like")) pts.Add("Not like for like: upscaling, frame generation or a smaller scene is in use.");
                if (Json.B(J("paging"), "short_of_ram")) pts.Add(("The PC was short of RAM: " + sys.Name + " was writing memory out to the " + sys.PageFile + " during the timing."));
                var mj = J("memory") as Dictionary<string, object>; if (mj != null && Json.N(mj, "windows_commit_limit_mb") > 0 && Json.N(mj, "windows_committed_peak_mb") / Json.N(mj, "windows_commit_limit_mb") >= 0.9) pts.Add((sys.Name + " came within 10% of its memory limit: a bigger " + sys.PageFile + " is needed for this build."));
                if (mj != null && Json.N(mj, "memory_stall_peak_pct") >= 10) pts.Add($"Programs waited for memory up to {Json.N(mj, "memory_stall_peak_pct"):0}% of the time: {sys.Name} was short of RAM. Closing other programs gives the game more.");
                if (mj != null && Json.N(mj, "game_growth_mb_per_min") > 300) pts.Add($"The game's memory kept growing ({Json.N(mj, "game_growth_mb_per_min") / 1024:0.0} GB a minute): a long session will run out.");
                if (json.ContainsKey("closed_because")) pts.Add("It closed: " + json["closed_because"] + ".");
                var tws = J("thread_waits") as List<object>; if (tws != null && tws.Count > 0) pts.Add($"Busiest thread: {(string.IsNullOrEmpty(Json.S(tws[0], "name")) ? "thread " + Json.S(tws[0], "thread_id") + " (the game's own code)" : Json.S(tws[0], "name"))}, running {Json.S(tws[0], "running_pct")}% of the time it was looked at.");
                if (fp.Count > 0) pts.Add($"Largest single part of the frame, by the build's log: {fp[0].Item1} ({fp[0].Item2:0.0} ms" + (frameMs > 0 ? (fp[0].Item2 >= frameMs * 0.95 ? ", about the whole frame" : $" of {frameMs:0.0}") : "") + ").");
                var sp = new Part { Title = "Summary", Text = "", Table = pts.Select(x => "- " + x).ToList() };
                parts.Insert(0, sp); json["summary"] = pts;
            // Top findings: the five largest measured costs of this run, in ms of a usual frame where it can be said so, each
            // with the part of this page that holds its evidence. The page to read first.
            {
                var tf = new List<Tuple<double, string, string>>(); Func<string, object> Jt = k => json.TryGetValue(k, out var v) ? v : null;
                Func<object, string, double> num = (o, k) => o is Dictionary<string, object> d && d.TryGetValue(k, out var v) && v != null && U.TryD(Convert.ToString(v, U.Inv), out var x) ? x : 0;
                double tfMs = num(Jt("frames"), "frametime_median_ms"), secs = tfMs > 0 ? num(Jt("frames"), "frames") * tfMs / 1000 : 0;
                if (Jt("frame_anatomy") is object[] fa) foreach (var p in fa.OfType<Dictionary<string, object>>()) { string n = Convert.ToString(p["part"]); double v = num(p, "ms"); if (n.StartsWith("Card: waits") || n.StartsWith("Finished frame") || v <= 0) continue; tf.Add(Tuple.Create(v, $"{n}: {v:0.0} ms of a {tfMs:0.0} ms frame", "Frame anatomy")); }
                if (Jt("stutter_causes") is object[] sc && tfMs > 0) foreach (var p in sc.OfType<Dictionary<string, object>>().Take(2)) { double lost = num(p, "lost_ms"), per = secs > 0 ? lost / (secs * 1000 / tfMs) : 0; if (lost > 0) tf.Add(Tuple.Create(per, $"Stutters ({p["cause"]}): {lost:0} ms lost in all, {per:0.00} ms a frame", "What the stutter time was spent on")); }
                if (Jt("waits_between_threads") is object[] twt) foreach (var p in twt.OfType<Dictionary<string, object>>().Take(2)) tf.Add(Tuple.Create(num(p, "ms_per_frame"), $"{p["thread"]} waits {num(p, "ms_per_frame"):0.0} ms a frame for {p["waits_for"]}", "Who the game's threads wait for"));
                if (Jt("whose_code") is object[] wc && tfMs > 0) { double cpuMs = (Jt("frame_anatomy") as object[])?.OfType<Dictionary<string, object>>().Where(p => Convert.ToString(p["part"]).StartsWith("CPU: the game")).Select(p => num(p, "ms")).FirstOrDefault() ?? 0; foreach (var p in wc.OfType<Dictionary<string, object>>().Where(p => !Convert.ToString(p["owner"]).StartsWith("The game's")).Take(3)) { double v = cpuMs * num(p, "pct_of_game_cpu") / 100; if (v > 0) tf.Add(Tuple.Create(v, $"{p["owner"]}: {num(p, "pct_of_game_cpu"):0}% of the CPU time, about {v:0.0} ms of the CPU side's {cpuMs:0.0} ms", "Whose code is it")); } }
                if (Jt("slowest_code") is object[] slc) foreach (var p in slc.OfType<Dictionary<string, object>>().Take(1)) tf.Add(Tuple.Create(tfMs * num(p, "pct_of_game_cpu") / 100, $"Function {p["function"]}: {num(p, "pct_of_game_cpu"):0.0}% of the game's CPU time", "Slowest code by name"));
                var ct2 = Jt("compiled_while_timed"); if (num(ct2, "seconds") >= 2) tf.Add(Tuple.Create(tfMs * num(ct2, "seconds") / Math.Max(1, num(ct2, "of_seconds")), $"Shaders compiled in {num(ct2, "seconds"):0} of the timed seconds", "Shaders compiled while timed"));
                var top5 = tf.OrderByDescending(t => t.Item1).Take(5).ToList();
                if (top5.Count >= 2)
                {
                    var p = new Part { Title = "Top findings", Text = "The largest measured costs of this run, the largest first. Each names the part of this page with its evidence. Costs overlap (the CPU side and the card work at the same time), so they do not add up to the frame.", Table = new[] { "| | Finding | Evidence under |", "|---|---|---|" }.Concat(top5.Select((t, i) => $"| {i + 1} | {t.Item2} | {t.Item3} |")).ToList() };
                    parts.Insert(0, p); json["top_findings"] = top5.Select(t => (object)new Dictionary<string, object> { ["finding"] = t.Item2, ["evidence"] = t.Item3 }).ToArray();
                }
            }
            }
            foreach (var p in parts) { p.Category = CategoryOf(p.Title); ChartSpec cs; if (p.Chart != null && specs.TryGetValue(p.Chart, out cs)) p.Spec = cs; }
            parts = Categories.SelectMany(c => parts.Where(p => p.Category == c)).ToList();
            json["categories"] = Categories.Where(c => parts.Any(p => p.Category == c)).Select(c => (object)new Dictionary<string, object>
            {
                ["category"] = c,
                ["parts"] = parts.Where(p => p.Category == c).Select(p =>
                {
                    var rows = p.Table.Where(l => l.StartsWith("|") && !l.StartsWith("|---")).Select(l => (object)l.Trim('|').Split('|').Select(x => (object)x.Trim()).ToList()).ToList();
                    return (object)new Dictionary<string, object> { ["title"] = p.Title, ["text"] = p.Text, ["chart"] = p.Chart ?? "", ["columns"] = rows.Count > 0 ? rows[0] : new List<object>(), ["rows"] = rows.Skip(1).ToList(), ["lines"] = p.Table.Where(l => !l.StartsWith("|") && l != "```").Select(x => (object)x).ToList() };
                }).ToList()
            }).ToList();
            var md = new List<string> { "# Analysis: " + Json.S(run, "build") + ", " + Json.S(run, "run"), "", "- Result: " + result, "" };
            if (!string.IsNullOrEmpty(Json.S(run, "reached"))) md.Insert(3, "- Got as far as: " + Json.S(run, "reached"));
            string lastCat = null;
            foreach (var p in parts) { if (p.Category != lastCat) { lastCat = p.Category; md.Add("# " + p.Category); md.Add(""); } md.Add("## " + p.Title); md.Add(""); if (p.Text != "") { md.Add(p.Text); md.Add(""); } if (p.Chart != null) { md.Add("Chart: " + p.Chart); md.Add(""); } if (p.Table.Count > 0) { md.AddRange(p.Table); md.Add(""); } }
            U.Write(F("analysis.md"), string.Join("\r\n", md) + "\r\n");
            RunExport.WriteIndex(F("analysis.json"), Json.Write(json));
            return parts;
        }
    }
}
