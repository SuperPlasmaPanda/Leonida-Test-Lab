// The Lab's overlay over a game on Linux: a window that takes no clicks and no keyboard, that no window manager moves or
// covers, where the game's picture is, and the overlay's key.
// The overlay is an X11 window on every desktop. A window "past the window manager" (override redirect, what menus are) is
// drawn above all others, a game that fills the screen included, whether that game draws with X11 or with Wayland.
// The key can only be taken for a game that draws with X11 (Xwayland too): a Wayland desktop gives keys to the window in
// front alone, unless it has a service for shortcuts, and COSMIC has none yet.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ltl
{
    public sealed class LinuxOverGame : IDisposable
    {
        const string X = "libX11.so.6";
        [StructLayout(LayoutKind.Explicit, Size = 192)] struct Event { [FieldOffset(0)] public int type; }
        [StructLayout(LayoutKind.Sequential)] struct Wishes { public IntPtr a, b, c, d; public int e, f, g; public UIntPtr h, i; public int saveUnder; public IntPtr mask, notPropagated; public int overrideRedirect; public IntPtr colormap, cursor; }   // (XSetWindowAttributes)
        [DllImport(X)] static extern IntPtr XOpenDisplay(string name); [DllImport(X)] static extern int XCloseDisplay(IntPtr d); [DllImport(X)] static extern IntPtr XDefaultRootWindow(IntPtr d);
        [DllImport(X)] static extern int XChangeWindowAttributes(IntPtr d, IntPtr w, UIntPtr which, ref Wishes a); [DllImport(X)] static extern int XRaiseWindow(IntPtr d, IntPtr w); [DllImport(X)] static extern int XSync(IntPtr d, bool discard);
        [DllImport(X)] static extern int XGrabKey(IntPtr d, int code, uint mods, IntPtr w, bool ownerEvents, int pointer, int keyboard); [DllImport(X)] static extern int XUngrabKey(IntPtr d, int code, uint mods, IntPtr w);
        [DllImport(X)] static extern int XPending(IntPtr d); [DllImport(X)] static extern int XNextEvent(IntPtr d, out Event e); [DllImport(X)] static extern byte XKeysymToKeycode(IntPtr d, UIntPtr sym);
        [DllImport(X)] static extern bool XkbSetDetectableAutoRepeat(IntPtr d, bool on, out bool can);
        [DllImport("libXext.so.6")] static extern void XShapeCombineRectangles(IntPtr d, IntPtr w, int kind, int x, int y, IntPtr rects, int n, int op, int order);
        const int ShapeInput = 2, KeyPress = 2, KeyRelease = 3;

        // The game's window as it is now: its picture's place on the desktop in pixels, whether it has the keyboard, and
        // whether what has it is on another screen, or hidden under the game (told on an X11 desktop, where the game is kept on top).
        public struct Sight { public IntPtr Window; public bool Minimized, HasKeyboard, OtherScreen, CoversKeyboard; public double X, Y, Width, Height; }

        readonly IntPtr d, root, own; readonly int pid; readonly Action pressed; Thread listener; volatile bool listening, heard, gone; bool told, asked; PortalShortcut portal;   // (heard: the desktop's service has the key all the time; it is for the overlay only while the game has the keyboard)
        // toHold: a key that has to be held (the one that stops a test). Only X11 tells when a key is let go: the services of Wayland
        // desktops tell of a press alone, and may put a question to the person, which a running test must not.
        readonly bool toHold; volatile bool taken, down; public bool KeyWorks => taken; public bool KeyDown => down;
        public LinuxOverGame(IntPtr ownWindow, int pid, Action pressed, bool toHold = false)
        {
            this.toHold = toHold; own = ownWindow; this.pid = pid; this.pressed = pressed; d = XOpenDisplay(null); if (d == IntPtr.Zero) throw LinuxPlatform.Not("the overlay over the game without X11 (this desktop runs no Xwayland)");
            root = XDefaultRootWindow(d);
            var a = new Wishes { overrideRedirect = 1 }; XChangeWindowAttributes(d, own, new UIntPtr(1u << 9), ref a);   // (before it is first shown: a window manager looks at it then)
            XShapeCombineRectangles(d, own, ShapeInput, 0, 0, IntPtr.Zero, 0, 0, 0); XSync(d, false);   // (no part of it takes the mouse)
        }
        public void Raise() { XRaiseWindow(d, own); XSync(d, false); }

        // ---- where the game is ----
        List<XScreen> screens = new List<XScreen>(); DateTime screensAt;
        public Sight See()
        {
            var windows = (LinuxWindows)Os.Windows; var at = new Sight { Window = windows.Largest((uint)pid) }; if (at.Window == IntPtr.Zero) return at;
            if ((DateTime.UtcNow - screensAt).TotalSeconds > 10) { screens = XScreens.All(); screensAt = DateTime.UtcNow; }
            var game = windows.PlaceOf(at.Window, screens); if (game is not { } g) { at.Window = IntPtr.Zero; return at; }
            at.X = g.X; at.Y = g.Y; at.Width = g.Width; at.Height = g.Height; at.Minimized = g.Minimized;
            var front = windows.Front(); at.HasKeyboard = front == at.Window;
            if (!at.HasKeyboard && front != IntPtr.Zero && windows.PlaceOf(front, screens) is { } f)
            {
                at.OtherScreen = ScreenOf(f) is { } a && ScreenOf(g) is { } b && a != b;
                double x = f.X + f.Width / 2 - g.X, y = f.Y + f.Height / 2 - g.Y; at.CoversKeyboard = LinuxWindows.OnX11 && !g.Minimized && !f.Minimized && x >= 0 && y >= 0 && x < g.Width && y < g.Height;
            }
            return at;
        }
        XScreen ScreenOf(WindowPlace p) { double x = p.X + p.Width / 2.0, y = p.Y + p.Height / 2.0; return screens.FirstOrDefault(s => x >= s.X && x < s.X + s.Width && y >= s.Y && y < s.Y + s.Height); }

        // ---- the key ----
        // mods, vk: Windows' numbers for them (OverlayKey): 1 Alt, 2 Ctrl, 4 Shift, 8 the Windows key.
        public void Key(bool on, uint mods, uint vk)
        {
            if (!on) heard = false; if (on == listening) return;
            if (!on) { listening = false; listener?.Join(500); return; }
            if (FrameRing.SurfaceOf(pid)?.Kind == FrameRing.Wayland)
            {
                if (toHold) return;
                // (on COSMIC, a shortcut of the desktop's own for as long as the game has the keyboard: CosmicShortcut.cs)
                if (CosmicShortcut.Here) { listening = true; listener = new Thread(() => ListenCosmic(mods, vk)) { IsBackground = true, Name = "overlay key" }; listener.Start(); return; }
                // (KDE, GNOME and others: the standard service for it. Asked for once: the desktop may put a question to the person)
                heard = true; if (asked) return; asked = true;
                // (on a thread of its own: a desktop may start its service only now)
                System.Threading.Tasks.Task.Run(() =>
                {
                    if (!PortalShortcut.Here()) { Runner.Event("overlay: its key does not work in this game: the game draws with Wayland, and this desktop lets no other program take a key there (on COSMIC the Test Lab makes it a shortcut of the desktop's; KDE and GNOME 48 have a service for it). Settings, \"Overlay while playing\", turns it on"); return; }
                    LinuxDesktop.ForPortals(Environment.ProcessPath);
                    portal = PortalShortcut.Ask(mods, vk, () => { if (heard) pressed(); }, (why, keys) => Runner.Event(why == null ? $"overlay: its key works in this Wayland game through the desktop's service for shortcuts ({keys})" : "overlay: its key does not work in this game: " + why + ". Settings, \"Overlay while playing\", turns the overlay on"));
                    if (gone) portal.Dispose();
                }); return;
            }
            listening = true; listener = new Thread(() => Listen(mods, vk)) { IsBackground = true, Name = "overlay key" }; listener.Start();
        }
        static bool keyTold;
        void Listen(uint mods, uint vk)
        {
            var k = XOpenDisplay(null); if (k == IntPtr.Zero) { listening = false; return; }
            try
            {
                var top = XDefaultRootWindow(k); int code = XKeysymToKeycode(k, new UIntPtr(X11Windows.Sym((int)vk))); if (code == 0 && vk == 0xC0) code = 49;   // (the key left of 1, on a keyboard whose layout has no ` there)
                if (code == 0) { Runner.Event("overlay: its key is not on this keyboard"); return; }
                uint m = (mods & 1) * 8 | (mods & 2) * 2 | (mods & 4) / 4 | (mods & 8) * 8; XkbSetDetectableAutoRepeat(k, true, out _);
                var locks = new uint[] { 0, 2, 16, 18 };   // (with Caps Lock and Num Lock on too)
                X11Windows.LastErrorOn = IntPtr.Zero; foreach (var l in locks) XGrabKey(k, code, m | l, top, false, 1, 1); XSync(k, false); down = false;
                if (X11Windows.LastErrorOn == k && !keyTold) { keyTold = true; Runner.Event(toHold ? "the key that stops a test does nothing: another program has it" : "overlay: its key does nothing in the game: another program has it. Settings, Overlay key, takes another"); }
                taken = X11Windows.LastErrorOn != k;
                while (listening)
                {
                    while (XPending(k) > 0) { XNextEvent(k, out var e); if (e.type == KeyPress && !down) { down = true; pressed(); } else if (e.type == KeyRelease) down = false; }
                    Thread.Sleep(30);
                }
                taken = down = false; foreach (var l in locks) XUngrabKey(k, code, m | l, top); XSync(k, false);
            }
            finally { XCloseDisplay(k); }
        }
        void ListenCosmic(uint mods, uint vk)
        {
            var why = CosmicShortcut.Set(true, mods, vk);
            if (why != null) { if (!told) Runner.Event("overlay: its key does not work in this game: " + why + ". Settings, \"Overlay while playing\", turns it on, or another key can be chosen there"); told = true; listening = false; return; }
            if (!told) Runner.Event("overlay: its key works in this Wayland game as a COSMIC keyboard shortcut, there only while the game has the keyboard"); told = true;
            try
            {
                DateTime seen = File.Exists(CosmicShortcut.Signal) ? File.GetLastWriteTimeUtc(CosmicShortcut.Signal) : DateTime.MinValue;
                while (listening)
                {
                    var at = File.Exists(CosmicShortcut.Signal) ? File.GetLastWriteTimeUtc(CosmicShortcut.Signal) : DateTime.MinValue;
                    if (at != seen) { seen = at; pressed(); }
                    Thread.Sleep(30);
                }
            }
            finally { var gone = CosmicShortcut.Set(false); if (gone != null) Runner.Event("overlay: its key's COSMIC shortcut could not be taken out: " + gone); }
        }
        public void Dispose() { if (gone) return; gone = true; heard = listening = false; portal?.Dispose(); listener?.Join(500); if (d != IntPtr.Zero) XCloseDisplay(d); }
    }

    // A window's picture on the desktop, in X11's pixels.
    sealed class WindowPlace { public double X, Y, Width, Height; public bool Minimized; }
}
