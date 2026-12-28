// Regression checks for GitHub issue #20 (the deep view): a card reading that could not be read keeps its second, so a
// clock drop is tied to the right spike; real fps is given only when every frame shown has a known type; log events near
// a spike are counted by time. Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    static class Report20Checks
    {
        static string L(double?[] v) => "[" + string.Join(",", v.Select(x => x == null ? "null" : x.Value.ToString("0.##", U.Inv))) + "]";
        internal static void Run(Action<string, Action> step)
        {
            step("report #20: a reading that could not be read keeps its second", () =>
            {
                var clocks = new double?[] { 2000, null, 2000, 1000, 2000, 2000, 2000 };
                var rows = clocks.Select(c => new Dictionary<string, string>()).ToList();
                var bySec = CardSeconds.PerSecond(clocks, CardSeconds.RowTimes(rows), v => v.Min());
                if (L(bySec) != "[2000,null,2000,1000,2000,2000,2000]") throw new Exception("by row: " + L(bySec));
                // the spike at 2.28 s: second 2, no warning; the one at 3.36 s: second 3, 1000 MHz
                if (bySec[2] != 2000 || bySec[3] != 1000) throw new Exception("clock moved to the wrong second");
                // ten readings a second (DEEP=1), by their timestamps
                var deep = Enumerable.Range(0, 30).Select(i => new Dictionary<string, string> { ["timestamp"] = new DateTime(2026, 12, 20, 4, 0, 0).AddMilliseconds(100 * i).ToString("yyyy/MM/dd HH:mm:ss.fff", U.Inv) }).ToList();
                var dv = Enumerable.Range(0, 30).Select(i => i == 25 ? (double?)900 : i == 3 ? null : 2000).ToList();
                var ds = CardSeconds.PerSecond(dv, CardSeconds.RowTimes(deep), v => v.Min());
                if (L(ds) != "[2000,2000,900]") throw new Exception("ten a second: " + L(ds));
            });
            step("report #20: real fps only when every frame's type is known", () =>
            {
                Func<Func<int, string>, FrameGen.Types> cls = f => FrameGen.Classify(Enumerable.Range(0, 300).Select(f));
                var three = cls(i => new[] { "Application", "Intel XeSS-FG", "Unknown" }[i % 3]);
                if (FrameGen.RealFps(three, 300, 6) != null || Math.Round(FrameGen.UnknownPct(three, 300)) != 33) throw new Exception($"unknown frames counted as real: {FrameGen.RealFps(three, 300, 6)}");
                var two = cls(i => i % 2 == 0 ? "Unknown" : "Intel XeSS-FG");
                if (FrameGen.RealFps(two, 300, 6) != null) throw new Exception("no game frame at all, yet a real fps");
                var na = cls(i => new[] { "Application", "Intel XeSS-FG", "NA" }[i % 3]);
                if (FrameGen.RealFps(na, 300, 6) != null) throw new Exception("frames without a type counted as real");
                var full = cls(i => i % 2 == 0 ? "Application" : "Intel XeSS-FG");
                if (FrameGen.RealFps(full, 300, 6) != 25) throw new Exception("fully typed 50/50: " + FrameGen.RealFps(full, 300, 6));
            });
            step("the drivers' share of the CPU is not 0 where nothing told it", () =>
            {
                Dictionary<string, string> At(string dpc, string irq) => new Dictionary<string, string> { ["cpu_dpc_pct"] = dpc, ["cpu_interrupt_pct"] = irq };
                double? Of(params Dictionary<string, string>[] rows) => DeepView.DriverPct(rows.ToList());
                if (Of() != null || Of(At("", ""), new Dictionary<string, string>()) != null) throw new Exception("0% where no second told");
                if (Of(At("1", "2"), At("", ""), At("3", "")) != 3 || Of(At("0", "0")) != 0) throw new Exception("the average of the seconds that told");
            });
            step("report #20: log events near a spike, by time", () =>
            {
                var rnd = new Random(20);
                for (int n = 0; n < 200; n++)
                {
                    var ev = Enumerable.Range(0, rnd.Next(0, 60)).Select(i => Math.Round(rnd.NextDouble() * 20, 1)).ToList();
                    if (n % 7 == 0) ev.AddRange(new[] { 5.0, 5.0, 3.5, 6.5 });
                    var sorted = ev.OrderBy(x => x).ToArray();
                    foreach (var t in new[] { 0.0, 5.0, 9.95, 19.9, rnd.NextDouble() * 20 })
                        if (CardSeconds.Within(sorted, t, 1.5) != ev.Count(e => Math.Abs(e - t) <= 1.5)) throw new Exception($"events near {t}");
                }
            });
        }
    }
}
