// The checks of what a window reads in the background (BackgroundReads.cs).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ltl
{
    static class ReadingChecks
    {
        static void Is(string got, string want, string what) { if (got != want) throw new Exception($"{what}: \"{got}\", not \"{want}\""); }
        // A window's thread for a check: this one. What the reads hand over waits here until it is let through.
        sealed class Window
        {
            readonly BlockingCollection<Action> due = new BlockingCollection<Action>(); public readonly BackgroundReads Reads;
            public Window() { Reads = new BackgroundReads(due.Add); }
            public void TakeOne() { if (due.TryTake(out var a)) a(); }
            public void Settle() { while (Reads.Busy) { if (!due.TryTake(out var a, 20000)) throw new Exception("a read never came back"); a(); } }
        }

        internal static void Run(Action<string, Action> step)
        {
            step("reads: one of a kind at a time, in the background, handed over in order, and what was asked last is read last", () =>
            {
                var w = new Window(); int me = Thread.CurrentThread.ManagedThreadId, going = 0, most = 0; var took = new List<string>(); var first = new ManualResetEventSlim();
                void Ask(string say, ManualResetEventSlim wait = null) => w.Reads.Ask("a", () =>
                {
                    lock (took) most = Math.Max(most, ++going); if (Thread.CurrentThread.ManagedThreadId == me) throw new Exception("read on the window's thread");
                    wait?.Wait(20000); lock (took) going--; return say;
                }, s => { if (Thread.CurrentThread.ManagedThreadId != me) throw new Exception("handed over on another thread"); took.Add(s); });
                Ask("1", first); Ask("2"); Ask("3"); Ask("4"); if (!w.Reads.Busy || took.Count > 0) throw new Exception("handed over at once"); first.Set(); w.Settle();
                Is(string.Join(" ", took) + " most " + most, "1 4 most 1", "asked four times while the first was read");
                // (another kind does not wait for it; one asked for again by what takes the answer is newer than one asked before)
                took.Clear(); first.Reset(); Ask("slow", first); w.Reads.Ask("b", () => 1, _ => took.Add("other")); while (took.Count == 0) { first.Wait(5); w.TakeOne(); } first.Set(); w.Settle(); Is(string.Join(" ", took), "other slow", "two kinds");
                took.Clear(); first.Reset(); w.Reads.Ask("a", () => { first.Wait(20000); return "x"; }, _ => Ask("newer")); Ask("older"); first.Set(); w.Settle(); Is(string.Join(" ", took), "newer", "asked again by the taker");
            });
            step("reads: one that goes wrong hands nothing over, is in the error log once, and the next one is read all the same", () =>
            {
                var w = new Window(); var said = "a read that fails " + Guid.NewGuid().ToString("N"); string failed = null; int took = 0;
                for (int i = 0; i < 3; i++) { w.Reads.Ask<int>("a", () => throw new IOException(said), _ => took++, e => failed = e.Message); w.Settle(); }
                Is(failed + " " + took, said + " 0", "what was told"); w.Reads.Ask("a", () => 7, n => took = n); w.Settle(); Is(took.ToString(), "7", "the read after it");
                Is(U.Lines(Lab.R("runner-errors.txt")).Count(l => l.Contains(said)).ToString(), "1", "lines in the error log");
            });
            step("a growing file: only its new whole lines are read, and one written anew, cut or gone is told", () =>
            {
                var f = Lab.R("selftest-growing.txt"); File.Delete(f); var g = new GrowingFile(f); string Next() { var l = g.Read(out var fresh); return (fresh ? "anew:" : "") + string.Join("|", l); }
                try
                {
                    Is(Next(), "", "no file yet"); File.WriteAllText(f, "\uFEFFone\r\ntwo\r\nthr", new System.Text.UTF8Encoding(false)); Is(Next(), "one|two", "the first lines"); Is(Next(), "", "nothing new");
                    File.AppendAllText(f, "ee \u00e9\n\nfour\n"); Is(Next(), "three \u00e9||four", "a line finished later, an empty one");
                    File.WriteAllText(f, "another\nfile, longer than the one before it was\n" + new string('x', 200) + "\n"); Is(Next(), "anew:another|file, longer than the one before it was|" + new string('x', 200), "another file of that name");
                    File.WriteAllText(f, "cut\n"); Is(Next(), "anew:cut", "cut to a shorter one"); File.Delete(f); Is(Next(), "anew:", "gone"); Is(Next(), "", "still gone");
                    // (PresentMon's: UTF-16 with its mark; a letter may be cut in two between reads, and a line's end may be half written)
                    var wide = System.Text.Encoding.Unicode; var all = new byte[] { 0xFF, 0xFE }.Concat(wide.GetBytes("Name,Ms\r\n\u010a\u0a0b,1\r\nb,2\n")).ToArray(); var got = new List<string>();
                    for (int i = 0; i <= all.Length; i++) { File.WriteAllBytes(f, all.Take(i).ToArray()); got.AddRange(g.Read(out var fresh)); if (fresh && i > 0) throw new Exception("told as anew at byte " + i); }
                    Is(string.Join("|", got), "Name,Ms|\u010a\u0a0b,1|b,2", "two bytes a letter"); File.Delete(f); Next();
                    // (held open by who writes it)
                    using (var o = new FileStream(f, FileMode.Create, FileAccess.Write, FileShare.Read)) { o.Write(new byte[] { 97, 10, 98 }); o.Flush(); Is(Next(), "a", "while it is written"); }
                }
                finally { File.Delete(f); }
            });
            step("a test being timed: its fps so far, read bit by bit, is what the whole file says", () =>
            {
                var label = "selftest-timed-1.0-r1"; string csv = Lab.R(label + "-presentmon.csv"), timed = Lab.R(label + "-timed.txt"), flown = Lab.R(label + "-route.txt"), part0 = Lab.R(label + "-route-now.txt"); var rnd = new Random(3);
                List<double> Whole() { var o = new List<double>(); double t = 0; int n = 0; foreach (var l in File.ReadAllLines(csv).Skip(1)) { var c = l.Split(','); if (c.Length <= 1 || !U.TryD(c[1], out var ms) || ms <= 0) continue; t += ms; n++; if (t >= 1000) { o.Add(n * 1000 / t); t = 0; n = 0; } } return o; }
                string Say(IEnumerable<double> v) => string.Join(" ", v.Select(x => x.ToString("R", U.Inv)));
                try
                {
                    var test = new TimedSoFar(label); if (test.Read() != null) throw new Exception("timed before it began");
                    File.WriteAllLines(timed, new[] { "start_utc=2026-12-22T17:00:00.0000000Z", "seconds=44" });
                    foreach (int again in new[] { 0, 1, 2 })   // (its second try writes the file anew; the third as PresentMon on Windows does)
                    {
                        var letters = again == 2 ? System.Text.Encoding.Unicode : new System.Text.UTF8Encoding(false); File.WriteAllText(csv, "Application,MsBetweenPresents,Other\n", letters);
                        for (int part = 0; part < 6; part++)
                        {
                            File.AppendAllText(csv, string.Concat(Enumerable.Range(0, 90).Select(i => $"game,{(i % 40 == 0 ? "NA" : U.F(8 + rnd.NextDouble() * 30, "0.0000"))},1\n")), letters);
                            var now = test.Read().Value; Is(Say(now.Fps), Say(Whole()), $"try {again + 1}, part {part + 1}"); if (now.Seconds != 44 || now.Start.ToUniversalTime().Hour != 17) throw new Exception($"{now.Seconds} s from {now.Start}");
                        }
                        if (Whole().Count < 5) throw new Exception("too few seconds to tell");
                    }
                    // (flown by the add-on: nothing before its own part, then that part's own length and seconds, not the recording's limit)
                    File.WriteAllLines(timed, new[] { "start_utc=2026-12-22T17:00:00.0000000Z", "seconds=334" }); File.WriteAllText(flown, "bench route: x\n"); if (test.Read() != null) throw new Exception("timed while the flight still waits");
                    File.WriteAllLines(part0, new[] { "start_utc=2026-12-22T17:02:00.0000000Z", "seconds=44", "part=deck" }); var mine = test.Read().Value; if (mine.Seconds != 44 || mine.Start.ToUniversalTime().Minute != 2 || mine.Fps.Count != 0) throw new Exception($"a flight: {mine.Fps.Count} seconds of {mine.Seconds} from {mine.Start}");
                    File.AppendAllText(csv, string.Concat(Enumerable.Repeat("game,20,1\n", 110)), System.Text.Encoding.Unicode); mine = test.Read().Value; if (mine.Fps.Count < 2) throw new Exception("no seconds of the flight's own");
                }
                finally { foreach (var f in new[] { csv, timed, flown, part0 }) File.Delete(f); }
            });
        }
    }
}
