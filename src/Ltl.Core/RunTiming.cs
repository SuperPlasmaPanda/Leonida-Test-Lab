// When a test is timed: when it starts, how long it is waited for, when it is over, and when a game that never gets that far is given up.
// Decisions alone, from the second it is and what RunWatching says: no clock, no program, no file.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class RunTiming
    {
        // ---- what the test asks for ----
        readonly string label;
        public readonly bool Flight, DeckTest, WorldTest, WarmUp, Patient;
        public readonly int WorldWait = 30, FixedAt = 240, Limit;
        public int Seconds;   // (a flight's: its capture's limit, then the flight's own length)
        public double? Flown; // (a flight's own length, exactly, once its capture is cut to it)
        // EXTERNAL= as a time: "world", "world:<seconds>" or "<seconds>" (a day at most). False for anything else, "deck" too.
        public static bool StartOf(string asked, out bool world, out int? seconds)
        {
            world = false; seconds = null; var m = Regex.Match(asked ?? "", @"^(?:(world)(?::(\d+))?|(\d+))$"); if (!m.Success) return false;
            world = m.Groups[1].Success; var n = world ? m.Groups[2] : m.Groups[3]; if (!n.Success) return true;
            if (!int.TryParse(n.Value, out var s) || s > 86400) return false;
            seconds = s; return true;
        }
        public RunTiming(string label, IEnumerable<string> asked, bool flight)
        {
            this.label = label; Flight = flight; var lines = asked.ToList();
            Limit = int.TryParse(U.Key(lines, "MAXSECONDS"), out var lm) ? lm : 420;
            DeckTest = !flight; if (flight) { FixedAt = int.MaxValue; Limit = Math.Max(Limit, 1200); }
            // (TIMED=: how many seconds are timed; 30 unless the test says otherwise)
            Seconds = Report.TimedSeconds(U.Key(lines, "TIMED")); Limit += Math.Max(0, Seconds - 30);
            var ext = flight ? null : U.Key(lines, "EXTERNAL");
            bool told = StartOf(ext, out bool world, out int? secs);
            if (told && !world && secs is int at) { DeckTest = false; FixedAt = at; Limit = Math.Max(Limit, at); }   // (asked to be timed later than its limit: it was always closed before)
            // EXTERNAL=world[:N]: for any engine. The world is told by GameWatch.CheckWorld; timing starts when nothing is
            // being compiled any more, min(N, 30) s after the world at the earliest, max(N, 180) s at the latest.
            if (ext != null && ext.StartsWith("world")) { WorldTest = true; DeckTest = false; FixedAt = int.MaxValue; if (world && secs is int wait) WorldWait = wait; }
            // A warm-up is there to make the shaders: no time limit ends it while they are still being made (nativ64 1.8.6 made them
            // for far longer than the 240 s after which a run is timed without its deck, behind a black screen, 21 Dec 2026).
            WarmUp = Runner.IsWarmUp(label); Patient = lines.Contains("FROM=agent") || WarmUp;
        }

        // ---- the timing ----
        public int From = -1;                  // (the second it started, whole; -1: not yet)
        public double Start;                   // (exactly)
        public bool Unsettled, FromWorld;      // (shaders still being made; a deck test timed from the world, its deck not recognised)
        public bool Timed => From >= 0;
        public double End => Start + Seconds;
        public bool Running(double secs) => Timed && secs <= End;
        public void Began(double secs) { From = (int)secs; Start = secs; }
        public string Trigger(bool deck) => Flight ? "route" : WorldTest || FromWorld ? "world:" + WorldWait : !DeckTest ? "fixed:" + FixedAt : deck ? "deck" : "deck-timeout";

        // Does the timing start now? 5 s after the deck. In the world: when nothing is being compiled any more (30 s in the world at least, so a full
        // turn has been seen). Still writing after 3 min: timed anyway, and the result says so. Neither seen: at a fixed second, but not in the middle of a warm-up's work.
        bool warmWaits;
        // Until when the game itself wasn't open: a build that makes its shaders in a window of its own first (EngineHook, a minute and more
        // at some starts) was timed at 240 s before the game was there. The fixed second and the limit count from then on, an hour at most.
        double opened; public void NotOpen(double secs) => opened = Math.Min(secs, 3600);
        public bool StartsNow(double secs, RunWatching w, ShaderReading shaders, out string say)
        {
            say = null; if (Timed) return false; bool ready = false;
            if (w.World != null && w.Deck == null)
            {
                double inWorld = secs - w.World.Value; bool settled = w.Game.Settled(w.World.Value);
                if (inWorld >= Math.Min(WorldWait, 30) && settled) { ready = true; say = $"{label}: nothing is being compiled {(int)inWorld} s after reaching the world: timing starts"; }
                else if (inWorld >= Math.Max(WorldWait, 180)) { ready = Unsettled = true; say = $"{label}: still writing to disk {(int)inWorld} s after reaching the world ({w.Game.MedianWrite(secs - 20, secs):0.0} MB/s): timed anyway"; }
            }
            bool late = secs >= FixedAt + (DeckTest ? opened : 0) && w.World == null;
            if (late && WarmUp && Runner.StillMaking(shaders.Watching, shaders.Quiet, w.Game.State))
            {
                late = false;
                if (!warmWaits) { warmWaits = true; say = $"{label}: no deck or world after {(int)secs} s, but the game is still making shaders: the warm-up goes on until it has made none for a minute"; }
            }
            if (!late && !ready && !(w.Deck != null && secs >= w.Deck + 5)) return false;
            FromWorld = DeckTest && w.Deck == null && ready; return true;
        }
        // Is it over? (a flight's timing is read when the route has finished)
        public bool Over(double secs, bool done) => Timed && !Flight && (done || secs > End + 30);

        // ---- the time limit ----
        // Never in the middle of the timed seconds: that part ends by itself.
        // Queued by an agent (FROM=agent): MAXSECONDS is not a wall while the game is still working. Past it, the run goes
        // on as long as the game is making shaders and ends once it has made none for 5 min in a row (a slow first start
        // was cut at 90 min while still compiling, 12 Dec 2026). Making shaders = a file in its shader caches was written
        // in the last few seconds (CacheWatch). Not the CPU alone: a start screen stuck for good kept 1.6 threads busy
        // (LMB 0.4.1, 14 Dec 2026), as much as a slow compile. When no cache folder can be watched: GameWatch's state.
        // A warm-up is treated the same, whoever queued it. Another run queued by hand: the limit as it is. A stuck or frozen game ends either way.
        double busyAt = -1; bool limitTold;
        public string PastLimit(double secs, ShaderReading shaders, string state, out string say)
        {
            say = null; double Limit = this.Limit + (int)opened; if (secs < Limit || Timed) return null; if (!Patient) return $"stopped after {Limit} s";
            if (shaders.Watching) { if (shaders.Quiet != null) busyAt = Math.Max(busyAt, secs - shaders.Quiet.Value); }
            else if (state == "compiling" || state.EndsWith("still compiling")) busyAt = secs;
            if (!limitTold) { limitTold = true; say = $"{label}: past its {Limit} s limit; " + (WarmUp ? "a warm-up" : "queued by an agent") + ", so it goes on while the game is still " + (shaders.Watching ? "making shaders (files written in its shader caches)" : "compiling"); }
            return secs - Math.Max(busyAt, Limit) < 300 ? null : $"stopped after {(int)secs} s: past its {Limit} s limit and " + (shaders.Watching ? "no shader made for 5 min (its shader caches unchanged)" : "not compiling for 5 min");
        }

        // ---- a camera flight ----
        // The flight is timed like a deck spin: PresentMon (and the PC's, card's and threads' readings) from when the world is shown, for
        // the route's own length and a margin (its longest: the timing ends with the flight, and one whose picture went black is held, and flown
        // from its start, again); its capture is then cut to the zones' own frames (FlightTrim, from the clocks the route benchmark logs).
        public bool FlightStartsNow(Runner.RouteProgress flight)
        {
            if (Timed || !flight.InWorld || flight.Finished != null) return false;
            Seconds = Math.Max(60, Math.Min(600, (flight.About > 0 ? flight.About : 120) + 150)); return true;
        }
        // What the game's threads wait for is one sum, not one row a second, so a flight's cannot be cut to it afterwards as the other
        // readings are: it begins when the camera flies, not with the loading before it, and again when the flight does.
        int tries;
        public bool FlightBegins(Runner.RouteProgress flight) { if (!Timed || flight.Tries == tries) return false; tries = flight.Tries; Flights.Clear(); inFlight = false; return true; }
        // (the seconds the camera flew, part by part, for the compile check when it ends: a benchmark waits between its parts while the next
        //  place loads, which is when a game makes that place's shaders, and no frame of a wait counts)
        public readonly List<(double From, double To)> Flights = new List<(double From, double To)>(); bool inFlight;
        public void Flying(double secs, bool now)
        {
            if (now) { if (inFlight) Flights[Flights.Count - 1] = (Flights[Flights.Count - 1].From, secs); else Flights.Add((secs, secs)); }
            inFlight = now;
        }
        // (a flight that never says it ended: its capture is over, so it has no result any more, and nothing else would end the test)
        public bool FlightLost(double secs) => Timed && secs > End + 60;

        // ---- what the window shows ----
        public (string Phase, double Percent) Progress(double secs, bool deck) =>
            Timed ? ($"Timing: {(int)Math.Min(Seconds, secs - Start)} of {Seconds} s", 86 + 12 * Math.Min(1, (secs - Start) / Seconds))
                : (deck ? "On the deck: timing starts in a moment" : "Loading (about 2 min)", 10 + 75 * Math.Min(1, secs / 150));
        public (string Phase, double Percent) WorldProgress(double secs, RunWatching w) =>
            (w.World != null ? $"In the world: timing in {Math.Max(0, (int)(w.World.Value + WorldWait - secs))} s" : $"The game is {w.Game.State} (game video memory {Math.Max(0, w.Game.Last?.Vram ?? 0) / 1024:0.0} GB)", 10 + 75 * Math.Min(1, secs / 300));

        // A picture every 15 s; on the way to the deck every 5 s, in the world every 2 (the close view of the deck lasts only a few seconds
        // once the camera turns). The second of the picture due now.
        public int PictureAt(double secs, RunWatching w)
        {
            int every = DeckTest && !Timed ? (w.World != null && w.Deck == null ? 2 : 5) : 15;
            return (int)(Math.Floor(secs / every) * every);
        }
    }
}
