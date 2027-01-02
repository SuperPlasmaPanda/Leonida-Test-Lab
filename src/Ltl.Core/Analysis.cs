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
        internal static List<string> ReadLogMetrics(string[] info, string path, Dictionary<string, double> logTimes)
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
                    if (name != null && BuildMap.OfOneFrame(k.Key, i + 1)) logTimes[name] = Math.Round(mdv, 3, MidpointRounding.AwayFromZero);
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
        internal static double Shader(Dictionary<string, string> second) => U.TryD(second.Get("game_shader_write_mb_s"), out var v) ? v : -1;
        // (one at a time for each run: the window and the end of a test can ask at once. Its earlier charts go once its files could be read)
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> writing = new(StringComparer.OrdinalIgnoreCase);
        public static List<Part> Write(string dir)
        {
            lock (writing.GetOrAdd(Path.GetFullPath(dir), _ => new object()))
            {
                var run = new AnalysisRun(dir); foreach (var old in Directory.GetFiles(dir, "analysis-*.png")) try { File.Delete(old); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                return run.Write();
            }
        }
    }
}
