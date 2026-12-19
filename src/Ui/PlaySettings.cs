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
        internal SetInfo Info; internal string Own = "";   // what it is; the build's own value ("" = it sets none)
        internal string Dflt;   // the value the game gets when Play passes nothing of its own (null: not known)
        internal bool IsChanged => !string.Equals(v, Own ?? "", StringComparison.OrdinalIgnoreCase);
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
                Judge = (v, lo) => v.Contains("rr") ? Regex.IsMatch(lo, @"ray_?reconstruction\s*=\s*true|ray reconstruction") && !Regex.IsMatch(lo, @"ray_?reconstruction\s*=\s*false") : v.Contains("dlss") ? Regex.IsMatch(lo, @"dlss|perf_quality\s*=|ray_?reconstruction\s*=\s*true|preset\s*=") : v.Contains("fsr") ? lo.Contains("fsr") : (bool?)null },
            new CheckRule { Name = "Frame cap", KeyRx = @"CAP|FPS_?LIMIT|MAX_?FPS|FRAME_?RATE|FRAME_?PACING", LogRx = @"frames a second|frame ?cap|fps cap|fps limit|frame limit|frame_?rate", Not = @"skipped for the frame cap|idle cap|buffer ahead", Prefer = @"frame_?rate\s*[= ]\s*\d+|made \d+",
                // (true: the log names this cap; false: it names another; null: it says nothing about the cap's value)
                Judge = (v, lo) =>
                {
                    var n = Regex.Match(v, @"\d+"); if (!n.Success) return null;
                    if (Regex.IsMatch(lo, @"\b" + n.Value + @"\b")) return true;
                    return Regex.IsMatch(lo, @"(frame_?rate\s*=|made|capped (at|to)|cap (of|at))\s*\d+") ? false : (bool?)null;
                } },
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
            // (a new version with no Play settings of its own starts from the newest earlier version's: vodka-0.7.0 from
            //  vodka-0.5.5, so the frame cap and the rest picked once carry on; the save and tool folders stay its own)
            var file = PlaySetFile(build); bool inherited = false;
            if (!File.Exists(file))
            {
                var dir = Path.GetDirectoryName(file); var mine = U.Pretty(build ?? "")[0];
                var older = Directory.Exists(dir) ? new DirectoryInfo(dir).GetFiles("*.txt").Where(f => string.Equals(U.Pretty(Path.GetFileNameWithoutExtension(f.Name))[0], mine, StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() : null;
                if (older != null) { file = older.FullName; inherited = true; }
            }
            // (only the player's own picks carry over: the common settings, as the frame cap, resolution and upscaler. A build's
            //  inner switches belong to that version: a new one, or one whose numbering started again on a new base (bandaid
            //  1.0.7, then 0.0.4), sets its own, and an old version's would be written over them)
            foreach (var l in U.Lines(file)) { if (inherited && (Regex.IsMatch(l, @"^\s*\w+_(DATA_DIR|DLSS_PATH|FSR_PATH|SHADER_REPLACE|CACHE_DIR)\s*=") || !SettingsInfo.IsCommon(l.Split('=')[0].Trim()))) continue; var kv = l.Trim().Split(new[] { '=' }, 2); if (kv.Length == 2 && kv[0] != "" && !kv[0].StartsWith("#")) d[kv[0].Trim()] = kv[1].Trim(); }
            return d;
        }
        static string Friendly(string key)
        {
            var r = CheckRule.All.FirstOrDefault(c => Regex.IsMatch(key, c.KeyRx, RegexOptions.IgnoreCase)); if (r != null) return r.Name;
            if (Regex.IsMatch(key, "DS_TRIGGER")) return "DualSense triggers"; if (Regex.IsMatch(key, "DS_LIGHT")) return "DualSense light bar";
            var s = Regex.Replace(key, @"^[A-Z0-9]+?_", "").Replace('_', ' ').ToLowerInvariant(); return s == "" ? key : char.ToUpper(s[0]) + s.Substring(1);
        }

        string setsFor; Dictionary<string, SetInfo> srcInfo = new Dictionary<string, SetInfo>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, HashSet<string>> addedKeys = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);   // (settings added from the picker, listed until left)
        static readonly string[] logs0 = new string[0];
        // The game's log of the build's newest test (for the values it really ran with).
        static string[] TestLog(BoardRow best)
        {
            try
            {
                if (best == null) return logs0; var dir = Path.Combine(Lab.Export, Report.BuildName((best.Labels ?? "").Split('|').LastOrDefault(l => l != "" && !l.EndsWith("-warm")) ?? best.Key)); if (!Directory.Exists(dir)) return logs0;
                var f = Directory.GetDirectories(dir).Select(d => Path.Combine(d, "game-log.txt")).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                return f == null ? logs0 : File.ReadLines(f).Take(6000).ToArray();
            }
            catch { return logs0; }
        }
        // What the game ran with when nothing was asked, read from that log (resolution, upscaler, frame cap, render scale).
        static string LogDefault(string key, string[] log)
        {
            if (log.Length == 0) return null; string first(string rx) { foreach (var l in log) { var m = Regex.Match(l, rx, RegexOptions.IgnoreCase); if (m.Success) return m.Groups[1].Value; } return null; }
            if (Regex.IsMatch(key, @"(^|_)RESOLUTION$")) return first(@"\boutput=(\d{3,4}x\d{3,4})") ?? first(@"\bresolution[= ](\d{3,4}x\d{3,4})");
            if (Regex.IsMatch(key, @"(^|_)UPSCALER$")) { if (log.Any(l => Regex.IsMatch(l, @"ray_?reconstruction=true", RegexOptions.IgnoreCase))) return "dlss-rr"; var u = first(@"upscaler=""?(\w+)"); return u?.ToLowerInvariant(); }
            if (Regex.IsMatch(key, @"(FRAME_RATE|FRAME_CAP|FPS_LIMIT|MAX_FPS)$")) return first(@": made (\d+) \(") ?? first(@"frame_rate (\d+)");
            if (Regex.IsMatch(key, @"(UPSCALER_SCALE|RENDER_SCALE)$")) { foreach (var l in log) { var m = Regex.Match(l, @"render=(\d+)x\d+ output=(\d+)x"); if (m.Success) { double r = double.Parse(m.Groups[1].Value) / double.Parse(m.Groups[2].Value); var near = new[] { 1, 0.77, 0.6667, 0.58, 0.5, 0.333 }.OrderBy(x => Math.Abs(x - r)).First(); return near.ToString(U.Inv); } } }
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

        // The picked build's play settings: its launcher's, the ones its tests used, and the player's own changes.
        void FillPlaySettings(string build, KnownBuild k, BoardRow best)
        {
            var note = TB("PlaySetsNote");
            var label = best == null ? "" : (best.Labels ?? "").Split('|').Where(l => l != "" && !l.EndsWith("-warm")).LastOrDefault() ?? "";
            var lastPlay = k == null || !Directory.Exists(Lab.R("play")) ? null : new DirectoryInfo(Lab.R("play")).GetFiles(k.Name + "-*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            var env = k == null ? "VICTORY_" : (Engine.OfExe(k.Exe) ?? Engine.Victory).Env;
            // what the build's source says about its settings (read once, in the background)
            var src = k == null ? null : SettingsInfo.FromSource(SettingsInfo.TopDir(k.Dir), env, () => win.Dispatcher.BeginInvoke(new Action(() => { setsFor = null; SafeRefresh(); })));
            srcInfo = src ?? new Dictionary<string, SetInfo>();
            var added = k == null ? new HashSet<string>() : addedKeys.TryGetValue(k.Name, out var ak) ? ak : new HashSet<string>();
            var sig = build + "|" + k?.Name + "|" + label + "|" + lastPlay?.LastWriteTimeUtc.Ticks + "|" + (File.Exists(PlaySetFile(build)) ? File.GetLastWriteTimeUtc(PlaySetFile(build)).Ticks : 0) + "|" + (src == null ? "reading" : src.Count.ToString()) + "|" + string.Join(",", added) + "|" + Series;
            if (sig == setsFor) return; setsFor = sig;
            if (k == null) { E<StackPanel>("PlayAdvList").Children.Clear(); E<StackPanel>("PlayFriendly").Children.Clear(); ui["PlayAddBtn"].IsEnabled = false; note.Text = build == null ? "" : "This build isn't on this PC, so its play settings can't be set here."; return; }
            ui["PlayAddBtn"].IsEnabled = true;
            // only what Play passes (StartPlay): VICTORY_ and the engine's own prefix; a test's queue keys (ARGS, KIND, FROM, ...) are not game settings
            Func<IEnumerable<string>, Dictionary<string, string>> kv = ls =>
            {
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l0 in ls) { var l = Regex.Replace(l0.Trim('﻿').Trim(), @"\s*\(from its launcher\)\s*$", ""); var p = l.Split(new[] { '=' }, 2); if (p.Length == 2 && Regex.IsMatch(p[0], @"^[A-Z0-9_]+$") && (p[0].StartsWith("VICTORY_") || p[0].StartsWith(env)) && !notForPlay.IsMatch(p[0]) && !Regex.IsMatch(p[1], @"^[A-Za-z]:\\")) d[p[0]] = p[1].Trim(); }
                return d;
            };
            var own = kv(k.Settings); var tested = label == "" ? new Dictionary<string, string>() : kv(U.Lines(Lab.R(label + "-switches.txt"))); var mine = PlayOverrides(k.Name);
            var testLog = TestLog(best);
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
            var keys = own.Keys.Concat(tested.Keys).Concat(mine.Keys).Concat(added).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var rows = new List<PlaySet>();
            foreach (var key in keys)
            {
                string o = own.TryGetValue(key, out var ov) ? ov : "", t = tested.TryGetValue(key, out var tv) ? tv : null;
                var info = SettingsInfo.Of(key, srcInfo);
                var row = new PlaySet { Key = key, Info = info, Own = o, Name = info.Label };
                row.Dflt = o != "" ? o : !string.IsNullOrEmpty(info.Default) ? info.Default : LogDefault(key, testLog);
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
                    var said = rule == null || pv == null ? "" : rule.Find(log); bool? ok = said == "" ? null : rule.Judge(pv.ToLowerInvariant(), said.ToLowerInvariant());
                    row.Last = pv == null ? "last play: not set" : ok == true ? "last play: " + pv + " · took effect" : ok == false ? "last play: " + pv + " · log says no" : "last play: " + pv;
                    row.LastColor = Brush(ok == true ? "#4FD1A5" : ok == false ? "#FF7A7A" : "#B5ACC4");
                    if (said != "") row.Tip += "\nThe game's log: " + said;
                }
                row.Changed = SavePlaySets; rows.Add(row);
            }
            // Motion blur is a main setting for every build that has one (from its source too, not only its launcher or tests).
            // Play keeps blur off: a build whose default is on gets an Off override the first time it is shown.
            blurKey = null; blurForced = false;
            var blurRx = new Regex(@"MOTION_BLUR$|(^|_)BLUR$", RegexOptions.IgnoreCase);
            var blur = rows.FirstOrDefault(r => blurRx.IsMatch(r.Key));
            if (blur == null) { var sk = srcInfo.Keys.FirstOrDefault(x => blurRx.IsMatch(x) && (x.StartsWith("VICTORY_") || x.StartsWith(env))); if (sk != null) { var bi = SettingsInfo.Of(sk, srcInfo); blur = new PlaySet { Key = sk, Info = bi, Own = "", Name = bi.Label, Dflt = bi.Default, Value = "", Tip = bi.Label + (bi.Hint != "" ? "\n" + bi.Hint : "") + "\n\n" + sk + "\nNot set by the build", Last = "not played yet", LastColor = Brush("#7E7590") }; blur.Changed = SavePlaySets; rows.Add(blur); } }
            // No switch of the build's own: the game's own motion blur, in its settings file (settings.ini in the save, every build).
            // INI:<key> rows are written into that file when Play starts, never passed as a switch.
            if (blur == null)
            {
                const string ik = "INI:MOTION_BLUR"; var bi = SettingsInfo.Of("MOTION_BLUR", srcInfo);
                blur = new PlaySet { Key = ik, Info = bi, Own = "", Name = "Motion blur", Dflt = "1", Value = mine.TryGetValue(ik, out var mv) ? mv : "", Tip = "Motion blur\nThe game's own motion blur (on in the game unless you turned it off). Play writes it into the game's settings file (settings.ini in the save) when it starts the game.", Last = "not played yet", LastColor = Brush("#7E7590") };
                blur.Changed = SavePlaySets; rows.Add(blur);
            }
            if (blur != null && blur.Key.StartsWith("INI:"))
            {
                blurKey = blur.Key; blur.Info.Kind = "bool";
                // (Play keeps blur off here too: the game's own default is on)
                if (!mine.ContainsKey(blur.Key)) { blur.Value = "0"; blurForced = true; blur.Tip += "\nPlay turns motion blur off (the game's default is on)."; }
            }
            else if (blur != null)
            {
                blurKey = blur.Key; blur.Info.Kind = "bool";
                var eff = blur.Value != "" ? blur.Value : blur.Dflt ?? "";
                if (!mine.ContainsKey(blur.Key) && Regex.IsMatch(eff, "^(1|on|true|yes)$", RegexOptions.IgnoreCase)) { blur.Value = "0"; blurForced = true; blur.Tip += "\nPlay turns motion blur off (the build's default is on)."; }
            }
            allSets = rows;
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
                info.Choices.Add(new KeyValuePair<string, string>("", "Windows decides"));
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
            ui["PlaySetsNote"].Visibility = note.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            ui["PlaySetsReset"].Visibility = rows.Any(r => r.IsChanged) ? Visibility.Visible : Visibility.Collapsed;
        }
        bool rrInUpscaler;   // (the upscaler has DLSS + Ray Reconstruction: Picture shows it as a switch)
        List<PlaySet> allSets;   // (every row, the ones shown as controls above included: what is saved)

        // ---- the controls (both the main settings and Advanced) ----
        void SetValue(PlaySet row, string v)
        {
            // (picking the default itself means "pass nothing of your own": the row goes back to the build's)
            if (row.Own == "" && row.Dflt != null && SameVal(v, row.Dflt)) v = "";
            row.Value = v; win.Dispatcher.BeginInvoke(new Action(SafeRefresh));
        }
        FrameworkElement DropFor(PlaySet row, List<KeyValuePair<string, string>> opts, double width)
        {
            var cb = new ComboBox { Style = (Style)win.FindResource("Drop"), Width = width, MinWidth = 0 };
            var list = opts.Select(o => new KeyValuePair<string, string>(o.Key, o.Value + (row.Dflt != null && SameVal(o.Key, row.Dflt) ? " (Default)" : ""))).ToList();
            if (row.Dflt == null || !opts.Any(o => SameVal(o.Key, row.Dflt))) list.Insert(0, new KeyValuePair<string, string>("", DefaultText(row)));
            var eff = row.Value != "" ? row.Value : row.Dflt ?? "";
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
            var eff = row.Value != "" ? row.Value : row.Dflt; bool tagged = tagDefault && row.Dflt != null && opts.Any(o => SameVal(o.Key, row.Dflt));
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
        FrameworkElement SwitchFor(PlaySet row, string onVal = "1", string offVal = "0")
        {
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
                double cur = U.TryD(row.Value != "" ? row.Value : row.Dflt, out var c) ? c : 0;
                double st = isInt ? Math.Max(1, Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, Math.Abs(cur)))) - 1)) : Math.Abs(cur) < 2 ? 0.05 : Math.Abs(cur) < 20 ? 0.5 : 5;
                var nv = Math.Round(cur + dir * st, isInt ? 0 : 3); SetValue(row, nv.ToString(isInt ? "0" : "0.###", U.Inv));
            };
            minus.Click += (s, e) => step(-1); plus.Click += (s, e) => step(1);
            box.LostFocus += (s, e) => { var t = box.Text.Trim(); if (t == "" || U.TryD(t, out _)) SetValue(row, t); else box.Text = row.Value; };
            box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) { System.Windows.Input.Keyboard.ClearFocus(); win.Focus(); } };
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
            box.LostFocus += (s, e) => SetValue(row, box.Text);
            box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) { System.Windows.Input.Keyboard.ClearFocus(); win.Focus(); } };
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

        // The settings a player changes, in cards (Display, Picture, Controller, Overlay and effects): each row a name, a
        // one-line hint and the control; shown only when the build has that setting. A row changed from the build's own has an
        // accent stripe, and each card a Reset.
        class FriendlyRow { public string Label, Hint, Tip; public PlaySet Row; public FrameworkElement Control; public bool Changed, AtDefault; public Action Reset; }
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
            ["HDR"] = "Needs Windows in HDR mode too.",
            ["HDR peak brightness"] = "The brightest highlights, in nits.",
            ["HDR paper white"] = "How bright white menus and text are, in nits.",
            ["DualSense triggers"] = "Resistance in a DualSense's triggers.",
            ["DualSense light bar"] = "The coloured light on a DualSense.",
            ["Performance overlay"] = "Frame rate and timings over the game.",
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
            var up = find(@"(^|_)UPSCALER$");
            string upVal = up == null ? "" : (up.Value != "" ? up.Value : up.Dflt ?? "").ToLowerInvariant();
            if (up != null)
            {
                // by plain name, only what this build has (its settings' values, and the names its program knows)
                var names = new[] { "dlss-rr", "dlss", "dlaa", "fsr", "xess", "dittosr", "off" };
                var have = new HashSet<string>(new[] { up.Own, up.Value, up.Dflt }.Where(v => !string.IsNullOrEmpty(v)).Select(v => v.ToLowerInvariant()));
                var labels = up.Info.Choices.ToDictionary(c => c.Key, c => c.Value, StringComparer.OrdinalIgnoreCase);
                string mk = ""; try { mk = Gpu.Main()?.Vendor ?? ""; } catch { } bool nvidia = mk == "" || mk == "nvidia";   // (the card games draw on, by its PCI id)
                var opts = names.Where(n => have.Contains(n) || n == "off" || ExeHas(k.Exe, n)).Select(n => new KeyValuePair<string, string>(n, (labels.TryGetValue(n, out var lb) ? lb : n) + (!nvidia && Regex.IsMatch(n, "^(dlss|dlaa)") ? "  (needs an NVIDIA card)" : ""))).ToList();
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
            var sc = find(@"(UPSCALER_SCALE|RENDER_SCALE|RESOLUTION_SCALE)$");
            if (sc != null && !(upVal == "dlaa" || upVal == "off"))
                add("Render scale", tipOf(sc), sc, SegsFor(sc, new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("0.6667", "Quality"), new KeyValuePair<string, string>("0.58", "Balanced"), new KeyValuePair<string, string>("0.5", "Performance") }, false));
            else if (sc != null) used.Remove(sc.Key);
            var res = find(@"(^|_)RESOLUTION$");
            if (res != null)
            {
                var modes = Win32Modes().Select(m => new KeyValuePair<string, string>(m.Key, m.Value.Replace(" (native)", ""))).ToList();
                foreach (var v in new[] { res.Value, res.Dflt }) { var cur = Regex.Replace(v ?? "", @"\s*[x×]\s*", "x"); if (cur != "" && !modes.Any(o => o.Key == cur)) modes.Add(new KeyValuePair<string, string>(cur, cur.Replace("x", " × "))); }
                add("Resolution", tipOf(res), res, DropFor(res, modes, 230));
            }
            var cap = find(@"(FRAME_RATE|FRAME_CAP|FPS_LIMIT|FPS_CAP|MAX_FPS)$");
            if (cap != null)
            {
                var unl = Regex.IsMatch(cap.Value, "^(unlimited|0)$", RegexOptions.IgnoreCase) ? cap.Value : ExeHas(k.Exe, "unlimited") ? "unlimited" : "0";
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
            switches(new[] { @"PERF_OVERLAY$", "Performance overlay" }, new[] { @"MOTION_BLUR$|(^|_)BLUR$", "Motion blur" });
            // (a build without a motion blur setting gets no row: nothing to set)
            foreach (var c in cards.Where(c => c.Value.Count > 0)) host.Children.Add(FriendlyCard(c.Key, c.Value));
            TB("PlayFriendlyNote").Text = "Saved at once and used the next time you press Play; tests keep their own. Hover a name to see whether the last Play's log shows it took effect.";
            return used;
        }
        // One card: its heading and Reset (when something in it is changed), then its rows.
        FrameworkElement FriendlyCard(string title, List<FriendlyRow> items)
        {
            var sp = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            if (items.Any(i => i.Changed && i.Reset != null))
            {
                var reset = new TextBlock { Text = "Reset", FontSize = 11, Foreground = Brush("#FFA45C"), Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Back to the build's own for everything in " + title };
                reset.MouseLeftButtonUp += (s, e) => { e.Handled = true; foreach (var i in items.Where(i => i.Changed && i.Reset != null)) i.Reset(); win.Dispatcher.BeginInvoke(new Action(SafeRefresh)); };
                DockPanel.SetDock(reset, Dock.Right); head.Children.Add(reset);
            }
            // the heading folds the card open and closed (remembered per card)
            bool open = Lab.Get("PlayCard." + title, "1") != "0";
            var chev = new TextBlock { Text = open ? "\uE70D" : "\uE76C", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 9, Foreground = Brush("#8E86A0"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) };
            head.Children.Add(chev);
            var tt = new TextBlock { Text = title.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brush("#8E86A0"), VerticalAlignment = VerticalAlignment.Center };
            if (!open) { var ch = items.Count(i => i.Changed); tt.Inlines.Add(new System.Windows.Documents.Run("   " + items.Count + " setting" + (items.Count == 1 ? "" : "s") + (ch > 0 ? $", {ch} changed" : "")) { FontWeight = FontWeights.Normal, Foreground = Brush("#6E667E") }); }
            head.Children.Add(tt);
            var bar = new Border { Child = head, Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = open ? "Click to fold " + title : "Click to open " + title };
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
                bool hintShown = !string.IsNullOrEmpty(it.Hint) && (keptHints.Contains(it.Label) || !friendlyHints.TryGetValue(it.Label, out var stock) || stock != it.Hint);
                if (!hintShown && !string.IsNullOrEmpty(it.Hint)) text.ToolTip = it.Hint + "\n\n" + tip;
                if (hintShown) text.Children.Add(new TextBlock { Text = it.Hint, FontSize = 11, Foreground = Brush("#8E86A0"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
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
                          ?? names.Select(n => env + n).FirstOrDefault(x => !rows.Any(y => string.Equals(y.Key, x, StringComparison.OrdinalIgnoreCase)) && ExeHas(k.Exe, x));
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
                    var have = i.Choices.Where(c => ExeHas(k.Exe, c.Key)).ToList();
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
                Content = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, Foreground = Brush("#B5ACC4") }, ToolTip = "Back to the build's own: " + (r.Own != "" ? ValueText(r, r.Own) : DefaultText(r)) };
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
                set.Add(key); ((System.Windows.Controls.Primitives.Popup)ui["PlayAddPop"]).IsOpen = false; E<TextBox>("PlayAddSearch").Text = "";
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
            if (Regex.IsMatch(typed, @"^[A-Z][A-Z0-9_]{2,}$") && !listed.Contains(typed) && !cands.Any(c => c.Key == typed))
            {
                var b = new Button { Style = (Style)win.FindResource("Tool"), Height = double.NaN, Padding = new Thickness(10, 8, 10, 8), Content = new TextBlock { Text = "Add " + typed + " as typed (a name this list doesn't know)", FontSize = 12, Foreground = Brush("#FFA45C"), TextWrapping = TextWrapping.Wrap } };
                b.Template = AddItemTemplate(); b.Click += (s, e) => pick(typed); list.Children.Add(b);
            }
            if (list.Children.Count == 0) list.Children.Add(new TextBlock { Text = srcInfo.Count == 0 ? "This build's source isn't on this PC, so its settings aren't known. Type a setting's full name (e.g. " + env + "HDR) to add it." : "Nothing matches. Type a setting's full name to add it as typed.", Foreground = Brush("#7E7590"), FontSize = 12, Margin = new Thickness(10, 8, 10, 8), TextWrapping = TextWrapping.Wrap });
        }
        static ControlTemplate addItemTpl;
        static ControlTemplate AddItemTemplate()
        {
            if (addItemTpl != null) return addItemTpl;
            addItemTpl = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate TargetType=\"Button\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Border x:Name=\"b\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" Background=\"Transparent\" CornerRadius=\"6\" Padding=\"{TemplateBinding Padding}\" Cursor=\"Hand\"><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"b\" Property=\"Background\" Value=\"#2A2533\"/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            return addItemTpl;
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
        string blurKey; bool blurForced;
        static readonly Regex adapterRx = new Regex(@"(D3D12_|DXGI_|VK_|VULKAN_)?ADAPTER$|(^|_)GPU(_NAME|_INDEX|_PICK)?$", RegexOptions.IgnoreCase);
        static List<string> gpus;
        // the PC's real graphics cards (not Microsoft's basic or remote ones)
        static List<string> Gpus()
        {
            if (gpus != null) return gpus;
            var o = new List<string>();
            try { using (var s = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_VideoController")) foreach (System.Management.ManagementObject m in s.Get()) { var n = Convert.ToString(m["Name"]); if (n != "" && !Regex.IsMatch(n, "Basic|Virtual|Parsec|Remote|Meta|Software", RegexOptions.IgnoreCase)) o.Add(n); } }
            catch { }
            return gpus = o.Distinct().ToList();
        }
        // a card's own memory, GB (the display driver's registry entry), or null
        static double? GpuMemGb(string name)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    foreach (var sk in k.GetSubKeyNames()) { try { using (var s = k.OpenSubKey(sk)) { if (s?.GetValue("DriverDesc") as string != name) continue; var m = Gpu.Bytes(s.GetValue("HardwareInformation.qwMemorySize")) ?? Gpu.Bytes(s.GetValue("HardwareInformation.MemorySize")); if (m > 0) return m.Value / (1L << 30); } } catch { } }
            }
            catch { }
            return null;
        }
        // a short part of a card's name that no other card has ("RTX 5070 Ti", "R5 430")
        static string ShortGpu(string name, List<string> all)
        {
            var words = Regex.Replace(name, @"^(NVIDIA|AMD|Intel\(R\)|Intel)\s+(GeForce\s+|Radeon\s+|Arc\s+)?", "", RegexOptions.IgnoreCase).Trim();
            return all.Count(c => c.IndexOf(words, StringComparison.OrdinalIgnoreCase) >= 0) == 1 ? words : name;
        }
        void SavePlaySets(PlaySet _)
        {
            var k = FindBuild(playPick); var rows = allSets; if (k == null || rows == null) return;
            // only what differs from the build's own is kept (an empty value: not passed at all)
            var lines = rows.Where(r => r.IsChanged && !(r.Own == "" && r.Value == "")).Select(r => r.Key + "=" + r.Value).ToList();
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
            var pop = (System.Windows.Controls.Primitives.Popup)ui["PlayAddPop"];
            E<Button>("PlayAddBtn").Click += (s, e) => { FillAddList(); pop.IsOpen = true; win.Dispatcher.BeginInvoke(new Action(() => E<TextBox>("PlayAddSearch").Focus()), System.Windows.Threading.DispatcherPriority.Input); };
            E<TextBox>("PlayAddSearch").TextChanged += (s, e) => { ui["PlayAddHint"].Visibility = E<TextBox>("PlayAddSearch").Text == "" ? Visibility.Visible : Visibility.Collapsed; FillAddList(); };
            E<TextBox>("PlayAdvSearch").TextChanged += (s, e) => { ui["PlayAdvHint"].Visibility = E<TextBox>("PlayAdvSearch").Text == "" ? Visibility.Visible : Visibility.Collapsed; FillAdvanced(); };
            E<TextBox>("PlayAdvSearch").KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) E<TextBox>("PlayAdvSearch").Text = ""; };
            E<Button>("PlaySetsReset").Click += (s, e) =>
            {
                var k = FindBuild(playPick); if (k == null) return;
                try { var f = PlaySetFile(k.Name); if (File.Exists(f)) File.Delete(f); } catch { }
                addedKeys.Remove(k.Name); setsFor = null; SafeRefresh();
            };
        }
    }
}
