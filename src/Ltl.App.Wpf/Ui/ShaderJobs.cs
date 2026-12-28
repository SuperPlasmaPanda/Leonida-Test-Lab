// The line of builds whose shaders an AI agent was asked to make (shader_jobs, ShaderLine.cs), worked through one after another. It uses
// as many threads as the PC's memory allows, at low priority, and gives way at once to Play, any game, the person's tests and timed jobs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Ltl
{
    public partial class MainUi
    {
        bool warmLine, linePaused, lineAsking; string lineHold; (KnownBuild Build, string Mode)? playAfter;   // (warmLine: the warm-up going on is one of the line; linePaused: it was ended to go on later; playAfter: Play was pressed meanwhile)

        // Every 3 s, on the window's thread.
        void ShaderJobs()
        {
            if (!ListsIn) return;   // (just started: no build is known yet, and one in the line would be taken out as unknown)
            var line = ShaderLine.Look(); if (line.Waiting.Count == 0 && !warmLine) { lineHold = null; return; }
            bool play = playProc != null && !playProc.HasExited || playAfter != null || Runner.PlayAsked != null || File.Exists(Lab.R("play-request.txt"));
            var game = play ? "a build is being played" : foreignGame is string f ? $"a game is running ({f})" : null;
            lineHold = ShaderLine.Hold(Runner.Current, game, Lab.QueueFiles(Lab.Queue).Select(x => (IEnumerable<string>)U.Lines(x)), PcTurns.Look());
            if (warmLine) { if (lineHold != null) PauseLine(); else if (warming != null && !line.Waiting.Contains(warming)) StopWarm(); return; }   // (taken out of the line by its agent: ended for good)
            if (lineHold != null || warming != null || lineAsking || Runner.Cleaning || runtimesFor != null) { lineHold ??= warming != null ? "another build's are being made" : null; return; }
            var next = line.Waiting[0]; var k = FindBuild(next);
            if (k == null) { ShaderLine.Ended(next, "not made: no such build in the Lab", 0); return; }
            // (which warm-up a build has is asked of its program, which can take seconds: never on the window's thread)
            lineAsking = true; Task.Run(() => { try { return WarmCmd(k.Exe); } catch { return null; } }).ContinueWith(t => win.Dispatcher.BeginInvoke(new Action(() =>
            {
                lineAsking = false; if (t.Result == null) { ShaderLine.Ended(next, "not made: this build has no warm-up (it makes its shaders while the game runs)", 0); return; }
                if (warming == null && Runner.Current == null) { WarmShaders(k, line: true); SafeRefresh(); }
            })));
        }
        void PauseLine() { if (!warmLine || linePaused) return; linePaused = true; StopWarm(); }
        // Play while one of the line is being made: that one gives way, and the game starts as soon as it has ended.
        bool PlayAfterLine(KnownBuild k, string mode)
        {
            if (!warmLine) return false; playAfter = (k, mode); PauseLine(); Toast("Starting in a moment", $"{U.Pretty(warming)[0]}'s shaders pause while you play", Txt2C, null); return true;
        }
        // (on the window's thread, when a warm-up of the line is over)
        void LineEnded(string build, bool ok, bool stopped, string why, double minutes)
        {
            bool paused = linePaused; warmLine = linePaused = false; try { File.Delete(ShaderLine.NowFile); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (paused && !ok) Runner.Event($"shaders of {build}: paused after {minutes:0.0} min; they go on later from what is made");
            else { ShaderLine.Ended(build, ok ? "made" : stopped ? "stopped: what it made is kept" : "failed: " + why, minutes); Runner.Event($"shaders of {build}: {(ok ? "made" : stopped ? "stopped" : "failed: " + why)} ({minutes:0.0} min)"); }
            if (playAfter is { } play) { playAfter = null; try { StartPlay(play.Build, play.Mode); } catch (Exception ex) { NotPlayed($"Could not start {play.Build.Name}: {ex.Message}"); } }
        }
        // (a build's own program may set itself back to normal: asked again while it runs)
        static void Gently(Process p) { try { if (p != null && !p.HasExited && p.PriorityClass != ProcessPriorityClass.BelowNormal) p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
    }
}
