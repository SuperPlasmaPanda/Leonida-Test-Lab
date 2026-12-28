// Which processor-made versions of a build's program this PC can run, the best first, as builds name them at the end of the
// file: znver5 (AMD Ryzen 9000), alderlake (Intel's 12th generation and later), avx2.
using System;
using System.Collections.Generic;
using System.Runtime.Intrinsics.X86;

namespace Ltl
{
    static class Processor
    {
        static string[] kinds;
        public static string[] Kinds() => kinds ??= Read();
        static string[] Read()
        {
            if (!X86Base.IsSupported) return new string[0];
            var (_, b, c, d) = X86Base.CpuId(0, 0); var maker = Text(b) + Text(d) + Text(c); int top = X86Base.CpuId(0, 0).Eax;
            int family = Family(X86Base.CpuId(1, 0).Eax), more = top >= 7 ? X86Base.CpuId(7, 0).Ecx : 0;
            // (GFNI, VAES and VPCLMULQDQ: what a program made for Intel's 12th generation uses besides AVX-VNNI)
            return For(maker, family, Avx512F.IsSupported, AvxVnni.IsSupported && (more & 0x700) == 0x700, Avx2.IsSupported && Fma.IsSupported && Bmi2.IsSupported);
        }
        static string Text(int four) => System.Text.Encoding.ASCII.GetString(BitConverter.GetBytes(four));
        internal static int Family(int signature) { int f = signature >> 8 & 15; return f == 15 ? f + (signature >> 20 & 255) : f; }
        internal static string[] For(string maker, int family, bool avx512, bool vnni, bool avx2)
        {
            var l = new List<string>();
            if (maker == "AuthenticAMD" && family >= 26 && avx512) l.Add("znver5");
            if (maker == "GenuineIntel" && vnni) l.Add("alderlake");
            if (avx2) l.Add("avx2");
            return l.ToArray();
        }
    }
}
