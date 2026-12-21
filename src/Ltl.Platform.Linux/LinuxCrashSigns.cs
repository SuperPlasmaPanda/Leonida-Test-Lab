// What Linux wrote down about a crashed program: the kernel's messages (a crash and the library it was in, a graphics card
// fault or reset, a program ended for want of memory) and systemd's own memory guard. Read with journalctl, which a user in
// the group adm may do; the lines have the same beginnings as Windows' signs, so Crash.Cause reads both.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public sealed class LinuxCrashSigns : ICrashSigns
    {
        public List<string> Since(DateTime since, string program, string tree)
        {
            var o = Read(Journal("-k", since), program ?? "");
            o.AddRange(Journal("-u systemd-oomd", since).Where(l => l.Contains("Killed ")).Select(l => $"out of resources (systemd-oomd): {Short(l)}"));
            return o;
        }

        // The kernel's lines ("2026-12-21T07:12:09-0500 pc kernel: text") as signs. No side effects: tested by the self test.
        internal static List<string> Read(IEnumerable<string> lines, string program)
        {
            var o = new List<string>(); string shortName = program.Length > 15 ? program.Substring(0, 15) : program;   // (the kernel keeps 15 letters of a name)
            foreach (var line in lines)
            {
                var m = Regex.Match(line, @"^\S+T(\d\d:\d\d:\d\d)\S* \S+ kernel: (.*)$"); if (!m.Success) continue; string at = m.Groups[1].Value, say = m.Groups[2].Value;
                bool ours = shortName != "" && Regex.IsMatch(say, @"(^|\W)" + Regex.Escape(shortName) + @"\[\d+\]");
                var fault = Regex.Match(say, @"\]:? (segfault|general protection|trap invalid opcode|trap divide error|trap int3).*?(?: in ([^\s\[]+)\[|$)");
                if (fault.Success && ours) o.Add($"exception: {(fault.Groups[1].Value == "trap invalid opcode" ? "SIGILL" : fault.Groups[1].Value == "trap divide error" ? "SIGFPE" : fault.Groups[1].Value == "trap int3" ? "SIGTRAP" : "SIGSEGV")} in {(fault.Groups[2].Success ? fault.Groups[2].Value : "an unknown library")} ({at})");
                else if (Regex.IsMatch(say, @"NVRM: .*Xid")) { var x = Regex.Match(say, @"Xid[^:]*:[^:]*:[^:]*: (\d+)|: (\d+), "); o.Add($"display driver (NVIDIA Xid {(x.Groups[1].Success ? x.Groups[1].Value : x.Groups[2].Value)}, {at}): {Short(say)}"); }
                else if (Regex.IsMatch(say, @"(?i)(amdgpu|radeon|i915|xe|nouveau)\b.*(timeout|reset|hang|fault)")) o.Add($"display driver (kernel, {at}): {Short(say)}");
                else if (Regex.IsMatch(say, @"(?i)out of memory: killed process|oom-kill:")) o.Add($"out of resources (kernel, {at}): {Short(say)}");
            }
            return o;
        }
        static string Short(string s) => s.Length > 300 ? s.Substring(0, 300) + " …" : s;

        static List<string> Journal(string which, DateTime since)
        {
            var start = new ProcessStartInfo("journalctl", $"{which} -q --no-pager -o short-iso --since @{new DateTimeOffset(since.AddSeconds(-5)).ToUnixTimeSeconds()}") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using (var p = Process.Start(start))
            {
                var error = p.StandardError.ReadToEndAsync(); var lines = p.StandardOutput.ReadToEnd().Split('\n').Where(l => l != "").ToList(); p.WaitForExit();
                if (p.ExitCode != 0 && lines.Count == 0 && error.Result.Trim() != "") throw new InvalidOperationException("the system's log could not be read: " + error.Result.Trim());
                return lines;
            }
        }
    }
}
