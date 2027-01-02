// What a VIctory fork's program accepts at its start. A fork may drop an argument or a setting that VIctory has and then refuse to
// start with it, as EngineHook does with --console and ENGINEHOOK_DATA_DIR. So the Lab asks the program instead of going by its family:
//   Console     whether `run` knows --console, from the program's own help
//   NoDataDir   whether it refuses <PREFIX>DATA_DIR, from its own words: <PREFIX>HOME names its whole data folder then
//   Home        its data folder's setting for a test, on a copy of the save in its layout: never the person's own saves
//   Rows        a test's settings for a program that reads them from a file in that folder and has no setting from outside for them
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class ForkTakes
    {
        // The answers, by program as it is now (path|size|date), so each is asked once. Only a clear answer is kept.
        static string Answers => Path.Combine(Lab.AppDir, "takes-console.txt");
        static readonly object answering = new object();

        internal static bool Console(Engine eng, string exe)
        {
            if (!eng.Console || !eng.VictoryKin || eng.OwnProgram || !File.Exists(exe)) return eng.Console;
            lock (answering)
                try
                {
                    var fi = new FileInfo(exe); var key = $"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|";
                    if (U.Lines(Answers).LastOrDefault(l => l.StartsWith(key, StringComparison.OrdinalIgnoreCase)) is string known) return known.EndsWith("1");
                    if (OperatingSystem.IsWindows() && !U.Starts(fi.FullName)) return true;
                    if (InHelp(U.Run(fi.FullName, "run --help", fi.DirectoryName, 10000)) is not bool takes) return true;
                    Directory.CreateDirectory(Lab.AppDir); File.AppendAllText(Answers, key + (takes ? "1" : "0") + "\r\n"); return takes;
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); return true; }
        }
        // null: this is not the help of a `run` that starts the game, so it says nothing.
        internal static bool? InHelp(string help) =>
            help != null && Regex.IsMatch(help, @"Usage:[^\n]*\brun\b") && Regex.IsMatch(help, @"--execute\b") ? Regex.IsMatch(help, @"--console\b") : (bool?)null;

        internal static bool NoDataDir(Engine eng, string exe) => eng.VictoryKin && !string.IsNullOrEmpty(eng.Env) && ExeWords.Has(exe, eng.Env + "DATA_DIR is no longer read", true);

        // The shaders' folder by its own setting (it does not look in LOCALAPPDATA): the same for a warm-up, Play and a test. It is the program's own
        // where it has shaders already: given another one it made them all again. Its own benchmark uses that folder for its runs too.
        internal static void Folders(Engine eng, string exe, IDictionary<string, string> set, string cache)
        {
            if (!NoDataDir(eng, exe)) return;
            set.Remove(eng.Env + "DATA_DIR");
            if (cache != null && !set.ContainsKey(eng.Env + "CACHE_DIR")) { var ours = Path.Combine(cache, eng.Name); set[eng.Env + "CACHE_DIR"] = OwnCache(eng, exe) is string own && Size(own) is > 0 and var made && made >= Size(ours) ? own : ours; }
        }
        // Where the program itself keeps them: cache_dir under [paths] in <name>.toml beside it, else `cache` in the data folder (data_dir there, else `data` beside it).
        internal static string OwnCache(Engine eng, string exe)
        {
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(exe)); var toml = Path.Combine(dir, eng.Env.TrimEnd('_').ToLowerInvariant() + ".toml"); var named = new Dictionary<string, string>(); bool paths = false;
                if (File.Exists(toml))
                    foreach (var l in File.ReadAllLines(toml))
                        if (Regex.Match(l, @"^\s*\[\s*([^\]]*?)\s*\]") is { Success: true } part) paths = part.Groups[1].Value == "paths";
                        else if (paths && Regex.Match(l, @"^\s*(data_dir|cache_dir)\s*=\s*(?:'([^']*)'|""((?:[^""\\]|\\.)*)"")") is { Success: true } m && (m.Groups[2].Success ? m.Groups[2].Value : Regex.Replace(m.Groups[3].Value, @"\\([\\""])", "$1")) is { Length: > 0 } folder) named[m.Groups[1].Value] = Path.Combine(dir, folder);
                return named.TryGetValue("cache_dir", out var cache) ? cache : Path.Combine(named.TryGetValue("data_dir", out var data) ? data : Path.Combine(dir, "data"), "cache");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { Diagnostics.Skipped(e); return null; }
        }
        static long Size(string dir)
        {
            try { return Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Sum(f => f.Length) : 0; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); return 0; }
        }
        // Such a fork may keep its picture settings in a file in that folder, with no setting for them from outside (EngineHook: 60 fps and its
        // own counter over the game without the file). A test gets a file of its own: no cap, no second counter, motion blur off, and what the
        // test asks for of Offered. The rows it fills in by the graphics card at its first start stay for it to fill in.
        // One value it doesn't know and it leaves the whole file out: a row is written only if the program holds the name and the word.
        internal static readonly string[] Offered = { "RESOLUTION", "UPSCALER", "RENDER_SCALE", "HDR" };
        static string FileOf(Engine eng) => eng.Env.TrimEnd('_').ToLowerInvariant() + "-settings.ini";
        static bool ReadsFile(Engine eng, Func<string, bool> has) => has(FileOf(eng)) && has("fps_cap") && has("uncapped");
        // Whether a test can offer this setting though the program has no such name.
        internal static bool Offers(Engine eng, string exe, string name) => Offered.Any(o => name == eng.Env + o) && NoDataDir(eng, exe) && ReadsFile(eng, w => ExeWords.Has(exe, w, true));
        // <PREFIX>ROWS in a test: more rows of that file, "a = b; c = d", written as they are, first and in place of the Lab's own of the same name
        // (a name twice voids the file). Only for the Lab: the program doesn't get it.
        internal static List<string> With(string more, List<string> rows)
        {
            string name(string row) => row.Split('=')[0].Trim();
            var own = (more ?? "").Split(';').Select(x => x.Trim()).Where(x => x.IndexOf('=') > 0).ToList();
            return own.Concat(rows.Where(x => !own.Any(o => name(o) == name(x)))).ToList();
        }
        // asked: the value of a setting by its name after the prefix, "" or null when the test names none. blur: "on" where the test wants it.
        internal static List<string> Rows(Func<string, bool> has, Func<string, string> asked, string blur)
        {
            var rows = new List<string> { "fps_cap = uncapped" }; void row(string name, string value) { if (value != null && has(name)) rows.Add(name + " = " + value); }
            row("perf_overlay", "off");
            string first = has("first_start") ? "first_start" : null, size = Regex.Match(asked("RESOLUTION") ?? "", @"^\d+x(1080|1440|2160)$") is { Success: true } m ? m.Groups[1].Value + "p" : null;
            string up = (asked("UPSCALER") ?? "").ToLowerInvariant() switch { "fsr" => "fsr", "off" => "native", _ => null };
            string scale = U.TryD(asked("RENDER_SCALE") ?? "", out var share) ? new[] { 100, 77, 67, 59, 50 }.Where(p => Math.Abs(p - share * 100) < 1.5).Select(p => p.ToString(U.Inv)).FirstOrDefault() : null;
            row("internal_resolution", size != null && has(size) ? size : first); row("upscaler", up ?? first); row("render_scale", scale ?? first); row("fsr4_model", first);
            row("hdr", Regex.IsMatch(asked("HDR") ?? "", "^(1|on)$") ? "on" : "off");
            if (has("motion_blur") && has("title.")) rows.Add("title.motion_blur = " + (blur == "on" ? "On" : "Off"));
            return rows;
        }
        // For a test: <HOME>/saves/7952987A holds what the Lab's save has in 7952987A.
        internal static void Home(Engine eng, string exe, IDictionary<string, string> env, string save, string cache, string blur = null)
        {
            if (!NoDataDir(eng, exe)) return;
            Folders(eng, exe, env, cache); var home = env[eng.Env + "HOME"] = HomeOf(save); bool has(string w) => ExeWords.Has(exe, w, true);
            if (ReadsFile(eng, has)) { env.Remove(eng.Env + "ROWS", out var more); File.WriteAllText(Path.Combine(home, FileOf(eng)), string.Join("\n", With(more, Rows(has, n => env.TryGetValue(eng.Env + n, out var v) ? v : null, blur))) + "\n"); }
            // (it opens in a window, and has no saved choice in a new folder)
            if (!env.ContainsKey(eng.Env + "FULLSCREEN") && has(eng.Env + "FULLSCREEN")) env[eng.Env + "FULLSCREEN"] = "1";
        }
        internal static string HomeOf(string save)
        {
            var home = Path.Combine(save, "home"); var from = Path.Combine(save, "7952987A"); var to = Path.Combine(home, "saves", "7952987A");
            Directory.CreateDirectory(to); if (Directory.Exists(from)) U.CopyDir(from, to); return home;
        }
    }
}
