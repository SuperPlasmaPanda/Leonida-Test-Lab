// What a run did not draw: effects and shaders its build left out, by a setting, by its own choice or to get round a fault of the
// card's driver, and how many draws a frame it counted. Read from the settings given and from the build's own log, by shape (no build names).
//   Read   pure: the settings and the whole log -> what was left out
//   Rows   the two rows of it on the run's settings page (SettingsRows.cs)
// It only tells what is known. A build that leaves something out and says nothing can't be seen here, so "nothing found" is never "draws
// everything", and fewer draws are no proof of anything: a build may draw the same picture with fewer. Shaders written by hand in place of
// the game's are not left out, and are not counted here. Never call any of this cheating: what stands here is shown to others.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class LeftOut
    {
        // Name: in a person's words. Said: the build's log says so (else it was only asked for by a setting). Driver: left out because the
        // card's driver fails at it. ByShader: its very shader is left out, which no menu setting takes back. Proof: the setting or the line of the log.
        public class Item { public string Name, Proof; public bool Said, Driver, ByShader; }
        // Draws, Waiting: the build's own count a frame in the timed seconds (the middle one), and how many of them it left out a frame on
        // average because their shader was still being made. null: its log doesn't tell.
        public class Seen { public List<Item> Items = new List<Item>(); public double? Draws, Waiting; }

        const string Haze = "Heat haze", Focus = "Depth of field", Corners = "Vignette", Edges = "Dark screen edges", Water = "Light in water", FarShadows = "Far lamps' ray-traced shadows", Reflect = "Smoothing of reflections";
        // The game's own shaders have the same number in every build. Those builds are known to leave out, from their sources.
        static readonly Dictionary<string, string> shaders = new Dictionary<string, string>
        {
            ["0ae87df57872cddb"] = Haze, ["a9f81cb27f8acf70"] = Haze, ["731a39171b568298"] = Haze, ["9c15f00bc28065f6"] = Haze,
            ["456f02b52910aabc"] = Focus, ["03c01507703d7449"] = Focus, ["8bdf68156179f2a0"] = Focus,
            ["5dc3b25986622949"] = Water, ["6f225b641c5b0708"] = Water,
            ["a1b20bc47e3c9597"] = FarShadows, ["e8c962358d862e3f"] = FarShadows, ["17829ac71aab4e8d"] = FarShadows, ["afeea48bbb9913ad"] = FarShadows,
            ["068786c4b7e04851"] = Reflect, ["0ffd3b911e35e7d0"] = Reflect, ["1069ceb574bc92ca"] = Reflect, ["3c9d23fa83d63d43"] = Reflect, ["4031c6c05fa7ec48"] = Reflect,
            ["441c0b3940ddfa2d"] = Reflect, ["6547aeeef562cc81"] = Reflect, ["780546beec578f2c"] = Reflect, ["81c535cf85fd9fd5"] = Reflect, ["cdaa46da629ca631"] = Reflect,
            ["34992f2b65a789a5"] = "Smoothing of glass", ["02384a60fda6f2d0"] = "Tidying of the card's memory (not seen in the picture)",
            ["cad3ecfdcdcf2a7d"] = "Breaking glass, one pass", ["06a8af4c912176a2"] = "Explosions, one shader",
        };
        // The two that builds leave out only where AMD's driver fails at them.
        static readonly HashSet<string> driverFails = new HashSet<string> { "cad3ecfdcdcf2a7d", "06a8af4c912176a2" };
        // Settings that turn a part of the picture off: their name under any prefix, or in a build's settings file.
        static readonly Dictionary<string, string> effects = new Dictionary<string, string>
        {
            ["heat_haze"] = Haze, ["heatwave"] = Haze, ["dof"] = Focus, ["depth_of_field"] = Focus, ["vignette"] = Corners, ["aim_vignette"] = "Vignette while aiming", ["dark_edges"] = Edges, ["screen_gradient"] = Edges, ["gradient"] = Edges, ["screen_overlay"] = "Screen overlay", ["overlay"] = "Screen overlay",
            ["lens_flare"] = "Lens flares", ["lens_flares"] = "Lens flares", ["water_light"] = Water, ["distant_rt_shadows"] = FarShadows, ["ray_tracing"] = "Ray tracing", ["menu_rt"] = "Ray tracing",
        };
        static readonly Dictionary<string, string> amounts = new Dictionary<string, string> { ["crowd_density"] = "People", ["traffic_density"] = "Traffic" };

        static readonly Regex hash = new Regex(@"(?<![0-9a-f])[0-9a-f]{16}(?![0-9a-f])", RegexOptions.IgnoreCase), off = new Regex("^(0|off|false|no|none|disabled|left out)$", RegexOptions.IgnoreCase), on = new Regex("^(1|on|true|yes|enabled|run)$", RegexOptions.IgnoreCase);
        static readonly Regex key = new Regex(@"^[A-Z0-9]+_(?:VKX_)?([A-Z0-9_]+)$"), menu = new Regex(@"\bsettings: ([a-z_]+) = (.+?)\s*$"), counted = new Regex(@"([\d.]+) draws/frame"), waiting = new Regex(@"dropped per frame: ([\d.]+) without a host pipeline");
        static readonly Regex driver = new Regex(@"workaround|crash|TDR|driver|compiler", RegexOptions.IgnoreCase);

        // Pure. asked: KEY=value as given to the build. log: all of it. timed: the lines of <run>-timed.txt (null: no draws are counted).
        public static Seen Read(IEnumerable<string> asked, IEnumerable<string> log, IEnumerable<string> timed)
        {
            var seen = new Seen(); var found = new Dictionary<string, Item>(); var order = new List<string>();
            void put(string name, bool said, string proof, bool driver = false)
            {
                if (!found.TryGetValue(name, out var had)) { order.Add(name); found[name] = new Item { Name = name, Said = said, Proof = proof, Driver = driver }; }
                else if (said && !had.Said) { had.Said = true; had.Proof = proof; had.Driver = driver; }
                else if (!driver) had.Driver = false;   // (left out for two reasons: the choice is the one to tell)
            }
            void back(string name) { if (found.TryGetValue(name, out var i) && !i.ByShader) { found.Remove(name); order.Remove(name); } }
            // (off: left out. on, or left to the build: what was said before no longer counts)
            void effect(string setting, string value, bool said, string proof)
            {
                var v = value.Trim().Trim('"');
                if (effects.TryGetValue(setting, out var name)) { if (off.IsMatch(v)) put(name, said, proof); else back(name); }
                else if (amounts.TryGetValue(setting, out name))
                {
                    foreach (var o in order.Where(x => x.StartsWith(name + ", ")).ToList()) back(o);
                    if (!U.TryD(v.TrimEnd('%'), out var part)) return; if (v.EndsWith("%") || part > 2) part /= 100;   // (0.5, 50 and 50% are all half)
                    if (part >= 0 && part < 0.995) put($"{name}, {part * 100:0} % of the game's", said, proof);
                }
            }
            void programs(IEnumerable<string> which, bool said, string proof, bool driver = false)
            {
                foreach (var h in which) { var name = shaders.GetValueOrDefault(h, "Shader " + h); put(name, said, proof, driver || driverFails.Contains(h)); found[name].ByShader = true; }
            }
            List<string> Hashes(string s) => hash.Matches(s).Select(m => m.Value.ToLowerInvariant()).Distinct().ToList();

            foreach (var line in SettingsCheck.Asked(asked))
            {
                var k = key.Match(line.Split('=')[0]); if (!k.Success) continue; string name = k.Groups[1].Value, value = line.Substring(line.IndexOf('=') + 1).Trim();
                // (SKIP_SHADERS is another one: it only leaves them out of the preparing, they are drawn)
                if (Regex.IsMatch(name, "^(SKIP_PIPELINES|LEAVE_OUT|AMD_LEAVE_OUT)$")) programs(Hashes(value), false, line, name.StartsWith("AMD_"));
                else if (name == "REFLECT_SKIP" && value == "1") put(Reflect, false, line);
                else if (Regex.Match(name, "^(?:NO|DISABLE)_(.+)$") is { Success: true } no) { if (on.IsMatch(value)) effect(no.Groups[1].Value.ToLowerInvariant(), "off", false, line); }
                else effect(name.ToLowerInvariant(), value, false, line);
            }
            foreach (var f in StartedWith.Read(log)) effect(f.Key, f.Value, true, $"{f.Key}={f.Value} ({f.From})");

            var part = new TimedPart(timed); var draws = new List<double>(); var waits = new List<double>();
            foreach (var l in log)
            {
                if (l.Contains("draws/frame"))
                {
                    if (part.Start == null || !part.Has(TimedPart.Moment(l))) continue;
                    if (counted.Match(l) is { Success: true } c && U.TryD(c.Groups[1].Value, out var n)) draws.Add(n);
                    if (waiting.Match(l) is { Success: true } w && U.TryD(w.Groups[1].Value, out n)) waits.Add(n);
                    continue;
                }
                if (l.Contains("pipeline: left out"))
                {
                    // (a pipeline has several shaders: the one known by name is the one meant, else those asked for, else its last)
                    var why = l.IndexOf("reason=", StringComparison.Ordinal) is var at && at > 0 ? l.Substring(at) : ""; var h = Hashes(at > 0 ? l.Substring(0, at) : l);
                    var known = h.Where(shaders.ContainsKey).ToList(); if (known.Count == 0) known = h.Where(x => found.ContainsKey("Shader " + x)).ToList();
                    programs(known.Count > 0 ? known : h.Skip(Math.Max(0, h.Count - 1)), true, l, driver.IsMatch(why) && !why.Contains("named in"));
                }
                else if (l.Contains("nothing is drawn with them")) programs(Hashes(l), true, l, true);
                else if (l.Contains("nothing is drawn with ") || l.Contains("shaders' passes are skipped")) programs(Hashes(l), true, l);
                else if (l.Contains(" is left out on this card")) programs(Hashes(l), true, l, true);
                else if (l.Contains("screen effects"))
                {
                    // (three shapes: what is kept, "heat_haze=false"; what is asked out, "Strips { heat_haze: true }"; a list, "effects=heat_haze dof". The words of
                    // the message itself name effects that are not left out: "screen effects left out (F10 depth_of_field / vignette ...)")
                    const string Known = "vignette|dof|depth_of_field|heat_haze|dark_edges";
                    var kept = Regex.Matches(l, $@"\b({Known})=(true|false)\b"); foreach (Match m in kept) effect(m.Groups[1].Value, m.Groups[2].Value, true, l);
                    if (kept.Count == 0 && l.Contains("asked=")) foreach (Match m in Regex.Matches(l.Substring(l.IndexOf("asked=", StringComparison.Ordinal)), $@"\b({Known}|gradient|overlay): true\b")) effect(m.Groups[1].Value, "off", true, l);
                    if (kept.Count == 0 && l.Contains("left out") && Regex.Match(l, $@"\beffects=""?((?:(?:{Known})\b ?)+)") is { Success: true } list) foreach (var e in list.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)) effect(e, "off", true, l);
                }
                else if (l.Contains("depth of field"))
                {
                    if (Regex.IsMatch(l, @"depth of field: (off|disabled)\b|^depth of field (off|disabled)\b|depth of field: toggled live.*enabled=false")) effect("dof", "off", true, l);
                    else if (Regex.IsMatch(l, @"depth of field: (drawn|on)\b|depth of field: toggled live.*enabled=true")) back(Focus);
                }
                else if (l.Contains("the heat-haze pass")) effect("heat_haze", l.Contains(" is left out") ? "off" : "on", true, l);
                else if (Regex.IsMatch(l, @"^heat haze\s+off\b")) effect("heat_haze", "off", true, l);
                else if (l.Contains("settings: ") && menu.Match(l) is { Success: true } s) effect(s.Groups[1].Value, s.Groups[2].Value, true, l);
            }
            seen.Items = order.Select(n => found[n]).ToList();
            if (draws.Count > 0) { draws.Sort(); seen.Draws = draws[draws.Count / 2]; } if (waits.Count > 0) seen.Waiting = waits.Average();
            return seen;
        }

        // The words of one list: the named ones, then how many shaders have no name we know.
        static string Words(IEnumerable<Item> items)
        {
            var all = items.Select(i => i.Name).ToList(); var unknown = all.Where(n => n.StartsWith("Shader ")).ToList(); var names = all.Except(unknown).ToList();
            if (unknown.Count > 0) names.Add(unknown.Count <= 2 ? string.Join(", ", unknown) : unknown.Count + " shaders we have no name for");
            return string.Join(", ", names);
        }
        public static List<object> ToJson(Seen s) => s?.Items.Select(i => (object)new Dictionary<string, object> { ["what"] = i.Name, ["in_the_log"] = i.Said, ["because_of_the_driver"] = i.Driver, ["proof"] = i.Proof.Length > 300 ? i.Proof.Substring(0, 300) + "..." : i.Proof }).ToList();
        public const string Name = "Left out", None = "Nothing found";
        // The rows: what was left out, and the draws a frame when the log counts them. kept: the run has a log.
        public static List<SettingsRows.Row> Rows(Seen s, bool kept)
        {
            var rows = new List<SettingsRows.Row>(); var chosen = s.Items.Where(i => !i.Driver).ToList(); var driver = s.Items.Where(i => i.Driver).ToList();
            var got = new List<string>(); if (chosen.Any(i => i.Said)) got.Add(Words(chosen.Where(i => i.Said)));
            if (chosen.Any(i => !i.Said)) got.Add(Words(chosen.Where(i => !i.Said)) + " (set, the log doesn't confirm it)"); if (driver.Count > 0) got.Add(Words(driver) + " (because of the card's driver)");
            rows.Add(new SettingsRows.Row
            {
                Name = Name, Asked = s.Items.Any(i => !i.Said) ? Words(s.Items.Where(i => !i.Said)) : null, Got = got.Count > 0 ? string.Join("; ", got) : kept ? None : SettingsRows.Silent, State = chosen.Count > 0 ? "warn" : "info",
                Tip = "Parts of the picture this run did without, by its settings and the build's own log. It can be a fair choice, but such a run has less to draw. \"" + None + "\" means that neither names any, not that all was drawn",
            });
            if (s.Draws is double d) rows.Add(new SettingsRows.Row
            {
                Name = "Draws a frame", Got = d.ToString("#,0", U.Inv) + (s.Waiting >= 0.5 ? $", {s.Waiting.Value.ToString("#,0", U.Inv)} missing while their shaders were made" : ""), State = "info",
                Tip = "The build's own count in the timed seconds. Fewer than in another build is no proof that something is missing: builds count differently, and some draw the same picture with fewer. In the locked benchmark 26 runs of 13 build families on one PC lay within 5 % of each other, so only a clearly lower number is worth a look at the pictures",
            });
            return rows;
        }
    }
}
