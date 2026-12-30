// The storage limit for raw recordings. Every kind of capture the Test Lab can make (Windows' recorder, Linux' recorder, AMD's
// profiler, crash dumps; PIX and Tracy files of older runs) is large, and a queue can be long: nobody may come home to a full drive. So before any capture starts,
// MakeRoom is asked. It deletes the oldest raw recordings first, and when the capture still would not fit under the
// limit (the CaptureBudgetGB setting) or would leave the drive short, the capture is skipped and the run says so.
// The written results of a run (numbers, readouts, analysis) are small and are never deleted here.
//   Used      what the raw recordings take now       ToDelete  which to delete for a new one (no side effects: self test)
//   MakeRoom  called before each capture             Status    for the window and for agents
//   Open      a run's capture in its viewer
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class Captures
    {
        public const int DefaultBudgetGb = 10, KeepFreeGb = 15;
        public static int BudgetGb => Lab.GetInt("CaptureBudgetGB", DefaultBudgetGb, 2, 500);
        static readonly string[] Kinds = { "*.etl", "*.perf", "*.wpix", "*.rgp", "*.tracy", "*.dmp", "*.core", "*.core.zst", "*.core.lz4", "*.perf.txt" };   // (.core: a crash dump on Linux; .perf.txt: a recording as text for the browser, made again when asked for)

        // The raw recordings in Results\Internal: path, bytes, when written. (A recording's symbol folder counts with it.)
        public static List<Tuple<string, long, DateTime>> Files()
        {
            var l = new List<Tuple<string, long, DateTime>>(); if (!Directory.Exists(Lab.Results)) return l;
            foreach (var k in Kinds) foreach (var f in new DirectoryInfo(Lab.Results).GetFiles(k)) { try { l.Add(Tuple.Create(f.FullName, f.Length, f.LastWriteTime)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            foreach (var d in new DirectoryInfo(Lab.Results).GetDirectories("*.NGENPDB")) { try { l.Add(Tuple.Create(d.FullName, d.GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length), d.LastWriteTime)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            return l;
        }
        // The system's own kind of recording of a run (or of <run>-after): Windows' .etl, or the Lab's own recorder's on Linux
        // (perf.data, which perf, Hotspot and Firefox' profiler open). NewTrace: as this system writes it; Trace: the one there is.
        public static string NewTrace(string label) => Lab.R(label + (Os.Name == "Linux" ? LinuxTrace : WindowsTrace));
        public static string Trace(string label) => new[] { WindowsTrace, LinuxTrace }.Select(x => Lab.R(label + x)).FirstOrDefault(File.Exists);
        // What it writes a second, as measured: Windows' recorder about 150 MB; the Lab's on Linux 10 with a light game, 30 allowed for.
        public static int TraceMbPerSecond => Os.Name == "Linux" ? 30 : 150;
        const string WindowsTrace = "-wpr.etl", LinuxTrace = "-recording.perf";
        public static long Used() => Files().Sum(f => f.Item2);

        // Which recordings to delete, the oldest first, so that a new one of `need` bytes fits under `budget` and leaves
        // `keepFree` bytes on a drive that has `free` now. fits: whether it then does. Recordings in `keep` stay.
        public static List<string> ToDelete(IList<Tuple<string, long, DateTime>> files, long budget, long need, long free, long keepFree, Func<string, bool> keep, out bool fits)
        {
            var del = new List<string>(); long used = files.Sum(f => f.Item2);
            foreach (var f in files.OrderBy(f => f.Item3))
            {
                if (used + need <= budget && free - need >= keepFree) break; if (keep != null && keep(f.Item1)) continue;
                del.Add(f.Item1); used -= f.Item2; free += f.Item2;
            }
            fits = need <= budget && used + need <= budget && free - need >= keepFree; return del;
        }

        // Before a capture of about needMb for the run `label`: makes room, or gives the reason there is none (then the
        // capture must not be made). say: the run's event line.
        public static string MakeRoom(long needMb, string label, Action<string> say)
        {
            try
            {
                long budget = BudgetGb * 1024L * 1048576, need = needMb * 1048576, free = new DriveInfo(Lab.Results).AvailableFreeSpace;
                var del = ToDelete(Files(), budget, need, free, KeepFreeGb * 1024L * 1048576, f => Path.GetFileName(f).StartsWith(label + "-") || Path.GetFileName(f).StartsWith(label + "."), out bool fits);
                if (!fits) return need > budget ? $"it needs about {needMb / 1024.0:0.0} GB and the limit for recordings is {BudgetGb} GB (the CaptureBudgetGB setting)" : free + Files().Where(f => del.Contains(f.Item1)).Sum(f => f.Item2) - need < KeepFreeGb * 1024L * 1048576 ? $"the drive has {free / 1073741824.0:0} GB free and {KeepFreeGb} GB are always left free" : $"there is no room under the limit of {BudgetGb} GB for recordings, even without the older ones";
                long freed = 0; int gone = 0;
                foreach (var f in del)
                    try
                    {
                        long size = Directory.Exists(f) ? new DirectoryInfo(f).GetFiles("*", SearchOption.AllDirectories).Sum(x => x.Length) : new FileInfo(f).Length;
                        if (Directory.Exists(f)) Directory.Delete(f, true); else File.Delete(f); freed += size; gone++;
                    }
                    catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (gone > 0) say?.Invoke($"{label}: {gone} older raw recordings ({freed / 1073741824.0:0.0} GB) were deleted to stay under the limit of {BudgetGb} GB for recordings; their written results are kept");
                if (gone < del.Count && (Used() + need > budget || new DriveInfo(Lab.Results).AvailableFreeSpace - need < KeepFreeGb * 1024L * 1048576)) return $"{del.Count - gone} older recordings could not be deleted (in use by another program?), so there is no room for it";
                return null;
            }
            catch (Exception e) { return "the room for it could not be checked (" + e.Message + ")"; }
        }

        // The viewer of a capture kind (wpr: wpa.exe or Hotspot, rgp: Radeon GPU Profiler), or null when it is not on this PC.
        public static string Viewer(string kind) => kind == "wpr" ? Tools.TraceViewer() : kind == "rgp" ? Rgp.Viewer() : null;
        // Opens a capture file in its viewer: "opened ..." or why not.
        public static string OpenFile(string kind, string file)
        {
            if (!File.Exists(file)) return "The capture file is not there any more (" + file + ").";
            var v = Viewer(kind);
            if (v == null && Os.Name == "Linux" && file.EndsWith(".perf")) return OpenInBrowser(file);
            if (v == null) return (kind == "rgp" ? "Radeon GPU Profiler" : Os.Name == "Linux" ? "Hotspot, which opens Linux recordings," : "Windows Performance Analyzer") + " is not on this PC.";
            // (WPA: -i <trace>, as Microsoft's answers show; the others take the file as their argument)
            U.Open(v, (kind == "wpr" && Os.Name == "Windows" ? "-i " : "") + U.Quote(file)); return "opened " + file;
        }
        // Linux, without Hotspot: the game's samples as text beside the recording (made once), opened by Firefox' profiler, a web page
        // that reads the file in the browser itself and sends nothing unless asked. The page fetches it from this PC (HandOver.cs).
        static string OpenInBrowser(string file)
        {
            string text = file + ".txt";
            try
            {
                if (!File.Exists(text) || File.GetLastWriteTimeUtc(text) < File.GetLastWriteTimeUtc(file))
                {
                    PerfData.Script(file, "game", text + ".new"); File.Move(text + ".new", text, true);
                }
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { return "The recording could not be turned into text for the browser (" + e.Message + "). Hotspot opens it: open_tool_page hotspot."; }
            const string site = "https://profiler.firefox.com"; U.Open(site + "/from-url/" + Uri.EscapeDataString(HandOver.Offer(text, site)));
            return $"opened the recording in Firefox' profiler, in the browser: the page reads it from this PC and sends it nowhere. If the browser asks whether the page may reach this PC, allow it, or drop {text} on the page";
        }

        // A run's capture (agents' show_to_user): wpr (-wpr.etl or .perf), rgp (.rgp).
        public static string Open(string kind, string label)
        {
            if (Report.CaptureInterrupted(label)) return "The run was interrupted. Its capture files may be incomplete.";
            if (kind != "wpr" && kind != "rgp") return $"No {kind} capture for {label}: the kinds are wpr and rgp (PIX was taken out in 3.0).";
            var f = kind == "wpr" ? Trace(label) ?? NewTrace(label) : Lab.R(label + ".rgp");
            if (!File.Exists(f)) return $"No {(kind == "rgp" ? "Radeon GPU Profiler capture" : Os.Name == "Linux" ? "recording" : "WPR trace")} for {label}.";
            return OpenFile(kind, f);
        }

        public static Dictionary<string, object> Status()
        {
            var f = Files(); long free = 0; try { free = new DriveInfo(Lab.Results).AvailableFreeSpace; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return new Dictionary<string, object> { ["limit_gb"] = BudgetGb, ["used_gb"] = Math.Round(f.Sum(x => x.Item2) / 1073741824.0, 2), ["recordings"] = f.Count, ["drive_free_gb"] = Math.Round(free / 1073741824.0), ["always_left_free_gb"] = KeepFreeGb,
                ["rule"] = "Before each recording the oldest raw recordings are deleted until the new one fits; if it cannot fit, the recording is skipped and the run says so. Written results are never deleted.",
                ["files"] = f.OrderByDescending(x => x.Item3).Take(30).Select(x => (object)new Dictionary<string, object> { ["file"] = Path.GetFileName(x.Item1), ["mb"] = Math.Round(x.Item2 / 1048576.0), ["written"] = x.Item3.ToString("yyyy-MM-dd HH:mm") }).ToList() };
        }
    }
}
