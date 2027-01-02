// How long a deck spin is timed. By default two full turns of the camera, 44 s: one turn takes 22 s and the fps differs by a
// third with the direction, so a run of 20 s (the default up to 3.0.2) could miss a different part of the view each time (Max, 23 Dec
// 2026). A run's own length stands in its queue file (TIMED=) and in its run.json, and results of different lengths are kept
// apart: nothing here changes a length that was saved, queued or measured.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    internal static class SpinLength
    {
        internal const int Turn = 22, Default = 2 * Turn, WarmUp = 20;
        internal static readonly int[] Choices = { 20, Default, 60, 90 };   // (Settings > Timed seconds)
        // The length of a new deck spin: the person's own (Settings, TimedSeconds), else the default.
        // (Until 3.2 the window wrote its 20 s down each time its settings were closed, so a 20 says nothing about what the person wants, and only
        //  the default length is the same every time (LockedTest): it is taken as not chosen unless it was saved since, with Chosen.)
        internal const string Chosen = "TimedSecondsChosen";
        internal static int Own { get { int s = Lab.GetInt("TimedSeconds", Default, 10, 180); return s == 20 && Lab.Get(Chosen, "") != "1" ? Default : s; } }
        // A warm-up is never counted, so it need not see every view twice: as long as before, unless the person chose a length.
        internal static int OfWarmUp => Lab.GetInt("TimedSeconds", WarmUp, 10, 180);
        internal static int For(string label) => Runner.IsWarmUp(label) ? OfWarmUp : Own;

        // The lines of a new test (the first is its name) with its length written in, where they say none and it is a deck spin.
        // (a file that says none is timed for 30 s, as it always was: its length is what it was queued with)
        internal static void Write(List<string> lines, string label)
        {
            if (lines.Any(l => QueueCheck.Key(l) == "TIMED") || !string.IsNullOrWhiteSpace(U.Key(lines, "ROUTE")) || U.Key(lines, "PREPARE") == "1") return;
            lines.Add("TIMED=" + For(label));
        }

        // Two deck spins queued to be compared, each as its last run was: both timed for the longer of their lengths, or the runs of
        // the one from before the default changed and of the other would get no verdict.
        internal static void Same(List<string> a, List<string> b)
        {
            if (!string.IsNullOrWhiteSpace(U.Key(a, "ROUTE")) || !string.IsNullOrWhiteSpace(U.Key(b, "ROUTE"))) return;
            int of(List<string> l) => Report.TimedSeconds(U.Key(l, "TIMED"));
            int x = of(a), y = of(b); if (x == y) return;
            var shorter = x < y ? a : b; shorter.RemoveAll(l => QueueCheck.Key(l) == "TIMED"); shorter.Add("TIMED=" + Math.Max(x, y).ToString(U.Inv));
        }

        // The seconds a finished deck spin was timed for: its report's, else its settings file's. 0 for a camera flight, whose
        // length is its route's.
        internal static int Of(object report, string label)
        {
            if (!string.IsNullOrWhiteSpace(Json.S(report, "route"))) return 0;
            if (Json.N(Json.At(report, "measurement"), "requested_seconds") is double s && s > 0) return (int)s;
            var lines = U.Lines(Lab.R(label + "-switches.txt"));
            return string.IsNullOrWhiteSpace(U.Key(lines, "ROUTE")) ? Report.TimedSeconds(U.Key(lines, "TIMED")) : 0;
        }

        internal static SpinKind KindOf(object report, string label) => new SpinKind(Of(report, label), LockedTest.Was(report), TestBlur.Of(report) != "off", RulesHere.PrintOf(report));

        // Of runs in the order they were made: those as long as the newest, and locked as it is. What a build shows is made of these;
        // its other runs are listed with it, never averaged or ranked with them.
        internal static List<T> LikeNewest<T, K>(IEnumerable<T> runs, Func<T, K> kind)
        {
            var all = runs.ToList(); if (all.Count == 0) return all;
            K now = kind(all[all.Count - 1]); return all.Where(r => Equals(kind(r), now)).ToList();
        }

        // About how long queued tests take: a deck spin 3 minutes, and what it is longer than the 20 s that was reckoned with; a route by its own seconds.
        internal static double Minutes(IEnumerable<string> queueFiles) => queueFiles.Sum(f => MinutesOf(U.Lines(f)));
        internal static double MinutesOf(IEnumerable<string> lines) =>
            U.Key(lines, "ROUTE") is { } route && route.Trim() != "" ? RouteBench.Minutes(route.Trim()) : 3 + Math.Max(0, Report.TimedSeconds(U.Key(lines, "TIMED")) - 20) / 60.0;
    }
}
