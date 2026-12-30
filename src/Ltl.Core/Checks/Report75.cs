// Regression checks for GitHub issue #75's side findings: Windows noted the Lab as leaking memory, because it made strings of whole programs.
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class Report75Checks
    {
        internal static void Run(Action<string, Action> step)
        {
            void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            step("report #75: a program read in pieces gives what the whole one gives", () =>
            {
                var words = new[] { "LARP_GAME_DIR", "BEER_GAME_DIR", "--execute", "Larp (shader heap)", "egui", "\0\0", "é" };
                var patterns = new[] { new Regex("(?<![A-Z0-9_])[A-Z][A-Z0-9]{2,14}_GAME_DIR(?![A-Z0-9_])"), new Regex("[A-Z0-9]{3,25}_GAME_DIR"), new Regex(@"[A-Z][A-Za-z0-9]{1,30} \(shader heap\)") };
                for (int seed = 0; seed < 12; seed++)
                {
                    var rnd = new Random(seed); var made = new StringBuilder();
                    while (made.Length < 90000) made.Append(rnd.Next(4) == 0 ? words[rnd.Next(words.Length)] : new string((char)rnd.Next(256), rnd.Next(1, 40)));
                    var whole = made.ToString(); var bytes = Encoding.Latin1.GetBytes(whole); var read = new ProgramText(() => new MemoryStream(bytes), 0);
                    foreach (var p in patterns) Must(read.All(p).SequenceEqual(p.Matches(whole).Select(m => m.Value)), $"{p}, seed {seed}");
                    Must(read.Count(patterns).SequenceEqual(patterns.Select(p => p.Matches(whole).Count)), "counted, seed " + seed);
                    Must(words.Append("not in it").All(w => read.Has(w) == whole.Contains(w, StringComparison.Ordinal)), "words, seed " + seed);
                }
                // a word at every place around the end of the first piece, and at the very end
                for (int at = 4 * ProgramText.Edge - 20; at < 4 * ProgramText.Edge + 5; at++)
                {
                    var b = new byte[40000]; Encoding.ASCII.GetBytes("LARP_GAME_DIR").CopyTo(b, at); Encoding.ASCII.GetBytes("egui").CopyTo(b, b.Length - 4); var t = new ProgramText(() => new MemoryStream(b), 0);
                    Must(t.Has("LARP_GAME_DIR") && t.Has("egui") && t.All(patterns[0]).Count == 1, "at " + at);
                }
            });
            step("report #75: looking into a big program takes little memory", () =>
            {
                var file = Lab.R("selftest-75.exe");
                try
                {
                    using (var f = File.Create(file)) { f.SetLength(48 << 20); f.Position = 40 << 20; f.Write(Encoding.ASCII.GetBytes("\0--execute\0LARP_GAME_DIR\0Larp (shader heap)\0LARP_RESOLUTION\0")); }
                    long took(Action a) { long b = GC.GetAllocatedBytesForCurrentThread(); a(); return (GC.GetAllocatedBytesForCurrentThread() - b) >> 20; }
                    long heap = took(() => Must(NvHeapSetting.Of(file) == (NvHeapSetting.Kind.Size, "Larp (shader heap)"), "its NVIDIA setting")), names = took(() => Must(BuildMap.SwitchesIn(file, "LARP_").Contains("LARP_RESOLUTION"), "its settings")), prefix = took(() => Must(Hustler.PrefixOf(file) == "LARP_", "its prefix"));
                    Must(heap < 24 && names < 24 && prefix < 24, $"{heap}, {names} and {prefix} MB for a program of 48 MB");
                }
                finally { File.Delete(file); }
            });
        }
    }
}
