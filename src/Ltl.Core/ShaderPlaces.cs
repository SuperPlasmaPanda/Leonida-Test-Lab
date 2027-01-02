// Where shaders for a build can be on this PC already, besides its own cache folder in the Lab (Max, 30 Dec 2026: "We should be reusing
// shaders anywhere they are"). These folders are only read. TakeOver.cs copies from them.
//   Own       the build's: made when the person started it without the Lab
//   Shared    the person's own folder that builds of its family use without the Lab
//   InLab     in a build's cache folder in the Lab, also under another name than the Lab's own
//   Left      in the Lab's cache, of another version that is no longer in the Lab
// Not looked for: the finished code the driver and Windows keep (DXCache, D3DSCache). The driver finds it again by itself: seen with Vodka Continued
// 1.1.4 on an RTX 5070 Ti, 30 Dec 2026, where a copy in a new folder looked its 91,391 shaders over in 28 s; making them took 13 minutes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class ShaderPlaces
    {
        // Dir: the folder; Into: what it is called below a build's cache folder in the Lab; Of: whose, null for the build's own.
        internal sealed record Place(string Dir, string Into, string Of = null);

        // The person's folder for what programs can make again. (Another one in the checks.)
        internal static string Local = OperatingSystem.IsWindows() ? (Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } set ? set : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
            : Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");

        static string Word(Engine kind) => string.IsNullOrEmpty(kind.Env) ? "victory" : kind.Env.TrimEnd('_').ToLowerInvariant();
        static string Into(Engine kind) => kind.OwnProgram ? "hustler" : Word(kind);
        static bool Pipelines(string cache) => Directory.Exists(Path.Combine(cache, "pipelines", "pc"));

        internal static IEnumerable<Place> Own(KnownBuild k)
        {
            // Beside the program or one folder up, or where its start file, its launcher or the person's Play settings say. (A build of another kind
            // finds a `cache` beside its program by itself, also in the Lab.)
            var kind = Engine.OfExe(k.Exe) ?? Engine.Victory; var bin = Path.GetDirectoryName(k.Exe); var up = Path.GetDirectoryName(bin); var dirs = new List<string>(); if (up != null && SettingsStudy.IsEveryones(up)) up = null;
            if (PlaySets.Of(k.Name).TryGetValue(kind.Env + "CACHE_DIR", out var said)) dirs.Add(said);
            foreach (var dir in new[] { bin, up }.Where(d => d != null)) dirs.AddRange(Named(dir, kind.Env));
            dirs.AddRange(InMenu(kind));
            if (kind.OwnProgram) { dirs.Add(Path.Combine(bin, "cache")); if (up != null) dirs.Add(Path.Combine(up, "cache")); }
            try { if (LauncherSettings.Folders(SetUp.MadeFrom(k.Exe) ?? k.Exe, true)?.Cache is string its) { if (kind.OwnProgram) dirs.Add(Path.Combine(its, "native", "cache")); dirs.Add(its); } } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Text.Json.JsonException || e is ArgumentException) { Diagnostics.Skipped(e); }
            return dirs.Where(d => !string.IsNullOrEmpty(d) && Path.IsPathFullyQualified(d) && !Paths.In(d, Lab.Cache)).Distinct(StringComparer.OrdinalIgnoreCase).Where(d => kind.OwnProgram ? Pipelines(d) : Directory.Exists(d))
                .Select(d => new Place(d, kind.OwnProgram ? Into(kind) : Path.Combine(Into(kind), "cache")));
        }
        // The one picked in the build's own menu, which it keeps in folders.txt in the person's folder (Darner's folders.rs): the shader folder, or the
        // folder for all it has, with the shaders in `cache-next`.
        static IEnumerable<string> InMenu(Engine kind)
        {
            if (string.IsNullOrEmpty(kind.Env)) return Enumerable.Empty<string>();
            try
            {
                var file = Path.Combine(Local, Word(kind), "folders.txt"); if (!File.Exists(file)) return Enumerable.Empty<string>();
                string of(string name) => U.Lines(file).Where(l => l.TrimStart().StartsWith(kind.Env + name + "=", StringComparison.Ordinal)).Select(l => l.Substring(l.IndexOf('=') + 1).Trim()).LastOrDefault();
                return new[] { of("CACHE_DIR"), of("HOME") is { Length: > 0 } home ? Path.Combine(home, "cache-next") : null }.Where(d => !string.IsNullOrEmpty(d)).ToList();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); return Enumerable.Empty<string>(); }
        }
        // In a folder the person picked (another copy of the build, or its shader folder): every set of this kind of build, only the shaders of it.
        // (A folder is known by what the builds call it and have in it: other programs have a folder `shaders` too.)
        internal static IEnumerable<Place> Picked(KnownBuild k, string folder)
        {
            var kind = Engine.OfExe(k.Exe) ?? Engine.Victory; var all = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var d in Directory.EnumerateDirectories(folder, "*", all).Prepend(folder))
                if (kind.OwnProgram) { if (Directory.Exists(Path.Combine(d, "pc")) && U.Leaf(d).Equals("pipelines", StringComparison.OrdinalIgnoreCase)) yield return new Place(d, Path.Combine(Into(kind), "pipelines")); }
                else if (U.Leaf(d).StartsWith("cache", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(d, "shaders"))) yield return new Place(d, Path.Combine(Into(kind), "cache"));
        }
        // The folders a start file beside the build names for its shaders (Hustler 5's START.cmd: %LOCALAPPDATA%\Hustler\cache).
        static IEnumerable<string> Named(string dir, string env)
        {
            if (string.IsNullOrEmpty(env)) return Enumerable.Empty<string>();
            try
            {
                return Directory.GetFiles(dir).Where(f => Regex.IsMatch(f, @"\.(cmd|bat|ps1|sh)$", RegexOptions.IgnoreCase) && new FileInfo(f).Length < 1 << 20).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .SelectMany(f => LauncherText.Read(f, Regex.Escape(env)).Lines).Where(l => l.StartsWith(env + "CACHE_DIR=", StringComparison.OrdinalIgnoreCase)).Select(l => Paths.Local(l.Substring(l.IndexOf('=') + 1).Trim('"'))).ToList();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); return Enumerable.Empty<string>(); }
        }
        // The person's folder where the program keeps them when nobody names another: what it would use itself if it were started without the Lab.
        // Builds of one family share it, so some in it may be of another one. That does no harm: the game looks each shader up by what it is made
        // of, for this card and driver, makes what is missing, and leaves the rest alone (render/compiled.rs of LarpSandwich, Vodka Continued).
        // TakeOver.Find weighs it against another version's in the Lab.
        internal static IEnumerable<Place> Shared(KnownBuild k)
        {
            var kind = Engine.OfExe(k.Exe) ?? Engine.Victory; var word = Word(kind);
            if (!kind.OwnProgram) return new[] { new Place(Path.Combine(Local, word), Into(kind)) }.Where(p => Directory.Exists(p.Dir));
            // (only the shaders: builds of the other kinds have their own things in that folder too)
            return new[] { word, word.Replace('_', '-'), Path.GetFileNameWithoutExtension(k.Exe) }.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(w => new[] { "cache", "cache-next" }.Select(c => Path.Combine(Local, w, c)))
                .Where(Pipelines).Select(d => new Place(Path.Combine(d, "pipelines"), Path.Combine(Into(kind), "pipelines")));
        }

        // The sets in a cache folder of the Lab's. Hustler's kind is told by name which folder to use, so besides the Lab's there can be a finished one a test
        // of another tool made, under a name that one chose (Tequila 0.8.1, 30 Dec 2026: 114,855 in `cache`, 259 in `hustler`).
        internal static IEnumerable<Place> InLab(KnownBuild k, string cache, string of)
        {
            var kind = Engine.OfExe(k.Exe) ?? Engine.Victory; var its = new Place(Path.Combine(cache, Into(kind)), Into(kind), of);
            if (kind.OwnProgram ? Pipelines(its.Dir) : Directory.Exists(its.Dir)) yield return its;
            if (kind.OwnProgram && Directory.Exists(cache)) foreach (var p in Picked(k, cache)) if (!Paths.In(p.Dir, its.Dir)) yield return p with { Of = of };
        }

        // known: every build in the Lab. The same rule for "a version of it" as for one that is there (TakeOver.Versions): the name before the number.
        internal static IEnumerable<Place> Left(KnownBuild k, IEnumerable<KnownBuild> known)
        {
            if (!Directory.Exists(Lab.Cache) || BuildVersion.Of(k.Name) is not { } its) return Enumerable.Empty<Place>();
            var theirs = known.Append(k).Select(b => U.Leaf(GameStart.CacheOf(b, make: false))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Directory.GetDirectories(Lab.Cache).Where(d => !theirs.Contains(U.Leaf(d)) && BuildVersion.Of(U.Leaf(d))?.Item1 == its.Item1)
                .SelectMany(d => InLab(k, d, U.Leaf(d)));
        }
    }
}
