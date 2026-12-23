// The AI-agent interface: "Leonida Test Lab.exe" agent mcp   (an MCP server on stdin/stdout)
//                         "Leonida Test Lab.exe" agent <tool> [json]   (one tool, the answer printed)
//                         "Leonida Test Lab.exe" agent tools   (every tool with its inputs)
// It reads the same files the window does and queues tests the same way; what only the window can do
// (skip, play, pick a build) is asked of it through Results\Internal\agent-requests. No administrator rights.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    public static partial class Agent
    {
        class Tool { public string Name, Desc; public D Props = new D(); public string[] Required = new string[0]; public Func<object, object> Run; }
        static readonly List<Tool> Tools = new List<Tool>();
        // A call is checked before its tool runs, so a wrong name or value is answered with what to send instead and
        // never half done: unknown arguments (with the nearest real one), missing ones, and values of the wrong kind.
        static string BadCall(Tool t, object args)
        {
            var a = args as D; if (a == null) return $"{t.Name} takes its arguments as one JSON object, like {{\"name\": value}}. {Usage(t)}";
            foreach (var k in a.Keys) if (!t.Props.ContainsKey(k)) { var near = Nearest(k, t.Props.Keys); return $"{t.Name} has no argument '{k}'." + (near != null ? $" Did you mean '{near}'?" : "") + " " + Usage(t); }
            foreach (var k in t.Required) if (!a.ContainsKey(k) || a[k] == null || (a[k] is string s0 && s0.Trim() == "")) return $"{t.Name} needs '{k}'. {Usage(t)}";
            foreach (var kv in a)
            {
                if (kv.Value == null) continue; string type = Convert.ToString(((D)t.Props[kv.Key])["type"]); var v = kv.Value;
                bool ok = type == "array" ? v is List<object> : type == "object" ? v is D : type == "boolean" ? v is bool : type == "integer" || type == "number" ? v is double || v is int || v is long || (v is string sn && U.TryD(sn, out _)) : !(v is List<object>) && !(v is D);
                if (ok && (kv.Key == "label" || kv.Key == "run" || kv.Key == "preset") && Convert.ToString(v, U.Inv) is string n && (n.IndexOfAny(new[] { '/', '\\' }) >= 0 || n == "." || n == "..")) return $"{t.Name}: '{kv.Key}' is a name, not a path: {n}";
                if (ok && (kv.Key == "build" || kv.Key == "builds")) foreach (var b in v is List<object> l ? l.Select(x => Convert.ToString(x, U.Inv)) : new[] { Convert.ToString(v, U.Inv) }) if (Path.IsPathRooted(b) || b.Split('/', '\\').Any(x => x == "." || x == "..")) return $"{t.Name}: '{kv.Key}' is a build's name (see list_builds), not a path: {b}";
                if (!ok) return $"{t.Name}: '{kv.Key}' must be {(type == "array" ? "a list of texts, like [\"a\", \"b\"]" : type == "object" ? "an object of names and values, like {\"NAME\": \"value\"}" : type == "boolean" ? "true or false" : type == "string" ? "one text" : "a number")}. {Usage(t)}";
            }
            return null;
        }
        static string Usage(Tool t) => t.Props.Count == 0 ? "It takes no arguments." : "Its arguments: " + string.Join("; ", t.Props.Select(p => $"{p.Key} ({((D)p.Value)["type"]}{(t.Required.Contains(p.Key) ? ", required" : "")}): {((D)p.Value)["description"]}"));
        // What a caller sent, checked to be whole JSON first: Json.Parse reads what it can, and a call cut off in the middle ran with
        // the arguments that were left. (System.Text.Json also stops at 64 levels, where Json.Parse would end the program.)
        static object Sent(string s)
        {
            using (System.Text.Json.JsonDocument.Parse(s, new System.Text.Json.JsonDocumentOptions { AllowTrailingCommas = true })) { }
            return Json.Parse(s);
        }
        static string NoTool(string name) { var near = Tools.Select(t => t.Name).Where(n => n.Contains(name ?? "\0") || Dist(n, name ?? "") <= 3).Take(4).ToList(); return $"No tool '{name}'." + (near.Count > 0 ? " Nearest: " + string.Join(", ", near) + "." : "") + " 'agent tools' lists every tool with its arguments; lab_guide explains how the Test Lab works."; }
        static string Nearest(string k, IEnumerable<string> names) => names.Select(n => new { n, d = Dist(n, k) }).Where(x => x.d <= Math.Max(2, k.Length / 3) || x.n.Contains(k) || k.Contains(x.n)).OrderBy(x => x.d).Select(x => x.n).FirstOrDefault();
        static int Dist(string a, string b)   // (edit distance, for "did you mean")
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i; for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++) d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }
        // Which system's words a tool's description has: an agent reads them to choose.
        static bool OnLinux => Os.Name == "Linux";
        static void Add(string name, string desc, string[] props, string[] required, Func<object, object> run)
        {
            var t = new Tool { Name = name, Desc = Words.Folder(desc), Required = required ?? new string[0], Run = run };
            // props: "name:type:description"
            foreach (var p in props ?? new string[0])
            {
                var x = Words.Folder(p).Split(new[] { ':' }, 3);
                if (x[1] == "strings") t.Props[x[0]] = new D { ["type"] = "array", ["items"] = new D { ["type"] = "string" }, ["description"] = x[2] };
                else if (x[1] == "map") t.Props[x[0]] = new D { ["type"] = "object", ["additionalProperties"] = new D { ["type"] = "string" }, ["description"] = x[2] };
                else t.Props[x[0]] = new D { ["type"] = x[1], ["description"] = x[2] };
            }
            Tools.Add(t);
        }
        static string S(object a, string k) { var v = Json.S(a, k); return string.IsNullOrEmpty(v) ? null : v; }
        static int I(object a, string k, int def) { var v = Json.N(a, k); return v == null ? def : (int)v.Value; }
        static bool B(object a, string k, bool def = false) => Json.At(a, k) == null ? def : Json.B(a, k);

        // ---- helpers ----
        static string TextOf(string path, int max = 60000)
        {
            if (!File.Exists(path)) return null; var t = U.Read(path);
            return t.Length > max ? t.Substring(0, max) + $"\n... (cut at {max} characters; the whole file: {path})" : t;
        }
        // The verdict of a settings exploration: each value's fps (one number a run), the best, real or noise, and for
        // values that are sizes (a scale such as 0.5, or 2560x1440) what holds the game back. No side effects: tested
        // by the self test.
        public static Dictionary<string, object> ExploreVerdict(List<Tuple<string, double[]>> byValue)
        {
            var rows = byValue.Where(x => x.Item2.Length > 0).Select(x => new { Value = x.Item1, Fps = x.Item2.Average(), Lo = x.Item2.Min(), Hi = x.Item2.Max(), N = x.Item2.Length }).OrderByDescending(x => x.Fps).ToList();
            var best = rows[0]; var next = rows[1]; double spread = Math.Max(0.5, rows.Max(x => x.Hi - x.Lo));
            bool real = best.N >= 2 && next.N >= 2 && best.Lo > next.Hi && best.Fps - next.Fps > spread;
            var d = new Dictionary<string, object> { ["values"] = rows.Select(x => (object)new Dictionary<string, object> { ["value"] = x.Value, ["fps"] = Math.Round(x.Fps, 1), ["runs"] = x.N, ["fps_lowest_run"] = Math.Round(x.Lo, 1), ["fps_highest_run"] = Math.Round(x.Hi, 1) }).ToList(),
                ["best"] = best.Value, ["verdict"] = (best.N < 2 || next.N < 2 ? "NOT ENOUGH RUNS" : real ? "REAL" : "NOISE") + $": {best.Value} gives {best.Fps:0.0} fps, {next.Value} {next.Fps:0.0} (runs of one value differ by up to {spread:0.0} fps)" };
            Func<string, double> px = v => { var m = Regex.Match(v, @"^(\d+)x(\d+)$"); if (m.Success) return double.Parse(m.Groups[1].Value) * double.Parse(m.Groups[2].Value); return U.TryD(v, out var s) && s > 0 ? s * s : 0; };
            var sized = rows.Where(x => px(x.Value) > 0).OrderBy(x => px(x.Value)).ToList();
            if (sized.Count >= 2 && px(sized.Last().Value) >= 1.5 * px(sized[0].Value))
            {
                var few = sized[0]; var many = sized.Last(); double gain = 100 * (few.Fps - many.Fps) / many.Fps, fewer = 100 * (1 - px(few.Value) / px(many.Value));
                d["held_back_by"] = (gain < 5 ? "The CPU" : gain >= 20 ? "The graphics card" : "Both, the graphics card a little more") + $": with {fewer:0}% fewer pixels ({few.Value} against {many.Value}) the fps went from {many.Fps:0.0} to {few.Fps:0.0} ({gain:+0;-0}%)" + (gain < 5 ? ". A faster card or a lower resolution will not help this build; its CPU work is the limit." : gain >= 20 ? ". The card is the limit: resolution, upscaling and graphics settings decide the fps." : ".");
            }
            return d;
        }
        // What was odd about one run, from its analysis: each a sentence. Empty when nothing was.
        static List<string> Oddities(object j)
        {
            var s = new List<string>(); object fr = Json.At(j, "frames");
            if (Json.S(j, "closed_because") != null) s.Add($"It closed: {Json.S(j, "closed_because")}.");
            var ct = Json.At(j, "compiled_while_timed"); if (ct != null && U.D(Json.S(ct, "seconds")) >= 2) s.Add($"Shaders were still being compiled in {Json.S(ct, "seconds")} of its {Json.S(ct, "of_seconds")} timed seconds, which lowers the fps and causes stutters: it was not fully warmed up.");
            if (Json.At(j, "stutter_causes") is System.Collections.IEnumerable sc) { var top = sc.Cast<object>().FirstOrDefault(); if (top != null) s.Add($"It had {Json.S(fr, "stutters")} stutters; {Json.S(top, "share_pct")}% of the stutter time was: {Json.S(top, "cause")}."); }
            var tw = Json.At(j, "same_views_twice"); if (tw != null && Json.S(tw, "steady") == "False") s.Add($"It was not steady: the second pass over the same views was {Json.S(tw, "second_pass_slower_pct")}% slower than the first.");
            var vm = Json.At(j, "video_memory"); if (vm != null && U.D(Json.S(vm, "shared_peak_mb")) - U.D(Json.S(vm, "shared_start_mb")) >= 300) s.Add("The card's own memory was full and data moved to the PC's memory.");
            if (Frames.Covered(fr)) s.Add("Its window was covered, so long gaps in its recording are not real stutters.");
            var ac = Json.At(j, "after_cpu"); if (ac != null && U.D(Json.S(ac, "other_programs_pct")) >= 5) s.Add($"Other programs used {Json.S(ac, "other_programs_pct")}% of the CPU at the time.");
            var mem = Json.At(j, "memory"); if (mem != null && U.D(Json.S(mem, "ram_free_min_mb")) > 0 && U.D(Json.S(mem, "ram_free_min_mb")) < 1024) s.Add("The PC was short of RAM (under 1 GB free).");
            return s;
        }
        // Why one run got the result it did, in a few sentences.
        static List<string> WhyOne(object j)
        {
            var s = new List<string>(); object fr = Json.At(j, "frames");
            if (fr != null && U.D(Json.S(fr, "fps_median")) > 0) s.Add($"It ran at {U.D(Json.S(fr, "fps_median")):0.0} fps (1% low {U.D(Json.S(fr, "fps_1pct_low")):0.0}), a usual frame of {U.D(Json.S(fr, "frametime_median_ms")):0.0} ms.");
            else s.Add($"It was not timed: {Json.S(j, "result")}.");
            if (Json.S(j, "bottleneck") != null) s.Add($"Held back by: {Json.S(j, "bottleneck")} ({Json.S(j, "bottleneck_evidence")}).");
            var bd = Json.At(j, "by_direction"); if (bd != null) s.Add($"The fps depends on where the camera looks: the heaviest view takes {Json.S(bd, "heaviest_ms")} ms a frame, the lightest {Json.S(bd, "lightest_ms")} ms.");
            s.AddRange(Oddities(j)); if (Json.S(j, "how_it_went") != null) s.Add("How the run went: " + Json.S(j, "how_it_went") + ".");
            if (U.D(Json.S(fr, "stutters")) == 0 && fr != null && U.D(Json.S(fr, "fps_median")) > 0) s.Add("No stutters (no frame over twice the usual).");
            return s;
        }

        // A name for a run or a build. (no '.' at its ends either: the folder "v1.0." cannot be made on Windows, and Report.ExportRun
        //  refuses it, so the finished run's result was never written)
        static string Safe(string s) => Regex.Replace(s ?? "", "[^A-Za-z0-9._-]", "-").Trim('-', '.');
        // A text that goes on one line of a queue file: a line break in it would make a line of its own there.
        static string OneLine(string s) => s == null ? null : Regex.Replace(s, @"\s*[\r\n]+\s*", " ").Trim();
        // The queue lines an agent gave, one line each (a text with line breaks in it is several lines), so what is checked is what is written.
        static List<string> QueueLines(object a, string k) => Json.L(a, k).SelectMany(x => Convert.ToString(x, U.Inv).Split('\r', '\n')).Select(x => x.Trim()).Where(x => x != "").ToList();
        static string Status(string label) { var f = Lab.R(label + "-status.txt"); return File.Exists(f) ? U.Read(f).Trim() : null; }
        static string ExportDir(string label) => Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label));
        static bool WindowOpen() { var hb = Lab.R("window-heartbeat.txt"); return File.Exists(hb) && (DateTime.Now - File.GetLastWriteTime(hb)).TotalSeconds < 30; }
        static string CurrentRun() => WindowOpen() && File.Exists(Lab.R("current-run.txt")) ? U.First(Lab.R("current-run.txt")) : null;
        static string[] QueueFiles() => Lab.QueueFiles(Lab.Queue).OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToArray();
        static string[] PausedFiles() => Directory.Exists(Lab.Paused) ? Directory.GetFiles(Lab.Paused, "*.txt") : new string[0];
        // The game started with the window's Play (play-open.txt: build, process id, when), if it still runs; else, with no
        // test going on, any game that runs.
        static string Playing(string cur)
        {
            try
            {
                var l = U.Lines(Lab.R("play-open.txt"));
                if (l.Length >= 3 && int.TryParse(l[1], out var pid) && Os.Processes.Alive(pid)) return $"{l[0]} started with Play at {l[2]}: queued tests wait until it is closed";
            }
            catch { }
            return U.GameRunning() && cur == null ? "a game started with Play (or by hand) is running" : null;
        }
        // Why queued tests are waiting for a game the person runs (runner-waiting.txt, written by the runner), or null.
        static string WaitNote()
        {
            try { var f = Lab.R("runner-waiting.txt"); if (WindowOpen() && File.Exists(f)) return $"queued tests wait: {U.Read(f).Trim()}. They start when it is closed (the Test Lab never closes it)"; } catch { }
            return null;
        }
        // Why a run's name cannot be used for a new test, or null when it is free: a run of that name finished, is going on
        // or was tried (its status file; one refused by the queue check may be used again), or a test of that name is
        // queued, paused or held. The runner refuses a finished name only when it takes the file, and then writes no status,
        // so wait_for_runs would see the first run's "done" for both: the tools refuse the name at once instead.
        static string NameInUse(string label)
        {
            var st = Lab.R(label + "-status.txt");
            try { if (File.Exists(st) && !U.Read(st).StartsWith("not run: queue file refused")) return $"The name '{label}' was used before (it has a status: {U.First(st)})."; } catch { }
            try { var cur = Lab.R("current-run.txt"); if (File.Exists(cur) && U.First(cur).Trim('\uFEFF').Trim() == label) return $"'{label}' is the run going on: pick another name."; } catch { }
            foreach (var dir in new[] { Lab.Queue, Lab.Paused, Lab.R("queue-held") })
                foreach (var f in Lab.QueueFiles(dir)) { string l; try { l = U.First(f).Trim('\uFEFF').Trim(); } catch { continue; } if (l == label) return $"A test named '{label}' is already in {Path.GetFileName(dir)} ({Path.GetFileName(f)}): pick another name."; }
            return null;
        }
        // The start of a queue file's name that puts it before all others now. The queue runs in ordinal name order: the window's
        // drag names files "0-01-...", so it is "0-00" and a number that gets lower with time (the newest ask goes first); the
        // window's own drag takes the whole of it off again.
        static string Front() => "0-00" + (long.MaxValue - DateTime.UtcNow.Ticks).ToString("D19") + "-";
        static string QueueName(object a, string rest) => (B(a, "first") ? Front() : "t") + rest;
        // The queued tests a name stands for: that run, or that setup's runs; else (a set, an exploration) every one that starts with it.
        static string[] QueuedAs(IEnumerable<string> files, string name)
        {
            var all = files.Select(f => new { f, l = U.First(f) }).ToList(); var own = all.Where(x => x.l == name || Regex.Replace(x.l, @"(-r\d+|-round\d+|-warm\d*)$", "") == name).ToList();
            return (own.Count > 0 ? own : all.Where(x => x.l.StartsWith(name + "-", StringComparison.Ordinal)).ToList()).Select(x => x.f).ToArray();
        }
        static string AskWindow(string action, D data)
        {
            var rq = Lab.R("agent-requests"); Directory.CreateDirectory(rq);
            var id = $"{DateTime.Now:yyyyMMddHHmmssfff}-{action}";
            File.WriteAllText(Path.Combine(rq, id + ".tmp"), Json.Write(new D { ["action"] = action, ["data"] = data, ["asked"] = DateTime.Now.ToString("s") }, false));
            File.Move(Path.Combine(rq, id + ".tmp"), Path.Combine(rq, id + ".json")); return id;
        }
        // ToolSet: the capture tools the run used (RunTools: "" = none); each set has its leaderboard. Profiled: it had some.
        class RunRow { public string Label, Setup, Build, Console, When, Result, Why, TimedBy, ToolSet; public double Fps; public double? Low; public bool Warm; public bool Profiled => ToolSet != RunTools.Plain; }
        static List<RunRow> RunsTable() { var saved = SavedResult.Ranked().ToList(); HandRepeats(saved); return saved.Select(r => new RunRow
        {
            Label = r.Label, Setup = Data.GroupKey(r.Label), Build = r.Build, Console = r.Mode == "S" ? "series-s" : "series-x",
            When = r.When, Result = r.Result, Why = r.Why, Fps = r.Fps, Low = r.Low, TimedBy = r.Method,
            Warm = Regex.IsMatch(r.Label, @"-warm\d*$"), ToolSet = r.Tools
        }).ToList(); }
        // Repeats named by hand ("x-a", "x-b") are one setup, as on the window's board (Data.HandRepeats). The window reads them for
        // itself; an agent is a program of its own. Read again only when a run or the archive list changed.
        static string repeatsOf;
        static void HandRepeats(List<SavedResult> saved)
        {
            string Stem(string label) => Regex.Replace(label, @"-[a-z](-r\d+|-round\d+)?$", "");
            var lettered = saved.Where(r => Stem(r.Label) != r.Label).GroupBy(r => Stem(r.Label)).Where(g => g.Count() > 1).SelectMany(g => g).ToList(); var kept = Data.ArchivedKept();
            var now = string.Join("|", lettered.Select(r => r.Label + "," + r.Tools + "," + Data.ArchivedRun(r.Mode, r.Label, kept)).Concat(saved.Select(r => r.Label))); if (now == repeatsOf) return; repeatsOf = now;
            var hidden = new HashSet<string>(lettered.Where(r => Data.ArchivedRun(r.Mode, r.Label, kept)).Select(r => r.Label));
            Data.SetHandRepeats(Data.HandRepeats(lettered.Select(r =>
            {
                var work = Measurement.ForRun(r.Label); var set = Setups.SettingsOf(new Setup { Labels = r.Label });
                return new KeyValuePair<string, string>(r.Label, work == null || set.Count == 0 ? null : string.Join("|", new[] { r.Mode, r.Build, r.Tools, r.Method, work }.Concat(set.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value))));
            }), hidden.Contains));
        }
        // A setup as the window's leaderboard has it (name, runs, median, noise, note), by setup or run name.
        static double TypicalNoise()
        {
            var sds = RunsTable().Where(r => !r.Warm && !r.Profiled && r.TimedBy != "RouteBench").GroupBy(r => r.Console + "|" + r.Setup).Select(g => Data.Sd(g.Select(r => r.Fps))).Where(v => v != null).Select(v => v.Value).ToList();
            return sds.Count >= 3 ? Math.Max(0.2, U.Median(sds)) : 0.5;
        }
        // The set of capture tools a name stands for: its plain runs when it has any (as before there were boards per set),
        // else the set of its newest run.
        static string SetFor(List<RunRow> rows) => rows.Any(r => r.ToolSet == RunTools.Plain) ? RunTools.Plain : rows[rows.Count - 1].ToolSet;
        // tools: the set of capture tools (its leaderboard); null: SetFor (its plain runs if it has any).
        static Setup RowOf(string n, string console = null, string tools = null)
        {
            var all = RunsTable().Where(r => !r.Warm && (console == null || r.Console == console)).ToList(); var rows = all.Where(r => r.Label == n || r.Setup == n).ToList();
            if (rows.Count == 0) rows = all.Where(r => Regex.Replace(r.Label, @"(-r\d+|-round\d+)$", "") == n).ToList();   // (one of the repeats named by hand, by its own name)
            if (rows.Count == 0) return null;
            var set = tools ?? SetFor(rows); rows = rows.Where(r => r.ToolSet == set).ToList(); if (rows.Count == 0) return null;
            rows = rows.Where(r => r.Console == rows[rows.Count - 1].Console).ToList(); var sd = Data.Sd(rows.Select(r => r.Fps)); string mode = rows[0].Console == "series-s" ? "S" : "X"; string key = rows.Any(r => r.Setup == n) ? n : rows[0].Setup;
            var methods = rows.Select(r => r.TimedBy).Distinct().ToList();
            return new Setup { Key = key, Name = key, Mode = mode, Tools = set, Build = rows[0].Build, Labels = string.Join("|", rows.Select(r => r.Label)), Runs = rows.Count, Method = methods.Count == 1 ? methods[0] : "mixed timers",
                Samples = rows.Select(r => r.Fps).ToArray(), Med = Data.OfRuns(rows.Select(r => r.Fps)), Fps = U.F(Data.OfRuns(rows.Select(r => r.Fps)), "0.0"), Noise = sd ?? TypicalNoise(), NoiseKnown = sd != null, Note = Data.Note(mode, key), Archived = Data.Archived().Contains(mode + "|" + key) };
        }
        // The newest run a build's name stands for, and each build's newest run with an analysis: its plain runs when it has any, else
        // its newest with capture tools (as SetFor); never one whose frames were partly made up, which is on no real board.
        static IEnumerable<RunRow> NewestFirst(IEnumerable<RunRow> rows) => rows.Where(r => !r.ToolSet.Contains(RunTools.GenFrames)).Reverse().OrderBy(r => r.ToolSet == RunTools.Plain ? 0 : 1);
        static RunRow NewestOf(IEnumerable<RunRow> rows, string build) => NewestFirst(rows.Where(r => !r.Warm && r.Fps > 0 && string.Equals(r.Build, build, StringComparison.OrdinalIgnoreCase))).FirstOrDefault();
        static void NewestMetrics(List<RunRow> rows, List<RunRow> every, out Dictionary<string, Dictionary<string, double>> data, out Dictionary<string, Tuple<string, double>> used)
        {
            data = new Dictionary<string, Dictionary<string, double>>(); used = new Dictionary<string, Tuple<string, double>>();
            foreach (var g in rows.GroupBy(r => r.Build)) foreach (var r in NewestFirst(g)) { var m = BuildMap.Metrics(ExportDir(r.Label)); if (m.Count == 0) continue; data[g.Key] = m; used[g.Key] = Tuple.Create(r.Label, r.Fps); break; }
            // (the pass-by-pass times come from a run of the build's own pass timer, which is slower: only its "card: " parts are taken)
            foreach (var b in data.Keys.ToList()) { var ct = every.LastOrDefault(r => r.Build == b && r.ToolSet == RunTools.SetName(new[] { RunTools.Plain, "Card times" })); if (ct != null) foreach (var kv in BuildMap.Metrics(ExportDir(ct.Label)).Where(x => x.Key.StartsWith("card: "))) data[b][kv.Key] = kv.Value; }
        }
        static string SetupSpec(string n)
        {
            var row = RowOf(n);
            return row == null ? null : CompareExport.Spec(n, row.Mode, row.Labels);
        }
        static D Folders() => new D { ["lab"] = Lab.Root, ["results"] = Lab.Export, ["internal"] = Lab.Results, ["builds"] = Lab.Builds, ["tools"] = Lab.Tools, ["game"] = Lab.GameDir };
        static object Reference()
        {
            var bl = Lab.R("baseline-label.txt"); if (!File.Exists(bl)) return null; var lab = U.First(bl);
            var refs = RunsTable().Where(r => r.Label.StartsWith(lab) && !r.Warm && !r.Profiled).Select(r => r.Fps).ToList(); refs = refs.Skip(Math.Max(0, refs.Count - 4)).ToList();
            return new D { ["prefix"] = lab, ["median_fps_of_last_runs"] = refs.Count > 0 ? (object)Math.Round(U.Median(refs), 2) : null, ["runs"] = refs.Count };
        }
        static D Origin(string dir)
        {
            string from = "", commit = "";
            foreach (var l in U.Lines(Path.Combine(dir, "downloaded-from.txt"))) { if (l.StartsWith("link: ")) from = l.Substring(6); else if (l.StartsWith("commit: ")) commit = l.Substring(8); }
            return new D { ["source"] = from, ["commit"] = commit };
        }
        static string RunPart(string r, int n) => r == "warm" ? "warm-up" : $"run {r.Substring(1)} of {n}";

        static void Define()
        {
            Add("lab_guide", "How the Leonida Test Lab works for an agent: folders, how a benchmark is run and measured, every queue key, the iteration loop. Read this first.", null, null,
                a => TextOf(Path.Combine(Lab.Root, "AGENTS.md"), 80000) ?? "AGENTS.md is missing beside the Test Lab.");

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
                try { var drive = Os.Name == "Linux" ? "the disk with " + Lab.Results : Path.GetPathRoot(Lab.Results); var free = new DriveInfo(Lab.Results).AvailableFreeSpace / 1073741824.0; if (free < 15) bad.Add($"only {free:0} GB free on {drive}: a batch can fill it (15 GB or more is safe)"); else notes.Add($"{free:0} GB free on {drive}"); } catch { }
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
                    ["paused"] = p.Length > 0 && q.Length == 0,
                    ["queued"] = q.Select(f => { var l = U.Lines(f); return new D { ["file"] = Path.GetFileName(f), ["label"] = l.Length > 0 ? l[0] : "", ["why"] = U.Key(l, "WHY") ?? "" }; }).ToList(),
                    ["paused_items"] = p.Select(Path.GetFileName).ToList(), ["recent_events"] = U.Tail(Lab.R("runner-events.txt"), I(a, "events", 25)),
                    ["selected_build"] = File.Exists(Lab.R("selected-build.txt")) ? U.First(Lab.R("selected-build.txt")) : null,
                    ["playing"] = open ? Playing(cur) : null, ["tests_waiting"] = WaitNote(), ["folders"] = Folders() };
            });

            Add("list_builds", "Every build in the Builds folder: its path (edit its source there), source code or a ready victory.exe, where it came from, and its results so far.", null, null, a =>
            {
                var runs = RunsTable(); var l = new List<object>();
                if (Directory.Exists(Lab.Builds)) foreach (var d in Directory.GetDirectories(Lab.Builds).Where(x => !Path.GetFileName(x).StartsWith("_")).OrderBy(x => x))   // (_download-...: one that is still coming)
                {
                    bool src = File.Exists(Path.Combine(d, "Cargo.toml")); var name = Path.GetFileName(d); var o = Origin(d);
                    var mine = runs.Where(r => r.Build == name && !r.Warm && !r.Profiled).ToList();
                    Func<string, object> best = c => { var v = mine.Where(r => r.Console == c).Select(r => r.Fps).ToList(); return v.Count > 0 ? (object)v.Max() : null; };
                    l.Add(new D { ["name"] = name, ["path"] = d, ["kind"] = src ? "source (built by the runner)" : "ready exe", ["engine"] = Engine.OfTree(d).Name, ["built"] = File.Exists(Engine.OfTree(d).Built(d)),
                        ["source"] = o["source"], ["commit"] = o["commit"], ["measured_runs"] = mine.Count, ["best_series_x"] = best("series-x"), ["best_series_s"] = best("series-s") });
                }
                return l;
            });

            Add("route_leaderboard", "Rank camera flights separately by route, input, console and tools. Legacy records use saved names and settings.", null, null, a =>
            {
                var flights = RunsTable().Where(r => !r.Warm && r.TimedBy == "RouteBench" && !r.ToolSet.Contains(RunTools.GenFrames)
                    && RunQuality.Check(null, 0, false, RouteResult.Parse(r.Result)) == null)
                    .Select(r => new { Row = r, Board = Measurement.RouteBoard(r.Label, r.ToolSet) }).Where(x => x.Board != null);
                return flights.GroupBy(x => new { x.Board, x.Row.Console }).Select(g => new D
                {
                    ["board"] = g.Key.Board, ["console"] = g.Key.Console,
                    ["setups"] = g.Select(x => x.Row).GroupBy(r => new { r.Build, r.Setup }).Select(s => new D
                    {
                        ["build"] = s.Key.Build, ["setup"] = s.Key.Setup, ["median_fps"] = Data.OfRuns(s.Select(r => r.Fps)),
                        ["low"] = Data.OfRuns(s.Select(r => r.Low.Value)), ["runs"] = s.Count(), ["labels"] = s.Select(r => r.Label).ToArray()
                    }).OrderByDescending(s => (double)s["median_fps"]).ToArray()
                }).ToArray();
            });
            Add("leaderboard", "A leaderboard: every setup (a name with its repeat runs) ranked by median fps, with the 1% low, as the window shows it. There is one leaderboard per set of capture tools the runs used (captures cost frames: only like is compared with like); plain runs (no capture tools) by default. Warm-ups are left out.", new[] { "console:string:series-x, series-s or all (default all)", "tools:string:The set of capture tools: none (default: plain runs), all (every set, each setup with its tool_set), or a set as tool_sets lists it, e.g. WPR or WPR + RGP", "limit:integer:Most setups per console (default 30)", "search:string:Only setups with this text in their name, build or note", "archived:boolean:Include archived setups (left out by default)" }, null, a =>
            {
                var c = S(a, "console") ?? "all"; int lim = I(a, "limit", 30); var o = new D(); var notes = Data.Notes(); var arch = Data.Archived(); bool all = B(a, "archived"); var find = S(a, "search");
                o["usual_noise_fps"] = Math.Round(TypicalNoise(), 2);
                var rows = RunsTable().Where(r => r.TimedBy != "RouteBench" && !r.Warm && !Regex.IsMatch(r.Label, "prewarm|profile|nsys") && !Regex.IsMatch(r.Why, "first play|first start")).ToList();
                var sets = rows.Select(r => r.ToolSet).Distinct().OrderBy(x => x == "" ? "" : "~" + x).ToList();
                o["tool_sets"] = sets.Select(x => (object)new D { ["tools"] = RunTools.Shown(x), ["runs"] = rows.Count(r => r.ToolSet == x) }).ToList();
                var want = (S(a, "tools") ?? "none").Trim(); bool every = want.Equals("all", StringComparison.OrdinalIgnoreCase);
                string pick = every ? null : want == "" || want.Equals("none", StringComparison.OrdinalIgnoreCase) || want.Equals(RunTools.Shown(RunTools.Plain), StringComparison.OrdinalIgnoreCase) ? RunTools.Plain : sets.FirstOrDefault(x => x.Equals(want, StringComparison.OrdinalIgnoreCase)) ?? RunTools.SetName(want.Split('+').Select(x => x.Trim()));
                o["tools"] = every ? "all" : RunTools.Shown(pick);
                if (!every) rows = rows.Where(r => r.ToolSet == pick).ToList();
                foreach (var m in new[] { "series-x", "series-s" })
                {
                    if (c != "all" && c != m) continue;
                    o[m] = rows.Where(r => r.Console == m).GroupBy(r => r.ToolSet + "|" + r.Setup).Select(g =>
                    {
                        var lo = g.Where(r => r.Low != null).Select(r => r.Low.Value).ToList();
                        return new D { ["setup"] = g.First().Setup, ["tool_set"] = RunTools.Shown(g.First().ToolSet), ["build"] = g.First().Build, ["median_fps"] = Math.Round(Data.OfRuns(g.Select(r => r.Fps)), 2), ["best_fps"] = g.Max(r => r.Fps),
                            ["median_1pct_low"] = lo.Count > 0 ? (object)Math.Round(Data.OfRuns(lo), 2) : null, ["runs"] = g.Count(), ["labels"] = g.Select(r => r.Label).ToList(), ["timed_by"] = g.First().TimedBy,
                            ["noise_fps"] = Data.Sd(g.Select(r => r.Fps)) is double sd ? (object)Math.Round(sd, 2) : null, ["note"] = notes.TryGetValue((m == "series-s" ? "S|" : "X|") + g.First().Setup, out var nt) ? nt : null, ["archived"] = arch.Contains((m == "series-s" ? "S|" : "X|") + g.First().Setup) };
                    }).Where(d => (all || !(bool)d["archived"]) && (find == null || ((string)d["setup"] + " " + d["build"] + " " + d["note"]).IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0)).OrderByDescending(d => (double)d["median_fps"]).Take(lim).ToList();
                }
                return o;
            });

            Add("list_runs", "Runs, newest first, with fps, 1% low, console, build and result. Filter by build or setup name. include_unmeasured adds the 80 newest that fit and were not counted.", new[] { "build:string:Only runs of this build (folder name)", "setup:string:Only runs whose name starts with this", "limit:integer:Most runs (default 40)", "include_unmeasured:boolean:Also runs that did not finish or were not counted" }, null, a =>
            {
                var rows = RunsTable(); string b = S(a, "build"), s = S(a, "setup");
                if (b != null) rows = rows.Where(r => r.Build == b).ToList(); if (s != null) rows = rows.Where(r => r.Label.StartsWith(s)).ToList();
                var outp = rows.Skip(Math.Max(0, rows.Count - I(a, "limit", 40))).Reverse().Select(r => (object)new D { ["label"] = r.Label, ["setup"] = r.Setup, ["build"] = r.Build, ["console"] = r.Console, ["when"] = r.When, ["fps"] = r.Fps, ["low"] = r.Low, ["timed_by"] = r.TimedBy, ["result"] = r.Result, ["warm"] = r.Warm, ["profiled"] = r.Profiled, ["tool_set"] = RunTools.Shown(r.ToolSet), ["why"] = r.Why }).ToList();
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
                return new D { ["label"] = l, ["status"] = saved?.Result ?? Status(l), ["info"] = new D { ["console"] = info.Mode == "S" ? "series-s" : "series-x", ["build"] = info.Build, ["why"] = info.Why },
                    ["tool_set"] = RunTools.Shown(RunTools.Of(l)), ["tools"] = File.Exists(Lab.R(l + "-tools.txt")) ? RunTools.ToolsFile(l).Where(kv => kv.Key != "set").ToDictionary(kv => kv.Key, kv => (object)kv.Value) : null, ["captures"] = Report.Captures(l),
                    ["frames"] = saved == null ? (object)(RouteResult.Parse(Status(l))?.Stats() ?? Frames.Stats(Lab.R(l + "-presentmon.csv"))) : saved.Frames,
                    ["counted"] = saved == null ? null : (object)saved.Counted, ["busiest_game_threads"] = U.Csv(Lab.R(l + "-threads.csv")).Take(10).Select(t => (object)new D { ["thread"] = t.Get("name") != "" ? t.Get("name") : "thread " + t.Get("thread_id"), ["average_pct_of_one_core"] = U.D(t.Get("average_pct_of_one_core")), ["highest_pct"] = U.D(t.Get("highest_pct")) }).ToList(), ["settings"] = TextOf(Lab.R(l + "-switches.txt"), 20000), ["run_md"] = TextOf(Path.Combine(dir, "run.md"), 30000),
                    ["warnings"] = TextOf(Path.Combine(dir, "game-warnings.txt"), 12000),
                    ["export_folder"] = Directory.Exists(dir) ? dir : null, ["note"] = File.Exists(Path.Combine(dir, "note.txt")) ? U.Read(Path.Combine(dir, "note.txt")).Trim() : null, ["crash_record"] = File.Exists(Lab.R(l + "-crash.txt")) ? U.Read(Lab.R(l + "-crash.txt")) : null,
                    ["files"] = Directory.GetFiles(Lab.Results, l + "*").Where(f => Regex.IsMatch(Path.GetFileName(f), "^" + Regex.Escape(l) + "([-.]|$)")).ToList() };
            });

            Add("get_frame_detail", "The full frame-time breakdown of a run (frames.md): every PresentMon number with its meaning, the spread, second by second CPU/GPU/power, every stutter with its cause.", new[] { "label:string:The run's name", "max_chars:integer:Cut after this many characters (default 60000)" }, new[] { "label" },
                a => TextOf(Path.Combine(ExportDir(S(a, "label")), "frames.md"), I(a, "max_chars", 60000)) ?? $"No frames.md for {S(a, "label")}.");

            Add("compare", "Two setups (or two runs) side by side: every number of each (fps, lows, frame times, stutters, CPU and GPU busy, PC activity), the difference in %, which is better, and the settings that differ. Names as on the leaderboard, or run names.", new[] { "a:string:First setup or run", "b:string:Second setup or run" }, new[] { "a", "b" }, a =>
            {
                var left = RowOf(S(a, "a")); var right = RowOf(S(a, "b"));
                string sa = left == null ? null : CompareExport.Spec(S(a, "a"), left.Mode, left.Labels);
                string sb = right == null ? null : CompareExport.Spec(S(a, "b"), right.Mode, right.Labels);
                if (sa == null || sb == null) return $"Not found: {string.Join(", ", new[] { sa == null ? S(a, "a") : null, sb == null ? S(a, "b") : null }.Where(x => x != null))} (use leaderboard or list_runs for names).";
                var mismatch = Setups.ComparisonMismatch(left, right);
                var x = CompareExport.Load(sa); var y = CompareExport.Load(sb);
                var nums = CompareExport.Rows.Select(d => CompareExport.Row(x, y, d, mismatch == null)).Where(r => r != null).Select(r => (object)new D { ["number"] = r[0], ["a"] = r[1], ["b"] = r[2], ["b_vs_a"] = r[3], ["better"] = r[4] }).ToList();
                var keys = x.Settings.Keys.Concat(y.Settings.Keys).Distinct().OrderBy(k => k);
                Func<Dictionary<string, string>, string, string> g = (d, k) => d.TryGetValue(k, out var v) ? v : null;
                return new D { ["a"] = S(a, "a"), ["b"] = S(a, "b"), ["a_runs"] = x.Runs.Select(r => r.Label).ToList(), ["b_runs"] = y.Runs.Select(r => r.Label).ToList(), ["numbers"] = nums,
                    ["settings_that_differ"] = keys.Where(k => g(x.Settings, k) != g(y.Settings, k)).Select(k => (object)new D { ["setting"] = k, ["a"] = g(x.Settings, k), ["b"] = g(y.Settings, k) }).ToList(),
                    ["verdict"] = Setups.VerdictOf(left, right, mismatch, out var realGap),
                    ["tool_sets"] = new D { ["a"] = RunTools.Shown(left.Tools), ["b"] = RunTools.Shown(right.Tools) },
                    ["like_for_like"] = mismatch == null,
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
                        outp = pick is string ps ? ps : Json.Write(pick);
                    }
                    else
                    {
                        outp = U.Read(Path.Combine(rd, "analysis.md"));
                        if (cat != null) { var m = System.Text.RegularExpressions.Regex.Match(outp, @"(?ims)^# " + System.Text.RegularExpressions.Regex.Escape(cat) + @"\s*$(.*?)(?=^# |\z)"); outp = m.Success ? "# " + cat + m.Groups[1].Value : "No such category in this run. Categories: " + string.Join(", ", Analysis.Categories); }
                    }
                    if (outp.Length > max) outp = outp.Substring(0, max) + "\n[cut]";
                    return outp + "\nFolder: " + rd + "\nFiles: analysis.md, analysis.json, analysis-*.png, frame-parts.csv, log-metrics.csv, thread-waits.csv, memory.csv, pc-activity.csv, frametimes.csv";
                });
            Add("get_play_log", "The log of a game started with Play: auto-scorecard (driving FPS range, 99th frametime, VRAM/RAM peak, dropped draws, slow compiles, active switches), how it was started, errors, and tail lines. The last 12 are kept.", new[] { "build:string:Only logs of this build (default: the newest of any)", "tail_lines:integer:How many lines from the end (default 120)" }, null,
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
                    return f0.FullName + "\n\n" + string.Join("\n", l.Take(4)) + "\n\n" + string.Join("\n", card) + "\n\nErrors in it:\n" + string.Join("\n", errs) + "\n\nLast lines:\n" + string.Join("\n", l.Skip(Math.Max(0, l.Length - n)));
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

            Add("queue_benchmark", "Queues a benchmark of a build, as the window's Benchmark button does: built if it is source code, run from the benchmark save, timed with PresentMon (Settings' TIMED SECONDS) from the benchmark's spot, ranked. Give a build in the Builds folder, or a link (GitHub page, branch, release, .zip), a folder or a victory.exe. Returns the run names. The first benchmark of a session shows the person one Windows permission prompt (fps timing needs it).",
                new[] { "build:string:A build in the Builds folder (see list_builds)", "link:string:Or a GitHub link or .zip to download", "folder:string:Or a folder with source code or a victory.exe", "exe:string:Or a victory.exe to run as it is", "name:string:Name of this setup (default: the build and the time); runs are <name>-warm, <name>-r1, ...",
                    "console:string:series-x (default) or series-s", "runs:integer:Measured runs after the warm-up (default 1; use 3 to decide between close results)", "warmup:boolean:A warm-up run first, not counted (default true)", "settings:map:Extra game settings (VICTORY_*, or the build's own prefix such as LARP_*), name to value (an empty value unsets one)",
                    "compile:boolean:Allow compiling for these runs. A build is compiled only when its source code or features changed since it was built; give true after you changed the source (not needed when Compile is on in the settings), or the game as built before is tested", "settings_tools:boolean:Use the tools turned on in Settings (ToolOn.<id>, default true); false writes TOOLS=0: only what this call asks for (speed tests that must not get a capture)", "features:string:Extra cargo features, comma separated", "launcher:boolean:Run it with the settings its own launcher gives it (default true)", "why:string:Why this test (shown in the window)", "first:boolean:Put it at the front of the queue" }, null, a =>
            {
                var kinds = new[] { "build", "link", "folder", "exe" }.Where(k => S(a, k) != null).ToList(); if (kinds.Count != 1) return "Give exactly one of build, link, folder or exe.";
                string repo = null, v = S(a, kinds[0]); var extra = new List<string>(); string bas;
                switch (kinds[0])
                {
                    case "build": repo = Path.Combine(Lab.Builds, v); if (!Directory.Exists(repo)) return $"No build '{v}' in {Lab.Builds} (see list_builds)."; extra.Add("AUTO=1"); bas = v; break;
                    case "folder": if (!Directory.Exists(v)) return "No folder " + v; repo = v = Path.GetFullPath(v); extra.Add("AUTO=1"); bas = U.Leaf(v); break;
                    case "exe": if (!File.Exists(v)) return "No file " + v; v = Path.GetFullPath(v); repo = Path.GetDirectoryName(v); extra.Add("PREBUILT=1"); extra.Add("EXE=" + v); bas = U.Leaf(repo); break;
                    default: if (!Regex.IsMatch(v, @"^https?://\S+$")) return "Not a link: " + v; bas = Data.NameFrom(v); repo = Path.Combine(Lab.Builds, Safe(bas)); extra.Add("AUTO=1");
                        // (a folder of that name from another link is another build: downloading would replace it, edits and all)
                        if (Directory.Exists(repo)) { var from = Regex.Match(U.Read(Path.Combine(repo, "downloaded-from.txt")), @"(?m)^link:\s*(\S+)").Groups[1].Value; if (!string.Equals(from, v, StringComparison.OrdinalIgnoreCase)) return $"There is a build named {Safe(bas)} already" + (from == "" ? " (not downloaded from a link)" : $" (from {from})") + ": add this one with add_build and a name of its own, then benchmark it by build."; }
                        break;
                }
                var name = S(a, "name") != null ? Safe(S(a, "name")) : Data.FreeName(Safe($"{bas}-{DateTime.Now:MMddHHmm}"));
                if (name == "") return "The name needs letters or digits (A-Z, 0-9): " + S(a, "name");
                if (Data.NameUsed(name)) return $"The name '{name}' was used before: pick another (runs are kept by name).";
                var mode = S(a, "console") == "series-s" ? "series-s" : "series-x"; int n = Math.Max(1, Math.Min(10, I(a, "runs", 1)));
                var set = new List<string>();
                if (Json.At(a, "settings") is D sd) foreach (var kv in sd) { if (!Regex.IsMatch(kv.Key, "^[A-Z][A-Z0-9_]*$") || !QueueCheck.GameSetting(kv.Key)) return "Not a game setting (VICTORY_NAME, or the build's own prefix such as LARP_NAME): " + kv.Key; set.Add($"{kv.Key}={OneLine(Convert.ToString(kv.Value, U.Inv))}"); }
                var runs = new List<string>(); if (B(a, "warmup", true)) runs.Add("warm"); for (int k = 1; k <= n; k++) runs.Add("r" + k);
                var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff"); int i = 0; var files = new List<List<string>>();
                foreach (var r in runs)
                {
                    i++;
                    var lines = new List<string> { $"{name}-{r}", $"WHY={(OneLine(S(a, "why")) ?? "Agent test of " + bas)} ({RunPart(r, n)})", "REPO=" + repo };
                    if (kinds[0] == "link" && i == 1) lines.Add("FETCH=" + v);
                    lines.AddRange(extra);
                    if (B(a, "launcher", true)) lines.Add(i == 1 ? "LAUNCHER=capture" : "LAUNCHER=1");
                    lines.Add("ARGS=--console " + mode); lines.Add("MAXSECONDS=" + (r == "warm" ? 420 : 300)); if (Lab.GetInt("TimedSeconds", 20, 10, 180) != 30) lines.Add("TIMED=" + Lab.GetInt("TimedSeconds", 20, 10, 180));
                    if (S(a, "features") != null) lines.Add("FEATURES=" + OneLine(S(a, "features")));
                    // (a frame cap, V-sync or pacing asked for here is meant, as in the settings explorer: kept, where other runs are uncapped)
                    if (set.Any(l => Runner.CapKey(l.Split('=')[0]))) lines.Add("CAP=keep");
                    lines.AddRange(set); if (!set.Any(l => l.StartsWith("EXTERNAL="))) lines.Add("EXTERNAL=" + Runner.TurningStart); lines.Add("FROM=agent"); if (!B(a, "settings_tools", true)) lines.Add("TOOLS=0"); if (B(a, "compile")) lines.Add("COMPILE=1");
                    files.Add(lines);
                }
                // (checked as the runner will, before any is queued: a file it refuses was answered as queued)
                foreach (var f in files) { var p = QueueCheck.Problems(f); if (p.Count > 0) return $"Not queued: {string.Join("; ", p)}"; }
                var labels = files.Select(f => f[0]).ToList(); var front = QueueName(a, ""); for (int k = 0; k < files.Count; k++) Data.Enqueue($"{front}{stamp}-{k + 1:D2}.txt", files[k]);
                return new D { ["queued"] = labels, ["setup"] = name, ["build_folder"] = repo, ["queue_position"] = QueueFiles().Length, ["window_open"] = WindowOpen(),
                    ["note"] = "About 2-3 minutes a run once built (compiling a build for the first time takes a few minutes). " + (Os.Name == "Linux" ? "Tests run while `ltl run` runs or the Test Lab window is open." : "Tests run only while the Test Lab window is open.") + " Follow with wait_for_runs, then get_run / compare / get_analysis.", ["waits"] = WaitNote() };
            });

            Add("add_build", "Adds a build, as the window's + does: gets it (link) or uses it where it is (folder, exe), builds it if it is source code, and reads how its launcher starts the game; it then shows in the BUILD menu and list_builds. Needs no Windows permission.",
                new[] { "link:string:A GitHub page, branch, release or .zip link", "folder:string:Or a folder with source code or a victory.exe", "exe:string:Or a victory.exe", "name:string:The build's name (default: from the link or folder)", "compile:boolean:Compile it from source code (needed for a build that comes as code; what compiling needs is downloaded once)" }, null, a =>
            {
                var kinds = new[] { "link", "folder", "exe" }.Where(k => S(a, k) != null).ToList(); if (kinds.Count != 1) return "Give exactly one of link, folder or exe.";
                var v = S(a, kinds[0]); if (kinds[0] != "link" && (Directory.Exists(v) || File.Exists(v))) v = Path.GetFullPath(v);   // (the runner is another program, with another current folder)
                var name = Safe(S(a, "name") ?? Data.NameFrom(v)); if (name == "") return "The name needs letters or digits (A-Z, 0-9): " + S(a, "name");
                var lines = new List<string> { $"add-{name}-{DateTime.Now:MMddHHmmss}", $"WHY=Adds the build {name} (asked by an agent)" };
                if (kinds[0] == "link") { if (Directory.Exists(Path.Combine(Lab.Builds, name))) return $"There is a build named {name} already."; lines.AddRange(new[] { "REPO=" + Path.Combine(Lab.Builds, name), "FETCH=" + v, "AUTO=1" }); }
                else if (kinds[0] == "folder") { if (!Directory.Exists(v)) return "No folder " + v; lines.AddRange(new[] { "REPO=" + v, "AUTO=1" }); }
                else { if (!File.Exists(v)) return "No file " + v; lines.AddRange(new[] { "REPO=" + Path.GetDirectoryName(v), "PREBUILT=1", "EXE=" + v }); }
                lines.AddRange(new[] { "LAUNCHER=capture", "PREPARE=1", "ARGS=--console series-x", "FROM=agent" }); if (kinds[0] != "link" && !string.IsNullOrWhiteSpace(S(a, "name"))) lines.Add("SHOWN=" + Regex.Replace(S(a, "name"), @"\s+", " ").Trim());
                if (kinds[0] != "exe") lines.Add(B(a, "compile") ? "COMPILE=1" : "COMPILE=0");
                Data.Enqueue($"0-add-{DateTime.Now:yyyyMMddHHmmssfff}.txt", lines);
                return new D { ["queued"] = lines[0], ["name"] = name, ["note"] = "Follow it with wait_for_runs (the label above); then it is in the window's BUILD menu" + (kinds[0] == "link" ? " and in list_builds." : " (list_builds shows only the Builds folder).") };
            });

            Add("benchmark_preflight", "Check a proposed benchmark without queueing it.", new[] { "lines:strings:Run name followed by KEY=value lines" }, new[] { "lines" }, a =>
            {
                var p = Runner.CheckBenchmark(QueueLines(a, "lines"));
                return new D { ["ready"] = p.Ready, ["errors"] = p.Errors, ["warnings"] = p.Warnings };
            });
            Add("baseline_watch", "Check a measured setup against the saved watch baseline, or pass a baseline setup for this check.", new[] { "candidate:string:Setup name", "baseline:string:Optional reference setup" }, new[] { "candidate" },
                a => BaselineWatch.Check(S(a, "baseline") ?? BaselineWatch.Setup, S(a, "candidate")));
            Add("queue_test", "Queues one test with your own queue lines (advanced; see lab_guide for the keys: REPO, FEATURES, ARGS, VICTORY_*, EXTERNAL, MAXSECONDS, LAUNCHER, ...).", new[] { "label:string:The run's name (unique)", "why:string:Why", "lines:strings:KEY=value lines", "first:boolean:Front of the queue" }, new[] { "label", "lines" }, a =>
            {
                var label = Safe(S(a, "label")); if (label == "") return "Give a label.";
                var used = NameInUse(label); if (used != null) return new D { ["refused"] = label, ["problems"] = new List<string> { used } };
                var lines = QueueLines(a, "lines");
                var bad = lines.Where(l => !Regex.IsMatch(l, "^[A-Z][A-Z0-9_]*=") || Regex.IsMatch(l, "^(ENGINE|CMD|WHY|FROM)=")).ToList(); if (bad.Count > 0) return "Not allowed or not KEY=value: " + string.Join("; ", bad);
                var all = new[] { label, "WHY=" + (OneLine(S(a, "why")) ?? "Agent test") }.Concat(lines).Concat(new[] { "FROM=agent" }).ToList();
                var problems = QueueCheck.Problems(all, out var notes); if (problems.Count > 0) return new D { ["refused"] = label, ["problems"] = problems, ["lines"] = all };
                var preflight = Runner.CheckBenchmark(all);
                if (!preflight.Ready) return new D { ["refused"] = label, ["problems"] = preflight.Errors, ["notes"] = preflight.Warnings };
                notes.AddRange(preflight.Warnings);
                // (milliseconds in the file's name: two tests queued in the same second are two files, in order)
                Data.Enqueue(QueueName(a, $"{DateTime.Now:yyyyMMddHHmmssfff}.txt"), all);
                return new D { ["queued"] = label, ["lines"] = all, ["notes"] = notes, ["waits"] = WaitNote() };
            });

            Add("explore_setting", "Settings explorer: tests one build with one game setting at several values (a warm-up and N timed runs each, everything else the same), as setups named <name>-<value>. Follow with wait_for_runs, then explore_result with the same name. A setting the Test Lab does not know is passed to the game as written.",
                new[] { "build:string:A build in Builds\\ (see list_builds)", "setting:string:The game setting, with the build's prefix (for example LARP_UPSCALER_SCALE)", "values:strings:The values to try (2 to 6)", "name:string:A name for this exploration (default: the build and the setting)", "runs:integer:Timed runs for each value (default 2)", "settings:map:Other game settings, the same for every value" }, new[] { "build", "setting", "values" }, a =>
            {
                var vals = Json.L(a, "values").Select(x => Convert.ToString(x, U.Inv)).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList(); string key = S(a, "setting");
                if (vals.Count < 2 || vals.Count > 6) return "Give 2 to 6 different values.";
                if (!Regex.IsMatch(key, "^[A-Z][A-Z0-9_]*$") || !QueueCheck.GameSetting(key)) return "Not a game setting (VICTORY_NAME, or the build's own prefix such as LARP_NAME): " + key;
                string bas = S(a, "name") != null ? Safe(S(a, "name")) : Data.FreeName(Safe($"{S(a, "build")}-{key.ToLowerInvariant()}-{DateTime.Now:MMddHHmm}")); var queued = new List<object>(); var qb = Tools.First(t => t.Name == "queue_benchmark");
                Func<string, string> named = v => $"{bas}-{Safe(v.StartsWith("-") ? "minus" + v.Substring(1) : v)}";
                // (looked at before the first is queued: a value refused later left half an exploration in the queue)
                var same = vals.GroupBy(named, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1); if (same != null) return $"Nothing queued: {string.Join(" and ", same)} would have the same name ({same.Key}).";
                var used = vals.Select(named).FirstOrDefault(Data.NameUsed); if (used != null) return $"Nothing queued: the name '{used}' was used before. Pick another name.";
                // (a value another one starts with goes first: with "on-high" queued, "on" would count as a name in use)
                foreach (var v in vals.OrderBy(v => vals.Count(o => o != v && named(v).StartsWith(named(o) + "-", StringComparison.OrdinalIgnoreCase))))
                {
                    var set = new D(); if (Json.At(a, "settings") is D more) foreach (var kv in more) set[kv.Key] = kv.Value; set[key] = v;
                    var res = qb.Run(new D { ["build"] = S(a, "build"), ["name"] = named(v), ["runs"] = (double)I(a, "runs", 2), ["settings"] = set, ["why"] = $"Settings explorer: {key}={v}" });
                    if (res is string err) return new D { ["refused"] = $"{key}={v}", ["problem"] = err, ["queued_before_it"] = queued };
                    queued.Add(res);
                }
                return new D { ["exploration"] = bas, ["setting"] = key, ["values"] = vals, ["queued"] = queued, ["next"] = $"wait_for_runs, then explore_result with name \"{bas}\"" };
            });

            Add("explore_result", "The result of explore_setting: the fps of each value side by side, the best one, and whether the differences are real or noise. For a resolution or upscaler-scale setting it also says what holds the game back: if fewer pixels give hardly more fps the CPU is the limit, if they give much more the graphics card is.",
                new[] { "name:string:The exploration's name (as explore_setting answered)" }, new[] { "name" }, a =>
            {
                string bas = S(a, "name"); var mine = RunsTable().Where(r => !r.Warm && r.Fps > 0 && r.Setup.StartsWith(bas + "-")).ToList();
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
                } catch { }
                if (leftOut != null) verdict["left_out"] = leftOut;
                return verdict;
            });

            Add("bottleneck_test", "Finds out what holds a build back by measuring it: the same build at two upscaler scales (few pixels against many). Queues the tests (explore_setting with the build's upscaler-scale setting); explore_result then names the limit. More certain than the estimate in a run's analysis, at the cost of two more setups.",
                new[] { "build:string:A build in Builds\\", "setting:string:The setting that changes the number of pixels drawn (default: the build's prefix + UPSCALER_SCALE)", "values:strings:Two or more values (default 0.3333 and 0.6667)", "name:string:A name (default: the build + -scaling)", "runs:integer:Timed runs for each value (default 2)", "settings:map:Other game settings, the same for both" }, new[] { "build" }, a =>
            {
                string repo = Path.Combine(Lab.Builds, S(a, "build")); if (!Directory.Exists(repo)) return $"No build '{S(a, "build")}' in {Lab.Builds} (see list_builds).";
                var eng = Engine.OfTree(repo); var args = new D { ["build"] = S(a, "build"), ["setting"] = S(a, "setting") ?? (eng?.Env ?? "VICTORY_") + "UPSCALER_SCALE", ["values"] = Json.At(a, "values") ?? new List<object> { "0.3333", "0.6667" }, ["name"] = S(a, "name") ?? Data.FreeName(Safe(S(a, "build")) + $"-scaling-{DateTime.Now:MMddHHmm}"), ["runs"] = (double)I(a, "runs", 2) };
                if (Json.At(a, "settings") != null) args["settings"] = Json.At(a, "settings");
                return Tools.First(t => t.Name == "explore_setting").Run(args);
            });

            Add("best_of_builds", "The \"best of every build\" map: for every part of a frame that two or more builds measure the same way (PresentMon's numbers for every build, and each build's own log lines in ms), which build is fastest at it and by how much against a reference build. It shows which fork's work is worth porting. Uses each build's newest timed run (a plain one when it has any); also written as a page in Results\\Comparisons.",
                new[] { "reference:string:The build to compare the others with (a build's folder name; default: the one with the highest fps)", "builds:strings:Only these builds (default: every build with a timed run)", "setup:string:Only runs whose name starts with this (to keep to one batch)" }, null, a =>
            {
                var rows = RunsTable().Where(r => !r.Warm && r.Fps > 0 && !string.IsNullOrEmpty(r.Build)).ToList();
                if (S(a, "setup") != null) rows = rows.Where(r => r.Label.StartsWith(S(a, "setup"))).ToList();
                var only = Json.L(a, "builds").Select(x => Convert.ToString(x, U.Inv)).ToList(); if (only.Count > 0) rows = rows.Where(r => only.Contains(r.Build, StringComparer.OrdinalIgnoreCase)).ToList();
                NewestMetrics(rows, rows, out var data, out var used);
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
                rows = rows.Where(r => !rows.Any(o => BuildVersion.Newer(o.Build, r.Build))).ToList();   // (only the newest version of each build)
                NewestMetrics(rows, every, out var data, out var used);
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
                foreach (var l in runs) { try { var aj = Json.Parse(U.Read(Path.Combine(ExportDir(l), "analysis.json"))); code = Json.At(aj, "slowest_code"); if (code is List<object> lc && lc.Count > 0) { used = l; break; } } catch { } }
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
                rows = rows.Where(r => !rows.Any(o => BuildVersion.Newer(o.Build, r.Build))).ToList();
                var list = new List<D>();
                foreach (var g in rows.GroupBy(r => r.Build))
                    foreach (var r in g.Reverse())
                    {
                        var dir = ExportDir(r.Label); var mem = U.Csv(Path.Combine(dir, "memory.csv")); var pc = U.Csv(Path.Combine(dir, "pc-activity.csv"));
                        if (mem.Count == 0 || pc.Count == 0) continue;
                        Func<string, double> pcMean = k => { var v = pc.Where(x => x.ContainsKey(k) && x[k] != "").Select(x => U.D(x[k])).ToList(); return v.Count == 0 ? double.NaN : v.Average(); };
                        var end = mem.Last(); double committed = U.D(end["game_committed_mb"]), inRam = U.D(end["game_in_ram_mb"]);
                        list.Add(new D { ["build"] = g.Key, ["run"] = r.Label, ["fps"] = r.Fps, ["committed_mb"] = Math.Round(committed), ["in_ram_mb"] = Math.Round(inRam), ["reserved_not_in_ram_mb"] = Math.Round(Math.Max(0, committed - inRam)),
                            ["on_card_mb"] = Math.Round(pcMean("game_vram_mb")), ["card_data_in_pc_ram_mb"] = Math.Round(pcMean("game_shared_gpu_mb")), ["free_ram_end_mb"] = Math.Round(U.D(end["ram_free_mb"])) });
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
                if (o == null || nw == null) return $"No timed run found for '{(o == null ? S(a, "old") : S(a, "new"))}' (a build's folder name or a run's name; list_runs shows them).";
                var om = BuildMap.Metrics(ExportDir(o.Label)); var nm = BuildMap.Metrics(ExportDir(nw.Label)); if (om.Count == 0 || nm.Count == 0) return "One of the two runs has no analysis yet (a run gets it when it ends).";
                string notes = S(a, "notes"); var nf = Path.Combine(Lab.Builds, nw.Build ?? "", "release-notes.txt"); if (notes == null && File.Exists(nf)) notes = U.Read(nf);
                var ch = BuildMap.Changes(om, nm, notes?.Split('\n')); var dir = Path.Combine(Lab.Export, "Comparisons"); Directory.CreateDirectory(dir); var page = Path.Combine(dir, $"update-{Safe(o.Label)}-to-{Safe(nw.Label)}.md");
                File.WriteAllLines(page, BuildMap.ChangesPage(o.Label, nw.Label, o.Fps, nw.Fps, ch, notes != null));
                return new D { ["old_run"] = o.Label, ["new_run"] = nw.Label, ["fps_before"] = o.Fps, ["fps_now"] = nw.Fps, ["page"] = page, ["release_notes_used"] = notes != null,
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
                Func<List<RunRow>, double> late = rs => Guard.AverageOf(rs.Select(r => an(r.Label)).Where(j => j != null).Select(j => Json.S(Json.At(j, "frame_delivery"), "off_beat_pct")));
                double fm = Data.OfRuns(mine.Select(r => r.Fps)), fref = Data.OfRuns(refs.Select(r => r.Fps)), spread = Math.Max(refs.Max(r => r.Fps) - refs.Min(r => r.Fps), mine.Max(r => r.Fps) - mine.Min(r => r.Fps));
                var checks = new List<Guard.Check> { Guard.Higher("fps", fm, fref, Math.Max(0.02 * fref, spread)), Guard.Higher("1% low fps", fr(mine, "fps_1pct_low"), fr(refs, "fps_1pct_low"), 0.04 * fr(refs, "fps_1pct_low")),
                    Guard.Lower("stutters", fr(mine, "stutters"), fr(refs, "stutters"), 1), Guard.Lower("frames shown off the beat (%)", late(mine), late(refs), 5) };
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
                Func<string, Dictionary<string, string>> sw = l => U.Lines(Lab.R(l + "-switches.txt")).Where(x => x.Contains("=") && !Regex.IsMatch(x, "^(WHY|FROM|REPO|EXE|KIND|PACK_OK|MAXSECONDS|RETRY|REDO|[A-Z]+_(DLSS|FSR)_PATH|[A-Z]+_SHADER_REPLACE)=")).GroupBy(x => x.Substring(0, x.IndexOf('='))).ToDictionary(g => g.Key, g => g.Last().Substring(g.Key.Length + 1));
                try { var sa = sw(la); var sb = sw(lb); var diff = sa.Keys.Union(sb.Keys).Where(k => (sa.TryGetValue(k, out var v1) ? v1 : "(not set)") != (sb.TryGetValue(k, out var v2) ? v2 : "(not set)")).Select(k => $"{k}: {(sa.TryGetValue(k, out var v1) ? v1 : "not set")} against {(sb.TryGetValue(k, out var v2) ? v2 : "not set")}").ToList(); s.Add(diff.Count == 0 ? "They ran with the same settings." : $"Their settings differ ({la} against {lb}), so this is not like for like: " + string.Join("; ", diff.Take(8)) + "."); } catch { }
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
                int n = 0;
                using (var z = System.IO.Compression.ZipFile.Open(part, System.IO.Compression.ZipArchiveMode.Create))
                    foreach (var f in Directory.GetFiles(dir).Where(f => (B(a, "with_log") || !Regex.IsMatch(Path.GetFileName(f), "(?i)^(game-log|build-log|crash)\\.")) && !f.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (Regex.IsMatch(f, @"(?i)\.(md|json|csv|txt|html?)$")) using (var w = new StreamWriter(z.CreateEntry(Path.GetFileName(f)).Open())) w.Write(U.NoUserFolder(File.ReadAllText(f)));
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

            Add("wait_for_runs", "Waits until runs are finished (or the time is up) and returns each one's status and fps. Use after queue_benchmark; call again if some are still going.", new[] { "labels:strings:Run names", "timeout_seconds:integer:Longest wait (default 240, at most 900)" }, new[] { "labels" }, a =>
            {
                var labels = Json.L(a, "labels").Select(x => Convert.ToString(x, U.Inv)).ToList(); var end = DateTime.Now.AddSeconds(Math.Min(900, I(a, "timeout_seconds", 240))); List<D> st; var gone = new List<string>();
                while (true)
                {
                    st = labels.Select(l => { var s = Status(l) ?? ""; bool fin = Data.Over(s); var pm = fin ? Data.PmStats(l) : null; return new D { ["label"] = l, ["status"] = s == "" ? null : s, ["finished"] = fin, ["fps"] = pm != null ? (object)Math.Round(pm[0], 2) : null }; }).ToList();
                    // (a name that is nowhere, cancelled or misspelt, never finishes. Looked at twice: a test is between two folders for a moment)
                    var was = gone; gone = st.Where(x => !(bool)x["finished"] && NameInUse((string)x["label"]) == null).Select(x => (string)x["label"]).ToList();
                    bool nothing = st.All(x => (bool)x["finished"] || (string)x["status"] == RunRecovery.CutTwice || (was.Contains((string)x["label"]) && gone.Contains((string)x["label"])));
                    if (nothing || DateTime.Now >= end) break;
                    Thread.Sleep(5000);
                }
                var o = new D { ["all_finished"] = st.All(x => (bool)x["finished"]), ["runs"] = st, ["current_run"] = CurrentRun(), ["window_open"] = WindowOpen() };
                var held = st.Where(x => (string)x["status"] == RunRecovery.CutTwice).Select(x => (string)x["label"]).ToList(); if (held.Count > 0) o["held"] = $"Cut off twice in a row (did the PC freeze or go off?): {string.Join(", ", held)}. {RunRecovery.Resume}";
                if (gone.Count > 0) o["not_there"] = $"No test of this name is queued, going on or finished (cancelled, or misspelt): {string.Join(", ", gone)}";
                return o;
            });

            Add("cancel_queued", "Removes queued tests that have not started: by run name, by setup name (all its runs), or all.", new[] { "label:string:A run name, or a setup name (all its runs)", "all:boolean:Everything queued" }, null, a =>
            {
                var gone = new List<string>(); var dest = Lab.R("queue-cancelled"); var lb = S(a, "label");
                if (lb == null && !B(a, "all")) return "Give label (a run or a setup), or all: true.";
                var waiting = QueueFiles().Concat(PausedFiles()).ToArray(); var stuck = new List<string>();
                foreach (var f in B(a, "all") ? waiting : QueuedAs(waiting, lb))
                {
                    var l = U.First(f); Directory.CreateDirectory(dest);
                    try { File.Move(f, Data.FreePath(dest, Path.GetFileName(f))); gone.Add(l); }
                    catch (FileNotFoundException) { }   // (gone meanwhile: the runner took it)
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { stuck.Add($"{l}: {e.Message}"); }   // (held by another program: the others are still taken out)
                }
                var o = new D { ["cancelled"] = gone }; if (stuck.Count > 0) o["not_cancelled"] = stuck; return o;
            });

            Add("pause_queue", "Pauses the queue (the run going on finishes; nothing new starts) or resumes it.", new[] { "resume:boolean:true to resume" }, null, a =>
            {
                string from = B(a, "resume") ? Lab.Paused : Lab.Queue, to = B(a, "resume") ? Lab.Queue : Lab.Paused; Directory.CreateDirectory(to);
                int n = 0; if (Directory.Exists(from)) foreach (var f in Directory.GetFiles(from, "*.txt")) { try { File.Move(f, Data.FreePath(to, Path.GetFileName(f))); n++; } catch { } }
                if (n == 0) return B(a, "resume") ? "nothing paused: nothing to resume" : "nothing queued: nothing to pause (tests queued from now on start as usual)";
                return (B(a, "resume") ? "resumed: " : "paused: ") + n + " tests";
            });

            Add("settings_check", "The settings check on any game log: what was asked (KEY=value lines, or a switches/settings file) against what the log shows (upscaler, DLSS mode and preset, Ray Reconstruction, frame cap, blur, picture size, the NVIDIA profile). The same check runs after every run and Play session (settings-check.json).", new[] { "log:string:The game's log file", "settings:string:KEY=value pairs, space- or line-separated", "settings_file:string:A file of KEY=value lines (a run's -switches.txt or a Play session's settings.txt)", "skip:number:Header lines to leave out (3 for a Play log)", "report:boolean:Also file a bug report for each setting that didn't apply (only when bug reports are on in Settings)", "build:string:The build the log is from (for the report)" }, new[] { "log" }, a =>
            {
                var asked = S(a, "settings_file") != null ? U.Lines(S(a, "settings_file")).ToList() : (S(a, "settings") ?? "").Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                var log = File.Exists(S(a, "log")) ? SettingsCheck.Window(File.ReadAllLines(S(a, "log")).Skip(I(a, "skip", 0)).ToArray()) : null;
                if (log == null) return "No such log: " + S(a, "log");
                var r = SettingsCheck.Run(asked, log); var j = SettingsCheck.ToJson(r);
                if (B(a, "report")) { var before = Directory.Exists(BugReport.Outbox) ? Directory.GetFiles(BugReport.Outbox).Length : 0; BugReport.FromCheck(r, S(a, "build"), null); j["reports_queued"] = (Directory.Exists(BugReport.Outbox) ? Directory.GetFiles(BugReport.Outbox).Length : 0) - before; j["reports_sent"] = BugReport.SendPending(); j["reports_on"] = BugReport.On; }
                return j;
            });
            Add("skip_run", "Ends the run going on (its game is closed; the runner records it and moves on). Done by the Test Lab window, which must be open.", null, null,
                a => WindowOpen() ? $"asked ({AskWindow("skip", new D())})" : "The Test Lab window is not open: it does this.");
            Add("start_tests", "Starts queued tests that are waiting for Windows' permission prompt (the person declined or missed it): the window asks again. The person must click Yes.", null, null,
                a => WindowOpen() ? $"asked ({AskWindow("start_tests", new D())})" : "The Test Lab window is not open: it does this.");
            Add("play", "Starts a build for the person to play normally (not timed, their controller, their own save), as the window's Play button does. Queued tests wait until the game is closed. The window must be open.", new[] { "build:string:A build from the window's BUILD menu", "console:string:series-x (default) or series-s" }, new[] { "build" },
                a => WindowOpen() ? $"asked ({AskWindow("play", new D { ["build"] = S(a, "build"), ["console"] = S(a, "console") == "series-s" ? "series-s" : "series-x" })})" : "The Test Lab window is not open: it does this.");
            Add("select_build", "Picks the build in the window's BUILD menu (what Play starts and Benchmark tests).", new[] { "build:string:A build in the BUILD menu" }, new[] { "build" }, a =>
            {
                if (WindowOpen()) return $"asked ({AskWindow("select", new D { ["build"] = S(a, "build") })})";
                var k = Data.KnownBuilds().FirstOrDefault(x => x.Name == S(a, "build")); if (k == null) return $"No build '{S(a, "build")}' in the BUILD menu.";
                U.Write(Lab.R("selected-build.txt"), k.Dir); return $"The window is not open: it will start with {k.Name} picked.";
            });

            Add("build_settings", "The VICTORY_* settings a build understands, found in its source (name, and the comment above where it is read).", new[] { "build:string:A source build in the Builds folder", "filter:string:Part of the setting name" }, new[] { "build" }, a =>
            {
                var d = Path.Combine(Lab.Builds, S(a, "build")); var cr = Path.Combine(d, "crates"); if (!Directory.Exists(cr)) return $"No source build '{S(a, "build")}'.";
                var seen = new HashSet<string>(); var l = new List<D>(); var fl = S(a, "filter");
                foreach (var f in Directory.GetFiles(cr, "*.rs", SearchOption.AllDirectories))
                {
                    var lines = File.ReadAllLines(f);
                    for (int i = 0; i < lines.Length; i++) foreach (Match m in Regex.Matches(lines[i], "\"(VICTORY_[A-Z0-9_]+)\""))
                    {
                        var k = m.Groups[1].Value; if (seen.Contains(k) || (fl != null && k.IndexOf(fl, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                        var doc = new List<string>(); for (int j = i - 1; j >= Math.Max(0, i - 8); j--) { var t = lines[j].Trim(); var dm = Regex.Match(t, @"^(///?|//!)\s?(.*)$"); if (dm.Success) doc.Insert(0, dm.Groups[2].Value); else if (t != "") break; }
                        seen.Add(k); l.Add(new D { ["setting"] = k, ["where"] = $"{f.Substring(d.Length + 1)}:{i + 1}", ["note"] = string.Join(" ", doc) });
                    }
                }
                return l.OrderBy(x => (string)x["setting"]).ToList();
            });

            Add("build_settings_study", "How a build handles the common settings, read without running it: for frame generation, upscaler, resolution, frame cap, HDR, ray tracing and the like, the switch its program has and what the files it ships (its launcher's settings, scripts, option files) choose; whether it ships with frame generation on, and how tests turn it off; and what its last run said it started with. Page in Results\\Comparisons.", new[] { "build:string:A build in the Builds folder" }, new[] { "build" }, a =>
            {
                var n = S(a, "build"); var tree = Path.Combine(Lab.Builds, n); if (!Paths.In(tree, Lab.Builds) || !Directory.Exists(tree)) return $"No build '{n}' in {Lab.Builds} (see list_builds).";
                var eng = Engine.OfTree(tree); var exe = Engine.FindExe(tree); var rows = SettingsStudy.Of(tree, exe, eng.Env);
                var last = RunsTable().LastOrDefault(r => string.Equals(r.Build, n, StringComparison.OrdinalIgnoreCase) && File.Exists(Lab.R(r.Label + "-started-with.txt"))); var started = last == null ? new string[0] : U.Lines(Lab.R(last.Label + "-started-with.txt")).Where(x => x != "").ToArray();
                var dir = Path.Combine(Lab.Export, "Comparisons"); Directory.CreateDirectory(dir); var page = Path.Combine(dir, "settings-of-" + Safe(n) + ".md"); File.WriteAllLines(page, SettingsStudy.Page(n, exe, rows, string.Join(", ", started)));
                return new D { ["build"] = n, ["program"] = exe, ["prefix"] = eng.Env, ["page"] = page, ["frame_generation"] = SettingsStudy.FrameGeneration(rows[0], exe != null), ["last_run"] = last?.Label, ["last_run_started_with"] = started,
                    ["settings"] = SettingsStudy.ToJson(rows) };
            });

            Add("get_events", "The runner's event log (what started, finished, was recognised, redone, saved), newest last; the window's Events tab.", new[] { "count:integer:How many (default 100)", "filter:string:Only lines containing this" }, null, a =>
            {
                var fl = S(a, "filter"); var l = U.Tail(Lab.R("runner-events.txt"), 5000).Where(x => fl == null || x.Contains(fl)).ToList(); return l.Skip(Math.Max(0, l.Count - I(a, "count", 100))).ToList();
            });
            Add("hook_read", "What a running game with the Lab hook says about itself (hook\\SPEC.md): reads its block for a few seconds and returns the last reading: frames shown and the game's own, state (compiling, menu, world), the card's time by game phase, the heaviest kinds of card work and CPU jobs, plots and the last messages. pid: the game's process id (default: every running process with a block).", new[] { "pid:number:The game's process id", "seconds:number:How long to read (default 3)" }, null, a =>
            {
                var pids = a != null && Json.N(a, "pid") != null ? new[] { I(a, "pid", 0) } : System.Diagnostics.Process.GetProcesses().Select(p => p.Id).ToArray();
                var res = new List<object>();
                foreach (var pid in pids)
                    using (var r = HookReader.Open(pid, HookReader.Detail))
                    {
                        if (r == null) continue;
                        HookSnapshot last = null; var until = DateTime.UtcNow.AddSeconds(I(a, "seconds", 3));
                        while (DateTime.UtcNow < until) { last = r.Read() ?? last; System.Threading.Thread.Sleep(100); }
                        if (last == null) { res.Add(new D { ["pid"] = pid, ["build"] = r.Build, ["reading"] = "none yet" }); continue; }
                        Func<IEnumerable<HookEntry>, int, object> list = (es, n) => es.OrderByDescending(e => e.A).Take(n).Select(e => new D { ["name"] = e.Name, ["ms_a_frame"] = Math.Round(e.A, 3), ["count_a_frame"] = Math.Round(e.B, 2), ["longest_ms"] = Math.Round(e.C, 3), ["queue_or_phase"] = e.Extra }).ToList();
                        res.Add(new D
                        {
                            ["pid"] = pid, ["build"] = r.Build, ["period_ms"] = last.PeriodMs, ["presents"] = last.Presents, ["game_frames"] = last.GameFrames,
                            ["frame_ms_avg"] = Math.Round(last.FrameMsAvg, 2), ["frame_ms_max"] = Math.Round(last.FrameMsMax, 2),
                            ["state"] = string.Join(",", new[] { last.Compiling ? "compiling" : null, last.Menu ? "menu" : null, last.World ? "world" : null }.Where(x => x != null)),
                            ["phases"] = list(last.Phases, 40), ["work"] = list(last.Works, 25), ["cpu"] = list(last.Cpu, 25),
                            ["plots"] = last.Entries.Where(e => e.Kind == HookReader.PlotValue).Select(e => e.Name + " = " + e.A).ToList(),
                            ["messages"] = last.Messages.Select(m => m.Value).ToList(),
                        });
                    }
                return new D { ["games"] = res };
            });
            Add("gpu_cards","Every graphics card of this PC as the Test Lab sees it: maker, name, driver, memory, the ids Windows names it by (LUID, PCI bus), and a reading now (power and what kind, temperature, clocks, how busy, memory, fan). Runs read the card the game draws on.", null, null, a => new D { ["cards"] = Os.Cards.Describe() });
            Add("get_pc_info", "This PC's hardware and settings as the reports record them, and the Test Lab's folders; the window's This PC tab.", null, null, a => new D { ["hardware"] = Os.Pc.Hardware(), ["folders"] = Folders() });

            Add("get_picture", "Screenshots of a run, as images: the deck (where the timing started), those taken while timed, the end. which: deck (default), end, all (up to 6), list (paths only), or a file name from list.", new[] { "label:string:The run's name", "which:string:deck, end, all, list, or a file name" }, new[] { "label" }, a =>
            {
                var l = S(a, "label"); var all = Directory.GetFiles(Lab.Results, l + "-*.jpg").Where(f => Regex.IsMatch(Path.GetFileName(f), "^" + Regex.Escape(l) + "-(deck|shot-|burst-)")).OrderBy(f => f).ToList();
                var dir = ExportDir(l); if (Directory.Exists(dir)) all.AddRange(Directory.GetFiles(dir, "screenshot-*"));
                var w = S(a, "which") ?? "deck"; if (w == "list") return all;
                List<string> pick = w == "deck" ? all.Where(f => Path.GetFileName(f).Contains("deck")).Take(1).ToList() : w == "end" ? all.Where(f => Regex.IsMatch(Path.GetFileName(f), @"shot-end|screenshot-end\.")).Take(1).ToList()
                    : w == "all" ? all.Where(f => Path.GetDirectoryName(f) == Lab.Results).Take(6).ToList() : all.Where(f => Path.GetFileName(f) == w).ToList();
                if (pick.Count == 0) return $"No such picture for {l} (which: deck, end, all, list or a file name; list shows {all.Count}).";
                return new D { ["label"] = l, ["pictures"] = pick, ["__images"] = pick };
            });

            Add("export_comparison", "The window's Export of a comparison: writes Results\\Comparisons\\<A> vs <B>\\Compare.md and compare.png, and returns Compare.md.", new[] { "a:string:First setup or run (as on the leaderboard)", "b:string:Second setup or run", "picture:boolean:Also return compare.png as an image" }, new[] { "a", "b" }, a =>
            {
                string sa = SetupSpec(S(a, "a")), sb = SetupSpec(S(a, "b")); if (sa == null || sb == null) return "Not found: " + string.Join(", ", new[] { sa == null ? S(a, "a") : null, sb == null ? S(a, "b") : null }.Where(x => x != null));
                var left = RowOf(S(a, "a")); var right = RowOf(S(a, "b"));
                var dir = CompareExport.Export(sa, sb, left != null && right != null ? Setups.ComparisonMismatch(left, right) : null); var r = new D { ["folder"] = dir, ["compare_md"] = TextOf(Path.Combine(dir, "Compare.md")) };
                if (B(a, "picture") && File.Exists(Path.Combine(dir, "compare.png"))) r["__images"] = new List<string> { Path.Combine(dir, "compare.png") };
                return r;
            });
            Add("list_comparisons", "Comparisons exported so far (Results\\Comparisons), newest first.", null, null, a =>
            {
                var d = Path.Combine(Lab.Export, "Comparisons"); if (!Directory.Exists(d)) return new List<object>();
                return new DirectoryInfo(d).GetDirectories().OrderByDescending(x => x.LastWriteTime).Select(x => (object)new D { ["name"] = x.Name, ["folder"] = x.FullName, ["when"] = x.LastWriteTime.ToString("s") }).ToList();
            });

            Add("get_build", "One build in detail: its folder, source or exe, origin and commit, how its launcher starts it (the settings and arguments the Test Lab captured), and its runs.", new[] { "build:string:A folder name in Builds" }, new[] { "build" }, a =>
            {
                var b = S(a, "build"); var d = Path.Combine(Lab.Builds, b); if (!Directory.Exists(d)) return $"No build '{b}'.";
                object git = null; var head = Path.Combine(d, ".git", "HEAD");
                if (File.Exists(head)) { var h = U.First(head); var sha = h; if (h.StartsWith("ref: ")) { var rf = Path.Combine(d, ".git", Paths.Local(h.Substring(5))); sha = File.Exists(rf) ? U.First(rf) : "(packed)"; } git = new D { ["head"] = h, ["commit"] = sha }; }
                object launch = null; var c = U.Lines(Path.Combine(Lab.R("launchers"), Regex.Replace(d, @"[:\\/ ]+", "_") + ".txt"));
                if (c.Length >= 4) launch = new D { ["from"] = c[0], ["exe"] = c[1], ["arguments"] = c[2], ["folder"] = c[3], ["settings"] = c.Skip(4).ToList() };
                var o = Origin(d);
                return new D { ["name"] = b, ["path"] = d, ["source_code"] = File.Exists(Path.Combine(d, "Cargo.toml")),
                    ["exe"] = new[] { Os.Name == "Windows" ? Path.Combine(d, "target", "release", "victory.exe") : Engine.FindExe(d) }.Where(File.Exists).Select(e => (object)new D { ["path"] = e, ["built"] = File.GetLastWriteTime(e).ToString("s") }).ToList(),
                    ["downloaded_from"] = o["source"], ["commit"] = o["commit"], ["git"] = git, ["launcher"] = launch, ["settings_study"] = BuildSettings.Kept(U.BuildName(d) ?? b) ?? BuildSettings.Kept(b),
                    ["runs"] = RunsTable().Where(r => r.Build == b).Select(r => (object)new D { ["label"] = r.Label, ["console"] = r.Console, ["fps"] = r.Fps, ["low"] = r.Low, ["result"] = r.Result }).ToList() };
            });

            Add("requeue_run", "Runs a test again with exactly the same settings and capture tools (TOOLS=0 and the keys of the tools it used, whatever Settings has on now), under a new name (default: the old name with -again and the time to the second). Refused, with the reason, when the name was used before or a test of that name is queued, paused or held.", new[] { "label:string:The run to repeat", "name:string:The new run's name", "first:boolean:Front of the queue" }, new[] { "label" }, a =>
            {
                var f = Lab.R(S(a, "label") + "-switches.txt"); if (!File.Exists(f)) return $"No settings kept for {S(a, "label")}.";
                // (RETRY= and REDO= are the runner's own marks: kept, they would let the copy past the finished-name check
                //  and write over that run's results, and a RETRY=1 copy gets no crash retry of its own)
                var lines = U.Lines(f).Select(l => l.Trim()).Where(l => l != "" && !l.EndsWith("(from its launcher)") && !Regex.IsMatch(l, "^(WHY|REDO|RETRY|FETCH|FROM|ENGINE)=")).Select(l => l == "LAUNCHER=capture" ? "LAUNCHER=1" : l).ToList();   // (its launcher as read then, not read again)
                // (the same capture tools as that run really had, whatever Settings has on now: TOOLS=0 and its own keys)
                RunTools.SameTools(lines, S(a, "label"), RunTools.Of(S(a, "label")));
                // (seconds in the default name: two requeues of one run within a minute are two names)
                var nw = S(a, "name") != null ? Safe(S(a, "name")) : Data.FreeName(Safe($"{S(a, "label")}-again-{DateTime.Now:MMddHHmmss}"), l => NameInUse(l) != null);
                var used = NameInUse(nw); if (used != null) return new D { ["refused"] = nw, ["problems"] = new List<string> { used } };
                var all = new[] { nw, "WHY=Repeat of " + S(a, "label") }.Concat(lines).Concat(new[] { "FROM=agent" }).ToList();
                var problems = QueueCheck.Problems(all); if (problems.Count > 0) return new D { ["refused"] = nw, ["problems"] = problems, ["lines"] = all };
                Data.Enqueue(QueueName(a, $"{DateTime.Now:yyyyMMddHHmmssfff}.txt"), all);
                return new D { ["queued"] = nw, ["lines"] = all, ["waits"] = WaitNote() };
            });
            Add("prioritize", "Moves queued tests to the front of the queue (by run name or setup name).", new[] { "label:string:A run name, or a setup name (all its runs, in their order)" }, new[] { "label" }, a =>
            {
                var moved = new List<string>(); int i = 0; var lb = S(a, "label");
                var front = Front();
                // (an earlier move's own mark is taken off, or the name grows with each one)
                foreach (var f in QueuedAs(QueueFiles(), lb)) { var l = U.First(f); i++; try { File.Move(f, Path.Combine(Lab.Queue, $"{front}{i:D3}-{Regex.Replace(Path.GetFileName(f), @"^0-00\d{19}-(\d{3}-)?", "")}")); moved.Add(l); } catch { } }
                return new D { ["moved_to_front"] = moved, ["queue"] = QueueFiles().Select(U.First).ToList() };
            });
            Add("what_differs", "Everything that is not the same between two setups, as the window's WHAT DIFFERS tab shows it: the verdict (is the fps gap real or inside the noise), then sections with a line on what each means: the builds and how they were tested, the settings that differ, every result that differs by 2% or more, how the frame times spread, and the game warnings only one of them shows.", new[] { "a:string:First setup or run (as on the leaderboard)", "b:string:Second setup or run" }, new[] { "a", "b" }, a =>
            {
                var x = RowOf(S(a, "a")); var y = RowOf(S(a, "b"));
                if (x == null || y == null) return $"Not found: {string.Join(", ", new[] { x == null ? S(a, "a") : null, y == null ? S(a, "b") : null }.Where(v => v != null))} (use leaderboard or list_runs for names).";
                string note; var rows = Setups.BuildDiffs(x, y, out note); bool real; var verdict = Setups.VerdictOf(x, y, out real);
                var sections = new List<object>(); D cur = null;
                foreach (var r in rows)
                {
                    if (r.Head) { cur = new D { ["section"] = r.Name, ["about"] = r.Sub, ["rows"] = new List<object>() }; sections.Add(cur); }
                    else if (cur != null) ((List<object>)cur["rows"]).Add(new D { ["what"] = r.Name, ["a"] = r.A, ["b"] = r.B, ["b_vs_a"] = r.Diff == "" ? null : r.Diff });
                }
                return new D { ["a"] = x.Key, ["b"] = y.Key, ["verdict"] = verdict, ["gap_is_real"] = real, ["summary"] = note, ["sections"] = sections };
            });
            Add("set_note", "Writes (or clears) the note of a setup: a line on what it changes or why it exists. It shows on the leaderboard, in Compare and on the share picture.", new[] { "setup:string:The setup's name (as on the leaderboard)", "note:string:The note; empty to clear" }, new[] { "setup" }, a =>
            {
                var r = RowOf(S(a, "setup")); if (r == null) return $"No setup '{S(a, "setup")}' (see leaderboard).";
                Data.SetNote(r.Mode, r.Key, S(a, "note") ?? ""); return new D { ["setup"] = r.Key, ["note"] = Data.Note(r.Mode, r.Key) };
            });
            Add("community_share", "Sends saved timed runs to the community board (runs from before Share my benchmark results was on). Only fair runs go: the same rules as after each run. Leaves out archived setups unless archived=true.", new[] { "dry_run:boolean:Only list what would go and why the rest wouldn't", "archived:boolean:Also runs of archived setups", "build:string:Only this build", "runs:strings:Only these runs (labels)", "board_why:string:Why the runs' changed settings were changed, as a BOARD_WHY line: <SETTING>: <reason>; ... (shown with the * on the board)" }, null, a =>
            {
                if (!Community.On) return "Share my benchmark results is off (Settings, or ShareResults=1 in Settings.txt).";
                var arch = Data.Archived(); bool dry = B(a, "dry_run", false);
                var runs = RunsTable().Where(r => !r.Warm && (B(a, "archived", false) || !arch.Contains((r.Console == "series-s" ? "S" : "X") + "|" + r.Setup)) && (S(a, "build") == null || r.Build == S(a, "build"))).ToList();
                var only = Json.L(a, "runs").Select(Convert.ToString).ToList(); if (only.Count > 0) runs = runs.Where(r => only.Contains(r.Label)).ToList();
                var sent = new List<object>(); var skipped = new List<object>();
                foreach (var r in runs)
                {
                    var dir = Path.Combine(Lab.Export, Report.BuildName(r.Label), Report.RunName(r.Label));
                    var why = Community.Share(dir, r.Label, dry, S(a, "board_why"));
                    if (why != null) { skipped.Add(new D { ["run"] = r.Label, ["why"] = why }); continue; }
                    // (what the board's * will list for it: its changes from the build's defaults)
                    object changes = null; try { var rj = Json.Parse(U.Read(Path.Combine(dir, "run.json"))); if (S(a, "board_why") != null && rj is D rd) rd["board_why"] = S(a, "board_why"); changes = Community.Changes(rj, Community.OwnDefaults(Json.S(rj, "exe"))); } catch { }
                    sent.Add(new D { ["run"] = r.Label, ["fps"] = r.Fps, ["changes"] = changes });
                }
                if (!dry) Community.SendPending();
                return new D { [dry ? "would_share" : "shared"] = sent, ["not_shared"] = skipped };
            });
            Add("archive_setup", "Hides a setup from the leaderboards (its results stay on the disk), or brings it back.", new[] { "setup:string:The setup's name", "archived:boolean:true to hide (default), false to bring it back" }, new[] { "setup" }, a =>
            {
                var r = RowOf(S(a, "setup")); if (r == null) return $"No setup '{S(a, "setup")}' (see leaderboard with archived=true).";
                bool want = B(a, "archived", true);
                if (r.Archived != want) Data.ToggleArchived(r.Mode, r.Key);
                return new D { ["setup"] = r.Key, ["archived"] = want };
            });
            Add("benchmark_again", "Runs a setup again with the settings of its last run, as the window's right-click 'Benchmark again': the new runs join the setup (more runs: a surer median and a known noise).", new[] { "setup:string:The setup's name", "runs:integer:How many more runs (default 1, at most 5)" }, new[] { "setup" }, a =>
            {
                var r = RowOf(S(a, "setup")); if (r == null) return $"No setup '{S(a, "setup")}' (see leaderboard).";
                int n = Math.Max(1, Math.Min(5, I(a, "runs", 1))), first = Setups.NextRun(r); var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff"); var labels = new List<string>();
                for (int i = 0; i < n; i++)
                {
                    var lines = Setups.AgainLines(r, first + i, $"Benchmark of {r.Build} again ({r.Key})", out var problem); if (lines == null) return problem;
                    Data.Enqueue($"t{stamp}-{i + 1:D2}.txt", lines); labels.Add(lines[0]);
                }
                return new D { ["queued"] = labels, ["window_open"] = WindowOpen(), ["busy_in_the_background"] = Busy.List(), ["note"] = "Follow with wait_for_runs." };
            });
            Add("fair_ab_test", "The fair way to test a change, as the window's 'Fair A/B test': A and B are run again in turns (A, B, A, B, ...), so heat and background work hit both the same. The new runs join each setup; then what_differs or compare says whether the gap is real or noise.", new[] { "a:string:Setup A", "b:string:Setup B", "rounds:integer:How many times each is run (2 to 5; default: the Test Lab's setting, 3)" }, new[] { "a", "b" }, a =>
            {
                var x = RowOf(S(a, "a")); var y = RowOf(S(a, "b"));
                if (x == null || y == null) return $"Not found: {string.Join(", ", new[] { x == null ? S(a, "a") : null, y == null ? S(a, "b") : null }.Where(v => v != null))}.";
                int rounds = Math.Max(2, Math.Min(5, I(a, "rounds", Lab.GetInt("AbRounds", 3, 2, 5))));
                var labels = Setups.QueueAb(x, y, rounds, out var problem); if (labels == null) return problem;
                return new D { ["queued"] = labels, ["rounds"] = rounds, ["about_minutes"] = rounds * 7, ["window_open"] = WindowOpen(), ["busy_in_the_background"] = Busy.List(), ["note"] = "Follow with wait_for_runs on these labels, then what_differs." };
            });
            Add("background_check", "The programs busy on this PC right now (4% of the processor or more): they make benchmark numbers lower and jumpier. The window warns about them before a benchmark.", null, null,
                a => { var b = Busy.List(); return new D { ["busy"] = b, ["quiet"] = b.Count == 0 }; });
            Add("set_option", "Changes one of the Test Lab's own settings (the window's cog): ArchiveDays (1-3650, minimum age for manual cleanup of replaced reports), DefaultRuns (1-5, runs the Benchmark window starts with), WarmUp (1 or 0), AbRounds (2-5, rounds of the fair A/B test), BusyCheck (1 or 0, warn about busy background programs), TimedSeconds (20, 44, 60 or 90; 44 is two full camera turns: how long each new benchmark run is timed; only compare runs timed the same length), DoneFlash and DoneSound (1 or 0: blink the taskbar / play a sound when the queue is finished), Compile (1 or 0: compile a build's source code when it is new or was changed; off, builds are run as built), SkipIntros (1 or 0: Play skips the intro videos).", new[] { "name:string:The setting's name", "value:string:The new value" }, new[] { "name", "value" }, a =>
            {
                var n = new[] { "DefaultRuns", "WarmUp", "AbRounds", "BusyCheck", "TimedSeconds", "DoneFlash", "DoneSound", "Compile", "SkipIntros", "ArchiveDays" }.FirstOrDefault(k => string.Equals(k, S(a, "name"), StringComparison.OrdinalIgnoreCase)); int v;
                if (n == null) return "Unknown setting: use ArchiveDays, DefaultRuns, WarmUp, AbRounds, BusyCheck, TimedSeconds, DoneFlash, DoneSound, Compile or SkipIntros.";
                if (!int.TryParse(S(a, "value"), out v)) return "The value must be a number.";
                int lo = n == "ArchiveDays" ? 1 : n == "AbRounds" ? 2 : n == "DefaultRuns" ? 1 : n == "TimedSeconds" ? 20 : 0, hi = n == "ArchiveDays" ? 3650 : n == "AbRounds" || n == "DefaultRuns" ? 5 : n == "TimedSeconds" ? 90 : 1; if (n == "TimedSeconds" && v != 20 && v != 44 && v != 60 && v != 90) return "TimedSeconds must be 20, 44, 60 or 90."; if (v < lo || v > hi) return $"{n} must be {lo} to {hi}.";
                Lab.Set(n, v.ToString());
                if (Lab.Get(n, "") != v.ToString()) return "Setting was not saved. See runner-errors.txt.";
                return new D { ["name"] = n, ["value"] = v };
            });
            Add("list_tools", "Every tool the Test Lab uses or works beside (" + (OnLinux ? "its own frame timer and recorder, nvidia-smi, Hotspot" : "PresentMon, Microsoft's C++ compiler files, Windows Performance Recorder, nvidia-smi, Windows Performance Analyzer, Radeon GPU Profiler") + "): its maker, licence, what it is for, how it is got (open-source ones come with the Test Lab or from their own release; the others from their maker's own site), whether it is on this PC and where.", null, null,
                a => global::Ltl.Tools.All.Select(t => (object)new D { ["id"] = t.Id, ["name"] = t.Name, ["maker"] = t.Maker, ["license"] = t.License, ["what_for"] = t.What, ["how_got"] = t.HowGot, ["page"] = t.Page, ["downloaded_by_the_test_lab"] = t.Auto, ["on_this_pc"] = t.Here, ["path"] = t.Path,
                    ["usable_in_runs"] = RunTools.IsUsable(t.Id), ["on_in_runs"] = RunTools.IsUsable(t.Id) ? (object)RunTools.On(t.Id) : null, ["in_a_run"] = RunTools.IsUsable(t.Id) ? RunTools.InRuns(t.Id) : null,
                    ["capture"] = RunTools.IsCapture(t.Id), ["wpr_profiles"] = t.Id == "wpr" ? RunTools.WprProfiles : null }).ToList());
            Add("set_tool", "Turns a tool on or off for every run (Settings.txt ToolOn.<id>, the window's Settings > Tools in every run). Ids: nvidia-smi (on by default), " + (OnLinux ? "wpr, the Lab's own recorder (off by default); frametimer is always on." : "wpr, rgp (off by default; rgp only with an AMD card); presentmon is always on.") + " A queue file's own key (WPR=, RGP=, NVSMI=) always wins, and TOOLS=0 in a queue file keeps Settings out of that run. " + RunTools.CostLine + " Answers the set of capture tools new runs get (their leaderboard).", new[] { "id:string:The tool's id (list_tools)", "on:boolean:true to use it in every run, false not to", "wpr_profiles:string:" + (OnLinux ? "Not on Linux: the recorder has one kind" : "For wpr: the profiles, a comma list (CPU, VirtualAllocation, ReferenceSet, ResidentSet, Pool, GPU, DiskIO, FileIO; default CPU,VirtualAllocation)") }, new[] { "id", "on" }, a =>
            {
                var id = (S(a, "id") ?? "").Trim().ToLowerInvariant(); var t = global::Ltl.Tools.Get(id);
                if (t == null) return "Unknown tool: use an id from list_tools.";
                if (!RunTools.IsUsable(id)) return $"{t.Name} is not used in runs ({(id == "wpa" ? "it opens WPR traces: the Analysis window's button does" : "compiling uses it; it is not a tool of its own in a run")}).";
                if (RunTools.IsTimer(id)) return new D { ["id"] = id, ["on"] = true, ["note"] = FrameTimer.Name + " is always on: the leaderboards are its numbers." };
                if (B(a, "on") && !RunTools.Offered(id)) return $"{t.Name} works only with an AMD card, and the card games draw on here is not AMD's: not turned on.";
                var wp = S(a, "wpr_profiles");
                if (id == "wpr" && OnLinux && !string.IsNullOrWhiteSpace(wp) && wp.Trim() != RunTools.WprProfiles) return $"The recorder on Linux has one kind, {RunTools.WprProfiles}: leave wpr_profiles out.";
                if (id == "wpr" && !OnLinux && !string.IsNullOrWhiteSpace(wp))
                {
                    var known = new[] { "VirtualAllocation", "ReferenceSet", "ResidentSet", "Pool", "CPU", "GPU", "DiskIO", "FileIO" };
                    var l = wp.Split(',').Select(x => x.Trim()).Where(x => x != "").ToList(); var bad = l.Where(x => !known.Contains(x)).ToList();
                    if (bad.Count > 0 || l.Count == 0) return $"Unknown WPR profile: {string.Join(", ", bad)} (use {string.Join(", ", known)}).";
                    Lab.Set("WprProfiles", string.Join(",", l));
                }
                bool on = B(a, "on"); RunTools.Set(id, on);
                // (the window's leaderboards switch to the board new runs go on, as when the person ticks it)
                if (RunTools.IsCapture(id)) Lab.Set("BoardTools", RunTools.GlobalSet());
                return new D { ["id"] = id, ["on"] = RunTools.On(id), ["on_this_pc"] = t.Here || RunTools.ReadsItself(id), ["wpr_profiles"] = id == "wpr" ? RunTools.WprProfiles : null,
                    ["new_runs_tool_set"] = RunTools.Shown(RunTools.GlobalSet()), ["note"] = (t.Here || RunTools.ReadsItself(id) ? "" : $"{t.Name} is not on this PC: runs go without it until it is (get_tool). ") + (RunTools.IsCapture(id) && on ? RunTools.CostLine : "") };
            });
            Add("get_tool", OnLinux ? "Says whether a tool is on this PC and where, or how it is got (list_tools gives the ids). On Linux everything runs need comes with the Test Lab or the graphics driver; the optional viewer Hotspot comes from the distribution's own app store or package list." : "Gets a tool straight from its maker and installs it (list_tools gives the ids): Radeon GPU Profiler (AMD cards: the newest .zip from AMD's servers, unpacked and its signature checked), Windows Performance Analyzer (from the Microsoft Store through winget). Microsoft's compiler files come by themselves the first time a build is compiled. Takes minutes; if the maker asks for a sign-in, its page opens instead.", new[] { "id:string:The tool's id from list_tools" }, new[] { "id" }, a =>
            {
                var t = global::Ltl.Tools.Get(S(a, "id")); if (t == null) return "Unknown tool: use an id from list_tools.";
                if (t.Here) return new D { ["on_this_pc"] = true, ["path"] = t.Path };
                if (!t.Installable) return new D { ["on_this_pc"] = false, ["result"] = t.Auto ? "use get_advanced_files" : OnLinux ? t.HowGot : "no direct download: use open_tool_page" };
                bool page; var res = global::Ltl.Tools.Install(t, m => { }, out page); if (page && !t.Here) U.Open(t.Page);
                return new D { ["on_this_pc"] = t.Here, ["path"] = t.Path, ["result"] = res, ["page_opened"] = page && !t.Here };
            });
            Add("open_tool_page", "Opens a tool's own download page in the person's browser (list_tools gives the ids).", new[] { "id:string:The tool's id from list_tools" }, new[] { "id" }, a =>
            {
                var t = global::Ltl.Tools.Get(S(a, "id")); if (t == null) return "Unknown tool: use an id from list_tools.";
                U.Open(t.Page); return new D { ["opened"] = t.Page };
            });
            Add("check_update", "Looks at the Test Lab's GitHub page for a newer version than this one.", null, null, a =>
            {
                string page; try { var n = Updates.NewerVersion(out page); return new D { ["this_version"] = Report.Version, ["newer_version"] = n, ["page"] = page }; }
                catch (Exception e) { return new D { ["this_version"] = Report.Version, ["error"] = e.Message, ["page"] = "https://github.com/" + Updates.Repo + "/releases" }; }
            });
            Add("get_settings", "The Test Lab's Settings.txt (the game folder and any folder overrides) and whether the game is found.", null, null,
                a => new D { ["file"] = Lab.CfgFile, ["text"] = TextOf(Lab.CfgFile, 4000), ["game_folder"] = Lab.GameDir, ["game_found"] = Lab.GameOk(Lab.GameDir), ["ps5_game_folder"] = Lab.Ps5Dir, ["ps5_game_found"] = Lab.Ps5Ok(Lab.Ps5Dir) });
            Add("list_engines", "The programs the Test Lab can run GTA VI with (VIctory and its forks, XCL, and the PS5 ones: Kyty-family emulators, AnyPS5-converted games): each one's exe names, how it is started, its settings prefix, whether the Test Lab compiles it, and which game files it needs. A queued test can override with KIND=<name>, EXE=<path>, RUN=<arguments>.", null, null,
                a => Engine.All.Select(e => (object)new D { ["name"] = e.Name, ["shown"] = e.Shown, ["exe_names"] = Os.Name == "Windows" ? e.Exes : e.Exes.Select(Path.GetFileNameWithoutExtension).ToArray(), ["starts_as"] = "<exe> " + e.Run, ["settings_prefix"] = e.Env, ["compiled_by_test_lab"] = e.Package != null, ["game_files"] = e.Ps5 ? "PS5 (folder with eboot.bin)" : "Xbox Series (folder with game_scarlett_master.exe)", ["game_files_found"] = e.GameOk, ["note"] = e.Note }).ToList());
            Add("list_packs", "Build packs: the kinds of build other than VIctory forks (XCL, ScarlettPort, Vilocity, AnyXboxX, Kelvaroq, PS5 emulators). Each is a small text file in the Test Lab's GitHub repo (packs/<name>.txt), downloaded only when a build of that kind is added and the user agrees. Lists every pack there is, whether it is on this PC, whether the user agreed to it, what it needs and its steps. A queued test may carry PACK_OK=1 when the user has agreed.", null, null,
                a => Packs.Index().Select(e => { var have = Engine.Named(e.Name); return (object)new D { ["name"] = e.Name, ["shown"] = e.Shown, ["on_this_pc"] = have != null, ["agreed"] = Packs.Approved(e.Name), ["recognised_by"] = e.Detect, ["needs"] = e.NeedsText(), ["game_files"] = e.Ps5 ? "PS5" : "Xbox Series", ["steps"] = (have ?? e).Steps, ["note"] = e.Note, ["file"] = Packs.Base + e.Name + ".txt" }; }).ToList());
            Add("set_ps5_game_folder", "Sets the PS5 game folder in Settings.txt (an unpacked PS5 copy: the folder with eboot.bin). Needed only for PS5 builds. The Test Lab does not unpack or decrypt .pkg files.", new[] { "folder:string:The folder with eboot.bin" }, new[] { "folder" }, a =>
            {
                if (!Lab.Ps5Ok(S(a, "folder"))) return $"No eboot.bin in {S(a, "folder")}.";
                var dir = Path.GetFullPath(S(a, "folder")); Lab.SetPs5Dir(dir); return $"{(OnLinux ? "Linux" : "")}Ps5Dir={dir}";
            });
            Add("set_game_folder", "Changes the game folder in Settings.txt (the folder with game_scarlett_master.exe). The window reads it when it starts.", new[] { "folder:string:The game folder" }, new[] { "folder" }, a =>
            {
                if (!Lab.GameOk(S(a, "folder"))) return $"No game_scarlett_master.exe in {S(a, "folder")}.";
                var dir = Path.GetFullPath(S(a, "folder")); Lab.SetGameDir(dir); return $"{(OnLinux ? "Linux" : "")}GameDir={dir} (the Test Lab window needs a restart to use it)";
            });
            Add("show_to_user", "Opens something on the person's screen, as the window's Results menu does: the results folder, the report, a run's folder, a comparison's folder, a build's folder, " + (OnLinux ? "a recording (wpr) in Hotspot." : "a WPR trace (wpr) in Windows Performance Analyzer, an AMD capture (rgp) in Radeon GPU Profiler."), new[] { "what:string:results_folder, report, run_folder, comparison_folder, wpr, rgp, build_folder", "label:string:The run (run_folder, wpr, rgp), the comparison name (comparison_folder) or the build (build_folder)" }, new[] { "what" }, a =>
            {
                var lb = S(a, "label") ?? ""; Func<string, string, string> folder = (d, miss) => { if (!Directory.Exists(d)) return miss; Os.Desktop.OpenFolder(d); return "opened " + d; };
                switch (S(a, "what"))
                {
                    case "results_folder": return folder(Lab.Export, "No results yet.");
                    case "report": { var r = Path.Combine(Lab.Export, "Report.md"); if (!File.Exists(r)) return "No report yet."; Os.Desktop.OpenText(r); return "opened " + r; }
                    case "run_folder": return folder(ExportDir(lb), $"No folder for {lb} yet.");
                    case "comparison_folder": return folder(Path.Combine(Lab.Export, "Comparisons", lb), $"No comparison '{lb}'.");
                    case "build_folder": return folder(Path.Combine(Lab.Builds, lb), $"No build '{lb}'.");
                    case "wpr": case "rgp": { var r = Captures.Open(S(a, "what"), lb); return r; }
                }
                return "what: results_folder, report, run_folder, comparison_folder, wpr, rgp, build_folder";
            });
            DefineAb();   // queue_ab, ab_summary (AgentAb.cs)
        }

        public static string SelfTest()
        {
            Define(); var o = new List<string>();
            foreach (var n in new[] { "lab_status", "list_builds", "leaderboard", "list_runs", "get_pc_info", "get_settings", "list_comparisons", "get_events", "background_check" })
                o.Add($"{n}: {AsText(Tools.First(t => t.Name == n).Run(new D())).Length} chars");
            return $"{Tools.Count} tools; " + string.Join(", ", o);
        }
        // ---- running ----
        static string AsText(object r) => r is string s ? s : Json.Write(r);
        static string ImageBase64(string path)
        {
            try
            {
                using (var img = Os.Pictures.Open(path))
                {
                    int w = Math.Min(img.Width, 1280), h = (int)(img.Height * (double)w / img.Width);
                    using (var b = img.Small(w, h, Shrink.Plain)) return Convert.ToBase64String(b.Jpeg());
                }
            }
            catch { return null; }
        }

        // One tool asked as a program would (the self-checks).
        internal static object Ask(string name, string json)
        {
            if (Tools.Count == 0) Define();
            var tool = Tools.First(t => t.Name == name); var given = Sent(json); return BadCall(tool, given) ?? tool.Run(given);
        }

        public static int Main(string[] args)
        {
            if (Tools.Count == 0) Define();
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            if (args.Length == 0 || args[0] == "tools")
            {
                foreach (var t in Tools) { stdout.WriteLine($"{t.Name}: {t.Desc}"); foreach (var p in t.Props) stdout.WriteLine($"    {p.Key} ({((D)p.Value)["type"]}{(t.Required.Contains(p.Key) ? ", required" : "")}): {((D)p.Value)["description"]}"); }
                return 0;
            }
            if (args[0] != "mcp")
            {
                var tool = Tools.FirstOrDefault(t => t.Name == args[0]); if (tool == null) { stdout.WriteLine(NoTool(args[0])); return 1; }
                object given; try { given = args.Length > 1 ? Sent(string.Join(" ", args.Skip(1))) : new D(); } catch { stdout.WriteLine($"The arguments are not valid JSON. Send one object in double quotes, like {{\"label\": \"my-run\"}}. {Usage(tool)}"); return 1; }
                var badCall = BadCall(tool, given); if (badCall != null) { stdout.WriteLine(badCall); return 1; }
                try
                {
                    var res = tool.Run(given);
                    if (res is D d && d.ContainsKey("__images")) d.Remove("__images");
                    stdout.WriteLine(AsText(res)); return 0;
                }
                catch (Exception e) { stdout.WriteLine("Error: " + e.Message); return 1; }
            }
            var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)); string line;
            while ((line = stdin.ReadLine()) != null)
            {
                if (line.Trim() == "") continue;
                object msg; try { msg = Sent(line); } catch { stdout.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32700,\"message\":\"Parse error\"}}"); continue; }   // (answered: a client waits for every request)
                var id = Json.At(msg, "id"); var method = Json.S(msg, "method"); var prm = Json.At(msg, "params");
                if (id == null) continue;   // notifications need no answer
                object result = null; D error = null;
                switch (method)
                {
                    case "initialize":
                        result = new D { ["protocolVersion"] = Json.S(prm, "protocolVersion") ?? "2024-11-05", ["capabilities"] = new D { ["tools"] = new D { ["listChanged"] = false } },
                            ["serverInfo"] = new D { ["name"] = "leonida-test-lab", ["version"] = Report.Version }, ["instructions"] = "The Leonida Test Lab benchmarks, profiles and compares GTA VI VIctory builds on this PC. Call lab_guide first." };
                        break;
                    case "ping": result = new D(); break;
                    case "tools/list":
                        result = new D { ["tools"] = Tools.Select(t => { var sch = new D { ["type"] = "object", ["properties"] = t.Props }; if (t.Required.Length > 0) sch["required"] = t.Required; return (object)new D { ["name"] = t.Name, ["description"] = t.Desc, ["inputSchema"] = sch }; }).ToList() };
                        break;
                    case "tools/call":
                        {
                            var tool = Tools.FirstOrDefault(t => t.Name == Json.S(prm, "name"));
                            if (tool == null) { error = new D { ["code"] = -32602, ["message"] = NoTool(Json.S(prm, "name")) }; break; }
                            var badCall = BadCall(tool, Json.At(prm, "arguments") ?? new D()); if (badCall != null) { error = new D { ["code"] = -32602, ["message"] = badCall }; break; }
                            try
                            {
                                var res = tool.Run(Json.At(prm, "arguments") ?? new D()); var content = new List<object>();
                                if (res is D d && d.TryGetValue("__images", out var imgs))
                                {
                                    d.Remove("__images");
                                    foreach (var p in (IEnumerable<string>)imgs) { var b = ImageBase64(p); if (b != null) content.Add(new D { ["type"] = "image", ["data"] = b, ["mimeType"] = "image/jpeg" }); }
                                }
                                content.Insert(0, new D { ["type"] = "text", ["text"] = AsText(res) });
                                result = new D { ["content"] = content, ["isError"] = false };
                            }
                            catch (Exception e) { result = new D { ["content"] = new List<object> { new D { ["type"] = "text", ["text"] = "Error: " + e.Message } }, ["isError"] = true }; }
                            break;
                        }
                    default: error = new D { ["code"] = -32601, ["message"] = "Method not found: " + method }; break;
                }
                var reply = new D { ["jsonrpc"] = "2.0", ["id"] = id }; if (error != null) reply["error"] = error; else reply["result"] = result;
                stdout.WriteLine(Json.Write(reply, false));
            }
            return 0;
        }
    }
}
