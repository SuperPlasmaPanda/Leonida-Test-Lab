// What a test's timing is worth: counted, not counted and why, run again or not. From what was read and nothing else: no program,
// clock or file is looked at here. (The rules about the frames themselves: RunQuality.)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class RunJudging
    {
        readonly string label; readonly List<string> lines; readonly RunTiming timing; readonly RunWatching watch;
        public string Why;              // how the test ended, in the words of its result
        public double[] Ms;             // the frames that count, shortest first; null: none do
        double[] began;                 // when each of the timer's frames began, seconds from the timing's start
        public RouteResult Route;       // the flight's own numbers; null: no flight, or it does not count
        public string Rejection;
        public RunAgain Again;          // to be queued, when set; taken with TakeAgain
        public RunJudging(string label, IEnumerable<string> lines, RunTiming timing, RunWatching watch)
        { this.label = label; this.lines = lines.ToList(); this.timing = timing; this.watch = watch; Why = $"stopped after {timing.Limit} s"; }

        bool Has(string line) => lines.Contains(line);
        int Count(string key) => int.TryParse(U.Key(lines, key), out var n) ? n : 0;
        // Run again how often (REDO), and how many of those for a person's hand on the game (TOUCHED): that takes no other reason's repeat away.
        int Redone => Count("REDO"); int Touched => Count("TOUCHED"); bool Repeated => Redone > Touched;
        bool asked; public RunAgain TakeAgain() { var a = Again; Again = null; asked |= a != null; return a; }
        bool HasFrames => Ms != null && Ms.Length > 0;
        string Refuse(string why) { Why = why; Ms = null; return $"{label}: {why}"; }

        // ---- the timing is over ----
        // tools: the set of capture tools it was timed with ("": none). said: the timer's last word. flown: this flight has a result.
        public void Timed(string tools, string said)
        {
            string by = $"external: timed by {FrameTimer.Name}"; int from = timing.From;
            Why = !timing.DeckTest ? $"{by} from {from} s" : watch.Deck != null ? $"{by} for {timing.Seconds} s from the deck ({from} s)"
                : timing.FromWorld ? $"{by} from {from} s, once the game was in its world with nothing being compiled (the deck was not recognised in the pictures)" : $"{by} from {from} s (the deck was not recognised)";
            // (runs with capture tools go on a leaderboard of their own: one per set of tools)
            if (tools != "") Why += $"; with {tools} (its own leaderboard)";
            if (Has("GUARD=0")) Why += "; controllers could reach the game (GUARD=0), so a moved player is not ruled out";
            if (said != "done") Rejection = said == "" ? "capture timed out" : said;
        }
        // (a flight that failed or was stopped has its reason in its own last line; what was captured of it is no result)
        public bool NoFlight => timing.Flight && Route == null;
        public string NotCut(string why)
        {
            Rejection = Rejection ?? FrameTimer.Name + "'s capture could not be cut to the flight: " + why;
            return $"{label}: {FrameTimer.Name}'s capture could not be cut to the flight: {why}";
        }

        // The frames the timer wrote down. noFrames: it saw none of a game that was there, so the next tests would not be timed either.
        public string Frames(FrameTimes read, out bool titleUsed, out bool noFrames)
        {
            titleUsed = noFrames = false; Ms = read.Ms.OrderBy(v => v).ToArray(); began = read.At;
            if (watch.Touched != null)
            {
                bool again = Touched < 2 && !timing.WarmUp; if (again) Again = RunAgain.Of(label, lines.Where(l => !l.StartsWith("TOUCHED=")).Append("TOUCHED=" + (Touched + 1)), "REDO", Redone + 1);
                Refuse($"not counted: the game's window had a person's keyboard or mouse while timed ({(int)watch.Touched.Value} s)" + (again ? ", run again" : ""));   // (said when it happened)
            }
            else if (NoFlight) Ms = null;
            else if (Ms.Length == 0 && watch.TitleMs.Count >= Math.Max(8, timing.Seconds / 2))
            {
                Ms = watch.TitleMs.OrderBy(v => v).ToArray(); titleUsed = noFrames = true;
                Why = $"external: timed from the game's window title for {timing.Seconds} s" + (watch.Deck != null ? $" from the deck ({timing.From} s)" : $" from {timing.From} s") + " (" + FrameTimer.Name + " saw no frames: the PC is locked or its screen is off; one value a second, so lows are not comparable)";
                return $"{label}: {FrameTimer.Name} saw no frames, so the game's own ms/frame from its window title is used ({watch.TitleMs.Count} values)";
            }
            else if (Ms.Length == 0) { Why = "not timed: " + FrameTimer.Name + " recorded no frames (see " + label + "-presentmon.err)"; noFrames = true; }
            return null;
        }

        // A start screen or menu, not the game: only looked for where nothing says it was the game (a run the watch saw in the world is the game,
        // whatever its frame rate; a flight's own route says it was in the world).
        public bool MaybeMenu => HasFrames && watch.Deck == null && watch.World == null && !timing.Flight;
        // cardMb: the middle of what the card held (-1: not known).
        public string Menu(double cardMb)
        {
            double middle = Ms[Ms.Length / 2], draws = watch.Draws.Count > 0 ? watch.Draws.OrderBy(v => v).ElementAt(watch.Draws.Count / 2) : -1, fps = 1000.0 / middle; string bad = null;
            // a flat 30 fps with next to nothing drawn (or, for a build whose title gives no draw count, nothing to say it was the game)
            if (middle >= 32.8 && middle <= 33.9 && draws < 500)
                return Refuse("not counted: this was a start screen or menu, not the game (a flat 30 fps" + (draws >= 0 ? $" with {draws:0} draws a frame" : ", and the deck was never seen") + ")");
            // Also not the game: next to nothing drawn at any frame rate, faster than the run's own frame cap,
            // or the card's memory far below what any build uses in the world.
            // (a test's own cap counts only where it is kept: CAP=keep. The Lab takes it off any other, which then runs faster than it)
            double cap = 0; if (Has("CAP=keep")) foreach (var l in lines) { var m = Regex.Match(l, "^[A-Z0-9]+_" + SettingName.CapWords + @"=(\d+)$"); if (m.Success) cap = double.Parse(m.Groups[2].Value); }
            if (draws >= 0 && draws < 500) bad = $"only {draws:0} draws a frame";
            else if (cap > 0 && fps > cap * 1.05) bad = $"{fps:0.0} fps, above its own {cap:0} fps cap";
            else if (cardMb >= 0 && cardMb < 3000) bad = $"the graphics card held only {cardMb / 1024:0.0} GB";
            return bad == null ? null : Refuse($"not counted: this was a start screen or menu, not the game ({bad}, and the deck was never seen)");
        }

        // Shaders made while timed (the game was settled when the timing started, then wrote to disk again): the frame
        // times have compile hitches in them. Not counted, and run once more; on that repeat it is kept, with a note.
        public string Compiled()
        {
            if (!HasFrames || !timing.Timed) return null;
            string wrote = watch.Game.Written(timing.Start, timing.End);
            if (timing.Unsettled) { Why += $" (still writing to disk when timed, {wrote}: shaders may have been compiled)"; return null; }
            if (!watch.Game.Compiled(timing.Start, timing.End)) return null;
            if (timing.WarmUp) { Why += $" (shaders compiled while timed, {wrote}: what a warm-up is for)"; return null; }   // (it is never counted, and the next run times again)
            if (Repeated) { Why += $" (shaders compiled while timed, {wrote}, on its repeat: kept)"; return null; }
            Again = RunAgain.Of(label, lines, "REDO", Redone + 1);
            return Refuse($"not counted: shaders were compiled while timed ({wrote}), run again");
        }
        // The same over the seconds a flight's camera flew.
        public string CompiledInFlight()
        {
            if (Route == null || !watch.Game.Compiled(timing.Flights)) return null;
            string what = $"shaders were compiled while it flew ({watch.Game.Written(timing.Flights)})"; if (timing.WarmUp) { Why += $" ({what}: what a warm-up is for)"; return null; }
            if (Repeated) { Why += $" ({what}, on its repeat: kept)"; return null; }
            Again = RunAgain.Of(label, lines, "REDO", Redone + 1); Route = null;
            return Refuse($"not counted: {what}; run once more ({Why})");
        }
        // The timer lost frames of a flight that the add-on saw, one a frame: two frames then read as one long one, a stutter that never
        // was. Up to 1% is usual (0 to 7 of some 1,900). The other way round says nothing: an add-on may not get every frame.
        // Its repeat doesn't count with it either: a quarter gone made a 1% low of 15.6 fps of 38 (CNF, 1 Jan 2027).
        public string FramesLost()
        {
            if (Route == null || !FlightFrames) return null;
            int lost = Route.Frames - Ms.Length; if (lost <= Route.Frames * 0.01) return null;
            string what = $"{FrameTimer.Name} lost {lost} of the flight's {Route.Frames} frames, which look like stutters";
            if (timing.WarmUp) { Why += $" ({what})"; return null; }
            bool again = !Repeated; if (again) Again = RunAgain.Of(label, lines, "REDO", Redone + 1); Route = null;
            return Refuse($"not counted: {what}" + (again ? $"; run once more ({Why})" : $", on its repeat too. Another open program may get in its way: close chats, browsers and recorders, then test again ({Why})"));
        }
        // The camera stood still in a timed part while the game drew on: the add-on, asked once a frame, was not asked for that long, and the
        // timer saw no such frame. (2026-12-26, nativ64: another game script took over after 2 s, 1.4 fps lower.) The other pictures are
        // not the test's, so its repeat doesn't count either. A real freeze is in both, and stays in the frame times.
        internal const double StoodMs = 250;
        public string CameraStood()
        {
            if (Route == null || !FlightFrames || timing.WarmUp) return null;
            double drew = Ms[Ms.Length - 1], stood = Route.Worst; if (stood - drew <= StoodMs) return null;
            string what = FormattableString.Invariant($"the camera stood still for {stood / 1000:0.0} s while timed, and the game drew on (its longest frame was {drew:0} ms)");
            bool again = !Repeated; if (again) Again = RunAgain.Of(label, lines, "REDO", Redone + 1); Route = null; Rejection = "not the same as every other run: " + what;
            return Refuse($"not counted: {what}" + (again ? "; run once more" : ""));
        }
        // A locked test that was not as in every other run after all (LockedTest.Missed): worth nothing from the moment that is known, so
        // it is stopped there and flown once more.
        public string NotTheSame(string why)
        {
            if (why == null || asked || watch.Touched != null) return null;
            bool again = !Repeated && !timing.WarmUp; if (again) Again = RunAgain.Of(label, lines, "REDO", Redone + 1); Route = null; Rejection = why;
            return Refuse($"not counted: {why}" + (again ? "; run once more" : ""));
        }
        // A broken picture (a flat wash of one colour, or black): next to no detail in the pictures taken while
        // timed. A real scene has a neighbour-to-neighbour difference of 3+; a broken one under 1.5. Not counted.
        public bool PictureCounts => HasFrames && timing.Timed;
        public string Broken(IEnumerable<double> details)
        {
            var d = details.Where(v => v >= 0).OrderBy(v => v).ToList(); if (d.Count == 0 || d[d.Count / 2] >= 1.5) return null;
            return Refuse($"not counted: the picture was broken while timed (flat or black, detail {d[d.Count / 2]:0.0} where a real scene has 3+): look at the pictures");
        }

        // ---- a flight ----
        // Its own last line: its numbers, that it failed, or a line that makes no sense.
        public void FlightSaid(RouteResult result, string line)
        {
            Route = result ?? RouteResult.Parse(line); Why = line;
            if (Route == null && line.Contains("bench route: finished:")) Why = "not counted: invalid route summary: " + line;
        }
        public string FlightLost(double secs) { Why = $"not counted: the camera flight did not end in {(int)(secs - timing.Start)} s"; return $"{label}: {Why}; the game is closed"; }

        // A flown and timed flight's outcome, from the route's own last line and what the timing gave (why, ms).
        // person: a person's keyboard or mouse reached the game while timed. That was said, and the test queued again
        // under the same name, so it is not counted by the route's own numbers either: until 3.0.0 it was, and the next try
        // then removed that counted run's files (a row with fps and no stutters, memory or frame times).
        internal static void FlightOutcome(string finished, bool person, ref RouteResult result, ref double[] ms, ref string why)
        {
            if (person) { result = null; ms = null; return; }
            why = finished;
            if (result == null) ms = null;
        }

        // ---- the end ----
        public string CardLost() { Why = "the graphics card crashed, and the game hung"; return $"{label}: {Why}"; }
        public void Skipped() { Why = "skipped"; Route = null; Ms = null; }

        // Does the run count? Why not, or null. Frame generation is looked at after this (Generated).
        public bool FromTitle => Why.Contains("window title");
        public bool FlightFrames => timing.Flight && HasFrames && !FromTitle;   // (a flight with the timer's frames, cut to it, is measured as a deck spin is)
        public bool HasResult => Route != null || HasFrames;
        public string Refused(RunFacts facts)
        {
            if (facts.Pictures) Rejection = Rejection ?? PictureTest.NotTimed;
            if (!HasResult) Rejection = Rejection ?? Why;
            Rejection = Rejection ?? RefusedAtStart.Matters(facts.LeftOut, lines.Skip(1));
            if (facts.Measurement?.Trigger == "deck-timeout") Rejection = Rejection ?? "the deck was not recognised";
            if (HasResult) Rejection = Rejection ?? (facts.CoveredS > 1.5 ? $"another window was over the game for {U.F(facts.CoveredS.Value, "0")} s while timed: run it again with the game left in view" : null) ?? Ltl.Frames.Unseen(facts.FrameStats) ?? FlightPlaces.Missing(facts.FrameStats)
                ?? (FromTitle ? null : RunQuality.Froze(began, Ms, timing.Flown ?? timing.Seconds))
                ?? RunQuality.Check(Ms, timing.Seconds, FromTitle, Route)
                ?? (FlightFrames ? RunQuality.Check(Ms, timing.Seconds, false, null) : null)   // (a flight timed by PresentMon: its frames checked as a deck spin's are)
                ?? (FromTitle ? null : RunQuality.Focus((facts.TimedSeenS ?? 0) - (facts.InFrontS ?? 0), Ms, facts.ScreenHz, lines.Skip(1), timing.WarmUp));   // (in the background and held at a rate not asked for)
            if (HasResult && facts.Locked) Rejection = Rejection ?? facts.NotTheSame;
            return Rejection;
        }
        public (double Median, double Worst) Numbers => FlightFrames || Route == null ? (Ms[Ms.Length / 2], Ms[Ms.Length - 1]) : (Route.Median, Route.Worst);

        // The game closed by itself, froze or got stuck before it was timed (often a crash while loading that does not come back on the
        // next try): run it once more. Not for a test that is a retry already: its build's other tests are set aside.
        public bool FailedEarly => !timing.Timed && !Has("PREPARE=1") && (Why.StartsWith("the game closed by itself") || Why.StartsWith("the game froze") || Why.StartsWith("stuck") || (Why.StartsWith("stopped after") && timing.WorldTest && watch.World == null));
        public bool IsRetry => Has("RETRY=1");
        public string Retry()
        {
            Again = RunAgain.Of(label, lines, "RETRY", 1); Why += "; run once more";
            return $"{label}: the game did not get as far as being timed: it is run once more";
        }
    }
}
