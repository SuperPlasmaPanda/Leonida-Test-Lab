// Builds and packs the Windows download of a release, the same way every time, on Windows or Linux (.NET 10 SDK):
//
//   dotnet run --project tools/pack-windows -- <the release zip before> <a folder with RouteBench and Capture>
//   dotnet run --project tools/pack-windows -- preview <the release zip before> <the folder>
//   dotnet run --project tools/pack-windows -- check <zip>
//   dotnet run --project tools/pack-windows -- published        (right after publishing: is GitHub's "Latest" mark where it must be?)
//
// The first gives src/bin/Leonida-Test-Lab-<version>.zip. From the zip before come the parts that are not in the repository
// (the benchmark save, PresentMon). The folder is what the two stage.ps1 (tools/ltl-route-bench, tools/ltl-capture) write with
// -Into, on Windows, with a built-from.txt beside the two: which source they were built from (.github/workflows/build.yml writes
// it: download the "leonida-test-lab" files of the GitHub build of this commit). All else is built or copied from here.
//
// `preview` packs the next version for somebody to look at, never for a release: Leonida-Test-Lab-<version>-preview.zip, built with
// -p:Preview=true (it says PREVIEW and shares nothing), in a folder of its own name, so that it is never unzipped over a Lab in use.
//
// There is no Settings.txt in it: the Lab writes its own, and an empty one replaced the person's when they unzipped a new
// version over the old folder.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

static class Pack
{
    const string Name = "Leonida Test Lab", Exe = Name + ".exe";
    const string Repo = "SuperPlasmaPanda/Leonida-Test-Lab";

    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "check") { Check(args[1]); return 0; }
            if (args.Length == 1 && args[0] == "published") { Published(); return 0; }
            if (args.Length == 3 && args[0] == "preview") { Make(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), true); return 0; }
            if (args.Length != 2) throw new Exception("give the release zip before and the folder with RouteBench and Capture, or: check <zip>, or: published");
            Make(Path.GetFullPath(args[0]), Path.GetFullPath(args[1]), false); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine((args.Length == 2 && args[0] != "check" ? "NOT PACKED: " : "NOT RIGHT: ") + e.Message); return 1; }
    }

    static void Make(string before, string parts, bool preview)
    {
        var root = Directory.GetCurrentDirectory(); while (root != null && !File.Exists(Path.Combine(root, "src", "Directory.Build.props"))) root = Path.GetDirectoryName(root);
        if (root == null) throw new Exception("start it inside the repository");
        string R(params string[] p) => Path.Combine(new[] { root }.Concat(p).ToArray());
        var version = Regex.Match(File.ReadAllText(R("src", "Directory.Build.props")), "<Version>(.*?)</Version>").Groups[1].Value;
        if (!File.ReadAllText(R("src", "Ltl.Core", "Report.cs")).Contains($"Version = \"{version}\"")) throw new Exception($"Report.Version is not {version}, as src/Directory.Build.props says");

        // The parts built elsewhere, from the source that is here: an older one ships old faults, or numbers that do not compare.
        string Git(params string[] a)
        {
            var i = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true }; foreach (var x in a) i.ArgumentList.Add(x);
            using var p = Process.Start(i); var said = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(); return p.ExitCode == 0 ? said : throw new Exception("git " + string.Join(" ", a) + " failed");
        }
        var note = Path.Combine(parts, "built-from.txt"); if (!File.Exists(note)) throw new Exception("not there: " + note + ". Take the folder from the GitHub build of this commit, which writes it");
        foreach (var from in new[] { "tools/ltl-route-bench", "tools/ltl-capture" })
        {
            if (Git("status", "--porcelain", "--", from) != "") throw new Exception(from + " has changes that are not committed: the parts were not built from it");
            if (!File.ReadAllLines(note).Contains(from + " " + Git("rev-parse", "HEAD:" + from))) throw new Exception($"{parts} was built from another version of {from} than the one here. Take it from the GitHub build of this commit");
        }
        // No download without every reported bug's test passed on this very source (tests/reported-bugs.txt; the script notes what it passed on).
        var passed = R("src", "bin", "reported-bugs-passed.txt"); if (!File.Exists(passed)) throw new Exception("the tests of the reported bugs have not passed yet: python3 tests/reported-bugs.py (on Linux)");
        foreach (var line in File.ReadAllLines(passed).Select(l => l.Split(' ')))
            if (line.Length != 2 || Git("rev-parse", "HEAD:" + line[0]) != line[1] || Git("status", "--porcelain", "--", line[0]) != "") throw new Exception($"{line[0]} has changed since the reported bugs' tests passed: python3 tests/reported-bugs.py (on Linux)");
        // (timer/build.cmd notes what it built from; the GitHub build asks the same)
        if (Git("hash-object", "timer/cardtimer.cpp", "timer/crumbs.h", "timer/hook.h", "timer/picture.h", "timer/vtable.h", "timer/details.rc", "app/ltl-cardtimer.dll").ReplaceLineEndings("\n") != File.ReadAllText(R("timer", "built-from.txt")).ReplaceLineEndings("\n").Trim())
            throw new Exception("app/ltl-cardtimer.dll was not built from timer/cardtimer.cpp as it is now: build it again with timer/build.cmd");

        // (never a test copy, whatever was built here last)
        foreach (var d in new[] { "obj", "bin" }) if (Directory.Exists(R("src", "Ltl.App.Wpf", d))) Directory.Delete(R("src", "Ltl.App.Wpf", d), true);
        Dotnet(root, "publish", R("src", "Ltl.App.Wpf"), "-c", "Release", "-p:TestCopy=false", "-p:Checks=false", "-p:Preview=" + (preview ? "true" : "false"), "-p:EnableWindowsTargeting=true");
        if (System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(R("src", "Ltl.Core", "bin", "Release", "net10.0", "Ltl.Core.dll"))).Contains("CoreChecks")) throw new Exception("the self-checks are in the program: a download has none (-p:Checks=false)");

        // place in the zip -> where it comes from; the later of two wins
        var files = new SortedDictionary<string, Func<Stream>>(StringComparer.Ordinal);
        void One(string at, string from) => files[at] = () => File.OpenRead(from);
        void All(string at, string from, Func<string, bool> but = null) { if (!Directory.Exists(from)) throw new Exception("not there: " + from); foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) { var rel = Path.GetRelativePath(from, f).Replace('\\', '/'); if (but == null || !but(rel)) One(at + rel, f); } }
        using var old = ZipFile.OpenRead(before);
        foreach (var e in old.Entries.Where(e => !e.FullName.EndsWith('/')))
        {
            var at = e.FullName.StartsWith(Name + "/") ? e.FullName.Substring(Name.Length + 1) : throw new Exception("not a Test Lab download: " + before);
            if (at.StartsWith("Data/Benchmark save/") || at.StartsWith("Data/App/PresentMon/")) files[at] = e.Open;
        }
        All("Data/App/", R("app"), f => f.StartsWith("linux/"));
        All("Data/App/RouteBench/", Path.Combine(parts, "RouteBench")); All("Data/App/Capture/", Path.Combine(parts, "Capture"));
        All("Data/App/font-licenses/", R("src", "bin", "Lab", "font-licenses"));   // (in Data/App, which an update copies)
        One("AGENTS.md", R("AGENTS.md")); One("CHANGELOG.md", R("CHANGELOG.md")); One("LICENSE.txt", R("LICENSE")); One("README.txt", R("docs", "USER-GUIDE.md"));
        One(Exe, R("src", "bin", "Lab", Exe));
        if (preview) files["PREVIEW, READ THIS FIRST.txt"] = () => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(R("tools", "preview-note.txt")).Replace("{version}", version).ReplaceLineEndings("\r\n")));

        var zip = R("src", "bin", $"Leonida-Test-Lab-{version}{(preview ? "-preview" : "")}.zip"); File.Delete(zip);
        var top = Name + (preview ? $" {version} preview" : "") + "/";
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var f in files) { using var from = f.Value(); using var to = z.CreateEntry(top + f.Key, CompressionLevel.Optimal).Open(); from.CopyTo(to); }   // (files only, no folder entries)
        Check(zip);
    }

    // What the Update button (2.0.13 and later) asks of a download, and that nothing is missing.
    static void Check(string zip)
    {
        var m = Regex.Match(Path.GetFileName(zip), @"^Leonida-Test-Lab-(\d+\.\d+\.\d+)(-preview)?\.zip$"); if (!m.Success) throw new Exception("the Update button knows the Windows download by its name: Leonida-Test-Lab-<version>.zip");
        var release = m.Groups[1].Value;
        var to = Path.Combine(Path.GetTempPath(), "ltl-pack-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            ZipFile.ExtractToDirectory(zip, to);
            // (it takes the first file of this name it finds, wherever it is)
            var exes = Directory.GetFiles(to, Exe, SearchOption.AllDirectories);
            if (exes.Length != 1) throw new Exception($"{exes.Length} files named {Exe}: the Update button may take the wrong one");
            var root = Path.GetDirectoryName(exes[0]);
            foreach (var f in new[] { "CHANGELOG.md", "README.txt", "AGENTS.md", "LICENSE.txt", "Data/App/ltl-cardtimer.dll", "Data/App/world-spin.txt", "Data/App/Deck/deck-1.jpg",
                "Data/App/PresentMon/LICENSE.txt", "Data/App/Capture/capture-window.exe", "Data/App/RouteBench/ltl-route-bench.dll", "Data/App/RouteBench/VISE-LICENSE.txt", "Data/App/font-licenses/Selawik-LICENSE.txt", "Data/Benchmark save" })
                if (!File.Exists(Path.Combine(root, f)) && !Directory.Exists(Path.Combine(root, f))) throw new Exception("missing in the zip: " + f);
            if (File.Exists(Path.Combine(root, "Settings.txt"))) throw new Exception("there is a Settings.txt in the zip: unzipped over a Lab in use, it replaces the person's settings");
            if (Directory.GetFiles(Path.Combine(root, "Data/App/PresentMon"), "PresentMon*.exe").Length == 0) throw new Exception("missing in the zip: PresentMon itself, which times the frames");
            if (Directory.GetFiles(Path.Combine(root, "Data/Benchmark save"), "*", SearchOption.AllDirectories).Length < 10) throw new Exception("the benchmark save in the zip is not whole");
            // (a PC without Microsoft's "Visual C++" download can't load what asks for this; the Lab brings it only for the camera flight)
            foreach (var f in new[] { "Data/App/Capture/capture-window.exe", "Data/App/ltl-cardtimer.dll" })
                if (System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(root, f))).Contains("VCRUNTIME140", StringComparison.OrdinalIgnoreCase)) throw new Exception($"{f} asks for VCRUNTIME140.dll, which many PCs do not have: it has to be built with that inside (its stage.ps1 or build.cmd does)");
            // (Windows alone reads a program's version block)
            if (OperatingSystem.IsWindows())
            {
                var v = FileVersionInfo.GetVersionInfo(exes[0]);
                if (v.ProductName != Name || v.OriginalFilename != Name + ".dll" || $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}" != release) throw new Exception($"the Update button refuses it: the program says it is {v.ProductName} {v.FileVersion}");
            }
            if (!Regex.IsMatch(File.ReadAllText(Path.Combine(root, "CHANGELOG.md")), @"(?m)^## " + Regex.Escape(release))) throw new Exception($"CHANGELOG.md has no section for {release}");
            if (m.Groups[2].Success) { Console.WriteLine($"OK: {zip}\n{new FileInfo(zip).Length} bytes, SHA-256 {Sha(zip)}\n\nA preview: hand it over yourself, never publish it."); return; }
            Console.WriteLine($"OK: {zip}\n{new FileInfo(zip).Length} bytes, SHA-256 {Sha(zip)}\n\nPublish it with \"Set as the latest release\" ON (API: \"make_latest\": \"true\").\nThen run: pack-windows published");
        }
        finally { try { Directory.Delete(to, true); } catch { } }
    }

    // After publishing, on GitHub as everyone sees it: the newest release has the "Latest" mark and both downloads.
    static void Published()
    {
        using var web = new HttpClient(); web.DefaultRequestHeaders.UserAgent.ParseAdd("Leonida-Test-Lab");
        JsonElement Ask(string what) => JsonDocument.Parse(web.GetStringAsync($"https://api.github.com/repos/{Repo}/releases{what}").Result).RootElement;
        var latest = Ask("/latest").GetProperty("tag_name").GetString();
        var newest = Ask("?per_page=100").EnumerateArray().Where(r => !r.GetProperty("draft").GetBoolean() && !r.GetProperty("prerelease").GetBoolean() && Regex.IsMatch(r.GetProperty("tag_name").GetString(), @"^v\d+(\.\d+){1,3}$"))
            .OrderByDescending(r => Version.Parse(r.GetProperty("tag_name").GetString().Substring(1))).First();
        var tag = newest.GetProperty("tag_name").GetString(); var files = newest.GetProperty("assets").EnumerateArray().ToList();
        if (latest != tag) throw new Exception($"GitHub's \"Latest\" is {latest}, the newest release is {tag}. Edit {tag} on GitHub and tick \"Set as the latest release\"");
        var both = new[] { $"Leonida-Test-Lab-{tag.Substring(1)}.zip", $"leonida-test-lab-{tag.Substring(1)}-linux-x64.tar.gz" };
        // (the program alone is put in a draft for a virus scan: it must not stay in the release)
        var extra = files.Select(f => f.GetProperty("name").GetString()).Except(both).ToList(); if (extra.Count > 0) throw new Exception($"{tag} has files that are no download: {string.Join(", ", extra)}. Delete them from the release");
        foreach (var name in both)
            if (!files.Any(f => f.GetProperty("name").GetString() == name && f.TryGetProperty("digest", out var d) && (d.GetString() ?? "").StartsWith("sha256:"))) throw new Exception($"{tag} has no {name} with a checksum: the Update button on that system does not offer it");
        Console.WriteLine($"OK: \"Latest\" is {tag}, the newest release, with both downloads.");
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
