// A test whose game closed by itself, froze or got stuck is run once more under the same name, and that run writes over the first one's
// files. What tells why the first one failed is kept beside the new report, in the run's own folder.
using System;
using System.IO;

namespace Ltl
{
    static class FirstTry
    {
        internal const string Folder = "first-try";
        const long Most = 32L << 20;   // (logs and tables; a recording of the graphics card is bigger, and tells nothing about a crash)

        // A report replaces the whole folder of its run: the first try's files go along into the new one.
        internal static void Carry(string from, string to)
        {
            try
            {
                var kept = new DirectoryInfo(Path.Combine(from, Folder)); if (!kept.Exists) return;
                Directory.CreateDirectory(Path.Combine(to, Folder));
                foreach (var f in kept.GetFiles()) f.CopyTo(Path.Combine(to, Folder, f.Name));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }
        }

        internal static void Keep(string label)
        {
            try
            {
                if (Report.RunDir(label) is not string dir) return;
                var to = Path.Combine(dir, Folder); if (Directory.Exists(to)) Directory.Delete(to, true);
                Directory.CreateDirectory(to);
                foreach (var f in new DirectoryInfo(dir).GetFiles())
                    // (no second run.json: it would be taken for a run of its own)
                    if (f.Length <= Most) f.CopyTo(Path.Combine(to, f.Name == "run.json" ? "first-run.json" : f.Name));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }   // (never keeps the second try from running)
        }
    }
}
