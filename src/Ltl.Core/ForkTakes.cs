// What a VIctory fork's program accepts at its start. A fork may drop an argument or a setting that VIctory has and then refuse to
// start with it, as EngineHook does with --console and ENGINEHOOK_DATA_DIR. So the Lab asks the program instead of going by its family:
//   Console     whether `run` knows --console, from the program's own help
//   NoDataDir   whether it refuses <PREFIX>DATA_DIR, from its own words: <PREFIX>HOME names its whole data folder then
//   Home        its data folder's setting for a test, on a copy of the save in its layout: never the person's own saves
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
                    if (OperatingSystem.IsWindows() && !Starts(fi.FullName)) return true;
                    if (InHelp(U.Run(fi.FullName, "run --help", fi.DirectoryName, 10000)) is not bool takes) return true;
                    Directory.CreateDirectory(Lab.AppDir); File.AppendAllText(Answers, key + (takes ? "1" : "0") + "\r\n"); return takes;
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); return true; }
        }
        // A program Windows can start. For a file that only begins like one it opens a box of its own ("Unsupported 16-Bit Application") and
        // waits for a click, which held up the whole Windows self-check.
        static bool Starts(string exe)
        {
            using var f = new BinaryReader(File.OpenRead(exe)); if (f.BaseStream.Length < 64 || f.ReadUInt16() != 0x5A4D) return false;
            f.BaseStream.Position = 60; var at = f.ReadUInt32(); if (at + 4 > f.BaseStream.Length) return false;
            f.BaseStream.Position = at; return f.ReadUInt32() == 0x4550;   // "PE"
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
        // Such a fork may keep its frame cap in a settings file in that folder, with no setting for it from outside (EngineHook: 60 fps without
        // the file). The rows it fills in by the graphics card at its first start stay for it to fill in.
        internal static void Uncapped(Engine eng, Func<string, bool> has, string home)
        {
            var name = eng.Env.TrimEnd('_').ToLowerInvariant() + "-settings.ini"; if (!has(name) || !has("fps_cap") || !has("uncapped")) return;
            var lines = new List<string> { "fps_cap = uncapped" }; if (has("first_start")) lines.AddRange(new[] { "internal_resolution", "upscaler", "render_scale", "fsr4_model" }.Where(has).Select(row => row + " = first_start"));
            File.WriteAllText(Path.Combine(home, name), string.Join("\n", lines) + "\n");
        }
        // For a test: <HOME>/saves/7952987A holds what the Lab's save has in 7952987A.
        internal static void Home(Engine eng, string exe, IDictionary<string, string> env, string save, string cache)
        {
            if (!NoDataDir(eng, exe)) return;
            Folders(eng, exe, env, cache); var home = Path.Combine(save, "home"); var from = Path.Combine(save, "7952987A"); var to = Path.Combine(home, "saves", "7952987A");
            Directory.CreateDirectory(to); if (Directory.Exists(from)) U.CopyDir(from, to);
            env[eng.Env + "HOME"] = home; Uncapped(eng, w => ExeWords.Has(exe, w, true), home);
        }
    }
}
