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
        // Is a result, a run or a Play session of this build? They carry the name the build was tested under: its name in the list,
        // or its folder's ("popstar-rr (bin)" in the list ran as "popstar-rr"). Every page asks here. (With path tracing on or not, BuildProgram.)
        public bool Is(string build) => !string.IsNullOrEmpty(build = BuildProgram.Bare(build)) && (string.Equals(build, Name, StringComparison.OrdinalIgnoreCase) || string.Equals(build, Tested, StringComparison.OrdinalIgnoreCase));
        string tested, testedOf; public string Tested { get { if (testedOf != Dir + "|" + Exe) { tested = BuildProgram.Full(U.BuildName(Dir), Exe); testedOf = Dir + "|" + Exe; } return tested; } }
        public string Title => U.Pretty(Name)[0]; public string Version => U.Pretty(Name)[1];
        // The build list's order: by the name shown, the newest version of a build first.
        public static List<KnownBuild> ByName(IEnumerable<KnownBuild> builds) => builds.OrderBy(b => b.Title, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(b => BuildVersion.Of(b.Name)?.Item2 ?? new int[0], Comparer<int[]>.Create((x, y) =>
            {
                for (int i = 0; i < Math.Max(x.Length, y.Length); i++) { int c = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0); if (c != 0) return c; }
                return 0;
            })).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
        // Another build whose program lies in dir, too (a preset has no program of its own).
        public static KnownBuild AlsoIn(string dir, KnownBuild k, IEnumerable<KnownBuild> all) => all.FirstOrDefault(b =>
            !(b.Info ?? "").StartsWith("preset of ") && !string.Equals(b.Exe, k.Exe, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(b.Exe) && Paths.In(b.Exe, dir));
        // The folder that is this build: its own under Builds, whole (its program may lie deep in it, in bin or target), unless another
        // build is in that one as well (Builds/Darner/0.9 and Builds/Darner/1.0); elsewhere the folder it was added from.
        public static string FolderOf(KnownBuild k, IEnumerable<KnownBuild> all)
        {
            if (string.IsNullOrEmpty(k?.Dir)) return null;
            if (!Paths.In(k.Dir, Lab.Builds)) return k.Dir;
            var top = SettingsInfo.TopDir(k.Dir); return top == null || AlsoIn(top, k, all) != null ? k.Dir : top;
        }
        public bool IsPreset => (Info ?? "").StartsWith("preset of ");
        public double Dim => Source ? 0.55 : 1;
        public bool New { get; set; } public string Tip => Name + (string.IsNullOrEmpty(Info) ? "" : "\n" + Info);
        public override string ToString() => Name;
    }
}
