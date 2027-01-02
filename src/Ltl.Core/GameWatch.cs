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
//  - compiling is told by the CPU threads the game keeps busy (CompileCores), not its share of the whole PC: a build
//    compiling with two workers kept 2-3 threads busy, 20% of a 12-thread PC (VODKA 0.7.3, 15 Dec 2026), and a start
//    screen waiting for a button keeps under one busy (0.4-0.6 on the same PC). Whether a run past its time limit is
//    still making shaders is decided from its shader caches (CacheWatch), not from this state alone.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    class GameSample
    {
        public double T, Cpu = -1, Threads = Environment.ProcessorCount, Gpu, Vram = -1, Write = -1, Read = -1, Shader = -1, Others;   // seconds; % of the whole PC; %; MB; MB/s written and read, and written to the shader caches (-1: not known); CPU threads the game's other programs keep busy (read until it draws)
        public bool Alive = true, Window, Hung, Beside;   // (Beside: shaders are made before the game draws, by GameWatch.Add)
        public double Cores => Cpu < 0 ? -1 : Cpu * Threads / 100;   // CPU threads kept busy (Cpu is % of the whole PC; Threads: its logical processors)
        public double Change = -1, Flat = -1;   // the newest screenshot against the one before (0-255), and how flat it is; -1: none yet
    }

    class GameWatch
    {
        // (CompileWrite: set from the batch of 12 Dec 2026: 15 runs with built shaders wrote 0.00-0.05 MB/s in the world)
        // Disk writes alone are not shaders: a build may keep other data on disk while it plays (VODKA 0.9.0 wrote 63 MB/s of
        // unpacked game files on a flight that made 3 MB of shaders; Tequila 0.5.1 2.8 MB/s with 1.6 MB). So the shader caches must
        // have grown too (ShaderWrite, the mean over the same seconds; 20 Dec 2026, flights of 67 s: 0.02-0.05 MB/s on those two,
        // 0.16 and 0.33 on two that were compiling). Where a build keeps its shaders not known: the disk writes decide alone.
        public const double ShaderWrite = 0.08;
        public static bool Making(double write, double shader) => write >= CompileWrite && (shader < 0 || shader >= ShaderWrite);
        static bool Making(IList<GameSample> s) => Making(Median(s.Select(x => x.Write)), MeanShader(s));
        static double MeanShader(IEnumerable<GameSample> s) => s.Where(x => x.Shader >= 0).Select(x => x.Shader).DefaultIfEmpty(-1).Average();
        // While timed, the amount decides, not the mean: a settled build writes no shader at all then, and a few files made in one
        // second are a hitch in the lows but next to nothing over 44 s (24 Dec 2026: three runs too slow with 0.07, 0.25 and 0.46 MB; all
        // the clean runs of the same two builds 0.00).
        public const double ShadersWhileTimed = 0.05;
        public double ShaderMb(double from, double to)
        {
            double mb = 0, before = 0, over = 0;
            for (int i = 1; i < seen.Count; i++)
                if (seen[i - 1].T >= from && seen[i].T <= to)
                {
                    double dt = seen[i].T - seen[i - 1].T, wrote = seen[i].Write < 0 ? double.PositiveInfinity : seen[i].Write * dt;
                    if (seen[i].Shader > 0) { double grew = seen[i].Shader * dt, its = Math.Min(grew, before + wrote); mb += its; over += grew - its; }
                    before = wrote;
                }
            // (the graphics driver keeps one cache for every program: no more than the game itself wrote just then, in this reading or the
            //  one before, can be the game's. In the three runs above it had, in each reading, but for 0.01 MB in all. Over the whole
            //  timing that said nothing: a game writes 0.3 to 1 MB of other things in 44 s)
            return mb + Math.Min(over, 0.01);
        }
        public bool Compiled(double from, double to) => ShaderMb(from, to) >= ShadersWhileTimed || Making(seen.Where(s => s.T >= from && s.T <= to).ToList());
        // The same over the parts of a flight: what was made between them hurt no frame.
        public bool Compiled(IList<(double From, double To)> parts) => parts.Sum(p => ShaderMb(p.From, p.To)) >= ShadersWhileTimed || parts.Any(p => Making(seen.Where(s => s.T >= p.From && s.T <= p.To).ToList()));
        // The numbers behind it, in words.
        public string Written(double from, double to) => Written(new[] { (from, to) });
        public string Written(IList<(double From, double To)> parts)
        {
            var then = seen.Where(s => parts.Any(p => s.T >= p.From && s.T <= p.To)).ToList();
            return $"{Median(then.Select(s => s.Write)):0.0} MB/s written to disk" + (MeanShader(then) < 0 ? "" : $", {parts.Sum(p => ShaderMb(p.From, p.To)):0.00} MB in all to the shader caches");
        }
        public Func<long> ShaderBytes; long shader0 = -1;   // (CacheWatch's count, read with each Take)
        // The desktop needs some hundred MB of the card too: past this share the card is as good as full.
        internal static bool CardNearlyFull(double heldMb, double cardMb) => cardMb > 1000 && heldMb >= 0.92 * cardMb;
        public const double MovingMin = 20, CompileWrite = 0.3, CompileCores = 1.5, WorldVram = 3000, WorldGpu = 40, SureGpu = 80, TurningGpu = 20, QuietCpu = 12, QuietRead = 0.2;
        public const int MovingShots = 6;

        IGameMeter meter;   // (opened with the first reading: a recording played back needs none)
        readonly List<GameSample> seen = new List<GameSample>(); readonly List<double> changes = new List<double>();
        long cpu0 = -1; int pid0; ulong write0, read0; DateTime at0; double[] picture; double change = -1, flat = -1;
        public string State = "starting";
        public double? WorldAt; public string WorldWhy = ""; int worldHits;
        public GameSample Last => seen.Count > 0 ? seen[seen.Count - 1] : null;
        public bool Moving => changes.Count >= MovingShots && changes.Skip(changes.Count - MovingShots).All(c => c >= MovingMin);

        // The card draws what turns. Loading pictures that take turns on the screen change as much as a turning camera does, but
        // cost the card nothing (nativ64, 21 Dec 2026: 0-12% busy through six of them, and a warm-up ended while still loading).
        // Where the card's load cannot be read, the pictures decide alone. And while the game neither computes nor reads, nothing is being
        // loaded, so what turns is the world, however little a strong card has to do for it.
        bool CardDraws { get { var g = seen.Skip(Math.Max(0, seen.Count - MovingShots)).Where(x => x.Gpu >= 0).Select(x => x.Gpu).ToList(); return g.Count == 0 || Median(g) >= TurningGpu; } }

        const double LoadingCores = 0.5;
        bool NothingLoads { get { var g = seen.Skip(Math.Max(0, seen.Count - 2 * MovingShots)).Where(x => x.Cores >= 0 && x.Read >= 0).ToList(); return g.Count >= MovingShots && g.All(x => x.Cores < LoadingCores && x.Read < QuietRead); } }

        // The video memory the game held longest before now (its start screen's): the busiest 100 MB step, 10 s or more.
        public double Plateau()
        {
            var g = seen.Take(Math.Max(0, seen.Count - 5)).Where(s => s.Vram > 200).GroupBy(s => Math.Round(s.Vram / 100)).OrderByDescending(x => x.Count()).FirstOrDefault();
            return g != null && g.Count() >= 5 ? g.Key * 100 : 0;
        }

        // Is the game in its world? Call after each Take. Never from one sign alone: some builds hold 3 GB+ of video
        // memory with a half-busy card on their start screen (GIMZZY: 3.4 GB, 45-53%). The world is: that much memory
        // and a busy card, three readings in a row, AND one more sign: the build's own draw count (when its window
        // title has one), a card 80%+ busy, or far more memory than the start screen held, no longer growing (loading
        // is over). Or the picture has been turning for six screenshots while the card draws. (Memory and card alone, however long, is not
        // enough: GIMZZY compiled on its start screen for 3 min looking just like that.)
        public void CheckWorld(bool drawsKnown, bool drawsOk)
        {
            var s = Last; if (WorldAt != null || s == null || !s.Alive) return;
            double prev = seen.Count > 1 ? seen[seen.Count - 2].Vram : -1, start = Plateau();
            bool baseOk = s.Vram >= WorldVram && s.Gpu >= WorldGpu && (!drawsKnown || drawsOk);
            bool grown = start > 0 && s.Vram >= 1.8 * start && prev > 0 && Math.Abs(s.Vram - prev) <= 0.05 * s.Vram;
            worldHits = baseOk && ((drawsKnown && drawsOk) || s.Gpu >= SureGpu || grown) ? worldHits + 1 : 0;
            string card = $"the game holds {s.Vram / 1024:0.0} GB of video memory, its graphics card {s.Gpu:0}% busy";
            if (worldHits >= 3) WorldWhy = card;
            else if (Moving && (CardDraws || NothingLoads) && (!drawsKnown || drawsOk)) WorldWhy = "its picture has been turning for six screenshots";
            else return;
            WorldAt = s.T;
        }

        // Nothing is being made any more: the game's disk writes since `from` (compiled shaders go to a cache) are low over
        // the last 20 s, or as high as in the 20 s before (a build that always writes, its log for one: frontier wrote 3 MB/s).
        public bool Settled(double from)
        {
            if (Last == null) return false; double now = Last.T;
            var a = seen.Where(s => s.T >= from && s.T > now - 20 && s.Write >= 0).ToList(); if (a.Count < 5) return false;
            double m1 = Median(a.Select(s => s.Write)); if (!Making(a)) return true;
            var b = seen.Where(s => s.T >= from && s.T > now - 40 && s.T <= now - 20 && s.Write >= 0).Select(s => s.Write).ToList(); if (b.Count < 5) return false;
            double m0 = Median(b); return Math.Abs(m1 - m0) <= 0.3 * m0;
        }
        public double MedianWrite(double from, double to) => Median(seen.Where(s => s.T >= from && s.T <= to).Select(s => s.Write));

        // For how many seconds, up to now, a reading in a row has matched: the newest back to the first that does not.
        double For(Func<GameSample, bool> ok) { int i = seen.Count - 1; while (i >= 0 && ok(seen[i])) i--; return seen.Count == 0 || i == seen.Count - 1 ? 0 : seen[seen.Count - 1].T - seen[Math.Max(0, i)].T; }
        // Quiet: next to no CPU, nothing read or written, the picture not turning: a start screen waiting for a button.
        // Kept strict on purpose: LarpCity compiled for 25 min at 22% CPU, reading 1 MB/s, with a still picture. A game
        // that may be working is never closed for being quiet (its time limit still ends it).
        // Before the game draws, other programs of the build's can make its shaders while its own does nothing (Golden Hour's first window: 0.6 to
        // 1.9 MB/s): that is no quiet either. Once it draws, only what it writes itself counts: another program may fill the driver's cache.
        // Little can be written meanwhile, where the driver keeps the shaders in one big file made at once (Nerr 7.2, 27 Dec 2026: 0.0003 to 0.003 MB/s of a
        // list that grew at every reading, for 100 s; the key that came after a quiet minute ended it at 43%). So a cache that keeps growing counts as well.
        const int GrowingOf = 10, Growing = 5;
        // And none may be written at all until the end: Engine Hook Enhanced 3.3 (1 Jan 2027) prepares in a second program of its own, 10 threads busy for over 5 min
        // while its first did nothing, and was closed for it. So another program of the same start at work counts too.
        static bool MadeBeside(GameSample s) => s.Beside;
        bool IsMadeBeside(GameSample s) => !StartWindow.Drawn(s.Vram) && (s.Others >= LoadingCores || s.Shader >= ShadersWhileTimed || s.Shader > 0 && seen.Skip(seen.Count - GrowingOf).Count(x => x.Shader > 0) >= Growing);
        public bool ShadersMadeBeside(double seconds) => seen.Any(s => s.T > Last.T - seconds && MadeBeside(s));
        public double QuietFor() => For(s => s.Alive && !MadeBeside(s) && s.Cpu >= 0 && s.Cpu < QuietCpu && s.Gpu < WorldGpu && s.Write < CompileWrite && s.Read < QuietRead && s.Change < MovingMin);
        // Dead: the window does not answer and the program uses no CPU (a game busy compiling can stop answering, but it works).
        public double DeadFor() => For(s => s.Alive && s.Hung && !MadeBeside(s) && s.Cpu >= 0 && s.Cpu < 2);

        // A picture as 32x18 grey values: enough to tell a still screen from a turning camera.
        public static double[] Small(string file)
        {
            using (var src = Os.Pictures.Open(file)) using (var t = src.Small(32, 18, Shrink.Plain))
            { var a = new double[576]; for (int y = 0; y < 18; y++) for (int x = 0; x < 32; x++) { var c = t.Pixel(x, y); a[y * 32 + x] = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B; } return a; }
        }
        public static double Change(double[] a, double[] b) { double d = 0; for (int i = 0; i < a.Length; i++) d += Math.Abs(a[i] - b[i]); return d / a.Length; }
        public static double Flatness(double[] a) { double m = a.Average(); return Math.Sqrt(a.Sum(v => (v - m) * (v - m)) / a.Length); }

        // A screenshot was saved: how much it differs from the one before.
        public void Shot(string file)
        {
            try { var p = Small(file); flat = Flatness(p); if (picture != null) { change = GameWatch.Change(picture, p); changes.Add(change); } picture = p; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }

        // One reading (every 2 s or so) and the state it gives.
        // light: while the run is timed. Only the game's own CPU time and disk bytes are read (two cheap calls on its
        // process); its window and the graphics counters are left alone, and the card's last reading is kept. Since
        // the watch ran through the timed seconds (12 Dec 2026), three of five builds froze for a second now and then.
        public GameSample Take(int pid, IntPtr window, double secs, bool light = false)
        {
            var s = new GameSample { T = secs, Alive = Os.Processes.Alive(pid), Window = window != IntPtr.Zero, Hung = !light && window != IntPtr.Zero && Os.Windows.NotAnswering(window), Change = change, Flat = flat };
            if (s.Alive)
            {
                meter = meter ?? Os.Counters.Meter();
                if (pid != pid0) { cpu0 = -1; pid0 = pid; }   // (another process now, the game after its launcher: no deltas across the two)
                var now = DateTime.UtcNow; double dt = (now - at0).TotalSeconds;
                if (meter.Used(pid, out var use))
                {
                    if (cpu0 >= 0 && dt > 0.2) { s.Cpu = Math.Min(100, (use.CpuTicks - cpu0) / 1e5 / dt / Environment.ProcessorCount); s.Write = (use.WriteBytes - write0) / 1048576.0 / dt; s.Read = (use.ReadBytes - read0) / 1048576.0 / dt; }
                    long sb = ShaderBytes?.Invoke() ?? -1; if (sb >= 0 && shader0 >= 0 && cpu0 >= 0 && dt > 0.2) s.Shader = (sb - shader0) / 1048576.0 / dt; shader0 = sb;
                    cpu0 = use.CpuTicks; write0 = use.WriteBytes; read0 = use.ReadBytes; at0 = now;
                }
                if (!light && !StartWindow.Drawn(Last?.Vram ?? 0)) s.Others = OthersBusy(pid, dt);
                if (light) { s.Gpu = Last?.Gpu ?? 0; s.Vram = Last?.Vram ?? 0; }
                else try { s.Gpu = CleanGpu(meter.GpuBusy(pid), Last); s.Vram = meter.VramMb(pid); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            return Add(s);
        }
        // The CPU threads kept busy, since the reading before, by what else runs of the Lab's own starts: the game's second programs.
        Dictionary<int, long> others = new Dictionary<int, long>();
        double OthersBusy(int pid, double dt)
        {
            var now = new Dictionary<int, long>(); double busy = 0;
            foreach (var p in Os.OwnGames.Pids()) if (p != pid && meter.Used(p, out var use)) { now[p] = use.CpuTicks; if (dt > 0.2 && others.TryGetValue(p, out var before)) busy += (use.CpuTicks - before) / 1e7 / dt; }
            others = now; return busy;
        }
        // (Windows' counter now and then gives a huge number for one reading, 1e13 seen: the reading before is used)
        public static double CleanGpu(double v, GameSample before) => v > 200 || double.IsNaN(v) ? (before?.Gpu ?? 0) : Math.Min(100, Math.Max(0, v));
        // A reading goes in (Take's own, or a recorded one played back by the self test). 1000 are kept: half an hour.
        public GameSample Add(GameSample s, double? shotChange = null)
        {
            if (shotChange != null) { changes.Add(shotChange.Value); s.Change = shotChange.Value; }
            seen.Add(s); if (seen.Count > 1000) seen.RemoveAt(0);
            s.Beside = IsMadeBeside(s);
            State = Classify(seen, changes, WorldAt != null);
            return s;
        }
        // How a run went, in one line, from its state recording (the rows of <run>-state.csv): how long each state
        // lasted and how much the game wrote to disk (compiled shaders are written; a build with a full cache writes little).
        public static string Summary(IList<string> csv)
        {
            var secs = new Dictionary<string, double>(); double last = 0, written = 0, shaders = -1, world = -1;
            foreach (var line in csv.Skip(1))
            {
                var c = line.Split(','); if (c.Length < 7 || !U.TryD(c[0], out var t)) continue; double dt = Math.Max(0, t - last); last = t;
                secs[c[1]] = (secs.TryGetValue(c[1], out var s) ? s : 0) + dt; if (U.TryD(c[6], out var w)) written += w * dt; if (c.Length > 12 && U.TryD(c[12], out var sh)) shaders = Math.Max(0, shaders) + sh * dt;
                if (world < 0 && c[1].StartsWith("in game")) world = t;
            }
            if (last <= 0) return null;
            return (world >= 0 ? $"in the world after {world:0} s" : "never reached the world") + "; " + string.Join(", ", secs.Where(k => k.Value >= 2).OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value:0} s")) + $"; {written:0} MB written to disk" + (shaders < 0 ? "" : $", {shaders:0.#} MB of it shaders");
        }
        public void Close() { meter?.Dispose(); meter = null; }

        static double Median(IEnumerable<double> v) { var l = v.Where(x => x >= 0).OrderBy(x => x).ToList(); return l.Count == 0 ? -1 : l[l.Count / 2]; }

        // The state from the last 20 s of readings and the last screenshots' changes. No side effects: tested by the self test.
        public static string Classify(IList<GameSample> seen, IList<double> changes, bool world = false)
        {
            if (seen.Count == 0) return "starting";
            var last = seen[seen.Count - 1]; if (!last.Alive) return "closed";
            var recent = seen.Where(s => s.T >= last.T - 20).ToList(); var short10 = recent.Where(s => s.T >= last.T - 10).ToList();
            double cpu = Median(recent.Select(s => s.Cpu)), cores = Median(recent.Select(s => s.Cores)), gpu = Median(recent.Select(s => s.Gpu)), write = Median(recent.Select(s => s.Write)), vram = last.Vram;
            var lastShots = changes.Skip(Math.Max(0, changes.Count - MovingShots)).ToList();
            // frozen: the window has not answered for 10 s; or nothing at all is happening (no CPU, no card, the same picture)
            if (short10.Count >= 3 && short10.All(s => s.Hung)) return "frozen";
            if (recent.Count >= 8 && cpu >= 0 && cpu < 1 && gpu < 2 && lastShots.Count >= 2 && lastShots.All(c => c < 0.5)) return "frozen";
            if (!last.Window) return "starting";
            bool compiling = Making(write, MeanShader(recent));
            bool moving = lastShots.Count >= MovingShots && lastShots.All(c => c >= MovingMin);
            if (world || (moving && vram >= WorldVram && gpu >= WorldGpu)) return compiling ? "in game and still compiling" : "in game";
            if (compiling || cores >= CompileCores) return "compiling";
            return "menu";
        }

        // A recorded <run>-state.csv played back through the same decisions, with no game: [when the world was told, when
        // it was settled (30 s in the world at least)], -1 for never. The build's draw count is left out: the hard case.
        public static double[] Replay(string[] csv)
        {
            var head = csv[0].Split(','); Func<string, int> col = n => Array.IndexOf(head, n);
            int ct = col("time_s"), cc = col("game_cpu_pct_of_pc"), cg = col("gpu_pct"), cv = col("game_vram_mb"), cw = col("game_disk_write_mb_s"), cp = col("picture_change"), cs = col("shader_write_mb_s"), cr = col("game_disk_read_mb_s");
            Func<string, double> num = x => double.TryParse(x, System.Globalization.NumberStyles.Float, U.Inv, out var v) ? v : -1;
            var w = new GameWatch(); double ready = -1; string shot = "";
            foreach (var line in csv.Skip(1))
            {
                var p = line.Split(','); if (p.Length <= cp) continue;
                var s = new GameSample { T = num(p[ct]), Cpu = num(p[cc]), Threads = 12 /* (recorded on the 12-thread test PC) */, Gpu = CleanGpu(Math.Max(0, num(p[cg])), w.Last), Vram = num(p[cv]), Write = num(p[cw]), Read = cr >= 0 ? num(p[cr]) : -1, Shader = cs >= 0 && cs < p.Length ? num(p[cs]) : -1, Window = true };
                bool newShot = p[cp] != "" && p[cp] != shot; shot = p[cp];   // (a new screenshot shows as a new change value)
                w.Add(s, newShot ? num(p[cp]) : (double?)null); w.CheckWorld(false, false);
                if (ready < 0 && w.WorldAt != null && s.T >= w.WorldAt.Value + 30 && w.Settled(w.WorldAt.Value)) ready = s.T;
            }
            return new[] { w.WorldAt ?? -1, ready };
        }

        public const string Header = "time_s,state,answers,game_cpu_pct_of_pc,gpu_pct,game_vram_mb,game_disk_write_mb_s,game_disk_read_mb_s,picture_change,picture_flatness,game_cpu_threads_busy,cache_changes,shader_write_mb_s";
        public string Row(GameSample s, long cacheChanges = -1) => string.Join(",", new[] { ((int)s.T).ToString(), State, s.Hung ? "0" : "1", N(s.Cpu), N(s.Gpu), N(s.Vram, "0"), N(s.Write, "0.00"), N(s.Read, "0.0"), N(s.Change), N(s.Flat), N(s.Cores, "0.00"), cacheChanges < 0 ? "" : cacheChanges.ToString(), N(s.Shader, "0.000") });
        static string N(double v, string f = "0.0") => v < 0 ? "" : v.ToString(f, U.Inv);
    }
}
