// What a build from source needs, the first time it is needed, all in Tools\ (nothing installed):
// Rust (Tools\Rust) and, without Visual Studio's C++ tools on the PC, Microsoft's C++ compiler and
// the Windows SDK unpacked from Microsoft's own catalogue (Tools\Microsoft C++).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class Toolchain
    {
        static string Log => Lab.R("toolchain-install.txt");
        static string Temp() { var d = Path.Combine(Lab.Tools, "Downloads"); Directory.CreateDirectory(d); return d; }
        public static void Env(string k, string v) => Environment.SetEnvironmentVariable(k, v);
        static void PrependPath(string p) => Env("PATH", p + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));

        public static string RustDir => Path.Combine(Lab.Tools, "Rust");
        public static string Cargo => Path.Combine(OwnRustup() == null && SystemRustup() is string sys ? Path.GetDirectoryName(sys) : Path.Combine(RustDir, "cargo", "bin"), Linux ? "cargo" : "cargo.exe");
        public static string Rustup => OwnRustup() ?? SystemRustup() ?? Path.Combine(RustDir, "cargo", "bin", Linux ? "rustup" : "rustup.exe");
        // Linux: the system's own rustup (Pop!_OS, Ubuntu and others have it as a package) is used rather than downloading another
        // one; its toolchains still go into the Tools folder (RUSTUP_HOME), never into the person's own ~/.rustup.
        static string OwnRustup() { var f = Path.Combine(RustDir, "cargo", "bin", Linux ? "rustup" : "rustup.exe"); return File.Exists(f) ? f : null; }
        static string SystemRustup() => !Linux ? null : (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Where(d => d != "" && !d.StartsWith(RustDir))
            .Select(d => Path.Combine(d, "rustup")).FirstOrDefault(f => File.Exists(f) && File.Exists(Path.Combine(Path.GetDirectoryName(f), "cargo")));
        static bool Linux => Os.Name == "Linux";
        // Why the last Ensure did not work, in words.
        public static string Why = "";
        // The C compiler a Linux build is linked with: the system's own (it knows where the system's libraries are, which a copy in
        // Tools would not). It has to be installed by the person: what to type, for the package tools there are.
        static string CompilerLacks()
        {
            bool has(string program) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(d => d != "" && File.Exists(Path.Combine(d, program)));
            if (has("cc")) return null;
            var how = new[] { ("apt", "sudo apt install build-essential"), ("dnf", "sudo dnf install gcc gcc-c++ make"), ("pacman", "sudo pacman -S base-devel"), ("zypper", "sudo zypper install gcc gcc-c++ make") }.Where(x => has(x.Item1)).Select(x => x.Item2).FirstOrDefault();
            return "compiling needs a C compiler, and this PC has none" + (how == null ? ": install gcc" : $". In a terminal: {how}");
        }

        const string LinkerKey = "CARGO_TARGET_X86_64_PC_WINDOWS_MSVC_LINKER";
        static string vsPath;
        static string VsPath()
        {
            var vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
            if (vsPath == null) vsPath = File.Exists(vswhere) ? U.Run(vswhere, "-latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath -utf8", null, 30000, out _, System.Text.Encoding.UTF8).Trim() : "";
            return vsPath;
        }
        static string FullDir => Path.Combine(Lab.Tools, "Microsoft C++"); static string LibsDir => Path.Combine(Lab.Tools, "Microsoft C++ libraries");
        // Is Microsoft's whole C++ compiler here (Visual Studio's, or the copy in Tools)?
        public static bool HasFullCpp() => VsPath() != "" || File.Exists(Path.Combine(FullDir, "parts", WholeSdk)) && Directory.Exists(Path.Combine(FullDir, "VC", "Tools", "MSVC"));

        // What compiling needs (the Tools window: on this PC or not).
        public static bool HasCpp() => HasFullCpp() || File.Exists(Path.Combine(LibsDir, "parts", "sdk.done"));   // (its last mark: a download cut off half way has the folder already)
        // What compiling needs, got into Tools the first time. full: Microsoft's whole C++ compiler; otherwise
        // only its libraries, linked with the linker that comes with Rust
        // (a much smaller download). minimalOnly: for checking that small set on a PC that has more.
        public static bool Ensure(Action<string> progress, Action<string> evt, bool forcePortableCpp = false, bool full = false, bool minimalOnly = false)
        {
            Why = "Rust could not be installed (see toolchain-install.txt)";
            try
            {
                if (Linux && CompilerLacks() is string lacks) { Why = lacks; File.AppendAllText(Log, DateTime.Now.ToString("s") + " " + lacks + "\r\n"); return false; }
                Env("RUSTUP_HOME", Path.Combine(RustDir, "rustup")); Env("CARGO_HOME", Path.Combine(RustDir, "cargo"));
                if (!(Environment.GetEnvironmentVariable("PATH") ?? "").Contains(Path.Combine(RustDir, "cargo", "bin"))) PrependPath(Path.Combine(RustDir, "cargo", "bin"));
                if (!File.Exists(Cargo))
                {
                    progress("Getting Rust into the Tools folder (one time, a few minutes)"); evt("getting Rust (one time)");
                    var ri = Path.Combine(Temp(), Linux ? "rustup-init" : "rustup-init.exe");
                    var ru = "https://static.rust-lang.org/rustup/dist/" + (Linux ? "x86_64-unknown-linux-gnu/rustup-init" : "x86_64-pc-windows-msvc/rustup-init.exe");   // (not signed: checked against the .sha256 rust-lang.org publishes beside it)
                Net.Download(ru, ri, Net.Get(ru + ".sha256").Split(' ')[0]);
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(ri, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    File.AppendAllText(Log, U.Run(ri, "-y --no-modify-path --profile minimal --default-toolchain none", null, 900000));
                    try { File.Delete(ri); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
                if (Linux) return File.Exists(Cargo);
                Env(LinkerKey, null); Env("CARGO_FEATURE_PURE", null); wholeInUse = false;
                var vs = minimalOnly ? "" : VsPath();
                if (vs == "" || forcePortableCpp)
                {
                    if (!minimalOnly && UseMsvc(FullDir)) return File.Exists(Cargo);
                    if (full)
                    {
                        evt("getting Microsoft's C++ compiler and the Windows SDK (one time)");
                        GetMsvc(FullDir, progress);
                        if (UseMsvc(FullDir)) MustBeMicrosofts(new[] { "cl.exe", "link.exe", "dxc.exe" }.SelectMany(p => Directory.EnumerateFiles(FullDir, p, SearchOption.AllDirectories).Where(x => Path.GetFileName(Path.GetDirectoryName(x)).Equals("x64", StringComparison.OrdinalIgnoreCase))).ToArray());
                        else { File.AppendAllText(Log, "the C++ compiler could not be unpacked\r\n"); return false; }
                    }
                    else
                    {
                        if (!UseLibs(LibsDir))
                        {
                            evt("getting Microsoft's C++ libraries (one time)");
                            GetLibs(LibsDir, progress);
                            if (!UseLibs(LibsDir)) { File.AppendAllText(Log, "the C++ libraries could not be unpacked\r\n"); return false; }
                        }
                    }
                }
                return File.Exists(Cargo);
            }
            catch (Exception e)
            {
                if (File.Exists(Cargo)) Why = $"Microsoft's compiler files could not be got: {e.Message} (see toolchain-install.txt)";
                File.AppendAllText(Log, DateTime.Now.ToString("s") + " " + e + "\r\n"); return false;
            }
        }
        // Nothing got from Microsoft is started without Microsoft's own signature on it.
        static void MustBeMicrosofts(params string[] files)
        {
            foreach (var f in files) if (!Os.Signatures.By(f, "Microsoft")) throw new Exception($"{Path.GetFileName(f)} has no valid signature of Microsoft's: not used");
        }

        static bool wholeInUse;   // (the copy of Microsoft's whole C++ compiler and SDK in Tools is what the last Ensure set)
        // A compile that failed only because a program of Microsoft's was missing: a source with C++ of its own (cl.exe) or shaders of
        // its own (dxc.exe, in the Windows SDK), as RYUKI 3.2. The small set of libraries has neither, a Visual Studio may lack dxc.
        internal static bool LacksWhole(IEnumerable<string> log)
        {
            var all = log.ToList();
            return all.Any(l => Regex.IsMatch(l, @"failed to find tool|ToolNotFound|program not found", RegexOptions.IgnoreCase)) && !all.Any(l => Regex.IsMatch(l, @"is `?(cmake|nasm|ninja|perl|python)`? not installed", RegexOptions.IgnoreCase));
        }
        // Then: the whole set, got from Microsoft the first time. False: it was in use already, or could not be got.
        public static bool EnsureWhole(Action<string> progress, Action<string> evt) => !Linux && !wholeInUse && Ensure(progress, evt, true, true);

        // A source without its own rust-toolchain file builds with the newest stable Rust.
        public static void RustFor(string tree)
        {
            if (File.Exists(Path.Combine(tree, "rust-toolchain.toml")) || File.Exists(Path.Combine(tree, "rust-toolchain"))) return;
            if (!U.Run(Rustup, "toolchain list", null, 60000).Contains("stable")) File.AppendAllText(Log, U.Run(Rustup, "toolchain install stable --profile minimal", null, 1800000));
            U.Run(Rustup, "default stable", null, 60000);
        }

        // ---- Microsoft's catalogue of Visual Studio parts ----
        static Dictionary<string, object> cat;
        static Dictionary<string, object> Catalogue()
        {
            if (cat != null) return cat;
            var ch = Json.Parse(Net.Get("https://aka.ms/vs/17/release/channel"));
            var item = Json.L(ch, "channelItems").First(x => Json.S(x, "id") == "Microsoft.VisualStudio.Manifests.VisualStudio");
            var url = Json.S(Json.L(item, "payloads")[0], "url");
            var f = Path.Combine(Temp(), "vs-catalogue.json"); Net.DownloadMicrosoft(url, f);
            var man = Json.Parse(File.ReadAllText(f)); File.Delete(f);
            var byId = new Dictionary<string, object>();
            foreach (var p in Json.L(man, "packages"))
            {
                var lang = Json.S(p, "language"); if (!string.IsNullOrEmpty(lang) && lang != "en-US") continue;
                var id = (Json.S(p, "id") ?? "").ToLowerInvariant(); if (!byId.ContainsKey(id)) byId[id] = p;
            }
            return cat = byId;
        }
        static string MsvcVersion(Dictionary<string, object> c) => c.Keys.Select(k => Regex.Match(k, @"^microsoft\.vc\.(\d+\.\d+\.\d+\.\d+)\.tools\.hostx64\.targetx64\.base$")).Where(m => m.Success).Select(m => new Version(m.Groups[1].Value)).OrderByDescending(v => v).First().ToString();
        static bool ExpandPackage(Dictionary<string, object> c, string id, string dest)
        {
            if (!c.TryGetValue(id.ToLowerInvariant(), out var p)) return false;
            foreach (var pl in Json.L(p, "payloads"))
            {
                var f = Path.Combine(Temp(), "package.vsix"); Net.Download(Json.S(pl, "url"), f, Json.S(pl, "sha256"));   // (every file in Microsoft's catalogue has its checksum)
                using (var z = ZipFile.OpenRead(f))
                    foreach (var e in z.Entries)
                    {
                        var name = Uri.UnescapeDataString(e.FullName);
                        if (!name.StartsWith("Contents/") || name.EndsWith("/") || name.EndsWith(".pdb")) continue;
                        var to = Path.Combine(dest, name.Substring(9).Replace('/', '\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(to)); e.ExtractToFile(to, true);
                    }
                File.Delete(f);
            }
            return true;
        }
        const string WholeSdk = "sdk-whole.done";   // (its mark. "sdk.done" there: a set without the two OnecoreUap packages, which hold most of what windows.h includes)
        static void GetMsvc(string dest, Action<string> progress)
        {
            var c = Catalogue(); var v = MsvcVersion(c);
            progress($"Getting Microsoft's C++ compiler {v} (one time, about 1 GB, nothing installed)");
            foreach (var part in new[] { "Tools.HostX64.TargetX64.base", "Tools.HostX64.TargetX64.Res.base", "CRT.Headers.base", "CRT.x64.Desktop.base", "CRT.x64.Store.base", "CRT.Redist.X64.base" })
            {
                var mark = Path.Combine(dest, "parts", part + ".done"); if (File.Exists(mark)) continue;
                if (ExpandPackage(c, $"Microsoft.VC.{v}.{part}", dest)) U.Write(mark, "");
            }
            if (File.Exists(Path.Combine(dest, "parts", WholeSdk))) return;
            var sdkId = c.Keys.Where(k => Regex.IsMatch(k, @"^win1[01]sdk_10\.0\.\d+$")).OrderByDescending(k => int.Parse(k.Substring(k.LastIndexOf('.') + 1))).First();
            progress("Getting the Windows SDK (one time, nothing installed)");
            var want = new[] { "Windows SDK for Windows Store Apps Tools-x86_en-us.msi", "Windows SDK for Windows Store Apps Headers-x86_en-us.msi", "Windows SDK for Windows Store Apps Headers OnecoreUap-x86_en-us.msi", "Windows SDK OnecoreUap Headers x86-x86_en-us.msi", "Windows SDK for Windows Store Apps Libs-x86_en-us.msi",
                "Universal CRT Headers Libraries and Sources-x86_en-us.msi", "Windows SDK Desktop Headers x86-x86_en-us.msi", "Windows SDK Desktop Headers x64-x86_en-us.msi", "Windows SDK Desktop Libs x64-x86_en-us.msi" };
            var pls = new Dictionary<string, string>();
            var shas = new Dictionary<string, string>();
            foreach (var pl in Json.L(c[sdkId], "payloads")) { var fn = Path.GetFileName(Json.S(pl, "fileName") ?? "").ToLowerInvariant(); pls[fn] = Json.S(pl, "url"); shas[fn] = Json.S(pl, "sha256"); }
            var dl = Path.Combine(Temp(), "sdk"); Directory.CreateDirectory(dl); int sdkBad = 0;
            foreach (var m in want)
            {
                if (!pls.TryGetValue(m.ToLowerInvariant(), out var u)) continue;
                var msi = Path.Combine(dl, m); Net.Download(u, msi, shas[m.ToLowerInvariant()]);
                var cabs = Regex.Matches(Encoding.ASCII.GetString(File.ReadAllBytes(msi)), "[0-9a-f]{32}\\.cab").Cast<Match>().Select(x => x.Value).Distinct();
                foreach (var cb in cabs) if (pls.TryGetValue(cb, out var cu) && !File.Exists(Path.Combine(dl, cb))) Net.Download(cu, Path.Combine(dl, cb), shas[cb]);
                // An administrative install only unpacks the files: nothing is registered on the PC.
                MustBeMicrosofts(msi);
                using (var p = Process.Start(new ProcessStartInfo("msiexec.exe", $"/a \"{msi}\" /quiet /qn TARGETDIR=\"{dest}\\sdk\"") { UseShellExecute = false, CreateNoWindow = true }))
                { p.WaitForExit(); File.AppendAllText(Log, $"SDK {m} : {p.ExitCode}\r\n"); if (p.ExitCode != 0 && p.ExitCode != 3010) sdkBad++; }
            }
            try { Directory.Delete(dl, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            foreach (var f in Directory.GetFiles(Path.Combine(dest, "sdk"), "*.msi")) try { File.Delete(f); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (sdkBad == 0) U.Write(Path.Combine(dest, "parts", WholeSdk), ""); else File.AppendAllText(Log, "SDK: " + sdkBad + " parts failed, tried again next time\r\n");   // (a failed unpack is not marked done for good)
        }
        // The small set: only the libraries a build is linked with (Microsoft's C runtime and Windows' own),
        // for the linker that comes with Rust. No compiler, no headers.
        static void GetLibs(string dest, Action<string> progress)
        {
            var c = Catalogue(); var v = MsvcVersion(c);
            progress("Getting Microsoft's C++ libraries (one time, nothing installed)");
            var mark = Path.Combine(dest, "parts", "crt.done");
            if (!File.Exists(mark) && ExpandPackage(c, $"Microsoft.VC.{v}.CRT.x64.Desktop.base", dest) && ExpandPackage(c, $"Microsoft.VC.{v}.CRT.x64.Store.base", dest)) U.Write(mark, "");
            if (File.Exists(Path.Combine(dest, "parts", "sdk.done"))) return;
            var sdkId = c.Keys.Where(k => Regex.IsMatch(k, @"^win1[01]sdk_10\.0\.\d+$")).OrderByDescending(k => int.Parse(k.Substring(k.LastIndexOf('.') + 1))).First();
            progress("Getting Windows' libraries (one time, nothing installed)");
            var pls = new Dictionary<string, string>();
            var shas = new Dictionary<string, string>();
            foreach (var pl in Json.L(c[sdkId], "payloads")) { var fn = Path.GetFileName(Json.S(pl, "fileName") ?? "").ToLowerInvariant(); pls[fn] = Json.S(pl, "url"); shas[fn] = Json.S(pl, "sha256"); }
            var dl = Path.Combine(Temp(), "sdk"); Directory.CreateDirectory(dl); int sdkBad = 0;
            foreach (var m in new[] { "Universal CRT Headers Libraries and Sources-x86_en-us.msi", "Windows SDK for Windows Store Apps Libs-x86_en-us.msi", "Windows SDK Desktop Libs x64-x86_en-us.msi" })
            {
                if (!pls.TryGetValue(m.ToLowerInvariant(), out var u)) continue;
                var msi = Path.Combine(dl, m); Net.Download(u, msi, shas[m.ToLowerInvariant()]);
                var cabs = Regex.Matches(Encoding.ASCII.GetString(File.ReadAllBytes(msi)), "[0-9a-f]{32}\\.cab").Cast<Match>().Select(x => x.Value).Distinct();
                foreach (var cb in cabs) if (pls.TryGetValue(cb, out var cu) && !File.Exists(Path.Combine(dl, cb))) Net.Download(cu, Path.Combine(dl, cb), shas[cb]);
                MustBeMicrosofts(msi);
                using (var p = Process.Start(new ProcessStartInfo("msiexec.exe", $"/a \"{msi}\" /quiet /qn TARGETDIR=\"{dest}\\sdk\"") { UseShellExecute = false, CreateNoWindow = true }))
                { p.WaitForExit(); File.AppendAllText(Log, $"SDK libraries {m} : {p.ExitCode}\r\n"); if (p.ExitCode != 0 && p.ExitCode != 3010) sdkBad++; }
            }
            try { Directory.Delete(dl, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            // Only the 64-bit libraries are kept.
            try
            {
                var kit = Path.Combine(dest, "sdk", "Windows Kits", "10");
                foreach (var f in Directory.GetFiles(Path.Combine(dest, "sdk"), "*.msi")) try { File.Delete(f); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                foreach (var d in new[] { "Include", "Source", "bin", "Redist" }) if (Directory.Exists(Path.Combine(kit, d))) Directory.Delete(Path.Combine(kit, d), true);
                foreach (var kd in Directory.GetDirectories(Path.Combine(kit, "Lib"))) foreach (var part in Directory.GetDirectories(kd)) foreach (var arch in Directory.GetDirectories(part)) if (!arch.EndsWith("\\x64", StringComparison.OrdinalIgnoreCase)) Directory.Delete(arch, true);
                var vcRoot = Path.Combine(dest, "VC", "Tools", "MSVC");
                foreach (var vd in Directory.GetDirectories(vcRoot)) foreach (var sub in Directory.GetDirectories(Path.Combine(vd, "lib", "x64"))) Directory.Delete(sub, true);   // (store, uwp, onecore variants)
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (sdkBad == 0) U.Write(Path.Combine(dest, "parts", "sdk.done"), ""); else File.AppendAllText(Log, "SDK: " + sdkBad + " parts failed, tried again next time\r\n");   // (a failed unpack is not marked done for good)
        }
        static bool UseLibs(string dest)
        {
            var vcRoot = Path.Combine(dest, "VC", "Tools", "MSVC"); var libs = Path.Combine(dest, "sdk", "Windows Kits", "10", "Lib");
            if (!Directory.Exists(vcRoot) || !Directory.Exists(libs) || !File.Exists(Path.Combine(dest, "parts", "sdk.done"))) return false;
            Func<string, Version> ver = n => Version.TryParse(Path.GetFileName(n), out var v) ? v : new Version(0, 0);
            var vc = Directory.GetDirectories(vcRoot).OrderByDescending(ver).FirstOrDefault(); var k = Directory.GetDirectories(libs).OrderByDescending(ver).FirstOrDefault();
            if (vc == null || k == null || !File.Exists(Path.Combine(vc, "lib", "x64", "msvcrt.lib")) || !File.Exists(Path.Combine(k, "um", "x64", "kernel32.lib")) || !File.Exists(Path.Combine(k, "ucrt", "x64", "ucrt.lib"))) return false;
            Env("LIB", string.Join(";", new[] { $@"{vc}\lib\x64", $@"{k}\ucrt\x64", $@"{k}\um\x64" }));
            // Rust's own linker; and no C code in the build (blake3 then uses its Rust version).
            Env(LinkerKey, "rust-lld"); Env("CARGO_FEATURE_PURE", "1");
            return true;
        }
        static bool UseMsvc(string dest)
        {
            var vcRoot = Path.Combine(dest, "VC", "Tools", "MSVC"); var kit = Path.Combine(dest, "sdk", "Windows Kits", "10");
            if (!Directory.Exists(vcRoot) || !Directory.Exists(Path.Combine(kit, "Include")) || !File.Exists(Path.Combine(dest, "parts", WholeSdk))) return false;   // (a part of it that failed is got again, as with UseLibs)
            Func<string, Version> ver = n => Version.TryParse(Path.GetFileName(n), out var v) ? v : new Version(0, 0);
            var vc = Directory.GetDirectories(vcRoot).OrderByDescending(ver).FirstOrDefault();
            var sv = Directory.GetDirectories(Path.Combine(kit, "Include")).OrderByDescending(ver).FirstOrDefault();
            if (vc == null || sv == null || !File.Exists(Path.Combine(vc, "bin", "Hostx64", "x64", "link.exe")) || !File.Exists(Path.Combine(vc, "lib", "x64", "msvcrt.lib"))) return false;
            var k = Path.GetFileName(sv);
            Env("VCINSTALLDIR", Path.Combine(dest, "VC") + "\\"); Env("VCToolsInstallDir", vc + "\\"); Env("VSCMD_ARG_TGT_ARCH", "x64"); Env("VSCMD_ARG_HOST_ARCH", "x64");
            Env("WindowsSdkDir", kit + "\\"); Env("WindowsSDKVersion", k + "\\"); Env("UniversalCRTSdkDir", kit + "\\"); Env("UCRTVersion", k);
            Env("INCLUDE", string.Join(";", new[] { $@"{vc}\include", $@"{kit}\Include\{k}\ucrt", $@"{kit}\Include\{k}\shared", $@"{kit}\Include\{k}\um", $@"{kit}\Include\{k}\winrt", $@"{kit}\Include\{k}\cppwinrt" }));
            Env("LIB", string.Join(";", new[] { $@"{vc}\lib\x64", $@"{kit}\Lib\{k}\ucrt\x64", $@"{kit}\Lib\{k}\um\x64" }));
            if (!(Environment.GetEnvironmentVariable("PATH") ?? "").Contains(vc)) PrependPath($@"{vc}\bin\Hostx64\x64;{kit}\bin\{k}\x64");
            return wholeInUse = true;
        }

        // The Visual C++ runtime (vcruntime140.dll): Windows has it once anything installed it; else a
        // copy (Tools\Microsoft C++ runtime) is put beside the game for the run only (listed in stubs).
        public static void PlaceVcRuntime(string exePath, string stubList)
        {
            if (!exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;   // (a Linux program has no use for it)
            Os.OnlyWindows("putting the Visual C++ runtime beside a game");
            var win = Environment.GetEnvironmentVariable("windir");
            if (new[] { "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll" }.All(f => File.Exists(Path.Combine(win, "System32", f)))) return;   // (one from before 2019 has only the first, and a game built since needs both)
            var rt = Path.Combine(Lab.Tools, "Microsoft C++ runtime");
            if (!Directory.Exists(rt) || Directory.GetFiles(rt, "vcruntime140*.dll").Length == 0)
            {
                Directory.CreateDirectory(rt);
                var msDir = Path.Combine(Lab.Tools, "Microsoft C++");
                var src = Directory.Exists(msDir) ? Directory.GetFiles(msDir, "vcruntime140.dll", SearchOption.AllDirectories).FirstOrDefault(f => f.Contains("\\x64\\") && f.Contains("CRT")) : null;
                if (src != null) foreach (var f in Directory.GetFiles(Path.GetDirectoryName(src), "*.dll")) File.Copy(f, Path.Combine(rt, Path.GetFileName(f)), true);
                else
                {
                    var c = Catalogue(); var tmp = Path.Combine(Temp(), "crt");
                    ExpandPackage(c, $"Microsoft.VC.{MsvcVersion(c)}.CRT.Redist.X64.base", tmp);
                    var d = Directory.GetFiles(tmp, "vcruntime140.dll", SearchOption.AllDirectories).FirstOrDefault(f => f.Contains("\\x64\\"));
                    if (d != null) foreach (var f in Directory.GetFiles(Path.GetDirectoryName(d), "*.dll")) File.Copy(f, Path.Combine(rt, Path.GetFileName(f)), true);
                    try { Directory.Delete(tmp, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
            }
            var dir = Path.GetDirectoryName(exePath);
            foreach (var f in Directory.GetFiles(rt, "*.dll"))
            {
                var to = Path.Combine(dir, Path.GetFileName(f));
                if (!File.Exists(to)) StagedFile.Copy(f, to, stubList);
            }
        }
    }
}
