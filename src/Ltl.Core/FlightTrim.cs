// A camera flight timed like a deck spin: PresentMon records the whole flight (with --qpc_time, every frame's CPU start
// on Windows' performance counter), and the flight's own frames are cut out of it exactly. The route benchmark
// (ltl-route-bench.dll) logs the counter when each zone starts and ends ("bench route: clock <zone> start|end <qpc>"),
// so the frames kept are the frames whose CPU start falls inside a zone: the loading between zones is left out, as the
// route benchmark itself leaves it out. The cut file has PresentMon's usual CPUStartTimeInMs column (ms from the first
// zone's start, the zones one after the other with nothing between them), so everything that reads a deck spin's frames reads a flight's the same way.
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
                // (a zone goes on where the one before it ended: with the loading between them left in, it read as seconds without a frame, a freeze)
                int at = zones.FindIndex(z => r.Item1 > z.Item1 && r.Item1 <= z.Item2); if (at < 0) continue;
                var p = (string[])r.Item2.Clone(); p[qi] = ((r.Item1 - zones[at].Item1 + zones.Take(at).Sum(z => z.Item2 - z.Item1)) * 1000.0 / qpcPerSecond).ToString("0.0000", Inv);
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

        // Each zone's start and end in seconds from the first one's start.
        internal static List<(double From, double To)> Spans(List<Tuple<long, long>> zones, double qpcPerSecond) => zones.Select(z => ((z.Item1 - zones[0].Item1) / qpcPerSecond, (z.Item2 - zones[0].Item1) / qpcPerSecond)).ToList();
        // A moment (seconds from the first zone's start) in the flight's own seconds, those between two zones left out; null: it was between two.
        internal static double? Flown(IList<(double From, double To)> spans, double s)
        {
            double before = 0;
            foreach (var z in spans) { if (s < z.From) return z.From == 0 ? s : (double?)null; if (s <= z.To) return before + s - z.From; before += z.To - z.From; }
            return before + s - spans[spans.Count - 1].To;
        }
        // The zones written in a line of such a file: "0.000-30.000 60.000-100.000".
        internal static List<(double From, double To)> Zones(string[] lines, string key) =>
            (U.Key(lines, key) ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('-')).Where(x => x.Length == 2).Select(x => (U.D(x[0]), U.D(x[1]))).ToList();
        // The same by the run's -timed.txt, for a moment after its start_utc (one zone, or no flight: the moment itself).
        internal static double? Flown(string[] timed, double s)
        {
            var z = Zones(timed, "zones");
            return z.Count == 0 ? s : Flown(z, s);
        }

        // The PC's readings (pc-activity: one row a second, numbered from 1, and read by their row) of the flight's seconds; it
        // started `gap` seconds after they began.
        internal static List<string> CutPc(IList<string> lines, double gap, IList<(double From, double To)> spans)
        {
            var o = lines.Take(1).ToList(); int n = 0; double before = 0;
            foreach (var z in spans)
            {
                // (the first whole second of the flight that falls in this zone, and those after it)
                int skip = (int)Math.Round(gap + z.From - before); before += z.To - z.From;
                for (; n < before && 1 + skip + n < lines.Count; n++) { var l = lines[1 + skip + n]; o.Add((n + 1).ToString(Inv) + l.Substring(Math.Max(0, l.IndexOf(',')))); }
            }
            return o;
        }

        // The whole new file beside the old one, then in its place: a full disk leaves the old one as it was.
        static void Swap(string file, IEnumerable<string> lines)
        {
            var beside = file + ".new"; try { File.WriteAllLines(beside, lines); File.Move(beside, file, true); } finally { File.Delete(beside); }
        }
        // Several files, all or none: written beside the old ones first; one that can't take its place puts those before it back.
        static void SwapAll(List<(string File, List<string> Lines)> files)
        {
            int done = 0;
            try
            {
                foreach (var f in files) { File.WriteAllLines(f.File + ".new", f.Lines); File.Copy(f.File, f.File + ".was", true); }
                for (; done < files.Count; done++) File.Move(files[done].File + ".new", files[done].File, true);
            }
            catch { for (int i = 0; i < done; i++) File.Move(files[i].File + ".was", files[i].File, true); throw; }
            finally { foreach (var f in files) foreach (var end in new[] { ".new", ".was" }) try { File.Delete(f.File + end); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        }

        // How busy the game's threads were (GameThreads), in the flight's seconds only: the seconds as the PC's readings are, and the
        // averages of the busiest from those. (the others were never kept by the second: theirs stay those of the whole timing)
        internal static void CutThreads(string stem, double gap, IList<(double From, double To)> spans, List<(string File, List<string> Lines)> into = null)
        {
            var all = into ?? new List<(string File, List<string> Lines)>();
            string bySecond = stem + "-threads-by-second.csv", each = stem + "-threads.csv"; if (!File.Exists(bySecond) || !File.Exists(each)) return;
            var cut = CutPc(File.ReadAllLines(bySecond), gap, spans).ToList(); all.Add((bySecond, cut));
            var shares = new Dictionary<string, List<double>>(); var half = bySecond + ".cut"; List<Dictionary<string, string>> rows; try { File.WriteAllLines(half, cut); rows = U.Csv(half); } finally { File.Delete(half); }
            foreach (var r in rows) foreach (var k in r.Keys) if (System.Text.RegularExpressions.Regex.Match(k, @"(?:\(|^thread )(\d+)\)?$") is { Success: true } m)
            { if (!shares.TryGetValue(m.Groups[1].Value, out var l)) shares[m.Groups[1].Value] = l = new List<double>(); if (U.TryD(r[k], out var pct)) l.Add(pct); }
            var old = File.ReadAllLines(each); if (rows.Count == 0 || old.Length < 2) { if (into == null) SwapAll(all); return; }
            var now = old.Skip(1).Where(x => x != "").Select(x =>
            {
                var p = x.Split(','); if (p.Length < 5 || !shares.TryGetValue(p[0], out var l)) return (Row: x, Average: p.Length < 5 ? 0 : U.D(p[p.Length - 3]));
                double average = l.Count == 0 ? 0 : l.Average(); int n = p.Length;
                p[n - 3] = average.ToString("0.0", Inv); p[n - 2] = l.DefaultIfEmpty(0).Max().ToString("0.0", Inv); p[n - 1] = l.Count.ToString(Inv); return (Row: string.Join(",", p), Average: average);
            });
            all.Add((each, old.Take(1).Concat(now.OrderByDescending(x => x.Average).Select(x => x.Row)).ToList())); if (into == null) SwapAll(all);
        }

        // The card's readings (each with this PC's time) that fall in the flight, a later zone's told as if it followed at once.
        internal static List<string> CutCard(IList<string> lines, DateTime startUtc, IList<(double From, double To)> spans)
        {
            int at = lines.Count == 0 ? -1 : Array.FindIndex(lines[0].Split(','), h => h.Trim() == "timestamp"); if (at < 0) return lines.ToList();
            var from = startUtc.ToLocalTime(); var o = lines.Take(1).ToList();
            foreach (var l in lines.Skip(1))
            {
                var p = l.Split(','); if (p.Length <= at || !DateTime.TryParse(p[at], Inv, DateTimeStyles.None, out var t)) continue;
                double s = (t - from).TotalSeconds; if (s < 0 || s > spans[spans.Count - 1].To || !(Flown(spans, s) is double f)) continue;
                if (s - f > 0.0005) { p[at] = t.AddSeconds(f - s).ToString("yyyy/MM/dd HH:mm:ss.fff", Inv); o.Add(string.Join(",", p)); } else o.Add(l);
            }
            return o;
        }

        // <run>-timed.txt with the flight's own start and length in place of the capture's (its whole length, with what lies between
        // two zones: the game's log and memory are lined up by the clock), and where its zones are when it has more than one.
        internal static List<string> Window(IList<string> lines, DateTime startUtc, IList<(double From, double To)> spans)
        {
            double seconds = spans[spans.Count - 1].To;
            DateTime.TryParse(U.Key(lines.ToArray(), "start_utc"), Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var began);
            return lines.Where(l => !l.StartsWith("start_qpc=")).Select(l => l.StartsWith("start_utc=") ? $"start_utc={startUtc:o}"
                : l.StartsWith("seconds=") ? "seconds=" + Math.Round(seconds).ToString(Inv)
                : l.StartsWith("from_s=") && int.TryParse(l.Substring(7), out var from) ? "from_s=" + (from + (int)Math.Round((startUtc - began).TotalSeconds)).ToString(Inv) : l).Concat(spans.Count > 1 ? new[] { "zones=" + string.Join(" ", spans.Select(z => FormattableString.Invariant($"{z.From:0.000}-{z.To:0.000}"))) } : new string[0]).Concat(new[] { "flight_only=1" }).ToList();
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
                var zones = Clocks(File.ReadAllLines(routeLog)); if (zones.Count == 0) return "the route benchmark logged no zone clocks"; double perSecond = System.Diagnostics.Stopwatch.Frequency;
                // (by the counter as it stood when the readings began: the PC's clock can be set right while a test goes on)
                var start = long.TryParse(U.Key(lines.ToArray(), "start_qpc"), out var qpc) ? began.AddSeconds((zones[0].Item1 - qpc) / perSecond) : DateTime.UtcNow.AddSeconds((zones[0].Item1 - System.Diagnostics.Stopwatch.GetTimestamp()) / perSecond);
                double gap = (start - began).TotalSeconds; var spans = Spans(zones, perSecond);
                if (gap < 0) return "the flight began before the readings did";
                var pc = Lab.R(label + "-telemetry.csv"); var card = Lab.R(label + "-gpu.csv");
                var all = new List<(string File, List<string> Lines)>(); if (File.Exists(pc)) all.Add((pc, CutPc(File.ReadAllLines(pc), gap, spans).ToList()));
                CutThreads(Lab.R(label), gap, spans, all);
                if (File.Exists(card)) all.Add((card, CutCard(File.ReadAllLines(card), start, spans).ToList()));
                all.Add((window, Window(lines, start, spans))); SwapAll(all);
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
                Swap(csv, cut);
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
    }
}
