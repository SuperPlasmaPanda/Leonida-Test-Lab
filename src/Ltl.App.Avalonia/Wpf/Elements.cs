// WPF's properties, methods and events that Avalonia has under another name or in another shape, on Avalonia's own types.
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ltl
{
    static class Elements
    {
        extension(UIElement c)
        {
            public Visibility Visibility { get => c.GetValue(Look.VisibilityProperty); set => c.SetValue(Look.VisibilityProperty, value); }
            public object ToolTip { get => Avalonia.Controls.ToolTip.GetTip(c); set => Avalonia.Controls.ToolTip.SetTip(c, value); }
            public ControlTheme Style { get => c.Theme; set => c.Theme = value; }
            public double ActualWidth => c.Bounds.Width;
            public double ActualHeight => c.Bounds.Height;
            public bool IsMouseOver => c.IsPointerOver;
            public bool IsKeyboardFocused => c.IsFocused;
            public Size RenderSize => c.Bounds.Size;
            public bool AllowDrop { get => Avalonia.Input.DragDrop.GetAllowDrop(c); set => Avalonia.Input.DragDrop.SetAllowDrop(c, value); }
            public object FocusVisualStyle { set { if (value == null) c.FocusAdorner = null; else throw new NotOnThisSystem("this app", "a focus style"); } }
            public bool SnapsToDevicePixels { set { } }   // (Avalonia always lines its edges up with the screen's pixels)
            public Avalonia.Media.Transform LayoutTransform { set => throw new NotOnThisSystem("this app", "LayoutTransform"); }

            public void BringIntoView() => c.BringIntoView(new Rect(c.Bounds.Size));
            public object FindResource(object key) => TryFind(c, key) ?? throw new KeyNotFoundException("no resource " + key);
            public object TryFindResource(object key) => TryFind(c, key);
            public object FindName(string n) => NameScope.GetNameScope(c)?.Find(n);
            public bool CaptureMouse() { if (Mouse.Pointer == null) return false; Mouse.Pointer.Capture(c); return true; }
            public void ReleaseMouseCapture() { if (ReferenceEquals(Mouse.Pointer?.Captured, c)) Mouse.Pointer.Capture(null); }
            public bool IsMouseCaptured => ReferenceEquals(Mouse.Pointer?.Captured, c);
            public void BeginAnimation(AvaloniaProperty p, DoubleAnimation a) => Animations.Start(c, p, a);
            public Matrix TransformToAncestor(Visual to) => c.TransformToVisual(to) ?? throw new InvalidOperationException("not in the same window");

            // ---- events: the pointer. WPF's MouseLeftButtonUp and its kin, bubbling (or first, for Preview) ----
            public Hook<MouseButtonEventHandler> MouseLeftButtonDown { get => new(h => Press(c, h, false, MouseButton.Left)); set { } }
            public Hook<MouseButtonEventHandler> MouseLeftButtonUp { get => new(h => Release(c, h, false, MouseButton.Left)); set { } }
            public Hook<MouseButtonEventHandler> MouseRightButtonUp { get => new(h => Release(c, h, false, MouseButton.Right)); set { } }
            public Hook<MouseButtonEventHandler> MouseUp { get => new(h => Release(c, h, false, null)); set { } }
            public Hook<MouseButtonEventHandler> PreviewMouseLeftButtonDown { get => new(h => Press(c, h, true, MouseButton.Left)); set { } }
            public Hook<MouseButtonEventHandler> PreviewMouseLeftButtonUp { get => new(h => Release(c, h, true, MouseButton.Left)); set { } }
            public Hook<MouseButtonEventHandler> PreviewMouseRightButtonDown { get => new(h => Press(c, h, true, MouseButton.Right)); set { } }
            public Hook<MouseButtonEventHandler> PreviewMouseRightButtonUp { get => new(h => Release(c, h, true, MouseButton.Right)); set { } }
            public Hook<MouseButtonEventHandler> MouseDoubleClick
            {
                get => new(h => c.AddHandler(InputElement.PointerPressedEvent, (s, e) => { if (e.ClickCount == 2) h(s, new MouseButtonEventArgs(e, c)); }, RoutingStrategies.Bubble, true)); set { }
            }
            public Hook<MouseEventHandler> MouseMove { get => new(h => c.AddHandler(InputElement.PointerMovedEvent, (s, e) => h(s, new MouseEventArgs(e, c)))); set { } }
            public Hook<MouseEventHandler> PreviewMouseMove { get => new(h => c.AddHandler(InputElement.PointerMovedEvent, (s, e) => h(s, new MouseEventArgs(e, c)), RoutingStrategies.Tunnel)); set { } }
            public Hook<MouseEventHandler> MouseEnter { get => new(h => c.PointerEntered += (s, e) => h(s, new MouseEventArgs(e, c))); set { } }
            public Hook<MouseEventHandler> MouseLeave { get => new(h => c.PointerExited += (s, e) => h(s, new MouseEventArgs(e, c))); set { } }
            public Hook<MouseWheelEventHandler> MouseWheel { get => new(h => c.AddHandler(InputElement.PointerWheelChangedEvent, (s, e) => h(s, new MouseWheelEventArgs(e, c)))); set { } }
            public Hook<MouseWheelEventHandler> PreviewMouseWheel { get => new(h => c.AddHandler(InputElement.PointerWheelChangedEvent, (s, e) => h(s, new MouseWheelEventArgs(e, c)), RoutingStrategies.Tunnel)); set { } }

            // ---- events: the keyboard ----
            public Hook<KeyEventHandler> PreviewKeyDown { get => new(h => c.AddHandler(InputElement.KeyDownEvent, (s, e) => h(s, e), RoutingStrategies.Tunnel)); set { } }
            public Hook<RoutedEventHandler> GotKeyboardFocus { get => new(h => c.AddHandler(InputElement.GotFocusEvent, (s, e) => h(s, e))); set { } }
            public Hook<RoutedEventHandler> LostKeyboardFocus { get => new(h => c.AddHandler(InputElement.LostFocusEvent, (s, e) => h(s, e))); set { } }

            // ---- events: dragging onto it ----
            public Hook<DragEventHandler> DragEnter { get => new(h => Drag(c, Avalonia.Input.DragDrop.DragEnterEvent, h, false)); set { } }
            public Hook<DragEventHandler> DragOver { get => new(h => Drag(c, Avalonia.Input.DragDrop.DragOverEvent, h, false)); set { } }
            public Hook<DragEventHandler> DragLeave { get => new(h => Drag(c, Avalonia.Input.DragDrop.DragLeaveEvent, h, false)); set { } }
            public Hook<DragEventHandler> Drop { get => new(h => Drag(c, Avalonia.Input.DragDrop.DropEvent, h, false)); set { } }
            public Hook<DragEventHandler> PreviewDragEnter { get => new(h => Drag(c, Avalonia.Input.DragDrop.DragEnterEvent, h, true)); set { } }
            public Hook<DragEventHandler> PreviewDragOver { get => new(h => Drag(c, Avalonia.Input.DragDrop.DragOverEvent, h, true)); set { } }
            public Hook<DragEventHandler> PreviewDragLeave { get => new(h => Drag(c, Avalonia.Input.DragDrop.DragLeaveEvent, h, true)); set { } }
            public Hook<DragEventHandler> PreviewDrop { get => new(h => Drag(c, Avalonia.Input.DragDrop.DropEvent, h, true)); set { } }

            // ---- events: the control itself ----
            public Hook<DependencyPropertyChangedEventHandler> IsVisibleChanged { get => new(h => c.PropertyChanged += (s, e) => { if (e.Property == Visual.IsVisibleProperty) h(s, e); }); set { } }
            // (first of all listeners, so a menu put on the control in the handler is the one that opens)
            public Hook<ContextMenuEventHandler> ContextMenuOpening { get => new(h => c.AddHandler(InputElement.ContextRequestedEvent, (s, e) => h(s, e), RoutingStrategies.Tunnel)); set { } }
        }

        static object TryFind(UIElement c, object key) => c.TryFindResource(key, out var v) ? v : null;
        static void Press(UIElement c, MouseButtonEventHandler h, bool first, MouseButton? which) => c.AddHandler(InputElement.PointerPressedEvent, (s, e) =>
        {
            var m = new MouseButtonEventArgs(e, c); if (which == null || m.ChangedButton == which) h(s, m);
        }, first ? RoutingStrategies.Tunnel : RoutingStrategies.Bubble);
        static void Release(UIElement c, MouseButtonEventHandler h, bool first, MouseButton? which) => c.AddHandler(InputElement.PointerReleasedEvent, (s, e) =>
        {
            // (a control that took the pointer gets the release wherever it ends, as in WPF; else it must end on it)
            var m = new MouseButtonEventArgs(e, c); if ((which == null || m.ChangedButton == which) && (m.OriginalSource != null || ReferenceEquals(e.Pointer.Captured, c))) h(s, m);
        }, first ? RoutingStrategies.Tunnel : RoutingStrategies.Bubble);
        // (Avalonia's drag events only go from the inside out, so a "preview" one, which is first on Windows, comes last here: it is told
        // even of what something inside has answered, and its own answer is the one that counts)
        static void Drag(UIElement c, RoutedEvent<Avalonia.Input.DragEventArgs> ev, DragEventHandler h, bool first) => c.AddHandler(ev, (s, e) => h(s, new DragEventArgs(e)), RoutingStrategies.Bubble, first);

        extension(AvaloniaObject o)
        {
            public bool IsFrozen => false;
            public void Freeze() { }   // (WPF locks a brush or picture so any thread may use it; Avalonia needs no lock)
            public void BeginAnimation(AvaloniaProperty p, DoubleAnimation a) => Animations.Start(o, p, a);
        }
        extension(Avalonia.Media.ITransform t) { public bool IsFrozen => t is not AvaloniaObject; }
        extension(RoutedEventArgs e) { public object OriginalSource => e.Source; }
        extension(BitmapSource b) { public int PixelWidth => b.PixelSize.Width; public int PixelHeight => b.PixelSize.Height; }
        extension(Rect r) { public bool IntersectsWith(Rect o) => r.Intersects(o); public bool IsEmpty => r.Width <= 0 || r.Height <= 0; }
        extension(Avalonia.Media.StreamGeometryContext g)
        {
            public void BeginFigure(Point p, bool filled, bool closed) { if (closed) throw new NotSupportedException("a closed figure"); g.BeginFigure(p, filled); }
            public void LineTo(Point p, bool stroked, bool smooth) => g.LineTo(p, stroked);
        }
        extension(Matrix m) { public Point Transform(Point p) => m.Transform(p); }
        // (WPF clears the other choices of a group before it says Checked; Avalonia after, so a handler that asks which one is picked saw two)
        static void AloneInGroup(ToggleButton picked)
        {
            if (picked is not RadioButton r) return;
            var others = string.IsNullOrEmpty(r.GroupName) ? (r.Parent as Panel)?.Children.OfType<RadioButton>().Where(x => string.IsNullOrEmpty(x.GroupName)) : TopLevel.GetTopLevel(r)?.GetVisualDescendants().OfType<RadioButton>().Where(x => x.GroupName == r.GroupName);
            foreach (var x in (others ?? Enumerable.Empty<RadioButton>()).ToList()) if (x != r && x.IsChecked == true) x.IsChecked = false;
        }
        extension(ToggleButton b)
        {
            public Hook<RoutedEventHandler> Checked { get => new(h => b.IsCheckedChanged += (s, e) => { if (b.IsChecked == true) { AloneInGroup(b); h(s, e); } }); set { } }
            public Hook<RoutedEventHandler> Unchecked { get => new(h => b.IsCheckedChanged += (s, e) => { if (b.IsChecked == false) h(s, e); }); set { } }
        }
        extension(MenuItem m)
        {
            public bool IsCheckable { get => m.ToggleType != Avalonia.Controls.MenuItemToggleType.None; set => m.ToggleType = value ? Avalonia.Controls.MenuItemToggleType.CheckBox : Avalonia.Controls.MenuItemToggleType.None; }
        }
        extension(Popup p)
        {
            public bool StaysOpen { set => p.IsLightDismissEnabled = !value; }
            public bool AllowsTransparency { set { } }   // (always, here)
        }
        extension(ScrollViewer s)
        {
            public double VerticalOffset => s.Offset.Y;
            public double HorizontalOffset => s.Offset.X;
            public double ViewportHeight => s.Viewport.Height;
            public double ScrollableHeight => Math.Max(0, s.Extent.Height - s.Viewport.Height);
            public void ScrollToVerticalOffset(double y) => s.Offset = new Vector(s.Offset.X, y);
            public void ScrollToTop() => s.Offset = new Vector(s.Offset.X, 0);
        }
        extension(TextBox t)
        {
            public ScrollBarVisibility VerticalScrollBarVisibility { set => ScrollViewer.SetVerticalScrollBarVisibility(t, value); }
            public ScrollBarVisibility HorizontalScrollBarVisibility { set => ScrollViewer.SetHorizontalScrollBarVisibility(t, value); }
            public void ScrollToEnd() => t.CaretIndex = t.Text?.Length ?? 0;
        }
        extension(ItemsControl i)
        {
            public System.Collections.IEnumerable Children => i.Items;
        }
        extension(DropShadowEffect e)
        {
            // (WPF gives a shadow a distance and an angle; the Lab's all fall straight down, which is 270)
            public double ShadowDepth { set { e.OffsetX = 0; e.OffsetY = value; } }
            public double Direction { set { if (value != 270) throw new NotOnThisSystem("this app", "a shadow that does not fall straight down"); } }
        }
        extension(Avalonia.Controls.Shapes.Line l)
        {
            public double X1 { get => l.StartPoint.X; set => l.StartPoint = l.StartPoint.WithX(value); }
            public double Y1 { get => l.StartPoint.Y; set => l.StartPoint = l.StartPoint.WithY(value); }
            public double X2 { get => l.EndPoint.X; set => l.EndPoint = l.EndPoint.WithX(value); }
            public double Y2 { get => l.EndPoint.Y; set => l.EndPoint = l.EndPoint.WithY(value); }
        }
        extension(Shape s) { public PenLineJoin StrokeLineJoin { set => s.StrokeJoin = value; } }
        extension(ToolTip t) { public bool HasDropShadow { set => t.Classes.Set("shadow", value); } }

        // ---------------- the window's own thread ----------------
        extension(Dispatcher d)
        {
            public bool HasShutdownStarted => Application.Current.Ended;
            public void BeginInvoke(Delegate a, DispatcherPriority p) => d.Post(() => a.DynamicInvoke(), p);
            public void BeginInvoke(DispatcherPriority p, Delegate a) => d.Post(() => a.DynamicInvoke(), p);
            public void BeginInvoke(Delegate a) => d.Post(() => a.DynamicInvoke(), DispatcherPriority.Normal);
            public object Invoke(Delegate a) => d.Invoke(() => a.DynamicInvoke());
        }
    }
}
