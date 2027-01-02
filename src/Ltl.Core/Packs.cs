// Build packs: one small text file per kind of build that is not a VIctory fork, kept in the Test Lab's
// GitHub repo (packs\<name>.txt, listed in packs\index.txt) and downloaded only when wanted.
//
// A pack file is lines of key=value:
//   name, shown, platform (xbox | ps5), exe (names, comma; exe_4_1: the same, for a pack that a Lab before 4.1 would start wrongly and so must not read), package (the Rust package to compile; none: a ready exe is needed),
//   env (its settings' prefix), console (1: takes --console), victory_kin (1: a VIctory fork with renamed settings),
//   cache_outside_game (1: it treats the game's folder as read-only, so its own files cannot live inside it),
//   press_enter (1: it has no scripted key presses; Enter is sent to its window, and only to that window, through the start screens),
//   press_pad (1: its start screens take a controller alone; a pad that nobody holds presses A for each of those Enters),
//   home: the folder under the person's own where the build keeps everything (AppData/Local/<name>): a test gives it a home of its own
//     (OwnHome.cs), with home_copy (names, comma: copied there once from the person's), home_needs (names a start can't do without),
//     home_fresh (names put back as they first were before each start), home_saves (the folder of its saves in there),
//   saves_layout: the name of that folder's layout, where the Lab can write it (SaveLayout.Writers),
//   ini_file, ini (any number): its settings file in that folder, and what a test writes into it, [section] key = value,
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
//     git_commit <address> <commit> <dir>   the same from any site, with Git: the whole name of the commit is needed, and Git checks
//                                           that the files are that commit's, so a copy of a project that is gone will do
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
        // A pack's text (or the list's: "index") as GitHub has it. A preview is ahead of GitHub, whose packs lack what its own version
        // reads from them: it uses the ones it was built with.
        internal static string Newest(string name)
        {
            if (Report.Preview) using (var s = typeof(Packs).Assembly.GetManifestResourceStream("Ltl.pack." + name + ".txt")) if (s != null) using (var r = new StreamReader(s)) return r.ReadToEnd();
            return Net.Get(Base + name + ".txt");
        }

        // anySystem: read a pack of the other system too (a Lab folder Windows and Linux share: Refresh)
        public static Engine Parse(string text, bool anySystem = false)
        {
            var e = new Engine(); var steps = new List<string>(); var sets = new List<string>(); var nocap = new List<string>(); var tests = new List<string>(); var own = new List<string>(); var play = new List<string>(); var values = new List<string>(); var ini = new List<string>(); string system = "";
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var l = raw.Trim(); if (l == "" || l.StartsWith("#")) continue;
                var kv = l.Split(new[] { '=' }, 2); if (kv.Length != 2) continue; var v = kv[1].Trim();
                // (names in a folder: plain ones only)
                Func<string[]> names = () => v.Split(',').Select(x => x.Trim()).Where(OwnHome.Plain).ToArray();
                Func<string[]> list = () => v.Split(',').Select(x => x.Trim()).Where(x => x != "").ToArray();
                switch (kv[0].Trim().ToLowerInvariant())
                {
                    case "name": e.Name = v.ToLowerInvariant(); break;
                    case "shown": e.Shown = v; break;
                    case "platform": e.Ps5 = v.ToLowerInvariant() == "ps5"; break;
                    case "exe": case "exe_4_1": e.Exes = list(); e.Exe = e.Exes.FirstOrDefault() ?? ""; break;
                    case "package": e.Package = v == "" ? null : v; break;
                    case "env": e.Env = v; break;
                    case "console": e.Console = v == "1"; break;
                    case "victory_kin": e.VictoryKin = v == "1"; break;
                    case "cache_outside_game": e.CacheOutside = v == "1"; break;
                    case "press_enter": e.PressEnter = v == "1"; break;
                    case "press_pad": e.PressPad = v == "1"; break;
                    case "home": if (Inside(v)) e.Home = v; break;
                    case "home_copy": e.HomeCopy = names(); break;
                    case "home_fresh": e.HomeFresh = names(); break;
                    case "home_needs": e.HomeNeeds = names(); break;
                    case "home_saves": if (OwnHome.Plain(v)) e.HomeSaves = v; break;
                    case "saves_layout": e.SavesLayout = v; break;
                    case "ini_file": if (OwnHome.Plain(v)) e.IniFile = v; break;
                    case "ini": if (OwnHome.Line(v) != null) ini.Add(v); break;
                    case "set": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*=[^\r\n]*$")) sets.Add(v); break;
                    case "run": e.Run = v; break;
                    case "system": system = v.ToLowerInvariant(); break;
                    case "settings": e.Settings = v; break;
                    case "prepare": e.Prepare = v; break;
                    case "saves_convert": e.SavesConvert = v; break;
                    case "saves_into": if (Inside(v)) e.SavesInto = v; break;
                    case "storage_into": if (Inside(v)) e.StorageInto = v; break;
                    case "save": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*$")) e.Save = v; break;
                    case "locked_tests": e.LockedTests = v == "1"; break;
                    case "keys": e.KeyMasks = v == "masks"; break;
                    case "flight": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*( [A-Z][A-Z0-9_]*=\S*)*$")) e.Flight = v; break;
                    case "test": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*=[^\r\n]*$")) tests.Add(v); break;
                    case "play": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*=[^\r\n]*$")) play.Add(v); break;
                    case "exact_screen": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*=\S+( [A-Z][A-Z0-9_]*=\S+)*$")) e.ExactScreen = v; break;
                    case "own": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*=[^\r\n]*$")) own.Add(v); break;   // (what the build does when the setting is not given)
                    case "values": if (Regex.IsMatch(v, @"^[A-Z][A-Z0-9_]*=[A-Za-z0-9_.-]+(,[A-Za-z0-9_.-]+)*$")) values.Add(v); break;
                    case "starter": if (Inside(v)) e.Starter = v; break;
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
            e.Steps = steps.ToArray(); e.Ini = ini.ToArray(); e.Defaults = sets.Where(x => e.Env != "" && x.StartsWith(e.Env)).ToArray();   // (only its own settings)
            e.InPlay = play.Where(x => e.Env != "" && x.StartsWith(e.Env)).ToArray();
            e.Values = values.Where(x => e.Env != "" && x.StartsWith(e.Env)).ToArray(); e.Own = own.Where(x => e.Env != "" && x.StartsWith(e.Env)).ToArray();
            e.InTests = tests.Where(x => e.Env != "" && x.StartsWith(e.Env)).ToArray(); e.NoCap = nocap.Where(x => e.Env != "" && x.StartsWith(e.Env)).ToArray();
            if (!anySystem && system != "" && !system.Equals(Os.Name, StringComparison.OrdinalIgnoreCase)) return null;
            // (a name is a plain word, the exe names plain file names: nothing else is accepted)
            if (!Regex.IsMatch(e.Name, "^[a-z0-9-]{2,24}$") || e.Name == "victory" || e.Exes.Length == 0 || e.Exes.Any(x => !Regex.IsMatch(x, system == "linux" ? @"^[A-Za-z0-9_][A-Za-z0-9._-]*$" : @"^[A-Za-z0-9._-]+\.exe$")) || (e.Package != null && !Regex.IsMatch(e.Package, "^[A-Za-z0-9_-]+$"))) return null;
            if (e.Shown == "") e.Shown = e.Name;
            return e;
        }
        // The pack files on this PC, each with when it was written.
        public static string Stamp()
        {
            try { return !Directory.Exists(Dir) ? "" : string.Join(";", new DirectoryInfo(Dir).GetFiles("*.txt").Where(f => !f.Name.StartsWith("index") && f.Name != "refresh-stamp.txt").OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => f.Name + "|" + f.LastWriteTimeUtc.Ticks)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ""; }
        }
        // The packs already on this PC.
        public static List<Engine> Installed()
        {
            var l = new List<Engine>();
            try { if (Directory.Exists(Dir)) foreach (var f in Directory.GetFiles(Dir, "*.txt").OrderBy(x => x)) { if (Path.GetFileName(f).StartsWith("index")) continue; var e = Parse(File.ReadAllText(f)); if (e != null && l.All(x => x.Name != e.Name)) l.Add(e); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return l;
        }
        // The list of every pack there is (name + how its builds are recognised), from GitHub; kept for a day.
        public static List<Engine> Index()
        {
            var l = new List<Engine>(); string text = null; var cache = Path.Combine(Dir, "index-cache.txt");
            try { if (File.Exists(cache) && !Report.Preview && (DateTime.UtcNow - File.GetLastWriteTimeUtc(cache)).TotalHours < 24) text = File.ReadAllText(cache); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (text == null) { try { text = Newest("index"); Directory.CreateDirectory(Dir); File.WriteAllText(cache, text); } catch { try { if (File.Exists(cache)) text = File.ReadAllText(cache); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } }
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
        internal static Func<string, string> Download = Newest;   // (a check hands out its own pack)
        public static Engine Install(string name)
        {
            if (!Regex.IsMatch(name ?? "", "^[a-z0-9-]{2,24}$")) return null;
            var text = Download(name); var e = Parse(text); if (e == null || e.Name != name) return null;
            Directory.CreateDirectory(Dir); Put(Dir, name, text);
            Engine.Reload(); Engine.WriteList(); return Engine.Named(name);
        }

        // Refresh: a pack you agreed to gets the newer copy of itself from GitHub, so a fix to a pack reaches every Test Lab.
        // Checked at most every 6 hours (when the runner starts and before a test). The new copy must read as a pack of the
        // same name, or the one on this PC stays. Every change goes to the events with its lines; the copy it replaces is
        // kept in packs/old. A pack that was edited on this PC (its text no longer the one that came from GitHub: <name>.github)
        // is never replaced: the events say so at each check.
        static readonly object refreshing = new object();
        public static void Refresh(Action<string> say, bool now = false) { if (Refresh(Dir, Approved, Newest, say, now || Report.Preview)) { Engine.Reload(); Engine.WriteList(); } }
        // (true: a pack was replaced)
        internal static bool Refresh(string dir, Func<string, bool> approved, Func<string, string> get, Action<string> say, bool now)
        {
            lock (refreshing)
            {
                var stamp = Path.Combine(dir, "refresh-stamp.txt");
                try { if (!now && File.Exists(stamp) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(stamp)).TotalHours < 6) return false; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (!Directory.Exists(dir)) return false;
                bool changed = false;
                foreach (var file in Directory.GetFiles(dir, "*.txt").OrderBy(x => x))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (!Regex.IsMatch(name, "^[a-z0-9-]{2,24}$") || !approved(name)) continue;
                    string mine, theirs;
                    try { mine = File.ReadAllText(file); } catch { continue; }
                    var from = Path.Combine(dir, name + ".github");
                    var was = File.Exists(from) ? File.ReadAllText(from).Trim() : null;
                    // (GitHub's own text without its checksum: the Lab was closed between the two)
                    bool already() { try { return Norm(get(name)) == Norm(mine); } catch (Exception skipped) { Diagnostics.Skipped(skipped); return false; } }
                    if (was != null && was != Hash(mine) && !already())
                    { say($"build pack {name}: edited on this PC, so it is not replaced by GitHub's copy (delete {Words.Folder("packs\\")}{name}.github to let it be)"); continue; }
                    try { theirs = get(name); }
                    catch (System.Net.WebException e) when (e.Response == null) { say($"build packs: GitHub could not be reached, none was checked ({e.Message})"); break; }   // (no network: one line, not one a pack)
                    catch (Exception e) { say($"build pack {name}: GitHub's copy could not be read, the one on this PC stays ({e.Message})"); continue; }
                    if (Norm(theirs) == Norm(mine)) { if (was != Hash(mine)) File.WriteAllText(from, Hash(mine)); continue; }
                    var e2 = Parse(theirs, anySystem: true);
                    if (e2 == null || e2.Name != name) { say($"build pack {name}: GitHub's copy does not read as the {name} pack; the one on this PC stays"); continue; }
                    var old = Path.Combine(dir, "old"); Directory.CreateDirectory(old);
                    File.Copy(file, Path.Combine(old, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.txt"), true);
                    Put(dir, name, theirs); changed = true;
                    say($"build pack {name}: updated from GitHub ({Lines(mine, theirs)}); the one before is in {Words.Folder("packs\\old")}");
                }
                try { File.WriteAllText(stamp, DateTime.Now.ToString("s")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                return changed;
            }
        }
        // (the pack's text, and beside it the checksum of the text that came from GitHub)
        static void Put(string dir, string name, string text)
        {
            var file = Path.Combine(dir, name + ".txt"); var tmp = file + ".new";
            File.WriteAllText(tmp, text); File.Move(tmp, file, true);   // (whole or not at all, also on a full disk)
            File.WriteAllText(Path.Combine(dir, name + ".github"), Hash(text));
        }
        static string Norm(string t) => (t ?? "").Replace("\r", "").Trim();
        static string Hash(string t) { using (var h = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(Norm(t)))).Replace("-", ""); }
        // (what changed, as its lines: + new, - gone)
        static string Lines(string a, string b)
        {
            Func<string, List<string>> ls = t => Norm(t).Split('\n').Select(x => x.Trim()).Where(x => x != "" && !x.StartsWith("#")).ToList();
            var x1 = ls(a); var x2 = ls(b);
            var d = x2.Except(x1).Select(x => "+ " + x).Concat(x1.Except(x2).Select(x => "- " + x)).ToList();
            return d.Count == 0 ? "only its notes changed" : string.Join("; ", d.Take(12)) + (d.Count > 12 ? $"; and {d.Count - 12} more" : "");
        }
        public static bool Approved(string name) => (", " + Lab.Get("PacksApproved", "") + ",").Replace(" ", "").Contains("," + name + ",");
        public static void Approve(string name) { if (!Approved(name)) Lab.Set("PacksApproved", (Lab.Get("PacksApproved", "") + "," + name).Trim(',')); }

        static string OwnGit => Path.Combine(Lab.Tools, "MinGit", "cmd", "git.exe");
        // The Git already on this PC, or null.
        public static string GitHere()
        {
            if (Os.Name == "Linux") return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Where(d => d != "").Select(d => Path.Combine(d, "git")).FirstOrDefault(File.Exists);
            var c = new List<string>();
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) try { var t = d.Trim().Trim('"'); if (t != "") c.Add(Path.Combine(t, "git.exe")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            foreach (var v in new[] { "ProgramFiles", "ProgramW6432", "ProgramFiles(x86)" }) { var p = Environment.GetEnvironmentVariable(v); if (!string.IsNullOrEmpty(p)) c.Add(Path.Combine(p, "Git", "cmd", "git.exe")); }
            c.Add(OwnGit);
            foreach (var f in c) { try { if (File.Exists(f)) return f; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            return null;
        }
        // Git: one already on this PC, else the small official one (MinGit) into Data\Tools.
        public static string Git(Action<string> progress)
        {
            var here = GitHere(); if (here != null) return here;
            // (Linux: the system's own; every distribution has it, most have it installed)
            if (Os.Name == "Linux") throw new Exception("this build needs Git, and this PC has none: install the package \"git\"");
            progress?.Invoke("Downloading Git (about 40 MB)");
            var rel = Json.Parse(Net.Get("https://api.github.com/repos/git-for-windows/git/releases/latest"));
            var asset = Json.L(rel, "assets").FirstOrDefault(a => Regex.IsMatch(Json.S(a, "name") ?? "", @"^MinGit-[\d.]+-64-bit\.zip$"));
            if (asset == null) throw new Exception("no MinGit download was found in Git for Windows' latest release");
            var tmp = Path.Combine(Lab.Tools, "Downloads", "mingit.zip"); Directory.CreateDirectory(Path.GetDirectoryName(tmp));
            Net.Download(Json.S(asset, "browser_download_url"), tmp, (Json.S(asset, "digest") ?? "").Replace("sha256:", ""));   // (GitHub publishes each file's checksum)
            // (unpacked beside its place first: a copy cut off half way has its git.exe already and would be taken for a whole one)
            var into = Path.Combine(Lab.Tools, "MinGit"); var part = into + ".new"; foreach (var d in new[] { into, part }) if (Directory.Exists(d)) Directory.Delete(d, true);
            System.IO.Compression.ZipFile.ExtractToDirectory(tmp, part); Directory.Move(part, into); try { File.Delete(tmp); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (!File.Exists(OwnGit)) throw new Exception("Git was downloaded but git.exe is not in it");
            return OwnGit;
        }
    }
}
