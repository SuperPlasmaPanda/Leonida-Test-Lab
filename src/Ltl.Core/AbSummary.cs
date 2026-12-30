// An A/B set read at once (the agent tool ab_summary): each run's numbers in one table, the means of the test runs and
// of the references and their difference, and the sanity checks a run must pass before it is trusted
// (research/BRIEFING.md, "Sanity checks before trusting a run"), as flags:
//   timing    timed by PresentMon from the deck (not the window title, not a fallback)
//   memory    Windows nearly out of memory while timed (memory.csv over 90% of the commit limit, the runner's event,
//             or the game's own "host memory pressure" in its log)
//   pipelines shaders or pipelines made while timed (the game's log: "host pipeline", "host mesh pipeline",
//             "shader translated", "pipelines per second ... made N"; a Tracy run's "pipeline: make" zone)
//   switch    the switch_check text (a line the changed setting logs when it is on) missing from a test run's log
//   picture   the deck seen; like for like; the deck picture's brightness against the references'
//   set       references disagreeing by more than 0.5 fps; runs that differ in more than the change; runs with
//             different capture tools (RunTools: WPR, RGP; Tracy and PIX in older runs; only like is compared with like)
// Where the numbers come from (all per run, Results\Internal\<run>-* or Results\<build>\<run>\):
//   fps (average and median), 1% and 0.1% low, stutters   run.json "frames" (else <run>-presentmon.csv)
//   RAM, VRAM (the card's, and the game's), shared GPU memory   pc-activity.csv (= <run>-telemetry.csv), mean of the timed seconds
//   commit   <run>-memory.csv, game_committed_mb of the last row
//   copystat "memory:" and "memory, windows:" lines   <run>-ztrx.err, the last of each (diagnostics builds)
//   the timed window   <run>-timed.txt (written when the timing starts); older runs: from the status and
//                      the PresentMon file's time (marked "estimated")
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    public static class AbSummary
    {
        public class Row
        {
            public string Label, Group, Status, ToolSet = ""; public bool Finished, Usable; public RunKind Kind;
            public double? Fps, FpsMedian, Low1, Low01, Stutters, Ram, Vram, VramGame, Shared, Commit, Priv, PrivRam, Win, WinOver, Luma;
            public bool? LikeForLike; public bool DeckSeen;
            public string MemoryLine, WindowsLine, Window; public List<string> Flags = new List<string>(); public List<string> Picture = new List<string>();
            public Dictionary<string, string> Settings = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        static string Dir(string label) => Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label));
        static string Status(string label) { var f = Lab.R(label + "-status.txt"); return File.Exists(f) ? U.Read(f).Trim() : null; }
        static double? Num(object o) { if (o is double d) return d; if (o is int i) return i; if (o is long l) return l; if (o != null && U.TryD(Convert.ToString(o, U.Inv), out var x)) return x; return null; }
        static double? Mean(IEnumerable<double?> v) { var l = v.Where(x => x != null).Select(x => x.Value).ToList(); return l.Count > 0 ? l.Average() : (double?)null; }
        internal static IEnumerable<string> ReadLines(string path)
        {
            if (!File.Exists(path)) yield break;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var sr = new StreamReader(fs, true))
            { string l; while ((l = sr.ReadLine()) != null) yield return l; }
        }
        static readonly Regex Stamp = new Regex(@"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?)Z\s");
        static DateTime? When(string line)
        {
            var m = Stamp.Match(line); if (!m.Success) return null;
            return DateTime.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : (DateTime?)null;
        }

        // The labels of a set: given, from its record (queue_ab), or every run named <stem>-x / ref-<stem>-x.
        public static List<string> Labels(string stem, out D set)
        {
            set = null; var f = Lab.R(Path.Combine("ab-sets", stem + ".json"));
            if (File.Exists(f)) { try { set = Json.Parse(U.Read(f)) as D; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            if (set != null) return Json.L(set, "order").Select(Convert.ToString).ToList();
            var re = new Regex("^(ref-)?" + Regex.Escape(stem) + "-[A-Za-z0-9]+$"); var found = new HashSet<string>();
            foreach (var s in Directory.GetFiles(Lab.Results, "*-status.txt")) { var l = Path.GetFileName(s); l = l.Substring(0, l.Length - 11); if (re.IsMatch(l)) found.Add(l); }
            foreach (var d in new[] { Lab.Queue, Lab.Paused }) if (Directory.Exists(d)) foreach (var q in Directory.GetFiles(d, "*.txt")) { var l = U.First(q); if (re.IsMatch(l)) found.Add(l); }
            // In pairs: x-a, ref-x-a, x-b, ref-x-b ...
            return found.OrderBy(l => Regex.Replace(l, "^ref-", "").Substring(stem.Length + 1), StringComparer.Ordinal).ThenBy(l => l.StartsWith("ref-") ? 1 : 0).ToList();
        }

        public static D Run(List<string> labels, ISet<string> refs, string switchCheck, double refTol, double lightTol, IList<string> changeKeys, bool detail)
        {
            var reads = new Reads { Going = File.Exists(Lab.R("current-run.txt")) };
            var setFlags = new List<string>();
            // One row per run. A label given twice, or in another case (Windows' file names ignore case, so they are the
            // same run's files), is counted once; one given as both a test and a reference run is left out of the means.
            var given = labels.GroupBy(l => l, StringComparer.OrdinalIgnoreCase).ToList(); var both = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in given.Where(g => g.Count() > 1)) setFlags.Add($"set: {g.Key} was given {g.Count()} times ({string.Join(", ", g.Distinct())}): one run, counted once");
            Func<string, bool> isRef = l => refs.Any(x => string.Equals(x, l, StringComparison.OrdinalIgnoreCase));
            foreach (var g in given.Where(g => g.Select(refs.Contains).Distinct().Count() > 1)) { both.Add(g.Key); setFlags.Add($"set: {g.Key} is given as both a test and a reference run ({string.Join(", ", g.Distinct())}): left out of the means"); }
            var rows = given.Select(g => One(g.Key, isRef(g.Key) ? "ref" : "test", switchCheck, reads)).ToList();
            foreach (var r in rows.Where(r => both.Contains(r.Label))) r.Usable = false;
            // The picture's brightness against the references' (dim, flat lighting shows here first).
            var refLuma = Mean(rows.Where(r => r.Group == "ref" && r.Usable).Select(r => r.Luma));
            foreach (var r in rows.Where(r => r.Luma != null))
            {
                if (refLuma == null || refLuma.Value <= 0) { r.Picture.Add($"light {r.Luma:0}"); continue; }
                double pct = 100 * (r.Luma.Value - refLuma.Value) / refLuma.Value; r.Picture.Add($"light {pct:+0;-0;0}%");
                if (r.Group == "test" && Math.Abs(pct) > lightTol) r.Flags.Add($"picture: the deck picture is {Math.Abs(pct):0}% {(pct < 0 ? "darker" : "brighter")} than the references': look at it (get_picture)");
            }
            var t = rows.Where(r => r.Group == "test" && r.Usable).ToList(); var f = rows.Where(r => r.Group == "ref" && r.Usable).ToList();
            if (f.Count >= 2) { double spread = f.Max(r => r.Fps.Value) - f.Min(r => r.Fps.Value); if (spread > refTol) setFlags.Add($"set: the references disagree by {spread:0.00} fps (more than {refTol:0.0}): the batch is noisy, do not trust a small gap"); }
            if (t.Count == 0) setFlags.Add("set: no usable test run yet"); if (f.Count == 0) setFlags.Add("set: no usable reference run yet");
            var lfl = rows.Where(r => r.LikeForLike != null).Select(r => r.LikeForLike.Value).Distinct().ToList();
            if (lfl.Count > 1) setFlags.Add("set: some runs are like for like and some are not (DLSS, frame generation or scene size differ)");
            // Settings that differ between the runs, other than the change.
            var keys = rows.SelectMany(r => r.Settings.Keys).Distinct().Where(k => !QueueCheck.Mark(k, "PREBUILT", "EXE", "AUTO", "CLEAN", "MAXSECONDS") && !(changeKeys?.Contains(k) ?? false)).OrderBy(k => k);
            var differ = new List<string>();
            foreach (var k in keys)
            {
                var vals = rows.Where(r => r.Settings.Count > 0).Select(r => r.Settings.TryGetValue(k, out var v) ? v : "(not set)").Distinct().ToList();
                if (vals.Count > 1) differ.Add($"{k} ({string.Join(" / ", vals.Take(3))})");
            }
            if (differ.Count > 0 && changeKeys != null) setFlags.Add("set: the runs differ in more than the change: " + string.Join("; ", differ.Take(8)));
            int open = rows.Count(r => !r.Finished); if (open > 0) setFlags.Add($"set: {open} of {rows.Count} runs not finished");
            // Only like with like: every run with the same capture tools (captures cost frames).
            var sets = rows.Where(r => r.Finished && r.Fps != null).GroupBy(r => r.ToolSet).ToList();
            if (sets.Count > 1) setFlags.Add("set: the runs used different capture tools, so their fps are not like for like: " + string.Join("; ", sets.Select(g => $"{RunTools.Shown(g.Key)} ({string.Join(", ", g.Select(r => r.Label).Take(4))}{(g.Count() > 4 ? ", ..." : "")})")) + ". Queue them again with the same tools (TOOLS=0 and the same WPR/RGP keys)");

            // The same work measured: the route, timing and input of every usable run (Measurement). Runs that measured
            // different work, or with different capture tools, get the table but no verdict.
            // Console mode and timer too, and a run whose work was not recorded matches nothing (RunKind.Differ).
            var usable = rows.Where(r => r.Usable).ToList();
            var work = usable.Select(r => r.Kind.Work).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string notComparable = RunKind.Differ(usable.Select(r => r.Kind));
            if (work.Count > 1) setFlags.Add("set: the runs measured different work (route, timing or input differ): " + string.Join("; ", usable.GroupBy(r => r.Kind.Work ?? "(not recorded)", StringComparer.OrdinalIgnoreCase).Select(g => string.Join(", ", g.Select(r => r.Label).Take(4)))));
            else if (notComparable != null && !notComparable.Contains("capture tools")) setFlags.Add("set: not like for like: " + notComparable);

            // Means and the difference.
            Func<List<Row>, D> means = g =>
            {
                if (g.Count == 0) return null;
                var o = new D { ["runs"] = g.Count };
                foreach (var kv in Cols) { var m = Mean(g.Select(kv.Value)); o[kv.Key] = m == null ? null : (object)Math.Round(m.Value, kv.Key.StartsWith("fps") || kv.Key.StartsWith("low") ? 2 : 0, MidpointRounding.AwayFromZero); }
                o["fps_min"] = g.Min(r => r.Fps.Value); o["fps_max"] = g.Max(r => r.Fps.Value);
                return o;
            };
            D mt = means(t), mr = means(f), diff = null; string verdict = null;
            if (mt != null && mr != null)
            {
                diff = new D();
                foreach (var k in Cols.Keys) { var a = Num(mt[k]); var b = Num(mr[k]); diff[k] = a != null && b != null ? (object)Math.Round(a.Value - b.Value, k.StartsWith("fps") || k.StartsWith("low") ? 2 : 0) : null; }
                double gap = Num(mt["fps"]).Value - Num(mr["fps"]).Value, pct = 100 * gap / Num(mr["fps"]).Value;
                Func<List<Row>, double> spread = g => g.Count >= 2 ? g.Max(r => r.Fps.Value) - g.Min(r => r.Fps.Value) : 0;
                double noise = Math.Max(0.5, Math.Max(spread(f), spread(t)));
                // (real: both groups have 3 runs or more, the gap is larger than either group's own spread, and no run of one group is inside the other)
                bool apart = t.Min(r => r.Fps.Value) > f.Max(r => r.Fps.Value) || t.Max(r => r.Fps.Value) < f.Min(r => r.Fps.Value);
                string call = notComparable != null ? "NOT COMPARABLE: " + notComparable + ", so no verdict" : t.Count < RunQuality.Enough || f.Count < RunQuality.Enough ? $"NOT ENOUGH RUNS to tell ({RunQuality.Enough} of each are needed)" : Math.Abs(gap) > noise && apart ? "REAL" : "NOISE";
                diff["fps_pct"] = Math.Round(pct, 1);
                diff["real_or_noise"] = notComparable != null ? "not comparable" : call.Split(' ')[0] == "NOT" ? "not enough runs" : call.ToLowerInvariant();
                verdict = call + $": test {(gap >= 0 ? "+" : "")}{gap:0.00} fps ({pct:+0.0;-0.0}%) against the references; " + (Math.Abs(gap) > noise ? $"more than the noise (±{noise:0.00} fps)" : $"inside the noise (±{noise:0.00} fps)") +
                    $"; {t.Count} test and {f.Count} reference runs. Check the flags and the pictures before calling it.";
                // (the 1% lows by the same rule: they back the verdict up, they are not a second one)
                if (notComparable == null && t.Count >= RunQuality.Enough && f.Count >= RunQuality.Enough && t.Concat(f).All(r => r.Low1 != null))
                {
                    double tl = t.Average(r => r.Low1.Value), fl = f.Average(r => r.Low1.Value); bool lowApart = t.Min(r => r.Low1.Value) > f.Max(r => r.Low1.Value) || t.Max(r => r.Low1.Value) < f.Min(r => r.Low1.Value);
                    diff["low_1pct_real_or_noise"] = lowApart && Math.Abs(tl - fl) > new[] { t, f }.Max(g => g.Max(r => r.Low1.Value) - g.Min(r => r.Low1.Value)) ? "real" : "noise";
                    verdict += $" 1% lows: {diff["low_1pct_real_or_noise"]} ({tl - fl:+0.0;-0.0;0.0} fps).";
                }
            }
            var flags = setFlags.Concat(rows.SelectMany(r => r.Flags.Select(x => $"{r.Label}: {x}"))).ToList();
            var o2 = new D { ["table"] = Table(rows, mt, mr, diff), ["verdict"] = verdict, ["tool_set"] = sets.Count == 1 ? RunTools.Shown(sets[0].Key) : sets.Count == 0 ? null : "mixed: " + string.Join(" / ", sets.Select(g => RunTools.Shown(g.Key))), ["flags"] = flags, ["trusted"] = flags.Count == 0 && t.Count >= RunQuality.Enough && f.Count >= RunQuality.Enough, ["settings_that_differ"] = differ,
                ["means"] = new D { ["test"] = mt, ["reference"] = mr, ["difference_test_minus_reference"] = diff },
                ["columns"] = "average fps = all frames over the timed seconds (the verdict uses it); median fps = the middle frame, the number the leaderboards show; 1%, 0.1% = lows (a benchmark of several parts: each of these is the average of its parts' own); stut = stutters (over twice the usual frame just before, and 8 ms or more over it); RAM = the game's RAM (pc-activity col 8), VRAM = the card's used video memory (col 14; vram_game: the game's own, col 13), shared = the game's shared GPU memory (col 15), all MB, means of the timed seconds; commit = the game's committed MB at the last memory.csv row; priv/inRAM = copystat \"memory:\" private MB and the part in memory; windows/over = copystat \"memory, windows:\" MB of windows and MB of title memory under them. Means count only usable runs (finished, timed by PresentMon from the deck); tool_set: the capture tools the runs used." };
            if (detail) o2["runs"] = rows.Select(r => (object)new D { ["label"] = r.Label, ["group"] = r.Group, ["status"] = r.Status, ["usable"] = r.Usable, ["tool_set"] = RunTools.Shown(r.ToolSet), ["fps_average"] = r.Fps, ["fps_median"] = r.FpsMedian, ["fps_1pct_low"] = r.Low1, ["fps_01pct_low"] = r.Low01,
                ["stutters"] = r.Stutters, ["ram_mb"] = R0(r.Ram), ["vram_mb"] = R0(r.Vram), ["vram_game_mb"] = R0(r.VramGame), ["shared_gpu_mb"] = R0(r.Shared), ["commit_last_mb"] = r.Commit, ["timed_window"] = r.Window,
                ["copystat_memory"] = r.MemoryLine, ["copystat_windows"] = r.WindowsLine, ["picture"] = string.Join(", ", r.Picture), ["flags"] = r.Flags }).ToList();
            return o2;
        }
        static object R0(double? v) => v == null ? null : (object)Math.Round(v.Value);
        static readonly Dictionary<string, Func<Row, double?>> Cols = new Dictionary<string, Func<Row, double?>>
        {
            ["fps"] = r => r.Fps, ["fps_median"] = r => r.FpsMedian, ["low_1pct"] = r => r.Low1, ["low_01pct"] = r => r.Low01, ["stutters"] = r => r.Stutters, ["ram_mb"] = r => r.Ram, ["vram_mb"] = r => r.Vram, ["vram_game_mb"] = r => r.VramGame,
            ["shared_gpu_mb"] = r => r.Shared, ["commit_mb"] = r => r.Commit, ["copystat_private_mb"] = r => r.Priv, ["copystat_in_ram_mb"] = r => r.PrivRam, ["windows_mb"] = r => r.Win, ["windows_over_mb"] = r => r.WinOver,
        };

        static string Table(List<Row> rows, D mt, D mr, D diff)
        {
            Func<double?, string, string> f = (v, fmt) => v == null ? "" : v.Value.ToString(fmt, U.Inv);
            Func<double?, double?, string> pair = (a, b) => a == null && b == null ? "" : $"{f(a, "0")}/{f(b, "0")}";
            var sb = new StringBuilder();
            sb.Append("| run | grp | average fps | median fps | 1% low | 0.1% low | stut | RAM | VRAM | shared | commit | priv/inRAM | windows/over | picture | flags |\n|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|\n");
            foreach (var r in rows)
            {
                var fl = r.Finished ? (r.Flags.Count == 0 ? "" : string.Join("; ", r.Flags.Select(x => Regex.Replace(x, ":.*$", "")).Distinct())) : r.Status ?? "not queued";
                if (r.Finished && !r.Usable && r.Fps == null) fl = (r.Status ?? "") .Length > 70 ? r.Status.Substring(0, 70) + "..." : r.Status;
                sb.Append($"| {r.Label} | {r.Group} | {f(r.Fps, "0.00")} | {f(r.FpsMedian, "0.00")} | {f(r.Low1, "0.0")} | {(r.Fps != null && r.Low01 == null ? "–" : f(r.Low01, "0.0"))} | {f(r.Stutters, "0")} | {f(r.Ram, "0")} | {f(r.Vram, "0")} | {f(r.Shared, "0")} | {f(r.Commit, "0")} | {pair(r.Priv, r.PrivRam)} | {pair(r.Win, r.WinOver)} | {string.Join(", ", r.Picture)} | {fl} |\n");
            }
            Action<string, D, string> mean = (name, m, fmt0) =>
            {
                if (m == null) return; Func<string, double?> g = k => Num(m[k]);
                sb.Append($"| **{name}** | {(m.ContainsKey("runs") ? m["runs"] + " runs" : "")} | {f(g("fps"), "+0.00;-0.00;0.00".Replace("+", fmt0))} | {f(g("fps_median"), "+0.00;-0.00;0.00".Replace("+", fmt0))} | {f(g("low_1pct"), "+0.0;-0.0;0.0".Replace("+", fmt0))} | {f(g("low_01pct"), "+0.0;-0.0;0.0".Replace("+", fmt0))} | {f(g("stutters"), "+0;-0;0".Replace("+", fmt0))} | {f(g("ram_mb"), "+0;-0;0".Replace("+", fmt0))} | {f(g("vram_mb"), "+0;-0;0".Replace("+", fmt0))} | {f(g("shared_gpu_mb"), "+0;-0;0".Replace("+", fmt0))} | {f(g("commit_mb"), "+0;-0;0".Replace("+", fmt0))} | {pair(g("copystat_private_mb"), g("copystat_in_ram_mb"))} | {pair(g("windows_mb"), g("windows_over_mb"))} | | {(m.ContainsKey("fps_pct") ? $"fps {Num(m["fps_pct"]):+0.0;-0.0;0.0}%" : "")} |\n");
            };
            mean("mean test", mt, ""); mean("mean ref", mr, ""); mean("test - ref", diff, "+");
            return sb.ToString();
        }

        // What one call may read: while a run is going, 64 MB of game logs in all (not per log: a set of 16 runs could
        // otherwise read about 1 GB from the game's drive during a timed window); the events file once per call.
        class Reads
        {
            public bool Going; public long Left = 64L << 20; string[] events;
            public string[] Events => events ?? (events = U.Lines(Lab.R("runner-events.txt")));
        }
        static Row One(string label, string group, string switchCheck, Reads reads)
        {
            var r = new Row { Label = label, Group = group, Status = Status(label) };
            bool queued = new[] { Lab.Queue, Lab.Paused }.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*.txt")).Any(q => U.First(q) == label);
            if (r.Status == null) r.Status = queued ? "queued" : null;
            r.Finished = r.Status != null && Regex.IsMatch(r.Status, "^(done|not run|not saved|build failed|not done)");
            if (!r.Finished) { if (r.Status != null && !queued && r.Status != "queued") r.Status = "running: " + r.Status; return r; }
            foreach (var l in U.Lines(Lab.R(label + "-switches.txt")).Select(x => x.Trim()).Where(x => x != "" && !x.EndsWith("(from its launcher)")))
            { var k = QueueCheck.Key(l); if (k != null && !r.Settings.ContainsKey(k)) r.Settings[k] = QueueCheck.Value(l); }
            var dir = Dir(label); var sys = SystemWords.Of(label);

            // Frames.
            var frames = SavedResult.StatsFor(label, () => Frames.Stats(Lab.R(label + "-presentmon.csv")));
            if (frames != null) { r.Fps = Num(Json.At(frames, "fps_average")); r.FpsMedian = Num(Json.At(frames, "fps_median")); r.Low1 = Num(Json.At(frames, "fps_1pct_low")); r.Low01 = Num(Json.At(frames, "fps_01pct_low")); r.Stutters = Frames.Stutters(frames); }

            // Timing.
            var st = r.Status; bool deckTimed = Regex.IsMatch(st, "timed by " + FrameTimer.Either + @" for \d+ s from the deck"); r.DeckSeen = st.Contains("from the deck");
            // (timed from the world with the camera turning: how the deck test starts by default)
            // (a camera flight too: its frames are the timer's, cut to the flight, and RunKind keeps every route apart)
            var trigger = Json.S(Json.At(SavedResult.ReadReport(label), "measurement"), "trigger") ?? "";
            deckTimed = deckTimed || trigger.StartsWith("world:") || trigger == "route";
            if (r.Fps != null && !deckTimed)
                r.Flags.Add(st.Contains("window title") ? $"timing: from the window title ({sys.Timer} saw no frames: PC locked?); lows not comparable"
                    : st.Contains("deck was not recognised") ? $"timing: {sys.Timer}, but the deck was not recognised (timed from a fixed time)"
                    : Regex.IsMatch(st, "timed by " + FrameTimer.Either) ? $"timing: {sys.Timer} from a fixed time, not from the deck" : $"timing: not {sys.Timer} from the deck (" + Cut(st, 80) + ")");
            // The capture tools it ran with (RunTools: its leaderboard). Runs are compared only with runs of the same set: a
            // set that mixes them is flagged ("set: ... different capture tools").
            var saved = SavedResult.ReadReport(label);
            r.ToolSet = SavedResult.FromReport(saved)?.Tools ?? RunTools.Of(label);
            // (a run with a saved result says itself whether it counts: that wins over the words of its status)
            bool savedSays = Json.S(saved, "result_schema") == "1", savedCounted = savedSays && (Json.B(saved, "counted") || RunValid.ToolTest(saved));
            // (the timer its saved result names wins over the words of its status too)
            bool savedPm = !savedSays || FrameTimer.Is(Json.S(saved, "method"));
            r.Usable = r.Fps != null && deckTimed && savedPm && (savedSays ? savedCounted : !st.Contains("not counted"));   // (frame generation on, a start screen: never in the means)
            if (r.Fps != null && savedSays && !savedCounted) r.Flags.Add("counted: its saved result says it is not counted: left out of the means");
            if (r.Fps != null && deckTimed && !savedPm) r.Flags.Add($"timing: its saved result says it was timed by {Json.S(saved, "method") ?? "an unknown timer"}, not {sys.Timer}: left out of the means");
            // What it measured, on which console, with which timer and tools (RunKind), from the result already read.
            r.Kind = RunKind.Of(label, saved, FrameTimer.Of(label), r.ToolSet);
            if (r.Fps == null) return r;

            // PC activity (the timed seconds), commit.
            var pc = Path.Combine(dir, "pc-activity.csv"); if (!File.Exists(pc)) pc = Lab.R(label + "-telemetry.csv");
            var tel = U.Csv(pc);
            Func<string, double?> avg = c => { var v = tel.Select(x => x.Get(c)).Where(x => U.TryD(x, out _)).Select(x => U.D(x)).ToList(); return v.Count > 0 ? v.Average() : (double?)null; };
            r.Ram = avg("game_ram_mb"); r.Vram = avg("vram_used_mb"); r.VramGame = avg("game_vram_mb"); r.Shared = avg("game_shared_gpu_mb");
            var mem = U.Csv(Lab.R(label + "-memory.csv")); if (mem.Count > 0 && U.TryD(mem[mem.Count - 1].Get("game_committed_mb"), out var cm)) r.Commit = cm;

            // The timed window: from its record, or estimated.
            DateTime? start = null; int secs = 30, from = -1; bool est = false;
            var tf = U.Lines(Lab.R(label + "-timed.txt"));
            if (tf.Length > 0)
            {
                var sk = U.Key(tf, "start_utc"); if (sk != null && DateTime.TryParse(sk, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var sv)) start = sv;
                if (int.TryParse(U.Key(tf, "seconds"), out var sv2) && sv2 > 0) secs = sv2; if (int.TryParse(U.Key(tf, "from_s"), out var fv)) from = fv;
            }
            else
            {
                est = true; if (r.Settings.TryGetValue("TIMED", out var tv)) int.TryParse(tv, out secs); if (secs <= 0) secs = 30;
                var fm = Regex.Match(st, @"\((\d+) s\)|from (\d+) s"); if (fm.Success) from = int.Parse(fm.Groups[1].Success ? fm.Groups[1].Value : fm.Groups[2].Value);
                var pm = Lab.R(label + "-presentmon.csv"); if (File.Exists(pm)) start = File.GetLastWriteTimeUtc(pm).AddSeconds(-secs);
            }
            DateTime? end = start?.AddSeconds(secs);
            r.Window = start != null ? $"{start:HH:mm:ss}-{end:HH:mm:ss} UTC{(from >= 0 ? $", {from}-{from + secs} s after the game started" : "")}{(est ? " (estimated)" : "")}" : null;

            // Memory while timed.
            if (from >= 0)
            {
                double peak = 0; foreach (var m in mem) { if (!U.TryD(m.Get("time_s"), out var ts) || ts < from || ts > from + secs) continue; double lim = U.D(m.Get("windows_commit_limit_mb")); if (lim > 0) peak = Math.Max(peak, 100 * U.D(m.Get("windows_committed_mb")) / lim); }
                // Under 1 GB of RAM free: the PC was paging, which makes the lows of one run differ from the next.
                double free = mem.Where(m => U.TryD(m.Get("time_s"), out var ts) && ts >= from && ts <= from + secs && U.TryD(m.Get("ram_free_mb"), out _)).Select(m => U.D(m.Get("ram_free_mb"))).DefaultIfEmpty(double.MaxValue).Min();
                if (free < 1024) r.Flags.Add($"memory: down to {free:0} MB of RAM free while timed: its lows don't compare well with other runs");
                if (peak >= 90) r.Flags.Add($"memory: {sys.Name} nearly out of memory while timed ({peak:0}% of the commit limit committed)");
                else
                {
                    var ev = reads.Events; int s0 = Array.FindLastIndex(ev, x => x.EndsWith("] started: " + label));
                    for (int i = Math.Max(0, s0); i < ev.Length; i++)
                    {
                        var em = Regex.Match(ev[i], @"(?:^|[\s\]])" + Regex.Escape(label) + @": (?:Windows|Linux) is nearly out of memory at (\d+) s"); if (!em.Success) continue;
                        int at = int.Parse(em.Groups[1].Value); if (at >= from && at <= from + secs) r.Flags.Add($"memory: the runner's warning, {sys.Name} nearly out of memory at {at} s (while timed)");
                    }
                }
            }

            // The game's log: copystat lines, switch_check, shader-replace refusals, nvprofile errors, what happened while timed.
            bool found = string.IsNullOrEmpty(switchCheck); int made = 0; double madeRate = 0; bool pressure = false, pressureTimed = false;
            bool nvProfileDenied = false, heapThere = SettingsCheck.HeapInRun(dir); int shaderRefused = 0;
            var logs = new[] { "-ztrx.err", "-ztrx.log" }.Select(x => Lab.R(label + x)).Where(File.Exists).ToArray();   // (a game writes to either, or to both)
            // (no heavy reading on the game's drive while a run is going: once this call has read 64 MB of logs, the
            //  rest wait for a gap between runs)
            long size = 0; bool logSkipped = false, logThere = logs.Length > 0; try { size = logs.Sum(x => new FileInfo(x).Length); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (reads.Going && size > 0)
            {
                if (size > reads.Left) { logSkipped = true; r.Flags.Add($"log: not read ({size >> 20} MB, and a run is going: this call reads at most 64 MB of logs then): ask again between runs"); logs = new string[0]; found = true; }
                else reads.Left -= size;
            }
            foreach (var l in logs.SelectMany(ReadLines))
            {
                if (!found && l.IndexOf(switchCheck, StringComparison.OrdinalIgnoreCase) >= 0) found = true;
                if (l.Contains("copystat: memory:")) r.MemoryLine = l; else if (l.Contains("memory, windows:")) r.WindowsLine = l;
                if (!nvProfileDenied && HeapNote.Missing(l, heapThere)) nvProfileDenied = true;
                if (l.Contains("shader replacement refused:")) shaderRefused++;
                if (start == null) continue;
                bool pipe = (l.Contains("pipeline") || l.Contains("shader translated")) && (ShaderLines.Made(l) || l.Contains("pipelines per second"));
                bool mp = l.Contains("host memory pressure");
                if (!pipe && !mp) continue;
                var w = When(l); if (w == null) continue;
                if (mp) { bool on = l.Contains("host memory pressure:"); if (w < start) pressure = on; else if (w <= end && on) pressureTimed = true; continue; }
                if (w < start || w > end || FlightTrim.Flown(tf, (w.Value - start.Value).TotalSeconds) == null) continue;   // (between two places of a flight it loads: not timed)
                if (l.Contains("pipelines per second")) { var pm2 = Regex.Match(l, @"made ([\d.]+)"); if (pm2.Success) madeRate += U.D(pm2.Groups[1].Value); }
                else made++;
            }
            if (nvProfileDenied) r.Flags.Add("nvprofile: " + HeapNote.MissingNote);
            if (shaderRefused > 0) r.Flags.Add($"shaders: {shaderRefused} shader-replace file(s) refused (check game-warnings.txt)");
            if (pressure || pressureTimed) r.Flags.Add("memory: the game's \"host memory pressure\" was on while timed (it limits texture prefetch)");
            if (made > 0 || madeRate >= 1) r.Flags.Add($"pipelines: {(made > 0 ? made + " shaders/pipelines made" : $"{madeRate:0} pipelines made (per-second lines)")} while timed: stutters from warming, not the change");
            var tz = Lab.R(label + "-tracy-timed.csv");
            if (File.Exists(tz)) { var pz = U.Csv(tz).FirstOrDefault(z => z.Get("zone") == "pipeline: make"); if (pz != null && U.D(pz.Get("count")) > 0 && made == 0) r.Flags.Add($"pipelines: Tracy's \"pipeline: make\" ran {U.D(pz.Get("count")):0} times while timed"); }
            if (!string.IsNullOrEmpty(switchCheck) && !logSkipped)   // (a log not read says so in its own flag)
            {
                if (!logThere) { if (group == "test") r.Flags.Add("switch: no game log to look for the switch_check text in"); }
                else if (group == "test" && !found) r.Flags.Add($"switch: \"{switchCheck}\" is not in its log: did the setting take effect?");
                else if (group == "ref" && found) r.Flags.Add($"switch: \"{switchCheck}\" is in a reference's log: is the change in the base too?");
            }
            if (r.MemoryLine != null) { var m = Regex.Match(r.MemoryLine, @"memory: (\d+) MB private \((\d+) MB of it in memory"); if (m.Success) { r.Priv = U.D(m.Groups[1].Value); r.PrivRam = U.D(m.Groups[2].Value); } r.MemoryLine = Regex.Replace(r.MemoryLine, @"^.*?copystat: ", ""); }
            if (r.WindowsLine != null) { var m = Regex.Match(r.WindowsLine, @"the (\d+) MB of windows lie over (\d+) MB"); if (m.Success) { r.Win = U.D(m.Groups[1].Value); r.WinOver = U.D(m.Groups[2].Value); } r.WindowsLine = Regex.Replace(r.WindowsLine, @"^.*?copystat: ", ""); }

            // The picture.
            if (trigger != "route") r.Picture.Add(r.DeckSeen ? "deck" : "DECK NOT SEEN");   // (a flight goes by the deck, or not at all)
            try { var aj = Path.Combine(dir, "analysis.json"); if (File.Exists(aj)) { var p = Json.At(Json.Parse(U.Read(aj)), "picture"); if (Json.At(p, "like_for_like") is bool alike) { r.LikeForLike = alike; r.Picture.Add(r.LikeForLike.Value ? "like for like" : "not like for like"); } } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var shot = Lab.R(label + "-deck.jpg"); if (!File.Exists(shot)) shot = Path.Combine(dir, "screenshot-deck.jpg");
            r.Luma = Luma(shot);
            return r;
        }
        static string Cut(string s, int n) => s.Length > n ? s.Substring(0, n) + "..." : s;

        // The picture's mean brightness (0-255), its right sixth (money, phone) left out, as the deck check does.
        static double? Luma(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                using (var src = Os.Pictures.Open(path)) using (var b = src.Small(64, 36, Shrink.Plain))
                {
                    double s = 0; int n = 0;
                    for (int y = 0; y < 36; y++) for (int x = 0; x < 53; x++) { var c = b.Pixel(x, y); s += 0.299 * c.R + 0.587 * c.G + 0.114 * c.B; n++; }
                    return s / n;
                }
            }
            catch { return null; }
        }
    }
}
