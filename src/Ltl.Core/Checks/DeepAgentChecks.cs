using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    static class DeepAgentChecks
    {
        static void Is(bool ok, string what) { if (!ok) throw new Exception(what); }
        static string Text(object answer) => answer as string ?? Json.Write(answer, false);
        // The labels queued now, in the order the runner takes them.
        static List<string> Queue() => Lab.QueueFiles(Lab.Queue).OrderBy(Path.GetFileName, StringComparer.Ordinal).Select(U.First).ToList();

        internal static void Run(Action<string, Action> step)
        {
            // A queue, builds and results of its own, taken away again.
            string id = "da" + Guid.NewGuid().ToString("N").Substring(0, 8), build = Path.Combine(Lab.Builds, id), sum = Lab.R("summary.csv"), were = File.Exists(sum) ? File.ReadAllText(sum) : null;
            var kept = Queue();
            string Bench(string more) => Text(Agent.Ask("queue_benchmark", "{\"build\":\"" + id + "\"," + more + "}"));
            void Clear() { Agent.Ask("cancel_queued", "{\"label\":\"" + id + "\"}"); foreach (var l in Queue().Except(kept)) Agent.Ask("cancel_queued", "{\"label\":\"" + l + "\"}"); }
            Directory.CreateDirectory(build);
            try
            {
                step("agent: a queued benchmark is one the runner takes and saves", () =>
                {
                    Is(Bench("\"name\":\"\u65e5\u672c\"").Contains("needs letters"), "a name of no letters was taken");
                    Bench("\"name\":\"" + id + "-v1.0.\",\"why\":\"one\\ntwo\",\"features\":\"a,\\nb\"");
                    var files = Lab.QueueFiles(Lab.Queue).Select(U.Lines).Where(l => l[0].StartsWith(id)).ToList();
                    Is(files.Count == 2 && files.All(l => QueueCheck.Problems(l).Count == 0 && Report.BuildName(l[0]) == id + "-v1.0"), "queued: " + string.Join(" / ", files.Select(l => string.Join(", ", l))));
                    Clear();
                    // (a setting of the build's own that the Lab does not know goes in as it is, as in queue_test; Shadder Native 1, 1 Jan 2027)
                    Bench("\"settings\":{\"ZZTOP_NATIVE_ONLY\":\"1\"}"); Is(Lab.QueueFiles(Lab.Queue).Select(U.Lines).Any(l => l[0].StartsWith(id) && l.Contains("ZZTOP_NATIVE_ONLY=1")), "a setting of the build's own was refused");
                    Is(Bench("\"settings\":{\"TIMD\":\"1\"}").Contains("Not a game setting"), "a typo was taken");
                    Clear();
                });
                step("agent: first in the queue is first, and only the setup named is cancelled", () =>
                {
                    Bench("\"name\":\"" + id + "\""); File.Move(Lab.QueueFiles(Lab.Queue).First(f => U.First(f) == id + "-warm"), Path.Combine(Lab.Queue, "0-01-" + id + ".txt"));   // (dragged to the top in the window)
                    Bench("\"name\":\"" + id + "-dlss\",\"warmup\":false"); Bench("\"name\":\"" + id + "-fsr\",\"warmup\":false,\"first\":true");
                    Is(Queue()[0] == id + "-fsr-r1", "first: " + string.Join(", ", Queue()));
                    Agent.Ask("prioritize", "{\"label\":\"" + id + "-dlss\"}"); Is(Queue()[0] == id + "-dlss-r1", "moved to the front: " + string.Join(", ", Queue()));
                    Agent.Ask("cancel_queued", "{\"label\":\"" + id + "\"}"); Is(!Queue().Contains(id + "-r1") && !Queue().Contains(id + "-warm") && Queue().Contains(id + "-dlss-r1"), "cancelled one setup, left: " + string.Join(", ", Queue()));
                    Agent.Ask("cancel_queued", "{\"label\":\"" + id + "\"}"); Is(!Queue().Any(l => l.StartsWith(id)), "a set by its name");
                    Is(!(Agent.Ask("cancel_queued", "{}") is D), "cancelled nothing without a word");
                });
                step("agent: waiting for no run at all is not told as all finished", () =>
                    Is(!Text(Agent.Ask("wait_for_runs", "{\"labels\":[]}")).Contains("all_finished"), "no names, and they are all finished"));
                step("agent: one file to share a run holds no folder of the person and no gamertag", () =>
                {
                    string l = id + "-share-r1", dir = Path.Combine(Lab.Export, Report.BuildName(l), Report.RunName(l)), me = Path.DirectorySeparatorChar + Environment.UserName + Path.DirectorySeparatorChar, zip = null;
                    try
                    {
                        U.Write(Lab.R(l + "-switches.txt"), "TIMED=44\r\nVICTORY_GAMERTAG=Zanzibar\r\n"); U.Write(Path.Combine(dir, "run.json"), Json.Write(new D { ["extra_settings"] = new List<object> { "VICTORY_GAMERTAG=Zanzibar", "VICTORY_FOLDER=" + me + "x" } }));
                        U.Write(Path.Combine(dir, "game-warnings.txt"), "hello Zanzibar"); var o = Agent.Ask("export_run", "{\"label\":\"" + l + "\"}") as D; Is(o != null, "no file"); zip = Json.S(o, "file");
                        using (var z = System.IO.Compression.ZipFile.OpenRead(zip)) foreach (var e in z.Entries) using (var r = new StreamReader(e.Open())) { var t = r.ReadToEnd(); Is(t != "" && !t.Contains("Zanzibar") && !t.Contains(Json.Write(me, false).Trim('"')), e.Name + ": " + t); }
                        var bundle = string.Join("\n", DiagnosticBundle.Prepare(l, true).Values); Is(bundle.Contains("hello") && !bundle.Contains("Zanzibar"), "the diagnostic bundle: " + bundle);
                    }
                    finally { if (zip != null) File.Delete(zip); File.Delete(Lab.R(l + "-switches.txt")); if (Directory.Exists(Path.GetDirectoryName(dir))) Directory.Delete(Path.GetDirectoryName(dir), true); }
                });
                step("agent: an exploration is queued whole or not at all", () =>
                {
                    string Explore(string values) => Text(Agent.Ask("explore_setting", "{\"build\":\"" + id + "\",\"setting\":\"VICTORY_SCALE\",\"name\":\"" + id + "\",\"runs\":1,\"values\":[" + values + "]}"));
                    Is(Explore("\"0.5 x\",\"0.5-x\"").Contains("same name") && !Queue().Any(l => l.StartsWith(id)), "half queued");
                    Explore("\"fsr3-quality\",\"fsr3\""); Is(Queue().Count(l => l.StartsWith(id)) == 4, "queued: " + string.Join(", ", Queue())); Clear();
                });
                step("agent: a call cut off or out of the Lab's folders is refused", () =>
                {
                    foreach (var cut in new[] { "{\"build\":\"" + id + "\",\"name\":\"x\",\"runs\":", "{\"all\":true", new string('[', 100000) }) { bool no = false; try { Agent.Ask("queue_benchmark", cut); } catch (Exception) { no = true; } Is(no, "ran: " + cut.Substring(0, 10)); }
                    foreach (var (tool, call) in new[] { ("queue_benchmark", "{\"build\":\"../..\"}"), ("note_run", "{\"label\":\"../../x\",\"note\":\"n\"}"), ("get_analysis", "{\"build\":\"a\",\"run\":\"..\"}") })
                        Is(Text(Agent.Ask(tool, call)).Contains("not a path"), tool);
                });
                step("agent: waiting ends when nothing more will come", () =>
                {
                    U.Write(Lab.R(id + "-lost-status.txt"), "not saved: its result could not be written: disk full");
                    try
                    {
                        Is(Json.B(Agent.Ask("wait_for_runs", "{\"labels\":[\"" + id + "-lost\"],\"timeout_seconds\":0}"), "all_finished"), "a run not saved is waited for");
                        Is((Json.S(Agent.Ask("wait_for_runs", "{\"labels\":[\"" + id + "-typo\"],\"timeout_seconds\":0}"), "not_there") ?? "").Contains("typo"), "a test that is not there is waited for in silence");
                    }
                    finally { File.Delete(Lab.R(id + "-lost-status.txt")); }
                });
                step("agent: the Play scorecard's frame time, from that build's own log", () =>
                {
                    string mine = Lab.R(Path.Combine("play", id + "-20260101-100000.log")), other = Lab.R(Path.Combine("play", id + "-rc2-20260101-110000.log"));
                    try
                    {
                        U.Write(mine, "Play: x\n99th 16.7\n"); U.Write(other, "Play: y\n99th 30.2\n"); File.SetLastWriteTimeUtc(mine, DateTime.UtcNow.AddHours(-1));
                        var said = Text(Agent.Ask("get_play_log", "{\"build\":\"" + id + "\"}")); Is(said.Contains("median 16.7 ms, worst 16.7 ms"), said);
                    }
                    finally { File.Delete(mine); File.Delete(other); }
                });
                step("agent: other calls are answered while one waits for tests, and a wait can be taken back", () =>
                {
                    string Call(int n, string tool, string args) => "{\"jsonrpc\":\"2.0\",\"id\":" + n + ",\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":" + args + "}}";
                    // (a test in the queue, so the wait has something to wait for)
                    var queued = Path.Combine(Lab.Queue, "zz-" + id + "-w.txt"); U.Write(queued, id + "-w\nWHY=x\n");
                    try
                    {
                        string wait = "{\"labels\":[\"" + id + "-w\"],\"timeout_seconds\":"; var said = new StringWriter(); var watch = System.Diagnostics.Stopwatch.StartNew();
                        Agent.Serve(new StringReader(string.Join("\n", Call(1, "wait_for_runs", wait + "600}"), Call(2, "wait_for_runs", wait + "1}"), Call(3, "list_comparisons", "{}"),
                            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":1}}")), said);
                        var ids = said.ToString().Split('\n').Where(x => x.Trim() != "").Select(x => Json.N(Json.Parse(x), "id")).ToList();
                        Is(ids.Count == 2 && ids[0] == 3 && ids[1] == 2 && watch.Elapsed.TotalSeconds < 60, $"answers {string.Join(", ", ids)} after {watch.Elapsed.TotalSeconds:0} s");
                    }
                    finally { File.Delete(queued); }
                });
                step("agent: the Lab's own work folders are no builds", () =>
                {
                    var own = Path.Combine(Lab.Builds, "_" + id); Directory.CreateDirectory(own);
                    try { Is(!Text(Agent.Ask("list_builds", "{}")).Contains("_" + id), "listed as a build"); } finally { Directory.Delete(own); }
                });
                step("agent: preflight knows what the Lab does by itself", () =>
                {
                    var dir = Path.Combine(build, "queue"); U.Write(Path.Combine(build, "victory"), "VICTORY_FRAME_GENERATION");
                    U.Write(Path.Combine(dir, "a.txt"), $"{id}-a\nWHY=x\nREPO={build}\nTIMED=20\nVICTORY_MOD={Path.Combine(build, "gone.bin")}\n"); U.Write(Path.Combine(dir, "b.txt"), $"{id}-b\nREPO={build}-new\nFETCH=https://example.invalid/x.zip\nTIMED=20\n");
                    var said = Text(Json.At(Agent.Ask("preflight", Json.Write(new D { ["folder"] = dir })), "problems"));
                    Is(said.Contains("gone.bin") && !said.Contains("FRAME_GENERATION") && !said.Contains("-new"), said); foreach (var (v, i) in new[] { ("1", "a"), ("2", "b") }) U.Write(Path.Combine(dir, i + ".txt"), $"{id}-{i}\nWHY=Settings explorer: VICTORY_X={v}\nREPO={build}\nVICTORY_X={v}\n");
                    said = Text(Json.At(Agent.Ask("preflight", Json.Write(new D { ["folder"] = dir })), "problems")); Is(!said.Contains("like for like"), said); Directory.Delete(dir, true);
                });
                step("agent: boards, the report and the guard say the same of the same runs", () =>
                {
                    void Saved(string b, string label, double fps, string tools)
                    {
                        var dir = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)); var fr = new D { ["fps_median"] = fps, ["fps_average"] = fps, ["fps_1pct_low"] = fps * 0.8, ["frametime_median_ms"] = 1000 / fps };
                        U.Write(Path.Combine(dir, "run.json"), Json.Write(new D { ["result_schema"] = 1, ["label"] = label, ["build"] = Report.BuildName(label), ["run"] = Report.RunName(label), ["benchmark_build"] = b, ["counted"] = true, ["console"] = "Series X", ["method"] = FrameTimer.Name, ["started"] = $"2026-01-01T10:{(int)fps:00}:00",
                            ["tool_set"] = tools, ["measurement"] = new D { ["key"] = "world/30" }, ["frames"] = fr, ["result"] = "done" }));
                        U.Write(Path.Combine(dir, "analysis.json"), Json.Write(new D { ["frames"] = fr })); U.Write(Lab.R(label + "-switches.txt"), $"REPO={build}\nARGS=--console series-x\nVICTORY_X=1\n");
                        U.Append(sum, $"{label},10:00,0,{U.F(fps, "0.0")},0,0,0,0,0,0,0,done");
                    }
                    var plain = RunTools.Plain; if (were == null) U.Write(sum, "label,when,world_rows,fps,ms_per_frame,frame_ms_max,gpu_ms,cpu_prepare_ms,copyback_ms,dropped,tables_refused,result\r\n");
                    Saved(id + "x", id + "x-r1", 50, plain); Saved(id + "x", id + "x-r2", 58, plain); Saved(id + "y", id + "y-r1", 54, plain);
                    Saved(id + "x", id + "x-fg", 99, plain == "" ? RunTools.GenFrames : plain + " + " + RunTools.GenFrames);
                    Saved(id + "z", id + "z-a", 40, plain); Saved(id + "z", id + "z-b", 44, plain);
                    var used = Json.At(Agent.Ask("best_of_builds", "{\"builds\":[\"" + id + "x\",\"" + id + "y\",\"" + id + "z\"]}"), "runs_used") as D;
                    Is(used != null && (string)used[id + "x"] == id + "x-r2", "made-up frames among real ones: " + Json.Write(used, false));
                    var row = Json.L(Json.Parse(Text(Agent.Ask("leaderboard", "{\"search\":\"" + id + "z\"}"))), "series-x");
                    Is(row.Count == 1 && Json.S(row[0], "setup") == id + "z" && Json.N(row[0], "median_fps") == 42, "repeats named by hand: " + Json.Write(row, false));
                    Is(Text(Agent.Ask("compare", "{\"a\":\"" + id + "z\",\"b\":\"" + id + "x\"}")).Contains("\"verdict\""), "the board's own name not found");
                    Is(Report.OfRuns(new object[] { 50.0, null, "60" }) == 55, "Report.md against the board");
                    Is(Guard.AverageOf(new[] { "30", null, "36" }) == 33, "the guard against the board");
                    // (a note on the older run does not make it the newest)
                    U.Write(Path.Combine(Lab.Export, id + "x", "r1", "note.txt"), "n"); Is(Text(Agent.Ask("get_analysis", "{\"build\":\"" + id + "x\"}")).Contains("Folder: " + Path.Combine(Lab.Export, id + "x", "r2")), "not the newest run");
                    var exe = Path.Combine(build, "victory"); var own = Path.Combine(Lab.Export, id + "y", "r1", "run.json"); var j = (D)Json.Parse(File.ReadAllText(own)); j["source"] = "https://github.com/a/b"; j["exe"] = exe; U.Write(own, Json.Write(j));
                    U.Write(Path.Combine(build, "nvngx_dlss.dll"), "x"); Is(DeepView.DlssOf(id + "y-r1").ContainsKey("DLSS"), "no DLSS files for a downloaded build");
                });
            }
            finally
            {
                Clear(); if (were == null) File.Delete(sum); else File.WriteAllText(sum, were); Data.SetHandRepeats(null);
                Directory.Delete(build, true); foreach (var f in Directory.GetFiles(Lab.Results, id + "*")) File.Delete(f);
                foreach (var d in Directory.GetDirectories(Lab.Export, id + "*")) Directory.Delete(d, true);
                foreach (var d in new[] { "queue-cancelled" }) if (Directory.Exists(Lab.R(d))) foreach (var f in Directory.GetFiles(Lab.R(d), "*.txt").Where(f => U.First(f).StartsWith(id))) File.Delete(f);
            }
        }
    }
}
