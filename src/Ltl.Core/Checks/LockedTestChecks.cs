// Regression checks for the two locked tests (LockedTest.cs): which tests become locked, where that can't be done, and that a locked
// result and one of the older version are never one row. Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class LockedTestChecks
    {
        static void Same(object got, object want, string what) { if (!Equals(got, want)) throw new Exception($"{what}: {got ?? "nothing"}, not {want ?? "nothing"}"); }

        internal static void Run(Action<string, Action> step)
        {
            step("a locked test takes the place of the deck spin and the camera flight, and of no other test", () =>
            {
                // (a Lab run from its source has not unpacked its own files yet: stand-ins, gone afterwards)
                var made = new List<string>();
                void Need(string file, string text) { if (File.Exists(file)) return; Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, text); made.Add(file); }
                foreach (var name in new[] { LockedTest.Benchmark, LockedTest.Benchmark + LockedTest.Suffix, LockedTest.Flight, LockedTest.Flight + LockedTest.Suffix, LockedTest.Deck + LockedTest.Suffix }) Need(Path.Combine(RouteBench.Shipped, name + ".txt"), "route " + name);
                Need(Path.Combine(Lab.AppDir, "world-spin.txt"), "# turns");
                try
                {
                    string of(string asked, string label, params string[] lines) => Path.GetFileNameWithoutExtension(LockedTest.FileOf(label, new[] { label, "REPO=x" }.Concat(lines).ToList(), asked));
                    string start = "EXTERNAL=" + Runner.TurningStart, flight = RouteBench.Route(LockedTest.Flight);
                    Same(of(null, "x-r1", start, "TIMED=44"), "deck-spin-locked", "the deck spin");
                    Same(of(null, "x-r1", start, "TIMED=44", "INPUT_SCRIPT=" + Path.Combine(Lab.AppDir, "world-spin.txt")), "deck-spin-locked", "a preset's copy of the Lab's own script");
                    foreach (var other in new[] { "TIMED=20", "TIMED=60", "PRESS=0", "GUARD=0", "LOCKED=0", "INPUT_SCRIPT=" + Lab.CfgFile, "LARP_INPUT_SCRIPT=" + Lab.CfgFile })
                        Same(of(null, "x-r1", new[] { start, other }.Concat(other.StartsWith("TIMED") ? new string[0] : new[] { "TIMED=44" }).ToArray()), null, "a deck spin with " + other);
                    Same(of(null, "x-r1", "EXTERNAL=deck", "TIMED=44"), null, "a camera that stands still"); Same(of(null, "x-warm", start, "TIMED=44"), null, "a warm-up of the deck");
                    Same(of(flight, "x-r1"), "virage-downtown-60s-locked", "the camera flight"); Same(of(flight, "x-warm"), "virage-downtown-60s-locked", "a warm-up of the flight");
                    Same(of(RouteBench.Route(LockedTest.Benchmark), "x-r1"), "benchmark-locked", "the benchmark"); Same(of(RouteBench.Route(LockedTest.Benchmark), "x-warm"), "benchmark-locked", "a warm-up of the benchmark"); Same(RouteBench.BoardTest("benchmark") + RouteBench.BoardTest("") + RouteBench.BoardTest("four-places"), "benchmarkdeck-spincamera-flight", "the board's names");
                    Same(of(flight, "x-r1", "TRIAL=1"), null, "a trial"); Same(of(RouteBench.Route(LockedTest.Flight + LockedTest.Suffix), "x-r1"), null, "another route");
                    var shown = RouteBench.Routes(); if (!shown.Contains(LockedTest.Flight) || shown.Any(n => n.EndsWith(LockedTest.Suffix))) throw new Exception("flights to pick: " + string.Join(", ", shown));
                }
                finally { foreach (var f in made) File.Delete(f); }
            });
            step("where the add-on can't be put in, the older version of the test runs, and why is said", () =>
            {
                var dir = Path.Combine(Lab.Results, "selftest-locked"); Directory.CreateDirectory(dir);
                try
                {
                    Same(LockedTest.WhyNot("Windows", null, true), null, "a plain build"); Same(LockedTest.WhyNot("Windows", Engine.Victory, true), null, "a VIctory build");
                    if (LockedTest.WhyNot("Linux", null, true) == null || LockedTest.WhyNot("Windows", null, false) == null) throw new Exception("locked with no add-on for it");
                    var plain = Packs.Parse("name=mypack\nexe=mypack.exe\nenv=MYPACK_\nflight=MYPACK_DIR\n"); var seen = Packs.Parse("name=mypack\nexe=mypack.exe\nenv=MYPACK_\nflight=MYPACK_DIR\nlocked_tests=1\n");
                    if (LockedTest.WhyNot("Linux", plain, true) == null || LockedTest.WhyNot("Linux", seen, false) == null) throw new Exception("locked on Linux where nobody saw it work, or with no add-on");
                    Same(LockedTest.WhyNot("Linux", seen, true), null, "a build on Linux it was seen to work in");
                    if (!LockedTest.Is(Path.Combine(dir, "deck-spin-locked.txt")) || LockedTest.Is(Path.Combine(dir, "virage-downtown-60s.txt"))) throw new Exception("a locked route is left to the build's own console, or another is not");
                    if (LockedTest.WhyNot("Windows", Packs.Parse("name=mypack\nexe=mypack.exe\nenv=MYPACK_\nrun=--x\n"), true) == null) throw new Exception("locked in a kind of build the add-on does not know");
                    Same(LockedTest.WhyNot("Windows", seen, true), null, "a kind of build it was seen to work in");
                    string ours = Path.Combine(dir, "ours.txt"), games = Path.Combine(dir, "games.txt"); File.WriteAllText(ours, "route ours\ntraffic fixed\n"); File.WriteAllText(games, "route games\n");
                    string flown(string system, string file, Engine engine, params string[] lines) => RouteBench.NotYet(system, file, engine, new[] { "x-r1" }.Concat(lines).ToList());
                    Same(flown("Windows", ours, plain), null, "a flight with cars of its own on Windows"); Same(flown("Linux", games, plain), null, "a flight with the game's cars on Linux"); Same(flown("Linux", ours, seen), null, "one with cars of its own in a build on Linux they were seen to work in");
                    Same(flown("Linux", ours, plain, "LOCKED=1"), null, "a try of it"); Same(flown("Linux", ours, plain, "TRIAL=1"), null, "a trial of it");
                    foreach (var engine in new[] { plain, null }) if (flown("Linux", ours, engine)?.Contains("LOCKED=1 tries it") != true) throw new Exception("a flight with cars of its own is flown on Linux where nobody saw them work");
                    // (a script host of the build's own: locked, until it never got into the world twice; then again once it did, or the program is another)
                    var exe = Path.Combine(dir, "game.exe"); File.WriteAllText(exe, "1"); string[] world = { "bench route: the world is shown" }, nothing = { "bench route: route loaded" };
                    Same(LockedTest.HostOfItsOwn(exe, dir), false, "a build with no host"); File.WriteAllText(Path.Combine(dir, "xinput1_4.dll"), ""); Same(LockedTest.HostOfItsOwn(exe, dir), true, "a build's own loader");
                    LockedTest.Flown(exe, nothing); Same(LockedTest.GaveUp(exe), null, "after one try"); LockedTest.Flown(exe, nothing); if (LockedTest.GaveUp(exe) == null) throw new Exception("tried for ever");
                    // (then the benchmark, whose deck has a field of view of its own, is not left to that host; a flight of one view still is)
                    string both = Path.Combine(dir, "both.txt"), one = Path.Combine(dir, "one.txt"); File.WriteAllText(both, "route both\nfov 50\nzone a 67\np 0 1 2 3 0 0\nzone deck 44\nfov 32.79\np 0 1 2 3 0 0\n"); File.WriteAllText(one, "route one\nfov 50\nzone a 67\np 0 1 2 3 0 0\n");
                    Same(RouteBench.ZoneWords(both), true, "a zone with a view of its own"); Same(RouteBench.ZoneWords(one), false, "one view for the whole route");
                    string way(string system, string route, Engine engine, params string[] lines) => LockedTest.NoWay(system, exe, dir, route, engine, new[] { "x-r1" }.Concat(lines).ToList());
                    if (way("Windows", both, null)?.Contains("times the deck alone") != true || way("Windows", both, seen, "FLIGHT=lab") == null) throw new Exception("the benchmark is left to a host that may know one view for the whole route");
                    Same(way("Windows", one, null), null, "a flight alone"); Same(way("Windows", both, seen), null, "a build with a Lua console"); Same(way("Linux", both, null), null, "Linux, where only the Lab's own flights fly");
                    LockedTest.Flown(exe, world); Same(way("Windows", both, null), null, "the add-on gets into the world"); Same(LockedTest.GaveUp(exe), null, "after it worked"); LockedTest.Flown(exe, nothing); LockedTest.Flown(exe, nothing); File.WriteAllText(exe, "22"); Same(LockedTest.GaveUp(exe), null, "a newer program");
                    File.WriteAllText(exe, "22"); LockedTest.Flown(exe, world);
                }
                finally { Directory.Delete(dir, true); }
            });
            step("a test that would fly the game's own traffic, unasked, is refused; a person is told in the window", () =>
            {
                string tree = Path.Combine(Lab.Results, "selftest-older"), exe = Path.Combine(tree, "game"); Directory.CreateDirectory(tree); File.WriteAllText(exe, "1");
                // (stand-ins where this Lab was built without its flights)
                var made = new[] { LockedTest.Benchmark, LockedTest.Benchmark + LockedTest.Suffix, LockedTest.Flight, LockedTest.Flight + LockedTest.Suffix, LockedTest.Deck + LockedTest.Suffix }.Select(n => Path.Combine(RouteBench.Shipped, n + ".txt")).Where(f => !File.Exists(f)).ToList();
                foreach (var f in made) { Directory.CreateDirectory(RouteBench.Shipped); File.WriteAllText(f, "route " + Path.GetFileNameWithoutExtension(f)); }
                try
                {
                    var plain = Packs.Parse("name=mypack\nexe=game\nenv=MYPACK_\n"); var seen = Packs.Parse("name=mypack\nexe=game\nenv=MYPACK_\nlocked_tests=1\n"); string bench = "ROUTE=" + LockedTest.Benchmark;
                    string why(string label, Engine engine, params string[] lines) => LockedTest.WhyOlder(label, new[] { label, "REPO=" + tree }.Concat(lines).ToList(), engine, exe);
                    bool addOn = (Os.Processes.FlightHost() ?? RouteBench.Host()) != null && RouteBench.HasProfiles();
                    // (PengVIn, 27 Dec 2026: its pack had no locked_tests=1)
                    if (why("x-r1", plain, bench) == null || why("x-r1", plain, "ROUTE=" + LockedTest.Flight) == null) throw new Exception("three such runs would be flown for nothing again");
                    if (addOn) { Same(why("x-r1", seen, bench), null, "a build it works in"); Same(why("x-r1", plain, bench, "LOCKED=1"), null, "a try"); }
                    foreach (var line in new[] { "PRESS=0", "GUARD=0" }) Same(why("x-r1", seen, bench, line), line + " is in the test", "a line that takes the fixed cars away");
                    foreach (var line in new[] { "LOCKED=0", "TRIAL=1" }) Same(why("x-r1", plain, bench, line), null, "asked for with " + line);
                    Same(why("x-warm", plain, bench), null, "a warm-up"); Same(why("x-r1", plain, "ROUTE=nowhere"), null, "no such flight"); Same(why("x-r1", plain, "EXTERNAL=deck", "TIMED=44"), null, "another test");
                    // (as they are queued: any test but a person's own from the window is an error, theirs a question)
                    var kept = Engine.OfTree(tree, exe: exe); if (LockedTest.WhyOlder("x-r1", new[] { "x-r1", bench }, kept, exe) == null) return;   // (Windows, where any program may be one of the known builds)
                    var hand = Runner.CheckBenchmark(new[] { "x-r1", "REPO=" + tree, "EXE=" + exe, bench }); var window = Runner.CheckBenchmark(new[] { "x-r1", "REPO=" + tree, "EXE=" + exe, bench, LockedTest.FromWindow }); var asked = Runner.CheckBenchmark(new[] { "x-r1", "REPO=" + tree, "EXE=" + exe, bench, "LOCKED=0" });
                    if (!hand.Errors.Any(e => e.Contains("LOCKED=0 asks for this older version"))) throw new Exception("a test file's: " + hand.Message);
                    if (window.Older == null || !window.Warnings.Contains(window.Older) || window.Errors.Any(e => e.Contains("LOCKED=0"))) throw new Exception("a person's: " + window.Message);
                    if (asked.Older != null || asked.Errors.Any(e => e.Contains("LOCKED=0"))) throw new Exception("asked for: " + asked.Message);
                }
                finally { Directory.Delete(tree, true); foreach (var f in made) File.Delete(f); }
            });
            step("a locked test that started late, had to begin again or flew without its city loaded is told from a clean one", () =>
            {
                Same(LockedTest.Missed(new[] { "bench route: the area was loaded after 3.1 s", "bench route: zone 1 deck: loading (74 s), then 44 s" }), null, "a clean run");
                foreach (var (line, says) in new[] { ("bench route: the flight starts 4.2 s late: loading or making the cars took too long", "4.2 s late"), ("bench route: the area was NOT loaded after 62.0 s", "not loaded in time"), ("bench route: the area was NOT loaded: the game did not take the order", "not loaded in time"), ("bench route: zone 1 deck begins again: the picture was black at 3.0 s", "begin again") })
                    if (LockedTest.Missed(new[] { line })?.Contains(says) != true) throw new Exception(line);
                // (people and drivers who are there but don't move as recorded: PengVIn's first runs, 27 Dec 2026; then the worst numbers of the big test's good runs)
                string people(int there, int made) => $"bench route: at one activity 0: {there} there, {made} made at it, not at it: none"; string drivers(int all, int made) => $"bench route: driving without a driver: none; {made} of {all} drivers were made in their seat, {all - made} were put in later";
                string cars(int all, int sit) => $"bench route: alive 0: 10 near the camera, 0 are to be about something, 0 were told, 0 are; 0 times put back on their way; {sit} of {all} drivers in their cars"; string walk(int all, int do_) => $"bench route: on foot 0: {all} are to walk, {do_} do"; string wheels(int turn, int of) => $"bench route: wheels 0: {turn} of {of} driving cars turn them{(turn < of ? "; not: car 79" : "")}";
                foreach (var (line, says) in new[] { (people(296, 0), "296 of its 296 people stood stiff"), (people(296, 250), "46 of its 296 people"), (drivers(149, 0), "149 of its 149 drivers sat stiff"), ("bench route: at one activity 0: 296 there, 0 made at it, not at it: 731 not made at it 0, 732 not made at it 0", "296 of its 296 people stood stiff"), (cars(77, 0), "77 of its 77 cars drove without a driver"), (walk(45, 2), "43 of its 45 walking people"), (wheels(0, 27), "the wheels of 27 of its 27 driving cars"), ("bench route: the wheels of our cars can't be turned: this game's way to them is not known", "can't be turned") })
                    if (LockedTest.Missed(new[] { line })?.Contains(says) != true) throw new Exception(line);
                foreach (var line in new[] { people(296, 296), people(26, 24), people(296, 280), people(344, 332), people(0, 0), drivers(149, 149), drivers(149, 148), drivers(18, 16), cars(18, 18), walk(45, 41), walk(27, 26), walk(3, 1), wheels(30, 34), wheels(3, 4), wheels(0, 4), wheels(0, 0), "bench route: the wheels of our cars turn (version 1)", "bench route: driving with the engine off: car 2, car 3" }) Same(LockedTest.Missed(new[] { line }), null, line);
            });
            step("a locked test whose log does not show its cars and people at work in every part does not count", () =>
            {
                string[] part(int n) => new[] { "bench route: the game's own traffic is off; making 1051 cars", $"bench route: clock {n} start 1648654087738", "bench route: second 0: at 0.008; ours 160 100", "bench route: driving without a driver: none; 149 of 149 drivers were made in their seat, 0 were put in later", "bench route: alive 0: 10 near the camera; 149 of 149 drivers in their cars", "bench route: at one activity 0: 296 there, 296 made at it, not at it: none" };
                var good = Enumerable.Range(1, 5).SelectMany(part).Prepend("bench route: benchmark-locked loaded, 5 zones, about 723 s once in the world").ToList(); Same(LockedTest.Unproven(new[] { "bench route: deck-spin-locked loaded, 1 zones, about 160 s once in the world", "bench route: clock 1 start 12" }), null, "the deck has no cars");
                if (LockedTest.Unproven(good.Take(13)) == null) throw new Exception("two parts of five"); Same(LockedTest.Unproven(good, _ => new List<(int, int)>()), null, "a good one");
                foreach (var gone in new[] { "at one activity", "making", "second 0", "alive", "drivers were made" }) { var less = good.ToList(); less.RemoveAt(less.FindLastIndex(l => l.Contains(gone))); if (LockedTest.Unproven(less, _ => new List<(int, int)>())?.Contains("4 of its 5 parts") != true) throw new Exception("not missed: " + gone); }
                if (LockedTest.Unproven(new string[0]) == null || LockedTest.Missed(new[] { "bench route: cars are put in place in two steps from now on: in one go it failed; the fps of this run are not to be compared" }) == null) throw new Exception("nothing said, or said by itself");
                Same(string.Join("|", LockedTest.NotHeld(new[] { "bench route: what the game does by chance is held", "bench route: what the game does by chance is held, but not: the gusts", "bench route: not held at 12: no hour", "bench route: not held at 13: no hour" })), "what the game does by chance is held, but not: the gusts|the hour or the weather was not held: no hour", "not held");
            });
            step("a locked test with fewer cars or people than its route file has does not count", () =>
            {
                var file = Path.Combine(Path.GetTempPath(), "ltl-route-" + Guid.NewGuid().ToString("N") + ".txt");
                try
                {
                    File.WriteAllLines(file, new[] { "route x", "zone downtown 67", "car 1 2 3 0", "k 1", "person 1 2", "zone deck 44", "car 1 2 3 0", "car 4 5 6 0", "nobody 1", "person 1 2" });
                    Same(string.Join(" ", LockedTest.Counts(file).Select(c => c.Cars + "/" + c.People)), "1/1 2/1", "the file's own numbers"); Same(LockedTest.Counts(file + ".none").Count, 0, "no file");
                }
                finally { File.Delete(file); }
                string said(int cars, int people, int drivers, int left = 1051) => LockedTest.Unproven(new[] { "bench route: benchmark-locked loaded, 1 zones, about 723 s once in the world", "bench route: the game's own traffic is off; making 1051 cars", "bench route: clock 1 start 1648654087738", $"bench route: second 0: at 0.005; clock 150000; cam -730.30 0.00; ours {cars} {people}; game 0 0; time 10:00",
                    $"bench route: driving without a driver: none; {drivers} of {drivers} drivers were made in their seat, 0 were put in later", "bench route: alive 0: 10 near the camera", "bench route: at one activity 0: 296 there, 296 made at it, not at it: none", $"bench route: {left} of 1051 cars and people of our own to the end; a look took 2.055 ms" }, _ => new List<(int, int)> { (640, 434) });
                Same(said(640, 411, 149), null, "a good run: 23 people never have room"); Same(said(637, 408, 149, 1040), null, "one in a hundred"); Same(said(440, 411, 149)?.Contains("440 of its 640 cars"), true, "200 cars missing");
                Same(said(640, 300, 149)?.Contains("300 of its 411 people"), true, "people missing"); Same(said(640, 411, 100)?.Contains("411 of its 434 people"), true, "room for all, and not all there"); Same(said(640, 411, 149, 900)?.Contains("until the end"), true, "gone on the way");
            });
            step("every test has motion blur off, unless it names a value itself, also in a build with a switch of its own", () =>
            {
                string options(params string[] lines) => TestBlur.Options(new[] { "x-r1" }.Concat(lines).ToList());
                Same(options("TIMED=44"), "motion_blur = off", "a usual test"); Same(options("INI=hdr = off"), "motion_blur = off; hdr = off", "beside its own options");
                Same(options("INI=hdr = off; motion_blur = on"), "hdr = off; motion_blur = on", "a test's own INI="); Same(options("NEW_MOTION_BLUR=1"), "", "a test's own switch");
                // (launcher, test, whether the program knows the name) -> the switches the game is given, and what the settings check is told
                string env(Engine eng, string launcher, string test, bool knows)
                {
                    var e = new TestEnv(eng, launcher.Split(' '), test.Split(' ')); e.ForBuild("save", new string[0], new KeyValuePair<string, string>[0], null); e.NoBlur(n => knows && n.EndsWith("_MOTION_BLUR"));
                    return string.Join(" ", e.Env.Where(kv => TestBlur.Is(kv.Key)).Select(kv => kv.Key + "=" + kv.Value)) + " | " + string.Join(" ", e.PackLines.Where(l => TestBlur.Is(l.Split('=')[0])));
                }
                Same(env(Engine.Victory, "", "TIMED=44", false), " | MOTION_BLUR=off", "a build with no switch"); Same(env(Engine.Victory, "", "TIMED=44", true), "VICTORY_MOTION_BLUR=0 | VICTORY_MOTION_BLUR=0", "a build with one");
                Same(env(Engine.Victory, "VICTORY_MOTION_BLUR=1", "TIMED=44", true), "VICTORY_MOTION_BLUR=0 | VICTORY_MOTION_BLUR=0", "a launcher that turns it on"); Same(env(Engine.Victory, "VICTORY_MOTION_BLUR=1", "VICTORY_MOTION_BLUR=1", true), "VICTORY_MOTION_BLUR=1 | ", "a test that wants it");
                Same(env(Engine.Victory, "", "INI=motion_blur=on", true), " | ", "a test that wants it by INI=");
                var pack = Packs.Parse("name=mypack\nexe=mypack.exe\nenv=MYPACK_\nrun=--x\nset=MYPACK_GX_MOTION_BLUR=off\n"); Same(env(pack, "", "TIMED=44", false), "MYPACK_GX_MOTION_BLUR=off | MYPACK_GX_MOTION_BLUR=off", "a pack that has it off under a name of its own");
            });
            step("motion blur as the game says it: its memory first, then its log; a build that says nothing keeps its run", () =>
            {
                var none = new Dictionary<string, string>(); var log = new[] { "settings       the title's first settings apply: ours put in: resolution 2560x1440 (the title's 3840x2160), motion_blur off (the title's on)" };
                Same(TestBlur.Seen(new Dictionary<string, string> { ["motion blur"] = "on" }, log), "on", "memory over the log"); Same(TestBlur.Seen(none, log), "off", "the log"); Same(TestBlur.Seen(none, new[] { "started" }), null, "nothing said");
                Same(TestBlur.StayedOn(new[] { "TIMED=44" }, "on") != null, true, "a blur that stayed on"); Same(TestBlur.StayedOn(new[] { "INI=motion_blur=on" }, "on"), null, "one asked for"); Same(TestBlur.StayedOn(new[] { "TIMED=44" }, null), null, "one nobody knows of");
                // (its settings check says nothing of what the Lab set by itself and no log shows, and tells it when one shows it on)
                bool? check(string says) => SettingsCheck.Run(SettingsCheck.AsGiven(new[] { "NEW_UPSCALER=dlss" }, null, new[] { TestBlur.Line }), new[] { "dlss: upscaler: made render=1485x835 output=2560x1440", says }).Ok;
                Same(check("started"), true, "a log without it"); Same(check("settings       settings.ini: 1 of 146 options set: motion_blur=on"), false, "a log that has it on");
            });
            step("results without motion blur are kept apart from older ones that had it or don't say", () =>
            {
                Dictionary<string, object> run(params (string, object)[] kv) => kv.ToDictionary(x => x.Item1, x => x.Item2); var extra = new List<object> { "NEW_MOTION_BLUR=0" };
                Same(TestBlur.Of(run(("motion_blur", "off"))), "off", "a run of today"); Same(TestBlur.Of(run(("locked", true))), null, "an older run"); Same(TestBlur.Of(run(("extra_settings", extra))), "off", "an older run that asked for it");
                Same(string.Join(" ", new[] { new SpinKind(44, false, true), new SpinKind(44, true, true), new SpinKind(44, false), new SpinKind(44, true) }.OrderBy(s => s.Age)), "44 locked 44 locked may blur 44 44 may blur", "the order");
                string key(string blur) => new Measurement { Trigger = "route", Seconds = 44, RouteHash = "A", ScriptHash = "", Blur = blur }.Key; if (new[] { key(null), key("on"), key("off") }.Distinct().Count() != 3 || !Measurement.Sound(key("off"))) throw new Exception("compared: " + key(null) + " and " + key("off"));
                Dictionary<string, object> row(double fps, string timing) => new Dictionary<string, object> { ["pc"] = "a", ["test"] = "deck-spin", ["build_name"] = "NATIV64", ["build_version"] = "0.9.1", ["fps_median"] = fps, ["runs"] = 1.0, ["timing"] = timing };
                Same(string.Join("|", Community.Group(new object[] { row(60, null), row(50, "blur-off"), row(40, "locked") }).Select(r => r.Fps + Community.Kind(r.Key))), "40|50 · older version, no motion blur|60 · older version", "the board");
                var mine = run(("locked", true), ("motion_blur", "off")); if (!Community.Alike(mine, run(("timing", "locked"))) || Community.Alike(mine, run(("timing", "blur-off"))) || !Community.Alike(run(("motion_blur", "off")), run(("timing", "blur-off")))) throw new Exception("one's own result beside another version of the test");
            });
            step("a locked flight, timed as a deck spin is, still stands with the flights", () =>
            {
                SavedResult of(string route, string method) => SavedResult.FromReport(new Dictionary<string, object> { ["label"] = "selftest-flown", ["route"] = route, ["method"] = method, ["locked"] = true, ["measurement"] = new Dictionary<string, object> { ["requested_seconds"] = route == "" ? 44.0 : (object)null } });
                if (!of(LockedTest.Flight, "PresentMon").Flown || !of(LockedTest.Flight, "RouteBench").Flown || of("", "PresentMon").Flown) throw new Exception("a flight is ranked as a deck spin, or a deck spin as a flight");
            });
            step("a locked result is another measurement than the same test unlocked, and stands in another row", () =>
            {
                Measurement of(bool locked) => new Measurement { Trigger = "route", Seconds = 44, RouteHash = "A", ScriptHash = "", Press = true, Locked = locked };
                if (of(true).Key == of(false).Key || !Measurement.Sound(of(true).Key) || !Measurement.Sound(of(false).Key) || Measurement.Sound("v1/route/67/A//1")) throw new Exception(of(true).Key + " and " + of(false).Key);
                var runs = new[] { new SpinKind(44, false), new SpinKind(44, true), new SpinKind(44, true) }; Same(SpinLength.LikeNewest(runs, r => r).Count, 2, "a build's number");
                Dictionary<string, object> row(double fps, string timing) => new Dictionary<string, object> { ["pc"] = "a", ["test"] = "deck-spin", ["build_name"] = "VODKA", ["build_version"] = "0.9.1", ["fps_median"] = fps, ["runs"] = 1.0, ["timing"] = timing };
                var board = Community.Group(new object[] { row(60, null), row(40, "locked") });
                Same(string.Join("|", board.Select(r => r.Fps + Community.Kind(r.Key))), "40|60 · older version", "the board");
            });
        }
    }
}
