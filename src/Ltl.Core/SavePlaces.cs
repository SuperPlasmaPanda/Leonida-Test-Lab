// Which files are saves, for everything that deletes: the Lab's own, those the Play settings name, and those a build keeps in its cache
// folder. The game is given that folder as LOCALAPPDATA, so whatever a build saves there lies beside its shaders.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    // Where saves are: the Lab's own, and the folders the Play settings of the builds name.
    internal sealed class SavePlaces
    {
        readonly List<string> places;
        internal SavePlaces(IEnumerable<string> folders) { places = folders.Where(f => !string.IsNullOrWhiteSpace(f) && Path.IsPathFullyQualified(f)).Select(f => Paths.Bare(Path.GetFullPath(f))).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
        internal static SavePlaces Of(IEnumerable<KnownBuild> builds)
        {
            var sets = Path.Combine(Lab.Data, "PlaySettings"); var lines = builds.SelectMany(b => b.Settings ?? new string[0]);
            if (Directory.Exists(sets)) lines = lines.Concat(Directory.GetFiles(sets, "*.txt").SelectMany(f => U.Lines(f)));
            return new SavePlaces(lines.Select(l => Regex.Match(l, @"^\s*\w*(?:DATA|SAVE)_DIR\s*=\s*""?(.+?)""?\s*$", RegexOptions.IgnoreCase)).Where(m => m.Success).Select(m => m.Groups[1].Value).Concat(new[] { Lab.MySave, Lab.BenchSave, Path.Combine(Lab.Data, "Save backups") }).ToList());
        }
        // (and what lies beside one under its name and a dot: a save on its way back from a copy)
        internal bool Has(string path) => places.Any(p => Paths.In(path, p) || path.StartsWith(p + ".", StringComparison.OrdinalIgnoreCase));
        static readonly Regex Own = new Regex(@"save|settings|options|config|^screenshots$|^7952987A$|^(test )?home$|\.(toml|ini|cfg)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // By its name, for a cache: a save, pictures taken in the game, or what the person set there (home: where the Lab has Hustler's kind keep such things, Hustler.Folders).
        internal static bool Named(string name) => Own.IsMatch(name);
        // For a build's folder, where source code may be called anything: only the game's own two save folders, with something in them.
        internal static bool GameSaves(DirectoryInfo d) => (d.Name.Equals("7952987A", StringComparison.OrdinalIgnoreCase) || d.Name.EndsWith(".gamesave", StringComparison.OrdinalIgnoreCase)) && d.EnumerateFiles("*", SearchOption.AllDirectories).Any();
        // What stays when a build's shaders go.
        internal bool InCache(FileSystemInfo item) => Has(item.FullName) || Named(item.Name);
        // Empties a build's cache folder of its shaders: saves, settings and links in it stay.
        internal static void ClearShaders(string cache, IEnumerable<KnownBuild> builds) => new CleanupPlan(cache, true, Of(builds).InCache).Delete();
    }
}
