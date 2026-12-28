// The PC during the timed seconds: every logical CPU, the graphics card and the disk (pc-activity.csv, the card's own csv), and
// the game's threads (game-threads*.csv, thread-waits.csv).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static Ltl.Analysis;

namespace Ltl
{
    sealed partial class AnalysisRun
    {
        // The PC during the timed seconds.
        void PcDuringTiming()
        {
            if (activity.Count <= 1) return;
            var xs = activity.Select(r => U.D(r.Get("time_s"))).ToArray();
            Cores(xs);
            LineChart(F("analysis-card.png"), "Graphics card use (%)", xs, new List<Tuple<string, double?[]>> { Tuple.Create("3D", Col(activity, "gpu_3d_pct")), Tuple.Create("Copy", Col(activity, "gpu_copy_pct")), Tuple.Create("Compute", Col(activity, "gpu_compute_pct")) }, "%", 100);
            double? g3 = Col(activity, "gpu_3d_pct").Average(); double vr = Col(activity, "game_vram_mb").Max() ?? 0, vt = Col(activity, "vram_used_mb").Max() ?? 0;
            Add("Graphics card", (g3 == null ? "3D use was not told" : $"3D use {g3:0}%") + $" · game video memory {vr / 1024:0.0} GB · all programs {vt / 1024:0.0} GB." + (g3 == null ? "" : g3 < 70 ? " The card has room: the CPU limits the fps." : g3 < 93 ? " The card is busy but not at its limit." : " The card is at its limit."), "analysis-card.png", null);
            LineChart(F("analysis-disk.png"), "Disk and paging (MB/s)", xs, new List<Tuple<string, double?[]>> { Tuple.Create("Disk read MB/s", Col(activity, "game_disk_read_mb_s")), Tuple.Create("Disk write MB/s", Col(activity, "game_disk_write_mb_s")), Tuple.Create("Paged in from disk", Col(activity, "hard_page_faults_per_s").Select(v => v * 4 / 1024).ToArray()) }, "MB/s");
            double hf = Col(activity, "hard_page_faults_per_s").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average();
            Add("Disk", $"The game read {Col(activity, "game_disk_read_mb_s").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average():0.0} MB a second from disk; {sys.Name} paged in {hf * 4 / 1024:0.0} MB a second." + (hf > 500 ? " That much paging means too little free RAM: threads stop while they wait for it." : ""), "analysis-disk.png", null);
            LineChart(F("analysis-system.png"), "Driver work and disk (%)", xs, new List<Tuple<string, double?[]>> { Tuple.Create("DPC %", Col(activity, "cpu_dpc_pct")), Tuple.Create("Interrupt %", Col(activity, "cpu_interrupt_pct")), Tuple.Create("Disk busy %", Col(activity, "disk_busy_pct")) }, "%");
            Func<string, string> av = c => { var v = Col(activity, c).Where(x => x != null).Select(x => x.Value).ToArray(); return v.Length == 0 ? "" : v.Average().ToString(v.Average() >= 100 ? "0" : "0.0", U.Inv); };
            Func<string, string> mx = c => { var v = Col(activity, c).Where(x => x != null).Select(x => x.Value).ToArray(); return v.Length == 0 ? "" : v.Max().ToString(v.Max() >= 100 ? "0" : "0.0", U.Inv); };
            Func<string[], List<string>> grp = cs => { var t = new List<string> { "| | Average | Highest |", "|---|---|---|" }; foreach (var c in cs) if (activity[0].ContainsKey(c) && av(c) != "") t.Add($"| {Pretty(c)} | {av(c)} | {mx(c)} |"); return t; };
            Add("CPU counters", "High DPC or interrupt time points at a driver. Many context switches mean threads handing work back and forth.", "analysis-system.png", grp(new[] { "cpu_use_pct", "cpu_busiest_logical_cpu_pct", "cpu_clock_mhz", "cpu_clock_pct_of_base", "game_cpu_pct_of_one_core", "game_threads", "game_threads_over_50pct", "game_busiest_thread_pct", "context_switches_per_s", "cpu_dpc_pct", "cpu_interrupt_pct", "threads_waiting_for_a_cpu" }));
            Add("Memory counters", "", null, grp(new[] { "game_ram_mb", "game_peak_in_ram_mb", "ram_free_mb", "page_faults_per_s", "hard_page_faults_per_s", "game_page_faults_per_s", "page_file_use_pct", "standby_cache_mb", "modified_pages_mb" }));
            Add("Disk counters", "A busy disk during play means the game is still loading things.", null, grp(new[] { "disk_busy_pct", "disk_queue", "game_disk_read_mb_s", "game_disk_write_mb_s" }));
            Add("Graphics card counters", "", null, grp(new[] { "gpu_3d_pct", "gpu_copy_pct", "gpu_compute_pct", "game_vram_mb", "vram_used_mb", "game_shared_gpu_mb" }));
            CardReadings();
            json["pc"] = new Dictionary<string, object> { ["gpu_3d_pct_avg"] = g3 == null ? null : (object)Math.Round(g3.Value, 1), ["game_vram_peak_mb"] = vr, ["hard_page_faults_per_s_avg"] = Math.Round(hf) };
        }

        void Cores(double[] xs)
        {
            var each = activity.Select(r => (r.Get("cpu_each_logical_pct") ?? "").Split(';')).ToList(); int n = each.Max(e => e.Length);
            if (n <= 1) return;
            var ser = new List<Tuple<string, double?[]>>(); var avg = new List<Tuple<string, double>>();
            for (int c = 0; c < n; c++) { var col = each.Select(e => c < e.Length && U.TryD(e[c], out var d) ? d : (double?)null).ToArray(); ser.Add(Tuple.Create("CPU " + c, col)); avg.Add(Tuple.Create("CPU " + c, col.Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average())); }
            LineChart(F("analysis-cores.png"), "Each logical CPU (% busy)", xs, ser, "%", 100);
            int full = avg.Count(a => a.Item2 >= 90);
            // Runs made before 1.1's counter fix used a counter scaled by the turbo clock: every CPU reads 100% when it is about three quarters busy.
            double clk = Col(activity, "cpu_clock_pct_of_base").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(100).Average(), gameShare = Col(activity, "game_cpu_pct_of_one_core").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average() / n;
            bool overstated = clk > 108 && avg.Average(a => a.Item2) >= 97 && gameShare < 88;
            if (overstated) Add("CPU, every logical CPU", $"This run was recorded with an older counter that can read 100% on every CPU when the CPU runs above its base clock ({clk:0}% here), so its per-CPU numbers are not shown. The game itself used {gameShare:0}% of the whole CPU. New runs record each CPU correctly.", null, null);
            else
            Add("CPU, every logical CPU", $"The game used {gameShare:0}% of the whole CPU; {sys.Name} and other programs used about {Math.Max(0, avg.Average(a => a.Item2) - gameShare):0}%. {full} of {n} logical CPUs at 90% or more." + (full >= n - 1 ? " Whole CPU busy: shaders building, another program, or work spread well." : full <= 2 && avg.Average(a => a.Item2) < 50 ? " CPU mostly idle: the game waits on one or two threads." : ""),
                "analysis-cores.png", new[] { "| Logical CPU | Average % |", "|---|---|" }.Concat(avg.Select(a => $"| {a.Item1} | {a.Item2:0} |")).ToList());
        }

        // The card's own readings, from its driver.
        void CardReadings()
        {
            var nv = U.Csv(Data.CardCsvIn(dir));
            if (nv.Count <= 2) return;
            Func<string, double?[]> nc = key => { var k = nv[0].Keys.FirstOrDefault(x => x.Trim().StartsWith(key)); return k == null ? new double?[0] : nv.Select(r => U.TryD((r.Get(k) ?? "").Replace("MiB", "").Replace("W", "").Replace("%", "").Replace("MHz", "").Trim(), out var d) ? d : (double?)null).ToArray(); };
            // (by each reading's own time: ten a second with DEEP=1)
            var nt = CardSeconds.RowTimes(nv); var known = Enumerable.Range(0, nv.Count).Where(i => nt[i] >= 0).ToArray(); var nx = known.Select(i => nt[i]).ToArray(); Func<string, double?[]> nk = key => { var v = nc(key); return v.Length == 0 ? v : known.Select(i => v[i]).ToArray(); };
            LineChart(F("analysis-nvidia.png"), "Graphics card", nx, new List<Tuple<string, double?[]>> { Tuple.Create("Power W", nk("power.draw")), Tuple.Create("Temperature °C", nk("temperature.gpu")), Tuple.Create("Use %", nk("utilization.gpu")), Tuple.Create("Memory controller %", nk("utilization.memory")), Tuple.Create("Fan %", nk("fan.speed")) }, "");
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
            Add("Graphics card", "At its power limit or hot: throttled. Low clock with low use: the card wasn't asked for more." + held, "analysis-nvidia.png", new List<string> { "| | Average (highest) |", "|---|---|", "| Power (W) | " + na("power.draw") + " |", "| Power limit (W) | " + na("power.limit") + " |", "| Temperature (°C) | " + na("temperature.gpu") + " |", "| Core clock (MHz) | " + na("clocks.current.graphics") + " |", "| Memory clock (MHz) | " + na("clocks.current.memory") + " |", "| Use (%) | " + na("utilization.gpu") + " |", "| Video memory used (MB) | " + na("memory.used") + " |", "| Fan (%) | " + na("fan.speed") + " |" });
        }

        void Threads()
        {
            var ths = Csv("game-threads-by-second.csv"); if (ths.Count <= 1) return;
            var names = ths[0].Keys.Where(k => k != "second").Take(8).ToList(); var xs = ths.Select(r => U.D(r.Get("second"))).ToArray();
            LineChart(F("analysis-threads.png"), "Busiest game threads (% of one core)", xs, names.Select(nm => Tuple.Create(nm, Col(ths, nm))).ToList(), "%", 100);
            var all = Csv("game-threads.csv").Take(12).ToList();
            Add("The game's threads", all.Count > 0 ? $"Busiest: {(all[0].Get("name") != "" ? all[0].Get("name") : "thread " + all[0].Get("thread_id"))} at {all[0].Get("average_pct_of_one_core")}% of one core." : "", "analysis-threads.png",
                new[] { "| Thread | Average % of one core | Highest % |", "|---|---|---|" }.Concat(all.Select(t => $"| {(t.Get("name") != "" ? t.Get("name") : "thread " + t.Get("thread_id"))} | {t.Get("average_pct_of_one_core")} | {t.Get("highest_pct")} |")).ToList());
        }

        void ThreadGroups()
        {
            var allTh = Csv("game-threads.csv"); if (allTh.Count <= 3) return;
            var fam = allTh.GroupBy(t => { var nme = t.Get("name") ?? ""; return nme == "" ? "The game's own code (unnamed)" : Regex.Replace(nme, @"[-_ ]?\d+$", "") ; }).Select(gp => Tuple.Create($"{gp.Key} ({gp.Count()} thread{(gp.Count() > 1 ? "s" : "")})", gp.Sum(t => U.D(t.Get("average_pct_of_one_core"))))).ToList();
            BarChart(F("analysis-thread-groups.png"), "CPU by kind of thread (% of one core)", fam, "%");
            double tot = fam.Sum(t => t.Item2);
            Add("The game's threads by kind", $"{tot / 100:0.0} cores used across {allTh.Count} threads; {allTh.Count(t => U.D(t.Get("average_pct_of_one_core")) < 1)} idle.", "analysis-thread-groups.png", new[] { "| Kind of thread | % of one core |", "|---|---|" }.Concat(fam.Where(t => t.Item2 >= 0.05).OrderByDescending(t => t.Item2).Take(20).Select(t => $"| {t.Item1} | {t.Item2:0.0} |")).ToList());
        }

        void ThreadWaits()
        {
            var tw = Csv("thread-waits.csv"); if (tw.Count == 0) return;
            var top = tw.Take(14).ToList(); bool exact = tw[0].ContainsKey("source") && tw[0].Get("source") == "exact"; string readyCol = tw[0].ContainsKey("wanting_a_cpu_pct") ? "wanting_a_cpu_pct" : "ready_pct";
            var cols = tw[0].Keys.Where(k => k.EndsWith("_pct") && top.Any(t => U.D(t.Get(k)) >= 0.5)).ToList(); bool sw = tw[0].ContainsKey("context_switches_per_s") && top.Any(t => t.Get("context_switches_per_s") != "");
            Func<Dictionary<string, string>, string> nm = t => t.Get("name") != "" ? t.Get("name") : "Thread " + t.Get("thread_id");
            var tt = new List<string> { "| Thread | CPU seconds | " + (sw ? "Switches per second | " : "") + string.Join(" | ", cols.Select(c => Regex.Replace(Pretty(c), @" \(%\)$", ""))) + " |", "|---|---|" + (sw ? "---|" : "") + string.Join("", cols.Select(c => "---|")) };
            foreach (var t in top) tt.Add($"| {nm(t)} | {t.Get("cpu_seconds")} | " + (sw ? t.Get("context_switches_per_s") + " | " : "") + string.Join(" | ", cols.Select(c => t.Get(c))) + " |");
            var busiest = top[0]; Func<Dictionary<string, string>, string, double> pc = (t, c) => U.D(t.Get(c));
            var why = cols.Where(c => c != "running_pct").Select(c => new { c, v = pc(busiest, c) }).Where(x => x.v >= 3).OrderByDescending(x => x.v).Select(x => { var l = Regex.Replace(Pretty(x.c), @" \(%\)$", ""); return $"{char.ToLower(l[0]) + l.Substring(1)} {x.v:0}%"; }).ToList();
            var txt = $"Each thread was checked {busiest.Get("looks")} times during the timing; figures are % of those checks. {nm(busiest)} (the busiest) was running {pc(busiest, "running_pct"):0}%" + (why.Count > 0 ? "; the rest: " + string.Join(", ", why) + "." : ".")
                + (exact || tw[0].Get("source") == "linux" ? "" : " This run recorded the reasons approximately: locks show as 'Other'.")
                + string.Concat(top.Where(t => pc(t, readyCol) >= 25).Take(2).Select(t => $" {nm(t)} wanted a CPU {pc(t, readyCol):0}% of the time and had none: threads are competing for the CPU."))
                + (top.Take(10).Sum(t => pc(t, "memory_pct") + pc(t, "waiting_PageIn_pct")) >= 3 ? " Threads were seen waiting for memory: the PC is short of RAM for this build." : "");
            double lockAvg = top.Take(10).Average(t => pc(t, "lock_pct")); if (exact && lockAvg >= 15) txt += $" The ten busiest threads spent {lockAvg:0}% of the time waiting on locks held by each other.";
            BarChart(F("analysis-thread-waits.png"), "Time actually running (%)", top.Select(t => Tuple.Create(nm(t), pc(t, "running_pct"))).ToList(), "% running");
            Add("What the game's threads wait for", txt, "analysis-thread-waits.png", tt);
            json["thread_waits"] = top.Select(t => (object)t.ToDictionary(k => k.Key, k => (object)k.Value)).ToList();
        }
    }
}
