// The .dll files a Windows program can't start without, read from the program itself (its import table), and which of them are nowhere on this
// PC: a build unpacked by half, or one that needs a runtime of Microsoft's, only said so in a box of Windows' own, or closed without a word.
// Careful on purpose: a file that lies anywhere in the build's folder counts as there, because its launcher may point the program at it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Text;

namespace Ltl
{
    static class NeedsFiles
    {
        // The names in the program's import table; none when it is no Windows program or can't be read.
        internal static List<string> Of(string exe)
        {
            var all = new List<string>();
            try
            {
                using var f = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var pe = new PEReader(f, PEStreamOptions.LeaveOpen); var h = pe.PEHeaders; var table = h.PEHeader?.ImportTableDirectory; if (table == null || table.Value.Size == 0) return all;
                byte[] At(int rva, int count) { if (rva <= 0 || !h.TryGetDirectoryOffset(new DirectoryEntry(rva, 1), out int at)) return null; f.Position = at; var b = new byte[count]; int n = f.ReadAtLeast(b, count, false); return b.AsSpan(0, n).ToArray(); }
                for (int i = 0; i < 1000; i++)   // (20 bytes each, the name's place at 12; one of zeros is the end)
                {
                    var d = At(table.Value.RelativeVirtualAddress + i * 20, 20); if (d == null || d.Length < 20) break; int name = BitConverter.ToInt32(d, 12); if (name == 0) break;
                    var s = At(name, 260); int end = s == null ? -1 : Array.IndexOf(s, (byte)0); if (end > 0) all.Add(Encoding.ASCII.GetString(s, 0, end));
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is BadImageFormatException || e is ArgumentException || e is InvalidOperationException) { return new List<string>(); }
            return all;
        }
        // Part of Windows by another name, or put beside the game by the Lab itself (Toolchain.PlaceVcRuntime).
        static bool NoFile(string dll) => dll.StartsWith("api-ms-", StringComparison.OrdinalIgnoreCase) || dll.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase)
            || new[] { "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll" }.Contains(dll, StringComparer.OrdinalIgnoreCase);
        // In words, or null: nothing is missing. folders: where Windows looks besides the program's own folder.
        internal static string Lacks(string exe, IEnumerable<string> folders)
        {
            var dir = Path.GetDirectoryName(exe); var gone = Of(exe).Where(d => !NoFile(d)).Distinct(StringComparer.OrdinalIgnoreCase).Where(d => !folders.Prepend(dir).Any(f => There(f, d))).ToList(); if (gone.Count == 0) return null;
            var top = BuildIds.HomeOf(dir); gone = gone.Where(d => !Within(top, d)).ToList(); if (gone.Count == 0) return null;
            return $"{(gone.Count == 1 ? "a file it needs is" : "files it needs are")} not on this PC: {string.Join(", ", gone.Take(5))}{(gone.Count > 5 ? $" and {gone.Count - 5} more" : "")}. Unpack the build's whole download again, or look in its readme for what else it needs";
        }
        static bool There(string folder, string file) { try { return !string.IsNullOrWhiteSpace(folder) && File.Exists(Path.Combine(folder.Trim().Trim('"'), file)); } catch (ArgumentException) { return false; } }
        static bool Within(string top, string file)
        {
            try { return top != null && Directory.EnumerateFiles(top, file, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive }).Any(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return true; }   // (can't tell: nothing is said)
        }
    }
}
