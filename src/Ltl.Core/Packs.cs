// Build packs: one small text file per kind of build that is not a VIctory fork, kept in the Test Lab's
// GitHub repo (packs\<name>.txt, listed in packs\index.txt) and downloaded only when wanted.
//
// A pack file is lines of key=value:
//   name, shown, platform (xbox | ps5), exe (names, comma), package (the Rust package to compile; none: a ready exe is needed),
//   env (its settings' prefix), console (1: takes --console), victory_kin (1: a VIctory fork with renamed settings),
//   cache_outside_game (1: it treats the game's folder as read-only, so its own files cannot live inside it),
//   press_enter (1: it has no scripted key presses; Enter is sent to its window, and only to that window, through the start screens),
//   set (any number): a setting of its own it is always started with, NAME=value (a test's own line wins),
//   run (its arguments), detect (rules, comma: package:<name>, exe:<file>), needs (tools, comma: rust, git), size, note,
//   system (linux | windows): only read on that system; a linux pack names its programs without .exe, and one may be a script,
//   settings (a program of the build and its arguments): prints the settings the build's launcher would start the game with, as
//     NAME=value lines; read before a run, in place of starting the launcher,
//   prepare: the arguments with which the game's program makes its shaders and ends (run before the first benchmark: BuildPrep.cs),
//   save: the name of its setting for the folder of the saves; uncapped (any number): NAME=value for no frame cap,
//   test (any number): NAME=value as set, but only for a test, not for Play (no intro film, no controller),
//   keys (masks): its INPUT_SCRIPT setting is the presses themselves, not a file of them (KeyScripts.cs),
//   flight: the name of its setting for a control folder that takes Lua scripts, then NAME=value settings it needs for that: the
//     camera flight is flown by a script of the Lab's (ScriptFlight.cs),
//   step (any number, in order): extra build steps, from this fixed list only:
//     skip_if_exists <path>                 stop here when the file is already there
//     read <file> <NAME> <regex>            {NAME} = the regex's first group in that file
//     github_zip <owner/repo> <ref> <dir>   download that commit of a GitHub project into <dir>
//     git_apply <dir> <patch folder>        apply every *.patch there, in name order (git apply)
//     copy_dir <from> <to> | copy_file <from> <to>
//     cargo <dir> <arguments...>            compile with Rust
//   Paths use {build} (the build's folder) and {work} (a scratch folder of the Test Lab) and must stay inside them.
// Nothing else can be run by a pack.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class Packs
    {
        // (a folder inside another: never one outside it)
        static bool Inside(string folder) => folder != "" && !Path.IsPathRooted(folder) && !folder.Split('/', '\\').Contains("..");
        public static string Base => "https://raw.githubusercontent.com/" + Report.Repo + "/main/packs/";
        public static string Dir => Path.Combine(Lab.P("App"), "packs");

        public static Engine Parse(string text)
        {
            var e = new Engine(); var steps = new List<string>(); var sets = new List<string>(); var nocap = new List<string>(); var tests = new List<string>(); string system = "";
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var l = raw.Trim(); if (l == "" || l.StartsWith("#")) continue;
                var kv = l.Split(new[] { '=' }, 2); if (kv.Length != 2) continue; var v = kv[1].Trim();
                Func<string[]> list = () => v.Split(',').Select(x => x.Trim()).Where(x => x != "").ToArray();
                switch (kv[0].Trim().ToLowerInvariant())
                {
                    case "name": e.Name = v.ToLowerInvariant(); break;
                    case "shown": e.Shown = v; break;
                    case "platform": e.Ps5 = v.ToLowerInvariant() == "ps5"; break;
                    case "exe": e.Exes = list(); e.Exe = e.Exes.FirstOrDefault() ?? ""; break;
                    case "package": e.Package = v == "" ? null : v; break;
                    case "env": e.Env = v; break;
                    case "console": e.Console = v == "1"; break;
                    case "victory_kin": e.VictoryKin = v == "1"; break;
                    case "cache_outside_game": e.CacheOutside = v == "1"; break;
                    case "press_enter": e.PressEnter = v == "1"; break;
                    case "set": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*=[^\r\n]*$")) sets.Add(v); break;
                    case "run": e.Run = v; break;
                    case "system": system = v.ToLowerInvariant(); break;
                    case "settings": e.Settings = v; break;
                    case "prepare": e.Prepare = v; break;
                    case "saves_convert": e.SavesConvert = v; break;
                    case "saves_into": if (Inside(v)) e.SavesInto = v; break;
                    case "storage_into": if (Inside(v)) e.StorageInto = v; break;
                    case "save": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*$")) e.Save = v; break;
                    case "keys": e.KeyMasks = v == "masks"; break;
                    case "flight": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*( [A-Z][A-Z0-9_]*=\S*)*$")) e.Flight = v; break;
                    case "test": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*=[^\r\n]*$")) tests.Add(v); break;
                    case "uncapped": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*=[^\r\n]*$")) nocap.Add(v); break;
                    case "detect": e.Detect = list(); break;
                    case "needs": e.Needs = list(); break;
                    case "size": e.Size = v; break;
                    case "note": e.Note = v; break;
                    case "ultrawide": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*$")) e.Ultrawide = v; break;
                    case "shape_size": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*$")) e.ShapeSize = v; break;   // (the build's own size setting, which draws any shape itself: PictureShape.cs)   // (the switch of its built-in VI-Ultrawide add-on: PictureShape.cs)
                    case "step": steps.Add(v); break;
                }
            }
            e.Steps = steps.ToArray(); e.Defaults = sets.Where(x => e.Env != "" && x.StartsWith(e.Env)).ToArray();   // (only its own settings)
            e.InTests = tests.Where(x => e.Env != "" && x.StartsWith(e.Env)).ToArray(); e.NoCap = nocap.Where(x => e.Env != "" && x.StartsWith(e.Env)).ToArray();
            if (system != "" && !system.Equals(Os.Name, StringComparison.OrdinalIgnoreCase)) return null;
            // (a name is a plain word, the exe names plain file names: nothing else is accepted)
            if (!Regex.IsMatch(e.Name, "^[a-z0-9-]{2,24}$") || e.Name == "victory" || e.Exes.Length == 0 || e.Exes.Any(x => !Regex.IsMatch(x, system == "linux" ? @"^[A-Za-z0-9_][A-Za-z0-9._-]*$" : @"^[A-Za-z0-9._-]+\.exe$")) || (e.Package != null && !Regex.IsMatch(e.Package, "^[A-Za-z0-9_-]+$"))) return null;
            if (e.Shown == "") e.Shown = e.Name;
            return e;
        }
        // The packs already on this PC.
        public static List<Engine> Installed()
        {
            var l = new List<Engine>();
            try { if (Directory.Exists(Dir)) foreach (var f in Directory.GetFiles(Dir, "*.txt").OrderBy(x => x)) { if (Path.GetFileName(f).StartsWith("index")) continue; var e = Parse(File.ReadAllText(f)); if (e != null && l.All(x => x.Name != e.Name)) l.Add(e); } } catch { }
            return l;
        }
        // The list of every pack there is (name + how its builds are recognised), from GitHub; kept for a day.
        public static List<Engine> Index()
        {
            var l = new List<Engine>(); string text = null; var cache = Path.Combine(Dir, "index-cache.txt");
            try { if (File.Exists(cache) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(cache)).TotalHours < 24) text = File.ReadAllText(cache); } catch { }
            if (text == null) { try { text = Net.Get(Base + "index.txt"); Directory.CreateDirectory(Dir); File.WriteAllText(cache, text); } catch { try { if (File.Exists(cache)) text = File.ReadAllText(cache); } catch { } } }
            foreach (var block in Regex.Split(text ?? "", @"(?m)^\s*---\s*$")) { var e = Parse(block); if (e != null) l.Add(e); }
            return l;
        }
        // A pack that is not on this PC yet and whose kind of build this folder (or exe) is.
        public static Engine Wanted(string tree, string exe)
        {
            if (Engine.Victory.Matches(tree)) return null;
            var have = Engine.All;
            if (have.Any(e => e != Engine.Victory && e.Matches(tree))) return null;
            if (!string.IsNullOrEmpty(exe) && Engine.OfExe(exe) != null) return null;
            foreach (var e in Index())
            {
                if (have.Any(h => h.Name == e.Name)) continue;
                if (e.Matches(tree) || (!string.IsNullOrEmpty(exe) && e.Exes.Any(x => string.Equals(x, U.Leaf(exe), StringComparison.OrdinalIgnoreCase)))) return e;
            }
            return null;
        }
        public static Engine Install(string name)
        {
            if (!Regex.IsMatch(name ?? "", "^[a-z0-9-]{2,24}$")) return null;
            var text = Net.Get(Base + name + ".txt"); var e = Parse(text); if (e == null || e.Name != name) return null;
            Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, name + ".txt"), text);
            Engine.Reload(); Engine.WriteList(); return Engine.Named(name);
        }
        public static bool Approved(string name) => (", " + Lab.Get("PacksApproved", "") + ",").Replace(" ", "").Contains("," + name + ",");
        public static void Approve(string name) { if (!Approved(name)) Lab.Set("PacksApproved", (Lab.Get("PacksApproved", "") + "," + name).Trim(',')); }

        // Git: one already on this PC, else the small official one (MinGit) into Data\Tools.
        public static string Git(Action<string> progress)
        {
            // (Linux: the system's own; every distribution has it, most have it installed)
            if (Os.Name == "Linux") return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Where(d => d != "").Select(d => Path.Combine(d, "git")).FirstOrDefault(File.Exists) ?? throw new Exception("this build needs Git, and this PC has none: install the package \"git\"");
            var c = new List<string>();
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) try { var t = d.Trim().Trim('"'); if (t != "") c.Add(Path.Combine(t, "git.exe")); } catch { }
            foreach (var v in new[] { "ProgramFiles", "ProgramW6432", "ProgramFiles(x86)" }) { var p = Environment.GetEnvironmentVariable(v); if (!string.IsNullOrEmpty(p)) c.Add(Path.Combine(p, "Git", "cmd", "git.exe")); }
            var mine = Path.Combine(Lab.Tools, "MinGit", "cmd", "git.exe"); c.Add(mine);
            foreach (var f in c) { try { if (File.Exists(f)) return f; } catch { } }
            progress?.Invoke("Downloading Git (about 40 MB)");
            var rel = Json.Parse(Net.Get("https://api.github.com/repos/git-for-windows/git/releases/latest"));
            var asset = Json.L(rel, "assets").FirstOrDefault(a => Regex.IsMatch(Json.S(a, "name") ?? "", @"^MinGit-[\d.]+-64-bit\.zip$"));
            if (asset == null) throw new Exception("no MinGit download was found in Git for Windows' latest release");
            var tmp = Path.Combine(Lab.Tools, "Downloads", "mingit.zip"); Directory.CreateDirectory(Path.GetDirectoryName(tmp));
            Net.Download(Json.S(asset, "browser_download_url"), tmp, (Json.S(asset, "digest") ?? "").Replace("sha256:", ""));   // (GitHub publishes each file's checksum)
            var into = Path.Combine(Lab.Tools, "MinGit"); if (Directory.Exists(into)) Directory.Delete(into, true);
            System.IO.Compression.ZipFile.ExtractToDirectory(tmp, into); try { File.Delete(tmp); } catch { }
            if (!File.Exists(mine)) throw new Exception("Git was downloaded but git.exe is not in it");
            return mine;
        }
    }
}
