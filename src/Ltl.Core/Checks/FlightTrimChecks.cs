// Regression checks for FlightTrim: a camera flight's PresentMon capture (--qpc_time) cut to exactly the frames of the
// route's zones, by the clocks the route benchmark logs. Run by --regression (tests\regression.ps1); no game needed.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ltl
{
    static class FlightTrimChecks
    {
        const double Freq = 10_000_000;   // (Windows' performance counter on most PCs: 10 MHz)

        // A capture: one frame every `ms` from `fromS` to `toS` seconds, the counter at 10 MHz.
        static List<string> Capture(double fromS, double toS, double ms)
        {
            var l = new List<string> { "Application,ProcessID,PresentMode,CPUStartQPC,MsBetweenPresents,MsCPUBusy,MsGPUBusy" };
            for (double t = fromS; t < toS; t += ms / 1000)
                l.Add(string.Join(",", "vodka.exe", "100", "Composed: Flip", ((long)Math.Round(t * Freq)).ToString(CultureInfo.InvariantCulture), ms.ToString(CultureInfo.InvariantCulture), "10", "20"));
            return l;
        }

        static string Clock(int zone, string at, double s) => $"bench route: clock {zone} {at} {(long)Math.Round(s * Freq)}";

        internal static void Run(Action<string, Action> step)
        {
            step("flight: the capture is cut to the zones' own frames", () =>
            {
                // 10 s of capture at 20 ms a frame; one zone from 2 s to 7 s: 250 frames, the first at 0 ms
                var zones = FlightTrim.Clocks(new[] { "bench route: zone 1 downtown start", Clock(1, "start", 2), "noise", Clock(1, "end", 7) });
                if (zones.Count != 1) throw new Exception("zones: " + zones.Count);
                var cut = FlightTrim.Cut(Capture(0, 10, 20), zones, Freq);
                if (cut.Count - 1 != 250) throw new Exception("frames kept: " + (cut.Count - 1));
                if (!cut[0].Contains("CPUStartTimeInMs") || cut[0].Contains("CPUStartQPC")) throw new Exception("header: " + cut[0]);
                var first = double.Parse(cut[1].Split(',')[3], CultureInfo.InvariantCulture); var last = double.Parse(cut.Last().Split(',')[3], CultureInfo.InvariantCulture);
                if (first <= 0 || first > 20.0001 || last > 5000.0001 || last < 4980) throw new Exception($"times: {first} .. {last}");
                if (Math.Abs(FlightTrim.Seconds(zones, Freq) - 5) > 1e-9) throw new Exception("seconds: " + FlightTrim.Seconds(zones, Freq));
            });
            step("flight: one a person's mouse or keyboard reached is run again and never counted too", () =>
            {
                // (counted and queued again under one name, the second try wiped the first's files: a row with fps and no
                //  stutters, RAM, video memory or frame times. A player's RX 6800 XT, 23 Dec 2026)
                const string over = "bench route: finished: 1 zones, 1000 frames in 40.0 s, 25.0 fps average, 1% low 15.0 fps, worst frame 90 ms, median 42.0 ms, 99th percentile 60.0 ms";
                var result = RouteResult.Parse(over); double[] ms = null; var why = "not counted: the game's window had a person's keyboard or mouse while timed (90 s), run again";
                Runner.FlightOutcome(over, true, ref result, ref ms, ref why);
                if (result != null || ms != null || !why.StartsWith("not counted") || !why.Contains("run again")) throw new Exception("counted: " + why);
                result = RouteResult.Parse(over); ms = new[] { 40.0 }; why = "external: timed";
                Runner.FlightOutcome(over, false, ref result, ref ms, ref why);
                if (result == null || ms == null || why != over) throw new Exception("a clean flight was not kept: " + why);
                result = null; Runner.FlightOutcome("bench route: FAILED: x", false, ref result, ref ms, ref why);
                if (ms != null || !why.Contains("FAILED")) throw new Exception("a failed flight kept its frames: " + why);
            });
            step("flight: the loading between two zones is left out", () =>
            {
                var zones = FlightTrim.Clocks(new[] { Clock(1, "start", 1), Clock(1, "end", 3), Clock(2, "start", 5), Clock(2, "end", 6) });
                // a zone that began again counts from its last start, whether its first try was ended or not
                var again = FlightTrim.Clocks(new[] { Clock(1, "start", 1), Clock(1, "end", 2), Clock(1, "start", 3), Clock(1, "end", 7) });
                if (again.Count != 1 || again[0].Item1 != zones[0].Item2) throw new Exception("a zone that began again is not counted from its last start");
                var cut = FlightTrim.Cut(Capture(0, 8, 10), zones, Freq);
                if (cut.Count - 1 != 300) throw new Exception("frames kept: " + (cut.Count - 1) + " (200 + 100 expected)");
                if (Math.Abs(FlightTrim.Seconds(zones, Freq) - 3) > 1e-9) throw new Exception("seconds");
            });
            step("flight: the PC's and the card's readings start with the flight, not with the capture", () =>
            {
                // readings from 12:00:00 on, one a second; the flight from 12:00:08.2 for 5 s
                var began = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc); var flew = began.AddSeconds(8.2);
                var pc = FlightTrim.CutPc(new[] { "time_s,game_ram_mb" }.Concat(Enumerable.Range(1, 20).Select(i => $"{i},{i * 100}")).ToList(), 8.2, new[] { (0.0, 5.0) });
                if (string.Join("|", pc) != "time_s,game_ram_mb|1,900|2,1000|3,1100|4,1200|5,1300") throw new Exception("pc: " + string.Join("|", pc));
                string At(double s) => began.ToLocalTime().AddSeconds(s).ToString("yyyy/MM/dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                var card = FlightTrim.CutCard(new[] { "timestamp, power.draw [W]" }.Concat(Enumerable.Range(0, 20).Select(i => $"{At(i)}, {i}")).ToList(), flew, new[] { (0.0, 5.0) });
                if (string.Join("|", card.Skip(1).Select(l => l.Split(',')[1].Trim())) != "9|10|11|12|13") throw new Exception("card: " + string.Join("|", card));
                // the game's threads: the flight's seconds, and the averages of those; a thread never kept by the second stays
                var stem = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ltl-threads-" + Guid.NewGuid().ToString("N"));
                try
                {
                    System.IO.File.WriteAllLines(stem + "-threads.csv", new[] { "thread_id,name,average_pct_of_one_core,highest_pct,seconds_seen", "7,\"loader\",80.0,100.0,20", "9,\"main\",40.0,50.0,20", "11,\"idle\",1.0,2.0,20" });
                    System.IO.File.WriteAllLines(stem + "-threads-by-second.csv", new[] { "second,\"loader (7)\",\"main (9)\"" }.Concat(Enumerable.Range(1, 20).Select(i => i <= 8 ? $"{i},100.0,10.0" : $"{i},2.0,{i}.0")));
                    FlightTrim.CutThreads(stem, 8.2, new[] { (0.0, 5.0) });
                    var got = string.Join("|", System.IO.File.ReadAllLines(stem + "-threads.csv").Skip(1)); if (got != "9,\"main\",11.0,13.0,5|7,\"loader\",2.0,2.0,5|11,\"idle\",1.0,2.0,20") throw new Exception("threads: " + got);
                    var secs = System.IO.File.ReadAllLines(stem + "-threads-by-second.csv"); if (secs.Length != 6 || secs[1] != "1,2.0,9.0") throw new Exception("threads by second: " + string.Join("|", secs));
                }
                finally { System.IO.File.Delete(stem + "-threads.csv"); System.IO.File.Delete(stem + "-threads-by-second.csv"); }
                // the window: its start and length are the flight's own, and it says so
                var window = FlightTrim.Window(new[] { "start_utc=" + began.ToString("o"), "seconds=300", "from_s=40", "pc_locked=1" }, flew, new[] { (0.0, 5.0) });
                if (string.Join("|", window) != $"start_utc={flew:o}|seconds=5|from_s=48|pc_locked=1|flight_only=1") throw new Exception("window: " + string.Join("|", window));
            });
            step("flight: a capture that misses part of the flight is refused, never guessed", () =>
            {
                var zones = FlightTrim.Clocks(new[] { Clock(1, "start", 2), Clock(1, "end", 7) });
                foreach (var (cap, what) in new[] { (Capture(3, 10, 20), "started late"), (Capture(0, 6, 20), "stopped early") })
                {
                    bool refused = false; try { FlightTrim.Cut(cap, zones, Freq); } catch (System.IO.InvalidDataException) { refused = true; }
                    if (!refused) throw new Exception("a capture that " + what + " was cut");
                }
                bool noCol = false; try { FlightTrim.Cut(new List<string> { "Application,CPUStartTimeInMs,MsBetweenPresents", "a,1,20" }, zones, Freq); } catch (System.IO.InvalidDataException) { noCol = true; }
                if (!noCol) throw new Exception("a capture with no counter column was cut");
                bool noClock = false; try { FlightTrim.Cut(Capture(0, 10, 20), FlightTrim.Clocks(new[] { "bench route: zone 1 downtown start" }), Freq); } catch (System.IO.InvalidDataException) { noClock = true; }
                if (!noClock) throw new Exception("a flight with no clocks was cut");
            });
            step("flight: the last whole frame PresentMon has written is read while it writes", () =>
            {
                var path = Lab.R("selftest-flighttrim-last.csv");
                var cap = Capture(0, 10, 20); var lastWhole = long.Parse(cap[cap.Count - 2].Split(',')[3], CultureInfo.InvariantCulture);
                System.IO.File.WriteAllText(path, string.Join("\r\n", cap.Take(cap.Count - 1)) + "\r\n" + cap.Last().Substring(0, 12));   // (the last line half written)
                try { var got = FlightTrim.LastQpc(path); if (got != lastWhole) throw new Exception($"read {got}, the last whole frame is {lastWhole}"); }
                finally { try { System.IO.File.Delete(path); } catch { } }
            });
            step("flight: a cut flight's frames give its stats as a deck spin's do", () =>
            {
                var zones = FlightTrim.Clocks(new[] { Clock(1, "start", 2), Clock(1, "end", 7) });
                var path = Lab.R("selftest-flighttrim-check.csv");
                System.IO.File.WriteAllLines(path, FlightTrim.Cut(Capture(0, 10, 20), zones, Freq));
                try
                {
                    var s = Frames.Stats(path);
                    if (s == null || Math.Abs(Convert.ToDouble(s["fps_median"]) - 50) > 0.01) throw new Exception("fps_median: " + (s == null ? "none" : Convert.ToString(s["fps_median"], CultureInfo.InvariantCulture)));
                    if (!s.ContainsKey("fps_1pct_low") || !s.ContainsKey("cpu_busy_ms_median")) throw new Exception("missing 1% low or busy times: " + string.Join(",", s.Keys));
                }
                finally { try { System.IO.File.Delete(path); } catch { } }
            });
        }
    }
}
