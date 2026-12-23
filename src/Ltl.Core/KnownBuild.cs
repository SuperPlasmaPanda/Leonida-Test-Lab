// A build the BUILD menu lists (Data.KnownBuilds).
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    public class KnownBuild
    {
        public string Name { get; set; } public string Label { get; set; } public string Info { get; set; }
        public string Dir { get; set; } public string Exe { get; set; } public string Args { get; set; } public string[] Settings { get; set; }
        public string Folder { get; set; }   // (its own folder's name: the shader cache is kept under it)
        public bool Source { get; set; }   // (a second folder of a build, its source tree: listed last, dimmed)
        public string Title => U.Pretty(Name)[0]; public string Version => U.Pretty(Name)[1];
        // The build list's order: by the name shown, the newest version of a build first.
        public static List<KnownBuild> ByName(IEnumerable<KnownBuild> builds) => builds.OrderBy(b => b.Title, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(b => BuildVersion.Of(b.Name)?.Item2 ?? new int[0], Comparer<int[]>.Create((x, y) =>
            {
                for (int i = 0; i < Math.Max(x.Length, y.Length); i++) { int c = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0); if (c != 0) return c; }
                return 0;
            })).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
        public double Dim => Source ? 0.55 : 1;
        public bool New { get; set; } public string Tip => Name + (string.IsNullOrEmpty(Info) ? "" : "\n" + Info);
        public override string ToString() => Name;
    }
}
