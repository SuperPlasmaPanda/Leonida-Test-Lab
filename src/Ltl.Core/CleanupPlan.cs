using System.Linq;
using System;
using System.IO;
using System.Collections.Generic;


namespace Ltl
{
    // Snapshot the contents, not just the root. Never use recursive deletion on a
    // folder that could have acquired new files since the user saw its size.
    internal sealed class CleanupPlan
    {
        readonly Dictionary<string, (long size, long modified)> files =
            new Dictionary<string, (long, long)>();   // (by exact name: on Linux "readme" and "README" are two files, and one folder can hold both)
        readonly Dictionary<string, int> entryCounts = new Dictionary<string, int>();
        readonly List<string> dirs = new List<string>();
        internal long Bytes { get; private set; }

        internal static void CheckPath(string path)
        {
            // (as far as the Lab's own folders: that one of them, or a folder above, is a link is the person's choice of where they lie)
            var own = new[] { Lab.Root, Lab.Data, Lab.Results, Lab.Builds, Lab.Cache, Lab.Tools }.Where(d => !string.IsNullOrEmpty(d)).Select(d => Path.TrimEndingDirectorySeparator(Path.GetFullPath(d))).ToArray(); var asked = Path.GetFullPath(path);
            for (var p = asked; p != null && (p == asked || !own.Contains(p, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)); p = Path.GetDirectoryName(p))
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked path skipped: " + p);
        }

        internal CleanupPlan(string path, bool directory)
        {
            CheckPath(path);
            if (directory) Scan(new DirectoryInfo(path));
            else Add(new FileInfo(path));
        }

        void Add(FileInfo f)
        {
            files.Add(f.FullName, (f.Length, f.LastWriteTimeUtc.Ticks));
            Bytes += f.Length;
        }

        void Scan(DirectoryInfo dir)
        {
            int count = 0;
            foreach (var item in dir.EnumerateFileSystemInfos())
            {
                count++;
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked path skipped: " + item.FullName);
                if (item is DirectoryInfo child) Scan(child);
                else Add((FileInfo)item);
            }
            entryCounts.Add(dir.FullName, count);
            dirs.Add(dir.FullName);
        }

        internal void Delete()
        {
            // Validate before the first removal. If a new entry arrives later,
            // nonrecursive Directory.Delete leaves the containing folder intact.
            foreach (var dir in dirs)
            {
                CheckPath(dir);
                if (Directory.GetFileSystemEntries(dir).Length != entryCounts[dir])
                    throw new IOException("Folder changed since preview: " + dir);
                if (File.Exists(Path.Combine(dir, ".ltl-keep")))
                    throw new IOException("Protected folder: " + dir);
            }
            foreach (var pair in files)
            {
                var f = new FileInfo(pair.Key);
                if (dirs.Count == 0) CheckPath(pair.Key);
                if (!f.Exists || (f.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    f.Length != pair.Value.size || f.LastWriteTimeUtc.Ticks != pair.Value.modified)
                    throw new IOException("Changed since preview: " + pair.Key);
            }
            foreach (var path in files.Keys) { Writable(path); File.Delete(path); }
            foreach (var dir in dirs) { Writable(dir); Directory.Delete(dir, false); }
        }

        // Windows deletes nothing that is marked read-only, as every file git keeps (.git\objects) is: a build made from source
        // was left half deleted there.
        static void Writable(string path)
        {
            if (!OperatingSystem.IsWindows()) return;
            var marks = File.GetAttributes(path);
            if ((marks & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, marks & ~FileAttributes.ReadOnly);
        }
    }
}
