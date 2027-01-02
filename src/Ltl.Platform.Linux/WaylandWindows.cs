// Windows on a Wayland desktop. Wayland shows a program nobody's windows but its own; the desktop itself lets programs ask
// for a list of windows, a picture of one, bringing one forward and pressing keys, each by a protocol of its own:
//   ext_foreign_toplevel_list, zcosmic_toplevel_info      the windows: name, program, size, which is in front
//   zcosmic_toplevel_manager                              bring one to the front
//   ext_image_capture_source, ext_image_copy_capture      a picture of one window, also while others cover it
//   zwp_virtual_keyboard                                  keys, which go to the window in front (Wayland has no other way)
//   ext_idle_notifier                                     when a person last used the keyboard or mouse
//   zwp_linux_dmabuf                                      which graphics card draws the desktop
// COSMIC has them all. What a desktop lacks is said in plain words when it is needed (Missing).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using SkiaSharp;

namespace Ltl
{
    sealed class WaylandWindows
    {
        public sealed class Window
        {
            public uint Listed, Cosmic; public string Title = "", Program = "", Id = ""; public bool InFront, Minimized, Fullscreen, Closed; public int X, Y, Width, Height; public DateTime Seen; internal uint Screen;   // (its place on that screen)
            public IntPtr Handle;   // (the Lab's own number for it)
        }
        [DllImport("libc", SetLastError = true)] static extern int memfd_create(string name, uint flags);

        readonly WaylandWire w; readonly Dictionary<string, (uint name, uint version)> offered = new Dictionary<string, (uint, uint)>(); readonly Dictionary<string, uint> bound = new Dictionary<string, uint>();
        readonly Dictionary<uint, Window> windows = new Dictionary<uint, Window>(); readonly uint registry; static long handles = 0x7A0000000000; uint keyboard;   // (never used again, also when the desktop is asked anew: a key meant for one window must not reach another)
         readonly object keys = new object(); long idleSince = -1, quietSince = -1;
        readonly DateTime since = DateTime.Now;

        // The desktop, asked again when it was started anew; null: this is no Wayland desktop.
        static readonly object one = new object(); static WaylandWindows now;
        public static WaylandWindows Desktop()
        {
            lock (one)
            {
                if (now != null && now.w.Broken == null) return now; var file = WaylandWire.SocketFile(); if (file == null) return null;
                now?.w.Dispose(); now = null; var wire = new WaylandWire(file); try { return now = new WaylandWindows(wire); } catch { wire.Dispose(); throw; }
            }
        }
        internal WaylandWindows(WaylandWire wire)
        {
            w = wire; registry = w.New((op, r) =>
            {
                uint name = r.U(); if (op == 1) { foreach (var s in screens.Where(s => s.Value.Offer == name).ToList()) screens.Remove(s.Key); screensOffered.RemoveAll(o => o.name == name); return; }   // (a screen unplugged)
                if (op != 0) return; var what = r.S(); offered[what] = (name, r.U()); if (what != "wl_output") return; if (screensAsked) AddScreen(offered[what]); else screensOffered.Add(offered[what]);   // (one plugged in later, or turned off and on)
            }); w.Send(1, 1, registry); w.Sync();
            AddScreens();
            if (Bind("zcosmic_toplevel_info_v1", 3, null) != 0 && Has("ext_foreign_toplevel_list_v1")) { Bind("ext_foreign_toplevel_list_v1", 1, NewWindow); w.Sync(); w.Sync(); }   // (twice: their names, then what COSMIC adds)
            if (Has("ext_idle_notifier_v1") && Bind("wl_seat", 5, null) != 0)
            {
                // (a notice after a quarter of a second without input, and one when it begins again)
                bool all = VersionOf("ext_idle_notifier_v1") >= 2; uint notifier = Bind("ext_idle_notifier_v1", 2, null), idle; lock (w.Lock) { idle = w.New((op, r) => idleSince = op == 0 ? Environment.TickCount64 - 250 : -1); w.Send(notifier, all ? 2 : 1, idle, 250u, bound["wl_seat"]); }
                // (the other kind of notice, which a program that keeps the screen on holds back: idle by one and not by the other means that there is one)
                if (all) lock (w.Lock) { idle = w.New((op, r) => quietSince = op == 0 ? Environment.TickCount64 - 250 : -1); w.Send(notifier, 1, idle, 250u, bound["wl_seat"]); }
            }
        }
        // The desktop's screens: a window's place is told on one of them.
        public sealed class Screen { public string Name; public int Width, Height; public bool On = true; internal uint Switch, Offer; }   // (in the desktop's points)
        readonly Dictionary<uint, Screen> screens = new Dictionary<uint, Screen>(); readonly List<(uint name, uint version)> screensOffered = new List<(uint, uint)>(); bool screensAsked;
        void AddScreens() { lock (w.Lock) { screensAsked = true; foreach (var o in screensOffered.ToList()) AddScreen(o); } }
        void AddScreen((uint name, uint version) o)
        {
            uint sizes = Bind("zxdg_output_manager_v1", 3, null), power = Bind("zwlr_output_power_manager_v1", 1, null);
            if (o.version >= 4)
            {
                var s = new Screen { Offer = o.name };
                lock (w.Lock)
                {
                    var id = w.New((op, r) => { if (op == 4) s.Name = r.S(); }); w.Send(registry, 0, o.name, "wl_output", 4u, id); screens[id] = s;
                    if (sizes != 0) { var of = w.New((op, r) => { if (op == 1) { s.Width = r.I(); s.Height = r.I(); } }); w.Send(sizes, 1, of, id); }
                    if (power != 0) { var of = w.New((op, r) => { if (op != 0) return; bool on = r.U() == 1; if (on != s.On && NoteScreens) { var line = $"screen {s.Name}: the desktop turned it {(on ? "on" : "off")}"; ThreadPool.QueueUserWorkItem(_ => { try { Runner.Event(line); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }); } s.On = on; }); w.Send(power, 0, of, id); s.Switch = of; }
                }
            }
        }
        public static volatile bool NoteScreens;   // (while a game is open: a picture that stands still can be explained afterwards)
        public List<Screen> Screens() { w.Sync(); lock (w.Lock) return screens.Values.ToList(); }
        public void Power(Screen s, bool on) { if (s.Switch != 0) w.Send(s.Switch, 0, on ? 1u : 0u); }
        public Screen ScreenOf(Window x) { lock (w.Lock) return screens.GetValueOrDefault(x.Screen); }
        bool Has(string what) => VersionOf(what) > 0;
        uint VersionOf(string what) { lock (w.Lock) return offered.TryGetValue(what, out var o) ? o.version : 0; }
        // An offered thing, taken in the newest version both know; 0: this desktop does not have it.
        uint Bind(string what, uint newest, Action<int, WireReader> events)
        {
            lock (w.Lock)
            {
                if (bound.TryGetValue(what, out var id)) return id; if (!offered.TryGetValue(what, out var o)) return 0;
                id = w.New(events); w.Send(registry, 0, o.name, what, Math.Min(newest, o.version), id); return bound[what] = id;
            }
        }
        // What the Lab needs and this desktop does not offer; empty on COSMIC.
        public List<string> Missing() => new[] { ("ext_foreign_toplevel_list_v1", "a list of windows"), ("zcosmic_toplevel_info_v1", "which window is in front"), ("zcosmic_toplevel_manager_v1", "bringing a window forward"), ("ext_foreign_toplevel_image_capture_source_manager_v1", "a picture of one window"), ("zwp_virtual_keyboard_manager_v1", "pressing keys") }.Where(x => !Has(x.Item1)).Select(x => x.Item2).ToList();

        void NewWindow(int op, WireReader r)
        {
            if (op != 0) return; var x = new Window { Listed = r.U(), Seen = DateTime.Now, Handle = new IntPtr(Interlocked.Increment(ref handles)) }; windows[x.Listed] = x;
            w.Listen(x.Listed, (o, e) => { if (o == 0) Gone(x); else if (o == 2) x.Title = e.S(); else if (o == 3) x.Program = e.S(); else if (o == 4) x.Id = e.S(); });
            x.Cosmic = w.New((o, e) =>
            {
                if (o == 8) { var s = e.Numbers(); x.Minimized = s.Contains(1u); x.InFront = s.Contains(2u); x.Fullscreen = s.Contains(3u); }
                else if (o == 9) { x.Screen = e.U(); x.X = e.I(); x.Y = e.I(); x.Width = e.I(); x.Height = e.I(); }
            });
            w.Send(bound["zcosmic_toplevel_info_v1"], 1, x.Cosmic, x.Listed);
        }
        void Gone(Window x) { if (x.Closed) return; x.Closed = true; windows.Remove(x.Listed); w.Send(x.Cosmic, 0); w.Send(x.Listed, 0); w.Forget(x.Listed); w.Forget(x.Cosmic); }

        public List<Window> All() { w.Sync(); lock (w.Lock) return windows.Values.ToList(); }
        public Window Of(IntPtr handle) { lock (w.Lock) return windows.Values.FirstOrDefault(x => x.Handle == handle); }
        public Window Front() => All().FirstOrDefault(x => x.InFront);

        // The game's window. Wayland does not tell which program a window belongs to, so it must have come after the game was
        // started, and either carry the game's name or show a picture of just the size the game draws (the frame timer in the
        // game knows it). A window with neither is never taken: a key meant for the game must not reach another program.
        public Window OfGame(string program, DateTime started, int width, int height) => Pick(All(), program, started <= since ? DateTime.MinValue : started, width, height);
        internal static Window Pick(List<Window> all, string program, DateTime started, int width, int height)
        {
            var fresh = all.Where(x => x.Seen >= started).ToList(); string Plain(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant(); var name = Plain(Path.GetFileNameWithoutExtension(program ?? ""));
            var named = fresh.Where(x => name.Length > 2 && (Plain(x.Program) == name || Plain(x.Program).EndsWith(name))).ToList(); var sized = fresh.Where(x => SameShape(x, width, height)).ToList();
            var both = named.Intersect(sized).ToList(); foreach (var l in new[] { both, named, sized }) if (l.Count > 0) return l.Count == 1 || l != sized ? l.OrderByDescending(x => (long)x.Width * x.Height).First() : null;
            return null;
        }
        // (the desktop counts in its own points, which a scale of up to 3 makes into the picture's)
        static bool SameShape(Window x, int width, int height)
        {
            if (width <= 0 || height <= 0 || x.Width <= 0 || x.Height <= 0) return false; double a = (double)width / x.Width, b = (double)height / x.Height; return a > 0.99 && a < 3.01 && Math.Abs(width - x.Width * b) <= 3 * b;
        }

        uint Need(string what, uint newest, string job) { var id = Bind(what, newest, null); return id != 0 ? id : throw LinuxPlatform.Not(job + " (this desktop does not let programs do it: " + what + ")"); }
        public void BringForward(Window x)
        {
            var manager = Need("zcosmic_toplevel_manager_v1", 4, "bringing a window forward"); lock (w.Lock) { if (x.Closed) return; w.Send(manager, 2, x.Cosmic, Need("wl_seat", 5, "bringing a window forward")); } w.Sync();
        }

        // A window goes to another screen, into the workspace shown there (as COSMIC's own shortcut does). The workspaces are asked for only here.
        // (the desktop tells its workspaces once, and then what changes: kept as long as the connection)
        readonly List<(HashSet<uint> on, HashSet<uint> spaces)> groups = new(); readonly HashSet<uint> shown = new();
        public bool MoveTo(Window x, string screen)
        {
            if (VersionOf("zcosmic_toplevel_manager_v1") < 4) return false; var manager = Bind("zcosmic_toplevel_manager_v1", 4, null); if (manager == 0) return false;
            var list = Bind("ext_workspace_manager_v1", 1, (op, r) =>
            {
                if (op == 0) { var g = (on: new HashSet<uint>(), spaces: new HashSet<uint>()); groups.Add(g); w.Listen(r.U(), (o, e) => { if (o == 1) g.on.Add(e.U()); else if (o == 2) g.on.Remove(e.U()); else if (o == 3) g.spaces.Add(e.U()); else if (o == 4) g.spaces.Remove(e.U()); }); }
                else if (op == 1) { var id = r.U(); w.Listen(id, (o, e) => { if (o != 3) return; if ((e.U() & 1) != 0) shown.Add(id); else shown.Remove(id); }); }
            });
            if (list == 0) return false; w.Sync(); w.Sync();
            lock (w.Lock)
            {
                var s = screens.FirstOrDefault(y => y.Value.Name == screen).Key; var space = groups.Where(g => g.on.Contains(s)).SelectMany(g => g.spaces).FirstOrDefault(shown.Contains); if (x.Closed || s == 0 || space == 0) return false;
                w.Send(manager, 13, x.Cosmic, space, s);
            }
            w.Sync(); return true;
        }

        // A full-screen window fills another screen. It must leave full screen first: COSMIC leaves one where it is otherwise.
        public bool FillScreen(Window x, string screen)
        {
            var manager = Bind("zcosmic_toplevel_manager_v1", 4, null); if (manager == 0) return false;
            lock (w.Lock)
            {
                var s = screens.FirstOrDefault(y => y.Value.Name == screen); if (x.Closed || s.Key == 0) return false;
                w.Send(manager, 8, x.Cosmic);
            }
            w.Sync(); Thread.Sleep(300);
            lock (w.Lock) { var s = screens.FirstOrDefault(y => y.Value.Name == screen); if (x.Closed || s.Key == 0) return false; w.Send(manager, 7, x.Cosmic, s.Key); }
            w.Sync(); return true;
        }

        // ---- keys ----
        // Keys by their numbers in Linux; the desktop is told once what each one means.
        static readonly Dictionary<int, (int code, string sym)> KeyOf = MakeKeys();
        static Dictionary<int, (int, string)> MakeKeys()
        {
            var k = new Dictionary<int, (int, string)> { { 0x0D, (28, "Return") }, { 0x1B, (1, "Escape") }, { 0x09, (15, "Tab") }, { 0x20, (57, "space") }, { 0x08, (14, "BackSpace") }, { 0x25, (105, "Left") }, { 0x26, (103, "Up") }, { 0x27, (106, "Right") }, { 0x28, (108, "Down") } };
            for (int i = 0; i < 10; i++) { k[0x70 + i] = (59 + i, "F" + (i + 1)); k[0x30 + (i + 1) % 10] = (2 + i, ((i + 1) % 10).ToString()); } k[0x7A] = (87, "F11"); k[0x7B] = (88, "F12");
            var rows = new[] { ("qwertyuiop", 16), ("asdfghjkl", 30), ("zxcvbnm", 44) }; foreach (var (row, from) in rows) for (int i = 0; i < row.Length; i++) k[char.ToUpper(row[i])] = (from + i, row[i].ToString()); return k;
        }
        internal static string Keymap()
        {
            var s = new StringBuilder("xkb_keymap {\nxkb_keycodes \"ltl\" { minimum = 8; maximum = 255;\n"); foreach (var k in KeyOf.Values) s.Append($"<K{k.code}> = {k.code + 8};\n");
            s.Append("};\nxkb_types \"ltl\" { include \"complete\" };\nxkb_compatibility \"ltl\" { include \"complete\" };\nxkb_symbols \"ltl\" {\n"); foreach (var k in KeyOf.Values) s.Append($"key <K{k.code}> {{ [ {k.sym} ] }};\n"); return s.Append("};\n};\n").ToString();
        }
        uint Keyboard()
        {
            if (keyboard != 0) return keyboard; uint manager = Need("zwp_virtual_keyboard_manager_v1", 1, "pressing keys in the game's window"), seat = Need("wl_seat", 5, "pressing keys"), id; lock (w.Lock) { id = w.New(); w.Send(manager, 0, seat, id); }
            var map = Encoding.UTF8.GetBytes(Keymap() + "\0"); using (var f = Memory(map.Length)) { RandomAccess.Write(f, map, 0); w.Send((int)f.DangerousGetHandle(), id, 0, 1u, (uint)map.Length); } w.Sync(); return keyboard = id;
        }
        static SafeFileHandle Memory(long size) { int fd = memfd_create("ltl", 1); if (fd < 0) throw new IOException("no memory to share with the desktop"); var h = new SafeFileHandle(new IntPtr(fd), true); RandomAccess.SetLength(h, size); return h; }
        // A key to a window. It is brought forward for it when it is not in front, and the window that was there comes back
        // afterwards. Nothing is pressed unless the desktop says that the game's window is the one in front.
        public void Press(Window x, int key)
        {
            if (!KeyOf.TryGetValue(key, out var k)) throw new ArgumentException($"key {key} is not known here");
            lock (keys)
            {
                var before = Front(); bool moved = before != x;
                if (moved) { BringForward(x); for (int i = 0; i < 20 && Front() != x; i++) Thread.Sleep(25); if (Front() != x) return; }
                Hit(k.code); if (moved && before != null) BringForward(before);
            }
        }
        void Hit(int code)
        {
            var id = Keyboard(); foreach (var down in new[] { 1u, 0u }) { w.Send(id, 1, unchecked((uint)Environment.TickCount64), (uint)code, down); w.Sync(); if (down == 1) Thread.Sleep(60); }
            LabInput = unchecked((uint)Environment.TickCount64);
        }
        // A desktop nobody has used for a while turns its screens off. A key no program knows (F24) counts as use: it wakes them
        // and keeps them on. (An X11 game was not slowed by screens that are off, 21 Dec 2026; one on Wayland was not measured.)
        public bool WakeAfter(int idleMs)
        {
            if (!Has("zwp_virtual_keyboard_manager_v1") || LastInput() is not uint t || unchecked((uint)Environment.TickCount64 - t) < idleMs) return false; lock (keys) Hit(194); return true;
        }
        internal static uint LabInput;   // when the Lab itself last pressed a key

        // When a person last used the keyboard or mouse (to a quarter of a second), in the clock of Environment.TickCount; null: not known.
        public uint? LastInput() { if (!Has("ext_idle_notifier_v1")) return null; lock (w.Lock) return unchecked((uint)(idleSince < 0 ? Environment.TickCount64 : idleSince)); }

        // Whether LastInput goes by input alone, also while a program keeps the screen on.
        public bool TellsTouch => VersionOf("ext_idle_notifier_v1") >= 2 && Has("wl_seat");
        // Nobody uses the PC, but a program keeps the screen on.
        public bool KeptOn() { w.Sync(); lock (w.Lock) return TellsTouch && idleSince >= 0 && Environment.TickCount64 - idleSince > KeptAfterMs && quietSince < 0; }
        internal int KeptAfterMs = 2000;   // (a check does not wait so long)

        // ---- pictures ----
        // The window's own content as a picture; null with the reason when there is none.
        public SKBitmap Picture(Window x, out string why)
        {
            why = null; uint sources = Need("ext_foreign_toplevel_image_capture_source_manager_v1", 1, "a picture of the game's window"), copies = Need("ext_image_copy_capture_manager_v1", 1, "a picture of the game's window"), shm = Need("wl_shm", 1, "a picture of the game's window");
            int width = 0, height = 0; var formats = new List<uint>(); bool told = false, ready = false; string failed = null; uint source, session, pool, buffer, frame;
            Action<int, WireReader> about = (op, r) => { if (op == 0) { width = r.I(); height = r.I(); } else if (op == 1) formats.Add(r.U()); else if (op == 4) told = true; else if (op == 5) failed = "its window closed"; };
            lock (w.Lock) { if (x.Closed) { why = "its window closed"; return null; } source = w.New(); w.Send(sources, 0, source, x.Listed); session = w.New(about); w.Send(copies, 0, session, source, 0u); }
            void Done() { w.Send(session, 1); w.Send(source, 0); w.Forget(source); w.Forget(session); }
            try { w.Wait(() => told || failed != null, 3000, "the desktop gave no picture of the game's window"); } catch (TimeoutException) { Done(); throw; }
            // (as they lie in memory: blue first for the numbers 0 and 1, red first for AB24 and XB24)
            uint format = formats.Where(f => f <= 1 || f == 0x34324241 || f == 0x34324258).DefaultIfEmpty(uint.MaxValue).First();
            if (failed == null && (width <= 0 || height <= 0 || format == uint.MaxValue)) failed = $"its picture has a form not known here ({width}x{height}, {string.Join(" ", formats.Select(f => f.ToString("x")))})";
            SKBitmap picture = null;
            if (failed == null)
                using (var memory = Memory((long)width * height * 4))
                {
                    lock (w.Lock)
                    {
                    pool = w.New(); w.Send((int)memory.DangerousGetHandle(), shm, 0, pool, width * height * 4); buffer = w.New(); w.Send(pool, 0, buffer, 0, width, height, width * 4, format); frame = w.New((op, r) => { if (op == 3) ready = true; else if (op == 4) failed = "the desktop could not copy its picture (reason " + r.U() + ")"; });
                    w.Send(session, 0, frame); w.Send(frame, 1, buffer); w.Send(frame, 2, 0, 0, width, height); w.Send(frame, 3);
                    }
                    // (a window that shows nothing new gives its last picture at once; one that is minimised may give none)
                    try { w.Wait(() => ready || failed != null, 3000, "the desktop gave no picture of the game's window"); } catch (TimeoutException e) { failed = e.Message; }
                    if (failed == null) { var bytes = new byte[width * height * 4]; RandomAccess.Read(memory, bytes, 0); picture = new SKBitmap(new SKImageInfo(width, height, format <= 1 ? SKColorType.Bgra8888 : SKColorType.Rgba8888, SKAlphaType.Opaque)); Marshal.Copy(bytes, 0, picture.GetPixels(), bytes.Length); }
                    w.Send(frame, 0); w.Forget(frame); w.Send(buffer, 0); w.Send(pool, 1); w.Forget(buffer); w.Forget(pool);
                }
            Done(); why = failed; return picture;
        }

        // The graphics card that draws the desktop, as the device number of its /dev/dri file; 0: not told.
        public ulong Card()
        {
            var dmabuf = VersionOf("zwp_linux_dmabuf_v1") >= 4 ? Bind("zwp_linux_dmabuf_v1", 4, null) : 0; if (dmabuf == 0) return 0;
            ulong card = 0; bool done = false; uint id; lock (w.Lock) { id = w.New((op, r) => { if (op == 0) done = true; else if (op == 2) card = BitConverter.ToUInt64(r.Bytes()); }); w.Send(dmabuf, 2, id); }
            try { w.Wait(() => done, 3000, "the desktop did not name its graphics card"); return card; } finally { if (w.Broken == null) w.Send(id, 0); w.Forget(id); }
        }
    }
}
