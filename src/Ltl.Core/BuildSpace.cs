// What each build takes on the disk (Clean up space): its folder, its shaders, its videos and the download it came as. Nothing goes that
// was not picked and shown first, and never:
//   a build's folder that is the person's own, or that holds saves
//   saves, and settings made in the game, which some builds keep beside their shaders
//   what a link leads to (some caches hold one to Windows' own shaders)
// Results are not on this list at all.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    internal enum SpaceKind { Build, Shaders, Videos, Download, Other }

    // Something that can be picked: files and folders that go together.
    internal sealed class SpacePart
    {
        public SpaceKind Kind; public List<string> Paths = new List<string>(); public bool Picked;
        public string Why;      // why it can't be picked; null: it can
        public string Name, Note; public Func<IEnumerable<string>> Find;   // (what belongs to no build)
        public List<CleanupPlan> Plans = new List<CleanupPlan>(); public bool Counted;
        public long Bytes => Plans.Sum(p => p.Bytes);
        public bool CanGo => Counted && Why == null && Bytes > 0;

        // Reads how much it is. go: false once it is no longer wanted (a test began: reading the disk would cost it fps).
        public void Count(SavePlaces saves, Func<bool> go)
        {
            Plans.Clear();
            bool Stays(FileSystemInfo item)
            {
                if (!go()) throw new OperationCanceledException();
                if (Kind == SpaceKind.Shaders) return saves.InCache(item);
                if (Kind == SpaceKind.Build && Why == null && (saves.Has(item.FullName) || item is DirectoryInfo d && SavePlaces.GameSaves(d))) Why = "It has saves in it: " + item.FullName;
                return false;
            }
            foreach (var path in Find == null ? Paths : Find().Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                if (!go()) throw new OperationCanceledException();
                bool folder = Directory.Exists(path); if (!folder && !File.Exists(path)) continue;
                try { Plans.Add(new CleanupPlan(path, folder, Kind is SpaceKind.Shaders or SpaceKind.Build ? Stays : null)); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); if (Find == null) Why = "It could not be read: " + e.Message; }
            }
            Counted = true;
        }
        // A build's folder goes whole or not at all.
        public void Delete(CleanupPlan plan)
        {
            if (Why != null) throw new IOException(Why);
            if (Kind != SpaceKind.Build) { plan.Delete(); return; }
            plan.Check(); BinDelete.ForGood(plan.Path);
        }
    }

    internal sealed class BuildSpace
    {
        public string Name, Folder = "", Said = "";   // (Said: a word beside the name)
        public readonly SpacePart[] Parts = new[] { SpaceKind.Build, SpaceKind.Shaders, SpaceKind.Videos, SpaceKind.Download }.Select(k => new SpacePart { Kind = k }).ToArray();
        public SpacePart this[SpaceKind kind] => Parts[(int)kind];
        // (what can't go is not space of the Lab's)
        public long Bytes => Parts.Where(p => p.Why == null).Sum(p => p.Bytes); public bool Counted => Parts.All(p => p.Counted);

        // Folders in Cache that are no build's.
        static readonly string[] NotBuilds = { "Save copy", "LabUpdate", "symcache", "Launcher copy", "NVIDIA-DXCache", "AMD-DxCache" };
        internal static bool Plain(string dir) { try { return Directory.Exists(dir) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; } }
        internal static IEnumerable<string> SubDirs(string dir) => Directory.Exists(dir) ? Directory.GetDirectories(dir).Where(Plain) : Enumerable.Empty<string>();
        // Whether this is where a build kept shaders.
        static bool HasShaders(string dir, int deep = 3) => SubDirs(dir).Any(d => Path.GetFileName(d).ToLowerInvariant() is "pipelines" or "shaders" || deep > 1 && HasShaders(d, deep - 1));

        // Every build with something of its own on the disk, not counted yet. why: why a build's folder may not be deleted, or null.
        internal static List<BuildSpace> Read(List<KnownBuild> all, Func<KnownBuild, string, string> why)
        {
            var rows = new List<BuildSpace>(); var known = new List<(BuildSpace Row, List<KnownBuild> Builds)>(); var caches = new Dictionary<string, BuildSpace>(StringComparer.OrdinalIgnoreCase);
            bool preset(KnownBuild k) => (k.Info ?? "").StartsWith("preset of ");
            // (one row a folder: a build's presets and its second program are in the same one)
            foreach (var g in all.Where(k => !string.IsNullOrEmpty(k.Dir)).GroupBy(k => Paths.Bare(KnownBuild.FolderOf(k, all)), StringComparer.OrdinalIgnoreCase))
            {
                var builds = g.OrderBy(preset).ThenBy(k => k.Source).ToList(); var row = new BuildSpace { Name = U.PrettyFull(builds[0].Name), Folder = g.Key }; rows.Add(row); known.Add((row, builds));
                if (Directory.Exists(g.Key)) { row[SpaceKind.Build].Why = why(builds[0], g.Key); if (row[SpaceKind.Build].Why == null) row[SpaceKind.Build].Paths.Add(g.Key); }
                foreach (var cache in builds.Select(k => Paths.Bare(GameStart.CacheOf(k, make: false))).Distinct(StringComparer.OrdinalIgnoreCase).Where(Plain))
                    if (caches.TryAdd(cache, row)) row[SpaceKind.Shaders].Paths.Add(cache); else if (caches[cache] != row) caches[cache][SpaceKind.Shaders].Note = "Also used by " + row.Name;
            }
            foreach (var dir in SubDirs(Lab.Builds).Where(d => !Path.GetFileName(d).StartsWith("_") && !all.Any(k => !string.IsNullOrEmpty(k.Dir) && (Paths.In(k.Dir, d) || Paths.In(d, k.Dir)))))
            {
                var row = new BuildSpace { Name = U.PrettyFull(Path.GetFileName(dir)), Folder = dir, Said = "not in the BUILD menu" }; rows.Add(row);
                row[SpaceKind.Build].Why = why(new KnownBuild { Name = row.Name, Dir = dir, Exe = "" }, dir); if (row[SpaceKind.Build].Why == null) row[SpaceKind.Build].Paths.Add(dir);
            }
            BuildSpace Of(string build)
            {
                var row = known.FirstOrDefault(x => x.Builds.Any(k => k.Is(build)) || string.Equals(Path.GetFileName(x.Row.Folder), build, StringComparison.OrdinalIgnoreCase)).Row ?? rows.FirstOrDefault(r => string.Equals(Path.GetFileName(r.Folder), build, StringComparison.OrdinalIgnoreCase) || r.Folder == "" && string.Equals(r.Name, U.PrettyFull(build), StringComparison.OrdinalIgnoreCase));
                if (row == null) rows.Add(row = new BuildSpace { Name = U.PrettyFull(build), Said = "no longer in the Lab" }); return row;
            }
            // (a deleted build leaves its shaders behind)
            foreach (var dir in SubDirs(Lab.Cache).Where(d => !caches.ContainsKey(d) && !NotBuilds.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase) && (HasShaders(d) || Directory.Exists(Path.Combine(Lab.Export, Path.GetFileName(d))))))
                Of(Path.GetFileName(dir))[SpaceKind.Shaders].Paths.Add(dir);
            // (only films the Lab made: a video from elsewhere is the person's)
            foreach (var v in RunVideo.All().Values.Where(v => !string.IsNullOrEmpty(v.Build) && Paths.In(v.File, Film.Folder)).GroupBy(v => v.File, StringComparer.OrdinalIgnoreCase).Select(g => g.First())) Of(v.Build)[SpaceKind.Videos].Paths.Add(v.File);
            foreach (var d in KeptDownloads.All()) Of(d.Build)[SpaceKind.Download].Paths.Add(d.Dir);
            foreach (var row in rows.Where(r => r.Folder != "" && Paths.In(r.Folder, Lab.Builds) && new[] { Path.GetRelativePath(Lab.Builds, r.Folder), U.BuildName(r.Folder) }.Any(CleanupRules.ProtectedBuild))) foreach (var kind in new[] { SpaceKind.Build, SpaceKind.Shaders }) row[kind].Why = "It is protected (.ltl-keep)";
            return rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
