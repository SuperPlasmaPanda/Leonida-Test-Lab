// Work while the person is away (Settings: "Work when I'm away", off unless they turn it on). While it is on, what agents queue in the
// Lab waits until nobody has touched the mouse or keyboard for ten minutes, and no game, film or program in full screen is open (Linux: a film is a program that keeps the screen on and is heard); the
// first touch closes the test's game at once, and that test goes back in line and runs again from its start. The person's own tests, Play
// and jobs that need no quiet PC (building, copying, shaders) never wait for it. A test queued with WHEN=now does not either: for one the
// person asked for while they sit there.
// The Lab's own key presses go to the game's window as messages, and an agent presses the Lab's buttons inside the Lab (the window tool) or
// by UI Automation: Windows counts none of those as somebody at the PC. A program that moves the real mouse is taken for the person.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    // (thrown in the runner when somebody touches the PC: every step puts its own things away as when the runner stops)
    class PersonBack : StopRunner { }

    static class Away
    {
        public const string Setting = "WorkWhenAway"; public const int Minutes = 10;
        public static bool On => Lab.Get(Setting, "0") == "1" && Offered;
        // (not on every Linux desktop: where a game that keeps the screen on stops the desktop's idle clock, that would look like a person)
        internal static bool Offered { get => offered ??= Os.Windows.TellsTouch(); set => offered = value; } static bool? offered;
        // (other ones in the self-checks)
        internal static Func<uint> LastTouch = () => Os.Windows.LastTouch(); internal static Func<string> Shown = () => Os.Windows.InUse();
        internal static Func<uint> Tick = () => unchecked((uint)Environment.TickCount64);

        // Why the person counts as here, in the same words for as long as it lasts; null: they are away.
        public static string Here()
        {
            var touched = LastTouch(); if (touched == 0) return "the system does not tell when the PC was last used";
            if (unchecked(Tick() - touched) < Minutes * 60000u) return $"somebody used the PC in the last {Minutes} minutes";
            return Shown() is string open ? open : null;
        }
        // The same for the agents' programs. On Linux the desktop tells a program only what happened since it asked, so one that was just started
        // would always see somebody: it reads what the window's runner saw (Tell).
        public static string Seen()
        {
            try { var f = Lab.R("person-here.txt"); if (Os.Name == "Linux" && Agent.WindowOpen() && File.Exists(f)) return U.Read(f).Trim() is var s && s != "" ? s : null; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return Here();
        }
        static string told;
        internal static void Tell(bool on, string here)
        {
            var now = on ? here ?? "" : null; if (now == told) return; told = now; var f = Lab.R("person-here.txt");
            try { if (now == null) File.Delete(f); else U.Write(f, now); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
        // Does this test wait for that? (only an agent's)
        public static bool Waits(IEnumerable<string> lines) => On && lines != null && Agents(lines);
        static bool Agents(IEnumerable<string> lines) => lines.Contains("FROM=agent") && !lines.Contains("WHEN=now") && !lines.Contains("PREPARE=1");

        // Turned off: nothing of the agents' starts by itself then, so what they queued is set aside as with Pause (Resume brings it back).
        public static void Turn(bool on)
        {
            if (on == On) return; Lab.Set(Setting, on ? "1" : "0"); if (on) return;
            Directory.CreateDirectory(Lab.Paused);
            foreach (var f in Lab.QueueFiles(Lab.Queue).Where(f => Agents(U.Lines(f))))
                try { File.Move(f, Data.FreePath(Lab.Paused, Path.GetFileName(f))); } catch (Exception skipped) when (skipped is IOException || skipped is UnauthorizedAccessException) { Diagnostics.Skipped(skipped); }
        }
        // For the window's bar; null: nothing to say.
        public static string Said()
        {
            if (!On) return null; if (Runner.ForAway) return "Testing while you're away. Touch the mouse or keyboard and it stops.";
            int n = Lab.QueueFiles(Lab.Queue).Count(f => Waits(U.Lines(f))); return n == 0 ? null : $"{n} test{(n == 1 ? " waits" : "s wait")} until you've been away for {Minutes} minutes.";
        }
    }
}
