// Linux's side of the jobs in Ltl.Platform/Os.cs. Programs are read from /proc (LinuxProcesses.cs), pictures and charts are
// drawn (LinuxPictures.cs); every other job says that it is not there yet (NotOnThisSystem). Each of those is replaced as it
// is written: starting a game through Proton, MangoHud's frame times, the card's readings (nvidia-smi and /sys), this PC's
// facts, and the game's window.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;

namespace Ltl
{
    public sealed class LinuxPlatform : IPlatform
    {
        public string Name => "Linux";
        public IProcesses Processes { get; } = new LinuxProcesses();
        public IOwnGames OwnGames { get; } = new LinuxOwnGames();
        public IGameWindows Windows { get; } = new NoGameWindows();
        public ICards Cards { get; } = new NoCards();
        public IGameCounters Counters { get; } = new NoGameCounters();
        public IPcFacts Pc { get; } = new NoPcFacts();
        public IPictures Pictures { get; } = new LinuxPictures();
        public ICrashSigns Crashes { get; } = new NoCrashSigns();
        public ISignatures Signatures { get; } = new NoSignatures();
        public IAdminHelper Helper { get; } = new NoAdminHelper();
        public ISharedBlocks Blocks { get; } = new NoSharedBlocks();

        internal static NotOnThisSystem Not(string job) => new NotOnThisSystem("Linux", job);
    }

    // (no game can be started yet, so the Lab has none of its own: it never closes any)
    sealed class LinuxOwnGames : IOwnGames
    {
        public void Add(int pid) => throw LinuxPlatform.Not("keeping a game as the Lab's own");
        public bool Is(int pid) => false;
        public List<int> Pids() => new List<int>();
        public string Ticket(int pid) => throw LinuxPlatform.Not("keeping a game as the Lab's own");
        public void Keep(string file) => throw LinuxPlatform.Not("keeping the list of the Lab's own games");
    }

    sealed class NoGameWindows : IGameWindows
    {
        static NotOnThisSystem Not(string job) => LinuxPlatform.Not(job);
        public IntPtr Largest(uint pid) => throw Not("finding the game's window");
        public IntPtr Front() => throw Not("which window is in front");
        public uint FrontProcess() => throw Not("which window is in front");
        public bool Exists(IntPtr window) => throw Not("finding the game's window");
        public bool NotAnswering(IntPtr window) => throw Not("whether the game's window answers");
        public string Caption(IntPtr window) => throw Not("reading the game's window title");
        public void GiveFocus(IntPtr window) => throw Not("bringing a window to the front");
        public void KeepOnTop(IntPtr window, IntPtr under) => throw Not("keeping the game's window on top");
        public void PressEnter(IntPtr window) => throw Not("pressing keys in the game");
        public void PressKey(IntPtr window, int key, int scan) => throw Not("pressing keys in the game");
        public void TapKey(int key) => throw Not("pressing keys in the game");
        public uint LastInputTick() => throw Not("when a person last used the keyboard or mouse");
        public void KeepAwake() => throw Not("keeping the PC awake during a test");
        public int PrimaryHz() => throw Not("reading the screen's refresh rate");
        public void SaveShot(int pid, string path, Action<Action> withoutOverlay, Action<string> say, Action<string> error) => throw Not("taking a picture of the game");
    }

    sealed class NoCards : ICards
    {
        static NotOnThisSystem Not() => LinuxPlatform.Not("reading the graphics cards");
        public List<Card> All() => throw Not();
        public Card Main() => throw Not();
        public Card GameCard(int pid) => throw Not();
        public Thread Record(Card c, int seconds, int everyMs, string file, Func<bool> stop) => throw Not();
        public string[] DriverCacheDirs(Card c) => throw LinuxPlatform.Not("finding the graphics driver's shader cache");
        public long DriverCacheBytes(Card c) => throw LinuxPlatform.Not("finding the graphics driver's shader cache");
        public List<Dictionary<string, object>> Describe() => throw Not();
        public bool PreferFast(string exe) => throw LinuxPlatform.Not("choosing the card a game draws on");
    }

    sealed class NoGameCounters : IGameCounters
    {
        public IGameMeter Meter() => throw LinuxPlatform.Not("measuring what the game uses");
        public Thread Record(int pid, int seconds, string outFile, Func<bool> stop, Func<long> shaderBytes) => throw LinuxPlatform.Not("recording what the PC does during a test");
        public Thread RecordWaits(int pid, int seconds, string outFile, Func<bool> stop) => throw LinuxPlatform.Not("recording what the game's threads wait for");
    }

    sealed class NoPcFacts : IPcFacts
    {
        static NotOnThisSystem Not() => LinuxPlatform.Not("reading this PC's hardware and settings");
        public Dictionary<string, object> Hardware() => throw Not();
        public Dictionary<string, object> SystemFacts() => throw Not();
        public List<Tuple<string, double, string>> Gpus() => throw Not();
        public double CardMemoryMb() => throw Not();
        public bool Memory(out double committedMb, out double limitMb, out double ramFreeMb) => throw LinuxPlatform.Not("reading the PC's memory in use");
    }

    sealed class NoCrashSigns : ICrashSigns { public List<string> Since(DateTime since, string program, string tree) => throw LinuxPlatform.Not("reading the system's record of a crash"); }

    sealed class NoSignatures : ISignatures
    {
        public bool By(string file, string maker) => throw LinuxPlatform.Not("checking who signed a Windows program");
        public bool NamesSigner(string file, string signer) => throw LinuxPlatform.Not("checking who signed a Windows program");
    }

    sealed class NoAdminHelper : IAdminHelper
    {
        public bool Running() => false;   // (there is none to run: true to say)
        public bool Ensure() => throw LinuxPlatform.Not("the helper with administrator rights");
        public string Request(string kind, IEnumerable<string> lines, int timeoutMs) => throw LinuxPlatform.Not("the helper with administrator rights (" + kind + ")");
        public string PresentMon() => throw LinuxPlatform.Not("recording a game's frame times");
    }

    sealed class NoSharedBlocks : ISharedBlocks { public ISharedBlock Open(string name, int size) => throw LinuxPlatform.Not("reading a build's own timings (the Lab hook)"); }
}
