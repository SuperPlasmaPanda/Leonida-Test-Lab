using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    public static partial class Runner
    {
        internal sealed class Preflight
        {
            internal readonly List<string> Errors = new List<string>();
            internal readonly List<string> Warnings = new List<string>();
            internal bool Ready => Errors.Count == 0;
            internal string Message => string.Join("\n", Errors.Select(x => "Required — " + x)
                .Concat(Warnings.Select(x => "Check — " + x)));
        }

        // (measured on COSMIC 1.x with an NVIDIA card under X11: each second one present call was held for 80 to 100 ms while the PC was locked;
        //  the same game on a screen of its own had no frame over 4 ms)
        const string LockedNote = "The PC is locked. The test runs, but its game cannot be brought to the front or get a real key press until the PC is unlocked, and the locked screen can hold the game up about once a second: read its usual fps, not its 1% low or stutters.";

        internal static string RouteFile(string spec)
        {
            return RouteBench.Route(spec);
        }

        static string BenchmarkSave(bool route)
        {
            var folder = Path.Combine(Lab.Data, "Route save");
            return route && Directory.Exists(folder) ? folder : Lab.BenchSave;
        }

        static string SaveEntry(string root) =>
            Path.Combine(root, "7952987A", "saves", "0009000000000001", "00000000-0000-0000-0000-00007952987a");

        internal static Preflight CheckBenchmark(IEnumerable<string> input)
        {
            var lines = input.ToList();
            var result = new Preflight();
            if (lines.Count == 0) { result.Errors.Add("A run name is required."); return result; }
            var r = new Run { Label = lines[0], Lines = lines };
            if (r.Has("PREPARE=1") || r.Has("BUILD_ONLY=1") || r.Key("GET") != null) return result;

            var route = r.Key("ROUTE")?.Trim();
            var save = BenchmarkSave(!string.IsNullOrEmpty(route));
            var tree = r.Key("REPO") ?? "";
            var exe = (r.Key("EXE") ?? "").Trim('"');
            try
            {
                if (!Lab.GameOk(Lab.GameDir) && !Lab.Ps5Ok(Lab.Ps5Dir))
                    result.Errors.Add("Set the game folder in Settings.");
                if (!Directory.Exists(tree) && !File.Exists(exe) && string.IsNullOrEmpty(r.Key("FETCH")))
                    result.Errors.Add("The build folder or executable is missing.");
                if (r.Has("PREBUILT=1") && exe != "" && !File.Exists(exe))
                    result.Errors.Add("The configured game executable is missing.");
                if (Os.Name != "Windows" && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    result.Errors.Add($"{U.Leaf(exe)} is a Windows program. On {Os.Name} the Test Lab runs native {Os.Name} builds.");
                if (!string.IsNullOrEmpty(route))
                {
                    if (!File.Exists(RouteFile(route))) result.Errors.Add("Route file is missing for " + route);
                    if (string.IsNullOrEmpty(Engine.OfTree(tree, exe: exe).Flight) && (RouteBench.Host() == null || !RouteBench.HasProfiles()))
                        result.Warnings.Add("The camera-flight benchmark (ltl-route-bench.dll and VISE's game profiles) is missing from Data\\App\\RouteBench. This route needs a build with its own script host or a compatible VISE plugin.");
                }
                var saveEntry = SaveEntry(save);
                if (!File.Exists(saveEntry) && !Directory.Exists(saveEntry))
                    result.Errors.Add("The benchmark save folder is missing or empty.");
                else
                {
                    if (Os.Name == "Windows")   // (its path limit)
                    {
                    int prefix = Path.Combine(Lab.Cache, "Save copy", "00000000").Length;
                    if (Directory.EnumerateDirectories(save, "*", SearchOption.AllDirectories).Any(path => prefix + path.Length - save.Length >= 248) ||
                        Directory.EnumerateFiles(save, "*", SearchOption.AllDirectories).Any(path => prefix + path.Length - save.Length >= 260))
                        result.Errors.Add("The temporary save path exceeds the Windows path limit. Move this Lab to a shorter folder.");
                    }
                }
                if (string.IsNullOrEmpty(route) && Os.Helper.PresentMon() == null)
                    { if (Os.Name == "Windows") result.Warnings.Add("PresentMon is missing. The runner will try to obtain it before timing."); else result.Errors.Add("The Test Lab's own frame timer could not be unpacked into " + Lab.AppDir + "."); }
                var hurt = Os.Crashes.DriverHurt(DateTime.Now.AddMilliseconds(-Environment.TickCount64)); if (hurt != null) result.Warnings.Add(hurt + ".");   // (since the PC was started)
                var detour = Os.Cards.Detour(); if (detour != null) result.Warnings.Add(detour);
                if (Os.Windows.Locked()) result.Warnings.Add(LockedNote);
                var plan = PlanTools(r, report: false);
                result.Warnings.AddRange(plan.Why.Values.Where(v => v.StartsWith("off (") && (v.Contains("not on this PC") || v.Contains("not AMD"))));
                if (r.Has("PIXGPU=1") && Tools.PixTool() == null)
                    result.Warnings.Add("PIX GPU capture will be omitted because PIX is missing.");
                if (plan.Wpr != "" && Os.Name == "Windows" && !File.Exists(Path.Combine(Environment.SystemDirectory, "wpr.exe")))
                    result.Warnings.Add("WPR capture will be omitted because WPR is missing.");
                long free = new DriveInfo(Path.GetFullPath(Lab.Results)).AvailableFreeSpace;
                long wprMb = plan.Wpr == "" ? 0 : Os.Name == "Windows" ? 45000 : Captures.TraceMbPerSecond * 300L;   // (Windows' recorder keeps every allocation and its own copy while it saves; the Lab's, on Linux, writes one file)
                long reserve = wprMb + (plan.Pix ? 40L * (Report.TimedSeconds(r.Key("TIMED")) + 5) : 0)
                    + (plan.Rgp ? 1024 : 0) + (r.Has("PIXGPU=1") ? PixGpuMb : 0);
                if (plan.Wpr != "" && r.Has("WPR_CSV=1"))
                    result.Warnings.Add("WPR CSV export can take many minutes and use tens of GB of extra space.");
                if (plan.Wpr != "" && Captures.BudgetGb * 1024L < wprMb)
                    result.Warnings.Add($"{(Os.Name == "Windows" ? "WPR" : "The recording")} may be skipped. This run reserves about {wprMb / 1024} GB for it, and the capture budget is {Captures.BudgetGb} GB.");
                var savedInput = r.Key("INPUT_SCRIPT");
                if (!string.IsNullOrWhiteSpace(savedInput) && !File.Exists(savedInput))
                    result.Errors.Add("The preset input script file is missing.");
                if (free < 256L * 1048576)
                    result.Errors.Add("The results drive has less than 256 MB free.");
                else if (free / 1048576 < reserve + 1024)
                    result.Warnings.Add($"Results drive has {free / 1048576:N0} MB free. Requested captures may need about {reserve:N0} MB plus working space.");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                result.Errors.Add("Preflight could not read the setup. " + ex.Message);
            }
            return result;
        }
    }
}
