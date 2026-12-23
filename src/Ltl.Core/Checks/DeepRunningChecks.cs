// Checks of the test runner from the deep dive of 23 Dec 2026.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class DeepRunningChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            step("running: a run of over an hour is told with all its minutes", () =>
            {
                foreach (var (t, want) in new[] { (new TimeSpan(0, 2, 22), "02:22"), (new TimeSpan(1, 15, 12), "75:12"), (new TimeSpan(2, 0, 5), "120:05") })
                    if (Runner.Minutes(t) != want) throw new Exception($"{t} is told as {Runner.Minutes(t)}");
            });
            //--next
        }
    }
}
