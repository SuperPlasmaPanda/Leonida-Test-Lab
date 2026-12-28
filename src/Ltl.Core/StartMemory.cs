// The memory of a tested game from the moment it starts, not only while it is timed: a build can climb by gigabytes while it loads,
// and what it took then it keeps. Two files a run, every line on the disk at once, so a crash while loading leaves them too:
//   <run>-from-start.csv     once a second: the game's memory (in RAM, committed), the PC's, the game's video memory; every 5 s
//                            what kind of memory it is
//   <run>-start-threads.csv  the first 90 s, every 5 s: which of the game's threads worked, by name
//   Said                     both read back: where the memory climbed most, and who worked then (memory_from_start)
// While the game is timed only the two cheap readings are taken (its process and the PC): walking its memory map holds the
// game up for a moment, and the card's counters are read then anyway (pc-activity.csv).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    static class StartMemory
    {
        public const int ThreadsFor = 90, Every = 5;
        internal const string Head = "time_s,timed,game_ram_mb,game_committed_mb,ram_free_mb,committed_mb,commit_limit_mb,game_vram_mb,game_own_mb,game_mapped_mb,game_files_mb";
        internal const string ThreadHead = "time_s,thread_id,name,pct_of_one_core";

        // pid: asked each second (the game can turn out to be a second program); secs: the test's own clock.
        public static void Start(string label, Func<int> pid, Func<double> secs, Func<bool> timed, Func<bool> over)
        {
            var t = new Thread(() => { try { Record(label, pid, secs, timed, over); } catch (Exception e) { Diagnostics.Log("memory from the start", e, label); } }) { IsBackground = true, Name = "memory from the start", Priority = ThreadPriority.BelowNormal };
            t.Start();
        }
        static StreamWriter Open(string file, string head) { var o = new StreamWriter(new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true }; o.WriteLine(head); return o; }
        static void Record(string label, Func<int> pid, Func<double> secs, Func<bool> timed, Func<bool> over)
        {
            using (var rows = Open(Lab.R(label + "-from-start.csv"), Head)) using (var work = Open(Lab.R(label + "-start-threads.csv"), ThreadHead)) using (var meter = Os.Counters.Meter())
            {
                var before = new Dictionary<int, double>(); double beforeAt = 0; int next = 0, of = 0;
                while (!over())
                {
                    double now = secs(); if (now < next) { Thread.Sleep(50); continue; }
                    int s = (int)now, id = pid(); next = s + 1; bool light = timed();
                    double ram, own; try { using (var game = Process.GetProcessById(id)) { ram = game.WorkingSet64 / 1048576.0; own = game.PrivateMemorySize64 / 1048576.0; } } catch (ArgumentException) { return; } catch (InvalidOperationException) { return; }   // (gone)
                    bool pc = Os.Pc.Memory(out var used, out var limit, out var free); double card = -1, a = -1, b = -1, c = -1;
                    if (!light) try { card = meter.VramMb(id); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    if (!light && s % Every == 0) try { using (var m = Os.GameMemory.Open(id)) if (m == null || !m.Kinds(out a, out b, out c)) a = b = c = -1; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    rows.WriteLine(string.Join(",", new[] { s.ToString(), light ? "1" : "0", N(ram), N(own), N(pc ? free : -1), N(pc ? used : -1), N(pc ? limit : -1), N(card), N(a), N(b), N(c) }));
                    if (light || s > ThreadsFor || s % Every != 0) continue;
                    var threads = Os.Counters.Threads(id); double at = secs(); if (id != of) { before.Clear(); of = id; }
                    if (before.Count > 0)
                        foreach (var t in threads.Select(t => (t.Id, t.Name, Pct: 100 * (t.CpuS - (before.TryGetValue(t.Id, out var was) ? was : 0)) / Math.Max(0.5, at - beforeAt))).Where(t => t.Pct >= 1).OrderByDescending(t => t.Pct))
                            work.WriteLine($"{s},{t.Id},{U.CsvField(t.Name)},{U.F(t.Pct, "0.0")}");
                    before = threads.ToDictionary(t => t.Id, t => t.CpuS); beforeAt = at;
                }
            }
        }
        static string N(double v) => v < 0 ? "" : U.F(v, "0");

        // ---- read back ----
        public const int Window = 15; public const double Climb = 500;   // (a climb: this many MB within so many seconds)
        public static D Said(IList<Dictionary<string, string>> rows, IList<Dictionary<string, string>> threads, int every)
        {
            double? V(Dictionary<string, string> r, string k) => U.TryD(r.Get(k), out var v) ? v : (double?)null;
            var all = rows.Where(r => V(r, "time_s") != null && V(r, "game_ram_mb") != null).ToList(); if (all.Count == 0) return null;
            int T(Dictionary<string, string> r) => (int)V(r, "time_s").Value; double Mem(Dictionary<string, string> r) => V(r, "game_committed_mb") ?? 0;
            // (the steepest stretch first, then the steepest of what is left beside it)
            var climbs = new List<(int From, int To)>();
            while (climbs.Count < 4)
            {
                double most = Climb; (int, int)? best = null;
                for (int i = 0; i < all.Count; i++) for (int j = i + 1; j < all.Count && T(all[j]) - T(all[i]) <= Window; j++)
                    if (Mem(all[j]) - Mem(all[i]) is var up && up > most && !climbs.Any(c => i < c.To && j > c.From)) { most = up; best = (i, j); }
                if (best == null) break; climbs.Add(best.Value);
            }
            double? Near(string k, int t) => all.Where(r => V(r, k) != null && Math.Abs(T(r) - t) <= Every).OrderBy(r => Math.Abs(T(r) - t)).Select(r => V(r, k)).FirstOrDefault();
            var said = climbs.OrderBy(c => c.From).Select(c =>
            {
                int from = T(all[c.From]), to = T(all[c.To]); var d = new D { ["from_second"] = from, ["to_second"] = to, ["climbed_mb"] = Math.Round(Mem(all[c.To]) - Mem(all[c.From])), ["up_to_mb"] = Math.Round(Mem(all[c.To])), ["while_timed"] = all[c.To].Get("timed") == "1" };
                foreach (var (name, column) in new[] { ("own_memory_mb", "game_own_mb"), ("mapped_memory_mb", "game_mapped_mb"), ("video_memory_mb", "game_vram_mb"), ("free_ram_mb", "ram_free_mb") }) if (Near(column, to) - Near(column, from) is double by) d[name + "_changed"] = Math.Round(by);
                var busy = (threads ?? new List<Dictionary<string, string>>()).Where(r => V(r, "time_s") is double t && t > from && t <= to + Every).GroupBy(r => r.Get("name") != "" ? r.Get("name") : "thread " + r.Get("thread_id"))
                    .Select(g => (g.Key, Sum: g.Sum(r => V(r, "pct_of_one_core") ?? 0) / Math.Max(1, g.Select(r => r.Get("time_s")).Distinct().Count()))).OrderByDescending(x => x.Sum).Take(6).Select(x => (object)new D { ["thread"] = x.Key, ["pct_of_one_core"] = Math.Round(x.Sum) }).ToList();
                if (busy.Count > 0) d["busiest_threads"] = busy; return (object)d;
            }).ToList();
            var top = all.OrderByDescending(Mem).First(); var low = all.Where(r => V(r, "ram_free_mb") != null).OrderBy(r => V(r, "ram_free_mb")).FirstOrDefault(); var timed = all.FirstOrDefault(r => r.Get("timed") == "1");
            var o = new D { ["seconds"] = T(all[all.Count - 1]), ["most_mb"] = Math.Round(Mem(top)), ["most_at_second"] = T(top), ["timing_started_at_second"] = timed == null ? null : (object)T(timed) };
            if (low != null) { o["least_free_ram_mb"] = Math.Round(V(low, "ram_free_mb").Value); o["least_free_ram_at_second"] = T(low); }
            o["climbs"] = said; o["about_climbs"] = $"stretches of up to {Window} s in which the game's memory grew by {Climb:0} MB or more, the 4 largest";
            if (every > 0) { int last = -every; o["rows"] = all.Where(r => { if (T(r) - last < every) return false; last = T(r); return true; }).Select(r => (object)Head.Split(',').Where(k => r.Get(k) != "").ToDictionary(k => k, k => (object)U.D(r.Get(k)))).ToList(); }
            return o;
        }
        // A flight, and a spin flown by the add-on, is recorded from well before its own part: "timed" in the file is the recording,
        // the run's timed window (cut to that part: FlightTrim) says what counted.
        internal static void OnlyItsPart(IList<Dictionary<string, string>> rows, string[] window)
        {
            if (!window.Contains("flight_only=1") || !U.TryD(U.Key(window, "from_s"), out var from) || !U.TryD(U.Key(window, "seconds"), out var length)) return;
            foreach (var r in rows) if (U.TryD(r.Get("time_s"), out var at)) r["timed"] = at >= from && at < from + length ? "1" : "0";
        }
        public static D Of(string label, int every)
        {
            string F(string own, string kept) { var f = Lab.R(label + own); return File.Exists(f) || Report.RunDir(label) is not string d ? f : Path.Combine(d, kept); }
            var rows = U.Csv(F("-from-start.csv", "memory-from-start.csv")); OnlyItsPart(rows, U.Lines(Lab.R(label + "-timed.txt")));
            return Said(rows, U.Csv(F("-start-threads.csv", "start-threads.csv")), every);
        }
    }
}
