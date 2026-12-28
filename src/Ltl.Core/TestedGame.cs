// What a test needs of the game it runs and of the PC: every reading taken and everything done to either while the game is up.
// MeasureLoop plays a test with these and nothing else, so a check can play a whole test second by second with made-up
// or recorded readings. On a real PC: Runner.RealGame (RunnerMeasure.cs).
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    interface ITestedGame
    {
        // The time and the person's buttons
        double Secs { get; }                  // since the game was started, on a clock that only goes forward
        void Wait(int ms);                    // throws StopRunner when the Lab closes
        bool Skipped { get; }
        void Say(string text);                // a line of the run's events
        void Trouble(string text);            // a line of the Lab's error log
        void Progress(string phase, double percent);

        // The game's program and its window (IntPtr.Zero: none)
        bool Alive();
        bool StartedAnew(bool follow);        // it ended because it started itself once more (StartedAnew.cs). follow: from now on the new one is the game
        void Kill();
        IntPtr Window();
        int Height(IntPtr window);            // of its picture, in pixels; 0: not told
        string Title(IntPtr window);
        void Read(GameWatch watch, IntPtr window, double secs, bool light);   // one reading goes into the watch
        MemoryReading Memory();               // null: not told
        ShaderReading Shaders();
        string ShaderFolders { get; }         // the caches watched for that
        CompileProgress.View MakingShaders(bool follow);   // how far the game itself is with making them; null: it is not making many. follow false: no longer looked at
        List<string> Log();                   // the first of what the game wrote
        bool DrawnByAnother => false;         // its frames come from another program its own one started, though that window counts as its own
        string SecondProgram();               // the game turned out to be another program its own one started: followed from now on, and its name; else null
        double CardMb { get; }                // the graphics card's memory; 0: not known
        string NoRoom();                      // a disk is nearly full: why the test must end; else null

        // The keyboard, the screen
        uint InputTick();                     // changes when a person uses the keyboard or mouse
        bool InFront();
        bool Covered();                       // another window lies over the game's
        string ShownOn();                     // null: not told
        void Press(IntPtr window, bool space);
        bool ByItself { get; }                // it passes its start screens without a key (OwnWayIn)
        void KeepInView(IntPtr window, bool onTop);   // the PC kept awake, the person's window given the keyboard back (once), the game kept visible

        // Pictures, by the name in the file's: "deck", "end", "stuck", or the second
        void Picture(string name);
        bool Picture(GameWatch watch, int second);    // taken, and shown to the watch
        bool ShowsDeck(int second);
        List<double> Details(int from);       // how much there is to see in each picture from that second on (PictureDetail)
        void DropPictures(IEnumerable<int> seconds);

        // The camera flight; null when the test flies none
        Runner.RouteProgress Flight();
        long FlightEnd();                     // the clock's count at its end; 0: not told
        long LastFrame();                     // the count of the last frame timed so far; 0: none
        string CutToFlight(out double flown, out string readingsNotCut);   // null: done

        // The frame timer and the readings that go with it
        string StartTiming(int seconds, bool flight);         // "ok", or why it could not start
        void StartReadings(int seconds, int from, bool flight);   // the PC's, the card's, the threads' and the build's own; from: the test's second
        void WaitsAgain(int seconds, int start);              // what the threads wait for, from this start of the flight (its 1st, 2nd, ...)
        void EndReadings();                                   // told to stop
        string ReadingsDone(int seconds);                     // all stopped and written; the other programs that used the CPU meanwhile
        string EndTiming();                                   // before its time is up
        bool TimingDone();
        string TimingSaid();                                  // its last word: "done", why not, or "" when it never came
        FrameTimes Frames();
        void DropFrames();
        double CardHeldMb();                                  // the middle of what the card held while timed; -1: not known

        // What the run leaves behind
        void Keep(string file, IEnumerable<string> lines);    // <run>-<file>
        void Crashed(GameSample last, double memoryPct, bool ended);   // its crash record (ended: with the exit code)
        bool HasCrashRecord { get; }
        bool CardLost();
        void Problem(string step, string what);
        void Again(RunAgain again);
        void SetAside(string why);
        void PauseQueue();                                    // the timer saw no frames: the next tests would not be timed either
        void WatchingOver(GameWatch watch, IEnumerable<string> rows);
        void AfterTiming(int timedFrom);                      // what is recorded once the timing is over
        void Cancel();                                        // skipped: the captures are ended
        void Finish();                                        // the game closed, the captures saved
        void ToolsUsed();                                     // written down: what the run really had
        string DriverHurt();                                  // the graphics driver says it is damaged; null: it does not
        string[] ToolLines();
        Dictionary<string, object> Stats();                   // the frame statistics of the timer's file; null: too few frames
        string NotTheSame();                                  // a locked test that was not as in every other run after all: why; else null (LockedTest.cs)
        string Unproven();                                    // a locked test that is over and whose log doesn't show that it was: why; else null
        IEnumerable<string> NotHeld();                        // what was not held in it all the same
        string MotionBlur();                                  // on or off while it was timed, as the game itself says; null: it does not
        string GeneratedFrames();                             // frame generation was on: how it is known; else null
        string CacheWords();
        string TimeOfDay { get; }
        string Took { get; }
        string ToolSet();
    }

    sealed class MemoryReading { public double GameMb, GameInRamMb, UsedMb, LimitMb, FreeMb; public double? Stall; }

    // The shader caches: watched at all, seconds since one changed (null: not since the test began), files changed so far.
    struct ShaderReading { public bool Watching; public double? Quiet; public long Changes; }

    // The timed frames in the order they came: each frame's length (ms), and when it began (seconds from the timing's start; a flight's, from
    // the flight's). At is empty where the timer's file does not tell that.
    sealed class FrameTimes
    {
        public double[] Ms = new double[0], At = new double[0];
        internal static FrameTimes Of(PmTable t)
        {
            if (t == null) return new FrameTimes(); var ms = Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).ToArray(); var at = new List<double>();
            // (a start that is missing or makes no sense, PmTable.Exact: one frame after the start before it)
            if (t.Has("CPUStartTimeInMs")) for (int i = 0; i < ms.Length; i++) at.Add(t.N(i, "CPUStartTimeInMs") is double s && s >= 0 && s <= 1e11 ? s / 1000 : i == 0 ? 0 : at[i - 1] + Math.Max(0, ms[i - 1]) / 1000);
            return new FrameTimes { Ms = ms.Where(v => v > 0).ToArray(), At = at.ToArray() };
        }
    }

    // A test put in the queue once more, under its own name: REDO (it was timed and does not count) or RETRY (it never got that far).
    sealed class RunAgain
    {
        public string File; public List<string> Lines;
        // Whether these are the lines of such a second try: the first one was timed and does not count.
        internal static bool Is(IEnumerable<string> lines) => lines.Any(l => l.StartsWith("REDO=", StringComparison.Ordinal));
        internal static RunAgain Of(string label, IEnumerable<string> lines, string key, int time) => new RunAgain
        {
            File = $"a-{key.ToLowerInvariant()}-{label}.txt",   // (RunRecovery.QueuedAgain knows them by these names)
            Lines = lines.Where(l => !l.StartsWith(key + "=", StringComparison.Ordinal) && !l.StartsWith("FETCH=", StringComparison.Ordinal)).Select(l => l == "LAUNCHER=capture" ? "LAUNCHER=1" : l).Append(key + "=" + time).ToList()
        };
    }
}
