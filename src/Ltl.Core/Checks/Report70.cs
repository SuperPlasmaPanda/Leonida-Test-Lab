// Regression checks for GitHub issues #49, #71 and #72 (a build's own warning about NVIDIA's shader heap, taken for a setting of the Lab's
// that failed) and #70 (LMB 0.8.1 without its D3D12\D3D12Core.dll: "the game crashed", with nothing said about the missing file).
using System;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class Report70Checks
    {
        internal static void Run(Action<string, Action> step)
        {
            void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            step("reports #49, #71, #72: NVIDIA's shader heap, there or not", () =>
            {
                // (Tequila 0.8.2 says this of two settings: the heap, and a folder of its own for the driver's shaders)
                const string both = "2026-12-29T17:52:12.812152Z  WARN larp_gpu::nvprofile: NVIDIA driver profile: the shader heap / DXCache settings are not set, and writing them needs administrator rights: run `larp nvprofile` as administrator once setting=0x001abc0f value=0x80000000 dxcache_max_mb=16384 why=\"NvAPI_DRS_SetSetting: status -137\"";
                const string banner = "!!! REQUIRED NVIDIA SETUP MISSING -- BUILD WILL NOT WORK PROPERLY WITHOUT THIS !!!", small = "nvidia         shader heap: 512 MiB, the driver's default";
                bool Bad(string line, bool there) => SettingsCheck.Run(new string[0], new[] { line }, heapThere: there).Items.Any(i => i.Name == "NVIDIA profile" && i.Ok == false);
                Must(Bad(both, false), "a heap that isn't there was let pass"); Must(!Bad(both, true), "the heap is there, and it was called missing");
                Must(Bad(banner, true) && Bad(small, true), "a build that says how small its heap is was not believed");
                // a test's own run.json says whether it was there; Play asks the driver
                var dir = Lab.R("selftest-72"); Directory.CreateDirectory(dir);
                try
                {
                    var log = Path.Combine(dir, "game-log.txt"); File.WriteAllLines(log, new[] { both }); bool of(Func<bool> there) => SettingsCheck.Of(dir, new string[0], log, "selftest-72", 0, there).Items.Any(i => i.Name == "NVIDIA profile");
                    File.WriteAllText(Path.Combine(dir, "run.json"), "{\"shader_heap\":\"2048 MiB (0x80000000)\"}"); Must(!of(null), "a test with the heap was called one without");
                    File.WriteAllText(Path.Combine(dir, "run.json"), "{\"shader_heap\":null}"); Must(of(null), "a test without the heap was let pass"); Must(!of(() => true) && of(() => false), "the driver's own answer was not taken");
                }
                finally { Directory.Delete(dir, true); }
            });
            step("report #70: a build without its own DirectX file", () =>
            {
                string[] Record(params string[] more)
                {
                    var o = new[] { "crash record of larp-more-better-v0.8.1", Crash.ExitLine(unchecked((int)0xe06d7363)) }.Concat(more).Concat(new[] { "the game's own crash report: larp: unhandled exception 0xe06d7363 at KERNELBASE.dll+0x25369 (C++ .J = 0x887e0003 thrown)", Crash.LastLines, "  host device: no D3D12 device error=(0x887E0003)" }).ToList();
                    o.Insert(1, "likely cause: " + Crash.Cause(string.Join("\n", o))); return o.ToArray();
                }
                var gone = Record(Crash.LacksDirectXLine); Must(gone[1].Contains(Crash.NoDirectX) && gone[1].Contains(Runtimes.DirectXFile), gone[1]); Must(!BugReport.Worth(gone), "a file missing from the person's copy would be sent as a crash");
                var there = Record(); Must(there[1].Contains("DirectX version") && BugReport.Worth(there), "with the file there: " + there[1]);
                // another crash of a build without the file keeps its own cause
                var other = Crash.Cause(Crash.ExitLine(unchecked((int)0xc0000005)) + "\n" + Crash.LacksDirectXLine + "\n" + Crash.LastLines); Must(!other.Contains("DirectX"), other);
                var root = Lab.R("selftest-70"); var exe = Path.Combine(root, "larp.exe");
                try
                {
                    Directory.CreateDirectory(Path.Combine(root, "D3D12")); File.WriteAllText(exe, "D3D12SDKPath"); Must(Runtimes.NoDirectXBeside(exe), "not seen as missing");
                    File.WriteAllText(Path.Combine(root, "D3D12", "D3D12Core.dll"), ""); Must(!Runtimes.NoDirectXBeside(exe) && !Runtimes.LacksDirectX(exe, wait: true), "seen as missing though it is there");
                }
                finally { Directory.Delete(root, true); }
            });
            step("reported bug: a shader preparation whose DirectX file is missing says so and isn't sent as a fault of the Lab (report 92)", () =>
            {
                const string last = "Error: The D3D12 SDK version configuration of the host exe is invalid. (0x887E0003)";   // (VODKA Refactor 1.0.0's own last line)
                var gone = Runner.Stopped(1, last, () => true); Must(gone.StartsWith(Crash.NoDirectX) && gone.Contains(Runtimes.DirectXFile), gone);
                var other = Runner.Stopped(1, last, () => false); Must(other.Contains("another version") && !other.StartsWith(Crash.NoDirectX), other);
                Must(Runner.Stopped(1, "Error: no space", () => true) == "it ended with code 1", "another error was called a missing DirectX file");
                Must(!BugReport.PrepWorth(gone) && BugReport.PrepWorth(other) && BugReport.PrepWorth("it ended with code 1"), "the wrong ones are sent");
            });
        }
    }
}
