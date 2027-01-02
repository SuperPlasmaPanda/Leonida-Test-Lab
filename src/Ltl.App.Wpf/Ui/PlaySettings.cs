// Play mode's own settings for a build: what Play passes to the game, editable, kept in Data\PlaySettings\<build>.txt
// (KEY=value lines, on top of the build's launcher settings). Benchmarks never read them.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Path = System.IO.Path;

namespace Ltl
{
    public class PlaySet : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        internal Action<PlaySet> Changed;
        string v = "";
        public string Key { get; set; } public string Name { get; set; } public string Tip { get; set; }
        public bool IsSwitch { get; set; }
        public string Value { get => v; set { value = (value ?? "").Trim(); if (value == v) return; v = value; Raise("Value"); Raise("On"); Changed?.Invoke(this); } }
        public bool On { get => Regex.IsMatch(v, "^(1|on|true|yes)$", RegexOptions.IgnoreCase); set => Value = value ? "1" : "0"; }
        public string Last { get; set; } public Brush LastColor { get; set; } public bool Hidden { get; set; }
        internal SetInfo Info; internal string Own = "";   // what it is; the build's own value ("" = it sets none)
        internal string Dflt;   // the value the game gets when Play passes nothing of its own (null: not known)
        internal bool IsChanged => !string.Equals(v, Own ?? "", StringComparison.OrdinalIgnoreCase);
        void Raise(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    }

    public partial class MainUi
    {
        // settings a test uses that make no sense when playing (they drive the benchmark, turn input off, or name files)
        static readonly Regex notForPlay = new Regex(@"INPUT_OFF|TIMED|KEYS$|DUMP|SHOT|TRACY|WPR|SPIN|CAMERA|BENCH|DECK|WARM|EXIT|QUIT|PRESENTMON|CAPTURE|(PATH|DIR|FILE|HOME)$", RegexOptions.IgnoreCase);
        static string PlaySetFile(string build) => PlaySets.FileOf(build);
        internal static Dictionary<string, string> PlayOverrides(string build) => PlaySets.Of(build);
        static string EarlierPlaySets(string build) => PlaySets.Earlier(build);
        // Keeps a build's Play settings (KEY=value lines). None left: no file, unless another version's would then be taken again: a file
        // that says there are none.
        static void WritePlaySets(string build, List<string> lines)
        {
            var f = PlaySetFile(build); Directory.CreateDirectory(Path.GetDirectoryName(f));
            if (lines.Count == 0 && EarlierPlaySets(build) == null) { if (File.Exists(f)) File.Delete(f); return; }
            U.Write(f, "# Play settings for " + build + " (Test Lab, Play mode). KEY=value; empty value: not passed.\r\n" + string.Concat(lines.Select(l => l + "\r\n")));
        }

        string setsFor; Dictionary<string, SetInfo> srcInfo = new Dictionary<string, SetInfo>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, HashSet<string>> addedKeys = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);   // (settings added from the picker, listed until left)
        static readonly string[] logs0 = new string[0];
        // The game's log of the build's newest test (for the values it really ran with).
        static string[] TestLog(BoardRow best)
        {
            try
            {
                // (the very run whose switches are shown beside it)
                var label = (best?.Labels ?? "").Split('|').LastOrDefault(l => l != "" && !l.EndsWith("-warm")); var dir = label == null ? null : Report.RunDir(label);
                var f = dir == null ? null : Path.Combine(dir, "game-log.txt"); return !File.Exists(f) ? logs0 : File.ReadLines(f).Take(6000).ToArray();
            }
            catch { return logs0; }
        }
        // What the game ran with when nothing was asked, read from that log (resolution, upscaler, frame cap, render scale).
        static string LogDefault(string key, string[] log)
        {
            if (log.Length == 0) return null; string first(string rx) { foreach (var l in log) { var m = Regex.Match(l, rx, RegexOptions.IgnoreCase); if (m.Success) return m.Groups[1].Value; } return null; }
            if (Regex.IsMatch(key, SettingName.Resolution)) return first(@"\boutput=(\d{3,4}x\d{3,4})") ?? first(@"\bresolution[= ](\d{3,4}x\d{3,4})");
            if (Regex.IsMatch(key, SettingName.Upscaler)) { if (log.Any(l => Regex.IsMatch(l, @"ray_?reconstruction=true", RegexOptions.IgnoreCase))) return "dlss-rr"; var u = first(@"upscaler=""?(\w+)"); return u?.ToLowerInvariant(); }
            if (Regex.IsMatch(key, SettingName.Cap)) return first(@": made (\d+) \(") ?? first(@"frame_rate (\d+)");
            if (Regex.IsMatch(key, SettingName.Scale)) { foreach (var l in log) { var m = Regex.Match(l, @"render=(\d+)x\d+ output=(\d+)x"); if (m.Success) { double r = double.Parse(m.Groups[1].Value) / double.Parse(m.Groups[2].Value); var near = new[] { 1, 0.77, 0.6667, 0.58, 0.5, 0.333 }.OrderBy(x => Math.Abs(x - r)).First(); return near.ToString(U.Inv); } } }
            return null;
        }
        static bool SameVal(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase) || (U.TryD(a, out var x) && U.TryD(b, out var y) && Math.Abs(x - y) < 0.006);
        // A value as a person reads it: the setting's own name for it, a size with ×, on/off.
        static string ValueText(PlaySet r, string v)
        {
            if (v == null) return null;
            var c = r.Info?.Choices.FirstOrDefault(o => SameVal(o.Key, v)); if (c?.Key != null) return c.Value.Value;
            if (Regex.IsMatch(v, @"^\d{3,4}x\d{3,4}$")) return v.Replace("x", " × ");
            if (r.Info?.Kind == "bool") return Regex.IsMatch(v, "^(1|on|true|yes)$", RegexOptions.IgnoreCase) ? "On" : "Off";
            return v;
        }
        string DefaultText(PlaySet r) => (r.Dflt != null ? ValueText(r, r.Dflt) : "Game decides") + " (Default)";

        internal static List<string> LauncherOptions(KnownBuild k) => PlaySets.FromLauncher(k);

        // The picked build's play settings: its launcher's, the ones its tests used, and the player's own changes.
        void FillPlaySettings(string build, KnownBuild k, BoardRow best)
        {
            var note = TB("PlaySetsNote");
            var label = best == null ? "" : (best.Labels ?? "").Split('|').Where(l => l != "" && !l.EndsWith("-warm")).LastOrDefault() ?? "";
            var lastPlay = k == null || !Directory.Exists(Lab.R("play")) ? null : new DirectoryInfo(Lab.R("play")).GetFiles(k.Name + "-*.log").Where(f => Regex.IsMatch(f.Name, "^" + Regex.Escape(k.Name) + @"-\d{8}-\d{6}\.log$")).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            var env = k == null ? "VICTORY_" : (Engine.OfExe(k.Exe) ?? Engine.Victory).Env;
            // (its sessions' logs only: the warm-up's, the runtimes' and the card timer's, and another build whose name starts the same, lie there too)
            // what the build's source says about its settings (read once, in the background)
            var src = k == null ? null : SettingsInfo.FromSource(SettingsInfo.TopDir(k.Dir), env, () => win.Dispatcher.BeginInvoke(new Action(() => { setsFor = null; SafeRefresh(); })));
            srcInfo = src ?? new Dictionary<string, SetInfo>();
            var added = k == null ? new HashSet<string>() : addedKeys.TryGetValue(k.Name, out var ak) ? ak : new HashSet<string>();
            // (a cap can be picked in every build that has one, also before its first test)
            var cap = k == null ? null : SettingName.Caps.Select(c => env + c).FirstOrDefault(c => ExeWords.Names(k.Exe, c));
            var fromLauncher = k == null ? new List<string>() : LauncherOptions(k);
            var sig = cap + "|" + string.Join(",", fromLauncher) + "|" + build + "|" + k?.Name + "|" + label + "|" + lastPlay?.LastWriteTimeUtc.Ticks + "|" + (File.Exists(PlaySetFile(build)) ? File.GetLastWriteTimeUtc(PlaySetFile(build)).Ticks : 0) + "|" + (src == null ? "reading" : src.Count.ToString()) + "|" + string.Join(",", added) + "|" + Series + "|" + OverlayMode + "|" + OverlayKey.InUse() + "|" + (k != null && File.Exists(BuildSettings.FileOf(k.Name)) ? File.GetLastWriteTimeUtc(BuildSettings.FileOf(k.Name)).Ticks : 0) + "|" + (k != null && PlaySets.OptionsIni(k) is string oi ? File.GetLastWriteTimeUtc(oi).Ticks : 0);
            if (sig == setsFor) return; typed?.Invoke(); setsFor = sig;
            if (k == null) { ui["PlayFriendlyNote"].Visibility = Visibility.Collapsed; E<StackPanel>("PlayAdvList").Children.Clear(); E<StackPanel>("PlayFriendly").Children.Clear(); ui["PlayAddBtn"].IsEnabled = false; note.Text = build == null ? "" : "This build isn't on this PC, so its play settings can't be set here."; return; }
            ui["PlayAddBtn"].IsEnabled = true;
            // only what Play passes (StartPlay): VICTORY_ and the engine's own prefix; a test's queue keys (ARGS, KIND, FROM, ...) are not game settings
            Func<IEnumerable<string>, Dictionary<string, string>> kv = ls =>
            {
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l0 in ls) { var l = Regex.Replace(l0.Trim('﻿').Trim(), @"\s*\(from its launcher\)\s*$", ""); var p = l.Split(new[] { '=' }, 2); if (p.Length == 2 && Regex.IsMatch(p[0], @"^[A-Z0-9_]+$") && (p[0].StartsWith("VICTORY_") || p[0].StartsWith(env)) && !notForPlay.IsMatch(p[0]) && !Regex.IsMatch(p[1], @"^[A-Za-z]:\\")) d[p[0]] = p[1].Trim(); }
                return d;
            };
            var own = kv(fromLauncher.Concat(k.Settings)); var tested = label == "" ? new Dictionary<string, string>() : kv(U.Lines(Lab.R(label + "-switches.txt"))); var mine = PlayOverrides(k.Name);
            var testLog = TestLog(best);
            // the last Play: the settings it passed ("Settings: A=1 B=2" line) and the game's log after it
            Dictionary<string, string> passed = null; var log = new List<string>();
            if (lastPlay != null)
                try
                {
                    var all = AbSummary.ReadLines(lastPlay.FullName).Take(5000).ToList();   // (also while the game still writes it)
                    var st = all.FirstOrDefault(l => l.StartsWith("Settings: ")); passed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (st != null) foreach (var p in Regex.Split(st.Substring(10), @" (?=[A-Z][A-Z0-9_]*=)")) { var q = p.Split(new[] { '=' }, 2); if (q.Length == 2) passed[q[0]] = q[1]; }
                    log = all.Skip(3).ToList();
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var keys = own.Keys.Concat(tested.Keys).Concat(mine.Keys).Concat(added).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); if (cap != null && !keys.Any(x => Regex.IsMatch(x, SettingName.Cap))) keys.Add(cap);
            var rows = new List<PlaySet>();
            foreach (var key in keys)
            {
                string o = own.TryGetValue(key, out var ov) ? ov : "", t = tested.TryGetValue(key, out var tv) ? tv : null;
                var info = SettingsInfo.Of(key, srcInfo);
                var row = new PlaySet { Key = key, Info = info, Own = o, Name = info.Label };
                row.Dflt = o != "" ? o : !string.IsNullOrEmpty(info.Default) ? info.Default : t == null ? LogDefault(key, testLog) : null;   // (a test that asked for a value does not show the build's own)
                if (info.Kind == "text" && Regex.IsMatch(mine.TryGetValue(key, out var mv0) ? mv0 : o != "" ? o : t ?? "", "^(0|1|on|off|true|false)$", RegexOptions.IgnoreCase)) info.Kind = "bool";
                if (info.Kind == "text" && info.Choices.Count == 0)
                {
                    // a few values seen for it (the build's, its tests', yours): offered as a list
                    var seen = new[] { o, t, mine.TryGetValue(key, out var mv) ? mv : null }.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (seen.All(x => U.TryD(x, out _)) && seen.Count > 0) info.Kind = seen.All(x => Regex.IsMatch(x, @"^-?\d+$")) ? "int" : "float";
                }
                row.Tip = info.Label + (info.Hint != "" ? "\n" + info.Hint : "") + "\n\n" + key + (o != "" ? "\nThe build's own: " + o : "\nNot set by the build") + (t != null ? "\nIts newest test used: " + t : "") + (info.Where != null ? "\nRead in " + info.Where : "");
                row.Value = mine.TryGetValue(key, out var a) ? a : o;
                // did the last Play pass it, and does the game's log show it?
                if (passed == null) { row.Last = "not played yet"; row.LastColor = Brush("#7E7590"); }
                else
                {
                    var pv = passed.TryGetValue(key, out var x) ? x : null; var rule = CheckRule.All.FirstOrDefault(c => Regex.IsMatch(key, c.KeyRx, RegexOptions.IgnoreCase));
                    var said = rule == null || pv == null ? "" : rule.Find(log, pv.ToLowerInvariant()); bool? ok = said == "" ? null : rule.Judge(pv.ToLowerInvariant(), said.ToLowerInvariant());
                    row.Last = pv == null ? "last play: not set" : ok == true ? "last play: " + pv + " · took effect" : ok == false ? "last play: " + pv + " · log says no" : "last play: " + pv;
                    row.LastColor = Brush(ok == true ? "#4FD1A5" : ok == false ? "#FF7A7A" : "#B5ACC4");
                    if (said != "") row.Tip += "\nThe game's log: " + said;
                }
                rows.Add(row);
            }
            // Motion blur is a main setting for every build that has one (from its source too, not only its launcher or tests).
            // Play keeps blur off: a build whose default is on gets an Off override the first time it is shown.
            blurKey = null; blurForced = false;
            var blurRx = new Regex(SettingName.Blur, RegexOptions.IgnoreCase);
            var blur = rows.FirstOrDefault(r => blurRx.IsMatch(r.Key));
            if (blur == null) { var sk = srcInfo.Keys.FirstOrDefault(x => blurRx.IsMatch(x) && (x.StartsWith("VICTORY_") || x.StartsWith(env))); if (sk != null) { var bi = SettingsInfo.Of(sk, srcInfo); blur = new PlaySet { Key = sk, Info = bi, Own = "", Name = bi.Label, Dflt = bi.Default, Value = "", Tip = bi.Label + (bi.Hint != "" ? "\n" + bi.Hint : "") + "\n\n" + sk + "\nNot set by the build", Last = "not played yet", LastColor = Brush("#7E7590") }; rows.Add(blur); } }
            // No switch of the build's own: the game's own motion blur, in its settings file (settings.ini in the save, every build).
            // INI:<key> rows are written into that file when Play starts, never passed as a switch.
            if (blur == null)
            {
                const string ik = "INI:MOTION_BLUR"; var bi = SettingsInfo.Of("MOTION_BLUR", srcInfo);
                blur = new PlaySet { Key = ik, Info = bi, Own = "", Name = "Motion blur", Dflt = "1", Value = mine.TryGetValue(ik, out var mv) ? mv : "", Tip = "Motion blur\nThe game's own motion blur (on in the game unless you turned it off). Play writes it into the game's settings file (settings.ini in the save) when it starts the game.", Last = "not played yet", LastColor = Brush("#7E7590") };
                rows.Add(blur);
            }
            if (blur != null && blur.Key.StartsWith("INI:"))
            {
                blurKey = blur.Key; blur.Info.Kind = "bool"; blur.Dflt = "1";
                // (Play keeps blur off here too: the game's own default is on)
                if (!mine.ContainsKey(blur.Key)) { blur.Value = "0"; blurForced = true; blur.Tip += "\nPlay turns motion blur off (the game's default is on)."; }
            }
            else if (blur != null)
            {
                blurKey = blur.Key; blur.Info.Kind = "bool";
                var eff = blur.Value != "" ? blur.Value : blur.Dflt ?? "";
                if (!mine.ContainsKey(blur.Key) && Regex.IsMatch(eff, "^(1|on|true|yes)$", RegexOptions.IgnoreCase)) { blur.Value = "0"; blurForced = true; blur.Tip += "\nPlay turns motion blur off (the build's default is on)."; }
            }
            // (heard from here on: a value set above would have been saved with the rows of the build shown before)
            allSets = rows; setsOf = k.Name; foreach (var r in rows) r.Changed = SavePlaySets;
            var used = FillFriendly(rows, k);
            foreach (var r in rows) r.Hidden = used.Contains(r.Key);
            if (blurForced) SavePlaySets(null);
            // Graphics card: only when this PC has more than one; then a list of its cards
            foreach (var r in rows.Where(x => adapterRx.IsMatch(x.Key)))
            {
                var cards = Gpus();
                if (cards.Count <= 1) { r.Hidden = true; continue; }
                var info = new SetInfo { Key = r.Info.Key, Label = r.Info.Label, Hint = "", Group = r.Info.Group, Kind = "choice", Default = r.Info.Default, Where = r.Info.Where, FromSource = r.Info.FromSource };
                var cur = r.Value != "" ? r.Value : r.Dflt ?? "";
                info.Choices.Add(new KeyValuePair<string, string>("", Os.Name + " decides"));
                bool matched = false;
                foreach (var c in cards)
                {
                    bool isCur = !matched && cur != "" && c.IndexOf(cur, StringComparison.OrdinalIgnoreCase) >= 0; if (isCur) matched = true;
                    info.Choices.Add(new KeyValuePair<string, string>(isCur ? cur : ShortGpu(c, cards), c + (GpuMemGb(c) is double gb && gb <= 2 ? "  (weak, not for gaming)" : "")));
                }
                r.Info = info;
            }
            FillAdvanced();
            note.Text = src == null ? "Reading what this build's settings do from its source…" : "";
            var about = TB("PlayFriendlyNote"); about.Text = BuildSettings.Note(k.Name) ?? ""; about.Visibility = about.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            ui["PlaySetsNote"].Visibility = note.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            ui["PlaySetsReset"].Visibility = rows.Any(r => r.IsChanged) ? Visibility.Visible : Visibility.Collapsed;
        }
        bool rrInUpscaler;   // (the upscaler has DLSS + Ray Reconstruction: Picture shows it as a switch)
        List<PlaySet> allSets;   // (every row, the ones shown as controls above included: what is saved)
        string setsOf;   // (the build they are of: a value can be kept after another build was picked)
        Action typed;    // (keeps what is being typed in a box. Set while it differs from its row: a box taken off the page, or a window that closes, does not say it lost the focus)
        TextBox Typing(TextBox box, Action keep)
        {
            var was = box.Text; box.TextChanged += (s, e) => { if (box.Text != was || typed != null) typed = keep; }; box.LostFocus += (s, e) => keep(); return box;
        }

        // Advanced: every other setting the build has, grouped, each with a plain name, a hint only where the name is not enough,
        // its own name small under it, the right control, and a reset when it is changed from the build's.
        void FillAdvanced()
        {
            var host = E<StackPanel>("PlayAdvList"); host.Children.Clear(); if (allSets == null) return;
            var q = (E<TextBox>("PlayAdvSearch")?.Text ?? "").Trim();
            var rows = allSets.Where(r => !r.Hidden).Where(r => q == "" || (r.Name + " " + r.Key + " " + r.Info?.Hint).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var present = SettingsInfo.Groups.Where(gr => rows.Any(r => (r.Info?.Group ?? "Debug and other") == gr)).ToList();
            foreach (var grp in SettingsInfo.Groups)
            {
                var inGroup = rows.Where(r => (r.Info?.Group ?? "Debug and other") == grp).OrderBy(r => r.IsChanged ? 0 : 1).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList(); if (inGroup.Count == 0) continue;
                if (present.Count > 1) host.Children.Add(new TextBlock { Text = grp.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brush("#7E7590"), Margin = new Thickness(0, host.Children.Count == 0 ? 4 : 18, 0, 2) });
                foreach (var r in inGroup) host.Children.Add(AdvRow(r));
            }
            if (host.Children.Count == 0) host.Children.Add(new TextBlock { Text = q == "" ? "No other settings known for this build. Add one below." : "No setting matches \"" + q + "\".", Foreground = Brush("#7E7590"), FontSize = 12, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap });
        }
        FrameworkElement AdvRow(PlaySet r)
        {
            var g = new Grid { Margin = new Thickness(0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            var mark = new Border { Background = Brush(r.IsChanged ? "#FFA45C" : "Transparent"), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 4, 0, 4), ToolTip = r.IsChanged ? "Changed from the build's own" : null };
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), ToolTip = r.Tip }; Grid.SetColumn(text, 1);
            text.Children.Add(new TextBlock { Text = r.Name, FontSize = 13, Foreground = Brush("#EEE8F2"), TextTrimming = TextTrimming.CharacterEllipsis });
            var hint = r.Info?.Hint ?? "";
            // (a hint only when it says more than the name)
            if (hint != "" && !(hint.Length < r.Name.Length + 18 && hint.IndexOf(r.Name, StringComparison.OrdinalIgnoreCase) >= 0))
                text.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = Brush("#B5ACC4"), TextWrapping = TextWrapping.Wrap, MaxHeight = 30, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
            text.Children.Add(new TextBlock { Text = r.Key, FontSize = 10, FontFamily = new FontFamily("Consolas"), Foreground = Brush("#5E5670"), Margin = new Thickness(0, 2, 0, 0) });
            var ctl = ControlFor(r); ctl.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(ctl, 2);
            var reset = new Button { Style = (Style)win.FindResource("Tool"), Width = 26, Height = 26, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0), Visibility = r.IsChanged ? Visibility.Visible : Visibility.Hidden,
                Content = new TextBlock { Text = "", FontFamily = LabFont.Icons, FontSize = 12, Foreground = Brush("#B5ACC4") }, ToolTip = "Back to the build's own: " + (r.Own != "" ? ValueText(r, r.Own) : DefaultText(r)) };
            reset.Click += (s, e) => { r.Value = r.Own ?? ""; win.Dispatcher.BeginInvoke(new Action(SafeRefresh)); };
            Grid.SetColumn(reset, 3);
            g.Children.Add(mark); g.Children.Add(text); g.Children.Add(ctl); g.Children.Add(reset);
            return new Border { Child = g, Padding = new Thickness(0, 8, 0, 8), BorderBrush = Brush("#221E2B"), BorderThickness = new Thickness(0, 0, 0, 1) };
        }
        // The add picker: every setting this build reads (from its source) that is not listed yet, searchable; or a name typed in.
        void FillAddList()
        {
            var list = E<StackPanel>("PlayAddList"); list.Children.Clear(); var k = FindBuild(playPick); if (k == null) return;
            var q = (E<TextBox>("PlayAddSearch").Text ?? "").Trim(); var env = (Engine.OfExe(k.Exe) ?? Engine.Victory).Env;
            var listed = new HashSet<string>((allSets ?? new List<PlaySet>()).Select(r => r.Key), StringComparer.OrdinalIgnoreCase);
            var cands = srcInfo.Keys.Where(x => !listed.Contains(x) && !notForPlay.IsMatch(x) && (x.StartsWith("VICTORY_") || x.StartsWith(env))).Select(x => SettingsInfo.Of(x, srcInfo))
                .Where(i => q == "" || (i.Label + " " + i.Key + " " + i.Hint).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(i => Array.IndexOf(SettingsInfo.Groups, i.Group)).ThenBy(i => i.Label).Take(120).ToList();
            Action<string> pick = key =>
            {
                if (!addedKeys.TryGetValue(k.Name, out var set)) addedKeys[k.Name] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                set.Add(key); ((Popup)ui["PlayAddPop"]).IsOpen = false; E<TextBox>("PlayAddSearch").Text = "";
                E<TextBox>("PlayAdvSearch").Text = ""; setsFor = null; SafeRefresh();
            };
            string lastGroup = null;
            foreach (var i in cands)
            {
                if (i.Group != lastGroup) { list.Children.Add(new TextBlock { Text = i.Group.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Brush("#7E7590"), Margin = new Thickness(10, list.Children.Count == 0 ? 2 : 10, 0, 2) }); lastGroup = i.Group; }
                var sp = new StackPanel(); sp.Children.Add(new TextBlock { Text = i.Label, FontSize = 12, Foreground = Brush("#EEE8F2") });
                if (i.Hint != "") sp.Children.Add(new TextBlock { Text = i.Hint, FontSize = 11, Foreground = Brush("#B5ACC4"), TextWrapping = TextWrapping.Wrap, MaxHeight = 30, TextTrimming = TextTrimming.CharacterEllipsis });
                sp.Children.Add(new TextBlock { Text = i.Key, FontSize = 10, FontFamily = new FontFamily("Consolas"), Foreground = Brush("#5E5670") });
                var b = new Button { Style = (Style)win.FindResource("Tool"), Height = double.NaN, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0), Content = sp };
                b.Template = AddItemTemplate(); var key = i.Key; b.Click += (s, e) => pick(key); list.Children.Add(b);
            }
            var typed = q.ToUpperInvariant();
            bool passed = typed.StartsWith("VICTORY_") || typed.StartsWith(env);   // (Play passes no other names)
            if (passed && Regex.IsMatch(typed, @"^[A-Z][A-Z0-9_]{2,}$") && !listed.Contains(typed) && !cands.Any(c => c.Key == typed))
            {
                var b = new Button { Style = (Style)win.FindResource("Tool"), Height = double.NaN, Padding = new Thickness(10, 8, 10, 8), Content = new TextBlock { Text = "Add " + typed + " as typed (a name this list doesn't know)", FontSize = 12, Foreground = Brush("#FFA45C"), TextWrapping = TextWrapping.Wrap } };
                b.Template = AddItemTemplate(); b.Click += (s, e) => pick(typed); list.Children.Add(b);
            }
            if (list.Children.Count == 0) list.Children.Add(new TextBlock { Text = srcInfo.Count == 0 ? "This build's source isn't on this PC, so its settings aren't known. Type a setting's full name (e.g. " + env + "HDR) to add it." : "Nothing matches. Type a setting's full name (it starts with " + env + ") to add it as typed.", Foreground = Brush("#7E7590"), FontSize = 12, Margin = new Thickness(10, 8, 10, 8), TextWrapping = TextWrapping.Wrap });
        }
        static ControlTemplate addItemTpl;
        static ControlTemplate AddItemTemplate()
        {
            if (addItemTpl != null) return addItemTpl;
            addItemTpl = (ControlTemplate)XamlReader.Parse("<ControlTemplate TargetType=\"Button\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Border x:Name=\"b\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" Background=\"Transparent\" CornerRadius=\"6\" Padding=\"{TemplateBinding Padding}\" Cursor=\"Hand\"><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"b\" Property=\"Background\" Value=\"#2A2533\"/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            return addItemTpl;
        }

        // The screen sizes this monitor can show, at its own shape, largest first: { "2560x1440", "2560 × 1440 (native)" }. On a 4:3 screen the
        // game's own 16:9 sizes: a 4:3 size is picked under Picture shape, in builds that draw one (PictureShape.cs).
        static List<KeyValuePair<string, string>> modesCache; static long modesAt;
        static List<KeyValuePair<string, string>> Win32Modes()
        {
            if (modesCache != null && Environment.TickCount64 - modesAt < 30000) return modesCache;   // (another screen, or another size of it, shows the next time)
            var l = new List<KeyValuePair<string, string>>();
            try
            {
                var (nw, nh) = Os.Desktop.ScreenSize(); double aspect = nh > 0 ? nw / (double)nh : 16 / 9.0;
                var sizes = Os.Desktop.ScreenSizes().Where(z => z.Width >= 1280 && z.Height >= 720 && Math.Abs(z.Width / (double)z.Height - aspect) < 0.03).ToHashSet();
                if (nw > 0 && nh > 0) sizes.Add((nw, nh));
                foreach (var s in sizes.OrderByDescending(x => x.Item1)) l.Add(new KeyValuePair<string, string>($"{s.Item1}x{s.Item2}", $"{s.Item1} × {s.Item2}" + (s.Item1 == nw && s.Item2 == nh ? " (native)" : "")));
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (l.Any(m => PictureShape.Of(m.Key) == "4:3")) l = new[] { "2560x1440", "1920x1080", "1280x720" }.Select(x => new KeyValuePair<string, string>(x, x.Replace("x", " × "))).ToList();
            modesAt = Environment.TickCount64; modesCache = l.Count > 0 ? l : null; return l;
        }
        string blurKey; bool blurForced;
        static readonly Regex adapterRx = new Regex(@"(D3D12_|DXGI_|VK_|VULKAN_)?ADAPTER$|(^|_)GPU(_NAME|_INDEX|_PICK)?$", RegexOptions.IgnoreCase);
        static List<string> gpus;
        // the PC's real graphics cards (not Microsoft's basic or remote ones)
        static List<string> Gpus() => gpus = gpus ?? Os.Desktop.CardNames();
        // a card's own memory, GB, or null
        static double? GpuMemGb(string name) => Os.Desktop.CardMemoryGb(name);
        // a short part of a card's name that no other card has ("RTX 5070 Ti", "R5 430")
        static string ShortGpu(string name, List<string> all)
        {
            var words = Regex.Replace(name, @"^(NVIDIA|AMD|Intel\(R\)|Intel)\s+(GeForce\s+|Radeon\s+|Arc\s+)?", "", RegexOptions.IgnoreCase).Trim();
            return all.Count(c => c.IndexOf(words, StringComparison.OrdinalIgnoreCase) >= 0) == 1 ? words : name;
        }
        void SavePlaySets(PlaySet _)
        {
            var build = setsOf; var rows = allSets; if (build == null || rows == null) return;
            // only what differs from the build's own is kept (an empty value: not passed at all), and a motion blur that is on
            var lines = rows.Where(r => (r.IsChanged && !(r.Own == "" && r.Value == "")) || (r.Key == blurKey && r.On)).Select(r => r.Key + "=" + r.Value).ToList();
            try
            {
                WritePlaySets(build, lines);
                setsFor = null;
            }
            catch (Exception ex) { Msg("Could not save the play settings: " + ex.Message, "Play settings"); }
        }
        void WirePlaySettings()
        {
            var pop = (Popup)ui["PlayAddPop"];
            ui["BuildCards"].PreviewMouseLeftButtonDown += (s, e) => typed?.Invoke(); win.Closing += (s, e) => typed?.Invoke();
            E<Button>("PlayAddBtn").Click += (s, e) => { FillAddList(); pop.IsOpen = true; win.Dispatcher.BeginInvoke(new Action(() => E<TextBox>("PlayAddSearch").Focus()), DispatcherPriority.Input); };
            E<TextBox>("PlayAddSearch").TextChanged += (s, e) => { ui["PlayAddHint"].Visibility = E<TextBox>("PlayAddSearch").Text == "" ? Visibility.Visible : Visibility.Collapsed; FillAddList(); };
            E<TextBox>("PlayAdvSearch").TextChanged += (s, e) => { ui["PlayAdvHint"].Visibility = E<TextBox>("PlayAdvSearch").Text == "" ? Visibility.Visible : Visibility.Collapsed; FillAdvanced(); };
            E<TextBox>("PlayAdvSearch").KeyDown += (s, e) => { if (e.Key == Key.Escape) E<TextBox>("PlayAdvSearch").Text = ""; };
            ((Button)win.FindName("BtnAllSettings")).Click += (s, e) => AllSettingsDialog();
            E<Button>("PlaySetsReset").Click += (s, e) =>
            {
                var k = FindBuild(playPick); if (k == null) return;
                try { WritePlaySets(k.Name, new List<string>()); } catch (Exception ex) { Msg("Could not save the play settings: " + ex.Message, "Play settings"); }
                addedKeys.Remove(k.Name); setsFor = null; SafeRefresh();
            };
        }
    }
}
