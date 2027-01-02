// Anonymous stats (opt-in: ShareStats=1 in Settings.txt, asked once beside the bug reports; off unless the person says yes).
// Small events, no names, folders or log text, posted in batches to <relay>/stats, where only counts are read:
//   crash    a game or the card crashed in a run or in Play: build, cause, card, driver
//   warmup   a shader warm-up ended: how long, done / stopped / failed, the CPU
//   play     a Play session ended: how long, how it ended, the build's settings (frame cap, DLSS, RR, ray tracing...)
//   run      a benchmark ended: stutters by cause and the most video memory used (the Lab's card timer), card size
//   lab      a Lab step went wrong: a run not counted, a run stuck or frozen, a Lab error, a warm-up that failed
// Every event also carries the Lab version, its random id (the relay keeps only a salted hash of it) and the PC's parts.
// Outbox: Results\Internal\stats\outbox\*.json, sent at most MaxPerDay a day; what went out: stats\sent.jsonl. Never throws.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class Stats
    {
        public const int MaxPerDay = 200, Batch = 50;
        public static bool On => !Report.Preview && Lab.Get("ShareStats", "0") == "1";
        static string Dir => Lab.R("stats");
        public static string Outbox => Path.Combine(Dir, "outbox");
        public static string SentLog => Path.Combine(Dir, "sent.jsonl");
        static readonly object gate = new object();
        static Dictionary<string, object> pc;
        static int sending;   // (the PC's parts, read once: WMI is slow)

        // A setting worth counting: knobs people turn, never paths (name and a short plain value only).
        static readonly Regex knob = new Regex(@"(UPSCAL|DLSS|FSR|XESS|_RR\b|RAY|_RT\b|_RT_|FRAME_?RATE|FRAME_?CAP|FPS|VSYNC|FRAME_?GEN|_FG\b|QUALITY|PRESET|RESOLUTION|HDR|REFLEX|SHARPEN)", RegexOptions.IgnoreCase);
        public static Dictionary<string, object> Knobs(IEnumerable<string> settings)
        {
            var o = new Dictionary<string, object>();
            foreach (var l in settings ?? new string[0])
            {
                var kv = (l ?? "").Split(new[] { '=' }, 2); if (kv.Length != 2) continue;
                string k = kv[0].Trim(), v = kv[1].Trim();
                if (knob.IsMatch(k) && !Community.IsPrivate(k) && Regex.IsMatch(k, @"^[A-Za-z0-9_]{1,40}$") && Regex.IsMatch(v, @"^[\w.+-]{1,16}$") && o.Count < 20) o["set " + k] = v;
            }
            return o;
        }
        // Stutters by cause, from the card timer's events ("stutter: 841 ms (usually 35): 16 shaders built ..., submit took 18 ms").
        public static Dictionary<string, object> StutterCauses(IEnumerable<string> events)
        {
            var c = new Dictionary<string, object>(); int n = 0;
            void add(string k) => c[k] = (c.TryGetValue(k, out var v) ? (int)v : 0) + 1;
            foreach (var t in (events ?? new string[0]).Where(e => e != null && e.StartsWith("stutter:")))
            {
                n++;
                if (t.Contains("shader")) add("stutters shaders");
                if (t.Contains("video memory made")) add("stutters video memory");
                if (t.Contains("waited")) add("stutters waiting for the card");
                if (t.Contains("present took")) add("stutters present");
                if (t.Contains("submit took")) add("stutters submit");
                if (t.Contains("game's own CPU work")) add("stutters CPU");
            }
            c["stutters"] = n;
            return c;
        }
        // Lab text with its numbers and hex taken out, so the same problem counts as one: "frozen ... (312 s)" -> "(# s)".
        public static string Same(string s) { var t = Regex.Replace(Regex.Replace(BugReport.Scrub(s ?? ""), @"0x[0-9a-fA-F]+", "#"), @"\d+(\.\d+)?", "#").Trim(); return t.Length > 160 ? t.Substring(0, 160) : t; }

        // ---------------- events ----------------
        public static Dictionary<string, object> Make(string kind, string build, Dictionary<string, object> data)
        {
            if (pc == null) { var h = new Dictionary<string, object>(); try { h = Os.Pc.Hardware(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } pc = h; }
            string hw(string k) => pc.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : "";
            var p = U.Pretty(build ?? "");
            var e = new Dictionary<string, object>
            {
                ["kind"] = kind, ["at"] = DateTime.UtcNow.ToString("yyyy-MM-dd"), ["lab_version"] = Report.Version, ["lab_id"] = BugReport.LabId(), ["system"] = Community.OwnSystem,
                ["build_name"] = build == null ? "" : p[0], ["build_version"] = build == null ? "" : p[1],
                ["gpu"] = hw("gpu"), ["gpu_maker"] = hw("gpu_maker"), ["vram_gb"] = pc.TryGetValue("gpu_vram_gb", out var vr) ? vr : null, ["driver"] = hw("gpu_driver"),
                ["cpu"] = hw("cpu"), ["cpu_threads"] = pc.TryGetValue("cpu_threads", out var ct) ? ct : null, ["ram_gb"] = pc.TryGetValue("ram_gb", out var rg) ? rg : null,
                ["data"] = (data ?? new Dictionary<string, object>()).Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value is string s ? (object)BugReport.Scrub(s) : kv.Value),
            };
            foreach (var k in new[] { "build_name", "gpu", "cpu" }) e[k] = BugReport.Scrub((string)e[k]);
            foreach (var k in new[] { "build_version", "driver" }) if (e[k] is string v) e[k] = BugReport.ScrubVersion(v);   // (AMD's driver versions have four numbers, as an address has)
            return e;
        }
        public static void Add(string kind, string build, Dictionary<string, object> data)
        {
            if (!On) return;
            try
            {
                var e = Make(kind, build, data);
                lock (gate) U.Write(Path.Combine(Outbox, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N").Substring(0, 6)}.json"), Json.Write(e));
                if (System.Threading.Interlocked.Exchange(ref sending, 1) == 0)   // (one send a few seconds later takes the events made together, e.g. a run's)
                    System.Threading.Tasks.Task.Run(() => { System.Threading.Thread.Sleep(10000); sending = 0; SendPending(); });
            }
            catch (Exception ex) { Diagnostics.Log("stats", ex); }
        }

        // After a benchmark run's report: a crash, a run not counted, stutters and video memory (when the card timer was in).
        public static void FromRun(string runDir, string label, string build, string rejection)
        {
            if (!On) return;
            try
            {
                var asked = BugReport.AskedOf(label ?? ""); Crashed("run", runDir, label, build, asked);
                if (rejection != null) Problem("run not counted", BugReport.Without(asked, new[] { rejection }).First(), build);
                var hk = HookRecord.Load(label ?? ""); if (hk == null) return;
                var d = StutterCauses((Json.At(hk, "events") as List<object> ?? new List<object>()).Select(x => Json.S(x, "text")));
                d["seconds"] = Json.N(hk, "seconds");
                var tr = Json.At(hk, "timer_readings") as Dictionary<string, object> ?? new Dictionary<string, object>();
                double most(string k) => Json.N(Json.At(tr, k), "most_a") ?? 0;
                var vm = tr.Keys.Where(k => k.StartsWith("video memory: ")).Sum(most);
                if (vm > 0) d["video memory most mb"] = Math.Round(vm);
                if (most("output size") > 0) d["output"] = $"{most("output size"):0}x{Json.N(Json.At(tr, "output size"), "b") ?? 0:0}";
                if (tr.ContainsKey("ray tracing")) d["ray tracing"] = most("ray tracing") > 0 ? "on" : "off";
                Add("run", build, d);
            }
            catch (Exception ex) { Diagnostics.Log("stats", ex, label); }
        }
        // After a Play session: how long, how it ended, the settings it was given.
        public static void FromPlay(string dir, string build, IList<string> settings, int secs, int code, string end, SettingsCheck.Result check)
        {
            if (!On) return;
            try
            {
                var d = Knobs(settings);
                d["seconds"] = secs; d["end"] = PlayRecord.NoCrash(code, end) ? "normal" : "crash";
                if (check != null) d["settings applied"] = check.Ok == null ? "unknown" : check.Ok == true ? "yes" : "no";
                Add("play", build, d);
                Crashed("play", dir, null, build, settings);
            }
            catch (Exception ex) { Diagnostics.Log("stats", ex, build); }
        }
        static void Crashed(string where, string dir, string label, string build, IEnumerable<string> asked)
        {
            var f = Path.Combine(dir ?? "", "crash.txt"); var gpu = label == null ? null : Lab.R(label + "-gpu-crash.txt");
            bool game = File.Exists(f) && BugReport.Worth(U.Lines(f)), card = gpu != null && File.Exists(gpu);
            if (!game && !card) return;
            var d = new Dictionary<string, object> { ["where"] = where, ["cause"] = game ? Same(Regex.Replace(BugReport.CrashCause(BugReport.Without(asked, U.Lines(f)).ToArray()), @"\(.*", "")) : "" };
            if (card) d["card crash"] = Same(U.Lines(gpu).FirstOrDefault(l => l.Trim() != "") ?? "yes");
            Add("crash", build, d);
        }
        public static void Warmup(string build, double secs, string result, string why)
        {
            Add("warmup", build, new Dictionary<string, object> { ["seconds"] = Math.Round(secs), ["result"] = result });
            if (result == "failed") Problem("warm-up failed", why, build);
        }
        // A Lab step that went wrong; what: its reason (numbers taken out).
        public static void Problem(string step, string what, string build) => Add("lab", build, new Dictionary<string, object> { ["step"] = step, ["what"] = Same(what) });

        // ---------------- sending ----------------
        static int SentToday() { try { return File.Exists(SentLog) ? U.Lines(SentLog).Count(l => l.Contains("\"sent\":\"" + DateTime.Now.ToString("yyyy-MM-dd"))) : 0; } catch { return 0; } }
        // The events in these files. One cut short, by a power cut say, cannot be read: it is left out and goes with the others (it
        // stood in the way of all of them, for good).
        internal static List<Dictionary<string, object>> Events(IEnumerable<string> files) => files.Select(f => { try { return Json.Parse(U.Read(f)) as Dictionary<string, object>; } catch (Exception) { return null; } }).Where(x => x != null).ToList();
        public static int SendPending()
        {
            int n = 0;
            try
            {
                var url = BugReport.Relay.TrimEnd('/') + "/stats";
                if (!On || !BugReport.RelayOk(url) || !Directory.Exists(Outbox)) return 0;
                lock (gate)
                {
                    int room = MaxPerDay - SentToday();
                    var files = Directory.GetFiles(Outbox, "*.json").OrderBy(x => x).Take(Math.Min(Batch, room)).ToList();
                    if (files.Count == 0) return 0;
                    var events = Events(files);
                    if (events.Count == 0) { foreach (var f in files) try { File.Delete(f); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } return 0; }
                    var body = Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object> { ["schema"] = 1, ["events"] = events }));
                    var req = (HttpWebRequest)WebRequest.Create(url); req.Method = "POST"; req.ContentType = "application/json"; req.UserAgent = "Leonida-Test-Lab/" + Report.Version; req.Timeout = 15000;
                    bool refused = false;
                    try { using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length); using (req.GetResponse()) { } }
                    catch (WebException e) when (e.Response is HttpWebResponse hr && (int)hr.StatusCode == 400) { using (hr) { } refused = true; }   // (refused for good: not tried again)
                    var day = DateTime.Now.ToString("yyyy-MM-dd");
                    File.AppendAllLines(SentLog, events.Select(e => Json.Write(new Dictionary<string, object> { ["sent"] = day + (refused ? " refused" : ""), ["event"] = e }, false)));
                    foreach (var f in files) try { File.Delete(f); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    n = files.Count;
                    var all = U.Lines(SentLog); if (all.Length > 2000) File.WriteAllLines(SentLog, all.Skip(all.Length - 1000));
                }
            }
            catch (Exception e) { try { U.Log(Path.Combine(Dir, "stats-log.txt"), $"{DateTime.Now:s} not sent (kept): {e.Message}"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            return n;
        }
        // A sample event, for "What's in them".
        public static string Sample() => Json.Write(Make("play", "example-1.0.0", new Dictionary<string, object> { ["set VICTORY_UPSCALER_MODE"] = "quality", ["set VICTORY_FRAME_RATE"] = "60", ["seconds"] = 1820, ["end"] = "normal", ["settings applied"] = "yes" }));
    }
}
