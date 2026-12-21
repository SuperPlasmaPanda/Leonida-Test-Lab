// WPF's element and property names, and what each one is in Avalonia. (Read by Xaml.cs.)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Media;
using Track = Avalonia.Controls.Primitives.Track;

namespace Ltl
{
    // One property of one kind of element: an Avalonia property, or a plain one of the class.
    sealed class Slot
    {
        public string Name; public AvaloniaProperty Of; public MemberInfo Plain; public Func<object, object> Change;   // (Change: what WPF's value is here, where the two mean it differently)
        public Type Type;
        public object From(object v) => Change == null ? v : Change(v);
        public IDisposable Set(object o, object v, BindingPriority at)
        {
            if (Of != null) return ((AvaloniaObject)o).SetValue(Of, v, at);
            if (Plain is PropertyInfo p) p.SetValue(o, v); else ((FieldInfo)Plain).SetValue(o, v);
            return null;
        }
    }

    static class XamlNames
    {
        static readonly Dictionary<string, Type> elements = new[] {
            typeof(Grid), typeof(RowDefinition), typeof(ColumnDefinition), typeof(GridSplitter), typeof(StackPanel), typeof(DockPanel), typeof(WrapPanel), typeof(Canvas), typeof(UniformGrid), typeof(Viewbox), typeof(Border),
            typeof(TextBlock), typeof(Avalonia.Controls.TextBox), typeof(Image), typeof(ContentControl), typeof(ContentPresenter), typeof(Button), typeof(ToggleButton), typeof(RadioButton), typeof(CheckBox), typeof(ComboBox), typeof(ComboBoxItem),
            typeof(ItemsControl), typeof(TabControl), typeof(TabItem), typeof(ScrollViewer), typeof(ScrollBar), typeof(Slider), typeof(Track), typeof(Thumb), typeof(ProgressBar), typeof(Popup), typeof(ContextMenu), typeof(MenuItem),
            typeof(Separator), typeof(ToolTip), typeof(Run), typeof(Span), typeof(Bold), typeof(LineBreak), typeof(TextElement), typeof(Rectangle), typeof(Ellipse), typeof(Line), typeof(Avalonia.Controls.Shapes.Path), typeof(SolidColorBrush),
            typeof(LinearGradientBrush), typeof(GradientStop), typeof(RectangleGeometry), typeof(TranslateTransform), typeof(ScaleTransform), typeof(RotateTransform), typeof(WindowChrome) }.ToDictionary(t => t.Name);
        static XamlNames()
        {
            elements["Window"] = typeof(LabWindow); elements["ListView"] = elements["ListBox"] = typeof(ListBox); elements["ListViewItem"] = elements["ListBoxItem"] = typeof(ListBoxItem);
            elements["TabPanel"] = typeof(WrapPanel); elements["Panel"] = typeof(Panel); elements["Control"] = typeof(TemplatedControl);
        }
        public static Type Element(string name) => elements.TryGetValue(name, out var t) ? t : throw new LayoutException("no element named " + name);

        // What is made for an element, where the Lab has a kind of its own (its looks still name Avalonia's). within: the control whose template it is in.
        public static Type Made(Type t, Type within) => t == typeof(Avalonia.Controls.TextBox) ? typeof(LabTextBox) : t == typeof(ToggleButton) && within != null && typeof(ComboBox).IsAssignableFrom(within) ? typeof(ComboFace) : t;

        // What a layout says for WPF's sake only: Avalonia always does it, or has nothing it would change.
        //   SnapsToDevicePixels, UseLayoutRounding   always on
        //   AllowsTransparency, HasDropShadow, OverridesDefaultStyle   popups are see-through, have no shadow and no style of Windows' own
        //   TextOptions.*, Typography that is the default   the text's look is set once, in Base.axaml
        //   KeyboardNavigation.DirectionalNavigation   the arrow keys go round in a menu already
        //   PopupAnimation   (a menu fades in over a fifth of a second on Windows; here it is there at once)
        public static readonly HashSet<string> Needless = new() { "SnapsToDevicePixels", "UseLayoutRounding", "AllowsTransparency", "HasDropShadow", "OverridesDefaultStyle", "TextOptions.TextFormattingMode", "KeyboardNavigation.DirectionalNavigation", "PopupAnimation", "TargetType" };

        static readonly Dictionary<string, (AvaloniaProperty Of, Func<object, object> Change, Type From)> renamed = new()
        {
            ["Visibility"] = (Look.VisibilityProperty, null, null), ["ToolTip"] = (Avalonia.Controls.ToolTip.TipProperty, null, null), ["Style"] = (StyledElement.ThemeProperty, null, null),
            ["AllowDrop"] = (Avalonia.Input.DragDrop.AllowDropProperty, null, null), ["ItemContainerStyle"] = (ItemsControl.ItemContainerThemeProperty, null, null), ["Panel.ZIndex"] = (Avalonia.Visual.ZIndexProperty, null, null),
            ["WindowChrome.IsHitTestVisibleInChrome"] = (Look.InTitleBarProperty, null, null), ["StaysOpen"] = (Popup.IsLightDismissEnabledProperty, v => !(bool)v, typeof(bool)),
            ["FocusVisualStyle"] = (Avalonia.Controls.Control.FocusAdornerProperty, null, null), ["AlternationCount"] = (Look.AlternationCountProperty, null, null),
            ["Typography.NumeralAlignment"] = (TextElement.FontFeaturesProperty, v => Typography.Features((FontNumeralAlignment)v), typeof(FontNumeralAlignment)),
            ["Placement"] = (Popup.PlacementProperty, null, typeof(PlacementMode)), ["IsSubmenuOpen"] = (MenuItem.IsSubMenuOpenProperty, null, null), ["IsMouseOver"] = (Avalonia.Input.InputElement.IsPointerOverProperty, null, null),
            ["VerticalScrollBarVisibility"] = (ScrollViewer.VerticalScrollBarVisibilityProperty, null, null), ["HorizontalScrollBarVisibility"] = (ScrollViewer.HorizontalScrollBarVisibilityProperty, null, null),
            ["StrokeLineJoin"] = (Shape.StrokeJoinProperty, null, null), ["StrokeStartLineCap"] = (Shape.StrokeLineCapProperty, null, null), ["StrokeEndLineCap"] = (Shape.StrokeLineCapProperty, null, null),
        };
        // (a property inside a {Binding}'s path)
        public static string Path(string p) => string.Join(".", p.Split('.').Select(s => s switch { "IsMouseOver" => "IsPointerOver", "IsSubmenuOpen" => "IsSubMenuOpen", _ => s }));

        static readonly Dictionary<(Type, string), Slot> found = new();
        public static Slot Property(Type type, string name)
        {
            if (found.TryGetValue((type, name), out var s)) return s;
            s = new Slot { Name = name };
            if (renamed.TryGetValue(name, out var r)) { s.Of = r.Of; s.Change = r.Change; s.Type = r.From ?? r.Of.PropertyType; }
            else if (name.IndexOf('.') is > 0 and var dot)
            {
                var owner = Element(name[..dot]); s.Of = owner.GetField(name[(dot + 1)..] + "Property", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) as AvaloniaProperty;
            }
            else if (typeof(AvaloniaObject).IsAssignableFrom(type)) s.Of = AvaloniaPropertyRegistry.Instance.FindRegistered(type, name);
            if (s.Of is { IsReadOnly: true } && r.Of == null) s.Of = null;
            if (s.Of == null)
            {
                for (var t = type; t != null && s.Plain == null; t = t.BaseType) s.Plain = (MemberInfo)t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) ?? t.GetField(name);
                if (s.Plain == null) throw new LayoutException(type.Name + " has no " + name);
                s.Type = s.Plain is PropertyInfo p ? p.PropertyType : ((FieldInfo)s.Plain).FieldType;
            }
            s.Type ??= s.Of.PropertyType; return found[(type, name)] = s;
        }

        // A scroll bar's track knows the bar's numbers by itself in WPF; here it is told them.
        public static void TrackFollows(Build b, object o)
        {
            var t = (Track)o;
            foreach (var (to, from) in new (AvaloniaProperty, string)[] { (Track.MinimumProperty, "Minimum"), (Track.MaximumProperty, "Maximum"), (Track.ViewportSizeProperty, "ViewportSize"), (Track.OrientationProperty, "Orientation") })
                if (AvaloniaPropertyRegistry.Instance.FindRegistered(b.Owner.GetType(), from) is { } p) t.Bind(to, b.Owner.GetObservable(p), BindingPriority.Template);
            t.Bind(Track.ValueProperty, new Binding("Value") { Source = b.Owner, Mode = BindingMode.TwoWay, Priority = BindingPriority.Template });
        }
    }
}
