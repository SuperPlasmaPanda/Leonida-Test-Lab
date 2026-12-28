// Which of the self-check's checks to run: all, or only those with every given word in their name
// (`ltl selftest <words>`, `--selftest <words>`). For work on one part; before a merge all of them run.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    sealed class ChecksAsked
    {
        readonly string[] words;
        readonly List<(string Name, long Ms)> took = new List<(string, long)>();
        internal ChecksAsked(IEnumerable<string> asked) { words = asked.SelectMany(a => a.Split(' ')).Where(w => w != "").ToArray(); }

        internal bool Some => words.Length > 0;
        internal bool Wants(string name) => words.All(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
        internal void Took(string name, long ms) => took.Add((name, ms));

        // The five slowest, when every check ran: what to make faster next.
        internal IEnumerable<string> Slowest() => Some ? new string[0] : took.OrderByDescending(t => t.Ms).Take(5).Select(t => $"slow  {t.Ms / 1000.0:0.0} s  {t.Name}");
        // The last line when only some ran: never "ALL OK", so that nobody takes it for the whole self-check. null: all ran.
        internal string End(int good, int bad) => !Some ? null : good + bad == 0 ? "NOTHING CHECKED: no check has these words in its name: " + string.Join(" ", words)
            : (bad == 0 ? $"{good} ok" : $"{bad} FAILED, {good} ok") + " (only the checks with these words in their name: " + string.Join(" ", words) + ")";
    }
}
