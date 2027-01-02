// Checks: downloads and updates, the Lab hook's block, the overlay and the card's pass names.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class OverlayChecks
    {
        internal static void Run(Action<string, Action> step)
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
                    LabRelease newer() => new LabRelease { Number = "99.0.0" };
                    Report.TestCopy = true; if (BugReport.RelayOk(BugReport.DefaultRelay) || Updates.NewerVersion(out _, newer) != null) throw new Exception("it would");
                    Report.TestCopy = false; if (!BugReport.RelayOk(BugReport.DefaultRelay) || Updates.NewerVersion(out _, newer) != "99.0.0") throw new Exception("a real one could not");
                }
                finally { Report.TestCopy = was; }
            });
            step("updates: a preview takes the finished version of its own number, and nothing else does", () =>
            {
                bool was = Report.Preview, copy = Report.TestCopy; var mine = Version.Parse(Report.Version); var next = new Version(mine.Major, mine.Minor, mine.Build + 1); var before = new Version(mine.Major - 1, 9, 9);
                try
                {
                    LabRelease same() => new LabRelease { Version = mine, Number = Report.Version };
                    Report.Preview = Report.TestCopy = true;
                    if (!Updates.IsNewer(mine) || !Updates.IsNewer(next) || Updates.IsNewer(before) || Updates.IsNewer(null) || Updates.NewerVersion(out _, same) != Report.Version) throw new Exception("the preview does not go on to the finished version");
                    Report.Preview = Report.TestCopy = false;
                    if (Updates.IsNewer(mine) || !Updates.IsNewer(next) || Updates.IsNewer(before)) throw new Exception("the finished version is offered itself");
                    if (LabReleases.IsWindowsFile($"Leonida-Test-Lab-{Report.Version}-preview.zip") || LabReleases.IsLinuxFile($"leonida-test-lab-{Report.Version}-preview-linux-x64.tar.gz")) throw new Exception("a preview is taken for a release's download");
                }
                finally { Report.Preview = was; Report.TestCopy = copy; }
            });
            step("a preview shares nothing, and its results never can be later", () =>
            {
                var said = "a test in a preview of the Lab"; var run = new Dictionary<string, object> { ["preview"] = true, ["counted"] = true };
                if (Community.Why(run, null, null, 60) != said) throw new Exception("a released Lab would share it");
                bool was = Report.Preview; var set = Lab.Get("ShareResults", null);
                try
                {
                    Report.Preview = true; run.Remove("preview"); Lab.Set("ShareResults", "1");
                    if (Community.On || Community.Why(run, null, null, 60) != said || Stats.On) throw new Exception("it would share");
                    if (!BugReport.RelayOk(BugReport.DefaultRelay) || !Json.S(BugReport.MakeUser(true, "x", "y", null, null, null), "title").StartsWith(Report.Version + " preview: ")) throw new Exception("its bug button does not send, or not as a preview's");
                    if (Json.S(BugReport.Make("crash", "crash: x", "a-1.0", null, "", "", null), "check") != Report.Version + " preview: crash: x") throw new Exception("its automatic reports look like the finished version's");
                }
                finally { Report.Preview = was; Lab.Set("ShareResults", set); }
            });
            step("a test copy deletes nothing in a folder of another Lab", OtherLab.Check);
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
                if (OverlayMath.CpuTotal(50, 12, 20) != 120 || OverlayMath.CpuTotal(-1, 12, 20) != null || OverlayMath.CpuTotal(50, 12, double.NaN) != null) throw new Exception("CPU total: half of 12 threads for 20 ms is 120 ms, and nothing without a reading");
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
            step("overlay: a comma in the game's name moves no column, and a frame's kind is read as in the reports", () =>
            {
                var f = Path.GetTempFileName();
                try
                {
                    File.WriteAllText(f, "Application,TimeInMs,MsBetweenPresents,FrameType\n" + string.Concat(new[] { "Application", "Unknown", "Repeated", "Intel XeFG" }.Select((k, i) => U.CsvField("game,\"local\"") + $",{100 + i * 20},20,{k}\n")));
                    var lf = new LiveFrames(f); lf.Update(null); var got = string.Join(" ", lf.Frames.Select(x => $"{x.T:0}/{x.Ms:0}/{(x.Generated ? "made up" : "own")}"));
                    if (got != "100/20/own 120/20/own 140/20/own 160/20/made up") throw new Exception(got);
                    var t = PmTable.Load(f); if (t.S(0, "Application") != "game,\"local\"" || t.N(3, "TimeInMs") != 160) throw new Exception("the report reads it otherwise");
                }
                finally { File.Delete(f); }
            });
            step("queue: when a test starts to be timed, a number too large is refused", () =>
            {
                string Of(string s) => RunTiming.StartOf(s, out var w, out var n) ? (w ? "world " : "at ") + n : "no";
                var got = string.Join("|", new[] { "world", "world:45", "120", "deck", "world:", "world:2147483648", "99999999999", "-5", null }.Select(Of));
                if (got != "world |world 45|at 120|no|no|no|no|no|no") throw new Exception(got);
            });
            step("overlay: frame times that come late are written down, others are not", () =>
            {
                // Looked at four times a second for a minute, 50 frames a second. arrives: when the row of a second (from the start) is in the file.
                string Told(Func<double, double> arrives, double drawsFrom = 0, double offFrom = 99, double offTo = 99)
                {
                    var s = new LiveStart(); var said = new List<string>(); int n = (int)(drawsFrom * 50);
                    for (double t = 0.25; t < 60; t += 0.25)
                    {
                        if (t >= offFrom && t < offTo) continue; var added = new List<LiveFrames.F>();
                        while (arrives(n / 50.0) <= t) added.Add(new LiveFrames.F { T = n++ * 20, Ms = 20 });
                        if (s.Look(t, added, 90, 0) is string x) said.Add(x);
                    }
                    return string.Join(" | ", said);
                }
                void Is(string got, string want) { if (got != want) throw new Exception($"\"{got}\", not \"{want}\""); }
                const string none = "overlay: no frame times 15 s after asking (their file: 90 bytes, the card timer: 0 fps)";
                Is(Told(x => x + 1), ""); Is(Told(x => x + 1, drawsFrom: 10.7), "");
                Is(Told(x => x + 1, drawsFrom: 30), none);   // (a game that is still starting: no frames yet, then on time)
                Is(Told(x => Math.Max(42, x)), none + " | overlay: the first frame times came 42.0 s after asking, 42.0 s late: 2101 at once, the newest 0.0 s behind (the card timer: 0 fps) | overlay: 10 s later its frame times are 0.0 s behind");
                Is(Told(x => x + 41), none + " | overlay: the first frame times came 41.0 s after asking, 41.0 s late: 1 at once, the newest 41.0 s behind (the card timer: 0 fps) | overlay: 10 s later its frame times are 41.0 s behind");
                Is(Told(x => Math.Max(42, x), offFrom: 5, offTo: 45), "");   // (the overlay was off meanwhile)
            });
            step("overlay: the live recording stays small, and the overlay reads on", () =>
            {
                var f = Lab.R("selftest-live-small.csv");
                foreach (var enc in new System.Text.Encoding[] { System.Text.Encoding.Unicode, new System.Text.UTF8Encoding(false) })
                    try
                    {
                        long most = 0; int shorter = 0; double last = 0; long was = 0; var added = new List<LiveFrames.F>(); var lf = new LiveFrames(f);
                        using (var file = new LiveFile(f, 40000, 10000))
                        {
                            // (in pieces that end anywhere, as a pipe hands them over: also in the middle of a letter)
                            var rest = new List<byte>(enc.GetPreamble()); rest.AddRange(enc.GetBytes("Application,TimeInMs,MsBetweenPresents,MsCPUBusy,MsGPUBusy\r\n"));
                            for (int n = 1; n <= 5000; n++)
                            {
                                rest.AddRange(enc.GetBytes(FormattableString.Invariant($"vodka.exe,{n * 10}.0,10.0,{n % 7 + 1}.0,{n % 5 + 1}.0\r\n"))); int out_ = Math.Min(rest.Count, 1 + n * 37 % 301); file.Write(rest.GetRange(0, out_).ToArray(), 0, out_); rest.RemoveRange(0, out_);
                                if (n == 5000) file.Write(rest.ToArray(), 0, rest.Count); most = Math.Max(most, file.Length); if (file.Length < was) shorter++; was = file.Length; if (n % 3 != 0 && n != 5000) continue;
                                added.Clear(); lf.Update(added); foreach (var x in lf.Frames) { int k = (int)Math.Round(x.T / 10); if (x.T != k * 10 || x.Ms != 10 || x.Cpu != k % 7 + 1 || x.Gpu != k % 5 + 1) throw new Exception($"{enc.WebName}: a row read wrong after {n} rows: {x.T} {x.Ms} {x.Cpu} {x.Gpu}"); }
                                for (int k = 1; k < lf.Frames.Count; k++) if (lf.Frames[k].T != lf.Frames[k - 1].T + 10) throw new Exception($"{enc.WebName}: rows lost after {n}: {lf.Frames[k - 1].T}, then {lf.Frames[k].T}");
                                if (lf.Frames.Count > 0) { var t = lf.Frames[lf.Frames.Count - 1].T; if (t < last) throw new Exception($"{enc.WebName}: the last frame was {last}, now {t}"); last = t; }
                            }
                        }
                        if (last != 50000 || most > 40000 || shorter < 3 || lf.Frames.Count < 100) throw new Exception($"{enc.WebName}: the last frame is {last}, {most} bytes at most, begun anew {shorter} times, {lf.Frames.Count} frames");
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
                // (a target that is none has no size: one such piece of work took the whole card breakdown of a run with it)
                if (CardNames.LearnKey("draws 0x0, 1 target and depth", 1712, 960) != "draws 0x0, 1 target and depth") throw new Exception("work with no size");
                var card = CardNames.Breakdown(new[] { new HookEntry { Name = "draws 0x0, 1 target and depth", A = 1, Kind = HookReader.Work, Extra = 65535 }, new HookEntry { Name = "async compute", A = 2, Kind = HookReader.Work, Extra = 65535 } }, 0);
                if (card.Sum(r => r.Ms) != 3) throw new Exception("the card's work beside one with no size");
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
            step("card timer: why a run has no times", () =>
            {
                string Why(params string[] l) => CardTimerLog.WhyNoTimes(l) ?? "-"; const string deep = "the Lab reads at level 2";
                void Is(string got, string part) { if (!got.Contains(part)) throw new Exception($"\"{part}\" expected, not: {got}"); }
                Is(Why("card timer in pid 1: imports patched: device 0, factory1 0, factory2 0"), "-");   // (not asked for times)
                Is(Why("card timer in pid 1: imports patched: device 0, factory1 0, factory2 0", deep), "never saw");
                Is(Why("device hooked", deep, "no timestamp heap"), "no room"); Is(Why("device on X: work timed: no, crash trail: on", deep), "can't time");
                Is(Why("device hooked", deep, "frames 9, list resets 9, timed 0, run 0, read back 0"), "none of the work"); Is(Why("device hooked", deep, "frames 9, list resets 9, timed 5, run 5, read back 0"), "never came back");
                Is(Why("device hooked", deep, "frames 9, list resets 9, timed 0, run 0, read back 0", "frames 9, list resets 9, timed 5, run 5, read back 5"), "-");
                if (!CardTimerLog.NoCrashTrail(new[] { "card crash breadcrumbs: not available" }) || CardTimerLog.NoCrashTrail(new[] { "card crash breadcrumbs: off (DRED=0)" })) throw new Exception("crash trail");
            });
            step("hook: averages", () =>
            {
                var a = HookReader.Parse(HookReader.Fake(2, 4, new HookEntry { Name = "phase 22: cascade shadows", A = 2, B = 1, C = 3, Kind = HookReader.Phase }));
                var b = HookReader.Parse(HookReader.Fake(4, 4, new HookEntry { Name = "phase 22: cascade shadows", A = 4, B = 1, C = 5, Kind = HookReader.Phase }));
                var sum = HookRecord.Summarize(new[] { a, b }); var p = sum.Phases.Single();
                if (Math.Abs(p.Ms - 3) > 1e-6 || p.Longest != 5 || Math.Abs(sum.Seconds - 0.5) > 1e-6) throw new Exception($"averages wrong: {p.Ms} {p.Longest} {sum.Seconds}");
            });
        }
    }
}
