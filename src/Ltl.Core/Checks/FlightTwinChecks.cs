// The camera flight exists twice: tools/ltl-route-bench/src/bench.rs, and as Lua in ScriptFlight.cs for a build with a Lua console.
// Both are flown here on the same routes in the same stand-in game (tests/flight: game.lua, and twin.rs round bench.rs itself), whose clock
// needs no real time, and every picture is compared: where the camera is, its field of view, what the world is loaded round, the hour
// and the weather; and the zones, the numbers, the frames that are cut out, and which routes are refused.
// It needs the source tree, lua (5.4) and rustc, so it is for the GitHub build and whoever changes a flight; anywhere else it says that it
// was left out and counts as nothing. LTL_FLIGHT_CHECK=1 (the GitHub build sets it): being left out is a failure.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class FlightTwinChecks
    {
        const string Step = "camera flight: the Lua flight and bench.rs fly alike in the same game";
        // What is known to differ, by the case's name (Shows: the difference that is meant): said, not failed. Anything else fails.
        static readonly Dictionary<string, (string Shows, string Why)> Known = new Dictionary<string, (string, string)>
        {
            // meant so: the Lua flight needs its own camera's picture for the whole hold, and has no words for what a Lua console cannot do
            ["the camera flight, black as it is held"] = ("is timed from", "after a black picture the Lua flight holds the whole settle time again, bench.rs 2 s"),
            ["black in the wait before the first zone"] = ("is timed from", "bench.rs waits the whole start time again, the Lua flight goes on and holds the first zone until the picture is there"),
            ["a camera lost when the world's first shot comes"] = ("the Lua flight flies (), bench.rs fails in the flight", "the Lua flight makes a new camera, bench.rs flies on with the lost one and fails the flight"),
            ["a spin"] = ("the Lua flight refused", "ScriptFlight.cs has no spin"), ["the time and the weather held"] = ("the Lua flight refused", "ScriptFlight.cs has no still (a route with it goes to the Lab's own library)"),
            // to be put right in ScriptFlight.cs, which takes these: the flight is then wrong, or breaks off in the game, minutes later
            ["faster than 150 m/s in all, slower along each axis"] = ("its speed x is 0.0000 in Lua and 110", "a jump between zones is told by the whole speed in Lua, by each axis in bench.rs"),
            ["a wait, a hold and a view past their limits"] = ("field of view is 5.000 in Lua and 10.000", "bench.rs keeps start, settle, hold and fov within limits, Lua takes any"),
            ["no zone"] = ("fails in the game", "found in the game, not before it"), ["one point"] = ("fails in the game", "found in the game, not before it"), ["points out of order"] = ("the Lua flight flies", "Lua flies them"),
            ["a zone of 0 s"] = ("bench.rs refused", "bench.rs takes 1 to 3600 s, Lua any"), ["a zone of 4000 s"] = ("the Lua flight flies", "bench.rs takes 1 to 3600 s, Lua any"),
            ["a point before any zone"] = ("fails in the game", "found in the game, not before it"), ["a hold before any zone"] = ("fails in the game", "found in the game, not before it"), ["a number too big"] = ("fails in the game", "NaN and infinity are written into the script"),
            ["hour 25"] = ("hour is 25 in Lua and 23", "bench.rs makes it 23, Lua gives it to the game"), ["hour 10.5"] = ("the Lua flight refused", "bench.rs makes it 10, ScriptFlight.cs refuses it"),
        };

        sealed class Flight { public bool Refused, Flown; public string Why = ""; public List<string> Said = new List<string>(); public List<string[]> Pictures = new List<string[]>(); }

        // The files a stand-in is made from, and what makes it, as one name.
        static string Mark(string folder, string compiler)
        {
            using var all = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256); all.AppendData(System.Text.Encoding.UTF8.GetBytes(compiler));
            foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)) { var b = File.ReadAllBytes(f); all.AppendData(System.Text.Encoding.UTF8.GetBytes($"\n{Path.GetRelativePath(folder, f)} {b.Length}\n")); all.AppendData(b); }
            return Convert.ToHexString(all.GetHashAndReset()).Substring(0, 24);
        }

        internal static void Run(Action<string, Action> step, List<string> log)
        {
            var at = Folder(); string lua = null, rust = null, no = null;
            if (!OperatingSystem.IsLinux()) no = "it runs on Linux";
            else if (at == null) no = "the source tree is not here (run it from there)";
            else if ((lua = OnPath("lua5.4") ?? OnPath("lua")) == null) no = "no lua on this PC (the package lua5.4)";
            else if (!Ask(lua, "-v").Contains("Lua 5.4")) no = lua + " is not Lua 5.4";
            else if ((rust = OnPath("rustc")) == null) no = "no rustc on this PC";
            if (no != null)
            {
                if (Environment.GetEnvironmentVariable("LTL_FLIGHT_CHECK") == "1") step(Step, () => throw new Exception("left out: " + no));
                else log?.Add($"left out, not checked: {Step}: {no}");
                return;
            }
            var dir = Path.Combine(Lab.Data, "flight-twins"); Directory.CreateDirectory(dir);
            var twin = Path.Combine(dir, "twin");
            void Build()
            {
                // (twin.rs beside a copy of the flight's source: so bench.rs and scene.rs find the files they are split into)
                string source = Path.Combine(at, "tools", "ltl-route-bench", "src"), here = Path.Combine(dir, "src"); if (Directory.Exists(here)) Directory.Delete(here, true);
                foreach (var f in Directory.GetFiles(source, "*.rs", SearchOption.AllDirectories)) { var to = Path.Combine(here, Path.GetRelativePath(source, f)); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(f, to); }
                var main = Path.Combine(here, "twin.rs"); File.Copy(Path.Combine(at, "tests", "flight", "twin.rs"), main);
                // (making it takes most of this check's time: the one made last, from the very same files by the same rustc, is used again. It lies in the build folder git ignores)
                string kept = Path.Combine(at, "tools", "ltl-route-bench", "target", "flight-twin"), own = Path.Combine(kept, Mark(here, Ask(rust, "-vV")));
                if (File.Exists(own)) { File.Copy(own, twin, true); return; }
                var said = Ask(rust, "--edition", "2024", "-C", "opt-level=1", "-C", "relro-level=partial", "-C", "link-arg=-Wl,--unresolved-symbols=ignore-all", "-o", twin, main);
                if (!File.Exists(twin)) throw new Exception(said);
                try { if (Directory.Exists(kept)) Directory.Delete(kept, true); Directory.CreateDirectory(kept); File.Copy(twin, own + ".part"); File.Move(own + ".part", own); } catch (Exception skipped) when (skipped is IOException || skipped is UnauthorizedAccessException) { Diagnostics.Skipped(skipped); }
            }
            step("camera flight: the stand-in game round bench.rs is built", Build);
            step(Step, () =>
            {
                if (!File.Exists(twin)) Build();   // (asked for by itself)
                var bad = new List<string>(); int n = 0;
                foreach (var (name, route, happens) in Cases(at))
                {
                    var how = Compare(Fly(Path.Combine(dir, "lua" + ++n), route, happens, lua, Path.Combine(at, "tests", "flight", "game.lua")), Fly(Path.Combine(dir, "rust" + n), route, happens, twin, null));
                    if (how == null) { if (Known.ContainsKey(name)) log?.Add($"      {name}: the two flights are alike now (take it off the list in FlightTwinChecks.cs)"); }
                    else if (Known.TryGetValue(name, out var known) && how.Contains(known.Shows)) log?.Add($"      known to differ: {name}: {known.Why}");
                    else bad.Add($"{name}: {how}");
                }
                if (bad.Count > 0) throw new Exception("\n" + string.Join("\n", bad));
                log?.Insert(0, $"      {n} routes flown by both");
            });
        }

        // ---------- the routes, and what happens in the game ----------
        const string Usual = "frame 0.02\nplayer 1\nshown 5\n", Zone = "zone a 3\np 0 1 2 3 0 170\np 3 31 2 9 -10 -170\n";
        static IEnumerable<(string, string, string)> Cases(string at)
        {
            var real = File.ReadAllText(Path.Combine(at, "tools", "ltl-route-bench", "routes", "virage-downtown-60s.txt"));
            yield return ("the camera flight", real, Usual);
            yield return ("the camera flight at 8 fps", real, "frame 0.125\nplayer 0\nshown 9\n");
            yield return ("the camera flight, pictures that hang", real, Usual + "slow 1 200 0.7\nslow 1 900 1.4\n");
            yield return ("the camera flight, black once", real, Usual + "dark 1 40 1.5 1\n");
            yield return ("the player in a zone's picture", "start 0\nsettle 2\n" + Zone + "player 1.5\n" + Zone + "player\n", Usual);
            yield return ("the benchmark of five parts", File.ReadAllText(Path.Combine(at, "tools", "ltl-route-bench", "routes", "benchmark.txt")), Usual);
            yield return ("the camera flight, black as it is held", real, Usual + "black 8 10.5\n");
            yield return ("black in the wait before the first zone", "start 10\nsettle 2\n" + Zone, Usual + "black 9 10\n");
            yield return ("black again and again", "start 0\nsettle 2\n" + Zone, Usual + "dark 1 1 0.5 9\n");
            // (three tries for each zone, not for the whole flight)
            yield return ("black three times in the first zone and once in the second", "start 0\nsettle 2\n" + Zone + Zone, Usual + "dark 1 1 0.5 3\ndark 2 1 0.5 1\n");
            yield return ("another camera draws a part of it", "start 0\nsettle 2\n" + Zone, Usual + "steal 1 0.9 0.3\n");
            yield return ("two zones", "# a comment\r\nroute two zones\r\nstart 5\r\nsettle 3\r\nfov 38.5\r\n\r\nzone first 6 # and one here\r\n\thold 4\r\n clock 3 22\r\nclock 0 12\r\nweather 0 1632247697\r\nweather 2 916995460\r\nweather 3 3976243047\r\nweather 4 3146353965\r\nweather 5 777\r\nweather 5.5 0\r\n" +
                "p 0 -730.31 -555.29 7.6 0 170\r\np 2 -700 -500 9 -20 -170\r\np 2 -690 -500 9 -20 -160\r\np 6 -690.5 -480 30 15 530\r\nzone second 4\r\nclock 0 5\r\nweather 0 1420204096\r\nweather 1 3592150529\r\np 0 2000 3000 40 0 0\r\np 4 2010 3000 40 0 -359\r\n", Usual);
            yield return ("a path that begins late and ends early", "start 0\nsettle 2\nzone a 5\np 1 1 2 3 4 5\np 2 11 2 3 4 25\n", Usual);
            yield return ("a path longer than its zone", "start 0\nsettle 2\nzone a 2\np 0 1 2 3 4 5\np 9 11 2 3 4 25\n", Usual);
            yield return ("cameras that come late", "start 0\nsettle 2\n" + Zone, Usual + "camera 4\n");
            yield return ("one hour given twice for one time", "start 0\nsettle 2\n" + Zone + string.Concat(Enumerable.Range(1, 14).Select(h => $"clock 1 {h}\n")), Usual);
            yield return ("a camera lost when the world's first shot comes", "start 0\nsettle 3\n" + Zone, Usual + "lose 6\n");
            yield return ("faster than 150 m/s in all, slower along each axis", "start 0\nsettle 2\nzone a 3\np 0 0 0 0 0 0\np 3 330 330 330 0 0\n", Usual);
            yield return ("a wait, a hold and a view past their limits", "start -5\nsettle 0\nfov 5\n" + Zone, Usual);
            // routes that one of the two may refuse
            foreach (var (name, route) in new[] {
                ("no zone", "route x\nstart 0\n"), ("one point", "zone a 3\np 0 1 2 3 0 0\n"), ("points out of order", "zone a 3\np 0 1 2 3 0 0\np 2 5 2 3 0 0\np 1 9 2 3 0 0\n"), ("a zone of 0 s", "zone a 0\np 0 1 2 3 0 0\np 3 5 2 3 0 0\n"),
                ("a zone of 4000 s", "zone a 4000\np 0 1 2 3 0 0\np 3 5 2 3 0 0\n"), ("a point before any zone", "p 0 1 2 3 0 0\n" + Zone), ("a hold before any zone", "hold 5\n" + Zone), ("a point of five numbers", "zone a 3\np 0 1 2 3 0\np 3 5 2 3 0 0\n"),
                ("a number that is none", "start x\n" + Zone), ("no number at all", "start\n" + Zone), ("a number too big", "start NaN\n" + Zone), ("a word nobody knows", "turn 5\n" + Zone), ("a zone with no time", "zone a\n" + Zone),
                ("hour 25", Zone + "clock 0 25\n"), ("hour 10.5", Zone + "clock 0 10.5\n"), ("the player before any zone", "player\n" + Zone), ("a weather below 0", Zone + "weather 0 -7\n"), ("a spin", "start 1\nzone a 3\nspin 2\n"), ("the time and the weather held", "still\n" + Zone + "clock 0 10\nweather 0 7\n"), ("its own cars, but none there", "traffic fixed\n" + Zone) })
                yield return (name, route, Usual);
        }

        // ---------- one flight ----------
        static Flight Fly(string dir, string route, string happens, string program, string game)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "route.txt"), world = Path.Combine(dir, "happens.txt"), said = Path.Combine(dir, "said.txt"); File.WriteAllText(file, route); File.WriteAllText(world, happens);
            var f = new Flight();
            if (game == null) { f.Why = Ask(program, file, world, dir); if (!File.Exists(said)) throw new Exception("bench.rs: " + f.Why); }
            else
            {
                // (as in a run: the script goes to the game as a command, and what the game writes down is read by ScriptFlight)
                var control = Path.Combine(dir, "control"); ScriptFlight flight;
                try { flight = new ScriptFlight(control, file, said, _ => { }); } catch (InvalidDataException e) { f.Refused = true; f.Why = e.Message; return f; }
                flight.Poll(); var asked = Directory.GetFiles(Path.Combine(control, "ctl"), "*.req").Single(); var script = Path.Combine(dir, "flight.lua");
                File.WriteAllText(script, File.ReadAllText(asked).Substring(File.ReadAllText(asked).IndexOf('\n') + 1));
                f.Why = Ask(program, game, script, world, control); if (!File.Exists(Path.Combine(control, "events.jsonl"))) throw new Exception("the Lua flight: " + f.Why);
                File.Delete(asked); File.WriteAllText(Path.ChangeExtension(asked, ".done"), "ok\n"); flight.Poll(); flight.Poll();
                File.Move(Path.Combine(control, "pictures.txt"), Path.Combine(dir, "pictures.txt"));
            }
            f.Said = File.Exists(said) ? File.ReadAllLines(said).ToList() : f.Said; f.Pictures = File.ReadAllLines(Path.Combine(dir, "pictures.txt")).Select(l => l.Split(' ')).ToList();
            f.Refused = game == null && f.Said.Any(l => l.Contains(" not usable: ")); f.Flown = f.Pictures.Count > 0;
            if (f.Said.FirstOrDefault(l => l.Contains("FAILED")) is string failed) f.Why = failed;
            return f;
        }

        // ---------- the two against each other: null, or the first thing that differs ----------
        static readonly string[] Names = { "zone", "time flown", "seconds", "x", "y", "z", "pitch", "yaw", "field of view", "loaded round x", "y", "z", "its speed x", "y", "z", "hour", "weather" };
        static readonly double[] Slack = { 0, 0, 0.0005, 0.002, 0.002, 0.002, 0.002, 0.002, 0.001, 0.002, 0.002, 0.002, 0.1, 0.1, 0.1, 0, 0 };   // (bench.rs counts in 32 bits, Lua in 64)
        static string Compare(Flight lua, Flight rust)
        {
            string Is(Flight f) => f.Refused ? "refused before the game starts" : !f.Flown ? "fails in the game" : f.Said.Any(l => l.Contains("FAILED")) ? "fails in the flight" : "flies";
            if (Is(lua) != Is(rust)) return $"the Lua flight {Is(lua)} ({lua.Why.Trim()}), bench.rs {Is(rust)} ({rust.Why.Trim()})";
            if (lua.Refused) return null;
            for (int i = 0; i < Math.Min(lua.Pictures.Count, rust.Pictures.Count); i++)
                for (int k = 0; k < Names.Length; k++)
                {
                    double a = U.D(lua.Pictures[i][k]), b = U.D(rust.Pictures[i][k]), off = Math.Abs(a - b); if (k == 7) off = Math.Min(off % 360, 360 - off % 360);
                    if (off > Slack[k]) return $"picture {i + 1} (zone {rust.Pictures[i][0]}, {rust.Pictures[i][2]} s): {Names[k]} is {lua.Pictures[i][k]} in Lua and {rust.Pictures[i][k]} in bench.rs";
                }
            if (lua.Pictures.Count != rust.Pictures.Count) return $"{lua.Pictures.Count} pictures in Lua, {rust.Pictures.Count} in bench.rs";
            // the lines that are read of a flight: its zones, their numbers, the result
            var said = new[] { lua, rust }.Select(f => f.Said.Where(l => Regex.IsMatch(l, @"zone \d+ \S+ (start|end|begins again)|: zone \d+ .* looks$|result-v1|finished:|FAILED| loaded, ")).ToList()).ToArray();
            for (int i = 0; i < Math.Max(said[0].Count, said[1].Count); i++)
            {
                string a = said[0].ElementAtOrDefault(i) ?? "(nothing)", b = said[1].ElementAtOrDefault(i) ?? "(nothing)"; const string number = @"\d+(\.\d+)?";
                if (Regex.Replace(a, number, "#") != Regex.Replace(b, number, "#") || Regex.Matches(a, number).Zip(Regex.Matches(b, number), (x, y) => Math.Abs(U.D(x.Value) - U.D(y.Value))).Any(d => d > 0.101)) return $"Lua says \"{a}\", bench.rs \"{b}\"";
            }
            // the frames cut out of a capture by what each said of its clock: the flight's own, and as many in both
            if (Is(lua) != "flies") return null;
            var cut = new[] { lua, rust }.Select(f =>
            {
                var zones = FlightTrim.Clocks(f.Said); var frames = new List<string> { "Application,CPUStartQPC,MsBetweenPresents" };
                for (long t = zones[0].Item1 - 5_000_000_000; t < zones[^1].Item2 + 5_000_000_000; t += 10_000_000) frames.Add($"game,{t},10");
                return (zones.Count, Seconds: Math.Round(zones.Sum(z => z.Item2 - z.Item1) / 1e9, 3), Frames: FlightTrim.Cut(frames, zones, 1e9).Count - 1);
            }).ToArray();
            var begun = new[] { lua, rust }.Select(f => FlightTrim.Clocks(f.Said).Select(z => z.Item1 / 1e9).ToList()).ToArray();
            // (where the picture went black in the flight the Lua one is held longer again, as the case of a black hold says)
            if (!lua.Said.Any(l => l.Contains("begins again"))) for (int i = 0; i < Math.Min(begun[0].Count, begun[1].Count); i++) if (Math.Abs(begun[0][i] - begun[1][i]) > 0.5 * (i + 1)) return $"zone {i + 1} is timed from {begun[0][i] - 100:0.0} s of the game in Lua and {begun[1][i] - 100:0.0} s in bench.rs";
            return cut[0].Item1 != cut[1].Item1 || Math.Abs(cut[0].Seconds - cut[1].Seconds) > 0.002 || Math.Abs(cut[0].Frames - cut[1].Frames) > cut[0].Item1 ? $"the capture is cut to {cut[0]} by Lua's clock and {cut[1]} by bench.rs's" : null;
        }

        // ---------- the programs ----------
        static string Folder()
        {
            foreach (var from in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
                for (var d = new DirectoryInfo(from); d != null; d = d.Parent) if (File.Exists(Path.Combine(d.FullName, "tests", "flight", "twin.rs")) && File.Exists(Path.Combine(d.FullName, "tools", "ltl-route-bench", "src", "bench.rs"))) return d.FullName;   // (tests alone, copied beside a program, is not it)
            return null;
        }
        static string OnPath(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(d => d != "").Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
        static string Ask(string program, params string[] args)
        {
            var ask = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false }; foreach (var a in args) ask.ArgumentList.Add(a);
            ask.Environment["LARP_BENCH_RESULTS"] = "the Lab reads it"; ask.Environment.Remove("LARP_DATA_DIR"); ask.Environment.Remove("LARP_BENCH_SHOTS");
            using (var p = Process.Start(ask))
            {
                var said = p.StandardOutput.ReadToEndAsync(); var wrong = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(60000)) { p.Kill(true); throw new Exception(program + " did not end in a minute"); }
                return said.Result + wrong.Result;
            }
        }
    }
}
