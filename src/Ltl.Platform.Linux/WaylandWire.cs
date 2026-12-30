// A small Wayland client: the desktop's own language, spoken over its socket. The Lab uses it to see, photograph and bring
// forward a game's window on a Wayland desktop (WaylandWindows.cs). Written out here because the few messages needed are
// simple, and no library that knows the newer ones is on every PC.
// A message: the object's number, then the message's number and its length, then the values, each filled up to 4 bytes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Ltl
{
    // An event's values, read in order.
    sealed class WireReader
    {
        readonly byte[] b; int at; readonly int end;
        public WireReader(byte[] b, int at, int end) { this.b = b; this.at = at; this.end = end; }
        public uint U() { if (at + 4 > end) throw new InvalidDataException("a Wayland event is too short"); var v = BitConverter.ToUInt32(b, at); at += 4; return v; }
        public int I() => unchecked((int)U());
        public byte[] Bytes() { int n = (int)U(); if (n < 0 || at + n > end) throw new InvalidDataException("a Wayland event is too short"); var v = b.AsSpan(at, n).ToArray(); at += (n + 3) & ~3; return v; }
        public string S() { var v = Bytes(); return Encoding.UTF8.GetString(v, 0, Math.Max(0, v.Length - 1)); }   // (ends with a zero byte)
        public uint[] Numbers() { var v = Bytes(); var n = new uint[v.Length / 4]; Buffer.BlockCopy(v, 0, n, 0, n.Length * 4); return n; }
    }

    sealed unsafe class WaylandWire : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Part { public byte* data; public nuint length; }
        [StructLayout(LayoutKind.Sequential)] struct Packet { public void* name; public uint nameLength; public Part* parts; public nuint partCount; public void* control; public nuint controlLength; public int flags; }
        [StructLayout(LayoutKind.Sequential)] struct Handed { public nuint length; public int level, type, fd, pad; }   // (a file handed over with the message: SCM_RIGHTS)
        [DllImport("libc", SetLastError = true)] static extern int socket(int domain, int type, int protocol); [DllImport("libc", SetLastError = true)] static extern int connect(int fd, byte[] address, uint length);
        [DllImport("libc", SetLastError = true)] static extern nint sendmsg(int fd, Packet* m, int flags); [DllImport("libc", SetLastError = true)] static extern nint recv(int fd, byte* to, nuint length, int flags);
        [DllImport("libc")] static extern int close(int fd); [DllImport("libc")] static extern int shutdown(int fd, int how);

        readonly int fd; uint last = 1; readonly Dictionary<uint, Action<int, WireReader>> listening = new Dictionary<uint, Action<int, WireReader>>();
        // Taken for every message and every event: what the events change is read under it too.
        public readonly object Lock = new object();
        public string Broken { get; private set; }   // why the desktop ended the connection; null: it is there

        public static string SocketFile()
        {
            var name = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"); if (string.IsNullOrEmpty(name)) return null;
            var file = Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "", name); return File.Exists(file) ? file : null;
        }
        public WaylandWire(string file)
        {
            var path = Encoding.UTF8.GetBytes(file); if (path.Length > 107) throw new IOException("the desktop's socket has too long a name");
            fd = socket(1, 1 | 0x80000, 0); var address = new byte[110]; address[0] = 1; path.CopyTo(address, 2);
            if (fd < 0 || connect(fd, address, 110) != 0) { var why = Marshal.GetLastPInvokeErrorMessage(); if (fd >= 0) close(fd); throw new IOException("the desktop's Wayland socket does not answer: " + why); }
            listening[1] = (op, r) => { if (op == 0) { uint o = r.U(), code = r.U(); Broken = $"the desktop refused something (object {o}, error {code}: {r.S()})"; } };   // (wl_display.error)
            new Thread(Read) { IsBackground = true, Name = "Wayland" }.Start();
        }
        // A number for a new object; what it is told goes to this. The desktop wants the numbers in order: the message that makes
        // the object goes out before the next number is taken, so both are done under one Lock (the runner and the overlay ask at once).
        public uint New(Action<int, WireReader> events = null) { lock (Lock) { listening[++last] = events; return last; } }
        // An object the desktop itself made (a window in its list).
        public void Listen(uint id, Action<int, WireReader> events) { lock (Lock) listening[id] = events; }
        public void Forget(uint id) { lock (Lock) listening.Remove(id); }

        // args: uint, int, string or byte[]; file: a file descriptor that goes with it.
        public void Send(uint id, int op, params object[] args) => Send(-1, id, op, args);
        public void Send(int file, uint id, int op, params object[] args)
        {
            var m = new MemoryStream(); var w = new BinaryWriter(m); w.Write(id); w.Write(0);
            foreach (var a in args)
                switch (a)
                {
                    case uint u: w.Write(u); break;
                    case int i: w.Write(i); break;
                    case string s: Fill(w, Encoding.UTF8.GetBytes(s + "\0")); break;
                    case byte[] b: Fill(w, b); break;
                    default: throw new ArgumentException("not a Wayland value: " + a);
                }
            var bytes = m.ToArray(); BitConverter.GetBytes((uint)bytes.Length << 16 | (uint)op).CopyTo(bytes, 4);
            lock (Lock)
            {
                if (Broken != null) throw new IOException(Broken);
                fixed (byte* p = bytes)
                    for (int sent = 0; sent < bytes.Length;)
                    {
                        var part = new Part { data = p + sent, length = (nuint)(bytes.Length - sent) }; var h = new Handed { length = 20, level = 1, type = 1, fd = file }; var packet = new Packet { parts = &part, partCount = 1 };
                        if (file >= 0 && sent == 0) { packet.control = &h; packet.controlLength = (nuint)sizeof(Handed); }
                        var n = sendmsg(fd, &packet, 0x4000); if (n < 0) { if (Marshal.GetLastPInvokeError() == 4) continue; Broken = Broken ?? "the desktop's connection ended: " + Marshal.GetLastPInvokeErrorMessage(); throw new IOException(Broken); }
                        sent += (int)n;
                    }
            }
        }
        static void Fill(BinaryWriter w, byte[] b) { w.Write((uint)b.Length); w.Write(b); for (int i = b.Length; i % 4 != 0; i++) w.Write((byte)0); }

        // Waits until the desktop has done everything asked so far (its events have then been read).
        public void Sync(int timeoutMs = 5000)
        {
            bool done = false; uint id; lock (Lock) { id = New((op, r) => done = true); Send(1, 0, id); } Wait(() => done, timeoutMs, "the desktop did not answer"); Forget(id);
        }
        public void Wait(Func<bool> so, int timeoutMs, string otherwise)
        {
            lock (Lock) for (long end = Environment.TickCount64 + timeoutMs; !so();) { if (Broken != null) throw new IOException(Broken); int left = (int)(end - Environment.TickCount64); if (left <= 0) throw new TimeoutException(otherwise); Monitor.Wait(Lock, left); }
        }
        // Reads all the time: a desktop ends the connection of a program that leaves its messages lying.
        void Read()
        {
            try { ReadAll(); } finally { lock (Lock) { Broken = Broken ?? "the desktop ended the connection"; ended = true; close(fd); Monitor.PulseAll(Lock); } }   // (nothing is sent any more once it is Broken)
        }
        void ReadAll()
        {
            var b = new byte[65536 * 2]; int have = 0;
            while (true)
            {
                nint n; fixed (byte* p = b) n = recv(fd, p + have, (nuint)(b.Length - have), 0x40000000);   // (0x40000000: files handed over are closed when a program is started)
                if (n < 0 && Marshal.GetLastPInvokeError() == 4) continue;
                lock (Lock)
                {
                    if (n <= 0) { Broken = Broken ?? "the desktop ended the connection"; Monitor.PulseAll(Lock); return; }
                    have += (int)n; int at = 0;
                    while (have - at >= 8)
                    {
                        uint id = BitConverter.ToUInt32(b, at), head = BitConverter.ToUInt32(b, at + 4); int size = (int)(head >> 16); if (size < 8) { Broken = "the desktop's messages could not be read"; Monitor.PulseAll(Lock); return; } if (have - at < size) break;
                        if (listening.TryGetValue(id, out var to) && to != null) try { to((int)(head & 0xffff), new WireReader(b, at + 8, at + size)); } catch (Exception e) when (e is InvalidDataException || e is IOException) { Broken = Broken ?? e.Message; }
                        at += size;
                    }
                    Buffer.BlockCopy(b, at, b, 0, have - at); have -= at; Monitor.PulseAll(Lock);
                }
            }
        }
        bool ended;
        public void Dispose() { lock (Lock) if (!ended) shutdown(fd, 2); }   // (the reader ends by it, and closes it)
    }
}
