// How many threads a shader warm-up may use: as many as this PC's processor has and its free memory can hold. Only for warm-ups (the button,
// the line of shader jobs, a test's own preparation, runs named -warm): Play and timed runs keep the build's own numbers.
//   What a thread needs differs by build. Measured on a PC with 12 threads and 32 GB: Suspect without the game about 0.33 GB a thread; Tequila with
//   the game on its loading screen 8.5 GB in all, game and 12 threads, and about 14 GB once it stood in the open world. PerThreadGb lies above what was seen, GameGb is that 14. KeepGb stays free for the PC,
//   GameGb is the game itself, for a build that has to be in its world to make shaders.
//   A build that has a number of its own is only asked for more, never for less: some size it by the memory too.
using System;
using System.Collections.Generic;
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
        public static int Fit(bool withGame) =>
            Os.Pc.Memory(out var used, out var limit, out var free) ? Fit(Environment.ProcessorCount, Math.Min(free, limit - used) / 1024, withGame, (Os.Pc.CpuName() ?? "").Contains("Intel")) : 1;
        internal static int Fit(int threads, double freeGb, bool withGame, bool intel = false)
        {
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
            var set = Of(knows, prefix, env, Fit(withGame), Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (double)(1 << 30));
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
