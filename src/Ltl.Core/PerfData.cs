using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    // Reads the Lab's own recording of a running game on Linux (timer/linux/ltl-recorder.c, Linux' perf.data format) as the same plain
    // lists that EtlRead and xperf give of a Windows recording, so the analysis reads one kind of list whatever the system:
    //   Cpu      <program> (<process id>), <samples>, <percent of the PC>, "<module>!<function>"
    //   Threads  the lines described at EtlRead.Parse
    static class PerfData
    {
        const int Mmap2 = 10, Comm = 3, Fork = 7, Sample = 9, Attr = 64, EventName = 78;
        const ulong UserPart = 0xfffffffffffffe00;   // (in a call stack: what follows is the program's own part; the marks are the highest numbers there are)
        const ulong FirstMark = 0xfffffffffffff000;

        sealed class Map { public ulong At, End, Off; public string File; }
        struct Event { public ulong Time; public int At; }
        sealed class Thread
        {
            public int Id, Pid; public string Name; public ulong In, Out, Woken; public string By, Thief; public bool Waited; public double Run, Wait, Ready; public string Site;
            public int Fd = -1; public ulong ReadFrom; public long FromDisk; public ulong[] Asked; public string AskedAt; public List<double> Timed = new List<double>();
        }

        readonly struct Recording
        {
            public readonly byte[] D; public readonly List<Event> Events; public readonly Dictionary<ulong, string> Kind; public readonly HashSet<ulong> Stacks, Tops;   // (the events that carry a call stack, and the stack's top word)
            public Recording(byte[] d) { D = d; Events = new List<Event>(); Kind = new Dictionary<ulong, string>(); Stacks = new HashSet<ulong>(); Tops = new HashSet<ulong>(); }
        }

        static ushort U16(byte[] d, int at) => BitConverter.ToUInt16(d, at);
        static uint U32(byte[] d, int at) => BitConverter.ToUInt32(d, at);
        static int I32(byte[] d, int at) => BitConverter.ToInt32(d, at);
        static ulong U64(byte[] d, int at) => BitConverter.ToUInt64(d, at);
        static string Text(byte[] d, int at, int end) { int z = at; while (z < end && d[z] != 0) z++; return Encoding.UTF8.GetString(d, at, z - at); }

        // Every record in the order of time (each CPU wrote its own; the file has them in pieces, one CPU after another).
        static Recording Open(string file)
        {
            var d = File.ReadAllBytes(file); if (d.Length < 16 || Encoding.ASCII.GetString(d, 0, 8) != "PERFILE2" || U64(d, 8) != 16) throw new InvalidDataException("not a recording of the Test Lab's recorder");
            var r = new Recording(d); var first = new Dictionary<ulong, ulong[]>();
            for (int at = 16; at + 8 <= d.Length;)
            {
                int type = I32(d, at), size = U16(d, at + 6); if (size < 8 || at + size > d.Length) break;   // (cut off: the recorder was ended while it wrote)
                if (type == Attr) { int n = I32(d, at + 12); var ids = Enumerable.Range(0, (size - 8 - n) / 8).Select(i => U64(d, at + 8 + n + i * 8)).ToArray(); if (ids.Length > 0) first[ids[0]] = ids; if (n >= 32 && (U64(d, at + 32) & 32) != 0) r.Stacks.UnionWith(ids); if (n >= 32 && (U64(d, at + 32) & 8192) != 0) r.Tops.UnionWith(ids); }
                else if (type == EventName) { if (first.TryGetValue(U64(d, at + 16), out var ids)) foreach (var id in ids) r.Kind[id] = Text(d, at + 24, at + size); }
                else r.Events.Add(new Event { At = at, Time = type == Sample ? U64(d, at + 32) : U64(d, at + size - 24) });
                at += size;
            }
            // (a stable sort: records of one moment keep the order they were written in)
            var sorted = r.Events.Select((e, i) => (e, i)).ToArray(); Array.Sort(sorted, (a, b) => a.e.Time != b.e.Time ? a.e.Time.CompareTo(b.e.Time) : a.i.CompareTo(b.i));
            r.Events.Clear(); r.Events.AddRange(sorted.Select(x => x.e)); return r;
        }

        // The two lists of one recording. program: the name of the game's program.
        public static (List<string> Cpu, List<string> Threads) Read(string file, string program)
        {
            var rec = Open(file); var d = rec.D; int game = Game(rec); var threads = new Dictionary<int, Thread>(); var maps = new List<Map>(); var kernel = new List<Map>(); var own = new HashSet<int>();
            var openFile = new Dictionary<int, string>(); var inode = new Dictionary<(uint, ulong), string>(); var programs = new Dictionary<string, HashSet<string>>();
            var samples = new Dictionary<(int, string), int>(); int all = 0; ulong start = 0, end = 0;
            var waits = new Dictionary<(int, string), double[]>(); var stolen = new Dictionary<string, double[]>(); var locks = new Dictionary<(int, string), double[]>(); var files = new Dictionary<string, double[]>(); var memory = new MemoryBlocks();
            Thread Of(int tid) { if (!threads.TryGetValue(tid, out var t)) threads[tid] = t = new Thread { Id = tid, Pid = tid, Name = "" }; return t; }
            bool Mine(Thread t) => t.Pid == game;
            // (the kernel's own threads: many of one kind, told apart by numbers that say nothing to a person. "irq/86-nvidia" is what the kernel runs when a device reports)
            string System(string n) { var irq = Regex.Match(n, @"^irq/\d+-(.+)$"); string dev = irq.Success ? irq.Groups[1].Value : n.StartsWith("nvidia") ? "nvidia" : ""; return dev == "" ? "Linux (" + Regex.Replace(n, @"[/:].*$|\d+$", "") + ")" : Regex.IsMatch(dev, "^(nvidia|amdgpu|i915|xe$)") ? $"the graphics card ({dev})" : $"a device ({dev})"; }
            string Program(Thread t) => own.Contains(t.Pid) ? System(Of(t.Pid).Name) : Mine(t) ? program : Of(t.Pid).Name == "" ? "process " + t.Pid : Of(t.Pid).Name;
            void Add<K>(Dictionary<K, double[]> to, K key, double ms, double n = 1) { if (!to.TryGetValue(key, out var v)) to[key] = v = new double[2]; v[0] += ms; v[1] += n; }

            foreach (var e in rec.Events)
            {
                int at = e.At, type = I32(d, at), size = U16(d, at + 6), stop = at + size;
                if (type == Comm)
                {
                    int pid = I32(d, at + 8), tid = I32(d, at + 12); var t = Of(tid); t.Pid = pid; t.Name = Text(d, at + 16, stop - 32); if ((U16(d, at + 4) & 7) == 1) own.Add(pid); continue;
                }
                if (type == Fork) { var t = Of(I32(d, at + 16)); t.Pid = I32(d, at + 8); t.Name = threads.TryGetValue(I32(d, at + 20), out var parent) ? parent.Name : ""; t.In = t.Out = 0; continue; }
                if (type == Mmap2)
                {
                    int pid = I32(d, at + 8); if (pid != game && pid != -1) continue; ulong from = U64(d, at + 16), len = U64(d, at + 24), off = U64(d, at + 32); string name = Text(d, at + 72, stop - 32);
                    if (pid == game && U64(d, at + 48) != 0) inode[(U32(d, at + 40) << 20 | U32(d, at + 44), U64(d, at + 48))] = name;
                    if (pid == game && from == 0 && name == "ltl-game") continue;
                    if (pid == game && from == 0) { openFile[(int)(off >> 12)] = name; continue; }   // (an open file, by its number)
                    if (pid == game && (U32(d, at + 64) & 4) == 0) continue;                          // (not code)
                    var into = pid == -1 ? kernel : maps; into.RemoveAll(m => m.At < from + len && m.End > from); into.Add(new Map { At = from, End = from + len, Off = off, File = name }); continue;
                }
                if (type != Sample || !rec.Kind.TryGetValue(U64(d, at + 8), out var kind)) continue;
                ulong ip = U64(d, at + 16), now = e.Time; int p = I32(d, at + 24), tidNow = I32(d, at + 28), body = at + 48; if (start == 0) start = now; end = now;
                if (kind == "cpu-clock")
                {
                    all++; string name = tidNow == 0 ? "Idle" : p == game ? Name(ip, maps, kernel, true) : Name(ip, null, kernel, false);
                    var key = (tidNow == 0 ? 0 : p, name); samples[key] = samples.TryGetValue(key, out var n) ? n + 1 : 1; continue;
                }
                int stack = 0, depth = 0; if (kind == "sched:sched_switch" || rec.Stacks.Contains(U64(d, at + 8))) { depth = (int)U64(d, body); stack = body + 8; body = stack + depth * 8; }
                int raw = body + 4; ulong top = rec.Tops.Contains(U64(d, at + 8)) && U64(d, stop - 24) == 8 && U64(d, stop - 8) == 8 ? U64(d, stop - 16) : 0;
                if (kind == "sched:sched_waking")
                {
                    var t = Of(I32(d, raw + 24)); if (!Mine(t) || t.In != 0) continue; bool interrupt = (d[raw + 2] & 0x18) != 0 || tidNow == 0; if (t.Woken != 0) continue;
                    var by = Of(tidNow); t.Woken = now; t.By = interrupt ? "" : by.Pid == game ? "t" + tidNow : Program(by);
                }
                else if (kind == "sched:sched_switch")
                {
                    var from = Of(I32(d, raw + 24)); var to = Of(I32(d, raw + 56)); long state = BitConverter.ToInt64(d, raw + 32); if (from.Id != 0) from.Pid = p;
                    if (Mine(from))
                    {
                        if (from.In != 0) from.Run += now - from.In; from.In = 0; from.Out = now; from.Woken = 0; from.By = null;
                        // (0, or the kernel's own mark above its states: the thread still had work and was pushed off its CPU)
                        from.Waited = (state & 0xff) != 0; from.Thief = !from.Waited && to.Id != 0 && !Mine(to) ? Program(to) : null; from.Site = from.Waited ? Site(d, stack, depth, top, maps) : null;
                    }
                    if (Mine(to))
                    {
                        to.In = now; if (to.Out == 0) continue;
                        if (!to.Waited) { to.Ready += now - to.Out; if (to.Thief != null) Add(stolen, to.Thief, now - to.Out); }
                        else if (to.Woken != 0)
                        {
                            double still = to.Woken - to.Out; to.Wait += still; to.Ready += now - to.Woken; Add(waits, (to.Id, to.By), still); if (to.Site != null) Add(locks, (to.Id, to.Site), still); if (to.By == "") to.Timed.Add(still);
                        }
                    }
                }
                else if (p != game) continue;
                else if (kind == "raw_syscalls:sys_enter" && IsMemory(U64(d, raw + 8)))
                {
                    var t = Of(tidNow); t.Asked = Enumerable.Range(0, 5).Select(i => U64(d, raw + 16 + i * 8)).ToArray(); t.AskedAt = (Site(d, stack, depth, top, maps) ?? "a place not known,").Split(',')[0];
                }
                else if (kind == "raw_syscalls:sys_exit" && IsMemory(U64(d, raw + 8))) { var t = Of(tidNow); if (t.Asked != null) Memory(memory, U64(d, raw + 8), t.Asked, U64(d, raw + 16), t.AskedAt); t.Asked = null; }
                else if (kind == "raw_syscalls:sys_enter") { var t = Of(tidNow); t.Fd = (int)U64(d, raw + 16); t.ReadFrom = now; t.FromDisk = 0; }
                else if (kind == "raw_syscalls:sys_exit")
                {
                    var t = Of(tidNow); if (t.ReadFrom != 0 && t.FromDisk > 0) Read(openFile.TryGetValue(t.Fd, out var f) ? f : "file number " + t.Fd, t.FromDisk, now - t.ReadFrom); t.ReadFrom = 0;
                }
                else if (kind == "filemap:mm_filemap_add_to_page_cache")
                {
                    // (a page brought in from the disk: by the read going on in this thread, or because the game touched a mapped file, whose time the kernel does not tell)
                    var t = Of(tidNow); long bytes = 4096L << d[raw + 36]; if (t.ReadFrom != 0) t.FromDisk += bytes; else Read(inode.TryGetValue((U32(d, raw + 32), U64(d, raw + 8)), out var f) ? f : "a file closed since", bytes, 0);
                }
            }
            void Read(string name, long bytes, double took) { if (!files.TryGetValue(name, out var v)) files[name] = v = new double[4]; v[0]++; v[1] += bytes; v[2] = Math.Max(v[2], took); v[3] += took; }

            var cpu = samples.OrderByDescending(x => x.Value).Select(x => { string who = x.Key.Item1 == 0 ? "Idle" : Program(Of(x.Key.Item1)); return $"{who.Replace(',', ' ')} ({x.Key.Item1}), {x.Value}, {(100.0 * x.Value / Math.Max(1, all)).ToString("0.000", U.Inv)}, \"{x.Key.Item2}\""; }).ToList();
            string Mb(long bytes) => (bytes / 1048576.0).ToString("0.00", U.Inv); string Ms(double ns) => (ns / 1e6).ToString("0.0", U.Inv); string Nm(Thread t) => (t.Name == "" ? "thread " + t.Id : t.Name).Replace(',', ' ');
            var res = new List<string> { "seconds," + ((end - start) / 1e9).ToString("0.00", U.Inv) }; var mine = threads.Values.Where(Mine).ToList();
            foreach (var t in mine.Where(t => t.Run > 0).OrderByDescending(t => t.Run).Take(40)) res.Add($"thread,{t.Id},{Nm(t)},{Ms(t.Run)},{Ms(t.Wait)},{Ms(t.Ready)}");
            foreach (var w in waits.OrderByDescending(x => x.Value[0]).Take(60)) res.Add($"wait,{w.Key.Item1},{Nm(Of(w.Key.Item1))},{(w.Key.Item2 == "" ? "a timer or a device (Linux)" : Regex.IsMatch(w.Key.Item2, @"^t\d+$") ? Nm(Of(int.Parse(w.Key.Item2.Substring(1)))) : w.Key.Item2.Replace(',', ' '))},{Ms(w.Value[0])},{w.Value[1]:0}");
            foreach (var t in mine.Where(t => t.Timed.Count > 0).OrderByDescending(t => t.Timed.Count).Take(20)) { var o = t.Timed.OrderBy(x => x).ToList(); res.Add($"timer,{t.Id},{Nm(t)},{o.Count},{Ms(o.Sum())},{(o[o.Count / 2] / 1e6).ToString("0.00", U.Inv)}"); }
            foreach (var s in stolen.OrderByDescending(x => x.Value[0]).Take(20)) res.Add($"stolen,{s.Key.Replace(',', ' ')},{s.Value[1]:0},{Ms(s.Value[0])}");
            foreach (var l in locks.OrderByDescending(x => x.Value[0]).Take(150)) res.Add($"lock,{l.Key.Item1},{l.Key.Item2},{Ms(l.Value[0])},{l.Value[1]:0}");
            foreach (var f in files.OrderByDescending(x => x.Value[3]).ThenByDescending(x => x.Value[1]).Take(40)) res.Add($"file,{f.Key.Replace(',', ' ')},{f.Value[0]:0},{(f.Value[1] / 1048576).ToString("0.00", U.Inv)},{Ms(f.Value[2])},{Ms(f.Value[3])}");
            if (memory.Most > 0) res.Add($"memory_all,{Mb(memory.Most)},{Mb(memory.Now)}");
            foreach (var m in memory.Places.Take(40)) res.Add($"memory,{m.Site},{Mb(m.Taken)},{Mb(m.Given)},{Mb(m.Held)},{m.Times}");
            return (cpu, res);
        }

        // One finished call that takes memory or gives it back (what: its number on x86-64), with what it was asked and what it answered.
        static string MemoryCall(ulong call) => call == 9 ? "mmap" : call == 10 ? "mprotect" : call == 11 ? "munmap" : call == 12 ? "brk" : "mremap";
        static bool IsMemory(ulong call) => call >= 9 && call <= 12 || call == 25;
        static void Memory(MemoryBlocks m, ulong what, ulong[] asked, ulong answer, string site)
        {
            const ulong writable = 2, itsOwn = 0x20;   // (PROT_WRITE, MAP_ANONYMOUS)
            if (answer >= FirstMark) return;            // (refused)
            if (what == 9) { if ((asked[3] & itsOwn) != 0) m.Map(answer, asked[1], (asked[2] & writable) != 0, site); else m.Unmap(answer, asked[1]); }
            else if (what == 10) m.Rights(asked[0], asked[1], (asked[2] & writable) != 0, site);
            else if (what == 11) m.Unmap(asked[0], asked[1]);
            else if (what == 12) m.Heap(answer, site);
            else m.Move(asked[0], asked[1], answer, asked[2], site);
        }

        // The process the recording is about: the recorder says it in a record of its own.
        static int Game(Recording rec)
        {
            foreach (var e in rec.Events) if (I32(rec.D, e.At) == Mmap2 && U64(rec.D, e.At + 16) == 0 && Text(rec.D, e.At + 72, e.At + U16(rec.D, e.At + 6) - 32) == "ltl-game") return I32(rec.D, e.At + 8);
            throw new InvalidDataException("the recording does not say which program is the game");
        }
        // Every event as a line of text (WPR_CSV=1): what happened when, on which CPU, in which thread.
        public static void Csv(string file, string csv)
        {
            var rec = Open(file); var d = rec.D; var names = new Dictionary<int, string>();
            using (var w = new StreamWriter(csv))
            {
                w.WriteLine("time_s,event,cpu,process,thread,thread_name,address,detail"); ulong first = 0;
                foreach (var e in rec.Events)
                {
                    int at = e.At, type = I32(d, at); if (type == Comm) names[I32(d, at + 12)] = Text(d, at + 16, at + U16(d, at + 6) - 32).Replace(',', ' ');
                    if (type != Sample || !rec.Kind.TryGetValue(U64(d, at + 8), out var kind)) continue; if (first == 0) first = e.Time;
                    int tid = I32(d, at + 28), body = at + 48; if (kind == "cpu-clock" || kind == "sched:sched_switch" || rec.Stacks.Contains(U64(d, at + 8))) body += 8 + (int)U64(d, body) * 8; int raw = body + 4;
                    string more = kind == "sched:sched_switch" ? $"to thread {I32(d, raw + 56)}; state {U64(d, raw + 32)}" : kind == "sched:sched_waking" ? $"wakes thread {I32(d, raw + 24)}" : kind == "raw_syscalls:sys_enter" && IsMemory(U64(d, raw + 8)) ? $"{MemoryCall(U64(d, raw + 8))} 0x{U64(d, raw + 16):x} 0x{U64(d, raw + 24):x} 0x{U64(d, raw + 32):x}" : kind == "raw_syscalls:sys_exit" && IsMemory(U64(d, raw + 8)) ? $"{MemoryCall(U64(d, raw + 8))} gave 0x{U64(d, raw + 16):x}" : kind == "raw_syscalls:sys_enter" ? $"read call {U64(d, raw + 8)} on file number {U64(d, raw + 16)}" : kind == "raw_syscalls:sys_exit" ? $"read call {U64(d, raw + 8)} gave {BitConverter.ToInt64(d, raw + 16)}" : kind == "filemap:mm_filemap_add_to_page_cache" ? $"{4096L << d[raw + 36]} bytes of file {U64(d, raw + 8)} from the disk" : "";
                    w.WriteLine($"{((e.Time - first) / 1e9).ToString("0.000000", U.Inv)},{kind},{I32(d, at + 40)},{I32(d, at + 24)},{tid},{(names.TryGetValue(tid, out var n) ? n : "")},0x{U64(d, at + 16):x},{more}");
                }
            }
        }

        // The game's CPU samples, with their call stacks, as text in the layout of `perf script` (what Firefox' profiler, at
        // profiler.firefox.com, opens in the browser itself, without sending it anywhere, and Hotspot's and perf's own tools read): so a
        // Linux recording can be looked through with nothing installed. At most `most` samples, the first ones. Returns how many were written.
        public static int Script(string file, string program, string into, int most = 400000)
        {
            var rec = Open(file); var d = rec.D; int game = Game(rec); var names = new Dictionary<int, string>(); var maps = new List<Map>(); var kernel = new List<Map>(); int written = 0;
            string Frame(ulong a)
            {
                if (a >> 63 != 0) { var k = Find(kernel, a); return $"{a:x} [unknown] ({(k == null || k.File.StartsWith("[kernel") ? "[kernel.kallsyms]" : k.File)})"; }
                var m = Find(maps, a); if (m == null) return $"{a:x} [unknown] ([unknown])";
                string fn = Symbols.Of(m.File).At(a - m.At + m.Off, true); return $"{a:x} {(fn ?? "[unknown]").Replace('\n', ' ')} ({m.File.Replace(" (deleted)", "")})";
            }
            using (var w = new StreamWriter(into, false, new UTF8Encoding(false), 1 << 20))
            {
                foreach (var e in rec.Events)
                {
                    int at = e.At, type = I32(d, at), size = U16(d, at + 6), stop = at + size;
                    if (type == Comm) { names[I32(d, at + 12)] = Text(d, at + 16, stop - 32); continue; }
                    if (type == Mmap2)
                    {
                        int pid = I32(d, at + 8); if (pid != game && pid != -1) continue; ulong from = U64(d, at + 16), len = U64(d, at + 24), off = U64(d, at + 32); string name = Text(d, at + 72, stop - 32);
                        if (pid == game && (from == 0 || (U32(d, at + 64) & 4) == 0)) continue;   // (an open file, or not code)
                        var to = pid == -1 ? kernel : maps; to.RemoveAll(m => m.At < from + len && m.End > from); to.Add(new Map { At = from, End = from + len, Off = off, File = name }); continue;
                    }
                    if (type != Sample || !rec.Kind.TryGetValue(U64(d, at + 8), out var kind) || kind != "cpu-clock" || I32(d, at + 24) != game) continue;
                    int tid = I32(d, at + 28), body = at + 48, depth = (int)U64(d, body); ulong ip = U64(d, at + 16);
                    string comm = names.TryGetValue(tid, out var n) ? n : program; if (comm == "") comm = program;
                    w.Write($"{comm.Replace(' ', '_')} {game}/{tid} [{I32(d, at + 40):000}] {(e.Time / 1e9).ToString("0.000000", U.Inv)}: 1000000 cpu-clock:\n");
                    bool any = false;
                    for (int i = 0; i < depth && body + 16 + i * 8 <= stop; i++) { ulong a = U64(d, body + 8 + i * 8); if (a >= FirstMark) continue; w.Write("\t" + Frame(a) + "\n"); any = true; }
                    if (!any) w.Write("\t" + Frame(ip) + "\n");
                    w.Write("\n"); if (++written >= most) break;
                }
            }
            return written;
        }

        static Map Find(List<Map> maps, ulong a) { foreach (var m in maps) if (a >= m.At && a < m.End) return m; return null; }
        static string Leaf(Map m) => m.File.StartsWith("[kernel") ? "Linux kernel" : m.File.StartsWith("//anon") || m.File.StartsWith("[anon") || m.File.StartsWith("/memfd:") ? "Unknown" : Path.GetFileName(m.File.Replace(" (deleted)", ""));
        static string Name(ulong ip, List<Map> maps, List<Map> kernel, bool functions)
        {
            if (ip >> 63 != 0) { var k = Find(kernel, ip); return k == null ? "Linux kernel" : Leaf(k); }
            if (maps == null) return "its own code"; var m = Find(maps, ip); if (m == null) return "Unknown"; string f = functions ? Symbols.Of(m.File).At(ip - m.At + m.Off, false) : null; return f == null ? Leaf(m) : Leaf(m) + "!" + f;
        }
        // Where in the game's own part a thread called into the system to wait, and with which call: "module+0x...,call".
        static string Site(byte[] d, int stack, int depth, ulong top, List<Map> maps)
        {
            string call = "a system call"; bool user = false, bare = false;
            for (int i = 0; i < depth; i++)
            {
                ulong a = U64(d, stack + i * 8); if (a >= FirstMark) { user = a == UserPart; continue; } if (!user || a >> 63 != 0) continue;
                var m = Find(maps, a); if (m == null) return null; string leaf = Leaf(m); ulong off = a - m.At + m.Off;
                if (bare && Find(maps, top) is Map by) { m = by; leaf = Leaf(m); off = top - m.At + m.Off; bare = false; i--; }   // (the caller the call stack left out)
                if (!Regex.IsMatch(leaf, @"^(libc|libpthread|ld-linux.*|libstdc\+\+|libc\+\+|librt|libm|\[vdso\])([.-]|$)")) return leaf.Replace(',', ' ') + "+0x" + off.ToString("x") + "," + call.Replace(',', ' ');
                string f = Symbols.Of(m.File).At(off - 1, true); bare = call == "a system call" && f != null && Regex.IsMatch(f, "^(__)?(mprotect|munmap|brk|syscall)$"); call = f ?? leaf;
            }
            return null;
        }

        // The functions of a program or library, from its own list of names (or the .debug file beside it).
        sealed class Symbols
        {
            static readonly Dictionary<string, Symbols> known = new Dictionary<string, Symbols>();
            readonly List<(ulong Off, ulong At, ulong Size)> parts = new List<(ulong, ulong, ulong)>(); bool full; (ulong At, ulong Size, string Name)[] names = new (ulong, ulong, string)[0];
            public static Symbols Of(string file) { lock (known) { if (!known.TryGetValue(file, out var s)) known[file] = s = new Symbols(file); return s; } }
            Symbols(string file)
            {
                try
                {
                    if (!File.Exists(file)) return; var found = new List<(ulong, ulong, string)>(); Load(file, found, true); if (File.Exists(file + ".debug")) Load(file + ".debug", found, false);
                    names = found.GroupBy(x => x.Item1).Select(g => g.First()).OrderBy(x => x.Item1).ToArray();
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { Diagnostics.Log("function names", e, file); }
            }
            void Load(string file, List<(ulong, ulong, string)> into, bool layout)
            {
                using (var s = File.OpenRead(file))
                {
                    byte[] Take(long at, long n) { var b = new byte[n]; s.Position = at; s.ReadExactly(b, 0, b.Length); return b; }
                    if (s.Length < 64) return; var h = Take(0, 64); if (U32(h, 0) != 0x464c457f || h[4] != 2) return;   // (a 64-bit ELF file)
                    if (layout) { int n = U16(h, 56), each = U16(h, 54); var ph = Take((long)U64(h, 32), n * each); for (int i = 0; i < n; i++) if (U32(ph, i * each) == 1) parts.Add((U64(ph, i * each + 8), U64(ph, i * each + 16), U64(ph, i * each + 32))); }
                    int count = U16(h, 60), size = U16(h, 58); if (count == 0) return; var sh = Take((long)U64(h, 40), count * size);
                    for (int i = 0; i < count; i++)
                    {
                        uint type = U32(sh, i * size + 4); if (type != 2 && type != 11) continue; full |= type == 2; int link = I32(sh, i * size + 40) * size;   // (the full list, and the short one other programs see)
                        var sym = Take((long)U64(sh, i * size + 24), (long)U64(sh, i * size + 32)); var str = Take((long)U64(sh, link + 24), (long)U64(sh, link + 32));
                        for (int at = 0; at + 24 <= sym.Length; at += 24) { int k = sym[at + 4] & 15; ulong a = U64(sym, at + 8); if ((k == 2 || k == 10) && a != 0) into.Add((a, U64(sym, at + 16), Text(str, I32(sym, at), str.Length))); }
                    }
                }
            }
            // The function at a place of the file; null when the file does not name all its functions (as a build without its symbols: the few names
            // it shows other programs would pass for the slowest code). nearest: the named one at or before the place, whatever the file tells.
            public string At(ulong off, bool nearest)
            {
                ulong a = 0; bool there = false; foreach (var p in parts) if (off >= p.Off && off < p.Off + p.Size) { a = off - p.Off + p.At; there = true; break; }
                if (!there || names.Length == 0 || (!full && !nearest)) return null;
                int lo = 0, hi = names.Length - 1, i = -1; while (lo <= hi) { int mid = (lo + hi) / 2; if (names[mid].At <= a) { i = mid; lo = mid + 1; } else hi = mid - 1; }
                return i < 0 || (!nearest && a >= names[i].At + names[i].Size) ? null : Plain(names[i].Name);
            }
            [DllImport("libstdc++.so.6")] static extern IntPtr __cxa_demangle(string name, IntPtr into, IntPtr length, out int status);
            [DllImport("libc")] static extern void free(IntPtr p);
            static string Plain(string n)
            {
                if (!n.StartsWith("_Z") || Os.Name != "Linux") return n;
                try { var p = __cxa_demangle(n, IntPtr.Zero, IntPtr.Zero, out var bad); if (bad != 0) return n; var s = Marshal.PtrToStringUTF8(p); free(p); return Regex.Replace(s, @"::h[0-9a-f]{16}$", ""); } catch (DllNotFoundException) { return n; }
            }
        }
    }
}
