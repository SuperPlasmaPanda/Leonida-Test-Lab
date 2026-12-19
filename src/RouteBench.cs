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
        // "route "), this PC's own and the Test Lab's, by name; a helper file such as route-menu-only.txt is not one.
        public static List<string> Routes()
        {
            var names = new List<string>();
            foreach (var dir in new[] { Own, Shipped })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, "*.txt").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string first;
                    try { first = File.ReadLines(f).Select(l => l.Trim()).FirstOrDefault(l => l != "" && !l.StartsWith("#")); }
                    catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (first != null && first.StartsWith("route ", StringComparison.OrdinalIgnoreCase) && !names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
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

        public static string Host()
        {
            foreach (var d in new[] { Shipped, Own }) { var f = Path.Combine(d, "ltl-route-bench.dll"); if (File.Exists(f)) return f; }
            return null;
        }

        // VISE's root for a run: script-host\ in Tools, with the game profiles the Test Lab comes with (a changed or
        // missing one is copied in; profiles of its own stay).
        public static string PrepareHost()
        {
            Directory.CreateDirectory(Path.Combine(HostDir, "profiles"));
            var from = Path.Combine(Shipped, "script-host", "profiles");
            if (Directory.Exists(from))
                foreach (var f in Directory.GetFiles(from))
                {
                    var to = Path.Combine(HostDir, "profiles", Path.GetFileName(f));
                    if (!File.Exists(to) || !File.ReadAllBytes(to).SequenceEqual(File.ReadAllBytes(f))) File.Copy(f, to, true);
                }
            return HostDir;
        }

        // Profiles VISE needs to find the game's functions: in Tools already, or coming with the Test Lab.
        public static bool HasProfiles() =>
            new[] { Path.Combine(HostDir, "profiles"), Path.Combine(Shipped, "script-host", "profiles") }
                .Any(d => Directory.Exists(d) && Directory.GetFiles(d, "natives.*.json").Length > 0);
    }
}
