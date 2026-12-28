// The overlay's key in a game that draws with Wayland, on desktops with the standard service for shortcuts (the
// GlobalShortcuts portal of freedesktop.org: KDE Plasma, GNOME 48 and later, Hyprland). COSMIC has none yet: CosmicShortcut.cs.
// The desktop asks the person once whether the Test Lab may have the key, or lets them choose another; it remembers that by
// the Test Lab's name. The key is the Lab's from the first time the game has the keyboard until the overlay closes, and is
// heeded only while the game has the keyboard.
// Checked against a stand-in for that service (LinuxChecks), not on those desktops themselves.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Tmds.DBus.Protocol;

namespace Ltl
{
    sealed class PortalShortcut : IDisposable
    {
        const string Service = "org.freedesktop.portal.Desktop", At = "/org/freedesktop/portal/desktop", Name = "org.freedesktop.portal.GlobalShortcuts", Id = "overlay";
        // A program's name to the portals must have a dot in it (xdp_is_valid_app_id) and an entry among the person's programs.
        internal const string AppId = "io.github.superplasmapanda.leonida_test_lab";
        readonly DBusConnection bus; string session; volatile bool closed;
        PortalShortcut(DBusConnection bus) { this.bus = bus; }

        // The keys as the shortcuts specification writes them: CTRL, ALT, SHIFT, LOGO, then the key by its xkb name.
        // mods, vk: Windows' numbers for them (OverlayKey): 1 Alt, 2 Ctrl, 4 Shift, 8 the Windows key.
        internal static string Trigger(uint mods, string key) => string.Join("+", new[] { (8u, "LOGO"), (2u, "CTRL"), (1u, "ALT"), (4u, "SHIFT") }.Where(m => (mods & m.Item1) != 0).Select(m => m.Item2).Append(key));

        // Is the service here? (a property every version of it has)
        public static bool Here(string address = null)
        {
            try
            {
                address ??= DBusAddress.Session; if (string.IsNullOrEmpty(address)) return false; using var c = new DBusConnection(address);
                return Task.Run(async () => { await c.ConnectAsync(); return await c.CallMethodAsync(Call(c, "org.freedesktop.DBus.Properties", "Get", "ss", (ref MessageWriter w) => { w.WriteString(Name); w.WriteString("version"); }), (m, _) => m.GetBodyReader().ReadVariantValue().GetUInt32() > 0, null); }).WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            }
            catch { return false; }
        }
        // The key asked for. pressed: on a thread of its own. said: what became of it (null: the key is the Lab's; the keys as the desktop names them).
        public static PortalShortcut Ask(uint mods, uint vk, Action pressed, Action<string, string> said, string address = null)
        {
            var c = new DBusConnection(address ?? DBusAddress.Session); var p = new PortalShortcut(c);
            _ = Task.Run(async () =>
            {
                try { said(null, await p.Bind(Trigger(mods, CosmicShortcut.KeyName(vk)), pressed)); }
                catch (Exception ex) { if (!p.closed) said(ex.Message, null); p.Dispose(); }
            });
            return p;
        }

        static MessageBuffer Call(DBusConnection c, string face, string member, string signature, Writing body, string path = At)
        { var w = c.GetMessageWriter(); try { w.WriteMethodCallHeader(Service, path, face, member, signature); body?.Invoke(ref w); return w.CreateMessage(); } finally { w.Dispose(); } }
        delegate void Writing(ref MessageWriter w);

        async Task<string> Bind(string trigger, Action pressed)
        {
            await bus.ConnectAsync();
            // (a desktop without this step tells the program by how it was started)
            try { await bus.CallMethodAsync(Call(bus, "org.freedesktop.host.portal.Registry", "Register", "sa{sv}", (ref MessageWriter w) => { w.WriteString(AppId); w.WriteDictionary(new Dictionary<string, VariantValue>()); })); } catch (DBusErrorReplyException) { }
            var made = await Asked("CreateSession", "a{sv}", (ref MessageWriter w, string token) => w.WriteDictionary(new Dictionary<string, VariantValue> { ["handle_token"] = token, ["session_handle_token"] = "ltl_overlay" }));
            var handle = made.TryGetValue("session_handle", out var h) ? h.Type == VariantValueType.ObjectPath ? h.GetObjectPathAsString() : h.GetString() : throw new Exception("the desktop's service for shortcuts gave no session"); session = handle;
            await bus.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Sender = Service, Path = At, Interface = Name, Member = "Activated" },
                (Message m, object _) => { var r = m.GetBodyReader(); return (Session: r.ReadObjectPathAsString(), Id: r.ReadString()); },
                (Notification<(string Session, string Id)> n) => { if (n.HasValue && !closed && n.Value.Session == handle && n.Value.Id == Id) pressed(); }, false);
            var bound = await Asked("BindShortcuts", "oa(sa{sv})sa{sv}", (ref MessageWriter w, string token) =>
            {
                w.WriteObjectPath(handle); var all = w.WriteArrayStart(DBusType.Struct); w.WriteStructureStart(); w.WriteString(Id);
                w.WriteDictionary(new Dictionary<string, VariantValue> { ["description"] = "Leonida Test Lab: change the overlay over the game", ["preferred_trigger"] = trigger }); w.WriteArrayEnd(all);
                w.WriteString(""); w.WriteDictionary(new Dictionary<string, VariantValue> { ["handle_token"] = token });
            });
            // (the answer names the shortcuts given: none, when the person said no to it)
            if (!bound.TryGetValue("shortcuts", out var given) || given.Count == 0) throw new Exception("the desktop gave the Test Lab no key for it");
            var about = given.GetItem(0).GetItem(1).GetDictionary<string, VariantValue>(); return about.TryGetValue("trigger_description", out var t) ? t.GetString() : trigger;
        }
        // One question to the portal: the call names the request, whose Response signal carries the answer (0: done).
        delegate void Asking(ref MessageWriter w, string token);
        int asked;
        async Task<Dictionary<string, VariantValue>> Asked(string member, string signature, Asking body)
        {
            var token = "ltl" + Environment.ProcessId + "_" + ++asked; var path = "/org/freedesktop/portal/desktop/request/" + bus.UniqueName.TrimStart(':').Replace('.', '_') + "/" + token;
            var answer = new TaskCompletionSource<(uint Code, Dictionary<string, VariantValue> Results)>(TaskCreationOptions.RunContinuationsAsynchronously);
            // (listened for before it is asked: the answer may come before the call returns)
            using var listening = await bus.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Sender = Service, Path = path, Interface = "org.freedesktop.portal.Request", Member = "Response" },
                (Message m, object _) => { var r = m.GetBodyReader(); return (Code: r.ReadUInt32(), Results: r.ReadDictionaryOfStringToVariantValue()); },
                (Notification<(uint Code, Dictionary<string, VariantValue> Results)> n) => { if (n.HasValue) answer.TrySetResult(n.Value); else answer.TrySetException(n.Exception ?? new Exception("the desktop's service for shortcuts is gone")); }, false);
            await bus.CallMethodAsync(Call(bus, Name, member, signature, (ref MessageWriter w) => body(ref w, token)));
            var (code, results) = await answer.Task;   // (as long as the person looks at the desktop's question)
            return code == 0 ? results : throw new Exception(code == 1 ? "the key was turned down in the desktop's question" : "the desktop's service for shortcuts could not give it");
        }
        public void Dispose()
        {
            if (closed) return; closed = true;
            try { if (session != null) bus.CallMethodAsync(Call(bus, "org.freedesktop.portal.Session", "Close", null, null, session)).Wait(1000); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            bus.Dispose();   // (the desktop takes the key back when the one who asked is gone)
        }
    }
}
