// Paths, the same on every system. A path of this PC has its own separator (\ on Windows, / on Linux); a path read from a
// result may be another PC's, with the other one.
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class Paths
    {
        public static readonly string Sep = Path.DirectorySeparatorChar.ToString();
        static readonly char other = Path.DirectorySeparatorChar == '\\' ? '/' : '\\';

        // What no file name may have on Windows: names made on Linux keep to it too, so that results can go from one to the other.
        public static readonly char[] NotInNames = Enumerable.Range(0, 32).Select(i => (char)i).Concat("\"<>|:*?\\/").ToArray();

        // A path as this system writes it: every \ and / as its own separator.
        public static string Local(string path) => path.Replace(other, Path.DirectorySeparatorChar);
        // The drive a folder is on: "E:\", or where Linux has its disk ("/mnt/games", "/").
        public static string Drive(string folder)
        {
            if (string.IsNullOrEmpty(folder) || Path.DirectorySeparatorChar == '\\') return Path.GetPathRoot(folder);
            var at = Folder(Path.GetFullPath(folder)); return DriveInfo.GetDrives().Select(d => d.Name).Where(d => at.StartsWith(Folder(d))).OrderByDescending(d => d.Length).FirstOrDefault();
        }
        // Without its last separator, and with exactly one.
        public static string Bare(string dir) => (dir ?? "").TrimEnd(Path.DirectorySeparatorChar);
        public static string Folder(string dir) => Bare(dir) + Sep;
        // Whether inside is folder itself or somewhere in it.
        public static bool In(string inside, string folder) => Folder(inside).StartsWith(Folder(folder), StringComparison.OrdinalIgnoreCase);
        // Whether part, written with \ ("\\target\\"), is anywhere in the path, whichever separator the path has.
        public static bool Has(string path, string part) => path.Replace('/', '\\').IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        // The part of a file's path inside a folder it is in, with its first separator ("/src/main.rs"): what is looked for in it is not found in the folders above.
        public static string Inside(string folder, string file) => file.Substring(Bare(folder).Length);
        // The folder a build's source is in, from the one its program was built into (<tree>\target\release).
        public static string OutOfTarget(string dir) => Regex.Replace(dir ?? "", @"[\\/]target[\\/](release|debug)$", "");
    }
}
