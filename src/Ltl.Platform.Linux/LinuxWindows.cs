// The game's window on Linux, by whichever way the game draws in it: X11 (X11Windows.cs) or Wayland (WaylandWindows.cs).
// The Lab's frame timer in the game says which (FrameRing.Surface); before it has said so, X11 is asked first.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace Ltl
{
    sealed class LinuxWindows : IGameWindows
    {
        readonly X11Windows x11 = new X11Windows(); (IntPtr window, uint pid) game;
        static WaylandWindows Desktop => WaylandWindows.Desktop();
        static WaylandWindows.Window OnWayland(IntPtr w) => w == IntPtr.Zero ? null : Desktop?.Of(w);

        public IntPtr Largest(uint pid)
        {
            var s = FrameRing.SurfaceOf((int)pid); var w = s?.Kind == FrameRing.Wayland || !X11Windows.Here ? IntPtr.Zero : x11.Largest(pid);
            if (w == IntPtr.Zero && s?.Kind != FrameRing.X11) w = Desktop?.OfGame(LinuxProcesses.NameOf((int)pid), LinuxProcesses.Started((int)pid), s?.Width ?? 0, s?.Height ?? 0)?.Handle ?? IntPtr.Zero;
            if (w != IntPtr.Zero) game = (w, pid); return w;
        }
        // A window's place in X11's pixels, whichever way it draws. null: not told.
        public WindowPlace PlaceOf(IntPtr w, List<XScreen> screens)
        {
            var o = OnWayland(w); if (o == null) return x11.PlaceOf(w); var s = Desktop.ScreenOf(o); if (s == null || s.Width == 0) return null;
            var screen = screens.FirstOrDefault(x => x.Name == s.Name); if (screen == null) return null; double by = (double)screen.Width / s.Width;   // (the desktop counts in its own points)
            return new WindowPlace { X = screen.X + o.X * by, Y = screen.Y + o.Y * by, Width = o.Width * by, Height = o.Height * by, Minimized = o.Minimized };
        }
        // (an X11 window is told by its X11 number; the desktop's own list has it too)
        public IntPtr Front() { var w = X11Windows.Here ? x11.Front() : IntPtr.Zero; return w != IntPtr.Zero ? w : Desktop?.Front()?.Handle ?? IntPtr.Zero; }
        // (for a Wayland window only the game's own program is known: 0 for every other one)
        public uint FrontProcess() { var w = X11Windows.Here ? x11.Front() : IntPtr.Zero; if (w != IntPtr.Zero) return x11.ProcessOf(w); w = Desktop?.Front()?.Handle ?? IntPtr.Zero; return w != IntPtr.Zero && w == game.window ? game.pid : 0; }
        public int Height(IntPtr w) => w == IntPtr.Zero ? 0 : (int)(PlaceOf(w, XScreens.All())?.Height ?? 0);
        public bool Exists(IntPtr w) => w != IntPtr.Zero && (OnWayland(w) != null || X11Windows.Here && x11.Exists(w));
        // (a Wayland game can only be asked by the desktop itself, which tells no other program: there a dead game is ended by the rule for one that does nothing for 5 minutes)
        public bool NotAnswering(IntPtr w) => w != IntPtr.Zero && OnWayland(w) == null && X11Windows.Here && x11.NotAnswering(w);
        public string Caption(IntPtr w) => OnWayland(w)?.Title ?? (w != IntPtr.Zero && X11Windows.Here ? x11.Caption(w) : "");
        // COSMIC does not follow X11's own wish for it, but has every X11 window in its list too, by title and program. Two windows can
        // share both (the same build open twice): each is tried, the one of the right size first, until X11 says that this one is in front.
        public void GiveFocus(IntPtr w)
        {
            if (w == IntPtr.Zero) return;
            if (OnWayland(w) is { } own) { Desktop.BringForward(own); return; }
            var listed = InDesktopList(w); if (listed.Count == 0) { x11.GiveFocus(w); return; }
            foreach (var o in listed)
            {
                Desktop.BringForward(o); if (listed.Count == 1) return;
                for (int i = 0; i < 12 && x11.Front() != w; i++) System.Threading.Thread.Sleep(25);
                if (x11.Front() == w) return;
            }
        }
        List<WaylandWindows.Window> InDesktopList(IntPtr w)
        {
            var d = Desktop; if (d == null || d.Missing().Count > 0 || !X11Windows.Here || !x11.Exists(w)) return new List<WaylandWindows.Window>();
            string title = x11.Caption(w), program = x11.ProgramOf(w); var p = x11.PlaceOf(w);
            return d.All().Where(x => x.Title == title && string.Equals(x.Program, program, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => p != null && Math.Abs(x.Width - p.Width) < 2 && Math.Abs(x.Height - p.Height) < 2).ToList();
        }
        // (Wayland has no such wish: there a game's window can be covered. Its picture and its frame times do not need it on top)
        public void KeepOnTop(IntPtr w, IntPtr under) { if (w != IntPtr.Zero && OnWayland(w) == null) x11.KeepOnTop(w, under); }
        public bool Over(IntPtr other, IntPtr game)
        {
            if (other == IntPtr.Zero || other == game || game == IntPtr.Zero) return false; var screens = XScreens.All(); var a = PlaceOf(other, screens); var b = PlaceOf(game, screens); if (a == null || b == null || a.Minimized) return false;
            double w = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X), h = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y); return w > 8 && h > 8;
        }
        public string ShownOn(IntPtr w)
        {
            var screens = XScreens.All(); var p = w == IntPtr.Zero ? null : PlaceOf(w, screens); if (p == null) return null; double x = p.X + p.Width / 2, y = p.Y + p.Height / 2;
            var s = screens.FirstOrDefault(z => x >= z.X && x < z.X + z.Width && y >= z.Y && y < z.Y + z.Height); if (s == null) return null;
            string card = null; try { foreach (var d in Directory.GetDirectories("/sys/class/drm", "card*-" + s.Name)) if (File.ReadAllText(d + "/status").Trim() == "connected") card = File.ReadAllText(d + "/device/device/vendor").Trim(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            card = card == "0x10de" ? "NVIDIA" : card == "0x1002" ? "AMD" : card == "0x8086" ? "Intel" : null;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}, {1}x{2} at {3:0} Hz{4}; the game's window is {5:0}x{6:0} there", s.Name, s.Width, s.Height, s.Hz, card == null ? "" : ", plugged into the " + card + " card", p.Width, p.Height);
        }
        public void PressEnter(IntPtr w) => PressKey(w, 0x0D, 0x1C);
        public void PressKey(IntPtr w, int key, int scan) { var o = OnWayland(w); if (o != null) Desktop.Press(o, key); else x11.PressKey(w, key, scan); }

        // The desktop's own clock of it covers every window; without one, X11's (the game's windows only).
        uint lastInput;
        // COSMIC does not tell the system that it is locked (LockedHint stays "no"): its lock screen (cosmic-greeter) keeps a file in the
        // person's runtime folder for as long as it is up. Other desktops set LockedHint. A screen without Wayland of its own is not locked by it.
        public bool Locked()
        {
            if (Desktop == null) return false;
            var folder = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"); var session = Environment.GetEnvironmentVariable("XDG_SESSION_ID");
            if (!string.IsNullOrEmpty(folder) && System.IO.Directory.Exists(folder) && System.IO.Directory.GetFiles(folder, $"cosmic-greeter-{(string.IsNullOrEmpty(session) ? "*" : session)}.lock").Length > 0) return true;
            return (Sys.Ask("loginctl", $"show-session {(string.IsNullOrEmpty(session) ? "auto" : session)} -p LockedHint --value") ?? "").Trim() == "yes";
        }
        public uint LastInputTick()
        {
            var t = Desktop?.LastInput() ?? x11.LastInputTick(); if (unchecked(t - WaylandWindows.LabInput + 400) > 800 || WaylandWindows.LabInput == 0) lastInput = t; return lastInput;   // (the Lab's own key presses are not a person's)
        }

        // When a person last touched the PC at all: by the desktop's notices (KDE, COSMIC, where they tell of input alone), GNOME's own clock, or
        // that of an X11 desktop. Elsewhere nobody says, and work for when the person is away isn't offered (Away.cs).
        internal static bool OnX11 => X11Windows.Here && WaylandWire.SocketFile() == null; uint touched;
        public bool TellsTouch() { try { return Desktop?.TellsTouch == true || GnomeIdle.Ms() != null || OnX11 && x11.IdleMs() != null; } catch (Exception e) when (e is IOException || e is TimeoutException || e is InvalidOperationException) { Diagnostics.Skipped(e); return false; } }
        public uint LastTouch()
        {
            if (Desktop?.TellsTouch == true) return LastInputTick(); var idle = GnomeIdle.Ms() ?? (OnX11 ? x11.IdleMs() : null); if (idle == null) return 0;   // (0: not told)
            var t = unchecked((uint)Environment.TickCount64 - idle.Value); if (touched == 0 || unchecked(t - touched + 300) > 600) touched = t; return touched;   // (the same touch, told a few milliseconds apart)
        }
        public string InUse()
        {
            // (no sound: a program that keeps the PC awake while it works, as the Claude app does for an agent. Its own tests would wait for it)
            if ((Desktop?.KeptOn() == true || GnomeIdle.KeptOn()) && LinuxSound.Heard() != false) return "a program keeps the screen on, as a film or a call does";
            return Desktop?.All().Any(x => x.Fullscreen && !x.Minimized) == true || X11Windows.Here && x11.AnyFullScreen() ? "a program fills a whole screen" : null;
        }

        // The system is asked not to sleep or blank the screen for the next minutes, and asked again while a test goes on.
        // (StayOn is what the desktops follow; a key press wakes a COSMIC screen that is off before a test)
        Process awake; long awakeUntil, wokenUntil;
        public void KeepAwake(bool wake = true)
        {
            bool now = Environment.TickCount64 >= awakeUntil; if (now) { awakeUntil = Environment.TickCount64 + 60000; StayOn.Ask(); WaylandWindows.NoteScreens = true; }
            // (its own minute: a test asks for no sleep long before it needs the screen, and the game then opened on a dark one)
            wake = wake && Environment.TickCount64 >= wokenUntil; if (wake) wokenUntil = Environment.TickCount64 + 60000;
            try { if (wake && Desktop?.WakeAfter(30000) == true) System.Threading.Thread.Sleep(1500); else _ = Desktop; } catch (Exception e) when (e is IOException || e is TimeoutException) { }   // (until its screens are on)
            if (!now) return;
            var tool = Sys.Program("systemd-inhibit") ?? Sys.Program("elogind-inhibit"); if (tool == null) { _ = LinuxPlatform.Not("keeping the PC awake during a test (no systemd-inhibit)"); return; }   // (said once; no reason to give up a test)
            var before = awake; awake = Process.Start(new ProcessStartInfo(tool, "--what=idle:sleep --who=\"Leonida Test Lab\" --why=\"a game is being tested\" sleep 90") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });   // (its own output: it would keep the Lab's open for 90 s)
            before?.Dispose();   // (the earlier one ends by itself)
        }
        public void LetSleep() { StayOn.LetGo(); WaylandWindows.NoteScreens = false; awakeUntil = wokenUntil = 0; var a = awake; awake = null; if (a != null) { try { if (!a.HasExited) a.Kill(true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } a.Dispose(); } }
        // COSMIC opens every window on the screen in use, and does not read the place it asks for: the Lab's goes back to the
        // screen where the person last had it. A place on a screen that is gone is left to the desktop. Never another window's.
        public void BackTo(IntPtr w, int x, int y)
        {
            var to = ScreenAt(XScreens.All(), x, y); if (to == null) return;
            for (int i = 0; i < 20; i++)
            {
                System.Threading.Thread.Sleep(150); if (!x11.Exists(w)) return; var o = InDesktopList(w); if (o.Count > 1) return;
                if (o.Count == 0 || Desktop.ScreenOf(o[0])?.Name is not { } on) continue;
                if (on != to) Desktop.MoveTo(o[0], to); return;
            }
        }
        // (a hand's breadth into the title bar, as the Lab asks before it uses the place)
        internal static string ScreenAt(List<XScreen> all, int x, int y) => all.FirstOrDefault(s => x + 60 >= s.X && x + 60 < s.X + s.Width && y + 20 >= s.Y && y + 20 < s.Y + s.Height)?.Name;
        // COSMIC opens a full-screen window on the screen in use (where the Lab is), whichever screen the game asked for.
        public void FillScreen(uint pid, string screen)
        {
            for (int i = 0, seen = 0; i < 240 && Os.Processes.Alive((int)pid); i++)
            {
                System.Threading.Thread.Sleep(250); var w = Largest(pid); if (w == IntPtr.Zero || ++seen < 4) continue;   // (a second for it to become full screen)
                if ((ShownOn(w) ?? "").StartsWith(screen + ",")) return;
                var o = OnWayland(w) ?? InDesktopList(w).FirstOrDefault(); if (o == null || !o.Fullscreen) { if (seen > 40) return; continue; }   // (a window of its own size is the person's choice)
                if (!Desktop.FillScreen(o, screen)) return; System.Threading.Thread.Sleep(2000); if (seen > 12) return;
            }
        }
        public int PrimaryHz() => (int)Math.Round(XScreens.Main()?.Hz ?? 0);
        public int[] AllHz() => XScreens.All().Select(s => (int)Math.Round(s.Hz)).ToArray();

        public void SaveShot(int pid, string path, Action<Action> withoutOverlay, Action<string> say, Action<string> error)
        {
            // (out of the game's own next frame. Asking the desktop for a window's picture makes the game wait: 60 to 180 ms in nativ64)
            using (var own = FrameRing.TakePicture(pid, 1000, out _)) if (own != null) { using (var data = own.Encode(SKEncodedImageFormat.Jpeg, 75)) File.WriteAllBytes(path, data.ToArray()); return; }
            string why; var w = Largest((uint)pid); var o = OnWayland(w);
            if (w == IntPtr.Zero) why = "the game has no window";
            else if (o == null) why = x11.Save(w, path);
            else using (var b = Desktop.Picture(o, out why)) if (b != null) using (var data = b.Encode(SKEncodedImageFormat.Jpeg, 75)) File.WriteAllBytes(path, data.ToArray());
            if (why != null) error($"screenshot {Path.GetFileName(path)}: {why}");
        }
        // (out of the game's next frame, as above; no other way, for the desktop's makes the game wait)
        public Action KeepPicture(int pid, string png, System.Drawing.Size drawn, Func<int> moment, out string why)
        {
            var own = FrameRing.TakePicture(pid, Math.Max(0, moment()), out why); if (own == null) return null;
            return () => { using (own) using (var data = own.Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(png, data.ToArray()); };
        }
        public double PictureDelay => 0;
    }
}
