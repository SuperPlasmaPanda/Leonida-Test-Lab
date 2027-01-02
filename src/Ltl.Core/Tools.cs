// The tools the Test Lab uses or works beside, where each comes from, and whether it is on this PC.
// Open-source ones come with the Test Lab (PresentMon). The others are never shipped here: the Test Lab gets them straight from their maker. Microsoft's compiler
// comes from Microsoft's servers; AMD's Radeon GPU Profiler: the newest .zip is found on the maker's own download page,
// downloaded from the maker's servers, unpacked, and its program's digital signature checked (valid, and signed by the
// maker) before it is put in place. Windows Performance Analyzer comes from the
// Microsoft Store through Windows' own winget. If a maker asks for a sign-in, its page opens instead. Windows Performance
// Recorder comes with Windows, nvidia-smi with NVIDIA's driver. Test-only tools that change Windows' settings for a
// program (GFlags, UMDH's heap tracing) are left out on purpose.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    public class ToolInfo
    {
        public string Id, Name, Maker, License, What, HowGot, Page;
        public string System;             // the only system it is for; null: both
        public bool Auto;                 // the Test Lab downloads it itself (with advanced mode's files)
        // Got straight from its maker: LinkPage is the maker's own download page, read each time for the newest .zip
        // (LinkPattern, the first match); or Winget, a Microsoft Store id installed with Windows' own winget. Signer: the
        // company whose valid digital signature its program must carry.
        public string LinkPage, LinkPattern, Signer, Winget;
        // A .zip instead of an installer: unpacked into Data\Tools\<Unzip>; SignedExe (a program inside it) must be signed by Signer.
        public string Unzip, SignedExe;
        // Or one certain .zip, for a maker who signs nothing: only the very file with this checksum is taken, and only these files of it.
        public string Zip, Sha256; public string[] Only;
        public bool Installable => LinkPage != null || Winget != null || Zip != null;
        public Func<string> Find;         // its path on this PC, or null
        public string Path => Safe(Find);
        public bool Here => Path != null;
        static string Safe(Func<string> f) { try { return f(); } catch { return null; } }
    }

    public static class Tools
    {
        static string Env(string v) => Environment.GetEnvironmentVariable(v) ?? "";
        static string FirstFile(string dir, string pattern)
        {
            if (!Directory.Exists(dir)) return null;
            return Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories).OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        }
        static string Exists(params string[] paths) => paths.FirstOrDefault(File.Exists);
        static string Pf => Env("ProgramFiles");
        static string Pf86 => Env("ProgramFiles(x86)");
        static string Sys => System.IO.Path.Combine(Env("SystemRoot"), "System32");

        // The tools of the system the Lab runs on.
        public static List<ToolInfo> All => Every.Where(t => (t.System ?? Os.Name) == Os.Name).ToList();
        internal static readonly List<ToolInfo> Every = new List<ToolInfo>
        {
            new ToolInfo { Id = "presentmon", System = "Windows", Name = "Intel PresentMon", Maker = "Intel", License = "open source (MIT)",
                What = "frame timer: times every frame from outside the game for the leaderboards' fps", HowGot = "comes with the Test Lab",
                Page = "https://github.com/GameTechDev/PresentMon",
                Find = () => FirstFile(System.IO.Path.Combine(Lab.AppDir, "PresentMon"), "PresentMon*.exe") },
            new ToolInfo { Id = "frametimer", System = "Linux", Name = "LTL frame timer", Maker = "the Test Lab", License = "part of the Test Lab",
                What = "frame timer: times every frame inside the game, as a Vulkan layer that shows nothing, for the leaderboards' fps", HowGot = "comes with the Test Lab",
                Page = "https://github.com/SuperPlasmaPanda/Leonida-Test-Lab",
                Find = () => Os.Helper.PresentMon() },

            new ToolInfo { Id = "msvc", System = "Windows", Name = "Microsoft C++ compiler and Windows SDK", Maker = "Microsoft", License = "free, not open source",
                What = "compiler files: needed only to compile builds from source code", HowGot = "downloaded from Microsoft's own servers into Data\\Tools the first time a build is compiled (nothing installed)",
                Page = "https://visualstudio.microsoft.com/visual-cpp-build-tools/",
                Find = () => Toolchain.HasCpp() ? Lab.Tools : null },
            new ToolInfo { Id = "wpr", System = "Windows", Name = "Windows Performance Recorder", Maker = "Microsoft", License = "part of Windows",
                What = "Windows' own recorder: whole-PC traces of a run (memory, disk, CPU)", HowGot = "comes with Windows, nothing to download",
                Page = "https://learn.microsoft.com/windows-hardware/test/wpt/windows-performance-recorder",
                Find = () => Exists(System.IO.Path.Combine(Sys, "wpr.exe")) },
            new ToolInfo { Id = "nvidia-smi", Name = "nvidia-smi", Maker = "NVIDIA", License = "part of NVIDIA's driver",
                What = "NVIDIA's card monitor: the graphics card's clocks, power and memory through a run", HowGot = "comes with NVIDIA's driver, nothing to download",
                Page = "https://developer.nvidia.com/system-management-interface",
                Find = () => Os.Name == "Linux" ? Os.Cards.NvidiaSmi : Exists(System.IO.Path.Combine(Sys, "nvidia-smi.exe"), System.IO.Path.Combine(Pf, "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe")) },
            new ToolInfo { Id = "wpa", System = "Windows", Name = "Windows Performance Analyzer", Maker = "Microsoft", License = "free, not open source",
                What = "viewer: opens the Windows Performance Recorder traces as graphs and tables", HowGot = "installed from the Microsoft Store by Windows' own winget (no account needed)",
                Page = "https://apps.microsoft.com/detail/9n0w1b2bxgnz", Winget = "9N0W1B2BXGNZ",
                Find = () => Exists(System.IO.Path.Combine(Env("LOCALAPPDATA"), "Microsoft", "WindowsApps", "wpa.exe"), System.IO.Path.Combine(Pf86, "Windows Kits", "10", "Windows Performance Toolkit", "wpa.exe"), System.IO.Path.Combine(Pf, "Windows Kits", "10", "Windows Performance Toolkit", "wpa.exe")) },
            new ToolInfo { Id = "wpr", System = "Linux", Name = "LTL recorder", Maker = "the Test Lab", License = "part of the Test Lab",
                What = "recorder: what every thread of the PC did for some seconds, told by Linux itself, for the analysis' CPU parts (AFTER=1) and as a recording of a whole run", HowGot = "comes with the Test Lab; the system asks for administrator rights the first time it records",
                Page = "https://github.com/SuperPlasmaPanda/Leonida-Test-Lab",
                Find = () => Os.Helper.PresentMon() },
            new ToolInfo { Id = "ffmpeg", System = "Linux", Name = "FFmpeg", Maker = "the FFmpeg project", License = "free, open source (LGPL 2.1 or later)",
                What = "video reader: shows the videos of runs", HowGot = "a small build of it comes with the Test Lab, with its licence in Data/App/linux; what that can't read is left to the system's own",
                Page = "https://ffmpeg.org",
                Find = () => Os.Helper.PresentMon() },
            // (this one and no newer: it is the one that was tried, and it knows Windows' window capture, which came with FFmpeg 8.1)
            new ToolInfo { Id = "ffmpeg", System = "Windows", Name = "FFmpeg", Maker = "the FFmpeg project (built for Windows by gyan.dev)", License = "free, open source (GPL 3)",
                What = "films the game for the video of a run", HowGot = "the .zip of gyan.dev, which FFmpeg's own site links to, from its GitHub page (its own site deletes a version as soon as the next one is out), its checksum checked, unpacked into Data\\Tools the first time a run is filmed (nothing installed)",
                Page = "https://www.gyan.dev/ffmpeg/builds/", Zip = "https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip",
                Sha256 = "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd", Only = new[] { "ffmpeg.exe", "ffprobe.exe", "LICENSE" }, Unzip = "FFmpeg",
                Find = () => FirstFile(System.IO.Path.Combine(Lab.Tools, "FFmpeg"), "ffmpeg.exe") },
            new ToolInfo { Id = "hotspot", System = "Linux", Name = "Hotspot", Maker = "KDAB", License = "free, open source (GPL)",
                What = "viewer: opens the recorder's files as graphs and lists (optional)", HowGot = "from your distribution's own app store or package list, as \"hotspot\"",
                Page = "https://github.com/KDAB/hotspot",
                Find = () => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Where(x => x != "").Select(x => System.IO.Path.Combine(x, "hotspot")).FirstOrDefault(File.Exists) },
            // AMD: the Radeon Developer Tool Suite (Radeon Developer Panel CLI and Radeon GPU Profiler), a .zip on AMD's own
            // server, linked from the tools' own release page; nothing installed, unpacked into Data\Tools.
            new ToolInfo { Id = "rgp", System = "Windows", Name = "Radeon GPU Profiler", Maker = "AMD", License = "free, open source (MIT)",
                What = "AMD's profiler: one frame of the game's work on an AMD card (RX 5000 and newer), every draw with the card's time for it", HowGot = "AMD's Radeon Developer Tool Suite .zip from AMD's own server, its programs' signatures checked, unpacked into Data\\Tools (nothing installed)",
                Page = "https://gpuopen.com/rgp/", LinkPage = "https://github.com/GPUOpen-Tools/radeon_developer_panel/releases/latest",
                LinkPattern = @"https://gpuopen\.com/download/RadeonDeveloperToolSuite-[0-9-]+\.zip", Signer = "Advanced Micro Devices",
                Unzip = "RadeonDeveloperToolSuite", SignedExe = "RadeonDeveloperPanelCLI.exe",
                Find = () => FirstFile(System.IO.Path.Combine(Lab.Tools, "RadeonDeveloperToolSuite"), "RadeonDeveloperPanelCLI.exe") },
        };

        // The programs inside the tools that runs and the Analysis window use (null: not on this PC).
        // What opens the system's own recordings: Windows Performance Analyzer (.etl), Hotspot on Linux (perf.data).
        public static string TraceViewer() => Get(Os.Name == "Linux" ? "hotspot" : "wpa")?.Path;
        // xperf.exe comes with the Windows Performance Toolkit, beside the recorder. null: not on this PC.
        public static string Xperf()
        {
            foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles") }.Where(x => !string.IsNullOrEmpty(x)))
            { var x = System.IO.Path.Combine(pf, "Windows Kits", "10", "Windows Performance Toolkit", "xperf.exe"); if (File.Exists(x)) return x; }
            return null;
        }

        public static ToolInfo Get(string id) => All.Where(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)).OrderBy(t => t.System == null || t.System == Os.Name ? 0 : 1).FirstOrDefault();   // (the system's recorder has one id and an entry for each system)

        // Gets a tool straight from its maker and installs it. Returns what happened in plain words; "page" is set when
        // the maker wants a sign-in (or the install could not start) and its own page should open instead.
        public static string Install(ToolInfo t, Action<string> say, out bool page)
        {
            Os.OnlyWindows("installing the Lab's tools");
            page = false;
            if (t.Winget != null)
            {
                var wg = System.IO.Path.Combine(Env("LOCALAPPDATA"), "Microsoft", "WindowsApps", "winget.exe");
                if (!File.Exists(wg)) { page = true; return "Windows' winget is not on this PC: its Microsoft Store page opens instead."; }
                say("Installing from the Microsoft Store…");
                var psi = new System.Diagnostics.ProcessStartInfo(wg, $"install --id {t.Winget} --source msstore --accept-package-agreements --accept-source-agreements --silent --disable-interactivity")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    var outText = p.StandardOutput.ReadToEndAsync(); var errText = p.StandardError.ReadToEndAsync();   // (both read alongside: the 30 minutes below really end the wait)
                    if (!p.WaitForExit(30 * 60 * 1000)) { try { p.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                    if (t.Here) return "Installed.";
                    U.Log(Lab.R("tools-install.txt"), DateTime.Now.ToString("s") + " " + t.Id + " winget exit " + (p.HasExited ? p.ExitCode : -1) + "\r\n" + (outText.Wait(5000) ? outText.Result : "") + (errText.Wait(5000) ? errText.Result : ""));
                    page = true; return "The Microsoft Store did not install it (details in tools-install.txt): its page opens instead.";
                }
            }
            if (t.Zip != null) { var zip = System.IO.Path.Combine(Lab.Tools, "Installers", t.Id + ".zip"); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(zip)); say("Downloading\u2026"); return Unzip(t, t.Zip, zip, say); }
            if (t.LinkPage == null) { page = true; return "No direct download for this one: its page opens."; }
            say("Finding the newest download on " + new Uri(t.LinkPage).Host + "…");
            var html = Net.Get(t.LinkPage);
            var m = System.Text.RegularExpressions.Regex.Match(html, t.LinkPattern);
            if (!m.Success) { page = true; return "Its download link was not found on the maker's page: the page opens instead."; }
            var url = System.Net.WebUtility.HtmlDecode(m.Value);
            var dir = System.IO.Path.Combine(Lab.Tools, "Installers"); Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(new Uri(url).AbsolutePath));
            return Unzip(t, url, file, say);   // (every tool got from a maker's page comes as a .zip)
        }

        // A tool that comes as a .zip: downloaded, unpacked beside its final folder, its program's signature checked, then
        // put in place (an older copy replaced only then). The .zip goes once it is unpacked.
        static string Unzip(ToolInfo t, string url, string zip, Action<string> say)
        {
            var tmp = zip + ".part";
            if (t.Sha256 != null) Net.Download(url, tmp = zip, t.Sha256);
            else if (!DownloadFile(url, tmp, say)) { try { File.Delete(tmp); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } return "The maker's server answered with a page instead of the file: not installed."; }
            var dest = System.IO.Path.Combine(Lab.Tools, t.Unzip); var unpack = dest + ".new";
            try
            {
                say("Unpacking…");
                if (Directory.Exists(unpack)) Directory.Delete(unpack, true);
                if (t.Only != null) TakeOnly(tmp, unpack, t.Only); else System.IO.Compression.ZipFile.ExtractToDirectory(tmp, unpack);
                var exe = t.Sha256 != null ? null : Directory.EnumerateFiles(unpack, t.SignedExe, SearchOption.AllDirectories).FirstOrDefault();
                if (t.Sha256 == null && exe == null) { Directory.Delete(unpack, true); return $"Not installed: {t.SignedExe} is not in the download."; }
                if (t.Sha256 == null && !Signed(exe, t.Signer)) { Directory.Delete(unpack, true); return $"Not installed: {t.SignedExe} is not signed by {t.Signer}, so the download was deleted."; }
                if (Directory.Exists(dest)) Directory.Delete(dest, true);
                Directory.Move(unpack, dest);
                return t.Here ? "Installed." : "Unpacked, but the tool was not found in it.";
            }
            catch (Exception e) { try { if (Directory.Exists(unpack)) Directory.Delete(unpack, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } return "Not installed: " + e.Message; }
            finally { try { File.Delete(tmp); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        }

        // The files of these names, whatever folder of the .zip they are in, side by side.
        internal static void TakeOnly(string zip, string folder, string[] names)
        {
            Directory.CreateDirectory(folder); using var z = System.IO.Compression.ZipFile.OpenRead(zip);
            foreach (var n in names) System.IO.Compression.ZipFileExtensions.ExtractToFile(z.Entries.FirstOrDefault(e => e.Name == n) ?? throw new InvalidDataException(n + " is not in the download"), System.IO.Path.Combine(folder, n));
        }

        // Downloads with progress; false when the server answers with a web page (a sign-in) instead of the file.
        static bool DownloadFile(string url, string file, Action<string> say)
        {
            var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
            req.UserAgent = "Leonida-Test-Lab"; req.AllowAutoRedirect = true;
            using (var resp = (System.Net.HttpWebResponse)req.GetResponse())
            {
                if ((resp.ContentType ?? "").IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                long total = resp.ContentLength, got = 0; var last = DateTime.MinValue;
                using (var src = resp.GetResponseStream()) using (var dst = File.Create(file))
                {
                    var buf = new byte[1 << 20]; int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        dst.Write(buf, 0, n); got += n;
                        if ((DateTime.Now - last).TotalMilliseconds > 400) { last = DateTime.Now; say(total > 0 ? $"Downloading… {got >> 20} of {total >> 20} MB" : $"Downloading… {got >> 20} MB"); }
                    }
                }
            }
            return true;
        }
        public static bool Signed(string file, string signer) => Os.Signatures.NamesSigner(file, signer);
    }
}
