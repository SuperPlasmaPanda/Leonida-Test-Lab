// The A/B tools: queue_ab (a test and its reference in alternating pairs, in one call) and ab_summary (the whole
// set in one table, with the sanity checks as flags: AbSummary.cs). A set queued with queue_ab is recorded in
// Results\Internal\ab-sets\<stem>.json (its runs in order, the change, the switch_check text), so ab_summary needs
// only the stem.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    public static partial class Agent
    {
        static List<string> Strings(object a, string k) => QueueLines(a, k);
        // Lines on top of others: a key already there is replaced where it is. A key twice in the same list: an error.
        static string Merge(List<string> into, IEnumerable<string> lines, string what)
        {
            var seen = new HashSet<string>();
            foreach (var l in lines)
            {
                if (l.StartsWith("#")) continue;
                var k = QueueCheck.Key(l); if (k == null) return $"{what}: not KEY=value: {l}";
                if (k == "WHY" || k == "FROM") return $"{what}: {k} is written by the tool (use why)";
                if (!seen.Add(k)) return $"{what}: {k} is there twice";
                int i = into.FindIndex(x => QueueCheck.Key(x) == k); if (i >= 0) into[i] = l; else into.Add(l);
            }
            return null;
        }

        // A build given by its folder in Builds: its game program lies anywhere inside, and AUTO=1 finds it. Lines that name one keep theirs.
        static void FindGame(List<string> lines) { if (!lines.Any(l => QueueCheck.Key(l) is "AUTO" or "PREBUILT" or "EXE")) lines.Add("AUTO=1"); }

        static void DefineAb()
        {
            Add("queue_ab", "Queues an A/B set in one call: the test (the base plus the change) and the reference (the base alone), in alternating pairs <stem>-a, ref-<stem>-a, ref-<stem>-b, <stem>-b, <stem>-c, ref-<stem>-c, ... (every second pair the other way round, so a PC that warms up favours neither; files that sort in that order, CRLF). The base: a preset (Data\\Presets\\<name>.txt: line 1 the build's folder, then KEY=value lines) or a build, with base lines on top (or base lines alone with a REPO= line). LAUNCHER=1 and EXTERNAL=world:30 are added when the base has none. A base with no ROUTE, TIMED or EXTERNAL line runs the benchmark (ROUTE=benchmark: city, street at night, deck, road and coast, timed one after the other in one start of the game); one with EXTERNAL and no ROUTE is a deck spin and gets TIMED (Settings' TIMED SECONDS, 44 by default). Refuses: ARGS with --console when LAUNCHER=1 (the launcher passes it), a key twice in one list, a change that is already in the base, a name in use, a build folder that is not there, and anything the queue check refuses. Follow with wait_for_runs, then ab_summary {stem}.",
                new[] { "stem:string:The set's name: tests are <stem>-a, <stem>-b..., references ref-<stem>-a... (letters, digits, . _ -)", "preset:string:A preset in Data\\Presets (its name, without .txt)", "build:string:Build folder in Builds (then REPO is that folder)", "benchmark_preset:string:Saved benchmark preset applied to both sides",
                    "base:strings:KEY=value lines of the base, on top of the preset (a key in the preset is replaced)", "change:strings:The change: KEY=value lines for the test runs only (several VICTORY_ lines are one change)",
                    "pairs:integer:How many test + reference pairs (default 3, at most 8; fewer than 3 give no verdict)", "why:string:Why (shown in the window)", "switch_check:string:Text the changed setting prints in the game's log when it is on; ab_summary flags a test run without it",
                    "first:boolean:Put the set at the front of the queue", "dry_run:boolean:Only show the files it would queue" }, new[] { "stem", "change" }, a =>
            {
                var stem = S(a, "stem"); if (stem == null || Safe(stem) != stem) return "stem: letters, digits, . _ - only.";
                if (stem.StartsWith("ref-")) return "stem: not one that starts with ref-, which is what the reference runs are told by.";
                var baseLines = new List<string>(); string err;
                if (S(a, "preset") != null && S(a, "build") != null) return "Give a preset or a build, not both.";
                if (S(a, "preset") != null)
                {
                    var pf = Path.Combine(Lab.Data, "Presets", S(a, "preset") + ".txt");
                    if (!File.Exists(pf)) { var have = Directory.Exists(Path.GetDirectoryName(pf)) ? Directory.GetFiles(Path.GetDirectoryName(pf), "*.txt").Select(Path.GetFileNameWithoutExtension) : new string[0]; return $"No preset '{S(a, "preset")}' (there are: {string.Join(", ", have)})."; }
                    var pl = U.Lines(pf).Select(l => l.Trim()).Where(l => l != "" && !l.StartsWith("#")).ToList(); if (pl.Count == 0) return "The preset is empty.";
                    baseLines.Add("REPO=" + Path.Combine(Lab.Builds, pl[0]));
                    if ((err = Merge(baseLines, pl.Skip(1), "the preset")) != null) return err;
                }
                if (S(a, "build") != null) baseLines.Add("REPO=" + Path.Combine(Lab.Builds, S(a, "build")));
                var benchmarkPreset = S(a, "benchmark_preset");
                if (benchmarkPreset != null)
                {
                    if (S(a, "preset") != null) return "Choose either the legacy preset or benchmark_preset.";
                    BenchmarkPreset preset;
                    try { preset = BenchmarkPreset.Load(benchmarkPreset); }
                    catch (Exception ex) { return ex.Message; }
                    if ((err = Merge(baseLines, preset.Settings.Concat(new[] { "ARGS=--console " + preset.Mode,
                        "BENCHMARK_PRESET=" + preset.Name }), "benchmark preset")) != null) return err;
                }
                if ((err = Merge(baseLines, Strings(a, "base"), "base")) != null) return err;
                if (S(a, "preset") != null || S(a, "build") != null) FindGame(baseLines);
                if (!baseLines.Any(l => l.StartsWith("LAUNCHER="))) baseLines.Add("LAUNCHER=1");
                if (!baseLines.Concat(Strings(a, "change")).Any(l => QueueCheck.Key(l) is "ROUTE" or "TIMED" or "EXTERNAL")) baseLines.Add("ROUTE=" + LockedTest.Benchmark);
                if (!baseLines.Any(l => l.StartsWith("EXTERNAL="))) baseLines.Add("EXTERNAL=" + Runner.TurningStart);
                SpinLength.Write(baseLines, stem);
                var change = Strings(a, "change").Where(l => !l.StartsWith("#")).ToList(); if (change.Count == 0) return "Give the change: KEY=value lines for the test runs.";
                var same = change.Where(baseLines.Contains).ToList(); if (same.Count > 0) return $"The change is already in the base ({string.Join("; ", same)}): test and reference would be the same.";
                var testLines = baseLines.ToList(); if ((err = Merge(testLines, change, "change")) != null) return err;
                foreach (var set in new[] { testLines, baseLines })
                {
                    var args = (U.Key(set, "ARGS") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                    if (benchmarkPreset == null && Runner.ConsoleArg(args) != null && set.Any(l => l == "LAUNCHER=1" || l == "LAUNCHER=capture")) return "ARGS has --console with LAUNCHER=1: the launcher passes --console already (a second one stops the game). Leave it out.";
                    var repo = U.Key(set, "REPO"); if (repo != null && U.Key(set, "FETCH") == null && !Directory.Exists(repo)) return $"No build folder {repo} (see list_builds).";
                    if (OwnFolder.RefuseNew(set) is string loose) return loose;
                }
                int n = Math.Max(1, Math.Min(8, I(a, "pairs", RunQuality.Enough)));
                var why = OneLine(S(a, "why")) ?? "A/B " + stem; var chg = string.Join(" ", change); if (chg.Length > 160) chg = chg.Substring(0, 160) + "...";
                var files = new List<List<string>>();
                for (int i = 0; i < n; i++)
                {
                    char c = (char)('a' + i);
                    var test = new[] { $"{stem}-{c}", $"WHY={why}: test, pair {i + 1} of {n} ({chg})" }.Concat(testLines).Concat(new[] { "FROM=agent" }).ToList();
                    var reference = new[] { $"ref-{stem}-{c}", $"WHY={why}: reference, pair {i + 1} of {n}" }.Concat(baseLines).Concat(new[] { "FROM=agent" }).ToList();
                    files.AddRange(i % 2 == 0 ? new[] { test, reference } : new[] { reference, test });
                }
                var used = files.Select(f => f[0]).Where(l => NameInUse(l) != null).ToList(); if (used.Count > 0) return $"Names in use: {string.Join(", ", used)}. Pick another stem.";
                var notes = new List<string>();
                foreach (var f in files) { var p = QueueCheck.Problems(f, out var nt); if (p.Count > 0) return new D { ["refused"] = f[0], ["problems"] = p, ["lines"] = f }; notes.AddRange(nt); if (LockedTest.Refused(f) is string no) return new D { ["refused"] = f[0], ["problems"] = new List<string> { no }, ["lines"] = f }; }
                var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff"); var names = new List<string>(); int k2 = 0;
                var front = QueueName(a, ""); foreach (var f in files) names.Add($"{front}{stamp}-{stem}-{++k2:D2}.txt");
                var labels = files.Select(f => f[0]).ToList();
                var res = new D { ["queued"] = B(a, "dry_run") ? null : labels, ["order"] = labels, ["files"] = names, ["test_lines"] = files[0], ["reference_lines"] = files[1], ["notes"] = notes.Distinct().ToList() };
                if (B(a, "dry_run")) { res["dry_run"] = true; return res; }
                var setFile = Lab.R(Path.Combine("ab-sets", stem + ".json"));
                U.Write(setFile, Json.Write(new D { ["stem"] = stem, ["queued"] = DateTime.Now.ToString("s"), ["order"] = labels, ["tests"] = labels.Where(l => !l.StartsWith("ref-")).ToList(), ["references"] = labels.Where(l => l.StartsWith("ref-")).ToList(),
                    ["change"] = change, ["change_keys"] = change.Select(QueueCheck.Key).ToList(), ["base"] = baseLines, ["switch_check"] = S(a, "switch_check"), ["why"] = why }));
                try { Data.EnqueueAll(names, files); } catch { File.Delete(setFile); throw; }
                res["set_file"] = setFile; res["window_open"] = WindowOpen(); res["queue_length"] = QueueFiles().Length;
                res["note"] = $"About {SpinLength.MinutesOf(files[0]):0.#} minutes a run. Follow with wait_for_runs (these labels), then ab_summary {{\"stem\":\"{stem}\"}}.";
                return res;
            });

            Add("ab_summary", "One table for an A/B set: per run fps (average), 1% and 0.1% lows, stutters, RAM, VRAM, shared GPU memory, commit, the copystat memory and windows lines (diagnostics builds), the picture check; the means of the test runs and of the references and their difference; and the sanity checks as flags: timing not PresentMon from the deck, Windows nearly out of memory or pipelines made while timed, references that disagree by more than 0.5 fps, the switch_check text missing from a test run's log, a deck picture darker or brighter than the references', runs that differ in more than the change, runs with different capture tools (tool_set: the set's, or mixed). trusted: true when nothing is flagged. Give a stem (a set from queue_ab, or every run named <stem>-x and ref-<stem>-x) or a list of labels.",
                new[] { "stem:string:The set's stem (queue_ab's), or the start of its run names", "labels:strings:Or the runs, in any order", "references:strings:Which of labels are references (default: those named ref-...)",
                    "switch_check:string:Text a test run's game log must have (default: the one given to queue_ab)", "ref_tolerance_fps:number:How far references may disagree (default 0.5)", "light_tolerance_pct:number:How much a test run's deck picture may differ in brightness from the references' (default 5)",
                    "detail:boolean:Also every run's numbers as data, with the copystat lines in full and the timed window" }, null, a =>
            {
                D set = null; List<string> labels;
                if (Json.L(a, "labels").Count > 0) labels = Strings(a, "labels");
                else if (S(a, "stem") != null) labels = AbSummary.Labels(S(a, "stem"), out set);
                else return "Give a stem or labels.";
                if (labels.Count == 0) return $"No runs named {S(a, "stem")}-x or ref-{S(a, "stem")}-x (list_runs, lab_status).";
                var refs = new HashSet<string>(Json.L(a, "references").Count > 0 ? Strings(a, "references") : set != null ? Json.L(set, "references").Select(Convert.ToString) : labels.Where(l => l.StartsWith("ref-")));
                var sc = S(a, "switch_check") ?? (set != null ? Json.S(set, "switch_check") : null);
                var ck = set != null && Json.L(set, "change_keys").Count > 0 ? Json.L(set, "change_keys").Select(Convert.ToString).ToList() : null;
                var o = AbSummary.Run(labels, refs, sc, Json.N(a, "ref_tolerance_fps") ?? 0.5, Json.N(a, "light_tolerance_pct") ?? 5, ck, B(a, "detail"));
                o["set"] = set != null ? (object)new D { ["change"] = Json.At(set, "change"), ["switch_check"] = sc, ["queued"] = Json.At(set, "queued") } : null;
                return o;
            });
        }
    }
}
