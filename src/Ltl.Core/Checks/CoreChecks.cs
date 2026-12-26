// The checks that need neither a window nor Windows: the same ones run in the Lab's --selftest and --regression on
// Windows and in `ltl selftest` on Linux. (What only Windows can check: WindowsChecks in the window's program.)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class CoreChecks
    {
        // Every check; log: what a check has to tell beside passing.
        // In a new, empty Lab folder: the window's self-check runs in the person's own, and what the checks make up (runs, notes, reports) must never be among real results.
        internal static void Run(Action<string, Action> step, List<string> log)
        {
            string real = Lab.Root, own = Directory.CreateTempSubdirectory("ltl-checks-").FullName;
            try { Lab.Init(own); RegressionChecks(step); WatchChecks(step, log); }
            finally { Lab.Init(real); RunTools.ResetCache(); try { Directory.Delete(own, true); } catch { } }
        }
        // What a watcher is told of comes when the system gets round to it: looked at again until it is so, at most 10 s.
        internal static bool Soon(Func<bool> so) { for (int i = 0; i < 200; i++) { if (so()) return true; System.Threading.Thread.Sleep(50); } return so(); }

        static void RegressionChecks(Action<string, Action> step)
        {
            // The Lab hook's block (hook\SPEC.md): read back as a build lays it out; a half-written one is not read.
            step("downloads: kept only when they match the maker's checksum", () =>
            {
                // (a file of this PC as the "server": a wrong checksum or none refuses it and leaves nothing behind)
                var dir = Path.Combine(Path.GetTempPath(), "ltl-check-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    var src = Path.Combine(dir, "tool.bin"); File.WriteAllText(src, "a tool"); string url = new Uri(src).AbsoluteUri, to = Path.Combine(dir, "got.bin");
                    string right; using (var h = System.Security.Cryptography.SHA256.Create()) right = BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(src))).Replace("-", "");
                    foreach (var bad in new[] { new string('0', 64), "" })
                    {
                        bool refused = false; try { Net.Download(url, to, bad); } catch { refused = true; }
                        if (!refused || File.Exists(to)) throw new Exception("a download that did not match its checksum was kept: " + (bad == "" ? "(none)" : bad));
                    }
                    Net.Download(url, to, right.ToLowerInvariant()); if (File.ReadAllText(to) != "a tool") throw new Exception("a download that matched was not kept");
                }
                finally { try { Directory.Delete(dir, true); } catch { } }
            });
            step("updates: the newest release that this system can install", LabReleases.Check);
            step("a test copy sends nothing and finds no update", () =>
            {
                bool was = Report.TestCopy;
                try
                {
                    Report.TestCopy = true; if (BugReport.RelayOk(BugReport.DefaultRelay) || Updates.NewerVersion(out _) != null) throw new Exception("it would");
                    Report.TestCopy = false; if (!BugReport.RelayOk(BugReport.DefaultRelay)) throw new Exception("a real one could not send");
                }
                finally { Report.TestCopy = was; }
            });
            step("a file handed to one page of this PC's browser, once", HandOver.Check);
            step("hook: parse", () =>
            {
                var s = HookReader.Parse(HookReader.Fake(2, 4 | 1, new HookEntry { Name = "phase 47: ray-traced directional shadows", A = 9.1f, B = 1, C = 9.5f, Kind = HookReader.Phase, Extra = 0 },
                    new HookEntry { Name = "pipelines being made", A = 12, Kind = HookReader.PlotValue }));
                if (s == null || s.Presents != 15 || !s.World || !s.Compiling || s.Menu) throw new Exception("header read wrong");
                var p = s.Phases.Single(); if (Math.Abs(p.A - 9.1f) > 1e-4 || HookSnapshot.Plain(p.Name) != "ray-traced directional shadows") throw new Exception("phase read wrong: " + p.Name + " " + p.A);
                if (s.Plot("pipelines being made") != 12) throw new Exception("plot read wrong");
            });
            step("numbers, dates and searches are the same in every language", () =>
            {
                // (on a PC in Swedish a crash's exit code was written with a sign the Lab does not read back: no cause, and a game closed by hand was a crash)
                string said = null; var other = new System.Threading.Thread(() => said = $"{-1} {1.5:0.0} {new DateTime(2026, 12, 23):yyyy-MM-dd}"); other.Start(); other.Join();
                if (said != "-1 1.5 2026-12-23" || System.Globalization.CultureInfo.DefaultThreadCurrentCulture != U.Inv || System.Globalization.CultureInfo.CurrentCulture != U.Inv) throw new Exception("written as " + said + ", " + System.Globalization.CultureInfo.CurrentCulture.Name);
            });
            step("hook: torn read", () => { if (HookReader.Parse(HookReader.Fake(3, 0)) != null) throw new Exception("a block being written was read"); });
            step("test: seconds the screen showed nothing", () =>
            {
                // 40 frames a second for 10 s; from the 4th second on only one a second is shown, the others skipped or not told of
                string f = Path.GetTempFileName();
                try
                {
                    string go(Func<int, string> until) { File.WriteAllLines(f, new[] { "MsBetweenPresents,MsUntilTaken" }.Concat(Enumerable.Range(0, 400).Select(i => "25," + until(i)))); var st = Frames.Stats(f); return Json.S(st, "unseen_s") + (Frames.Unseen(st) != null ? " no" : " ok"); }
                    string off = go(i => i < 160 || i % 40 == 0 ? "12.5" : i % 5 == 0 ? "NA" : ""), fine = go(i => "12.5"), silent = go(i => ""), blink = go(i => i < 360 ? "12.5" : "NA");
                    if (off != "6 no" || fine != "0 ok" || silent != "0 ok" || blink != "1 ok") throw new Exception($"{off}, {fine}, {silent}, {blink}");
                }
                finally { File.Delete(f); }
            });
            step("overlay: held back by", () =>
            {
                Dictionary<string, object> shown(double never, double? perS) { var d = new Dictionary<string, object> { ["never_shown_pct"] = never }; if (perS != null) d["shown_per_s"] = perS.Value; return d; }
                if (!Frames.Covered(shown(96, 1.1)) || !Frames.Covered(shown(96, null)) || Frames.Covered(shown(92, 39.9)) || Frames.Covered(shown(3, 60))) throw new Exception("a covered window is not told from a game faster than the screen");
                if (OverlayMath.HeldBackBy(33, 10, 30) != "graphics card") throw new Exception("card-bound frame not named");
                if (OverlayMath.HeldBackBy(33, 30, 15) != "CPU") throw new Exception("CPU-bound frame not named");
                if (OverlayMath.HeldBackBy(16.7, 8, 9) != "the frame limit") throw new Exception("capped frame not named");
            });
            step("overlay: frame generation, stutter causes, a panel that fits", () =>
            {
                // (39 a second on both counts; a quarter of a second with a long frame in it held 5)
                if (OverlayMath.FramesAdded(false, 5, 250, 39, 1000) != null) throw new Exception("a quarter of a second was enough to say");
                if (OverlayMath.FramesAdded(false, 190, 5000, 195, 5000) != false) throw new Exception("frame generation where there is none");
                if (OverlayMath.FramesAdded(false, 195, 5000, 390, 5000) != true || OverlayMath.FramesAdded(true, 0, 0, 0, 0) != true) throw new Exception("frame generation not seen");
                var c = string.Join("|", OverlayMath.Causes("16 shaders built (0.0 s across threads), 134 MB video memory made, submit took 18 ms (841 ms)")); if (c != "Shaders built|New video memory|Slow submit to the card") throw new Exception("causes: " + c);
                if (OverlayMath.Causes("nothing on the card's side: the game's own CPU work (60 ms)").Single() != "The game's own CPU work") throw new Exception("CPU cause");
                foreach (var high in new[] { 600, 720, 768, 1080, 1200, 1440 }) { double top = Math.Max(12, high * 0.112), room = high - top - Math.Max(12, high * 0.03); if (top + 1100 * OverlayMath.Fit(1100, room) > high) throw new Exception("runs off a picture " + high + " high"); }
                if (OverlayMath.Fit(500, 800) != 1) throw new Exception("shrunk for nothing");
            });
            step("overlay: below the game's bars, 16:9 as it always was", () =>
            {
                bool near((double Left, double Top, double Room) p, double l, double t, double r) => Math.Abs(p.Left - l) < 0.5 && Math.Abs(p.Top - t) < 0.5 && Math.Abs(p.Room - r) < 0.5;
                foreach (var (w, h) in new[] { (1280.0, 720.0), (1920, 1080), (2560, 1440), (3840, 2160), (2048, 1536), (1600, 1200) }) foreach (var stay in new[] { false, true })
                {
                    double pw = Math.Min(w, h * 16 / 9), ph = pw * 9 / 16, ox = (w - pw) / 2, oy = (h - ph) / 2;   // (the rule before there was a choice, for a 16:9 picture)
                    if (!near(OverlayMath.Place(w, h, 0, stay), ox + Math.Max(12, ph * 0.0295), oy + Math.Max(12, ph * 0.112), ph - Math.Max(12, ph * 0.112) - Math.Max(12, ph * 0.03))) throw new Exception($"16:9 moved at {w}x{h}");
                }
                if (!near(OverlayMath.Place(1600, 1200, 4.0 / 3, false), 35.4, 134.4, 1029.6)) throw new Exception("4:3 with the bars in its own corner");
                var p43 = OverlayMath.Place(1600, 1200, 4.0 / 3, true); if (!near(p43, 26.55, 250.8, 913.2) || p43.Top < 150 + 900 * 114.0 / 1152) throw new Exception($"4:3 with the bars in the middle: {p43}");
                if (OverlayMath.Place(3440, 1440, 43.0 / 18, true) != OverlayMath.Place(3440, 1440, 43.0 / 18, false)) throw new Exception("wider pictures moved");
            });
            step("overlay: rows and card passes that hold still", () =>
            {
                var o = new OverlayLines(); o.Begin(); o.Row("A", null, always: true); o.Row("B", null); if (string.Join(";", o.All) != "R|A|\u2013||") throw new Exception("first: " + string.Join(";", o.All));
                o.Begin(); o.Row("B", "5", "w"); o.Begin(); o.Row("B", null, "w", none: "none"); o.Empty(2); if (string.Join(";", o.All) != "R|B|none||;E;E") throw new Exception("a row that had a number did not stay: " + string.Join(";", o.All));
                var order = new SteadyOrder(); string Of(double a, double b) => string.Join("", order.Of(new Dictionary<string, double> { ["a"] = a, ["b"] = b }));
                if (Of(2, 1.9) != "ab" || Of(1.9, 2) != "ab" || Of(1.5, 2) != "ba" || Of(2, 1.9) != "ba") throw new Exception("two equal ones swap places");
                HookSnapshot snap(float ms) => HookReader.Parse(HookReader.Fake(2, 1, new HookEntry { Name = "phase 47: ray-traced directional shadows", A = ms, Kind = HookReader.Phase }));
                var split = new CardSplit(); if (split.Now(5, 10) != null) throw new Exception("times before any were read"); split.Add(snap(4)); split.Add(snap(6));
                var now = split.Now(5, 8).Value; if (now.Top.Count != 1 || Math.Abs(now.Top[0].Ms - 5) > 1e-3 || Math.Abs(now.Left - 3) > 1e-3) throw new Exception($"mean {now.Top[0].Ms}, left {now.Left}");
            });
            step("overlay: frames shown per second, never counted when nobody told", () =>
            {
                string Shown(Func<int, string> cell, bool tells = true)
                {
                    var f = Path.GetTempFileName();
                    try
                    {
                        File.WriteAllText(f, "TimeInMs,MsBetweenPresents" + (tells ? ",MsUntilTaken" : "") + "\n" + string.Concat(Enumerable.Range(0, 800).Select(i => $"{i * 25},25" + (tells ? "," + cell(i) : "") + "\n")));
                        var lf = new LiveFrames(f); lf.Update(null); return lf.OnScreen(10000) is { } n ? $"{n.Shown:0} of {n.Made:0}" : "not told";
                    }
                    finally { File.Delete(f); }
                }
                void Is(string got, string want) { if (got != want) throw new Exception($"{got}, not {want}"); }
                Is(Shown(i => "16.5"), "40 of 40"); Is(Shown(i => i % 4 == 0 ? "NA" : "16.5"), "30 of 40");
                Is(Shown(i => i % 40 == 0 ? "16.5" : i % 5 == 0 ? "NA" : ""), "1 of 40");   // (the desktop takes one picture a second: seen on Linux with the screens asleep)
                Is(Shown(i => i < 600 ? "" : "16.5"), "40 of 40");   // (listening began 5 s ago)
                Is(Shown(i => ""), "not told"); Is(Shown(i => "", false), "not told");
            });
            step("overlay: live frames (PresentMon's UTF-16 output, read as it grows)", () =>
            {
                var f = Lab.R("selftest-live.csv");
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
            step("PresentMon: --qpc_time_ms before and after the TimeInSeconds header fix, and real seconds", () =>
            {
                var f = Lab.R("selftest-present-units.csv");
                try
                {
                    void Check(string time, bool qpcMs)
                    {
                        var header = time + ",MsBetweenPresents" + (qpcMs ? ",CPUStartQPCTimeInMs" : "");
                        var rows = Enumerable.Range(1, 10).Select(i =>
                            (i * (qpcMs ? 125.0 : 0.125)).ToString(U.Inv) + ",125" + (qpcMs ? "," + (10000 + i * 125) : ""));
                        File.WriteAllLines(f, rows.Prepend(header));
                        var seconds = PerSecond.Count(PmTable.Load(f).Times());
                        if (!seconds.SequenceEqual(new[] { 8, 2 })) throw new Exception(header + ": second-by-second counts " + seconds.Length);
                        var live = new LiveFrames(f); live.Update(null);
                        if (live.Frames.Last().T != 1250 || live.Last(250).Count() != 3) throw new Exception(header + ": live times");
                    }
                    Check("TimeInSeconds", true);
                    Check("TimeInMs", true);
                    Check("TimeInSeconds", false);
                }
                finally { File.Delete(f); }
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

            // Every saved bug report (tests\reports): its asked settings and proof lines through the settings check.
            step("saved bug reports", () =>
            {
                var asm = typeof(CoreChecks).Assembly; var bad = new List<string>(); int n = 0;
                foreach (var name in asm.GetManifestResourceNames().Where(x => x.StartsWith("Ltl.report.")))
                {
                    string text; using (var rd = new StreamReader(asm.GetManifestResourceStream(name))) text = rd.ReadToEnd();
                    var c = Json.Parse(text); n++;
                    var r = SettingsCheck.Run((Json.S(c, "asked") ?? "").Split(',').Select(x => x.Trim()), Json.L(c, "proof").Select(x => x as string).ToList());
                    if (!(Json.At(c, "expect") is Dictionary<string, object> want) || want.Count == 0) bad.Add($"{name}: it does not say what the check should find (\"expect\")");
                    else
                        foreach (var kv in want)
                        {
                            var item = r.Items.FirstOrDefault(i => i.Name == kv.Key); if (item == null) { bad.Add($"{name}: no check is called \"{kv.Key}\""); continue; }
                            bool? got = item.Ok, exp = kv.Value as bool?;
                            if (got != exp) bad.Add($"{name}: {kv.Key} should say {(exp == null ? "can't tell" : exp.Value ? "took effect" : "not in effect")}, the check says {(got == null ? "can't tell" : got.Value ? "took effect" : "not in effect")} ({item.Said})");
                        }
                    var said = Json.S(c, "expect_said"); if (said != null && !r.Items.Any(i => (i.Said ?? "").Contains(said))) bad.Add($"{name}: no reading says \"{said}\"");
                }
                if (n == 0) throw new Exception("no saved reports were built in");
                if (bad.Count > 0) throw new Exception(string.Join("; ", bad));
            });
            step("bug report: a tested build is named by the build, not by its test", () =>
            {
                var run = (Dictionary<string, object>)Json.Parse(@"{""build"":""nb41-vodka090rc2"",""benchmark_build"":""vodka-0.9.0-rc.2""}");
                if (BugReport.UsedBuild(run) != "vodka-0.9.0-rc.2") throw new Exception("named " + BugReport.UsedBuild(run));
                if (BugReport.UsedBuild(Json.Parse(@"{""build"":""old-run""}")) != "old-run") throw new Exception("a run from before the build was recorded lost its name");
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
            step("crash report: holds the whole record, the settings and the end of the game's log, with no name or folder in them", () =>
            {
                var log = Path.Combine(Path.GetTempPath(), "ltl-crash-log-" + Guid.NewGuid().ToString("N") + ".log");
                try
                {
                    File.WriteAllLines(log, Enumerable.Range(1, 200).Select(i => "line " + i).Append(@"ERROR lost C:\Users\someone\Secret stuff\x.pak"));
                    var record = new[] { "crash record of x", "likely cause: y", "game started: 1", "noticed: 2", "card at the end: 98% busy", "windows memory at the end: 40% of the commit limit", "Windows: a", "Windows: b", "exception: 0xc0000005 in larp.exe", Crash.LastLines, "  line 200" };
                    if (!BugReport.Signs(record).Take(5).Any(l => l.StartsWith("exception: "))) throw new Exception("the exception is not among the first lines");
                    var logs = BugReport.CrashLogs(record, new[] { "VICTORY_UPSCALER=dlss", "LARP_USER=Secret Name", @"LARP_DATA=C:\Games\Secret stuff\data" }, log); string text(string name) => logs.First(l => l.Key.StartsWith(name)).Value;
                    if (logs.Count != 3 || !text("Crash record").Contains("exception: ") || text("Crash record").Contains("line 200")) throw new Exception("the record: " + text("Crash record"));
                    if (!text("Settings").Contains("VICTORY_UPSCALER=dlss") || !text("End of").Contains("line 200") || !text("End of").Contains("ERROR lost") || text("End of").Contains("line 100\n")) throw new Exception("the settings or the log's end are wrong");
                    if (logs.Any(l => l.Value.Contains("Secret") || l.Value.Contains("someone"))) throw new Exception("a name or a folder is in it: " + string.Join(" | ", logs.Select(l => l.Value)));
                    // (a game that left no log: the record goes whole)
                    if (!BugReport.CrashLogs(record, new string[0], log + ".none").Single().Value.Contains("line 200")) throw new Exception("the record lost its last lines");
                    // (a yes from before 3.1.0 was to a few log lines)
                    var was = (Lab.Get("SendBugReports", "0"), Lab.Get("ReportsFull", "0"));
                    try { Lab.Set("SendBugReports", "1"); Lab.Set("ReportsFull", "0"); if (BugReport.Full || BugReport.Make("crash", "c", "b", null, "", "", null).ContainsKey("cpu")) throw new Exception("an old yes sends more than it was given for"); }
                    finally { Lab.Set("SendBugReports", was.Item1); Lab.Set("ReportsFull", was.Item2); }
                }
                finally { File.Delete(log); }
            });
            step("bug report scrubber: every short form of an IPv6 address goes, as on the relay; times, versions, ratios and C++ names stay", () =>
            {
                foreach (var (from, to) in new[] {
                    ("listening on ::1 port 80", "listening on <ip> port 80"), ("[::1]:8080", "[<ip>]:8080"), ("addr fe80::1 ok", "addr <ip> ok"), ("dns 2001:db8::5.", "dns <ip>."),
                    ("prefix 2001:db8::/32", "prefix <ip>/32"), ("::ffff:192.168.1.20 x", "<ip> x"), ("64:ff9b::10.1.2.3", "<ip>"), ("2a02:8109::1 at 05:08:26", "<ip> at 05:08:26"),
                    ("at 12:30:45 lab 3.0.1 driver 32.0.15.6614", "at 12:30:45 lab 3.0.1 driver 32.0.15.6614"), ("std::vector and rage::fwEntity, Foo::Bar() and ::Baz", "std::vector and rage::fwEntity, Foo::Bar() and ::Baz"),
                    ("ratio 16:9 and 4:3, time 1:05, 0:00:12.5, frame 12: 3 ms", "ratio 16:9 and 4:3, time 1:05, 0:00:12.5, frame 12: 3 ms"), ("VODKA 0.9.0 rc.2, Lab 2.0.12 to 3.0.0", "VODKA 0.9.0 rc.2, Lab 2.0.12 to 3.0.0") })
                { var got = BugReport.Scrub(from, "maxp", "DESKTOP-ABC"); if (got != to) throw new Exception($"\"{from}\" became \"{got}\""); }
            });
            step("bug report scrubber", () =>
            {
                foreach (var (from, to) in new[] { (@"opened \\?\C:\Users\John Smith\Private Stuff\x.rpf", "opened <path>"), (@"a \\?\D:\Private\a.dll b", @"a <path>\a.dll b"), (@"'\\\\?\\C:\\Users\\John\\a.log'", @"'<path>\a.log'") })
                { var got = BugReport.Scrub(from, "maxp", "DESKTOP-ABC"); if (got != to) throw new Exception($"\"{from}\" became \"{got}\""); }
                var s = BugReport.Scrub(@"E:\Games\GTA 6\Leonida Test Lab\Data\My save\7952987A\settings.ini, C:\Users\maxp\AppData\x\_nvngx.dll on DESKTOP-ABC at 192.168.1.20 mac 00:1A:2B:3C:4D:5E maxp@example.com \\server\share\x S-1-5-21-1-2-3 driver 32.0.15.6614 at 05:08:26 maxp", "maxp", "DESKTOP-ABC");
                foreach (var w in new[] { "Games", "Leonida", "My save", "7952987A", "AppData", "maxp", "DESKTOP-ABC", "192.168", "00:1A", "example.com", "server", "S-1-5" }) if (s.Contains(w)) throw new Exception($"left \"{w}\" in: {s}");
                if (!s.Contains("<path>\\_nvngx.dll") || !s.Contains("32.0.15.6614") || !s.Contains("05:08:26")) throw new Exception("scrubbed too much: " + s);
                if (Os.Name == "Linux")
                    foreach (var line in new[] { "open:/mnt/Games/Secret x/a.log", "LD_LIBRARY_PATH=/opt/Secret/lib:/mnt/Secret/lib", "file:///home/maxp/Secret/x", "~/Secret/a.txt", "$HOME/Secret/a", "/run/media/maxp/Secret", "/home/maxp", "at='/mnt/Secret'", "(/srv/Secret/y.so.1)", "core._home_maxp_Secret_game.1000", "/mnt/Games/Max's Secret/game: not found", "cd /mnt/Secret" })
                        { var got = BugReport.Scrub(line, "maxp", "pop-os"); if (got.Contains("Secret") || got.Contains("maxp")) throw new Exception($"left in \"{line}\": {got}"); }
                foreach (var (from, to) in new[] { (@"saved C:\Users\maxp\My secret plan.txt at 3 s", "saved <path> at 3 s"), (@"C:\a\b.log then foo.txt", @"<path>\b.log then foo.txt") })
                    { var got = BugReport.Scrub(from, "maxp", "pop-os"); if (got != to) throw new Exception($"\"{from}\" became \"{got}\""); }
                if (Os.Name == "Linux") foreach (var line in new[] { "https://github.com/a/b", "60/120 fps", "read/write 4 MB/s", "and/or", "x86_64-unknown-linux-gnu" }) { var got = BugReport.Scrub(line, "maxp", "pop-os"); if (got != line) throw new Exception($"changed \"{line}\": {got}"); }
                if (BugReport.Fingerprint("2.0.8", "DLSS mode", "a-1.0") != BugReport.Fingerprint("2.0.8", "DLSS mode", "a-1.0") || BugReport.Fingerprint("2.0.8", "DLSS mode", "a-1.0") == BugReport.Fingerprint("2.0.9", "DLSS mode", "a-1.0")) throw new Exception("fingerprint");
                var issues = BugReport.Parse("[{\"number\":7,\"title\":\"[auto] bandaid-0.0.4: DLSS mode\",\"state\":\"open\",\"body\":\"fingerprint: x\",\"labels\":[{\"name\":\"auto-report\"},{\"name\":\"build-bug\"}]},{\"number\":8,\"title\":\"[auto] vodka-0.7.1: crash\",\"state\":\"closed\",\"body\":\"\",\"labels\":[{\"name\":\"fixed-in-2.0.9\"}]}]");
                if (BugReport.BuildBug("bandaid-0.0.4", issues)?.Number != 7 || BugReport.BuildBug("bandaid-0.0.40", issues) != null || BugReport.BuildBug("vodka-0.7.1", issues) != null || issues[1].FixedIn != "2.0.9") throw new Exception("issues");
                // the person's own bug or request: scrubbed too, its own fingerprint every time, never merged
                var logs = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("Lab events", @"started E:\Games\GTA 6\Builds\x\victory.exe for maxp") };
                var u1 = BugReport.MakeUser(true, "Play does nothing", @"Clicked Play, see C:\Users\maxp\x.txt", "a-1.0", null, logs); var u2 = BugReport.MakeUser(false, "Play does nothing", "x", "a-1.0", null, logs);
                var ut = Json.Write(u1); foreach (var w in new[] { "Games", "Users" }) if (ut.Contains(w)) throw new Exception($"user report left \"{w}\": " + ut);
                if (Json.S(u1, "kind") != "user-bug" || Json.S(u2, "kind") != "user-request" || Json.S(u1, "fingerprint") == Json.S(u2, "fingerprint") || Json.L(u1, "logs").Count != 1) throw new Exception("user report: " + ut);
            });
            step("the bug button's logs hold the last benchmark's game log", () =>
            {
                var label = "selftest-log-" + Guid.NewGuid().ToString("N"); var log = Lab.R(label + "-ztrx.log"); var err = Lab.R(label + "-ztrx.err");
                try
                {
                    U.Write(log, "printed by the game\r\n"); U.Write(err, string.Join("\r\n", Enumerable.Range(1, 200).Select(i => $@"line {i} " + new string('x', 300) + @" C:\Users\someone\secret.sav")) + "\r\nthe last line\r\n");
                    var logs = BugReport.RecentLogs(null, "x"); var t = logs.FirstOrDefault(l => l.Key.StartsWith("Last benchmark")).Value;
                    if (t == null || !t.Contains("the last line")) throw new Exception("not attached: " + t);
                    if (t.Contains("someone") || t.Length > BugReport.LogMax + 1) throw new Exception("not scrubbed or too long: " + t.Length);
                    if (logs.Count > 8 || logs.Any(l => l.Key.Length > 80)) throw new Exception("more than the relay takes: " + logs.Count);
                }
                finally { File.Delete(log); File.Delete(err); }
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
            step("play endings: a close from outside is not a crash", () =>
            {
                if (!PlayRecord.NormalEnd(143, "Linux") || !PlayRecord.NormalEnd(130, "Linux") || !PlayRecord.NormalEnd(1, "Linux") ||
                    PlayRecord.NormalEnd(137, "Linux") || PlayRecord.NormalEnd(139, "Linux"))
                    throw new Exception("Linux: SIGTERM, SIGINT and exit 1 must be a close from outside; SIGKILL and SIGSEGV are not.");
                if (!PlayRecord.NormalEnd(1, "Windows") || !PlayRecord.NormalEnd(-1, "Windows") || PlayRecord.NormalEnd(143, "Windows") ||
                    PlayRecord.NormalEnd(unchecked((int)0xC0000005), "Windows"))
                    throw new Exception("Windows endings changed.");
                if (PlayRecord.Why(139, "Linux") != "the game read or wrote memory it must not (SIGSEGV)" || PlayRecord.Why(143, "Linux") != "closed from outside" ||
                    PlayRecord.Why(unchecked((int)0xC0000005), "Windows") != "the game read or wrote memory it must not (access violation)")
                    throw new Exception("Crash words changed.");
            });
            step("build packs: an agreed pack gets GitHub's newer copy, never over a hand edit", () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "ltl-packcheck-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    // (a pack names its programs as its system does: with .exe on Windows. Without it this check's own pack was no pack there.)
                    string Pack(string extra) => "name=zz-test\nexe=zz-test" + (Os.Name == "Linux" ? "" : ".exe") + "\nsystem=" + Os.Name.ToLowerInvariant() + "\nenv=ZZ_\n" + extra;
                    var said = new List<string>(); var gh = new Dictionary<string, string> { ["zz-test"] = Pack("shape_size=ZZ_RES\n"), ["zz-other"] = Pack("") };
                    File.WriteAllText(Path.Combine(dir, "zz-test.txt"), Pack(""));        // (from before the refresh: no .github beside it)
                    File.WriteAllText(Path.Combine(dir, "zz-other.txt"), Pack(""));       // (not agreed to: left alone)
                    Func<string, bool> ok = n => n == "zz-test";
                    if (!Packs.Refresh(dir, ok, n => gh[n], said.Add, true) || !File.ReadAllText(Path.Combine(dir, "zz-test.txt")).Contains("shape_size=ZZ_RES"))
                        throw new Exception("the newer copy was not taken: " + string.Join(" | ", said));
                    if (!said.Any(x => x.Contains("+ shape_size=ZZ_RES")) || Directory.GetFiles(Path.Combine(dir, "old")).Length != 1)
                        throw new Exception("the change was not logged by its lines, or the old copy was not kept: " + string.Join(" | ", said));
                    if (Packs.Refresh(dir, ok, n => gh[n], said.Add, false)) throw new Exception("checked again within 6 hours.");
                    gh["zz-test"] = "name=zz-test\n";   // (no programs: not a pack)
                    if (Packs.Refresh(dir, ok, n => gh[n], said.Add, true) || !File.ReadAllText(Path.Combine(dir, "zz-test.txt")).Contains("shape_size")) throw new Exception("a copy that does not read as the pack replaced it.");
                    File.AppendAllText(Path.Combine(dir, "zz-test.txt"), "set=ZZ_MINE=1\n"); gh["zz-test"] = Pack("shape_size=ZZ_RES\nnote=newer\n");
                    if (Packs.Refresh(dir, ok, n => gh[n], said.Add, true) || !File.ReadAllText(Path.Combine(dir, "zz-test.txt")).Contains("ZZ_MINE")) throw new Exception("a pack edited on this PC was replaced.");
                    if (!said.Last().Contains("edited on this PC")) throw new Exception("a hand-edited pack was not named.");
                    if (File.ReadAllText(Path.Combine(dir, "zz-other.txt")) != Pack("")) throw new Exception("a pack not agreed to was changed.");
                    File.WriteAllText(Path.Combine(dir, "zz-win.txt"), "name=zz-win\nexe=zz-win.exe\nsystem=" + (Os.Name == "Linux" ? "windows" : "linux") + "\nenv=ZZ_\n");
                    gh["zz-win"] = File.ReadAllText(Path.Combine(dir, "zz-win.txt")) + "note=newer\n"; File.Delete(Path.Combine(dir, "zz-test.github"));
                    if (!Packs.Refresh(dir, n => n == "zz-win", n => gh[n], said.Add, true) || !File.ReadAllText(Path.Combine(dir, "zz-win.txt")).Contains("note=newer"))
                        throw new Exception("a pack of the other system (a Lab folder both share) was not refreshed: " + said.Last());
                    gh["zz-test"] = null; Func<string, string> down = n => throw new Exception("offline");
                    File.Delete(Path.Combine(dir, "zz-test.github"));   // (the person lets it be replaced again)
                    if (Packs.Refresh(dir, ok, down, said.Add, true) || !said.Last().Contains("stays")) throw new Exception("GitHub out of reach was not said, or changed the pack.");
                }
                finally { try { Directory.Delete(dir, true); } catch { } }
            });
            step("PIX is refused in new queue files", () =>
            {
                if (!QueueCheck.Problems(new[] { "test", "REPO=" + Lab.Root, "PIX=1" }).Any(x => x.StartsWith("PIX=1")) ||
                    QueueCheck.Problems(new[] { "test", "REPO=" + Lab.Root, "PIX=0" }).Any(x => x.Contains("PIX")))
                    throw new Exception("PIX=1 must be refused and PIX=0 (old runs' files) accepted.");
                if (RunTools.KeysFor("WPR + PIX").Any(k => k.StartsWith("PIX"))) throw new Exception("An old PIX run queued again asks for PIX.");
            });
            step("launcher names: play as a word", () =>
            {
                if (!Runner.IsPlayName("Play") || !Runner.IsPlayName("play-x") || !Runner.IsPlayName("Play Series S") ||
                    !Runner.IsPlayName("ltl_play") || Runner.IsPlayName("display") || Runner.IsPlayName("replay"))
                    throw new Exception("A helper such as display.ps1 is taken for a play file.");
            });
            step("a launcher that is a window is known, and not opened (issue #36)", () =>
            {
                foreach (var t in new[] { "$window = [Windows.Markup.XamlReader]::Parse($xaml)", "$Win = [System.Windows.Markup.XamlReader]::Load($reader)", "$form = New-Object System.Windows.Forms.Form",
                    "$f = [System.Windows.Forms.Form]::new()", "$w = New-Object -TypeName System.Windows.Window", "x\r\n[void][System.Windows.Forms.Application]::Run($form)" })
                    if (!Runner.DrawsWindow(t)) throw new Exception("not taken for a window: " + t);
                foreach (var t in new[] { "", "$env:LARP_RT = '1'\r\n& $exe run $game --execute", "$d = New-Object System.Windows.Forms.FolderBrowserDialog\r\nif ($d.ShowDialog() -eq 'OK') { }",
                    "[System.Windows.Forms.MessageBox]::Show('no game')", "# $form = New-Object System.Windows.Forms.Form", "Add-Type -AssemblyName System.Windows.Forms" })
                    if (Runner.DrawsWindow(t)) throw new Exception("taken for a window: " + t);
                DateTime? since = null; var t0 = new DateTime(2026, 12, 23);
                if (Runner.WaitsForClick(true, t0, ref since) || Runner.WaitsForClick(true, t0.AddSeconds(4), ref since)) throw new Exception("a window just opened is taken for one that waits");
                if (Runner.WaitsForClick(false, t0.AddSeconds(4.5), ref since) || Runner.WaitsForClick(true, t0.AddSeconds(6), ref since)) throw new Exception("a window that closed still counts");
                if (!Runner.WaitsForClick(true, t0.AddSeconds(11), ref since)) throw new Exception("a window that stays open is not told");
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
                        "ROUTE=" + route, "INPUT_SCRIPT=" + script, "TIMED=44", "PIX=1", "PIXGPU=1", "WPR=CPU", "LARP_RESOLUTION=1920x1080"
                    }, Lab.Root);
                    File.WriteAllText(route, "changed");
                    File.WriteAllText(script, "changed");
                    var parsed = BenchmarkPreset.Load(name);
                    if (parsed.Mode != "series-s" || !parsed.Settings.SequenceEqual(saved.Settings) ||
                        !parsed.Settings.Contains("TIMED=44") || parsed.Settings.Any(x => x.StartsWith("PIX")) ||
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
                if (!script.Contains("4s press a") || !Runner.UsesMenuInput("deck", false) || !Runner.UsesMenuInput(null, false) ||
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
            step("benchmark preflight", () =>
            {
                var missing = Path.Combine(Lab.Root, Guid.NewGuid().ToString("N"));
                var p = Runner.CheckBenchmark(new[] { "smoke-r1", "REPO=" + missing, "ROUTE=" + missing });
                if (p.Ready || !p.Errors.Any(x => x.Contains("Route file")) || !p.Errors.Any(x => x.Contains("build folder")))
                    throw new Exception("Missing benchmark inputs accepted.");
                if (!Runner.CheckBenchmark(new[] { "prep", "REPO=" + missing, "PREPARE=1" }).Ready)
                    throw new Exception("Benchmark-only prerequisites also blocked preparation.");
            });
            step("no user folder in what is shared", () =>
            {
                foreach (var (from, to) in new[] { (@"C:\Users\Sam\Lab", @"C:\Users\<user>\Lab"), ("{\"dir\":\"C:\\\\Users\\\\Sam\\\\Lab\"}", "{\"dir\":\"C:\\\\Users\\\\<user>\\\\Lab\"}"), ("/home/Sam/ltl, /run/media/Sam", "/home/<user>/ltl, /run/media/<user>"), ("Sam fps, /Samantha/x", "Sam fps, /Samantha/x") })
                    if (U.NoUserFolder(from, "Sam") != to) throw new Exception($"'{from}' became '{U.NoUserFolder(from, "Sam")}'");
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
            step("one Lab folder for both systems", () =>
            {
                var l = new List<string> { @"GameDir=E:\Games\GTA 6", "MinPlay=1", @"Ps5Dir=ps5\files" };
                if (Lab.FolderIn(l, "GameDir", true) != null || Lab.FolderIn(l, "GameDir", false) != @"E:\Games\GTA 6" || Lab.FolderIn(l, "Ps5Dir", true) != "ps5/files") throw new Exception("a folder of the other system is used");
                Lab.SetFolderIn(l, "GameDir", "/mnt/Games/GTA 6", true); if (Lab.FolderIn(l, "GameDir", true) != "/mnt/Games/GTA 6" || Lab.FolderIn(l, "GameDir", false) != @"E:\Games\GTA 6") throw new Exception("after Linux: " + string.Join(" | ", l));
                Lab.SetFolderIn(l, "GameDir", @"D:\GTA", false); if (Lab.FolderIn(l, "GameDir", true) != "/mnt/Games/GTA 6" || Lab.FolderIn(l, "GameDir", false) != @"D:\GTA" || l.Count != 4) throw new Exception("after Windows: " + string.Join(" | ", l));
                var old = new List<string> { "GameDir=/home/a/game" }; if (Lab.FolderIn(old, "GameDir", true) != "/home/a/game") throw new Exception("an earlier Linux line"); Lab.SetFolderIn(old, "GameDir", "/b", true); if (string.Join("|", old) != "LinuxGameDir=/b") throw new Exception("replaced: " + string.Join("|", old));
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
            step("a finished game is never played again", () =>
            {
                // Its result cannot be written (a folder has its file's name, and its row is wrong): the claim on the queue goes all the same, and the status says why.
                var label = "selftest-over-" + Guid.NewGuid().ToString("N"); var cur = Lab.R(label + "-current.txt"); string said = null;
                var blocked = Lab.R(label + "-pending-export.json");
                var facts = new RunFacts { Label = label, Lines = new[] { label }, Started = DateTime.Now, Result = "done", SummaryRow = "another run,time" };
                try
                {
                    U.Write(cur, label); Directory.CreateDirectory(blocked);
                    Runner.Finish(facts, cur, s => said = s);
                    if (File.Exists(cur)) throw new Exception("the test stayed claimed: its game would be played again");
                    if (said == null || !said.StartsWith("not saved")) throw new Exception("the person is not told: " + said);
                }
                finally { if (Directory.Exists(blocked)) Directory.Delete(blocked); File.Delete(cur); }
                RunFacts no(string rejection, string result = "done") => new RunFacts { Label = label, Rejection = rejection, Result = result };
                if (BugReport.NoResult(no("not timed: PresentMon recorded no frames (see x)")) == null) throw new Exception("a test with no frames is not reported");
                foreach (var x in new[] { no(null), no("skipped"), no("the game's window had a person's keyboard or mouse"), no("not counted: shaders were compiled while it flew", "done (not counted: shaders were compiled while it flew; run once more)") })
                    if (BugReport.NoResult(x) != null) throw new Exception("reported, and no bug: " + (x.Rejection ?? "a good run"));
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
                if (!CleanupRules.CompilerTool("Rust") || !CleanupRules.CompilerTool("Microsoft C++ libraries") ||
                    new[] { "RouteBench", "PIX", "PresentMon", "Downloads" }.Any(CleanupRules.CompilerTool))
                    throw new Exception("Compiler cleanup targets changed");
                if (!CleanupRules.CleanupBuild("old", "latest") || CleanupRules.CleanupBuild("old", "") ||
                    new[] { "Latest", "POPSTAR-RR", "vodka-0.7.3", "_port-src" }.Any(b => CleanupRules.CleanupBuild(b, "latest")))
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
            step("newest release, from GitHub's and Forgejo's feeds", () =>
            {
                var hub = Data.NewestRelease("<feed><title>x</title><updated>2026-12-05T00:00:00Z</updated><entry><id>tag:github.com,2008:Repository/1/v3.2</id><updated>2026-12-04T15:07:28Z</updated><link rel=\"alternate\" href=\"https://github.com/o/r/releases/tag/v3.2\"/><title>Version 3.2</title></entry><entry><title>old</title></entry></feed>");
                var forgejo = Data.NewestRelease("<feed><title>Releases</title><entry>\n<title>1.8.6</title>\n<updated>2026-12-19T06:00:54Z</updated>\n<id>11329: https://git.gtahub.st/o/r/releases/tag/v1.8.6</id></entry><entry><title>1.8.5</title><updated>2026-12-18T20:59:56Z</updated></entry></feed>");
                if (hub?.Name != "Version 3.2" || !hub.Page.EndsWith("/v3.2") || forgejo?.Name != "1.8.6" || forgejo.Page != "https://git.gtahub.st/o/r/releases/tag/v1.8.6" || Data.NewestRelease("<feed></feed>") != null) throw new Exception($"{hub?.Name} {hub?.Page}, {forgejo?.Name} {forgejo?.Page}");
            });
            step("a warm-up goes on while shaders are made", () =>
            {
                if (!Runner.IsWarmUp("vodka-warm") || !Runner.IsWarmUp("x-warm2") || Runner.IsWarmUp("warm-r1")) throw new Exception("Warm-ups not told from runs");
                if (!Runner.StillMaking(true, 12, "menu") || Runner.StillMaking(true, 61, "compiling") || Runner.StillMaking(true, null, "compiling")
                    || !Runner.StillMaking(false, null, "compiling") || Runner.StillMaking(false, null, "menu")) throw new Exception("Shader making misjudged");
            });
            step("key scripts in a build's own words", () =>
            {
                var said = KeyScripts.Masks(new[] { "# a comment", "5s stick r 0.6 0", "8s press a", "12.5s press menu", "15s stick r 0 0", "20s stick l 0 -1" });
                if (said.Presses != "4@8,1@12.5" || said.Sticks != "R0.6:0@5+10,L0:-1@20+36000") throw new Exception("Said as: " + said);
                try { KeyScripts.Masks(new[] { "5s dance" }); } catch (InvalidDataException) { return; }
                throw new Exception("An unknown line was dropped without a word");
            });
            step("camera flight by a Lua script", () =>
            {
                var dir = Path.Combine(Lab.Data, "selftest-flight-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    var route = Path.Combine(dir, "route.txt"); var results = Path.Combine(dir, "said.txt"); var told = new List<string>(); var ctl = Path.Combine(dir, "control", "ctl");
                    U.Write(route, "route test\nstart 0\nsettle 2\nzone a 60 # one\nclock 0 10\nweather 0 1632247697\np 0 1 2 3 0 170\np 60 11 2 3 0 -170\n");
                    var flight = new ScriptFlight(Path.Combine(dir, "control"), route, results, told.Add);
                    flight.Poll();
                    var asked = Directory.GetFiles(ctl, "*.req").Single();
                    if (!U.Read(asked).StartsWith("script start ltl-flight.lua alone\n") || !U.Read(asked).Contains("{ 60, 11, 2, 3, 0, -170 }")) throw new Exception("The script was not sent as the game reads it");
                    File.Delete(asked); U.Write(Path.ChangeExtension(asked, ".done"), "refused the title is loading\n"); flight.Poll();
                    System.Threading.Thread.Sleep(2100); flight.Poll();
                    asked = Directory.GetFiles(ctl, "*.req").Single(); File.Delete(asked); U.Write(Path.ChangeExtension(asked, ".done"), "ok\n"); flight.Poll();
                    U.Write(Path.Combine(dir, "control", "events.jsonl"), "{\"t\":5.0,\"kind\":\"note\",\"text\":\"bench route: screen faded in; starting zone 1\"}\n{\"t\":10.5,\"kind\":\"section_begin\",\"name\":\"zone-1\"}\n{\"t\":70.5,\"kind\":\"section_end\",\"name\":\"zone-1\"}\n{\"t\":70.6,\"ki");
                    flight.Poll();
                    var clocks = FlightTrim.Clocks(File.ReadAllLines(results));
                    if (clocks.Count != 1 || clocks[0].Item2 - clocks[0].Item1 != 60 * System.Diagnostics.Stopwatch.Frequency) throw new Exception("The zone's clock was not carried over: " + File.ReadAllText(results));
                    File.AppendAllText(Path.Combine(dir, "control", "events.jsonl"), "nd\":\"script_end\",\"file\":\"ltl-flight.lua\",\"reason\":\"error\"}\n"); flight.Poll();
                    if (!File.ReadAllText(results).Contains("bench route: FAILED: the game ended the flight's script: error")) throw new Exception("A flight that broke off was not told");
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
            step("report #49: Tequila's NVIDIA shader heap is written as the size it asks for", () =>
            {
                var exe = System.Text.Encoding.ASCII.GetBytes(@"MZ..crates\larp-gpu\src\nvprofile.rs..NVIDIA driver profile: the shader heap / DXCache settings are not set, and writing them needs administrator rights..");
                var kind = NvHeapSetting.KindOf(exe);
                // (0x40000000: what the Lab wrote for it before, which must not count as done)
                if (NvHeapSetting.Wanted(kind, 0x40000000) || NvHeapSetting.Target(kind, 0x40000000) != 0x80000000) throw new Exception("read as " + kind);
            });
            Report6Checks.Run(step);   // (GitHub issue #6: frame generation and comparisons)
            Report20Checks.Run(step);   // (GitHub issue #20: the deep view's card seconds and real fps)
            BuildSettingsChecks.Run(step);
            Report28Checks.Run(step);   // (GitHub issue #28: blank card timestamps)
            Report46Checks.Run(step);   // (GitHub issue #46: an added build has the name given to it)
            CommunityChecks.Run(step);   // (the community board: what is shared, and the middle PC)
            FlightTrimChecks.Run(step);   // (a camera flight's PresentMon capture cut to the flight's own frames)
            FocusChecks.Run(step);   // (a game timed in the background and held at a rate not asked for; a launcher's background cap)
            DeepRunningChecks.Run(step);
            DeepResultsChecks.Run(step);
            DeepAgentChecks.Run(step);
            DeepBuildsChecks.Run(step);
            DeepSharedCoreChecks.Run(step);
            DeepFlightTimingChecks.Run(step);
            DeepQueueChecks.Run(step);
            Report47Checks.Run(step);   // (GitHub issue #47: Warm up calls a build's shader command by its help)
            step("comparison workloads", () =>
            {
                var deck = Measurement.Legacy(new[] { "EXTERNAL=deck" });
                var world = Measurement.Legacy(new[] { "EXTERNAL=world" });
                if (world == deck || world != Measurement.Legacy(new[] { "EXTERNAL=world:30", "TIMED=30" }) ||
                    deck == Measurement.Legacy(new[] { "TIMED=44" }) || deck == Measurement.Legacy(new[] { "ROUTE=flight" }) ||
                    deck == Measurement.Legacy(new[] { "LARP_INPUT_SCRIPT=spin.txt" })) throw new Exception("Unmatched workloads");
                var a = new Setup { Mode = "X", Med = 30 };
                var b = new Setup { Mode = "S", Med = 60 };
                if (!Setups.VerdictOf(a, b, out var real).Contains("No performance verdict") || real)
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
                    if (!first.Contains("host: preparing") || !first.Contains("CPU:") || first != anatomy()) throw new Exception("Frame breakdown depends on a previous export");
                    File.WriteAllText(game, "");
                    if (anatomy().Contains("host: preparing")) throw new Exception("Stale log timings");
                    File.WriteAllLines(csv, new[] { "TimeInMs,MsBetweenPresents,MsCPUBusy,MsGPUBusy" }.Concat(Enumerable.Repeat("0,0,14,12", 40)));
                    if (anatomy().Contains("CPU:")) throw new Exception("Invalid frame times counted");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("intel: xess", () =>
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
            });
            step("settings check: nativ64's own log lines, and a setting asked twice judged on the value the game got", () =>
            {
                // real lines of nativ64 1.8.6 on Linux (lx9-pcie, 21 Dec 2026), its launcher asking XeSS, RR off and a cap the test overrode
                var log = new[] {
                    "I +0001.659632 f-      nativ64-run/410506         gpu.dlss_status        what=sr_active mode=quality quality=Quality present=2560x1440 optimal_render=1707x960 sharpness=0.350",
                    "I +0001.692076 f-      nativ64-run/410506         gpu.swapchain          extent=2560x1440 surface_extent=2560x1440 format=44 colour_space=0 mode=immediate images=3",
                    "nativ64-vkx: DLSS started [SR RR], created at 2560x1440 [SR RR]",
                    "I +0022.297624 f2002   gfx_submit/410586          gpu.dlss_status        what=rr_live render=1712x960 max=1712x960 output=2560x1440 rr_preset=0" };
                var switches = new[] { "NATIV64_VKX_RESOLUTION=2560x1440", "NATIV64_VKX_UPSCALER=dlss", "NATIV64_VKX_UPSCALER_SCALE=0.6667", "NATIV64_VKX_DLSS_RR=on",
                    "NATIV64_VKX_UPSCALER=xess   (from its launcher)", "NATIV64_VKX_FRAME_RATE=60   (from its launcher)", "NATIV64_VKX_DLSS_RR=off   (from its launcher)" };
                var asked = SettingsCheck.AsGiven(switches, new[] { "NATIV64_VKX_FRAME_RATE=240" }, new[] { "NATIV64_VKX_ADAPTIVE_RES=off" });
                var kept = SettingsCheck.Asked(asked);
                if (!kept.Contains("NATIV64_VKX_UPSCALER=dlss") || kept.Contains("NATIV64_VKX_UPSCALER=xess") || !kept.Contains("NATIV64_VKX_FRAME_RATE=240") || !kept.Contains("NATIV64_VKX_DLSS_RR=on"))
                    throw new Exception("not the values the game got: " + string.Join(", ", kept));
                var r = SettingsCheck.Run(asked, log);
                foreach (var name in new[] { "Upscaler / RR", "Upscaler mode", "Picture size" })
                    if (r.Items.First(i => i.Name == name).Ok != true) throw new Exception(name + " not confirmed from nativ64's log: " + r.Why);
                if (r.Upscaler?.Rr != true || r.Upscaler?.Mode != "quality") throw new Exception("nativ64's DLSS: RR " + r.Upscaler?.Rr + ", mode " + r.Upscaler?.Mode);
                if (SettingsCheck.Run(new[] { "NATIV64_VKX_RESOLUTION=1920x1080" }, log).Items.First(i => i.Name == "Picture size").Ok != false) throw new Exception("a 1080p ask passed on a 1440p picture");
            });
            step("disk room: shader preparation, warm-ups and runs never fill a disk", () =>
            {
                var folder = Path.Combine(Path.GetTempPath(), "not-made-yet", "cache");
                if (DiskRoom.Short(new[] { folder }, 5, d => 6L << 30) != null) throw new Exception("6 GB free held against a 5 GB need");
                var why = DiskRoom.Short(new[] { null, "", folder }, 5, d => 3L << 30);
                if (why == null || !why.Contains("3.0 GB free") || !why.Contains(folder)) throw new Exception("3 GB free not said: " + why);
                if (DiskRoom.Short(new[] { folder }, 5, d => null) != null) throw new Exception("a disk that can't be read stopped a run");
            });
            step("NVIDIA shader-heap warning in a game's log", () =>
            {
                // real lines from runs of 16 Dec 2026 (Popstar, VODKA 0.7.6) and a run that had the setting
                if (!HeapNote.LogSaysMissing("2026-12-15T21:00:00Z INFO larp_hle::settings: nvidia         shader heap: 512 MiB, the driver's default (`larp nv-profile` raises it)")
                    || !HeapNote.LogSaysMissing("WARN larp_gpu::nvprofile: NVIDIA driver profile: the shader heap setting is not set, and writing it needs administrator rights: run `larp nvprofile` as administrator once setting=0x001abc0f bit=0x40000000 why=\"NvAPI_DRS_SetSetting: status -137\"")
                    || HeapNote.LogSaysMissing("nvidia         shader heap: 2048 MiB, from the driver profile"))
                    throw new Exception("Game-log warning not told.");
            });
            step("fork recognised", () =>
            {
                Func<string, string> pre = t => Engine.PrefixIn(System.Text.Encoding.ASCII.GetBytes(t));
                if (pre("x\0ZZTOP_GAME_DIR\0y ZZTOP_GAME_DIR --execute NOPE_GAME_DIR") != "ZZTOP_" || pre("ZZTOP_GAME_DIR") != "" || pre("--execute MY_ZZTOP_GAME_DIRS") != "") throw new Exception("a fork's settings prefix is not read from its program");
            });
            step("fork recognised: its built-in ultrawide add-on, with no pack", () =>
            {
                // (a program of this system: an .exe on Windows, an ELF program elsewhere; 1 MB at least, as Probe asks)
                var dir = Path.Combine(Path.GetTempPath(), "ltl-fork-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    Func<string, string, Engine> made = (name, words) =>
                    {
                        var b = new byte[(1 << 20) + 4096]; b[0] = 0x7F; b[1] = (byte)'E'; b[2] = (byte)'L'; b[3] = (byte)'F'; b[16] = 2;
                        var t = System.Text.Encoding.ASCII.GetBytes(words); Array.Copy(t, 0, b, 4096, t.Length);
                        var f = Path.Combine(dir, name + (Os.Name == "Linux" ? "" : ".exe")); File.WriteAllBytes(f, b);
                        // (on the window's thread a program's words are read in the background and the page drawn again: here they are read first)
                        ExeWords.Has(f, "uw-options.ini", true); ExeWords.Has(f, "ZZTOP_ULTRAWIDE", true); return Engine.Probe(f);
                    };
                    var with = made("zztop", "run --execute\0ZZTOP_GAME_DIR\0ignored.ZZTOP_ULTRAWIDEultrawide on\0ultrawide\\uw-options.ini\0");
                    if (with == null || with.Env != "ZZTOP_") throw new Exception("the fork was not recognised");
                    if (with.Ultrawide != "ZZTOP_ULTRAWIDE") throw new Exception("its ultrawide switch was not found: " + (with.Ultrawide ?? "none"));
                    // (a switch of another kind with the same start, as LMB's LARP_ULTRAWIDE_LETTERBOX, and no options file: no add-on)
                    var without = made("zzbox", "run --execute\0ZZTOP_GAME_DIR\0ZZTOP_NO_LETTERBOXZZTOP_ULTRAWIDE_LETTERBOX\0");
                    if (without == null || without.Ultrawide != null) throw new Exception("a fork without the add-on was given its switch");
                }
                finally { try { Directory.Delete(dir, true); } catch { } }
            });
            step("crash causes", () =>
            {
                Action<string, string> must = (rec, part) => { var c = Crash.Cause(rec) ?? "(none)"; if (!c.Contains(part)) throw new Exception($"expected '{part}', got '{c}'"); };
                must("display driver (Display 4101, 10:00:00): Display driver nvlddmkm stopped responding and has successfully recovered.", "driver reset");
                must("card at the end: 90% busy, the game held 16000 MB of video memory (98% of the card's 16303 MB)\nexception: 0x887a0005 in d3d12.dll (10:00:00)", "video memory ran out");
                must("exception: 0xc0000005 in nvwgf2umx.dll (10:00:00)", "the graphics driver (nvwgf2umx.dll) read or wrote");
                must("exception: 0xc0000005 in game-image-1.dll (10:00:00)", "the build's own code (game-image-1.dll)");
                // (the makers' upscaler files start with their names too: FSR's and DLSS's are not the driver)
                must("exception: 0xc0000005 in amd_fidelityfx_upscaler_dx12.dll (10:00:00)", "the upscaler (amd_fidelityfx_upscaler_dx12.dll)");
                must("exception: 0xc0000005 in nvngx_dlss.dll (10:00:00)", "the upscaler (nvngx_dlss.dll)");
                must("exception: 0xc0000005 in libxess.dll (10:00:00)", "the upscaler (libxess.dll)");
                must("exception: 0xc0000005 in amdxc64.dll (10:00:00)", "the graphics driver (amdxc64.dll)");
                must("exception: 0xc0000005 in atidxx64.dll (10:00:00)", "the graphics driver (atidxx64.dll)");
                must("windows memory at the end: 97% of the commit limit", "ran out of memory");
                must("last lines of the game's own output:\n  thread 'main' panicked at src/x.rs", "panic");
                must("the game's own crash report: nativ64: fatal SIGSEGV (11) at address 0x3e80005fa70, rip 0x794b360a0ac2\nlast lines of the game's own output:\n  nativ64: rip 0x794b360a0ac2", "read or wrote memory it must not (SIGSEGV), by its own crash report (it caught");
                {
                    var f = Path.Combine(Path.GetTempPath(), $"ltl-own-{Environment.ProcessId}.txt");
                    File.WriteAllLines(f, new[] { "[gfx] frame 5571", "nativ64: fatal SIGSEGV (11) at address 0x3e8, rip 0x7940", "nativ64: access violation: read of 0x3e8 (unreadable)", "nativ64: thread 388799 \"nativ64-run\"", "nativ64: rax 0xfffffffffffffffc", "nativ64: rip 0x7940" });
                    var r = Crash.OwnReport(new[] { f }); File.Delete(f);
                    if (r.Count != 3 || !r[0].Contains("fatal SIGSEGV") || !r[2].Contains("thread")) throw new Exception("a game's own crash report is not read right: " + string.Join(" | ", r));
                    if (Crash.OwnReport(new[] { "/nonexistent/x" }).Count != 0) throw new Exception("a missing log gave a crash report");
                }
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
                {   // the Linux recorder's file: "game" waits 2 ms for "other", runs 1 ms, is pushed off for 3 ms by a thread of the kernel, and reads 4096 bytes in 5 ms
                    var by = new List<byte>(); Action<object[]> num = v => { foreach (var o in v) by.AddRange(o is ulong u ? BitConverter.GetBytes(u) : o is int i ? BitConverter.GetBytes(i) : o is ushort h ? BitConverter.GetBytes(h) : (byte[])o); };
                    Func<string, int, byte[]> txt = (s, n) => { var b = new byte[n]; System.Text.Encoding.ASCII.GetBytes(s).CopyTo(b, 0); return b; };
                    Action<int, int, object[]> rec = (type, misc, v) => { int at = by.Count; num(new object[] { type, (ushort)misc, (ushort)0 }); num(v); int n = by.Count - at; by[at + 6] = (byte)n; by[at + 7] = (byte)(n >> 8); };
                    Action<int, int, int, string> comm = (misc, pid, tid, n) => rec(3, misc, new object[] { pid, tid, txt(n, 16), pid, tid, 0ul, 0, 0, 0ul });
                    Action<int, double, int, int, object[]> ev = (kind, ms, pid, tid, v) => rec(9, 0, new object[] { (ulong)kind, 0ul, pid, tid, (ulong)((ms + 1) * 1e6), 0, 0 }.Concat(v).ToArray());
                    Func<int, int, int, object[]> sw = (from, state, to) => new object[] { 0ul, 60, txt("", 24), from, 0, (ulong)state, txt("", 16), to };
                    num(new object[] { txt("PERFILE2", 8), 16ul }); string[] kinds = { "cpu-clock", "sched:sched_switch", "sched:sched_waking", "raw_syscalls:sys_enter", "raw_syscalls:sys_exit", "filemap:mm_filemap_add_to_page_cache" };
                    for (int i = 0; i < kinds.Length; i++) { rec(64, 0, new object[] { 0, 8, (ulong)i }); rec(78, 0, new object[] { 2ul, (ulong)i, txt(kinds[i], 48) }); }
                    Action<ulong, string> map = (off, n) => rec(10, 0, new object[] { 7, 7, 0ul, 4096ul, off, 0, 0, 0ul, 0ul, 1, 2, txt(n, 16), 7, 7, 0ul, 0, 0, 0ul }); map(0, "ltl-game"); map(5 << 12, "/g/world.pak");
                    comm(2, 7, 7, "game"); comm(2, 7, 8, "other"); comm(1, 3, 3, "kworker/3:1");
                    ev(1, 0, 7, 7, sw(7, 1, 8)); ev(2, 2, 7, 8, new object[] { 40, txt("", 24), 7, 0, 0 }); ev(1, 2, 7, 8, sw(8, 1, 7)); ev(0, 2.5, 7, 7, new object[] { 0ul }); ev(1, 3, 7, 7, sw(7, 0, 3)); ev(1, 6, 3, 3, sw(3, 1, 7));
                    ev(3, 7, 7, 7, new object[] { 24, txt("", 8), 17ul, 5ul }); ev(5, 8, 7, 7, new object[] { 40, txt("", 8), 1ul, 0ul, 0ul, 0, 0 }); ev(4, 12, 7, 7, new object[] { 24, txt("", 8), 17ul, 4096ul });
                    var pf = Lab.R("selftest.perf"); File.WriteAllBytes(pf, by.ToArray()); var read = PerfData.Read(pf, "game"); File.Delete(pf);
                    foreach (var want in new[] { "wait,7,game,other,2.0,1", "stolen,Linux (kworker),1,3.0", "file,/g/world.pak,1,0.00,5.0,5.0", "thread,7,game,1.0,2.0,3.0" }) if (!read.Threads.Contains(want)) throw new Exception("Linux recording: no \"" + want + "\" in " + string.Join(" / ", read.Threads));
                    if (!read.Cpu.Single().StartsWith("game (7), 1, 100.000,")) throw new Exception("Linux recording: " + string.Join(" / ", read.Cpu));
                }
                {   // memory taken and given back: a range kept free becomes memory in two parts, one block is moved, one is given back in its middle, the heap grows
                    var m = new MemoryBlocks(); const ulong page = 4096, a = 0x10000000, b = 0x20000000, c = 0x30000000; long pages(string who) => m.Places.Where(p => p.Site == who).Sum(p => p.Held) / 4096;
                    m.Map(a, 100 * page, false, "keeps"); if (m.Now != 0) throw new Exception("memory: a range only kept free counted as memory");
                    m.Rights(a, 10 * page, true, "x"); m.Rights(a + 5 * page, 10 * page, true, "y"); m.Map(b, 8 * page - 1, true, "x"); m.Unmap(b + 2 * page, 3 * page); m.Move(b, 2 * page, c, 6 * page, "z"); m.Heap(0x1000, "h"); m.Heap(0x4000, "h"); m.Heap(0x3000, "h"); m.Rights(0x7000000, page, true, "file");
                    var said = $"x {pages("x")}, y {pages("y")}, z {pages("z")}, heap {pages("h")}, not seen before {pages("file")}, now {m.Now / 4096}, most {m.Most / 4096}"; if (said != "x 13, y 5, z 6, heap 2, not seen before 0, now 26, most 27") throw new Exception("memory: " + said);
                }
                {   // frame generation: starts of new frames twice as far apart as frames shown give it away; a plain run does not
                    var pres = Enumerable.Repeat(17.0, 300).ToList(); var sim2 = Enumerable.Repeat(34.0, 150).ToList(); var sim1 = Enumerable.Repeat(34.0, 300).ToList(); var pres1 = Enumerable.Repeat(34.0, 300).ToList();
                    if (FrameGen.FromPresents(pres, sim2, 300) == null || FrameGen.FromPresents(pres1, sim1, 300) != null || FrameGen.FromLog(new[] { "frame generation by DLSS available: at most 5 generated (6x)" }) != null || FrameGen.FromLog(new[] { "frame generation by DLSS at the start, 1 generated to each frame (2x)" }) == null || FrameGen.FromLog(new[] { "DLSS frame generation: multi frame generation unlock (up to 4x on RTX 40) on=false" }) != null || FrameGen.FromLog(new[] { "settings frame_generation = 2x (now default)" }) != null) throw new Exception("frame generation: a wrong verdict");
                }
                {   // the build's own pass timer: two reports averaged, a kind missing from one counts 0 there
                    var cl = new[] { "2026-01-01T00:00:01Z  INFO larp_gpu::cardzones: the card's time by what ran (LARP_CARD_TIMES), per frame over 60 frames: graphics queue 20.00 ms in 50 kinds, compute queue 4.00 ms in 9 kinds, 0.0 marks not taken (list full); the heaviest as ms a frame (stretches a frame, the longest stretch in ms): rt shadows 6.000 (1.0, 7.500); upscaler 2.000 (1.0, 2.100); the draws of all pipelines by their last stage's program (the pixel program where there is one), the heaviest thirty of 3 as ms a frame: ps1 1.000",
                        "2026-01-01T00:00:02Z  INFO larp_gpu::cardzones: the card's time by what ran (LARP_CARD_TIMES), per frame over 60 frames: graphics queue 22.00 ms in 50 kinds, compute queue 4.00 ms in 9 kinds, 0.0 marks not taken (list full); the heaviest as ms a frame (stretches a frame, the longest stretch in ms): rt shadows 8.000 (1.0, 9.000)" };
                    var cr = CardTimes.Read(cl, null, null); if (cr.Lines != 2 || Math.Abs(cr.Graphics - 21) > 1e-9 || cr.Kinds[0].Name != "rt shadows" || Math.Abs(cr.Kinds[0].Ms - 7) > 1e-9 || Math.Abs(cr.Kinds[1].Ms - 1) > 1e-9 || cr.Kinds[0].Longest != 9) throw new Exception("card times: wrong sums");
                }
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
            step("radeon gpu profiler", () =>
            {
                var a = Rgp.Args(@"C:\g\victory.exe", @"C:\r\x.rgp");
                if (a != "--mode profiling --process \"victory\" --output \"C:\\r\\x.rgp\" --rgp-capture-mode frame") throw new Exception("CLI arguments: " + a);
                if (!RunTools.KeysFor("RGP").Contains("RGP=1") || !RunTools.ToolKey.IsMatch("RGP=1")) throw new Exception("queue key");
                if (RunTools.SetName(new[] { "RGP", "PIX", "WPR" }) != "WPR + PIX + RGP") throw new Exception("tool set order");
                if (!RunTools.IsCapture("rgp") || RunTools.Offered("rgp") != Rgp.CardIsAmd()) throw new Exception("offered only with an AMD card");
                if (!System.Text.RegularExpressions.Regex.IsMatch("https://gpuopen.com/download/RadeonDeveloperToolSuite-2026-10-02-1872.zip", Tools.Every.First(t => t.Id == "rgp").LinkPattern)) throw new Exception("download link pattern");
            });
            step("Linux and Windows results are kept apart", () =>
            {
                string id = Guid.NewGuid().ToString("N"), win = "selftest-win-" + id, old = "selftest-old-" + id, lin = "selftest-lin-" + id;
                try
                {
                    File.WriteAllText(Lab.R(win + "-tools.txt"), "set=\r\nos=Windows\r\n"); File.WriteAllText(Lab.R(old + "-tools.txt"), "set=\r\n"); File.WriteAllText(Lab.R(lin + "-tools.txt"), "set=\r\nos=Linux\r\n");
                    if (RunTools.Of(win) != "" || RunTools.Of(old) != "") throw new Exception("a Windows run, or one from before 3.0, left its board");
                    if (RunTools.Of(lin) != RunTools.PlainOn("Linux") || RunTools.Shown(RunTools.Of(lin)) == RunTools.Shown("")) throw new Exception("a Linux run is on Windows' board");
                    if (!(RunTools.Mismatch(RunTools.Of(lin), RunTools.Of(win)) ?? "").Contains("Linux")) throw new Exception("a comparison does not name the systems");
                    RunKind Kind(string l) => new RunKind { Label = l, Work = "v1/spin", Console = "Series X", Method = "PresentMon", Tools = RunTools.Of(l) };
                    if (RunKind.Differ(new[] { Kind(win), Kind(old) }) != null) throw new Exception("two Windows runs called different");
                    if (RunKind.Differ(new[] { Kind(win), Kind(lin) }) == null || Kind(win).Key == Kind(lin).Key) throw new Exception("a Linux and a Windows run called alike");
                }
                finally { foreach (var l in new[] { win, old, lin }) File.Delete(Lab.R(l + "-tools.txt")); RunTools.ResetCache(); }
            });
            step("env block", () => { var b = EnvBlock.With(new Dictionary<string, string> { ["VICTORY_X"] = "1" }); if (!b.Contains("VICTORY_X=1")) throw new Exception("bad"); });
            step("frame gen log, runtimes", () =>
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
                if (Runtimes.ComponentsFor(new Card { Vendor = "amd" }) != "D3D12,FSR,SDL3") throw new Exception("amd components");
                if (Runtimes.ComponentsFor(new Card { Vendor = "nvidia" }) != "D3D12,DLSS,Streamline,SDL3") throw new Exception("nvidia components");
                var rdir = Path.Combine(Lab.Root, "selftest-rt"); Directory.CreateDirectory(Path.Combine(rdir, "scripts"));
                var rexe = Path.Combine(rdir, "vodka.exe"); File.WriteAllText(rexe, ""); File.WriteAllText(Path.Combine(rdir, "scripts", "get-runtimes.ps1"), "");
                if (Os.Name == "Linux" ? Runtimes.ScriptOf(rexe) != null || Runtimes.Missing(rexe) : Runtimes.ScriptOf(rexe) == null || !Runtimes.Missing(rexe)) throw new Exception("missing D3D12Core not detected");
                Directory.CreateDirectory(Path.Combine(rdir, "D3D12")); File.WriteAllText(Path.Combine(rdir, "D3D12", "D3D12Core.dll"), "");
                if (Runtimes.Missing(rexe)) throw new Exception("present D3D12Core flagged missing");
                // (the game is told where its downloaded upscaler files are, as its own launcher tells it: only the folders that hold their file)
                Directory.CreateDirectory(Path.Combine(rdir, "dlss")); File.WriteAllText(Path.Combine(rdir, "dlss", "nvngx_dlss.dll"), ""); Directory.CreateDirectory(Path.Combine(rdir, "fsr"));
                var told = string.Join(";", Runtimes.Folders(rexe, "LARP_").Select(kv => kv.Key + "=" + kv.Value));
                if (told != (Os.Name == "Linux" ? "" : "LARP_DLSS_PATH=" + Path.Combine(rdir, "dlss"))) throw new Exception("the folders of a build's runtimes: " + told);
                // (a download that stopped after DirectX, or a card of another maker since: the card's own upscaler is still to be fetched)
                const string fetches = "param([string[]]$Components = @('D3D12','FSR','DLSS','XeSS'))";
                if (!Runtimes.LacksUpscaler(fetches, new[] { rdir }, "amd")) throw new Exception("an AMD card without the FSR files: not noticed");
                if (Runtimes.LacksUpscaler(fetches, new[] { rdir }, "nvidia")) throw new Exception("DLSS files that are there: taken as missing");
                if (Runtimes.LacksUpscaler("param($Components = @('D3D12'))", new[] { rdir }, "amd")) throw new Exception("a build whose script has no FSR: asked for it");
                File.WriteAllText(Path.Combine(rdir, "fsr", "amd_fidelityfx_loader_dx12.dll"), "");
                if (Runtimes.LacksUpscaler(fetches, new[] { rdir }, "amd")) throw new Exception("FSR files that are there: taken as missing");
                if (Runtimes.LacksUpscaler(fetches, new[] { rdir }, "")) throw new Exception("an unknown card: asked for an upscaler");
                Directory.Delete(rdir, true);
            });
            step("analysis: the card timer's parts, the upload traffic, the files read and a card crash each have their category (what has none lands in Setup)", () =>
            {
                foreach (var (title, want) in new[] { ("Where the card's time goes (the Lab's card timer)", "Graphics card"), ("Where the card's time goes, pass by pass", "Graphics card"), ("The card's time by the game's own passes (Lab hook)", "Graphics card"),
                    ("What the card was given (Lab's card timer)", "Graphics card"), ("Stutters and what happened in them (Lab's card timer)", "Frames"), ("Upload traffic: data loaded while timed", "Inside the frame"),
                    ("Files the game read", "Memory and disk"), ("The graphics card crashed", "Problems"), ("Where the frame's time goes (PresentMon)", "Frames"), ("Graphics card counters", "Graphics card"),
                    ("How it was started", "Setup"), ("This PC at the time", "Setup"), ("Loading and the shader cache", "Setup"), ("Windows settings that matter", "Setup"), ("How it was built", "Setup") })
                    if (Analysis.CategoryOf(title) != want) throw new Exception($"\"{title}\" is in {Analysis.CategoryOf(title)}, not {want}");
            });
            step("a run's last line in the events says how it ended once (not \"done (done (...))\")", () =>
            {
                var l = Runner.DoneLine("a-r1", "done (external: timed by PresentMon from 117 s, 02:22 in all)");
                if (l != "done: a-r1 (external: timed by PresentMon from 117 s, 02:22 in all)") throw new Exception(l);
                if (Runner.DoneLine("b", "not run: no game") != "done: b (not run: no game)") throw new Exception(Runner.DoneLine("b", "not run: no game"));
            });
        }

        // What the runner decides a game is doing, and whether it is making shaders: in both the regression checks and the self test.
        static void WatchChecks(Action<string, Action> step, List<string> log)
        {
            step("a run is over only when its last status says so, never while a camera flight's capture is finishing", () =>
            {
                foreach (var (st, over) in new[] { ("done (external: timed by PresentMon from 117 s, 02:22 in all)", true), ("external: timed by PresentMon for 30 s", true), ("not run: no game", true), ("build failed", true), ("not done: no game was built", true),
                    ("Flight done: PresentMon finishing (96%, 04:10)", false), ("Writing the results (99%, 04:20)", false), ("waiting: fps timing needs Windows' permission (press Start tests)", false), ("Report pending after an error: the disk is full, not done", false), ("", false) })
                    if (Data.Over(st) != over) throw new Exception($"\"{st}\" is read as {(over ? "still going" : "over")}");
            });
            step("a run done again under its name is read again, never shown with its earlier try's frames", () =>
            {
                // (each run's answers were kept until the Lab closed, also when the run was repeated and its files were new)
                var label = "selftest-again-" + Guid.NewGuid().ToString("N"); var pm = Lab.R(label + "-presentmon.csv"); var sum = Lab.R("summary.csv"); bool made = !File.Exists(sum);
                void Try(double ms)
                {
                    File.WriteAllLines(pm, new[] { "CPUStartTimeInMs,MsBetweenPresents" }.Concat(Enumerable.Range(0, 100).Select(i => U.F(i * ms, "0.0") + "," + U.F(ms, "0.0"))));
                    RunRecovery.Publish(new RunFacts { Label = label, Lines = new[] { label }, Started = DateTime.Now, Result = "done (external: timed)" });
                }
                try
                {
                    if (made) U.Write(sum, "label,when\r\n");
                    foreach (var ms in new[] { 20.0, 40.0 })
                    {
                        Try(ms); var f = Data.FramesOf(label); var p = Data.PmStats(label);
                        if (f == null || f.Ms[0] != ms) throw new Exception($"frames of {ms} ms are shown as {(f == null ? "none" : U.F(f.Ms[0], "0.0"))}");
                        if (p == null || Math.Abs(p[0] - 1000 / ms) > 0.01) throw new Exception($"{1000 / ms} fps is shown as {(p == null ? "none" : U.F(p[0], "0.0"))}");
                    }
                }
                finally
                {
                    foreach (var f in Directory.GetFiles(Lab.Results, label + "*")) File.Delete(f); if (made) File.Delete(sum);
                    var kept = Lab.R("pm-cache.csv"); if (File.Exists(kept)) File.WriteAllLines(kept, File.ReadAllLines(kept).Where(l => !l.StartsWith(label + ",")));
                    var dir = Path.Combine(Lab.Export, Report.BuildName(label)); if (dir.Contains("selftest-again-") && Directory.Exists(dir)) Directory.Delete(dir, true);
                }
            });
            step("a name the Test Lab makes itself is always free, also for a second test in the same minute", () =>
            {
                // (the name is the build and the time to the minute: "Queue it" refused the Lab's own name for the second test)
                var name = "selftest-name-" + Guid.NewGuid().ToString("N"); var held = Lab.R("queue-held"); bool made = !Directory.Exists(held); var f = Path.Combine(held, name + ".txt");
                void Is(string want) { var got = Data.FreeName(name); if (got != want) throw new Exception($"{got} instead of {want}"); }
                try
                {
                    Is(name);
                    File.WriteAllText(Lab.R(name + "-r1-status.txt"), "done"); Is(name + "_2");
                    if (Data.NameUsed(name + "_2")) throw new Exception("a free name counts as used");
                    Directory.CreateDirectory(held); File.WriteAllText(f, name + "_2-warm\r\n"); Is(name + "_3");
                    if (!Data.NameUsed(name)) throw new Exception("a used name counts as free");
                }
                finally { File.Delete(Lab.R(name + "-r1-status.txt")); if (File.Exists(f)) File.Delete(f); if (made && Directory.Exists(held)) Directory.Delete(held); }
            });
            step("benchmark again: a repeated run's own marks are not copied to the new test", () =>
            {
                // (REDO=2 or RETRY=1 copied along: the new test is never run again after a touched mouse, and one crash sets the build aside)
                var key = "selftest-marks-" + Guid.NewGuid().ToString("N"); var sw = Lab.R(key + "-r1-switches.txt"); var tree = Path.Combine(Path.GetTempPath(), key); Directory.CreateDirectory(tree);
                try
                {
                    File.WriteAllLines(sw, new[] { "REPO=" + tree, "ARGS=--console series-x", "VODKA_VSYNC=0", "LAUNCHER=capture", "FROM=x", "RETRY=1", "REDO=2" });
                    var lines = Setups.AgainLines(new Setup { Key = key, Mode = "X", Labels = key + "-r1" }, 2, "again", out var problem);
                    if (lines == null) throw new Exception(problem);
                    if (lines.FirstOrDefault(l => Regex.IsMatch(l, "^(REDO|RETRY|FROM)=")) is string mark) throw new Exception(mark + " was copied");
                    if (!lines.Contains("LAUNCHER=1") || !lines.Contains("VODKA_VSYNC=0")) throw new Exception("settings lost: " + string.Join(" ", lines));
                }
                finally { File.Delete(sw); Directory.Delete(tree, true); }
            });
            // (1000 frames: 985 of 10 ms, 10 of 25 ms and 5 of 50 ms; every other check only used even runs, where any wrong low passes)
            step("1% low, 0.1% low and stutters are counted from the slow frames", () =>
            {
                var csv = Path.Combine(Lab.Root, "lows.csv"); var t = 0.0;
                File.WriteAllLines(csv, new[] { "Application,TimeInMs,MsBetweenPresents" }.Concat(Enumerable.Range(0, 1000).Select(i => { var ms = i % 200 == 199 ? 50 : i % 100 == 50 ? 25 : 10; t += ms; return $"game.exe,{t.ToString(U.Inv)},{ms}"; })));
                var st = Frames.Stats(csv); var got = string.Join(" ", new[] { "frames", "fps_median", "fps_1pct_low", "fps_01pct_low", "stutters" }.Select(k => Convert.ToString(st[k], U.Inv)));
                if (got != "1000 100 40 20 15") throw new Exception("1000 frames with 15 slow ones read as " + got);
            });
            step("quotes, backslashes and line breaks come back from json as written", () =>
            {
                var said = "a \"quoted\" C:\\new\\tab\nline two\t\u0001 \u00e9"; var back = Json.S(Json.Parse(Json.Write(new Dictionary<string, object> { { "said", said } })), "said");
                if (back != said) throw new Exception("came back as " + back);
            });
            step("a run file that says a setting twice, two ways, is refused", () =>
            {
                List<string> bad(params string[] more) => QueueCheck.Problems(new[] { "twice-r1", "REPO=C:\\build" }.Concat(more).ToArray());
                if (bad("RGP=0", "RGP=0").Count > 0) throw new Exception("the same line twice was refused: " + bad("RGP=0", "RGP=0")[0]);
                if (!bad("RGP=0", "RGP=1").Any(x => x.StartsWith("RGP is there twice"))) throw new Exception("RGP=0 and RGP=1 in one file went through");
                if (!bad("ARGS=--console=series-x --console=series-s").Any(x => x.Contains("--console twice"))) throw new Exception("--console twice went through (the game stops at once)");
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
                // (loading pictures taking turns over an idle card: nowhere in this one is the world)
                using (var rd = new StreamReader(asm.GetManifestResourceStream("Ltl.rec.nativ64-loading.csv") ?? throw new Exception("no recording nativ64-loading")))
                    if (GameWatch.Replay(rd.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))[0] is double at && at >= 0) throw new Exception($"nativ64-loading: its loading pictures were taken for the world at {at:0} s");
                using (var rd = new StreamReader(asm.GetManifestResourceStream("Ltl.rec.light-world.csv") ?? throw new Exception("no recording light-world")))   // (a world that keeps a strong card only a tenth busy: the test game, nothing being loaded)
                    if (!(GameWatch.Replay(rd.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))[0] is double seen && seen > 0 && seen < 60)) throw new Exception("light-world: the world was not seen");
                log.Add($"      {expect.Count + 2} recorded runs: world and settled told at the right moments");
            });
            step("repeats named by hand (name-a, name-b, name-c) are one setup where all they ran with is the same", () =>
            {
                KeyValuePair<string, string> R(string label, string same) => new KeyValuePair<string, string>(label, same);
                string Told(params KeyValuePair<string, string>[] runs) { var m = Data.HandRepeats(runs); return string.Join(",", m.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + ">" + k.Value)); }
                var got = Told(R("nb-deck-vodka-a", "x"), R("nb-deck-vodka-b", "x"), R("nb-deck-vodka-c-r1", "x"), R("other-a", "x"), R("lone", "x"));
                if (got != "nb-deck-vodka-a>nb-deck-vodka,nb-deck-vodka-b>nb-deck-vodka,nb-deck-vodka-c>nb-deck-vodka") throw new Exception("three repeats: " + got);
                if (Told(R("ab-a-round1", "A"), R("ab-b-round1", "B"), R("ab-a-round2", "A"), R("ab-b-round2", "B")) != "") throw new Exception("an A/B test's two sides were made one setup");
                if (Told(R("t-a", "x"), R("t-b", "x"), R("t-c", "y")) != "") throw new Exception("a letter name with other settings: none of them may be merged");
                if (Told(R("t-a", "x"), R("t-b", "x"), R("t", "x")) != "") throw new Exception("a run already has the name without a letter");
                if (Told(R("t-a", null), R("t-b", null)) != "") throw new Exception("runs that do not tell what they ran with were merged");
                try
                {
                    Data.SetHandRepeats(Data.HandRepeats(new[] { R("zz-a", "x"), R("zz-b-r2", "x") }));
                    if (Data.GroupKey("zz-a") != "zz" || Data.GroupKey("zz-b-r2") != "zz" || Data.GroupKey("zz-c") != "zz-c" || Data.GroupKey("yy-r3") != "yy") throw new Exception("GroupKey: " + Data.GroupKey("zz-a") + ", " + Data.GroupKey("zz-b-r2") + ", " + Data.GroupKey("zz-c") + ", " + Data.GroupKey("yy-r3"));
                }
                finally { Data.SetHandRepeats(null); }
            });
            step("archived runs and notes stay with their runs when name-a and name-b become one row", () =>
            {
                KeyValuePair<string, string> R(string label) => new KeyValuePair<string, string>(label, "x");
                var files = new[] { Lab.R("archived.txt"), Lab.R("notes.txt") }; var were = files.Select(f => File.Exists(f) ? File.ReadAllBytes(f) : null).ToArray();
                void Group(params string[] labels) => Data.SetHandRepeats(Data.HandRepeats(labels.Select(R), l => Data.ArchivedRun("X", l)));
                void Is(bool ok, string what) { if (!ok) throw new Exception(what + " | " + string.Join(", ", U.Lines(files[0])) + " | " + string.Join(", ", U.Lines(files[1]))); }
                bool Arch(string key) => Data.Archived().Contains("X|" + key);
                try
                {
                    // archived and noted run by run (all of 2.0): the one row they are now is archived and has the note
                    U.Write(files[0], "X|zq-a\r\nX|zq-b\r\n"); U.Write(files[1], "X|zq-a\tthe first\r\nX|zq-b\tthe first\r\n");
                    Group("zq-a", "zq-b"); Is(Data.GroupKey("zq-a") == "zq" && Arch("zq"), "archived run by run, and the row is back"); Is(Data.Note("X", "zq") == "the first", "the note is gone: " + Data.Note("X", "zq"));
                    // one of them archived: it stays away and is not in the others' average
                    U.Write(files[0], "X|zq-a\r\n"); Group("zq-a", "zq-b", "zq-c");
                    Is(Data.GroupKey("zq-a") == "zq-a" && Arch("zq-a") && Data.GroupKey("zq-b") == "zq" && Data.GroupKey("zq-c") == "zq" && !Arch("zq"), "one archived run of three");
                    // the row archived, noted and brought back: kept by the runs' own names, so it holds however they are grouped
                    U.Write(files[0], ""); U.Write(files[1], ""); Group("zq-a", "zq-b"); Data.ToggleArchived("X", "zq"); Data.SetNote("X", "zq", "both");
                    Is(Arch("zq"), "the row is not archived"); Data.SetHandRepeats(null); Is(Arch("zq-a") && Arch("zq-b") && Data.Note("X", "zq-b") == "both", "lost once they are rows of their own");
                    Group("zq-a", "zq-b"); Data.ToggleArchived("X", "zq"); Data.SetNote("X", "zq", ""); Is(!Arch("zq") && !Arch("zq-a") && !Arch("zq-b") && Data.Note("X", "zq") == "", "not brought back whole");
                    // archived as a row by 3.0.0 (the row's name in the file)
                    U.Write(files[0], "X|zq\r\n"); Is(Arch("zq"), "archived by 3.0.0"); Data.ToggleArchived("X", "zq"); Is(!Arch("zq"), "archived by 3.0.0, not brought back");
                }
                finally { Data.SetHandRepeats(null); for (int i = 0; i < files.Length; i++) if (were[i] == null) File.Delete(files[i]); else File.WriteAllBytes(files[i], were[i]); }
            });
            step("a shader warm-up cut off by closing the Lab waits, and never starts by itself", () =>
            {
                var root = Lab.R("selftest-hold-" + Guid.NewGuid().ToString("N")); string cur = Path.Combine(root, "current.txt"), queue = Path.Combine(root, "q"), paused = Path.Combine(root, "p");
                try
                {
                    U.Write(cur, "zq-warm\r\nWHY=x\r\n"); U.Write(Path.Combine(queue, "1.txt"), "zq-a\r\n");
                    if (RunRecovery.HoldWarmUp(cur, queue, paused) != 2 || File.Exists(cur) || Directory.GetFiles(queue).Length != 0) throw new Exception("the warm-up, or the tests that need it, would start");
                    var held = Lab.QueueFiles(paused).OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).Select(U.First).ToArray(); if (string.Join(",", held) != "zq-warm,zq-a") throw new Exception("waiting: " + string.Join(",", held));
                    U.Write(cur, "zq-b\r\n"); if (RunRecovery.HoldWarmUp(cur, queue, paused) != 0 || !File.Exists(cur)) throw new Exception("a benchmark is not a warm-up");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
            step("the build list goes by name, the newest version of a build first", () =>
            {
                var got = string.Join(",", KnownBuild.ByName(new[] { "vodka-0.9.1", "bandaid-0.0.4", "vodka-0.9.0-rc.2", "beer-0.13.2", "vodka-0.10.0", "tequila-0.5.1", "vodka-0.9.0", "dilih-1.5-rc6", "CNF-1.0.17" }.Select(n => new KnownBuild { Name = n })).Select(b => b.Name));
                if (got != "bandaid-0.0.4,beer-0.13.2,CNF-1.0.17,dilih-1.5-rc6,tequila-0.5.1,vodka-0.10.0,vodka-0.9.1,vodka-0.9.0,vodka-0.9.0-rc.2") throw new Exception(got);
            });
            step("a build is listed once, and a work folder (_name) is no build", () =>
            {
                var id = "zq" + Guid.NewGuid().ToString("N").Substring(0, 8); var made = new List<string>(); string one = Path.Combine(Lab.Builds, id), work = Path.Combine(Lab.Builds, "_" + id);
                void Record(string name, string folder, string set) { var exe = Path.Combine(folder, "bin", "larp.exe"); U.Write(exe, "x"); var f = Lab.R(Path.Combine("launchers", name + ".txt")); made.Add(f); U.Write(f, $"launch.ps1\r\n{exe}\r\n\r\n{folder}{Path.DirectorySeparatorChar}\r\n{set}\r\n"); }
                try
                {
                    Record(id, one, "LARP_RR=off"); Record(id + "_bin", one, "LARP_RR=on"); File.SetLastWriteTimeUtc(made[0], DateTime.UtcNow.AddHours(-1)); Record("_" + id, work, "LARP_RR=on");
                    var all = Data.KnownBuilds(); var mine = all.Where(b => (b.Dir ?? "").Contains(id)).ToList();
                    if (mine.Count != 1 || mine[0].Name != id || !mine[0].Settings.Contains("LARP_RR=on")) throw new Exception("listed: " + string.Join(", ", mine.Select(b => b.Name + " " + string.Join(" ", b.Settings))));
                }
                finally { foreach (var f in made) File.Delete(f); foreach (var d in new[] { one, work }) if (Directory.Exists(d)) Directory.Delete(d, true); }
            });
            step("game watch", () =>
            {
                // each state from made-up readings (20 s of them, 2 s apart)
                Func<bool, bool, double, double, double, double, double[], string> st = (alive, hung, cpu, gpu, vram, write, shots) =>
                    GameWatch.Classify(Enumerable.Range(0, 11).Select(i => new GameSample { T = i * 2, Alive = alive, Window = true, Hung = hung, Cpu = cpu, Threads = 12, Gpu = gpu, Vram = vram, Write = write }).ToList(), shots);
                var turning = new double[] { 58, 30, 40, 42, 39, 45 }; var still = new double[] { 0, 0, 0, 0, 0, 0 }; var loop = new double[] { 2, 27, 63, 53, 33, 8 };   // (as recorded: VODKA in the world, a still screen, GIMZZY's start screen video)
                var cases = new[] {
                    Tuple.Create("closed", st(false, false, 0, 0, 0, 0, still)), Tuple.Create("frozen", st(true, true, 30, 50, 9000, 0, turning)), Tuple.Create("frozen", st(true, false, 0.2, 0, 2000, 0, still)),
                    Tuple.Create("in game", st(true, false, 70, 90, 9500, 0.03, turning)), Tuple.Create("in game and still compiling", st(true, false, 75, 45, 9400, 0.9, turning)),
                    Tuple.Create("compiling", st(true, false, 90, 5, 1500, 2, still)), Tuple.Create("compiling", st(true, false, 85, 60, 4000, 1.5, loop)),   // (a start screen that holds 3 GB+ with a busy card)
                    Tuple.Create("menu", st(true, false, 8, 30, 3500, 0, loop)), Tuple.Create("menu", st(true, false, 5, 10, 1500, 0.01, still)) };
                foreach (var c in cases) if (c.Item1 != c.Item2) throw new Exception($"expected \"{c.Item1}\", got \"{c.Item2}\"");
                log.Add($"      {cases.Length} states told apart");
            });
            step("compiling told by busy threads and shader caches", () =>
            {
                // as recorded (VODKA 0.7.3, 15 Dec 2026): compiling with two workers = 20% of a 12-thread PC, bursty writes; a start screen waiting = 4%
                Func<double, double, string> st = (cpu, threads) => GameWatch.Classify(Enumerable.Range(0, 11).Select(i => new GameSample { T = i * 2, Window = true, Cpu = cpu, Threads = threads, Gpu = 44, Vram = 1450, Write = 0.05 }).ToList(), new double[] { 0, 0, 0, 0, 0, 0 });
                if (st(20, 12) != "compiling") throw new Exception("2.4 busy threads: " + st(20, 12));
                if (st(4, 12) != "menu") throw new Exception("0.5 busy threads: " + st(4, 12));
                if (st(4, 64) != "compiling" || st(1, 64) != "menu") throw new Exception("threads, not a share of the PC: 64 threads");
                // a program's switch names lie end to end; PIPELINE_WORKERS must be told apart from IN_WORLD_PIPELINE_WORKERS
                var exe = Path.Combine(Lab.Root, "selftest-switches.bin");
                File.WriteAllBytes(exe, System.Text.Encoding.ASCII.GetBytes("\0LARP_LAZY_PIPELINESLARP_IN_WORLD_PIPELINE_WORKERS\0LARP_DSTORAGE_WORKERS\0"));
                var sw = BuildMap.SwitchesIn(exe, "LARP_");
                if (!sw.Contains("LARP_IN_WORLD_PIPELINE_WORKERS") || sw.Contains("LARP_PIPELINE_WORKERS") || !sw.Contains("LARP_LAZY_PIPELINES")) throw new Exception("switches: " + string.Join(" ", sw));
                File.Delete(exe);
                // a file written in a watched cache folder is seen
                var dir = Path.Combine(Lab.Root, "selftest-cache"); Directory.CreateDirectory(Path.Combine(dir, "sub"));
                using (var cw = new CacheWatch(new[] { dir, Path.Combine(dir, "missing") }))
                {
                    if (!cw.Watching || cw.Folders.Count != 1 || cw.QuietSeconds != null) throw new Exception("watch start");
                    File.WriteAllText(Path.Combine(dir, "sub", "p.bin"), "x"); Soon(() => cw.QuietSeconds != null);
                    if (cw.QuietSeconds == null || cw.QuietSeconds.Value > 5) throw new Exception("a cache write was not seen");
                }
                Directory.Delete(dir, true);
                // not shaders: the DirectStorage cache, logs, and null/empty paths
                if (!CacheWatch.NotShaders(@"E:\c\larp\cache\dstorage\data.bin") || !CacheWatch.NotShaders(@"E:\c\vodka.log") || !CacheWatch.NotShaders(@"E:\c\run.err") || !CacheWatch.NotShaders(@"E:\c\larp\cache\images\larp-image-2d3f.dll") || !CacheWatch.NotShaders(null) || !CacheWatch.NotShaders("")) throw new Exception("dstorage, logs and empty paths must not count");
                if (CacheWatch.NotShaders(@"E:\c\larp\cache\pipelines\blobs\00\0fed78") || CacheWatch.NotShaders(@"C:\u\NVIDIA\DXCache\a_b.toc")) throw new Exception("shader files must count");
                var dir2 = Path.Combine(Lab.Root, "selftest-cache2"); Directory.CreateDirectory(Path.Combine(dir2, "dstorage"));
                using (var cw = new CacheWatch(new[] { dir2 })) { File.WriteAllText(Path.Combine(dir2, "dstorage", "data.bin"), "x"); System.Threading.Thread.Sleep(400); if (cw.QuietSeconds != null) throw new Exception("a dstorage write was counted"); }
                if (Analysis.ShortOfRam(new double?[] { 8443.5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }) || !Analysis.ShortOfRam(new double?[] { 900, 0, 1200, 700, null, 0, 800, 0, 0, 0 }) || Analysis.ShortOfRam(new double?[0])) throw new Exception("short of RAM: one burst was taken for a shortage, or a shortage was not seen");
                { double?[] u = { 99, 99, 99, 99, 99, 99 }, pw = { 65, 66, 64, 250, 260, 255 }, lim = { 300, 300, 300, 300, 300, 300 };
                  if (Math.Abs(Analysis.BusyAtLowPower(u, pw, lim) - 50) > 0.1 || Analysis.BusyAtLowPower(u, new double?[] { 250, 260, 255, 250, 260, 255 }, lim) != 0 || Analysis.BusyAtLowPower(new double?[] { 99 }, new double?[] { 60 }, new double?[] { 300 }) != 0) throw new Exception("a card busy at low power is not told right"); }
                if (!GameWatch.CardNearlyFull(15400, 16303) || GameWatch.CardNearlyFull(8700, 16303) || GameWatch.CardNearlyFull(500, 0)) throw new Exception("a nearly full card is not told right");
                if (!CacheWatch.NotShaders("/c/nativ64/inflated-reads/a10a-1.seg.tmp") || CacheWatch.NotShaders("/c/nativ64/vkx-pipelines/a.bin")) throw new Exception("nativ64's store of unpacked game data was taken for shaders, or its shaders were not");
                Directory.Delete(dir2, true);
                // how much of what a game writes is shaders: its data cache (VODKA 0.9's zlib-*.dat) is none of it; new files,
                // files renamed into place and an older file that grows are, once each
                var dir3 = Path.Combine(Lab.Root, "selftest-cache3");
                foreach (var sub in new[] { "dstorage", "pipelines" }) Directory.CreateDirectory(Path.Combine(dir3, sub));
                using (var cw = new CacheWatch(new[] { dir3 })) if (cw.ShaderBytes != -1) throw new Exception("a cache that is not there yet was taken as known");
                var pack = Path.Combine(dir3, "pipelines", "old.pack"); File.WriteAllBytes(pack, new byte[21 << 20]); File.SetCreationTimeUtc(pack, DateTime.UtcNow.AddDays(-1));
                using (var cw = new CacheWatch(new[] { dir3 }))
                {
                    if (cw.ShaderBytes != 0) throw new Exception("shader bytes at the start: " + cw.ShaderBytes);
                    File.WriteAllBytes(Path.Combine(dir3, "dstorage", "zlib-0000000000000038.dat"), new byte[8 << 20]); System.Threading.Thread.Sleep(400);
                    if (cw.ShaderBytes != 0) throw new Exception("a data cache was counted as shaders: " + cw.ShaderBytes);
                    var tmp = Path.Combine(dir3, "pipelines", "a.tmp"); File.WriteAllBytes(tmp, new byte[1000]); Soon(() => cw.ShaderBytes >= 1000); var mid = cw.ShaderBytes; File.Move(tmp, Path.Combine(dir3, "pipelines", "a.bin"));
                    using (var f = File.Open(pack, FileMode.Append)) { f.Write(new byte[10], 0, 10); f.Flush(true); } Soon(() => cw.ShaderBytes >= 1010); var first = cw.ShaderBytes;
                    using (var f = File.Open(pack, FileMode.Append)) f.Write(new byte[500], 0, 500); System.Threading.Thread.Sleep(400);
                    // a pack kept open and written to: grows without Windows telling
                    using (var f = new FileStream(pack, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { f.Write(new byte[7000], 0, 7000); f.Flush(); Soon(() => cw.ShaderBytes >= 8510); if (cw.ShaderBytes != 8510) throw new Exception("an open pack's growth: " + cw.ShaderBytes); }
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
    }
}
