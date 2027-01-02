// What the overlay's window (Ui\Overlay.cs) asks of Windows: to stay above the game without taking its clicks or its
// keyboard, where the game's picture is, and the overlay's key. (The Avalonia app has the same calls in its own OverGame.cs.)
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Ltl
{
    sealed class OverGame : IDisposable
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        const int HotId = 0x4C54, GWL_EXSTYLE = -20, WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000;

        // The game's window as it is now: its picture's place on the desktop in pixels, whether it has the keyboard, and
        // whether what has it is on another screen, or hidden under the game, which is kept on top.
        public struct Sight { public IntPtr Window; public bool Minimized, HasKeyboard, OtherScreen, CoversKeyboard; public double X, Y, Width, Height; }

        readonly Window w; readonly int pid; readonly Action pressed; readonly string fixedKey; volatile bool keyOn; IntPtr hwnd; FrameworkElement body;
        // fixedKey: the key that calls pressed; null: the overlay's own, from Settings.
        public OverGame(Window w, int pid, Action pressed, string fixedKey = null)
        {
            this.w = w; this.pid = pid; this.pressed = pressed; this.fixedKey = fixedKey;
            w.SourceInitialized += (s, e) =>
            {
                var h = Handle; hwnd = h; Behind.Overlay = h; Raise();   // (made while the Lab's windows stay behind, it starts at the very back)
                SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE);
                HwndSource.FromHwnd(h).AddHook((IntPtr hw, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
                {
                    if (msg == 0x0312 && wp.ToInt32() == HotId) { this.pressed(); handled = true; }
                    return IntPtr.Zero;
                });
            };
        }
        public IntPtr Handle => new WindowInteropHelper(w).Handle;
        public double Scale => VisualTreeHelper.GetDpi(w).DpiScaleX;

        public Sight None => default;
        public Sight See()
        {
            var at = new Sight { Window = ZWin.Largest((uint)pid) };   // (the game's own window: VODKA puts a larger black, untitled backdrop behind it, and that is often MainWindowHandle)
            var front = GetForegroundWindow(); GetWindowThreadProcessId(front, out int frontPid); at.HasKeyboard = frontPid == pid;
            if (at.Window == IntPtr.Zero) return at;
            at.Minimized = IsIconic(at.Window); at.OtherScreen = front != IntPtr.Zero && MonitorFromWindow(front, 2) != MonitorFromWindow(at.Window, 2);
            var p = new POINT(); ClientToScreen(at.Window, ref p); GetClientRect(at.Window, out var r);
            at.X = p.X; at.Y = p.Y; at.Width = r.R - r.L; at.Height = r.B - r.T;
            bool OnTop(IntPtr h) => (GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
            if (!at.HasKeyboard && !at.Minimized && front != IntPtr.Zero && !IsIconic(front) && OnTop(at.Window) && !OnTop(front) && GetWindowRect(front, out var f))
            { double x = (f.L + f.R) / 2.0 - at.X, y = (f.T + f.B) / 2.0 - at.Y; at.CoversKeyboard = x >= 0 && y >= 0 && x < at.Width && y < at.Height; }
            return at;
        }
        bool keyTold;
        public bool KeyWorks => keyOn;
        // Whether the key is held down, after it was pressed.
        public bool KeyDown => OverlayKey.Parse(fixedKey ?? OverlayKey.InUse(), out _, out var vk) && GetAsyncKeyState((int)vk) < 0;
        // The key, taken from every program while on.
        public void Key(bool on)
        {
            if (on == keyOn) return;
            if (keyOn) { UnregisterHotKey(Handle, HotId); keyOn = false; }
            else if (OverlayKey.Parse(fixedKey ?? OverlayKey.InUse(), out var mods, out var vk)) { keyOn = RegisterHotKey(Handle, HotId, mods | 0x4000, vk); if (!keyOn && !keyTold) { keyTold = true; Runner.Event(fixedKey != null ? $"{fixedKey} does not stop the test: another program has that key" : "overlay: its key (" + OverlayKey.InUse() + ") does nothing in the game: another program has it. Settings, Overlay key, takes another"); } }
        }
        // The overlay's panel, and how high it may be: a higher one is shrunk.
        public UIElement Body(FrameworkElement panel) => body = panel;
        public void Fit(double room)
        {
            body.LayoutTransform = Transform.Identity; body.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double f = OverlayMath.Fit(body.DesiredSize.Height, room);
            body.LayoutTransform = f < 1 ? new ScaleTransform(f, f) : Transform.Identity;
        }
        public void Raise() => SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);   // (topmost; no move, size or focus)
        public void Dispose() { var h = hwnd != IntPtr.Zero ? hwnd : Handle; if (keyOn && h != IntPtr.Zero) UnregisterHotKey(h, HotId); keyOn = false; if (hwnd != IntPtr.Zero && Behind.Overlay == hwnd) Behind.Overlay = IntPtr.Zero; }
    }
}
