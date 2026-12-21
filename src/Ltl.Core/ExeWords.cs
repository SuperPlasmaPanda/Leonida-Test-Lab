using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Ltl
{
    public static class ExeWords
    {
        // Whether a build's program mentions a word (an option, a variable). Answers are kept in Results\Internal\exe-words.txt
        // (path|time|word=0/1), so a start reads no program; a program not yet asked about is read once for all its words.
        static Dictionary<string, bool> exeHas; static readonly object exeLock = new object(); static string exeBytesKey; static byte[] exeBytes;
        // On the window's thread a word not known yet is "no" for now: the program (up to a few hundred MB) is read on a worker
        // for every word asked meanwhile, and Known redraws what asked. wait: read now (starting a game needs the real answer).
        public static Action Known; static readonly Dictionary<string, HashSet<string>> exeAsk = new Dictionary<string, HashSet<string>>();
        public static bool Has(string exe, string word, bool wait = false)
        {
            try
            {
                lock (exeLock)
                {
                    if (exeHas == null)
                    {
                        exeHas = new Dictionary<string, bool>();
                        try { foreach (var l in File.ReadAllLines(Lab.R("exe-words.txt"))) { int e = l.LastIndexOf('='); if (e > 0) exeHas[l.Substring(0, e)] = l.EndsWith("1"); } } catch { }
                    }
                    var stamp = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks; var key = stamp + "|" + word; if (exeHas.TryGetValue(key, out var known)) return known;
                    if (!wait && LabScreen.Now.OnItsThread)
                    {
                        bool first = !exeAsk.TryGetValue(exe, out var words); if (first) exeAsk[exe] = words = new HashSet<string>(); words.Add(word);
                        if (first) System.Threading.Tasks.Task.Run(() =>
                        {
                            System.Threading.Thread.Sleep(50);   // (the words the same redraw asks for, read in one go)
                            HashSet<string> all; lock (exeLock) { all = exeAsk[exe]; exeAsk.Remove(exe); }
                            foreach (var x in all) try { Has(exe, x, true); } catch { }
                            LabScreen.Now.Later(() => Known?.Invoke());
                        });
                        return false;
                    }
                    if (exeBytesKey != stamp) { exeBytes = File.ReadAllBytes(exe); exeBytesKey = stamp; }
                    var data = exeBytes; var w = Encoding.ASCII.GetBytes(word); bool found = false;
                    for (int i = 0; i <= data.Length - w.Length && !found; i++) { if (data[i] != w[0]) continue; int j = 1; while (j < w.Length && data[i + j] == w[j]) j++; found = j == w.Length; }
                    exeHas[key] = found; try { File.AppendAllText(Lab.R("exe-words.txt"), key + "=" + (found ? "1" : "0") + "\r\n"); } catch { }
                    return found;
                }
            }
            catch { return false; }
        }
    }
}
