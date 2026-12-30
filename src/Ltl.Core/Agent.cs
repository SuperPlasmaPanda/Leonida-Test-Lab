// The AI-agent interface: "Leonida Test Lab.exe" agent mcp   (an MCP server on stdin/stdout)
//                         "Leonida Test Lab.exe" agent <tool> [json]   (one tool, the answer printed)
//                         "Leonida Test Lab.exe" agent tools   (every tool with its inputs)
// It reads the same files the window does and queues tests the same way; what only the window can do
// (skip, play, pick a build) is asked of it through Results\Internal\agent-requests. No administrator rights.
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
        class Tool { public string Name, Desc; public D Props = new D(); public string[] Required = new string[0]; public Func<object, object> Run; public bool Waits; }   // (Waits: may take minutes doing nothing, so other calls go on beside it: AgentMcp.cs)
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
        static void Add(string name, string desc, string[] props, string[] required, Func<object, object> run, bool waits = false)
        {
            var t = new Tool { Name = name, Desc = Words.Folder(desc), Required = required ?? new string[0], Run = run, Waits = waits };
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
            bool enough = Math.Min(best.N, next.N) >= RunQuality.Enough, real = enough && best.Lo > next.Hi && best.Fps - next.Fps > spread;
            var d = new Dictionary<string, object> { ["values"] = rows.Select(x => (object)new Dictionary<string, object> { ["value"] = x.Value, ["fps"] = Math.Round(x.Fps, 1), ["runs"] = x.N, ["fps_lowest_run"] = Math.Round(x.Lo, 1), ["fps_highest_run"] = Math.Round(x.Hi, 1) }).ToList(),
                ["best"] = best.Value, ["verdict"] = (!enough ? $"NOT ENOUGH RUNS ({RunQuality.Enough} of each are needed)" : real ? "REAL" : "NOISE") + $": {best.Value} gives {best.Fps:0.0} fps, {next.Value} {next.Fps:0.0} (runs of one value differ by up to {spread:0.0} fps)" };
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
            var ct = Json.At(j, "compiled_while_timed"); if (ct != null && !Json.B(ct, "looks_like_a_log") && U.D(Json.S(ct, "seconds")) >= 2) s.Add($"Shaders were still being compiled in {Json.S(ct, "seconds")} of its {Json.S(ct, "of_seconds")} timed seconds, which lowers the fps and causes stutters: it was not fully warmed up.");
            if (Json.At(j, "stutter_causes") is System.Collections.IEnumerable sc) { var top = sc.Cast<object>().FirstOrDefault(); if (top != null) s.Add($"It had {Frames.Stutters(fr):0} stutters; {Json.S(top, "share_pct")}% of the stutter time was: {Json.S(top, "cause")}."); }
            var tw = Json.At(j, "same_views_twice"); if (tw != null && !Json.B(tw, "steady", true)) s.Add($"It was not steady: the second pass over the same views was {Json.S(tw, "second_pass_slower_pct")}% slower than the first.");
            var vm = Json.At(j, "video_memory"); if (vm != null && Json.B(vm, "card_full", true) && U.D(Json.S(vm, "shared_peak_mb")) - U.D(Json.S(vm, "shared_start_mb")) >= 300) s.Add("The card's own memory was full and data moved to the PC's memory.");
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
            if (fr != null && Frames.Stutters(fr) == 0 && U.D(Json.S(fr, "fps_median")) > 0) s.Add("No stutters (no frame over twice the ones just before it).");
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
        internal static bool WindowOpen() { var hb = Lab.R("window-heartbeat.txt"); return File.Exists(hb) && (DateTime.Now - File.GetLastWriteTime(hb)).TotalSeconds < 30; }
        // Tests are run by `ltl run`, with no window: it writes "run" after the time.
        static bool WindowIsRunner() { try { return U.Read(Lab.R("window-heartbeat.txt")).Contains("run"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); return false; } }
        // Asked of the window, or why it can't be.
        static string AskedOfWindow(string action, D data) => !WindowOpen() ? "The Test Lab window is not open: it does this." : WindowIsRunner() && action != "skip" ? "Only the Test Lab window can do this, and it is not open: `ltl run` runs the tests now." : $"asked ({AskWindow(action, data)})";
        // `ltl run` reads the requests in the window's place: it ends the run going on, the rest needs the window.
        internal static void AnswerWithoutWindow()
        {
            var rq = Lab.R("agent-requests"); if (!Directory.Exists(rq)) return;
            foreach (var f in Directory.GetFiles(rq, "*.json").OrderBy(x => x, StringComparer.Ordinal))
            {
                string note = "only the window can do this";
                try
                {
                    var r = Json.Parse(U.Read(f)); var done = Path.Combine(rq, "done"); Directory.CreateDirectory(done); File.Move(f, Path.Combine(done, Path.GetFileName(f)), true);
                    if (TooOld(r)) note = "not done: it was asked too long ago"; else if (Json.S(r, "action") == "skip") { note = Runner.Current == null ? "nothing to skip: no test is running" : "skipped the run going on"; Runner.Skip(); }
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); continue; }
                U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} {Path.GetFileName(f)}: {note}");
            }
        }
        // A request nobody read in time (the window closed meanwhile): hours later it would start a game or end another test.
        internal static bool TooOld(object request) => DateTime.TryParse(Json.S(request, "asked"), U.Inv, System.Globalization.DateTimeStyles.None, out var at) && DateTime.Now - at > TimeSpan.FromMinutes(2);
        internal static string CurrentRun() => WindowOpen() && File.Exists(Lab.R("current-run.txt")) ? U.First(Lab.R("current-run.txt")) : null;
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
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return U.GameRunning() && cur == null ? "a game started with Play (or by hand) is running" : null;
        }
        // Why queued tests are waiting for a game the person runs (runner-waiting.txt, written by the runner), or null.
        // Is the person at the PC? Told only while agents' work waits for them to leave (Away.cs).
        static string Person() => !Away.On ? null : Away.Seen() is string here ? "at the PC: " + here : "away";
        static string WaitNote()
        {
            try { var f = Lab.R("runner-waiting.txt"); if (WindowOpen() && File.Exists(f)) return "queued tests wait: " + (U.Read(f).Trim() is var why && why.EndsWith(Runner.UntilAway) ? why : why + Runner.UntilClosed); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return null;
        }
        // Why a run's name cannot be used for a new test, or null when it is free: a run of that name finished, is going on
        // or was tried (its status file; one that never began may be used again), or a test of that name is
        // queued, paused or held. The runner refuses a finished name only when it takes the file, and then writes no status,
        // so wait_for_runs would see the first run's "done" for both: the tools refuse the name at once instead.
        static string NameInUse(string label)
        {
            var st = Lab.R(label + "-status.txt");
            try { if (File.Exists(st) && !Data.NeverBegan(U.Read(st))) return $"The name '{label}' was used before (it has a status: {U.First(st)})."; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            try { var cur = Lab.R("current-run.txt"); if (File.Exists(cur) && U.First(cur).Trim('\uFEFF').Trim() == label) return $"'{label}' is the run going on: pick another name."; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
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
            return (own.Count > 0 ? own : all.Where(x => x.l.StartsWith(name + "-", StringComparison.Ordinal) || x.l.StartsWith("ref-" + name + "-", StringComparison.Ordinal)).ToList()).Select(x => x.f).ToArray();
        }
        static string AskWindow(string action, D data)
        {
            var rq = Lab.R("agent-requests"); Directory.CreateDirectory(rq);
            var id = $"{DateTime.Now:yyyyMMddHHmmssfff}-{action}";
            File.WriteAllText(Path.Combine(rq, id + ".tmp"), Json.Write(new D { ["action"] = action, ["data"] = data, ["asked"] = DateTime.Now.ToString("s") }, false));
            File.Move(Path.Combine(rq, id + ".tmp"), Path.Combine(rq, id + ".json")); return id;
        }
        // ToolSet: the capture tools the run used (RunTools: "" = none); each set has its leaderboard. Profiled: it had some.
        class RunRow { public bool Flown; public string Label, Setup, Build, Console, When, Result, Why, TimedBy, ToolSet; public double Fps; public double? Low; public SpinKind Spin; public (string Size, string Upscaler) Picture; public bool Warm; public bool Profiled => ToolSet != RunTools.Plain; }
        static List<RunRow> RunsTable() { var saved = SavedResult.Ranked().ToList(); HandRepeats(saved); return saved.Select(r => new RunRow
        {
            Label = r.Label, Setup = Data.GroupKey(r.Label), Build = r.Build, Console = r.Mode == "S" ? "series-s" : "series-x",
            When = r.When, Result = r.Result, Why = r.Why, Fps = r.Fps, Low = r.Low, Spin = r.Spin, Picture = r.Picture, Flown = r.Flown, TimedBy = r.Method,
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
            var sds = RunsTable().Where(r => !r.Warm && !r.Profiled && !r.Flown).GroupBy(r => r.Console + "|" + r.Setup + "|" + r.Spin).Select(g => Data.Sd(g.Select(r => r.Fps))).Where(v => v != null).Select(v => v.Value).ToList();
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
            rows = SpinLength.LikeNewest(rows.Where(r => r.Console == rows[rows.Count - 1].Console), r => (r.Spin, r.Picture)); var sd = Data.Sd(rows.Select(r => r.Fps)); string mode = rows[0].Console == "series-s" ? "S" : "X"; string key = rows.Any(r => r.Setup == n) ? n : rows[0].Setup;
            var methods = rows.Select(r => r.TimedBy).Distinct().ToList();
            return new Setup { Key = key, Name = key, Mode = mode, Tools = set, Build = rows[0].Build, Labels = string.Join("|", rows.Select(r => r.Label)), Runs = rows.Count, Method = methods.Count == 1 ? methods[0] : "mixed timers",
                Samples = rows.Select(r => r.Fps).ToArray(), Med = Data.OfRuns(rows.Select(r => r.Fps)), Fps = U.F(Data.OfRuns(rows.Select(r => r.Fps)), "0.0"), Noise = sd ?? TypicalNoise(), NoiseKnown = sd != null, Note = Data.Note(mode, key), Archived = Data.Archived().Contains(mode + "|" + key) };
        }
        // The newest run a build's name stands for, and each build's newest run with an analysis: its plain runs when it has any, else
        // its newest with capture tools (as SetFor); never one whose frames were partly made up, which is on no real board.
        static IEnumerable<RunRow> NewestFirst(IEnumerable<RunRow> rows) => rows.Where(r => !r.ToolSet.Contains(RunTools.GenFrames)).Reverse().OrderBy(r => r.ToolSet == RunTools.Plain ? 0 : 1);
        static RunRow NewestOf(IEnumerable<RunRow> rows, string build) => NewestFirst(rows.Where(r => !r.Warm && r.Fps > 0 && string.Equals(r.Build, build, StringComparison.OrdinalIgnoreCase))).FirstOrDefault();
        // What a run timed: only runs of the same test, on the same console, say anything about each other.
        static string TestOf(RunRow r) => r.Console + " " + (Measurement.ForRun(r.Label) ?? "");
        // Of these, the runs of the one test that most builds were in (the newest such; reference: one this build was in).
        static List<RunRow> OneTest(List<RunRow> rows, string reference)
        {
            var tests = rows.Where(r => !r.ToolSet.Contains(RunTools.GenFrames)).Select((r, i) => (r, i)).GroupBy(x => TestOf(x.r)).Where(g => reference == null || g.Any(x => string.Equals(x.r.Build, reference, StringComparison.OrdinalIgnoreCase))).ToList();
            return tests.OrderByDescending(g => g.Select(x => x.r.Build).Distinct().Count()).ThenByDescending(g => g.Max(x => x.i)).FirstOrDefault()?.Select(x => x.r).ToList() ?? new List<RunRow>();
        }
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
        static D Origin(string dir)
        {
            string from = "", commit = "";
            foreach (var l in U.Lines(Path.Combine(dir, "downloaded-from.txt"))) { if (l.StartsWith("link: ")) from = l.Substring(6); else if (l.StartsWith("commit: ")) commit = l.Substring(8); }
            return new D { ["source"] = from, ["commit"] = commit };
        }
        static string RunPart(string r, int n) => r == "warm" ? "warm-up" : $"run {r.Substring(1)} of {n}";

        // Every tool, in the order "agent tools" and an AI agent list them.
        static void Define()
        {
            DefineResults(); DefineTests(); DefineQuestions(); DefineQueue(); DefineBuilds(); DefineRuns(); DefineSettings(); DefineAb(); DefineTrials(); DefineWindow();
        }

        public static string SelfTest()
        {
            Define(); var o = new List<string>();
            foreach (var n in new[] { "lab_status", "list_builds", "leaderboard", "list_runs", "get_pc_info", "get_settings", "list_comparisons", "get_events", "background_check" })
                o.Add($"{n}: {AsText(Tools.First(t => t.Name == n).Run(new D())).Length} chars");
            return $"{Tools.Count} tools; " + string.Join(", ", o);
        }
    }
}
