// When a person's keys, clicks and mouse movements came while a game on X11 is timed: PresentMon's input latency needs only
// that. The X server tells every program the time of each one (XInput 2's raw events), and Xwayland only while one of its
// own windows has the keyboard. Only the time and "click or not" are kept, never which key or where, and only while the
// timed game is the window in front.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ltl
{
    sealed class InputTimes : IDisposable
    {
        const string X = "libX11.so.6", Xi = "libXi.so.6";
        const int GenericEvent = 35, RawKeyPress = 13, RawButtonPress = 15, RawMotion = 17, AllMasterDevices = 1;
        [StructLayout(LayoutKind.Sequential)] struct Mask { public int device, length; public IntPtr bits; }
        [StructLayout(LayoutKind.Sequential)] struct Cookie { public int type; public UIntPtr serial; public int sendEvent; public IntPtr display; public int extension, kind; public uint cookie; public IntPtr data; }
        [DllImport(X)] static extern int XInitThreads(); [DllImport(X)] static extern IntPtr XOpenDisplay(string name); [DllImport(X)] static extern int XCloseDisplay(IntPtr d); [DllImport(X)] static extern IntPtr XDefaultRootWindow(IntPtr d);
        [DllImport(X)] static extern int XPending(IntPtr d); [DllImport(X)] static extern int XNextEvent(IntPtr d, IntPtr e); [DllImport(X)] static extern int XFlush(IntPtr d);
        [DllImport(X)] static extern bool XQueryExtension(IntPtr d, string name, out int opcode, out int firstEvent, out int firstError);
        [DllImport(X)] static extern bool XGetEventData(IntPtr d, IntPtr cookie); [DllImport(X)] static extern void XFreeEventData(IntPtr d, IntPtr cookie);
        [DllImport(Xi)] static extern int XIQueryVersion(IntPtr d, ref int major, ref int minor); [DllImport(Xi)] static extern int XISelectEvents(IntPtr d, IntPtr w, ref Mask masks, int count);

        readonly object one = new object(); readonly List<(long At, bool Click)> came = new(); readonly Thread watch; readonly Func<bool> inFront; volatile bool stop;
        InputTimes(IntPtr display, int opcode, Func<bool> inFront) { this.inFront = inFront; watch = new Thread(() => Watch(display, opcode)) { IsBackground = true, Name = "input times" }; watch.Start(); }

        // null: the times cannot be had here (no X server, or one without XInput 2).
        public static InputTimes Start(Func<bool> inFront)
        {
            IntPtr d = IntPtr.Zero, bits = IntPtr.Zero;
            try
            {
                XInitThreads(); d = XOpenDisplay(null); if (d == IntPtr.Zero) return null; int major = 2, minor = 0;
                if (!XQueryExtension(d, "XInputExtension", out var opcode, out _, out _) || XIQueryVersion(d, ref major, ref minor) != 0) { XCloseDisplay(d); return null; }
                bits = Marshal.AllocHGlobal(4); Marshal.WriteInt32(bits, 1 << RawKeyPress | 1 << RawButtonPress | 1 << RawMotion);
                var m = new Mask { device = AllMasterDevices, length = 4, bits = bits }; XISelectEvents(d, XDefaultRootWindow(d), ref m, 1); XFlush(d); return new InputTimes(d, opcode, inFront);
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { if (d != IntPtr.Zero) XCloseDisplay(d); return null; }
            finally { if (bits != IntPtr.Zero) Marshal.FreeHGlobal(bits); }
        }
        void Watch(IntPtr d, int opcode)
        {
            var e = Marshal.AllocHGlobal(256); long asked = 0; bool front = false;
            try
            {
                while (!stop)
                {
                    long now = FrameRing.Now(); if (now - asked > 250000000L) { asked = now; try { front = inFront(); } catch { front = false; } }
                    while (XPending(d) > 0)
                    {
                        XNextEvent(d, e); var c = Marshal.PtrToStructure<Cookie>(e); if (c.type != GenericEvent || c.extension != opcode || !XGetEventData(d, e)) continue;
                        try
                        {
                            c = Marshal.PtrToStructure<Cookie>(e); if (!front || c.kind != RawKeyPress && c.kind != RawButtonPress && c.kind != RawMotion) continue;
                            // (XIRawEvent: its time in ms is the ninth 4-byte word)
                            if (AtOf((uint)Marshal.ReadInt64(c.data, 40), FrameRing.Now()) is long at) lock (one) came.Add((at, c.kind == RawButtonPress));
                        }
                        finally { XFreeEventData(d, e); }
                    }
                    Thread.Sleep(5);
                }
            }
            finally { Marshal.FreeHGlobal(e); XCloseDisplay(d); }
        }
        // An event's time (the server's 32-bit milliseconds of CLOCK_MONOTONIC) in ns of the same clock. null: another clock.
        internal static long? AtOf(uint ms, long nowNs)
        {
            long now = nowNs / 1000000, ago = (uint)((uint)now - ms); if (ago > uint.MaxValue - 50L) ago -= 1L + uint.MaxValue;   // (rounded up to just after now)
            return ago > 2000 ? null : Math.Min(nowNs, (now - ago) * 1000000);
        }
        // The earliest input, and the earliest click, that went into the frame the game began at this moment: those since the
        // frame before it was begun. (as PresentMon's MsAllInputToPhotonLatency and MsClickToPhotonLatency; 0: none)
        public (long Any, long Click) Until(long begun) { lock (one) return Take(came, begun); }
        internal static (long Any, long Click) Take(List<(long At, bool Click)> came, long begun)
        {
            long any = 0, click = 0; int n = came.RemoveAll(c => { if (c.At > begun) return false; if (any == 0 || c.At < any) any = c.At; if (c.Click && (click == 0 || c.At < click)) click = c.At; return true; });
            return n == 0 ? (0, 0) : (any, click);
        }
        public void Dispose() { stop = true; watch.Join(1000); }
    }
}
