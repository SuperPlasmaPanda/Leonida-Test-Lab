// WPF's Visibility for Avalonia, which only knows shown or not shown. Hidden keeps its room, as in WPF: it is laid out,
// but not drawn and not under the pointer.
using System;
using Avalonia;
using Avalonia.Data;

namespace Ltl
{
    public enum Visibility { Visible, Hidden, Collapsed }

    public sealed class Look
    {
        Look() { }
        public static readonly AttachedProperty<Visibility> VisibilityProperty = AvaloniaProperty.RegisterAttached<Look, Visual, Visibility>("Visibility");
        // a control that belongs to the window's title bar but is used, not dragged (WindowChrome.IsHitTestVisibleInChrome)
        public static readonly AttachedProperty<bool> InTitleBarProperty = AvaloniaProperty.RegisterAttached<Look, Visual, bool>("InTitleBar", inherits: true);
        // the hidden control's "not drawn" and "not under the pointer", while they are in force
        static readonly AttachedProperty<IDisposable> UnseenProperty = AvaloniaProperty.RegisterAttached<Look, Visual, IDisposable>("Unseen");

        static Look()
        {
            VisibilityProperty.Changed.AddClassHandler<Visual>((v, e) =>
            {
                var now = e.GetNewValue<Visibility>();
                v.GetValue(UnseenProperty)?.Dispose(); v.SetValue(UnseenProperty, null);
                if (now == Visibility.Hidden)
                {
                    var a = v.SetValue(Visual.OpacityProperty, 0, BindingPriority.Animation);
                    var b = v.SetValue(UIElement.IsHitTestVisibleProperty, false, BindingPriority.Animation);
                    v.SetValue(UnseenProperty, new Both(a, b));
                }
                v.SetCurrentValue(Visual.IsVisibleProperty, now != Visibility.Collapsed);
            });
        }
        public static void Ready() { }   // (runs the static constructor)
        sealed class Both(IDisposable a, IDisposable b) : IDisposable { public void Dispose() { a?.Dispose(); b?.Dispose(); } }
    }
}
