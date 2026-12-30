// WPF's triggers: while a property (Trigger) or a value of the row (DataTrigger) is as asked, values are put on elements.
// When two triggers that are on set the same value, the one written last wins, as in WPF.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Ltl
{
    sealed class XamlTriggers
    {
        sealed class One { public string Property, Source, Want; public Bound Data; public bool Row; public List<XamlFile.Set> Sets; public Slide Slide; }
        // (the one moving part in the layouts: a bar that slides along while a total is not known)
        sealed class Slide { public string Target, Property; public double From, To; public TimeSpan Time; public IEasingFunction Ease; }
        readonly List<One> all = new();

        public XamlTriggers(XamlFile file, XElement e, Type type, Func<string, Type> kinds)
        {
            foreach (var t in e?.Elements() ?? Enumerable.Empty<XElement>())
            {
                var one = new One { Want = (string)t.Attribute("Value"), Sets = file.Setters(t, type, kinds).ToList() };
                if (one.Want == "{x:Null}") one.Want = null;
                if (t.Name.LocalName == "Trigger") { one.Property = (string)t.Attribute("Property"); one.Source = (string)t.Attribute("SourceName"); }
                else if (t.Name.LocalName == "DataTrigger") { var m = XamlValues.Markup((string)t.Attribute("Binding")); if (m.More.TryGetValue("Path", out var p) && p == "(ItemsControl.AlternationIndex)") one.Row = true; else one.Data = XamlValues.Binding(m); }
                else throw new LayoutException(t.Name.LocalName);
                var story = t.Descendants().FirstOrDefault(d => d.Name.LocalName == "Storyboard"); if (story != null) one.Slide = Read(story);
                all.Add(one);
            }
        }
        static Slide Read(XElement s)
        {
            var a = s.Elements().Single(); if ((string)s.Attribute("RepeatBehavior") != "Forever" || a.Name.LocalName != "DoubleAnimation") throw new LayoutException("this Storyboard");
            var ease = a.Descendants().FirstOrDefault(d => d.Name.LocalName == "SineEase");
            double Num(string n) => double.Parse((string)a.Attribute(n), CultureInfo.InvariantCulture);
            return new Slide { Target = (string)a.Attribute("Storyboard.TargetName"), Property = (string)a.Attribute("Storyboard.TargetProperty"), From = Num("From"), To = Num("To"), Time = TimeSpan.Parse((string)a.Attribute("Duration"), CultureInfo.InvariantCulture),
                Ease = ease == null ? null : new SineEase { EasingMode = Enum.Parse<EasingMode>((string)ease.Attribute("EasingMode")) } };
        }

        // The triggers in force on a control's template (a new template ends the old one's).
        static readonly AttachedProperty<Running> RunningProperty = AvaloniaProperty.RegisterAttached<XamlTriggers, StyledElement, Running>("Running");
        public void Start(Build b, StyledElement of, UIElement root)
        {
            if (ReferenceEquals(of, b.Owner)) { of.GetValue(RunningProperty)?.Stop(); of.SetValue(RunningProperty, null); }
            if (all.Count == 0) return;
            var r = new Running(all, b, of, root); if (ReferenceEquals(of, b.Owner)) of.SetValue(RunningProperty, r);
        }
        public void Start(Build b, StyledElement of, StyledElement root) => Start(b, of, (UIElement)root);

        // One element's (or one template's) triggers at work.
        sealed class Running
        {
            sealed class Cell { public object On; public Slot Slot; public readonly List<(int Index, Given Value)> By = new(); public int Now = -1; public IDisposable Off; }
            readonly List<Cell> cells = new(); readonly List<Action> ends = new(); readonly bool[] on; readonly List<One> all; readonly Build b; readonly UIElement root; bool ready;
            public Running(List<One> all, Build b, StyledElement of, UIElement root)
            {
                this.all = all; this.b = b; this.root = root; on = new bool[all.Count];
                for (int i = 0; i < all.Count; i++)
                {
                    foreach (var s in all[i].Sets)
                    {
                        object target = s.Target == null ? of : b.Names.Find(s.Target) ?? throw new LayoutException("no element named " + s.Target);
                        var c = cells.FirstOrDefault(x => ReferenceEquals(x.On, target) && x.Slot == s.Slot); if (c == null) cells.Add(c = new Cell { On = target, Slot = s.Slot });
                        c.By.Add((i, s.Value));
                    }
                    Watch(i, all[i], all[i].Source == null ? of : (StyledElement)b.Names.Find(all[i].Source));
                }
                ready = true; Apply();
            }
            void Is(int i, object v)
            {
                bool now = all[i].Want == null ? v == null || v == AvaloniaProperty.UnsetValue : string.Equals(System.Convert.ToString(v, CultureInfo.InvariantCulture), all[i].Want, StringComparison.OrdinalIgnoreCase);
                if (now == on[i]) return; on[i] = now;
                if (all[i].Slide is { } s)
                {
                    var t = (AvaloniaObject)b.Names.Find(s.Target); var p = XamlNames.Property(t.GetType(), s.Property).Of;
                    if (now) t.BeginAnimation(p, new DoubleAnimation(s.From, s.To, s.Time) { EasingFunction = s.Ease, RepeatBehavior = RepeatBehavior.Forever, While = root }); else { t.BeginAnimation(p, null); t.SetValue(p, s.From); }
                }
                if (ready) Apply();
            }
            void Apply()
            {
                foreach (var c in cells)
                {
                    int win = -1; for (int k = 0; k < c.By.Count; k++) if (on[c.By[k].Index]) win = k;
                    if (win == c.Now) continue; var off = c.Off; c.Now = win;
                    c.Off = win < 0 ? null : c.By[win].Value.Put(b, c.On, c.Slot, BindingPriority.StyleTrigger); off?.Dispose();   // (the new one first: nothing shows in between)
                }
            }
            public void Stop() { foreach (var e in ends) e(); ends.Clear(); ready = false; for (int i = 0; i < on.Length; i++) Is(i, AvaloniaProperty.UnsetValue); foreach (var c in cells) c.Off?.Dispose(); cells.Clear(); }

            void Watch(int i, One t, StyledElement e)
            {
                if (t.Row) { EventHandler<Avalonia.LogicalTree.LogicalTreeAttachmentEventArgs> placed = (s, a) => Is(i, Look.RowOf((UIElement)e)); e.AttachedToLogicalTree += placed; ends.Add(() => e.AttachedToLogicalTree -= placed); return; }
                if (t.Data != null)
                {
                    var probe = Look.Probe(e); var bound = e.Bind(probe, t.Data.Make(b, e, BindingPriority.LocalValue)); Follow(i, e, () => e.GetValue(probe), probe); ends.Add(() => { bound.Dispose(); Look.Release(e, probe); }); return;
                }
                switch (t.Property)
                {
                    case "IsHighlighted" when e is MenuItem: Follow(i, e, () => ((MenuItem)e).IsSelected, MenuItem.IsSelectedProperty); break;
                    case "IsHighlighted": Follow(i, e, () => ((InputElement)e).IsPointerOver || ((InputElement)e).IsFocused, InputElement.IsPointerOverProperty, InputElement.IsFocusedProperty); break;
                    case "HasItems": Follow(i, e, () => ((ItemsControl)e).ItemCount > 0, ItemsControl.ItemCountProperty); break;
                    case "IsCheckable": Follow(i, e, () => ((MenuItem)e).ToggleType != MenuItemToggleType.None, MenuItem.ToggleTypeProperty); break;
                    // (WPF turns a scroll bar off when there is nothing to scroll)
                    case "IsEnabled" when e is ScrollBar b: Follow(i, e, () => b.IsEffectivelyEnabled && b.Maximum > b.Minimum, InputElement.IsEffectivelyEnabledProperty, RangeBase.MaximumProperty, RangeBase.MinimumProperty); break;
                    case "IsEnabled": Follow(i, e, () => ((InputElement)e).IsEffectivelyEnabled, InputElement.IsEffectivelyEnabledProperty); break;
                    case "IsDragging":
                        System.Collections.Specialized.NotifyCollectionChangedEventHandler h = (s, a) => Is(i, e.Classes.Contains(":pressed")); e.Classes.CollectionChanged += h; ends.Add(() => e.Classes.CollectionChanged -= h); break;
                    default: var p = XamlNames.Property(e.GetType(), t.Property).Of; Follow(i, e, () => e.GetValue(p), p); break;
                }
            }
            void Follow(int i, AvaloniaObject o, Func<object> now, params AvaloniaProperty[] when)
            {
                EventHandler<AvaloniaPropertyChangedEventArgs> h = (s, a) => { if (Array.IndexOf(when, a.Property) >= 0) Is(i, now()); };
                o.PropertyChanged += h; ends.Add(() => o.PropertyChanged -= h); Is(i, now());
            }
        }
    }
}
