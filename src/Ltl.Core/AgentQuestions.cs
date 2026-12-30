// The tools that answer a question over several runs or builds: the best of every build, what to port, which update changed what,
// the guard, why a result is what it is, recordings, notes and files to share.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    public static partial class Agent
    {
        static void DefineQuestions()
        {
            Add("best_of_builds", "The \"best of every build\" map: for every part of a frame that two or more builds measure the same way (PresentMon's numbers for every build, and each build's own log lines in ms), which build is fastest at it and by how much against a reference build. It shows which fork's work is worth porting. Uses each build's newest timed run (a plain one when it has any); also written as a page in Results\\Comparisons.",
                new[] { "reference:string:The build to compare the others with (a build's folder name; default: the one with the highest fps)", "builds:strings:Only these builds (default: every build with a timed run)", "setup:string:Only runs whose name starts with this (to keep to one batch)" }, null, a =>
            {
                var rows = RunsTable().Where(r => !r.Warm && r.Fps > 0 && !string.IsNullOrEmpty(r.Build)).ToList();
                if (S(a, "setup") != null) rows = rows.Where(r => r.Label.StartsWith(S(a, "setup"))).ToList();
                var only = Json.L(a, "builds").Select(x => Convert.ToString(x, U.Inv)).ToList(); if (only.Count > 0) rows = rows.Where(r => only.Contains(r.Build, StringComparer.OrdinalIgnoreCase)).ToList();
                rows = OneTest(rows, S(a, "reference")); NewestMetrics(rows, rows, out var data, out var used);   // (a deck spin beside a whole benchmark says nothing of the builds)
                if (data.Count < 2) return "Fewer than two builds have a timed run with an analysis. list_runs shows the runs there are; a run gets its analysis when it ends.";
                string reference = S(a, "reference") ?? used.OrderByDescending(u => u.Value.Item2).First().Key; if (!data.ContainsKey(reference)) return $"The build '{reference}' has no timed run among these: {string.Join(", ", data.Keys)}.";
                var table = BuildMap.Table(reference, data); var dir = Path.Combine(Lab.Export, "Comparisons"); Directory.CreateDirectory(dir); var page = Path.Combine(dir, "best-of-builds.md"); File.WriteAllLines(page, BuildMap.Page(reference, table, used));
                return new D { ["reference"] = reference, ["page"] = page, ["runs_used"] = used.ToDictionary(u => u.Key, u => (object)u.Value.Item1),
                    ["worth_porting"] = table.Where(r => r.Best != reference).Select(r => (object)new D { ["part"] = r.Metric, ["fastest_build"] = r.Best, ["its_ms"] = Math.Round(r.BestMs, 2), ["reference_ms"] = Math.Round(r.RefMs, 2), ["saved_ms"] = Math.Round(r.RefMs - r.BestMs, 2) }).ToList(),
                    ["reference_is_fastest_at"] = table.Where(r => r.Best == reference).Select(r => (object)r.Metric).ToList() };
            });

            Add("port_queue", "One ranked list of what to port into a build: every part of a frame where another build (newest version of each, plain timed runs) is faster than it by 5% and 0.2 ms at least, the biggest saving first, each with the leads to the code: the other build's switches whose names speak of that part, its source files that differ and speak of it (when both builds ship source), and the game functions only it answers. A page port-queue.md in Results\\Comparisons.",
                new[] { "build:string:The build to port into (a build's folder name; default: the one with the highest fps)", "top:integer:How many parts (default 15)" }, null, a =>
            {
                var every = RunsTable().Where(r => !r.Warm && r.Fps > 0 && !string.IsNullOrEmpty(r.Build)).ToList(); var rows = every.Where(r => r.ToolSet == RunTools.Plain).ToList();
                var arch = Data.Archived(); rows = rows.Where(r => !arch.Contains("X|" + r.Setup) && !arch.Contains("S|" + r.Setup)).ToList();   // (setups hidden from the leaderboard stay out)
                var past = BuildVersion.Past(rows.Select(r => r.Build)); rows = rows.Where(r => !past.Contains(r.Build)).ToList();   // (only the newest version of each build)
                rows = OneTest(rows, S(a, "build")); NewestMetrics(rows, every, out var data, out var used);
                if (data.Count < 2) return "Fewer than two builds have a plain timed run with an analysis.";
                string me = S(a, "build") ?? used.OrderByDescending(u => u.Value.Item2).First().Key; if (!data.ContainsKey(me)) return $"The build '{me}' has no plain timed run among these: {string.Join(", ", data.Keys)}.";
                var table = BuildMap.Table(me, data).Where(r => r.Best != me && !double.IsNaN(r.RefMs) && r.BestMs > 0).Take(I(a, "top", 15)).ToList();
                var stop = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "card", "frame", "between", "lists", "layer", "draws", "draw", "submission", "pixel", "vertex", "compute", "queue", "every", "their", "after", "before", "time", "list", "start", "work", "whole", "usual", "slowest", "longest", "shortest", "median", "percentile" };
                Func<string, List<string>> words = m => Regex.Matches(m, "[A-Za-z]{4,}").Cast<Match>().Select(x => x.Value).Where(w => !stop.Contains(w)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var src = new Dictionary<string, Dictionary<string, string>>(); Func<string, Dictionary<string, string>> srcOf = n => src.TryGetValue(n, out var s0) ? s0 : (src[n] = BuildMap.SourceFiles(Path.Combine(Lab.Builds, n)));
                var sws = new Dictionary<string, HashSet<string>>(); Func<string, HashSet<string>> swOf = n => sws.TryGetValue(n, out var s1) ? s1 : (sws[n] = BuildMap.Switches(Path.Combine(Lab.Builds, n), Engine.OfTree(Path.Combine(Lab.Builds, n))?.Env));
                var list = new List<object>(); var page = new List<string> { "# Port queue for " + me, "", $"Parts of a frame where another build is faster (newest versions, plain timed runs: {string.Join(", ", used.Select(u => u.Key + " " + u.Value.Item1))}), the biggest saving first.", "" };
                int k = 0;
                foreach (var r in table)
                {
                    var ws = words(r.Metric); Func<string, bool> speaks = x => ws.Any(w => x.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
                    var swOnly = swOf(r.Best).Where(x => !swOf(me).Contains(x) && speaks(x)).OrderBy(x => x).Take(10).ToList();
                    var sb = srcOf(r.Best); var sm = srcOf(me);
                    var files = sb.Count > 0 && sm.Count > 0 ? sb.Keys.Where(f => (!sm.ContainsKey(f) || sm[f] != sb[f]) && speaks(f)).OrderBy(f => f).Take(10).ToList() : null;
                    list.Add(new D { ["rank"] = ++k, ["part"] = r.Metric, ["faster_build"] = r.Best, ["its_ms"] = Math.Round(r.BestMs, 2), ["yours_ms"] = Math.Round(r.RefMs, 2), ["saved_ms"] = Math.Round(r.RefMs - r.BestMs, 2), ["its_switches_about_it"] = swOnly, ["its_files_about_it"] = (object)files ?? "one of the two builds ships no source" });
                    page.Add($"{k}. **{r.Metric}**: {r.Best} {r.BestMs:0.00} ms, {me} {r.RefMs:0.00} ms (saves {r.RefMs - r.BestMs:0.00} ms)" + (swOnly.Count > 0 ? "; its switches: " + string.Join(", ", swOnly) : "") + (files != null && files.Count > 0 ? "; its files: " + string.Join(", ", files) : ""));
                }
                if (list.Count == 0) page.Add(me + " is as fast as or faster than every other build at every part both measure.");
                var dir = Path.Combine(Lab.Export, "Comparisons"); Directory.CreateDirectory(dir); var pf = Path.Combine(dir, "port-queue.md"); File.WriteAllLines(pf, page);
                return new D { ["build"] = me, ["page"] = pf, ["runs_used"] = used.ToDictionary(u => u.Key, u => (object)u.Value.Item1), ["queue"] = list, ["hooks"] = "builds_inside with this build and the faster one lists the game functions each answers" };
            });
            Add("unclaimed_hot_spots", "The functions that take the most CPU time in a build (from a run with AFTER=1 and the build's symbol file), each looked up in every other fork's source on this PC: different there (one of the two forks changed it: a lead), the same in every fork (unclaimed: nobody has worked on it yet), or not there. For Rust forks laid out as crates\\<crate>\\src.",
                new[] { "build:string:The build (its folder name in Builds)", "run:string:A run with function names (default: the build's newest)", "top:integer:How many functions (default 15)" }, new[] { "build" }, a =>
            {
                string b = S(a, "build"); var trees = HotSpots.Trees();
                var mine = trees.Where(x => x.Key.StartsWith(b + Paths.Sep, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Key, b, StringComparison.OrdinalIgnoreCase)).Select(x => x.Value).FirstOrDefault();
                if (mine == null) return $"No source of '{b}' in {Lab.Builds} (a folder with crates and Cargo.toml).";
                var runs = RunsTable().Where(r => string.Equals(r.Build, b, StringComparison.OrdinalIgnoreCase) && (S(a, "run") == null || r.Label == S(a, "run"))).Select(r => r.Label).Reverse();
                object code = null; string used = null;
                foreach (var l in runs) { try { var aj = Json.Parse(U.Read(Path.Combine(ExportDir(l), "analysis.json"))); code = Json.At(aj, "slowest_code"); if (code is List<object> lc && lc.Count > 0) { used = l; break; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                if (used == null) return $"No run of '{b}' has function names yet: queue one with AFTER=1 (the build needs its symbols: " + (OnLinux ? "in the program itself or a .debug file beside it" : "its symbol file, its .pdb, in its folder") + "), or read_recording a kept one.";
                var others = trees.Where(x => x.Value != mine).ToList(); var list = new List<object>(); var page = new List<string> { $"# Hot spots of {b} ({used}) in the other forks", "", "| Function | CPU | Different in | Same in | Not in |", "|---|---|---|---|---|" };
                foreach (var row in ((List<object>)code).Take(I(a, "top", 15)))
                {
                    string fn = Json.S(row, "function"); var me = HotSpots.Body(mine, fn);
                    if (me == null) { list.Add(new D { ["function"] = fn, ["pct_of_game_cpu"] = Json.N(row, "pct_of_game_cpu"), ["note"] = "not found in its own source (a library's code, or inlined)" }); continue; }
                    var by = others.ToDictionary(o => o.Key, o => HotSpots.Body(o.Value, fn));
                    var changed = by.Where(x => x.Value != null && x.Value != me).Select(x => x.Key).ToList(); var same = by.Where(x => x.Value == me).Select(x => x.Key).ToList(); var not = by.Where(x => x.Value == null).Select(x => x.Key).ToList();
                    list.Add(new D { ["function"] = fn, ["pct_of_game_cpu"] = Json.N(row, "pct_of_game_cpu"), ["unclaimed"] = changed.Count == 0, ["changed_in"] = changed, ["same_in"] = same, ["not_in"] = not });
                    page.Add($"| {fn} | {Json.N(row, "pct_of_game_cpu"):0.0}% | {(changed.Count == 0 ? "nobody (unclaimed)" : string.Join(", ", changed))} | {same.Count} | {not.Count} |");
                }
                var dir = Path.Combine(Lab.Export, "Comparisons"); Directory.CreateDirectory(dir); var pf = Path.Combine(dir, "hot-spots-" + Safe(b) + ".md"); File.WriteAllLines(pf, page);
                return new D { ["build"] = b, ["run"] = used, ["page"] = pf, ["other_sources"] = others.Select(o => (object)o.Key).ToList(), ["functions"] = list };
            });
            Add("ram_breakdown", "Where each build's memory is, side by side (newest version of each build, its newest plain timed run, setups hidden from the leaderboard left out): the game's memory in RAM, the part it has reserved that is not in RAM (in the page file, or never touched), its memory on the graphics card, and the card's data kept in the PC's RAM (shared). From what every run records (memory.csv at the end of the run; the timed seconds of pc-activity.csv). A page ram-breakdown.md in Results\\Comparisons.",
                new[] { "builds:strings:Only these builds (default: all)" }, null, a =>
            {
                var arch = Data.Archived(); var only = Json.L(a, "builds").Select(x => Convert.ToString(x, U.Inv)).ToList();
                var rows = RunsTable().Where(r => !r.Warm && r.Fps > 0 && !string.IsNullOrEmpty(r.Build) && r.ToolSet == RunTools.Plain && !arch.Contains("X|" + r.Setup) && !arch.Contains("S|" + r.Setup) && (only.Count == 0 || only.Contains(r.Build, StringComparer.OrdinalIgnoreCase))).ToList();
                var past = BuildVersion.Past(rows.Select(r => r.Build)); rows = rows.Where(r => !past.Contains(r.Build)).ToList();
                var list = new List<D>();
                foreach (var g in rows.GroupBy(r => r.Build))
                    foreach (var r in g.Reverse())
                    {
                        var dir = ExportDir(r.Label); var mem = U.Csv(Path.Combine(dir, "memory.csv")); var pc = U.Csv(Path.Combine(dir, "pc-activity.csv"));
                        if (mem.Count == 0 || pc.Count == 0) continue;
                        Func<string, double> pcMean = k => { var v = pc.Where(x => x.ContainsKey(k) && x[k] != "").Select(x => U.D(x[k])).ToList(); return v.Count == 0 ? double.NaN : v.Average(); };
                        var end = mem.Last(); double committed = U.D(end.Get("game_committed_mb")), inRam = U.D(end.Get("game_in_ram_mb"));
                        list.Add(new D { ["build"] = g.Key, ["run"] = r.Label, ["fps"] = r.Fps, ["committed_mb"] = Math.Round(committed), ["in_ram_mb"] = Math.Round(inRam), ["reserved_not_in_ram_mb"] = Math.Round(Math.Max(0, committed - inRam)),
                            ["on_card_mb"] = Math.Round(pcMean("game_vram_mb")), ["card_data_in_pc_ram_mb"] = Math.Round(pcMean("game_shared_gpu_mb")), ["free_ram_end_mb"] = Math.Round(U.D(end.Get("ram_free_mb"))) });
                        break;
                    }
                if (list.Count == 0) return "No plain timed run with memory records.";
                list = list.OrderBy(x => (double)x["in_ram_mb"]).ToList();
                var page = new List<string> { "# Where each build's memory is", "", "MB. In RAM, and reserved but not in RAM, at the end of the run; on the card and the card's data in PC RAM, means of the timed seconds.", "", "| Build | fps | In RAM | Reserved, not in RAM | On the card | Card data in PC RAM | Run |", "|---|---|---|---|---|---|---|" };
                page.AddRange(list.Select(x => $"| {x["build"]} | {x["fps"]:0.0} | {x["in_ram_mb"]:0} | {x["reserved_not_in_ram_mb"]:0} | {x["on_card_mb"]:0} | {(x["card_data_in_pc_ram_mb"] is double shared && double.IsNaN(shared) ? "" : $"{x["card_data_in_pc_ram_mb"]:0}")} | {x["run"]} |"));
                var dirC = Path.Combine(Lab.Export, "Comparisons"); Directory.CreateDirectory(dirC); var pf = Path.Combine(dirC, "ram-breakdown.md"); File.WriteAllLines(pf, page);
                return new D { ["page"] = pf, ["builds"] = list.Cast<object>().ToList() };
            });
            Add("update_changes", "Which update changed what: the parts of a frame that got faster or slower between an old and a new version of a build, each lined up with the lines of the release notes that speak of it. Give two builds (their newest timed runs are used) or two run names. The release notes come from notes, or from release-notes.txt in the new build's folder. Also written as a page in Results\\Comparisons.",
                new[] { "old:string:The old version: a build's folder name or a run's name", "new:string:The new version: a build's folder name or a run's name", "notes:string:The release notes or changelog of the new version, as text" }, new[] { "old", "new" }, a =>
            {
                var all = RunsTable().Where(r => !r.Warm && r.Fps > 0).ToList();
                Func<string, RunRow> pick = n => all.LastOrDefault(r => r.Label == n) ?? NewestOf(all, n);
                var o = pick(S(a, "old")); var nw = pick(S(a, "new"));
                // (builds asked for by name: their newest runs of a test both were in)
                // (and taken in the same way: recordings and another frame timer cost frames of their own)
                string Way(RunRow r) => TestOf(r) + "|" + r.ToolSet + "|" + r.TimedBy;
                if (o != null && nw != null && Way(o) != Way(nw))
                {
                    var of = NewestFirst(all.Where(r => r.Label == S(a, "old") || string.Equals(r.Build, S(a, "old"), StringComparison.OrdinalIgnoreCase)).ToList()).ToList(); var now = all.Where(r => r.Label == S(a, "new") || string.Equals(r.Build, S(a, "new"), StringComparison.OrdinalIgnoreCase)).ToList();
                    nw = NewestFirst(now).FirstOrDefault(n => of.Any(x => Way(x) == Way(n))); if (nw == null) return "These two were never in the same test, taken in the same way, so nothing can be said of the update. Run the same test with both.";
                    o = of.First(x => Way(x) == Way(nw));
                }
                if (o == null || nw == null) return $"No timed run found for '{(o == null ? S(a, "old") : S(a, "new"))}' (a build's folder name or a run's name; list_runs shows them).";
                var om = BuildMap.Metrics(ExportDir(o.Label)); var nm = BuildMap.Metrics(ExportDir(nw.Label)); if (om.Count == 0 || nm.Count == 0) return "One of the two runs has no analysis yet (a run gets it when it ends).";
                string notes = S(a, "notes"); var nf = Path.Combine(Lab.Builds, nw.Build ?? "", "release-notes.txt"); if (notes == null && File.Exists(nf)) notes = U.Read(nf);
                var ch = BuildMap.Changes(om, nm, notes?.Split('\n')); var dir = Path.Combine(Lab.Export, "Comparisons"); Directory.CreateDirectory(dir); var page = Path.Combine(dir, $"update-{Safe(o.Label)}-to-{Safe(nw.Label)}.md");
                File.WriteAllLines(page, BuildMap.ChangesPage(o.Label, nw.Label, o.Fps, nw.Fps, ch, notes != null));
                return new D { ["old_run"] = o.Label, ["new_run"] = nw.Label, ["fps_before"] = o.Fps, ["fps_now"] = nw.Fps, ["timed_with"] = nw.TimedBy, ["tools"] = RunTools.Shown(nw.ToolSet), ["page"] = page, ["release_notes_used"] = notes != null,
                    ["changes"] = ch.Select(c => (object)new D { ["part"] = c.Metric, ["before_ms"] = Math.Round(c.OldMs, 2), ["now_ms"] = Math.Round(c.NewMs, 2), ["change_ms"] = Math.Round(c.ChangeMs, 2), ["release_says"] = c.Notes }).ToList() };
            });

            Add("check_frame_generation", "Finds runs whose frames were partly made up by a frame generator (PresentMon: the game started a new frame only every second or third frame shown; or the build's log says it was on). Such a run goes on a list of its own, never among real results. New runs are checked when they end; this checks the runs already there.",
                new[] { "runs:strings:Only these runs (default: every timed run)" }, null, a =>
            {
                var only = Json.L(a, "runs").Select(x => Convert.ToString(x, U.Inv)).ToList();
                var found = new D(); int n = 0;
                foreach (var r in RunsTable().Where(r => !r.Warm && (only.Count == 0 || only.Contains(r.Label))).Select(r => r.Label).Distinct()) { n++; var g = FrameGen.Check(r); if (g != null) found[r] = g; }
                RunTools.ResetCache();
                return new D { ["checked"] = n, ["frame_generation_on"] = found };
            });
            Add("guard", "The guard on a build of our own: is its newest result worse than a reference's? Compares up to three newest timed runs of each (plain runs, same number of timed seconds): fps, 1% low, stutters, frames shown off the beat, and every part of the frame both measure. Answers ok, worse or better, with each reason; a gap inside what runs differ by is ok. Run it after every change to a build before keeping the change.",
                new[] { "build:string:The build to check (its folder name, or the start of its runs' names)", "reference:string:What it must not be worse than (a build's folder name, or the start of its runs' names)" }, new[] { "build", "reference" }, a =>
            {
                var all = RunsTable().Where(r => !r.Warm && r.Fps > 0 && (r.ToolSet == RunTools.Plain || r.ToolSet == RunTools.SetName(new[] { RunTools.Plain, RunTools.Experiments }))).ToList();
                Func<string, List<RunRow>> pick = n => { var m = all.Where(r => string.Equals(r.Build, n, StringComparison.OrdinalIgnoreCase)).ToList(); if (m.Count == 0) m = all.Where(r => r.Label.StartsWith(n, StringComparison.OrdinalIgnoreCase)).ToList(); return m; };
                var mine = pick(S(a, "build")); var refs = pick(S(a, "reference"));
                if (mine.Count == 0 || refs.Count == 0) return $"No plain timed run found for '{(mine.Count == 0 ? S(a, "build") : S(a, "reference"))}' (a build's folder name or the start of its runs' names; list_runs shows them).";
                // Only like with like (RunKind): the same timed work (seconds, route, input), console mode, frame timer and
                // capture tools as the build's newest run that recorded them; then up to three newest runs of each side.
                var kinds = mine.Concat(refs).Select(r => r.Label).Distinct().ToDictionary(l => l, l => RunKind.Of(l, SavedResult.ReadReport(l), all.Last(r => r.Label == l).TimedBy, all.Last(r => r.Label == l).ToolSet));
                var refused = Guard.Match(mine.Select(r => kinds[r.Label]).ToList(), refs.Select(r => kinds[r.Label]).ToList(), S(a, "build"), S(a, "reference"), out var mineL, out var refsL, out bool leftOut);
                if (refused != null) return refused;
                mine = mine.Where(r => mineL.Contains(r.Label)).ToList(); refs = refs.Where(r => refsL.Contains(r.Label)).ToList();
                Func<string, object> an = l => { try { return Json.Parse(U.Read(Path.Combine(ExportDir(l), "analysis.json"))); } catch { return null; } };
                // (a number a run did not record is left out, never read as 0; none on a side: that check is not known)
                Func<List<RunRow>, string, double> fr = (rs, key) => Guard.AverageOf(rs.Select(r => an(r.Label)).Where(j => j != null).Select(j => Json.S(Json.At(j, "frames"), key)));
                Func<List<RunRow>, double> stutters = rs => Guard.AverageOf(rs.Select(r => an(r.Label)).Where(j => j != null).Select(j => Frames.Stutters(Json.At(j, "frames"))?.ToString(U.Inv)));
                Func<List<RunRow>, double> late = rs => Guard.AverageOf(rs.Select(r => an(r.Label)).Where(j => j != null).Select(j => Json.S(Json.At(j, "frame_delivery"), "off_beat_pct")));
                double fm = Data.OfRuns(mine.Select(r => r.Fps)), fref = Data.OfRuns(refs.Select(r => r.Fps)), spread = Math.Max(refs.Max(r => r.Fps) - refs.Min(r => r.Fps), mine.Max(r => r.Fps) - mine.Min(r => r.Fps));
                var checks = new List<Guard.Check> { Guard.Higher("fps", fm, fref, Math.Max(0.02 * fref, spread)), Guard.Higher("1% low fps", fr(mine, "fps_1pct_low"), fr(refs, "fps_1pct_low"), 0.04 * fr(refs, "fps_1pct_low")),
                    Guard.Lower("stutters", stutters(mine), stutters(refs), 1), Guard.Lower("frames shown off the beat (%)", late(mine), late(refs), 5) };
                var ch = BuildMap.Changes(BuildMap.Metrics(ExportDir(refs.Last().Label)), BuildMap.Metrics(ExportDir(mine.Last().Label)), null);
                foreach (var c in ch.Where(c => Math.Abs(c.ChangeMs) >= 0.3 && Math.Abs(c.ChangeMs) >= 0.05 * Math.Max(c.OldMs, 0.01)).Take(8)) checks.Add(new Guard.Check { What = c.Metric + " (ms)", Mine = c.NewMs, Ref = c.OldMs, Verdict = c.ChangeMs > 0 ? "worse" : "better" });
                string verdict = Guard.Overall(checks); bool same = mine.Count > 0 && refs.Count > 0;
                return new D { ["verdict"] = verdict, ["runs"] = mine.Select(r => (object)r.Label).ToList(), ["reference_runs"] = refs.Select(r => (object)r.Label).ToList(),
                    ["checks"] = checks.Where(c => c.Verdict != null).Select(c => (object)new D { ["what"] = c.What, ["build"] = Math.Round(c.Mine, 2), ["reference"] = Math.Round(c.Ref, 2), ["verdict"] = c.Verdict }).ToList(),
                    ["note"] = (mine.Count < 2 || refs.Count < 2 ? "Only one run on a side: a gap under 3% may be noise. Two or three runs each make the guard sure. " : "") + "The parts of the frame are from the newest run of each." +
                        (leftOut ? " Runs that were not like for like with the build's newest run (other timed seconds, route, input, console, timer or capture tools) were left out." : "") };
            });
            Add("why", "Answers a why-question in a few plain sentences with the numbers behind them, from everything the Test Lab recorded. One run (run): why it got the fps it did, why it stuttered, why it closed. Two (a and b; run names or builds' folder names): why one is slower than the other: the parts of the frame that differ, what each is held back by, the settings and the PC changes between them.",
                new[] { "run:string:One run's name (or a build's folder name: its newest timed run)", "a:string:Or two to compare: the first", "b:string:The second" }, null, a =>
            {
                var all = RunsTable(); Func<string, string> find = n => n == null ? null : (all.LastOrDefault(r => r.Label == n) ?? NewestOf(all, n))?.Label ?? (Directory.Exists(ExportDir(n)) ? n : null);
                Func<string, object> an = l => { try { return Json.Parse(U.Read(Path.Combine(ExportDir(l), "analysis.json"))); } catch { return null; } };
                if (S(a, "run") != null)
                {
                    var l = find(S(a, "run")); if (l == null) return $"No run or build named '{S(a, "run")}'. list_runs gives the names.";
                    var j = an(l); if (j == null) return $"The run '{l}' has no analysis yet (a run gets it when it ends).";
                    return new D { ["run"] = l, ["answer"] = WhyOne(j), ["more"] = Path.Combine(ExportDir(l), "analysis.md") };
                }
                string la = find(S(a, "a")), lb = find(S(a, "b")); if (la == null || lb == null) return S(a, "a") == null || S(a, "b") == null ? "Give run, or both a and b." : $"No run or build named '{(la == null ? S(a, "a") : S(a, "b"))}'. list_runs gives the names.";
                object ja = an(la), jb = an(lb); if (ja == null || jb == null) return "One of the two runs has no analysis yet (a run gets it when it ends).";
                var untimed = new[] { Tuple.Create(la, ja), Tuple.Create(lb, jb) }.Where(x => !(U.D(Json.S(Json.At(x.Item2, "frames"), "fps_median")) > 0)).ToList();
                if (untimed.Count > 0) return new D { ["answer"] = untimed.SelectMany(x => new[] { x.Item1 + " has no fps to compare." }.Concat(WhyOne(x.Item2))).ToList(), ["more"] = Path.Combine(ExportDir(untimed[0].Item1), "analysis.md") };   // (0 fps is not a slow run)
                double fa = U.D(Json.S(Json.At(ja, "frames"), "fps_median")), fb = U.D(Json.S(Json.At(jb, "frames"), "fps_median")); var s = new List<string>();
                string slow = fa <= fb ? la : lb, fast = fa <= fb ? lb : la; object js = fa <= fb ? ja : jb, jf = fa <= fb ? jb : ja; double fs = Math.Min(fa, fb), ff = Math.Max(fa, fb);
                s.Add($"{slow} runs at {fs:0.0} fps and {fast} at {ff:0.0}: {100 * (ff - fs) / ff:0.0}% apart." + (ff - fs < 0.03 * ff ? " That is within what two runs of one build differ by: it may be noise (compare or ab_summary on several runs decides)." : ""));
                var ch = BuildMap.Changes(BuildMap.Metrics(ExportDir(fast)), BuildMap.Metrics(ExportDir(slow)), null);
                var worse = ch.Where(c => c.ChangeMs > 0).Take(4).ToList(); var better = ch.Where(c => c.ChangeMs < 0).Take(2).ToList();
                if (worse.Count > 0) s.Add($"{slow} takes longer at: " + string.Join("; ", worse.Select(c => $"{c.Metric} ({c.NewMs:0.0} against {c.OldMs:0.0} ms)")) + ".");
                if (better.Count > 0) s.Add($"It is quicker at: " + string.Join("; ", better.Select(c => $"{c.Metric} ({c.NewMs:0.0} against {c.OldMs:0.0} ms)")) + ".");
                foreach (var x in new[] { Tuple.Create(slow, js), Tuple.Create(fast, jf) }) if (Json.S(x.Item2, "bottleneck") != null) s.Add($"{x.Item1} is held back by: {Json.S(x.Item2, "bottleneck")} ({Json.S(x.Item2, "bottleneck_evidence")}).");
                foreach (var x in new[] { Tuple.Create(slow, js), Tuple.Create(fast, jf) }) { var odd = Oddities(x.Item2); if (odd.Count > 0) s.Add($"About {x.Item1}'s run: " + string.Join(" ", odd)); }
                Func<string, Dictionary<string, string>> sw = l => U.Lines(Lab.R(l + "-switches.txt")).Where(x => x.Contains("=") && !QueueCheck.Mark(x, "REPO", "EXE", "KIND", "PACK_OK", "FETCH_OK", "MAXSECONDS") && !Regex.IsMatch(x, "^([A-Z]+_(DLSS|FSR)_PATH|[A-Z]+_SHADER_REPLACE)=")).GroupBy(x => x.Substring(0, x.IndexOf('='))).ToDictionary(g => g.Key, g => g.Last().Substring(g.Key.Length + 1));
                try { var sa = sw(la); var sb = sw(lb); var diff = sa.Keys.Union(sb.Keys).Where(k => (sa.TryGetValue(k, out var v1) ? v1 : "(not set)") != (sb.TryGetValue(k, out var v2) ? v2 : "(not set)")).Select(k => $"{k}: {(sa.TryGetValue(k, out var v1) ? v1 : "not set")} against {(sb.TryGetValue(k, out var v2) ? v2 : "not set")}").ToList(); s.Add(diff.Count == 0 ? "They ran with the same settings." : $"Their settings differ ({la} against {lb}), so this is not like for like: " + string.Join("; ", diff.Take(8)) + "."); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                return new D { ["slower"] = slow, ["faster"] = fast, ["answer"] = s, ["more"] = "compare gives every number side by side; best_of_builds and update_changes write pages" };
            });

            Add("read_recording", "Reads a run's recording made after its timed seconds (AFTER=1) again: where the CPU time went, whose code it was, who the game's threads wait for, who took a core from the game, the files read. Then analyses the run again. The raw recording must still be there (the four newest are kept).",
                new[] { "label:string:The run's name" }, new[] { "label" }, a =>
            {
                string l = S(a, "label"); if (Captures.Trace(l + "-after") == null) return $"The run '{l}' has no recording left ({Path.GetFileName(Captures.NewTrace(l + "-after"))}). Queue a run with AFTER=1 to get one.";
                var sw = U.Lines(Lab.R(l + "-switches.txt")); Func<string, string> key = k => sw.Where(x => x.StartsWith(k + "=")).Select(x => x.Substring(k.Length + 1)).LastOrDefault();
                if (key("EXE") == null) return $"The run's settings ({l}-switches.txt) do not name its program.";
                Runner.AfterReadout(l, key("EXE"), key("REPO")); foreach (var n in new[] { "after-cpu.txt", "after-threads.txt" }) if (File.Exists(Lab.R(l + "-" + n))) File.Copy(Lab.R(l + "-" + n), Path.Combine(ExportDir(l), n), true);
                Analysis.Write(ExportDir(l)); return new D { ["label"] = l, ["cpu_readout"] = File.Exists(Lab.R(l + "-after-cpu.txt")), ["thread_lists"] = File.Exists(Lab.R(l + "-after-threads.txt")), ["analysis"] = Path.Combine(ExportDir(l), "analysis.md") };
            });

            Add("builds_inside", "What builds do differently, read from the builds themselves (no test is run): the switches each understands and which only one has; each build's threads (how many, how many work, the groups by name; from its newest run); and, for builds that ship their source, how alike the sources are (which fork is nearest to which) with the files that differ between two. With about, only differing files whose name or changed lines mention that word (a pass that is faster in one build: the code to port). Pages in Results\\Comparisons.",
                new[] { "builds:strings:Builds in Builds\\ (two or more)", "about:string:A word to narrow the differing source files to, such as shadow or reflection" }, new[] { "builds" }, a =>
            {
                var names = (Json.At(a, "builds") as System.Collections.IEnumerable)?.Cast<object>().Select(x => Convert.ToString(x, U.Inv)).Distinct().ToList() ?? new List<string>(); if (names.Count < 2) return "Give two or more different builds (list_builds shows them).";
                foreach (var n in names) if (!Directory.Exists(Path.Combine(Lab.Builds, n))) return $"No build '{n}' in {Lab.Builds} (see list_builds).";
                var dir = Path.Combine(Lab.Export, "Comparisons"); Directory.CreateDirectory(dir); var res = new D();
                var sw = names.ToDictionary(n => n, n => BuildMap.Switches(Path.Combine(Lab.Builds, n), Engine.OfTree(Path.Combine(Lab.Builds, n))?.Env));
                // (a name read from a program can carry one or two stray letters of what follows it: where the shorter name is known, it is that one)
                var known = new HashSet<string>(sw.Values.SelectMany(x => x)); foreach (var n in names) sw[n] = new HashSet<string>(sw[n].Select(x => known.Contains(x.Substring(0, x.Length - 1)) ? x.Substring(0, x.Length - 1) : x.Length > 8 && known.Contains(x.Substring(0, x.Length - 2)) ? x.Substring(0, x.Length - 2) : x));
                var page = Path.Combine(dir, "switches-across-builds.md"); File.WriteAllLines(page, BuildMap.SwitchPage(sw));
                res["switches"] = new D { ["page"] = page, ["count"] = names.ToDictionary(n => n, n => (object)sw[n].Count), ["only_in"] = names.ToDictionary(n => n, n => (object)sw[n].Where(s => sw.Values.Count(v => v.Contains(s)) == 1).OrderBy(s => s).ToList()) };
                var all = RunsTable().Where(r => !r.Warm && r.Fps > 0).ToList();
                res["threads"] = names.ToDictionary(n => n, n => { var r = all.LastOrDefault(x => string.Equals(x.Build, n, StringComparison.OrdinalIgnoreCase)); return r == null ? "no timed run yet" : (object)(BuildMap.ThreadLayout(ExportDir(r.Label)) ?? new D { ["note"] = "the run has no thread list" }); });
                var src = names.ToDictionary(n => n, n => BuildMap.SourceFiles(Path.Combine(Lab.Builds, n))); var withSrc = names.Where(n => src[n].Count > 0).ToList();
                var srcRes = new D { ["builds_with_source"] = withSrc, ["without_source"] = names.Except(withSrc).ToList() };
                if (withSrc.Count >= 2)
                {
                    var alike = new List<object>(); for (int i = 0; i < withSrc.Count; i++) for (int k = i + 1; k < withSrc.Count; k++) alike.Add(new D { ["a"] = withSrc[i], ["b"] = withSrc[k], ["files_unchanged_pct"] = Math.Round(BuildMap.Alike(src[withSrc[i]], src[withSrc[k]]), 1) });
                    srcRes["alike"] = alike; srcRes["nearest"] = withSrc.ToDictionary(n => n, n => (object)withSrc.Where(o => o != n).OrderByDescending(o => BuildMap.Alike(src[n], src[o])).First());
                    string A = withSrc[0], B = withSrc[1], about = S(a, "about"); var sa = src[A]; var sb = src[B];
                    Func<string, bool> fits = f => about == null || f.IndexOf(about, StringComparison.OrdinalIgnoreCase) >= 0;
                    srcRes["between"] = $"{A} and {B}"; srcRes["changed_files"] = sa.Keys.Where(f => sb.ContainsKey(f) && sb[f] != sa[f] && fits(f)).OrderBy(f => f).Take(200).ToList();
                    srcRes["only_in_" + A] = sa.Keys.Where(f => !sb.ContainsKey(f) && fits(f)).OrderBy(f => f).Take(200).ToList(); srcRes["only_in_" + B] = sb.Keys.Where(f => !sa.ContainsKey(f) && fits(f)).OrderBy(f => f).Take(200).ToList();
                }
                else srcRes["note"] = "Fewer than two of these builds ship their source, so the sources cannot be compared. Prebuilt builds are compared by switches and threads only.";
                res["source"] = srcRes;
                // The parts each build brings (by version) where they differ, and how each program was made.
                var bun = names.ToDictionary(n => n, n => BuildMap.Bundled(Path.Combine(Lab.Builds, n)));
                res["bundled_parts"] = bun.Values.SelectMany(b => b.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k).Where(k => names.Select(n => bun[n].TryGetValue(k, out var bv) ? bv : "").Distinct().Count() > 1).ToDictionary(k => k, k => (object)names.ToDictionary(n => n, n => (object)(bun[n].TryGetValue(k, out var bv) ? bv : "not there")));
                Func<string, string> exeOf = n => Engine.FindExe(Path.Combine(Lab.Builds, n));
                res["how_built"] = names.ToDictionary(n => n, n => (object)BuildMap.HowBuilt(Path.Combine(Lab.Builds, n), exeOf(n)));
                // The game's own imported functions each build supplies: where builds differ is where one replaces the game's call another leaves alone.
                var gexe = GameHooks.GameExe(Lab.GameDir);
                var gameImports = gexe == null ? null : GameHooks.Imports(gexe);
                if (gexe == null) res["hooks"] = "the game's program was not found in " + Lab.GameDir;
                else if (gameImports.Count == 0) res["hooks"] = Path.GetFileName(gexe) + " is not a whole Windows program: it names no imported functions";
                else
                {
                    // (the C runtime the game loads as it is: every build uses the real one, so it says nothing about hooks)
                    var fns = gameImports.Where(x => !System.Text.RegularExpressions.Regex.IsMatch(x, @"^(api-ms-win-crt|vcruntime|msvcp|ucrtbase|concrt|vccorlib)")).Select(x => x.Substring(x.IndexOf('!') + 1)).Distinct().ToList();
                    var sup = names.ToDictionary(n => n, n => exeOf(n) is string e ? GameHooks.Supplied(e, fns) : null);
                    var differ = fns.Where(f => sup.Values.Where(v => v != null).Select(v => v.Contains(f)).Distinct().Count() > 1).OrderBy(f => f).ToList();
                    var hp = Path.Combine(dir, "hooks-across-builds.md");
                    File.WriteAllLines(hp, new[] { "# The game's functions each build supplies", "", $"The game imports {fns.Count} functions by name. A tick: the build's program has that name (it answers the call itself). Only the functions where builds differ.", "", "| function | " + string.Join(" | ", names) + " |", "|---|" + string.Concat(names.Select(n => "---|")) }
                        .Concat(differ.Select(f => "| " + f + " | " + string.Join(" | ", names.Select(n => sup[n] == null ? "?" : sup[n].Contains(f) ? "yes" : "")) + " |")));
                    res["hooks"] = new D { ["page"] = hp, ["game_imports"] = fns.Count, ["supplied"] = names.ToDictionary(n => n, n => sup[n] == null ? "program not found" : (object)sup[n].Count), ["differ"] = differ.Take(300).ToDictionary(f => f, f => (object)names.Where(n => sup[n] != null && sup[n].Contains(f)).ToList()) };
                }
                return res;
            });

            Add("recordings_storage", "The storage limit for raw recordings (the system's recorder, AMD's profiler, crash dumps): the limit, what is used now, the free space, and the files. The Test Lab keeps under the limit by itself: before each recording it deletes the oldest ones, and a recording that cannot fit is skipped and the run says so. With limit_gb, sets the limit (2 to 500 GB; the CaptureBudgetGB setting).",
                new[] { "limit_gb:integer:A new limit in GB" }, null, a =>
            {
                if (Json.At(a, "limit_gb") != null) { int g = I(a, "limit_gb", 0); if (g < 2 || g > 500) return "limit_gb must be 2 to 500."; Lab.Set("CaptureBudgetGB", g.ToString()); }
                return Captures.Status();
            });

            Add("note_run", "Writes a note on a run (why it was made, what was odd about it). The note shows at the top of the run's analysis and in get_run. An empty note removes it.", new[] { "label:string:The run's name", "note:string:The note, in plain words" }, new[] { "label" }, a =>
            {
                var l = S(a, "label"); var dir = ExportDir(l); if (!Directory.Exists(dir)) return $"No run named '{l}' has a folder yet. list_runs gives the names of the runs there are.";
                var f = Path.Combine(dir, "note.txt"); var note = (S(a, "note") ?? "").Trim();
                if (note == "") { if (File.Exists(f)) File.Delete(f); return new D { ["label"] = l, ["note"] = null }; }
                File.WriteAllText(f, note); return new D { ["label"] = l, ["note"] = note, ["file"] = f };
            });

            Add("export_run", "One file to share a run: a .zip with its analysis (text and data), charts, frame times, PC activity, settings and pictures. The game's own log is left out unless with_log is true (it can hold folder names of this PC). Kept in Results\\Shared.", new[] { "label:string:The run's name", "with_log:boolean:Also the game's own log" }, new[] { "label" }, a =>
            {
                var l = S(a, "label"); var dir = ExportDir(l); if (!Directory.Exists(dir)) return $"No run named '{l}' has a folder yet. list_runs gives the names of the runs there are.";
                var shared = Path.Combine(Lab.Export, "Shared"); Directory.CreateDirectory(shared); var zip = Path.Combine(shared, Safe(l) + ".zip"); var part = zip + ".part"; File.Delete(part);
                int n = 0; var asked = BugReport.AskedOf(l);   // (a name given in a setting, such as the gamertag, stays here wherever it was written)
                using (var z = System.IO.Compression.ZipFile.Open(part, System.IO.Compression.ZipArchiveMode.Create))
                    foreach (var f in Directory.GetFiles(dir).Where(f => (B(a, "with_log") || !Regex.IsMatch(Path.GetFileName(f), "(?i)^(game-log|build-log|crash)\\.")) && !f.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (Regex.IsMatch(f, @"(?i)\.(md|json|csv|txt|html?)$")) using (var w = new StreamWriter(z.CreateEntry(Path.GetFileName(f)).Open())) w.Write(BugReport.ForSharing(File.ReadAllText(f), asked));
                        else System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, f, Path.GetFileName(f)); n++;
                    }
                File.Move(part, zip, true);   // (whole, or the earlier one stays)
                return new D { ["file"] = zip, ["files_inside"] = n, ["mb"] = Math.Round(new FileInfo(zip).Length / 1048576.0, 1) };
            });

            Add("open_capture", "Opens a run's raw recording in the program made for it: " + (OnLinux ? "a Linux recording in Hotspot, or without it in Firefox' profiler in the browser" : "the Windows recording in Windows Performance Analyzer, an AMD capture in Radeon GPU Profiler") + ". On this PC's screen, for a person to look at.", new[] { "label:string:The run's name", "kind:string:wpr, rgp or after_wpr (default: the first there is)" }, new[] { "label" }, a =>
            {
                var caps = Report.Captures(S(a, "label")); if (caps.Count == 0) return $"The run '{S(a, "label")}' has no raw recording (queue it with AFTER=1, or with the WPR tool on).";
                string kind = S(a, "kind") ?? caps.Keys.First(); if (!caps.ContainsKey(kind)) return $"No '{kind}' recording for this run. There is: {string.Join(", ", caps.Keys)}.";
                var file = Convert.ToString(caps[kind]); var viewer = file.EndsWith(".perf") ? global::Ltl.Tools.TraceViewer() : null;   // (a Linux recording: no program is set to open it, so its viewer is named here)
                if (file.EndsWith(".perf") && viewer == null) return Captures.OpenFile("wpr", file);
                Process.Start(viewer != null ? new ProcessStartInfo(viewer) { ArgumentList = { file } } : new ProcessStartInfo(file) { UseShellExecute = true }); return new D { ["opened"] = file, ["what"] = Report.CaptureName(kind, file) };
            });
        }
    }
}
