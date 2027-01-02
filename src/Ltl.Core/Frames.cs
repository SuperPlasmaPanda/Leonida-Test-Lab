// A run's frames (PresentMon's file), its statistics, the PC's activity, and the frame breakdown
// (frames.md, frametimes.png, pc-activity.png).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Ltl
{
    // PresentMon's CSV, column by column.
    public class PmTable
    {
        public string[] Names = new string[0];
        public List<string[]> Rows = new List<string[]>();
        Dictionary<string, int> idx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public static PmTable Load(string path)
        {
            if (!File.Exists(path)) return null;
            var t = new PmTable();
            var rows = U.CsvRows(U.Read(path));
            if (rows.Count == 0) return t;
            t.Names = rows[0].Select(h => h.Trim('﻿').Trim()).ToArray();
            for (int i = 0; i < t.Names.Length; i++) if (!t.idx.ContainsKey(t.Names[i])) t.idx[t.Names[i]] = i;
            t.Rows = rows.Skip(1).Where(r => r.Length > 1).ToList();
            return t;
        }
        public bool Has(string c) => idx.ContainsKey(c);
        public PmTable Part(Func<int, bool> rows) => new PmTable { Names = Names, idx = idx, Rows = Rows.Where((r, i) => rows(i)).ToList() };
        public string S(int row, string c) { if (!idx.TryGetValue(c, out var i)) return null; var r = Rows[row]; return i < r.Length ? r[i] : null; }
        public double? N(int row, string c) { var s = S(row, c); return s != null && U.TryD(s, out var v) ? v : (double?)null; }
        public int Count => Rows.Count;
        static readonly string[] TimeCols = { "CPUStartTimeInMs", "TimeInMs", "CPUStartTime", "TimeInSeconds" };
        // Before GameTechDev/PresentMon#737, --qpc_time_ms wrote relative milliseconds under TimeInSeconds.
        // The accompanying absolute CPU clock identifies this layout. Older CSVs without it really use seconds.
        internal const string QpcMs = "CPUStartQPCTimeInMs";
        internal static bool TimeInSecondsIsMs(IEnumerable<string> header) => header.Contains(QpcMs, StringComparer.OrdinalIgnoreCase);
        // A time column with at least one time in it: without one there is no timeline (no second by second), and Times()
        // gives every frame 0.
        public bool HasTimes => TimeCol is string tc && HasTime(tc);
        // (the first of them that has a time in it: a column can be there and be empty)
        bool HasTime(string tc) => Enumerable.Range(0, Count).Any(i => Exact(S(i, tc)) != null);
        string TimeCol => TimeCols.Where(Has).FirstOrDefault(HasTime) ?? TimeCols.FirstOrDefault(Has);
        // A time as written in the file, kept exact (decimal, not double): 1025.003 - 25.003 is then exactly 1000 ms. In
        // double both are a hair off and the difference is 999.99999999999989 ms, which put a frame at exactly one second
        // from the first into second 0 for about a quarter of capture starts (issue #27). Missing, NA, NaN, below zero or
        // a start time that wrapped (1.8e15 ms) is null.
        static decimal? Exact(string s) => s != null && decimal.TryParse(s.Trim(), NumberStyles.Float, U.Inv, out var v) && v >= 0 && v <= 100000000000m ? v : (decimal?)null;
        // Seconds from the first frame, for each frame (PresentMon 2.6: ms, older: s).
        public double[] Times()
        {
            var tc = TimeCol;
            var t = new double[Count];
            if (tc == null) return t;
            // (the first frame's time is taken off exactly, in the file's own unit and precision, before turning ms into
            // seconds; only the result becomes a double)
            decimal scale = tc.EndsWith("Ms") || (tc == "TimeInSeconds" && TimeInSecondsIsMs(Names)) ? 0.001m : 1m;
            // A time taken as missing (Exact) between two good rows is filled in once, in a straight line between them by
            // row distance, so the times stay in order; rows before the first or after the last good one carry on at the
            // pace of their two nearest good rows.
            var raw = new decimal?[Count];
            for (int i = 0; i < Count; i++) raw[i] = Exact(S(i, tc));
            // (a timer stopped in the middle of its last row's time: "4" of "4123.5" is no time, and moved every second of the run)
            if (Count > 0 && idx[tc] < Names.Length - 1 && Rows[Count - 1].Length == idx[tc] + 1) raw[Count - 1] = null;
            var good = Enumerable.Range(0, Count).Where(i => raw[i] != null).ToArray(); if (good.Length == 0) return t;
            Func<int, int, decimal> pace = (a, b) => (raw[b].Value - raw[a].Value) / (b - a);
            decimal head = good.Length > 1 ? pace(good[0], good[1]) : 0, tail = good.Length > 1 ? pace(good[good.Length - 2], good[good.Length - 1]) : 0;
            for (int i = 0; i < good[0]; i++) raw[i] = raw[good[0]].Value - head * (good[0] - i);
            for (int k = 0; k + 1 < good.Length; k++) for (int i = good[k] + 1; i < good[k + 1]; i++) raw[i] = raw[good[k]].Value + pace(good[k], good[k + 1]) * (i - good[k]);
            for (int i = good[good.Length - 1] + 1; i < Count; i++) raw[i] = raw[good[good.Length - 1]].Value + tail * (i - good[good.Length - 1]);
            decimal first = raw.Min(v => v.Value);
            for (int i = 0; i < Count; i++) t[i] = (double)((raw[i].Value - first) * scale);
            return t;
        }
    }

    public static class PerSecond
    {
        // Frames shown in each whole second from the first frame: index = the second. A second with no frame at all (the
        // game froze) is a 0 in its place, so the seconds after it are not moved earlier.
        public static int[] Count(double[] times)
        {
            if (times == null || times.Length == 0) return new int[0];
            var o = new int[(int)Math.Floor(times.Max()) + 1];
            foreach (var x in times) if (x >= 0) o[(int)Math.Floor(x)]++;
            return o;
        }
        // The same for whole seconds only (the last, cut-off second is left out): what "fps second by second" and the worst
        // second are read from. A second with no frame stays a 0: a freeze is the worst second, never skipped.
        public static string Words(int[] whole) => whole.Length == 0 ? "" : $"Best second {whole.Max()} fps, worst second {whole.Min()} fps (frames shown in each whole second)." +
            (whole.Count(n => n == 0) is int z && z > 0 ? $" {z} second{(z == 1 ? "" : "s")} with no frame at all: the game froze." : "");
        public static int[] Whole(double[] times)
        {
            if (times == null || times.Length == 0) return new int[0];
            var all = Count(times); int n = (int)Math.Floor(times.Max());
            return all.Take(n).ToArray();
        }
    }

    public class Telemetry
    {
        public List<Dictionary<string, string>> T = new List<Dictionary<string, string>>();
        public List<Dictionary<string, string>> N = new List<Dictionary<string, string>>();
        public List<string> TCols = new List<string>(), NCols = new List<string>();
        public static Telemetry Load(string tcsv, string ncsv)
        {
            var r = new Telemetry();
            if (File.Exists(tcsv)) { var rows = U.CsvRows(U.Read(tcsv)); if (rows.Count > 0) { r.TCols = rows[0].Select(x => x.Trim('﻿').Trim()).ToList(); r.T = U.Csv(tcsv); } }
            if (File.Exists(ncsv))
            {
                var raw = U.Lines(ncsv).Where(l => l.Trim().Length > 0).ToList();
                if (raw.Count > 1)
                {
                    var h = raw[0].Split(',').Select(x => System.Text.RegularExpressions.Regex.Replace(x.Trim(), @"\s*\[.*\]$", "")).ToArray();
                    r.NCols = h.ToList();
                    foreach (var l in raw.Skip(1)) { var v = l.Split(','); var o = new Dictionary<string, string>(); for (int i = 0; i < h.Length && i < v.Length; i++) o[h[i]] = v[i].Trim(); r.N.Add(o); }
                }
            }
            return r;
        }

        // The nvidia-smi row for second s of the run: the first row whose time (CardSeconds.RowTimes: by timestamp, from
        // the first row; rows come every second, or 10 times a second with DEEP=1) is at s or later. A row whose time is
        // not known is never picked; row s when the file has no timestamps at all.
        double[] nTimes;
        public Dictionary<string, string> NAt(int s)
        {
            if (N.Count == 0) return null;
            var at = nTimes ?? (nTimes = CardSeconds.RowTimes(N));
            for (int k = 0; k < N.Count; k++) if (at[k] >= 0 && at[k] >= s) return N[k];
            return null;
        }
    }

    public static class Frames
    {
        public static double? Pct(double[] sorted, double q) => sorted == null || sorted.Length == 0 ? (double?)null : sorted[Math.Min(sorted.Length - 1, (int)Math.Floor(sorted.Length * q))];
        const double RoomyMb = 4096;   // (free RAM with which no game is short of it)
        // The likely cause of one long frame, from that second of pc-activity.csv against the run's usual second. The first
        // that fits: shaders compiled (the game wrote to disk, its shader caches too where they are known), video memory spilling
        // into shared memory, memory paged in from disk (with RAM to spare: files of the game), loading from disk, a drive kept busy, else whichever of CPU and card was busier.
        public static string StutterCause(double? cpuMs, double? gpuMs, double write, double read, double usualRead, double pagesIn, double usualPagesIn, double sharedGrowthMb, double shader = -1, double ramFreeMb = -1, double diskBusy = -1, double usualDiskBusy = 0)
        {
            // (any shader file made in that second: one pipeline is enough for one long frame)
            if (write >= GameWatch.CompileWrite && shader != 0) return "shaders compiled";
            if (sharedGrowthMb >= 100) return "video memory full";
            if (pagesIn >= 500 && pagesIn >= 3 * usualPagesIn) return ramFreeMb >= RoomyMb ? "loading from disk" : "memory paged in";   // (Windows counts a game's own files here too, those it reads as memory)
            if (read >= 50 && read >= 3 * usualRead) return "loading from disk";
            if (cpuMs > gpuMs && diskBusy >= 30 && diskBusy >= 3 * usualDiskBusy) return "a busy drive";   // (a thread that waits for the drive counts as a busy CPU)
            return cpuMs == null || gpuMs == null ? "unknown" : cpuMs >= gpuMs ? "CPU spike" : "graphics card";
        }
        // Whether the game's window was covered or the screen off while timed: over half the frames never reached the screen, and those that
        // did came a few a second at most (a hidden window is drawn about once a second). A game that only makes more frames than the screen
        // can show has them come at the screen's own beat. Covered: the frame rate is still the game's, but long gaps in the recording are
        // not real stutters. (Results from before shown_per_s was kept: by the share alone.)
        public static bool Covered(object stats) => stats != null && U.D(Json.S(stats, "never_shown_pct")) >= 50 && !(Json.N(stats, "shown_per_s") >= 10);
        // Seconds of the timed part in which the game drew on but the screen took next to none of it (under 10 of 20 or more a
        // second): the screen went off, or the window was hidden. A frame nobody told of counts as not shown here; a file in
        // which no frame is told of at all says nothing (0).
        public static int UnseenS(PmTable t, string shown)
        {
            var made = new Dictionary<int, int>(); var seen = new Dictionary<int, int>(); double at = 0; bool told = false;
            for (int i = 0; i < t.Count; i++)
            {
                at += t.N(i, "MsBetweenPresents") ?? 0; int s = (int)(at / 1000); made[s] = made.TryGetValue(s, out var m) ? m + 1 : 1;
                if (t.N(i, shown) != null) { told = true; seen[s] = seen.TryGetValue(s, out var k) ? k + 1 : 1; }
            }
            return told ? made.Count(x => x.Value >= 20 && (seen.TryGetValue(x.Key, out var k) ? k : 0) < 10) : 0;
        }
        public static string Unseen(object stats) => Json.N(stats, "unseen_s") is double s && s >= 3 ? $"the screen showed next to none of the game's frames for {s:0} s while timed (it was off, or the game was hidden): run it again with the screen on" : null;
        // What held the fps down in one run, and the numbers that say so: { verdict, evidence }. The first that fits.
        // cardFull: false when the card is known to have had room (shared memory then grew for data on its way to the card).
        // col gives a column of pc-activity.csv (one value a second); thread is the game's busiest thread.
        public static string[] Bottleneck(Dictionary<string, object> fr, Func<string, double[]> col, string thread, double threadPct, bool cardFull = true)
        {
            Func<string, double> n = k => fr != null && fr.ContainsKey(k) && fr[k] != null && U.TryD(Convert.ToString(fr[k], U.Inv), out var d) ? d : double.NaN;
            Func<double[], double> mid = v => v.Length == 0 ? double.NaN : v.OrderBy(x => x).ElementAt(v.Length / 2);
            double ft = n("frametime_median_ms"), cpu = n("cpu_busy_ms_median"), gpu = n("gpu_busy_ms_median"), g3 = mid(col("gpu_3d_pct"));
            var write = col("game_disk_write_mb_s"); var shared = col("game_shared_gpu_mb");
            var shader = col("game_shader_write_mb_s"); double compiling = write.Length == 0 ? 0 : 100.0 * write.Where((w, i) => GameWatch.Making(w, shader.Length == write.Length ? shader[i] : -1)).Count() / write.Length, spilled = shared.Length > 1 ? shared.Max() - shared[0] : 0;
            string split = double.IsNaN(cpu) || double.IsNaN(gpu) ? "" : $"CPU busy {cpu:0.0} ms and card busy {gpu:0.0} ms of a {ft:0.0} ms frame", card = double.IsNaN(g3) ? "" : $"card 3D use {g3:0}%";
            string ev = string.Join(", ", new[] { split, card }.Where(x => x != ""));
            if (compiling >= 20) return new[] { "Shaders still being compiled", $"the game wrote to disk in {compiling:0}% of the timed seconds (a warmed-up game writes nothing, unless this build writes a log all the time). The fps is below the build's real speed. {ev}" };
            if (spilled >= 300 && cardFull) return new[] { "Video memory full", $"{spilled:0} MB went over into shared (slow) memory while timed. {ev}" };
            if (double.IsNaN(cpu) || double.IsNaN(gpu)) return double.IsNaN(g3) ? null : new[] { g3 >= 93 ? "The graphics card" : g3 < 70 ? "The CPU" : "Not clear", ev + " (no per-frame CPU and card times in this run)" };
            double wait = n("gpu_wait_ms_median"); var by = LimitOf(fr);
            if (by == "GPU") return new[] { "The graphics card", ev + (double.IsNaN(wait) ? "" : $", the card waited {wait:0.0} ms a frame for the CPU") };
            if (by == "CPU") return new[] { threadPct >= 80 ? "The CPU, one thread" : "The CPU, work on many threads", ev + (thread != null ? $", busiest thread {thread} at {threadPct:0}% of one core" : "") };
            return new[] { by == "cap" ? "A frame limit" : "The CPU and the card about equally", ev };
        }
        public static string F1(double? v) => v == null ? "" : v.Value.ToString("0.0", U.Inv);
        public static string F2(double? v) => v == null ? "" : v.Value.ToString("0.00", U.Inv);

        // The frames of a stutter: over twice the usual frame and at least 8 ms over it, where the usual frame is the middle one
        // of the 60 before it (the overlay's rule). Judged against its own moment, a heavier street is not one stutter after
        // another, and a game that settles at a slower pace is one stutter: after 30 frames the slower pace is the usual one.
        // ms: the frame times in order (0: not told).
        // The same for a run through several places (FlightPlaces): each frame against those of its own place.
        internal static bool[] Slow(double[] ms, IList<object> places)
        {
            var all = new bool[ms.Length]; foreach (var p in FlightPlaces.Ranges(ms, places)) Slow(ms.Skip(p.From).Take(p.To - p.From).ToArray()).CopyTo(all, p.From);
            return all;
        }
        public static bool[] Slow(double[] ms)
        {
            const int window = 60; var slow = new bool[ms.Length]; var before = new Queue<double>(ms.Where(v => v > 0).Take(window));
            int seen = 0;
            for (int i = 0; i < ms.Length; i++)
            {
                if (!(ms[i] > 0)) continue;
                var near = before.ToArray(); Array.Sort(near); double usual = near[near.Length / 2];
                slow[i] = ms[i] > 2 * usual && ms[i] >= usual + 8;
                if (++seen <= window) continue;   // (the first 60 frames are judged against each other)
                before.Enqueue(ms[i]); before.Dequeue();
            }
            return slow;
        }
        // Stutters as a player sees them: slow frames right behind each other are one.
        public static int Hitches(bool[] slow) => Enumerable.Range(0, slow.Length).Count(i => slow[i] && (i == 0 || !slow[i - 1]));
        // The stutters of a run's kept numbers. (Older runs kept only the frames over twice the whole run's median.)
        public static double? Stutters(object stats) => U.TryD(Json.S(stats, "hitches") ?? Json.S(stats, "stutters"), out var n) ? n : (double?)null;

        // The 0.1% low of fewer frames than this is one single frame: not a number to show. Taken out of a run's numbers (older
        // runs kept it), so everything that shows it has a dash there.
        public const int FramesForLow01 = 1000;
        public static void DropThinLow01(object stats)
        {
            if (stats is Dictionary<string, object> d && U.TryD(Json.S(d, "frames"), out var n) && n < FramesForLow01) d.Remove("fps_01pct_low");
        }

        // Every number worth having from PresentMon's file (the keys are those of run.json).
        public static Dictionary<string, object> Stats(string csv) => Stats(PmTable.Load(csv));
        public static Dictionary<string, object> Stats(PmTable t)
        {
            if (t == null) return null;
            var inOrder = Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).Where(v => v > 0).ToArray();
            var ms = inOrder.OrderBy(v => v).ToArray();
            if (ms.Length < 30) return null;
            int n = ms.Length; double sum = ms.Sum();
            Func<double, double> pick = q => ms[Math.Min(n - 1, (int)Math.Floor(n * q))];
            double med = pick(0.5);
            var st = new Dictionary<string, object>();
            st["frames"] = n; st["seconds"] = Math.Round(sum / 1000, 1);
            st["fps_median"] = Math.Round(1000 / med, 2); st["fps_average"] = Math.Round(n * 1000 / sum, 2);
            st["fps_1pct_low"] = Math.Round(1000 / pick(0.99), 2); if (n >= FramesForLow01) st["fps_01pct_low"] = Math.Round(1000 / pick(0.999), 2);
            st["frametime_median_ms"] = Math.Round(med, 2); st["frametime_p95_ms"] = Math.Round(pick(0.95), 2); st["frametime_p99_ms"] = Math.Round(pick(0.99), 2);
            st["frametime_max_ms"] = Math.Round(ms[n - 1], 2);
            // (the average of the slowest 1% of frames: one long freeze pulls it down, and the 1% low above does not see it)
            int worst = (int)Math.Ceiling(n / 100.0); st["fps_slowest_1pct"] = Math.Round(1000 / ms.Skip(n - worst).Average(), 2);
            st["stutters"] = ms.Count(v => v > 2 * med);   // (kept as it was for older runs and the community board; what is shown is hitches)
            st["hitches"] = Hitches(Slow(inOrder));
            foreach (var over in new[] { 50, 100, 250 }) st[$"frames_over_{over}ms"] = ms.Count(v => v > over);
            // (frames that were never put on the screen: the game made more than the screen can show, or its window was covered: see Covered)
            var untilShown = t.Has("MsUntilDisplayed") ? "MsUntilDisplayed" : t.Has("MsUntilTaken") ? "MsUntilTaken" : null;
            if (untilShown != null)
            {
                st["never_shown_pct"] = Math.Round(100.0 * Enumerable.Range(0, t.Count).Count(i => t.N(i, untilShown) == null && t.S(i, untilShown) != "") / Math.Max(1, t.Count), 1);
                st["shown_per_s"] = Math.Round(Enumerable.Range(0, t.Count).Count(i => t.N(i, untilShown) != null) / Math.Max(0.001, ms.Sum() / 1000), 1);
                st["unseen_s"] = (double)UnseenS(t, untilShown);
                var waits = Enumerable.Range(0, t.Count).Select(i => t.N(i, untilShown)).Where(v => v != null).Select(v => v.Value).OrderBy(v => v).ToArray(); if (waits.Length > 0) st["until_shown_ms_median"] = Math.Round(waits[waits.Length / 2], 2);
            }
            var cols = new[] { new[] { "MsCPUBusy", "cpu_busy_ms_median" }, new[] { "MsCPUWait", "cpu_wait_ms_median" }, new[] { "MsGPUBusy", "gpu_busy_ms_median" }, new[] { "MsGPUWait", "gpu_wait_ms_median" }, new[] { "MsGPULatency", "gpu_latency_ms_median" } };
            foreach (var c in cols)
            {
                if (!t.Has(c[0])) continue;
                var vals = Enumerable.Range(0, t.Count).Select(i => t.N(i, c[0])).Where(v => v != null).Select(v => v.Value).OrderBy(v => v).ToArray();
                if (vals.Length > 0) st[c[1]] = Math.Round(vals[vals.Length / 2], 2);
            }
            if (t.Has("PresentMode")) { var g = Enumerable.Range(0, t.Count).GroupBy(i => t.S(i, "PresentMode")).OrderByDescending(x => x.Count()).FirstOrDefault(); if (g != null) st["present_mode"] = g.Key; }
            LimitedBy(st); return st;
        }
        // What the game's program took of the processor for one frame, all its threads added up (cpu_total_ms): its use over the timed seconds
        // (pc-activity.csv) by the frames made in them. Worked out from the once-a-second readings every run has anyway, so older runs have it
        // too. Not to be mixed up with CPU busy, the time of the drawing thread alone. Left out where the readings are not those of the timed
        // seconds: a tenth missing, or a tenth too many (not cut to the flight).
        internal static void CpuTotal(Dictionary<string, object> st, IEnumerable<Dictionary<string, string>> activity)
        {
            if (st == null || st.ContainsKey("cpu_total_ms") || !(Json.N(st, "seconds") is double s && s > 0) || !(Json.N(st, "frames") is double n && n > 0)) return;
            var use = activity.Select(r => U.TryD(r.Get("game_cpu_pct_of_one_core"), out var v) ? v : (double?)null).Where(v => v != null).ToList();   // (% of one core: 100 is 1000 ms a second)
            if (use.Count > 0 && use.Count >= 0.9 * s && use.Count <= 1.1 * s + 2) st["cpu_total_ms"] = Math.Round(use.Average().Value * 10 * s / n, 1);
        }
        public const string CpuTotalSays = "CPU work for one frame, all threads of the game added up. Lower means the build needs less CPU.\nCompare it only between tests on the same PC. Threads that wait by spinning, and shaders made during the test, count as work. A helper program of the build doesn't count.";
        internal static void LimitedBy(Dictionary<string, object> st) { if (LimitOf(st) is string by) st["limited_by"] = by; }
        // What holds the frame rate back, the one rule for every page, the overlay, the leaderboard and the website (limitedBy in
        // tools/report-relay/results.js and site/index.html, same numbers): how much of each frame the card is busy. The two busy times
        // are not compared with each other: a game's CPU time runs from one Present to the next, so it fills most of the frame also
        // where the card is the limit.
        //   GPU   the card is busy 95% of the frame or more, or 80% where the CPU is not
        //   CPU   the card is busy under 80% of it, and the CPU is not
        //   both  between those
        //   cap   neither is busy 80% of it: a frame limit
        public const double CardFull = 0.95, Loose = 0.8;
        public static string Limit(double? frameMs, double? cpuMs, double? gpuMs)
        {
            if (!(frameMs > 0) || !(cpuMs >= 0) || !(gpuMs >= 0)) return null;
            double card = gpuMs.Value / frameMs.Value, cpu = cpuMs.Value / frameMs.Value;
            return card >= CardFull || card >= Loose && cpu < Loose ? "GPU" : card >= Loose ? "both" : cpu >= Loose ? "CPU" : "cap";
        }
        // The same from a run's numbers (run.json "frames"), so that a run timed by an older Lab is judged by today's rule too.
        public static string LimitOf(object stats) => stats == null ? null : Limit(Json.N(stats, "frametime_median_ms") ?? (Json.N(stats, "fps_median") is double f && f > 0 ? 1000 / f : null), Json.N(stats, "cpu_busy_ms_median"), Json.N(stats, "gpu_busy_ms_median"));

        static readonly Dictionary<string, string> Meaning = new Dictionary<string, string> {
            { "MsBetweenPresents", "time between two frames handed to {system} (the usual 'frame time')" },
            { "MsBetweenDisplayChange", "how long the previous frame stayed on screen (frame time as seen on the display)" },
            { "MsCPUBusy", "CPU work on the frame before it was handed over" },
            { "MsCPUWait", "CPU waiting before starting the next frame" },
            { "MsWaitingInFrame", "part of the CPU work in which the drawing thread stood waiting (for the graphics card or the next picture)" },
            { "MsGPULatency", "from the start of the frame until the graphics card starts on it" },
            { "MsGPUTime", "graphics card time on the frame, start to end" },
            { "MsGPUBusy", "time the graphics card was actually working on the frame" },
            { "MsGPUWait", "graphics card idle during the frame (waiting for the CPU)" },
            { "VideoBusy", "graphics card video encode/decode time" },
            { "MsInPresentAPI", "time inside Present() (handing the frame to {system})" },
            { "MsUntilDisplayed", "from handing the frame over until it was on screen" },
            { "MsUntilTaken", "from handing the frame over until the desktop took it for the screen (X11 tells no more: it is on screen up to one refresh later)" },
            { "MsRenderPresentLatency", "from handing the frame over until the graphics card finished it" },
            { "DisplayLatency", "from the start of the frame until it was on screen" },
            { "DisplayedTime", "how long the frame stayed on screen (NA: never shown)" },
            { "MsAnimationError", "how far the game's animation step was off from what was shown (smoothness)" },
            { "MsBetweenSimulationStart", "time between the starts of two game updates" },
            { "MsBetweenAppStart", "from the start of a frame until the CPU starts the next" },
            { "MsClickToPhotonLatency", "mouse click until it shows on screen (none: nobody clicked)" },
            { "MsAllInputToPhotonLatency", "any input until it shows on screen (none: no input)" },
            { "MsPCLatency", "input received until the frame went to the display" },
            { "MsInputUntilTaken", "input read until the desktop took the frame for the screen (X11 tells no more: it is on screen up to one refresh later)" },
            { "MsAllInputUntilTaken", "any input until the desktop took the picture for the screen (X11 tells no more: it is on screen up to one refresh later; none: no input)" },
            { "MsClickUntilTaken", "mouse click until the desktop took the picture for the screen (X11 tells no more; none: nobody clicked)" },
            { "InstrumentedLatency", "game-reported start until shown" } };
        static readonly HashSet<string> TimeCols = new HashSet<string> { "CPUStartTimeInMs", "TimeInMs", "CPUStartTime", "TimeInSeconds", "CPUStartQPC", "CPUStartQPCTime", PmTable.QpcMs, "CPUStartDateTime", "AnimationTime", "ProcessID", "SyncInterval", "PresentFlags", "AllowsTearing", "SwapChainAddress", "VidPnSourceId", "LayerIndex", "PresentId" };

        public static void WriteDetail(string pmcsv, string tcsv, string ncsv, string dir, IList<object> places = null)
        {
            var t = PmTable.Load(pmcsv); if (t == null || t.Count < 30) return;
            var times = t.Times();
            var ft = Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents")).ToArray();
            var sortedFt = ft.Where(v => v > 0).Select(v => v.Value).OrderBy(v => v).ToArray(); double med = Pct(sortedFt, 0.5) ?? 1;
            // (a run through several places: the average of their medians, as its result is. The middle of all its frames would be of one place or the other)
            if (places != null && places.Count > 1 && places.All(p => Json.N(p, "frametime_median_ms") > 0)) med = 1000 / places.Average(p => 1000 / Json.N(p, "frametime_median_ms").Value);
            bool byLab = t.Has("MsWaitingInFrame");   // (a column only the Lab's own timer writes, on Linux)
            var md = new List<string> { "# Frame times in detail", "",
                $"{t.Count} frames over {Math.Round(times[times.Length - 1], 1).ToString(U.Inv)} s, timed by {(byLab ? FrameTimer.Linux : FrameTimer.Windows)}. Charts: frametimes.png and pc-activity.png. Every frame: frametimes.csv.", "",
                byLab ? "## Every number of the frame timer (ms unless said)" : "## Every PresentMon number (ms unless said)", "",
                "| Number | median | 95% of frames under | 99% under | worst | frames without it | What it is |", "|---|---|---|---|---|---|---|" };
            foreach (var c in t.Names)
            {
                if (TimeCols.Contains(c)) continue;
                var ok = Enumerable.Range(0, t.Count).Select(i => t.N(i, c)).Where(v => v != null).Select(v => v.Value).OrderBy(v => v).ToArray();
                if (ok.Length == 0) continue;
                md.Add($"| {c} | {F2(Pct(ok, 0.5))} | {F2(Pct(ok, 0.95))} | {F2(Pct(ok, 0.99))} | {F2(ok[ok.Length - 1])} | {t.Count - ok.Length} | {(Meaning.TryGetValue(c, out var m) ? m.Replace("{system}", byLab ? "Linux" : "Windows") : "")} |");
            }
            foreach (var c in new[] { "Application", "PresentRuntime", "PresentMode", "AllowsTearing", "SyncInterval", "FrameType" })
                if (t.Has(c)) md.Add($"| {c} | {string.Join(", ", Enumerable.Range(0, t.Count).GroupBy(i => t.S(i, c)).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()})"))} | | | | | |");
            if (t.Has("DisplayedTime")) { md.Add(""); md.Add($"Frames made but never shown on screen: {Enumerable.Range(0, t.Count).Count(i => t.S(i, "DisplayedTime") == "NA")} of {t.Count}."); }
            md.Add(""); md.Add("## How the frame times spread"); md.Add(""); md.Add("```");
            double[] edges = { 0, 16.7, 25, 33.4, 40, 50, 66.7, 100, 200, 100000 };
            string[] labels = { "under 16.7 ms (over 60 fps)", "16.7-25 ms (40-60 fps)", "25-33.4 ms (30-40 fps)", "33.4-40 ms (25-30 fps)", "40-50 ms (20-25 fps)", "50-66.7 ms (15-20 fps)", "66.7-100 ms (10-15 fps)", "100-200 ms (5-10 fps)", "over 200 ms (under 5 fps)" };
            for (int i = 0; i < labels.Length; i++)
            {
                int cnt = sortedFt.Count(v => v >= edges[i] && v < edges[i + 1]); double pc = 100.0 * cnt / Math.Max(1, sortedFt.Length);
                md.Add(string.Format(U.Inv, "{0,-28} {1,5} frames {2,5:0.0}%  {3}", labels[i], cnt, pc, new string('#', (int)Math.Round(pc / 2))));
            }
            md.Add("```");
            var tel = Telemetry.Load(tcsv, ncsv); bool hasN = tel.N.Count > 0;
            md.Add(""); md.Add("## Second by second"); md.Add("");
            md.Add("| s | fps | worst frame ms | CPU busy ms | GPU busy ms | CPU use % | busiest CPU % | CPU MHz | GPU 3D % | game VRAM MB |" + (hasN ? " GPU W | GPU °C | GPU MHz |" : ""));
            md.Add("|---|---|---|---|---|---|---|---|---|---|" + (hasN ? "---|---|---|" : ""));
            int secs = PerSecond.Whole(times).Length;   // (whole seconds only: the cut-off last one read as a few fps)
            for (int s = 0; s < secs; s++)
            {
                var idx = Enumerable.Range(0, t.Count).Where(i => times[i] >= s && times[i] < s + 1).ToArray();
                var f = idx.Select(i => ft[i]).Where(v => v != null && v != 0).Select(v => v.Value).OrderBy(v => v).ToArray();
                var cb = idx.Select(i => t.N(i, "MsCPUBusy")).Where(v => v != null).Select(v => v.Value).OrderBy(v => v).ToArray();
                var gb = idx.Select(i => t.N(i, "MsGPUBusy")).Where(v => v != null).Select(v => v.Value).OrderBy(v => v).ToArray();
                var tr = tel.T.FirstOrDefault(r => U.D(r.Get("time_s")) >= s + 0.5);
                var nr = hasN ? tel.NAt(s) : null;
                var line = $"| {s} | {idx.Length} | {F1(f.Length > 0 ? f[f.Length - 1] : (double?)null)} | {F1(Pct(cb, 0.5))} | {F1(Pct(gb, 0.5))} | {tr.Get("cpu_use_pct")} | {tr.Get("cpu_busiest_logical_cpu_pct")} | {tr.Get("cpu_clock_mhz")} | {tr.Get("gpu_3d_pct")} | {tr.Get("game_vram_mb")} |";
                if (hasN) line += $" {nr.Get("power.draw")} | {nr.Get("temperature.gpu")} | {nr.Get("clocks.current.graphics")} |";
                md.Add(line);
            }
            var slow = Slow(ft.Select(v => v ?? 0).ToArray(), places);
            md.Add(""); md.Add("## Every stutter (frames over twice the usual frame just before them, and 8 ms or more over it)"); md.Add("");
            md.Add("| at s | frame ms | CPU busy ms | GPU busy ms | GPU wait ms | in Present ms | Mostly |"); md.Add("|---|---|---|---|---|---|---|");
            int nst = 0;
            for (int i = 0; i < t.Count; i++)
            {
                if (!slow[i]) continue;
                nst++; var cbv = t.N(i, "MsCPUBusy"); var gbv = t.N(i, "MsGPUBusy");
                var why = cbv != null && gbv != null ? (cbv >= gbv ? "CPU" : "graphics card") : "";
                md.Add($"| {F2(times[i])} | {F1(ft[i])} | {F1(cbv)} | {F1(gbv)} | {F1(t.N(i, "MsGPUWait"))} | {F1(t.N(i, "MsInPresentAPI"))} | {why} |");
            }
            if (nst == 0) md.Add("| none | | | | | | |");
            if (tel.T.Count > 0)
            {
                md.Add(""); md.Add("## What the PC was doing (whole run)"); md.Add(""); md.Add("| | median | highest |"); md.Add("|---|---|---|");
                foreach (var c in tel.TCols.Where(c => c != "time_s"))
                {
                    var v = tel.T.Select(r => U.TryD(r.Get(c), out var d) ? d : (double?)null).Where(x => x != null).Select(x => x.Value).OrderBy(x => x).ToArray();
                    if (v.Length > 0) md.Add($"| {c} | {F1(Pct(v, 0.5))} | {F1(v[v.Length - 1])} |");
                }
                foreach (var c in tel.NCols.Where(c => c != "timestamp"))
                {
                    var raw = tel.N.Select(r => r.Get(c)).ToList();
                    var v = raw.Select(x => U.TryD(x, out var d) ? d : (double?)null).Where(x => x != null).Select(x => x.Value).OrderBy(x => x).ToArray();
                    if (v.Length > 0) md.Add($"| Card {c} | {F1(Pct(v, 0.5))} | {F1(v[v.Length - 1])} |");
                    else md.Add($"| Card {c} | {string.Join(", ", raw.GroupBy(x => x).OrderByDescending(g => g.Count()).Take(3).Select(g => g.Key))} | |");
                }
                if (!hasN) { md.Add(""); md.Add("Graphics card power, temperature and clocks: none were recorded for this run (runs made before every maker's card was read, or with the card readings turned off)."); }
            }
            U.Write(Path.Combine(dir, "frames.md"), string.Join("\r\n", md) + "\r\n");
            FrameChart(times, ft, Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsCPUBusy")).ToArray(), Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsGPUBusy")).ToArray(), med, Path.Combine(dir, "frametimes.png"));
            if (tel.T.Count > 0) ActivityChart(tel, Path.Combine(dir, "pc-activity.png"));
        }

        // Charts, in the Test Lab's dark colours.
        internal static void Lines(ICanvas g, double[] xs, double?[] ys, float x0, float y0, float w, float h, double xmax, double ymax, string hex, float width)
        {
            var pts = new List<PointF>();
            for (int i = 0; i < xs.Length && i < ys.Length; i++) { if (ys[i] == null) continue; double px = x0 + w * xs[i] / xmax, py = y0 + h - h * Math.Min(ys[i].Value, ymax) / ymax; if (double.IsNaN(px) || double.IsNaN(py)) continue; pts.Add(new PointF((float)Math.Max(-5000, Math.Min(20000, px)), (float)Math.Max(-5000, Math.Min(20000, py)))); }
            if (pts.Count > 1) g.Lines(hex, width, pts.ToArray());
        }
        internal static void Axes(ICanvas g, float x0, float y0, float w, float h, double xmax, double ymax, double[] marks, Func<double, string> fmt)
        {
            const string grid = "#2A2433";
            {
                foreach (var m in marks.Where(m => m <= ymax)) { float y = (float)(y0 + h - h * m / ymax); g.Line(grid, 1, x0, y, x0 + w, y); g.Text(fmt(m), 4, y - 8, "#8D839C", 8); }
                int step = xmax > 30 ? 10 : 2;
                for (int s = 0; s <= xmax; s += step) { float x = (float)(x0 + w * s / xmax); g.Line(grid, 1, x, y0, x, y0 + h); g.Text(s + " s", x - 8, y0 + h + 4, "#6A6078", 8); }
            }
        }
        static void FrameChart(double[] times, double?[] ft, double?[] cpu, double?[] gpu, double med, string path)
        {
            using (var g = Os.Pictures.Chart(1400, 700))
            {
                float x0 = 120, w = 1250; double xmax = Math.Max(1, times[times.Length - 1]);
                var sorted = ft.Where(v => v > 0).Select(v => v.Value).OrderBy(v => v).ToArray();
                double ymax = Math.Max(50, Math.Ceiling((Pct(sorted, 0.998) ?? 50) * 1.1 / 10) * 10);
                double[] marks = { 16.7, 33.3, 50, 66.7, 100, 150, 200, 300, 500 };
                g.Text($"Frame time per frame (lower is better). Orange: the usual frame, {F1(med)} ms = {F1(1000 / med)} fps.", x0, 6, "#EEE8F2", 11);
                Axes(g, x0, 34, w, 330, xmax, ymax, marks, m => string.Format(U.Inv, "{0} ms ({1:0} fps)", m, 1000 / m));
                Lines(g, times, ft, x0, 34, w, 330, xmax, ymax, "#F2709C", 1.4f);
                float ym = (float)(34 + 330 - 330 * med / ymax); g.Line("#FFB36B", 1.5f, x0, ym, x0 + w, ym, dashed: true);
                g.Text("Where each frame's time went: CPU busy (violet) and graphics card busy (teal). The higher line is what limits the fps.", x0, 392, "#EEE8F2", 11);
                Axes(g, x0, 420, w, 240, xmax, ymax, marks, m => m.ToString(U.Inv) + " ms");
                Lines(g, times, gpu, x0, 420, w, 240, xmax, ymax, "#4FD1C5", 1);
                Lines(g, times, cpu, x0, 420, w, 240, xmax, ymax, "#C6A7FF", 1);
                g.Save(path);
            }
        }
        static void ActivityChart(Telemetry tel, string path)
        {
            using (var g = Os.Pictures.Chart(1400, 520))
            {
                float x0 = 70, y0 = 40, w = 1300, h = 420;
                var xs = tel.T.Select(r => U.D(r.Get("time_s"))).ToArray(); double xmax = Math.Max(1, Math.Max(xs.LastOrDefault(), tel.N.Count > 0 ? CardSeconds.RowTimes(tel.N).Max() : 0));
                Func<string, double?[]> col = c => tel.T.Select(r => U.TryD(r.Get(c), out var d) ? d : (double?)null).ToArray();
                Axes(g, x0, y0, w, h, xmax, 100, new double[] { 0, 25, 50, 75, 100 }, m => m.ToString(U.Inv));
                Lines(g, xs, col("cpu_use_pct"), x0, y0, w, h, xmax, 100, "#C6A7FF", 1.6f);
                Lines(g, xs, col("cpu_busiest_logical_cpu_pct"), x0, y0, w, h, xmax, 100, "#7C6BB0", 1);
                Lines(g, xs, col("gpu_3d_pct"), x0, y0, w, h, xmax, 100, "#4FD1C5", 1.6f);
                var legend = "Percent: CPU use (violet), busiest CPU thread (dark violet), graphics card 3D use (teal)";
                if (tel.N.Count > 0)
                {
                    var nx = CardSeconds.RowTimes(tel.N);   // (on the same seconds as the CPU's lines; a reading whose time is not known is left out)
                    Func<Func<Dictionary<string, string>, double?>, double?[]> card = of => tel.N.Select((r, i) => nx[i] < 0 ? null : of(r)).ToArray();
                    double pl = U.D(tel.N[0].Get("power.limit")); if (pl <= 0) pl = 400;
                    Lines(g, nx, card(r => U.TryD(r.Get("power.draw"), out var d) ? 100 * d / pl : (double?)null), x0, y0, w, h, xmax, 100, "#FFB36B", 1.4f);
                    Lines(g, nx, card(r => U.TryD(r.Get("temperature.gpu"), out var d) ? d : (double?)null), x0, y0, w, h, xmax, 100, "#F2709C", 1.4f);
                    legend += ", the card's power % of its limit (orange), temperature in °C (pink)";
                }
                g.Text(legend, x0, 8, "#EEE8F2", 11);
                g.Save(path);
            }
        }
    }

    // The latency PresentMon measured, the best kind it has: input to screen, PC latency (the game's Reflex markers), else
    // only present to screen. PresentMon's render-present latency and until-displayed both start at the present call
    // (its README-ConsoleApplication.md), so they overlap and are never added; without input timing, input latency is not
    // known. col: a column's readings; frames: the frames counted.
    public static class PmLatency
    {
        public static double? Of(Func<string, List<double>> col, int frames, out string kind)
        {
            kind = null;
            foreach (var c in new[] { "MsAllInputToPhotonLatency", "MsClickToPhotonLatency", "MsAllInputUntilTaken", "MsPCLatency", "MsInputUntilTaken" })
            { var v = col(c).Where(x => x > 0).ToList(); if (v.Count > frames / 10) { kind = c == "MsPCLatency" ? "PC latency" : c == "MsInputUntilTaken" || c == "MsAllInputUntilTaken" ? "input to the desktop's next picture" : "input to screen"; return U.Median(v); } }
            var ud = col("MsUntilDisplayed").Where(x => x > 0).ToList(); if (ud.Count > 10) { kind = "present to screen"; return U.Median(ud); }
            return null;
        }
    }
}
