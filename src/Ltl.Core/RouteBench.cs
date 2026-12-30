// Where the camera-flight benchmark's files are.
//   Data\App\RouteBench  comes with the Test Lab (each release puts it in place, the Update button too): ltl-route-bench.dll
//                        (built from tools\ltl-route-bench with VISE, MIT), the routes, and VISE's game profiles
//   Data\Tools\RouteBench  this PC's own: routes added by hand, a larp-bench-route.asi, and script-host\ (VISE's root:
//                        its log and profiles; written while a route runs)
// A route is looked up in Tools first (a person's own edit wins), then App. The host DLL comes from App first, so it
// always matches this version of the Test Lab; a DLL in Tools is used only when the Test Lab has none.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    public static class RouteBench
    {
        public static string Own => Path.Combine(Lab.Tools, "RouteBench");
        public static string Shipped => Path.Combine(Lab.AppDir, "RouteBench");
        public static string HostDir => Path.Combine(Own, "script-host");

        // The community board's name for a run's test, by the run's route ("": the deck spin).
        public static string BoardTest(string route) => string.IsNullOrWhiteSpace(route) ? "deck-spin" : LockedTest.IsBenchmark(route) ? "benchmark" : "camera-flight";
        // Whether a zone of a route has a wait or a field of view of its own, as the benchmark's later parts have, or cars of its own: only the Lab's own flights are known
        // to read these (the add-on, ScriptFlight.cs). Another host may show the whole route in the last one's field of view.
        internal static bool ZoneWords(string file) => File.ReadLines(file).Select(l => l.Trim().ToLowerInvariant().Split((char[])null)[0]).SkipWhile(w => w != "zone").Any(w => w is "fov" or "hold" or "own" or "from");
        // Whether a route puts its own cars on the road: only the Lab's own add-on knows how.
        public static bool OwnTraffic(string file) => File.ReadLines(file).Any(l => l.Trim().Equals("traffic fixed", StringComparison.OrdinalIgnoreCase));

        // Why a route can't be flown in this kind of build yet; null: it can. One with cars and people of its own is flown on Linux by the
        // rule of the locked tests (LockedTest.WhyNot): where the build's pack says they work, or as a try (LOCKED=1, or a trial).
        internal static string NotYet(string system, string file, Engine engine, IList<string> lines) =>
            system != "Windows" && OwnTraffic(file) && !LockedTest.Trying(lines) && !Trial.Is(lines) && LockedTest.WhyNot(system, engine, true) != null
                ? $"{Shown(file)} has cars and people of its own, and nobody has seen them work in {engine?.Shown ?? "this kind of build"} on {system} yet. LOCKED=1 tries it" : null;

        static string Txt(string spec) => spec.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? spec : spec + ".txt";

        // A route by path, or by name in Tools\RouteBench, then App\RouteBench. A route found nowhere is named in Tools.
        public static string Route(string spec)
        {
            if (File.Exists(spec)) return Path.GetFullPath(spec);
            var own = Path.Combine(Own, Txt(spec)); if (File.Exists(own)) return own;
            var shipped = Path.Combine(Shipped, Txt(spec)); if (File.Exists(shipped)) return shipped;
            return own;
        }

        // The camera flights a benchmark can pick: every route file (its first line that is not a note starts with
        // "route "), this PC's own and the Test Lab's, by name; a helper file such as route-menu-only.txt is not one, nor one
        // with cars and people of its own where they are not known to work (NotYet). engine: the kind of build it is for.
        internal static List<string> Routes(Engine engine = null)
        {
            var names = new List<string>(); var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in new[] { Own, Shipped })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, "*.txt").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    // (the PC's own file goes before the Lab's of the same name, also when it can't be picked: Route)
                    if (!own.Add(Path.GetFileNameWithoutExtension(f))) continue;
                    string first;
                    try { first = File.ReadLines(f).Select(l => l.Trim()).FirstOrDefault(l => l != "" && !l.StartsWith("#")); }
                    catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
                    var name = Path.GetFileNameWithoutExtension(f); if (name.EndsWith(LockedTest.Suffix, StringComparison.OrdinalIgnoreCase)) continue;   // (the Lab takes it by itself: LockedTest.cs)
                    if (first != null && first.StartsWith("route ", StringComparison.OrdinalIgnoreCase) && NotYet(Os.Name, f, engine, new string[0]) == null && !names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
                }
            }
            return names;
        }

        // A route's name as people read it: virage-downtown-60s is "Virage downtown 60s".
        public static string Shown(string name)
        {
            var s = Path.GetFileNameWithoutExtension(name ?? "").Replace('-', ' ').Replace('_', ' ').Trim();
            return s == "" ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        // About how many minutes a run of a route takes: when its last zone ends, by the route's own seconds (the locked file's, where
        // there is one), and half a minute for the game to start and close.
        // Kept while the file stays as it is: a locked route has 200,000 lines, and the window asks every 3 seconds, also while a game is timed.
        static readonly Dictionary<string, (DateTime At, double Minutes)> took = new Dictionary<string, (DateTime, double)>();
        internal static double Minutes(string spec)
        {
            var file = Route(Path.GetFileNameWithoutExtension(spec) + LockedTest.Suffix); if (!File.Exists(file)) file = Route(spec); if (!File.Exists(file)) return 3;
            var at = File.GetLastWriteTimeUtc(file); lock (took) if (took.TryGetValue(file, out var known) && known.At == at) return known.Minutes;
            double first = 0, settle = 8, seconds = 0, timed = 0; int zones = 0; bool same = false;
            foreach (var w in File.ReadLines(file).Where(l => !l.StartsWith("k ")).Select(l => l.Split('#')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(w => w.Length > 1))
                if (w[0] == "same") same = true;
                else if (w[0] == "begin") first = U.D(w[1]);
                else if (w[0] == "settle") settle = U.D(w[1]);
                else if (w[0] == "zone" && w.Length > 2) { timed += U.D(w[2]); seconds += U.D(w[2]) + (++zones > 1 ? settle : first > 0 ? 0 : settle); }
                else if (w[0] == "hold" && (zones > 1 || first == 0)) seconds += U.D(w[1]) - settle;
            // (a locked route leaves out what is not needed of its waits: about 12 s of loading and 5 s of picture before each zone, as seen in the game)
            var minutes = (same ? timed + 17 * zones : first + seconds) / 60 + 0.5; lock (took) took[file] = (at, minutes); return minutes;
        }

        public static string Host()
        {
            foreach (var d in new[] { Shipped, Own }) { var f = Path.Combine(d, "ltl-route-bench.dll"); if (File.Exists(f)) return f; }
            return null;
        }

        // VISE's root for a run: script-host\ in Tools, with the game profiles the Test Lab comes with (a changed or
        // missing one is copied in; profiles of its own stay). exe: the game's program of a build that has made it its own.
        public static string PrepareHost(string exe = null)
        {
            Directory.CreateDirectory(Path.Combine(HostDir, "profiles"));
            var from = Path.Combine(Shipped, "script-host", "profiles");
            if (Directory.Exists(from))
                foreach (var f in Directory.GetFiles(from))
                {
                    var to = Path.Combine(HostDir, "profiles", Path.GetFileName(f));
                    if (!File.Exists(to) || !File.ReadAllBytes(to).SequenceEqual(File.ReadAllBytes(f))) File.Copy(f, to, true);
                }
            // (and for the game this program may only start, which can be of another size: Runner.InnerFolders)
            foreach (var game in exe == null ? new string[0] : Runner.InnerFolders(exe).Select(d => Path.Combine(d, Path.GetFileName(exe))).Prepend(exe))
                if (Hustler.Library(game) != null) ProfileFor(Hustler.ImageSize(game), Path.Combine(HostDir, "profiles"));
            return HostDir;
        }

        // VISE knows the game by its size in memory, its date and its code. The game made into a program of its own (Hustler.cs) has
        // parts added at its end: the same date and code, another size. So each profile is there with that size too; it still counts
        // only where date and code are the same.
        internal static void ProfileFor(uint size, string dir)
        {
            var rx = new System.Text.RegularExpressions.Regex("(\"pe_image_size\"\\s*:\\s*)(\\d+)"); if (size == 0) return;
            var all = Directory.GetFiles(dir, "*.json").Where(f => !Path.GetFileName(f).StartsWith("natives.", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).Contains("-size-")).Select(f => (File: f, Text: File.ReadAllText(f))).Where(p => rx.IsMatch(p.Text)).ToList();
            if (all.Any(p => rx.Match(p.Text).Groups[2].Value == size.ToString())) return;   // (the game as it comes, or a profile put there by hand)
            foreach (var p in all) U.Write(Path.Combine(dir, Path.GetFileNameWithoutExtension(p.File) + "-size-" + size + ".json"), rx.Replace(p.Text, "${1}" + size));
        }

        // Profiles VISE needs to find the game's functions: in Tools already, or coming with the Test Lab.
        public static bool HasProfiles() =>
            new[] { Path.Combine(HostDir, "profiles"), Path.Combine(Shipped, "script-host", "profiles") }
                .Any(d => Directory.Exists(d) && Directory.GetFiles(d, "natives.*.json").Length > 0);
    }
}
