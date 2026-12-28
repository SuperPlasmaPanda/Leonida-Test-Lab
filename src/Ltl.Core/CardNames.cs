// What the card's work is called, the same in every build (hook\SPEC.md, "Names of the card's work").
//
// A build with the Lab hook names its card work its own way. Three things are the same in every build, and the Lab
// names by them:
// - the game's render phases: numbered by GTA VI itself ("phase 25" is the same pass in every build); named here,
//   whatever the build calls them;
// - the game's shaders: a build that names work by its program gives the BLAKE3 of the game's own shader bytes
//   ("compute 776d835da5ffa646"), the same in every build that translates them; names for them are one shared list,
//   Data\Names\shaders.txt (hash, a tab, a name), filled as they are found out;
// - what work draws into: its targets' size and number ("draws 1712x960, 6 targets and depth"). Where nothing better
//   is known, the shape is named for what it most likely is, said as a guess.
// A build's own additions (upscalers, ray reconstruction, copies) go under one of a few standard tags, so the same
// thing in two builds lands in the same row.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class CardNames
    {
        // GTA VI's render phases by their number (as the larp builds name them, hooks.rs render_phases).
        static readonly Dictionary<int, string> Phases = new Dictionary<int, string>
        {
            [1] = "Lighting", [2] = "Radar", [6] = "Video", [7] = "Script", [9] = "Trees", [10] = "Scene", [11] = "Scene, water",
            [15] = "Post effects", [17] = "Water surface", [18] = "Reflection map", [19] = "Indirect lighting",
            [21] = "Paraboloid shadows", [22] = "Cascade shadows", [23] = "Cascade shadows 0", [24] = "Cascade shadows 1",
            [25] = "Cascade shadows 2", [26] = "Cascade shadows 3", [29] = "Phone", [30] = "HUD", [31] = "Front end",
            [32] = "Preamble", [33] = "Terrain virtual texture", [34] = "Height map", [35] = "G-buffer", [38] = "Ped damage",
            [40] = "Rain update", [41] = "Rain collision map", [43] = "Mirror reflection", [44] = "Trail map", [45] = "Meshlet flush",
            [46] = "Ray-traced local shadows", [47] = "Ray-traced sun shadows", [48] = "Hair cascade shadows", [59] = "Lens distortion",
            [62] = "Start of the frame's draws", [64] = "End of the frame's draws", [65] = "G-buffer, depth prepass", [66] = "G-buffer, first",
            [69] = "G-buffer, batch LOD", [70] = "G-buffer, LOD", [73] = "G-buffer, cutout", [74] = "G-buffer, decals",
            [76] = "G-buffer, trees", [77] = "G-buffer, grass", [79] = "G-buffer, hair", [82] = "G-buffer, last",
        };

        // The standard tags for what a build adds (a build following the spec names it "layer: <tag>: <its own words>").
        public static readonly string[] Tags = { "Upscaler", "Ray reconstruction", "Sharpening", "Frame generation", "Ray-tracing structures", "Copies and uploads", "Emulation upkeep" };
        static readonly (Regex re, string tag)[] TagRules =
        {
            (new Regex(@"ray reconstruction|\bRR\b", RegexOptions.IgnoreCase), "Ray reconstruction"),
            (new Regex(@"frame generation|\bFG\b", RegexOptions.IgnoreCase), "Frame generation"),
            (new Regex(@"sharpen|\bCAS\b|RCAS|\bNIS\b", RegexOptions.IgnoreCase), "Sharpening"),
            (new Regex(@"upscal|DLSS|FSR|XeSS|DittoSR", RegexOptions.IgnoreCase), "Upscaler"),
            (new Regex(@"ray-tracing structure|acceleration structure|\bBVH\b|\bBLAS\b|\bTLAS\b", RegexOptions.IgnoreCase), "Ray-tracing structures"),
            (new Regex(@"cop(y|ies)|upload|bytes up|readback|twins|scatter", RegexOptions.IgnoreCase), "Copies and uploads"),
            (new Regex(@"prelude|barrier|waits|maintenance|compare", RegexOptions.IgnoreCase), "Emulation upkeep"),
        };

        // "phase 25: cascade shadows 2" -> 25; -1 for a name that is not a phase.
        public static int PhaseNumber(string raw)
        {
            var m = Regex.Match(raw ?? "", @"^phase (\d+)"); return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
        }
        public static string Phase(string raw)
        {
            int n = PhaseNumber(raw); if (n < 0) return raw;
            if (Phases.TryGetValue(n, out var name)) return name;
            int c = raw.IndexOf(": "); return c > 0 ? Cap(raw.Substring(c + 2)) : $"Game pass {n}";
        }

        // A build's own work ("layer: ..."): its standard tag, or null for work that is not the build's own.
        public static string Tag(string raw)
        {
            if (raw == null || !raw.StartsWith("layer: ")) return null;
            var rest = raw.Substring(7); int c = rest.IndexOf(": ");
            if (c > 0) { var t = Tags.FirstOrDefault(x => x.Equals(rest.Substring(0, c), StringComparison.OrdinalIgnoreCase)); if (t != null) return t; }
            foreach (var (re, tag) in TagRules) if (re.IsMatch(rest)) return tag;
            return "Other build work";
        }

        // One kind of work, named as well as can be: a shader's shared name, else what it draws into, said as a guess.
        // render: the size the game draws its scene at (0 if not known); phase: the pass it ran in, if the build said.
        public static string Work(string raw, int renderW = 0, int renderH = 0, string phase = null)
        {
            if (raw == null) return "";
            if (raw.StartsWith("layer: ")) { var rest = raw.Substring(7); int c = rest.IndexOf(": "); return Cap(c > 0 && Tags.Any(t => t.Equals(rest.Substring(0, c), StringComparison.OrdinalIgnoreCase)) ? rest.Substring(c + 2) : rest); }
            // By program: "compute <hash>", "draws + vertex <hash> + pixel <hash>", or a name the build already gave.
            var hashes = Regex.Matches(raw, @"\b([0-9a-f]{16})\b").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            foreach (var h in hashes) if (Shader(h) is string named) return named;
            if (raw == "async compute") return "Async compute (alongside the frame)";
            if (raw.StartsWith("compute after "))
            {
                var after = raw.Substring(14); if (after.StartsWith("draws ")) after = Work(after, renderW, renderH);
                after = after.StartsWith("Probably ") ? Cap(after.Substring(9)) + " (a guess)" : after;
                return "Compute after " + (after.Length > 0 ? char.ToLowerInvariant(after[0]) + after.Substring(1) : after);
            }
            if (raw.StartsWith("compute ")) return phase != null ? $"Compute in {phase}" : "Compute work";
            if (raw.StartsWith("draws ") && LearnedPass(raw, renderW, renderH) is string learned) return learned;
            var d = Regex.Match(raw, @"^draws (\d+)x(\d+), (?:(\d+) targets?|depth only)( and depth)?");
            if (d.Success)
            {
                int w = int.Parse(d.Groups[1].Value), h = int.Parse(d.Groups[2].Value); int n = d.Groups[3].Success ? int.Parse(d.Groups[3].Value) : 0; bool depth = d.Groups[4].Success || n == 0;
                var guess = Shape(w, h, n, depth, renderW, renderH);
                return phase != null ? $"{guess} ({phase})" : guess;
            }
            return Cap(raw);
        }

        // What a set of targets most likely is, by its size and number: a guess, and so said.
        public static string Shape(int w, int h, int targets, bool depth, int renderW, int renderH)
        {
            bool atRender = renderW > 0 && Math.Abs(w - renderW) <= 2 && Math.Abs(h - renderH) <= 2;
            bool large = w >= 1024 || h >= 1024;
            if (targets == 0 && (w != h * 16 / 9) && large && !atRender) return "Probably shadow maps";
            if (targets == 0 && atRender) return "Probably the depth prepass";
            if (targets == 0) return "Probably depth for shadows or reflections";
            if (targets >= 3 && depth) return "Probably the scene's g-buffer";
            if (targets >= 1 && depth && (atRender || large)) return "Probably scene draws";
            if (w <= 512 && h <= 512) return "Probably small maps (reflections, the radar)";
            return targets == 1 ? "Probably post effects or the interface" : "Probably full-screen passes";
        }

        // The shared list of the game's shaders' names (Data\Names\shaders.txt: hash, a tab, a name; # starts a note).
        static Dictionary<string, string> shaders; static DateTime shadersAt;
        public static string ShaderFile => Path.Combine(Lab.Data, "Names", "shaders.txt");
        public static string Shader(string hash)
        {
            try
            {
                var f = ShaderFile; var at = File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue;
                if (shaders == null || at != shadersAt)
                {
                    var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (File.Exists(f)) foreach (var l in File.ReadAllLines(f)) { if (l.TrimStart().StartsWith("#")) continue; var p = l.Split('\t'); if (p.Length >= 2 && p[0].Trim().Length >= 16 && p[1].Trim() != "") d[p[0].Trim().Substring(0, 16)] = p[1].Trim(); }
                    shaders = d; shadersAt = at;
                }
                return shaders.TryGetValue(hash, out var n) ? n : null;
            }
            catch { return null; }
        }

        // ---- pass names learned from builds that say them (Data\Names\passes.txt: work, a tab, the game's pass, a tab,
        // its share of that work's time). Work that looks the same in every build (what it draws into) is then named by
        // its pass in builds that do not say.
        public static string PassFile => Path.Combine(Lab.Data, "Names", "passes.txt");
        static Dictionary<string, string> passes; static DateTime passesAt;
        // The frame's render size: what the draws with the most targets draw into (the g-buffer), the same pass in every
        // build whatever its resolution.
        public static (int w, int h) RenderSize(IEnumerable<KeyValuePair<string, double>> works)
        {
            int bw = 0, bh = 0, bt = -1; double bms = -1;
            foreach (var kv in works)
            {
                var m = Regex.Match(kv.Key, @"^draws (\d+)x(\d+), (\d+) targets? and depth");
                if (!m.Success) continue;
                int t = int.Parse(m.Groups[3].Value);
                if (t > bt || (t == bt && kv.Value > bms)) { bt = t; bms = kv.Value; bw = int.Parse(m.Groups[1].Value); bh = int.Parse(m.Groups[2].Value); }
            }
            return (bw, bh);
        }
        // A kind of drawing as the same words in every build: its size as a share of the render size where it is one
        // (1, 1/2, 1/4 ...), else its shape (shadow maps: their side's share of the longer side), and what it draws into.
        public static string LearnKey(string raw, int rw, int rh)
        {
            var m = Regex.Match(raw ?? "", @"^draws (\d+)x(\d+), (.*)$");
            if (!m.Success) return raw;
            int w = int.Parse(m.Groups[1].Value), h = int.Parse(m.Groups[2].Value); var rest = m.Groups[3].Value;
            if (rw > 0 && rh > 0)
                for (int k = 1; k <= 64; k *= 2)
                    if (Math.Abs(w - (rw + k - 1) / k) <= 1 && Math.Abs(h - (rh + k - 1) / k) <= 1) return k == 1 ? $"draws the render size, {rest}" : $"draws 1/{k} of the render size, {rest}";
            int a = Math.Max(w, h), b = Math.Min(w, h); if (b == 0) return raw;   // (a target that is none, "draws 0x0": it has no shape)
            return $"draws {(w >= h ? "wide" : "tall")} {(a % b == 0 ? $"{a / b}:1" : $"{(double)a / b:0.00}:1")}, {rest}";
        }
        public static void Learn(Dictionary<string, Dictionary<string, double>> workPhases)
        {
            try
            {
                if (workPhases == null || workPhases.Count == 0) return;
                var lines = new List<string> { "# Learned from runs of builds with the Lab hook: work, the game's pass it ran in, its share of that work's time." };
                var have = new Dictionary<string, string>();
                if (File.Exists(PassFile)) foreach (var l in File.ReadAllLines(PassFile)) { var p = l.Split('\t'); if (p.Length >= 3 && !l.StartsWith("#")) have[p[0]] = l; }
                var (rw, rh) = RenderSize(workPhases.Select(kv => new KeyValuePair<string, double>(kv.Key, kv.Value.Values.Sum())));
                var byKey = new Dictionary<string, Dictionary<string, double>>();
                foreach (var kv in workPhases)
                {
                    if (!kv.Key.StartsWith("draws ")) continue;   // (only work that looks the same in every build)
                    var key = LearnKey(kv.Key, rw, rh);
                    if (!byKey.TryGetValue(key, out var by)) byKey[key] = by = new Dictionary<string, double>();
                    foreach (var p in kv.Value) by[p.Key] = (by.TryGetValue(p.Key, out var v) ? v : 0) + p.Value;
                }
                foreach (var kv in byKey)
                {
                    double all = kv.Value.Values.Sum(); if (all <= 0) continue;
                    var top = kv.Value.OrderByDescending(x => x.Value).First();
                    have[kv.Key] = $"{kv.Key}\t{top.Key}\t{top.Value / all:0.00}";
                }
                foreach (var k in have.Keys.Where(k => System.Text.RegularExpressions.Regex.IsMatch(k, @"^draws \d+x\d+")).ToList()) have.Remove(k);   // (older lists: by exact size)
                lines.AddRange(have.Values.OrderBy(x => x));
                Directory.CreateDirectory(Path.GetDirectoryName(PassFile)); File.WriteAllLines(PassFile, lines);
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
        public static string LearnedPass(string work, int rw, int rh) => LearnedPassKey(LearnKey(work, rw, rh));
        // The shared list: the same lines, kept in the repo (app\Names\passes.txt) and fetched once a day, so names learned
        // from reports reach every Lab without a new version. This PC's own learned lines win over it.
        public static string SharedFile => Path.Combine(Lab.Data, "Names", "shared-passes.txt");
        public static string SharedUrl => "https://raw.githubusercontent.com/" + Report.Repo + "/main/app/Names/passes.txt";
        static int fetching; static DateTime asked = DateTime.MinValue;
        static void FetchShared()
        {
            try
            {
                var f = SharedFile;
                if (File.Exists(f) && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < TimeSpan.FromDays(1)) return;
                if (DateTime.UtcNow - asked < TimeSpan.FromHours(1)) return;   // (offline: not again for every name of every frame, while a test is timed)
                if (System.Threading.Interlocked.Exchange(ref fetching, 1) == 1) return;
                asked = DateTime.UtcNow;
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        var text = Net.Get(SharedUrl);
                        if (text != null && text.Split('\n').Any(l => l.StartsWith("draws "))) { Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); }
                        else if (File.Exists(f)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow);
                    }
                    catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    finally { fetching = 0; }
                });
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
        static DateTime sharedAt;
        static void Read(string f, Dictionary<string, string> d)
        {
            if (!File.Exists(f)) return;
            foreach (var l in File.ReadAllLines(f)) { var p = l.TrimEnd('\r').Split('\t'); if (p.Length >= 3 && !l.StartsWith("#") && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var share) && share >= 0.7) d[p[0]] = Phase(p[1]); }   // (only kinds of work the Lab is sure of)
        }
        static string LearnedPassKey(string work)
        {
            try
            {
                FetchShared();
                var f = PassFile; var at = File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue;
                var sat = File.Exists(SharedFile) ? File.GetLastWriteTimeUtc(SharedFile) : DateTime.MinValue;
                if (passes == null || at != passesAt || sat != sharedAt)
                {
                    var d = new Dictionary<string, string>();
                    Read(SharedFile, d); Read(f, d);   // (this PC's own last: they win)
                    passes = d; passesAt = at; sharedAt = sat;
                }
                return passes.TryGetValue(work, out var n) ? n : null;
            }
            catch { return null; }
        }

        static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        // The card's time a frame by row, for the overlay and run reports: the game's passes first (each with its
        // heaviest named work), the build's additions by tag, then "other" so the rows add up to the card's busy time.
        public sealed class Row { public string Name, Kind, Top; public double Ms; internal Dictionary<string, double> Pieces = new Dictionary<string, double>(); }
        public static List<Row> Breakdown(IEnumerable<HookEntry> entries, double cardBusyMs, int renderW = 0, int renderH = 0)
        {
            var list = entries?.ToList() ?? new List<HookEntry>(); var rows = new List<Row>();
            if (renderW <= 0) (renderW, renderH) = RenderSize(list.Where(e => e.Kind == HookReader.Work).Select(e => new KeyValuePair<string, double>(e.Name, e.A)));
            var phases = list.Where(e => e.Kind == HookReader.Phase).ToList();
            var works = list.Where(e => e.Kind == HookReader.Work).ToList();
            // A work's phase: its extra is the index of its phase among the phases (HookReader).
            for (int i = 0; i < phases.Count; i++)
            {
                var name = Phase(phases[i].Name);
                var top = works.Where(w => w.Extra == i && Tag(w.Name) == null).OrderByDescending(w => w.A).FirstOrDefault();
                var r = rows.FirstOrDefault(x => x.Kind == "phase" && x.Name == name);
                if (r == null) rows.Add(r = new Row { Name = name, Kind = "phase" });
                r.Ms += phases[i].A; if (r.Top == null && top != null) r.Top = Work(top.Name, renderW, renderH);
            }
            // Work under no phase: the build's additions by tag; the rest by its own name.
            foreach (var w in works.Where(w => w.Extra < 0 || w.Extra >= phases.Count))
            {
                // A build that does not say its passes (the Lab's card timer): drawing whose pass the Lab learned, and
                // compute that follows it, go under that pass.
                var pass = w.Name.StartsWith("draws ") ? LearnedPass(w.Name, renderW, renderH) : w.Name.StartsWith("compute after draws ") ? LearnedPass(w.Name.Substring(14), renderW, renderH) : null;
                if (pass != null)
                {
                    var piece = w.Name.StartsWith("compute") ? "Compute" : "Drawing";
                    var pr = rows.FirstOrDefault(x => x.Kind == "phase" && x.Name == pass);
                    if (pr == null) rows.Add(pr = new Row { Name = pass, Kind = "phase" });
                    pr.Ms += w.A;
                    if (!pr.Pieces.ContainsKey(piece)) pr.Pieces[piece] = 0; pr.Pieces[piece] += w.A;
                    pr.Top = "mostly " + pr.Pieces.OrderByDescending(x => x.Value).First().Key.ToLowerInvariant();
                    continue;
                }
                var tag = Tag(w.Name); var name = tag ?? Work(w.Name, renderW, renderH); var kind = tag != null ? "tag" : "work";
                var r = rows.FirstOrDefault(x => x.Kind == kind && x.Name == name);
                if (r == null) rows.Add(r = new Row { Name = name, Kind = kind, Top = tag != null ? Work(w.Name) : null });
                r.Ms += w.A;
            }
            // Work the Lab cannot name for sure is not guessed at: it goes into one line.
            var unsure = rows.Where(r => r.Kind == "work").ToList();
            if (unsure.Count > 0) { rows.RemoveAll(r => r.Kind == "work"); rows.Add(new Row { Name = "Other work (not named)", Kind = "work", Ms = unsure.Sum(r => r.Ms) }); }
            rows = rows.OrderByDescending(r => r.Ms).ToList();
            double sum = rows.Sum(r => r.Ms);
            if (cardBusyMs > 0 && cardBusyMs - sum > 0.05) rows.Add(new Row { Name = "Other (not told by the build)", Kind = "other", Ms = cardBusyMs - sum });
            return rows;
        }
    }
}
