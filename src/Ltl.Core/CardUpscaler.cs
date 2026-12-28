// DLSS runs on NVIDIA cards only. A test on a PC with an AMD card uses AMD's FSR in its place where a build's own launcher
// asks for DLSS and the build has FSR (Put); what the person asks for is never changed, but said before the test (Note).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class CardUpscaler
    {
        const string Rr = @"(^|_)(DLSS_)?RR$|RAY_?RECON(STRUCTION)?$";
        static bool Dlss(string line) => line.Split(new[] { '=' }, 2) is { Length: 2 } kv && Regex.IsMatch(kv[0], SettingName.Upscaler) && Upscale.KindIn(kv[1].ToLowerInvariant()) == "dlss";
        // (not DLAA: that is DLSS at the full size, and FSR in its place would draw at the build's own scale, a smaller one)
        static bool FsrCanTake(string value) => Regex.IsMatch(value.Trim(), "^dlss([-_]?(rr|d))?$", RegexOptions.IgnoreCase);

        // Whether a build can use FSR: its program names AMD's files for it. (The word "fsr" says nothing: builds with DLSS only know it
        // too, to refuse it. The loader ending in _xbox is the game's own, which every build has.)
        public static bool HasFsr(Func<string, bool> has) => has("amd_fidelityfx_loader_dx12.dll") || has("amd_fidelityfx_dx12.dll");

        // The game draws on an AMD card, and no other card of the PC could run DLSS.
        public static bool OnAmd(Card main, IEnumerable<Card> all) => main?.Vendor == "amd" && !all.Any(c => c.Vendor == "nvidia" && !c.Software);

        // Puts FSR in the place of a launcher's DLSS into a test's environment and answers what it did (KEY=fsr). A test that names an
        // upscaler itself means it.
        public static List<string> Put(bool onAmd, Func<string, bool> has, IEnumerable<string> tests, IDictionary<string, string> env)
        {
            var did = new List<string>(); bool own(string l) => l.Split('=')[0] is var k && (Regex.IsMatch(k, SettingName.Upscaler) || Regex.IsMatch(k, Rr));
            var keys = env.Where(kv => Dlss(kv.Key + "=" + kv.Value) && FsrCanTake(kv.Value)).Select(kv => kv.Key).ToList(); if (!onAmd || keys.Count == 0 || tests.Any(own) || !HasFsr(has)) return did;
            foreach (var k in keys) { env[k] = "fsr"; did.Add(k + "=fsr"); }
            foreach (var k in env.Keys.Where(k => Regex.IsMatch(k, Rr) && Upscale.RrAsked(new[] { k + "=" + env[k] }) == true).ToList()) { env[k] = "0"; did.Add(k + "=0"); }   // (Ray Reconstruction is part of DLSS)
            return did;
        }

        // What to know before a test on such a PC; null: nothing.
        public static string Note(bool onAmd, Func<string, bool> has, IEnumerable<string> tests)
        {
            var asked = SettingsCheck.Asked(tests); bool dlss = asked.Any(Dlss) || Upscale.RrAsked(asked) == true, fsr = HasFsr(has);
            return !onAmd || !dlss ? null : "This test asks for DLSS, which needs an NVIDIA card. " + (fsr ? "On this PC's AMD card, choose AMD FSR as the upscaler. " : "") + "As it is, the result will say that DLSS did not apply, and it can't go on the Community board.";
        }
    }
}
