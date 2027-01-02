// What a reader needs to judge the fps on the leaderboard's share picture (Ui/Share.cs): the PC, picture size, upscaler, frame cap and
// Lab version of its runs, as each run's report and the game's log have them. What is the same in all of them is said once, the rest
// under the build it belongs to.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class BoardFacts
    {
        // The facts of a run, in the order they are shown. The first four are the PC.
        static readonly string[] Names = { "graphics card", "processor", "memory", "system", "picture size", "upscaler", "fps cap", "frame generation", "Lab version" };
        public const int OfPc = 4;
        // (off unless a run says otherwise, so a run that says nothing is not called unknown)
        const int UpscalerFact = 5, FrameGeneration = 7;

        // run: run.json, check: settings-check.json. null: neither says.
        public static string[] Of(object run, object check)
        {
            var pc = Json.At(run, "pc");
            var ram = Json.N(pc, "ram_gb"); var size = Community.Size(run, check) ?? AskedSize(run, check);
            return new[]
            {
                Part(Json.S(Json.At(run, "gpu_card"), "name") ?? Json.S(pc, "gpu")), Part(Json.S(pc, "cpu")), ram > 0 ? U.F(ram.Value, "0") + " GB RAM" : null,
                pc == null ? null : SavedResult.SystemOfPc(pc) == "linux" ? "Linux" : "Windows",
                size == null ? null : size.Item1 * 9 == size.Item2 * 16 ? size.Item2 + "p" : size.Item1 + "×" + size.Item2,
                Upscaler(run, check) ?? AskedUpscaler(run, check), Cap(check),
                Item(check, "Frame generation") is { } fg && Json.B(fg, "ok") && Regex.IsMatch(Asked(fg) ?? "", "^(1|on|true|[2-9]x?)$", RegexOptions.IgnoreCase) ? "frame generation on" : null,
                Json.S(run, "test_lab_version") is { Length: > 0 } lab ? "Lab " + lab : null,
            };
        }

        // builds: the facts of every run of each build. Shared: the same in all of them (null: not). Own: for each build, what is not.
        public static (string[] Shared, List<string>[] Own) Split(IReadOnlyList<IReadOnlyList<string[]>> builds)
        {
            var all = builds.SelectMany(b => b).ToList();
            var shared = Names.Select((_, i) => all.Select(f => f[i]).Distinct().Count() == 1 ? all[0][i] : null).ToArray();
            string own(IReadOnlyList<string[]> runs, int i)
            {
                var said = runs.Select(f => f[i]).Where(v => v != null).Distinct().ToList();
                return said.Count > 0 ? string.Join(" and ", said) : i == FrameGeneration ? null : Names[i] + " not known";
            }
            var differ = Enumerable.Range(0, Names.Length).Where(i => all.Select(f => f[i]).Distinct().Count() > 1).ToList();
            return (shared, builds.Select(b => differ.Select(i => own(b, i)).Where(v => v != null).ToList()).ToArray());
        }

        // The picture a run drew: its size, and the upscaler with its mode. null: not known. Runs that differ in it are never averaged:
        // 4K costs far more than 1440p, whatever the game was drawn at before. (Not from the game's log, which is long: of every run.)
        internal static (string Size, string Upscaler) Picture(object run, string label)
        {
            if (run == null) return (null, null);
            var f = Of(run, Json.Parse(U.Read(Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "settings-check.json")))); return (f[UpscalerFact - 1], f[UpscalerFact]);
        }
        // The picture settings each of some builds is ranked among, in words: "4K, DLSS Quality". What one's runs don't say is taken to be
        // as in the picture most of the others have, of those it can be.
        internal static string[] Pictures(IReadOnlyList<(string Size, string Upscaler)> of)
        {
            var known = of.Where(p => p.Size != null && p.Upscaler != null).GroupBy(p => p).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
            return of.Select(p =>
            {
                var like = known.Where(k => (p.Size ?? k.Size) == k.Size && (p.Upscaler ?? k.Upscaler) == k.Upscaler).Append(p).First();
                return string.Join(", ", new[] { like.Size == "2160p" ? "4K" : like.Size, like.Upscaler }.Where(x => x != null)) is { Length: > 0 } said ? said : "picture settings not known";
            }).ToArray();
        }
        // The files of a run, read.
        public static string[] OfRun(string label) => Of(SavedResult.ReadReport(label), CheckOf(label));
        static object CheckOf(string label) => Report.RunDir(label) is string dir ? Community.CheckOf(dir) : null;
        static string UsedIn(string label) => Upscaler(SavedResult.ReadReport(label), CheckOf(label));

        // A card's or processor's name without its maker and its number of cores.
        static string Part(string name)
        {
            var n = Regex.Replace(name ?? "", @"\((R|TM)\)", "", RegexOptions.IgnoreCase);
            n = Regex.Replace(n, @"^\s*(NVIDIA GeForce|NVIDIA|AMD Radeon|AMD|Intel)\s+|\s+\d+-Core Processor|\s+Processor|\s+CPU @.*$", "", RegexOptions.IgnoreCase).Trim();
            return n == "" ? null : n;
        }
        // The upscaler that made a run's picture and its mode, as the game's log has them, whatever was asked for: "DLSS Quality", "FSR Balanced".
        // null: none at work, or the log does not say.
        public static string Upscaler(object run, object check)
        {
            var seen = Json.At(check, "upscaler") as IDictionary<string, object>; if (seen == null) return null;
            // (a log that names none is not called DLSS here; a check from before the Lab knew others has no "kind", and was DLSS)
            var kind = seen.TryGetValue("kind", out var k) && k == null && !Json.B(seen, "ray_reconstruction") ? null : Community.Upscaler(run, check);
            return Community.Upscale(check) is string mode ? UpscalerWords(kind, mode, seen) : Json.S(seen, "kind") == null || kind == null ? null : Upscale.Name(kind);
        }
        // Of a test's newest run whose files say it, short enough for a list.
        public static string UpscalerOf(string labels) => (labels ?? "").Split('|').Where(l => l != "").Reverse().Select(l => Short(UsedIn(l))).FirstOrDefault(u => u != null);
        public static string CardOf(string labels) => (labels ?? "").Split('|').Where(l => l != "").Reverse().Select(l => OfRun(l)[0]).FirstOrDefault(c => c != null);
        internal static string Short(string upscaler) => upscaler?.Replace(" with Ray Reconstruction", " RR");
        static string UpscalerWords(string kind, string mode, object seen)
        {
            var name = kind == "dlss" ? "DLSS" : kind == "xess" ? "XeSS" : kind == "fsr" ? "FSR" : "Upscaler";
            var words = mode == "dlaa" ? (kind == "dlss" ? "DLAA" : name + " at full size")
                : name + " " + (mode != "other" ? U.Pretty(mode, false)[0] : Json.N(seen, "ratio") is > 0 and var r ? U.F(r * 100, "0") + "%" : "in a mode of its own");
            return words + (Json.B(seen, "ray_reconstruction") ? " with Ray Reconstruction" : "");
        }
        // Some builds' logs name no picture size and no upscaler (Darner, Tequila's native game). Then: what the build says it started with,
        // else what the test asked for, as the leaderboard shows it. Never where the log says it was refused, or that no upscaler was at work.
        static Tuple<int, int> AskedSize(object run, object check)
        {
            if (Refused(Item(check, "Picture size"))) return null;
            var m = Regex.Match(StartedWith(check, "resolution") ?? "", @"^\s*(\d{3,5})\s*[x×]\s*(\d{3,5})\s*$");
            return m.Success ? Tuple.Create(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : Community.Asked(run);
        }
        static string AskedUpscaler(object run, object check)
        {
            var seen = Json.At(check, "upscaler"); if (new[] { "kind", "mode", "dlss_missing", "xess_missing", "fsr_missing" }.Any(k => Json.S(seen, k) != null) || !Json.B(Item(check, "Upscaler / RR"), "ok") || Refused(Item(check, "Upscaler mode"))) return null;
            string asked(string name) => Json.L(run, "launcher_settings").Concat(Json.L(run, "extra_settings")).Select(l => Regex.Match(Convert.ToString(l) ?? "", @"^\w+=[^\s(]*").Value.Split('=')).Where(p => p.Length == 2 && Regex.IsMatch(p[0], name)).Select(p => p[1]).LastOrDefault();
            var kind = (StartedWith(check, "upscaler") ?? asked(SettingName.Upscaler) ?? "").ToLowerInvariant(); bool rr = kind == "dlss-rr"; if (rr) kind = "dlss";
            if (kind == "dlaa") return "DLAA"; if (!(kind is "dlss" or "fsr" or "xess")) return null;
            var mode = new[] { StartedWith(check, "upscaler_mode"), asked(SettingName.Scale) }.Select(v => Upscale.ModeOf(Upscale.RatioOf(v))).FirstOrDefault(m => m != null);
            return (mode == null ? Upscale.Name(kind) : UpscalerWords(kind, mode, null)) + (rr ? " with Ray Reconstruction" : "");
        }
        static bool Refused(object item) => item is IDictionary<string, object> i && i.TryGetValue("ok", out var ok) && ok is false;
        static string StartedWith(object check, string setting) => Json.L(check, "started_with").Where(s => string.Equals(Json.S(s, "setting"), setting, StringComparison.OrdinalIgnoreCase)).Select(s => Json.S(s, "value")).LastOrDefault(v => !string.IsNullOrWhiteSpace(v));
        // (what was asked for counts only where the log does not say it was refused)
        static string Cap(object check)
        {
            var item = Item(check, "Frame cap"); var asked = Asked(item); if (string.IsNullOrEmpty(asked) || Refused(item)) return null;
            return Community.NoCap(asked) ? "no fps cap" : asked + " fps cap";
        }
        static object Item(object check, string name) => Json.L(check, "items").FirstOrDefault(i => Json.S(i, "name") == name);
        static string Asked(object item) => Json.L(item, "asked").Select(a => a as string ?? "").Where(l => l.Contains('=') && !l.Split('=')[0].Contains("PACING")).Select(l => l.Substring(l.IndexOf('=') + 1).Trim()).LastOrDefault();
    }
}
