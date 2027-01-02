// ltl: the Test Lab's commands on Linux, the same ones the Windows program has under "agent".
//   ltl                       the commands and what each takes
//   ltl <command> [json]      one command, its arguments as one JSON object: ltl get_results '{"label":"my-run"}'
//   ltl mcp                   all of them for an AI agent, over standard input and output
//   ltl run                   runs the queued tests, as the window does while it is open, and stops when none is left
//                             (ltl run stay: waits for more). Ctrl+C stops: the test going on is done again next time
//   ltl builds                the builds the Lab shows, a line of JSON each: name, program, cache folder (tools/build-mix looks at them)
//   ltl selftest              the checks that need neither a window nor Windows, in a folder of their own, by several processes at once
//                             (ltl selftest <words>: only those with these words in their name. ltl selftest --one: all in one
//                             process, one after another, to look for a fault. ltl selftest --part 2/4: what the second of four does)
//   --lab <folder>, in front  the Lab folder to use (Settings.txt, Results, Builds); without it, the one ltl is in
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class Cli
    {
        static int Main(string[] args)
        {
            U.OneLanguage();
            if (!OperatingSystem.IsLinux()) { Console.Error.WriteLine("ltl is the Linux program. On Windows, use \"Leonida Test Lab.exe\" agent."); return 1; }
            Os.Use(new LinuxPlatform()); NotOnThisSystem.Told = Diagnostics.Missing;
            NativeParts.Load(typeof(Cli).Assembly);
            string folder = null;
            if (args.Length > 0 && args[0] == "--lab")
            {
                if (args.Length < 2 || !Directory.Exists(args[1])) { Console.Error.WriteLine("--lab needs a folder that exists" + (args.Length < 2 ? "." : ": " + args[1])); return 1; }
                folder = Path.GetFullPath(args[1]); args = args.Skip(2).ToArray();
            }
            if (args.Length > 0 && args[0] == "selftest") return SelfTest(folder, args.Skip(1).ToArray());
            if (args.Length > 1 && args[0] == "rules") return RulesFile(args[1], args.Length > 2 ? args[2] : null);
            if (args.Length == 4 && args[0] == "windowcheck" && Os.Name == "Linux") return LinuxChecks.Windows(args[1], args[2], args[3]);
            try { Lab.Init(folder); OwnTemp.Use(); ShippedFiles.Unpack(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Console.Error.WriteLine("The Test Lab cannot use its folder: " + e.Message); return 1; }
            if (args.Length > 0 && args[0] == "run") { MixedUp.AtStart(); return RunQueue(args.Contains("stay")); }
            if (args.Length > 0 && args[0] == "builds") { foreach (var b in Data.KnownBuilds()) Console.WriteLine(Json.Write(new Dictionary<string, object> { ["name"] = b.Name, ["id"] = BuildIds.IdOf(b.Dir), ["shown"] = U.PrettyFull(b.Name), ["tested_as"] = b.Tested, ["exe"] = b.Exe, ["dir"] = b.Dir, ["cache"] = Engine.CacheName(b.Dir), ["hidden"] = HiddenBuild.Has(HiddenBuild.All(), b.Name) }).Replace("\r", "").Replace("\n", "")); return 0; }
            return Agent.Main(args);
        }

        // ltl rules <file> [<the one online now>]: whether every Lab would take this file with rules for builds, before it goes online (rules/README.md).
        static int RulesFile(string file, string online)
        {
            try
            {
                var text = File.ReadAllText(file); var book = RuleBook.Read(text, "999.0"); RuleBook.Read(text, Report.Version);
                if (online != null && RuleBook.Read(File.ReadAllText(online), "999.0").Number >= book.Number) throw new FormatException("its number must be higher than the one online now");
                Console.WriteLine($"Good: number {book.Number}, {book.Rules.Count} block{(book.Rules.Count == 1 ? "" : "s")}" + (book.Rules.Count == 0 ? "" : " for " + string.Join(", ", book.Rules.Select(r => r.Build).Distinct()))); return 0;
            }
            catch (Exception e) when (e is FormatException || e is IOException || e is UnauthorizedAccessException) { Console.Error.WriteLine("Refused: " + e.Message); return 1; }
        }

        // The runner without a window. The heartbeat tells the agent commands that tests run, as the window's does; the events
        // are shown as they come. One runner per Lab folder: a second one would take the same tests.
        static int RunQueue(bool stay)
        {
            Directory.CreateDirectory(Lab.Results);
            {
                if (!Lab.GameOk(Lab.GameDir) && !Lab.Ps5Ok(Lab.Ps5Dir)) { Console.Error.WriteLine("The game folder is not set: ltl set_game_folder '{\"folder\":\"<the folder with game_scarlett_master.exe>\"}'"); return 1; }
                var events = Lab.R("runner-events.txt"); long seen = File.Exists(events) ? new FileInfo(events).Length : 0; bool asked = false; int idle = 0;
                Console.CancelKeyPress += (s, e) => { e.Cancel = true; asked = true; };
                using (AppDomainExit(() => asked = true))
                {
                    if (!Runner.Start()) { Console.Error.WriteLine("Tests are already being run in this Lab folder."); return 1; }
                    while (!asked && Runner.Running)
                    {
                        U.Write(Lab.R("window-heartbeat.txt"), DateTime.Now.ToString("s") + " run"); Agent.AnswerWithoutWindow();
                        System.Threading.Thread.Sleep(500); seen = Show(events, seen);
                        idle = Runner.Current == null && Lab.QueueFiles(Lab.Queue).Length == 0 && !File.Exists(Lab.R("current-run.txt")) ? idle + 1 : 0;
                        if (!stay && idle >= 6) break;   // (3 s with nothing left: a redo is queued before its run ends)
                    }
                    Runner.Stop(); for (int i = 0; i < 100 && Runner.Running; i++) System.Threading.Thread.Sleep(100);
                    Show(events, seen); File.Delete(Lab.R("window-heartbeat.txt"));
                    // (a shader warm-up that was cut off waits there with the tests behind it: said, or the run looks finished)
                    int paused = Lab.QueueFiles(Lab.Paused).Length;
                    if (paused > 0) Console.WriteLine($"{paused} test{(paused == 1 ? " is" : "s are")} paused and did not run. To go on: ltl pause_queue '{{\"resume\":true}}', then ltl run");
                }
            }
            return 0;
        }
        // (a kill or a logout asks the same as Ctrl+C: the game is closed before this program ends)
        static IDisposable AppDomainExit(Action stop) => System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, c => { c.Cancel = true; stop(); });
        static long Show(string file, long from)
        {
            if (!File.Exists(file)) return 0;
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (f.Length < from) from = 0; f.Position = from;
                using (var r = new StreamReader(f)) { Console.Write(r.ReadToEnd()); return f.Position; }
            }
        }

        // In a new, empty Lab folder unless one was given, so that no real result is near the checks.
        static int SelfTest(string folder, string[] args)
        {
            var own = folder == null ? Directory.CreateTempSubdirectory("ltl-selftest-").FullName : null; CheckPart part = null;
            try
            {
                Lab.Init(folder ?? own); int bad = 0, good = 0; var way = args.FirstOrDefault();
                // (a folder that was given holds one Lab: several at once would be in each other's way)
                if (way == null && folder == null) return SelfTestInParts(own);
                if (way == "--part" && (part = args.Length == 2 ? CheckPart.Asked(args[1], Lab.Root) : null) == null) { Console.Error.WriteLine("--part needs which of how many, as in: ltl selftest --part 2/4"); return 1; }
                var asked = new ChecksAsked(part != null ? new string[0] : way == "--one" ? args.Skip(1) : args);
                if (part == null) Console.WriteLine($"Leonida Test Lab {Report.Version} self-check on {Os.Name}, {DateTime.Now:s}");
                var notes = new List<string>();
                Action<string, Action> step = (name, check) =>
                {
                    if (part != null && part.Number > 1) notes.Clear();   // (told between two checks, by every part: the first says it)
                    if (part != null ? !part.Mine(name) : !asked.Wants(name)) return;
                    var time = Stopwatch.StartNew(); bool fine = false;
                    try { check(); fine = true; good++; Console.WriteLine($"ok    {name} ({time.ElapsedMilliseconds} ms)"); }
                    catch (Exception e) { bad++; Console.WriteLine($"FAIL  {name}: {e}"); }
                    asked.Took(name, time.ElapsedMilliseconds); part?.Done(fine, time.ElapsedMilliseconds);
                    foreach (var n in notes) Console.WriteLine(n);
                    notes.Clear();
                };
                CoreChecks.Run(step, notes); if (Os.Name == "Linux") LinuxChecks.Run(step, notes);
                if (part != null) { part.End(); Console.WriteLine($"part {part.Number} of {part.Of}: {good} ok" + (bad > 0 ? $", {bad} FAILED" : "")); return bad == 0 ? 0 : 1; }
                foreach (var line in asked.Slowest()) Console.WriteLine(line);
                Console.WriteLine(asked.End(good, bad) ?? (bad == 0 ? $"ALL OK ({good} checks)" : $"{bad} FAILED, {good} ok"));
                return bad == 0 && (good > 0 || !asked.Some) ? 0 : 1;
            }
            finally { part?.Dispose(); if (own != null) Directory.Delete(own, true); }
        }

        // Everything, by several processes at once (CheckParts.cs): much of the time is waiting, so by three also on a PC of two cores.
        static int SelfTestInParts(string folder)
        {
            int count = Math.Clamp(Environment.ProcessorCount, 3, 4); bool stop = false; var time = Stopwatch.StartNew();
            Console.WriteLine($"Leonida Test Lab {Report.Version} self-check on {Os.Name}, {DateTime.Now:s}, in {count} parts");
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; stop = true; };
            using (AppDomainExit(() => stop = true))
            {
                var r = CheckParts.Run(count, (n, at) =>
                {
                    var psi = new ProcessStartInfo(Environment.ProcessPath); foreach (var a in new[] { "--lab", at, "selftest", "--part", $"{n}/{count}" }) psi.ArgumentList.Add(a); return psi;
                }, folder, 120000, Console.Out, () => stop);
                Console.WriteLine($"all {count} parts are over after {U.F(time.Elapsed.TotalSeconds, "0.0")} s");
                foreach (var line in r.Lines()) Console.WriteLine(line);
                return r.AllOk ? 0 : 1;
            }
        }
    }
}
