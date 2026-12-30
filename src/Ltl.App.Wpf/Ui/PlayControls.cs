// The controls of Play's settings (see PlaySettings.cs): a list, a row of choices, a switch, a number with - and +, a text box.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ltl
{
    public partial class MainUi
    {
        // ---- the controls (both the main settings and Advanced) ----
        void SetValue(PlaySet row, string v)
        {
            // (picking the default itself means "pass nothing of your own": the row goes back to the build's)
            // (motion blur turned on is kept as picked: Play turns off a blur nobody picked)
            if (row.Own == "" && row.Key != blurKey && row.Dflt != null && SameVal(v, row.Dflt)) v = "";
            row.Value = v; win.Dispatcher.BeginInvoke(new Action(SafeRefresh));
        }
        FrameworkElement DropFor(PlaySet row, List<KeyValuePair<string, string>> opts, double width)
        {
            var cb = new ComboBox { Style = (Style)win.FindResource("Drop"), Width = width, MinWidth = 0 };
            var list = opts.Select(o => new KeyValuePair<string, string>(o.Key, o.Value + (row.Dflt != null && SameVal(o.Key, row.Dflt) ? " (Default)" : ""))).ToList();
            if (row.Dflt == null || !opts.Any(o => SameVal(o.Key, row.Dflt))) list.Insert(0, new KeyValuePair<string, string>("", DefaultText(row)));
            var eff = row.Value != "" || (row.IsChanged && list.Any(o => o.Key == "")) ? row.Value : row.Dflt ?? "";   // (nothing picked over the build's own: a graphics card of the system's choice)
            int at = list.FindIndex(o => SameVal(o.Key, eff)); if (at < 0 && row.Value == "") at = 0;
            if (at < 0) { list.Add(new KeyValuePair<string, string>(row.Value, ValueText(row, row.Value))); at = list.Count - 1; }
            foreach (var o in list) cb.Items.Add(new ComboBoxItem { Content = o.Value, Tag = o.Key });
            cb.SelectedIndex = at;
            cb.SelectionChanged += (s, e) => { if (cb.SelectedItem is ComboBoxItem it) SetValue(row, (string)it.Tag); };
            return cb;
        }
        FrameworkElement SegsFor(PlaySet row, List<KeyValuePair<string, string>> opts, bool tagDefault = true)
        {
            var bar = new Border { Background = Brush("#0F0D14"), BorderBrush = Brush("#2A2533"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(2) };
            var sp = new StackPanel { Orientation = Orientation.Horizontal }; bar.Child = sp; var group = "seg-" + row.Key + "-" + Guid.NewGuid().ToString("N");
            var eff = row.Value != "" ? row.Value : row.Dflt;
            if (!string.IsNullOrEmpty(eff) && !opts.Any(o => SameVal(o.Key, eff))) opts = opts.Concat(new[] { new KeyValuePair<string, string>(eff, ValueText(row, eff)) }).ToList();   // (a value of the build's own that is none of these, as a 144 fps cap: shown too, or nothing would be lit)
            bool tagged = tagDefault && row.Dflt != null && opts.Any(o => SameVal(o.Key, row.Dflt));
            foreach (var o in opts)
            {
                bool isDef = row.Dflt != null && SameVal(o.Key, row.Dflt);
                object content = o.Value;
                if (tagged)
                {
                    var st = new StackPanel(); st.Children.Add(new TextBlock { Text = o.Value, HorizontalAlignment = HorizontalAlignment.Center });
                    st.Children.Add(new TextBlock { Text = isDef ? "Default" : " ", FontSize = 9, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, 0) });
                    content = st;
                }
                var rb = new RadioButton { Style = (Style)win.FindResource("Opt"), Content = content, GroupName = group, IsChecked = eff != null && SameVal(eff, o.Key), ToolTip = isDef ? o.Value + ": what the game uses when Play passes nothing" : null };
                if (tagged) rb.Height = 36;
                rb.Checked += (s, e) => { if (!(row.Value != "" ? SameVal(row.Value, o.Key) : row.Dflt != null && SameVal(row.Dflt, o.Key))) SetValue(row, o.Key); }; sp.Children.Add(rb);
            }
            if (row.Value == "" && !tagged) bar.ToolTip = DefaultText(row) + " until you pick one";
            return bar;
        }
        // (a build that takes only words, on and off, is given its words: 1 and 0 where it told none)
        FrameworkElement SwitchFor(PlaySet row, string onVal = null, string offVal = null)
        {
            string word(string rx, string none) => row.Info?.Choices.Select(c => c.Key).FirstOrDefault(k => Regex.IsMatch(k, rx, RegexOptions.IgnoreCase)) ?? none;
            onVal ??= word("^(1|on|true|yes)$", "1"); offVal ??= word("^(0|off|false|no)$", "0");
            var eff = row.Value != "" ? row.Value : row.Dflt ?? "";
            var cb = new CheckBox { Style = (Style)win.FindResource("Switch"), IsChecked = Regex.IsMatch(eff, "^(1|on|true|yes)$", RegexOptions.IgnoreCase), ToolTip = DefaultText(row) };
            cb.Checked += (s, e) => SetValue(row, onVal); cb.Unchecked += (s, e) => SetValue(row, offVal); return cb;
        }
        FrameworkElement StepperFor(PlaySet row, bool isInt)
        {
            var eff = row.Value != "" ? row.Value : row.Dflt ?? "";
            var g = new Border { Background = Brush("#0F0D14"), BorderBrush = Brush("#2A2533"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Height = 30 };
            var dp = new DockPanel(); g.Child = dp;
            var box = new TextBox { Text = row.Value, Width = 64, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brush("#EEE8F2"), CaretBrush = Brush("#EEE8F2"), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12 };
            var ph = new TextBlock { Text = eff == "" ? "auto" : eff, Foreground = Brush("#7E7590"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Visibility = row.Value == "" ? Visibility.Visible : Visibility.Collapsed };
            Func<string, Button> btn = t => new Button { Style = (Style)win.FindResource("Tool"), Content = new TextBlock { Text = t, FontSize = 14, Foreground = Brush("#B5ACC4") }, Width = 26, Height = 28, Padding = new Thickness(0), Margin = new Thickness(0), Focusable = false };
            var minus = btn("−"); var plus = btn("+"); DockPanel.SetDock(minus, Dock.Left); DockPanel.SetDock(plus, Dock.Right);
            Action<int> step = dir =>
            {
                double cur = U.TryD(box.Text.Trim() != "" ? box.Text : row.Dflt, out var c) ? c : 0;   // (the number being typed: the buttons take no focus, so it is not in the row yet)
                double st = isInt ? Math.Max(1, Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, Math.Abs(cur)))) - 1)) : Math.Abs(cur) < 2 ? 0.05 : Math.Abs(cur) < 20 ? 0.5 : 5;
                var nv = Math.Round(cur + dir * st, isInt ? 0 : 3); box.Text = nv.ToString(isInt ? "0" : "0.###", U.Inv); typed = null; SetValue(row, box.Text);
            };
            minus.Click += (s, e) => step(-1); plus.Click += (s, e) => step(1);
            Typing(box, () => { typed = null; var t = box.Text.Trim(); if (box.Text == row.Value) return; if (t == "") SetValue(row, row.Own); else if (U.TryD(t, out var typedIn) && double.IsFinite(typedIn) && (!isInt || typedIn == Math.Floor(typedIn))) SetValue(row, t); else { box.Text = row.Value; Toast("Not saved: " + t, isInt ? "This setting takes whole numbers only" : "This setting takes a number", WarnC, null); } });
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Keyboard.ClearFocus(); win.Focus(); } };
            box.TextChanged += (s, e) => ph.Visibility = box.Text == "" ? Visibility.Visible : Visibility.Collapsed;
            var mid = new Grid(); mid.Children.Add(box); mid.Children.Add(ph);
            dp.Children.Add(minus); dp.Children.Add(plus); dp.Children.Add(mid);
            g.ToolTip = DefaultText(row) + "\n−/+ step it, or type a number";
            return g;
        }
        FrameworkElement TextFor(PlaySet row)
        {
            var grid = new Grid { Width = 160, Height = 30 };
            var box = new TextBox { Text = row.Value, Background = Brush("#0F0D14"), BorderBrush = Brush("#2A2533"), Foreground = Brush("#EEE8F2"), CaretBrush = Brush("#EEE8F2"), Padding = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12 };
            var ph = new TextBlock { Text = DefaultText(row), Foreground = Brush("#7E7590"), FontSize = 12, Margin = new Thickness(9, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = row.Value == "" ? Visibility.Visible : Visibility.Collapsed };
            box.TextChanged += (s, e) => ph.Visibility = box.Text == "" ? Visibility.Visible : Visibility.Collapsed;
            Typing(box, () => { typed = null; if (box.Text != row.Value) SetValue(row, box.Text.Trim() == "" ? row.Own : box.Text); });   // (emptied: what stands there greyed, the build's own)
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Keyboard.ClearFocus(); win.Focus(); } };
            grid.Children.Add(box); grid.Children.Add(ph); return grid;
        }
        // The right control for what the setting is.
        FrameworkElement ControlFor(PlaySet row, bool tagDefault = true)
        {
            var i = row.Info; var kind = i?.Kind ?? "text";
            if (kind == "bool") return SwitchFor(row);
            if (kind == "choice" && i.Choices.Count > 0)
                return i.Choices.Count <= 4 && i.Choices.All(c => c.Value.Length <= 9) ? SegsFor(row, i.Choices, tagDefault) : DropFor(row, i.Choices, i.Choices.Any(c => c.Value.Length > 18) ? 250 : 170);
            if (kind == "int" || kind == "float") return StepperFor(row, kind == "int");
            return TextFor(row);
        }
    }
}
