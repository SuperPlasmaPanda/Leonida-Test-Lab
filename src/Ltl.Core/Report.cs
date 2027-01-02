// Results that people and AI tools can read (made again from the runs' own files after every run):
//   Results\Report.md   this PC, how runs are measured, every build and run, problems
//   Results\results.csv one line per run
//   Results\<build>\build.md, Results\<build>\<run>\ run.md, run.json, frames.md, charts, frametimes.csv,
//                       screenshots, game-log.txt, game-warnings.txt, build-log.txt, tracy.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    // What the runner knows about a finished run, for its folder.
    public class RunFacts
    {
        public Measurement Measurement;
        public Dictionary<string, object> FrameStats;
        public string Method;
        public bool? Eligible;
        public string SummaryRow, Rejection;
        public string Label, Tree, Exe, Background, ExternalAt, Result, Stage, Memory, StageTimes, Cache;
        public string[] Lines = new string[0];
        public DateTime Started;
        public string Save;   // (the save it started from: Community.SaveFingerprint)
        public string LaunchFrom, LaunchArgs; public string[] LaunchLines = new string[0];
        internal RulesHere Rules;
        public bool Pictures;   // (a picture test: PictureTest.cs)
        public bool Locked, LockedTry; public string NotTheSame;   // (a locked test, and why it was not as in every other run after all: LockedTest.cs)
        public List<string> LeftOut = new List<string>();   // (options and settings the build refused at an earlier start, left out of this one: RefusedAtStart.cs)
        public string ShaderHeap;   // (NVIDIA's, as the driver has it for this program: HeapNote.SizeIn)
        public string Blur; public bool BlurSeen;   // (motion blur, "on" or "off"; Seen: the game said so, else it is what the test asked for: TestBlur.cs)
        public string ToolSet = ""; public string[] ToolLines = new string[0];   // (RunTools: the run's capture tools and each tool's state)
        public double? InFrontS, TimedSeenS, CoveredS; public string ShownOn, AskedScreen; public int ScreenHz;   // (the game's window in front while timed: seconds of the seconds looked at; the screen's refresh)
    }

    // RouteBench measures script ticks, so keep these results out of PresentMon aggregates. What its own lines call the 1% low is the slowest
    // hundredth of the ticks together: fps_slowest_1pct in the Lab, whose 1% low is 1000 / the 99th percentile everywhere (Frames.Stats).
    internal sealed class RouteResult
    {
        internal int Zones, Frames;
        internal string Summary() => FormattableString.Invariant($"bench route: finished: {Zones} zones, {Frames} frames in {Seconds:0.0} s, {Average:0.0} fps average, slowest 1% together {Low:0.0} fps, worst frame {Worst:0} ms, median {Median:0.0} ms, 99th percentile {P99:0.0} ms");
        internal double Seconds, Average, Low, Worst, Median, P99;
        internal static RouteResult Parse(string line)
        {
            if (line == null || !line.Contains("bench route:")) return null;
            var match = line.Contains("bench route: result-v1|")
                ? Regex.Match(line, @"bench route: result-v1\|(\d+)\|(\d+)\|([\d.]+)\|([\d.]+)\|([\d.]+)\|([\d.]+)\|([\d.]+)\|([\d.]+)\|end\b")
                : Regex.Match(line.Replace(';', ','), @"bench route: finished: (\d+) zones?, (\d+) frames in ([\d.]+) s, ([\d.]+) fps average, (?:1% low|slowest 1% together) ([\d.]+) fps, worst frame ([\d.]+) ms, median ([\d.]+) ms, 99th percentile ([\d.]+) ms\b");
            var r = new RouteResult();
            var g = match.Groups;
            if (!match.Success || !int.TryParse(g[1].Value, out r.Zones) || r.Zones <= 0 ||
                !int.TryParse(g[2].Value, out r.Frames) || r.Frames <= 0 ||
                !U.TryD(g[3].Value, out r.Seconds) || r.Seconds <= 0 ||
                !U.TryD(g[4].Value, out r.Average) || r.Average <= 0 ||
                !U.TryD(g[5].Value, out r.Low) || !U.TryD(g[6].Value, out r.Worst) ||
                !U.TryD(g[7].Value, out r.Median) || r.Median <= 0 ||
                !U.TryD(g[8].Value, out r.P99) || r.P99 < r.Median || r.Worst + 0.5 < r.P99) return null;
            return r;
        }

        internal double Low1 => Math.Round(1000 / P99, 2);
        // A report from before 3.2 whose result is the flight's own numbers kept the slowest hundredth as its 1% low.
        internal static void OneLow(object report)
        {
            if (Json.S(report, "method") != "RouteBench" || Json.At(report, "route_bench") != null || !(Json.At(report, "frames") is Dictionary<string, object> f)) return;
            if (f.ContainsKey("fps_slowest_1pct") || !(Json.N(f, "frametime_p99_ms") is double p99 && p99 > 0) || Json.N(f, "fps_1pct_low") == null) return;
            f["fps_slowest_1pct"] = f["fps_1pct_low"]; f["fps_1pct_low"] = Math.Round(1000 / p99, 2);
        }

        internal Dictionary<string, object> Stats() => new Dictionary<string, object>
        {
            ["frames"] = Frames, ["seconds"] = Seconds, ["fps_average"] = Average,
            ["fps_median"] = Math.Round(1000 / Median, 2), ["fps_1pct_low"] = Low1, ["fps_slowest_1pct"] = Low,
            ["frametime_max_ms"] = Worst, ["frametime_median_ms"] = Median, ["frametime_p99_ms"] = P99
        };
    }

    public static class Report
    {
        public const string Version = "4.1.0";   // (the relay takes plain numbers alone. Before its release 3.0 was 2.99.0, older than 3.0.0, so its testers are offered this)
        // A test copy (built with -p:TestCopy=true, never by the release scripts; Program sets this first): opens beside the Test
        // Lab in use, sends nothing (BugReport.RelayOk, which all sending asks first) and offers no update.
        public static bool TestCopy;
        // A test copy given to somebody to look at the next version (-p:Preview=true): says PREVIEW and shares no results and no stats. It asks about bug reports at its start; the bug button always sends.
        // Its results may never go on the board, also not later: the tests can still change before the release.
        public static bool Preview;
        // Where updates are looked for (owner/name on GitHub).
        public const string Repo = "SuperPlasmaPanda/Leonida-Test-Lab";
        internal static readonly Regex Ansi = new Regex("\u001b\\[[0-9;]*m");


        public static string BuildName(string label) => Regex.Replace(label, "-(warm|video|r\\d+)$", "");
        // The folder a run was exported to; null: not exported.
        internal static string RunDir(string label) { var d = Path.Combine(Lab.Export, BuildName(label), RunName(label)); return Directory.Exists(d) ? d : null; }
        public static string RunName(string label) { var m = Regex.Match(label, "-(warm|video|r\\d+)$"); return m.Success ? m.Groups[1].Value : "run"; }

        // A run's tools file as data: { "<tool id>": "on (why)" | "off (why)", "wpr_profiles": ... }.
        static Dictionary<string, object> ToolsOf(string[] lines)
        {
            var d = new Dictionary<string, object>();
            foreach (var l in lines ?? new string[0]) { var i = l.IndexOf('='); if (i > 0 && !l.StartsWith("set=")) d[l.Substring(0, i)] = l.Substring(i + 1); }
            return d;
        }
        // The capture files a run left in Results\Internal (kind -> path): wpr (.etl or .perf), rgp (.rgp), after_wpr.
        internal static bool CaptureInterrupted(string label) =>
            File.Exists(Lab.R(label + "-captures-interrupted.txt")) ||
            U.First(Lab.R(label + "-status.txt")).StartsWith("done (skipped", StringComparison.OrdinalIgnoreCase);

        public static Dictionary<string, object> Captures(string label)
        {
            var d = new Dictionary<string, object>();
            if (CaptureInterrupted(label)) return d;
            // (PIX captures of runs before 3.0 stay in the run's folder; PIX was taken out, so they are not offered to open)
            foreach (var k in new[] { Tuple.Create("wpr", ""), Tuple.Create("rgp", ".rgp"), Tuple.Create("after_wpr", "-after") })
            {
                string path = k.Item1.EndsWith("wpr") ? Ltl.Captures.Trace(label + k.Item2) : Lab.R(label + k.Item2);
                if (File.Exists(path)) d[k.Item1] = path;
            }
            return d;
        }
        public static string CaptureName(string kind, string file) => file.EndsWith(".perf") ? (kind == "after_wpr" ? "Recording of the seconds after the timing" : "Recording of the whole run") + " (open in Hotspot, perf or Firefox' profiler)" : kind == "wpr" ? "WPR trace (open in Windows Performance Analyzer)" : kind == "rgp" ? "Radeon GPU Profiler capture of one frame (open in Radeon GPU Profiler)" : kind == "after_wpr" ? "WPR trace of the seconds after the timing (open in Windows Performance Analyzer)" : kind;

        internal static int TimedSeconds(string value) =>
            int.TryParse(value, out var seconds) ? Math.Max(10, Math.Min(180, seconds)) : 30;

        // One run's folder (after the run, from its files in Results\Internal).
        public static void ExportRun(RunFacts x)
        {
            string label = x.Label, b = BuildName(label), rn = RunName(label);
            if (string.IsNullOrWhiteSpace(b.Trim('.')) || b.IndexOfAny(Paths.NotInNames) >= 0 || b != b.TrimEnd(' ', '.'))
                throw new InvalidDataException("Invalid report folder for " + label);
            string bdir = Path.Combine(Lab.Export, b);
            List<string> bmd = null;
            if (x.Rejection != null) U.Log(Lab.R("rejected-runs.txt"), $"{DateTime.Now:s} {label}: {x.Rejection}");   // (one list of runs not counted, with the rule that refused each)
            var folder = Path.Combine(bdir, rn); var after = new List<Action>();
            RunExport.Replace(folder, label, dir => bmd = WriteRun(x, dir, folder, after));
            // (only now: a report that could not be finished is made again, and would be told twice)
            foreach (var a in after) a();
            // (the lists over all runs are made anew after every run: one that a spreadsheet holds open does not undo this run's report)
            try { WriteBuildReport(bdir, bmd); WriteLabReport(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Log("the lists of all runs", e, label); }
        }

        static List<string> WriteRun(RunFacts x, string dir, string folder, List<Action> after)
        {
            string label = x.Label, b = BuildName(label), rn = RunName(label);
            Func<string, string> In = s => Lab.R(label + s);
            string status = x.Result ?? U.Read(In("-status.txt")).Trim(' ', '\r', '\n');
            bool counted = U.Lines(Lab.R("summary.csv")).Any(l => l.StartsWith(label + ","));
            var route = (U.Key(x.Lines, "ROUTE") ?? "").Trim();
            bool flown = route != "" || x.Locked;   // (the add-on moved the camera: a locked deck spin is one of its routes)
            var result = !flown ? null : RouteResult.Parse(status);
            var stats = x.Method != null ? x.FrameStats : !flown ? Frames.Stats(In("-presentmon.csv")) : result?.Stats();
            Frames.CpuTotal(stats, U.Csv(In("-telemetry.csv")));
            bool title = status.Contains("timed from the game's window title");
            string method = x.Method ?? (flown ? "RouteBench" : title ? "Window title" : FrameTimer.Of(label));
            string start = status.Contains("from the deck") ? "on the deck starting at " : "starting at ";
            // (a flight timed by PresentMon too: its frames are the capture cut to the route's zones, FlightTrim)
            bool flightPm = flown && File.Exists(In("-presentmon.csv")) && new FileInfo(In("-presentmon.csv")).Length > 0;
            var routeLog = flown ? U.Lines(File.Exists(In("-route.txt")) ? In("-route.txt") : In("-ztrx.err")) : new string[0];
            var places = route != "" && flightPm && result != null ? FlightPlaces.Of(PmTable.Load(In("-presentmon.csv")), routeLog, System.Diagnostics.Stopwatch.Frequency) : null;
            FlightPlaces.UpdateTime(stats, places, routeLog);
            string measured = flown
                ? result == null ? "RouteBench, no complete result" : flightPm ? $"{FrameTimer.Of(label)} over {(route == "" ? "the deck spin" : "the camera flight " + route)}, {U.F(result.Seconds, "0.#")} s (the route benchmark's own count: {result.Frames} script ticks)" : $"RouteBench, {route}, {U.F(result.Seconds, "0.#")} s ({result.Frames} script ticks)"
                : stats == null && !title ? "No complete timing"
                : $"{method}, {TimedSeconds(U.Key(x.Lines, "TIMED"))} s {start}{x.ExternalAt} s after the game started";
            var settings = x.Lines.Skip(1).Where(QueueCheck.GameSetting).ToArray();   // (a fork's own prefix too)
            string src = "", commit = "";
            var df = Path.Combine(x.Tree ?? "", "downloaded-from.txt");
            foreach (var l in U.Lines(df)) { if (l.StartsWith("link: ")) src = l.Substring(6); else if (l.StartsWith("commit: ")) commit = l.Substring(8); }
            if (src == "") src = x.Tree ?? "";
            string mode = (U.Key(x.Lines, "ARGS") ?? "").Contains("series-s") ? "Series S" : "Series X";   // (the run's own arguments, as Data.Info reads them: not a note that names a console)
            // (the game's program was replaced under the same name since this setup's last run: told, and Compare gives no verdict over both)
            string game = BuildPrint.GameFile(x.Exe), before = game == null ? null : AllRuns(Path.Combine(Lab.Export, b)).Where(r => Json.S(r, "label") != label).Select(r => Json.S(r, "label")).LastOrDefault(l => SavedResult.GameFileOf(l) != "");
            var other = before != null && SavedResult.GameFileOf(before) != game ? before : null;
            if (other != null) Runner.Event($"{label}: the game's file is not the one {other} ran with, though the name is the same: their numbers are of two different games");
            var run = new Dictionary<string, object>
            {
                ["test_lab_version"] = Version, ["preview"] = Preview ? true : null, ["build"] = b, ["run"] = rn, ["label"] = label,
                ["benchmark_preset"] = U.Key(x.Lines, "BENCHMARK_PRESET"),
                ["result_schema"] = x.Method == null ? null : (object)1,
                ["benchmark_build"] = BuildProgram.Full(U.BuildName(x.Tree) ?? b, x.Exe), ["build_id"] = BuildIds.IdOf(x.Tree), ["why"] = U.Key(x.Lines, "WHY") ?? "",
                ["kind"] = rn == "warm" ? "warm-up (shaders made; not counted)" : rn == "video" ? "filmed (for its video; not counted)" : "measured",
                ["integrity_issue"] = x.Rejection, ["fail_code"] = FailCode.Of(U.Read(In("-crash.txt")), status, x.Rejection)?.Code, ["counted"] = x.Eligible ?? (x.Rejection == null && counted && rn != "warm" && !File.Exists(FrameGen.Marker(label)) && (!flown || result != null)), ["result"] = status, ["reached"] = x.Stage ?? "", ["memory"] = x.Memory ?? "", ["loading"] = x.StageTimes ?? "", ["shader_cache"] = x.Cache ?? "", ["windows"] = Os.Pc.SystemFacts(), ["built"] = BuiltFacts(x.Tree, x.Exe),
                ["console"] = mode, ["source"] = src, ["commit"] = commit, ["exe"] = x.Exe ?? "",
                ["started"] = x.Started.ToString("s"), ["ended"] = DateTime.Now.ToString("s"), ["minutes"] = Math.Round((DateTime.Now - x.Started).TotalMinutes, 1),
                ["measured"] = measured, ["method"] = method, ["route"] = route, ["locked"] = x.Locked, ["locked_try"] = x.LockedTry ? true : (object)null, ["shader_heap"] = x.ShaderHeap, ["refused_at_start"] = x.LeftOut.Count > 0 ? x.LeftOut.ToArray() : null, ["motion_blur"] = x.Blur, ["motion_blur_confirmed"] = x.Blur == null ? null : (object)x.BlurSeen,
                ["measurement"] = x.Measurement?.Describe(), ["save_fingerprint"] = x.Save, ["build_fingerprint"] = BuildPrint.Of(x.Exe), ["game_file"] = game, ["game_file_changed_since"] = other,
                ["build_rules"] = x.Rules?.Told(),   // (what the rules for this build changed in this run: BuildRules.cs)
                ["frames"] = stats,
                // (how many cars and people a flight had in view: SceneLog; a trial's own files: Trial)
                ["scene"] = !flown ? null : SceneLog.Counts(routeLog), ["trial"] = Trial.Report(label, x.Lines),
                // (a flight's own numbers from the route benchmark, beside PresentMon's: a cross-check)
                ["route_bench"] = flightPm ? result?.Stats() : null,
                ["places"] = places,
                ["launcher"] = x.LaunchFrom ?? "", ["launcher_arguments"] = x.LaunchArgs ?? "",
                ["launcher_settings"] = x.LaunchLines, ["extra_settings"] = settings,
                // (COMMUNITY=1: a Community test, shared on its own; BOARD_WHY: why its changed settings were changed, for the board;
                //  uncapped: the no-cap lines the runner put over the launcher's, as every timed benchmark gets them)
                ["community"] = U.Key(x.Lines, "COMMUNITY") == "1", ["board_why"] = U.Key(x.Lines, "BOARD_WHY"),
                ["uncapped"] = U.Lines(Lab.R(label + "-uncapped.txt")).Where(l => l.Trim() != "").ToArray(),
                // (the build pack's settings for every test, put over its launcher's: nativ64's adaptive resolution off, its pad off)
                ["pack_settings"] = U.Lines(Lab.R(label + "-pack-settings.txt")).Where(l => l.Trim() != "").ToArray(),
                ["background"] = x.Background ?? "", ["pc"] = Os.Pc.Hardware(),
                // (was the game the window in front while timed: the Test Lab gives the keyboard back to the person, and some
                //  builds slow down in the background. RunQuality.Focus refuses a run that was also held at a rate not asked for)
                ["shown_on"] = x.ShownOn, ["covered_s"] = x.CoveredS is double cov ? (object)Math.Round(cov) : null,
                ["game_in_front"] = x.TimedSeenS > 0 ? new Dictionary<string, object> { ["seconds"] = Math.Round(x.InFrontS ?? 0), ["of_seconds"] = Math.Round(x.TimedSeenS.Value), ["pct"] = Math.Round(100 * (x.InFrontS ?? 0) / x.TimedSeenS.Value) } : null,
                // (the card this game drew on, read while it ran: on a PC with two cards, the one its numbers are of)
                ["gpu_card"] = U.Lines(Lab.R(label + "-gpu-card.txt")).Select(l => l.Split(new[] { '=' }, 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => (object)p[1]),
                // (the capture tools it used decide its leaderboard: "" = none, the plain boards)
                ["tool_set"] = x.ToolSet ?? "", ["leaderboard"] = RunTools.Shown(x.ToolSet), ["tools"] = ToolsOf(x.ToolLines), ["captures"] = Captures(label)
            };
            U.Write(Path.Combine(dir, "run.json"), Json.Write(run));
            Action<string, string> cp = (s, n) =>
            {
                if (File.Exists(In(s)) && new FileInfo(In(s)).Length > 0) File.Copy(In(s), Path.Combine(dir, n), true);
            };
            if (route == "" || flightPm) cp("-presentmon.csv", "frametimes.csv");
            if (route != "") cp("-route.txt", "route.txt");
            cp("-video.txt", RunVideo.Note);
            cp("-gpu-crash.txt", "gpu-crash.txt"); cp("-telemetry.csv", "pc-activity.csv"); cp("-threads.csv", "game-threads.csv"); cp("-threads-by-second.csv", "game-threads-by-second.csv"); cp("-nvidia.csv", "nvidia.csv"); cp("-gpu.csv", "gpu.csv"); cp("-memory.csv", "memory.csv"); cp("-from-start.csv", "memory-from-start.csv"); cp("-start-threads.csv", "start-threads.csv"); cp("-shader-files.csv", "shader-files.csv"); cp("-thread-waits.csv", "thread-waits.csv"); cp("-crash.txt", "crash.txt"); cp("-after-cpu.txt", "after-cpu.txt"); cp("-after-threads.txt", "after-threads.txt"); cp("-state.csv", "states.csv");
            if (route == "" || flightPm)
                try { Frames.WriteDetail(In("-presentmon.csv"), In("-telemetry.csv"), Data.CardCsv(label), dir, Json.L(run, "places")); } catch (Exception e) { U.Write(Path.Combine(dir, "frames-error.txt"), "frame detail: " + e); }
            cp("-build.txt", "build-log.txt");
            if (File.Exists(In("-tracy.md")))
            {
                cp("-tracy.md", "tracy.md");
                foreach (var t in new[] { "zones", "self", "gpu", "plots", "messages" }) cp($"-tracy-{t}.csv", $"tracy-{t}.csv");
                U.Write(Path.Combine(dir, "tracy-capture-location.txt"), "Tracy capture: " + In(".tracy"));
            }
            foreach (var sh in Directory.GetFiles(Lab.Results, label + "-*.jpg").Where(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), "^" + System.Text.RegularExpressions.Regex.Escape(label) + @"-(deck|shot-|burst-)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))   // (not another run whose name starts with this one)
            {
                var name = Path.GetFileName(sh);
                var m = Regex.Match(name, @"-shot-t(\d+)\.jpg$");
                if (m.Success && int.TryParse(x.ExternalAt, out var ea) && int.Parse(m.Groups[1].Value) < ea) continue;
                if (name.EndsWith("-shot-busy.jpg")) continue;
                var n = name.Substring(label.Length + 1);
                n = Regex.Replace(n, "^shot-t0*(\\d+)", "at-$1s"); n = Regex.Replace(n, "^shot-end", "end"); n = Regex.Replace(n, "^burst-", "end-burst-"); n = Regex.Replace(n, "^shot-world", "in-world");
                File.Copy(sh, Path.Combine(dir, "screenshot-" + n), true);
            }
            try { PartPictures.Copy(label, dir, folder); } catch (Exception e) { Diagnostics.Log("part pictures", e, label); }
            after.Add(() => { try { PartPictures.Copied(label, folder); } catch (Exception e) { Diagnostics.Log("part pictures", e, label); } });
            var warn = new List<string>();
            string shaderReplaceInfo = null;
            bool nvProfileDenied = false;
            var routeZones = new List<string>();
            if (File.Exists(In("-ztrx.err")) || File.Exists(In("-ztrx.log")))
            {
                var log = Ansi.Replace(U.Read(In("-ztrx.err")), "") + "\r\n" + Ansi.Replace(U.Read(In("-ztrx.log")), "");
                File.WriteAllText(Path.Combine(dir, "game-log.txt"), log);
                var lines = log.Replace("\r\n", "\n").Split('\n');
                foreach (var l in lines)
                {
                    if (shaderReplaceInfo == null && l.Contains("shader replacements: folder read"))
                    {
                        var sm = Regex.Match(l, @"usable=(\d+).*?refused=(\d+)");
                        if (sm.Success) shaderReplaceInfo = $"{sm.Groups[1].Value} usable, {sm.Groups[2].Value} refused";
                    }
                    if (!nvProfileDenied && HeapNote.Missing(l, x.ShaderHeap != null)) nvProfileDenied = true;
                    if (l.Contains("bench route:") && !l.Contains("bench route: places ")) routeZones.Add(Regex.Replace(l, @"^\S+Z\s+\w+\s+\S+:\s*", "").Trim());
                }
                warn = lines.Where(l => Regex.IsMatch(l, @"\b(WARN|ERROR)\b|panicked|unhandled exception|^Error:|refusing"))
                    .Select(l => { var t = Regex.Replace(l, @"^\S+Z\s+", ""); t = Regex.Replace(t, "0x[0-9a-fA-F]+", "0x.."); t = Regex.Replace(t, @"\b[0-9a-f]{6,}\b", ".."); t = Regex.Replace(t, @"\b\d+\b", "#").Trim(); return t.Length > 240 ? t.Substring(0, 240) + " ..." : t; })
                    .GroupBy(t => t).OrderByDescending(g => g.Count()).Take(60).Select(g => string.Format("{0,6}x  {1}", g.Count(), g.Key)).ToList();
                U.Write(Path.Combine(dir, "game-warnings.txt"), string.Join("\r\n", warn) + "\r\n");
            }
            // what it asked for against what the game's log shows (settings-check.json; the bug report reads it)
            var check = SettingsCheck.Save(dir, SettingsCheck.AsGiven(U.Lines(In("-switches.txt")), U.Lines(In("-uncapped.txt")), U.Lines(In("-pack-settings.txt"))), Path.Combine(dir, "game-log.txt"), label);
            foreach (var f in Noticed.OfRun(dir, label, SettingsCheck.AsGiven(U.Lines(In("-switches.txt")), U.Lines(In("-uncapped.txt")), U.Lines(In("-pack-settings.txt"))), check, AllRuns(Path.Combine(Lab.Export, b)).Where(r => Json.S(r, "label") != label && string.CompareOrdinal(Json.S(r, "started"), x.Started.ToString("s")) < 0).OrderByDescending(r => Json.S(r, "started"), StringComparer.Ordinal))) if (f.Sure) Runner.Event($"{label}: {f.Words} ({f.Proof})");
            if (BuildProgram.WasLeftOut(run, dir)) { run["path_tracing"] = BuildProgram.LeftOut; U.Write(Path.Combine(dir, "run.json"), Json.Write(run)); Runner.Event($"{label}: the build left path tracing out, though the test asked for it"); }
            // (is it a result at all: RunValid, the same rule every reader of saved runs uses)
            if ((bool)run["counted"] && RunValid.Reason(run, dir) is string invalid)
            {
                run["counted"] = false; run["integrity_issue"] = invalid; run["fail_code"] = FailCode.Of(null, "done", invalid)?.Code; U.Write(Path.Combine(dir, "run.json"), Json.Write(run));
                U.Log(Lab.R("rejected-runs.txt"), $"{DateTime.Now:s} {label}: {invalid}"); Runner.Event($"{label}: not counted: {invalid}");
            }
            if (!Trial.Is(x.Lines))   // (a trial's faults are its own, nobody else's to hear of)
                after.Add(() =>
                {
                    BugReport.FromCheck(check, b, x.Exe); BugReport.FromCrash(Path.Combine(folder, "crash.txt"), b, x.Exe, BugReport.AskedOf(label), Path.Combine(folder, "game-log.txt"));   // (only when the person turned bug reports on)
                    Stats.FromRun(folder, label, U.BuildName(x.Tree) ?? b, x.Rejection);   // (only when the person turned anonymous stats on)
                    if (rn != "warm") Community.FromRun(folder, label);   // (only a fair Community test, and only once the person said yes to sharing)
                });
            if (routeZones.Count == 0 && File.Exists(In("-route.txt")))
            {
                foreach (var l in U.Lines(In("-route.txt")))
                    if (l.Contains("bench route:") && !l.Contains("bench route: places ")) routeZones.Add(l.Trim());
            }
            // Where its captures are, for the Analysis window's buttons (Windows Performance Analyzer or Hotspot, Radeon GPU Profiler).
            var caps = Captures(label);
            if (caps.Count > 0) U.Write(Path.Combine(dir, "captures.txt"), string.Join("\r\n", caps.Select(k => k.Key + ": " + k.Value)) + "\r\n");
            var md = new List<string> { $"# {b}, {rn}", "", "- Result: " + status, "- Got as far as: " + (x.Stage ?? ""), "- Memory (whole run, memory.csv): " + (x.Memory ?? ""), $"- Counted: {((bool)run["counted"] ? "yes" : "no")} ({run["kind"]})", "- Console: " + mode,
                "- Source: " + src, "- Commit: " + commit, $"- Started: {run["started"]}, {run["minutes"]} min in all", "- Measured: " + run["measured"] };
            if (shaderReplaceInfo != null) md.Add("- Shader replacements: " + shaderReplaceInfo);
            if (x.ShaderHeap != null) md.Add("- NVIDIA shader heap: " + x.ShaderHeap);
            if (nvProfileDenied) md.Add("- NVIDIA profile warning: " + HeapNote.MissingNote);
            md.Add("- Leaderboard: " + RunTools.Shown(x.ToolSet) + " (the capture tools it used)");
            if (x.ToolLines.Length > 0) md.Add("- Tools: " + string.Join("; ", x.ToolLines.Where(l => !l.StartsWith("set=")).Select(l => Regex.Replace(l, "^([^=]+)=", "$1: "))));
            foreach (var c in caps) md.Add($"- {CaptureName(c.Key, Convert.ToString(c.Value))}: {c.Value}");
            var preset = Json.S(run, "benchmark_preset");
            if (!string.IsNullOrEmpty(preset)) md.Add("- Benchmark preset: " + preset);
            if (stats != null) { md.AddRange(new[] { "", "## Frames", "", "| | |", "|---|---|" }); foreach (var k in stats) md.Add($"| {k.Key} | {Convert.ToString(k.Value, U.Inv)} |"); }
            if (routeZones.Count > 0) { md.AddRange(new[] { "", "## Route benchmark zones", "", "```" }); md.AddRange(routeZones.Take(40)); md.Add("```"); }
            md.AddRange(new[] { "", "## How it was started", "", "- Launcher: " + run["launcher"], "- Arguments: " + run["launcher_arguments"], "- Settings: " + string.Join(" ", x.LaunchLines.Concat(settings)) });
            if (route == "" || flightPm) md.AddRange(new[] { "", "Frame times in detail (every number of the frame timer, second by second, every stutter, what the PC was doing): frames.md, with the charts frametimes.png and pc-activity.png. The PC once a second (CPU overall and each logical CPU, clock, the game's CPU, memory, handles, disk reads and writes; graphics card use and memory; interrupts, context switches, page faults, disk load): pc-activity.csv." });
            try
            {
                var th = U.Csv(In("-threads.csv")).Take(10).ToList();
                if (th.Count > 0)
                {
                    md.AddRange(new[] { "", "## The game's busiest threads during the timing", "", "Each thread's share of one CPU core. A thread near 100% is working flat out: the frames wait for it. All threads: game-threads.csv; second by second: game-threads-by-second.csv.", "", "| thread | average % | highest % |", "|---|---|---|" });
                    foreach (var t in th) md.Add($"| {(t.Get("name") != "" ? t.Get("name") : "thread " + t.Get("thread_id"))} | {t.Get("average_pct_of_one_core")} | {t.Get("highest_pct")} |");
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (!string.IsNullOrEmpty(x.Background)) md.AddRange(new[] { "", "## Other programs using the CPU during the timing", "", x.Background });
            if (x.TimedSeenS > 0) md.AddRange(new[] { "", $"The game was the window in front for {Math.Round(x.InFrontS ?? 0)} of {Math.Round(x.TimedSeenS.Value)} s of the timing (the Test Lab gives the keyboard back to the person; the game stays on top)." });
            if (warn.Count > 0) { md.AddRange(new[] { "", "## Game warnings and errors (most frequent first, full list in game-warnings.txt)", "", "```" }); md.AddRange(warn.Take(15)); md.Add("```"); }
            U.Write(Path.Combine(dir, "run.md"), string.Join("\r\n", md) + "\r\n");
            var bmd = new List<string> { "# " + b, "", "- Source: " + src, "- Commit: " + commit, $"- Started by: {run["launcher"]} {run["launcher_arguments"]}", "", "## Settings its launcher gives the game", "" };
            bmd.AddRange(x.LaunchLines.Select(l => "- " + l));
            Analysis.Write(dir);
            // (read by a strict reader: the Lab's own takes a file that was cut off)
            try { using (System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "analysis.json")))) { } }
            catch (System.Text.Json.JsonException e) { throw new InvalidDataException("Incomplete analysis for " + label, e); }
            return bmd;
        }

        static void WriteBuildReport(string bdir, List<string> bmd)
        {
            // Every run of this build, oldest first: what was different, how far it got, what it gave.
            try
            {
                var mine = new List<object>();
                foreach (var rd in Directory.GetDirectories(bdir)) { var jf = Path.Combine(rd, "run.json"); if (File.Exists(jf)) { if (RunValid.Read(rd) is Dictionary<string, object> o) mine.Add(o); } }
                bmd.AddRange(new[] { "", "## Run log", "", "| Run | Started | Extra settings | Got as far as | Median fps | Average fps | 1% low | Counted | Memory | Result |", "|---|---|---|---|---|---|---|---|---|---|" });
                foreach (var o in mine.OrderBy(o => Json.S(o, "started")))
                {
                    var fr = Json.At(o, "frames"); bool c = Json.B(o, "counted");
                    bmd.Add($"| {Json.S(o, "run")} | {Json.S(o, "started")} | {string.Join(" ", Json.L(o, "extra_settings").Select(v => Convert.ToString(v)))} | {Json.S(o, "reached")} | {(c ? Fn(Json.At(fr, "fps_median"), "0.0") : "")} | {(c ? Fn(Json.At(fr, "fps_average"), "0.0") : "")} | {(c ? Fn(Json.At(fr, "fps_1pct_low"), "0.0") : "")} | {(c ? "yes" : "no")} | {Json.S(o, "memory")} | {(Json.S(o, "result") ?? "").Replace("|", "/")} |");
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            RunExport.WriteIndex(Path.Combine(bdir, "build.md"), string.Join("\r\n", bmd) + "\r\n");
        }

        // How the build was compiled: what its Cargo files say for the release profile, and the program's size and date.
        static Dictionary<string, object> BuiltFacts(string tree, string exe)
        {
            var d = new Dictionary<string, object>();
            try
            {
                if (File.Exists(exe)) { var fi = new FileInfo(exe); d["program_mb"] = Math.Round(fi.Length / 1048576.0, 1); d["program_built"] = fi.LastWriteTime.ToString("s"); if (File.Exists(exe + ".features.txt")) d["features"] = U.Read(exe + ".features.txt").Trim(); }
                var ct = Path.Combine(tree ?? "", "Cargo.toml");
                if (File.Exists(ct)) { var m = Regex.Match(U.Read(ct), @"\[profile\.release\]([^\[]*)"); d["release_profile"] = m.Success && Regex.IsMatch(m.Groups[1].Value, @"(?m)^\s*[\w-]+\s*=") ? string.Join("; ", m.Groups[1].Value.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => Regex.IsMatch(l, @"^[\w-]+\s*=")).Select(l => Regex.Replace(l, @"\s+#.*$", ""))) : "Cargo's defaults (opt-level 3, no LTO, 16 codegen units)"; }
                foreach (var cf in new[] { Path.Combine(".cargo", "config.toml"), Path.Combine(".cargo", "config") }) { var p = Path.Combine(tree ?? "", cf); if (File.Exists(p)) { var m = Regex.Match(U.Read(p), @"rustflags\s*=\s*(\[[^\]]*\]|""[^""]*"")"); if (m.Success) d["rustflags"] = Regex.Replace(m.Groups[1].Value, @"\s+", " "); } }
                var tc = Path.Combine(tree ?? "", "rust-toolchain.toml"); if (File.Exists(tc)) { var m = Regex.Match(U.Read(tc), @"channel\s*=\s*""([^""]+)"""); if (m.Success) d["rust_version"] = m.Groups[1].Value; }
            }
            catch (Exception e) { d["error"] = e.Message; }
            return d;
        }

        static string Fn(object o, string fmt) => o == null ? "" : U.TryD(Convert.ToString(o, U.Inv), out var d) ? d.ToString(fmt, U.Inv) : "";
        // A build's number from its runs, as the leaderboard takes it (Data.OfRuns); null: no run has it.
        internal static double? OfRuns(IEnumerable<object> xs) { var a = xs.Select(o => o == null ? (double?)null : U.TryD(Convert.ToString(o, U.Inv), out var d) ? d : (double?)null).Where(v => v != null).Select(v => v.Value).ToArray(); return a.Length > 0 ? Data.OfRuns(a) : (double?)null; }

        public static List<object> AllRuns(string buildFolder = null)
        {
            var runs = new List<object>();
            if (!Directory.Exists(Lab.Export)) return runs;
            foreach (var bd in buildFolder == null ? Directory.GetDirectories(Lab.Export) : new[] { buildFolder }.Where(Directory.Exists).ToArray())
                foreach (var rd in Directory.GetDirectories(bd))
                {
                    if (RunValid.Read(rd) is Dictionary<string, object> o) runs.Add(o);
                }
            return runs.OrderBy(r => Json.S(r, "started")).ToList();
        }

        // A run's set of capture tools (its leaderboard): run.json's tool_set, or for older runs, from their files.
        static string SetOf(object r) { var t = Json.At(r, "tool_set"); return t != null ? Convert.ToString(t) : RunTools.Of(Json.S(r, "label")); }

        // Report.md and results.csv, from every run's run.json.
        public static void WriteLabReport()
        {
            var runs = AllRuns();
            var cols = new[] { "build", "run", "console", "counted", "started", "fps_median", "fps_average", "fps_1pct_low", "fps_01pct_low", "frametime_p99_ms", "frametime_max_ms", "stutters", "cpu_busy_ms", "cpu_total_ms", "update_ms", "gpu_busy_ms", "limited_by", "commit", "source", "gpu_driver", "result", "tool_set", "method", "route", "workload", "hitches", "fps_slowest_1pct", "frames_over_100ms" };
            var csv = new List<string> { string.Join(",", cols.Select(c => "\"" + c + "\"")) };
            foreach (var r in runs)
            {
                var f = Json.At(r, "frames");
                var vals = new[] { Json.S(r, "build"), Json.S(r, "run"), Json.S(r, "console"), Json.B(r, "counted") ? "True" : "False", Json.S(r, "started"),
                    Json.S(f, "fps_median"), Json.S(f, "fps_average"), Json.S(f, "fps_1pct_low"), Json.S(f, "fps_01pct_low"), Json.S(f, "frametime_p99_ms"), Json.S(f, "frametime_max_ms"), Json.S(f, "stutters"),
                    Json.S(f, "cpu_busy_ms_median"), Json.S(f, "cpu_total_ms"), Json.S(f, "update_ms"), Json.S(f, "gpu_busy_ms_median"), Frames.LimitOf(f), Json.S(r, "commit"), Json.S(r, "source"), Json.S(Json.At(r, "pc"), "gpu_driver"), Json.S(r, "result"), SetOf(r), Json.S(r, "method"), Json.S(r, "route"), Json.S(Json.At(r, "measurement"), "key"), Json.S(f, "hitches"), Json.S(f, "fps_slowest_1pct"), Json.S(f, "frames_over_100ms") };
                csv.Add(string.Join(",", vals.Select(v => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"")));
            }
            RunExport.WriteIndex(Path.Combine(Lab.Export, "results.csv"), string.Join("\r\n", csv) + "\r\n");
            var hw = Os.Pc.Hardware();
            var md = new List<string> { "# Leonida Test Lab report", "", $"Made {DateTime.Now:yyyy-MM-dd HH:mm} by Test Lab {Version}. Everything here comes from the files in this Results folder.", "", "## This PC", "" };
            foreach (var k in hw) md.Add($"- {k.Key}: {Convert.ToString(k.Value, U.Inv)}");
            md.AddRange(new[] { "", "## How runs are measured", "",
                "RouteBench measures script ticks during the camera flight. Its 1% low is that of the slowest frame of the fastest 99%, as everywhere. Routes appear in individual results only.",
                "A benchmark starts the build the way its own launcher does (same settings, arguments and folder), from the same benchmark save,",
                "skips the intro and presses Enter through the start screens itself, then times the frames with " + (Os.Name == "Linux" ? "the Test Lab's own frame timer from" : "Intel PresentMon from"),
                (Os.Name == "Linux" ? "inside the game (it draws nothing)" : "outside the game") + ", in five parts: a flight, the same at night, a slow turn on the deck of Jason's house (44 seconds), a road and the coast. Each number is the average of the parts. A test of the deck alone starts when the game is recognised to be on that spot (pictures are checked against reference pictures of it). The first run of a build is a warm-up (its shaders and pipelines get made) and is not counted. No controller",
                "reaches the game; a run is done again if a person's keyboard or mouse reached the game's window while it was timed (the pictures are not used for this: the camera turns). fps = median;",
                "1% low = fps at the 99th percentile frame time; stutters = frames over twice the usual frame just before them (see below).",
                "Alongside " + FrameTimer.Name + ", " + (Os.Name == "Linux" ? "the kernel's" : "Windows'") + " own counters record once a second what the PC does (CPU use, busiest CPU thread, CPU clock,",
                "graphics card 3D/copy/compute use, the game's video and system memory) and the graphics card the game drew on: its power, temperature, clocks, fan and throttling (nvidia-smi on NVIDIA cards; " + (Os.Name == "Linux" ? "the card's driver, through the kernel," : "AMD's display library or Intel's graphics control library, and Windows,") + " on others)",
                "where available.", "",
                "## What the numbers mean", "",
                "- Median fps: the fps of the middle frame of the timed seconds. It is what the leaderboards, the community board and every comparison use, for deck tests and camera flights alike. Average fps: all frames over all seconds, a little lower, as slow frames weigh more in it. Compare a median only with a median. 1% low and 0.1% low: the fps of the slowest 1% and 0.1% of frames (how bad the dips are). The 0.1% low is a dash when a run has under 1,000 frames: it would be one single frame.",
                "- Frame time: milliseconds per frame (33.3 ms = 30 fps). p99: 99% of frames were faster than this.",
                "- Stutters: frames that took over twice the usual frame just before them (the middle one of the last 60) and 8 ms or more over it; slow frames right behind each other are one stutter. Older runs, made before the Test Lab counted this way, show the frames over twice the whole run's median instead.",
                "- Slowest 1% average: the fps of the slowest 1% of frames taken together. A rare long freeze pulls it down; the 1% low can miss it.",
                "- CPU busy: CPU time on each frame. GPU busy: graphics card time on each frame. Whichever is larger is what holds the fps back ('Limited by').",
                "- GPU wait: the graphics card idle during a frame, waiting for the CPU (large = CPU-bound).",
                "- Display latency: from the start of a frame until it is on screen. Animation error: how uneven motion looks (0 = perfectly even).",
                "- Each run's frames.md has every number " + FrameTimer.Name + " gives with what it means, a second-by-second table, every stutter and the PC's activity.", "",
                "## Builds", "", "One table per set of capture tools the runs used (each has its own leaderboard: captures cost frames, so only like is compared with like)." });
            var comparable = runs.Where(r => Json.B(r, "counted") && !SetOf(r).Contains(RunTools.GenFrames) && Json.At(r, "frames") != null && Json.S(r, "method") != "RouteBench" && string.IsNullOrEmpty(Json.S(r, "route"))).ToList();
            foreach (var group in comparable.GroupBy(r => new { Tools = SetOf(r), Title = Json.S(r, "method") == "Window title", Key = Json.S(Json.At(r, "measurement"), "key") ??
                (Json.At(r, "measurement") == null ? "legacy" : "unknown/" + Json.S(r, "label")) }).OrderBy(g => g.Key.Tools))
            {
                var ts = group.Key.Tools;
                var example = Json.At(group.First(), "measurement");
                var workload = example == null ? "legacy timing" : Json.S(example, "trigger") + " / " + Json.S(example, "requested_seconds") + " s";
                var script = Json.S(example, "input_sha256") ?? "";
                if (group.Key.Title) workload += " / timed from the window's title"; if (script.Length > 0) workload += " / input " + script.Substring(0, Math.Min(10, script.Length));
                md.AddRange(new[] { "", "### " + RunTools.Shown(ts) + " / " + workload, "", "| Build | Console | Counted runs | Median fps | Average fps | 1% low | 0.1% low | p99 frame ms | stutters/run | CPU busy ms | GPU busy ms | Limited by | Commit |",
                    "|---|---|---|---|---|---|---|---|---|---|---|---|---|" });
                foreach (var g in group.GroupBy(r => Json.S(r, "build") + "|" + Json.S(r, "console") + "|" + RulesHere.PrintOf(r)))
                {
                    var rs = g.ToList(); var f = rs.Select(r => Json.At(r, "frames")).ToList();
                    Func<string, string, string> m = (k, fmt) => { var v = OfRuns(f.Select(x => Json.At(x, k))); return v == null ? "" : v.Value.ToString(fmt, U.Inv); };
                    var lim = f.Select(x => Frames.LimitOf(x)).Where(x => !string.IsNullOrEmpty(x)).GroupBy(x => x).OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault() ?? "";
                    var c0 = (Json.S(rs[rs.Count - 1], "commit") ?? "").Split(' ')[0];
                    md.Add($"| {Json.S(rs[0], "build")}{(RulesHere.PrintOf(rs[0]) == "" ? "" : $" (build rules {Json.S(Json.At(rs[0], "build_rules"), "number")})")} | {Json.S(rs[0], "console")} | {rs.Count} | {m("fps_median", "0.0")} | {m("fps_average", "0.0")} | {m("fps_1pct_low", "0.0")} | {(m("fps_01pct_low", "0.0") is { Length: > 0 } low01 ? low01 : "–")} | {m("frametime_p99_ms", "0.0")} | {Fn(OfRuns(f.Select(x => (object)Frames.Stutters(x))), "0.0")} | {m("cpu_busy_ms_median", "0.00")} | {m("gpu_busy_ms_median", "0.00")} | {lim} | {c0.Substring(0, Math.Min(10, c0.Length))} |");
                }
            }
            md.AddRange(new[] { "", "## Every run", "", "| Build | Run | Console | Capture tools | Started | Median fps | Average fps | 1% low | p99 ms | stutters | Counted | Got as far as | Result |", "|---|---|---|---|---|---|---|---|---|---|---|---|---|" });
            foreach (var r in runs)
            {
                var f = Json.At(r, "frames");
                md.Add($"| {Json.S(r, "build")} | {Json.S(r, "run")} | {Json.S(r, "console")} | {(SetOf(r) == "" ? "none" : SetOf(r))} | {Json.S(r, "started")} | {Fn(Json.At(f, "fps_median"), "0.0")} | {Fn(Json.At(f, "fps_average"), "0.0")} | {Fn(Json.At(f, "fps_1pct_low"), "0.0")} | {Fn(Json.At(f, "frametime_p99_ms"), "0.0")} | {Fn(Frames.Stutters(f), "0")} | {(Json.B(r, "counted") ? "yes" : "no")} | {Json.S(r, "reached")} | {(Json.S(r, "result") ?? "").Replace("|", "/")} |");
            }
            md.AddRange(new[] { "", "## Builds: where they came from and how they are started", "" });
            foreach (var g in runs.GroupBy(r => Json.S(r, "build")))
            {
                var r = g.Last();
                var set = Json.L(r, "launcher_settings").Concat(Json.L(r, "extra_settings")).Select(o => Convert.ToString(o));
                md.AddRange(new[] { "### " + Json.S(r, "build"), "", "- Source: " + Json.S(r, "source"), "- Commit: " + Json.S(r, "commit"), $"- Launcher: {Json.S(r, "launcher")} {Json.S(r, "launcher_arguments")}", "- Settings: " + string.Join(" ", set), "" });
            }
            var bad = runs.Where(r => Json.S(r, "run") is not ("warm" or "video") && !Json.B(r, "counted")).ToList();
            if (bad.Count > 0)
            {
                md.AddRange(new[] { "## Problems", "" });
                foreach (var r in bad)
                {
                    md.Add($"### {Json.S(r, "build")} {Json.S(r, "run")}: {Json.S(r, "result")}"); md.Add(""); if (!string.IsNullOrEmpty(Json.S(r, "integrity_issue"))) { md.Add("Not counted: " + Json.S(r, "integrity_issue")); md.Add(""); }
                    var wf = Path.Combine(Lab.Export, Json.S(r, "build"), Json.S(r, "run"), "game-warnings.txt");
                    if (File.Exists(wf)) { md.Add("```"); md.AddRange(U.Lines(wf).Take(12)); md.Add("```"); md.Add(""); }
                }
            }
            md.AddRange(new[] { "", $"Per run: {Words.Folder(Path.GetFileName(Lab.Export) + "\\<build>\\<run>\\")} (run.md, run.json, frames.md, frametimes.png, pc-activity.png, frametimes.csv, pc-activity.csv, screenshots, game-log.txt, game-warnings.txt)." });
            RunExport.WriteIndex(Path.Combine(Lab.Export, "Report.md"), string.Join("\r\n", md) + "\r\n");
        }
    }
}
