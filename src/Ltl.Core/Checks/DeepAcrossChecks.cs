// Checks of the faults found by following one thing through the whole program: a benchmark's numbers from the frames to the board, Pause
// from the button to the next test, a private name from the settings to a bug report.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class DeepAcrossChecks
    {
        static void Must(bool ok, string said) { if (!ok) throw new Exception(said); }

        internal static void Run(Action<string, Action> step)
        {
            var log = new[] { "bench route: zone 1 road start", "bench route: clock 1 start 1000", "bench route: clock 1 end 11000", "bench route: zone 2 coast start", "bench route: clock 2 start 50000", "bench route: clock 2 end 60000" };
            List<object> parts(IEnumerable<(double At, double Ms)> frames)
            {
                var csv = Lab.R("selftest-" + Guid.NewGuid().ToString("N") + ".csv"); File.WriteAllLines(csv, new[] { "CPUStartTimeInMs,MsBetweenPresents" }.Concat(frames.Select(f => U.F(f.At, "0.###") + "," + U.F(f.Ms, "0.###"))));
                try { return FlightPlaces.Of(PmTable.Load(csv), log, 1000); } finally { File.Delete(csv); }
            }
            step("a benchmark's parts: a late first frame moves none of them, and a frozen part makes the run count for nothing", () =>
            {
                // (the first frame 400 ms after the start, none right at the end of a part, which would be the last of that part; 20 ms a frame in the first ten seconds, 50 ms in the next)
                var f = new List<(double, double)>(); for (double t = 400.5; t < 19990;) { double ms = t < 10000 ? 20 : 50; f.Add((t, ms)); t += ms; }
                var two = parts(f); Must(two.Count == 2 && Json.N(two[0], "frames") == 480 && Json.N(two[1], "frames") == 200, Json.Write(two));
                var frozen = parts(f.Where(x => x.Item1 < 10000 || x.Item1 > 19900)); Must(frozen.Count == 2 && Json.S(frozen[1], "name") == "coast" && Json.N(frozen[1], "fps_median") == null, Json.Write(frozen));
                var whole = FlightPlaces.Overall(new Dictionary<string, object> { ["fps_median"] = 50.0 }, frozen); Must(!whole.ContainsKey("fps_median") && FlightPlaces.Missing(whole) != null, Json.Write(whole));
                Must(FlightPlaces.Missing(FlightPlaces.Overall(new Dictionary<string, object> { ["fps_median"] = 50.0 }, two)) == null, "a whole benchmark is called incomplete");
            });
            step("a benchmark's stutters: a slower part's first frames are none, a long frame in it is one", () =>
            {
                var ms = Enumerable.Repeat(10.0, 200).Concat(Enumerable.Repeat(30.0, 200)).ToArray(); ms[300] = 90;
                var places = new List<object> { new Dictionary<string, object> { ["name"] = "road", ["frames"] = 200 }, new Dictionary<string, object> { ["name"] = "coast", ["frames"] = 200 } };
                var slow = Frames.Slow(ms, places); Must(slow.Count(x => x) == 1 && slow[300], "slow: " + string.Join(" ", Enumerable.Range(0, 400).Where(i => slow[i])));
                Must(Frames.Slow(ms, null).Count(x => x) > 1, "without its parts the step is seen");
            });
            step("Pause: only the test that was going on then waits with the others when it is done again", () =>
            {
                var current = Lab.R("current-run.txt"); var had = File.Exists(current) ? File.ReadAllText(current) : null; if (File.Exists(Lab.R("paused-during.txt"))) return;   // (a real pause is on)
                try
                {
                    File.WriteAllText(current, "selftest-pause-r1\r\n"); Must(QueuePause.On() == "selftest-pause-r1", "the test going on is not seen");
                    Must(QueuePause.FolderFor("selftest-pause-r1") == Lab.Paused && QueuePause.FolderFor("selftest-pause-r2") == Lab.Queue, "where a test done again goes");
                    QueuePause.Off(); Must(QueuePause.FolderFor("selftest-pause-r1") == Lab.Queue, "after Resume");
                }
                finally { QueuePause.Off(); if (had == null) File.Delete(current); else File.WriteAllText(current, had); }
            });
            step("bug reports: a private setting's value is taken out of the game's log too, and who is signed in", () =>
            {
                var key = new[] { "NEWGAME_PROFILE_NAME", "NEWGAME_USERNAME", "NEWGAME_GAMERTAG", "NEWGAME_ACCOUNT" }.First(Community.IsPrivate);
                var said = BugReport.Without(new[] { key + "=Zanzibar", "NEWGAME_FOG=low" }, new[] { "hello Zanzibar!", "Zanzibars", "fog low" }).ToList();
                Must(said[0] == "hello <name>!" && said[1] == "Zanzibars" && said[2] == "fog low", string.Join(" | ", said));
                var line = BugReport.Scrub("xbox: signed in as Zanzibar, ok"); Must(!line.Contains("Zanzibar") && line.EndsWith(", ok"), line); line = BugReport.Scrub("gamertag is not set"); Must(line == "gamertag is not set", line);
            });
            step("a run of this name that waits to be saved does not swallow its repeat", () =>
            {
                string label = "selftest-claim-" + Guid.NewGuid().ToString("N").Substring(0, 8), sum = Lab.R(label + ".csv"); File.WriteAllText(sum, "label,fps\r\n");
                try
                {
                    Must(!RunRecovery.Completed(label, sum, new[] { label, "REPO=x", "REDO=1" }), "a run nobody has done is called done");
                    File.AppendAllText(sum, label + ",50\r\n"); Must(RunRecovery.Completed(label, sum) && RunRecovery.Completed(label, sum, new[] { label }), "a saved run is not seen");
                }
                finally { File.Delete(sum); }
            });
            step("a drive's root between quotes: its last \\ does not take the quote after it", () =>
                Must(U.QuoteEnd(@"E:\") == @"E:\\" && U.QuoteEnd(@"E:\Games") == @"E:\Games" && U.QuoteEnd("") == "" && U.QuoteEnd(null) == "", U.QuoteEnd(@"E:\")));
            step("a locked benchmark with cars left out, or a late start, is not the same as the others", () =>
            {
                Must(LockedTest.Missed(new[] { "bench route: 110 of 640 cars are left out: this game's lists have no room for more" })?.Contains("110 of its 640 cars") == true, "cars left out");
                Must(LockedTest.Missed(new[] { "bench route: 23 of 446 people are left out: with 60 in the cars there is no room for more", "bench route: making 640 cars" }) == null, "the 23 who never fit are the same in every run");
            });
            step("overlay: the card timer's word goes to the stutter it means", () =>
            {
                var now = DateTime.UtcNow; var had = new List<KeyValuePair<DateTime, string>> { new(now.AddSeconds(-30), "a (52 ms)"), new(now.AddSeconds(-2), "b (51 ms)"), new(now, "c (90 ms)") };
                Must(OverlayMath.Meant(had, now, 52) == 1 && OverlayMath.Meant(had, now, 89) == 2 && OverlayMath.Meant(had, now, 60) == -1, "the wrong one");
            });
            step("clean-up: a link above the Lab's own folder is the person's choice, one inside it is left alone", () =>
            {
                if (OperatingSystem.IsWindows()) return;   // (making a link needs a permission there)
                var dir = Lab.R("selftest-link-" + Guid.NewGuid().ToString("N").Substring(0, 8)); var real = Path.Combine(dir, "real"); Directory.CreateDirectory(real); File.WriteAllText(Path.Combine(real, "a.txt"), "x");
                try
                {
                    CleanupPlan.CheckPath(Path.Combine(real, "a.txt")); Directory.CreateSymbolicLink(Path.Combine(dir, "link"), real); bool refused = false;
                    try { CleanupPlan.CheckPath(Path.Combine(dir, "link", "a.txt")); } catch (IOException) { refused = true; }
                    Must(refused, "a file reached through a link in the Lab would be deleted");
                }
                finally { File.Delete(Path.Combine(dir, "link")); Directory.Delete(dir, true); }
            });
        }
    }
}
