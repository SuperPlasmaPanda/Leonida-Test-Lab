// What a camera flight showed, second by second, as its route benchmark wrote it down while timed:
//   bench route: second 3: at 3.008; clock 153011; cam 1.00 -2.50 7.60 0.00 170.00; ours 160 100; game 0 2; time 10:00; weather 7 7; rain 0.000; puddles 0.000; wind 0.900
//   bench route: places 3: at 3.008; off 0.002; c1 -730.28 -555.13 7.60; p161 -        (where its own cars and people are: those that moved since the line before)
//   Seconds  those lines, read back (a zone that began again counts from its last start, as its frames do: FlightTrim)
//   Counts   the cars and people of a flight, for run.json ("scene"); null: none were counted (an older flight, a deck spin, Linux)
//   Apart    two setups whose cars or people differ a lot, in one sentence; null: they do not, or one did not count
//   Broken   the scene is not what the route asked for: why, so a flight can be stopped in its first seconds
// A dash in a line: the game did not tell it. It stays unknown here, never 0.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class SceneLog
    {
        public sealed class Second
        {
            public int Zone, N; public double At;
            public readonly Dictionary<string, double?[]> Told = new Dictionary<string, double?[]>(StringComparer.Ordinal);   // ("cam": x y z pitch yaw; "ours", "game": cars people; ...)
            public Dictionary<string, double[]> Places;   // ("c1": x y z of the route's first car, "p161" of a person: all that are there, moved or not; null: not written down)
            public double? Off, CarsOff;                  // (the most one of them was from where the route has it, m; the most a car was)
            public double? V(string what, int i = 0) => Told.TryGetValue(what, out var v) && i < v.Length ? v[i] : null;
        }

        static readonly Regex line = new Regex(@"bench route: second (\d+): at (-?[\d.]+)(?:;(.*))?$", RegexOptions.Compiled);
        static readonly Regex places = new Regex(@"bench route: places (\d+): at -?[\d.]+; off ([\d.]+)(.*)$", RegexOptions.Compiled);
        public static List<Second> Seconds(IEnumerable<string> log)
        {
            var all = new List<Second>(); int zone = 1; var where = new Dictionary<string, double[]>();
            foreach (var l in log ?? new string[0])
            {
                var z = Regex.Match(l, @"bench route: clock (\d+) start "); if (z.Success) { zone = int.Parse(z.Groups[1].Value); all.RemoveAll(s => s.Zone == zone); continue; }
                var p = places.Match(l.TrimEnd());
                if (p.Success)
                {
                    if (all.LastOrDefault() is not Second now || now.Zone != zone || now.N.ToString() != p.Groups[1].Value) continue;
                    where = now.N == 0 ? new Dictionary<string, double[]>() : new Dictionary<string, double[]>(where);
                    foreach (var part in p.Groups[3].Value.Split(';'))
                    {
                        var w = part.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (w.Length < 2) continue;
                        if (w[0] == "cars-off") { now.CarsOff = Number(w[1]); continue; }
                        var at3 = w.Skip(1).Select(Number).ToArray(); if (at3.Length == 3 && at3.All(v => v != null)) where[w[0]] = at3.Select(v => v.Value).ToArray(); else where.Remove(w[0]);
                    }
                    now.Places = where; now.Off = U.D(p.Groups[2].Value); continue;
                }
                var m = line.Match(l.TrimEnd()); if (!m.Success || !int.TryParse(m.Groups[1].Value, out var n) || !U.TryD(m.Groups[2].Value, out var at)) continue;
                var second = new Second { Zone = zone, N = n, At = at };
                foreach (var part in m.Groups[3].Value.Split(';'))
                {
                    var w = part.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (w.Length < 2) continue;
                    second.Told[w[0]] = w.Skip(1).Select(Number).ToArray();
                }
                all.RemoveAll(s => s.Zone == zone && s.N == n); all.Add(second);
            }
            return all.OrderBy(s => s.Zone).ThenBy(s => s.N).ToList();
        }
        // (a time of day, 10:05, as minutes)
        static double? Number(string s) => U.TryD(s, out var v) ? v : Regex.Match(s, @"^(\d+):(\d+)$") is { Success: true } t ? int.Parse(t.Groups[1].Value) * 60 + int.Parse(t.Groups[2].Value) : (double?)null;

        // A run's own route log: beside its other files, or in its results folder.
        public static string[] LogOf(string label)
        {
            var own = Lab.R(label + "-route.txt"); if (File.Exists(own)) return U.Lines(own);
            var kept = Report.RunDir(label) is string d ? Path.Combine(d, "route.txt") : null; if (kept != null && File.Exists(kept)) return U.Lines(kept);
            return U.Lines(Lab.R(label + "-ztrx.err")).Where(l => l.Contains("bench route:")).ToArray();
        }

        public static readonly string[] Kinds = { "cars", "people" };
        public static Dictionary<string, object> Counts(IEnumerable<string> log)
        {
            var seconds = Seconds(log); var d = new Dictionary<string, object>();
            for (int i = 0; i < Kinds.Length; i++)
                foreach (var who in new[] { "ours", "game" })
                {
                    var seen = seconds.Select(s => s.V(who, i)).Where(v => v != null).Select(v => v.Value).ToList();
                    if (seen.Count > 0) d[(who == "ours" ? "own_" : "game_") + Kinds[i]] = Math.Round(seen.Average(), 1);
                }
            if (d.Count == 0) return null;
            d["seconds"] = seconds.Count; return d;
        }

        // ---- two setups ----
        public const double Pct = 25, Least = 3;   // (more than both apart: another street, not the usual few)
        public static bool Differ(double a, double b) => Math.Abs(a - b) > Least && Math.Abs(a - b) > Pct / 100 * Math.Max(a, b);
        // The cars (0) or people (1) in view of a setup's runs, the route's own and the game's together; null: not one run told both.
        public static double? Of(string labels, int kind)
        {
            var runs = (labels ?? "").Split('|').Where(l => l != "").Select(l => inView.GetOrAdd(l, Read)[kind]).Where(v => v != null).Select(v => v.Value).ToList();
            return runs.Count == 0 ? (double?)null : runs.Average();
        }
        // (kept: the window asks with every refresh)
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double?[]> inView = new System.Collections.Concurrent.ConcurrentDictionary<string, double?[]>(StringComparer.OrdinalIgnoreCase);
        static double?[] Read(string label) { var s = Json.At(SavedResult.ReadReport(label), "scene"); return Kinds.Select(k => Json.N(s, "own_" + k) + Json.N(s, "game_" + k)).ToArray(); }
        internal static void Forget(string label) => inView.TryRemove(label, out _);
        public static string Apart(string labelsA, string labelsB)
        {
            var said = new List<string>();
            for (int i = 0; i < Kinds.Length; i++) if (Of(labelsA, i) is double a && Of(labelsB, i) is double b && Differ(a, b)) said.Add($"{U.F(a, "0")} {Kinds[i]} against {U.F(b, "0")}");
            return said.Count == 0 ? null : "The streets were not equally full: " + string.Join(", ", said) + ". Part of the fps gap can come from that.";
        }

        // ---- a flight under way ----
        // The route's own cars and people: all it said it makes ("making 260 cars", people counted in), or some never came or are lost.
        static readonly Regex making = new Regex(@"bench route: .*; making (\d+) cars", RegexOptions.Compiled);
        public static string Broken(IList<string> log)
        {
            // (a part can have its own: only the seconds after they were made count)
            int from = log.Count - 1; while (from >= 0 && !making.IsMatch(log[from])) from--;
            var asked = from < 0 ? null : making.Match(log[from]); var last = from < 0 ? null : Seconds(log.Skip(from)).LastOrDefault();
            if (asked == null || !(last?.V("ours", 0) + last?.V("ours", 1) is double have) || have >= int.Parse(asked.Groups[1].Value)) return null;
            return $"{int.Parse(asked.Groups[1].Value) - have:0} of the route's own {asked.Groups[1].Value} cars and people are gone in second {last.N}";
        }
    }
}
