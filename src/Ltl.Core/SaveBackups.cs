// The last versions of the person's own save, copied by the Lab before a game starts and after it closes, and the way back to one of them
// (Data\Save backups, a folder for each save and a .zip for each copy; the zip's comment says what it is). The rules:
//   - no copy while a game runs, and none of files that changed while they were copied; each copy is read back before it counts
//   - going back copies the save there is first, and changes nothing when that fails. The folder is swapped as a whole, so it is
//     always the old save or the new one, never half of each (Recover: the PC went off between the two steps)
//   - a save folder that is a link to another one is that other one, with the same copies. One with links inside is copied with what
//     they lead to, but never put back: that would replace files of another save
//   - the newest 10 stay, and the last one of each of the 7 days played before them, 1 GB in all
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Ltl
{
    internal sealed class SaveCopy { public string File, Why, Stamp, Content; public DateTime When; public long Bytes; }

    internal static class SaveBackups
    {
        public const int Newest = 10, Days = 7; const int MaxFiles = 5000;
        internal static long MaxBytes = 200L << 20, MaxAll = 1L << 30;   // (one save as it lies there; all its copies)
        public const string Busy = "a game is running";
        const string NotKept = "last-one-not-kept.txt";
        internal static string FolderForChecks; internal static Func<bool> GameOn = () => U.GameRunning() || Runner.Warming != null;   // (a Hustler warm-up is the game started with this save)
        public static string Folder => FolderForChecks ?? Path.Combine(Lab.Data, "Save backups");
        public static volatile bool GoingBack;   // (set by the window: no Play starts meanwhile)
        static readonly object gate = new object();

        // Where a save folder really is: a link's end.
        internal static string Real(string dir)
        {
            dir = Paths.Bare(Path.GetFullPath(dir));
            for (int i = 0; i < 20 && new DirectoryInfo(dir).LinkTarget is { } to; i++) dir = Paths.Bare(Path.GetFullPath(to, Path.GetDirectoryName(dir)));   // (ResolveLinkTarget throws for a folder that is not there)
            return dir;
        }
        // The folder of its copies: by its place in Data, so that a Lab that was moved still knows them; one elsewhere by its whole path.
        internal static string CopiesOf(string dir)
        {
            var real = Real(dir); string name = Path.GetFileName(real);
            if (Paths.In(real, Lab.Data)) name = Paths.Inside(Lab.Data, real).Trim('\\', '/').Replace('\\', '_').Replace('/', '_');
            else name += "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? real.ToLowerInvariant() : real))).Substring(0, 8);
            return Path.Combine(Folder, string.Concat(name.Split(Paths.NotInNames)));
        }

        // The copies of this save, the newest first.
        public static List<SaveCopy> All(string dir)
        {
            var all = new List<SaveCopy>(); var at = CopiesOf(dir); if (!Directory.Exists(at)) return all;
            foreach (var f in Directory.GetFiles(at, "*.zip")) try { if (Read(f) is { } c) all.Add(c); } catch (Exception e) when (Usual(e)) { Diagnostics.Skipped(e); }
            return all.OrderByDescending(c => c.When).ToList();
        }
        static SaveCopy Read(string file)
        {
            string[] says; using (var zip = ZipFile.OpenRead(file)) says = zip.Comment.Split('\n');
            string Of(string key) => says.FirstOrDefault(l => l.StartsWith(key + ": "))?.Substring(key.Length + 2) ?? "";
            return DateTime.TryParse(Of("when"), U.Inv, System.Globalization.DateTimeStyles.RoundtripKind, out var when) && Of("content") != "" ? new SaveCopy { File = file, Why = Of("why"), Stamp = Of("stamp"), Content = Of("content"), When = when.ToLocalTime(), Bytes = new FileInfo(file).Length } : null;
        }
        // Why the last copy was not made; "": it was.
        public static string LastNotKept(string dir) => U.Read(Path.Combine(CopiesOf(dir), NotKept)).Trim();
        static bool Usual(Exception e) => e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is ArgumentException || e is NotSupportedException;

        // ---- what is in a save folder ----
        sealed class Item { public string Name, Full; public bool Dir; }   // (Name: with /, as in the zip; Dir: an empty folder)
        // Everything in it, links followed. Throws what the person is told when it is too much for a save, or no save.
        static List<Item> Look(string real, out bool links)
        {
            var all = new List<Item>(); long bytes = 0; bool any = false;
            void Into(string dir, string name, List<string> above)
            {
                bool empty = true;
                foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos().OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    empty = false; bool link = e.LinkTarget != null; any |= link;
                    if (e is DirectoryInfo) { var at = link ? Real(e.FullName) : e.FullName; if (link && (!Directory.Exists(at) || above.Any(a => Paths.In(a, at)))) continue; Into(at, name + e.Name + "/", above.Append(at).ToList()); continue; }   // (a link to nowhere, or to a folder it is in)
                    var file = link ? e.ResolveLinkTarget(true) as FileInfo : (FileInfo)e; if (file == null || !file.Exists) continue;
                    if (Path.GetExtension(e.Name).ToLowerInvariant() is ".exe" or ".dll" or ".so") throw new IOException("its folder also holds programs, so it is not only a save");
                    if ((bytes += file.Length) > MaxBytes || all.Count >= MaxFiles) throw new IOException($"its folder holds more than {MaxBytes >> 20} MB or {MaxFiles} files, too much for a save");
                    all.Add(new Item { Name = name + e.Name, Full = file.FullName });
                }
                if (empty && name != "") all.Add(new Item { Name = name, Full = dir, Dir = true });
            }
            Into(real, "", new List<string> { real }); links = any; return all;
        }
        static string Stamp(List<Item> items) => Hash(items.Select(i => i.Dir ? i.Name : $"{i.Name}|{new FileInfo(i.Full).Length}|{File.GetLastWriteTimeUtc(i.Full).Ticks}"));
        static string Hash(IEnumerable<string> lines) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines.OrderBy(l => l, StringComparer.Ordinal)))));
        static FileStream Open(string file) => new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);   // (Windows: refused while somebody has it open to write)
        static string Line(string name, Stream s) => name + "|" + Convert.ToHexString(SHA256.HashData(s));
        static string Content(List<Item> items) => Hash(items.Select(i => { if (i.Dir) return i.Name; using var s = Open(i.Full); return Line(i.Name, s); }));
        static string Content(string zipFile) { using var zip = ZipFile.OpenRead(zipFile); return Hash(zip.Entries.Select(e => { if (e.FullName.EndsWith('/')) return e.FullName; using var s = e.Open(); return Line(e.FullName, s); }).ToList()); }
        // What the save there is now holds, to find it among the copies; null: there is none, or it can't be read.
        public static string Now(string dir) { try { var real = Real(dir); return Directory.Exists(real) ? Content(Look(real, out _)) : null; } catch (Exception e) when (Usual(e)) { return null; } }

        // Not a folder of a save: it holds the Lab, the game or the benchmark's save.
        static bool NoSave(string real) => new[] { Lab.Root, Lab.GameDir, Lab.BenchSave, Lab.Builds, Folder }.Any(d => !string.IsNullOrEmpty(d) && Paths.In(Real(d), real)) || Paths.In(real, Real(Lab.BenchSave));

        // ---- a copy ----
        // Keeps the save as it is now, unless the newest copy is the same. null: it is kept; else why not (Busy: a game runs).
        public static string Keep(string dir, string why) { lock (gate) return Keep(dir, why, null); }
        // The same once the game that was played is gone from the list of programs (some take a few seconds).
        public static string KeepAfter(string dir, string why)
        {
            for (int i = 0; ; i++) { var no = Keep(dir, why); if (no == null || no != Busy && i > 2 || i >= 20) return no; System.Threading.Thread.Sleep(500); }
        }
        static string Keep(string dir, string why, SaveCopy goingTo)
        {
            string part = null, into = null;
            try
            {
                var real = Real(dir); if (!Directory.Exists(real)) return null;
                if (GameOn()) return Busy;
                into = CopiesOf(dir); if (NoSave(real)) throw new IOException("its folder also holds other files of the Test Lab or the game");
                var items = Look(real, out _); if (!items.Any(i => !i.Dir)) return null;
                var stamp = Stamp(items); var there = All(dir); if (there.Count > 0 && there[0].Stamp == stamp) { File.Delete(Path.Combine(into, NotKept)); return null; }
                Directory.CreateDirectory(into); foreach (var left in Directory.GetFiles(into, "*.part")) File.Delete(left);   // (the Lab was closed in the middle of one)
                var when = DateTime.Now; var content = Content(items); part = Path.Combine(into, Guid.NewGuid().ToString("N") + ".part");
                // (going back twice without playing: the save there is may be an older copy)
                if (!(goingTo == null ? there.Take(1) : there).Any(c => c.Content == content))
                {
                    using (var zip = ZipFile.Open(part, ZipArchiveMode.Create))
                    {
                        zip.Comment = $"Leonida Test Lab, a copy of a save\nwhen: {when.ToUniversalTime():o}\nwhy: {why}\nstamp: {stamp}\ncontent: {content}";
                        foreach (var i in items)
                        {
                            var e = zip.CreateEntry(i.Name, CompressionLevel.Optimal); if (i.Dir) continue;
                            if (File.GetLastWriteTime(i.Full) is { Year: >= 1980 and < 2107 } at) e.LastWriteTime = at; using var from = Open(i.Full); using var to = e.Open(); from.CopyTo(to);
                        }
                    }
                    if (GameOn() || Stamp(Look(real, out _)) != stamp) throw new IOException("it was being written");
                    if (Content(part) != content || Read(part)?.Content != content) throw new IOException("the copy could not be read back");
                    string name = when.ToString("yyyy-MM-dd HH.mm.ss", U.Inv), free = name; for (int n = 2; File.Exists(Path.Combine(into, free + ".zip")); n++) free = name + " " + n;
                    File.Move(part, Path.Combine(into, free + ".zip"));
                    Trim(dir, goingTo);
                }
                File.Delete(Path.Combine(into, NotKept)); return null;
            }
            catch (Exception e) when (Usual(e))
            {
                try { if (part != null) File.Delete(part); if (into != null) { Directory.CreateDirectory(into); U.Write(Path.Combine(into, NotKept), e.Message); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                return e.Message;
            }
        }
        // Which copies go, the newest first in the list.
        internal static List<SaveCopy> TooMany(List<SaveCopy> all)
        {
            var stay = all.Take(Newest).Concat(all.Skip(Newest).GroupBy(c => c.When.Date).Select(d => d.First()).Take(Days)).ToList(); long sum = 0;
            return all.Except(stay.Where((c, i) => (sum += c.Bytes) <= MaxAll || i < 3)).ToList();
        }
        static void Trim(string dir, SaveCopy spare) { foreach (var c in TooMany(All(dir))) if (c.File != spare?.File) File.Delete(c.File); }

        // ---- the way back ----
        const string Coming = ".going-back", Old = ".before-going-back";
        // Windows refuses to move a folder while any file in it is read, as a virus scanner does right after it was written: that is over in a moment.
        static void Move(string from, string to)
        {
            for (int i = 0; ; i++) try { Directory.Move(from, to); return; } catch (Exception e) when (Usual(e) && i < 15 && Directory.Exists(from) && !Directory.Exists(to)) { System.Threading.Thread.Sleep(200); }
        }
        // The PC went off in the middle of going back, with the old save moved aside and the other not yet in its place: the old one again.
        public static void Recover(string dir)
        {
            lock (gate) try { var real = Real(dir); if (!Directory.Exists(real) && Directory.Exists(real + Old)) Move(real + Old, real); } catch (Exception e) when (Usual(e)) { Diagnostics.Skipped(e); }
        }
        // Puts this copy in the save's place. null: done; else why not, and the save is as it was.
        public static string GoBack(string dir, SaveCopy copy)
        {
            lock (gate) try
            {
                if (GameOn()) return "Close the game first.";
                Recover(dir); var real = Real(dir); bool there = Directory.Exists(real);
                if (there)
                {
                    if (Keep(dir, "before going back", copy) is { } no) return "The save you have now could not be copied first: " + no.TrimEnd('.') + ". Nothing was changed.";
                    Look(real, out var links); if (links) return "Part of this save is a link to another folder, so the Test Lab doesn't replace it. The copies are in Open folder.";
                }
                foreach (var left in new[] { real + Coming, real + Old }) if (Directory.Exists(left)) Directory.Delete(left, true);   // (of an earlier time: the save itself is there, and copied)
                try
                {
                    ZipFile.ExtractToDirectory(copy.File, real + Coming);
                    if (Content(Look(real + Coming, out _)) != copy.Content) return "This copy is damaged. Nothing was changed.";
                    if (there) Move(real, real + Old);
                    try { Move(real + Coming, real); } catch { if (there) Move(real + Old, real); throw; }
                }
                finally { if (Directory.Exists(real + Coming)) Directory.Delete(real + Coming, true); }
                try { if (there) Directory.Delete(real + Old, true); } catch (Exception e) when (Usual(e)) { Diagnostics.Skipped(e); }   // (it goes the next time)
                return null;
            }
            catch (Exception e) when (Usual(e)) { return "It did not work: " + e.Message.TrimEnd('.') + ". Your save is as it was."; }
        }
    }
}
