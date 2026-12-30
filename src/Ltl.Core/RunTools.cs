// Tools in runs: which tools a run uses, and the leaderboard each run goes on.
//   Settings.txt ToolOn.<id>=1|0: a tool used in every run (Settings > Tools in every run, the Tools window, set_tool).
//   presentmon is always on (the leaderboards are its numbers); nvidia-smi is on unless turned off; the capture tools
//   (wpr, rgp) are off unless turned on. WprProfiles=<profiles> is the WPR trace's profiles.
//   A queue file's own key always wins (WPR=, RGP=, NVSMI=); TOOLS=0 in a queue file: Settings' choices
//   are not used for that run (only what the file says, with the defaults: nvidia-smi on, every capture off).
// Captures cost frames, so a run's "tool set" (the capture tools it used: WPR, RGP; Tracy in runs before 2.0's release, PIX in runs before 3.0) decides its leaderboard: plain runs ("" = no capture tools) on today's boards, "WPR + RGP" runs on their
// own. Only like is compared with like. The runner writes Results\Internal\<run>-tools.txt (set=..., then each tool's
// state and why); older runs' sets are read from their settings file and result.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    // The program that times every frame of a run: PresentMon on Windows, the Lab's own on Linux. A run's method says which.
    public static class FrameTimer
    {
        public const string Windows = "PresentMon", Linux = "LTL frame timer", Either = "(?:PresentMon|LTL frame timer)";   // (Either: for reading a run's status line)
        public static string Name => Os.Name == "Linux" ? Linux : Windows;
        public static string Of(string label) => RunTools.OnLinux(RunTools.Of(label)) ? Linux : Windows;
        public static bool Is(string method) => method == Windows || method == Linux;
    }

    // The words of the system a run was made on, for the pages about that run: a PC with both systems reads the other's runs too.
    public sealed class SystemWords
    {
        public readonly string Name; readonly bool linux;
        SystemWords(string name) { Name = name; linux = name == "Linux"; }
        public static SystemWords Here => new SystemWords(Os.Name);
        public static SystemWords Of(string label) => string.IsNullOrEmpty(label) ? Here : new SystemWords(RunTools.OnLinux(RunTools.Of(label)) ? "Linux" : "Windows");
        public string PageFile => linux ? "swap space" : "page file";
        public string Its => linux ? "Linux's" : "Windows'";
        public string Timer => linux ? FrameTimer.Linux : FrameTimer.Windows;
    }

    // This PC's own words.
    public static class Words
    {
        static bool Linux => Os.Name == "Linux";
        // A folder as this system writes it, in a text for people ("Data\\Tools").
        public static string Folder(string windows) => Linux ? windows.Replace('\\', '/') : windows;
        public static string PageFile => SystemWords.Here.PageFile;
        public static string FolderWindow => Linux ? "the file manager" : "File Explorer";
        public static string PlayProgram => Linux ? "victory" : "victory.exe";   // (a build's program, as an example)
        public static string Exe => Linux ? "program" : "exe"; public static string AnExe => Linux ? "a program" : "an exe";   // (what a build's game file is called)
        // What compiling gets into the Tools folder, and how much it is.
        public static string CompilerFiles => Linux ? "Rust" : "Rust, Microsoft's C++ files";
        public static string CompilerSize => Linux ? "about 620 MB" : "about 1.2 GB";
        // The system's own name and version, from the facts of a PC (IPcFacts.Hardware, or a run's results.json).
        public static string SystemOf(IDictionary<string, object> pc) => Convert.ToString((pc.TryGetValue("windows", out var w) ? w : null) ?? (pc.TryGetValue("system", out var s) ? s : null) ?? "", U.Inv);
        // The Lab's program, as another program (an AI's) starts it.
        public static string LabProgram => Linux ? Environment.ProcessPath : System.IO.Path.Combine(Lab.Root, "Leonida Test Lab.exe");
    }

    public static class RunTools
    {
        // The tools that can be used in runs (Tools.All ids), in the order they are shown.
        public static string[] Usable => Os.Name == "Linux" ? OnLinuxPc : OnWindowsPc;
        static readonly string[] OnWindowsPc = { "presentmon", "nvidia-smi", "wpr", "rgp" }, OnLinuxPc = { "frametimer", "nvidia-smi", "wpr" };
        public static bool IsTimer(string id) => id == "presentmon" || id == "frametimer";   // (always on)
        // The ones that record so much that they cost frames: a run with any of them goes on a leaderboard of its own.
        public static readonly string[] Captures = { "wpr", "rgp" };
        // Shown only where it can work: AMD's profiler only when the card games draw on is AMD's.
        public static bool Offered(string id) => id != "rgp" || Rgp.CardIsAmd();
        // The system's own recorder: Windows' WPR, the Lab's recorder on Linux (one id and one queue key, WPR=). Its part of a tool set:
        public static string Recorder => RecorderOn(Os.Name);
        static string RecorderOn(string system) => system == "Linux" ? "Recorder" : "WPR";
        public const string DefaultWpr = "CPU,VirtualAllocation";
        // One honest line on the cost (the Tools window, the pop-up after an install, Settings).
        public const string CostLine = "Captures make runs slower, so runs with them go on a leaderboard of their own (one per set of tools), never mixed with plain runs.";

        public static bool IsUsable(string id) => Usable.Contains(id);
        // The "nvidia-smi" switch turns the card's readings on or off; for a card that is not NVIDIA's they come from the
        // Test Lab's own reader (Gpu.cs: AMD's display library, Intel's graphics control library and Windows), which every PC has.
        public static bool ReadsItself(string id) { if (id != "nvidia-smi") return false; try { var v = Os.Cards.Main()?.Vendor; return v != null && v != "nvidia"; } catch { return false; } }
        public static bool IsCapture(string id) => Captures.Contains(id);
        public static bool Default(string id) => IsTimer(id) || id == "nvidia-smi";
        public static bool On(string id) => IsTimer(id) || (IsUsable(id) && Lab.Get("ToolOn." + id, Default(id) ? "1" : "0") == "1");
        public static void Set(string id, bool on) { if (IsUsable(id) && !IsTimer(id)) Lab.Set("ToolOn." + id, on ? "1" : "0"); }
        public const string LinuxRecording = "CPU,threads,files,memory";   // (the recorder on Linux has one kind)
        public static string WprProfiles { get { if (Os.Name == "Linux") return LinuxRecording; var v = Lab.Get("WprProfiles", DefaultWpr).Trim(); return v == "" ? DefaultWpr : v; } }

        // What each usable tool does in a run, in a few words (the Tools window, list_tools).
        public static string InRuns(string id)
        {
            switch (id)
            {
                case "presentmon": case "frametimer": return "times every run (always on: the leaderboards are its numbers)";
                case "nvidia-smi": return ReadsItself(id) ? "the card's clocks, power, temperature and memory once a second while timed, from the card maker's own library (AMD's or Intel's) and Windows (nvidia-smi on NVIDIA cards; costs nothing you can measure)" : "the card's clocks, power and memory once a second while timed (costs nothing you can measure)";
                case "wpr": return Os.Name == "Linux" ? "a recording of the whole run by the Test Lab's own recorder: which thread ran where and when, who woke it, the files read, the memory taken" : "a Windows Performance Recorder trace of the whole run";
                case "rgp": return "an AMD Radeon GPU Profiler capture of one frame, taken after the timed seconds (AMD cards, RX 5000 and newer)";
            }
            return "";
        }

        // ---- tool sets: the leaderboard a run goes on ----
        // Not a tool either: a run made on Linux. The same build runs on other drivers there and is timed by another frame timer,
        // so its results have boards of their own and are never compared with Windows' ones. Said by the run's own tools file
        // ("os=Linux"); a run without that line was made on Windows, as every run before 3.0 was.
        public const string LinuxRun = "Linux";
        // A run with no capture tools on the system the Lab runs on now: the board shown first.
        public static string Plain => PlainOn(Os.Name);
        internal static string PlainOn(string system) => system == "Linux" ? LinuxRun : "";
        static string With(string set, string part) => SetName((set ?? "").Split(new[] { " + " }, StringSplitOptions.RemoveEmptyEntries).Concat(new[] { part }));
        static readonly string[] Order = { LinuxRun, "Tracy", "Deep", "WPR", "Recorder", "PIX", "RGP", "Card times", "Nsight Systems", Experiments, GenFrames };   // (Nsight Systems: test runs before 1.2 left it out; PIX: runs before 3.0, which took it out)
        // A set's name from its parts ("" = no capture tools). Parts in a fixed order, so the same tools give the same name.
        public static string SetName(IEnumerable<string> parts)
        {
            var l = parts.Where(p => !string.IsNullOrEmpty(p)).Distinct().ToList();
            return string.Join(" + ", l.OrderBy(p => { int i = Array.FindIndex(Order, o => p.StartsWith(o)); return i < 0 ? 99 : i; }).ThenBy(p => p));
        }
        // The tools in a set that cost frames; "": none (a run made on Linux, or of an experiment, has none for that).
        public static string Slowing(string set) => string.Join(" and ", (set ?? "").Split(new[] { " + " }, StringSplitOptions.RemoveEmptyEntries).Where(p => p != LinuxRun && p != Experiments && p != GenFrames));
        // Not a tool: a run whose frames were partly generated (FrameGen). It goes on a list of its own, never among real results.
        public const string GenFrames = "Frame generation on (not real frames)";
        public const string Experiments = "Experiments (A/B)";
        // A run of an A/B set: named in Results\Internal\ab-sets (queue_ab), or its purpose starts "A/B" (a set written by hand).
        static HashSet<string> abLabels; static DateTime abAt;
        public static bool Experiment(string label)
        {
            if (U.Lines(Lab.R(label + "-switches.txt")).Any(x => Regex.IsMatch(x, @"^WHY=\s*A/B\b"))) return true;
            if (abLabels == null || (DateTime.Now - abAt).TotalSeconds > 60)
            {
                var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try { foreach (var f in Directory.GetFiles(Lab.R("ab-sets"), "*.json")) foreach (var l in Json.L(Json.Parse(U.Read(f)), "order")) s.Add(Convert.ToString(l)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                abLabels = s; abAt = DateTime.Now;
            }
            return abLabels.Contains(label);
        }
        // How a set is shown: "No capture tools" for plain runs.
        public static string Shown(string set) => string.IsNullOrEmpty(set) ? "No capture tools" : set == LinuxRun ? "Linux, no capture tools" : set;
        // The name of Tracy's part: its variants are not like each other (a deep run costs much more than plain Tracy).
        public static string TracyPart(bool tracy, bool deep, bool alloc, bool gpu)
        {
            if (!tracy) return deep ? "Deep" : null;
            if (deep) return "Tracy (deep)";
            if (alloc && gpu) return "Tracy (heap, GPU)";
            return alloc ? "Tracy (heap)" : gpu ? "Tracy (GPU)" : "Tracy";
        }
        // The set a run gets when its queue file says nothing about tools (what Settings has on now).
        public static string GlobalSet()
        {
            var p = new List<string> { Plain };
            if (On("wpr")) p.Add(Recorder);
            if (On("rgp") && Offered("rgp")) p.Add("RGP");
            return SetName(p);
        }

        static readonly Dictionary<string, string> cache = new Dictionary<string, string>(StringComparer.Ordinal);
        public static void ResetCache() { lock (cache) cache.Clear(); }
        internal static void Forget(string label) { lock (cache) cache.Remove(label); }
        // A run's tool set ("" = none): from <run>-tools.txt, or (runs from before it was written) its settings and result.
        public static string Of(string label)
        {
            if (string.IsNullOrEmpty(label)) return "";
            lock (cache) if (cache.TryGetValue(label, out var c)) return c;
            string set; bool final;
            var tf = Lab.R(label + "-tools.txt");
            // (kept once the run is over: until then the file holds the plan, and a capture that does not start is taken out)
            // (a timed run's final status is its result, "external: timed by ...": over unless it still shows a phase "(N%, mm:ss)" or waits)
            if (File.Exists(tf)) { set = U.Key(U.Lines(tf), "set") ?? ""; final = Data.Done(label); }
            else
            {
                var sw = U.Lines(Lab.R(label + "-switches.txt")).Select(x => x.Trim('\uFEFF').Trim()).Where(x => !x.EndsWith("(from its launcher)")).ToList();
                var st = U.Read(Lab.R(label + "-status.txt"));
                if (st == "") { var line = U.Lines(Lab.R("summary.csv")).LastOrDefault(l => l.StartsWith(label + ",")); if (line != null) st = line; }
                Func<string, bool> has = k => { var v = U.Key(sw, k); return v != null && v.Trim() != "" && v.Trim() != "0"; };
                bool tracy = st.Contains("Tracy profile"), deep = has("DEEP");
                var p = new List<string> { TracyPart(tracy, deep, has("TRACY_ALLOC"), has("TRACY_GPU")) };
                if (has("WPR")) p.Add("WPR");
                set = SetName(p); final = st != "" && !Data.Going(st);
            }
            if (U.Key(U.Lines(tf), "os") == "Linux") set = With(set, LinuxRun);
            // (the pass timer costs the card a little: such runs go on a list of their own)
            //  (not when the build has no such timer and it was left out: RunnerSteps)
            if (U.Lines(Lab.R(label + "-switches.txt")).Any(x => x.Trim() == "CARDTIMES=1") && !(U.Key(U.Lines(tf), "card_times") ?? "").StartsWith("left out")) set = With(set, "Card times");
            // (a test of a change against its reference is an experiment, not a build's result: a list of its own)
            if (Experiment(label)) set = With(set, Experiments);
            if (File.Exists(FrameGen.Marker(label))) set = With(set, GenFrames);
            if (final) lock (cache) { if (cache.Count > 5000) cache.Clear(); cache[label] = set; }
            return set;
        }
        // One run's tools file: "key=value" lines (set=, <tool id>=on (why)|off (why), wpr_profiles=).
        public static Dictionary<string, string> ToolsFile(string label)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in U.Lines(Lab.R(label + "-tools.txt"))) { var i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); }
            return d;
        }
        // The queue lines that give a run this tool set again, whatever Settings has on (Benchmark again, the fair A/B
        // test): TOOLS=0 and each capture's own key. wprProfiles: the profiles the earlier run used.
        public static List<string> KeysFor(string set, string wprProfiles = null)
        {
            var l = new List<string> { "TOOLS=0" };
            foreach (var part in (set ?? "").Split(new[] { " + " }, StringSplitOptions.RemoveEmptyEntries))
            {
                // (Tracy and PIX parts of old runs: no key any more, both were taken out)
                if (part == "Tracy (deep)" || part == "Deep") l.Add("DEEP=1");
                else if (part == "WPR" || part == "Recorder") l.Add("WPR=" + (string.IsNullOrEmpty(wprProfiles) ? WprProfiles : wprProfiles));
                else if (part == "RGP") l.Add("RGP=1");
            }
            if (l.Any(x => x == "DEEP=1")) l.Add("COMPILE=1");   // (a deep run builds its own diagnostics copy)
            return l;
        }
        // A run's lines queued again with the tools it really had (Benchmark again, the fair A/B test, requeue_run): its own
        // tool keys out, KeysFor(set) in (a key the lines already have, such as COMPILE, is kept as it is), WPR's profiles
        // from its tools file or, for older runs, its own WPR= line, and NVSMI=0 when nvidia-smi was off.
        public static void SameTools(List<string> lines, string label, string set)
        {
            var tf = ToolsFile(label); string wp = tf.TryGetValue("wpr_profiles", out var w) ? w : null;
            if (string.IsNullOrWhiteSpace(wp)) { var old = (U.Key(U.Lines(Lab.R(label + "-switches.txt")), "WPR") ?? "").Trim(); wp = old != "" && old != "0" ? old : null; }
            lines.RemoveAll(l => ToolKey.IsMatch(l));
            foreach (var k in KeysFor(set, wp)) if (!lines.Any(l => l.StartsWith(k.Substring(0, k.IndexOf('=') + 1)))) lines.Add(k);
            if (tf.TryGetValue("nvidia-smi", out var smi) && smi.StartsWith("off")) lines.Add("NVSMI=0");
        }
        // The queue keys that choose tools (left out when a run is queued again with KeysFor; Tracy's and PIX's: old runs' lines).
        public static readonly Regex ToolKey = new Regex("^(" + string.Join("|", QueueKey.Names(KeyIs.Tool)) + ")=");
        // A line on two tool sets that are not the same, or null when they are.
        public static bool OnLinux(string set) => (set ?? "").Split(new[] { " + " }, StringSplitOptions.None).Contains(LinuxRun);
        // The same tools on Windows: the set without Linux' part.
        public static string OnWindows(string set) => SetName((set ?? "").Split(new[] { " + " }, StringSplitOptions.None).Where(p => p != LinuxRun));
        public static string Mismatch(string a, string b) => (a ?? "") == (b ?? "") ? null : OnLinux(a) != OnLinux(b) ? $"not like for like: A ran on {(OnLinux(a) ? "Linux" : "Windows")}, B on {(OnLinux(b) ? "Linux" : "Windows")} (other drivers and another frame timer: compare runs of one system)" : $"not like for like: A ran with {Low(a)}, B with {Low(b)} (captures cost frames: compare runs with the same tools)";
        static string Low(string set) => string.IsNullOrEmpty(set) ? "no capture tools" : set;
    }
}
