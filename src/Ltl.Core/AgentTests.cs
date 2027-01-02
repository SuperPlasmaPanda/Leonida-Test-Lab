// The tools that queue tests: a benchmark, a test with its own lines, a setting at several values, what holds a build back.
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
        // test: which test the runs are, as the line that asks for it (null: the deck spin, which needs none). Answers what is wrong with it, or null.
        static string TestLine(object a, out string line)
        {
            var test = S(a, "test") ?? "benchmark"; line = test == "benchmark" ? "ROUTE=" + LockedTest.Benchmark : test == "camera-flight" ? "ROUTE=" + LockedTest.Flight : null;
            return line != null || test == "deck-spin" ? null : "test: benchmark, deck-spin or camera-flight, not " + test;
        }

        static void DefineTests()
        {
            Add("queue_benchmark", "Queues a benchmark of a build, as the window's Benchmark button does: built if it is source code, run from the benchmark save, timed with PresentMon, ranked. Every run is the camera flight, a street at night, the deck spin, a road and the coast, one after the other in one start of the game (test says otherwise). Give a build in the Builds folder, or a link (GitHub page, branch, release, .zip), a folder or a victory.exe. Returns the run names. The first benchmark of a session shows the person one Windows permission prompt (fps timing needs it).",
                new[] { "build:string:A build in the Builds folder (see list_builds)", "test:string:benchmark (default: the camera flight, a street at night, the deck spin, a road and the coast, in one start of the game; its fps is the average of the five), or one of them alone: deck-spin or camera-flight. Only results of the same test compare", "older_version:boolean:The older version of the test, with the game's own cars and people, different in every run (default false: a build where the fixed ones can't be used is refused)", "link:string:Or a GitHub link or .zip to download", "folder:string:Or a folder with source code or a victory.exe", "exe:string:Or a victory.exe to run as it is", "name:string:Name of this setup (default: the build and the time); runs are <name>-warm, <name>-r1, ...",
                    "console:string:series-x (default) or series-s", "runs:integer:Measured runs after the warm-up (default 1; use 3 to decide between close results)", "warmup:boolean:A warm-up run first, not counted (default true)", "settings:map:Extra game settings (VICTORY_*, or the build's own prefix such as LARP_*), name to value (an empty value unsets one)",
                    "compile:boolean:Allow compiling for these runs. A build is compiled only when its source code or features changed since it was built; give true after you changed the source (not needed when Compile is on in the settings), or the game as built before is tested", "settings_tools:boolean:Use the tools turned on in Settings (ToolOn.<id>, default true); false writes TOOLS=0: only what this call asks for (speed tests that must not get a capture)", "features:string:Extra cargo features, comma separated", "launcher:boolean:Run it with the settings its own launcher gives it (default true)", "why:string:Why this test (shown in the window)", "first:boolean:Put it at the front of the queue" }, null, a =>
            {
                bool here = false; var kinds = new[] { "build", "link", "folder", "exe" }.Where(k => S(a, k) != null).ToList(); if (kinds.Count != 1) return "Give exactly one of build, link, folder or exe.";
                string repo = null, v = S(a, kinds[0]); var extra = new List<string>(); string bas;
                switch (kinds[0])
                {
                    case "build": repo = Path.Combine(Lab.Builds, v); if (!Directory.Exists(repo)) return $"No build '{v}' in {Lab.Builds} (see list_builds)."; extra.Add("AUTO=1"); bas = v; break;
                    case "folder": if (!Directory.Exists(v)) return "No folder " + v; repo = v = Path.GetFullPath(v); extra.Add("AUTO=1"); bas = U.Leaf(v); break;
                    case "exe": if (!File.Exists(v)) return "No file " + v; v = Path.GetFullPath(v); repo = Path.GetDirectoryName(v); extra.Add("PREBUILT=1"); extra.Add("EXE=" + v); bas = U.Leaf(repo); break;
                    default: if (!Regex.IsMatch(v, @"^https?://\S+$")) return "Not a link: " + v; bas = Data.NameFrom(v); repo = Path.Combine(Lab.Builds, Safe(bas)); extra.Add("AUTO=1");
                        if (Data.BeingAdded(repo)) return $"A build named {Safe(bas)} is being added already: when it is there, benchmark it by build. For another link of that name, use add_build with a name of its own.";
                        // (a folder of that name from another link is another build: downloading would replace it, edits and all)
                        if (Directory.Exists(repo)) { var from = Regex.Match(U.Read(Path.Combine(repo, "downloaded-from.txt")), @"(?m)^link:\s*(\S+)").Groups[1].Value; if (!string.Equals(from, v, StringComparison.OrdinalIgnoreCase)) return $"There is a build named {Safe(bas)} already" + (from == "" ? " (not downloaded from a link)" : $" (from {from})") + ": add this one with add_build and a name of its own, then benchmark it by build."; here = true; }
                        break;
                }
                if ((kinds[0] == "folder" || kinds[0] == "exe") && OwnFolder.RefuseNew(repo, kinds[0] == "exe") is string loose) return loose;
                var name = S(a, "name") != null ? Safe(S(a, "name")) : Data.FreeName(Safe($"{bas}-{DateTime.Now:MMddHHmm}"));
                if (name == "") return "The name needs letters or digits (A-Z, 0-9): " + S(a, "name");
                if (Data.NameUsed(name)) return $"The name '{name}' was used before: pick another (runs are kept by name).";
                var mode = S(a, "console") == "series-s" ? "series-s" : "series-x"; int n = Math.Max(1, Math.Min(10, I(a, "runs", 1)));
                if (TestLine(a, out var route) is string noTest) return noTest;
                var set = new List<string>();
                if (Json.At(a, "settings") is D sd) foreach (var kv in sd) { if (!Regex.IsMatch(kv.Key, "^[A-Z][A-Z0-9_]*$") || !(QueueCheck.GameSetting(kv.Key) || QueueCheck.PassedAsIs(kv.Key))) return "Not a game setting (VICTORY_NAME, or the build's own prefix such as LARP_NAME): " + kv.Key; set.Add($"{kv.Key}={OneLine(Convert.ToString(kv.Value, U.Inv))}"); }
                var runs = new List<string>(); if (B(a, "warmup", true)) runs.Add("warm"); for (int k = 1; k <= n; k++) runs.Add("r" + k);
                var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff"); int i = 0; var files = new List<List<string>>();
                foreach (var r in runs)
                {
                    i++;
                    var lines = new List<string> { $"{name}-{r}", $"WHY={(OneLine(S(a, "why")) ?? "Agent test of " + bas)} ({RunPart(r, n)})", "REPO=" + repo };
                    if (kinds[0] == "link" && !here && i == 1) lines.Add("FETCH=" + v);
                    lines.AddRange(extra);
                    if (B(a, "launcher", true)) lines.Add(i == 1 ? "LAUNCHER=capture" : "LAUNCHER=1");
                    lines.Add("ARGS=--console " + mode); lines.Add("MAXSECONDS=" + (r == "warm" ? 420 : 300)); if (route != null) lines.Add(route); else if (SpinLength.For(lines[0]) != 30) lines.Add("TIMED=" + SpinLength.For(lines[0]));
                    if (S(a, "features") != null) lines.Add("FEATURES=" + OneLine(S(a, "features")));
                    // (a frame cap, V-sync or pacing asked for here is meant, as in the settings explorer: kept, where other runs are uncapped)
                    if (set.Any(l => Runner.CapKey(l.Split('=')[0]))) lines.Add("CAP=keep");
                    lines.AddRange(set); if (!set.Any(l => l.StartsWith("EXTERNAL="))) lines.Add("EXTERNAL=" + Runner.TurningStart); lines.Add("FROM=agent"); if (B(a, "older_version")) lines.Add("LOCKED=0"); if (!B(a, "settings_tools", true)) lines.Add("TOOLS=0"); if (B(a, "compile")) lines.Add("COMPILE=1");
                    files.Add(lines);
                }
                // (checked as the runner will, before any is queued: a file it refuses was answered as queued)
                foreach (var f in files) { var p = QueueCheck.Problems(f); if (p.Count > 0) return $"Not queued: {string.Join("; ", p)}"; if (LockedTest.Refused(f) is string no) return $"Not queued: {no} (older_version: true, in this tool)."; }
                var labels = files.Select(f => f[0]).ToList(); var front = QueueName(a, ""); for (int k = 0; k < files.Count; k++) Data.Enqueue($"{front}{stamp}-{k + 1:D2}.txt", files[k]);
                return new D { ["queued"] = labels, ["setup"] = name, ["build_folder"] = repo, ["queue_position"] = QueueFiles().Length, ["window_open"] = WindowOpen(),
                    ["note"] = $"About {SpinLength.MinutesOf(files.Last()):0.#} minutes a run once built (compiling a build for the first time takes a few minutes). " + (Os.Name == "Linux" ? "Tests run while `ltl run` runs or the Test Lab window is open." : "Tests run only while the Test Lab window is open.") + " Follow with wait_for_runs, then get_run / compare / get_analysis."
                        + (here ? $" This link was downloaded before (build {Path.GetFileName(repo)}), and that is what is tested, as it is now: for what the link gives today, add it with add_build under a new name and benchmark that by build." : ""), ["waits"] = WaitNote() };
            });

            Add("add_build", "Adds a build, as the window's + does: gets it (link) or uses it where it is (folder, exe), builds it if it is source code, and reads how its launcher starts the game; it then shows in the BUILD menu and list_builds. Needs no Windows permission.",
                new[] { "link:string:A GitHub page, branch, release or .zip link; or the file of a kept download (kept_downloads), to put that build back", "folder:string:Or a folder with source code or a victory.exe", "exe:string:Or a victory.exe", "name:string:The build's name (default: from the link or folder)", "compile:boolean:Compile it from source code (needed for a build that comes as code; what compiling needs is downloaded once)" }, null, a =>
            {
                var kinds = new[] { "link", "folder", "exe" }.Where(k => S(a, k) != null).ToList(); if (kinds.Count != 1) return "Give exactly one of link, folder or exe.";
                var v = S(a, kinds[0]); if (kinds[0] != "link" && (Directory.Exists(v) || File.Exists(v))) v = Path.GetFullPath(v);   // (the runner is another program, with another current folder)
                if (kinds[0] != "link" && (Directory.Exists(v) || File.Exists(v)) && OwnFolder.Refuse(kinds[0] == "exe" ? Path.GetDirectoryName(v) : v, kinds[0] == "exe") is string loose) return loose;
                var name = Safe(S(a, "name") ?? Data.NameFrom(v)); if (name == "") return "The name needs letters or digits (A-Z, 0-9): " + S(a, "name");
                var lines = new List<string> { $"add-{name}-{DateTime.Now:MMddHHmmss}", $"WHY=Adds the build {name} (asked by an agent)" };
                if (kinds[0] == "link") { if (Data.BuildThere(name)) return $"There is a build named {name} already."; if (Data.BeingAdded(Path.Combine(Lab.Builds, name))) return $"A build named {name} is being added already: pick another name, or follow that one with wait_for_runs."; lines.AddRange(new[] { "REPO=" + Path.Combine(Lab.Builds, name), "FETCH=" + v, "AUTO=1" }); }
                else if (kinds[0] == "folder") { if (!Directory.Exists(v)) return "No folder " + v; lines.AddRange(new[] { "REPO=" + v, "AUTO=1" }); }
                else { if (!File.Exists(v)) return "No file " + v; lines.AddRange(new[] { "REPO=" + Path.GetDirectoryName(v), "PREBUILT=1", "EXE=" + v }); }
                lines.AddRange(new[] { "LAUNCHER=capture", "PREPARE=1", "ARGS=--console series-x", "FROM=agent" }); if (kinds[0] != "link" && !string.IsNullOrWhiteSpace(S(a, "name"))) lines.Add("SHOWN=" + Regex.Replace(S(a, "name"), @"\s+", " ").Trim());
                if (kinds[0] != "exe") lines.Add(B(a, "compile", KeptDownloads.Of(v)?.Compile == true) ? "COMPILE=1" : "COMPILE=0");
                Data.Enqueue($"0-add-{DateTime.Now:yyyyMMddHHmmssfff}.txt", lines);
                return new D { ["queued"] = lines[0], ["name"] = name, ["note"] = "Follow it with wait_for_runs (the label above); then it is in the window's BUILD menu" + (kinds[0] == "link" ? " and in list_builds." : " (list_builds shows only the Builds folder).") };
            });

            Add("kept_downloads", "The downloads the Lab kept when builds were added (Data\\Kept downloads), newest first: put a build back with add_build and its file as the link. Says the space used and why the last one was not kept, if so. With on or limit_gb, changes whether new ones are kept and how much they may take together. The Lab never deletes one by itself; at the limit new ones are not kept.",
                new[] { "on:boolean:Keep the downloads of builds added from now on", "limit_gb:integer:At most this many GB in all (1 to 2000)" }, null, a =>
            {
                if (Json.At(a, "limit_gb") != null) { int g = I(a, "limit_gb", 0); if (g < 1 || g > 2000) return "limit_gb must be 1 to 2000."; Lab.Set("KeepDownloadsGB", g.ToString()); }
                if (Json.At(a, "on") != null) Lab.Set("KeepDownloads", B(a, "on") ? "1" : "0");
                return new D { ["on"] = KeptDownloads.On, ["folder"] = KeptDownloads.Folder, ["status"] = KeptDownloads.Status(), ["limit_gb"] = KeptDownloads.LimitGb,
                    ["kept"] = KeptDownloads.All().Select(k => (object)new D { ["build"] = k.Build, ["file"] = k.File, ["mb"] = k.Bytes >> 20, ["kept"] = k.When.ToString("s"), ["link"] = k.Link, ["commit"] = k.Commit, ["source_code"] = k.Compile }).ToList() };
            });

            Add("benchmark_preflight", "Check a proposed benchmark without queueing it.", new[] { "lines:strings:Run name followed by KEY=value lines" }, new[] { "lines" }, a =>
            {
                var p = Runner.CheckBenchmark(QueueLines(a, "lines"));
                return new D { ["ready"] = p.Ready, ["errors"] = p.Errors, ["warnings"] = p.Warnings };
            });
            Add("baseline_watch", "Check a measured setup against the saved watch baseline, or pass a baseline setup for this check.", new[] { "candidate:string:Setup name", "baseline:string:Optional reference setup" }, new[] { "candidate" },
                a => BaselineWatch.Check(S(a, "baseline") ?? BaselineWatch.Setup, S(a, "candidate")));
            Add("queue_test", "Queues one test with your own queue lines (advanced; see lab_guide for the keys: REPO, FEATURES, ARGS, VICTORY_*, EXTERNAL, MAXSECONDS, LAUNCHER, ...). A deck spin with no TIMED line gets Settings' TIMED SECONDS (44 by default).", new[] { "label:string:The run's name (unique)", "why:string:Why", "lines:strings:KEY=value lines", "first:boolean:Front of the queue" }, new[] { "label", "lines" }, a =>
            {
                var label = Safe(S(a, "label")); if (label == "") return "Give a label.";
                var used = NameInUse(label); if (used != null) return new D { ["refused"] = label, ["problems"] = new List<string> { used } };
                var lines = QueueLines(a, "lines");
                var bad = lines.Where(l => !Regex.IsMatch(l, "^[A-Z][A-Z0-9_]*=") || Regex.IsMatch(l, "^(ENGINE|CMD|WHY|FROM)=")).ToList(); if (bad.Count > 0) return "Not allowed or not KEY=value: " + string.Join("; ", bad);
                if (OwnFolder.RefuseNew(lines) is string loose) return loose;
                var all = new[] { label, "WHY=" + (OneLine(S(a, "why")) ?? "Agent test") }.Concat(lines).Concat(new[] { "FROM=agent" }).ToList(); SpinLength.Write(all, label);
                var problems = QueueCheck.Problems(all, out var notes); if (problems.Count > 0) return new D { ["refused"] = label, ["problems"] = problems, ["lines"] = all };
                var preflight = Runner.CheckBenchmark(all);
                if (!preflight.Ready) return new D { ["refused"] = label, ["problems"] = preflight.Errors, ["notes"] = preflight.Warnings };
                notes.AddRange(preflight.Warnings);
                // (milliseconds in the file's name: two tests queued in the same second are two files, in order)
                Data.Enqueue(QueueName(a, $"{DateTime.Now:yyyyMMddHHmmssfff}.txt"), all);
                return new D { ["queued"] = label, ["lines"] = all, ["notes"] = notes, ["waits"] = WaitNote() };
            });

            Add("explore_setting", "Settings explorer: tests one build with one game setting at several values (a warm-up and N timed runs each, everything else the same), as setups named <name>-<value>. Follow with wait_for_runs, then explore_result with the same name. A setting the Test Lab does not know is passed to the game as written.",
                new[] { "build:string:A build in Builds\\ (see list_builds)", "setting:string:The game setting, with the build's prefix (for example LARP_UPSCALER_SCALE)", "values:strings:The values to try (2 to 6)", "name:string:A name for this exploration (default: the build and the setting)", "runs:integer:Timed runs for each value (default 3: fewer give no verdict)", "settings:map:Other game settings, the same for every value", "test:string:benchmark (default: the camera flight, a street at night, the deck spin, a road and the coast, in one start of the game; its fps is the average of the five), or one of them alone: deck-spin or camera-flight. Only results of the same test compare", "older_version:boolean:The older version of the test, with the game's own cars and people, different in every run (default false: a build where the fixed ones can't be used is refused)" }, new[] { "build", "setting", "values" }, a =>
            {
                var vals = Json.L(a, "values").Select(x => Convert.ToString(x, U.Inv)).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList(); string key = S(a, "setting");
                if (vals.Count < 2 || vals.Count > 6) return "Give 2 to 6 different values.";
                if (!Regex.IsMatch(key, "^[A-Z][A-Z0-9_]*$") || !(QueueCheck.GameSetting(key) || QueueCheck.PassedAsIs(key))) return "Not a game setting (VICTORY_NAME, or the build's own prefix such as LARP_NAME): " + key;
                string bas = S(a, "name") != null ? Safe(S(a, "name")) : Data.FreeName(Safe($"{S(a, "build")}-{key.ToLowerInvariant()}-{DateTime.Now:MMddHHmm}")); var queued = new List<object>(); var qb = Tools.First(t => t.Name == "queue_benchmark");
                Func<string, string> named = v => $"{bas}-{Safe(v.StartsWith("-") ? "minus" + v.Substring(1) : v)}";
                // (looked at before the first is queued: a value refused later left half an exploration in the queue)
                var same = vals.GroupBy(named, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1); if (same != null) return $"Nothing queued: {string.Join(" and ", same)} would have the same name ({same.Key}).";
                var used = vals.Select(named).FirstOrDefault(Data.NameUsed); if (used != null) return $"Nothing queued: the name '{used}' was used before. Pick another name.";
                // (a value another one starts with goes first: with "on-high" queued, "on" would count as a name in use)
                Directory.CreateDirectory(Lab.R("explorations")); File.WriteAllLines(Lab.R(Path.Combine("explorations", bas + ".txt")), vals.Select(named));   // (which setups are part of it: another one's name can begin the same)
                foreach (var v in vals.OrderBy(v => vals.Count(o => o != v && named(v).StartsWith(named(o) + "-", StringComparison.OrdinalIgnoreCase))))
                {
                    var set = new D(); if (Json.At(a, "settings") is D more) foreach (var kv in more) set[kv.Key] = kv.Value; set[key] = v;
                    var res = qb.Run(new D { ["build"] = S(a, "build"), ["name"] = named(v), ["runs"] = (double)I(a, "runs", RunQuality.Enough), ["settings"] = set, ["test"] = S(a, "test"), ["older_version"] = B(a, "older_version"), ["why"] = $"Settings explorer: {key}={v}" });
                    if (res is string err) return new D { ["refused"] = $"{key}={v}", ["problem"] = err, ["queued_before_it"] = queued };
                    queued.Add(res);
                }
                return new D { ["exploration"] = bas, ["setting"] = key, ["values"] = vals, ["queued"] = queued, ["next"] = $"wait_for_runs, then explore_result with name \"{bas}\"" };
            });

            Add("explore_result", "The result of explore_setting: the fps of each value side by side, the best one, and whether the differences are real or noise. For a resolution or upscaler-scale setting it also says what holds the game back: if fewer pixels give hardly more fps the CPU is the limit, if they give much more the graphics card is.",
                new[] { "name:string:The exploration's name (as explore_setting answered)" }, new[] { "name" }, a =>
            {
                string bas = S(a, "name"); var its = U.Lines(Lab.R(Path.Combine("explorations", Safe(bas) + ".txt"))).Where(l => l != "").ToHashSet(StringComparer.OrdinalIgnoreCase); var mine = RunsTable().Where(r => !r.Warm && r.Fps > 0 && r.Setup.StartsWith(bas + "-") && (its.Count == 0 || its.Contains(r.Setup))).ToList();
                var made = mine.Where(r => r.ToolSet.Contains(RunTools.GenFrames)).Select(r => r.Label).ToList(); var groups = mine.Where(r => !made.Contains(r.Label)).GroupBy(r => r.Setup).ToList();   // (frames partly made up: no real fps to compare)
                string leftOut = made.Count == 0 ? null : "Frame generation was on, so their fps are not real frames: " + string.Join(", ", made);
                if (groups.Count < 2) return (leftOut == null ? "" : leftOut + ". ") + $"Fewer than two finished setups start with '{bas}-'. wait_for_runs first; list_runs with setup \"{bas}\" shows what there is.";
                var verdict = ExploreVerdict(groups.Select(g => Tuple.Create(g.Key.Substring(bas.Length + 1), g.Select(r => r.Fps).ToArray())).ToList());
                // Which parts of the frame care about the setting: each part's time at the first value against the last
                // (their newest runs). For a resolution setting: a part that stays the same is the floor under the fps.
                try
                {
                    var ends = groups.OrderBy(g => U.TryD(g.Key.Substring(bas.Length + 1), out var gv) ? gv : 0).ToList(); string v1 = ends.First().Key.Substring(bas.Length + 1), v2 = ends.Last().Key.Substring(bas.Length + 1);
                    var m1 = BuildMap.Metrics(ExportDir(ends.First().Last().Label)); var m2 = BuildMap.Metrics(ExportDir(ends.Last().Last().Label));
                    verdict["parts"] = m1.Keys.Where(m2.ContainsKey).Where(k => Math.Max(m1[k], m2[k]) >= 0.2).OrderByDescending(k => Math.Max(m1[k], m2[k])).Select(k => (object)new D { ["part"] = k, ["ms_at_" + v1] = Math.Round(m1[k], 2), ["ms_at_" + v2] = Math.Round(m2[k], 2), ["verdict"] = Math.Abs(m2[k] - m1[k]) < 0.05 * Math.Max(m1[k], m2[k]) || Math.Abs(m2[k] - m1[k]) < 0.2 ? "the same at both: does not care about this setting" : $"{100 * Math.Abs(m2[k] - m1[k]) / Math.Max(m1[k], m2[k]):0}% {(m2[k] > m1[k] ? "more" : "less")} at {v2}" }).ToList();
                } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (leftOut != null) verdict["left_out"] = leftOut;
                if (RunKind.Differ(groups.SelectMany(g => g).Select(r => RunKind.Of(r.Label, SavedResult.ReadReport(r.Label), r.TimedBy, r.ToolSet))) is string odd) verdict["not_like_for_like"] = "Don't go by the verdict: " + odd + ".";
                return verdict;
            });

            Add("bottleneck_test", "Finds out what holds a build back by measuring it: the same build at two upscaler scales (few pixels against many). Queues the tests (explore_setting with the build's upscaler-scale setting); explore_result then names the limit. More certain than the estimate in a run's analysis, at the cost of two more setups.",
                new[] { "build:string:A build in Builds\\", "setting:string:The setting that changes the number of pixels drawn (default: the build's prefix + UPSCALER_SCALE)", "values:strings:Two or more values (default 0.3333 and 0.6667)", "name:string:A name (default: the build + -scaling)", "runs:integer:Timed runs for each value (default 3: fewer give no verdict)", "settings:map:Other game settings, the same for both", "test:string:benchmark (default: the camera flight, a street at night, the deck spin, a road and the coast, in one start of the game; its fps is the average of the five), or one of them alone: deck-spin or camera-flight. Only results of the same test compare", "older_version:boolean:The older version of the test, with the game's own cars and people, different in every run (default false: a build where the fixed ones can't be used is refused)" }, new[] { "build" }, a =>
            {
                string repo = Path.Combine(Lab.Builds, S(a, "build")); if (!Directory.Exists(repo)) return $"No build '{S(a, "build")}' in {Lab.Builds} (see list_builds).";
                var eng = Engine.OfTree(repo); var args = new D { ["build"] = S(a, "build"), ["setting"] = S(a, "setting") ?? (eng?.Env ?? "VICTORY_") + "UPSCALER_SCALE", ["values"] = Json.At(a, "values") ?? new List<object> { "0.3333", "0.6667" }, ["name"] = S(a, "name") ?? Data.FreeName(Safe(S(a, "build")) + $"-scaling-{DateTime.Now:MMddHHmm}"), ["runs"] = (double)I(a, "runs", RunQuality.Enough), ["test"] = S(a, "test"), ["older_version"] = B(a, "older_version") };
                if (Json.At(a, "settings") != null) args["settings"] = Json.At(a, "settings");
                return Tools.First(t => t.Name == "explore_setting").Run(args);
            });
        }
    }
}
