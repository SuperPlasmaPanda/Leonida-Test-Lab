// The two locked tests (Lab 3.2): in the deck spin and the camera flight the cars, people, traffic lights, wind, clouds, time, weather,
// camera and starting moment are the same in every run (Max, 23 Dec 2026). They took the place of the tests that let them differ, which
// are still run where the Lab's add-on can't be put into the game: such a result is of the older version, as every one from before 3.2
// is, and is never averaged, ranked or compared with a locked one (Measurement.Key, SpinKind, the board's "timing").
// A locked test is a route for the add-on, beside the plain files; a test in the queue is asked for as it always was.
// The benchmark has both in one start of the game, with a street at night, a road and the coast (Max, 24 Dec 2026): places\benchmark.py makes its route.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class LockedTest
    {
        internal const string Benchmark = "benchmark", Flight = "virage-downtown-60s", Deck = "deck-spin", Suffix = "-locked";
        // Whether a test asked for by this route (ROUTE=, run.json "route") is the benchmark.
        internal static bool IsBenchmark(string route) => Path.GetFileNameWithoutExtension((route ?? "").Trim()).Equals(Benchmark, StringComparison.OrdinalIgnoreCase);

        static string Shipped(string name) => Path.Combine(RouteBench.Shipped, name + ".txt");
        static bool Same(string a, string b) => File.Exists(a) && File.Exists(b) && StagedFile.Hash(a) == StagedFile.Hash(b);

        // The locked file of the test asked for; null: it is another test (a route, a start, a length or an input of its own, a trial,
        // or LOCKED=0). asked: the route's file, null for the deck. A warm-up of the deck stays the plain one: it is there to make the
        // shaders, for as long as that takes, and the same place is seen; a flight's flies past the locked one's cars and people.
        internal static string FileOf(string label, IReadOnlyList<string> lines, string asked)
        {
            bool has(string l) => lines.Contains(l); if (PictureTest.Is(asked)) return asked;   // (a picture test has no older version)
            if (has("LOCKED=0") || has("TRIAL=1") || has("PRESS=0") || has("GUARD=0") || U.Key(lines, "ADDON") != null || !PlainInput(lines, asked == null)) return null;
            if (asked != null) return new[] { Benchmark, Flight }.Where(n => Same(asked, Shipped(n))).Select(n => Shipped(n + Suffix)).FirstOrDefault();
            return !Runner.IsWarmUp(label) && U.Key(lines, "EXTERNAL") is Runner.TurningStart or "world" && Report.TimedSeconds(U.Key(lines, "TIMED")) == SpinLength.Default
                ? Shipped(Deck + Suffix) : null;
        }
        // No input of its own: none named, or the Lab's own script of this test (a preset keeps a copy of it).
        static bool PlainInput(IEnumerable<string> lines, bool deck)
        {
            var named = lines.Skip(1).Where(l => QueueCheck.Key(l)?.EndsWith("INPUT_SCRIPT", StringComparison.Ordinal) == true).Select(QueueCheck.Value).Where(v => v != "").ToList();
            return named.All(f => deck ? Same(f, Path.Combine(Lab.AppDir, "world-spin.txt")) : File.Exists(f) && new[] { Runner.MenuInputScript(), Runner.MenuInputScript(4) }.Any(s => File.ReadAllText(f).ReplaceLineEndings() == s.ReplaceLineEndings()));
        }

        // LOCKED=1: locked also where it was given up (below), to see whether it works after all. Such a run is never shared.
        internal static bool Trying(IEnumerable<string> lines) => lines.Contains("LOCKED=1");
        // Whether a route is one of the locked ones: a build's own console doesn't know their words.
        internal static bool Is(string route) => Path.GetFileNameWithoutExtension(route).EndsWith(Suffix, StringComparison.OrdinalIgnoreCase);

        // Why the Lab's add-on can't lock a test in this build; null: it can. A script host or console of the build's own is no reason: the
        // add-on goes in front of it (RunnerSteps.StageRoute). Nor is a kind of build nobody has seen it work in, on Windows or Linux: a run
        // that counts has proven from its own log that everything was the same (Missed, Unproven), and a build it can't get into is given up.
        internal static string WhyNot(Engine engine, bool addOn)
        {
            if (!addOn) return "the Lab's camera add-on or its game profiles are missing";
            return engine?.Ps5 == true ? "the Lab's camera add-on does not know the PS5's game" : null;
        }

        // Asked for in the Lab's window, by a person who was told there when the older version runs (BenchmarkPreflight.cs).
        internal const string FromWindow = "FROM=window";
        // Why this test would run as the older version though nobody asked for that; null: it is the locked one, another test, or the older
        // one was asked for (LOCKED=0). Three runs once flew the game's own traffic for one missing line, and it was seen after the third
        // (27 Dec 2026): so only a person's own test from the window goes on then, any other is refused before the game is started.
        internal static string WhyOlder(string label, IReadOnlyList<string> lines, Engine engine, string exe)
        {
            if (Runner.IsWarmUp(label) || lines.Contains("LOCKED=0") || Trial.Is(lines.ToList())) return null;
            var route = (U.Key(lines, "ROUTE") ?? "").Trim(); var asked = route == "" ? null : RouteBench.Route(route); if (asked != null && !File.Exists(asked)) return null;
            if (FileOf(label, lines, asked) is string locked) return WhyNotHere(locked, lines, engine, exe, out _);
            if (asked == null || !new[] { Benchmark, Flight }.Any(n => Same(asked, Shipped(n)))) return null;
            return (lines.FirstOrDefault(l => l is "PRESS=0" or "GUARD=0") ?? lines.FirstOrDefault(l => l.StartsWith("ADDON=", StringComparison.Ordinal)) ?? "an input script of its own") + " is in the test";
        }
        // The same for the locked file that takes the test's place, as the runner asks. tried: it runs as a try (LOCKED=1).
        internal static string WhyNotHere(string locked, IReadOnlyList<string> lines, Engine engine, string exe, out bool tried)
        {
            bool addOn = File.Exists(locked) && (Os.Processes.FlightHost() ?? RouteBench.Host()) != null && RouteBench.HasProfiles();
            var not = WhyNot(engine, addOn) ?? (File.Exists(exe) ? GaveUp(exe) : null); tried = not != null && Trying(lines) && addOn && engine?.Ps5 != true;
            return tried ? null : not;
        }
        internal static string Refusal(string why) => $"the cars, people, wind and clouds would be the game's own, different in every run: {why}. LOCKED=1 tries the fixed ones here; LOCKED=0 asks for this older version, which is never ranked or averaged with the fixed one";
        // For the tools that put tests into the queue: said at once, not when its turn comes. Null: fine, or the build isn't there yet (the runner asks again).
        internal static string Refused(IReadOnlyList<string> lines)
        {
            string tree = U.Key(lines, "REPO") ?? "", exe = (U.Key(lines, "EXE") ?? "").Trim('"'); if (lines.Contains(FromWindow) || !Directory.Exists(tree) && !File.Exists(exe)) return null;
            return WhyOlder(lines[0], lines, Engine.OfTree(tree, exe: exe), exe != "" ? exe : Engine.FindExe(tree)) is string why ? Refusal(why) : null;
        }

        // A build where the add-on may not get in, and the locked test never got as far as the world, twice in a row: the older version
        // runs from then on, until the build's program or the Lab's add-on is another, or LOCKED=1 gets there. A line a try: the program.
        internal const int Tries = 2;
        static string Kept => Path.Combine(RouteBench.Own, "locked-tries.log");   // (4.0's list, locked-not-reached.log, also has starts that said nothing about the add-on: not read any more)
        internal static bool HostOfItsOwn(string exe, string workDir) => new[] { Path.GetDirectoryName(exe) ?? workDir, workDir }.Any(d => Path.Combine(d, "xinput1_4.dll") is var own && File.Exists(own) && !OurOwn(own) || Directory.Exists(Path.Combine(d, "script-host")));
        // A build that reads the xinput1_4.dll beside it before it loads it, and leaves out one it takes for a mod tool, the Lab's add-on too (Xiaohu
        // Native 4.3.0, 1 Jan 2027; no value of its switch changes that). There the add-on is loaded into the game, as beside a file of the build's own.
        internal static bool LooksIntoIt(string exe, Engine engine) => !string.IsNullOrEmpty(engine?.Env) && ExeWords.Names(exe, engine.Env + "XINPUT_BESIDE", true);
        // The Lab's own add-on, there for a run or left behind by one, is no host of the build's.
        static bool OurOwn(string file) { try { return RouteBench.Host() is string ours && new FileInfo(ours).Length == new FileInfo(file).Length && StagedFile.Hash(ours) == StagedFile.Hash(file); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; } }
        // Whether that is counted: in a build with a script host of its own, and in a kind of build nobody has seen it work in (no locked_tests=1
        // in its pack). In any other, two starts that failed are the build's or the PC's, and say nothing about the add-on.
        internal static bool MayFail(string system, string exe, string workDir, Engine engine) => HostOfItsOwn(exe, workDir)
            || engine?.LockedTests != true && (system != "Windows" || engine != null && !engine.VictoryKin && !engine.OwnProgram && engine != Engine.Victory);
        static string Program(string exe) { var f = new FileInfo(exe); var host = Os.Processes.FlightHost() ?? RouteBench.Host(); return $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}|{(host == null ? "" : StagedFile.Hash(host))}"; }
        internal static string GaveUp(string exe) { var me = Program(exe); var kept = U.Lines(Kept); return kept.Contains(Worked + me) || kept.Count(l => l == me) < Tries ? null : $"the Lab's camera add-on did not get into the world in this build in {Tries} tries (LOCKED=1 tries again)"; }
        // Why a route only the Lab's add-on can fly can't be flown in this build; null: it can. The add-on did not get into the world there, and the
        // build's own host may fly it wrong (RouteBench.ZoneWords): said, not measured.
        internal static string NoWay(string system, string exe, string workDir, string route, Engine engine, IList<string> lines) =>
            system == "Windows" && !Trial.Is(lines) && RouteBench.ZoneWords(route) && HostOfItsOwn(exe, workDir) && ((engine?.Flight ?? "") == "" || lines.Contains("FLIGHT=lab")) && GaveUp(exe) is string gaveUp
                ? $"this build's own script host can't be trusted to fly the parts of this test after each other, and the Lab's can't be used: {gaveUp}. Test it once more from Run a test: it then times the deck alone" : null;
        // Whether the Benchmark can run in this build here: the Lab has its route, and nothing is known against it.
        internal static bool CanBenchmark(string exe) => File.Exists(Shipped(Benchmark)) && (string.IsNullOrEmpty(exe) || NoWay(Os.Name, exe, Path.GetDirectoryName(exe), Shipped(Benchmark), Engine.OfExe(exe), new string[0]) == null);
        internal const string PlacesShown = "city, night, deck, road and coast";
        const string Worked = "worked|";
        // again: the runner's own second go at a start that failed (RETRY=1). Both are one try: one crash would give the build up otherwise.
        // A program the add-on got into the world in once is never given up: what fails there later is something else.
        // record: the run's crash record, if its game closed by itself. One with nothing of a crash in it (BugReport.Worth) was closed by the
        // person, who may do that as often as they like before the first good run: no try (a tester lost the whole benchmark that way, 29 Dec 2026).
        internal static void Flown(string exe, IEnumerable<string> log, bool again = false, string[] record = null)
        {
            bool there = log.Any(l => l.Contains("the world is shown") || l.Contains("screen faded in")); var me = Program(exe); var tries = U.Lines(Kept).Where(l => l != "").ToList();
            if (tries.Contains(Worked + me) || !there && (again && tries.Contains(me) || record is { Length: > 0 } && !BugReport.Worth(record))) return;
            string its = me.Split('|')[0] + "|"; tries.RemoveAll(l => (l.StartsWith(its) || l.StartsWith(Worked + its)) && (there || l != me));   // (nothing is kept of a program that is another now)
            tries.Add(there ? Worked + me : me);
            Directory.CreateDirectory(RouteBench.Own); U.Write(Kept, string.Join("\r\n", tries) + "\r\n");
        }

        // What made a flown locked test not the same as the others after all, from the add-on's log; null: nothing. Such a run is not
        // counted: its emptier streets make it no result of the older version either.
        internal static string Missed(IEnumerable<string> log)
        {
            foreach (var l in log)
            {
                if (System.Text.RegularExpressions.Regex.Match(l, @"starts ([\d.]+) s late") is { Success: true } late) return $"not the same as every other run: loading took too long, so it started {late.Groups[1].Value} s late";
                if (l.Contains("the area was NOT loaded")) return "not the same as every other run: the city around the start was not loaded in time";
                if (System.Text.RegularExpressions.Regex.Match(l, @": (\d+) of (\d+) cars are left out: this game's lists have no room") is { Success: true } gone) return $"not the same as every other run: this build had no room for {gone.Groups[1].Value} of its {gone.Groups[2].Value} cars";
                if (l.Contains(" begins again: ")) return "not the same as every other run: the picture went black, so it had to begin again";
                if (l.Contains("the fps of this run are not to be compared")) return "not the same as every other run: the cars or people could not be put in place in one go from some moment on";   // (the add-on's own words)
                if (Stiff(l) is string stiff) return "not the same as every other run: " + stiff;
            }
            return null;
        }

        // A locked test that is over, and whose log does not say that its cars and people were there and at work in each part. Nothing said is
        // not good: a run of which nobody knows has no place among the others. Every good run of the big test (six builds looked at, 26 Dec 2026)
        // says all of these in every part. Null: it does.
        static readonly string[] Proof = { @"making \d+ cars", @"drivers were made in their seat", @"at one activity 0: ", @"alive 0: ", @"second 0: " };
        internal static string Unproven(IEnumerable<string> log) => Unproven(log, name => Counts(Shipped(name)));
        internal static string Unproven(IEnumerable<string> log, Func<string, List<(int Cars, int People)>> counts)
        {
            var lines = log.Where(l => l.Contains("bench route: ")).ToList(); int parts = lines.Select(l => System.Text.RegularExpressions.Regex.Match(l, @"bench route: clock (\d+) start ")).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().Count();
            var route = lines.Select(l => System.Text.RegularExpressions.Regex.Match(l, @"bench route: (\S+) loaded, (\d+) zones?")).LastOrDefault(m => m.Success);
            if (route == null) return "not known to be the same as every other run: its log does not name its route";
            if (!new[] { Benchmark, Flight }.Any(r => r + Suffix == route.Groups[1].Value)) return null;   // (the deck by itself has none)
            if (parts != int.Parse(route.Groups[2].Value)) return $"not known to be the same as every other run: its log has the start of {parts} of its {route.Groups[2].Value} parts";
            foreach (var what in Proof)
                if (lines.Count(l => System.Text.RegularExpressions.Regex.IsMatch(l, "bench route: .*" + what)) is var n && n < parts) return $"not known to be the same as every other run: its log says in {n} of its {parts} parts that its cars and people were there and at work";
            return Fewer(lines, counts(route.Groups[1].Value));
        }
        // How many cars and people each part of a route file has, in its order.
        internal static List<(int Cars, int People)> Counts(string file)
        {
            var o = new List<(int Cars, int People)>(); if (!File.Exists(file)) return o;
            foreach (var l in File.ReadLines(file))
                if (l.StartsWith("zone ", StringComparison.Ordinal)) o.Add((0, 0)); else if (o.Count == 0) continue;
                else if (l.StartsWith("car ", StringComparison.Ordinal)) o[^1] = (o[^1].Cars + 1, o[^1].People); else if (l.StartsWith("person ", StringComparison.Ordinal)) o[^1] = (o[^1].Cars, o[^1].People + 1);
            return o;
        }
        // A part that began with fewer cars or people than its route file has is easier to draw than everybody else's: 200 of 640 cars were once missing
        // after a slow start. Every good run has all of them. The add-on itself never puts more than 560 people and drivers there (PEOPLE_AT_ONCE
        // in scene.rs), so the city by day has 411 of its 434 in every run. One in a hundred is let pass at the start, one in twenty until the end.
        internal const int PeopleAtOnce = 560;
        static string Fewer(List<string> lines, List<(int Cars, int People)> want)
        {
            const string not = "not the same as every other run: "; int part = 0, cars = 0, people = 0;
            foreach (var l in lines)
            {
                if (System.Text.RegularExpressions.Regex.Match(l, @"bench route: clock (\d+) start ") is { Success: true } c) { part = int.Parse(c.Groups[1].Value); continue; }
                if (System.Text.RegularExpressions.Regex.Match(l, @"bench route: (\d+) of (\d+) cars and people of our own to the end") is { Success: true } e && int.Parse(e.Groups[1].Value) < 0.95 * int.Parse(e.Groups[2].Value)) return not + $"only {e.Groups[1].Value} of its {e.Groups[2].Value} cars and people were there until the end of part {part}";
                if (part < 1 || part > want.Count) continue;
                if (System.Text.RegularExpressions.Regex.Match(l, @"bench route: second 0: .*?; ours (\d+) (\d+)") is { Success: true } s) { cars = int.Parse(s.Groups[1].Value); people = int.Parse(s.Groups[2].Value); if (cars < 0.99 * want[part - 1].Cars) return not + $"part {part} began with {cars} of its {want[part - 1].Cars} cars"; }
                if (InSeat.Match(l) is { Success: true } d && Math.Min(want[part - 1].People, PeopleAtOnce - int.Parse(d.Groups[2].Value)) is var all && people < 0.99 * all) return not + $"part {part} began with {people} of its {all} people";
            }
            return null;
        }
        // What was not held in a locked test that counts all the same: told with the run, so that nobody has to find it in the log.
        internal static IEnumerable<string> NotHeld(IEnumerable<string> log) => log.Select(l => System.Text.RegularExpressions.Regex.Match(l,
            @"bench route: (what the game does by chance is held, but not: .*|the traffic lights are the game's own: .*|far cars: not known in this game.*|not held at \d+: .*)$")).Where(m => m.Success).Select(m => System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, @"^not held at \d+", "the hour or the weather was not held")).Distinct();

        // People who are there but don't do what they were recorded doing, as the add-on counts them in a part's first second: people
        // in the A pose, drivers with their arms stretched out. In a build that left the add-on no room beside the
        // game, 0 of 296 people were put into their activity, and three such runs passed as good (PengVIn, 27 Dec 2026). A good run has all
        // of them, in every part; of those who walk 9 in 10, the others wait. Under a tenth, or only one or two, is let pass.
        static readonly System.Text.RegularExpressions.Regex AtActivity = new(@"at one activity \d+: (\d+) there, (\d+) made at it"), InSeat = new(@"; (\d+) of (\d+) drivers were made in their seat"),
            InCars = new(@"; (\d+) of (\d+) drivers in their cars"), OnFoot = new(@"on foot \d+: (\d+) are to walk, (\d+) do"), Wheels = new(@"wheels \d+: (\d+) of (\d+) driving cars turn them");
        static string Stiff(string line)
        {
            // (most lines are none of these, and the log is read each second)
            bool wrong(System.Text.RegularExpressions.Regex rx, int all, int good, double part, out int missing, out int of)
            {
                missing = of = 0; if (rx.Match(line) is not { Success: true } m || !int.TryParse(m.Groups[all].Value, out of) || !int.TryParse(m.Groups[good].Value, out var did)) return false;
                missing = of - did; return missing >= 3 && missing > part * of;
            }
            if (line.Contains("at one activity ")) return wrong(AtActivity, 1, 2, 0.1, out var n, out var of) ? $"{n} of its {of} people stood stiff instead of sitting, leaning or talking" : null;
            if (line.Contains("drivers were made in")) return wrong(InSeat, 2, 1, 0.1, out var n, out var of) ? $"{n} of its {of} drivers sat stiff, with their arms stretched out" : null;
            if (line.Contains(" drivers in their cars")) return wrong(InCars, 2, 1, 0.1, out var n, out var of) ? $"{n} of its {of} cars drove without a driver" : null;
            if (line.Contains(" are to walk, ")) return wrong(OnFoot, 1, 2, 0.5, out var n, out var of) ? $"{n} of its {of} walking people didn't walk" : null;
            // (only cars in the picture that went far enough to tell are counted, at times none; a few that don't turn are in good runs too)
            if (line.Contains("the wheels of our cars can't be turned")) return "the wheels of its cars can't be turned in this version of the game";
            if (line.Contains(" driving cars turn them")) return wrong(Wheels, 2, 1, 0.5, out var n, out var of) && of >= 10 ? $"the wheels of {n} of its {of} driving cars stood still" : null;
            return null;
        }

        // Whether a finished run was locked, from its report.
        internal static bool Was(object report) => Json.B(report, "locked");
    }

    // What a build's runs must share to be averaged and ranked together: how long a deck spin was timed (0: a camera flight, whose length
    // is its route's), whether everything in it was locked, whether it may have had motion blur (it was on, or nobody knows: TestBlur.cs),
    // and what the rules for this build changed in it (RulesHere.Told; "": nothing). Between two builds only the test counts: AnyRules.
    public readonly record struct SpinKind(int Seconds, bool Locked, bool MayBlur = false, string Rules = "")
    {
        // Which version of the test: 0 is today's, more is older. Results are listed and ranked by it first.
        public int Age => (Locked ? 0 : 2) + (MayBlur ? 1 : 0);
        public SpinKind AnyRules => this with { Rules = "" };
        // Told by this, never by what timed the frames: a locked flight is timed by PresentMon like a deck spin.
        public bool Flight => Seconds == 0;
        public override string ToString() => Seconds + (Locked ? " locked" : "") + (MayBlur ? " may blur" : "") + (string.IsNullOrEmpty(Rules) ? "" : " rules " + Rules);
    }
}
