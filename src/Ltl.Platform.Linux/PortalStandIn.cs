// For the checks: a stand-in for the desktop's service for shortcuts, on a message bus of its own, that answers as the portal's
// description says (org.freedesktop.portal.GlobalShortcuts.xml). Nothing of the person's desktop is asked or shown.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tmds.DBus.Protocol;

namespace Ltl
{
    sealed class PortalStandIn : IPathMethodHandler, IDisposable
    {
        readonly Process daemon; readonly DBusConnection bus; public readonly string Address; readonly string rules; readonly bool refuse; string session;
        public string Trigger, Named; public bool Closed;
        public string Path => "/org/freedesktop/portal/desktop"; public bool HandlesChildPaths => true;
        public PortalStandIn(bool refuse)
        {
            this.refuse = refuse;
            // (a line of its own, asking the system's guard nothing: the check has to run in a closed box too)
            rules = System.IO.Path.GetTempFileName(); System.IO.File.WriteAllText(rules, "<busconfig><type>session</type><listen>unix:tmpdir=/tmp</listen><auth>EXTERNAL</auth><apparmor mode=\"disabled\"/><policy context=\"default\"><allow send_destination=\"*\" eavesdrop=\"true\"/><allow eavesdrop=\"true\"/><allow own=\"*\"/></policy></busconfig>");
            daemon = Process.Start(new ProcessStartInfo("dbus-daemon", $"--config-file={rules} --nofork --nopidfile --print-address") { RedirectStandardOutput = true, UseShellExecute = false }); Address = daemon.StandardOutput.ReadLine();
            bus = new DBusConnection(Address); bus.ConnectAsync().AsTask().Wait(3000); bus.AddMethodHandler(this); bus.RequestNameAsync("org.freedesktop.portal.Desktop", RequestNameOptions.None).Wait(3000);
        }
        public ValueTask HandleMethodAsync(MethodContext c)
        {
            var r = c.Request.GetBodyReader(); var who = c.Request.SenderAsString.TrimStart(':').Replace('.', '_'); string token = null; Dictionary<string, VariantValue> results = null;
            switch (c.Request.MemberAsString)
            {
                case "Get": using (var m = c.CreateReplyWriter("v")) { m.WriteVariantUInt32(1); c.Reply(m.CreateMessage()); } return default;
                case "Register": Named = r.ReadString(); Empty(c); return default;
                case "Close": Closed = c.Request.PathAsString == session; Empty(c); return default;
                case "CreateSession":
                    var o = r.ReadDictionaryOfStringToVariantValue(); token = o["handle_token"].GetString(); session = $"{Path}/session/{who}/{o["session_handle_token"].GetString()}"; results = new Dictionary<string, VariantValue> { ["session_handle"] = session }; break;
                case "BindShortcuts":
                    if (r.ReadObjectPathAsString() != session) { c.ReplyError("org.freedesktop.portal.Error.InvalidArgument", "another session"); return default; }
                    var all = r.ReadArrayStart(DBusType.Struct); while (r.HasNext(all)) { r.AlignStruct(); if (r.ReadString() == "overlay") Trigger = r.ReadDictionaryOfStringToVariantValue()["preferred_trigger"].GetString(); }
                    r.ReadString(); token = r.ReadDictionaryOfStringToVariantValue()["handle_token"].GetString();
                    results = new Dictionary<string, VariantValue> { ["shortcuts"] = new Array<Struct<string, Dict<string, VariantValue>>> { Struct.Create("overlay", new Dict<string, VariantValue> { ["description"] = "x", ["trigger_description"] = "Press " + Trigger }) }.AsVariantValue() }; break;
                default: c.ReplyUnknownMethodError(); return default;
            }
            var request = $"{Path}/request/{who}/{token}";
            // (the answer first, then the call's return: the harder order of the two that the portal allows)
            using (var m = bus.GetMessageWriter()) { m.WriteSignalHeader(c.Request.SenderAsString, request, "org.freedesktop.portal.Request", "Response", "ua{sv}"); bool no = refuse && c.Request.MemberAsString == "BindShortcuts"; m.WriteUInt32(no ? 1u : 0u); m.WriteDictionary(no ? new Dictionary<string, VariantValue>() : results); bus.TrySendMessage(m.CreateMessage()); }
            using (var m = c.CreateReplyWriter("o")) { m.WriteObjectPath(request); c.Reply(m.CreateMessage()); }
            return default;
        }
        static void Empty(MethodContext c) { using var m = c.CreateReplyWriter(null); c.Reply(m.CreateMessage()); }
        // The person presses the key (or one of another program's).
        public void Press(string id = "overlay") { using var m = bus.GetMessageWriter(); m.WriteSignalHeader(null, Path, "org.freedesktop.portal.GlobalShortcuts", "Activated", "osta{sv}"); m.WriteObjectPath(session); m.WriteString(id); m.WriteUInt64(1); m.WriteDictionary(new Dictionary<string, VariantValue>()); bus.TrySendMessage(m.CreateMessage()); }
        public void Dispose() { bus.Dispose(); try { daemon.Kill(); daemon.WaitForExit(2000); } catch { } daemon.Dispose(); System.IO.File.Delete(rules); }

        public static void Check()
        {
            if (PortalShortcut.Trigger(2 | 4, "F8") != "CTRL+SHIFT+F8" || PortalShortcut.Trigger(8, "grave") != "LOGO+grave") throw new Exception("keys written wrong: " + PortalShortcut.Trigger(2 | 4, "F8"));
            if (Sys.Program("dbus-daemon") == null) return;   // (nothing to run the stand-in on)
            foreach (var refused in new[] { false, true })
                using (var desk = new PortalStandIn(refused))
                {
                    if (!PortalShortcut.Here(desk.Address)) throw new Exception("the service was not found");
                    int presses = 0; string why = null, keys = null; using var answered = new ManualResetEventSlim();
                    var key = PortalShortcut.Ask(0, 0xC0, () => Interlocked.Increment(ref presses), (w, k) => { why = w; keys = k; answered.Set(); }, desk.Address);
                    if (!answered.Wait(5000)) throw new Exception("no answer in 5 s");
                    if (refused) { if (why == null || !why.Contains("turned down")) throw new Exception("a no was not understood: " + why); key.Dispose(); continue; }
                    if (why != null || desk.Trigger != "grave" || keys != "Press grave" || desk.Named != PortalShortcut.AppId) throw new Exception($"asked for {desk.Trigger} as {desk.Named}, told {keys}; {why}");
                    desk.Press(); desk.Press("another"); desk.Press(); for (int i = 0; i < 100 && Volatile.Read(ref presses) < 2; i++) Thread.Sleep(10); Thread.Sleep(50);
                    if (presses != 2) throw new Exception($"{presses} presses heard of 2");
                    key.Dispose(); for (int i = 0; i < 100 && !desk.Closed; i++) Thread.Sleep(10); if (!desk.Closed) throw new Exception("the key was not given back");
                }
        }
    }
}
