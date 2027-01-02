// The timed frames of one run (frametimes.csv): how long they took, where their time went, and how they reached the screen.
// (AnalysisRun.cs has the order of the parts; AnalysisStutters.cs has the slow frames.)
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
        // Every timed frame as one list, by its number: when it came, how long it took, and whether it was a stutter.
        PmTable pm; double[] times, frameMs, drawn, sorted; bool[] isSlow; double usualMs, firstAt;
        // A benchmark's parts one after the other: the name of each (null: one part only), its first frame, and every frame's usual one: its own part's middle.
        List<(string Name, int From, int To)> partsOf; double[] usualOf;
        // The row of pc-activity.csv a frame falls in: its row 0 is the timing's second 0 (written when that second is over).
        int RowAt(int i) => Math.Max(0, Math.Min(activity.Count - 1, (int)Math.Floor(times[i] - firstAt)));

        // The frames' numbers from run.json (charts made with the run).
        void FramesTable()
        {
            if (fr == null) return;
            Frames.DropThinLow01(fr);
            Func<string, string, string> fv = (k, unit) => fr.ContainsKey(k) && U.TryD(Convert.ToString(fr[k], U.Inv), out var dv) ? dv.ToString(unit == "" ? "0" : "0.0", U.Inv) + (unit != "" ? " " + unit : "") : null;
            var tb = new List<string> { "| | |", "|---|---|" };
            foreach (var r in new[] { Tuple.Create("Median fps", fv("fps_median", "fps")), Tuple.Create("Average fps", fv("fps_average", "fps")), Tuple.Create("1% low", fv("fps_1pct_low", "fps")), Tuple.Create("0.1% low", fv("fps_01pct_low", "fps") ?? "–"),
                Tuple.Create("Median frame time", fv("frametime_median_ms", "ms")), Tuple.Create("99% of frames under", fv("frametime_p99_ms", "ms")), Tuple.Create("Longest frame", fv("frametime_max_ms", "ms")), Tuple.Create("Stutters", fv("hitches", "") ?? fv("stutters", "")), Tuple.Create("Average of the slowest 1% of frames", fv("fps_slowest_1pct", "fps")), Tuple.Create("Frames over 100 ms", fv("frames_over_100ms", "")),
                Tuple.Create("CPU busy per frame", fv("cpu_busy_ms_median", "ms")), Tuple.Create("CPU total per frame, all threads", fv("cpu_total_ms", "ms")), Tuple.Create("The game's own update per frame", fv("update_ms", "ms")), Tuple.Create("Card busy per frame", fv("gpu_busy_ms_median", "ms")), Tuple.Create("Card waiting per frame", fv("gpu_wait_ms_median", "ms")), Tuple.Create("Limited by", Frames.LimitOf(fr)) })
                if (r.Item2 != null) tb.Add($"| {r.Item1} | {r.Item2} |");
            Add("Frames", Json.S(run, "method") == "RouteBench" && Json.At(run, "route_bench") != null
                ? $"Every frame of the camera flight, from {sys.Timer} (the zones' own frames; the route benchmark's own numbers are in run.json as route_bench). Whichever is higher, CPU busy or card busy, limits the fps."
                : Json.S(run, "method") == "RouteBench"
                ? "RouteBench script ticks during the camera flight."
                : $"Every timed frame, from {sys.Timer}." + (Json.N(Json.At(run, "frames"), "gpu_busy_ms_median") > 0 || sys.Name == "Windows" ? " Whichever is higher, CPU busy or card busy, limits the fps." : ""), null, tb);
            if (Has("frametimes.png")) parts[parts.Count - 1].Chart = "frametimes.png";
            json["frames"] = fr;
        }

        void TimedFrames()
        {
            pm = PmTable.Load(F("frametimes.csv"));
            if (pm == null || pm.Count <= 20 || !Enumerable.Range(0, pm.Count).Any(i => pm.N(i, "MsBetweenPresents") > 0)) return;
            times = pm.Times(); firstAt = times.Length > 0 ? times[0] : 0;
            frameMs = Enumerable.Range(0, pm.Count).Select(i => pm.N(i, "MsBetweenPresents") ?? 0).ToArray(); drawn = frameMs.Where(v => v > 0).ToArray(); sorted = drawn.OrderBy(v => v).ToArray(); usualMs = sorted[sorted.Length / 2];
            partsOf = FlightPlaces.Ranges(frameMs, Json.L(run, "places")); isSlow = new bool[frameMs.Length]; usualOf = new double[frameMs.Length];
            foreach (var p in partsOf)
            {
                var ms = frameMs.Skip(p.From).Take(p.To - p.From).ToArray(); Array.Copy(Frames.Slow(ms), 0, isSlow, p.From, ms.Length);   // (judged within its part: the first frames of a slower street are no stutters)
                var own = ms.Where(v => v > 0).OrderBy(v => v).ToArray(); Array.Fill(usualOf, own.Length > 0 ? own[own.Length / 2] : usualMs, p.From, ms.Length);
            }
            FrameTimes(); Spread(); FpsBySecond(); FrameSplit(); HowShown(); Anatomy();
            StutterRhythm(); UploadTraffic(); ByDirection(); Pacing(); ShadersWhileTimed(); PlacesOfTheFlight(); WorstFrames();
        }

        void FrameTimes()
        {
            double top = Math.Max(50, Math.Ceiling(sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.998))] * 1.1 / 10) * 10); var tx = times.Select(t => t - times[0]).ToArray();
            LineChart(F("analysis-frametime.png"), "Frame time (ms, lower is better)", tx, new List<Tuple<string, double?[]>> { Tuple.Create("Frame time", frameMs.Select(v => v > 0 ? v : (double?)null).ToArray()), Tuple.Create("Median", frameMs.Select(v => (double?)usualMs).ToArray()) }, "ms", top);
            if (parts.Count > 0 && parts[parts.Count - 1].Title == "Frames" && Has("analysis-frametime.png")) parts[parts.Count - 1].Chart = "analysis-frametime.png";
            if (pm.Has("MsCPUBusy") && pm.Has("MsGPUBusy"))
            {
                LineChart(F("analysis-cpu-gpu.png"), "CPU and card time per frame (ms)", tx, new List<Tuple<string, double?[]>> { Tuple.Create("CPU busy", Enumerable.Range(0, pm.Count).Select(i => pm.N(i, "MsCPUBusy")).ToArray()), Tuple.Create("Card busy", Enumerable.Range(0, pm.Count).Select(i => pm.N(i, "MsGPUBusy")).ToArray()) }, "ms", top);
                Add("Frames: CPU against the card", "The higher line is what limits the fps.", "analysis-cpu-gpu.png", null);
            }
        }

        void Spread()
        {
            Histogram(F("analysis-frame-histogram.png"), "Frame time spread", drawn);
            var pt = new List<string> { "| Share of frames faster than | Frame time (ms) | fps |", "|---|---|---|" };
            foreach (var q in new[] { 0.01, 0.05, 0.25, 0.5, 0.75, 0.9, 0.95, 0.99, 0.999 }) { var v = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * q))]; pt.Add($"| {q * 100:0.#}% | {v:0.00} | {1000 / v:0.0} |"); }
            // (each part round its own mean: that a street is slower than the deck is not roughness)
            double mean = drawn.Average(), sd = 0;
            foreach (var p in partsOf) { var own = frameMs.Skip(p.From).Take(p.To - p.From).Where(v => v > 0).ToArray(); if (own.Length > 0) { double m = own.Average(); sd += Math.Sqrt(own.Average(v => (v - m) * (v - m))) / m * own.Length / drawn.Length; } }
            Add("Frame times: how they are spread", $"{drawn.Length} frames · mean {mean:0.0} ms · spread {100 * sd:0}% of the mean{(partsOf.Count > 1 ? ", each part by itself" : "")}. Under 10% is smooth, over 25% is rough. A long tail to the right is stutter.", "analysis-frame-histogram.png", pt);
        }

        // fps second by second: the frames shown in each whole second of the run (PerSecond.Whole), so a second with no
        // frame at all is a 0 in its place, not left out. Only with a timeline (no time column: no seconds).
        void FpsBySecond()
        {
            var perSec = pm.HasTimes ? PerSecond.Whole(times) : new int[0];
            if (perSec.Length > 3)
            {
                var slowest = new double?[perSec.Length]; for (int i = 0; i < pm.Count; i++) { int sec = (int)Math.Floor(times[i]); if (frameMs[i] > 0 && sec < perSec.Length) slowest[sec] = Math.Max(slowest[sec] ?? 0, frameMs[i]); }
                var xs = Enumerable.Range(0, perSec.Length).Select(k => (double)k).ToArray();
                LineChart(F("analysis-fps-by-second.png"), "fps each second", xs, new List<Tuple<string, double?[]>> { Tuple.Create("Frames shown", perSec.Select(n => (double?)n).ToArray()), Tuple.Create("Slowest frame, as fps", slowest.Select(v => v == null ? (double?)null : 1000 / v.Value).ToArray()) }, "fps");
                Add("fps second by second", PerSecond.Words(perSec), "analysis-fps-by-second.png", null);
            }
        }

        // Where each frame's time went (PresentMon's own split), averages.
        void FrameSplit()
        {
            var split = new List<Tuple<string, double>>();
            foreach (var c in new[] { Tuple.Create("MsCPUBusy", "CPU busy"), Tuple.Create("MsCPUWait", "CPU waiting"), Tuple.Create("MsGPUBusy", "Card busy"), Tuple.Create("MsGPUWait", "Card waiting for the CPU"), Tuple.Create("MsInPresentAPI", "In the present call"), Tuple.Create("MsUntilDisplayed", "Present to screen"), Tuple.Create("MsGPULatency", "Frame start to card start"), Tuple.Create("MsAnimationError", "Animation error") })
                if (pm.Has(c.Item1)) { var v = Enumerable.Range(0, pm.Count).Select(i => pm.N(i, c.Item1)).Where(x => x != null).Select(x => Math.Abs(x.Value)).ToArray(); if (v.Length > 0) split.Add(Tuple.Create(c.Item2, v.Average())); }
            if (split.Count > 0)
            {
                BarChart(F("analysis-frame-split.png"), "Average frame split (ms)", split, "ms");
                Add($"Where the frame's time goes ({sys.Timer})", "CPU busy near the whole frame time: the CPU limits the fps. Card busy near it: the card does. CPU waiting is the CPU side held up by the card or a lock. Animation error is how uneven motion looks.", "analysis-frame-split.png", new[] { "| | Average (ms) |", "|---|---|" }.Concat(split.Select(t => $"| {t.Item1} | {t.Item2:0.00} |")).ToList());
            }
        }

        // How frames reach the screen, in plain words (from PresentMon's own columns).
        void HowShown()
        {
            Func<string, string> most = c => pm.Has(c) ? Enumerable.Range(0, pm.Count).Select(i => pm.S(i, c) ?? "").GroupBy(v => v).OrderByDescending(gp => gp.Count()).First().Key : null;
            string mode = most("PresentMode"), tear = most("AllowsTearing"), sync = most("SyncInterval");
            var shown = new List<string> { "| | |", "|---|---|" }; bool fast = mode != null && (mode.Contains("Independent Flip") || mode.Contains("Hardware Composed") || mode.Contains("Legacy Flip")); var ftypes = pm.Has("FrameType") ? FrameGen.Classify(Enumerable.Range(0, pm.Count).Select(i => pm.S(i, "FrameType"))) : null; var genWhy = FrameGen.Find(pm); bool gen = genWhy != null;   // (FrameGen: the same reading as the frame-generation check)
            bool x11 = mode != null && mode.StartsWith("X11: "), flip = mode == "X11: Flip";
            if (sys.Name == "Linux") shown.Add($"| Path to the screen | {(flip ? "Passed on by the X server without a copy; whether the desktop then draws it again is not told" : x11 ? "Copied by the X server (slower)" : "Not told under Wayland")} |");
            else if (mode != null) shown.Add($"| Path to the screen | {(fast ? "Direct (fast)" : "Through Windows' compositor (slower)")} |");
            if (sync != null) shown.Add($"| V-sync | {(sync == "0" ? "Off" : "On, every " + sync + " refresh" + (sync == "1" ? "" : "es"))} |");
            if (tear != null) shown.Add($"| Tearing allowed | {(tear == "1" ? "Yes" : "No")} |");
            if (ftypes != null || gen) shown.Add($"| Generated frames counted | {(gen ? "Yes: " + genWhy : ftypes.Unknown > 0 ? $"No ({ftypes.Unknown} frames of a type PresentMon did not know)" : "No")} |");
            if (shown.Count > 2) Add("How the frames were shown", (sys.Name == "Linux" ? (flip ? "The X server passes the frames on without a copy, its fastest way." : x11 ? "The X server copies every frame, which costs a little. Fullscreen at the desktop's resolution usually avoids it." : "Wayland does not tell which way the frames take.") : fast ? "Frames go straight to the screen, the fastest way." : ("Frames pass through " + sys.Its + " compositor, which costs a little. Fullscreen or borderless at the desktop's resolution usually avoids it.")) + (gen ? " Generated frames are being counted, so the fps is not like for like." : ""), null, shown);
        }

        // Frame anatomy: one usual frame laid out as its fparts, in the order they happen (medians, so one odd frame
        // does not show). The same columns for every build, so two builds can be laid side by side.
        void Anatomy()
        {
            // (under X11 on Linux: until the desktop took the frame; null: nobody tells when frames are shown)
            string toScreen = pm.Has("MsUntilDisplayed") ? "MsUntilDisplayed" : pm.Has("MsUntilTaken") ? "MsUntilTaken" : null, taken = toScreen == "MsUntilTaken" ? "the desktop taking it for the screen" : null;
            Func<string, double> mdc = c => c == null ? 0 :  pm.Has(c) ? Med(Enumerable.Range(0, pm.Count).Select(i => pm.N(i, c)).Where(x => x != null).Select(x => x.Value)) : 0;
            double cb = mdc("MsCPUBusy"), cw = mdc("MsCPUWait"), gl = mdc("MsGPULatency"), gb = mdc("MsGPUBusy"), gw = mdc("MsGPUWait"), ud = mdc(toScreen), pa = mdc("MsInPresentAPI"), dc = mdc("MsBetweenDisplayChange");
            if (cb <= 0 || gb <= 0) return;
            var fparts = new List<Tuple<string, double>> { Tuple.Create("CPU: the game and the build prepare the frame", cb), Tuple.Create("CPU: waiting in the present call", cw), Tuple.Create("Card: waits for its work to arrive", gl), Tuple.Create("Card: draws the frame", gb), Tuple.Create("Card: idle inside the frame", gw) }; if (toScreen != null) fparts.Add(Tuple.Create("Finished frame: from present to " + (taken ?? "the screen"), ud));
            // (the build's own split of the frame, where its log gives one: every repeated ms number, by its own name)
            var fown = logTimes.Where(k => k.Key.Contains(": ") && !Regex.IsMatch(k.Key, @"(?i)shortest|longest|median|percentile|: th$|change from") && k.Value <= usualMs * 1.1).OrderByDescending(k => k.Value).Take(12).Select(k => Tuple.Create(k.Key, k.Value)).ToList();
            var ta = new List<string> { "| Part of a usual frame | ms | Share of the frame |", "|---|---|---|" }; ta.AddRange(fparts.Select(p => $"| {p.Item1} | {p.Item2:0.00} | {100 * p.Item2 / usualMs:0}% |"));
            if (fown.Count > 0) { ta.Add("| | | |"); ta.Add("| **The build's own count of its steps (from its log)** | | |"); ta.AddRange(fown.Select(p => $"| {p.Item1} | {p.Item2:0.00} | {100 * p.Item2 / usualMs:0}% |")); }
            BarChart(F("analysis-frame-anatomy.png"), "One usual frame, part by part (ms)", fparts, "ms");
            Add("Frame anatomy: one usual frame", $"A usual frame takes {usualMs:0.0} ms. The CPU side works {cb:0.0} ms on it and the card {gb:0.0} ms; the two overlap, and the longer one sets the fps." + (toScreen == null ? "" : toScreen == "MsUntilTaken" ? $" The desktop takes the finished frame {ud:0.0} ms after it is handed over." : $" The finished frame then takes {ud:0.0} ms to reach the screen.") + (fown.Count > 0 ? " Below the line: the steps the build itself counts in its log." : " This build's log does not split the frame into its own steps."), "analysis-frame-anatomy.png", ta);
            json["frame_anatomy"] = fparts.Concat(fown).Select(p => (object)new Dictionary<string, object> { ["part"] = p.Item1, ["ms"] = Math.Round(p.Item2, 2) }).ToArray();
            if (toScreen != null && pm.Has("MsBetweenDisplayChange")) Delivery(toScreen, taken, ud, pa, dc);
            if (pm.Has("MsGPUBusy") && pm.Has("MsCPUBusy")) HungryCard();
        }

        // Frame delivery: from "drawn" to "on the screen". Late and discarded frames cost smoothness at a good fps.
        void Delivery(string toScreen, string taken, double ud, double pa, double dc)
        {
            var dcv = Enumerable.Range(0, pm.Count).Select(i => pm.N(i, "MsBetweenDisplayChange")).Where(x => x != null && x > 0).Select(x => x.Value).ToArray(); var udv = Enumerable.Range(0, pm.Count).Select(i => pm.N(i, toScreen)).Where(x => x != null).Select(x => x.Value).OrderBy(x => x).ToArray();
            int never = pm.Count - udv.Length - Enumerable.Range(0, pm.Count).Count(i => pm.S(i, toScreen) == ""), late = dcv.Count(v => v > 1.5 * dc), early = dcv.Count(v => v < 0.5 * dc);
            if (udv.Length > 10)
            {
                double ud99 = udv[(int)(udv.Length * 0.99)];
                var td = new List<string> { "| | |", "|---|---|", $"| Frames drawn | {pm.Count} |", $"| Never reached the screen | {never} ({100.0 * never / pm.Count:0.0}%) |", $"| Shown late (a gap over 1.5 times the usual on screen) | {late} ({100.0 * late / Math.Max(1, dcv.Length):0.0}%) |", $"| Shown early (two frames close together) | {early} ({100.0 * early / Math.Max(1, dcv.Length):0.0}%) |", $"| In the present call | {pa:0.00} ms |", $"| Present to {taken ?? "screen"}, usual | {ud:0.0} ms |", $"| Present to {taken ?? "screen"}, slowest 1% | {ud99:0.0} ms |", $"| Between two frames on screen, usual | {dc:0.00} ms |" };
                string verdict = Frames.Covered(fr) ? "Most frames never reached the screen: the window was covered, so this says nothing about smoothness." : late + early > 0.05 * dcv.Length ? $"{100.0 * (late + early) / dcv.Length:0}% of the frames came to the screen off the beat: the fps looks better than the motion does." : "Frames reach the screen on a steady beat." + (never > 0.5 * pm.Count ? " Most are never shown: the game makes more than the screen can show." : "");
                Add("Frame delivery: from drawn to on screen", verdict + $" A finished frame waits {ud:0.0} ms before " + (toScreen == "MsUntilTaken" ? "the desktop takes it" : "it is shown") + (ud > 1.5 * usualMs && never <= 0.5 * pm.Count ? ", more than a whole frame: frames queue up, which adds delay to the controls." : "."), null, td);
                json["frame_delivery"] = new Dictionary<string, object> { ["never_shown"] = never, ["shown_late"] = late, ["shown_early"] = early, ["off_beat_pct"] = Math.Round(100.0 * (late + early) / Math.Max(1, dcv.Length), 1), ["present_to_screen_ms"] = Math.Round(ud, 1), ["present_to_screen_1pct_ms"] = Math.Round(ud99, 1), ["on_screen_interval_ms"] = Math.Round(dc, 2) };
            }
        }

        // Why the card went hungry: the frames in which the card worked under three quarters of the frame, and
        // what the CPU side did in them. A card with spare power and a falling fps is a CPU-side problem.
        void HungryCard()
        {
            int hungry = 0, cpuFull = 0, bothIdle = 0; var secs = new Dictionary<int, int>();
            for (int i = 0; i < frameMs.Length; i++)
            {
                var g = pm.N(i, "MsGPUBusy"); var c = pm.N(i, "MsCPUBusy"); if (frameMs[i] <= 0 || g == null || c == null || g >= 0.75 * frameMs[i]) continue;
                hungry++; if (c >= 0.85 * frameMs[i]) cpuFull++; else bothIdle++; int sec = (int)Math.Floor(times[i] - firstAt) + 1; secs[sec] = (secs.TryGetValue(sec, out var sv) ? sv : 0) + 1;
            }
            double hp = 100.0 * hungry / Math.Max(1, frameMs.Length); string busyThread = null;
            try
            {   // (the game's thread that was busiest in the seconds with the most such frames)
                var th = Csv("game-threads-by-second.csv"); var top = secs.OrderByDescending(k => k.Value).Take(5).Select(k => k.Key).ToList();
                if (th.Count > 0 && top.Count > 0) { var best = th[0].Keys.Where(k => k != "second").Select(k => new { k, v = th.Where(r => top.Contains((int)U.D(r.Get("second")))).Select(r => U.D(r.Get(k))).DefaultIfEmpty(0).Average() }).OrderByDescending(x => x.v).First(); if (best.v > 0) busyThread = $"{best.k} (running {best.v:0}% of those seconds)"; }
            } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (hungry > 0)
                Add("Why the card went hungry", hp < 5 ? $"The card had work for nearly every frame: only {hp:0.0}% of the frames left it idle for a quarter of the frame or more." :
                    $"In {hp:0}% of the frames the card worked less than three quarters of the frame. " + (cpuFull >= bothIdle ? $"In {100.0 * cpuFull / hungry:0}% of those the CPU side was busy the whole frame: the card was waiting for the CPU, so a faster card would not help there." : $"In {100.0 * bothIdle / hungry:0}% of those the CPU side was not busy either: both waited, which is a frame cap, v-sync, or one thread waiting on a lock or on the disk.") + (busyThread != null ? $" The game's busiest thread in the worst of those seconds: {busyThread}." : ""),
                    null, new List<string> { "| | |", "|---|---|", $"| Frames with the card under three quarters busy | {hungry} ({hp:0.0}%) |", $"| of those, CPU side busy the whole frame | {cpuFull} |", $"| of those, CPU side waiting too | {bothIdle} |" });
            json["card_hungry"] = new Dictionary<string, object> { ["frames_pct"] = Math.Round(hp, 1), ["cpu_busy_all_frame"] = cpuFull, ["cpu_waiting_too"] = bothIdle, ["busiest_thread"] = busyThread };
        }
    }
}
