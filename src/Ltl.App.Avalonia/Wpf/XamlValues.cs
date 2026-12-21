// What an attribute in a layout holds: a plain value, or one of WPF's {...} forms. (Read by Xaml.cs.)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Ltl
{
    // A value to be put on an element. (Put returns what takes it off again, for a trigger that ends.)
    abstract class Given { public abstract IDisposable Put(Build b, object on, Slot to, BindingPriority at); }

    sealed class Fixed(Func<Build, object> give) : Given
    {
        public object Give(Build b) => give(b);
        public override IDisposable Put(Build b, object on, Slot to, BindingPriority at) => to.Set(on, give(b), at);
    }

    // {Binding ...}: from the row the element shows, its template's control, an element above it or a named one.
    sealed class Bound(string path, BindingMode mode, string element, bool owner, Type above) : Given
    {
        public BindingBase Make(Build b, object on, BindingPriority at)
        {
            var from = new Binding(XamlNames.Path(path ?? "")) { Mode = mode, Priority = at };
            if (element != null) from.Source = b.Names.Find(element) ?? throw new LayoutException("no element named " + element);
            else if (owner) from.Source = b.Owner;
            else if (above != null) from.RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = above, Tree = TreeType.Visual };
            else if (on is not StyledElement) { from.Source = b.Host; from.Path = "DataContext" + (from.Path == "" ? "" : "." + from.Path); }   // (a column or a transform shows no row itself: its element's)
            return from;
        }
        public override IDisposable Put(Build b, object on, Slot to, BindingPriority at)
        {
            if (element != null) { b.Later(() => ((AvaloniaObject)on).Bind(to.Of, Make(b, on, at))); return null; }
            return ((AvaloniaObject)on).Bind(to.Of, Make(b, on, at));
        }
    }

    // {TemplateBinding ...}: a value of the control the template is for.
    sealed class FromOwner(string name) : Given
    {
        public override IDisposable Put(Build b, object on, Slot to, BindingPriority at)
        {
            var t = (AvaloniaObject)on;
            if (name is "ActualWidth" or "ActualHeight") return t.Bind(to.Of, b.Owner.GetObservable(Visual.BoundsProperty, r => (object)(name == "ActualWidth" ? r.Width : r.Height)), at);
            var from = XamlNames.Property(b.Owner.GetType(), name).Of;
            if (from == Popup.IsOpenProperty || to.Of == Popup.IsOpenProperty) return t.Bind(to.Of, new Binding(from.Name) { Source = b.Owner, Mode = BindingMode.TwoWay, Priority = at });   // (closed by a click elsewhere: the control has to know)
            return t.Bind(to.Of, to.Type == typeof(string) ? b.Owner.GetObservable(from, v => (object)v?.ToString()) : b.Owner.GetObservable(from), at);
        }
    }

    // {DynamicResource ...}: a value that may change while the window is open.
    sealed class Resourced(string key) : Given
    {
        public override IDisposable Put(Build b, object on, Slot to, BindingPriority at) => ((AvaloniaObject)on).Bind(to.Of, ((IResourceHost)(on as StyledElement ?? b.Host)).GetResourceObservable(key), at);
    }

    static class XamlValues
    {
        public static Given Read(string text, Slot slot, XamlFile file)
        {
            if (!text.StartsWith('{') || text.StartsWith("{}"))
            {
                if (text.StartsWith("{}")) text = text[2..];
                var type = slot.Type; bool own = typeof(AvaloniaObject).IsAssignableFrom(type) && !typeof(IBrush).IsAssignableFrom(type); object one = own ? null : slot.From(Convert(text, type));
                return new Fixed(_ => own ? slot.From(Convert(text, type)) : one);
            }
            var m = Markup(text);
            switch (m.Name)
            {
                case "x:Null": return new Fixed(_ => null);
                case "StaticResource": { var v = file.Resource(m.First); return new Fixed(_ => v); }
                case "DynamicResource": return new Resourced(m.First);
                case "TemplateBinding": return new FromOwner(m.First);
                case "Binding": return Binding(m);
            }
            throw new LayoutException("{" + m.Name + "}");
        }
        public static Bound Binding((string Name, string First, Dictionary<string, string> More) m)
        {
            string path = m.First; var mode = BindingMode.Default; string element = null; bool owner = false; Type above = null;
            foreach (var (k, v) in m.More)
                switch (k)
                {
                    case "Path": path = v; break;
                    case "Mode": mode = Enum.Parse<BindingMode>(v); break;
                    case "ElementName": element = v; break;
                    case "RelativeSource":
                        var r = Markup(v); if (r.First == "TemplatedParent") owner = true; else if (r.More.TryGetValue("AncestorType", out var a)) above = XamlNames.Element(a.StartsWith('{') ? Markup(a).First : a); else throw new LayoutException(v);
                        break;
                    default: throw new LayoutException("Binding " + k);
                }
            return new Bound(path, mode, element, owner, above);
        }

        // {Name first, key=value, key={...}}
        public static (string Name, string First, Dictionary<string, string> More) Markup(string s)
        {
            s = s.Trim()[1..^1].Trim(); int sp = s.IndexOf(' '); string name = sp < 0 ? s : s[..sp], rest = sp < 0 ? "" : s[sp..]; string first = null; var more = new Dictionary<string, string>();
            int depth = 0, from = 0;
            for (int i = 0; i <= rest.Length; i++)
            {
                if (i < rest.Length && rest[i] == '{') depth++; else if (i < rest.Length && rest[i] == '}') depth--;
                if (i < rest.Length && (rest[i] != ',' || depth > 0)) continue;
                var part = rest[from..i].Trim(); from = i + 1; if (part == "") continue;
                int eq = part.IndexOf('='), brace = part.IndexOf('{');
                if (eq < 0 || (brace >= 0 && brace < eq)) first = part; else more[part[..eq].Trim()] = part[(eq + 1)..].Trim();
            }
            return (name, first, more);
        }

        static double Number(string s) => s.Trim() == "Auto" ? double.NaN : double.Parse(s, CultureInfo.InvariantCulture);
        static double[] Numbers(string s) => s.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(Number).ToArray();
        public static object Convert(string s, Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            if (t == typeof(string) || t == typeof(object)) return s;
            if (t == typeof(double)) return Number(s);
            if (t == typeof(int)) return int.Parse(s, CultureInfo.InvariantCulture);
            if (t == typeof(bool)) return bool.Parse(s);
            if (t == typeof(Thickness)) { var n = Numbers(s); return n.Length == 1 ? new Thickness(n[0]) : n.Length == 2 ? new Thickness(n[0], n[1]) : new Thickness(n[0], n[1], n[2], n[3]); }
            if (t == typeof(CornerRadius)) { var n = Numbers(s); return n.Length == 1 ? new CornerRadius(n[0]) : new CornerRadius(n[0], n[1], n[2], n[3]); }
            if (t == typeof(Color)) return Color.Parse(s);
            if (typeof(IBrush).IsAssignableFrom(t)) return new SolidColorBrush(Color.Parse(s));
            if (t == typeof(GridLength)) return GridLength.Parse(s);
            if (t == typeof(FontFamily)) return new FontFamily(s);
            if (t == typeof(Cursor)) return Cursors.Named(s);
            if (t == typeof(Geometry)) return Geometry.Parse(s);
            if (t == typeof(RelativePoint)) { var n = Numbers(s); return new RelativePoint(n[0], n[1], RelativeUnit.Relative); }
            if (t == typeof(Rect)) { var n = Numbers(s); return new Rect(n[0], n[1], n[2], n[3]); }
            if (t == typeof(TextTrimming)) return TextTrimming.Parse(s);
            if (t == typeof(AvaloniaList<double>)) return new AvaloniaList<double>(Numbers(s));
            if (t == typeof(PlacementMode)) return typeof(PlacementMode).GetField(s, BindingFlags.Public | BindingFlags.Static)?.GetValue(null) ?? throw new LayoutException("Placement " + s);
            if (t.IsEnum) return Enum.TryParse(t, s, out var e) ? e : throw new LayoutException(t.Name + " " + s);
            throw new LayoutException("a " + t.Name + " from the text " + s);
        }
    }
}
