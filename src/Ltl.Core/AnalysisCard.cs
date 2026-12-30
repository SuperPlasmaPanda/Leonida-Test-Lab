// The graphics card's time by pass: from the build's own log, from the Lab hook or the Lab's card timer, and what the card was on
// when it crashed.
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
        // Where the card's time goes, by the build's own timer (a run with CARDTIMES=1): the passes of the timed seconds.
        void CardPasses()
        {
            try
            {
                var part = TimedPart.Of(Json.S(run, "label") ?? ""); if (part.Start == null) part = null;
                // (none in the timed seconds: the whole log is read instead, and the text says so, not "in the timed seconds")
                var ctr = CardTimes.Read(log, part); bool whole = part == null; if (ctr.Lines == 0 && part != null) { ctr = CardTimes.Read(log, null); whole = true; }
                if (ctr.Lines > 0)
                {
                    File.WriteAllLines(F("card-times.csv"), new[] { "pass,ms_per_frame,times_per_frame,longest_ms" }.Concat(ctr.Kinds.Select(k => $"\"{k.Name.Replace("\"", "'")}\",{k.Ms.ToString("0.###", U.Inv)},{k.PerFrame.ToString("0.#", U.Inv)},{k.Longest.ToString("0.###", U.Inv)}")));
                    BarChart(F("analysis-card-passes.png"), "The card's time by pass (ms a frame)", ctr.Kinds.Take(20).Select(k => Tuple.Create(k.Name.Length > 60 ? k.Name.Substring(0, 60) : k.Name, k.Ms)).ToList(), "ms");
                    Add("Where the card's time goes, pass by pass", $"From the build's own timer, {ctr.Lines} reports{(!whole ? " in the timed seconds" : part != null ? " from the whole log (none fell in the timed seconds, so these are not the timed seconds' passes)" : " from the whole log (the timed seconds are not known)")}: " + (ctr.QueuesKnown ? $"the graphics queue was busy {ctr.Graphics:0.0} ms a frame and the compute queue {ctr.Compute:0.0} ms (the two run at once, so a pass's time holds what the other queue took from it)" : "the reports did not give the queues' busy times") + ". Every pass: card-times.csv.", "analysis-card-passes.png",
                        new[] { "| Pass | ms a frame | Times a frame | Longest (ms) |", "|---|---|---|---|" }.Concat(ctr.Kinds.Take(25).Select(k => $"| {k.Name.Replace("|", "/")} | {k.Ms:0.00} | {k.PerFrame:0.#} | {k.Longest:0.00} |")).ToList());
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }

        // The build's own timings through the Lab hook (hook\SPEC.md), when it carries it: <run>-hook.json (HookRecord).
        void LabHook()
        {
            try
            {
                var hk = HookRecord.Load(Json.S(run, "label") ?? "");
                if (hk == null) return;
                Func<string, List<Dictionary<string, object>>> items = key => (Json.At(hk, key) as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
                Func<Dictionary<string, object>, string> nm = d => (Json.S(d, "name") ?? "").Replace("|", "/");
                Func<Dictionary<string, object>, double> ms = d => Json.N(d, "ms_a_frame") ?? 0;
                var card = items("card_by_game_phase").Concat(items("card_work")).OrderByDescending(ms).ToList(); var cpu = items("cpu_jobs").Where(d => nm(d) != "idle").ToList();
                bool labTimer = Json.S(hk, "build") == "card timer";   // (the Lab's own card timer, put into the game: it knows the game's frames only with the Lab's add-on beside it, on Linux)
                string hkFrames = labTimer && (Json.N(hk, "game_frames_per_s") ?? 0) <= 0 ? $"{Json.N(hk, "frames_shown_per_s") ?? 0:0.0} frames shown a second" : $"{Json.N(hk, "game_frames_per_s") ?? 0:0.0} game frames and {Json.N(hk, "frames_shown_per_s") ?? 0:0.0} frames shown a second";
                if (card.Count > 0)
                {
                    BarChart(F("analysis-hook-card.png"), "The card's time, as the build tells it (ms a frame)", card.Take(20).Select(d => Tuple.Create(nm(d).Length > 60 ? nm(d).Substring(0, 60) : nm(d), ms(d))).ToList(), "ms");
                    Add(labTimer ? "Where the card's time goes (the Lab's card timer)" : "Where the card's time goes, as the build tells it (Lab hook)", labTimer ? $"The Lab's card timer was put into the game and timed the card's work on some of the frames, over the timed seconds ({hkFrames}): by the game's own names for its work where it gives them (its debug labels), else by the kind of work (its targets' size)." : $"The build carries the Lab hook: its own timer, over the timed seconds ({hkFrames}). Game phases where the build records them on the game's thread, else the kind of work (its targets' size).", "analysis-hook-card.png",
                        new[] { "| On the card | ms a frame | Times a frame | Longest (ms) |", "|---|---|---|---|" }.Concat(card.Take(25).Select(d => $"| {nm(d)} | {ms(d):0.00} | {Json.N(d, "count_a_frame") ?? 0:0.#} | {Json.N(d, "longest_ms") ?? 0:0.00} |")).ToList());
                }
                var rows = items("card_rows");
                if (rows.Count > 0)
                    Add("The card's time by the game's own passes (Lab hook)", "The same rows in every build: the game's passes by their number in the game, the build's additions by a standard tag, the rest by the game's shader or by what it draws into (\"probably\": a guess from its shape). Each pass shows its heaviest work.", null,
                        new[] { "| On the card | What | Heaviest in it | ms a frame |", "|---|---|---|---|" }.Concat(rows.Take(25).Select(d => $"| {nm(d)} | {Json.S(d, "kind")} | {(Json.S(d, "top") ?? "").Replace("|", "/")} | {ms(d):0.00} |")).ToList());
                if (cpu.Count > 0)
                    Add(labTimer ? "The game's render phases on the CPU (the Lab's add-on)" : "The build's own CPU jobs (Lab hook)", labTimer ? "Time a frame the game spent recording each of its render phases, as the Lab's add-on timed them in the game (the same as a build's Lab hook names them, \"title records phase …\"), summed over all its threads (so phases recorded on several threads can add up to more than a frame)." : "Time a frame in each named job of the build, summed over all its threads (so jobs on several threads can add up to more than a frame).", null,
                        new[] { "| Job | ms a frame | Times a frame | Longest (ms) |", "|---|---|---|---|" }.Concat(cpu.Take(25).Select(d => $"| {nm(d)} | {ms(d):0.00} | {Json.N(d, "count_a_frame") ?? 0:0.#} | {Json.N(d, "longest_ms") ?? 0:0.00} |")).ToList());
                if (labTimer && card.Count == 0) NoCardTimes();
                HookReadings(hk); HookStutters(hk);
                json["lab_hook"] = hk;
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }

        void NoCardTimes()
        {
            var log = U.Lines(Lab.R((Json.S(run, "label") ?? "") + "-timer.log")).ToList(); var why = CardTimerLog.WhyNoTimes(log); if (why == null) return;
            json["card_times_missing"] = why;
            Add("Where the card's time goes: not known for this run", "The Lab's card timer was in the game but has no times: " + why + ". The fps and frame times are not affected." + (CardTimerLog.NoCrashTrail(log) ? " It could not keep a trail for a graphics card crash either." : ""), null, null);
        }

        void HookReadings(Dictionary<string, object> hk)
        {
            var tr = Json.At(hk, "timer_readings") as Dictionary<string, object>;
            if (tr == null || tr.Count == 0) return;
            Func<string, string, double> v = (n, k) => Json.N(Json.At(tr, n) as Dictionary<string, object>, k) ?? 0;
            var lines = new List<string> { "| Reading | Value |", "|---|---|" };
            double rw = v("render size", "a"), rh = v("render size", "b"), ow = v("output size", "a"), oh = v("output size", "b");
            if (rw > 0) lines.Add($"| Render size (what the game draws its scene at) | {rw:0}x{rh:0}{(ow > 0 ? $" ({100 * rw / ow:0}% of the output's width)" : "")} |");
            if (ow > 0) lines.Add($"| Output size (what's shown) | {ow:0}x{oh:0} |");
            lines.Add($"| Ray tracing | {(v("ray tracing", "b") > 0 ? $"on: {v("ray tracing", "b"):0.#} ray passes and {v("ray tracing", "a"):0.#} scene structure builds a frame" : v("ray tracing", "a") > 0 ? $"on: {v("ray tracing", "a"):0.#} scene structure builds a frame (its rays are traced inside other shaders)" : "off (no ray tracing structures built)")} |");
            // Frame generation: frames shown (PresentMon) against the frames the game hands over (the timer's present count).
            double shownFps = Json.N(fr ?? new Dictionary<string, object>(), "fps_average") ?? 0, handed = Json.N(hk, "frames_shown_per_s") ?? 0;
            bool blind = sys.Name == "Linux" && tr.Keys.Any(k => k.StartsWith("loaded: ") && Regex.IsMatch(k, "(?i)dlssg|framegen|libxess_fg"));   // (both counts are taken at the same place there: generated frames would be in both)
            if (blind) lines.Add("| Frame generation | not told: the game loaded its files, and on Linux the Lab cannot tell a generated frame from the game's own |");
            else if (shownFps > 0 && handed > 0) lines.Add($"| Frame generation | {(shownFps > handed * 1.6 ? $"on: {shownFps:0} frames shown a second from {handed:0} the game made" : "off: every frame shown was one the game made")} |");
            var loaded = tr.Keys.Where(k => k.StartsWith("loaded: ")).Select(k => k.Substring(8)).ToList();
            if (loaded.Count > 0) lines.Add($"| Upscaler and frame generation files the game loaded (loaded is not the same as switched on) | {string.Join(", ", loaded)} |");
            lines.Add($"| The frame's own thread waiting for the card | {v("waits", "a"):0.00} ms a frame |");
            if (tr.ContainsKey("waits on other threads")) lines.Add($"| Other threads waiting for the card (does not hold the frame back by itself) | {v("waits on other threads", "a"):0.00} ms a frame |");
            lines.Add($"| Showing frames (present) | {v("waits", "b"):0.00} ms a frame |");
            lines.Add($"| Handing work to the card (submit) | {v("waits", "c"):0.00} ms a frame |");
            lines.Add($"| Shader pipelines made | {v("pipelines made", "a"):0.0} a second, {v("pipelines made", "b"):0.0} ms a second, longest {v("pipelines made", "c"):0} ms |");
            lines.Add($"| Video memory made | {v("memory made", "a"):0.0} MB a second |");
            foreach (var k in tr.Keys.Where(k => k.StartsWith("video memory: ") || k.StartsWith("memory: ")))
                lines.Add($"| {char.ToUpper(k[0]) + k.Substring(1)} | {v(k, "a"):0} MB (most {v(k, "most_a"):0}) |");
            Add("What the card was given (Lab's card timer)", "Read the same way in every build, with no names needed: settings as the card saw them, memory by kind, and where the CPU waited.", null, lines);
        }

        void HookStutters(Dictionary<string, object> hk)
        {
            var ev = (Json.At(hk, "events") as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
            if (ev.Count > 0)
                Add("Stutters and what happened in them (Lab's card timer)", "Each frame that took much longer than the frames before it, with what the card timer saw in that frame.", null,
                    new[] { "| At (s) | What |", "|---|---|" }.Concat(ev.Take(40).Select(d => $"| {Json.N(d, "t") ?? 0:0.0} | {(Json.S(d, "text") ?? "").Replace("|", "/")} |")).ToList());
        }

        void CardCrash()
        {
            try
            {
                var crash = Lab.R((Json.S(run, "label") ?? "") + "-gpu-crash.txt");
                if (File.Exists(crash)) Add("The graphics card crashed", sys.Name == "Windows" ? "Windows' own breadcrumbs, turned on by the Lab's card timer before the game made its device." : "What the card had finished and what it was on, noted on the card itself by the Lab's card timer, and what the graphics driver says of it.", null, File.ReadAllLines(crash).Where(l => l.Trim() != "").Select(l => "    " + l).ToList());
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
    }
}
