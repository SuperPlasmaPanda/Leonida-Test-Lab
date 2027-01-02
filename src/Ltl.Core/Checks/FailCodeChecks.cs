// Every way a test can fail has a code (FailCode), and a report about one test holds that test's own files.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class FailCodeChecks
    {
        static void Is(string got, string want, string what) { if (got != want) throw new Exception($"{what}: {got ?? "none"}, not {want ?? "none"}"); }
        internal static void Run(Action<string, Action> step)
        {
            step("failure codes: each failure has its own, and a test that did not fail has none", () =>
            {
                var twice = FailCode.All.GroupBy(c => c.Code).Where(g => g.Count() > 1).Select(g => g.Key).ToList(); if (twice.Count > 0) throw new Exception("used twice: " + string.Join(", ", twice));
                string C(string status, string issue = null, string crash = null) => FailCode.Of(crash, status, issue)?.Code;
                foreach (var ok in new[] { "done (timed, 3:20 in all)", "done (added a-1.0)", "skipped", "not run: skipped before its game started", "done (skipped, 0:20 in all)", "waiting: cut off twice, it does not start by itself", "" }) Is(C(ok), null, ok);
                Is(C("done", "a test of the Test Lab's own tools (TRIAL=1), not of the build"), null, "a tool's test");
                foreach (var (status, code) in new[] { ("not run: only 3.0 GB free on E:, where Cache is (at least 10 GB must stay free there: make room, then queue it again)", "E18"), ("not run: larp.exe cannot start on this PC: a file it needs is not on this PC: x.dll", "E17"),
                    ("not run: the game folder is not set (the folder with game_scarlett_master.exe in it)", "E11"), ("not run: the game folder is gone", "E11"), ("build failed (the build pack's steps: see its build log)", "E25"), ("not run: something nobody thought of", "E39"),
                    ("done (stuck on a menu: nothing loaded, compiled or moved for 5 min (400 s), 6:40 in all)", "E41"), ("done (stuck: the game never opened a window, and nothing loaded, compiled or moved for 5 min (400 s), 6:40 in all)", "E40"), ("done (the game closed by itself after 31 s, 0:31 in all)", "E44"),
                    ("done (bench route: FAILED: the game gave no camera, 3:00 in all)", "E47"), ("done (not counted: shaders were compiled while timed (3 files), run again, 3:00 in all)", "E62"), ("done (stopped: only 1.0 GB free on E:, 3:00 in all)", "E53") }) Is(C(status), code, status);
                Is(C("done (x, 3:00 in all)", "the camera did not turn: the picture hardly changed while it was timed"), "E63", "camera"); Is(C("done", "not the same as every other run: cars"), "E70", "not the same"); Is(C("done", "something new"), "E79", "unknown issue");
                string Crashed(string exit, string more = "") => C("done (the game closed by itself after 31 s)", null, $"crash record of a-1.0\n{exit}\n{more}\n{Crash.LastLines}\n");
                Is(Crashed("exit code: 0xc0000005 (-1073741819)"), "E97", "access violation"); Is(Crashed("exit code: 0x887a0005 (-2005270523)"), "E81", "device removed"); Is(Crashed("exit code: 0x887a0006 (-2005270522)"), "E82", "reset"); Is(Crashed("exit code: 0x00000000 (0)"), "E94", "exit 0");
                Is(Crashed("exit code: 0xffffffff (-1)"), "E93", "ended from outside"); Is(Crashed("exit code: 0x00000003 (3)"), "E96", "own code"); Is(Crashed("x"), "E98", "no sign"); Is(Crashed("exception: 0xc0000005 in nvngx_dlss.dll"), "E88", "upscaler"); Is(Crashed("exception: 0xc0000005 in larp.exe"), "E91", "own crash");
            });
            // (only where the source is at hand: a new failure text without a code is found before a release, not by a tester)
            step("failure codes: no failure text in the source is without one", () =>
            {
                var core = Source(); if (core == null) return; var without = new List<string>(); int seen = 0;
                foreach (var f in Directory.GetFiles(core, "*.cs"))
                    foreach (Match m in Regex.Matches(File.ReadAllText(f), @"(?:Done\(|Why = |return |: |\? )\$?""((?:not run: |build failed|not counted: )[^""\r\n]{6,})"))
                    {
                        var text = Regex.Replace(m.Groups[1].Value, @"\{[^{}]*(\{[^{}]*\}[^{}]*)*\}?", "x"); var words = Regex.Replace(text, "^not (run|counted): ", ""); if (Regex.Matches(words, "[a-z]{3,}").Count < 2) continue;   // (all of it comes from elsewhere)
                        seen++; if (FailCode.Of(null, text, null) is { } c && Regex.IsMatch(c.Code, "39|59|79|98")) without.Add($"{Path.GetFileName(f)}: {text}");
                    }
                if (seen < 25) throw new Exception($"only {seen} failure texts found: are they written in another way now?"); if (without.Count > 0) throw new Exception("no code for: " + string.Join(" | ", without));
            });
            step("a report about one failed test holds that test's files, not the last one's", () =>
            {
                string A(string end) => Lab.R("selftestf-1.0-r1" + end); string B(string end) => Lab.R("selftestg-1.0-r1" + end); var made = new[] { A("-ztrx.log"), A("-status.txt"), A("-crash.txt"), B("-ztrx.log") };
                try
                {
                    U.Write(made[0], "of the failed test"); U.Write(made[1], "done (the game closed by itself after 31 s, 0:31 in all)"); U.Write(made[2], "crash record of selftestf-1.0\r\nexit code: 0x00000003 (3)\r\n"); U.Write(made[3], "of a later test"); File.SetLastWriteTimeUtc(made[0], DateTime.UtcNow.AddHours(-1));
                    var logs = BugReport.RecentLogs("selftestf-1.0", "x", "selftestf-1.0-r1"); var all = string.Join("\n", logs.Select(l => l.Value)); var first = logs.FirstOrDefault(l => l.Key == "The test this is about").Value ?? "";
                    if (logs.Count > BugReport.LogsMax) throw new Exception(logs.Count + " parts"); if (!first.Contains("E96: ") || !first.Contains("exit code 3") || !all.Contains("of the failed test") || all.Contains("of a later test")) throw new Exception(first);
                }
                finally { foreach (var f in made) File.Delete(f); }
            });
            step("\"your problem is fixed\": the version comes from the patch notes, and a newer one is told again after the update", () =>
            {
                string next = "99.1", notes = $"# Changes\r\n\r\n## {next}\r\n- later (#990004)\r\n\r\n## {Report.Version}\r\n- a thing (#990003), another (#99000)\r\n"; Is(BugReport.FixedByNotes(notes, 990003), Report.Version, "in the notes"); Is(BugReport.FixedByNotes(notes, 9900), null, "a number that starts the same");
                string sent = Path.Combine(BugReport.Sent, "user-00000000selftesu-20260101-000000.json"), issues = Path.Combine(Path.GetDirectoryName(BugReport.Sent), "issues.json"), was = File.Exists(issues) ? U.Read(issues) : null, told = Lab.Get("FixedTold", "");
                string I(int n, string reason) => $"{{\"number\":{n},\"title\":\"t{n}\",\"state\":\"closed\",\"state_reason\":\"{reason}\",\"body\":\"00000000selftesu\",\"labels\":[]}}"; string Said(string n) => string.Join(",", BugReport.FixedNews(n).Select(i => i.Number + " " + BugReport.FixedWords(i).Head));
                try
                {
                    U.Write(sent, "{}"); Lab.Set("FixedTold", ""); U.Write(issues, "[" + string.Join(",", I(990003, "completed"), I(990004, "completed"), I(990005, "not_planned")) + "]");
                    Is(Said(notes), $"990003 {Report.Version} should fix a problem you reported,990004 A problem you reported is fixed in {next}", "first"); Is(Said(notes), "", "said twice");
                    File.SetLastWriteTimeUtc(issues, DateTime.UtcNow.AddSeconds(5));   // (read anew, as after a restart)
                    Is(Said(notes.Replace("## " + next, "## " + Report.Version)), $"990004 {Report.Version} should fix a problem you reported", "after the update"); Is(Said(notes), "", "said a third time");
                }
                finally { File.Delete(sent); if (was == null) File.Delete(issues); else U.Write(issues, was); Lab.Set("FixedTold", told); }
            });
        }
        static string Source()
        {
            foreach (var from in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
                for (var d = new DirectoryInfo(from); d != null; d = d.Parent) if (File.Exists(Path.Combine(d.FullName, "src", "Ltl.Core", "FailCode.cs"))) return Path.Combine(d.FullName, "src", "Ltl.Core");
            return null;
        }
    }
}
