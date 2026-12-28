// Delete build: a folder goes to the Recycle Bin (Linux: the wastebasket), where it can be restored; one the bin does not take is
// deleted for good only after the person said yes to exactly that (Max, 23 Dec 2026). Windows deletes such a folder without a word
// otherwise. Whether the bin takes it is asked first (IDesktop.BinRefuses: its size and settings) and again by the move itself
// (IDesktop.ToBin), which leaves the folder as it was where the answer is no.
using System;
using System.IO;
using System.Linq;

namespace Ltl
{
    internal enum Deleted { No, InBin, ForGood }

    internal static class BinDelete
    {
        // ask(null): to the bin? ask(why): for good, because the bin does not take it? No to either leaves the folder untouched.
        internal static Deleted Run(string dir, Func<string> refuses, Func<string> toBin, Func<string, bool> ask, Action<string> forGood)
        {
            var why = refuses(); if (!ask(why)) return Deleted.No;
            if (why == null)
            {
                try { why = toBin(); } catch (OperationCanceledException) { return Deleted.No; }   // (No to Windows' own question)
                if (why == null) return Deleted.InBin;
                if (!Directory.Exists(dir)) return Deleted.ForGood;   // (yes to Windows' own question)
                if (!ask(why)) return Deleted.No;
            }
            forGood(dir); return Deleted.ForGood;
        }

        // The whole folder or nothing: renamed first, which Windows refuses while a program uses a file in it.
        internal static void ForGood(string dir)
        {
            dir = Paths.Bare(Path.GetFullPath(dir)); var going = dir + "-deleting"; for (int i = 2; Directory.Exists(going); i++) going = dir + "-deleting" + i;
            Directory.Move(dir, going);
            try
            {
                // (Windows deletes nothing that is marked read-only, as every file git keeps is; a link's own target is left alone)
                if (OperatingSystem.IsWindows())
                    foreach (var f in new DirectoryInfo(going).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
                        if ((f.Attributes & FileAttributes.ReadOnly) != 0) f.Attributes &= ~FileAttributes.ReadOnly;
                Directory.Delete(going, true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { throw new IOException(e.Message + "\n\nWhat is left of it is in " + going, e); }
        }

        // Windows' bin of a drive takes a folder up to its own size (in MB), and nothing where it is turned off, for the drive or by the PC's rules. null: nothing says no.
        internal static string Refuses(long bytes, long? binMb, bool off, bool never) => never ? "the Recycle Bin is turned off on this PC" : off || binMb == 0 ? "the Recycle Bin is turned off for its drive"
            : binMb is long mb && bytes > mb * 1048576 ? $"it is bigger than the Recycle Bin of its drive takes ({(mb < 1024 ? mb + " MB" : U.F(mb / 1024.0, "0.#") + " GB")})" : null;

        // What Windows' move to the bin came to. noBin: it was about to delete the folder itself for good, inside: something in it; both were stopped
        // before that. null: it is in the bin.
        internal static string After(bool noBin, bool inside, bool inBin, int error, bool stopped, bool there)
        {
            if (noBin) return "its drive has no Recycle Bin, or the bin is turned off";
            if (inside) return "the Recycle Bin does not take it whole: it is too big for it, or a program uses a file in it";
            if (inBin && !there) return null;
            if (!there) return "Windows deleted it for good";
            if (new[] { 0x80004004, 0x800704C7, 0x80270000 }.Contains(unchecked((uint)error)) || (error >= 0 && stopped)) throw new OperationCanceledException();
            throw new IOException("Windows did not move it to the Recycle Bin" + (error < 0 ? $" (0x{error:X8}). Is a program using a file in it?" : "."));
        }
    }
}
