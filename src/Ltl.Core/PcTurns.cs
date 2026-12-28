// Who does which job on the PC, when several agents share it: one list, Results\Internal\pc-turns.json. Each asks with who it is, its
// job, how long, and its kind, and jobs that do not get in each other's way go on at once:
//   alone   timed runs: any other work on the PC spoils them (24 Dec 2026: a scan of a folder cost a run 1.3 to 1.7 fps)
//   game    a game started without timing it: one at a time
//   share   building, copying, reading files: beside each other and beside a game, never beside a timed run
// First come, first served: a job waits for those that asked before it and that it cannot go beside, so sharers never keep a timed run
// waiting for good. A job ends when its time is up, whether or not anybody says so, and one whose moment has come and who does not start
// within ten minutes is passed over: nobody can hold the PC by going away. The window shows the list. The person never waits for it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    static class PcTurns
    {
        public const int Longest = 180, Comes = 10;   // (minutes)
        public static readonly string[] Kinds = { "alone", "game", "share" };
        public sealed class Turn
        {
            public string Id, Who, What, Kind = "alone"; public int Minutes; public bool Holds; public DateTime Asked; public DateTime? From, Until, Called;   // (Holds: the tests agents queued in the Lab wait meanwhile; Called: since when it could start)
            public D Told() => new D { ["id"] = Id, ["who"] = Who, ["job"] = What, ["kind"] = Kind, ["minutes"] = Minutes, ["holds_queue"] = Holds, ["asked"] = Asked.ToString("s"), ["called"] = Called?.ToString("s"), ["started"] = From?.ToString("s"), ["ends"] = Until?.ToString("s") };
            public bool Beside(Turn t) => Kind != "alone" && t.Kind != "alone" && (Kind == "share" || t.Kind == "share");
        }
        public sealed class Line
        {
            public readonly List<Turn> Turns = new List<Turn>(); public DateTime Free; public bool Testing, Here;   // (Here: the person is at the PC, and jobs that need it to themselves wait until they are away: Away.cs; Free: when a job last ended; Testing: the Lab is running a test, so nobody can start)
            public IEnumerable<Turn> Now => Turns.Where(t => t.From != null);
            public IEnumerable<Turn> Waiting => Turns.Where(t => t.From == null);
            // What a job waits for: one going on, or one that asked earlier, that it cannot go beside; null: it can start.
            // (one that waits for the person to leave keeps nobody waiting who need not)
            bool Kept(Turn t) => Here && t.Kind != "share" && t.From == null;
            Turn Before(Turn t) => Now.FirstOrDefault(x => !t.Beside(x)) ?? Waiting.TakeWhile(x => x != t).FirstOrDefault(x => !Kept(x) && !t.Beside(x));
            public void Tidy(DateTime now)
            {
                foreach (var t in Turns.Where(t => t.Until <= now).OrderBy(t => t.Until).ToList()) { Free = t.Until.Value; Turns.Remove(t); }
                if (Testing) { Free = now; foreach (var t in Waiting) t.Called = null; return; }   // (nobody is passed over for not coming while a test runs)
                for (bool again = true; again;)
                {
                    again = false;
                    foreach (var t in Waiting.ToList())
                    {
                        if (Kept(t) || Before(t) != null) { t.Called = null; continue; }
                        t.Called ??= Away.On ? now : t.Asked > Free ? t.Asked : Free; if (t.Called.Value.AddMinutes(Comes) > now || Turns.Count == 1) continue;
                        Free = t.Called.Value.AddMinutes(Comes); Turns.Remove(t); again = true; break;   // (the next one's ten minutes begin then)
                    }
                }
            }
            public void Ask(Turn t, DateTime now) { Tidy(now); t.Asked = now; Turns.Add(t); }
            // null: it goes on from now; else why not.
            public string Start(string id, DateTime now)
            {
                Tidy(now); var t = Turns.FirstOrDefault(x => x.Id == id); if (t == null) return "not in the list (its time was up, or it was passed over): ask again";
                if (t.From != null) return null; if (Kept(t)) return "the person is at the PC: this waits until they are away"; var first = Before(t);
                if (first != null) return first.From != null ? $"{first.Who} is at it until {first.Until:HH:mm}: {first.What}" : $"{first.Who} asked first: {first.What}" + (first.Called != null ? $" (passed over at {first.Called.Value.AddMinutes(Comes):HH:mm} if not started)" : "");
                t.From = now; t.Until = now.AddMinutes(t.Minutes); return null;
            }
            // More time from now on; no job gets longer than the longest in all, nor longer at all while another waits for it.
            public string Longer(string id, int minutes, DateTime now)
            {
                Tidy(now); var t = Now.FirstOrDefault(x => x.Id == id); if (t == null) return "it is not going on (its time was up?): ask again";
                if (t.Kind == "share" && Waiting.FirstOrDefault(x => !t.Beside(x)) is Turn w) return $"{w.Who} is waiting for the PC ({w.What}): stop at {t.Until:HH:mm} at the latest, call done, and ask again for the rest";
                var most = t.From.Value.AddMinutes(Longest); var until = now.AddMinutes(minutes); t.Until = until <= most ? until : most > t.Until ? most : t.Until;
                return until <= most ? null : $"a job is {Longest} minutes at most: until {t.Until:HH:mm}";
            }
            public void Done(string id, DateTime now) { Tidy(now); var t = Turns.FirstOrDefault(x => x.Id == id); if (t == null) return; if (t.From != null) Free = now; Turns.Remove(t); Tidy(now); }
            // For the window: one line a job, what matters to the person first; null: nobody is at it.
            public string Said()
            {
                string Till(Turn t) => t.Until.Value.ToString("h:mm tt", U.Inv);
                var on = Now.OrderBy(t => Array.IndexOf(Kinds, t.Kind)).Select(t => (t.Kind == "alone" ? $"Testing until {Till(t)}, please don't touch the PC" : t.Kind == "game" ? $"A game is being tried until {Till(t)}" : $"In the background until {Till(t)}, you can use the PC") + $": {t.What} ({t.Who})").ToList();
                if (on.Count == 0) return null; if (Waiting.Any()) on.Add("Next: " + string.Join(", ", Waiting.Take(3).Select(t => $"{t.What} ({t.Who})")) + (Waiting.Count() > 3 ? $" and {Waiting.Count() - 3} more" : "")); return string.Join("\n", on);
            }
        }

        static string FileName => Lab.R("pc-turns.json");
        static Line Load()
        {
            var l = new Line { Testing = Agent.CurrentRun() != null, Here = Away.On && Away.Seen() != null }; if (!File.Exists(FileName)) return l; var j = Json.Parse(U.Read(FileName)); DateTime? At(object o, string k) => DateTime.TryParse(Json.S(o, k), U.Inv, System.Globalization.DateTimeStyles.None, out var t) ? t : (DateTime?)null;
            l.Free = At(j, "free") ?? default;
            foreach (var t in Json.L(j, "turns")) l.Turns.Add(new Turn { Id = Json.S(t, "id"), Who = Json.S(t, "who"), What = Json.S(t, "job"), Kind = Json.S(t, "kind") ?? "alone", Minutes = (int)(Json.N(t, "minutes") ?? 0), Holds = Json.B(t, "holds_queue"), Asked = At(t, "asked") ?? default, From = At(t, "started"), Until = At(t, "ends"), Called = At(t, "called") });
            return l;
        }
        // Read, changed and written by one program at a time (each agent is a program of its own).
        public static T Change<T>(Func<Line, DateTime, T> what)
        {
            for (int i = 0; ; i++)
                try
                {
                    using (new FileStream(FileName + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    {
                        var l = Load(); var now = DateTime.Now; var o = what(l, now); l.Tidy(now);
                        U.Write(FileName, Json.Write(new D { ["free"] = l.Free.ToString("s"), ["turns"] = l.Turns.Select(t => (object)t.Told()).ToList() })); return o;
                    }
                }
                catch (IOException) when (i < 50) { System.Threading.Thread.Sleep(50); }
        }
        // As it is now (the window and the runner ask every few seconds). The file stays as it is, but for one thing: while the Lab tests
        // and somebody waits, the time is noted, so that their ten minutes begin when the test is over.
        public static Line Look() { try { var l = Load(); if (l.Testing && l.Waiting.Any() && l.Free.AddMinutes(1) < DateTime.Now) return Change((x, now) => x); l.Tidy(DateTime.Now); return l; } catch (Exception skipped) { Diagnostics.Skipped(skipped); return new Line(); } }
    }
}
