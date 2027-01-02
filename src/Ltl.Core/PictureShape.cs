// Play's Picture shape: 16:9, 4:3 or wider, set up the same way for every build (the owner, 19 Dec 2026).
// 16:9 is the game's own shape: the build's Resolution setting picks the size. For 4:3 and wider the Lab reads from the build's
// program which sizes it really draws, and offers those and no others (Way). A build says it in one of these ways, by what is in
// its program and never by its name:
//   its list    its own Resolution knows the size (Tequila, Vodka Continued, Warp: 1600x1200)
//   its aspect  a setting for the shape beside Resolution, whose choices name the size: "4:3 (1920 × 1440)" (Darner and its kin)
//   the add-on  VI-Ultrawide (outcome's in-memory patcher for the game) built in: any size. Play turns its switch on, leaves the
//               build's Resolution unset (a listed size fights the add-on for the same settings field) and writes the size into
//               ultrawide\uw-options.ini beside the build's exe. A pack can name the switch too: `ultrawide=<switch>`
//   its pack    `shape_size=<setting>`: its own size setting takes any size (nativ64)
// A build with none of them stays 16:9, and the window says so: such builds draw 16:9 between black bars at a 4:3 size, or stretch it.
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
        // Where Play writes the size: there, and into the file one folder up when there is one. A build with a second game in a folder of its
        // own (Tequila's native\) reads the file of its first one, once that is there.
        public static IEnumerable<string> UwInis(string exe)
        {
            yield return UwIni(exe);
            if (Path.GetDirectoryName(exe) is { Length: > 0 } own && UwIni(own) is var up && File.Exists(up)) yield return up;
        }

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
            var usual = shape == "4:3" ? new[] { "2048x1536", "1920x1440", "1600x1200", "1440x1080", "1280x960", "1024x768" } : shape == "wide" ? new[] { "5120x1440", "3840x1600", "3440x1440", "2560x1080" } : new string[0];
            foreach (var u in usual) if (seen.Add(u)) l.Add(new KeyValuePair<string, string>(u, u.Replace("x", " × ")));
            // (the monitor's own size first when it has this shape)
            var mine = l.FindIndex(x => x.Key == native); if (mine > 0) { var n = l[mine]; l.RemoveAt(mine); l.Insert(0, n); }
            return l;
        }

        // How a build is brought to draw a size that is not 16:9: the settings it is given. null: it can't, or (wait: false, for the
        // window) its program is still being read. How: in words for the window and the play log.
        public sealed class Told { public string How; public Dictionary<string, string> Give; public bool AddOn, SeriesX; }
        public static Told Way(Engine eng, string exe, string size, bool wait)
        {
            var m = Regex.Match(size ?? "", @"^(\d{3,4})x(\d{3,4})$"); if (!m.Success || eng == null) return null;
            Told by(string how, params (string Name, string Value)[] give) => new Told { How = how, Give = give.ToDictionary(g => g.Name, g => g.Value) };
            if (!string.IsNullOrEmpty(eng.ShapeSize) && string.IsNullOrEmpty(eng.Ultrawide)) return by(eng.ShapeSize + "=" + size + ", the build's own", (eng.ShapeSize, size));
            string list = eng.Env + "RESOLUTION", aspect = eng.Env + "ASPECT";
            if (!string.IsNullOrEmpty(eng.Env) && ExeWords.Names(exe, list, wait))
            {
                if (ExeWords.Has(exe, size, wait)) return by(list + "=" + size + ", the build's own", (list, size));
                // (it starts from the 16:9 size with as many lines, and with the settings of Series X only)
                int h = int.Parse(m.Groups[2].Value);
                if (ExeWords.Names(exe, aspect, wait)) foreach (var word in Of(size) == "4:3" ? new[] { "4:3" } : new[] { "21:9", "32:9" })
                    if (ExeWords.Has(exe, $"{word} ({m.Groups[1].Value} × {h})", wait)) { var t = by(aspect + "=" + word + ", the build's own", (aspect, word), (list, $"{h * 16 / 9}x{h}")); t.SeriesX = true; return t; }
            }
            if (string.IsNullOrEmpty(eng.Ultrawide)) return null;
            var add = by(eng.Ultrawide + "=1, the ultrawide add-on built into it", (eng.Ultrawide, "1")); add.AddOn = true; return add;
        }
        // The sizes of a shape that a build draws.
        public static List<KeyValuePair<string, string>> SizesOf(Engine eng, string exe, string shape, bool wait) => Sizes(shape).Where(s => Way(eng, exe, s.Key, wait) != null).ToList();

        // At Play: what the picked shape asks of the build, over the settings it is given. Returns a line for the play log (null:
        // nothing to do); options: what goes into the add-on's options file before the game starts (null: nothing).
        public static string Apply(Engine eng, string exe, Dictionary<string, string> set, Dictionary<string, string> over, out Dictionary<string, string> options)
        {
            options = null;
            var sw = eng?.Ultrawide; var shape = over.TryGetValue(Key, out var s) && s != "" ? s : "16:9";
            if (shape == "16:9") { if (string.IsNullOrEmpty(sw)) return null; set[sw] = "0"; return "Picture shape: 16:9 (" + sw + "=0)"; }   // (a build without the add-on: its own Resolution as the person set it)
            var size = over.TryGetValue(SizeKey, out var z) && Of(z) == shape && Way(eng, exe, z, true) != null ? z : SizesOf(eng, exe, shape, true).FirstOrDefault().Key;
            if (size == null) return "Picture shape: 16:9 (this build has no " + (shape == "wide" ? "wider" : shape) + " picture)";
            var way = Way(eng, exe, size, true);
            foreach (var key in set.Keys.Where(x => x == sw || x.StartsWith(eng.Env) && Regex.IsMatch(x, SettingName.Resolution)).ToList()) set.Remove(key);
            foreach (var kv in way.Give) set[kv.Key] = kv.Value;
            var wh = size.Split('x'); if (way.AddOn) options = new Dictionary<string, string> { ["auto_res"] = "false", ["res_x"] = wh[0], ["res_y"] = wh[1] };
            return "Picture shape: " + shape + " at " + size + " (" + way.How + (way.AddOn ? ", " + UwIni(exe) : "") + ")";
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
