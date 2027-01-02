// Regression check for GitHub issue #38: a run asked for Nerr's LARP_THIN_BOOST_CAP_STREAMING=1, a memory setting with CAP in its name, ran at
// 30 fps, and the Lab reported "Frame cap" as not in effect. (What the log says of it, issues #39, #43 and #64: tests/reports.)
using System;
using System.Linq;

namespace Ltl
{
    static class Report38Checks
    {
        internal static void Run(Action<string, Action> step) => step("report #38: frames held at 30 fps are no failed cap where only a memory setting with CAP in its name was asked", () =>
        {
            var held = Measured.Of(Enumerable.Repeat(1000 / 30.0, 900).ToArray(), 144, null, null); if (held?.Held is not double h || Math.Abs(h - 30) > 0.5) throw new Exception("the made-up run is not held at 30 fps: " + held?.Held);
            SettingsCheck.Item Cap(string asked) => SettingsCheck.Run(new[] { asked }, new[] { "a log that says nothing" }, held).Items.First(i => i.Name == "Frame cap");
            if (Cap("LARP_THIN_BOOST_CAP_STREAMING=1") is var no && (no.Ok == false || no.Asked.Count > 0)) throw new Exception("the memory setting is judged as a cap: " + no.Said);
            if (Cap("LARP_FRAME_RATE=60").Ok != false) throw new Exception("a real cap of 60 is not missed any more");
        });
    }
}
