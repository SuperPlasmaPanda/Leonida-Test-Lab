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
        internal static string Refused => Path.Combine(Dir, "refused");   // (the board will never take these: kept, not sent again)
        static string Relay(string path) => BugReport.Relay.TrimEnd('/') + "/" + path;
        static readonly object gate = new object(), sendGate = new object();   // (gate: the outbox's files; sendGate: the sending, so that a slow network never holds up the runner, which adds a run)

        // Frame rates that caps and screens hold a game at.
        static readonly double[] Rates = { 30, 40, 45, 48, 50, 60, 72, 75, 90, 100, 120, 144, 165, 170, 175, 180, 200, 240, 280, 360 };
        public const string CapRx = @"(FRAME_RATE|FRAME_CAP|FPS_LIMIT|FPS_CAP|MAX_FPS)=";
        // A cap value that caps nothing: off, unlimited, 0, or a rate no card reaches (1000 and up: what NoCapLines gives a
        // build that takes no "unlimited"). Shown and compared as "Uncapped" everywhere; a lower cap keeps its number.
        public static bool NoCap(string value)
        {
            var v = (value ?? "").Trim(); if (Regex.IsMatch(v, "^(0|unlimited|off|none)$", RegexOptions.IgnoreCase)) return true;
            return double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1000;
        }
        public static bool CapName(string key) => Regex.IsMatch(key ?? "", "(^|_)" + CapRx.TrimEnd('=') + "$", RegexOptions.IgnoreCase);
        // (a setting's value as it is shown and compared: every way of asking for no cap reads the same)
        public static string Shown(string key, string value) => CapName(key) && NoCap(value) ? "Uncapped" : value;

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

        // No frame cap, by the build's own setting names (env: its prefix, has: does its program know this word): the frame
        // rate "unlimited" where the build takes it, else a cap no card reaches (VODKA takes 1 to 1000, and 0 does not remove
        // its cap); V-sync off; and its frame pacing off where it has one (Beer's default pacing is its cap; the larp family
        // reads any value but smooth and static as its default, which follows the frame rate). Every timed benchmark runs
        // with these (Runner: Uncapped), Community tests too. Whatever a build does with them, Why refuses a run held at a rate.
        public static List<string> NoCapLines(string env, Func<string, bool> has)
        {
            var pack = Engine.All.FirstOrDefault(e => e.Env == env && e.NoCap.Length > 0); if (pack != null) return pack.NoCap.ToList();   // (a pack that says how its build is uncapped)
            var l = new List<string> { env + "FRAME_RATE=" + (has("unlimited") ? "unlimited" : "1000") };
            if (has(env + "VSYNC")) l.Add(env + "VSYNC=0");
            if (has(env + "FRAME_PACING")) l.Add(env + "FRAME_PACING=off");
            return l;
        }

        // The lines the "Community test" tick adds: the no-cap lines, the Lab's card timer out (it costs about 1% fps: board
        // runs are timed without it, as they always were), and COMMUNITY=1, the mark FromRun shares a run by on its own.
        public static List<string> CommunityLines(string env, Func<string, bool> has) =>
            NoCapLines(env, has).Concat(new[] { "TIMER=0", "COMMUNITY=1" }).ToList();

        // run: run.json; check: settings-check.json; frameMs: its frame times (a camera flight's cut to the flight: FlightTrim).
        public const double MinSeconds = 19.5;   // (20 s, less what a frame timer's start and end cost it: tools/report-relay/results.js refuses under this too)
        public static string Why(object run, object check, double[] frameMs, double refreshHz)
        {
            if (run == null) return "no run report";
            if (!Json.B(run, "counted")) return "the Lab didn't count this run" + (Json.S(run, "integrity_issue") is { Length: > 0 } not ? ": " + not : "");
            var fr = Json.At(run, "frames"); var fps = Json.N(fr, "fps_median"); var low = Json.N(fr, "fps_1pct_low");
            if (fps == null || low == null) return "no frame numbers";
            // (the board takes 20 s or more, as its relay checks: a shorter run was sent and refused there, 21 Dec 2026)
            if (Json.N(fr, "seconds") is double secs && secs < MinSeconds) return $"timed for {secs:0.#} s (the board takes 20 s or more)";
            if ((Json.S(run, "route") ?? "") != "" && !(Json.S(Json.At(run, "measurement"), "key") ?? "").StartsWith(Measurement.Flight + "/")) return "flown before Test Lab 3.0.1: its fps reads too high";
            if (VersionOf(run) == "") return "the build's name has no version in it (such as 1.2.0): the board needs one";
            if (check == null) return "no settings check";
            var bad = Json.L(check, "items").Where(i => Json.At(i, "ok") is bool b && !b).Select(i => Json.S(i, "name")).ToList();
            if (bad.Count > 0) return "the game's log shows " + string.Join(", ", bad) + " didn't apply";
            if (Upscale(check) == null) return "can't tell the upscaler's mode from the game's log";
            if (Upscaler(run, check) == null) return "can't tell from the game's log which upscaler made the picture (FSR or XeSS)";
            var asked = Asked(run); var u = Json.At(check, "upscaler"); int lw = (int)(Json.N(u, "output_width") ?? 0), lh = (int)(Json.N(u, "output_height") ?? 0);
            if (asked != null && lw > 0 && (asked.Item1 != lw || asked.Item2 != lh)) return $"the game's log shows {lw}x{lh}, not the {asked.Item1}x{asked.Item2} it was set to";
            if (Size(run, check) == null) return "can't tell the picture size from the game's log";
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

        // The picture size the game drew at, from the game's own log only: what a run asked for proves nothing (a build can
        // ignore its switches, as CNF 1.0.9 ignores its LARP_ ones), nor does the monitor's size. null: the log doesn't show it.
        public static Tuple<int, int> Size(object run, object check)
        {
            var u = Json.At(check, "upscaler"); int w = (int)(Json.N(u, "output_width") ?? 0), h = (int)(Json.N(u, "output_height") ?? 0);
            return w > 0 && h > 0 ? Tuple.Create(w, h) : null;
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

        // A Community test: the run had COMMUNITY=1 (Run a test > Community test; run.json "community"). Only these go out on their own; other runs
        // (experiments, hook tests, capped tests) only when the person sends them (agent community_share). Not the no-cap line:
        // every timed benchmark has that now.
        public static bool IsCommunityTest(object run) => Json.B(run, "community");

        // which upscaler made the picture, as the relay names it (dlss, xess, fsr), from the game's log; a log that doesn't say
        // which (older checks, builds that log only the sizes) counts as DLSS, as every run before Intel support did: but never on
        // an AMD or Intel card, which cannot run DLSS (null: not known, and not shared: Why)
        public static string Upscaler(object run, object check)
        {
            var k = Json.S(Json.At(check, "upscaler"), "kind"); if (k == "xess" || k == "fsr") return k;
            var maker = Json.S(Json.At(run, "gpu_card"), "maker"); return maker == "amd" || maker == "intel" ? null : "dlss";
        }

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

        // The version the board shows a build under, from its name; "": the name has none, and the board refuses such a result.
        static string VersionOf(object run) => U.Pretty(Json.S(run, "benchmark_build") ?? Json.S(run, "build") ?? "")[1];
        // The Lab that measured the run, not the one that sends it: community_share also sends runs from earlier versions, which measured in other ways.
        static string MeasuredBy(object run) => Json.S(run, "test_lab_version") is string v && Regex.IsMatch(v, @"^\d+\.\d+\.\d+$") ? v : Report.Version;
        public static Dictionary<string, object> Make(object run, object check, string labId, string saveFingerprint, double[] frameMs = null)
        {
            var pc = Json.At(run, "pc"); var fr = Json.At(run, "frames"); var card = Json.At(run, "gpu_card"); var u = Json.At(check, "upscaler");
            var p = U.Pretty(Json.S(run, "benchmark_build") ?? Json.S(run, "build") ?? "");
            var size = Size(run, check); int w = size?.Item1 ?? 0, h = size?.Item2 ?? 0;
            // (the PC's facts are of its main card: a game that drew on another one is sent with that card's memory and driver)
            var other = Json.S(card, "name") is { Length: > 0 } drew && drew != Json.S(pc, "gpu") ? card : null;
            double? r1(string k) => Json.N(fr, k) is double v ? Math.Round(v, 1) : (double?)null;
            var up = new Dictionary<string, object>
            {
                ["schema"] = 1, ["lab_id"] = labId, ["lab_version"] = MeasuredBy(run), ["system"] = OwnSystem,
                ["test"] = (Json.S(run, "route") ?? "") == "" ? "deck-spin" : "camera-flight", ["save_fingerprint"] = saveFingerprint,
                ["width"] = w, ["height"] = h, ["dlss_mode"] = Upscale(check), ["upscaler"] = Upscaler(run, check), ["rr"] = Json.B(u, "ray_reconstruction"),
                ["build_name"] = p[0], ["build_version"] = p[1], ["build_fingerprint"] = Json.S(run, "build_fingerprint") is { Length: > 0 } print ? print : BuildPrint.Of(Json.S(run, "exe") ?? ""),   // (as it was when tested: it may have been updated since)
                // (the card the game drew on, read while it ran; else the PC's main card)
                ["gpu"] = Json.S(card, "name") ?? Json.S(pc, "gpu"), ["gpu_vram_gb"] = Json.N(other, "vram_mb") is double mb && mb > 0 ? Math.Round(mb / 1024) : Json.N(pc, "gpu_vram_gb"), ["cpu"] = Json.S(pc, "cpu"), ["ram_gb"] = Json.N(pc, "ram_gb"),
                // (windows_build on Linux: the system's name and version, such as "Pop!_OS 26.04")
                ["driver"] = Json.S(other, "driver_windows") is { Length: > 0 } dw ? dw : Json.S(pc, "gpu_driver"), ["windows_build"] = Regex.Match(Json.S(pc, "windows") ?? "", @"\b\d{5}\b") is { Success: true } wb ? wb.Value : Words.SystemOf(pc as IDictionary<string, object> ?? new Dictionary<string, object>()),
                ["fps_median"] = r1("fps_median"), ["fps_average"] = r1("fps_average"), ["low_1"] = r1("fps_1pct_low"), ["low_01"] = r1("fps_01pct_low"),
                ["stutters"] = Json.N(fr, "stutters") is double s ? (object)(int)s : null, ["frametime_p99_ms"] = r1("frametime_p99_ms"), ["seconds"] = r1("seconds"),
                // (how long the CPU and the card were busy per frame: what held this PC back)
                ["cpu_busy_ms"] = r1("cpu_busy_ms_median"), ["gpu_busy_ms"] = r1("gpu_busy_ms_median"),
                // (the frame times themselves, as counts per half millisecond: the relay works the summary out again from them)
                ["frame_hist"] = Hist(frameMs),
            };
            // (what the run changed from its build's defaults: only when it changed something, so a base run's upload is as it was)
            var changes = Changes(run, OwnDefaults(Json.S(run, "exe"))); if (changes.Count > 0) up["changes"] = changes;
            return up;
        }

        // Settings that every board run sets its own way, whatever the build: they are the benchmark itself (no frame cap,
        // V-sync or pacing cap; the picture size and shape; the upscaler, its mode and ray reconstruction; motion blur; no frame
        // generation; no controller or overlay), or where things are on this PC (folders, files, which card). Keys after the prefix.
        const string StandardRx = @"^(?:VKX_)?(FRAME_RATE|FRAME_CAP|FRAME_CAP_SHOWN|FPS_LIMIT|FPS_CAP|MAX_FPS|VSYNC|NO_TEARING|FRAME_PACING|FRAME_PACING_FPS|"
            + @"RESOLUTION|WINDOW_SIZE|WIDTH|HEIGHT|ULTRAWIDE|DISPLAY|FULLSCREEN|WINDOWED|UPSCALER|UPSCALER_SCALE|RENDER_SCALE|DLSS|DLSS_MODE|DLSS_PRESET|RR|DLSS_RR|RAY_RECONSTRUCTION|"
            + @"MOTION_BLUR|FRAME_GENERATION|FG|DLSS_FG|MOTION_FG|DUALSENSE|DS_[A-Z_]+|INPUT_SCRIPT|PAD_[A-Z_]+|CONTROLLER|CONTROLS|MNK_BINDINGS|D3D12_ADAPTER|ADAPTER|KEYS|PERF_OVERLAY|OVERLAY|METRICS|LOG|"
            + @"GAMERTAG|SKIP_BINK|TEXPACK|SHADER_REPLACE|[A-Z_]*_(DIR|PATH|FILE))$";

        // What a run changed from its build's own defaults, beyond the standard benchmark settings: its own game settings
        // (extra_settings; the launcher's are the build's own) that are not standard and not what the build's launcher passes
        // anyway (defaults: KEY=value lines, from a launcher-defaults.txt beside the program when the build has one: its
        // launcher's own settings, for a build whose launcher the Test Lab does not run). why: the run's BOARD_WHY line,
        // "<SETTING>: <reason>; ...". Worked out, never listed by hand, so a change cannot be left off the board. (pure)
        public static List<object> Changes(object run, IEnumerable<string> defaults = null)
        {
            var given = new HashSet<string>((defaults ?? new string[0]).Concat(Json.L(run, "launcher_settings").Select(Convert.ToString)).Select(l => (l ?? "").Trim()), StringComparer.OrdinalIgnoreCase);
            var why = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in (Json.S(run, "board_why") ?? "").Split(';'))
            { var m = Regex.Match(part, @"^\s*([A-Za-z0-9_]+)\s*:\s*(.+?)\s*$"); if (m.Success) why[m.Groups[1].Value] = m.Groups[2].Value; }
            var list = new List<object>();
            foreach (var l in Json.L(run, "extra_settings").Select(Convert.ToString))
            {
                var m = Regex.Match(l ?? "", @"^\s*([A-Z][A-Z0-9]*_)([A-Z0-9_]+)\s*=(.*)$"); if (!m.Success) continue;
                string key = m.Groups[1].Value + m.Groups[2].Value, value = m.Groups[3].Value.Trim();
                if (Regex.IsMatch(m.Groups[2].Value, StandardRx) || given.Contains(key + "=" + value)) continue;
                var c = new Dictionary<string, object> { ["setting"] = key, ["value"] = Public(key, value) };
                if (why.TryGetValue(key, out var w)) c["why"] = Public("", w);
                list.Add(c);
            }
            return list;
        }

        // A setting's value as the public board may show it: a name or an account is "(private)", a folder in it "(path)" (the relay takes no < or >). Not the
        // PC's own names, which could be a word of a setting ("max").
        internal static bool IsPrivate(string key) => Regex.IsMatch(key, "(^|_)(GAMERTAG|NAME|USER|USERNAME|ACCOUNT|XUID|TOKEN|PASSWORD)$");
        static string Public(string key, string value) => IsPrivate(key) ? "(private)" : BugReport.Scrub(value, "", "").Replace('<', '(').Replace('>', ')');

        // What a build does when nothing is set: its pack's own= lines, and its launcher's defaults.
        public static List<string> OwnDefaults(string exe) => LauncherDefaults(exe).Concat(Engine.OfExe(exe)?.Own ?? new string[0]).ToList();
        // A build's launcher defaults (launcher-defaults.txt beside its program, or in the folders above it up to the build's).
        public static List<string> LauncherDefaults(string exe)
        {
            try
            {
                for (var d = Path.GetDirectoryName(exe ?? ""); !string.IsNullOrEmpty(d) && d.Length > Lab.Builds.Length; d = Path.GetDirectoryName(d))
                {
                    var f = Path.Combine(d, "launcher-defaults.txt");
                    if (File.Exists(f)) return U.Lines(f).Select(x => x.Trim()).Where(x => x != "" && !x.StartsWith("#")).ToList();
                }
            }
            catch { }
            return new List<string>();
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
        // boardWhy: a BOARD_WHY line for runs from before it was asked ("<SETTING>: <reason>; ..."), over the run's own
        public static string Share(string dir, string label, bool dryRun, string boardWhy = null)
        {
            if (!On) return "Share my benchmark results is off";
            try
            {
                var run = RunValid.Read(dir); var check = Json.Parse(U.Read(Path.Combine(dir, "settings-check.json")));
                if (!string.IsNullOrWhiteSpace(boardWhy) && run is Dictionary<string, object> rd) rd["board_why"] = boardWhy;
                var t = PmTable.Load(Path.Combine(dir, "frametimes.csv"));
                var ms = t == null ? null : Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).Where(v => v > 0).ToArray();
                var hz = Regex.Match(Json.S(Json.At(run, "pc"), "display") ?? "", @"at (\d+(\.\d+)?) Hz");
                var why = Why(run, check, ms, hz.Success ? U.D(hz.Groups[1].Value) : 0);
                if (why != null) { if (!dryRun) Log($"not shared {label}: {why}"); return why; }
                string had() => File.Exists(Path.Combine(Refused, label + ".json")) ? "the board refused this run before (" + Words.Folder("Data\\Community") + ": community-log.txt says why)" : new[] { Outbox, Sent }.Any(d => File.Exists(Path.Combine(d, label + ".json"))) ? "already shared" : null;
                if (had() is string before) return before;
                if (dryRun) return null;
                var route = (Json.S(run, "route") ?? "") != "";
                // (the save the test was made with; not kept in runs from before 24 Dec 2026: then the one here now)
                var save = Json.S(run, "save_fingerprint") is { Length: > 0 } kept ? kept : SaveFingerprint(route && Directory.Exists(Path.Combine(Lab.Data, "Route save")) ? Path.Combine(Lab.Data, "Route save") : Lab.BenchSave);
                var r = Make(run, check, BugReport.LabId(), save, ms);
                lock (gate)
                {
                    if (had() is string since) return since;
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
                lock (sendGate)
                    foreach (var f in Directory.GetFiles(Outbox, "*.json").OrderBy(File.GetLastWriteTime))
                    {
                        var req = (HttpWebRequest)WebRequest.Create(Relay("results")); req.Method = "POST"; req.ContentType = "application/json"; req.UserAgent = "Leonida-Test-Lab/" + Report.Version; req.Timeout = 15000;
                        var body = Encoding.UTF8.GetBytes(U.Read(f));
                        bool refused = false;
                        try
                        {
                            using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                            using (var resp = (HttpWebResponse)req.GetResponse()) { }
                        }
                        catch (WebException e) when (e.Response is HttpWebResponse hr && (int)hr.StatusCode == 400)
                        {   // (refused for good: kept in a folder of its own, not tried again, and not one of the person's results on the board)
                            string why; using (var rd = new StreamReader(hr.GetResponseStream())) why = rd.ReadToEnd();
                            refused = true; Log($"refused {Path.GetFileName(f)}: {(why.Length > 200 ? why.Substring(0, 200) : why)}");
                        }
                        var to = refused ? Refused : Sent; lock (gate) { Directory.CreateDirectory(to); File.Move(f, Path.Combine(to, Path.GetFileName(f)), true); }
                        if (!refused) { Log($"sent {Path.GetFileName(f)}"); n++; }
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
                var req = (HttpWebRequest)WebRequest.Create(Relay("board?systems=all")); req.UserAgent = "Leonida-Test-Lab/" + Report.Version; req.Timeout = 15000;
                string text; using (var resp = (HttpWebResponse)req.GetResponse()) using (var rd = new StreamReader(resp.GetResponseStream())) text = rd.ReadToEnd();
                var o = Json.Parse(text); if (Json.B(o, "ok")) { Directory.CreateDirectory(Dir); U.Write(keep, text); when = "now"; return Ours(Json.At(o, "rows")); }
            }
            catch (Exception e) { Log("board: " + e.Message); }
            if (!File.Exists(keep)) return null;
            when = File.GetLastWriteTime(keep).ToString("d MMM HH:mm", U.Inv);
            return Ours(Json.At(Json.Parse(U.Read(keep)), "rows"));
        }
        // The system a Lab's results are of. Linux and Windows results are never put on one board: they are measured in
        // different places (PresentMon on Windows, the Lab's Vulkan layer on Linux), so each Lab shows its own system's
        // board. A row with no system is from a Lab before 3.0, which ran on Windows alone.
        public static string OwnSystem => OperatingSystem.IsWindows() ? "windows" : "linux";
        public static string SystemOf(object row) => Json.S(row, "system") is { Length: > 0 } s ? s : "windows";
        public static string SetupValue(object row, string key) => key == "system" ? SystemOf(row) : Json.S(row, key) ?? "";
        internal static object Ours(object rows) => rows is List<object> l ? l.Where(r => SystemOf(r) == OwnSystem).ToList() : rows;

        // The same setup: test, save, picture, PC parts (card AND processor: a CPU-bound build's number is the processor's) and build.
        public static readonly string[] Setup = { "system", "test", "save_fingerprint", "width", "height", "upscaler", "dlss_mode", "rr", "gpu", "cpu", "build_name", "build_version" };
        // What a board row changed from its build's defaults ("changes" from the relay: [{setting, value, why}], the *), and
        // the part of its setup's key they make (settings and values, sorted; "" for a base run): never mixed with base runs.
        public static List<object> ChangesOf(object row) => Json.L(row, "changes").Where(c => Json.S(c, "setting") != null).ToList();
        public static string ChangeKey(object row) => string.Join(" ", ChangesOf(row).Select(c => Json.S(c, "setting") + "=" + Json.S(c, "value")).OrderBy(s => s, StringComparer.Ordinal));
        // "Changed from the build's defaults: A = 1, why; B = 2" (null: none)
        public static string ChangesText(object row) { var c = ChangesOf(row); return c.Count == 0 ? null : "Changed from the build's defaults: " + string.Join("; ", c.Select(x => $"{Json.S(x, "setting")} = {Json.S(x, "value")}" + (Json.S(x, "why") is string w && w != "" ? ", " + w : ""))); }
        public class Row { public Dictionary<string, object> Key = new Dictionary<string, object>(); public int Pcs, Runs; public double Fps, Low1, Low01, FpsMin, FpsMax, Ram; public string LimitedBy, LabVersions; public List<object> PcRows = new List<object>(); public List<Run> RunList = new List<Run>(); }
        public class Run { public string Pc, At, LabVersion; public double Fps; public double? Low1, Low01; public int Of = 1; }
        // what held it back, from the busy times: the one busy over 15% longer, else both (as the Lab's own boards say)
        public static string LimitedBy(double? cpuMs, double? gpuMs) => cpuMs == null || gpuMs == null || double.IsNaN(cpuMs.Value) || double.IsNaN(gpuMs.Value) ? null : cpuMs > gpuMs * 1.15 ? "CPU" : gpuMs > cpuMs * 1.15 ? "GPU" : "both";
        public static double Median(IEnumerable<double> xs) { var v = xs.OrderBy(x => x).ToArray(); if (v.Length == 0) return double.NaN; int m = v.Length / 2; return v.Length % 2 == 1 ? v[m] : (v[m - 1] + v[m]) / 2; }
        // Every run behind a PC's row, newest first: the relay's "all" list (22 Dec 2026). A feed without it gives the PC's own
        // number once, standing for its runs (Of), as the website does.
        public static List<Run> RunsOf(object pcRow)
        {
            var pc = Json.S(pcRow, "pc"); var all = Json.L(pcRow, "all").Where(x => Json.N(x, "fps_median") != null).ToList();
            if (all.Count > 0) return all.Select(x => new Run { Pc = pc, At = Json.S(x, "at"), LabVersion = Json.S(x, "lab_version"), Fps = Json.N(x, "fps_median").Value, Low1 = Json.N(x, "low_1"), Low01 = Json.N(x, "low_01") }).ToList();
            return new List<Run> { new Run { Pc = pc, At = Json.S(pcRow, "last"), LabVersion = Json.S(pcRow, "lab_version"), Fps = Json.N(pcRow, "fps_median") ?? 0, Low1 = Json.N(pcRow, "low_1"), Low01 = Json.N(pcRow, "low_01"), Of = (int)(Json.N(pcRow, "runs") ?? 1) } };
        }
        // A PC's number: the average of the runs it lists, else the one the relay sends for it.
        static double? PcValue(object pcRow, string k) { var v = Json.L(pcRow, "all").Select(x => Json.N(x, k)).Where(x => x != null).Select(x => x.Value).ToList(); return v.Count > 0 ? v.Average() : Json.N(pcRow, k); }
        // The average of every run of the PCs' rows, each run once (a PC's number weighed by how many runs it stands for): what
        // the website's rows show. null: no PC has the number.
        public static double? RunAverage(IEnumerable<object> pcRows, string k)
        {
            double sum = 0, w = 0;
            foreach (var r in pcRows) { var v = PcValue(r, k); if (v == null) continue; double n = Math.Max(1, Json.N(r, "runs") ?? 1); sum += v.Value * n; w += n; }
            return w > 0 ? sum / w : (double?)null;
        }
        // A number to its tenth as it is written ("0.0", what the website's toFixed(1) gives): 32.85 is 32.9. Math.Round would
        // give 32.8 there (it rounds a half to the even tenth), and the Lab and the website would differ by 0.1.
        public static double Tenth(double v) => double.IsNaN(v) || double.IsInfinity(v) ? v : double.Parse(v.ToString("0.0", U.Inv), U.Inv);
        // PC rows (one per PC and setup) -> one row per setup, fastest first: the average of every run in it, as the website
        // shows it (Max, 22 Dec 2026; it was the middle PC). RAM stays the middle PC's.
        // (unconfirmed rows: a new outlier the relay holds until a second PC comes near it; never counted)
        public static List<Row> Group(IEnumerable<object> pcRows) =>
            pcRows.Where(r => !Json.B(r, "unconfirmed")).GroupBy(r => string.Join("\u0001", Setup.Select(k => SetupValue(r, k)).Concat(new[] { ChangeKey(r) }))).Select(g =>
            {
                var x = new Row { Pcs = g.Count(), Runs = g.Sum(r => (int)(Json.N(r, "runs") ?? 1)), PcRows = g.ToList() };
                foreach (var k in Setup) x.Key[k] = Json.At(g.First(), k);
                x.Key["changes"] = ChangesOf(g.First());
                x.RunList = g.SelectMany(RunsOf).ToList(); var f = x.RunList.Select(r => r.Fps).ToList();
                x.Fps = Tenth(RunAverage(g, "fps_median") ?? 0); x.FpsMin = f.Min(); x.FpsMax = f.Max();
                x.Low1 = Tenth(RunAverage(g, "low_1") ?? 0); x.Ram = Median(g.Select(r => Json.N(r, "ram_gb")).Where(v => v != null).Select(v => v.Value));
                x.LimitedBy = LimitedBy(RunAverage(g, "cpu_busy_ms"), RunAverage(g, "gpu_busy_ms")); x.Low01 = Tenth(RunAverage(g, "low_01") ?? double.NaN);
                // (the Lab versions the PCs measured with, newest first)
                x.LabVersions = string.Join(", ", g.Select(r => Json.S(r, "lab_version")).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderByDescending(v => Version.TryParse(Regex.Replace(v, @"[^\d.].*$", ""), out var pv) ? pv : new Version(0, 0)));
                return x;
            }).OrderByDescending(r => r.Fps).ToList();

        static void Log(string s) { try { Directory.CreateDirectory(Dir); U.Log(Path.Combine(Dir, "community-log.txt"), $"{DateTime.Now:s} {s}"); } catch { } }
    }
}
