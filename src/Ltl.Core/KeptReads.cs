// The small text files of every run (its report, settings, status...), kept together in one file. A start reads the results of
// every run ever made, thousands of small files, and Windows takes 3 to 5 ms to open each one (a virus scanner looks at it first):
// 20 s for 2,300 runs (24 Dec 2026). Only the files' own words are kept, never what was worked out from them, so the results are
// made by the same code from the same words, and a rule that changes needs nothing here.
//   using (KeptReads.Start()) { ... }   U.Read on this thread takes a file under Results from the kept ones when its size and date
//                                       are still the same, else from the file itself, which is then kept for the next time
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    internal sealed class KeptReads : IDisposable
    {
        [ThreadStatic] static KeptReads now;
        internal static KeptReads Now => now;

        const string Kind = "LTL kept reads 1"; const int Largest = 512 * 1024;
        // (in a folder of its own: the window reads the results again when the date of Results\Internal itself changes)
        static string FileOf => Path.Combine(Lab.Results, "kept", "run-files.bin");

        sealed class Kept { public long Date, Size; public string Text; }
        readonly Dictionary<string, Kept> files = new Dictionary<string, Kept>(StringComparer.Ordinal);   // (by the path inside Results)
        readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        readonly KeptReads before; readonly string root; bool changed;
        string[] prefixes; internal string[] Prefixes => prefixes ??= Engine.Prefixes.ToArray();   // (Engine looks at a file's date each time it is asked: once for a whole read, not for every setting of every run)
        public int Opened { get; private set; }   // (files read from the disk)
        public int Unchanged { get; private set; }   // (files taken from the kept ones)

        internal static KeptReads Start() => new KeptReads();
        KeptReads()
        {
            before = now; root = Lab.Export.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            try { Load(); } catch (Exception e) { files.Clear(); changed = true; Diagnostics.Skipped(e); }   // (damaged, or of another version: everything is read from the files again)
            now = this;
        }

        // A file's text as U.Read gives it. read: opens the file itself.
        internal string Read(string path, Func<string, string> read)
        {
            if (!path.StartsWith(root, StringComparison.Ordinal)) return read(path);
            var file = new FileInfo(path); if (!file.Exists) return "";
            // (its date and size from before it is read: written meanwhile, it has another date the next time)
            var key = path.Substring(root.Length); long date = file.LastWriteTimeUtc.Ticks, size = file.Length;
            if (files.TryGetValue(key, out var k) && k.Date == date && k.Size == size) { seen.Add(key); Unchanged++; return k.Text; }
            var text = read(path); Opened++;
            // (one written in the last seconds may be written again under the same date, which some disks keep to 2 s: not kept yet)
            if (size <= Largest && Math.Abs((DateTime.UtcNow - file.LastWriteTimeUtc).TotalSeconds) > 10) { files[key] = new Kept { Date = date, Size = size, Text = text }; seen.Add(key); changed = true; }
            else if (files.Remove(key)) changed = true;
            return text;
        }

        void Load()
        {
            if (!File.Exists(FileOf)) return;
            using (var r = new BinaryReader(new MemoryStream(File.ReadAllBytes(FileOf))))
            {
                if (r.ReadString() != Kind) return;
                for (int n = r.ReadInt32(); n > 0; n--) { var key = r.ReadString(); files[key] = new Kept { Date = r.ReadInt64(), Size = r.ReadInt64(), Text = r.ReadString() }; }
                if (r.ReadString() != Kind) throw new InvalidDataException("the kept reads end too early");
            }
        }

        public void Dispose()
        {
            now = before; if (!changed) return;
            string part = null;
            try
            {
                // (not asked for this time, such as those the Lab still knows from its last read: kept while the file is there)
                foreach (var key in files.Keys.Where(k => !seen.Contains(k) && !File.Exists(root + k)).ToList()) files.Remove(key);
                Directory.CreateDirectory(Path.GetDirectoryName(FileOf)); part = FileOf + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var w = new BinaryWriter(File.Create(part)))
                {
                    w.Write(Kind); w.Write(files.Count);
                    foreach (var f in files) { w.Write(f.Key); w.Write(f.Value.Date); w.Write(f.Value.Size); w.Write(f.Value.Text); }
                    w.Write(Kind);
                }
                File.Move(part, FileOf, true);
            }
            // (a full disk, or another Lab writing it: the files are read one by one the next time)
            catch (Exception e) { Diagnostics.Skipped(e); try { if (part != null) File.Delete(part); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        }
    }
}
