// Which NVIDIA shader-heap setting a build reads, told from its program file (read, never run). Writing the setting is the
// platform's (Ltl.Platform.Windows/NvHeap.cs says what the builds do with it).
using System.Text;

namespace Ltl
{
    public static class NvHeapSetting
    {
        public const uint Setting = 0x001ABC0F;
        public const uint HeapBytes = 0x80000000; // 2048 MiB
        public const uint Bit = 0x40000000;

        public enum Kind { None, Size, Bit }


        // How the build reads the setting, from its program file: the profile name of the Darner/Popstar code, or the
        // source path VODKA's code carries in its messages.
        public static Kind KindOf(byte[] exe)
        {
            var t = Encoding.ASCII.GetString(exe);
            // (Tequila's newer code: VODKA's file, but it asks for the size, "the shader heap / DXCache settings are not set ... value=0x80000000",
            //  and does not take the bit for it; issues #49 and #50)
            if (t.Contains("shader heap / DXCache settings")) return Kind.Size;
            if (t.Contains(@"larp-gpu\src\nvprofile.rs") || t.Contains("larp-gpu/src/nvprofile.rs")) return Kind.Bit;
            if (t.Contains("Larp (shader heap)")) return Kind.Size;
            return Kind.None;
        }

        public static bool Wanted(Kind k, uint? value) =>
            value is uint v && (k == Kind.Size ? v >= HeapBytes : k == Kind.Bit && (v & Bit) != 0);

        public static uint Target(Kind k, uint? value) => k == Kind.Size ? HeapBytes : (value ?? 0) | Bit;

        public static string Describe(Kind k, uint? value) =>
            value is uint v ? (k == Kind.Bit ? $"0x{v:X8} (bit 0x40000000 {((v & Bit) != 0 ? "on" : "off")})" : $"{v >> 20} MiB (0x{v:X8})") : "not set (the driver's 512 MiB)";
    }
}
