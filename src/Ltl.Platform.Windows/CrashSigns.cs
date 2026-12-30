// What Windows wrote down about a crashed program: its own event logs, and the exit code of a watched one.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public sealed class WindowsCrashSigns : ICrashSigns
    {
        public string DriverHurt(DateTime since) => null;   // (a fault of NVIDIA's Linux driver only)
        // (Windows' own folder has every program's dumps, "<program>.exe.<process>.dmp": only the build's programs count)
        static bool OfBuild(System.IO.FileInfo dump, string own, string program, string tree)
        {
            if (!string.Equals(dump.DirectoryName, own, StringComparison.OrdinalIgnoreCase)) return true;
            var m = Regex.Match(dump.Name, @"^(.+?)(\(\d+\))?\.\d+\.dmp$", RegexOptions.IgnoreCase); if (!m.Success) return false; var exe = m.Groups[1].Value;
            return string.Equals(exe, System.IO.Path.GetFileName(program ?? ""), StringComparison.OrdinalIgnoreCase) || (!string.IsNullOrEmpty(tree) && System.IO.File.Exists(System.IO.Path.Combine(tree, exe)));
        }
        public IEnumerable<System.IO.FileInfo> Dumps(DateTime since, string program, string tree)
        {
            var own = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps");
            return new[] { own, tree, System.IO.Path.GetDirectoryName(program ?? "") }.Where(d => !string.IsNullOrEmpty(d) && System.IO.Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase)
                .SelectMany(dir => new System.IO.DirectoryInfo(dir).GetFiles("*.dmp").Where(f => f.LastWriteTime >= since && OfBuild(f, own, program, tree)).OrderByDescending(f => f.LastWriteTime).Take(1));
        }
        public List<string> Since(DateTime since, string name, string tree)
        {
            var o = new List<string>();
            // Application log: a crashed program (Application Error 1000), Windows Error Reporting (1001), a hang (1002).
            foreach (var e in Recent("Application", since, x => (x.Source == "Application Error" || x.Source == "Application Hang" || x.Source == "Windows Error Reporting") && Mentions(x.Message, name, tree)))
            {
                var msg = e.Message ?? "";
                // (the message is in Windows' own language; its values are not: program, version, time stamp, module, version, time stamp, exception code)
                var values = e.ReplacementStrings ?? new string[0]; var code = Regex.Match(values.Length > 6 ? values[6] : "", @"(?i)^(?:0x)?([0-9a-f]{1,8})$");
                if (e.Source == "Application Error" && code.Success) o.Add($"exception: 0x{code.Groups[1].Value.ToLowerInvariant().PadLeft(8, '0')} in {(values[3].Trim() != "" ? values[3].Trim() : "an unknown module")} ({e.TimeGenerated:HH:mm:ss})");
                else if (e.Source == "Application Hang") o.Add($"hang: Windows found the program not answering ({e.TimeGenerated:HH:mm:ss})");
                else o.Add($"windows error report ({e.TimeGenerated:HH:mm:ss}): {Crash.One(msg, 300)}");
            }
            // System log: the display driver was reset or reported an error; Windows ran out of memory.
            foreach (var e in Recent("System", since, x => Regex.IsMatch(x.Source ?? "", "(?i)^(Display|nvlddmkm|amdkmdag|amdwddmg|atikmdag|igfx|intelgfx|dxgkrnl)") || (x.Source ?? "").Contains("Resource-Exhaustion")))
                o.Add(((e.Source ?? "").Contains("Resource-Exhaustion") ? "out of resources" : "display driver") + $" ({e.Source} {e.InstanceId & 0xFFFF}, {e.TimeGenerated:HH:mm:ss}): {Crash.One(e.Message, 300)}");
            return o;
        }
        static bool Mentions(string msg, string name, string tree) => msg != null && ((name != "" && msg.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) || (!string.IsNullOrEmpty(tree) && msg.IndexOf(tree, StringComparison.OrdinalIgnoreCase) >= 0));
        // The newest entries of a Windows log since a moment, newest 400 looked at (reading backwards is quick).
        static List<EventLogEntry> Recent(string logName, DateTime since, Func<EventLogEntry, bool> want)
        {
            var found = new List<EventLogEntry>();
            try
            {
                using (var log = new EventLog(logName))
                {
                    int n = log.Entries.Count;
                    for (int i = n - 1; i >= Math.Max(0, n - 400); i--)
                    {
                        var e = log.Entries[i]; if (e.TimeGenerated < since.AddSeconds(-5)) break;
                        if (want(e)) found.Add(e);
                    }
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            found.Reverse(); return found;
        }

    }

    static class ExitCodes
    {
        // ---------------- the exit code ----------------
        // A process's exit code can be read only through a handle opened before it ended: Watch opens one (once per pid,
        // with the least rights: wait and read its state), ExitCode reads it once the game is gone and lets it go.
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)] static extern bool GetExitCodeProcess(IntPtr h, out int code);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        static readonly Dictionary<int, IntPtr> watched = new Dictionary<int, IntPtr>();
        public static void Watch(int pid)
        {
            if (pid <= 0) return;
            lock (watched) { if (watched.ContainsKey(pid)) return; try { var h = OpenProcess(0x00100000 | 0x1000, false, pid); if (h != IntPtr.Zero) watched[pid] = h; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        }
        // null: not watched, or still running.
        public static int? ExitCode(int pid)
        {
            lock (watched)
            {
                if (!watched.TryGetValue(pid, out var h)) return null;
                try { if (!GetExitCodeProcess(h, out var code) || code == 259 && WaitForSingleObject(h, 0) != 0) return null; CloseHandle(h); watched.Remove(pid); return code; }   // (259: still running, or a program that ended with just that number)
                catch { return null; }
            }
        }
    }
}
