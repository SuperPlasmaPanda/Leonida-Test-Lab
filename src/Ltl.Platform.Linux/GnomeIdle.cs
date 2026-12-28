// GNOME's own answers to two questions (its Wayland desktop has no notices for them): how long nobody has touched the PC
// (org.gnome.Mutter.IdleMonitor), and whether a program keeps the screen on (org.gnome.SessionManager, IsInhibited).
using System;
using System.Threading.Tasks;
using Tmds.DBus.Protocol;

namespace Ltl
{
    static class GnomeIdle
    {
        static readonly object gate = new object(); static DBusConnection bus; static string busAt; static long notBefore;
        public static uint? Ms(string address = null) => Ask(address, "org.gnome.Mutter.IdleMonitor", "/org/gnome/Mutter/IdleMonitor/Core", "org.gnome.Mutter.IdleMonitor", "GetIdletime", null, r => (uint?)Math.Min(r.ReadUInt64(), uint.MaxValue));
        // (8: the session being marked as idle, which is what turns the screen off)
        public static bool KeptOn(string address = null) => Ask(address, "org.gnome.SessionManager", "/org/gnome/SessionManager", "org.gnome.SessionManager", "IsInhibited", 8, r => (bool?)r.ReadBool()) == true;

        delegate T? Reads<T>(Reader r) where T : struct;
        static T? Ask<T>(string address, string who, string path, string of, string what, uint? with, Reads<T> read) where T : struct
        {
            address ??= DBusAddress.Session; if (string.IsNullOrEmpty(address)) return null;
            lock (gate)
            {
                if (address == busAt && Environment.TickCount64 < notBefore) return null;
                try
                {
                    if (bus == null || busAt != address) { bus?.Dispose(); bus = null; busAt = address; notBefore = 0; var c = new DBusConnection(address); if (!Task.Run(async () => await c.ConnectAsync()).Wait(2000)) { c.Dispose(); throw new TimeoutException(); } bus = c; }
                    MessageBuffer Call() { using var w = bus.GetMessageWriter(); w.WriteMethodCallHeader(who, path, of, what, with == null ? null : "u"); if (with is uint u) w.WriteUInt32(u); return w.CreateMessage(); }
                    var answer = Task.Run(() => bus.CallMethodAsync(Call(), (Message m, object _) => read(m.GetBodyReader()), null));   // (Task.Run: the window's own thread may ask, and an answer that has to come back to it would wait for itself)
                    if (!answer.Wait(2000)) throw new TimeoutException(); return answer.Result;
                }
                // (no GNOME: nobody has that name. Not asked again for a minute, or every look would ask the message bus for nothing)
                catch (Exception e) { Diagnostics.Skipped(e); bus?.Dispose(); bus = null; notBefore = Environment.TickCount64 + 60000; return null; }
            }
        }

        // For the checks: a GNOME on a message bus of its own.
        sealed class StandIn(string path) : IPathMethodHandler
        {
            public ulong Idle; public bool Kept; public string Path => path; public bool HandlesChildPaths => false;
            public ValueTask HandleMethodAsync(MethodContext q)
            {
                if (q.Request.MemberAsString == "GetIdletime") { using var w = q.CreateReplyWriter("t"); w.WriteUInt64(Idle); q.Reply(w.CreateMessage()); }
                else if (q.Request.MemberAsString == "IsInhibited" && q.Request.GetBodyReader().ReadUInt32() == 8) { using var w = q.CreateReplyWriter("b"); w.WriteBool(Kept); q.Reply(w.CreateMessage()); }
                else q.ReplyUnknownMethodError();
                return default;
            }
        }
        public static void Check()
        {
            if (Sys.Program("dbus-daemon") == null) return; void must(bool so, string what) { if (!so) throw new Exception(what); }
            try
            {
                using (var none = new PortalStandIn(false)) must(Ms(none.Address) == null && !KeptOn(none.Address), "a desktop that is not GNOME answered");
                using var own = new PortalStandIn(false); using var c = new DBusConnection(own.Address); c.ConnectAsync().AsTask().Wait(3000);
                StandIn clock = new StandIn("/org/gnome/Mutter/IdleMonitor/Core") { Idle = 754321 }, session = new StandIn("/org/gnome/SessionManager"); c.AddMethodHandler(clock); c.AddMethodHandler(session);
                foreach (var name in new[] { "org.gnome.Mutter.IdleMonitor", "org.gnome.SessionManager" }) c.RequestNameAsync(name, RequestNameOptions.None).Wait(3000);
                must(Ms(own.Address) == 754321, "GNOME's clock: " + Ms(own.Address)); must(!KeptOn(own.Address), "nothing keeps the screen on"); session.Kept = true; must(KeptOn(own.Address), "a film that keeps the screen on was not told");
            }
            finally { lock (gate) { bus?.Dispose(); bus = null; busAt = null; notBefore = 0; } }
        }
    }
}
