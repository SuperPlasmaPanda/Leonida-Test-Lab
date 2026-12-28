// The file a build came as (a release's .zip, a packed file on this PC, its source code), kept in Data\Kept downloads when the build is
// added, so that it can be put back when its page is gone. One folder each: the file under its own name, and kept.txt with where it came
// from. Never sent anywhere. Never deleted by the Lab itself: what is here may exist nowhere else. When the limit is reached, a new one is
// not kept, and Settings says so.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    internal sealed class KeptDownload
    {
        public string Dir, File, Build, Link = "", Commit = ""; public long Bytes; public DateTime When; public bool Compile;
        // As the lists name it: the build, the day, the size.
        public string Shown => $"{U.PrettyFull(Build)}   {When.ToString("d MMM yyyy", U.Inv)}, {KeptDownloads.Size(Bytes)}";
    }

    internal static class KeptDownloads
    {
        public const int FreeGb = 10;   // (left free on the drive: a warm-up needs its own room there, DiskRoom.StartGb)
        const string Note = "kept.txt";
        internal static string FolderForChecks;
        public static string Folder => FolderForChecks ?? Path.Combine(Lab.Data, "Kept downloads");
        public static bool On => Lab.Get("KeepDownloads", "1") != "0";
        public static int LimitGb => Lab.GetInt("KeepDownloadsGB", 20, 1, 2000);
        static string WhyNot => Path.Combine(Folder, "last-one-not-kept.txt");

        public static List<KeptDownload> All()
        {
            var all = new List<KeptDownload>(); if (!Directory.Exists(Folder)) return all;
            foreach (var dir in Directory.GetDirectories(Folder)) try { if (Read(dir) is { } k) all.Add(k); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }
            return all.OrderByDescending(k => k.When).ToList();
        }
        static KeptDownload Read(string dir)
        {
            var lines = U.Lines(Path.Combine(dir, Note)); string Of(string key) => lines.FirstOrDefault(l => l.StartsWith(key + ": "))?.Substring(key.Length + 2).Trim() ?? "";
            var file = new FileInfo(Path.Combine(dir, Path.GetFileName(Of("file")))); if (Of("file") == "" || !file.Exists) return null;
            return new KeptDownload { Dir = dir, File = file.FullName, Bytes = file.Length, Build = Of("build"), Link = Of("link"), Commit = Of("commit"), Compile = Of("compile") == "1", When = DateTime.TryParse(Of("kept"), U.Inv, System.Globalization.DateTimeStyles.None, out var at) ? at : file.LastWriteTime };
        }
        // The kept download this file is; null: it is another file, or a link.
        public static KeptDownload Of(string file)
        {
            if (string.IsNullOrEmpty(file) || !Path.IsPathFullyQualified(file) || !Paths.In(file, Folder)) return null;
            file = Path.GetFullPath(file); return All().FirstOrDefault(k => k.File.Equals(file, StringComparison.OrdinalIgnoreCase));
        }
        public static long Used() => All().Sum(k => k.Bytes);
        public static string Size(long bytes) => bytes >= 1L << 30 ? U.F(bytes / 1073741824.0, "0.0") + " GB" : U.F(Math.Ceiling(bytes / 1048576.0), "0") + " MB";
        // For Settings: how many, how much, and why the last one was not kept.
        public static string Status()
        {
            var all = All(); var why = U.Read(WhyNot).Trim();
            return (all.Count == 0 ? "None kept yet." : $"{all.Count} kept, {Size(all.Sum(k => k.Bytes))} of {LimitGb} GB.") + (why == "" ? "" : " The last one was not kept: " + why);
        }

        // Why a file of this size is not kept; null: there is room.
        static string NoRoom(long bytes)
        {
            if (Used() + bytes > (long)LimitGb << 30) return $"the kept downloads would be over their limit of {LimitGb} GB";
            if (FolderForChecks != null) return null;   // (a check may not depend on how full this PC's drive is: GitHub's is nearly so after the builds)
            return DiskRoom.Short(new[] { Folder }, FreeGb + (int)((bytes + (1L << 30) - 1) >> 30)) != null ? $"less than {FreeGb} GB would stay free on the drive" : null;
        }

        // Keeps a build's file. move: the file is the Lab's own copy and may go. Whatever goes wrong here, the build itself is added.
        public static void Keep(string file, bool move, string name, string build, string link, string commit, bool compile, Action<string> say)
        {
            if (!On) return;
            string part = null;
            try
            {
                long bytes = new FileInfo(file).Length;
                if (All().Any(k => Same(k, file, bytes, link, commit))) return;
                Directory.CreateDirectory(Folder);
                foreach (var left in Directory.GetDirectories(Folder, "_part-*")) Directory.Delete(left, true);   // (the Lab was closed in the middle of one)
                if (NoRoom(bytes) is { } no) { Refused(build, no, say); return; }
                part = Path.Combine(Folder, "_part-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(part);
                name = string.Concat((name ?? "").Split(Paths.NotInNames)).Trim(' ', '.'); if (name == "" || name.Equals(Note, StringComparison.OrdinalIgnoreCase)) name = "download.zip";
                if (move) File.Move(file, Path.Combine(part, name)); else File.Copy(file, Path.Combine(part, name));
                U.Write(Path.Combine(part, Note), $"build: {build}\r\nfile: {name}\r\nlink: {link}\r\ncommit: {commit}\r\nkept: {DateTime.Now:s}\r\ncompile: {(compile ? 1 : 0)}\r\n");
                Directory.Move(part, Path.Combine(Folder, Data.FreeName(build, n => Directory.Exists(Path.Combine(Folder, n)))));
                File.Delete(WhyNot); say($"kept the download of {build} ({Size(bytes)}), to put the build back later");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                if (part != null) try { if (Directory.Exists(part)) Directory.Delete(part, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                Refused(build, e.Message, say);
            }
        }
        // (a commit names all that is in it: the .zip the Lab makes of one is never twice the same file)
        static bool Same(KeptDownload k, string file, long bytes, string link, string commit) => commit != "" && k.Commit == commit && k.Link == link || k.Bytes == bytes && StagedFile.Hash(k.File) == StagedFile.Hash(file);
        static void Refused(string build, string why, Action<string> say)
        {
            say($"the download of {build} was not kept: {why}");
            try { U.Write(WhyNot, $"{build}, because {why}."); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }

        // Source code that came with Git, or with other projects inside it, is no single file: a .zip of all of it is made. null: not kept.
        public static string Pack(string tree, string into, string build, Action<string> say)
        {
            if (!On) return null;
            try
            {
                // (at most as big as what goes in)
                if (NoRoom(new DirectoryInfo(tree).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)) is { } no) { Directory.CreateDirectory(Folder); Refused(build, no, say); return null; }
                ZipFile.CreateFromDirectory(tree, into, CompressionLevel.Fastest, false); return into;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Refused(build, e.Message, say); return null; }
        }

        // The file's name as its link has it; a link that names no file (a commit's source code) gives the build's name.
        public static string NameOf(string from, string build, BuildFile.Kind kind)
        {
            var name = ""; try { name = Path.IsPathFullyQualified(from) ? Path.GetFileName(from) : Path.GetFileName(Uri.UnescapeDataString(new Uri(from).AbsolutePath)); } catch (UriFormatException e) { Diagnostics.Skipped(e); }
            return BuildFile.IsFile(name) ? name : build + (kind == BuildFile.Kind.TarGz ? ".tar.gz" : kind == BuildFile.Kind.Tar ? ".tar" : kind == BuildFile.Kind.AppImage ? ".AppImage" : ".zip");
        }
    }
}
