// Small WPF types that Avalonia has no twin of, or has with another shape: pointer and drag events, animations, pictures,
// the clipboard, screen sizes. Each does what WPF's own does, as far as the Lab's screens use it.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ltl
{
    // ---------------- pointer ----------------
    public enum MouseButtonState { Released, Pressed }
    public enum MouseButton { Left, Middle, Right }

    public class MouseEventArgs(Avalonia.Input.PointerEventArgs e, UIElement on)
    {
        protected Avalonia.Input.PointerEventArgs E => e;
        public object Sender => on;
        public bool Handled { get => e != null && e.Handled; set { if (e != null) e.Handled = value; } }
        public virtual object OriginalSource => e?.Source;
        public object Source => e?.Source;
        public Point GetPosition(Visual v) => e == null ? default : e.GetPosition(v);
        public MouseButtonState LeftButton => e?.Properties.IsLeftButtonPressed == true ? MouseButtonState.Pressed : MouseButtonState.Released;
        public Avalonia.Input.PointerEventArgs Pointer => e;
    }

    public sealed class MouseButtonEventArgs : MouseEventArgs
    {
        readonly object source;
        public MouseButtonEventArgs(Avalonia.Input.PointerEventArgs e, UIElement on) : base(e, on)
        {
            ClickCount = e is PointerPressedEventArgs p ? p.ClickCount : 1;
            var k = e.Properties.PointerUpdateKind;
            ChangedButton = k is PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased ? MouseButton.Right
                : k is PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased ? MouseButton.Middle : MouseButton.Left;
            source = e is PointerReleasedEventArgs ? Under(e, on) : e.Source;
        }
        public int ClickCount { get; }
        public MouseButton ChangedButton { get; }
        public override object OriginalSource => source;

        // Avalonia gives a release to whatever was pressed, wherever the pointer is by then; WPF gives it to what is under
        // the pointer. This is the control under it, when it is the pressed one or inside it.
        internal static object Under(Avalonia.Input.PointerEventArgs e, UIElement on)
        {
            var top = TopLevel.GetTopLevel(on); if (top == null) return null;
            var hit = top.InputHitTest(e.GetPosition(top)) as Visual;
            return hit != null && (ReferenceEquals(hit, on) || on.IsVisualAncestorOf(hit)) ? hit : null;
        }
    }

    public sealed class MouseWheelEventArgs(PointerWheelEventArgs e, UIElement on) : MouseEventArgs(e, on)
    {
        public int Delta => (int)Math.Round(e.Delta.Y * 120);   // (WPF: 120 for one notch)
    }

    public delegate void MouseEventHandler(object sender, MouseEventArgs e);
    public delegate void MouseButtonEventHandler(object sender, MouseButtonEventArgs e);
    public delegate void MouseWheelEventHandler(object sender, MouseWheelEventArgs e);
    public delegate void KeyEventHandler(object sender, KeyEventArgs e);
    public delegate void RoutedEventHandler(object sender, RoutedEventArgs e);
    public delegate void DragEventHandler(object sender, DragEventArgs e);
    public delegate void DependencyPropertyChangedEventHandler(object sender, AvaloniaPropertyChangedEventArgs e);
    public delegate void ContextMenuEventHandler(object sender, RoutedEventArgs e);
    public delegate void DragCompletedEventHandler(object sender, VectorEventArgs e);

    // "x.Event += handler" for an event Avalonia names differently: the property gives a hook, and adding a handler to the
    // hook listens to the right event.
    public readonly struct Hook<T>(Action<T> add) where T : Delegate
    {
        readonly Action<T> add = add;
        public static Hook<T> operator +(Hook<T> h, T handler) { h.add(handler); return h; }
    }

    // ---------------- drag and drop ----------------
    static class DataFormats { public const string FileDrop = "FileDrop", UnicodeText = "UnicodeText"; }

    // What is dragged or copied: text, files, or (inside the Lab only) one of its own objects under a name of its own.
    sealed class DataObject
    {
        readonly Dictionary<string, object> own = new();
        internal static DataObject Dragged;   // (a drag that started in the Lab: its own object, never sent anywhere else)
        public DataObject(string format, object data) { own[format] = data; }
        internal DataObject(Avalonia.Input.IDataTransfer from)
        {
            if (Dragged != null) foreach (var k in Dragged.own) own[k.Key] = k.Value;
            var files = from.TryGetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => p != null).ToArray();
            if (files is { Length: > 0 }) own[DataFormats.FileDrop] = files;
            var text = Dragged == null ? from.TryGetText() : null; if (!string.IsNullOrEmpty(text)) own[DataFormats.UnicodeText] = text;
        }
        static string Name(object f) => f is Type t ? t.FullName : (string)f;
        public bool GetDataPresent(object format) => own.ContainsKey(Name(format));
        public object GetData(object format) => own.TryGetValue(Name(format), out var v) ? v : null;
    }

    public sealed class DragEventArgs(Avalonia.Input.DragEventArgs e)
    {
        internal DataObject Data { get; } = new DataObject(e.DataTransfer);
        public DragDropEffects Effects { get => e.DragEffects; set => e.DragEffects = value; }
        public bool Handled { get => e.Handled; set => e.Handled = value; }
        public object OriginalSource => e.Source;
        public Point GetPosition(Visual v) => e.GetPosition(v);
    }

    static class DragDrop
    {
        static readonly Avalonia.Input.DataFormat<string> Own = Avalonia.Input.DataFormat.CreateStringApplicationFormat("ltl-own");
        // Avalonia starts a drag from the press that began it: the last one is kept here (PressKept, from Elements.cs).
        internal static PointerPressedEventArgs LastPress;
        public static void DoDragDrop(AvaloniaObject from, object data, DragDropEffects allowed)
        {
            if (LastPress == null) return;
            DataObject.Dragged = data as DataObject ?? new DataObject(data.GetType().FullName, data);
            var t = new DataTransfer(); t.Add(DataTransferItem.Create(Own, "1"));
            try { Waiting.For(Avalonia.Input.DragDrop.DoDragDropAsync(LastPress, t, allowed)); } finally { DataObject.Dragged = null; }
        }
    }

    // WPF's dialogs, drags and clipboard answer before the next line runs. Avalonia's answer later: this waits for the
    // answer while the window goes on working (the same thing WPF does inside).
    static class Waiting
    {
        public static T For<T>(Task<T> t) { For((Task)t); return t.Result; }
        public static void For(Task t)
        {
            if (!t.IsCompleted)
            {
                var frame = new DispatcherFrame();
                t.ContinueWith(_ => frame.Continue = false, TaskContinuationOptions.ExecuteSynchronously);
                Dispatcher.UIThread.PushFrame(frame);
            }
            t.GetAwaiter().GetResult();
        }
    }

    static class Clipboard
    {
        static IClipboard Board => (Application.Current?.MainWindow ?? Application.Current?.Windows.FirstOrDefault())?.Clipboard ?? throw new InvalidOperationException("No window is open, so there is no clipboard.");
        public static void SetText(string s) { Waiting.For(Board.SetTextAsync(s)); }
        public static void SetImage(BitmapSource b) { Waiting.For(Board.SetBitmapAsync(b)); }
        public static string GetText() => Waiting.For(Board.TryGetTextAsync()) ?? "";
        public static bool ContainsText() => GetText() != "";
        static string[] Files() => Waiting.For(Board.TryGetFilesAsync())?.Select(f => f.TryGetLocalPath()).Where(p => p != null).ToArray() ?? new string[0];
        public static bool ContainsFileDropList() => Files().Length > 0;
        public static IReadOnlyList<string> GetFileDropList() => Files();
    }

    // ---------------- keyboard and pointer state ----------------
    static class Keyboard
    {
        internal static ModifierKeys Now;   // (kept up to date by every window: Windowing.cs)
        public static ModifierKeys Modifiers => Now;
        public static object FocusedElement => Application.Current?.Windows.FirstOrDefault(w => w.IsActive)?.FocusManager?.GetFocusedElement();
        public static void Focus(UIElement e) => e.Focus();
        public static void ClearFocus() { foreach (var w in Application.Current.Windows) if (w.FocusManager?.GetFocusedElement() is UIElement) w.Focus(); }
    }
    static class Mouse
    {
        internal static IPointer Pointer;
        public static object Captured => Pointer?.Captured is Visual v && v.FindAncestorOfType<Avalonia.Controls.ComboBox>(true) is { IsDropDownOpen: true } c ? c : Pointer?.Captured;
    }
    static class Cursors
    {
        public static readonly Cursor Hand = new(StandardCursorType.Hand), Wait = new(StandardCursorType.Wait), Arrow = new(StandardCursorType.Arrow), SizeNS = new(StandardCursorType.SizeNorthSouth),
            SizeWE = new(StandardCursorType.SizeWestEast), SizeAll = new(StandardCursorType.SizeAll), Help = new(StandardCursorType.Help), Cross = new(StandardCursorType.Cross), IBeam = new(StandardCursorType.Ibeam);
        public static Cursor Named(string n) => (Cursor)(typeof(Cursors).GetField(n)?.GetValue(null) ?? throw new NotSupportedException("no cursor named " + n));
    }

    // ---------------- text ----------------
    static class FontWeights
    {
        public const FontWeight Normal = FontWeight.Normal, SemiBold = FontWeight.SemiBold, Bold = FontWeight.Bold, Black = FontWeight.Black;
    }
    static class FontStyles { public const FontStyle Normal = FontStyle.Normal, Italic = FontStyle.Italic; }
    static class FontStretches { public const FontStretch Normal = FontStretch.Normal; }
    enum FontNumeralAlignment { Normal, Proportional, Tabular }
    static class Typography
    {
        static readonly FontFeatureCollection Tabular = new() { FontFeature.Parse("tnum") };
        internal static FontFeatureCollection Features(FontNumeralAlignment a) => a == FontNumeralAlignment.Tabular ? Tabular : null;
        public static void SetNumeralAlignment(AvaloniaObject e, FontNumeralAlignment a) => e.SetValue(Avalonia.Controls.Documents.TextElement.FontFeaturesProperty, Features(a));
    }

    // ---------------- colours ----------------
    static class ColorConverter { public static object ConvertFromString(string s) => Color.Parse(s); }

    sealed class DoubleCollection : AvaloniaList<double> { }

    // ---------------- animations ----------------
    enum EasingMode { EaseIn, EaseOut, EaseInOut }
    enum FillBehavior { HoldEnd, Stop }
    interface IEasingFunction { double Ease(double t); }
    abstract class EasingBase : IEasingFunction
    {
        public EasingMode EasingMode = EasingMode.EaseOut;
        protected abstract double In(double t);
        public double Ease(double t) => EasingMode == EasingMode.EaseIn ? In(t) : EasingMode == EasingMode.EaseOut ? 1 - In(1 - t) : t < 0.5 ? In(t * 2) / 2 : 1 - In((1 - t) * 2) / 2;
    }
    sealed class CubicEase : EasingBase { protected override double In(double t) => t * t * t; }
    sealed class SineEase : EasingBase { protected override double In(double t) => 1 - Math.Sin(Math.PI / 2 * (1 - t)); }
    readonly struct RepeatBehavior { public readonly bool Endless; RepeatBehavior(bool e) { Endless = e; } public static readonly RepeatBehavior Forever = new(true); }

    sealed class DoubleAnimation(double from, double to, TimeSpan time)
    {
        public IEasingFunction EasingFunction; public FillBehavior FillBehavior; public bool AutoReverse; public RepeatBehavior RepeatBehavior;
        public Visual While;   // (an endless one ends when this is no longer in a window; else when what it moves is not)
        public event EventHandler Completed;
        internal double At(TimeSpan passed, out bool done)
        {
            double n = time <= TimeSpan.Zero ? 1 : passed / time, whole = AutoReverse ? 2 : 1;
            done = !RepeatBehavior.Endless && n >= whole;
            if (done) n = whole; else if (RepeatBehavior.Endless) n %= whole;
            if (n > 1) n = 2 - n;
            return from + (to - from) * (EasingFunction?.Ease(n) ?? n);
        }
        internal void End() => Completed?.Invoke(this, EventArgs.Empty);
    }

    // Every running animation, moved on before each picture the screen shows.
    static class Animations
    {
        sealed class One { public AvaloniaObject On; public AvaloniaProperty Prop; public DoubleAnimation How; public long From; }
        static readonly List<One> running = new(); static bool asked;
        public static void Start(AvaloniaObject on, AvaloniaProperty p, DoubleAnimation how)
        {
            running.RemoveAll(o => ReferenceEquals(o.On, on) && o.Prop == p); if (how == null) return;
            on.SetValue(p, how.At(TimeSpan.Zero, out _)); running.Add(new One { On = on, Prop = p, How = how, From = System.Diagnostics.Stopwatch.GetTimestamp() }); Ask();
        }
        static void Ask()
        {
            if (asked || running.Count == 0) return; asked = true;
            var w = Application.Current?.Windows.FirstOrDefault(x => x.IsVisible);
            if (w == null) { DispatcherTimer.RunOnce(Move, TimeSpan.FromMilliseconds(16)); return; }
            // (a window closed before it answers never does: another one is asked then)
            bool answered = false; EventHandler closed = null; closed = (s, e) => { w.Closed -= closed; if (answered) return; answered = true; asked = false; Ask(); };
            w.Closed += closed; w.RequestAnimationFrame(_ => { w.Closed -= closed; if (answered) return; answered = true; Move(); });
        }
        static void Move()
        {
            asked = false;
            foreach (var o in running.ToList())
            {
                if (o.How.RepeatBehavior.Endless && (o.How.While ?? o.On as Visual) is { } v && !v.IsAttachedToVisualTree()) { running.Remove(o); continue; }   // (its window is gone)
                o.On.SetValue(o.Prop, o.How.At(System.Diagnostics.Stopwatch.GetElapsedTime(o.From), out var done));
                if (done) { running.Remove(o); o.How.End(); }
            }
            Ask();
        }
    }

    // ---------------- pictures ----------------
    static class BitmapFrame { public static WindowIcon Create(Stream s) => new(s); }

    // ---------------- where a menu or popup opens ----------------
    // (WPF lines a popup up with the near edge of what it belongs to; Avalonia's plain Bottom and Right centre it)
    static class PlacementMode
    {
        public const Avalonia.Controls.PlacementMode Bottom = Avalonia.Controls.PlacementMode.BottomEdgeAlignedLeft, Top = Avalonia.Controls.PlacementMode.TopEdgeAlignedLeft,
            Right = Avalonia.Controls.PlacementMode.RightEdgeAlignedTop, Left = Avalonia.Controls.PlacementMode.LeftEdgeAlignedTop, MousePoint = Avalonia.Controls.PlacementMode.Pointer, Mouse = MousePoint;
    }

    // A text box whose text is never missing: an empty one's is "" (Avalonia's is null, which the screens never meet in WPF).
    public class LabTextBox : Avalonia.Controls.TextBox
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.TextBox);
        public LabTextBox() { Text = ""; }
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs c) { base.OnPropertyChanged(c); if (c.Property == TextProperty && c.NewValue == null) SetCurrentValue(TextProperty, ""); }
    }

    // The button a drop-down's look is drawn with. In WPF a press on it opens the list; in Avalonia the drop-down opens its list
    // itself on any press, so this one only shows its state (a press taken here as well would close the list again).
    public class ComboFace : Avalonia.Controls.Primitives.ToggleButton
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.Primitives.ToggleButton);
        protected override void OnPointerPressed(PointerPressedEventArgs e) { }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { }
        protected override void OnClick() { }
    }

    // A key's Windows number, the way the Lab's settings keep a shortcut (OverlayKey).
    static class KeyInterop
    {
        static readonly (Key From, Key To, int Code)[] Runs = {
            (Key.A, Key.Z, 0x41), (Key.D0, Key.D9, 0x30), (Key.NumPad0, Key.NumPad9, 0x60), (Key.F1, Key.F24, 0x70), (Key.Back, Key.Tab, 0x08), (Key.Enter, Key.Enter, 0x0D), (Key.Pause, Key.CapsLock, 0x13), (Key.Escape, Key.Escape, 0x1B),
            (Key.Space, Key.Down, 0x20), (Key.PrintScreen, Key.PrintScreen, 0x2C), (Key.Insert, Key.Delete, 0x2D), (Key.Multiply, Key.Divide, 0x6A), (Key.NumLock, Key.Scroll, 0x90), (Key.OemSemicolon, Key.OemTilde, 0xBA), (Key.OemOpenBrackets, Key.OemQuotes, 0xDB) };
        public static int VirtualKeyFromKey(Key k) { foreach (var r in Runs) if (k >= r.From && k <= r.To) return r.Code + (k - r.From); return 0; }
    }

    // ---------------- the screen ----------------
    static class SystemParameters
    {
        static Screens All => Application.Screens;
        static Avalonia.Platform.Screen Main => All.Primary ?? All.All.First();
        static Rect Whole => All.All.Select(s => s.Bounds.ToRect(Main.Scaling)).Aggregate((a, b) => a.Union(b));
        public static Rect WorkArea => Main.WorkingArea.ToRect(Main.Scaling);
        public static double VirtualScreenLeft => Whole.Left; public static double VirtualScreenTop => Whole.Top;
        public static double VirtualScreenWidth => Whole.Width; public static double VirtualScreenHeight => Whole.Height;
        public const double MinimumHorizontalDragDistance = 4, MinimumVerticalDragDistance = 4;
        public static bool ClientAreaAnimation => Application.Animate;
    }
    readonly record struct DpiScale(double DpiScaleX, double DpiScaleY) { public double PixelsPerDip => DpiScaleX; }

    static class VisualTreeHelper
    {
        public static AvaloniaObject GetParent(AvaloniaObject o) => (o as Visual)?.GetVisualParent();
        public static int GetChildrenCount(AvaloniaObject o) => (o as Visual)?.GetVisualChildren().Count() ?? 0;
        public static AvaloniaObject GetChild(AvaloniaObject o, int i) => ((Visual)o).GetVisualChildren().ElementAt(i);
        public static DpiScale GetDpi(Visual v) { var s = TopLevel.GetTopLevel(v)?.RenderScaling ?? 1; return new(s, s); }
    }
    static class LogicalTreeHelper
    {
        public static AvaloniaObject GetParent(AvaloniaObject o) => (o as StyledElement)?.Parent;
        public static System.Collections.IEnumerable GetChildren(AvaloniaObject o) => (o as Avalonia.LogicalTree.ILogical)?.LogicalChildren ?? (System.Collections.IEnumerable)Array.Empty<object>();
    }

    static class ToolTipService
    {
        public static void SetShowOnDisabled(AvaloniaObject c, bool v) => Avalonia.Controls.ToolTip.SetShowOnDisabled((UIElement)c, v);
        public static void SetInitialShowDelay(AvaloniaObject c, int ms) => Avalonia.Controls.ToolTip.SetShowDelay((UIElement)c, ms);
        public static void SetBetweenShowDelay(AvaloniaObject c, int ms) => Avalonia.Controls.ToolTip.SetBetweenShowDelay((UIElement)c, ms);
        public static void SetShowDuration(AvaloniaObject c, int ms) { }   // (Avalonia keeps a tooltip up until the pointer leaves)
    }
    static class AutomationProperties { public static void SetName(UIElement c, string n) => Avalonia.Automation.AutomationProperties.SetName(c, n); public static string GetName(UIElement c) => Avalonia.Automation.AutomationProperties.GetName(c); }
}
