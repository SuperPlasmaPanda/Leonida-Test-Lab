using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace Ltl
{
    internal static class BaselineWatch
    {
        internal static string Setup => Lab.Get("WatchBaseline", "");
        internal static string LastFinding => U.Read(Lab.R("baseline-watch.txt")).Trim();

        static Dictionary<string, string> Settings(object run)
        {
            var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IEnumerable<object> Lines(string key) => Json.At(run, key) as IEnumerable<object> ?? Enumerable.Empty<object>();
            foreach (var item in Lines("launcher_settings").Concat(Lines("extra_settings")))
            {
                var line = Convert.ToString(item, U.Inv);
                if (string.IsNullOrEmpty(line) || !QueueCheck.GameSetting(line)) continue;
                var key = QueueCheck.Key(line);
                if (key.EndsWith("_INPUT_SCRIPT", StringComparison.OrdinalIgnoreCase)) continue;
                settings[key] = QueueCheck.Value(line);
            }
            if (RulesHere.PrintOf(run) is { Length: > 0 } rules) settings["the Lab's rules for this build"] = rules;
            return settings;
        }

        internal static string Check(string baseline, string candidate, string latest = null, IEnumerable<object> source = null)
        {
            if (string.IsNullOrWhiteSpace(baseline)) return "Choose a baseline setup from the benchmark leaderboard.";
            if (candidate == baseline) return "This setup is the baseline.";
            var runs = (source ?? Report.AllRuns()).Where(r => SavedResult.FromReport(r).Counted &&
                !(Json.S(r, "tool_set") ?? "").Contains(RunTools.GenFrames) &&
                U.D(Json.S(Json.At(r, "frames"), "fps_median")) > 0).ToList();

            List<object> ForSetup(string setup) => runs.Where(r => Data.GroupKey(Json.S(r, "label") ?? "") == setup)
                .GroupBy(r => Json.S(r, "label")).Select(g => g.Last()).ToList();

            var allA = ForSetup(baseline);
            var allB = ForSetup(candidate);
            var recent = latest == null ? allB.LastOrDefault() : allB.LastOrDefault(r => Json.S(r, "label") == latest);
            var key = Json.S(Json.At(recent, "measurement"), "key");
            if (string.IsNullOrEmpty(key)) return "A measured candidate run with a recorded workload is required.";
            bool Matches(object r) => Json.S(Json.At(r, "measurement"), "key") == key &&
                new[] { "console", "method", "tool_set" }.All(k => Json.S(r, k) == Json.S(recent, k));
            var a = allA.Where(Matches).ToList();
            var b = allB.Where(Matches).ToList();
            var own = Settings(recent);
            List<string> Differences(object run)
            {
                var other = Settings(run);
                return own.Keys.Union(other.Keys, StringComparer.OrdinalIgnoreCase)
                    .Where(k => !own.TryGetValue(k, out var x) || !other.TryGetValue(k, out var y) || x != y)
                    .OrderBy(k => k).ToList();
            }
            if (a.Count == 0) return "No baseline runs match the candidate workload, console, timer and capture tools.";
            var differences = a.Concat(b).SelectMany(Differences).Distinct().OrderBy(x => x).ToList();
            a = a.Where(r => Differences(r).Count == 0).ToList();
            b = b.Where(r => Differences(r).Count == 0).ToList();
            double[] Fps(IEnumerable<object> rows) => rows.Select(r => U.D(Json.S(Json.At(r, "frames"), "fps_median"))).ToArray();
            var aa = Fps(a);
            var bb = Fps(b);
            var verdict = RunQuality.Verdict(aa, bb, out bool conclusive);
            var prefix = conclusive && bb.Average() < aa.Average() ? "Regression detected. " : "";
            return $"{prefix}{baseline} vs {candidate} ({aa.Length} baseline and {bb.Length} candidate runs). {verdict}" +
                (differences.Count == 0 ? "" : " Excluded runs with different settings " + string.Join(", ", differences) + ".");
        }

        internal static void OnFinished(RunFacts facts)
        {
            var setup = Data.GroupKey(facts.Label);
            var baseline = Setup;
            if (baseline == "" || setup == baseline || facts.Rejection != null || facts.SummaryRow == null ||
                File.Exists(FrameGen.Marker(facts.Label)) || facts.Label.EndsWith("-warm")) return;
            var finding = Check(baseline, setup, facts.Label);
            var previous = LastFinding;
            RunExport.WriteIndex(Lab.R("baseline-watch.txt"), finding);
            if (finding.StartsWith("Regression detected.") && finding != previous) Runner.Event(finding);
        }
    }
}
