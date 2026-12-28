using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    // What the card timer wrote in its own log (<run>-timer.log: timer\cardtimer.cpp, timer\linux\ltl-cardtimer.cpp),
    // said in plain words when a run read in detail has no times from it.
    public static class CardTimerLog
    {
        // Why there are no times; null when the run did not ask for them, or when the log shows that they came.
        public static string WhyNoTimes(IEnumerable<string> log)
        {
            var l = (log ?? new string[0]).ToList(); bool Has(string x) => l.Any(s => s.Contains(x));
            if (!Has("the Lab reads at level " + HookReader.Detail)) return null;
            if (Has("no timestamp heap") || Has("no read-back buffer") || Has("no room for time stamps")) return "the graphics card's driver gave it no room for its time stamps";
            if (Has("work timed: no")) return "this graphics card or its driver can't time single pieces of work";
            if (Has("made as the game asked, without the timer")) return "the driver refused what the timer needs, so the game was started without it";
            if (!Has("device hooked") && !Has("device on ")) return "it never saw the game open the graphics card. The build does that in a way of its own (often through NVIDIA's Streamline)";
            // The last count it wrote: "frames 900, list resets 5000, timed 1200, run 1200, read back 1200".
            var m = l.Select(s => Regex.Match(s, @"timed (\d+),.*read back (\d+)")).LastOrDefault(x => x.Success);
            if (m == null || m.Groups[2].Value != "0") return null;
            return m.Groups[1].Value == "0" ? "it saw the graphics card, but none of the work the game gave it" : "it timed the game's work, but the times never came back from the graphics card";
        }

        // It was wanted, and could not be had: a card crash in this run would leave no trail.
        public static bool NoCrashTrail(IEnumerable<string> log) => (log ?? new string[0]).Any(s => s.Contains("card crash breadcrumbs: not available") || s.Contains("crash trail: not available"));
    }
}
