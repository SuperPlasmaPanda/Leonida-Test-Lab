// ltl: the Test Lab's commands on Linux, the same ones the Windows program has under "agent".
//   ltl                       the commands and what each takes
//   ltl <command> [json]      one command, its arguments as one JSON object: ltl get_results '{"label":"my-run"}'
//   ltl mcp                   all of them for an AI agent, over standard input and output
//   ltl selftest              the checks that need neither a window nor Windows, in a folder of their own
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
            if (!OperatingSystem.IsLinux()) { Console.Error.WriteLine("ltl is the Linux program. On Windows, use \"Leonida Test Lab.exe\" agent."); return 1; }
            Os.Use(new LinuxPlatform()); NotOnThisSystem.Told = Diagnostics.Missing;
            string folder = null;
            if (args.Length > 0 && args[0] == "--lab")
            {
                if (args.Length < 2 || !Directory.Exists(args[1])) { Console.Error.WriteLine("--lab needs a folder that exists" + (args.Length < 2 ? "." : ": " + args[1])); return 1; }
                folder = Path.GetFullPath(args[1]); args = args.Skip(2).ToArray();
            }
            if (args.Length > 0 && args[0] == "selftest") return SelfTest(folder);
            try { Lab.Init(folder); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Console.Error.WriteLine("The Test Lab cannot use its folder: " + e.Message); return 1; }
            return Agent.Main(args);
        }

        // In a new, empty Lab folder unless one was given, so that no real result is near the checks.
        static int SelfTest(string folder)
        {
            var own = folder == null ? Directory.CreateTempSubdirectory("ltl-selftest-").FullName : null;
            try
            {
                Lab.Init(folder ?? own); int bad = 0, good = 0;
                Console.WriteLine($"Leonida Test Lab {Report.Version} self-check on {Os.Name}, {DateTime.Now:s}");
                var notes = new List<string>();
                CoreChecks.Run((name, check) =>
                {
                    var time = Stopwatch.StartNew();
                    try { check(); good++; Console.WriteLine($"ok    {name} ({time.ElapsedMilliseconds} ms)"); }
                    catch (Exception e) { bad++; Console.WriteLine($"FAIL  {name}: {e}"); }
                    foreach (var n in notes) Console.WriteLine(n);
                    notes.Clear();
                }, notes);
                Console.WriteLine(bad == 0 ? $"ALL OK ({good} checks)" : $"{bad} FAILED, {good} ok");
                return bad == 0 ? 0 : 1;
            }
            finally { if (own != null) Directory.Delete(own, true); }
        }
    }
}
