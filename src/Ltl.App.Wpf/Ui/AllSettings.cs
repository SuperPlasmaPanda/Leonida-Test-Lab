// "Settings of all builds" (Play page): every build's common settings side by side, and one pick for all of them, written
// into each build's own Play settings, and filled into the Benchmark window (what a build calls it: SameSettings.cs).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ltl
{
    public partial class MainUi
    {
        const string SameKey = "SameForTests";
        // A build's own values, from its launcher; play: with the player's own on top, as Play passes them. (Its program is
        // read now if it was not yet: a list of builds asks on a worker.)
        static SameSettings.Build SameOf(KnownBuild k, bool play)
        {
            var own = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in LauncherOptions(k).Concat(k.Settings ?? new string[0])) { var kv = Regex.Replace(l, @"\s*\(from its launcher\)\s*$", "").Split(new[] { '=' }, 2); if (kv.Length == 2) own[kv[0].Trim()] = kv[1].Trim(); }
            // (Play keeps the game's own motion blur off unless it is turned on: FillPlaySettings)
            if (play) { own[SameSettings.GameBlur] = "0"; foreach (var kv in PlayOverrides(k.Name)) own[kv.Key] = kv.Value; }
            return new SameSettings.Build { Prefix = (Engine.OfExe(k.Exe) ?? Engine.Victory).Env, Has = w => ExeWords.Has(k.Exe, w, true), Names = n => ExeWords.Names(k.Exe, n, true), Now = key => own.TryGetValue(key, out var v) ? v : "" };
        }
        // The lines a new test of this build starts with (KEY=value): the settings picked for every build, then the build's own from its Play page.
        static List<string> SameForTests(KnownBuild k)
        {
            if (string.IsNullOrEmpty(k?.Exe)) return new List<string>();
            var picks = SameSettings.Read(Lab.Get(SameKey, "")); var own = SameOf(k, false);
            // (a build with these in a file of its own takes them in a test only: the Lab writes that file, ForkTakes.Rows)
            var names = own.Names; var kind = Engine.OfExe(k.Exe) ?? Engine.Victory; own.Names = n => names(n) || ForkTakes.Offers(kind, k.Exe, n);
            var lines = SameSettings.Lines(picks, own, true);
            // (then what was set for this build alone on its Play page: a test is of the game as it is played. Not where new benchmarks
            //  were told to start without the picks)
            if (Lab.Get(SameKey + "Off", "0") != "1") lines.AddRange(SameSettings.FromPlay(PlayOverrides(k.Name), own, lines.Select(x => x.Key)));
            return lines.Select(x => x.Key + "=" + x.Value).ToList();
        }
        // One build's Play settings with the picks in them (OwnPick: back to the build's own). missing: what it does not have.
        const string OwnPick = "own";
        static void SetSame(KnownBuild k, Dictionary<string, string> picks, List<string> missing)
        {
            var before = PlayOverrides(k.Name); var mine = new Dictionary<string, string>(before, StringComparer.OrdinalIgnoreCase);
            var plain = SameOf(k, false);
            foreach (var s in SameSettings.All.Where(s => picks.TryGetValue(s.Id, out var v) && v == OwnPick))
                foreach (var key in SameSettings.Keys(s, plain)) if (s.Id != "rr" || !key.EndsWith("UPSCALER") || (mine.TryGetValue(key, out var u) && u.StartsWith("dlss", StringComparison.OrdinalIgnoreCase))) mine.Remove(key);
            var now = SameOf(k, true); var had = now.Now; now.Now = key => mine.TryGetValue(key, out var v) ? v : before.ContainsKey(key) ? plain.Now(key) : had(key);
            // (a pick that is the build's own is not kept, as on the Play page; motion blur is, or Play would turn it off)
            foreach (var kv in SameSettings.Lines(picks.Where(p => p.Value != OwnPick).ToDictionary(p => p.Key, p => p.Value), now, false, missing))
                if (SameVal(kv.Value, plain.Now(kv.Key)) && !kv.Key.EndsWith("MOTION_BLUR")) mine.Remove(kv.Key); else mine[kv.Key] = kv.Value;
            if (mine.Count == before.Count && mine.All(x => before.TryGetValue(x.Key, out var v) && v == x.Value)) return;
            WritePlaySets(k.Name, mine.Select(x => x.Key + "=" + x.Value).ToList());
        }

        class SameRow { public KnownBuild Build; public string[] Shown; public bool[] Changed; public string Problem; }
        static SameRow RowOf(KnownBuild k)
        {
            var r = new SameRow { Build = k };
            try
            {
                SameSettings.Build own = SameOf(k, false), now = SameOf(k, true); r.Shown = SameSettings.All.Select(s => SameSettings.Shown(s, now)).ToArray();
                r.Changed = SameSettings.All.Select((s, i) => r.Shown[i] != null && r.Shown[i] != SameSettings.Shown(s, own) && !(r.Shown[i] == "Off" && SameSettings.Key(s, now) == SameSettings.GameBlur) && SameSettings.Keys(s, now).Any(PlayOverrides(k.Name).ContainsKey)).ToArray();
            }
            catch (Exception e) { r.Problem = e.Message; }
            return r;
        }

        void AllSettingsDialog(Action<Dlg, Func<bool>> check = null)
        {
            typed?.Invoke();   // (a number still being typed on the Play page)
            var d = OpenDialog("Settings of all builds", "AllSettings.xaml", new[] { "Scroll", "Table", "Tests", "TestsNow", "Cancel", "Ok", "Err" });
            var builds = ((E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>) ?? new KnownBuild[0]).Where(b => !b.Source && !string.IsNullOrEmpty(b.Exe)).ToList();
            d.W.Width = Math.Max(760, Math.Min(1270, SystemParameters.WorkArea.Width - 40)); d.Get<ScrollViewer>("Scroll").MaxHeight = Math.Max(220, Math.Min(560, SystemParameters.WorkArea.Height - 330));
            var table = d.Get<Grid>("Table"); var tests = d.Get<CheckBox>("Tests"); var err = d.Get<TextBlock>("Err"); var ok = d.Get<Button>("Ok"); var drops = new Dictionary<string, ComboBox>();
            TextBlock Cell(string text, int row, int col, string color, bool bold = false, string tip = null)
            {
                var t = new TextBlock { Text = text, Foreground = Brush(color), FontSize = 12, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 6, 14, 6), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = tip };
                Grid.SetRow(t, row); Grid.SetColumn(t, col); table.Children.Add(t); return t;
            }
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(152) }); foreach (var s in SameSettings.All) table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 100 });
            for (int i = 0; i < 2 + Math.Max(1, builds.Count); i++) table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell("Same for all builds", 1, 0, "#FFA45C", true);
            for (int c = 0; c < SameSettings.All.Length; c++)
            {
                var s = SameSettings.All[c]; Cell(s.Label, 0, c + 1, "#8E86A0", true).FontSize = 11;
                var box = drops[s.Id] = new ComboBox { Style = (Style)win.FindResource("Drop"), Width = s.Id == "resolution" ? 122 : 104, MinWidth = 0, Margin = new Thickness(0, 2, 8, 8), HorizontalAlignment = HorizontalAlignment.Left };
                var choices = s.Choices.ToList(); if (s.Id == "resolution") foreach (var m in Win32Modes()) if (!choices.Any(x => x.Value == m.Key)) choices.Add((m.Key, m.Key.Replace("x", " × ")));
                foreach (var (value, shown) in new[] { ("", "Leave as is") }.Concat(choices).Append((OwnPick, "Each build's own"))) box.Items.Add(new ComboBoxItem { Tag = value, Content = shown });
                box.SelectedIndex = 0; Grid.SetRow(box, 1); Grid.SetColumn(box, c + 1); table.Children.Add(box);
            }
            string Picked(string id) => (string)((ComboBoxItem)drops[id].SelectedItem).Tag;
            void TestsSay()
            {
                var now = SameSettings.Read(Lab.Get(SameKey, "")); d.Get<TextBlock>("TestsNow").Text = now.Count == 0 ? "Now: each build's own." : "Now: " + string.Join(", ", SameSettings.All.Where(s => now.ContainsKey(s.Id)).Select(s => s.Label + " " + (s.Choices.FirstOrDefault(c => c.Value == now[s.Id]).Shown ?? now[s.Id].Replace("x", " × ")))) + ".";
            }
            tests.IsChecked = Lab.Get(SameKey, "") != "" || Lab.Get(SameKey + "Off", "0") != "1"; TestsSay();

            // each build's line, as soon as its program is read (the first time: a few hundred MB each)
            var lines = new List<UIElement>(); bool busy = false;
            void Show(List<SameRow> rows)
            {
                foreach (var x in lines) table.Children.Remove(x); lines.Clear(); if (rows.Count == 0) lines.Add(Cell("No build yet.", 2, 0, "#8E85A0"));
                for (int i = 0; i < rows.Count; i++)
                {
                    var r = rows[i]; var name = U.Pretty(r.Build.Name); lines.Add(Cell(name[1] == "" ? name[0] : name[0] + "  " + name[1], i + 2, 0, "#EEE8F2", true, r.Build.Name));
                    if (r.Problem != null) { var t = Cell("Could not be read: " + r.Problem, i + 2, 1, "#FF8A8A"); Grid.SetColumnSpan(t, SameSettings.All.Length); lines.Add(t); continue; }
                    for (int c = 0; c < r.Shown.Length; c++) { var v = r.Shown[c]; lines.Add(Cell(v == null ? "—" : v == "" ? "Game decides" : v, i + 2, c + 1, string.IsNullOrEmpty(v) ? "#6E667E" : r.Changed[c] ? "#FFA45C" : "#D9CFE3")); }
                }
            }
            void Work(string say, Func<string> work)
            {
                busy = true; ok.IsEnabled = false; err.Foreground = Brush("#D9CFE3"); err.Text = say;
                Task.Run(() =>
                {
                    string said; List<SameRow> rows = null; try { said = work(); rows = builds.Select(RowOf).ToList(); } catch (Exception e) { Diagnostics.Log("settings of all builds", e, ""); said = "That did not work: " + e.Message; }
                    d.W.Dispatcher.BeginInvoke(new Action(() => { busy = false; ok.IsEnabled = builds.Count > 0; err.Text = said; if (rows != null) Show(rows); }));
                });
            }
            d.Get<Button>("Cancel").Click += (s, e) => d.W.Close();
            ok.Click += (s, e) =>
            {
                if (busy) return; var picks = SameSettings.All.Select(x => (x.Id, Value: Picked(x.Id))).Where(x => x.Value != "").ToDictionary(x => x.Id, x => x.Value); bool on = tests.IsChecked == true, had = Lab.Get(SameKey, "") != "";
                if (picks.Count == 0 && (on || !had)) { err.Foreground = Brush("#FF8A8A"); err.Text = "Pick a setting on the first line first."; return; }
                // (the tests keep what was picked before, but for what is picked now)
                var kept = on ? SameSettings.Read(Lab.Get(SameKey, "")) : new Dictionary<string, string>(); if (on) foreach (var x in picks) if (x.Value == OwnPick) kept.Remove(x.Key); else if (SameSettings.Of(x.Key).Tests) kept[x.Key] = x.Value;
                Lab.SetMany(new Dictionary<string, string> { [SameKey] = SameSettings.Write(kept), [SameKey + "Off"] = on ? "0" : "1" }); TestsSay();
                Work("Setting them…", () =>
                {
                    var without = new Dictionary<string, List<string>>(); var failed = new List<string>();
                    // (what the program knows is asked here; the file is written on the window's thread, where the Play page writes it too)
                    foreach (var k in builds) try { var missing = new List<string>(); SameSettings.Lines(picks, SameOf(k, true), false); win.Dispatcher.Invoke(new Action(() => SetSame(k, picks, missing))); foreach (var m in missing) { if (!without.TryGetValue(m, out var l)) without[m] = l = new List<string>(); l.Add(U.Pretty(k.Name)[0]); } } catch (Exception x) { failed.Add(U.Pretty(k.Name)[0] + " (" + x.Message + ")"); }
                    if (check == null) win.Dispatcher.BeginInvoke(new Action(() => { setsFor = null; SafeRefresh(); }));   // (the Play page behind shows the new ones)
                    return (picks.Count == 0 ? "New benchmarks start with each build's own again." : failed.Count == builds.Count ? "Nothing was set." : "Done.") + string.Concat(without.Select(x => $" {x.Key}: not possible in {(x.Value.Count > 3 ? x.Value.Count + " builds" : string.Join(", ", x.Value))}.")) + (failed.Count > 0 ? " Could not be saved for " + string.Join(", ", failed) + "." : "");
                });
            };
            Work("Reading the builds…", () => "");
            if (check != null) { try { check(d, () => busy); } finally { d.W.Close(); } return; }
            d.W.ShowDialog();
        }
    }
}
