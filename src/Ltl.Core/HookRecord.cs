// A benchmark's timed seconds as a build with the Lab hook tells them (HookReader): every reading into
// Results\Internal\<run>-hook.csv, and their averages, weighted by the game's frames, into <run>-hook.json:
// the card's time by game phase, the heaviest kinds of card work and CPU jobs, game frames against frames shown.
// Of a camera flight only the readings inside the flight are averaged: its loading, before and between the zones, is not timed.
// Nothing for a build without the hook.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Ltl
{
    public static class HookRecord
    {
        public class Avg { public string Name; public int Kind; public double Ms, Count, Longest; public string Top; }
        public class Summary
        {
            public int Readings; public double Seconds, Presents, GameFrames; public string Build;
            public List<Avg> Phases = new List<Avg>(), Works = new List<Avg>(), Cpu = new List<Avg>(), Rows = new List<Avg>();
            // Each kind of work by the game's pass it ran in (builds that say: what the Lab learns pass names from).
            public Dictionary<string, Dictionary<string, double>> WorkPhases = new Dictionary<string, Dictionary<string, double>>();
            // The card timer's readings that need no names (plots), averaged, and its events (stutters and their causes, a crash).
            public Dictionary<string, double[]> Values = new Dictionary<string, double[]>();   // a, b, c averaged; the most a
            public List<KeyValuePair<double, string>> Events = new List<KeyValuePair<double, string>>();
        }

        // Starts reading the game's block for the timed seconds (null when the game has none).
        // The game a benchmark's own reader is reading now (0: none): an overlay over it only reads along.
        public static volatile int Recording;
        public static Thread Start(int gamePid, int seconds, string label, int level, bool overlayAsks, Func<bool> stop, Action<string> say)
        {
            var r = HookReader.Open(gamePid, level); if (r == null) return null;
            if (overlayAsks && r.Outside) r.Level = level = HookReader.Detail;   // (a build's own hook costs a few percent in detail: only when the run itself asks, HOOK=2)
            Recording = gamePid;
            if (r.Outside) say?.Invoke($"{label}: the Lab's card timer is in the game: the card's work is recorded" + (level == HookReader.Detail ? ", timed on one frame in " + HookReader.TimedFrames : " (not timed: the run does not read it in detail)"));
            else say?.Invoke(level == HookReader.Detail ? $"{label}: the build has the Lab hook ({r.Build}): its own timings are recorded, in detail (HOOK=2: costs a few percent of fps)" : $"{label}: the build has the Lab hook ({r.Build}): its frames and state are recorded (HOOK=2 for its timings by pass and job)");
            var timer = r.Outside ? null : HookReader.OpenTimer(gamePid, HookReader.Frames);   // (a build with its own hook: the timer's readings too)
            var t = new Thread(() =>
            {
                var snaps = new List<HookSnapshot>(); var tsnaps = new List<HookSnapshot>(); var at = new List<long>(); var tat = new List<long>(); long began = Stopwatch.GetTimestamp(); double until = Runner.Clock + seconds;
                try
                {
                    using (r)
                    using (var csv = new StreamWriter(Lab.R(label + "-hook.csv"), false, new UTF8Encoding(false)))
                    {
                        csv.WriteLine("utc,period_ms,presents,game_frames,frame_ms_avg,frame_ms_max,state,top_phase,top_phase_ms");
                        while (Runner.Clock < until && !stop())
                        {
                            if (timer != null) { var ts = timer.Read(); if (ts != null) { tsnaps.Add(ts); tat.Add(Stopwatch.GetTimestamp()); } }
                            var s = r.Read();
                            if (s != null)
                            {
                                snaps.Add(s); at.Add(Stopwatch.GetTimestamp()); var top = s.Phases.OrderByDescending(p => p.A).FirstOrDefault();
                                csv.WriteLine(string.Join(",", DateTime.UtcNow.ToString("o"), F(s.PeriodMs), s.Presents, s.GameFrames, F(s.FrameMsAvg), F(s.FrameMsMax), s.State, "\"" + HookSnapshot.Plain(top?.Name ?? "") + "\"", F(top?.A ?? 0)));
                            }
                            Thread.Sleep(100);
                        }
                    }
                    var route = Lab.R(label + "-route.txt"); var zones = FlightTrim.Clocks(U.Lines(File.Exists(route) ? route : Lab.R(label + "-ztrx.err")));
                    var sum = Summarize(snaps, Timed(snaps, at, began, zones, Stopwatch.Frequency), r.Outside); sum.Build = r.Build;
                    if (timer != null) { var ts = Summarize(tsnaps, Timed(tsnaps, tat, began, zones, Stopwatch.Frequency)); sum.Values = ts.Values; sum.Events = ts.Events; }
                    if (!r.Outside) CardNames.Learn(sum.WorkPhases);   // (a build that says its passes teaches the Lab their names)
                    U.Write(Lab.R(label + "-hook.json"), Json.Write(ToJson(sum)));
                }
                catch (Exception ex) { say?.Invoke($"{label}: Lab hook recording stopped: {ex.Message}"); }
                finally { try { timer?.Dispose(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } if (Recording == gamePid) Recording = 0; }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.Start(); return t;
        }

        static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        // Which readings count: those wholly inside a zone of the flight (zones: their clocks); every one where no zone was flown since `began`.
        // at: when each was read (each tells of the PeriodMs before it).
        internal static bool[] Timed(IList<HookSnapshot> snaps, IList<long> at, long began, List<Tuple<long, long>> zones, double perSecond)
        {
            var flown = zones.Where(z => z.Item1 >= began).ToList();
            return snaps.Select((s, i) => flown.Count == 0 || flown.Any(z => at[i] - s.PeriodMs / 1000 * perSecond >= z.Item1 && at[i] <= z.Item2)).ToArray();
        }

        // Averages over readings, each weighted by its game frames (its frames shown where the game counted none).
        // timed: which of them count (null: all). own: the Lab's own card timer, which times one frame in eight: a reading without
        // any card work had none of those, and says nothing about the card. (a build's own hook times every frame: nothing is none)
        public static Summary Summarize(IList<HookSnapshot> read, bool[] timed = null, bool own = false)
        {
            var snaps = timed == null ? read : read.Where((s, i) => timed[i]).ToList();
            var sum = new Summary { Readings = snaps.Count };
            var acc = new Dictionary<string, Avg>(); double weight = 0, card = 0; bool Card(int kind) => kind == HookReader.Phase || kind == HookReader.Work;
            foreach (var s in snaps)
            {
                double w = s.GameFrames > 0 ? s.GameFrames : s.Presents; if (w <= 0) continue;
                weight += w; if (!own || s.Entries.Any(e => Card(e.Kind))) card += w; sum.Seconds += s.PeriodMs / 1000; sum.Presents += s.Presents; sum.GameFrames += s.GameFrames;
                foreach (var e in s.Entries.Where(e => e.Kind != HookReader.PlotValue))
                {
                    var key = e.Kind + "|" + e.Name + "|" + (e.Kind == HookReader.Work ? "" : e.Extra.ToString());
                    if (!acc.TryGetValue(key, out var a)) acc[key] = a = new Avg { Name = e.Name, Kind = e.Kind };
                    a.Ms += e.A * w; a.Count += e.B * w; a.Longest = Math.Max(a.Longest, e.C);
                }
            }
            foreach (var a in acc.Values) { double by = Math.Max(Card(a.Kind) ? card : weight, 1); a.Ms /= by; a.Count /= by; }
            // The same in every build: the game's passes, the build's additions by tag (CardNames).
            var rows = new Dictionary<string, Avg>(); double rw = 0;
            foreach (var s in snaps)
            {
                double w = s.GameFrames > 0 ? s.GameFrames : s.Presents; if (w <= 0 || !s.Entries.Any(e => e.Kind == HookReader.Phase || e.Kind == HookReader.Work)) continue; rw += w;
                foreach (var r in CardNames.Breakdown(s.Entries, 0))
                {
                    var key = r.Kind + "|" + r.Name;
                    if (!rows.TryGetValue(key, out var a)) rows[key] = a = new Avg { Name = r.Name, Kind = r.Kind == "phase" ? 1 : r.Kind == "tag" ? 2 : 3, Top = r.Top };
                    a.Ms += r.Ms * w; if (a.Top == null) a.Top = r.Top;
                }
            }
            foreach (var a in rows.Values) a.Ms /= Math.Max(rw, 1);
            foreach (var s in snaps)
            {
                double w = s.GameFrames > 0 ? s.GameFrames : s.Presents; if (w <= 0) continue;
                var ph = s.Entries.Where(e => e.Kind == HookReader.Phase).ToList();
                foreach (var e in s.Entries.Where(e => e.Kind == HookReader.Work && e.Extra >= 0 && e.Extra < ph.Count))
                {
                    if (!sum.WorkPhases.TryGetValue(e.Name, out var by)) sum.WorkPhases[e.Name] = by = new Dictionary<string, double>();
                    var p = ph[e.Extra].Name; by[p] = (by.TryGetValue(p, out var v) ? v : 0) + e.A * w;
                }
            }
            sum.Rows = rows.Values.OrderByDescending(a => a.Ms).ToList();
            Func<int, int, List<Avg>> top = (kind, n) => acc.Values.Where(a => a.Kind == kind).OrderByDescending(a => a.Ms).Take(n).ToList();
            sum.Phases = top(HookReader.Phase, 64); sum.Works = top(HookReader.Work, 30); sum.Cpu = top(HookReader.CpuZone, 30);
            var pc = new Dictionary<string, int>();
            foreach (var s in snaps)
            {
                foreach (var e in s.Entries.Where(e => e.Kind == HookReader.PlotValue))
                {
                    if (!sum.Values.TryGetValue(e.Name, out var v)) { sum.Values[e.Name] = v = new double[4]; pc[e.Name] = 0; }
                    v[0] += e.A; v[1] += e.B; v[2] += e.C; v[3] = Math.Max(v[3], e.A); pc[e.Name]++;
                }
            }
            // (each reading holds the game's last 64 messages, from its start on: what the first one holds, and what is new in one that
            //  does not count, was said while the game loaded, not in the timed seconds)
            var seen = new HashSet<string>();
            for (int i = 0; i < read.Count; i++)
                foreach (var m in read[i].Messages) if (seen.Add(m.Key + "|" + m.Value) && i > 0 && (timed == null || timed[i])) sum.Events.Add(new KeyValuePair<double, string>(m.Key / 1000.0, m.Value));
            foreach (var kv in sum.Values) for (int i = 0; i < 3; i++) kv.Value[i] /= Math.Max(pc[kv.Key], 1);
            foreach (var n in new[] { "render size", "output size" })   // (a size is the last one read: an average of two sizes is no size)
            {
                var last = snaps.Select(s => s.Entries.FirstOrDefault(e => e.Kind == HookReader.PlotValue && e.Name == n && e.A > 0)).LastOrDefault(e => e != null);
                if (last != null && sum.Values.TryGetValue(n, out var v)) { v[0] = last.A; v[1] = last.B; }
            }
            sum.Events = sum.Events.OrderBy(e => e.Key).ToList();
            return sum;
        }

        static Dictionary<string, object> ToJson(Summary s)
        {
            Func<List<Avg>, object> list = l => l.Select(a => (object)new Dictionary<string, object> { ["name"] = a.Kind == HookReader.Phase ? HookSnapshot.Plain(a.Name) : a.Name, ["ms_a_frame"] = Math.Round(a.Ms, 3), ["count_a_frame"] = Math.Round(a.Count, 2), ["longest_ms"] = Math.Round(a.Longest, 3) }).ToList();
            return new Dictionary<string, object>
            {
                ["build"] = s.Build, ["readings"] = s.Readings, ["seconds"] = Math.Round(s.Seconds, 1),
                ["frames_shown_per_s"] = s.Seconds > 0 ? Math.Round(s.Presents / s.Seconds, 2) : 0, ["game_frames_per_s"] = s.Seconds > 0 ? Math.Round(s.GameFrames / s.Seconds, 2) : 0,
                ["card_rows"] = (s.Rows ?? new List<Avg>()).Select(a => (object)new Dictionary<string, object> { ["name"] = a.Name, ["kind"] = a.Kind == 1 ? "game pass" : a.Kind == 2 ? "build addition" : "other work", ["top"] = a.Top, ["ms_a_frame"] = Math.Round(a.Ms, 3) }).ToList(),
                ["card_by_game_phase"] = list(s.Phases), ["card_work"] = list(s.Works), ["cpu_jobs"] = list(s.Cpu),
                ["timer_readings"] = s.Values.ToDictionary(kv => kv.Key, kv => (object)new Dictionary<string, object> { ["a"] = Math.Round(kv.Value[0], 3), ["b"] = Math.Round(kv.Value[1], 3), ["c"] = Math.Round(kv.Value[2], 3), ["most_a"] = Math.Round(kv.Value[3], 3) }),
                ["events"] = s.Events.Select(e => (object)new Dictionary<string, object> { ["t"] = Math.Round(e.Key, 1), ["text"] = e.Value }).ToList(),
            };
        }

        // A run's hook summary, if it was recorded.
        public static Dictionary<string, object> Load(string label)
        {
            var f = Lab.R(label + "-hook.json"); if (!File.Exists(f)) return null;
            try { return Json.Parse(File.ReadAllText(f)) as Dictionary<string, object>; } catch { return null; }
        }
    }
}
