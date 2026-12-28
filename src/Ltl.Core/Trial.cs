// A trial: a new camera flight, or a new version of the Lab's own flight add-on, tried without touching the Lab's or the build's files.
//   TRIAL=1        off every leaderboard and never shared or reported (RunValid); runs of one trial still stand side by side in ab_summary
//   ADDON=<file>   this flight add-on for this run only, in place of the Lab's: put beside the game as the Lab's own is, by the same
//                  list (StagedFile), so it is taken away again after the run, or at the next start when the PC stopped in it
//   TRIAL_STOP=1   a route that tells of a trial's fault and flies on ("bench route: trial: ...") is stopped there
// The route and the add-on are copied to Data\Trials\<name> when the trial is queued: what was queued is what runs, however the
// original changes meanwhile. Their fingerprints are kept with the run ("trial" in run.json).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class Trial
    {
        public static string Folder => Path.Combine(Lab.Data, "Trials");
        public static bool Is(IEnumerable<string> lines) => (lines ?? new string[0]).Contains("TRIAL=1");
        static string FileOf(string label) => Lab.R(label + "-trial.txt");

        // The add-on a run asked for; null: the Lab's own. Written down with the route's before the game starts, over an earlier try's.
        public static string AddOn(string label, IList<string> lines, string route)
        {
            var addon = (U.Key(lines, "ADDON") ?? "").Trim(); if (!Is(lines)) return null;
            if (addon != "" && !File.Exists(addon)) throw new FileNotFoundException("The trial's add-on is not there: " + addon);
            U.Write(FileOf(label), string.Join("\r\n", new[] { ("route", route), ("addon", addon) }.Where(x => !string.IsNullOrEmpty(x.Item2)).SelectMany(x => new[] { $"{x.Item1}={x.Item2}", $"{x.Item1}_sha256={StagedFile.Hash(x.Item2)}" })) + "\r\n");
            return addon == "" ? null : addon;
        }
        // For run.json; null: no trial.
        public static Dictionary<string, object> Report(string label, IEnumerable<string> lines) => !Is(lines) ? null
            : U.Lines(FileOf(label)).Select(l => l.Split(new[] { '=' }, 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => (object)p[1]);

        // A file kept for a trial under its own name (a route's name is its test's); the path of the copy.
        public static string Keep(string trial, string side, string file)
        {
            var to = Path.Combine(Folder, trial, side, Path.GetFileName(file)); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(file, to, true); return to;
        }
    }
}
