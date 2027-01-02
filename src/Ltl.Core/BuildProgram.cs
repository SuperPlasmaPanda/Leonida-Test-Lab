// A build may ship its game as more than one program: Tequila 0.7.2 has tequila.exe (classic) and native\tequila.exe,
// Suspect 3.0.0 suspect-classic.exe beside another. Their numbers are of two different games, so a run of a program that is
// not the build's main one (the one the Test Lab itself picks in the folder) carries the program's own word in its build's
// name: "tequila-0.7.2 (native)", as the build list has always named a second program. Every page and list joins runs by that name.
// So does one with path tracing on, which costs so much that it is no result of the build as it comes: "tequila-0.8.1 (native, path tracing)".
//   Full      a build's name for a run of this program
//   Bare      that name without the path tracing: the build in the list, which has both
//   NameOf    the same for a saved result (run.json), older ones too as long as the build is still there
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class BuildProgram
    {
        public static string Full(string build, string exe) { var w = WordOf(build, exe); return w == "" || (build ?? "").EndsWith($" ({w})", StringComparison.OrdinalIgnoreCase) ? build : $"{build} ({w})"; }
        public static string NameOf(object run)
        {
            var b = Json.S(run, "benchmark_build"); if (string.IsNullOrEmpty(b)) return Json.S(run, "build");
            // (the build has another name since, or its folder another place: its ID says which one it is, for older runs the program's path)
            if (BuildIds.NameNow(Json.S(run, "build_id"), Regex.Replace(Bare(b), @" \([^()]*\)$", ""), Path.GetDirectoryName(Paths.Local(Json.S(run, "exe") ?? ""))) is string now)
            { var m = Regex.Match(Bare(b), @" \([^()]*\)$"); b = now + m.Value; }
            // (a run made while its build had a name others had too, "native": the program's path says which build it was, MixedUp.cs)
            else if (Json.S(run, "exe") is { Length: > 0 } of && Path.GetDirectoryName(Paths.Local(of)) is { Length: > 0 } at && !Paths.In(at, Lab.Builds)
                && Regex.Replace(Bare(b), @" \([^()]*\)$", "") is var had && U.BuildName(at) is { Length: > 0 } its && !its.Equals(had, StringComparison.OrdinalIgnoreCase) && U.NamesBefore(at).Contains(had, StringComparer.OrdinalIgnoreCase)) b = its;
            b = Full(Bare(b), Json.S(run, "exe"));
            return Asked(run) is not string t ? b : NameWith(b, Json.S(run, "path_tracing") == LeftOut ? "path tracing " + LeftOut : t);
        }
        static string Asked(object run) => Tracing(new[] { "pack_settings", "launcher_settings", "extra_settings" }.SelectMany(k => Json.L(run, k)).Select(Convert.ToString));
        static string NameWith(string b, string t) => b.EndsWith(")") ? $"{b.Substring(0, b.Length - 1)}, {t})" : $"{b} ({t})";
        // A run that asked for path tracing and whose log says the build left it out is neither: a line of its own, that says so.
        internal const string LeftOut = "left out";
        internal static bool WasLeftOut(object run, string dir) => Asked(run) != null && Json.L(Json.Parse(U.Read(Path.Combine(dir, "settings-check.json")) ?? ""), "items").Any(i => Json.S(i, "name") == "Path tracing" && Json.At(i, "ok") is false);
        static readonly Regex Traced = new Regex(@"(?: \(|, )path tracing(?: lite| left out)?\)$", RegexOptions.IgnoreCase);
        public static string Bare(string name) => name != null && Traced.Match(name) is { Success: true } m ? name.Substring(0, m.Index) + (m.Value[0] == ',' ? ")" : "") : name;

        // The path tracing a run asked for, from its settings (the last word on each counts); null: none. A build may have a switch of that
        // name with "lite" as a value; Tequila's PT_LITE=1 turns on both kinds, and it is the full one with the sun or bounced light in it.
        internal static readonly Regex TracingKey = new Regex(@"(^|_)(PT_LITE|PATH_?TRAC(ING|ER))$", RegexOptions.IgnoreCase);
        internal static string Tracing(IEnumerable<string> settings)
        {
            var set = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var l in settings) if (l != null && l.IndexOf('=') is > 0 and var i) set[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            var (key, value) = set.FirstOrDefault(s => TracingKey.IsMatch(s.Key) && s.Value != "" && !Off.IsMatch(s.Value)); if (key == null) return null;
            if (!key.EndsWith("PT_LITE", StringComparison.OrdinalIgnoreCase)) return value.Equals("lite", StringComparison.OrdinalIgnoreCase) ? "path tracing lite" : "path tracing";
            string also(string name) => set.TryGetValue(key.Substring(0, key.Length - 4) + name, out var v) ? v : "";
            return value != "1" ? null : also("ENABLE_SUN") is { Length: > 0 } sun && !Off.IsMatch(sun) || U.TryD(also("GI_BOUNCE_STRENGTH"), out var bounce) && bounce > 0 ? "path tracing" : "path tracing lite";
        }
        static readonly Regex Off = new Regex("^(0|off|false|no|none|disabled)$", RegexOptions.IgnoreCase);

        // Two programs of one build, which came together and go together.
        public static bool OneDownload(KnownBuild a, KnownBuild b) => U.BuildName(a.Dir) is string one && one.Equals(U.BuildName(b.Dir), StringComparison.OrdinalIgnoreCase) && (a.Tested != one || b.Tested != one);

        // Folders that tell nothing about a program, as in U.BuildName, and a source tree's own output (the build list says "source").
        static readonly Regex Generic = new Regex("^(bin|src|build|dist|out|x64|release|debug|target|app|runtime)$", RegexOptions.IgnoreCase);
        internal static readonly Regex Compiled = new Regex(@"[\\/]target[^\\/]*[\\/](release|debug)[\\/]", RegexOptions.IgnoreCase);
        // (made for a kind of processor, Engine.ForThisPc: the same game)
        static readonly Regex ForProcessor = new Regex(@"^(znver\d+|alderlake|avx2|avx512|x86-64-v\d)$", RegexOptions.IgnoreCase);
        // The word that tells a program from its build's main one. "": it is the main one, or nothing tells them apart.
        internal static string Word(string top, string main, string exe)
        {
            if (string.IsNullOrEmpty(main) || string.Equals(main, exe, StringComparison.OrdinalIgnoreCase) || Compiled.IsMatch(exe)) return "";
            string[] folders(string p) => Path.GetDirectoryName(Path.GetRelativePath(top, p)).Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            string name = Path.GetFileNameWithoutExtension(exe), other = Path.GetFileNameWithoutExtension(main); var mains = folders(main);
            if (folders(exe).LastOrDefault(f => !Generic.IsMatch(f) && !f.Equals(name, StringComparison.OrdinalIgnoreCase) && !mains.Contains(f, StringComparer.OrdinalIgnoreCase)) is string folder) return folder;
            // (in one folder: suspect-classic.exe and suspect-native.exe)
            var a = name.Split(new[] { '-', '_', ' ' }, 2); var b = other.Split(new[] { '-', '_', ' ' }, 2);
            return a.Length == 2 && a[0].Equals(b[0], StringComparison.OrdinalIgnoreCase) && !name.Equals(other, StringComparison.OrdinalIgnoreCase) && !ForProcessor.IsMatch(a[1]) ? a[1] : "";
        }

        // Kept in Results\Internal\build-programs.txt ("program|its word"): the folder is looked through once per program, and
        // the results keep their names when the build is deleted.
        static readonly ConcurrentDictionary<string, string> words = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase); static string readFrom; static readonly object gate = new object();
        static string Kept => Lab.R("build-programs.txt");
        // The builds are looked at anew: one replaced in its place can have another first program. One that is gone keeps its word.
        static readonly ConcurrentDictionary<string, bool> again = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        internal static void Forget() { foreach (var k in words.Keys) again[k] = true; }
        static string WordOf(string build, string exe)
        {
            if (string.IsNullOrEmpty(build) || string.IsNullOrEmpty(exe)) return "";
            try
            {
                lock (gate) if (readFrom != Kept) { words.Clear(); foreach (var l in U.Lines(Kept)) { int i = l.LastIndexOf('|'); if (i > 0) words[l.Substring(0, i)] = l.Substring(i + 1).Trim(); } readFrom = Kept; }
                var key = Path.GetFullPath(exe); if (words.TryGetValue(key, out var kept) && (!again.TryRemove(key, out _) || !File.Exists(key))) return kept;
                if (!File.Exists(key)) return "";
                var top = Path.GetDirectoryName(key); while (!string.IsNullOrEmpty(top) && !build.Equals(Path.GetFileName(top), StringComparison.OrdinalIgnoreCase)) top = Path.GetDirectoryName(top);
                if (string.IsNullOrEmpty(top)) return "";
                var word = Word(top, Engine.FindExe(top), key); lock (gate) if (word != kept) { words[key] = word; U.Append(Kept, key + "|" + word + "\r\n"); }   // (the last line about a program counts)
                return word;
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); return ""; }
        }
    }
}
