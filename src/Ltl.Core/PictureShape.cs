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
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class PictureShape
    {
        public const string Key = "LAB:SHAPE", SizeKey = "LAB:SHAPE_RES";
        public static readonly string[] Shapes = { "16:9", "4:3", "wide" };

        // The add-on's options file of a build: ultrawide\uw-options.ini beside its exe.
        public static string UwIni(string exe) => Path.Combine(Path.GetDirectoryName(exe) ?? "", "ultrawide", "uw-options.ini");

        // Which shape a size is: 4:3 (and 5:4) under 1.45, wider than 16:9 over 1.9, else 16:9 (16:10 too).
        public static string Of(string wxh)
        {
            var m = Regex.Match(wxh ?? "", @"^(\d{3,4})\s*[x×]\s*(\d{3,4})$"); if (!m.Success) return null;
            double r = double.Parse(m.Groups[1].Value) / double.Parse(m.Groups[2].Value);
            return r < 1.45 ? "4:3" : r > 1.9 ? "wide" : "16:9";
        }

        // The sizes offered for a shape: this monitor's own sizes of that shape (its native one first), then the usual
        // sizes of that shape it does not list (the add-on draws them in a borderless window, with bars where shapes differ).
        public static List<KeyValuePair<string, string>> Sizes(string shape)
        {
            var l = new List<KeyValuePair<string, string>>(); var seen = new HashSet<string>();
            string native = null;
            try
            {
                var now = Os.Desktop.ScreenSize(); native = $"{now.Width}x{now.Height}";
                foreach (var s in Os.Desktop.ScreenSizes().Where(z => z.Width >= 1024 && z.Height >= 720).OrderByDescending(x => x.Item1 * x.Item2))
                {
                    var key = $"{s.Item1}x{s.Item2}"; if (Of(key) != shape || !seen.Add(key)) continue;
                    l.Add(new KeyValuePair<string, string>(key, $"{s.Item1} × {s.Item2}"));   // (the monitor's own is first, marked Default)
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var usual = shape == "4:3" ? new[] { "2048x1536", "1600x1200", "1440x1080", "1280x960", "1024x768" } : shape == "wide" ? new[] { "5120x1440", "3840x1600", "3440x1440", "2560x1080" } : new string[0];
            foreach (var u in usual) if (seen.Add(u)) l.Add(new KeyValuePair<string, string>(u, u.Replace("x", " × ")));
            // (the monitor's own size first when it has this shape)
            var mine = l.FindIndex(x => x.Key == native); if (mine > 0) { var n = l[mine]; l.RemoveAt(mine); l.Insert(0, n); }
            return l;
        }

        // At Play: what the picked shape asks of the build, over the settings it is given. Returns a line for the play log (null:
        // nothing to do); options: what goes into the add-on's options file before the game starts (null: nothing).
        public static string Apply(Engine eng, string exe, Dictionary<string, string> set, Dictionary<string, string> over, out Dictionary<string, string> options)
        {
            options = null;
            var sw = eng?.Ultrawide; var shape = over.TryGetValue(Key, out var s) && s != "" ? s : "16:9";
            if (string.IsNullOrEmpty(sw))
            {
                // (a build that draws any shape itself: 16:9 leaves its own Resolution as the person set it)
                var own = eng?.ShapeSize; if (string.IsNullOrEmpty(own) || shape == "16:9") return null;
                var at = over.TryGetValue(SizeKey, out var oz) && Of(oz) == shape ? oz : Sizes(shape).FirstOrDefault().Key;
                if (at == null) return "Picture shape: " + shape + " (no size known: the build's own Resolution is used)";
                set[own] = at; return "Picture shape: " + shape + " at " + at + " (" + own + "=" + at + ", the build's own)";
            }
            if (shape == "16:9") { set[sw] = "0"; return "Picture shape: 16:9 (" + sw + "=0)"; }
            var size = over.TryGetValue(SizeKey, out var z) && Of(z) == shape ? z : Sizes(shape).FirstOrDefault().Key;
            set[sw] = "1";
            // (the build's own Resolution stays unset: a size it lists fights the add-on for the game's settings field)
            foreach (var key in set.Keys.Where(x => x.StartsWith(eng.Env) && Regex.IsMatch(x, SettingName.Resolution)).ToList()) set.Remove(key);
            if (size == null) return "Picture shape: " + shape + " (no size known: the add-on uses the monitor's own)";
            var m = Regex.Match(size, @"^(\d+)\s*[x×]\s*(\d+)$");
            options = new Dictionary<string, string> { ["auto_res"] = "false", ["res_x"] = m.Groups[1].Value, ["res_y"] = m.Groups[2].Value };
            return "Picture shape: " + shape + " at " + size + " (" + sw + "=1, " + UwIni(exe) + ")";
        }

        // Sets options in the add-on's ini, keeping its comments and every other line. A missing file is made with just
        // these lines (the add-on adds the rest at its next start).
        public static void SetUwOptions(string file, Dictionary<string, string> set)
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
