// The tools the Test Lab uses or works beside, where each comes from, and whether it is on this PC.
// Open-source ones come with the Test Lab (PresentMon) or from their own release page (Tracy, checked against its known
// checksum). The others are never shipped here: the Test Lab gets them straight from their maker. Microsoft's compiler
// comes from Microsoft's servers; PIX and Nsight Systems: the newest installer is found on the maker's own download page,
// downloaded from the maker's servers, its digital signature checked (valid, and signed by the maker), then run in its
// own quiet-with-progress mode (Windows asks for administrator rights). Windows Performance Analyzer comes from the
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
        public bool Auto;                 // the Test Lab downloads it itself (with advanced mode's files)
        // Got straight from its maker: LinkPage is the maker's own download page, read each time for the newest installer
        // (LinkPattern, the first match); or Winget, a Microsoft Store id installed with Windows' own winget. Signer: the
        // installer's digital signature must be valid and name this company before it is run. InstallArgs: its own
        // quiet-with-progress switches ({file} is the downloaded file).
        public string LinkPage, LinkPattern, Signer, InstallExe, InstallArgs, Winget;
        public bool Installable => LinkPage != null || Winget != null;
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

        public static readonly List<ToolInfo> All = new List<ToolInfo>
        {
            new ToolInfo { Id = "presentmon", Name = "Intel PresentMon", Maker = "Intel", License = "open source (MIT)",
                What = "frame timer: times every frame from outside the game for the leaderboards' fps", HowGot = "comes with the Test Lab",
                Page = "https://github.com/GameTechDev/PresentMon",
                Find = () => FirstFile(System.IO.Path.Combine(Lab.AppDir, "PresentMon"), "PresentMon*.exe") },
            new ToolInfo { Id = "tracy", Name = "Tracy profiler", Maker = "Bartosz Taudul", License = "open source (BSD-3-Clause)",
                What = "profiler: a timeline of every thread and frame of a run, for finding where the time goes", HowGot = "downloaded from Tracy's own GitHub release, checked against its known checksum",
                Page = "https://github.com/wolfpld/tracy", Auto = true, Find = () => Tracy.Viewer() },
            new ToolInfo { Id = "msvc", Name = "Microsoft C++ compiler and Windows SDK", Maker = "Microsoft", License = "free, not open source",
                What = "compiler: builds the game with Tracy's timing markers in it", HowGot = "downloaded from Microsoft's own servers into Data\\Tools (about 1.2 GB, nothing installed)",
                Page = "https://visualstudio.microsoft.com/visual-cpp-build-tools/", Auto = true,
                Find = () => Toolchain.HasFullCpp() ? Lab.Tools : null },
            new ToolInfo { Id = "wpr", Name = "Windows Performance Recorder", Maker = "Microsoft", License = "part of Windows",
                What = "Windows' own recorder: whole-PC traces of a run (memory, disk, CPU)", HowGot = "comes with Windows, nothing to download",
                Page = "https://learn.microsoft.com/windows-hardware/test/wpt/windows-performance-recorder",
                Find = () => Exists(System.IO.Path.Combine(Sys, "wpr.exe")) },
            new ToolInfo { Id = "nvidia-smi", Name = "nvidia-smi", Maker = "NVIDIA", License = "part of NVIDIA's driver",
                What = "NVIDIA's card monitor: the graphics card's clocks, power and memory through a run", HowGot = "comes with NVIDIA's driver, nothing to download",
                Page = "https://developer.nvidia.com/system-management-interface",
                Find = () => Exists(System.IO.Path.Combine(Sys, "nvidia-smi.exe"), System.IO.Path.Combine(Pf, @"NVIDIA Corporation\NVSMI\nvidia-smi.exe")) },
            new ToolInfo { Id = "wpa", Name = "Windows Performance Analyzer", Maker = "Microsoft", License = "free, not open source",
                What = "viewer: opens the Windows Performance Recorder traces as graphs and tables", HowGot = "installed from the Microsoft Store by Windows' own winget (no account needed)",
                Page = "https://apps.microsoft.com/detail/9n0w1b2bxgnz", Winget = "9N0W1B2BXGNZ",
                Find = () => Exists(System.IO.Path.Combine(Env("LOCALAPPDATA"), @"Microsoft\WindowsApps\wpa.exe"), System.IO.Path.Combine(Pf86, @"Windows Kits\10\Windows Performance Toolkit\wpa.exe"), System.IO.Path.Combine(Pf, @"Windows Kits\10\Windows Performance Toolkit\wpa.exe")) },
            new ToolInfo { Id = "pix", Name = "PIX on Windows", Maker = "Microsoft", License = "free, not open source",
                What = "Microsoft's profiler and graphics debugger: timing captures of the CPU and the card, and captures of one frame step by step", HowGot = "the newest installer downloaded from Microsoft's servers, its signature checked, then installed (Windows asks for administrator rights)",
                Page = "https://devblogs.microsoft.com/pix/download/", LinkPage = "https://devblogs.microsoft.com/pix/download/",
                LinkPattern = @"https://download\.microsoft\.com/download/[^""'<> ]+/PIX-[0-9.]+-Installer-x64\.exe", Signer = "Microsoft Corporation",
                InstallArgs = "/passive /norestart",
                Find = () => FirstFile(System.IO.Path.Combine(Pf, "Microsoft PIX"), "WinPix.exe") },
            new ToolInfo { Id = "nsight-systems", Name = "NVIDIA Nsight Systems", Maker = "NVIDIA", License = "free, not open source",
                What = "profiler: a timeline of the CPU, the graphics card and NVIDIA's driver together", HowGot = "the newest installer downloaded from NVIDIA's servers, its signature checked, then installed (Windows asks for administrator rights; if NVIDIA asks for a sign-in, its page opens instead)",
                Page = "https://developer.nvidia.com/nsight-systems/get-started", LinkPage = "https://developer.nvidia.com/nsight-systems/get-started",
                LinkPattern = @"https://developer\.nvidia\.com/downloads/assets/tools/secure/nsight-systems/[^""'<> ]+?\.msi", Signer = "NVIDIA Corporation",
                InstallExe = "msiexec.exe", InstallArgs = "/i \"{file}\" /passive /norestart",
                Find = () => Nsys() },
        };

        // The programs inside the tools that runs and the Analysis window use (null: not on this PC).
        // PIX: pixtool.exe beside WinPix.exe (C:\Program Files\Microsoft PIX\<version>\), the newest version.
        public static string WinPix() => Get("pix").Path;
        public static string PixTool() { var w = WinPix(); var t = w == null ? null : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(w), "pixtool.exe"); return t != null && File.Exists(t) ? t : null; }
        // Nsight Systems: the newest "C:\Program Files\NVIDIA Corporation\Nsight Systems <version>" folder; the command line
        // is target-windows-x64\nsys.exe, the viewer host-windows-x64\nsys-ui.exe (NVIDIA's documented layout).
        static string NsightDir(string sub, string exe)
        {
            var root = System.IO.Path.Combine(Pf, "NVIDIA Corporation"); if (!Directory.Exists(root)) return null;
            foreach (var d in Directory.GetDirectories(root, "Nsight Systems*").OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var f = System.IO.Path.Combine(d, sub, exe); if (File.Exists(f)) return f;
                f = FirstFile(d, exe); if (f != null) return f;
            }
            return null;
        }
        public static string Nsys() => NsightDir("target-windows-x64", "nsys.exe");
        public static string NsysUi() => NsightDir("host-windows-x64", "nsys-ui.exe");
        public static string Wpa() => Get("wpa").Path;

        public static ToolInfo Get(string id) => All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

        // Gets a tool straight from its maker and installs it. Returns what happened in plain words; "page" is set when
        // the maker wants a sign-in (or the install could not start) and its own page should open instead.
        public static string Install(ToolInfo t, Action<string> say, out bool page)
        {
            page = false;
            if (t.Winget != null)
            {
                var wg = System.IO.Path.Combine(Env("LOCALAPPDATA"), @"Microsoft\WindowsApps\winget.exe");
                if (!File.Exists(wg)) { page = true; return "Windows' winget is not on this PC: its Microsoft Store page opens instead."; }
                say("Installing from the Microsoft Store…");
                var psi = new System.Diagnostics.ProcessStartInfo(wg, $"install --id {t.Winget} --source msstore --accept-package-agreements --accept-source-agreements --silent --disable-interactivity")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    var outText = p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEnd(); p.WaitForExit(30 * 60 * 1000);
                    if (t.Here) return "Installed.";
                    U.Append(Lab.R("tools-install.txt"), DateTime.Now.ToString("s") + " " + t.Id + " winget exit " + (p.HasExited ? p.ExitCode : -1) + "\r\n" + outText.Result);
                    page = true; return "The Microsoft Store did not install it (details in tools-install.txt): its page opens instead.";
                }
            }
            if (t.LinkPage == null) { page = true; return "No direct download for this one: its page opens."; }
            say("Finding the newest installer on " + new Uri(t.LinkPage).Host + "…");
            var html = Net.Get(t.LinkPage);
            var m = System.Text.RegularExpressions.Regex.Match(html, t.LinkPattern);
            if (!m.Success) { page = true; return "Its download link was not found on the maker's page: the page opens instead."; }
            var url = System.Net.WebUtility.HtmlDecode(m.Value);
            var dir = System.IO.Path.Combine(Lab.Tools, "Installers"); Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(new Uri(url).AbsolutePath));
            if (!File.Exists(file) || !Signed(file, t.Signer))
            {
                var tmp = file + ".part";
                if (!DownloadFile(url, tmp, say)) { try { File.Delete(tmp); } catch { } page = true; return "The maker asks for a sign-in before this download: its page opens, sign in there and the download starts."; }
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
            if (!Signed(file, t.Signer)) { try { File.Delete(file); } catch { } return $"Not installed: the download is not signed by {t.Signer}, so it was deleted."; }
            say("Installing (Windows asks for administrator rights)…");
            var exe = t.InstallExe ?? file; var args = (t.InstallArgs ?? "").Replace("{file}", file);
            try
            {
                using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas" }))
                {
                    p.WaitForExit();
                    if (p.ExitCode != 0 && p.ExitCode != 3010) U.Append(Lab.R("tools-install.txt"), DateTime.Now.ToString("s") + " " + t.Id + " installer exit " + p.ExitCode);
                }
                // An installer that did not take its quiet switches: run once more with its own windows.
                if (!t.Here && t.InstallExe == null)
                {
                    say("Installing with its own windows…");
                    using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true, Verb = "runas" })) p.WaitForExit();
                }
            }
            catch (System.ComponentModel.Win32Exception) { return "Not installed: Windows' permission was declined."; }
            return t.Here ? "Installed." : "The installer finished, but the tool was not found where it usually goes (see tools-install.txt).";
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

        // A valid Authenticode signature (WinVerifyTrust) whose signer names the maker.
        public static bool Signed(string file, string signer)
        {
            try
            {
                if (!File.Exists(file)) return false;
                if (WinTrust.Verify(file) != 0) return false;
                var cert = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(file);
                return cert.Subject.IndexOf("O=" + signer, StringComparison.OrdinalIgnoreCase) >= 0 || cert.Subject.IndexOf("CN=" + signer, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }
    }

    static class WinTrust
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        class FileInfo { public uint cbStruct = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(FileInfo)); public string pcwszFilePath; public IntPtr hFile = IntPtr.Zero; public IntPtr pgKnownSubject = IntPtr.Zero; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        class Data
        {
            public uint cbStruct = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Data));
            public IntPtr pPolicyCallbackData = IntPtr.Zero, pSIPClientData = IntPtr.Zero;
            public uint dwUIChoice = 2;            // WTD_UI_NONE
            public uint fdwRevocationChecks = 0;   // WTD_REVOKE_NONE
            public uint dwUnionChoice = 1;         // WTD_CHOICE_FILE
            public IntPtr pFile;
            public uint dwStateAction = 0, hWVTStateData = 0;
            public IntPtr pwszURLReference = IntPtr.Zero;
            public uint dwProvFlags = 0x10;        // WTD_CACHE_ONLY_URL_RETRIEVAL
            public uint dwUIContext = 0;
        }
        [System.Runtime.InteropServices.DllImport("wintrust.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid action, Data data);
        static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        public static int Verify(string file)
        {
            var fi = new FileInfo { pcwszFilePath = file };
            var p = System.Runtime.InteropServices.Marshal.AllocHGlobal(System.Runtime.InteropServices.Marshal.SizeOf(fi));
            try { System.Runtime.InteropServices.Marshal.StructureToPtr(fi, p, false); return WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, new Data { pFile = p }); }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(p); }
        }
    }
}
