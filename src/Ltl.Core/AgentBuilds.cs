// The tools for playing a build, its settings, and this PC.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    public static partial class Agent
    {
        static void DefineBuilds()
        {
            Add("play", "Starts a build for the person to play normally (not timed, their controller, their own save), as the window's Play button does. Queued tests wait until the game is closed. The window must be open.", new[] { "build:string:A build from the window's BUILD menu", "console:string:series-x (default) or series-s" }, new[] { "build" },
                a => AskedOfWindow("play", new D { ["build"] = S(a, "build"), ["console"] = S(a, "console") == "series-s" ? "series-s" : "series-x" }));
            Add("select_build", "Picks the build in the window's BUILD menu (what Play starts and Benchmark tests).", new[] { "build:string:A build in the BUILD menu" }, new[] { "build" }, a =>
            {
                if (WindowOpen() && !WindowIsRunner()) return $"asked ({AskWindow("select", new D { ["build"] = S(a, "build") })})";
                var k = Data.KnownBuilds().FirstOrDefault(x => x.Name == S(a, "build")); if (k == null) return $"No build '{S(a, "build")}' in the BUILD menu.";
                U.Write(Lab.R("selected-build.txt"), k.Dir); return $"The window is not open: it will start with {k.Name} picked.";
            });

            Add("build_settings", "The VICTORY_* settings a build understands, found in its source (name, and the comment above where it is read).", new[] { "build:string:A source build in the Builds folder", "filter:string:Part of the setting name" }, new[] { "build" }, a =>
            {
                var d = Path.Combine(Lab.Builds, S(a, "build")); var cr = Path.Combine(d, "crates"); if (!Directory.Exists(cr)) return $"No source build '{S(a, "build")}'.";
                var seen = new HashSet<string>(); var l = new List<D>(); var fl = S(a, "filter");
                foreach (var f in Directory.GetFiles(cr, "*.rs", SearchOption.AllDirectories))
                {
                    var lines = File.ReadAllLines(f);
                    for (int i = 0; i < lines.Length; i++) foreach (Match m in Regex.Matches(lines[i], "\"(VICTORY_[A-Z0-9_]+)\""))
                    {
                        var k = m.Groups[1].Value; if (seen.Contains(k) || (fl != null && k.IndexOf(fl, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                        var doc = new List<string>(); for (int j = i - 1; j >= Math.Max(0, i - 8); j--) { var t = lines[j].Trim(); var dm = Regex.Match(t, @"^(///?|//!)\s?(.*)$"); if (dm.Success) doc.Insert(0, dm.Groups[2].Value); else if (t != "") break; }
                        seen.Add(k); l.Add(new D { ["setting"] = k, ["where"] = $"{f.Substring(d.Length + 1)}:{i + 1}", ["note"] = string.Join(" ", doc) });
                    }
                }
                return l.OrderBy(x => (string)x["setting"]).ToList();
            });

            Add("build_settings_study", "How a build handles the common settings, read without running it: for frame generation, upscaler, resolution, frame cap, HDR, ray tracing and the like, the switch its program has and what the files it ships (its launcher's settings, scripts, option files) choose; whether it ships with frame generation on, and how tests turn it off; and what its last run said it started with. Page in Results\\Comparisons.", new[] { "build:string:A build in the Builds folder" }, new[] { "build" }, a =>
            {
                var n = S(a, "build"); var tree = Path.Combine(Lab.Builds, n); if (!Paths.In(tree, Lab.Builds) || !Directory.Exists(tree)) return $"No build '{n}' in {Lab.Builds} (see list_builds).";
                var eng = Engine.OfTree(tree); var exe = Engine.FindExe(tree); var rows = SettingsStudy.Of(tree, exe, eng.Env);
                var last = RunsTable().LastOrDefault(r => string.Equals(r.Build, n, StringComparison.OrdinalIgnoreCase) && File.Exists(Lab.R(r.Label + "-started-with.txt"))); var started = last == null ? new string[0] : U.Lines(Lab.R(last.Label + "-started-with.txt")).Where(x => x != "").ToArray();
                var dir = Path.Combine(Lab.Export, "Comparisons"); Directory.CreateDirectory(dir); var page = Path.Combine(dir, "settings-of-" + Safe(n) + ".md"); File.WriteAllLines(page, SettingsStudy.Page(n, exe, rows, string.Join(", ", started)));
                return new D { ["build"] = n, ["program"] = exe, ["prefix"] = eng.Env, ["page"] = page, ["frame_generation"] = SettingsStudy.FrameGeneration(rows[0], exe != null), ["last_run"] = last?.Label, ["last_run_started_with"] = started,
                    ["settings"] = SettingsStudy.ToJson(rows) };
            });

            Add("get_events", "The runner's event log (what started, finished, was recognised, redone, saved), newest last; the window's Events.", new[] { "count:integer:How many (default 100)", "filter:string:Only lines containing this" }, null, a =>
            {
                var fl = S(a, "filter"); var l = U.Tail(Lab.R("runner-events.txt"), 5000).Where(x => fl == null || x.Contains(fl)).ToList(); return l.Skip(Math.Max(0, l.Count - I(a, "count", 100))).ToList();
            });
            Add("hook_read", "What a running game with the Lab hook says about itself (hook\\SPEC.md): reads its block for a few seconds and returns the last reading: frames shown and the game's own, state (compiling, menu, world), the card's time by game phase, the heaviest kinds of card work and CPU jobs, plots and the last messages. pid: the game's process id (default: every running process with a block).", new[] { "pid:number:The game's process id", "seconds:number:How long to read (default 3)" }, null, a =>
            {
                var pids = a != null && Json.N(a, "pid") != null ? new[] { I(a, "pid", 0) } : System.Diagnostics.Process.GetProcesses().Select(p => p.Id).ToArray();
                var res = new List<object>();
                foreach (var pid in pids)
                    using (var r = HookReader.Open(pid, HookReader.Detail))
                    {
                        if (r == null) continue;
                        HookSnapshot last = null; var until = DateTime.UtcNow.AddSeconds(I(a, "seconds", 3));
                        while (DateTime.UtcNow < until) { last = r.Read() ?? last; System.Threading.Thread.Sleep(100); }
                        if (last == null) { res.Add(new D { ["pid"] = pid, ["build"] = r.Build, ["reading"] = "none yet" }); continue; }
                        Func<IEnumerable<HookEntry>, int, object> list = (es, n) => es.OrderByDescending(e => e.A).Take(n).Select(e => new D { ["name"] = e.Name, ["ms_a_frame"] = Math.Round(e.A, 3), ["count_a_frame"] = Math.Round(e.B, 2), ["longest_ms"] = Math.Round(e.C, 3), ["queue_or_phase"] = e.Extra }).ToList();
                        res.Add(new D
                        {
                            ["pid"] = pid, ["build"] = r.Build, ["period_ms"] = last.PeriodMs, ["presents"] = last.Presents, ["game_frames"] = last.GameFrames,
                            ["frame_ms_avg"] = Math.Round(last.FrameMsAvg, 2), ["frame_ms_max"] = Math.Round(last.FrameMsMax, 2),
                            ["state"] = string.Join(",", new[] { last.Compiling ? "compiling" : null, last.Menu ? "menu" : null, last.World ? "world" : null }.Where(x => x != null)),
                            ["phases"] = list(last.Phases, 40), ["work"] = list(last.Works, 25), ["cpu"] = list(last.Cpu, 25),
                            ["plots"] = last.Entries.Where(e => e.Kind == HookReader.PlotValue).Select(e => e.Name + " = " + e.A).ToList(),
                            ["messages"] = last.Messages.Select(m => m.Value).ToList(),
                        });
                    }
                return new D { ["games"] = res };
            });
            Add("gpu_cards","Every graphics card of this PC as the Test Lab sees it: maker, name, driver, memory, the ids Windows names it by (LUID, PCI bus), and a reading now (power and what kind, temperature, clocks, how busy, memory, fan). Runs read the card the game draws on.", null, null, a => new D { ["cards"] = Os.Cards.Describe() });
            Add("fps_limit", "Whether the fps of a recording were held at a limit (a cap or V-Sync), judged by its frames alone: held_at is the rate, or null. Give a frametimes.csv, a run's folder or a Play session's; the recording may come from any version. sure is true only where the card's work was recorded too (pc-activity.csv beside it) and shows room for more. Reads files only.", new[] { "path:string:The file or folder", "seconds:integer:How many held seconds it takes (10)" }, new[] { "path" },
                a => Noticed.InRecording(S(a, "path"), (int)(Json.N(a, "seconds") ?? 10)));
            Add("get_pc_info", "This PC's hardware and settings as the reports record them, and the Test Lab's folders; the window's This PC.", null, null, a => new D { ["hardware"] = Os.Pc.Hardware(), ["folders"] = Folders() });
        }
    }
}
