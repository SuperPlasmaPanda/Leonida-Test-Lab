// Where on a camera flight the stutters are, and whether they come back. Every run of a flight is at the same place at the same
// second, so a stutter seen at one second in two runs or more belongs to that place (something loaded or built there each time),
// while one that only the first run had is most likely shaders being made: later runs find them ready.
//   Of      the places of a run and the earlier and later runs of its build and test, from their frame times
//   Where   the camera's place at a second of the flight, from the route file
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class StutterPlaces
    {
        const double Near = 0.5;   // seconds: stutters this close to the first of a place are at that place
        public sealed class Place { public double At, WorstMs; public List<int> Runs = new List<int>(); }   // (Runs: which ones, 0 the earliest)
        public sealed class Found
        {
            public List<string> Labels = new List<string>(); public List<Place> Places = new List<Place>(); public double Seconds;
            // In half of the runs or more, and in two at least.
            public bool Returns(Place p) => p.Runs.Count >= 2 && 2 * p.Runs.Count >= Labels.Count;
            public bool OnlyFirst(Place p) => Labels.Count >= 2 && p.Runs.Count == 1 && p.Runs[0] == 0;
            // So many stutters that some meet by chance: over a quarter of the flight is within reach of one, in the middle run.
            public bool Crowded { get { var n = Enumerable.Range(0, Labels.Count).Select(r => Places.Count(p => p.Runs.Contains(r))).OrderBy(x => x).ToList(); return Seconds > 0 && n.Count > 0 && n[n.Count / 2] * 2 * Near > Seconds / 4; } }
        }

        // Pure. runs: each run's stutters (second of the flight, length in ms), the earliest run first.
        internal static List<Place> Group(IList<List<(double At, double Ms)>> runs)
        {
            var places = new List<Place>(); Place now = null;
            foreach (var (at, ms, run) in runs.SelectMany((l, i) => l.Select(s => (s.At, s.Ms, Run: i))).OrderBy(s => s.At))
            {
                if (now == null || at - now.At > Near) places.Add(now = new Place { At = at });
                now.WorstMs = Math.Max(now.WorstMs, ms); if (!now.Runs.Contains(run)) now.Runs.Add(run);
            }
            return places;
        }
        // One run's stutters: neighbouring slow frames are one, at its first frame, as long as its longest.
        internal static List<(double At, double Ms)> InRun(double[] times, double[] ms, IList<object> places = null)
        {
            var slow = Frames.Slow(ms, places); var l = new List<(double, double)>();
            for (int i = 0; i < ms.Length; i++) if (slow[i] && (i == 0 || !slow[i - 1])) { double worst = 0; for (int j = i; j < ms.Length && slow[j]; j++) worst = Math.Max(worst, ms[j]); l.Add((times[i], worst)); }
            return l;
        }

        // dir: the run's own folder; its build's and test's other runs lie beside it. null: no flight, or no frame times.
        public static Found Of(string dir)
        {
            var mine = Json.Parse(U.Read(Path.Combine(dir, "run.json"))); if (string.IsNullOrEmpty(Json.S(mine, "route"))) return null;
            var kind = RunKind.Of(Json.S(mine, "label"), mine).Key; var f = new Found(); var runs = new List<List<(double, double)>>();
            // (while its report is being written the run lies in .ltl-export\<id>, one folder deeper than the others)
            var over = Path.GetDirectoryName(Path.GetFullPath(dir)); if (Path.GetFileName(over) == ".ltl-export") over = Path.GetDirectoryName(over);
            var beside = Directory.GetDirectories(over).Append(Path.GetFullPath(dir)).Distinct().Select(d => (Dir: d, Run: RunValid.Read(d)))
                // (this run's own earlier report, when it is written a second time, is not another flight)
                .Where(x => Path.GetFullPath(x.Dir) == Path.GetFullPath(dir) || Json.S(x.Run, "label") != Json.S(mine, "label"))
                .Where(x => x.Run != null && Json.S(x.Run, "integrity_issue") == null && kind != null && RunKind.Of(Json.S(x.Run, "label"), x.Run).Key == kind || Path.GetFullPath(x.Dir) == Path.GetFullPath(dir)).OrderBy(x => Json.S(x.Run, "started"), StringComparer.Ordinal);
            foreach (var (d, run) in beside)
            {
                var t = PmTable.Load(Path.Combine(d, "frametimes.csv")); if (t == null || t.Count == 0 || !t.HasTimes) continue;
                var ms = Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).ToArray();
                f.Labels.Add(Json.S(run, "label")); runs.Add(InRun(t.Times(), ms, Json.L(run, "places"))); f.Seconds = Math.Max(f.Seconds, ms.Sum() / 1000);
            }
            if (runs.Count == 0) return null;
            f.Places = Group(runs); return f;
        }

        // The camera at this second of a flight: how far along its path, and where on the map; null: past its end, or a zone without points.
        // (straight from point to point, as it flies; the zones one after the other, as their frames are kept)
        public static string Where(IEnumerable<string> route, double second)
        {
            double from = 0; string zone = null; double length = 0; var points = new List<double[]>();
            string Here()
            {
                if (zone == null || second < from || second > from + length || points.Count == 0) return null;
                double t = second - from, along = 0; var a = points[0];
                foreach (var b in points.Skip(1))
                {
                    double gap = Math.Sqrt(Enumerable.Range(1, 3).Sum(i => (b[i] - a[i]) * (b[i] - a[i])));
                    if (t <= b[0]) { double part = b[0] > a[0] ? Math.Max(0, (t - a[0]) / (b[0] - a[0])) : 1; return Said(zone, along + part * gap, a[1] + part * (b[1] - a[1]), a[2] + part * (b[2] - a[2])); }
                    along += gap; a = b;
                }
                return Said(zone, along, a[1], a[2]);
            }
            foreach (var l in route)
            {
                var p = l.Split((char[])null, StringSplitOptions.RemoveEmptyEntries); if (p.Length == 0) continue;
                if (p[0] == "zone" && p.Length >= 3) { if (Here() is string s) return s; from += length; zone = p[1]; length = U.D(p[2]); points.Clear(); }
                else if (p[0] == "p" && p.Length >= 5) points.Add(p.Skip(1).Take(4).Select(x => U.D(x)).ToArray());
            }
            return Here();
        }
        static string Said(string zone, double metres, double x, double y) => $"{zone}, {U.F(metres, "0")} m along ({U.F(x, "0")}, {U.F(y, "0")})";

        // For the analysis: what it says, its table and its numbers. false: nothing to say.
        public static bool Words(string dir, out string said, out List<string> table, out List<object> json)
        {
            said = null; table = null; json = null; var f = Of(dir); if (f == null || f.Places.Count == 0) return false;
            var file = RouteBench.Route(Json.S(Json.Parse(U.Read(Path.Combine(dir, "run.json"))), "route")); var route = File.Exists(file) ? File.ReadAllLines(file) : new string[0];
            int n = f.Labels.Count; string Kind(Place p) => f.Returns(p) ? "comes back" : f.OnlyFirst(p) ? "only in the first run" : n > 1 ? "not every run" : "one run so far";
            int back = f.Places.Count(f.Returns), first = f.Places.Count(f.OnlyFirst);
            said = n == 1 ? "Where on the flight this run stuttered. With a second run of the same flight, this says which places stutter every time."
                : $"{n} runs of this flight, laid over each other: {back} place{(back == 1 ? "" : "s")} where the stutter comes back (something is loaded or built there each time: worth fixing), {first} that only the first run had (most likely shaders being made), {f.Places.Count - back - first} by chance or now and then."
                    + (f.Crowded ? " There are so many stutters that some fall on the same place by chance." : "");
            table = new List<string> { "| At second | Place | Longest frame (ms) | Runs | |", "|---|---|---|---|---|" };
            foreach (var p in f.Places.OrderByDescending(f.Returns).ThenByDescending(p => p.Runs.Count).ThenByDescending(p => p.WorstMs).Take(20)) table.Add($"| {U.F(p.At, "0.0")} | {Where(route, p.At) ?? "-"} | {U.F(p.WorstMs, "0")} | {p.Runs.Count} of {n} | {Kind(p)} |");
            json = f.Places.Select(p => (object)new Dictionary<string, object> { ["at_s"] = Math.Round(p.At, 1), ["place"] = Where(route, p.At), ["worst_ms"] = Math.Round(p.WorstMs), ["runs"] = p.Runs.Count, ["of_runs"] = n, ["kind"] = Kind(p) }).ToList();
            return true;
        }
    }
}
