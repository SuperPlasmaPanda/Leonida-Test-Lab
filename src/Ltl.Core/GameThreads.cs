// How busy each of the game's threads was, second by second, while a run was timed. Both systems collect it here and get the
// same two files: <run>-threads.csv (each thread) and <run>-threads-by-second.csv (the twelve busiest).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    sealed class GameThreads
    {
        sealed class One { public int Id; public string Name = ""; public double Sum, Max; public int Seen; public List<double> BySecond = new List<double>(); }
        readonly Dictionary<int, One> all = new Dictionary<int, One>();

        // One second of one thread: its share of one CPU core. (second: from 0; those it wasn't there for stay empty)
        public void Add(int second, int id, string name, double pct)
        {
            if (!all.TryGetValue(id, out var t)) all[id] = t = new One { Id = id };
            if (!string.IsNullOrEmpty(name)) t.Name = name;
            while (t.BySecond.Count < second) t.BySecond.Add(double.NaN);
            t.BySecond.Add(Math.Round(pct, 1)); t.Sum += pct; t.Max = Math.Max(t.Max, pct); t.Seen++;
        }

        public void Save(string stem)
        {
            var busiest = all.Values.OrderByDescending(t => t.Sum / t.Seen).ToList();
            File.WriteAllLines(stem + "-threads.csv", new[] { "thread_id,name,average_pct_of_one_core,highest_pct,seconds_seen" }
                .Concat(busiest.Select(t => FormattableString.Invariant($"{t.Id},{Quoted(t.Name)},{t.Sum / t.Seen:0.0},{t.Max:0.0},{t.Seen}"))));
            var top = busiest.Take(12).ToList();
            var rows = new List<string> { "second," + string.Join(",", top.Select(t => Quoted(t.Name != "" ? t.Name + " (" + t.Id + ")" : "thread " + t.Id))) };
            for (int i = 0; i < top.Select(t => t.BySecond.Count).DefaultIfEmpty(0).Max(); i++)
                rows.Add((i + 1) + "," + string.Join(",", top.Select(t => i < t.BySecond.Count && !double.IsNaN(t.BySecond[i]) ? t.BySecond[i].ToString(U.Inv) : "")));
            File.WriteAllLines(stem + "-threads-by-second.csv", rows);
        }

        static string Quoted(string s) => "\"" + s.Replace("\"", "'") + "\"";
    }
}
