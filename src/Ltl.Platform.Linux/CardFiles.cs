// Which of a game's open files are a graphics card's. A game has thousands of files open (its archives and textures), and reading what the
// kernel tells about each of them, every second of a test, took 57 ms at 8000 files. Where a file leads is told for a fraction of that, and
// only the card's own are read. Kept per game: a new number is looked at at once, and all of them again every few seconds, for a number
// that was closed and then given to a card's file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class CardFiles
    {
        [DllImport("libc", SetLastError = true)] static extern nint readlink(string path, byte[] into, nint size);
        const int AllAgainMs = 5000;
        static readonly Dictionary<int, CardFiles> games = new(); static readonly object one = new();
        readonly string of; readonly long started; HashSet<string> known = new(), cards = new(); long allAt = long.MinValue;
        // of: the program's folder in /proc.
        internal CardFiles(string of, long started = 0) { this.of = of; this.started = started; }

        // The kernel's lines about each of a program's open card files, as they are now.
        public static List<string> Lines(int pid)
        {
            CardFiles g; long at = Os.Processes.StartTicks(pid); if (at == 0) return new List<string>();
            lock (one)
            {
                // (another program may have the number of one that is gone)
                if (!games.TryGetValue(pid, out g) || g.started != at) { foreach (var gone in games.Keys.Where(p => !Directory.Exists("/proc/" + p)).ToList()) games.Remove(gone); games[pid] = g = new CardFiles("/proc/" + pid, at); }
            }
            return g.Now(Environment.TickCount64);
        }
        internal List<string> Now(long ms)
        {
            var lines = new List<string>(); string[] files; try { files = Directory.GetFiles(of + "/fdinfo"); } catch (IOException) { return lines; } catch (UnauthorizedAccessException) { return lines; }
            lock (this)
            {
                bool all = allAt == long.MinValue || ms - allAt >= AllAgainMs; if (all) allAt = ms; var link = new byte[256]; var open = new HashSet<string>(files.Length); var now = new HashSet<string>();
                foreach (var f in files)
                {
                    var number = f.Substring(f.LastIndexOf('/') + 1); open.Add(number); if (!(all || !known.Contains(number) ? IsCards(number, link) : cards.Contains(number))) continue;
                    var t = Sys.Text(f); if (t != null && t.Contains("drm-pdev:")) { lines.Add(t); now.Add(number); } else open.Remove(number);   // (closed, or another file by now: looked at anew next time)
                }
                known = open; cards = now; return lines;
            }
        }
        // (by its name alone, as a game in a container of its own may have the devices in another folder. What it is, its lines tell)
        bool IsCards(string number, byte[] link)
        {
            int n = (int)readlink(of + "/fd/" + number, link, link.Length); if (n < 0) return Marshal.GetLastPInvokeError() != 2;   // (2: closed meanwhile. Not told: its lines are read)
            return IsDevice.IsMatch(System.Text.Encoding.UTF8.GetString(link, 0, n));
        }
        static readonly Regex IsDevice = new(@"/(card|renderD|controlD)\d", RegexOptions.CultureInvariant);
    }
}
