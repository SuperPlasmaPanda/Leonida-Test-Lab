// One run's memory and loading: memory.csv, the memory columns of pc-activity.csv, and the states the Lab saw (states.csv).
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
        // Memory through the whole run.
        void Memory()
        {
            var mem = Csv("memory.csv"); if (mem.Count <= 1) return;
            var xs = mem.Select(r => U.D(r.Get("time_s"))).ToArray(); Func<string, double?[]> gb = c => Col(mem, c).Select(v => v / 1024).ToArray();
            LineChart(F("analysis-memory.png"), "Memory through the run (GB)", xs,
                new List<Tuple<string, double?[]>> { Tuple.Create("Game, committed", gb("game_committed_mb")), Tuple.Create("Game, in RAM", gb("game_in_ram_mb")), Tuple.Create(sys.Name + ", committed", gb("windows_committed_mb")), Tuple.Create(sys.Its + " commit limit", gb("windows_commit_limit_mb")), Tuple.Create("Free RAM", gb("ram_free_mb")) }, "GB");
            double? stall = Col(mem, "memory_stall_pct").Max();   // (Linux only: how much of 10 s programs waited for memory)
            double gPeak = Col(mem, "game_committed_mb").Max() ?? 0, sPeak = Col(mem, "windows_committed_mb").Max() ?? 0, lim = Col(mem, "windows_commit_limit_mb").Max() ?? 0, freeMin = Col(mem, "ram_free_mb").Min() ?? 0;
            // Growth is judged over the last third of the run only (loading always grows), and only when that is half a minute or more.
            var dk = Regex.Match(Json.S(run, "loading") ?? "", @"on the deck at (\d+) s"); double fromS = dk.Success ? U.D(dk.Groups[1].Value) + 10 : double.MaxValue;
            int gi = Array.FindIndex(xs, x => x >= fromS); if (gi < 0) gi = mem.Count - 1; double g0 = U.D(mem[gi].Get("game_committed_mb")), g1 = U.D(mem[mem.Count - 1].Get("game_committed_mb")); double span = xs[xs.Length - 1] - xs[gi]; double mins = Math.Max(0.1, span / 60); if (span < 60) g1 = g0;
            var txt = $"Game {gPeak / 1024:0.0} GB · {sys.Name} {sPeak / 1024:0.0} of {lim / 1024:0.0} GB ({(lim > 0 ? 100 * sPeak / lim : 0):0}% of its limit) · free RAM down to {(freeMin < 1024 ? freeMin.ToString("0") + " MB" : (freeMin / 1024).ToString("0.0") + " GB")}."
                + (lim > 0 && sPeak / lim >= 0.9 ? (" Nearly out of memory: a bigger " + sys.PageFile + " gives more room.") : "") + (freeMin < 1024 ? (" Under 1 GB of RAM free: " + sys.Name + " was paging, which makes frames uneven.") : "")
                + (stall >= 10 ? $" Programs waited for memory up to {stall:0}% of the time: {sys.Name} was short of RAM, which makes frames uneven." : "");
            Add("Memory", txt, "analysis-memory.png", new List<string> { "| | |", "|---|---|", $"| Game committed, highest | {gPeak / 1024:0.00} GB |", $"| Game memory growth once in the game | {(span < 60 ? "needs a minute in the game to tell" : ((g1 - g0) / 1024 / mins).ToString("0.00", U.Inv) + " GB a minute")} |", $"| {sys.Name} committed, highest | {sPeak / 1024:0.00} GB |", $"| {sys.Its} commit limit | {lim / 1024:0.00} GB |", $"| Free RAM, lowest | {(freeMin < 1024 ? freeMin.ToString("0") + " MB" : (freeMin / 1024).ToString("0.00") + " GB")} |" }.Concat(stall == null ? new string[0] : new[] { $"| Time programs waited for memory, highest (of 10 s) | {stall:0.#}% |" }).ToList());
            json["memory"] = new Dictionary<string, object> { ["memory_stall_peak_pct"] = stall, ["game_committed_peak_mb"] = gPeak, ["windows_committed_peak_mb"] = sPeak, ["windows_commit_limit_mb"] = lim, ["ram_free_min_mb"] = freeMin, ["game_growth_mb_per_min"] = Math.Round((g1 - g0) / mins) };
        }

        // Memory on the graphics card through the timed seconds (Windows' own counters: any make of card).
        void VideoMemory()
        {
            if (activity.Count <= 5) return;
            var vr = Col(activity, "game_vram_mb").Where(v => v != null).Select(v => v.Value).ToArray(); var sh = Col(activity, "game_shared_gpu_mb").Where(v => v != null).Select(v => v.Value).ToArray();
            if (vr.Length > 5 && vr.Max() > 0)
            {
                double v0 = vr.Take(3).Average(), v1 = vr.Skip(vr.Length - 3).Average(), s0 = sh.Length > 0 ? sh[0] : 0, sp = sh.Length > 0 ? sh.Max() : 0;
                Add("Memory on the graphics card through the run", $"The game held {v0 / 1024:0.0} GB when the timing began, {vr.Max() / 1024:0.0} GB at most and {v1 / 1024:0.0} GB at the end. Shared with the PC's memory (slow; used when the card's own is full): {s0:0} MB at the start, {sp:0} MB at most."
                    + (v1 - v0 > 300 ? " Still growing: the game was still loading textures while it was timed." : v0 - v1 > 300 ? " It shrank: the game let memory go while it was timed." : " Level: nothing was being loaded.") + (sp - s0 >= 300 && CardWasFull() ? " The shared part grew: the card's own memory was full, which costs speed." : ""), null, null);
                json["video_memory"] = new Dictionary<string, object> { ["start_mb"] = Math.Round(v0), ["peak_mb"] = Math.Round(vr.Max()), ["end_mb"] = Math.Round(v1), ["shared_start_mb"] = Math.Round(s0), ["shared_peak_mb"] = Math.Round(sp), ["card_full"] = CardWasFull() };
            }
        }

        // Was the card's own memory full, or nearly, at some moment? Shared memory also grows for data on its way to a card with room.
        // (true where the card's size or use isn't known: then the shared memory is all there is to go by)
        bool CardWasFull()
        {
            double card = (Json.N(Json.At(run, "gpu_card"), "vram_mb") ?? Json.N(Json.At(run, "pc"), "gpu_vram_gb") * 1024) ?? 0;
            double held = Math.Max(Col(activity, "vram_used_mb").Max() ?? 0, Col(activity, "game_vram_mb").Max() ?? 0);
            return card <= 0 || held <= 0 || GameWatch.CardNearlyFull(held, card);
        }

        // How the run got to the game: the states the Test Lab saw, second by second (states.csv).
        void HowItGotThere()
        {
            if (!Has("states.csv")) return;
            var stl = Lines("states.csv"); var went = GameWatch.Summary(stl);
            if (went == null) return;
            var per = new Dictionary<string, double>(); double lastT = 0, wr = 0, wrWorld = 0, shWorld = -1; bool inWorld = false;
            foreach (var sline in stl.Skip(1)) { var c = sline.Split(','); if (c.Length < 7 || !U.TryD(c[0], out var t)) continue; double dt = Math.Max(0, t - lastT); lastT = t; per[c[1]] = (per.TryGetValue(c[1], out var s) ? s : 0) + dt; if (c[1].StartsWith("in game")) inWorld = true; if (U.TryD(c[6], out var w)) { wr += w * dt; if (inWorld) wrWorld += w * dt; } if (inWorld && c.Length > 12 && U.TryD(c[12], out var sh) && sh >= 0) shWorld = Math.Max(0, shWorld) + sh * dt; }
            // (what the game wrote is not all shaders: some builds save unpacked game files as they play. How much of it was, where the shader folders are known)
            bool making = shWorld >= 0 ? shWorld >= 5 : wrWorld >= 20;
            var tbs = new List<string> { "| State | Seconds |", "|---|---|" }; tbs.AddRange(per.OrderByDescending(k => k.Value).Select(k => $"| {k.Key} | {k.Value:0} |"));
            Add("How the run got to the game", "The run, as the Test Lab saw it: " + went + $". {wrWorld:0} of the {wr:0} MB were written after the game was in its world" + (making ? ": shaders were still being compiled in the game, so its cache was not full before this run." : wrWorld >= 20 && shWorld >= 0 ? ": files of its own, not shaders. Its shader cache was ready." : ": its shader cache was ready."), null, tbs);
            json["how_it_went"] = went; json["states_seconds"] = per.ToDictionary(k => k.Key, k => (object)Math.Round(k.Value)); json["written_mb"] = Math.Round(wr); json["written_in_world_mb"] = Math.Round(wrWorld);
            LoadingBreakdown(stl);
        }

        // Loading breakdown: the seconds before the game was in its world, by what the game did in them.
        void LoadingBreakdown(string[] stl)
        {
            double tPrev = 0, tComp = 0, tRead = 0, tWaitL = 0, readMb = 0; bool reached = false;
            foreach (var sline in stl.Skip(1)) { var c = sline.Split(','); if (c.Length < 8 || !U.TryD(c[0], out var t)) continue; double dt = Math.Max(0, t - tPrev); tPrev = t; if (c[1].StartsWith("in game")) { reached = true; break; } double rdl = U.TryD(c[7], out var rr) ? rr : 0; readMb += rdl * dt; if (c[1].StartsWith("compiling")) tComp += dt; else if (rdl >= 20) tRead += dt; else tWaitL += dt; }
            double tAll = tComp + tRead + tWaitL;
            if (reached && tAll > 0)
            {
                Add("Loading breakdown", $"From start to being in the world took {tAll:0} s: {tComp:0} s compiling or loading shaders ({100 * tComp / tAll:0}%), {tRead:0} s reading files ({100 * tRead / tAll:0}%; {readMb / 1024:0.0} GB read in all) and {tWaitL:0} s of plain waiting such as starting up and menus ({100 * tWaitL / tAll:0}%)." + (tComp > 0.5 * tAll ? " Most of the load is shader work: a full shader cache is what shortens it." : tRead > 0.5 * tAll ? " Most of the load is reading files: the disk and the unpacking set its length." : ""), null, new List<string> { "| | Seconds |", "|---|---|", $"| Compiling or loading shaders | {tComp:0} |", $"| Reading files | {tRead:0} |", $"| Waiting (starting up, menus) | {tWaitL:0} |" });
                json["loading_breakdown"] = new Dictionary<string, object> { ["seconds"] = Math.Round(tAll), ["shaders_s"] = Math.Round(tComp), ["reading_s"] = Math.Round(tRead), ["waiting_s"] = Math.Round(tWaitL), ["read_gb"] = Math.Round(readMb / 1024, 1) };
            }
        }

        void MemoryPressure()
        {
            if (activity.Count <= 1 || !activity[0].ContainsKey("pages_read_from_disk_per_s")) return;
            var xs = activity.Select(r => U.D(r.Get("time_s"))).ToArray();
            LineChart(F("analysis-paging.png"), "Memory pressure", xs, new List<Tuple<string, double?[]>> { Tuple.Create("Read from disk, thousands/s", Col(activity, "pages_read_from_disk_per_s").Select(v => v / 1000).ToArray()), Tuple.Create("Written to the page file, thousands/s", Col(activity, "pages_written_to_page_file_per_s").Select(v => v / 1000).ToArray()), Tuple.Create("Page file in use %", Col(activity, "page_file_use_pct")), Tuple.Create("Threads waiting for a CPU", Col(activity, "threads_waiting_for_a_cpu")) }, "");
            Func<string, double> a2 = c => Col(activity, c).Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Average();
            double wr = a2("pages_written_to_page_file_per_s"), rd = a2("pages_read_from_disk_per_s");
            bool shortOfRam = ShortOfRam(Col(activity, "pages_written_to_page_file_per_s"));
            Add("Memory pressure", $"Read from disk {rd * 4 / 1024:0.0} MB/s · written to the {sys.PageFile} {wr * 4 / 1024:0.0} MB/s · {sys.PageFile} {a2("page_file_use_pct"):0}% used." + (shortOfRam ? (" Short of RAM: " + sys.Name + " was moving memory to the " + sys.PageFile + " while the game ran. Close other programs (browsers first).") : rd > 2000 ? " Mostly game files being read in, not a RAM shortage." : " No sign of a RAM shortage."), "analysis-paging.png",
                new List<string> { "| | Average |", "|---|---|", $"| Pages read from disk per second | {rd:0} |", $"| Pages written to the {sys.PageFile} per second | {wr:0} |", $"| Disk reads for paging per second | {a2("disk_reads_for_paging_per_s"):0} |", $"| {char.ToUpperInvariant(sys.PageFile[0]) + sys.PageFile.Substring(1)} in use (%) | {a2("page_file_use_pct"):0.0} |", $"| Standby cache (MB) | {a2("standby_cache_mb"):0} |", $"| Pages waiting to be written (MB) | {a2("modified_pages_mb"):0} |", $"| Game page faults per second | {a2("game_page_faults_per_s"):0} |", $"| Threads waiting for a CPU | {a2("threads_waiting_for_a_cpu"):0.0} |" });
            json["paging"] = new Dictionary<string, object> { ["pages_read_per_s"] = Math.Round(rd), ["pages_written_to_page_file_per_s"] = Math.Round(wr), ["short_of_ram"] = shortOfRam };
        }
    }
}
