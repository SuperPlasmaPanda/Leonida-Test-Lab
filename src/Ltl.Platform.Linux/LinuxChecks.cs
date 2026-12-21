// Linux's own part of `ltl selftest`: what can be checked without a game.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ltl
{
    public static class LinuxChecks
    {
        static void Must(bool so, string what) { if (!so) throw new Exception(what); }
        public static void Run(Action<string, Action> step)
        {
            step("linux: programs told from libraries, scripts and Windows programs", () =>
            {
                var dir = Lab.R("selftest-programs"); Directory.CreateDirectory(dir);
                string script = Path.Combine(dir, "play.sh"), windows = Path.Combine(dir, "victory.exe"); File.WriteAllText(script, "#!/bin/sh\n"); File.WriteAllBytes(windows, new byte[] { 77, 90, 0, 0 });
                bool is1 = Os.Processes.IsProgram(Environment.ProcessPath), is2 = Os.Processes.IsProgram(script), is3 = Os.Processes.IsProgram(windows); Directory.Delete(dir, true);
                Must(is1 && !is2 && !is3, $"this program {is1}, a script {is2}, a Windows program {is3}");
            });
            step("linux: a crash read from the kernel's lines, and its cause", () =>
            {
                void Reads(string say, string sign, string cause)
                {
                    var l = LinuxCrashSigns.Read(new[] { "2026-12-21T07:12:09-0500 pc kernel: " + say }, "nativ64-gta"); Must(l.Count == (sign == null ? 0 : 1) && (sign == null || l[0].StartsWith(sign)), $"'{say}' read as: {string.Join(" | ", l)}");
                    if (sign != null) { var c = Crash.Cause(l[0] + "\nlast lines of the game's own output:\n") ?? "(none)"; Must(c.Contains(cause), $"'{sign}': expected '{cause}', got '{c}'"); }
                }
                Reads("nativ64-gta[4121]: segfault at 10 ip 00007f12 sp 00007ffd error 4 in libnvidia-glcore.so.620.73.04[5a00,7f1200000000+1c0000] likely on CPU 3", "exception: SIGSEGV in libnvidia-glcore.so.620.73.04", "the graphics driver (libnvidia");
                Reads("traps: nativ64-gta[4121] trap invalid opcode ip:55d0 sp:7ffd error:0 in nativ64-gta[55d0,55d000+9000]", "exception: SIGILL in nativ64-gta", "CPU instruction");
                Reads("otherprogram[77]: segfault at 10 ip 00007f12 sp 00007ffd error 4 in libc.so.6[5a00,7f1200000000+1c0000]", null, null);
                Reads("NVRM: Xid (PCI:0000:0a:00): 109, pid=4121, name=nativ64-gta, Ch 00000018, errorString CTX SWITCH TIMEOUT", "display driver (NVIDIA Xid 109", "Xid 109");
                Reads("Out of memory: Killed process 4121 (nativ64-gta) total-vm:41000000kB, anon-rss:29000000kB", "out of resources (kernel", "Linux ran out of memory");
            });
            step("linux: the frame timer's numbers under PresentMon's names", () =>
            {
                var a = new FrameRing.Frame { Start = 1000000000, End = 1002000000 }; var b = new FrameRing.Frame { Start = 1010000000, End = 1011000000, Waited = 3000000, CardFirst = 1004000000, CardLast = 1012000000, CardBusy = 7000000, HasCard = true, SameClock = true };
                string row = PresentMonRows.Row("game", 7, a, b, 1000000000, false), want = "game,7,10.0000,10.0000,1.0000,8.0000,1.0000,3.0000,2.0000,8.0000,7.0000,1.0000"; Must(row == want, $"{row} (expected {want})");
                b.HasCard = false; row = PresentMonRows.Row("game", 7, a, b, 0, true); Must(row.EndsWith(",3.0000,NA,NA,NA,NA") && row.StartsWith("game,7,1010000000,") && row.Split(',').Length == PresentMonRows.Head(true).Split(',').Length, row);
                Must(File.Exists(FrameLayer.Unpacked()), "the timer was not unpacked");
            });
            step("linux: a build's own timings read over shared memory", () =>
            {
                int pid = Environment.ProcessId; var file = "/dev/shm/LTL-hook-" + pid; var block = new byte[HookReader.Size];
                System.Text.Encoding.ASCII.GetBytes(HookReader.Magic).CopyTo(block, 0); BitConverter.GetBytes(1).CopyTo(block, 8); BitConverter.GetBytes(pid).CopyTo(block, 12); BitConverter.GetBytes(2L).CopyTo(block, 32); BitConverter.GetBytes(125).CopyTo(block, 4100);
                try
                {
                    File.WriteAllBytes(file, block);
                    using (var r = HookReader.Open(pid)) { Must(r != null, "the block was not found"); var s = r.Read(); Must(s != null && s.Presents == 125, "its frames were not read"); }
                    var asked = BitConverter.ToInt64(File.ReadAllBytes(file), 24); var now = Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency; Must(Math.Abs(now - asked) < 2000, $"the reader's time {asked} is not this PC's {now}");
                }
                finally { File.Delete(file); }
            });
        }
    }
}
