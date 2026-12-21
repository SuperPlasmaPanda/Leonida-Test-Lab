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
        // `ltl windowcheck <program> <arguments> <folder for the pictures>`: every job with a game's window, on a real program (tests/linux-game).
        public static int Windows(string exe, string args, string pictures)
        {
            Directory.CreateDirectory(pictures); Lab.Init(Path.Combine(pictures, "lab")); int bad = 0, open = 0; void Say(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
            // (a locked PC gives the keyboard to no window: what needs it is left open, and said so)
            bool locked = Os.Windows.Locked(); void InFront(bool ok, string what) { if (locked) { open++; Console.WriteLine("OPEN  not checked, the PC is locked: " + what); } else Say(ok, what); }
            Os.Windows.KeepAwake(); IntPtr before = Os.Windows.Front(); Console.WriteLine($"desktop drawn by card {GameSettings.DesktopCard() ?? "(not told)"}, lacking: {string.Join(", ", WaylandWindows.Desktop()?.Missing() ?? new System.Collections.Generic.List<string>())}; in front: '{Os.Windows.Caption(before)}'");
            var o = Path.Combine(pictures, "out.txt"); string Out() { using (var f = new StreamReader(new FileStream(o, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) return f.ReadToEnd(); }
            var env = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(x => (string)x.Key, x => (string)x.Value); FrameLayer.Add(env); WaylandWindows.Desktop();
            LinuxStart Begin(string name) => new LinuxStart(exe, args, pictures, Path.Combine(pictures, name + ".txt"), Path.Combine(pictures, name + "-err.txt"), string.Join("\0", env.Select(e => e.Key + "=" + e.Value)) + "\0", false);
            IntPtr Find(LinuxStart p) { var w = IntPtr.Zero; for (int i = 0; i < 100 && w == IntPtr.Zero && !p.HasExited; i++) { System.Threading.Thread.Sleep(100); w = Os.Windows.Largest((uint)p.Id); } return w; }
            // (a second one stands for the program a person was using)
            using (var other = Begin("other"))
            {
                var mine = Find(other); System.Threading.Thread.Sleep(1000);
                using (var g = Begin("out"))
                try
                {
                    var time = Stopwatch.StartNew(); var w = Find(g); Say(w != mine, "it is not taken for the other window");
                    var s = FrameRing.SurfaceOf(g.Id); Say(w != IntPtr.Zero && s != null, $"found its window in {time.ElapsedMilliseconds} ms: '{Os.Windows.Caption(w)}', {(s?.Kind == 2 ? "Wayland" : "X11")}, {s?.Width}x{s?.Height}"); if (w == IntPtr.Zero) return 1;
                    System.Threading.Thread.Sleep(1000); s = FrameRing.SurfaceOf(g.Id); int Keys() => Out().Split('\n').Count(l => l.StartsWith("key 40 "));
                    Os.Windows.GiveFocus(mine); System.Threading.Thread.Sleep(500); InFront(Os.Windows.Front() == mine, "the window that was in front before is back in front"); 
                    string Shot(string name) { var f = Path.Combine(pictures, name + ".jpg"); File.Delete(f); string why = null; Os.Windows.SaveShot(g.Id, f, a => a(), x => { }, x => why = x); if (File.Exists(f)) using (var p = Os.Pictures.Open(f)) return $"{p.Width}x{p.Height}"; return why; }
                    var size = $"{s.Width}x{s.Height}"; time.Restart(); var got = Shot("behind"); Say(got == size, $"its picture while another window is in front: {got}, {time.ElapsedMilliseconds} ms");
                    Os.Windows.PressEnter(w); System.Threading.Thread.Sleep(300); Say(Keys() == 1, $"Enter reached it {Keys()} times (1 pressed) while another window was in front"); InFront(Os.Windows.Front() == mine, "the other window is still in front after it");
                    Os.Windows.GiveFocus(w); System.Threading.Thread.Sleep(500); InFront(Os.Windows.Front() == w && Os.Windows.FrontProcess() == (uint)g.Id, "brought to the front, and told as the program in front");
                    Os.Windows.PressEnter(w); System.Threading.Thread.Sleep(300); Say(Keys() == 2, $"Enter reached it {Keys()} times (2 pressed)"); System.Threading.Thread.Sleep(2500); got = Shot("in-front"); Say(got == size, "its picture in front: " + got);
                    // What it costs: the same seconds with and without all that a run asks of the window (twice a second), in turns.
                    double still = 0, asked = 0, shots = 0; using (var ring = FrameRing.Open(g.Id))
                        for (int round = 0; round < 9; round++)
                        {
                            long n = ring.Written; var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 2000) { if (round % 3 > 0) { Os.Windows.Largest((uint)g.Id); Os.Windows.FrontProcess(); Os.Windows.LastInputTick(); Os.Windows.Caption(w); if (round % 3 == 2) Shot("cost"); } System.Threading.Thread.Sleep(500); }
                            double fps = (ring.Written - n) / t.Elapsed.TotalSeconds / 3; if (round % 3 == 0) still += fps; else if (round % 3 == 1) asked += fps; else shots += fps;
                        }
                    Say(Math.Abs(asked / still - 1) < 0.02, $"cost: {still:0.0} fps left alone, {asked:0.0} while the Lab watches its window as in a run, {shots:0.0} with a picture twice a second as well");
                    uint t0 = Os.Windows.LastInputTick(); Console.WriteLine($"      a person's last keyboard or mouse use: {unchecked((uint)Environment.TickCount64 - t0) / 1000.0:0.0} s ago"); Os.Windows.PressKey(w, 0x1B, 1); for (int i = 0; i < 30 && !g.HasExited; i++) System.Threading.Thread.Sleep(100); Say(g.HasExited, "Escape closed it");
                    Say(!Os.Windows.Exists(w), "its window is gone"); 
                }
                finally { g.End(); other.End(); if (before != IntPtr.Zero) Os.Windows.GiveFocus(before); }
            }
            Console.WriteLine((bad == 0 ? "ALL OK" : bad + " FAILED") + (open > 0 ? $", {open} NOT CHECKED (unlock the PC and run it again)" : "")); return bad == 0 ? 0 : 1;
        }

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
                string row = PresentMonRows.Row("game", 7, a, b, 1000000000, false, false), want = "game,7,10.0000,10.0000,1.0000,8.0000,1.0000,3.0000,2.0000,8.0000,7.0000,1.0000,Vulkan,,"; Must(row == want, $"{row} (expected {want})");
                b.HasCard = false; b.Handed = 1; b.Way = 2; row = PresentMonRows.Row("game", 7, a, b, 0, true, true); Must(row.EndsWith(",3.0000,NA,NA,NA,NA,Vulkan,0,1,X11: Flip") && row.StartsWith("game,7,1010000000,") && row.Split(',').Length == PresentMonRows.Head(true, 0, true).Split(',').Length, row);
                b.HasShown = true; b.Shown = 1020000000; int Columns(int by) => PresentMonRows.Head(false, by, false).Split(',').Length - PresentMonRows.Head(false, 0, false).Split(',').Length;
                foreach (var (by, seen, never, untold) in new[] { (4, ",10.0000,12.0000,8.0000,18.0000", ",NA,NA,NA,NA", ",,,,"), (FrameRing.ByX, ",10.0000,12.0000,8.0000", ",NA,NA,NA", ",,,") })
                {
                    row = PresentMonRows.Shown(a, b, 1008000000, 1028000000, by); Must(row == seen && row.Count(c => c == ',') == Columns(by), $"shown, told by {by}: {row} (expected {seen})");
                    row = PresentMonRows.Shown(a, new FrameRing.Frame { NeverShown = true }, 0, 0, by); Must(row == never, $"never shown: {row}"); row = PresentMonRows.Shown(a, default, 0, 0, by); Must(row == untold, $"not told: {row}");
                }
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
