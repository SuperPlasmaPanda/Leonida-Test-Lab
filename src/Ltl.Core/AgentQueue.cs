// The tools for the queue and the run going on: wait, cancel, pause, skip, start.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    public static partial class Agent
    {
        static void DefineQueue()
        {
            Add("wait_for_runs", "Waits until runs are finished (or the time is up) and returns each one's status and fps. Use after queue_benchmark; call again if some are still going.", new[] { "labels:strings:Run names", "timeout_seconds:integer:Longest wait (default 240, at most 900)" }, new[] { "labels" }, a =>
            {
                var labels = Json.L(a, "labels").Select(x => Convert.ToString(x, U.Inv)).ToList(); if (labels.Count == 0) return "No run named: give their names in labels (list_runs, list_queue).";
                var end = DateTime.Now.AddSeconds(Math.Min(900, I(a, "timeout_seconds", 240))); List<D> st; var gone = new List<string>();
                while (true)
                {
                    bool nothing;
                    lock (turn)
                    {
                        st = labels.Select(l => { var s = Status(l) ?? ""; bool fin = Data.Over(s); var pm = fin ? Data.PmStats(l) : null; return new D { ["label"] = l, ["status"] = s == "" ? null : s, ["finished"] = fin, ["fps"] = (fin ? Json.N(Json.At(SavedResult.ReadReport(l), "frames"), "fps_median") : null) is double saved ? saved : pm != null ? (object)Math.Round(pm[0], 2) : null }; }).ToList();   // (its saved result's: a benchmark's is the average of its parts)
                        // (a name that is nowhere, cancelled or misspelt, never finishes. Looked at twice: a test is between two folders for a moment)
                        var was = gone; gone = st.Where(x => !(bool)x["finished"] && NameInUse((string)x["label"]) == null).Select(x => (string)x["label"]).ToList();
                        nothing = st.All(x => (bool)x["finished"] || (string)x["status"] == RunRecovery.CutTwice || (was.Contains((string)x["label"]) && gone.Contains((string)x["label"])));
                    }
                    var left = (end - DateTime.Now).TotalMilliseconds;
                    if (nothing || left <= 0 || Stopped((int)Math.Min(5000, Math.Max(0, left)))) break;
                }
                var o = new D { ["all_finished"] = st.All(x => (bool)x["finished"]), ["runs"] = st, ["current_run"] = CurrentRun(), ["window_open"] = WindowOpen() };
                var held = st.Where(x => (string)x["status"] == RunRecovery.CutTwice).Select(x => (string)x["label"]).ToList(); if (held.Count > 0) o["held"] = $"Cut off twice in a row (did the PC freeze or go off?): {string.Join(", ", held)}. {RunRecovery.Resume}";
                if (gone.Count > 0) o["not_there"] = $"No test of this name is queued, going on or finished (cancelled, or misspelt): {string.Join(", ", gone)}";
                return o;
            }, waits: true);

            Add("cancel_queued", "Removes queued tests that have not started: by run name, by setup name (all its runs), or all.", new[] { "label:string:A run name, or a setup name (all its runs)", "all:boolean:Everything queued" }, null, a =>
            {
                var gone = new List<string>(); var dest = Lab.R("queue-cancelled"); var lb = S(a, "label");
                if (lb == null && !B(a, "all")) return "Give label (a run or a setup), or all: true.";
                var waiting = QueueFiles().Concat(PausedFiles()).ToArray(); var stuck = new List<string>();
                foreach (var f in B(a, "all") ? waiting : QueuedAs(waiting, lb))
                {
                    var l = U.First(f); Directory.CreateDirectory(dest);
                    try { File.Move(f, Data.FreePath(dest, Path.GetFileName(f))); gone.Add(l); }
                    catch (FileNotFoundException) { }   // (gone meanwhile: the runner took it)
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { stuck.Add($"{l}: {e.Message}"); }   // (held by another program: the others are still taken out)
                }
                var o = new D { ["cancelled"] = gone }; if (stuck.Count > 0) o["not_cancelled"] = stuck; return o;
            });

            Add("pause_queue", "Pauses the queue (the run going on finishes; nothing new starts) or resumes it.", new[] { "resume:boolean:true to resume" }, null, a =>
            {
                string from = B(a, "resume") ? Lab.Paused : Lab.Queue, to = B(a, "resume") ? Lab.Queue : Lab.Paused; Directory.CreateDirectory(to);
                int n = 0; if (Directory.Exists(from)) foreach (var f in Directory.GetFiles(from, "*.txt")) { try { File.Move(f, Data.FreePath(to, Path.GetFileName(f))); n++; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                if (B(a, "resume")) QueuePause.Off(); var going = B(a, "resume") ? null : QueuePause.On();
                if (n == 0) return B(a, "resume") ? "nothing paused: nothing to resume" : going != null ? $"paused: nothing was queued; should {going} have to be done again, that waits too (tests queued from now on start as usual)" : "nothing queued: nothing to pause (tests queued from now on start as usual)";
                return (B(a, "resume") ? "resumed: " : "paused: ") + n + " tests";
            });

            Add("settings_check", "The settings check on any game log: what was asked (KEY=value lines, or a switches/settings file) against what the log shows (upscaler, DLSS mode and preset, Ray Reconstruction, frame cap, blur, picture size, the NVIDIA profile). The same check runs after every run and Play session (settings-check.json).", new[] { "log:string:The game's log file", "settings:string:KEY=value pairs, space- or line-separated", "settings_file:string:A file of KEY=value lines (a run's -switches.txt or a Play session's settings.txt)", "skip:number:Header lines to leave out (3 for a Play log)", "report:boolean:Also file a bug report for each setting that didn't apply (only when bug reports are on in Settings)", "build:string:The build the log is from (for the report)" }, new[] { "log" }, a =>
            {
                var asked = S(a, "settings_file") != null ? U.Lines(S(a, "settings_file")).ToList() : (S(a, "settings") ?? "").Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                var log = File.Exists(S(a, "log")) ? SettingsCheck.Window(SettingsCheck.Plain(File.ReadAllLines(S(a, "log")).Skip(I(a, "skip", 0)).ToArray())) : null;
                if (log == null) return "No such log: " + S(a, "log");
                var r = SettingsCheck.Run(asked, log); var j = SettingsCheck.ToJson(r); j["left_out"] = LeftOut.ToJson(LeftOut.Read(asked, log, null));
                if (B(a, "report")) { var before = Directory.Exists(BugReport.Outbox) ? Directory.GetFiles(BugReport.Outbox).Length : 0; BugReport.FromCheck(r, S(a, "build"), null); j["reports_queued"] = (Directory.Exists(BugReport.Outbox) ? Directory.GetFiles(BugReport.Outbox).Length : 0) - before; j["reports_sent"] = BugReport.SendPending(); j["reports_on"] = BugReport.On; }
                return j;
            });
            Add("skip_run", "Ends the run going on (its game is closed; the runner records it and moves on). Done by the Test Lab window, which must be open, or by `ltl run`.", null, null,
                a => AskedOfWindow("skip", new D()));
            Add("start_tests", "Starts queued tests that are waiting for Windows' permission prompt (the person declined or missed it): the window asks again. The person must click Yes.", null, null,
                a => AskedOfWindow("start_tests", new D()));
        }
    }
}
