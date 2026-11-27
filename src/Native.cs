using System.Runtime.InteropServices;
using System.Security.Principal;
namespace Ltl
{
    public static class Native
    {
        [DllImport("shell32.dll")] public static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string id);
        [StructLayout(LayoutKind.Sequential)] struct FLASHWINFO { public uint cbSize; public System.IntPtr hwnd; public uint dwFlags, uCount, dwTimeout; }
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO f);
        // The taskbar button blinks until the window is looked at.
        public static void Flash(System.IntPtr h) { var f = new FLASHWINFO { hwnd = h, dwFlags = 3 | 12, uCount = 5 }; f.cbSize = (uint)Marshal.SizeOf(f); FlashWindowEx(ref f); }
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(System.IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(System.IntPtr h, int cmd);
        // A second start: the open window comes to the front instead.
        public static void BringToFront()
        {
            var me = System.Diagnostics.Process.GetCurrentProcess();
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
                if (p.Id != me.Id && p.MainWindowHandle != System.IntPtr.Zero) { ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); }
        }
        public static bool IsAdmin() { try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; } }
    }
}
