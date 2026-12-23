// The checks only Windows can run: the driver profile, Intel's readings, real Windows programs, the cards.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Ltl
{
    static class WindowsChecks
    {
        // (these need nothing of this PC's: the regression run has them too)
        internal static void Regression(Action<string, Action> step)
        {
            step("hook: no block", () => { if (HookReader.Open(System.Diagnostics.Process.GetCurrentProcess().Id) != null) throw new Exception("found a block that is not there"); });
            step("Events: a build added is done, a skipped test is skipped", MainUi.CheckEvents);
            step("NVIDIA shader-heap profile", () =>
            {
                byte[] B(string s) => System.Text.Encoding.ASCII.GetBytes("MZ..." + s + "...");
                if (NvHeapSetting.KindOf(B("Larp (shader heap)..nv-profile")) != NvHeapSetting.Kind.Size) throw new Exception("Popstar-style program not told.");
                if (NvHeapSetting.KindOf(B(@"nv-profile..crates\larp-gpu\src\nvprofile.rs")) != NvHeapSetting.Kind.Bit) throw new Exception("VODKA-style program not told.");
                if (NvHeapSetting.KindOf(B("victory.exe")) != NvHeapSetting.Kind.None) throw new Exception("A program without the setting was given one.");
                if (NvHeapSetting.Wanted(NvHeapSetting.Kind.Size, null) || NvHeapSetting.Wanted(NvHeapSetting.Kind.Size, 0x40000000) || !NvHeapSetting.Wanted(NvHeapSetting.Kind.Size, 0x80000000))
                    throw new Exception("Heap size check wrong.");
                if (NvHeapSetting.Wanted(NvHeapSetting.Kind.Bit, 0x80000000) || !NvHeapSetting.Wanted(NvHeapSetting.Kind.Bit, 0x40000000))
                    throw new Exception("Heap bit check wrong.");
                if (NvHeapSetting.Target(NvHeapSetting.Kind.Bit, 0x12) != 0x40000012 || NvHeapSetting.Target(NvHeapSetting.Kind.Size, 0x40000000) != 0x80000000)
                    throw new Exception("Value written wrong.");
            });
            // Play's start: held, a DLL given on the game's own first thread, then let run, with its output, settings and exit code.
            step("play: started held, DLL on its first thread", () =>
            {
                var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe"); var said = new List<string>();
                var psi = new ProcessStartInfo(cmd, "/c echo out %LTL_HELD%& echo err 1>&2& set /p x=& exit 7") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetTempPath() };
                psi.EnvironmentVariables["LTL_HELD"] = "yes \u00e9";
                using (var p = LabProc.StartHeld(psi, "winmm.dll", l => { lock (said) said.Add(l.Trim()); }, out bool loaded))
                {
                    if (!p.WaitForExit(15000)) { p.Kill(); throw new Exception("did not end"); }
                    if (p.ExitCode != 7) throw new Exception("exit code " + p.ExitCode);
                    if (!loaded) throw new Exception("the DLL was not queued");
                    for (int i = 0; i < 50; i++) { lock (said) if (said.Count >= 2) break; System.Threading.Thread.Sleep(50); }
                    lock (said) if (!said.Any(l => l.StartsWith("out yes")) || !said.Contains("err")) throw new Exception("output read wrong: " + string.Join(" | ", said));
                }
                psi.Arguments = "/c ping -n 4 127.0.0.1";
                using (var p = LabProc.StartHeld(psi, "winmm.dll", l => { }, out _))
                {
                    try { System.Threading.Thread.Sleep(700); p.Refresh(); if (!p.Modules.Cast<ProcessModule>().Any(m => m.ModuleName.Equals("winmm.dll", StringComparison.OrdinalIgnoreCase))) throw new Exception("the DLL is not in the program"); }
                    finally { try { p.Kill(); } catch { } }
                }
                bool failed = false; try { LabProc.StartHeld(new ProcessStartInfo(Path.Combine(Path.GetTempPath(), "ltl-none.exe")) { UseShellExecute = false }, null, null, out _); } catch (System.ComponentModel.Win32Exception) { failed = true; }
                if (!failed) throw new Exception("a missing program did not say so");
            });
            step("tracked capture exit code", () =>
            {
                var stem = Lab.R("selftest-capture-" + Guid.NewGuid().ToString("N"));
                try
                {
                    using (var child = LabProc.StartTracked(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                        "/d /c exit 17", Lab.Results, stem + ".log", stem + ".err"))
                    {
                        if (!System.Threading.SpinWait.SpinUntil(() => child.HasExited, 5000) || child.ExitCode != 17)
                            throw new Exception("Capture exit code was lost.");
                    }
                }
                finally { File.Delete(stem + ".log"); File.Delete(stem + ".err"); }
            });
            step("intel: driver cache, readings", () =>
            {
                var ll = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow\Intel\ShaderCache");
                if (Directory.Exists(ll) && !Gpu.DriverCacheDirs(new Card { Vendor = "intel" }).Contains(ll, StringComparer.OrdinalIgnoreCase)) throw new Exception("Intel's LocalLow shader cache not counted");
                // two telemetry blocks 1 s apart: 30 J of chip energy, 0.5 s of 3D busy, 2400 MHz, 70 C, power limited
                var t = Marshal.AllocHGlobal(1024);
                try
                {
                    void blk(double time, double joules, double busy)
                    {
                        for (int i = 0; i < 1024; i++) Marshal.WriteByte(t, i, 0);
                        void d(int at, double v) { Marshal.WriteByte(t, at, 1); Marshal.WriteInt32(t, at + 8, 9); Marshal.WriteInt64(t, at + 16, BitConverter.DoubleToInt64Bits(v)); }
                        d(8, time); d(32, joules); d(152, busy); d(80, 2400); d(104, 70); Marshal.WriteByte(t, 200, 1);
                    }
                    var a1 = new CardReading(); blk(1000, 500, 10); Gpu.Igcl.Fill(t, null, out var l1, a1);
                    var a2 = new CardReading(); blk(1001, 530, 10.5); Gpu.Igcl.Fill(t, l1, out _, a2);
                    if (a1.PowerW != null) throw new Exception("power from one block");
                    if (a2.PowerW == null || Math.Abs(a2.PowerW.Value - 30) > 0.01 || a2.PowerKind != "chip") throw new Exception("chip power " + a2.PowerW);
                    if (a2.Busy == null || Math.Abs(a2.Busy.Value - 50) > 0.01) throw new Exception("busy " + a2.Busy);
                    if (a2.CoreMhz != 2400 || a2.Temp != 70 || a2.Throttle != 0x4) throw new Exception($"clock {a2.CoreMhz} temp {a2.Temp} throttle {a2.Throttle}");
                    if (Gpu.Igcl.Luid(0, 0xEB92) != "0x00000000_0x0000EB92") throw new Exception("luid " + Gpu.Igcl.Luid(0, 0xEB92));
                }
                finally { Marshal.FreeHGlobal(t); }
            });
            step("intel: the memory's clock is its clock, not the transfer rate beside it", () =>
            {
                var t = Marshal.AllocHGlobal(1024);
                try
                {
                    for (int i = 0; i < 1024; i++) Marshal.WriteByte(t, i, 0);
                    foreach (var (at, v) in new[] { (256, 2000.0), (280, 17.5) }) { Marshal.WriteByte(t, at, 1); Marshal.WriteInt32(t, at + 8, 9); Marshal.WriteInt64(t, at + 16, BitConverter.DoubleToInt64Bits(v)); }
                    var r = new CardReading(); Gpu.Igcl.Fill(t, null, out _, r); if (r.MemMhz != 2000) throw new Exception("memory clock " + r.MemMhz);
                }
                finally { Marshal.FreeHGlobal(t); }
            });
            step("the card's engines by their counters' names, numbered ones too", () =>
            {
                string at(string kind) => "pid_12_luid_0x00000000_0x0000EB92_phys_0_eng_4_engtype_" + kind;
                foreach (var (name, kind, want) in new[] { ("3D", "3D", true), ("Compute_0", "Compute", true), ("Compute 1", "Compute", true), ("Compute", "Compute", true), ("Copy", "Copy", true), ("Copy", "Compute", false), ("VideoDecode", "3D", false) })
                    if (PcCounters.EngineIs(at(name), kind) != want) throw new Exception($"{name} as {kind}: not {want}");
            });
            step("crash dumps: of Windows' own folder only those of the build's programs", () =>
            {
                var ofBuild = typeof(WindowsCrashSigns).GetMethod("OfBuild", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static); var own = Path.Combine(Path.GetTempPath(), "CrashDumps");
                bool of(string dir, string file) => (bool)ofBuild.Invoke(null, new object[] { new FileInfo(Path.Combine(dir, file)), own, @"C:\Builds\a\victory.exe", null });
                if (!of(own, "victory.exe.1234.dmp") || !of(own, "victory.exe(1).1234.dmp") || !of(@"C:\Builds\a", "other.dmp")) throw new Exception("the build's own dump was left out");
                if (of(own, "chrome.exe.1234.dmp") || of(own, "chrome.dmp")) throw new Exception("another program's dump was taken");
            });
            step("the focus given to a window that is gone, or none, comes back at once", () => { var sw = Stopwatch.StartNew(); ZWin.GiveFocus(new IntPtr(0x7FFFFFF0)); if (sw.ElapsedMilliseconds > 3500) throw new Exception(sw.ElapsedMilliseconds + " ms"); });
        }

        internal static void Run(Action<string, Action> step, List<string> log)
        {
            Regression(step);
            LabFont.Check(step);
            step("charts are written in the Lab's own font", () => { if (GdiCanvas.FaceOf("35.2 fps") != "LTL Sans" || GdiCanvas.FaceOf("37.5 \u2193") != "Segoe UI") throw new Exception("written in " + GdiCanvas.FaceOf("35.2 fps") + " and " + GdiCanvas.FaceOf("37.5 \u2193")); });
            step("screenshots cut to the game", () =>
            {
                {   // screenshots: the title bar and black bars are cut off when the shot is taken
                    using (var sb = new System.Drawing.Bitmap(1000, 600)) { using (var sg = System.Drawing.Graphics.FromImage(sb)) { sg.Clear(System.Drawing.Color.Black); sg.FillRectangle(System.Drawing.Brushes.DimGray, 0, 0, 1000, 30); sg.FillRectangle(System.Drawing.Brushes.SkyBlue, 100, 30, 800, 570); sg.FillRectangle(System.Drawing.Brushes.Red, 300, 200, 50, 50); }
                        var gr = ShotCrop.GameIn(new GdiPicture(sb, false), new System.Drawing.Rectangle(0, 30, 1000, 570)); if (gr != new System.Drawing.Rectangle(100, 30, 800, 570)) throw new Exception("screenshot cut: " + gr); }
                }
            });
            step("game hooks: a program's imports", () =>
            {
                // (Windows' own notepad imports kernel32's GetProcAddress on every Windows version)
                if (!GameHooks.Imports(Environment.ExpandEnvironmentVariables(@"%WINDIR%\System32\notepad.exe")).Any(x => x.EndsWith("!GetProcAddress"))) throw new Exception("game hooks: the import table was not read");
            });
            // (two real readings of this program)
            step("game watch: this program", () =>
            {
                var w = new GameWatch(); int me = Process.GetCurrentProcess().Id; w.Take(me, IntPtr.Zero, 0); System.Threading.Thread.Sleep(600); var s = w.Take(me, IntPtr.Zero, 1); w.Close();
                if (!s.Alive || s.Cpu < 0 || s.Write < 0) throw new Exception("a running program could not be read");
                log.Add($"      this program: {s.Cpu:0.0}% of the PC, {s.Write:0.00} MB/s written, {s.Vram:0} MB of video memory");
            });
            step("driver shader caches", () =>
            {
                foreach (var v in new[] { "nvidia", "amd", "intel", "other" }) { var d = Gpu.DriverCacheDirs(new Card { Vendor = v }); if (d.Any(x => !Directory.Exists(x))) throw new Exception("non-existent cache dir for " + v); }
            });
            step("own programs", () =>
            {
                // a stand-in "game" under a name no pack knows, which starts a second program: both must be listed as ours (and are then closed)
                var before = OwnGames.Pids(); var cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\cmd.exe");
                int id = LabProc.Start(cmd, @"/d /c %SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe -NoProfile -NonInteractive -Command Start-Sleep -Seconds 30", Lab.Results, Lab.R("selftest-own.log"), Lab.R("selftest-own.err"), null, own: true); System.Threading.Thread.Sleep(1500);
                var mine = OwnGames.Pids().Except(before).ToList();
                foreach (var m in mine) { try { Process.GetProcessById(m).Kill(); } catch { } }
                if (!mine.Contains(id) || mine.Count < 2) throw new Exception($"started {id}, listed as ours: {string.Join(", ", mine)}");
                log.Add($"      {mine.Count} programs listed and closed");
            });
            step("graphics cards", () =>
            {
                var cs = Gpu.Cards(); if (!cs.Any(c => !c.Software)) throw new Exception("no graphics card found");
                var c0 = cs.First(c => !c.Software); var row = CardFacts.Row(DateTime.Now, Gpu.Read(c0), c0);
                if (row.Split(',').Length != CardFacts.Columns.Split(',').Length) throw new Exception("a reading's row does not match the columns");
                if (CardFacts.NvVersion("32.0.15.6094") != "560.94") throw new Exception("NVIDIA driver numbering");
                var tmp = Lab.R("selftest-gpu.csv"); File.WriteAllText(tmp, CardFacts.Columns + "\r\n" + row + "\r\n"); var t = Telemetry.Load("", tmp); try { File.Delete(tmp); } catch { }
                if (!t.NCols.Contains("clocks.current.graphics") || !t.NCols.Contains("power.kind")) throw new Exception("the card file's columns are not read as nvidia-smi's");
            });
        }
    }
}
