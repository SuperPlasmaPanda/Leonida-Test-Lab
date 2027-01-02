// Everything the Lab keeps by a build's name or folder, taken along when one of them changed (BuildIds.cs). A list that is new and goes by a
// build's name belongs in here. Several builds may change at once, two of them may even have swapped names: each list is gone through once.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class BuildCarry
    {
        // The settings kept for one build each ("Note:<build>").
        internal static readonly string[] PerBuild = { "PlayIniKeys.", "Note:", "ShaderWarm:", "NvFix:", TakeOver.Key };

        // names: old name, new name; places: old folder, new folder.
        internal static void Everything(Dictionary<string, string> names, List<(string From, string To)> places)
        {
            // (a second program goes with its build: "tequila-0.8.1 (native)")
            string Now(string name)
            {
                if (name == null) return null; if (names.TryGetValue(name, out var to)) return to;
                int i = name.IndexOf(" ("); return i > 0 && names.TryGetValue(name.Substring(0, i), out to) ? to + name.Substring(i) : name;
            }
            // (a launcher's own line may have / where Windows has \)
            string NowIn(string line) { foreach (var (from, to) in places) { var n = Regex.Replace(line, string.Join(@"[\\/]", from.Split('\\', '/').Select(Regex.Escape)) + @"(?=[\\/""'; ]|$)", to.Replace("$", "$$"), RegexOptions.IgnoreCase); if (n != line) return n; } return line; }
            void Try(string what, Action act) { try { act(); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Log("take a build's " + what + " along", e); Runner.Event($"a build's {what} could not be taken along: {e.Message}"); } }

            if (names.Count > 0)
            {
                Try("name", () => U.RenameNames(Now)); Try("place among the hidden ones", () => HiddenBuild.Carry(Now)); Try("settings", () => Settings(Now));
                Try("Play settings", () => Files(Path.Combine(Lab.Data, "PlaySettings"), f => Path.GetFileName(PlaySets.FileOf(Now(Path.GetFileNameWithoutExtension(f)))), Directory.GetFiles, File.Move, File.Exists));
                Try("shaders", () => Files(Lab.Cache, d => Now(Path.GetFileName(d)), Directory.GetDirectories, Directory.Move, Directory.Exists));
                Try("presets", () => { var dir = Path.Combine(Lab.Data, "Presets"); if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "*.txt")) Lines(f, l => Now(l.Trim()) is var n && n != l.Trim() ? n : l); });
            }
            if (places.Count == 0) return;
            Try("start record", () => Records(places, NowIn)); Try("place in the build menu", () => Lines(Lab.R("selected-build.txt"), NowIn));
            Try("waiting tests", () => { foreach (var f in Lab.QueueFiles(Lab.Queue).Concat(Lab.QueueFiles(Lab.Paused))) Lines(f, l => l.StartsWith("REPO=") || l.StartsWith("EXE=") ? NowIn(l) : l); });
        }
        static void Lines(string file, Func<string, string> now)
        {
            var had = U.Lines(file); var has = had.Select(now).ToArray(); if (!had.SequenceEqual(has)) U.Write(file, string.Join("\r\n", has) + "\r\n");
        }
        static void Settings(Func<string, string> now)
        {
            var set = new Dictionary<string, string>();
            foreach (var l in U.Lines(Lab.CfgFile))
            {
                int i = l.IndexOf('='); if (i <= 0) continue; var key = l.Substring(0, i).Trim(); var kind = PerBuild.FirstOrDefault(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase)); if (kind == null) continue;
                var to = kind + now(key.Substring(kind.Length)); var had = l.Substring(i + 1).Trim(); var has = kind == TakeOver.Key ? TakeOver.Renamed(had, now) : had; if (to == key && has == had) continue; set[to] = has; if (to != key && !set.ContainsKey(key)) set[key] = "";
            }
            var pins = Lab.Get("Pins", "") ?? ""; var kept = string.Join("|", pins.Split('|').Select(now)); if (kept != pins) set["Pins"] = kept;
            var pick = Lab.Get("PlayPick", "") ?? ""; if (now(pick) != pick) set["PlayPick"] = now(pick);
            if (set.Count > 0) Lab.SetMany(set);
        }
        // Files or folders named after a build. Two that swapped names go by a third; one that is there already is not written over.
        static void Files(string dir, Func<string, string> named, Func<string, string[]> list, Action<string, string> move, Func<string, bool> there)
        {
            if (!Directory.Exists(dir)) return; var aside = new List<(string At, string To)>();
            foreach (var f in list(dir)) { var to = named(f); if (to == Path.GetFileName(f) || string.IsNullOrEmpty(to)) continue; var at = Path.Combine(dir, "_moving-" + Path.GetFileName(f)); move(f, at); aside.Add((at, Path.Combine(dir, to))); }
            foreach (var (at, to) in aside) move(at, there(to) ? Path.Combine(dir, Path.GetFileName(at).Substring(8)) : to);
        }
        // How the build is started (Results\Internal\launchers): the file is named after the folder, and says where the program is.
        static void Records(List<(string From, string To)> places, Func<string, string> now)
        {
            var top = Lab.R("launchers"); if (!Directory.Exists(top)) return; static string Named(string dir) => Regex.Replace(dir.Replace("_", "__"), @"[:\\/ ]+", "_");
            var made = new List<(string File, string Text)>();
            foreach (var f in Directory.GetFiles(top, "*.txt", SearchOption.AllDirectories))
            {
                var c = U.Lines(f); if (c.Length < 4 || now(c[1]) == c[1]) continue; var place = places.First(p => Paths.In(Paths.Local(c[1]), p.From)); var name = Path.GetFileNameWithoutExtension(f); int mark = name.IndexOf('~'); if (mark > 0) name = name.Substring(0, mark);
                string old = Named(place.From), tree = name.StartsWith(old, StringComparison.OrdinalIgnoreCase) ? name.Substring(old.Length) : ""; var to = Path.Combine(Path.GetDirectoryName(f), Named(place.To) + tree);
                made.Add((to, string.Join("\r\n", c.Select(now)) + "\r\n")); File.Delete(f); File.Delete(f + ".stamp");
            }
            // (one from adding the build at its new place is newer)
            foreach (var (file, text) in made) if (!File.Exists(file + ".txt")) U.Write(file + ".txt", text); else if (Path.GetDirectoryName(U.Lines(file + ".txt").ElementAtOrDefault(1) ?? "") != Path.GetDirectoryName(text.Split("\r\n")[1])) U.Write(file + "~" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))).Substring(0, 8) + ".txt", text);
        }
    }
}
