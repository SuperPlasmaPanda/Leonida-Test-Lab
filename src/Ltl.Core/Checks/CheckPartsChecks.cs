// The self-check in parts (CheckParts.cs): nothing left out, and nothing that crashed or hung, passes for a self-check that is fine.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class CheckPartsChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }

        internal static void Run(Action<string, Action> step)
        {
            // What a part tells: "a+" is its own and passed, "a-" failed, "a!" is where it stopped, "a" is another part's.
            static string[] Told(params string[] checks) => checks.SelectMany((c, i) => c.EndsWith('+') || c.EndsWith('-') || c.EndsWith('!') ? new[] { $"start\t{i}\t{c[..^1]}" }.Concat(c.EndsWith('!') ? new string[0] : new[] { $"{(c.EndsWith('+') ? "ok" : "fail")}\t{i}\t5" }) : new[] { $"other\t{i}\t{c}" }).ToArray();
            static string[] Whole(params string[] checks) => Told(checks).Append("end\t" + checks.Length).ToArray();
            step("self-check in parts: a part that crashed, hung or left a check out never passes", () =>
            {
                CheckParts.Result Of(params (string[] Told, int? Code)[] parts) => CheckParts.Judge(parts.Select(p => new CheckParts.Ended { Told = p.Told, Code = p.Code }).ToList());
                void Is(CheckParts.Result r, string last, string trouble) { var l = r.Lines().ToList(); Must(l[^1] == last && r.AllOk == last.StartsWith("ALL OK") && string.Join(" / ", r.Trouble).Contains(trouble) && (trouble != "" || r.Trouble.Count == 0), string.Join("\n", l)); }
                var one = (Whole("a+", "b", "c+"), (int?)0);
                Is(Of(one, (Whole("a", "b+", "c"), 0)), "ALL OK (3 checks)", ""); Is(Of(one, (Whole("a", "b-", "c"), 1)), "1 FAILED, 2 ok", "");
                Is(Of(one, (Told("a", "b!"), 139)), "NOT ALL CHECKED: 0 FAILED, 2 ok, of 3 checks", "part 2 of 2 ended before it was done (exit code 139), in the check \"b\"");
                Is(Of(one, (Told("a", "b!"), null)), "NOT ALL CHECKED: 0 FAILED, 2 ok, of 3 checks", "part 2 of 2 was ended: it did not go on, in the check \"b\"");
                Is(Of(one, (new string[0], 0)), "NOT ALL CHECKED: 0 FAILED, 2 ok, of 3 checks", "1 of 3 checks were not made: b");
                Is(Of(one, (Whole("a", "b", "c"), 0)), "NOT ALL CHECKED: 0 FAILED, 2 ok, of 3 checks", "1 of 3 checks were not made: b");
                Is(Of(one, (Whole("a", "b+"), 0)), "NOT ALL CHECKED: 0 FAILED, 3 ok, of 3 checks", "part 2 of 2 has 2 checks, another 3");
                Is(Of(one, (Whole("a", "b+", "x"), 0)), "NOT ALL CHECKED: 0 FAILED, 3 ok, of 3 checks", "do not have the same checks");
                Is(Of(one, (Whole("a", "b+", "c+"), 0)), "NOT ALL CHECKED: 0 FAILED, 4 ok, of 3 checks", "made 2 times: c");
                Is(Of(one, (Whole("a", "b+", "c"), 134)), "NOT ALL CHECKED: 0 FAILED, 3 ok, of 3 checks", "part 2 of 2 ended with exit code 134");
                Is(Of((new string[0], 0), (new string[0], 0)), "NOT ALL CHECKED: 0 FAILED, 0 ok, of 0 checks", "no part had any check");
            });
            step("self-check in parts: each check belongs to one part, those that measure to the first", () =>
            {
                foreach (int of in new[] { 1, 3, 4 }) Must(Enumerable.Range(0, 50).All(i => CheckPart.PartOf("x", i, of) is int p && p >= 1 && p <= of) && CheckPart.PartOf("video: two play", 6, of) == 1 && CheckPart.PartOf("a session's timeline: x", 7, of) == 1, "of " + of);
                Must(CheckPart.PartOf("camera flight: a", 5, 4) == CheckPart.PartOf("camera flight: b", 6, 4), "the flight's two checks are apart");
                foreach (var no in new[] { "0/4", "5/4", "2", "a/b", "", null }) Must(CheckPart.Asked(no, Lab.Root) == null, no + " was taken for a part");
            });
            if (File.Exists("/bin/sh")) step("self-check in parts: real programs, one of which crashes and one that hangs", () =>
            {
                var dir = Lab.R("selftest-parts-" + Guid.NewGuid().ToString("N")); var says = new StringWriter();
                try
                {
                    var does = new[] { "echo hello; printf 'start\\t0\\ta\\nok\\t0\\t1\\nother\\t1\\tb\\nother\\t2\\tc\\nend\\t3\\n' > part.txt", "printf 'other\\t0\\ta\\nstart\\t1\\tb\\n' > part.txt; echo last words >&2; kill -SEGV $$", "printf 'other\\t0\\ta\\nother\\t1\\tb\\nstart\\t2\\tc\\n' > part.txt; sleep 60" };
                    var t = Stopwatch.StartNew(); var r = CheckParts.Run(3, (n, at) => { var psi = new ProcessStartInfo("/bin/sh") { WorkingDirectory = at }; psi.ArgumentList.Add("-c"); psi.ArgumentList.Add(does[n - 1]); return psi; }, dir, 1500, says);
                    var all = string.Join("\n", r.Lines()); Must(!r.AllOk && r.Good == 1 && r.Known == 3 && all.Contains("(exit code 139), in the check \"b\"") && all.Contains("part 3 of 3 was ended: it did not go on, in the check \"c\"") && all.Contains("2 of 3 checks were not made: b; c"), all);
                    Must(says.ToString().Contains("hello") && says.ToString().Contains("last words"), "what the parts said is lost: " + says); Must(t.ElapsedMilliseconds < 30000, "waited for the one that hangs");
                    r = CheckParts.Run(1, (n, at) => new ProcessStartInfo(Path.Combine(dir, "none")), dir, 1500, says); Must(!r.AllOk, "a part that never started passed");
                }
                finally { Directory.Delete(dir, true); }
            });
        }
    }
}
