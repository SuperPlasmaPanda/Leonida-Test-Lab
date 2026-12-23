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
        // A zone that began again (the game's picture went black in it) counts from its last start.
        internal static List<Tuple<long, long>> Clocks(IEnumerable<string> routeLog)
        {
            var starts = new Dictionary<int, long>(); var zones = new SortedDictionary<int, Tuple<long, long>>();
            foreach (var l in routeLog ?? new string[0])
            {
                var m = Regex.Match(l ?? "", @"bench route: clock (\d+) (start|end) (-?\d+)\s*$");
                if (!m.Success) continue;
                int z = int.Parse(m.Groups[1].Value); long v = long.Parse(m.Groups[3].Value);
                if (m.Groups[2].Value == "start") { starts[z] = v; zones.Remove(z); }
                else if (starts.TryGetValue(z, out var s) && v > s) { zones[z] = Tuple.Create(s, v); starts.Remove(z); }
            }
            return zones.Values.ToList();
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
        // writes, shared, from the end of the file. (On Windows it writes UTF-16, with its mark, until the capture ends: two bytes a character.)
        internal static long LastQpc(string csv)
        {
            try
            {
                using (var fs = new FileStream(csv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var enc = fs.ReadByte() == 0xFF && fs.ReadByte() == 0xFE ? System.Text.Encoding.Unicode : System.Text.Encoding.UTF8; fs.Seek(0, SeekOrigin.Begin);
                    string head; using (var sr0 = new StreamReader(fs, enc, false, 4096, true)) head = sr0.ReadLine();
                    int qi = head == null ? -1 : Array.FindIndex(head.Split(','), h => h.Trim().StartsWith("CPUStartQPC", StringComparison.OrdinalIgnoreCase));
                    if (qi < 0) return 0;
                    long from = Math.Max(0, fs.Length - 32768) & ~1L; fs.Seek(from, SeekOrigin.Begin);
                    var tail = new StreamReader(fs, enc, false).ReadToEnd().Split('\n');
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

        // The PC's readings (pc-activity: one row a second, numbered from 1, and read by their row) from the flight's start,
        // `gap` seconds after they began, for `seconds`.
        internal static List<string> CutPc(IList<string> lines, double gap, double seconds)
        {
            int skip = (int)Math.Round(gap), most = (int)Math.Ceiling(seconds);
            return lines.Take(1).Concat(lines.Skip(1 + skip).Take(most).Select((l, i) => (i + 1).ToString(Inv) + l.Substring(Math.Max(0, l.IndexOf(','))))).ToList();
        }

        // The card's readings (each with this PC's time) that fall in the flight.
        internal static List<string> CutCard(IList<string> lines, DateTime startUtc, double seconds)
        {
            int at = lines.Count == 0 ? -1 : Array.FindIndex(lines[0].Split(','), h => h.Trim() == "timestamp"); if (at < 0) return lines.ToList();
            DateTime from = startUtc.ToLocalTime(), to = from.AddSeconds(seconds);
            return lines.Take(1).Concat(lines.Skip(1).Where(l =>
            {
                var p = l.Split(',');
                return p.Length > at && DateTime.TryParse(p[at], Inv, DateTimeStyles.None, out var t) && t >= from && t <= to;
            })).ToList();
        }

        // <run>-timed.txt with the flight's own start and length in place of the capture's.
        internal static List<string> Window(IList<string> lines, DateTime startUtc, double seconds)
        {
            DateTime.TryParse(U.Key(lines.ToArray(), "start_utc"), Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var began);
            return lines.Select(l => l.StartsWith("start_utc=") ? $"start_utc={startUtc:o}"
                : l.StartsWith("seconds=") ? "seconds=" + Math.Round(seconds).ToString(Inv)
                : l.StartsWith("from_s=") && int.TryParse(l.Substring(7), out var from) ? "from_s=" + (from + (int)Math.Round((startUtc - began).TotalSeconds)).ToString(Inv) : l).Concat(new[] { "flight_only=1" }).ToList();
        }

        // The readings that began with the capture (the PC's, the card's, and the timed window everything else is lined up by)
        // cut to the flight, as its frames are: they are read by the second, and second 0 of the frames is the flight's start.
        // null when done, else why not (what is not cut yet is then left as it was).
        internal static string CutReadings(string label, string routeLog)
        {
            try
            {
                var window = Lab.R(label + "-timed.txt"); var lines = U.Lines(window).Where(l => l != "").ToList();
                if (lines.Contains("flight_only=1")) return null;
                if (!DateTime.TryParse(U.Key(lines.ToArray(), "start_utc"), Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var began)) return "the start of the timing is not known";
                var zones = Clocks(File.ReadAllLines(routeLog)); double perSecond = System.Diagnostics.Stopwatch.Frequency;
                var start = DateTime.UtcNow.AddSeconds((zones[0].Item1 - System.Diagnostics.Stopwatch.GetTimestamp()) / perSecond);
                double seconds = (zones[zones.Count - 1].Item2 - zones[0].Item1) / perSecond, gap = (start - began).TotalSeconds;
                if (gap < 0) return "the flight began before the readings did";
                var pc = Lab.R(label + "-telemetry.csv"); var card = Lab.R(label + "-gpu.csv");
                if (File.Exists(pc)) File.WriteAllLines(pc, CutPc(File.ReadAllLines(pc), gap, seconds));
                if (File.Exists(card)) File.WriteAllLines(card, CutCard(File.ReadAllLines(card), start, seconds));
                File.WriteAllLines(window, Window(lines, start, seconds));
                return null;
            }
            catch (Exception e) { return e.Message; }
        }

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
