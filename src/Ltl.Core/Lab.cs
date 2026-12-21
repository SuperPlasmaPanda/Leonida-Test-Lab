// The Test Lab's folders, read from Settings.txt next to the program.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    public static class Lab
    {
        public static string Root;      // the Test Lab's main folder (where the program is)
        public static string AppDir;    // App\ (deck pictures, PresentMon, the camera-turn script)
        public static string Results;   // Results\Internal
        public static string Export;    // Results
        public static string Tools, Builds, GameDir, Ps5Dir = "", CfgFile;
        public static string Data;      // Data\: everything but the program itself and its guides
        public static string Cache, BenchSave, MySave;
        static readonly string[] Moved = { "App", "Results", "Builds", "Cache", "Tools", "Benchmark save", "My save" };
        // A folder of the Test Lab: in Data\ (or, while one from before Data\ existed could not be moved yet, where it was).
        public static string P(string name) { var inData = Path.Combine(Data, name); var old = Path.Combine(Root, name); return Directory.Exists(inData) || !Directory.Exists(old) ? inData : old; }
        // Folders from before there was a Data folder are moved into it (once, when the window starts), and
        // the paths the Test Lab kept of them follow.
        public static void MoveIntoData()
        {
            try
            {
                bool any = false; Directory.CreateDirectory(Data);
                foreach (var n in Moved)
                {
                    var old = Path.Combine(Root, n); var now = Path.Combine(Data, n);
                    if (!Directory.Exists(old) || Directory.Exists(now)) continue;
                    try { Directory.Move(old, now); any = true; } catch { }
                }
                Init(Root);
                if (!any) return;
                Func<string, string> mark = s => System.Text.RegularExpressions.Regex.Replace(s, @"[:\\/ ]+", "_");
                var files = Directory.Exists(R("launchers")) ? Directory.GetFiles(R("launchers"), "*.txt").ToList() : new System.Collections.Generic.List<string>();
                if (File.Exists(R("selected-build.txt"))) files.Add(R("selected-build.txt"));
                foreach (var f in files)
                {
                    try
                    {
                        var text = File.ReadAllText(f); var t2 = text; var name = Path.GetFileName(f); var n2 = name;
                        foreach (var n in Moved)
                        {
                            if (!Directory.Exists(Path.Combine(Data, n))) continue;
                            string a = Path.Combine(Root, n), b = Path.Combine(Data, n);
                            t2 = System.Text.RegularExpressions.Regex.Replace(t2, System.Text.RegularExpressions.Regex.Escape(a) + @"(?=[\\/]|\r|\n|$)", b.Replace("$", "$$"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            if (n2.StartsWith(mark(a) + "_", StringComparison.OrdinalIgnoreCase)) n2 = mark(b) + n2.Substring(mark(a).Length);
                        }
                        if (t2 != text) File.WriteAllText(f, t2);
                        if (n2 != name) { var to = Path.Combine(Path.GetDirectoryName(f), n2); if (!File.Exists(to)) File.Move(f, to); }
                    }
                    catch { }
                }
            }
            catch { }
        }
        public static string Queue => Path.Combine(Results, "queue");
        // The queue files in a folder: only *.txt. A writer from outside writes <name>.tmp and renames it to .txt, so a
        // half-written file is never read. (Windows' "*.txt" also matches ".txtx"-like names: those are left out too.)
        public static string[] QueueFiles(string dir) => Directory.Exists(dir) ? Directory.GetFiles(dir, "*.txt").Where(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).ToArray() : new string[0];
        public static string Paused => Path.Combine(Results, "queue-paused");

        public static void Init(string root = null)
        {
            Root = root ?? AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Data = Path.Combine(Root, "Data");
            AppDir = P("App");
            Export = P("Results"); Results = Path.Combine(Export, "Internal");
            Tools = P("Tools"); Builds = P("Builds"); Cache = P("Cache"); BenchSave = P("Benchmark save"); MySave = P("My save"); GameDir = Path.GetDirectoryName(Root);
            CfgFile = Path.Combine(Root, "Settings.txt");
            if (File.Exists(CfgFile))
            {
                foreach (var l in U.Lines(CfgFile))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(l, @"^\s*(ResultsDir|ToolsDir|GameDir|BuildsDir|Ps5Dir)\s*=\s*(.+?)\s*$");
                    if (!m.Success) continue;
                    var v = m.Groups[2].Value.Trim('"'); if (!Path.IsPathRooted(v)) v = Path.GetFullPath(Path.Combine(Root, v));
                    switch (m.Groups[1].Value) { case "ResultsDir": Results = v; break; case "ToolsDir": Tools = v; break; case "GameDir": GameDir = v; break; case "BuildsDir": Builds = v; break; case "Ps5Dir": Ps5Dir = v; break; }
                }
            }
            Directory.CreateDirectory(Queue);
        }
        public static bool GameOk(string dir) => File.Exists(Path.Combine(dir ?? "", "game_scarlett_master.exe"));
        // The PS5 version's files: a folder with eboot.bin in it (as a PS5 dump is laid out).
        public static bool Ps5Ok(string dir) => !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "eboot.bin"));
        public static void SetPs5Dir(string dir)
        {
            Ps5Dir = dir ?? "";
            EditCfg(l => { l.RemoveAll(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"^\s*Ps5Dir\s*=")); if (Ps5Dir != "") l.Add("Ps5Dir=" + Ps5Dir); });
        }
        public static void SetGameDir(string dir)
        {
            GameDir = dir;
            EditCfg(l => { l.RemoveAll(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"^\s*GameDir\s*=")); l.Add("GameDir=" + dir); });
        }
        // The Test Lab's own options, in Settings.txt beside the folders ("Name=value").
        public static string Get(string key, string fallback)
        {
            // (read for real: while it is being swapped in it can be missing or held for a moment, which is not "no option")
            string[] lines = null;
            for (int i = 0; lines == null && i < 10; i++)
            {
                try { if (File.Exists(CfgFile)) { using (var fs = new FileStream(CfgFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var rd = new StreamReader(fs)) lines = rd.ReadToEnd().Replace("\r", "").Split('\n'); } else if (i >= 1) return fallback; }   /* (shared for delete: a writer swapping the file in never fails because of a reader) */ catch (IOException) { } catch (UnauthorizedAccessException) { }
                if (lines == null) System.Threading.Thread.Sleep(30);
            }
            if (lines == null) return fallback;
            foreach (var l in lines) { var t = l.Trim(); if (t.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) return t.Substring(key.Length + 1).Trim(); }
            return fallback;
        }
        public static int GetInt(string key, int fallback, int lo, int hi) { int v; return int.TryParse(Get(key, ""), out v) ? Math.Max(lo, Math.Min(hi, v)) : fallback; }
        public static void Set(string key, string value)
        {
            SetMany(new Dictionary<string, string> { [key] = value });
        }

        public static void SetMany(Dictionary<string, string> values)
        {
            EditCfg(lines =>
            {
                foreach (var kv in values)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Key.IndexOfAny(new[] { '=', '\r', '\n' }) >= 0 ||
                        (kv.Value ?? "").IndexOfAny(new[] { '\r', '\n' }) >= 0)
                        throw new InvalidDataException("Invalid setting name or multiline value");
                    lines.RemoveAll(x => x.Trim().StartsWith(kv.Key + "=", StringComparison.OrdinalIgnoreCase));
                    lines.Add(kv.Key + "=" + kv.Value);
                }
            });
        }

        // Only normalize options owned by this schema. Preserve extensions and comments.
        internal static void Normalize(List<string> lines)
        {
            void Number(string key, int min, int max, int fallback)
            {
                var prefix = key + "=";
                var first = lines.FindIndex(l => l.Trim().StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                if (first < 0) return;
                var text = lines[first].Trim().Substring(prefix.Length);
                int value = int.TryParse(text, out var v) ? Math.Max(min, Math.Min(max, v)) : fallback;
                lines[first] = prefix + value;
                for (int i = lines.Count - 1; i > first; i--)
                    if (lines[i].Trim().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) lines.RemoveAt(i);
            }
            Number("TimedSeconds", 10, 180, 20);
            Number("AbRounds", 2, 5, 3);
            Number("DefaultRuns", 1, 5, 1);
            Number("ArchiveDays", 1, 3650, 30);
            foreach (var key in new[] { "WarmUp", "BusyCheck", "DoneFlash" }) Number(key, 0, 1, 1);
            foreach (var key in new[] { "DoneSound", "SkipIntros" }) Number(key, 0, 1, 0);
            lines.RemoveAll(x => x.Trim().StartsWith("SettingsVersion=", StringComparison.OrdinalIgnoreCase));
            lines.Add("SettingsVersion=1");
        }
        // Settings.txt is changed by the window, the runner and agents, maybe at the same moment: one at a time (a mutex
        // every Test Lab process shares), read for real (a file that cannot be read is never taken as empty, which would
        // write it back with one line), and written beside it, then swapped in, so a reader never sees half a file.
        static readonly System.Threading.Mutex cfgLock = new System.Threading.Mutex(false, "Local\\LeonidaTestLab.Settings");
        static void EditCfg(Action<List<string>> change)
        {
            bool held = false;
            try
            {
                try { held = cfgLock.WaitOne(5000); } catch (System.Threading.AbandonedMutexException) { held = true; }
                if (!held) throw new TimeoutException("Settings are busy. No changes saved.");
                List<string> lines = null;
                for (int i = 0; lines == null; i++)
                {
                    try { lines = File.Exists(CfgFile) ? File.ReadAllLines(CfgFile).ToList() : new List<string>(); }
                    catch (IOException) { if (i >= 20) throw; System.Threading.Thread.Sleep(50); }
                }
                var version = lines.FirstOrDefault(l => l.Trim().StartsWith("SettingsVersion=", StringComparison.OrdinalIgnoreCase));
                if (version == null && File.Exists(CfgFile) && !File.Exists(CfgFile + ".pre-v1"))
                    File.Copy(CfgFile, CfgFile + ".pre-v1");
                change(lines);
                if (version == null || version.Trim().EndsWith("=1")) Normalize(lines);
                var tmp = CfgFile + ".tmp"; File.WriteAllLines(tmp, lines);
                if (File.Exists(CfgFile)) File.Replace(tmp, CfgFile, null); else File.Move(tmp, CfgFile);
            }
            catch (Exception e) { Diagnostics.Log("save Settings.txt", e); }
            finally { if (held) try { cfgLock.ReleaseMutex(); } catch { } }
        }
        public static string R(string name) => Path.Combine(Results, name);
    }
}
