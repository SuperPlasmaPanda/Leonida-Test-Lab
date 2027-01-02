// A build without NVIDIA's DLSS file, or with it where its program doesn't look (DlssFile.cs). The log lines are Suspect Native 3.2.2's
// and VOID 2.0.5's own, from the PC, 31 Dec 2026.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class DlssFileChecks
    {
        // A PC whose card can use DLSS or not, with these builds in its Lab.
        internal sealed class Pc : IDisposable
        {
            readonly Func<bool> can = DlssFile.CanUse; readonly Func<IEnumerable<string>> builds = DlssFile.Builds; readonly Func<string, bool> signed = DlssFile.Signed;
            public Pc(bool canUse, Func<string, bool> good = null, params string[] programs) { DlssFile.CanUse = () => canUse; DlssFile.Builds = () => programs; DlssFile.Signed = good ?? (_ => true); }
            public void Dispose() { DlssFile.CanUse = can; DlssFile.Builds = builds; DlssFile.Signed = signed; }
        }

        internal static void Run(Action<string, Action> step)
        {
            void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            step("a build without NVIDIA's DLSS file is told where its own or another build's lies, and the person is told when there is none", () =>
            {
                var root = Lab.R("selftest-dlss"); if (Directory.Exists(root)) Directory.Delete(root, true);
                string make(string at, string words) { var f = Path.Combine(root, at.Replace('/', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, words); return f; }
                try
                {
                    var bare = make("bare/native/game.exe", "\0NEWG_DLSS_PATH\0"); var has = make("has/bin/larp.exe", ""); make("has/bin/dlss/nvngx_dlss.dll", "real"); var hasIn = Path.Combine(root, "has", "bin", "dlss");
                    var fake = make("a fake/larp.exe", ""); make("a fake/dlss/nvngx_dlss.dll", "changed"); bool good(string f) => File.ReadAllText(f) == "real";
                    string told(string exe) => string.Join(" ", Runtimes.Folders(exe, "NEWG_").Select(kv => kv.Key + "=" + kv.Value));
                    using (new Pc(true, good, fake, bare, has))
                    {
                        Must(told(bare) == "NEWG_DLSS_PATH=" + hasIn, "another build's signed file isn't used: " + told(bare)); Must(DlssFile.Note(bare, "NEWG_", true) == null, "a warning though a file is there");
                        var env = Runtimes.Folders(bare, "NEWG_").ToDictionary(kv => kv.Key, kv => kv.Value); Must(DlssFile.Borrowed(bare, "NEWG_", env)?.Contains(hasIn) == true, "the events don't say whose file it is");
                        Must(told(make("mute/larp.exe", "NEWG_DLSS_PATH_X")) == "", "a program that doesn't know the setting is told it");
                        var own = make("own/native/game.exe", "NEWG_DLSS_PATH"); make("own/bin/dlss/nvngx_dlss.dll", "its"); Must(told(own) == "NEWG_DLSS_PATH=" + Path.Combine(root, "own", "bin", "dlss"), "its own file in bin beside it isn't found: " + told(own));
                        Must(DlssFile.Borrowed(own, "NEWG_", Runtimes.Folders(own, "NEWG_").ToDictionary(kv => kv.Key, kv => kv.Value)) == null, "its own file is called another build's");
                        var near = make("near/game.exe", "NEWG_DLSS_PATH"); make("near/dlss/nvngx_dlss.dll", "its"); Must(told(near) == "" && DlssFile.Note(near, "NEWG_", true) == null, "a build that finds its own file by itself: " + told(near));
                    }
                    using (new Pc(true, good, fake, bare)) Must(told(bare) == "" && DlssFile.Note(bare, "NEWG_", true)?.Contains(DlssFile.Name) == true, "no file in the Lab, and nothing said: " + told(bare));
                    using (new Pc(false, good, has, bare)) Must(told(bare) == "" && DlssFile.Note(bare, "NEWG_", true) == null, "a card without DLSS");
                }
                finally { Directory.Delete(root, true); }
            });
            step("a run that asked for DLSS and didn't get it says so, and can't stand on the board as a DLSS run", () =>
            {
                const string at = "2026-12-31T21:41:19.684125Z  ", own = at + " INFO suspect_pc::render::upscaler: upscaler: the engine's own, the engine draws 0.667 of the output's width and height";
                foreach (var why in new[] { "nvngx_dlss.dll is missing: `suspect-native.exe get-dlss` fetches it", "this card or driver has none (Some(bad00004))" })
                {
                    var log = new[] { at + " WARN suspect_pc::render::dlss: DLSS: not to be had: " + why, at + " INFO suspect_pc::render::fsr: FSR: not to be had. Looked in SUSPECT_NATIVE_FSR_PATH (not set)", own, at + " INFO suspect_pc::engine::budget: the engine: 64 MiB for the back buffers of an output of 3840x2160" };
                    var r = SettingsCheck.Run(new[] { "SUSPECT_NATIVE_UPSCALER=dlss", "SUSPECT_NATIVE_RR=off" }, log); var i = r.Items.FirstOrDefault(x => x.Name == "Upscaler / RR");
                    Must(i?.Ok == false && i.Said.StartsWith("DLSS not available"), $"the check says {i?.Ok}: {i?.Said}");
                    Must(Community.Upscale(new Dictionary<string, object> { ["upscaler"] = Upscale.ToJson(r.Upscaler) }) == null, "it has a DLSS mode for the board");
                }
            });
        }
    }
}
