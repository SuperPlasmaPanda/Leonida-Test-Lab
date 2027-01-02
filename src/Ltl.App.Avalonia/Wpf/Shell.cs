// What the Lab's windows ask of the desktop itself. (The WPF app has the same calls, answered by Windows, in its own Shell.cs.)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Pointer = Avalonia.Input.Pointer;

namespace Ltl
{
    static class Shell
    {
        // (the taskbar groups and names a Linux window by its class, which Program.cs gives every window)
        // Once at the start. (an open menu takes the keyboard, as on Windows: the arrows, Enter and Escape are its own)
        public static void AppId() { InputElement.FocusableProperty.OverrideDefaultValue<ContextMenu>(true); Avalonia.Controls.Primitives.Popup.IsOpenProperty.Changed.AddClassHandler<Avalonia.Controls.Primitives.Popup>((p, e) => { if (e.GetNewValue<bool>()) popups.Add(p); else popups.Remove(p); }); }
        public static void TellWork(Dispatcher window) { }   // (Avalonia doesn't tell)
        public static Point OnScreen(FrameworkElement e, Point at) { var p = e.PointToScreen(at); return new Point(p.X, p.Y); }   // (in the screen's pixels)
        // The menus and drop-downs that are open: each is a window of its own, and none of the application's.
        static readonly HashSet<Avalonia.Controls.Primitives.Popup> popups = new();
        public static IEnumerable<AvaloniaObject> OpenMenus() => popups.Where(p => p.IsOpen && p.Child is { IsVisible: true }).Select(p => (AvaloniaObject)p.Child).ToList();
        // The taskbar's name and picture for the windows: from the Lab's place among the person's programs. A preview copy, or a program
        // that is only tried on another Lab folder, never takes that place: it adds one that no menu lists, when there is none.
        static bool tagged;
        public static void Tag(Window w)
        {
            var program = Environment.ProcessPath; if (tagged) return;
            tagged = true; LinuxDesktop.InMenu(program, Report.TestCopy || Environment.GetEnvironmentVariable("LTL_PREVIEW") != null || System.IO.Path.GetDirectoryName(program) != Lab.Root.TrimEnd('/'));
        }
        // (the desktop decides which window is in front, and gives it to none that asks by itself)
        public static bool StaysBehind => Environment.GetEnvironmentVariable("LTL_BEHIND") == "1";
        public static void StayBehind(int ms) { }
        public static void Untag() { if (tagged) LinuxDesktop.OutOfMenu(Environment.ProcessPath); }
        public static string FlashWords => CosmicShortcut.Here ? "Show a notification" : "Blink the taskbar button";
        public static void Flash(Window w)
        {
            X11Attention.Ask(w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero); if (!CosmicShortcut.Here || Environment.GetEnvironmentVariable("LTL_PREVIEW") != null) return;
            // (COSMIC shows that wish nowhere: Notice.cs)
            _ = Task.Run(async () => { try { await Notice.Show("Tests done", "The Test Lab has finished its queue.", () => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (w.WindowState == Avalonia.Controls.WindowState.Minimized) w.WindowState = Avalonia.Controls.WindowState.Normal; w.Activate(); })); } catch (Exception ex) { Runner.Event("the desktop took no notification: " + ex.Message); } });
        }
        // What a window that restarts itself starts the program with: the same Lab folder, and to wait until this one is closed.
        public static string RestartWith => "--lab \"" + Lab.Root + "\" --wait";
        // Whether a file is a Test Lab for Linux, and its version, without running it. A Linux program has no version block to read:
        // the build writes one into it (AssemblyMetadata "LabProgram" in the project file: its name, then its value). null: another program.
        public static Version VersionOf(string exe)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return null;
            var all = File.ReadAllBytes(exe); var name = System.Text.Encoding.UTF8.GetBytes("LabProgram");
            for (int at = 0, i; (i = all.AsSpan(at).IndexOf(name)) >= 0; at += i + name.Length)
            {
                int from = at + i + name.Length; var after = System.Text.Encoding.UTF8.GetString(all, from, Math.Min(80, all.Length - from));
                var m = System.Text.RegularExpressions.Regex.Match(after, @"^.leonida-test-lab (\d+(\.\d+){1,3}) linux-x64"); if (m.Success && Version.TryParse(m.Groups[1].Value, out var v)) return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
            }
            return null;
        }
        public static void TipsCloseAfter(int ms) { }   // (WPF's tooltip timer has a fault this works round; Avalonia has no such timer)
        public static void FitWhenMaximized(Window w) { }   // (Windows makes such a window larger than the screen; here it fits)

        // ---------------- files and folders, picked in the desktop's own window ----------------
        static IStorageProvider Picker(Visual owner) => (TopLevel.GetTopLevel(owner) ?? Application.Current.Windows.FirstOrDefault(w => w.IsActive) ?? Application.Current.Windows.FirstOrDefault() ?? Application.Hidden).StorageProvider;
        static async Task<IStorageFolder> Folder(IStorageProvider p, string dir) => dir == null ? null : await p.TryGetFolderFromPathAsync(dir);
        static FilePickerFileType[] Kinds(string kind, string pattern) => new[] { new FilePickerFileType(kind) { Patterns = new[] { pattern } } };
        public static string OpenFile(Window owner, string title, string kind, string pattern)
        {
            var p = Picker(owner); return Waiting.For(p.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = Kinds(kind, pattern) })).FirstOrDefault()?.TryGetLocalPath();
        }
        public static string SaveFile(Window owner, string dir, string name, string kind, string pattern)
        {
            var p = Picker(owner); var from = Waiting.For(Folder(p, dir));
            return Waiting.For(p.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedStartLocation = from, SuggestedFileName = name, FileTypeChoices = Kinds(kind, pattern), DefaultExtension = Path.GetExtension(name).TrimStart('.') }))?.TryGetLocalPath();
        }
        internal static string PickFolder(Window owner, string title, string from)
        {
            var p = Picker(owner); var at = Waiting.For(Folder(p, from));
            return Waiting.For(p.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, SuggestedStartLocation = at })).FirstOrDefault()?.TryGetLocalPath();
        }

        // Avalonia opens a menu that belongs to a control only for that control, and a free one for the control it is put at.
        public static void OpenMenu(ContextMenu m)
        {
            var owner = TopLevel.GetTopLevel(m.PlacementTarget) is { } root ? root.GetSelfAndVisualDescendants().OfType<UIElement>().FirstOrDefault(c => ReferenceEquals(c.ContextMenu, m)) : null;
            // (a free one looks as the application's menus do, whatever the window it is put in says for its own: as on Windows)
            if (owner == null) foreach (var part in new[] { typeof(ContextMenu), typeof(MenuItem), typeof(Separator) }) if (Application.Current.Resources.TryGetResource(part, null, out var look)) m.Resources[part] = look;
            // (a free one is opened on the window, at the place of its button: Avalonia closes a menu when what it was opened on goes, and
            // the pages make their buttons again while a menu is open; on Windows it stays)
            if (owner == null && m.PlacementTarget is { } at && TopLevel.GetTopLevel(at) is { Content: Avalonia.Controls.Control page } && at.TransformToVisual(page) is { } to)
            { m.PlacementRect = new Rect(at.Bounds.Size).TransformToAABB(to); m.PlacementTarget = page; m.Open(page); return; }
            m.Open(owner ?? m.PlacementTarget);
        }

        // ---------------- a click made inside the app ----------------
        // A button, tick or choice pressed as a person's click presses it.
        public static void Press(Button b) => typeof(Button).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(b, null);
        // A menu's line picked: its menu closes; one with lines of its own opens them.
        public static void Pick(MenuItem line)
        {
            if (line.HasSubMenu) { line.IsSubMenuOpen = true; return; }
            Avalonia.LogicalTree.LogicalExtensions.FindLogicalAncestorOfType<ContextMenu>(line)?.Close(); if (line.ToggleType != Avalonia.Controls.MenuItemToggleType.None) line.IsChecked = !line.IsChecked; line.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        // What the pointer would be on at this place of a thing.
        public static DependencyObject Under(FrameworkElement of, Point at, UIElement within) => of.TranslatePoint(at, within) is { } there ? within.InputHitTest(there) as DependencyObject : null;
        public static string Click(FrameworkElement root, Point at)
        {
            if (root.InputHitTest(at) is not Visual hit) return null;
            if (hit.FindAncestorOfType<Button>(true) is { } b)
            {
                Press(b);
                return "pressed " + (b.Name ?? b.GetType().Name);
            }
            var on = hit.FindAncestorOfType<UIElement>(true); var top = TopLevel.GetTopLevel(on); var where = root.TranslatePoint(at, top) ?? at;
            var finger = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true); ulong now = (ulong)Environment.TickCount64;
            on.RaiseEvent(new PointerPressedEventArgs(on, finger, top, where, now, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 1));
            on.RaiseEvent(new PointerReleasedEventArgs(on, finger, top, where, now, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, Avalonia.Input.MouseButton.Left));
            return "clicked " + hit.GetType().Name;
        }
        // What an element is in: drawn things and the pieces of a text alike.
        // (a window, and a menu's or drop-down's own window, is drawn in a frame that has that window above it: from there only what it belongs to, or it goes round for ever)
        public static DependencyObject Above(DependencyObject d) => d is TopLevel t ? t.Parent : d is Visual v ? v.GetVisualParent() ?? (d as StyledElement)?.Parent : (d as StyledElement)?.Parent;

#if CHECKS
        // The self-checks of this system's own parts.
        public static void Regression(Action<string, Action> step) => LinuxChecks.Run(step);
        public static void Checks(Action<string, Action> step, List<string> log) { LinuxChecks.Run(step); WholePixels.Check(step); CheckAbove(step); }
        static void CheckAbove(Action<string, Action> step) => step("linux: up from a part of a window, a menu or a drop-down there is an end", () =>
        {
            var spot = new Border { Width = 60, Height = 20 }; var w = new Window { Width = 200, Height = 100, Content = spot, ShowInTaskbar = false }; var item = new MenuItem { Header = "a" }; var menu = new ContextMenu { PlacementTarget = spot }; menu.Items.Add(item);
            void Ends(DependencyObject from, string what) { int n = 0; for (var d = from; d != null; d = Above(d)) if (++n > 200) throw new Exception("from " + what + " it goes round for ever, at " + d.GetType().Name); }
            w.Show();
            try
            {
                w.UpdateLayout(); Ends(spot, "a window"); OpenMenu(menu); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                if (TopLevel.GetTopLevel(item) is null or Window) throw new Exception("the menu did not open in a window of its own"); Ends(item, "a menu");
            }
            finally { menu.Close(); w.Close(); }
        });
#endif
    }

    static class FolderPick { public static string Ask(Window owner, string title, string from = null) => Shell.PickFolder(owner, title, from); }

    // The window asks to be looked at: X11's own "urgent" mark, which the desktop shows in its dock or taskbar until it is.
    static class X11Attention
    {
        [System.Runtime.InteropServices.DllImport("libX11.so.6")] static extern IntPtr XOpenDisplay(IntPtr name);
        [System.Runtime.InteropServices.DllImport("libX11.so.6")] static extern int XCloseDisplay(IntPtr d);
        [System.Runtime.InteropServices.DllImport("libX11.so.6")] static extern IntPtr XGetWMHints(IntPtr d, IntPtr w);
        [System.Runtime.InteropServices.DllImport("libX11.so.6")] static extern IntPtr XAllocWMHints();
        [System.Runtime.InteropServices.DllImport("libX11.so.6")] static extern int XSetWMHints(IntPtr d, IntPtr w, IntPtr hints);
        [System.Runtime.InteropServices.DllImport("libX11.so.6")] static extern int XFree(IntPtr p);
        const long Urgent = 1 << 8;
        public static void Ask(IntPtr window)
        {
            var d = window == IntPtr.Zero ? IntPtr.Zero : XOpenDisplay(IntPtr.Zero); if (d == IntPtr.Zero) return;
            try
            {
                var h = XGetWMHints(d, window); if (h == IntPtr.Zero) h = XAllocWMHints();
                System.Runtime.InteropServices.Marshal.WriteInt64(h, System.Runtime.InteropServices.Marshal.ReadInt64(h) | Urgent); XSetWMHints(d, window, h); XFree(h);   // (its first field: the flags)
            }
            finally { XCloseDisplay(d); }
        }
    }
}
