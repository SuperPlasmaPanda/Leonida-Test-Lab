// --selftest: automated self-checks for the Test Lab (see MainWindow.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
        public static int SelfTest()
        {
            var log = new List<string> { "Leonida Test Lab " + Report.Version + " self-check, " + DateTime.Now.ToString("s") }; int bad = 0;
            Action<string, Action> step = (name, a) => { var sw = Stopwatch.StartNew(); try { a(); log.Add($"ok    {name} ({sw.ElapsedMilliseconds} ms)"); } catch (Exception e) { bad++; log.Add($"FAIL  {name}: {e}"); } };
            var ui = new MainUi();
            step("window", () => { ui.Build(); foreach (var kv in ui.ui) if (kv.Value == null) throw new Exception("missing in the window: " + kv.Key); });
            step("dialogs", () => { foreach (var b in new[] { "AddBuild.xaml", "Benchmark.xaml" }) XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", "t").Replace("{BODY}", Res(b))); });
            step("refresh", () => { ui.Refresh(); foreach (var m in new[] { "S", "X" }) log.Add($"      Series {m}: {(ui.E<ItemsControl>("Board" + m).ItemsSource as List<BoardRow>)?.Count} setups"); log.Add($"      recent: {(ui.E<ItemsControl>("Recent").ItemsSource as List<RecentRow>)?.Count}, builds: {ui.E<ComboBox>("BuildBox").Items.Count}, header: {ui.TB("HeaderInfo").Text}"); });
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
            step("own programs", () =>
            {
                // a stand-in "game" under a name no pack knows, which starts a second program: both must be listed as ours (and are then closed)
                var before = OwnGames.Pids(); var cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\cmd.exe");
                int id = LabProc.Start(cmd, "/c ping -n 30 127.0.0.1", Lab.Results, Lab.R("selftest-own.log"), Lab.R("selftest-own.err"), null, own: true); System.Threading.Thread.Sleep(1500);
                var mine = OwnGames.Pids().Except(before).ToList();
                foreach (var m in mine) { try { Process.GetProcessById(m).Kill(); } catch { } }
                if (!mine.Contains(id) || mine.Count < 2) throw new Exception($"started {id}, listed as ours: {string.Join(", ", mine)}");
                log.Add($"      {mine.Count} programs listed and closed");
            });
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
                if (!BuildVersion.Newer("vodka-0.7.0", "vodka-0.6.3") || BuildVersion.Newer("vodka-0.6.3", "vodka-0.7.0") || !BuildVersion.Newer("dilih-1.4", "dilih-1.3.2") || !BuildVersion.Newer("frontier-rc12.1", "frontier-rc11.2") || !BuildVersion.Newer("dilih-1.4", "dilih-1.3-rc4") || !BuildVersion.Newer("dilih-1.3", "dilih-1.3-rc4") || BuildVersion.Newer("dilih-1.3-rc4", "dilih-1.3") || !BuildVersion.Newer("dilih-1.3-rc5", "dilih-1.3-rc4") || BuildVersion.Newer("larpception-1.2.0-rea-super3", "larpception-1.2.0") || !BuildVersion.Newer("darner-2026.12.12.03", "darner-2026.12.11.02") || BuildVersion.Newer("popstar-2026.12.09.1", "popstar-rr") || BuildVersion.Newer("popstar-rr-plus", "popstar-rr") || BuildVersion.Newer("legend-0.2.1", "vodka-0.2.0")) throw new Exception("build versions: a wrong order");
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
                if (!CacheWatch.NotShaders(@"E:\c\larp\cache\dstorage\data.bin") || !CacheWatch.NotShaders(@"E:\c\vodka.log") || !CacheWatch.NotShaders(@"E:\c\run.err") || !CacheWatch.NotShaders(null) || !CacheWatch.NotShaders("")) throw new Exception("dstorage, logs and empty paths must not count");
                if (CacheWatch.NotShaders(@"E:\c\larp\cache\pipelines\blobs\00\0fed78") || CacheWatch.NotShaders(@"C:\u\NVIDIA\DXCache\a_b.toc")) throw new Exception("shader files must count");
                var dir2 = Path.Combine(Path.GetTempPath(), "ltl-selftest-cache2"); Directory.CreateDirectory(Path.Combine(dir2, "dstorage"));
                using (var cw = new CacheWatch(new[] { dir2 })) { File.WriteAllText(Path.Combine(dir2, "dstorage", "data.bin"), "x"); System.Threading.Thread.Sleep(400); if (cw.QuietSeconds != null) throw new Exception("a dstorage write was counted"); }
                Directory.Delete(dir2, true);
            });
            step("frame gen log and driver caches", () =>
            {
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
