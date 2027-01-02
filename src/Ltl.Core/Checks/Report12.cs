// Regression checks for GitHub issues #12-#15 (Lab 2.0.9 crash reports): a DirectX error as the exit code is read as
// that error, an unknown video memory reading is not "-1 MB", and a game that ended with a normal exit code (closed by
// a person, or quit by itself) is not sent as a crash. Run by --regression (tests\regression.ps1).
using System;

namespace Ltl
{
    static class Report12Checks
    {
        internal static void Run(Action<string, Action> step)
        {
            step("report #12: a DirectX exit code is read as that error", () =>
            {
                Func<int, string> rec = c => "game started: 2026-12-20T05:14:03\n" + Crash.ExitLine(c) + "\ncard at the end: 0% busy, the game's video memory not known\nwindows memory at the end: 18% of the commit limit\nlast lines of the game's own output:";
                var c1 = Crash.Cause(rec(unchecked((int)0x887a0005))) ?? "";
                if (!c1.Contains("device removed")) throw new Exception("0x887a0005 read as: " + c1);
                var c2 = Crash.Cause(rec(unchecked((int)0x887a0006))) ?? "";
                if (!c2.Contains("driver stopped answering")) throw new Exception("0x887a0006 read as: " + c2);
                var c3 = Crash.Cause(rec(unchecked((int)0x80004005))) ?? "";
                if (!c3.Contains("Windows or DirectX error")) throw new Exception("0x80004005 read as: " + c3);
            });
            step("report #13: video memory nobody could read is said to be not known, never -1 MB", () =>
            {
                var record = Lab.R("selftest-13-crash.txt");
                string Said(double vram) { Crash.Collect(record, "selftest-13", Environment.ProcessPath, null, DateTime.Now.AddMinutes(-1), new string[0], new GameSample { Gpu = 5, Vram = vram }, 0, 3); return System.Linq.Enumerable.First(System.IO.File.ReadAllLines(record), l => l.StartsWith("card at the end: ")); }
                try
                {
                    var none = Said(-1); if (none != "card at the end: 5% busy, the game's video memory not known") throw new Exception("not read: " + none);
                    var some = Said(1537); if (!some.StartsWith("card at the end: 5% busy, the game held 1537 MB of video memory")) throw new Exception("read: " + some);
                }
                finally { System.IO.File.Delete(record); }
            });
            step("report #12: a normal exit is not sent as a crash", () =>
            {
                foreach (var c in new[] { 0, 1, -1 })
                    if (BugReport.Worth(new[] { "crash record of x", "likely cause: the game ended itself", Crash.ExitLine(c) })) throw new Exception($"exit code {c} would be sent as a crash");
                if (!BugReport.Worth(new[] { "crash record of x", Crash.ExitLine(unchecked((int)0x887a0005)) })) throw new Exception("a device-removed exit was held back");
                if (!BugReport.Worth(new[] { "crash record of x", "likely cause: not known" })) throw new Exception("a record without an exit code was held back");
            });
        }
    }
}
