// After the timed seconds of a test (see RunnerSteps.cs): the captures that follow them, and saving the recordings.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    public static partial class Runner
    {
        static bool AfterTiming(Run r, string exe, int pid, int timedFrom, Rgp.Session rgpSession)
        {
            bool rgpOn = false;
            // RGP=1: one frame, after the timed seconds (the timed numbers never pay for the capture itself).
            if (rgpSession != null)
            {
                if (timedFrom >= 0 && Os.Processes.Alive(pid))
                {
                    r.Progress("Taking the Radeon GPU Profiler capture", 98);
                    var res = Rgp.Capture(rgpSession, () => Os.Processes.Alive(pid)); rgpOn = res == "saved";
                    Event($"{r.Label}: Radeon GPU Profiler capture {(rgpOn ? $"saved: {r.Label}.rgp ({new FileInfo(rgpSession.Output).Length / 1048576} MB)" : "not saved: " + res + $" (see {r.Label}-rgp.log)")}");
                }
                Rgp.Stop(rgpSession);
            }
            // AFTER=<seconds> (1 = 10 s): a diagnostic recording made after the timed seconds, while the game still runs, so
            // the timed numbers never pay for it. Windows' own recorder (CPU, card, disk: any card): <run>-after-wpr.etl. Any step that fails is said and the run goes on.
            if (int.TryParse(r.Key("AFTER"), out var afterSecs) && afterSecs > 0 && timedFrom >= 0 && Os.Processes.Alive(pid))
            {
                afterSecs = afterSecs == 1 ? 10 : Math.Min(afterSecs, 60); r.Progress("Recording for diagnosis, after the timed seconds", 98);
                try
                {
                    if (Captures.MakeRoom(Captures.TraceMbPerSecond * afterSecs, r.Label, Event) is string noAfter) throw new Exception("not recorded after the timed seconds: " + noAfter);   // about 150 MB a second for Windows' recorder, as measured
                    var ws = Os.Helper.Request("wpr", new[] { "start", r.Label + "-after", "CPU,GPU,DiskIO", pid.ToString() }, 130000); bool wOn = ws.StartsWith("ok");
                    for (int i = 0; i < afterSecs && Os.Processes.Alive(pid); i++) Sleep(1000);
                    string wsaved = "not started: " + ws; if (wOn) { var a = Os.Helper.Request("wpr", new[] { "stop", r.Label + "-after", "etl-only" }, 660000); wsaved = a.StartsWith("ok") ? $"{Path.GetFileName(Captures.NewTrace(r.Label + "-after"))} ({long.Parse(a.Substring(3)) / 1048576} MB)" : "not saved: " + a; }
                    if (File.Exists(Captures.NewTrace(r.Label + "-after"))) AfterReadout(r.Label, exe, r.Tree);
                    Event($"{r.Label}: recorded {afterSecs} s after the timed seconds. {(Os.Name == "Linux" ? "Recorder" : "Windows recorder")}: {wsaved}.");
                }
                catch (StopRunner) { throw; }
                catch (Exception e) { Event($"{r.Label}: the recording after the timed seconds failed ({e.Message}); the run's result is not affected"); }
            }
            return rgpOn;
        }

        internal static string[] WprStopArguments(string label, bool exportCsv) =>
            new[] { "stop", label, exportCsv ? "csv" : "etl-only" };

        // A run whose frames PresentMon did not see: the next ones would not be timed either until the cause is
        // fixed, so the queue waits (pause_queue resume, or the window) instead of running them all for nothing.
        static void PauseForNoFrames(string label)
        {
            int n = 0;
            try
            {
                Directory.CreateDirectory(Lab.Paused);
                if (Directory.Exists(Lab.Queue)) foreach (var f in Directory.GetFiles(Lab.Queue, "*.txt")) { try { File.Move(f, Data.FreePath(Lab.Paused, Path.GetFileName(f))); n++; } catch (IOException) { } }
            }
            catch (Exception e) { Diagnostics.Log("pause the queue", e); }
            if (n > 0) Event($"{label}: the queue is paused ({n} tests) because {FrameTimer.Name} saw no frames: the next runs would not be timed either. Resume it once frames are seen again.");
        }

        static void FinishCaptures(Run r, bool wprOn, bool routeMode)
        {
            U.KillGame();
            if (routeMode) RemoveInputStubs();
            if (wprOn)
            {
                r.Progress("Saving the recording", 99);
                bool exportCsv = r.Has("WPR_CSV=1");
                var a = Os.Helper.Request("wpr", WprStopArguments(r.Label, exportCsv), exportCsv ? 1560000 : 660000);
                Event($"{r.Label}: {(Os.Name == "Linux" ? "recording" : "WPR trace")} {(a.StartsWith("ok") ? $"saved: {Path.GetFileName(Captures.NewTrace(r.Label))} ({long.Parse(a.Substring(3)) / 1048576} MB)" : "not saved: " + a)}");
            }

        }
    }
}
