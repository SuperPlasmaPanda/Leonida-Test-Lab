// A camera flight timed like a deck spin: PresentMon records the whole flight (with --qpc_time, every frame's CPU start
// on Windows' performance counter), and the flight's own frames are cut out of it exactly. The route benchmark
// (ltl-route-bench.dll) logs the counter when each zone starts and ends ("bench route: clock <zone> start|end <qpc>"),
// so the frames kept are the frames whose CPU start falls inside a zone: the loading between zones is left out, as the
// route benchmark itself leaves it out. The cut file has PresentMon's usual CPUStartTimeInMs column (ms from the first
// zone's start), so everything that reads a deck spin's frames reads a flight's the same way.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class FlightTrim
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // The zones' counter values from the route log, in order. Empty when the route benchmark logs none (an older DLL).
        internal static List<Tuple<long, long>> Clocks(IEnumerable<string> routeLog)
        {
            var starts = new Dictionary<int, long>(); var zones = new List<Tuple<long, long>>();
            foreach (var l in routeLog ?? new string[0])
            {
                var m = Regex.Match(l ?? "", @"bench route: clock (\d+) (start|end) (-?\d+)\s*$");
                if (!m.Success) continue;
                int z = int.Parse(m.Groups[1].Value); long v = long.Parse(m.Groups[3].Value);
                if (m.Groups[2].Value == "start") starts[z] = v;
                else if (starts.TryGetValue(z, out var s) && v > s) { zones.Add(Tuple.Create(s, v)); starts.Remove(z); }
            }
            return zones;
        }

        // The capture's lines cut to the zones. Throws with the reason when it cannot be done exactly: no counter column,
        // or a capture that started after the first zone or ended before the last one.
        internal static List<string> Cut(IList<string> lines, List<Tuple<long, long>> zones, double qpcPerSecond)
        {
            if (zones == null || zones.Count == 0) throw new InvalidDataException("the route benchmark logged no zone clocks");
            if (lines == null || lines.Count < 2) throw new InvalidDataException($"{FrameTimer.Name} recorded no frames");
            var head = lines[0].Split(','); int qi = Array.FindIndex(head, h => h.Trim().StartsWith("CPUStartQPC", StringComparison.OrdinalIgnoreCase));
            if (qi < 0) throw new InvalidDataException($"{FrameTimer.Name}'s file has no CPUStartQPC column (the frames' times are not in this PC's clock ticks)");
            head[qi] = "CPUStartTimeInMs";
            var rows = new List<Tuple<long, string[]>>();
            foreach (var l in lines.Skip(1))
            {
                if (string.IsNullOrWhiteSpace(l)) continue;
                var p = l.Split(','); if (p.Length <= qi || !long.TryParse(p[qi].Trim(), NumberStyles.Integer, Inv, out var q)) continue;
                rows.Add(Tuple.Create(q, p));
            }
            if (rows.Count == 0) throw new InvalidDataException($"{FrameTimer.Name} recorded no frames");
            long first = rows.Min(r => r.Item1), last = rows.Max(r => r.Item1), z0 = zones[0].Item1;
            if (first > z0) throw new InvalidDataException($"{FrameTimer.Name} started {(first - z0) / qpcPerSecond:0.0} s after the flight did");
            if (last < zones[zones.Count - 1].Item2) throw new InvalidDataException($"{FrameTimer.Name} stopped {(zones[zones.Count - 1].Item2 - last) / qpcPerSecond:0.0} s before the flight ended");
            var outl = new List<string> { string.Join(",", head) };
            foreach (var r in rows)
            {
                if (!zones.Any(z => r.Item1 > z.Item1 && r.Item1 <= z.Item2)) continue;
                var p = (string[])r.Item2.Clone(); p[qi] = ((r.Item1 - z0) * 1000.0 / qpcPerSecond).ToString("0.0000", Inv);
                outl.Add(string.Join(",", p));
            }
            if (outl.Count < 2) throw new InvalidDataException("no frame fell inside the flight");
            return outl;
        }

        // The counter value of the last frame PresentMon has written so far (0 when none can be read yet): read while it still
        // writes, shared, from the end of the file.
        internal static long LastQpc(string csv)
        {
            try
            {
                using (var fs = new FileStream(csv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    string head; using (var sr0 = new StreamReader(fs, System.Text.Encoding.UTF8, false, 4096, true)) head = sr0.ReadLine();
                    int qi = head == null ? -1 : Array.FindIndex(head.Split(','), h => h.Trim().StartsWith("CPUStartQPC", StringComparison.OrdinalIgnoreCase));
                    if (qi < 0) return 0;
                    long from = Math.Max(0, fs.Length - 16384); fs.Seek(from, SeekOrigin.Begin);
                    var tail = new StreamReader(fs).ReadToEnd().Split('\n');
                    // (whole lines only: the last piece may be half written, the first cut by the seek)
                    for (int i = tail.Length - 2; i >= (from > 0 ? 1 : 0); i--)
                    {
                        var p = tail[i].Split(',');
                        if (p.Length > qi && long.TryParse(p[qi].Trim(), NumberStyles.Integer, Inv, out var q)) return q;
                    }
                    return 0;
                }
            }
            catch { return 0; }
        }

        // The flight's seconds (the zones' lengths added up).
        internal static double Seconds(List<Tuple<long, long>> zones, double qpcPerSecond) => zones.Sum(z => (z.Item2 - z.Item1) / qpcPerSecond);

        // Cuts <run>-presentmon.csv in place (the whole capture is kept as <run>-presentmon-whole.csv). null when done,
        // else why not (the file is then left as it was).
        internal static string CutFile(string csv, string routeLog, out double seconds)
        {
            seconds = 0;
            try
            {
                var zones = Clocks(File.Exists(routeLog) ? File.ReadAllLines(routeLog) : null);
                var cut = Cut(File.ReadAllLines(csv), zones, System.Diagnostics.Stopwatch.Frequency);
                seconds = Seconds(zones, System.Diagnostics.Stopwatch.Frequency);
                var whole = Path.Combine(Path.GetDirectoryName(csv), Path.GetFileNameWithoutExtension(csv) + "-whole.csv");
                File.Copy(csv, whole, true);
                File.WriteAllLines(csv, cut);
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
    }
}
