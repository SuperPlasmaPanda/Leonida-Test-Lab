// Programs started by the Lab on Linux: a native build, its shader preparation, a tool. All that one start brings up is
// known by a mark in its environment (LTL_START=<id>), which every program hands to those it starts: so a build whose
// launcher script starts the game, or that starts helpers, is ended whole, and no other program of this PC ever is.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ltl
{
    sealed class LinuxStart : IChild
    {
        const string Mark = "LTL_START";
        [DllImport("libc", SetLastError = true)] static extern int kill(int pid, int signal);
        [StructLayout(LayoutKind.Sequential)] struct Limit { public ulong soft, hard; }
        [DllImport("libc", SetLastError = true)] static extern int prlimit(int pid, int what, IntPtr set, out Limit now); [DllImport("libc", SetLastError = true)] static extern int prlimit(int pid, int what, ref Limit set, IntPtr now);
        // A crashed program's memory is written to a file only as far as its own limit allows, and that is 0 on most systems: a
        // game may keep as much as the Lab keeps of it (Crash.DumpLimit). A bigger one the system cuts or throws away; the Lab's
        // own small dump is made meanwhile, whatever the size.
        static void KeepDump(int pid, string mark) { MayKeepDump(pid); SmallDump.Watch(pid, MayKeepDump, () => Marked(mark)); }
        static void MayKeepDump(int pid)
        {
            const int core = 4; if (prlimit(pid, core, IntPtr.Zero, out var l) != 0 || l.soft >= (ulong)Crash.DumpLimit || l.hard < (ulong)Crash.DumpLimit) return;
            l.soft = (ulong)Crash.DumpLimit; prlimit(pid, core, ref l, IntPtr.Zero);
        }
        // A game opens thousands of files at once (its archives, cached textures), and many systems allow a program 1024 unless it asks for
        // more: nativ64 needs 8192 and closed after some minutes without them. As many as its hard limit allows, up to 65536.
        static void MayOpenFiles(int pid)
        {
            const int files = 7; const ulong enough = 65536; if (prlimit(pid, files, IntPtr.Zero, out var l) != 0 || l.soft >= enough || l.soft >= l.hard) return;
            l.soft = Math.Min(enough, l.hard); prlimit(pid, files, ref l, IntPtr.Zero);
        }
        static readonly List<LinuxStart> all = new List<LinuxStart>();
        readonly Process p; readonly StreamWriter to, errTo; int? exit; readonly CountdownEvent read;   // (read: its output and its errors, each to their end)
        public string Id16 { get; } = Guid.NewGuid().ToString("N");
        public int Id { get; }

        // Started for a test, or to start its game: not a tool, and not a game the person plays.
        public bool Own { get; }
        // Every program such starts brought up that still runs: a launcher may be gone long before the game it started.
        public static List<int> Owned()
        {
            HashSet<string> marks; lock (all) marks = all.Where(x => x.Own).Select(x => Mark + "=" + x.Id16).ToHashSet(); return marks.Count == 0 ? new List<int>() : Running(env => env.Any(marks.Contains));
        }

        // The start a program belongs to: by its own id, or by the mark (a game its launcher script started).
        public static LinuxStart Of(int pid)
        {
            lock (all) { var s = all.LastOrDefault(x => x.Id == pid); if (s != null) return s; }
            var env = LinuxProcesses.Variables(pid); if (env == null) return null; lock (all) return all.LastOrDefault(x => env.Contains(Mark + "=" + x.Id16));
        }

        // (without the desktop's answer the game starts all the same: only its window is then not known for sure)
        static void Listen() { try { WaylandWindows.Desktop(); } catch (Exception e) when (e is IOException || e is TimeoutException || e is System.Net.Sockets.SocketException) { Diagnostics.Skipped(e); } }
        // game: it, or what it starts, draws: it then gets the card, the frame timer and the shader folder (GameSettings).
        public LinuxStart(string exe, string args, string dir, string outFile, string errFile, string envBlock, bool game, string load)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = dir };
            // (a tool ends by itself when nobody reads it any more; a game plays on when the Lab is closed)
            if (!game) Sys.EndsWithItsReader(psi);
            if (envBlock != null) { psi.Environment.Clear(); foreach (var e in envBlock.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries)) { int i = e.IndexOf('=', 1); if (i > 0) psi.Environment[e.Substring(0, i)] = e.Substring(i + 1); } }
            Own = game; psi.Environment[Mark] = Id16; if (game) { Listen(); GameSettings.Add(psi.Environment, exe, load); }   // (the desktop is listened to from here: a window that comes from now on may be the game's)
            to = Open(outFile); errTo = Open(errFile); p = new Process { StartInfo = psi };
            read = new CountdownEvent(2); p.OutputDataReceived += (s, e) => { if (e.Data == null) read.Signal(); else Line(to, e.Data); }; p.ErrorDataReceived += (s, e) => { if (e.Data == null) read.Signal(); else Line(errTo, e.Data); };
            try { MayRun(exe); p.Start(); } catch { to.Dispose(); errTo.Dispose(); throw; }
            Id = p.Id; if (game) { KeepDump(Id, Id16); MayOpenFiles(Id); } p.StandardInput.Close(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); lock (all) all.Add(this);
        }
        // (the system itself says only "Permission denied")
        static void MayRun(string exe)
        {
            const UnixFileMode run = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            if (!OperatingSystem.IsWindows() && File.Exists(exe) && (File.GetUnixFileMode(exe) & run) == 0) throw new UnauthorizedAccessException($"{U.Leaf(exe)} isn't allowed to run as a program: right-click it, open its properties and allow that, or type chmod +x {U.Quote(exe)} in a terminal");
        }
        // A game started for playing: its output is its caller's.
        LinuxStart(Process started, string mark) { p = started; Id16 = mark; Id = p.Id; lock (all) all.Add(this); }
        public static Process Play(ProcessStartInfo psi, string load, Action<string> line = null)
        {
            var mark = Guid.NewGuid().ToString("N"); psi.Environment[Mark] = mark; Listen(); GameSettings.Add(psi.Environment, psi.FileName, load);
            var p = new Process { StartInfo = psi }; bool read = line != null && psi.RedirectStandardOutput;
            if (read) { DataReceivedEventHandler got = (s, e) => { if (e.Data != null) line(e.Data); }; p.OutputDataReceived += got; p.ErrorDataReceived += got; }
            MayRun(psi.FileName); p.Start(); if (read) { p.BeginOutputReadLine(); if (psi.RedirectStandardError) p.BeginErrorReadLine(); }
            KeepDump(p.Id, mark); MayOpenFiles(p.Id); new LinuxStart(p, mark); return p;
        }
        // (read by others while it is written)
        static StreamWriter Open(string file) => new StreamWriter(new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true };
        // (a full drive loses the line, never the test: a mistake on the thread that reads would end the whole Lab, and a game nobody reads stands still)
        static void Line(StreamWriter w, string line) { lock (w) { try { w.WriteLine(line); } catch (ObjectDisposedException) { } catch (IOException skipped) { Diagnostics.Skipped(skipped); } } }
        static void Close(StreamWriter w) { if (w != null) lock (w) { try { w.Dispose(); } catch (IOException skipped) { Diagnostics.Skipped(skipped); } } }   // (it writes what is left first)

        public List<int> Programs() => Marked();
        // (one of them: told without looking at every program of the PC)
        public bool Has(int pid) => LinuxProcesses.Variables(pid) is { } env && env.Contains(Mark + "=" + Id16) && Os.Processes.Alive(pid);
        List<int> Marked() => Marked(Id16);
        static List<int> Marked(string mark) => Running(env => env.Contains(Mark + "=" + mark));
        static List<int> Running(Func<string[], bool> so)
        {
            var l = new List<int>(); foreach (var d in Sys.Folders("/proc")) if (int.TryParse(Path.GetFileName(d), out var pid)) { var env = LinuxProcesses.Variables(pid); if (env != null && so(env) && Os.Processes.Alive(pid)) l.Add(pid); }
            return l;
        }
        public bool HasExited => exit != null || p.HasExited;
        // (a program ended by a signal: 128 and the signal, 139 for a crash. Its last lines are waited for, but not for long: a helper
        //  it left running, such as a crash reporter, holds its output open for as long as it lives, and .NET's own wait lasts that long)
        public int ExitCode { get { if (exit == null) { while (!p.WaitForExit(int.MaxValue)) { } read?.Wait(2000); exit = p.ExitCode; } return exit.Value; } }
        public int? ExitCodeWithin(int ms) { if (exit == null && !(p.HasExited || (ms > 0 && p.WaitForExit(ms)))) return null; return ExitCode; }
        public void Kill() => End();
        public string End()
        {
            for (int round = 0; round < 30; round++) { var left = Marked(); if (left.Count == 0) return "ended"; foreach (var x in left) kill(x, 9); Thread.Sleep(100); }
            return $"{Marked().Count} of its programs could not be ended";
        }
        public void Dispose() { if (HasExited) { lock (all) all.Remove(this); Close(to); Close(errTo); } }
    }

    // What the Lab adds to a game's environment on Linux.
    static class GameSettings
    {
        // load: a library that goes into the game with it: the Lab's card timer, the only one there is here (a Vulkan layer, as the frame timer).
        public static void Add(IDictionary<string, string> env, string exe, string load)
        {
            if (load != null && load != FrameLayer.UnpackedCardTimer()) throw LinuxPlatform.Not("putting " + load + " into a game");
            var card = Os.Cards.Main(); OnCard(env, card); FrameLayer.Add(env, cardTimer: load != null);
            // NVIDIA's driver opens no Wayland window on a desktop that another card draws (its Vulkan then says "out of date" to
            // every picture asked for): the game is given X11 alone, which works there.
            if (LinuxCards.ByNvidia(card) && X11Windows.Here && DesktopCard() is string vendor && vendor != "0x10de") { env.Remove("WAYLAND_DISPLAY"); env["XDG_SESSION_TYPE"] = "x11"; }
            // (the build's cache folder of this run, as the runner names it for every system)
            var cache = env.TryGetValue("LOCALAPPDATA", out var c) && c.StartsWith("/") ? c : Path.Combine(Lab.Cache, Engine.CacheName(Path.GetDirectoryName(exe)));
            env.Remove("LOCALAPPDATA"); Shaders(env, cache);
        }
        // The maker's number of the card that draws the desktop; null: not told (no Wayland desktop).
        internal static string DesktopCard()
        {
            ulong n; try { n = WaylandWindows.Desktop()?.Card() ?? 0; } catch (Exception e) when (e is IOException || e is TimeoutException) { return null; } if (n == 0) return null;
            ulong major = (n >> 8 & 0xfff) | (n >> 32 & ~0xffful), minor = (n & 0xff) | (n >> 12 & ~0xfful); return Sys.Text($"/sys/dev/char/{major}:{minor}/device/vendor")?.Trim();
        }
        // Only this card is shown to the game: other makers' Vulkan drivers are not loaded at all, and among cards of one
        // Mesa driver only this one is listed. (With an old second card in the PC, a game that takes the first card it is
        // told of would else draw on that one.)
        internal static void OnCard(IDictionary<string, string> env, Card c)
        {
            if (c == null) return;
            bool nvidias = LinuxCards.ByNvidia(c); var driver = nvidias ? "nvidia*" : c.Vendor == "nvidia" ? "nouveau*" : c.Vendor == "amd" ? "radeon*" : c.Vendor == "intel" ? "intel*" : null; if (driver != null) env["VK_LOADER_DRIVERS_SELECT"] = driver;
            env["MESA_VK_DEVICE_SELECT"] = $"{c.VendorId:x4}:{c.DeviceId:x4}!";
            if (nvidias) { env["__NV_PRIME_RENDER_OFFLOAD"] = "1"; env["__GLX_VENDOR_LIBRARY_NAME"] = "nvidia"; }   // (the same for OpenGL)
        }
        // Everything that keeps compiled shaders keeps this build's in the build's own folder: its own cache (Linux programs
        // ask for it by XDG_CACHE_HOME), and the graphics driver's.
        static void Shaders(IDictionary<string, string> env, string cache)
        {
            var driver = Path.Combine(cache, "driver"); Directory.CreateDirectory(driver);
            // (told by other players of NVIDIA's 620 drivers, 6 Dec 2026, not seen here: past 4 GB the driver stores no new shader, and builds them again at every start)
            var size = new DirectoryInfo(driver).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            if (size >= 3.8 * (1L << 30)) Runner.Event($"the driver's shader cache of this build holds {size / (double)(1L << 30):0.0} GB: NVIDIA's driver may store no new shaders past 4 GB. If its shaders are built again at every start, delete {driver} and warm the build up once"); env["XDG_CACHE_HOME"] = cache;
            env["__GL_SHADER_DISK_CACHE"] = "1"; env["__GL_SHADER_DISK_CACHE_PATH"] = driver; env["__GL_SHADER_DISK_CACHE_SKIP_CLEANUP"] = "1";   // NVIDIA's (never thinned out: it would compile again in a timed run)
            env["MESA_SHADER_CACHE_DIR"] = driver; env["MESA_SHADER_CACHE_MAX_SIZE"] = "100G";                                                     // AMD's and Intel's (it keeps 1 GB otherwise and throws older ones away)
        }
    }

    // The games the Lab started, kept in a file over a restart. A process id with its start time is one program for good.
    public sealed class LinuxOwnGames : IOwnGames
    {
        readonly Dictionary<int, long> games = new Dictionary<int, long>(); string file;
        public void Add(int pid) { lock (games) { var t = Os.Processes.StartTicks(pid); if (t == 0) return; games[pid] = t; Save(); } }
        public bool Is(int pid) { lock (games) return games.TryGetValue(pid, out var t) ? Os.Processes.StartTicks(pid) == t : LinuxStart.Of(pid) is { Own: true }; }
        public List<int> Pids() { lock (games) return games.Keys.Where(Is).Concat(LinuxStart.Owned()).Distinct().ToList(); }
        public string Ticket(int pid) { lock (games) return pid + " " + games.GetValueOrDefault(pid); }
        public void Keep(string file)
        {
            lock (games)
            {
                this.file = file;
                if (File.Exists(file)) foreach (var p in File.ReadAllLines(file).Select(l => l.Split(' ')).Where(p => p.Length == 2)) if (int.TryParse(p[0], out var pid) && long.TryParse(p[1], out var t) && t != 0 && Os.Processes.StartTicks(pid) == t) games[pid] = t;
                Save();
            }
        }
        void Save() { if (file == null) return; Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllLines(file, games.Where(g => Os.Processes.StartTicks(g.Key) == g.Value).Select(g => g.Key + " " + g.Value)); }
    }
}
