// The programs busy on this PC right now: they spoil a benchmark's numbers.
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Ltl
{
    public static class Busy
    {
        public static List<string> List()
        {
            var busy = new List<string>();
            try
            {
                int me; string mine; using (var cur = Process.GetCurrentProcess()) { me = cur.Id; mine = cur.ProcessName; }
                var before = new Dictionary<int, TimeSpan>();
                foreach (var p in Process.GetProcesses()) using (p) { try { before[p.Id] = p.TotalProcessorTime; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                var sw = Stopwatch.StartNew(); System.Threading.Thread.Sleep(500); double ms = sw.Elapsed.TotalMilliseconds;
                foreach (var p in Process.GetProcesses())
                    using (p)
                    {
                        try
                        {
                            if (p.Id == me || p.Id == 0 || p.ProcessName == mine || !before.TryGetValue(p.Id, out var t0)) continue;
                            double pct = (p.TotalProcessorTime - t0).TotalMilliseconds / ms / Environment.ProcessorCount * 100;
                            if (pct >= 4) busy.Add($"{p.ProcessName}: {pct:0}% of the processor");
                        }
                        catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    }
                // (a program that records the screen takes work from the card and from the CPU, however little it uses at this moment)
                bool any(string name) { var ps = Os.Processes.Named(name); try { return ps.Length > 0; } finally { foreach (var p in ps) p.Dispose(); } }
                foreach (var (program, words) in new[] { ("obs", "OBS"), ("obs64", "OBS"), ("gpu-screen-recorder", "GPU Screen Recorder") })
                    if (any(program)) busy.Add(words + " is open (recording the screen costs fps)");
                if (any("RTSS")) busy.Add("RivaTuner is open (overlays can change frame times)");
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return busy;
        }
    }
}
