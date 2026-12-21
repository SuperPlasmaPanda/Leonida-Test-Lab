// Reads the screens' own .xaml files (Ltl.App.Wpf/Ui), which are written in WPF's language, and makes them out of Avalonia's
// controls. So both apps have one set of layouts, as they have one set of screens.
//   Xaml.cs         a file: its elements, resources, styles and templates (this file)
//   XamlValues.cs   what an attribute can hold: a text, {Binding}, {TemplateBinding}, {StaticResource}, {DynamicResource}
//   XamlNames.cs    WPF's element and property names, and what each is here
//   XamlTriggers.cs WPF's triggers
// A layout is read once into a list of steps ("Maker"); a template runs its steps for every control that uses it.
// A name this reader does not know stops it with the name in the message: nothing in a layout is left out silently.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Metadata;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace Ltl
{
    sealed class LayoutException(string what) : Exception("Layout: " + what);

    static class XamlReader
    {
        public static object Parse(string xaml)
        {
            Look.Ready();
            var root = XDocument.Parse(xaml.TrimStart('\uFEFF'), LoadOptions.PreserveWhitespace).Root;
            var made = new Build { Names = new NameScope(), At = BindingPriority.LocalValue };
            var o = new XamlFile().Object(root, null)(made);
            if (o is StyledElement e) { NameScope.SetNameScope(e, made.Names); }
            made.Finish(); return o;
        }
    }

    // One run of a layout's steps: the names given so far, the control whose template this is, and how strong its values are.
    sealed class Build
    {
        public INameScope Names; public TemplatedControl Owner; public BindingPriority At; public StyledElement Host;
        readonly List<Action> later = new();
        public void Later(Action a) => later.Add(a);   // (once every element is there: a binding to an element named further down)
        public void Finish() { foreach (var a in later) a(); later.Clear(); }
    }
    delegate object Maker(Build b);

    sealed class XamlFile
    {
        const string X = "http://schemas.microsoft.com/winfx/2006/xaml";
        internal static string Key(XElement e, string name) => (string)e.Attribute(XName.Get(name, X));
        readonly List<Dictionary<object, object>> scopes = new();   // (the resources around the element being read, the nearest last)
        Type template;   // (the control the template being read is for)

        public object Resource(string key)
        {
            for (int i = scopes.Count - 1; i >= 0; i--) if (scopes[i].TryGetValue(key, out var v)) return v;
            return Avalonia.Application.Current.TryGetResource(key, ThemeVariant.Dark, out var a) ? a : throw new LayoutException("no resource named " + key);
        }
        // The look a control has where the Lab gives it none (Base.axaml, over Avalonia's own plain theme).
        internal static ControlTheme BaseLook(Type t)
        {
            foreach (var s in Avalonia.Application.Current.Styles.Reverse()) if (s.TryGetResource(t, ThemeVariant.Dark, out var v) && v is ControlTheme c) return c;
            return null;
        }

        // ---------------- an element ----------------
        public Maker Object(XElement e, Type forList)
        {
            string name = e.Name.LocalName;
            switch (name)
            {
                case "ControlTemplate": { var t = Template(e); return _ => t; }
                case "DataTemplate": { var t = Data(e); return _ => t; }
                case "ItemsPanelTemplate": { var t = Panel(Object(e.Elements().Single(), null)); return _ => t; }
                case "Style": { var t = Style(e); return _ => t; }
                case "ResourceDictionary": return Dictionary(e);
                case "GridLength": case "Visibility": { var v = XamlValues.Convert(e.Value.Trim(), name == "GridLength" ? typeof(GridLength) : typeof(Visibility)); return _ => v; }
            }
            var type = XamlNames.Element(name);
            if ((string)e.Attribute("IsItemsHost") == "True") return ItemsHost(e);
            var made = XamlNames.Made(type, template); return Fill(e, type, () => Activator.CreateInstance(made));
        }

        // The panel that holds a control's items: Avalonia keeps its place with an ItemsPresenter, which makes the panel.
        Maker ItemsHost(XElement e)
        {
            var copy = new XElement(e); copy.Attribute("IsItemsHost").Remove(); var panel = Panel(Object(copy, null));
            return b => { var p = new ItemsPresenter { Name = "PART_ItemsPresenter" }; p.SetValue(ItemsPresenter.ItemsPanelProperty, panel, b.At); b.Names.Register(p.Name, p); return p; };
        }
        static ITemplate<Panel> Panel(Maker make) => new FuncTemplate<Panel>(() => { var b = new Build { Names = new NameScope(), At = BindingPriority.Template }; var p = (Panel)make(b); b.Finish(); return p; });

        // An element's attributes and children, as steps.
        Maker Fill(XElement e, Type type, Func<object> create)
        {
            var steps = new List<Action<Build, object>>(); bool scoped = false;
            // its resources first: everything under it may use them
            var res = e.Elements().FirstOrDefault(c => c.Name.LocalName.EndsWith(".Resources"));
            if (res != null)
            {
                scoped = true; var own = Resources(res);
                steps.Add((b, o) => { var d = ((StyledElement)o).Resources; foreach (var r in own) d[r.Key] = r.Value; });
            }
            string id = Key(e, "Name");
            if (type == typeof(ContentPresenter)) steps.Add(Presenter(e));
            if (type == typeof(Avalonia.Controls.Primitives.Track)) steps.Add(XamlNames.TrackFollows);
            foreach (var a in e.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name.Namespace == XNamespace.None).OrderBy(a => a.Name.LocalName == "Value"))   // (a value last: it is kept within the limits set beside it)
            {
                if (XamlNames.Needless.Contains(a.Name.LocalName) || a.Name.LocalName == "ContentSource") continue;
                var slot = XamlNames.Property(type, a.Name.LocalName); var value = XamlValues.Read(a.Value, slot, this);
                steps.Add((b, o) => value.Put(b, o, slot, b.At));
            }
            foreach (var c in e.Elements().Where(c => c.Name.LocalName.Contains('.') && c != res)) steps.Add(Member(c, type));
            var inside = Children(e, type); if (inside != null) steps.Add(inside);
            if (scoped) scopes.RemoveAt(scopes.Count - 1);

            bool popup = type == typeof(Popup) && template != null && (typeof(ComboBox).IsAssignableFrom(template) || typeof(MenuItem).IsAssignableFrom(template)); bool inMenu = template == typeof(MenuItem);
            return b =>
            {
                var o = create(); var was = b.Host; if (o is StyledElement h) b.Host = h;
                if (id != null) { if (o is StyledElement s) s.Name = id; b.Names.Register(id, o); }
                if (popup && id != "PART_Popup") b.Names.Register("PART_Popup", o);   // (the name the control itself looks for)
                foreach (var step in steps) step(b, o);
                b.Host = was; return o;
            };
        }

        // <Button.Template>, <Grid.ColumnDefinitions>, <Border.Background> ...
        Action<Build, object> Member(XElement c, Type type)
        {
            string name = c.Name.LocalName; name = name[(name.IndexOf('.') + 1)..];
            if (name is "ColumnDefinitions" or "RowDefinitions")
            {
                var each = c.Elements().Select(x => Object(x, null)).ToList();
                return (b, o) => { foreach (var m in each) if (name[0] == 'C') ((Grid)o).ColumnDefinitions.Add((ColumnDefinition)m(b)); else ((Grid)o).RowDefinitions.Add((RowDefinition)m(b)); };
            }
            var only = c.Elements().Single();
            if (name == "Style" && only.Name.LocalName == "Style") return OwnStyle(only, type);
            if (name == "WindowChrome") { var chrome = Object(only, null); return (b, o) => WindowChrome.SetWindowChrome((Window)o, (WindowChrome)chrome(b)); }
            var slot = XamlNames.Property(type, name); var make = Object(only, null);
            return (b, o) => slot.Set(o, make(b), b.At);
        }

        // What stands between an element's tags: its children, its one child, its text.
        Action<Build, object> Children(XElement e, Type type)
        {
            if (typeof(TextBlock).IsAssignableFrom(type) || typeof(Span).IsAssignableFrom(type)) return Inlines(e);
            var kids = e.Elements().Where(c => !c.Name.LocalName.Contains('.')).ToList();
            if (kids.Count == 0)
            {
                var text = string.Concat(e.Nodes().OfType<XText>().Select(t => t.Value)).Trim(); if (text == "") return null;
                if (!typeof(ContentControl).IsAssignableFrom(type)) throw new LayoutException("text inside " + e.Name.LocalName);
                return (b, o) => ((ContentControl)o).Content = text;
            }
            var makes = kids.Select(k => Object(k, null)).ToList();
            Action<object, object> add =
                typeof(Panel).IsAssignableFrom(type) ? (o, c) => ((Panel)o).Children.Add((UIElement)c) :
                typeof(Decorator).IsAssignableFrom(type) ? (o, c) => ((Decorator)o).Child = (UIElement)c :
                type == typeof(Viewbox) ? (o, c) => ((Viewbox)o).Child = (UIElement)c :
                type == typeof(Popup) ? (o, c) => ((Popup)o).Child = (UIElement)c :
                typeof(ItemsControl).IsAssignableFrom(type) ? (o, c) => ((ItemsControl)o).Items.Add(c) :
                typeof(ContentControl).IsAssignableFrom(type) ? (o, c) => ((ContentControl)o).Content = c :
                typeof(Avalonia.Media.GradientBrush).IsAssignableFrom(type) ? (o, c) => ((Avalonia.Media.GradientBrush)o).GradientStops.Add((GradientStop)c) :
                throw new LayoutException("children inside " + e.Name.LocalName);
            return (b, o) => { foreach (var m in makes) add(o, m(b)); };
        }

        // The pieces of a text. (Line breaks and spaces between two pieces are one space, at the ends nothing: XAML's rule.)
        Action<Build, object> Inlines(XElement e)
        {
            var parts = new List<Maker>(); bool gap = false;
            void Text(string s) { parts.Add(_ => new Run(s)); }
            foreach (var n in e.Nodes())
                if (n is XText t)
                {
                    var s = Regex.Replace(t.Value, @"\s+", " "); if (s == " ") { gap = parts.Count > 0; continue; }
                    if (parts.Count == 0) s = s.TrimStart(); else if (gap && s[0] != ' ') s = " " + s;
                    gap = s.EndsWith(' '); Text(s.TrimEnd());
                }
                else if (n is XElement c && !c.Name.LocalName.Contains('.')) { if (gap) Text(" "); gap = false; parts.Add(Object(c, null)); }
            if (parts.Count == 0) return null;
            return (b, o) =>
            {
                var to = o is TextBlock tb ? tb.Inlines : ((Span)o).Inlines;
                foreach (var m in parts) { var i = m(b); if (i is Inline r) to.Add(r); else to.Add((UIElement)i); }
            };
        }

        // The place in a template where the control's content, header or picked tab goes.
        Action<Build, object> Presenter(XElement e)
        {
            string from = (string)e.Attribute("ContentSource") ?? "Content"; var t = template; bool own = e.Attribute("Content") == null;
            return (b, o) =>
            {
                var p = (ContentPresenter)o; if (t == null || !own) return;
                p.Name = from == "SelectedContent" ? "PART_SelectedContentHost" : t == typeof(MenuItem) ? "PART_HeaderPresenter" : "PART_ContentPresenter";
                if (b.Names.Find(p.Name) == null) b.Names.Register(p.Name, p);
                foreach (var (to, what) in new[] { (ContentPresenter.ContentProperty, from), ((AvaloniaProperty)ContentPresenter.ContentTemplateProperty, from + "Template") })
                    p.Bind(to, b.Owner.GetObservable(XamlNames.Property(b.Owner.GetType(), what).Of), BindingPriority.Template);
            };
        }

        // ---------------- resources, styles, templates ----------------
        List<KeyValuePair<object, object>> Resources(XElement e)
        {
            var own = new Dictionary<object, object>(); scopes.Add(own);   // (taken off again by the element they belong to)
            var first = e.Elements().FirstOrDefault(); var from = first?.Name.LocalName == "ResourceDictionary" ? first : e;
            foreach (var r in from.Elements())
            {
                object key = Key(r, "Key"); if (key == null) key = XamlNames.Element((string)r.Attribute("TargetType") ?? throw new LayoutException("a resource without a key: " + r.Name.LocalName));
                own[key] = Object(r, null)(null);
            }
            return own.ToList();
        }
        Maker Dictionary(XElement e)
        {
            var own = Resources(e); scopes.RemoveAt(scopes.Count - 1);
            return _ => { var d = new ResourceDictionary(); foreach (var r in own) d[r.Key] = r.Value; return d; };
        }

        // A style as Avalonia's ControlTheme. One that brings no template of its own keeps the control's plain look under it.
        ControlTheme Style(XElement e)
        {
            var type = XamlNames.Element((string)e.Attribute("TargetType")); var theme = new ControlTheme(type);
            var setters = Setters(e, type).ToList();
            if ((string)e.Attribute("BasedOn") is { } on) theme.BasedOn = (ControlTheme)Resource(XamlValues.Markup(on).First);
            else if (!setters.Any(s => s.Slot.Of == TemplatedControl.TemplateProperty)) theme.BasedOn = BaseLook(type);
            foreach (var s in setters) theme.Setters.Add(s.AsSetter());
            foreach (var t in e.Elements().Where(c => c.Name.LocalName == "Style.Triggers").Elements())
            {
                if (t.Name.LocalName != "Trigger") throw new LayoutException(t.Name.LocalName + " in a named style");
                var on2 = XamlNames.Property(type, (string)t.Attribute("Property")); var want = XamlValues.Convert((string)t.Attribute("Value"), on2.Type);
                var s = new Avalonia.Styling.Style(x => x.Nesting().PropertyEquals(on2.Of, want)); foreach (var set in Setters(t, type)) s.Setters.Add(set.AsSetter());
                theme.Children.Add(s);
            }
            return theme;
        }
        internal sealed record Set(string Target, Slot Slot, Given Value)
        {
            public Avalonia.Styling.Setter AsSetter() => new(Slot.Of ?? throw new LayoutException("a style cannot set " + Slot.Name), ((Fixed)Value).Give(null));
        }
        // (kinds: the types of the elements a template's setters name)
        internal IEnumerable<Set> Setters(XElement e, Type type, Func<string, Type> kinds = null)
        {
            foreach (var s in e.Elements().Where(c => c.Name.LocalName == "Setter"))
            {
                string prop = (string)s.Attribute("Property"), target = (string)s.Attribute("TargetName"); if (XamlNames.Needless.Contains(prop)) continue;
                var slot = XamlNames.Property(target == null ? type : kinds(target), prop); var text = (string)s.Attribute("Value");
                if (text != null) { yield return new Set(target, slot, XamlValues.Read(text, slot, this)); continue; }
                var make = Object(s.Elements().Single().Elements().Single(), null); yield return new Set(target, slot, new Fixed(b => slot.From(make(b))));
            }
        }

        // A style written on the element itself: its values and triggers are put on each one made (they may read the row it shows).
        Action<Build, object> OwnStyle(XElement e, Type type)
        {
            var setters = Setters(e, type).ToList(); var triggers = new XamlTriggers(this, e.Elements().FirstOrDefault(c => c.Name.LocalName == "Style.Triggers"), type, null);
            bool plain = typeof(TemplatedControl).IsAssignableFrom(type);
            return (b, o) =>
            {
                var el = (StyledElement)o; if (plain) el.Theme = new ControlTheme(type) { BasedOn = BaseLook(type) };   // (its own style is instead of the window's one for its kind)
                foreach (var s in setters) s.Value.Put(b, o, s.Slot, BindingPriority.Style);
                triggers.Start(b, el, el);
            };
        }

        ControlTemplate Template(XElement e)
        {
            var was = template; template = (string)e.Attribute("TargetType") is { } t ? XamlNames.Element(t) : typeof(TemplatedControl);
            var body = e.Elements().Single(c => !c.Name.LocalName.Contains('.')); var make = Object(body, null);
            var triggers = new XamlTriggers(this, e.Elements().FirstOrDefault(c => c.Name.LocalName == "ControlTemplate.Triggers"), template, Kinds(body));
            template = was;
            return new FuncControlTemplate((owner, names) =>
            {
                var b = new Build { Names = names, Owner = owner, At = BindingPriority.Template };
                var root = (UIElement)make(b); b.Finish(); triggers.Start(b, owner, root); return root;
            });
        }
        IDataTemplate Data(XElement e)
        {
            var was = template; template = null;
            var body = e.Elements().Single(c => !c.Name.LocalName.Contains('.')); var make = Object(body, null);
            var triggers = new XamlTriggers(this, e.Elements().FirstOrDefault(c => c.Name.LocalName == "DataTemplate.Triggers"), typeof(ContentPresenter), Kinds(body));
            template = was;
            return new FuncDataTemplate(_ => true, (item, names) =>
            {
                var b = new Build { Names = names, At = BindingPriority.Template };
                var root = (UIElement)make(b); b.Finish(); triggers.Start(b, root, root); return root;
            }, false);
        }
        static Func<string, Type> Kinds(XElement body) => name => XamlNames.Element(body.DescendantsAndSelf().First(c => Key(c, "Name") == name).Name.LocalName);
    }
}
