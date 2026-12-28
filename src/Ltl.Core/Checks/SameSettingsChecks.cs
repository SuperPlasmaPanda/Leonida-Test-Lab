// Checks of the settings shown for every build and set the same for all of them (SameSettings.cs, ExeWords.Names).
// Run by --selftest and --regression.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class SameSettingsChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
        // A build that has these names and words, and tells these values (KEY=value).
        static SameSettings.Build Made(string names, params string[] now)
        {
            var program = Encoding.ASCII.GetBytes(names); var set = now.Select(l => l.Split('=')).ToDictionary(p => p[0], p => p[1]);
            return new SameSettings.Build { Prefix = "NEWGAME_", Has = w => names.Contains(w), Names = n => ExeWords.HasName(program, n), Now = k => set.TryGetValue(k, out var v) ? v : "" };
        }
        static string Lines(SameSettings.Build b, string picks, bool test = false, List<string> missing = null) => string.Join(" ", SameSettings.Lines(SameSettings.Read(picks), b, test, missing).Select(x => x.Key + "=" + x.Value));

        internal static void Run(Action<string, Action> step)
        {
            step("a setting's exact name in a program: not a longer one that starts the same", () =>
            {
                bool Named(string program, string name) => ExeWords.HasName(Encoding.ASCII.GetBytes(program), name);
                Must(!Named("xLARP_RR_RAWLARP_RR_REFLECTION_BYPASS", "LARP_RR"), "LARP_RR read out of LARP_RR_RAW");
                Must(Named("LARP_RR_RAWLARP_RRLARP_HDR", "LARP_RR") && Named("LARP_HDR", "LARP_HDR") && !Named("", "LARP_HDR"), "a name of its own is not found");
            });
            step("the same settings for every build: each in its own names and words, and what it has not is told", () =>
            {
                const string all = "resolution=2560x1440;upscaler=dlss;scale=0.6667;rr=on;hdr=off;framegen=off;cap=off;vsync=off;blur=off";
                var own = Made("NEWGAME_RESOLUTIONNEWGAME_UPSCALERNEWGAME_UPSCALER_SCALENEWGAME_RRNEWGAME_HDRNEWGAME_FRAME_GENERATIONNEWGAME_FRAME_RATENEWGAME_VSYNC dlss unlimited"); var missing = new List<string>();
                var l = Lines(own, all, false, missing);
                Must(l == "NEWGAME_RESOLUTION=2560x1440 NEWGAME_UPSCALER=dlss NEWGAME_UPSCALER_SCALE=0.6667 NEWGAME_RR=on NEWGAME_HDR=0 NEWGAME_FRAME_GENERATION=off NEWGAME_FRAME_RATE=unlimited NEWGAME_VSYNC=0 INI:MOTION_BLUR=0" && missing.Count == 0, l + " | " + string.Join(",", missing));
                l = Lines(own, all, true); Must(l == "NEWGAME_RESOLUTION=2560x1440 NEWGAME_UPSCALER=dlss NEWGAME_UPSCALER_SCALE=0.6667 NEWGAME_RR=on NEWGAME_HDR=0", "a test: " + l);
                // Ray Reconstruction as a value of the upscaler (Nerr), whatever else has RR in its name
                var inUp = Made("NEWGAME_UPSCALERNEWGAME_RR_RAWNEWGAME_FRAME_RATE dlss-rr fsr", "NEWGAME_UPSCALER=dlss-rr"); missing.Clear();
                Must(Lines(inUp, "upscaler=dlss;rr=on;hdr=on;cap=off", false, missing) == "NEWGAME_UPSCALER=dlss-rr NEWGAME_FRAME_RATE=0" && string.Join(",", missing) == "HDR", "in the upscaler: " + Lines(inUp, "upscaler=dlss;rr=on;cap=off") + " | " + string.Join(",", missing));
                Must(Lines(inUp, "rr=off") == "NEWGAME_UPSCALER=dlss" && Lines(inUp, "rr=on") == "NEWGAME_UPSCALER=dlss-rr", "switched on and off"); missing.Clear();
                Must(Lines(inUp, "upscaler=fsr;rr=on", false, missing) == "NEWGAME_UPSCALER=fsr" && missing.Count == 1, "FSR with Ray Reconstruction"); missing.Clear();
                Must(Lines(inUp, "upscaler=xess;resolution=1920x1080", false, missing) == "" && missing.Count == 2, "an upscaler or a size it has not");
                Must(Lines(Made("NEWGAME_UPSCALER dlss-rr", "NEWGAME_UPSCALER=fsr"), "rr=off") == "", "off where it is not on");
            });
            step("every build's settings: shown as a person reads them", () =>
            {
                string Is(string id, SameSettings.Build b) => SameSettings.Shown(SameSettings.Of(id), b);
                var b = Made("NEWGAME_UPSCALERNEWGAME_RR_RAWNEWGAME_HDR dlss-rr", "NEWGAME_UPSCALER=dlss-rr", "NEWGAME_RESOLUTION=2560x1440", "NEWGAME_UPSCALER_SCALE=0.6666666666666666", "NEWGAME_FRAME_RATE=1000", "NEWGAME_VSYNC=0", "NEWGAME_FRAME_GENERATION=2x");
                var got = string.Join("|", SameSettings.All.Select(s => Is(s.Id, b) ?? "none"));
                Must(got == "2560 × 1440|DLSS|Quality|On||2x|No cap|Off|", got); Must(Is("vsync", Made("NEWGAME_HDR")) == null, "a setting it has not");
                Must(Is("scale", Made("", "NEWGAME_RENDER_SCALE=0.77")) == "77%" && Is("cap", Made("", "NEWGAME_FPS_CAP=60")) == "60", "another scale or cap");
            });
            step("the settings for tests are kept as they were picked, and a line that is none of them is left out", () =>
            {
                var p = SameSettings.Read("hdr=off;resolution=2560x1440;nope=1;rr="); Must(SameSettings.Write(p) == "resolution=2560x1440;hdr=off" && SameSettings.Read("").Count == 0, SameSettings.Write(p));
            });
        }
    }
}
