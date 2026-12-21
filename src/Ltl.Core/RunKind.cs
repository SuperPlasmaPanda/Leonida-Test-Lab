// What makes two runs like for like: the same work measured (the Measurement key: trigger, timed seconds, route and
// input), the same console mode, the same frame timer and the same capture tools. One reading for the guard and
// ab_summary, so a run of 30 timed seconds is never set against one of 60, nor Series X against Series S.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    public sealed class RunKind
    {
        public string Label, Work, Console, Method, Tools;

        // From the run's saved result (run.json, read once by the caller when it has it); older runs without one: from
        // their switches file, with the timer and tools the caller knows.
        public static RunKind Of(string label, object report, string method = null, string tools = null)
        {
            if (Json.S(report, "result_schema") == "1")
                return new RunKind
                {
                    Label = label, Work = Json.S(Json.At(report, "measurement"), "key"), Console = Json.S(report, "console") ?? "Series X",
                    Method = Json.S(report, "method") ?? "", Tools = Json.S(report, "tool_set") ?? ""
                };
            return new RunKind
            {
                Label = label, Work = Measurement.ForRun(label),
                Console = Data.Info(label).Mode == "S" ? "Series S" : "Series X", Method = method ?? "", Tools = tools ?? RunTools.Of(label)
            };
        }

        // null: not known (the work was not recorded), so it matches nothing.
        public string Key => string.IsNullOrEmpty(Work) ? null : string.Join("|", Work.ToUpperInvariant(), Console, Method, Tools);

        // Why these runs are not like for like, or null when they are.
        public static string Differ(IEnumerable<RunKind> kinds)
        {
            var k = kinds.ToList(); if (k.Count == 0) return null;
            if (k.Any(x => string.IsNullOrEmpty(x.Work))) return "the measured work of " + string.Join(", ", k.Where(x => string.IsNullOrEmpty(x.Work)).Select(x => x.Label).Take(4)) + " is not recorded";
            if (k.Select(x => RunTools.OnLinux(x.Tools)).Distinct().Count() > 1) return "some runs were made on Linux and some on Windows";
            if (k.Select(x => x.Tools).Distinct().Count() > 1) return "the runs used different capture tools";
            if (k.Select(x => x.Console).Distinct().Count() > 1) return "the runs used different console modes";
            if (k.Select(x => x.Method).Distinct().Count() > 1) return "the runs were timed differently (frame timer)";
            if (k.Select(x => x.Work).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) return "the runs measured different work (route, timing or input differ)";
            return null;
        }
    }
}
