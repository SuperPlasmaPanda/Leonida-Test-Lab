// The way from the game's start to the city without its "press" screen, for Play and for tests, and without the city going black
// once more. Small changes in the running game's memory, none in a file, and each is put back:
//   the "press" screen  The game passes it by itself when the console started it for something (an invitation). STARTED_FOR answers
//                       that: it says yes while the start screens are up. TAKE_UP, which would look for what it was started for, does
//                       nothing meanwhile.
//   the account         The page for its choice waits for a button, whatever is chosen already: in Play it gets a key at once. In a test
//                       a key sent to the game's window doesn't pass it, the list of presses does (Runner.MenuInputScript).
//   the black           Soon after the city first shows, a script of the game's own takes the picture to black and back, and the world
//                       isn't drawn meanwhile. In a test the flight's part in the game (bench.rs, early) brings that on at once, and makes
//                       its cars and people. The black the game already has on the picture stays there until then, so the
//                       city comes in once, with all that is in it. In Play that script comes when it comes, 7 s after the first
//                       picture, which is a street sign and not the player: the black stays until it is through as well.
//                       A save made at home has no second black: there it ends once the picture is the player's own view.
// The game's own loading picture stays, for as long as it loads.
//   Way     what to change when, from what the game says; no PC in it, so the self-checks can play a start through
//   Follow  does it for one game
// shortcut: places of GTA VI 1.0.2.1 alone, each checked by its bytes (another version: nothing is changed); find them anew once the game is updated
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace Ltl
{
    static class OwnWayIn
    {
        // Each is written in one go within 8 bytes that belong together, so no thread of the game ever sees half of it.
        internal sealed class Change { public long At; public byte[] Was, New; }
        internal static readonly Change TakeUp = new Change { At = 0x266A70, Was = new byte[] { 0x48 }, New = new byte[] { 0xC3 } };   // ret
        internal static readonly Change StartedFor = new Change { At = 0x220C960, Was = new byte[] { 0x56, 0x48, 0x83, 0xEC }, New = new byte[] { 0xB0, 0x01, 0xC3, 0xEC } };   // mov al,1; ret
        // Once a frame the game hands how black the picture is to the part that draws: vmovups xmm0,[98C1438]. Pointed at 16 empty bytes
        // behind the game's data instead, that is what was written there: the same, taken while the picture was black. (game_cars.cpp
        // knows these places too: it lets go should the Lab be gone.)
        internal const long Hands = 0x49F4AF, Fades = 0x98C1438, Black = Fades + 4, Empty = 0xABCE800, Kept = Empty + 16;   // (Kept: 1 while the flight's part wants the black to stay)
        internal static readonly byte[] HandsCode = { 0xC5, 0xF8, 0x10, 0x05 };
        internal static readonly Change StaysBlack = new Change { At = Hands + 4, Was = BitConverter.GetBytes((int)(Fades - (Hands + 8))), New = BitConverter.GetBytes((int)(Empty - (Hands + 8))) };

        internal sealed class Way
        {
            // Stages: StraightIn.cs; 9 to 11: the save is read, the last thing before the city.
            // Seconds after the first picture: for the second black to come (in a test it is brought on, in Play it was seen after 6 and 7 s), for all of it, and for a flight that makes its cars behind it.
            internal const double InTest = 4, InPlay = 10, Kept = 35, Steady = 0.5, Read = 1;   // (Read: between two of the stages that read the save the game says "running" for a tenth of a second)
            readonly double wait, longest; public Way(double wait = InTest) { this.wait = wait; longest = wait + 6; }
            bool screens, passed, save, wasBlack; double shown = -1, view = -1, running = -1;
            public bool Skip { get; private set; } = true;
            public bool Hold { get; private set; }
            public bool Over { get; private set; }
            public bool Again { get; private set; }   // (the second black came)
            // black: 0 the picture is there, 1 it is black. kept: the flight's part says when. own: the picture is the player's own view, not a camera a script has set up.
            public void Next(double secs, int stage, float black, bool kept = false, bool own = false)
            {
                if (Over) return;
                screens |= stage == StraightIn.Screens; if (screens && stage == StraightIn.Running) passed = true;
                Skip = !passed; if (!passed) return;
                save |= stage >= 9 && stage <= 11; if (!save) return;
                if (stage != StraightIn.Running) { Hold = false; running = -1; if (shown >= 0) Over = true; return; }   // (a world begun anew)
                if (running < 0) running = secs; if (secs - running < Read) return;
                if (shown < 0) { if (black > 0.99f) Hold = wasBlack = true; else if (wasBlack && black < 0.01f) shown = secs; return; }
                if (Hold && black > 0.99f) Again = true;
                if (!own) view = -1; else if (view < 0) view = secs;
                if (!kept && (Again ? black < 0.99f : secs - shown > wait || view >= 0 && secs - view > Steady)) Hold = false;
                if (secs - shown > (kept ? Kept : longest)) { Hold = false; Over = true; }
            }
        }

        static bool Holds(IGameMemory m, long at, byte[] want) { var b = new byte[want.Length]; return m.Read(at, b) && b.SequenceEqual(want); }
        internal static bool Put(IGameMemory m, long image, Change c, bool on) => Holds(m, image + c.At, on ? c.New : c.Was) || Holds(m, image + c.At, on ? c.Was : c.New) && m.Write(image + c.At, on ? c.New : c.Was);
        // (off in the other order, so that the game never takes up something with our yes)
        internal static bool Screens(IGameMemory m, long image, bool skip) => skip ? Put(m, image, TakeUp, true) && Put(m, image, StartedFor, true) : Put(m, image, StartedFor, false) & Put(m, image, TakeUp, false);
        internal static bool Fade(IGameMemory m, long image, bool hold)
        {
            if (!Holds(m, image + Hands, HandsCode)) return false; if (!hold) return Put(m, image, StaysBlack, false) && m.Write(image + Empty, new byte[16]);   // (empty again: some games take a second try, their save is read in two goes)
            var now = new byte[16]; return Holds(m, image + Empty, new byte[16]) && m.Read(image + Fades, now) && BitConverter.ToSingle(now, 4) > 0.99f && m.Write(image + Empty, now) && Put(m, image, StaysBlack, true);
        }

        // The camera the picture is taken with, and the one that follows the player: the game asks the same for IS_GAMEPLAY_CAM_RENDERING.
        internal const long Camera = 0x98C14E8, PlayersCamera = 0x99FECE8;
        internal static bool OwnView(IGameMemory m, long image) { byte[] a = new byte[8], b = new byte[8]; return m.Read(image + Camera, a) && m.Read(image + PlayersCamera, b) && BitConverter.ToInt64(a, 0) != 0 && a.SequenceEqual(b); }

        // Returns at once. said: lines for the log. wait: the first black stays until the second one is over, which has this many seconds to come (0: it isn't kept).
        // press: a key for the choice of the account. passes: told once the game passes the rest by itself (true), or doesn't (false).
        public static void Follow(int pid, string exe, Action<string> said, double wait, Action press, Action<bool> passes = null)
        {
            if (NotFor(exe)) { said?.Invoke("Start screens: this build ended when the game passed them by itself, so they are passed with keys"); return; }
            // (the Lab closed meanwhile: the game gets its own code back first, or its picture would stay black)
            bool closing = false; var begun = DateTime.Now; Thread it = null; EventHandler close = (_, _) => { Volatile.Write(ref closing, true); if (it != null && it.IsAlive) try { it.Join(2000); } catch (ThreadStateException) { } };
            it = new Thread(() =>
            {
                try
                {
                    using var m = Os.GameMemory.Open(pid, true); if (m == null) { said?.Invoke("Start screens: this game's memory can't be changed, they are shown"); return; }
                    var clock = Stopwatch.StartNew(); long image = 0; var turn = 0; double secs() => clock.Elapsed.TotalSeconds;
                    for (; image == 0; Thread.Sleep(100))
                    {
                        // (looking everywhere takes a while in a big game: once a second)
                        image = StraightIn.Image(m, turn++ % 10 == 0); if (image == 0 && (secs() > 60 || !Os.Processes.Alive(pid))) { said?.Invoke("Start screens: another version of the game, they are shown"); return; }
                    }
                    var way = new Way(wait > 0 ? wait : Way.InTest); bool skip = Screens(m, image, true), held = false, canHold = wait > 0; if (!skip) Screens(m, image, false); passes?.Invoke(skip);
                    said?.Invoke(skip ? $"Start screens: the game passes them by itself from {secs():0.0} s on" : "Start screens: the game's way past them could not be opened, they are shown");
                    try
                    {
                        bool? there = null; bool own = false; double pressed = 0; int last = -1;
                        // (an hour: making shaders before the first screen can take most of it)
                        for (; !way.Over && secs() < 3600 && !Volatile.Read(ref closing); Thread.Sleep(20))
                        {
                            var b = new byte[4]; if (StraightIn.Stage(m, image) is not int stage || !m.Read(image + Black, b))
                            {
                                if (!Volatile.Read(ref closing) && EndedOnIt(skip, last, () => { using var next = StartedAnew.Of(exe, pid, begun); return next != null; })) { Remember(exe); said?.Invoke("Start screens: the game started itself anew while it passed them by itself. The next start of this build passes them with keys"); }
                                return;
                            }
                            float black = BitConverter.ToSingle(b, 0);
                            if (stage != last) said?.Invoke($"Start of the game: stage {last = stage} at {secs():0.0} s");
                            if (there != false && black > 0.99f || there != true && black < 0.01f) { there = black < 0.01f; said?.Invoke($"Start of the game: {(there == true ? "no black over the picture" : "black")} at {secs():0.0} s"); }
                            if (skip && stage == Account && secs() - pressed > 0.25) { pressed = secs(); press?.Invoke(); }
                            if (OwnView(m, image) != own) said?.Invoke($"Start of the game: {((own = !own) ? "the player's own view" : "another camera")} at {secs():0.0} s");
                            // (in a test the flight has the camera, and says itself when the black may go)
                            way.Next(secs(), stage, black, held && Holds(m, image + Kept, new byte[] { 1, 0, 0, 0 }), own && wait == Way.InPlay);
                            if (held && way.Hold && Holds(m, image + StaysBlack.At, StaysBlack.Was)) { said?.Invoke($"The city is shown at {secs():0.0} s, by the flight's part in the game"); held = false; return; }
                            if (skip && !way.Skip) { skip = false; if (!Screens(m, image, false)) said?.Invoke("Start screens: the game's own code could not be put back"); }
                            if (canHold && way.Hold != held)
                            {
                                if (Fade(m, image, way.Hold)) { held = way.Hold; if (!held) said?.Invoke($"The city is shown at {secs():0.0} s" + (way.Again ? "" : ": there was no second black")); }
                                else { canHold = false; said?.Invoke("The black before the city could not be " + (way.Hold ? "kept" : "taken away")); }
                            }
                        }
                    }
                    finally { if (skip) Screens(m, image, false); if (held) Fade(m, image, false); }
                }
                catch (Exception e) { Diagnostics.Log("way into the game", e, pid.ToString()); }
                finally { AppDomain.CurrentDomain.ProcessExit -= close; }
            }) { IsBackground = true, Name = "way into the game" };
            // shortcut: a Lab that is killed can't do that, within the 10 s or so of the black; let the game do it by itself should that ever be seen
            AppDomain.CurrentDomain.ProcessExit += close; it.Start();
        }
        internal const int Account = 3;   // (the stage of the choice of the account)

        // Builds that don't take this way: right after the account page the game asks its system to start it anew, and LMB 0.8.1 does so
        // in another process. The one the Lab follows ends there, before the city, every time (26 Dec 2026). So a build that starts
        // itself anew while the way is open is remembered, by its program and that file's time, and gets keys through the start screens from
        // then on. Not one that only ended there: a person closed it, the Lab did, or it crashed (CNF got onto the list that way, 1 Jan 2027).
        static string Without => Lab.R("start-screens-by-key.txt");
        static string Key(string exe) => exe + "|" + System.IO.File.GetLastWriteTimeUtc(exe).Ticks;
        internal static bool NotFor(string exe) => !string.IsNullOrEmpty(exe) && U.Lines(Without).Contains(Key(exe));
        internal static bool EndedOnIt(bool open, int stage, Func<bool> anew) => open && stage > Account && anew();
        // (never one whose start screens take no key: on that list nothing would bring it past them)
        internal static void Remember(string exe) { if (!string.IsNullOrEmpty(exe) && Engine.OfExe(exe)?.PressPad != true && !NotFor(exe)) U.Log(Without, Key(exe)); }
    }
}
