// Versions of one build: "vodka-0.6.3" and "vodka-0.7.0" are the same build, the second newer. Read from the build's
// folder name (a name, then a version of numbers and dots, "rc" allowed), the same for any build.
using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class BuildVersion
    {
        // A build folder's name, then its version: the numbers after the first "-" (or "_" or space) that a digit, "v" or
        // "rc" follows. "frontier-rc12.1" is frontier 12.1; "dilih-1.3-rc4" is a release candidate, older than "dilih-1.3";
        // words after the version make a variant of its own ("larpception-1.2.0-rea-super2" is not a newer "larpception").
        static readonly Regex Named = new Regex(@"^(.*?)[-_ ](?:v|rc)?(\d.*)$", RegexOptions.IgnoreCase);
        public static Tuple<string, int[]> Of(string folder)
        {
            var m = Named.Match(folder ?? ""); if (!m.Success) return null;
            Func<string, int[]> nums = s => Regex.Matches(s, @"\d+").Cast<Match>().Select(x => int.TryParse(x.Value, out var n) ? n : 0).ToArray();
            var lead = Regex.Match(m.Groups[2].Value, @"^[\d.]+").Value; var rest = m.Groups[2].Value.Substring(lead.Length).Trim('-', '_', '.', ' ');
            string name = m.Groups[1].Value.ToLowerInvariant(); var v = nums(lead);
            var rc = Regex.Match(rest, @"^rc\.?(\d+)$", RegexOptions.IgnoreCase);
            if (rc.Success) v = v.Concat(new[] { -1, int.Parse(rc.Groups[1].Value) }).ToArray();   // (-1: before the release itself, whose next part is 0)
            else if (rest != "") { name += "-" + Regex.Replace(rest.ToLowerInvariant(), @"\d+", ""); v = v.Concat(nums(rest)).ToArray(); }
            return Tuple.Create(name, v);
        }        // Is a a newer version of the same build as b?
        public static bool Newer(string a, string b)
        {
            var x = Of(a); var y = Of(b); if (x == null || y == null || x.Item1 != y.Item1) return false;
            for (int i = 0; i < Math.Max(x.Item2.Length, y.Item2.Length); i++) { int p = i < x.Item2.Length ? x.Item2[i] : 0, q = i < y.Item2.Length ? y.Item2[i] : 0; if (p != q) return p > q; }
            return false;
        }
    }
}