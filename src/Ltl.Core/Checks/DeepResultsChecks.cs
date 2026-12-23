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
            step("results: a first second without a memory reading is not gigabytes loaded", () =>
            {
                var pc = new[] { "time_s,game_disk_read_mb_s,game_vram_mb,game_shared_gpu_mb" }.Concat(Enumerable.Range(1, 10).Select(s => s == 1 ? "1,0,," : $"{s},0,{6000 + s},300"));
                Analysed(new Dictionary<string, string[]> { ["frametimes.csv"] = Timed(10, 1500), ["pc-activity.csv"] = pc.ToArray() }, (parts, json) =>
                {
                    var up = Json.At(json, "upload_traffic"); if (Json.N(up, "card_memory_growth_mb") != 8 || Json.N(up, "burst_seconds") != 0) throw new Exception("growth: " + Json.Write(up, false));
                    var cause = Json.S(Json.L(json, "stutter_causes")[0], "cause"); if (cause != "CPU spike") throw new Exception("cause: " + cause);
                });
            });
        }
    }
}
