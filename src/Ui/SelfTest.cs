// --selftest: automated self-checks for the Test Lab (see MainWindow.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        // --selftest: everything that can be checked without a person: the window and its dialogs are
        // built, every result on this PC is read, a comparison and the agent's tools are tried. The
        // findings go to Results\Internal\selftest.txt.
        static void RegressionChecks(Action<string, Action> step)
        {
            // The Lab hook's block (hook\SPEC.md): read back as a build lays it out; a half-written one is not read.
            step("hook: parse", () =>
            {
                var s = HookReader.Parse(HookReader.Fake(2, 4 | 1, new HookEntry { Name = "phase 47: ray-traced directional shadows", A = 9.1f, B = 1, C = 9.5f, Kind = HookReader.Phase, Extra = 0 },
                    new HookEntry { Name = "pipelines being made", A = 12, Kind = HookReader.PlotValue }));
                if (s == null || s.Presents != 15 || !s.World || !s.Compiling || s.Menu) throw new Exception("header read wrong");
                var p = s.Phases.Single(); if (Math.Abs(p.A - 9.1f) > 1e-4 || HookSnapshot.Plain(p.Name) != "ray-traced directional shadows") throw new Exception("phase read wrong: " + p.Name + " " + p.A);
                if (s.Plot("pipelines being made") != 12) throw new Exception("plot read wrong");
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
            step("hook: torn read", () => { if (HookReader.Parse(HookReader.Fake(3, 0)) != null) throw new Exception("a block being written was read"); });
            step("overlay: held back by", () =>
            {
                if (OverlayMath.HeldBackBy(33, 10, 30) != "graphics card") throw new Exception("card-bound frame not named");
                if (OverlayMath.HeldBackBy(33, 30, 15) != "CPU") throw new Exception("CPU-bound frame not named");
                if (OverlayMath.HeldBackBy(16.7, 8, 9) != "the frame limit") throw new Exception("capped frame not named");
            });
            step("overlay: live frames (PresentMon's UTF-16 output, read as it grows)", () =>
            {
                var f = Path.Combine(Path.GetTempPath(), "ltl-live-test.csv");
                try
                {
                    File.WriteAllText(f, "Application,TimeInMs,MsBetweenPresents,MsCPUBusy,MsGPUBusy\r\nvodka.exe,100.0,16.5,10.0,12.0\r\nvodka.exe,11", System.Text.Encoding.Unicode);
                    var lf = new LiveFrames(f); var added = new List<LiveFrames.F>(); lf.Update(added);
                    if (added.Count != 1 || added[0].Ms != 16.5 || added[0].Gpu != 12.0) throw new Exception("first part: " + added.Count + " frames");
                    File.AppendAllText(f, "6.5,17.0,9.0,11.0\r\n", System.Text.Encoding.Unicode);
                    added.Clear(); lf.Update(added);
                    if (added.Count != 1 || added[0].T != 116.5 || added[0].Ms != 17.0) throw new Exception("the line written in two parts: " + added.Count + " frames");
                }
                finally { try { File.Delete(f); } catch { } }
            });
            step("card names: the same rows in every build", () =>
            {
                if (CardNames.Phase("phase 25: cascade shadows 2") != "Cascade shadows 2") throw new Exception("a known pass");
                if (CardNames.LearnKey("draws 1712x960, 6 targets and depth", 1712, 960) != "draws the render size, 6 targets and depth"
                    || CardNames.LearnKey("draws 1280x720, depth only", 2560, 1440) != "draws 1/2 of the render size, depth only"
                    || CardNames.LearnKey("draws 1024x4096, depth only", 1712, 960) != "draws tall 4:1, depth only"
                    || CardNames.LearnKey("draws 1280x5120, depth only", 2560, 1440) != "draws tall 4:1, depth only") throw new Exception("learned names by share of the render size");
                if (CardNames.RenderSize(new[] { new KeyValuePair<string, double>("draws 2560x1440, 6 targets and depth", 1), new KeyValuePair<string, double>("draws 3840x2160, 1 target", 9) }) != (2560, 1440)) throw new Exception("the render size");
                if (CardNames.Phase("phase 91: something new") != "Something new" || CardNames.Phase("phase 92") != "Game pass 92") throw new Exception("an unknown pass");
                if (CardNames.Tag("layer: DLSS Ray Reconstruction") != "Ray reconstruction" || CardNames.Tag("layer: upscaler (FSR)") != "Upscaler") throw new Exception("tag by words");
                if (CardNames.Tag("layer: Frame generation: XeFG copies") != "Frame generation") throw new Exception("a tag the build gave");
                if (CardNames.Tag("draws 1712x960, 6 targets and depth") != null) throw new Exception("the game's work tagged");
                if (CardNames.Shape(1024, 4096, 0, true, 1712, 960) != "Probably shadow maps") throw new Exception("shadow atlas");
                if (CardNames.Shape(1712, 960, 6, true, 1712, 960) != "Probably the scene's g-buffer") throw new Exception("g-buffer");
                if (!CardNames.Work("draws 1712x960, 6 targets and depth").StartsWith("Probably")) throw new Exception("a guess not said as one");
                var e = new List<HookEntry>
                {
                    new HookEntry { Name = "phase 35: g-buffer", A = 4, Kind = HookReader.Phase },
                    new HookEntry { Name = "phase 22: cascade shadows", A = 2, Kind = HookReader.Phase },
                    new HookEntry { Name = "draws 1712x960, 6 targets and depth", A = 3, Kind = HookReader.Work, Extra = 0 },
                    new HookEntry { Name = "layer: DLSS Ray Reconstruction", A = 3, Kind = HookReader.Work, Extra = 0xFFFF },
                    new HookEntry { Name = "layer: DLSS upscale", A = 1, Kind = HookReader.Work, Extra = 0xFFFF },
                };
                var rows = CardNames.Breakdown(e, 12);
                if (rows[0].Name != "G-buffer" || rows[0].Top == null) throw new Exception("pass first, with its heaviest work: " + rows[0].Name);
                if (!rows.Any(r => r.Name == "Ray reconstruction" && r.Kind == "tag")) throw new Exception("RR by its tag");
                var other = rows.FirstOrDefault(r => r.Kind == "other"); if (other == null || Math.Abs(other.Ms - 2) > 0.01) throw new Exception("rows do not add up to the card's time");
            });
            step("overlay: stutter cause", () =>
            {
                if (OverlayMath.StutterCause(true, false, 0.5, 40, 10) != "shader compile") throw new Exception("compile");
                if (OverlayMath.StutterCause(false, false, 0.98, 40, 10) != "video memory full") throw new Exception("vram");
                if (OverlayMath.StutterCause(false, false, 0.5, 40, 10) != "CPU stall") throw new Exception("cpu");
                if (OverlayMath.StutterCause(false, true, 0.5, 40, 10) != "loading") throw new Exception("loading");
            });
            step("hook: averages", () =>
            {
                var a = HookReader.Parse(HookReader.Fake(2, 4, new HookEntry { Name = "phase 22: cascade shadows", A = 2, B = 1, C = 3, Kind = HookReader.Phase }));
                var b = HookReader.Parse(HookReader.Fake(4, 4, new HookEntry { Name = "phase 22: cascade shadows", A = 4, B = 1, C = 5, Kind = HookReader.Phase }));
                var sum = HookRecord.Summarize(new[] { a, b }); var p = sum.Phases.Single();
                if (Math.Abs(p.Ms - 3) > 1e-6 || p.Longest != 5 || Math.Abs(sum.Seconds - 0.5) > 1e-6) throw new Exception($"averages wrong: {p.Ms} {p.Longest} {sum.Seconds}");
            });
            step("hook: no block", () => { if (HookReader.Open(System.Diagnostics.Process.GetCurrentProcess().Id) != null) throw new Exception("found a block that is not there"); });

            // Every saved bug report (tests\reports): its asked settings and proof lines through the settings check.
            step("saved bug reports", () =>
            {
                var asm = typeof(MainUi).Assembly; var bad = new List<string>(); int n = 0;
                foreach (var name in asm.GetManifestResourceNames().Where(x => x.StartsWith("Ltl.report.")))
                {
                    string text; using (var rd = new StreamReader(asm.GetManifestResourceStream(name))) text = rd.ReadToEnd();
                    var c = Json.Parse(text); n++;
                    var r = SettingsCheck.Run((Json.S(c, "asked") ?? "").Split(',').Select(x => x.Trim()), Json.L(c, "proof").Select(x => x as string).ToList());
                    if (Json.At(c, "expect") is Dictionary<string, object> want)
                        foreach (var kv in want)
                        {
                            var item = r.Items.FirstOrDefault(i => i.Name == kv.Key); bool? got = item?.Ok, exp = kv.Value as bool?;
                            if (got != exp) bad.Add($"{name}: {kv.Key} should say {(exp == null ? "can't tell" : exp.Value ? "took effect" : "not in effect")}, the check says {(got == null ? "can't tell" : got.Value ? "took effect" : "not in effect")} ({item?.Said})");
                        }
                    var said = Json.S(c, "expect_said"); if (said != null && !r.Items.Any(i => (i.Said ?? "").Contains(said))) bad.Add($"{name}: no reading says \"{said}\"");
                }
                if (n == 0) throw new Exception("no saved reports were built in");
                if (bad.Count > 0) throw new Exception(string.Join("; ", bad));
            });
            step("bug report cap: automatic only", () =>
            {
                Directory.CreateDirectory(BugReport.Sent);
                for (int i = 0; i < BugReport.MaxPerDay; i++) File.WriteAllText(Path.Combine(BugReport.Sent, $"settings-cap{i}.json"), "{}");
                File.WriteAllText(Path.Combine(BugReport.Sent, "user-cap.json"), "{}");
                try
                {
                    if (BugReport.SentToday() != BugReport.MaxPerDay) throw new Exception($"sent today counts {BugReport.SentToday()}, not the {BugReport.MaxPerDay} automatic ones");
                    if (!BugReport.Capped(Path.Combine(BugReport.Outbox, "crash-x.json"))) throw new Exception("an automatic report past the cap was not held");
                    if (BugReport.Capped(Path.Combine(BugReport.Outbox, "user-x.json"))) throw new Exception("a bug-button report was held by the cap");
                }
                finally { foreach (var f in Directory.GetFiles(BugReport.Sent, "*cap*.json")) File.Delete(f); }
            });
            step("bug report scrubber", () =>
            {
                var s = BugReport.Scrub(@"E:\Games\GTA 6\Leonida Test Lab\Data\My save\7952987A\settings.ini, C:\Users\maxp\AppData\x\_nvngx.dll on DESKTOP-ABC at 192.168.1.20 mac 00:1A:2B:3C:4D:5E maxp@example.com \\server\share\x S-1-5-21-1-2-3 driver 32.0.15.6614 at 05:08:26 maxp", "maxp", "DESKTOP-ABC");
                foreach (var w in new[] { "Games", "Leonida", "My save", "7952987A", "AppData", "maxp", "DESKTOP-ABC", "192.168", "00:1A", "example.com", "server", "S-1-5" }) if (s.Contains(w)) throw new Exception($"left \"{w}\" in: {s}");
                if (!s.Contains("<path>\\_nvngx.dll") || !s.Contains("32.0.15.6614") || !s.Contains("05:08:26")) throw new Exception("scrubbed too much: " + s);
                if (BugReport.Fingerprint("2.0.8", "DLSS mode", "a-1.0") != BugReport.Fingerprint("2.0.8", "DLSS mode", "a-1.0") || BugReport.Fingerprint("2.0.8", "DLSS mode", "a-1.0") == BugReport.Fingerprint("2.0.9", "DLSS mode", "a-1.0")) throw new Exception("fingerprint");
                var issues = BugReport.Parse("[{\"number\":7,\"title\":\"[auto] bandaid-0.0.4: DLSS mode\",\"state\":\"open\",\"body\":\"fingerprint: x\",\"labels\":[{\"name\":\"auto-report\"},{\"name\":\"build-bug\"}]},{\"number\":8,\"title\":\"[auto] vodka-0.7.1: crash\",\"state\":\"closed\",\"body\":\"\",\"labels\":[{\"name\":\"fixed-in-2.0.9\"}]}]");
                if (BugReport.BuildBug("bandaid-0.0.4", issues)?.Number != 7 || BugReport.BuildBug("bandaid-0.0.40", issues) != null || BugReport.BuildBug("vodka-0.7.1", issues) != null || issues[1].FixedIn != "2.0.9") throw new Exception("issues");
                // the person's own bug or request: scrubbed too, its own fingerprint every time, never merged
                var logs = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("Lab events", @"started E:\Games\GTA 6\Builds\x\victory.exe for maxp") };
                var u1 = BugReport.MakeUser(true, "Play does nothing", @"Clicked Play, see C:\Users\maxp\x.txt", "a-1.0", null, logs); var u2 = BugReport.MakeUser(false, "Play does nothing", "x", "a-1.0", null, logs);
                var ut = Json.Write(u1); foreach (var w in new[] { "Games", "Users" }) if (ut.Contains(w)) throw new Exception($"user report left \"{w}\": " + ut);
                if (Json.S(u1, "kind") != "user-bug" || Json.S(u2, "kind") != "user-request" || Json.S(u1, "fingerprint") == Json.S(u2, "fingerprint") || Json.L(u1, "logs").Count != 1) throw new Exception("user report: " + ut);
            });
            step("anonymous stats", () =>
            {
                var k = Stats.Knobs(new[] { @"VICTORY_GAME_DIR=E:\Games\GTA 6", "VICTORY_UPSCALER_MODE=quality", "LARP_FRAME_RATE=60", "VICTORY_RT=1", "VICTORY_DLSS_PRESET=" + new string('x', 40), "VICTORY_PLAYER_NAME=maxp" });
                if (k.Count != 3 || (string)k["set VICTORY_UPSCALER_MODE"] != "quality" || (string)k["set LARP_FRAME_RATE"] != "60" || (string)k["set VICTORY_RT"] != "1") throw new Exception("settings: " + Json.Write(k, false));
                var c = Stats.StutterCauses(new[] { "stutter: 841 ms (usually 35): 16 shaders built (0.0 s across threads), 134 MB video memory made, submit took 18 ms", "stutter: 87 ms (usually 16): present took 72 ms", "stutter: 60 ms (usually 16): nothing on the card's side: the game's own CPU work", "crash: x" });
                if ((int)c["stutters"] != 3 || (int)c["stutters shaders"] != 1 || (int)c["stutters video memory"] != 1 || (int)c["stutters present"] != 1 || (int)c["stutters CPU"] != 1) throw new Exception("stutters: " + Json.Write(c, false));
                if (Stats.Same(@"the game froze (312 s) at 0x7FF6 in C:\Users\maxp\x") != @"the game froze (# s) at # in <path>") throw new Exception("same: " + Stats.Same(@"the game froze (312 s) at 0x7FF6 in C:\Users\maxp\x"));
                var e = Json.Write(Stats.Make("lab", "a-1.0", new Dictionary<string, object> { ["what"] = @"C:\Users\maxp\x.txt" }));
                if (e.Contains("Users") || !e.Contains("\"lab_id\"")) throw new Exception("event: " + e);
            });
            // A Play session's record (no game): its folder, the check, a crash record for an abnormal end, 5 kept per build.
            step("play session record", () =>
            {
                var dir = Lab.R("selftest-play-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    string log = null;
                    for (int i = 0; i < 7; i++)
                    {
                        log = Path.Combine(dir, $"demo-1.0-2026121{i}-120000.log");
                        File.WriteAllLines(log, new[] { "Play: demo-1.0", "Program: x", "Settings: VICTORY_UPSCALER_MODE=quality", "", "INFO dlss: feature made render=1485x835 output=2560x1440" });
                        PlayRecord.Save("demo-1.0", log, new[] { "VICTORY_UPSCALER_MODE=quality" }, DateTime.Now, 60, i == 6 ? unchecked((int)0xC0000005) : 0, "ended", null, null, null, -1);
                    }
                    var rec = PlayRecord.DirOf(log);
                    var check = Json.Parse(U.Read(Path.Combine(rec, "settings-check.json")));
                    if (Json.B(check, "ok", true) || !U.Read(Path.Combine(rec, "settings-check.json")).Contains("mode balanced")) throw new Exception("the Balanced session passed as Quality");
                    if (!File.Exists(Path.Combine(rec, "crash.txt")) || !File.Exists(Path.Combine(rec, "session.json")) || U.Read(Path.Combine(rec, "settings.txt")).Trim() != "VICTORY_UPSCALER_MODE=quality") throw new Exception("record incomplete");
                    if (Directory.GetFiles(dir, "*.log").Length != PlayRecord.Keep || Directory.GetDirectories(dir).Length != PlayRecord.Keep) throw new Exception("not 5 kept");
                }
                finally { Directory.Delete(dir, true); }
            });
            Report4Checks.Run(step);
            Report12Checks.Run(step);   // (GitHub issues #12-#15: crash reports from 2.0.9)   // (GitHub issue #4: blank crash report)
            Report17Checks.Run(step);   // (GitHub issue #17: the comparison export's middle run and winner)
            step("start-up self-test", () => { var r = StartupCheck.Run(); if (!r.StartsWith("ok ")) throw new Exception(r); });
            // Intel cards: XeSS in the settings check, Intel's shader cache, its runtimes and its card readings (from a made-up block)
            step("intel: xess, cache, readings", () =>
            {
                var vodka = new[] { "dlss           XeSS not there: Could not find libxess.dll beside vodka.exe", "dlss           frame generation by DLSS not there: no streamline", "INFO dlss: upscaler: made render=1706x960 output=2560x1440 ray_reconstruction=true" };
                var r = SettingsCheck.Run(new[] { "LARP_UPSCALER=dlss-rr", "LARP_UPSCALER_SCALE=0.6667" }, vodka);
                if (r.Ok != true || r.Upscaler?.NoDlss != null || r.Upscaler?.NoXess == null || r.Upscaler?.Kind != "dlss") throw new Exception("DLSS run with XeSS missing: " + r.Why);
                r = SettingsCheck.Run(new[] { "LARP_UPSCALER=xess" }, vodka);
                if (r.Items.First(i => i.Name == "Upscaler / RR").Ok != false) throw new Exception("XeSS asked, log says not there, yet not failed: " + r.Why);
                var xess = new[] { "dlss           XeSS 3.0.2: made render=1706x960 output=2560x1440" };
                r = SettingsCheck.Run(new[] { "LARP_UPSCALER=xess", "LARP_UPSCALER_SCALE=0.6667" }, xess);
                if (r.Ok != true || r.Upscaler?.Kind != "xess" || r.Upscaler?.Mode != "quality") throw new Exception("XeSS Quality run not confirmed: " + r.Why);
                r = SettingsCheck.Run(new[] { "LARP_UPSCALER=dlss" }, xess);
                if (r.Items.First(i => i.Name == "Upscaler / RR").Ok != false) throw new Exception("a XeSS picture passed as DLSS");
                if (Runtimes.ComponentsFor(new Card { Vendor = "intel" }) != "D3D12,XeSS,SDL3") throw new Exception("intel components");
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
            step("camera-flight files", () =>
            {
                var name = "selftest-route-" + Guid.NewGuid().ToString("N");
                var own = Path.Combine(RouteBench.Own, name + ".txt"); var shipped = Path.Combine(RouteBench.Shipped, name + ".txt");
                try
                {
                    Directory.CreateDirectory(RouteBench.Shipped); File.WriteAllText(shipped, "shipped");
                    if (RouteBench.Route(name) != shipped) throw new Exception("A route that comes with the Test Lab was not found.");
                    Directory.CreateDirectory(RouteBench.Own); File.WriteAllText(own, "own");
                    if (RouteBench.Route(name) != own) throw new Exception("A route of this PC's own did not win over the shipped one.");
                    File.Delete(own); File.Delete(shipped);
                    if (RouteBench.Route(name) != own) throw new Exception("A missing route is not named in Tools.");
                }
                finally { File.Delete(own); File.Delete(shipped); }
            });
            step("NVIDIA shader-heap profile", () =>
            {
                byte[] B(string s) => System.Text.Encoding.ASCII.GetBytes("MZ..." + s + "...");
                if (NvHeap.KindOf(B("Larp (shader heap)..nv-profile")) != NvHeap.Kind.Size) throw new Exception("Popstar-style program not told.");
                if (NvHeap.KindOf(B(@"nv-profile..crates\larp-gpu\src\nvprofile.rs")) != NvHeap.Kind.Bit) throw new Exception("VODKA-style program not told.");
                if (NvHeap.KindOf(B("victory.exe")) != NvHeap.Kind.None) throw new Exception("A program without the setting was given one.");
                if (NvHeap.Wanted(NvHeap.Kind.Size, null) || NvHeap.Wanted(NvHeap.Kind.Size, 0x40000000) || !NvHeap.Wanted(NvHeap.Kind.Size, 0x80000000))
                    throw new Exception("Heap size check wrong.");
                if (NvHeap.Wanted(NvHeap.Kind.Bit, 0x80000000) || !NvHeap.Wanted(NvHeap.Kind.Bit, 0x40000000))
                    throw new Exception("Heap bit check wrong.");
                if (NvHeap.Target(NvHeap.Kind.Bit, 0x12) != 0x40000012 || NvHeap.Target(NvHeap.Kind.Size, 0x40000000) != 0x80000000)
                    throw new Exception("Value written wrong.");
                // real lines from runs of 16 Dec 2026 (Popstar, VODKA 0.7.6) and a run that had the setting
                if (!NvHeap.LogSaysMissing("2026-12-15T21:00:00Z INFO larp_hle::settings: nvidia         shader heap: 512 MiB, the driver's default (`larp nv-profile` raises it)")
                    || !NvHeap.LogSaysMissing("WARN larp_gpu::nvprofile: NVIDIA driver profile: the shader heap setting is not set, and writing it needs administrator rights: run `larp nvprofile` as administrator once setting=0x001abc0f bit=0x40000000 why=\"NvAPI_DRS_SetSetting: status -137\"")
                    || NvHeap.LogSaysMissing("nvidia         shader heap: 2048 MiB, from the driver profile"))
                    throw new Exception("Game-log warning not told.");
            });
            step("PIX capture completion", () =>
            {
                var label = "selftest-pix-" + Guid.NewGuid().ToString("N");
                var file = Lab.R(label + ".wpix");
                var done = Lab.R(label + "-pix.done");
                try
                {
                    File.WriteAllText(file, "partial");
                    if (Report.HasPixCapture(label) || !Report.HasPixCapture(label, legacy: true))
                        throw new Exception("Legacy artifact handling changed.");
                    U.Write(done, "started");
                    if (Report.PixProcessFinished(label) || Report.Captures(label).ContainsKey("pix"))
                        throw new Exception("In-progress PIX capture reported as saved.");
                    U.Write(done, "Capture process exited with code 1");
                    if (!Report.PixProcessFinished(label) || Report.Captures(label).ContainsKey("pix"))
                        throw new Exception("Failed PIX capture reported as saved.");
                    U.Write(done, "done");
                    if (!Report.Captures(label).ContainsKey("pix"))
                        throw new Exception("Successful PIX capture missing.");
                    File.WriteAllText(file, "");
                    if (Report.Captures(label).ContainsKey("pix"))
                        throw new Exception("Empty PIX capture reported as saved.");
                }
                finally { File.Delete(file); File.Delete(done); }
            });
            step("launcher names: play as a word", () =>
            {
                if (!Runner.IsPlayName("Play") || !Runner.IsPlayName("play-x") || !Runner.IsPlayName("Play Series S") ||
                    !Runner.IsPlayName("ltl_play") || Runner.IsPlayName("display") || Runner.IsPlayName("replay"))
                    throw new Exception("A helper such as display.ps1 is taken for a play file.");
            });
            step("optional WPR CSV", () =>
            {
                if (Runner.WprStopArguments("test", false)[2] != "etl-only" ||
                    Runner.WprStopArguments("test", true)[2] != "csv")
                    throw new Exception("WPR export options were not separated.");
                var defaults = BenchmarkPreset.WithDefaults(new[] { "WPR=CPU" }, true);
                if (U.Key(defaults, "WPR_CSV") != "0" ||
                    BenchmarkPreset.Parse("WPR=CPU\nWPR_CSV=1").Count != 2)
                    throw new Exception("Preset did not retain the optional export.");
                var lines = new[] { "test", "REPO=" + Lab.Root, "WPR_CSV=2" };
                if (!QueueCheck.Problems(lines).Any(x => x.Contains("WPR_CSV=2")))
                    throw new Exception("Invalid WPR export flag accepted.");
            });
            step("benchmark preset round trip", () =>
            {
                var name = "selftest-" + Guid.NewGuid().ToString("N").Substring(0, 12);
                var route = Lab.R(name + "-route.txt");
                var script = Lab.R(name + "-input.txt");
                try
                {
                    File.WriteAllText(route, "route example");
                    File.WriteAllText(script, "4s press a");
                    var saved = BenchmarkPreset.Save(name, "series-s", new[]
                    {
                        "ROUTE=" + route, "INPUT_SCRIPT=" + script, "TIMED=44", "PIX=1", "WPR=CPU", "LARP_RESOLUTION=1920x1080"
                    }, Lab.Root);
                    File.WriteAllText(route, "changed");
                    File.WriteAllText(script, "changed");
                    var parsed = BenchmarkPreset.Load(name);
                    if (parsed.Mode != "series-s" || !parsed.Settings.SequenceEqual(saved.Settings) ||
                        !parsed.Settings.Contains("TIMED=44") || !parsed.Settings.Contains("PIX=1") ||
                        !parsed.Settings.Contains("WPR=CPU") || U.Read(U.Key(parsed.Settings, "ROUTE")) != "route example" ||
                        U.Read(U.Key(parsed.Settings, "INPUT_SCRIPT")) != "4s press a")
                        throw new Exception("Preset changed after its source files changed.");
                    try { BenchmarkPreset.Parse("REPO=bad"); throw new Exception("Build override accepted."); }
                    catch (InvalidDataException) { }
                }
                finally
                {
                    File.Delete(route);
                    File.Delete(script);
                    var path = Path.Combine(Lab.Data, "Benchmark presets", name + ".json");
                    if (File.Exists(path)) File.Delete(path);
                }
            });
            step("static deck input", () =>
            {
                var script = Runner.MenuInputScript();
                if (!Runner.UsesMenuInput("deck", false) || !Runner.UsesMenuInput(null, false) ||
                    Runner.UsesMenuInput("world:30", false) ||
                    script.Split('\n').Where(l => !l.StartsWith("#") && !string.IsNullOrWhiteSpace(l))
                        .Any(l => !Regex.IsMatch(l.Trim(), @"^\d+s press a$")))
                    throw new Exception("Deck input can move the camera.");
            });
            step("versioned run result", () =>
            {
                var input = new Dictionary<string, object>
                {
                    ["result_schema"] = 1, ["label"] = "example-r1", ["console"] = "Series S",
                    ["counted"] = false, ["method"] = "RouteBench", ["result"] = "excluded",
                    ["frames"] = new Dictionary<string, object> { ["fps_median"] = 31.25, ["fps_1pct_low"] = 19.2 }
                };
                var result = SavedResult.FromReport(Json.Parse(Json.Write(input)));
                if (result.Label != "example-r1" || result.Mode != "S" || result.Counted ||
                    result.Method != "RouteBench" || result.Fps != 31.25 || result.Low != 19.2)
                    throw new Exception("Saved eligibility or timing was lost.");
            });
            step("run lifecycle journal", () =>
            {
                var run = RunLifetime.Open("selftest-life-" + Guid.NewGuid().ToString("N"));
                try
                {
                    run.Advance(RunLifetime.Phase.Prepare);
                    U.Write(run.Tools, "100 200");
                    run.Advance(RunLifetime.Phase.Capture);
                    run.Retire();
                    if (U.Read(run.Tools) != "100 200" || U.Read(Path.Combine(run.Folder, "phase.txt")) != "Capture")
                        throw new Exception("Phase transition lost the owned process record.");
                    File.Delete(run.Tools);
                    run.Retire();
                    if (Directory.Exists(run.Folder)) throw new Exception("Completed run journal was left behind.");
                }
                finally
                {
                    if (File.Exists(run.Tools)) File.Delete(run.Tools);
                    run.Retire();
                }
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
            step("benchmark preflight", () =>
            {
                var missing = Path.Combine(Lab.Root, Guid.NewGuid().ToString("N"));
                var p = Runner.CheckBenchmark(new[] { "smoke-r1", "REPO=" + missing, "ROUTE=" + missing });
                if (p.Ready || !p.Errors.Any(x => x.Contains("Route file")) || !p.Errors.Any(x => x.Contains("build folder")))
                    throw new Exception("Missing benchmark inputs accepted.");
                if (!Runner.CheckBenchmark(new[] { "prep", "REPO=" + missing, "PREPARE=1" }).Ready)
                    throw new Exception("Benchmark-only prerequisites also blocked preparation.");
            });
            step("diagnostic bundle", () =>
            {
                var input = "C:\\Users\\Someone\\secret.txt\r\nURL=https://example.test/full\r\nTOKEN=abcdef\r\nfps=42";
                var cleaned = DiagnosticBundle.Redact(input);
                if (cleaned.Contains("Someone") || cleaned.Contains("example.test") || cleaned.Contains("abcdef") || !cleaned.Contains("fps=42"))
                    throw new Exception("Diagnostic filtering changed the wrong lines.");
                string path = Lab.R("selftest-bundle-" + Guid.NewGuid().ToString("N") + ".zip");
                try
                {
                    DiagnosticBundle.Write(path, new Dictionary<string, string> { ["status.txt"] = cleaned });
                    using (var zip = System.IO.Compression.ZipFile.OpenRead(path))
                    using (var reader = new StreamReader(zip.GetEntry("status.txt").Open()))
                        if (reader.ReadToEnd() != cleaned) throw new Exception("Bundle differs from preview.");
                }
                finally { File.Delete(path); }
            });
            step("baseline regression watch", () =>
            {
                List<object> runs = new List<object>();
                for (int i = 1; i <= 3; i++)
                foreach (var setup in new[] { "base", "candidate" })
                    runs.Add(new Dictionary<string, object>
                    {
                        ["label"] = setup + "-r" + i, ["counted"] = true, ["console"] = "Series X", ["method"] = "PresentMon",
                        ["measurement"] = new Dictionary<string, object> { ["key"] = "deck" },
                        ["frames"] = new Dictionary<string, object> { ["fps_median"] = (setup == "base" ? 50 : 35) + i }
                    });
                if (!BaselineWatch.Check("base", "candidate", source: runs).StartsWith("Regression detected."))
                    throw new Exception("Matched regression missed.");
                var changed = (Dictionary<string, object>)runs[0];
                changed["extra_settings"] = new object[] { "VICTORY_RENDER_SCALE=0.5" };
                if (BaselineWatch.Check("base", "candidate", source: runs).StartsWith("Regression detected."))
                    throw new Exception("Mismatched sample caused a regression alert.");
            });
            Report5Checks.Run(step);   // (GitHub issue #5: A/B summary)
            Report18Checks.Run(step);   // (GitHub issue #18: the guard and ab_summary compare only like with like)
            step("integrity and confidence", () =>
            {
                var good = Enumerable.Repeat(20.0, 1500).ToArray();
                if (RunQuality.Check(good, 30, false, null) != null || RunQuality.Check(good, 60, false, null) == null ||
                    RunQuality.Check(new[] { double.NaN }, 30, true, null) == null ||
                    RunQuality.Check(null, 0, false, new RouteResult { Frames = 80, Average = 100, Low = 20, Seconds = 30 }) == null)
                    throw new Exception("Invalid timing accepted or full capture rejected");
                var a = new[] { 30.0, 31, 29, 30 };
                RunQuality.Verdict(a, new[] { 60.0 }, out var real);
                if (real) throw new Exception("One repeat considered conclusive");
                RunQuality.Verdict(a, a, out real);
                if (real) throw new Exception("Identical samples considered different");
                RunQuality.Verdict(a, new[] { 50.0, 51, 49, 50 }, out real);
                if (!real) throw new Exception("Large repeated difference missed");
            });
            step("settings migration", () =>
            {
                var lines = new List<string> { "# custom", "TimedSeconds=37", "TimedSeconds=90", "BusyCheck=no",
                    "DefaultRuns=99", "ArchiveDays=-1", "FutureThing=preserve" };
                Lab.Normalize(lines);
                var once = lines.ToArray();
                Lab.Normalize(lines);
                if (!once.SequenceEqual(lines) || !lines.Contains("TimedSeconds=37") || lines.Contains("TimedSeconds=90") ||
                    !lines.Contains("DefaultRuns=5") || !lines.Contains("ArchiveDays=1") || !lines.Contains("BusyCheck=1") ||
                    !lines.Contains("FutureThing=preserve") || !lines.Contains("# custom")) throw new Exception("Migration changed valid data");
            });
            step("pending export checkpoint", () =>
            {
                var label = "selftest-recovery-" + Guid.NewGuid().ToString("N");
                var path = Lab.R(label + "-pending-export.json");
                var facts = new RunFacts { Label = label, Lines = new[] { label }, Started = DateTime.Now,
                    Result = "done", SummaryRow = label + ",time", Measurement = new Measurement { Trigger = "deck", ScriptHash = "", RouteHash = "", Seconds = 37 } };
                try
                {
                    RunRecovery.Save(facts);
                    var saved = RunRecovery.Read(path);
                    if (!RunRecovery.Completed(label, Lab.R("summary.csv")) || saved.Measurement.Key != facts.Measurement.Key ||
                        saved.SummaryRow != facts.SummaryRow || saved.Result != "done") throw new Exception("Recovery lost run data");
                }
                finally { File.Delete(path); }
            });
            step("archive retention", () =>
            {
                var root = Lab.R("selftest-storage-" + Guid.NewGuid().ToString("N"));
                var build = Path.Combine(root, "sample");
                var history = Path.Combine(build, ".ltl-export");
                var backup = Path.Combine(history, "run.previous-" + Guid.NewGuid().ToString("N"));
                try
                {
                    U.Write(Path.Combine(build, "run", "run.json"), "{}");
                    U.Write(Path.Combine(backup, "run.json"), "{}");
                    U.Write(Path.Combine(history, "run.previous", "run.json"), "{}");
                    if (Storage.Expired(root, DateTime.UtcNow.AddDays(-30)).Any()) throw new Exception("Recent backup selected");
                    Directory.SetLastWriteTimeUtc(backup, DateTime.UtcNow.AddDays(-31));
                    if (Storage.Expired(root, DateTime.UtcNow.AddDays(-30)).Single() != backup) throw new Exception("Old backup missed");
                    U.Write(Path.Combine(backup, "note.txt"), "keep");
                    if (Storage.Expired(root, DateTime.UtcNow.AddDays(1)).Any()) throw new Exception("Protected backup selected");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            step("staged file ownership", () =>
            {
                var dir = Lab.R("selftest-stage-" + Guid.NewGuid().ToString("N"));
                var src = Path.Combine(dir, "source");
                var dst = Path.Combine(dir, "copy");
                var journal = Path.Combine(dir, "journal");
                try
                {
                    U.Write(src, "ours");
                    StagedFile.Copy(src, dst, journal);
                    var record = File.ReadAllLines(journal).Single();
                    U.Write(dst, "user");
                    if (StagedFile.Remove(record) || U.Read(dst) != "user") throw new Exception("Same-size replacement removed");
                    try { StagedFile.Copy(src, dst, journal); throw new Exception("Existing file overwritten"); }
                    catch (IOException) { }
                    File.Delete(dst);
                    StagedFile.Copy(src, dst, journal);
                    if (!StagedFile.Remove(record) || File.Exists(dst)) throw new Exception("Owned file remains");
                    try { StagedFile.Copy(src, dst, dir); throw new Exception("Unrecorded file staged"); }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                    if (File.Exists(dst)) throw new Exception("Unrecorded file left behind");
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
            step("cleanup snapshot", () =>
            {
                var dir = Lab.R("selftest-clean-" + Guid.NewGuid().ToString("N"));
                var file = Path.Combine(dir, "nested", "file.txt");
                try
                {
                    U.Write(file, "test");
                    var plan = new CleanupPlan(dir, true);
                    U.Write(Path.Combine(dir, "new.txt"), "new");
                    try { plan.Delete(); throw new Exception("New file ignored"); } catch (IOException) { }
                    if (!File.Exists(file)) throw new Exception("Partial cleanup after a folder change");
                    plan = new CleanupPlan(dir, true);
                    U.Write(file, "new content");
                    try { plan.Delete(); throw new Exception("Changed file removed"); } catch (IOException) { }
                    new CleanupPlan(dir, true).Delete();
                    if (Directory.Exists(dir)) throw new Exception("Clean folder remains");
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
            step("report replacement and recovery", () =>
            {
                var root = Lab.R("selftest-export-" + Guid.NewGuid().ToString("N"));
                var dir = Path.Combine(root, "example", "run");
                var note = Path.Combine(dir, "note.txt");
                var report = Path.Combine(dir, "run.md");
                try
                {
                    U.Write(note, "keep me");
                    U.Write(report, "old");
                    try { RunExport.Replace(dir, "example", stage => { throw new IOException("simulated"); }); }
                    catch (IOException) { }
                    if (U.Read(report) != "old") throw new Exception("Old report lost");
                    Action<string> write = stage =>
                    {
                        U.Write(Path.Combine(stage, "run.json"), "{\"label\":\"example\"}");
                        U.Write(Path.Combine(stage, "run.md"), "new");
                    };
                    try { RunExport.Replace(dir, "example", stage => { write(stage); U.Write(note, "edited"); }); }
                    catch (IOException) { }
                    if (U.Read(note) != "edited" || U.Read(report) != "old") throw new Exception("Note edit lost");
                    RunExport.Replace(dir, "example", write);
                    Directory.Move(dir, Path.Combine(root, "example", ".ltl-export", "run.previous"));
                    RunExport.RecoverPending(root);
                    if (U.Read(note) != "edited" || U.Read(report) != "new") throw new Exception("Recovery failed");
                    RunExport.WriteIndex(report, "updated");
                    if (U.Read(report) != "updated") throw new Exception("Index replacement failed");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            step("cleanup boundaries", () =>
            {
                if (!CompilerTool("Rust") || !CompilerTool("Microsoft C++ libraries") ||
                    new[] { "RouteBench", "PIX", "PresentMon", "Downloads" }.Any(CompilerTool))
                    throw new Exception("Compiler cleanup targets changed");
                if (!CleanupBuild("old", "latest") || CleanupBuild("old", "") ||
                    new[] { "Latest", "POPSTAR-RR", "vodka-0.7.3", "_port-src" }.Any(b => CleanupBuild(b, "latest")))
                    throw new Exception("Protected build in cleanup");
                if (!Runner.BeginCleanup()) throw new Exception("Idle cleanup blocked");
                try
                {
                    if (Runner.GameHold() == null || Runner.BeginCleanup()) throw new Exception("Cleanup failed to reserve the runner");
                }
                finally { Runner.Cleaning = false; }
            });
            Report7Checks.Run(step);   // (GitHub issue #7: time alignment)
            Report19Checks.Run(step);   // (GitHub issue #19: seconds, freezes and files without times)
            Report27Checks.Run(step);   // (GitHub issue #27: exact seconds from microsecond times)
            step("measurement fingerprints", () =>
            {
                var dir = Lab.R("selftest-input-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    var env = new Dictionary<string, string> { ["LARP_INPUT_SCRIPT"] = "keys.txt" };
                    Func<string> key = () => Measurement.Capture("route.txt", dir, env, true).Key;
                    if (key() != null) throw new Exception("Missing route or input accepted");
                    U.Write(Path.Combine(dir, "route.txt"), "one");
                    U.Write(Path.Combine(dir, "keys.txt"), "enter");
                    var first = key();
                    U.Write(Path.Combine(dir, "route.txt"), "two");
                    var second = key();
                    U.Write(Path.Combine(dir, "keys.txt"), "spin");
                    if (first == null || second == null || first == second || second == key()) throw new Exception("Input changes missed");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("route protocol", () =>
            {
                const string record = "bench route: result-v1|1|100|2.0|50.0|50.0|20|20.0|20.0|end";
                var label = "selftest-flight-" + Guid.NewGuid().ToString("N");
                var file = Lab.R(label + "-route.txt");
                var fallback = Lab.R(label + "-ztrx.err");
                try
                {
                    var flight = new Runner.RouteProgress();
                    U.Write(fallback, "bench route: the world is shown\n");
                    flight.Poll(label, file);
                    U.Write(file, record.Substring(0, record.Length - 3));
                    flight.Poll(label, file);
                    if (!flight.Started || flight.Finished != null) throw new Exception("Partial route record accepted");
                    U.Write(file, record + "\n");
                    flight.Poll(label, file);
                    if (flight.Result?.Frames != 100 || RouteResult.Parse(flight.Finished)?.Average != 50)
                        throw new Exception("Route record missed after switching log sources");
                }
                finally { File.Delete(file); File.Delete(fallback); }
            });
            Report6Checks.Run(step);   // (GitHub issue #6: frame generation and comparisons)
            Report20Checks.Run(step);   // (GitHub issue #20: the deep view's card seconds and real fps)
            Report28Checks.Run(step);   // (GitHub issue #28: blank card timestamps)
            CommunityChecks.Run(step);   // (the community board: what is shared, and the middle PC)
            FlightTrimChecks.Run(step);   // (a camera flight's PresentMon capture cut to the flight's own frames)
            FocusChecks.Run(step);   // (a game timed in the background and held at a rate not asked for; a launcher's background cap)
            step("comparison workloads", () =>
            {
                var deck = Measurement.Legacy(new[] { "EXTERNAL=deck" });
                var world = Measurement.Legacy(new[] { "EXTERNAL=world" });
                if (world == deck || world != Measurement.Legacy(new[] { "EXTERNAL=world:30", "TIMED=30" }) ||
                    deck == Measurement.Legacy(new[] { "TIMED=44" }) || deck == Measurement.Legacy(new[] { "ROUTE=flight" }) ||
                    deck == Measurement.Legacy(new[] { "LARP_INPUT_SCRIPT=spin.txt" })) throw new Exception("Unmatched workloads");
                var a = new BoardRow { Mode = "X", Med = 30 };
                var b = new BoardRow { Mode = "S", Med = 60 };
                if (!VerdictOf(a, b, out var real).Contains("No performance verdict") || real)
                    throw new Exception("Unmatched consoles got a verdict");
            });
            step("route measurements", () =>
            {
                const string line = "bench route: finished: 1 zones, 2425 frames in 67.0 s, 36.2 fps average, 1% low 18.2 fps, worst frame 98 ms, median 26.9 ms, 99th percentile 44.4 ms";
                foreach (var source in new[] { "done (" + line + ", 02:28 in all)", line.Replace(',', ';') })
                {
                    var route = RouteResult.Parse(source);
                    if (route == null || route.Frames != 2425 || route.Seconds != 67 || route.Average != 36.2 ||
                        route.Low != 18.2 || route.Median != 26.9 || route.Worst != 98 || route.P99 != 44.4 ||
                        (double)route.Stats()["fps_median"] != 37.17) throw new Exception("Incorrect route summary");
                }
                if (RouteResult.Parse(line.Replace("finished", "FAILED")) != null || RouteResult.Parse(line.Replace("26.9", "0")) != null ||
                    RouteResult.Parse("bench route: finished: 1 zones, 2425 frames") != null) throw new Exception("Invalid route accepted");
                if (Report.TimedSeconds("1") != 10 || Report.TimedSeconds("200") != 180 || Report.TimedSeconds(null) != 30)
                    throw new Exception("Timing bounds changed");
            });
            step("first analysis and empty timing", () =>
            {
                var dir = Lab.R("selftest-analysis-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    var csv = Path.Combine(dir, "frametimes.csv");
                    var game = Path.Combine(dir, "game-log.txt");
                    var output = Path.Combine(dir, "analysis.json");
                    File.WriteAllLines(csv, new[] { "TimeInMs,MsBetweenPresents,MsCPUBusy,MsGPUBusy" }.Concat(
                        Enumerable.Range(0, 60).Select(i => $"{20 * i},20,14,12")));
                    File.WriteAllLines(game, Enumerable.Repeat("example INFO host: preparing 4 ms", 10));
                    Func<string> anatomy = () => { Analysis.Write(dir); return Json.Write(Json.At(Json.Parse(U.Read(output)), "frame_anatomy")); };
                    var first = anatomy();
                    if (!first.Contains("host: preparing") || first != anatomy()) throw new Exception("Frame breakdown depends on a previous export");
                    File.WriteAllText(game, "");
                    if (anatomy().Contains("host: preparing")) throw new Exception("Stale log timings");
                    File.WriteAllLines(csv, new[] { "TimeInMs,MsBetweenPresents" }.Concat(Enumerable.Repeat("0,0", 40)));
                    if (anatomy().Contains("CPU:")) throw new Exception("Invalid frame times counted");
                }
                finally { Directory.Delete(dir, true); }
            });
        }

        // What the runner decides a game is doing, and whether it is making shaders: in both the regression checks and the self test.
        static void WatchChecks(Action<string, Action> step, List<string> log)
        {
            step("recorded runs", () =>
            {
                // Five real runs played back: the world must be told when it was (GIMZZY's warm-up sat 3 min on a start
                // screen that holds 3.4 GB with a half-busy card: not the world), and "settled" 30 s later.
                var expect = new Dictionary<string, int> { ["gimzzy47-warm"] = 265, ["vodka060-warm"] = 148, ["winner162-b"] = 62, ["legend020-a"] = 40, ["legend020-warm"] = 93 };
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                foreach (var kv in expect)
                {
                    using (var rd = new StreamReader(asm.GetManifestResourceStream("Ltl.rec." + kv.Key + ".csv") ?? throw new Exception("no recording " + kv.Key)))
                    {
                        var got = GameWatch.Replay(rd.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries));
                        if (Math.Abs(got[0] - kv.Value) > 6) throw new Exception($"{kv.Key}: the world was reached at {kv.Value} s, told at {got[0]:0} s");
                        if (got[1] < got[0] + 30 || got[1] > got[0] + 40) throw new Exception($"{kv.Key}: settled at {got[1]:0} s, expected 30-40 s after the world ({got[0]:0} s)");
                    }
                }
                log.Add($"      {expect.Count} recorded runs: world and settled told at the right moments");
            });
            step("game watch", () =>
            {
                // each state from made-up readings (20 s of them, 2 s apart), then two real readings of this program
                Func<bool, bool, double, double, double, double, double[], string> st = (alive, hung, cpu, gpu, vram, write, shots) =>
                    GameWatch.Classify(Enumerable.Range(0, 11).Select(i => new GameSample { T = i * 2, Alive = alive, Window = true, Hung = hung, Cpu = cpu, Threads = 12, Gpu = gpu, Vram = vram, Write = write }).ToList(), shots);
                var turning = new double[] { 58, 30, 40, 42, 39, 45 }; var still = new double[] { 0, 0, 0, 0, 0, 0 }; var loop = new double[] { 2, 27, 63, 53, 33, 8 };   // (as recorded: VODKA in the world, a still screen, GIMZZY's start screen video)
                var cases = new[] {
                    Tuple.Create("closed", st(false, false, 0, 0, 0, 0, still)), Tuple.Create("frozen", st(true, true, 30, 50, 9000, 0, turning)), Tuple.Create("frozen", st(true, false, 0.2, 0, 2000, 0, still)),
                    Tuple.Create("in game", st(true, false, 70, 90, 9500, 0.03, turning)), Tuple.Create("in game and still compiling", st(true, false, 75, 45, 9400, 0.9, turning)),
                    Tuple.Create("compiling", st(true, false, 90, 5, 1500, 2, still)), Tuple.Create("compiling", st(true, false, 85, 60, 4000, 1.5, loop)),   // (a start screen that holds 3 GB+ with a busy card)
                    Tuple.Create("menu", st(true, false, 8, 30, 3500, 0, loop)), Tuple.Create("menu", st(true, false, 5, 10, 1500, 0.01, still)) };
                foreach (var c in cases) if (c.Item1 != c.Item2) throw new Exception($"expected \"{c.Item1}\", got \"{c.Item2}\"");
                var w = new GameWatch(); int me = Process.GetCurrentProcess().Id; w.Take(me, IntPtr.Zero, 0); System.Threading.Thread.Sleep(600); var s = w.Take(me, IntPtr.Zero, 1); w.Close();
                if (!s.Alive || s.Cpu < 0 || s.Write < 0) throw new Exception("a running program could not be read");
                log.Add($"      {cases.Length} states told apart; this program: {s.Cpu:0.0}% of the PC, {s.Write:0.00} MB/s written, {s.Vram:0} MB of video memory");
            });
            step("compiling told by busy threads and shader caches", () =>
            {
                // as recorded (VODKA 0.7.3, 15 Dec 2026): compiling with two workers = 20% of a 12-thread PC, bursty writes; a start screen waiting = 4%
                Func<double, double, string> st = (cpu, threads) => GameWatch.Classify(Enumerable.Range(0, 11).Select(i => new GameSample { T = i * 2, Window = true, Cpu = cpu, Threads = threads, Gpu = 44, Vram = 1450, Write = 0.05 }).ToList(), new double[] { 0, 0, 0, 0, 0, 0 });
                if (st(20, 12) != "compiling") throw new Exception("2.4 busy threads: " + st(20, 12));
                if (st(4, 12) != "menu") throw new Exception("0.5 busy threads: " + st(4, 12));
                if (st(4, 64) != "compiling" || st(1, 64) != "menu") throw new Exception("threads, not a share of the PC: 64 threads");
                // a program's switch names lie end to end; PIPELINE_WORKERS must be told apart from IN_WORLD_PIPELINE_WORKERS
                var exe = Path.Combine(Path.GetTempPath(), "ltl-selftest-switches.bin");
                File.WriteAllBytes(exe, System.Text.Encoding.ASCII.GetBytes("\0LARP_LAZY_PIPELINESLARP_IN_WORLD_PIPELINE_WORKERS\0LARP_DSTORAGE_WORKERS\0"));
                var sw = BuildMap.SwitchesIn(exe, "LARP_");
                if (!sw.Contains("LARP_IN_WORLD_PIPELINE_WORKERS") || sw.Contains("LARP_PIPELINE_WORKERS") || !sw.Contains("LARP_LAZY_PIPELINES")) throw new Exception("switches: " + string.Join(" ", sw));
                File.Delete(exe);
                // a file written in a watched cache folder is seen
                var dir = Path.Combine(Path.GetTempPath(), "ltl-selftest-cache"); Directory.CreateDirectory(Path.Combine(dir, "sub"));
                using (var cw = new CacheWatch(new[] { dir, Path.Combine(dir, "missing") }))
                {
                    if (!cw.Watching || cw.Folders.Count != 1 || cw.QuietSeconds != null) throw new Exception("watch start");
                    File.WriteAllText(Path.Combine(dir, "sub", "p.bin"), "x"); for (int i = 0; i < 40 && cw.QuietSeconds == null; i++) System.Threading.Thread.Sleep(50);
                    if (cw.QuietSeconds == null || cw.QuietSeconds.Value > 5) throw new Exception("a cache write was not seen");
                }
                Directory.Delete(dir, true);
                // not shaders: the DirectStorage cache, logs, and null/empty paths
                if (!CacheWatch.NotShaders(@"E:\c\larp\cache\dstorage\data.bin") || !CacheWatch.NotShaders(@"E:\c\vodka.log") || !CacheWatch.NotShaders(@"E:\c\run.err") || !CacheWatch.NotShaders(@"E:\c\larp\cache\images\larp-image-2d3f.dll") || !CacheWatch.NotShaders(null) || !CacheWatch.NotShaders("")) throw new Exception("dstorage, logs and empty paths must not count");
                if (CacheWatch.NotShaders(@"E:\c\larp\cache\pipelines\blobs\00\0fed78") || CacheWatch.NotShaders(@"C:\u\NVIDIA\DXCache\a_b.toc")) throw new Exception("shader files must count");
                var dir2 = Path.Combine(Path.GetTempPath(), "ltl-selftest-cache2"); Directory.CreateDirectory(Path.Combine(dir2, "dstorage"));
                using (var cw = new CacheWatch(new[] { dir2 })) { File.WriteAllText(Path.Combine(dir2, "dstorage", "data.bin"), "x"); System.Threading.Thread.Sleep(400); if (cw.QuietSeconds != null) throw new Exception("a dstorage write was counted"); }
                Directory.Delete(dir2, true);
                // how much of what a game writes is shaders: its data cache (VODKA 0.9's zlib-*.dat) is none of it; new files,
                // files renamed into place and an older file that grows are, once each
                var dir3 = Path.Combine(Path.GetTempPath(), "ltl-selftest-cache3"); if (Directory.Exists(dir3)) Directory.Delete(dir3, true);
                foreach (var sub in new[] { "dstorage", "pipelines" }) Directory.CreateDirectory(Path.Combine(dir3, sub));
                using (var cw = new CacheWatch(new[] { dir3 })) if (cw.ShaderBytes != -1) throw new Exception("a cache that is not there yet was taken as known");
                var pack = Path.Combine(dir3, "pipelines", "old.pack"); File.WriteAllBytes(pack, new byte[21 << 20]); File.SetCreationTimeUtc(pack, DateTime.UtcNow.AddDays(-1));
                using (var cw = new CacheWatch(new[] { dir3 }))
                {
                    if (cw.ShaderBytes != 0) throw new Exception("shader bytes at the start: " + cw.ShaderBytes);
                    File.WriteAllBytes(Path.Combine(dir3, "dstorage", "zlib-0000000000000038.dat"), new byte[8 << 20]); System.Threading.Thread.Sleep(400);
                    if (cw.ShaderBytes != 0) throw new Exception("a data cache was counted as shaders: " + cw.ShaderBytes);
                    var tmp = Path.Combine(dir3, "pipelines", "a.tmp"); File.WriteAllBytes(tmp, new byte[1000]); System.Threading.Thread.Sleep(200); var mid = cw.ShaderBytes; File.Move(tmp, Path.Combine(dir3, "pipelines", "a.bin"));
                    using (var f = File.Open(pack, FileMode.Append)) { f.Write(new byte[10], 0, 10); f.Flush(true); } System.Threading.Thread.Sleep(300); var first = cw.ShaderBytes;
                    using (var f = File.Open(pack, FileMode.Append)) f.Write(new byte[500], 0, 500); System.Threading.Thread.Sleep(400);
                    // a pack kept open and written to: grows without Windows telling
                    using (var f = new FileStream(pack, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { f.Write(new byte[7000], 0, 7000); f.Flush(); System.Threading.Thread.Sleep(100); if (cw.ShaderBytes != 8510) throw new Exception("an open pack's growth: " + cw.ShaderBytes); }
                    if (mid != 1000 || first != 1010) throw new Exception($"shader bytes: {mid}, {first}, expected 1000, 1010");
                }
                Directory.Delete(dir3, true);
                // as measured on real flights (MB/s written, of it shaders): VODKA 0.9.0 rc.2, Tequila 0.5.1, then CNF 1.0.17 and Beer 0.13.2 while they compiled
                if (GameWatch.Making(63.2, 0.045) || GameWatch.Making(2.79, 0.024) || !GameWatch.Making(1.88, 0.33) || !GameWatch.Making(2.72, 0.16) || !GameWatch.Making(2, -1) || GameWatch.Making(0.05, 0.05)) throw new Exception("compiling told wrong from the writes");
                Func<double, string> fly = shader => GameWatch.Classify(Enumerable.Range(0, 11).Select(i => new GameSample { T = i * 2, Window = true, Cpu = 75, Threads = 12, Gpu = 90, Vram = 8119, Write = 63, Shader = shader }).ToList(), new double[0], true);
                if (fly(0.01) != "in game" || fly(0.5) != "in game and still compiling" || fly(-1) != "in game and still compiling") throw new Exception("state: " + fly(0.01) + ", " + fly(0.5) + ", " + fly(-1));
                if (Frames.StutterCause(30, 10, 63, 5, 5, 0, 0, 0, 0) == "shaders compiled" || Frames.StutterCause(30, 10, 63, 5, 5, 0, 0, 0, 0.01) != "shaders compiled" || Frames.StutterCause(30, 10, 63, 5, 5, 0, 0, 0) != "shaders compiled") throw new Exception("stutter cause from a data cache");
            });
        }

        internal static int RegressionTest()
        {
            var report = new List<string>();
            int failed = 0;
            RegressionChecks((name, test) =>
            {
                try { test(); report.Add("ok " + name); }
                catch (Exception ex) { failed++; report.Add($"FAIL {name}: {ex}"); }
            });
            WatchChecks((name, test) =>
            {
                try { test(); report.Add("ok " + name); }
                catch (Exception ex) { failed++; report.Add($"FAIL {name}: {ex}"); }
            }, new List<string>());
            report.Add(failed == 0 ? "ALL OK" : $"{failed} FAILED");
            File.WriteAllLines(Lab.R("regression.txt"), report);
            return failed;
        }

        public static int SelfTest()
        {
            var log = new List<string> { "Leonida Test Lab " + Report.Version + " self-check, " + DateTime.Now.ToString("s") }; int bad = 0;
            Action<string, Action> step = (name, a) => { var sw = Stopwatch.StartNew(); try { a(); log.Add($"ok    {name} ({sw.ElapsedMilliseconds} ms)"); } catch (Exception e) { bad++; log.Add($"FAIL  {name}: {e}"); } };
            var ui = new MainUi();
            step("window", () => { ui.Build(); foreach (var kv in ui.ui) if (kv.Value == null) throw new Exception("missing in the window: " + kv.Key); });
            step("dialogs", () => { foreach (var b in new[] { "AddBuild.xaml", "Benchmark.xaml" }) XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", "t").Replace("{BODY}", Res(b))); });
            step("refresh", () => { ui.Refresh(); foreach (var m in new[] { "S", "X" }) log.Add($"      Series {m}: {(ui.E<ItemsControl>("Board" + m).ItemsSource as List<BoardRow>)?.Count} setups"); log.Add($"      recent: {(ui.E<ItemsControl>("Recent").ItemsSource as List<RecentRow>)?.Count}, builds: {ui.E<ComboBox>("BuildBox").Items.Count}, header: {ui.TB("HeaderInfo").Text}"); });
            step("route board", () =>
            {
                var name = ui.boardSets.FirstOrDefault(set => set.StartsWith("Route / "));
                if (name == null) return;
                var previous = BoardSet;
                try
                {
                    ui.ShowBoard(name);
                    var rows = new[] { "BoardX", "BoardS" }.SelectMany(key => ui.E<ItemsControl>(key).ItemsSource as List<BoardRow> ?? new List<BoardRow>()).ToList();
                    if (rows.Count == 0 || rows.Any(row => row.Method != "RouteBench")) throw new Exception("Missing routes or mixed board");
                    ui.TableView(rows);
                    log.Add("      " + name + " (" + rows.Count + " setups)");
                }
                finally { ui.ShowBoard(previous); }
            });
            step("compare", () =>
            {
                var rows = ((ui.E<ItemsControl>("BoardX").ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).Concat((ui.E<ItemsControl>("BoardS").ItemsSource as List<BoardRow>) ?? new List<BoardRow>()).Where(r => r.Method == "PresentMon").Take(2).ToList();
                if (rows.Count < 2) { log.Add("      (fewer than two PresentMon setups: skipped)"); return; }
                ui.cmp[0] = rows[0]; ui.cmp[1] = rows[1]; ui.ShowCompare();
                log.Add($"      {rows[0].Key} vs {rows[1].Key}: {ui.TB("CmpDelta").Text}; table rows {(ui.E<ItemsControl>("CmpTable").ItemsSource as List<CmpRow>)?.Count}; pictures {(ui.E<Image>("CmpAPic").Source != null)}/{(ui.E<Image>("CmpBPic").Source != null)}");
                var a = CompareExport.Load(CompareExport.Spec(rows[0].Key, rows[0].Mode, rows[0].Labels)); log.Add($"      A: {a.Runs.Count} runs, {a.AllFt.Count} frames, {a.Settings.Count} settings");
                bool real; log.Add("      verdict: " + ui.Verdict(rows[0], rows[1], out real)); ui.FillDiffs(); log.Add($"      what differs: {(ui.E<ItemsControl>("SetTable").ItemsSource as List<DiffRow>)?.Count} lines; {ui.TB("SetNote").Text}"); foreach (var dr in ((ui.E<ItemsControl>("SetTable").ItemsSource as List<DiffRow>) ?? new List<DiffRow>()).Where(x => x.HeadVis == Visibility.Visible)) log.Add("        " + dr.Name);
                log.Add("      as text: " + ui.CompareText().Split('\n').Length + " lines");
                string pr; var again = AgainLines(rows[0], NextRun(rows[0]), "check", out pr); log.Add("      benchmark again: " + (again != null ? again[0] + ", " + again.Count + " lines" : pr));
                ui.shareQuiet = true; ui.ShareCard(); log.Add("      share picture (A against B): " + ui.lastShare); ui.cmp[1] = null; ui.ShareCard(); log.Add("      share picture (one build): " + ui.lastShare);
            });
            step("settings window", () => { var keep = U.Read(Lab.CfgFile); ui.shareQuiet = true; ui.SettingsDialog(); if (U.Read(Lab.CfgFile) == "") throw new Exception("Settings.txt emptied"); log.Add($"      rounds {Lab.GetInt("AbRounds", 3, 2, 5)}, runs {Lab.GetInt("DefaultRuns", 1, 1, 5)}, warm-up {Lab.Get("WarmUp", "1")}, busy check {Lab.Get("BusyCheck", "1")}"); });
            step("agent files", () => { WriteAgentFiles(); if (Json.Parse(U.Read(Path.Combine(Lab.Root, ".mcp.json"))) == null) throw new Exception(".mcp.json not readable"); log.Add("      " + U.Read(Path.Combine(Lab.Root, ".mcp.json")).Replace("\n", " ").Replace("  ", " ")); log.Add("      AGENTS.md has this PC's path: " + U.Read(Path.Combine(Lab.Root, "AGENTS.md")).Contains(Path.Combine(Lab.Root, "Leonida Test Lab.exe"))); });
            step("frame detail", () =>
            {
                var pm = new DirectoryInfo(Lab.Results).GetFiles("*-presentmon.csv").OrderByDescending(f => f.LastWriteTime).FirstOrDefault(f => f.Length > 10000); if (pm == null) { log.Add("      (no PresentMon file)"); return; }
                var l = pm.Name.Replace("-presentmon.csv", ""); var d = Path.Combine(Lab.Results, "selftest-frames"); Directory.CreateDirectory(d);
                Frames.WriteDetail(pm.FullName, Lab.R(l + "-telemetry.csv"), Data.CardCsv(l), d);
                var st = Frames.Stats(pm.FullName); log.Add($"      {l}: {st?["fps_median"]} fps, frames.md {new FileInfo(Path.Combine(d, "frames.md")).Length} bytes, chart {File.Exists(Path.Combine(d, "frametimes.png"))}");
            });
            step("this PC", () => { foreach (var kv in Report.Hardware()) log.Add($"      {kv.Key}: {kv.Value}"); });
            step("deck pictures", () => log.Add($"      recognition ready: {Data.DeckOk()} ({LabDeck.References} references)"));
            step("tools", () => { log.Add($"      PresentMon: {Helper.PresentMon()}; signed by Intel: {(Helper.PresentMon() != null && Signed.By(Helper.PresentMon(), "Intel"))}"); log.Add($"      capture tool: {File.Exists(Path.Combine(Lab.AppDir, @"Capture\capture-window.exe"))}; pad stand-in: {File.Exists(Path.Combine(Lab.AppDir, "xinput1_4.dll"))}; cargo: {File.Exists(Toolchain.Cargo)}"); });
            step("agent", () => log.Add("      " + Agent.SelfTest()));
            step("fork recognised", () =>
            {
                Func<string, string> pre = t => Engine.PrefixIn(System.Text.Encoding.ASCII.GetBytes(t));
                if (pre("x\0ZZTOP_GAME_DIR\0y ZZTOP_GAME_DIR --execute NOPE_GAME_DIR") != "ZZTOP_" || pre("ZZTOP_GAME_DIR") != "" || pre("--execute MY_ZZTOP_GAME_DIRS") != "") throw new Exception("a fork's settings prefix is not read from its program");
            });
            RegressionChecks(step);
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
            WatchChecks(step, log);
            step("crash causes", () =>
            {
                Action<string, string> must = (rec, part) => { var c = Crash.Cause(rec) ?? "(none)"; if (!c.Contains(part)) throw new Exception($"expected '{part}', got '{c}'"); };
                must("display driver (Display 4101, 10:00:00): Display driver nvlddmkm stopped responding and has successfully recovered.", "driver reset");
                must("card at the end: 90% busy, the game held 16000 MB of video memory (98% of the card's 16303 MB)\nexception: 0x887a0005 in d3d12.dll (10:00:00)", "video memory ran out");
                must("exception: 0xc0000005 in nvwgf2umx.dll (10:00:00)", "the graphics driver (nvwgf2umx.dll) read or wrote");
                must("exception: 0xc0000005 in game-image-1.dll (10:00:00)", "the build's own code (game-image-1.dll)");
                must("windows memory at the end: 97% of the commit limit", "ran out of memory");
                must("last lines of the game's own output:\n  thread 'main' panicked at src/x.rs", "panic");
                if (Crash.Cause("card at the end: 50% busy, the game held 8000 MB of video memory (49% of the card's 16303 MB)\nlast lines of the game's own output:\n  all fine") != null) throw new Exception("a cause without a sign");
            });
            step("build map", () =>
            {
                if (BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 3) != "host: preparing") throw new Exception("name 3: " + BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 3));
                if (BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 1) != null) throw new Exception("fps taken for ms");
                if (BuildMap.NumberName("larp_gpu::host: # fps, # ms/frame (# ms preparing: copies # ms # MB; # ms on the GPU; # ms copying back # MB)", 5) != null) throw new Exception("MB taken for ms");
                var t = BuildMap.Table("ours", new Dictionary<string, Dictionary<string, double>> { ["ours"] = new Dictionary<string, double> { ["shadows"] = 6.0, ["prep"] = 3.0, ["same"] = 2.0 }, ["theirs"] = new Dictionary<string, double> { ["shadows"] = 4.0, ["prep"] = 5.0, ["same"] = 2.05 }, ["third"] = new Dictionary<string, double> { ["only-here"] = 1.0 } });
                if (t.Count != 2 || t[0].Metric != "shadows" || t[0].Best != "theirs" || Math.Abs(t[0].RefMs - 6) > 1e-9 || t[1].Best != "ours") throw new Exception("table: " + string.Join(", ", t.Select(r => r.Metric + ">" + r.Best)));
                if (Math.Abs(Analysis.Rhythm(new double[] { 1, 3, 5.02, 7, 11, 13 }) - 2) > 0.1 || Analysis.Rhythm(new double[] { 1, 1.7, 5, 6.1, 11, 19 }) != 0) throw new Exception("stutter rhythm");
                var etl = EtlRead.Parse(new[] {
                    "             ThreadName,  10,   game.exe (  77),      5, \"render\"",
                    "            ReadyThread,  100,   game.exe (  77),      6,   game.exe (  77),      5,       Unwait,               0,   8,      ",
                    "                CSwitch,  200,   game.exe (  77),      5,   16,   -1,        4000,      100,   other.exe (  9),      1,    0,   -1,         Waiting,        Executive,  NonSwap,      0,   0,   0,          0,    0,    0,     Utility,   Important",
                    "                CSwitch,  1200,   thief.exe (  8),      2,   16,   -1,        0,      0,   game.exe (  77),      5,    0,   -1,         Ready,        Executive,  NonSwap,      0,   0,   0,          0,    0,    0,     Utility,   Important",
                    "                CSwitch,  3200,   game.exe (  77),      5,   16,   -1,        2000,      2000,   thief.exe (  8),      2,    0,   -1,         Waiting,        Executive,  NonSwap,      0,   0,   0,          0,    0,    0,     Utility,   Important",
                    "               DiskRead,  3300,   game.exe (  77),      5,   3, 0xffff, 0x1f0, 0x00100000,         5000,        1, 0x060043,         164,       3, Original, 0xffffc1, \"E:\\g\\world.pak\"" }, "game.exe");
                if (!etl.Contains("wait,5,render,thread 6,3.9,1") || !etl.Contains("stolen,thief.exe,1,2.0") || !etl.Contains("file,E:\\g\\world.pak,1,1.00,5.0,5.0") || !etl.Any(l => l.StartsWith("thread,5,render,1.0,"))) throw new Exception("recording lists: " + string.Join(" / ", etl));
                {   // frame generation: starts of new frames twice as far apart as frames shown give it away; a plain run does not
                    var pres = Enumerable.Repeat(17.0, 300).ToList(); var sim2 = Enumerable.Repeat(34.0, 150).ToList(); var sim1 = Enumerable.Repeat(34.0, 300).ToList(); var pres1 = Enumerable.Repeat(34.0, 300).ToList();
                    if (FrameGen.FromPresents(pres, sim2, 300) == null || FrameGen.FromPresents(pres1, sim1, 300) != null || FrameGen.FromLog(new[] { "frame generation by DLSS available: at most 5 generated (6x)" }) != null || FrameGen.FromLog(new[] { "frame generation by DLSS at the start, 1 generated to each frame (2x)" }) == null || FrameGen.FromLog(new[] { "DLSS frame generation: multi frame generation unlock (up to 4x on RTX 40) on=false" }) != null || FrameGen.FromLog(new[] { "settings frame_generation = 2x (now default)" }) != null) throw new Exception("frame generation: a wrong verdict");
                }
                {   // the build's own pass timer: two reports averaged, a kind missing from one counts 0 there
                    var cl = new[] { "2026-01-01T00:00:01Z  INFO larp_gpu::cardzones: the card's time by what ran (LARP_CARD_TIMES), per frame over 60 frames: graphics queue 20.00 ms in 50 kinds, compute queue 4.00 ms in 9 kinds, 0.0 marks not taken (list full); the heaviest as ms a frame (stretches a frame, the longest stretch in ms): rt shadows 6.000 (1.0, 7.500); upscaler 2.000 (1.0, 2.100); the draws of all pipelines by their last stage's program (the pixel program where there is one), the heaviest thirty of 3 as ms a frame: ps1 1.000",
                        "2026-01-01T00:00:02Z  INFO larp_gpu::cardzones: the card's time by what ran (LARP_CARD_TIMES), per frame over 60 frames: graphics queue 22.00 ms in 50 kinds, compute queue 4.00 ms in 9 kinds, 0.0 marks not taken (list full); the heaviest as ms a frame (stretches a frame, the longest stretch in ms): rt shadows 8.000 (1.0, 9.000)" };
                    var cr = CardTimes.Read(cl, null, null); if (cr.Lines != 2 || Math.Abs(cr.Graphics - 21) > 1e-9 || cr.Kinds[0].Name != "rt shadows" || Math.Abs(cr.Kinds[0].Ms - 7) > 1e-9 || Math.Abs(cr.Kinds[1].Ms - 1) > 1e-9 || cr.Kinds[0].Longest != 9) throw new Exception("card times: wrong sums");
                }
                {   // screenshots: the title bar and black bars are cut off when the shot is taken
                    using (var sb = new System.Drawing.Bitmap(1000, 600)) { using (var sg = System.Drawing.Graphics.FromImage(sb)) { sg.Clear(System.Drawing.Color.Black); sg.FillRectangle(System.Drawing.Brushes.DimGray, 0, 0, 1000, 30); sg.FillRectangle(System.Drawing.Brushes.SkyBlue, 100, 30, 800, 570); sg.FillRectangle(System.Drawing.Brushes.Red, 300, 200, 50, 50); }
                        var gr = ShotCrop.GameIn(sb, new System.Drawing.Rectangle(0, 30, 1000, 570)); if (gr != new System.Drawing.Rectangle(100, 30, 800, 570)) throw new Exception("screenshot cut: " + gr); }
                }
                // (Windows' own notepad imports kernel32's GetProcAddress on every Windows version)
                if (!GameHooks.Imports(Environment.ExpandEnvironmentVariables(@"%WINDIR%\System32\notepad.exe")).Any(x => x.EndsWith("!GetProcAddress"))) throw new Exception("game hooks: the import table was not read");
                { var hd = Lab.R("selftest-hot"); Directory.CreateDirectory(Path.Combine(hd, "crates", "a-b", "src")); File.WriteAllText(Path.Combine(hd, "crates", "a-b", "src", "m.rs"), "fn y() {}\nimpl S { pub fn x(&self) {\n  if t { 1 }\n}\n}\n"); var hb = HotSpots.Body(hd, "a_b::m::S::x"); Directory.Delete(hd, true); if (hb != "fnx(&self){ift{1}}") throw new Exception("hot spots: function text read as " + hb); }
                { var el = EtlRead.Parse(new[] { "CSwitch, 1000, larp.exe (5), 7, 8, 0, 3000, 0, Idle (0), 0, 0, 0, Waiting, 0, 0", "ReadyThread, 1990, Idle (0), 0, larp.exe (5), 7", "CSwitch, 2000, larp.exe (5), 7, 8, 0, 1000, 0, Idle (0), 0, 0, 0, Waiting, 0, 0" }, "larp.exe"); if (!el.Any(l => l.StartsWith("timer,7,"))) throw new Exception("lost wake-ups: a wake by a timer was not counted: " + string.Join(" / ", el)); }
                // A fork shipped as <release>\Larp\bin\larp.exe is named after its release folder, not "Larp": two such forks added from
                // their own folders must not become one build in the menu.
                { var bd = Lab.R("selftest-names"); var b1 = Path.Combine(bd, "LarpCity-1.3.1", "Larp", "bin"); var b2 = Path.Combine(bd, "funk-larp", "Larp", "bin"); Directory.CreateDirectory(b1); Directory.CreateDirectory(b2); File.WriteAllText(Path.Combine(b1, "larp.exe"), ""); File.WriteAllText(Path.Combine(b2, "larp.exe"), "");
                  string n1 = U.BuildName(b1), n2 = U.BuildName(b2), n3 = U.BuildName(@"E:\x\Data\Builds\popstar-rr\Larp\bin"); Directory.Delete(bd, true);
                  if (n1 != "LarpCity-1.3.1" || n2 != "funk-larp" || n3 != "popstar-rr") throw new Exception($"build names: {n1}, {n2}, {n3}"); }
                { var inf = Lab.R("selftest.ini"); File.WriteAllLines(inf, new[] { "; note", "[picture]", "upscaler = default" }); Ini.Set(inf, "upscaler = dlss-rr; frame_rate=60", null); var il = File.ReadAllLines(inf); File.Delete(inf); if (il.Length != 4 || il[2] != "upscaler = dlss-rr" || il[3] != "frame_rate = 60") throw new Exception("settings file: written as " + string.Join(" / ", il)); }
                try { U.Pretty("(source)"); U.Pretty("-"); } catch (Exception e) { throw new Exception("U.Pretty with no words: " + e.Message); }
                if (QueueCheck.NearMiss("PRELOAD_MINUTE") != "PRELOAD_MINUTES" || QueueCheck.NearMiss("VICTROY_UPSCALER") != "VICTORY_UPSCALER" || QueueCheck.NearMiss("LARP_UPSCALER") != null || QueueCheck.NearMiss("XYZZY_THING") != null) throw new Exception("QueueCheck.NearMiss: typos of Test Lab keys and prefixes");
                if (!BuildVersion.Newer("vodka-0.7.0", "vodka-0.6.3", null) || BuildVersion.Newer("vodka-0.6.3", "vodka-0.7.0", null) || !BuildVersion.Newer("dilih-1.4", "dilih-1.3.2", null) || !BuildVersion.Newer("frontier-rc12.1", "frontier-rc11.2", null) || !BuildVersion.Newer("dilih-1.4", "dilih-1.3-rc4", null) || !BuildVersion.Newer("dilih-1.3", "dilih-1.3-rc4", null) || BuildVersion.Newer("dilih-1.3-rc4", "dilih-1.3", null) || !BuildVersion.Newer("dilih-1.3-rc5", "dilih-1.3-rc4", null) || BuildVersion.Newer("larpception-1.2.0-rea-super3", "larpception-1.2.0", null) || !BuildVersion.Newer("darner-2026.12.12.03", "darner-2026.12.11.02", null) || BuildVersion.Newer("popstar-2026.12.09.1", "popstar-rr", null) || BuildVersion.Newer("popstar-rr-plus", "popstar-rr", null) || BuildVersion.Newer("legend-0.2.1", "vodka-0.2.0", null)) throw new Exception("build versions: a wrong order"); { Func<string, DateTime?> rel = n => n == "bandaid-1.0.7" ? new DateTime(2026, 12, 9) : n == "bandaid-0.0.4" ? new DateTime(2026, 12, 18) : n == "vodka-0.7.6" ? new DateTime(2026, 12, 15, 10, 0, 0) : n == "vodka-0.7.7" ? new DateTime(2026, 12, 15, 20, 0, 0) : (DateTime?)null; if (!BuildVersion.Newer("bandaid-0.0.4", "bandaid-1.0.7", rel) || BuildVersion.Newer("bandaid-1.0.7", "bandaid-0.0.4", rel) || !BuildVersion.Newer("vodka-0.7.7", "vodka-0.7.6", rel) || !BuildVersion.Newer("bandaid-1.0.7", "bandaid-0.0.4", null)) throw new Exception("build versions: a restarted numbering is not ordered by release"); } if (!SettingsInfo.IsCommon("LARP_FRAME_RATE") || !SettingsInfo.IsCommon("LARP_UPSCALER") || !SettingsInfo.IsCommon("LARP_RESOLUTION") || SettingsInfo.IsCommon("LARP_CORES") || SettingsInfo.IsCommon("LARP_MESH_WARM")) throw new Exception("play settings: the common settings are not told from a build's inner switches"); if (SettingsInfo.Of("LARP_RT_ULTRA", null).Label != "Extra ray tracing (RT Ultra)" || SettingsInfo.Of("LARP_FRAME_GENERATION", null).Default != "off" || SettingsInfo.Of("LARP_FRAME_GENERATION", null).Label != "Frame generation" || SettingsInfo.Of("LARP_FRAME_GENERATOR", null).Label != "Frame generator" || SettingsInfo.Of("LARP_DLSS_RR_PRESET", null).Label != "Ray Reconstruction preset" || SettingsInfo.Of("LARP_DLSS_PRESET", null).Label != "DLSS preset" || SettingsInfo.Of("LARP_HDR_PEAK_NITS", null).Label != "HDR peak brightness" || SettingsInfo.Of("LARP_HDR", null).Kind != "bool") throw new Exception("play settings: a Picture setting is named wrong");if (!Engine.Victory.Args(null, new[] { "--", "-skipToIIS", "--console", "series-s" }).EndsWith("--execute --console series-s -- -skipToIIS")) throw new Exception("arguments: --console after a launcher's \"--\" goes to the game, not the program");
                {   // the guard on our own build: a drop past the allowance is worse, a gap inside it is ok
                    var gw = Guard.Higher("fps", 36.0, 37.5, 0.75); var go = Guard.Higher("fps", 37.2, 37.5, 0.75); var gs = Guard.Lower("stutters", 4, 0, 1);
                    if (gw.Verdict != "worse" || go.Verdict != "ok" || gs.Verdict != "worse" || !Guard.Overall(new[] { go, Guard.Lower("stutters", 0, 0, 1) }).StartsWith("ok") || !Guard.Overall(new[] { gw }).StartsWith("worse")) throw new Exception("guard: a wrong verdict");
                }
                {   // the storage limit: the oldest go first, the run's own stay, and what cannot fit is refused
                    var d0 = new DateTime(2026, 1, 1); var fs = new List<Tuple<string, long, DateTime>> { Tuple.Create("old.etl", 4L << 30, d0), Tuple.Create("mid.etl", 4L << 30, d0.AddDays(1)), Tuple.Create("mine.etl", 1L << 30, d0.AddDays(2)) };
                    var del = Captures.ToDelete(fs, 10L << 30, 3L << 30, 100L << 30, 15L << 30, f => f == "mine.etl", out bool fits); if (!fits || del.Count != 1 || del[0] != "old.etl") throw new Exception("storage limit: oldest first");
                    Captures.ToDelete(fs, 10L << 30, 11L << 30, 100L << 30, 15L << 30, null, out fits); if (fits) throw new Exception("storage limit: over the limit must not fit");
                    Captures.ToDelete(new List<Tuple<string, long, DateTime>>(), 10L << 30, 2L << 30, 16L << 30, 15L << 30, null, out fits); if (fits) throw new Exception("storage limit: a nearly full drive must not fit");
                }
                var chg = BuildMap.Changes(new Dictionary<string, double> { ["host: reflections"] = 3.0, ["x"] = 2.0 }, new Dictionary<string, double> { ["host: reflections"] = 4.5, ["x"] = 2.01 }, new[] { "- Reworked the reflection pass for quality", "- Fixed audio crackle" });
                if (chg.Count != 1 || Math.Abs(chg[0].ChangeMs - 1.5) > 1e-9 || chg[0].Notes.Count != 1 || !chg[0].Notes[0].Contains("reflection")) throw new Exception("changes");
                if (BuildMap.Page("ours", t, new Dictionary<string, Tuple<string, double>> { ["ours"] = Tuple.Create("a", 30.0), ["theirs"] = Tuple.Create("b", 29.0) }).Count < 10) throw new Exception("page");
            });
            step("settings explorer verdict", () =>
            {
                var cpu = Agent.ExploreVerdict(new List<Tuple<string, double[]>> { Tuple.Create("0.3333", new[] { 30.5, 30.9 }), Tuple.Create("0.6667", new[] { 30.0, 30.4 }) });
                if (!Convert.ToString(cpu["held_back_by"]).StartsWith("The CPU")) throw new Exception("cpu: " + cpu["held_back_by"]);
                var card = Agent.ExploreVerdict(new List<Tuple<string, double[]>> { Tuple.Create("1280x720", new[] { 60.0, 61.0 }), Tuple.Create("2560x1440", new[] { 30.0, 30.4 }) });
                if (!Convert.ToString(card["held_back_by"]).StartsWith("The graphics card") || !Convert.ToString(card["verdict"]).StartsWith("REAL")) throw new Exception("card: " + card["held_back_by"] + " / " + card["verdict"]);
                var noise = Agent.ExploreVerdict(new List<Tuple<string, double[]>> { Tuple.Create("on", new[] { 30.0, 31.0 }), Tuple.Create("off", new[] { 30.4, 30.8 }) });
                if (!Convert.ToString(noise["verdict"]).StartsWith("NOISE") || noise.ContainsKey("held_back_by")) throw new Exception("noise: " + noise["verdict"]);
            });
            // the graphics cards (any maker): listed, and a reading's row has every column of the card file, with the right units
            step("graphics cards", () =>
            {
                var cs = Gpu.Cards(); if (!cs.Any(c => !c.Software)) throw new Exception("no graphics card found");
                var c0 = cs.First(c => !c.Software); var row = Gpu.Row(DateTime.Now, Gpu.Read(c0), c0);
                if (row.Split(',').Length != Gpu.Columns.Split(',').Length) throw new Exception("a reading's row does not match the columns");
                if (Gpu.NvVersion("32.0.15.6094") != "560.94") throw new Exception("NVIDIA driver numbering");
                var tmp = Lab.R("selftest-gpu.csv"); File.WriteAllText(tmp, Gpu.Columns + "\r\n" + row + "\r\n"); var t = Telemetry.Load("", tmp); try { File.Delete(tmp); } catch { }
                if (!t.NCols.Contains("clocks.current.graphics") || !t.NCols.Contains("power.kind")) throw new Exception("the card file's columns are not read as nvidia-smi's");
            });
            // AMD's profiler: the CLI's arguments as AMD's manual has them, its own leaderboard, its queue key, offered only with an AMD card
            step("radeon gpu profiler", () =>
            {
                var a = Rgp.Args(@"C:\g\victory.exe", @"C:\r\x.rgp");
                if (a != "--mode profiling --process \"victory\" --output \"C:\\r\\x.rgp\" --rgp-capture-mode frame") throw new Exception("CLI arguments: " + a);
                if (!RunTools.KeysFor("RGP").Contains("RGP=1") || !RunTools.ToolKey.IsMatch("RGP=1")) throw new Exception("queue key");
                if (RunTools.SetName(new[] { "RGP", "PIX", "WPR" }) != "WPR + PIX + RGP") throw new Exception("tool set order");
                if (!RunTools.IsCapture("rgp") || RunTools.Offered("rgp") != Rgp.CardIsAmd()) throw new Exception("offered only with an AMD card");
                if (!System.Text.RegularExpressions.Regex.IsMatch("https://gpuopen.com/download/RadeonDeveloperToolSuite-2026-10-02-1872.zip", Tools.Get("rgp").LinkPattern)) throw new Exception("download link pattern");
            });
            step("env block", () => { var b = LabProc.EnvBlock(new Dictionary<string, string> { ["VICTORY_X"] = "1" }); if (!b.Contains("VICTORY_X=1")) throw new Exception("bad"); });
            step("frame gen log and driver caches", () =>
            {
                var label = "selftest-fg-" + Guid.NewGuid().ToString("N");
                var capture = Lab.R(label + "-presentmon.csv");
                var gameLog = Lab.R(label + "-ztrx.log");
                try
                {
                    File.WriteAllText(capture, "MsBetweenPresents,MsBetweenSimulationStart");
                    File.WriteAllText(gameLog, "frame generation: 1 generated to each frame");
                    if (FrameGen.Check(label) == null || !RunTools.Of(label).Contains(RunTools.GenFrames))
                        throw new Exception("Empty capture suppressed the frame generation marker");
                }
                finally { File.Delete(capture); File.Delete(gameLog); File.Delete(FrameGen.Marker(label)); }
                if (FrameGen.FromLog(new[] { "frame generation: 1 generated to each frame" }) == null) throw new Exception("active frame gen missed");
                if (FrameGen.FromLog(new[] { "frame generation available: up to 3x", "frame generation: off" }) != null) throw new Exception("inactive frame gen flagged");
                foreach (var v in new[] { "nvidia", "amd", "intel", "other" }) { var d = Gpu.DriverCacheDirs(new Card { Vendor = v }); if (d.Any(x => !Directory.Exists(x))) throw new Exception("non-existent cache dir for " + v); }
                if (Runtimes.ComponentsFor(new Card { Vendor = "amd" }) != "D3D12,FSR,SDL3") throw new Exception("amd components");
                if (Runtimes.ComponentsFor(new Card { Vendor = "nvidia" }) != "D3D12,DLSS,Streamline,SDL3") throw new Exception("nvidia components");
                var rdir = Path.Combine(Path.GetTempPath(), "ltl-selftest-rt"); Directory.CreateDirectory(Path.Combine(rdir, "scripts"));
                var rexe = Path.Combine(rdir, "vodka.exe"); File.WriteAllText(rexe, ""); File.WriteAllText(Path.Combine(rdir, @"scripts\get-runtimes.ps1"), "");
                if (Runtimes.ScriptOf(rexe) == null || !Runtimes.Missing(rexe)) throw new Exception("missing D3D12Core not detected");
                Directory.CreateDirectory(Path.Combine(rdir, "D3D12")); File.WriteAllText(Path.Combine(rdir, @"D3D12\D3D12Core.dll"), "");
                if (Runtimes.Missing(rexe)) throw new Exception("present D3D12Core flagged missing");
                Directory.Delete(rdir, true);
            });
            log.Add(bad == 0 ? "ALL OK" : bad + " FAILED");
            U.Write(Lab.R("selftest.txt"), string.Join("\r\n", log) + "\r\n");
            return bad;
        }

    }
}
