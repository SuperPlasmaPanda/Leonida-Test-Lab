// Programs on Linux, read from /proc. A Windows game runs inside Wine or Proton: its command line is then the Windows
// path it was started with ("Z:\home\me\game.exe"), and /proc's own program file is Wine's, so the command line is asked first.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    public sealed class LinuxProcesses : IProcesses
    {
        public int Start(string exe, string args, string dir, string outFile, string errFile, string env = null, bool own = false, string load = null) => throw LinuxPlatform.Not("starting " + (own ? "a game or its launcher" : "a program with its output in files"));
        public IChild StartTracked(string exe, string args, string dir, string outFile, string errFile, string env = null, bool own = false, string load = null) => throw LinuxPlatform.Not("starting " + (own ? "a game or its launcher" : "a program with its output in files"));
        public bool LoadQueued => false;   // (nothing was started, so no library went in)

        // Gone, or ended with its parent not told yet (state Z): not alive.
        public bool Alive(int pid) { var s = Stat(pid); return s != null && s[0] != "Z" && s[0] != "X"; }
        // In clock ticks since the PC started (/proc/<pid>/stat, field 22).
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
        static string[] Args(int pid) => Zeros($"/proc/{pid}/cmdline");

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
            return new FileInfo($"/proc/{p.Id}/exe").LinkTarget ?? throw new InvalidOperationException($"the program of process {p.Id} cannot be read");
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
            try { using (var p = Process.GetProcessById(pid)) { p.Kill(entireProcessTree: true); return "ended"; } }
            catch (ArgumentException) { return "gone already"; }
        }
        public void WatchExit(int pid) => throw LinuxPlatform.Not("reading a game's exit code");
        public int? ExitCode(int pid) => throw LinuxPlatform.Not("reading a game's exit code");
    }
}
