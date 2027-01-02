// Regression checks for what a tester of 4.0.0 ran into (29 Dec 2026): the size set on the Play page not used in tests, renamed builds
// refused by the results website, runs thrown away for one key, and failed adds that did not say why.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class TesterChecks
    {
        static void Same(object got, object want, string what) { if (!Equals(got, want)) throw new Exception($"{what}: {got ?? "nothing"} instead of {want ?? "nothing"}"); }
        internal static void Run(Action<string, Action> step)
        {
            step("tester: a test takes the picture set on the build's own Play page, and nothing else of it", () =>
            {
                var b = new SameSettings.Build { Prefix = "ZQ_", Names = n => new[] { "ZQ_RESOLUTION", "ZQ_UPSCALER", "ZQ_FRAME_RATE" }.Contains(n), Has = w => true };
                var play = new Dictionary<string, string> { ["ZQ_RESOLUTION"] = "2560x1440", ["ZQ_FRAME_RATE"] = "60", ["ZQ_UPSCALER"] = "" };
                string of(params string[] had) => string.Join(" ", SameSettings.FromPlay(play, b, had).Select(x => x.Key + "=" + x.Value));
                Same(of(), "ZQ_RESOLUTION=2560x1440", "its own size"); Same(of("zq_resolution"), "", "picked for all builds already");
            });
            step("tester: a build that was renamed keeps its version for the results website", () =>
            {
                var file = Lab.R("display-names.txt"); var before = System.IO.File.Exists(file) ? U.Read(file) : null;
                try
                {
                    U.SetName("zq-fork-1.2.0", "My favourite"); U.SetName("zq-bare", "Bloody-GeForce 1.0.2"); U.SetName("zq-none", "Something");
                    Same(string.Join("|", Community.Named("zq-fork-1.2.0")), "My favourite|1.2.0", "its own version"); Same(string.Join("|", Community.Named("zq-bare")), "Bloody GeForce|1.0.2", "the version in the new name");
                    Same(Community.VersionIn("zq-bare (bin)") != "", true, "a second program of it"); Same(Community.VersionIn("zq-none"), "", "none anywhere"); Same(Community.VersionIn("zq-none (path tracing)"), "", "path tracing is no version");
                    Same(string.Join("|", Community.Named("zq-plain-0.9")), "Zq Plain|0.9", "never renamed");
                }
                finally { foreach (var n in new[] { "zq-fork-1.2.0", "zq-bare", "zq-none" }) U.SetName(n, ""); if (before == null) System.IO.File.Delete(file); }
            });
            step("tester: a build that can't be added says why", () =>
            {
                Same(Engine.NoGame(new[] { "readme.txt" }), null, "nothing in it"); Same(Engine.NoGame(new[] { "a.txt", "Bloody 1.0.2.7z" }).Contains("Unpack it first") && Engine.NoGame(new[] { "a.txt", "Bloody 1.0.2.7z" }).Contains("Bloody 1.0.2.7z"), true, "still packed");
                Same(Engine.NoGame(new[] { "setup.exe", "x.zip" }).Contains("(setup.exe)"), true, "another program");
                Same(Runner.CompilerSays(new[] { "   Compiling a v1", "warning: unused", "error[E0432]: unresolved import `x`", "error: could not compile `a` due to 1 error" }), "unresolved import `x`", "the compiler's error");
                Same(Runner.CompilerSays(new[] { "error: could not compile `a`" }), "could not compile `a`", "only that"); Same(Runner.CompilerSays(new[] { "   Finished" }), null, "none");
                var bloody = Path.Combine(Path.GetTempPath(), "ltl-notsetup-" + Guid.NewGuid().ToString("N")); var bin = Path.Combine(bloody, "files", "bin");
                try
                {
                    Directory.CreateDirectory(bin); File.WriteAllText(Path.Combine(bloody, "Bloody.exe"), "MZ a launcher"); File.WriteAllText(Path.Combine(bin, "a-builder.exe"), "MZ pc-program bloody.dll");
                    Same(Hustler.NotSetUp(bloody), "Bloody.exe", "its launcher makes the program"); Same(Engine.WhyNone(bloody).Contains("(Bloody.exe) once"), true, "and the Lab says so");
                    File.Delete(Path.Combine(bin, "a-builder.exe")); Same(Hustler.NotSetUp(bloody), null, "no such tool");
                    var one = Path.Combine(bloody, "Bloody.exe"); File.WriteAllText(one, "MZ\0pc-program\0"); Same(Hustler.NotSetUp(bloody), null, "a bare tool");
                    File.WriteAllText(one, "MZ\0pc-program\0SUSPECT_NATIVE_GAME_DIR\0SUSPECT_NATIVE_LOG\0SUSPECT_NATIVE_HOME\0"); Same(Hustler.NotSetUp(bloody), "Bloody.exe", "one program that carries the whole build");
                }
                finally { Directory.Delete(bloody, true); }
                Same(Net.IsMicrosoft(new Uri("https://download.visualstudio.microsoft.com/x")), true, "Microsoft's host"); Same(Net.IsMicrosoft(new Uri("https://evilmicrosoft.com/x")) || Net.IsMicrosoft(new Uri("https://microsoft.com.evil.net/x")) || Net.IsMicrosoft(new Uri("http://download.visualstudio.microsoft.com/x")), false, "others");
                var src = Path.Combine(Path.GetTempPath(), "ltl-source-" + Guid.NewGuid().ToString("N"));
                void app(string name, string toml, string rs) { Directory.CreateDirectory(Path.Combine(src, "apps", name, "src")); File.WriteAllText(Path.Combine(src, "apps", name, "Cargo.toml"), toml); File.WriteAllText(Path.Combine(src, "apps", name, "src", "main.rs"), rs); }
                try
                {
                    app("fork", "[package]\r\nname = \"fork\"\r\nversion.workspace = true\r\n\r\n[dependencies]\r\n", "struct Run { execute: bool }"); File.WriteAllText(Path.Combine(src, "Cargo.toml"), "[workspace]\r\nmembers = [\"apps/*\"]\r\n");
                    var e = Engine.OfSource(src); Same(e?.Package + "|" + e?.Exe, "fork|fork.exe", "a renamed fork's source"); app("tool", "[package]\nname = \"tool\"\n[[bin]]\nname = \"tool-x\"\npath = \"src/main.rs\"\n", "fn main() {}");
                    Same(Engine.OfSource(src)?.Package, "fork", "beside a tool"); app("two", "[package]\nname = \"two\"\n[[bin]]\nname = \"two-x\"\n", "execute"); Same(Engine.OfSource(src), null, "two games"); Same(string.Join(",", Engine.SourcePrograms(src).Select(p => p.Program).OrderBy(p => p)), "fork,two-x", "named");
                    app("victory", "[package]\nname = \"victory\"\n", "execute"); Same(Engine.OfSource(src), null, "VIctory itself");
                }
                finally { Directory.Delete(src, true); }
                Same(Runner.NotAllMade("what is compiled cannot be written: is the disk full?\nnot every pipeline is compiled: 74827 of 111476")?.StartsWith("The disk is full: "), true, "a full disk"); Same(Runner.NotAllMade("not every pipeline is compiled: 74827 of 111476")?.StartsWith("Not all were made"), true, "many missing");
                Same(Data.NeverBegan("not run: only 5.0 GB free on E:\\, where x is"), true, "no room"); Same(Data.NeverBegan("not run: only a part") || Data.NeverBegan("done 12:00") || Data.NeverBegan("not run: the build"), false, "a name in use");
                Same(Runner.NotAllMade("not every pipeline is compiled: 111476 of 111485"), null, "nine it can't make"); Same(Runner.NotAllMade("83,749 of 83,749 pipelines\ndone"), null, "all made"); Same(U.NameFolder(Path.Combine("a folder", "Bloody 1.0.3", "files", "bin"), null), Path.Combine("a folder", "Bloody 1.0.3"), "\"files\" is no name");
                Same(Runner.PlayFirst("[x] 1\nprecompile: nothing to make yet: play once so the game lists its pipelines"), true, "played first"); Same(Runner.PlayFirst("error: nothing found"), false, "another reason");
                var noDxc = new[] { "error: failed to run custom build command for `larp-gpu v0.1.0 (E:\\x\\larp-gpu)`", "Caused by:", "  thread 'main' panicked at crates/larp-gpu/build.rs:95:5:", "  passes:", "  fog-across.dxil: dxc: program not found" };
                Same(Runner.CompilerSays(noDxc), "larp-gpu's build script failed: fog-across.dxil: dxc: program not found", "a build script's reason"); Same(Runner.CompilerSays(new[] { noDxc[0], "x\\windows.h(1): fatal error C1083: Cannot open include file: 'winapifamily.h'" }), "larp-gpu's build script failed: x\\windows.h(1): fatal error C1083: Cannot open include file: 'winapifamily.h'", "the C++ compiler's own"); Same(Toolchain.LacksWhole(noDxc), true, "no dxc");
                Same(Toolchain.LacksWhole(new[] { "error occurred in cc-rs: failed to find tool \"cl.exe\": program not found" }), true, "no cl"); Same(Toolchain.LacksWhole(new[] { "program not found", "is `cmake` not installed?" }), false, "cmake"); Same(Toolchain.LacksWhole(new[] { "error[E0432]: unresolved import `x`" }), false, "a fault in the code");
            });
            step("tester: a shader warm-up of a program measured before takes the threads that really fit", () =>
            {
                Same(ShaderThreads.Fit(24, 16, false), 13, "never measured"); Same(ShaderThreads.Fit(24, 16, false, measuredGb: 0.4), 24, "a light one"); Same(ShaderThreads.Fit(24, 16, false, measuredGb: 1.3), 8, "a hungry one");
                Same(ShaderThreads.Fit(24, 40, true, measuredGb: 0.1), ShaderThreads.Fit(24, 40, true), "with the game in it");
                Same(ShaderThreads.Measured(new[] { "ryuki.exe|10|5120", "ryuki.exe|10|9999999", "other.exe|2|1", "RYUKI.exe|13|6656", "ryuki.exe|10|4096", "ryuki.exe|10|5120", "junk" }, "ryuki.exe"), 0.5, "the hungriest of the last three"); Same(ShaderThreads.Measured(new string[0], "ryuki.exe"), null, "none kept");
            });
        }
    }
}
