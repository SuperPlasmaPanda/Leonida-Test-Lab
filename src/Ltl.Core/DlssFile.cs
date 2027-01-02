// NVIDIA's DLSS file for a build that comes without one, or that has it where its program doesn't look (Suspect Native 3.2.2 and VOID
// 2.0.5, 31 Dec 2026: both flew without DLSS). Builds of the larp family and the Hustler kind are told its folder by <PREFIX>DLSS_PATH.
// Nothing is copied or downloaded: the build's own file, else the newest one of the other builds in the Lab, signed by NVIDIA.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class DlssFile
    {
        public const string Name = "nvngx_dlss.dll", Setting = "DLSS_PATH";
        // (three things a check puts in place of the PC's own: whether its card can use DLSS, the programs of the Lab's builds, and the signature)
        internal static Func<bool> CanUse = () => Os.Name == "Windows" && Os.Cards.Main()?.Vendor == "nvidia";
        internal static Func<IEnumerable<string>> Builds = () => Data.KnownBuilds().Select(b => b.Exe);
        internal static Func<string, bool> Signed = f => Tools.Signed(f, "NVIDIA");
        static bool In(string folder) => File.Exists(Path.Combine(folder, Name));

        // Where the program finds it by itself: beside it, or in the folder dlss beside it.
        static bool Beside(string exe) => Path.GetDirectoryName(exe) is { Length: > 0 } d && (In(d) || In(Path.Combine(d, "dlss")));

        // The folder of the build's own file; null: it has none. The program may lie in a folder of its own beside bin (Visix, VOID),
        // so the folder above is looked through too, unless that is where the Lab keeps all builds.
        public static string Own(string exe)
        {
            var d = Path.GetDirectoryName(exe ?? ""); if (string.IsNullOrEmpty(d)) return null;
            var above = Path.GetDirectoryName(d); var places = new List<string> { Path.Combine(d, "dlss"), d };
            if (!string.IsNullOrEmpty(above) && !string.Equals(Paths.Bare(above), Paths.Bare(Lab.Builds), StringComparison.OrdinalIgnoreCase))
                places.AddRange(new[] { Path.Combine(above, "dlss"), Path.Combine(above, "bin", "dlss"), Path.Combine(above, "bin") });
            return places.FirstOrDefault(In);
        }

        // The newest one of these other builds that passes (good: NVIDIA's signature); null: none.
        internal static string Lent(string exe, IEnumerable<string> others, Func<string, bool> good, Func<string, Version> version) =>
            others.Where(o => !string.Equals(o, exe, StringComparison.OrdinalIgnoreCase)).Select(Own).Where(d => d != null).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(d => version(Path.Combine(d, Name))).ThenBy(d => d, StringComparer.OrdinalIgnoreCase).FirstOrDefault(d => good(Path.Combine(d, Name)));

        static Version VersionOf(string file) { var v = FileVersionInfo.GetVersionInfo(file); return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart); }

        // The folder to tell the program, from its own build or another one; null: nothing to tell (it doesn't know the setting, the PC
        // can't use DLSS, or there is no such file in the Lab).
        public static string For(string exe, string prefix)
        {
            try { return !Asks(exe, prefix) ? null : Own(exe) ?? Lent(exe, Builds(), Signed, VersionOf); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { Diagnostics.Skipped(e); return null; }
        }
        static bool Asks(string exe, string prefix, bool wait = true) =>
            !string.IsNullOrEmpty(prefix) && File.Exists(exe) && CanUse() && ExeWords.Names(exe, prefix + Setting, wait);

        // For a build that isn't told its folders anywhere else (Runtimes.Folders): nothing where the program finds the file by itself.
        internal static string ToTell(string exe, string prefix) => Beside(exe) ? null : For(exe, prefix);

        // What to say before such a build is started without DLSS; null: nothing. (One with a download script gets the file from that)
        public const string None = "DLSS file missing";
        public static string Note(string exe, string prefix, bool wait = false) => Runtimes.ScriptOf(exe) == null && Asks(exe, prefix, wait) && For(exe, prefix) == null
            ? "This build came without NVIDIA's DLSS file (" + Name + "), and no other build in the Lab has one. It runs without DLSS, so its picture and fps are different. The build's own launcher may be able to download it" : null;

        // Said in a test's events when the file is another build's.
        public static string Borrowed(string exe, string prefix, IReadOnlyDictionary<string, string> env) =>
            !string.IsNullOrEmpty(prefix) && env.TryGetValue(prefix + Setting, out var d) && Own(exe) == null && In(d) ? $"this build has no DLSS file, so it uses the one in {d}" : null;
    }
}
