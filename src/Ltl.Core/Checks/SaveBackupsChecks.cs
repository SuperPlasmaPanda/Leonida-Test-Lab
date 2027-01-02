// Checks of the save backups (SaveBackups.cs), on made-up saves in a folder of their own: never a person's save. Run by --selftest and --regression.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class SaveBackupsChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }

        // A save folder and a place for the copies; all gone afterwards.
        internal static void InFolder(Action<string, string> work)
        {
            var root = Path.Combine(Path.GetTempPath(), "ltl-saves-" + Guid.NewGuid().ToString("N")); var on = SaveBackups.GameOn; long max = SaveBackups.MaxBytes; var save = Path.Combine(root, "My save");
            SaveBackups.FolderForChecks = Path.Combine(root, "Save backups"); SaveBackups.GameOn = () => false; Put(save, "one");
            try { work(root, save); } finally { SaveBackups.FolderForChecks = null; SaveBackups.GameOn = on; SaveBackups.MaxBytes = max; foreach (var l in links) Directory.Delete(l); links.Clear(); Directory.Delete(root, true); }
        }
        // The save as the game leaves it: a new version of its container in a folder of its own, the one before gone.
        internal static void Put(string save, string says)
        {
            var at = Path.Combine(save, "7952987A", "saves", "SARC0000~f3a9b4e1a0576c96"); if (Directory.Exists(at)) Directory.Delete(at, true);
            Directory.CreateDirectory(Path.Combine(at, "v-" + says)); File.WriteAllText(Path.Combine(at, "v-" + says, "0"), says); File.WriteAllText(Path.Combine(at, "v-" + says, "manifest"), "m " + says); Directory.CreateDirectory(Path.Combine(save, "7952987A", "storage", "empty"));
        }
        internal static string Of(string save) => Directory.Exists(save) ? string.Join(" ", Directory.GetFileSystemEntries(save, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(save, f).Replace('\\', '/') + (File.Exists(f) ? "=" + File.ReadAllText(f) : "")).OrderBy(x => x, StringComparer.Ordinal)) : "none";
        static readonly List<string> links = new List<string>();   // (taken away one by one: on Windows, deleting a whole folder throws at a junction in it)
        static void Link(string link, string to)
        {
            if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(link, to); links.Add(link); return; }
            using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{to}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }); p.WaitForExit(); Must(Directory.Exists(link), "no link could be made"); links.Add(link);
        }

        internal static void Run(Action<string, Action> step)
        {
            step("a save is copied when it changed, once for each version, and the save itself is left as it is", () => InFolder((root, save) =>
            {
                var was = Of(save); Must(SaveBackups.Keep(save, "before playing Bär") == null && SaveBackups.Keep(save, "again") == null, "not kept"); Must(SaveBackups.All(save).Single().Why == "before playing Bär" && Of(save) == was, "kept as " + string.Join(", ", SaveBackups.All(save).Select(c => c.Why)));
                foreach (var f in Directory.GetFiles(save, "*", SearchOption.AllDirectories)) File.SetLastWriteTime(f, DateTime.Now.AddHours(1)); SaveBackups.Keep(save, "written again, the same"); Must(SaveBackups.All(save).Count == 1, "the same save twice");
                Put(save, "two"); SaveBackups.Keep(save, "after playing"); Must(SaveBackups.All(save).Select(c => c.Why).SequenceEqual(new[] { "after playing", "before playing Bär" }) && SaveBackups.All(save)[0].Content == SaveBackups.Now(save), "the second version");
                Must(SaveBackups.Keep(Path.Combine(root, "nowhere"), "x") == null && !Directory.Exists(Path.Combine(root, "nowhere")), "a save that is not there yet");
            }));
            step("no copy is made while a game runs, or of a save that changes while it is copied, and the window can say why", () => InFolder((root, save) =>
            {
                SaveBackups.GameOn = () => true; Must(SaveBackups.Keep(save, "x") == SaveBackups.Busy && SaveBackups.All(save).Count == 0, "copied while a game runs");
                int asked = 0; SaveBackups.GameOn = () => { if (++asked == 2) Put(save, "written meanwhile"); return false; }; Must(SaveBackups.Keep(save, "x") == "it was being written" && SaveBackups.All(save).Count == 0 && SaveBackups.LastNotKept(save) == "it was being written", "a copy of half a save: " + SaveBackups.LastNotKept(save));
                Must(!Directory.GetFiles(SaveBackups.CopiesOf(save), "*.part").Any(), "the half copy was left"); Must(SaveBackups.KeepAfter(save, "x") == null && SaveBackups.LastNotKept(save) == "", "not kept once it is at rest");
            }));
            step("going back brings the whole older save, and the one there was can be had again", () => InFolder((root, save) =>
            {
                var one = Of(save); SaveBackups.Keep(save, "1"); Put(save, "two"); var two = Of(save);   // (not copied yet: going back does it)
                var no = SaveBackups.GoBack(save, SaveBackups.All(save).Single()); Must(no == null, "did not go back: " + no); Must(Of(save) == one, "not as it was: " + Of(save)); Must(SaveBackups.All(save).Count == 2 && SaveBackups.All(save)[0].Why == "before going back", "the save there was is not kept");
                for (int i = 0; i < 3; i++) foreach (var (at, want) in new[] { (0, two), (1, one) }) { var why = SaveBackups.GoBack(save, SaveBackups.All(save)[at]); Must(why == null && Of(save) == want, "there and back again: " + (why ?? Of(save))); }
                Must(SaveBackups.All(save).Count == 2, "going there and back makes copies without end"); Must(Directory.GetDirectories(root).Length == 2, "left beside the save: " + string.Join(", ", Directory.GetDirectories(root)));
                Directory.Delete(save, true); Must(SaveBackups.GoBack(save, SaveBackups.All(save)[0]) == null && Of(save) == two, "a save that is gone");
            }));
            step("going back waits a moment for a program that still reads the save, as a virus scanner does", () => InFolder((root, save) =>
            {
                var one = Of(save); SaveBackups.Keep(save, "1"); Put(save, "two"); var file = Directory.GetFiles(save, "manifest", SearchOption.AllDirectories).Single();
                using var read = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); var over = System.Threading.Tasks.Task.Run(() => { System.Threading.Thread.Sleep(1000); read.Dispose(); });
                var no = SaveBackups.GoBack(save, SaveBackups.All(save).Single()); over.Wait(); Must(no == null && Of(save) == one, no ?? Of(save));
            }));
            step("when going back can't be done, the save stays as it is: a game runs, the copy is damaged, or the save there is can't be copied", () => InFolder((root, save) =>
            {
                SaveBackups.Keep(save, "1"); Put(save, "two"); var two = Of(save); var copy = SaveBackups.All(save).Single(); var bytes = File.ReadAllBytes(copy.File);
                SaveBackups.GameOn = () => true; Must(SaveBackups.GoBack(save, copy) == "Close the game first." && Of(save) == two, "under a running game"); SaveBackups.GameOn = () => false;
                SaveBackups.MaxBytes = 2; Must(SaveBackups.GoBack(save, copy).Contains("could not be copied first") && Of(save) == two, "without a copy of the save there is"); SaveBackups.MaxBytes = 1 << 20;
                for (int i = 30; i < bytes.Length / 2; i++) bytes[i] ^= 255; File.WriteAllBytes(copy.File, bytes); Must(SaveBackups.GoBack(save, copy) != null && Of(save) == two, "a damaged copy"); File.Delete(copy.File); Must(SaveBackups.GoBack(save, copy) != null && Of(save) == two, "a copy that is gone");
                Must(Directory.GetDirectories(root).Length == 2, "left beside the save: " + string.Join(", ", Directory.GetDirectories(root)));
            }));
            step("the PC went off while going back: the save there was is back at the next start", () => InFolder((root, save) =>
            {
                var one = Of(save); SaveBackups.Keep(save, "1"); Directory.Move(save, save + ".before-going-back"); Put(save + ".going-back", "half"); SaveBackups.Recover(save); Must(Of(save) == one, Of(save));
                Put(save, "two"); Put(save + ".before-going-back", "left"); SaveBackups.Recover(save); Must(Of(save).Contains("two"), "a save that is there was replaced"); Must(SaveBackups.GoBack(save, SaveBackups.All(save).Single()) == null && Of(save) == one && Directory.GetDirectories(root).Length == 2, "after what was left");
            }));
            step("a save folder that is a link has the copies of the real one; a link inside is followed for a copy, and never written through", () => InFolder((root, save) =>
            {
                string link = Path.Combine(root, "linked"), mixed = Path.Combine(root, "mixed"); var one = Of(save); Link(link, save); SaveBackups.Keep(save, "1"); Must(SaveBackups.All(link).Count == 1, "other copies than the real one's");
                Put(save, "two"); Must(SaveBackups.GoBack(link, SaveBackups.All(link).Single()) == null && Of(save) == one && Of(link) == one && new DirectoryInfo(link).LinkTarget != null, "through the link: " + Of(save));
                Directory.CreateDirectory(Path.Combine(mixed, "7952987A")); File.WriteAllText(Path.Combine(mixed, "own"), "own"); Link(Path.Combine(mixed, "7952987A", "saves"), Path.Combine(save, "7952987A", "saves")); Link(Path.Combine(mixed, "round"), mixed);
                Must(SaveBackups.Keep(mixed, "1") == null, SaveBackups.LastNotKept(mixed)); using (var zip = System.IO.Compression.ZipFile.OpenRead(SaveBackups.All(mixed).Single().File)) Must(zip.Entries.Count == 3, string.Join(" ", zip.Entries.Select(e => e.FullName)));
                var was = Of(save); File.WriteAllText(Path.Combine(mixed, "own"), "newer"); Must(SaveBackups.GoBack(mixed, SaveBackups.All(mixed).Single()).Contains("link") && Of(save) == was && File.ReadAllText(Path.Combine(mixed, "own")) == "newer", "written through a link");
            }));
            step("a folder that is no save is never copied or put back: the benchmark's, one with the Lab in it, one with programs", () => InFolder((root, save) =>
            {
                foreach (var dir in new[] { Lab.BenchSave, Lab.Root, Lab.Data }) if (Directory.Exists(dir)) Must(SaveBackups.Keep(dir, "x") != null && SaveBackups.All(dir).Count == 0, dir);
                File.WriteAllText(Path.Combine(save, "game.exe"), "x"); Must(SaveBackups.Keep(save, "x").Contains("programs"), "a build's folder");
            }));
            step("the newest 10 copies stay and the last one of 7 days before them, and big ones never fill the drive", () =>
            {
                var at = new DateTime(2026, 12, 30, 20, 0, 0); SaveCopy copy(int hours, long bytes = 1) => new SaveCopy { File = hours + "h", When = at.AddHours(-hours), Bytes = bytes };
                var all = Enumerable.Range(0, 24 * 12).Select(h => copy(h)).ToList(); var stay = all.Except(SaveBackups.TooMany(all)).Select(c => c.File).ToList();
                Must(string.Join(" ", stay) == "0h 1h 2h 3h 4h 5h 6h 7h 8h 9h 10h 21h 45h 69h 93h 117h 141h", string.Join(" ", stay));
                var big = Enumerable.Range(0, 8).Select(h => copy(h, 300L << 20)).ToList(); Must(SaveBackups.TooMany(big).Count == 5, SaveBackups.TooMany(big).Count + " of 8 big ones go"); Must(SaveBackups.TooMany(Enumerable.Range(0, 3).Select(h => copy(h, 600L << 20)).ToList()).Count == 0, "the last three always stay");
            });
        }
    }
}
