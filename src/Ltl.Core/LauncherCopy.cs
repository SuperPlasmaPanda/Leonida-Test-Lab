// A build's own launcher, run in a copy of the build's folder where the game's program is a stand-in: when the launcher
// starts "the game", the stand-in writes down how (folder, arguments, environment) and ends at once. So the Test Lab knows
// exactly what the launcher gives the game, with no game started, no shaders prepared and nothing of the player's folder
// changed (launchers write settings, logs and folders of their own as they run).
//
// The stand-in: on Windows the Lab's own App\Capture\capture-window.exe under the game's name (tools\ltl-capture,
// stand_in.rs); on Linux a few lines of shell. `<program>.stand-in` beside it says where the notes go and which program it
// stands for. What was noted names the copy's folder; Real turns that back into the build's own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class LauncherCopy : IDisposable
    {
        // One start of the game's program by the launcher.
        public sealed class Call { public string Exe = "", Dir = ""; public string[] Args = new string[0], Env = new string[0]; }

        public readonly string Top, Root;     // the build's folder, and its copy
        public string Home => Path.Combine(work, "home");   // (the launcher's %LOCALAPPDATA%: some move a cache from there)
        string Notes => Path.Combine(work, "calls");
        readonly string work;
        // (more than this is not a build's download but a folder with other things in it)
        const long MostBytes = 6L << 30;

        // Made by the launcher and the game as they run, or by a compiler: big, and no launcher needs them to start.
        static readonly HashSet<string> left = new HashSet<string>(new[] { ".git", "cache", "logs", "crashes", "screenshots", "node_modules", "deps", "incremental", ".fingerprint" }, StringComparer.OrdinalIgnoreCase);
        static bool LeftOut(string dir) => left.Contains(Path.GetFileName(dir)) || new DirectoryInfo(dir).LinkTarget != null;
        internal static List<string> FilesOf(string top)
        {
            var l = new List<string>(); var todo = new Stack<string>(); todo.Push(top);
            while (todo.Count > 0) { var d = todo.Pop(); l.AddRange(Directory.GetFiles(d)); foreach (var s in Directory.GetDirectories(d)) if (!LeftOut(s)) todo.Push(s); }
            return l;
        }

        // top: the build's own folder. Throws with the reason when it can't be copied.
        public LauncherCopy(string top)
        {
            Top = Paths.Bare(Path.GetFullPath(top)); work = Path.Combine(Lab.Scratch, "Launcher copy"); Root = Path.Combine(work, "build");
            if (Path.GetPathRoot(Top) == Top || SettingsStudy.IsEveryones(Top) || Paths.In(work, Top)) throw new IOException($"{Top} holds more than the build");
            var files = FilesOf(Top); long bytes = files.Sum(f => new FileInfo(f).Length);
            if (bytes > MostBytes) throw new IOException($"the build's folder is too big to copy ({bytes / 1e9:0.0} GB)");
            Clear(); Directory.CreateDirectory(Notes); Directory.CreateDirectory(Home); Directory.CreateDirectory(Root);
            if (DiskRoom.Short(new[] { work }, bytes / 1000000000 + 2) is string full) throw new IOException(full);
            try
            {
                foreach (var f in files)
                {
                    var to = Root + Paths.Inside(Top, f); Directory.CreateDirectory(Path.GetDirectoryName(to));
                    if (Engine.IsGame(f)) StandIn(to, f); else { File.Copy(f, to, true); File.SetAttributes(to, FileAttributes.Normal); }
                }
            }
            catch { Dispose(); throw; }   // (half a copy is of no use, and can be gigabytes)
        }
        void Clear() { if (Directory.Exists(work)) Directory.Delete(work, true); }
        // (a launcher's last helper may hold a file for a moment more; what stays is cleared before the next copy)
        public void Dispose() { for (int i = 0; i < 10; i++) try { Clear(); return; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { System.Threading.Thread.Sleep(300); } }

        // ---------------- the stand-in ----------------
        const string Mark = "LTL-CALL 1";
        internal static string Tool => Path.Combine(Lab.AppDir, "Capture", "capture-window.exe");
        // Why no launcher can be run in a copy here, or null.
        public static string Missing() => Os.Name == "Linux" ? null : !File.Exists(Tool) ? "the Test Lab's own capture-window.exe is missing" : !ExeWords.Has(Tool, Mark, true) ? "the Test Lab's own capture-window.exe is from an older version" : null;
        void StandIn(string at, string real)
        {
            if (Os.Name == "Linux")
            {
                string q(string s) => "'" + s.Replace("'", "'\\''") + "'";
                File.WriteAllText(at, "#!/bin/sh\nreal=" + q(real) + " notes=" + q(Notes) + "\nfor a; do case \"$a\" in --version|-V|--help|-h) exec \"$real\" \"$@\";; esac; done\n"
                    + "n=\"$(date +%s%N)-$$\"\n{ printf '%s\\0' '" + Mark + "' \"$real\" \"$PWD\" \"$#\" \"$@\"; cat /proc/$$/environ; } > \"$notes/$n.part\" && mv \"$notes/$n.part\" \"$notes/$n.call\"\n");
                if (OperatingSystem.IsLinux()) File.SetUnixFileMode(at, (UnixFileMode)0b111_101_101);
                return;
            }
            File.Copy(Tool, at, true); File.WriteAllLines(at + ".stand-in", new[] { Notes, real });
        }
        internal static Call Parse(string note)
        {
            var p = (note ?? "").Split('\0'); if (p.Length < 5 || p[0] != Mark || !int.TryParse(p[3], out int n) || n < 0 || p.Length < 4 + n) return null;
            return new Call { Exe = p[1], Dir = p[2], Args = p.Skip(4).Take(n).ToArray(), Env = p.Skip(4 + n).Where(x => x.IndexOf('=') > 0).ToArray() };
        }
        readonly HashSet<string> seen = new HashSet<string>();
        // The starts noted since the last look, the oldest first.
        public List<Call> NewCalls() => Directory.GetFiles(Notes, "*.call").OrderBy(f => f).Where(seen.Add).Select(f => Parse(File.ReadAllText(f))).Where(c => c != null).Select(Real).ToList();

        // ---------------- which start is the game ----------------
        // A launcher may call the program for other work first (precompile, prewarm, prepare, nv-profile). Every VIctory
        // fork starts the game with --execute; a build of another kind by any call that is not such work.
        internal static bool StartsGame(string[] args, bool fork) => args.Contains("--execute") || !fork && args.Length > 0 && !Regex.IsMatch(args[0], "^(-*(pre|warm|setup|config|check|clean|update|import|list|info|help|version)|nv-)");

        // ---------------- the copy's folder and the build's own ----------------
        public Call Real(Call c) => new Call { Exe = c.Exe, Dir = Real(c.Dir), Args = c.Args.Select(Real).ToArray(), Env = c.Env.Select(Real).ToArray() };
        internal string Real(string s) => Swap(s, Root, Top);
        internal static string Swap(string s, string from, string to)
        {
            foreach (var (a, b) in new[] { (from, to), (from.Replace('\\', '/'), to.Replace('\\', '/')) }.Distinct()) s = Regex.Replace(s, Regex.Escape(a) + @"(?=$|[\\/""';,\s])", b.Replace("$", "$$"), Os.Name == "Windows" ? RegexOptions.IgnoreCase : RegexOptions.None);
            return s;
        }
        public string InCopy(string file) => Root + Paths.Inside(Top, Path.GetFullPath(file));

        // ---------------- the game's folder ----------------
        // Larp-family releases read it from a small file beside the script (game-dir.txt, game-folder.txt) or from their
        // options (game_dir = in options.ini). Their player gives it once, on the first start; the copy gets the Test Lab's, also
        // where the file names one already (it may be an older place, or the game's program where a folder is meant).
        // (not \b in front: "%~dp0game-dir.txt" has a 0 there)
        internal static readonly Regex GameFile = new Regex(@"(?<![A-Za-z_])(game[-_ ]?(?:dir|folder|path)\.txt)\b", RegexOptions.IgnoreCase), GameKey = new Regex(@"(?im)^([ \t]*game_(?:dir|folder|path)[ \t]*=)[ \t]*(\S.*?)?[ \t]*(\r?)$");
        public void NameGame(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return;
            foreach (var f in FilesOf(Root))
            {
                var kind = Path.GetExtension(f).ToLowerInvariant(); if (new FileInfo(f).Length > 2 << 20) continue;
                if (kind == ".ini" && GameKey.IsMatch(U.Read(f))) File.WriteAllText(f, GameKey.Replace(U.Read(f), m => m.Groups[1].Value + " " + gameDir + m.Groups[3].Value), new UTF8Encoding(false));
                if (!new[] { ".ps1", ".cmd", ".bat", ".sh" }.Contains(kind)) continue;
                foreach (var name in GameFile.Matches(U.Read(f)).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase))
                    // (beside the script, or in the folder above it: a release keeps its scripts in bin\)
                    foreach (var d in new[] { Path.GetDirectoryName(f), Path.GetDirectoryName(Path.GetDirectoryName(f)) }.Where(d => Paths.In(d, Root)))
                    {
                        // (Windows' scripts read such a file in the PC's old character set, which is not known here: a folder with other
                        //  letters than English ones stays as the player's launcher wrote it)
                        if (Os.Name == "Windows" && gameDir.Any(c => c > 126) && File.Exists(Path.Combine(d, name))) continue;
                        File.WriteAllText(Path.Combine(d, name), gameDir + (Os.Name == "Linux" ? "\n" : "\r\n"), new UTF8Encoding(false));
                    }
            }
        }

        // ---------------- has the build changed since its launcher was read? ----------------
        // Its scripts, options and settings files, by size and date.
        public static string Stamp(string top)
        {
            try
            {
                var files = FilesOf(top).Where(f => Regex.IsMatch(f, @"\.(cmd|bat|ps1|sh|ini|toml|json|cfg|txt)$", RegexOptions.IgnoreCase) || Engine.IsGame(f)).OrderBy(f => f, StringComparer.Ordinal);
                var text = string.Join("\n", files.Select(f => new FileInfo(f)).Select(i => $"{i.FullName}|{i.Length}|{i.LastWriteTimeUtc.Ticks}"));
                return "2 " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text))).Substring(0, 24);   // (2: how a launcher is read; a new number has every build read again)
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ""; }
        }
    }
}
