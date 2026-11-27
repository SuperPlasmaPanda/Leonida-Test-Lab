// The programs that run GTA VI on a PC ("engines"). VIctory and its forks are built into the Test Lab.
// Every other kind (XCL, ScarlettPort, Vilocity, AnyXboxX, Kelvaroq, the PS5 ones) is a "build pack": a small
// text file in the Test Lab's GitHub repo (packs\<name>.txt) that is downloaded only when a build of that kind
// is added and the user agrees. A pack says what the program is called, how it is started, which tools it needs
// and, when its own guide has extra build steps, those steps from a short fixed list (see Packs.cs).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    class Engine
    {
        public string Name = "", Shown = "", Exe = "", Package, Run = "", Env = "", Note = "", Size = "";
        public string[] Exes = new string[0], Detect = new string[0], Needs = new string[0], Steps = new string[0], Defaults = new string[0];
        public bool Ps5, Console, VictoryKin, CacheOutside, PressEnter;
        // {gamefile} the Xbox game's exe, {game} its folder, {eboot} the PS5 game's eboot.bin, {ps5} its folder, {args} the test's own arguments
        public static readonly Engine Victory = new Engine { Name = "victory", Shown = "VIctory", Exe = "victory.exe", Exes = new[] { "victory.exe" }, Package = "victory", Env = "VICTORY_", Console = true,
            Run = "run \"{gamefile}\" --execute {args}", Note = "Xbox Series files; VIctory and every fork of it (built into the Test Lab)", Detect = new[] { "package:victory" }, Needs = new[] { "rust" } };

        static Engine[] all;
        public static Engine[] All { get { return all ?? (all = new[] { Victory }.Concat(Packs.Installed()).ToArray()); } }
        public static void Reload() { all = null; }

        public static Engine Named(string n) => All.FirstOrDefault(e => string.Equals(e.Name, (n ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        public static Engine OfExe(string exe) { var f = Path.GetFileName(exe ?? ""); return All.FirstOrDefault(e => e.Exes.Any(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase))); }
        public static bool IsGameExe(string exe) => OfExe(exe) != null;
        public static IEnumerable<string> ProcNames => All.SelectMany(e => e.Exes).Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase);

        // Does a folder hold this kind of build? Rules: "package:<name>" (a Rust project with a folder apps\<name> or
        // crates\<name>, or whose own package is <name>) and "exe:<file>" (that file somewhere in it).
        public bool Matches(string tree)
        {
            if (!Directory.Exists(tree ?? "")) return false;
            foreach (var rule in Detect)
            {
                var kv = rule.Split(new[] { ':' }, 2); if (kv.Length != 2) continue; var v = kv[1].Trim();
                try
                {
                    if (kv[0] == "package")
                    {
                        var cargo = Path.Combine(tree, "Cargo.toml"); if (!File.Exists(cargo)) continue;
                        if (Directory.Exists(Path.Combine(tree, "apps", v)) || Directory.Exists(Path.Combine(tree, "crates", v)) || Regex.IsMatch(File.ReadAllText(cargo), "(?m)^name\\s*=\\s*\"" + Regex.Escape(v) + "\"")) return true;
                    }
                    else if (kv[0] == "exe" && FindFile(tree, v) != null) return true;
                }
                catch { }
            }
            return false;
        }
        static string FindFile(string tree, string name)
        {
            try { return Directory.GetFiles(tree, name, SearchOption.AllDirectories).Where(p => !p.Contains(@"\deps\") && !p.Contains(@"\build\CMakeFiles")).OrderBy(p => p.Length).FirstOrDefault(); } catch { return null; }
        }
        // A ready game exe somewhere in a folder (the shortest path wins), of this engine or of any.
        public static string FindExe(string tree, Engine only = null)
        {
            if (!Directory.Exists(tree ?? "")) return null;
            foreach (var e in only != null ? new[] { only } : All) foreach (var x in e.Exes) { var f = FindFile(tree, x); if (f != null) return f; }
            return null;
        }
        // The engine of a build's folder, among the built-in one and the packs already on this PC.
        public static Engine OfTree(string tree, string kind = null, string exe = null)
        {
            var k = Named(kind); if (k != null) return k;
            if (!string.IsNullOrEmpty(exe) && OfExe(exe) != null) return OfExe(exe);
            if (Victory.Matches(tree)) return Victory;
            foreach (var e in All) if (e != Victory && e.Matches(tree)) return e;
            var f = FindExe(tree); return f != null ? OfExe(f) : Victory;
        }
        // Where a build keeps its own files (shader caches, saves of its own). Normally Data\Cache\<build>. An engine that
        // treats the game's folder as read-only (XCL) cannot load its files from inside it: when the Test Lab itself sits
        // inside the game's folder, that engine's cache is kept beside the game's folder ("<the folder above the game>\
        // Leonida Test Lab cache\<build>"); one made inside before is moved there. `moved`: told when that happened.
        public string CacheDir(string build, Action<string> moved = null)
        {
            var inside = Path.Combine(Lab.Cache, build);
            try
            {
                var gf = (GameFolder ?? "").TrimEnd('\\');
                if (CacheOutside && gf != "" && (inside + "\\").StartsWith(gf + "\\", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(gf) != null)
                {
                    var outside = Path.Combine(Path.GetDirectoryName(gf), "Leonida Test Lab cache", build);
                    if (Directory.Exists(inside) && !Directory.Exists(outside)) { Directory.CreateDirectory(Path.GetDirectoryName(outside)); Directory.Move(inside, outside); moved?.Invoke(outside); }
                    Directory.CreateDirectory(outside); return outside;
                }
            }
            catch { }
            Directory.CreateDirectory(inside); return inside;
        }
        public string Built(string tree, string target = null) => Path.Combine(target ?? Path.Combine(tree, "target"), "release", Exe);
        public string GameFolder => Ps5 ? Lab.Ps5Dir : Lab.GameDir;
        public bool GameOk => Ps5 ? Lab.Ps5Ok(Lab.Ps5Dir) : Lab.GameOk(Lab.GameDir);
        public string Missing => Ps5 ? "the PS5 game folder is not set (the cog, \"PS5 game folder\": the folder with eboot.bin in it)" : "the game folder is not set (the folder with game_scarlett_master.exe in it)";
        public string Args(string template, IEnumerable<string> extra)
        {
            var t = string.IsNullOrWhiteSpace(template) ? Run : template; var a = string.Join(" ", extra ?? new string[0]);
            bool had = t.Contains("{args}");
            t = t.Replace("{gamefile}", Path.Combine(Lab.GameDir ?? "", "game_scarlett_master.exe")).Replace("{game}", Lab.GameDir ?? "")
                 .Replace("{eboot}", Path.Combine(Lab.Ps5Dir ?? "", "eboot.bin")).Replace("{ps5}", Lab.Ps5Dir ?? "").Replace("{args}", a);
            return (had ? t : t + " " + a).Trim();
        }
        // What a pack brings, in plain words (for the question before it is downloaded).
        public string NeedsText()
        {
            var l = new List<string>();
            foreach (var n in Needs)
            {
                if (n == "rust") l.Add("Rust and the Microsoft C++ libraries (about 1.2 GB, from rust-lang.org and Microsoft; skipped if already here)");
                else if (n == "git") l.Add("Git (about 40 MB, from Git for Windows' own releases; skipped if Git is already on this PC)");
                else l.Add(n);
            }
            return l.Count == 0 ? "nothing else" : string.Join("; ", l);
        }
        public static void WriteList()
        {
            try
            {
                var l = new List<string> { "Engines on this PC (read-only: written by the app when it starts).", "VIctory is built in. Every other kind is a build pack from the Test Lab's GitHub repo (packs\\<name>.txt), downloaded when a build of that kind is added.",
                    "A build's engine is found from its files. A test can override it with KIND=<name>, EXE=<full path> and RUN=<arguments>.",
                    "In RUN: {gamefile} = the Xbox game's exe, {game} = its folder, {eboot} = the PS5 game's eboot.bin, {ps5} = its folder, {args} = the test's ARGS.", "" };
                foreach (var e in All) { l.Add("[" + e.Name + "] " + e.Shown + (e == Victory ? "" : "  (build pack)")); l.Add("  exe: " + string.Join(", ", e.Exes)); l.Add("  starts as: <exe> " + e.Run); l.Add("  settings: " + e.Env + "NAME=value lines"); l.Add("  compiled by the Test Lab: " + (e.Package != null ? "yes (cargo build --release -p " + e.Package + ")" : "no, add a ready exe")); if (e.Steps.Length > 0) l.Add("  extra build steps: " + e.Steps.Length); l.Add("  " + e.Note); l.Add(""); }
                var dir = Lab.P("App"); if (Directory.Exists(dir)) File.WriteAllLines(Path.Combine(dir, "engines.txt"), l);
            }
            catch { }
        }
    }
}
