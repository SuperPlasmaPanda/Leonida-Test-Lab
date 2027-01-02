// What state the game under test is in, told from the readings handed to it: in its world, on the deck, stuck, frozen, how far
// it got, its memory, a person's hand on it, whose window was in front. Nothing here looks at the PC by itself, so a whole test can be played with made-up readings.
// (What the readings of one moment mean, menu, compiling or in game: GameWatch.)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class RunWatching
    {
        readonly string label;
        public readonly GameWatch Game;
        public double? World, Deck;   // (the second each was told)
        public RunWatching(string label, GameWatch game) { this.label = label; Game = game; }

        // ---- the readings, every 2 s ----
        int readAt = -2, same; string last = "starting", told = "starting"; bool cardFull;
        public readonly List<string> Rows = new List<string> { GameWatch.Header };   // (<run>-state.csv)
        public bool ReadingDue(double secs) { if ((int)secs - readAt < 2) return false; readAt = (int)secs; return true; }
        public void Read(long cacheChanges) => Rows.Add(Game.Row(Game.Last, cacheChanges));
        public string CardFull(double cardMb)
        {
            if (cardFull || !GameWatch.CardNearlyFull(Game.Last?.Vram ?? 0, cardMb)) return null; cardFull = true;
            return $"{label}: the game holds {Game.Last.Vram / 1024:0.0} GB of the card's {cardMb / 1024:0.0} GB of video memory: nearly full. It gets slower from here" + (Os.Name == "Linux" ? ", and some of NVIDIA's Linux drivers (620) stop the whole desktop when it is full" : "") + ". Lower textures or resolution help";
        }
        public string LookForWorld(double secs, string title, bool deckTest, int worldWait)
        {
            var draws = Regex.Match(title ?? "", @"(\d+)\s*draws/frame");   // (a bonus sign, for builds whose window title has it)
            Game.CheckWorld(draws.Success, draws.Success && int.Parse(draws.Groups[1].Value) >= 1000);
            if (Game.WorldAt == null) return null; World = secs;
            return $"{label}: in the world at {(int)secs} s ({Game.WorldWhy}); timing " + (deckTest ? "5 s after the deck is recognised, else " : "") + $"when nothing is being compiled any more, {Math.Min(worldWait, 30)} s at the earliest";
        }
        // (the route says when its world is shown: the watch is told, so its states and "how it went" are the
        //  world's; a camera that flies a fixed path never shows the signs the watch looks for itself)
        public void WorldByRoute(double secs) { if (Game.WorldAt != null) return; Game.WorldAt = secs; Game.WorldWhy = "the route benchmark showed its world"; World = secs; }
        // Its state is told when it changed (after three readings in a row; closed: at once). save: the rows are to be written now.
        public string State(double secs, out bool save)
        {
            same = Game.State == last ? same + 1 : 1; last = Game.State;
            if (Game.State != told && (same >= 3 || Game.State == "closed")) { told = Game.State; save = true; return $"{label}: the game is {told} ({(int)secs} s)"; }
            save = Rows.Count % 15 == 0; return null;
        }

        // ---- the deck, in the pictures ----
        public string DeckSeen(double secs) { Deck = secs; return $"{label}: on the deck at {(int)secs} s; timing in 5 s"; }

        // ---- what the build says it started with ----
        // Once, as soon as its log has it; and frame generation at work, the moment the log shows it.
        bool settings, generated; int logAt = -5;
        public bool LogDue(double secs, bool timed) { if ((int)secs - logAt < 5 || (settings && generated) || timed) return false; logAt = (int)secs; return true; }
        public void LogUnreadable() => logAt = int.MaxValue - 10;
        // keep: the lines of <run>-started-with.txt.
        public string Settings(IList<string> log, out List<string> keep)
        {
            keep = null; if (settings || !(StartedWith.Read(log) is { Count: > 0 } said)) return null;
            settings = true; keep = said.Select(x => $"{x.Key}={x.Value} ({x.From})").ToList(); var words = StartedWith.Words(said);
            return $"{label}: the build says it started with {(words == "" ? "its default picture settings" : words)}";
        }
        public string Generated(IList<string> log)
        {
            if (generated || !(FrameGen.FromLog(log) is string on)) return null; generated = true;
            return $"{label}: frame generation is ON in this game ({on}): a result with generated frames is not counted";
        }

        // ---- memory through the whole run, every 5 s ----
        // "Committed" is memory the system has promised to programs (RAM plus the page file); when it reaches its limit, programs are closed. One warning at 90% of the limit.
        public readonly List<string> MemoryRows = new List<string> { "time_s,game_committed_mb,game_in_ram_mb,windows_committed_mb,windows_commit_limit_mb,ram_free_mb,memory_stall_pct" };   // (the last: Linux only, see MemoryStall)
        double gamePeak, usedPeak, limitMb; int memoryAt = -5; bool memoryTold; readonly Queue<double> recent = new Queue<double>();
        public double MemoryPct { get; private set; }   // (the highest of the last half minute: the sample after a game has died is already low again)
        public bool MemoryDue(double secs) { if ((int)secs - memoryAt < 5) return false; memoryAt = (int)secs; return true; }
        public string Memory(double secs, MemoryReading m)
        {
            if (m == null) return null;
            MemoryRows.Add($"{(int)secs},{m.GameMb:0},{m.GameInRamMb:0},{m.UsedMb:0},{m.LimitMb:0},{m.FreeMb:0},{(m.Stall is double st ? st.ToString("0.##", U.Inv) : "")}");
            gamePeak = Math.Max(gamePeak, m.GameMb); usedPeak = Math.Max(usedPeak, m.UsedMb); limitMb = m.LimitMb;
            recent.Enqueue(m.LimitMb > 0 ? 100 * m.UsedMb / m.LimitMb : 0); while (recent.Count > 6) recent.Dequeue(); MemoryPct = recent.Max();
            if (memoryTold || MemoryPct < 90) return null; memoryTold = true;
            return $"{label}: {Os.Name} is nearly out of memory at {(int)secs} s: {m.UsedMb / 1024:0.0} of {m.LimitMb / 1024:0.0} GB committed (the game holds {m.GameMb / 1024:0.0} GB). A bigger {Words.PageFile} gives more room";
        }
        public string OutOfMemory => MemoryPct >= 90 ? $" ({Os.Name} was nearly out of memory: {usedPeak / 1024:0.0} of {limitMb / 1024:0.0} GB committed)" : "";
        public string MemoryWords => MemoryRows.Count <= 1 ? null : $"game {gamePeak / 1024:0.0} GB committed at most; {Os.Name} {usedPeak / 1024:0.0} of {limitMb / 1024:0.0} GB committed at most ({(limitMb > 0 ? 100 * usedPeak / limitMb : 0):0}%)";

        // ---- how far it got: started -> window -> drawing -> in the world -> on the deck -> timed ----
        int stage; double mostDraws; readonly double[] stageAt = new double[6];
        public readonly List<double> Draws = new List<double>();   // (while timed, from a title that has them)
        public readonly List<double> TitleMs = new List<double>();
        public void Title(double secs, bool window, string title, bool timed, bool timing)
        {
            var dm = Regex.Match(title, @"(\d+)\s*draws/frame"); double dv = 0;
            if (dm.Success && double.TryParse(dm.Groups[1].Value, out dv)) { mostDraws = Math.Max(mostDraws, dv); if (timing) Draws.Add(dv); }
            int st = window ? 1 : 0; if (dm.Success && dv > 0 || Regex.IsMatch(title, @"\d\s*fps")) st = 2; if (mostDraws >= 1000 || World != null) st = 3; if (Deck != null) st = 4; if (timed && Deck != null) st = 5;
            for (int i = stage + 1; i <= st; i++) stageAt[i] = secs;
            stage = Math.Max(stage, st);
        }
        // The game's own "N ms/frame" in its window title, once a second while timed: used only when the frame timer
        // sees no frames (it sees none while the PC is locked or its screen is off).
        public void TitleTime(string title)
        {
            var m = Regex.Match(title, @"([\d.]+)\s*ms/frame"); if (m.Success && U.TryD(m.Groups[1].Value, out var ms) && ms > 0) TitleMs.Add(ms);
        }
        public string Stage => new[] { "started, no window", "window opened, nothing drawn", "start screens or loading", "in the world", "on the deck", "on the deck and timed" }[stage];
        public string StageTimes => string.Join(", ", new[] { "", "window", "first picture", "in the world", "on the deck", "timing" }.Select((nm, i) => i > 0 && i <= stage ? $"{nm} at {stageAt[i]:0} s" : null).Where(x => x != null));

        // ---- a person, while timed ----
        // Was the player moved while timed? Only a person can move them: the Test Lab's own key presses stop before the
        // timing, a build's input script is the benchmark itself, and controllers are kept from the game (GUARD). A person's
        // keyboard and mouse reach the game only while its window has the keyboard. So: Windows saw a key or the mouse
        // while the game's window was in front. What the pictures show is not used: the camera turns and the player idles,
        // so a picture can fail to match the reference views of the spot with nobody touching anything (issue #1).
        // In a camera flight whose every run is the same, one key or click changes nothing (follows: false): the flight's own camera makes
        // the picture, the player stands frozen and unseen, and a menu that stops the game ends the flight by the add-on's own check. So
        // a touch is written down there, and only a person who goes on using the game ends the run.
        internal const int TouchesLeft = 5;   // (so many seconds of a run may have one)
        uint input; int touches; public double? Touched { get; private set; } public readonly List<int> Brushed = new List<int>();
        public void InputFrom(uint tick) => input = tick;
        public string Input(double secs, uint tick, bool inFront, bool follows = true)
        {
            bool used = tick != input; input = tick; if (Touched != null || !used || !inFront) return null;
            if (!follows && ++touches <= TouchesLeft)
            {
                Brushed.Add((int)secs);
                return touches > 1 ? null : $"{label}: a key, a click or the mouse reached the game's window at {(int)secs} s. This test's camera doesn't follow them, so it goes on; more than {TouchesLeft} seconds with one end it";
            }
            Touched = secs;
            return $"{label}: a person's keyboard or mouse reached the game's window at {(int)secs} s, while timed{(follows ? "" : " (again and again; a program that turns a controller into a keyboard or mouse, such as DS4Windows, does that too)")}: not counted";
        }
        // Was the game the window in front while timed? (the Test Lab gives the keyboard back to the person once the game's
        // window opens: a person using the PC leaves the game in the background, and some builds slow down there)
        double focusAt = -1;
        public void NoFocus() => focusAt = -1;
        public void Focus(double secs, bool inFront, bool covered, RunFacts facts)
        {
            double dt = focusAt < 0 ? 0 : Math.Min(5, secs - focusAt); focusAt = secs;
            facts.TimedSeenS = (facts.TimedSeenS ?? 0) + dt;
            if (inFront) facts.InFrontS = (facts.InFrontS ?? 0) + dt;
            else if (dt > 0 && covered) facts.CoveredS = (facts.CoveredS ?? 0) + dt;
        }

        // ---- the start screens, and a game that does nothing before its world ----
        // A build without key presses of its own cannot get through its own start screens: Enter is then sent to the game's window (to
        // that window only) every 2 s, for as long as the game is not in its world (compiling can take half an hour): no time window. From 8 s,
        // or later when the test says ENTERFROM (as the build's own key list does: a build pressed in its window is told the same)
        int pressedAt, presses; bool more;
        // A build's own small window before the game's (StartWindow), or one whose shaders are still being made with nothing on the card yet: a key
        // would end that. Held until the game draws, or until nothing at all has happened for a minute: then the window does wait for a key.
        // (padOnly: a build whose game takes a controller alone. A key can only reach its own small windows then, and would end what they do)
        public bool PressHeld(int height, bool padOnly = false) => Opening(height) && (padOnly || Game.QuietFor() < 60);
        // The game itself isn't open yet: only that window is up, or its shaders are still being made.
        public bool Opening(int height) => Game.Last is GameSample s && (StartWindow.Is(s.Vram, height) || s.Vram > 0 && Game.ShadersMadeBeside(20));
        public bool PressDue(double secs, int from, out bool space, out string say)
        {
            space = false; say = null; if (secs < from || (int)secs - pressedAt < 2) return false;
            pressedAt = (int)secs; space = more && presses % 2 == 1;
            if (++presses == 1) say = $"{label}: the Test Lab presses Enter in the game's window every 2 s until the game is in its world";
            return true;
        }
        // Quiet (little CPU, nothing written, a still picture) for a minute: Space is pressed as well. For 5 min: it is stuck on a menu.
        // Its window dead and no CPU for a minute: frozen. Either is closed and run once more. Answers why, null while there is nothing wrong.
        public const int GiveUp = 300;   // (quiet is strict, no CPU, disk or picture change at all, so 5 min is never a slow load)
        public string Stuck(double secs, bool window, bool presses, out string say)
        {
            double quiet = Game.QuietFor(), dead = Game.DeadFor(); say = null;
            if (quiet >= 60 && !more && presses) { more = true; say = $"{label}: the game has done nothing for a minute ({(int)secs} s): the Test Lab presses Space as well as Enter"; }
            return dead >= 60 ? $"the game froze: its window stopped answering and it used no CPU for a minute ({(int)secs} s)"
                : quiet >= GiveUp ? (window ? "stuck on a menu: " : "stuck: the game never opened a window, and ") + $"nothing loaded, compiled or moved for {GiveUp / 60} min ({(int)secs} s)" : null;
        }
        public static bool Froze(string why) => why.StartsWith("the game froze");
    }
}
