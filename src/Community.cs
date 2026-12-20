// Community results: the Lab's half of the community board (design: docs/superpowers/specs/2026-12-20-community-board-design.md).
// No window code here: the runner calls FromRun after each timed run, the COMMUNITY tab calls Board.
//   On / Share     the person's switch (ShareResults= in Settings.txt, off unless they turn it on)
//   Why            may this run be shared? null: yes; else the reason it may not (pure, tested by CommunityChecks)
//   Pinned         were the frames held at one rate (a cap or V-sync)? the rate, or null (pure)
//   Make           the upload: PC parts, build, setup, numbers. Nothing else (pure)
//   FromRun/Share  Why + Make + outbox, then a send in the background. Never throws.
//   SendPending    posts the outbox to <relay>/results
//   Board          GET <relay>/board (one row per PC and setup), kept in Community\board.json for when offline
//   Group          PC rows -> one row per setup: the MIDDLE of the PCs' medians, as the website does it (pure)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class Community
    {
        public static bool On => Lab.Get("ShareResults", "0") == "1";
        public static string Dir => Path.Combine(Lab.Data, "Community");
        public static string Outbox => Path.Combine(Dir, "outbox");
        public static string Sent => Path.Combine(Dir, "sent");
        static string Relay(string path) => BugReport.Relay.TrimEnd('/') + "/" + path;
        static readonly object gate = new object();

        // Frame rates that caps and screens hold a game at.
        static readonly double[] Rates = { 30, 40, 45, 48, 50, 60, 72, 75, 90, 100, 120, 144, 165, 170, 175, 180, 200, 240, 280, 360 };
        public const string CapRx = @"(FRAME_RATE|FRAME_CAP|FPS_LIMIT|FPS_CAP|MAX_FPS)=";

        // Held at one rate: the median sits within 2% of a cap or screen rate (or the screen's own, or half of it) and
        // over half the frames sit within 3% of the median. Without frame times (a camera flight): the median alone.
        public static double? Pinned(double fpsMedian, double[] frameMs, double refreshHz)
        {
            var rates = Rates.Concat(refreshHz > 0 ? new[] { refreshHz, refreshHz / 2 } : new double[0]);
            var near = rates.Where(r => Math.Abs(fpsMedian - r) <= r * 0.02).Cast<double?>().FirstOrDefault();
            // (variable refresh: a driver or build cap that keeps a few fps under the screen's refresh rate)
            if (near == null && refreshHz > 0 && fpsMedian >= refreshHz * 0.88 && fpsMedian <= refreshHz * 1.02) near = refreshHz;
            if (near == null) return null;
            if (frameMs == null || frameMs.Length < 30) return near;
            double med = 1000 / fpsMedian;
            return frameMs.Count(m => Math.Abs(m - med) <= med * 0.03) > frameMs.Length / 2 ? near : null;
        }

        // The lines a community test adds: no frame cap and V-sync off, by the build's own setting names (env: its prefix,
        // has: does its program know this word). "unlimited" where the build takes it, else a cap no card reaches (VODKA
        // takes 1 to 1000, and 0 does not remove its cap). Whatever a build does with them, Why refuses a run held at a rate.
        public static List<string> NoCapLines(string env, Func<string, bool> has)
        {
            var l = new List<string> { env + "FRAME_RATE=" + (has("unlimited") ? "unlimited" : "1000") };
            if (has(env + "VSYNC")) l.Add(env + "VSYNC=0");
            l.Add("TIMER=0");   // (the Lab's card timer costs about 1% fps: board runs are timed without it, as they always were)
            return l;
        }

        // run: run.json; check: settings-check.json; frameMs: its frame times (a camera flight's cut to the flight: FlightTrim).
        public static string Why(object run, object check, double[] frameMs, double refreshHz)
        {
            if (run == null) return "no run report";
            if (!Json.B(run, "counted")) return "the Lab didn't count this run";
            var fr = Json.At(run, "frames"); var fps = Json.N(fr, "fps_median"); var low = Json.N(fr, "fps_1pct_low");
            if (fps == null || low == null) return "no frame numbers";
            if (check == null) return "no settings check";
            var bad = Json.L(check, "items").Where(i => Json.At(i, "ok") is bool b && !b).Select(i => Json.S(i, "name")).ToList();
            if (bad.Count > 0) return "the game's log shows " + string.Join(", ", bad) + " didn't apply";
            if (Upscale(check) == null) return "can't tell the upscaler's mode from the game's log";
            var asked = Asked(run); var u = Json.At(check, "upscaler"); int lw = (int)(Json.N(u, "output_width") ?? 0), lh = (int)(Json.N(u, "output_height") ?? 0);
            if (asked != null && lw > 0 && (asked.Item1 != lw || asked.Item2 != lh)) return $"the game's log shows {lw}x{lh}, not the {asked.Item1}x{asked.Item2} it was set to";
            if (Size(run, check) == null) return "can't tell the picture size (not in the game's log or the run's settings)";
            foreach (var l in Json.L(run, "extra_settings").Select(Convert.ToString))
            {
                var m = Regex.Match(l, CapRx + @"(\d+)$", RegexOptions.IgnoreCase);
                if (m.Success && double.TryParse(m.Groups[2].Value, out var cap) && cap > 0 && fps >= cap * 0.95) return $"held by its {cap} fps cap (community tests need no cap)";
            }
            var p = Pinned(fps.Value, frameMs, refreshHz);
            if (p != null) return $"frames held at {p:0} fps (a frame cap or V-sync)";
            if (TimerOn(run)) return "the card timer was on: it costs about 1% fps";
            return null;
        }

        // The Lab's card timer was in the game (run.json tools: card-timer=on ..., written when it was put in; TIMER=0 leaves it out).
        public static bool TimerOn(object run) => (Convert.ToString(Json.At(Json.At(run, "tools"), "card-timer")) ?? "").StartsWith("on");

        // The picture size the game drew at: the game's log, else the size the run set (a ...RESOLUTION=WxH line). Never the
        // monitor's size: the game window is often smaller. null: neither shows one.
        public static Tuple<int, int> Size(object run, object check)
        {
            var u = Json.At(check, "upscaler"); int w = (int)(Json.N(u, "output_width") ?? 0), h = (int)(Json.N(u, "output_height") ?? 0);
            return w > 0 && h > 0 ? Tuple.Create(w, h) : Asked(run);
        }
        public static Tuple<int, int> Asked(object run)
        {
            foreach (var l in Json.L(run, "extra_settings").Concat(Json.L(run, "launcher_settings")).Select(Convert.ToString))
            {
                var m = Regex.Match(l ?? "", @"RESOLUTION\s*=\s*(\d{3,5})\s*[x×]\s*(\d{3,5})\s*$", RegexOptions.IgnoreCase);
                if (m.Success) return Tuple.Create(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
            }
            return null;
        }

        // A Community test: the run had the build's no-cap line (Run a test > Community test). Only these go out on their own;
        // other runs (experiments, capped tests) only when the person sends them (agent community_share).
        public static bool IsCommunityTest(object run) =>
            Json.L(run, "extra_settings").Select(Convert.ToString).Any(l => Regex.IsMatch(l ?? "", @"(FRAME_RATE|FRAME_CAP|FPS_LIMIT|FPS_CAP|MAX_FPS)\s*=\s*(unlimited|1000)\s*$", RegexOptions.IgnoreCase));

        // which upscaler made the picture, as the relay names it (dlss, xess, fsr), from the game's log; a log that doesn't say
        // which (older checks, builds that log only the sizes) counts as DLSS, as every run before Intel support did
        public static string Upscaler(object check) { var k = Json.S(Json.At(check, "upscaler"), "kind"); return k == "xess" || k == "fsr" ? k : "dlss"; }

        // the upscaler's mode as the relay names it (its field is still called dlss_mode), from what the game's log showed
        // (null: the log didn't show one)
        public static string Upscale(object check)
        {
            var u = Json.At(check, "upscaler"); if (u == null) return null;
            var mode = (Json.S(u, "mode") ?? "").ToLowerInvariant(); var ratio = Json.N(u, "ratio") ?? 0;
            if (mode == "ultra-quality") return "other";
            if (new[] { "dlaa", "quality", "balanced", "performance", "ultra-performance", "native" }.Contains(mode)) return mode == "native" ? "dlaa" : mode;
            if (ratio >= 0.99) return "dlaa";
            return ratio > 0 ? "other" : null;
        }

        public static Dictionary<string, object> Make(object run, object check, string labId, string saveFingerprint, double[] frameMs = null)
        {
            var pc = Json.At(run, "pc"); var fr = Json.At(run, "frames"); var card = Json.At(run, "gpu_card"); var u = Json.At(check, "upscaler");
            var p = U.Pretty(Json.S(run, "benchmark_build") ?? Json.S(run, "build") ?? "");
            var size = Size(run, check); int w = size?.Item1 ?? 0, h = size?.Item2 ?? 0;
            double? r1(string k) => Json.N(fr, k) is double v ? Math.Round(v, 1) : (double?)null;
            return new Dictionary<string, object>
            {
                ["schema"] = 1, ["lab_id"] = labId, ["lab_version"] = Report.Version,
                ["test"] = (Json.S(run, "route") ?? "") == "" ? "deck-spin" : "camera-flight", ["save_fingerprint"] = saveFingerprint,
                ["width"] = w, ["height"] = h, ["dlss_mode"] = Upscale(check), ["upscaler"] = Upscaler(check), ["rr"] = Json.B(u, "ray_reconstruction"),
                ["build_name"] = p[0], ["build_version"] = p[1], ["build_fingerprint"] = BuildPrint.Of(Json.S(run, "exe") ?? ""),
                // (the card the game drew on, read while it ran; else the PC's main card)
                ["gpu"] = Json.S(card, "name") ?? Json.S(pc, "gpu"), ["gpu_vram_gb"] = Json.N(pc, "gpu_vram_gb"), ["cpu"] = Json.S(pc, "cpu"), ["ram_gb"] = Json.N(pc, "ram_gb"),
                ["driver"] = Json.S(pc, "gpu_driver"), ["windows_build"] = Regex.Match(Json.S(pc, "windows") ?? "", @"\b\d{5}\b").Value,
                ["fps_median"] = r1("fps_median"), ["fps_average"] = r1("fps_average"), ["low_1"] = r1("fps_1pct_low"), ["low_01"] = r1("fps_01pct_low"),
                ["stutters"] = Json.N(fr, "stutters") is double s ? (object)(int)s : null, ["frametime_p99_ms"] = r1("frametime_p99_ms"), ["seconds"] = r1("seconds"),
                // (how long the CPU and the card were busy per frame: what held this PC back)
                ["cpu_busy_ms"] = r1("cpu_busy_ms_median"), ["gpu_busy_ms"] = r1("gpu_busy_ms_median"),
                // (the frame times themselves, as counts per half millisecond: the relay works the summary out again from them)
                ["frame_hist"] = Hist(frameMs),
            };
        }

        // Frame times as [[half-ms bucket, frames], ...], fewest buckets first used; null without frame times (a flight timed before flights were timed by PresentMon).
        public static List<object> Hist(double[] frameMs) => frameMs == null || frameMs.Length == 0 ? null
            : frameMs.GroupBy(m => (int)Math.Min(20000, Math.Floor(m * 2))).OrderBy(g => g.Key).Select(g => (object)new List<object> { g.Key, g.Count() }).ToList();

        // The saved game the test started from, as a short hash of its files: results from different saves are never compared.
        public static string SaveFingerprint(string folder)
        {
            if (!Directory.Exists(folder)) return null;
            using (var sha = SHA256.Create())
            {
                var sb = new StringBuilder();
                foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    using (var s = File.OpenRead(f)) sb.Append(f.Substring(folder.Length).Replace('\\', '/').ToLowerInvariant()).Append('=').Append(BitConverter.ToString(sha.ComputeHash(s))).Append('\n');
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "").Substring(0, 16).ToLowerInvariant();
            }
        }

        // After a timed run (Report.WriteRun): share it when the switch is on, it was a Community test and it is fair. Logs why not.
        public static void FromRun(string dir, string label)
        {
            if (!On) return;
            try { if (!IsCommunityTest(Json.Parse(U.Read(Path.Combine(dir, "run.json"))))) { Log($"not shared {label}: not a Community test"); return; } }
            catch (Exception e) { Diagnostics.Log("community result", e, label); return; }
            Share(dir, label, false);
        }

        // One saved run: null when it was queued (or would be, with dryRun), else why it wasn't. Never throws.
        // The runner calls it after each timed run; the agent's community_share sends runs saved before sharing was on.
        public static string Share(string dir, string label, bool dryRun)
        {
            if (!On) return "Share my benchmark results is off";
            try
            {
                var run = Json.Parse(U.Read(Path.Combine(dir, "run.json"))); var check = Json.Parse(U.Read(Path.Combine(dir, "settings-check.json")));
                var t = PmTable.Load(Path.Combine(dir, "frametimes.csv"));
                var ms = t == null ? null : Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).Where(v => v > 0).ToArray();
                var hz = Regex.Match(Json.S(Json.At(run, "pc"), "display") ?? "", @"at (\d+(\.\d+)?) Hz");
                var why = Why(run, check, ms, hz.Success ? U.D(hz.Groups[1].Value) : 0);
                if (why != null) { if (!dryRun) Log($"not shared {label}: {why}"); return why; }
                if (new[] { Outbox, Sent }.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, label + ".json")).Any()) return "already shared";
                if (dryRun) return null;
                var route = (Json.S(run, "route") ?? "") != "";
                var save = SaveFingerprint(route && Directory.Exists(Path.Combine(Lab.Data, "Route save")) ? Path.Combine(Lab.Data, "Route save") : Lab.BenchSave);
                var r = Make(run, check, BugReport.LabId(), save, ms);
                lock (gate)
                {
                    if (new[] { Outbox, Sent }.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, label + ".json")).Any()) return "already shared";
                    Directory.CreateDirectory(Outbox); U.Write(Path.Combine(Outbox, label + ".json"), Json.Write(r));
                }
                Log($"queued {label}: {Json.S(r, "build_name")} {Json.S(r, "build_version")}, {Json.S(r, "fps_median")} fps");
                System.Threading.Tasks.Task.Run(() => SendPending());
                return null;
            }
            catch (Exception e) { Diagnostics.Log("community result", e, label); return "couldn't read the run: " + e.Message; }
        }

        public static int SendPending()
        {
            int n = 0;
            try
            {
                if (!On || !BugReport.RelayOk(Relay("results")) || !Directory.Exists(Outbox)) return 0;
                lock (gate)
                    foreach (var f in Directory.GetFiles(Outbox, "*.json").OrderBy(File.GetLastWriteTime))
                    {
                        var req = (HttpWebRequest)WebRequest.Create(Relay("results")); req.Method = "POST"; req.ContentType = "application/json"; req.UserAgent = "Leonida-Test-Lab/" + Report.Version; req.Timeout = 15000;
                        var body = Encoding.UTF8.GetBytes(U.Read(f));
                        try
                        {
                            using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                            using (var resp = (HttpWebResponse)req.GetResponse()) { }
                        }
                        catch (WebException e) when (e.Response is HttpWebResponse hr && (int)hr.StatusCode == 400)
                        {   // (refused for good: kept beside the sent ones so it isn't tried again)
                            string why; using (var rd = new StreamReader(hr.GetResponseStream())) why = rd.ReadToEnd();
                            Log($"refused {Path.GetFileName(f)}: {(why.Length > 200 ? why.Substring(0, 200) : why)}");
                        }
                        Directory.CreateDirectory(Sent); var to = Path.Combine(Sent, Path.GetFileName(f)); if (File.Exists(to)) File.Delete(to); File.Move(f, to);
                        Log($"sent {Path.GetFileName(f)}"); n++;
                    }
            }
            catch (Exception e) { Log("send stopped: " + e.Message); }   // (offline or the relay busy: the rest wait for the next run)
            return n;
        }

        // The board's PC rows. Online: fresh, and kept; offline: the last one kept (null if none).
        public static object Board(out string when)
        {
            var keep = Path.Combine(Dir, "board.json"); when = null;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(Relay("board")); req.UserAgent = "Leonida-Test-Lab/" + Report.Version; req.Timeout = 15000;
                string text; using (var resp = (HttpWebResponse)req.GetResponse()) using (var rd = new StreamReader(resp.GetResponseStream())) text = rd.ReadToEnd();
                var o = Json.Parse(text); if (Json.B(o, "ok")) { Directory.CreateDirectory(Dir); U.Write(keep, text); when = "now"; return Json.At(o, "rows"); }
            }
            catch (Exception e) { Log("board: " + e.Message); }
            if (!File.Exists(keep)) return null;
            when = File.GetLastWriteTime(keep).ToString("d MMM HH:mm", U.Inv);
            return Json.At(Json.Parse(U.Read(keep)), "rows");
        }

        // The same setup: test, save, picture, PC parts (card AND processor: a CPU-bound build's number is the processor's) and build.
        public static readonly string[] Setup = { "test", "save_fingerprint", "width", "height", "upscaler", "dlss_mode", "rr", "gpu", "cpu", "build_name", "build_version" };
        public class Row { public Dictionary<string, object> Key = new Dictionary<string, object>(); public int Pcs, Runs; public double Fps, Low1, Low01, FpsMin, FpsMax, Ram; public string LimitedBy, LabVersions; public List<object> PcRows = new List<object>(); }
        // what held it back, from the busy times: the one busy over 15% longer, else both (as the Lab's own boards say)
        public static string LimitedBy(double? cpuMs, double? gpuMs) => cpuMs == null || gpuMs == null || double.IsNaN(cpuMs.Value) || double.IsNaN(gpuMs.Value) ? null : cpuMs > gpuMs * 1.15 ? "CPU" : gpuMs > cpuMs * 1.15 ? "GPU" : "both";
        public static double Median(IEnumerable<double> xs) { var v = xs.OrderBy(x => x).ToArray(); if (v.Length == 0) return double.NaN; int m = v.Length / 2; return v.Length % 2 == 1 ? v[m] : (v[m - 1] + v[m]) / 2; }
        // PC rows (one per PC and setup) -> one row per setup, fastest first: the middle of the PCs, never the best
        // (unconfirmed rows: a new outlier the relay holds until a second PC comes near it; never counted)
        public static List<Row> Group(IEnumerable<object> pcRows) =>
            pcRows.Where(r => !Json.B(r, "unconfirmed")).GroupBy(r => string.Join("\u0001", Setup.Select(k => Json.S(r, k) ?? ""))).Select(g =>
            {
                var x = new Row { Pcs = g.Count(), Runs = g.Sum(r => (int)(Json.N(r, "runs") ?? 1)), PcRows = g.ToList() };
                foreach (var k in Setup) x.Key[k] = Json.At(g.First(), k);
                var f = g.Select(r => Json.N(r, "fps_median") ?? 0).ToList();
                x.Fps = Math.Round(Median(f), 1); x.FpsMin = f.Min(); x.FpsMax = f.Max();
                x.Low1 = Math.Round(Median(g.Select(r => Json.N(r, "low_1") ?? 0)), 1); x.Ram = Median(g.Select(r => Json.N(r, "ram_gb")).Where(v => v != null).Select(v => v.Value));
                x.LimitedBy = LimitedBy(Median(g.Select(r => Json.N(r, "cpu_busy_ms")).Where(v => v != null).Select(v => v.Value)), Median(g.Select(r => Json.N(r, "gpu_busy_ms")).Where(v => v != null).Select(v => v.Value))); x.Low01 = Math.Round(Median(g.Select(r => Json.N(r, "low_01")).Where(v => v != null).Select(v => v.Value)), 1);
                // (the Lab versions the PCs measured with, newest first)
                x.LabVersions = string.Join(", ", g.Select(r => Json.S(r, "lab_version")).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderByDescending(v => Version.TryParse(Regex.Replace(v, @"[^\d.].*$", ""), out var pv) ? pv : new Version(0, 0)));
                return x;
            }).OrderByDescending(r => r.Fps).ToList();

        static void Log(string s) { try { Directory.CreateDirectory(Dir); U.Log(Path.Combine(Dir, "community-log.txt"), $"{DateTime.Now:s} {s}"); } catch { } }
    }
}
