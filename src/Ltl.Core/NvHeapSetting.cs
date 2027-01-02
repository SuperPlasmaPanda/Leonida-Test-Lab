// Which NVIDIA shader-heap setting a build reads, told from its program file (read, never run). Writing the setting is the
// platform's (Ltl.Platform.Windows/NvHeap.cs says what the builds do with it).
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class NvHeapSetting
    {
        public const uint Setting = 0x001ABC0F;
        public const uint HeapBytes = 0x80000000; // 2048 MiB
        public const uint Bit = 0x40000000;

        public enum Kind { None, Size, Bit }


        // How the build reads the setting, from its program file: the source path VODKA's code carries in its messages, or the name of
        // the driver profile the others make, "<build> (shader heap)" (Larp: Darner, Popstar; Beer: Beer).
        // Hustler's family says in its log how much "the driver keeps for this program's programs": a size too, and one that is at least what it asks
        // for (0x40000000 or 0x80000000) will do. Many of them are called hustler.exe and share one profile, so all get the same 2048 MiB.
        public static Kind KindOf(byte[] exe) => KindOf(new ProgramText(exe));
        static Kind KindOf(ProgramText program)
        {
            const string both = "shader heap / DXCache settings", bit = @"larp-gpu\src\nvprofile.rs", bitToo = "larp-gpu/src/nvprofile.rs", hustlers = "the driver should keep more room for this program", newer = "MiB for this program's programs"; // (newer: Xiaohu 4.3.0 only reads the size and says how much there is)
            var t = program.Which(both, bit, bitToo, hustlers, newer);
            // (Tequila's newer code: VODKA's file, but it asks for the size, "the shader heap / DXCache settings are not set ... value=0x80000000",
            //  and does not take the bit for it; issues #49 and #50)
            if (t.Contains(both)) return Kind.Size;
            if (t.Contains(bit) || t.Contains(bitToo)) return Kind.Bit;
            return t.Contains(hustlers) || t.Contains(newer) || SizeProfile(program) != null ? Kind.Size : Kind.None;
        }
        // The same for a build's program: its own file, or the library beside it that is all of its code (Hustler.cs). Profile: null for None.
        public static (Kind Kind, string Profile) Of(string exe)
        {
            var program = new ProgramText(exe); var kind = KindOf(program);
            if (kind == Kind.None && Hustler.Library(exe) is string library) kind = KindOf(program = new ProgramText(library));
            return (kind, ProfileName(program, kind, Path.GetFileNameWithoutExtension(exe)));
        }

        // The kind alone, kept until the program changes: a program is a few hundred MB, and the Play page asks again and again.
        static readonly System.Collections.Generic.Dictionary<string, Kind> kinds = new System.Collections.Generic.Dictionary<string, Kind>();
        public static Kind KindFor(string exe)
        {
            var key = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks; lock (kinds) if (kinds.TryGetValue(key, out var known)) return known;
            var kind = Of(exe).Kind; lock (kinds) kinds[key] = kind; return kind;
        }

        // The driver profile a build makes for itself, named as the build names it, so that its own command finds the one the Lab made.
        public const string BitProfile = "larp", LarpProfile = "Larp (shader heap)";
        // One that names none gets a profile of its program's name ("Hustler (shader heap)"), never Larp's: LMB sets 3072 MiB there, and this build's
        // would then be 3072 or 2048 by whether LMB was ever on the PC.
        public static string ProfileName(byte[] exe, string program) => ProfileName(new ProgramText(exe), KindOf(exe), program);
        static string ProfileName(ProgramText exe, Kind kind, string program) => kind switch { Kind.Bit => BitProfile, Kind.Size => SizeProfile(exe) ?? Own(program), _ => null };
        static string Own(string program) { var n = Regex.Replace(program ?? "", "[^A-Za-z0-9]", ""); return (n == "" || !char.IsLetter(n[0]) ? "Game" + n : char.ToUpperInvariant(n[0]) + n.Substring(1)) + " (shader heap)"; }
        // (texts lie end to end in a program: the name is the last word before it, from its capital letter on)
        static readonly Regex Named = new Regex(@"[A-Z][A-Za-z0-9]{1,30} \(shader heap\)");
        static readonly Regex LastWord = new Regex(@"[A-Z]+[a-z0-9]* \(shader heap\)$");
        static string SizeProfile(ProgramText t) => t.Has(LarpProfile) ? LarpProfile : t.First(Named) is string m ? LastWord.Match(m).Value : null;
        // One a build or the Lab made, not the person's own.
        public static bool BuildsOwn(string profile) => profile == BitProfile || Regex.IsMatch(profile ?? "", @"^[A-Z][A-Za-z0-9]* \(shader heap\)$");

        public static bool Wanted(Kind k, uint? value) =>
            value is uint v && (k == Kind.Size ? v >= HeapBytes : k == Kind.Bit && (v & Bit) != 0);

        public static uint Target(Kind k, uint? value) => k == Kind.Size ? HeapBytes : (value ?? 0) | Bit;

        public static string Describe(Kind k, uint? value) =>
            value is uint v ? (k == Kind.Bit ? $"0x{v:X8} (bit 0x40000000 {((v & Bit) != 0 ? "on" : "off")})" : $"{v >> 20} MiB (0x{v:X8})") : "not set (the driver's 512 MiB)";
    }
}
