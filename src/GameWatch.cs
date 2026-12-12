// What the game is doing right now, told only from signals that every build gives off: is its process there, does its
// window answer, how busy are the CPU and the graphics card, how much video memory it holds, how much it writes to disk
// (compiled shaders are written to a cache) and how much its picture changes between two screenshots. Never from a
// build's own log, window title or name, so an update to a build cannot break it.
//
// The states: starting, compiling (before the world), menu (a start screen with nothing being made), in game,
// in game and still compiling, frozen, closed.
//
// The numbers below come from the runs recorded on 9-12 Dec 2026 (80 timed runs, 5 forks):
//  - in the world with the camera turning, every screenshot 15 s apart differs by 30+ (of 255) from the one before
//    (VODKA turns slowest: 30-58); a still start screen differs by 0; a start screen with a video loop changes by
//    up to 93 but has still stretches (2-8) every loop, at most 4 screenshots apart. So: 6 in a row of 20+;
//  - a build that is done compiling writes under 0.05 MB/s; one still compiling in the world wrote 0.6-3 MB/s.
// shortcut: the CPU share that means "compiling on the start screen" (CompileCpu) is a first guess, no run recorded
// it yet; set it from the first <run>-state.csv files of real runs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;

namespace Ltl
{
    class GameSample
    {
        public double T, Cpu = -1, Gpu, Vram = -1, Write = -1, Read = -1;   // seconds; % of the whole PC; %; MB; MB/s written and read (-1: not known)
        public bool Alive = true, Window, Hung;
        public double Change = -1, Flat = -1;   // the newest screenshot against the one before (0-255), and how flat it is; -1: none yet
    }

    class GameWatch
    {
        public const double MovingMin = 20, CompileWrite = 0.5, CompileCpu = 50, WorldVram = 3000, WorldGpu = 40;
        public const int MovingShots = 6;

        [StructLayout(LayoutKind.Sequential)] struct IO { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr h, out IO io);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long create, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        readonly Dictionary<string, System.Diagnostics.PerformanceCounter> gpu = new Dictionary<string, System.Diagnostics.PerformanceCounter>();
        readonly List<GameSample> seen = new List<GameSample>(); readonly List<double> changes = new List<double>();
        long cpu0 = -1; ulong write0, read0; DateTime at0; double[] picture; double change = -1, flat = -1;
        public string State = "starting";

        // A picture as 32x18 grey values: enough to tell a still screen from a turning camera.
        public static double[] Small(string file)
        {
            using (var src = new Bitmap(file)) using (var t = new Bitmap(32, 18)) { using (var g = Graphics.FromImage(t)) g.DrawImage(src, 0, 0, 32, 18);
                var a = new double[576]; for (int y = 0; y < 18; y++) for (int x = 0; x < 32; x++) { var c = t.GetPixel(x, y); a[y * 32 + x] = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B; } return a; }
        }
        public static double Change(double[] a, double[] b) { double d = 0; for (int i = 0; i < a.Length; i++) d += Math.Abs(a[i] - b[i]); return d / a.Length; }
        public static double Flatness(double[] a) { double m = a.Average(); return Math.Sqrt(a.Sum(v => (v - m) * (v - m)) / a.Length); }

        // A screenshot was saved: how much it differs from the one before.
        public void Shot(string file)
        {
            try { var p = Small(file); flat = Flatness(p); if (picture != null) { change = GameWatch.Change(picture, p); changes.Add(change); } picture = p; } catch { }
        }

        // One reading (every 2 s or so) and the state it gives.
        public GameSample Take(int pid, IntPtr window, double secs)
        {
            var s = new GameSample { T = secs, Alive = LabProc.Alive(pid), Window = window != IntPtr.Zero, Hung = window != IntPtr.Zero && ZWin.IsHungAppWindow(window), Change = change, Flat = flat };
            if (s.Alive)
            {
                var h = OpenProcess(0x1000, false, pid);
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        var now = DateTime.UtcNow; double dt = (now - at0).TotalSeconds;
                        if (GetProcessTimes(h, out _, out _, out var k, out var u) && GetProcessIoCounters(h, out var io))
                        {
                            if (cpu0 >= 0 && dt > 0.2) { s.Cpu = Math.Min(100, (k + u - cpu0) / 1e5 / dt / Environment.ProcessorCount); s.Write = (io.WriteBytes - write0) / 1048576.0 / dt; s.Read = (io.ReadBytes - read0) / 1048576.0 / dt; }
                            cpu0 = k + u; write0 = io.WriteBytes; read0 = io.ReadBytes; at0 = now;
                        }
                    }
                    finally { CloseHandle(h); }
                }
                try { s.Gpu = PcCounters.GameGpuBusy(pid, gpu); s.Vram = PcCounters.GameVramMb(pid); } catch { }
            }
            seen.Add(s); if (seen.Count > 60) seen.RemoveAt(0);
            State = Classify(seen, changes);
            return s;
        }
        public void Close() { foreach (var c in gpu.Values) { try { c.Dispose(); } catch { } } gpu.Clear(); }

        static double Median(IEnumerable<double> v) { var l = v.Where(x => x >= 0).OrderBy(x => x).ToList(); return l.Count == 0 ? -1 : l[l.Count / 2]; }

        // The state from the last 20 s of readings and the last screenshots' changes. No side effects: tested by the self test.
        public static string Classify(IList<GameSample> seen, IList<double> changes)
        {
            if (seen.Count == 0) return "starting";
            var last = seen[seen.Count - 1]; if (!last.Alive) return "closed";
            var recent = seen.Where(s => s.T >= last.T - 20).ToList(); var short10 = recent.Where(s => s.T >= last.T - 10).ToList();
            double cpu = Median(recent.Select(s => s.Cpu)), gpu = Median(recent.Select(s => s.Gpu)), write = Median(recent.Select(s => s.Write)), vram = last.Vram;
            var lastShots = changes.Skip(Math.Max(0, changes.Count - MovingShots)).ToList();
            // frozen: the window has not answered for 10 s; or nothing at all is happening (no CPU, no card, the same picture)
            if (short10.Count >= 3 && short10.All(s => s.Hung)) return "frozen";
            if (recent.Count >= 8 && cpu >= 0 && cpu < 1 && gpu < 2 && lastShots.Count >= 2 && lastShots.All(c => c < 0.5)) return "frozen";
            if (!last.Window) return "starting";
            bool compiling = write >= CompileWrite;
            bool moving = lastShots.Count >= MovingShots && lastShots.All(c => c >= MovingMin);
            if (moving && vram >= WorldVram && gpu >= WorldGpu) return compiling ? "in game and still compiling" : "in game";
            if (compiling || cpu >= CompileCpu) return "compiling";
            return "menu";
        }

        public const string Header = "time_s,state,answers,game_cpu_pct_of_pc,gpu_pct,game_vram_mb,game_disk_write_mb_s,game_disk_read_mb_s,picture_change,picture_flatness";
        public string Row(GameSample s) => string.Join(",", new[] { ((int)s.T).ToString(), State, s.Hung ? "0" : "1", N(s.Cpu), N(s.Gpu), N(s.Vram, "0"), N(s.Write, "0.00"), N(s.Read, "0.0"), N(s.Change), N(s.Flat) });
        static string N(double v, string f = "0.0") => v < 0 ? "" : v.ToString(f, U.Inv);
    }
}
