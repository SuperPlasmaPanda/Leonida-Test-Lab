// A small memory dump of a game that crashed, like the one Windows keeps: where every thread was, the threads' stacks, the
// list of loaded files and the files' own small data, whatever the game's size (a real build's whole memory is many GB).
// No tool and no change to the system is needed. When a program crashes, Linux holds it still while the system reads its
// memory (/proc/<pid>/status says "CoreDumping: 1"); in that moment its memory and threads can be read here too.
//   Watch   follows a started game and everything it starts, until they end; the dump goes to Crash.SmallDumps/<pid>.core
//   Write   the dump itself, in Linux' own core format: gdb and lldb open it ("gdb <the game> <run>-crash.core", then "bt")
//   Stopped the thread that crashed and where, in words, for the crash record
// Only the place in the code and on the stack is known of a thread (/proc/<pid>/task/<tid>/stat), not its other registers. Its frame
// pointer, which a debugger needs to go up from the system's own functions, is worked out from the stack (FrameOf).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Ltl
{
    static class SmallDump
    {
        const int Every = 40, Look = 1000;                                       // ms: between two looks at a game; between two looks for programs it started
        const long StackMost = 1 << 20, DataMost = 1 << 20, AllMost = 64 << 20;  // bytes: of one stack; of one file's data; of everything

        sealed class Map { public ulong From, To, Offset; public string May, File; public bool Runs => May[2] == 'x'; }
        sealed class Thread1 { public int Id; public string Name; public ulong At, Stack, Frame; public bool Crashed; }
        sealed class Watched { public int Id; public SafeFileHandle Memory; public bool Done; }

        // of: every running program of the same start, by its mark. A start script that is gone within a second leaves its game with nobody to find it by.
        public static void Watch(int pid, Action<int> started, Func<List<int>> of)
        {
            // (a dump nobody made a record of, such as a helper program's, goes after a week)
            if (Directory.Exists(Crash.SmallDumps)) foreach (var f in new DirectoryInfo(Crash.SmallDumps).GetFiles().Where(f => f.LastWriteTime < DateTime.Now.AddDays(-7))) try { f.Delete(); } catch (IOException) { }
            var t = new Thread(() => { try { Follow(pid, started, of); } catch (Exception e) { Note($"watching {pid} ended: {e.Message}"); } }) { IsBackground = true, Name = "small dump" }; t.Start();
        }
        static void Note(string s) => U.Log(Lab.R("runner-errors.txt"), $"{DateTime.Now:s} small dump: {s}");

        static void Follow(int first, Action<int> started, Func<List<int>> of)
        {
            var all = new List<Watched>(); long look = 0;
            bool Add(IEnumerable<int> ids)
            {
                int had = all.Count;
                foreach (var id in ids.Distinct().ToList())
                    if (all.All(w => w.Id != id))
                    {
                        // (the memory is opened while the program is well: Linux asks for the right to read it only then)
                        SafeFileHandle m = null; try { m = File.OpenHandle($"/proc/{id}/mem", FileMode.Open, FileAccess.Read, FileShare.ReadWrite); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { if (!Ended(Read($"/proc/{id}/status"))) Note($"the memory of {id} may not be read: {e.Message}"); }
                        all.Add(new Watched { Id = id, Memory = m }); if (id != first) started(id);
                    }
                return all.Count > had;
            }
            while (true)
            {
                if (Environment.TickCount64 >= look)
                {
                    look = Environment.TickCount64 + Look;
                    // (a program can become another one under the same number, as a script that ends in `exec`: its old memory reads as nothing)
                    foreach (var w in all.Where(w => !w.Done)) try { var m = File.OpenHandle($"/proc/{w.Id}/mem", FileMode.Open, FileAccess.Read, FileShare.ReadWrite); w.Memory?.Dispose(); w.Memory = m; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                    Add(Family(first).Concat(all.Where(w => !w.Done).SelectMany(w => Family(w.Id))));
                }
                foreach (var w in all.Where(w => !w.Done))
                {
                    var say = Read($"/proc/{w.Id}/status"); if (Ended(say)) { w.Done = true; w.Memory?.Dispose(); continue; }
                    if (!say.Contains("\nCoreDumping:\t1")) continue;
                    w.Done = true; if (w.Memory == null) continue;
                    try { Directory.CreateDirectory(Crash.SmallDumps); Write(w.Id, w.Memory, Path.Combine(Crash.SmallDumps, w.Id + ".core")); } catch (Exception e) { Note($"none made of {w.Id}: {e.Message}"); }
                    w.Memory.Dispose();
                }
                if (all.All(w => w.Done) && !Add(of())) return;
                Thread.Sleep(Every);
            }
        }
        // Gone, or ended and only its number is still kept (until the program that started it asks how it went). A game starts dozens of short ones.
        static bool Ended(string status) => status == null || status.Contains("\nState:\tZ");
        // A program and everything it started that is still running.
        static IEnumerable<int> Family(int pid)
        {
            if (!Directory.Exists("/proc/" + pid)) yield break; yield return pid;
            foreach (var t in Sys.Folders($"/proc/{pid}/task")) foreach (var c in (Read(t + "/children") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)) foreach (var id in Family(int.Parse(c))) yield return id;
        }
        static string Read(string file) { try { return File.ReadAllText(file); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; } }
        static byte[] Bytes(string file) { try { return File.ReadAllBytes(file); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return new byte[0]; } }

        static List<Thread1> Threads(int pid)
        {
            var l = new List<Thread1>();
            foreach (var d in Sys.Folders($"/proc/{pid}/task"))
            {
                var s = Read(d + "/stat"); if (s == null) continue; int a = s.IndexOf('('), b = s.LastIndexOf(')'); var f = s.Substring(b + 2).Split(' ');   // (f[0] is field 3, the state)
                const ulong dumping = 0x200; l.Add(new Thread1 { Id = int.Parse(Path.GetFileName(d)), Name = s.Substring(a + 1, b - a - 1), Crashed = (ulong.Parse(f[6]) & dumping) != 0, Stack = ulong.Parse(f[26]), At = ulong.Parse(f[27]) });
            }
            return l.OrderByDescending(t => t.Crashed).ThenBy(t => t.Id).ToList();
        }
        static List<Map> Maps(int pid) => (Read($"/proc/{pid}/maps") ?? "").Split('\n').Where(l => l != "").Select(l =>
        {
            var p = l.Split(' ', 6); var r = p[0].Split('-'); ulong hex(string x) => ulong.Parse(x, NumberStyles.HexNumber); return new Map { From = hex(r[0]), To = hex(r[1]), May = p[1], Offset = hex(p[2]), File = p.Length > 5 ? p[5].Trim() : "" };
        }).ToList();

        static void Write(int pid, SafeFileHandle memory, string to)
        {
            var threads = Threads(pid); var maps = Maps(pid); if (threads.Count == 0 || maps.Count == 0) throw new InvalidOperationException("it was gone too soon");
            var parts = new List<(ulong At, byte[] Is)>(); long all = 0;
            void Take(ulong from, ulong end)
            {
                long size = Math.Min((long)(end - from), AllMost - all); if (size <= 0) return;
                var b = new byte[size]; int n = 0; try { while (n < size) { int k = RandomAccess.Read(memory, b.AsSpan(n), (long)from + n); if (k <= 0) break; n += k; } } catch (IOException) { }   // (what could be read before a hole is kept)
                if (n > 0) { parts.Add((from, n == size ? b : b[..n])); all += n; }
            }
            // The stacks first (from where each thread is, 128 bytes below it that it may use, to the stack's end), then the loaded files' own data and small memory.
            foreach (var t in threads) if (maps.FirstOrDefault(m => t.Stack >= m.From && t.Stack < m.To) is Map m)
                { int had = parts.Count; Take(Math.Max(m.From, t.Stack - 128 & ~15UL), Math.Min(m.To, t.Stack + (ulong)StackMost)); if (parts.Count > had) t.Frame = FrameOf(t.Stack, parts[had], maps); }
            // (a file's pages just before its data were written once, at its start, and hold the list of loaded libraries: a debugger needs them)
            bool Data(Map m) { int i = maps.IndexOf(m); return m.May == "rw-p" || m.May == "r--p" && i + 1 < maps.Count && maps[i + 1].May == "rw-p" && maps[i + 1].File == m.File && m.File != ""; }
            foreach (var m in maps.Where(m => Data(m) && (long)(m.To - m.From) <= DataMost && !parts.Any(p => p.At < m.To && p.At + (ulong)p.Is.Length > m.From))) Take(m.From, m.To);
            foreach (var t in threads.Take(1)) if (maps.FirstOrDefault(m => t.At >= m.From && t.At < m.To) is Map m && !m.File.StartsWith("/")) Take(Math.Max(m.From, t.At - 256), Math.Min(m.To, t.At + 256));   // (code the game made itself is in no file)
            File.WriteAllText(Path.ChangeExtension(to, ".txt"), Stopped(threads, maps, parts) + "\n"); Save(to, pid, threads, maps, parts);
        }

        // The nearest frame record on a stack: a place that holds the address of a higher one (or 0, the last) and, right after it, a
        // place in code to return to. 0: none, as in a program built without them (a debugger then goes by the stack alone).
        static ulong FrameOf(ulong stack, (ulong At, byte[] Is) part, List<Map> maps)
        {
            ulong end = part.At + (ulong)part.Is.Length;
            for (int i = (int)((stack + 7 & ~7UL) - part.At); i + 16 <= part.Is.Length; i += 8)
            {
                ulong at = part.At + (ulong)i, up = BitConverter.ToUInt64(part.Is, i), back = BitConverter.ToUInt64(part.Is, i + 8);
                if ((up == 0 || up > at && up < end && up % 8 == 0) && maps.Any(m => m.Runs && back > m.From && back < m.To)) return at;
            }
            return 0;
        }

        static string Place(ulong at, List<Map> maps)
        {
            var m = maps.FirstOrDefault(x => at >= x.From && at < x.To); if (m == null) return $"0x{at:x}, where nothing is loaded";
            if (!m.File.StartsWith("/")) return $"0x{at:x}" + (m.File == "" ? ", code the game made itself" : " " + m.File); return $"{Path.GetFileName(m.File)}+0x{at - m.From + m.Offset:x}";
        }
        // The thread that crashed and where; when that is one of the system's libraries, also the nearest place on its stack that is the game's own.
        static string Stopped(List<Thread1> threads, List<Map> maps, List<(ulong At, byte[] Is)> parts)
        {
            var t = threads[0]; var s = $"stopped at: {Place(t.At, maps)}, thread \"{t.Name}\" of {threads.Count}"; bool System(Map m) => m.File.StartsWith("/usr/") || m.File.StartsWith("/lib");
            if (maps.FirstOrDefault(m => t.At >= m.From && t.At < m.To) is Map at && !System(at) || parts.Count == 0) return s;
            var stack = parts[0].Is; for (int i = 0; i + 8 <= stack.Length; i += 8) { ulong v = BitConverter.ToUInt64(stack, i); if (maps.FirstOrDefault(m => v >= m.From && v < m.To && m.Runs && m.File.StartsWith("/") && !System(m)) != null) return s + ", most likely called from " + Place(v, maps); }
            return s;
        }

        // ---------------- the file: an ELF core, its notes and the memory ----------------
        static void Save(string to, int pid, List<Thread1> threads, List<Map> maps, List<(ulong At, byte[] Is)> parts)
        {
            var notes = new MemoryStream(); void Pad(Stream s) { while (s.Position % 4 != 0) s.WriteByte(0); }
            void Add(uint kind, byte[] data) { var w = new BinaryWriter(notes); w.Write(5); w.Write(data.Length); w.Write(kind); w.Write(Encoding.ASCII.GetBytes("CORE\0")); Pad(notes); w.Write(data); Pad(notes); }
            byte[] Made(int size, Action<Action<int, ulong>> fill) { var b = new byte[size]; fill((at, v) => BitConverter.TryWriteBytes(b.AsSpan(at), v)); return b; }
            // (the layouts are Linux' own for 64-bit x86: elf_prstatus, elf_prpsinfo, NT_FILE)
            byte[] Status(Thread1 t) => Made(336, put => { put(32, (uint)t.Id); const int registers = 112; put(registers + 4 * 8, t.Frame); put(registers + 16 * 8, t.At); put(registers + 17 * 8, 0x33); put(registers + 19 * 8, t.Stack); put(registers + 20 * 8, 0x2b); });
            Add(1, Status(threads[0]));
            var info = new byte[136]; BitConverter.TryWriteBytes(info.AsSpan(24), pid); var name = Encoding.UTF8.GetBytes((Read($"/proc/{pid}/comm") ?? "").Trim()); Array.Copy(name, 0, info, 40, Math.Min(15, name.Length)); Add(3, info);
            Add(6, Bytes($"/proc/{pid}/auxv"));
            var files = maps.Where(m => m.File.StartsWith("/") && !m.File.StartsWith("/dev/") && !m.File.StartsWith("/memfd:")).ToList(); var list = new MemoryStream(); var fw = new BinaryWriter(list);
            fw.Write((ulong)files.Count); fw.Write(4096UL); foreach (var m in files) { fw.Write(m.From); fw.Write(m.To); fw.Write(m.Offset / 4096); } foreach (var m in files) fw.Write(Encoding.UTF8.GetBytes(m.File + "\0")); Add(0x46494c45, list.ToArray());
            foreach (var t in threads.Skip(1)) Add(1, Status(t));

            using (var f = new FileStream(to, FileMode.Create)) using (var w = new BinaryWriter(f))
            {
                int heads = 1 + parts.Count; long at = 64 + 56L * heads;
                w.Write(new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0 }); w.Write((ushort)4); w.Write((ushort)62); w.Write(1); w.Write(0L); w.Write(64L); w.Write(0L); w.Write(0); w.Write((ushort)64); w.Write((ushort)56); w.Write((ushort)heads); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0);
                void Head(int kind, int may, long place, ulong address, long size) { w.Write(kind); w.Write(may); w.Write(place); w.Write(address); w.Write(0L); w.Write(size); w.Write(kind == 1 ? size : 0L); w.Write(kind == 1 ? 1L : 4L); }
                Head(4, 0, at, 0, notes.Length); at += notes.Length; foreach (var p in parts) { Head(1, 6, at, p.At, p.Is.Length); at += p.Is.Length; }
                w.Write(notes.ToArray()); foreach (var p in parts) w.Write(p.Is);
            }
        }
    }
}
