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
            File.Copy(source, destination, false);
            try { File.AppendAllText(journal, record + Environment.NewLine); }
            catch
            {
                Remove(record);
                throw;
            }
        }

        internal static bool Remove(string record)
        {
            int split = record.IndexOf('|');
            var path = record.Substring(split + 1);
            if (!File.Exists(path)) return true;
            CleanupPlan.CheckPath(path);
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
