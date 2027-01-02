// What the Lab's windows ask of Windows itself, beyond WPF. (The Avalonia app has the same calls in its own Wpf/Shell.cs.)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Ltl
{
    static class Shell
    {
        public static void AppId() => Native.SetAppId();
        // Which piece of work the window's thread has in hand, for the standstill watch: the name of the method .NET runs there (its own name for it, which only it knows).
        static volatile System.Windows.Threading.DispatcherOperation inHand;
        public static void TellWork(System.Windows.Threading.Dispatcher window)
        {
            var name = typeof(System.Windows.Threading.DispatcherOperation).GetProperty("Name", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            window.Hooks.OperationStarted += (s, e) => inHand = e.Operation; window.Hooks.OperationCompleted += (s, e) => inHand = null;
            StandstillWatch.Work = () => inHand is { } work ? $"{name?.GetValue(work) ?? "without a name"} ({work.Priority})" : "";
        }
        public static Point OnScreen(FrameworkElement e, Point at) => e.PointToScreen(at);   // (in the screen's pixels)
        // The menus and drop-downs that are open: each is a window of its own to Windows, and none of the application's.
        public static IEnumerable<DependencyObject> OpenMenus() => PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).Where(v => v != null && !(v is Window) && VisualTreeHelper.GetParent(v) == null && v.GetType().Name == "PopupRoot").ToList();
        // (Behind.cs: windows that stay behind the person's)
        public static bool StaysBehind => Behind.Always;
        public static void StayBehind(int ms) => Behind.For(ms);
        public static void Untag() { }   // (Windows keeps no entry of the Lab)
        public static void Tag(Window w) => Native.TagWindow(new WindowInteropHelper(w).Handle);
        public const string FlashWords = "Blink the taskbar button";
        public static void Flash(Window w) => Native.Flash(new WindowInteropHelper(w).Handle);
        public const string RestartWith = "--wait";   // (what a window that restarts itself starts the program with)
        public static Version VersionOf(string exe) => LabExe.VersionOf(exe);
        public static void TipsCloseAfter(int ms)
        {
            foreach (var t in new[] { typeof(FrameworkElement), typeof(FrameworkContentElement) }) ToolTipService.ShowDurationProperty.OverrideMetadata(t, new FrameworkPropertyMetadata(ms));
        }

        // A window without Windows' title bar, maximized: exactly the space the taskbar leaves on the monitor it is on. (Windows itself makes such a window larger than the whole monitor, so its edges and what is under the taskbar can't be seen.)
        public static void FitWhenMaximized(Window w)
        {
            const int GetMinMaxInfo = 0x24, PosChanged = 0x47; bool putting = false;
            w.SourceInitialized += (s, e) => HwndSource.FromHwnd(new WindowInteropHelper(w).Handle).AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
            {
                if (msg != GetMinMaxInfo && msg != PosChanged || !WorkArea(h, out var room, out var monitor)) return IntPtr.Zero;
                if (msg == GetMinMaxInfo)
                {
                    var m = Marshal.PtrToStructure<FrameApi.MINMAXINFO>(lp);
                    m.MaxX = room.Left - monitor.Left; m.MaxY = room.Top - monitor.Top; m.MaxWidth = room.Right - room.Left; m.MaxHeight = room.Bottom - room.Top;
                    Marshal.StructureToPtr(m, lp, false);   // (not "handled": WPF puts the window's least size in the same message)
                }
                // (Windows changes that size once more for a monitor larger than the main one, and asks for the old monitor when the window is sent to another: put right afterwards)
                else if (!putting && FrameApi.IsZoomed(h) && !FrameApi.IsIconic(h) && FrameApi.GetWindowRect(h, out var r) && !r.Equals(room))
                {
                    putting = true; try { FrameApi.SetWindowPos(h, IntPtr.Zero, room.Left, room.Top, room.Right - room.Left, room.Bottom - room.Top, 0x14); } finally { putting = false; }   // (no other order of windows, no keyboard)
                }
                return IntPtr.Zero;
            });
        }
        // The space the taskbar leaves on the window's monitor, and the whole monitor, in the screen's pixels.
        internal static bool WorkArea(IntPtr h, out FrameApi.RECT room, out FrameApi.RECT monitor)
        {
            var mi = new FrameApi.MONITORINFO { cbSize = Marshal.SizeOf<FrameApi.MONITORINFO>() }; bool ok = FrameApi.GetMonitorInfo(FrameApi.MonitorFromWindow(h, 2), ref mi);
            room = mi.rcWork; monitor = mi.rcMonitor; return ok;
        }

        // The file picked; null: none.
        public static string OpenFile(Window owner, string title, string kind, string pattern)
        {
            var o = new Microsoft.Win32.OpenFileDialog { Filter = kind + "|" + pattern, Title = title }; return o.ShowDialog(owner) == true ? o.FileName : null;
        }
        public static string SaveFile(Window owner, string dir, string name, string kind, string pattern)
        {
            var o = new Microsoft.Win32.SaveFileDialog { Filter = kind + "|" + pattern, FileName = name, InitialDirectory = dir }; return o.ShowDialog(owner) == true ? o.FileName : null;
        }

        public static void OpenMenu(ContextMenu m) => m.IsOpen = true;

        // A left click at a point of a window's content, made inside the app so the person's mouse is never moved; what was
        // clicked, null: nothing there. (A button is pressed as a button: its own Click, the way a person's click ends.)
        // (Press: a button, tick or choice pressed as a person's click presses it)
        public static void Press(ButtonBase b) => typeof(ButtonBase).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(b, null);
        // A menu's line picked: its menu closes; one with lines of its own opens them.
        public static void Pick(MenuItem line)
        {
            if (line.HasItems) { line.IsSubmenuOpen = true; return; } if (line.IsCheckable) line.IsChecked = !line.IsChecked;
            for (DependencyObject up = line; up != null; up = LogicalTreeHelper.GetParent(up)) if (up is ContextMenu m) { m.IsOpen = false; break; }
            line.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        // What the pointer would be on at this place of a thing.
        public static DependencyObject Under(FrameworkElement of, Point at, UIElement within) => within.InputHitTest(of.TranslatePoint(at, within)) as DependencyObject;
        public static string Click(FrameworkElement root, Point at)
        {
            var hit = root.InputHitTest(at); if (hit == null) return null;
            var up = hit as DependencyObject; while (up != null && !(up is ButtonBase)) up = Above(up);
            if (up is ButtonBase b)
            {
                Press(b);
                return "pressed " + (b.Name ?? b.GetType().Name);
            }
            foreach (var ev in new[] { Mouse.MouseDownEvent, Mouse.MouseUpEvent }) hit.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = ev });
            return "clicked " + hit.GetType().Name;
        }
        // What an element is in: drawn things and the pieces of a text alike.
        public static DependencyObject Above(DependencyObject d) => d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

#if CHECKS
        // The self-checks of this system's own parts.
        public static void Regression(Action<string, Action> step) => WindowsChecks.Regression(step);
        public static void Checks(Action<string, Action> step, List<string> log) => WindowsChecks.Run(step, log);
#endif
    }
}
