// Play goes straight into the city: the game passes its "press" screen by itself (OwnWayIn.cs), and the Lab presses Enter for the
// player's account and wherever that way is not open. It stops before the city shows, so no press reaches the game being played.
//   Steps   what to press when, from how far the game is; no PC in it, so the self-checks can play a start through
//   PastVideos  the game's own argument that leaves its opening videos out, for Play and for tests
//   Follow  does it for one game, until it is in or closed
// How far the game is, it holds itself in one number, read from its memory and never written here. That is the GAME's, the same in
// every build of this version. Where it can't be read, Enter is pressed for the first half minute only.
// The world still has to load: this saves the waiting for a key, not the loading.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace Ltl
{
    static class StraightIn
    {
        public const string Setting = "StraightIn";   // (a name of its own: "SkipIntros" was off for everybody who had ever saved the Settings window)
        public static bool On => Lab.Get(Setting, "1") == "1";

        // The game's own word for a start without its opening videos. A program that hands the game its arguments ("after `--`") passes it on,
        // which is what VODKA's launcher does for "Skip intro videos". Also for a build with a switch of its own: past its start screens the game asks
        // to be started again with this word, LMB 0.8.1 does so in a new process, and the end of the first one was taken for the game closing.
        public const string Argument = "-skipToIIS";
        // (how a program's own help says so: VIctory and most forks, then EngineHook 3.2, whose first start ended in its restart too)
        static readonly string[] HandsOn = { "Arguments for the title, after `--`", "The title's own arguments, after `--`" };
        static readonly string[] Switches = { "SKIP_BINK", "SKIP_INTRO" };
        // (first the one its pack uses in tests: what the pack starts can be a script, which names no settings)
        internal static string Switch(string exe, Engine kind) => kind.InTests.Where(l => l.EndsWith("=1")).Select(l => l.Substring(0, l.Length - 2)).FirstOrDefault(n => Switches.Any(s => n == kind.Env + s))
            ?? new[] { "VICTORY_", kind.Env }.Where(p => !string.IsNullOrEmpty(p)).SelectMany(p => Switches.Select(s => p + s)).FirstOrDefault(n => ExeWords.Names(exe, n, true));
        // args: what the build is started with, before Engine.Args puts it into the whole line. The game's own come after `--`, and it knows this one as its first only (EngineHook's source).
        internal static List<string> PastVideos(Engine kind, string exe, List<string> args)
        {
            if (!(kind == Engine.Victory || kind.VictoryKin) || args.Contains(Argument) || !HandsOn.Any(w => ExeWords.Has(exe, w, true))) return args;
            if (!args.Contains("--")) args.Add("--"); args.Insert(args.IndexOf("--") + 1, Argument); return args;
        }

        public enum Do { Nothing, Enter, Space, Done }
        // Seen in GTA VI 1.0.2.1, seconds after its start: 1 (at 1 s), 3 the choice of the player (5 s, waits for a key), 6, 13 the start
        // screens (8 s, waits for a key), 0 (23 s, no key needed any more), the city (35 s).
        internal const int Screens = 13, Running = 0, BlindSeconds = 30;

        internal sealed class Steps
        {
            bool screens, over; int last = -1, same;
            // stage: null, it can't be read. inFront: the game's window has the keyboard. Asked once a second.
            public Do Next(double secs, int? stage, bool inFront)
            {
                if (over) return Do.Done;
                if (stage is int s)
                {
                    screens |= s == Screens; if (screens && s == Running) { over = true; return Do.Done; }
                    if (s != last) { last = s; same = 0; }
                }
                else if (screens || last >= 0 || secs > BlindSeconds) return Do.Nothing;   // (it could be read a moment ago: the game is closing)
                // (Enter confirms in every build looked at. One where it doesn't, or where the player gave it another job, gets Space in turns)
                return !inFront ? Do.Nothing : ++same > 6 && stage != null && same % 2 == 0 ? Do.Space : Do.Enter;
            }
        }

        // Where the number is, by the version of the game, and a piece of the game's own code that says it is this version.
        internal const long StageAt = 0x98F828C, CodeAt = 0x220C964;   // (behind the 4 bytes OwnWayIn changes)
        internal static readonly byte[] Code = { 0x20, 0x80, 0x3D, 0x4C, 0x81, 0xF2, 0x04, 0x00, 0x40, 0xB6, 0x01, 0x75 };
        // Where the game's image starts; 0: not there (yet), or another version. everywhere: also where a build may have put it instead of its usual place.
        internal static long Image(IGameMemory m, bool everywhere)
        {
            var b = new byte[Code.Length];
            return new[] { 0x140000000L }.Concat(everywhere ? m.Areas() : new long[0]).FirstOrDefault(at => m.Read(at + CodeAt, b) && b.SequenceEqual(Code));
        }
        internal static int? Stage(IGameMemory m, long image) { var b = new byte[4]; return image != 0 && m.Read(image + StageAt, b) ? BitConverter.ToInt32(b, 0) : null; }

        // The window a key goes to: the one of the game that has the keyboard. That isn't always its largest with a title (LarpSandwich 0.1.9, 30 Dec
        // 2026: 81 presses counted and none seen by the game, which stood at its start screen until a person pressed). A small one, such as the
        // build's own with "Play now", gets none unless it is the only one, and that is held back by StartWindow.
        internal static IntPtr Target(IntPtr largest, IntPtr front, bool frontIsGames, Func<IntPtr, int> height) => frontIsGames && front != IntPtr.Zero && height(front) >= StartWindow.SmallHeight ? front : largest;
        static IntPtr Target(int pid) => Target(Os.Windows.Largest((uint)pid), Os.Windows.Front(), Os.Windows.FrontProcess() == (uint)pid, Os.Windows.Height);
        // What the presses came to, for the play log.
        internal static string Presses(int pressed, int not, string why) => $"{pressed} key presses by the Lab" + (not > 0 ? $", {not} not made: {why}" : "");

        // Returns at once. said: a line for the play log.
        public static void Follow(Process game, string exe, Action<string> said)
        {
            int pid = game.Id; OwnWayIn.Follow(pid, exe, said, OwnWayIn.Way.InPlay, () => { if (Os.Windows.FrontProcess() == (uint)pid) Os.Windows.Type(Target(pid), 0x0D, 0x1C); });
            new Thread(() =>
            {
                try
                {
                    using var m = Os.GameMemory.Open(pid); var steps = new Steps(); var clock = Stopwatch.StartNew(); long image = 0; int presses = 0, not = 0; string why = null; double held = 0;
                    using var meter = Os.Counters.Meter();
                    for (int turn = 0; !game.HasExited && clock.Elapsed.TotalMinutes < 60; turn++, Thread.Sleep(1000))   // (making shaders before the first screen can take most of an hour)
                    {
                        // (looking everywhere takes a while in a big game: seldom, once it has not been found early)
                        if (image == 0 && m != null) image = Image(m, turn < BlindSeconds || turn % 30 == 0);
                        var window = Target(pid);
                        // (the build's own window before the game's: Enter would press its "Play now" and cut the shaders short. That is the player's to press)
                        if (StartWindow.Is(meter.VramMb(pid), Os.Windows.Height(window))) { held = clock.Elapsed.TotalSeconds; continue; }
                        var next = steps.Next(clock.Elapsed.TotalSeconds - held, m == null ? null : Stage(m, image), window != IntPtr.Zero && Os.Windows.FrontProcess() == (uint)pid);
                        if (next == Do.Done) { said?.Invoke($"Start screens: passed after {(int)clock.Elapsed.TotalSeconds} s, {Presses(presses, not, why)}"); return; }
                        if (next == Do.Nothing) continue;
                        if ((next == Do.Enter ? Os.Windows.Type(window, 0x0D, 0x1C) : Os.Windows.Type(window, 0x20, 0x39)) is string no) { not++; why = no; } else presses++;
                    }
                    if (image == 0) said?.Invoke($"Start screens: how far this game is could not be read; the Lab pressed Enter {presses} times in the first {BlindSeconds} s");
                }
                catch (Exception e) { Diagnostics.Log("start screens", e, pid.ToString()); }
            }) { IsBackground = true, Name = "start screens" }.Start();
        }
    }
}
