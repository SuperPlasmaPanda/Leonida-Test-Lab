// Tells when the Lab's own window stood still: a thread beside it asks the window's thread for an answer every second, and an answer that
// takes more than Limit is a line in window-freezes.txt: how long, what the window was at while it stood, and the last buttons pressed. It is written once
// when it begins to look bad (After), so a Lab that never comes back and is closed by hand leaves a word too, and once when it is over.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace Ltl
{
    static class StandstillWatch
    {
        internal const int Limit = 2000, After = 15000;   // ms
        internal static volatile string Doing = "";   // (the step of the window's refresh last done, or the timer at work: While; "" outside both)
        // Does one timer's work under a name: .NET calls every timer's work the same.
        internal static void While(string what, Action work) { var was = Doing; Doing = what; try { work(); } finally { Doing = was; } }
        // Something slow that the window did not wait for.
        internal static void Note(string what) => U.Log(Log, $"{DateTime.Now:s} {what}");
        // The piece of work the window's thread has in hand (Shell.TellWork; null between two: then it draws, or is in Windows' hands), looked
        // at only when it stands still: its name says whose work it is.
        internal static volatile Func<string> Work;
        static string At()
        {
            var at = new List<string>(); if (Doing != "") at.Add(Doing);
            try { if (Work != null) at.Add(Work() is { Length: > 0 } work ? "work: " + work : "no work of its own in hand"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return string.Join("; ", at);
        }
        internal static string Log => Lab.R("window-freezes.txt");

        internal static void Start(Dispatcher window, Func<string> trail) => new Thread(() => Watch(ask => window.BeginInvoke(ask, DispatcherPriority.Normal), () => window.HasShutdownStarted, trail)) { IsBackground = true, Name = "standstill watch" }.Start();

        // ask: hands the window's thread something to run. Ends when over says so.
        internal static void Watch(Action<Action> ask, Func<bool> over, Func<string> trail)
        {
            while (!over())
            {
                using var answered = new ManualResetEventSlim(); var asked = Stopwatch.StartNew(); long last = 0, slept = 0; bool told = false; string at = null; var paused = GC.GetTotalPauseDuration();
                try { ask(() => { try { answered.Set(); } catch (ObjectDisposedException) { } }); } catch (InvalidOperationException) { return; }   // (the window has closed)
                while (!answered.Wait(250) && !over())
                {
                    // (this thread stood still as well: the PC slept, or had no time for the Lab at all. That is not the window's doing)
                    long now = asked.ElapsedMilliseconds; if (now - last > 3000) slept += now - last; last = now;
                    if (at == null && now - slept > Limit / 2) at = At();   // (while it stands: afterwards the window is at something else)
                    if (!told && now - slept > After) { told = true; Tell($"the window has stood still for {(now - slept) / 1000.0:0.0} s and still does", at, trail); }
                }
                long took = asked.ElapsedMilliseconds; if (took - last > 3000) slept += took - last;
                double tidied = (GC.GetTotalPauseDuration() - paused).TotalSeconds;
                if (took - slept > Limit && !over()) Tell($"the window stood still for {((took - slept) / 1000.0).ToString("0.0", U.Inv)} s", (at ?? "") + (tidied > 0.2 ? $"; {tidied.ToString("0.0", U.Inv)} s of it the whole Lab waited while its memory was tidied" : ""), trail);
                Thread.Sleep(1000);
            }
        }
        static void Tell(string what, string did, Func<string> trail)
        {
            var pressed = trail();
            U.Log(Log, $"{DateTime.Now:s} {what}" + (did != "" ? "; it was at: " + did : "") + (pressed != "" ? "\r\n    last buttons: " + pressed : ""));
        }
    }
}
