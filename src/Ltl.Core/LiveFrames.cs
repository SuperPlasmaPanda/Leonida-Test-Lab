// The overlay's sums, and a run's frames read while PresentMon still writes them. (Drawn by the window's Overlay.)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    // The overlay's rules, apart from the window (the regression checks call these).
    public static class OverlayMath
    {
        // What kind of stutter a told cause is, for its mark on the graph: shader, streaming, cpu, card or other.
        public static string Kind(string why)
        {
            var w = (why ?? "").ToLowerInvariant();
            return w.Contains("shader") || w.Contains("pipeline") || w.Contains("compil") ? "shader"
                : w.Contains("stream") || w.Contains("disk") || w.Contains("load") || w.Contains("memory made") || w.Contains("video memory") ? "streaming"
                : w.Contains("cpu") ? "cpu" : w.Contains("card") || w.Contains("graphics") || w.Contains("present") ? "card" : "other";
        }
        // Where a flight is, from what the runner writes as it goes (<run>-route-now.txt, RouteProgress): the part being timed and for how
        // long, or in the wait before a part which one comes and when. Ms: how much of the newest frames is that part's, 0 in a wait: the
        // overlay's average and lows are of a part's own frames, as the result is. null: nothing told.
        // A warm-up flies as the timed run does: said, or its first look at the numbers is taken for the result.
        public static string Named(string label, string text) => Runner.IsWarmUp(label) ? "Warm-up: " + text : text;
        public static (string Text, double Share, double Ms, string Part)? FlightNow(IList<string> told, DateTime now)
        {
            DateTime? At(string key) => DateTime.TryParse(U.Key(told, key), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : null;
            var part = U.Key(told, "part") ?? ""; var name = FlightPlaces.Shown(part); if (name == "") name = "Camera flight";
            if (At("next_utc") is DateTime next)
            {
                double left = Math.Ceiling((next - now).TotalSeconds);
                return ((U.Key(told, "again") != null ? "Second try. " : "") + $"Next: {char.ToLowerInvariant(name[0])}{name.Substring(1)} " + (left > 0 ? $"in {left:0} s" : "in a moment"), 0, 0, part);
            }
            if (!(At("start_utc") is DateTime start) || !U.TryD(U.Key(told, "seconds"), out var of) || of <= 0) return null;
            double s = Math.Max(0, Math.Min(of, (now - start).TotalSeconds)); return ($"{name} {Math.Floor(s):0} of {of:0} s", s / of, s * 1000, part);
        }
        // The best earlier result of the same test (its label without the last "-r2", "-a", "-b" or number), warm-ups left out; NaN when none.
        // part: of a run of several parts, that part's own.
        public static double BestEarlier(string label, string part = null)
        {
            string Test(string l) => System.Text.RegularExpressions.Regex.Replace(l, @"-(?:r\d+|round\d+|[a-z]|\d+)$", "");
            var test = Test(label); double best = double.NaN;
            foreach (var l in U.Lines(Lab.R("summary.csv")).Skip(1))
            {
                var c = l.Split(','); if (c.Length < 4 || c[0] == label || c[0].Contains("warm")) continue;
                if (Test(c[0]) != test) continue;
                if (double.TryParse(c[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f > 0)
                {
                    var parts = part == null ? null : SavedResult.PlacesOf(c[0]); if (parts?.Count > 1) f = parts.Where(p => Json.S(p, "name") == part).Select(p => Json.N(p, "fps_median") ?? 0).FirstOrDefault();
                    if (f > 0 && !(f <= best)) best = f;
                }
            }
            return best;
        }
        // The CPU work of one frame over all the game's threads, in ms (the live form of Frames.CpuTotal): its share of the whole PC's CPU, and the frame time.
        public static double? CpuTotal(double pctOfPc, int threads, double frameMs) => pctOfPc >= 0 && frameMs > 0 ? pctOfPc / 100 * threads * frameMs : (double?)null;
        // What holds the frame back, by PresentMon's busy times over the last second: the same rule as a run's analysis (Frames.Limit).
        public static string HeldBackBy(double frameMs, double cpuMs, double gpuMs)
        {
            return Frames.Limit(frameMs, cpuMs, gpuMs) switch { "GPU" => "graphics card", "CPU" => "CPU", "both" => "CPU and graphics card equally", "cap" => "the frame limit", _ => null };
        }

        // Why one frame took long: what the build said it was doing (with the hook), else memory, else which side was busy.
        // Which of these stutters the card timer means by one of so many ms at that moment; -1: none.
        internal static int Meant(System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<DateTime, string>> stutters, DateTime when, double ms) =>
            stutters.FindLastIndex(x => Math.Abs((x.Key - when).TotalSeconds) < 6 && System.Text.RegularExpressions.Regex.Match(x.Value, @"\((\d+) ms\)$") is { Success: true } m && Math.Abs(double.Parse(m.Groups[1].Value) - ms) <= 3);
        public static string StutterCause(bool compiling, bool loading, double vramFrac, double cpuMs, double gpuMs, bool streaming = false)
        {
            if (compiling) return "shader compile";
            if (loading) return "loading";
            if (streaming) return "streaming";
            if (vramFrac >= 0.97) return "video memory full";
            if (!double.IsNaN(gpuMs) && !double.IsNaN(cpuMs) && gpuMs > cpuMs * 1.15) return "graphics card spike";
            return "CPU stall";
        }

        // Whether frames are made beside the game's own: told by the frames themselves, or more on the screen than the game
        // handed over. Both counts over the same few seconds: the card timer counts a quarter of a second at a time, and one
        // long frame in it looked like frame generation. Null: not enough read yet.
        public static bool? FramesAdded(bool told, double handedFrames, double handedMs, double shownFrames, double shownMs) =>
            told ? true : handedMs < 2000 || shownMs < 1000 || handedFrames <= 0 ? (bool?)null : shownFrames / shownMs > 1.6 * handedFrames / handedMs;

        // A stutter's causes in plain words, each once: "134 MB video memory made, submit took 18 ms" is two.
        public static List<string> Causes(string why) => (why ?? "").Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => System.Text.RegularExpressions.Regex.Replace(p, @"\([^)]*\)|\d[\d.,]*\s*(ms|MB|GB|s)?\b", "").Replace("  ", " ").Trim()).Where(p => p != "")
            .Select(p => p.Contains("shader") && p.Contains("built") ? "Shaders built" : p.Contains("video memory made") ? "New video memory" : p.Contains("submit took") ? "Slow submit to the card" : p.Contains("present took") ? "Slow present"
                : p.Contains("game's own CPU work") ? "The game's own CPU work" : p.Contains("waited") ? "Waiting for the card" : char.ToUpperInvariant(p[0]) + p.Substring(1)).Distinct().ToList();

        // Where the overlay starts in a window and the room under it: below the game's health and stamina bars. The game lays its bars
        // out in a 16:9 area in the middle of its picture. The ultrawide add-on moves them to a 4:3 picture's own corner; a build that
        // only draws a taller picture (its pack's shape_size) leaves them where they are (barsStay16x9).
        // (measured at 1152 high: the icons' left edge 34 px in, the third bar's foot at 114 px, 15 px between bars: the overlay
        // starts one such gap below it. nativ64 at 1600x1200: edge 27 px in, foot 87 px below the 16:9 area's top, as at 900 high)
        public static (double Left, double Top, double Room) Place(double width, double height, double aspect, bool barsStay16x9)
        {
            if (aspect <= 0.5) aspect = 16.0 / 9;
            double picW = Math.Min(width, height * aspect), picH = picW / aspect, offX = (width - picW) / 2, offY = (height - picH) / 2;
            double barsH = barsStay16x9 && aspect < 1.7 ? picW * 9 / 16 : picH, down = (picH - barsH) / 2 + Math.Max(12, barsH * 0.112);
            return (offX + Math.Max(12, barsH * 0.0295), offY + down, picH - down - Math.Max(12, picH * 0.03));
        }

        // How much a panel this high is shrunk to fit the room under the game's bars: whole wherever it can be, never cut off.
        public static double Fit(double need, double room) => need > room && room > 100 ? room / need : 1;

        // 1% low as benchmarks count it: 1000 over the 99th percentile frame time.
        public static double Low1(IList<double> ms) => Low(ms, 0.99, 10);
        // 0.1% low the same way (1000 over the 99.9th percentile), once there are enough frames for it to mean something.
        public static double Low01(IList<double> ms) => Low(ms, 0.999, Frames.FramesForLow01);
        static double Low(IList<double> ms, double pct, int min)
        {
            if (ms.Count < min) return double.NaN;
            var s = ms.OrderBy(v => v).ToArray(); return 1000 / s[Math.Min(s.Length - 1, (int)Math.Floor(s.Length * pct))];
        }
    }

    // Names by how much each has (a card pass's time, a kind of video memory), in an order that holds still: one passes the one
    // above it only when it is clearly more, so two that are about equal do not swap places at every reading.
    sealed class SteadyOrder
    {
        readonly List<string> order = new List<string>();
        public List<string> Of(Dictionary<string, double> now)
        {
            order.RemoveAll(n => !now.ContainsKey(n)); order.AddRange(now.Where(x => !order.Contains(x.Key)).OrderByDescending(x => x.Value).Select(x => x.Key).ToList());
            for (int i = 1; i < order.Count; i++) for (int j = i; j > 0 && now[order[j]] > now[order[j - 1]] * 1.15 + 0.02; j--) (order[j], order[j - 1]) = (order[j - 1], order[j]);
            return order.ToList();
        }
    }

    // The card's time by pass for the overlay: the mean of the last two seconds, in a steady order.
    sealed class CardSplit
    {
        readonly Queue<List<CardNames.Row>> last = new Queue<List<CardNames.Row>>(); readonly SteadyOrder steady = new SteadyOrder();
        public void Add(HookSnapshot s) { var r = CardNames.Breakdown(s.Entries, 0); if (r.Count == 0) return; last.Enqueue(r); while (last.Count > 8) last.Dequeue(); }
        public void Clear() => last.Clear();
        // The heaviest ones (never one that would say 0.0 ms), then what is left of the card's busy time.
        public (List<(string Name, double Ms)> Top, double Left)? Now(int most, double busyMs)
        {
            if (last.Count == 0) return null;
            var by = last.SelectMany(x => x).GroupBy(r => r.Name).ToDictionary(g => g.Key, g => g.ToList()); var ms = by.ToDictionary(x => x.Key, x => x.Value.Sum(r => r.Ms) / last.Count);
            string Top(List<CardNames.Row> l)
            {
                var p = l.SelectMany(r => r.Pieces).GroupBy(x => x.Key).OrderByDescending(g => g.Sum(x => x.Value)).FirstOrDefault(); if (p != null) return "mostly " + p.Key.ToLowerInvariant();
                return l.Where(r => r.Top != null).GroupBy(r => r.Top).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
            }
            var top = steady.Of(ms).Where(n => ms[n] >= 0.05).Take(most).ToList();
            return (top.Select(n => (n + (Top(by[n]) is string t ? "  \u00B7  " + t : ""), ms[n])).ToList(), Math.Max(0, Math.Max(busyMs, ms.Values.Sum()) - top.Sum(n => ms[n])));
        }
    }

    // The overlay's lines (what each means: Ui\Overlay.cs). A row stays once it has been there, with a dash while it has no number,
    // so the panel keeps its size while it is read.
    sealed class OverlayLines
    {
        public const string None = "\u2013"; readonly HashSet<string> seen = new HashSet<string>(); public List<string> All = new List<string>();
        public void Begin() => All = new List<string>();
        public void Add(string line) => All.Add(line);
        // value null: no number now. always: there from the start; else from its first number on.
        public void Row(string name, string value, string mark = "", string spark = "", bool always = false, string none = null)
        {
            if (value == null && !always && !seen.Contains(name)) return; seen.Add(name);
            All.Add($"R|{name}|{value ?? none ?? None}|{(value == null ? "" : mark)}|{spark}");
        }
        public void Empty(int rows) { for (int i = 0; i < rows; i++) All.Add("E"); }
    }

    // How the overlay's frame times come in after it asked for them, in words for the Lab's events, and only when they are late: Max
    // saw "Waiting for frames" for over half a minute (24 Dec 2026) while the game drew all along, and nothing had been written
    // down that tells why. What the numbers point at: all of them at once and the newest from just now: something was stuck and let
    // go. Still as far behind ten seconds later: PresentMon holds them back (it keeps up to 2,048 finished frames).
    sealed class LiveStart
    {
        const double Late = 5, Waiting = 15, Again = 10;
        double looked = double.NaN, late = double.NaN; bool told, over;
        // seconds: since the capture was asked for. added: the rows of this look. timerFps: what the Lab's card timer counts, 0 for nothing.
        public string Look(double seconds, IList<LiveFrames.F> added, long bytes, double timerFps)
        {
            if (over) return null;
            // (the overlay was off or the Lab stood still: rows that waited for the reader are not late)
            if (seconds - looked > 2) { over = true; return null; }
            looked = seconds;
            if (double.IsNaN(late))
            {
                if (added.Count == 0)
                {
                    if (told || seconds < Waiting) return null; told = true;
                    return FormattableString.Invariant($"overlay: no frame times {seconds:0} s after asking (their file: {bytes} bytes, the card timer: {timerFps:0} fps)");
                }
                // (a row's time counts from the start of the capture. On Linux the file starts 30 s earlier: never late there)
                double waited = seconds - added[0].T / 1000; if (!(waited > Late)) { over = true; return null; }
                late = seconds; return FormattableString.Invariant($"overlay: the first frame times came {seconds:0.0} s after asking, {waited:0.0} s late: {added.Count} at once, the newest {Behind(seconds, added):0.0} s behind (the card timer: {timerFps:0} fps)");
            }
            if (seconds - late < Again || added.Count == 0) return null;
            over = true; return FormattableString.Invariant($"overlay: {seconds - late:0} s later its frame times are {Behind(seconds, added):0.0} s behind");
        }
        static double Behind(double seconds, IList<LiveFrames.F> added) => seconds - added[added.Count - 1].T / 1000;
    }

    // PresentMon's live file, read as it grows.
    sealed class LiveFrames
    {
        public struct F { public double T, Ms, Cpu, Gpu, ToScreen, Shown, Latency, CpuWait, GpuWait, AnimErr; public bool Dropped, Generated, Told; }   // (Told: whether it was shown is known, one way or the other)
        readonly string path; long pos; string partial = ""; Encoding enc = Encoding.UTF8; double tScale = 1; int iT = -1, iMs = -1, iCpu = -1, iGpu = -1, iShow = -1, iTaken = -1, iDisp = -1, iLat = -1, iCw = -1, iGw = -1, iAe = -1, iType = -1, iMode = -1, iSync = -1, iTear = -1;
        // How the frames reach the screen, from the last frame read: PresentMon's present mode, sync interval and tearing.
        public string PresentMode = "", Sync = "", Tearing = "";
        public readonly List<F> Frames = new List<F>();   // (the last 60 s)
        public LiveFrames(string path) { this.path = path; }

        // (its first bytes, the header and the first frame's times: a new capture in the old one's place begins otherwise, whatever its size)
        const int Start = 2048; byte[] start;
        bool SameStart(Stream s) { if (start == null) return true; var now = new byte[start.Length]; s.Seek(0, SeekOrigin.Begin); return s.ReadAtLeast(now, now.Length, false) == now.Length && now.AsSpan().SequenceEqual(start); }
        // New frames since the last call; false when the file is not there yet.
        public bool Update(List<F> added)
        {
            if (!File.Exists(path)) return false;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long len = fs.Length;
                if (len < pos || (pos > 0 && !SameStart(fs))) { start = null; PresentMode = Sync = Tearing = ""; pos = 0; partial = ""; iT = -1; tScale = 1; enc = Encoding.UTF8; Frames.Clear(); }   // (rewritten: a flight run's capture is cut to the flight when it ends)
                if (len == pos) return true;
                fs.Seek(pos, SeekOrigin.Begin); var buf = new byte[len - pos]; int got = fs.Read(buf, 0, buf.Length);
                // PresentMon writes its standard output as UTF-16 (with its mark): whole characters only, then
                if (pos == 0 && got == 1) return true;
                if (start == null || start.Length < Start) start = pos == 0 ? buf.AsSpan(0, Math.Min(got, Start)).ToArray() : start;
                int skip = 0;
                if (pos == 0 && got >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) { enc = Encoding.Unicode; skip = 2; }
                if (enc == Encoding.Unicode) got -= (got - skip) % 2;
                pos += got;
                var text = partial + enc.GetString(buf, skip, got - skip); int last = text.LastIndexOf('\n');
                partial = last < 0 ? text : text.Substring(last + 1); if (last < 0) return true;
                foreach (var raw in text.Substring(0, last).Split('\n'))
                {
                    var l = raw.TrimEnd('\r').Trim('\uFEFF'); if (l == "") continue; var c = l.Contains('"') ? U.CsvRows(l)[0] : l.Split(',');   // (quoted: a game's file name with a comma in it)
                    if (iT < 0) { var h = c.ToList(); iT = h.IndexOf("TimeInMs"); iMs = h.IndexOf("MsBetweenPresents"); iCpu = h.IndexOf("MsCPUBusy"); iGpu = h.IndexOf("MsGPUBusy"); iShow = h.IndexOf("MsUntilDisplayed"); iTaken = h.IndexOf("MsUntilTaken");
                        iDisp = h.IndexOf("MsBetweenDisplayChange"); iLat = Math.Max(h.IndexOf("MsAllInputToPhotonLatency"), h.IndexOf("MsAllInputUntilTaken")); iCw = h.IndexOf("MsCPUWait"); iGw = h.IndexOf("MsGPUWait"); iAe = h.IndexOf("MsAnimationError");
                        iType = h.IndexOf("FrameType"); iMode = h.IndexOf("PresentMode"); iSync = h.IndexOf("SyncInterval"); iTear = h.IndexOf("AllowsTearing");
                        if (iT < 0) { iT = h.IndexOf("TimeInSeconds"); tScale = PmTable.TimeInSecondsIsMs(h) ? 1 : 1000; }
                        // (a flight run's capture is in QPC ticks, --qpc_time: TimeInMs is then missing, and without a time every
                        // frame's was NaN, so the overlay said "Waiting for frames" for the whole flight)
                        if (iT < 0) { iT = h.IndexOf("TimeInQPC"); tScale = 1000.0 / System.Diagnostics.Stopwatch.Frequency; }
                        continue; }
                    if (c.Length <= Math.Max(iT, iMs)) continue;
                    double N(int i) => i >= 0 && i < c.Length && double.TryParse(c[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
                    string S(int i) => i >= 0 && i < c.Length ? c[i] : "";
                    var f = new F { T = N(iT) * tScale, Ms = N(iMs), Cpu = N(iCpu), Gpu = N(iGpu), ToScreen = N(iShow), Shown = N(iDisp), Latency = N(iLat), CpuWait = N(iCw), GpuWait = N(iGw), AnimErr = N(iAe) };
                    if (!(f.Ms > 0)) continue;
                    int iSeen = iShow >= 0 ? iShow : iTaken; f.Dropped = iSeen >= 0 && iSeen < c.Length && c[iSeen] == "NA"; f.Told = iSeen >= 0 && iSeen < c.Length && c[iSeen] != "";   // (never reached the screen: PresentMon writes NA)
                    f.Generated = FrameGen.KindOf(S(iType)) == FrameGen.Kind.Generated;
                    if (S(iMode) != "") PresentMode = S(iMode); if (S(iSync) != "") Sync = S(iSync); if (S(iTear) != "") Tearing = S(iTear);
                    Frames.Add(f); added?.Add(f);
                }
            }
            if (Frames.Count > 0) { var cut = Frames[Frames.Count - 1].T - 60000; int drop = Frames.FindIndex(x => x.T >= cut); if (drop > 0) Frames.RemoveRange(0, drop); }
            return true;
        }
        // Frames that reached the screen, per second, and how many were made in that time; null: nobody tells. The frames before the
        // first one that was told are left out (nobody listened yet). One untold after that was not on the screen in time: the
        // frame timer waits 0.25 s for the answer. It is never counted as shown.
        public (double Shown, double Made)? OnScreen(double ms)
        {
            int first = Frames.FindIndex(x => x.Told); if (first < 0) return null; double from = Math.Max(Frames[first].T, Frames[Frames.Count - 1].T - ms);
            var l = Frames.Where(x => x.T >= from).ToList(); double span = l.Sum(x => x.Ms); if (l.Count <= 5 || span <= 0) return null;
            return (l.Count(x => x.Told && !x.Dropped) * 1000 / span, l.Count * 1000 / span);
        }
        public IEnumerable<F> Last(double ms) { if (Frames.Count == 0) return Enumerable.Empty<F>(); var from = Frames[Frames.Count - 1].T - ms; return Frames.Where(x => x.T >= from); }
    }
}
