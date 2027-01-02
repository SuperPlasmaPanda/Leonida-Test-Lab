// Community results: the Lab's half of the community board (design: docs/superpowers/specs/2026-12-20-community-board-design.md).
// No window code here: the runner calls FromRun after each timed run, the COMMUNITY tab calls Board.
//   On / Answer    the person's answer to "Share your test results?" (ShareResults= in Settings.txt); until there is one, nothing is sent by itself
//   Waiting        the runs that would have been shared before there was an answer (Community\waiting.txt)
//   Why            may this run be shared? null: yes; else the reason it may not (pure, tested by CommunityChecks)
//   Pinned         were the frames held at one rate (a cap or V-sync)? the rate, or null (pure)
//   Make           the upload: PC parts, build, setup, numbers. Nothing else (pure)
//   FromRun/Share  Why + Make + outbox, then a send in the background. Never throws.
//   SendPending    posts the outbox to <relay>/results
//   Board          GET <relay>/board (one row per PC and setup, and the leaderboard worked out), kept in Community\board.json for when offline
//   Group          PC rows -> the leaderboard's rows, each as the relay worked it out (tools/report-relay/board.js), as on the website (pure)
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
        public static bool On => !Report.Preview && Lab.Get("ShareResults", "0") == "1";
        // (written only when a person answers the question or presses the box in Settings: without it nobody chose yet)
        public static bool Answered => Lab.Get("ShareResults", "") is "0" or "1";
        static string dir;   // (another folder: only the self-checks')
        public static string Dir { get => dir ?? Path.Combine(Lab.Data, "Community"); internal set => dir = value; }
        public static string Outbox => Path.Combine(Dir, "outbox");
        public static string Sent => Path.Combine(Dir, "sent");
        internal static string Refused => Path.Combine(Dir, "refused");   // (the board will never take these: kept, not sent again)
        static string Relay(string path) => BugReport.Relay.TrimEnd('/') + "/" + path;
        static readonly object gate = new object(), sendGate = new object();   // (gate: the outbox's files; sendGate: the sending, so that a slow network never holds up the runner, which adds a run)

        // Frame rates that caps and screens hold a game at.
        static readonly double[] Rates = { 30, 40, 45, 48, 50, 60, 72, 75, 90, 100, 120, 144, 165, 170, 175, 180, 200, 240, 280, 360 };
        public const string CapRx = SettingName.CapWords + "=";
        // A cap value that caps nothing: off, unlimited, 0, or a rate no card reaches (1000 and up: what NoCapLines gives a
        // build). Shown and compared as "Uncapped" everywhere; a lower cap keeps its number.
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

        // No frame cap, by the build's own setting names (env: its prefix, has: does its program know this word): a cap no card
        // reaches; V-sync off; and its frame pacing off where it has one (Beer's default pacing is its cap; the larp family
        // reads any value but smooth and static as its default, which follows the frame rate). Every timed benchmark runs
        // with these (Runner: Uncapped), Community tests too. Whatever a build does with them, Why refuses a run held at a rate.
        // The number, never a word: every build read so far takes 1 to 1000. Most refuse "unlimited" and 0 and stay at 30 fps (LarpCity, Mandy,
        // Hustler and what is made from it, Tequila), Phantom's Native reads "unlimited" as 240, and those that take the word make it 1000. What a
        // program says of a refused value doesn't tell which one it is: LarpCity 1.4.2 says it in words of its own.
        public const string Uncapped = "1000";
        // "Off" picked in Play also turns off a second limit the build sets by itself (LarpSandwich 0.2.3: just below the screen's refresh rate). One the player named stays.
        internal static void OffIsOff(string env, Func<string, bool> has, IDictionary<string, string> set)
        {
            if (set.TryGetValue(env + "FRAME_RATE", out var rate) && !string.IsNullOrEmpty(rate) && NoCap(rate) && !set.ContainsKey(env + "FRAME_CAP_AUTO") && has(env + "FRAME_CAP_AUTO")) set[env + "FRAME_CAP_AUTO"] = "off";
        }
        public static List<string> NoCapLines(string env, Func<string, bool> has)
        {
            var pack = Engine.All.FirstOrDefault(e => e.Env == env && e.NoCap.Length > 0); if (pack != null) return pack.NoCap.ToList();   // (a pack that says how its build is uncapped)
            var l = new List<string>(); if (Engine.All.Any(e => e.Env == env && OwnHome.CapsItself(e))) return l;   // (its cap is a line of its settings file, at its highest: the pack's ini)
            if (!CapFile.Is(env, has)) l.Add(env + "FRAME_RATE=" + Uncapped);   // (its cap is in a file: CapFile.cs)
            if (has(env + "FRAME_CAP_AUTO")) l.Add(env + "FRAME_CAP_AUTO=off");   // (LarpSandwich 0.2.3: a second limit just below the screen's refresh rate, on by itself)
            if (has(env + "VSYNC")) l.Add(env + "VSYNC=0");
            if (has(env + "FRAME_PACING")) l.Add(env + "FRAME_PACING=off");
            return l;
        }

        // The lines the "Community test" tick adds: the no-cap lines, the Lab's card timer out (it costs about 2% fps: board
        // runs are timed without it, as they always were), and COMMUNITY=1, the mark FromRun shares a run by on its own.
        public static List<string> CommunityLines(string env, Func<string, bool> has) =>
            NoCapLines(env, has).Concat(new[] { "TIMER=0", "COMMUNITY=1" }).ToList();

        // run: run.json; check: settings-check.json; frameMs: its frame times (a camera flight's cut to the flight: FlightTrim).
        public const double MinSeconds = 19.5;   // (20 s, less what a frame timer's start and end cost it: tools/report-relay/results.js refuses under this too)
        const int MaxChanges = 60;   // (as results.js MAX_CHANGES)
        const int MaxText = 60;   // (a changed setting's value and its reason: tools/report-relay/results.js checkChanges)
        // What keeps a test off the board whatever comes out of it; null: nothing. Known before it is run, so it is said then too (BenchmarkPreflight.cs).
        // seconds: null when not known (a flight's before it is flown). version: the build's; null: not known yet (it is still to be downloaded).
        internal static string NotOnBoard(bool seriesS, string route, double? seconds, string version)
        {
            // (the board takes 20 s or more, as its relay checks: a shorter run was sent and refused there, 21 Dec 2026)
            if (seconds < MinSeconds) return $"timed for {seconds:0.#} s (the board takes 20 s or more)";
            // (the board has one place for a build and a PC: a Series S run would be averaged with the Series X ones)
            if (seriesS) return "run as Series S: the board is for Series X";
            if (LockedTest.IsBenchmark(route)) return version == "" ? NoVersion : null;
            // (the board has one camera flight: another route's fps would stand between its results)
            if (route?.Trim() is { Length: > 0 } flown && !Path.GetFileNameWithoutExtension(flown).Equals(LockedTest.Flight, StringComparison.OrdinalIgnoreCase)) return $"another camera flight ({RouteBench.Shown(flown)}) than the board's";
            return version == "" ? NoVersion : null;
        }
        const string NoVersion = "the build's name has no version in it (such as 1.2.0): the board needs one";
        public static string Why(object run, object check, double[] frameMs, double refreshHz)
        {
            if (run == null) return "no run report";
            if (Json.B(run, "preview") || Report.Preview) return "a test in a preview of the Lab";   // (also later, in a released one: the tests can have changed since)
            if (!Json.B(run, "counted")) return "the Lab didn't count this run" + (Json.S(run, "integrity_issue") is { Length: > 0 } not ? ": " + not : "");
            var fr = Json.At(run, "frames"); var fps = Json.N(fr, "fps_median"); var low = Json.N(fr, "fps_1pct_low");
            if (fps == null || low == null) return "no frame numbers";
            if (Json.B(run, "locked_try")) return "a try of the locked test where it isn't known to work yet (LOCKED=1)";
            if (NotOnBoard(Json.S(run, "console") == "Series S", Json.S(run, "route"), Json.N(fr, "seconds"), VersionOf(run)) is string never) return never;
            if ((Json.S(run, "route") ?? "") != "" && !Measurement.Sound(Json.S(Json.At(run, "measurement"), "key"))) return "flown before Test Lab 3.0.1: its fps reads too high";
            if (LockedTest.IsBenchmark(Json.S(run, "route")) && (Json.L(run, "places") is var parts && parts.Count < 2 || parts.Any(p => !(Json.N(p, "seconds") >= MinSeconds)))) return "a part of the benchmark was cut short, or its own numbers are missing";
            if (check == null) return "no settings check";
            var bad = Json.L(check, "items").Where(i => Json.At(i, "ok") is bool b && !b).Select(i => Json.S(i, "name")).ToList();
            var changed = Changes(run, OwnDefaults(Json.S(run, "exe"))); if (changed.Count > MaxChanges) return $"{changed.Count} settings were changed (the board takes {MaxChanges})";
            if (changed.FirstOrDefault(c => Json.S(c, "setting").Length > MaxText) is object named) return $"the setting's name {Json.S(named, "setting")} is longer than the board takes ({MaxText} letters)";
            foreach (var c in changed) foreach (var k in new[] { "value", "why" }) if (Json.S(c, k)?.Length > MaxText) return $"the {(k == "why" ? "reason" : "value")} given for {Json.S(c, "setting")} is longer than the board takes ({MaxText} letters)";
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
            // (the benchmark: each part for itself. Three held at 60 and two slower ones average to no cap's rate)
            // (at least two at the same rate: a steady part comes near one of the many rates by itself)
            var own = Json.L(run, "places");
            if (LockedTest.IsBenchmark(Json.S(run, "route")) && FlightPlaces.Ranges(frameMs, own) is var at && at.Count == own.Count)
                p = at.Select((r, i) => Json.N(own[i], "fps_median") is double f && f > 0 ? Pinned(f, frameMs.Skip(r.From).Take(r.To - r.From).ToArray(), refreshHz) : null)
                    .Where(r => r != null).GroupBy(r => r).Where(g => g.Count() > 1).Select(g => g.Key).FirstOrDefault();
            if (p != null) return $"frames held at {p:0} fps (a frame cap or V-sync)";
            // (without blur is part of the locked test; its emptier streets make it no result of an older version either)
            if ((LockedTest.Was(run) || LockedTest.IsBenchmark(Json.S(run, "route"))) && TestBlur.Of(run) != "off") return "motion blur was on: the board's test has it off";
            if (RunTools.Slowing(Json.S(run, "tool_set")) is { Length: > 0 } slow) return $"recorded with {slow}: captures make a run slower";
            if (TimerOn(run)) return "the card timer was on: it costs about 2% fps";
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
        static string VersionOf(object run) => VersionIn(BuildProgram.NameOf(run) ?? "");
        internal static string VersionIn(string name) { return Named(Regex.Replace(name, @" \([^)]*\)$", ""))[1] == "" ? "" : Named(name)[1]; }   // (a second program or path tracing is no version)
        // A build's name and version for the board. One the person renamed keeps its version: from the new name if that has one ("Bloody
        // GeForce 1.0.2"), else from the build's own.
        internal static string[] Named(string name)
        {
            var given = U.Pretty(name); if (given[1] != "" && given[0] == U.Pretty(name, false)[0]) return given;
            var own = U.Pretty(name, false); if (given[0] == own[0]) return own;
            var said = U.Pretty(given[0], false); var tail = Regex.Match(name ?? "", @"\(([^)]*)\)$").Groups[1].Value;
            return said[1] != "" ? new[] { said[0], tail == "" ? said[1] : said[1] + " · " + tail } : new[] { given[0], own[1] };
        }
        // The Lab that measured the run, not the one that sends it: community_share also sends runs from earlier versions, which measured in other ways.
        static string MeasuredBy(object run) => Json.S(run, "test_lab_version") is string v && Regex.IsMatch(v, @"^\d+\.\d+\.\d+$") ? v : Report.Version;
        public static Dictionary<string, object> Make(object run, object check, string labId, string saveFingerprint, double[] frameMs = null)
        {
            var pc = Json.At(run, "pc"); var fr = Json.At(run, "frames"); var card = Json.At(run, "gpu_card"); var u = Json.At(check, "upscaler");
            var p = Named(BuildProgram.NameOf(run) ?? "");
            var size = Size(run, check); int w = size?.Item1 ?? 0, h = size?.Item2 ?? 0;
            // (the PC's facts are of its main card: a game that drew on another one is sent with that card's memory and driver)
            var other = Json.S(card, "name") is { Length: > 0 } drew && drew != Json.S(pc, "gpu") ? card : null;
            double? r1(string k) => Json.N(fr, k) is double v ? Tenth(v) : (double?)null;   // (as the window rounds it)
            var up = new Dictionary<string, object>
            {
                ["schema"] = 1, ["lab_id"] = labId, ["lab_version"] = MeasuredBy(run), ["system"] = OwnSystem,
                ["test"] = RouteBench.BoardTest(Json.S(run, "route")), ["save_fingerprint"] = saveFingerprint,
                ["width"] = w, ["height"] = h, ["dlss_mode"] = Upscale(check), ["upscaler"] = Upscaler(run, check), ["rr"] = Json.B(u, "ray_reconstruction"),
                ["build_name"] = NoName(p[0]), ["build_version"] = BugReport.ScrubVersion(p[1]).Replace('<', '(').Replace('>', ')'), ["build_fingerprint"] = Json.S(run, "build_fingerprint") is { Length: > 0 } print ? print : BuildPrint.Of(Json.S(run, "exe") ?? ""),   // (as it was when tested: it may have been updated since)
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
            if ((string)up["test"] == "benchmark") { up["parts"] = Parts(run, frameMs); up.Remove("frame_hist"); }
            if (LockedTest.Was(run)) up["locked"] = true;   // (without it the board has it as the older version of the test)
            if (TestBlur.Of(run) == "off") up["motion_blur"] = "off";   // (without it: with blur, or not known)
            var changes = Changes(run, OwnDefaults(Json.S(run, "exe")), (string)up["dlss_mode"] == "other"); if (changes.Count > 0) up["changes"] = changes;
            return up;
        }

        // Settings that every board run sets its own way, whatever the build: they are the benchmark itself (no frame cap,
        // V-sync or pacing cap; the picture size and shape; the upscaler, its mode and ray reconstruction; motion blur; no frame
        // generation; no controller or overlay), or where things are on this PC (folders, files, which card). Keys after the prefix.
        const string StandardRx = @"^(?:VKX_)?(FRAME_RATE|FRAME_CAP|FRAME_CAP_SHOWN|FPS_LIMIT|FPS_CAP|MAX_FPS|VSYNC|NO_TEARING|FRAME_PACING|FRAME_PACING_FPS|"
            + @"RESOLUTION|WINDOW_SIZE|WIDTH|HEIGHT|ULTRAWIDE|DISPLAY|FULLSCREEN|WINDOWED|UPSCALER|UPSCALER_SCALE|RENDER_SCALE|DLSS|DLSS_MODE|DLSS_PRESET|RR|DLSS_RR|RAY_RECONSTRUCTION|"
            + @"MOTION_BLUR|FRAME_GENERATION|FG|DLSS_FG|MOTION_FG|DUALSENSE|DS_[A-Z_]+|INPUT_SCRIPT|PAD_[A-Z_]+|CONTROLLER|CONTROLS|MNK_BINDINGS|MIXED_INPUT|PROMPTS|OVERLAY_PAD_CHORD|D3D12_ADAPTER|ADAPTER|KEYS|PERF_OVERLAY|OVERLAY|METRICS|LOG|"
            + @"GAMERTAG|SKIP_BINK|TEXPACK|SHADER_REPLACE|[A-Z_]*_(DIR|PATH|FILE))$";

        // Extras no build has on by itself: asked off, they are as they were.
        const string OffAnyway = "^(RR_RAW|HDR|RT_EXPERIMENTAL)$";
        // A setting's value by what it means: off, false and 0 are one, and 0.5 is 0.50.
        static string Meant(string value)
        {
            var v = (value ?? "").Trim().ToLowerInvariant();
            return Regex.IsMatch(v, "^(off|false|no)$") ? "0" : Regex.IsMatch(v, "^(on|true|yes)$") ? "1" : Regex.IsMatch(v, @"^-?\d+(\.\d+)?$") && U.TryD(v, out var n) ? n.ToString("0.######", U.Inv) : v;
        }

        // Why a setting was changed, when a preset did it: "preset PS5 Pro V2". BOARD_WHY's "PRESET: <name>" names one that is not the Lab's own.
        const string PresetIs = "preset ";
        // What a run changed from its build's own defaults, beyond the standard benchmark settings: its own game settings
        // (extra_settings; the launcher's are the build's own) that are not standard and not what the build's launcher passes
        // anyway (defaults: KEY=value lines, from a launcher-defaults.txt beside the program when the build has one: its
        // launcher's own settings, for a build whose launcher the Test Lab does not run). why: the run's BOARD_WHY line,
        // "<SETTING>: <reason>; ...". Worked out, never listed by hand, so a change cannot be left off the board. (pure)
        // ownScale: the picture was drawn at a scale that is none of the upscaler's named modes. Then the scale tells the runs apart: 40% and 80% are both "other".
        const string ScaleRx = "^(?:VKX_)?(UPSCALER_SCALE|RENDER_SCALE)$";
        public static List<object> Changes(object run, IEnumerable<string> defaults = null, bool ownScale = false)
        {
            string same(string l) { var kv = (l ?? "").Split(new[] { '=' }, 2); return kv.Length == 2 ? kv[0].Trim() + "=" + Meant(kv[1]) : (l ?? "").Trim(); }
            string keyOf(string l) => (l ?? "").Split('=')[0].Trim();
            // (a launcher's value that is another than the build's stated default is a choice made in that launcher: nativ64 on "high", whose own is medium)
            var own = (defaults ?? new string[0]).ToList(); var stated = new HashSet<string>(own.Select(keyOf), StringComparer.OrdinalIgnoreCase); var ownSame = new HashSet<string>(own.Select(same), StringComparer.OrdinalIgnoreCase);
            var launcher = Json.L(run, "launcher_settings").Select(Convert.ToString).ToList(); var chosen = launcher.Where(l => stated.Contains(keyOf(l)) && !ownSame.Contains(same(l))).ToList();
            var given = new HashSet<string>(own.Concat(launcher.Except(chosen)).Select(same), StringComparer.OrdinalIgnoreCase);
            var why = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in (Json.S(run, "board_why") ?? "").Split(';'))
            { var m = Regex.Match(part, @"^\s*([A-Za-z0-9_]+)\s*:\s*(.+?)\s*$"); if (m.Success) why[m.Groups[1].Value] = m.Groups[2].Value; }
            // (a preset: its name stands for all its settings on the board, which has them behind it)
            var preset = why.TryGetValue("PRESET", out var named) ? named : Json.S(run, "benchmark_preset"); preset = string.IsNullOrWhiteSpace(preset) ? null : Public("", preset.Trim()); if (preset?.Length > 60 - PresetIs.Length) preset = preset.Substring(0, 60 - PresetIs.Length).Trim();
            var list = new List<object>();
            foreach (var l in chosen.Concat(Json.L(run, "extra_settings").Select(Convert.ToString)))
            {
                var m = Regex.Match(l ?? "", @"^\s*([A-Z][A-Z0-9]*_)([A-Z0-9_]+)\s*=(.*)$"); if (!m.Success) continue;
                string key = m.Groups[1].Value + m.Groups[2].Value, value = m.Groups[3].Value.Trim();
                list.RemoveAll(o => Json.S(o, "setting") == key);   // (given twice: the game gets the last one, and the relay takes a setting once)
                if (Regex.IsMatch(m.Groups[2].Value, StandardRx) && !(ownScale && Regex.IsMatch(m.Groups[2].Value, ScaleRx)) || given.Contains(same(key + "=" + value)) || (Regex.IsMatch(m.Groups[2].Value, OffAnyway) && Meant(value) == "0")) continue;
                var c = new Dictionary<string, object> { ["setting"] = key, ["value"] = OneSpace(Public(key, value)) };
                if (why.TryGetValue(key, out var w)) c["why"] = OneSpace(Public("", w)); else if (preset != null) c["why"] = PresetIs + preset;
                list.Add(c);
            }
            return list;
        }

        // A setting's value as the public board may show it: a name or an account is "(private)", a folder in it "(path)" (the relay takes no < or >). Not the
        // PC's own names, which could be a word of a setting ("max").
        static string OneSpace(string s) => Regex.Replace(s, @"\s+", " ").Trim();   // (as the relay writes it: it refuses the run otherwise)
        // (a build's name comes from its folder, which can have the person's name in it)
        static string NoName(string s) => BugReport.Scrub(s ?? "").Replace('<', '(').Replace('>', ')');
        internal static bool IsPrivate(string key) => Regex.IsMatch(key, "(^|_)(GAMERTAG|NAME|USER|USERNAME|ACCOUNT|XUID|TOKEN|PASSWORD)$");
        static string Public(string key, string value) => IsPrivate(key) ? "(private)" : BugReport.ScrubValue(value).Replace('<', '(').Replace('>', ')');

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
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return new List<string>();
        }

        // Frame times as [[half-ms bucket, frames], ...], fewest buckets first used; null without frame times (a flight timed before flights were timed by PresentMon).
        // The benchmark's parts, each with its own numbers and frame times (the run's own, one part after the other).
        static List<object> Parts(object run, double[] frameMs)
        {
            int from = 0;
            return Json.L(run, "places").Select(p =>
            {
                double? r1(string k) => Json.N(p, k) is double v ? Tenth(v) : (double?)null; int n = (int)(Json.N(p, "frames") ?? 0);
                var part = new Dictionary<string, object> { ["name"] = Json.S(p, "name"), ["seconds"] = r1("seconds"), ["fps_median"] = r1("fps_median"), ["low_1"] = r1("fps_1pct_low"), ["low_01"] = r1("fps_01pct_low"), ["frame_hist"] = Hist(frameMs?.Skip(from).Take(n).ToArray()) };
                from += n; return (object)part;
            }).ToList();
        }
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

        static string WaitingFile => Path.Combine(Dir, "waiting.txt");
        internal static List<string> Waiting() { lock (gate) return U.Lines(WaitingFile).Select(l => l.Trim()).Where(l => l != "").Distinct().ToList(); }
        // Is there a run to ask about? Read from the disk at the start (LookForWaiting, on a worker), then kept: the window's timer asks this.
        internal static volatile bool SomethingWaits;
        internal static void LookForWaiting() => SomethingWaits = !Answered && Waiting().Count > 0;
        static void Wait(string label)
        {
            lock (gate) if (!Waiting().Contains(label)) { Directory.CreateDirectory(Dir); File.AppendAllText(WaitingFile, label + "\r\n"); }
            Log($"waits for an answer {label}: sharing was not chosen yet"); SomethingWaits = true;
        }
        // The person's answer, for the runs that wait and all later ones. FollowAnswer sends them, on the thread it is called on; it goes
        // by the setting as it is then, so of two answers soon after each other the last one counts.
        internal static void Answer(bool share) { Lab.Set("ShareResults", share ? "1" : "0"); }
        internal static void FollowAnswer()
        {
            if (!Answered) return; List<string> waited; lock (gate) { waited = Waiting(); File.Delete(WaitingFile); } SomethingWaits = false;
            foreach (var label in waited) if (Report.RunDir(label) is string dir) Share(dir, label, false);
            SendPending();
        }
        // What is sent for a run (for the question's "See what is sent"), its long list of frame times on one line; null: it can't be read any more.
        internal static string Upload(string label)
        {
            if (!(Report.RunDir(label) is string dir)) return null;
            var run = RunValid.Read(dir); return Regex.Replace(Json.Write(Make(run, CheckOf(dir), BugReport.LabId(), SaveOf(run), FrameMs(dir))), @"\[\s*\[[\d\s,\[\]]*\]", list => Regex.Replace(list.Value, @"\s+", ""));
        }
        // Where a run is on its way to the board, in words; null: it was not shared.
        internal static string WhereItIs(string label) => Report.Preview ? "This is a preview: its results stay on this PC." : File.Exists(Path.Combine(Sent, label + ".json")) ? "Shared on the results website." : File.Exists(Path.Combine(Outbox, label + ".json")) ? "On its way to the results website." : null;

        // After a timed run (Report.WriteRun): share it when the person chose to, it was a Community test and it is fair. Logs why not.
        // Nobody chose yet: a run that would go waits for the answer (Trail.cs asks).
        public static void FromRun(string dir, string label)
        {
            if (!On && Answered) return;
            try { if (!IsCommunityTest(Json.Parse(U.Read(Path.Combine(dir, "run.json"))))) { Log($"not shared {label}: not a Community test"); return; } }
            catch (Exception e) { Diagnostics.Log("community result", e, label); return; }
            if (On) Share(dir, label, false); else if (Share(dir, label, true, asked: true) is string never) Log($"not shared {label}: {never}"); else Wait(label);
        }

        public const string NotSentYet = "The board can't be reached now. Press Share my result again later.";
        // Why a run is not sent (again); null: it can be.
        static string Had(string label) => File.Exists(Path.Combine(Refused, label + ".json")) ? "the board refused this run before (" + Words.Folder("Data\\Community") + ": community-log.txt says why)" : new[] { Outbox, Sent }.Any(d => File.Exists(Path.Combine(d, label + ".json"))) ? "already shared" : null;
        // The one result a person asked to share, out of the outbox: null, or why it is not on the board.
        internal static string SendAsked(string label) { SendPending(label); return File.Exists(Path.Combine(Outbox, label + ".json")) ? NotSentYet : Had(label) is string no && no != "already shared" ? no : null; }
        // One saved run: null when it was queued (or would be, with dryRun), else why it wasn't. Never throws.
        // The runner calls it after each timed run; the agent's community_share sends runs saved before sharing was on.
        // boardWhy: a BOARD_WHY line for runs from before it was asked ("<SETTING>: <reason>; ..."), over the run's own
        // asked: the person pressed "Share my result" for this one run: it goes out whether or not sharing is on for all of them.
        public static string Share(string dir, string label, bool dryRun, string boardWhy = null, bool asked = false)
        {
            if (!On && !asked) return "Share my benchmark results is off";
            try
            {
                var run = RunValid.Read(dir); var check = CheckOf(dir);
                if (!string.IsNullOrWhiteSpace(boardWhy) && run is Dictionary<string, object> rd) rd["board_why"] = boardWhy;
                var ms = FrameMs(dir);
                var hz = Regex.Match(Json.S(Json.At(run, "pc"), "display") ?? "", @"at (\d+(\.\d+)?) Hz");
                var why = Why(run, check, ms, hz.Success ? U.D(hz.Groups[1].Value) : 0);
                if (why != null) { if (!dryRun) Log($"not shared {label}: {why}"); return why; }
                string had() => Had(label);
                // (one that could not go out before is sent now: with sharing off nothing else sends it)
                if (asked && !dryRun && File.Exists(Path.Combine(Outbox, label + ".json"))) return SendAsked(label);
                if (had() is string before) return before;
                if (dryRun) return null;
                var r = Make(run, check, BugReport.LabId(), SaveOf(run), ms);
                lock (gate)
                {
                    if (had() is string since) return since;
                    Directory.CreateDirectory(Outbox); U.Write(Path.Combine(Outbox, label + ".json"), Json.Write(r, false));   // (on one line: five parts' frame times written out over many came near the relay's limit)
                }
                Log($"queued {label}: {Json.S(r, "build_name")} {Json.S(r, "build_version")}, {Json.S(r, "fps_median")} fps");
                if (asked) return SendAsked(label);
                System.Threading.Tasks.Task.Run(() => SendPending());
                return null;
            }
            catch (Exception e) { Diagnostics.Log("community result", e, label); return "couldn't read the run: " + e.Message; }
        }

        static double[] FrameMs(string dir) => PmTable.Load(Path.Combine(dir, "frametimes.csv")) is { } t ? Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).Where(v => v > 0).ToArray() : null;
        // (one written by an earlier version that couldn't read this build's upscaler lines: they are read again, from the run's own log)
        internal static object CheckOf(string dir)
        {
            var check = Json.Parse(U.Read(Path.Combine(dir, "settings-check.json"))); var log = Path.Combine(dir, "game-log.txt");
            if (check is Dictionary<string, object> c && Upscale(c) == null && File.Exists(log) && Ltl.Upscale.Read(SettingsCheck.Window(SettingsCheck.Plain(File.ReadAllLines(log)))) is { Ratio: > 0 } seen) c["upscaler"] = Ltl.Upscale.ToJson(seen);
            return check;
        }
        // The save the test was made with; not kept in runs from before 24 Dec 2026: then the one here now.
        static string SaveOf(object run)
        {
            var routeSave = Path.Combine(Lab.Data, "Route save");
            return Json.S(run, "save_fingerprint") is { Length: > 0 } kept ? kept : SaveFingerprint((Json.S(run, "route") ?? "") != "" && Directory.Exists(routeSave) ? routeSave : Lab.BenchSave);
        }
        // A run of this PC as a row of the board would say it, to hold the others' rows against it. Nothing is sent. null: its report
        // or its settings check is not there, the check doesn't tell the picture size or the upscaler, or it ran as Series S (the board is Series X).
        public static Dictionary<string, object> OwnRow(string dir)
        {
            try
            {
                var run = RunValid.Read(dir); var check = CheckOf(dir); if (run == null || check == null || Json.S(run, "console") == "Series S" || Size(run, check) == null || Upscaler(run, check) == null || Upscale(check) == null) return null;
                return Make(run, check, "", SaveOf(run));
            }
            catch (Exception e) { Diagnostics.Log("own result as a board row", e, dir); return null; }
        }
        // What has to be the same for two fps numbers to be put side by side: the test (which version of it: AgeOf) and its save, the graphics card, the picture and the upscaler.
        static readonly string[] SideBySide = { "system", "test", "save_fingerprint", "gpu", "width", "height", "upscaler", "dlss_mode", "rr", "spin", "parts" };
        public static bool Alike(object a, object b) => AgeOf(a) == AgeOf(b) && SideBySide.All(k => string.Equals(SetupValue(a, k), SetupValue(b, k), StringComparison.OrdinalIgnoreCase));
        public sealed class BuildFps { public string Name, Version; public double Fps, Low; public int Pcs; }
        // The board's builds that ran as own did (Alike) with nothing changed from their defaults, one line a build, fastest first.
        public static List<BuildFps> LikeOwn(IEnumerable<object> pcRows, object own) =>
            pcRows.Where(r => !Json.B(r, "unconfirmed") && ChangesOf(r).Count == 0 && Json.S(r, "timing") != "old" && Alike(r, own))
                .GroupBy(r => (Name: Json.S(r, "build_name"), Version: Json.S(r, "build_version")))
                .Select(g => new BuildFps { Name = g.Key.Name, Version = g.Key.Version, Fps = Tenth(RunAverage(g, "fps_median") ?? 0), Low = Tenth(RunAverage(g, "low_1") ?? 0), Pcs = g.Count() })
                .Where(b => b.Fps > 0).OrderByDescending(b => b.Fps).ToList();

        // only: this one run's result, sent because the person asked for it; null: every one that waits, when sharing is on.
        public static int SendPending(string only = null)
        {
            int n = 0;
            try
            {
                if (Report.Preview || (!On && only == null) || !BugReport.RelayOk(Relay("results")) || !Directory.Exists(Outbox)) return 0;
                lock (sendGate)
                    foreach (var f in Directory.GetFiles(Outbox, "*.json").Where(f => only == null || Path.GetFileNameWithoutExtension(f) == only).OrderBy(File.GetLastWriteTime))
                    {
                        var req = (HttpWebRequest)WebRequest.Create(Relay("results")); req.Method = "POST"; req.ContentType = "application/json"; req.UserAgent = "Leonida-Test-Lab/" + Report.Version; req.Timeout = 15000;
                        var text = U.Read(f); try { text = Json.Write(Json.Parse(text), false); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (one queued by an older Lab)
                        var body = Encoding.UTF8.GetBytes(text);
                        bool refused = false;
                        try
                        {
                            using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                            using (var resp = (HttpWebResponse)req.GetResponse()) { }
                        }
                        catch (WebException e) when (e.Response is HttpWebResponse hr && (int)hr.StatusCode is 400 or 413)
                        {   // (refused for good, or too big, which it stays: one that is tried for ever keeps every later one waiting behind it. kept in a folder of its own, not tried again, and not one of the person's results on the board)
                            string why; using (hr) using (var rd = new StreamReader(hr.GetResponseStream())) why = rd.ReadToEnd();
                            refused = true; Log($"refused {Path.GetFileName(f)}: {(why.Length > 200 ? why.Substring(0, 200) : why)}");
                        }
                        var to = refused ? Refused : Sent; lock (gate) { Directory.CreateDirectory(to); File.Move(f, Path.Combine(to, Path.GetFileName(f)), true); }
                        if (!refused) { Log($"sent {Path.GetFileName(f)}"); n++; }
                    }
            }
            catch (Exception e) { Log("send stopped: " + e.Message); }   // (offline or the relay busy: the rest wait for the next run)
            return n;
        }

        // The board's PC rows, each with the leaderboard's row it is in. Online: fresh, and kept; offline: the last one kept (null if none).
        public static object Board(out string when)
        {
            var keep = Path.Combine(Dir, "board.json"); when = null;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(Relay("board?systems=all&groups=1&locked=1")); req.UserAgent = "Leonida-Test-Lab/" + Report.Version; req.Timeout = 15000;
                string text; using (var resp = (HttpWebResponse)req.GetResponse()) using (var rd = new StreamReader(resp.GetResponseStream())) text = rd.ReadToEnd();
                var o = Json.Parse(text); if (Json.B(o, "ok")) { var rows = Rows(o); Directory.CreateDirectory(Dir); U.Write(keep, text); when = "now"; return rows; }   // (kept only once it could be read)
            }
            catch (Exception e) { Log("board: " + e.Message); }
            if (!File.Exists(keep)) return null;
            when = File.GetLastWriteTime(keep).ToString("d MMM HH:mm", U.Inv);
            try { return Rows(Json.Parse(U.Read(keep))); } catch (Exception e) { Log("board, the one kept: " + e.Message); when = null; return null; }
        }
        // The feed's PC rows of this system, each with its row of the leaderboard as "group" ("groups": the places of its PC rows in "rows").
        // An outlier that waits for a second PC is in none; a relay that is not the newest sends no groups: Group works them out then.
        internal static object Rows(object feed)
        {
            var rows = Json.At(feed, "rows") as List<object>; ready = Json.At(feed, "groups") is List<object>;
            if (ready && rows != null) foreach (var g in Json.L(feed, "groups")) foreach (var i in Json.L(g, "rows")) { int idx = Convert.ToInt32(i); if (idx >= 0 && idx < rows.Count && rows[idx] is Dictionary<string, object> r) r["group"] = g; }
            return Ours(rows);
        }
        static bool ready;   // (the relay sent the leaderboard worked out: it keeps deck spins of different lengths apart)
        // The system a Lab's results are of. Linux and Windows results are never put on one board: they are measured in
        // different places (PresentMon on Windows, the Lab's Vulkan layer on Linux), so each Lab shows its own system's
        // board. A row with no system is from a Lab before 3.0, which ran on Windows alone.
        public static string OwnSystem => OperatingSystem.IsWindows() ? "windows" : "linux";
        public static string SystemOf(object row) => Json.S(row, "system") is { Length: > 0 } s ? s : "windows";
        // (parts: a benchmark made of other parts is another test, as in the relay's partNames)
        public static string SetupValue(object row, string key) => key == "system" ? SystemOf(row) : key == "spin" ? SpinOf(row)?.ToString() ?? "" : key == "parts" ? string.Join("+", Json.L(row, "parts").Select(p => Json.S(p, "name"))) : Json.S(row, key) ?? "";
        // How many seconds a deck spin was set to: the board says it of its rows; one of the person's own results tells it by its seconds, by the
        // relay's rule (board.js spinOf). null: a flight, or a board from a relay that does not keep spins of different lengths apart.
        public static int? SpinOf(object row) => !ready ? null : Json.N(row, "spin") is double s ? (int)s : Json.S(row, "test") == "deck-spin" && Json.N(row, "seconds") is double secs ? (int)Math.Floor(secs + 0.6) : (int?)null;
        // What a row says after its build's name when it is not the usual test: " · 20 s spin", " · older version", " · may read high" (as on the website).
        public static string Kind(object row) => (AgeOf(row) == 0 ? "" : AgeOf(row) == 2 ? " · older version, no motion blur" : " · older version") + (Json.S(row, "timing") == "old" ? " · may read high" : "") + (SpinOf(row) is int s && s != UsualSpin ? $" · {s} s spin" : "");
        // Which version of the test, as SpinKind.Age: a row of the board says it in "timing", one of the person's own in "locked" and "motion_blur".
        public static int AgeOf(object row) => Json.S(row, "timing") is { Length: > 0 } t ? t == "locked" ? 0 : t == "blur-off" ? 2 : 3
            : new SpinKind(0, Json.B(row, "locked"), Json.S(row, "motion_blur") != "off").Age;
        const int UsualSpin = 44;   // (two whole turns of the camera)
        internal static object Ours(object rows) => rows is List<object> l ? l.Where(r => SystemOf(r) == OwnSystem).ToList() : rows;

        // The same setup: test, save, picture, PC parts (card AND processor: a CPU-bound build's number is the processor's) and build.
        public static readonly string[] Setup = { "system", "test", "save_fingerprint", "width", "height", "upscaler", "dlss_mode", "rr", "gpu", "cpu", "build_name", "build_version", "spin", "parts" };
        // What a board row changed from its build's defaults ("changes" from the relay: [{setting, value, why}], the *), and
        // the part of its setup's key they make (settings and values, sorted; "" for a base run): never mixed with base runs.
        public static List<object> ChangesOf(object row) => Json.L(row, "changes").Where(c => Json.S(c, "setting") != null).ToList();
        public static string ChangeKey(object row) => string.Join(" ", ChangesOf(row).Select(c => Json.S(c, "setting") + "=" + Json.S(c, "value")).OrderBy(s => s, StringComparer.Ordinal));
        // "Changed from the build's defaults: A = 1, why; B = 2" (null: none)
        public static string ChangesText(object row) { var c = ChangesOf(row); if (c.Count == 0) return null;
            // (a preset's settings stand under its name, once)
            string Says(object x) => $"{Json.S(x, "setting")} = {Json.S(x, "value")}"; bool OfPreset(object x) => Json.S(x, "why")?.StartsWith(PresetIs) == true;
            return "Changed from the build's defaults: " + string.Join("; ", c.Where(x => !OfPreset(x)).Select(x => Says(x) + (Json.S(x, "why") is string w && w != "" ? ", " + w : "")).Concat(c.Where(OfPreset).GroupBy(x => Json.S(x, "why")).Select(g => $"{g.Key} ({g.Count()} setting{(g.Count() == 1 ? "" : "s")}: {string.Join(", ", g.Select(Says))})")));
        }
        public class Row { public Dictionary<string, object> Key = new Dictionary<string, object>(); public int Pcs, Runs; public double Fps, Low1, Low01, FpsMin, FpsMax, Ram; public string LimitedBy, LabVersions; public List<object> PcRows = new List<object>(); public List<Run> RunList = new List<Run>(); }
        public class Run { public string Pc, At, LabVersion; public double Fps; public double? Low1, Low01; public int Of = 1; }
        // what held it back (Frames.Limit, as on the Lab's own pages; the frame time is 1000 / fps here)
        public static string LimitedBy(double? fps, double? cpuMs, double? gpuMs) => fps > 0 ? Frames.Limit(1000 / fps, cpuMs, gpuMs) : null;
        public static double Median(IEnumerable<double> xs) { var v = xs.OrderBy(x => x).ToArray(); if (v.Length == 0) return double.NaN; int m = v.Length / 2; return v.Length % 2 == 1 ? v[m] : (v[m - 1] + v[m]) / 2; }
        // Every run behind a PC's row, newest first: the relay's "all" list (22 Dec 2026). A feed without it gives the PC's own
        // number once, standing for its runs (Of), as the website does.
        public static List<Run> RunsOf(object pcRow)
        {
            var pc = Json.S(pcRow, "pc"); var all = Json.L(pcRow, "all").Where(x => Json.N(x, "fps_median") != null).ToList();
            if (all.Count > 0) return all.Select(x => new Run { Pc = pc, At = Json.S(x, "at"), LabVersion = Json.S(x, "lab_version"), Fps = Json.N(x, "fps_median").Value, Low1 = Json.N(x, "low_1"), Low01 = Json.N(x, "low_01") }).ToList();
            return new List<Run> { new Run { Pc = pc, At = Json.S(pcRow, "last"), LabVersion = Json.S(pcRow, "lab_version"), Fps = Json.N(pcRow, "fps_median") ?? 0, Low1 = Json.N(pcRow, "low_1"), Low01 = Json.N(pcRow, "low_01"), Of = (int)(Json.N(pcRow, "runs") ?? 1) } };
        }
        // The average of every run behind some PC rows, each run once: the relay's rule (tools/report-relay/board.js average), before it is
        // rounded, for what the leaderboard has no row of (PCs like yours) and for a relay that sends no leaderboard. null: no run has the number.
        public static double? RunAverage(IEnumerable<object> pcRows, string k)
        {
            double sum = 0, n = 0;   // (in whole tenths, as the runs are shown: added up as 33.7 and 32.0 they came out a hair off, and 32.85 as 32.8)
            foreach (var r in pcRows)
            {
                var all = Json.L(r, "all"); double of = all.Count > 0 ? 1 : Math.Max(1, Json.N(r, "runs") ?? 1);   // (no list: the PC's own number stands for its runs)
                foreach (var x in all.Count > 0 ? all : new List<object> { r }) if (Json.N(x, k) is double v) { sum += Math.Round(v * 10) * of; n += of; }
            }
            return n > 0 ? sum / n / 10 : (double?)null;
        }
        // A number to its tenth, a half up, as the relay and the website write it (32.85 is 32.9).
        public static double Tenth(double v) => double.IsNaN(v) || double.IsInfinity(v) ? v : Math.Floor(v * 10 + 0.5 + 1e-9) / 10;
        // PC rows (one per PC and setup) -> the leaderboard's rows they are in, fastest first: the average of every run in it (Max, 22 Dec 2026;
        // it was the middle PC). RAM stays the middle PC's. No choice in the tab splits a row: they are all part of its setup.
        // (unconfirmed rows: a new outlier the relay holds until a second PC comes near it; never counted)
        public static List<Row> Group(IEnumerable<object> pcRows) =>
            pcRows.Where(r => !Json.B(r, "unconfirmed")).GroupBy(r => string.Join("\u0001", Setup.Select(k => SetupValue(r, k)).Concat(new[] { ChangeKey(r), Json.S(r, "timing") }))).Select(g =>
            {
                var x = new Row { PcRows = g.ToList(), RunList = g.SelectMany(RunsOf).ToList() };
                foreach (var k in Setup.Concat(new[] { "timing" })) x.Key[k] = Json.At(g.First(), k);
                x.Key["changes"] = ChangesOf(g.First());
                if (Json.At(g.First(), "group") is object sent) AsSent(x, sent); else WorkOut(x);
                return x;
            }).OrderBy(r => AgeOf(r.Key)).ThenByDescending(r => r.Fps).ToList();   // (the older version of a test under today's, as on the website)
        // the numbers as the relay sends them
        static void AsSent(Row x, object g)
        {
            x.Pcs = (int)(Json.N(g, "pcs") ?? 0); x.Runs = (int)(Json.N(g, "runs") ?? 0); x.Fps = Json.N(g, "fps") ?? 0; x.Low1 = Json.N(g, "low_1") ?? 0; x.Low01 = Json.N(g, "low_01") ?? double.NaN;
            x.FpsMin = Json.N(g, "fps_min") ?? 0; x.FpsMax = Json.N(g, "fps_max") ?? 0; x.Ram = Json.N(g, "ram_gb") ?? double.NaN; x.LimitedBy = Json.S(g, "limited_by"); x.LabVersions = string.Join(", ", Json.L(g, "lab_versions"));
        }
        // The same by the same rule, for a relay that does not send them yet, or a board kept from it: goes when that one is replaced.
        static void WorkOut(Row x)
        {
            var g = x.PcRows; var f = x.RunList.Select(r => r.Fps).ToList();
            x.Pcs = g.Count; x.Runs = g.Sum(r => (int)(Json.N(r, "runs") ?? 1)); x.FpsMin = f.Min(); x.FpsMax = f.Max();
            x.Fps = Tenth(RunAverage(g, "fps_median") ?? 0); x.Low1 = Tenth(RunAverage(g, "low_1") ?? 0); x.Low01 = Tenth(RunAverage(g, "low_01") ?? double.NaN);
            x.Ram = Median(g.Select(r => Json.N(r, "ram_gb")).Where(v => v != null).Select(v => v.Value)); x.LimitedBy = LimitedBy(RunAverage(g, "fps_median"), RunAverage(g, "cpu_busy_ms"), RunAverage(g, "gpu_busy_ms"));
            // (the Lab versions the PCs measured with, newest first)
            x.LabVersions = string.Join(", ", g.Select(r => Json.S(r, "lab_version")).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderByDescending(v => Version.TryParse(Regex.Replace(v, @"[^\d.].*$", ""), out var pv) ? pv : new Version(0, 0)));
        }

        static void Log(string s) { try { Directory.CreateDirectory(Dir); U.Log(Path.Combine(Dir, "community-log.txt"), $"{DateTime.Now:s} {s}"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
    }
}
