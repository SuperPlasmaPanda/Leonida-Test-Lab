// An AMD card in the Lab: made-up runs and logs, because no modern AMD card was at hand.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    // What builds write to their logs on an AMD card (the lines as the builds' own code writes them; no real card was at hand).
    static class AmdChecks
    {
        const string Context = "INFO beer_gpu::dlss: upscaler=\"FSR\" flags=0x2b hdr=true depth_inverted=true auto_exposure=false max_render=1712x960 max_upscale=2560x1440 upscaler: the title made its FidelityFX context";
        const string Made = "INFO beer_gpu::fsr: flags=0x2b title_flags=0x2b auto_exposure=false pre_exposure=None max_render=1712x960 max_upscale=2560x1440 headers=\"none\" runs=\"4.0.2\" FSR: the title's upscaler context made";
        static readonly string[] Start = { "resolution     output size this run: 2560x1440", "dlss           DLSS not there: DLSS is not available (FeatureInitResult Some(-1160773628))", "dlss           FSR: AMD FSR 4.0.2, at the title's own upscaler", "dlss           XeSS not there: its files are missing" };

        static object Check(string[] log, params string[] asked) => Json.Parse(Json.Write(SettingsCheck.ToJson(SettingsCheck.Run(asked, log))));
        static object AmdRun() => Json.Parse("{\"gpu_card\":{\"maker\":\"amd\",\"name\":\"AMD Radeon RX 9070 XT\"}}");

        public static void Run(Action<string, Action> step)
        {
            step("amd: FSR at work is read as FSR, with its mode and size", () =>
            {
                var log = Start.Concat(new[] { Made, Context }).ToArray(); var c = Check(log, "BEER_UPSCALER=fsr", "BEER_UPSCALER_MODE=quality"); var u = Json.At(c, "upscaler");
                if (Json.S(u, "kind") != "fsr" || Json.S(u, "mode") != "quality" || Community.Upscaler(AmdRun(), c) != "fsr" || Community.Size(null, c)?.Item2 != 1440 || !Json.B(c, "ok")) throw new Exception(Json.Write(c));
            });
            step("amd: FSR that the driver refused is not FSR at work, unless a later try was taken", () =>
            {
                const string no = "WARN beer_gpu::fsr: result=3 FSR: the title's upscaler context was not made: the runtime refused it; its dispatches record nothing and the output keeps what it had";
                var c = Check(Start.Concat(new[] { no, Context }).ToArray(), "BEER_UPSCALER=fsr", "BEER_UPSCALER_MODE=quality");
                if (!(Json.At(c, "ok") is bool ok) || ok || Community.Upscale(c) != null || Community.Size(null, c) != null) throw new Exception("passed: " + Json.Write(c));
                c = Check(Start.Concat(new[] { no, Context, Made, Context }).ToArray(), "BEER_UPSCALER=fsr", "BEER_UPSCALER_MODE=quality"); if (!Json.B(c, "ok")) throw new Exception(Json.Write(c));
            });
            step("amd: DLSS asked for where FSR made the picture did not apply", () =>
            {
                var c = Check(Start.Concat(new[] { Made, Context }).ToArray(), "BEER_UPSCALER=dlss"); if (!(Json.At(c, "ok") is bool ok) || ok) throw new Exception(Json.Write(c));
            });
            step("amd: a launcher's DLSS becomes FSR in a test, a person's own choice is only told", () =>
            {
                Card amd = new Card { Vendor = "amd" }, chip = new Card { Vendor = "amd", VramMb = 512 }, nv = new Card { Vendor = "nvidia" };
                if (!CardUpscaler.OnAmd(amd, new[] { amd, chip }) || CardUpscaler.OnAmd(nv, new[] { nv, chip }) || CardUpscaler.OnAmd(chip, new[] { nv, chip }) || CardUpscaler.OnAmd(null, new Card[0])) throw new Exception("which card");
                bool both(string w) => w == "amd_fidelityfx_loader_dx12.dll" || w == "nvngx_dlss.dll"; bool dlssOnly(string w) => w == "nvngx_dlss.dll" || w == "fsr";
                string put(bool on, Func<string, bool> has, string[] tests, params string[] launcher) { var env = launcher.ToDictionary(l => l.Split('=')[0], l => l.Split('=')[1]); var did = CardUpscaler.Put(on, has, tests, env); return string.Join(" ", did) + " | " + string.Join(" ", env.Select(kv => kv.Key + "=" + kv.Value)); }
                void is_(string got, string want) { if (got != want) throw new Exception($"{got}, not {want}"); }
                is_(put(true, both, new[] { "X_HDR=0" }, "X_UPSCALER=dlss-rr", "X_UPSCALER_MODE=quality", "X_RAY_RECONSTRUCTION=on"), "X_UPSCALER=fsr X_RAY_RECONSTRUCTION=0 | X_UPSCALER=fsr X_UPSCALER_MODE=quality X_RAY_RECONSTRUCTION=0");
                is_(put(true, both, new[] { "X_UPSCALER=dlss" }, "X_UPSCALER=dlss"), " | X_UPSCALER=dlss"); is_(put(true, dlssOnly, new string[0], "X_UPSCALER=dlss"), " | X_UPSCALER=dlss");
                is_(put(false, both, new string[0], "X_UPSCALER=dlss"), " | X_UPSCALER=dlss"); is_(put(true, both, new string[0], "X_UPSCALER=xess"), " | X_UPSCALER=xess"); is_(put(true, both, new string[0], "X_UPSCALER=dlaa"), " | X_UPSCALER=dlaa");
                string note(bool on, Func<string, bool> has, params string[] tests) => CardUpscaler.Note(on, has, tests) ?? "";
                if (!note(true, both, "X_UPSCALER=dlss").Contains("choose AMD FSR") || !note(true, both, "X_RR=1").Contains("NVIDIA") || note(true, dlssOnly, "X_UPSCALER=dlss").Contains("choose") || note(true, dlssOnly) != "" || note(true, both, "X_UPSCALER=fsr") != "" || note(false, dlssOnly, "X_UPSCALER=dlss") != "") throw new Exception("what is told");
            });
            step("upscaler of a result: what the log shows at work, whatever was asked, and no name where it gives none", () =>
            {
                object nv = Json.Parse("{\"gpu_card\":{\"maker\":\"nvidia\"}}"); void Is(string got, string want) { if (got != want) throw new Exception($"{got ?? "nothing"}, not {want ?? "nothing"}"); }
                object Up(string upscaler) => Json.Parse("{\"upscaler\":" + upscaler + "}");
                Is(BoardFacts.Upscaler(AmdRun(), Check(Start.Concat(new[] { Made, Context }).ToArray(), "BEER_UPSCALER=dlss")), "FSR Quality");
                Is(BoardFacts.Upscaler(AmdRun(), Check(Start, "BEER_UPSCALER=fsr")), null); Is(BoardFacts.Upscaler(nv, null), null);
                Is(BoardFacts.Upscaler(nv, Up("{\"kind\":\"xess\",\"mode\":\"balanced\"}")), "XeSS Balanced"); Is(BoardFacts.Upscaler(nv, Up("{\"kind\":\"fsr\"}")), "FSR"); Is(BoardFacts.Upscaler(nv, Up("{\"kind\":\"dlss\",\"mode\":\"dlaa\"}")), "DLAA");
                Is(BoardFacts.Upscaler(nv, Up("{\"kind\":null,\"mode\":\"quality\"}")), "Upscaler Quality"); Is(BoardFacts.Upscaler(nv, Up("{\"mode\":\"quality\"}")), "DLSS Quality");
                Is(BoardFacts.Short(BoardFacts.Upscaler(nv, Up("{\"kind\":\"dlss\",\"mode\":\"quality\",\"ray_reconstruction\":true}"))), "DLSS Quality RR");
            });
            step("compare: two tests on other cards or with another upscaler say so, and are compared all the same", () =>
            {
                string id = "wc-cards-" + Environment.ProcessId, a = id + "-a-r1", b = id + "-b-r1";
                void Made(string label, string card, string kind)
                {
                    var dir = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)); Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "run.json"), "{\"label\":\"" + label + "\",\"pc\":{\"os\":\"Windows\",\"gpu\":\"" + card + "\"}}"); File.WriteAllText(Path.Combine(dir, "settings-check.json"), "{\"upscaler\":{\"kind\":\"" + kind + "\",\"mode\":\"quality\"}}");
                }
                try
                {
                    Made(a, "NVIDIA GeForce RTX 5070 Ti", "dlss"); Made(b, "AMD Radeon RX 9070 XT", "fsr");
                    Setup S(string label) => new Setup { Key = label, Mode = "X", Build = "x", Labels = label, Samples = new[] { 40.0 }, Runs = 1, Med = 40 };
                    var rows = Setups.BuildDiffs(S(a), S(b), out _); bool says(string name, string x, string y) => rows.Any(r => r.Name == name && r.A == x && r.B == y);
                    if (!says("Graphics card", "RTX 5070 Ti", "RX 9070 XT") || !says("Upscaler used", "DLSS Quality", "FSR Quality")) throw new Exception(string.Join(" | ", rows.Select(r => $"{r.Name}: {r.A} / {r.B}")));
                    var text = CompareExport.ChatText(S(a), S(b)); if (!text.Contains("1 run, FSR Quality") || !text.Contains("A on NVIDIA GeForce RTX 5070 Ti, B on AMD Radeon RX 9070 XT")) throw new Exception(text);
                }
                finally { foreach (var l in new[] { a, b }) { var d = Path.Combine(Lab.Export, Report.BuildName(l)); if (Directory.Exists(d)) Directory.Delete(d, true); } }
            });
            step("amd: the driver's files and the upscaler's are told apart by name", () =>
            {
                foreach (var (file, what) in new[] { ("amdxc64.dll", "the graphics driver"), ("amdxx64.dll", "the graphics driver"), ("amdxcffx64.dll", "the upscaler"), ("amd_fidelityfx_dx12.dll", "the upscaler"), ("libxess.dll", "the upscaler") })
                    if (!Analysis.ModuleName(file).StartsWith(what + " (")) throw new Exception(file + ": " + Analysis.ModuleName(file));
            });
            step("amd: a build with DLSS only keeps the game's own upscaler", () =>
            {
                foreach (var no in new[] { "WARN hustler_pc::render::upscaler: upscaler: no DLSS, the engine keeps its own: the card is not NVIDIA's", "INFO hustler_pc::upscaler: the upscaler: there is no DLSS: NGX has no DLSS here (0xbad00001)" })
                {
                    var c = Check(new[] { no }, "LARP_UPSCALER=dlss", "LARP_UPSCALER_MODE=quality"); var u = Json.At(c, "upscaler");
                    if (!(Json.At(c, "ok") is bool ok) || ok || Json.S(u, "dlss_missing") == null || Json.S(u, "kind") != null || Community.Upscaler(AmdRun(), c) != null) throw new Exception(Json.Write(c));
                }
            });
        }
    }
}
