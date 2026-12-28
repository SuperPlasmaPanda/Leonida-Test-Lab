// For the checks: a stand-in for a Wayland desktop, on a socket of its own, that offers what it is told to. As a real one it
// wants the numbers of new objects in order, and ends the connection of a program that skips one.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Ltl
{
    sealed class WaylandStandIn : IDisposable
    {
        readonly Socket door = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified); readonly (string What, uint Version)[] offers;
        public readonly string File = Path.Combine(Path.GetTempPath(), "ltl-desk-" + Guid.NewGuid().ToString("N").Substring(0, 8)); public volatile string Wrong; public volatile bool KeepsOn;   // (KeepsOn: a program keeps the screen on)
        public volatile int Open;
        public WaylandStandIn(params (string What, uint Version)[] offers)
        {
            this.offers = offers; door.Bind(new UnixDomainSocketEndPoint(File)); door.Listen();
            new Thread(() => { try { while (true) { var one = door.Accept(); Interlocked.Increment(ref Open); new Thread(() => { try { Serve(one); } catch (Exception e) when (e is SocketException || e is IOException || e is ObjectDisposedException) { } finally { one.Dispose(); Interlocked.Decrement(ref Open); } }) { IsBackground = true }.Start(); } } catch (Exception e) when (e is SocketException || e is ObjectDisposedException) { } }) { IsBackground = true, Name = "stand-in desktop" }.Start();
        }
        void Serve(Socket s)
        {
            using var net = new NetworkStream(s); uint next = 2; var kinds = new Dictionary<uint, string> { [1] = "wl_display" }; var head = new byte[8];
            void Say(uint id, int op, params object[] values) { var m = new MemoryStream(); var w = new BinaryWriter(m); w.Write(id); w.Write(0); foreach (var v in values) if (v is uint u) w.Write(u); else { var b = Encoding.UTF8.GetBytes((string)v + "\0"); w.Write((uint)b.Length); w.Write(b); while (m.Length % 4 != 0) w.Write((byte)0); } var all = m.ToArray(); BitConverter.GetBytes((uint)all.Length << 16 | (uint)op).CopyTo(all, 4); net.Write(all); }
            bool New(uint id, string kind) { if (id != next) { Wrong = $"object {id} came, {next} was next"; Say(1, 0, 1u, 0u, "invalid object id"); return false; } next++; kinds[id] = kind; return true; }
            while (true)
            {
                net.ReadExactly(head); uint id = BitConverter.ToUInt32(head, 0), size = BitConverter.ToUInt32(head, 4) >> 16; int op = head[4]; var body = new byte[size - 8]; net.ReadExactly(body); var r = new WireReader(body, 0, body.Length); var kind = kinds.GetValueOrDefault(id, "");
                if (id == 1 && op == 0) { var done = r.U(); if (!New(done, "callback")) return; Say(done, 0, 0u); }
                else if (id == 1) { var list = r.U(); if (!New(list, "registry")) return; for (int i = 0; i < offers.Length; i++) Say(list, 0, (uint)i + 1, offers[i].What, offers[i].Version); }
                else if (kind == "registry") { r.U(); var what = r.S(); r.U(); if (!New(r.U(), what)) return; }
                else if (kind == "ext_idle_notifier_v1" && op > 0) { var idle = r.U(); if (!New(idle, "idle")) return; if (op == 2 || !KeepsOn) Say(idle, 0); }   // (nobody has used the PC for a while)
            }
        }
        public void Dispose() { door.Dispose(); System.IO.File.Delete(File); }
    }
}
