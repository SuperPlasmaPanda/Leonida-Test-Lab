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
        // Where a test's copies of the save and of a launcher lie, which are emptied before the next: never in a cache folder borrowed from another Lab.
        internal static string Scratch => OtherLab.Borrowed(Cache) ? Path.Combine(Data, "Cache") : Cache;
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
                    try { Directory.Move(old, now); any = true; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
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
                    catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
        public static string Queue => Path.Combine(Results, "queue");
        // The queue files in a folder: only *.txt. A writer from outside writes <name>.tmp and renames it to .txt, so a
        // half-written file is never read. (Windows' "*.txt" also matches ".txtx"-like names: those are left out too.)
        public static string[] QueueFiles(string dir) => Directory.Exists(dir) ? Directory.GetFiles(dir, "*.txt").Where(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).ToArray() : new string[0];
        public static string Paused => Path.Combine(Results, "queue-paused");

        public static void Init(string root = null)
        {
            Root = root ?? Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);   // (D:\ stays as it is: D: is another folder)
            Data = Path.Combine(Root, "Data");
            AppDir = P("App");
            Export = P("Results"); Results = Path.Combine(Export, "Internal");
            Tools = P("Tools"); Builds = P("Builds"); Cache = P("Cache"); BenchSave = P("Benchmark save"); MySave = P("My save"); GameDir = Path.GetDirectoryName(Root);
            CfgFile = Path.Combine(Root, "Settings.txt");
            if (File.Exists(CfgFile))
            {
                // (held for a moment by another program: the folders would be the usual ones for as long as this program runs)
                string[] lines = null; for (int i = 0; lines == null && i < 10; i++) try { using var fs = new FileStream(CfgFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var rd = new StreamReader(fs); lines = rd.ReadToEnd().Replace("\r", "").Split('\n'); } catch (IOException) { System.Threading.Thread.Sleep(30); }
                lines ??= U.Lines(CfgFile); string F(string name, string otherwise) => FolderIn(lines, name, Os.Name == "Linux") is string v ? Path.IsPathRooted(v) ? v : Path.GetFullPath(Path.Combine(Root, v)) : otherwise;
                Results = F("ResultsDir", Results); Tools = F("ToolsDir", Tools); GameDir = F("GameDir", GameDir); Builds = F("BuildsDir", Builds); Ps5Dir = F("Ps5Dir", Ps5Dir); Cache = F("CacheDir", Cache);   // (CacheDir: a copy of the Lab on trial uses the shaders already made, TryVersion.cs)
            }
            Directory.CreateDirectory(Queue);
        }
        // One Lab folder can be used from both systems (dual boot), which name the same folder differently: Windows reads and
        // writes GameDir=E:\Games\..., Linux LinuxGameDir=/mnt/..., and neither touches the other's line. A plain line that
        // is no Windows path (one relative to the Lab folder, or from an earlier Linux version) counts on Linux too.
        const string OfLinux = "Linux";
        static bool IsWindowsPath(string p) => System.Text.RegularExpressions.Regex.IsMatch(p, @"^([A-Za-z]:|\\\\)");
        static string ValueIn(IEnumerable<string> lines, string key) { var m = lines.Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^\s*" + key + @"\s*=\s*(.+?)\s*$")).LastOrDefault(x => x.Success); return m?.Groups[1].Value.Trim('"'); }
        internal static string FolderIn(IEnumerable<string> lines, string name, bool linux)
        {
            var plain = ValueIn(lines, name); if (!linux) return plain;
            return ValueIn(lines, OfLinux + name) ?? (plain != null && !IsWindowsPath(plain) ? plain.Replace('\\', '/') : null);
        }
        internal static void SetFolderIn(List<string> lines, string name, string dir, bool linux)
        {
            var key = linux ? OfLinux + name : name; lines.RemoveAll(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"^\s*" + key + @"\s*="));
            if (linux && ValueIn(lines, name) is string plain && plain.StartsWith("/")) lines.RemoveAll(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"^\s*" + name + @"\s*="));   // (written by an earlier Linux version)
            if (!string.IsNullOrEmpty(dir)) lines.Add(key + "=" + dir);
        }
        public static bool GameOk(string dir) => File.Exists(Path.Combine(dir ?? "", "game_scarlett_master.exe"));
        // The PS5 version's files: a folder with eboot.bin in it (as a PS5 dump is laid out).
        public static bool Ps5Ok(string dir) => !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "eboot.bin"));
        public static void SetPs5Dir(string dir)
        {
            Ps5Dir = dir ?? "";
            EditCfg(l => SetFolderIn(l, "Ps5Dir", Ps5Dir, Os.Name == "Linux"));
        }
        public static void SetGameDir(string dir)
        {
            GameDir = dir;
            EditCfg(l => SetFolderIn(l, "GameDir", dir, Os.Name == "Linux"));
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
            var list = values.ToList();
            foreach (var kv in list)
                if (string.IsNullOrWhiteSpace(kv.Key) || kv.Key.IndexOfAny(new[] { '=', '\r', '\n' }) >= 0 ||
                    (kv.Value ?? "").IndexOfAny(new[] { '\r', '\n' }) >= 0)
                    throw new InvalidDataException("Invalid setting name or multiline value");
            EditCfg(lines =>
            {
                foreach (var kv in list)
                {
                    lines.RemoveAll(x => x.Trim().StartsWith(kv.Key + "=", StringComparison.OrdinalIgnoreCase));
                    lines.Add(kv.Key + "=" + kv.Value);
                }
            });
        }

        // Takes the options that are of no use any more out of Settings.txt (a program that is gone).
        public static void Forget(Func<string, bool> gone) => EditCfg(lines => lines.RemoveAll(l => gone(l.Trim())));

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
            Number("TimedSeconds", 10, 180, SpinLength.Default);
            Number("AbRounds", 2, 5, 3);
            Number("DefaultRuns", 1, 5, 1);
            Number("ArchiveDays", 1, 3650, 30);
            Number("KeepDownloadsGB", 1, 2000, 20);
            foreach (var key in new[] { "WarmUp", "BusyCheck", "DoneFlash", "KeepDownloads", BuildRules.Setting, StraightIn.Setting }) Number(key, 0, 1, 1);
            foreach (var key in new[] { "DoneSound", Away.Setting }) Number(key, 0, 1, 0);
            lines.RemoveAll(x => x.Trim().StartsWith("SettingsVersion=", StringComparison.OrdinalIgnoreCase));
            lines.Add("SettingsVersion=1");
        }
        // Settings.txt is changed by the window, the runner and agents, maybe at the same moment: one at a time (a mutex
        // every Test Lab process shares), read for real (a file that cannot be read is never taken as empty, which would
        // write it back with one line), and written beside it, then swapped in, so a reader never sees half a file.
        // (on Linux a "Local" name is one terminal's: the window and an agent's `ltl` would not wait for each other)
        static readonly System.Threading.Mutex cfgLock = OperatingSystem.IsWindows() ? new System.Threading.Mutex(false, "Local\\LeonidaTestLab.Settings")
            : new System.Threading.Mutex(false, "LeonidaTestLab.Settings", new System.Threading.NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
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
            finally { if (held) try { cfgLock.ReleaseMutex(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        }
        public static string R(string name) => Path.Combine(Results, name);
    }
}
