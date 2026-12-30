// Regression checks for GitHub issue #69: Beer 0.15.6 asked for a file it needs, got none, said "the run is cancelled" and ended with
// exit code 2. The Lab sent that as a crash. A build that calls off its own start is no crash, and its own words are shown.
using System;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class Report69Checks
    {
        internal static void Run(Action<string, Action> step) => step("report #69: a build that calls off its own start did not crash", () =>
        {
            const string own = "texpack: no texture table file was chosen; the run is cancelled";
            string[] log = { "2026-12-29T16:14:43.505124Z  INFO beer::thread_policy: BEER_SYSDEP_QUEUE_WAKE: pool 0 published-work policy mode=Off", own, "Start screens: another version of the game, they are shown" };
            string[] Record(int code, params string[] last)
            {
                var o = new[] { "crash record of Beer-v0.15.6", "game started: 2026-12-29T17:14:43", Crash.ExitLine(code), "windows memory at the end: 25% of the commit limit", Crash.LastLines }.Concat(last.Select(l => "  " + l)).ToList();
                o.Insert(1, "likely cause: " + (Crash.Cause(string.Join("\n", o)) ?? Crash.NoSign)); return o.ToArray();
            }
            void Must(bool ok, string what) { if (!ok) throw new Exception(what); }

            var record = Record(2, log);
            Must(record[1].Contains(Crash.CalledOff) && record[1].Contains(own), "its own words are not the cause: " + record[1]);
            Must(!BugReport.Worth(record), "it would be sent as a crash");
            // the same words don't hide a real crash, nor do other cancelled things make one a called off start
            Must(BugReport.Worth(Record(unchecked((int)0xC0000005), log)), "an access violation was held back");
            Must(BugReport.Worth(Record(unchecked((int)0x887a0005), log)), "a lost graphics card was held back");
            Must(BugReport.Worth(Record(3, "shader job 14 was cancelled", "file read cancelled")), "an end with a code of its own was held back");
            Must(BugReport.Worth(Record(2)), "an end with no words was held back");

            // Play: the ending says why, and the session doesn't count as a crash
            var file = Lab.R("selftest-69.log");
            try
            {
                File.WriteAllLines(file, log);
                var why = PlayRecord.Why(2, file, 20); Must(why.Contains(own), "Play's ending: " + why);
                Must(PlayRecord.NoCrash(2, "Ended after 0:39 with exit code 2 (" + why + ")."), "Play counts it as a crash");
                Must(!PlayRecord.NoCrash(2, "Ended after 0:39 with exit code 2 (" + PlayRecord.Why(2) + ").") && PlayRecord.Why(0, file, 20) == "closed normally", "other endings changed");
            }
            finally { File.Delete(file); }
        });
    }
}
