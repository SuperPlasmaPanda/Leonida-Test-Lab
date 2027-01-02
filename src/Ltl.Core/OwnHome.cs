// A build that keeps everything in a folder of the person's own (%LOCALAPPDATA%\cnf: settings, saves, shaders, unpacked sound), and is
// told by no setting to keep it elsewhere. A test must not touch that folder: it would play on the person's saves, with their settings,
// and write tens of GB to their C:. So a test of such a build is started with a home of its own, beside its cache in the Lab's folder,
// under the variables Windows tells programs "the person's folders" with. Play keeps the person's own.
//
//   home\AppData\Local\...    what the build sees and writes
//   home\kept\...             what is put back before each start: the files as they first were, the benchmark save in the build's layout
//
// What takes long to make or only a person can do (shaders, sound, the accepted terms) is copied there once from the person's folder, by
// name (the pack's home_copy), never their saves, and nothing is ever written back. Its settings file is written anew before each start,
// with the pack's lines and the test's own (INI=), so nothing of an earlier run or of the person's own settings is left in it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class OwnHome
    {
        internal static string Root(string cache) => Path.Combine(cache, "home");   // (a name SavePlaces knows: it stays when a build's shaders are deleted)
        static string Kept(string cache) => Path.Combine(Root(cache), "kept");
        static string Under(string root, string folder) => Path.Combine(folder.Split('/', '\\').Prepend(root).ToArray());
        internal static string Folder(Engine eng, string cache) => Under(Root(cache), eng.Home);

        // One plain name in a folder: no path, no drive, not the folder itself.
        internal static bool Plain(string name) => Regex.IsMatch(name ?? "", @"^[A-Za-z0-9_][A-Za-z0-9_.-]*$");

        internal static Dictionary<string, string> Places(string cache)
        {
            string at(params string[] parts) => Path.Combine(parts.Prepend(Root(cache)).ToArray());
            return new Dictionary<string, string> { ["USERPROFILE"] = Root(cache), ["LOCALAPPDATA"] = at("AppData", "Local"), ["APPDATA"] = at("AppData", "Roaming"), ["TEMP"] = at("AppData", "Local", "Temp"), ["TMP"] = at("AppData", "Local", "Temp") };
        }

        // ---- the settings file ----
        // "[section] key = value", the section left out for one before the first heading. null: not such a line.
        internal static (string Section, string Key, string Value)? Line(string line) =>
            Regex.Match(line ?? "", @"^\s*(?:\[([\w.-]+)\]\s*)?([\w.-]+)\s*=\s*([^\r\n]*?)\s*$") is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value) : null;
        // The pack's lines and a test's own over them ("key = value; [section] key = value"). One that names no section means the pack's of that name.
        internal static List<(string Section, string Key, string Value)> Settings(IEnumerable<string> pack, string test)
        {
            var all = pack.Select(Line).Where(l => l != null).Select(l => l.Value).ToList();
            foreach (var l in (test ?? "").Split(';').Select(Line).Where(l => l != null).Select(l => l.Value))
            {
                int at = all.FindIndex(x => x.Key == l.Key && (l.Section == "" || x.Section == l.Section));
                if (at >= 0) all[at] = (all[at].Section, l.Key, l.Value); else all.Add(l);
            }
            return all;
        }
        internal static string Text(IEnumerable<(string Section, string Key, string Value)> settings) =>
            string.Join("\r\n\r\n", settings.GroupBy(s => s.Section).OrderBy(g => g.Key == "" ? 0 : 1).Select(g => (g.Key == "" ? "" : "[" + g.Key + "]\r\n") + string.Join("\r\n", g.Select(s => s.Key + " = " + s.Value)))) + "\r\n";
        // Whether a build's frame cap is one of those lines (it has no variable for it, so none is made up).
        internal static bool CapsItself(Engine eng) => eng.Ini.Select(Line).Any(l => l != null && Regex.IsMatch(l.Value.Key, @"^(frame|fps)_?(rate_?)?(cap|limit)$", RegexOptions.IgnoreCase));

        // ---- before each start ----
        // (as the build itself asks: a Lab opened with the variable set elsewhere hands that on to Play, and Windows' own answer would be another folder)
        static string Person => Environment.GetEnvironmentVariable("USERPROFILE") is { Length: > 0 } set ? set : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // Makes the home ready. save: the run's copy of the benchmark save (the Lab's layout). told: the settings written, as KEY=value.
        // Answers null, or why the test can't be started.
        internal static string Make(Engine eng, string cache, string save, string iniOfTest, Action<string> progress, Action<string> say, out List<string> told) =>
            Make(eng, cache, save, iniOfTest, Under(Person, eng.Home), DiskRoom.Short, progress, say, out told);

        internal static string Make(Engine eng, string cache, string save, string iniOfTest, string theirs, Func<IEnumerable<string>, long, string> room, Action<string> progress, Action<string> say, out List<string> told)
        {
            told = new List<string>(); if (eng.Home == "") return null;
            string folder = Folder(eng, cache), kept = Kept(cache);
            try
            {
                foreach (var d in Places(cache).Values.Append(folder).Append(kept)) Directory.CreateDirectory(d);
                if (Seed(eng, folder, kept, theirs, room, progress, say) is string not) return not;
                foreach (var name in eng.HomeFresh) Put(Path.Combine(kept, name), Path.Combine(folder, name));
                if (eng.HomeSaves != "" && Saves(eng, save, Path.Combine(kept, eng.HomeSaves), Path.Combine(folder, eng.HomeSaves), Path.Combine(theirs, eng.HomeSaves)) is string noSave) return noSave;
                if (eng.IniFile != "")
                {
                    var settings = Settings(eng.Ini, iniOfTest); File.WriteAllText(Path.Combine(folder, eng.IniFile), Text(settings));
                    told = settings.Select(s => s.Key.ToUpperInvariant().Replace('.', '_').Replace('-', '_') + "=" + s.Value).ToList();
                    say($"settings file of this run ({eng.IniFile}): " + string.Join(", ", settings.Select(s => s.Key + " = " + s.Value)));
                }
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return $"{eng.Shown}'s own folder for tests could not be made ready: {e.Message}"; }
        }

        static bool There(string path) => File.Exists(path) || Directory.Exists(path);
        static void Delete(string path) { if (Directory.Exists(path)) Directory.Delete(path, true); else if (File.Exists(path)) File.Delete(path); }
        static void Copy(string from, string to) { if (Directory.Exists(from)) U.CopyDir(from, to); else File.Copy(from, to, true); }
        // (as it is kept; gone where nothing is kept)
        static void Put(string from, string to) { Delete(to); if (There(from)) Copy(from, to); }
        static long Size(string path) => File.Exists(path) ? new FileInfo(path).Length : Directory.Exists(path) ? new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;

        // Once: what the person's folder has of it is copied, what is here already stays. Done only when nothing a start needs is missing.
        static string Seed(Engine eng, string folder, string kept, string theirs, Func<IEnumerable<string>, long, string> room, Action<string> progress, Action<string> say)
        {
            var done = Path.Combine(kept, "copied.txt"); if (File.Exists(done)) return null;
            string here(string name) => Path.Combine(folder, name); string own(string name) => Path.Combine(theirs, name);
            var names = eng.HomeCopy.Where(n => n != eng.HomeSaves && n != eng.IniFile).ToList();
            if (eng.HomeNeeds.Any(n => !There(here(n)) && !(names.Contains(n) && There(own(n)))))
                return $"{eng.Shown} has not been set up on this PC yet. Press Play once, go through its first screens into the city, close it, then start the test again. The test copies what that made, without your saves";
            var missing = names.Where(n => !There(here(n)) && There(own(n))).ToList(); long bytes = missing.Sum(n => Size(own(n)));
            if (room(new[] { folder }, DiskRoom.StartGb + (bytes + (1L << 30) - 1 >> 30)) is string full) return full;
            foreach (var n in missing)
            {
                progress($"Copying {eng.Shown}'s finished files"); var part = here(n) + ".copying"; Delete(part); Copy(own(n), part);   // (whole or not at all)
                if (Directory.Exists(part)) Directory.Move(part, here(n)); else File.Move(part, here(n));
            }
            foreach (var n in eng.HomeFresh.Where(n => n != eng.HomeSaves)) if (There(here(n))) Put(here(n), Path.Combine(kept, n));
            File.WriteAllText(done, $"{DateTime.Now:s} {string.Join(", ", missing)}\r\n");
            if (missing.Count > 0) say($"{eng.Shown} gets a folder of its own for tests. Copied there from yours, {bytes / 1048576.0:N0} MB: {string.Join(", ", missing)}. Your saves and settings were not, and yours stays as it is");
            return null;
        }

        // The benchmark save in front of each start, alone: what the build saved by itself in the last one is newer, and would be loaded in its place.
        static string Saves(Engine eng, string save, string kept, string into, string theirs)
        {
            bool filled(string d) => Directory.Exists(d) && Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any();
            Delete(into);
            if (SaveLayout.Writers.TryGetValue(eng.SavesLayout, out var write))
            {
                if (write(Path.Combine(save, "7952987A", "saves"), into, theirs) is string why) { Delete(into); return $"the benchmark save could not be given to this build: {why}"; }
                if (filled(into)) return null;
                Delete(into); return "the benchmark save could not be given to this build: nothing was written";
            }
            if (!filled(kept)) return $"{eng.Shown} keeps its saves in a layout the Test Lab can't write yet. Import the benchmark save once with the build's own menu (F11, System, Import saves; it is in {Lab.BenchSave}), then copy the folder {eng.HomeSaves} that this makes to {kept}, with no other save in it";
            Copy(kept, into); return null;
        }
    }
}
