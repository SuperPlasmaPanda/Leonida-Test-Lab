// Linux's side of the jobs in Ltl.Platform/Os.cs, for native Linux builds of the game (no Wine, no Proton):
//   LinuxStarts.cs   starting a build and ending all it started; the card, frame timer and shader folder it is given
//   LinuxProcesses.cs, LinuxFiles.cs   programs and readings from /proc and /sys
//   MangoHud.cs      frame times          LinuxCards.cs, LinuxCounters.cs   the cards; what the game and the PC do
//   LinuxWindows.cs  the game's window     LinuxPc.cs   this PC for the reports     LinuxPictures.cs   pictures, charts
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
        public ICrashSigns Crashes { get; } = new NoCrashSigns();
        public ISignatures Signatures { get; } = new NoSignatures();
        public IAdminHelper Helper { get; } = new LinuxHelper();
        public ISharedBlocks Blocks { get; } = new NoSharedBlocks();

        public LinuxPlatform() { Cards = new LinuxCards(); Counters = new LinuxGameCounters(Cards); Pc = new LinuxPcFacts(Cards); }
        internal static NotOnThisSystem Not(string job) => new NotOnThisSystem("Linux", job);
    }

    sealed class NoCrashSigns : ICrashSigns { public List<string> Since(DateTime since, string program, string tree) => throw LinuxPlatform.Not("reading the system's record of a crash"); }

    sealed class NoSignatures : ISignatures
    {
        public bool By(string file, string maker) => throw LinuxPlatform.Not("checking who signed a Windows program");
        public bool NamesSigner(string file, string signer) => throw LinuxPlatform.Not("checking who signed a Windows program");
    }

    sealed class NoSharedBlocks : ISharedBlocks { public ISharedBlock Open(string name, int size) => throw LinuxPlatform.Not("reading a build's own timings (the Lab hook)"); }
}
