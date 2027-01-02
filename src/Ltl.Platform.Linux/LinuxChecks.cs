// Linux's own part of `ltl selftest`: what can be checked without a game.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ltl
{
    public static class LinuxChecks
    {
        static void Must(bool so, string what) { if (!so) throw new Exception(what); }
        // (a PC with this card alone)
        sealed class OneCard(Card c) : ICards
        {
            public List<Card> All() => new List<Card> { c }; public string NvidiaSmi => null; public Card Main() => c; public Card GameCard(int pid) => c; public System.Threading.Thread Record(Card c, int seconds, int everyMs, string file, Func<bool> stop) => throw new NotSupportedException();
            public string[] DriverCacheDirs(Card c) => new string[0]; public long DriverCacheBytes(Card c) => 0; public List<Dictionary<string, object>> Describe() => new List<Dictionary<string, object>>(); public IEnumerable<string> DriverSays() => new string[0]; public string Detour() => null; public ICardReader Reader(Card c) => throw new NotSupportedException(); public bool PreferFast(string exe) => false; public void ForgetFast() { }
        }
        // `ltl windowcheck <program> <arguments> <folder for the pictures>`: every job with a game's window, on a real program (tests/linux-game).
        public static int Windows(string exe, string args, string pictures)
        {
            Directory.CreateDirectory(pictures); Lab.Init(Path.Combine(pictures, "lab")); int bad = 0, open = 0; void Say(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
            // (a locked PC gives the keyboard to no window: what needs it is left open, and said so)
            bool locked = Os.Windows.Locked(); void InFront(bool ok, string what) { if (locked) { open++; Console.WriteLine("OPEN  not checked, the PC is locked: " + what); } else { Say(ok, what); if (!ok) Open(); } }
            Os.Windows.KeepAwake(); IntPtr before = Os.Windows.Front(); Console.WriteLine($"desktop drawn by card {GameSettings.DesktopCard() ?? "(not told)"}, lacking: {string.Join(", ", WaylandWindows.Desktop()?.Missing() ?? new System.Collections.Generic.List<string>())}; in front: '{Os.Windows.Caption(before)}'");
            // (programs only, no titles: what a person has open is theirs)
            void Open() { foreach (var x in WaylandWindows.Desktop()?.All() ?? new System.Collections.Generic.List<WaylandWindows.Window>()) Console.WriteLine($"      open: {x.Program}{(x.InFront ? ", in front" : "")}{(x.Fullscreen ? ", full screen" : "")}{(x.Minimized ? ", minimized" : "")}, {x.Width}x{x.Height} at {x.X},{x.Y}"); }
            WaylandWindows.Desktop()?.All(); System.Threading.Thread.Sleep(300); Open();
            var o = Path.Combine(pictures, "out.txt"); string Out() { using (var f = new StreamReader(new FileStream(o, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) return f.ReadToEnd(); }
            var env = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(x => (string)x.Key, x => (string)x.Value); FrameLayer.Add(env, cardTimer: true); WaylandWindows.Desktop();
            LinuxStart Begin(string name) => new LinuxStart(exe, args, pictures, Path.Combine(pictures, name + ".txt"), Path.Combine(pictures, name + "-err.txt"), string.Join("\0", env.Select(e => e.Key + "=" + e.Value)) + "\0", false, null);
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

        public static void Run(Action<string, Action> step, List<string> notes = null)
        {
            step("linux: programs told from libraries, scripts and Windows programs", () =>
            {
                var dir = Lab.R("selftest-programs"); Directory.CreateDirectory(dir);
                string script = Path.Combine(dir, "play.sh"), windows = Path.Combine(dir, "victory.exe"); File.WriteAllText(script, "#!/bin/sh\n"); File.WriteAllBytes(windows, new byte[] { 77, 90, 0, 0 });
                var pipe = Path.Combine(dir, "pipe"); using (var p = Process.Start("mkfifo", pipe)) p.WaitForExit(); var asked = System.Threading.Tasks.Task.Run(() => Os.Processes.IsProgram(pipe));
                Must(File.Exists(pipe) && asked.Wait(3000) && !asked.Result, "a named pipe was waited for, or taken for a program");
                bool is1 = Os.Processes.IsProgram(Environment.ProcessPath), is2 = Os.Processes.IsProgram(script), is3 = Os.Processes.IsProgram(windows); Directory.Delete(dir, true);
                Must(is1 && !is2 && !is3, $"this program {is1}, a script {is2}, a Windows program {is3}");
            });
            step("linux: what Vulkan says of each card, and what it lacks, without this PC's ids", () =>
            {
                const string one = "GPU0:\n\tapiVersion         = 1.4.318\n\tdriverID           = DRIVER_ID_MESA_RADV\n\tdriverInfo         = Mesa 25.2.8\n\tdeviceUUID         = 6d657361-3235\n"; var all = "Instance:\n\tLayer-Device Extensions: count = 0\n\nGPU0:\nVkPhysicalDeviceProperties:\nDevice Extensions: count = 2\n\tVK_EXT_mesh_shader : extension revision 1\n\tVK_KHR_ray_query : extension revision 1\n\nGPU1:\nDevice Extensions: count = 0\n";
                var o = LinuxCards.VulkanSays(one, all).ToList(); var l0 = o.First(x => x.StartsWith("GPU0 lacks")); Must(o.Contains("driverInfo = Mesa 25.2.8") && !o.Any(x => x.Contains("UUID") || x.Contains("6d657361")), string.Join(" | ", o));
                Must(!l0.Contains("mesh_shader") && !l0.Contains("ray_query") && l0.Contains("VK_AMD_anti_lag") && o.Last().StartsWith("GPU1 lacks: VK_EXT_mesh_shader"), string.Join(" | ", o));
            });
            step("linux: an AMD card's exact name, and Mesa's version without vulkaninfo", () =>
            {
                const string list = "# List of AMDGPU IDs\n1.0.0\n747E,\tC8,\tAMD Radeon RX 7800 XT\n747E,\tFF,\tAMD Radeon RX 7700 XT\r\n";
                Must(LinuxCards.AmdName(list, 0x747e, 0xc8) == "AMD Radeon RX 7800 XT" && LinuxCards.AmdName(list, 0x747e, 0xff) == "AMD Radeon RX 7700 XT", "one of two cards with the same number");
                Must(LinuxCards.AmdName(list, 0x747e, 1) == null && LinuxCards.AmdName(null, 0x747e, 0xc8) == null, "a name for a card that is not in the list");
                Must(LinuxCards.MesaIn("driverInfo = Mesa 25.2.8") == "25.2.8" && LinuxCards.MesaIn("\0\u0001Mesa 25.2.8-0ubuntu0.24.04.5%s\0") == "25.2.8" && LinuxCards.MesaIn("Mesa %s") == null && LinuxCards.MesaIn(null) == null, "Mesa's version");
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
                Must(LinuxCrashSigns.Hurt(new[] { "2026-12-21T07:12:09-0500 pc kernel: NVRM: intermapRegisterDmaMapping: Failed to insert new mapping node for range 0x1000-0x2000" }) != null && LinuxCrashSigns.Hurt(new[] { "2026-12-21T07:12:09-0500 pc kernel: NVRM: loading NVIDIA UNIX Open Kernel Module" }) == null, "the driver's line about a lost mapping is not told from others");
                Reads("otherprogram[77]: segfault at 10 ip 00007f12 sp 00007ffd error 4 in libc.so.6[5a00,7f1200000000+1c0000]", null, null);
                Reads("NVRM: Xid (PCI:0000:0a:00): 109, pid=4121, name=nativ64-gta, Ch 00000018, errorString CTX SWITCH TIMEOUT", "display driver (NVIDIA Xid 109", "Xid 109");
                Reads("traps: othergame.exe[88] general protection fault ip:7f12 sp:7ffd error:0 in othergame.exe[1000,140000000+9000]", null, null);
                Reads("xe 0000:03:00.0: [drm] GT0: Engine reset: engine_class=rcs", "display driver (kernel", "raphics");
                Reads("Out of memory: Killed process 4121 (nativ64-gta) total-vm:41000000kB, anon-rss:29000000kB", "out of resources (kernel", "Linux ran out of memory");
            });
            step("linux: the frame timer's numbers under PresentMon's names", () =>
            {
                var a = new FrameRing.Frame { Start = 1000000000, End = 1002000000 }; var b = new FrameRing.Frame { Start = 1010000000, End = 1011000000, Waited = 3000000, CardFirst = 1004000000, CardLast = 1012000000, CardBusy = 7000000, HasCard = true, SameClock = true };
                string row = PresentMonRows.Row("game", 7, a, b, 1000000000, false, false), want = "game,7,10.0000,2.0000,10.0000,1.0000,8.0000,1.0000,3.0000,2.0000,8.0000,7.0000,1.0000,Vulkan,,"; Must(row == want, $"{row} (expected {want})");
                b.HasCard = false; b.Handed = 1; b.Way = 2; row = PresentMonRows.Row("game", 7, a, b, 0, true, true); Must(row.EndsWith(",3.0000,NA,NA,NA,NA,Vulkan,0,1,X11: Flip") && row.StartsWith("game,7,1010000000,1002000000,") && row.Split(',').Length == PresentMonRows.Head(true, 0, true, false).Split(',').Length, row);
                b.HasShown = true; b.Shown = 1020000000; int Columns(int by) => PresentMonRows.Head(false, by, false, false).Split(',').Length - PresentMonRows.Head(false, 0, false, false).Split(',').Length;
                foreach (var (by, seen, never, untold) in new[] { (4, ",10.0000,12.0000,8.0000,18.0000", ",NA,NA,NA,NA", ",,,,"), (FrameRing.ByX, ",10.0000,12.0000,8.0000", ",NA,NA,NA", ",,,") })
                {
                    row = PresentMonRows.Shown(a, b, 1008000000, 1028000000, by, false); Must(row == seen && row.Count(c => c == ',') == Columns(by), $"shown, told by {by}: {row} (expected {seen})");
                    row = PresentMonRows.Shown(a, new FrameRing.Frame { NeverShown = true }, 0, 0, by, false); Must(row == never, $"never shown: {row}"); row = PresentMonRows.Shown(a, default, 0, 0, by, false); Must(row == untold, $"not told: {row}");
                }
                // (a game that tells which pictures are its own: one of its frames, then a generated one)
                b.GameTells = b.NewFrame = true; b.Begun = 1003000000; b.Input = 1005000000; row = PresentMonRows.Told(b, 995000000) + PresentMonRows.Shown(a, b, 1008000000, 1028000000, 4, true); Must(row == ",Application,8.0000,15.0000,10.0000,12.0000,8.0000,18.0000", "told by the game: " + row);
                row = PresentMonRows.Told(new FrameRing.Frame { GameTells = true }, 995000000); Must(row == ",frame generator,NA", "a generated frame: " + row);
                Must(PresentMonRows.Head(false, 4, false, true).EndsWith(",FrameType,MsBetweenSimulationStart,MsPCLatency,MsUntilDisplayed,MsBetweenDisplayChange,DisplayedTime,DisplayLatency"), "the names of what the game tells");
                // (a person's input: the earliest since the frame before was begun, each used once; the server's 32-bit clock, also past its turn)
                var came = new System.Collections.Generic.List<(long, bool)> { (100, false), (200, true), (300, true), (900, false) }; Must(InputTimes.Take(came, 500) == (100, 200) && came.Count == 1 && InputTimes.Take(came, 500) == (0, 0) && InputTimes.Take(came, 900) == (900, 0), "input given to the wrong frame");
                Must(InputTimes.AtOf(5000, 5010500000) == 5000000000 && InputTimes.AtOf(uint.MaxValue, (4294967296L + 9) * 1000000) == 4294967295L * 1000000 && InputTimes.AtOf(5000, 9000000000) == null && InputTimes.AtOf(5001, 5000000000) == 5000000000, "an input's time read wrong");
                (long, long) kept = default; var gone = new FrameRing.Frame { NeverShown = true, Person = 7, Click = 8 }; PresentMonRows.Carry(ref gone, ref kept); var next = new FrameRing.Frame { HasShown = true, Click = 9 }; PresentMonRows.Carry(ref next, ref kept);
                Must(next.Person == 7 && next.Click == 9 && kept == default, "input of a frame never shown lost");
                b.Person = 1006000000; b.Click = 0; Must(PresentMonRows.Person(b) == ",14.0000,NA" && PresentMonRows.Person(new FrameRing.Frame { Person = 5 }) == ",NA,NA" && PresentMonRows.PersonHead(4).Split(',').Length == 3 && PresentMonRows.PersonHead(0) == "", "a person's input until the screen");
                Must(File.Exists(FrameLayer.Unpacked()), "the timer was not unpacked");
            });
            step("linux: the camera flight is loaded from a folder with a space in its name", () =>
            {
                string dir = Lab.R("selftest space"), library = Path.Combine(dir, Path.GetFileName(FrameLayer.UnpackedFlight())), said = Path.Combine(dir, "maps"); Directory.CreateDirectory(dir);
                try
                {
                    File.Copy(FrameLayer.UnpackedFlight(), library, true); var env = EnvBlock.With(new System.Collections.Generic.Dictionary<string, string> { ["LD_PRELOAD"] = library, ["LD_LIBRARY_PATH"] = "/nowhere" });
                    Must(FrameLayer.LoadableWithSpaces(env).Contains($"LD_LIBRARY_PATH={dir}:/nowhere\0"), "the folders given before are lost"); Must(FrameLayer.LoadableWithSpaces("LD_PRELOAD=/a/b.so:/c.so\0\0") == "LD_PRELOAD=/a/b.so:/c.so\0\0", "paths without a space changed");
                    // (what a program says reaches its file a moment after it ended)
                    using (var p = Os.Processes.StartTracked("/bin/cat", "/proc/self/maps", dir, said, Path.Combine(dir, "err"), env)) for (int i = 0; i < 200 && !File.ReadAllText(said).Contains(library); i++) System.Threading.Thread.Sleep(50);
                    Must(File.ReadAllText(said).Contains(library), "the library was not loaded: " + File.ReadAllText(Path.Combine(dir, "err")));
                }
                finally { Directory.Delete(dir, true); }
            });
            step("linux: a program that isn't allowed to run says so by name", () =>
            {
                string file = Lab.R("selftest-not-allowed"), o = Lab.R("selftest-left.txt"), why = "it started"; File.WriteAllText(file, "#!/bin/sh\nexit 0\n");
                try
                {
                    try { Os.Processes.StartTracked(file, "", "/", o, o + "2"); } catch (Exception e) { why = e.Message; } Must(why.Contains("selftest-not-allowed isn't allowed to run") && why.Contains("chmod +x"), "for a test: " + why);
                    why = "it started"; try { Os.Processes.StartPlay(new ProcessStartInfo(file) { UseShellExecute = false }); } catch (Exception e) { why = e.Message; } Must(why.Contains("isn't allowed to run"), "for Play: " + why);
                }
                finally { foreach (var f in new[] { file, o, o + "2" }) File.Delete(f); }
            });
            step("linux: the key that stops a test is taken while it is asked for, and given back", () =>
            {
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) return;   // (no desktop here, like GitHub's checks)
                int pressed = 0; using var over = new LinuxOverGame(IntPtr.Zero, Environment.ProcessId, () => pressed++, toHold: true);
                void Until(bool works, string what) { for (int i = 0; i < 100 && over.KeyWorks != works; i++) System.Threading.Thread.Sleep(20); Must(over.KeyWorks == works, what); }
                over.Key(true, 0, 0x1B); Until(true, "Esc was not taken"); Must(!over.KeyDown, "Esc is held by nobody");
                over.Key(false, 0, 0); Until(false, "the key was kept");
            });
            step("linux: when the PC and a program were started, sleep counted", () =>
            {
                var btime = DateTimeOffset.FromUnixTimeSeconds(long.Parse(File.ReadLines("/proc/stat").First(l => l.StartsWith("btime ")).Substring(6))).LocalDateTime;
                Must(Math.Abs((U.PcStarted() - btime).TotalSeconds) < 5, $"the PC's start: {U.PcStarted()} (the kernel says {btime})");
                using var me = System.Diagnostics.Process.GetCurrentProcess(); var s = LinuxProcesses.Started(me.Id); Must(s <= DateTime.Now && (DateTime.Now - s).TotalMinutes < 30 && Math.Abs((s - me.StartTime).TotalSeconds) < 5, $"this program's start: {s} (.NET says {me.StartTime})");
            });
            step("linux: a chart's signs all have a typeface", () =>
            {
                foreach (var heavy in new[] { false, true }) foreach (var (text, face) in SkiaCanvas.Pieces("1% low ± 3 → 5 ≈ ▲ ▼ · – °", heavy)) Must(text.EnumerateRunes().All(r => face.ContainsGlyph(r.Value)), $"\"{text}\" has no picture in {face.FamilyName}");
                Must(SkiaCanvas.Pieces("Median fps", false).Single().Face.FamilyName.StartsWith("LTL Sans"), "charts do not use the Lab's own letters");
            });
            step("linux: a card whose driver did not answer once is not put last", () =>
            {
                Card amd = new Card { Name = "old", Vendor = "amd", Driver = "amdgpu", VramMb = 2048 }, silent = new Card { Name = "new", Vendor = "nvidia", Driver = "nvidia" }, told = new Card { Name = "new", Vendor = "nvidia", Driver = "620.73.04", VramMb = 16303 }, free = new Card { Name = "free driver", Vendor = "nvidia", Driver = "nouveau" };
                List<Card> of(params Card[] c) => LinuxCards.InOrder(c.ToList());
                Must(of(amd, silent)[0] == silent && LinuxCards.Unanswered(of(amd, silent)) && of(amd, told)[0] == told && !LinuxCards.Unanswered(of(amd, told)) && of(amd, free)[0] == amd && !LinuxCards.Unanswered(of(amd, free)), "the order of the cards");
            });
            step("linux: folders are named with / in texts", () => Must(Words.Folder("queue-held\\set-aside") == "queue-held/set-aside", Words.Folder("queue-held\\set-aside")));
            step("linux: GameMode's answers", () =>
            {
                foreach (var (said, want) in new[] { (null, "not installed"), ("gamemode is inactive", "installed, not in use now"), ("gamemode is active", "in use now"), ("GameMode ERROR: Could not connect to bus", "installed, not told whether it is in use") })
                    Must(LinuxPcFacts.GameMode(said) == want, $"\"{said}\": {LinuxPcFacts.GameMode(said)}");
            });
            step("linux: what a program lacks, told from the loader's list", () =>
            {
                void Says(string ldd, string part) { var got = LinuxProcesses.Lacks(ldd, "2.35"); Must(part == null ? got == null : got != null && got.Contains(part), $"{got ?? "nothing"} (expected {part ?? "nothing"})"); }
                Says("\tlibc.so.6 => /lib/libc.so.6 (0x7f)\n", null); Says("\tlibSDL3.so.0 => not found\n\tlibc.so.6 => /lib/libc.so.6 (0x7f)\n", "libSDL3.so.0"); Says("./game: /lib/libc.so.6: version `GLIBC_2.38' not found (required by ./game)\n./game: /lib/libc.so.6: version `GLIBC_2.9' not found (required by ./game)\n", "C library 2.38, and this one is 2.35");
                Must(Os.Processes.Lacks(Environment.ProcessPath) == null, "this program is said to lack something: " + Os.Processes.Lacks(Environment.ProcessPath));
            });
            step("linux: memory pressure read (how long programs waited for memory)", () =>
            {
                var st = Os.Pc.MemoryStall(); Must(st != null && st >= 0 && st <= 100, $"memory pressure not read: {st}");
            });
            step("linux: any card maker's usage lines read, with their units", () =>
            {
                // (amdgpu as this PC's AMD card wrote them, 21 Dec 2026; i915 as the kernel's documentation shows them)
                var amd = LinuxCards.DrmOf("drm-driver:\tamdgpu\ndrm-client-id:\t26\ndrm-pdev:\t0000:04:00.0\ndrm-total-vram:\t413952 KiB\ndrm-resident-vram:\t136616 KiB\ndrm-memory-vram:\t136616 KiB\ndrm-memory-gtt: \t303036 KiB\ndrm-engine-gfx:\t2989499456900 ns\n");
                var intel = LinuxCards.DrmOf("drm-driver: i915\ndrm-client-id: 7\ndrm-pdev: 0000:00:02.0\ndrm-total-system0: 3104 KiB\ndrm-resident-local0: 2 MiB\ndrm-engine-render: 9288864723 ns\ndrm-engine-capacity-render: 1\n");
                if (amd == null || amd.Item1 != "26" || amd.Item2 != 2989499456900 || Math.Abs((amd.Item3 ?? 0) - 136616 / 1024.0) > 0.01 || Math.Abs((amd.Item4 ?? 0) - 303036 / 1024.0) > 0.01) throw new Exception($"amdgpu read wrong: {amd}");
                if (intel == null || intel.Item2 != 9288864723 || intel.Item3 != 2 || Math.Abs((intel.Item4 ?? 0) - 3104 / 1024.0) > 0.01) throw new Exception($"i915 read wrong: {intel}");
                // (xe, as the kernel's documentation shows it: the engine's work in cycles, out of the cycles that went by)
                var xe = LinuxCards.DrmOf("drm-driver: xe\ndrm-client-id: 10\ndrm-pdev: 0000:03:00.0\ndrm-total-vram0: 23992 KiB\ndrm-resident-vram0: 23992 KiB\ndrm-cycles-rcs: 28257900\ndrm-total-cycles-rcs: 7655183225\ndrm-resident-gtt: 192 KiB\n");
                if (xe == null || xe.Item5 != 28257900 || xe.Item6 != 7655183225 || Math.Abs((xe.Item3 ?? 0) - 23992 / 1024.0) > 0.01 || Math.Abs((xe.Item4 ?? 0) - 192 / 1024.0) > 0.01) throw new Exception($"xe read wrong: {xe}");
                var u0 = new LinuxCards.Use { Cycles = 1000, Total = 100000 }; var u1 = new LinuxCards.Use { Cycles = 31000, Total = 200000 };
                if (Math.Abs(LinuxCards.Busy(u0, u1, 1) - 30) > 0.01) throw new Exception("xe's share of cycles worked wrong.");
                if (Math.Abs(LinuxCards.Busy(new LinuxCards.Use { Ns = 0 }, new LinuxCards.Use { Ns = 5e8 }, 1) - 50) > 0.01) throw new Exception("busy from nanoseconds wrong.");
                if (LinuxCards.DrmOf("pos: 0\nflags: 02\n") != null) throw new Exception("a file that is not a card's was read as one.");
                var t0 = new DateTime(2026, 12, 21, 12, 0, 0); LinuxCards.Watts("check", 100, t0);
                if (LinuxCards.Watts("check", 145, t0.AddSeconds(0.5)) is not double w || Math.Abs(w - 90) > 0.01) throw new Exception("watts from Intel's energy counter wrong.");
            });
            step("linux: no path of this PC in a report", () =>
            {
                foreach (var (from, to) in new[] { ("opened /mnt/Games/My games/GTA 6/Leonida Test Lab/Data/a.log at 3 s", "opened <path>/a.log at 3 s"), ("in /home/max/ltl/x.sav", "in <path>"), ("file ~/Documents/secret plan.txt and /mnt/Games/Max's own (old) notes.txt.", "file <path> and <path>."), ("read /mnt/Games/a.log then foo.txt", "read <path>/a.log then foo.txt"), ("in /home/max/ltl. See foo.txt", "in <path> See foo.txt"), ("ip fe80::1ff:fe23:4567:890a, 2a02:8109::1 at 05:08:26, std::vector", "ip <ip>, <ip> at 05:08:26, std::vector"), ("/run/media/max/disk 2/game/victory (x)", "<path> (x)"), ("libfoo in /usr/lib/x86_64-linux-gnu/libvulkan_radeon.so", "libfoo in <path>/libvulkan_radeon.so"), ("https://github.com/a/b and 3/4 and MB/s", "https://github.com/a/b and 3/4 and MB/s") })
                    Must(BugReport.Scrub(from, "max", "pc-of-x") == to, $"'{from}' became '{BugReport.Scrub(from, "max", "pc-of-x")}' (expected '{to}')");
                var bundle = DiagnosticBundle.Redact("read /run/media/max/Games disk/a.log\nratio 3/4, 60 frames/s"); Must(!bundle.Contains("max") && !bundle.Contains("Games") && bundle.Contains("3/4, 60 frames/s"), "a diagnostic bundle: " + bundle);
            });
            step("linux: a card crash told by the card timer, and its cause", () =>
            {
                string label = "selftest-card-crash", file = Lab.R(label + "-gpu-crash.txt"), record = Lab.R(label + "-crash.txt");
                try
                {
                    File.WriteAllText(file, "The graphics card crashed at 11.2 s: the driver told the game that its card is lost, while waiting for a frame (a card).\n\nA list the card had not finished: 2 of its 6 steps done. The step it was on: compute.\nSteps before it: draws 64x64, depth only.\n\nThe card failed in a program here: 0xDEFFD943D0 (exact to 16 bytes).\nThe card wrote memory it should not have: 0x7FF000000000 (exact to 4096 bytes).\n");
                    Crash.Collect(record, label, Environment.ProcessPath, null, DateTime.Now.AddMinutes(-1), new string[0], null, 0, 3); var cause = File.ReadAllLines(record)[1]; Must(cause.Contains("dropped the game") && cause.Contains("The card was on: compute"), cause);
                }
                finally { File.Delete(file); File.Delete(record); }
            });
            step("linux: the right file of a release, and every kind of packed build opened", () =>
            {
                if (!OperatingSystem.IsLinux()) return;   // (said for the compiler: the rights of files are asked below)
                void Picks(string want, params string[] names) { string got; try { got = BuildFile.Pick(names, "nvidia"); } catch (Exception e) { got = "refused: " + e.Message; } Must(want == "refused" ? got != null && got.StartsWith("refused") : got == want, $"{string.Join(" ", names)}: {got ?? "nothing"} (expected {want ?? "nothing"})"); }
                Picks("game-1.2-linux-x64.tar.gz", "game-1.2-win-x64.zip", "game-1.2-linux-x64.tar.gz", "game-1.2-linux-arm64.tar.gz", "game-1.2-macos.tar.gz"); Picks("Game-x86_64.AppImage", "Game-Setup.exe", "Game-x86_64.AppImage", "source.tar.gz");
                Picks("game-linux-nvidia.tar.zst", "game-linux-amd.tar.zst", "game-linux-nvidia.tar.zst"); Picks("game-1.2.zip", "game-1.2.zip", "game-1.2-symbols.zip"); Picks("refused", "game-win64.zip"); Picks("refused", "victory.exe"); Picks("refused", "game-linux.7z"); Picks(null, "notes.txt"); Picks("game-linux-x86_64.AppImage", "game-linux-x86_64.tar.zst", "game-linux-x86_64.AppImage");
                var dir = Path.Combine(Path.GetTempPath(), "ltl-build-file-" + Guid.NewGuid().ToString("N")); var from = Path.Combine(dir, "from", "game"); Directory.CreateDirectory(from);
                try
                {
                    File.Copy("/bin/true", Path.Combine(from, "victory"));   // (a small program: this one is 47 MB, and packing it five times took 24 s)
                    File.SetUnixFileMode(Path.Combine(from, "victory"), UnixFileMode.UserRead | UnixFileMode.UserWrite); File.WriteAllText(Path.Combine(from, "read me.txt"), "x");   // (a program that nobody may start: what a .zip made on Windows gives)
                    System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(dir, "from"), Path.Combine(dir, "a.zip"));
                    foreach (var (end, flag) in new[] { (".tar", ""), (".tar.gz", "--gzip"), (".tar.xz", "--xz"), (".tar.zst", "--zstd") }) using (var p = Process.Start(new ProcessStartInfo("tar", $"--create {flag} --file \"{dir}/a{end}\" --directory \"{dir}/from\" game") { UseShellExecute = false, RedirectStandardError = true })) { p.WaitForExit(); if (p.ExitCode != 0) File.Delete(dir + "/a" + end); }   // (a PC without that packer cannot make one here either)
                    foreach (var f in Directory.GetFiles(dir, "a.*"))
                    {
                        var to = Path.Combine(dir, "to-" + Path.GetFileName(f)); BuildFile.Unpack(f, BuildFile.Of(f), to); var exe = Path.Combine(to, "game", "victory");
                        Must(File.Exists(exe) && (File.GetUnixFileMode(exe) & UnixFileMode.UserExecute) != 0 && (File.GetUnixFileMode(Path.Combine(to, "game", "read me.txt")) & UnixFileMode.UserExecute) == 0, Path.GetFileName(f) + ": its program cannot be started");
                    }
                    // (an AppImage unpacks itself: here one that is a script behind an AppImage's first bytes cannot be made, so only what it is told by)
                    var image = Path.Combine(dir, "image"); var first = File.ReadAllBytes("/proc/self/exe").Take(300).ToArray(); first[8] = (byte)'A'; first[9] = (byte)'I'; first[10] = 2; File.WriteAllBytes(image, first);
                    Must(BuildFile.Of(image) == BuildFile.Kind.AppImage && BuildFile.Packed("Game-x86_64.AppImage"), "an AppImage is not known by its first bytes");
                    Must(BuildFile.Of(Path.Combine(from, "victory")) == BuildFile.Kind.Program && BuildFile.Of(Path.Combine(from, "read me.txt")) == BuildFile.Kind.Other, "a program and a text are not told apart");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("linux: the menu entry and pictures go when the Lab closes, another Lab's stay", () =>
            {
                var at = Path.Combine(Path.GetTempPath(), "ltl-menu-" + Guid.NewGuid().ToString("N")); var was = Environment.GetEnvironmentVariable("XDG_DATA_HOME"); Environment.SetEnvironmentVariable("XDG_DATA_HOME", at);
                try
                {
                    var entry = Path.Combine(at, "applications", "leonida-test-lab.desktop"); var icon = Path.Combine(at, "icons/hicolor/48x48/apps/leonida-test-lab.png"); Directory.CreateDirectory(Path.GetDirectoryName(icon)); File.WriteAllText(icon, "");
                    LinuxDesktop.InMenu("/lab/leonida-test-lab", false); LinuxDesktop.OutOfMenu("/other/leonida-test-lab"); Must(File.Exists(entry) && File.Exists(icon), "another Lab's entry was removed");
                    LinuxDesktop.OutOfMenu("/lab/leonida-test-lab"); Must(!File.Exists(entry) && !File.Exists(icon), "the entry or its picture is still there");
                    // (a second Lab opened and closed while the first is there; one whose folder is gone gives its place up)
                    var first = Path.Combine(at, "first-lab"); File.WriteAllText(first, ""); LinuxDesktop.InMenu(first, false); LinuxDesktop.InMenu("/second/leonida-test-lab", false); LinuxDesktop.OutOfMenu("/second/leonida-test-lab");
                    Must(File.Exists(entry) && File.ReadAllText(entry).Contains("TryExec=" + first), "a second Lab took the first one's entry");
                    File.Delete(first); LinuxDesktop.InMenu("/second/leonida-test-lab", false); Must(File.ReadAllText(entry).Contains("TryExec=/second/"), "a Lab that is gone keeps the entry");
                }
                finally { Environment.SetEnvironmentVariable("XDG_DATA_HOME", was); if (Directory.Exists(at)) Directory.Delete(at, true); }
            });
            step("linux: a build pack for Linux builds, and the settings its launcher names", () =>
            {
                var text = "name=mygame\nshown=My game\nsystem=linux\nexe=mygame-run\nenv=MYGAME_\nrun=--data \"{game}\"\nsettings=AppRun --print-env\nprepare=--prepare\nsave=MYGAME_SAVES\nuncapped=MYGAME_CAP=off\nuncapped=OTHER_CAP=off\n";
                var e = Packs.Parse(text); Must(e != null && e.Exe == "mygame-run" && e.Prepare == "--prepare" && e.Save == "MYGAME_SAVES" && string.Join(" ", e.NoCap) == "MYGAME_CAP=off", "the pack was not read");
                Must(Packs.Parse(text.Replace("system=linux", "system=windows")) == null && Packs.Parse(text.Replace("system=linux\n", "")) == null && Packs.Parse(text.Replace("=mygame-run", "=../mygame")) == null, "a pack for another system, or one that names a file elsewhere, was taken");
                e = Packs.Parse(text + "test=MYGAME_PAD=off\ntest=MYGAME_WINDOW={MYGAME_SIZE}\n"); string InTest(string size) => string.Join(" ", e.TestSettings(n => n == "MYGAME_SIZE" ? size : null).Select(x => x.Name + "=" + x.Value));
                Must(InTest("1920x1080") == "MYGAME_PAD=off MYGAME_WINDOW=1920x1080" && InTest(null) == "MYGAME_PAD=off", "the settings for a test: " + InTest("1920x1080"));
                Must(Packs.Parse(text + "shape_size=MYGAME_SIZE\n").ShapeSize == "MYGAME_SIZE" && Packs.Parse(text + "shape_size=my size\n").ShapeSize == null && e.ShapeSize == null, "the size setting that draws any picture shape");
                var x = Packs.Parse(text + "test=MYGAME_PAD=off\ntest=MYGAME_WINDOW={MYGAME_SIZE}\nshape_size=MYGAME_SIZE\nexact_screen=MYGAME_FULL=1 MYGAME_ON={screen}\n");
                string onScreen(string size) => string.Join(" ", x.TestSettings(n => n == "MYGAME_SIZE" ? size : null, s => s == "2560x1440" ? "DP-4" : null).Select(z => z.Name + "=" + z.Value));
                Must(onScreen("2560x1440") == "MYGAME_FULL=1 MYGAME_ON=DP-4 MYGAME_PAD=off" && onScreen("1920x1080") == "MYGAME_PAD=off MYGAME_WINDOW=1920x1080", "a picture as large as a screen has to fill it: " + onScreen("2560x1440"));
                var pl = Packs.Parse(text + "play=MYGAME_FULL=1\nplay=MYGAME_ON={main_screen}\nplay=PATH=/x\n"); string inPlay(string main) => string.Join(" ", pl.PlaySettings(() => main).Select(z => z.Name + "=" + z.Value));
                Must(inPlay("DP-4") == "MYGAME_FULL=1 MYGAME_ON=DP-4" && inPlay(null) == "MYGAME_FULL=1", "the settings for Play: " + inPlay("DP-4"));
                Must(Engine.ScreenNamed("DP-2 27\"") == "DP-2" && Engine.ScreenNamed("HDMI-A-1") == "HDMI-A-1" && Engine.ScreenNamed(" ") == null, "a screen the person set for the game");
                var two = new List<XScreen> { new XScreen { Name = "A", Width = 1920, Height = 1080 }, new XScreen { Name = "B", X = 1920, Width = 1600, Height = 1200 } };
                Must(LinuxWindows.ScreenAt(two, 100, 100) == "A" && LinuxWindows.ScreenAt(two, 2100, 109) == "B" && LinuxWindows.ScreenAt(two, 1900, 50) == "B" && LinuxWindows.ScreenAt(two, 100, 1100) == null && LinuxWindows.ScreenAt(two, 4680, 109) == null, "the screen the Lab was last on; none when it is gone");
                var entry = new[] { "[Desktop Entry]", "TryExec=/home/me/Lab/leonida-test-lab" };
                Must(LinuxDesktop.Taken(entry, "/tmp/copy/leonida-test-lab", f => true) && !LinuxDesktop.Taken(entry, "/tmp/copy/leonida-test-lab", f => false) && !LinuxDesktop.Taken(null, "/tmp/copy/leonida-test-lab", f => true) && !LinuxDesktop.Taken(entry, "/home/me/Lab/leonida-test-lab", f => true), "a copy may not take the menu place of a Lab that is still there");
                Must(LinuxDesktop.SdlName("DP-2", 600, 340) == "DP-2 27\"" && LinuxDesktop.SdlName("DVI-I-1", 410, 310) == "DVI-I-1 20\"", "a screen's name as SDL gives it to games");
                var said = e.SettingsIn("# a word\n-u MYGAME_OLD\nMYGAME_SIZE=1920x1080\nMYGAME_MENU=<run dir>/menu.txt\nPATH=/x\nMYGAME_EMPTY=\n"); Must(string.Join(" ", said) == "MYGAME_SIZE=1920x1080 MYGAME_EMPTY=", string.Join(" ", said));
            });
            step("linux: a folder the wastebasket does not take is left whole, with its reason", () =>
            {
                if (!Directory.Exists("/dev/shm") || Sys.Ask("gio", "version") == null) return;   // (a disk in memory: no desktop has a wastebasket on it)
                var dir = BinDeleteChecks.Folder("/dev/shm");
                try
                {
                    var why = Os.Desktop.ToBin(dir); Must(why != null && why.Contains("does not take it") && !why.Contains("file://") && BinDeleteChecks.Whole(dir), "said: " + why);
                    Must(BinDelete.Run(dir, () => Os.Desktop.BinRefuses(dir, 8), () => Os.Desktop.ToBin(dir), no => no == null, BinDelete.ForGood) == Deleted.No && BinDeleteChecks.Whole(dir), "deleted after a No");
                }
                finally { BinDeleteChecks.Clear(dir); }
            });
            step("linux: where a person keeps everything, from xdg-user-dirs: other names, another disk, or no such file", () =>
            {
                string at(string dir, IEnumerable<string> lines, params string[] mounts) => LinuxDesktop.PersonFolders("/home/me", lines, mounts).FirstOrDefault(f => f.Dir == dir).Name;
                var german = new[] { "# a word", "XDG_DESKTOP_DIR=\"$HOME/Schreibtisch\"", "XDG_DOWNLOAD_DIR=\"/data/Heruntergeladen\"", "XDG_DOCUMENTS_DIR=\"$HOME/Dokumente\"" };
                Must(at("/data/Heruntergeladen", german) == "your Downloads folder" && at("/home/me/Schreibtisch", german) == "your desktop" && at("/home/me/Dokumente", german) == "your Documents folder" && at("/home/me", german) == "your home folder", "the folders of xdg-user-dirs");
                Must(at("/home/me/Downloads", german) == null, "a folder that is only called Downloads"); Must(at("/home/me/Downloads", new string[0]) == "your Downloads folder", "no user-dirs.dirs");
                Must(at("/run/media/me/USB", german, "/", "/run/media/me/USB", "/home") != null && at("/games", german, "/games") == null, "the top of a plugged-in drive");
            });
            step("linux: the overlay's key as a COSMIC shortcut, the person's own shortcuts kept", () =>
            {
                Must(CosmicShortcut.KeyName(0xC0) == "grave" && CosmicShortcut.KeyName(0x77) == "F8" && CosmicShortcut.KeyName('O') == "o", "key names: " + CosmicShortcut.KeyName(0xC0) + " " + CosmicShortcut.KeyName(0x77) + " " + CosmicShortcut.KeyName('O'));
                Must(string.Join("+", CosmicShortcut.Mods(2 | 4)) == "Ctrl+Shift", "modifiers");
                var theirs = "{\n    (\n        modifiers: [\n            Super,\n        ],\n        key: \"e\",\n    ): System(HomeFolder),\n}\n";
                var with = CosmicShortcut.With(theirs, new string[0], "grave", "/run/user/1000/leonida-test-lab-overlay-key", out var why);
                Must(with != null && with.Contains("System(HomeFolder)") && with.Contains("key: \"grave\"") && with.TrimEnd().EndsWith("}"), "not put in: " + why);
                Must(CosmicShortcut.Without(with) == theirs, "taking it out did not leave the person's file as it was:\n" + CosmicShortcut.Without(with));
                Must(CosmicShortcut.With(with, new string[0], "grave", "/x/leonida-test-lab-overlay-key", out _).Split("leonida-test-lab").Length == 2, "put in twice");
                Must(CosmicShortcut.With(theirs, new[] { "Super" }, "e", "/x/leonida-test-lab-overlay-key", out why) == null && why.Contains("Super+e"), "a key the person uses was taken");
                Must(CosmicShortcut.With("", new[] { "Ctrl" }, "F8", "/x/leonida-test-lab-overlay-key", out _) is { } empty && empty.Contains("Ctrl,") && CosmicShortcut.Without(empty) == "{\n}\n", "a missing file");
            });
            step("linux: a program started through a C library's loader is known by its own name", () =>
            {
                void Is(string given, string right) { var got = string.Join(" ", LinuxProcesses.WithoutLoader(given.Split(' '))); Must(got == right, $"{given}: {got}"); }
                Is("/b/lib/ld-linux-x86-64.so.2 --library-path /b/lib:/x --argv0 /b/mygame-run /b/mygame-run.bin --data /g", "/b/mygame-run --data /g"); Is("/lib/ld-musl-x86_64.so.1 /b/mygame -x", "/b/mygame -x");
                Is("/b/mygame --library-path /x", "/b/mygame --library-path /x"); Is("/lib64/ld-linux-x86-64.so.2 --version", "/lib64/ld-linux-x86-64.so.2 --version");
            });
            step("linux: a card's files among a game's thousands, the same as when all are read, and a later one found", () =>
            {
                var dir = Lab.R("selftest-files"); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(Path.Combine(dir, "fd")); Directory.CreateDirectory(Path.Combine(dir, "fdinfo")); var card = new Card { Vendor = "amd", Bus = 4 };
                void Set(int n, string to, string lines) { Close(n); File.CreateSymbolicLink(Path.Combine(dir, "fd", n.ToString()), to); File.WriteAllText(Path.Combine(dir, "fdinfo", n.ToString()), "pos:\t0\nflags:\t02\n" + lines); }
                void Close(int n) { File.Delete(Path.Combine(dir, "fd", n.ToString())); File.Delete(Path.Combine(dir, "fdinfo", n.ToString())); }
                void Of(int n, int client, int mb, string to = "/dev/dri/renderD128", string bus = "04") => Set(n, to, $"drm-client-id:\t{client}\ndrm-pdev:\t0000:{bus}:00.0\ndrm-memory-vram:\t{mb} MiB\ndrm-memory-gtt:\t1 MiB\ndrm-engine-gfx:\t{client * 1000} ns\n");
                // (how it was read before: the lines of every open file)
                List<string> Every() => Directory.GetFiles(Path.Combine(dir, "fdinfo")).Select(Sys.Text).Where(t => t != null).ToList(); var files = new CardFiles(dir); long ms = 0; double before = 0, after = 0;
                void Same(string when, double mb) { ms += 1000; var t = Stopwatch.StartNew(); var a = LinuxCards.Drm(Every(), card); before = t.Elapsed.TotalMilliseconds; t.Restart(); var b = LinuxCards.Drm(files.Now(ms), card); after = t.Elapsed.TotalMilliseconds; Must(a.Mb == b.Mb && a.Ns == b.Ns && a.Shared == b.Shared && (b.Mb ?? 0) == mb, $"{when}: {b.Mb} MB, {b.Ns} ns, all files say {a.Mb} MB, {a.Ns} ns, right is {mb} MB"); }
                try
                {
                    for (int n = 0; n < 2000; n++) Set(n, "/games/build/pack" + n + ".rpf", ""); Same("no card file", 0);
                    Of(2000, 7, 100); Same("one opened later", 100); Of(2001, 7, 100); Of(2002, 8, 30, "/dev/dri/card1"); Of(2003, 9, 500, bus: "05"); Same("one opened twice, a second one, another card's", 130);
                    Of(2000, 7, 120); Of(2001, 7, 120); Same("more memory", 150); notes?.Add($"a game's card use among 2000 open files: {before:0.0} ms with all files read, {after:0.0} ms now");
                    Close(2002); Same("one closed", 120); Of(2002, 8, 40, "/newroot/dev/dri/renderD129"); Same("opened again under its number, from another folder", 160); Set(2002, "/games/a.rpf", ""); Same("its number given to another file", 120);
                    // (a number that was another file's all along: found when all are looked at again)
                    Of(5, 10, 60); ms += 5000; Same("a number that was an archive's", 180);
                }
                finally { Directory.Delete(dir, true); }
                // (a card no PC has: on a real desktop the Lab's own window may well hold memory of a real one)
                var own = LinuxCards.Drm(Environment.ProcessId, new Card { Vendor = "amd", Bus = 255 }); Must(own.Mb == null, "the Lab itself is told to hold memory of a card that isn't there");
            });
            step("linux: where a game draws, asked of its own programs only, and seen when it hands over to another", () =>
            {
                string dir = Lab.R("selftest-surface"), script = Path.Combine(dir, "play.sh"), pids = Path.Combine(dir, "pids"); Directory.CreateDirectory(dir); File.WriteAllText(script, $"#!/bin/sh\nsleep 30 &\na=$!\nsleep 30 &\necho $a $! > \"{pids}.new\"; mv \"{pids}.new\" \"{pids}\"\nwait\n");
                void Block(int pid, int kind, int width) { var b = new byte[FrameRing.Size]; System.Text.Encoding.ASCII.GetBytes("LTLFRAM1").CopyTo(b, 0); BitConverter.GetBytes(1).CopyTo(b, 8); BitConverter.GetBytes(1L).CopyTo(b, 16); BitConverter.GetBytes(kind).CopyTo(b, 40); BitConverter.GetBytes(width).CopyTo(b, 44); File.WriteAllBytes(FrameRing.FileOf(pid), b); }
                var start = new LinuxStart("/bin/sh", U.Quote(script), dir, Path.Combine(dir, "o"), Path.Combine(dir, "e"), null, false, null); var all = new List<int> { Environment.ProcessId };
                try
                {
                    for (int i = 0; i < 500 && !File.Exists(pids); i++) System.Threading.Thread.Sleep(10); var game = File.ReadAllText(pids).Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray(); all.AddRange(game); all.Add(start.Id);
                    void Same(int width) { var now = FrameRing.SurfaceOf(start.Id); var was = start.Programs().Where(p => File.Exists(FrameRing.FileOf(p))).ToList(); Must((now?.Width ?? 0) == width && was.SequenceEqual(FrameRing.Of(start.Id)) && FrameRing.SurfaceOf(game[0])?.Width == now?.Width, $"{now?.Width} wide, {width} is right; {string.Join(" ", was)} by every program, {string.Join(" ", FrameRing.Of(start.Id))} now"); }
                    void Draws(int pid) => Must(FrameRing.Drawing(start.Id) == pid, $"{FrameRing.Drawing(start.Id)} is said to draw, {pid} does");
                    Block(Environment.ProcessId, FrameRing.X11, 7); Same(0); Draws(start.Id);   // (another program's)
                    Block(game[0], FrameRing.X11, 640); Same(640); Draws(game[0]); File.Delete(FrameRing.FileOf(game[0])); Block(game[1], FrameRing.Wayland, 1920); Same(1920); Draws(game[1]);
                    Block(start.Id, FrameRing.X11, 640); Draws(start.Id); File.Delete(FrameRing.FileOf(start.Id));
                    var t = Stopwatch.StartNew(); for (int i = 0; i < 20; i++) start.Programs(); double before = t.Elapsed.TotalMilliseconds / 20; t.Restart(); for (int i = 0; i < 20; i++) FrameRing.SurfaceOf(start.Id); notes?.Add($"where a game draws, with {Directory.GetDirectories("/proc").Count(d => char.IsDigit(Path.GetFileName(d)[0]))} programs on this PC: {before:0.00} ms with every program read, {t.Elapsed.TotalMilliseconds / 20:0.00} ms now");
                }
                finally { start.End(); foreach (var p in all) File.Delete(FrameRing.FileOf(p)); start.Dispose(); Directory.Delete(dir, true); }
            });
            step("linux: a game whose start script is gone at once is still watched for a crash", () =>
            {
                string dir = Lab.R("selftest-watched"), script = Path.Combine(dir, "play.sh"), pid = Path.Combine(dir, "pid"); Directory.CreateDirectory(dir); File.WriteAllText(script, $"#!/bin/sh\nsleep 30 &\necho $! > \"{pid}.new\"; mv \"{pid}.new\" \"{pid}\"\n");
                var start = new LinuxStart("/bin/sh", U.Quote(script), dir, Path.Combine(dir, "o"), Path.Combine(dir, "e"), null, false, null);
                try
                {
                    for (int i = 0; i < 500 && !File.Exists(pid); i++) System.Threading.Thread.Sleep(10); int game = int.Parse(File.ReadAllText(pid)); Must(start.ExitCodeWithin(5000) == 0, "the start script did not end");
                    using var seen = new System.Threading.ManualResetEventSlim(); SmallDump.Watch(start.Id, id => { if (id == game) seen.Set(); }, start.Programs); Must(seen.Wait(5000), "nobody watches the game any more once its start script has ended");
                }
                finally { start.End(); start.Dispose(); Directory.Delete(dir, true); }
            });
            step("linux: memory blocks of games that are gone are removed", () =>
            {
                string mine = "/dev/shm/LTL-picture-" + Environment.ProcessId, gone = "/dev/shm/LTL-picture-999999999", other = "/dev/shm/LTL-selftest-999999999"; foreach (var f in new[] { mine, gone, other }) File.WriteAllText(f, "x");
                try { FrameRing.Sweep(); Must(File.Exists(mine) && !File.Exists(gone) && File.Exists(other), $"kept: {File.Exists(mine)} {File.Exists(gone)} {File.Exists(other)}"); } finally { File.Delete(mine); File.Delete(gone); File.Delete(other); }
            });
            step("linux: the Lab's own files are written into its folder", () =>
            {
                ShippedFiles.Unpack(); foreach (var f in new[] { Path.Combine(Lab.AppDir, "Deck", "deck-3.jpg"), Path.Combine(Lab.AppDir, "world-spin.txt"), CardNames.PassFile }) Must(File.Exists(f), f + " is missing");
                if (ShippedFiles.HasSave) Must(Directory.EnumerateFiles(Lab.BenchSave, "*", SearchOption.AllDirectories).Any() && !Directory.Exists(Lab.BenchSave + ".part-" + Environment.ProcessId), "the benchmark's save was not unpacked");
                Must(Data.DeckOk(), "the deck pictures were not read"); Must(string.Join(" ", RouteBench.Routes()) == "benchmark four-places virage-downtown-60s", "the camera flights: " + string.Join(" ", RouteBench.Routes()));
                foreach (var name in new[] { LockedTest.Benchmark, LockedTest.Benchmark + LockedTest.Suffix, LockedTest.Flight, LockedTest.Flight + LockedTest.Suffix, LockedTest.Deck + LockedTest.Suffix, "four-places" }) Must(File.Exists(Path.Combine(RouteBench.Shipped, name + ".txt")), "the route " + name + " does not come with the Lab");
            });
            step("linux: what a build's own start script sets", () =>
            {
                string sets(string line) => string.Join(" ", Runner.ShellSettings(line).Select(x => x.Item1 + "=" + x.Item2));
                foreach (var (line, right) in new[] { ("export VICTORY_A=1", "VICTORY_A=1"), ("  VICTORY_A=\"two words\" VICTORY_B='3' ./victory run", "VICTORY_A=two words VICTORY_B=3"), ("export VICTORY_A=\"${VICTORY_A:-4}\"; echo VICTORY", "VICTORY_A=4"),
                    ("export VICTORY_A=${VICTORY_A:-4}", "VICTORY_A=4"), (": \"${VICTORY_A:=5}\"", "VICTORY_A=5"), ("export PATH=/x MY_VICTORY_A=1", ""), ("if [ \"$VICTORY_A\" = 1 ]; then", "") })
                    Must(sets(line) == right, $"{line} was read as \"{sets(line)}\", not \"{right}\"");
            });
            step("linux: what threads wait for, in Windows' groups", () =>
            {
                foreach (var (state, where, group) in new[] { ('R', "", "running"), ('S', "0", "running"), ('S', "futex_wait_queue", "lock"), ('S', "do_epoll_wait", "signal"), ('S', "poll_schedule_timeout.constprop.0", "signal"), ('S', "hrtimer_nanosleep", "sleeping"), ('S', "io_cqring_wait", "idle_no_work"),
                    ('S', "unix_stream_read_generic", "another_program"), ('S', "drm_syncobj_array_wait_timeout", "inside_windows"), ('S', "folio_wait_bit_common", "memory"), ('D', "swap_readahead", "memory"), ('D', "io_schedule", "inside_windows"), ('S', "something_new", "other") })
                    Must(LinuxGameCounters.Group(state, where) == group, $"{state} {where}: {LinuxGameCounters.Group(state, where)}, not {group}");
            });
            step("linux: the card's use split into drawing, compute and copying", () =>
            {
                FrameRing.Counts At(long t, long draw, long compute, long copy, long missed = 0) => new FrameRing.Counts { BusyAt = t, Busy = [draw, compute, copy], Missed = missed };
                var s = FrameRing.Shares(At(1_000_000_000, 5, 0, 7), At(2_000_000_000, 900_000_005, 250_000_000, 7)); Must(s != null && Math.Abs(s[0] - 90) < 1e-6 && Math.Abs(s[1] - 25) < 1e-6 && s[2] == 0, "shares");
                Must(FrameRing.Shares(default, At(2_000_000_000, 1, 1, 1)) == null && FrameRing.Shares(At(1_000_000_000, 0, 0, 0), At(2_000_000_000, 1, 1, 1, 3)) == null, "told although some work was not timed");
            });
            step("linux: the overlay's key through a desktop's service for shortcuts (KDE, GNOME)", PortalStandIn.Check);
            step("linux: a run's video: every picture, its moment and its colors, from the start and from the middle, whole and made smaller", () =>
            {
                // (the same video as on Windows: 90 pictures at every tick of a 60th without each third one; seven squares say the number, white is 1; the last rows are red)
                var f = Path.Combine(Path.GetTempPath(), "ltl numbered " + Guid.NewGuid().ToString("N") + ".mp4"); using (var s = typeof(LinuxChecks).Assembly.GetManifestResourceStream("Ltl.numbered.mp4")) using (var o = File.Create(f)) s.CopyTo(o);
                try
                {
                    // (the Lab's own ffmpeg, and the system's where there is one: both have to show the same)
                    var readers = new List<(string Ffmpeg, string Probe)> { (LinuxVideos.Own("ffmpeg"), LinuxVideos.Own("ffprobe")) }; if (Sys.Program("ffmpeg") is string theirs && Sys.Program("ffprobe") is string probe) readers.Add((theirs, probe));
                    foreach (var reader in readers) foreach (var width in new[] { 0, 160 })
                    {
                        using var v = new LinuxVideo(f, width, reader.Ffmpeg, reader.Probe); int w = width == 0 ? 320 : width, h = w * 9 / 16; if (v.Width != w || v.Height != h) throw new Exception($"{v.Width} x {v.Height}, not {w} x {h}"); var px = new int[w * h];
                        double Came(int n) => (n / 2 * 3 + n % 2) / 60.0;
                        void Look(double from)
                        {
                            int n = -1, first = -1;
                            for (var p = v.Next(); p != null; p = v.Next()) using (p)
                            {
                                p.CopyTo(px); int number = 0; for (int b = 0; b < 7; b++) if ((px[h * 80 / 180 * w + (35 + 40 * b) * w / 320] & 255) > 128) number |= 1 << b;
                                if (first < 0) { first = n = number; if (Came(n) > from + 0.001) throw new Exception($"from {from} on it begins at {Came(n)}"); }
                                if (number != n || Math.Abs(p.At - Came(n)) > 0.001) throw new Exception($"picture {number} at {p.At}, not {n} at {Came(n)}"); n++;
                                int red = px[(h - 1) * w + w / 2], grey = px[w * 10 + 10] & 255; if ((red >> 16 & 255) < 200 || (red & 255) > 60 || grey < 50 || grey > 70) throw new Exception($"colors: {red:X8} at the bottom, {grey} at the top");
                            }
                            if (n != 90) throw new Exception("it ends after " + n);
                        }
                        Look(0); v.Seek(1.2); Look(1.2); v.Seek(0); Look(0); v.Seek(99); Look(99); v.Seek(1.2); v.Next().Dispose();   // (closed in the middle)
                    }
                    try { new LinuxVideos().Open(f + ".none").Dispose(); throw new Exception("a file that is not there opens"); } catch (FileNotFoundException) { }
                    File.WriteAllText(f, "no video"); try { new LinuxVideos().Open(f).Dispose(); throw new Exception("a file that is no video opens"); } catch (NotSupportedException) { }
                }
                finally { File.Delete(f); }
            });
            step("linux: how long nobody touched the PC, and a film that is on, as GNOME tells it", () => System.Threading.Tasks.Task.Run(GnomeIdle.Check).GetAwaiter().GetResult());
            step("linux: the screens without the program xrandr", () =>
            {
                if (!X11Windows.Here) return; try { new X11Windows().Screens(); } catch (InvalidOperationException) { return; }   // (no X server)
                XScreens.ByItself = true; List<XScreen> own; try { own = XScreens.All(); } finally { XScreens.ByItself = false; }
                string Of(IEnumerable<XScreen> l) => string.Join("; ", l.Select(s => $"{s.Name} {s.Primary} {s.Width}x{s.Height}+{s.X}+{s.Y} {s.Hz:0} Hz {s.Mm}"));
                Must(own.Count > 0 && own.All(s => s.Width > 0 && s.Name != ""), "none found: " + Of(own)); if (Sys.Program("xrandr") != null) Must(Of(own) == Of(XScreens.All()), $"{Of(own)}, and xrandr says {Of(XScreens.All())}");
            });
            step("linux: the screens stay on while a game is open", () => System.Threading.Tasks.Task.Run(StayOn.Check).GetAwaiter().GetResult());
            step("linux: the desktop is told that the tests are done", () => System.Threading.Tasks.Task.Run(Notice.Check).GetAwaiter().GetResult());
            step("linux: things move, unless the desktop says not to", () =>
            {
                Must(LinuxDesktop.Motion("v u 0", "v b false") && !LinuxDesktop.Motion("v u 1", "v b true"), "the desktop's reduced motion is not followed");
                Must(!LinuxDesktop.Motion("Call failed: Requested setting not found", "v b false") && LinuxDesktop.Motion("Call failed: Requested setting not found", "v b true") && LinuxDesktop.Motion("", ""), "the older switch is not followed");
                LinuxDesktop.Motion();
            });
            step("linux: a start script that becomes the game: the game's memory is read, not the script's", () =>
            {
                using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/bin/sh", new[] { "-c", "read go; exec sleep 30" }) { RedirectStandardInput = true, UseShellExecute = false });
                try
                {
                    using var m = Os.GameMemory.Open(p.Id); bool Reads() => m.Areas().Take(3).Any(a => m.Read(a, new byte[4]));
                    Must(m != null && Reads(), "the script's own memory");
                    p.StandardInput.WriteLine(); p.StandardInput.Flush();
                    for (int i = 0; i < 100 && File.ReadAllText($"/proc/{p.Id}/comm").Trim() != "sleep"; i++) System.Threading.Thread.Sleep(50);
                    Must(File.ReadAllText($"/proc/{p.Id}/comm").Trim() == "sleep" && Reads(), "the memory of what the script became");
                }
                finally { p.Kill(); p.WaitForExit(); }
            });
            step("linux: a full drive ends no test: what the program goes on saying is read, and its end is told", () =>
            {
                // (/dev/full answers every write as a full drive does)
                using var p = Os.Processes.StartTracked("/bin/sh", "-c \"echo one; echo two >&2; sleep 0.3; echo three; exit 3\"", "/", "/dev/full", "/dev/full", own: true);
                for (int i = 0; i < 500 && !p.HasExited; i++) System.Threading.Thread.Sleep(10);
                Must(p.HasExited && p.ExitCode == 3, "its end was not told"); System.Threading.Thread.Sleep(200);   // (a mistake on the thread that reads would end this program)
            });
            step("linux: a program that left a helper running is still said to have ended", () =>
            {
                // (the helper keeps the program's output open: a crash reporter, or a game its start script left)
                string o = Lab.R("selftest-left.txt"), e = Lab.R("selftest-left-err.txt"); using var p = Os.Processes.StartTracked("/bin/sh", "-c \"echo last words; sleep 30 & exit 3\"", "/", o, e, own: true);
                try
                {
                    var t = Stopwatch.StartNew(); int code = -1; var ask = new System.Threading.Thread(() => { while (!p.HasExited) System.Threading.Thread.Sleep(10); code = p.ExitCode; }) { IsBackground = true }; ask.Start();
                    Must(ask.Join(8000) && code == 3, $"its exit code after {t.Elapsed.TotalSeconds:0} s: {code}"); Must(File.ReadAllText(o).Trim() == "last words", "its last words were lost");
                }
                finally { p.Kill(); p.Dispose(); File.Delete(o); File.Delete(e); }
            });
            step("linux: a game whose start script is gone is still the Lab's own, and one that is played is not", () =>
            {
                string dir = Lab.R("selftest-start"), script = Path.Combine(dir, "play.sh"), pidFile = Path.Combine(dir, "pid"); Directory.CreateDirectory(dir); File.WriteAllText(script, $"#!/bin/sh\nsleep 30 &\necho $! > \"{pidFile}\"\n"); int game = 0;
                try
                {
                    int lid = Os.Processes.StartScript(script, dir, Path.Combine(dir, "o"), Path.Combine(dir, "e"), null); for (int i = 0; i < 300 && (Os.Processes.Alive(lid) || !File.Exists(pidFile)); i++) System.Threading.Thread.Sleep(10);
                    game = int.Parse(File.ReadAllText(pidFile)); Must(!Os.Processes.Alive(lid) && Os.Processes.Alive(game), "the stand-in did not start"); Must(Os.OwnGames.Is(game) && Os.OwnGames.Pids().Contains(game), "the game its script left is not among the Lab's own: it would play on beside the next test");
                    U.KillGame(); for (int i = 0; i < 200 && Os.Processes.Alive(game); i++) System.Threading.Thread.Sleep(10); Must(!Os.Processes.Alive(game), "it was not closed");
                    using var played = Os.Processes.StartPlay(new ProcessStartInfo("/bin/sleep", "30") { UseShellExecute = false });
                    try { Must(!Os.OwnGames.Is(played.Id) && !Os.OwnGames.Pids().Contains(played.Id), "a game the person plays counts as a test's"); } finally { played.Kill(); }
                }
                finally { if (game != 0) try { using var p = Process.GetProcessById(game); p.Kill(); } catch (ArgumentException) { } Directory.Delete(dir, true); }
            });
            step("linux: a program that is just becoming another one is still known as the Lab's", () =>
            {
                // (it becomes itself anew again and again: for a moment each time the system shows it without its variables)
                string dir = Lab.R("selftest-becoming"), script = Path.Combine(dir, "again.sh"); Directory.CreateDirectory(dir); File.WriteAllText(script, "#!/bin/sh\n[ $1 = 0 ] && exec sleep 30\nexec /bin/sh \"$0\" $(($1 - 1))\n");
                using var p = Os.Processes.StartTracked("/bin/sh", U.Quote(script) + " 1500", dir, Path.Combine(dir, "o"), Path.Combine(dir, "e"), own: true);
                try
                {
                    int asked = 0, lost = 0; for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < 1500 && File.ReadAllText($"/proc/{p.Id}/comm").Trim() != "sleep"; asked++) if (LinuxStart.Of(p.Id) == null || !LinuxProcesses.Variables(p.Id).Any(v => v.StartsWith("LTL_START="))) lost++;
                    Must(asked > 20 && lost == 0, $"not known {lost} of {asked} times");
                }
                finally { p.Kill(); p.Dispose(); Directory.Delete(dir, true); }
            });
            step("linux: tools start where env does not know --default-signal (Ubuntu 25.10 and later)", () =>
            {
                string dir = Lab.R("selftest-env"), path = Environment.GetEnvironmentVariable("PATH"), env = Path.Combine(dir, "env"); Directory.CreateDirectory(dir); File.WriteAllText(env, "#!/bin/sh\ncase \"$1\" in --default-signal*) echo \"error: unexpected argument '$1' found\" >&2; exit 125;; esac\nexec /usr/bin/env \"$@\"\n");
                try
                {
                    if (OperatingSystem.IsLinux()) File.SetUnixFileMode(env, (UnixFileMode)0b111_101_101); Environment.SetEnvironmentVariable("PATH", dir + ":" + path);
                    var psi = new ProcessStartInfo("/bin/echo", "here") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true }; Sys.EndsWithItsReader(psi); using var p = Process.Start(psi); var said = p.StandardOutput.ReadToEnd(); Must(said.Trim() == "here", "the tool did not start: " + said + p.StandardError.ReadToEnd());
                }
                finally { Environment.SetEnvironmentVariable("PATH", path); Directory.Delete(dir, true); }
            });
            step("linux: an NVIDIA card with the free driver, or without nvidia-smi", () =>
            {
                var free = new Dictionary<string, string>(); GameSettings.OnCard(free, new Card { Vendor = "nvidia", Driver = "nouveau", VendorId = 0x10de, DeviceId = 0x2684 }); Must(free["VK_LOADER_DRIVERS_SELECT"] == "nouveau*" && !free.ContainsKey("__GLX_VENDOR_LIBRARY_NAME"), "a game is told to use NVIDIA's own driver, which is not there: " + free["VK_LOADER_DRIVERS_SELECT"]);
                var own = new Dictionary<string, string>(); GameSettings.OnCard(own, new Card { Vendor = "nvidia", Driver = "620.73.04", VendorId = 0x10de, DeviceId = 0x2684 }); Must(own["VK_LOADER_DRIVERS_SELECT"] == "nvidia*" && own["__GLX_VENDOR_LIBRARY_NAME"] == "nvidia", "NVIDIA's own driver");
                string path = Environment.GetEnvironmentVariable("PATH"), o = Lab.R("selftest-telemetry.csv"); if (Os.Cards.NvidiaSmi != null) return;   // (this PC has it: nothing to see)
                try
                {
                    var c = new LinuxGameCounters(new OneCard(new Card { Vendor = "nvidia", Driver = "nvidia", Name = "x" })); using (var m = c.Meter()) Must(m.GpuBusy(Environment.ProcessId) == 0 && m.VramMb(Environment.ProcessId) == 0, "readings from nowhere");
                    c.Record(Environment.ProcessId, 1, o, () => false, null).Join(15000); Must(File.Exists(o) && File.ReadAllLines(o).Length == 2, "nothing was written of what the PC did");
                }
                finally { foreach (var f in Directory.GetFiles(Path.GetDirectoryName(o), "selftest-telemetry*").Concat(Directory.GetFiles(Path.GetDirectoryName(o), "selftest-thread*"))) File.Delete(f); }
            });
            step("linux: an AMD card's readings, one in a processor, and one asleep", () =>
            {
                var dir = Lab.R("selftest-card"); var hw = Path.Combine(dir, "hwmon", "hwmon3"); Directory.CreateDirectory(hw); Directory.CreateDirectory(Path.Combine(dir, "power"));
                try
                {
                    void put(string f, string v) => File.WriteAllText(Path.Combine(dir, f), v + "\n"); void sensor(string f, string v) => put("hwmon/hwmon3/" + f, v);
                    foreach (var (f, v) in new[] { ("temp1_label", "edge"), ("temp1_input", "54000"), ("temp2_label", "junction"), ("temp2_input", "79000"), ("temp2_crit", "110000"), ("temp3_label", "mem"), ("temp3_input", "86000"), ("power1_average", "262000000"), ("power1_cap", "304000000"), ("freq1_input", "2970000000"), ("freq2_input", "1259000000"), ("fan1_input", "1320"), ("pwm1", "97"), ("pwm1_max", "255"), ("in0_input", "1015") }) sensor(f, v);
                    put("gpu_busy_percent", "9900"); put("power/runtime_status", "active"); var m = new byte[120]; m[0] = 120; m[2] = 1; m[3] = 3; m[112] = 1; m[116] = 16; File.WriteAllBytes(Path.Combine(dir, "gpu_metrics"), m);
                    var c = new Card { Name = "Selftest AMD", Vendor = "amd", Pnp = dir }; var r = LinuxCards.Reading(c);
                    Must(r.PowerW == 262 && r.PowerLimitW == 304 && r.PowerKind == "chip" && r.Temp == 54 && r.Hotspot == 79 && r.MemTemp == 86 && r.CoreMhz == 2970 && r.MemMhz == 1259 && r.FanRpm == 1320 && r.Busy == 99 && r.Volts == 1.015 && r.Throttle == 0x4, CardFacts.Row(default, r, c));
                    var raw = LinuxCards.Raw(dir); Must(raw.Contains("power1_average=262000000") && raw.Contains("gpu_metrics=v1.3:78000103"), raw);
                    c.Integrated = true; sensor("temp1_input", "6553500"); r = LinuxCards.Reading(c); Must(r.PowerKind == "processor" && r.Temp == null, r.PowerKind + r.Temp);
                    put("power/runtime_status", "suspended"); Must(LinuxCards.Reading(c).PowerW == null, "a card that sleeps was asked");
                    Must(LinuxCards.InOrder(new List<Card> { new Card { Name = "in", Vendor = "amd", Integrated = true, VramMb = 16384 }, new Card { Name = "card", Vendor = "amd", VramMb = 8192 } })[0].Name == "card", "games start on the processor's graphics");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("linux: an Intel card's readings, by the names its driver gives them", () =>
            {
                var dir = Lab.R("selftest-card"); var hw = Path.Combine(dir, "hwmon", "hwmon3"); Directory.CreateDirectory(hw);
                try
                {
                    foreach (var (f, v) in new[] { ("temp2_label", "pkg"), ("temp2_input", "61000"), ("temp3_label", "vram"), ("temp3_input", "70000"), ("power1_max", "190000000"), ("power1_cap", "250000000"), ("in1_input", "980") }) File.WriteAllText(Path.Combine(hw, f), v + "\n");
                    var r = LinuxCards.Reading(new Card { Vendor = "intel", Pnp = dir }); Must(r.Temp == 61 && r.MemTemp == 70 && r.PowerLimitW == 190 && r.Volts == 0.98, $"{r.Temp} {r.MemTemp} {r.PowerLimitW} {r.Volts}");
                    File.WriteAllText(Path.Combine(hw, "power1_max"), "0\n"); Must(LinuxCards.Reading(new Card { Vendor = "intel", Pnp = dir }).PowerLimitW == 250, "a limit that is off was read as one");
                    Must(LinuxCards.IntelMb("/dev/null", "xe") == 0 && LinuxCards.IntelMb(Path.Combine(dir, "none"), "i915") == 0, "memory of a card that is not there");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("linux: a film is heard, a program that only keeps the PC awake is not", () =>
            {
                string node(string kind, string state) => "{\"id\":5,\"type\":\"PipeWire:Interface:Node\",\"info\":{\"state\":\"" + state + "\",\"props\":{\"media.class\":\"" + kind + "\"}}}"; const string rest = "[{\"id\":0,\"info\":{\"props\":{}}},{\"id\":1},{\"id\":2,\"info\":null},";
                Must(LinuxSound.Plays(rest + node("Stream/Output/Audio", "running") + "]") == true, "a film was not heard"); Must(LinuxSound.Plays(rest + node("Stream/Output/Audio", "idle") + "," + node("Audio/Sink", "running") + "]") == false, "a film that stands still was heard");
                Must(LinuxSound.Plays("") == null && LinuxSound.Plays("no server") == null, "a system that does not tell");
            });
            step("linux: a Wayland desktop that lets no program press keys, and one asked by many at once", () =>
            {
                using (var desk = new WaylandStandIn(("wl_seat", 5), ("ext_idle_notifier_v1", 1)))
                {
                    var d = new WaylandWindows(new WaylandWire(desk.File)); d.All(); Must(!d.WakeAfter(0), "a key was pressed that this desktop does not take");   // (KDE's: a test stopped here when nobody used the PC)
                }
                foreach (var (version, film) in new[] { (1u, false), (2u, false), (2u, true) })
                    using (var desk = new WaylandStandIn(("wl_seat", 5), ("ext_idle_notifier_v1", version)) { KeepsOn = film })
                    {
                        var d = new WaylandWindows(new WaylandWire(desk.File)); d.All(); Must(d.TellsTouch == version >= 2, $"notices of version {version} taken for {(version >= 2 ? "less" : "more")} than they are"); d.KeptAfterMs = int.MaxValue; Must(!d.KeptOn(), "told too early");
                        // (a film is told once it is on long enough; where there is none, the desktop's own answer has come by then, as KeptOn asks for it)
                        d.KeptAfterMs = 100; if (film) CoreChecks.Soon(d.KeptOn); else System.Threading.Thread.Sleep(200); Must(d.KeptOn() == film && desk.Wrong == null, $"{(film ? "a film was not seen" : "a film was seen where there is none")} {desk.Wrong}");
                    }
                using (var desk = new WaylandStandIn())
                {
                    var wire = new WaylandWire(desk.File); string bad = null; var all = Enumerable.Range(0, 8).Select(_ => new System.Threading.Thread(() => { try { for (int i = 0; i < 2000; i++) wire.Sync(); } catch (Exception e) { bad = e.Message; } })).ToList(); all.ForEach(t => t.Start()); all.ForEach(t => t.Join());
                    Must(bad == null && desk.Wrong == null, $"the desktop ended the connection: {desk.Wrong ?? bad}");
                    int files() => Directory.GetFileSystemEntries("/proc/self/fd").Count(f => { try { return (new FileInfo(f).LinkTarget ?? "").StartsWith("socket:"); } catch (IOException) { return false; } });
                    wire.Dispose(); for (int i = 0; i < 300 && desk.Open > 0; i++) System.Threading.Thread.Sleep(10); int before = files(); for (int i = 0; i < 20; i++) { var one = new WaylandWire(desk.File); one.Sync(); one.Dispose(); }
                    for (int i = 0; i < 300 && files() > before; i++) System.Threading.Thread.Sleep(10); Must(files() <= before, $"{files() - before} of 20 closed connections still hold their file");
                }
            });
            step("linux: the drive of a btrfs folder and of an encrypted one", () =>
            {
                var link = Path.Combine(Path.GetTempPath(), "ltl-luks-" + Environment.ProcessId); File.CreateSymbolicLink(link, "/dev/null");
                try { foreach (var (from, to) in new[] { ("/dev/nvme0n1p3[/@home]\n", "nvme0n1p3"), ("/dev/sda1", "sda1"), (link, "null"), (link + "[/home]", "null"), ("tmpfs", "tmpfs"), ("", "") }) Must(LinuxPcFacts.Block(from) == to, $"{from}: {LinuxPcFacts.Block(from)}"); } finally { File.Delete(link); }
            });
            step("linux: a crash in a thread with a name of its own", () =>
            {
                List<string> signs(string say, params string[] threads) => LinuxCrashSigns.Read(new[] { "2026-12-21T07:12:09-0500 pc kernel: " + say }, "nativ64-gta", threads);
                var thread = LinuxCrashSigns.ThreadIn("stopped at: libnvidia-glcore.so+0x5a00, thread \"vk-queue 1\" of 43, most likely called from nativ64-gta+0x10"); Must(thread == "vk-queue 1", "the thread's name: " + thread);
                var lib = "vk-queue 1[4133]: segfault at 10 ip 00007f12 sp 00007ffd error 4 in libnvidia-glcore.so.620[5a00,7f1200000000+1c0000]"; Must(signs(lib, thread).Count == 1 && signs(lib).Count == 0, "a crash on the game's own thread, in a library");
                Must(signs("worker[4133]: segfault at 10 ip 00007f12 sp 00007ffd error 4 in nativ64-gta[5a00,7f1200000000+1c0000]").Count == 1, "a crash in the game's own code");
            });
            step("linux: the overlay's key beside COSMIC shortcuts with a description, or written by hand", () =>
            {
                var described = "{\n    (\n        modifiers: [\n            Ctrl,\n        ],\n        key: \"F8\",\n        description: Some(\"My (own) key\"),\n    ): Spawn(\"x\"),\n}\n"; Must(CosmicShortcut.With(described, new[] { "Ctrl" }, "F8", "/x/leonida-test-lab-overlay-key", out var why) == null && why.Contains("Ctrl+F8"), "a key the person uses was taken");
                var with = CosmicShortcut.With("{(modifiers: [Super], key: \"e\"): System(HomeFolder)}", new string[0], "grave", "/x/leonida-test-lab-overlay-key", out _); Must(with.Replace("\n", "").Replace(" ", "").Contains("System(HomeFolder),(modifiers"), "no comma between two shortcuts: " + with);
            });
            step("linux: a game in a Builds folder that is reached through a link", () =>
            {
                string dir = Lab.R("selftest-link"), real = Path.Combine(dir, "real"), link = Path.Combine(dir, "builds"), was = Lab.Builds; Directory.CreateDirectory(real); Directory.CreateSymbolicLink(link, real); File.Copy("/bin/sh", Path.Combine(real, "game")); Process p = null;   // (waiting for a line. Not "sleep": from Ubuntu 25.10 on it is one program with all the others, which goes by its own name)
                try { Lab.Builds = link; p = Process.Start(new ProcessStartInfo(Path.Combine(link, "game"), "-c \"read line\"") { UseShellExecute = false, RedirectStandardInput = true }); System.Threading.Thread.Sleep(200); Must(U.GameProc(p), "it is not known as a game: " + Os.Processes.ProgramOf(p)); }
                finally { Lab.Builds = was; if (p != null) { p.Kill(); p.WaitForExit(); p.Dispose(); } Directory.Delete(link); Directory.Delete(dir, true); }
            });
            step("linux: a game's use of one of two NVIDIA cards", () =>
            {
                using var n = new NvidiaByProgram(); foreach (var l in new[] { "# gpu         pid   type     sm    mem    enc    dec    jpg    ofa     fb   ccpm    command", "# Idx           #    C/G      %      %      %      %      %      %     MB     MB    name", "    0       4121   C+G     93     40      -      -      -      -   9120      0    game", "    0       1500     G      2      1      -      -      -      -    400      0    desktop", "    1       4121     G      -      -      -      -      -      -     12      0    game", "    1       1600     C     50      1      -      -      -      -   3000      0    other" }) n.Line(l, "4121");
                n.Now(out var busy, out var mb); Must(busy == 93 && mb == 9120 && n.CardUsedMb == 9520, $"{busy}% busy, {mb} MB, the card's {n.CardUsedMb} MB");
            });
            step("linux: the day of both of NVIDIA's drivers", () =>
            {
                foreach (var (said, day) in new[] { ("NVRM version: NVIDIA UNIX x86_64 Kernel Module  535.183.01  Sun May 12 19:39:15 UTC 2024\nGCC version:  gcc version 13.2.0 (Ubuntu 13.2.0-23ubuntu4)", "2024-05-12"), ("NVRM version: NVIDIA UNIX Open Kernel Module for x86_64  620.73.04  Release Build  (builder@host)  Thu Dec  3 01:02:03 UTC 2026\nGCC version:", "2026-12-03") })
                    Must(LinuxPcFacts.DriverDate("nvidia", said) == day, $"{LinuxPcFacts.DriverDate("nvidia", said)}, not {day}");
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
