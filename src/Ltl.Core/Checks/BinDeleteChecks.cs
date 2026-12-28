// Regression checks for Delete build (BinDelete.cs): what the Recycle Bin does not take is deleted only after a yes to exactly
// that, and a no leaves every file. Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class BinDeleteChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
        // A folder as a build made from source has: with a read-only file deep in it, as git keeps them.
        internal static string Folder(string under)
        {
            var dir = Path.Combine(under, "ltl-delete-" + Guid.NewGuid().ToString("N")); var deep = Path.Combine(dir, ".git", "objects"); Directory.CreateDirectory(deep);
            File.WriteAllText(Path.Combine(dir, "game.exe"), "game"); var kept = Path.Combine(deep, "ab"); File.WriteAllText(kept, "kept"); File.SetAttributes(kept, FileAttributes.ReadOnly); return dir;
        }
        internal static bool Whole(string dir) => File.Exists(Path.Combine(dir, "game.exe")) && File.Exists(Path.Combine(dir, ".git", "objects", "ab"));
        internal static void Clear(string dir) { if (Directory.Exists(dir)) BinDelete.ForGood(dir); }

        internal static void Run(Action<string, Action> step)
        {
            step("Delete build: the person is asked before a folder is gone for good, and No leaves every file of it", () =>
            {
                // before: the bin's settings say no; move: the bin says no as it is moved there
                foreach (var (before, move, answers, asked, end) in new (string, string, bool[], string, Deleted)[]
                {
                    (null, null, new[] { false }, "bin", Deleted.No), (null, null, new[] { true }, "bin", Deleted.InBin),
                    ("too big", null, new[] { false }, "too big", Deleted.No), ("too big", null, new[] { true }, "too big", Deleted.ForGood),
                    (null, "no bin", new[] { true, false }, "bin, no bin", Deleted.No), (null, "no bin", new[] { true, true }, "bin, no bin", Deleted.ForGood)
                })
                {
                    var dir = Folder(Path.GetTempPath()); var questions = new List<string>(); int moved = 0;
                    try
                    {
                        var got = BinDelete.Run(dir, () => before, () => { moved++; return move; }, why => { questions.Add(why ?? "bin"); return answers[questions.Count - 1]; }, BinDelete.ForGood);
                        var at = $"{before ?? "-"}, {move ?? "-"}, {string.Join(" ", answers)}: "; Must(got == end && string.Join(", ", questions) == asked, at + got + " after " + string.Join(", ", questions));
                        Must(end == Deleted.ForGood ? !Directory.Exists(dir) : Whole(dir), at + "the folder is " + (Directory.Exists(dir) ? "there" : "gone")); Must(moved == (before == null && answers[0] ? 1 : 0), at + "moved " + moved + " times");
                        Must(Directory.GetDirectories(Path.GetDirectoryName(dir), Path.GetFileName(dir) + "-deleting*").Length == 0, at + "a part is left");
                    }
                    finally { Clear(dir); }
                }
                var stays = Folder(Path.GetTempPath());
                try { Must(BinDelete.Run(stays, () => null, () => throw new OperationCanceledException(), why => why == null, BinDelete.ForGood) == Deleted.No && Whole(stays), "No to the system's own question"); }
                finally { Clear(stays); }
            });
            step("Delete build: what the bin's size and settings say, and what its answer means", () =>
            {
                const long GB = 1L << 30;
                Must(BinDelete.Refuses(20 * GB, 50 * 1024, false, false) == null && BinDelete.Refuses(20 * GB, null, false, false) == null, "a folder that fits, or a size that is not told");
                Must(BinDelete.Refuses(20 * GB, 10 * 1024, false, false)?.Contains("10 GB") == true && BinDelete.Refuses(2, null, true, false) != null && BinDelete.Refuses(2, 0, false, false) != null && BinDelete.Refuses(2, 999, false, true) != null, "too big, or turned off");
                string after(bool noBin = false, bool inside = false, bool inBin = false, int error = 0, bool stopped = false, bool there = true) { try { return BinDelete.After(noBin, inside, inBin, error, stopped, there) ?? "in the bin"; } catch (OperationCanceledException) { return "no"; } catch (IOException) { return "error"; } }
                int abort = unchecked((int)0x80004004), used = unchecked((int)0x80270020);
                Must(after(inBin: true, there: false) == "in the bin", "in the bin"); Must(after(noBin: true, error: abort, stopped: true).Contains("no Recycle Bin"), "a drive with no bin"); Must(after(inside: true, error: abort, stopped: true).Contains("whole"), "too big for the bin");
                Must(after(there: false).Contains("for good"), "deleted by Windows after its own question"); Must(after(stopped: true) == "no" && after(error: abort) == "no", "No to Windows' question"); Must(after(error: used, stopped: true) == "error" && after() == "error", "not moved, and no reason to delete it");
            });
        }
    }
}
