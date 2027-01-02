using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class DeepResultsChecks
    {
        // A run's folder made of nothing but these files, analysed: its parts, and analysis.json.
        static void Analysed(Dictionary<string, string[]> files, Action<List<Analysis.Part>, object> look, string label = null)
        {
            label = label ?? "deep-results-" + Guid.NewGuid().ToString("N"); var dir = Lab.R(label);
            try
            {
                foreach (var f in files) U.Write(Path.Combine(dir, f.Key), string.Join("\r\n", f.Value) + "\r\n");
                if (!files.ContainsKey("run.json")) U.Write(Path.Combine(dir, "run.json"), Json.Write(new Dictionary<string, object> { ["label"] = label, ["frames"] = files.ContainsKey("frametimes.csv") ? Frames.Stats(Path.Combine(dir, "frametimes.csv")) : null }));
                var parts = Analysis.Write(dir); look(parts, Json.Parse(U.Read(Path.Combine(dir, "analysis.json"))));
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }
        static string Text(List<Analysis.Part> parts, string title) => parts.FirstOrDefault(p => p.Title.StartsWith(title))?.Text ?? "";
        // 20 ms frames for so many seconds; the frames at the given moments (ms) take 100 ms.
        static string[] Timed(int seconds, params int[] slow) => new[] { "CPUStartTimeInMs,MsBetweenPresents,MsCPUBusy,MsGPUBusy" }.Concat(Enumerable.Range(0, 50 * seconds).Select(i => slow.Contains(20 * i) ? $"{20 * i},100,90,10" : $"{20 * i},20,14,12")).ToArray();
        // A run marked as made on this system, for the words.
        static void OnSystem(bool linux, Action<string> go)
        {
            var label = "deep-results-" + Guid.NewGuid().ToString("N"); var tools = Lab.R(label + "-tools.txt");
            try { U.Write(tools, "set=" + (linux ? RunTools.LinuxRun : "") + "\r\n"); go(label); } finally { RunTools.Forget(label); File.Delete(tools); }
        }

        internal static void Run(Action<string, Action> step)
        {
            step("results: a stutter is judged by the readings of its own second", () =>
            {
                // Stutters at 5.2 s and 5.7 s; the shaders were made in the second from 5 to 6 (the row written at 6 s).
                var pc = new[] { "time_s,game_disk_write_mb_s,game_shader_write_mb_s,game_disk_read_mb_s,pages_read_from_disk_per_s,game_shared_gpu_mb" }.Concat(Enumerable.Range(1, 10).Select(s => $"{s},{(s == 6 ? "40,40" : "0,0")},0,0,10"));
                Analysed(new Dictionary<string, string[]> { ["frametimes.csv"] = Timed(10, 5200, 5700), ["pc-activity.csv"] = pc.ToArray() }, (parts, json) =>
                {
                    var causes = Json.L(json, "stutter_causes");
                    if (causes.Count != 1 || Json.S(causes[0], "cause") != "shaders compiled" || Json.N(causes[0], "stutters") != 2) throw new Exception("causes: " + Json.Write(causes, false));
                    if (Json.N(Json.At(json, "compiled_while_timed"), "seconds_with_a_stutter") != 1) throw new Exception("the second with the shaders had no stutter");
                });
            });
            step("results: a first second without a memory reading is not gigabytes loaded", () =>
            {
                var pc = new[] { "time_s,game_disk_read_mb_s,game_vram_mb,game_shared_gpu_mb" }.Concat(Enumerable.Range(1, 10).Select(s => s == 1 ? "1,0,," : $"{s},0,{6000 + s},300"));
                Analysed(new Dictionary<string, string[]> { ["frametimes.csv"] = Timed(10, 1500), ["pc-activity.csv"] = pc.ToArray() }, (parts, json) =>
                {
                    var up = Json.At(json, "upload_traffic"); if (Json.N(up, "card_memory_growth_mb") != 8 || Json.N(up, "burst_seconds") != 0) throw new Exception("growth: " + Json.Write(up, false));
                    var cause = Json.S(Json.L(json, "stutter_causes")[0], "cause"); if (cause != "CPU spike") throw new Exception("cause: " + cause);
                });
            });
            step("results: total CPU time is the game's whole use over the frames made, also in an older run, and left out without enough readings", () =>
            {
                // 50 frames a second and 600% of one core: 6000 ms a second, so 120 ms a frame.
                double? of(IEnumerable<string> use, Dictionary<string, object> st) { Frames.CpuTotal(st, use.Select(u => new Dictionary<string, string> { ["game_cpu_pct_of_one_core"] = u })); return Json.N(st, "cpu_total_ms"); }
                Dictionary<string, object> run() => new Dictionary<string, object> { ["seconds"] = 10.0, ["frames"] = 500 };
                if (of(Enumerable.Repeat("600", 10), run()) != 120 || of(Enumerable.Repeat("600", 9).Append(""), run()) != 120) throw new Exception("600% at 50 fps is 120 ms a frame");
                if (of(Enumerable.Repeat("600", 5).Concat(Enumerable.Repeat("", 5)), run()) != null || of(Enumerable.Repeat("600", 30), run()) != null || of(new string[0], run()) != null || of(Enumerable.Repeat("600", 10), new Dictionary<string, object>()) != null) throw new Exception("a number from readings that are not those of the timed seconds");
                var label = "deep-results-" + Guid.NewGuid().ToString("N"); var file = Lab.R(label + "-telemetry.csv");
                try { File.WriteAllLines(file, new[] { "time_s,game_cpu_pct_of_one_core" }.Concat(Enumerable.Range(1, 10).Select(s => $"{s},600"))); if (Json.N(SavedResult.StatsFor(label, run), "cpu_total_ms") != 120) throw new Exception("an older run has none"); }
                finally { File.Delete(file); }
            });
            step("results: the game's update time comes from the flight's log, and is left out where it doesn't fit the frames timed", () =>
            {
                string line(int zone, string update, string between, int frames) => $"x bench route: zone {zone} p{zone}: update {update} ms average, 9.00 ms median; waits 1.00 ms average, 0.00 ms median for the drawing; {between} ms average between two updates; {frames} frames, 0 left out, 0 known up to the wait only";
                object part(double seconds) => new Dictionary<string, object> { ["frames"] = 500, ["seconds"] = seconds };
                // (two parts of 500 frames, 20 and 10 ms each)
                string of(params string[] log) { var all = new Dictionary<string, object> { ["frames"] = 1000, ["seconds"] = 15.0 }; var p = new List<object> { part(10), part(5) }; FlightPlaces.UpdateTime(all, p, log); return string.Join(" ", new[] { all, p[0], p[1] }.Select(d => Json.S(d, "update_ms") ?? "-")); }
                string good = line(1, "17.00", "2.00", 499), two = line(2, "7.00", "2.00", 499);
                if (of(line(1, "3.00", "2.00", 90), good, two) != "12 17 7") throw new Exception("right log: " + of(good, two));
                foreach (var log in new[] { new string[0], new[] { good }, new[] { good, line(2, "7.00", "2.00", 250) }, new[] { good, line(2, "17.00", "2.00", 499) }, new[] { good, "bench route: zone 2 p2: how long the game's update takes is not known: its places were not found in this build" } })
                    if (of(log) != "- - -") throw new Exception("a number it can't be sure of: " + of(log));
                var spin = new Dictionary<string, object> { ["frames"] = 500, ["seconds"] = 10.0 }; FlightPlaces.UpdateTime(spin, null, new[] { good }); if (Json.N(spin, "update_ms") != 17) throw new Exception("a flight of one part");
            });
            step("results: a CPU that is 80% busy is not called mostly idle", () =>
            {
                string said(int each) { string o = null; Analysed(new Dictionary<string, string[]> { ["pc-activity.csv"] = new[] { "time_s,cpu_each_logical_pct,game_cpu_pct_of_one_core" }.Concat(Enumerable.Range(1, 5).Select(s => $"{s},{each};{each};{each};{each},{each * 3}")).ToArray() }, (parts, json) => o = Text(parts, "CPU, every logical CPU")); return o; }
                if (said(80).Contains("mostly idle") || !said(15).Contains("mostly idle")) throw new Exception(said(80) + " / " + said(15));
            });
            step("results: a card whose use was not told is not called idle", () =>
            {
                string said(string use) { string o = null; Analysed(new Dictionary<string, string[]> { ["pc-activity.csv"] = new[] { "time_s,gpu_3d_pct,game_vram_mb" }.Concat(Enumerable.Range(1, 5).Select(s => $"{s},{use},4096")).ToArray() }, (parts, json) => o = Text(parts, "Graphics card")); return o; }
                if (said("").Contains("The CPU limits") || said("").Contains("has room") || !said("50").Contains("has room")) throw new Exception(said("") + " / " + said("50"));
            });
            step("results: ten card readings a second are drawn over their own seconds", () =>
            {
                var at = new DateTime(2026, 12, 20, 12, 0, 0); var card = new[] { "timestamp, power.draw [W]" }.Concat(Enumerable.Range(0, 100).Select(i => at.AddMilliseconds(100 * i).ToString("yyyy/MM/dd HH:mm:ss.fff", U.Inv) + ", 200"));
                Analysed(new Dictionary<string, string[]> { ["gpu.csv"] = card.ToArray(), ["pc-activity.csv"] = new[] { "time_s,gpu_3d_pct", "1,99", "2,99", "3,99" } }, (parts, json) =>
                {
                    var spec = parts.First(p => p.Chart == "analysis-nvidia.png").Spec; if (Math.Abs(spec.Xs.Last() - 9.9) > 0.001) throw new Exception($"100 readings in 10 s end at {spec.Xs.Last()} s");
                });
            });
            step("results: frames.md second by second shows a freeze as 0 and leaves the cut-off second out", () =>
            {
                var dir = Lab.R("deep-results-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    // Frames in seconds 0, 1 and 3 (none in second 2), and three frames of second 4.
                    var csv = Path.Combine(dir, "f.csv"); File.WriteAllLines(csv, new[] { "CPUStartTimeInMs,MsBetweenPresents" }.Concat(Enumerable.Range(0, 203).Where(i => i < 100 || i >= 150).Select(i => $"{20 * i},20")));
                    Frames.WriteDetail(csv, Path.Combine(dir, "none"), Path.Combine(dir, "none"), dir);
                    var rows = string.Join(" ", U.Lines(Path.Combine(dir, "frames.md")).SkipWhile(l => l != "## Second by second").TakeWhile(l => !l.StartsWith("## Every stutter")).Select(l => l.Split('|')).Where(c => c.Length > 3 && int.TryParse(c[1].Trim(), out _)).Select(c => c[1].Trim() + "=" + c[2].Trim()));
                    if (rows != "0=50 1=50 2=0 3=50") throw new Exception(rows);
                }
                finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
            });
            step("results: a Linux run's analysis speaks of Linux and its own frame timer", () =>
            {
                foreach (var linux in new[] { true, false }) OnSystem(linux, label =>
                {
                    var frames = new Dictionary<string, object> { ["fps_median"] = 50, ["gpu_busy_ms_median"] = 12 }; string timer = linux ? FrameTimer.Linux : FrameTimer.Windows, name = linux ? "Linux" : "Windows";
                    var mem = new[] { "time_s,game_committed_mb,game_in_ram_mb,windows_committed_mb,windows_commit_limit_mb,ram_free_mb", "5,100,100,99,100,1", "10,100,100,99,100,1" };
                    var waits = new[] { "thread_id,name,cpu_seconds,looks,context_switches_per_s,running_pct,lock_pct,source", $"7,main,3,100,5,60,40,{(linux ? "linux" : "exact")}" };
                    string[] run(string method, object bench) => new[] { Json.Write(new Dictionary<string, object> { ["label"] = label, ["result"] = "the game closed by itself", ["method"] = method, ["route_bench"] = bench, ["frames"] = frames }) };
                    Analysed(new Dictionary<string, string[]> { ["run.json"] = run(timer, null), ["memory.csv"] = mem, ["thread-waits.csv"] = waits }, (parts, json) =>
                    {
                        if (!Text(parts, "Frames").Contains("Whichever is higher")) throw new Exception("what limits the fps is not said: " + Text(parts, "Frames"));
                        if (!Text(parts, "Why it closed").Contains(name + " had 99%")) throw new Exception(Text(parts, "Why it closed"));
                        if (Text(parts, "What the game's threads wait for").Contains("approximately")) throw new Exception(Text(parts, "What the game's threads wait for"));
                    });
                    Analysed(new Dictionary<string, string[]> { ["run.json"] = run("RouteBench", new Dictionary<string, object>()) }, (parts, json) => { if (!Text(parts, "Frames").Contains("from " + timer)) throw new Exception(Text(parts, "Frames")); });
                });
            });
            step("results: ab_summary knows a run whose result could not be saved is over", () =>
            {
                var label = "deep-results-" + Guid.NewGuid().ToString("N"); var f = Lab.R(label + "-status.txt");
                try
                {
                    U.Write(f, "not saved: its result could not be written: disk full"); var o = AbSummary.Run(new List<string> { label }, new HashSet<string>(), null, 0.5, 5, null, true);
                    if (Json.S(((List<object>)o["runs"])[0], "status").StartsWith("running") || ((List<string>)o["flags"]).Any(x => x.Contains("not finished"))) throw new Exception(Json.Write(o["flags"], false));
                }
                finally { File.Delete(f); }
            });
            step("results: one usage-count file cut short does not hold back the others", () =>
            {
                var a = Lab.R("deep-results-a.json"); var z = Lab.R("deep-results-z.json"); var b = Lab.R("deep-results-b.json");
                try { U.Write(a, "{\n  \"kind\": \"run\",\n  "); U.Write(z, "\0\0\0\0"); U.Write(b, "{\"kind\":\"play\"}"); var e = Stats.Events(new[] { a, z, b }); if (e.Count != 1 || Json.S(e[0], "kind") != "play") throw new Exception(Json.Write(e, false)); }
                finally { File.Delete(a); File.Delete(z); File.Delete(b); }
            });
        }
    }
}
