// A build is its program's folder with all that is in it: read for its settings, watched, and deleted whole. So a program that lies
// loose among a person's other files (in Downloads, on the desktop, at the top of a drive) is not added before it has a folder of
// its own (Max, 23 Dec 2026). The folders are the ones the system says (IDesktop.PersonFolders): they may be moved to another drive
// or have other names, and a folder that is only called "Downloads" is any folder. Used where a build is added, and by Delete build.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    internal static class OwnFolder
    {
        // Why this folder is not one build's own ("your Downloads folder"); null: it may be one.
        internal static string Shared(string folder) => Shared(folder, Os.Desktop.PersonFolders());
        internal static string Shared(string folder, IEnumerable<(string Dir, string Name)> persons)
        {
            if (string.IsNullOrWhiteSpace(folder)) return null;
            var full = Path.GetFullPath(folder); if (Path.GetDirectoryName(full) == null || Path.GetPathRoot(full) == full) return Top(full);
            var here = Names(full);
            foreach (var p in persons) if (Names(p.Dir).Any(here.Contains)) return p.Name;
            return null;
        }
        static string Top(string root) => Os.Name == "Windows" ? "the top of the drive " + root : "the top of the system's own drive";
        // (a folder by its path, and by where it leads when it is a link: Downloads on another disk)
        static HashSet<string> Names(string dir)
        {
            var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Paths.Bare(dir) };
            try { if (new DirectoryInfo(dir).ResolveLinkTarget(true) is { } to) all.Add(Paths.Bare(to.FullName)); } catch (Exception) { }
            return all;
        }

        // Why a program, or a picked folder, is not added as a build; null: it is.
        internal static string Refuse(string folder, bool program) => Refuse(folder, program, Os.Desktop.PersonFolders());
        internal static string Refuse(string folder, bool program, IEnumerable<(string Dir, string Name)> persons)
        {
            if (Shared(folder, persons) is not string where) return null;
            return (program ? $"This program lies loose in {where}, among other files." : $"This is {where}, not a build's own folder.")
                + " The Test Lab takes a build's whole folder as the build. Put the build with its files in a folder of its own first, then add that one.";
        }
        // The same for a queued test that names the build itself. A build that was added before this was asked stays usable.
        internal static string RefuseNew(string folder, bool program) => Refuse(folder, program) is string no && !Data.KnownBuilds().Any(b => string.Equals(Paths.Bare(b.Dir), Paths.Bare(Path.GetFullPath(folder)), StringComparison.OrdinalIgnoreCase)) ? no : null;
        internal static string RefuseNew(List<string> lines) => U.Key(lines, "REPO") is { Length: > 0 } repo && Path.IsPathFullyQualified(repo) ? RefuseNew(repo, U.Key(lines, "EXE") != null) : null;
    }
}
