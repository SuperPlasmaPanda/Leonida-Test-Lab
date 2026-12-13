using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    // Reads Windows' own recording (.etl) of a running game as plain lists: which of the game's threads waited for which,
    // which other programs took a core from the game, and which files the game read. The recording is Windows' own, so
    // this is the same for every build. The text comes from the Windows Performance Toolkit's xperf (its "dumper").
    static class EtlRead
    {
        static string Proc(string field, out int pid) { var m = Regex.Match(field.Trim(), @"^(.*?)\s*\(\s*(\d+)\)$"); pid = m.Success ? int.Parse(m.Groups[2].Value) : -1; return m.Success ? m.Groups[1].Value : field.Trim(); }

        // The lists, from the dumper's lines. game: the game's program name (as "larp.exe"). Lines of the result:
        //   seconds,<length looked at>
        //   thread,<id>,<name>,<running ms>,<waiting ms>,<ready but not running ms>
        //   wait,<thread id>,<thread name>,<woken by>,<ms waited in all>,<times>
        //   timer,<thread id>,<thread name>,<times woken by a timer>,<ms waited in all>,<median wait ms>
        //   stolen,<program that took the core>,<times>,<ms the game's thread then stood still>
        //   file,<file>,<reads>,<MB>,<slowest read ms>,<all reads ms>
        public static List<string> Parse(IEnumerable<string> lines, string game)
        {
            var names = new Dictionary<int, string>(); var waker = new Dictionary<int, string>(); var steal = new Dictionary<int, string>(); var inAt = new Dictionary<int, long>();
            var run = new Dictionary<int, double>(); var wait = new Dictionary<int, double>(); var ready = new Dictionary<int, double>();
            var waits = new Dictionary<string, double[]>(); var timed = new Dictionary<int, List<double>>(); var stolen = new Dictionary<string, double[]>(); var files = new Dictionary<string, double[]>(); long first = -1, last = 0;
            Func<string, bool> isGame = p => p.Equals(game, StringComparison.OrdinalIgnoreCase);
            foreach (var raw in lines)
            {
                var line = raw.TrimStart(); if (line.Length < 12) continue; char k = line[0]; if (k != 'C' && k != 'R' && k != 'T' && k != 'D') continue;
                var f = line.Split(','); if (f.Length < 5 || !long.TryParse(f[1].Trim(), out var ts)) continue; if (first < 0) first = ts; last = ts;
                string kind = f[0];
                if (kind == "ThreadName") { if (isGame(Proc(f[2], out _)) && int.TryParse(f[3].Trim(), out var t)) names[t] = f[4].Trim().Trim('"'); }
                else if (kind == "ReadyThread" && f.Length >= 6)
                {
                    if (!isGame(Proc(f[4], out _)) || !int.TryParse(f[5].Trim(), out var t)) continue; string by = Proc(f[2], out _);
                    waker[t] = isGame(by) ? "t" + f[3].Trim() : by;
                }
                else if (kind == "CSwitch" && f.Length >= 14)
                {
                    string np = Proc(f[2], out _), op = Proc(f[8], out _); int.TryParse(f[3].Trim(), out var nt); int.TryParse(f[9].Trim(), out var ot); double since = U.D(f[6].Trim()), rdy = U.D(f[7].Trim());
                    if (isGame(op))
                    {
                        if (inAt.TryGetValue(ot, out var at)) { run[ot] = (run.TryGetValue(ot, out var rv) ? rv : 0) + (ts - at); inAt.Remove(ot); }
                        // (not "Waiting": the thread still had work and was pushed off its core)
                        if (f[12].Trim() != "Waiting" && !isGame(np) && np != "Idle") steal[ot] = np;
                    }
                    if (isGame(np))
                    {
                        inAt[nt] = ts; ready[nt] = (ready.TryGetValue(nt, out var ry) ? ry : 0) + rdy;
                        if (steal.TryGetValue(nt, out var thief)) { if (!stolen.TryGetValue(thief, out var sv)) stolen[thief] = sv = new double[2]; sv[0]++; sv[1] += since; steal.Remove(nt); }
                        else if (waker.TryGetValue(nt, out var by))
                        {
                            double blocked = Math.Max(0, since - rdy); wait[nt] = (wait.TryGetValue(nt, out var wv) ? wv : 0) + blocked;
                            string key = nt + "|" + by; if (!waits.TryGetValue(key, out var w)) waits[key] = w = new double[2]; w[0] += blocked; w[1]++;
                            // (woken by Windows itself: a timer ran out, or a device; a thread that waits for a signal and is woken by its time limit missed the signal)
                            if (by == "Idle" || by == "System") { if (!timed.TryGetValue(nt, out var tl)) timed[nt] = tl = new List<double>(); tl.Add(blocked); }
                        }
                        waker.Remove(nt);
                    }
                }
                else if (kind == "DiskRead" && f.Length >= 16)
                {
                    if (!isGame(Proc(f[2], out _))) continue; int q = line.LastIndexOf(", \""); if (q < 0) continue; string file = line.Substring(q + 3).TrimEnd().TrimEnd('"');
                    double size = 0; try { size = Convert.ToInt64(f[7].Trim().Replace("0x", ""), 16); } catch { } double el = U.D(f[8].Trim());
                    if (!files.TryGetValue(file, out var fv)) files[file] = fv = new double[4]; fv[0]++; fv[1] += size; fv[2] = Math.Max(fv[2], el); fv[3] += el;
                }
            }
            var res = new List<string> { "seconds," + ((last - Math.Max(0, first)) / 1e6).ToString("0.00", U.Inv) };
            Func<int, string> nm = t => names.TryGetValue(t, out var n) && n != "" ? n : "thread " + t; Func<double, string> ms = us => (us / 1000).ToString("0.0", U.Inv);
            foreach (var t in run.OrderByDescending(x => x.Value).Take(40)) res.Add($"thread,{t.Key},{nm(t.Key).Replace(',', ' ')},{ms(t.Value)},{ms(wait.TryGetValue(t.Key, out var w) ? w : 0)},{ms(ready.TryGetValue(t.Key, out var r) ? r : 0)}");
            foreach (var w in waits.OrderByDescending(x => x.Value[0]).Take(60)) { var p = w.Key.Split('|'); int t = int.Parse(p[0]); string by = p[1].StartsWith("t") && int.TryParse(p[1].Substring(1), out var bt) ? nm(bt) : p[1] == "Idle" || p[1] == "System" ? "a timer or a device (Windows)" : p[1]; res.Add($"wait,{t},{nm(t).Replace(',', ' ')},{by.Replace(',', ' ')},{ms(w.Value[0])},{w.Value[1]:0}"); }
            foreach (var t in timed.OrderByDescending(x => x.Value.Count).Take(20)) { var o = t.Value.OrderBy(x => x).ToList(); res.Add($"timer,{t.Key},{nm(t.Key).Replace(',', ' ')},{o.Count},{ms(o.Sum())},{ms(o[o.Count / 2])}"); }
            foreach (var s in stolen.OrderByDescending(x => x.Value[1]).Take(20)) res.Add($"stolen,{s.Key.Replace(',', ' ')},{s.Value[0]:0},{ms(s.Value[1])}");
            foreach (var d in files.OrderByDescending(x => x.Value[3]).Take(40)) res.Add($"file,{d.Key.Replace(',', ' ')},{d.Value[0]:0},{(d.Value[1] / 1048576).ToString("0.00", U.Inv)},{ms(d.Value[2])},{ms(d.Value[3])}");
            return res;
        }

        // Runs the dumper over three seconds of the recording and writes the lists. False when it could not.
        public static bool Write(string xperf, string etl, string game, string outFile)
        {
            try
            {
                var psi = new ProcessStartInfo(xperf, $"-i \"{etl}\" -a dumper -range 2000000 5000000") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                using (var p = Process.Start(psi))
                {
                    var killer = new System.Threading.Timer(_ => { try { p.Kill(); } catch { } }, null, 300000, System.Threading.Timeout.Infinite);
                    var res = Parse(ReadLines(p.StandardOutput), game); killer.Dispose(); try { p.WaitForExit(5000); } catch { }
                    if (res.Count < 2) return false; File.WriteAllLines(outFile, res); return true;
                }
            }
            catch { return false; }
        }
        static IEnumerable<string> ReadLines(StreamReader r) { string l; while ((l = r.ReadLine()) != null) yield return l; }
    }
}
