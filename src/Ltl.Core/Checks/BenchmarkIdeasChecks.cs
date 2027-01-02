// Checks of what was learned from the other GTA 6 benchmark tools: fair A/B tests judged by their own runs, and so on.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class BenchmarkIdeasChecks
    {
        static void Must(bool ok, string said) { if (!ok) throw new Exception(said); }

        internal static void Run(Action<string, Action> step)
        {
            step("fair A/B test: A, B, B, A order, and judged by its own runs", () =>
            {
                string id = "selftest-ab-" + Guid.NewGuid().ToString("N").Substring(0, 8), a = id + "-a", b = id + "-b", tree = Path.Combine(Lab.Builds, id); Directory.CreateDirectory(tree); var before = new HashSet<string>(Files(Lab.R("fair-ab")));
                try
                {
                    Setup side(string key, params double[] fps)
                    {
                        for (int i = 1; i <= fps.Length; i++) File.WriteAllLines(Lab.R($"{key}-r{i}-switches.txt"), new[] { "REPO=" + tree, "TIMED=44" });
                        return new Setup { Key = key, Mode = "X", Build = id, Method = "PresentMon", Runs = fps.Length, Samples = fps, Med = Data.OfRuns(fps), Labels = string.Join("|", Enumerable.Range(1, fps.Length).Select(i => $"{key}-r{i}")) };
                    }
                    var queued = Setups.QueueAb(side(a, 30), side(b, 30), 3, out var problem);
                    Must(queued != null, problem); var want = new[] { a + "-r2", b + "-r2", b + "-r3", a + "-r3", a + "-r4", b + "-r4" };
                    Must(queued.SequenceEqual(want), "order: " + string.Join(" ", queued));
                    // (the first run of each is of another day: by all the runs B would not be ahead)
                    var x = side(a, 60, 30, 30.2, 30.1); var y = side(b, 20, 33, 33.2, 33.1); var said = Setups.VerdictOf(x, y, out var real);
                    Must(real && said.StartsWith("B faster") && said.Contains("own runs (3 of A, 3 of B)"), said); Must(Math.Abs(Setups.GapPct(x, y) - 9.97) < 0.1, "gap " + Setups.GapPct(x, y));
                    Must(Setups.VerdictOf(y, x, out real).StartsWith("B slower") && real, "the other way round");
                    said = Setups.VerdictOf(side(a, 60, 30), side(b, 20, 33), out real); Must(!real && !said.Contains("own runs"), "judged too early: " + said);
                }
                finally
                {
                    Directory.Delete(tree, true); foreach (var f in Files(Lab.R("fair-ab")).Where(f => !before.Contains(f))) File.Delete(f);
                    foreach (var f in Files(Lab.Results).Where(f => Path.GetFileName(f).StartsWith(id))) File.Delete(f);
                    foreach (var f in Files(Lab.Queue).Where(f => U.First(f).StartsWith(id))) File.Delete(f);
                }
            });
            step("a game file replaced under the same name is told, and gives no verdict", () =>
            {
                string id = "selftest-print-" + Guid.NewGuid().ToString("N").Substring(0, 8), dir = Path.Combine(Lab.Export, id), exe = Path.Combine(Lab.Root, id + ".exe");
                try
                {
                    File.WriteAllText(exe, "one"); var one = BuildPrint.GameFile(exe); File.WriteAllText(exe, "a later one"); var two = BuildPrint.GameFile(exe); Must(one != null && two != null && one != two, $"prints {one} {two}");
                    void ran(string run, string print) => U.Write(Path.Combine(dir, run, "run.json"), Json.Write(new Dictionary<string, object> { ["label"] = id + "-" + run, ["game_file"] = print, ["measurement"] = new Dictionary<string, object> { ["key"] = "world/44" }, ["frames"] = new Dictionary<string, object> { ["fps_median"] = 30.0 } }));
                    ran("r1", null); ran("r2", one); ran("r3", one); ran("r4", two);
                    Setup of(params int[] runs) => new Setup { Key = id, Mode = "X", Method = "PresentMon", Samples = runs.Select(r => 30.0).ToArray(), Labels = string.Join("|", runs.Select(r => $"{id}-r{r}")) };
                    Must(Setups.GameChanged(of(1, 2, 3)) == null && Setups.GameChanged(of(2, 3, 4)) == $"{id}-r2, {id}-r3", "changed: " + Setups.GameChanged(of(2, 3, 4)));
                    var said = Setups.VerdictOf(of(2, 4), of(1, 2), out var real); Must(!real && said.Contains("game file was changed"), said);
                }
                finally { File.Delete(exe); if (Directory.Exists(dir)) Directory.Delete(dir, true); for (int r = 1; r <= 4; r++) SavedResult.Forget($"{id}-r{r}"); }
            });
            step("crashes against the time played", () =>
            {
                string got = string.Join(" | ", new[] { PlayRecord.CrashRate(0, 90000), PlayRecord.CrashRate(1, 600), PlayRecord.CrashRate(2, 5400), PlayRecord.CrashRate(3, 27000), PlayRecord.CrashRate(1, 90000) }.Select(x => x ?? "none"));
                Must(got == "none | 1 crash in 10 min | 2 crashes in 1.5 h | 3 crashes in 7.5 h (4.0 per 10 h) | 1 crash in 25 h (0.4 per 10 h)", got);
            });
            step("a comparison as text for a chat: both sides, the numbers, never over 2,000 characters", () =>
            {
                string id = "selftest-chat-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                try
                {
                    Setup side(string key, double ms, string value)
                    {
                        File.WriteAllLines(Lab.R(key + "-r1-presentmon.csv"), new[] { "Application,TimeInMs,MsBetweenPresents" }.Concat(Enumerable.Range(1, 400).Select(i => $"game.exe,{(i * ms).ToString(U.Inv)},{(i == 200 ? 120 : ms).ToString(U.Inv)}")));
                        File.WriteAllLines(Lab.R(key + "-r1-switches.txt"), new[] { "TIMED=44" }.Concat(Enumerable.Range(1, 90).Select(n => $"VICTORY_LONG_SETTING_NAME_{n}={value}")).Append("VICTORY_A_GAMERTAG=somebody" + value).Append("VICTORY_SAVE_FOLDER=" + (OperatingSystem.IsWindows() ? @"C:\Users\Sam Power\" : "/home/sampower/") + value));
                        File.WriteAllText(Lab.R(key + "-r1-ztrx.err"), $"WARN {key} no cloud save for somebody{value} yet\n");
                        return new Setup { Key = key, Build = id + "-build", Mode = "X", Method = "PresentMon", Runs = 1, Samples = new[] { 1000 / ms }, Med = 1000 / ms, Labels = key + "-r1" };
                    }
                    var text = CompareExport.ChatText(side(id + "-a", 25, "off"), side(id + "-b", 20, "on"));
                    Must(text.Length < 2000 && text.Contains("VICTORY_A_GAMERTAG: (private)") && !text.Contains("somebody") && text.Contains(id + "-a") && System.Text.RegularExpressions.Regex.IsMatch(text, @"fps \(median\) +40\.0 +50\.0 +\+25\.0% *(?!.*better)") && System.Text.RegularExpressions.Regex.IsMatch(text, @"stutters +1\.0 +1\.0") && System.Text.RegularExpressions.Regex.IsMatch(text, @"and \d+ more"), text.Length + ": " + text);
                    // (the file the Export button makes for others holds as little of the person)
                    var folder = CompareExport.Export(CompareExport.Spec(id + "-a", "X", id + "-a-r1"), CompareExport.Spec(id + "-b", "X", id + "-b-r1")); var page = U.Read(Path.Combine(folder, "Compare.md")); Directory.Delete(folder, true);
                    Must(page.Contains("| VICTORY_A_GAMERTAG | (private) | (private) |") && page.Contains("no cloud save for") && !page.Contains("somebody") && !page.Contains("Sam Power") && !page.Contains("sampower"), "the exported comparison: " + string.Join("\n", page.Split('\n').Where(l => l.Contains("GAMERTAG") || l.Contains("FOLDER") || l.Contains("cloud"))));
                }
                finally { foreach (var f in Files(Lab.Results).Where(f => Path.GetFileName(f).StartsWith(id))) File.Delete(f); }
            });
            step("a session's timeline: written while a program runs, and read back", () =>
            {
                var dir = Lab.R("selftest-timeline-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var (exe, args) = OperatingSystem.IsWindows() ? ("ping", "-n 100 127.0.0.1") : ("sleep", "100");
                    using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
                        // (until it has two lines, however long a busy PC takes for them; then it ends with the program)
                        try { var writes = PlayTimeline.Start(p.Id, dir); CoreChecks.Soon(() => PlayTimeline.Rows(dir).Count >= 2); p.Kill(); Must(writes.Join(20000), "it goes on without the program"); } finally { if (!p.HasExited) p.Kill(); }
                    var rows = PlayTimeline.Rows(dir);
                    Must(rows.Count >= 2 && rows[0].At >= 1 && rows.Zip(rows.Skip(1)).All(r => r.Second.At > r.First.At) && rows.All(r => r.Ram > 0 && r.RamFree > 0 && double.IsNaN(r.Fps)), "lines: " + U.Read(PlayTimeline.FileOf(dir)) + "\n" + string.Join("\n", U.Tail(Lab.R("runner-errors.txt"), 40).Where(l => l.Contains("play timeline"))));
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
            step("a session's timeline goes on in the new program of a build that started itself anew", () =>
            {
                var dir = Lab.R("selftest-timeline-" + Guid.NewGuid().ToString("N")); var (exe, args) = OperatingSystem.IsWindows() ? ("ping", "-n 100 127.0.0.1") : ("sleep", "100");
                System.Diagnostics.Process Go() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                using var one = Go(); using var two = Go();
                try
                {
                    var writes = PlayTimeline.Start(one.Id, dir, gone => gone == one.Id ? two.Id : null); CoreChecks.Soon(() => PlayTimeline.Rows(dir).Count >= 1); one.Kill(); one.WaitForExit(); int then = PlayTimeline.Rows(dir).Count;
                    CoreChecks.Soon(() => PlayTimeline.Rows(dir).Count >= then + 2); var rows = PlayTimeline.Rows(dir); Must(rows.Count >= then + 2 && rows.Zip(rows.Skip(1)).All(r => r.Second.At > r.First.At) && rows.Last().Ram > 0, "it ended with the first program: " + rows.Count + " lines, " + then + " of them before");
                    two.Kill(); Must(writes.Join(20000), "it goes on without the second program");
                }
                finally { foreach (var p in new[] { one, two }) if (!p.HasExited) p.Kill(); if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
            step("a crash record says what the two minutes before it looked like, and names full video memory", () =>
            {
                double card = 0; try { card = Os.Pc.CardMemoryMb(); } catch (NotOnThisSystem) { }
                var rows = Enumerable.Range(1, 300).Select(i => new PlayTimeline.Second { Time = new DateTime(2026, 12, 23, 20, 0, 0).AddSeconds(i), At = i, Fps = i < 290 ? 50 : 20, SlowestMs = i == 295 ? 900 : 30, Ram = 9000 + i, RamFree = 6000 - 18 * i, Vram = card > 0 ? card * 0.98 : 11000, Committed = 30000, Limit = 40000, Temp = 70 }).ToList();
                string dir = Lab.R("selftest-timeline-" + Guid.NewGuid().ToString("N")), log = dir + ".log"; Directory.CreateDirectory(dir);
                try
                {
                    // (its last line cut off half way, as when the PC stops)
                    File.WriteAllText(PlayTimeline.FileOf(dir), PlayTimeline.Head + "\n" + string.Join("\n", rows.Select(r => r.Line())) + "\n2026-12-");
                    var back = PlayTimeline.Rows(dir); Must(back.Count == 300 && back[299].Line() == rows[299].Line() && PlayTimeline.Last(back).Count == 120, "read back " + back.Count);
                    File.WriteAllText(log, "game log\nDEVICE_REMOVED\n"); PlayRecord.Save("selftest", log, new string[0], DateTime.Now, 300, unchecked((int)0x887A0005), "ended", null, null, null, -1);
                    var crash = U.Read(Path.Combine(dir, "crash.txt")); var table = PlayTimeline.Lines(back);
                    Must(table.Count == 2 + 11 + 10 && crash.Contains(table[22]) && crash.Contains("75% of the commit limit") && (card == 0 || crash.Contains("likely cause: video memory ran out")), crash);
                    Must(PlayTimeline.Said(PlayTimeline.Last(back)).Contains("the longest frame 900 ms (at 20:04:55)") && PlayTimeline.Story(log).StartsWith("Likely cause of the crash: ") && U.Read(Path.Combine(dir, "session.json")).Contains("900 ms"), PlayTimeline.Story(log));
                }
                finally { File.Delete(log); if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
            step("the timeline never turns down what the overlay asks of a game", () =>
            {
                var block = new Block(); HookReader overlay = HookReader.On(block, HookReader.Detail), mine = HookReader.On(block, HookReader.Frames); mine.Polite = true;
                mine.Beat(); Must(block.Level == HookReader.Frames, "alone it asks"); overlay.Beat(); mine.Beat(); overlay.Beat(); mine.Beat(); Must(block.Level == HookReader.Detail, "turned down");
                mine.Beat(); mine.Beat(); Must(block.Level == HookReader.Frames, "never asks again once the overlay is gone");
            });
            step("the game's own settings: read from a game's memory, and nothing from any other program", () =>
            {
                // (a made-up game: its image at another place than usual, its manager and settings where the real one keeps them)
                const long image = 0x7FF610000000, holder = 0x20000000, manager = 0x20010000; var m = new FakeGame(image); long block = manager + 0x848;
                m.Put(image + 0xAAD3CE0, BitConverter.GetBytes(holder)); m.Put(holder + 8, BitConverter.GetBytes(manager)); m.Put(manager, BitConverter.GetBytes(image + 0x6194CC0));
                m.Put(manager + 0x848, new byte[0x6F8]); m.Put(block, BitConverter.GetBytes(image + 0x655B9A0)); m.Put(block + 0x4D4, new byte[] { 3 }); m.Put(block + 0x594, new byte[] { 2 }); m.Put(block + 0x524, BitConverter.GetBytes(1.25f)); m.Put(block + 0x50C, BitConverter.GetBytes(2f)); m.Put(block + 0x5E8, new byte[] { 1 }); m.Put(block + 0x620, BitConverter.GetBytes(-0.5f));
                m.Put(image + 0xA9438CC, BitConverter.GetBytes(2560).Concat(BitConverter.GetBytes(1440)).ToArray()); m.Put(image + 0x99FECF8, BitConverter.GetBytes(1707).Concat(BitConverter.GetBytes(960)).ToArray());
                m.Put(image + 0xA15E200, BitConverter.GetBytes(1.5f));
                var s = HeldSettings.Read(m, out var why); Must(s != null, why);
                Must(s["picture size"] == "2560x1440" && s["drawn at"] == "1707x960" && s["motion blur"] == "off" && s["textures"] == "ultra" && s["scaling"] == "2/3" && s["level of detail"] == "1.25", string.Join(", ", s));
                Must(s["contact shadows of the sun"] == "2" && s["fog at half the picture's size"] == "on" && s["texture level bias"] == "-0.5" && s["view distance in use"] == "1.5" && s.Count == 105, s.Count + ": " + string.Join(", ", s));
                m.Put(manager, BitConverter.GetBytes(image + 0x6194CC8)); Must(HeldSettings.Read(m, out why) == null && why != null, "another version was read");
                using (var own = Os.GameMemory.Open(Environment.ProcessId)) Must(own != null && own.Areas().Take(5).Count() == 5 && HeldSettings.Read(own, out _) == null && !own.Read(8, new byte[8]), "the Lab's own memory");
                // what they confirm, and that a different value is no proof
                var asked = new[] { "NEW_MOTION_BLUR=0", "NEW_RESOLUTION=2560x1440" }; var log = new[] { "started" };
                Must(SettingsCheck.Run(asked, log).Ok == null, "confirmed by nothing"); var r = SettingsCheck.Run(asked, log, null, s); Must(r.Ok == true && r.Why.Contains("its memory"), r.Why);
                s["motion blur"] = "on"; Must(SettingsCheck.Run(asked, log, null, s).Ok == null, "a different value counted as proof");
            });
            step("the game's own settings: what two setups held differently is said, and so is one that was not read", () =>
            {
                string a = "selftest-held-a-r1", b = "selftest-held-b-r1", none = "selftest-held-none-r1";
                try
                {
                    HeldSettings.Save(a, new Dictionary<string, string> { ["textures"] = "high", ["reflections"] = "medium" }); HeldSettings.Save(b, new Dictionary<string, string> { ["textures"] = "high", ["reflections"] = "ultra" });
                    var d = HeldSettings.Between(a, b, out var unread); Must(unread == null && d.Count == 1 && d[0] == ("reflections", "medium", "ultra"), "between: " + d.Count + " " + unread);
                    Must(HeldSettings.Between(a, none, out unread).Count == 0 && unread.Contains("in B:"), unread); Must(HeldSettings.Between(none, none, out unread).Count == 0 && unread.Contains("A and B"), unread);
                    Setup S(string l) => new Setup { Key = l.Replace("-r1", ""), Mode = "X", Build = l, Labels = l, Samples = new[] { 40.0 }, Runs = 1, Method = "PresentMon" };
                    Must(Setups.BuildDiffs(S(a), S(b), out _).Any(r => r.Name == "reflections" && r.A == "medium" && r.B == "ultra") && CompareExport.ChatText(S(a), S(b)).Contains("- reflections: medium / ultra"), "not said in a comparison");
                    Must(Setups.BuildDiffs(S(a), S(none), out _).Any(r => r.Head && r.Name.EndsWith("NOT KNOWN")), "one that was not read passes as the same");
                }
                finally { foreach (var l in new[] { a, b }) File.Delete(Lab.R(l + "-game-settings.txt")); }
            });
            step("stutters along a flight: the same place in several runs, only in the first run, and where that is", () =>
            {
                var g = StutterPlaces.Group(new[] { new List<(double, double)> { (3, 90), (10.1, 60), (40, 50) }, new List<(double, double)> { (10.4, 80) }, new List<(double, double)> { (10, 70), (55, 40) } });
                var f = new StutterPlaces.Found { Labels = { "r1", "r2", "r3" }, Places = g, Seconds = 67 };
                Must(g.Count == 4 && g[1].Runs.Count == 3 && g[1].WorstMs == 80 && f.Returns(g[1]) && !f.Returns(g[0]) && f.OnlyFirst(g[0]) && f.OnlyFirst(g[2]) && !f.OnlyFirst(g[3]) && !f.Crowded, "places: " + string.Join(", ", g.Select(p => p.At + "x" + p.Runs.Count)));
                var ms = Enumerable.Repeat(20.0, 200).ToArray(); ms[100] = 90; ms[101] = 120; ms[150] = 70; var one = StutterPlaces.InRun(ms.Select((v, i) => i * 0.02).ToArray(), ms);
                Must(one.Count == 2 && one[0].At == 2 && one[0].Ms == 120, "one run: " + one.Count);
                var route = new[] { "route x", "zone road 10", "p 0 0 0 5 0 0", "p 10 100 0 5 0 0", "zone city 20", "p 0 500 0 5 0 0", "p 10 500 40 5 0 0", "p 20 530 40 5 0 0" };
                Must(StutterPlaces.Where(route, 5) == "road, 50 m along (50, 0)" && StutterPlaces.Where(route, 25) == "city, 55 m along (515, 40)" && StutterPlaces.Where(route, 31) == null, $"{StutterPlaces.Where(route, 5)}; {StutterPlaces.Where(route, 25)}");
                // (three runs in their folders, and one of another flight beside them)
                var top = Lab.R("selftest-places-" + Guid.NewGuid().ToString("N"));
                try
                {
                    for (int r = 1; r <= 4; r++)
                    {
                        var dir = Path.Combine(top, "r" + r); Directory.CreateDirectory(dir); double t = 0;
                        File.WriteAllLines(Path.Combine(dir, "frametimes.csv"), new[] { "CPUStartTimeInMs,MsBetweenPresents" }.Concat(Enumerable.Range(0, 3000).Select(i => { double v = i == 1500 || r == 1 && i == 500 ? 90 : 20; var l = U.F(t, "0.###") + "," + U.F(v, "0"); t += v; return l; })));
                        U.Write(Path.Combine(dir, "run.json"), Json.Write(new Dictionary<string, object> { ["label"] = "selftest-places-r" + r, ["result_schema"] = 1, ["route"] = "virage-downtown-60s", ["started"] = "2026-12-23T10:0" + r + ":00", ["console"] = "Series X", ["method"] = "RouteBench", ["tool_set"] = "t", ["measurement"] = new Dictionary<string, object> { ["key"] = r == 4 ? "other" : "flight" } }));
                    }
                    Must(StutterPlaces.Words(Path.Combine(top, "r3"), out var said, out var table, out _) && said.StartsWith("3 runs of this flight") && said.Contains("1 place where") && said.Contains("1 that only the first") && table[2].Contains("| 3 of 3 | comes back |"), said + "\n" + string.Join("\n", table ?? new List<string>()));
                }
                finally { Directory.Delete(top, true); }
            });
            step("a flight through two places: a result for each, and two builds compared place by place", () =>
            {
                string id = "selftest-zones-" + Guid.NewGuid().ToString("N").Substring(0, 8); var made = new List<string>();
                try
                {
                    var log = new[] { "bench route: zone 1 road start", "bench route: clock 1 start 1000", "bench route: clock 1 end 11000", "bench route: zone 2 city at night start", "bench route: clock 2 start 50000", "bench route: clock 2 end 60000" };
                    List<object> places(double road, double city)
                    {
                        var csv = Lab.R(id + ".csv"); double t = 0; var l = new List<string> { "CPUStartTimeInMs,MsBetweenPresents" };
                        while (t < 19990) { double v = t < 10000 ? road : city; l.Add(U.F(t, "0.###") + "," + U.F(v, "0.###")); t += v; }
                        File.WriteAllLines(csv, l); try { return FlightPlaces.Of(PmTable.Load(csv), log, 1000); } finally { File.Delete(csv); }
                    }
                    void save(string label, List<object> p) { var dir = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)); made.Add(Path.GetDirectoryName(dir)); Directory.CreateDirectory(dir); U.Write(Path.Combine(dir, "run.json"), Json.Write(new Dictionary<string, object> { ["label"] = label, ["places"] = p })); }
                    var one = places(20, 25); Must(one.Count == 2 && Json.S(one[1], "name") == "city at night" && Json.S(one[0], "fps_median") == "50" && Json.S(one[1], "fps_median") == "40" && Json.S(one[1], "seconds") == "10", Json.Write(one));
                    // (the whole: each part counts the same, however many frames it had; a number one part has not got is no number of the whole)
                    var whole = FlightPlaces.Overall(new Dictionary<string, object> { ["fps_median"] = 50.0, ["fps_1pct_low"] = 40.0, ["fps_01pct_low"] = 39.0, ["frames"] = 900.0 }, one);
                    Must(Json.N(whole, "fps_median") == 45 && Json.N(whole, "fps_1pct_low") == 45 && !whole.ContainsKey("fps_01pct_low") && Json.N(whole, "frames") == 900 && Json.N(FlightPlaces.Overall(new Dictionary<string, object> { ["fps_median"] = 50.0 }, null), "fps_median") == 50, Json.Write(whole));
                    Must(FlightPlaces.Shown("downtown") == "City" && FlightPlaces.Shown("deck") == "Deck" && FlightPlaces.Shown("city at night") == "City at night", "the parts' names");
                    Must(FlightPlaces.Of(null, log, 1000) == null && FlightPlaces.Of(new PmTable(), log.Take(3).ToArray(), 1000) == null, "one place is no list");
                    save(id + "-a-r1", one); save(id + "-b-r1", places(25, 20)); var both = FlightPlaces.Compared(id + "-a-r1", id + "-b-r1");
                    Must(both.Count == 2 && both[0].Name == "Road" && both[0].A == 50 && both[0].B == 40 && both[1].B == 50, string.Join(", ", both));
                }
                finally { foreach (var d in made.Distinct()) Directory.Delete(d, true); }
            });
        }
        internal sealed class FakeGame : IGameMemory
        {
            readonly Dictionary<long, byte> b = new Dictionary<long, byte>(); readonly long image; public FakeGame(long image) { this.image = image; }
            public void Put(long at, byte[] v) { for (int i = 0; i < v.Length; i++) b[at + i] = v[i]; }
            public bool Read(long at, byte[] into) { for (int i = 0; i < into.Length; i++) if (!b.TryGetValue(at + i, out into[i])) return false; return true; }
            public bool Write(long at, byte[] v) { Put(at, v); return true; }
            public IEnumerable<long> Areas() => new[] { 0x10000L, image }; public void Dispose() { }
            public bool Kinds(out double own, out double mapped, out double files) { own = mapped = files = 0; return false; }
        }
        sealed class Block : ISharedBlock
        {
            readonly byte[] b = new byte[HookReader.Size]; long tick; public int Level => BitConverter.ToInt32(b, 104);
            public long ReadInt64(int at) => BitConverter.ToInt64(b, at); public void Read(int at, byte[] into, int count) => Array.Copy(b, at, into, 0, count);
            public void Write(int at, int value) => BitConverter.GetBytes(value).CopyTo(b, at); public void WriteTick(int at) => BitConverter.GetBytes(++tick).CopyTo(b, at); public void Dispose() { }
        }
        static string[] Files(string dir) => Directory.Exists(dir) ? Directory.GetFiles(dir) : new string[0];
    }
}
