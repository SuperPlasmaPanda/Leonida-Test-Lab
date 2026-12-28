// Checks of the tools for whoever works on the tests: same_runs, memory_from_start, trials, pc_turn, crash_info, a version on trial.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class AgentToolsChecks
    {
        static void Must(bool ok, string said) { if (!ok) throw new Exception(said); }
        static object Again(object o) => Json.Parse(Json.Write(o));   // (as an agent gets it)
        static string Id(string what) => "selftest-" + what + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        static string Look(int n, double at, double x, int cars = 160, string time = "10:00") => U.F(at, "0.000") is string t ? $"bench route: second {n}: at {t}; clock {150000 + (int)(at * 1000)}; cam {U.F(x, "0.00")} -2.50 7.60 0.00 {U.F((359 + at * 2) % 360, "0.00")}; ours {cars} 100; game 0 2; time {time}; weather 7 7; rain 0.000; puddles 0.000; wind -" : "";
        static string[] Flight(double late, Func<int, int> cars = null, Func<int, string> time = null) => new[] { "bench route: the game's own traffic is off; making 260 cars", "bench route: clock 1 start 1000" }.Concat(Enumerable.Range(0, 20).Select(n => Look(n, n + late, 10 * (n + late), cars?.Invoke(n) ?? 160, time?.Invoke(n) ?? "10:00"))).ToArray();
        static SameRuns.Read Read(string label, string[] log, double mb = 9000) => new SameRuns.Read { Label = label, Scene = SceneLog.Seconds(log), Numbers = { ["game_ram_mb"] = new SortedDictionary<int, double>(Enumerable.Range(0, 20).ToDictionary(s => s, s => mb)) } };

        internal static void Run(Action<string, Action> step)
        {
            step("same_runs: a look up to a frame later is the same flight; missing cars, another time or more memory is not", () =>
            {
                string Say(SameRuns.Read a, SameRuns.Read b) => Json.S(SameRuns.Over(a, b), "verdict"); var one = Read("a", Flight(0));
                Must(one.Scene.Count == 20 && one.Scene[3].V("wind") == null && one.Scene[3].V("time") == 600, "read back: " + one.Scene.Count);
                Must(Say(one, Read("b", Flight(0.03))).StartsWith("THE SAME"), Say(one, Read("b", Flight(0.03))));
                var said = Say(one, Read("b", Flight(0, n => n < 7 ? 160 : 158))); Must(said == "NOT THE SAME: the test's own cars (from second 7).", said);
                said = Say(one, Read("b", Flight(0, null, n => n < 12 ? "10:00" : "10:01"))); Must(said == "NOT THE SAME: time of day (from second 12).", said);
                said = Say(one, Read("b", Flight(0), 12000)); Must(said.StartsWith("NOT THE SAME: game memory"), said);
                Must(Say(Read("a", new string[0]), Read("b", new string[0])).StartsWith("NOT KNOWN"), "a deck spin's screen is not known");
                var pc = new Dictionary<string, string> { ["cpu_use_pct"] = "90", ["game_cpu_pct_of_one_core"] = "300", ["cpu_each_logical_pct"] = "90;90;90;90" };
                Must(SameRuns.OthersOf(pc) == 60, "other programs: " + SameRuns.OthersOf(pc)); pc["cpu_each_logical_pct"] = ""; Must(SameRuns.OthersOf(pc) == null, "unknown number of cores");
                // (where each car is: a look a little later is no difference, another place is, and the farthest is named either way)
                string[] Placed(double late, Func<int, double> aside = null, string last = "p2 5.00 5.00 1.00") => Flight(late).SelectMany(l => System.Text.RegularExpressions.Regex.Match(l, @"second (\d+):") is { Success: true } m && int.Parse(m.Groups[1].Value) is int n
                    ? new[] { l, $"bench route: places {n}: at {U.F(n + late, "0.000")}; off 0.001; c1 {U.F(12 * (n + late) + (aside?.Invoke(n) ?? 0), "0.00")} 1.00 7.60" + (n == 0 ? "; " + last : "") } : new[] { l }).ToArray();
                var row = Json.L(SameRuns.Over(Read("a", Placed(0)), Read("b", Placed(0.03))), "items").First(i => Json.S(i, "what") == "where the test's own cars were"); Must(Json.B(row, "same") && Json.S(row, "largest_difference").StartsWith("0.0") && Json.S(row, "largest_difference").Contains("car 1 in second"), Json.Write(row));
                Must(Read("a", Placed(0)).Scene[19].Places["p2"][0] == 5, "one that stands still is not there any more");
                said = Say(Read("a", Placed(0)), Read("b", Placed(0, n => n < 9 ? 0 : 0.5))); Must(said == "NOT THE SAME: where the test's own cars were (from second 9).", said);
                Func<int, double> jumps = n => n < 9 ? 0 : 450; Must(Say(Read("a", Placed(0, jumps)), Read("b", Placed(0.03, jumps))).StartsWith("THE SAME"), "a jump to another street between two looks");
                Func<int, double> out0 = n => n < 9 ? -900 : 0, out1 = n => n < 8 ? -900 : 0; Must(Say(Read("a", Placed(0, out0)), Read("b", Placed(0.03, out1))).StartsWith("THE SAME"), "it came out between the two runs' looks");
                string[] OnRoute(Func<int, double> aside, string off) => Placed(0, aside).Select(l => l.Replace("; off 0.001;", "; off 0.9; cars-off " + off + ";")).ToArray();
                Must(Say(Read("a", OnRoute(null, "0.01")), Read("b", OnRoute(n => n == 5 ? 400 : 0, "0.02"))).StartsWith("THE SAME"), "each was where its route has it"); Must(Say(Read("a", OnRoute(null, "0.01")), Read("b", OnRoute(n => n == 5 ? 400 : 0, "0.4"))).StartsWith("NOT THE SAME: where the test's own cars"), "one was off its route");
                // (people: a step or two of many apart is the same, more is not; a place the game didn't tell is none)
                string[] Crowd(int off) => Placed(0).Select(l => l.Contains(" places 0:") ? l + string.Concat(Enumerable.Range(3, 400).Select(p => $"; p{p} {(p < 3 + off ? 2 : 1)}.00 1.00 1.00")) + "; p900 0.00 0.00 0.00" : l).ToArray();
                Must(Say(Read("a", Crowd(0)), Read("b", Crowd(1))).StartsWith("THE SAME"), "one of 400 a metre off"); Must(Say(Read("a", Crowd(0)), Read("b", Crowd(9))).StartsWith("NOT THE SAME: where the test's own people"), "nine of 400 a metre off");
                // (a normal run looks at the places only in a part's first and last second: some people a step apart there are not known, not different; far apart is)
                string[] Twice(int off, string at) => Crowd(0).Select(l => l.Contains(" places 0:") || l.Contains(" places 19:") ? System.Text.RegularExpressions.Regex.Replace(l, @"p([3-9]|1[01]) 1\.00", m => int.Parse(m.Groups[1].Value) < 3 + off ? $"p{m.Groups[1].Value} {at}" : m.Value) : l).Where(l => !l.Contains(" places ") || l.Contains(" places 0:") || l.Contains(" places 19:")).ToArray();
                var few = SameRuns.Over(Read("a", Twice(0, "")), Read("b", Twice(9, "2.00"))); Must(Json.S(few, "verdict").StartsWith("THE SAME") && Json.Write(few).Contains("too few looks"), "nine a metre apart, seen twice: " + Json.Write(few));
                Must(Say(Read("a", Twice(0, "")), Read("b", Twice(9, "9.00"))).StartsWith("NOT THE SAME: where the test's own people"), "nine eight metres apart, seen twice");
                // (who waits under the ground is seen by nobody, wherever they are there; one who is up in only one of the runs still counts)
                string[] Below(int off, string z) => Crowd(0).Select(l => l.Contains(" places 0:") ? l + string.Concat(Enumerable.Range(1000, 9).Select(p => $"; p{p} {1 + off}.00 1.00 {z}")) : l).ToArray();
                Must(Say(Read("a", Below(0, "-150.00")), Read("b", Below(3, "-150.00"))).StartsWith("THE SAME"), "nine under the ground, three metres off");
                Must(Say(Read("a", Below(0, "-150.00")), Read("b", Below(0, "1.00"))).StartsWith("NOT THE SAME: where the test's own people"), "nine under the ground in one run only");
                said = Say(Read("a", Placed(0)), Read("b", Placed(0, null, "p2 -"))); Must(said == "NOT THE SAME: where the test's own people were (from second 0).", said);
                var other = Read("b", Flight(0)); other.Setup["setting X"] = "1"; Must(Say(one, other).StartsWith("NOT THE SAME TEST: setting X"), Say(one, other));
            });
            step("a flight whose own cars are gone is told at once; the streets of two setups are held against each other", () =>
            {
                Must(SceneLog.Broken(Flight(0)) == null, "a whole scene is broken"); var said = SceneLog.Broken(Flight(0, n => n < 19 ? 160 : 0)); Must(said == "160 of the route's own 260 cars and people are gone in second 19", said);
                Must(SceneLog.Broken(new[] { "bench route: clock 1 start 1000", Look(0, 0, 0, 0) }) == null, "a route with no cars of its own");
                string id = Id("streets"); void Ran(string run, double cars) => U.Write(Path.Combine(Lab.Export, id, run, "run.json"), Json.Write(new Dictionary<string, object> { ["label"] = id + "-" + run, ["measurement"] = new Dictionary<string, object> { ["key"] = "flight" }, ["scene"] = cars < 0 ? null : new Dictionary<string, object> { ["own_cars"] = 0, ["game_cars"] = cars, ["own_people"] = 0, ["game_people"] = 20 } }));
                try
                {
                    Ran("r1", 100); Ran("r2", 60); Ran("r3", -1); Ran("r4", 90); string L(int r) => $"{id}-r{r}";
                    said = SceneLog.Apart(L(1), L(2)); Must(said != null && said.Contains("100 cars against 60") && !said.Contains("people"), said); Must(SceneLog.Apart(L(1), L(3)) == null && SceneLog.Apart(L(1), L(4)) == null, "no counts, or nearly the same, say nothing");
                    Setup Of(int r, double fps) => new Setup { Key = id, Mode = "X", Method = "PresentMon", Samples = new[] { fps, fps, fps }, Labels = L(r) }; said = Setups.VerdictOf(Of(1, 30), Of(2, 35), out _); Must(said.Contains("100 cars against 60"), said);
                }
                finally { Directory.Delete(Path.Combine(Lab.Export, id), true); for (int r = 1; r <= 4; r++) SavedResult.Forget($"{id}-r{r}"); }
            });
            step("a flight is stopped in the second its cars are gone; a trial flies on unless it asked to be stopped", () =>
            {
                string id = Id("poll"), log = Lab.R(id + "-route.txt"); var lines = Flight(0, n => n < 6 ? 160 : 0).Take(9).ToList(); lines.Insert(2, "bench route: zone 1 downtown start");
                Runner.RouteProgress After(bool trying, bool stop, params string[] more) { File.WriteAllLines(log, lines.Concat(more)); var p = new Runner.RouteProgress { Trying = trying, StopTrial = stop }; p.Poll(id, log); return p; }
                try
                {
                    lines.RemoveAt(lines.Count - 1); Must(After(false, false).Finished == null, "stopped a whole scene: " + After(false, false).Finished); var gone = Look(6, 6, 60, 0);
                    Must(After(false, false, gone).Finished?.StartsWith("bench route: STOPPED: 160 of") == true, "not stopped"); Must(After(true, false, gone).Finished == null, "a trial was stopped"); Must(After(true, true, gone).Finished != null, "a trial that asked for it was not");
                    var told = "bench route: trial: 3 cars fell over"; Must(After(true, false, told).Finished == null && After(true, true, told).Finished == "bench route: STOPPED: trial: 3 cars fell over", After(true, true, told).Finished);
                }
                finally { foreach (var f in Directory.GetFiles(Lab.Results, id + "*")) File.Delete(f); }
            });
            step("memory from the start: the climb is found, with the threads that worked then", () =>
            {
                Dictionary<string, string> Row(string head, string row) => head.Split(',').Zip(row.Split(',')).ToDictionary(x => x.First, x => x.Second);
                var rows = Enumerable.Range(0, 60).Select(s => Row(StartMemory.Head, $"{s},{(s >= 50 ? 1 : 0)},{8000 + Climbed(s)},{9000 + Climbed(s)},{6000 - Climbed(s)},20000,64000,5000,,,")).ToList(); int Climbed(int s) => s < 20 ? 0 : s > 30 ? 3000 : (s - 20) * 300;
                var threads = new[] { "20,1,main,90.0", "25,7,loader,95.0", "30,7,loader,99.0", "30,1,main,10.0" }.Select(r => Row(StartMemory.ThreadHead, r)).ToList();
                var o = Again(StartMemory.Said(rows, threads, 10)); var c = Json.L(o, "climbs"); Must(c.Count == 1 && Json.N(c[0], "climbed_mb") == 3000 && Json.N(c[0], "from_second") >= 15 && Json.N(c[0], "to_second") >= 30, Json.Write(o, false));
                Must(Json.S(Json.L(c[0], "busiest_threads")[0], "thread") == "loader" && Json.N(o, "least_free_ram_mb") == 3000 && Json.N(o, "timing_started_at_second") == 50 && Json.L(o, "rows").Count == 6, Json.Write(o, false));
                StartMemory.OnlyItsPart(rows, new[] { "from_s=50", "seconds=10" }); Must(rows.Count(r => r["timed"] == "1") == 10, "a plain spin was changed");
                StartMemory.OnlyItsPart(rows, new[] { "from_s=55", "seconds=3", "flight_only=1" }); o = Again(StartMemory.Said(rows, threads, 0)); Must(Json.N(o, "timing_started_at_second") == 55 && rows.Count(r => r["timed"] == "1") == 3, "a flight's own part: " + Json.Write(o, false));
                Must(StartMemory.Said(new List<Dictionary<string, string>>(), null, 0) == null, "nothing read is nothing told");
            });
            step("memory from the start: a program that runs is read every second, and by its threads", () =>
            {
                string id = Id("start"); var end = DateTime.Now.AddSeconds(20); var clock = System.Diagnostics.Stopwatch.StartNew(); bool over = false;
                try
                {
                    // (a clock four times as fast: its two looks at the threads lie 5 s apart)
                    StartMemory.Start(id, () => Environment.ProcessId, () => 4 * clock.Elapsed.TotalSeconds, () => false, () => over);
                    while (DateTime.Now < end && (U.Csv(Lab.R(id + "-start-threads.csv")).Count == 0 || U.Csv(Lab.R(id + "-from-start.csv")).Count < 5)) { double x = 0; for (int i = 0; i < 20000000; i++) x += Math.Sqrt(i); GC.KeepAlive(x); }
                    over = true; System.Threading.Thread.Sleep(300); var rows = U.Csv(Lab.R(id + "-from-start.csv")); Must(rows.Count >= 5 && U.D(rows[0].Get("game_ram_mb")) > 10 && U.D(rows[0].Get("game_own_mb")) > 0, "rows: " + rows.Count);
                    Must(U.Csv(Lab.R(id + "-start-threads.csv")).Any(r => U.D(r.Get("pct_of_one_core")) > 5), "no busy thread");
                }
                finally { over = true; foreach (var f in Directory.GetFiles(Lab.Results, id + "*")) File.Delete(f); }
            });
            step("shaders saved while timed: a few files are enough, before and after do not count", () =>
            {
                GameWatch Watch(Func<int, double> rate) { var w = new GameWatch(); for (int t = 0; t <= 100; t += 2) w.Add(new GameSample { T = t, Write = 0.01, Shader = rate(t), Window = true }); return w; }
                Must(!Watch(t => t < 40 ? 0.5 : 0).Compiled(40, 84), "made before the timing"); Must(Watch(t => t == 60 ? 0.035 : 0).Compiled(40, 84), "0.07 MB in one reading"); Must(!Watch(t => t == 60 ? 0.01 : 0).Compiled(40, 84), "0.02 MB"); Must(!Watch(t => t > 90 ? 1 : 0).Compiled(40, 84), "made after it");
                // (the graphics driver keeps one cache for every program: what the game itself did not write is another's, a browser's for one)
                var other = new GameWatch(); for (int t = 0; t <= 100; t += 2) other.Add(new GameSample { T = t, Write = 0.0005, Shader = t == 60 ? 2 : 0, Window = true }); Must(!other.Compiled(40, 84), "another program's shaders");
                // (24 Dec 2026, a file of 1 MB put there by hand: over 44 s the game had written 0.33 MB of other things, a little at a time)
                var hand = new GameWatch(); for (int t = 0; t <= 100; t += 2) hand.Add(new GameSample { T = t, Write = 0.0075, Shader = t == 60 ? 0.5 : 0, Window = true }); Must(!hand.Compiled(40, 84) && hand.ShaderMb(40, 84) < 0.045, "a file put there by hand: " + hand.ShaderMb(40, 84));
                var drip = new GameWatch(); for (int t = 0; t <= 100; t += 2) drip.Add(new GameSample { T = t, Write = 0, Shader = 0.005, Window = true }); Must(!drip.Compiled(40, 84), "another program's shaders, a few at a time: " + drip.ShaderMb(40, 84));
            });
            step("jobs on the PC: timed runs alone, others side by side, ended by the clock, passed over when nobody comes", () =>
            {
                var l = new PcTurns.Line(); var t0 = new DateTime(2026, 12, 24, 18, 0, 0); DateTime At(double min) => t0.AddMinutes(min);
                PcTurns.Turn T(string id, int min, string kind = "alone") => new PcTurns.Turn { Id = id, Who = "Agent " + id, What = "tests", Minutes = min, Kind = kind };
                l.Ask(T("a", 30), At(0)); l.Ask(T("b", 20), At(1)); l.Ask(T("c", 20), At(2)); Must(l.Start("b", At(2)) != null, "b jumped the line"); Must(l.Start("a", At(2)) == null, "a");
                Must(l.Said() == "Testing until 6:32 PM, please don't touch the PC: tests (Agent a)\nNext: tests (Agent b), tests (Agent c)", l.Said()); Must(l.Start("b", At(10)).Contains("until 18:32"), l.Start("b", At(10)));
                Must(l.Longer("a", 60, At(10)) == null && l.Now.Single().Until == At(70), "longer"); Must(l.Longer("a", 180, At(20)) != null && l.Now.Single().Until == At(182), "longer than a job may be");
                l.Tidy(At(183)); Must(!l.Now.Any() && l.Said() == null, "its time is up"); Must(l.Start("c", At(185)) != null, "c before b's ten minutes are over"); Must(l.Start("c", At(193)) == null && !l.Waiting.Any(), "b did not come");
                l.Done("c", At(194)); Must(l.Turns.Count == 0 && l.Start("c", At(194)) != null, "done");
                // (sharers go beside each other and a game; a timed run waits for them, and nobody new gets in before it)
                l.Ask(T("s", 30, "share"), At(200)); l.Ask(T("g", 30, "game"), At(200)); l.Ask(T("s2", 60, "share"), At(200)); l.Ask(T("g2", 30, "game"), At(200)); Must(new[] { "s", "g", "s2" }.All(x => l.Start(x, At(201)) == null) && l.Start("g2", At(201)) != null, "beside each other"); l.Done("g2", At(201));
                l.Ask(T("t", 30), At(202)); l.Ask(T("s3", 30, "share"), At(203)); Must(l.Start("t", At(203)) != null && l.Start("s3", At(203)).StartsWith("Agent t asked first"), "a timed run waits, and sharers behind it"); Must(l.Longer("s", 60, At(204)).Contains("waiting for the PC"), "a sharer goes on for ever");
                l.Done("s", At(205)); l.Done("g", At(205)); l.Done("s2", At(206)); Must(l.Start("s3", At(207)) != null && l.Start("t", At(208)) == null && l.Start("s3", At(209)) != null, "alone"); l.Done("t", At(210)); Must(l.Start("s3", At(211)) == null, "the sharer after it");
                // (a game nobody starts is passed over, though sharers come and go meanwhile)
                l.Ask(T("g3", 30, "game"), At(212)); l.Tidy(At(212)); l.Done("s3", At(220)); l.Ask(T("g4", 30, "game"), At(221)); Must(l.Start("g4", At(223)) == null, "a game nobody started held the next one");
                // (while the Lab tests, nobody is passed over for not coming: their ten minutes begin after it)
                l.Done("g4", At(224)); foreach (var x in l.Turns.ToList()) l.Done(x.Id, At(224)); l.Ask(T("w", 30), At(230)); l.Ask(T("w2", 30), At(230)); l.Testing = true; foreach (int m in new[] { 235, 250, 270 }) l.Tidy(At(m)); l.Testing = false; l.Tidy(At(271));
                Must(l.Waiting.First().Id == "w" && l.Start("w", At(279)) == null, "passed over while the Lab was testing"); Must(Json.N(new Dictionary<string, object> { ["n"] = 5 }, "n") == 5, "a whole number");
                string who = Id("turn"); Must(PcTurns.Change((x, now) => { x.Ask(new PcTurns.Turn { Id = who, Who = "check", What = "check", Minutes = 1, Kind = "share", Holds = true }, now); return x.Start(who, now); }) == null && PcTurns.Look().Now.Single() is { Holds: true, Kind: "share", What: "check" } mine && mine.Id == who, "kept in the file");
                PcTurns.Change((x, now) => { x.Done(who, now); return 0; }); Must(!PcTurns.Look().Now.Any(), "given back");
            });
            step("work while the person is away: only agents' tests wait, a job waits too and keeps nobody else, and off pauses them", () =>
            {
                var (touch, shown, tick, offered, was) = (Away.LastTouch, Away.Shown, Away.Tick, Away.Offered, Lab.Get(Away.Setting, "0")); string id = Id("away"), file = Path.Combine(Lab.Queue, id + ".txt"), now = Path.Combine(Lab.Queue, id + "-now.txt");
                try
                {
                    uint at = 5_000_000, last = at; string open = null; Away.LastTouch = () => last; Away.Shown = () => open; Away.Tick = () => at; Away.Offered = true;
                    string[] theirs = { id, "WHY=x" }, agents = { id, "FROM=agent" }; Lab.Set(Away.Setting, "0"); Must(!Away.Waits(agents) && Away.Said() == null, "off"); Away.Turn(true);
                    Must(Away.Waits(agents) && !Away.Waits(theirs) && !Away.Waits(agents.Append("WHEN=now")), "which tests wait"); Must(QueueCheck.Known.Contains("WHEN"), "WHEN is no known key");
                    at += 599_000; Must(Away.Here() != null, "9:59 minutes"); at += 1000; Must(Away.Here() == null, "ten minutes: " + Away.Here()); open = "a program fills a whole screen"; Must(Away.Here() == open, "a film"); open = null;
                    last = uint.MaxValue - 1000; at = 5000; Must(Away.Here() != null, "the clock began again at zero"); at = 599_000; Must(Away.Here() == null, "ten minutes over the clock's end"); last = 0; Must(Away.Here() != null, "not told");
                    string seen = Lab.R("person-here.txt"); Away.Tell(true, null); Must(File.Exists(seen) && File.ReadAllText(seen).Trim() == "", "the runner's word for the agents: away"); Away.Tell(true, "a film"); Must(File.ReadAllText(seen).Trim() == "a film", "the runner's word for the agents: there"); Away.Tell(false, null); Must(!File.Exists(seen), "left behind when turned off");
                    var l = new PcTurns.Line { Here = true }; var t0 = new DateTime(2026, 12, 24, 18, 0, 0); PcTurns.Turn T(string name, string kind) => new PcTurns.Turn { Id = name, Who = name, What = "x", Minutes = 30, Kind = kind };
                    l.Ask(T("t", "alone"), t0); l.Ask(T("s", "share"), t0); Must(l.Start("t", t0).Contains("away") && l.Start("s", t0) == null, "a timed job started with the person there, or held the other"); l.Tidy(t0.AddMinutes(29)); Must(l.Waiting.Single().Id == "t", "passed over while the person was there");
                    l.Here = false; Must(l.Start("t", t0.AddMinutes(29)) != null, "beside the other"); l.Done("s", t0.AddMinutes(30)); Must(l.Start("t", t0.AddMinutes(30)) == null, "away and alone");
                    Directory.CreateDirectory(Lab.Queue); File.WriteAllLines(file, agents); File.WriteAllLines(now, agents.Append("WHEN=now")); Must(Away.Said().Contains("away for 10 minutes"), "the bar: " + Away.Said());
                    Away.Turn(false); Must(!File.Exists(file) && File.Exists(now) && File.Exists(Path.Combine(Lab.Paused, id + ".txt")), "turned off: set aside");
                }
                finally
                {
                    (Away.LastTouch, Away.Shown, Away.Tick, Away.Offered) = (touch, shown, tick, offered); Lab.Set(Away.Setting, was);
                    foreach (var f in new[] { file, now, Path.Combine(Lab.Paused, id + ".txt") }) File.Delete(f);
                }
            });
            step("full check: what a good result is, a hole in Play's record, and one verdict over the list", () =>
            {
                Dictionary<string, object> R(params (string, object)[] more) { var r = new Dictionary<string, object> { ["counted"] = true, ["locked"] = true, ["motion_blur"] = "off", ["motion_blur_confirmed"] = true, ["method"] = "PresentMon", ["frames"] = new Dictionary<string, object> { ["fps_median"] = 40.0, ["fps_1pct_low"] = 27.0 } }; foreach (var (k, v) in more) r[k] = v; return r; }
                string J(object r, bool trial = false) => FullCheck.Judge(r, "x", trial).Item1; Must(J(R()) == "passed" && J(R(("counted", false))) == "failed" && J(R(("locked", false))) == "failed" && J(R(("motion_blur", "on"))) == "failed" && J(null) == "failed", "a counted test");
                Must(J(R(("counted", false), ("locked", false)), true) == "passed" && J(R(), true) == "failed" && J(R(("counted", false), ("frames", null)), true) == "failed", "a trial");
                List<Dictionary<string, string>> Rows(IEnumerable<int> at) => at.Select(s => new Dictionary<string, string> { ["time"] = "x", ["second"] = s.ToString() }).ToList();
                Must(FullCheck.PlayGaps(Rows(Enumerable.Range(1, 60))) == null && FullCheck.PlayGaps(Rows(Enumerable.Range(1, 40).Concat(Enumerable.Range(50, 20)))) != null && FullCheck.PlayGaps(Rows(Enumerable.Range(1, 9))) != null && FullCheck.PlayGaps(Rows(new int[0])) != null, "a hole");
                object S(string what, string result) => new Dictionary<string, object> { ["what"] = what, ["result"] = result };
                Must(FullCheck.Verdict(new[] { S("a", "passed"), S("b", "not checked") }).StartsWith("GOOD: all 1") && FullCheck.Verdict(new[] { S("a", "passed"), S("b", "failed") }).StartsWith("NOT GOOD: 1 of 2 checks failed (b)"), "the verdict");
            });
            step("shader jobs: each build once, in order, out of the line only when it is over; and what they give way to", () =>
            {
                string a = Id("sh-a"), b = Id("sh-b"); var none = new PcTurns.Line(); var t0 = new DateTime(2026, 12, 24, 18, 0, 0);
                try
                {
                    Must(ShaderLine.Add(new[] { a, b, a }).Count == 2 && ShaderLine.Add(new[] { b }).Count == 0, "twice in the line"); var l = ShaderLine.Look(); Must(l.Waiting.IndexOf(a) + 1 == l.Waiting.IndexOf(b), "the order");
                    ShaderLine.Ended(a, "made", 1.26); l = ShaderLine.Look(); Must(!l.Waiting.Contains(a) && l.Waiting.Contains(b) && (string)l.Done.Last()["build"] == a, "one made"); Must(ShaderLine.Remove(b) && !ShaderLine.Remove(b), "taken out");
                }
                finally { ShaderLine.Change(l => { l.Waiting.RemoveAll(x => x == a || x == b); l.Done.RemoveAll(x => (string)x["build"] == a); return 0; }); }
                string[] own = { "x-r1", "WHY=x" }, agents = { "y-r1", "FROM=agent" }; Must(ShaderLine.Hold(null, null, new[] { agents }, none) == null, "an agent's test held them"); Must(ShaderLine.Hold(null, null, new[] { agents, own }, none) != null && ShaderLine.Hold("z-r1", null, new string[0][], none) != null && ShaderLine.Hold(null, "a game", new string[0][], none) == "a game", "what goes first");
                none.Ask(new PcTurns.Turn { Id = "s", Who = "S", What = "copying", Minutes = 5, Kind = "share" }, t0); none.Start("s", t0); Must(ShaderLine.Hold(null, null, new string[0][], none) == null, "beside copying"); none.Done("s", t0); none.Ask(new PcTurns.Turn { Id = "t", Who = "T", What = "timing", Minutes = 5 }, t0); none.Start("t", t0); Must(ShaderLine.Hold(null, null, new string[0][], none) == "T has the PC: timing", "a timed job");
                var line = new ShaderLine.Line { Waiting = { "one-1.0", "two-1.0" } }; Must(ShaderLine.Said(line, "one-1.0", 41.7, null).Contains(": 42%") && ShaderLine.Said(line, null, -1, "a game").Contains("(a game)") && ShaderLine.Said(new ShaderLine.Line(), null, -1, null) == null, "the bar");
            });
            step("a trial: its lines only with TRIAL=1, never on a leaderboard, its files kept as they were", () =>
            {
                string id = Id("trial"), build = Path.Combine(Lab.Builds, id), src = Path.Combine(Lab.Root, id); Directory.CreateDirectory(build); Directory.CreateDirectory(src); var route = Path.Combine(src, "my-flight.txt"); var dll = Path.Combine(src, "new-addon.dll"); File.WriteAllText(route, "route my-flight\n"); File.WriteAllText(dll, "one");
                try
                {
                    Must(QueueCheck.Problems(new[] { id, "REPO=" + build, "ROUTE=x", "ADDON=" + dll }).Count == 1 && QueueCheck.Problems(new[] { id, "REPO=" + build, "TRIAL=1", "ROUTE=x", "ADDON=" + dll }).Count == 0, "ADDON without TRIAL");
                    var why = RunValid.Why(new Dictionary<string, object>(), null, 50, new[] { "TRIAL=1" }); Must(why != null && why.Contains("TRIAL=1"), "counted: " + why);
                    var o = Again(Agent.Ask("trial_test", Json.Write(new Dictionary<string, object> { ["name"] = id, ["build"] = id, ["route"] = route, ["addon"] = dll, ["runs"] = 1.0, ["lines"] = new List<object> { "TIMER=0" } }, false))); Must(Json.L(o, "queued").Count == 1, Json.Write(o, false));
                    var lines = Json.L(o, "lines").Select(Convert.ToString).ToList(); var kept = U.Key(lines, "ADDON"); File.WriteAllText(dll, "two"); Must(kept != dll && File.ReadAllText(kept) == "one" && Path.GetFileName(U.Key(lines, "ROUTE")) == "my-flight.txt" && lines.Contains("TRIAL=1") && lines.Contains("TIMER=0") && lines.Contains("AUTO=1"), string.Join(" ", lines));
                    Must(Trial.AddOn(id + "-r1", lines, U.Key(lines, "ROUTE")) == kept, "its add-on"); var told = Trial.Report(id + "-r1", lines); Must((string)told["addon_sha256"] == StagedFile.Hash(kept) && told.ContainsKey("route_sha256"), "its fingerprints");
                    // (two add-ons in turns; and one against the Lab's own, which has none: that side is the reference whichever way it is asked)
                    o = Again(Agent.Ask("trial_test", Json.Write(new Dictionary<string, object> { ["name"] = id + "x", ["build"] = id, ["route"] = route, ["addon"] = dll, ["addon_b"] = "lab", ["runs"] = 3.0 }, false))); Must(Json.L(o, "queued").Count == 6 && Json.L(o, "test_lines").Contains("AUTO=1") && Json.L(o, "reference_lines").Contains("AUTO=1") && !Json.L(o, "reference_lines").Any(l => l.ToString().StartsWith("ADDON=")) && Json.L(o, "test_lines").Any(l => l.ToString().StartsWith("ADDON=")), Json.Write(o, false));
                    o = Again(Agent.Ask("trial_test", Json.Write(new Dictionary<string, object> { ["name"] = id + "y", ["build"] = id, ["route"] = route, ["addon_b"] = dll, ["dry_run"] = true }, false))); Must(Json.S(o, "sides") != null && Json.L(o, "test_lines").Any(l => l.ToString().StartsWith("ADDON=")), Json.Write(o, false));
                    o = Again(Agent.Ask("trial_test", Json.Write(new Dictionary<string, object> { ["name"] = id + "z", ["build"] = id, ["route"] = route, ["lines"] = new List<object> { "VICTORY_X=1" }, ["lines_b"] = new List<object> { "VICTORY_X=0" }, ["dry_run"] = true }, false))); Must(Json.L(o, "test_lines").Contains("VICTORY_X=1") && Json.L(o, "reference_lines").Contains("VICTORY_X=0"), Json.Write(o, false));
                }
                finally
                {
                    Directory.Delete(build, true); Directory.Delete(src, true); foreach (var d in (Directory.Exists(Trial.Folder) ? Directory.GetDirectories(Trial.Folder, id + "*") : new string[0])) Directory.Delete(d, true);
                    foreach (var f in Directory.GetFiles(Lab.Results, id + "*").Concat((Directory.Exists(Lab.R("ab-sets")) ? Directory.GetFiles(Lab.R("ab-sets"), id + "*") : new string[0])).Concat(Lab.QueueFiles(Lab.Queue).Where(f => U.First(f).Contains(id)))) File.Delete(f);
                }
            });
            step("a try that had to be killed: what it left in a build goes, a file changed since stays", () =>
            {
                var at = Lab.R("selftest-" + Id("takeout")); string build = Path.Combine(at, "build"), one = Path.Combine(at, "run-lifetime", "x-r1"); Directory.CreateDirectory(build); Directory.CreateDirectory(one);
                try
                {
                    File.WriteAllText(Path.Combine(at, "stub"), "stub"); foreach (var n in new[] { "a.dll", "b.asi" }) StagedFile.Copy(Path.Combine(at, "stub"), Path.Combine(build, n), Path.Combine(one, "files.txt")); StagedFile.Copy(Path.Combine(at, "stub"), Path.Combine(build, "c.dll"), Path.Combine(at, "input-stubs-placed.txt"));
                    File.WriteAllText(Path.Combine(build, "b.asi"), "the player's own"); TryVersion.TakeOut(at); Must(string.Join(" ", Directory.GetFiles(build).Select(Path.GetFileName)) == "b.asi", string.Join(" ", Directory.GetFiles(build)));
                    var ini = Path.Combine(build, "env.ini"); File.WriteAllText(ini, "x = 1\r\n" + Hustler.Mark + "\r\nLARP_DATA_DIR = gone\r\n"); File.WriteAllText(Path.Combine(at, "env-lines-placed.txt"), ini + "\r\n");
                    TryVersion.TakeOut(at); Must(File.ReadAllText(ini) == "x = 1" && !File.Exists(Path.Combine(at, "env-lines-placed.txt")), "its lines stay in the build's env.ini: " + File.ReadAllText(ini));
                }
                finally { Directory.Delete(at, true); }
            });
            step("crash_info: a run's record, settings, memory and log in one answer", () =>
            {
                string id = Id("crash") + "-r1";
                try
                {
                    File.WriteAllLines(Lab.R(id + "-crash.txt"), new[] { "crash record of " + id, "likely cause: out of memory", "exit code: 1", Crash.LastLines, "  x" }); File.WriteAllLines(Lab.R(id + "-switches.txt"), new[] { "VICTORY_X=1", "VICTORY_GAMERTAG=somebody" });
                    File.WriteAllLines(Lab.R(id + "-from-start.csv"), new[] { StartMemory.Head }.Concat(Enumerable.Range(0, 90).Select(s => $"{s},0,{s},{s},,,,,,,"))); File.WriteAllLines(Lab.R(id + "-ztrx.log"), Enumerable.Range(0, 100).Select(i => "line " + i));
                    var o = Again(CrashInfo.Of(id, null, 10)); Must(Json.S(o, "likely_cause") == "out of memory" && Json.L(o, "settings").Contains("VICTORY_X=1") && !Json.Write(o).Contains("somebody") && Json.L(o, "end_of_" + id + "-ztrx.log").Count == 10, Json.Write(o, false));
                    var m = Json.L(o, "memory_last_minute"); Must(m.Count >= 12 && m.Count < 20 && Json.N(m[m.Count - 1], "time_s") == 89 && Json.N(m[0], "time_s") == 30, "memory: " + m.Count); Must(!Json.L(o, "crash_record").Contains("  x") && CrashInfo.Of("no-such-run", null, 10) == null, "record");
                }
                finally { foreach (var f in Directory.GetFiles(Lab.Results, id + "*")) File.Delete(f); }
            });
            step("what the Lab itself did otherwise is a difference; names stay out of crash_info; a Play closed from outside is told", () =>
            {
                string id = Id("side"), play = Path.Combine(Lab.R("play"), id + "-20261224-110000");
                try
                {
                    File.WriteAllLines(Lab.R(id + "-a-r1-switches.txt"), new[] { "REPO=x", "TIMER=0", "VICTORY_X=1" }); File.WriteAllLines(Lab.R(id + "-b-r1-switches.txt"), new[] { "REPO=x", "VICTORY_X=1" });
                    Setup S(string side) => new Setup { Key = id + side, Mode = "X", Build = "x", Labels = id + side + "-r1", Samples = new[] { 40.0 }, Runs = 1, Med = 40 };
                    var rows = Setups.BuildDiffs(S("-a"), S("-b"), out _); Must(rows.Count(r => r.Name == "The Lab's card timer" && r.A == "off" && r.B == "on") == 1 && !rows.Any(r => r.Name == "The Lab's hook"), string.Join(" | ", rows.Select(r => r.Name)));
                    Must(SameRuns.From(id + "-a-r1").Setup["The Lab's card timer"] == "off", "same_runs");
                    string me = Environment.UserName; if (me.Length >= 3) Must(BugReport.NoNames("C:\\Users\\" + me + "\\a.dmp") == "C:\\Users\\<user>\\a.dmp", BugReport.NoNames("C:\\Users\\" + me + "\\a.dmp"));
                    Directory.CreateDirectory(play); File.WriteAllText(Path.Combine(play, "session.json"), Json.Write(new Dictionary<string, object> { ["build"] = id, ["started"] = "2026-12-24T11:00:00", ["exit_code"] = -1, ["end"] = PlayRecord.Why(-1) }));
                    var said = Agent.Ask("crash_info", Json.Write(new Dictionary<string, object> { ["build"] = id }, false)).ToString(); Must(said.Contains("closed from outside") && said.Contains("exit code -1"), said);
                }
                finally { foreach (var f in Directory.GetFiles(Lab.Results, id + "*")) File.Delete(f); if (Directory.Exists(play)) Directory.Delete(play, true); }
            });
            step("a whole preset on the board: its settings say its name, its own reasons stay", () =>
            {
                var run = new Dictionary<string, object> { ["extra_settings"] = Enumerable.Range(0, 23).Select(i => (object)$"LARP_ZQ{i}=1").ToList(), ["board_why"] = "PRESET: PS5 Pro V2; LARP_ZQ3: crashes when on" };
                var c = Community.Changes(run); Must(c.Count == 23 && c.Count(x => Json.S(x, "why") == "preset PS5 Pro V2") == 22 && Json.S(c[3], "why") == "crashes when on", Json.Write(c, false));
                var said = Community.ChangesText(new Dictionary<string, object> { ["changes"] = c }); Must(said.Contains("LARP_ZQ3 = 1, crashes when on; preset PS5 Pro V2 (22 settings: "), said);
                run["board_why"] = null; run["benchmark_preset"] = new string('n', 90); Must(Community.Changes(run).All(x => Json.S(x, "why").Length <= 60), "too long for the relay");
            });
        }
    }
}
