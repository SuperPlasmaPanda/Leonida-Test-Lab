// The person's desktop on Linux (IDesktop): the freedesktop.org ways that COSMIC, GNOME and KDE share.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class LinuxDesktop(ICards cards) : IDesktop
    {
        public void OpenFolder(string dir) => U.Open(dir);   // (xdg-open: the desktop's own file manager)
        public void OpenText(string file) => U.Open(file);   // (and its own text editor)

        public (int Width, int Height) ScreenSize() { var s = XScreens.Main(); return s == null ? (0, 0) : (s.Width, s.Height); }
        // (SDL under X11: the output's name and its diagonal, rounded, with an inch mark. A game that is asked for "DVI-I-1" alone finds none: nativ64, 21 Dec 2026)
        public string ScreenSdlName(string name) => XScreens.All().FirstOrDefault(s => s.Name == name) is { Mm.Width: > 0 } s ? SdlName(name, s.Mm.Width, s.Mm.Height) : name;
        internal static string SdlName(string name, int widthMm, int heightMm) => name + " " + (int)(Math.Sqrt((double)widthMm * widthMm + (double)heightMm * heightMm) / 25.4 + 0.5) + "\"";
        public string ScreenOfSize(int width, int height) => XScreens.All().Where(s => s.Width == width && s.Height == height).OrderByDescending(s => s.Primary).FirstOrDefault()?.Name;
        public HashSet<(int Width, int Height)> ScreenSizes()
        {
            var main = XScreens.Main(); var sizes = new HashSet<(int, int)>(); if (main == null) return sizes;
            bool mine = false;
            foreach (var line in (Sys.Ask("xrandr", "--current") ?? "").Split('\n'))
            {
                if (Regex.IsMatch(line, @"^\S")) { mine = line.StartsWith(main.Name + " "); continue; }
                var m = Regex.Match(line, @"^\s+(\d+)x(\d+)\s"); if (mine && m.Success) sizes.Add((int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)));
            }
            return sizes;
        }

        public List<string> CardNames() => cards.All().Select(c => c.Name).Distinct().ToList();
        public double? CardMemoryGb(string name) { var mb = cards.All().Where(c => c.Name == name).Select(c => c.VramMb).DefaultIfEmpty(0).Max(); return mb > 0 ? mb / 1024 : null; }

        // The desktop's folder has the person's own language in its name: xdg-user-dirs keeps where it is.
        static string DesktopDir()
        {
            var home = Environment.GetEnvironmentVariable("HOME"); var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"); if (string.IsNullOrEmpty(config)) config = Path.Combine(home, ".config");
            var line = Sys.Lines(Path.Combine(config, "user-dirs.dirs")).Select(l => Regex.Match(l, "^XDG_DESKTOP_DIR=\"(.*)\"")).FirstOrDefault(m => m.Success);
            var dir = line?.Groups[1].Value.Replace("$HOME", home); return string.IsNullOrEmpty(dir) ? Path.Combine(home, "Desktop") : dir;
        }
        public void Shortcut(string name, string program, string arguments, string about)
        {
            Icon(); Entry(Path.Combine(DesktopDir(), name + ".desktop"), name, program, OfFolder(program, arguments), about);
        }
        // (a Lab whose folder is not the program's own is started with that folder named)
        static string OfFolder(string program, string arguments) => Path.GetFullPath(Lab.Root).TrimEnd('/') == Path.GetDirectoryName(program) ? arguments : ("--lab " + U.Quote(Lab.Root) + " " + arguments).Trim();
        // The Lab among the person's programs: a taskbar on Linux knows a window's name and picture only from there. Gone from the
        // menus by itself when the program is (TryExec).
        // guest: a copy that is not the person's own Lab. Without any entry COSMIC shows its default picture for the window.
        internal static void InMenu(string program, bool guest)
        {
            Icon(); var file = Path.Combine(Data(), "applications", Name + ".desktop"); if (guest && Taken(File.Exists(file) ? File.ReadAllLines(file) : null, program, File.Exists)) return;
            Entry(file, "Leonida Test Lab", program, OfFolder(program, ""), "Plays and measures builds", guest, true);
        }
        // The desktop's services know a program by an entry whose name has a dot in it: a second one, in no menu.
        internal static void ForPortals(string program) { try { Icon(); Entry(Path.Combine(Data(), "applications", PortalShortcut.AppId + ".desktop"), "Leonida Test Lab", program, "", "Plays and measures builds", true); } catch (Exception ex) { Runner.Event("overlay: the Test Lab's entry for the desktop's services could not be written: " + ex.Message); } }
        // Does the entry belong to another Lab that is still there? (one whose program is gone is free: desktops skip it)
        internal static bool Taken(string[] entry, string program, Func<string, bool> there) { var p = entry?.FirstOrDefault(l => l.StartsWith("TryExec="))?.Substring(8).Replace("\\\\", "\\"); return p != null && p != program && there(p); }
        const string Name = "leonida-test-lab";
        static string Data() { var d = Environment.GetEnvironmentVariable("XDG_DATA_HOME"); return string.IsNullOrEmpty(d) ? Path.Combine(Environment.GetEnvironmentVariable("HOME"), ".local/share") : d; }
        static void Entry(string file, string name, string program, string arguments, string about, bool hidden = false, bool window = false)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string plain(string s) => s.Replace("\\", "\\\\").Replace("\n", " ");
            var text = $"[Desktop Entry]\nType=Application\nName={plain(name)}\nComment={plain(about)}\nExec={plain(("\"" + program + "\" " + arguments).Trim().Replace("%", "%%"))}\nTryExec={plain(program)}\nPath={plain(Path.GetDirectoryName(program))}\nIcon={Name}\n{(window || arguments == "" ? "StartupWMClass=" + Name + "\n" : "")}Terminal=false\n{(hidden ? "NoDisplay=true\n" : "")}";
            if (File.Exists(file) && File.ReadAllText(file) == text) return;
            File.WriteAllText(file, text);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.OtherRead);   // (desktops only start one that may be run)
        }
        // The program's own icon (ltl.ico: a PNG for each size), where desktops look for one by name.
        static void Icon()
        {
            using var s = System.Reflection.Assembly.GetEntryAssembly()?.GetManifestResourceStream("Ltl.ltl.ico"); if (s == null) return;   // (the command line has none)
            var ico = new byte[s.Length]; s.ReadExactly(ico);
            foreach (var (size, png) in Pictures(ico))
            {
                var file = Path.Combine(Data(), $"icons/hicolor/{size}x{size}/apps", Name + ".png"); if (File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(png)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file, png);
            }
        }
        internal static IEnumerable<(int Size, byte[] Png)> Pictures(byte[] ico)
        {
            for (int i = 0, n = BitConverter.ToUInt16(ico, 4); i < n; i++)
            {
                int e = 6 + 16 * i, size = ico[e] == 0 ? 256 : ico[e], len = BitConverter.ToInt32(ico, e + 8), at = BitConverter.ToInt32(ico, e + 12);
                if (new[] { 16, 24, 32, 48, 64, 128, 256 }.Contains(size) && ico[at] == 0x89 && ico[at + 1] == 'P') yield return (size, ico.AsSpan(at, len).ToArray());
            }
        }
        // Does the person want things to move? Asked of the desktop's portal: its reduced motion (Portal 1.21 and later), else the
        // older switch that GNOME, COSMIC and others keep. A desktop that knows neither: yes, as Windows by default.
        public static bool Motion() => Motion(Portal("org.freedesktop.appearance reduced-motion"), Portal("org.gnome.desktop.interface enable-animations"));
        internal static bool Motion(string reduced, string animations) => reduced.StartsWith("v u ") ? reduced != "v u 1" : animations != "v b false";
        static string Portal(string setting) => Sys.Ask("busctl", "--user call org.freedesktop.portal.Desktop /org/freedesktop/portal/desktop org.freedesktop.portal.Settings ReadOne ss " + setting, 2000)?.Trim() ?? "";
        // (the sound theme's own "done": libcanberra's player where it is there, else PipeWire's with the same file)
        public void DoneSound()
        {
            var ogg = "/usr/share/sounds/freedesktop/stereo/complete.oga";
            foreach (var (tool, args) in new[] { ("canberra-gtk-play", "-i complete"), ("pw-play", ogg), ("paplay", ogg) })
                if (Sys.Program(tool) != null) { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tool, args) { UseShellExecute = false })?.Dispose(); return; }
            throw LinuxPlatform.Not("a sound when a test is done (no player found)");
        }
    }
}
