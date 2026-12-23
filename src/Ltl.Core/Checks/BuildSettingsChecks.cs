// Checks of BuildSettings.cs: no generated frames in a test, what a build says it started with, and the study of its files.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class BuildSettingsChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
        public static void Run(Action<string, Action> step)
        {
            step("frame generation off: a test never takes it over from a build's launcher", () =>
            {
                string put(Dictionary<string, string> env, string[] tests, params string[] has) => string.Join(" ", FrameGenOff.Put("THANOS_", w => has.Contains(w), tests, env));
                var e = new Dictionary<string, string> { ["THANOS_XESS_FG"] = "2", ["THANOS_ANTILAG2_FG"] = "0", ["THANOS_FSR_FG_PROXY"] = "1", ["THANOS_FSR_FG_VERSION"] = "3.1" };
                Must(put(e, new[] { "TIMED=30" }, "THANOS_FRAME_GENERATION") == "THANOS_XESS_FG= THANOS_FRAME_GENERATION=off", "Thanos: " + string.Join(" ", e));
                Must(e["THANOS_FRAME_GENERATION"] == "off" && !e.ContainsKey("THANOS_XESS_FG") && e.Count == 4, "the wrong settings were changed: " + string.Join(" ", e));
                e = new Dictionary<string, string> { ["THANOS_FRAME_GENERATION"] = "3x" };
                Must(put(e, new string[0], "THANOS_FRAME_GENERATION") == "THANOS_FRAME_GENERATION=off" && e["THANOS_FRAME_GENERATION"] == "off", "a launcher's 3x stayed");
                Must(put(new Dictionary<string, string>(), new string[0], "THANOS_FRAME_GENERATION", "THANOS_FRAME_GEN") == "THANOS_FRAME_GENERATION=off", "a part of the switch's name was taken for a switch");
                Must(BuildSettings.Inside(Path.Combine("x", "Game", "bin"), Path.Combine("x", "Game")) && !BuildSettings.Inside(Path.Combine("x", "Game 2"), Path.Combine("x", "Game")), "a folder beside the picked one counts as inside it");
                e = new Dictionary<string, string> { ["THANOS_FRAME_GENERATION"] = "2x" };
                Must(put(e, new[] { "THANOS_FRAME_GENERATION=2x" }, "THANOS_FRAME_GENERATION") == "" && e["THANOS_FRAME_GENERATION"] == "2x", "a test that asks for it was overruled");
                e = new Dictionary<string, string>(); Must(put(e, new string[0]) == "" && e.Count == 0, "a build without the switch was given one");
                Must(!FrameGenOff.Key("LARP_FRAME_GENERATOR") && !FrameGenOff.Key("BEER_ANTILAG_FG") && FrameGenOff.Key("NATIV64_VKX_DLSS_FG"), "the wrong names count as frame generation");
            });
            step("started with: each setting, its value in effect and who set it, from the build's own line", () =>
            {
                var log = new[] { "frame rate     60", @"settings       C:\Lab\Save copy\7952987A\settings.ini: 3 of 131 options set: hdr=off, frame_generation=2x, frame_generator=fsr; fixed by the environment: frame_rate=1000 (THANOS_FRAME_RATE), frame_generation=off (THANOS_FRAME_GENERATION)" };
                var f = StartedWith.Read(log); var fg = f.First(x => x.Key == "frame_generation");
                Must(f.Count == 4 && fg.Value == "off" && fg.From == "THANOS_FRAME_GENERATION" && f[0].From == "settings.ini", StartedWith.Words(f));
                f = StartedWith.Read(new[] { @"settings       C:\x\settings.ini: every option at default (the title's own values); fixed by the environment: frame_generation=off (LARP_FRAME_GENERATION)" });
                Must(f.Count == 1 && f[0].Value == "off", "a file at its defaults: " + StartedWith.Words(f));
                Must(StartedWith.Read(new[] { "settings are fine", "" }).Count == 0, "a line that is not one was read");
            });
            step("started with: a launcher's setting the Lab took out is not one the test asked for", () =>
            {
                var asked = SettingsCheck.AsGiven(new[] { "THANOS_XESS_FG=2   (from its launcher)", "THANOS_ANTILAG2_FG=force   (from its launcher)" }, new[] { "THANOS_XESS_FG=", "THANOS_FRAME_GENERATION=off" }, null);
                var r = SettingsCheck.Run(asked, new[] { "settings       settings.ini: 1 of 131 options set: hdr=off; fixed by the environment: frame_generation=off (THANOS_FRAME_GENERATION)" });
                Must(r.Items.First(i => i.Name == "Frame generation").Ok == true && r.Started.Count == 2, "off was not confirmed: " + r.Why);
            });
            step("frame generation in the log: at work is told from ready, failed and off (Thanos)", () =>
            {
                bool on(string l) => FrameGen.FromLog(new[] { l }) != null;
                Must(on("FSR frame generation: on, 1 generated to each frame of the title (2x)") && on("INFO FSR frame generation: AMD swap chain dispatched its first generated frame") && on("INFO XeSS frame generation: generating shown=2"), "at work was not seen");
                Must(!on("WARN XeSS frame generation: generating failed; paused for this frame result=-3") && !on("INFO FSR frame generation: AMD swap chain created version=3.1.4") && !on("INFO frame generation: off; the title's frames are presented as they are"), "not at work, taken for on");
            });
            step("settings study: what a build ships with, from any kind of file", () =>
            {
                var tree = Path.Combine(Path.GetTempPath(), "ltl-study-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path.Combine(tree, "bin"));
                try
                {
                    File.WriteAllLines(Path.Combine(tree, "bin", "Any Launcher.ini"), new[] { "FrameGen=FSR 2x", "D_motion_blur=off", "; Resolution=720p", "Resolution=1080p" });
                    File.WriteAllLines(Path.Combine(tree, "Play.cmd"), new[] { "set \"NEW_FRAME_RATE=60\"", "set NEW_UPSCALER=%UP%", "set NEW_HDR=1" });
                    var rows = SettingsStudy.Of(tree, null, "NEW_"); string got(string n) => string.Join(",", rows.First(r => r.Name == n).Shipped.Select(p => p.Value));
                    Must(got("Frame generation") == "FSR 2x" && got("Motion blur") == "off" && got("Resolution") == "1080p" && got("Frame cap") == "60" && got("HDR") == "1" && got("Upscaler") == "", "read: " + string.Join("; ", rows.Select(r => r.Name + "=" + got(r.Name))));
                    Must(SettingsStudy.FrameGeneration(rows[0]).Contains("ships with frame generation on"), "a build that ships with it on was not told");
                    rows = SettingsStudy.Rows("NEW_", new[] { "NEW_FRAME_GENERATION", "NEW_FRAME_GENERATOR" }, new SettingsStudy.Found[0]);
                    Must(SettingsStudy.FrameGeneration(rows[0]).Contains("NEW_FRAME_GENERATION=off") && rows[0].Switches.Count == 1, "its switch was not named");
                    // (kept when a build is added; one put there by hand is read once it has stopped changing, and again after an update)
                    var exe = Path.Combine(tree, "bin", "game.exe"); File.WriteAllText(exe, "NEW_FRAME_GENERATION"); var name = "check-" + Path.GetFileName(tree);
                    try
                    {
                        Must(BuildSettings.StillFilling(tree, exe, DateTime.UtcNow) && !BuildSettings.StillFilling(tree, exe, DateTime.UtcNow.AddMinutes(2)), "a folder being filled was not told from a finished one");
                        BuildSettings.Read(name, tree, exe); Must(BuildSettings.Note(name) != null && Json.L(BuildSettings.Kept(name), "settings").Any(), "what was read was not kept");
                        foreach (var d in Directory.GetDirectories(tree).Concat(new[] { tree })) Directory.SetLastWriteTimeUtc(d, DateTime.UtcNow.AddHours(-1));
                        var was = Json.S(BuildSettings.Kept(name), "read_from"); File.WriteAllText(exe, "NEW_FRAME_GENERATION, a newer one");
                        BuildSettings.Notice(new[] { new KnownBuild { Name = name, Dir = tree, Exe = exe } });
                        for (int i = 0; i < 100 && Json.S(BuildSettings.Kept(name), "read_from") == was; i++) System.Threading.Thread.Sleep(50);
                        Must(Json.S(BuildSettings.Kept(name), "read_from") is string now && now != was, "an updated build was not read again");
                    }
                    finally { File.Delete(BuildSettings.FileOf(name)); }
                    Must(SettingsStudy.Page("x", null, rows, "").Count > 10, "no page");
                }
                finally { Directory.Delete(tree, true); }
            });
        }
    }
}
