// The rows of the Analysis window's Summary page about a run's settings: what was asked, what the game's log shows, in the words a
// person reads. No judging here of a setting that has a rule: its colour is the settings check's own verdict (SettingsCheck.cs), and
// what is shown is read from the very line that decided it. Two rows have no rule, as they are no setting's value: a controller that
// reached the game, and whether the build saw every setting the test gave.
//   Of     pure: the check's result and the whole log -> the page
//   Load   a run's page: from its settings-check.json, else (a run from before this, or from another version) worked out from its log
//          and settings and kept while the Lab is open; the run's files are not changed
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class SettingsRows
    {
        // Raised when a rule or a row changes, so that pages kept by an older version are worked out again.
        public const int Version = 3;
        // State: ok, bad (the log shows something else), warn (worth knowing), info (not asked, or the log does not tell).
        public class Row { public string Name, Asked, Got, State, Tip; }
        // Left: what was left out, with its proof (null on a page read from its file: the file has it as left_out).
        // Hitches, Shaders: the log's own lines of them in the timed seconds; -1: no log, or none with the time on its lines.
        public class Page { public List<Row> Rows = new List<Row>(); public int Hitches = -1, Shaders = -1; public LeftOut.Seen Left; }

        internal const string Silent = "Not in the log";
        static string State(params bool?[] verdicts) => verdicts.Contains(false) ? "bad" : verdicts.Contains(true) ? "ok" : "info";
        static string Times(string size) => (size ?? "").Replace("x", "×");
        // The last value asked by a setting of this name under the build's prefix (LARP_, or NATIV64_VKX_); null: not asked.
        static string Asked(SettingsCheck.Item i, string name)
        {
            var l = i.Asked.LastOrDefault(x => Regex.IsMatch(x.Split('=')[0], @"^[A-Z0-9]+_(VKX_)?(" + name + ")$")); return l?.Substring(l.IndexOf('=') + 1).Trim();
        }

        // Pure. r: every rule against this log. kept: the run has a log. timed: the lines of <run>-timed.txt.
        // game: what the game itself held (HeldSettings.cs): its sizes are shown where the log names none, as with a build that never logs them.
        public static Page Of(SettingsCheck.Result r, IEnumerable<string> asked, IEnumerable<string> log, bool kept, IEnumerable<string> timed, Dictionary<string, string> game = null)
        {
            var p = new Page(); var u = r.Upscaler ?? new Upscale.Seen(); string pad = null, start = null;
            Count(p, log, timed, l => { if (pad == null && l.Contains("host pads: connected")) pad = l; if (start == null && l.Contains(" start: ") && l.Contains("switches=")) start = l; });
            SettingsCheck.Item item(string name) => r.Items.FirstOrDefault(i => i.Name == name) ?? new SettingsCheck.Item { Name = name };
            void add(string name, string ask, string got, string state, string tip = null) => p.Rows.Add(new Row { Name = name, Asked = ask, Got = got, State = state, Tip = tip });

            var size = item("Picture size"); var aSize = InShape(Asked(size, "RESOLUTION"), Asked(size, "ASPECT")); var gotSize = SizeIn(size, aSize) ?? (u.OutW > 0 && !u.Counted ? u.OutW + "x" + u.OutH : null) ?? game?.GetValueOrDefault("picture size");
            add("Resolution", aSize == null ? null : Times(aSize), gotSize == null ? Silent : Times(gotSize), Regex.IsMatch(aSize ?? "", @"^\d+x\d+$") ? State(size.Ok) : "info", "The picture the game outputs (its back buffer)");

            var up = item("Upscaler / RR"); var mode = item("Upscaler mode"); var aUp = Asked(up, "UPSCALER"); var aMode = Asked(mode, "UPSCALER_SCALE") ?? mode.Asked.Select(l => l.Substring(l.IndexOf('=') + 1).Trim()).LastOrDefault();
            double share = Upscale.RatioOf(aMode); bool? kind = up.Asked.Count > 0 ? Upscale.KindOk(up.Asked, r.Upscaler, up.Said) : null;
            add("Upscaler", aUp == null && aMode == null ? null : string.Join(", ", new[] { aUp, aMode == null ? null : share > 0 ? share.ToString("0.00", U.Inv) : aMode }.Where(x => x != null)), UpscalerIn(u, aUp, kind) is var made && made == Silent ? DrawnIn(game) ?? Silent : made, State(kind, mode.Asked.Count > 0 ? mode.Ok : null), "The upscaler the game made, and the share of the output it draws at");

            bool? aRr = Upscale.RrAsked(up.Asked), rr = Upscale.RrShown(up.Asked, r.Upscaler);
            add("Ray Reconstruction", aRr == null ? null : aRr == true ? "On" : "Off", rr == null ? Silent : rr == true ? "On" : "Off", State(Upscale.RrOk(up.Asked, r.Upscaler)), "DLSS Ray Reconstruction in place of the game's own denoisers");

            var cap = item("Frame cap"); var aCap = cap.Asked.Where(l => !l.Split('=')[0].Contains("PACING")).Select(l => l.Substring(l.IndexOf('=') + 1).Trim()).LastOrDefault();
            string fps(string c) => Community.NoCap(c) ? "Uncapped" : c + " fps";
            add("Frame cap", aCap == null ? null : fps(aCap), CapIn(cap, aCap) is string c ? c.Contains("measured") ? c : fps(c) : Silent, State(cap.Ok), "The fps the game is held to");

            var fg = item("Frame generation"); var gotFg = FrameGenIn(fg);
            var aFg = fg.Asked.Count > 0 ? string.Join(", ", fg.Asked.Select(l => l.Substring(l.IndexOf('=') + 1).Trim()).Distinct()) : r.Started.Where(f => f.Key == "frame_generation").Select(f => f.Value).FirstOrDefault();
            add("Frame generation", aFg, gotFg, fg.Ok == null && gotFg.StartsWith("On") ? "warn" : State(fg.Ok), "On: generated frames are counted in the fps, so it is not like for like with a run without it");

            var blur = item("Motion blur"); var word = Regex.Match(blur.Said, @"\b(?:(on|enabled|true|1)|(off|disabled|false|0))\b", RegexOptions.IgnoreCase);
            add("Motion blur", blur.Asked.Select(l => l.Substring(l.IndexOf('=') + 1).Trim()).LastOrDefault(), !word.Success ? Silent : word.Groups[1].Success ? "On" : "Off", State(blur.Ok));

            // (what else the check looked at and was asked, or found wrong: nothing it says is left out here)
            foreach (var i in r.Items.Where(i => !Regex.IsMatch(i.Name, "^(Picture size|Upscaler / RR|Upscaler mode|Frame cap|Frame generation|Motion blur)$") && (i.Asked.Count > 0 || i.Ok == false)))
                add(i.Name.Split('(')[0].Trim(), string.Join(", ", i.Asked.Select(l => l.Substring(l.IndexOf('=') + 1).Trim())), i.Said == "" ? Silent : Regex.Replace(i.Said.Length > 300 ? i.Said.Substring(0, 300) + "…" : i.Said, @"^\S+Z\s+[A-Z]+\s+[\w:]+:\s*", ""), State(i.Ok));

            // what the run did not draw, and how much it did (LeftOut.cs)
            p.Rows.AddRange(LeftOut.Rows(p.Left = LeftOut.Read(asked, log, timed), kept));

            // a benchmark runs with no controller
            var on = Regex.Match(pad ?? "", @"host pads: connected: (.+?) slot="); var given = SettingsCheck.Asked(asked).Select(l => l.Split(new[] { '=' }, 2)).ToList();
            add("Controller", given.Any(l => Regex.IsMatch(l[0], @"^[A-Z0-9]+_(VKX_)?DUALSENSE$") && l[1].Trim() == "0") ? "DualSense off" : null, on.Success ? on.Groups[1].Value.Replace(" Wireless Controller", "") + " connected" : kept ? "None" : Silent, on.Success ? "warn" : kept ? "ok" : "info", "A controller reaching the game can move the view during the timing");
            // every setting the test gave, seen by the build at its start
            if (start != null)
            {
                var pre = Regex.Match(start, @"\(""([A-Z0-9]+_)").Groups[1].Value; var mine = given.Select(l => l[0]).Where(k => pre != "" && k.StartsWith(pre)).ToList(); var missing = mine.Where(k => !start.Contains("(\"" + k + "\", \"")).ToList();
                add("Test's settings", mine.Count + " given", missing.Count == 0 ? "All seen by the build" : $"{missing.Count} not seen: " + string.Join(", ", missing.Take(4)), mine.Count == 0 ? "info" : missing.Count == 0 ? "ok" : "bad", "Each " + pre + " setting of the test, in the list the build printed at its start");
            }
            return p;
        }

        // The size asked, when a shape is asked beside it: as many lines, in that shape (PictureShape.cs).
        static string InShape(string size, string shape)
        {
            var m = Regex.Match(size ?? "", @"^\d+x(\d+)$"); if (!m.Success) return size;
            int h = int.Parse(m.Groups[1].Value); return shape switch { "4:3" => $"{h * 4 / 3}x{h}", "21:9" => $"{h * 43 / 18}x{h}", "32:9" => $"{h * 32 / 9}x{h}", _ => size };
        }
        // The size in the line that decided: the one the upscaler makes; else the one asked when it is there, else the first.
        static string SizeIn(SettingsCheck.Item i, string asked)
        {
            var made = Regex.Match(i.Said, @"\b(?:output|(?:max_)?upscale)\s*=\s*(\d+x\d+)|\boutput size this run: (\d+x\d+)", RegexOptions.IgnoreCase); if (made.Success) return made.Groups[1].Success ? made.Groups[1].Value : made.Groups[2].Value;
            if (i.Ok == true && Regex.IsMatch(asked ?? "", @"^\d+x\d+$")) return asked;
            var any = Regex.Match(i.Said, @"(\d{3,4})\s*[x×]\s*(\d{3,4})"); return any.Success ? any.Groups[1].Value + "x" + any.Groups[2].Value : null;
        }
        static string UpscalerIn(Upscale.Seen u, string asked, bool? kind)
        {
            var k = Upscale.KindIn((asked ?? "").ToLowerInvariant()); var name = u.Named ?? Upscale.Name(u.Kind) ?? (kind == true ? Upscale.Name(k) : null);
            if (name == null && k != null && u.Missing(k) != null) return Upscale.Name(k) + " not available";
            var share = u.Ratio > 0 ? u.Ratio.ToString("0.00", U.Inv) + (u.Drawn != null ? $" ({u.Drawn})" : "") : u.Mode;
            return name == null && share == null ? Silent : string.Join(", ", new[] { name?.Replace("Ray Reconstruction", "RR"), share }.Where(x => x != null));
        }
        static string DrawnIn(Dictionary<string, string> game)
        {
            if (game == null || !game.TryGetValue("drawn at", out var drawn) || !game.TryGetValue("picture size", out var full) || drawn == full) return null;
            double Wide(string size) => U.D(size.Split('x')[0]); return (Wide(drawn) / Wide(full)).ToString("0.00", U.Inv) + $" ({Times(drawn)})";
        }
        static string CapIn(SettingsCheck.Item i, string asked)
        {
            var held = Regex.Match(i.Said, @"^measured: the frames were held at (\d+) fps"); if (held.Success) return held.Groups[1].Value + " fps, measured";
            if (i.Said.StartsWith("measured: ")) return "Not held, measured";
            var named = Regex.Match(i.Said, @"(?:frame_?rate\s*=|made|capped (?:at|to)|cap (?:of|at))\s*(\d+)", RegexOptions.IgnoreCase);
            return CheckRule.CapIn(i.Said) ?? (i.Ok == true ? asked : i.Ok == false && named.Success ? named.Groups[1].Value : null);   // (a line that only lists what was asked is no word on the cap)
        }
        static string FrameGenIn(SettingsCheck.Item i)
        {
            var s = i.Said; if (s.StartsWith("measured: ")) return i.Ok == true ? "Off, measured" : "On, measured";
            var set = Regex.Match(s, @"^frame_generation\s*=\s*(\w+)"); if (s == "") return Silent;
            if (s == CheckRule.FgOffAtStart || set.Success && FrameGenOff.Off(set.Groups[1].Value)) return "Off";
            if (set.Success) return i.Ok == false ? "Set to " + set.Groups[1].Value : Silent;   // (a setting that turns it on is no word that frames were generated)
            var at = Regex.Match(s, @"frame generation by (\w+) at the start, (\d+) generated"); var n = Regex.Match(s, @"\b(\d) generated\b"); var x = Regex.Match(s, @"\bmultiplier=(\d)x");
            return at.Success ? $"On, {at.Groups[1].Value} ({int.Parse(at.Groups[2].Value) + 1}x)" : n.Success ? $"On ({int.Parse(n.Groups[1].Value) + 1}x)" : x.Success ? $"On ({x.Groups[1].Value}x)" : "On";
        }

        // The hitches and the shader and pipeline work the log tells of in the timed seconds, by the times on its lines (UTC).
        static void Count(Page p, IEnumerable<string> log, IEnumerable<string> timed, Action<string> each)
        {
            bool clock = false; int hitches = 0, shaders = 0; var part = new TimedPart(timed);
            foreach (var l in log)
            {
                each(l); if (part.Start == null || l.Length <= 20 || l[4] != '-' || l[10] != 'T') continue;
                clock = true; bool hitch = l.Contains("hitch:"), shader = ShaderLines.Work(l); if (!hitch && !shader || !part.Has(TimedPart.Moment(l))) continue;
                if (hitch) hitches++; if (shader) shaders++;
            }
            if (clock) { p.Hitches = hitches; p.Shaders = shaders; }
        }

        public static Dictionary<string, object> ToJson(Page p) => p == null ? null : new Dictionary<string, object>
        {
            ["version"] = Version, ["hitches_while_timed"] = p.Hitches < 0 ? (object)null : p.Hitches, ["shader_lines_while_timed"] = p.Shaders < 0 ? (object)null : p.Shaders,
            ["rows"] = p.Rows.Select(r => (object)new Dictionary<string, object> { ["name"] = r.Name, ["asked"] = r.Asked, ["got"] = r.Got, ["state"] = r.State, ["tip"] = r.Tip }).ToList(),
        };
        // null: none, or one of another version.
        internal static Page FromJson(object check)
        {
            var p = Json.At(check, "page"); if (Json.N(p, "version") != Version) return null;
            return new Page { Hitches = (int)(Json.N(p, "hitches_while_timed") ?? -1), Shaders = (int)(Json.N(p, "shader_lines_while_timed") ?? -1),
                Rows = Json.L(p, "rows").Select(r => new Row { Name = Json.S(r, "name"), Asked = Json.S(r, "asked"), Got = Json.S(r, "got") ?? "", State = Json.S(r, "state"), Tip = Json.S(r, "tip") }).ToList() };
        }

        static readonly Dictionary<string, Lazy<Page>> worked = new Dictionary<string, Lazy<Page>>();
        static string Key(string dir, string label) => string.Join("|", new[] { "settings-check.json", "game-log.txt", "frametimes.csv", "run.json" }.Select(f => Path.Combine(dir, f)).Concat(new[] { "-switches.txt", "-uncapped.txt", "-pack-settings.txt", "-timed.txt" }.Select(f => Lab.R(label + f)))
            .Select(f => { var i = new FileInfo(f); return i.Exists ? i.LastWriteTimeUtc.Ticks + ":" + i.Length : "-"; }).Prepend(dir));
        // The page as it is known now, without reading the game's log; null: it has to be worked out (Load, off the window's thread).
        public static Page Ready(string dir, string label)
        {
            try
            {
                lock (worked) if (worked.TryGetValue(Key(dir, label), out var k) && k.IsValueCreated) return k.Value;
                return FromJson(Json.Parse(U.Read(Path.Combine(dir, "settings-check.json"))));
            }
            catch { return null; }
        }
        // Reads the whole game log of a run that has no page of this version: once, also when asked twice at the same time.
        public static Page Load(string dir, string label)
        {
            if (Ready(dir, label) is Page now) return now;
            Lazy<Page> w; var key = Key(dir, label);
            lock (worked)
                if (!worked.TryGetValue(key, out w))
                {
                    if (worked.Count >= 200) worked.Clear();   // (a few hundred bytes each)
                    worked[key] = w = new Lazy<Page>(() => SettingsCheck.Of(dir, SettingsCheck.AsGiven(U.Lines(Lab.R(label + "-switches.txt")), U.Lines(Lab.R(label + "-uncapped.txt")), U.Lines(Lab.R(label + "-pack-settings.txt"))), Path.Combine(dir, "game-log.txt"), label).Page);
                }
            try { return w.Value; } catch { lock (worked) worked.Remove(key); throw; }   // (a file held open for a moment: read again next time)
        }
    }
}
