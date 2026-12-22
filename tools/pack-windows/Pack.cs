// Builds and packs the Windows download of a release, the same way every time, on Windows or Linux (.NET 10 SDK):
//
//   dotnet run --project tools/pack-windows -- <the release zip before> <a folder with RouteBench and Capture>
//   dotnet run --project tools/pack-windows -- check <zip>
//
// The first gives src/bin/Leonida-Test-Lab-<version>.zip. From the zip before come the parts that are not in the repository
// (the benchmark save, PresentMon, the empty Settings.txt). The folder is what the two stage.ps1 (tools/ltl-route-bench,
// tools/ltl-capture) write with -Into, on Windows. All else is built or copied from here.
//
// "Leonida Test Lab.exe" in the zip is the starter (src/Ltl.Starter), and the real program is Data/App/Program/Leonida Test
// Lab.program: a Lab before 3.0 updates itself only to a .NET Framework program of that name, and copies only that, the four
// texts and Data/App. Check() does what its Update button does before it takes a download, and fails when it would refuse.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

static class Pack
{
    const string Name = "Leonida Test Lab", Top = Name + "/", Exe = Name + ".exe", Program = "Data/App/Program/" + Name + ".program";

    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "check") { Check(args[1]); return 0; }
            if (args.Length != 2) throw new Exception("give the release zip before and the folder with RouteBench and Capture, or: check <zip>");
            Make(Path.GetFullPath(args[0]), Path.GetFullPath(args[1])); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine("NOT PACKED: " + e.Message); return 1; }
    }

    static void Make(string before, string parts)
    {
        var root = Directory.GetCurrentDirectory(); while (root != null && !File.Exists(Path.Combine(root, "src", "Directory.Build.props"))) root = Path.GetDirectoryName(root);
        if (root == null) throw new Exception("start it inside the repository");
        string R(params string[] p) => Path.Combine(new[] { root }.Concat(p).ToArray());
        var version = Regex.Match(File.ReadAllText(R("src", "Directory.Build.props")), "<Version>(.*?)</Version>").Groups[1].Value;
        if (!File.ReadAllText(R("src", "Ltl.Core", "Report.cs")).Contains($"Version = \"{version}\"")) throw new Exception($"Report.Version is not {version}, as src/Directory.Build.props says");

        // (never a test copy, whatever was built here last)
        foreach (var project in new[] { "Ltl.App.Wpf", "Ltl.Starter" }) foreach (var d in new[] { "obj", "bin" }) if (Directory.Exists(R("src", project, d))) Directory.Delete(R("src", project, d), true);
        Dotnet(root, "publish", R("src", "Ltl.App.Wpf"), "-c", "Release", "-p:TestCopy=false");
        Dotnet(root, "build", R("src", "Ltl.Starter"), "-c", "Release");
        var real = R("src", "bin", "Lab", Exe);

        // place in the zip -> where it comes from; the later of two wins
        var files = new SortedDictionary<string, Func<Stream>>(StringComparer.Ordinal);
        void One(string at, string from) => files[at] = () => File.OpenRead(from);
        void All(string at, string from, Func<string, bool> but = null) { if (!Directory.Exists(from)) throw new Exception("not there: " + from); foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) { var rel = Path.GetRelativePath(from, f).Replace('\\', '/'); if (but == null || !but(rel)) One(at + rel, f); } }
        using var old = ZipFile.OpenRead(before);
        foreach (var e in old.Entries.Where(e => !e.FullName.EndsWith('/')))
        {
            var at = e.FullName.StartsWith(Top) ? e.FullName.Substring(Top.Length) : throw new Exception("not a Test Lab download: " + before);
            if (at == "Settings.txt" || at.StartsWith("Data/Benchmark save/") || at.StartsWith("Data/App/PresentMon/")) files[at] = e.Open;
        }
        All("Data/App/", R("app"), f => f.StartsWith("linux/"));
        All("Data/App/RouteBench/", Path.Combine(parts, "RouteBench")); All("Data/App/Capture/", Path.Combine(parts, "Capture"));
        All("Data/App/font-licenses/", R("src", "bin", "Lab", "font-licenses"));   // (in Data/App, which an update copies)
        One("AGENTS.md", R("AGENTS.md")); One("CHANGELOG.md", R("CHANGELOG.md")); One("LICENSE.txt", R("LICENSE")); One("README.txt", R("docs", "README.txt"));
        One(Exe, R("src", "bin", "Starter", Exe)); One(Program, real);
        var sum = Sha(real); files[Program + ".sha256"] = () => new MemoryStream(System.Text.Encoding.ASCII.GetBytes(sum));

        var zip = R("src", "bin", $"Leonida-Test-Lab-{version}.zip"); File.Delete(zip);
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var f in files) { using var from = f.Value(); using var to = z.CreateEntry(Top + f.Key, CompressionLevel.Optimal).Open(); from.CopyTo(to); }   // (files only, no folder entries)
        Check(zip);
    }

    // What the Update button of 2.0.12 asks of a download (its src/Ui/Update.cs), then what the starter needs.
    static void Check(string zip)
    {
        var named = Regex.Match(Path.GetFileName(zip), @"\d+(\.\d+){1,3}").Value; if (!System.Version.TryParse(named, out var release)) throw new Exception("no version in the zip's name");
        var to = Path.Combine(Path.GetTempPath(), "ltl-pack-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            ZipFile.ExtractToDirectory(zip, to);
            // (it takes the first file of this name it finds, wherever it is)
            var exes = Directory.GetFiles(to, Exe, SearchOption.AllDirectories);
            if (exes.Length != 1) throw new Exception($"{exes.Length} files named {Exe}: an older Lab may take the wrong one");
            AssemblyName a; try { a = AssemblyName.GetAssemblyName(exes[0]); } catch (Exception e) { throw new Exception($"a Lab before 3.0 refuses it: {Exe} is no .NET Framework program ({e.Message})"); }
            if (a.Name != Name) throw new Exception($"a Lab before 3.0 refuses it: the program calls itself {a.Name}");
            if (a.Version < release || a.Version <= new Version(2, 0, 12)) throw new Exception($"a Lab before 3.0 refuses it: the program says it is {a.Version}, the release is {release}");
            var root = Path.GetDirectoryName(exes[0]);
            foreach (var f in new[] { Program, Program + ".sha256", "CHANGELOG.md", "README.txt", "AGENTS.md", "LICENSE.txt", "Settings.txt", "Data/App/ltl-cardtimer.dll", "Data/App/world-spin.txt", "Data/App/Deck/deck-1.jpg",
                "Data/App/PresentMon/LICENSE.txt", "Data/App/Capture/capture-window.exe", "Data/App/RouteBench/ltl-route-bench.dll", "Data/App/RouteBench/VISE-LICENSE.txt", "Data/App/font-licenses/Selawik-LICENSE.txt", "Data/Benchmark save" })
                if (!File.Exists(Path.Combine(root, f)) && !Directory.Exists(Path.Combine(root, f))) throw new Exception("missing in the zip: " + f);
            if (Sha(Path.Combine(root, Program)) != File.ReadAllText(Path.Combine(root, Program + ".sha256"))) throw new Exception("the program's checksum is not the one beside it");
            // (Windows alone reads a program's version block)
            if (OperatingSystem.IsWindows())
            {
                var v = FileVersionInfo.GetVersionInfo(Path.Combine(root, Program));
                if (v.ProductName != Name || v.OriginalFilename != Name + ".dll" || new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart) != new Version(a.Version.Major, a.Version.Minor, a.Version.Build)) throw new Exception($"the program is not Test Lab {a.Version}: {v.ProductName} {v.FileVersion}");
                var s = FileVersionInfo.GetVersionInfo(exes[0]);
                if (s.ProductName != Name || s.OriginalFilename != Exe) throw new Exception("Test Lab 3.0 refuses it (LabExe.VersionOf)");
            }
            if (!Regex.IsMatch(File.ReadAllText(Path.Combine(root, "CHANGELOG.md")), @"(?m)^## " + Regex.Escape(a.Version.ToString(3)))) throw new Exception($"CHANGELOG.md has no section for {a.Version.ToString(3)}");
            Console.WriteLine($"OK: {zip}\n{new FileInfo(zip).Length} bytes, SHA-256 {Sha(zip)}\nThe Update button of 2.0.x takes it. Offer it as the release's only .zip.");
        }
        finally { try { Directory.Delete(to, true); } catch { } }
    }

    static string Sha(string file) { using var f = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(f)); }
    static void Dotnet(string root, params string[] args)
    {
        // (the dotnet this runs on: another one, first on the PATH, may be too old. Its runtime is in <dotnet>/shared/Microsoft.NETCore.App/<version>.)
        var i = new ProcessStartInfo(Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"))) { WorkingDirectory = root };
        foreach (var a in args) i.ArgumentList.Add(a);
        using var p = Process.Start(i); p.WaitForExit(); if (p.ExitCode != 0) throw new Exception("dotnet " + args[0] + " failed");
    }
}
