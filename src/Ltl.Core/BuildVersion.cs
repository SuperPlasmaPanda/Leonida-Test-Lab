// Versions of one build: "vodka-0.6.3" and "vodka-0.7.0" are the same build, the second newer. Read from the build's
// folder name (a name, then a version of numbers and dots, "rc" allowed), the same for any build.
// Newest means released last, not the highest number: a build whose numbering starts again ("bandaid-1.0.7", then the
// restarted "bandaid-0.0.4") is ordered by when each version came out. The number decides only when the two dates are
// not known or are within a day of each other (a hotfix the same day).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class BuildVersion
    {
        // A build folder's name, then its version: the numbers after the first "-" (or "_" or space) that a digit, "v" or
        // "rc" follows. "frontier-rc12.1" is frontier 12.1; "dilih-1.3-rc4" is a release candidate, older than "dilih-1.3";
        // "larpsandwich-native-0.1.9" is the older one of "larpsandwich-0.2.0": a build made to run by itself is that build.
        // Words after the version make a variant of its own ("larpception-1.2.0-rea-super2" is not a newer "larpception").
        static readonly Regex Named = new Regex(@"^(.*?)[-_ ](?:v|rc)?(\d.*)$", RegexOptions.IgnoreCase);
        // (read once per name: a leaderboard compares every build with every other one, on each refresh)
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Tuple<string, int[]>> parsed = new System.Collections.Concurrent.ConcurrentDictionary<string, Tuple<string, int[]>>();
        public static Tuple<string, int[]> Of(string folder) => parsed.GetOrAdd(folder ?? "", Parse);
        static Tuple<string, int[]> Parse(string folder)
        {
            var m = Named.Match(folder ?? ""); if (!m.Success) return null;
            Func<string, int[]> nums = s => Regex.Matches(s, @"\d+").Cast<Match>().Select(x => int.TryParse(x.Value, out var n) ? n : 0).ToArray();
            var lead = Regex.Match(m.Groups[2].Value, @"^[\d.]+").Value; var rest = m.Groups[2].Value.Substring(lead.Length).Trim('-', '_', '.', ' ');
            string name = Regex.Replace(m.Groups[1].Value.ToLowerInvariant(), "(?<=.)[-_ ]native$", ""); var v = nums(lead);
            var rc = Regex.Match(rest, @"^rc\.?(\d+)$", RegexOptions.IgnoreCase);
            if (rc.Success) v = v.Concat(new[] { -1 }).Concat(nums(rc.Groups[1].Value)).ToArray();   // (-1: before the release itself, whose next part is 0)
            else if (rest != "") { name += "-" + Regex.Replace(rest.ToLowerInvariant(), @"\d+", ""); v = v.Concat(nums(rest)).ToArray(); }
            return Tuple.Create(name, v);
        }

        // Is a a newer version of the same build as b? By release date (Released) where both are known, else by number.
        public static bool Newer(string a, string b) => Newer(a, b, Released);
        public static bool Newer(string a, string b, Func<string, DateTime?> released)
        {
            var x = Of(a); var y = Of(b); if (x == null || y == null || x.Item1 != y.Item1) return false;
            var da = released?.Invoke(a); var db = released?.Invoke(b);
            if (da != null && db != null && Math.Abs((da.Value - db.Value).TotalHours) > 24) return da.Value > db.Value;
            for (int i = 0; i < Math.Max(x.Item2.Length, y.Item2.Length); i++) { int p = i < x.Item2.Length ? x.Item2[i] : 0, q = i < y.Item2.Length ? y.Item2[i] : 0; if (p != q) return p > q; }
            return false;
        }

        // The ones of these builds that a newer version among them takes the place of. Dates and numbers together can go round in a
        // circle (a newer than b, b than c, c than a): of those, none is the older one, or every version would be gone.
        public static HashSet<string> Past(IEnumerable<string> builds) => Past(builds, Released);
        internal static HashSet<string> Past(IEnumerable<string> builds, Func<string, DateTime?> released)
        {
            var past = new HashSet<string>();
            foreach (var family in builds.Distinct().Where(b => Of(b) != null).GroupBy(b => Of(b).Item1))
            {
                var all = family.ToList(); var above = all.ToDictionary(b => b, b => all.Where(o => Newer(o, b, released)).ToList());
                HashSet<string> Over(string b) { var seen = new HashSet<string>(); var next = new Stack<string>(above[b]); while (next.Count > 0) if (next.Pop() is var o && seen.Add(o)) foreach (var x in above[o]) next.Push(x); return seen; }
                var over = all.ToDictionary(b => b, Over); past.UnionWith(all.Where(b => over[b].Any(o => !over[o].Contains(b))));
            }
            return past;
        }

        // When a build's version came out: the newest program (.exe) in its folder in Builds\ (a release's files keep the
        // times they were made when unpacked); for a build whose folder is gone, when the Test Lab first ran it (its
        // earliest run's settings file), as each version is tested once it is out. Null when neither is known.
        static readonly Dictionary<string, DateTime?> releasedCache = new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, DateTime> firstRun; static DateTime firstRunAt;
        // Works out now what Newer asks of these builds, so the window's own thread need not wait for it: for a build whose folder
        // is gone it reads the settings file of every run ever made (7 s with 2,300 runs, 24 Dec 2026).
        internal static void ReadAhead(IEnumerable<string> builds) { var all = builds.Distinct().ToList(); foreach (var a in all) foreach (var b in all) Newer(a, b); }
        public static DateTime? Released(string build)
        {
            if (string.IsNullOrEmpty(build)) return null;
            lock (releasedCache)
            {
                if (releasedCache.TryGetValue(build, out var c)) return c;
                DateTime? d = null;
                try
                {
                    var dir = string.IsNullOrEmpty(Lab.Builds) ? null : Path.Combine(Lab.Builds, Regex.Replace(build, @" \([^)]*\)$", ""));   // (a second program of a build, BuildProgram: in the same folder)
                    if (dir != null && Directory.Exists(dir))
                    {
                        var exes = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => !Paths.Has(f, @"\target\debug\") && Os.Processes.IsProgram(f)).Take(200).ToList();
                        if (exes.Count > 0) d = exes.Max(f => File.GetLastWriteTimeUtc(f));
                    }
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (d == null)
                {
                    if (firstRun == null || (DateTime.UtcNow - firstRunAt).TotalMinutes > 5)
                    {
                        firstRun = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase); firstRunAt = DateTime.UtcNow;
                        try
                        {
                            foreach (var f in Directory.EnumerateFiles(Lab.Results, "*-switches.txt"))
                            {
                                var label = Path.GetFileName(f); label = label.Substring(0, label.Length - "-switches.txt".Length);
                                var b = Data.Info(label).Build; if (string.IsNullOrEmpty(b)) continue;
                                var t = File.GetLastWriteTimeUtc(f); if (!firstRun.TryGetValue(b, out var o) || t < o) firstRun[b] = t;
                            }
                        }
                        catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    }
                    if (firstRun.TryGetValue(build, out var fr)) d = fr;
                }
                // (a folder's date can change when a build is rebuilt or added: kept for this window's life only when found)
                if (d != null) releasedCache[build] = d;
                return d;
            }
        }
    }
}
