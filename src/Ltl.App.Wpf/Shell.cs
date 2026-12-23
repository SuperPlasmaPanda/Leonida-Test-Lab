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
        public static Point OnScreen(FrameworkElement e, Point at) => e.PointToScreen(at);   // (in the screen's pixels)
        // The menus and drop-downs that are open: each is a window of its own to Windows, and none of the application's.
        public static IEnumerable<DependencyObject> OpenMenus() => PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).Where(v => v != null && !(v is Window) && VisualTreeHelper.GetParent(v) == null && v.GetType().Name == "PopupRoot").ToList();
        public static void Tag(Window w) => Native.TagWindow(new WindowInteropHelper(w).Handle);
        public const string FlashWords = "Blink the taskbar button";
        public static void Flash(Window w) => Native.Flash(new WindowInteropHelper(w).Handle);
        public const string RestartWith = "--wait";   // (what a window that restarts itself starts the program with)
        public static Version VersionOf(string exe) => LabExe.VersionOf(exe);
        public static void TipsCloseAfter(int ms)
        {
            foreach (var t in new[] { typeof(FrameworkElement), typeof(FrameworkContentElement) }) ToolTipService.ShowDurationProperty.OverrideMetadata(t, new FrameworkPropertyMetadata(ms));
        }

        // How far past the screen's work area Windows put the maximized window, in the window's own units (measured, not assumed).
        public static double PastScreen(Window win)
        {
            try
            {
                var hwnd = new WindowInteropHelper(win).Handle; if (hwnd == IntPtr.Zero || !FrameApi.GetWindowRect(hwnd, out var r)) return 7;
                var mi = new FrameApi.MONITORINFO { cbSize = Marshal.SizeOf(typeof(FrameApi.MONITORINFO)) };
                if (!FrameApi.GetMonitorInfo(FrameApi.MonitorFromWindow(hwnd, 2), ref mi)) return 7;
                double scale = VisualTreeHelper.GetDpi(win).DpiScaleX; return Math.Max(0, (mi.rcWork.Left - r.Left) / scale);
            }
            catch { return 7; }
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

        // The self-checks of this system's own parts.
        public static void Regression(Action<string, Action> step) => WindowsChecks.Regression(step);
        public static void Checks(Action<string, Action> step, List<string> log) => WindowsChecks.Run(step, log);
    }
}
