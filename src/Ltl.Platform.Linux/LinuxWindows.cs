// The game's window, through X11: games that draw with X11 (SDL's usual choice) run in Xwayland on a Wayland desktop, where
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
    sealed class LinuxWindows : IGameWindows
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
        [DllImport(X)] static extern IntPtr XGetImage(IntPtr d, IntPtr drawable, int x, int y, uint w, uint h, UIntPtr planes, int format); [DllImport(X)] static extern int XDestroyImage(IntPtr image);
        [DllImport("libXtst.so.6")] static extern int XTestFakeKeyEvent(IntPtr d, uint key, bool down, UIntPtr delay);
        [DllImport(X)] static extern int XQueryPointer(IntPtr d, IntPtr w, out IntPtr root, out IntPtr child, out int rootX, out int rootY, out int x, out int y, out uint buttons); [DllImport(X)] static extern int XQueryKeymap(IntPtr d, byte[] keys);

        readonly object one = new object(); IntPtr display, root; OnError quiet; int errors;
        // One connection, used by one thread at a time. A window may close between two questions: X11 then reports an error,
        // which is counted here (its own handler would end the whole program).
        T Ask<T>(Func<T> f)
        {
            lock (one)
            {
                if (display == IntPtr.Zero)
                {
                    XInitThreads(); display = XOpenDisplay(null); if (display == IntPtr.Zero) throw new InvalidOperationException("no X11 display (DISPLAY is not set, or Xwayland does not run): the game's window cannot be reached");
                    XSetErrorHandler(quiet = (d, e) => { errors++; return 0; }); root = XDefaultRootWindow(display);
                }
                return f();
            }
        }
        IntPtr Atom(string name) => XInternAtom(display, name, false);
        long? Number(IntPtr w, string prop)
        {
            if (XGetWindowProperty(display, w, Atom(prop), IntPtr.Zero, new IntPtr(1), false, IntPtr.Zero, out _, out var format, out var n, out _, out var data) != 0 || data == IntPtr.Zero) return null;
            try { return (ulong)n > 0 && format == 32 ? Marshal.ReadInt64(data) : (long?)null; } finally { XFree(data); }
        }
        List<IntPtr> Children(IntPtr w)
        {
            var l = new List<IntPtr>(); if (XQueryTree(display, w, out _, out _, out var kids, out var n) == 0 || kids == IntPtr.Zero) return l;
            for (int i = 0; i < n; i++) l.Add(Marshal.ReadIntPtr(kids, i * IntPtr.Size)); XFree(kids); return l;
        }
        // The program a window belongs to, as the X server itself knows it (its connection); a window's own label for it is
        // often missing, and in a container it names a process id of the container.
        uint Owner(IntPtr w)
        {
            var spec = new ClientSpec { client = w, mask = 2 }; if (XResQueryClientIds(display, new IntPtr(1), ref spec, out var n, out var ids) != 0 || n == IntPtr.Zero) return (uint)(Number(w, "_NET_WM_PID") ?? 0);
            try { int pid = XResGetClientPid(ids); return pid > 0 ? (uint)pid : (uint)(Number(w, "_NET_WM_PID") ?? 0); } finally { XResClientIdsDestroy(n, ids); }
        }

        // Of the program itself or of one the same start brought up (a build's launcher script).
        static bool Same(uint owner, uint pid) => owner == pid || owner != 0 && LinuxStart.Of((int)owner) is LinuxStart s && s == LinuxStart.Of((int)pid);
        public IntPtr Largest(uint pid) => Ask(() =>
        {
            // (a window manager may put its own frame around a window: one level down is looked at too)
            var best = IntPtr.Zero; long area = 0;
            foreach (var w in Children(root).SelectMany(w => new[] { w }.Concat(Children(w))))
            {
                if (XGetWindowAttributes(display, w, out var a) == 0 || a.mapState != 2 || (long)a.width * a.height <= Math.Max(area, 64 * 64)) continue;
                var owner = Owner(w); if (owner != 0 && Same(owner, pid)) { best = w; area = (long)a.width * a.height; }
            }
            return best;
        });
        public IntPtr Front() => Ask(() => new IntPtr(Number(root, "_NET_ACTIVE_WINDOW") ?? 0));   // (none: a program of the desktop itself is in front)
        public uint FrontProcess() { var w = Front(); return w == IntPtr.Zero ? 0 : Ask(() => Owner(w)); }
        public bool Exists(IntPtr w) => w != IntPtr.Zero && Ask(() => XGetWindowAttributes(display, w, out _) != 0);
        // (X11 has no sure answer to this: a game that stands still is told from its frames, its CPU and its picture, as on Windows too)
        public bool NotAnswering(IntPtr w) => false;
        public string Caption(IntPtr w) => w == IntPtr.Zero ? "" : Ask(() =>
        {
            if (XGetWindowProperty(display, w, Atom("_NET_WM_NAME"), IntPtr.Zero, new IntPtr(1024), false, Atom("UTF8_STRING"), out _, out _, out var n, out _, out var data) == 0 && data != IntPtr.Zero)
            { try { if ((ulong)n > 0) return Marshal.PtrToStringUTF8(data, (int)n); } finally { XFree(data); } }
            if (XFetchName(display, w, out var name) == 0 || name == IntPtr.Zero) return ""; try { return Marshal.PtrToStringUTF8(name) ?? ""; } finally { XFree(name); }
        });
        bool Tell(IntPtr w, string what, long a, long b = 0, long c = 0) => Ask(() =>
        {
            var m = new Message { type = 33, sendEvent = 1, display = display, window = w, messageType = Atom(what), format = 32, l0 = new IntPtr(a), l1 = new IntPtr(b), l2 = new IntPtr(c) };
            XSendEvent(display, root, false, new IntPtr(0x180000), ref m); XSync(display, false); return true;
        });
        public void GiveFocus(IntPtr w) { if (w != IntPtr.Zero) Tell(w, "_NET_ACTIVE_WINDOW", 2); }
        public void KeepOnTop(IntPtr w, IntPtr under) { if (w != IntPtr.Zero) Tell(w, "_NET_WM_STATE", 1, Ask(() => Atom("_NET_WM_STATE_ABOVE").ToInt64())); }

        // The keys the Lab presses, by Windows' numbers for them (the shared code's), as X11 names them.
        static uint Sym(int key) => key == 0x0D ? 0xff0d : key == 0x1B ? 0xff1b : key == 0x09 ? 0xff09 : key >= 0x70 && key <= 0x7B ? (uint)(0xffbe + key - 0x70) : key >= 0x41 && key <= 0x5A ? (uint)(key + 32) : (uint)key;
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
        public void TapKey(int key) { foreach (var down in new[] { true, false }) { Ask(() => { XTestFakeKeyEvent(display, XKeysymToKeycode(display, new UIntPtr(Sym(key))), down, UIntPtr.Zero); return XSync(display, false); }); System.Threading.Thread.Sleep(60); } }

        // When a person last used the keyboard or mouse. Xwayland has no clock for that, so it is told from what changed since
        // the last look (asked for twice a second in a run): where the pointer is and which keys and buttons are down. It sees
        // what reaches X11 windows, so the game's, when it is in front: the only input that can disturb a test.
        string input; uint inputAt;
        public uint LastInputTick() => Ask(() =>
        {
            XQueryPointer(display, root, out _, out _, out var x, out var y, out _, out _, out var buttons); var keys = new byte[32]; XQueryKeymap(display, keys);
            var now = $"{x} {y} {buttons} {Convert.ToHexString(keys)}"; if (now != input) { input = now; inputAt = unchecked((uint)Environment.TickCount64); } return inputAt;
        });

        // The system is asked not to sleep or blank the screen for the next minutes, and asked again while a test goes on.
        Process awake; DateTime awakeAt;
        public void KeepAwake()
        {
            if ((DateTime.Now - awakeAt).TotalSeconds < 60) return; awakeAt = DateTime.Now; var tool = Sys.Program("systemd-inhibit"); if (tool == null) throw LinuxPlatform.Not("keeping the PC awake during a test (no systemd-inhibit)");
            var before = awake; awake = Process.Start(new ProcessStartInfo(tool, "--what=idle:sleep --who=\"Leonida Test Lab\" --why=\"a game is being tested\" sleep 90") { UseShellExecute = false }); before?.Dispose();   // (the earlier one ends by itself)
        }
        public int PrimaryHz() => (int)Math.Round(XScreens.Main()?.Hz ?? 0);

        // The window's own content, also while other windows cover it (Xwayland keeps each window's picture apart).
        public void SaveShot(int pid, string path, Action<Action> withoutOverlay, Action<string> say, Action<string> error)
        {
            var w = Largest((uint)pid); if (w == IntPtr.Zero) { error($"screenshot {Path.GetFileName(path)}: the game has no window"); return; }
            var why = Ask(() =>
            {
                int before = errors; if (XGetWindowAttributes(display, w, out var a) == 0) return "its window closed"; 
                var im = XGetImage(display, w, 0, 0, (uint)a.width, (uint)a.height, new UIntPtr(ulong.MaxValue), 2); XSync(display, false); if (im == IntPtr.Zero || errors != before) return "X11 gave no picture of its window";
                try
                {
                    var i = Marshal.PtrToStructure<Image>(im); if (i.bitsPerPixel != 32) return $"its picture has {i.bitsPerPixel} bits a pixel, which is not known here";
                    using (var b = new SKBitmap()) { b.InstallPixels(new SKImageInfo(i.width, i.height, SKColorType.Bgra8888, SKAlphaType.Opaque), i.data, i.bytesPerLine); using (var data = b.Encode(SKEncodedImageFormat.Jpeg, 75)) File.WriteAllBytes(path, data.ToArray()); }
                    return null;
                }
                finally { XDestroyImage(im); }
            });
            if (why != null) error($"screenshot {Path.GetFileName(path)}: {why}");
        }
    }
}
