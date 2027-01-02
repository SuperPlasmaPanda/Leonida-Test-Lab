// The uneven frames of one run: the beat stutters come on, loading and shader compiling beside them, how the frame time
// follows the camera, and the worst frames with their likely causes.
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
        // Stutter rhythm: stutters that come on a beat point at a timer or a regular job in the code, which is far easier
        // to find than a random one.
        void StutterRhythm()
        {
            var at = new List<double>(); var atFrame = new List<double>();
            for (int i = 0; i < frameMs.Length; i++) if (isSlow[i] && (at.Count == 0 || times[i] - firstAt - at[at.Count - 1] > 0.2)) { at.Add(times[i] - firstAt); atFrame.Add(i); }
            double beat = Rhythm(at), beatF = Rhythm(atFrame);
            if (beat > 0)
            {
                Add("Stutter rhythm", $"The stutters come on a beat: one about every {beat:0.00} s" + (beatF > 0 ? $" (every {beatF:0} frames)" : "") + $", {at.Count} in all. A steady beat means a timer or a regular job in the game or the build (a flush, a cleanup, a save, a stream step), not chance: look for something that runs every {beat:0.0} s.", null, null);
                json["stutter_rhythm"] = new Dictionary<string, object> { ["every_s"] = Math.Round(beat, 2), ["every_frames"] = Math.Round(beatF), ["stutters"] = at.Count };
            }
            else if (at.Count >= 5) json["stutter_rhythm"] = new Dictionary<string, object> { ["every_s"] = 0, ["stutters"] = at.Count, ["note"] = "no steady beat" };
        }

        // How much a reading grew each second; what it grew between two parts of a benchmark (the next place was loaded, not timed) left out.
        double[] GrownInParts(string column) { var g = Grown(Col(activity, column)); foreach (var p in partsOf.Skip(1)) if (p.From < frameMs.Length) g[RowAt(p.From)] = 0; return g; }
        // Upload traffic, second by second: what the game read from disk and how its memory on the card grew, against
        // the seconds that stuttered. Bursts that line up with stutters are streaming stutters.
        void UploadTraffic()
        {
            if (activity.Count <= 5) return;
            var rd = Col(activity, "game_disk_read_mb_s").Select(v => v ?? 0).ToArray(); var grow = GrownInParts("game_vram_mb");
            var stSec = new HashSet<int>(); for (int i = 0; i < frameMs.Length; i++) if (isSlow[i]) stSec.Add(RowAt(i));
            double rmed = Med(rd); Func<int, bool> burst = i => (rd[i] > 2 * rmed && rd[i] >= 20) || grow[i] >= 50; var bursts = Enumerable.Range(0, rd.Length).Where(burst).ToList(); int both = bursts.Count(stSec.Contains);
            Add("Upload traffic: data loaded while timed", $"The game read {rd.Average():0.0} MB a second from disk on average ({rd.Max():0} MB in its heaviest second) and its memory on the card grew by {grow.Sum():0} MB in all. " + (bursts.Count == 0 ? "No bursts: nothing large was loaded while it was timed." : $"{bursts.Count} seconds had a burst (a read over twice the usual, or 50 MB more on the card)" + (stSec.Count > 0 ? $"; {both} of the {stSec.Count} seconds that stuttered were burst seconds" + (both >= 0.5 * stSec.Count ? ": the stutters are streaming stutters." : ": most stutters have another cause.") : "; none of them stuttered: the build streams without hitching.")), null, null);
            json["upload_traffic"] = new Dictionary<string, object> { ["disk_read_mb_s"] = Math.Round(rd.Average(), 1), ["disk_read_peak_mb_s"] = Math.Round(rd.Max()), ["card_memory_growth_mb"] = Math.Round(grow.Sum()), ["burst_seconds"] = bursts.Count, ["stutter_seconds"] = stSec.Count, ["stutter_seconds_in_bursts"] = both };
        }

        // Frame time by camera direction: while the camera turns at a steady rate, the frame time repeats once a turn.
        // The turn's length is found from the run itself (the lag at which the frame-time curve matches itself best).
        // Only where it does turn: a deck spin, by itself or as the deck part of a benchmark. (Along a street the curve matches itself too, by chance.)
        void ByDirection()
        {
            var turn = partsOf.Count > 1 ? partsOf.FirstOrDefault(p => p.Name == "deck") : partsOf[0];
            if (turn.To <= turn.From || partsOf.Count == 1 && Path.GetFileName(Json.S(run, "route") ?? "") is { Length: > 0 } route && !route.StartsWith(LockedTest.Deck)) return;
            double began = times[turn.From], usual = usualOf[turn.From], span = times[turn.To - 1] - began; int nb = (int)(span / 0.5);
            if (nb >= 40)
            {
                var sum = new double[nb]; var cnt = new int[nb];
                for (int i = turn.From; i < turn.To; i++) { int b = (int)((times[i] - began) / 0.5); if (b < nb && frameMs[i] > 0 && frameMs[i] < 4 * usual) { sum[b] += frameMs[i]; cnt[b]++; } }
                var curve = Enumerable.Range(0, nb).Select(b => cnt[b] > 0 ? sum[b] / cnt[b] : usual).ToArray(); double cmean = curve.Average(), var0 = curve.Sum(v => (v - cmean) * (v - cmean));
                int best = 0; double bestR = 0;
                for (int lag = 16; lag <= nb * 6 / 10; lag++) /* a turn of 8 s or more; the run must hold one and two thirds of it */ { double r = 0; for (int b = 0; b + lag < nb; b++) r += (curve[b] - cmean) * (curve[b + lag] - cmean); r = var0 > 0 ? r / var0 * nb / (nb - lag) : 0; if (r > bestR) { bestR = r; best = lag; } }
                if (best > 0 && bestR >= 0.5)
                {
                    var part = new double[8]; var pn = new int[8];
                    for (int b = 0; b < nb; b++) { int k = (int)(8.0 * (b % best) / best); part[k] += curve[b]; pn[k]++; }
                    var avg = Enumerable.Range(0, 8).Select(k => pn[k] > 0 ? part[k] / pn[k] : cmean).ToArray(); int hi = Array.IndexOf(avg, avg.Max()), lo = Array.IndexOf(avg, avg.Min());
                    var tb8 = new List<string> { "| Part of the turn | Frame (ms) | fps |", "|---|---|---|" }; for (int k = 0; k < 8; k++) tb8.Add($"| {k + 1} of 8 (from {k * best * 0.5 / 8:0.0} s into each turn) | {avg[k]:0.0} | {1000 / avg[k]:0.0} |");
                    Add("Frame time by camera direction", $"{(partsOf.Count > 1 ? "In the deck part: the" : "The")} camera makes one full turn every {best * 0.5:0.0} s, and the frame time follows it. The heaviest view takes {avg[hi]:0.0} ms ({1000 / avg[hi]:0.0} fps), the lightest {avg[lo]:0.0} ms ({1000 / avg[lo]:0.0} fps): {100 * (avg[hi] - avg[lo]) / avg[lo]:0}% apart. What is in the heaviest view is what costs the most. The screenshots show which way the camera faced at their second.", null, tb8);
                    json["by_direction"] = new Dictionary<string, object> { ["turn_s"] = best * 0.5, ["heaviest_ms"] = Math.Round(avg[hi], 1), ["lightest_ms"] = Math.Round(avg[lo], 1), ["heaviest_from_s_into_turn"] = Math.Round(hi * best * 0.5 / 8, 1) };
                // Repeat-spot check: with two full turns timed, every view is seen twice. A steady game gives the same fps both times.
                if (nb >= 2 * best)
                {
                    double lap1 = curve.Take(best).Average(), lap2 = curve.Skip(best).Take(best).Average(), dpc = 100 * (lap2 - lap1) / lap1;
                    Add("The same views twice", $"{(partsOf.Count > 1 ? "In the deck part the" : "The")} camera passed every view twice. First pass {1000 / lap1:0.0} fps, second pass {1000 / lap2:0.0} fps: " + (Math.Abs(dpc) < 3 ? $"{Math.Abs(dpc):0.0}% apart. Steady: the run repeats itself, so small differences between builds can be trusted." : $"{Math.Abs(dpc):0.0}% {(dpc > 0 ? "slower" : "faster")} the second time. Not steady: something changed while it was timed (still loading or compiling, heat, or another program). A difference between builds smaller than that means nothing from this run."), null, null);
                    json["same_views_twice"] = new Dictionary<string, object> { ["first_pass_fps"] = Math.Round(1000 / lap1, 1), ["second_pass_fps"] = Math.Round(1000 / lap2, 1), ["second_pass_slower_pct"] = Math.Round(dpc, 1), ["steady"] = Math.Abs(dpc) < 3 };
                }
                }
            }
        }

        // Frame pacing: how evenly the frames arrive. Two runs with the same fps can feel different.
        void Pacing()
        {
            // (against the usual frame of its own part)
            var first = partsOf.Select(p => p.From).ToHashSet();
            var steps = Enumerable.Range(1, frameMs.Length - 1).Where(i => frameMs[i] > 0 && frameMs[i - 1] > 0 && !first.Contains(i)).Select(i => (Ms: Math.Abs(frameMs[i] - frameMs[i - 1]), Share: Math.Abs(frameMs[i] - frameMs[i - 1]) / usualOf[i])).ToArray();
            if (steps.Length > 20)
            {
                double step = steps.Select(s => s.Ms).OrderBy(v => v).ElementAt(steps.Length / 2), uneven = 100 * steps.Select(s => s.Share).OrderBy(v => v).ElementAt(steps.Length / 2);
                double even = 100.0 * Enumerable.Range(0, frameMs.Length).Count(i => frameMs[i] > 0 && Math.Abs(frameMs[i] - usualOf[i]) <= 0.1 * usualOf[i]) / drawn.Length;
                Add("Frame pacing", $"{even:0}% of the frames arrive within 10% of the usual frame time ({(partsOf.Count > 1 ? "each part's own" : $"{usualMs:0.0} ms")}). From one frame to the next the time changes by {step:0.0} ms ({uneven:0}% of a frame). " + (uneven < 5 && even >= 90 ? "Even: it looks as smooth as its fps." : uneven < 15 && even >= 70 ? "A little uneven." : "Uneven: it looks rougher than its fps says."), null, null);
                json["pacing"] = new Dictionary<string, object> { ["frames_within_10pct"] = Math.Round(even, 1), ["frame_to_frame_change_ms"] = Math.Round(step, 2) };
            }
        }

        // Shaders compiled while timed: the seconds in which the game wrote to disk (a warmed-up game writes nothing).
        void ShadersWhileTimed()
        {
            if (activity.Count <= 5) return;
            var secs = Enumerable.Range(0, activity.Count).Where(i => GameWatch.Making(U.D(activity[i].Get("game_disk_write_mb_s")), Shader(activity[i]))).ToList();
            int hit = secs.Count(sx => Enumerable.Range(0, pm.Count).Any(i => isSlow[i] && RowAt(i) == sx));
            bool always = secs.Count >= 0.8 * activity.Count;
            Add("Shaders compiled while timed", secs.Count == 0 ? "None were written to disk while timed. It was warmed up." : always ? $"The game wrote to disk in {secs.Count} of {activity.Count} seconds, evenly: more likely a log it always writes than shaders." : $"The game wrote to disk in {secs.Count} of {activity.Count} seconds (at second {string.Join(", ", secs.Take(20).Select(sx => sx + 1))}{(secs.Count > 20 ? ", ..." : "")}); {hit} of those seconds had a stutter. Shaders this build still compiles after its warm-up are not being kept: warm it longer, or its cache is not saved.", null, null);
            json["compiled_while_timed"] = new Dictionary<string, object> { ["seconds"] = secs.Count, ["of_seconds"] = activity.Count, ["seconds_with_a_stutter"] = hit, ["looks_like_a_log"] = always };
        }

        void PlacesOfTheFlight()
        {
            // A camera flight through several places: each on its own.
            if (Json.L(run, "places") is { Count: > 1 } flown)
                Add("Each part", "The test's fps and lows are the average of these parts, each counting the same. A part that is much slower than the others is where to look first.", null,
                    new[] { "| Part | Seconds | fps, median | 1% low | Stutters | Longest frame (ms) | Held back by |", "|---|---|---|---|---|---|---|" }.Concat(flown.Select(p => $"| {FlightPlaces.Shown(Json.S(p, "name") ?? "")} | {Json.S(p, "seconds")} | {Json.S(p, "fps_median")} | {Json.S(p, "fps_1pct_low")} | {Json.S(p, "hitches")} | {Json.S(p, "frametime_max_ms")} | {Frames.LimitOf(p)} |")).ToList());
            // A camera flight: which places stutter in every run.
            if (StutterPlaces.Words(dir, out var placesSaid, out var placesTable, out var placesJson)) { Add("Where on the flight it stutters", placesSaid, null, placesTable); json["stutter_places"] = placesJson; }
        }

        // The worst frames, with what the PC was doing that second.
        void WorstFrames()
        {
            var worst = Enumerable.Range(0, pm.Count).Where(i => isSlow[i]).OrderByDescending(i => frameMs[i]).Take(12).OrderBy(i => times[i]).ToList();
            if (worst.Count == 0) return;
            var wt = new List<string> { "| At second | Frame (ms) | Likely cause | CPU busy (ms) | Card busy (ms) | Free RAM (MB) | Hard page faults /s | Disk read (MB/s) | Busiest thread (%) |", "|---|---|---|---|---|---|---|---|---|" };
            // What each second of the run usually looks like: a stutter's second is judged against it.
            Func<string, double> usual = c => { var v = activity.Select(x => U.D(x.Get(c))).OrderBy(x => x).ToList(); return v.Count > 0 ? v[v.Count / 2] : 0; };
            double uRead = usual("game_disk_read_mb_s"), uPage = usual("pages_read_from_disk_per_s"), uDisk = usual("disk_busy_pct"); var causes = new List<string>(); var sharedGrew = CardWasFull() ? GrownInParts("game_shared_gpu_mb") : new double[activity.Count];
            Func<int, string> causeOf = i => { if (activity.Count == 0) return Frames.StutterCause(pm.N(i, "MsCPUBusy"), pm.N(i, "MsGPUBusy"), -1, -1, uRead, -1, uPage, 0); int row = RowAt(i); var tr = activity[row]; return Frames.StutterCause(pm.N(i, "MsCPUBusy"), pm.N(i, "MsGPUBusy"), U.D(tr.Get("game_disk_write_mb_s")), U.D(tr.Get("game_disk_read_mb_s")), uRead, U.D(tr.Get("pages_read_from_disk_per_s")), uPage, sharedGrew[row], Shader(tr), tr.Get("ram_free_mb") is { Length: > 0 } free ? U.D(free) : -1, U.D(tr.Get("disk_busy_pct")), uDisk); };
            foreach (var i in worst) { var tr = activity.Count > 0 ? activity[RowAt(i)] : null; var cause = causeOf(i); causes.Add(cause); wt.Add($"| {times[i] - firstAt:0.0} | {frameMs[i]:0.0} | {cause} | {pm.N(i, "MsCPUBusy"):0.0} | {pm.N(i, "MsGPUBusy"):0.0} | {tr?.Get("ram_free_mb")} | {tr?.Get("hard_page_faults_per_s")} | {tr?.Get("game_disk_read_mb_s")} | {(tr != null && U.D(tr.Get("game_busiest_thread_pct")) > 0 ? tr.Get("game_busiest_thread_pct") : "")} |"); }
            Add("The worst frames (stutters)", $"{Frames.Hitches(isSlow)} stutters (over twice the usual frame just before, and 8 ms or more over it). The longest, with the PC's state that second. Likely causes of these: {string.Join(", ", causes.GroupBy(c => c).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()})"))}." + (worst.Count > 0 && times[worst[0]] - firstAt < 0.3 ? " The one at the very start is the first frame after timing began and may be a measuring artifact." : ""), null, wt);
            StutterCauses(causeOf); HitchAutopsy(worst, causes);
        }

        // Stutter to cause: every stutter of the run (not only the longest) is given its cause, and the time lost to
        // each cause is added up: the cause at the top is the one fix to aim at.
        void StutterCauses(Func<int, string> causeOf)
        {
            var lost = new Dictionary<string, double>(); var cnt = new Dictionary<string, int>();
            for (int i = 0; i < frameMs.Length; i++)
            {
                if (!isSlow[i]) continue; var cause = causeOf(i);
                lost[cause] = (lost.TryGetValue(cause, out var lv) ? lv : 0) + frameMs[i] - usualOf[i]; cnt[cause] = (cnt.TryGetValue(cause, out var cv) ? cv : 0) + 1;
            }
            double all = lost.Values.Sum();
            if (all > 0)
            {
                var rank = lost.OrderByDescending(k => k.Value).ToList(); var rt = new List<string> { "| Cause | Share of the stutter time | Stutters | Time lost (ms) |", "|---|---|---|---|" };
                foreach (var k in rank) rt.Add($"| {k.Key} | {100 * k.Value / all:0}% | {cnt[k.Key]} | {k.Value:0} |");
                Add("What the stutter time was spent on", $"{100 * rank[0].Value / all:0}% of the stutter time is {StutterWords(rank[0].Key)}. In all the stutters cost {all:0} ms beyond the usual frame time ({100 * all / frameMs.Where(v => v > 0).Sum():0.0}% of the timed seconds).", null, rt);
                json["stutter_causes"] = rank.Select(k => (object)new Dictionary<string, object> { ["cause"] = k.Key, ["share_pct"] = Math.Round(100 * k.Value / all), ["stutters"] = cnt[k.Key], ["lost_ms"] = Math.Round(k.Value) }).ToArray();
            }
        }

        // Hitch autopsy: the half second round each of the three longest frames, frame by frame.
        void HitchAutopsy(List<int> worst, List<string> causes)
        {
            var at = new List<string>();
            foreach (var w in worst.OrderByDescending(i => frameMs[i]).Take(3).OrderBy(i => times[i]))
            {
                at.Add($"**At {times[w] - firstAt:0.0} s: a {frameMs[w]:0.0} ms frame ({causes[worst.IndexOf(w)]})**"); at.Add(""); at.Add("| ms from the hitch | Frame (ms) | CPU busy | CPU waiting | Card busy | Card waiting | In Present |"); at.Add("|---|---|---|---|---|---|---|");
                for (int i = 0; i < pm.Count; i++) if (Math.Abs(times[i] - times[w]) <= 0.25) at.Add($"| {1000 * (times[i] - times[w]):+0;-0;0} | {(i == w ? "**" + frameMs[i].ToString("0.0") + "**" : frameMs[i].ToString("0.0"))} | {pm.N(i, "MsCPUBusy"):0.0} | {pm.N(i, "MsCPUWait"):0.0} | {pm.N(i, "MsGPUBusy"):0.0} | {pm.N(i, "MsGPUWait"):0.0} | {pm.N(i, "MsInPresentAPI"):0.0} |");
                at.Add("");
            }
            Add("Hitch autopsy", ("The half second round each of the three longest frames. CPU busy long with the card waiting: the game or its shader compiler held the frame. Card busy long: the card did. Long in Present or CPU waiting: the frame was held up handing over to the card or " + sys.Name + "."), null, at);
        }
    }
}
