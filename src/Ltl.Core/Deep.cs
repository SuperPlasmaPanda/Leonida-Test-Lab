// Benchmark: what a run's own records say beyond fps, read from what is already recorded (PresentMon's every column,
// nvidia-smi once a second, the PC counters once a second, the game's log). Nothing here starts a tool or a game.
//   spikes and their likely cause (shader/pipeline work in the log, disk reads, hard page faults, memory spilling
//   out of the card, a GPU clock drop or throttle, driver time), a warm-up check, throttling, the game's spill into
//   shared GPU memory, latency, the display mode, CPU/GPU waits, smoothness, displayed vs presented frames, heat,
//   fps per watt, the PCIe link, streaming (disk, copy engine) and the DLSS files in the build's folder.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public class Spike { public int Index; public double T, Ms; public List<string> Causes = new List<string>(); public string Text => $"Spike {Ms:0} ms at {T:0.0} s" + (Causes.Count > 0 ? ": " + string.Join(", ", Causes) : ": no cause in the records"); }

    public class RunDeep
    {
        public List<Spike> Spikes = new List<Spike>();
        public int CompileEvents; public List<string> CompileLines = new List<string>();      // shader/pipeline work while timed (warm-up)
        public double? ThrottlePct; public string ThrottleWhy;                                    // % of timed seconds the card slowed itself
        public double? SharedMb, SharedPeakMb, DedicatedMb;                                       // the game's own GPU memory: in the card, and spilled to shared
        public double? LatencyMs; public string LatencyKind;                                     // PmLatency: input to screen, PC latency, else present to screen
        public string PresentMode, Tearing, Sync; public bool SlowMode; public string SlowWhy => PresentMode == "X11: Copy" ? "The X server copies every picture before it is shown: slower than passing it on (fullscreen, or a borderless window on top)." : null;                          // Composed flip is slower than Independent flip
        public double? CpuWaitMs, GpuWaitMs, CpuBusyMs, GpuBusyMs, FrameMs;
        public double? SmoothPct, AnimErrMs;                                                      // frames within ±10% of the median; animation error
        public double? DisplayedFps; public int Dropped; public double? GenPct, RealFps, UnknownTypePct;   // frame generation: generated share, real (app) fps                                          // what reached the screen; frames never shown
        public double? TempStart, TempEnd, PowerW, FpsPerWatt;
        public string PowerKind = "", Card = "";   // (board: the whole card; chip: the graphics chip alone, older AMD cards; Gpu.cs)
        public string Pcie; public bool PcieLow; public int PcieGen, PcieMax;
        public double? DiskMbS, DiskPeakMbS, CopyPct, DpcPct, HardFaults;
        public double?[] ClockSec = new double?[0], UseSec = new double?[0];                    // each second of the card's readings; null: none read that second
        public double Secs;
    }

    static class DeepView
    {
        // A number of one row; null: not there.
        internal static double? Dn(Dictionary<string, string> row, string c) => U.TryD(row.Get(c), out var d) ? d : (double?)null;
        internal static readonly Regex compileRx = new Regex(@"stall on draw|waited for its pipeline|pipelines? not made yet|shader translated|pipeline[s]? (?:made|compiled|built)|compil(?:ed|ing) (?:shader|pipeline)|draws dropped", RegexOptions.IgnoreCase);
        internal static readonly Dictionary<string, RunDeep> deepCache = new Dictionary<string, RunDeep>();

        internal static RunDeep DeepOf(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;
            lock (deepCache) if (deepCache.TryGetValue(label, out var c)) return c;
            if (Data.Defer?.Invoke(label) == true) return null;
            RunDeep d = null;
            try { d = BuildDeep(label); } catch { }
            if (Data.Done(label)) lock (deepCache) deepCache[label] = d;   // (kept once the run is finished and its results folder written: before that it is read again)
            return d;
        }

        internal static double? Pct(IEnumerable<double> v, double p) { var a = v.OrderBy(x => x).ToArray(); return a.Length == 0 ? (double?)null : a[(int)Math.Round((a.Length - 1) * p)]; }

        internal static RunDeep BuildDeep(string label)
        {
            var t = PmTable.Load(Lab.R(label + "-presentmon.csv")); if (t == null || t.Count < 30) return null;
            var d = new RunDeep(); var dir = Report.RunDir(label);
            // the frames as the chart draws them (MsBetweenPresents > 0), with their time from the start
            var rows = Enumerable.Range(0, t.Count).Where(i => (t.N(i, "MsBetweenPresents") ?? 0) > 0).ToList();
            var ms = rows.Select(i => t.N(i, "MsBetweenPresents").Value).ToArray(); double med = U.Median(ms);
            var at = new double[ms.Length]; double acc = 0; for (int i = 0; i < ms.Length; i++) { acc += ms[i] / 1000.0; at[i] = acc; }
            d.Secs = acc; d.FrameMs = med;

            // ---- per frame: display mode, latency, waits, smoothness, what reached the screen ----
            Func<string, string> most = c => t.Has(c) ? rows.Select(i => t.S(i, c)).Where(s => !string.IsNullOrEmpty(s) && s != "NA").GroupBy(s => s).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() : null;
            Func<string, List<double>> col = c => t.Has(c) ? rows.Select(i => t.N(i, c)).Where(v => v != null).Select(v => v.Value).ToList() : new List<double>();
            d.PresentMode = most("PresentMode"); d.Tearing = most("AllowsTearing"); d.Sync = most("SyncInterval");
            d.SlowMode = d.PresentMode != null && Regex.IsMatch(d.PresentMode, "Composed|Copy", RegexOptions.IgnoreCase);
            d.LatencyMs = PmLatency.Of(col, ms.Length, out d.LatencyKind);
            var cw = col("MsCPUWait"); var gw = col("MsGPUWait"); var cb = col("MsCPUBusy"); var gb = col("MsGPUBusy");
            if (cw.Count > 10) d.CpuWaitMs = U.Median(cw.ToArray()); if (gw.Count > 10) d.GpuWaitMs = U.Median(gw.ToArray());
            if (cb.Count > 10) d.CpuBusyMs = U.Median(cb.ToArray()); if (gb.Count > 10) d.GpuBusyMs = U.Median(gb.ToArray());
            d.SmoothPct = 100.0 * ms.Count(v => Math.Abs(v - med) <= med * 0.1) / ms.Length;
            var ae = col("MsAnimationError"); if (ae.Count > 10) d.AnimErrMs = U.Median(ae.Select(Math.Abs).ToArray());
            if (t.Has("MsBetweenDisplayChange"))
            {
                var shown = rows.Select(i => t.N(i, "MsBetweenDisplayChange")).ToList();
                d.Dropped = Enumerable.Range(0, shown.Count).Count(i => (shown[i] == null || shown[i] <= 0) && t.S(rows[i], "MsBetweenDisplayChange") != "");   // (empty: the Linux frame timer was not told)
                var ok = shown.Where(v => v > 0).Select(v => v.Value).ToArray(); if (ok.Length > 10) d.DisplayedFps = 1000 / U.Median(ok);
            }

            if (t.Has("FrameType"))
            {
                // (FrameGen: the same reading as the frame-generation check and the analysis; an unknown type is not generated)
                var ft = FrameGen.Classify(rows.Select(i => t.S(i, "FrameType")));
                // (real fps: the game's own frames, only when every frame shown has a known type; else the share not known)
                if (ft.Generated > 0 && ft.Typed > 0) { d.GenPct = ft.GeneratedPct; d.RealFps = FrameGen.RealFps(ft, rows.Count, d.Secs); d.UnknownTypePct = FrameGen.UnknownPct(ft, rows.Count); }
            }
            // ---- per second: PC counters and nvidia-smi ----
            var tel = U.Csv(Lab.R(label + "-telemetry.csv")); if (tel.Count == 0 && dir != null) tel = U.Csv(Path.Combine(dir, "pc-activity.csv"));
            Func<int, string, double?> T = (s, c) => s >= 0 && s < tel.Count ? Dn(tel[s], c) : null;
            Func<string, List<double>> tc = c => tel.Select(x => Dn(x, c)).Where(v => v != null).Select(v => v.Value).ToList();
            var disk = tc("game_disk_read_mb_s"); if (disk.Count > 0) { d.DiskMbS = U.Median(disk.ToArray()); d.DiskPeakMbS = disk.Max(); }
            var copy = tc("gpu_copy_pct"); if (copy.Count > 0) d.CopyPct = U.Median(copy.ToArray());
            var dpc = tel.Select(x => (Dn(x, "cpu_dpc_pct") ?? 0) + (Dn(x, "cpu_interrupt_pct") ?? 0)).ToList(); if (tel.Count > 0) d.DpcPct = dpc.Average();
            var hf = tc("hard_page_faults_per_s"); if (hf.Count > 0) d.HardFaults = U.Median(hf.ToArray());
            var sh = tc("game_shared_gpu_mb"); if (sh.Count > 0) { d.SharedMb = U.Median(sh.ToArray()); d.SharedPeakMb = sh.Max(); }
            var ded = tc("game_vram_mb"); if (ded.Count > 0) d.DedicatedMb = U.Median(ded.ToArray());
            double diskMed = disk.Count > 0 ? U.Median(disk.ToArray()) : 0, hfMed = hf.Count > 0 ? U.Median(hf.ToArray()) : 0;

            var nvPath = Data.CardCsv(label, dir);
            var nvRows = NvRows(nvPath);
            Func<string, List<double>> nc = c => nvRows.Select(r => NvNum(r, c)).Where(v => v != null).Select(v => v.Value).ToList();
            // (each reading stays with its own row and second, CardSeconds: a reading that could not be read is left out
            // of that second only, never moving later readings onto earlier seconds)
            var nvAt = CardSeconds.RowTimes(nvRows);
            var clkCol = nc("clocks.current.graphics").Count > 0 ? "clocks.current.graphics" : "clocks.gr"; var clk = nc(clkCol);
            Func<string, Func<IEnumerable<double>, double>, double?[]> perSec = (c, f) => CardSeconds.PerSecond(nvRows.Select(r => NvNum(r, c)).ToList(), nvAt, f);
            d.ClockSec = perSec(clkCol, v => v.Average()); d.UseSec = perSec("utilization.gpu", v => v.Average());
            var clkLow = perSec(clkCol, v => v.Min());
            var temp = nc("temperature.gpu"); if (temp.Count >= 4) { d.TempStart = temp.Take(3).Average(); d.TempEnd = temp.Skip(temp.Count - 3).Average(); }
            var pw = nc("power.draw"); if (pw.Count > 0) { d.PowerW = U.Median(pw.ToArray()); if (d.PowerW > 1 && med > 0) d.FpsPerWatt = 1000 / med / d.PowerW; }
            d.PowerKind = nvRows.Select(r => NvStr(r, "power.kind")).FirstOrDefault(x => x != null && x != "[N/A]") ?? (pw.Count > 0 ? "board" : "");   // (nvidia-smi: the whole card)
            d.Card = nvRows.Select(r => NvStr(r, "card")).FirstOrDefault(x => x != null && x != "[N/A]") ?? (Regex.Match(U.Read(Lab.R(label + "-gpu-card.txt")), @"(?m)^name=(.*)$").Groups[1].Value.Trim());
            var thr = nvRows.Select(r => NvStr(r, "clocks_event_reasons.active") ?? NvStr(r, "clocks_throttle_reasons.active")).ToList();
            // (the throttle reasons of each second: every row of that second whose time is known, grouped once)
            var nvBySec = CardSeconds.RowsBySecond(nvAt);
            Func<int, IEnumerable<string>> thrAt = s => s < 0 || s >= nvBySec.Length || nvBySec[s] == null ? Enumerable.Empty<string>() : nvBySec[s].Where(k => k < thr.Count && thr[k] != null).Select(k => thr[k]);
            var whys = new List<string>();
            if (thr.Any(x => x != null))
            {
                int slowed = 0; var count = new Dictionary<string, int>();
                foreach (var x in thr.Where(x => x != null))
                {
                    if (!long.TryParse(x.Replace("0x", ""), NumberStyles.HexNumber, U.Inv, out var bits)) continue;
                    var r = ThrottleNames(bits); if (r.Count > 0) slowed++; foreach (var n in r) count[n] = (count.TryGetValue(n, out var k) ? k : 0) + 1;
                }
                d.ThrottlePct = 100.0 * slowed / Math.Max(1, thr.Count(x => x != null));
                d.ThrottleWhy = string.Join(", ", count.OrderByDescending(kv => kv.Value).Select(kv => kv.Key));
            }
            var gen = nc("pcie.link.gen.current"); var wid = nc("pcie.link.width.current"); var gmax = nc("pcie.link.gen.max"); var wmax = nc("pcie.link.width.max");
            if (gen.Count > 0)
            {
                d.PcieGen = (int)gen.Max(); d.PcieMax = gmax.Count > 0 ? (int)gmax.Max() : 0; int w = wid.Count > 0 ? (int)wid.Max() : 0, wm = wmax.Count > 0 ? (int)wmax.Max() : 0;
                d.Pcie = $"Gen {d.PcieGen}" + (w > 0 ? $" x{w}" : ""); d.PcieLow = (d.PcieMax > 0 && d.PcieGen < d.PcieMax) || (wm > 0 && w < wm);
            }

            // ---- the game's log: shader/pipeline work and when, against the timed start ----
            var logEv = new List<Tuple<double, string>>();
            DateTime startUtc = DateTime.MinValue;
            var timed = U.Lines(Lab.R(label + "-timed.txt")); foreach (var l in timed) if (l.StartsWith("start_utc=") && DateTime.TryParse(l.Substring(10), U.Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var su)) startUtc = su;
            var gl = dir != null ? Path.Combine(dir, "game-log.txt") : null;
            if (startUtc != DateTime.MinValue && gl != null && File.Exists(gl))
                foreach (var l in File.ReadLines(gl))
                {
                    if (l.Length < 28 || l[4] != '-' || !compileRx.IsMatch(l)) continue;
                    var sp = l.IndexOf(' '); if (sp < 0 || !DateTime.TryParse(l.Substring(0, sp), U.Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var lt)) continue;
                    if (!(FlightTrim.Flown(timed, (lt - startUtc).TotalSeconds) is double s) || s < -1 || s > d.Secs + 1) continue;
                    logEv.Add(Tuple.Create(s, Regex.Replace(l.Substring(sp).Trim(), @"^(INFO|WARN|DEBUG|ERROR)\s+\S+:\s*", "")));
                }
            var evAt = logEv.Select(e => e.Item1).OrderBy(x => x).ToArray();   // (sorted once: each spike counts its events by two binary searches)
            d.CompileEvents = logEv.Count; d.CompileLines = logEv.Take(8).Select(e => $"{e.Item1:0.0} s: {e.Item2}").ToList();

            // ---- spikes (over 2× the median, as the chart's dots) and what was going on then ----
            double clkMed = clk.Count > 0 ? U.Median(clk.ToArray()) : 0;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i] <= 2 * med) continue;
                var s = new Spike { Index = i, T = at[i], Ms = ms[i] }; int sec = (int)Math.Floor(at[i]);
                int ev = CardSeconds.Within(evAt, at[i], 1.5);
                if (ev > 0) s.Causes.Add(ev == 1 ? "shader/pipeline work in the log" : $"{ev} shader/pipeline lines in the log");
                var dr = new[] { sec - 1, sec, sec + 1 }.Select(k => T(k, "game_disk_read_mb_s")).Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Max();
                if (dr >= 20 && dr > diskMed * 2) s.Causes.Add($"disk reads {dr:0} MB/s");
                var hfv = new[] { sec - 1, sec, sec + 1 }.Select(k => T(k, "hard_page_faults_per_s")).Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Max();
                if (hfv >= 100 && hfv > hfMed * 3) s.Causes.Add($"{hfv:0} hard page faults/s (memory read back from disk)");
                var s0 = T(sec - 1, "game_shared_gpu_mb"); var s1 = T(sec + 1, "game_shared_gpu_mb") ?? T(sec, "game_shared_gpu_mb");
                if (s0 != null && s1 != null && s1 - s0 > 64) s.Causes.Add($"shared GPU memory up {s1 - s0:0} MB (spilling out of the card)");
                if (clkMed > 0 && sec >= 0 && sec < clkLow.Length && clkLow[sec] < clkMed * 0.85) s.Causes.Add($"GPU clock down to {clkLow[sec]:0} MHz");
                var tn = thrAt(sec).SelectMany(x => long.TryParse(x.Replace("0x", ""), NumberStyles.HexNumber, U.Inv, out var tb) ? ThrottleNames(tb) : new List<string>()).Distinct().ToList();
                if (tn.Count > 0) s.Causes.Add("the card throttled (" + string.Join(", ", tn) + ")");
                var dp = (T(sec, "cpu_dpc_pct") ?? 0) + (T(sec, "cpu_interrupt_pct") ?? 0); if (dp >= 3) s.Causes.Add($"driver time {dp:0.0}% (DPC/interrupts)");
                var cpuW = t.N(rows[i], "MsCPUBusy"); var gpuB = t.N(rows[i], "MsGPUBusy");
                if (s.Causes.Count == 0 && cpuW != null && gpuB != null) s.Causes.Add(cpuW > gpuB ? $"nothing outside the game; its CPU side took {cpuW:0} ms" : $"nothing outside the game; the card was busy {gpuB:0} ms");
                d.Spikes.Add(s);
            }
            return d;
        }

        internal static List<string> ThrottleNames(long b)
        {
            var o = new List<string>();
            if ((b & 0x4) != 0) o.Add("power limit"); if ((b & 0x8) != 0) o.Add("hardware slowdown"); if ((b & 0x20) != 0) o.Add("driver thermal limit");
            if ((b & 0x40) != 0) o.Add("hardware thermal limit"); if ((b & 0x80) != 0) o.Add("power brake");
            return o;
        }
        internal static List<Dictionary<string, string>> NvRows(string path)
        {
            var o = new List<Dictionary<string, string>>(); if (path == null || !File.Exists(path)) return o;
            var lines = U.Lines(path); if (lines.Length < 2) return o;
            var head = lines[0].Split(',').Select(h => Regex.Replace(h.Trim(), @"\s*\[.*\]$", "")).ToArray();
            foreach (var l in lines.Skip(1)) { var p = l.Split(','); if (p.Length < 2) continue; var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); for (int i = 0; i < head.Length && i < p.Length; i++) r[head[i]] = p[i].Trim(); o.Add(r); }
            return o;
        }
        internal static string NvStr(Dictionary<string, string> r, string c) => r.TryGetValue(c, out var v) && v != "" && !v.StartsWith("[") ? v : null;
        internal static double? NvNum(Dictionary<string, string> r, string c) => NvStr(r, c) is string s && U.TryD(s, out var v) ? v : (double?)null;

        // ---------- the DLSS files in the build's folder (their file versions) ----------
        internal static readonly Dictionary<string, Dictionary<string, string>> dlssCache = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        internal static Dictionary<string, string> DlssOf(string label)
        {
            var o = new Dictionary<string, string>(); string root = null;
            try { var dir = Report.RunDir(label); var rj = dir == null ? null : Path.Combine(dir, "run.json"); if (rj != null && File.Exists(rj)) { var j = Json.Parse(U.Read(rj)); root = Json.At(j, "source") as string; if (!Directory.Exists(root)) root = Path.GetDirectoryName(Json.At(j, "exe") as string ?? ""); } } catch { }
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return o;
            lock (dlssCache) if (dlssCache.TryGetValue(root, out var c)) return c;
            try
            {
                foreach (var f in SafeFind(root, "nvngx_dlss*.dll", 3))
                {
                    var n = Path.GetFileNameWithoutExtension(f).ToLowerInvariant(); var kind = n.EndsWith("dlssd") ? "DLSS RR" : n.EndsWith("dlssg") ? "Frame gen" : n.EndsWith("dlss") ? "DLSS" : null; if (kind == null || o.ContainsKey(kind)) continue;
                    var v = FileVersionInfo.GetVersionInfo(f); o[kind] = $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}" + (v.FilePrivatePart > 0 ? "." + v.FilePrivatePart : "");
                }
            }
            catch { }
            lock (dlssCache) dlssCache[root] = o;
            return o;
        }
        internal static IEnumerable<string> SafeFind(string dir, string pat, int depth)
        {
            string[] here = new string[0], subs = new string[0];
            try { here = Directory.GetFiles(dir, pat); } catch { }
            foreach (var f in here) yield return f;
            if (depth <= 0) yield break;
            try { subs = Directory.GetDirectories(dir); } catch { }
            foreach (var s in subs) foreach (var f in SafeFind(s, pat, depth - 1)) yield return f;
        }
    }
}
