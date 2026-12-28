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
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return o.Distinct().ToList();
        }
        // (the display driver's registry entry)
        public double? CardMemoryGb(string name)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    foreach (var sk in k.GetSubKeyNames()) { try { using (var s = k.OpenSubKey(sk)) { if (s?.GetValue("DriverDesc") as string != name) continue; var m = CardFacts.Bytes(s.GetValue("HardwareInformation.qwMemorySize")) ?? CardFacts.Bytes(s.GetValue("HardwareInformation.MemorySize")); if (m > 0) return m.Value / (1L << 30); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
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

        public string BinRefuses(string dir, long bytes) => RecycleBin.Refuses(dir, bytes);
        public string ToBin(string dir) => RecycleBin.Take(dir, out _);

        // (Downloads has no name in .NET: FOLDERID_Downloads and FOLDERID_PublicDownloads, wherever the person moved it. 0x4000: also told when the folder is not there now, KF_FLAG_DONT_VERIFY)
        [DllImport("shell32.dll", ExactSpelling = true)] static extern int SHGetKnownFolderPath([In] ref Guid folder, uint flags, IntPtr user, out IntPtr path);
        static string Known(string id) { var g = new Guid(id); int hr = SHGetKnownFolderPath(ref g, 0x4000, IntPtr.Zero, out var p); try { return hr == 0 ? Marshal.PtrToStringUni(p) : ""; } finally { Marshal.FreeCoTaskMem(p); } }
        public List<(string Dir, string Name)> PersonFolders()
        {
            string at(Environment.SpecialFolder f) => Environment.GetFolderPath(f, Environment.SpecialFolderOption.DoNotVerify);
            return new[]
            {
                (Known("374DE290-123F-4565-9164-39C4925E467B"), "your Downloads folder"), (Known("3D644C9B-1FB8-4F30-9B45-F670235F79C0"), "the public Downloads folder"),
                (at(Environment.SpecialFolder.DesktopDirectory), "your desktop"), (at(Environment.SpecialFolder.CommonDesktopDirectory), "the public desktop"), (at(Environment.SpecialFolder.MyDocuments), "your Documents folder"),
                (at(Environment.SpecialFolder.UserProfile), "your user folder"), (at(Environment.SpecialFolder.MyPictures), "your Pictures folder"), (at(Environment.SpecialFolder.MyMusic), "your Music folder"), (at(Environment.SpecialFolder.MyVideos), "your Videos folder"),
                (at(Environment.SpecialFolder.ProgramFiles), "the Program Files folder"), (at(Environment.SpecialFolder.ProgramFilesX86), "the Program Files (x86) folder")
            }.Where(f => !string.IsNullOrEmpty(f.Item1)).ToList();
        }
    }
}
