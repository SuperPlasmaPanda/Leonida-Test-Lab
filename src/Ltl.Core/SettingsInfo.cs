// What a setting is, for Play mode's Advanced list: a plain name, a one-line hint, a group, the kind of value and the
// values it takes. From a small table of the common ones, then the build's own source (its settings table, the comment
// above where it is read, the values its code matches), then a name made readable.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public class SetInfo
    {
        public string Key, Label, Hint, Group, Kind = "text", Default, Where;   // Kind: bool, int, float, choice, text
        public List<KeyValuePair<string, string>> Choices = new List<KeyValuePair<string, string>>();   // value, label
        public bool FromSource;
    }

    public static class SettingsInfo
    {
        public static readonly string[] Groups = { "Graphics", "Performance", "Controller", "Debug and other" };
        public static string GroupOf(string key, string hint = "")
        {
            var k = Regex.Replace(key ?? "", @"^[A-Z0-9]+?_", "");
            if (Regex.IsMatch(k, @"^(DS_|DUALSENSE|HAPTIC|PAD|TRIGGER|MOUSE|KEY|CONTROLS|PROMPTS|STICK|WHEEL|.*INVERT|.*SENS$|LMB|WALK|FLIGHT|MAP_|VEHICLE|KEYBOARD|ADS_)")) return "Controller";
            if (Regex.IsMatch(k, @"(LOG|DEBUG|DUMP|TRACE|TRACY|PIX|CHECK|TEST|WATCHDOG|STACKS|NAME_OBJECTS|NAMES|NOTE_|RECORD|CAPTURE|DRED|GBV|ASK_WHY|ADVISOR|EXIT|BENCH|DRIVE_|TRAINER|MENU_SHOT|VOICE_LOG)")) return "Debug and other";
            if (Regex.IsMatch(k, @"(UPSCAL|DLSS|FSR|XESS|DITTO|RESOLUTION|SCALE|HDR|SHARP|EXPOSURE|TEXTURE|ADAPTER|DISPLAY|TEARING|HUD|FRAME_GEN|GENERATOR|^RT_|BORDERLESS|STRETCH|NATIVE|BLUR|PANEL|DARK_TITLE|FIRST_PERSON|CVV|LANGUAGE|SHADOW|MVFG|FG_)")) return "Graphics";
            if (Regex.IsMatch(k, @"(FRAME_RATE|CAP|REFLEX|PRELOAD|PIPELINE|THREAD|WORKER|CORES|CACHE|DSTORAGE|HEAP|MEMORY|OPT_|SHADER|QUEUE|PERF|WAIT|SPIN|JOBS|WRITERS|STAGING|RESIDENCY|MB$|GB$|POOL|XMA|AUDIO|DSP)")) return "Performance";
            if (Regex.IsMatch(hint ?? "", @"\b(picture|upscal|resolution|sharp|hdr|brightness)", RegexOptions.IgnoreCase)) return "Graphics";
            if (Regex.IsMatch(hint ?? "", @"\b(controller|pad|mouse|keyboard|trigger)", RegexOptions.IgnoreCase)) return "Controller";
            if (Regex.IsMatch(hint ?? "", @"\b(faster|stutter|frame time|memory|threads?)\b", RegexOptions.IgnoreCase)) return "Performance";
            return "Debug and other";
        }

        // Put before a pattern for the picture's own size or scale: not the shadows', the HUD's or another part's of the game.
        internal const string OfThePicture = @"(?!.*(SHADOW|HUD|MENU|REFLECT|VOLUM|CLOUD|WATER|TEXTURE|PROBE|LOD|TIME|MOUSE|AUDIO|FONT|(^|_)(UI|RT|AO|GI)_))";

        // The common ones, whatever the engine's prefix (matched on the end of the name).
        static readonly (string rx, string label, string hint, string kind, string choices, string dflt)[] Known =
        {
            (SettingName.Upscaler, "Upscaler", "-", "choice", "dlss-rr=DLSS + Ray Reconstruction|dlss=DLSS|dlaa=DLAA|fsr=AMD FSR|xess=Intel XeSS|dittosr=DittoSR|off=Off (native)", null),
            (SettingName.Scale, "Render scale", "How big the game draws before the upscaler: lower is faster and softer.", "choice", "1=Native|0.77=Ultra quality|0.6667=Quality|0.58=Balanced|0.5=Performance|0.333=Ultra performance", null),
            (SettingName.Resolution, "Resolution", "-", "text", null, null),
            (SettingName.Cap, "Frame cap", "-", "choice", "30=30|40=40|60=60|120=120|240=240|unlimited=No cap", null),
            (@"D3D12_ADAPTER$|(^|_)ADAPTER$", "Graphics card", "Which graphics card the game draws on: part of its name (e.g. RTX). Empty: Windows' choice.", "text", null, null),
            (@"DS_TRIGGERS?$", "DualSense adaptive triggers", "-", "bool", null, null),
            (@"DS_LIGHT(BAR)?$", "DualSense light bar", "-", "bool", null, null),
            (@"DS_HAPTICS$", "DualSense haptics", "-", "bool", null, null),
            (@"DS_TOUCHPAD$", "DualSense touchpad", "The touchpad works as the map button.", "bool", null, null),
            (@"PERF_OVERLAY$", "Performance overlay", "-", "bool", null, "0"),
            (SettingName.Blur, "Motion blur", "-", "bool", null, null),
            (@"(^|_)HDR$", "HDR", "Windows must be in HDR mode too.", "bool", null, "0"),
            (@"HDR_(MAX|PEAK)_NITS$", "HDR peak brightness", "Brightest the picture goes, in nits (200 to 10000).", "int", null, null),
            (@"(^|_)RT_ULTRA$", "Extra ray tracing (RT Ultra)", "Ray tracing above the console's. Off: the game's own ray tracing, as on the console (still on). Raw and Max the most; Rr is tuned for Ray Reconstruction.", "choice", "off=Off|auto=Auto|crisp=Crisp|max=Max|raw=Raw|rr=Rr", "off"),
            (@"(^|_)RT_EXPERIMENTAL$", "Experimental ray tracing", "The ray tracing the console version leaves out. The higher ray tracing levels use it.", "choice", "off=Off|on=On", "off"),
            (@"(^|_)FRAME_GEN(ERATION)?$", "Frame generation", "Pictures made between the game's own frames: smoother, a little more delay. Needs DLSS or FSR. Tests keep it off.", "choice", "off=Off|2x=2x|3x=3x|4x=4x|5x=5x|6x=6x", "off"),
            (@"(^|_)FRAME_GENERATOR$", "Frame generator", "What makes the in-between pictures.", "choice", "dlss=NVIDIA DLSS|fsr=AMD FSR|skodar=Skodar (DLSS)|mvfg=MVFG|ditto=DittoSR", null),
            (@"HDR_PAPER_WHITE$", "HDR paper white", "How bright white menus and text are, in nits.", "int", null, null),
            (@"(^|_)REFLEX$", "NVIDIA Reflex", "Shorter delay between your input and the screen.", "bool", null, null),
            (@"(^|_)ANTI_?LAG2?$", "AMD Anti-Lag", "Shorter delay between your input and the screen, on AMD cards.", "bool", null, null),
            (@"(^|_)FSR_VERSION$", "FSR version", "Which of AMD's FSR upscalers to use (e.g. 3.1 or 4.0): one the FSR files beside the game have. Empty: the newest there.", "text", null, null),
            (@"(^|_)FSR_FG_VERSION$", "FSR frame generation version", "Which of AMD's FSR frame generators to use. Empty: the newest there.", "text", null, null),
            (@"(^|_)FSR_PATH$", "FSR files folder", "The folder with AMD's FSR files (amd_fidelityfx_loader_dx12.dll). Empty: the fsr folder beside the game.", "text", null, null),
            (@"(^|_)FSR4$", "FSR 4", "AMD's newest upscaler (RX 9000 cards), at this quality. Off: not used.", "choice", "0=Off|native=Native (anti-aliasing only)|ultra_quality=Ultra quality|quality=Quality|balanced=Balanced|performance=Performance|ultra_performance=Ultra performance", null),
            (@"DLSS_PRESET$", "DLSS preset", "NVIDIA's model for DLSS: newer letters are sharper.", "choice", "j=J|k=K|l=L|m=M|n=N|o=O", null),
            (@"DLSS_RR_PRESET$", "Ray Reconstruction preset", "NVIDIA's model for Ray Reconstruction.", "choice", "d=D|e=E|f=F", null),
            (@"SKIP_INTRO$|SKIP_BINK$", "Skip the intro videos", "-", "bool", null, null),
            (@"NO_TEARING$", "No tearing", "Waits for the screen: no torn frames, a little more delay.", "bool", null, null),
            (@"MOUSE_SENS$", "Mouse sensitivity", "-", "float", null, null),
            (@"MOUSE_INVERT_Y$", "Invert mouse up/down", "-", "bool", null, null),
            (@"(^|_)LOG$", "Log detail", "How much the game writes to its log.", "choice", "error=Errors|warn=Warnings|info=Info|debug=Debug|trace=Everything", null),
        };
        // Is this one of the common settings a player picks (picture, frame cap, controller...), the same in every build,
        // rather than a build's own inner switch?
        public static bool IsCommon(string key) => !string.IsNullOrEmpty(key) && (key.StartsWith("LAB:") || Known.Any(k => Regex.IsMatch(key, k.rx)));   // (LAB: the Test Lab's own Play picks, as Picture shape)

        static readonly Dictionary<string, Dictionary<string, SetInfo>> cache = new Dictionary<string, Dictionary<string, SetInfo>>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> busy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The build's own folder in Builds (its top folder): where its source is, if it has any.
        public static string TopDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            var b = Paths.Folder(Lab.Builds);
            string rest = dir.StartsWith(b, StringComparison.OrdinalIgnoreCase) ? dir.Substring(b.Length) : null;
            // (a launcher kept from where the Test Lab was before: the same build under this Builds folder)
            if (rest == null) { var i = dir.Replace('/', '\\').IndexOf(@"\Data\Builds\", StringComparison.OrdinalIgnoreCase); if (i < 0) return null; rest = dir.Substring(i + 13); }
            var first = rest.Split('\\', '/')[0]; return first == "" ? null : b + first;
        }

        // What the build's source says about its settings (null while it is read in the background; ready() is then called).
        public static Dictionary<string, SetInfo> FromSource(string top, string prefix, Action ready)
        {
            if (top == null || !Directory.Exists(top)) return new Dictionary<string, SetInfo>();
            var ck = top + "|" + prefix;
            lock (cache) { if (cache.TryGetValue(ck, out var have)) return have; if (busy.Contains(ck)) return null; busy.Add(ck); }
            System.Threading.Tasks.Task.Run(() =>
            {
                Dictionary<string, SetInfo> d; try { d = Scan(top, prefix); } catch { d = new Dictionary<string, SetInfo>(); }
                lock (cache) { cache[ck] = d; busy.Remove(ck); }
                try { ready?.Invoke(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            });
            return null;
        }

        static string Unq(string s) => Regex.Replace(s ?? "", @"\\(.)", "$1");
        static string CleanDoc(string s)
        {
            s = Regex.Replace(s ?? "", @"`([^`]*)`", "$1"); s = Regex.Replace(s, @"\[([^\]]+)\]\([^)]*\)", "$1"); s = Regex.Replace(s, @"\[`?([^\]`]+)`?\]", "$1");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            // first sentence or two, about 150 characters
            if (s.Length > 150) { var cut = s.IndexOf(". ", 60, StringComparison.Ordinal); s = cut > 0 && cut < 170 ? s.Substring(0, cut + 1) : s.Substring(0, 147).TrimEnd() + "…"; }
            return s;
        }

        static Dictionary<string, SetInfo> Scan(string top, string prefix)
        {
            var d = new Dictionary<string, SetInfo>(StringComparer.OrdinalIgnoreCase);
            var prefixes = new[] { "VICTORY_", prefix }.Where(p => !string.IsNullOrEmpty(p)).Distinct().ToArray();
            var keyRx = new Regex("\"((?:" + string.Join("|", prefixes.Select(Regex.Escape)) + ")[A-Z0-9_]*[A-Z0-9])\"");
            var files = Directory.EnumerateFiles(top, "*.rs", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(Paths.Inside(top, f), @"[\\/](target[^\\/]*|\.git)[\\/]", RegexOptions.IgnoreCase)).ToList();
            foreach (var f in files)
            {
                string text; try { text = File.ReadAllText(f); } catch { continue; }
                if (!keyRx.IsMatch(text)) continue;
                // 1) a settings table: Setting { label, about, page, choices, env: Some("KEY") }
                if (text.Contains("env: Some("))
                {
                    var consts = new Dictionary<string, string>();
                    foreach (Match cm in Regex.Matches(text, @"const\s+(\w+)\s*:\s*&\[Choice\]\s*=\s*&\[(.*?)\];", RegexOptions.Singleline)) consts[cm.Groups[1].Value] = cm.Groups[2].Value;
                    foreach (Match bm in Regex.Matches(text, @"Setting\s*\{(.*?)env:\s*Some\(""([A-Z0-9_]+)""\)", RegexOptions.Singleline))
                    {
                        var body = bm.Groups[1].Value; var key = bm.Groups[2].Value; if (body.Contains("Setting {")) body = body.Substring(body.LastIndexOf("Setting {", StringComparison.Ordinal));
                        var si = new SetInfo { Key = key, FromSource = true, Where = Path.GetFileName(f) };
                        var lm = Regex.Match(body, @"label:\s*""((?:[^""\\]|\\.)*)"""); if (lm.Success) si.Label = Unq(lm.Groups[1].Value);
                        var am = Regex.Match(body, @"about:\s*""((?:[^""\\]|\\.)*)""", RegexOptions.Singleline); if (am.Success) si.Hint = CleanDoc(Unq(am.Groups[1].Value));
                        var pm = Regex.Match(body, @"page:\s*Page::(\w+)");
                        var chm = Regex.Match(body, @"choices:\s*(&\[(.*?)\]|(\w+))\s*,", RegexOptions.Singleline);
                        var list = chm.Success ? (chm.Groups[2].Success && chm.Groups[2].Value != "" ? chm.Groups[2].Value : consts.TryGetValue(chm.Groups[3].Value, out var cv) ? cv : "") : "";
                        foreach (Match c in Regex.Matches(list, @"c\(\s*""([^""]*)""\s*,\s*([^)]*)\)")) si.Choices.Add(new KeyValuePair<string, string>(c.Groups[1].Value, c.Groups[1].Value));
                        if (si.Choices.Count == 2 && si.Choices.All(c => Regex.IsMatch(c.Key, "^(0|1)$"))) { si.Kind = "bool"; si.Choices.Clear(); }
                        else if (si.Choices.Count > 0) si.Kind = "choice";   // (on and off too: a switch would write 1 or 0, which a build that asks for the word does not know)
                        si.Group = pm.Success && pm.Groups[1].Value == "Picture" ? "Graphics" : GroupOf(key, si.Hint);
                        d[key] = si;
                    }
                }
                // 2) anywhere else the setting is read: the comment above it, the values its code matches, how it is parsed
                var lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    foreach (Match m in keyRx.Matches(lines[i]))
                    {
                        var key = m.Groups[1].Value;
                        d.TryGetValue(key, out var si); bool fresh = si == null;
                        if (fresh) si = new SetInfo { Key = key, FromSource = true, Where = Path.GetFileName(f) + ":" + (i + 1) };
                        if (string.IsNullOrEmpty(si.Hint))
                        {
                            var doc = new List<string>();
                            for (int j = i - 1; j >= Math.Max(0, i - 8); j--) { var t = lines[j].Trim(); var dm = Regex.Match(t, @"^(///?|//!)\s?(.*)$"); if (dm.Success) doc.Insert(0, dm.Groups[2].Value); else if (t != "" && !t.StartsWith("#[")) break; }
                            var trail = Regex.Match(lines[i], @"//\s*(.+)$"); if (doc.Count == 0 && trail.Success && !lines[i].Substring(0, trail.Index).Contains("\"//")) doc.Add(trail.Groups[1].Value);
                            var h = CleanDoc(string.Join(" ", doc)); if (h.Length >= 12 && !Regex.IsMatch(h, @"^(SAFETY|TODO|FIXME)")) si.Hint = h;
                        }
                        if (si.Kind == "text" || si.Kind == null)
                        {
                            // values matched right after it ( "x" => ... ), up to the catch-all
                            var ch = new List<string>();
                            for (int j = i + 1; j < Math.Min(lines.Length, i + 16); j++)
                            {
                                var t = lines[j].Trim(); if (t.StartsWith("_ =>") || t.StartsWith("}")) break;
                                var vm = Regex.Match(t, @"^((?:""[^""]{1,20}""\s*\|?\s*)+)=>"); if (!vm.Success) { if (ch.Count > 0) break; continue; }
                                foreach (Match q in Regex.Matches(vm.Groups[1].Value, @"""([^""]{1,20})""")) if (!ch.Contains(q.Groups[1].Value)) ch.Add(q.Groups[1].Value);
                            }
                            var near = string.Join("\n", lines.Skip(i).Take(7));
                            if (ch.Count >= 2 && ch.All(x => Regex.IsMatch(x, "^(0|1|on|off|true|false|yes|no)$")))
                            {
                                // (a switch writes 1 and 0: a build that knows only the words gets its own words)
                                if (ch.Any(x => x == "0" || x == "1")) si.Kind = "bool";
                                else { si.Kind = "choice"; si.Choices = new[] { ch.FirstOrDefault(x => !No(x)) ?? "on", ch.FirstOrDefault(No) ?? "off" }.Select(x => new KeyValuePair<string, string>(x, x)).ToList(); }
                            }
                            else if (ch.Count >= 2 && ch.Count <= 12) { si.Kind = "choice"; si.Choices = ch.Select(x => new KeyValuePair<string, string>(x, x)).ToList(); }
                            else if (Regex.IsMatch(near, @"parse::<f(32|64)>")) si.Kind = "float";
                            else if (Regex.IsMatch(near, @"parse::<(u|i)(8|16|32|64|size)>")) si.Kind = "int";
                            else if (Regex.IsMatch(near, @"==\s*""1""|!=\s*""0""|\.is_ok\(\)|env_flag|flag\(|== Ok\(""1""\)")) si.Kind = "bool";
                        }
                        if (fresh) d[key] = si;
                    }
                }
            }
            foreach (var si in d.Values) if (si.Group == null) si.Group = GroupOf(si.Key, si.Hint);
            return d;
        }

        static bool No(string word) => word == "off" || word == "false" || word == "no";

        // A setting's description: the small table first, then the source, then its name made readable.
        public static SetInfo Of(string key, Dictionary<string, SetInfo> src)
        {
            SetInfo s = null; src?.TryGetValue(key, out s);
            var kn = Known.FirstOrDefault(k => Regex.IsMatch(key, k.rx));
            var r = new SetInfo { Key = key, FromSource = s != null, Where = s?.Where };
            r.Label = kn.label ?? s?.Label ?? Readable(key);
            r.Hint = kn.hint == "-" ? "" : !string.IsNullOrEmpty(kn.hint) ? kn.hint : s?.Hint ?? "";
            bool itsWords = kn.kind == "bool" && s?.Kind == "choice" && s.Choices.Count == 2 && s.Choices.All(c => Regex.IsMatch(c.Key, "^(on|off|true|false|yes|no)$"));   // (a switch by the table, whose build asks for the words)
            if (kn.rx != null && kn.kind != "text" && !itsWords) { r.Kind = kn.kind; if (kn.choices != null) r.Choices = kn.choices.Split('|').Select(x => x.Split('=')).Select(p => new KeyValuePair<string, string>(p[0], p[1])).ToList(); }
            else if (s != null) { r.Kind = s.Kind; r.Choices = s.Choices.Select(c => new KeyValuePair<string, string>(c.Key, Readable1(c.Value))).ToList(); }
            else if (kn.rx != null) r.Kind = kn.kind;
            r.Default = kn.dflt ?? s?.Default;
            r.Group = s?.Group ?? GroupOf(key, r.Hint);
            if (Regex.IsMatch(key, @"(UPSCAL|RESOLUTION|ADAPTER)")) r.Group = "Graphics"; if (Regex.IsMatch(key, @"FRAME_RATE|PERF_OVERLAY")) r.Group = "Performance"; if (Regex.IsMatch(key, @"_DS_")) r.Group = "Controller";
            return r;
        }

        static readonly Dictionary<string, string> words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        { ["dlss"] = "DLSS", ["fsr"] = "FSR", ["hdr"] = "HDR", ["gpu"] = "GPU", ["cpu"] = "CPU", ["rt"] = "RT", ["ds"] = "DualSense", ["d3d12"] = "D3D12", ["hud"] = "HUD", ["xma"] = "XMA", ["pix"] = "PIX",
          ["mb"] = "MB", ["gb"] = "GB", ["rr"] = "RR", ["fg"] = "frame generation", ["dxc"] = "DXC", ["dxil"] = "DXIL", ["sdl"] = "SDL", ["ime"] = "IME", ["bc7"] = "BC7", ["lmb"] = "left-click", ["ads"] = "aim", ["sens"] = "sensitivity",
          ["opt"] = "optimise", ["mvfg"] = "MVFG", ["ui"] = "UI", ["ini"] = "ini", ["ms"] = "ms", ["us"] = "µs", ["s"] = "seconds", ["dred"] = "DRED", ["gbv"] = "GBV", ["dsp"] = "DSP", ["cvv"] = "CVV", ["nvidia"] = "NVIDIA", ["amd"] = "AMD" };
        public static string Readable(string key)
        {
            var parts = Regex.Replace(key ?? "", @"^[A-Z0-9]+?_", "").ToLowerInvariant().Split('_').Where(x => x != "").Select(w => words.TryGetValue(w, out var r) ? r : w).ToList();
            if (parts.Count == 0) return key; var s = string.Join(" ", parts);
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }
        static string Readable1(string v) => string.IsNullOrEmpty(v) ? v : Regex.IsMatch(v, @"^[a-z]") && !Regex.IsMatch(v, @"^\d") ? char.ToUpperInvariant(v[0]) + v.Substring(1) : v;
    }
}
