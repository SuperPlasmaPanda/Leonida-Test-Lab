// Play's Picture shape: 16:9, 4:3 or wider, set up the same way for every build (the owner, 19 Dec 2026).
// 16:9 is the game's own shape: the build's Resolution setting picks the size. 4:3 and wider need the VI-Ultrawide
// add-on (outcome's in-memory patcher for the game): a build pack says the add-on is built in with `ultrawide=<switch>`
// (VODKA: LARP_ULTRAWIDE, Beer: BEER_ULTRAWIDE). Play then turns that switch on, leaves the build's own Resolution
// unset (a listed size fights the add-on for the same settings field) and writes the size into the add-on's
// ultrawide\uw-options.ini beside the build's exe. A build that draws any shape itself through its own size setting says so
// with `shape_size=<setting>` (nativ64: NATIV64_VKX_RESOLUTION, 4:3 at 2048x1536 seen drawn full frame, 21 Dec 2026): Play
// then puts the size there. Other builds stay 16:9 for now.
// Benchmarks never read Play settings: they stay 16:9 at 2560x1440.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Path = System.IO.Path;

namespace Ltl
{
    public partial class MainUi
    {
        internal const string ShapeKey = "LAB:SHAPE", ShapeResKey = "LAB:SHAPE_RES";
        internal static readonly string[] Shapes = { "16:9", "4:3", "wide" };

        // The add-on's options file of a build: ultrawide\uw-options.ini beside its exe.
        internal static string UwIni(string exe) => Path.Combine(Path.GetDirectoryName(exe) ?? "", "ultrawide", "uw-options.ini");

        // Which shape a size is: 4:3 (and 5:4) under 1.45, wider than 16:9 over 1.9, else 16:9 (16:10 too).
        internal static string ShapeOf(string wxh)
        {
            var m = Regex.Match(wxh ?? "", @"^(\d{3,4})\s*[x×]\s*(\d{3,4})$"); if (!m.Success) return null;
            double r = double.Parse(m.Groups[1].Value) / double.Parse(m.Groups[2].Value);
            return r < 1.45 ? "4:3" : r > 1.9 ? "wide" : "16:9";
        }

        // The sizes offered for a shape: this monitor's own sizes of that shape (its native one first), then the usual
        // sizes of that shape it does not list (the add-on draws them in a borderless window, with bars where shapes differ).
        static List<KeyValuePair<string, string>> ShapeSizes(string shape)
        {
            var l = new List<KeyValuePair<string, string>>(); var seen = new HashSet<string>();
            string native = null;
            try
            {
                var now = Os.Desktop.ScreenSize(); native = $"{now.Width}x{now.Height}";
                foreach (var s in Os.Desktop.ScreenSizes().Where(z => z.Width >= 1024 && z.Height >= 720).OrderByDescending(x => x.Item1 * x.Item2))
                {
                    var key = $"{s.Item1}x{s.Item2}"; if (ShapeOf(key) != shape || !seen.Add(key)) continue;
                    l.Add(new KeyValuePair<string, string>(key, $"{s.Item1} × {s.Item2}"));   // (the monitor's own is first, marked Default)
                }
            }
            catch { }
            var usual = shape == "4:3" ? new[] { "2048x1536", "1600x1200", "1440x1080", "1280x960", "1024x768" } : shape == "wide" ? new[] { "5120x1440", "3840x1600", "3440x1440", "2560x1080" } : new string[0];
            foreach (var u in usual) if (seen.Add(u)) l.Add(new KeyValuePair<string, string>(u, u.Replace("x", " × ")));
            // (the monitor's own size first when it has this shape)
            var mine = l.FindIndex(x => x.Key == native); if (mine > 0) { var n = l[mine]; l.RemoveAt(mine); l.Insert(0, n); }
            return l;
        }

        // The Display card's Picture shape rows (and the size for 4:3 / wider). Returns true when the build's own
        // Resolution row is to be shown (16:9, or a build that cannot change shape).
        bool AddShapeRows(List<PlaySet> rows, KnownBuild k, Dictionary<string, string> mine, Action<string, string, PlaySet, FrameworkElement> add)
        {
            var eng = Engine.OfExe(k.Exe) ?? Engine.Victory; var sw = eng.Ultrawide; var own = string.IsNullOrEmpty(sw) ? eng.ShapeSize : null;
            PlaySet row(string key, string dflt, string label, string tip)
            {
                var r = rows.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                if (r == null)
                {
                    r = new PlaySet { Key = key, Own = "", Dflt = dflt, Name = label, Tip = tip, Value = mine.TryGetValue(key, out var v) ? v : "", Last = "", LastColor = Brush("#7E7590") };
                    r.Changed = SavePlaySets; rows.Add(r);
                }
                r.Dflt = dflt; r.Name = label; r.Tip = tip; r.Hidden = true;
                r.Info = new SetInfo { Key = key, Label = label, Hint = "", Group = "Graphics", Kind = "choice" };
                return r;
            }
            if (string.IsNullOrEmpty(sw) && string.IsNullOrEmpty(own))
            {
                var t = new TextBlock { Text = "16:9 only", Foreground = Brush("#B5ACC4"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                cardsAdd(add, "Picture shape", "This build has no ultrawide add-on built in, so it draws the game's own 16:9 picture. 4:3 and wider pictures need VI-Ultrawide inside the build (VODKA and Beer have it).", t);
                return true;
            }
            var shape = row(ShapeKey, "16:9", "Picture shape", "The shape of the game's picture.\n16:9: the game's own shape; the Resolution below picks its size.\n4:3 or Wider: VI-Ultrawide (built into this build) reshapes the game, its menus and HUD; " + sw + " is turned on and the size goes into ultrawide\\uw-options.ini.\nThe intro movie and title cards still look zoomed at 4:3 (the add-on does not reshape them yet).");
            add("Picture shape", shape.Tip, shape, SegsFor(shape, new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("16:9", "16:9"), new KeyValuePair<string, string>("4:3", "4:3"), new KeyValuePair<string, string>("wide", "Wider") }, false));
            var cur = shape.Value != "" ? shape.Value : "16:9";
            if (cur == "16:9") return true;
            var sizes = ShapeSizes(cur);
            var size = row(ShapeResKey, sizes.FirstOrDefault().Key, "Resolution", "The picture's size at this shape, written into the add-on's options file when Play starts.");
            // (a size picked for the other shape is not kept: the first size of this shape again)
            if (size.Value != "" && ShapeOf(size.Value) != cur) size.Value = "";
            add("Resolution", size.Tip, size, DropFor(size, sizes, 230));
            if (own != null) { cardsAdd(add, "How", "This build draws any shape itself: the size goes into its own setting " + own + ".", new TextBlock { Text = "The build's own", Foreground = Brush("#B5ACC4"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center }); return false; }
            cardsAdd(add, "How", "Done by the VI-Ultrawide add-on built into this build (" + sw + "). The build's own Resolution setting is left on its default, as the add-on needs.", new TextBlock { Text = "Built-in Ultrawide add-on", Foreground = Brush("#4FD1A5"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Intro movie and title cards still look zoomed (an add-on limit)." });
            return false;
        }
        static void cardsAdd(Action<string, string, PlaySet, FrameworkElement> add, string label, string tip, FrameworkElement control) => add(label, tip, null, control);

        // At Play: what the picked shape asks of the build. Returns a line for the play log (null: nothing to do).
        internal static string ApplyShape(KnownBuild k, Engine eng, ProcessStartInfo psi, Dictionary<string, string> over)
        {
            var sw = eng?.Ultrawide; var shape = over.TryGetValue(ShapeKey, out var s) && s != "" ? s : "16:9";
            if (string.IsNullOrEmpty(sw))
            {
                // (a build that draws any shape itself: 16:9 leaves its own Resolution as the person set it)
                var own = eng?.ShapeSize; if (string.IsNullOrEmpty(own) || shape == "16:9") return null;
                var at = over.TryGetValue(ShapeResKey, out var oz) && ShapeOf(oz) == shape ? oz : ShapeSizes(shape).FirstOrDefault().Key;
                if (at == null) return "Picture shape: " + shape + " (no size known: the build's own Resolution is used)";
                psi.EnvironmentVariables[own] = at; return "Picture shape: " + shape + " at " + at + " (" + own + "=" + at + ", the build's own)";
            }
            if (shape == "16:9") { psi.EnvironmentVariables[sw] = "0"; return "Picture shape: 16:9 (" + sw + "=0)"; }
            var size = over.TryGetValue(ShapeResKey, out var z) && ShapeOf(z) == shape ? z : ShapeSizes(shape).FirstOrDefault().Key;
            psi.EnvironmentVariables[sw] = "1";
            // (the build's own Resolution stays unset: a size it lists fights the add-on for the game's settings field)
            foreach (var key in psi.EnvironmentVariables.Keys.Cast<string>().Where(x => x.StartsWith(eng.Env) && Regex.IsMatch(x, @"(^|_)RESOLUTION$")).ToList()) psi.EnvironmentVariables.Remove(key);
            if (size == null) return "Picture shape: " + shape + " (no size known: the add-on uses the monitor's own)";
            var m = Regex.Match(size, @"^(\d+)x(\d+)$");
            SetUwOptions(UwIni(k.Exe), new Dictionary<string, string> { ["auto_res"] = "false", ["res_x"] = m.Groups[1].Value, ["res_y"] = m.Groups[2].Value });
            return "Picture shape: " + shape + " at " + size + " (" + sw + "=1, " + UwIni(k.Exe) + ")";
        }

        // Sets options in the add-on's ini, keeping its comments and every other line. A missing file is made with just
        // these lines (the add-on adds the rest at its next start).
        internal static void SetUwOptions(string file, Dictionary<string, string> set)
        {
            var lines = File.Exists(file) ? File.ReadAllLines(file).ToList() : new List<string>();
            var left = new Dictionary<string, string>(set, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < lines.Count; i++)
            {
                var m = Regex.Match(lines[i], @"^\s*([A-Za-z_]+)\s*=");
                if (m.Success && left.TryGetValue(m.Groups[1].Value, out var v)) { lines[i] = m.Groups[1].Value + " = " + v; left.Remove(m.Groups[1].Value); }
            }
            foreach (var kv in left) lines.Add(kv.Key + " = " + kv.Value);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, string.Join("\r\n", lines) + "\r\n");
        }
    }
}
