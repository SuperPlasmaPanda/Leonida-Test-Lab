// Is a saved run a benchmark result at all? One rule for every place that counts, ranks, compares or shares runs, on both
// systems, and for runs saved before it: it is worked out from the run's own files each time they are read, and those are
// never changed. A run it refuses reads as counted = false, with the reason as its integrity_issue.
//   Why     the rule (pure): the reason, or null when nothing kept with the run speaks against it
//   Read    a run's folder -> its run.json, judged
//   Judge   the same for a run already read
// What a run did not record is never held against it: runs from before the pictures were compared, or with no settings
// check, count as they did.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class RunValid
    {
        // Every deck test turns the camera and every flight moves it, so half of the screenshots taken while timing differ from
        // the one before by GameWatch.MovingMin or more. 220 runs of both systems (22 Dec 2026): real spins 57-80 and flights
        // 33-55; cameras that stood still on the deck, and flights that never left the porch, 7-13.
        public const int MinLooks = 4;
        // (a flight's first seconds are its loading screen: ScriptFlight, 7 s and the fade)
        public const int FlightLoads = 15;

        // Lines of a test that is about the Lab's own tools, not the build: the card's work read in detail, each pass timed, a
        // recording of everything, the Lab's add-on in the game.
        static readonly string[] ToolTests = { "TRIAL=1", "HOOK=2", "DEEP=1", "CARDTIMES=1", "FLIGHT=lab", "READINGS=0" };

        const string OfTools = "a test of the Test Lab's own tools";
        // Refused only for that: an A/B set may still set such runs side by side, to see what a tool costs (AbSummary).
        public static bool ToolTest(object run) => (Json.S(run, "integrity_issue") ?? "").StartsWith(OfTools);

        // moved: how much the picture changed from one screenshot to the next while timed (the middle one; null: not known).
        public static string Why(object run, object check, double? moved, IEnumerable<string> lines)
        {
            var said = (lines ?? new string[0]).Select(l => (l ?? "").Trim('\uFEFF').Trim()).Where(l => !l.EndsWith("(from its launcher)")).ToList();
            var tool = ToolTests.FirstOrDefault(said.Contains);
            if (tool != null) return OfTools + $" ({tool}), not of the build";
            if (said.Contains("VIDEO=1")) return "made only for its video: filming costs some fps";
            if (Regex.IsMatch(Json.S(run, "why") ?? "", @"\bnot ranked\b", RegexOptions.IgnoreCase)) return "its own purpose says it is not ranked";
            if (moved != null && moved < GameWatch.MovingMin)
                return (Json.S(run, "route") ?? "") != "" ? "the camera did not fly the route: the picture hardly changed while it was timed" : "the camera did not turn: the picture hardly changed while it was timed";
            foreach (var i in Json.L(check, "items"))
                if (Json.S(i, "name") == "Picture size" && Json.At(i, "ok") is bool ok && !ok)
                    return "drawn at another size than it was set to (" + Cut(Json.S(i, "log_says")) + ")";
            return null;
        }
        static string Cut(string s)
        {
            var sizes = Regex.Matches(s ?? "", @"\b(render|output|extent|display|present)\w*\s*=\s*\d{3,5}x\d{3,5}").Cast<Match>().Select(m => m.Value).Distinct().Take(2).ToList();
            return sizes.Count > 0 ? string.Join(", ", sizes) : "the game's log shows it";
        }

        // The middle picture change of the timed seconds. states: states.csv's rows; null: too few pictures to tell.
        public static double? Moved(IEnumerable<Dictionary<string, string>> states, double from, double seconds, bool flight)
        {
            double a = from + (flight ? FlightLoads : 0), b = flight ? double.MaxValue : from + seconds;
            var v = states.Where(r => U.TryD(r.Get("time_s"), out var t) && t >= a && t <= b).Select(r => U.TryD(r.Get("picture_change"), out var c) ? c : -1).Where(c => c >= 0).ToList();
            return v.Count < MinLooks ? (double?)null : U.Median(v);
        }

        static readonly Dictionary<string, Tuple<string, string>> known = new Dictionary<string, Tuple<string, string>>(StringComparer.Ordinal);

        // The run in this folder, judged; null: none, or it cannot be read.
        public static object Read(string dir)
        {
            object run; try { var f = Path.Combine(dir, "run.json"); if (!File.Exists(f)) return null; run = Json.Parse(U.Read(f)); } catch { return null; }
            return Judge(run, dir);
        }
        public static object Judge(object run, string dir)
        {
            Frames.DropThinLow01(Json.At(run, "frames")); RouteResult.OneLow(run);
            if (run is Dictionary<string, object> r && BuildProgram.WasLeftOut(run, dir)) r["path_tracing"] = BuildProgram.LeftOut;
            if (run is Dictionary<string, object> named && !string.IsNullOrEmpty(Json.S(run, "benchmark_build"))) named["benchmark_build"] = BuildProgram.NameOf(run);   // (a run from before the program was in it)
            if (!(run is Dictionary<string, object> d) || !Json.B(run, "counted")) return run;
            var why = Reason(run, dir);
            if (why != null) { d["counted"] = false; d["integrity_issue"] = why; d["fail_code"] = FailCode.Of(null, "done", why)?.Code; }
            return run;
        }
        // (kept per run until its files change: the leaderboards read every run)
        internal static void Forget(string dir) { lock (known) known.Remove(dir); }
        public static string Reason(object run, string dir)
        {
            var label = Json.S(run, "label") ?? "";
            try
            {
                string check = Path.Combine(dir, "settings-check.json"), states = Path.Combine(dir, "states.csv");
                string switches = Lab.R(label + "-switches.txt"), timing = Lab.R(label + "-timed.txt");
                var stamp = string.Join("|", new[] { Path.Combine(dir, "run.json"), check, states, switches, timing }.Select(f => File.Exists(f) ? File.GetLastWriteTimeUtc(f).Ticks : 0));
                lock (known) if (known.TryGetValue(dir, out var k) && k.Item1 == stamp) return k.Item2;
                var lines = U.Lines(switches).ToList();
                var timed = U.Lines(timing); double? moved = null;
                if (File.Exists(states) && U.TryD(U.Key(timed, "from_s"), out var from) && U.TryD(U.Key(timed, "seconds"), out var secs))
                    moved = Moved(U.Csv(states), from, secs, (Json.S(run, "route") ?? "") != "" && U.Key(timed, "flight_only") == null);   // (flight_only: the window is the flight's own, its loading left out already: FlightTrim)
                var why = Why(run, File.Exists(check) ? Json.Parse(U.Read(check)) : null, moved, lines);
                lock (known) known[dir] = Tuple.Create(stamp, why);
                return why;
            }
            catch (Exception e) { Diagnostics.Log("judge run", e, label); return null; }
        }
    }
}
