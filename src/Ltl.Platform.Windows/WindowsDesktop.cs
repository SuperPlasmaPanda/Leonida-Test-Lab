// The person's desktop on Windows (IDesktop).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class WindowsDesktop : IDesktop
    {
        public void OpenFolder(string dir) => U.Open("explorer.exe", U.Quote(dir));
        public void OpenText(string file) => U.Open("notepad.exe", U.Quote(file));

        static Screens.DEVMODE Mode() => new Screens.DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(Screens.DEVMODE)) };
        public (int Width, int Height) ScreenSize() { var dm = Mode(); Screens.EnumDisplaySettings(null, -1, ref dm); return (dm.dmPelsWidth, dm.dmPelsHeight); }
        public string ScreenSdlName(string name) => name;
        public string ScreenOfSize(int width, int height) => null;   // (asked for Linux build packs only: exact_screen)
        public HashSet<(int Width, int Height)> ScreenSizes()
        {
            var dm = Mode(); var sizes = new HashSet<(int, int)>();
            for (int i = 0; Screens.EnumDisplaySettings(null, i, ref dm); i++) sizes.Add((dm.dmPelsWidth, dm.dmPelsHeight));
            return sizes;
        }

        // (not Microsoft's basic cards or remote ones)
        public List<string> CardNames()
        {
            var o = new List<string>();
            try { using (var s = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_VideoController")) foreach (System.Management.ManagementObject m in s.Get()) { var n = Convert.ToString(m["Name"]); if (n != "" && !Regex.IsMatch(n, "Basic|Virtual|Parsec|Remote|Meta|Software", RegexOptions.IgnoreCase)) o.Add(n); } }
            catch { }
            return o.Distinct().ToList();
        }
        // (the display driver's registry entry)
        public double? CardMemoryGb(string name)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    foreach (var sk in k.GetSubKeyNames()) { try { using (var s = k.OpenSubKey(sk)) { if (s?.GetValue("DriverDesc") as string != name) continue; var m = CardFacts.Bytes(s.GetValue("HardwareInformation.qwMemorySize")) ?? CardFacts.Bytes(s.GetValue("HardwareInformation.MemorySize")); if (m > 0) return m.Value / (1L << 30); } } catch { } }
            }
            catch { }
            return null;
        }

        public void Shortcut(string name, string program, string arguments, string about)
        {
            var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + ".lnk");
            var shellType = Type.GetTypeFromProgID("WScript.Shell"); var shell = Activator.CreateInstance(shellType);
            var sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            var st = sc.GetType();
            foreach (var (what, value) in new[] { ("TargetPath", program), ("Arguments", arguments), ("WorkingDirectory", Path.GetDirectoryName(program)), ("Description", about) })
                st.InvokeMember(what, BindingFlags.SetProperty, null, sc, new object[] { value });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }
        public void DoneSound() => System.Media.SystemSounds.Asterisk.Play();
    }
}
