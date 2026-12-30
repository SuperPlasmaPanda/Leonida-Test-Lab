// A game's window through X11 (LinuxWindows.cs chooses): on a Wayland desktop such games run in Xwayland, where
// X11 programs see each other's windows but none of the desktop's own. So the Lab can find, read, photograph and send keys
// to the game's window, and cannot reach any other program's by mistake.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace Ltl
{
    sealed class X11Windows
    {
        const string X = "libX11.so.6";
        [StructLayout(LayoutKind.Sequential)] struct Attr { public int x, y, width, height, border, depth; public IntPtr visual, root; public int cls, bitGravity, winGravity, backing; public UIntPtr planes, pixel; public int saveUnder; public IntPtr colormap; public int mapInstalled, mapState; public IntPtr allMask, yourMask, noProp; public int overrideRedirect; public IntPtr screen; }
        [StructLayout(LayoutKind.Sequential)] struct Key { public int type; public UIntPtr serial; public int sendEvent; public IntPtr display, window, root, subwindow; public UIntPtr time; public int x, y, xRoot, yRoot; public uint state, keycode; public int sameScreen; public long p0, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12; }
        [StructLayout(LayoutKind.Sequential)] struct Message { public int type; public UIntPtr serial; public int sendEvent; public IntPtr display, window, messageType; public int format; public IntPtr l0, l1, l2, l3, l4; public long p0, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12; }
        [StructLayout(LayoutKind.Sequential)] struct Image { public int width, height, xoffset, format; public IntPtr data; public int byteOrder, unit, bitOrder, pad, depth, bytesPerLine, bitsPerPixel; }
        [StructLayout(LayoutKind.Sequential)] struct ClientSpec { public IntPtr client; public uint mask; }
        [DllImport("libXRes.so.1")] static extern int XResQueryClientIds(IntPtr d, IntPtr specs, ref ClientSpec spec, out IntPtr n, out IntPtr ids); [DllImport("libXRes.so.1")] static extern int XResGetClientPid(IntPtr id); [DllImport("libXRes.so.1")] static extern void XResClientIdsDestroy(IntPtr n, IntPtr ids);
        delegate int OnError(IntPtr display, IntPtr error);
        [DllImport(X)] static extern int XInitThreads(); [DllImport(X)] static extern IntPtr XOpenDisplay(string name); [DllImport(X)] static extern IntPtr XDefaultRootWindow(IntPtr d);
        [DllImport(X)] static extern OnError XSetErrorHandler(OnError h); [DllImport(X)] static extern int XFree(IntPtr p); [DllImport(X)] static extern int XSync(IntPtr d, bool discard);
        [DllImport(X)] static extern int XQueryTree(IntPtr d, IntPtr w, out IntPtr root, out IntPtr parent, out IntPtr children, out uint n);
        [DllImport(X)] static extern int XGetWindowAttributes(IntPtr d, IntPtr w, out Attr a); [DllImport(X)] static extern IntPtr XInternAtom(IntPtr d, string name, bool onlyIfThere);
        [DllImport(X)] static extern int XGetWindowProperty(IntPtr d, IntPtr w, IntPtr prop, IntPtr offset, IntPtr length, bool delete, IntPtr type, out IntPtr actual, out int format, out UIntPtr items, out UIntPtr after, out IntPtr data);
        [DllImport(X)] static extern int XFetchName(IntPtr d, IntPtr w, out IntPtr name); [DllImport(X)] static extern byte XKeysymToKeycode(IntPtr d, UIntPtr sym);
        [DllImport(X)] static extern int XSendEvent(IntPtr d, IntPtr w, bool propagate, IntPtr mask, ref Key e); [DllImport(X)] static extern int XSendEvent(IntPtr d, IntPtr w, bool propagate, IntPtr mask, ref Message e);
        [DllImport(X)] static extern bool XTranslateCoordinates(IntPtr d, IntPtr from, IntPtr to, int x, int y, out int toX, out int toY, out IntPtr child);
        [DllImport(X)] static extern IntPtr XGetImage(IntPtr d, IntPtr drawable, int x, int y, uint w, uint h, UIntPtr planes, int format); [DllImport(X)] static extern int XDestroyImage(IntPtr image);
        [DllImport(X)] static extern int XQueryPointer(IntPtr d, IntPtr w, out IntPtr root, out IntPtr child, out int rootX, out int rootY, out int x, out int y, out uint buttons); [DllImport(X)] static extern int XQueryKeymap(IntPtr d, byte[] keys);
        [DllImport(X)] static extern int XSelectInput(IntPtr d, IntPtr w, IntPtr mask); [DllImport(X)] static extern int XPending(IntPtr d); [DllImport(X)] static extern int XNextEvent(IntPtr d, out Message e);

        [StructLayout(LayoutKind.Sequential)] struct Saver { public IntPtr window; public int state, kind; public UIntPtr since, idle, mask; }
        [DllImport("libXss.so.1")] static extern int XScreenSaverQueryInfo(IntPtr d, IntPtr w, ref Saver s); [DllImport("libXss.so.1")] static extern bool XScreenSaverQueryExtension(IntPtr d, out int events, out int errors);
        const string R = "libXrandr.so.2";
        [StructLayout(LayoutKind.Sequential)] struct Resources { public UIntPtr time, configTime; public int nCrtc; public IntPtr crtcs; public int nOutput; public IntPtr outputs; public int nMode; public IntPtr modes; }
        [StructLayout(LayoutKind.Sequential)] struct Mode { public UIntPtr id; public uint width, height; public UIntPtr clock; public uint hStart, hEnd, hTotal, hSkew, vStart, vEnd, vTotal; public IntPtr name; public uint nameLength; public UIntPtr flags; }
        [StructLayout(LayoutKind.Sequential)] struct Output { public UIntPtr time, crtc; public IntPtr name; public int nameLength; public UIntPtr mmWidth, mmHeight; public ushort connection, subpixel; public int nCrtc; public IntPtr crtcs; public int nClone; public IntPtr clones; public int nMode, nPreferred; public IntPtr modes; }
        [StructLayout(LayoutKind.Sequential)] struct Crtc { public UIntPtr time; public int x, y; public uint width, height; public UIntPtr mode; public ushort rotation; public int nOutput; public IntPtr outputs; public ushort rotations; public int nPossible; public IntPtr possible; }
        [DllImport(R)] static extern IntPtr XRRGetScreenResourcesCurrent(IntPtr d, IntPtr w); [DllImport(R)] static extern void XRRFreeScreenResources(IntPtr r); [DllImport(R)] static extern UIntPtr XRRGetOutputPrimary(IntPtr d, IntPtr w);
        [DllImport(R)] static extern IntPtr XRRGetOutputInfo(IntPtr d, IntPtr r, UIntPtr output); [DllImport(R)] static extern void XRRFreeOutputInfo(IntPtr o);
        [DllImport(R)] static extern IntPtr XRRGetCrtcInfo(IntPtr d, IntPtr r, UIntPtr crtc); [DllImport(R)] static extern void XRRFreeCrtcInfo(IntPtr c);

        readonly object one = new object(); IntPtr display, root; static readonly OnError quiet = (d, e) => { System.Threading.Interlocked.Increment(ref errors); LastErrorOn = d; return 0; }; static int errors; internal static volatile IntPtr LastErrorOn;
        // One connection, used by one thread at a time. A window may close between two questions: X11 then reports an error,
        // which is counted here (its own handler would end the whole program).
        T Ask<T>(Func<T> f)
        {
            lock (one)
            {
                if (display == IntPtr.Zero)
                {
                    XInitThreads(); display = XOpenDisplay(null); if (display == IntPtr.Zero) throw new InvalidOperationException("no X11 display (DISPLAY is not set, or Xwayland does not run): the game's window cannot be reached");
                    XSetErrorHandler(quiet); root = XDefaultRootWindow(display);
                }
                Read(); return f();
            }
        }
        // (what the server sent since the last time: only an answer to NotAnswering is of use, and what is not read stays in memory)
        void Read()
        {
            while (XPending(display) > 0) { XNextEvent(display, out var e); if (e.type == 33 && e.l0 == Atom("_NET_WM_PING") && e.l2 == asked.window && (uint)e.l1.ToInt64() == question) answered = true; }
        }
        IntPtr Atom(string name) => XInternAtom(display, name, false);
        long? Number(IntPtr w, string prop)
        {
            if (XGetWindowProperty(display, w, Atom(prop), IntPtr.Zero, new IntPtr(1), false, IntPtr.Zero, out _, out var format, out var n, out _, out var data) != 0 || data == IntPtr.Zero) return null;
            try { return (ulong)n > 0 && format == 32 ? Marshal.ReadInt64(data) : (long?)null; } finally { XFree(data); }
        }
        List<long> Numbers(IntPtr w, string prop, int most = 64)
        {
            var l = new List<long>(); if (XGetWindowProperty(display, w, Atom(prop), IntPtr.Zero, new IntPtr(most), false, IntPtr.Zero, out _, out var format, out var n, out _, out var data) != 0 || data == IntPtr.Zero) return l;
            try { if (format == 32) for (int i = 0; i < (int)n; i++) l.Add(Marshal.ReadInt64(data, i * 8)); return l; } finally { XFree(data); }
        }
        List<IntPtr> Children(IntPtr w)
        {
            var l = new List<IntPtr>(); if (XQueryTree(display, w, out _, out _, out var kids, out var n) == 0 || kids == IntPtr.Zero) return l;
            for (int i = 0; i < n; i++) l.Add(Marshal.ReadIntPtr(kids, i * IntPtr.Size)); XFree(kids); return l;
        }
        // The program a window belongs to, as the X server itself knows it (its connection); a window's own label for it is
        // often missing, and in a container it names a process id of the container.
        bool noRes;
        uint Owner(IntPtr w)
        {
            uint label() => (uint)(Number(w, "_NET_WM_PID") ?? 0); if (noRes) return label();
            var spec = new ClientSpec { client = w, mask = 2 }; IntPtr n, ids; try { if (XResQueryClientIds(display, new IntPtr(1), ref spec, out n, out ids) != 0 || n == IntPtr.Zero) return label(); } catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { noRes = true; return label(); }   // (not every system has libXRes)
            try { int pid = XResGetClientPid(ids); return pid > 0 ? (uint)pid : label(); } finally { XResClientIdsDestroy(n, ids); }
        }

        // Of the program itself or of one the same start brought up (a build's launcher script).
        static bool Same(uint owner, uint pid) => owner == pid || owner != 0 && LinuxStart.Of((int)owner) is LinuxStart s && s == LinuxStart.Of((int)pid);
        public IntPtr Largest(uint pid) => Ask(() =>
        {
            // (a window manager may put its own frame around a window: one level down is looked at too, and KDE's puts two around it: its list
            //  of the programs' windows is asked as well)
            var best = IntPtr.Zero; long area = 0;
            foreach (var w in Children(root).SelectMany(w => new[] { w }.Concat(Children(w))).Concat(Numbers(root, "_NET_CLIENT_LIST", 4096).Select(w => new IntPtr(w))).Distinct())
            {
                if (XGetWindowAttributes(display, w, out var a) == 0 || a.mapState != 2 || (long)a.width * a.height <= Math.Max(area, 64 * 64)) continue;
                var owner = Owner(w); if (owner != 0 && Same(owner, pid)) { best = w; area = (long)a.width * a.height; }
            }
            return best;
        });
        public IntPtr Front() => Ask(() => new IntPtr(Number(root, "_NET_ACTIVE_WINDOW") ?? 0));   // (none: a program of the desktop itself is in front)
        public uint ProcessOf(IntPtr w) => Ask(() => Owner(w));
        public static bool Here => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));
        public bool Exists(IntPtr w) => w != IntPtr.Zero && Ask(() => XGetWindowAttributes(display, w, out _) != 0);
        public string Caption(IntPtr w) => w == IntPtr.Zero ? "" : Ask(() =>
        {
            if (XGetWindowProperty(display, w, Atom("_NET_WM_NAME"), IntPtr.Zero, new IntPtr(1024), false, Atom("UTF8_STRING"), out _, out _, out var n, out _, out var data) == 0 && data != IntPtr.Zero)
            { try { if ((ulong)n > 0) return Marshal.PtrToStringUTF8(data, (int)n); } finally { XFree(data); } }
            if (XFetchName(display, w, out var name) == 0 || name == IntPtr.Zero) return ""; try { return Marshal.PtrToStringUTF8(name) ?? ""; } finally { XFree(name); }
        });
        // Its class (WM_CLASS, the second of its two names), which a Wayland desktop shows as the program's name.
        public string ProgramOf(IntPtr w) => Ask(() =>
        {
            if (XGetWindowProperty(display, w, Atom("WM_CLASS"), IntPtr.Zero, new IntPtr(256), false, IntPtr.Zero, out _, out var format, out var n, out _, out var data) != 0 || data == IntPtr.Zero) return "";
            try { return format == 8 ? Marshal.PtrToStringUTF8(data, (int)n).Split('\0').Where(s => s != "").LastOrDefault() ?? "" : ""; } finally { XFree(data); }
        });
        bool Tell(IntPtr w, string what, long a, long b = 0, long c = 0) => Ask(() =>
        {
            var m = new Message { type = 33, sendEvent = 1, display = display, window = w, messageType = Atom(what), format = 32, l0 = new IntPtr(a), l1 = new IntPtr(b), l2 = new IntPtr(c) };
            XSendEvent(display, root, false, new IntPtr(0x180000), ref m); XSync(display, false); return true;
        });
        // Whether a window has stopped answering, asked as desktops do for "is not responding" (_NET_WM_PING): the program sends
        // the question back to the root window from its own event loop. No answer for 5 s: hung (Windows' own rule for it too).
        // Asked again only once the last question is answered. A window that does not say it answers these is never called hung.
        // (its program is kept with it: the number of a closed window is soon given to a new one)
        const int HungMs = 5000; (IntPtr window, uint owner) asked; uint askedAt, question; bool answered;
        public bool NotAnswering(IntPtr w) => Ask(() =>
        {
            IntPtr ping = Atom("_NET_WM_PING"); var it = (w, Owner(w));
            uint now = unchecked((uint)Environment.TickCount64);
            if (asked == it && !answered) return unchecked(now - askedAt) >= HungMs;
            asked = default; if (!Numbers(w, "WM_PROTOCOLS").Contains(ping.ToInt64())) return false;
            XSelectInput(display, root, new IntPtr(0x80000)); asked = it; askedAt = now; question++; answered = false;
            var m = new Message { type = 33, sendEvent = 1, display = display, window = w, messageType = Atom("WM_PROTOCOLS"), format = 32, l0 = ping, l1 = new IntPtr(question), l2 = w };
            XSendEvent(display, w, false, IntPtr.Zero, ref m); XSync(display, false); return false;
        });
        public void GiveFocus(IntPtr w) { if (w != IntPtr.Zero) Tell(w, "_NET_ACTIVE_WINDOW", 2); }
        public void KeepOnTop(IntPtr w, IntPtr under) { if (w != IntPtr.Zero) Tell(w, "_NET_WM_STATE", 1, Ask(() => Atom("_NET_WM_STATE_ABOVE").ToInt64())); }

        // Its picture's place on the desktop. null: it is gone.
        public WindowPlace PlaceOf(IntPtr w) => Ask(() =>
        {
            if (XGetWindowAttributes(display, w, out var a) == 0) return null; XTranslateCoordinates(display, w, root, 0, 0, out var x, out var y, out _);
            return new WindowPlace { X = x, Y = y, Width = a.width, Height = a.height, Minimized = a.mapState != 2 };
        });

        // The keys the Lab presses, by Windows' numbers for them (the shared code's), as X11 names them.
        static readonly Dictionary<int, uint> Other = new Dictionary<int, uint> { { 0xC0, 0x60 }, { 0x08, 0xff08 }, { 0x13, 0xff13 }, { 0x91, 0xff14 }, { 0x2C, 0xff61 }, { 0x2D, 0xff63 }, { 0x2E, 0xffff }, { 0x24, 0xff50 }, { 0x25, 0xff51 }, { 0x26, 0xff52 }, { 0x27, 0xff53 }, { 0x28, 0xff54 }, { 0x21, 0xff55 }, { 0x22, 0xff56 }, { 0x23, 0xff57 } };   // (`, Backspace, Pause, Scroll Lock, Print, Insert, Delete, Home, the arrows, Page Up and Down, End)
        internal static uint Sym(int key) => Other.TryGetValue(key, out var o) ? o : key == 0x0D ? 0xff0d : key == 0x1B ? 0xff1b : key == 0x09 ? 0xff09 : key >= 0x70 && key <= 0x87 ? (uint)(0xffbe + key - 0x70) : key >= 0x41 && key <= 0x5A ? (uint)(key + 32) : (uint)key;
        public void PressEnter(IntPtr w) => PressKey(w, 0x0D, 0x1C);
        // To this window alone, wherever the keyboard is.
        public void PressKey(IntPtr w, int key, int scan)
        {
            if (w == IntPtr.Zero) return;
            foreach (var type in new[] { 2, 3 })
            {
                Ask(() => { var e = new Key { type = type, sendEvent = 1, display = display, window = w, root = root, keycode = XKeysymToKeycode(display, new UIntPtr(Sym(key))), sameScreen = 1, time = UIntPtr.Zero }; XSendEvent(display, w, true, new IntPtr(type == 2 ? 1 : 2), ref e); return XSync(display, false); });
                System.Threading.Thread.Sleep(60);
            }
        }

        // When a person last used the keyboard or mouse. Xwayland has no clock for that, so it is told from what changed since
        // the last look (asked for twice a second in a run): where the pointer is and which keys and buttons are down. It sees
        // what reaches X11 windows, so the game's, when it is in front: the only input that can disturb a test.
        string input; uint inputAt;
        public uint LastInputTick() => Ask(() =>
        {
            XQueryPointer(display, root, out _, out _, out var x, out var y, out _, out _, out var buttons); var keys = new byte[32]; XQueryKeymap(display, keys);
            var now = $"{x} {y} {buttons} {Convert.ToHexString(keys)}"; if (now != input) { input = now; inputAt = unchecked((uint)Environment.TickCount64); } return inputAt;
        });

        // How long nobody has used this PC, by an X11 desktop's own clock, in milliseconds; null: it has none. (Xwayland's knows only what reaches its own windows)
        public uint? IdleMs() => Ask(() =>
        {
            try { var s = new Saver(); return XScreenSaverQueryExtension(display, out _, out _) && XScreenSaverQueryInfo(display, root, ref s) != 0 ? (uint)s.idle : (uint?)null; } catch (DllNotFoundException) { return null; }
        });
        // Is there a window that fills a whole screen (and is not put away)?
        public bool AnyFullScreen() => Ask(() =>
        {
            long full = Atom("_NET_WM_STATE_FULLSCREEN").ToInt64(), away = Atom("_NET_WM_STATE_HIDDEN").ToInt64();
            return Numbers(root, "_NET_CLIENT_LIST", 4096).Any(w => Numbers(new IntPtr(w), "_NET_WM_STATE") is var s && s.Contains(full) && !s.Contains(away));
        });

        // The screens, in the words of the program xrandr, for a PC that hasn't got it (some systems leave it out; the library is always there: the Lab's window needs it too).
        public string Screens() => Ask(() =>
        {
            var said = new StringBuilder(); var all = XRRGetScreenResourcesCurrent(display, root); if (all == IntPtr.Zero) return "";
            try
            {
                var r = Marshal.PtrToStructure<Resources>(all); var main = XRRGetOutputPrimary(display, root); var modes = Enumerable.Range(0, r.nMode).Select(i => Marshal.PtrToStructure<Mode>(r.modes + i * Marshal.SizeOf<Mode>())).ToDictionary(m => m.id);
                for (int i = 0; i < r.nOutput; i++)
                {
                    var id = (UIntPtr)(ulong)Marshal.ReadInt64(r.outputs, i * 8); var at = XRRGetOutputInfo(display, all, id); if (at == IntPtr.Zero) continue;
                    try
                    {
                        var o = Marshal.PtrToStructure<Output>(at); var name = Marshal.PtrToStringUTF8(o.name, o.nameLength); if (o.connection != 0) continue; UIntPtr now = default; said.Append(name + " connected " + (id == main ? "primary " : ""));   // (0: connected)
                        if (o.crtc != UIntPtr.Zero && XRRGetCrtcInfo(display, all, o.crtc) is var c && c != IntPtr.Zero) try { var p = Marshal.PtrToStructure<Crtc>(c); now = p.mode; said.Append($"{p.width}x{p.height}+{p.x}+{p.y} "); } finally { XRRFreeCrtcInfo(c); }
                        said.Append($"{o.mmWidth}mm x {o.mmHeight}mm\n");
                        for (int k = 0; k < o.nMode; k++)
                            if (modes.TryGetValue((UIntPtr)(ulong)Marshal.ReadInt64(o.modes, k * 8), out var m))
                                said.Append(System.Globalization.CultureInfo.InvariantCulture, $"   {m.width}x{m.height}  {((ulong)m.hTotal * m.vTotal == 0 ? 0 : (ulong)m.clock / ((double)m.hTotal * m.vTotal)) * ((m.flags & 0x10) != 0 ? 2 : (m.flags & 0x20) != 0 ? 0.5 : 1):0.00}{(m.id == now ? "*" : "")}\n");   // (interlaced; each line twice)
                    }
                    finally { XRRFreeOutputInfo(at); }
                }
            }
            finally { XRRFreeScreenResources(all); }
            return said.ToString();
        });

        // The window's own content, also while other windows cover it (Xwayland keeps each window's picture apart).
        public string Save(IntPtr w, string path) => Ask(() =>
            {
                int before = System.Threading.Volatile.Read(ref errors); if (XGetWindowAttributes(display, w, out var a) == 0) return "its window closed"; 
                var im = XGetImage(display, w, 0, 0, (uint)a.width, (uint)a.height, new UIntPtr(ulong.MaxValue), 2); XSync(display, false); if (im == IntPtr.Zero || System.Threading.Volatile.Read(ref errors) != before) { if (im != IntPtr.Zero) XDestroyImage(im); return "X11 gave no picture of its window"; }
                try
                {
                    var i = Marshal.PtrToStructure<Image>(im); if (i.bitsPerPixel != 32) return $"its picture has {i.bitsPerPixel} bits a pixel, which is not known here";
                    using (var b = new SKBitmap()) { b.InstallPixels(new SKImageInfo(i.width, i.height, SKColorType.Bgra8888, SKAlphaType.Opaque), i.data, i.bytesPerLine); using (var data = b.Encode(SKEncodedImageFormat.Jpeg, 75)) File.WriteAllBytes(path, data.ToArray()); }
                    return null;
                }
                finally { XDestroyImage(im); }
            });
    }
}
