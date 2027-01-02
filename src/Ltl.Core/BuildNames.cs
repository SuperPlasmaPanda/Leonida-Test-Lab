// Builds that lie side by side in one folder of the person's (GTAVI\beer\beer.exe, GTAVI\tequila\tequila.exe) have folders named
// after their programs. U.BuildName passes such a folder over, as <release>\Larp\bin\larp.exe is <release>: all of them were
// "GTAVI", and each one added took the place of the one before (issue #68). So when a build is added, the name of its own folder
// is given to it where the one above holds other builds too, and is kept for good: a build's results go by its name.
//   For    the name a build added from this folder gets
//   Keep   the same, written down where it isn't the usual one (Results\Internal\build-names.txt, "folder|name")
//   Kept   the name written down for the build this folder is in; null: none
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class BuildNames
    {
        static readonly object gate = new object(); static Dictionary<string, string> names; static string readFrom;
        static string KeptIn => Lab.R("build-names.txt");
        static Dictionary<string, string> All()
        {
            lock (gate)
            {
                if (names != null && readFrom == KeptIn) return names;
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); readFrom = KeptIn;
                foreach (var l in U.Lines(readFrom)) { int i = l.LastIndexOf('|'); if (i > 0 && l.Substring(i + 1).Trim() is var n) if (n == "") d.Remove(l.Substring(0, i)); else d[l.Substring(0, i)] = n; }
                return names = d;   // (never changed after this: a new one takes its place)
            }
        }
        public static string Kept(string dir) => KeptFor(dir) is string folder ? All()[folder] : null;
        // The folder whose name was written down.
        internal static string KeptFor(string dir)
        {
            var all = All(); if (all.Count == 0 || string.IsNullOrEmpty(dir)) return null;
            return all.Keys.Where(k => BuildSettings.Inside(dir, k)).OrderByDescending(k => k.Length).FirstOrDefault();
        }
        // A name of its own for the build in this folder, whatever it would be called by itself (BuildIds.cs).
        internal static void Give(string folder, string name)
        {
            lock (gate) { var d = new Dictionary<string, string>(All(), StringComparer.OrdinalIgnoreCase) { [folder] = name }; U.Append(KeptIn, folder + "|" + name); names = d; }
        }

        public static string For(string picked) => For(picked, picked, Data.KnownBuilds, out _);
        public static void Keep(string picked, string tree) => Keep(picked, tree, Data.KnownBuilds);
        internal static void Keep(string picked, string tree, Func<List<KnownBuild>> known, bool beside = false)
        {
            var name = For(picked, tree, known, out var folder, beside); if (folder == null) return;
            lock (gate) { var d = new Dictionary<string, string>(All(), StringComparer.OrdinalIgnoreCase) { [folder] = name }; U.Append(KeptIn, folder + "|" + name + "\r\n"); names = d; }
        }
        // picked: the folder added (or the one of the program added); tree: where its program was found. folder: what the name is to be kept for; null: it is the usual name. beside: other builds are known to lie in the folder above.
        internal static string For(string picked, string tree, Func<List<KnownBuild>> known, out string folder, bool beside = false)
        {
            folder = null; var usual = U.BuildName(tree); if (string.IsNullOrEmpty(picked) || string.IsNullOrEmpty(tree)) return usual;
            picked = Paths.Bare(Paths.Local(picked)); tree = Paths.Bare(Paths.Local(tree));
            if (Kept(tree) != null || BuildSettings.Inside(tree, Lab.Builds) || !BuildSettings.Inside(tree, picked)) return usual;
            string above = U.NameFolder(tree, U.ProgramsIn(tree)), own = U.NameFolder(picked, null);
            if (U.Leaf(above) != usual) return usual;
            var all = known(); bool deeper = BuildSettings.Inside(above, own);   // (named after the folder picked, or one in it)
            if (deeper)
            {
                // (Coroq\engine and Vodka\engine are two builds: the second one is named after the folder picked, or the one its program's folder is in)
                own = above; if (!taken(usual)) return usual;
                string at = U.Leaf(U.NameFolder(picked, null)), over = U.Leaf(Path.GetDirectoryName(above));
                return Free(!string.IsNullOrEmpty(at) && !at.Equals(usual, StringComparison.OrdinalIgnoreCase) ? at : string.IsNullOrEmpty(over) ? usual : over + "-" + usual, out folder);
            }
            if (!BuildSettings.Inside(own, above)) return usual;
            bool taken(string n) => all.Any(b => !BuildSettings.Inside(b.Dir, own) && Same(n, U.BuildName(b.Dir))) || Directory.Exists(Path.Combine(Lab.Builds, n)) || Directory.Exists(Path.Combine(Lab.Builds, Data.Clean(n)));
            if (!taken(usual) && !beside && !Beside(above, own)) return usual;
            return Free(U.Leaf(own), out folder);
            string Free(string name, out string keptFor)
            {
                name = name.Replace('|', ' '); if (taken(name)) name = usual + "-" + name;
                for (int i = 2; taken(name) && i < 100; i++) name = (i == 2 ? name : name.Substring(0, name.LastIndexOf('-'))) + "-" + i;
                keptFor = own; return name;
            }
        }
        // ("fork 2" and "fork-2" are one name: files kept by a build's name are written so)
        internal static bool Same(string a, string b) => Data.Clean(a).Equals(Data.Clean(b), StringComparison.OrdinalIgnoreCase);
        // Does the folder hold another build beside this one: a game's program in another folder of it, or in that one's bin or native?
        static bool Beside(string above, string own)
        {
            try
            {
                return Directory.EnumerateDirectories(above).Take(200).Where(d => !BuildSettings.Inside(own, d))
                    .Any(d => new[] { d, Path.Combine(d, "bin"), Path.Combine(d, "native") }.Where(Directory.Exists).Any(x => Directory.EnumerateFiles(x).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Os.Processes.IsProgram(f)).Take(20).Any(Engine.KnownGame)));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }
        internal static void Forget() { lock (gate) names = null; }   // (the self-check's)
    }
}
