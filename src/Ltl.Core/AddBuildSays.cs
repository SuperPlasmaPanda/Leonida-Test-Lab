// What "Add a build" says under its box before anything is downloaded: what the link, folder or program is, its version, and whether it is
// on this PC already. Told from the words alone and a look at the disk: no site is asked.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class AddBuildSays
    {
        // "" while there is nothing to say (an empty box, a half typed link or path).
        internal static string Of(string typed, IEnumerable<KnownBuild> here)
        {
            var p = (typed ?? "").Trim('"', ' '); var kind = Kind(p); if (kind == null) return "";
            if (KeptDownloads.Of(p) is { } kept) kind = $"The download kept on {kept.When.ToString("d MMM yyyy", U.Inv)}";
            var name = Data.NameFrom(p); var shown = U.Pretty(name); var on = Here(p, name, here);
            return $"{kind}: {shown[0]}{(shown[1] == "" ? "" : " " + shown[1])}." + (on == null ? "" : $" It is already on this PC, as {on}.");
        }
        // A download is kept in a folder of the name typed for it, and that name is all its results know of its version (a file called
        // vodka-win64.zip has none): without one the board refuses them. "": nothing to say.
        internal static string NoVersion(string typed, string name)
        {
            var p = (typed ?? "").Trim('"', ' '); name = Data.Clean(name); if (name == "" || Kind(p) == null || !(p.Contains("://") || File.Exists(p) && BuildFile.Packed(p))) return "";
            return Community.VersionIn(name) != "" ? "" : $"Its name has no version. Add it below, such as {name}-1.2.0, or its results can't go on the results website.";
        }
        static string Kind(string p)
        {
            if (Regex.IsMatch(p, "^https?://", RegexOptions.IgnoreCase))
            {
                var m = Regex.Match(p, @"^https?://([^/\s]+)/([^\s?#]+)", RegexOptions.IgnoreCase); if (!m.Success) return null;
                var parts = m.Groups[2].Value.Trim('/').Split('/'); string site = m.Groups[1].Value.Equals("github.com", StringComparison.OrdinalIgnoreCase) ? " on GitHub" : " on " + m.Groups[1].Value;
                if (BuildFile.IsFile(parts[^1])) return "A download";
                if (parts.Length < 2) return null;
                if (parts.Length > 2 && parts[2] == "releases") return parts.Length > 4 && parts[3] == "tag" ? "A release" + site : "The newest release" + site;
                if (parts.Length > 3 && (parts[2] == "tree" || (parts[2] == "src" && parts[3] == "branch"))) return "A branch with source code" + site;
                return parts.Length == 2 && site == " on GitHub" ? "A project's source code on GitHub (its releases have a link of their own)" : parts.Length == 2 ? "A project's page" + site : "A link";
            }
            if (!Path.IsPathRooted(p)) return null;
            if (File.Exists(p)) return BuildFile.Packed(p) ? "A packed build" : Os.Processes.IsProgram(p) ? "A program" : null;
            return Directory.Exists(p) && Path.GetPathRoot(p) != p ? "A folder" : null;
        }
        // The build that has this folder or program, or the name a download would get.
        static string Here(string p, string name, IEnumerable<KnownBuild> here)
        {
            bool link = p.Contains("://") || KeptDownloads.Of(p) != null || (File.Exists(p) && BuildFile.Packed(p));
            var k = here.FirstOrDefault(b => link ? name.Equals(b.Folder ?? b.Name, StringComparison.OrdinalIgnoreCase) || name.Equals(b.Name, StringComparison.OrdinalIgnoreCase)
                : (b.Exe ?? "").Equals(p, StringComparison.OrdinalIgnoreCase) || (!string.IsNullOrEmpty(b.Dir) && Paths.Bare(b.Dir).Equals(Paths.Bare(p), StringComparison.OrdinalIgnoreCase)));
            return k == null ? null : (k.Title + " " + k.Version).Trim();
        }
    }
}
