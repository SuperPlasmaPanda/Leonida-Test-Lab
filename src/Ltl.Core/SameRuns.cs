// Were these runs the same? Each is laid over the first one, second by second: the camera, the cars and people, the time, the
// weather, the game's clock, and the memory (same_runs). The frame rate stands beside it and never decides: it is what the test measures.
//   Of      the answer for runs by their names
//   Over    one run over another, from what was read of both (no file is looked at: the checks give it made-up runs)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    static class SameRuns
    {
        // What is known of one run. Numbers: seconds of the timed part -> value, by name (memory, fps).
        public sealed class Read
        {
            public string Label; public List<SceneLog.Second> Scene = new List<SceneLog.Second>();
            public Dictionary<string, SortedDictionary<int, double>> Numbers = new Dictionary<string, SortedDictionary<int, double>>();
            public Dictionary<string, string> Setup = new Dictionary<string, string>();
        }
        sealed class Item
        {
            public string Name, Key, Unit; public int From, Many = 1; public double Near; public bool Turns, Moves;   // (Near: this far apart is still the same; Turns: degrees; Moves: judged where the first run was at the other's exact moment)
            public Item(string name, string key, int from, int many, double near, string unit, bool turns = false, bool moves = false) { Name = name; Key = key; From = from; Many = many; Near = near; Unit = unit; Turns = turns; Moves = moves; }
        }
        // (a look is taken at the first frame of a second, so two runs look up to a frame apart: a camera on its way has moved on by then)
        static readonly Item[] Scene =
        {
            new Item("camera place", "cam", 0, 3, 0.25, "m", moves: true), new Item("camera direction", "cam", 3, 2, 0.5, "degrees", turns: true, moves: true),
            new Item("the test's own cars", "ours", 0, 1, 0, ""), new Item("the test's own people", "ours", 1, 1, 0, ""), new Item("the game's own cars", "game", 0, 1, 0, ""), new Item("the game's own people", "game", 1, 1, 0, ""),
            new Item("time of day", "time", 0, 1, 0, "min"), new Item("weather", "weather", 0, 2, 0, ""), new Item("rain", "rain", 0, 1, 0.005, ""), new Item("puddles", "puddles", 0, 1, 0.005, ""), new Item("wind", "wind", 0, 1, 0.05, ""),
            new Item("the game's clock", "clock", 0, 1, 50, "ms", moves: true),
        };
        // name, the PC's readings' column; the share (%) and the least that count as another amount
        static readonly (string Name, string Column, double Pct, double Least)[] Memory = { ("game memory", "game_ram_mb", 5, 300), ("game video memory", "game_vram_mb", 5, 300), ("free memory", "ram_free_mb", 20, 500) };
        const string Fps = "fps", Others = "other programs";

        public static D Over(Read a, Read b)
        {
            var items = new List<object>(); var differ = new List<string>(); var unknown = new List<string>();
            var setup = a.Setup.Keys.Concat(b.Setup.Keys).Distinct().Where(k => Text(a, k) != Text(b, k)).OrderBy(k => k, StringComparer.Ordinal).Select(k => (object)new D { ["what"] = k, ["first"] = Text(a, k), ["this"] = Text(b, k) }).ToList();
            var theirs = b.Scene.ToDictionary(s => (s.Zone, s.N)); var both = a.Scene.Where(s => theirs.ContainsKey((s.Zone, s.N))).ToList(); int uneven = a.Scene.Count + b.Scene.Count - 2 * both.Count;
            foreach (var it in Scene)
            {
                var apart = new List<(int N, double By, string A, string B)>(); int seen = 0;
                for (int i = 0; i < both.Count; i++)
                {
                    var x = both[i]; var y = theirs[(x.Zone, x.N)]; var va = Values(x, it); var vb = Values(y, it); if (va == null || vb == null) continue; seen++;
                    if (it.Moves && Math.Abs(y.At - x.At) > 0.0005 && Pace(both, i, it, y.At >= x.At) is double[] pace) va = va.Select((v, k) => v + pace[k] * (y.At - x.At)).ToArray();
                    double by = Math.Sqrt(va.Select((v, k) => Gap(vb[k] - v, it.Turns)).Sum(g => g * g)); if (by > it.Near + 1e-6) apart.Add((x.N, by, Shown(Values(x, it)), Shown(vb)));
                }
                if (seen == 0) { unknown.Add(it.Name); continue; }
                items.Add(Row(it.Name, seen, apart, it.Unit)); if (apart.Count > 0) differ.Add($"{it.Name} (from second {apart[0].N})");
            }
            foreach (var (name, kind) in new[] { ("where the test's own cars were", 'c'), ("where the test's own people were", 'p') })
                if (Places(both, theirs, name, kind) is not D row) unknown.Add(name);
                else { items.Add(row); if (row.ContainsKey("too_few_looks_in_parts")) unknown.Add(name + ", in part " + row["too_few_looks_in_parts"] + " (too few looks)"); if (!Json.B(row, "same")) differ.Add($"{name} (from second {row["first_different_second"]})"); }
            foreach (var m in Memory)
            {
                var pairs = Pairs(a, b, m.Column); if (pairs.Count == 0) { unknown.Add(m.Name); continue; }
                var apart = pairs.Where(p => Math.Abs(p.B - p.A) > Math.Max(m.Least, m.Pct / 100 * Math.Max(p.A, p.B))).Select(p => (p.N, Math.Abs(p.B - p.A), U.F(p.A, "0"), U.F(p.B, "0"))).ToList();
                items.Add(Row(m.Name, pairs.Count, apart, "MB")); if (apart.Count > 0 && m.Column != "ram_free_mb") differ.Add($"{m.Name} (from second {apart[0].N})");   // (the PC's free memory is shown only: it tells what else was open)
            }
            string said = setup.Count > 0 ? $"NOT THE SAME TEST: {string.Join(", ", setup.Take(6).Select(s => Json.S(s, "what")))}{(setup.Count > 6 ? " and more" : "")} {(setup.Count == 1 ? "differs" : "differ")}" + (differ.Count > 0 ? "; also different: " + string.Join(", ", differ) : "")
                : differ.Count > 0 ? "NOT THE SAME: " + string.Join(", ", differ)
                : items.Count == 0 ? "NOT KNOWN: neither run kept its seconds" : both.Count == 0 ? "NOT KNOWN: the memory was the same, but what was on the screen was not written down (only a camera flight that holds time and weather does that)" : "THE SAME in everything both runs told";
            var fps = Pairs(a, b, Fps); var d = new D { ["run"] = b.Label, ["against"] = a.Label, ["verdict"] = said + "." };
            if (setup.Count > 0) d["set_up_differently"] = setup;
            d["seconds_compared"] = both.Count; if (uneven > 0) d["seconds_only_one_run_has"] = uneven;
            d["items"] = items; if (unknown.Count > 0) d["not_told_by_both"] = unknown;
            if (fps.Count > 0) { var far = fps.OrderByDescending(p => Math.Abs(p.B - p.A)).First(); d["fps_for_information"] = new D { ["average_difference"] = Math.Round(fps.Average(p => p.B - p.A), 2), ["largest_difference_in_a_second"] = Math.Round(far.B - far.A, 1), ["in_second"] = far.N }; }
            // (the processor sets the pace of these tests: what else ran on the PC takes fps, so it is told beside them)
            var others = Pairs(a, b, Others);
            if (others.Count > 0) d["other_programs_for_information"] = new D { ["pct_of_one_core"] = Math.Round(others.Average(p => p.B)), ["against"] = Math.Round(others.Average(p => p.A)) };
            return d;
        }

        // Each car of its own (or person) where the first run had it at the other's exact moment: the farthest one of every second, and the
        // farthest of all named, also when they are the same. One that only one run has counts as different. null: not both wrote it down.
        // People walk by the game's own legs, so a few steps never fall the same: a part's people are the same while no more than
        // PeopleShare (%) of all their places are over PersonNear apart.
        // A normal run writes places down only in a part's first and last second. There one walker a metre off is over that share, so a part with
        // fewer than FewLooks is not judged by it: people up to WalkNear apart are told as not known, anything more still counts as different.
        const double PlaceNear = 0.25, PersonNear = 0.5, PeopleShare = 0.5, Waits = -100, WalkNear = 2.5; const int FewLooks = 5;
        static D Places(List<SceneLog.Second> both, Dictionary<(int, int), SceneLog.Second> theirs, string name, char kind)
        {
            var apart = new List<(int N, double By, string A, string B)>(); var zones = new List<int>(); int seen = 0; double most = -1; string where = null; var all = new HashSet<string>(); var people = new Dictionary<int, (int Seen, int Far)>(); var gone = new HashSet<int>(); var looks = new Dictionary<int, (int Seen, double Far)>();
            for (int i = 0; i < both.Count; i++)
            {
                var x = both[i]; var y = theirs[(x.Zone, x.N)]; if (x.Places == null || y.Places == null) continue;
                var ids = x.Places.Keys.Union(y.Places.Keys).Where(k => k[0] == kind).ToList(); if (ids.Count == 0) continue; seen++; all.UnionWith(ids);
                double far = -1; string id = null, one = null, other = null;
                foreach (var k in ids)
                {
                    if (!x.Places.TryGetValue(k, out var a) || !y.Places.TryGetValue(k, out var b)) { far = double.PositiveInfinity; id = k; one = a == null ? "not there" : Shown(a); other = x.Places.ContainsKey(k) ? "not there" : Shown(y.Places[k]); break; }
                    if (a.All(v => v == 0) || b.All(v => v == 0)) continue;   // (the game didn't say where it was)
                    if (kind == 'p' && a[2] < Waits && b[2] < Waits) continue;   // (waiting under the ground in both: nobody sees where)
                    double by = Later(both, i, k, y.At - x.At).Min(on => Math.Sqrt(Enumerable.Range(0, 3).Sum(j => (b[j] - on[j]) * (b[j] - on[j]))));
                    if (kind == 'c' && x.CarsOff + y.CarsOff is double off) by = Math.Min(by, off);   // (both on the one route: no further apart than they were from it)
                    if (by > far) { far = by; id = k; one = Shown(a); other = Shown(b); }
                    var z = people.GetValueOrDefault(x.Zone); people[x.Zone] = (z.Seen + 1, z.Far + (by > PersonNear ? 1 : 0));
                }
                if (id == null) continue; if (double.IsInfinity(far)) gone.Add(x.Zone);
                string who = (kind == 'c' ? "car " : "person ") + id.Substring(1);
                var look = looks.GetValueOrDefault(x.Zone); looks[x.Zone] = (look.Seen + 1, Math.Max(look.Far, far));
                if (far > most) { most = far; where = $"{who} in second {x.N}"; }
                if (far > PlaceNear) { apart.Add((x.N, far, $"{who}: {one}", other)); zones.Add(x.Zone); }
            }
            if (seen == 0) return null;
            double Share(int zone) => people.TryGetValue(zone, out var z) ? 100.0 * z.Far / z.Seen : 0;
            bool TooFew(int zone) => looks[zone].Seen < FewLooks && looks[zone].Far <= WalkNear && Share(zone) > PeopleShare;
            if (kind == 'p') apart = apart.Where((_, n) => gone.Contains(zones[n]) || Share(zones[n]) > PeopleShare && !TooFew(zones[n])).ToList();
            var d = Row(name, seen, apart, "m"); d["how_many"] = all.Count; d["largest_difference"] = (double.IsInfinity(most) ? "only one run has it: " : U.F(most, "0.00") + " m, ") + where;
            if (kind == 'p' && people.Count > 0) d["most_over_half_a_metre_in_a_part"] = U.F(people.Keys.Max(Share), "0.00") + "% of their places";
            if (kind == 'p' && looks.Keys.Where(TooFew).OrderBy(z => z).ToList() is { Count: > 0 } few) d["too_few_looks_in_parts"] = string.Join(", ", few);
            d["most_off_its_route"] = U.F(both.Concat(theirs.Values).Max(s => s.Off ?? 0), "0.000") + " m"; return d;
        }
        // Where that one may have been `t` seconds after (or before) second i, by each neighbouring second: one car of a route stands for
        // several in turn, so between two looks it can jump to another street, and only the other neighbour tells how it drove; or it
        // jumped between the two runs' looks, and the two seconds past the jump tell where it came out.
        static IEnumerable<double[]> Later(List<SceneLog.Second> all, int i, string id, double t)
        {
            var here = all[i].Places[id]; yield return here; if (Math.Abs(t) <= 0.0005) yield break;
            foreach (int j in new[] { i - 1, i + 1 })
                if (j >= 0 && j < all.Count && all[j].Zone == all[i].Zone && Math.Abs(all[j].At - all[i].At) >= 0.01 && all[j].Places?.GetValueOrDefault(id) is double[] there) 
                {
                    yield return here.Select((v, k) => v + (there[k] - v) * t / (all[j].At - all[i].At)).ToArray();
                    int past = 2 * j - i; if (past >= 0 && past < all.Count && all[past].Zone == all[i].Zone && Math.Abs(all[past].At - all[j].At) >= 0.01 && all[past].Places?.GetValueOrDefault(id) is double[] on)
                        yield return there.Select((v, k) => v + (on[k] - v) * (all[i].At + t - all[j].At) / (all[past].At - all[j].At)).ToArray();
                }
        }

        static string Text(Read r, string k) => r.Setup.TryGetValue(k, out var v) && !string.IsNullOrEmpty(v) ? v : "not set";
        static double[] Values(SceneLog.Second s, Item it) { var v = Enumerable.Range(it.From, it.Many).Select(i => s.V(it.Key, i)).ToArray(); return v.Any(x => x == null) ? null : v.Select(x => x.Value).ToArray(); }
        static string Shown(double[] v) => string.Join(" ", v.Select(x => U.F(x, "0.###")));
        static double Gap(double d, bool turns) { if (!turns) return d; d = Math.Abs(d) % 360; return d > 180 ? 360 - d : d; }
        // How fast it changed around second i of the first run (per second), towards the neighbour the other run's look lies at; null: no neighbour.
        static double[] Pace(List<SceneLog.Second> all, int i, Item it, bool on)
        {
            foreach (int j in on ? new[] { i + 1, i - 1 } : new[] { i - 1, i + 1 })
            {
                if (j < 0 || j >= all.Count || all[j].Zone != all[i].Zone) continue;
                var here = Values(all[i], it); var there = Values(all[j], it); double t = all[j].At - all[i].At; if (there == null || Math.Abs(t) < 0.01) continue;
                return here.Select((v, k) => { double g = there[k] - v; if (it.Turns) g = (g % 360 + 540) % 360 - 180; return g / t; }).ToArray();
            }
            return null;
        }
        static List<(int N, double A, double B)> Pairs(Read a, Read b, string what) => a.Numbers.TryGetValue(what, out var x) && b.Numbers.TryGetValue(what, out var y) ? x.Where(p => y.ContainsKey(p.Key)).Select(p => (p.Key, p.Value, y[p.Key])).ToList() : new List<(int, double, double)>();
        static D Row(string name, int seen, List<(int N, double By, string A, string B)> apart, string unit)
        {
            var d = new D { ["what"] = name, ["same"] = apart.Count == 0, ["seconds"] = seen }; if (apart.Count == 0) return d;
            var most = apart.OrderByDescending(x => x.By).First(); string u = unit == "" ? "" : " " + unit;
            d["seconds_different"] = apart.Count; d["first_different_second"] = apart[0].N; d["largest_difference"] = U.F(most.By, "0.##") + u + " in second " + most.N;
            d["examples"] = apart.Take(5).Append(most).Distinct().Select(x => (object)$"second {x.N}: {x.A} against {x.B}").ToList(); return d;
        }

        // ---- from the files a run left ----
        public static Read From(string label)
        {
            var r = new Read { Label = label, Scene = SceneLog.Seconds(SceneLog.LogOf(label)) }; var report = SavedResult.ReadReport(label); var dir = Report.RunDir(label);
            string File0(string own, string kept) { var f = Lab.R(label + own); return File.Exists(f) || dir == null ? f : Path.Combine(dir, kept); }
            foreach (var row in U.Csv(File0("-telemetry.csv", "pc-activity.csv")))
                if (U.TryD(row.Get("time_s"), out var t))
                {
                    foreach (var m in Memory) if (U.TryD(row.Get(m.Column), out var v)) Put(r, m.Column, (int)t, v);
                    if (OthersOf(row) is double o) Put(r, Others, (int)t, o);
                }
            var frames = PmTable.Load(File0("-presentmon.csv", "frametimes.csv"));
            if (frames?.HasTimes == true) { var n = PerSecond.Count(frames.Times()); for (int s = 0; s < n.Length - 1; s++) Put(r, Fps, s, n[s]); }   // (the last second is not a whole one)
            foreach (var kv in Setups.SettingsOf(new Setup { Labels = label })) r.Setup["setting " + kv.Key] = kv.Value;
            foreach (var (name, value) in Setups.LabSide(label)) r.Setup[name] = value;
            if (RulesHere.PrintOf(report) is { Length: > 0 } rules) r.Setup["the Lab's rules for this build"] = rules;
            foreach (var (name, value) in new[] { ("build", Json.S(report, "benchmark_build")), ("game file", Json.S(report, "game_file")), ("Test Lab version", Json.S(report, "test_lab_version")), ("capture tools", RunTools.Shown(RunTools.Of(label))), ("save", Json.S(report, "save_fingerprint")),
                ("route file", Json.S(Json.At(report, "measurement"), "route_sha256")), ("add-on", Json.S(Json.At(report, "trial"), "addon_sha256")), ("seconds timed", Json.S(Json.At(report, "measurement"), "requested_seconds")) })
                if (!string.IsNullOrEmpty(value)) r.Setup[name] = value;
            return r;
        }
        /// What everything but the game took of the processor, in % of one core.
        internal static double? OthersOf(Dictionary<string, string> row)
        {
            int cores = (row.Get("cpu_each_logical_pct") ?? "").Split(';').Count(c => c.Trim() != "");
            return cores > 0 && U.TryD(row.Get("cpu_use_pct"), out var all) && U.TryD(row.Get("game_cpu_pct_of_one_core"), out var game) ? Math.Max(0, all * cores - game) : (double?)null;
        }
        static void Put(Read r, string what, int second, double v) { if (!r.Numbers.TryGetValue(what, out var d)) r.Numbers[what] = d = new SortedDictionary<int, double>(); d[second] = v; }
        public static D Of(IList<string> labels)
        {
            var reads = labels.Select(From).ToList(); var said = reads.Skip(1).Select(r => Over(reads[0], r)).ToList(); int same = said.Count(d => Json.S(d, "verdict").StartsWith("THE SAME"));
            return new D { ["verdict"] = same == said.Count ? $"All {reads.Count} runs were the same in everything they told." : $"{same} of {said.Count} were the same as {labels[0]}.", ["first"] = labels[0], ["runs"] = said.Cast<object>().ToList() };
        }
    }
}
