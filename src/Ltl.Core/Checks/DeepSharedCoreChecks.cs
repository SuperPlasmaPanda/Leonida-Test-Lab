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
                Same(BugReport.Scrub("VICTORY_RT=1 for Victor", "Victor", "PC-ABC"), "VICTORY_RT=1 for <user>");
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
            step("a result shared by hand while the board can't be reached waits, and goes out when it is asked again", () =>
            {
                var relay = Lab.Get("ReportRelay", null); var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); probe.Start(); int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
                const string run = "selftest-shared-later"; var outbox = Path.Combine(Community.Outbox, run + ".json"); var sent = Path.Combine(Community.Sent, run + ".json");
                try
                {
                    Lab.Set("ReportRelay", $"http://localhost:{port}/"); Directory.CreateDirectory(Community.Outbox); U.Write(outbox, "{}");
                    Same(Community.SendAsked(run), Community.NotSentYet); Must(File.Exists(outbox), "it does not wait");
                    using (var web = new HttpListener())
                    {
                        web.Prefixes.Add($"http://localhost:{port}/"); web.Start(); System.Threading.Tasks.Task.Run(() => { try { web.GetContext().Response.Close(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } });
                        Must(Community.SendAsked(run) == null && File.Exists(sent), "it was not sent when it was asked again");
                    }
                }
                finally { File.Delete(outbox); File.Delete(sent); var l = U.Lines(Lab.CfgFile).Where(x => !x.StartsWith("ReportRelay=")).ToList(); if (relay != null) l.Add("ReportRelay=" + relay); File.WriteAllLines(Lab.CfgFile, l); }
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
            step("a run with no picture yet is looked at once, and again when it has one", () =>
            {
                const string run = "selftest-no-picture"; var pic = Lab.R(run + "-shot-end.jpg");
                try
                {
                    Data.RenewIndex(); Must(!Data.PictureKnown(run), "known before it was looked at"); Data.Picture(run); Must(Data.PictureKnown(run), "no picture: asked again without end");
                    File.WriteAllText(pic, "x"); Data.RenewIndex(); Must(!Data.PictureKnown(run), "its first picture is not looked at");
                }
                finally { File.Delete(pic); Data.Forget(run); Data.RenewIndex(); }
            });
            step("the runs' small files are opened once: kept for the next start, and read again when they change", () =>
            {
                string a = Lab.R("selftest-kept-switches.txt"), b = Lab.R("selftest-kept-status.txt"), all = Path.Combine(Lab.Results, "kept", "run-files.bin");
                var was = File.Exists(all) ? File.ReadAllBytes(all) : null; var old = DateTime.UtcNow.AddHours(-1);
                void Put(string f, string text, DateTime at) { File.WriteAllText(f, text); File.SetLastWriteTimeUtc(f, at); }
                (string A, string B, int Opened) Look() { using (var k = KeptReads.Start()) return (U.Read(a), U.Read(b), k.Opened); }
                void Is((string A, string B, int Opened) got, string wantA, string wantB, int opened, string when) => Must(got == (wantA, wantB, opened), $"{when}: \"{got.A}\", \"{got.B}\", {got.Opened} opened");
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(all)); File.Delete(all); Put(a, "\uFEFFONE=1\r\nå", old); Put(b, "two", old);
                    Is(Look(), "ONE=1\r\nå", "two", 2, "the first time"); Is(Look(), "ONE=1\r\nå", "two", 0, "the second time");
                    Put(b, "2wo", old.AddSeconds(1)); Is(Look(), "ONE=1\r\nå", "2wo", 1, "one changed, as long as before"); Put(b, "longer", old.AddSeconds(1)); Is(Look(), "ONE=1\r\nå", "longer", 1, "one longer, of the same date");
                    using (KeptReads.Start()) { Put(a, "new", old.AddMinutes(1)); U.Read(a); }
                    Is(Look(), "new", "longer", 0, "one read alone: the other stays kept");
                    File.Delete(b); Is(Look(), "new", "", 0, "one deleted");
                    Put(b, "now", DateTime.UtcNow); Is(Look(), "new", "now", 1, "one just written"); Is(Look(), "new", "now", 1, "one just written, again: not kept yet"); Put(b, "two", old); Look();
                    var whole = File.ReadAllBytes(all); File.WriteAllBytes(all, whole.Take(whole.Length - 9).ToArray()); Is(Look(), "new", "two", 2, "the kept file cut off"); File.WriteAllText(all, "something else"); Is(Look(), "new", "two", 2, "the kept file damaged"); Is(Look(), "new", "two", 0, "and made again");
                    Must(KeptReads.Now == null, "still reading from the kept files after the end");
                    Must(Directory.GetFiles(Path.GetDirectoryName(all)).Length == 1, "a part was left behind");
                }
                finally { File.Delete(a); File.Delete(b); if (was != null) File.WriteAllBytes(all, was); else File.Delete(all); }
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
            step("a run of a build's second program has a name of its own", () =>
            {
                string top = Path.Combine(Path.GetTempPath(), "b"); string P(string p) => Path.Combine(top, Path.Combine(p.Split('/')));
                foreach (var (main, exe, word) in new[] { ("tequila.exe", "tequila.exe", ""), ("tequila.exe", "native/tequila.exe", "native"), ("tequila.exe", "native/bin/tequila.exe", "native"), ("suspect-classic.exe", "suspect-native.exe", "native"), ("suspect.exe", "suspect-classic.exe", "classic"),
                    ("Larp/bin/larp.exe", "Larp/bin/larp.exe", ""), ("larp.exe", "bin/larp.exe", ""), ("Larp/bin/larp.exe", "src/target/release/larp.exe", ""), ("larp-avx2.exe", "larp.exe", ""), ("larp.exe", "larp-znver5.exe", ""), ("visix.exe", "hustler.exe", "") })
                    Same(BuildProgram.Word(top, P(main), P(exe)), word);
                Same(string.Join("|", U.Pretty("zq-0.7.2 (native)")), "Zq|0.7.2 · native"); Must(BuildVersion.Newer("zq-0.7.3 (native)", "zq-0.7.2 (native)", null) && !BuildVersion.Newer("zq-0.7.3", "zq-0.7.2 (native)", null), "the versions of two programs mixed");
            });
            step("a run with path tracing has a name of its own, and is one of the same build", () =>
            {
                object Run(string build, params string[] set) => new Dictionary<string, object> { ["benchmark_build"] = build, ["launcher_settings"] = new List<object> { "ZQ_PATH_TRACING=off" }, ["extra_settings"] = set.Cast<object>().ToList() };
                var full = new[] { "ZQ_PT_LITE=1", "ZQ_PT_ENABLE_SUN=1", "ZQ_PT_GI_BOUNCE_STRENGTH=0.75" };
                foreach (var (build, set, name) in new[] { ("zq-0.8.1 (native)", full, "zq-0.8.1 (native, path tracing)"), ("zq-0.8.1 (native)", new[] { "ZQ_PT_LITE=1", "ZQ_PT_ENABLE_SUN=0" }, "zq-0.8.1 (native, path tracing lite)"),
                    ("zq-0.8.1", new[] { "ZQ_PATH_TRACING=on" }, "zq-0.8.1 (path tracing)"), ("zq-0.8.1", new[] { "ZQ_PATH_TRACING=on", "ZQ_PATH_TRACING=0" }, "zq-0.8.1"), ("zq-0.8.1", new[] { "ZQ_PT_LITE=0", "ZQ_PT_ENABLE_SUN=1", "ZQ_RAY_TRACING=1" }, "zq-0.8.1"), ("zq-0.8.1", new string[0], "zq-0.8.1") })
                {
                    Same(BuildProgram.NameOf(Run(build, set)), name); Same(BuildProgram.NameOf(Run(name, set)), name); Same(BuildProgram.Bare(name), build);   // (read again: not named twice)
                    Must(new KnownBuild { Name = build, Dir = "", Exe = "" }.Is(name), "not of its build: " + name);
                }
                var dir = Path.Combine(Path.GetTempPath(), "ltl-pt-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
                try
                {
                    var asked = Run("zq-0.8.1 (native)", full); File.WriteAllText(Path.Combine(dir, "settings-check.json"), "{\"items\":[{\"name\":\"Path tracing\",\"ok\":true}]}"); RunValid.Judge(asked, dir); Same(BuildProgram.NameOf(asked), "zq-0.8.1 (native, path tracing)");
                    File.WriteAllText(Path.Combine(dir, "settings-check.json"), "{\"items\":[{\"name\":\"Path tracing\",\"ok\":false}]}"); RunValid.Judge(asked, dir); Same(BuildProgram.NameOf(asked), "zq-0.8.1 (native, path tracing left out)"); Same(BuildProgram.Bare(BuildProgram.NameOf(asked)), "zq-0.8.1 (native)");
                }
                finally { Directory.Delete(dir, true); }
                Same(string.Join("|", U.Pretty("zq-0.8.1 (native, path tracing)")), "Zq|0.8.1 · native, path tracing");
                // (dates a day apart and numbers together: 3 is newer than 2, 2 than 1, and 1, which came out last, than 3)
                var day = new DateTime(2026, 12, 1); var outAt = new Dictionary<string, DateTime?> { ["zq-0.1"] = day.AddHours(40), ["zq-0.2"] = day.AddHours(20), ["zq-0.3"] = day, ["zq-0.0"] = day.AddDays(-9) };
                var gone = BuildVersion.Past(outAt.Keys, b => outAt[b]); Must(gone.SetEquals(new[] { "zq-0.0" }), "hidden as older: " + string.Join(", ", gone));
                Must(BuildVersion.Past(new[] { "zq-0.1", "zq-0.2", "zz-0.1" }, null).SetEquals(new[] { "zq-0.1" }), "the older version stays");
                Must(BuildVersion.Newer("zq-0.8.2 (path tracing)", "zq-0.8.1 (path tracing)", null) && !BuildVersion.Newer("zq-0.8.2", "zq-0.8.1 (path tracing)", null) && !BuildVersion.Newer("zq-0.8.2 (path tracing)", "zq-0.8.1", null), "one hides the other as older");
                string on = "Native PT: first live dispatch succeeded lane=Sun owner=PathTracing(2)", loading = "Native PT suspended: loading";
                bool? said(params string[] log) => SettingsCheck.Run(full, log).Items.FirstOrDefault(i => i.Name == "Path tracing")?.Ok;
                Must(said(loading, on) == true && said(on, loading) == false && said(loading) == false && said("nothing of it") != true, "on or left out");
            });
            if (!OperatingSystem.IsWindows()) step("two programs of one build: a row each, on the board, in the build list and when shared", () =>
            {
                var id = "zq" + Guid.NewGuid().ToString("N").Substring(0, 8) + "-0.7.2"; var dir = Path.Combine(Lab.Builds, id); var sum = Lab.R("summary.csv"); string were = File.Exists(sum) ? File.ReadAllText(sum) : null; var record = Lab.R(Path.Combine("launchers", id + ".txt")); var labels = new List<string>();
                string program(string name) { var f = Path.Combine(dir, name); Directory.CreateDirectory(Path.GetDirectoryName(f)); var b = new byte[(1 << 20) + 64]; File.ReadAllBytes("/bin/sh").AsSpan(0, 64).CopyTo(b); Encoding.ASCII.GetBytes(" --execute SELFTESTB_GAME_DIR ").CopyTo(b, 4096); File.WriteAllBytes(f, b); if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(f, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); return f; }
                object Saved(string label, string exe, double fps)
                {
                    labels.Add(label); var run = new Dictionary<string, object> { ["result_schema"] = 1, ["label"] = label, ["build"] = Report.BuildName(label), ["benchmark_build"] = id, ["exe"] = exe, ["counted"] = true, ["console"] = "Series X", ["method"] = FrameTimer.Name, ["started"] = "2026-01-01T10:00:00", ["tool_set"] = "", ["frames"] = new Dictionary<string, object> { ["fps_median"] = fps, ["fps_1pct_low"] = fps }, ["result"] = "done" };
                    U.Write(Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "run.json"), Json.Write(run)); U.Append(sum, $"{label},10:00,0,{U.F(fps, "0.0")},0,0,0,0,0,0,0,done"); return run;
                }
                string Rows() => string.Join(" ", SavedResult.Ranked().Where(r => labels.Contains(r.Label)).GroupBy(r => r.Build).Select(g => g.Key.Substring(id.Length) + "=" + U.F(g.Average(r => r.Fps), "0")));
                try
                {
                    var fresh = program("zq-renamed"); Must(!Engine.ProcNames.Contains("zq-renamed") && Engine.KnownGame(fresh) && !Engine.KnownGame("/bin/sh") && !Engine.KnownGame(null), "a new program of a build is not taken for a game, or another program is"); File.Delete(fresh);
                    var main = program("zqgame"); var second = program("native/zqgame"); if (were == null) U.Write(sum, "label,when,world_rows,fps,ms_per_frame,frame_ms_max,gpu_ms,cpu_prepare_ms,copyback_ms,dropped,tables_refused,result\r\n");
                    var c = Saved(id + "c-r1", main, 34); var n = Saved(id + "n-r1", second, 51); Saved(id + "o-r1", "", 30);
                    Same(Rows(), "=32  (native)=51"); Same(BugReport.UsedBuild(n), id + " (native)"); ((Dictionary<string, object>)n)["benchmark_build"] = id + " (native)"; Same(BugReport.UsedBuild(n), id + " (native)"); Same(BugReport.UsedBuild(c), id);
                    U.Write(record, $"none\r\n{second}\r\n\r\n{dir}\r\n"); var listed = Data.KnownBuilds().Where(b => (b.Name ?? "").StartsWith(id)).ToList();
                    Same(string.Join(" ", listed.Select(b => b.Name.Substring(id.Length) + ":" + Path.GetRelativePath(dir, b.Exe))), ":zqgame  (native):native/zqgame");
                    Must(!listed[0].Is(id + " (native)") && listed[1].Is(id + " (native)") && !listed[1].Is(id) && BuildProgram.OneDownload(listed[0], listed[1]), "one taken for the other");
                    Directory.Delete(dir, true); Same(Rows(), "=32  (native)=51");   // (the build deleted: its results keep their names)
                }
                finally
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true); if (File.Exists(record)) File.Delete(record); if (were == null) File.Delete(sum); else File.WriteAllText(sum, were);
                    foreach (var l in labels) if (Directory.Exists(Path.Combine(Lab.Export, Report.BuildName(l)))) Directory.Delete(Path.Combine(Lab.Export, Report.BuildName(l)), true);
                }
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
            if (!OperatingSystem.IsWindows()) step("what a program said is kept when it leaves another one running", () =>
            {
                // (more than a pipe holds, and the caller soon goes on: it waited 5 s for the one left running)
                var t = System.Diagnostics.Stopwatch.StartNew(); var said = U.Run("/bin/sh", "-c \"sleep 30 & i=0; while [ $i -lt 20000 ]; do echo said $i; i=$((i+1)); done; echo wrong >&2\"", null, 20000, out var code) ?? "";
                Must(code == 0 && said == string.Concat(Enumerable.Range(0, 20000).Select(i => $"said {i}\n")) + "wrong\n", $"lost: {said.Length} characters, code {code}"); Must(t.ElapsedMilliseconds < 4000, $"waited {t.ElapsedMilliseconds} ms");
            });
            if (!OperatingSystem.IsWindows()) step("what one left running still says is waited for, however long it talks", () =>
            {
                // (for longer than the 5 s after which it was cut off)
                var said = U.Run("/bin/sh", "-c \"(i=0; while [ $i -lt 55 ]; do sleep 0.1; echo said $i; i=$((i+1)); done; sleep 30) & echo first\"", null, 60000) ?? "";
                Must(said == "first\n" + string.Concat(Enumerable.Range(0, 55).Select(i => $"said {i}\n")), "cut off after: " + said.Split('\n').Reverse().Skip(1).FirstOrDefault());
            });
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
            step("an error the Lab goes on after is written down once for its place in the code", () =>
            {
                var file = Lab.R("skipped-errors.txt"); int before = U.Lines(file).Length;
                for (int i = 0; i < 3; i++) try { File.ReadAllText(Path.Combine(Lab.Root, "not there")); } catch (Exception e) { Diagnostics.Skipped(e); }
                var said = U.Lines(file).Skip(before).ToList(); Must(said.Count == 1 && said[0].Contains("DeepSharedCoreChecks.cs:") && said[0].Contains("FileNotFoundException"), string.Join(" / ", said));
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
