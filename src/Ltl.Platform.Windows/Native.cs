using System.Runtime.InteropServices;
using System.Security.Principal;
namespace Ltl
{
    public static class Native
    {
        [DllImport("shell32.dll")] static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string id);
        // The Test Lab's own app ID: every window of it is one taskbar button.
        public const string AppId = "LeonidaTestLab.App";
        public static void SetAppId() => SetCurrentProcessExplicitAppUserModelID(AppId);

        // An app with an app ID of its own and no Start menu shortcut must tell Windows on its windows what that app ID is:
        // its name, its icon and the command that starts it (Microsoft's "Application User Model IDs" page). Without them
        // the taskbar has a window icon but no icon for the app itself, and when it shows the app's (as it can after one of
        // the Lab's windows closes) the button is a blank grey square. Pinning uses them too.
        [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(System.IntPtr hwnd, ref System.Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore { void GetCount(out uint n); void GetAt(uint i, out PropKey k); void GetValue(ref PropKey k, out PropVar v); void SetValue(ref PropKey k, ref PropVar v); void Commit(); }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PropKey { public System.Guid Fmt; public uint Pid; }
        [StructLayout(LayoutKind.Explicit)] struct PropVar { [FieldOffset(0)] public ushort Vt; [FieldOffset(8)] public System.IntPtr Ptr; [FieldOffset(16)] System.IntPtr pad; }   // (PROPVARIANT: 24 bytes)
        static readonly System.Guid AppModelKeys = new System.Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");   // (PKEY_AppUserModel_*)
        public static void TagWindow(System.IntPtr hwnd)
        {
            if (hwnd == System.IntPtr.Zero) return;
            var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return;
            try
            {
                // (the relaunch command, icon and name first, then the ID: Windows reads them when the ID is set)
                foreach (var (pid, value) in new[] { (2u, "\"" + exe + "\""), (3u, exe + ",0"), (4u, "Leonida Test Lab"), (5u, AppId) })
                {
                    var k = new PropKey { Fmt = AppModelKeys, Pid = pid }; var v = new PropVar { Vt = 31, Ptr = Marshal.StringToCoTaskMemUni(value) };   // (VT_LPWSTR)
                    try { store.SetValue(ref k, ref v); } finally { Marshal.FreeCoTaskMem(v.Ptr); }
                }
                store.Commit();
            }
            finally { Marshal.ReleaseComObject(store); }
        }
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
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] static extern System.IntPtr GetStdHandle(int n);
        public static void ToConsole()
        {
            // Started from a console without its output being read by a program: write to that console.
            var h = GetStdHandle(-11); if (h == System.IntPtr.Zero || h == new System.IntPtr(-1)) AttachConsole(-1);
        }
    }
}
