// Windows' side of every job in Ltl.Platform\Os.cs. Each is a thin step to the code that does it, in the files beside this.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ltl
{
    public sealed class WindowsPlatform : IPlatform
    {
        public string Name => "Windows";
        public IProcesses Processes { get; } = new WindowsProcesses();
        public IOwnGames OwnGames { get; } = new WindowsOwnGames();
        public IGameWindows Windows { get; } = new WindowsGameWindows();
        public ICards Cards { get; } = new WindowsCards();
        public IGameCounters Counters { get; } = new WindowsGameCounters();
        public IPcFacts Pc { get; } = new WindowsPcFacts();
        public IPictures Pictures { get; } = new WindowsPictures();
        public ICrashSigns Crashes { get; } = new WindowsCrashSigns();
        public ISignatures Signatures { get; } = new WindowsSignatures();
        public IAdminHelper Helper { get; } = new WindowsAdminHelper();
        public ISharedBlocks Blocks { get; } = new WindowsSharedBlocks();
        public IGameMemories GameMemory { get; } = new WindowsGameMemory();
        public IDesktop Desktop { get; } = new WindowsDesktop();
        public IVideos Videos { get; } = new WindowsVideos();
    }

    sealed class WindowsProcesses : IProcesses
    {
        public int Start(string exe, string args, string dir, string outFile, string errFile, string env = null, bool own = false, params string[] load) => LabProc.Start(exe, args, dir, outFile, errFile, env, own, load);
        public IChild StartTracked(string exe, string args, string dir, string outFile, string errFile, string env = null, bool own = false, params string[] load) => LabProc.StartTracked(exe, args, dir, outFile, errFile, env, own, load);
        public int StartScript(string file, string dir, string outFile, string errFile, string env) => Start(System.IO.Path.Combine(Environment.GetEnvironmentVariable("windir"), "System32", "cmd.exe"), $"/c \"\"{file}\"\"", dir, outFile, errFile, env, own: true);
        // (held at its first instruction, the library queued on its own first thread, then let run: LabProc.StartHeld)
        public Process StartPlay(ProcessStartInfo game, string load = null, Action<string> line = null)
        {
            LabProc.LoadQueued = false; var p = LabProc.StartHeld(game, load, line, out bool put); LabProc.LoadQueued = put; return p;
        }
        public bool LoadQueued => LabProc.LoadQueued;
        // The DLL (timer\cardtimer.cpp) in Data\App, shipped with the Lab (the repo's app\ltl-cardtimer.dll), or beside the Lab.
        public string FlightHost() => null;
        public string CardTimer()
        {
            foreach (var dir in new[] { Lab.AppDir, System.AppDomain.CurrentDomain.BaseDirectory })
            {
                if (string.IsNullOrEmpty(dir)) continue; var f = System.IO.Path.Combine(dir, "ltl-cardtimer.dll"); if (System.IO.File.Exists(f)) return f;
            }
            return null;
        }
        public bool Alive(int pid) => LabProc.Alive(pid);
        public long StartTicks(int pid) => Ltl.OwnGames.StartTicks(pid);
        // Windows doesn't tell whose frames are drawn: a program that stays small beside a far bigger one it started, with a window, is only the game's starter.
        public int Drawing(int pid)
        {
            double own = OwnMb(pid); if (own <= 0 || own >= GameStarter.SmallMb) return pid;   // (the game itself, nearly always: nothing more is asked)
            long since = StartTicks(pid);
            return GameStarter.Game(pid, own, Ltl.OwnGames.Pids().Where(p => p != pid && StartTicks(p) > since).Select(p => (p, OwnMb(p), ZWin.Largest((uint)p) != IntPtr.Zero)));
        }
        static double OwnMb(int pid) { try { using (var p = Process.GetProcessById(pid)) return p.PrivateMemorySize64 / 1048576.0; } catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { return 0; } }
        // (where Windows itself looks for a program's files: beside it, in its own folders, in PATH)
        public string Lacks(string program) => NeedsFiles.Lacks(program, new[] { System.Environment.SystemDirectory, System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows) }.Concat((System.Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')));
        public bool IsProgram(string file) => (file ?? "").EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase);
        public Process[] Named(string name) => Process.GetProcessesByName(name);
        public IEnumerable<(string Name, Process Program)> NamedAny(IEnumerable<string> names)
        {
            var set = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase); var found = new List<(string, Process)>();
            foreach (var p in Process.GetProcesses()) if (set.TryGetValue(p.ProcessName, out var n)) found.Add((n, p)); else p.Dispose();
            return found;
        }
        public string ProgramOf(Process p) => p.MainModule.FileName;
        public string[] EnvironmentOf(int pid) => LabProcEnv.Get(pid);
        public string CommandLine(int pid) => LabProcEnv.CommandLine(pid);
        public string EndTree(int pid) => U.Run("taskkill.exe", $"/T /F /PID {pid}", null, 10000);
        public void WatchExit(int pid) => ExitCodes.Watch(pid);
        public int? ExitCode(int pid) => ExitCodes.ExitCode(pid);
    }

    sealed class WindowsOwnGames : IOwnGames
    {
        public void Add(int pid) => Ltl.OwnGames.Add(pid);
        public bool Is(int pid) => Ltl.OwnGames.Is(pid);
        public List<int> Pids() => Ltl.OwnGames.Pids();
        public string Ticket(int pid) => Ltl.OwnGames.Ticket(pid);
        public void Keep(string file) => Ltl.OwnGames.Keep(file);
    }

    sealed class WindowsGameWindows : IGameWindows
    {
        public IntPtr Largest(uint pid) => ZWin.Largest(pid);
        public int Height(IntPtr window) => ZWin.Height(window);
        public IntPtr Front() => ZWin.GetForegroundWindow();
        public uint FrontProcess() => ZWin.FrontProcess();
        public bool Exists(IntPtr window) => ZWin.IsWindow(window);
        public bool NotAnswering(IntPtr window) => ZWin.IsHungAppWindow(window);
        public string Caption(IntPtr window) => ZWin.Caption(window);
        public void GiveFocus(IntPtr window) => ZWin.GiveFocus(window);
        public void KeepOnTop(IntPtr window, IntPtr under) => ZWin.KeepOnTop(window, under);
        public void PressEnter(IntPtr window) => ZWin.PressEnter(window);
        public void PressKey(IntPtr window, int key, int scan) => ZWin.PressKey(window, key, scan);
        public string Type(IntPtr window, int key, int scan) => ZWin.Type(window, key, scan);
        public uint LastInputTick() => ZWin.LastInputTick(); public bool TellsTouch() => true; public string InUse() => ZWin.InUse();
        public bool Locked() => false;   // (Windows is not asked: its runs are as they were)
        public void KeepAwake(bool wake = true) => ZWin.SetThreadExecutionState(3);   // (system and display required: the idle clock starts over, so nothing is left behind)
        public void LetSleep() { }
        public void FillScreen(uint pid, string screen) { }   // (asked for Linux build packs only: play)
        public int PrimaryHz() => Screens.PrimaryHz();
        public int[] AllHz() => Screens.AllHz();
        public void SaveShot(int pid, string path, Action<Action> withoutOverlay, Action<string> say, Action<string> error) => Shots.Save(pid, path, withoutOverlay, say, error);
        public Action KeepPicture(int pid, string png, System.Drawing.Size drawn, Func<int> moment, out string why) => Shots.Keep(pid, png, drawn, moment, out why);
        public double PictureDelay => 0.02;   // (the window's next frame, about)
    }

    sealed class WindowsCards : ICards
    {
        public List<Card> All() => Gpu.Cards();
        public string NvidiaSmi { get { var f = System.IO.Path.Combine(Environment.GetEnvironmentVariable("windir") ?? @"C:\Windows", "System32", "nvidia-smi.exe"); return System.IO.File.Exists(f) ? f : null; } }
        public Card Main() => Gpu.Main();
        public Card GameCard(int pid) => Gpu.GameCard(pid);
        public Thread Record(Card c, int seconds, int everyMs, string file, Func<bool> stop) => Gpu.Record(c, seconds, everyMs, file, stop);
        public string[] DriverCacheDirs(Card c) => Gpu.DriverCacheDirs(c);
        public long DriverCacheBytes(Card c) => Gpu.DriverCacheBytes(c);
        public List<Dictionary<string, object>> Describe() => Gpu.Describe();
        public IEnumerable<string> DriverSays() => DirectXSays.Ask();
        // The game draws on the PC's fast graphics card: Windows' own choice for one program (Settings, Display, Graphics,
        // "High performance"), set for this exe unless the person already chose for it. True when it was set now.
        public string Detour() => null;   // (Windows shows a game on the card its screen is on, and is not asked)
        sealed class CardNow : ICardReader
        {
            readonly Card card; readonly GpuEngines keep = new GpuEngines();
            public CardNow(Card c) { card = c; }
            public CardReading Now() => Gpu.Read(card, keep);
            public void Dispose() { }
        }
        public ICardReader Reader(Card c) => new CardNow(c);
        public string ShaderHeap(string exe) => NvHeap.Look(exe);
        public bool PreferFast(string exe)
        {
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences")) { if (k.GetValue(exe) != null) return false; File.AppendAllText(ChosenFile, exe + "\n"); k.SetValue(exe, Fast); return true; } } catch { return false; }
        }
        // The Lab's choices taken back: when it closes, and at its start for a time it did not close. (Windows asks for one when a game starts.)
        // A choice for a build in the Lab's own folder is taken for the Lab's too: before 3.2 it kept no list.
        const string Fast = "GpuPreference=2;"; static string ChosenFile => Lab.R("card-choices.txt");
        public void ForgetFast()
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences", true); var mine = File.Exists(ChosenFile) ? File.ReadAllLines(ChosenFile) : new string[0]; var builds = Lab.Builds.TrimEnd('\\') + "\\";
            if (k != null) foreach (var exe in k.GetValueNames().Where(n => mine.Contains(n, StringComparer.OrdinalIgnoreCase) || !OtherLab.Borrowed(builds) && n.StartsWith(builds, StringComparison.OrdinalIgnoreCase))) if (k.GetValue(exe) as string == Fast) k.DeleteValue(exe, false);
            if (File.Exists(ChosenFile)) File.Delete(ChosenFile);
        }
    }

    sealed class WindowsAdminHelper : IAdminHelper
    {
        public bool Running() => Ltl.Helper.Running();
        public bool Ensure() => Ltl.Helper.Ensure();
        public string Problem => Ltl.Helper.Problem;
        public string Recorder() => null;   // (the helper has the rights already)
        public string Request(string kind, IEnumerable<string> lines, int timeoutMs) => Ltl.Helper.Request(kind, lines, timeoutMs);
        public string PresentMon() => Ltl.Helper.PresentMon();
    }
}
