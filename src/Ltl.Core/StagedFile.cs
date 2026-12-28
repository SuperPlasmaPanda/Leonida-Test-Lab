using System;
using System.IO;
using System.Security.Cryptography;

namespace Ltl
{
    internal static class StagedFile
    {
        internal static string Hash(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        internal static void Copy(string source, string destination, string journal)
        {
            var record = Hash(source) + "|" + Path.GetFullPath(destination);
            if (File.Exists(destination)) throw new IOException("There already: " + destination);   // (never on the list: it is not the Lab's)
            // (on the list first: a Lab that is ended in between leaves no file nobody knows of. One that never came is passed over by Remove)
            File.AppendAllText(journal, record + Environment.NewLine);
            try { File.Copy(source, destination, false); }
            catch { if (File.Exists(destination) && new FileInfo(destination).Length < new FileInfo(source).Length) File.Delete(destination); throw; }   // (half of it, on a full disk)
        }

        internal static bool Remove(string record)
        {
            int split = record.IndexOf('|');
            var path = record.Substring(split + 1);
            if (!File.Exists(path)) return true;
            // (the file itself no link; a build that lies under one is as good as any. What is not ours is told by its contents, below)
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked path skipped: " + path);
            if (split < 0)
            {
                // Older journals only stored paths. Require a match with a known Lab source.
                var name = Path.GetFileName(path);
                var hash = Hash(path);
                var route = Path.Combine(Lab.Tools, "RouteBench");
                var sources = name.Equals("xinput1_4.dll", StringComparison.OrdinalIgnoreCase)
                    ? new[] { Path.Combine(Lab.AppDir, name), Path.Combine(route, "ltl-route-bench.dll"), Path.Combine(RouteBench.Shipped, "ltl-route-bench.dll") }
                    : new[] { Path.Combine(route, name), Path.Combine(Lab.Tools, "Microsoft C++ runtime", name) };
                if (!Array.Exists(sources, source => File.Exists(source) && Hash(source) == hash)) return false;
            }
            else if (split != 64 || Hash(path) != record.Substring(0, split)) return false;
            File.Delete(path);
            return true;
        }
    }
}
