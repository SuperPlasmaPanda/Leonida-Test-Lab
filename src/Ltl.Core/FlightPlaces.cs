// A camera flight through more than one place (road, city, coast, night: each a zone of its route file): a result for each,
// beside the whole flight's. One place can lose what another gains, and the whole flight's average hides it.
//   Of        each place's numbers, for run.json ("places"), from the frames already cut to the flight (FlightTrim)
//   Overall   the numbers of a flight through several places: the average of its places' own, each place counting the same. (All its frames
//             in one heap, the middle one would be of one place or the other, and jump between them.)
//   Compared  the places two setups both flew, their runs' averages side by side
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class FlightPlaces
    {
        // (Averaged: the numbers of a usual or a slow frame, which say something of one place only)
        static readonly string[] Averaged = { "fps_median", "fps_average", "fps_1pct_low", "fps_01pct_low", "fps_slowest_1pct", "frametime_median_ms", "frametime_p95_ms", "frametime_p99_ms",
            "cpu_busy_ms_median", "cpu_wait_ms_median", "gpu_busy_ms_median", "gpu_wait_ms_median", "gpu_latency_ms_median" };
        static readonly string[] Kept = new[] { "frames", "seconds", "stutters", "hitches", "frametime_max_ms", "limited_by" }.Concat(Averaged).ToArray();
        const double Hair = 1e-7;   // (seconds: the times are kept to a ten-thousandth of a ms)
        // null: one place only (the whole flight's numbers are its own), or the frames are not the flight's.
        public static List<object> Of(PmTable frames, IList<string> routeLog, double qpcPerSecond)
        {
            var zones = FlightTrim.Clocks(routeLog); if (zones.Count < 2 || frames == null || !frames.HasTimes) return null;
            var names = routeLog.Select(l => Regex.Match(l, @"bench route: zone (\d+) (.+) start\s*$")).Where(m => m.Success).GroupBy(m => int.Parse(m.Groups[1].Value)).OrderBy(g => g.Key).Select(g => g.Last().Groups[2].Value).ToList();
            if (names.Count != zones.Count) return null;
            // (the frames' times are those of the zones one after the other, from the flight's start: FlightTrim.Cut. Times() counts from the first
            // frame, which came a moment later: put back, or every part would begin that much too late)
            var at = frames.Times(); double lead = Enumerable.Range(0, frames.Count).Select(i => frames.N(i, "CPUStartTimeInMs")).Where(v => v >= 0).Min() / 1000 ?? 0;
            if (lead < (zones[0].Item2 - zones[0].Item1) / qpcPerSecond) for (int i = 0; i < at.Length; i++) at[i] += lead;
            var o = new List<object>(); double from = 0;
            for (int z = 0; z < zones.Count; z++)
            {
                double to = from + (zones[z].Item2 - zones[z].Item1) / qpcPerSecond; var own = frames.Part(i => (at[i] > from + Hair || z == 0) && (at[i] <= to + Hair || z == zones.Count - 1));   // (a frame at the very end of a part is that part's, as in FlightTrim.Cut)
                 var s = Frames.Stats(own);
                if (s != null) { var p = new Dictionary<string, object> { ["name"] = names[z] }; foreach (var k in Kept) if (s.TryGetValue(k, out var v)) p[k] = v; o.Add(p); }
                // (too few frames for numbers, a freeze of nearly the whole part: it stays in the list without any, so the run has no fps and is not counted)
                else o.Add(new Dictionary<string, object> { ["name"] = names[z], ["frames"] = Enumerable.Range(0, own.Count).Count(i => own.N(i, "MsBetweenPresents") > 0) });
                from = to;
            }
            return o;
        }

        internal static Dictionary<string, object> Overall(Dictionary<string, object> stats, List<object> places)
        {
            if (stats == null || places == null || places.Count < 2) return stats;
            foreach (var k in Averaged)
                if (places.All(p => Json.N(p, k) != null)) stats[k] = Math.Round(places.Average(p => Json.N(p, k).Value), 2); else stats.Remove(k);
            // (a stutter is one against the frames of its own place: the step to a slower street is none)
            foreach (var k in new[] { "stutters", "hitches" }) if (places.All(p => Json.N(p, k) != null)) stats[k] = (int)places.Sum(p => Json.N(p, k).Value);
            stats.Remove("limited_by"); Frames.LimitedBy(stats);
            stats["average_of_places"] = places.Count; return stats;
        }

        // How long the game's own update of a frame took, without its wait for the drawing (update_ms): a part's average, and over several
        // parts their average. The flight add-on reads the times the game itself writes down (tools/ltl-route-bench/src/chain.rs) and logs them
        // at each part's end. Nothing rather than a wrong number where a build changed the game's frame loop: every part must have its line, and
        // the updates in it must be as many, and with the wait and the time between two updates as long, as the frames the frame timer saw.
        static readonly Regex update = new Regex(@"bench route: zone (\d+) .+: update ([\d.]+) ms average, .+; waits ([\d.]+) ms average, .+; ([\d.]+) ms average between two updates; (\d+) frames, ");
        internal static void UpdateTime(Dictionary<string, object> stats, List<object> places, IEnumerable<string> routeLog)
        {
            if (stats == null) return;
            var parts = places ?? new List<object> { stats };
            var told = routeLog.Select(l => update.Match(l)).Where(m => m.Success).GroupBy(m => int.Parse(m.Groups[1].Value)).ToDictionary(g => g.Key, g => g.Last().Groups.Cast<Group>().Skip(2).Select(v => U.D(v.Value)).ToArray());
            bool same(double a, double b) => Math.Abs(a - b) <= 0.05 * b;
            bool fits(double[] t, object part) => Json.N(part, "frames") is double n && n > 0 && Json.N(part, "seconds") is double s && t[0] > 0 && same(t[3], n) && same(t[0] + t[1] + t[2], 1000 * s / n);
            if (told.Count != parts.Count || !parts.Select((p, i) => told.TryGetValue(i + 1, out var t) && fits(t, p)).All(ok => ok)) return;
            for (int i = 0; i < parts.Count; i++) ((Dictionary<string, object>)parts[i])["update_ms"] = Math.Round(told[i + 1][0], 1);
            stats["update_ms"] = Math.Round(told.Values.Average(t => t[0]), 1);
        }
        public const string UpdateSays = "How long the game's own update of a frame takes (people, cars, physics, scripts), without its wait for the drawing.\nClose to the whole frame time: the update holds the fps back, and a faster graphics card won't help. Lower is better.\nA wait for the graphics card inside a build's own code counts as update. Compare it only between tests on the same PC.";

        // The part of a benchmark that has no numbers of its own, or null.
        internal static string Missing(IDictionary<string, object> stats) => stats != null && stats.ContainsKey("average_of_places") && !stats.ContainsKey("fps_median") ? "a part of the benchmark has almost no frames" : null;

        // Where each part's frames lie among the run's kept ones (ms: every frame's time, 0: not told). One range over all of them where the run
        // has no parts, or they do not add up to these frames.
        internal static List<(string Name, int From, int To)> Ranges(double[] ms, IList<object> places)
        {
            var o = new List<(string, int, int)>(); int at = 0; ms ??= new double[0];
            foreach (var p in places ?? new List<object>())
            {
                int from = at; double left = Json.N(p, "frames") ?? 0;
                for (; at < ms.Length && left > 0; at++) if (ms[at] > 0) left--;
                if (left > 0 || at == from) return new List<(string, int, int)> { (null, 0, ms.Length) };
                o.Add((Json.S(p, "name"), from, at));
            }
            if (o.Count < 2 || ms.Skip(at).Any(v => v > 0)) return new List<(string, int, int)> { (null, 0, ms.Length) };
            o[^1] = (o[^1].Item1, o[^1].Item2, ms.Length); return o;
        }

        // A place's name as people read it.
        internal static string Shown(string name) => name == "downtown" ? "City" : RouteBench.Shown(name);

        // What a setup's runs (Setup.Labels: "a|b") had in each place, in the order it was flown; empty: one place only.
        internal static List<(string Name, double Fps, double Low)> Averages(string labels) => Sides(labels) is { Count: > 1 } all ? all.Select(p => (Shown(p.Key), p.Value.Fps, p.Value.Low)).ToList() : new List<(string, double, double)>();

        // place, average fps of each, their 1% lows (Setup.Labels: "a|b"); empty: not both flew the same places.
        public static List<(string Name, double A, double B, double LowA, double LowB)> Compared(string labelsA, string labelsB)
        {
            var a = Sides(labelsA); var b = Sides(labelsB);
            return a.Where(p => b.ContainsKey(p.Key)).Select(p => (Shown(p.Key), p.Value.Fps, b[p.Key].Fps, p.Value.Low, b[p.Key].Low)).ToList();
        }
        static Dictionary<string, (double Fps, double Low)> Sides(string labels)
        {
            var all = labels.Split('|').SelectMany(l => SavedResult.PlacesOf(l).Select(p => (Name: Json.S(p, "name"), Fps: Json.N(p, "fps_median") ?? 0, Low: Json.N(p, "fps_1pct_low") ?? 0)));
            return all.Where(p => p.Name != null && p.Fps > 0).GroupBy(p => p.Name).ToDictionary(g => g.Key, g => (Data.OfRuns(g.Select(p => p.Fps).ToList()), Data.OfRuns(g.Select(p => p.Low).ToList())));
        }
    }
}
