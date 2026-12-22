// "The tests are done", told by the desktop's own notification (org.freedesktop.Notifications), which stays in its list until
// it is seen. For COSMIC: it shows an X11 window's wish to be looked at nowhere (its compositor and its taskbar read none:
// source of December 2026), where Windows blinks the taskbar button. A click on it brings the Test Lab to the front.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Tmds.DBus.Protocol;

namespace Ltl
{
    static class Notice
    {
        const string Service = "org.freedesktop.Notifications", At = "/org/freedesktop/Notifications";
        static DBusConnection bus; static uint last;   // (kept: a click is told only to the one who asked)
        public static async Task Show(string title, string text, Action clicked, string address = null)
        {
            address ??= DBusAddress.Session; if (string.IsNullOrEmpty(address)) return;
            bus?.Dispose(); var c = bus = new DBusConnection(address); await c.ConnectAsync();
            await c.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Sender = Service, Path = At, Interface = Service, Member = "ActionInvoked" },
                (Message m, object _) => m.GetBodyReader().ReadUInt32(), (Notification<uint> n) => { if (n.HasValue && n.Value == last) clicked(); }, false);
            MessageBuffer Call()
            {
                using var w = c.GetMessageWriter(); w.WriteMethodCallHeader(Service, At, Service, "Notify", "susssasa{sv}i");
                w.WriteString("Leonida Test Lab"); w.WriteUInt32(last); w.WriteString("leonida-test-lab"); w.WriteString(title); w.WriteString(text);   // (last: a new one takes the place of the one before)
                w.WriteArray(new[] { "default", "Open the Test Lab" }); w.WriteDictionary(new Dictionary<string, VariantValue> { ["desktop-entry"] = "leonida-test-lab" }); w.WriteInt32(-1); return w.CreateMessage();
            }
            last = await c.CallMethodAsync(Call(), (Message m, object _) => m.GetBodyReader().ReadUInt32(), null);
        }

        // For the checks: a desktop that takes one notification, on a bus of its own, and the person's click on it.
        sealed class StandIn(DBusConnection c) : IPathMethodHandler
        {
            public string Title, Entry; public string[] Actions;
            public string Path => At; public bool HandlesChildPaths => false;
            public ValueTask HandleMethodAsync(MethodContext q)
            {
                var r = q.Request.GetBodyReader(); r.ReadString(); r.ReadUInt32(); r.ReadString(); Title = r.ReadString(); r.ReadString(); Actions = r.ReadArrayOfString(); Entry = r.ReadDictionaryOfStringToVariantValue()["desktop-entry"].GetString();
                using (var w = q.CreateReplyWriter("u")) { w.WriteUInt32(7); q.Reply(w.CreateMessage()); } return default;
            }
            public void Click(uint id) { using var w = c.GetMessageWriter(); w.WriteSignalHeader(null, At, Service, "ActionInvoked", "us"); w.WriteUInt32(id); w.WriteString("default"); c.TrySendMessage(w.CreateMessage()); }
        }
        public static void Check()
        {
            if (Sys.Program("dbus-daemon") == null) return; using var own = new PortalStandIn(false); using var c = new DBusConnection(own.Address); c.ConnectAsync().AsTask().Wait(3000);
            var desk = new StandIn(c); c.AddMethodHandler(desk); c.RequestNameAsync(Service, RequestNameOptions.None).Wait(3000); int clicks = 0;
            try
            {
                Show("Tests done", "x", () => System.Threading.Interlocked.Increment(ref clicks), own.Address).Wait(5000);
                if (desk.Title != "Tests done" || desk.Entry != "leonida-test-lab" || desk.Actions.First() != "default") throw new Exception($"told: {desk.Title}, {desk.Entry}, {string.Join(",", desk.Actions ?? [])}");
                desk.Click(6); desk.Click(7); for (int i = 0; i < 100 && clicks == 0; i++) System.Threading.Thread.Sleep(10); System.Threading.Thread.Sleep(50); if (clicks != 1) throw new Exception(clicks + " clicks heard of 1");
            }
            finally { bus?.Dispose(); bus = null; last = 0; }
        }
    }
}
