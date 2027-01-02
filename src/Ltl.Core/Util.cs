// Small helpers shared by the window, the runner and the agent: files, CSV, numbers, processes.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class U
    {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        // The first line of every program of the Lab: numbers, dates and searches in text are the same whatever language the PC speaks. What the Lab
        // writes it also reads back: Swedish writes -1 with another sign, German 3.0 as 3,0, Thai counts the years from Buddha and skips signs in a search.
        public static void OneLanguage() => CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = Inv;
        // When the PC was started. (.NET's tick count stands still on Linux while the PC sleeps; the kernel's uptime does not)
        public static DateTime PcStarted()
        {
            if (File.Exists("/proc/uptime") && double.TryParse(File.ReadAllText("/proc/uptime").Split(' ')[0], NumberStyles.Float, Inv, out var s)) return DateTime.Now.AddSeconds(-s);
            return DateTime.Now.AddMilliseconds(-Environment.TickCount64);
        }

        public static string Read(string path)
        {
            try { return KeptReads.Now is KeptReads kept ? kept.Read(path, FromDisk) : FromDisk(path); }
            catch { return ""; }
        }
        static string FromDisk(string path)
        {
            if (!File.Exists(path)) return "";
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(fs, true)) return r.ReadToEnd().TrimStart('﻿');
        }
        public static string[] Lines(string path)
        {
            var t = Read(path); if (t.Length == 0) return new string[0];
            var a = t.Replace("\r\n", "\n").Split('\n');
            return a[a.Length - 1] == "" ? a.Take(a.Length - 1).ToArray() : a;
        }
        // The lines in a file's first bytes, also while a game is writing it (none: no such file).
        public static string[] Head(string path, int bytes)
        {
            if (!File.Exists(path)) return new string[0];
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            { var b = new byte[Math.Min(bytes, f.Length)]; int n = 0, got; while (n < b.Length && (got = f.Read(b, n, b.Length - n)) > 0) n += got; return Encoding.UTF8.GetString(b, 0, n).Split('\n').Select(l => l.TrimEnd('\r')).ToArray(); }
        }
        public static string[] Tail(string path, int n) { var l = Lines(path); return l.Skip(Math.Max(0, l.Length - n)).ToArray(); }
        public static string First(string path) { var l = Lines(path); return l.Length > 0 ? l[0].Trim('﻿').Trim() : ""; }
        // Written beside the file, then put in its place: a write that fails half-way (a full disk, the PC going off) leaves the
        // old file as it was, not an empty one, and whoever reads it meanwhile gets the old or the new one, never half of it.
        public static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)); var enc = new UTF8Encoding(false);
            // (a link is written through, not replaced by a file; a file made read-only, hidden or the system's is written, or refused, as ever)
            var was = new FileInfo(path); bool there = was.Exists;
            if (there && (was.Attributes & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0) { File.WriteAllText(path, text, enc); return; }
            // (a long name is cut in it: Windows takes 255 characters, and refuses a longer one as a wrong name, not as too long)
            var leaf = Path.GetFileName(path); var beside = Path.Combine(Path.GetDirectoryName(path), (leaf.Length > 200 ? leaf.Substring(0, 200) : leaf) + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            try
            {
                // (a folder that takes no new file, or a name with no room for more: into the file itself, as ever)
                try { File.WriteAllText(beside, text, enc); } catch (Exception e) when (e is UnauthorizedAccessException || e is PathTooLongException) { File.WriteAllText(path, text, enc); return; }
                if (there && !OperatingSystem.IsWindows()) try { File.SetUnixFileMode(beside, was.UnixFileMode); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                // (most readers are done in a moment)
                for (int i = 0; i < 5; i++) { try { File.Move(beside, path, true); return; } catch (IOException) { } catch (UnauthorizedAccessException) { } System.Threading.Thread.Sleep(20); }
                File.WriteAllText(path, text, enc);   // (Windows puts no file in the place of one that another program has open, but may let it be written)
            }
            finally { try { File.Delete(beside); } catch { } }
        }
        static readonly object appending = new object();
        // (a full disk takes half a line: that half goes again, or the next line would be joined to it)
        static void AppendWhole(string path, byte[] line)
        {
            using var f = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, 1); long at = f.Position;
            try { f.Write(line, 0, line.Length); f.Flush(); } catch (IOException) { try { f.SetLength(at); } catch (IOException) { } throw; }
        }
        public static void Append(string path, string line)
        {
            // (another thread or program may be writing to it in this moment: a few short tries, never an error)
            for (int i = 0; i < 6; i++)
                try { Directory.CreateDirectory(Path.GetDirectoryName(path)); lock (appending) AppendWhole(path, new UTF8Encoding(false).GetBytes(line + "\r\n")); return; }
                catch (IOException) { System.Threading.Thread.Sleep(5 * (i + 1)); } catch { return; }
        }
        // A line on one of the Lab's own logs (events, errors, agent calls, updates...): at LogCap bytes the log moves to
        // <name>.old<ext> (one older copy kept) and starts again, so no log grows without end. Not for data files.
        public const long LogCap = 5L << 20;
        public static void Log(string path, string line)
        {
            lock (appending)
                try { var f = new FileInfo(path); if (f.Exists && f.Length > LogCap) { var old = Path.Combine(f.DirectoryName, Path.GetFileNameWithoutExtension(path) + ".old" + f.Extension); File.Copy(path, old, true); File.Delete(path); } } catch { }
            Append(path, line);
        }
        public static void Ascii(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, text, Encoding.ASCII); }

        public static bool TryD(string s, out double v) => double.TryParse((s ?? "").Trim(), NumberStyles.Float, Inv, out v);
        public static double D(string s, double def = 0) => TryD(s, out var v) ? v : def;
        public static string F(double v, string fmt) => v.ToString(fmt, Inv);

        public static double Median(IEnumerable<double> xs)
        {
            var s = xs.OrderBy(x => x).ToList();
            if (s.Count == 0) return 0;
            return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        }

        // CSV: a header row, quoted fields with "" inside.
        public static List<string[]> CsvRows(string text)
        {
            var rows = new List<string[]>(); var cur = new List<string>(); var sb = new StringBuilder(); bool q = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (q) { if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
                else if (c == '"') q = true;
                else if (c == ',') { cur.Add(sb.ToString()); sb.Clear(); }
                else if (c == '\n' || c == '\r') { if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++; cur.Add(sb.ToString()); sb.Clear(); if (!(cur.Count == 1 && cur[0] == "")) rows.Add(cur.ToArray()); cur.Clear(); }
                else sb.Append(c);
            }
            if (sb.Length > 0 || cur.Count > 0) { cur.Add(sb.ToString()); rows.Add(cur.ToArray()); }
            return rows;
        }
        public static List<Dictionary<string, string>> Csv(string path)
        {
            var list = new List<Dictionary<string, string>>();
            var rows = CsvRows(Read(path));
            if (rows.Count == 0) return list;
            var head = rows[0].Select(h => h.Trim('﻿').Trim()).ToArray();
            foreach (var r in rows.Skip(1))
            {
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < head.Length; i++) d[head[i]] = i < r.Length ? r[i] : "";
                list.Add(d);
            }
            return list;
        }
        public static string Get(this Dictionary<string, string> d, string k) => d != null && d.TryGetValue(k, out var v) ? v ?? "" : "";
        public static string CsvField(string s) { s = s ?? ""; return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }

        // KEY=value lines (queue files, switches, settings).
        public static string Key(IEnumerable<string> lines, string key)
        {
            string v = null;
            foreach (var l in lines) { var t = l.Trim('﻿').Trim(); if (t.StartsWith(key + "=", StringComparison.Ordinal)) v = t.Substring(key.Length + 1); }
            return v;
        }

        // A build's name for people, as { title, version }: "larpception-1.2.0-rea-super2" -> { "LarpCeption", "1.2.0 · rea-super2" },
        // "dilih-1.3-rc4" -> { "dilih", "1.3 RC4" }, "popstar-rr" -> { "Popstar RR", "" }. A "(source)" after the name goes to the version.
        static readonly Dictionary<string, string> knownNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { { "larpcity", "LarpCity" }, { "larpception", "LarpCeption" }, { "vodka", "VODKA" }, { "popstar", "Popstar" }, { "bandaid", "bandaid" },
              { "dilih", "dilih" }, { "darner", "Darner" }, { "onehome", "OneHome" }, { "pengvin", "PengVIn" }, { "victory", "VIctory" }, { "larp", "Larp" } };
        static readonly HashSet<string> upperWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "rr", "rt", "ds", "rc", "hwrt", "lto", "vi", "dlss", "fsr", "xcl", "gpu", "tracy", "lmb", "cnf", "ltl" };
        static bool IsVersionPart(string t) => Regex.IsMatch(t, @"^(v?\d+(\.\d+)+|rc\d+|\d+|(?=[0-9a-f]*\d)[0-9a-f]{7,40})$", RegexOptions.IgnoreCase);
        // Names the person gave builds (right-click > Rename): display only, kept in Results\display-names.txt ("build=name").
        static volatile Dictionary<string, string> names;   // (never changed, only replaced: the window reads it while the runner adds a name)
        public static Dictionary<string, string> Names()
        {
            if (names != null) return names;
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try { var f = Lab.R("display-names.txt"); if (File.Exists(f)) foreach (var l in File.ReadAllLines(f)) { int i = l.IndexOf('='); if (i > 0 && l.Substring(i + 1).Trim() != "") d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch { }
            return names = d;
        }
        // The builds have other names now (BuildCarry.cs): what the person called them stays.
        internal static void RenameNames(Func<string, string> now)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var x in Names()) d[now(x.Key)] = x.Value; if (d.Keys.All(Names().ContainsKey) && d.All(x => Names()[x.Key] == x.Value)) return;
            names = d; Write(Lab.R("display-names.txt"), string.Concat(d.Select(x => x.Key + "=" + x.Value + Environment.NewLine)));
        }
        internal static void ForgetNames() => names = null;   // (the self-check's)
        public static void SetName(string build, string name)
        {
            var d = new Dictionary<string, string>(Names(), StringComparer.OrdinalIgnoreCase); name = (name ?? "").Replace("=", " ").Replace("\r", " ").Replace("\n", " ").Trim();
            if (name == "") d.Remove(build); else d[build] = name; names = d;
            try { Write(Lab.R("display-names.txt"), string.Concat(d.Select(x => x.Key + "=" + x.Value + Environment.NewLine))); } catch { }
        }
        public static string[] Pretty(string name, bool given = true)
        {
            if (string.IsNullOrWhiteSpace(name)) return new[] { name ?? "", "" };
            if (given && Names().TryGetValue(name.Trim(), out var g)) return new[] { g, "" };
            var n = name.Trim(); string tail = "";
            var pm = Regex.Match(n, @"\s*\(([^)]*)\)$"); if (pm.Success) { tail = pm.Groups[1].Value; n = n.Substring(0, pm.Index); if (given && Names().TryGetValue(n, out g)) return new[] { g, tail }; }
            var toks = Regex.Split(n, @"[-_ ]+").Where(t => t != "").ToList();
            int vi = (toks.Count < 2 ? -1 : toks.FindIndex(1, toks.Count - 1, IsVersionPart)); if (vi < 0) vi = toks.Count;
            string word(string t) => knownNames.TryGetValue(t, out var k) ? k : upperWords.Contains(t) || t.Length == 1 ? t.ToUpperInvariant() : char.ToUpperInvariant(t[0]) + t.Substring(1);
            var title = string.Join(" ", toks.Take(vi).Select(word));
            var rest = toks.Skip(vi).ToList(); int nv = 0; while (nv < rest.Count && IsVersionPart(rest[nv])) nv++;
            var ver = string.Join(" ", rest.Take(nv).Select(t => Regex.IsMatch(t, @"^rc\d+$", RegexOptions.IgnoreCase) ? t.ToUpperInvariant() : t));
            var more = string.Join("-", rest.Skip(nv)); if (more != "") ver = ver == "" ? more : ver + " · " + more;
            if (tail != "") ver = ver == "" ? tail : ver + " · " + tail;
            return new[] { title == "" ? name : title, ver };
        }
        public static string PrettyFull(string name) { var p = Pretty(name); return p[1] == "" ? p[0] : p[0] + " " + p[1]; }

        public static string Leaf(string p) { try { return Path.GetFileName(Paths.Local(p.TrimEnd('\\', '/'))); } catch { return p; } }
        // For what is made to be shared: this person's name as a folder of a path (C:\Users\<name>\, /home/<name>/, /run/media/<name>/) is taken out.
        public static string NoUserFolder(string text, string user = null)
        {
            user = user ?? Environment.UserName; if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(user)) return text;
            return Regex.Replace(text, @"(?<=[\\/])" + Regex.Escape(user) + @"(?=[\\/""'\s]|$)", "<user>", Os.Name == "Linux" ? RegexOptions.None : RegexOptions.IgnoreCase);
        }
        // A build's own name from a path inside it: the folder under Builds\ (Builds\popstar-rr\Larp\bin -> popstar-rr), else
        // the first folder up that is not a generic one (bin, src, target\release, ...).
        public static string BuildName(string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            var t = Paths.Bare(Paths.Local(p));
            // (the Lab's own Builds folder only: a "builds" folder of the player's holding several releases is not one build)
            var own = Paths.Bare(Lab.Builds);
            if (own != "" && t.StartsWith(own + Paths.Sep, StringComparison.OrdinalIgnoreCase)) return t.Substring(own.Length + 1).Split(Path.DirectorySeparatorChar)[0];
            var m = System.Text.RegularExpressions.Regex.Match(t, @"[\\/]Data[\\/]Builds[\\/]([^\\/]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value;
            if (BuildNames.Kept(t) is string kept) return kept;   // (added under a name of its own)
            // Folders that say nothing about the build are passed over: generic ones (bin, build, ...) and one named after the
            // game program inside (many forks ship <release>\Larp\bin\larp.exe: every one of them would be "Larp").
            return Leaf(NameFolder(t, ProgramsIn(t)));
        }
        // The names a build outside Builds had in earlier versions, which others could have too: "native" until 4.0.1, "files" until 4.0.0, "runtime"
        // until 3.0.2, and the folder's as it is now, before a name of its own was kept for it.
        internal static List<string> NamesBefore(string dir)
        {
            var t = Paths.Bare(Paths.Local(dir)); var end = NameFolder(t, ProgramsIn(t)); var all = new List<string>();
            for (var at = t; at.Length > end.Length; at = Path.GetDirectoryName(at)) if (Leaf(at).ToLowerInvariant() is "native" or "files" or "runtime") all.Add(Leaf(at));
            all.Add(Leaf(end)); return all;
        }
        // The folder a build has its name from: the first one up that is neither generic nor named after a program in it (programs; null: only generic ones are passed over).
        internal static string NameFolder(string t, HashSet<string> programs)
        {
            while (Regex.IsMatch(Leaf(t) ?? "", "^(bin|src|build|dist|out|x64|release|debug|target|app|runtime|files|native)$", RegexOptions.IgnoreCase) || programs?.Contains(Leaf(t) ?? "") == true)
            { string up; try { up = Path.GetDirectoryName(t); } catch { break; } if (string.IsNullOrEmpty(up) || up.Length <= 3) break; t = up; }
            return t;
        }
        static readonly Dictionary<string, HashSet<string>> progsIn = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        internal static HashSet<string> ProgramsIn(string dir)
        {
            lock (progsIn)
            {
                if (progsIn.TryGetValue(dir, out var s)) return s;
                s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try { if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Os.Processes.IsProgram(f))) s.Add(Path.GetFileNameWithoutExtension(f)); } catch { }
                return progsIn[dir] = s;
            }
        }

        // A program started with no window; its output (stdout + stderr) returned.
        public static string Run(string exe, string args, string dir = null, int timeoutMs = 60000) => Run(exe, args, dir, timeoutMs, out _);
        // A program Windows can start. For a file that only begins like one (a download cut short) it opens a box of its own ("Unsupported
        // 16-Bit Application") and waits for a click: the Lab stood at "Making the build's program from your game" without end.
        internal static bool Starts(string exe)
        {
            using var f = new BinaryReader(File.OpenRead(exe)); if (f.BaseStream.Length < 64 || f.ReadUInt16() != 0x5A4D) return false;
            f.BaseStream.Position = 60; var at = f.ReadUInt32(); if (at + 4 > f.BaseStream.Length) return false;
            f.BaseStream.Position = at; return f.ReadUInt32() == 0x4550;   // "PE"
        }
        // code: what it ended with; null: it did not start or did not end in time.
        public static string Run(string exe, string args, string dir, int timeoutMs, out int? code, Encoding says = null)
        {
            code = null;
            try
            {
                if (OperatingSystem.IsWindows() && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(exe) && !Starts(exe)) return $"error: {Path.GetFileName(exe)} is not a whole program, Windows can't start it";
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = says, StandardErrorEncoding = says };   // (says: how it writes. Else Windows' own way, which garbles a name with accents that comes as UTF-8)
                if (dir != null) psi.WorkingDirectory = dir;
                using (var p = Process.Start(psi))
                {
                    var heard = new Heard(p); var t = Stopwatch.StartNew();
                    // (with every program it started: one of those still running keeps the output open, and this waited for it without end)
                    bool ended = p.WaitForExit(timeoutMs); if (ended) code = p.ExitCode; else try { p.Kill(true); } catch { }
                    // (one left running may still have something to say: as long as the program itself was given)
                    return heard.End(ended ? Math.Max(5000, timeoutMs - t.ElapsedMilliseconds) : 5000);
                }
            }
            catch (Exception e) { return "error: " + e.Message; }
        }
        // What a program says (stdout, then stderr), read while it runs.
        internal sealed class Heard
        {
            readonly StringBuilder so = new StringBuilder(), se = new StringBuilder(); readonly System.Threading.Tasks.Task[] read; long came;
            public Heard(Process p) { read = new[] { Read(p.StandardOutput, so), Read(p.StandardError, se) }; }
            // (a thread of its own for each: a busy PC may be slow to lend one, and what was said would look like silence)
            System.Threading.Tasks.Task Read(StreamReader from, StringBuilder to) => System.Threading.Tasks.Task.Factory.StartNew(() =>
            {
                var b = new char[4096]; int n;
                while ((n = from.Read(b, 0, b.Length)) > 0) { lock (to) to.Append(b, 0, n); System.Threading.Interlocked.Increment(ref came); }
            }, System.Threading.CancellationToken.None, System.Threading.Tasks.TaskCreationOptions.LongRunning, System.Threading.Tasks.TaskScheduler.Default);
            // All of it, once the program has ended. One it left running may hold the output open for as long as it runs: then it is over
            // when nothing came for a second (50 looks, not the clock: on a PC that stands still for a moment the reading does too).
            public string End(long mostMs)
            {
                var t = Stopwatch.StartNew(); long seen = -1;
                for (int quiet = 0; quiet < 50 && t.ElapsedMilliseconds < mostMs && !System.Threading.Tasks.Task.WaitAll(read, 20); quiet++)
                    if (System.Threading.Interlocked.Read(ref came) is long now && now != seen) { seen = now; quiet = 0; }
                lock (so) lock (se) return so.ToString() + se;
            }
        }
        public static void Open(string target, string args = null)
        {
            try { var psi = new ProcessStartInfo(target) { UseShellExecute = true }; if (args != null) psi.Arguments = args; OwnTemp.Outside(() => Process.Start(psi)); } catch { }
        }
        // Ends a process; true when it is gone. Windows answers "Access is denied" to a process that is already ending (its
        // exit code is set, it is still unloading): that is no failure, so it is given 3 s to be gone. Only one still there
        // after that was really refused (one started as administrator: the helper closes it).
        public static bool Close(Process p)
        {
            try { p.Kill(); return true; }
            catch (InvalidOperationException) { return true; }   // (gone already)
            catch (System.ComponentModel.Win32Exception) { try { return p.WaitForExit(3000); } catch (InvalidOperationException) { return true; } }
        }
        // Ends the games this program started itself (OwnGames): never one the person started, with Play or by hand.
        // One started with administrator rights (a Tracy run) is ended by the helper, which is told which (id and start).
        public static void KillGame()
        {
            var denied = new List<string>();
            // (by who started it, not by its name: a build whose program has a name of its own is closed too)
            foreach (var id in Os.OwnGames.Pids()) { try { using (var p = Process.GetProcessById(id)) if (!Close(p)) denied.Add(Os.OwnGames.Ticket(id)); } catch (ArgumentException) { } catch { denied.Add(Os.OwnGames.Ticket(id)); } }   // (gone already: nothing to do)
            if (denied.Count > 0 && Os.Helper.Running()) Os.Helper.Request("kill", denied, 5000);
        }
        // A game running that this program did not start (Play's, or one started by hand), as "<name>.exe, process <id>";
        // null when there is none. The runner starts no test while there is one: the PC runs one game at a time.
        public static string ForeignGame()
        {
            foreach (var (n, p) in Os.Processes.NamedAny(Engine.ProcNames)) using (p)
            {
                if (n != "victory" && !GameProc(p)) continue;
                if (!Os.OwnGames.Is(p.Id)) return $"{p.ProcessName}.exe, process {p.Id}";
            }
            return null;
        }
        public static bool GameRunning() => AnyGame(p => true);
        static bool AnyGame(Func<Process, bool> such)
        {
            foreach (var (n, p) in Os.Processes.NamedAny(Engine.ProcNames)) using (p) if ((n == "victory" || GameProc(p)) && such(p)) return true;
            return false;
        }
        // A game being played, not a shader warm-up (prepare-shaders / preload): a warm-up goes on by itself through a Lab restart
        public static bool PlayingNow() => AnyGame(p => !Regex.IsMatch(Os.Processes.CommandLine(p.Id), @"\s(prepare-shaders|preload|precompile)\b"));
        // (Names like app.exe are common: only one started from the Builds folder or the PS5 game folder counts as the game.)
        public static bool GameProc(Process p)
        {
            try { var f = Os.Processes.ProgramOf(p); return f.StartsWith(Lab.Builds, StringComparison.OrdinalIgnoreCase) || (Lab.Ps5Dir != "" && f.StartsWith(Lab.Ps5Dir, StringComparison.OrdinalIgnoreCase)) ; } catch { return false; }
        }
        public static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }
        public static string Quote(string s) => "\"" + InQuotes(s) + "\"";
        // A folder as it goes between quotes: Windows reads the last \ of "E:\" and the quote after it as a quote in the name.
        public static string InQuotes(string s) => OperatingSystem.IsWindows() ? QuoteEnd(s) : s;
        internal static string QuoteEnd(string s) => s + new string('\\', (s ?? "").Length - (s ?? "").TrimEnd('\\').Length);
    }
}
