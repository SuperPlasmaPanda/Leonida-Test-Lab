// The settings a person chose in a build's own launcher or in its game menu, when it was started without the Lab: a launcher that keeps
// a launcher-config.json (VODKA, Vodka Continued) names the player's data folder there, and the settings.ini in it has them. Play in the
// Lab uses the Lab's own save folder, so without this the game fell back to its defaults (a cap of 60 fps). Their files are only read.
//   Of       the common ones, as the settings Play passes (LARP_FRAME_RATE=120)
//   Folders  where that launcher keeps the player's files, and what can be made again (its shaders)
//   InSave   what was chosen in the game while the Lab played it: it is in the Lab's save folder and goes over the launcher's
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class LauncherSettings
    {
        const string Config = "launcher-config.json";
        static readonly string[] Common = { "FRAME_RATE", "RESOLUTION", "UPSCALER", "UPSCALER_SCALE", "HDR", "VSYNC", "REFLEX", "FRAME_GENERATION", "FRAME_GENERATOR" };

        // wait: read the programs now (a start needs the answer); else, on the window's thread, a program not read yet is asked later.
        internal static List<string> Of(KnownBuild k, bool wait = false, string roaming = null, string save = null)
        {
            var o = new List<string>(); var env = Engine.OfExe(k.Exe)?.Env; if (string.IsNullOrEmpty(env) || !File.Exists(k.Exe)) return o;
            try
            {
                if (Folders(SetUp.MadeFrom(k.Exe) ?? k.Exe, wait, roaming)?.Data is not string data) return o;
                var ini = IniIn(data); var passedAs = Passed(ini, env);
                foreach (var (key, value) in Chosen(ini))
                {
                    var name = passedAs.TryGetValue(key, out var said) ? said : env + key.ToUpperInvariant();
                    if (Common.Contains(name.Substring(env.Length)) && InSave(key, save) == null && ExeWords.Names(k.Exe, name, wait)) o.Add(name + "=" + value);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException || e is ArgumentException) { Diagnostics.Skipped(e); }
            return o;
        }
        internal static string InSave(string key, string save = null)
        {
            try { return Chosen(IniIn(save ?? Lab.MySave)).TryGetValue(key, out var v) ? v : null; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        static string IniIn(string data) => Path.Combine(data, "7952987A", "settings.ini");
        // The start setting of each key, as the file itself tells it: "LARP_VSYNC wins over it." stands above live_vsync. One it doesn't tell has the key's own name.
        static Dictionary<string, string> Passed(string ini, string env)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); string said = null; if (!File.Exists(ini)) return d;
            foreach (var l in File.ReadAllLines(ini))
                if (Regex.Match(l, @"^\s*[;#].*\b(" + Regex.Escape(env) + @"[A-Z0-9_]+) wins over it") is { Success: true } m) said = m.Groups[1].Value;
                else if (l.Trim() == "") said = null;
                else if (said != null && Regex.Match(l, @"^\s*(\w+)\s*=") is { Success: true } key) { d[key.Groups[1].Value] = said; said = null; }
            return d;
        }
        // ("default" and an empty value are no choice; written twice, the last counts, as for the game)
        static Dictionary<string, string> Chosen(string ini)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); if (!File.Exists(ini)) return d;
            foreach (var l in File.ReadAllLines(ini))
                if (Regex.Match(l, @"^\s*([A-Za-z0-9_]+)\s*=\s*([^;#]*?)\s*([;#].*)?$") is { Success: true } m) { var v = m.Groups[2].Value; if (v == "" || v.Equals("default", StringComparison.OrdinalIgnoreCase)) d.Remove(m.Groups[1].Value); else d[m.Groups[1].Value] = v; }
            return d;
        }

        // The launcher's config lies beside it (a portable one), or in a folder of the person's %APPDATA% whose name the launcher holds.
        // program: one of the build's download. Null: this build has no such launcher, or it was never opened here.
        internal static (string Data, string Cache)? Folders(string program, bool wait, string roaming = null)
        {
            roaming ??= Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); var folders = Around(program).ToList();
            var at = folders.FirstOrDefault(f => File.Exists(Path.Combine(f, Config)));
            if (at == null)
            {
                if (roaming == "" || !Directory.Exists(roaming)) return null;
                var configs = Directory.GetDirectories(roaming).Where(d => File.Exists(Path.Combine(d, Config))).ToList(); if (configs.Count == 0) return null;
                var programs = folders.SelectMany(f => Directory.GetFiles(f, "*.exe")).Where(f => new FileInfo(f).Length < 256L << 20).ToList();
                at = configs.FirstOrDefault(d => programs.Any(p => ExeWords.Has(p, Path.GetFileName(d), wait))); if (at == null) return null;
            }
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(at, Config)));
            string named(string name) => json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("paths", out var paths) && paths.ValueKind == JsonValueKind.Object && paths.TryGetProperty(name, out var dir)
                && dir.ValueKind == JsonValueKind.String && dir.GetString() is { Length: > 0 } folder && Path.IsPathRooted(folder) ? folder : null;
            return (named("dataDir") ?? Path.Combine(at, "data"), named("cacheDir") ?? Path.Combine(at, "cache"));
        }
        // The folder of the program and the one above.
        static IEnumerable<string> Around(string program)
        {
            var bin = Path.GetDirectoryName(program); if (!Directory.Exists(bin)) yield break; yield return bin;
            if (Path.GetDirectoryName(bin) is string up && !SettingsStudy.IsEveryones(up)) yield return up;
        }
    }
}
