// Crash catcher: what Windows itself knows about a game that closed, crashed or froze, and the likely cause in
// plain words. Only signals every build gives are used (Windows' event log, crash dumps, the card's memory, the
// commit limit); a build's own log is quoted, and read only as a last resort.
//   Collect  right after the game is gone: writes <run>-crash.txt (copied into the run's folder as crash.txt)
//   Cause    the likely cause from that text. No side effects: tested by the self test.
//   Watch    keeps a handle to the game while it runs, so its exit code can still be read once it is gone (ExitCode).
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
        // memory as a share of its limit at the end; before: what the Lab saw in the minutes before. Never throws: a crash record must not break the run.
        internal const string LastLines = "last lines of the game's own output:";   // (the record's last part starts here)
        public const long DumpLimit = 300L << 20;   // bytes
        public static string SmallDumps => Path.Combine(Lab.Results, "small-dumps");   // (Linux: the Lab's own dumps, waiting for their record)
        public static void Collect(string outFile, string label, string exe, string tree, DateTime since, string[] logs, GameSample last, double commitPct, int? exitCode = null, IEnumerable<string> before = null)
        {
            double vramTotalMb = 0; try { vramTotalMb = Os.Pc.CardMemoryMb(); } catch (NotOnThisSystem) { }   // (0: not known, and left out below)
            var o = new List<string> { "crash record of " + label, "game started: " + since.ToString("s"), "noticed: " + DateTime.Now.ToString("s") };
            try
            {
                if (exitCode != null) o.Add(ExitLine(exitCode.Value));
                // (Vram -1: Windows gave no reading of the game's video memory, which is not 0 MB)
                if (last != null) o.Add("card at the end: " + (last.Gpu < 0 ? "" : $"{last.Gpu:0}% busy, ") + (last.Vram < 0 ? "the game's video memory not known" : $"the game held {last.Vram:0} MB of video memory" + (vramTotalMb > 0 ? $" ({100 * last.Vram / vramTotalMb:0}% of the card's {vramTotalMb:0} MB)" : "")));
                if (commitPct > 0) o.Add($"{Os.Name.ToLowerInvariant()} memory at the end: {commitPct:0}% of the commit limit");
                if (Runtimes.LacksDirectX(exe, wait: true)) o.Add(LacksDirectXLine);
                string name = Path.GetFileName(exe ?? "");
                try { o.AddRange(Os.Crashes.Since(since, name, tree)); } catch (Exception e) when (e is NotOnThisSystem || e is InvalidOperationException) { o.Add(e.Message); }   // (said in the record; the rest of it is still made)
                // (a Vulkan game whose card is lost ends in its own way, with no exit code that says so: the Lab's card timer was told)
                if (CardCrash(label, since) is string card) o.Add(card);
                else if (CardFile(label, since) is string steps) foreach (var line in U.Lines(steps).Where(x => x.Trim() != "").Take(12)) o.Add("the Lab's card timer: " + line.Trim());
                // A game that catches its own crash says itself what happened (nativ64: "fatal SIGSEGV (11) at address ..."); the system then keeps no dump.
                foreach (var line in OwnReport(logs)) o.Add("the game's own crash report: " + line);
                // A crash dump Windows or the build wrote (kept beside the record when it is under 300 MB).
                foreach (var d in Os.Crashes.Dumps(since, exe, tree))
                {
                    if (d.DirectoryName == SmallDumps) { var kept = Path.ChangeExtension(outFile, ".core"); File.Move(d.FullName, kept, true); o.Add($"dump: {kept} ({d.Length / 1048576.0:0.0} MB: every thread's place and stack, and the files loaded; gdb opens it)"); }
                    else if (d.Length <= DumpLimit && Captures.MakeRoom(d.Length >> 20, label, null) == null) { var to = Path.ChangeExtension(outFile, d.Extension == ".dmp" ? ".dmp" : ".core" + (d.Extension == ".zst" || d.Extension == ".lz4" ? d.Extension : "")); CopyDump(d.FullName, to); o.Add($"dump: {to} ({d.Length >> 20} MB, copied from {d.FullName})"); }
                    else o.Add($"dump: {d.FullName} ({d.Length >> 20} MB, left where it is)");
                }
                if (before != null) o.AddRange(before);
                o.Add(LastLines);
                foreach (var lf in logs.Where(File.Exists)) foreach (var l in Tail(lf, 20)) o.Add("  " + (l.Length > 300 ? l.Substring(0, 300) + " …" : l));
            }
            catch (Exception ex) { o.Add("the record is incomplete: " + ex.Message); }
            o.Insert(1, "likely cause: " + (Cause(string.Join("\n", o)) ?? NoSign));
            try { File.WriteAllLines(outFile, o); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }

        // (a dump is written read-only on Linux: its copy is this person's to replace and delete, as every file here)
        static void CopyDump(string from, string to)
        {
            if (File.Exists(to)) File.Delete(to); File.Copy(from, to);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(to, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        // The card timer's file of a card that was lost since then, of a run or of Play; null: it was not lost.
        static string CardFile(string label, DateTime since) => new[] { Lab.R(label + "-gpu-crash.txt"), Lab.R(Path.Combine("play", label + "-gpu-crash.txt")) }.FirstOrDefault(f => File.Exists(f) && File.GetLastWriteTime(f) >= since);
        // What the Lab's card timer wrote when the card was lost (<run>-gpu-crash.txt), as one line; null: it was not lost.
        static string CardCrash(string label, DateTime since)
        {
            if (Os.Name != "Linux") return null;   // (Windows tells it by itself: its event log and the game's exit code)
            var file = CardFile(label, since); if (file == null) return null;
            var l = U.Lines(file); var step = l.Select(x => Regex.Match(x, @"The step it was on: (.+)\.$")).FirstOrDefault(m => m.Success); var address = l.FirstOrDefault(x => x.StartsWith("The card ") && x.Contains("memory it should not have"));
            return "graphics card lost: " + l.FirstOrDefault() + (step != null ? " It was on: " + step.Groups[1].Value + "." : "") + (address != null ? " " + address : "");
        }

        // The card was lost while the game itself is still there: it waits for the card for good, and shows nothing more.
        public static bool CardLost(string label, DateTime since) => CardCrash(label, since) != null;

        // What the record says when nothing in it points anywhere (no exit code, no error from Windows, no dump, no line of
        // the game's own): said plainly, never left blank.
        public static string NoSign => "not known: the game left no sign (no exit code, no error from " + Os.Name + ", no crash dump, nothing in its own output)";
        public static string ExitLine(int code) => $"exit code: 0x{code:x8} ({code})" + (Os.Name == "Linux" && Signal(code) is string s ? ", ended by " + s : "");
        // Linux: a program ended by a signal has 128 + its number as exit code. null: it ended by itself.
        internal static string Signal(int code) => code == 134 ? "SIGABRT" : code == 139 ? "SIGSEGV" : code == 135 ? "SIGBUS" : code == 132 ? "SIGILL" : code == 136 ? "SIGFPE" : code == 133 ? "SIGTRAP" : code == 137 ? "SIGKILL" : code == 143 ? "SIGTERM" : null;
        // What a program's exit code or exception code means, in plain words.
        internal static string CodeWords(string code) => code == "SIGSEGV" || code == "SIGBUS" ? "read or wrote memory it must not (" + code + ")" : code == "SIGILL" ? "ran a CPU instruction this processor does not have" : code == "SIGFPE" ? "divided by zero" : code == "SIGABRT" ? "stopped itself (SIGABRT)" : code == "SIGTRAP" ? "stopped itself on a check of its own (SIGTRAP)" : code == "SIGKILL" ? "was ended from outside (SIGKILL: by a person, or by Linux when memory runs out)" : code == "SIGTERM" ? "was asked to end from outside (SIGTERM)" : code == "0xc0000005" ? "read or wrote memory it must not (access violation)" : code == "0xc00000fd" ? "ran out of stack" : code == "0xc0000409" ? "stopped itself after finding its own memory damaged" : code == "0xc000001d" ? "ran a CPU instruction this processor does not have" : code == "0xc000013a" ? "was closed from outside (Ctrl+C, or its console window was closed)" : code == "0xe06d7363" ? "threw an error nothing caught" : "crashed (" + code + ")";

        // The likely cause, most certain sign first. null when the record holds no sign at all.
        public static string Cause(string record)
        {
            record = record ?? "";
            var vram = Regex.Match(record, @"\((\d+)% of the card's"); var commit = Regex.Match(record, @"(?:windows|linux) memory at the end: (\d+)%");
            var exc = Regex.Match(record, @"exception: (0x[0-9a-f]+|SIG[A-Z]+) in ([^\r\n(]+)"); string code = exc.Groups[1].Value, mod = exc.Groups[2].Value.Trim();
            string head = record.Split(new[] { LastLines }, StringSplitOptions.None)[0], tail = record.Substring(head.Length);
            // (a game that ends on a DirectX error returns that error as its exit code: DXGI's device removed 0x887a0005,
            //  hung 0x887a0006, reset 0x887a0007 are read the same as when Windows reports them)
            var exit = Regex.Match(head, @"exit code: (0x[0-9a-f]{8}) \((-?\d+)\)"); string exitHex = exit.Success ? exit.Groups[1].Value : "";
            if (code == "" && Regex.IsMatch(exitHex, "^0x887a000[5-7]$")) code = exitHex;
            if (Regex.Match(head, "(?m)^" + RefusedAtStart.Line + @"(\S+)") is { Success: true } no) return $"the build doesn't know {no.Groups[1].Value}, which the Lab gave it, and ended itself";
            var lost = Regex.Match(head, @"(?m)^graphics card lost: .+$");
            if (lost.Success)
            {
                var on = Regex.Match(lost.Value, @"It was on: ([^.]+)\."); var did = Regex.Match(lost.Value, @"(wrote|read) memory it should not have");
                return (vram.Success && int.Parse(vram.Groups[1].Value) >= 95 ? "video memory ran out and the card dropped the game" : "the graphics card dropped the game: the build sent the card something it could not do" + (did.Success ? $" (it {did.Groups[1].Value} memory it should not have)" : "") + ", or the driver was reset") + (on.Success ? ". The card was on: " + on.Groups[1].Value : "");
            }
            var xid = Regex.Match(head, @"display driver \(NVIDIA Xid (\d+)");
            if (xid.Success || Regex.IsMatch(head, @"display driver \(kernel"))
                return "the graphics driver reported a fault of the card" + (xid.Success ? $" (NVIDIA error Xid {xid.Groups[1].Value}" + (xid.Groups[1].Value == "79" ? ": the card dropped off the bus, often power, heat or an unstable overclock" : "") + ")" : "") + ": the build sent the card something it could not do, or the driver was reset";
            if (Regex.IsMatch(head, @"(?i)display driver .*(stopped responding|has stopped|reset|TDR|recovered)") || code == "0x887a0006" || code == "0x887a0007")
                return "the graphics driver stopped answering and Windows reset it (a driver reset). Often an unstable overclock, heat, or a driver bug the build triggers";
            if (code == "0x887a0005" || Regex.IsMatch(tail, "DEVICE_REMOVED|DEVICE_HUNG|DEVICE_LOST|DeviceLost|(?i)device removed|device lost"))
                return (vram.Success && int.Parse(vram.Groups[1].Value) >= 95 ? "video memory ran out and the card dropped the game (device removed with the card's memory full)" : "the graphics card dropped the game (device removed): the build sent the card something it refused, or the driver was reset");
            if (head.Contains("out of resources") || (commit.Success && int.Parse(commit.Groups[1].Value) >= 95) || code == "0xc0000017" || code == "0xc000012d")
                return Regex.IsMatch(head, @"out of resources \((kernel|systemd)") || head.Contains("linux memory at the end") ? "Linux ran out of memory and ended a program: more swap space gives more room" : "Windows ran out of memory (its commit limit was reached): a bigger page file gives more room";
            if (vram.Success && int.Parse(vram.Groups[1].Value) >= 95 && Regex.IsMatch(tail, "(?i)out of memory|OUTOFMEMORY|allocation failed"))
                return "video memory ran out";
            if (head.Contains("hang:")) return "the game stopped answering (a hang), with no crash";
            // (Windows refused the DirectX version the program asks for; the program returns that as its exit code, or says it before it closes)
            if (Regex.IsMatch(exitHex + "\n" + record, "(?i)0x887e0003"))
                return DirectXRefused(head.Contains(LacksDirectXLine));
            var own = Regex.Match(head, @"(?m)^the game's own crash report: .+$");
            if (own.Success && !exc.Success)
            {
                var sig = Regex.Match(own.Value, @"\bSIG(SEGV|BUS|ILL|FPE|ABRT|TRAP)\b"); bool violation = Regex.IsMatch(own.Value, @"(?i)0xc0000005|access violation");
                return "the game " + (sig.Success ? CodeWords(sig.Value) : violation ? CodeWords("0xc0000005") : "crashed") + ", by its own crash report" + (head.Contains("\ndump: ") ? "" : " (it caught the crash itself, so no dump of it was kept)");
            }
            if (exc.Success)
            {
                string what = CodeWords(code);
                // (the upscalers before the drivers: amd_fidelityfx_*.dll and nvngx_*.dll start with a card maker's name too)
                string where = Regex.IsMatch(mod, @"^lib(nvidia|GLX_nvidia|EGL_nvidia|vulkan_(radeon|intel)|drm_)|^radeonsi") ? "the graphics driver (" + mod + ")" : Regex.IsMatch(mod, @"^lib(c|stdc\+\+|gcc_s|pthread|m)\.so") ? "the build's own code (seen in " + mod + ")" : Regex.IsMatch(mod, @"(?i)nvngx|dlss|^sl\.|ffx|fsr|fidelityfx|xess") ? "the upscaler (" + mod + ")" : Regex.IsMatch(mod, @"(?i)^(nv|amd|ati|ig)\w*\.(dll|sys)$") ? "the graphics driver (" + mod + ")" : Regex.IsMatch(mod, @"(?i)^(d3d12|dxgi|d3d12core|dxil|dxcompiler)") ? "DirectX (" + mod + ")" : Regex.IsMatch(mod, @"(?i)^(ntdll|kernelbase|ucrtbase|vcruntime)") ? "the build's own code (seen in " + mod + ")" : "the build's own code (" + mod + ")";
                return where + " " + what;
            }
            if (Regex.IsMatch(tail, @"(?i)shader.*(failed|error|invalid)|(failed|error).*(shader|pipeline|PSO)|DXIL.*(error|invalid)")) return "a shader or pipeline could not be built (see the last lines)";
            if (Regex.IsMatch(tail, "(?i)out of memory|OUTOFMEMORY")) return "out of memory, by the build's own log";
            if (Regex.IsMatch(tail, "panicked")) return "the build's own code stopped (a panic; see the last lines)";
            // Last: the exit code alone (every program has one). A Windows error code (0xC...) says how it crashed; 0 is a
            // program that ended itself as if asked to quit; any other is the build's own code for why it stopped.
            if (exit.Success)
            {
                if (Regex.Match(head, @"ended by (SIG[A-Z]+)") is Match sig && sig.Success) return "the game " + CodeWords(sig.Groups[1].Value) + ", with nothing in the kernel's log";
                string hex = exit.Groups[1].Value; long n = Convert.ToInt64(hex, 16);
                if (n == 0xFFFFFFFFL) return "the game was ended from outside, or by an error of its own (exit code -1), with nothing in its own output";
                if (n >= 0xC0000000L) return "the game " + CodeWords(Regex.Replace(hex, "^0x0*", "0x")) + $", with no error report from {Os.Name}";
                if (n >= 0x80000000L) return $"the game stopped on the error code {hex}, a Windows or DirectX error, with no error report from Windows";
                if (n == 0) return "the game ended itself (exit code 0, as if asked to quit), with no error from " + Os.Name + " and nothing in its own output";
                if (CalledOffLine((int)n, tail.Split('\n')) is string off) return $"{CalledOff}, by its own words: \"{off}\"";
                return $"the game stopped with its own exit code {exit.Groups[2].Value} ({hex}) and no error from {Os.Name}";
            }
            return null;
        }

        // A build without the DirectX 12 file it was made to run with: a download not fully unpacked or not set up, no crash of its code.
        internal const string NoDirectX = "the build's own DirectX 12 file is missing";
        // What 0x887E0003 means for a game or a build's own tool (lacks: Runtimes.LacksDirectX of its program).
        internal static string DirectXRefused(bool lacks) =>
            lacks ? NoDirectX + ": " + Runtimes.DirectXFile + " is not beside its program. Open the build's own launcher once and let it finish its setup, or unpack the build's whole download again"
                : "Windows refused the DirectX version this build asks for (0x887E0003): its " + Runtimes.DirectXFile + " is of another version than its program, or damaged. Unpack the build's whole download again";
        internal const string LacksDirectXLine = "not beside the program: " + Runtimes.DirectXFile;

        // A build that asks the person for something before it starts (a file it needs, say) and gets a no ends itself with a code of its
        // own. That is no crash. Read from its last lines, and only for such a code: a crash has Windows' code or a signal.
        internal const string CalledOff = "the build called off its own start";
        static readonly Regex CalledOffWords = new Regex(@"(?i)\b(run|start|launch|start-?up)\b( (is|was|has been))? (cancell?ed|called off)\b|\b(cancell?ed|called off) by (the |a )?(user|player|person)\b");
        internal static string CalledOffLine(int code, IEnumerable<string> last) => PlayRecord.NormalEnd(code) || code < 0 || Os.Name == "Linux" && Signal(code) != null ? null : last.Where(l => CalledOffWords.IsMatch(l)).Select(l => One(l, 200)).LastOrDefault();

        internal static string One(string s, int max) { s = Regex.Replace(s ?? "", @"\s+", " ").Trim(); return s.Length > max ? s.Substring(0, max) + " …" : s; }

        // The first lines of a crash report the game wrote itself, the last one in its output: the line that names the crash and the plain lines after it
        // (a thread's name, what it read), not its registers and stack. Empty: it wrote none.
        internal static List<string> OwnReport(IEnumerable<string> logs)
        {
            var o = new List<string>();
            foreach (var lf in logs.Where(File.Exists))
            {
                var l = Tail(lf, 5000).ToList(); int at = l.FindLastIndex(x => FatalLine.IsMatch(x)); if (at < 0) continue;
                o.Clear(); o.Add(One(l[at], 300));
                for (int i = at + 1; i < l.Count && i <= at + 4; i++) if (!RegisterLine.IsMatch(l[i])) o.Add(One(l[i], 300)); else break;
            }
            return o;
        }
        static readonly Regex FatalLine = new Regex(@"(?i)\b(fatal|unhandled|uncaught|caught)\b.{0,40}\b(SIG(SEGV|BUS|ILL|FPE|ABRT|TRAP)\b|signal \d+|exception|access violation)");
        static readonly Regex RegisterLine = new Regex(@"^\S*:?\s*(r[a-z0-9]{1,3}|e[a-z]{2}|rip|rflags|eflags|stack|code|x\d+|pc|sp)\b\s+(0x|\[|rsp|rip)");

        internal static IEnumerable<string> Tail(string file, int n)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    fs.Seek(Math.Max(0, fs.Length - Math.Max(16384, n * 300L)), SeekOrigin.Begin);   // (about 300 bytes a line)
                    using (var sr = new StreamReader(fs)) { var all = sr.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim() != "").ToList(); return all.Skip(Math.Max(0, all.Count - n)).ToList(); }
                }
            }
            catch { return new string[0]; }
        }
    }
}
