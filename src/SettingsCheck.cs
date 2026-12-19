// The settings check: what a run or a Play session asked the game for, against what the game's own log shows.
// No window code here: the benchmark runner, Play, the agent and the window all use it.
//   CheckRule      one setting worth checking: its names, the log line that shows it, and a judge
//   SettingsCheck  Run (pure: asked lines + log lines -> result), Save (settings-check.json beside the run or session)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    // The settings worth checking in the game's log: name, setting names (regex), log line to find, lines to skip,
    // lines to prefer, and whether the line shows the value took effect (null: can't tell).
    class CheckRule
    {
        public string Name, KeyRx, LogRx, Not, Prefer; public Func<string, string, bool?> Judge;
        public static readonly CheckRule[] All =
        {
            new CheckRule { Name = "Upscaler / RR", KeyRx = @"UPSCAL|DLSS|_RR\b|RAY_?RECON|FSR|XESS", LogRx = @"ray_?reconstruction\s*=|ray reconstruction|^\s*upscaling\s{2,}|upscal(er|ing)\s*[=:]", Not = @"shader|replac", Prefer = @"ray_?reconstruction\s*=\s*true",
                Judge = (v, lo) => v.Contains("rr") ? Regex.IsMatch(lo, @"ray_?reconstruction\s*=\s*true|ray reconstruction") && !Regex.IsMatch(lo, @"ray_?reconstruction\s*=\s*false") : v.Contains("dlss") ? Regex.IsMatch(lo, @"dlss|perf_quality\s*=|ray_?reconstruction\s*=\s*true|preset\s*=") : v.Contains("fsr") ? lo.Contains("fsr") : (bool?)null },
            new CheckRule { Name = "Frame cap", KeyRx = @"CAP|FPS_?LIMIT|MAX_?FPS|FRAME_?RATE|FRAME_?PACING", LogRx = @"frames a second|frame ?cap|fps cap|fps limit|frame limit|frame_?rate", Not = @"skipped for the frame cap|idle cap|buffer ahead", Prefer = @"frame_?rate\s*[= ]\s*\d+|made \d+",
                // (true: the log names this cap; false: it names another; null: it says nothing about the cap's value)
                Judge = (v, lo) =>
                {
                    var n = Regex.Match(v, @"\d+"); if (!n.Success) return null;
                    if (Regex.IsMatch(lo, @"\b" + n.Value + @"\b")) return true;
                    return Regex.IsMatch(lo, @"(frame_?rate\s*=|made|capped (at|to)|cap (of|at))\s*\d+") ? false : (bool?)null;
                } },
            new CheckRule { Name = "Motion blur", KeyRx = @"BLUR", LogRx = @"motion ?blur",
                Judge = (v, lo) => v == "" ? (bool?)null : (v == "0" || v == "off" || v == "false") ? Regex.IsMatch(lo, @"\b(off|disabled|false|0)\b") : Regex.IsMatch(lo, @"\b(on|enabled|true|1)\b") },
            new CheckRule { Name = "Picture size", KeyRx = @"RESOLUTION|SCALE|RENDER_?SCALE", LogRx = @"output\s*=\s*\d+x\d+|^\s*display\s{2,}|drawn at \d+\s*[x×]\s*\d+", Prefer = @"ray_?reconstruction\s*=\s*true",
                Judge = (v, lo) =>
                {
                    var sizes = Regex.Matches(lo, @"(\d{3,4})\s*[x×]\s*(\d{3,4})").Cast<Match>().Select(m => double.Parse(m.Groups[1].Value)).ToList();
                    var sc = Regex.Match(v, @"0?\.\d+|1(\.0+)?\b");
                    if (sc.Success && sizes.Count >= 2) { double want = double.Parse(sc.Value, System.Globalization.CultureInfo.InvariantCulture); double got = sizes.Min() / sizes.Max(); return Math.Abs(got - want) < 0.02; }
                    return sc.Success || sizes.Count == 0 ? (bool?)null : true;
                } },
        };
        static string Clean(string l) => Regex.Replace(Regex.Replace(l.Trim(), @"^\S+\s+\S+\s+(INFO|WARN|DEBUG|ERROR)\s+[\w:]+:\s*", ""), @"\s{2,}", "  ");
        // The first log line for this rule, quoted around the match (about 110 characters, from a little before it).
        public string Find(IList<string> log)
        {
            Func<string, bool> ok = x => Regex.IsMatch(x, LogRx, RegexOptions.IgnoreCase) && (Not == null || !Regex.IsMatch(x, Not, RegexOptions.IgnoreCase));
            var l = (Prefer == null ? null : log.FirstOrDefault(x => ok(x) && Regex.IsMatch(x, Prefer, RegexOptions.IgnoreCase))) ?? log.FirstOrDefault(ok); if (l == null) return "";
            var t = Clean(l); var m = Regex.Match(t, LogRx, RegexOptions.IgnoreCase); if (t.Length <= 110 || !m.Success) return t;
            int a = Math.Max(0, m.Index - 25); a = Math.Max(0, t.LastIndexOf(' ', Math.Max(0, a)) + 1);
            return (a > 0 ? "…" : "") + t.Substring(a, Math.Min(110, t.Length - a)) + (a + 110 < t.Length ? "…" : "");
        }
        // Up to n whole log lines this rule reads (the proof a report carries), trimmed to 300 characters.
        public List<string> Lines(IList<string> log, int n) => log.Where(x => Regex.IsMatch(x, LogRx, RegexOptions.IgnoreCase) && (Not == null || !Regex.IsMatch(x, Not, RegexOptions.IgnoreCase))).Take(n).Select(x => x.Length > 300 ? x.Substring(0, 300) + "…" : x).ToList();
    }


    static class SettingsCheck
    {
        public class Item { public string Name, Said = ""; public List<string> Asked = new List<string>(); public bool? Ok; public List<string> Proof = new List<string>(); }
        public class Result { public List<Item> Items = new List<Item>(); public bool? Ok; public string Why = ""; public string Source = ""; }

        // A switches file's lines as KEY=value, without paths and the launcher note (what a check compares).
        public static List<string> Asked(IEnumerable<string> lines) => lines.Select(l => Regex.Replace(l.Trim('\uFEFF').Trim(), @"\s*\(from its launcher\)\s*$", ""))
            .Where(l => Regex.IsMatch(l, @"^[A-Z0-9_]+=") && !Regex.IsMatch(l, @"^[A-Z0-9_]*(PATH|DIR|FILE|HOME)=|=[A-Za-z]:\\")).ToList();
        // The part of a log a check reads: its first 5000 lines and its last 400.
        public static string[] Window(string[] whole) => whole.Length <= 5400 ? whole : whole.Take(5000).Concat(whole.Skip(whole.Length - 400)).ToArray();
        static string Val(List<string> a) => string.Join(" ", a.Select(l => l.Substring(l.IndexOf('=') + 1).Trim().ToLowerInvariant()));

        // Pure: every rule against the log. Ok: false when any asked setting shows it didn't apply, true when all asked ones show,
        // null when some can't be told (or nothing was checked).
        public static Result Run(IEnumerable<string> asked, IList<string> log)
        {
            var r = new Result(); var a0 = Asked(asked); var bad = new List<string>(); int checkedN = 0;
            foreach (var c in CheckRule.All)
            {
                var a = a0.Where(l => Regex.IsMatch(l.Split('=')[0], c.KeyRx)).ToList(); var said = c.Find(log);
                bool? ok = said == "" || a.Count == 0 ? (bool?)null : c.Judge(Val(a), said.ToLowerInvariant());
                if (ok != null) checkedN++; if (ok == false) bad.Add(c.Name);
                r.Items.Add(new Item { Name = c.Name, Asked = a, Said = said, Ok = ok, Proof = c.Lines(log, 3) });
            }
            var unsure = r.Items.Where(x => x.Asked.Count > 0 && x.Ok == null).Select(x => x.Name).ToList();
            r.Ok = bad.Count > 0 ? false : unsure.Count > 0 || checkedN == 0 ? (bool?)null : true;
            r.Why = bad.Count > 0 ? "The game's log shows " + string.Join(", ", bad) + " didn't apply." + (unsure.Count > 0 ? " Can't confirm: " + string.Join(", ", unsure) + "." : "")
                : unsure.Count > 0 ? "Can't confirm " + string.Join(", ", unsure) + ": this build's log doesn't report " + (unsure.Count == 1 ? "it" : "them") + "." + (checkedN > 0 ? " The rest show in the log." : "")
                : checkedN > 0 ? "Every setting it asked for shows in the game's log." : "Not checked: the game's log doesn't mention any setting this test asked for.";
            return r;
        }
        public static Dictionary<string, object> ToJson(Result r) => new Dictionary<string, object>
        {
            ["ok"] = r.Ok, ["why"] = r.Why, ["source"] = r.Source, ["checked_at"] = DateTime.Now.ToString("s"),
            ["items"] = r.Items.Select(i => (object)new Dictionary<string, object> { ["name"] = i.Name, ["asked"] = i.Asked.Cast<object>().ToList(), ["log_says"] = i.Said, ["ok"] = i.Ok, ["proof"] = i.Proof.Cast<object>().ToList() }).ToList(),
        };
        // Checks a log file against a switches list and writes settings-check.json into dir. Never throws (a check must not break a run).
        // skip: header lines that are not the game's (a Play log starts with the Lab's own three lines, its Settings line among them).
        public static Result Save(string dir, IEnumerable<string> asked, string logFile, string source, int skip = 0)
        {
            try
            {
                var log = File.Exists(logFile) ? Window(File.ReadAllLines(logFile).Skip(skip).ToArray()) : new string[0];
                var r = log.Length == 0 ? new Result { Why = "No game log was kept, so its settings can't be checked." } : Run(asked, log); r.Source = source;
                U.Write(Path.Combine(dir, "settings-check.json"), Json.Write(ToJson(r)));
                return r;
            }
            catch (Exception e) { Diagnostics.Log("settings check", e, source); return null; }
        }
    }
}
