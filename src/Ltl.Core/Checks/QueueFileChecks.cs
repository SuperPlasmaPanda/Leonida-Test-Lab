// Checks: flight files, packs, launchers, presets, the preflight, a run's result file and journal, sharing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class QueueFileChecks
    {
        internal static void Run(Action<string, Action> step)
        {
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
            step("a preview uses the build packs it was built with, not GitHub's older ones", () =>
            {
                bool was = Report.Preview; Report.Preview = true;
                try
                {
                    if (!Packs.Newest("nativ64").Contains("locked_tests=1")) throw new Exception("nativ64's pack is not this version's.");
                    if (!Packs.Newest("index").Contains("name=nativ64")) throw new Exception("the list of packs is not this version's.");
                }
                finally { Report.Preview = was; }
            });
            step("a value the runner would pass over is refused, not taken as if it were not there", () =>
            {
                List<string> told(string line) => QueueCheck.Problems(new[] { "test", "REPO=" + Lab.Root, line });
                foreach (var line in new[] { "CAP=yes", "WHEN=later", "LOCKED=yes", "TIMER=off", "HOOK=on", "GUARD=no", "PRESS=off", "OWNWAY=no", "TOOLS=off", "HOME=User", "LAUNCHER=yes" }) if (!told(line).Any(x => x.StartsWith(line + ": use "))) throw new Exception(line + " was taken");
                foreach (var line in new[] { "CAP=keep", "WHEN=now", "LOCKED=0", "LOCKED=1", "TIMER=0", "TIMER=1", "HOOK=0", "HOOK=1", "HOOK=2", "GUARD=0", "GUARD=1", "PRESS=0", "PRESS=1", "OWNWAY=0", "OWNWAY=1", "HOME=lab", "LAUNCHER=capture", "TRACY=0" }) if (told(line).Count > 0) throw new Exception(string.Join("; ", told(line)));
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
                var before = Runner.MenuInputScript(4).Split('\n').Skip(1).Select(l => l.Trim()).Where(l => l != "").ToList();
                if (!before.SequenceEqual(Enumerable.Range(1, 300).Select(i => $"{4 * i}s press a"))) throw new Exception("The list a saved preset holds is not known any more.");
                if (!Enumerable.Range(4, 37).All(s => script.Contains($"\n{s}s press a")) || script.Contains("\n41s ") || !script.Contains("\n1200s press a")) throw new Exception("Not a press a second while the game starts.");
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
            step("what is copied or put in a file to share: no names, passwords, e-mails or addresses, and its numbers stay", () =>
            {
                var asked = new[] { "LARP_GAMERTAG=MaxPower99 (from its launcher)", "LARP_RT=on" }; string me = Environment.UserName, pc = Environment.MachineName;
                foreach (var (from, to) in new[] {
                    ("signed: MaxPower99, 99 fps", "signed: <name>, 99 fps"), ("{\"log\":\"a\\nMaxPower99 b\"}", "{\"log\":\"a\\n<name> b\"}"), ("mail jane@example.com token=abc123 fps 42.5", "mail <email> token=<secret> fps 42.5"), (@"C:\Users\Jane Doe\Lab\a.log", @"C:\Users\<user>\Lab\a.log"),
                    ("/home/jane/Lab x", "/home/<user>/Lab x"), ("from 192.168.1.20, driver 32.0.16.1714, build 0.7.1.3", "from <ip>, driver 32.0.16.1714, build 0.7.1.3"), ("frametime_max_ms 12, E:\\Games\\x", "frametime_max_ms 12, E:\\Games\\x"), ("https://jane:pw@site.example/x", "https://<user>@site.example/x") })
                    if (BugReport.ForSharing(from, asked) is var got && got != to) throw new Exception($"'{from}' became '{got}'");
                if (pc.Length >= 3 && !new[] { "desktop", "windows", "linux", "pc", "lab" }.Contains(pc.ToLowerInvariant()) && BugReport.ForSharing("on " + pc + ".", null).Contains(pc)) throw new Exception("the PC's name stayed"); if (BugReport.ForSharing(null) != null) throw new Exception("nothing");
                if (Stats.Knobs(new[] { "VICTORY_PLAYER_NAME=maxp", "VICTORY_RT_USER=maxp", "VICTORY_RT=1" }).Count != 1) throw new Exception("a private setting in the statistics");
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
        }
    }
}
