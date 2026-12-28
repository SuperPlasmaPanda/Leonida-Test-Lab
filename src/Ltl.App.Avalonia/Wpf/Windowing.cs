// WPF's Window and Application for Avalonia: the frame the Lab draws itself (title bar, edges to pull), a dialog that is
// answered before the next line runs, and the list of open windows.
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ltl
{
    public enum ResizeMode { NoResize, CanMinimize, CanResize }
    public enum WindowStyle { SingleBorderWindow, None }

    // The part of the window that moves it, and the edges that resize it.
    public sealed class WindowChrome
    {
        public double CaptionHeight; public Thickness ResizeBorderThickness = new(6), GlassFrameThickness; public CornerRadius CornerRadius; public bool UseAeroCaptionButtons;
        public static void SetWindowChrome(Window w, WindowChrome c) => w.Chrome = c;
        public static void SetIsHitTestVisibleInChrome(UIElement c, bool v) => c.SetValue(Look.InTitleBarProperty, v);
    }

    public class LabWindow : Avalonia.Controls.Window
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.Window);
        internal WindowChrome Chrome; bool shown; bool? result;
        ResizeMode resize = ResizeMode.CanResize; WindowStyle style = WindowStyle.SingleBorderWindow;

        public event EventHandler ContentRendered, StateChanged;
        public new Avalonia.Controls.Window Owner { get; set; }
        // A window given another one's resources looks things up in them. (WPF lets windows share a dictionary; here it belongs to one.)
        public new Avalonia.Controls.IResourceDictionary Resources
        {
            get => base.Resources;
            set { if (value.Owner == null || value.Owner == this) base.Resources = value; else base.Resources.MergedDictionaries.Add(new Lent(value)); }
        }
        sealed class Lent : Avalonia.Controls.ResourceProvider
        {
            readonly Avalonia.Controls.IResourceDictionary from; public Lent(Avalonia.Controls.IResourceDictionary d) => from = d;
            public override bool HasResources => from.HasResources;
            public override bool TryGetResource(object key, Avalonia.Styling.ThemeVariant theme, out object value) => from.TryGetResource(key, theme, out value);
        }
        public ResizeMode ResizeMode { get => resize; set { resize = value; CanResize = value == ResizeMode.CanResize; CanMaximize = CanResize; CanMinimize = value != ResizeMode.NoResize; } }
        public WindowStyle WindowStyle { get => style; set { style = value; WindowDecorations = value == WindowStyle.None ? WindowDecorations.None : WindowDecorations.Full; } }
        public bool AllowsTransparency { set { if (value) TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent }; } }
        // WPF counts a window's place in its own units (96 to the inch); Avalonia in the screen's pixels.
        double Units => Application.Screens.Primary?.Scaling ?? 1;
        // (what was asked for last counts until the window is there: X11 tells it later, and Left would be forgotten when Top is set)
        PixelPoint? asked, before;   // (before: asked for before it was open)
        void Ask(int? x, int? y) { WindowStartupLocation = WindowStartupLocation.Manual; var p = asked ?? Position; asked = p = new PixelPoint(x ?? p.X, y ?? p.Y); if (!shown) before = p; Position = p; }
        public double Left { get => Position.X / Units; set => Ask((int)Math.Round(value * Units), null); }
        public double Top { get => Position.Y / Units; set => Ask(null, (int)Math.Round(value * Units)); }
        public double ActualWidth => Bounds.Width; public double ActualHeight => Bounds.Height;

        public LabWindow()
        {
            WholePixels.Scale = RenderScaling; ScalingChanged += (s, e) => WholePixels.Scale = RenderScaling;
            AddHandler(PointerPressedEvent, Pressed, RoutingStrategies.Tunnel);
            AddHandler(PointerPressedEvent, Caption, RoutingStrategies.Bubble);
            AddHandler(PointerMovedEvent, (s, e) => { Mouse.Pointer = e.Pointer; Keyboard.Now = e.KeyModifiers; EdgeCursor(e); }, RoutingStrategies.Tunnel);
            AddHandler(PointerReleasedEvent, (s, e) => { Mouse.Pointer = e.Pointer; Keyboard.Now = e.KeyModifiers; }, RoutingStrategies.Tunnel);
            AddHandler(KeyDownEvent, (s, e) => Keyboard.Now = e.KeyModifiers | Of(e.Key), RoutingStrategies.Tunnel);
            AddHandler(KeyUpEvent, (s, e) => Keyboard.Now = e.KeyModifiers & ~Of(e.Key), RoutingStrategies.Tunnel);
            Deactivated += (s, e) => Keyboard.Now = KeyModifiers.None;
            Closed += (s, e) => Application.Current?.Gone(this); PositionChanged += (s, e) => { if (e.Point == asked) asked = null; Placed(); };
        }
        static KeyModifiers Of(Key k) => k is Key.LeftCtrl or Key.RightCtrl ? KeyModifiers.Control : k is Key.LeftShift or Key.RightShift ? KeyModifiers.Shift : k is Key.LeftAlt or Key.RightAlt ? KeyModifiers.Alt : KeyModifiers.None;

        // ---- the edges ----
        WindowEdge? EdgeAt(Point p)
        {
            if (Chrome == null || !CanResize || WindowState != WindowState.Normal) return null;
            var t = Chrome.ResizeBorderThickness; if (t.Left <= 0) return null;
            bool l = p.X < t.Left, r = p.X >= Bounds.Width - t.Right, u = p.Y < t.Top, d = p.Y >= Bounds.Height - t.Bottom;
            return u ? l ? WindowEdge.NorthWest : r ? WindowEdge.NorthEast : WindowEdge.North : d ? l ? WindowEdge.SouthWest : r ? WindowEdge.SouthEast : WindowEdge.South : l ? WindowEdge.West : r ? WindowEdge.East : null;
        }
        WindowEdge? edgeCursor; static readonly Dictionary<StandardCursorType, Cursor> cursors = new();   // (one of each: every one made is kept by the X server)
        void EdgeCursor(Avalonia.Input.PointerEventArgs e)
        {
            var at = EdgeAt(e.GetPosition(this));
            if (at == edgeCursor) return; edgeCursor = at; if (at == null) { Cursor = null; return; }
            var kind = at switch { WindowEdge.North or WindowEdge.South => StandardCursorType.SizeNorthSouth, WindowEdge.West or WindowEdge.East => StandardCursorType.SizeWestEast, WindowEdge.NorthWest => StandardCursorType.TopLeftCorner, WindowEdge.NorthEast => StandardCursorType.TopRightCorner, WindowEdge.SouthWest => StandardCursorType.BottomLeftCorner, _ => StandardCursorType.BottomRightCorner };
            Cursor = cursors.TryGetValue(kind, out var c) ? c : cursors[kind] = new Cursor(kind);
        }
        void Pressed(object s, PointerPressedEventArgs e)
        {
            Mouse.Pointer = e.Pointer; Keyboard.Now = e.KeyModifiers; DragDrop.LastPress = e;
            if (e.Properties.IsLeftButtonPressed && EdgeAt(e.GetPosition(this)) is { } at) { e.Handled = true; BeginResizeDrag(at, e); }
        }

        // ---- the title bar ----
        void Caption(object s, PointerPressedEventArgs e)
        {
            if (Chrome == null || e.Handled || !e.Properties.IsLeftButtonPressed || e.GetPosition(this).Y >= Chrome.CaptionHeight) return;
            if ((e.Source as Visual)?.GetValue(Look.InTitleBarProperty) == true) return;
            if (e.ClickCount == 2) { if (CanResize) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; return; }
            BeginMoveDrag(e);
        }
        public void DragMove() { if (DragDrop.LastPress != null) BeginMoveDrag(DragDrop.LastPress); }

        // ---- open and closed ----
        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e); if (shown) return; shown = true;
            RequestAnimationFrame(_ => ContentRendered?.Invoke(this, EventArgs.Empty));
            // (a desktop may open it on the screen in use, wherever it was asked to be)
            if (before is { } p && ShowInTaskbar && TryGetPlatformHandle()?.Handle is { } own) System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { Os.Windows.BackTo(own, p.X, p.Y); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } });
        }
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs c) { base.OnPropertyChanged(c); if (c.Property == WindowStateProperty) StateChanged?.Invoke(this, EventArgs.Empty); if (c.Property == BoundsProperty) Placed(); }
        // Where it was, and how big, before it was maximized.
        public Rect RestoreBounds { get; private set; }
        void Placed() { if (IsVisible && WindowState == WindowState.Normal) RestoreBounds = new Rect(Left, Top, Width, Height); }
        public override void Show() { Application.Current.Here(this); if (Owner is { IsVisible: true } o) base.Show(o); else base.Show(); }
        public bool? DialogResult { get => result; set { result = value; Close(); } }
        // Shown over its owner, which waits; it returns when the window is closed.
        public bool? ShowDialog()
        {
            Application.Current.Here(this); result = null;
            var over = Owner is { IsVisible: true } ? Owner : Application.Current.Windows.LastOrDefault(w => w != this && w.IsVisible && w.IsActive) ?? Application.Current.Windows.LastOrDefault(w => w != this && w.IsVisible);
            if (over != null) Waiting.For(ShowDialog(over));
            else { var f = new DispatcherFrame(); Closed += (s, e) => f.Continue = false; base.Show(); Dispatcher.UIThread.PushFrame(f); }   // (before the main window is there: the first start's questions)
            return result ?? false;
        }
        public static Window GetWindow(Visual v) => TopLevel.GetTopLevel(v) as Window;
    }

    enum ShutdownMode { OnLastWindowClose, OnMainWindowClose, OnExplicitShutdown }

    // WPF's Application: the open windows, the resources every window may use, and the loop that runs until the main window closes.
    sealed class Application
    {
        public static Application Current { get; private set; } = new();
        public ShutdownMode ShutdownMode; public Window MainWindow { get; private set; }
        public event EventHandler<DispatcherUnhandledExceptionEventArgs> DispatcherUnhandledException;
        readonly List<Window> open = new(); DispatcherFrame loop;
        public Application() { if (Current != null) open.AddRange(Current.open); Current = this; }
        internal void Here(LabWindow w) { if (!open.Contains(w)) open.Add(w); }
        internal void Gone(LabWindow w) { open.Remove(w); if (ReferenceEquals(w, MainWindow) && loop != null) { Ended = true; foreach (var o in open.ToList()) o.Close(); loop.Continue = false; } }
        public IReadOnlyList<Window> Windows => open;
        public Avalonia.Controls.IResourceDictionary Resources => Avalonia.Application.Current.Resources;
        public Dispatcher Dispatcher => Dispatcher.UIThread;
        // Do things move? Off when the desktop's setting says so (asked at the start and each time a window comes to the front: it may have been changed meanwhile).
        public static bool Animate { get; private set; } = true;
        static int asking;
        static void AskMotion()
        {
            if (System.Threading.Interlocked.Exchange(ref asking, 1) == 1) return;
            System.Threading.Tasks.Task.Run(() => { try { Animate = LinuxDesktop.Motion(); } catch (Exception e) { U.Log(Lab.R("window-errors.txt"), $"{DateTime.Now:s} the desktop's motion setting: {e.Message}"); } finally { asking = 0; } });
        }
        internal static Screens Screens => (Current.open.FirstOrDefault() ?? Hidden).Screens;
        internal static readonly Avalonia.Controls.Window Hidden = new();   // (never shown: it knows the screens before the first window is there)
        internal bool Ended { get; private set; }
        public int Run(Window main)
        {
            MainWindow = main; AskMotion(); main.Activated += (s, e) => AskMotion();
            Dispatcher.UIThread.UnhandledException += (s, e) => { var a = new DispatcherUnhandledExceptionEventArgs(e.Exception); DispatcherUnhandledException?.Invoke(this, a); e.Handled = a.Handled; };
            main.Show(); loop = new DispatcherFrame(); Dispatcher.UIThread.PushFrame(loop); return 0;
        }
    }
    sealed class DispatcherUnhandledExceptionEventArgs(Exception e) { public Exception Exception => e; public bool Handled; }

    // Handlers for every control of one kind, whatever window it is in.
    static class EventManager
    {
        public static void RegisterClassHandler(Type kind, RoutedEvent ev, RoutedEventHandler h, bool handledToo = false) =>
            ev.AddClassHandler(kind == typeof(Window) ? typeof(LabWindow) : kind, (s, e) => h(s, e), handledEventsToo: handledToo);
    }
}
