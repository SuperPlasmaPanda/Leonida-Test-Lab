// Results that people and AI tools can read (made again from the runs' own files after every run):
//   Results\Report.md   this PC, how runs are measured, every build and run, problems
//   Results\results.csv one line per run
//   Results\<build>\build.md, Results\<build>\<run>\ run.md, run.json, frames.md, charts, frametimes.csv,
//                       screenshots, game-log.txt, game-warnings.txt, build-log.txt, tracy.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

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
        public string LaunchFrom, LaunchArgs; public string[] LaunchLines = new string[0];
        public string ToolSet = ""; public string[] ToolLines = new string[0];   // (RunTools: the run's capture tools and each tool's state)
        public double? InFrontS, TimedSeenS; public int ScreenHz;   // (the game's window in front while timed: seconds of the seconds looked at; the screen's refresh)
    }

    // RouteBench measures script ticks. Its low is based on the mean of the slowest
    // ticks, so keep these results out of PresentMon aggregates.
    internal sealed class RouteResult
    {
        internal int Zones, Frames;
        internal string Summary() => FormattableString.Invariant($"bench route: finished: {Zones} zones, {Frames} frames in {Seconds:0.0} s, {Average:0.0} fps average, 1% low {Low:0.0} fps, worst frame {Worst:0} ms, median {Median:0.0} ms, 99th percentile {P99:0.0} ms");
        internal double Seconds, Average, Low, Worst, Median, P99;
        internal static RouteResult Parse(string line)
        {
            if (line == null || !line.Contains("bench route:")) return null;
            var match = line.Contains("bench route: result-v1|")
                ? Regex.Match(line, @"bench route: result-v1\|(\d+)\|(\d+)\|([\d.]+)\|([\d.]+)\|([\d.]+)\|([\d.]+)\|([\d.]+)\|([\d.]+)\|end\b")
                : Regex.Match(line.Replace(';', ','), @"bench route: finished: (\d+) zones?, (\d+) frames in ([\d.]+) s, ([\d.]+) fps average, 1% low ([\d.]+) fps, worst frame ([\d.]+) ms, median ([\d.]+) ms, 99th percentile ([\d.]+) ms\b");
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

        internal Dictionary<string, object> Stats() => new Dictionary<string, object>
        {
            ["frames"] = Frames, ["seconds"] = Seconds, ["fps_average"] = Average,
            ["fps_median"] = Math.Round(1000 / Median, 2), ["fps_1pct_low"] = Low,
            ["frametime_max_ms"] = Worst, ["frametime_median_ms"] = Median, ["frametime_p99_ms"] = P99
        };
    }

    public static class Report
    {
        public const string Version = "2.0.12";
        // Where updates are looked for (owner/name on GitHub).
        public const string Repo = "SuperPlasmaPanda/Leonida-Test-Lab";
        static readonly Regex Ansi = new Regex("\u001b\\[[0-9;]*m");

        static string Wmi(string cls, string prop, string ns = null, string where = null)
        {
            try
            {
                using (var s = new ManagementObjectSearcher(ns ?? "root\\cimv2", $"SELECT {prop} FROM {cls}" + (where != null ? " WHERE " + where : "")))
                    foreach (ManagementObject o in s.Get()) return Convert.ToString(o[prop])?.Trim();
            }
            catch { }
            return null;
        }
        static List<ManagementObject> WmiAll(string cls, string ns = null, string where = null)
        {
            var l = new List<ManagementObject>();
            try { using (var s = new ManagementObjectSearcher(ns ?? "root\\cimv2", "SELECT * FROM " + cls + (where != null ? " WHERE " + where : ""))) foreach (ManagementObject o in s.Get()) l.Add(o); } catch { }
            return l;
        }

        static Dictionary<string, object> hwCache; static DateTime hwAt;
        // Every graphics card, the one with the most video memory first (the one the game uses): name, video memory GB, driver.
        public static List<Tuple<string, double, string, ManagementObject>> Gpus()
        {
            var vr = new Dictionary<string, double>();
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    foreach (var sk in k.GetSubKeyNames()) { try { using (var s = k.OpenSubKey(sk)) { var d = s?.GetValue("DriverDesc") as string; var m = Gpu.Bytes(s?.GetValue("HardwareInformation.qwMemorySize")) ?? Gpu.Bytes(s?.GetValue("HardwareInformation.MemorySize")); if (d != null && m > 0) vr[d] = m.Value; } } catch { } }
            }
            catch { }
            return WmiAll("Win32_VideoController").Where(g => !Regex.IsMatch(Convert.ToString(g["Name"]), "Basic|Virtual|Parsec|Remote|Meta"))
                .Select(g => { var n = Convert.ToString(g["Name"]); return Tuple.Create(n, (vr.TryGetValue(n, out var v) ? v : Convert.ToDouble(g["AdapterRAM"] ?? 0)) / (1L << 30), Convert.ToString(g["DriverVersion"]), g); })
                .OrderByDescending(t => t.Item2).ToList();
        }
        // This PC: everything that changes a benchmark. Read only.
        public static Dictionary<string, object> Hardware()
        {
            if (hwCache != null && (DateTime.Now - hwAt).TotalMinutes < 10) return hwCache;
            var h = new Dictionary<string, object>();
            try
            {
                var cpu = WmiAll("Win32_Processor").FirstOrDefault();
                if (cpu != null) { h["cpu"] = Convert.ToString(cpu["Name"]).Trim(); h["cpu_cores"] = cpu["NumberOfCores"]; h["cpu_threads"] = cpu["NumberOfLogicalProcessors"]; h["cpu_max_mhz"] = cpu["MaxClockSpeed"]; }
                // (the card games draw on first: the one the last run drew on, else the one with the most memory; Gpu.Main)
                var gl = Gpus(); Card main = null; try { main = Gpu.Main(); } catch { }
                var mi = main == null ? -1 : gl.FindIndex(x => string.Equals(Convert.ToString(x.Item4["PNPDeviceID"]), main.Pnp, StringComparison.OrdinalIgnoreCase));
                if (mi > 0) { var x0 = gl[mi]; gl.RemoveAt(mi); gl.Insert(0, x0); }
                var g0 = gl.Count > 0 ? gl[0].Item4 : null;
                if (main != null) { h["gpu_maker"] = main.Vendor; h["gpu_driver_maker"] = main.DriverShown; }
                if (g0 != null)
                {
                    string gn = Convert.ToString(g0["Name"]);
                    h["gpu"] = gn; h["gpu_driver"] = g0["DriverVersion"];
                    { var dd = Convert.ToString(g0["DriverDate"]); if (dd.Length >= 8) h["gpu_driver_date"] = $"{dd.Substring(0, 4)}-{dd.Substring(4, 2)}-{dd.Substring(6, 2)}"; }
                    h["gpu_vram_gb"] = gl[0].Item2 > 0 ? (object)Math.Round(gl[0].Item2) : null;
                    if (gl.Count > 1) h["other_gpus"] = string.Join(", ", gl.Skip(1).Select(x => x.Item1));
                    h["display"] = $"{g0["CurrentHorizontalResolution"]}x{g0["CurrentVerticalResolution"]} at {g0["CurrentRefreshRate"]} Hz";
                }
                var mem = WmiAll("Win32_PhysicalMemory");
                h["ram_gb"] = Math.Round(mem.Sum(m => Convert.ToDouble(m["Capacity"] ?? 0)) / (1L << 30));
                h["ram_sticks"] = mem.Count;
                h["ram_mts"] = mem.Select(m => Convert.ToInt32(m["ConfiguredClockSpeed"] ?? 0)).DefaultIfEmpty(0).Max();
                // (the full build number changes with every Windows update: a result that moved can be traced to one)
                var ubr = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", null);
                h["windows"] = $"{Wmi("Win32_OperatingSystem", "Caption")} (build {Wmi("Win32_OperatingSystem", "BuildNumber")}{(ubr != null ? "." + ubr : "")})";
                try { var fix = WmiAll("Win32_QuickFixEngineering").Select(q => new { id = Convert.ToString(q["HotFixID"]), on = DateTime.TryParse(Convert.ToString(q["InstalledOn"]), U.Inv, System.Globalization.DateTimeStyles.None, out var d) ? d : DateTime.MinValue }).OrderByDescending(q => q.on).FirstOrDefault(); if (fix != null && fix.on > DateTime.MinValue) h["windows_last_update"] = $"{fix.id} on {fix.on:yyyy-MM-dd}"; } catch (Exception e) { h["windows_last_update"] = "not read: " + e.Message; }
                var hw = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null);
                h["gpu_scheduling"] = hw is int i1 ? (i1 == 2 ? "on" : i1 == 1 ? "off" : "default") : "default";
                var gm = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AutoGameModeEnabled", null);
                h["game_mode"] = gm is int i2 && i2 == 0 ? "off" : "on";
                var pp = U.Run("powercfg.exe", "/getactivescheme", null, 10000);
                var mm = Regex.Match(pp, @"\((.+)\)"); if (mm.Success) h["power_plan"] = mm.Groups[1].Value;
                try
                {
                    var drive = Path.GetPathRoot(Lab.GameDir).TrimEnd('\\', ':');
                    var ns = "root\\Microsoft\\Windows\\Storage";
                    var part = WmiAll("MSFT_Partition", ns, $"DriveLetter='{drive}'").FirstOrDefault();
                    var num = part != null ? Convert.ToString(part["DiskNumber"]) : null;
                    var disk = num != null ? WmiAll("MSFT_Disk", ns, $"Number={num}").FirstOrDefault() : null;
                    var pd = num != null ? WmiAll("MSFT_PhysicalDisk", ns, $"DeviceId='{num}'").FirstOrDefault() : null;
                    string media = pd == null ? "" : (Convert.ToInt32(pd["MediaType"] ?? 0) == 4 ? "SSD" : Convert.ToInt32(pd["MediaType"] ?? 0) == 3 ? "HDD" : "Unspecified");
                    int bt = disk != null ? Convert.ToInt32(disk["BusType"] ?? 0) : 0;
                    string bus = bt == 17 ? "NVMe" : bt == 11 ? "SATA" : bt == 7 ? "USB" : bt == 8 ? "RAID" : bt.ToString();
                    h["game_drive"] = $"{drive}: {disk?["FriendlyName"]} ({media}, {bus})";
                }
                catch { }
                h["motherboard"] = $"{Wmi("Win32_BaseBoard", "Manufacturer")} {Wmi("Win32_BaseBoard", "Product")}";
            }
            catch (Exception e) { h["error"] = e.Message; }
            hwCache = h; hwAt = DateTime.Now;
            return h;
        }

        public static string BuildName(string label) => Regex.Replace(label, "-(warm|r\\d+)$", "");
        public static string RunName(string label) { var m = Regex.Match(label, "-(warm|r\\d+)$"); return m.Success ? m.Groups[1].Value : "run"; }

        // A run's tools file as data: { "<tool id>": "on (why)" | "off (why)", "wpr_profiles": ... }.
        static Dictionary<string, object> ToolsOf(string[] lines)
        {
            var d = new Dictionary<string, object>();
            foreach (var l in lines ?? new string[0]) { var i = l.IndexOf('='); if (i > 0 && !l.StartsWith("set=")) d[l.Substring(0, i)] = l.Substring(i + 1); }
            return d;
        }
        // The capture files a run left in Results\Internal (kind -> path): wpr (.etl), pix (.wpix).
        internal static bool CaptureInterrupted(string label) =>
            File.Exists(Lab.R(label + "-captures-interrupted.txt")) ||
            U.First(Lab.R(label + "-status.txt")).StartsWith("done (skipped", StringComparison.OrdinalIgnoreCase);

        internal static bool HasPixCapture(string label, bool legacy = false)
        {
            var file = new FileInfo(Lab.R(label + ".wpix"));
            if (!file.Exists || file.Length == 0) return false;
            var marker = Lab.R(label + "-pix.done");
            return File.Exists(marker) ? U.First(marker) == "done" : legacy;
        }

        internal static bool PixProcessFinished(string label)
        {
            var state = U.First(Lab.R(label + "-pix.done"));
            return state != "" && state != "started";
        }

        public static Dictionary<string, object> Captures(string label)
        {
            var d = new Dictionary<string, object>();
            if (CaptureInterrupted(label)) return d;
            foreach (var k in new[] { Tuple.Create("wpr", "-wpr.etl"), Tuple.Create("pix", ".wpix"), Tuple.Create("rgp", ".rgp"), Tuple.Create("after_wpr", "-after-wpr.etl"), Tuple.Create("after_pix", "-after.wpix") })
            {
                string path = Lab.R(label + k.Item2);
                if (k.Item1 == "pix" || k.Item1 == "after_pix")
                {
                    if (HasPixCapture(k.Item1 == "pix" ? label : label + "-after", legacy: true)) d[k.Item1] = path;
                }
                else if (File.Exists(path)) d[k.Item1] = path;
            }
            return d;
        }
        public static string CaptureName(string kind) => kind == "wpr" ? "WPR trace (open in Windows Performance Analyzer)" : kind == "pix" ? "PIX timing capture" : kind == "rgp" ? "Radeon GPU Profiler capture of one frame (open in Radeon GPU Profiler)" : kind == "after_wpr" ? "WPR trace of the seconds after the timing (open in Windows Performance Analyzer)" : kind == "after_pix" ? "PIX timing capture of the seconds after the timing" : kind;

        internal static int TimedSeconds(string value) =>
            int.TryParse(value, out var seconds) ? Math.Max(10, Math.Min(180, seconds)) : 30;

        // One run's folder (after the run, from its files in Results\Internal).
        public static void ExportRun(RunFacts x)
        {
            string label = x.Label, b = BuildName(label), rn = RunName(label);
            if (string.IsNullOrWhiteSpace(b.Trim('.')) || Path.GetFileName(b) != b || b != b.TrimEnd(' ', '.'))
                throw new InvalidDataException("Invalid report folder for " + label);
            string bdir = Path.Combine(Lab.Export, b);
            List<string> bmd = null;
            if (x.Rejection != null) U.Log(Lab.R("rejected-runs.txt"), $"{DateTime.Now:s} {label}: {x.Rejection}");   // (one list of runs not counted, with the rule that refused each)
            RunExport.Replace(Path.Combine(bdir, rn), label, dir => bmd = WriteRun(x, dir));
            WriteBuildReport(bdir, bmd);
            WriteLabReport();
        }

        static List<string> WriteRun(RunFacts x, string dir)
        {
            string label = x.Label, b = BuildName(label), rn = RunName(label);
            Func<string, string> In = s => Lab.R(label + s);
            string status = x.Result ?? U.Read(In("-status.txt")).Trim(' ', '\r', '\n');
            bool counted = U.Lines(Lab.R("summary.csv")).Any(l => l.StartsWith(label + ","));
            var route = (U.Key(x.Lines, "ROUTE") ?? "").Trim();
            var result = route == "" ? null : RouteResult.Parse(status);
            var stats = x.Method != null ? x.FrameStats : route == "" ? Frames.Stats(In("-presentmon.csv")) : result?.Stats();
            bool title = status.Contains("timed from the game's window title");
            string method = x.Method ?? (route != "" ? "RouteBench" : title ? "Window title" : "PresentMon");
            string start = status.Contains("from the deck") ? "on the deck starting at " : "starting at ";
            // (a flight timed by PresentMon too: its frames are the capture cut to the route's zones, FlightTrim)
            bool flightPm = route != "" && File.Exists(In("-presentmon.csv")) && new FileInfo(In("-presentmon.csv")).Length > 0;
            string measured = route != ""
                ? result == null ? "RouteBench, no complete result" : flightPm ? $"PresentMon over the camera flight {route}, {U.F(result.Seconds, "0.#")} s (the route benchmark's own count: {result.Frames} script ticks)" : $"RouteBench, {route}, {U.F(result.Seconds, "0.#")} s ({result.Frames} script ticks)"
                : stats == null && !title ? "No complete timing"
                : $"{method}, {TimedSeconds(U.Key(x.Lines, "TIMED"))} s {start}{x.ExternalAt} s after the game started";
            var settings = x.Lines.Skip(1).Where(QueueCheck.GameSetting).ToArray();   // (a fork's own prefix too)
            string src = "", commit = "";
            var df = Path.Combine(x.Tree ?? "", "downloaded-from.txt");
            foreach (var l in U.Lines(df)) { if (l.StartsWith("link: ")) src = l.Substring(6); else if (l.StartsWith("commit: ")) commit = l.Substring(8); }
            if (src == "") src = x.Tree ?? "";
            string mode = (U.Key(x.Lines, "ARGS") ?? "").Contains("series-s") ? "Series S" : "Series X";   // (the run's own arguments, as Data.Info reads them: not a note that names a console)
            var run = new Dictionary<string, object>
            {
                ["test_lab_version"] = Version, ["build"] = b, ["run"] = rn, ["label"] = label,
                ["benchmark_preset"] = U.Key(x.Lines, "BENCHMARK_PRESET"),
                ["result_schema"] = x.Method == null ? null : (object)1,
                ["benchmark_build"] = U.BuildName(x.Tree) ?? b, ["why"] = U.Key(x.Lines, "WHY") ?? "",
                ["kind"] = rn == "warm" ? "warm-up (shaders made; not counted)" : "measured",
                ["integrity_issue"] = x.Rejection, ["counted"] = x.Eligible ?? (x.Rejection == null && counted && rn != "warm" && !File.Exists(FrameGen.Marker(label)) && (route == "" || result != null)), ["result"] = status, ["reached"] = x.Stage ?? "", ["memory"] = x.Memory ?? "", ["loading"] = x.StageTimes ?? "", ["shader_cache"] = x.Cache ?? "", ["windows"] = WindowsFacts(), ["built"] = BuiltFacts(x.Tree, x.Exe),
                ["console"] = mode, ["source"] = src, ["commit"] = commit, ["exe"] = x.Exe ?? "",
                ["started"] = x.Started.ToString("s"), ["ended"] = DateTime.Now.ToString("s"), ["minutes"] = Math.Round((DateTime.Now - x.Started).TotalMinutes, 1),
                ["measured"] = measured, ["method"] = method, ["route"] = route,
                ["measurement"] = x.Measurement?.Describe(),
                ["frames"] = stats,
                // (a flight's own numbers from the route benchmark, beside PresentMon's: a cross-check)
                ["route_bench"] = flightPm ? result?.Stats() : null,
                ["launcher"] = x.LaunchFrom ?? "", ["launcher_arguments"] = x.LaunchArgs ?? "",
                ["launcher_settings"] = x.LaunchLines, ["extra_settings"] = settings,
                // (COMMUNITY=1: a Community test, shared on its own; BOARD_WHY: why its changed settings were changed, for the board;
                //  uncapped: the no-cap lines the runner put over the launcher's, as every timed benchmark gets them)
                ["community"] = U.Key(x.Lines, "COMMUNITY") == "1", ["board_why"] = U.Key(x.Lines, "BOARD_WHY"),
                ["uncapped"] = U.Lines(Lab.R(label + "-uncapped.txt")).Where(l => l.Trim() != "").ToArray(),
                ["background"] = x.Background ?? "", ["pc"] = Hardware(),
                // (was the game the window in front while timed: the Test Lab gives the keyboard back to the person, and some
                //  builds slow down in the background. RunQuality.Focus refuses a run that was also held at a rate not asked for)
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
            cp("-gpu-crash.txt", "gpu-crash.txt"); cp("-telemetry.csv", "pc-activity.csv"); cp("-threads.csv", "game-threads.csv"); cp("-threads-by-second.csv", "game-threads-by-second.csv"); cp("-nvidia.csv", "nvidia.csv"); cp("-gpu.csv", "gpu.csv"); cp("-memory.csv", "memory.csv"); cp("-thread-waits.csv", "thread-waits.csv"); cp("-crash.txt", "crash.txt"); cp("-after-cpu.txt", "after-cpu.txt"); cp("-after-threads.txt", "after-threads.txt"); cp("-state.csv", "states.csv");
            if (route == "" || flightPm)
                try { Frames.WriteDetail(In("-presentmon.csv"), In("-telemetry.csv"), Data.CardCsv(label), dir); } catch (Exception e) { U.Write(Path.Combine(dir, "frames-error.txt"), "frame detail: " + e); }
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
                    if (!nvProfileDenied && NvHeap.LogSaysMissing(l)) nvProfileDenied = true;
                    if (l.Contains("bench route:")) routeZones.Add(Regex.Replace(l, @"^\S+Z\s+\w+\s+\S+:\s*", "").Trim());
                }
                warn = lines.Where(l => Regex.IsMatch(l, @"\b(WARN|ERROR)\b|panicked|unhandled exception|^Error:|refusing"))
                    .Select(l => { var t = Regex.Replace(l, @"^\S+Z\s+", ""); t = Regex.Replace(t, "0x[0-9a-fA-F]+", "0x.."); t = Regex.Replace(t, @"\b[0-9a-f]{6,}\b", ".."); t = Regex.Replace(t, @"\b\d+\b", "#").Trim(); return t.Length > 240 ? t.Substring(0, 240) + " ..." : t; })
                    .GroupBy(t => t).OrderByDescending(g => g.Count()).Take(60).Select(g => string.Format("{0,6}x  {1}", g.Count(), g.Key)).ToList();
                U.Write(Path.Combine(dir, "game-warnings.txt"), string.Join("\r\n", warn) + "\r\n");
            }
            // what it asked for against what the game's log shows (settings-check.json; the bug report reads it)
            var check = SettingsCheck.Save(dir, U.Lines(In("-switches.txt")), Path.Combine(dir, "game-log.txt"), label);
            BugReport.FromCheck(check, b, x.Exe); BugReport.FromCrash(Path.Combine(dir, "crash.txt"), b, x.Exe);   // (only when the person turned bug reports on)
            Stats.FromRun(dir, label, U.BuildName(x.Tree) ?? b, x.Rejection);   // (only when the person turned anonymous stats on)
            if (rn != "warm") Community.FromRun(dir, label);   // (only when the person turned Share my benchmark results on, and only a fair, uncapped run)
            if (routeZones.Count == 0 && File.Exists(In("-route.txt")))
            {
                foreach (var l in U.Lines(In("-route.txt")))
                    if (l.Contains("bench route:")) routeZones.Add(l.Trim());
            }
            // Where its captures are, for the Analysis window's buttons (PIX, Windows Performance Analyzer).
            var caps = Captures(label);
            if (caps.Count > 0) U.Write(Path.Combine(dir, "captures.txt"), string.Join("\r\n", caps.Select(k => k.Key + ": " + k.Value)) + "\r\n");
            var md = new List<string> { $"# {b}, {rn}", "", "- Result: " + status, "- Got as far as: " + (x.Stage ?? ""), "- Memory (whole run, memory.csv): " + (x.Memory ?? ""), $"- Counted: {((bool)run["counted"] ? "yes" : "no")} ({run["kind"]})", "- Console: " + mode,
                "- Source: " + src, "- Commit: " + commit, $"- Started: {run["started"]}, {run["minutes"]} min in all", "- Measured: " + run["measured"] };
            if (shaderReplaceInfo != null) md.Add("- Shader replacements: " + shaderReplaceInfo);
            if (nvProfileDenied) md.Add("- NVIDIA profile warning: " + NvHeap.MissingNote);
            md.Add("- Leaderboard: " + RunTools.Shown(x.ToolSet) + " (the capture tools it used)");
            if (x.ToolLines.Length > 0) md.Add("- Tools: " + string.Join("; ", x.ToolLines.Where(l => !l.StartsWith("set=")).Select(l => Regex.Replace(l, "^([^=]+)=", "$1: "))));
            foreach (var c in caps) md.Add($"- {CaptureName(c.Key)}: {c.Value}");
            var preset = Json.S(run, "benchmark_preset");
            if (!string.IsNullOrEmpty(preset)) md.Add("- Benchmark preset: " + preset);
            if (stats != null) { md.AddRange(new[] { "", "## Frames", "", "| | |", "|---|---|" }); foreach (var k in stats) md.Add($"| {k.Key} | {Convert.ToString(k.Value, U.Inv)} |"); }
            if (routeZones.Count > 0) { md.AddRange(new[] { "", "## Route benchmark zones", "", "```" }); md.AddRange(routeZones.Take(40)); md.Add("```"); }
            md.AddRange(new[] { "", "## How it was started", "", "- Launcher: " + run["launcher"], "- Arguments: " + run["launcher_arguments"], "- Settings: " + string.Join(" ", x.LaunchLines.Concat(settings)) });
            if (route == "" || flightPm) md.AddRange(new[] { "", "Frame times in detail (every PresentMon number, second by second, every stutter, what the PC was doing): frames.md, with the charts frametimes.png and pc-activity.png. The PC once a second (CPU overall and each logical CPU, clock, the game's CPU, memory, handles, disk reads and writes; graphics card use and memory; interrupts, context switches, page faults, disk load): pc-activity.csv." });
            try
            {
                var th = U.Csv(In("-threads.csv")).Take(10).ToList();
                if (th.Count > 0)
                {
                    md.AddRange(new[] { "", "## The game's busiest threads during the timing", "", "Each thread's share of one CPU core. A thread near 100% is working flat out: the frames wait for it. All threads: game-threads.csv; second by second: game-threads-by-second.csv.", "", "| thread | average % | highest % |", "|---|---|---|" });
                    foreach (var t in th) md.Add($"| {(t.Get("name") != "" ? t.Get("name") : "thread " + t.Get("thread_id"))} | {t.Get("average_pct_of_one_core")} | {t.Get("highest_pct")} |");
                }
            }
            catch { }
            if (!string.IsNullOrEmpty(x.Background)) md.AddRange(new[] { "", "## Other programs using the CPU during the timing", "", x.Background });
            if (x.TimedSeenS > 0) md.AddRange(new[] { "", $"The game was the window in front for {Math.Round(x.InFrontS ?? 0)} of {Math.Round(x.TimedSeenS.Value)} s of the timing (the Test Lab gives the keyboard back to the person; the game stays on top)." });
            if (warn.Count > 0) { md.AddRange(new[] { "", "## Game warnings and errors (most frequent first, full list in game-warnings.txt)", "", "```" }); md.AddRange(warn.Take(15)); md.Add("```"); }
            U.Write(Path.Combine(dir, "run.md"), string.Join("\r\n", md) + "\r\n");
            var bmd = new List<string> { "# " + b, "", "- Source: " + src, "- Commit: " + commit, $"- Started by: {run["launcher"]} {run["launcher_arguments"]}", "", "## Settings its launcher gives the game", "" };
            bmd.AddRange(x.LaunchLines.Select(l => "- " + l));
            Analysis.Write(dir);
            if (Json.Parse(File.ReadAllText(Path.Combine(dir, "analysis.json"))) == null)
                throw new InvalidDataException("Incomplete analysis for " + label);
            return bmd;
        }

        static void WriteBuildReport(string bdir, List<string> bmd)
        {
            // Every run of this build, oldest first: what was different, how far it got, what it gave.
            try
            {
                var mine = new List<object>();
                foreach (var rd in Directory.GetDirectories(bdir)) { var jf = Path.Combine(rd, "run.json"); if (File.Exists(jf)) { try { var o = Json.Parse(U.Read(jf)); if (o is Dictionary<string, object>) mine.Add(o); } catch { } } }
                bmd.AddRange(new[] { "", "## Run log", "", "| Run | Started | Extra settings | Got as far as | fps | 1% low | Counted | Memory | Result |", "|---|---|---|---|---|---|---|---|---|" });
                foreach (var o in mine.OrderBy(o => Json.S(o, "started")))
                {
                    var fr = Json.At(o, "frames"); bool c = Json.B(o, "counted");
                    bmd.Add($"| {Json.S(o, "run")} | {Json.S(o, "started")} | {string.Join(" ", Json.L(o, "extra_settings").Select(v => Convert.ToString(v)))} | {Json.S(o, "reached")} | {(c ? Fn(Json.At(fr, "fps_median"), "0.0") : "")} | {(c ? Fn(Json.At(fr, "fps_1pct_low"), "0.0") : "")} | {(c ? "yes" : "no")} | {Json.S(o, "memory")} | {(Json.S(o, "result") ?? "").Replace("|", "/")} |");
                }
            }
            catch { }
            RunExport.WriteIndex(Path.Combine(bdir, "build.md"), string.Join("\r\n", bmd) + "\r\n");
        }

        // Windows settings that change how a game runs (read only; nothing is changed).
        public static Dictionary<string, object> WindowsFacts()
        {
            var d = new Dictionary<string, object>();
            Func<Microsoft.Win32.RegistryKey, string, string, object> rg = (root, key, name) => { try { using (var k = root.OpenSubKey(key)) return k?.GetValue(name); } catch { return null; } };
            try
            {
                var hags = rg(Microsoft.Win32.Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"); d["hardware_accelerated_gpu_scheduling"] = hags == null ? "not set" : Convert.ToInt32(hags) == 2 ? "on" : "off";
                var gm = rg(Microsoft.Win32.Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled"); d["game_mode"] = gm == null ? "on (default)" : Convert.ToInt32(gm) == 1 ? "on" : "off";
                var plan = Convert.ToString(rg(Microsoft.Win32.Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes", "ActivePowerScheme"));
                var pname = Convert.ToString(rg(Microsoft.Win32.Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\" + plan, "FriendlyName")); if (pname.Contains(",")) pname = pname.Substring(pname.LastIndexOf(',') + 1);
                d["power_plan"] = plan == "381b4222-f694-41f0-9685-ff5bb260df2e" ? "Balanced" : plan == "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" ? "High performance" : plan == "a1841308-3541-4fab-bc81-f71556f20b4a" ? "Power saver" : pname != "" ? pname : plan;
                var vbs = rg(Microsoft.Win32.Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity"); d["virtualization_based_security"] = vbs != null && Convert.ToInt32(vbs) == 1 ? "on" : "off";
                var pfs = rg(Microsoft.Win32.Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles") as string[]; d["page_file_setting"] = pfs == null ? "" : string.Join("; ", pfs);
                double cm, lim, free; if (ZWin.Memory(out cm, out lim, out free)) { d["commit_limit_gb"] = Math.Round(lim / 1024, 1); d["committed_now_gb"] = Math.Round(cm / 1024, 1); d["ram_free_now_gb"] = Math.Round(free / 1024, 1); }
                d["page_file_size_mb"] = Wmi("Win32_PageFileUsage", "AllocatedBaseSize"); d["page_file_peak_use_mb"] = Wmi("Win32_PageFileUsage", "PeakUsage");
                d["windows_build"] = Convert.ToString(rg(Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild")) + "." + Convert.ToString(rg(Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR"));
            }
            catch (Exception e) { d["error"] = e.Message; }
            return d;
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
                foreach (var cf in new[] { @".cargo\config.toml", @".cargo\config" }) { var p = Path.Combine(tree ?? "", cf); if (File.Exists(p)) { var m = Regex.Match(U.Read(p), @"rustflags\s*=\s*(\[[^\]]*\]|""[^""]*"")"); if (m.Success) d["rustflags"] = Regex.Replace(m.Groups[1].Value, @"\s+", " "); } }
                var tc = Path.Combine(tree ?? "", "rust-toolchain.toml"); if (File.Exists(tc)) { var m = Regex.Match(U.Read(tc), @"channel\s*=\s*""([^""]+)"""); if (m.Success) d["rust_version"] = m.Groups[1].Value; }
            }
            catch (Exception e) { d["error"] = e.Message; }
            return d;
        }

        static string Fn(object o, string fmt) => o == null ? "" : U.TryD(Convert.ToString(o, U.Inv), out var d) ? d.ToString(fmt, U.Inv) : "";
        static double? Med(IEnumerable<object> xs) { var a = xs.Select(o => o == null ? (double?)null : U.TryD(Convert.ToString(o, U.Inv), out var d) ? d : (double?)null).Where(v => v != null).Select(v => v.Value).OrderBy(v => v).ToArray(); return a.Length > 0 ? a[a.Length / 2] : (double?)null; }

        public static List<object> AllRuns()
        {
            var runs = new List<object>();
            if (!Directory.Exists(Lab.Export)) return runs;
            foreach (var bd in Directory.GetDirectories(Lab.Export))
                foreach (var rd in Directory.GetDirectories(bd))
                {
                    var f = Path.Combine(rd, "run.json");
                    if (File.Exists(f)) { try { var o = Json.Parse(U.Read(f)); if (o is Dictionary<string, object>) runs.Add(o); } catch { } }
                }
            return runs.OrderBy(r => Json.S(r, "started")).ToList();
        }

        // A run's set of capture tools (its leaderboard): run.json's tool_set, or for older runs, from their files.
        static string SetOf(object r) { var t = Json.At(r, "tool_set"); return t != null ? Convert.ToString(t) : RunTools.Of(Json.S(r, "label")); }

        // Report.md and results.csv, from every run's run.json.
        public static void WriteLabReport()
        {
            var runs = AllRuns();
            var cols = new[] { "build", "run", "console", "counted", "started", "fps_median", "fps_average", "fps_1pct_low", "fps_01pct_low", "frametime_p99_ms", "frametime_max_ms", "stutters", "cpu_busy_ms", "gpu_busy_ms", "limited_by", "commit", "source", "gpu_driver", "result", "tool_set", "method", "route", "workload" };
            var csv = new List<string> { string.Join(",", cols.Select(c => "\"" + c + "\"")) };
            foreach (var r in runs)
            {
                var f = Json.At(r, "frames");
                var vals = new[] { Json.S(r, "build"), Json.S(r, "run"), Json.S(r, "console"), Json.B(r, "counted") ? "True" : "False", Json.S(r, "started"),
                    Json.S(f, "fps_median"), Json.S(f, "fps_average"), Json.S(f, "fps_1pct_low"), Json.S(f, "fps_01pct_low"), Json.S(f, "frametime_p99_ms"), Json.S(f, "frametime_max_ms"), Json.S(f, "stutters"),
                    Json.S(f, "cpu_busy_ms_median"), Json.S(f, "gpu_busy_ms_median"), Json.S(f, "limited_by"), Json.S(r, "commit"), Json.S(r, "source"), Json.S(Json.At(r, "pc"), "gpu_driver"), Json.S(r, "result"), SetOf(r), Json.S(r, "method"), Json.S(r, "route"), Json.S(Json.At(r, "measurement"), "key") };
                csv.Add(string.Join(",", vals.Select(v => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"")));
            }
            RunExport.WriteIndex(Path.Combine(Lab.Export, "results.csv"), string.Join("\r\n", csv) + "\r\n");
            var hw = Hardware();
            var md = new List<string> { "# Leonida Test Lab report", "", $"Made {DateTime.Now:yyyy-MM-dd HH:mm} by Test Lab {Version}. Everything here comes from the files in this Results folder.", "", "## This PC", "" };
            foreach (var k in hw) md.Add($"- {k.Key}: {Convert.ToString(k.Value, U.Inv)}");
            md.AddRange(new[] { "", "## How runs are measured", "",
                "RouteBench measures script ticks during the camera flight. Its 1% low uses the mean of the slowest 1% of tick times. Routes appear in individual results only.",
                "The default deck test starts the build the way its own launcher does (same settings, arguments and folder), from the same benchmark save,",
                "skips the intro and presses Enter through the start screens itself, then times 30 seconds of frames with Intel PresentMon from",
                "outside the game, starting when the game is recognised to be on the benchmark's spot (the deck, close view; pictures are checked against reference pictures of it). The first run of a build is a warm-up (its shaders and pipelines get made) and is not counted. No controller",
                "reaches the game; a run is done again if a person's keyboard or mouse reached the game's window while it was timed (the pictures are not used for this: the camera turns). fps = median;",
                "1% low = fps at the 99th percentile frame time; stutters = frames over twice the median frame time.",
                "Alongside PresentMon, Windows' own counters record once a second what the PC does (CPU use, busiest CPU thread, CPU clock,",
                "graphics card 3D/copy/compute use, the game's video and system memory) and the graphics card the game drew on: its power, temperature, clocks, fan and throttling (nvidia-smi on NVIDIA cards; AMD's display library or Intel's graphics control library, and Windows, on others)",
                "where available.", "",
                "## What the numbers mean", "",
                "- fps: frames per second, the median over the timed seconds. 1% low and 0.1% low: the fps of the slowest 1% and 0.1% of frames (how bad the dips are).",
                "- Frame time: milliseconds per frame (33.3 ms = 30 fps). p99: 99% of frames were faster than this.",
                "- Stutters: frames that took over twice the median frame time.",
                "- CPU busy: CPU time on each frame. GPU busy: graphics card time on each frame. Whichever is larger is what holds the fps back ('Limited by').",
                "- GPU wait: the graphics card idle during a frame, waiting for the CPU (large = CPU-bound).",
                "- Display latency: from the start of a frame until it is on screen. Animation error: how uneven motion looks (0 = perfectly even).",
                "- Each run's frames.md has every PresentMon number with what it means, a second-by-second table, every stutter and the PC's activity.", "",
                "## Builds", "", "One table per set of capture tools the runs used (each has its own leaderboard: captures cost frames, so only like is compared with like)." });
            var comparable = runs.Where(r => Json.B(r, "counted") && !SetOf(r).Contains(RunTools.GenFrames) && Json.At(r, "frames") != null && Json.S(r, "method") != "RouteBench").ToList();
            foreach (var group in comparable.GroupBy(r => new { Tools = SetOf(r), Key = Json.S(Json.At(r, "measurement"), "key") ??
                (Json.At(r, "measurement") == null ? "legacy" : "unknown/" + Json.S(r, "label")) }).OrderBy(g => g.Key.Tools))
            {
                var ts = group.Key.Tools;
                var example = Json.At(group.First(), "measurement");
                var workload = example == null ? "legacy timing" : Json.S(example, "trigger") + " / " + Json.S(example, "requested_seconds") + " s";
                var script = Json.S(example, "input_sha256") ?? "";
                if (script.Length > 0) workload += " / input " + script.Substring(0, Math.Min(10, script.Length));
                md.AddRange(new[] { "", "### " + RunTools.Shown(ts) + " / " + workload, "", "| Build | Console | Counted runs | fps (median of runs) | 1% low | 0.1% low | p99 frame ms | stutters/run | CPU busy ms | GPU busy ms | Limited by | Commit |",
                    "|---|---|---|---|---|---|---|---|---|---|---|---|" });
                foreach (var g in group.GroupBy(r => Json.S(r, "build") + "|" + Json.S(r, "console")))
                {
                    var rs = g.ToList(); var f = rs.Select(r => Json.At(r, "frames")).ToList();
                    Func<string, string, string> m = (k, fmt) => { var v = Med(f.Select(x => Json.At(x, k))); return v == null ? "" : v.Value.ToString(fmt, U.Inv); };
                    var lim = f.Select(x => Json.S(x, "limited_by")).Where(x => !string.IsNullOrEmpty(x)).GroupBy(x => x).OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault() ?? "";
                    var c0 = (Json.S(rs[rs.Count - 1], "commit") ?? "").Split(' ')[0];
                    md.Add($"| {Json.S(rs[0], "build")} | {Json.S(rs[0], "console")} | {rs.Count} | {m("fps_median", "0.0")} | {m("fps_1pct_low", "0.0")} | {m("fps_01pct_low", "0.0")} | {m("frametime_p99_ms", "0.0")} | {m("stutters", "0.0")} | {m("cpu_busy_ms_median", "0.00")} | {m("gpu_busy_ms_median", "0.00")} | {lim} | {c0.Substring(0, Math.Min(10, c0.Length))} |");
                }
            }
            md.AddRange(new[] { "", "## Every run", "", "| Build | Run | Console | Capture tools | Started | fps | 1% low | p99 ms | stutters | Counted | Got as far as | Result |", "|---|---|---|---|---|---|---|---|---|---|---|---|" });
            foreach (var r in runs)
            {
                var f = Json.At(r, "frames");
                md.Add($"| {Json.S(r, "build")} | {Json.S(r, "run")} | {Json.S(r, "console")} | {(SetOf(r) == "" ? "none" : SetOf(r))} | {Json.S(r, "started")} | {Fn(Json.At(f, "fps_median"), "0.0")} | {Fn(Json.At(f, "fps_1pct_low"), "0.0")} | {Fn(Json.At(f, "frametime_p99_ms"), "0.0")} | {Json.S(f, "stutters")} | {(Json.B(r, "counted") ? "yes" : "no")} | {Json.S(r, "reached")} | {(Json.S(r, "result") ?? "").Replace("|", "/")} |");
            }
            md.AddRange(new[] { "", "## Builds: where they came from and how they are started", "" });
            foreach (var g in runs.GroupBy(r => Json.S(r, "build")))
            {
                var r = g.Last();
                var set = Json.L(r, "launcher_settings").Concat(Json.L(r, "extra_settings")).Select(o => Convert.ToString(o));
                md.AddRange(new[] { "### " + Json.S(r, "build"), "", "- Source: " + Json.S(r, "source"), "- Commit: " + Json.S(r, "commit"), $"- Launcher: {Json.S(r, "launcher")} {Json.S(r, "launcher_arguments")}", "- Settings: " + string.Join(" ", set), "" });
            }
            var bad = runs.Where(r => Json.S(r, "run") != "warm" && !Json.B(r, "counted")).ToList();
            if (bad.Count > 0)
            {
                md.AddRange(new[] { "## Problems", "" });
                foreach (var r in bad)
                {
                    md.Add($"### {Json.S(r, "build")} {Json.S(r, "run")}: {Json.S(r, "result")}"); md.Add("");
                    var wf = Path.Combine(Lab.Export, Json.S(r, "build"), Json.S(r, "run"), "game-warnings.txt");
                    if (File.Exists(wf)) { md.Add("```"); md.AddRange(U.Lines(wf).Take(12)); md.Add("```"); md.Add(""); }
                }
            }
            md.AddRange(new[] { "", $"Per run: {Path.GetFileName(Lab.Export)}\\<build>\\<run>\\ (run.md, run.json, frames.md, frametimes.png, pc-activity.png, frametimes.csv, pc-activity.csv, screenshots, game-log.txt, game-warnings.txt)." });
            RunExport.WriteIndex(Path.Combine(Lab.Export, "Report.md"), string.Join("\r\n", md) + "\r\n");
        }
    }
}
