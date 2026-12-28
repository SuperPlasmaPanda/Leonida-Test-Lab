// Windows' graphics counters: how busy each engine of each card is for each program, and the memory it holds. A kind of
// counter is asked for once and gives every program's and every engine's at one moment. (Asked for one by one, Windows makes
// that whole list anew for each: a game with 20 engines on a PC with hundreds of them cost 20 of these a second.)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Ltl
{
    // How busy the engines were between two readings.
    public sealed class GpuEngines
    {
        Dictionary<string, CounterSample> before = new Dictionary<string, CounterSample>();
        // The engines `mine` picks, each with its share of the time since the reading before in % (0 at its first).
        public List<KeyValuePair<string, double>> Read(Func<string, bool> mine) => Since(GpuCounters.Samples("GPU Engine", "Utilization Percentage", mine));
        // (an engine that is gone is forgotten, one that comes back counts from then; a reading that failed is none)
        internal List<KeyValuePair<string, double>> Since(Dictionary<string, CounterSample> now)
        {
            if (now == null) return new List<KeyValuePair<string, double>>();
            var l = now.Select(k => new KeyValuePair<string, double>(k.Key, before.TryGetValue(k.Key, out var b) ? CounterSample.Calculate(b, k.Value) : 0)).ToList();
            before = now; return l;
        }
    }

    // Windows' other counters, each kind asked for once a reading (Again) and all its numbers taken from that one answer. Asked for one
    // by one, Windows makes the whole kind anew for each: a reading of the PC was 40 of those a second, and is 5.
    sealed class KindsOfCounters
    {
        const string Only = "systemdiagnosticsperfcounterlibsingleinstance";   // (the name .NET gives the one instance of a kind that has none)
        readonly Dictionary<string, InstanceDataCollectionCollection> now = new Dictionary<string, InstanceDataCollectionCollection>();
        readonly Dictionary<string, CounterSample> before = new Dictionary<string, CounterSample>();
        public void Again() => now.Clear();
        InstanceDataCollection Of(string kind, string counter)
        {
            if (!now.TryGetValue(kind, out var all)) { try { all = new PerformanceCounterCategory(kind).ReadCategory(); } catch { all = null; } now[kind] = all; }   // (no such kind on this Windows, or no answer this time)
            return all?[counter];
        }
        // The instances of a kind (the logical CPUs: "0,11" after "0,2").
        public List<string> Instances(string kind, string counter) => (Of(kind, counter)?.Values.Cast<InstanceData>() ?? Enumerable.Empty<InstanceData>()).Select(d => d.InstanceName)
            .OrderBy(n => string.Join(",", n.Split(',').Select(x => x.PadLeft(6, '0'))), StringComparer.Ordinal).ToList();
        // A counter's value; one that is a rate counts from the reading before. null: Windows does not tell it.
        public double? Value(string kind, string counter, string instance = Only)
        {
            var one = Of(kind, counter)?[instance]; if (one == null) return null;
            var key = kind + "|" + counter + "|" + instance; bool had = before.TryGetValue(key, out var was); before[key] = one.Sample;
            return had ? CounterSample.Calculate(was, one.Sample) : CounterSample.Calculate(one.Sample);
        }
    }

    static class GpuCounters
    {
        // One counter of a category for the instances `mine` picks, as they are now; null: Windows did not tell.
        internal static Dictionary<string, CounterSample> Samples(string category, string counter, Func<string, bool> mine) => All(category, mine, counter)?[0];
        // Bytes, by instance.
        public static Dictionary<string, long> Bytes(string category, string counter, Func<string, bool> mine) => Samples(category, counter, mine)?.ToDictionary(k => k.Key, k => k.Value.RawValue) ?? new Dictionary<string, long>();
        // The memory of the cards the programs `mine` picks hold: the card's own (Dedicated) and the PC's (Shared).
        public static Dictionary<string, (long Dedicated, long Shared)> Memory(Func<string, bool> mine)
        {
            var a = All("GPU Process Memory", mine, "Dedicated Usage", "Shared Usage");
            if (a == null) return new Dictionary<string, (long, long)>();
            return a[0].Keys.Union(a[1].Keys).ToDictionary(k => k, k => (a[0].TryGetValue(k, out var d) ? d.RawValue : 0, a[1].TryGetValue(k, out var s) ? s.RawValue : 0));
        }
        static Dictionary<string, CounterSample>[] All(string category, Func<string, bool> mine, params string[] counters)
        {
            var o = counters.Select(c => new Dictionary<string, CounterSample>()).ToArray();
            try
            {
                var read = new PerformanceCounterCategory(category).ReadCategory();
                for (int i = 0; i < counters.Length; i++)
                    if (read[counters[i]] is InstanceDataCollection one)
                        foreach (InstanceData d in one.Values) if (mine(d.InstanceName)) o[i][d.InstanceName] = d.Sample;
            }
            catch { return null; }   // (no such category on this Windows, or no answer this time)
            return o;
        }
    }
}
