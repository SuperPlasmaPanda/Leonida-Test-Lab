// Frame times on Linux: the Lab's own frame timer, a small Vulkan layer that sits in every game the Lab starts
// (timer/linux, with SPEC.md for the shared memory it fills). Here it is unpacked, put into a game, read while the game is
// timed, and written out as the file PresentMon writes on Windows (<run>-presentmon.csv, growing while it is timed), so
// that every number, chart and the overlay are worked out by the same code.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Threading;

namespace Ltl
{
    static class FrameLayer
    {
        const string Layer = "VK_LAYER_LTL_timer", Library = "libltl-timer.so", Manifest = "VkLayer_LTL_timer.json";
        const string CardLayer = "VK_LAYER_LTL_cardtimer", CardLibrary = "libltl-cardtimer.so", CardManifest = "VkLayer_LTL_cardtimer.json";   // (the card timer, timer/linux/ltl-cardtimer.cpp)
        const string FlightLibrary = "libltl-flight.so";   // (the camera flight for builds with no script host of their own: tools/ltl-route-bench, put in by LD_PRELOAD)
        const string DefaultDataDirs = "/usr/local/share:/usr/share";   // (what an empty XDG_DATA_DIRS means)
        static string Home => Path.Combine(Lab.AppDir, "linux");
        static readonly object one = new object(); static string unpacked; static Recording now;

        // The layers' files in Data/App, written from the Lab's own program when they are missing or another version's. A new
        // file takes the old one's name (and is not written over it), so a game that still runs keeps the one it has.
        public static string Unpacked()
        {
            lock (one)
            {
                if (unpacked != null && unpacked.StartsWith(Home) && File.Exists(unpacked)) return unpacked;
                var dir = Path.Combine(Home, "vulkan", "explicit_layer.d"); Directory.CreateDirectory(dir);
                foreach (var name in new[] { Library, Manifest, CardLibrary, CardManifest, FlightLibrary })
                {
                    Sys.Unpack(name, Path.Combine(dir, name));
                }
                return unpacked = Path.Combine(dir, Library);
            }
        }
        public static string UnpackedCardTimer() => Path.Combine(Path.GetDirectoryName(Unpacked()), CardLibrary);
        public static string UnpackedFlight() => Path.Combine(Path.GetDirectoryName(Unpacked()), FlightLibrary);
        // LD_PRELOAD parts its list at spaces too and knows no way to write one inside a path: a library in a folder like "GTA 6" is
        // never loaded, with no more than a line in the game's log. LD_LIBRARY_PATH keeps spaces, so such a library is given by its
        // name alone and its folder there.
        public static string LoadableWithSpaces(string env)
        {
            const string preload = "LD_PRELOAD=", path = "LD_LIBRARY_PATH="; if (env == null) return null;
            var all = env.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList(); int at = all.FindIndex(v => v.StartsWith(preload)); if (at < 0) return env;
            var libraries = all[at].Substring(preload.Length).Split(':'); var spaced = libraries.Where(l => l.Contains(' ') && File.Exists(l)).ToList(); if (spaced.Count == 0) return env;
            all[at] = preload + string.Join(":", libraries.Select(l => spaced.Contains(l) ? Path.GetFileName(l) : l));
            int had = all.FindIndex(v => v.StartsWith(path)); var folders = spaced.Select(Path.GetDirectoryName).Distinct().ToList();
            if (had >= 0) { if (all[had].Length > path.Length) folders.Add(all[had].Substring(path.Length)); all.RemoveAt(had); }
            all.Add(path + string.Join(":", folders)); return string.Join("\0", all) + "\0\0";
        }
        // (XDG_DATA_DIRS: every Vulkan loader looks there for layers; the newer VK_ADD_LAYER_PATH is not known to older ones)
        public static void Add(IDictionary<string, string> env, bool cardTimer = false)
        {
            Unpacked(); FrameRing.Sweep(); string With(string name, string mine, string otherwise) => (env.TryGetValue(name, out var v) && v != "" ? v : otherwise) is string had && had != "" ? had + ":" + mine : mine;
            env["XDG_DATA_DIRS"] = With("XDG_DATA_DIRS", Home, DefaultDataDirs); env["VK_INSTANCE_LAYERS"] = With("VK_INSTANCE_LAYERS", cardTimer ? CardLayer + ":" + Layer : Layer, "");   // (the card timer nearer the game: it must not time the frame timer's own stamps)
        }

        sealed class Recording { public string Label; public Thread Watch; public volatile bool Stop; }
        // The overlay's: every frame from now on, until LiveEnd or the game ends.
        const string LiveLabel = "live";
        // (the layer keeps the last frames in memory all the time: the half minute before is there at once, with the average and the lows)
        // (asked as the game starts: its frame timer is there from its first picture on, which may take minutes)
        public static string Live(int pid)
        {
            lock (one)
            {
                if (now != null && now.Watch.IsAlive) { if (now.Label != LiveLabel) return "error: a benchmark's frame timing is running"; End(); }
                string csv = Lab.R(LiveLabel + "-presentmon.csv"), done = Lab.R(LiveLabel + "-presentmon.done"); File.Delete(csv); File.Delete(done); var r = new Recording { Label = LiveLabel };
                r.Watch = new Thread(() =>
                {
                    try { FrameRing ring = null; while (!r.Stop && Os.Processes.Alive(pid) && (ring = FrameRing.Open(pid)) == null) Thread.Sleep(250); if (ring != null) Record(r, ring, pid, 7 * 24 * 3600, false, csv, done, 30); }
                    catch (Exception e) { Diagnostics.Log("overlay's frame timer", e); }   // (nothing may leave a thread of its own: it would end the Lab)
                }) { IsBackground = true, Name = "frame timer, live" };
                now = r; r.Watch.Start(); return "ok";
            }
        }
        public static string LiveEnd() { lock (one) if (now == null || now.Label != LiveLabel) return "ok"; End(); return "ok"; }
        // qpc: the frames' times are written in this PC's clock ticks (a camera flight's file is cut by them).
        public static string Start(int pid, int seconds, string label, bool qpc)
        {
            string csv = Lab.R(label + "-presentmon.csv"), done = Lab.R(label + "-presentmon.done");
            lock (one)
            {
                if (now != null && now.Watch.IsAlive && now.Label == LiveLabel) End();   // (the overlay's own look makes way for a test)
                if (now != null && now.Watch.IsAlive) return $"error: {now.Label} is still being timed";
                var ring = FrameRing.Open(pid); if (ring == null) return "error: the Lab's frame timer is not in this game (it was not started by this Test Lab, or it does not draw with Vulkan)";
                File.Delete(done); File.Delete(csv);
                var r = new Recording { Label = label }; r.Watch = new Thread(() => Record(r, ring, pid, seconds, qpc, csv, done)) { IsBackground = true, Name = "frame timer" }; now = r; r.Watch.Start(); return "ok";
            }
        }
        // Ended before its time (a camera flight that is over, a run skipped).
        public static string End() { Recording r; lock (one) r = now; if (r == null || !r.Watch.IsAlive) return "error: nothing is being timed"; r.Stop = true; return r.Watch.Join(15000) ? "ok" : "error: the frame timer's file did not come"; }

        static void Record(Recording r, FrameRing ring, int pid, int seconds, bool qpc, string csv, string done, int before_s = 0)
        {
            string outcome;
            try
            {
                using (ring) using (var person = ring.OnX11 ? InputTimes.Start(() => Os.Windows.FrontProcess() == (uint)pid) : null) using (var w = new StreamWriter(r.Label == LiveLabel ? new LiveFile(csv) : new FileStream(csv, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)))
                {
                    long n = 0, written = 0, lost = 0; var program = U.CsvField(LinuxProcesses.NameOf(pid) ?? "game");
                    // (the card's stamps begin with the first frame after the Lab asks: asked a little earlier, the first timed frame has them)
                    ring.Ask(); Thread.Sleep(100); long start = FrameRing.Now(), stop = start + seconds * 1000000000L; start -= before_s * 1000000000L; ring.StartAt(start, ref n);
                    FrameRing.Frame before = default; bool have = false, more = true, headed = false, x = ring.OnX11; int shownBy = 0; long shownBefore = 0, begunBefore = 0; (long Any, long Click) unseen = default; bool tells = false;
                    // A frame's time on the screen ends with the next shown one: rows wait for it (never longer than a second).
                    var held = new Queue<(string row, FrameRing.Frame before, FrameRing.Frame f)>();
                    void Out(long until, long shownNext) { while (held.Count > 0 && held.Peek().f.Start < until) { var h = held.Dequeue(); PresentMonRows.Carry(ref h.f, ref unseen); w.WriteLine(h.row + PresentMonRows.Shown(h.before, h.f, shownBefore, shownNext, shownBy, tells) + (person == null ? "" : PresentMonRows.Person(h.f))); if (h.f.HasShown) shownBefore = h.f.Shown; } }
                    while (more)
                    {
                        Thread.Sleep(50); bool alive = Os.Processes.Alive(pid); long clock = FrameRing.Now(); if (r.Stop && clock < stop) stop = clock;
                        // (a second longer for the card's times of the last frames)
                        bool over = clock >= stop || !alive; if (!over || clock < stop + 1000000000L && alive) ring.Ask();
                        long ready = over && (clock >= stop + 1000000000L || !alive) ? ring.Written : ring.Resolved; if (ready == ring.Written && over) more = false;
                        while (n < ready)
                        {
                            var got = ring.Read(n++, out var f); if (!got) { lost++; have = false; continue; }
                            if (f.Start > stop) { more = false; break; }
                            if (person != null && have) (f.Person, f.Click) = person.Until(f.Begun > 0 ? f.Begun : before.End);
                            if (have && f.Start >= start) 
                            {
                                if (!headed) { shownBy = ring.ShownBy; tells = f.GameTells; w.WriteLine(PresentMonRows.Head(qpc, shownBy, x, tells) + (person == null ? "" : PresentMonRows.PersonHead(shownBy))); headed = true; }
                                var row = PresentMonRows.Row(program, pid, before, f, start, qpc, x) + (tells ? PresentMonRows.Told(f, begunBefore) : ""); written++; if (f.Begun > 0) begunBefore = f.Begun;
                                if (shownBy == 0) w.WriteLine(row); else { if (f.HasShown) Out(f.Start, f.Shown); held.Enqueue((row, before, f)); }
                            }
                            before = f; have = true;
                        }
                        Out(FrameRing.Now() - 1000000000L, 0); w.Flush();
                    }
                    Out(long.MaxValue, 0); if (!headed) w.WriteLine(PresentMonRows.Head(qpc, 0, x, false));
                    outcome = written == 0 ? "the game handed over no frames" : "done"; if (lost > 0) Runner.Event($"{r.Label}: {lost} frames were written over before the Lab read them");
                }
            }
            catch (Exception e) { outcome = "the frame times could not be read: " + e.Message; }
            try { U.Write(done, outcome); } catch (Exception e) { Diagnostics.Log("frame timer's last word (" + outcome + ")", e, r.Label); }   // (a full disk: the run is lost, the Lab is not)
        }
    }

    // The layer's shared memory (timer/linux/SPEC.md).
    sealed class FrameRing : IDisposable
    {
        public const int Frames = 16384, FrameSize = 96, Head = 64, Picture = Head + Frames * FrameSize, Second = Picture + 48, Size = Second + 64;
        public struct Frame { public long Start, End, Waited, CardFirst, CardLast, CardBusy, Shown, Begun, Input, Person, Click; public bool GameTells, NewFrame;   // (the last four: from a game with NVIDIA Reflex)
        public bool HasCard, SameClock, HasShown, NeverShown; public int Handed, Way; }
        // Who tells when a frame of this window is shown: 0 nobody, 256 the X server, else the graphics driver.
        public const int ByX = 256; public int ShownBy => v.ReadInt32(52); public bool OnX11 => v.ReadInt32(40) == X11;
        readonly MemoryMappedFile map; readonly MemoryMappedViewAccessor v; readonly FileStream file;
        FrameRing(FileStream f) { file = f; map = MemoryMappedFile.CreateFromFile(f, null, Size, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, true); v = map.CreateViewAccessor(0, Size); }
        public static string FileOf(int pid) => "/dev/shm/LTL-frames-" + pid;
        // A game that was ended from outside leaves its blocks in the PC's memory (up to 17 MB with a picture): those of programs that are gone are removed.
        public static void Sweep()
        {
            if (!Directory.Exists("/dev/shm")) return;
            foreach (var f in Directory.GetFiles("/dev/shm", "LTL-*-*"))
            {
                var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(f), @"^LTL-(frames|picture|hook|timer)-(\d+)$"); if (!m.Success || Directory.Exists("/proc/" + m.Groups[2].Value)) continue;
                try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }   // (another person's)
            }
        }
        public static FrameRing Open(int pid)
        {
            FileStream f; try { f = new FileStream(FileOf(pid), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete); } catch (IOException) { return null; }
            if (f.Length < Size) { f.Dispose(); return null; }
            var r = new FrameRing(f); var magic = new byte[8]; r.v.ReadArray(0, magic, 0, 8); if (System.Text.Encoding.ASCII.GetString(magic) == "LTLFRAM1" && r.v.ReadInt32(8) == 1) return r; r.Dispose(); return null;
        }
        // What only the game itself is told, or its layer adds up: the memory it holds, and the time each kind of engine worked for it.
        public struct Counts { public long MemoryAt, BusyAt, OnCard, InRam; public long[] Busy; public long Missed; }
        public Counts Counted() => new Counts { MemoryAt = v.ReadInt64(Second), BusyAt = v.ReadInt64(Second + 8), OnCard = v.ReadInt64(Second + 16), InRam = v.ReadInt64(Second + 24), Busy = [v.ReadInt64(Second + 32), v.ReadInt64(Second + 40), v.ReadInt64(Second + 48)], Missed = v.ReadInt64(Second + 56) };
        // The share of the time that drawing, compute and copying took between two readings, in percent; null: some work between them was not timed.
        public static double[] Shares(Counts a, Counts b) => a.Busy == null || b.Busy == null || b.BusyAt <= a.BusyAt || a.BusyAt == 0 || a.Missed != b.Missed ? null : a.Busy.Zip(b.Busy, (x, y) => Math.Min(100, Math.Max(0, 100.0 * (y - x) / (b.BusyAt - a.BusyAt)))).ToArray();
        // The programs of one start that the frame timer is in, or the program alone. Asked twice a second for as long as a game runs: only the
        // few programs that have a block of the timer's are looked at, not every one of the PC, so a game that hands over to another is seen at once.
        internal static List<int> Of(int pid)
        {
            var start = LinuxStart.Of(pid); if (start == null) return new List<int> { pid };
            string[] blocks; try { blocks = Directory.GetFiles("/dev/shm", "LTL-frames-*"); } catch (IOException) { return new List<int>(); } catch (UnauthorizedAccessException) { return new List<int>(); }
            return blocks.Select(f => int.TryParse(Path.GetFileName(f).Substring("LTL-frames-".Length), out var p) ? p : 0).Where(p => p > 0 && start.Has(p)).OrderBy(p => p).ToList();
        }
        // The program that hands over frames: this one, else one of the same start; itself when none does yet.
        public static int Drawing(int pid) => Of(pid).OrderBy(p => p != pid).FirstOrDefault(p => { using (var r = Open(p)) return r != null && r.Written > 0; }) is int d and > 0 ? d : pid;
        // The one of a game's programs that hands over frames.
        public static FrameRing OfGame(int pid)
        {
            foreach (var p in Of(pid)) { var r = Open(p); if (r != null && r.Written > 0) return r; r?.Dispose(); } return null;
        }
        // CLOCK_MONOTONIC in ns: what .NET's Stopwatch counts on Linux.
        public static long Now() => (long)(Stopwatch.GetTimestamp() * (1e9 / Stopwatch.Frequency));
        // Where the game draws, and how big its picture is; of the program itself or of one the same start brought up. null: not known (yet).
        public const int X11 = 1, Wayland = 2;
        public sealed class Place { public int Kind, Width, Height; }
        public static Place SurfaceOf(int pid)
        {
            foreach (var p in Of(pid)) using (var r = Open(p)) if (r != null && r.v.ReadInt32(40) != 0) return new Place { Kind = r.v.ReadInt32(40), Width = r.v.ReadInt32(44), Height = r.v.ReadInt32(48) };
            return null;
        }
        // A picture of the game out of its own next frame: copied by the card, so the game waits for nothing. null with the reason: there is none
        // (no frame came within the time, or this window's images cannot be copied or are HDR ones).
        public static SkiaSharp.SKBitmap TakePicture(int pid, int waitMs, out string why)
        {
            why = "the frame timer is not in the game";
            foreach (var p in Of(pid))
                using (var r = Open(p))
                {
                    if (r == null || r.Written == 0) continue;
                    long mine = r.v.ReadInt64(Picture) + 1; r.v.Write(Picture, mine); var until = Stopwatch.StartNew(); why = "the game handed over no frame";
                    while (r.v.ReadInt64(Picture + 8) != mine) { if (until.ElapsedMilliseconds > waitMs) return null; Thread.Sleep(5); }
                    int At(int i) => r.v.ReadInt32(Picture + 16 + 4 * i); int width = At(1), height = At(2), format = At(3), colours = At(4), row = At(5); why = "this window's images cannot be copied";
                    if (At(0) != 1) return null; if (colours != 0) { why = "the picture is an HDR one"; return null; }
                    // (Vulkan's names of the formats: B8G8R8A8, R8G8B8A8, A2R10G10B10, A2B10G10R10)
                    var kind = format == 44 || format == 50 ? SkiaSharp.SKColorType.Bgra8888 : format == 37 || format == 43 ? SkiaSharp.SKColorType.Rgba8888 : format == 58 ? SkiaSharp.SKColorType.Bgra1010102 : format == 64 ? SkiaSharp.SKColorType.Rgba1010102 : SkiaSharp.SKColorType.Unknown;
                    if (kind == SkiaSharp.SKColorType.Unknown) return null;
                    var bytes = File.ReadAllBytes("/dev/shm/LTL-picture-" + p); if (bytes.Length < (long)row * height) return null;
                    var picture = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(width, height, kind, SkiaSharp.SKAlphaType.Opaque)); for (int y = 0; y < height; y++) System.Runtime.InteropServices.Marshal.Copy(bytes, y * row, picture.GetPixels() + y * picture.RowBytes, Math.Min(row, picture.RowBytes));
                    why = null; return picture;
                }
            return null;
        }
        public long Written => v.ReadInt64(16);
        public long Resolved => v.ReadInt64(24);
        public void Ask() => v.Write(32, Now());
        // The first frame to read: the last one before this moment (the frame after it is timed from it).
        public void StartAt(long time, ref long n) { n = Math.Max(0, Written - 1); while (n > 0 && n > Written - Frames + 64 && (!Read(n, out var f) || f.Start >= time)) n--; }
        public bool Read(long n, out Frame f)
        {
            long at = Head + n % Frames * FrameSize; f = default; if (v.ReadInt64(at + 88) != n + 1) return false; int flags = v.ReadInt32(at + 60);
            f = new Frame { Start = v.ReadInt64(at), End = v.ReadInt64(at + 8), Waited = v.ReadInt64(at + 16), CardFirst = v.ReadInt64(at + 24), CardLast = v.ReadInt64(at + 32), CardBusy = v.ReadInt64(at + 40), Shown = v.ReadInt64(at + 48), HasCard = (flags & 1) != 0, SameClock = (flags & 2) != 0, HasShown = (flags & 4) != 0, NeverShown = (flags & 8) != 0, Handed = flags >> 4 & 7, Way = flags >> 7 & 7, GameTells = (flags & 1024) != 0, NewFrame = (flags & 2048) != 0, Begun = v.ReadInt64(at + 72), Input = v.ReadInt64(at + 80) };
            Thread.MemoryBarrier(); return v.ReadInt64(at + 88) == n + 1;   // (else: written over while it was read)
        }
        public void Dispose() { v.Dispose(); map.Dispose(); file.Dispose(); }
    }

    // The layer's frames in PresentMon's columns, where they mean the same (timer/linux/SPEC.md, the first table). NA: not known.
    static class PresentMonRows
    {
        // How a frame was handed over and shown (SPEC.md); before the columns that only a teller gives.
        static string How(in FrameRing.Frame f, bool x) { string sync = f.Handed == 0 ? ",," : (f.Handed >= 3 ? ",1" : ",0") + (f.Handed == 1 || f.Handed == 4 ? ",1" : ",0"); return ",Vulkan" + sync + (x ? "," + (f.Way == 0 ? "" : f.Way == 2 ? "X11: Flip" : "X11: Copy") : ""); }
        // What a game with NVIDIA Reflex says of its frames (tells): which pictures are its own, and when it began each one.
        public static string Told(in FrameRing.Frame f, long begunBefore) => "," + (!f.GameTells ? "" : f.NewFrame ? "Application" : "frame generator") + "," + (f.Begun > 0 && begunBefore > 0 ? ((f.Begun - begunBefore) / 1e6).ToString("0.0000", U.Inv) : "NA");
        public static string Head(bool qpc, int shownBy, bool x, bool tells) => "Application,ProcessID," + (qpc ? "TimeInQPC,CPUStartQPC" : "TimeInMs,CPUStartTimeInMs") + ",MsBetweenPresents,MsInPresentAPI,MsCPUBusy,MsCPUWait,MsWaitingInFrame,MsGPULatency,MsGPUTime,MsGPUBusy,MsGPUWait,PresentRuntime,SyncInterval,AllowsTearing" + (x ? ",PresentMode" : "") + (tells ? ",FrameType,MsBetweenSimulationStart" : "") + (shownBy == 0 ? "" : (shownBy == FrameRing.ByX ? (tells ? ",MsInputUntilTaken" : "") + ",MsUntilTaken,MsBetweenDisplayChange,DisplayedTime" : (tells ? ",MsPCLatency" : "") + ",MsUntilDisplayed,MsBetweenDisplayChange,DisplayedTime,DisplayLatency"));
        // (the X server tells when the desktop took a frame at a refresh, not when its light left the screen: MsUntilTaken and MsInputUntilTaken, names of their own, and no latency)
        // (shownBefore, shownNext: when the frames shown before and after this one reached the screen; 0: none)
        public static string Shown(in FrameRing.Frame before, in FrameRing.Frame f, long shownBefore, long shownNext, int shownBy, bool tells)
        {
            string Ms(long ns) => (ns / 1e6).ToString("0.0000", U.Inv); bool x = shownBy == FrameRing.ByX;
            long since = f.Input > 0 ? f.Input : f.Begun; string pc = !tells ? "" : since > 0 && f.HasShown ? "," + Ms(f.Shown - since) : ",NA";   // (from the frame's input, or its start, to the screen)
            if (!f.HasShown) { var no = f.NeverShown ? ",NA" : ","; return pc + no + no + no + (x ? "" : no); }   // (NA: never on the screen; empty: not told)
            return pc + $",{Ms(f.Shown - f.Start)},{(shownBefore > 0 ? Ms(f.Shown - shownBefore) : "NA")},{(shownNext > 0 ? Ms(shownNext - f.Shown) : "NA")}" + (x ? "" : "," + Ms(f.Shown - before.End));
        }
        // A person's input until the frame it went into was shown (NA: none went into it). Under X11 until the desktop took the frame, by names of their own.
        public static string PersonHead(int shownBy) => shownBy == 0 ? "" : shownBy == FrameRing.ByX ? ",MsAllInputUntilTaken,MsClickUntilTaken" : ",MsAllInputToPhotonLatency,MsClickToPhotonLatency";
        public static string Person(in FrameRing.Frame f) { long shown = f.HasShown ? f.Shown : 0; string To(long from) => from > 0 && shown > from ? "," + ((shown - from) / 1e6).ToString("0.0000", U.Inv) : ",NA"; return To(f.Person) + To(f.Click); }
        // Input that went into a frame that never reached the screen is seen with the next one that does (unless that has its own), as PresentMon counts it.
        public static void Carry(ref FrameRing.Frame f, ref (long Any, long Click) unseen)
        {
            if (f.HasShown) { if (f.Person == 0) f.Person = unseen.Any; if (f.Click == 0) f.Click = unseen.Click; unseen = default; }
            else { if (f.Person > 0) unseen.Any = f.Person; if (f.Click > 0) unseen.Click = f.Click; }
        }
        public static string Row(string program, int pid, in FrameRing.Frame before, in FrameRing.Frame f, long start, bool qpc, bool x)
        {
            string Ms(long ns) => (ns / 1e6).ToString("0.0000", U.Inv); string At(long t) => qpc ? ((long)(t / (1e9 / Stopwatch.Frequency))).ToString(U.Inv) : Ms(t - start);
            string at = At(f.Start) + "," + At(before.End);   // (handed over; and when the program began it: once the one before was handed over)
            string latency = f.HasCard && f.SameClock ? Ms(Math.Max(0, f.CardFirst - before.End)) : "NA", card = f.HasCard ? $"{Ms(f.CardLast - f.CardFirst)},{Ms(f.CardBusy)},{Ms(f.CardLast - f.CardFirst - f.CardBusy)}" : "NA,NA,NA";
            return $"{program},{pid},{at},{Ms(f.Start - before.Start)},{Ms(f.End - f.Start)},{Ms(f.Start - before.End)},{Ms(f.End - f.Start)},{Ms(f.Waited)},{latency},{card}" + How(f, x);
        }
    }

    // What the Windows helper does with administrator rights: frame times (no such rights are needed here) and the recorder (a program of its own that asks for them).
    sealed class LinuxHelper : IAdminHelper
    {
        public bool Running() => true;
        public bool Ensure() => true;
        public string Recorder() => LinuxRecorder.Ready();
        public string PresentMon() => FrameLayer.Unpacked();   // (the frame timer of this system)
        public string Request(string kind, IEnumerable<string> lines, int timeoutMs)
        {
            var l = lines.ToArray();
            switch (kind)
            {
                case "time": return FrameLayer.Start(int.Parse(l[0]), int.Parse(l[1]), l[2], l.Length > 3 && l[3] == "qpc");
                case "live": return FrameLayer.Live(int.Parse(l[0]));
                case "live_stop": return FrameLayer.LiveEnd();
                case "time_end": return FrameLayer.End();
                case "cancel_capture": FrameLayer.End(); return LinuxRecorder.Cancel();
                case "wpr": return LinuxRecorder.Do(l);
                case "nvprofile": return "skip: a setting of NVIDIA's Windows driver";
                default: throw LinuxPlatform.Not("the helper's job \"" + kind + "\"");
            }
        }
    }
}
