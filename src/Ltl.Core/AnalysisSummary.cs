// How one run was started, its Tracy capture, and the first things to read: the summary and the top findings.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static Ltl.Analysis;

namespace Ltl
{
    sealed partial class AnalysisRun
    {
        // How it was started.
        void HowItWasStarted()
        {
            var st = new List<string> { "| | |", "|---|---|", "| Launcher | " + (Json.S(run, "launcher") ?? "").Replace("best settings (was PLAY best build)", "The Test Lab's saved best settings").Replace("(its text)", "(settings read from the file)").Replace("(as it ran)", "(settings captured by running it)").Trim() + " " + Json.S(run, "launcher_arguments") + " |", "| Source | " + Json.S(run, "source") + " |", "| Commit | " + Json.S(run, "commit") + " |", "| Program | " + Json.S(run, "exe") + " |", "| Other programs using the CPU | " + Regex.Replace((Json.S(run, "background") ?? "").Replace("|", "/").Trim(), @"\s*\r?\n\s*-?\s*", "; ").TrimStart('-', ' ') + " |" };
            var ls = Json.L(run, "launcher_settings").Select(o => Convert.ToString(o)).ToList(); var es = Json.L(run, "extra_settings").Select(o => Convert.ToString(o)).ToList();
            Add("How it was started", $"{ls.Count} settings from the build's own launcher, {es.Count} added by the test.", null, st.Concat(es.Count > 0 ? new[] { "Test settings:" }.Concat(es) : new string[0]).Concat(ls.Count > 0 ? new[] { "", "Launcher settings:" }.Concat(ls) : new string[0]).ToList());
            foreach (var kv in new[] { Tuple.Create("windows", sys.Name + " settings that matter", ("Read only. A small " + sys.PageFile + " limits memory. 'Balanced' power can hold the CPU clock back. " + (sys.Name == "Windows" ? "Virtualization security costs a few percent of CPU." : "") + "")), Tuple.Create("built", "How it was built", "From the build's Cargo files. LTO, one codegen unit and target-cpu=native usually add a few percent.") })
            {
                var d0 = Json.At(run, kv.Item1) as Dictionary<string, object>; if (d0 != null && d0.Count > 0) Add(kv.Item2, kv.Item3, null, new[] { "| | |", "|---|---|" }.Concat(d0.Where(k => k.Key != "committed_now_gb" && k.Key != "ram_free_now_gb" && k.Key != "page_file_size_mb" && k.Key != "page_file_peak_use_mb").Select(k => $"| {Pretty(k.Key)} | {Tidy(k.Key, Val(k.Value)).Replace("|", "/")} |")).ToList());
            }
        }

        void LoadingPcAndPictures()
        {
            if (!string.IsNullOrEmpty(Json.S(run, "loading")) || !string.IsNullOrEmpty(Json.S(run, "shader_cache"))) Add("Loading and the shader cache", "", null, new List<string> { "| | |", "|---|---|", "| Loading | " + Json.S(run, "loading") + " |", "| Shader cache | " + (Json.S(run, "shader_cache") ?? "").Replace("|", "/") + " |" });
            var hw = Json.At(run, "pc") as Dictionary<string, object>;
            if (hw != null) Add("This PC at the time", "", null, new[] { "| | |", "|---|---|" }.Concat(hw.Select(k => $"| {Pretty(k.Key)} | {Val(k.Value)} |")).ToList());
            foreach (var shot in new[] { "screenshot-deck.jpg", "screenshot-end.jpg" }) if (Has(shot)) { Add(shot == "screenshot-deck.jpg" ? "The picture when the timing started" : "The picture when the timing ended", "", null, null); parts[parts.Count - 1].Chart = shot; }
        }

        // Tracy (deep runs).
        void Tracy()
        {
            var zones = Csv("tracy-self.csv"); bool own = zones.Count > 0; if (!own) zones = Csv("tracy-zones.csv");
            if (zones.Count > 0)
            {
                var z = zones.Select(r => Tuple.Create(r.Get("name") ?? "", U.D(r.Get("total_ns")) / 1e6)).Where(t => t.Item1 != "").GroupBy(t => t.Item1).Select(gp => Tuple.Create(gp.Key, gp.Sum(t => t.Item2))).ToList();
                BarChart(F("analysis-tracy.png"), own ? "Tracy sections (ms, own time)" : "Tracy sections (ms, total time)", z, "ms");
                var zt = new[] { (own ? "| Section | Own time (ms) | Calls | Mean own (ms) | Longest own (ms) |" : "| Section | Total (ms) | Calls | Mean (ms) | Longest (ms) |"), "|---|---|---|---|---|" }.Concat(zones.OrderByDescending(r => U.D(r.Get("total_ns"))).Take(40).Select(r => $"| {r.Get("name")} | {U.D(r.Get("total_ns")) / 1e6:0.0} | {r.Get("counts")} | {U.D(r.Get("mean_ns")) / 1e6:0.000} | {U.D(r.Get("max_ns")) / 1e6:0.00} |")).ToList();
                Add("Tracy: marked sections", "Marked code sections from the Tracy capture, over the whole run (loading included). " + (own ? "Own time: the time spent in the section itself, without the sections inside it, so the rows do not overlap. " : "Total time: a section includes the sections inside it, so rows overlap. ") + "For function samples and thread waits, open the capture in the Tracy profiler.", "analysis-tracy.png", zt);
                var gz = Csv("tracy-gpu.csv"); if (gz.Count > 0) Add("Tracy: the graphics card's sections", $"{gz.Count} card sections recorded (tracy-gpu.csv).", null, null);
                if (Has("tracy.md")) Add("Tracy: the capture's own summary", "", null, new[] { "```" }.Concat(Lines("tracy.md").Take(120)).Concat(new[] { "```" }).ToList());
            }
            // A Tracy capture without marked sections still has every thread's waits and the function samples.
            if (Has("tracy-capture-location.txt") && !parts.Any(p => p.Title.StartsWith("Tracy")))
            {
                var loc = U.Read(F("tracy-capture-location.txt")).Trim().Replace("Tracy capture: ", ""); double mb = File.Exists(loc) ? new FileInfo(loc).Length / 1048576.0 : 0;
                Add("Tracy capture", $"This run has a Tracy capture{(mb > 0 ? $" ({mb:0} MB)" : "")}. This build's code has no Tracy markers, so there are no section timings to show here. The capture still holds what every thread was doing, what it waited for and which functions the time went to: open it with the Tracy profiler button.", null, new List<string> { "| | |", "|---|---|", "| Capture file | " + loc + " |", "| Card sections recorded | " + Math.Max(0, Csv("tracy-gpu.csv").Count) + " |", "| Plot lines recorded | " + Math.Max(0, Csv("tracy-plots.csv").Count) + " |" });
            }
        }

        // The summary: what stands out, in plain words.
        void Summary()
        {
            var pts = new List<string>(); Func<string, object> J = k => json.ContainsKey(k) ? json[k] : null;
            var busiest = Csv("game-threads.csv").FirstOrDefault();
            var bn = Frames.Bottleneck(fr, c => Col(activity, c).Where(v => v != null).Select(v => v.Value).ToArray(), busiest == null ? null : busiest.Get("name") != "" ? busiest.Get("name") : "thread " + busiest.Get("thread_id"), busiest == null ? 0 : U.D(busiest.Get("average_pct_of_one_core")), CardWasFull());
            if (fr != null) pts.Add($"{U.D(Json.S(fr, "fps_median")):0.0} fps, 1% low {U.D(Json.S(fr, "fps_1pct_low")):0.0}." + (bn == null ? "" : $" Held back by: {bn[0]} ({bn[1]})."));
            if (bn != null) { json["bottleneck"] = bn[0]; json["bottleneck_evidence"] = bn[1]; }
            if (Has("note.txt")) { var note = U.Read(F("note.txt")).Trim(); if (note != "") { pts.Insert(0, "Note: " + note); json["note"] = note; } }
            if (U.Key(U.Lines(Lab.R((Json.S(run, "label") ?? "") + "-timed.txt")), "pc_locked") == "1") { json["pc_locked"] = true; pts.Add("The PC was locked during the timing: the locked screen can hold the game up about once a second. The usual fps is the game's own, but the 1% low and the stutters may not be."); }
            string desktopCard = Json.S(Json.At(run, "pc"), "desktop_gpu") ?? "", gameCard = U.Key(U.Lines(F("gpu-card.txt")), "name") is string drew && drew != "" ? drew : Json.S(Json.At(run, "pc"), "gpu") ?? "";
            if (desktopCard != "" && desktopCard != gameCard)
            {
                json["pictures_copied_over"] = desktopCard; double? shownPerS = Json.N(fr, "shown_per_s"), later = Json.N(fr, "until_shown_ms_median");
                pts.Add($"The game drew on {gameCard} and the desktop on {desktopCard}: every picture was copied across." + (shownPerS == null ? "" : $" {shownPerS:0} pictures a second reached the screen" + (later == null ? "." : $", each {later:0.0} ms after it was handed over.")) + " Compare it only with runs made the same way.");
            }
            if (Frames.Covered(fr)) pts.Add($"The game's window was covered or the screen was off: {U.D(Json.S(fr, "never_shown_pct")):0}% of the frames never reached the screen. The fps is still the game's own, but gaps of about a second in the recording are not real stutters.");
            if (activity.Count > 1) { double fmin = Col(activity, "ram_free_mb").Min() ?? 99999, hfa = Col(activity, "hard_page_faults_per_s").Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average(); if (fmin < 1024 && !Json.B(J("paging"), "short_of_ram")) pts.Add($"Only {fmin / 1024:0.0} GB of RAM was free and {hfa * 4 / 1024:0} MB a second was being paged in from disk: the PC is short of RAM for this build. Closing other programs should help."); }
            if (Json.B(J("shaders"), "still_warming_up")) pts.Add("Shaders were still being built while it was timed: the fps is lower than the build's real speed. Run it again.");
            if (Json.At(J("picture"), "like_for_like") is false) pts.Add("Not like for like: upscaling, frame generation or a smaller scene is in use.");
            if (Json.B(J("paging"), "short_of_ram")) pts.Add(("The PC was short of RAM: " + sys.Name + " was writing memory out to the " + sys.PageFile + " during the timing."));
            var mj = J("memory") as Dictionary<string, object>; if (mj != null && Json.N(mj, "windows_commit_limit_mb") > 0 && Json.N(mj, "windows_committed_peak_mb") / Json.N(mj, "windows_commit_limit_mb") >= 0.9) pts.Add((sys.Name + " came within 10% of its memory limit: a bigger " + sys.PageFile + " is needed for this build."));
            if (mj != null && Json.N(mj, "memory_stall_peak_pct") >= 10) pts.Add($"Programs waited for memory up to {Json.N(mj, "memory_stall_peak_pct"):0}% of the time: {sys.Name} was short of RAM. Closing other programs gives the game more.");
            if (mj != null && Json.N(mj, "game_growth_mb_per_min") > 300) pts.Add($"The game's memory kept growing ({Json.N(mj, "game_growth_mb_per_min") / 1024:0.0} GB a minute): a long session will run out.");
            foreach (var f in Noticed.Read(F("")).Where(f => f.Sure)) pts.Add(f.Words + (f.Proof == "" ? "" : " (" + f.Proof + ")"));
            if (json.ContainsKey("closed_because")) pts.Add("It closed: " + json["closed_because"] + ".");
            var tws = J("thread_waits") as List<object>; if (tws != null && tws.Count > 0) pts.Add($"Busiest thread: {(string.IsNullOrEmpty(Json.S(tws[0], "name")) ? "thread " + Json.S(tws[0], "thread_id") + " (the game's own code)" : Json.S(tws[0], "name"))}, running {Json.S(tws[0], "running_pct")}% of the time it was looked at.");
            if (frameParts.Count > 0) pts.Add($"Largest single part of the frame, by the build's log: {frameParts[0].Item1} ({frameParts[0].Item2:0.0} ms" + (frameMedianMs > 0 ? (frameParts[0].Item2 >= frameMedianMs * 0.95 ? ", about the whole frame" : $" of {frameMedianMs:0.0}") : "") + ").");
            var sp = new Part { Title = "Summary", Text = "", Table = pts.Select(x => "- " + x).ToList() };
            parts.Insert(0, sp); json["summary"] = pts;
        }

        // Top findings: the five largest measured costs of this run, in ms of a usual frame where it can be said so, each
        // with the part of this page that holds its evidence. The page to read first.
        void TopFindings()
        {
            var tf = new List<Tuple<double, string, string>>(); Func<string, object> Jt = k => json.TryGetValue(k, out var v) ? v : null;
            Func<object, string, double> num = (o, k) => o is Dictionary<string, object> d && d.TryGetValue(k, out var v) && v != null && U.TryD(Convert.ToString(v, U.Inv), out var x) ? x : 0;
            double tfMs = num(Jt("frames"), "frametime_median_ms"), secs = tfMs > 0 ? num(Jt("frames"), "frames") * tfMs / 1000 : 0;
            if (Jt("frame_anatomy") is object[] fa) foreach (var p in fa.OfType<Dictionary<string, object>>()) { string n = Convert.ToString(p["part"]); double v = num(p, "ms"); if (n.StartsWith("Card: waits") || n.StartsWith("Finished frame") || v <= 0) continue; tf.Add(Tuple.Create(v, $"{n}: {v:0.0} ms of a {tfMs:0.0} ms frame", "Frame anatomy")); }
            if (Jt("stutter_causes") is object[] sc && tfMs > 0) foreach (var p in sc.OfType<Dictionary<string, object>>().Take(2)) { double lost = num(p, "lost_ms"), per = secs > 0 ? lost / (secs * 1000 / tfMs) : 0; if (lost > 0) tf.Add(Tuple.Create(per, $"Stutters ({p["cause"]}): {lost:0} ms lost in all, {per:0.00} ms a frame", "What the stutter time was spent on")); }
            if (Jt("waits_between_threads") is object[] twt) foreach (var p in twt.OfType<Dictionary<string, object>>().Take(2)) tf.Add(Tuple.Create(num(p, "ms_per_frame"), $"{p["thread"]} waits {num(p, "ms_per_frame"):0.0} ms a frame for {p["waits_for"]}", "Who the game's threads wait for"));
            if (Jt("whose_code") is object[] wc && tfMs > 0) { double cpuMs = (Jt("frame_anatomy") as object[])?.OfType<Dictionary<string, object>>().Where(p => Convert.ToString(p["part"]).StartsWith("CPU: the game")).Select(p => num(p, "ms")).FirstOrDefault() ?? 0; foreach (var p in wc.OfType<Dictionary<string, object>>().Where(p => !Convert.ToString(p["owner"]).StartsWith("The game's")).Take(3)) { double v = cpuMs * num(p, "pct_of_game_cpu") / 100; if (v > 0) tf.Add(Tuple.Create(v, $"{p["owner"]}: {num(p, "pct_of_game_cpu"):0}% of the CPU time, about {v:0.0} ms of the CPU side's {cpuMs:0.0} ms", "Whose code is it")); } }
            if (Jt("slowest_code") is object[] slc) foreach (var p in slc.OfType<Dictionary<string, object>>().Take(1)) tf.Add(Tuple.Create(tfMs * num(p, "pct_of_game_cpu") / 100, $"Function {p["function"]}: {num(p, "pct_of_game_cpu"):0.0}% of the game's CPU time", "Slowest code by name"));
            var ct2 = Jt("compiled_while_timed"); if (num(ct2, "seconds") >= 2 && !Json.B(ct2, "looks_like_a_log")) tf.Add(Tuple.Create(tfMs * num(ct2, "seconds") / Math.Max(1, num(ct2, "of_seconds")), $"Shaders compiled in {num(ct2, "seconds"):0} of the timed seconds", "Shaders compiled while timed"));
            var top5 = tf.OrderByDescending(t => t.Item1).Take(5).ToList();
            if (top5.Count >= 2)
            {
                var p = new Part { Title = "Top findings", Text = "The largest measured costs of this run, the largest first. Each names the part of this page with its evidence. Costs overlap (the CPU side and the card work at the same time), so they do not add up to the frame.", Table = new[] { "| | Finding | Evidence under |", "|---|---|---|" }.Concat(top5.Select((t, i) => $"| {i + 1} | {t.Item2} | {t.Item3} |")).ToList() };
                parts.Insert(0, p); json["top_findings"] = top5.Select(t => (object)new Dictionary<string, object> { ["finding"] = t.Item2, ["evidence"] = t.Item3 }).ToArray();
            }
        }
    }
}
