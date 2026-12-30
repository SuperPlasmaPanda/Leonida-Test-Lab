// Which of the game's own imported functions each build supplies (its "hooks"): read from the game's program and
// each build's program, the same for any build that answers the game's imports by name. Nothing is run.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    public static class GameHooks
    {
        // The game's program: the largest .exe in the game folder.
        public static string GameExe(string folder) =>
            Directory.Exists(folder) ? new DirectoryInfo(folder).GetFiles("*.exe").OrderByDescending(f => f.Length).Select(f => f.FullName).FirstOrDefault() : null;

        // Whether the file is a whole Windows program. Windows puts a message box on the screen for one that isn't, when it is started.
        public static bool IsProgram(string exe)
        {
            using var f = File.OpenRead(exe); var b = new byte[0x40]; if (f.ReadAtLeast(b, b.Length, false) < b.Length || b[0] != 'M' || b[1] != 'Z') return false;
            int pe = BitConverter.ToInt32(b, 0x3C); if (pe < 0x40 || pe > f.Length - 4) return false;
            f.Position = pe; f.ReadExactly(b, 0, 4); return BitConverter.ToUInt32(b, 0) == 0x4550;
        }

        // Every function the program imports by name, as "dll!name" (PE32+ and PE32; ordinals and delay-loaded imports left out).
        public static List<string> Imports(string exe)
        {
            var b = File.ReadAllBytes(exe); var res = new List<string>();
            if (b.Length < 0x40) return res; int pe = BitConverter.ToInt32(b, 0x3C); if (pe < 0 || pe + 264 > b.Length || BitConverter.ToUInt32(b, pe) != 0x4550) return res;   // (not a whole Windows program)
            int nSec = BitConverter.ToUInt16(b, pe + 6), optSize = BitConverter.ToUInt16(b, pe + 20), opt = pe + 24;
            bool wide = BitConverter.ToUInt16(b, opt) == 0x20B; int dirs = opt + (wide ? 112 : 96);
            if (dirs + 12 > b.Length) return res;
            uint impRva = BitConverter.ToUInt32(b, dirs + 8); if (impRva == 0) return res;
            int secs = opt + optSize;
            Func<uint, int> off = rva =>
            {
                for (int i = 0; i < nSec; i++)
                {
                    int s = secs + i * 40; if (s < 0 || s + 40 > b.Length) break;
                    uint va = BitConverter.ToUInt32(b, s + 12), size = Math.Max(BitConverter.ToUInt32(b, s + 8), BitConverter.ToUInt32(b, s + 16)), raw = BitConverter.ToUInt32(b, s + 20);
                    if (rva >= va && rva < va + size) return (int)(rva - va + raw);
                }
                return -1;
            };
            Func<int, string> cstr = o => { int e = o; while (e < b.Length && b[e] != 0) e++; return Encoding.ASCII.GetString(b, o, e - o); };
            for (int d = off(impRva); d > 0 && d + 20 <= b.Length; d += 20)
            {
                uint look = BitConverter.ToUInt32(b, d), nameRva = BitConverter.ToUInt32(b, d + 12), first = BitConverter.ToUInt32(b, d + 16);
                if (nameRva == 0) break;
                int nameOff = off(nameRva); if (nameOff < 0 || nameOff >= b.Length) continue;
                string dll = cstr(nameOff).ToLowerInvariant(); int t = off(look != 0 ? look : first); if (t < 0) continue;
                for (; t + (wide ? 8 : 4) <= b.Length; t += wide ? 8 : 4)
                {
                    ulong v = wide ? BitConverter.ToUInt64(b, t) : BitConverter.ToUInt32(b, t); if (v == 0) break;
                    if ((wide ? v >> 63 : v >> 31) != 0) continue;   // by ordinal
                    int n = off((uint)v); if (n > 0 && n + 2 < b.Length) res.Add(dll + "!" + cstr(n + 2));
                }
            }
            return res;
        }

        // Which of these function names appear in a build's program. shortcut: a name inside a longer one (Sleep in SleepEx)
        // counts as there; read the program's own export table instead if a build ever gives false matches.
        public static HashSet<string> Supplied(string buildExe, IEnumerable<string> names)
        {
            var b = File.ReadAllBytes(buildExe); var runs = new StringBuilder(); int start = -1;
            for (int i = 0; i <= b.Length; i++)
            {
                bool w = i < b.Length && (b[i] == '_' || (b[i] >= '0' && b[i] <= '9') || (b[i] >= 'A' && b[i] <= 'Z') || (b[i] >= 'a' && b[i] <= 'z'));
                if (w && start < 0) start = i;
                else if (!w && start >= 0) { if (i - start >= 4) runs.Append(Encoding.ASCII.GetString(b, start, i - start)).Append('\n'); start = -1; }
            }
            // (a name the build imports itself is its own need, such as the C runtime, not an answer to the game)
            var own = new HashSet<string>(Imports(buildExe).Select(x => x.Substring(x.IndexOf('!') + 1)));
            var text = runs.ToString();
            return new HashSet<string>(names.Where(n => !own.Contains(n) && text.IndexOf(n, StringComparison.Ordinal) >= 0));
        }
    }
}
