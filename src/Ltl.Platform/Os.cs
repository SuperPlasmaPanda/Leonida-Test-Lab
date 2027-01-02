// Every job the Lab asks of the operating system, as interfaces. The shared code (Ltl.Core) uses only these; what does
// the job is chosen once, at the start of a program: WindowsPlatform (Ltl.Platform.Windows) or LinuxPlatform
// (Ltl.Platform.Linux). A job a system does not have yet throws NotOnThisSystem, which also says so on the error stream
// and in the log: nothing is ever made up or skipped in silence.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;

namespace Ltl
{
    public interface IPlatform
    {
        string Name { get; }
        IProcesses Processes { get; }
        IOwnGames OwnGames { get; }
        IGameWindows Windows { get; }
        ICards Cards { get; }
        IGameCounters Counters { get; }
        IPcFacts Pc { get; }
        IPictures Pictures { get; }
        ICrashSigns Crashes { get; }
        ISignatures Signatures { get; }
        IAdminHelper Helper { get; }
        ISharedBlocks Blocks { get; }
        IGameMemories GameMemory { get; }
        IDesktop Desktop { get; }
        IVideos Videos { get; }
    }

    public static class Os
    {
        static IPlatform now;
        public static void Use(IPlatform platform) => now = platform ?? throw new ArgumentNullException(nameof(platform));
        static IPlatform P => now ?? throw new InvalidOperationException("No platform chosen: call Os.Use first (each program's Main does).");
        public static string Name => P.Name;
        // For work that is still done with a Windows program (its installer, compiler or recorder): called first, so that
        // another system says so instead of looking for an .exe that cannot be there.
        public static void OnlyWindows(string job) { if (Name != "Windows") throw new NotOnThisSystem(Name, job); }
        public static IProcesses Processes => P.Processes;
        public static IOwnGames OwnGames => P.OwnGames;
        public static IGameWindows Windows => P.Windows;
        public static ICards Cards => P.Cards;
        public static IGameCounters Counters => P.Counters;
        public static IPcFacts Pc => P.Pc;
        public static IPictures Pictures => P.Pictures;
        public static ICrashSigns Crashes => P.Crashes;
        public static ISignatures Signatures => P.Signatures;
        public static IAdminHelper Helper => P.Helper;
        public static ISharedBlocks Blocks => P.Blocks;
        public static IGameMemories GameMemory => P.GameMemory;
        public static IDesktop Desktop => P.Desktop;
        public static IVideos Videos => P.Videos;
    }

    // A job this system does not have yet. Much of the Lab catches errors so that a run goes on; so that this one is seen
    // all the same, it tells Told (the log) and the error stream itself, once for each job.
    public sealed class NotOnThisSystem : NotSupportedException
    {
        static readonly HashSet<string> told = new HashSet<string>();
        public static Action<string> Told;   // (set at the start: a line for the Lab's error log)
        public string Job { get; }
        public NotOnThisSystem(string system, string job) : base($"not on {system} yet: {job}")
        {
            Job = job;
            lock (told) if (!told.Add(job)) return;
            Console.Error.WriteLine("Leonida Test Lab: " + Message);
            Told?.Invoke(Message);
        }
    }

    // Programs: started with their output in files, looked at, ended.
    public interface IProcesses
    {
        // "exe args" started in dir, its output into two files, no window: its process id.
        // env: a full environment (EnvBlock.With), null for this program's own. own: a game, or a program that starts one:
        // it and everything it starts count as the Lab's own (IOwnGames). load: libraries put into the game as it starts, in this order.
        int Start(string exe, string args, string dir, string outFile, string errFile, string env = null, bool own = false, params string[] load);
        IChild StartTracked(string exe, string args, string dir, string outFile, string errFile, string env = null, bool own = false, params string[] load);
        int StartScript(string file, string dir, string outFile, string errFile, string env);   // a build's own start file (.cmd, .bat; .sh on Linux), as a player's click starts it; it counts as the Lab's own
        // A game started for playing: what the caller set up, and what this system adds for its games.
        // load goes in before any code of the game runs, never on a thread put in from outside (Windows: a build whose memory
        // allocator takes its first thread for the main one crashed when that thread ended; VODKA 0.9.0-rc.2, 22 Dec 2026).
        // line: gets each line the game writes, where the start asks for its output (RedirectStandardOutput); from two threads.
        // The start reads the output itself: the caller does not begin reading it.
        Process StartPlay(ProcessStartInfo game, string load = null, Action<string> line = null);
        bool LoadQueued { get; }             // whether the last start's libraries went in, all of them
        string FlightHost();                 // the Lab's camera flight for builds with no script host of their own, where it is a library put into the game by its environment (Linux: libltl-flight.so, by LD_PRELOAD); null: none (on Windows it is ltl-route-bench.dll, put beside the game)
        string CardTimer();                  // the Lab's card timer, for load: it times the card's work in any build and writes it where the Lab hook would (LTL-timer-<pid>, read by HookReader); null: not there
        bool Alive(int pid);
        int Drawing(int pid) => pid;         // the program of the same start whose frames the Lab's frame timer gets (a build that starts its game as a second program); pid itself when it draws, or nobody does yet
        long StartTicks(int pid);            // when it started (this system's own unit; 0: gone, or not told). With the id, one process for good
        string Lacks(string program);        // what this system does not have that the program cannot start without, in words; null: nothing (on Windows the Lab puts Microsoft's C++ runtime beside it: that one is never named)
        bool IsProgram(string file);         // a program this system starts itself: an .exe on Windows, a runnable ELF file (an AppImage too) on Linux
        Process[] Named(string name);        // the running programs of this name (without .exe)
        // Those of any of these names, each with the name it was found by. The list of running programs is read once for all names: it is
        // looked at every few seconds, with dozens of names.
        IEnumerable<(string Name, Process Program)> NamedAny(IEnumerable<string> names);
        string ProgramOf(Process p);         // the program file it runs; throws when it cannot be read
        string[] EnvironmentOf(int pid);     // [0] its current folder, then NAME=value lines; null when it cannot be read
        string CommandLine(int pid);         // its command line, a line break, its program file
        string EndTree(int pid);             // ends it and everything it started; what the system said
        void WatchExit(int pid);             // keeps hold of it, so its exit code can be read later
        int? ExitCode(int pid);              // null: not watched, or still running
    }
    public interface IChild : IDisposable { int Id { get; } bool HasExited { get; } int ExitCode { get; } void Kill(); }

    // The games (and the programs that start games) this program started itself: only these are ever closed.
    public interface IOwnGames
    {
        void Add(int pid);
        bool Is(int pid);
        List<int> Pids();
        string Ticket(int pid);              // "pid start", for the helper
        void Keep(string file);              // the list is kept in this file too, over a restart
    }

    // The game's window, the keyboard and the screen. A window is an opaque handle; IntPtr.Zero is none.
    public interface IGameWindows
    {
        IntPtr Largest(uint pid);
        int Height(IntPtr window);           // of its picture, in pixels; 0: not told
        IntPtr Front();
        uint FrontProcess();
        bool Exists(IntPtr window);
        bool NotAnswering(IntPtr window);
        string Caption(IntPtr window);
        void GiveFocus(IntPtr window);
        void KeepOnTop(IntPtr window, IntPtr under);
        bool Over(IntPtr other, IntPtr game) => false;     // does this other window lie over the game's? (where the game can't be kept on top: Wayland)
        string ShownOn(IntPtr window) => null;             // the screen it is on, in words; null: not told
        void PressEnter(IntPtr window);
        void PressKey(IntPtr window, int key, int scan);
        string Type(IntPtr window, int key, int scan) { PressKey(window, key, scan); return null; }   // as a person does: only while this window has the keyboard. null: pressed; else why it was not
        uint LastInputTick();                // when a person last used the keyboard or mouse
        bool TellsTouch() => false;          // whether LastTouch goes by all of the PC's input, also while something keeps the screen on
        uint LastTouch() => LastInputTick(); // when a person last touched this PC, whichever window had it
        string InUse() => null;              // what is open that people watch or play without touching anything (a film, a program in full screen); null: nothing
        void KeepAwake(bool wake = true);   // (asked again while a game is open; wake: a screen that is off comes on too)
        void LetSleep();                    // (the game closed)
        bool Locked();                       // the PC's lock screen is up, and keeps the keyboard from every window
        int PrimaryHz();                     // the main screen's refresh rate; 0: not told
        int[] AllHz() => new[] { PrimaryHz() };   // every screen's
        void BackTo(IntPtr window, int x, int y) { }   // the Lab's own window, on the screen that has this place, where the desktop opened it on another
        void FillScreen(uint pid, string screen);   // a full-screen game that the desktop opened on another screen fills this one (waits for its window)
        // The game's picture alone, as a JPEG. withoutOverlay runs what it is given with the Lab's overlay hidden.
        void SaveShot(int pid, string path, Action<Action> withoutOverlay, Action<string> say, Action<string> error);
        // The game's picture now, in the size it draws it in (drawn; empty: not known), whatever its window makes of it: what is given back makes the PNG later, for that takes a while. null: there is none (why).
        // moment: called when all is ready, comes back when the picture is due, with the most it may take then, in ms (0: no more wanted).
        Action KeepPicture(int pid, string png, Size drawn, Func<int> moment, out string why);
        // What of the game's window is not its picture (its frame, black bars): so much from the left, the top, the right and the bottom (the last two in Width and Height). null: can't be told now, such as while all is black.
        double PictureDelay { get; }         // about how long after it is asked for that picture is drawn, s
    }

    // The graphics cards and their readings (<run>-gpu.csv has nvidia-smi's columns for every maker).
    public interface ICards
    {
        List<Card> All();
        string NvidiaSmi { get; }            // NVIDIA's own reader; null when it is not on this PC
        Card Main();                         // the card games draw on before one has run
        Card GameCard(int pid);              // the card a running game draws on
        Thread Record(Card c, int seconds, int everyMs, string file, Func<bool> stop);
        string[] DriverCacheDirs(Card c);
        long DriverCacheBytes(Card c);
        List<Dictionary<string, object>> Describe();
        IEnumerable<string> DriverSays();    // what each card's driver says it can do, for a bug report (takes seconds)
        string Detour();                     // why frames of the games' card reach the screen slower than they could; null: they do not
        ICardReader Reader(Card c);          // its readings now, asked again and again (the overlay)
        bool PreferFast(string exe);         // the system's own choice of card for a program; true when it was set now
        void ForgetFast();                   // the choices PreferFast made, taken back
        string ShaderHeap(string exe) => null;   // NVIDIA's shader heap for this program as the driver has it, read only: "ok ...", "missing: ..."; null: no such setting here, or not told
    }

    public interface ICardReader : IDisposable { CardReading Now(); }

    // What a running game uses.
    public interface IGameCounters
    {
        IGameMeter Meter();
        Thread Record(int pid, int seconds, string outFile, Func<bool> stop, Func<long> shaderBytes);
        Thread RecordWaits(int pid, int seconds, string outFile, Func<bool> stop);
        List<GameThread> Threads(int pid);   // each of the game's threads and its processor time so far; empty: not told
    }
    public interface IGameMeter : IDisposable
    {
        bool Used(int pid, out GameUse use); // cheap: two calls on the game's own process
        double GpuBusy(int pid);
        double VramMb(int pid);
        double[] CpuLoads();                 // each logical CPU's load since the last call, in percent (the whole PC); null: not told yet
    }
    public struct GameThread { public int Id; public string Name; public double CpuS; }   // (Name: the one it gave itself, or "")
    public struct GameUse { public long CpuTicks; public ulong ReadBytes, WriteBytes; }   // (CpuTicks: 100 ns each, all threads)

    // This PC, for the reports. Read only.
    public interface IPcFacts
    {
        Dictionary<string, object> Hardware();
        Dictionary<string, object> SystemFacts();
        string CpuName();
        List<Tuple<string, double, string>> Gpus();   // name, video memory GB, driver; the most memory first
        double CardMemoryMb();                        // the largest card's own memory; 0: not known
        bool Memory(out double committedMb, out double limitMb, out double ramFreeMb);
        // How much of the last 10 s programs were held up waiting for memory, in %; null where the system does not tell it (Windows).
        double? MemoryStall();
    }

    // Videos, read one picture after another. Used from one background thread at a time, never the window's.
    public interface IVideos
    {
        bool Here { get; }                                     // whether this system can show them
        IVideo Open(string file, int width = 0);               // width: every picture made this wide; 0: as it is in the file
        void Smooth(bool on) { }                               // while one plays: waits of a few milliseconds are kept exactly
    }
    public interface IVideo : IDisposable
    {
        int Width { get; } int Height { get; }
        IVideoPicture Next();                                  // null: that was the last one
        void Seek(double second);                              // Next is then a picture at or before this second, with all between them still to come
    }
    public interface IVideoPicture : IDisposable
    {
        double At { get; }                                     // its second in the video
        void CopyTo(int[] pixels);                             // 0xRRGGBB each (the top byte means nothing), row by row from the top
    }

    // Pictures read and charts drawn. What is drawn, and what a picture means, is the shared code's business.
    public interface IPictures
    {
        IPicture Open(string path);
        ICanvas Chart(int width, int height);                  // the Lab's dark background, smooth lines
        float TextWidth(string text, float px, bool bold);     // before there is a chart to draw on
    }
    public enum Shrink { Plain, Smooth }
    public interface IPicture : IDisposable
    {
        int Width { get; } int Height { get; }
        Color Pixel(int x, int y);
        IPicture Small(int width, int height, Shrink how, double cropTop = 0);   // cropTop: the share left out at the top
        byte[] Jpeg();
    }
    public interface ICanvas : IDisposable
    {
        void Fill(string colour, float x, float y, float w, float h);
        void Dot(string colour, float x, float y, float size);
        void Line(string colour, float width, float x1, float y1, float x2, float y2, bool dashed = false);
        void Lines(string colour, float width, PointF[] points);
        void Text(string text, float x, float y, string colour, float points);
        void TextPx(string text, float x, float y, string colour, float px, bool bold = false, bool right = false);
        float TextWidth(string text, float px, bool bold = false);
        void Save(string path);
    }

    // What the system itself wrote down about a crashed program, as lines for the crash record.
    public interface ICrashSigns
    {
        List<string> Since(DateTime since, string program, string tree);
        string DriverHurt(DateTime since);   // the graphics driver said since then that it is damaged and may freeze the PC; null: it did not
        IEnumerable<System.IO.FileInfo> Dumps(DateTime since, string program, string tree);   // the memory dumps written since, newest first
    }

    public interface ISignatures
    {
        bool By(string file, string maker);            // signed, and by this organisation itself
        bool NamesSigner(string file, string signer);  // signed, and the signer's name begins so
    }

    // The only part with administrator rights. Answers: "ok ..." or "error ...".
    public interface IAdminHelper
    {
        bool Running();
        bool Ensure();
        string Problem => null;                        // why it did not start, when that was not the person's own "no"
        string Recorder();                             // the system's recorder may be used: null; otherwise why not (Linux asks the person here)
        string Request(string kind, IEnumerable<string> lines, int timeoutMs);
        string PresentMon();
    }

    // The person's desktop, for the Lab's window: folders opened, the main screen's sizes, shortcuts.
    public interface IDesktop
    {
        void OpenFolder(string dir);
        void OpenText(string file);                                 // in the system's text editor
        (int Width, int Height) ScreenSize();                       // the main screen, in pixels, now; 0 x 0: not told
        HashSet<(int Width, int Height)> ScreenSizes();             // every size it can be set to
        string ScreenOfSize(int width, int height);                 // the name of a screen that is exactly this large now (the main one first); null: none, or not told
        string ScreenSdlName(string name);                          // the same screen as SDL names it to games: with its size in inches (DP-2 27"); the name itself when that is not told
        List<string> CardNames();                                   // the real graphics cards, as the system names them
        double? CardMemoryGb(string name);                          // that card's own memory; null: not told
        void Shortcut(string name, string program, string arguments, string about);   // an icon on the desktop
        void DoneSound();                                           // the system's own short "done" sound
        string BinRefuses(string dir, long bytes);                  // why the Recycle Bin (wastebasket) would not take a folder of this size, as far as the system tells beforehand; null: nothing says so
        string ToBin(string dir);                                   // moves the folder there: null. Why the bin does not take it: it is left as it was. Throws when it could not be moved for another reason (OperationCanceledException: the person said no to the system)
        List<(string Dir, string Name)> PersonFolders();            // where a person keeps everything, and no build's own, with what to call it: the home folder, Downloads, the desktop, Documents, wherever the system has them
    }

    // A running game's own memory, read only. Open: null when the system does not allow it.
    public interface IGameMemories { IGameMemory Open(int pid, bool change = false); }
    public interface IGameMemory : IDisposable
    {
        bool Read(long at, byte[] into);               // false: not all of it is there
        bool Write(long at, byte[] bytes);             // only when opened to change it; also in the game's code
        IEnumerable<long> Areas();                     // where each piece of memory it holds begins
        // What it holds, MB: its own, mapped (shared, and what a graphics driver maps into it), and program files. Reads its whole memory map: not while it is timed.
        bool Kinds(out double ownMb, out double mappedMb, out double filesMb);
    }

    // Memory a game shares with the Lab (its hook, the card timer). Open: null when there is none.
    public interface ISharedBlocks { ISharedBlock Open(string name, int size); }
    public interface ISharedBlock : IDisposable
    {
        long ReadInt64(int at);
        void Read(int at, byte[] into, int count);
        void Write(int at, int value);
        void WriteTick(int at);                        // the system's millisecond tick, which the game compares with its own
    }
}
