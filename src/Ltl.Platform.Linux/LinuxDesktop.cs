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
            foreach (var line in XScreens.Said())
            {
                if (Regex.IsMatch(line, @"^\S")) { mine = line.StartsWith(main.Name + " "); continue; }
                var m = Regex.Match(line, @"^\s+(\d+)x(\d+)\s"); if (mine && m.Success) sizes.Add((int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)));
            }
            return sizes;
        }

        public List<string> CardNames() => cards.All().Select(c => c.Name).Distinct().ToList();
        public double? CardMemoryGb(string name) { var mb = cards.All().Where(c => c.Name == name).Select(c => c.VramMb).DefaultIfEmpty(0).Max(); return mb > 0 ? mb / 1024 : null; }

        // (the wastebasket says itself whether it takes a folder: it never deletes one it can't keep)
        public string BinRefuses(string dir, long bytes) => null;
        // (gio is part of GLib, which every desktop has; it says itself why it could not)
        public string ToBin(string dir)
        {
            var psi = new System.Diagnostics.ProcessStartInfo("gio") { UseShellExecute = false, RedirectStandardError = true }; foreach (var a in new[] { "trash", "--", dir }) psi.ArgumentList.Add(a);
            System.Diagnostics.Process p; try { p = System.Diagnostics.Process.Start(psi); } catch (System.ComponentModel.Win32Exception) { return "this PC has no program for the wastebasket (gio)"; }
            using (p) { var said = p.StandardError.ReadToEnd(); p.WaitForExit(); return p.ExitCode == 0 ? null : "the wastebasket does not take it (" + Regex.Replace(said.Trim(), @"^gio: \S+: ", "") + ")"; }
        }

        // Where a person keeps everything: the home folder, the folders xdg-user-dirs keeps the places of (their names are in the
        // person's own language, and they may be on another disk), and the top of each plugged-in or added drive.
        static string Home() => Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } h ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public List<(string Dir, string Name)> PersonFolders()
        {
            var home = Home(); var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"); if (string.IsNullOrEmpty(config)) config = Path.Combine(home, ".config");
            return PersonFolders(home, Sys.Lines(Path.Combine(config, "user-dirs.dirs")), DriveInfo.GetDrives().Select(d => d.Name));
        }
        internal static List<(string Dir, string Name)> PersonFolders(string home, IEnumerable<string> userDirs, IEnumerable<string> mounts)
        {
            var words = new Dictionary<string, string> { ["DESKTOP"] = "your desktop", ["DOWNLOAD"] = "your Downloads folder", ["DOCUMENTS"] = "your Documents folder", ["PICTURES"] = "your Pictures folder", ["MUSIC"] = "your Music folder", ["VIDEOS"] = "your Videos folder", ["PUBLICSHARE"] = "your public folder", ["TEMPLATES"] = "your Templates folder" };
            var told = userDirs.Select(l => Regex.Match(l, "^XDG_([A-Z]+)_DIR=\"(.*)\"")).Where(m => m.Success && words.ContainsKey(m.Groups[1].Value)).GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.Last().Groups[2].Value.Replace("$HOME", home));
            var all = new List<(string, string)> { (home, "your home folder"), ("/home", "the folder of everyone's home folders"), ("/tmp", "the system's folder for temporary files") };
            foreach (var (key, name) in new[] { ("DESKTOP", "Desktop"), ("DOWNLOAD", "Downloads"), ("DOCUMENTS", "Documents") }) if (!told.ContainsKey(key)) told[key] = Path.Combine(home, name);   // (no xdg-user-dirs here: the names desktops use then)
            all.AddRange(told.Where(t => t.Value.StartsWith("/")).Select(t => (t.Value, words[t.Key])));
            all.AddRange(mounts.Where(m => Regex.IsMatch(m, "^/(media|mnt|run/media)/.")).Select(m => (m, "the top of the drive " + m)));
            return all;
        }

        // The desktop's folder has the person's own language in its name: xdg-user-dirs keeps where it is.
        static string DesktopDir()
        {
            var home = Home(); var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"); if (string.IsNullOrEmpty(config)) config = Path.Combine(home, ".config");
            var line = Sys.Lines(Path.Combine(config, "user-dirs.dirs")).Select(l => Regex.Match(l, "^XDG_DESKTOP_DIR=\"(.*)\"")).FirstOrDefault(m => m.Success);
            var dir = line?.Groups[1].Value.Replace("$HOME", home); return string.IsNullOrEmpty(dir) ? Path.Combine(home, "Desktop") : dir;
        }
        public void Shortcut(string name, string program, string arguments, string about)
        {
            Lab.Set(KeepMenu, "1"); Icon(); Entry(Path.Combine(DesktopDir(), name + ".desktop"), name, program, OfFolder(program, arguments), about);
        }
        // (a Lab whose folder is not the program's own is started with that folder named)
        static string OfFolder(string program, string arguments) => Path.GetFullPath(Lab.Root).TrimEnd('/') == Path.GetDirectoryName(program) ? arguments : ("--lab " + U.Quote(Lab.Root) + " " + arguments).Trim();
        // The Lab among the person's programs: a taskbar on Linux knows a window's name and picture only from there. Gone from the
        // menus by itself when the program is (TryExec).
        // guest: a copy that is not the person's own Lab. Without any entry COSMIC shows its default picture for the window.
        // An entry of another Lab that is still there stays: this one's window has the same name and picture, and closing it would take the other's entry away.
        internal static void InMenu(string program, bool guest)
        {
            Icon(); var file = Path.Combine(Data(), "applications", Name + ".desktop"); if (Taken(File.Exists(file) ? File.ReadAllLines(file) : null, program, File.Exists)) return;
            Entry(file, "Leonida Test Lab", program, OfFolder(program, ""), "Plays and measures builds", guest, true);
        }
        // The Lab closes: its entries and pictures go again, so that nothing of it stays outside its folder. A person who asked for a
        // shortcut keeps them (its picture is one of them); an entry that is another Lab's stays.
        const string KeepMenu = "LinuxMenuEntry";
        internal static void OutOfMenu(string program)
        {
            if (Lab.Get(KeepMenu, "0") == "1") return;
            foreach (var n in new[] { Name, PortalShortcut.AppId }) { var f = Path.Combine(Data(), "applications", n + ".desktop"); if (File.Exists(f) && Program(File.ReadAllLines(f)) == program) File.Delete(f); }
            if (File.Exists(Path.Combine(Data(), "applications", Name + ".desktop"))) return;
            foreach (var f in Sizes.Select(IconFile).Where(File.Exists)) File.Delete(f);
        }
        static readonly int[] Sizes = { 16, 24, 32, 48, 64, 128, 256 };
        static string IconFile(int size) => Path.Combine(Data(), $"icons/hicolor/{size}x{size}/apps", Name + ".png");
        // The desktop's services know a program by an entry whose name has a dot in it: a second one, in no menu.
        internal static void ForPortals(string program) { try { Icon(); Entry(Path.Combine(Data(), "applications", PortalShortcut.AppId + ".desktop"), "Leonida Test Lab", program, "", "Plays and measures builds", true); } catch (Exception ex) { Runner.Event("overlay: the Test Lab's entry for the desktop's services could not be written: " + ex.Message); } }
        // Does the entry belong to another Lab that is still there? (one whose program is gone is free: desktops skip it)
        internal static bool Taken(string[] entry, string program, Func<string, bool> there) { var p = Program(entry); return p != null && p != program && there(p); }
        static string Program(string[] entry) => entry?.FirstOrDefault(l => l.StartsWith("TryExec="))?.Substring(8).Replace("\\\\", "\\");
        const string Name = "leonida-test-lab";
        static string Data() { var d = Environment.GetEnvironmentVariable("XDG_DATA_HOME"); return string.IsNullOrEmpty(d) ? Path.Combine(Home(), ".local/share") : d; }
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
                var file = IconFile(size); if (File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(png)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file, png);
            }
        }
        internal static IEnumerable<(int Size, byte[] Png)> Pictures(byte[] ico)
        {
            for (int i = 0, n = BitConverter.ToUInt16(ico, 4); i < n; i++)
            {
                int e = 6 + 16 * i, size = ico[e] == 0 ? 256 : ico[e], len = BitConverter.ToInt32(ico, e + 8), at = BitConverter.ToInt32(ico, e + 12);
                if (Sizes.Contains(size) && ico[at] == 0x89 && ico[at + 1] == 'P') yield return (size, ico.AsSpan(at, len).ToArray());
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
