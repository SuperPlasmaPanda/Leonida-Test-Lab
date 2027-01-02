// The way back after an update (Max, 30 Dec 2026): the version an update replaces is kept whole, and can be put back when the new one
// doesn't open or isn't wanted. All of it lies in the Lab's own folder:
//   Leonida Test Lab (go back to 4.1.0).exe   beside the program: the replaced program itself, for a new one that can't even start. Opened under
//                                             that name it asks, takes its old name back and starts (Ui/GoBack.cs). No script and no other program
//   Data\Previous version\version.txt         the version kept, and the one that came after it
//                         files\              what the update replaced beside the program (its texts, licences, Data\App), and new-files.txt
//                         lists\              the Lab's lists and settings as they were before the new version's first start
//                         starting.txt        a start going on: found at the next one, it never got its window open
//                         opened.txt          the new version's window opened once
// Going back: the two programs change names, and the version kept does the rest at its next start (Finish), so one cut short is done then.
// Results, builds and shaders are never touched. The lists stay as the newer version left them, which only ever adds to what older ones read;
// where its window never opened nobody has changed anything since, and they are put back as they were.
// 4.0.2 and older keep nothing: for those (Whole is false) their release is downloaded again.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class WayBack
    {
        // The Lab's lists, by their place in lists\. A folder's name ends with a slash. (a list a later version changes goes in here)
        internal static readonly string[] Lists =
        {
            "Settings.txt", "Internal/display-names.txt", "Internal/build-names.txt", "Internal/build-ids.json", "Internal/build-programs.txt", "Internal/hidden-builds.txt", "Internal/archived.txt",
            "Internal/notes.txt", "Internal/selected-build.txt", "Internal/launchers/", "Internal/queue/", "Data/PlaySettings/", "Data/Presets/",
        };
        const string Mark = " (go back to ";
        internal const string Brought = "new-files.txt";

        internal static string Here = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);   // (the program's folder)
        internal static string Folder => Path.Combine(Here, "Data", "Previous version");
        static string In(string name) => Path.Combine(Folder, name);
        static string[] Versions => U.Lines(In("version.txt"));
        static Version Number(string s) => Version.TryParse(s, out var v) ? v : null;
        static bool Older(string a, string b) => Number(a) is Version x && Number(b) is Version y && x < y;

        // The program under its other name, and back.
        internal static string NameFor(string program, string version) => Path.Combine(Path.GetDirectoryName(program), Path.GetFileNameWithoutExtension(program) + Mark + version + ")" + Path.GetExtension(program));
        // The program's own name, when this is one kept to go back to; else null. (by hand: ".0)" is no file extension)
        internal static string MainOf(string program)
        {
            var name = Path.GetFileName(program); int i = name.IndexOf(Mark, StringComparison.Ordinal), end = name.LastIndexOf(')');
            return i <= 0 || end < i ? null : Path.Combine(Path.GetDirectoryName(program), name.Substring(0, i) + name.Substring(end + 1));
        }
        static IEnumerable<string> Programs => Directory.GetFiles(Here).Where(f => MainOf(f) != null);

        // The version to go back to; null: none.
        internal static string To => Versions is { Length: > 0 } v && Older(v[0], Report.Version) ? v[0] : null;
        internal static string Program => Versions is { Length: > 0 } v ? Programs.FirstOrDefault(f => Path.GetFileName(f).Contains(Mark + v[0] + ")")) : null;
        internal static bool Whole => Program != null && Directory.Exists(In("files"));
        internal static string After => Versions is { Length: > 1 } v ? v[1] : "";
        internal static bool HasOpened => File.Exists(In("opened.txt"));

        // An update is in place: the program and files it replaced are kept, instead of those of the update before.
        internal static void Keep(string program, string main, string files, string newer)
        {
            Clear(); Fresh(Report.Version, newer);
            try { Directory.Move(files, In("files")); File.Move(program, NameFor(main, Report.Version)); }
            catch { Clear(); throw; }
        }
        static void Fresh(string version, string newer)
        {
            Directory.CreateDirectory(Folder); foreach (var (name, file) in Now()) { var to = Path.Combine(In("lists"), name); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(file, to, true); }
            U.Write(In("version.txt"), version + "\r\n" + newer + "\r\n");
        }
        internal static void Clear() { foreach (var f in Programs) Gone(() => File.Delete(f)); if (Directory.Exists(Folder)) Directory.Delete(Folder, true); }
        static void Gone(Action delete) { try { delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Skipped(e); } }

        // The first step of every start of the window, before anything changes a list. true: the last start didn't get its window open.
        // seen: the version whose window was open last (LabVersionSeen).
        internal static bool Starting(string seen)
        {
            if (Versions is { Length: > 0 } v && v[0] == Report.Version) { Finish(); return false; }
            // (an update by hand, or by a version that keeps nothing: what is there is from before that)
            if (Older(seen, Report.Version) && (Versions.Length == 0 || Versions[0] != seen)) { Clear(); Fresh(seen, Report.Version); }
            if (To == null) return false;
            bool before = File.Exists(In("starting.txt")); U.Write(In("starting.txt"), $"{DateTime.Now:s}\r\n"); return before;
        }
        static bool told;
        internal static void Opened()
        {
            if (told) return; told = true; if (To == null) return;
            try { if (!HasOpened) U.Write(In("opened.txt"), $"{DateTime.Now:s}\r\n"); File.Delete(In("starting.txt")); } catch (Exception e) { Diagnostics.Log("note that this version's window opened", e); }
        }

        // The program kept takes the name of the one in use, which steps aside as .old-<time> (deleted at the next start). null: done, else why nothing was changed.
        internal static string Swap(string main)
        {
            var kept = Program; if (kept == null) return "the version before is not there any more"; LoadParts();
            var aside = Path.Combine(Path.GetDirectoryName(main), Path.GetFileNameWithoutExtension(main) + $".old-{DateTime.Now:HHmmss}" + Path.GetExtension(main));
            try
            {
                bool there = File.Exists(main); if (there) File.Move(main, aside);   // (not there: a virus scanner took it)
                try { File.Move(kept, main); } catch { if (there) File.Move(aside, main); throw; }
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
        }
        // Everything this program can need, read into memory: .NET reads each part out of the program's file when it is first used, and doesn't
        // find it any more once that file has another name. Before every rename of the running program.
        internal static void LoadParts()
        {
            var seen = new HashSet<string>(); var next = new Queue<System.Reflection.Assembly>(AppDomain.CurrentDomain.GetAssemblies());
            while (next.TryDequeue(out var part))
                foreach (var name in part.GetReferencedAssemblies())
                    if (seen.Add(name.Name)) try { next.Enqueue(System.Reflection.Assembly.Load(name)); } catch (Exception e) when (e is IOException or BadImageFormatException) { }   // (named but not shipped)
        }
        // This is the version kept, in use again.
        static void Finish()
        {
            if (Directory.Exists(In("files")) && PutBack(In("files"), Here) is string wrong) { Diagnostics.Log("go back to " + Report.Version, new IOException(wrong)); return; }   // (tried again at the next start)
            End();
        }
        // The lists, if the newer version never opened; then nothing is kept any more.
        internal static void End()
        {
            string to = Versions[0], from = After; bool opened = HasOpened; if (!opened) ListsBack();
            Lab.Set("WentBackFrom", from); U.Log(Lab.R("lab-updates.txt"), $"{DateTime.Now:s} went back to {to} from {from}{(opened ? "" : ", which never opened: the lists are as they were before it")}"); Clear();
        }

        // Every list there is now: its place in lists\ and the file.
        static IEnumerable<(string Name, string File)> Now()
        {
            foreach (var name in Lists)
            {
                var at = At(name); if (!name.EndsWith("/")) { if (File.Exists(at)) yield return (name, at); continue; }
                if (Directory.Exists(at)) foreach (var f in Directory.GetFiles(at)) yield return (name + Path.GetFileName(f), f);
            }
        }
        static string At(string name) => name.StartsWith("Internal/") ? Path.Combine(Lab.Results, Path.Combine(name.Substring(9).Split('/'))) : name.StartsWith("Data/") ? Path.Combine(Lab.Data, Path.Combine(name.Substring(5).Split('/'))) : Path.Combine(Lab.Root, name);
        // (what is there now is set aside, never deleted)
        static void ListsBack()
        {
            var lists = In("lists"); if (!Directory.Exists(lists)) return; var aside = Lab.R("before-going-back"); if (Directory.Exists(aside)) Directory.Delete(aside, true);
            foreach (var (name, file) in Now().ToList()) { var to = Path.Combine(aside, name); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Move(file, to); }
            foreach (var f in Directory.GetFiles(lists, "*", SearchOption.AllDirectories)) { var to = At(Path.GetRelativePath(lists, f).Replace('\\', '/')); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(f, to, true); }
        }

        // Files an update replaced, back in their place, and those it brought new taken away. null: all of them; else the first that couldn't be.
        internal static string PutBack(string kept, string here)
        {
            string wrong = null; void Do(Action act) { try { act(); } catch (DirectoryNotFoundException) { } catch (Exception e) { wrong ??= e.Message; Diagnostics.Log("put a file back after an update", e); } }
            foreach (var name in U.Lines(Path.Combine(kept, Brought)).Where(l => l != "")) Do(() => File.Delete(Path.Combine(here, name)));
            foreach (var f in Directory.GetFiles(kept, "*", SearchOption.AllDirectories)) { var name = Path.GetRelativePath(kept, f); if (name != Brought) Do(() => { var to = Path.Combine(here, name); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(f, to, true); }); }
            return wrong;
        }
    }
}
