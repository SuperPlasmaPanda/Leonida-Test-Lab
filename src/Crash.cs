// Crash catcher: what Windows itself knows about a game that closed, crashed or froze, and the likely cause in
// plain words. Only signals every build gives are used (Windows' event log, crash dumps, the card's memory, the
// commit limit); a build's own log is quoted, and read only as a last resort.
//   Collect  right after the game is gone: writes <run>-crash.txt (copied into the run's folder as crash.txt)
//   Cause    the likely cause from that text. No side effects: tested by the self test.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class Crash
    {
        // exe: the game's program; tree: the build's folder; since: when the game was started; logs: the game's own
        // output files; last: the last reading of the game (card use, video memory); commitPct: Windows' committed
        // memory as a share of its limit at the end. Never throws: a crash record must not break the run.
        public static void Collect(string outFile, string label, string exe, string tree, DateTime since, string[] logs, GameSample last, double commitPct)
        {
            double vramTotalMb = CardMemoryMb();
            var o = new List<string> { "crash record of " + label, "game started: " + since.ToString("s"), "noticed: " + DateTime.Now.ToString("s") };
            try
            {
                if (last != null) o.Add($"card at the end: {last.Gpu:0}% busy, the game held {last.Vram:0} MB of video memory" + (vramTotalMb > 0 ? $" ({100 * last.Vram / vramTotalMb:0}% of the card's {vramTotalMb:0} MB)" : ""));
                if (commitPct > 0) o.Add($"windows memory at the end: {commitPct:0}% of the commit limit");
                string name = Path.GetFileName(exe ?? "");
                // Application log: a crashed program (Application Error 1000), Windows Error Reporting (1001), a hang (1002).
                foreach (var e in Recent("Application", since, x => (x.Source == "Application Error" || x.Source == "Application Hang" || x.Source == "Windows Error Reporting") && Mentions(x.Message, name, tree)))
                {
                    var msg = e.Message ?? "";
                    var code = Regex.Match(msg, @"(?i)exception code:\s*(0x[0-9a-f]+)"); var mod = Regex.Match(msg, @"(?i)faulting module name:\s*([^,\r\n]+)");
                    if (e.Source == "Application Error" && code.Success) o.Add($"exception: {code.Groups[1].Value.ToLowerInvariant()} in {(mod.Success ? mod.Groups[1].Value.Trim() : "an unknown module")} ({e.TimeGenerated:HH:mm:ss})");
                    else if (e.Source == "Application Hang") o.Add($"hang: Windows found the program not answering ({e.TimeGenerated:HH:mm:ss})");
                    else o.Add($"windows error report ({e.TimeGenerated:HH:mm:ss}): {One(msg, 300)}");
                }
                // System log: the display driver was reset or reported an error; Windows ran out of memory.
                foreach (var e in Recent("System", since, x => Regex.IsMatch(x.Source ?? "", "(?i)^(Display|nvlddmkm|amdkmdag|amdwddmg|atikmdag|igfx|intelgfx|dxgkrnl)") || (x.Source ?? "").Contains("Resource-Exhaustion")))
                    o.Add(((e.Source ?? "").Contains("Resource-Exhaustion") ? "out of resources" : "display driver") + $" ({e.Source} {e.InstanceId & 0xFFFF}, {e.TimeGenerated:HH:mm:ss}): {One(e.Message, 300)}");
                // A crash dump Windows or the build wrote (kept beside the record when it is under 300 MB).
                foreach (var dir in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps"), tree, Path.GetDirectoryName(exe ?? "") }.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
                    foreach (var d in new DirectoryInfo(dir).GetFiles("*.dmp").Where(f => f.LastWriteTime >= since).OrderByDescending(f => f.LastWriteTime).Take(1))
                    {
                        if (d.Length < 300L << 20 && Captures.MakeRoom(d.Length >> 20, label, null) == null) { var to = Path.ChangeExtension(outFile, ".dmp"); File.Copy(d.FullName, to, true); o.Add($"dump: {to} ({d.Length >> 20} MB, copied from {d.FullName})"); }
                        else o.Add($"dump: {d.FullName} ({d.Length >> 20} MB, left where it is)");
                    }
                o.Add("last lines of the game's own output:");
                foreach (var lf in logs.Where(File.Exists)) foreach (var l in Tail(lf, 20)) o.Add("  " + (l.Length > 300 ? l.Substring(0, 300) + " …" : l));
            }
            catch (Exception ex) { o.Add("the record is incomplete: " + ex.Message); }
            o.Insert(1, "likely cause: " + Cause(string.Join("\n", o)));
            try { File.WriteAllLines(outFile, o); } catch { }
        }

        // The likely cause, most certain sign first. null when the record holds no sign at all.
        public static string Cause(string record)
        {
            record = record ?? "";
            var vram = Regex.Match(record, @"\((\d+)% of the card's"); var commit = Regex.Match(record, @"windows memory at the end: (\d+)%");
            var exc = Regex.Match(record, @"exception: (0x[0-9a-f]+) in ([^\r\n(]+)"); string code = exc.Groups[1].Value, mod = exc.Groups[2].Value.Trim();
            string head = record.Split(new[] { "last lines of the game's own output:" }, StringSplitOptions.None)[0], tail = record.Substring(head.Length);
            if (Regex.IsMatch(head, @"(?i)display driver .*(stopped responding|has stopped|reset|TDR|recovered)") || code == "0x887a0006" || code == "0x887a0007")
                return "the graphics driver stopped answering and Windows reset it (a driver reset). Often an unstable overclock, heat, or a driver bug the build triggers";
            if (code == "0x887a0005" || Regex.IsMatch(tail, "DEVICE_REMOVED|DEVICE_HUNG|(?i)device removed"))
                return (vram.Success && int.Parse(vram.Groups[1].Value) >= 95 ? "video memory ran out and the card dropped the game (device removed with the card's memory full)" : "the graphics card dropped the game (device removed): the build sent the card something it refused, or the driver was reset");
            if (head.Contains("out of resources") || (commit.Success && int.Parse(commit.Groups[1].Value) >= 95) || code == "0xc0000017" || code == "0xc000012d")
                return "Windows ran out of memory (its commit limit was reached): a bigger page file gives more room";
            if (vram.Success && int.Parse(vram.Groups[1].Value) >= 95 && Regex.IsMatch(tail, "(?i)out of memory|OUTOFMEMORY|allocation failed"))
                return "video memory ran out";
            if (head.Contains("hang:")) return "the game stopped answering (a hang), with no crash";
            if (exc.Success)
            {
                string what = code == "0xc0000005" ? "read or wrote memory it must not (access violation)" : code == "0xc00000fd" ? "ran out of stack" : code == "0xc0000409" ? "stopped itself after finding its own memory damaged" : code == "0xc000001d" ? "ran a CPU instruction this processor does not have" : code == "0xe06d7363" ? "threw an error nothing caught" : "crashed (" + code + ")";
                string where = Regex.IsMatch(mod, @"(?i)^(nv|amd|ati|ig)\w*\.(dll|sys)$") ? "the graphics driver (" + mod + ")" : Regex.IsMatch(mod, @"(?i)^(d3d12|dxgi|d3d12core|dxil|dxcompiler)") ? "DirectX (" + mod + ")" : Regex.IsMatch(mod, @"(?i)nvngx|dlss|sl\.|ffx|fsr") ? "the upscaler (" + mod + ")" : Regex.IsMatch(mod, @"(?i)^(ntdll|kernelbase|ucrtbase|vcruntime)") ? "the build's own code (seen in " + mod + ")" : "the build's own code (" + mod + ")";
                return where + " " + what;
            }
            if (Regex.IsMatch(tail, @"(?i)shader.*(failed|error|invalid)|(failed|error).*(shader|pipeline|PSO)|DXIL.*(error|invalid)")) return "a shader or pipeline could not be built (see the last lines)";
            if (Regex.IsMatch(tail, "(?i)out of memory|OUTOFMEMORY")) return "out of memory, by the build's own log";
            if (Regex.IsMatch(tail, "panicked")) return "the build's own code stopped (a panic; see the last lines)";
            return null;
        }

        // The largest graphics card's own memory, from where Windows keeps it for every make of card. 0: not known.
        static double CardMemoryMb()
        {
            double best = 0;
            try
            {
                using (var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    if (cls != null)
                        foreach (var n in cls.GetSubKeyNames().Where(x => Regex.IsMatch(x, @"^\d{4}$")))
                            using (var k = cls.OpenSubKey(n))
                            {
                                var mb = Gpu.Bytes(k?.GetValue("HardwareInformation.qwMemorySize")) ?? Gpu.Bytes(k?.GetValue("HardwareInformation.MemorySize"));
                                if (mb > 0) best = Math.Max(best, mb.Value / 1048576.0);
                            }
            }
            catch { }
            return best;
        }
        static bool Mentions(string msg, string name, string tree) => msg != null && ((name != "" && msg.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) || (!string.IsNullOrEmpty(tree) && msg.IndexOf(tree, StringComparison.OrdinalIgnoreCase) >= 0));
        static string One(string s, int max) { s = Regex.Replace(s ?? "", @"\s+", " ").Trim(); return s.Length > max ? s.Substring(0, max) + " …" : s; }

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
            catch { }
            found.Reverse(); return found;
        }

        static IEnumerable<string> Tail(string file, int n)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    fs.Seek(Math.Max(0, fs.Length - 16384), SeekOrigin.Begin);
                    using (var sr = new StreamReader(fs)) { var all = sr.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim() != "").ToList(); return all.Skip(Math.Max(0, all.Count - n)).ToList(); }
                }
            }
            catch { return new string[0]; }
        }
    }
}
