// The desktop is asked to leave the screens on while a game the Lab started is open (org.freedesktop.ScreenSaver, Inhibit:
// the request video players make; COSMIC, KDE and GNOME have it). COSMIC reads no other one: not systemd's. The request
// lasts as long as its connection, so it ends with the Lab too, however that ends, and no setting of the person is changed.
using System;
using System.Threading;
using Tmds.DBus.Protocol;

namespace Ltl
{
    static class StayOn
    {
        const string Service = "org.freedesktop.ScreenSaver", At = "/org/freedesktop/ScreenSaver";
        static readonly object gate = new object(); static DBusConnection held; static Timer end; static bool asking; static int turn;
        public static bool Held { get { lock (gate) return held != null; } }
        // Asked again while the game is open; without that it is let go after forMs (a test that stopped without a word).
        public static void Ask(int forMs = 150000, string address = null)
        {
            address ??= DBusAddress.Session; if (string.IsNullOrEmpty(address)) return; int mine;
            lock (gate) { end ??= new Timer(_ => LetGo()); end.Change(forMs, Timeout.Infinite); if (held != null || asking) return; asking = true; mine = turn; }
            ThreadPool.QueueUserWorkItem(async _ =>
            {
                DBusConnection c = null; bool got = false;
                try
                {
                    c = new DBusConnection(address); await c.ConnectAsync();
                    MessageBuffer Call() { using var w = c.GetMessageWriter(); w.WriteMethodCallHeader(Service, At, Service, "Inhibit", "ss"); w.WriteString("Leonida Test Lab"); w.WriteString("A game is open"); return w.CreateMessage(); }
                    await c.CallMethodAsync(Call(), (Message m, object _) => m.GetBodyReader().ReadUInt32(), null); got = true;
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (a desktop without it: the next call asks again)
                lock (gate) { asking = false; if (got && mine == turn) { held = c; c = null; } }
                c?.Dispose();   // (the game closed meanwhile)
            });
        }
        public static void LetGo() { DBusConnection c; lock (gate) { turn++; c = held; held = null; end?.Change(Timeout.Infinite, Timeout.Infinite); } c?.Dispose(); }

        // For the checks: a desktop on a bus of its own that is asked, and sees the one who asked leave.
        sealed class StandIn : IPathMethodHandler
        {
            public int Asked; public string Who, By; public string Path => At; public bool HandlesChildPaths => false;
            public System.Threading.Tasks.ValueTask HandleMethodAsync(MethodContext q)
            {
                var r = q.Request.GetBodyReader(); Who = r.ReadString(); By = q.Request.SenderAsString; using (var w = q.CreateReplyWriter("u")) { w.WriteUInt32(5); q.Reply(w.CreateMessage()); }
                Interlocked.Increment(ref Asked); return default;
            }
        }
        public static void Check()
        {
            if (Sys.Program("dbus-daemon") == null || Held) return; using var own = new PortalStandIn(false); using var c = new DBusConnection(own.Address); c.ConnectAsync().AsTask().Wait(3000);
            var desk = new StandIn(); c.AddMethodHandler(desk); c.RequestNameAsync(Service, RequestNameOptions.None).Wait(3000);
            bool here(string name) { MessageBuffer Call() { using var w = c.GetMessageWriter(); w.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s"); w.WriteString(name); return w.CreateMessage(); } var t = c.CallMethodAsync(Call(), (Message m, object _) => m.GetBodyReader().ReadBool(), null); t.Wait(3000); return t.Result; }
            void until(Func<bool> so, string not) { for (int i = 0; i < 300; i++) { if (so()) return; Thread.Sleep(10); } throw new Exception(not); }
            try
            {
                Ask(60000, own.Address); until(() => Held, "the desktop was not asked"); Ask(60000, own.Address); Thread.Sleep(50);
                if (desk.Asked != 1 || desk.Who != "Leonida Test Lab" || !here(desk.By)) throw new Exception($"asked {desk.Asked} times by {desk.Who}");
                var first = desk.By; LetGo(); until(() => !here(first), "still held after the game closed");
                Ask(200, own.Address); until(() => desk.Asked == 2, "not asked for the next game"); until(() => !Held && !here(desk.By), "still held when nobody asked again");
            }
            finally { LetGo(); }
        }
    }
}
