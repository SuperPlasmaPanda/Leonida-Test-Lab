// A build's launcher that is a program with a window: which files they are, and the settings of those that can say how they
// start the game without opening (--playtest-plan <its settings folder>: one JSON text, as VODKA's launcher and its forks do).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class LauncherAsk
    {
        // The programs in a build that start its game but are not the game, the nearest to the build's top first.
        public static List<string> LaunchersIn(string top)
        {
            try
            {
                return LauncherCopy.FilesOf(top).Where(LooksLikeOne).OrderBy(f => f.Length).ToList();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return new List<string>(); }
        }
        // (by its name, or because it knows the setting for the game's folder; a tool for shaders or tests may know that too)
        static bool LooksLikeOne(string f)
        {
            if (!Os.Processes.IsProgram(f) || new FileInfo(f).Length is < 200000 or > 500L << 20 || Engine.IsGame(f)) return false;
            var name = Path.GetFileNameWithoutExtension(f); if (Regex.IsMatch(name, "setup|install|shader|xlate|bench|diag|tool|report|crash|update", RegexOptions.IgnoreCase)) return false;
            return Regex.IsMatch(name, "launcher", RegexOptions.IgnoreCase) || ExeWords.Has(f, "_GAME_DIR", true);
        }

        const string Ask = "--playtest-plan";
        // (a short text a program only compares with is not kept whole in it, but as its first and its last eight letters)
        public static bool TellsPlan(string launcher) => Os.Name == "Windows" && (ExeWords.Has(launcher, Ask, true) || ExeWords.Has(launcher, Ask.Substring(0, 8), true) && ExeWords.Has(launcher, Ask.Substring(Ask.Length - 8), true));
        // Its settings lie in launcher-config.json: beside it, or in the player's own folder of its name, where the one that
        // names this build is taken (every fork of that launcher has a folder there).
        const string Kept = "launcher-config.json";
        internal static string SettingsFolder(string launcher, string top, IEnumerable<string> players)
        {
            var beside = Path.GetDirectoryName(launcher); if (File.Exists(Path.Combine(beside, Kept))) return beside;
            return players.Where(d => File.Exists(Path.Combine(d, Kept)) && U.Read(Path.Combine(d, Kept)).Replace(@"\\", @"\").Replace('/', '\\').IndexOf(Paths.Bare(top).Replace('/', '\\') + "\\", StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, Kept))).FirstOrDefault();
        }
        public static LauncherCopy.Call Plan(string launcher, string top)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var folder = SettingsFolder(launcher, top, Directory.Exists(home) ? Directory.GetDirectories(home) : new string[0]) ?? throw new Exception("it has no settings saved for this build yet (open it once, choose the game and the settings, and close it)");
            return Read(U.Run(launcher, Ask + " " + U.Quote(folder), Path.GetDirectoryName(launcher), 30000, out _, System.Text.Encoding.UTF8), top);
        }
        // "localWarm" is its Play: program, cwd, args and env (null: the setting is taken out).
        internal static LauncherCopy.Call Read(string said, string top)
        {
            int at = (said ?? "").IndexOf('{'); if (at < 0) throw new Exception(string.IsNullOrWhiteSpace(said) ? "it said nothing" : said.Trim().Split('\n').Last().Trim());
            var play = Json.At(Json.Parse(said.Substring(at)), "localWarm") as IDictionary<string, object> ?? throw new Exception("its answer has no play settings");
            var program = Json.S(play, "program") ?? ""; if (!File.Exists(program) || !Paths.In(Path.GetFullPath(program), top)) throw new Exception("its settings are for another program (" + program + ")");
            return new LauncherCopy.Call { Exe = program, Dir = Json.S(play, "cwd") ?? "", Args = (Json.At(play, "args") as IEnumerable<object> ?? new object[0]).Select(a => a?.ToString() ?? "").ToArray(),
                Env = (Json.At(play, "env") as IDictionary<string, object> ?? new Dictionary<string, object>()).Where(kv => kv.Value != null).Select(kv => kv.Key + "=" + kv.Value).ToArray() };
        }
    }
}
