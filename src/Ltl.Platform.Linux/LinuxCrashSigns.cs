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
            // (a game mostly crashes in a thread with a name of its own, and the kernel writes that name: the Lab's own dump knows it)
            var small = Small(since).Select(f => System.IO.Path.ChangeExtension(f.FullName, ".txt")).Where(System.IO.File.Exists).Select(f => System.IO.File.ReadAllText(f).Trim()).ToList();
            var o = new List<string>();
            try
            {
                o = Read(Journal("-k", since), program ?? "", small.Select(ThreadIn).Where(t => t != "").ToArray());
                o.AddRange(Journal("-u systemd-oomd", since).Where(l => l.Contains("Killed ")).Select(l => $"out of resources (systemd-oomd): {Short(l)}"));
            }
            catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { o.Add("the system's log could not be read: " + e.Message); }   // (where the game stopped is known all the same)
            o.AddRange(small);
            return o;
        }
        internal static string ThreadIn(string said) => Regex.Match(said, "thread \"(.*)\" of \\d+").Groups[1].Value;   // (SmallDump.Stopped)
        // NVIDIA's 620 drivers lose track of a piece of memory when a mapping of it fails, mostly with the card's memory nearly full, and can
        // then freeze the whole desktop when that program closes. The line comes first. (github.com/NVIDIA/open-gpu-kernel-modules/pull/1542)
        const string LostMapping = "Failed to insert new mapping node";
        public string DriverHurt(DateTime since)
        {
            List<string> lines; try { lines = Journal("-k", since); } catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { return null; }
            return Hurt(lines);
        }
        internal static string Hurt(IEnumerable<string> lines) => lines.Any(l => l.Contains(LostMapping)) ? "NVIDIA's driver lost track of a piece of memory (a known fault of its 620 versions, mostly when the card's memory is nearly full). It can freeze the whole desktop when a game closes: save your work and restart the PC before testing on" : null;

        static IEnumerable<System.IO.FileInfo> Small(DateTime since) => System.IO.Directory.Exists(Crash.SmallDumps) ? new System.IO.DirectoryInfo(Crash.SmallDumps).GetFiles("*.core").Where(f => f.LastWriteTime >= since).OrderByDescending(f => f.LastWriteTime).Take(1) : new System.IO.FileInfo[0];

        // The Lab's own small dump; without one, the system's.
        // Where a program's memory is kept is the system's own choice (/proc/sys/kernel/core_pattern): systemd's folder, Ubuntu's, or a file
        // named core beside the program. Many systems keep none for programs that are not from their own packages.
        public IEnumerable<System.IO.FileInfo> Dumps(DateTime since, string program, string tree)
        {
            var small = Small(since).ToList(); if (small.Count > 0) return small;
            string name = System.IO.Path.GetFileName(program ?? ""), shortName = name.Length > 15 ? name.Substring(0, 15) : name; if (name == "") return new System.IO.FileInfo[0];
            var found = new List<System.IO.FileInfo>();
            void Look(string dir, string pattern) { try { if (!string.IsNullOrEmpty(dir) && System.IO.Directory.Exists(dir)) found.AddRange(new System.IO.DirectoryInfo(dir).GetFiles(pattern).Where(f => f.LastWriteTime >= since && f.Length > 0)); } catch (UnauthorizedAccessException) { } catch (System.IO.IOException) { } }
            Look("/var/lib/systemd/coredump", $"core.{shortName}.*"); Look("/var/lib/apport/coredump", $"core.*{name}.*"); foreach (var dir in new[] { tree, System.IO.Path.GetDirectoryName(program) }.Distinct()) Look(dir, "core*");
            return found.Where(f => Regex.IsMatch(f.Name, @"^core(\.|$)")).OrderByDescending(f => f.LastWriteTime).Take(1);
        }

        // The kernel's lines ("2026-12-21T07:12:09-0500 pc kernel: text") as signs. No side effects: tested by the self test.
        internal static List<string> Read(IEnumerable<string> lines, string program, params string[] threads)
        {
            var o = new List<string>(); var xids = new Dictionary<string, int>(); string shortName = program.Length > 15 ? program.Substring(0, 15) : program;   // (the kernel keeps 15 letters of a name)
            foreach (var line in lines)
            {
                var m = Regex.Match(line, @"^\S+T(\d\d:\d\d:\d\d)\S* \S+ kernel: (.*)$"); if (!m.Success) continue; string at = m.Groups[1].Value, say = m.Groups[2].Value;
                bool ours = threads.Append(shortName).Any(n => n != "" && Regex.IsMatch(say, @"(^|\W)" + Regex.Escape(n) + @"\[\d+\]"));
                var fault = Regex.Match(say, @"\]:? (segfault|general protection|trap invalid opcode|trap divide error|trap int3).*?(?: in ([^\s\[]+)\[|$)");
                if (fault.Success && (ours || program != "" && fault.Groups[2].Value == program))   // (or it crashed in the game's own code)
                    o.Add($"exception: {(fault.Groups[1].Value == "trap invalid opcode" ? "SIGILL" : fault.Groups[1].Value == "trap divide error" ? "SIGFPE" : fault.Groups[1].Value == "trap int3" ? "SIGTRAP" : "SIGSEGV")} in {(fault.Groups[2].Success ? fault.Groups[2].Value : "an unknown library")} ({at})");
                else if (Regex.IsMatch(say, @"NVRM: .*Xid"))
                {
                    var x = Regex.Match(say, @"Xid[^:]*:[^:]*:[^:]*: (\d+)|: (\d+), "); string no = x.Groups[1].Success ? x.Groups[1].Value : x.Groups[2].Value;
                    if (xids.TryGetValue(no, out var n)) xids[no] = n + 1; else { xids[no] = 1; o.Add($"display driver (NVIDIA Xid {no}, {at}): {Short(say)}"); }   // (one fault writes a line for every part of the card)
                }
                else if (Regex.IsMatch(say, @"(?i)(^|[\s\[*])(amdgpu|radeon|i915|xe|nouveau)\b.*(timeout|reset|hang|fault)")) o.Add($"display driver (kernel, {at}): {Short(say)}");
                else if (Regex.IsMatch(say, @"(?i)out of memory: killed process|oom-kill:")) o.Add($"out of resources (kernel, {at}): {Short(say)}");
            }
            foreach (var x in xids.Where(x => x.Value > 1)) { int i = o.FindIndex(l => l.StartsWith($"display driver (NVIDIA Xid {x.Key},")); o[i] += $" (and {x.Value - 1} more lines of Xid {x.Key})"; }
            return o;
        }
        static string Short(string s) => s.Length > 300 ? s.Substring(0, 300) + " …" : s;

        static List<string> Journal(string which, DateTime since)
        {
            var start = new ProcessStartInfo("journalctl", $"{which} -q --no-pager -o short-iso --since @{new DateTimeOffset(since.AddSeconds(-5)).ToUnixTimeSeconds()}") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            Process p; try { p = Process.Start(start); } catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException("the system's log could not be read: no journalctl on this PC"); }
            using (p)
            {
                var error = p.StandardError.ReadToEndAsync(); var lines = p.StandardOutput.ReadToEnd().Split('\n').Where(l => l != "").ToList(); p.WaitForExit();
                if (p.ExitCode != 0 && lines.Count == 0 && error.Result.Trim() != "") throw new InvalidOperationException("the system's log could not be read: " + error.Result.Trim());
                return lines;
            }
        }
    }
}
