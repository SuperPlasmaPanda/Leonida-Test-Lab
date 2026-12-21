// Regression checks for GitHub issue #4: a crash record with no sign gave a report with a blank cause. The exit code is
// now part of the record, and a record with no sign at all says so plainly. Run by --regression (tests\regression.ps1).
using System;
using System.Linq;

namespace Ltl
{
    static class Report4Checks
    {
        internal static void Run(Action<string, Action> step)
        {
            step("report #4: crash cause from the exit code", () =>
            {
                Func<int, string> rec = c => "game started: 2026-12-19T11:26:31\n" + Crash.ExitLine(c) + "\ncard at the end: 5% busy, the game held 2366 MB of video memory (14% of the card's 16376 MB)\nlast lines of the game's own output:";
                Action<int, string> must = (c, part) => { var got = Crash.Cause(rec(c)) ?? "(none)"; if (!got.Contains(part)) throw new Exception($"exit code {c}: expected '{part}', got '{got}'"); };
                must(0, "ended itself");
                must(unchecked((int)0xC0000005), "access violation");
                must(unchecked((int)0xC0000409), "memory damaged");
                must(3, "own exit code 3");
                // the report as it came in: no exit code, no sign at all
                if (Crash.Cause("card at the end: 5% busy, the game held 2366 MB of video memory (14% of the card's 16376 MB)\nwindows memory at the end: 50% of the commit limit\nlast lines of the game's own output:") != null) throw new Exception("a cause without a sign");
            });
            step("report #4: a crash report is never blank", () =>
            {
                foreach (var lines in new[] { new[] { "crash record of x", "likely cause: ", "game started: 2026-12-19T11:26:31" }, new[] { "crash record of x" } })
                    if (BugReport.CrashCause(lines) != Crash.NoSign) throw new Exception("a record with no cause gave: '" + BugReport.CrashCause(lines) + "'");
                if (BugReport.CrashCause(new[] { "likely cause: the game ended itself" }) != "the game ended itself") throw new Exception("a known cause was lost");
            });
        }
    }
}
