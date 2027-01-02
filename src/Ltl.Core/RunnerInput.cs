// How a test is started and driven unless it says otherwise (see RunnerSteps.cs): the menu keys and the turning camera, frame caps
// taken off, and the NVIDIA profile.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static partial class Runner
    {
        // How the deck test starts unless a test says otherwise: timed from the world, with the script that turns the camera.
        // (EXTERNAL=deck waits for a still picture of the deck and gives the menu script, so its camera stands still: a way to
        // look at one view, never a result, RunValid)
        internal const string TurningStart = "world:30";

        internal static bool UsesMenuInput(string timing, bool route) =>
            route || string.IsNullOrWhiteSpace(timing) || timing.Equals("deck", StringComparison.OrdinalIgnoreCase);

        internal static bool IsWarmUp(string label) => Regex.IsMatch(label ?? "", @"-warm$", RegexOptions.IgnoreCase);
        // Whether shaders are being made: a file written in the shader caches in the last minute (one heavy shader can take most of
        // that on one thread); with no cache folder to watch, what the game looks like (GameWatch).
        internal static bool StillMaking(bool watching, double? quietSeconds, string state) =>
            watching ? quietSeconds != null && quietSeconds < 60 : state == "compiling" || state.EndsWith("still compiling", StringComparison.Ordinal);

        // Every second while the game starts: the choice of the account stands until the next press (1.6 to 5 s with one every 4 s,
        // 25 Dec 2026). Then every 4 s, for a start that takes long: in the city the same button jumps.
        // soon: 4 is the list as it was before, which a saved preset may still hold.
        internal static string MenuInputScript(int soon = 40) =>
            "# Menu input for LTL benchmarks. No camera or movement commands.\r\n" +
            string.Join("\r\n", Enumerable.Range(1, 1200).Where(s => s <= soon && s >= 4 || s % 4 == 0).Select(s => $"{s}s press a")) + "\r\n";

        static void SetDefaultInput(string label, string timing, bool route, bool press, string prefix, Dictionary<string, string> env)
        {
            if (!press || string.IsNullOrEmpty(prefix) ||
                env.Keys.Any(k => k.EndsWith("_INPUT_SCRIPT", StringComparison.OrdinalIgnoreCase))) return;

            if (UsesMenuInput(timing, route))
            {
                var script = Lab.R("menu-input-v1.txt");
                var contents = MenuInputScript();
                if (U.Read(script) != contents) RunExport.WriteIndex(script, contents);
                env[prefix + "INPUT_SCRIPT"] = script;
                Event($"{label}: using menu-only controller input");
                return;
            }
            var spin = Path.Combine(Lab.Data, "Presets", "world-spin.txt");
            if (!File.Exists(spin)) spin = Path.Combine(Lab.AppDir, "world-spin.txt");
            if (File.Exists(spin)) env[prefix + "INPUT_SCRIPT"] = spin;
        }

        // A frame cap, V-sync or frame pacing setting, by its name (any prefix)
        internal static bool CapKey(string key) => Engine.All.Any(e => e.NoCap.Any(l => l.Split('=')[0].Equals(key, StringComparison.OrdinalIgnoreCase))) || Regex.IsMatch(key ?? "", @"^[A-Z][A-Z0-9]*_(FRAME_RATE|FRAME_CAP|FPS_LIMIT|FPS_CAP|MAX_FPS|VSYNC|FRAME_PACING)$", RegexOptions.IgnoreCase);

        // Uncapped: the build's no-cap lines put into env (prefix: the build's own, exe: its program, for what it knows), and a
        // launcher's or test's other cap keys (FRAME_CAP, FPS_LIMIT, ...) taken out of it; with CAP=keep the test's own stay.
        // rule: the no-cap lines a rule for this build gives instead (BuildRules.cs), with no other cap setting beside them.
        // Answers what it did, as lines (KEY=value, or KEY= for one taken out). A warm-up too: it is played with the settings of the timed runs.
        static List<string> Uncapped(Run r, string prefix, string exe, Dictionary<string, string> env, List<string> rule = null)
        {
            var did = new List<string>();
            // (CAP=keep: the test's own cap lines are meant, as the settings explorer's are, and kept; else they are replaced too)
            // (but one that asks for no cap gets the number every build takes: Cobalt 1.0.0 and NEAT 0.18.3 refuse "unlimited" and stay at 30)
            var mine = new HashSet<string>(r.Has("CAP=keep") ? r.Lines.Skip(1).Select(l => l.Split('=', 2)).Where(p => p.Length == 2).GroupBy(p => p[0].Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => !(Community.CapName(g.Key) && Community.NoCap(g.Last()[1]))).Select(g => g.Key) : new string[0], StringComparer.OrdinalIgnoreCase);
            Func<string, bool> has = w => !string.IsNullOrEmpty(exe) && File.Exists(exe) && ExeWords.Has(exe, w, true);
            foreach (var l in (rule ?? Community.NoCapLines(prefix, has)).Concat(BackgroundCaps(prefix, has)))
            {
                var kv = l.Split(new[] { '=' }, 2);
                if (mine.Contains(kv[0])) continue;
                env[kv[0]] = kv[1]; did.Add(l);
            }
            var caps = "^(FRAME_CAP|FPS_LIMIT|FPS_CAP|MAX_FPS" + (CapFile.Is(prefix, has) ? "|FRAME_RATE" : "") + ")$";   // (there any FRAME_RATE is a cap)
            bool Goes(string k) => rule != null ? CapKey(k) && !rule.Any(l => l.StartsWith(k + "=", StringComparison.OrdinalIgnoreCase)) : k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(k.Substring(prefix.Length), caps, RegexOptions.IgnoreCase);
            foreach (var k in env.Keys.Where(k => Goes(k) && !mine.Contains(k)).ToList())
            { env.Remove(k); did.Add(k + "="); }
            return did;
        }

        internal static List<string> CapsGiven(string prefix, string exe, Dictionary<string, string> env, List<string> rule, params string[] lines) => CapsGivenTo("check", prefix, exe, env, rule, lines);   // (for the self-checks)
        internal static List<string> CapsGivenTo(string label, string prefix, string exe, Dictionary<string, string> env, List<string> rule, params string[] lines) => Uncapped(new Run { Label = label, Lines = lines.Prepend(label).ToList() }, prefix, exe, env, rule);

        // Such a cap a build has without being asked (Beer: 30 fps) is not gone when its setting is left out: it is set so high that it
        // caps nothing, in a build whose program knows the setting. The Test Lab gives the keyboard back, so a timed game often is there.
        // (BACKGROUND_FPS is another kind: a list to choose from, off or up to 60. LarpCity, Cobalt, LarpSandwich and Warp refuse 1000, and a person's own 15 would stay)
        internal static IEnumerable<string> BackgroundCaps(string prefix, Func<string, bool> has) => new[] { "UNFOCUSED_FPS", "BACKGROUND_FPS" }.Where(k => has(prefix + k)).Select(k => prefix + k + (k == "BACKGROUND_FPS" ? "=off" : "=1000"));

        // A setting that caps a game whose window is in the background (LARP_UNFOCUSED_FPS, ..._BACKGROUND_FPS), any prefix.
        internal static bool BackgroundCapKey(string key) => Regex.IsMatch((key ?? "").Trim(), @"^[A-Z0-9]+_(UNFOCUSED|BACKGROUND)_(FPS|FRAME_RATE|FRAME_CAP)$", RegexOptions.IgnoreCase);

        static readonly Dictionary<string, string> NvProfileDone = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // The shader heap this program runs with (HeapNote.SizeIn), as the helper last said.
        static string ShaderHeapOf(string exe) { lock (NvProfileDone) return HeapNote.SizeIn(NvProfileDone.GetValueOrDefault(exe ?? "")); }
        // The helper's answer, or null when this exe was already done this session.
        static string EnsureNvProfile(string exe)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return null;
            lock (NvProfileDone) if (NvProfileDone.ContainsKey(exe)) return null;
            var said = Os.Helper.Request("nvprofile", new[] { exe }, 20000);
            if (!said.StartsWith("error", StringComparison.OrdinalIgnoreCase) || said.Contains("not a known game")) lock (NvProfileDone) NvProfileDone[exe] = said;   // (one that failed is tried again before the next test)
            return said;
        }
    }
}
