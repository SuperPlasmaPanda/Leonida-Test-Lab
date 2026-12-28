// The community leaderboard in the Lab against the relay's: tools/report-relay/fixtures/board.json is a made-up board as the relay
// sends it (test-board.mjs makes it and holds the website to it), with every special case. The Lab must show its numbers as they are,
// and come to the same ones where an older relay leaves the averages to it. Run by --regression and --selftest.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    static class BoardChecks
    {
        // (read anew each time: Rows writes into it)
        static object Feed() { using (var s = typeof(Community).Assembly.GetManifestResourceStream("Ltl.board.json")) using (var r = new StreamReader(s, Encoding.UTF8)) return Json.Parse(r.ReadToEnd()); }
        static string Said(int pcs, int runs, double? fps, double? low1, double? low01, double? min, double? max, string limit, double? ram, string labs) =>
            $"{pcs} PCs, {runs} runs, {fps:0.0} fps, {low1:0.0}, {(low01 == null || double.IsNaN(low01.Value) ? "-" : $"{low01:0.0}")}, {min:0.0} to {max:0.0}, {limit}, {ram:0.#} GB, {labs}";
        static string Said(Community.Row r) => Said(r.Pcs, r.Runs, r.Fps, r.Low1, r.Low01, r.FpsMin, r.FpsMax, r.LimitedBy, r.Ram, r.LabVersions);
        static string Said(object g) => Said((int)Json.N(g, "pcs"), (int)Json.N(g, "runs"), Json.N(g, "fps"), Json.N(g, "low_1"), Json.N(g, "low_01"), Json.N(g, "fps_min"), Json.N(g, "fps_max"), Json.S(g, "limited_by"), Json.N(g, "ram_gb"), string.Join(", ", Json.L(g, "lab_versions")));

        internal static void Run(Action<string, Action> step)
        {
            step("community: the leaderboard shows the relay's numbers, and an older relay's rows come to the same", () =>
            {
                try
                {
                    var feed = Feed(); var all = Json.L(feed, "rows"); var groups = Json.L(feed, "groups");
                    var want = groups.Where(g => Community.SystemOf(all[(int)(double)Json.L(g, "rows")[0]]) == Community.OwnSystem).Select(Said).OrderBy(x => x, StringComparer.Ordinal).ToList();
                    string Shown(List<Community.Row> rows) => string.Join("\n", rows.Select(Said).OrderBy(x => x, StringComparer.Ordinal));
                    var sent = Community.Group((List<object>)Community.Rows(feed));
                    if (want.Count == 0 || Shown(sent) != string.Join("\n", want)) throw new Exception($"the relay sent:\n{string.Join("\n", want)}\nthe Lab shows:\n{Shown(sent)}");
                    // the same rows with the averages left to the Lab: its own rule is the relay's
                    foreach (var r in all.OfType<Dictionary<string, object>>()) r.Remove("group");
                    var own = Community.Group((List<object>)Community.Ours(all)); if (Shown(own) != Shown(sent)) throw new Exception($"worked out by the Lab:\n{Shown(own)}\nsent:\n{Shown(sent)}");
                    // (the numbers come from the row, not from its runs: another average there is what is shown)
                    feed = Feed(); foreach (var g in Json.L(feed, "groups").OfType<Dictionary<string, object>>()) g["fps"] = 12.3;
                    if (Community.Group((List<object>)Community.Rows(feed)).Any(r => r.Fps != 12.3)) throw new Exception("the Lab worked out an average the relay had sent");
                }
                finally { Community.Rows(null); }
            });
            step("community: deck spins of 20 s and 44 s are two rows that say so, and an older relay's board still knows the person's own", () =>
            {
                Dictionary<string, object> row(double? spin) { var d = new Dictionary<string, object> { ["pc"] = "a", ["test"] = "deck-spin", ["build_name"] = "VODKA", ["build_version"] = "0.9.1", ["fps_median"] = 40.0 }; if (spin != null) d["spin"] = spin; return d; }
                var mine = new Dictionary<string, object> { ["test"] = "deck-spin", ["seconds"] = 43.9 };
                try
                {
                    Community.Rows(new Dictionary<string, object> { ["rows"] = new List<object>(), ["groups"] = new List<object>() });
                    var two = Community.Group(new object[] { row(20), row(44) }); if (two.Count != 2) throw new Exception("a 20 s spin and a 44 s one were averaged");
                    if (string.Join("|", two.Select(r => Community.Kind(r.Key))) != " · older version · 20 s spin| · older version") throw new Exception("the rows say: " + string.Join("|", two.Select(r => Community.Kind(r.Key))));
                    if (Community.SpinOf(mine) != 44) throw new Exception("one's own 44 s spin is taken for " + Community.SpinOf(mine));
                    foreach (var (s, n) in new[] { (19.5, 20), (20.1, 20), (29.7, 30), (43.6, 44), (44.1, 44) }) if (Community.SpinOf(new Dictionary<string, object> { ["test"] = "deck-spin", ["seconds"] = s }) != n) throw new Exception($"{s} s is not a spin of {n} s, as the relay has it");
                    if (Community.Kind(new Dictionary<string, object> { ["test"] = "camera-flight", ["timing"] = "old", ["seconds"] = 60.0 }) != " · older version · may read high") throw new Exception("an old flight does not say it may read high");
                    // (an older relay does not tell the lengths: one's own results must still be found on its board)
                    Community.Rows(new Dictionary<string, object> { ["rows"] = new List<object>() });
                    if (Community.SetupValue(mine, "spin") != Community.SetupValue(row(null), "spin")) throw new Exception("one's own result is not found on an older relay's board");
                }
                finally { Community.Rows(null); }
            });
        }
    }
}
