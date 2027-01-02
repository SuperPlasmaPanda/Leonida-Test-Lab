// The builds a person hid on the Play page: each stays hidden, by its own name, until "Show hidden builds" brings it back. A new
// version has a name of its own, so it shows. Kept in Results\Internal\hidden-builds.txt, one line a build: its name, the other
// names its card stood for, and the results that went to the archived ones with it ("X|setup"), all parted by tabs.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    public sealed class HiddenBuild
    {
        public string Build; public List<string> Names, Results;

        static bool IsResult(string field) => field.StartsWith("X|") || field.StartsWith("S|");
        // (as the BUILD menu and the cards take two folders for one build, but without the names the person gave)
        static string Own(string name) => string.Join(" ", U.Pretty(name, false)).Trim();
        static List<HiddenBuild> Read(IEnumerable<string> lines) => lines.Select(l => l.Split('\t').Where(f => f != "").ToList()).Where(f => f.Count > 0 && !IsResult(f[0]))
            .Select(f => new HiddenBuild { Build = f[0], Names = f.Where(x => !IsResult(x)).ToList(), Results = f.Where(IsResult).ToList() }).ToList();
        static void Keep(IEnumerable<HiddenBuild> all) => U.Write(Lab.R("hidden-builds.txt"), string.Concat(all.Select(h => string.Join("\t", h.Names.Concat(h.Results)) + "\r\n")));

        public static List<HiddenBuild> All() => Read(U.Lines(Lab.R("hidden-builds.txt")));
        public static bool Has(List<HiddenBuild> all, string name) => all.Count > 0 && !string.IsNullOrEmpty(name) && all.Any(h => h.Names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase) || string.Equals(Own(n), Own(name), StringComparison.OrdinalIgnoreCase)));

        // Hides a build, and its setups with it (their results stay on the disk, with the archived). Kept with it are only those not
        // archived already, so bringing it back brings back no result the person archived on its own.
        public static void Hide(string build, IEnumerable<string> alsoCalled, IEnumerable<Tuple<string, string>> setups) => Data.Alone("archived.txt", () =>
        {
            var archived = Data.ArchivedKept(); var all = All(); var was = all.FirstOrDefault(h => h.Build == build);
            var results = setups.SelectMany(s => Data.RunsOf(s.Item2).Select(k => s.Item1 + "|" + k)).Distinct().Where(k => !archived.Contains(k)).ToList();
            var now = new HiddenBuild { Build = build, Names = new[] { build }.Concat(was?.Names ?? new List<string>()).Concat(alsoCalled).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList(), Results = (was?.Results ?? new List<string>()).Concat(results).Distinct().ToList() };
            Keep(all.Where(h => h != was).Append(now));
            if (results.Count > 0) Data.KeepArchived(archived.Concat(results));
        });
        // The build has another name now: it stays hidden, or shown.
        internal static void Renamed(string from, string to) { var all = All(); foreach (var h in all.Where(h => h.Names.Contains(from, StringComparer.OrdinalIgnoreCase))) h.Names.Add(to); if (all.Any(h => h.Names.Contains(to))) Keep(all); }
        // Several builds at once, two of which may have swapped names.
        internal static void Carry(Func<string, string> now)
        {
            var all = All(); bool other = false; foreach (var h in all) { var to = h.Names.Select(now).Distinct().ToList(); other |= !to.SequenceEqual(h.Names); h.Names = to; } if (other) Keep(all);
        }
        // By any of its names, as a build that is added again has it.
        public static void Back(string name) { foreach (var h in All().Where(h => h.Names.Append(h.Build).Contains(name)).ToList()) Show(h.Build); }
        public static void Show(string build) => Data.Alone("archived.txt", () =>
        {
            var all = All(); var back = all.Where(h => h.Build == build).ToList(); if (back.Count == 0) return;
            var results = new HashSet<string>(back.SelectMany(h => h.Results)); if (results.Count > 0) Data.KeepArchived(Data.ArchivedKept().Where(k => !results.Contains(k)));
            Keep(all.Except(back));
        });
    }
}
