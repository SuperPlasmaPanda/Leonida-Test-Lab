// The tools for finished runs: pictures, comparisons, running one again, notes, sharing, archiving, and a fair test of a change.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    public static partial class Agent
    {
        static void DefineRuns()
        {
            Add("get_picture", "Screenshots of a run, as images: the deck (where the timing started), those taken while timed, the end. which: deck (default), end, parts (one of each part of the benchmark, at the same moment in every build), all (up to 6), list (paths only), or a file name from list.", new[] { "label:string:The run's name", "which:string:deck, end, parts, all, list, or a file name" }, new[] { "label" }, a =>
            {
                var l = S(a, "label"); var all = Directory.GetFiles(Lab.Results, l + "-*.jpg").Where(f => Regex.IsMatch(Path.GetFileName(f), "^" + Regex.Escape(l) + "-(deck|shot-|burst-)")).OrderBy(f => f).ToList();
                var dir = ExportDir(l); if (Directory.Exists(dir)) { all.AddRange(Directory.GetFiles(dir, "screenshot-*")); all.AddRange(PartPictures.InFolder(dir).Select(p => p.File)); }
                var w = S(a, "which") ?? "deck"; if (w == "list") return all;
                List<string> pick = w == "deck" ? all.Where(f => Path.GetFileName(f).Contains("deck")).Take(1).ToList() : w == "end" ? all.Where(f => Regex.IsMatch(Path.GetFileName(f), @"shot-end|screenshot-end\.")).Take(1).ToList()
                    : w == "parts" ? all.Where(f => f.EndsWith(".png")).ToList() : w == "all" ? (all.Any(f => Path.GetDirectoryName(f) == Lab.Results) ? all.Where(f => Path.GetDirectoryName(f) == Lab.Results) : all).Take(6).ToList() : all.Where(f => Path.GetFileName(f) == w).ToList();
                if (pick.Count == 0) return $"No such picture for {l} (which: deck, end, parts, all, list or a file name; list shows {all.Count}).";
                return new D { ["label"] = l, ["pictures"] = pick, ["__images"] = pick };
            });

            Add("export_comparison", "The window's Export of a comparison: writes Results\\Comparisons\\<A> vs <B>\\Compare.md and compare.png, and returns Compare.md.", new[] { "a:string:First setup or run (as on the leaderboard)", "b:string:Second setup or run", "picture:boolean:Also return compare.png as an image" }, new[] { "a", "b" }, a =>
            {
                string sa = SetupSpec(S(a, "a")), sb = SetupSpec(S(a, "b")); if (sa == null || sb == null) return "Not found: " + string.Join(", ", new[] { sa == null ? S(a, "a") : null, sb == null ? S(a, "b") : null }.Where(x => x != null));
                var left = RowOf(S(a, "a")); var right = RowOf(S(a, "b"));
                var dir = CompareExport.Export(sa, sb, left != null && right != null ? Setups.ComparisonMismatch(left, right) : null); var r = new D { ["folder"] = dir, ["compare_md"] = TextOf(Path.Combine(dir, "Compare.md")) };
                if (B(a, "picture") && File.Exists(Path.Combine(dir, "compare.png"))) r["__images"] = new List<string> { Path.Combine(dir, "compare.png") };
                return r;
            });
            Add("list_comparisons", "Comparisons exported so far (Results\\Comparisons), newest first.", null, null, a =>
            {
                var d = Path.Combine(Lab.Export, "Comparisons"); if (!Directory.Exists(d)) return new List<object>();
                return new DirectoryInfo(d).GetDirectories().OrderByDescending(x => x.LastWriteTime).Select(x => (object)new D { ["name"] = x.Name, ["folder"] = x.FullName, ["when"] = x.LastWriteTime.ToString("s") }).ToList();
            });

            Add("get_build", "One build in detail: its folder, source or exe, origin and commit, how its launcher starts it (the settings and arguments the Test Lab captured), and its runs.", new[] { "build:string:A folder name in Builds" }, new[] { "build" }, a =>
            {
                var b = S(a, "build"); var d = Path.Combine(Lab.Builds, b); if (!Directory.Exists(d)) return $"No build '{b}'.";
                object git = null; var head = Path.Combine(d, ".git", "HEAD");
                if (File.Exists(head)) { var h = U.First(head); var sha = h; if (h.StartsWith("ref: ")) { var rf = Path.Combine(d, ".git", Paths.Local(h.Substring(5))); sha = File.Exists(rf) ? U.First(rf) : "(packed)"; } git = new D { ["head"] = h, ["commit"] = sha }; }
                object launch = null; var c = U.Lines(Runner.LaunchFile(d));
                if (c.Length >= 4) launch = new D { ["from"] = c[0], ["exe"] = c[1], ["arguments"] = c[2], ["folder"] = c[3], ["settings"] = c.Skip(4).ToList() };
                var o = Origin(d);
                return new D { ["name"] = b, ["path"] = d, ["source_code"] = File.Exists(Path.Combine(d, "Cargo.toml")),
                    ["exe"] = new[] { Os.Name == "Windows" ? Path.Combine(d, "target", "release", "victory.exe") : Engine.FindExe(d) }.Where(File.Exists).Select(e => (object)new D { ["path"] = e, ["built"] = File.GetLastWriteTime(e).ToString("s") }).ToList(),
                    ["downloaded_from"] = o["source"], ["commit"] = o["commit"], ["git"] = git, ["launcher"] = launch, ["settings_study"] = BuildSettings.Kept(U.BuildName(d) ?? b) ?? BuildSettings.Kept(b),
                    ["runs"] = RunsTable().Where(r => r.Build == b).Select(r => (object)new D { ["label"] = r.Label, ["console"] = r.Console, ["fps"] = r.Fps, ["low"] = r.Low, ["result"] = r.Result }).ToList() };
            });

            Add("requeue_run", "Runs a test again with exactly the same settings and capture tools (TOOLS=0 and the keys of the tools it used, whatever Settings has on now), under a new name (default: the old name with -again and the time to the second). Refused, with the reason, when the name was used before or a test of that name is queued, paused or held. The repeat of a Community test is not shared by itself: community_share sends it when the person wants that.", new[] { "label:string:The run to repeat", "name:string:The new run's name", "first:boolean:Front of the queue" }, new[] { "label" }, a =>
            {
                var f = Lab.R(S(a, "label") + "-switches.txt"); if (!File.Exists(f)) return $"No settings kept for {S(a, "label")}.";
                // (RETRY= and REDO= are the runner's own marks: kept, they would let the copy past the finished-name check
                //  and write over that run's results, and a RETRY=1 copy gets no crash retry of its own)
                var lines = U.Lines(f).Select(l => l.Trim()).Where(l => l != "" && !l.EndsWith("(from its launcher)") && !QueueCheck.Mark(l, "FETCH", "ENGINE")).Select(l => l == "LAUNCHER=capture" ? "LAUNCHER=1" : l).ToList();   // (its launcher as read then, not read again)
                // (the same capture tools as that run really had, whatever Settings has on now: TOOLS=0 and its own keys)
                RunTools.SameTools(lines, S(a, "label"), RunTools.Of(S(a, "label"))); Setups.KeepHere(lines);
                // (seconds in the default name: two requeues of one run within a minute are two names)
                var nw = S(a, "name") != null ? Safe(S(a, "name")) : Data.FreeName(Safe($"{S(a, "label")}-again-{DateTime.Now:MMddHHmmss}"), l => NameInUse(l) != null);
                var used = NameInUse(nw); if (used != null) return new D { ["refused"] = nw, ["problems"] = new List<string> { used } };
                var all = new[] { nw, "WHY=Repeat of " + S(a, "label") }.Concat(lines).Concat(new[] { "FROM=agent" }).ToList();
                var problems = QueueCheck.Problems(all); if (problems.Count > 0) return new D { ["refused"] = nw, ["problems"] = problems, ["lines"] = all }; if (LockedTest.Refused(all) is string no) return new D { ["refused"] = nw, ["problems"] = new List<string> { no }, ["lines"] = all };
                Data.Enqueue(QueueName(a, $"{DateTime.Now:yyyyMMddHHmmssfff}.txt"), all);
                return new D { ["queued"] = nw, ["lines"] = all, ["waits"] = WaitNote() };
            });
            Add("prioritize", "Moves queued tests to the front of the queue (by run name or setup name).", new[] { "label:string:A run name, or a setup name (all its runs, in their order)" }, new[] { "label" }, a =>
            {
                var moved = new List<string>(); int i = 0; var lb = S(a, "label");
                var front = Front();
                // (an earlier move's own mark is taken off, or the name grows with each one)
                foreach (var f in QueuedAs(QueueFiles(), lb)) { var l = U.First(f); i++; try { File.Move(f, Path.Combine(Lab.Queue, $"{front}{i:D3}-{Regex.Replace(Path.GetFileName(f), @"^0-00\d{19}-(\d{3}-)?", "")}")); moved.Add(l); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                return new D { ["moved_to_front"] = moved, ["queue"] = QueueFiles().Select(U.First).ToList() };
            });
            Add("what_differs", "Everything that is not the same between two setups: the verdict (is the fps gap real or inside the noise), then sections with a line on what each means: the builds and how they were tested, the settings that differ, every result that differs by 2% or more, how the frame times spread, and the game warnings only one of them shows.", new[] { "a:string:First setup or run (as on the leaderboard)", "b:string:Second setup or run" }, new[] { "a", "b" }, a =>
            {
                var x = RowOf(S(a, "a")); var y = RowOf(S(a, "b"));
                if (x == null || y == null) return $"Not found: {string.Join(", ", new[] { x == null ? S(a, "a") : null, y == null ? S(a, "b") : null }.Where(v => v != null))} (use leaderboard or list_runs for names).";
                string note; var rows = Setups.BuildDiffs(x, y, out note); bool real; var verdict = Setups.VerdictOf(x, y, out real);
                var sections = new List<object>(); D cur = null;
                foreach (var r in rows)
                {
                    if (r.Head) { cur = new D { ["section"] = r.Name, ["about"] = r.Sub, ["rows"] = new List<object>() }; sections.Add(cur); }
                    else if (cur != null) ((List<object>)cur["rows"]).Add(new D { ["what"] = r.Name, ["a"] = r.A, ["b"] = r.B, ["b_vs_a"] = r.Diff == "" ? null : r.Diff });
                }
                return new D { ["a"] = x.Key, ["b"] = y.Key, ["verdict"] = verdict, ["gap_is_real"] = real, ["summary"] = note, ["sections"] = sections };
            });
            Add("set_note", "Writes (or clears) the note of a setup: a line on what it changes or why it exists. It shows on the leaderboard, in Compare and on the share picture.", new[] { "setup:string:The setup's name (as on the leaderboard)", "note:string:The note; empty to clear" }, new[] { "setup" }, a =>
            {
                var r = RowOf(S(a, "setup")); if (r == null) return $"No setup '{S(a, "setup")}' (see leaderboard).";
                Data.SetNote(r.Mode, r.Key, S(a, "note") ?? ""); return new D { ["setup"] = r.Key, ["note"] = Data.Note(r.Mode, r.Key) };
            });
            Add("community_share", "Sends saved timed runs to the community board (runs from before the person said yes to sharing). Only fair runs go: the same rules as after each run. Leaves out archived setups unless archived=true.", new[] { "dry_run:boolean:Only list what would go and why the rest wouldn't", "archived:boolean:Also runs of archived setups", "build:string:Only this build", "runs:strings:Only these runs (labels)", "board_why:string:Why the runs' changed settings were changed, as a BOARD_WHY line: <SETTING>: <reason>; ... (shown with the * on the board)" }, null, a =>
            {
                if (!Community.On) return "Share my benchmark results is off (Settings, or ShareResults=1 in Settings.txt).";
                var arch = Data.Archived(); bool dry = B(a, "dry_run", false);
                var runs = RunsTable().Where(r => !r.Warm && (B(a, "archived", false) || !arch.Contains((r.Console == "series-s" ? "S" : "X") + "|" + r.Setup)) && (S(a, "build") == null || r.Build == S(a, "build"))).ToList();
                var only = Json.L(a, "runs").Select(Convert.ToString).ToList(); if (only.Count > 0) runs = runs.Where(r => only.Contains(r.Label)).ToList();
                var sent = new List<object>(); var skipped = new List<object>();
                foreach (var r in runs)
                {
                    var dir = Path.Combine(Lab.Export, Report.BuildName(r.Label), Report.RunName(r.Label));
                    var why = Community.Share(dir, r.Label, dry, S(a, "board_why"));
                    if (why != null) { skipped.Add(new D { ["run"] = r.Label, ["why"] = why }); continue; }
                    // (what the board's * will list for it: its changes from the build's defaults)
                    object changes = null; try { var rj = Json.Parse(U.Read(Path.Combine(dir, "run.json"))); if (S(a, "board_why") != null && rj is D rd) rd["board_why"] = S(a, "board_why"); changes = Community.Changes(rj, Community.OwnDefaults(Json.S(rj, "exe"))); } catch (Exception passed) { Diagnostics.Skipped(passed); }
                    sent.Add(new D { ["run"] = r.Label, ["fps"] = r.Fps, ["changes"] = changes });
                }
                if (!dry) { Community.SendPending(); foreach (D s in sent) s["now"] = Community.WhereItIs((string)s["run"]) ?? "refused by the board, or not sent"; }
                return new D { [dry ? "would_share" : "shared"] = sent, ["not_shared"] = skipped };
            });
            Add("archive_setup", "Hides a setup from the leaderboards (its results stay on the disk), or brings it back.", new[] { "setup:string:The setup's name", "archived:boolean:true to hide (default), false to bring it back" }, new[] { "setup" }, a =>
            {
                var r = RowOf(S(a, "setup")); if (r == null) return $"No setup '{S(a, "setup")}' (see leaderboard with archived=true).";
                bool want = B(a, "archived", true);
                if (r.Archived != want) Data.ToggleArchived(r.Mode, r.Key);
                return new D { ["setup"] = r.Key, ["archived"] = want };
            });
            Add("benchmark_again", "Runs a setup again with the settings of its last run, as the window's right-click 'Benchmark again': the new runs join the setup (more runs: a surer median and a known noise). They are not shared by themselves (community_share does that).", new[] { "setup:string:The setup's name", "runs:integer:How many more runs (default 1, at most 5)" }, new[] { "setup" }, a =>
            {
                var r = RowOf(S(a, "setup")); if (r == null) return $"No setup '{S(a, "setup")}' (see leaderboard).";
                int n = Math.Max(1, Math.Min(5, I(a, "runs", 1))), first = Setups.NextRun(r); var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff"); var labels = new List<string>();
                for (int i = 0; i < n; i++)
                {
                    var lines = Setups.AgainLines(r, first + i, $"Benchmark of {r.Build} again ({r.Key})", out var problem); if (lines == null) return problem; Setups.KeepHere(lines); if (LockedTest.Refused(lines) is string no) return $"Not queued: {no}.";
                    Data.Enqueue($"t{stamp}-{i + 1:D2}.txt", lines); labels.Add(lines[0]);
                }
                return new D { ["queued"] = labels, ["window_open"] = WindowOpen(), ["busy_in_the_background"] = Busy.List(), ["note"] = "Follow with wait_for_runs." };
            });
            Add("fair_ab_test", "The fair way to test a change, as the window's 'Fair A/B test': A and B are run again in turns (A, B, B, A, A, B, ...), so heat and background work hit both the same. The new runs join each setup; then what_differs or compare says whether the gap is real or noise, from this test's own runs once 3 a side are done. The runs are not shared.", new[] { "a:string:Setup A", "b:string:Setup B", "rounds:integer:How many times each is run (2 to 5; default: the Test Lab's setting, 3)" }, new[] { "a", "b" }, a =>
            {
                var x = RowOf(S(a, "a")); var y = RowOf(S(a, "b"));
                if (x == null || y == null) return $"Not found: {string.Join(", ", new[] { x == null ? S(a, "a") : null, y == null ? S(a, "b") : null }.Where(v => v != null))}.";
                if (x.Key == y.Key && x.Mode == y.Mode) return "A and B are the same setup: there is nothing to compare.";
                int rounds = Math.Max(2, Math.Min(5, I(a, "rounds", Lab.GetInt("AbRounds", 3, 2, 5))));
                var labels = Setups.QueueAb(x, y, rounds, out var problem, share: false); if (labels == null) return problem;
                return new D { ["queued"] = labels, ["rounds"] = rounds, ["about_minutes"] = Math.Round(rounds * new[] { x, y }.Sum(r => Setups.AgainLines(r, 1, "", out _) is { } l ? SpinLength.MinutesOf(l) : 6)), ["window_open"] = WindowOpen(), ["busy_in_the_background"] = Busy.List(), ["note"] = "Follow with wait_for_runs on these labels, then what_differs." };
            });
            Add("background_check", "The programs busy on this PC right now (4% of the processor or more): they make benchmark numbers lower and jumpier. The window warns about them before a benchmark.", null, null,
                a => { var b = Busy.List(); return new D { ["busy"] = b, ["quiet"] = b.Count == 0 }; });
        }
    }
}
