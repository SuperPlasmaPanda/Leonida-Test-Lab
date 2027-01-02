// Checks: bug and crash reports and what is taken out of them, the statistics, a Play session's record.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class ReportingChecks
    {
        internal static void Run(Action<string, Action> step)
        {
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
            // (GitHub issue #62: a check turned reports on for its made-up crash, and GitHub's test PC sent it to the real relay)
            step("what the checks make up is never sent: no relay is set while they run", () => { if (BugReport.RelayOk(BugReport.Relay)) throw new Exception("it would go to " + BugReport.Relay); });
            step("what led up to a crash: the first errors of the whole log, the settings proved, the last seconds, the last good time; no name or folder, and only after its own yes", () =>
            {
                var id = Guid.NewGuid().ToString("N").Substring(0, 8); string build = "selftest-" + id, label = build + "-r2", folder = Path.Combine(Lab.Export, build), dir = Path.Combine(folder, "r2"), was = Path.Combine(folder, "r1"), play = Path.Combine(Lab.R("play"), build + "-20260102-000000"), before = Path.Combine(Lab.R("play"), build + "-20260101-000000");
                var own = new[] { "-from-start.csv", "-gpu.csv", "-hook.csv", "-state.csv" }.Select(x => Lab.R(label + x)).ToList(); var said = new[] { "SendBugReports", "ReportsFull", "ReportsMore" }.ToDictionary(k => k, k => Lab.Get(k, "0"));
                void Has(string text, params string[] all) { foreach (var w in all) if (!text.Contains(w)) throw new Exception($"without \"{w}\": {text}"); }
                void None(string text) { foreach (var w in new[] { "Secret", "someone", "MaxPower" }) if (text.Contains(w)) throw new Exception($"left \"{w}\" in: {text}"); }
                try
                {
                    var asked = new List<string> { "LARP_UPSCALER=dlss", "LARP_GAMERTAG=MaxPower", @"LARP_DATA=C:\Games\Secret stuff\data" };
                    var log = Enumerable.Range(1, 900).Select(i => "2026-12-28T10:00:00Z  INFO line " + i).ToList(); log[20] = "2026-12-28T10:00:01Z ERROR gpu: no room for texture 7 of MaxPower"; log[21] = "2026-12-28T10:00:02Z ERROR gpu: no room for texture 8 of MaxPower"; log[30] = @"ERROR lost C:\Users\someone\Secret stuff\x.pak"; log[40] = "bench route: zone 2 night start"; log[50] = "INFO made 812 of 900 shaders";
                    string run(string l, string at, string driver, string setting, bool counted) => Json.Write(new Dictionary<string, object> { ["label"] = l, ["started"] = at, ["counted"] = counted, ["test_lab_version"] = "4.0.0", ["route"] = "benchmark-locked", ["locked"] = true, ["reached"] = "in the world", ["result"] = "crashed", ["build_fingerprint"] = "a", ["pc"] = new Dictionary<string, object> { ["gpu_driver"] = driver }, ["extra_settings"] = new List<object> { setting, "LARP_GAMERTAG=MaxPower" + l } });
                    U.Write(Path.Combine(dir, "run.json"), run(label, "2026-01-02T00:00:00", "2.0", "LARP_UPSCALER=dlss", false)); U.Write(Path.Combine(dir, "crash.txt"), "crash record of x\r\nexit code: 0xc0000005 (-1073741819)\r\n");
                    U.Write(Path.Combine(dir, "settings-check.json"), "{\"items\":[{\"name\":\"Upscaler\",\"asked\":[\"LARP_UPSCALER=dlss\"],\"log_says\":\"fsr\",\"ok\":false},{\"name\":\"Name\",\"asked\":[\"LARP_GAMERTAG=MaxPower\"],\"log_says\":\"\",\"ok\":null}]}");
                    File.WriteAllLines(Path.Combine(dir, "game-log.txt"), log); File.WriteAllLines(own[3], new[] { "time_s,state", "95,in game" });
                    File.WriteAllLines(own[0], new[] { "time_s,timed,game_ram_mb,game_committed_mb,ram_free_mb" }.Concat(Enumerable.Range(1, 90).Select(i => $"{i},1,{9000 + i},1,{(i == 90 ? 1024 : 4096)}")));
                    File.WriteAllLines(own[1], new[] { "timestamp, power.draw [W], temperature.gpu, clocks.current.graphics [MHz], utilization.gpu [%], memory.used [MiB]" }.Concat(Enumerable.Range(10, 40).Select(i => $"2026/01/02 00:00:{i}.100, 150.00, {i + 40}, 2900, 97, 15360")));
                    File.WriteAllLines(own[2], new[] { "utc,period_ms,presents" }.Concat(Enumerable.Range(10, 40).Select(i => $"2026-01-02T00:00:{i}.1Z,1000,{i}")));
                    string all() => string.Join("\n", BugReport.LedUp(BugReport.LedUpName, dir, build, null, asked, new[] { "free: 1 GB" }, Path.Combine(dir, "game-log.txt")).Select(l => l.Value));
                    var t = all(); None(t); Has(t, "benchmark: zone 2 night start", "last word of shaders, line 51", "last seen 95 s", "Upscaler: LARP_UPSCALER=dlss: NOT APPLIED (fsr)", "the fixed cars and people", "line 21 (2 times): ", "line 31: ERROR lost <path>", "89 °C", "15.0 GB", "1.0 GB", "no counted test of it is kept", "free: 1 GB");
                    if (t.Contains("30 s") && t.IndexOf("30 s", StringComparison.Ordinal) > t.IndexOf("  0 s", StringComparison.Ordinal)) throw new Exception("not oldest first: " + t);
                    U.Write(Path.Combine(was, "run.json"), run(build + "-r1", "2026-01-01T00:00:00", "1.0", "LARP_UPSCALER=fsr", true)); t = all(); None(t); Has(t, "graphics driver: 1.0, now 2.0", "settings then, not now: LARP_UPSCALER=fsr", "LARP_GAMERTAG=<name>");
                    // (Play: its crash is reported before its session.json is there)
                    Directory.CreateDirectory(play); File.WriteAllLines(play + ".log", log); U.Write(Path.Combine(before, "session.json"), "{\"started\":\"2026-01-01T00:00:00\",\"seconds\":600,\"normal_end\":true,\"build_fingerprint\":\"z\",\"pc\":{\"lab\":\"3.1.0\"}}"); File.WriteAllLines(Path.Combine(before, "settings.txt"), asked);
                    t = BugReport.LedUp(BugReport.LedUpName, play, build, null, asked, null, play + ".log").Single().Value; None(t); Has(t, "Play, started 2026-01-01T00:00:00", "Test Lab: 3.1.0, now " + Report.Version, "line 31: ERROR lost"); if (t.Contains("settings then")) throw new Exception("the same settings told as changed: " + t);
                    // (nothing there: nothing said, nothing thrown)
                    BugReport.LedUp("x", Path.Combine(folder, "none"), build, null, new string[0], null, Path.Combine(folder, "none.log"));
                    // the yes of 3.1.0 sends what it was given for, the new one this too; Fit never shortens it
                    string sent(string more) { Lab.Set("SendBugReports", "1"); Lab.Set("ReportsFull", "1"); Lab.Set("ReportsMore", more); var had = new HashSet<string>(Directory.Exists(BugReport.Outbox) ? Directory.GetFiles(BugReport.Outbox) : new string[0]); BugReport.FromCrash(Path.Combine(dir, "crash.txt"), build + more, null, asked, Path.Combine(dir, "game-log.txt")); var made = Directory.GetFiles(BugReport.Outbox).Where(f => !had.Contains(f)).ToList(); var s = string.Join("", made.Select(U.Read)); foreach (var f in made) File.Delete(f); return s; }
                    t = sent("0"); if (t == "" || t.Contains(BugReport.LedUpName)) throw new Exception("an old yes sends the new part, or nothing at all"); t = sent("1"); None(t); Has(t, BugReport.LedUpName, "Crash record", "End of the game's log");
                }
                finally { foreach (var k in said) Lab.Set(k.Key, k.Value); foreach (var f in own) File.Delete(f); if (File.Exists(play + ".log")) File.Delete(play + ".log"); foreach (var d in new[] { folder, play, before }) if (Directory.Exists(d)) Directory.Delete(d, true); }
            });
            step("bug report scrubber: every short form of an IPv6 address goes, as on the relay; times, versions, ratios and C++ names stay", () =>
            {
                foreach (var (from, to) in new[] {
                    ("listening on ::1 port 80", "listening on <ip> port 80"), ("AMD driver 26.10.21.01 (gpu_driver: \"26.10.21.01\", at 8.8.4.4)", "AMD driver 26.10.21.01 (gpu_driver: \"26.10.21.01\", at <ip>)"), ("[::1]:8080", "[<ip>]:8080"), ("addr fe80::1 ok", "addr <ip> ok"), ("dns 2001:db8::5.", "dns <ip>."),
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
                    var logs = BugReport.RecentLogs(null, "x"); var t = logs.FirstOrDefault(l => l.Key.StartsWith("Last benchmark: end")).Value;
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
        }
    }
}
