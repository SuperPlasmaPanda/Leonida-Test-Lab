// The settings check: what a run or a Play session asked the game for, against what the game's own log shows.
// No window code here: the benchmark runner, Play, the agent and the window all use it.
//   CheckRule      one setting worth checking: its names, the log line that shows it, and a judge
//   Measured       what the run's own frames show where the log is silent (a cap, frame generation)
//   SettingsCheck  Run (pure: asked lines + log lines -> result), Save (settings-check.json beside the run or session)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    // The settings worth checking in the game's log: name, setting names (regex), log line to find, lines to skip,
    // lines to prefer, and whether the line shows the value took effect (null: can't tell).
    class CheckRule
    {
        public string Name, KeyRx, LogRx, Not, Prefer, ThenPrefer; public Func<string, string, bool?> Judge;
        // What the run's own frames say where the log is silent: the words and the verdict (null: they do not tell either).
        public Func<string, Measured, Tuple<string, bool>> Frames;
        const string UwAtWork = @"^uw: (patched the game|game code differs)|ultrawide on res=", UwSilent = "no line of the add-on changing the game";
        const string FgAtWork = @"\bwhat=fg_(created|active|frames)\b|\b[1-5] generated to each frame\b|\bdispatched its first generated frame\b";   // (a build's line of frame generation at work)
        public static readonly CheckRule[] All =
        {
            new CheckRule { Name = "Upscaler / RR", KeyRx = @"^(?!.*(_MODE|_SCALE|_QUALITY|_PRESET|_FG(_[A-Z]+)*)$).*(UPSCAL|DLSS|_RR\b|RAY_?RECON|FSR|XESS)", LogRx = @"ray_?reconstruction\s*=|ray reconstruction|^\s*upscaling\s{2,}|upscal(er|ing)\s*[=:]|" + Upscale.Feature, Not = @"shader|replac|ray reconstruction: to be had", Prefer = @"ray_?reconstruction\s*=\s*true", ThenPrefer = Upscale.Feature,
                // (asked for XeSS or FSR: whether the log says it is missing, else the line where it made the picture; else
                // DLSS: another upscaler made the picture, Ray Reconstruction in use, or DLSS missing; else the first line that names it)
                Read = (log, asked) =>
                {
                    var u = Upscale.Read(log);
                    foreach (var k in new[] { "xess", "fsr" })
                        if (Regex.IsMatch(asked, @"(^|[^a-z])" + k + @"([^a-z]|$)"))
                            return u?.Missing(k) is string no ? Upscale.Name(k) + " not available: " + no.Trim() : u?.Kind == k ? Upscale.Name(k) + " in use: " + u.Text : null;
                    if (u?.Kind is "xess" || u?.Kind is "fsr") return Upscale.Name(u.Kind) + " in use: " + u.Text;   // (DLSS asked, another upscaler made the picture)
                    return u?.Rr == true ? "DLSS Ray Reconstruction in use (ray reconstruction = true)" : u?.NoDlss != null ? "DLSS not available: " + u.NoDlss.Trim() : null;
                },
                Judge = (v, lo) => Regex.Match(lo, @"^(dlss|xess|fsr) not available") is Match na && na.Success ? (v.Contains(na.Groups[1].Value) || na.Groups[1].Value == "dlss" && v.Contains("rr") ? false : (bool?)null)
                    : v.Contains("xess") ? (lo.StartsWith("xess in use") || Regex.IsMatch(lo, @"\bxess\b") && !Regex.IsMatch(lo, @"not (there|available)") ? true : (bool?)null)
                    : v.Contains("fsr") ? (lo.StartsWith("fsr in use") || Regex.IsMatch(lo, @"\bfsr\b") && !Regex.IsMatch(lo, @"not (there|available)") ? true : (bool?)null)
                    : v.Contains("rr") ? Regex.IsMatch(lo, @"ray_?reconstruction\s*=\s*true|ray reconstruction") && !Regex.IsMatch(lo, @"ray_?reconstruction\s*=\s*false") : v.Contains("dlss") ? Regex.IsMatch(lo, @"dlss|perf_quality\s*=|ray_?reconstruction\s*=\s*true|preset\s*=") : (bool?)null },
            // (a name with CAP in it caps the frames only as FRAME_CAP, FPS_CAP or a prefix's own _CAP: LARP_THIN_BOOST_CAP_STREAMING and
            //  LARP_DSTORAGE_ZLIB_CAP_MB cap memory work, LARP_CAPTURE captures; issues #38, #39 and #43)
            new CheckRule { Name = "Frame cap", KeyRx = @"^[A-Z0-9]+_CAP$|(^|_)(FRAME|FPS)_?CAP$|FPS_?LIMIT|MAX_?FPS|FRAME_?RATE|FRAME_?PACING", LogRx = @"frames a second|frame ?cap|fps cap|fps limit|frame limit|frame_?rate", Not = @"skipped for the frame cap|idle cap|buffer ahead", Prefer = @"frame_?rate\s*[= ]\s*\d+|made \d+",
                // (true: the log names this cap; false: it names another; null: it says nothing about the cap's value)
                Judge = (v, lo) =>
                {
                    var n = Regex.Match(v, @"\d+"); if (!n.Success) return null;
                    if (Regex.IsMatch(lo, @"\b" + n.Value + @"\b")) return true;
                    return Regex.IsMatch(lo, @"(frame_?rate\s*=|made|capped (at|to)|cap (of|at))\s*\d+") ? false : (bool?)null;
                },
                // (a cap works by holding frames at its rate: none held is a run no cap touched, whatever number was asked)
                Frames = (v, m) =>
                {
                    double cap = Regex.Match(v, @"\d+") is { Success: true } n ? U.D(n.Value) : 0; bool none = cap <= 0 && Regex.IsMatch(v, "unlimited|off|none|^0$"); if (cap <= 0 && !none) return null;
                    if (m.Held is double h) return Tuple.Create($"measured: the frames were held at {h:0} fps", cap > 0 && Math.Abs(h - cap) <= cap * 0.03);
                    return m.Fps > 0 && (none || m.Fps < cap * 0.95) ? Tuple.Create($"measured: no cap held the frames (median {U.F(m.Fps, "0.0")} fps, not held at any rate)", true) : null;
                } },
            // Frame generation asked off: the build's log says when it is on; and when the game drew as many frames as were
            // shown, none was made up. (nativ64 logs its own frame count each second: metrics.frames ... frames=)
            new CheckRule { Name = "Frame generation", KeyRx = @"^(?!.*(ANTI_?LAG|REFLEX|LATENCY)).*(^|_)(FG|FRAME_?GEN(ERATION)?)$", LogRx = FgAtWork,
                // (a line of what the build can do is not one of what it does: "frame generation by DLSS available: at most 3 generated to each frame", VODKA 0.9; the words FrameGen.cs leaves out too)
                Not = @"\bavailable\b|\bat most\b|\bnot there\b",
                // (no line of it at work: the build's own word on the setting, "frame_generation=off" in its settings or presents
                //  line. The last one counts: a settings line names its file's value first, then what the environment fixed.)
                Read = (log, asked) =>
                {
                    if (log.Any(x => Regex.IsMatch(x, FgAtWork, RegexOptions.IgnoreCase) && !Regex.IsMatch(x, @"\bavailable\b|\bat most\b|\bnot there\b", RegexOptions.IgnoreCase))) return null;
                    for (int i = log.Count - 1; i >= 0; i--) { var ms = Regex.Matches(log[i], @"\bframe_generation\s*=\s*\w+(\s*\([A-Z][A-Z0-9_]*\))?"); if (ms.Count > 0) return ms[ms.Count - 1].Value; }
                    return "";
                },
                Judge = (v, lo) =>
                {
                    var set = Regex.Match(lo, @"^frame_generation\s*=\s*(\w+)"); if (!set.Success) return Off(v) ? false : (bool?)null;
                    bool off = Regex.IsMatch(set.Groups[1].Value, "^(off|false|0|none)$"); return Off(v) ? off : off ? false : (bool?)null;
                },
                Frames = (v, m) => !Off(v) ? null : m.Generated != null ? Tuple.Create("measured: " + m.Generated, false)
                    : m.GameFps is double g && g > 0 && m.ShownFps > 0 ? Tuple.Create($"measured: the game drew {U.F(g, "0.0")} frames a second and {U.F(m.ShownFps, "0.0")} were shown", m.ShownFps < 1.25 * g) : null },
            // Play's Picture shape (PictureShape.cs): the VI-Ultrawide add-on built into a build says when it patched the game
            new CheckRule { Name = "Picture shape (ultrawide add-on)", KeyRx = @"ULTRAWIDE$", LogRx = UwAtWork,
                // (asked off: the add-on says so when it changes the game, at the start; a log without that line shows it did not)
                Read = (log, asked) => Off(asked) && !log.Any(x => Regex.IsMatch(x, UwAtWork, RegexOptions.IgnoreCase)) ? UwSilent : null,
                Judge = (v, lo) => v == "1" ? (lo.Contains("differs") ? false : true) : Off(v) ? lo == UwSilent || lo.Contains("differs") : (bool?)null },
            new CheckRule { Name = "Motion blur", KeyRx = @"BLUR", LogRx = @"motion ?blur",
                Judge = (v, lo) => v == "" ? (bool?)null : (v == "0" || v == "off" || v == "false") ? Regex.IsMatch(lo, @"\b(off|disabled|false|0)\b") : Regex.IsMatch(lo, @"\b(on|enabled|true|1)\b") },
            new CheckRule { Name = "Picture size", KeyRx = @"RESOLUTION$|(^|_)(RENDER_?|UPSCALER_)?SCALE$", LogRx = @"output\s*=\s*\d+x\d+|^\s*display\s{2,}|drawn at \d+\s*[x×]\s*\d+|\bupscale=\d+x\d+|\bgpu\.swapchain\s.*\bextent=\d+x\d+|" + Upscale.MadeFor, Prefer = @"ray_?reconstruction\s*=\s*true|" + Upscale.AtWork, ThenPrefer = Upscale.Feature,
                Judge = (v, lo) =>
                {
                    // (an upscaler's line says the size it makes: that one alone. The window can have another, the build fits the picture into it)
                    lo = Upscale.LabelSizes(lo);
                    var made = Regex.Match(lo, @"\b(?:output|upscale)=(\d+x\d+)"); if (made.Success && Regex.IsMatch(v, @"\d{3,4}x\d{3,4}")) lo = made.Groups[1].Value;
                    var sizes = Regex.Matches(lo, @"(\d{3,4})\s*[x×]\s*(\d{3,4})").Cast<Match>().Select(m => double.Parse(m.Groups[1].Value)).ToList();
                    var asked = Regex.Match(v, @"(\d{3,4})x(\d{3,4})"); if (asked.Success && sizes.Count > 0) return Regex.IsMatch(lo, @"\b" + asked.Groups[1].Value + @"\s*[x×]\s*" + asked.Groups[2].Value + @"\b");
                    double want = Upscale.RatioOf(v); if (want > 0 && sizes.Count >= 2) return Math.Abs(sizes.Min() / sizes.Max() - want) < 0.02;
                    return null;   // (4k, auto: a size in the log does not say it is the one asked)
                } },
            // The upscaler's quality mode, from the size it really draws at against the size it shows (any build that logs
            // both sizes), else the mode its log names. Asked as a name (quality, balanced, ...) or a share (0.58).
            new CheckRule { Name = "Upscaler mode", KeyRx = @"(UPSCALER|UPSCALE|DLSS|SR)_?(MODE|QUALITY|SCALE)$|PERF_?QUALITY", LogRx = Upscale.LineRx, Read = (log, asked) => Upscale.Read(log)?.Text ?? "",
                Judge = (v, said) =>
                {
                    double want = Upscale.RatioOf(v); if (want <= 0) return null;
                    var r = Regex.Match(said, @"×(\d\.\d+)"); if (r.Success) return Math.Abs(double.Parse(r.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) - want) < 0.02;
                    var n = Regex.Match(said, @"mode ([a-z-]+)"); return n.Success && Upscale.RatioOf(n.Groups[1].Value) > 0 ? Math.Abs(Upscale.RatioOf(n.Groups[1].Value) - want) < 0.02 : (bool?)null;
                } },
            new CheckRule { Name = "DLSS preset", KeyRx = @"(DLSS|DLSSD|RR|SR)_?PRESET$", LogRx = Upscale.PresetRx, Read = (log, asked) => Upscale.Read(log)?.Preset is string p ? "preset " + p : "",
                Judge = (v, said) => Regex.IsMatch(v, @"^[a-z]$") ? said.EndsWith(" " + v) : (bool?)null },
        };
        // every value given says off (several names can ask it: DLSS_FG=off MOTION_FG=off)
        static bool Off(string v) => v != "" && v.Split(' ').All(x => x == "0" || x == "off" || x == "false" || x == "none");
        public Func<IList<string>, string, string> Read;   // (a rule that reads the log its own way, given the log and the asked values; null from it: Find's first line)
        static string Clean(string l) => Regex.Replace(Regex.Replace(l.Trim(), @"^\S+\s+\S+\s+(INFO|WARN|DEBUG|ERROR)\s+[\w:]+:\s*", ""), @"\s{2,}", "  ");
        // The first log line for this rule, quoted around the match (about 110 characters, from a little before it).
        public string Find(IList<string> log, string asked = "")
        {
            if (Read != null) { var said = Read(log, asked ?? ""); if (said != null) return said; }
            Func<string, bool> ok = x => Regex.IsMatch(x, LogRx, RegexOptions.IgnoreCase) && (Not == null || !Regex.IsMatch(x, Not, RegexOptions.IgnoreCase));
            string first(string rx) => rx == null ? null : log.FirstOrDefault(x => Regex.IsMatch(x, rx, RegexOptions.IgnoreCase) && ok(x));
            var l = first(Prefer) ?? first(ThenPrefer) ?? log.FirstOrDefault(ok); if (l == null) return "";
            var t = Clean(l); var m = Regex.Match(t, LogRx, RegexOptions.IgnoreCase); if (t.Length <= 110 || !m.Success) return t;
            int a = Math.Max(0, m.Index - 25); a = Math.Max(0, t.LastIndexOf(' ', Math.Max(0, a)) + 1);
            return (a > 0 ? "…" : "") + t.Substring(a, Math.Min(110, t.Length - a)) + (a + 110 < t.Length ? "…" : "");
        }
        // Up to n whole log lines this rule reads (the proof a report carries), trimmed to 300 characters.
        public List<string> Lines(IList<string> log, int n) => log.Where(x => Regex.IsMatch(x, LogRx, RegexOptions.IgnoreCase) && (Not == null || !Regex.IsMatch(x, Not, RegexOptions.IgnoreCase))).Take(n).Select(x => x.Length > 300 ? x.Substring(0, 300) + "…" : x).ToList();
    }


    // What the upscaler really did, read from the game's log by shape (no build names): the size it draws at against the size
    // it shows (the quality mode), the DLSS preset, Ray Reconstruction, HDR. Text is what a check quotes.
    static class Upscale
    {
        public class Seen
        {
            public double Ratio; public int OutW, OutH; public string Mode, Preset, Line, Changed, NoDlss, NoXess, NoFsr; public bool? Rr, Hdr;
            public string Kind;   // which upscaler made the picture: dlss, xess or fsr (from the line that gave the sizes or mode; null: can't tell)
            public string Missing(string kind) => kind == "xess" ? NoXess : kind == "fsr" ? NoFsr : kind == "dlss" ? NoDlss : null;
            public string Text => (Ratio > 0 ? $"draws at ×{Ratio.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)} of the shown size" + (Mode != null ? $": mode {Mode}" : "") : Mode != null ? "mode " + Mode : "") + (Changed != null ? $" (later {Changed}: changed in the game)" : "");
        }
        public static string Name(string kind) => kind == "xess" ? "XeSS" : kind == "fsr" ? "FSR" : kind == "dlss" ? "DLSS" : kind;
        // the upscaler a log line is about (xess, fsr, dlss), null when it names none
        // A named upscaler (upscaler="DLSS Ray Reconstruction") wins: the game asks through FidelityFX's interface, so a
        // "FidelityFX context" line names the interface, not the upscaler; "fidelityfx" alone means FSR only when the line names no other.
        public static string KindOf(string l)
        {
            var named = Regex.Match(l, @"upscaler\s*[=:]\s*""([^""]+)""", RegexOptions.IgnoreCase);
            if (named.Success && Named(named.Groups[1].Value) is string k) return k;
            return Named(l) ?? (Regex.IsMatch(l, "fidelityfx", RegexOptions.IgnoreCase) ? "fsr" : null);
        }
        static string Named(string l) => Regex.IsMatch(l, @"\bxess\b", RegexOptions.IgnoreCase) ? "xess" : Regex.IsMatch(l, @"\bfsr\d?\b", RegexOptions.IgnoreCase) ? "fsr" : Regex.IsMatch(l, @"\bdlss|\bngx\b|ray reconstruction", RegexOptions.IgnoreCase) ? "dlss" : null;
        // "<upscaler> not there/available": the build said it can't use it. Not "frame generation by X not there", which is only its
        // frame generation, and not another upscaler's line under a "dlss" heading ("dlss   XeSS not there": XeSS's, not DLSS's).
        // A line under a heading ("dlss           DittoSR not there") is about what the words after the heading name, any upscaler's name
        // there is; about the heading itself only when nothing is named after it ("dlss   not available"). Issue #40.
        static string NotThere(string l, string name) => Regex.IsMatch(Regex.Replace(l, @"^\s*\w+\s{2,}(?!(?:is\s+)?(?:not|unavailable)\b)(?=\S)", ""), @"(?<!generation by )\b" + name + @"\b(?:(?!\b(?:dlss|xess|fsr)).){0,30}\b(not there|not available|unavailable|not supported)\b", RegexOptions.IgnoreCase) ? (l.Length > 300 ? l.Substring(0, 300) + "…" : l) : null;
        public static readonly Dictionary<string, double> Modes = new Dictionary<string, double> { ["dlaa"] = 1, ["native"] = 1, ["ultra-quality"] = 0.77, ["quality"] = 0.6667, ["balanced"] = 0.58, ["performance"] = 0.5, ["ultra-performance"] = 0.3333 };
        const string Ctx = @"dlss|upscal|ngx|super ?sampl|ray reconstruction|fsr|xess|render";
        static readonly Regex sizes = new Regex(@"\b(?:max_?)?(render|input|in)\w*\s*[=:]\s*\[?(\d{3,4})\s*[x×,]\s*(\d{3,4}).*?\b(?:max_?)?(output|display|upscale|out|target)\w*\s*[=:]\s*\[?(\d{3,4})\s*[x×,]\s*(\d{3,4})", RegexOptions.IgnoreCase);
        static readonly Regex sizesOut = new Regex(@"\b(present|output|display)\w*\s*[=:]\s*\[?(\d{3,4})\s*[x×,]\s*(\d{3,4}).*?\b(?:optimal_|max_)?(render|input)\w*\s*[=:]\s*\[?(\d{3,4})\s*[x×,]\s*(\d{3,4})", RegexOptions.IgnoreCase);
        static readonly Regex named = new Regex(@"\b(?:upscaler_mode|upscale_mode|dlss_mode|quality_mode|perf_?quality(?:_value)?)\s*[=:]\s*""?([a-z_-]+)", RegexOptions.IgnoreCase);
        // A DLSS creation record gives the render size followed by the output. Ignore earlier "at most" limits.
        public const string MadeFor = @"\bDLSS: made for \[(\d{3,4}),\s*(\d{3,4})\] to \[(\d{3,4}),\s*(\d{3,4})\]";
        public const string Feature = MadeFor + @"|\bDLSS: feature made render=\d{3,4}x\d{3,4} output=\d{3,4}x\d{3,4}\b";
        public static string LabelSizes(string line) => line.Contains("made for [", StringComparison.OrdinalIgnoreCase)
            ? Regex.Replace(line, MadeFor, "DLSS: render=$1x$2 output=$3x$4", RegexOptions.IgnoreCase) : line;
        public const string LineRx = MadeFor + @"|(render|input)\w*\s*[=:]\s*\[?\d{3,4}\s*[x×,]\s*\d{3,4}|(upscaler_mode|upscale_mode|dlss_mode|quality_mode|perf_?quality)\s*[=:]";
        // nativ64's lines of the upscaler really drawing. Its earlier line (what=sr_active present=) counts from the window's size,
        // which is not the picture's: that is drawn at the size set and then fitted into the window (21 Dec 2026).
        public const string AtWork = @"\bwhat=rr_live\b|\bdlss_first_dispatch=1\b";
        public const string PresetRx = @"(dlss|ngx|dlssd|ray reconstruction|super ?resolution)[^\r\n]*\bpreset\b\s*[=:]?\s*""?[A-Z]\b";
        // A mode's share of the shown size (0: not a mode). "0.58" and "balanced" both give 0.58.
        public static double RatioOf(string v)
        {
            v = (v ?? "").Trim().ToLowerInvariant().Replace('_', '-').Replace("maxquality", "quality").Replace("maxperf", "performance").Replace("ultraperformance", "ultra-performance").Replace("ultraquality", "ultra-quality");
            foreach (var w in v.Split(' ')) { if (Modes.TryGetValue(w, out var r)) return r; if (U.TryD(w, out var d) && d > 0.2 && d <= 1) return d; }
            return 0;
        }
        public static string ModeOf(double ratio) => Modes.Where(m => m.Key != "native").Select(m => (KeyValuePair<string, double>?)m).FirstOrDefault(m => Math.Abs(m.Value.Value - ratio) < 0.02)?.Key;
        // Pure. null when the log shows nothing of the upscaler.
        public static Seen Read(IList<string> log)
        {
            var s = new Seen(); string first = null; int evidence = 0;
            foreach (var l in log)
            {
                if (!Regex.IsMatch(l, Ctx, RegexOptions.IgnoreCase)) continue;
                // (the game's list of what its settings file holds, "settings.ini: 15 of 131 options set: upscaler=dlss, upscaler_mode=quality,
                //  ray_reconstruction=on": what was saved, not what ran; a game with no DLSS files lists the same)
                if (Regex.IsMatch(l, @"\boptions set:")) continue;
                var m = sizes.Match(LabelSizes(l)); var o = m.Success ? null : sizesOut.Match(l);
                if (o != null && o.Success) m = o;   // (groups 2,3: the render size and 5,6: the shown size, or the other way round)
                int rh = m == o ? 6 : 3, sh = m == o ? 3 : 6, sw = m == o ? 2 : 5;
                if (m.Success && double.TryParse(m.Groups[sh].Value, out var oh) && oh > 0)
                {
                    var r = Math.Round(double.Parse(m.Groups[rh].Value) / oh, 3); var key = r.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
                    // Prefer a dispatch over feature creation, and feature creation over initial limits.
                    int level = Regex.IsMatch(l, AtWork) ? 2 : Regex.IsMatch(l, Feature, RegexOptions.IgnoreCase) ? 1 : 0;
                    if (level > evidence) { evidence = level; first = null; s.Changed = null; }
                    if (first == null) { first = key; s.Ratio = r; s.Mode = ModeOf(r); s.Line = l; s.OutW = int.Parse(m.Groups[sw].Value); s.OutH = (int)oh; s.Kind = KindOf(l); } else if (key != first && s.Changed == null) s.Changed = "×" + key;
                }
                if (s.Mode == null && s.Ratio == 0) { var n = named.Match(l); if (n.Success && RatioOf(n.Groups[1].Value) > 0) { s.Mode = n.Groups[1].Value.ToLowerInvariant(); s.Line = s.Line ?? l; s.Kind = s.Kind ?? KindOf(l); } }
                if (s.Preset == null) { var p = Regex.Match(l, PresetRx, RegexOptions.IgnoreCase); if (p.Success) s.Preset = Letter(p); }
                // Ray Reconstruction: some builds make two DLSS contexts, a plain one and the RR one, in either order (Beer: a plain
                // one for the first frame before its G-buffer is seen). An RR context anywhere means RR is on, and its preset is the one used.
                if (s.Rr != true && Regex.IsMatch(l, @"ray_?reconstruction\s*=\s*(true|on)\b|upscaler=""?dlss ray reconstruction|dlss started \[[^\]]*\bRR\b|\bwhat=rr_live\b", RegexOptions.IgnoreCase))
                { s.Rr = true; var rp = Regex.Match(l, PresetRx, RegexOptions.IgnoreCase); if (rp.Success) s.Preset = Letter(rp); }
                else if (s.Rr == null && Regex.IsMatch(l, @"ray_?reconstruction\s*=\s*(false|off)\b", RegexOptions.IgnoreCase)) s.Rr = false;
                if (s.NoDlss == null) s.NoDlss = NotThere(l, "DLSS") ?? (Regex.IsMatch(l, @"none of DLSS", RegexOptions.IgnoreCase) ? (l.Length > 300 ? l.Substring(0, 300) + "…" : l) : null);
                if (s.NoXess == null) s.NoXess = NotThere(l, "XeSS");
                if (s.NoFsr == null) s.NoFsr = NotThere(l, @"FSR\d?");
                if (s.Hdr == null) { var h = Regex.Match(l, @"\bhdr\s*[=:]\s*(true|false|on|off)", RegexOptions.IgnoreCase); if (h.Success) s.Hdr = Regex.IsMatch(h.Groups[1].Value, "true|on", RegexOptions.IgnoreCase); }
            }
            // (it said so, then made one after all: a picture made by that upscaler; for DLSS also any size line of no other upscaler, or RR)
            if (s.Kind == "dlss" || (s.Kind == null && s.Ratio > 0) || s.Rr == true) s.NoDlss = null;
            if (s.Kind == "xess") s.NoXess = null; if (s.Kind == "fsr") s.NoFsr = null;
            return s.Ratio == 0 && s.Mode == null && s.Preset == null && s.Rr == null && s.Hdr == null && s.NoDlss == null && s.NoXess == null && s.NoFsr == null ? null : s;
        }
        static string Letter(Match preset) => preset.Value.Substring(preset.Length - 1).ToUpperInvariant();   // (some builds write it small: preset=k)
        public static Dictionary<string, object> ToJson(Seen s) => s == null ? null : new Dictionary<string, object> { ["ratio"] = s.Ratio > 0 ? (object)s.Ratio : null, ["output_width"] = s.OutW > 0 ? (object)s.OutW : null, ["output_height"] = s.OutH > 0 ? (object)s.OutH : null, ["mode"] = s.Mode, ["preset"] = s.Preset, ["ray_reconstruction"] = s.Rr, ["hdr"] = s.Hdr, ["changed_in_game"] = s.Changed, ["dlss_missing"] = s.NoDlss, ["xess_missing"] = s.NoXess, ["fsr_missing"] = s.NoFsr, ["kind"] = s.Kind, ["line"] = s.Line };
    }

    // What a run's frames show of its settings, for the ones a build's log says nothing about.
    class Measured
    {
        public double Fps, ShownFps;   // the median, and all frames shown over the seconds
        public double? Held, GameFps;  // the rate the frames were held at (Community.Pinned); the frames a second the game itself counted
        public string Generated;       // the frame timer's own sign of generated frames (FrameGen.Find)

        // Pure. gameFrames: the build's own frame counter against its clock, in seconds, from its log.
        public static Measured Of(double[] ms, double hz, IList<Tuple<double, double>> gameFrames, string generated)
        {
            if (ms == null || ms.Length < 200) return null;
            var sorted = ms.OrderBy(x => x).ToArray(); var m = new Measured { Fps = 1000 / sorted[sorted.Length / 2], ShownFps = 1000 * ms.Length / ms.Sum(), Generated = generated };
            m.Held = Community.Pinned(m.Fps, ms, hz);
            if (gameFrames != null && gameFrames.Count >= 5) { var a = gameFrames[0]; var b = gameFrames[gameFrames.Count - 1]; if (b.Item1 - a.Item1 >= 5 && b.Item2 > a.Item2) m.GameFps = (b.Item2 - a.Item2) / (b.Item1 - a.Item1); }
            return m;
        }
        // The build's own count of the frames it drew, in the seconds from..to of its log's clock.
        public static List<Tuple<double, double>> GameFrames(IEnumerable<string> log, double from, double to) =>
            log.Select(l => Regex.Match(l, @"^\S \+(\d+\.\d+)\s.*\bmetrics\.frames\s.*\sframes=(\d+)\b")).Where(x => x.Success).Select(x => Tuple.Create(U.D(x.Groups[1].Value), U.D(x.Groups[2].Value))).Where(x => x.Item1 >= from && x.Item1 <= to).ToList();
        // A saved run's, from its folder; null: it has no frame times.
        public static Measured OfRun(string dir, string label, IEnumerable<string> log)
        {
            var t = PmTable.Load(Path.Combine(dir ?? "", "frametimes.csv")); if (t == null || t.Count == 0) return null;
            var ms = Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).Where(v => v > 0).ToArray();
            var timed = U.Lines(Lab.R(label + "-timed.txt")); double hz = 0;
            try { var h = Regex.Match(Json.S(Json.At(Json.Parse(U.Read(Path.Combine(dir, "run.json"))), "pc"), "display") ?? "", @"at (\d+(\.\d+)?) Hz"); if (h.Success) hz = U.D(h.Groups[1].Value); } catch { }
            var game = U.TryD(U.Key(timed, "from_s"), out var from) ? GameFrames(log, from, from + ms.Sum() / 1000 + 5) : null;
            return Of(ms, hz, game, FrameGen.Find(t));
        }
    }

    static class SettingsCheck
    {
        public class Item { public string Name, Said = ""; public List<string> Asked = new List<string>(); public bool? Ok; public List<string> Proof = new List<string>(); }
        public class Result { public List<Item> Items = new List<Item>(); public bool? Ok; public string Why = ""; public string Source = ""; public Upscale.Seen Upscaler; public List<StartedWith.Fact> Started = new List<StartedWith.Fact>(); }

        // A switches file's lines as KEY=value, without paths and the launcher note (what a check compares).
        // One line per setting: the last one given wins, as in the game's environment (so give a launcher's lines first, then the
        // Lab's no-cap and pack lines, then the test's own). Asked both ways, a setting was judged on two values at once.
        public static List<string> Asked(IEnumerable<string> lines)
        {
            var kept = lines.Select(l => Regex.Replace(l.Trim('\uFEFF').Trim(), @"\s*\((from its launcher|the Lab's own)\)\s*$", ""))
                .Where(l => Regex.IsMatch(l, @"^[A-Z0-9_]+=") && !Regex.IsMatch(l, @"^[A-Z0-9_]*(PATH|DIR|FILE|HOME)=|=[A-Za-z]:\\")).ToList();
            // (KEY= is a setting the Lab took out of the environment, a launcher's own: nothing was asked by it)
            return kept.Where((l, i) => !kept.Skip(i + 1).Any(x => x.Split('=')[0] == l.Split('=')[0]) && !l.EndsWith("=")).ToList();
        }
        // A run's settings in the order the runner puts them into the game's environment (RunnerSteps): its launcher's lines,
        // the test's own over them, the Lab's no-cap lines over both, then the build pack's test settings (only names the test left out).
        public static List<string> AsGiven(IEnumerable<string> switches, IEnumerable<string> uncapped, IEnumerable<string> pack)
        {
            var all = switches.ToList(); bool fromLauncher(string l) => Regex.IsMatch(l, @"\(from its launcher\)\s*$");
            return all.Where(fromLauncher).Concat(all.Where(l => !fromLauncher(l))).Concat((uncapped ?? new string[0]).Select(l => FrameGenOff.Key(l.Split('=')[0]) && !l.EndsWith("=") ? l + LabsOwn : l)).Concat(pack ?? new string[0]).ToList();
        }
        const string LabsOwn = "   (the Lab's own)";   // (generated frames kept off by the Lab: a log that shows them on is told, one that says nothing leaves no doubt about what the test asked)
        // The part of a log a check reads: its first 5000 lines and its last 400.
        public static string[] Window(string[] whole) => whole.Length <= 5400 ? whole
            : whole.Take(5000).Concat(whole.Skip(5000).Take(whole.Length - 5400).Where(l => l.Length < 1000 && Regex.IsMatch(l, Upscale.AtWork)).Take(4)).Concat(whole.Skip(whole.Length - 400)).ToArray();   // (and the upscaler's own first lines: it starts with the world, which can be far into the log)
        static string Val(List<string> a) => string.Join(" ", a.Select(l => l.Substring(l.IndexOf('=') + 1).Trim().ToLowerInvariant()));

        // Pure: every rule against the log. Ok: false when any asked setting shows it didn't apply, true when all asked ones show,
        // null when some can't be told (or nothing was checked).
        public static Result Run(IEnumerable<string> asked, IList<string> log, Measured frames = null)
        {
            // Play and agent logs may still carry the terminal styling that Report strips from benchmarks.
            if (log.Any(l => l.Contains('\u001b'))) log = log.Select(l => Report.Ansi.Replace(l, "")).ToArray();
            var r = new Result(); var a0 = Asked(asked); var bad = new List<string>(); int checkedN = 0;
            foreach (var c in CheckRule.All)
            {
                var a = a0.Where(l => Regex.IsMatch(l.Split('=')[0], c.KeyRx)).ToList(); var said = c.Find(log, Val(a));
                bool? ok = said == "" || a.Count == 0 ? (bool?)null : c.Judge(Val(a), said.ToLowerInvariant());
                if (ok == null && a.Count > 0 && frames != null && c.Frames?.Invoke(Val(a), frames) is { } told) { said = told.Item1; ok = told.Item2; }
                if (ok != null) checkedN++; if (ok == false) bad.Add(c.Name);
                var proof = c.Lines(log, 3); var core = Regex.Replace(said, @"^[^:]*not available: ", "").Trim('…');
                if (said != "" && !proof.Any(x => x.Contains(core))) { proof.Insert(0, said); if (proof.Count > 3) proof.RemoveAt(3); }   // (the line that decided it comes first)
                r.Items.Add(new Item { Name = c.Name, Asked = a, Said = said, Ok = ok, Proof = proof });
            }
            // the build's NVIDIA shader-heap setting (the Lab's driver profile) refused: always a finding, asked or not
            var heap = log.FirstOrDefault(HeapNote.LogSaysMissing);
            if (heap != null) { bad.Add("NVIDIA profile"); r.Items.Add(new Item { Name = "NVIDIA profile", Asked = { "the build's shader-heap setting" }, Said = heap.Trim(), Ok = false, Proof = { heap.Length > 300 ? heap.Substring(0, 300) + "…" : heap } }); }
            r.Upscaler = Upscale.Read(log); r.Started = StartedWith.Read(log);
            var given = asked.GroupBy(l => l.Trim('\uFEFF').Trim().Split('=')[0]).ToDictionary(g => g.Key, g => g.Last()); bool labs(string l) => given.TryGetValue(l.Split('=')[0], out var g) && g.EndsWith(LabsOwn);
            var unsure = r.Items.Where(x => x.Ok == null && x.Asked.Any(l => !labs(l))).Select(x => x.Name).ToList();
            // (settings of this test no rule reads: said, or "every setting shows" is told of ones nobody looked at)
            var unread = a0.Where(l => !labs(l) && QueueCheck.GameSetting(l) && !CheckRule.All.Any(c => Regex.IsMatch(l.Split('=')[0], c.KeyRx))).Select(l => l.Split('=')[0]).ToList();
            r.Ok = bad.Count > 0 ? false : unsure.Count > 0 || checkedN == 0 ? (bool?)null : true;
            r.Why = bad.Count > 0 ? "The game's log" + (r.Items.Any(x => x.Ok == false && x.Said.StartsWith("measured: ")) ? " or its measured frames show " : " shows ") + string.Join(", ", bad) + " didn't apply." + (unsure.Count > 0 ? " Can't confirm: " + string.Join(", ", unsure) + "." : "")
                : unsure.Count > 0 ? "Can't confirm " + string.Join(", ", unsure) + ": this build's log doesn't report " + (unsure.Count == 1 ? "it" : "them") + ", so " + (unsure.Count == 1 ? "it is" : "they are") + " not confirmed." + (checkedN > 0 ? " The rest show in the log." : "")
                : checkedN > 0 ? (unread.Count == 0 ? "Every setting it asked for shows" : "The settings the Lab can check show") + " in the game's log" + (frames != null && r.Items.Any(x => x.Said.StartsWith("measured: ")) ? " or in its measured frames." : ".") + (unread.Count > 0 ? " Not checked: " + string.Join(", ", unread.Take(6)) + (unread.Count > 6 ? $" and {unread.Count - 6} more" : "") + "." : "") : "Not checked: the game's log doesn't mention any setting this test asked for.";
            return r;
        }
        public static Dictionary<string, object> ToJson(Result r) => new Dictionary<string, object>
        {
            ["ok"] = r.Ok, ["why"] = r.Why, ["source"] = r.Source, ["checked_at"] = DateTime.Now.ToString("s"), ["upscaler"] = Upscale.ToJson(r.Upscaler),
            // (every setting the build itself says it started with, its value, and what set it: its options file or the environment)
            ["started_with"] = r.Started.Where(f => !Regex.IsMatch(f.Key, "gamertag|(^|_)(name|user|username|account|id|token|password|path|dir)$")).Select(f => (object)new Dictionary<string, object> { ["setting"] = f.Key, ["value"] = f.Value, ["from"] = f.From }).ToList(),
            ["items"] = r.Items.Select(i => (object)new Dictionary<string, object> { ["name"] = i.Name, ["asked"] = i.Asked.Cast<object>().ToList(), ["log_says"] = i.Said, ["ok"] = i.Ok, ["proof"] = i.Proof.Cast<object>().ToList() }).ToList(),
        };
        // Checks a log file against a switches list and writes settings-check.json into dir. Never throws (a check must not break a run).
        // skip: header lines that are not the game's (a Play log starts with the Lab's own three lines, its Settings line among them).
        public static Result Save(string dir, IEnumerable<string> asked, string logFile, string source, int skip = 0)
        {
            try
            {
                var whole = File.Exists(logFile) ? File.ReadAllLines(logFile).Skip(skip).ToArray() : new string[0]; var log = Window(whole);
                var r = log.Length == 0 ? new Result { Why = "No game log was kept, so its settings can't be checked." } : Run(asked, log, Measured.OfRun(dir, source, whole)); r.Source = source;
                U.Write(Path.Combine(dir, "settings-check.json"), Json.Write(ToJson(r)));
                return r;
            }
            catch (Exception e) { Diagnostics.Log("settings check", e, source); return null; }
        }
    }
}
