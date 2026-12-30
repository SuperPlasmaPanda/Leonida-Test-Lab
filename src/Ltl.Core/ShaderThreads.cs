// How many threads a shader warm-up may use: as many as this PC's processor has and its free memory can hold. Only for warm-ups (the button,
// the line of shader jobs, a test's own preparation, runs named -warm): Play and timed runs keep the build's own numbers.
//   What a thread needs differs by build. Measured on a PC with 12 threads and 32 GB: Suspect without the game about 0.33 GB a thread; Tequila with
//   the game on its loading screen 8.5 GB in all, game and 12 threads, and about 14 GB once it stood in the open world. PerThreadGb lies above what was seen, GameGb is that 14. KeepGb stays free for the PC,
//   GameGb is the game itself, for a build that has to be in its world to make shaders.
//   A build that has a number of its own is only asked for more, never for less: some size it by the memory too.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    public static class ShaderThreads
    {
        internal const double KeepGb = 3, GameGb = 14, PerThreadGb = 0.75, PerThreadGbMany = 1;
        // Beer's makers saw 24 to 28 compiles at once take about 29 GB, and crashes with them on Intel's 13th and 14th generation: they stop at 28, and
        // at 16 on Intel. So do we. Up to Few threads, PerThreadGb was measured.
        internal const int Few = 12, Most = 28, MostIntel = 16;

        // For this PC as it is now. 1 where the memory can't be read or is short.
        public static int Fit(bool withGame, string exe = null) =>
            Os.Pc.Memory(out var used, out var limit, out var free) ? Fit(Environment.ProcessorCount, Math.Min(free, limit - used) / 1024, withGame, (Os.Pc.CpuName() ?? "").Contains("Intel"), withGame ? null : Measured(exe)) : 1;

        // What a warm-up of a program really took: its name, its threads, its most memory in MB, the newest last (shader-memory.txt). The numbers
        // above have to hold for the hungriest build, so most first warm-ups use fewer threads than would fit; the next one of the same program,
        // also of a newer version, uses what the last ones showed. The hungriest of the last three counts.
        const double LeastGb = 0.3; internal const double LongEnough = 180;   // (s: a short one never had all its threads at work)
        static string Kept => Lab.R("shader-memory.txt");
        static double? Measured(string exe) => string.IsNullOrEmpty(exe) ? null : Measured(U.Lines(Kept), Path.GetFileName(exe));
        internal static double? Measured(IEnumerable<string> kept, string program)
        {
            var each = kept.Select(l => l.Split('|')).Where(p => p.Length == 3 && p[0].Equals(program, StringComparison.OrdinalIgnoreCase) && int.TryParse(p[1], out var n) && n > 1 && U.TryD(p[2], out var mb) && mb > 0).Select(p => U.D(p[2]) / 1024 / int.Parse(p[1])).ToList();
            return each.Count == 0 ? null : Math.Max(LeastGb, each.Skip(Math.Max(0, each.Count - 3)).Max());
        }
        // given: what Give said ("LARP_PIPELINE_WORKERS=13, ...").
        public static void Keep(string exe, string given, double mostMb, double seconds)
        {
            var threads = (given ?? "").Split(',').Select(s => int.TryParse(s.Split('=').Last(), out var n) ? n : 0).DefaultIfEmpty(0).Max(); if (threads < 2 || mostMb <= 0 || seconds < LongEnough) return;
            var lines = U.Lines(Kept).ToList(); lines.Add($"{Path.GetFileName(exe)}|{threads}|{mostMb.ToString("0", U.Inv)}"); U.Write(Kept, string.Concat(lines.Skip(Math.Max(0, lines.Count - 100)).Select(l => l + "\r\n")));
        }
        internal static int Fit(int threads, double freeGb, bool withGame, bool intel = false, double? measuredGb = null)
        {
            // (this program was measured here before, without the game: what a thread of it needs is known, and a quarter more is kept for it)
            if (measuredGb is double each && !withGame) return Math.Clamp((int)Math.Floor((freeGb - KeepGb) / (each * 1.25)), 1, Math.Min(threads, intel ? MostIntel : Most));
            double room = freeGb - KeepGb - (withGame ? GameGb : 0); int n = (int)Math.Floor(room / PerThreadGb);
            if (n > Few) n = Math.Max(Few, (int)Math.Floor(room / PerThreadGbMany));
            return Math.Clamp(n, 1, Math.Min(threads, intel ? MostIntel : Most));
        }

        // For a command that takes its threads as `--jobs` (prepare-shaders of VODKA and Tequila): 0 to leave it to the command. By itself it takes 3/4 of
        // the processor's, at most 24, and fewer with an AMD card: that is kept, since the reason isn't the memory.
        public static int Jobs() => Jobs(Environment.ProcessorCount, Fit(withGame: false), Rgp.CardIsAmd());
        internal static int Jobs(int threads, int fit, bool amd) => !amd && fit > Math.Min(24, threads * 3 / 4) ? fit : 0;

        // A build's own settings for it, by the names its program knows, put into the warm-up's environment. One the person or the test set stays.
        // Returns what was set, for the events ("" for nothing).
        public static string Give(string exe, string prefix, IDictionary<string, string> env, bool withGame)
        {
            HashSet<string> knows; try { knows = BuildMap.SwitchesIn(Hustler.Library(exe) ?? exe, prefix); } catch (Exception skipped) { Diagnostics.Skipped(skipped); return ""; }
            var set = Of(knows, prefix, env, Fit(withGame, exe), Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (double)(1 << 30));
            foreach (var (name, value) in set) env[name] = value.ToString();
            return string.Join(", ", set.Select(s => s.Name + "=" + s.Value));
        }
        internal static List<(string Name, int Value)> Of(ICollection<string> knows, string prefix, IDictionary<string, string> env, int fit, int threads, double installedGb)
        {
            var set = new List<(string, int)>(); bool free(string name) => knows.Contains(prefix + name) && !env.ContainsKey(prefix + name);
            // The larp family: PIPELINE_WORKERS in all (its own number: one for each 4 GB in the PC; Windows tells a little less than is in it), of which only a few may work once the game
            // draws (IN_PLAY) or is in its world (IN_WORLD), to keep play smooth. Nobody plays in a warm-up. VODKA 0.7.3 went 2.5x faster without.
            const string All = "PIPELINE_WORKERS", InPlay = "IN_PLAY_WORKERS", InWorld = "IN_WORLD_PIPELINE_WORKERS";
            int own = Math.Clamp((int)Math.Ceiling(installedGb / 4 - 0.1), 1, threads), all = own; bool ours = free(All) && fit > own;
            if (ours) set.Add((prefix + All, all = fit)); else if (env.TryGetValue(prefix + All, out var given) && int.TryParse(given, out int n) && n > 0) all = n;
            if (free(InPlay)) set.Add((prefix + InPlay, all));
            // (left to the build, the number in all is also the most it takes of this one)
            if (free(InWorld) && knows.Contains(prefix + All)) set.Add((prefix + InWorld, ours ? all : Math.Max(1, threads - 2)));
            // Others: one number, half of the processor's threads by itself.
            foreach (var name in new[] { "PC_COMPILE_THREADS", "COMPILE_THREADS", "PRELOAD_THREADS" }) if (free(name) && fit > threads / 2) set.Add((prefix + name, fit));
            return set;
        }
    }
}
