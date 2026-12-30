// The settings a player changes, in cards on the Play page (see PlaySettings.cs; every other setting is under Advanced there).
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
        // The settings a player changes, in cards (Display, Picture, Controller, Overlay and effects): each row a name, a
        // one-line hint and the control; shown only when the build has that setting. A row changed from the build's own has an
        // accent stripe, and each card a Reset.
        class FriendlyRow { public string Label, Hint, Tip; public PlaySet Row; public FrameworkElement Control; public bool Changed, AtDefault, Told; public Action Reset; }   // (Told: tells something, sets nothing)
        static readonly HashSet<string> keptHints = new HashSet<string> { "Extra ray tracing (RT Ultra)", "Experimental ray tracing", "HDR" };
        static readonly Dictionary<string, string> friendlyHints = new Dictionary<string, string>
        {
            ["Console profile"] = "Series X is the full console; Series S the lighter one.",
            ["Upscaler"] = "Draws smaller, then scales up to your screen.",
            ["Render scale"] = "Lower is faster and a little softer.",
            ["Resolution"] = "The size of the picture on your screen.",
            ["Frame cap"] = "The most frames a second the game draws.",
            ["Ray Reconstruction"] = "NVIDIA's denoiser for the ray tracing. Needs DLSS.",
            ["Ray Reconstruction preset"] = "NVIDIA's model for Ray Reconstruction.",
            ["Extra ray tracing (RT Ultra)"] = "Adds ray tracing on top of the console's own.",
            ["Experimental ray tracing"] = "The ray tracing the console leaves out.",
            ["DLSS preset"] = "NVIDIA's model. Newer letters are sharper.",
            ["Frame generation"] = "Extra frames: smoother, a little more delay.",
            ["Frame generator"] = "What makes the in-between frames.",
            ["HDR"] = "Needs " + Os.Name + " in HDR mode too.",
            ["HDR peak brightness"] = "The brightest highlights, in nits.",
            ["HDR paper white"] = "How bright white menus and text are, in nits.",
            ["DualSense triggers"] = "Resistance in a DualSense's triggers.",
            ["DualSense light bar"] = "The coloured light on a DualSense.",
            ["Motion blur"] = "Blur when the camera moves.",
        };
        HashSet<string> FillFriendly(List<PlaySet> rows, KnownBuild k)
        {
            var host = E<StackPanel>("PlayFriendly"); host.Children.Clear();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            PlaySet find(string rx) { var r = rows.FirstOrDefault(x => !used.Contains(x.Key) && Regex.IsMatch(x.Key, rx, RegexOptions.IgnoreCase)); if (r != null) used.Add(r.Key); return r; }
            var cards = new List<KeyValuePair<string, List<FriendlyRow>>>();
            void card(string title) => cards.Add(new KeyValuePair<string, List<FriendlyRow>>(title, new List<FriendlyRow>()));
            void add(string label, string tip, PlaySet row, FrameworkElement control)
            {
                var hint = friendlyHints.TryGetValue(label, out var h) ? h : (row?.Info?.Hint ?? "").Split('\n')[0];
                var atDefault = row != null && (row.Value == "" || row.Dflt != null && SameVal(row.Value, row.Dflt));
                cards[cards.Count - 1].Value.Add(new FriendlyRow { Label = label, Hint = hint, Tip = tip, Row = row, Control = control, Changed = row != null && row.Value != "" && !SameVal(row.Value, row.Own != "" ? row.Own : row.Dflt ?? "\u0001"), AtDefault = atDefault && !(control is ComboBox), Reset = row == null ? null : (Action)(() => row.Value = row.Own ?? "") });
            }
            string tipOf(PlaySet r) => r.Tip;

            card("Display");
            // Console profile: Series X or S (Play passes --console; the X/S also picks the leaderboard the cards are ranked on)
            {
                var bar = new Border { Background = Brush("#0F0D14"), BorderBrush = Brush("#2A2533"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(2) };
                var sp = new StackPanel { Orientation = Orientation.Horizontal }; bar.Child = sp; bool s = Series == "S";
                foreach (var o in new[] { "X", "S" })
                {
                    var rb = new RadioButton { Style = (Style)win.FindResource("Opt"), Content = "Series " + o, GroupName = "seg-console-" + Guid.NewGuid().ToString("N"), IsChecked = (o == "S") == s };
                    rb.Checked += (s2, e2) => { var target = E<RadioButton>(o == "S" ? "PlayS" : "PlayX"); if (target.IsChecked != true) target.IsChecked = true; };
                    sp.Children.Add(rb);
                }
                cards[0].Value.Add(new FriendlyRow { Label = "Console profile", Hint = friendlyHints["Console profile"], Tip = "Which console's settings the game runs with: Series X (the default) or the lighter Series S.", Control = bar, Changed = s, AtDefault = !s, Reset = () => E<RadioButton>("PlayX").IsChecked = true });
            }
            rrInUpscaler = false;
            var up = find(SettingName.Upscaler);
            string upVal = up == null ? "" : (up.Value != "" ? up.Value : up.Dflt ?? "").ToLowerInvariant();
            if (up != null)
            {
                // by plain name, only what this build has (its settings' values, and the names its program knows)
                var names = new[] { "dlss-rr", "dlss", "dlaa", "fsr", "xess", "dittosr", "off" };
                var kind = Engine.OfExe(k.Exe); var have = new HashSet<string>(new[] { up.Own, up.Value, up.Dflt }.Where(v => !string.IsNullOrEmpty(v)).Select(v => v.ToLowerInvariant()));
                var labels = up.Info.Choices.ToDictionary(c => c.Key, c => c.Value, StringComparer.OrdinalIgnoreCase);
                string mk = ""; try { mk = Os.Cards.Main()?.Vendor ?? ""; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } bool nvidia = mk == "" || mk == "nvidia";   // (the card games draw on, by its PCI id)
                var opts = names.Where(n => have.Contains(n) || n == "off" || ExeWords.Has(k.Exe, n) || kind?.Takes(up.Key, n) == true).Select(n => new KeyValuePair<string, string>(n, (labels.TryGetValue(n, out var lb) ? lb : n) + (!nvidia && Regex.IsMatch(n, "^(dlss|dlaa)") ? "  (needs an NVIDIA card)" : ""))).ToList();
                foreach (var v in have.Where(v => !names.Contains(v))) opts.Add(new KeyValuePair<string, string>(v, v));
                rrInUpscaler = opts.Any(o => o.Key == "dlss-rr") && opts.Any(o => o.Key == "dlss");
                if (!rrInUpscaler) add("Upscaler", tipOf(up), up, DropFor(up, opts, 230));
                else
                {
                    // Ray Reconstruction is a switch of its own (Picture): the list shows DLSS for both, and keeps the switch when DLSS is picked
                    string map(string v) => v != null && v.Equals("dlss-rr", StringComparison.OrdinalIgnoreCase) ? "dlss" : v;
                    var view = new PlaySet { Key = up.Key, Info = up.Info, Name = up.Name, Tip = up.Tip, Own = map(up.Own), Dflt = map(up.Dflt), Value = map(up.Value), Last = up.Last, LastColor = up.LastColor };
                    bool rrOn = upVal == "dlss-rr";
                    view.Changed = p => { var v = p.Value; up.Value = rrOn && v.Equals("dlss", StringComparison.OrdinalIgnoreCase) ? "dlss-rr" : v; };
                    add("Upscaler", tipOf(up), up, DropFor(view, opts.Where(o => o.Key != "dlss-rr").ToList(), 230));
                    cards[0].Value.Last().Changed = up.Value != "" && !SameVal(map(up.Value), map(up.Own));
                }
            }
            var sc = find(SettingName.Scale);
            if (sc != null && !(upVal == "dlaa" || upVal == "off"))
                add("Render scale", tipOf(sc), sc, SegsFor(sc, new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("0.6667", "Quality"), new KeyValuePair<string, string>("0.58", "Balanced"), new KeyValuePair<string, string>("0.5", "Performance") }, false));
            else if (sc != null) used.Remove(sc.Key);
            // Picture shape (PictureShape.cs): 4:3 and wider through the build's built-in ultrawide add-on; then the size is the
            // add-on's and the build's own Resolution is not shown (Play leaves it unset)
            used.Add(ShapeKey); used.Add(ShapeResKey);
            bool ownRes = AddShapeRows(rows, k, PlayOverrides(k.Name), add);
            var res = find(SettingName.Resolution);
            if (res != null && ownRes)
            {
                var modes = Win32Modes().Select(m => new KeyValuePair<string, string>(m.Key, m.Value.Replace(" (native)", ""))).ToList();
                foreach (var v in new[] { res.Value, res.Dflt }) { var cur = Regex.Replace(v ?? "", @"\s*[x×]\s*", "x"); if (cur != "" && !modes.Any(o => o.Key == cur)) modes.Add(new KeyValuePair<string, string>(cur, cur.Replace("x", " × "))); }
                add("Resolution", tipOf(res), res, DropFor(res, modes, 230));
            }
            var cap = find(SettingName.Cap);
            if (cap != null)
            {
                var now = cap.Value != "" ? cap.Value : cap.Dflt ?? "";
                var unl = Community.NoCap(w => ExeWords.Has(k.Exe, w)); if (Regex.IsMatch(now, "^(unlimited|1000)$", RegexOptions.IgnoreCase)) unl = now;
                add("Frame cap", tipOf(cap), cap, SegsFor(cap, new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("30", "30"), new KeyValuePair<string, string>("40", "40"), new KeyValuePair<string, string>("60", "60"), new KeyValuePair<string, string>("120", "120"), new KeyValuePair<string, string>(unl, "Off") }, false));
            }
            card("Picture");
            FillPicture(rows, k, used, find, add, up, upVal);
            void switches(params string[][] list)
            {
                foreach (var t in list)
                {
                    var row = find(t[0]); if (row == null) continue;
                    if (row.Value != "" && !Regex.IsMatch(row.Value, "^(0|1|on|off|true|false)$", RegexOptions.IgnoreCase)) { used.Remove(row.Key); continue; }
                    row.Info.Kind = "bool"; add(t[1], tipOf(row), row, SwitchFor(row));
                }
            }
            card("Controller");
            switches(new[] { @"DS_TRIGGERS?$", "DualSense triggers" }, new[] { @"DS_LIGHT(BAR)?$", "DualSense light bar" });
            card("Overlay and effects");
            // (the Lab's overlay, the same in every build: a build's own panel is always off, Engine.OwnPanels)
            cards[cards.Count - 1].Value.Add(new FriendlyRow { Label = "Performance overlay", Hint = OverlayModes.KeyHint(OverlayMode, OverlayKey.InUse()), Told = true, Control = KeyCap(OverlayKey.InUse()),
                Tip = "The Test Lab's own readings over the game: frame rate, frame times, the graphics card and the CPU.\nThe key, and whether it shows from the start: Settings, Overlay." });
            switches(new[] { SettingName.Blur, "Motion blur" });
            // (a build without a motion blur setting gets no row: nothing to set)
            foreach (var c in cards.Where(c => c.Value.Count > 0)) host.Children.Add(FriendlyCard(c.Key, c.Value));
            return used;
        }
        static FrameworkElement KeyCap(string key) => new Border { Background = Brush("#0F0D14"), BorderBrush = Brush("#3A3346"), BorderThickness = new Thickness(1, 1, 1, 2), CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 3, 9, 3), MinWidth = 28,
            Child = new TextBlock { Text = key, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brush("#EEE8F2"), HorizontalAlignment = HorizontalAlignment.Center } };
        // One card: its heading and Reset (when something in it is changed), then its rows.
        FrameworkElement FriendlyCard(string title, List<FriendlyRow> items)
        {
            var sp = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            if (items.Any(i => i.Changed && i.Reset != null))
            {
                var reset = new TextBlock { Text = "Reset", FontSize = 11, Foreground = Brush("#FFA45C"), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Back to the build's own for everything in " + title };
                reset.MouseLeftButtonUp += (s, e) => { e.Handled = true; foreach (var i in items.Where(i => i.Changed && i.Reset != null)) i.Reset(); win.Dispatcher.BeginInvoke(new Action(SafeRefresh)); };
                DockPanel.SetDock(reset, Dock.Right); head.Children.Add(reset);
            }
            // the heading folds the card open and closed (remembered per card)
            bool open = Lab.Get("PlayCard." + title, "1") != "0";
            var chev = new TextBlock { Text = open ? "\uE70D" : "\uE76C", FontFamily = LabFont.Icons, FontSize = 9, Foreground = Brush("#8E86A0"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) };
            head.Children.Add(chev);
            var tt = new TextBlock { Text = title.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brush("#8E86A0"), VerticalAlignment = VerticalAlignment.Center };
            if (!open) { int ch = items.Count(i => i.Changed), all = items.Count(i => !i.Told); if (all > 0) tt.Inlines.Add(new Run("   " + all + " setting" + (all == 1 ? "" : "s") + (ch > 0 ? $", {ch} changed" : "")) { FontWeight = FontWeights.Normal, Foreground = Brush("#6E667E") }); }
            head.Children.Add(tt);
            var bar = new Border { Child = head, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = open ? "Click to fold " + title : "Click to open " + title };
            bar.MouseLeftButtonUp += (s, e) => { if (e.OriginalSource is TextBlock t0 && t0.Text == "Reset") return; Lab.Set("PlayCard." + title, open ? "0" : "1"); setsFor = null; win.Dispatcher.BeginInvoke(new Action(SafeRefresh)); };
            sp.Children.Add(bar);
            if (!open) return new Border { Child = sp, Background = Brush("#17141E"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 0, 8) };
            for (int n = 0; n < items.Count; n++)
            {
                var it = items[n];
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(new Border { Background = Brush(it.Changed ? "#FFA45C" : "Transparent"), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 4, 0, 4), ToolTip = it.Changed ? "Changed from the build's own" : null });
                var played = it.Row != null && it.Row.Last != "not played yet";
                var tip = it.Tip + (it.Row == null ? "" : "\n\n" + (played ? "The last Play: " + it.Row.Last.Replace("last play: ", "") : "Not played with this yet") + string.Concat((it.Row.Tip ?? "").Split('\n').Where(x => x.StartsWith("Its newest test used") || x.StartsWith("The game's log") || x.StartsWith("Play turns")).Select(x => "\n" + x)));
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 12, 0), ToolTip = tip, Background = Brushes.Transparent }; Grid.SetColumn(text, 1);
                text.Children.Add(new TextBlock { Text = it.Label, FontSize = 13, Foreground = Brush("#EEE8F2"), TextTrimming = TextTrimming.CharacterEllipsis });
                // (most names say enough: their hint goes in the tooltip; it stays under the name only where the name does not say it all, or it tells about this build)
                bool hintShown = !string.IsNullOrEmpty(it.Hint) && (it.Told || keptHints.Contains(it.Label) || !friendlyHints.TryGetValue(it.Label, out var stock) || stock != it.Hint);
                if (!hintShown && !string.IsNullOrEmpty(it.Hint)) text.ToolTip = it.Hint + "\n\n" + tip;
                if (hintShown) text.Children.Add(new TextBlock { Text = it.Hint, FontSize = 11, Foreground = Brush("#8E86A0"), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = it.Told ? TextWrapping.Wrap : TextWrapping.NoWrap, Margin = new Thickness(0, 1, 0, 0) });
                g.Children.Add(text);
                if (it.AtDefault) { var d = new TextBlock { Text = "Default", FontSize = 10, Foreground = Brush("#6E667E"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }; Grid.SetColumn(d, 2); g.Children.Add(d); }
                it.Control.VerticalAlignment = VerticalAlignment.Center; it.Control.Margin = new Thickness(0); Grid.SetColumn(it.Control, 3); g.Children.Add(it.Control);
                sp.Children.Add(new Border { Child = g, MinHeight = 42, Padding = new Thickness(0, 4, 0, 4), BorderBrush = Brush("#241F2E"), BorderThickness = new Thickness(0, 0, 0, n == items.Count - 1 ? 0 : 1) });
            }
            return new Border { Child = sp, Background = Brush("#17141E"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 8, 14, 2), Margin = new Thickness(0, 0, 0, 8) };
        }

        // Picture: the settings that change the look the most (Ray Reconstruction, ray tracing, the DLSS models, frame
        // generation, HDR), for every build that has them: found by name in its settings, its source, or its program.
        // A setting that only goes with another (an upscaler's model, HDR's brightness) shows while that one is on,
        // and is in Advanced otherwise.
        void FillPicture(List<PlaySet> rows, KnownBuild k, HashSet<string> used, Func<string, PlaySet> find, Action<string, string, PlaySet, FrameworkElement> add, PlaySet up, string upVal)
        {
            var env = (Engine.OfExe(k.Exe) ?? Engine.Victory).Env;
            PlaySet get(string rx, params string[] names)
            {
                var r = find(rx); if (r != null) return r;
                var key = srcInfo.Keys.FirstOrDefault(x => Regex.IsMatch(x, rx, RegexOptions.IgnoreCase) && (x.StartsWith("VICTORY_") || x.StartsWith(env)) && !rows.Any(y => string.Equals(y.Key, x, StringComparison.OrdinalIgnoreCase)))
                          ?? names.Select(n => env + n).FirstOrDefault(x => !rows.Any(y => string.Equals(y.Key, x, StringComparison.OrdinalIgnoreCase)) && ExeWords.Has(k.Exe, x));
                if (key == null) return null;
                var info = SettingsInfo.Of(key, srcInfo);
                r = new PlaySet { Key = key, Info = info, Own = "", Name = info.Label, Dflt = info.Default, Value = "", Tip = info.Label + (info.Hint != "" ? "\n" + info.Hint : "") + "\n\n" + key + "\nNot set by the build", Last = "not played yet", LastColor = Brush("#7E7590") };
                r.Changed = SavePlaySets; rows.Add(r); used.Add(key); return r;
            }
            // a choice from the small table: only the values this build's program knows (all of them until it is read);
            // an on/off choice is a switch, like every other on/off
            FrameworkElement ctl(PlaySet r)
            {
                var i = r.Info;
                if (i.Kind == "choice" && i.Choices.Count > 0 && !i.FromSource)
                {
                    var have = i.Choices.Where(c => ExeWords.Has(k.Exe, c.Key)).ToList();
                    if (have.Count >= 2 && have.Count < i.Choices.Count) { var n = new SetInfo { Key = i.Key, Label = i.Label, Hint = i.Hint, Group = i.Group, Kind = i.Kind, Default = i.Default, Where = i.Where, FromSource = i.FromSource }; n.Choices.AddRange(have); r.Info = n; i = n; }
                }
                if (i.Kind == "choice" && i.Choices.Count == 2)
                {
                    var on = i.Choices.FirstOrDefault(c => Regex.IsMatch(c.Key, "^(1|on|true|yes)$", RegexOptions.IgnoreCase)).Key; var off = i.Choices.FirstOrDefault(c => Regex.IsMatch(c.Key, "^(0|off|false|no)$", RegexOptions.IgnoreCase)).Key;
                    if (on != null && off != null) return SwitchFor(r, on, off);
                }
                return ControlFor(r, false);
            }
            string eff(PlaySet r) => (r.Value != "" ? r.Value : r.Dflt ?? "").Trim().ToLowerInvariant();
            void show(PlaySet r) { if (r != null) add(r.Info.Label, r.Tip, r, ctl(r)); }
            void hide(PlaySet r) { if (r != null) used.Remove(r.Key); }

            bool hasUp = up != null, rrOn;
            // Ray Reconstruction, a switch of its own: the build's own setting for it, or the upscaler's "DLSS + Ray Reconstruction"
            var rrSet = get(@"(^|_)RAY_RECONSTRUCTION$", "RAY_RECONSTRUCTION");
            if (rrSet != null) { rrSet.Info.Kind = "bool"; show(rrSet); rrOn = Regex.IsMatch(eff(rrSet), "^(1|on|true|yes)$"); }
            else if (rrInUpscaler)
            {
                rrOn = upVal == "dlss-rr";
                var sw = new CheckBox { Style = (Style)win.FindResource("Switch"), IsChecked = rrOn, ToolTip = rrOn ? "On: DLSS with Ray Reconstruction" : "Off: plain DLSS" };
                sw.Checked += (s, e) => SetValue(up, "dlss-rr"); sw.Unchecked += (s, e) => SetValue(up, "dlss");
                add("Ray Reconstruction", "NVIDIA's denoiser for the ray tracing, with DLSS (NVIDIA cards). Turning it on picks DLSS as the upscaler.", up, sw);
            }
            else rrOn = !hasUp || upVal == "" || upVal == "dlss-rr";
            var rr = get(@"DLSS_RR_PRESET$", "DLSS_RR_PRESET"); if (rrOn) show(rr); else hide(rr);
            show(get(@"(^|_)RT_ULTRA$", "RT_ULTRA"));
            show(get(@"(^|_)RT_EXPERIMENTAL$", "RT_EXPERIMENTAL"));
            var dp = get(@"(^|_)DLSS_PRESET$", "DLSS_PRESET"); if (!hasUp || upVal == "" || upVal == "dlss" || upVal == "dlaa") show(dp); else hide(dp);
            var fg = get(@"(^|_)FRAME_GEN(ERATION)?$", "FRAME_GENERATION"); show(fg);
            var gen = get(@"(^|_)FRAME_GENERATOR$", "FRAME_GENERATOR"); if (fg != null && !Regex.IsMatch(eff(fg), "^(|0|off|false|no)$")) show(gen); else hide(gen);
            var hdr = get(@"(^|_)HDR$", "HDR"); if (hdr != null) hdr.Info.Kind = "bool"; show(hdr);
            bool hdrOn = hdr != null && Regex.IsMatch(eff(hdr), "^(1|on|true|yes)$");
            foreach (var r in new[] { get(@"HDR_(MAX|PEAK)_NITS$", "HDR_PEAK_NITS", "HDR_MAX_NITS"), get(@"HDR_PAPER_WHITE$", "HDR_PAPER_WHITE") }) if (hdrOn) show(r); else hide(r);
        }
    }
}
