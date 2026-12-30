// What the build's own log says of one run (game-log.txt, game-warnings.txt): where a frame goes, shaders, the picture, shortcuts,
// complaints, and why a game that closed did.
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
        List<Tuple<string, double>> frameParts; double frameMedianMs;   // (the log's parts of a frame, the largest first; the usual frame, 0: not known)

        // The build's own log: where a frame goes, by every "N ms ..." it reports per frame (medians of the last 30 reports).
        void FrameParts()
        {
            var partsMs = new Dictionary<string, List<double>>(); var order = new List<string>();
            foreach (var l in info.Where(l => l.IndexOf("per frame", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var m0 = Regex.Match(l, @"INFO\s+([\w:]+):\s+(.*)$"); if (!m0.Success) continue;
                string body = m0.Groups[2].Value; string topic = Regex.Replace(Regex.Split(body, @"[:(]")[0], @"\s+", " ").Trim(); topic = Regex.Replace(topic, @"\d+(\.\d+)?", "#"); topic = Cap(topic); if (topic.Length > 70) topic = topic.Substring(0, 70);
                if (Regex.IsMatch(body, @"fps,? [\d.]+ ms/frame")) continue;   // (the window title repeated in the log: the frame itself, not a part of it)
                if (Regex.IsMatch(topic, @"(?i)per second|since the start")) continue;   // (a rate or a running total, not time inside one frame)
                foreach (Match m in Regex.Matches(body, @"(\d+(?:\.\d+)?) ms\b\s*((?:[a-z][\w'-]*\s*){0,9})"))
                {
                    var what = m.Groups[2].Value.Trim(); if (Regex.IsMatch(what, @"^(counted of|of the clock|of its clock)")) continue;   // (a thread's own bookkeeping, not a part of the frame)
                    var key = topic + (what != "" ? " › " + what : "");
                    if (!partsMs.TryGetValue(key, out var lst)) { partsMs[key] = lst = new List<double>(); order.Add(key); }
                    lst.Add(U.D(m.Groups[1].Value));
                }
            }
            frameParts = partsMs.Select(k => Tuple.Create(k.Key, Med(k.Value.Skip(Math.Max(0, k.Value.Count - 30))))).Where(t => t.Item2 >= 0.05).OrderByDescending(t => t.Item2).ToList();
            // A part longer than the frame itself is several threads' time added together: kept in the table, marked, and left out of the chart and the summary.
            frameMedianMs = fr != null && U.TryD(Json.S(fr, "frametime_median_ms"), out var fms) ? fms : 0;
            var summed = frameParts.Where(t => frameMedianMs > 0 && t.Item2 > frameMedianMs * 1.1).ToList(); frameParts = frameParts.Where(t => !summed.Contains(t)).ToList();
            if (frameParts.Count > 0)
            {
                BarChart(F("analysis-frame-parts.png"), "Frame parts from the build's log (ms)", frameParts, "ms");
                Add("Where a frame goes (the build's own log)", "The build's own per-frame timings, largest first. Parts on different threads overlap, so they don't add up.",
                    "analysis-frame-parts.png", new[] { "| Part of the frame | ms per frame |", "|---|---|" }.Concat(frameParts.Take(40).Select(t => $"| {t.Item1} | {t.Item2:0.00} |")).Concat(summed.Select(t => $"| {t.Item1} (several threads added together) | {t.Item2:0.00} |")).ToList());
                U.Write(F("frame-parts.csv"), "part,ms_per_frame\r\n" + string.Join("\r\n", frameParts.Select(t => "\"" + t.Item1.Replace("\"", "'") + "\"," + t.Item2.ToString("0.###", U.Inv))) + "\r\n");
                json["frame_parts_ms"] = frameParts.Take(40).ToDictionary(t => t.Item1, t => (object)Math.Round(t.Item2, 3));
            }
        }

        // Data moved per frame (every "N MB" the log reports per frame).
        void DataPerFrame()
        {
            var mbs = new Dictionary<string, List<double>>();
            foreach (var l in info.Where(l => l.IndexOf("per frame", StringComparison.OrdinalIgnoreCase) >= 0 && l.Contains(" MB")))
            {
                var m0 = Regex.Match(l, @"INFO\s+([\w:]+):\s+(.*)$"); if (!m0.Success) continue; string body = m0.Groups[2].Value; string topic = Regex.Replace(Regex.Replace(Regex.Split(body, @"[:(]")[0], @"\s+", " ").Trim(), @"\d+(\.\d+)?", "#"); topic = Cap(topic); if (topic.Length > 70) topic = topic.Substring(0, 70);
                if (Regex.IsMatch(body, @"fps,? [\d.]+ ms/frame")) continue;
                foreach (Match m in Regex.Matches(body, @"(\d+(?:\.\d+)?) MB\b\s*((?:[a-z][\w'-]*\s*){0,7})")) { if (m.Groups[2].Value.Trim() == "" || U.D(m.Groups[1].Value) > 1000) continue; var key = topic + " › " + m.Groups[2].Value.Trim(); if (!mbs.TryGetValue(key, out var lst)) mbs[key] = lst = new List<double>(); lst.Add(U.D(m.Groups[1].Value)); }
            }
            var mbp = mbs.Select(k => Tuple.Create(k.Key, Med(k.Value.Skip(Math.Max(0, k.Value.Count - 30))))).Where(t => t.Item2 >= 0.01).OrderByDescending(t => t.Item2).ToList();
            if (mbp.Count > 0)
            {
                BarChart(F("analysis-data-per-frame.png"), "Data moved per frame (MB)", mbp, "MB");
                Add("Data moved per frame (the build's own log)", "Copying memory is where these layers spend most time. Fewer MB per frame means shorter frames.", "analysis-data-per-frame.png", new[] { "| What is moved | MB per frame |", "|---|---|" }.Concat(mbp.Take(30).Select(t => $"| {t.Item1} | {t.Item2:0.00} |")).ToList());
                json["data_mb_per_frame"] = mbp.Take(30).ToDictionary(t => t.Item1, t => (object)Math.Round(t.Item2, 3));
            }
        }

        // Against the fastest build on this PC: the same parts side by side.
        void AgainstFastest()
        {
            try
            {
                string me = Json.S(run, "build"), best = null, bestDir = null; double bestFps = 0;
                foreach (var r in U.Csv(Path.Combine(Lab.Export, "results.csv")))
                {
                    if (Json.S(run, "method") == "RouteBench" || r.Get("method") == "RouteBench") continue;
                    var measurement = Json.At(run, "measurement");
                    var key = Json.S(measurement, "key");
                    if (measurement != null && string.IsNullOrEmpty(key)) continue;
                    if ((r.Get("workload") ?? "") != (key ?? "") || (r.Get("tool_set") ?? "") != (Json.S(run, "tool_set") ?? "")) continue;
                    if (r.Get("counted") != "True" || r.Get("build") == me || !U.TryD(r.Get("fps_median"), out var f0) || f0 <= bestFps) continue;
                    var d0 = Path.Combine(Lab.Export, r.Get("build"), r.Get("run")); if (r.Get("console") != Json.S(run, "console") || !File.Exists(Path.Combine(d0, "frame-parts.csv"))) continue;
                    bestFps = f0; best = r.Get("build") + " " + r.Get("run"); bestDir = d0;
                }
                if (bestDir != null && frameParts.Count > 0 && File.Exists(Path.Combine(bestDir, "frame-parts.csv")))
                {
                    var other = U.Csv(Path.Combine(bestDir, "frame-parts.csv")).ToDictionary(r => r.Get("part") ?? "", r => U.D(r.Get("ms_per_frame")));
                    var both = frameParts.Where(t => other.ContainsKey(t.Item1)).Select(t => new { t.Item1, Mine = t.Item2, Theirs = other[t.Item1], D = t.Item2 - other[t.Item1] }).OrderByDescending(x => Math.Abs(x.D)).Take(25).ToList();
                    if (both.Count > 0)
                    {
                        BarChart(F("analysis-vs-fastest.png"), $"Slower than {best} by (ms)", both.Where(x => x.D > 0).Select(x => Tuple.Create(x.Item1, x.D)).ToList(), "ms more");
                        Add($"Against the fastest other build on this PC ({best}, {bestFps:0.0} fps)", "The same log lines in both builds, biggest difference first. Positive: this run is slower there.", "analysis-vs-fastest.png",
                            new[] { "| Part of the frame | This run (ms) | Fastest (ms) | Difference (ms) |", "|---|---|---|---|" }.Concat(both.Select(x => $"| {x.Item1} | {x.Mine:0.00} | {x.Theirs:0.00} | {x.D:+0.00;-0.00} |")).ToList());
                    }
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }

        void LogTable()
        {
            if (logTable != null)
                Add("Everything the build's log counts", "Repeated log lines and the median of each number. Full list with early and late values in log-metrics.csv.", null, logTable);
        }

        // Shaders (pipelines) made per second.
        void ShadersBeingBuilt()
        {
            var pl = info.Select(l => Regex.Match(l, @"pipelines per second: ([\d.]+) used by the title for the first time.*?made ([\d.]+) that a draw")).Where(m => m.Success).ToList();
            if (pl.Count <= 3) return;
            var xs = Enumerable.Range(0, pl.Count).Select(i => (double)i).ToArray(); var made = pl.Select(m => (double?)U.D(m.Groups[2].Value)).ToArray(); var first = pl.Select(m => (double?)U.D(m.Groups[1].Value)).ToArray();
            LineChart(F("analysis-shaders.png"), "Shaders built per second", xs, new List<Tuple<string, double?[]>> { Tuple.Create("Made", made), Tuple.Create("First used by the game", first) }, "/s");
            double late = made.Skip(Math.Max(0, made.Length - 20)).Select(v => v.Value).Average(); bool warming = late >= 1;
            Add("Shaders being built", $"{late:0.0} shaders a second were still being built at the end." + (warming ? " Still warming up: the fps is below the build's real speed. Run it again." : " Warm when timed."), "analysis-shaders.png", null);
            json["shaders"] = new Dictionary<string, object> { ["made_per_s_at_the_end"] = Math.Round(late, 2), ["still_warming_up"] = warming };
        }

        // The picture: like for like?
        void Picture()
        {
            Func<string, string> line = key => { var l = log.FirstOrDefault(x => Regex.IsMatch(x, @"^\s*" + key + @"\s{2,}")); return l == null ? "" : Regex.Replace(l.Trim(), @"^\S+\s+", ""); };
            string disp = line("display"), ups = line("upscaling"), con = line("console");
            if (disp == "" && ups == "") return;
            var dm = Regex.Match(disp, @"(\d+)x(\d+).*?scene (\d+)x(\d+)"); bool known = dm.Success, native = !known || (dm.Groups[1].Value == dm.Groups[3].Value && dm.Groups[2].Value == dm.Groups[4].Value);
            bool dlss = Regex.IsMatch(ups, @"(?i)DLSS (on|active|enabled|quality|balanced|performance|dlaa)") && !Regex.IsMatch(ups, @"(?i)DLSS asked, not available");
            bool fsr = Regex.IsMatch(ups, @"(?i)FSR\s*\d*\s*(on|active|enabled|quality|balanced|performance|native|ultra)") && !Regex.IsMatch(ups, @"(?i)FSR asked, not available");
            bool xess = Regex.IsMatch(ups, @"(?i)XeSS\s*\d*\s*(on|active|enabled|quality|balanced|performance|native|ultra)") && !Regex.IsMatch(ups, @"(?i)XeSS asked, not available");
            bool upOn = dlss || fsr || xess; string upKind = dlss ? "DLSS" : fsr ? "FSR" : xess ? "XeSS" : "";
            bool fg = Regex.IsMatch(ups, @"(?i)frame generation (on|active|enabled|\dx)");
            var note = !known && !upOn && !fg ? "Not known: the build's log does not say how large the scene is drawn." : native && !upOn && !fg ? "Like for like: the scene is drawn at the display's size, with no upscaling and no generated frames." : "NOT like for like with a native run:" + (!native ? " the scene is drawn smaller than the display;" : "") + (upOn ? $" {upKind} upscaling is on;" : "") + (fg ? $" frame generation is on ({sys.Timer} counts generated frames too);" : "");
            string upRow = upOn ? $"| {(dlss ? "DLSS" : "Upscaling")} | {(dlss ? "On" : upKind + " on")} |" : Regex.IsMatch(ups, "(?i)DLSS asked, not available") ? "| DLSS | Asked for, but not available (no NVIDIA card, or its files are missing): off |" : "| Upscaling | Off |";
            Add("The picture (like for like?)", note, null, new List<string> { "| | |", "|---|---|", "| Display | " + Regex.Replace(disp, @",?\s*scene.*$", "").Replace("x", "×") + " |", "| Scene drawn at | " + (dm.Success ? dm.Groups[3].Value + "×" + dm.Groups[4].Value : "") + " |", upRow, "| Frame generation | " + (fg ? "On" : Regex.IsMatch(ups, "(?i)frame generation asked, not available") ? "Asked for, but its files are missing: off" : "Off") + " |", "| Console | " + (con != "" ? con : Json.S(run, "console")) + " |" });
            json["picture"] = new Dictionary<string, object> { ["display"] = disp, ["upscaling"] = ups, ["native"] = known ? native : null, ["dlss"] = dlss, ["fsr"] = fsr, ["xess"] = xess, ["frame_generation"] = fg, ["like_for_like"] = upOn || fg ? false : known ? native : null };
        }

        // Why a game that closed did.
        void WhyItClosed()
        {
            if (!result.Contains("closed by itself") && !result.Contains("not timed") && !Has("crash.txt")) return;
            var errs = log.Where(l => Regex.IsMatch(l, @"^Error:|panicked|\bERROR\b|refusing|DEVICE_REMOVED|DEVICE_HUNG|OUTOFMEMORY|out of memory|unhandled exception") && !l.Contains("BacktraceBreakpad")).ToList(); string last = errs.LastOrDefault() ?? ""; string all = string.Join("\n", errs);
            double memAtEnd = 0; { var mm = Csv("memory.csv"); foreach (var r0 in mm.Skip(Math.Max(0, mm.Count - 6))) { double l0 = U.D(r0.Get("windows_commit_limit_mb")); if (l0 > 0) memAtEnd = Math.Max(memAtEnd, 100 * U.D(r0.Get("windows_committed_mb")) / l0); } }
            if (memAtEnd >= 95 && !errs.Any(l => Regex.IsMatch(l, "unhandled exception|panicked|refusing|not a size"))) { errs.Clear(); all = "out of memory"; }
            string kind = Regex.IsMatch(all, "DEVICE_REMOVED|DEVICE_HUNG|device removed") ? "the graphics card's driver dropped the game (device removed)"
                : Regex.IsMatch(all, "(?i)OUTOFMEMORY|out of memory|commit") || result.Contains("out of memory") ? (memAtEnd >= 95 ? $"very likely out of memory: {sys.Name} had {memAtEnd:0}% of its memory limit committed in the last half minute, and the log shows no other error" : "out of memory")
                : Regex.IsMatch(all, "refusing to use") ? "the build refused a folder it was given (cache or game data inside its own folder)"
                : Regex.IsMatch(all, "not a size|not a value|unknown value|invalid value|cannot parse") ? "the build refused a setting's value"
                : Regex.IsMatch(all, "(?i)no such file|cannot find|not found") ? "a file the build needs is missing"
                : log.Any(l => Regex.IsMatch(l, @"unhandled exception 0x[0-9a-f]+ at victory-image")) ? "the game's own code crashed while running (not the translation layer's code). This happens now and then during loading: run it again"
                : Regex.IsMatch(all, "panicked") ? "the build's own code stopped (a panic)" : last != "" ? "an error in its log" : "no error in its log (closed without saying why)";
            // (crash.txt: what Windows itself recorded, the same for every build. Its cause comes before the log's.)
            var crashRec = Has("crash.txt") ? Lines("crash.txt") : null; var sure = crashRec != null ? Crash.Cause(string.Join("\n", crashRec)) : null; if (sure != null) kind = sure;
            if (crashRec != null) { errs = crashRec.Where(l => !l.StartsWith("likely cause:") && !l.StartsWith("crash record of")).Take(40).ToList(); json["crash_record"] = "crash.txt"; }
            Add("Why it closed", "Reason: " + kind + ".", null, errs.Count > 0 ? new[] { "```" }.Concat(errs.Skip(crashRec != null ? 0 : Math.Max(0, errs.Count - 6)).Select(e => e.Length > 300 ? e.Substring(0, 300) + " …" : e)).Concat(new[] { "```" }).ToList() : null);
            json["closed_because"] = kind; json["last_errors"] = errs.Skip(Math.Max(0, errs.Count - 6)).ToArray();
        }

        // Shortcuts and slowest shader builds, from the build's own log (every larp-family build writes the same wording).
        // Fallback counter: a build that quietly takes a simpler or slower path. Hand-written replacement shaders are
        // not counted (the owner: fine when accurate); only what is dropped, skipped, not supported or replaced by a slower way.
        void Shortcuts()
        {
            if (!Has("game-log.txt")) return;
            var shortcuts = new[] {
                new { Re = @"(?i)does not translate.*draws are dropped|draws are dropped", Kind = "Picture", What = "A shader the build cannot translate: the draws that use it are left out" },
                new { Re = @"(?i)dropped per frame: [1-9]\d* without a host pipeline", Kind = "Picture", What = "Draws left out for a frame while their pipeline was still being made (pop-in)" },
                new { Re = @"(?i)prologue differs, skipped", Kind = "Speed", What = "A speed-up hook not applied (the game's code there differs): the slower original runs" },
                new { Re = @"(?i)\bfallbacks=[1-9]|\bfalls? back\b|\bfalling back\b|\bfell back\b", Kind = "Speed", What = "A faster way given up for a fallback" },
                new { Re = @"(?i)is not allowed.*\busing\b|not supported|(?<!\b0 )unsupported(?!\w|\s*[:=]\s*0\b)", Kind = "Setting", What = "A setting or feature not supported here: something else is used" },
                new { Re = @"(?i)running without(?! (?:errors?|problems?|issues?|warnings?)\b)|\bwithout it\b", Kind = "Setting", What = "A part the build looked for is missing: it runs without it" },
                new { Re = @"(?i)\b(simplified|approximat\w+|lower quality|reduced quality)\b", Kind = "Picture", What = "A simplified or approximate way of drawing" },
            };
            var hits = new List<string[]>(); var counted = new HashSet<int>();   // (a line counts once, for the first kind it fits)
            foreach (var s in shortcuts)
            {
                var hi = Enumerable.Range(0, log.Length).Where(i => !counted.Contains(i) && Regex.IsMatch(log[i], s.Re) && !Regex.IsMatch(log[i], @"(?i)\bmovies?\b")).ToList(); if (hi.Count == 0) continue;
                foreach (var i in hi) counted.Add(i); var hl = hi.Select(i => log[i]).ToList();
                var ex = Regex.Replace(Regex.Replace(hl[0], @"^\S+\s+(INFO|WARN|ERROR|DEBUG)\s+", ""), @"\s+", " ").Trim(); if (ex.Length > 140) ex = ex.Substring(0, 140) + "...";
                hits.Add(new[] { s.Kind, s.What, hl.Count.ToString(), ex.Replace("|", "/") });
            }
            var ft = new List<string> { "| Kind | What the build did | Times in the log | Example line |", "|---|---|---|---|" }; foreach (var h in hits) ft.Add($"| {h[0]} | {h[1]} | {h[2]} | {h[3]} |");
            Add("Shortcuts the build took (fallback counter)", hits.Count == 0 ? "The build's log names no dropped draws, skipped speed-ups, fallbacks or unsupported settings in this run. Hand-written replacement shaders are not counted: they are fine when they draw the same picture." : $"The build's own log names {hits.Count} kind(s) of shortcut in this run. \"Picture\" ones can change what is drawn (compare the screenshots); \"Speed\" ones run a slower way; \"Setting\" ones mean something asked for was not used. Hand-written replacement shaders are not counted: they are fine when they draw the same picture.", null, hits.Count == 0 ? null : ft);
            json["shortcuts"] = hits.Select(h => (object)new Dictionary<string, object> { ["kind"] = h[0], ["what"] = h[1], ["times"] = int.Parse(h[2]), ["example"] = h[3] }).ToArray();
        }

        // Slowest shaders to build: "a making took long ms=N ... shaders=[stage HASH, ...]"; asked=true: the game was waiting for it (a hitch).
        void SlowestShaders()
        {
            var mk = log.Select(l => Regex.Match(l, @"took long\b(?=.*?\bms=(\d+(?:\.\d+)?))(?=(?:.*?\basked=(true|false))?)(?=.*?\bshaders=\[([^\]]*)\])")).Where(m => m.Success).ToList();
            if (mk.Count == 0) return;
            var bySh = new Dictionary<string, double[]>();
            foreach (var m in mk) foreach (var sh in m.Groups[3].Value.Split(',').Select(x => x.Trim()).Where(x => x != ""))
            { if (!bySh.TryGetValue(sh, out var v)) bySh[sh] = v = new double[4]; double msv = U.D(m.Groups[1].Value); v[0]++; v[1] += msv; v[2] = Math.Max(v[2], msv); if (m.Groups[2].Value == "true") v[3]++; }
            var top = bySh.OrderByDescending(x => x.Value[2]).Take(12).ToList(); if (top.Count > 0) { int askedN = mk.Count(m => m.Groups[2].Value == "true");
            var st2 = new List<string> { "| Shader (stage and hash) | Slowest build (ms) | Builds that took long | All of them (ms) | The game waited for it |", "|---|---|---|---|---|" };
            foreach (var x in top) st2.Add($"| {x.Key} | {x.Value[2]:0} | {x.Value[0]:0} | {x.Value[1]:0} | {x.Value[3]:0} |");
            Add("Slowest shaders to build", $"{mk.Count} pipeline builds took long in this run ({askedN} while the game waited for one, which is a hitch). The slowest: {top[0].Key}, {top[0].Value[2]:0} ms. Hashes are the game's own shaders, the same in every build, so the same slow shader can be compared between builds.", null, st2);
            json["slowest_shaders"] = top.Select(x => (object)new Dictionary<string, object> { ["shader"] = x.Key, ["slowest_ms"] = Math.Round(x.Value[2]), ["times_long"] = (int)x.Value[0], ["game_waited"] = (int)x.Value[3] }).ToArray(); }
        }

        // What the build complained about.
        // Warnings grouped by what they say (the build repeats one message with different numbers).
        void Warnings()
        {
            var groups = new Dictionary<string, int>(); var orderW = new List<string>();
            foreach (var l in Has("game-warnings.txt") ? Lines("game-warnings.txt") : new string[0])
            {
                var m = Regex.Match(l, @"^\s*(\d+)x\s+(.*)$"); if (!m.Success) continue; string msg = m.Groups[2].Value;
                msg = Regex.Replace(msg, @"^(WARN|ERROR)\s+[\w:]+:\s*", x => x.Groups[1].Value == "ERROR" ? "Error: " : ""); msg = Regex.Replace(msg, @"\s+\w+=.*$", ""); msg = Regex.Replace(msg, @"\s*[:;(]\s*$", "").Trim(); if (msg.Length > 150) msg = msg.Substring(0, 150) + "..."; msg = Cap(msg);
                if (!groups.ContainsKey(msg)) { groups[msg] = 0; orderW.Add(msg); } groups[msg] += int.Parse(m.Groups[1].Value);
            }
            if (groups.Count > 0) Add("The build's warnings and errors", "Grouped by message, most frequent first. Full log: game-log.txt.", null, new[] { "| Message | Times |", "|---|---|" }.Concat(groups.OrderByDescending(k => k.Value).Take(20).Select(k => $"| {k.Key.Replace("|", "/")} | {k.Value} |")).ToList());
        }
    }
}
