// Linux's side of the jobs in Ltl.Platform/Os.cs, for native Linux builds of the game (no Wine, no Proton):
//   LinuxStarts.cs   starting a build and ending all it started; the card, frame timer and shader folder it is given
//   LinuxProcesses.cs, LinuxFiles.cs   programs and readings from /proc and /sys
//   FrameLayer.cs    frame times          LinuxCards.cs, LinuxCounters.cs   the cards; what the game and the PC do
//   LinuxCrashSigns.cs   what the kernel wrote down about a crash
//   LinuxWindows.cs  the game's window, by X11Windows.cs or WaylandWindows.cs (with WaylandWire.cs)
//   LinuxDesktop.cs   folders opened, screen sizes, shortcuts
//   LinuxPc.cs   this PC for the reports     LinuxPictures.cs   pictures, charts     LinuxVideo.cs   videos of runs
// A job still missing says so (NotOnThisSystem).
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
        public IGameWindows Windows { get; } = new LinuxWindows();
        public ICards Cards { get; }
        public IGameCounters Counters { get; }
        public IPcFacts Pc { get; }
        public IPictures Pictures { get; } = new LinuxPictures();
        public ICrashSigns Crashes { get; } = new LinuxCrashSigns();
        public ISignatures Signatures { get; } = new NoSignatures();
        public IAdminHelper Helper { get; } = new LinuxHelper();
        public ISharedBlocks Blocks { get; } = new LinuxSharedBlocks();
        public IGameMemories GameMemory { get; } = new LinuxGameMemory();
        public IDesktop Desktop { get; }
        public IVideos Videos { get; } = new LinuxVideos();

        public LinuxPlatform() { var cards = new LinuxCards(); Cards = cards; Counters = new LinuxGameCounters(cards); Pc = new LinuxPcFacts(cards); Desktop = new LinuxDesktop(Cards); }
        internal static NotOnThisSystem Not(string job) => new NotOnThisSystem("Linux", job);
    }

    sealed class NoSignatures : ISignatures
    {
        public bool By(string file, string maker) => throw LinuxPlatform.Not("checking who signed a Windows program");
        public bool NamesSigner(string file, string signer) => throw LinuxPlatform.Not("checking who signed a Windows program");
    }

    // Memory a game shares with the Lab by name: POSIX shared memory (shm_open("/LTL-hook-<pid>"), a file in /dev/shm). Its clock
    // is CLOCK_MONOTONIC in milliseconds, where Windows' is GetTickCount64 (hook/SPEC.md).
    sealed class LinuxSharedBlocks : ISharedBlocks
    {
        public ISharedBlock Open(string name, int size)
        {
            var file = new System.IO.FileInfo("/dev/shm/" + name);
            if (!file.Exists || file.Length < size) return null;   // (shorter: the game is still making it)
            var map = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateFromFile(file.FullName, System.IO.FileMode.Open, null, 0, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.ReadWrite);
            try { return new Block(map, map.CreateViewAccessor(0, size)); } catch { map.Dispose(); throw; }
        }
        sealed class Block : ISharedBlock
        {
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct Time { public long Seconds, Nanoseconds; }
            [System.Runtime.InteropServices.DllImport("libc")] static extern int clock_gettime(int clock, out Time time);
            readonly System.IO.MemoryMappedFiles.MemoryMappedFile map; readonly System.IO.MemoryMappedFiles.MemoryMappedViewAccessor view;
            internal Block(System.IO.MemoryMappedFiles.MemoryMappedFile map, System.IO.MemoryMappedFiles.MemoryMappedViewAccessor view) { this.map = map; this.view = view; }
            public long ReadInt64(int at) => view.ReadInt64(at);
            public void Read(int at, byte[] into, int count) => view.ReadArray(at, into, 0, count);
            public void Write(int at, int value) => view.Write(at, value);
            public void WriteTick(int at) { clock_gettime(1, out var t); view.Write(at, t.Seconds * 1000 + t.Nanoseconds / 1000000); }
            public void Dispose() { view.Dispose(); map.Dispose(); }
        }
    }
}
