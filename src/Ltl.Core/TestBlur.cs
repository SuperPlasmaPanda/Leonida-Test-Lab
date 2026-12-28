// Motion blur in tests: off in every one, whatever the build (Max's rule; until 3.2 no test said so, and the game's own default is on).
// Written into the test's own copy of the save (settings.ini, INI= lines), and under the build's own name for it where it has one
// (TestEnv.NoBlur). A test that names a value itself keeps it. What the run really had is read from the game (Seen) and stands in
// run.json as "motion_blur". A result with no blur is never averaged, ranked or compared with one that had it or doesn't say:
// those are of an older version of the test (SpinKind, Measurement.Key, the board's "timing").
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class TestBlur
    {
        internal const string Line = "MOTION_BLUR=off";   // (how the settings check is told of the one in the save's settings.ini)
        static readonly Regex Key = new Regex(SettingName.Blur, RegexOptions.IgnoreCase);
        internal static bool Is(string setting) => Key.IsMatch(setting);
        static string Word(string v) => Regex.IsMatch(v.Trim().Trim('"'), "^(0|off|false|no)$", RegexOptions.IgnoreCase) ? "off" : "on";

        // What these lines ask for: "off", "on", or null when none names it.
        internal static string Asked(IEnumerable<string> lines)
        {
            string asked = null;
            foreach (var kv in lines.Select(l => l.Split(new[] { '=' }, 2)).Where(kv => kv.Length == 2 && kv[1].Trim() != ""))
                if (kv[0].Trim() == "INI") { foreach (var o in kv[1].Split(';').Select(o => o.Split(new[] { '=' }, 2)).Where(o => o.Length == 2 && Is(o[0].Trim()))) asked = Word(o[1]); }
                else if (Is(kv[0].Trim())) asked = Word(kv[1]);
            return asked;
        }

        // The options for the settings file of a test's own save copy: its INI= line, with blur off before it unless the test names it. "": none.
        internal static string Options(IReadOnlyCollection<string> lines) =>
            string.Join("; ", new[] { Asked(lines) == null ? "motion_blur = off" : "", U.Key(lines, "INI") ?? "" }.Where(o => o.Trim() != ""));

        // What the game had while it was timed: from its memory, else from its log; null: neither says.
        internal static string Seen(Dictionary<string, string> held, IList<string> log)
        {
            if (held.TryGetValue("motion blur", out var v) && (v == "on" || v == "off")) return v;
            var said = CheckRule.All.First(c => c.Name == "Motion blur").Read(log, "") ?? ""; return said.EndsWith(" off") ? "off" : said.EndsWith(" on") ? "on" : null;
        }

        // Why a locked test is not the same as the others: the game kept its blur on though the test had it off. null: it did not, or nothing says so.
        internal static string StayedOn(IEnumerable<string> lines, string seen) =>
            seen == "on" && Asked(lines) != "on" ? "not the same as every other run: motion blur stayed on in this build, though the test turned it off" : null;

        // A finished run's, from its report: "off", "on", or null: not known. (A report from before 3.2 has no field for it, but its settings may name it.)
        internal static string Of(object report)
        {
            if (Json.S(report, "motion_blur") is { Length: > 0 } said) return said;
            string of(string list) => Asked(Json.L(report, list).Select(Convert.ToString)); return of("extra_settings") ?? of("pack_settings") ?? of("launcher_settings");
        }
    }
}
