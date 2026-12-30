// The file a build comes as: which of a release's files is the one for this system and card, what a downloaded file is
// (told by its first bytes, not its name), and unpacking it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class BuildFile
    {
        public enum Kind { Zip, TarGz, Tar, AppImage, Program, CannotUnpack, Other }   // Tar: a .tar.xz, .tar.zst, .tar.bz2 or plain .tar, which Linux's own tar opens; AppImage: a program with its files packed inside, which it unpacks itself
        static bool Linux => Os.Name == "Linux";
        // What the Lab can open here, for its messages.
        public static string Opens => Linux ? ".zip, .tar.gz, .tar.xz or .tar.zst" : ".zip";
        static readonly Regex forWindows = new Regex(@"\.(zip|exe)$", RegexOptions.IgnoreCase), forLinux = new Regex(@"\.(zip|tar\.(gz|xz|zst|bz2)|tgz|txz|tar|AppImage)$", RegexOptions.IgnoreCase), closed = new Regex(@"\.(7z|rar)$", RegexOptions.IgnoreCase);
        // A name the Lab takes when it is dropped on its window: something to unpack, or a program.
        public static bool Named(string file) => (Linux ? forLinux : forWindows).IsMatch(file ?? "") || (Linux && File.Exists(file) && Os.Processes.IsProgram(file));

        // A file to unpack, by its name.
        public static bool Packed(string file) => !(file ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && (Linux ? forLinux : forWindows).IsMatch(file ?? "");

        // A link's last part that is a file to download, for whichever system: no project's name.
        public static bool IsFile(string name) => forWindows.IsMatch(name) || forLinux.IsMatch(name) || closed.IsMatch(name);

        // The one of a release's files to take, by its name; null: none is a build (then the release's source code is taken).
        // vendor: this PC's card, "" when not known.
        public static string Pick(IEnumerable<string> names, string vendor)
        {
            var all = names.ToList(); var best = all.Where(n => (Linux ? forLinux : forWindows).IsMatch(n)).OrderByDescending(n => Score(n, vendor)).FirstOrDefault();
            // (a build for another system would only fail later, with a message that does not say why)
            if (!Linux && best != null && Foreign(best)) throw new Exception($"this release has no build for Windows on this PC's kind of processor (it has {best})");
            if (Linux && (best == null || Foreign(best)))
            {
                var other = best ?? all.FirstOrDefault(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)); if (other != null) throw new Exception($"this release has no build for Linux (it has {other}). Use the link of the project's page instead of the release to compile its source code, if it can be compiled for Linux");
            }
            var shut = all.FirstOrDefault(n => closed.IsMatch(n)); if (best == null && shut != null) throw new Exception($"this release has its build as {shut}, and the Test Lab can only unpack {Opens}. Unpack it yourself, then add its folder");
            return best;
        }
        // Made for another system or another kind of processor, by its name. (one that names this one too, "windows-linux", is for both)
        const string ForWindows = @"(?<!dar)win(dows|32|64|-|_|\.|\d)|\.exe$|msvc", ForLinux = "linux|appimage|ubuntu|steamos";
        static bool Foreign(string n)
        {
            bool Says(string what) => Regex.IsMatch(n, what, RegexOptions.IgnoreCase);
            return Says("aarch64|arm64") && !Says("x64|x86_64|amd64") || Says(@"macos|\bmac\b|darwin|android|" + (Linux ? ForWindows : ForLinux)) && !Says(Linux ? ForLinux : ForWindows);
        }
        static int Score(string n, string vendor)
        {
            n = n.ToLowerInvariant(); int s = 0;
            if (Regex.IsMatch(n, @"source|\bsrc\b|symbol|pdb|debug")) s -= 100;
            if (Regex.IsMatch(n, @"(?<![a-z])(update|upgrade|patch)(?![a-z])")) s -= 60;   // (only the files that changed: no build by itself)
            if (Linux)
            {
                if (Regex.IsMatch(n, @"linux|appimage|ubuntu|steamos")) s += 50;
                if (Foreign(n)) s -= 300;
                if (Regex.IsMatch(n, @"x64|x86_64|amd64")) s += 5;
                if (n.EndsWith(".appimage")) s += 3;   // (it brings its own libraries: it starts on older systems too)
            }
            else
            {
                if (Foreign(n)) s -= 300;
                if (Regex.IsMatch(n, @"win|x64|x86_64")) s += 5;
            }
            foreach (var v in new[] { "nvidia", "amd", "intel" }) if (Regex.IsMatch(n, $@"(?<![a-z]){v}(?![a-z0-9])") || (v == "amd" && Regex.IsMatch(n, @"(?<![a-z])radeon(?![a-z])")) || (v == "intel" && Regex.IsMatch(n, @"(?<![a-z])arc(?![a-z0-9])"))) s += v == vendor ? 20 : -20;
            return s;
        }

        public static Kind Of(string file)
        {
            var b = new byte[262]; int n; using (var f = File.OpenRead(file)) n = f.ReadAtLeast(b, b.Length, false);
            bool Starts(params byte[] with) => n >= with.Length && b.Take(with.Length).SequenceEqual(with);
            if (Starts(0x50, 0x4B)) return Kind.Zip; if (Starts(0x37, 0x7A) || Starts(0x52, 0x61)) return Kind.CannotUnpack;
            if (!Linux) return Starts(0x4D, 0x5A) ? Kind.Program : Kind.Other;
            if (Starts(0x1F, 0x8B)) return Kind.TarGz; if (Starts(0x28, 0xB5, 0x2F, 0xFD) || Starts(0xFD, 0x37, 0x7A, 0x58, 0x5A) || Starts(0x42, 0x5A, 0x68) || (n > 261 && b[257] == 'u' && b[258] == 's' && b[259] == 't' && b[260] == 'a' && b[261] == 'r')) return Kind.Tar;
            if (Starts(0x7F, 0x45, 0x4C, 0x46) && b[8] == 'A' && b[9] == 'I' && b[10] is 1 or 2) return Kind.AppImage;
            return Starts(0x7F, 0x45, 0x4C, 0x46) ? Kind.Program : Starts(0x4D, 0x5A) ? throw new Exception("the link gave a Windows program, and on Linux the Test Lab runs native Linux builds only") : Kind.Other;
        }

        // Into a new folder. On Linux every program in it may then be started: a .zip made on Windows does not say which files are programs.
        public static void Unpack(string file, Kind kind, string into)
        {
            Directory.CreateDirectory(into);
            if (kind == Kind.Zip) ZipFile.ExtractToDirectory(file, into);
            else if (kind == Kind.TarGz) using (var f = File.OpenRead(file)) using (var packed = new GZipStream(f, CompressionMode.Decompress)) System.Formats.Tar.TarFile.ExtractToDirectory(packed, into, false);
            else if (kind == Kind.Tar)
            {
                var psi = new ProcessStartInfo("tar") { UseShellExecute = false, RedirectStandardError = true }; foreach (var a in new[] { "--extract", "--no-same-owner", "--file", file, "--directory", into }) psi.ArgumentList.Add(a);
                using (var p = Process.Start(psi)) { var said = p.StandardError.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) throw new Exception("the build could not be unpacked: " + said.Trim()); }
            }
            else if (kind == Kind.AppImage)
            {
                // (every AppImage does this itself: its files go into a folder squashfs-root, and nothing of the build is started)
                Startable(file); var psi = new ProcessStartInfo(Path.GetFullPath(file), "--appimage-extract") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = into };
                using (var p = Process.Start(psi)) { p.OutputDataReceived += (s, e) => { }; p.BeginOutputReadLine(); var said = p.StandardError.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0 || !Directory.Exists(Path.Combine(into, "squashfs-root"))) throw new Exception("the AppImage could not be unpacked: " + said.Trim()); }
            }
            else throw new ArgumentException("not something to unpack: " + kind);
            if (Linux) foreach (var f in Directory.EnumerateFiles(into, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })) if (f.EndsWith(".sh") || Os.Processes.IsProgram(f)) Startable(f);
        }
        public static void Startable(string file) { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, File.GetUnixFileMode(file) | UnixFileMode.UserExecute); }
    }
}
