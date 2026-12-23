// Queue files are checked when they enter the queue (and again when the runner takes one), so a file the runner
// cannot run as meant is refused with an event line, rather than run and failed (or run with a setting left out)
// without a word. A queue file: line 1 the run's name, then KEY=value lines (`#` lines are notes).
//   Refused: line 1 missing, a KEY=value line or no name for a run (NameProblem); a line that is not KEY=value; a key in small letters; a key the
//   Test Lab does not know (a typo is never passed on silently); the same key twice with different values; no REPO;
//   a value copied with "(from its launcher)" from a run's settings file; LAUNCHER/HOME values it does not know;
//   a number key that is not a number; two --console in ARGS.
//   Noted (the run goes ahead): ARGS=--console with LAUNCHER=1 (the runner leaves the launcher's --console out).
// A refused file is moved to Results\Internal\queue-refused\ (never deleted), with "not run: ..." as its status.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class QueueCheck
    {
        // The keys a person may give in the Benchmark window's settings and in a saved preset (BenchmarkPreset.Parse), with every
        // key the window's own ticks write there. Which build runs and how it starts (REPO, EXE, ARGS, ...) is the window's: not here.
        // Said here only: Known, below, takes them from this list.
        public static readonly HashSet<string> TestOptions = new HashSet<string>(StringComparer.Ordinal)
        {
            "ROUTE", "EXTERNAL", "TIMED", "PRESS", "GUARD", "INPUT_SCRIPT", "WPR", "WPR_CSV",
            "RGP", "CARDTIMES", "NVSMI", "AFTER", "DEEP", "INI", "FEATURES",
            // COMMUNITY=1: a Community test (shared on its own); TIMER=0: without the Lab's card timer (Community.CommunityLines)
            "COMMUNITY", "TIMER",
        };
        // Every key the runner reads (RunnerSteps.cs, Runner.cs), the Test Lab writes (WHY, FROM), or ignores as old.
        public static readonly HashSet<string> Known = new HashSet<string>(TestOptions, StringComparer.Ordinal)
        {
            "REPO", "FETCH", "AUTO", "PREBUILT", "EXE", "ARGS", "LAUNCHER", "MAXSECONDS", "ENTERFROM",
            "RETRY", "REDO", "PRELOAD", "PRELOAD_MINUTES", "PRELOAD_SETTINGS",
            "PREPARE", "PREP", "HOME", "TARGET", "COMPILE", "KIND", "RUN", "PACK_OK", "GET", "BUILD_ONLY", "FLIGHT", "PHASES",
            "PORTABLE_CPP", "MINIMAL_CPP", "WHY", "FROM",
            // SHOWN=<name>: with PREPARE=1, the name the person gave the build being added (Runner.ShownFor)
            "SHOWN",
            // HOOK=0: a Lab-ready build is not asked for its timings (hook\SPEC.md)
            "HOOK", "DRED", "GPUCRASHTEST",
            // BOARD_WHY=<SETTING>: <reason>; ...: why a changed setting was changed, shown with the run on the community board (Community.Changes)
            // CAP=keep: the test's own frame cap, V-sync or pacing lines are kept (every other timed run is uncapped: Runner.Uncapped)
            "BOARD_WHY", "CAP",
            // tools in the run (RunTools.cs): a key here wins over Settings' ToolOn.<id>; TOOLS=0: Settings not used
            "TOOLS", "ONTOP", "SCREEN", "BENCHMARK_PRESET",
            // old: ignored (ENGINE: refused by the runner with its own message); still in old runs' settings files
            // (NSYS, NSYS_METRICS: Nsight Systems runs, tried and left out of 1.2; NSYS=1 is refused below; PIX, PIXGPU: PIX
            // captures, taken out in 3.0, PIX=1 is refused below)
            "PIX", "PIXGPU", "NSYS", "NSYS_METRICS", "TRACY", "TRACY_ALLOC", "TRACY_GPU", "TRACY_PATCH", "CLEAN", "WORLDROWS", "PROFILE", "ENGINE", "NSYSDELAY", "UPROF", "REFERENCE", "VISUAL", "PRESENTMON",
        };
        // Settings passed to the game: VICTORY_ and the build packs' prefixes (packs\*.txt "env=").
        static readonly string[] PackPrefixes = { "XCL_", "SCARLETT_", "VILOCITY_", "ANYXBOXX_", "KELVAROQ_", "KYTY_", "ANYPS5_" };
        static readonly string[] NumberKeys = { "MAXSECONDS", "ENTERFROM", "TIMED", "PRELOAD_MINUTES", "REDO" };

        // A key one or two letters away from a Test Lab key (PRELOAD_MINUTE, TRACY_GPUU) or with a misspelt prefix
        // (VICTROY_X): a typo, not a new setting of a build. Null when it is close to nothing.
        public static string NearMiss(string k)
        {
            if (k.Length >= 5) { var near = Known.FirstOrDefault(x => x != k && Math.Abs(x.Length - k.Length) <= 2 && Dist(x, k) <= 2); if (near != null) return near; }
            int u = k.IndexOf('_'); if (u <= 0) return null; var pre = k.Substring(0, u + 1);
            foreach (var p in new[] { "VICTORY_", "LARP_", "DARNER_" }.Concat(PackPrefixes)) if (pre != p && Dist(pre, p) <= (p.Length >= 6 ? 2 : 1)) return p + k.Substring(u + 1);   // (two swapped letters count 2)
            return null;
        }
        static int Dist(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1]; for (int i = 0; i <= a.Length; i++) d[i, 0] = i; for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++) d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }

        public static bool GameSetting(string key)   // (also true for a whole KEY=value line)
        {
            if (key.StartsWith("VICTORY_") || PackPrefixes.Any(p => key.StartsWith(p))) return true;
            try { return Engine.Prefixes.Any(p => key.StartsWith(p)); } catch { return false; }
        }
        public static bool PassedAsIs(string key) => !Known.Contains(key) && !GameSetting(key) && Regex.IsMatch(key, "^[A-Z][A-Z0-9]*_[A-Z0-9_]+$");
        public static string Key(string line) { var i = line.IndexOf('='); return i > 0 ? line.Substring(0, i) : null; }
        public static string Value(string line) { var i = line.IndexOf('='); return i > 0 ? line.Substring(i + 1) : null; }

        // A run's name: letters A-Z, digits, . _ and -, 114 at most. It names the run's files and folder, and Windows' helper takes no other
        // (Helper.cs SafeName: 120, of which "-after" takes six): it refused the name when the game had loaded, and the run was for nothing.
        // Null: fine, else why not.
        public static string NameProblem(string label)
        {
            if (!Regex.IsMatch(label ?? "", @"^[A-Za-z0-9._-]{1,114}\z")) return $"the run's name can have letters A-Z, digits, dots, - and _ only, 114 at most ({Cut(label ?? "")})";
            // (its folder in Results is the name without -r1: Windows has no folder that ends in a dot, nor one called con or nul)
            var folder = Report.BuildName(label);
            if (folder.EndsWith(".")) return $"the run's name cannot end in a dot before its -r1 ({label})";
            return Regex.IsMatch(folder, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|\z)", RegexOptions.IgnoreCase) ? $"Windows keeps the name {folder} for itself: pick another" : null;
        }

        // The problems that stop this file from running (empty: none). notes: what is worth an event line but runs.
        public static List<string> Problems(IList<string> raw, out List<string> notes)
        {
            notes = new List<string>(); var bad = new List<string>();
            var lines = raw.Select(l => (l ?? "").Trim('﻿').Trim()).Where(l => l != "").ToList();
            if (lines.Count == 0) { bad.Add("the file is empty"); return bad; }
            var label = lines[0];
            if (Regex.IsMatch(label, @"^[A-Z][A-Z0-9_]*=")) bad.Add($"line 1 must be the run's name, not a setting ({label})");
            else if (NameProblem(label) is string no) bad.Add(no);
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 1; i < lines.Count; i++)
            {
                var l = lines[i]; if (l.StartsWith("#")) continue;
                var k = Key(l);
                if (k == null) { bad.Add($"line {i + 1} is not KEY=value ({Cut(l)})"); continue; }
                if (!Regex.IsMatch(k, "^[A-Z][A-Z0-9_]*$"))
                {
                    var up = k.Trim().ToUpperInvariant();
                    bad.Add(Regex.IsMatch(up, "^[A-Z][A-Z0-9_]*$") ? $"{k}: keys are in capitals ({up}), or the line is not read" : $"line {i + 1} is not KEY=value ({Cut(l)})"); continue;
                }
                var v = Value(l);
                // A setting of a build the Test Lab does not know (NAME_SOMETHING=value): passed to the game as it is, with a note.
                // A word on its own that is no key of the Test Lab's is a typo: refused.
                if (!Known.Contains(k) && !GameSetting(k)) { if (NearMiss(k) is string near) bad.Add($"unknown key {k}: did you mean {near}?"); else if (PassedAsIs(k)) notes.Add($"{k} is not a setting the Test Lab knows: it is passed to the game as it is"); else bad.Add($"unknown key {k} (a typo? the keys: lab_guide, \"Queue keys\")"); }
                if (k != "WHY" && v.Contains("(from its launcher)")) bad.Add($"{k}: the value has \"(from its launcher)\" in it (copied from a run's settings file): {Cut(l)}");
                // (a note after a value is given to the game as part of it: VICTORY_X=1  # note reads as "1  # note", likely off)
                if (k != "WHY" && Regex.IsMatch(v, @"\s#")) notes.Add($"{k}: the value has a note after it ({Cut(v)}): it is all passed on as the value, note included (put notes on their own # line)");
                if (seen.TryGetValue(k, out var was)) { if (was != v) bad.Add($"{k} is there twice with different values ({was} and {v}): say it once"); }
                else seen[k] = v;
            }
            Func<string, string> g = k => seen.TryGetValue(k, out var v) ? v : null;
            if (g("GET") == null && string.IsNullOrWhiteSpace(g("REPO"))) bad.Add("no REPO= line (the build's folder)");
            if (g("LAUNCHER") != null && !new[] { "1", "capture", "0" }.Contains(g("LAUNCHER"))) bad.Add($"LAUNCHER={g("LAUNCHER")}: use 1, capture or 0");
            if (g("HOME") != null && g("HOME") != "user" && g("HOME") != "lab") bad.Add($"HOME={g("HOME")}: use user or lab (small letters)");
            if (g("EXTERNAL") != null && g("EXTERNAL") != "deck" && !int.TryParse(g("EXTERNAL"), out _) && !System.Text.RegularExpressions.Regex.IsMatch(g("EXTERNAL"), @"^world(:\d+)?$")) bad.Add($"EXTERNAL={g("EXTERNAL")}: use deck, world, world:<seconds> or a number of seconds");
            foreach (var k in NumberKeys) if (g(k) != null && !int.TryParse(g(k), out _)) bad.Add($"{k}={g(k)}: a whole number");
            foreach (var k in new[] { "RGP", "NVSMI", "TOOLS", "WPR_CSV" }) if (g(k) != null && g(k) != "0" && g(k) != "1") bad.Add($"{k}={g(k)}: use 1 or 0");
            if (g("NSYS") != null && g("NSYS") != "0") bad.Add($"NSYS={g("NSYS")}: Nsight Systems captures are not in this version (its report did not finish saving on the test PC); WPR= records the run instead");
            foreach (var k in new[] { "PIX", "PIXGPU" }) if (g(k) != null && g(k) != "0" && g(k) != "") bad.Add($"{k}={g(k)}: PIX captures were taken out of the Test Lab in 3.0 (each one made the game rebuild its shaders); WPR= records the run instead");
            foreach (var k in new[] { "TRACY", "TRACY_ALLOC", "TRACY_GPU" }) if (g(k) != null && g(k) != "0" && g(k) != "") bad.Add($"{k}={g(k)}: Tracy captures were taken out of the Test Lab (Windows' own recording, WPR=, shows where the time goes)");
            var args = (g("ARGS") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (args.Count(a => a == "--console" || a.StartsWith("--console=")) > 1) bad.Add("ARGS has --console twice: the game stops at once");
            else if (Runner.ConsoleArg(args) == "" || (Runner.ConsoleArg(args) ?? "x").StartsWith("--")) bad.Add("ARGS has --console with no value after it (series-x or series-s)");
            // (no note for ARGS=--console with LAUNCHER=1: that is every normal run, and the runner writes its own event when
            //  it really leaves a launcher's --console out)
            return bad;
        }
        public static List<string> Problems(IList<string> lines) => Problems(lines, out _);
        static string Cut(string s) => s.Length > 120 ? s.Substring(0, 120) + "..." : s;
    }
}
