// The tools the Test Lab uses or works beside, where each comes from, and whether it is on this PC.
// Open-source ones come with the Test Lab (PresentMon) or from their own release page (Tracy, checked against its known
// checksum). The others are never shipped here: the Test Lab gets them from their maker (Microsoft's compiler, from
// Microsoft's servers) or opens the maker's own download page (PIX, Windows Performance Analyzer, Nsight Systems: each
// has its own installer or store page, and NVIDIA's may ask for a free account). Windows Performance Recorder comes with
// Windows, nvidia-smi with NVIDIA's driver. Test-only tools that change Windows' settings for a program (GFlags, UMDH's
// heap tracing) are left out on purpose.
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
                What = "times every frame from outside the game (the leaderboards' fps)", HowGot = "comes with the Test Lab",
                Page = "https://github.com/GameTechDev/PresentMon",
                Find = () => FirstFile(System.IO.Path.Combine(Lab.AppDir, "PresentMon"), "PresentMon*.exe") },
            new ToolInfo { Id = "tracy", Name = "Tracy profiler", Maker = "Bartosz Taudul", License = "open source (BSD-3-Clause)",
                What = "a timeline of every thread and frame (Tracy captures)", HowGot = "downloaded from Tracy's own GitHub release, checked against its known checksum",
                Page = "https://github.com/wolfpld/tracy", Auto = true, Find = () => Tracy.Viewer() },
            new ToolInfo { Id = "msvc", Name = "Microsoft C++ compiler and Windows SDK", Maker = "Microsoft", License = "free, not open source",
                What = "needed to build the game with Tracy's markers", HowGot = "downloaded from Microsoft's own servers into Data\\Tools (about 1.2 GB, nothing installed)",
                Page = "https://visualstudio.microsoft.com/visual-cpp-build-tools/", Auto = true,
                Find = () => Toolchain.HasFullCpp() ? Lab.Tools : null },
            new ToolInfo { Id = "wpr", Name = "Windows Performance Recorder", Maker = "Microsoft", License = "part of Windows",
                What = "whole-PC traces of a run (WPR=)", HowGot = "comes with Windows, nothing to download",
                Page = "https://learn.microsoft.com/windows-hardware/test/wpt/windows-performance-recorder",
                Find = () => Exists(System.IO.Path.Combine(Sys, "wpr.exe")) },
            new ToolInfo { Id = "nvidia-smi", Name = "nvidia-smi", Maker = "NVIDIA", License = "part of NVIDIA's driver",
                What = "the graphics card's clocks, power and memory through a run", HowGot = "comes with NVIDIA's driver, nothing to download",
                Page = "https://developer.nvidia.com/system-management-interface",
                Find = () => Exists(System.IO.Path.Combine(Sys, "nvidia-smi.exe"), System.IO.Path.Combine(Pf, @"NVIDIA Corporation\NVSMI\nvidia-smi.exe")) },
            new ToolInfo { Id = "wpa", Name = "Windows Performance Analyzer", Maker = "Microsoft", License = "free, not open source",
                What = "opens the WPR traces (.etl) as graphs and tables", HowGot = "from the Microsoft Store (Microsoft's own page opens)",
                Page = "https://apps.microsoft.com/detail/9n0w1b2bxgnz",
                Find = () => Exists(System.IO.Path.Combine(Env("LOCALAPPDATA"), @"Microsoft\WindowsApps\wpa.exe"), System.IO.Path.Combine(Pf86, @"Windows Kits\10\Windows Performance Toolkit\wpa.exe"), System.IO.Path.Combine(Pf, @"Windows Kits\10\Windows Performance Toolkit\wpa.exe")) },
            new ToolInfo { Id = "pix", Name = "PIX on Windows", Maker = "Microsoft", License = "free, not open source",
                What = "Direct3D 12 GPU captures and timing captures: what the card does in a frame", HowGot = "Microsoft's own download page opens; its installer asks for administrator rights",
                Page = "https://devblogs.microsoft.com/pix/download/",
                Find = () => FirstFile(System.IO.Path.Combine(Pf, "Microsoft PIX"), "WinPix.exe") },
            new ToolInfo { Id = "nsight-systems", Name = "NVIDIA Nsight Systems", Maker = "NVIDIA", License = "free, not open source",
                What = "a timeline of the CPU, the graphics card and the driver together", HowGot = "NVIDIA's own download page opens (it may ask for a free NVIDIA account); its installer asks for administrator rights",
                Page = "https://developer.nvidia.com/nsight-systems/get-started",
                Find = () => Directory.Exists(System.IO.Path.Combine(Pf, "NVIDIA Corporation")) ? Directory.GetDirectories(System.IO.Path.Combine(Pf, "NVIDIA Corporation"), "Nsight Systems*").Select(d => FirstFile(d, "nsys.exe")).FirstOrDefault(f => f != null) : null },
        };

        public static ToolInfo Get(string id) => All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
    }
}
