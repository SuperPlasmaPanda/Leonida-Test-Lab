// Play mode's own settings for a build: what Play passes to the game, editable, kept in Data\PlaySettings\<build>.txt
// (KEY=value lines, on top of the build's launcher settings). Benchmarks never read them.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
        public Visibility SwitchVis => IsSwitch ? Visibility.Visible : Visibility.Collapsed;
        public Visibility TextVis => IsSwitch ? Visibility.Collapsed : Visibility.Visible;
        public string Value { get => v; set { value = (value ?? "").Trim(); if (value == v) return; v = value; Raise("Value"); Raise("On"); Changed?.Invoke(this); } }
        public bool On { get => Regex.IsMatch(v, "^(1|on|true|yes)$", RegexOptions.IgnoreCase); set => Value = value ? "1" : "0"; }
        public string Last { get; set; } public Brush LastColor { get; set; } public bool Hidden { get; set; }
        void Raise(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    }

    // The settings worth checking in the game's log: name, setting names (regex), log line to find, lines to skip,
    // lines to prefer, and whether the line shows the value took effect (null: can't tell).
    class CheckRule
    {
        public string Name, KeyRx, LogRx, Not, Prefer; public Func<string, string, bool?> Judge;
        public static readonly CheckRule[] All =
        {
            new CheckRule { Name = "Upscaler / RR", KeyRx = @"UPSCAL|DLSS|_RR\b|RAY_?RECON|FSR|XESS", LogRx = @"ray_?reconstruction\s*=|ray reconstruction|^\s*upscaling\s{2,}|upscal(er|ing)\s*[=:]", Not = @"shader|replac", Prefer = @"ray_?reconstruction\s*=\s*true",
                Judge = (v, lo) => v.Contains("rr") ? Regex.IsMatch(lo, @"ray_?reconstruction\s*=\s*true|ray reconstruction") && !Regex.IsMatch(lo, @"ray_?reconstruction\s*=\s*false") : v.Contains("dlss") ? lo.Contains("dlss") : v.Contains("fsr") ? lo.Contains("fsr") : (bool?)null },
            new CheckRule { Name = "Frame cap", KeyRx = @"CAP|FPS_?LIMIT|MAX_?FPS|FRAME_?RATE|FRAME_?PACING", LogRx = @"frames a second|frame ?cap|fps cap|fps limit|frame limit|frame_?rate",
                Judge = (v, lo) => { var n = Regex.Match(v, @"\d+"); return n.Success ? Regex.IsMatch(lo, @"\b" + n.Value + @"\b") : (bool?)null; } },
            new CheckRule { Name = "Motion blur", KeyRx = @"BLUR", LogRx = @"motion ?blur",
                Judge = (v, lo) => v == "" ? (bool?)null : (v == "0" || v == "off" || v == "false") ? Regex.IsMatch(lo, @"\b(off|disabled|false|0)\b") : Regex.IsMatch(lo, @"\b(on|enabled|true|1)\b") },
            new CheckRule { Name = "Picture size", KeyRx = @"RESOLUTION|SCALE|RENDER_?SCALE", LogRx = @"output\s*=\s*\d+x\d+|^\s*display\s{2,}|drawn at \d+\s*[x×]\s*\d+", Prefer = @"ray_?reconstruction\s*=\s*true",
                Judge = (v, lo) =>
                {
                    var sizes = Regex.Matches(lo, @"(\d{3,4})\s*[x×]\s*(\d{3,4})").Cast<Match>().Select(m => double.Parse(m.Groups[1].Value)).ToList();
                    var sc = Regex.Match(v, @"0?\.\d+|1(\.0+)?\b");
                    if (sc.Success && sizes.Count >= 2) { double want = double.Parse(sc.Value, System.Globalization.CultureInfo.InvariantCulture); double got = sizes.Min() / sizes.Max(); return Math.Abs(got - want) < 0.02; }
                    return sc.Success || sizes.Count == 0 ? (bool?)null : true;
                } },
        };
        static string Clean(string l) => Regex.Replace(Regex.Replace(l.Trim(), @"^\S+\s+\S+\s+(INFO|WARN|DEBUG|ERROR)\s+[\w:]+:\s*", ""), @"\s{2,}", "  ");
        // The first log line for this rule, quoted around the match (about 110 characters, from a little before it).
        public string Find(IList<string> log)
        {
            Func<string, bool> ok = x => Regex.IsMatch(x, LogRx, RegexOptions.IgnoreCase) && (Not == null || !Regex.IsMatch(x, Not, RegexOptions.IgnoreCase));
            var l = (Prefer == null ? null : log.FirstOrDefault(x => ok(x) && Regex.IsMatch(x, Prefer, RegexOptions.IgnoreCase))) ?? log.FirstOrDefault(ok); if (l == null) return "";
            var t = Clean(l); var m = Regex.Match(t, LogRx, RegexOptions.IgnoreCase); if (t.Length <= 110 || !m.Success) return t;
            int a = Math.Max(0, m.Index - 25); a = Math.Max(0, t.LastIndexOf(' ', Math.Max(0, a)) + 1);
            return (a > 0 ? "…" : "") + t.Substring(a, Math.Min(110, t.Length - a)) + (a + 110 < t.Length ? "…" : "");
        }
    }

    public partial class MainUi
    {
        // settings a test uses that make no sense when playing (they drive the benchmark, turn input off, or name files)
        static readonly Regex notForPlay = new Regex(@"INPUT_OFF|TIMED|KEYS$|DUMP|SHOT|TRACY|WPR|SPIN|CAMERA|BENCH|DECK|WARM|EXIT|QUIT|PRESENTMON|CAPTURE|(PATH|DIR|FILE|HOME)$", RegexOptions.IgnoreCase);
        static string PlaySetFile(string build) => Path.Combine(Lab.Data, "PlaySettings", Regex.Replace(build ?? "", @"[\\/:*?""<>|]", "_") + ".txt");
        internal static Dictionary<string, string> PlayOverrides(string build)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in U.Lines(PlaySetFile(build))) { var kv = l.Trim().Split(new[] { '=' }, 2); if (kv.Length == 2 && kv[0] != "" && !kv[0].StartsWith("#")) d[kv[0].Trim()] = kv[1].Trim(); }
            return d;
        }
        static string Friendly(string key)
        {
            var r = CheckRule.All.FirstOrDefault(c => Regex.IsMatch(key, c.KeyRx, RegexOptions.IgnoreCase)); if (r != null) return r.Name;
            if (Regex.IsMatch(key, "DS_TRIGGER")) return "DualSense triggers"; if (Regex.IsMatch(key, "DS_LIGHT")) return "DualSense light bar";
            var s = Regex.Replace(key, @"^[A-Z0-9]+?_", "").Replace('_', ' ').ToLowerInvariant(); return s == "" ? key : char.ToUpper(s[0]) + s.Substring(1);
        }

        string setsFor;
        // The picked build's play settings: its launcher's, the ones its tests used, and the player's own changes.
        void FillPlaySettings(string build, KnownBuild k, BoardRow best)
        {
            var list = E<ItemsControl>("PlaySets"); var note = TB("PlaySetsNote");
            var label = best == null ? "" : (best.Labels ?? "").Split('|').Where(l => l != "" && !l.EndsWith("-warm")).LastOrDefault() ?? "";
            var lastPlay = k == null || !Directory.Exists(Lab.R("play")) ? null : new DirectoryInfo(Lab.R("play")).GetFiles(k.Name + "-*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            var sig = build + "|" + k?.Name + "|" + label + "|" + lastPlay?.LastWriteTimeUtc.Ticks + "|" + (File.Exists(PlaySetFile(build)) ? File.GetLastWriteTimeUtc(PlaySetFile(build)).Ticks : 0);
            if (sig == setsFor) return; setsFor = sig;
            if (k == null) { list.ItemsSource = null; ui["PlaySetsAdd"].IsEnabled = false; note.Text = build == null ? "" : "This build isn't in the BUILD menu on this PC, so its play settings can't be set here."; return; }
            ui["PlaySetsAdd"].IsEnabled = true;
            // only what Play passes (StartPlay): VICTORY_ and the engine's own prefix; a test's queue keys (ARGS, KIND, FROM, ...) are not game settings
            var env = (Engine.OfExe(k.Exe) ?? Engine.Victory).Env;
            Func<IEnumerable<string>, Dictionary<string, string>> kv = ls =>
            {
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l0 in ls) { var l = Regex.Replace(l0.Trim('﻿').Trim(), @"\s*\(from its launcher\)\s*$", ""); var p = l.Split(new[] { '=' }, 2); if (p.Length == 2 && Regex.IsMatch(p[0], @"^[A-Z0-9_]+$") && (p[0].StartsWith("VICTORY_") || p[0].StartsWith(env)) && !notForPlay.IsMatch(p[0]) && !Regex.IsMatch(p[1], @"^[A-Za-z]:\\")) d[p[0]] = p[1].Trim(); }
                return d;
            };
            var own = kv(k.Settings); var tested = label == "" ? new Dictionary<string, string>() : kv(U.Lines(Lab.R(label + "-switches.txt"))); var mine = PlayOverrides(k.Name);
            // the last Play: the settings it passed ("Settings: A=1 B=2" line) and the game's log after it
            Dictionary<string, string> passed = null; var log = new List<string>();
            if (lastPlay != null)
                try
                {
                    var all = File.ReadLines(lastPlay.FullName).Take(5000).ToList();
                    var st = all.FirstOrDefault(l => l.StartsWith("Settings: ")); passed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (st != null) foreach (var p in st.Substring(10).Split(' ')) { var q = p.Split(new[] { '=' }, 2); if (q.Length == 2) passed[q[0]] = q[1]; }
                    log = all.Skip(3).ToList();
                }
                catch { }
            var keys = own.Keys.Concat(tested.Keys).Concat(mine.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => CheckRule.All.Any(c => Regex.IsMatch(x, c.KeyRx, RegexOptions.IgnoreCase)) || Regex.IsMatch(x, "DS_") ? 0 : 1).ThenBy(x => Friendly(x)).ToList();
            var rows = new List<PlaySet>();
            foreach (var key in keys)
            {
                string start = mine.TryGetValue(key, out var a) ? a : own.TryGetValue(key, out var b) ? b : "";
                string t = tested.TryGetValue(key, out var tv) ? tv : null, o = own.TryGetValue(key, out var ov) ? ov : null;
                var row = new PlaySet { Key = key, Name = Friendly(key), IsSwitch = Regex.IsMatch(start == "" ? t ?? "" : start, "^(0|1|on|off|true|false)$", RegexOptions.IgnoreCase),
                    Tip = key + (o != null ? "\nThe build's own: " + o : "\nNot set by the build") + (t != null ? "\nIts tests used: " + t : "") };
                row.Value = start;
                // did the last Play pass it, and does the game's log show it?
                if (passed == null) { row.Last = "not played yet"; row.LastColor = Brush("#877D98"); }
                else
                {
                    var pv = passed.TryGetValue(key, out var x) ? x : null; var rule = CheckRule.All.FirstOrDefault(c => Regex.IsMatch(key, c.KeyRx, RegexOptions.IgnoreCase));
                    var said = rule == null || pv == null ? "" : rule.Find(log); bool? ok = said == "" ? null : rule.Judge(pv.ToLowerInvariant(), said.ToLowerInvariant());
                    row.Last = pv == null ? "last play: not set" : ok == true ? "last play: " + pv + " · took effect" : ok == false ? "last play: " + pv + " · log says no" : "last play: " + pv;
                    row.LastColor = Brush(ok == true ? "#4FD1C5" : ok == false ? "#FF8A8A" : "#A39AB3");
                    if (said != "") row.Tip += "\nThe game's log: " + said;
                }
                row.Changed = SavePlaySets; rows.Add(row);
            }
            var used = FillFriendly(rows, k, own, tested, mine);
            foreach (var r in rows) r.Hidden = used.Contains(r.Key);
            list.ItemsSource = rows.Where(r => !r.Hidden).ToList(); allSets = rows;
            note.Text = rows.Count == 0 ? "No settings known for this build yet: add one below." : "Every other setting Play passes, by its own name. Changes save at once and count from the next Play.";
        }
        List<PlaySet> allSets;   // (every row, the ones shown as controls above included: what is saved)

        // The settings a player changes, as controls: shown only when the build has that setting (its launcher's, its tests', or yours).
        HashSet<string> FillFriendly(List<PlaySet> rows, KnownBuild k, Dictionary<string, string> own, Dictionary<string, string> tested, Dictionary<string, string> mine)
        {
            var host = E<StackPanel>("PlayFriendly"); host.Children.Clear();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            PlaySet find(string rx) { var r = rows.FirstOrDefault(x => !used.Contains(x.Key) && Regex.IsMatch(x.Key, rx, RegexOptions.IgnoreCase)); if (r != null) used.Add(r.Key); return r; }
            IEnumerable<string> seen(string key) => new[] { own, tested, mine }.Select(d => d.TryGetValue(key, out var v) ? v : null).Where(v => !string.IsNullOrEmpty(v));
            Action<PlaySet, string> set = (row, v) => { row.Value = v; win.Dispatcher.BeginInvoke(new Action(SafeRefresh)); };

            void add(string label, string sub, PlaySet row, FrameworkElement control)
            {
                var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var played = row.Last != "not played yet";
                var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Fill = played ? row.LastColor : Brush("#4A4157"),
                    ToolTip = (played ? "The last Play: " + row.Last.Replace("last play: ", "") : "Not played with this yet: the dot turns green when the game's log shows it took effect") + "\n\n" + row.Tip };
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(text, 1);
                text.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Brush("#EEE8F2") });
                if (!string.IsNullOrEmpty(sub) && !(control is CheckBox)) text.ToolTip = sub; else if (!string.IsNullOrEmpty(sub)) text.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = Brush("#7E7590"), Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
                control.VerticalAlignment = VerticalAlignment.Center; control.Margin = new Thickness(12, 0, 0, 0); Grid.SetColumn(control, 2);
                g.Children.Add(dot); g.Children.Add(text); g.Children.Add(control);
                host.Children.Add(new Border { Child = g, Padding = new Thickness(0, 10, 0, 10), BorderBrush = Brush("#221E2B"), BorderThickness = new Thickness(0, 0, 0, 1), ToolTip = null });
            }
            FrameworkElement drop(PlaySet row, List<KeyValuePair<string, string>> opts, double width)
            {
                var cb = new ComboBox { Style = (Style)win.FindResource("Drop"), Width = width };
                foreach (var o in opts) cb.Items.Add(new ComboBoxItem { Content = o.Value, Tag = o.Key });
                int at = opts.FindIndex(o => string.Equals(o.Key, row.Value, StringComparison.OrdinalIgnoreCase)); cb.SelectedIndex = at;
                cb.SelectionChanged += (s, e) => { if (cb.SelectedItem is ComboBoxItem it) set(row, (string)it.Tag); };
                return cb;
            }
            FrameworkElement segs(PlaySet row, List<KeyValuePair<string, string>> opts, Func<string, string, bool> same)
            {
                var bar = new Border { Background = Brush("#0F0D14"), BorderBrush = Brush("#2A2533"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(2) };
                var sp = new StackPanel { Orientation = Orientation.Horizontal }; bar.Child = sp; var group = "seg-" + row.Key;
                foreach (var o in opts)
                {
                    var rb = new RadioButton { Style = (Style)win.FindResource("Opt"), Content = o.Value, GroupName = group, IsChecked = same(row.Value, o.Key) };
                    rb.Checked += (s, e) => { if (!same(row.Value, o.Key)) set(row, o.Key); }; sp.Children.Add(rb);
                }
                return bar;
            }
            FrameworkElement toggle(PlaySet row)
            {
                var cb = new CheckBox { Style = (Style)win.FindResource("Switch"), IsChecked = row.On };
                cb.Checked += (s, e) => set(row, "1"); cb.Unchecked += (s, e) => set(row, "0"); return cb;
            }
            Func<string, bool> isSwitch = v => v == "" || Regex.IsMatch(v, "^(0|1|on|off|true|false)$", RegexOptions.IgnoreCase);
            var dflt = new KeyValuePair<string, string>("", "The build's default");

            // Upscaler: by plain name, only what this build has (its settings' values, and the names its program knows)
            var up = find(@"(^|_)UPSCALER$");
            string upVal = up?.Value.ToLowerInvariant() ?? "";
            if (up != null)
            {
                var names = new[] { "dlss-rr", "dlss", "dlaa", "fsr", "xess", "dittosr", "off" };
                var labels = new Dictionary<string, string> { { "dlss-rr", "DLSS + Ray Reconstruction" }, { "dlss", "DLSS" }, { "dlaa", "DLAA" }, { "fsr", "AMD FSR" }, { "xess", "Intel XeSS" }, { "dittosr", "DittoSR" }, { "off", "Off (native)" } };
                var have = new HashSet<string>(seen(up.Key).Select(v => v.ToLowerInvariant())); if (upVal != "") have.Add(upVal);
                var opts = names.Where(n => have.Contains(n) || n == "off" || (n != "off" && ExeHas(k.Exe, n))).Select(n => new KeyValuePair<string, string>(n, labels[n])).ToList();
                foreach (var v in have.Where(v => !names.Contains(v))) opts.Add(new KeyValuePair<string, string>(v, v));
                if (upVal == "") opts.Insert(0, dflt);
                add("Upscaler", "what makes the picture sharp at a lower cost", up, drop(up, opts, 210));
            }
            // Render scale: how big the game draws before the upscaler (none for DLAA or off)
            var sc = find(@"(UPSCALER_SCALE|RENDER_SCALE|RESOLUTION_SCALE)$");
            if (sc != null && !(upVal == "dlaa" || upVal == "off"))
            {
                Func<string, string, bool> near = (a, b) => U.TryD(a, out var x) && U.TryD(b, out var y) && Math.Abs(x - y) < 0.01;
                add("Render scale", "lower draws fewer pixels: faster, softer", sc, segs(sc, new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("0.6667", "Quality"), new KeyValuePair<string, string>("0.58", "Balanced"), new KeyValuePair<string, string>("0.5", "Performance") }, near));
            }
            else if (sc != null) used.Remove(sc.Key);
            // Resolution: what this monitor can show
            var res = find(@"(^|_)RESOLUTION$");
            if (res != null)
            {
                var modes = Win32Modes(); var native = modes.FirstOrDefault(m => m.Value.EndsWith("(native)")).Key;
                var opts = modes.ToList(); var cur = Regex.Replace(res.Value, @"\s*[x×]\s*", "x");
                if (cur != "" && !opts.Any(o => o.Key == cur)) opts.Add(new KeyValuePair<string, string>(cur, cur.Replace("x", " × ")));
                if (res.Value == "") opts.Insert(0, dflt);
                add("Resolution", native == null ? "the size of the game's picture" : "the size of the game's picture; your monitor is " + native.Replace("x", " × "), res, drop(res, opts, 210));
            }
            // Frame cap
            var cap = find(@"(FRAME_RATE|FRAME_CAP|FPS_LIMIT|FPS_CAP|MAX_FPS)$");
            if (cap != null)
            {
                var unl = Regex.IsMatch(cap.Value, "^(unlimited|0)$", RegexOptions.IgnoreCase) ? cap.Value : ExeHas(k.Exe, "unlimited") ? "unlimited" : "0";
                add("Frame cap", "frames a second the game aims for", cap, segs(cap, new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("30", "30"), new KeyValuePair<string, string>("40", "40"), new KeyValuePair<string, string>("60", "60"), new KeyValuePair<string, string>("120", "120"), new KeyValuePair<string, string>(unl, "Off") },
                    (a, b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase)));
            }
            // On/off settings
            foreach (var t in new[] { new[] { @"MOTION_BLUR$|(^|_)BLUR$", "Motion blur", "" }, new[] { @"DS_TRIGGERS?$", "DualSense triggers", "resistance in the adaptive triggers" }, new[] { @"DS_LIGHT(BAR)?$", "DualSense light bar", "" }, new[] { @"PERF_OVERLAY$", "Performance overlay", "fps and frame times on screen" } })
            {
                var row = find(t[0]); if (row == null) continue;
                if (!isSwitch(row.Value)) { used.Remove(row.Key); continue; }
                add(t[1], t[2], row, toggle(row));
            }
            TB("PlayFriendlyNote").Text = host.Children.Count == 0 ? "This build has no settings Play knows how to show here yet. Advanced lists every setting it has." : "Saved at once, used the next time you press Play; tests keep their own. The dot turns green when the game's log shows a setting took effect.";
            return used;
        }

        // The screen sizes this monitor can show, at its own shape, largest first: { "2560x1440", "2560 × 1440 (native)" }.
        static List<KeyValuePair<string, string>> modesCache;
        static List<KeyValuePair<string, string>> Win32Modes()
        {
            if (modesCache != null) return modesCache;
            var l = new List<KeyValuePair<string, string>>();
            try
            {
                var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
                EnumDisplaySettings(null, -1, ref dm); int nw = dm.dmPelsWidth, nh = dm.dmPelsHeight; double aspect = nh > 0 ? nw / (double)nh : 16 / 9.0;
                var sizes = new HashSet<(int, int)>();
                for (int i = 0; EnumDisplaySettings(null, i, ref dm); i++) if (dm.dmPelsWidth >= 1280 && dm.dmPelsHeight >= 720 && Math.Abs(dm.dmPelsWidth / (double)dm.dmPelsHeight - aspect) < 0.03) sizes.Add((dm.dmPelsWidth, dm.dmPelsHeight));
                sizes.Add((nw, nh));
                foreach (var s in sizes.OrderByDescending(x => x.Item1)) l.Add(new KeyValuePair<string, string>($"{s.Item1}x{s.Item2}", $"{s.Item1} × {s.Item2}" + (s.Item1 == nw && s.Item2 == nh ? " (native)" : "")));
            }
            catch { }
            return modesCache = l;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);
        void SavePlaySets(PlaySet _)
        {
            var k = FindBuild(playPick); var rows = allSets; if (k == null || rows == null) return;
            var own = k.Settings.Select(l => l.Split(new[] { '=' }, 2)).Where(p => p.Length == 2).GroupBy(p => p[0].Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last()[1].Trim(), StringComparer.OrdinalIgnoreCase);
            // only what differs from the build's own is kept (an empty value: not passed at all)
            var lines = rows.Where(r => !(own.TryGetValue(r.Key, out var o) ? o == r.Value : r.Value == "")).Select(r => r.Key + "=" + r.Value).ToList();
            try
            {
                var f = PlaySetFile(k.Name); Directory.CreateDirectory(Path.GetDirectoryName(f));
                if (lines.Count == 0) { if (File.Exists(f)) File.Delete(f); } else U.Write(f, "# Play settings for " + k.Name + " (Test Lab, Play mode). KEY=value; empty value: not passed.\r\n" + string.Join("\r\n", lines) + "\r\n");
                setsFor = null;
            }
            catch (Exception ex) { Msg("Could not save the play settings: " + ex.Message, "Play settings"); }
        }
        void WirePlaySettings()
        {
            E<Button>("PlaySetsAdd").Click += (s, e) =>
            {
                var key = (E<TextBox>("PlayNewKey").Text ?? "").Trim().ToUpperInvariant(); var val = (E<TextBox>("PlayNewVal").Text ?? "").Trim();
                if (!Regex.IsMatch(key, @"^[A-Z][A-Z0-9_]*$")) { Msg("A setting's name is letters, numbers and _ (for example VICTORY_DS_TRIGGERS).", "Play settings"); return; }
                var rows = allSets ?? new List<PlaySet>();
                var row = rows.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));
                if (row == null) { row = new PlaySet { Key = key, Name = Friendly(key), Tip = key, Last = "", LastColor = Brush("#877D98") }; rows.Add(row); }
                row.Changed = null; row.Value = val; SavePlaySets(row);
                E<TextBox>("PlayNewKey").Text = E<TextBox>("PlayNewVal").Text = "";
                SafeRefresh();
            };
            E<Button>("PlaySetsReset").Click += (s, e) =>
            {
                var k = FindBuild(playPick); if (k == null) return;
                try { var f = PlaySetFile(k.Name); if (File.Exists(f)) File.Delete(f); } catch { }
                setsFor = null; SafeRefresh();
            };
        }
    }
}
