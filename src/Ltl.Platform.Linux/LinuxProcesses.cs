// Programs on Linux: started (LinuxStarts.cs) and read from /proc. A Windows program a person runs in Wine is told by its
// command line, the Windows path it was started with ("Z:\home\me\game.exe"): /proc's own program file is Wine's.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    public sealed class LinuxProcesses : IProcesses
    {
        public int Start(string exe, string args, string dir, string outFile, string errFile, string env = null, bool own = false, params string[] load) => StartTracked(exe, args, dir, outFile, errFile, env, own, load).Id;
        public IChild StartTracked(string exe, string args, string dir, string outFile, string errFile, string env = null, bool own = false, params string[] load)
        {
            if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException($"{U.Leaf(exe)} is a Windows program: on Linux the Lab runs native Linux builds only");
            var s = new LinuxStart(exe, args, dir, outFile, errFile, FrameLayer.LoadableWithSpaces(env), own, load.SingleOrDefault()); LoadQueued = own && load.Length > 0; if (own) Os.OwnGames.Add(s.Id); return s;
        }
        // (through the program its first line names, so that a script unpacked without its run permission starts too)
        public int StartScript(string file, string dir, string outFile, string errFile, string env)
        {
            var first = File.ReadLines(file).FirstOrDefault() ?? ""; var by = first.StartsWith("#!") ? first.Substring(2).Trim() : "/bin/sh"; int gap = by.IndexOf(' ');
            return Start(gap < 0 ? by : by.Substring(0, gap), (gap < 0 ? "" : by.Substring(gap + 1) + " ") + U.Quote(file), dir, outFile, errFile, env, own: true);
        }
        public Process StartPlay(ProcessStartInfo game, string load = null, Action<string> line = null) { var p = LinuxStart.Play(game, load, line); LoadQueued = load != null; return p; }
        public bool LoadQueued { get; private set; }
        public string CardTimer() => FrameLayer.UnpackedCardTimer();
        public string FlightHost() => FrameLayer.UnpackedFlight();

        // Gone, or ended with its parent not told yet (state Z): not alive.
        public bool Alive(int pid) { var s = Stat(pid); return s != null && s[0] != "Z" && s[0] != "X"; }
        public int Drawing(int pid) => FrameRing.Drawing(pid);
        // In clock ticks since the PC started (/proc/<pid>/stat, field 22).
        // (the kernel counts from the PC's start, in hundredths of a second, the time it slept too)
        public static DateTime Started(int pid) { var t = Os.Processes.StartTicks(pid); return t == 0 ? DateTime.Now : U.PcStarted().AddMilliseconds(t * 10); }
        public long StartTicks(int pid) { var s = Stat(pid); return s != null && s.Length > 19 && long.TryParse(s[19], out var t) ? t : 0; }

        // The fields of /proc/<pid>/stat from the state on (field 3): the name before it is in brackets and may hold anything.
        static string[] Stat(int pid)
        {
            try { var t = File.ReadAllText($"/proc/{pid}/stat"); return t.Substring(t.LastIndexOf(')') + 2).Split(' '); }
            catch (IOException) { return null; }                    // (gone)
            catch (UnauthorizedAccessException) { return null; }
        }
        static string[] Zeros(string file)
        {
            try { return Encoding.UTF8.GetString(File.ReadAllBytes(file)).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }    // (another person's program)
        }
        internal static string[] Variables(int pid) => Zeros($"/proc/{pid}/environ");
        internal static string NameOf(int pid) => Args(pid) is { Length: > 0 } a ? U.Leaf(a[0]) : "game";
        static string[] Args(int pid) => WithoutLoader(Zeros($"/proc/{pid}/cmdline"));
        // A build with its own C library starts its program through that library's loader ("ld-linux-x86-64.so.2 --library-path <folders>
        // --argv0 <name> <program> <arguments>"). The program and its arguments are what counts, under the name it was given.
        internal static string[] WithoutLoader(string[] args)
        {
            if (args == null || args.Length < 2 || !Regex.IsMatch(U.Leaf(args[0]), @"^ld-(linux|musl).*\.so(\.\d+)?$")) return args;
            string name = null; int at = 1;
            for (; at < args.Length && args[at].StartsWith("--"); at++)
                if (Regex.IsMatch(args[at], "^--(library-path|argv0|preload|audit|inhibit-rpath|glibc-hwcaps-(prepend|mask))$")) { if (args[at] == "--argv0" && at + 1 < args.Length) name = args[at + 1]; at++; }
            return at >= args.Length ? args : new[] { name ?? args[at] }.Concat(args.Skip(at + 1)).ToArray();
        }

        // Asked of the system's own loader, which lists every library a program and its libraries want, without running it (ldd).
        // (a script is no program of that kind: nothing is said of it)
        public string Lacks(string program)
        {
            if (!IsProgram(program)) return null;
            return Lacks(Sys.Ask("ldd", U.Quote(program)) ?? "", Marshal.PtrToStringAnsi(gnu_get_libc_version()));
        }
        [DllImport("libc")] static extern IntPtr gnu_get_libc_version();
        internal static string Lacks(string ldd, string mine)
        {
            var files = Regex.Matches(ldd, @"(?m)^\s*(\S+) => not found").Select(m => m.Groups[1].Value).Distinct().ToList();
            var newest = Regex.Matches(ldd, @"version `(GLIBC(?:XX)?)_([\d.]+)' not found").Select(m => (Of: m.Groups[1].Value, Is: Version.TryParse(m.Groups[2].Value, out var v) ? v : new Version(0, 0))).ToList(); var c = newest.Where(x => x.Of == "GLIBC").Select(x => x.Is).DefaultIfEmpty().Max(); var cpp = newest.Any(x => x.Of == "GLIBCXX");
            if (c != null) return $"it was made for a newer Linux: it needs the system's C library {c}, and this one is {mine}. A newer version of the system has it, or a build made for older systems";
            if (cpp) return "it was made for a newer Linux: it needs a newer C++ library (libstdc++) than this system has";
            return files.Count > 0 ? "it needs files that are not on this PC: " + string.Join(", ", files) + ". The system's own packages have them" : null;
        }

        // Told by its first bytes (ELF, and a program rather than a library), not its name: a Linux program has no ending of its own.
        public bool IsProgram(string file)
        {
            try
            {
                if (Regex.IsMatch(Path.GetFileName(file ?? ""), @"\.(so(\.[0-9.]+)?|o|a|ko|debug|exe|dll)$", RegexOptions.IgnoreCase)) return false;
                if (new FileInfo(file).Length < 18) return false;   // (never opened: a named pipe, which has no length, holds whoever opens it for good)
                using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var b = new byte[18]; if (f.Read(b, 0, 18) < 18 || b[0] != 0x7F || b[1] != 'E' || b[2] != 'L' || b[3] != 'F') return false;
                    int type = b[16] | b[17] << 8; return type == 2 || type == 3;   // (a program at a fixed place, or anywhere)
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        public Process[] Named(string name)
        {
            var found = new List<Process>();
            foreach (var p in Process.GetProcesses())
            {
                var a = Args(p.Id); var first = a != null && a.Length > 0 ? U.Leaf(a[0].Replace('\\', '/')) : "";
                if (Is(first, name) || Is(p.ProcessName, name)) found.Add(p); else p.Dispose();
            }
            return found.ToArray();
        }
        static bool Is(string program, string name) => string.Equals(program, name, StringComparison.OrdinalIgnoreCase) || string.Equals(program, name + ".exe", StringComparison.OrdinalIgnoreCase);

        public string ProgramOf(Process p)
        {
            var a = Args(p.Id); if (a == null || a.Length == 0) throw new InvalidOperationException($"the program of process {p.Id} cannot be read");
            var win = OfWine(a[0]); if (win != null) return win;
            var file = new FileInfo($"/proc/{p.Id}/exe").LinkTarget ?? throw new InvalidOperationException($"the program of process {p.Id} cannot be read");
            return AsNamed(file, Lab.Builds, Lab.Ps5Dir);
        }
        // /proc tells where a program really is. A folder of the Lab's that is a link, or is reached through one, has another name for the same
        // place: the Lab's own name for it, which the shared code compares with.
        internal static string AsNamed(string file, params string[] folders)
        {
            foreach (var f in folders.Where(f => !string.IsNullOrEmpty(f)).Select(f => f.TrimEnd('/'))) if (Sys.Link(f) is string real && real != f && file.StartsWith(real + "/")) return f + file.Substring(real.Length);
            return file;
        }
        // A path as Wine gives it, as this PC has it: its drive Z: is the whole file system. null: not a path of drive Z:.
        public static string OfWine(string path) => path.Length > 2 && (path[0] == 'Z' || path[0] == 'z') && path[1] == ':' && (path[2] == '\\' || path[2] == '/') ? path.Substring(2).Replace('\\', '/') : null;

        public string[] EnvironmentOf(int pid)
        {
            var vars = Zeros($"/proc/{pid}/environ"); if (vars == null) return null;
            string dir; try { dir = new FileInfo($"/proc/{pid}/cwd").LinkTarget ?? ""; } catch (IOException) { dir = ""; } catch (UnauthorizedAccessException) { dir = ""; }
            return new[] { dir }.Concat(vars).ToArray();
        }
        public string CommandLine(int pid)
        {
            var a = Args(pid); if (a == null) return "\n"; string exe = "";
            try { using (var p = Process.GetProcessById(pid)) exe = ProgramOf(p); } catch (ArgumentException) { } catch (InvalidOperationException) { } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return string.Join(" ", a.Select(x => x.Contains(' ') ? "\"" + x + "\"" : x)) + "\n" + exe;
        }
        public string EndTree(int pid)
        {
            var start = LinuxStart.Of(pid); if (start != null) return start.End();
            try { using (var p = Process.GetProcessById(pid)) { p.Kill(entireProcessTree: true); return "ended"; } }
            catch (ArgumentException) { return "gone already"; }
        }
        public void WatchExit(int pid) { }   // (a start keeps hold of its program from the beginning)
        // (an ended program the Lab started is told of a moment after it ends, the time .NET takes to collect it: a big game's crash, its
        //  memory being written out, takes seconds. Gone from the Lab's sight (Alive) is waited for that long, never a running one)
        public int? ExitCode(int pid) => LinuxStart.Of(pid) is LinuxStart s && s.Id == pid ? s.ExitCodeWithin(Alive(pid) ? 0 : 15000) : (int?)null;
    }
}
