// What a game did while it was played: one line a second in the session's record (PlayRecord: <build>-<time>\timeline.csv),
// so a crash or a slow evening can be looked at afterwards.
//   Start    records until the game is gone, through a build that starts itself anew (StartedAnew). Every line is on the disk at once: it is there too when the whole PC stops.
//   Rows     the lines, read back
//   Said     the session, or its last two minutes, in one sentence
//   Lines    its last two minutes as a small table, for crash.txt
// The fps come from the block the Lab's card timer (or the build's own hook) writes anyway, the rest from the system and the
// card's driver: never from a build's own log. What nobody tells is left empty, never written as 0.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ltl
{
    static class PlayTimeline
    {
        public const int LastSeconds = 120;
        internal const string Head = "time,second,fps,slowest_ms,game_ram_mb,game_committed_mb,game_vram_mb,card_vram_mb,ram_free_mb,committed_mb,commit_limit_mb,card_temp_c,card_mhz,card_busy_pct,card_slowed";
        public static string FileOf(string dir) => Path.Combine(dir, "timeline.csv");

        // One second of play; NaN: nobody told.
        public sealed class Second
        {
            public DateTime Time; public int At; public bool Slowed;   // (Slowed: the card held its own speed down, for power or heat)
            public double Fps = double.NaN, SlowestMs = double.NaN, Ram = double.NaN, Private = double.NaN, Vram = double.NaN, CardVram = double.NaN, RamFree = double.NaN, Committed = double.NaN, Limit = double.NaN, Temp = double.NaN, Mhz = double.NaN, Busy = double.NaN;
            internal string Line() => string.Join(",", new[] { Time.ToString("s"), At.ToString(), N(Fps, "0.0"), N(SlowestMs, "0.0"), N(Ram), N(Private), N(Vram), N(CardVram), N(RamFree), N(Committed), N(Limit), N(Temp), N(Mhz), N(Busy), Slowed ? "1" : "" });
            static string N(double v, string f = "0") => double.IsNaN(v) ? "" : U.F(v, f);
        }

        // next: the program the game goes on in after the one with this id ended; null: none, it is over.
        public static Thread Start(int pid, string dir, Func<int, int?> next = null)
        {
            var t = new Thread(() => { try { Record(pid, dir, next); } catch (Exception e) { Diagnostics.Log("play timeline", e); } }) { IsBackground = true, Name = "play timeline", Priority = ThreadPriority.BelowNormal };
            t.Start(); return t;
        }
        static void Record(int pid, string dir, Func<int, int?> goesOnIn)
        {
            Directory.CreateDirectory(dir); var clock = Stopwatch.StartNew(); HookReader frames = null; ICardReader card = null; bool cardAsked = false; System.Threading.Tasks.Task first = null;
            var game = Process.GetProcessById(pid); using (var meter = Os.Counters.Meter())
            using (var o = new StreamWriter(new FileStream(FileOf(dir), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true })
            try
            {
                // (the first reading of Windows' counters can take seconds: the lines don't wait for it)
                first = System.Threading.Tasks.Task.Run(() => { try { meter.VramMb(pid); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } });
                o.WriteLine(Head); double ms = 0, slowest = 0, longestS = 1; long presents = 0; var next = TimeSpan.FromSeconds(1);
                while (true)
                {
                    if (game.WaitForExit(250))
                    {
                        // (Suspect 3.0.0, 30 Dec 2026: it started itself anew after 27 s, and the record ended there. On Windows the new program has no card timer of
                        //  the Lab's, so its fps stay empty; its memory and the card are read on)
                        if (goesOnIn?.Invoke(pid) is not int now) break;
                        Process then; try { then = Process.GetProcessById(now); } catch (ArgumentException) { break; }
                        game.Dispose(); game = then; pid = now; frames?.Dispose(); frames = null; ms = slowest = 0; presents = 0; continue;
                    }
                    // (the block holds a quarter of a second at a time: asked for that often, so no frame is missed)
                    if (frames?.Read() is HookSnapshot f && f.PeriodMs > 0) { ms += f.PeriodMs; presents += f.Presents; slowest = Math.Max(slowest, f.FrameMsMax); }
                    if (clock.Elapsed < next) continue;
                    string longest = null; var part = clock.Elapsed;
                    // (a reading that took over a second, so that lines are missing: which one goes in the error log, again only when it took longer still)
                    void Took(string what) { double s1 = (clock.Elapsed - part).TotalSeconds; part = clock.Elapsed; if (s1 > longestS) { longestS = s1; longest = what; } }
                    next = TimeSpan.FromSeconds(Math.Floor(clock.Elapsed.TotalSeconds) + 1);   // (on the whole second: a second after this look fell a little later each time, and one number in twenty was left out)
                    if (frames == null && (frames = HookReader.Open(pid)) != null) frames.Polite = true; Took("the frames' block");
                    // (the card is asked for once the game draws on one)
                    if (!cardAsked && (presents > 0 || clock.Elapsed.TotalSeconds > 20)) { cardAsked = true; try { if ((Os.Cards.GameCard(pid) ?? Os.Cards.Main()) is Card c) card = Os.Cards.Reader(c); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } Took("finding the card");
                    var s = new Second { Time = DateTime.Now, At = (int)clock.Elapsed.TotalSeconds };
                    if (ms > 0) { s.Fps = presents * 1000 / ms; if (slowest > 0) s.SlowestMs = slowest; }
                    ms = slowest = 0; presents = 0;
                    try { game.Refresh(); s.Ram = Known(game.WorkingSet64 / 1048576.0); s.Private = Known(game.PrivateMemorySize64 / 1048576.0); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } Took("the game's memory");
                    if (first.IsCompleted) try { s.Vram = Known(meter.VramMb(pid)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } Took("the game's video memory");
                    try { if (card?.Now() is CardReading r) { s.CardVram = r.MemUsedMb ?? double.NaN; s.Temp = r.Temp ?? double.NaN; s.Mhz = r.CoreMhz ?? double.NaN; s.Busy = r.Busy ?? double.NaN; s.Slowed = ((r.Throttle ?? 0) & 0x6C) != 0; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); } Took("the card's reading");
                    try { if (Os.Pc.Memory(out var used, out var limit, out var free)) { s.Committed = used; s.Limit = limit; s.RamFree = free; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    Took("the PC's memory"); if (longest != null) Diagnostics.Missing($"play timeline: {longest} took {U.F(longestS, "0.0")} s at second {s.At}");
                    if (game.HasExited) continue;   // (read while it was closing: its memory was half given back)
                    o.WriteLine(s.Line());
                }
            }
            finally { game.Dispose(); frames?.Dispose(); card?.Dispose(); first?.Wait(); }
        }
        static double Known(double v) => v > 0 ? v : double.NaN;

        public static List<Second> Rows(string dir)
        {
            var l = new List<Second>(); if (!File.Exists(FileOf(dir))) return l;
            foreach (var r in U.Csv(FileOf(dir)))
            {
                double N(string k) => U.D(r.Get(k), double.NaN);
                if (!DateTime.TryParse(r.Get("time"), out var t) || !r.ContainsKey("second")) continue;   // (the last line may be half written when the PC stopped)
                l.Add(new Second { Time = t, At = (int)U.D(r.Get("second")), Fps = N("fps"), SlowestMs = N("slowest_ms"), Ram = N("game_ram_mb"), Private = N("game_committed_mb"), Vram = N("game_vram_mb"), CardVram = N("card_vram_mb"), RamFree = N("ram_free_mb"), Committed = N("committed_mb"), Limit = N("commit_limit_mb"), Temp = N("card_temp_c"), Mhz = N("card_mhz"), Busy = N("card_busy_pct"), Slowed = r.Get("card_slowed") == "1" });
            }
            return l;
        }
        // The last two minutes before the end.
        public static List<Second> Last(List<Second> all) => all.Count == 0 ? all : all.Where(s => s.At > all[all.Count - 1].At - LastSeconds).ToList();

        static double[] Of(IEnumerable<Second> l, Func<Second, double> what) => l.Select(what).Where(v => !double.IsNaN(v)).ToArray();
        static string Gb(double mb) => U.F(mb / 1024, "0.0") + " GB";
        // A stretch of play in one sentence; null: nothing was recorded.
        public static string Said(List<Second> l)
        {
            var p = new List<string>(); var fps = Of(l, s => s.Fps); var worst = l.Where(s => !double.IsNaN(s.SlowestMs)).OrderByDescending(s => s.SlowestMs).FirstOrDefault();
            if (fps.Length > 0) p.Add($"{U.F(fps.Average(), "0")} fps on average" + (worst != null ? $", the longest frame {U.F(worst.SlowestMs, "0")} ms (at {worst.Time:HH:mm:ss})" : ""));
            void Most(string what, Func<Second, double> of, Func<double, string> say) { var v = Of(l, of); if (v.Length > 0) p.Add(what + say(v.Max())); }
            Most("the game held up to ", s => s.Ram, v => Gb(v) + " of RAM"); Most("up to ", s => s.Vram, v => Gb(v) + " of video memory");
            var free = Of(l, s => s.RamFree); if (free.Length > 0) p.Add("at least " + Gb(free.Min()) + " of RAM stayed free");
            Most("the card reached ", s => s.Temp, v => U.F(v, "0") + " °C");
            int slowed = l.Count(s => s.Slowed); if (slowed > 0) p.Add($"the card held its speed down for {slowed} s (power or heat)");
            return p.Count == 0 ? null : string.Join("; ", p);
        }
        // The last two minutes, every 10 s and then every second of the last 10. A line speaks for the seconds since the one before.
        public static List<string> Lines(List<Second> all)
        {
            var o = new List<string>(); var l = Last(all); if (l.Count == 0) return o;
            o.Add($"the last {(l.Count >= LastSeconds - 5 ? "two minutes" : l.Count + " s")} of play, by the Lab's own readings:");
            o.Add("  before the end    fps  longest frame   game RAM  game video memory   free RAM   card");
            int end = l[l.Count - 1].At;
            foreach (var g in l.GroupBy(s => end - s.At < 10 ? end - s.At : (end - s.At) / 10 * 10).OrderByDescending(g => g.Key))
            {
                string Cell(Func<Second, double> of, Func<double[], double> pick, Func<double, string> say, int wide) { var v = Of(g, of); return (v.Length == 0 ? "-" : say(pick(v))).PadLeft(wide); }
                o.Add($"  {g.Key,10} s   " + Cell(s => s.Fps, v => v.Average(), v => U.F(v, "0"), 6) + Cell(s => s.SlowestMs, v => v.Max(), v => U.F(v, "0") + " ms", 15) + Cell(s => s.Ram, v => v.Max(), Gb, 11) + Cell(s => s.Vram, v => v.Max(), Gb, 19) + Cell(s => s.RamFree, v => v.Min(), Gb, 11) + Cell(s => s.Temp, v => v.Max(), v => U.F(v, "0") + " °C", 8) + (g.Any(s => s.Slowed) ? "  (speed held down)" : ""));
            }
            return o;
        }
        // The newest reading as the crash record takes it (Crash.Collect); null: none.
        public static GameSample Sample(List<Second> l)
        {
            var s = l.LastOrDefault(x => !double.IsNaN(x.Vram)); if (s == null) return null;
            return new GameSample { T = s.At, Vram = s.Vram, Gpu = double.IsNaN(s.Busy) ? -1 : s.Busy };
        }
        public static double CommitPct(List<Second> l) { var s = l.LastOrDefault(x => x.Limit > 0); return s == null ? 0 : 100 * s.Committed / s.Limit; }

        // A closed session as a person reads it: why it ended, how it went, its last two minutes. "": nothing was kept.
        public static string Story(string logFile)
        {
            var dir = PlayRecord.DirOf(logFile); var o = new List<string>(); var rows = Rows(dir); var crash = Path.Combine(dir, "crash.txt");
            if (File.Exists(crash)) o.AddRange(U.Lines(crash).Where(l => l.StartsWith("likely cause: ")).Select(l => "Likely cause of the crash: " + l.Substring(14)));
            foreach (var f in Noticed.Read(dir)) o.Add((f.Sure ? "The Lab noticed: " : "Maybe: ") + f.Words + (f.Proof == "" ? "" : " (" + f.Proof + ")"));
            if (Said(rows) is string all) { o.Add("The whole session: " + all + "."); if (rows.Count > LastSeconds) o.Add("The last two minutes: " + Said(Last(rows)) + "."); o.Add(""); o.AddRange(Lines(rows)); o.Add(""); o.Add("Every second: " + FileOf(dir)); }
            return string.Join("\n", o);
        }
    }
}
