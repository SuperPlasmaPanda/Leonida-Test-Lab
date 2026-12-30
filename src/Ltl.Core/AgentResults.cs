// The tools that read: what the Lab is doing, its builds, boards and runs, and everything one run left behind.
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
        static void DefineResults()
        {
            Add("lab_guide", "How the Leonida Test Lab works for an agent: folders, how a benchmark is run and measured, every queue key, the iteration loop. Read this first.", null, null,
                a => TextOf(Path.Combine(Lab.Root, "AGENTS.md"), 400000) ?? "AGENTS.md is missing beside the Test Lab.");

            Add("preflight", "Run this before leaving a batch alone: checks every queued test (or the files in 'folder') and the PC, and lists what would go wrong while nobody is there. ok is true when nothing would.", new[] { "folder:string:A folder of queue files to check instead of the queue (full path)" }, null, a =>
            {
                var files = S(a, "folder") != null ? Lab.QueueFiles(S(a, "folder")) : QueueFiles(); var bad = new List<string>(); var notes = new List<string>();
                if (S(a, "folder") != null && !Directory.Exists(S(a, "folder"))) return $"No folder '{S(a, "folder")}'. Give the full path of a folder of queue files, or nothing to check the queue.";
                var groups = new Dictionary<string, List<Tuple<string, string>>>(StringComparer.OrdinalIgnoreCase);
                var fetched = new HashSet<string>(files.Select(f => U.Lines(f)).Where(l => U.Key(l, "FETCH") != null).Select(l => U.Key(l, "REPO") ?? ""), StringComparer.OrdinalIgnoreCase);   // (a folder one of the tests downloads: not there yet, and no fault)
                foreach (var f in files)
                {
                    var l = U.Lines(f); if (l.Length == 0) { bad.Add($"{Path.GetFileName(f)}: the file is empty"); continue; }
                    var probs = QueueCheck.Problems(l, out var qn); foreach (var x in probs) bad.Add($"{l[0]}: {x}"); foreach (var x in qn) notes.Add($"{l[0]}: {x}");
                    // (a path in any line must exist, or the game starts without that file)
                    foreach (var x in l.Skip(1)) { var v = QueueCheck.Value(x); if (v != null && Regex.IsMatch(v, OnLinux ? "^/[^/]" : @"^[A-Za-z]:\\") && !fetched.Contains(v) && !File.Exists(v) && !Directory.Exists(v)) bad.Add($"{l[0]}: {QueueCheck.Key(x)} points at {v}, which is not there"); }
                    // (tests run with frame generation off, FrameGenOff, unless a test turns it on itself)
                    foreach (var x in l.Skip(1)) if (FrameGenOff.Key(QueueCheck.Key(x)) && !FrameGenOff.Off(QueueCheck.Value(x))) notes.Add($"{l[0]}: {x} turns frame generation on: its fps counts frames the game never drew, so it goes on a list of its own");
                    // (the tests of one build must have the same game settings, or their results cannot be compared)
                    string exe = l.Skip(1).Where(x => x.StartsWith("EXE=") || x.StartsWith("REPO=")).OrderBy(x => x).FirstOrDefault() ?? "";
                    string set = string.Join("\n", l.Skip(1).Where(x => (QueueCheck.GameSetting(x) || QueueCheck.PassedAsIs(QueueCheck.Key(x) ?? "") || Regex.IsMatch(x, "^(ARGS|GUARD|HOME)=")) && !Regex.IsMatch(x, "^[A-Z]+_(INPUT_SCRIPT|PAR_INPUT_UNTIL_DRAWS)=")).OrderBy(x => x, StringComparer.Ordinal));
                    if (!groups.ContainsKey(exe)) groups[exe] = new List<Tuple<string, string>>();
                    // (an A/B set, a fair A/B test and an exploration differ on purpose)
                    if (!RunTools.Experiment(l[0]) && !Regex.IsMatch(U.Key(l, "WHY") ?? "", @"^\s*(Fair )?A/B\b|^Settings explorer: ")) groups[exe].Add(Tuple.Create(l[0], set));
                }
                foreach (var g in groups.Values) foreach (var x in g.Skip(1)) if (x.Item2 != g[0].Item2)
                {
                    var d = x.Item2.Split('\n').Except(g[0].Item2.Split('\n')).Concat(g[0].Item2.Split('\n').Except(x.Item2.Split('\n'))).Take(4);
                    bad.Add($"{x.Item1} and {g[0].Item1} are the same build with different game settings ({string.Join(", ", d)}): their numbers will not be like for like");
                }
                try { var drive = Os.Name == "Linux" ? "the disk with " + Lab.Results : Path.GetPathRoot(Lab.Results); var free = new DriveInfo(Lab.Results).AvailableFreeSpace / 1073741824.0; if (free < 15) bad.Add($"only {free:0} GB free on {drive}: a batch can fill it (15 GB or more is safe)"); else notes.Add($"{free:0} GB free on {drive}"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (!WindowOpen()) bad.Add(Os.Name == "Linux" ? "nothing runs the tests now: start `ltl run`, or open the Test Lab's window" : "the Test Lab's window is not open: tests only run while it is");
                if (PausedFiles().Length > 0) bad.Add($"{PausedFiles().Length} tests are paused: they do not start until the queue is resumed");
                if (U.GameRunning()) notes.Add("a game is running now: the queue waits until it is closed");
                if (Os.Helper.PresentMon() == null) bad.Add(FrameTimer.Name + " is not on this PC: runs cannot be timed");
                if (files.Length == 0) notes.Add("nothing is queued");
                return new D { ["ok"] = bad.Count == 0, ["tests_checked"] = files.Length, ["builds"] = groups.Count, ["problems"] = bad, ["notes"] = notes };
            });

            Add("lab_status", "What the Test Lab is doing now: whether its window is open (tests only run while it is), the run going on and its phase, the queue, pauses, and the latest events.", new[] { "events:integer:How many recent events to include (default 25)" }, null, a =>
            {
                var cur = CurrentRun(); var q = QueueFiles(); var p = PausedFiles(); bool open = WindowOpen();
                return new D { ["window_open"] = open, ["runner_running"] = open, ["game_running"] = U.GameRunning(), ["current_run"] = cur, ["current_phase"] = cur != null ? Status(cur) : null,
                    ["paused"] = p.Length > 0 && q.Length == 0, ["pc_jobs"] = PcTurns.Look().Turns.Select(t => t.Told()).ToList(), ["person"] = Person(),
                    ["queued"] = q.Select(f => { var l = U.Lines(f); return new D { ["file"] = Path.GetFileName(f), ["label"] = l.Length > 0 ? l[0] : "", ["why"] = U.Key(l, "WHY") ?? "" }; }).ToList(),
                    ["paused_items"] = p.Select(Path.GetFileName).ToList(), ["recent_events"] = U.Tail(Lab.R("runner-events.txt"), I(a, "events", 25)),
                    ["selected_build"] = File.Exists(Lab.R("selected-build.txt")) ? U.First(Lab.R("selected-build.txt")) : null,
                    ["playing"] = open ? Playing(cur) : null, ["tests_waiting"] = WaitNote(), ["folders"] = Folders() };
            });

            Add("list_builds", "Every build in the Builds folder: its path (edit its source there), source code or a ready victory.exe, where it came from, and its results so far (best_series_x and best_series_s: deck spins only, of the newest kind; compare only those with the same timed_seconds and locked).", null, null, a =>
            {
                var runs = RunsTable(); var l = new List<object>();
                if (Directory.Exists(Lab.Builds)) foreach (var d in Directory.GetDirectories(Lab.Builds).Where(x => !Path.GetFileName(x).StartsWith("_")).OrderBy(x => x))   // (_download-...: one that is still coming)
                {
                    bool src = File.Exists(Path.Combine(d, "Cargo.toml")); var name = Path.GetFileName(d); var o = Origin(d);
                    var mine = runs.Where(r => r.Build == name && !r.Warm && !r.Profiled).ToList(); var spins = mine.Where(r => !r.Flown).ToList();   // (a flight's fps is no deck spin's)
                    // (of the newest kind of deck spin only: older ones had emptier streets or another length, and read higher)
                    Func<string, object> best = c => { var v = SpinLength.LikeNewest(spins.Where(r => r.Console == c), r => r.Spin); return v.Count > 0 ? new D { ["fps"] = v.Max(r => r.Fps), ["timed_seconds"] = v[0].Spin.Seconds, ["locked"] = v[0].Spin.Locked } : null; };
                    l.Add(new D { ["name"] = name, ["path"] = d, ["kind"] = src ? "source (built by the runner)" : "ready exe", ["engine"] = Engine.OfTree(d).Name, ["built"] = File.Exists(Engine.OfTree(d).Built(d)),
                        ["source"] = o["source"], ["commit"] = o["commit"], ["measured_runs"] = mine.Count, ["best_series_x"] = best("series-x"), ["best_series_s"] = best("series-s") });
                }
                return l;
            });

            Add("route_leaderboard", "Rank the benchmark (board \"Route / benchmark / ...\": the camera flight, a street at night, the deck spin, a road and the coast in one run) and the camera flights flown on their own, separately by route, input, console and tools. Legacy records use saved names and settings.", null, null, a =>
            {
                var arch = Data.Archived();   // (setups hidden from the leaderboards stay out here too)
                var flights = RunsTable().Where(r => !r.Warm && r.Flown && !arch.Contains((r.Console == "series-s" ? "S" : "X") + "|" + r.Setup) && !r.ToolSet.Contains(RunTools.GenFrames)
                    && RunQuality.Check(null, 0, false, RouteResult.Parse(r.Result)) == null)
                    .Select(r => new { Row = r, Board = Measurement.RouteBoard(r.Label, r.ToolSet) }).Where(x => x.Board != null);
                return flights.GroupBy(x => new { x.Board, x.Row.Console }).Select(g => new D
                {
                    ["board"] = g.Key.Board, ["console"] = g.Key.Console,
                    ["setups"] = g.Select(x => x.Row).GroupBy(r => new { r.Build, r.Setup }).Select(s =>
                    {
                        var lo = s.Where(r => r.Low != null).Select(r => r.Low.Value).ToList();
                        return new D
                        {
                            ["build"] = s.Key.Build, ["setup"] = s.Key.Setup, ["median_fps"] = Data.OfRuns(s.Select(r => r.Fps)),
                            ["low"] = lo.Count > 0 ? (object)Data.OfRuns(lo) : null, ["runs"] = s.Count(), ["labels"] = s.Select(r => r.Label).ToArray()
                        };
                    }).OrderByDescending(s => (double)s["median_fps"]).ToArray()
                }).ToArray();
            });
            Add("leaderboard", "The deck spin's leaderboard, run on its own (the benchmark and the camera flights: route_leaderboard): every setup (a name with its repeat runs) ranked by median fps, with the 1% low, as the window shows it. Compare only setups with the same timed_seconds and the same locked (true: cars, people, wind, clouds and time were the same as in every other run; false: the older version of the test) and the same motion_blur_off (false: it was on, or an older result that doesn't say). There is one leaderboard per set of capture tools the runs used (captures cost frames: only like is compared with like); plain runs (no capture tools) by default. Warm-ups are left out.", new[] { "console:string:series-x, series-s or all (default all)", "tools:string:The set of capture tools: none (default: plain runs), all (every set, each setup with its tool_set), or a set as tool_sets lists it, e.g. WPR or WPR + RGP", "limit:integer:Most setups per console (default 30)", "search:string:Only setups with this text in their name, build or note", "archived:boolean:Include archived setups (left out by default)" }, null, a =>
            {
                var c = S(a, "console") ?? "all"; int lim = I(a, "limit", 30); var o = new D(); var notes = Data.Notes(); var arch = Data.Archived(); bool all = B(a, "archived"); var find = S(a, "search");
                o["usual_noise_fps"] = Math.Round(TypicalNoise(), 2);
                var rows = RunsTable().Where(r => !r.Flown && !r.Warm && !Regex.IsMatch(r.Label, "prewarm|profile|nsys") && !Regex.IsMatch(r.Why, "first play|first start")).ToList();
                var sets = rows.Select(r => r.ToolSet).Distinct().OrderBy(x => x == "" ? "" : "~" + x).ToList();
                o["tool_sets"] = sets.Select(x => (object)new D { ["tools"] = RunTools.Shown(x), ["runs"] = rows.Count(r => r.ToolSet == x) }).ToList();
                var want = (S(a, "tools") ?? "none").Trim(); bool every = want.Equals("all", StringComparison.OrdinalIgnoreCase);
                string pick = every ? null : want == "" || want.Equals("none", StringComparison.OrdinalIgnoreCase) || want.Equals(RunTools.Shown(RunTools.Plain), StringComparison.OrdinalIgnoreCase) ? RunTools.Plain : sets.FirstOrDefault(x => x.Equals(want, StringComparison.OrdinalIgnoreCase)) ?? RunTools.SetName(want.Split('+').Select(x => x.Trim()));
                o["tools"] = every ? "all" : RunTools.Shown(pick);
                if (!every) rows = rows.Where(r => r.ToolSet == pick).ToList();
                foreach (var m in new[] { "series-x", "series-s" })
                {
                    if (c != "all" && c != m) continue;
                    o[m] = rows.Where(r => r.Console == m).GroupBy(r => r.ToolSet + "|" + r.Setup + "|" + r.Spin + "|" + r.Picture).Select(g =>
                    {
                        var lo = g.Where(r => r.Low != null).Select(r => r.Low.Value).ToList();
                        return new D { ["setup"] = g.First().Setup, ["test"] = "deck spin", ["tool_set"] = RunTools.Shown(g.First().ToolSet), ["build"] = g.First().Build, ["picture_size"] = g.First().Picture.Size, ["upscaler"] = g.First().Picture.Upscaler, ["median_fps"] = Math.Round(Data.OfRuns(g.Select(r => r.Fps)), 2), ["best_fps"] = g.Max(r => r.Fps),
                            ["median_1pct_low"] = lo.Count > 0 ? (object)Math.Round(Data.OfRuns(lo), 2) : null, ["runs"] = g.Count(), ["timed_seconds"] = g.First().Spin.Seconds, ["locked"] = g.First().Spin.Locked, ["motion_blur_off"] = !g.First().Spin.MayBlur, ["labels"] = g.Select(r => r.Label).ToList(), ["timed_by"] = g.First().TimedBy,
                            ["noise_fps"] = Data.Sd(g.Select(r => r.Fps)) is double sd ? (object)Math.Round(sd, 2) : null, ["note"] = notes.TryGetValue((m == "series-s" ? "S|" : "X|") + g.First().Setup, out var nt) ? nt : null, ["archived"] = arch.Contains((m == "series-s" ? "S|" : "X|") + g.First().Setup) };
                    }).Where(d => (all || !(bool)d["archived"]) && (find == null || ((string)d["setup"] + " " + d["build"] + " " + d["note"]).IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0)).OrderByDescending(d => (bool)d["locked"]).ThenByDescending(d => (bool)d["motion_blur_off"]).ThenByDescending(d => (double)d["median_fps"]).Take(lim).ToList();
                }
                return o;
            });

            Add("list_runs", "Runs, newest first, with the test (benchmark, deck spin or camera flight, and which flight: only the same test compares), fps, 1% low, console, build and result. Filter by build or setup name. include_unmeasured adds the 80 newest that fit and were not counted.", new[] { "build:string:Only runs of this build (folder name)", "setup:string:Only runs whose name starts with this", "limit:integer:Most runs (default 40)", "include_unmeasured:boolean:Also runs that did not finish or were not counted" }, null, a =>
            {
                var rows = RunsTable(); string b = S(a, "build"), s = S(a, "setup");
                if (b != null) rows = rows.Where(r => r.Build == b).ToList(); if (s != null) rows = rows.Where(r => r.Label.StartsWith(s)).ToList();
                var outp = rows.Skip(Math.Max(0, rows.Count - I(a, "limit", 40))).Reverse().Select(r => (object)new D { ["label"] = r.Label, ["setup"] = r.Setup, ["build"] = r.Build, ["console"] = r.Console, ["when"] = r.When, ["fps"] = r.Fps, ["low"] = r.Low, ["timed_by"] = r.TimedBy, ["test"] = Measurement.RouteBoard(r.Label, r.ToolSet) is string on && on.StartsWith("Route / benchmark / ") ? "benchmark" : r.Flown ? "camera flight" : "deck spin", ["flight"] = r.Flown ? Measurement.RouteBoard(r.Label, r.ToolSet) : null, ["result"] = r.Result, ["warm"] = r.Warm, ["profiled"] = r.Profiled, ["tool_set"] = RunTools.Shown(r.ToolSet), ["why"] = r.Why }).ToList();
                if (!B(a, "include_unmeasured")) return outp;
                var have = new HashSet<string>(rows.Select(r => r.Label));
                var extra = new DirectoryInfo(Lab.Results).GetFiles("*-status.txt").OrderByDescending(f => f.LastWriteTime).Select(f => new { L = f.Name.Substring(0, f.Name.Length - 11), f })
                    .Where(x => !have.Contains(x.L) && (b == null || Data.Info(x.L).Build == b) && (s == null || x.L.StartsWith(s))).Take(80).Select(x => (object)new D { ["label"] = x.L, ["status"] = Status(x.L), ["when"] = x.f.LastWriteTime.ToString("s") }).ToList();
                return new D { ["measured"] = outp, ["not_measured"] = extra };
            });

            Add("get_run", "Everything about one run: its result, frame-time statistics (PresentMon), its settings, the summary the Test Lab wrote (run.md), warnings, and the paths of all its files.", new[] { "label:string:The run's name" }, new[] { "label" }, a =>
            {
                var l = S(a, "label"); var dir = ExportDir(l); var info = Data.Info(l);
                var saved = SavedResult.FromReport(SavedResult.ReadReport(l));
                if (saved == null && Status(l) == null && !File.Exists(Lab.R(l + "-switches.txt")) && !File.Exists(Lab.R(l + "-presentmon.csv"))) return $"No run named '{l}'. list_runs gives the names of the runs there are.";
                return new D { ["label"] = l, ["status"] = saved?.Result ?? Status(l), ["info"] = new D { ["console"] = info.Mode == "S" ? "series-s" : "series-x", ["build"] = saved?.Build ?? info.Build, ["why"] = info.Why },
                    ["tool_set"] = RunTools.Shown(RunTools.Of(l)), ["tools"] = File.Exists(Lab.R(l + "-tools.txt")) ? RunTools.ToolsFile(l).Where(kv => kv.Key != "set").ToDictionary(kv => kv.Key, kv => (object)kv.Value) : null, ["captures"] = Report.Captures(l),
                    ["frames"] = saved == null ? (object)(RouteResult.Parse(Status(l))?.Stats() ?? Frames.Stats(Lab.R(l + "-presentmon.csv"))) : saved.Frames,
                    ["parts"] = SavedResult.PlacesOf(l), ["counted"] = saved == null ? null : (object)saved.Counted, ["busiest_game_threads"] = U.Csv(Lab.R(l + "-threads.csv")).Take(10).Select(t => (object)new D { ["thread"] = t.Get("name") != "" ? t.Get("name") : "thread " + t.Get("thread_id"), ["average_pct_of_one_core"] = U.D(t.Get("average_pct_of_one_core")), ["highest_pct"] = U.D(t.Get("highest_pct")) }).ToList(), ["settings"] = TextOf(Lab.R(l + "-switches.txt"), 20000), ["run_md"] = TextOf(Path.Combine(dir, "run.md"), 30000),
                    ["warnings"] = TextOf(Path.Combine(dir, "game-warnings.txt"), 12000),
                    ["export_folder"] = Directory.Exists(dir) ? dir : null, ["note"] = File.Exists(Path.Combine(dir, "note.txt")) ? U.Read(Path.Combine(dir, "note.txt")).Trim() : null, ["crash_record"] = File.Exists(Lab.R(l + "-crash.txt")) ? U.Read(Lab.R(l + "-crash.txt")) : null,
                    ["files"] = Directory.GetFiles(Lab.Results, l + "*").Where(f => Regex.IsMatch(Path.GetFileName(f), "^" + Regex.Escape(l) + "([-.]|$)")).ToList() };
            });

            Add("get_frame_detail", "The full frame-time breakdown of a run (frames.md): every PresentMon number with its meaning, the spread, second by second CPU/GPU/power, every stutter with its cause.", new[] { "label:string:The run's name", "max_chars:integer:Cut after this many characters (default 60000)" }, new[] { "label" },
                a => TextOf(Path.Combine(ExportDir(S(a, "label")), "frames.md"), I(a, "max_chars", 60000)) ?? $"No frames.md for {S(a, "label")}.");

            Add("compare", "Two setups (or two runs) side by side: every number of each (fps, lows, frame times, stutters, CPU and GPU busy, PC activity), the difference in %, which is better, and the settings that differ. Names as on the leaderboard, or run names.", new[] { "a:string:First setup or run", "b:string:Second setup or run" }, new[] { "a", "b" }, a =>
            {
                var left = RowOf(S(a, "a")); var right = RowOf(S(a, "b"));
                // (the numbers, the settings and the verdict are all of the same runs: those of their newest fair A/B test, where there is one)
                Setup one = left, two = right; bool fair = left != null && right != null && Setups.Judged(ref one, ref two);
                string sa = left == null ? null : CompareExport.Spec(S(a, "a"), left.Mode, one.Labels);
                string sb = right == null ? null : CompareExport.Spec(S(a, "b"), right.Mode, two.Labels);
                if (sa == null || sb == null) return $"Not found: {string.Join(", ", new[] { sa == null ? S(a, "a") : null, sb == null ? S(a, "b") : null }.Where(x => x != null))} (use leaderboard or list_runs for names).";
                var mismatch = Setups.ComparisonMismatch(one, two);
                var x = CompareExport.Load(sa); var y = CompareExport.Load(sb);
                var nums = CompareExport.Rows.Select(d => CompareExport.Row(x, y, d, mismatch == null)).Where(r => r != null).Select(r => (object)new D { ["number"] = r[0], ["a"] = r[1], ["b"] = r[2], ["b_vs_a"] = r[3], ["better"] = r[4] }).ToList();
                var keys = x.Settings.Keys.Concat(y.Settings.Keys).Distinct().OrderBy(k => k);
                Func<Dictionary<string, string>, string, string> g = (d, k) => d.TryGetValue(k, out var v) ? v : null;
                return new D { ["a"] = S(a, "a"), ["b"] = S(a, "b"), ["a_runs"] = x.Runs.Select(r => r.Label).ToList(), ["b_runs"] = y.Runs.Select(r => r.Label).ToList(), ["numbers"] = nums,
                    ["settings_that_differ"] = keys.Where(k => g(x.Settings, k) != g(y.Settings, k)).Select(k => (object)new D { ["setting"] = k, ["a"] = g(x.Settings, k), ["b"] = g(y.Settings, k) }).ToList(),
                    ["settings_that_differ_in_the_game"] = HeldSettings.Between(one.Labels, two.Labels, out var unread).Select(o => (object)new D { ["setting"] = o.Name, ["a"] = o.A, ["b"] = o.B }).ToList(), ["game_settings_not_read"] = unread,
                    ["verdict"] = Setups.VerdictOf(left, right, out var realGap),
                    ["tool_sets"] = new D { ["a"] = RunTools.Shown(left.Tools), ["b"] = RunTools.Shown(right.Tools) },
                    ["like_for_like"] = mismatch == null, ["only_the_fair_ab_runs"] = fair,
                    ["note"] = "Confidence uses the mean of repeated run medians. Allow at least three independent runs per setup. Use fair_ab_test to alternate runs." };
            });

            Add("get_analysis", "The advanced analysis of one run (analysis.md): memory through the whole run, every logical CPU, the game's threads, the graphics card, disk and paging, where a frame goes by the build's own log (frame-parts.csv), shaders still being built, whether the picture is like for like (resolution, DLSS, frame generation), why a game closed, Tracy sections. Charts are analysis-*.png in the run's folder; the same numbers are in analysis.json.", new[] { "build:string:The results folder name (Results\\<build>)", "run:string:r1, r2, warm... (default: the newest)", "category:string:Only this category: Summary, Frames, CPU, Memory and disk, Graphics card, Inside the frame, Picture, Problems, Tracy, Setup (default: all)", "format:string:md (default) or json (the same parts as data: columns and rows)", "max_chars:integer:Cut the answer at this many characters" }, new[] { "build" },
                a =>
                {
                    var bd = Path.Combine(Lab.Export, S(a, "build")); if (!Directory.Exists(bd)) return "No results folder for that build.";
                    var rn = S(a, "run"); var rd = !string.IsNullOrEmpty(rn) ? Path.Combine(bd, rn) : Directory.GetDirectories(bd).Where(d => File.Exists(Path.Combine(d, "run.json"))).OrderByDescending(d => { try { return Json.S(Json.Parse(U.Read(Path.Combine(d, "run.json"))), "started") ?? ""; } catch { return ""; } }, StringComparer.Ordinal).FirstOrDefault();   // (by when it ran: a note or an analysis changes the folder's time)
                    if (rd == null || !File.Exists(Path.Combine(rd, "run.json"))) return "No such run.";
                    Analysis.Write(rd); var cat = S(a, "category"); int max = I(a, "max_chars", 60000); string outp;
                    if (S(a, "format") == "json")
                    {
                        var j = Json.Parse(U.Read(Path.Combine(rd, "analysis.json"))); object pick = j;
                        if (cat != null) pick = Json.L(j, "categories").FirstOrDefault(c => string.Equals(Json.S(c, "category"), cat, StringComparison.OrdinalIgnoreCase)) ?? (object)"No such category in this run.";
                        if (pick is string ps) return ps;
                        // (data as data: never cut in the middle. Too much at once: by category)
                        bool whole = Json.Write(pick).Length <= max;
                        return new D { ["analysis"] = whole ? pick : null, ["too_long"] = whole ? null : "Longer than max_chars. Ask for one category, or a larger max_chars.", ["categories"] = Json.L(j, "categories").Select(c => (object)Json.S(c, "category")).ToList(),
                            ["folder"] = rd, ["files"] = "analysis.md, analysis.json, analysis-*.png, frame-parts.csv, log-metrics.csv, thread-waits.csv, memory.csv, pc-activity.csv, frametimes.csv" };
                    }
                    else
                    {
                        outp = U.Read(Path.Combine(rd, "analysis.md"));
                        if (cat != null) { var m = System.Text.RegularExpressions.Regex.Match(outp, @"(?ims)^# " + System.Text.RegularExpressions.Regex.Escape(cat) + @"\s*$(.*?)(?=^# |\z)"); outp = m.Success ? "# " + cat + m.Groups[1].Value : "No such category in this run. Categories: " + string.Join(", ", Analysis.Categories); }
                    }
                    if (outp.Length > max) outp = outp.Substring(0, max) + "\n[cut]";
                    return outp + "\nFolder: " + rd + "\nFiles: analysis.md, analysis.json, analysis-*.png, frame-parts.csv, log-metrics.csv, thread-waits.csv, memory.csv, pc-activity.csv, frametimes.csv";
                });
            Add("get_play_log", "The log of a game started with Play: auto-scorecard (driving FPS range, 99th frametime, VRAM/RAM peak, dropped draws, slow compiles, active switches), how it was started, errors, and tail lines. The last 5 of each build are kept.", new[] { "build:string:Only logs of this build (default: the newest of any)", "tail_lines:integer:How many lines from the end (default 120)" }, null,
                a =>
                {
                    var dir = Lab.R("play"); if (!Directory.Exists(dir)) return "No game has been started with Play since logs are kept.";
                    var pb = S(a, "build");   // (<build>-<date>-<time>.log: the build's own, not another whose name starts the same)
                    var f0 = new DirectoryInfo(dir).GetFiles("*.log").Where(x => pb == null || Regex.IsMatch(x.Name, "^" + Regex.Escape(pb) + @"-\d{8}-\d{6}\.log$", RegexOptions.IgnoreCase)).OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault(); if (f0 == null) return "No play log for that build.";
                    string[] l; using (var fs = new FileStream(f0.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var sr = new StreamReader(fs)) l = sr.ReadToEnd().Replace("\r", "").Split('\n');
                    int n = I(a, "tail_lines", 120);
                    var errs = l.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"unhandled exception|panicked|^Error:|\bERROR\b|refusing|DEVICE_REMOVED|out of memory")).Take(12);
                    // Driving / Play session scorecard
                    var fpsVals = new List<double>(); var p99Vals = new List<double>(); var vramVals = new List<int>(); int maxRam = 0, slowPipe = 0, dropped = 0; string dlss = "", srInfo = "";
                    foreach (var line in l)
                    {
                        var fm = System.Text.RegularExpressions.Regex.Match(line, @"(\d+\.\d+) fps, \d+\.\d+ ms/frame.*?(\d+) draws/frame");
                        if (fm.Success && int.Parse(fm.Groups[2].Value) > 500) fpsVals.Add(U.D(fm.Groups[1].Value));
                        var pm = System.Text.RegularExpressions.Regex.Match(line, @"99th (\d+\.\d+)");
                        if (pm.Success) p99Vals.Add(U.D(pm.Groups[1].Value));
                        var vm = System.Text.RegularExpressions.Regex.Match(line, @"card's own in use (\d+) MB");
                        if (vm.Success) vramVals.Add(int.Parse(vm.Groups[1].Value));
                        var rm = System.Text.RegularExpressions.Regex.Match(line, @"memory: process (\d+) MB private");
                        if (rm.Success) maxRam = Math.Max(maxRam, int.Parse(rm.Groups[1].Value));
                        if (line.Contains("took long in play")) slowPipe++;
                        var dm = System.Text.RegularExpressions.Regex.Match(line, @"dropped per frame: (\d+) without a host pipeline");
                        if (dm.Success) dropped = Math.Max(dropped, int.Parse(dm.Groups[1].Value));
                        if (dlss == "" && line.Contains("DLSS: feature made")) dlss = line.Substring(line.IndexOf("DLSS: feature made"));
                        if (srInfo == "" && line.Contains("shader replacements: folder read")) { var sm = System.Text.RegularExpressions.Regex.Match(line, @"usable=(\d+).*?refused=(\d+)"); if (sm.Success) srInfo = $"{sm.Groups[1].Value} usable, {sm.Groups[2].Value} refused"; }
                    }
                    var card = new List<string> { "Play scorecard:" };
                    if (fpsVals.Count > 0) card.Add($"  In-world FPS ({fpsVals.Count}x 5s): min {fpsVals.Min():0.0}, median {fpsVals.OrderBy(x => x).ElementAt(fpsVals.Count / 2):0.0}, max {fpsVals.Max():0.0}");
                    if (p99Vals.Count > 0) card.Add($"  99th frametime: median {p99Vals.OrderBy(x => x).ElementAt(p99Vals.Count / 2):0.0} ms, worst {p99Vals.Max():0.0} ms");
                    if (vramVals.Count > 0) card.Add($"  VRAM peak: {vramVals.Max()} MB" + (maxRam > 0 ? $", RAM private peak: {maxRam} MB" : ""));
                    card.Add($"  Dropped draws (no pipeline): max {dropped}/frame | Slow compiles in play: {slowPipe}" + (srInfo != "" ? $" | Shader-replace: {srInfo}" : ""));
                    if (dlss != "") card.Add("  " + dlss);
                    return f0.FullName + "\n\n" + string.Join("\n", l.Take(4)) + "\n\n" + string.Join("\n", card) + (PlayTimeline.Story(f0.FullName) is { Length: > 0 } story ? "\n\nThe Lab's own readings:\n" + story : "") + "\n\nErrors in it:\n" + string.Join("\n", errs) + "\n\nLast lines:\n" + string.Join("\n", l.Skip(Math.Max(0, l.Length - n)));
                });
            Add("get_report", "The Test Lab's full report (Report.md): this PC's hardware and settings, how runs are measured, every build and run with its numbers.", new[] { "max_chars:integer:Cut after this many characters (default 60000)" }, null,
                a => TextOf(Path.Combine(Lab.Export, "Report.md"), I(a, "max_chars", 60000)) ?? "No report yet.");

            Add("read_log", "A run's logs: the game's log (game), its warnings and errors grouped (warnings), the build's compile log (build), the status line (status), the settings it ran with (settings), the runner's own errors (runner_errors, no label needed), and the raw data of the timed seconds: every frame with every PresentMon column (frames_csv), the PC once a second (pc: CPU overall and per logical CPU, clock, the game's CPU, memory, handles, disk; graphics card use and memory; interrupts, context switches, page faults), NVIDIA's numbers (nvidia), each game thread's CPU share (threads) and the busiest threads second by second (threads_by_second).", new[] { "label:string:The run's name", "kind:string:game, warnings, build, status, settings, runner_errors, frames_csv, pc, nvidia, threads or threads_by_second", "tail:integer:Only the last lines" }, new[] { "kind" }, a =>
            {
                var l = S(a, "label") ?? ""; var dir = l != "" ? ExportDir(l) : ""; string p;
                switch (S(a, "kind"))
                {
                    case "game": p = File.Exists(Path.Combine(dir, "game-log.txt")) ? Path.Combine(dir, "game-log.txt") : Lab.R(l + "-ztrx.err"); break;
                    case "warnings": p = Path.Combine(dir, "game-warnings.txt"); break; case "build": p = Lab.R(l + "-build.txt"); break; case "status": p = Lab.R(l + "-status.txt"); break;
                    case "settings": p = Lab.R(l + "-switches.txt"); break; case "threads": p = Lab.R(l + "-threads.csv"); break; case "threads_by_second": p = Lab.R(l + "-threads-by-second.csv"); break; case "pc": p = Lab.R(l + "-telemetry.csv"); break; case "nvidia": case "gpu": p = Data.CardCsv(l); break; case "frames_csv": p = Lab.R(l + "-presentmon.csv"); break; case "runner_errors": p = Lab.R("runner-errors.txt"); break;
                    default: return "kind: game, warnings, build, status, settings, runner_errors, frames_csv, pc, nvidia, threads or threads_by_second";
                }
                if (!File.Exists(p)) return "Not there: " + p;
                return Json.At(a, "tail") != null ? string.Join("\n", U.Tail(p, I(a, "tail", 100))) : TextOf(p);
            });
        }
    }
}
