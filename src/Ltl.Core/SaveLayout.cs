// The Lab's saves, given to a build that keeps saves in a layout of its own.
//
// The Lab's "Benchmark save" and "My save" have the layout of the VIctory family: 7952987A/saves (the game's containers) and
// 7952987A/storage (the game's own files, such as its settings). A build with another layout names, in its pack, its own command
// that turns such saves into its layout (saves_convert), and where in its save folder both belong (saves_into, storage_into).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class SaveLayout
    {
        // Layouts the Lab writes itself, by the name a pack gives (saves_layout): from the Lab's saves folder into a new, empty one; the third is
        // the person's own folder of that layout, only looked at for its name. Answers null when done, otherwise why not.
        internal static readonly Dictionary<string, Func<string, string, string, string>> Writers = new Dictionary<string, Func<string, string, string, string>> { ["gamesave"] = GameSave };

        // "gamesave" (cnf ee424ca0e9, compared with the Lab's file by file, 1 Jan 2027): <user>\scid-<title>\<number of the name>\v1\{0,1,manifest}.
        // File 0 is the header and 1 the data, in the Lab's the other way round, and the list names how many there are before it names them.
        // Every byte of the saves themselves stays as it is, and so do their times.
        static string GameSave(string saves, string into, string theirs)
        {
            var title = Directory.Exists(saves) ? Directory.GetDirectories(saves).SelectMany(Directory.GetDirectories).FirstOrDefault() : null; if (title == null) return "there is no save in " + saves;
            // (the person's number there, under which the build looks for its saves)
            var user = Directory.Exists(theirs) ? Directory.GetDirectories(theirs).Select(Path.GetFileName).FirstOrDefault(n => System.Text.RegularExpressions.Regex.IsMatch(n, "^[0-9A-Fa-f]{16}$")) : null;
            var at = Path.Combine(into, user ?? "000900002C4E0001", "scid-" + Path.GetFileName(title));
            foreach (var box in Directory.GetDirectories(title))
            {
                int of(string dir) => int.TryParse(Path.GetFileName(dir).TrimStart('v'), out var n) ? n : -1;
                var newest = Directory.GetDirectories(box, "v*").OrderByDescending(of).FirstOrDefault(d => File.Exists(Path.Combine(d, "manifest"))); if (newest == null) continue;
                var words = Words(File.ReadAllBytes(Path.Combine(newest, "manifest"))); if (words == null || words.Count < 3) return "its list of parts could not be read: " + box;
                var parts = words.Skip(2).Select((name, i) => (Name: name, From: Path.Combine(newest, i.ToString()))).OrderByDescending(p => p.Name.EndsWith("Header", StringComparison.Ordinal)).ToList();
                var to = Path.Combine(at, Number(words[0]), "v1"); Directory.CreateDirectory(to);
                for (int i = 0; i < parts.Count; i++) File.Copy(parts[i].From, Path.Combine(to, i.ToString()), true);
                using var list = new BinaryWriter(File.Create(Path.Combine(to, "manifest"))); void say(string word) { var b = System.Text.Encoding.UTF8.GetBytes(word); list.Write(b.Length); list.Write(b); }
                say(words[0]); say(words[1]); list.Write(parts.Count); foreach (var p in parts) say(p.Name);
            }
            return null;
        }
        // The list of a save's parts as the Lab's saves have it: a length and the letters, again and again. null: not such a list.
        internal static List<string> Words(byte[] list)
        {
            var all = new List<string>();
            for (int at = 0; at < list.Length;)
            {
                if (at + 4 > list.Length) return null; int n = BitConverter.ToInt32(list, at); at += 4; if (n < 0 || n > list.Length - at) return null;
                all.Add(System.Text.Encoding.UTF8.GetString(list, at, n)); at += n;
            }
            return all;
        }
        // The number a save's folder has for its name: FNV-1a, 64 bit.
        internal static string Number(string name) { ulong h = 0xcbf29ce484222325; foreach (var b in System.Text.Encoding.UTF8.GetBytes(name)) { h ^= b; unchecked { h *= 0x100000001b3; } } return h.ToString("x16"); }

        // Adds the build's own layout beside the Lab's in this save folder. What is already there in the build's layout stays: a person's
        // newer saves are never replaced. Answers null when it is done or not needed, otherwise why not.
        internal static string Make(Engine eng, string exe, string folder)
        {
            if (eng == null || eng.SavesConvert == "") return null;
            var from = Path.Combine(folder, "7952987A"); var into = Path.Combine(folder, eng.SavesInto); var storage = Path.Combine(folder, eng.StorageInto);
            try
            {
                if (Directory.Exists(Path.Combine(from, "saves")) && !Filled(into))
                {
                    var made = into + ".converting"; if (Directory.Exists(made)) Directory.Delete(made, true); if (Directory.Exists(into)) Directory.Delete(into, true);
                    var command = eng.SavesConvert.Replace("{saves}", Path.Combine(from, "saves")).Replace("{into}", made);
                    var said = Run(exe, command, out bool ended); if (!ended) return "the build's own save converter did not finish: " + said;
                    if (!Filled(made)) return "the build's own save converter made nothing" + (said == "" ? "" : ": " + said);
                    Directory.Move(made, into);
                }
                if (eng.StorageInto != "" && Directory.Exists(Path.Combine(from, "storage")) && !Filled(storage)) U.CopyDir(Path.Combine(from, "storage"), storage);
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception) { return e.Message; }
        }
        static bool Filled(string folder) => Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();
        // (its words, on one line, for the log)
        static string Run(string exe, string arguments, out bool ended)
        {
            ended = false;
            using (var p = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe) }))
            {
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(60000)) { try { p.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } return "it did not end within a minute"; }
                ended = true;
                var words = (o.Result + " " + e.Result).Replace('\0', ' ').Replace("\r", "").Replace('\n', ' ').Trim(); return (p.ExitCode == 0 ? "" : "code " + p.ExitCode + ", ") + (words.Length > 300 ? words.Substring(words.Length - 300) : words);
            }
        }
    }
}
