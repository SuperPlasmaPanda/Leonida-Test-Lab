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
        static Dictionary<string, bool> exeHas; static readonly object exeLock = new object(), readLock = new object(); static string exeBytesKey; static byte[] exeBytes;
        // (the program read last, up to a few hundred MB, is let go half a minute after its last word: it was kept for as long as the Lab was open)
        static readonly System.Threading.Timer letGo = new System.Threading.Timer(_ => { lock (readLock) { exeBytes = null; exeBytesKey = null; } });
        // On the window's thread a word not known yet is "no" for now: the program (up to a few hundred MB) is read on a worker
        // for every word asked meanwhile, and Known redraws what asked. wait: read now (starting a game needs the real answer).
        public static Action Known; static readonly Dictionary<string, HashSet<string>> exeAsk = new Dictionary<string, HashSet<string>>();
        // Whether it has a setting of exactly this name: LARP_RR, and not only LARP_RR_RAW, which holds the shorter name too.
        const string Whole = "name:";
        public static bool Names(string exe, string name, bool wait = false) => Has(exe, Whole + name, wait);
        // (names lie end to end in a program, so a letter after one says nothing; an underscore after it is a longer name)
        internal static bool HasName(ReadOnlySpan<byte> program, string name)
        {
            var word = Encoding.ASCII.GetBytes(name);
            for (int at; (at = program.IndexOf(word)) >= 0;) { program = program.Slice(at + word.Length); if (program.Length == 0 || program[0] != (byte)'_') return true; }
            return false;
        }
        public static bool Has(string exe, string word, bool wait = false)
        {
            try
            {
                exe = Hustler.Library(exe) ?? exe;   // (all of such a build's own code is in the library beside its program)
                lock (exeLock)
                {
                    if (exeHas == null)
                    {
                        exeHas = new Dictionary<string, bool>();
                        try { foreach (var l in File.ReadAllLines(Lab.R("exe-words.txt"))) { int e = l.LastIndexOf('='); if (e > 0) exeHas[l.Substring(0, e)] = l.EndsWith("1"); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    }
                    var stamp = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks; var key = stamp + "|" + word; if (exeHas.TryGetValue(key, out var known)) return known;
                    if (!wait && LabScreen.Now.OnItsThread)
                    {
                        bool first = !exeAsk.TryGetValue(exe, out var words); if (first) exeAsk[exe] = words = new HashSet<string>(); words.Add(word);
                        if (first) System.Threading.Tasks.Task.Run(() =>
                        {
                            System.Threading.Thread.Sleep(50);   // (the words the same redraw asks for, read in one go)
                            HashSet<string> all; lock (exeLock) { all = exeAsk[exe]; exeAsk.Remove(exe); }
                            bool any = false; foreach (var x in all) try { Has(exe, x, true); any = true; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                            if (any) LabScreen.Now.Later(() => Known?.Invoke());   // (a program that can't be read has no answer: drawn anew, the window would only ask again)
                        });
                        return false;
                    }
                }
                // (the program is read and searched with exeLock free: the window asks for known answers meanwhile, and waited for every search)
                lock (readLock)
                {
                    var stamp = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks; var key = stamp + "|" + word;
                    lock (exeLock) if (exeHas.TryGetValue(key, out var known)) return known;   // (found while this one waited)
                    if (exeBytesKey != stamp) { exeBytes = File.ReadAllBytes(exe); exeBytesKey = stamp; }
                    letGo.Change(30000, System.Threading.Timeout.Infinite);
                    bool found = word.StartsWith(Whole) ? HasName(exeBytes, word.Substring(Whole.Length)) : exeBytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(word)) >= 0;
                    lock (exeLock) { exeHas[key] = found; try { File.AppendAllText(Lab.R("exe-words.txt"), key + "=" + (found ? "1" : "0") + "\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                    return found;
                }
            }
            catch { return false; }
        }
    }
}
