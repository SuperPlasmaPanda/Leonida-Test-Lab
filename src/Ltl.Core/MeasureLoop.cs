// One test from the moment its game runs to its result, second by second: the readings are taken (ITestedGame), handed to the parts that
// watch (RunWatching), time (RunTiming) and judge (RunJudging), and what those decide is done. Everything that touches the PC is ITestedGame's.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    sealed class MeasureLoop
    {
        readonly ITestedGame game; readonly RunFacts facts; readonly string label, tools; readonly List<string> lines;
        readonly RunWatching watch; readonly RunTiming timing; readonly RunJudging judge;
        readonly bool presses, onTop, padOnly; readonly int pressFrom; readonly HashSet<int> pictures = new HashSet<int>();
        internal const int Unaided = 120;   // (s: a game that passes its start screens by itself and isn't in its world by then gets keys after all)
        Runner.RouteProgress flight;   // (a camera flight's, as last read; null: none)

        // facts: the run so far (its label, its lines), filled in here. tools: the set of capture tools it runs with ("": none).
        public MeasureLoop(ITestedGame game, RunFacts facts, bool flight, int pressFrom, string tools)
        {
            this.game = game; this.facts = facts; label = facts.Label; lines = facts.Lines.ToList(); this.pressFrom = pressFrom; this.tools = tools;
            presses = !Has("PRESS=0"); onTop = !Has("ONTOP=0"); padOnly = Engine.OfExe(facts.Exe)?.PressPad == true;
            timing = new RunTiming(label, lines, flight);
            watch = new RunWatching(label, new GameWatch());
            judge = new RunJudging(label, lines, timing, watch);
        }
        bool Has(string line) => lines.Contains(line);
        void Say(string text) { if (text != null) game.Say(text); }
        void QueueAgain() { if (judge.TakeAgain() is RunAgain again) game.Again(again); }
        void SaveRows() => game.Keep("state.csv", watch.Rows);

        public RunFacts Play()
        {
            if (presses) Say($"{label}: where the game does not pass its start screens by itself, the Test Lab presses Enter in its window (PRESS=0 turns this off)");
            Say($"{label}: shaders being made are told from writes in " + (game.Shaders().Watching ? game.ShaderFolders : "no folder (none to watch): the game's CPU and disk writes are used"));
            try { do game.Wait(1000); while (Second(game.Secs)); }
            finally { game.MakingShaders(false); game.WatchingOver(watch.Game, watch.Rows); }
            Finish();
            return facts;
        }

        // One second of the test. false: it is over (judge.Why says how).
        bool Second(double secs)
        {
            if (watch.ReadingDue(secs) && !Reading(secs)) return false;
            if (timing.WarmUp && secs >= shadersAt) { shadersAt = secs + 2; making = game.MakingShaders(!InPlace); }
            if (game.Skipped) game.Kill();   // (pressed just as the game was started: Skip had none to close)
            if (!game.Alive())
            {
                // (a build that started itself anew. On the Lab's way past the start screens: run again, with keys, which such a build takes without
                //  that (OwnWayIn), so every run of it starts alike. With keys too: the new one is the game from now on)
                bool anew = !game.Skipped && !timing.Timed && game.StartedAnew(!game.ByItself && follows < 3);
                if (!anew || game.ByItself || follows++ >= 3) { Closed(secs, anew); return false; }
                Say($"{label}: the build started itself anew after {(int)secs} s: the new one is followed"); return true;
            }
            if (timing.Flight) { if (!Fly(secs)) return false; }
            else if (making != null) Making();
            else if (!timing.WorldTest || timing.Timed) { var p = timing.Progress(secs, watch.Deck != null); game.Progress(p.Phase, p.Percent); }

            var window = game.Window();
            Notes(secs, window);
            if (timing.Running(secs)) Person(secs);
            // A build whose program is a launcher (AnyXboxX builds and starts a VIctory of its own): the game is then
            // another process, and that one is followed instead.
            if (!timing.Timed && secs >= 6 && (window == IntPtr.Zero || game.DrawnByAnother) && FollowSecond()) window = game.Window();
            if (timing.Running(secs)) watch.TitleTime(game.Title(window));
            bool before = watch.Deck == null && watch.World == null && !timing.Timed;   // (not in its world yet)
            if (before && watch.Opening(game.Height(window))) timing.NotOpen(secs);
            bool held = before && presses && watch.PressHeld(game.Height(window), padOnly);
            if (held) { if (heldAt < 0) Say($"{label}: the game draws nothing yet, only the build's own first window is up or its shaders are being made: no key is pressed until that is over"); heldAt = secs; }
            if (before && presses && !held && !(game.ByItself && secs - Math.Max(0, heldAt) < Unaided) && flight?.Started != true && watch.PressDue(secs, pressFrom, out var space, out var first))
            {
                game.Press(window, space); Say(first);
            }
            if (before && !Has("PREPARE=1") && Stuck(secs, window)) return false;
            game.KeepInView(window, onTop && (int)secs % 10 == 0);
            Pictures(secs);
            if (timing.WorldTest && !timing.Timed && making == null) { var p = timing.WorldProgress(secs, watch); game.Progress(p.Phase, p.Percent); }

            if (!timing.Timed)
            {
                bool now = timing.StartsNow(secs, watch, game.Shaders(), out var why); Say(why);
                if (now && !StartTiming()) return false;
            }
            if (timing.Timed && !timing.Flight && watch.Touched != null) { StopTiming(); return false; }
            if (timing.Timed) { if (!timing.Over(secs, !timing.Flight && game.TimingDone())) return true; ReadTiming(); Scene(); return false; }
            var stopped = timing.PastLimit(secs, game.Shaders(), watch.Game.State, out var on); Say(on);
            if (stopped == null) return true;
            judge.Why = stopped; game.Picture("end"); return false;
        }

        // A warm-up whose game still makes its shaders, before its world or deck: how far it is, as while they were prepared.
        CompileProgress.View making; double shadersAt, heldAt = -1; int follows;
        bool InPlace => watch.World != null || watch.Deck != null || timing.Timed;
        void Making() => game.Progress($"The game is making shaders: {CompileProgress.Line(making)}", 10 + 75 * Math.Max(0, making.At.Percent) / 100);

        // ---- watching ----
        bool Reading(double secs)
        {
            var window = game.Window(); game.Read(watch.Game, window, secs, timing.Timed); watch.Read(game.Shaders().Changes);   // (light while timed: see GameWatch.Take)
            // (a game, or a warm-up, making so many shaders that a disk is nearly full: stopped before it fills it)
            if (game.NoRoom() is string full) { judge.Why = "stopped: " + full; Say($"{label}: {judge.Why}"); game.Picture("end"); return false; }
            Say(watch.CardFull(game.CardMb));
            // (a deck run watches for the world too: when its pictures never match the deck's, at another size, window
            //  mode or lighting, or with the camera already turning, it is timed from the world instead of a fixed time)
            if ((timing.WorldTest || timing.DeckTest) && !timing.Timed && watch.World == null) Say(watch.LookForWorld(secs, game.Title(window), timing.DeckTest, timing.WorldWait));
            Say(watch.State(secs, out var save)); if (save) SaveRows();
            return true;
        }
        void Notes(double secs, IntPtr window)
        {
            if (watch.LogDue(secs, timing.Timed))
                try
                {
                    var log = game.Log(); var settings = watch.Settings(log, out var keep);
                    if (keep != null) game.Keep("started-with.txt", keep);
                    Say(settings); Say(watch.Generated(log));
                }
                catch (Exception ex) { game.Trouble($"{label}: could not read its settings from its log: {ex.Message}"); watch.LogUnreadable(); }
            if (watch.MemoryDue(secs)) Say(watch.Memory(secs, game.Memory()));
            watch.Title(secs, window != IntPtr.Zero, game.Title(window), timing.Timed, timing.Running(secs));
        }
        void Person(double secs)
        {
            bool front = game.InFront(); Say(watch.Input(secs, game.InputTick(), front, follows: !(timing.Flight && facts.Locked)));
            if (facts.ShownOn == null && (facts.ShownOn = game.ShownOn()) != null)
            {
                Say($"{label}: shown on {facts.ShownOn}");
                if (facts.AskedScreen is { Length: > 0 } asked && !facts.ShownOn.StartsWith(asked + ",")) Say($"{label}: that is not {asked}, the screen the game was asked to open on: its fps may differ from runs shown there");
            }
            if (timing.Flight && flight?.Flying != true) watch.NoFocus();   // (before and between a flight's parts no frame counts)
            else watch.Focus(secs, front, !front && game.Covered(), facts);
        }
        void Pictures(double secs)
        {
            int at = timing.PictureAt(secs, watch); if (at < 10 || !pictures.Add(at) || !game.Picture(watch.Game, at)) return;
            if (timing.DeckTest && watch.Deck == null && !timing.Timed && game.ShowsDeck(at)) Say(watch.DeckSeen(secs));
        }
        bool Stuck(double secs, IntPtr window)
        {
            var why = watch.Stuck(secs, window != IntPtr.Zero, presses, out var say); Say(say); if (why == null) return false;
            game.Picture("stuck"); SaveRows(); if (RunWatching.Froze(why)) game.Crashed(watch.Game.Last, watch.MemoryPct, false);
            game.Kill(); judge.Why = why; game.Problem(RunWatching.Froze(why) ? "run froze" : "run stuck on a menu", why);
            Say($"{label}: {why}; the game is closed"); return true;
        }
        void Closed(double secs, bool anew)
        {
            SaveRows(); if (!game.Skipped && !anew) game.Crashed(watch.Game.Last, watch.MemoryPct, true);
            judge.Why = game.Skipped ? "skipped" : $"the game closed by itself after {(int)secs} s" + (anew ? ", to start itself anew: its next start gets key presses through the start screens" : watch.OutOfMemory);
        }

        bool FollowSecond()
        {
            if (game.SecondProgram() is not string second) return false;
            Say($"{label}: the game runs as a second process ({second}.exe) started by the build's own program; that one is timed"); return true;
        }

        // ---- timing ----
        bool StartTiming()
        {
            // (a flight may be in its world before that program has been looked for: the timer is in the one that draws)
            if (game.DrawnByAnother) FollowSecond();
            if (timing.DeckTest) game.Picture("deck");
            watch.InputFrom(game.InputTick());
            var answer = game.StartTiming(timing.Seconds, timing.Flight);
            if (!answer.StartsWith("ok")) { judge.Why = "not timed: " + answer; Say($"{label}: {judge.Why}"); return false; }
            timing.Began(game.Secs); facts.ExternalAt = timing.From.ToString();
            facts.Measurement.Trigger = timing.Trigger(watch.Deck != null); facts.Measurement.Seconds = timing.Seconds;
            game.StartReadings(timing.Seconds, timing.From, timing.Flight);
            return true;
        }
        // (a person's hand on the game: this timing counts for nothing whatever comes, so its rest is not waited for)
        void StopTiming()
        {
            var ended = game.EndTiming(); if (!ended.StartsWith("ok")) Say($"{label}: {FrameTimer.Name} could not be stopped ({ended})");
            for (double from = game.Secs; !game.TimingDone() && game.Secs < from + 30 && game.Alive();) game.Wait(250);
            ReadTiming();
        }
        void ReadTiming()
        {
            facts.Background = game.ReadingsDone(timing.Flight || watch.Touched != null ? Math.Max(1, (int)(game.Secs - timing.Start)) : timing.Seconds);
            if (!timing.Flight) Say(watch.Input(timing.End, game.InputTick(), game.InFront()));   // (the last second of the timing. A flight is over already: whoever moves the mouse then has not touched it)
            game.Picture("end");
            judge.Timed(tools, game.TimingSaid());
            bool sawFrames = timing.Flight && game.LastFrame() > 0;
            if (judge.NoFlight) { judge.Rejection = null; game.DropFrames(); }
            else if (timing.Flight)
            {
                // (PresentMon's capture is cut to the zones' own frames; the flight's own length is what was timed)
                var cut = game.CutToFlight(out var flown, out var kept);
                if (cut != null) { Say(judge.NotCut(cut)); game.DropFrames(); }
                else
                {
                    Say($"{label}: {FrameTimer.Name}'s capture cut to the flight's own {flown:0.0} s"); timing.Flown = flown; timing.Seconds = (int)Math.Round(flown); facts.Measurement.Seconds = timing.Seconds;
                    if (kept != null) Say($"{label}: the PC's and the card's readings could not be cut to the flight: {kept}");
                }
            }
            var said = judge.Frames(game.Frames(), out var titleUsed, out var noFrames); QueueAgain();
            if (titleUsed) game.Keep("caption.csv", new[] { "ms_per_frame_from_window_title" }.Concat(watch.TitleMs.Select(v => v.ToString(U.Inv))));
            Say(said);
            if (noFrames && !sawFrames && (titleUsed || !game.CardLost())) game.PauseQueue();   // (a crash of this game says nothing of the next one, nor does a flight whose frames were seen and could not be cut)
            if (judge.MaybeMenu) Say(judge.Menu(game.CardHeldMb()));
        }
        void Scene()
        {
            var compiled = judge.Compiled(); QueueAgain(); Say(compiled);
            if (judge.PictureCounts) Say(judge.Broken(game.Details(timing.From)));
        }

        // ---- a camera flight: one second of it. false: the test is over ----
        bool Fly(double secs)
        {
            flight = game.Flight();
            if (timing.FlightStartsNow(flight) && !StartTiming()) return false;
            if (flight.InWorld) watch.WorldByRoute(secs);
            if (timing.FlightBegins(flight)) game.WaitsAgain(timing.Seconds, flight.Tries);
            timing.Flying(secs, flight.Flying);
            if (timing.Timed && flight.Finished == null && watch.Touched != null) flight.Finished = "bench route: STOPPED: the game's window had a person's keyboard or mouse";
            if (facts.Locked && flight.Finished == null && game.NotTheSame() is string not) flight.Finished = "bench route: STOPPED: " + not;
            if (flight.Finished != null) { Flown(secs); return false; }
            if (NeverStarted(secs)) return false;
            if (timing.FlightLost(secs)) { Say(judge.FlightLost(secs)); game.Picture("end"); return false; }
            if (making != null) Making(); else { var (phase, percent) = flight.Told(secs); game.Progress(phase, percent); }
            return true;
        }
        // The add-on is in the game but never found the game's code: no flight will come, and the game stands in its world until somebody stops it
        // (Tequila 0.8.1 through its starter, 29 Dec 2026: 11 minutes on the deck). Not while shaders are made: a game's code can come after them.
        internal const int NoFlightAfter = 600;
        bool NeverStarted(double secs)
        {
            if (timing.Timed || !flight.HostUp || flight.Known || flight.Started || flight.InWorld || secs < NoFlightAfter) return false;
            var shaders = game.Shaders(); if (shaders.Watching ? shaders.Quiet < 300 : secs < 2 * NoFlightAfter) return false;
            game.Picture("stuck"); SaveRows(); game.Kill();
            judge.Why = $"the camera flight never started: the Lab's add-on is in the game but doesn't know this version of it ({(int)secs} s)"; game.Problem("flight never started", judge.Why);
            Say($"{label}: {judge.Why}; the game is closed"); return true;
        }
        void Flown(double secs)
        {
            judge.FlightSaid(flight.Result, flight.Finished);
            if (timing.Timed)
            {
                // (the timing ends with the route: PresentMon's session is stopped, so its file ends now, and the
                //  PC's, card's, threads' and hook readings stop with it; the game is not left on the route's last view)
                game.Progress("Timed: finishing the recording", 96);
                game.EndReadings();
                // (PresentMon tells a frame once it has been shown, a few frames after it started: the session is
                //  stopped once a frame that started after the flight's end is in its file, so none of the flight's own is lost)
                long end = game.FlightEnd();
                for (int w = 0; w < 40 && end > 0 && game.LastFrame() <= end && game.Alive(); w++) game.Wait(250);
                var ended = game.EndTiming();
                if (!ended.StartsWith("ok")) Say($"{label}: {FrameTimer.Name} could not be stopped at the end of the flight ({ended}): its capture runs its full {timing.Seconds} s");
                while (!game.TimingDone() && game.Secs < timing.End + 30 && game.Alive()) game.Wait(250);
                var flew = judge.Why;   // (the route's last line, or that it makes no sense)
                ReadTiming();
                RunJudging.FlightOutcome(flew, watch.Touched != null, ref judge.Route, ref judge.Ms, ref judge.Why);
            }
            else { game.Picture("end"); timing.Began(secs); }
            var refused = judge.CompiledInFlight() ?? (facts.Pictures ? null : judge.FramesLost()) ?? judge.CameraStood() ?? (facts.Locked ? judge.NotTheSame(game.NotTheSame()) : null); QueueAgain(); Say(refused);
        }

        // ---- the result ----
        void Finish()
        {
            { var went = GameWatch.Summary(watch.Rows); if (went != null) Say($"{label}: how it went: {went}"); }
            bool skipped = game.Skipped;
            if (!skipped && !game.HasCrashRecord && (judge.Ms == null || judge.Ms.Length == 0) && game.CardLost()) { Say(judge.CardLost()); game.Crashed(watch.Game.Last, watch.MemoryPct, false); }
            if (skipped) { game.Cancel(); judge.Skipped(); }
            else { game.AfterTiming(timing.From); game.Finish(); }
            game.ToolsUsed();
            Say(game.DriverHurt() is string hurt ? $"{label}: {hurt}" : null);
            Result();
            // The loading pictures of a timed run go (the deck, the timed ones and the end are kept).
            if (timing.Timed) game.DropPictures(pictures.Where(t => t < timing.From));
            if (watch.MemoryRows.Count > 1) game.Keep("memory.csv", watch.MemoryRows);
            facts.Stage = judge.Route != null ? "route completed" : watch.Stage; facts.StageTimes = watch.StageTimes; facts.Memory = watch.MemoryWords ?? facts.Memory;
            facts.Cache = game.CacheWords() ?? facts.Cache;
            if (judge.FailedEarly && judge.IsRetry) game.SetAside(judge.Why);
            if (judge.FailedEarly && !judge.IsRetry) { var again = judge.Retry(); QueueAgain(); Say(again); }
            facts.Result = $"done ({judge.Why}, {game.Took} in all)";
        }
        // Counted or not, and its numbers.
        void Result()
        {
            facts.Eligible = false; facts.Method = timing.Flight && !(facts.Locked && judge.FlightFrames) ? "RouteBench" : judge.FromTitle ? "Window title" : FrameTimer.Name;
            // (a flight with PresentMon's capture cut to it is measured as a deck spin is; RouteBench's own numbers are kept
            //  beside them in run.json as route_bench. Without the capture, RouteBench's numbers as before)
            facts.FrameStats = timing.Flight && !judge.FlightFrames ? judge.Route?.Stats()
                : judge.FromTitle && judge.HasResult ? new Dictionary<string, object> { ["fps_median"] = Math.Round(1000 / judge.Numbers.Median, 2) } : game.Stats();
            facts.ToolLines = game.ToolLines();
            // (motion blur: what the game says; a build that says nothing is taken at what the test asked for, and keeps its run)
            var blur = game.MotionBlur(); facts.Blur = blur ?? TestBlur.Asked(facts.Lines) ?? "off"; facts.BlurSeen = blur != null; if (facts.Measurement != null) facts.Measurement.Blur = facts.Blur;
            if (blur == "on" && TestBlur.Asked(facts.Lines) != "on") Say($"{label}: motion blur was on, though the test turned it off: this build doesn't follow it");
            facts.NotTheSame = facts.Locked ? game.NotTheSame() ?? (judge.HasResult ? game.Unproven() : null) ?? TestBlur.StayedOn(facts.Lines, blur) : null; facts.Rejection = judge.Refused(facts);
            if (facts.Locked) foreach (var not in game.NotHeld()) Say($"{label}: {not}: this run may differ a little from the others");
            if (facts.Rejection != null && judge.HasResult) { judge.Why = "not counted: " + facts.Rejection; Say($"{label}: {judge.Why}"); }
            else if (judge.HasResult)
            {
                var (median, worst) = judge.Numbers;
                // (generated frames are not a result: the run is kept, on a list of its own, and says why)
                var made = game.GeneratedFrames(); if (made != null) { judge.Why += "; frame generation was on: not counted"; Say($"{label}: frame generation was on ({made}). The run is not counted among real results. build_settings_study shows how this build sets it"); RunTools.ResetCache(); }
                facts.Eligible = made == null && Report.RunName(label) != "warm" && !Has("VIDEO=1") && facts.FrameStats != null;
                if (made != null) facts.Rejection = "frame generation was on";
                if (Json.N(facts.FrameStats, "average_of_places") != null) median = 1000 / Json.N(facts.FrameStats, "fps_median").Value;
                facts.SummaryRow = $"{label},{game.TimeOfDay},0,{U.F(Math.Round(1000 / median, 1), "0.#")},{U.F(Math.Round(median, 1), "0.#")},{U.F(Math.Round(worst, 1), "0.#")},,,,,,{judge.Why.Replace(',', ';')}";
            }
            facts.ToolSet = game.ToolSet();   // (last: any frame generation marker is written by now)
        }
    }
}
