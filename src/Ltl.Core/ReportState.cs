// What a bug report says about the Lab itself (BugReport.RecentLogs), so that nobody has to be asked for files: every build it knows, under each name it has;
// the last tests and Play sessions of all builds and how each ended; the settings that change what a test does. (Max, 30 Dec 2026: "we can't ask everybody for logs")
// The settings are a FIXED list: never all of Settings.txt, which holds folders and the Lab's ID. No folders here, and every line still goes through the scrubber.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class ReportState
    {
        internal const string Name = "Builds, last tests and settings";
        const int BuildsMax = 40, TestsMax = 12, PlaysMax = 6, LineMax = 330, Max = 12000;
        static readonly string[] Shown = { "UiMode", "Advanced", "SingleTests", "TestOptions", "DefaultRuns", "TimedSeconds", "WarmUp", "Compile", "BusyCheck", "PresentMonHw", "KeepDownloads", "BuildRules", "MinPlay", "RestorePlay", "PlayPick", "NamesPutRight" };
        static readonly string[] PerBuild = { "PlayIniKeys.", "ShaderWarm:", "NvFix:", TakeOver.Key };   // (only for which builds something is kept, not what)

        internal static List<string> Lines()
        {
            var o = new List<string>();
            void part(string head, Func<IEnumerable<string>> lines)
            {
                try { var l = lines().Where(x => !string.IsNullOrWhiteSpace(x)).ToList(); if (l.Count == 0) return; if (o.Count > 0) o.Add(""); o.Add(head); o.AddRange(l.Select(x => "  " + Crash.One(x, LineMax))); }
                catch (Exception e) { Diagnostics.Log("bug report: " + head, e); }
            }
            part("Builds the Lab knows:", Builds); part("Names from before the Lab put them right:", Before);
            part("What the Lab put right, and what it couldn't tell:", () => U.Tail(MixedUp.Done, 20)); part("The Lab's updates:", () => U.Tail(Lab.R("lab-updates.txt"), 6));
            part("The last tests of all builds, newest first:", Tests); part("The last Play sessions, newest first:", Plays); part("Settings:", Settings); part("Rules for single builds:", () => new[] { BuildRules.State() });
            // (too long: the last ones go, so the builds and the newest tests stay)
            int n = 0; return o.TakeWhile(l => (n += l.Length + 1) <= Max).ToList();
        }

        static IEnumerable<string> Builds()
        {
            var all = Data.KnownBuilds(); var hidden = HiddenBuild.All(); var names = U.Names();
            foreach (var b in all.Take(BuildsMax))
            {
                string Say(Func<string> what) { try { return what(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); return null; } }
                var state = new List<string> { $"{b.Name}: shown as \"{U.PrettyFull(b.Name)}\"", $"program {Path.GetFileName(b.Exe)} in \"{U.Leaf(Path.GetDirectoryName(b.Exe) ?? "")}\"" + (Paths.In(b.Dir, Lab.Builds) ? " (the Lab's own copy)" : ""), Say(() => (Engine.OfExe(b.Exe) ?? Engine.Victory).Shown), $"{b.Settings?.Length ?? 0} settings" };
                if (!string.Equals(b.Tested, b.Name, StringComparison.OrdinalIgnoreCase)) state.Add("tested as " + b.Tested); if (HiddenBuild.Has(hidden, b.Name)) state.Add("HIDDEN");
                if (!File.Exists(b.Exe)) state.Add("PROGRAM IS GONE"); else { if (Say(() => Hustler.Lacks(b.Exe)) is { Length: > 0 } lacks) state.Add("NOT READY: " + lacks); if (RefusedAtStart.For(b.Exe) is { Count: > 0 } no) state.Add("REFUSED AT ITS START, LEFT OUT: " + string.Join(" ", no)); if (Say(() => LockedTest.GaveUp(b.Exe)) is { Length: > 0 } deck) state.Add("ONLY THE DECK IS TIMED: " + deck); }
                yield return string.Join(", ", state.Where(s => !string.IsNullOrEmpty(s)));
            }
            if (all.Count > BuildsMax) yield return $"and {all.Count - BuildsMax} more";
            // (two builds under one name, or one that got lost, show here)
            bool Known(string name) => all.Any(b => b.Is(name));
            foreach (var n in names.Where(n => !Known(n.Key)).Take(10)) yield return $"a name kept for no build: {n.Key}, shown as \"{n.Value}\"";
            foreach (var h in hidden.Select(h => h.Build).Where(h => !Known(h)).Take(10)) yield return "hidden, but no build: " + h;
        }
        static IEnumerable<string> Before()
        {
            foreach (var f in new[] { "display-names.txt", "hidden-builds.txt" }) if (U.Lines(Lab.R(Path.Combine("before-repair", f))).Where(l => l.Trim() != "").Take(BuildsMax).ToList() is { Count: > 0 } l) yield return Path.GetFileNameWithoutExtension(f) + ": " + string.Join(" | ", l);
        }

        static IEnumerable<string> Tests()
        {
            const string end = "-status.txt"; if (!Directory.Exists(Lab.Results)) yield break;
            foreach (var f in new DirectoryInfo(Lab.Results).EnumerateFiles("*" + end).OrderByDescending(f => f.LastWriteTimeUtc).Take(TestsMax))
            {
                var label = f.Name.Substring(0, f.Name.Length - end.Length); var ended = Ended(U.Lines(Lab.R(label + "-crash.txt")));
                yield return $"{f.LastWriteTime:yyyy-MM-dd HH:mm} {label}: {(FailCode.OfTest(label) is { } code ? code.Code + ", " : "")}{Crash.One(U.Read(f.FullName), 200)}" + (ended == "" ? "" : "; " + ended);
                if (Noticed.InReport(Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label))) is { Length: > 0 } saw) yield return "  " + label + ": " + saw;
            }
        }
        // One test, for a report about it: its code, how it ended, and all the Lab wrote down while it ran.
        internal static IEnumerable<string> OfTest(string label)
        {
            yield return "Test: " + label; if (FailCode.OfTest(label) is { } code) yield return code.ToString();
            yield return "ended as: " + Crash.One(U.Read(Lab.R(label + "-status.txt")), 600); if (Json.S(SavedResult.ReadReport(label), "integrity_issue") is { Length: > 0 } why) yield return "not counted: " + why;
            if (Ended(U.Lines(Lab.R(label + "-crash.txt"))) is { Length: > 0 } ended) yield return ended;
            yield return ""; foreach (var l in U.Tail(Lab.R("runner-events.txt"), 2000).Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"(?<![\w.+-])" + System.Text.RegularExpressions.Regex.Escape(label) + @"(?![\w+-])")).TakeLast(60)) yield return l;
        }
        // How the game ended, from its crash record: "" when it left none (it ran to the test's end, or never started).
        internal static string Ended(string[] record)
        {
            if (record.Length == 0) return "";
            var code = record.Select(l => Regex.Match(l, @"^exit code: \S+ \((-?\d+)\)")).FirstOrDefault(m => m.Success)?.Groups[1].Value;
            var how = code == null ? "no exit code known" : int.TryParse(code, out var n) && (n == 1 || n == -1) ? $"exit code {code}: closed from outside, or by itself" : code == "0" ? "exit code 0: as if asked to quit" : "ended by itself with exit code " + code;
            // (what the system, or the build itself, wrote down about the crash: the file it was in and its code)
            var signs = record.Where(l => l.StartsWith("exception: ") || l.StartsWith("hang: ") || l.StartsWith("the game's own crash report: ")).Take(2).Select(l => Crash.One(l, 160)); how = string.Join("; ", signs.Prepend(how));
            return $"{how}; likely cause: {BugReport.CrashCause(record)}";
        }
        static IEnumerable<string> Plays()
        {
            var dir = Lab.R("play"); if (!Directory.Exists(dir)) yield break;
            foreach (var f in new DirectoryInfo(dir).EnumerateDirectories().Select(d => new FileInfo(Path.Combine(d.FullName, "session.json"))).Where(f => f.Exists).OrderByDescending(f => f.LastWriteTimeUtc).Take(PlaysMax))
            {
                object s; try { s = Json.Parse(U.Read(f.FullName)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); continue; }
                yield return $"{Json.S(s, "started")} {Json.S(s, "build")}: {Json.S(s, "seconds")} s, exit code {Json.S(s, "exit_code")}: {Json.S(s, "end")}";
                if (Noticed.InReport(f.DirectoryName) is { Length: > 0 } saw) yield return "  " + Json.S(s, "build") + ": " + saw;
            }
        }
        static IEnumerable<string> Settings()
        {
            yield return string.Join(", ", Shown.Select(k => (k, v: Lab.Get(k, ""))).Where(x => x.v != "").Select(x => $"{x.k}={x.v}"));
            var keys = U.Lines(Lab.CfgFile).Select(l => l.Split('=')[0].Trim()).ToList();
            foreach (var p in PerBuild) if (keys.Where(k => k.StartsWith(p, StringComparison.OrdinalIgnoreCase)).Select(k => k.Substring(p.Length)).Distinct().Take(BuildsMax).ToList() is { Count: > 0 } of) yield return $"{p.TrimEnd('.', ':')} is kept for: {string.Join(", ", of)}";
        }

        // The end of the newest crash log a build wrote into its own folder or into one the Lab gave it (never looked for among the person's own files).
        internal static IEnumerable<string> OwnCrashLog()
        {
            FileInfo last = null; EnumerationOptions deep(int n) => new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = n, IgnoreInaccessible = true };
            try
            {
                // (a program's own folder only one deep: it can be the game's, with the whole Lab in it)
                var at = new[] { Lab.Cache, Lab.BenchSave, Lab.MySave }.Select(d => (Dir: d, Deep: 3)).Concat(Data.KnownBuilds().Select(b => (Dir: Path.GetDirectoryName(b.Exe), Deep: 1))).Where(d => !string.IsNullOrEmpty(d.Dir) && Directory.Exists(d.Dir)).Distinct();
                last = at.SelectMany(d => new DirectoryInfo(d.Dir).EnumerateFiles("crash*.log", deep(d.Deep)).Where(f => f.Name.ToLowerInvariant() is "crash.log" or "crashes.log")).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            }
            catch (Exception e) { Diagnostics.Log("bug report: a build's own crash log", e); }
            return last == null ? new string[0] : new[] { "", $"The newest crash log a build wrote itself ({last.LastWriteTime:s}, in \"{last.Directory.Name}\"), its end:" }.Concat(U.Tail(last.FullName, 25).Select(l => Crash.One(l, 300)));
        }
    }
}
