// Regression checks for GitHub issue #19: frames per second do not depend on when the capture started (the first
// frame's time is taken off before ms become seconds), a second with no frame is the worst second rather than left out,
// and a PresentMon file without times has no timeline instead of every frame in second 0. Run by --regression.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class Report19Checks
    {
        static PmTable Csv(string header, params string[] rows)
        {
            var f = Lab.R("report19-" + Guid.NewGuid().ToString("N") + ".csv");
            File.WriteAllText(f, header + "\r\n" + string.Join("\r\n", rows) + "\r\n");
            try { return PmTable.Load(f); } finally { File.Delete(f); }
        }
        // The same rows as many captures of so many rows each, read from one file: a file for every start took seconds.
        internal static IEnumerable<PmTable> Captures(PmTable all, int rows)
        {
            var none = all.Part(_ => false);
            for (int at = 0; at < all.Rows.Count; at += rows) { var one = none.Part(_ => true); one.Rows = all.Rows.GetRange(at, rows); yield return one; }
        }
        static string L(int[] v) => "[" + string.Join(",", v) + "]";

        internal static void Run(Action<string, Action> step)
        {
            const string h = "CPUStartTimeInMs,MsBetweenPresents";
            step("report #19: frames per second do not depend on the capture's start", () =>
            {
                int off = 0;
                foreach (var capture in Captures(Csv(h, Enumerable.Range(0, 1000).SelectMany(at => Enumerable.Range(0, 100).Select(i => $"{at + 20 * i},20")).ToArray()), 100))
                {
                    var c = PerSecond.Count(capture.Times());
                    if (L(c) != "[50,50]") throw new Exception($"start at {off} ms: {L(c)}"); off++;
                }
                if (off != 1000) throw new Exception(off + " starts looked at");
                // just below, at and just above a second from the first frame
                var t = Csv(h, "25,20", "1024.999,20", "1025,20", "1025.001,20").Times();
                if (L(PerSecond.Count(t)) != "[2,2]" || Math.Floor(t[2]) != 1) throw new Exception("boundary: " + string.Join(", ", t.Select(x => x.ToString("R", U.Inv))));
            });
            step("report #19: a second with no frame is the worst second", () =>
            {
                var rows = Enumerable.Range(0, 250).Where(i => i < 100 || i >= 150).Select(i => $"{20 * i},{(i == 150 ? 1020 : 20)}").ToArray();
                var times = Csv(h, rows).Times();
                if (L(PerSecond.Count(times)) != "[50,50,0,50,50]") throw new Exception("count: " + L(PerSecond.Count(times)));
                var whole = PerSecond.Whole(times); var words = PerSecond.Words(whole);
                if (L(whole) != "[50,50,0,50]" || !words.Contains("worst second 0 fps") || !words.Contains("1 second with no frame")) throw new Exception($"whole seconds {L(whole)}: {words}");
            });
            step("report #19: no times, no timeline", () =>
            {
                var none = Csv("MsBetweenPresents,MsGPUBusy", Enumerable.Range(0, 100).Select(i => "20,11").ToArray());
                var na = Csv(h, Enumerable.Range(0, 100).Select(i => "NA,20").ToArray());
                if (none.HasTimes || na.HasTimes) throw new Exception("a file without times was given a timeline");
                if (!Csv(h, "NA,20", "20,20").HasTimes) throw new Exception("a file with a time lost its timeline");
            });
            step("a last row cut off in its time moves no other frame", () =>
            {
                var rows = Enumerable.Range(0, 150).Select(i => $"{5000 + 20 * i},20").ToList();
                foreach (var cut in new[] { "7", "79", "8000" })
                    if (PerSecond.Whole(Csv(h, rows.Append(cut + (cut == "8000" ? ",20" : "")).ToArray()).Times()) is var whole && L(whole) != (cut == "8000" ? "[50,50,50]" : "[50,50]")) throw new Exception($"cut to {cut}: {L(whole)}");
                var wide = Csv("Application," + h, rows.Select(r => "game," + r).Append("game,7").ToArray()).Times();
                if (L(PerSecond.Count(wide).Take(3).ToArray()) != "[50,50,50]" || wide[0] != 0) throw new Exception("with a column before it: " + L(PerSecond.Count(wide)));
            });
        }
    }
}
