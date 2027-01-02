// How a build handles its settings, for any build, by the shape of what it ships and prints (no build names).
//   StartedWith    what a build's own log says it started with: each setting, its value and who set it
//   FrameGenOff    the lines that keep a test free of generated frames, whatever the build or its launcher chose
//   SettingsStudy  one build read without running it: the switch its program has for each common setting, and what the
//                  files it ships (its launcher's settings, scripts, option files) choose for it
//   BuildSettings  that study kept for every build: made when it is added, and again when its program changes
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class StartedWith
    {
        public class Fact { public string Key, Value, From; }

        // VIctory's forks print one line as they start, with their options file's values and then what the environment fixed over it:
        //   settings  <file>: 15 of 131 options set: hdr=off, frame_generation=2x; fixed by the environment: frame_generation=off (BEER_FRAME_GENERATION)
        // Pure. The last value given for a name is the one in effect. Empty: the log has no such line.
        public static List<Fact> Read(IEnumerable<string> log)
        {
            var all = new Dictionary<string, Fact>(StringComparer.OrdinalIgnoreCase); var order = new List<string>();
            foreach (var l in log)
            {
                var m = Regex.Match(l, @"^\s*settings\s{2,}(?<file>.+?): (?:\d+ of \d+ options set: (?<set>[^;]*)|every option at default[^;]*)(?:; fixed by the environment: (?<env>.*))?$"); if (!m.Success) continue;
                void put(string list, string from)
                {
                    foreach (Match kv in Regex.Matches(list, @"(?:^|,\s*)([a-z][a-z0-9_]*)=([^,()]*)(?:\(([A-Z][A-Z0-9_]*)\))?"))
                    {
                        var k = kv.Groups[1].Value; if (!all.ContainsKey(k)) order.Add(k);
                        all[k] = new Fact { Key = k, Value = kv.Groups[2].Value.Trim(), From = kv.Groups[3].Success ? kv.Groups[3].Value : from };
                    }
                }
                put(m.Groups["set"].Value, U.Leaf(m.Groups["file"].Value.Trim())); put(m.Groups["env"].Value, "the environment");
            }
            return order.Select(k => all[k]).ToList();
        }

        // The ones that change what a result means, in the words the build uses for them.
        const string Telling = "^(frame_generation|frame_generator|upscaler|upscaler_mode|ray_reconstruction|resolution|scaling_mode|frame_rate|hdr|rt_ultra|motion_blur|reflex)$";
        public static string Words(IEnumerable<Fact> facts) => string.Join(", ", facts.Where(f => Regex.IsMatch(f.Key, Telling)).Select(f => $"{f.Key}={f.Value} ({f.From})"));
    }

    public static class FrameGenOff
    {
        // A setting that turns frame generation on: FRAME_GENERATION, FRAME_GEN, DLSS_FG, XESS_FG... under any prefix.
        // (not one about something else while frames are generated: THANOS_ANTILAG2_FG is Anti-Lag's; nor one that turns it off: CNF_NO_FRAME_GENERATION)
        public static bool Key(string key) => Regex.IsMatch(key ?? "", @"^[A-Z][A-Z0-9]*(_[A-Z0-9]+)*?_(FRAME_?GEN(ERATION)?|(DLSS|FSR|XESS|MOTION|MV)_?FG|FG)$") && !Regex.IsMatch(key, "ANTI_?LAG|REFLEX|LATENCY|_NO_");
        public static bool Off(string value) => Regex.IsMatch((value ?? "").Trim(), "^(0|off|false|no|none)?$", RegexOptions.IgnoreCase);

        // Whether a line of a test asks for generated frames itself: by the setting, in the build's settings file (INI=) or as an argument.
        static readonly Regex Elsewhere = new Regex(@"^INI=(?:.*;)?\s*(?:frame_?gen(?:eration)?|(?:dlss|fsr|xess)_fg)\s*=\s*(?<v>[^;]*)|^ARGS=(?:.*\s)?--frame-?gen(?:eration)?(?:[= ](?<v>[^-\s]\S*))?(?:\s|$)", RegexOptions.IgnoreCase);
        static bool Asks(string line) => Key(line.Split('=')[0].Trim()) || Elsewhere.Match(line.Trim()) is { Success: true } m && !(m.Groups["v"].Success && Off(Regex.Replace(m.Groups["v"].Value, @"\s+(#|//).*$", "").Trim().Trim('"', '\'')));   // (a value may stand in quotes, or have a note after it)

        // Puts frame generation off into a test's environment and answers what it did (KEY=off, or KEY= for one taken out).
        // tests: the test's own lines. One that sets frame generation itself means it, and nothing is changed.
        // The build's own switch is given where its program has it (it wins over the build's options file, where launchers
        // keep the choice); any other a launcher put into the environment is taken out, as its "off" may be another word.
        public static List<string> Put(string prefix, Func<string, bool> has, IEnumerable<string> tests, IDictionary<string, string> env)
        {
            var did = new List<string>(); if (tests.Any(Asks)) return did;
            var known = new[] { "FRAME_GENERATION", "FRAME_GEN" }.Select(n => prefix + n).Where(has).Take(1).ToList();   // (a program with the longer name holds the shorter one too: it is asked by its letters)
            foreach (var k in env.Keys.Where(k => Key(k) && !Off(env[k]) && !known.Contains(k)).ToList()) { env.Remove(k); did.Add(k + "="); }
            foreach (var k in known) { env[k] = "off"; did.Add(k + "=off"); }
            return did;
        }
    }

    public static class BuildSettings
    {
        static int waiting; static readonly object onePass = new object();   // (a second list waits for the first, so nothing is read or announced twice)
        static string Folder => Lab.R("build-settings");
        // Results\Internal\build-settings\<build>.json: the program and folders it was read from (path|size|dates), what it means, the settings.
        public static string FileOf(string build) => Path.Combine(Folder, Regex.Replace(build ?? "", "[^A-Za-z0-9._-]", "-") + ".json");
        // The build's folder, the ones right inside it and the program's: when one last got or lost a file. A copy that was
        // read half way is so read again once the rest of its files are there.
        static DateTime LastFilled(string tree, string exe)
        {
            var dirs = new List<string> { tree, Path.GetDirectoryName(exe) }.Where(Directory.Exists).ToList(); if (Directory.Exists(tree)) dirs.AddRange(Directory.GetDirectories(tree));
            return dirs.Select(Directory.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
        }
        static string Stamp(string tree, string exe) { var f = new FileInfo(Hustler.Library(exe) ?? exe); return $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}|{LastFilled(tree, exe).Ticks}|{SettingsStudy.Changed(tree).Ticks}"; }   // (a settings file edited in its place too)
        public static object Kept(string build) { try { var t = U.Read(FileOf(build)); return t == "" ? null : Json.Parse(t); } catch { return null; } }
        static bool Fresh(string build, string tree, string exe) => Json.S(Kept(build), "read_from") == Stamp(tree, exe);

        // Reads one build now, keeps it, and answers what it says about frame generation.
        public static string Read(string build, string tree, string exe)
        {
            tree = SettingsStudy.Own(tree, exe); var prefix = (Engine.OfExe(exe) ?? Engine.Victory).Env; var stamp = Stamp(tree, exe); var rows = SettingsStudy.Of(tree, exe, prefix); var says = SettingsStudy.FrameGeneration(rows[0]);
            U.Write(FileOf(build), Json.Write(new Dictionary<string, object> { ["build"] = build, ["folder"] = tree, ["read_from"] = stamp, ["read_at"] = DateTime.Now.ToString("s"), ["prefix"] = prefix, ["frame_generation"] = says, ["ships_with_frame_generation"] = SettingsStudy.On(rows[0]).Count > 0, ["settings"] = SettingsStudy.ToJson(rows) }));
            return says;
        }
        // The build's folder: its own in Builds (a launcher and its settings lie above the program's folder), else the one it was added from.
        // (one added from elsewhere: the folder that was picked is kept with the study, as its program may lie in a bin\ inside it)
        public static string TreeOf(string build, string dir) => SettingsInfo.TopDir(dir) ?? (Json.S(Kept(build), "folder") is string f && Directory.Exists(f) && Inside(dir, f) ? f : Data.TreeOf(dir));
        public static bool Inside(string dir, string folder) => (Paths.Bare(dir ?? "") + Paths.Sep).StartsWith(Paths.Bare(folder) + Paths.Sep, StringComparison.OrdinalIgnoreCase);

        // Every listed build not read yet, or whose program has changed since (an update in place), read in the background one
        // after the other. This also covers a build put into Builds by hand. A folder still being filled is looked at again every 20 s until it is done.
        public static void Notice(IEnumerable<KnownBuild> builds)
        {
            var todo = builds.Where(b => !string.IsNullOrEmpty(b.Exe) && !(b.Info ?? "").StartsWith("preset of")).Select(b => (b, b.Name, Tree: TreeOf(b.Name, b.Dir), b.Exe)).ToList();
            System.Threading.Tasks.Task.Run(async () =>
            {
                var filling = new List<KnownBuild>();
                lock (onePass)
                {
                    bool first = !Directory.Exists(Folder);   // (a Lab that had its builds before this was made: read without a line for each)
                    foreach (var (b, name, tree, exe) in todo)
                        try
                        {
                            if (!File.Exists(exe) || Fresh(name, tree, exe)) continue;
                            if (StillFilling(tree, exe, DateTime.UtcNow)) { filling.Add(b); continue; }
                            var before = Json.S(Kept(name), "frame_generation"); var says = Read(name, tree, exe); if (!first && says != before) Runner.Event($"{name}: its settings were read. {says}");
                        }
                        catch (Exception e) { Diagnostics.Log("reading a build's settings", e, name); }
                }
                if (filling.Count == 0 || System.Threading.Interlocked.Exchange(ref waiting, 1) == 1) return;   // (one wait at a time: the next list has them all again)
                await System.Threading.Tasks.Task.Delay(20000); waiting = 0; Notice(filling);
            });
        }
        internal static bool StillFilling(string tree, string exe, DateTime utc) =>
            Math.Abs((utc - LastFilled(tree, exe)).TotalSeconds) < 20;

        // What the person should know before they start it, or null.
        public static string Note(string build)
        {
            var k = Kept(build); if (k == null || !Json.B(k, "ships_with_frame_generation")) return null;
            return "This build comes with frame generation on. Tests turn it off where the build has a switch for it.";
        }
    }

    public static class SettingsStudy
    {
        public class Found { public string File, Key, Value; }
        public class Row { public string Name; public List<string> Switches = new List<string>(); public List<Found> Shipped = new List<Found>(); }

        // The common settings: how a program's switch is named (after its prefix), and how a file's key is (small letters, no _ or -).
        static readonly (string Name, string Switch, string Key)[] Common =
        {
            ("Frame generation", "^(FRAME_?GEN(ERATION)?|(DLSS_|FSR_|XESS_|MOTION_|MV)?FG)$", "^(framegen(eration)?|(dlss|fsr|xess|motion|mv)?fg)$"),
            ("Frame generator", "^FRAME_?GENERATOR$", "^framegenerator$"),
            ("Upscaler", "^UPSCALER$", "^upscaler$"),
            ("Upscaler mode", "^(UPSCALER|DLSS)_(MODE|QUALITY|SCALE)$|^RENDER_SCALE$", "^(upscaler?|dlss)(mode|quality|scale)$|^renderscale$"),
            ("Ray Reconstruction", "^(DLSS_)?(RR|RAY_RECONSTRUCTION)$", "^(dlss)?(rr|rayreconstruction)$"),
            ("Resolution", "^RESOLUTION$", "^resolution$"),
            ("Frame cap", "^" + SettingName.Cap, "^(framerate|framecap|fpslimit|fpscap|maxfps)$"),
            ("V-sync", "^VSYNC$", "^vsync$"),
            ("Ray tracing", "^(RT_ULTRA|RAY_?TRACING)$", "^(rtultra|raytracing)$"),
            ("HDR", "^HDR$", "^hdr$"),
            ("Motion blur", "^MOTION_BLUR$", "^motionblur$"),
            ("Reflex / Anti-Lag", "^(REFLEX|ANTI_?LAG2?)$", "^(reflex|antilag2?)$"),
        };

        // Pure: the key = value lines of one shipped file, whatever kind it is (ini, toml, json, cmd, sh, ps1). Comments are left out.
        internal static IEnumerable<Found> Pairs(string name, IEnumerable<string> lines)
        {
            foreach (var l in lines)
            {
                if (l.Length > 2000 || Regex.IsMatch(l, @"^\s*(#|;|//|::|rem\b)", RegexOptions.IgnoreCase)) continue;
                var m = Regex.Match(l, @"^\s*(?:(?:set|export)\s+)?[""']?(?:\$env:)?([A-Za-z][A-Za-z0-9_\-]*)[""']?\s*[:=]\s*(.*?)\s*,?\s*$", RegexOptions.IgnoreCase); if (!m.Success) continue;
                // (a note after the value is not part of it: frame_generation = "off"  # or 2x, 3x)
                var v = Regex.Replace(m.Groups[2].Value.Trim(), @"^(?:([""'])(.*?)\1|(.*?))\s*(?:(?<=[\s""'])(?:#|;|//).*)?$", "$2$3").Trim().TrimEnd(',').Trim('"', '\''); if (v == "" || v.Length > 60 || Regex.IsMatch(v, @"[${}()%]")) continue;   // (worked out as it runs: not a value)
                yield return new Found { File = name, Key = m.Groups[1].Value, Value = v };
            }
        }
        internal static string Plain(string key, string prefix)
        {
            var k = key ?? ""; if (!string.IsNullOrEmpty(prefix) && k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) k = k.Substring(prefix.Length); else if (k.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)) k = k.Substring(8);
            return Regex.Replace(Regex.Replace(k, "^D_", ""), "[_-]", "").ToLowerInvariant();   // (D_: a launcher's mark for a setting it hands on to the game)
        }

        // Pure: the rows from the program's switches and the files' pairs.
        internal static List<Row> Rows(string prefix, IEnumerable<string> switches, IEnumerable<Found> shipped)
        {
            var sw = switches.ToList(); var pairs = shipped.ToList();
            return Common.Select(c => new Row
            {
                Name = c.Name, Switches = sw.Where(s => s.StartsWith(prefix) && Regex.IsMatch(s.Substring(prefix.Length), c.Switch)).OrderBy(s => s).ToList(),
                Shipped = pairs.Where(p => Regex.IsMatch(Plain(p.Key, prefix), c.Key)).ToList()
            }).ToList();
        }

        static readonly Regex Readable = new Regex(@"\.(ini|toml|json|cfg|conf|cmd|bat|ps1|sh)$", RegexOptions.IgnoreCase);
        static readonly HashSet<string> NotWalked = new HashSet<string>(new[] { "target", ".git", ".github", ".cargo", "node_modules", "third-party", "locales", "locale", "lang", "langs", "languages", "i18n", "crates", "cache" }, StringComparer.OrdinalIgnoreCase);
        // Folders where a person keeps everything, and no build's own: Downloads, the desktop, a whole drive. A build picked
        // straight from one had all that is in it read, and other programs' settings files taken for its own.
        internal static readonly HashSet<string> Everyones = new HashSet<string>(new[] { Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(Environment.GetFolderPath).Concat(new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") }).Where(f => f != "").Select(Paths.Bare), StringComparer.OrdinalIgnoreCase);
        internal static bool IsEveryones(string folder) => Everyones.Contains(Paths.Bare(folder)) || Path.GetPathRoot(folder) == folder;
        // The build's own folder in the one that was picked: that one, or the folder inside it on the way to the program.
        internal static string Own(string tree, string exe)
        {
            while (IsEveryones(tree) && BuildSettings.Inside(Path.GetDirectoryName(exe) ?? "", tree) && exe.Substring(Paths.Folder(tree).Length).Split('\\', '/') is { Length: > 1 } way) tree = Path.Combine(tree, way[0]);
            return tree;
        }
        static IEnumerable<string> Files(string tree)
        {
            bool all = !IsEveryones(tree);   // (a program lying loose in Downloads: only what is right beside it)
            var todo = new Stack<string>(); todo.Push(tree);
            while (todo.Count > 0)
            {
                var d = todo.Pop(); string[] files, dirs; try { files = Directory.GetFiles(d); dirs = Directory.GetDirectories(d).Where(x => new DirectoryInfo(x).LinkTarget == null).ToArray(); } catch { continue; }   // (a link can lead back to a folder above)
                if (all) foreach (var s in dirs) if (!NotWalked.Contains(Path.GetFileName(s))) todo.Push(s);
                foreach (var f in files) if (Readable.IsMatch(f)) yield return f;
            }
        }
        internal static DateTime Changed(string tree) => Files(tree).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
        public static List<Row> Of(string tree, string exe, string prefix)
        {
            var pairs = new List<Found>();
            foreach (var f in Files(tree)) try { if (new FileInfo(f).Length <= 1048576) pairs.AddRange(Pairs(f.Substring(Paths.Bare(tree).Length + 1), File.ReadLines(f))); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            // (each common name asked of the program, as in a run: names lie end to end in it, so a list read out of it can carry stray letters)
            var names = new[] { "FRAME_GENERATION", "FRAME_GEN", "DLSS_FG", "FSR_FG", "XESS_FG", "MOTION_FG", "FRAME_GENERATOR", "UPSCALER", "UPSCALER_MODE", "UPSCALER_SCALE", "UPSCALER_QUALITY", "DLSS_MODE", "RENDER_SCALE", "DLSS_RR", "RAY_RECONSTRUCTION",
                "RESOLUTION", "FRAME_RATE", "FRAME_CAP", "FPS_LIMIT", "FPS_CAP", "MAX_FPS", "VSYNC", "RT_ULTRA", "RAY_TRACING", "RAYTRACING", "HDR", "MOTION_BLUR", "REFLEX", "ANTI_LAG", "ANTILAG", "ANTILAG2" };
            var sw = string.IsNullOrEmpty(exe) || !File.Exists(exe) ? new List<string>() : names.Select(n => prefix + n).Where(n => ExeWords.Has(exe, n, true)).ToList(); if (sw.Contains(prefix + "FRAME_GENERATION")) sw.Remove(prefix + "FRAME_GEN");
            return Rows(prefix, sw, pairs);
        }

        // The files that surely turn it on: on, true, 1, 2, 2x, "FSR 2x". Not `default` or `auto` (the program's own choice, which
        // the file does not tell), nor a sentence about it. A preset is one a person can pick, not how the build starts.
        static readonly Regex SurelyOn = new Regex(@"^(on|true|yes|enabled?|[1-9]|((dlss|fsr|xess|mfg|fg)[ _-]?)?([\d.]+[ _-])?[1-9]x)$", RegexOptions.IgnoreCase);
        static bool Preset(Found p) => Regex.IsMatch(p.File, @"(^|[\\/])[^\\/]*presets?[^\\/]*([\\/]|$)", RegexOptions.IgnoreCase);
        internal static List<Found> On(Row r) => r.Shipped.Where(p => !Preset(p) && SurelyOn.IsMatch(p.Value.Trim())).ToList();
        public static List<object> ToJson(List<Row> rows) => rows.Select(r => (object)new Dictionary<string, object> { ["name"] = r.Name, ["switches"] = r.Switches.Cast<object>().ToList(),
            ["shipped"] = r.Shipped.Select(p => (object)new Dictionary<string, object> { ["file"] = p.File, ["key"] = p.Key, ["value"] = p.Value }).ToList() }).ToList();
        // What the study means for a test, in a sentence.
        public static string FrameGeneration(Row r, bool program = true)
        {
            var on = On(r); var picks = r.Shipped.Where(p => Preset(p) && SurelyOn.IsMatch(p.Value.Trim())).Select(p => Path.GetFileNameWithoutExtension(Paths.Local(p.File))).Distinct().ToList(); var sw = r.Switches.FirstOrDefault(s => Regex.IsMatch(s, "_FRAME_GEN(ERATION)?$"));
            return (on.Count > 0 ? "The build ships with frame generation on: " + string.Join("; ", on.Select(p => $"{p.File} has {p.Key}={p.Value}")) + ". " : r.Shipped.Any(p => FrameGenOff.Off(p.Value)) ? "The build's own files have frame generation off. " : "The build's own files do not say whether frame generation is on. ")
                + (picks.Count > 0 ? $"Some of its presets turn it on ({string.Join(", ", picks.Take(4))}{(picks.Count > 4 ? $" and {picks.Count - 4} more" : "")}). " : "")
                + (!program ? "Its program was not found, so its own switch is not known." : sw != null ? $"Tests turn it off with {sw}=off." : "Its program has no switch for it that the Test Lab knows, so a test can only tell from the log and the timed frames.");
        }
        public static List<string> Page(string build, string exe, List<Row> rows, string last)
        {
            string cell(string s) => s.Replace("|", "\\|");
            var md = new List<string> { "# How " + build + " handles its settings", "", "Program: " + (exe ?? "not found"), "", FrameGeneration(rows[0], exe != null), "", "| Setting | Its program's switch | What its own files choose |", "|---|---|---|" };
            foreach (var r in rows) md.Add($"| {r.Name} | {(r.Switches.Count > 0 ? string.Join(", ", r.Switches) : "none found")} | {(r.Shipped.Count > 0 ? cell(string.Join("; ", r.Shipped.Take(6).Select(p => $"{p.File}: {p.Key}={p.Value}")) + (r.Shipped.Count > 6 ? $"; and {r.Shipped.Count - 6} more" : "")) : "not named")} |");
            md.Add(""); md.Add("Last run started with: " + (string.IsNullOrEmpty(last) ? "not known (no run yet, or its log does not say)" : last)); md.Add(""); md.Add("A name being in a program or a file does not prove that it still does something. What a run really used is in its settings check.");
            return md;
        }
    }
}
