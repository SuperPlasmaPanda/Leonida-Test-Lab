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
        static void OnWindowThread(Action a) { Exception wrong = null; var t = new System.Threading.Thread(() => { try { a(); } catch (Exception e) { wrong = e; } }); t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start(); t.Join(); if (wrong != null) throw wrong; }
        internal static void Regression(Action<string, Action> step)
        {
            step("hook: no block", () => { if (HookReader.Open(System.Diagnostics.Process.GetCurrentProcess().Id) != null) throw new Exception("found a block that is not there"); });
            step("a picture of a window's content: nothing in it is shifted by a part that sticks out", () => OnWindowThread(() =>
            {
                // (a red corner of 10 at the element's own corner, and something drawn 60 past its left edge, as the main window's has)
                var at = new System.Windows.Controls.Canvas { Width = 100, Height = 80, Margin = new System.Windows.Thickness(7) };
                void Put(double x, System.Windows.Media.Brush b) { var r = new System.Windows.Shapes.Rectangle { Width = 10, Height = 10, Fill = b }; System.Windows.Controls.Canvas.SetLeft(r, x); at.Children.Add(r); }
                Put(0, System.Windows.Media.Brushes.Red); Put(-60, System.Windows.Media.Brushes.Blue); var frame = new System.Windows.Controls.Grid(); frame.Children.Add(at); frame.Measure(new System.Windows.Size(200, 200)); frame.Arrange(new System.Windows.Rect(0, 0, 200, 200)); frame.UpdateLayout();
                var px = new byte[4]; var shot = Paint.Snapshot(at, 1, System.Windows.Media.Colors.Black); foreach (var (x, y, red) in new[] { (1, 1, true), (8, 8, true), (12, 1, false), (1, 12, false), (50, 40, false) })
                { shot.CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), px, 4, 0); if ((px[2] > 200) != red || px[0] > 50) throw new Exception($"at {x}, {y}: {px[2]}, {px[1]}, {px[0]}"); }
            }));
            step("a window without Windows' title bar, maximized: exactly the space the taskbar leaves", () => OnWindowThread(() =>
            {
                var w = new System.Windows.Window { WindowStyle = System.Windows.WindowStyle.None, Width = 300, Height = 200, MinWidth = 300, MinHeight = 200, ShowActivated = false, ShowInTaskbar = false }; Shell.FitWhenMaximized(w);
                System.Windows.Shell.WindowChrome.SetWindowChrome(w, new System.Windows.Shell.WindowChrome { GlassFrameThickness = new System.Windows.Thickness(0) });
                try
                {
                    w.Show(); var h = new System.Windows.Interop.WindowInteropHelper(w).Handle; FrameApi.GetWindowRect(h, out var before);
                    w.WindowState = System.Windows.WindowState.Maximized; FrameApi.GetWindowRect(h, out var r); Shell.WorkArea(h, out var room, out _);
                    if (!r.Equals(room)) throw new Exception($"{r.Left}, {r.Top} to {r.Right}, {r.Bottom} in place of {room.Left}, {room.Top} to {room.Right}, {room.Bottom}");
                    FrameApi.SetWindowPos(h, IntPtr.Zero, r.Left - 8, r.Top - 8, r.Right - r.Left + 90, r.Bottom - r.Top + 90, 0x14); FrameApi.GetWindowRect(h, out r); if (!r.Equals(room)) throw new Exception("made larger, it stays so");
                    w.WindowState = System.Windows.WindowState.Normal; FrameApi.GetWindowRect(h, out r); if (!r.Equals(before)) throw new Exception("not back to its size");
                    FrameApi.SetWindowPos(h, IntPtr.Zero, r.Left, r.Top, 100, 50, 0x14); FrameApi.GetWindowRect(h, out r); if (!r.Equals(before)) throw new Exception($"smaller than its least size: {r.Right - r.Left} x {r.Bottom - r.Top}");
                }
                finally { w.Close(); }
            }));
            step("settings window: its pages", () => OnWindowThread(() => MainUi.CheckSettingsPages(new MainUi())));
            step("overlay: stays over the game while the Lab's other windows are kept behind the person's", () => OnWindowThread(() =>
            {
                System.Windows.Window Made() => new System.Windows.Window { WindowStyle = System.Windows.WindowStyle.None, AllowsTransparency = true, Opacity = 0, Topmost = true, ShowActivated = false, ShowInTaskbar = false, Width = 40, Height = 40 };
                var menu = Made(); var over = Made(); using var overlay = new OverGame(over, Environment.ProcessId, () => { });
                try
                {
                    menu.Show(); over.Show(); bool OnTop(System.Windows.Window w) => (ZWin.GetWindowLongW(new System.Windows.Interop.WindowInteropHelper(w).Handle, -20) & 8) != 0;
                    if (!OnTop(menu) || !OnTop(over)) throw new Exception("not on top to begin with");
                    Behind.PutBack(); if (OnTop(menu)) throw new Exception("a menu stays on top"); if (!OnTop(over)) throw new Exception("the overlay is put at the back");
                }
                finally { over.Close(); menu.Close(); }
            }));
            step("a run's video: every picture, its moment and its colors, from the start and from the middle, whole and made smaller", () =>
            {
                // (90 pictures at every tick of a 60th without each third one; seven squares say the number, white is 1; the last rows are red)
                var f = Path.Combine(Path.GetTempPath(), "ltl-numbered-" + Guid.NewGuid().ToString("N") + ".mp4"); using (var s = typeof(WindowsChecks).Assembly.GetManifestResourceStream("Ltl.numbered.mp4")) using (var o = File.Create(f)) s.CopyTo(o);
                try
                {
                    foreach (var width in new[] { 0, 160 })
                    {
                        using var v = Os.Videos.Open(f, width); int w = width == 0 ? 320 : width, h = w * 9 / 16; if (v.Width != w || v.Height != h) throw new Exception($"{v.Width} x {v.Height}, not {w} x {h}"); var px = new int[w * h];
                        int Number(IVideoPicture p) { p.CopyTo(px); int n = 0; for (int b = 0; b < 7; b++) if ((px[h * 80 / 180 * w + (35 + 40 * b) * w / 320] & 255) > 128) n |= 1 << b; return n; }
                        void Look(int from)
                        {
                            int n = from; for (var p = v.Next(); p != null; p = v.Next()) using (p)
                            {
                                double at = (n / 2 * 3 + n % 2) / 60.0; if (Number(p) != n || Math.Abs(p.At - at) > 0.001) throw new Exception($"picture {Number(p)} at {p.At}, not {n} at {at}"); n++;
                                int red = px[(h - 1) * w + w / 2], grey = px[w * 10 + 10] & 255; if ((red >> 16 & 255) < 200 || (red & 255) > 60 || grey < 50 || grey > 70) throw new Exception($"colors: {red:X8} at the bottom, {grey} at the top");
                            }
                            if (n != 90) throw new Exception("it ends after " + n);
                        }
                        Look(0); v.Seek(1.2); Look(30); v.Seek(0); Look(0); v.Seek(99); Look(60);   // (past its end: the last picture is still to come)
                    }
                    try { Os.Videos.Open(f + ".none").Dispose(); throw new Exception("a file that is not there opens"); } catch (Exception e) when (!e.Message.EndsWith("opens")) { }
                }
                finally { File.Delete(f); }
            });
            step("Events: a build added is done, a skipped test is skipped", MainUi.CheckEvents);
            step("Delete build: Windows' Recycle Bin takes a small folder, and one it can't take is left whole", () =>
            {
                // (on a thread like the window's: the shell's deletion needs one)
                Exception wrong = null; var t = new System.Threading.Thread(() => { try { Bin(); } catch (Exception e) { wrong = e; } }); t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start(); t.Join(); if (wrong != null) throw new Exception(wrong.Message, wrong);
                void Bin()
                {
                    var dir = BinDeleteChecks.Folder(Path.GetTempPath());
                    try
                    {
                        // the same folder by its network name: a network drive has no bin (that share is there for administrators only)
                        var net = @"\\localhost\" + dir[0] + "$" + dir.Substring(2);
                        if (dir[1] == ':' && Directory.Exists(net)) { var why = RecycleBin.Take(net, out _); if (why == null || !BinDeleteChecks.Whole(dir)) throw new Exception("over the network: " + (why ?? "in the bin")); }
                        if (RecycleBin.Refuses(dir, 8) != null) return;   // (the bin is turned off here)
                        var said = RecycleBin.Take(dir, out var kept); if (said != null || Directory.Exists(dir) || !BinDeleteChecks.Whole(kept)) throw new Exception("not in the bin: " + said + " " + kept);
                        BinDeleteChecks.Clear(kept); File.Delete(Path.Combine(Path.GetDirectoryName(kept), "$I" + Path.GetFileName(kept).Substring(2)));   // (taken out again: the person's bin is left as it was)
                    }
                    finally { BinDeleteChecks.Clear(dir); }
                }
            });
            step("the card in a bug report: Direct3D is asked in a program of its own", () =>
            {
                var said = DirectXSays.Ask().ToList(); if (!said.Any(l => l.Contains("feature level 1") && l.Contains("shader model ") && !l.Contains("shader model ?"))) throw new Exception(string.Join(" | ", said));
                Console.WriteLine(string.Join("\n", said));
            });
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
            step("helper: only a folder that administrators alone can change is safe", () =>
            {
                string Of(string sddl) { var s = new System.Security.AccessControl.DirectorySecurity(); s.SetSecurityDescriptorSddlForm(sddl); return SafeFolder.Wrong(s); }
                if (Of(SafeFolder.Rights) is string bad) throw new Exception("the folder as the Lab makes it: " + bad);
                foreach (var (what, sddl) in new[] { ("a person's folder", "O:S-1-5-21-1-2-3-1001G:BAD:P(A;OICI;FA;;;BA)"), ("everyone may add files", "O:BAG:BAD:P(A;OICI;FA;;;BA)(A;;0x2;;;WD)"), ("a person may do all", "O:BAG:BAD:P(A;OICI;GA;;;S-1-5-21-1-2-3-1001)"), ("users may write", "O:SYG:SYD:(A;OICI;GW;;;BU)"),
                    ("its rights may be changed", "O:BAG:BAD:P(A;OICI;FA;;;BA)(A;OICI;WD;;;BU)"), ("no rights at all, which lets everyone in", "O:BAG:BAD:NO_ACCESS_CONTROL"), ("as Program Files, where a maker keeps what he made", "O:BAG:BAD:P(A;OICI;FA;;;BA)(A;OICIIO;GA;;;CO)") })
                    if (Of(sddl) == null) throw new Exception("taken as safe: " + what);
                var env = new Dictionary<string, string> { ["DOTNET_STARTUP_HOOKS"] = "x", ["CORECLR_PROFILER_PATH"] = "x", ["dotnet_bundle_extract_base_dir"] = "x", ["__COMPAT_LAYER"] = "x", ["PATH"] = "x", ["TEMP"] = "t" }; SafeFolder.Clean(env, @"C:\Windows");
                if (string.Join(",", env.Keys.OrderBy(k => k, StringComparer.Ordinal)) != "PATH,SystemRoot,TEMP,windir" || env["PATH"] != @"C:\Windows\System32;C:\Windows;C:\Windows\System32\Wbem") throw new Exception("settings left: " + string.Join(",", env.Select(x => x.Key + "=" + x.Value)));
                var own = Lab.R("selftest-safe"); Directory.CreateDirectory(own); string said = null; try { SafeFolder.Look(own, true); } catch (SafeFolder.Refused e) { said = e.Message; } finally { Directory.Delete(own); }
                if (said == null || !said.Contains(own)) throw new Exception("a folder in the Lab's own was taken as safe: " + said);
                var left = Lab.R("selftest-left"); Directory.CreateDirectory(left);
                try
                {
                    var started = DateTime.UtcNow.AddHours(-1); if (SafeFolder.Recording(left, started)) throw new Exception("a recording was seen where none was noted");
                    var note = Path.Combine(left, SafeFolder.WprNote); File.WriteAllText(note, "run"); if (!SafeFolder.Recording(left, started)) throw new Exception("a recording left running was not seen");
                    File.SetLastWriteTimeUtc(note, started.AddHours(-1)); if (SafeFolder.Recording(left, started)) throw new Exception("a recording from before the PC started was taken as running");
                }
                finally { Directory.Delete(left, true); }
                if (!Environment.IsPrivilegedProcess) return;   // (only an administrator can make one)
                string at; using (var safe = SafeFolder.Make(Lab.Results))
                {
                    // (what a helper that was ended leaves: its recording is ended, its folder goes)
                    var gone = Path.Combine(Lab.Results, "helper-own-selftest");
                    var rights = new System.Security.AccessControl.DirectorySecurity(); rights.SetSecurityDescriptorSddlForm(SafeFolder.Rights); System.IO.FileSystemAclExtensions.CreateDirectory(rights, gone); File.WriteAllText(Path.Combine(gone, SafeFolder.WprNote), "run");
                    int ended = 0; safe.Sweep(Lab.Results, () => ended++); if (ended != 1 || Directory.Exists(gone)) throw new Exception($"a helper's leftovers: {ended} recordings ended, folder there: {Directory.Exists(gone)}");
                    at = safe.Dir; File.WriteAllText(Path.Combine(at, "a.txt"), "x"); if (!at.StartsWith(Path.GetFullPath(Lab.Results), StringComparison.OrdinalIgnoreCase)) throw new Exception("it is not in the Lab's folder: " + at);
                    try { Directory.Move(at, at + "-moved"); throw new Exception("it could be moved away while it is in use"); } catch (IOException) { }
                }
                if (Directory.Exists(at)) throw new Exception("it is still there afterwards");
            });
            step("portable: the window's libraries and temporary files are in the Lab's folder", () =>
            {
                foreach (ProcessModule m in Process.GetCurrentProcess().Modules) if (m.ModuleName.EndsWith("_cor3.dll", StringComparison.OrdinalIgnoreCase) && !m.FileName.StartsWith(Lab.AppDir, StringComparison.OrdinalIgnoreCase)) throw new Exception("loaded from " + m.FileName);
                if (!Path.GetTempPath().StartsWith(Lab.Data, StringComparison.OrdinalIgnoreCase)) throw new Exception("temporary files go to " + Path.GetTempPath());
            });
            step("overlay: a program's output through the Lab, into a file that stays small", () =>
            {
                string f = Lab.R("selftest-pump.csv"), err = Lab.R("selftest-pump.err");
                try
                {
                    using (var p = LabProc.StartTracked(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c echo names& (for /l %i in (1,1,3000) do @echo row %i)& exit 5", Lab.Results, null, err, to: new LiveFile(f, 8000, 2000)))
                    {
                        for (int i = 0; i < 300 && !p.HasExited; i++) System.Threading.Thread.Sleep(100); if (!p.HasExited) { p.Kill(); throw new Exception("it did not end"); }
                        if (p.ExitCode != 5) throw new Exception("exit code " + p.ExitCode);
                    }
                    var l = File.ReadAllLines(f); if (l[0].Trim() != "names" || l[l.Length - 1].Trim() != "row 3000" || new FileInfo(f).Length > 8000 || l.Length < 100) throw new Exception($"{l.Length} lines, {l[0]} to {l[l.Length - 1]}, {new FileInfo(f).Length} bytes");
                    for (int i = 2; i < l.Length; i++) if (int.Parse(l[i].Substring(4)) != int.Parse(l[i - 1].Substring(4)) + 1) throw new Exception($"after {l[i - 1]} comes {l[i]}");
                    File.Delete(f); if (File.Exists(f)) throw new Exception("the file is still held");
                }
                finally { File.Delete(f); File.Delete(err); }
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
            step("graphics counters read whole are the ones read one by one", () => CheckGpuCounters(null));
            step("the PC's counters read a kind at a time are the ones read one by one", () =>
            {
                // (what holds still for a moment, or nearly: a rate read at two moments is two numbers)
                var kinds = new KindsOfCounters(); kinds.Again(); int told = 0;
                foreach (var (kind, counter, instance) in new[] { ("Processor Information", "Processor Frequency", "_Total"), ("Memory", "Available MBytes", null), ("Memory", "Committed Bytes", null), ("Paging File", "% Usage", "_Total") })
                {
                    double one; try { using (var c = new PerformanceCounter(kind, counter, instance ?? "", true)) one = c.NextValue(); } catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception || e is UnauthorizedAccessException) { continue; }
                    var whole = instance == null ? kinds.Value(kind, counter) : kinds.Value(kind, counter, instance); told++;
                    if (whole == null || Math.Abs(whole.Value - one) > Math.Max(1, one * 0.1)) throw new Exception($"{kind}, {counter}: {whole} instead of {one}");
                }
                if (told == 0) return;   // (no counters on this Windows)
                var loads = new WindowsGameMeter(); loads.CpuLoads(); System.Threading.Thread.Sleep(300); var l = loads.CpuLoads();
                if (l == null || l.Length != Environment.ProcessorCount || l.Any(v => v < 0 || v > 100)) throw new Exception("each CPU's load: " + (l == null ? "none" : string.Join(" ", l)));
                if (kinds.Instances("Processor Information", "% Processor Time").Count(n => !n.Contains("_Total")) < Math.Min(64, Environment.ProcessorCount)) throw new Exception("the CPUs");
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

        // Each counter as the Lab read it until 3.0.2 (one PerformanceCounter each), between two readings of the whole kind: it
        // must lie between what those two say. And the rate of an engine worked out here must be Windows' own. (A PC with no
        // graphics counters, such as GitHub's, has nothing to compare.)
        static void CheckGpuCounters(List<string> log)
        {
            foreach (var (category, counter) in new[] { ("GPU Process Memory", "Dedicated Usage"), ("GPU Process Memory", "Shared Usage"), ("GPU Adapter Memory", "Dedicated Usage"), ("GPU Engine", "Utilization Percentage") })
            {
                string[] names; try { names = new PerformanceCounterCategory(category).GetInstanceNames(); } catch { log?.Add("      no " + category + " on this PC"); continue; }
                var sw = Stopwatch.StartNew(); var before = GpuCounters.Samples(category, counter, n => true); double whole = sw.Elapsed.TotalMilliseconds; sw.Restart();
                if (before == null) throw new Exception(category + " could not be read whole");
                // (the busiest first: those hold something)
                int same = 0, compared = 0; double each = 0; var some = before.OrderByDescending(k => k.Value.RawValue).Take(40).ToList(); if (some.Count == 0) { log?.Add($"      {category}: nothing uses a card"); continue; }
                foreach (var k in some)
                {
                    CounterSample one; sw.Restart(); try { using (var c = new PerformanceCounter(category, counter, k.Key, true)) one = c.NextSample(); } catch (InvalidOperationException) { continue; }   // (its program ended)
                    each += sw.Elapsed.TotalMilliseconds; compared++;
                    if (one.CounterType != k.Value.CounterType) throw new Exception($"{k.Key}: another type of counter");
                    var after = GpuCounters.Samples(category, counter, n => n == k.Key); if (after == null || !after.TryGetValue(k.Key, out var a)) continue;
                    if (one.RawValue >= Math.Min(k.Value.RawValue, a.RawValue) && one.RawValue <= Math.Max(k.Value.RawValue, a.RawValue)) same++;
                    if (a.CounterType == PerformanceCounterType.Timer100Ns && a.TimeStamp100nSec > k.Value.TimeStamp100nSec)
                    {
                        var e = new GpuEngines(); e.Since(new Dictionary<string, CounterSample> { [k.Key] = k.Value }); var got = e.Since(new Dictionary<string, CounterSample> { [k.Key] = a }).Single().Value;
                        double want = 100.0 * (a.RawValue - k.Value.RawValue) / (a.TimeStamp100nSec - k.Value.TimeStamp100nSec);
                        if (Math.Abs(got - want) > 0.5) throw new Exception($"{k.Key}: {got:0.00} % instead of {want:0.00} %");
                    }
                }
                // (memory can go up and down between the two: a few may lie outside)
                if (compared > 0 && same < compared * 0.8) throw new Exception($"{category}, {counter}: only {same} of {compared} are what they are one by one");
                log?.Add($"      {category}, {counter}: {names.Length} at once in {whole:0.0} ms, one by one {(compared > 0 ? each / compared : 0):0.0} ms each; {same} of {compared} the same");
            }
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
            step("graphics counters: what a reading costs", () => CheckGpuCounters(log));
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
