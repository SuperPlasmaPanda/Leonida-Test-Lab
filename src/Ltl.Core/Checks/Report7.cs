// Regression checks for GitHub issue #7 (time alignment): missing PresentMon start times, seconds with no frame,
// card-time reports cut short, and the card-time fallback to the whole log. Run by --regression (tests\regression.ps1).
using System;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class Report7Checks
    {
        static PmTable Csv(string header, params string[] rows)
        {
            var f = Lab.R("report7-" + Guid.NewGuid().ToString("N") + ".csv");
            File.WriteAllText(f, header + "\r\n" + string.Join("\r\n", rows) + "\r\n");
            try { return PmTable.Load(f); } finally { File.Delete(f); }
        }
        static void Same(double[] got, double[] want, string what)
        {
            if (got.Length != want.Length || got.Zip(want, (g, w) => double.IsNaN(g) || Math.Abs(g - w) > 1e-9).Any(x => x))
                throw new Exception($"{what}: got [{string.Join(", ", got.Select(x => x.ToString("0.######", U.Inv)))}], want [{string.Join(", ", want.Select(x => x.ToString("0.######", U.Inv)))}]");
        }
        internal static void Run(Action<string, Action> step)
        {
            step("report #7: missing PresentMon times filled in order", () =>
            {
                const string h = "CPUStartTimeInMs,MsBetweenPresents";
                Same(Csv(h, "0,20", "20,20", "NA,20", "NA,20", "80,20", "100,20").Times(), new[] { 0, 0.02, 0.04, 0.06, 0.08, 0.1 }, "a gap of two");
                Same(Csv(h, "0,20", "20,20", "NA,20", "NA,20", "80,20", "1000,20").Times(), new[] { 0, 0.02, 0.04, 0.06, 0.08, 1.0 }, "a late last frame moves nothing before it");
                Same(Csv(h, "0,20", "NaN,20", "40,20").Times(), new[] { 0, 0.02, 0.04 }, "NaN is missing, not a time");
                Same(Csv(h, "NA,20", "100,20", "120,20", "NA,20").Times(), new[] { 0, 0.02, 0.04, 0.06 }, "rows before the first and after the last good time");
                // every way of losing the eight middle times of ten frames 20 ms apart: never a step backwards
                for (int mask = 0; mask < 256; mask++)
                {
                    var rows = Enumerable.Range(0, 10).Select(i => (i > 0 && i < 9 && (mask >> (i - 1) & 1) == 1 ? "NA" : (20 * i).ToString(U.Inv)) + ",20").ToArray();
                    var t = Csv(h, rows).Times();
                    for (int i = 1; i < t.Length; i++) if (!(t[i] > t[i - 1])) throw new Exception($"mask {mask}: frame {i} at {t[i]} is not after {t[i - 1]}");
                }
            });
            step("report #7: seconds with no frame keep their place", () =>
            {
                var c = PerSecond.Count(new[] { 0, 0.1, 2.2, 2.25, 2.3 });
                if (!c.SequenceEqual(new[] { 2, 0, 3 })) throw new Exception("per second: " + string.Join(",", c));
            });
            step("report #7: card times count only whole reports", () =>
            {
                const string pre = "2026-01-01T00:00:01Z  INFO larp_gpu::cardzones: the card's time by what ran (LARP_CARD_TIMES), per frame over 60 frames: ";
                var whole = pre + "graphics queue 20.00 ms in 50 kinds, compute queue 4.00 ms in 9 kinds, 0.0 marks not taken (list full); the heaviest as ms a frame (stretches a frame, the longest stretch in ms): rt shadows 6.000 (1.0, 7.500)";
                var cut = pre + "graphics queue 50.00 ms in 50 kinds, compute queue 8.00 ms in 9 kinds, 0.0 marks not taken (list full); the heavi";
                var r = CardTimes.Read(new[] { whole, cut }, null, null);
                if (r.Lines != 1 || Math.Abs(r.Graphics - 20) > 1e-9 || Math.Abs(r.Compute - 4) > 1e-9) throw new Exception($"card times: {r.Lines} reports, graphics {r.Graphics}, compute {r.Compute}");
                var noQueues = pre + "the heaviest as ms a frame (stretches a frame, the longest stretch in ms): rt shadows 2.000 (1.0, 2.500)";
                r = CardTimes.Read(new[] { whole, noQueues }, null, null);
                if (r.Lines != 2 || Math.Abs(r.Graphics - 20) > 1e-9 || !r.QueuesKnown) throw new Exception($"a report without queue times counted as 0: graphics {r.Graphics}");
                r = CardTimes.Read(new[] { noQueues }, null, null);
                if (r.Lines != 1 || r.QueuesKnown) throw new Exception("queue times said known with none given");
            });
        }
    }
}
