// A test that gave no result: what is said about it and what a report of it starts with. The window only shows it (Polish.cs, FirstTest.cs, ReportWindows.cs).
using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class FailedTest
    {
        public string Label, Build, Exe, Head, Why; public FailCode Code; public DateTime Since = DateTime.MaxValue;
        public string Text => WithCode(Why);
        public string WithCode(string why) => $"{why} ({Code.Code})";

        // null: it did not fail. warmUp: only what kept it from ending at all (that it ran to its time limit, say, is its normal end).
        internal static FailedTest Of(string label, bool warmUp = false)
        {
            var code = FailCode.OfTest(label); if (code == null || warmUp && !(File.Exists(Lab.R(label + "-crash.txt")) || Regex.IsMatch(code.Code, "^E([123]|4[0-3])"))) return null;
            var run = SavedResult.ReadReport(label); var build = run == null ? Report.BuildName(label) : BugReport.UsedBuild(run) ?? Report.BuildName(label);
            var (head, why) = WentWrong(U.Pretty(build)[0], U.Read(Lab.R(label + "-crash.txt")), U.First(Lab.R(label + "-status.txt")), Json.S(run, "integrity_issue"));
            return new FailedTest { Label = label, Build = build, Exe = Json.S(run, "exe"), Head = head, Why = why, Code = code, Since = DateTime.TryParse(Json.S(run, "started"), U.Inv, System.Globalization.DateTimeStyles.AssumeLocal, out var at) ? at : DateTime.MaxValue };
        }
        // A build that could not be added; status: the last one of its job. null: there is no code for that end.
        internal static FailedTest OfAdding(string label, string build, string status)
        {
            var code = FailCode.Of(null, status, null); if (code == null) return null;
            return new FailedTest { Label = label, Build = build, Head = NotAdded(build), Why = WentWrong(build, null, status, null).Why, Code = code };
        }
        internal static string NotAdded(string build) => $"{build} could not be added";

        // What to say of a test that gave no result: from its crash record, its report and its last status, most certain first.
        internal static (string Head, string Why) WentWrong(string build, string crash, string status, string issue)
        {
            status = Regex.Replace((status ?? "").Trim(), @"\s*\(\d+%[^()]*\)$", ""); var cause = string.IsNullOrWhiteSpace(crash) ? null : Crash.Cause(crash); string End(string s) => s.TrimEnd('.', ' ') + ".";
            string Capital(string s) => s == "" ? s : char.ToUpper(s[0]) + s.Substring(1);
            if (!string.IsNullOrWhiteSpace(crash)) return ($"{build} closed before the test was done", cause == null ? "It left no sign of why." : "Most likely: " + End(cause));
            if (status.StartsWith("not run: ")) return ($"The test of {build} could not start", End(Capital(status.Substring(9))));
            if (status.StartsWith("build failed")) return ($"{build} could not be compiled", End(Capital(status)));
            var why = !string.IsNullOrWhiteSpace(issue) ? issue : Regex.Replace(Regex.Replace(status, @"^done \(", ""), @",? *[^,()]* in all\)$", ""); why = Regex.Replace(why, "^not counted: ", "");
            return ($"The test of {build} didn't count", why == "" ? "It ended without a result." : End(Capital(why)));
        }
    }
}
