using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace Ltl
{
    static class DeepSharedCoreChecks
    {
        static void Same(string got, string want) { if (got != want) throw new Exception($"\"{got}\" (expected \"{want}\")"); }
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }

        static string Refused => Path.Combine(Path.GetDirectoryName(BugReport.Sent), "refused");

        internal static void Run(Action<string, Action> step)
        {
            step("bug report scrubber: brackets, apostrophes and commas in a folder's name; a path after a written line break", () =>
            {
                foreach (var (from, to) in new[] {
                    (@"open C:\Users\Sean O'Brien\Games\a.log failed", @"open <path>\a.log failed"), (@"D:\Secret (old)\GTA 6\game.exe", @"<path>\game.exe"), (@"D:\Secret(old) stuff\x\y.sav gone", "<path> gone"),
                    (@"E:\[Secret] mods\my (best one) pack\z.dll", @"<path>\z.dll"), (@"in C:\Program Files (x86)\Secret\app.exe (nvngx)", @"in <path>\app.exe (nvngx)"), (@"D:\Secret,Two\a.ini", @"<path>\a.ini"),
                    (@"loaded C:\a\b.dll (x64), then foo", @"loaded <path>\b.dll (x64), then foo"), (@"C:\a\b.dll,12,0.5", @"<path>\b.dll,12,0.5"), (@"{""say"":""failed\nC:\\Users\\Secret\\a.log""}", @"{""say"":""failed\n<path>\a.log""}"), (@"(C:\a\b.dll)", @"(<path>\b.dll)"),
                    (@"C:\a\x.dll;D:\Secret\y.dll", @"<path>\x.dll;<path>\y.dll") })
                    Same(BugReport.Scrub(from, "maxp", "DESKTOP-ABC"), to);
                if (Os.Name == "Linux") foreach (var (from, to) in new[] { ("at /mnt/Secret (old)/My games/a.log", "at <path>/a.log"), ("/mnt/[Secret] x/a/b.so (deleted)", "<path>/b.so (deleted)") }) Same(BugReport.Scrub(from, "maxp", "pop-os"), to);
                // (a hard line must not take minutes)
                var t = System.Diagnostics.Stopwatch.StartNew(); BugReport.Scrub(string.Concat(Enumerable.Repeat(@"C:\a (b) c, ", 2000)) + new string('(', 3000) + string.Concat(Enumerable.Repeat(" word", 3000)), "maxp", "pop-os"); Must(t.ElapsedMilliseconds < 5000, $"a long line took {t.ElapsedMilliseconds} ms");
            });
            step("bug report scrubber: gamertags, account numbers, passwords and tokens go; settings stay", () =>
            {
                foreach (var (from, to) in new[] {
                    ("Settings: LARP_FRAME_RATE=60 LARP_GAMERTAG=Big Max 77 LARP_HDR=off", "Settings: LARP_FRAME_RATE=60 LARP_GAMERTAG=<name> LARP_HDR=off"), ("{\"gamertag\": \"Big Max\", \"fps\": 3}", "{\"gamertag\": \"<name>\", \"fps\": 3}"), ("hdr=off, gamertag=Big Max, rt=on", "hdr=off, gamertag=<name>, rt=on"),
                    ("user 76561198012345678 signed in", "user <id> signed in"), ("STEAM_0:1:1234567 [U:1:1234567]", "<id> <id>"), ("xuid: 2535412345678901", "xuid: <name>"), ("id 2535412345678901.", "id <id>."),
                    ("Authorization: Bearer abcdef0123456789xyz", "Authorization: <secret>"), ("password=hunter2 ok", "password=<secret> ok"), ("https://cdn.example.com/a.zip?ex=1&hm=abcdef&v=2", "https://cdn.example.com/a.zip?ex=1&hm=<secret>&v=2"),
                    ("clone https://max:ghp_abcdefghijklmnopqrstuvwxyz0123@github.com/a/b", "clone https://<user>@github.com/a/b"), ("https://www.youtube.com/watch?v=abc123", "https://www.youtube.com/watch?v=abc123"),
                    ("max_tokens: 3, monkey=1, frame_generation=off", "max_tokens: 3, monkey=1, frame_generation=off") })
                    Same(BugReport.Scrub(from, "maxp", "DESKTOP-ABC"), to);
            });
            step("bug reports: what the relay takes, whatever the account is called and however long the texts are", () =>
            {
                // (as an account called "user" or "bug" would do: the Lab's own words are not looked through for names)
                var name = Environment.UserName; var r = BugReport.Make("lab-error", new string('x', 500) + " " + name, new string('b', 300), null, new string('a', 5000), null, new[] { new string('p', 285) + " maxpower@example.com" });
                Must(Json.S(r, "kind") == "lab-error" && Json.S(r, "lab_version") == Report.Version && Json.S(r, "fingerprint").Length == 16, "the Lab's own fields");
                foreach (var (k, max) in new[] { ("check", 200), ("build", 120), ("build_name", 120), ("build_version", 60), ("asked", 1000) }) Must((Json.S(r, k) ?? "").Length <= max, $"{k} is longer than the relay takes");
                Must(!Json.Write(r).Contains("maxpower"), "an address cut in half stayed: " + Json.Write(Json.L(r, "proof")));
                var logs = Enumerable.Range(1, 8).Select(i => new KeyValuePair<string, string>("log " + i, string.Concat(Enumerable.Repeat("ошибка \"x\"\n", BugReport.LogMax / 11)))).ToList();
                var u = BugReport.MakeUser(true, string.Join(" ", Enumerable.Repeat(name, 60)), string.Join(" ", Enumerable.Repeat(name, 2000)), null, null, logs);
                Must(Encoding.UTF8.GetByteCount(Json.Write(u)) <= 64 * 1024 && Json.L(u, "logs").Count == 8, "a report with 8 long logs is bigger than the relay takes");
                Must(Json.S(u, "title").Length <= BugReport.TitleMax && Json.S(u, "message").Length <= BugReport.MessageMax && Json.S(u, "kind") == "user-bug", "title or message too long");
            });
            step("bug reports: one the relay refuses does not hold up the others, and is not sent again", () =>
            {
                var relay = Lab.Get("ReportRelay", null); var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); probe.Start(); int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
                using (var web = new HttpListener())
                {
                    web.Prefixes.Add($"http://localhost:{port}/"); web.Start(); int asked = 0;
                    var t = new System.Threading.Thread(() => { try { while (true) { var c = web.GetContext(); asked++; string text; using (var rd = new StreamReader(c.Request.InputStream)) text = rd.ReadToEnd(); c.Response.StatusCode = text.Contains("bad one") ? 400 : text.Contains("busy one") ? 429 : 200; var b = Encoding.UTF8.GetBytes("{\"ok\":true}"); c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); } } catch (Exception) { } }) { IsBackground = true }; t.Start();
                    var made = new[] { ("user-0selftest-a.json", "bad one"), ("user-1selftest-b.json", "busy one"), ("user-2selftest-c.json", "good one") };
                    string at(string dir, int i) => Path.Combine(dir, made[i].Item1);
                    try
                    {
                        Lab.Set("ReportRelay", $"http://localhost:{port}/"); foreach (var (f, text) in made) U.Write(Path.Combine(BugReport.Outbox, f), text);
                        BugReport.SendPending();
                        Must(File.Exists(at(BugReport.Sent, 2)), "the good report behind a refused one was not sent"); Must(!File.Exists(at(BugReport.Outbox, 0)) && File.Exists(at(Refused, 0)), "the refused one is still waiting"); Must(File.Exists(at(BugReport.Outbox, 1)), "one over the day's limit does not wait");
                    }
                    finally
                    {
                        foreach (var d in new[] { BugReport.Outbox, BugReport.Sent, Refused }) for (int i = 0; i < made.Length; i++) if (Directory.Exists(d)) File.Delete(at(d, i));
                        var l = U.Lines(Lab.CfgFile).Where(x => !x.StartsWith("ReportRelay=")).ToList(); if (relay != null) l.Add("ReportRelay=" + relay); File.WriteAllLines(Lab.CfgFile, l);
                    }
                }
            });
            step("one crash makes one bug report: the result it cost is not reported as well", () =>
            {
                string label = "selftest-onecrash", crash = Lab.R(label + "-crash.txt"), relay = Lab.Get("ReportRelay", null), on = Lab.Get("SendBugReports", "0"); var had = new HashSet<string>(Directory.Exists(BugReport.Outbox) ? Directory.GetFiles(BugReport.Outbox) : new string[0]);
                List<string> made() => Directory.Exists(BugReport.Outbox) ? Directory.GetFiles(BugReport.Outbox).Where(f => !had.Contains(f)).ToList() : new List<string>();
                try
                {
                    Lab.SetMany(new Dictionary<string, string> { ["ReportRelay"] = "", ["SendBugReports"] = "1" }); var run = new RunFacts { Label = label, Tree = "", Exe = "", Result = "not counted", Rejection = "capture timed out" };
                    File.WriteAllLines(crash, new[] { "crash record of x", "likely cause: the graphics card dropped the game" }); BugReport.FromRun(run); Must(made().Count == 0, "a second report was made");
                    File.Delete(crash); BugReport.FromRun(run); Must(made().Count == 1, "a lost result without a crash was not reported");
                }
                finally
                {
                    File.Delete(crash); foreach (var f in made()) File.Delete(f);
                    var l = U.Lines(Lab.CfgFile).Where(x => !x.StartsWith("ReportRelay=")).ToList(); if (relay != null) l.Add("ReportRelay=" + relay); File.WriteAllLines(Lab.CfgFile, l); Lab.Set("SendBugReports", on);
                }
            });
            step("the bug button attaches the build's own last session, not one of a build whose name starts the same", () =>
            {
                string a = Path.Combine(Lab.R("play"), "selftestb-20260101-000000"), b = Path.Combine(Lab.R("play"), "selftestb-0.9.0-20260102-000000");
                try
                {
                    U.Write(b + ".log", "of the other build"); Directory.CreateDirectory(b); U.Write(a + ".log", "of this build"); Directory.CreateDirectory(a); Directory.SetLastWriteTime(a, DateTime.Now.AddHours(-1));
                    var t = BugReport.RecentLogs("selftestb", "x").FirstOrDefault(l => l.Key.StartsWith("Last Play: end")).Value; Same(t, "of this build");
                }
                finally { foreach (var d in new[] { a, b }) { File.Delete(d + ".log"); if (Directory.Exists(d)) Directory.Delete(d, true); } }
            });
            step("\"your report is fixed\" is said only of this PC's own reports", () =>
            {
                string sent = Path.Combine(BugReport.Sent, "user-00000000selftest-20260101-000000.json"), issues = Path.Combine(Path.GetDirectoryName(BugReport.Sent), "issues.json"), was = File.Exists(issues) ? U.Read(issues) : null, told = Lab.Get("FixedTold", "");
                try
                {
                    U.Write(sent, "{}"); U.Write(issues, "[{\"number\":990001,\"title\":\"a\",\"state\":\"closed\",\"body\":\"Another user's bug\",\"labels\":[]},{\"number\":990002,\"title\":\"b\",\"state\":\"closed\",\"body\":\"fingerprint: 00000000selftest\",\"labels\":[]}]");
                    Same(string.Join(",", BugReport.FixedNews().Select(i => i.Number)), "990002");
                }
                finally { File.Delete(sent); if (was == null) File.Delete(issues); else U.Write(issues, was); Lab.Set("FixedTold", told); }
            });
            step("community: a run is sent as measured by the Lab that measured it, and a private setting's value stays here", () =>
            {
                var run = new Dictionary<string, object> { ["test_lab_version"] = "2.0.12", ["build"] = "a-1.0", ["frames"] = new Dictionary<string, object>(), ["pc"] = new Dictionary<string, object>(),
                    ["extra_settings"] = new List<object> { "LARP_PLAYER_NAME=Big Max", @"LARP_SAVE_ROOT=C:\Users\maxp\x", "LARP_QUALITY=max" } };
                Same(Json.S(Community.Make(run, null, "x", "y"), "lab_version"), "2.0.12");
                Same(string.Join(" ", Community.Changes(run).Select(c => Json.S(c, "value"))), "(private) (path) max");
            });
            step("clean-up deletes a folder whose files differ only in capitals", () =>
            {
                var dir = Lab.R("selftest-capitals"); Directory.CreateDirectory(dir);
                try { foreach (var n in Os.Name == "Linux" ? new[] { "README", "readme" } : new[] { "README" }) File.WriteAllText(Path.Combine(dir, n), n); File.SetAttributes(Path.Combine(dir, "README"), FileAttributes.ReadOnly); new CleanupPlan(dir, true).Delete(); Must(!Directory.Exists(dir), "still there"); }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
            step("a Linux crash dump and a recording's text count as recordings", () =>
            {
                var made = new[] { "selftest-crash.core", "selftest-crash.core.zst", "selftest-recording.perf.txt" }.Select(Lab.R).ToList();
                try { foreach (var f in made) File.WriteAllText(f, "x"); var got = Captures.Files().Select(f => f.Item1).ToList(); Must(made.All(got.Contains), "not counted: " + string.Join(", ", made.Except(got))); }
                finally { foreach (var f in made) File.Delete(f); }
            });
            step("a file that cannot be written whole stays as it was", () =>
            {
                var f = Lab.R("selftest-write.txt"); U.Write(f, "first");
                // (whoever has the old file open still reads all of it: it was never emptied. Windows may have to write into a file that is open)
                try { using (var open = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))) { U.Write(f, "second"); if (Os.Name == "Linux") Same(open.ReadToEnd(), "first"); } Same(U.Read(f), "second"); Must(Directory.GetFiles(Lab.Results, "selftest-write.txt.*.tmp").Length == 0, "a leftover beside it"); }
                finally { File.Delete(f); }
            });
            if (!OperatingSystem.IsWindows()) step("a build updated to a program of another name stays in the list", () =>
            {
                var dir = Path.Combine(Lab.Builds, "selftest-renamed"); Directory.CreateDirectory(dir);
                string program(string name) { var f = Path.Combine(dir, name); var b = new byte[(1 << 20) + 64]; File.ReadAllBytes("/bin/sh").AsSpan(0, 64).CopyTo(b); Encoding.ASCII.GetBytes(" --execute SELFTESTB_GAME_DIR ").CopyTo(b, 4096); File.WriteAllBytes(f, b); if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(f, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); return f; }
                string listed() => Data.KnownBuilds().FirstOrDefault(b => b.Name == "selftest-renamed")?.Exe;
                try { var a = program("one"); Same(listed(), a); File.Delete(a); var c = program("two"); Same(listed(), c); }
                finally { Directory.Delete(dir, true); }
            });
            if (Os.Name == "Linux") step("a program that leaves another one running is not waited for without end", () =>
            {
                var t = System.Diagnostics.Stopwatch.StartNew(); U.Run("/bin/sh", "-c \"sleep 30 & sleep 30\"", null, 300); Must(t.ElapsedMilliseconds < 8000, $"waited {t.ElapsedMilliseconds} ms");
            });
            step("a download cut off or not as published leaves the file that was there", () =>
            {
                var from = Lab.R("selftest-from.bin"); var to = Lab.R("selftest-to.bin"); U.Write(from, "new"); U.Write(to, "old");
                try
                {
                    try { Net.Download(new Uri(from).AbsoluteUri, to, new string('0', 64)); throw new Exception("taken with a wrong checksum"); } catch (Exception e) when (e.Message.Contains("did not match")) { }
                    Same(U.Read(to), "old"); Must(!File.Exists(to + ".part"), "its part was left");
                    Net.Download(new Uri(from).AbsoluteUri, to, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(from)))); Same(U.Read(to), "new"); Must(!File.Exists(to + ".part"), "its part was left");
                }
                finally { File.Delete(from); File.Delete(to); }
            });
            if (!OperatingSystem.IsWindows()) step("a file written through a link stays a link, and keeps who may read it", () =>
            {
                var f = Lab.R("selftest-real.txt"); var link = Lab.R("selftest-link.txt"); U.Write(f, "a"); File.CreateSymbolicLink(link, f);
                try
                {
                    U.Write(link, "b"); Must(new FileInfo(link).LinkTarget != null, "the link was replaced"); Same(U.Read(f), "b");
                    if (OperatingSystem.IsWindows()) return;
                    File.SetUnixFileMode(f, UnixFileMode.UserRead | UnixFileMode.UserWrite); U.Write(f, "c"); Must(File.GetUnixFileMode(f) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "others may read it now");
                }
                finally { File.Delete(link); File.Delete(f); }
            });
            if (!OperatingSystem.IsWindows()) step("what a program said is kept when it leaves another one running", () => Must((U.Run("/bin/sh", "-c \"echo said; sleep 30 &\"", null, 20000) ?? "").Contains("said"), "lost"));
            step("a run's name the Windows helper would refuse is refused in the queue", () =>
            {
                foreach (var ok in new[] { "vodka-0.9.1-r1", "a_b.c", new string('a', 114) }) Must(QueueCheck.NameProblem(ok) == null, QueueCheck.NameProblem(ok));
                foreach (var no in new[] { "my test-r1", "caf\u00e9-r1", "a,b", "a+b", "a'b", "a/b", "", "con-r1", "nul.x-r1", "a.-r1", new string('a', 115) }) Must(QueueCheck.Problems(new[] { no, "REPO=x" }, out _).Count > 0, no + " was let in");
            });
            step("a run over an hour long still reads as going on", () =>
            {
                Must(Data.Going("Timing (85%, 125:00)") && Data.Going("Timing (85%, 05:00)") && !Data.Going("external: timed"), "read wrong"); Must(!Data.Over("Timing (85%, 125:00)"), "read as over");
            });
            step("reports: a comma and a space in a folder's name, and brackets at the end of a file's name", () =>
            {
                foreach (var (from, to) in new[] { (@"C:\Games\Smith, John\save gone", "<path> gone"), (@"C:\My games\Old Smith, John Paul\save\a.txt x", @"<path>\a.txt x"), (@"C:\a\plan(Some Name).txt x", "<path> x"),
                    (@"C:\a\b.dll, Bin\c failed", @"<path>\b.dll, Bin\c failed"), (@"C:\a\b, then more", "<path>, then more"), (@"C:\a\b, C:\c\d", "<path>, <path>") }) Same(BugReport.Scrub(from, "maxp", "DESKTOP-ABC"), to);
            });
            step("bug report scrubber: the Lab's own folders and a setting's path go whole, whatever words their names have", () =>
            {
                Same(BugReport.ScrubValue(@"D:\Games\my old save"), "<path>"); Same(BugReport.ScrubValue("quality"), "quality");
                var was = Lab.GameDir;
                try
                {
                    Lab.GameDir = @"D:\my own games";
                    foreach (var text in new[] { @"D:\my own games was opened", @"d:/MY own games was opened", @"D:\\my own games was opened" }) Same(BugReport.Scrub(text), "<path> was opened");
                    Same(BugReport.Scrub(@"D:\my own games\a.dll x"), @"<path>\a.dll x");
                }
                finally { Lab.GameDir = was; }
            });
            step("a settings check names the settings it did not look at", () =>
            {
                string why(params string[] asked) => SettingsCheck.Run(asked, new[] { "present: frame_generation=off" }).Why;
                Must(why("LARP_FRAME_GENERATION=off", "VICTORY_HAZE=1", "REPO=x").Contains("Not checked: VICTORY_HAZE."), why("LARP_FRAME_GENERATION=off", "VICTORY_HAZE=1", "REPO=x")); Must(why("LARP_FRAME_GENERATION=off").StartsWith("Every setting"), why("LARP_FRAME_GENERATION=off"));
            });
            step("a build's setting left in the PC's environment does not reach a test", () =>
            {
                foreach (var k in new[] { "VICTORY_SELFTEST", "XCL_SELFTEST", "KYTY_SELFTEST" }) { Environment.SetEnvironmentVariable(k, "1"); try { Must(!EnvBlock.With(new Dictionary<string, string>()).Contains(k), k + " went in"); Must(EnvBlock.With(new Dictionary<string, string> { [k] = "2" }).Contains(k + "=2"), k + " asked for, but left out"); } finally { Environment.SetEnvironmentVariable(k, null); } }
            });
            step("a game closed from outside is not called crashed", () =>
            {
                foreach (var code in new[] { unchecked((int)0xC000013A), -1 }) { var said = Crash.Cause("exit code: 0x" + code.ToString("x8") + " (" + code + ")"); Must(said.Contains("from outside") && !said.Contains("crashed"), said); Must(PlayRecord.NormalEnd(code, "Windows"), code + " is a crash"); }
                Must(Crash.Cause("exit code: 0xc0000005 (-1073741819)").Contains("memory it must not"), "an access violation");
            });
            step("bug report scrubber: cleans what the relay's cleans (tools/report-relay/fixtures/scrub.json)", () =>
            {
                object all; using (var s = typeof(BugReport).Assembly.GetManifestResourceStream("Ltl.scrub.json")) using (var r = new StreamReader(s, Encoding.UTF8)) all = Json.Parse(r.ReadToEnd());
                var wrong = new List<string>(); int n = 0;
                foreach (var part in Os.Name == "Linux" ? new[] { "both", "linux" } : new[] { "both" })
                    foreach (var pair in Json.L(all, part).Cast<List<object>>())
                    {
                        // (the Lab keeps a file name it knows after "<path>")
                        n++; var got = System.Text.RegularExpressions.Regex.Replace(BugReport.Scrub((string)pair[0], "", ""), @"<path>[\\/][\w.+-]+\.[A-Za-z]\w*(?:\.\d+)*", "<path>");
                        if (got != (string)pair[1]) wrong.Add($"\"{pair[0]}\" became \"{got}\" (expected \"{pair[1]}\")");
                    }
                Must(n > 40, "no samples"); Must(wrong.Count == 0, string.Join("; ", wrong));
            });
        }
    }
}
