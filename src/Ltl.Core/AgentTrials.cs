// The tools for whoever works on the tests themselves: a new flight or add-on on trial, whose turn it is on the PC, whether two runs were
// the same, the memory from the game's start, everything about a crash, and a new version of the Lab on trial.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    public static partial class Agent
    {
        static void DefineTrials()
        {
            Add("trial_test", "Tries a new camera flight, or a new version of the Lab's flight add-on, without touching the Lab's or the build's files: the files are copied when you call this, the add-on is put beside the game for the run only and taken away after it, and the run is on no leaderboard and never shared. With a side B (any of route_b, addon_b, lines_b) it runs A and B in turns (A, B, B, A, ...): then ab_summary compares them. Each run keeps the SHA-256 of its route and add-on. A route's own faults (\"bench route: trial: ...\") are noted and it flies on, unless stop is true.",
                new[] { "name:string:The trial's name: runs are <name>-r1, ... or, with a side B, <name>-a and ref-<name>-a, ... (A is the test, B the reference)", "build:string:A build in the Builds folder (see list_builds)", "benchmark_preset:string:A saved benchmark preset for the settings", "route:string:The flight: a route file's path, or the name of one the Lab has", "addon:string:A flight add-on file (.dll; .so on Linux) to use in place of the Lab's own",
                    "lines:strings:More KEY=value lines for every run (settings, TIMER=0, ...)", "route_b:string:Side B's flight (default: the same)", "addon_b:string:Side B's add-on (default: the same; \"lab\": the Lab's own)", "lines_b:strings:KEY=value lines for side B only", "runs:integer:Runs (of each side), 1 to 8 (default 1; 3 with a side B)",
                    "stop:boolean:Stop a flight at the first fault its route tells of (default false)", "why:string:Why this trial", "first:boolean:Front of the queue", "dry_run:boolean:Only show what it would queue" }, new[] { "name", "build", "route" }, a =>
            {
                string name = S(a, "name"), build = S(a, "build"); if (Safe(name) != name || name.StartsWith("ref-")) return "name: letters, digits, . _ - only, and not one that starts with ref-.";
                if (!Directory.Exists(Path.Combine(Lab.Builds, build))) return $"No build '{build}' in {Lab.Builds} (see list_builds).";
                if (Directory.Exists(Path.Combine(Trial.Folder, name))) return $"There was a trial named '{name}' already: pick another name (its files are kept as they ran).";
                bool dry = B(a, "dry_run"), two = S(a, "route_b") != null || S(a, "addon_b") != null || Json.L(a, "lines_b").Count > 0; string err = null;
                List<string> Side(string side, string route, string addon)
                {
                    var file = RouteBench.Route(route); if (!File.Exists(file)) { err = "No route file " + route; return null; }
                    if (addon != null && !File.Exists(addon)) { err = "No add-on file " + addon; return null; }
                    string Kept(string f) => dry ? Path.GetFullPath(f) : Trial.Keep(name, side, f);
                    var l = new List<string> { "ROUTE=" + Kept(file) }; if (addon != null) l.Add("ADDON=" + Kept(addon)); return l;
                }
                var extra = Strings(a, "lines"); var bad = extra.Concat(Strings(a, "lines_b")).Select(QueueCheck.Key).FirstOrDefault(k => k == null || k == "TRIAL" || k == "ROUTE" || k == "ADDON" || k == "TRIAL_STOP"); if (extra.Concat(Strings(a, "lines_b")).Any(l => QueueCheck.Key(l) == null || QueueCheck.Key(l) == bad)) return "lines: KEY=value lines, without ROUTE, ADDON, TRIAL and TRIAL_STOP (they have arguments of their own).";
                if (two && S(a, "route_b") == null && S(a, "addon_b") == S(a, "addon") && Json.L(a, "lines_b").Count == 0) return "Side B is the same as side A.";
                object answer = null;
                try
                {
                    var sideA = Side("a", S(a, "route"), S(a, "addon")); if (err != null) return err;
                    var sideB = two ? Side("b", S(a, "route_b") ?? S(a, "route"), S(a, "addon_b") == "lab" ? null : S(a, "addon_b") ?? S(a, "addon")) : null; if (err != null) return err;
                    // (what only one side has must be on the other too, or it would keep it: ADDON= to nothing is no file)
                    if (two && sideA.Count == 1 && sideB.Count == 2) { (sideA, sideB) = (sideB, sideA); err = "The side with the add-on of its own is the test (A here), the Lab's own the reference."; }
                    var common = new List<string> { "TRIAL=1" }; if (!extra.Any(l => l.StartsWith("FLIGHT="))) common.Add("FLIGHT=lab");   // (the build's own console would fly one side of the two)
                     if (B(a, "stop")) common.Add("TRIAL_STOP=1"); if (!extra.Any(l => l.StartsWith("MAXSECONDS="))) common.Add("MAXSECONDS=600"); common.AddRange(extra);
                    var linesB = Strings(a, "lines_b"); bool swapped = err != null;
                    // One base and one change for queue_ab: the base is side B, whole; the change what side A has of its own.
                    var ask = new D { ["stem"] = name, ["build"] = build, ["benchmark_preset"] = S(a, "benchmark_preset"), ["pairs"] = I(a, "runs", RunQuality.Enough), ["why"] = "Trial: " + (OneLine(S(a, "why")) ?? name), ["first"] = B(a, "first"), ["dry_run"] = dry };
                    if (two)
                    {
                        if (linesB.Count > 0 && linesB.Any(l => !extra.Any(x => QueueCheck.Key(x) == QueueCheck.Key(l)))) return "lines_b: give each of its keys in lines too, with side A's value (both sides must say it).";
                        string twiceB = null; List<string> With(List<string> own, List<string> over) { var l = common.ToList(); twiceB ??= Merge(l, over, "lines_b"); l.AddRange(own); return l; }
                        var reference = With(sideB, swapped ? new List<string>() : linesB); var test = With(sideA, swapped ? linesB : new List<string>());
                        if (twiceB != null) return twiceB;
                        ask["base"] = reference.Cast<object>().ToList(); ask["change"] = test.Where(l => !reference.Contains(l)).Cast<object>().ToList();
                        answer = Tools.First(t => t.Name == "queue_ab").Run(ask);
                    }
                    else
                    {
                        var set = new List<string> { "REPO=" + Path.Combine(Lab.Builds, build) };
                        if (S(a, "benchmark_preset") != null) { BenchmarkPreset p; try { p = BenchmarkPreset.Load(S(a, "benchmark_preset")); } catch (Exception e) { return e.Message; } if (Merge(set, p.Settings.Concat(new[] { "ARGS=--console " + p.Mode, "BENCHMARK_PRESET=" + p.Name }), "benchmark preset") is string twiceP) return twiceP; }
                        if (Merge(set, common.Concat(sideA), "lines") is string twice) return twice; FindGame(set); if (!set.Any(l => l.StartsWith("LAUNCHER="))) set.Add("LAUNCHER=1");
                        int n = Math.Max(1, Math.Min(8, I(a, "runs", 1))); var files = Enumerable.Range(1, n).Select(i => new[] { $"{name}-r{i}", $"WHY={ask["why"]} ({i} of {n})" }.Concat(set).Concat(new[] { "FROM=agent" }).ToList()).ToList();
                        foreach (var f in files) { if (NameInUse(f[0]) is string used) return used; var p = QueueCheck.Problems(f); if (p.Count > 0) return new D { ["refused"] = f[0], ["problems"] = p, ["lines"] = f }; }
                        var stamp = QueueName(a, DateTime.Now.ToString("yyyyMMddHHmmssfff")); if (!dry) Data.EnqueueAll(Enumerable.Range(1, n).Select(i => $"{stamp}-{i:D2}.txt").ToList(), files);
                        answer = new D { ["queued"] = dry ? null : files.Select(f => f[0]).ToList(), ["lines"] = files[0], ["note"] = "Follow with wait_for_runs, then same_runs, memory_from_start or get_run." };
                    }
                    if (answer is D d) { if (swapped) d["sides"] = err; d["waits"] = WaitNote(); d["pc_jobs"] = PcTurns.Look().Said(); }
                    return answer;
                }
                finally { if (!dry && !(answer is D ok && Json.At(ok, "queued") != null) && Directory.Exists(Path.Combine(Trial.Folder, name)) && !Lab.QueueFiles(Lab.Queue).Append(Lab.R("current-run.txt")).Any(f => U.Lines(f).Any(l => l.Contains(Path.Combine(Trial.Folder, name) + Path.DirectorySeparatorChar)))) Directory.Delete(Path.Combine(Trial.Folder, name), true); }   // (nothing queued: its name is free again)
            });

            Add("same_runs", "Were these runs the same? Lays each over the first one, second by second: the camera, the cars and people and where each of the test's own is, the time of day, the weather, the game's clock, the game's memory and video memory, and how they were set up. Says THE SAME, NOT THE SAME (what, from which second, and by how much) or NOT KNOWN. What is on the screen is known only for a camera flight that writes its seconds down (one that holds time and weather); fps stands beside it and never decides.",
                new[] { "labels:strings:Two or more run names; the first is the one the others are held against" }, new[] { "labels" }, a =>
            {
                var labels = Strings(a, "labels").Distinct().ToList(); if (labels.Count < 2) return "Give two or more run names.";
                var gone = labels.Where(l => SavedResult.ReadReport(l) == null).ToList(); return gone.Count > 0 ? $"No finished run named {string.Join(", ", gone)} (see list_runs)." : SameRuns.Of(labels);
            });

            Add("memory_from_start", "A run's memory from the moment its game started, not only while timed: the most it held, the least free RAM, and where it climbed most (from which second, by how much, what kind of memory, and the game's busiest threads then). rows: also the readings themselves.",
                new[] { "label:string:The run's name", "every:integer:Also a row every this many seconds (default 0: none)" }, new[] { "label" }, a => (object)StartMemory.Of(S(a, "label"), Math.Max(0, I(a, "every", 0))) ?? $"No memory from the start is kept for '{S(a, "label")}' (runs since 3.2 have it).");

            Add("pc_turn", $"Who does which job on the PC, for agents that share it; the window shows it to the person. Ask before you use the PC. Kinds: alone (timed runs: any other work on the PC spoils them), game (a game started without timing it: one at a time), share (building, copying, reading files: beside each other and beside a game, never beside a timed run). list: the jobs going on and waiting. ask: get in line (gives an id), and start at once when nothing is in the way. start: when it was not. extend: more minutes from now. done: always, as soon as you are finished. A job ends by itself when its minutes are up (at most {PcTurns.Longest} in all; stop your work then), and one that could start and does not within {PcTurns.Comes} minutes is passed over. The person's own tests and Play never wait for it. With \"Let AI agents test while I'm away\" on in Settings > Advanced, alone and game start only while the person is away, and `person` in every answer says whether they are: look every minute, and stop at once, closing what you started, when they are back.",
                new[] { "action:string:list (default), ask, start, extend or done", "id:string:Your id, from ask (start, extend, done)", "who:string:Who you are, as the person knows you (ask)", "job:string:The job in a few plain words (ask)", "kind:string:alone (default), game or share (ask)", "minutes:integer:How long you need (ask), or from now on (extend)", "holds_queue:boolean:ask: the tests agents queued in the Lab wait meanwhile (for runs that do not go through the Lab's queue; never when you queue your own tests)" }, null, a =>
            {
                var id = S(a, "id"); int min = I(a, "minutes", 0); var act = S(a, "action") ?? "list"; string no = null;
                D All(PcTurns.Line l) => new D { ["going_on"] = l.Now.Select(t => t.Told()).ToList(), ["waiting"] = l.Waiting.Select(t => t.Told()).ToList(), ["lab_is_testing"] = CurrentRun(), ["person"] = Person() };
                // (a test of the person's, or of an agent that did not ask, is as easily spoiled as one that is in the list)
                string Start(PcTurns.Line l, DateTime now) { l.Tidy(now); return CurrentRun() is string run && !l.Now.Any(t => t.Kind == "alone") ? $"the Lab is testing {run}" : l.Start(id, now); }
                if (act == "list") return All(PcTurns.Look());
                if (act == "ask")
                {
                    var kind = S(a, "kind") ?? "alone"; if (S(a, "who") == null || S(a, "job") == null || min < 1 || min > PcTurns.Longest || !PcTurns.Kinds.Contains(kind)) return $"ask needs who, job and minutes (1 to {PcTurns.Longest}), and kind: alone, game or share.";
                    id = Guid.NewGuid().ToString("N").Substring(0, 8);
                    return PcTurns.Change((l, now) => { l.Ask(new PcTurns.Turn { Id = id, Who = OneLine(S(a, "who")), What = OneLine(S(a, "job")), Kind = kind, Minutes = min, Holds = B(a, "holds_queue") }, now); no = Start(l, now); var o = All(l); o["id"] = id; o["started"] = no == null; if (no != null) o["wait"] = no + ". Call start with your id then."; return o; });
                }
                if (id == null) return act + " needs your id (from ask)."; if (act == "extend" && min < 1) return "extend needs minutes.";
                if (act != "start" && act != "extend" && act != "done") return "action: list, ask, start, extend or done.";
                return PcTurns.Change((l, now) => { if (act == "done") l.Done(id, now); else no = act == "start" ? Start(l, now) : l.Longer(id, min, now); var o = All(l); if (act != "done") o["started"] = l.Now.Any(t => t.Id == id); if (no != null) o["note"] = no; return o; });
            });

            Add("crash_info", "Everything about a crash in one answer: the likely cause and the crash record, the graphics card's own record, the settings the game was started with, its memory and video memory in the last minute, the Lab's events about it, and the end of the game's log. For a run, or for the last Play of a build; without either, the newest crash.",
                new[] { "label:string:A run's name", "build:string:Or a build: its newest Play that crashed", "log_lines:integer:How many lines from the end of the game's log (default 60, at most 400)" }, null, a =>
            {
                if (S(a, "label") != null && S(a, "build") != null) return "Give a label or a build, not both."; int n = Math.Max(1, Math.Min(400, I(a, "log_lines", 60)));
                return (object)CrashInfo.Of(S(a, "label"), S(a, "build"), n) ?? (S(a, "label") != null ? $"No crash is on record for the run '{S(a, "label")}'." : S(a, "build") != null ? $"No Play of '{S(a, "build")}' that crashed is on record." + CrashInfo.LastEnd(S(a, "build")) : "No crash is on record." + CrashInfo.LastEnd(null));
            });

            Add("try_version", "Tries a new version of the Test Lab beside this one, in one command: unpacks it into Data\\Versions, runs its self-checks, plays one short test of a build in it, compares the result with this Lab's, closes it and reports. This Lab, its results and settings are left as they are; the copy shares its builds and shader caches, sends nothing and updates nothing. It takes a turn on the PC (pc_turn) and gives it back. Call again with only the name to go on waiting.",
                new[] { "from:string:The new version: its .zip (.tar.gz on Linux), or the folder it was unpacked or built in", "name:string:A name for the try (default: the version's file name)", "build:string:The build to test it with (none: self-checks only)", "turn:string:Your pc_turn id, when you have the PC already", "timeout_seconds:integer:Longest wait (default 840, at most 900); the try itself goes on" }, null,
                a => TryVersion.Run(S(a, "from"), S(a, "name") != null ? Safe(S(a, "name")) : null, S(a, "build"), S(a, "turn"), Math.Max(10, Math.Min(900, I(a, "timeout_seconds", 840))), Stopped), waits: true);
            Add("full_check", "Checks a new version of the Test Lab from front to back in one command, and gives one list of what passed, what failed and what no program can check: its self-checks, its window and pages (with pictures), a tick in Settings, and with a build a deck spin, a camera flight, a flight on trial, the window standing still after a result, and a minute of Play; with a Hustler build its shaders, both tests and Play as well. In a copy of its own in Data\\Versions with a copy of the benchmark save: this Lab, its results, settings and saves are left as they are, and nothing is sent. It takes the PC for itself (pc_turn) and gives it back; games open. About 5 minutes without a build, 35 with one, up to 100 with a Hustler build too. It goes on by itself: call again with only the name to see how far it is.",
                new[] { "from:string:The new version: its .zip (.tar.gz on Linux), or the folder it was unpacked or built in", "name:string:A name for the check (default: the version's file name)", "build:string:The build to test it with", "hustler:string:A Hustler build to test it with too", "timeout_seconds:integer:Longest wait for this answer (default 840, at most 900)" }, null,
                a => FullCheck.Run(S(a, "from"), S(a, "name") != null ? Safe(S(a, "name")) : null, S(a, "build"), S(a, "hustler"), Math.Max(5, Math.Min(900, I(a, "timeout_seconds", 840))), Stopped), waits: true);
        }
    }
}
