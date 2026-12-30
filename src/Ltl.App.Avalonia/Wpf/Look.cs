// WPF's Visibility for Avalonia, which only knows shown or not shown. Hidden keeps its room, as in WPF: it is laid out,
// but not drawn and not under the pointer.
using System;
using System.Linq;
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

        // how many kinds of row an ItemsControl takes turns with, and which kind a row is
        public static readonly AttachedProperty<int> AlternationCountProperty = AvaloniaProperty.RegisterAttached<Look, Visual, int>("AlternationCount");
        public static int RowOf(UIElement e)
        {
            var row = e as ContentPresenter ?? Avalonia.LogicalTree.LogicalExtensions.FindLogicalAncestorOfType<ContentPresenter>(e) ?? e.Parent as ContentPresenter; var list = row == null ? null : ItemsControl.ItemsControlFromItemContainer(row);
            return list == null ? -1 : list.IndexFromContainer(row) % Math.Max(1, list.GetValue(AlternationCountProperty));
        }
        // places on an element where a trigger's {Binding} puts what it reads
        static readonly AttachedProperty<object> Probe0Property = AvaloniaProperty.RegisterAttached<Look, StyledElement, object>("Probe0"),
            Probe1Property = AvaloniaProperty.RegisterAttached<Look, StyledElement, object>("Probe1"),
            Probe2Property = AvaloniaProperty.RegisterAttached<Look, StyledElement, object>("Probe2"),
            Probe3Property = AvaloniaProperty.RegisterAttached<Look, StyledElement, object>("Probe3"),
            Probe4Property = AvaloniaProperty.RegisterAttached<Look, StyledElement, object>("Probe4"),
            Probe5Property = AvaloniaProperty.RegisterAttached<Look, StyledElement, object>("Probe5");
        static readonly AvaloniaProperty[] probes = { Probe0Property, Probe1Property, Probe2Property, Probe3Property, Probe4Property, Probe5Property };
        static readonly AttachedProperty<int> ProbesProperty = AvaloniaProperty.RegisterAttached<Look, StyledElement, int>("Probes");
        // (the places in use, one bit each: a template that ended gives its places back)
        public static AvaloniaProperty Probe(StyledElement e)
        {
            int used = e.GetValue(ProbesProperty), n = 0; while ((used >> n & 1) != 0) n++;
            if (n >= probes.Length) throw new LayoutException("more than " + probes.Length + " triggers with a Binding on one element");
            e.SetValue(ProbesProperty, used | 1 << n); return probes[n];
        }
        public static void Release(StyledElement e, AvaloniaProperty probe) => e.SetValue(ProbesProperty, e.GetValue(ProbesProperty) & ~(1 << Array.IndexOf(probes, probe)));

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
