// Every key of a queue file, one line each: a new one is added here and nowhere else (AGENTS.md says to a person what each does, docs/linux-parity.md
// has its row, and tests/parity.py fails without one). What a run does with a key stands where it is read: RunnerSteps.cs and the other Runner files.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    [Flags]
    enum KeyIs
    {
        Any = 0,
        // A person may give it in the Benchmark window's settings and in a saved preset (BenchmarkPreset.Parse), with every key the window's own ticks
        // write there. Which build runs and how it starts (REPO, EXE, ARGS, ...) is the window's: no option.
        Option = 1,
        // It says something of that one run and not of its settings: why, who asked, when, and the runner's own marks. Two runs that differ only in these
        // ran with the same settings, and a repeat has none of the old run's.
        Mark = 2,
        // A tool that records in the run (RunTools.cs): it wins over Settings' ToolOn.<id>, and other tools chosen for a run take its place.
        Tool = 4,
        // Its value is a whole number.
        Number = 8,
        // Taken out of the Test Lab, or never in it: ignored, as it still stands in old runs' settings files.
        Old = 16,
    }

    // Words: the only values the runner knows (any other was once taken as if the line weren't there, and said nothing). Gone: such a run is refused, with this reason.
    sealed record QueueKey(string Name, KeyIs Is = KeyIs.Any, string Words = null, string Gone = null)
    {
        const KeyIs Option = KeyIs.Option, Mark = KeyIs.Mark, Tool = KeyIs.Tool, Number = KeyIs.Number, Old = KeyIs.Old;
        const string OnOff = "1 0";
        const string NoTracy = "Tracy captures were taken out of the Test Lab (Windows' own recording, WPR=, shows where the time goes)";
        const string NoPix = "PIX captures were taken out of the Test Lab in 3.0 (each one made the game rebuild its shaders); WPR= records the run instead";
        const string NoNsys = "Nsight Systems captures are not in this version (its report did not finish saving on the test PC); WPR= records the run instead";

        public static readonly QueueKey[] All =
        {
            // the test
            new("ROUTE", Option), new("EXTERNAL", Option), new("TIMED", Option | Number), new("PRESS", Option, OnOff), new("OWNWAY", Option, OnOff), new("GUARD", Option, OnOff),
            new("INPUT_SCRIPT", Option), new("INI", Option), new("FEATURES", Option),
            new("COMMUNITY", Option),              // =1: a Community test (shared on its own: Community.CommunityLines)
            new("TIMER", Option, OnOff),           // =0: without the Lab's card timer
            new("LOCKED", Option, OnOff),          // =0: the older version of the deck spin or camera flight, its cars, people, wind and clouds left to the game; =1: a try where they are not known to work yet (LockedTest.cs)
            // recordings
            new("WPR", Option | Tool), new("WPR_CSV", Option, OnOff), new("RGP", Option | Tool, OnOff), new("CARDTIMES", Option), new("NVSMI", Option | Tool, OnOff), new("AFTER", Option), new("DEEP", Option | Tool),
            new("VIDEO", Option, OnOff),           // =1: the run is filmed (Film.cs). It is made only for its video and never counts
            // marks
            new("WHY", Mark), new("FROM", Mark), new("REDO", Mark | Number), new("TOUCHED", Mark | Number), new("RETRY", Mark),
            new("WHEN", Mark, "now"),              // =now: an agent's test that doesn't wait until the person is away (Away.cs)
            // which build, and how it is got, built and started
            new("REPO"), new("FETCH"), new("AUTO"), new("PREBUILT"), new("EXE"), new("ARGS"), new("LAUNCHER", Words: "1 capture 0"), new("MAXSECONDS", Number), new("ENTERFROM", Number),
            new("PRELOAD"), new("PRELOAD_MINUTES", Number), new("PRELOAD_SETTINGS"), new("PREPARE"), new("PREP"), new("HOME", Words: "user lab"), new("TARGET"), new("COMPILE"),
            new("KIND"), new("RUN"), new("PACK_OK"), new("FETCH_OK"), new("GET"), new("BUILD_ONLY"), new("PORTABLE_CPP"), new("MINIMAL_CPP"),
            new("SHOWN"),                          // =<name>: with PREPARE=1, the name the person gave the build being added (Runner.ShownFor)
            // what the Lab puts into the run
            new("FLIGHT"), new("PHASES"), new("DRED"), new("GPUCRASHTEST"), new("ONTOP"), new("SCREEN"), new("BENCHMARK_PRESET"),
            new("HOOK", Words: "0 1 2"),           // =0: a Lab-ready build is not asked for its timings (hook\SPEC.md)
            new("READINGS", Words: OnOff), new("OVERLAY", Words: OnOff),   // =0: a run without the readings of the PC and the card, or without the overlay: what they cost
            new("TOOLS", Tool, OnOff),             // =0: Settings' tools are not used
            new("BOARD_WHY"),                      // =<SETTING>: <reason>; ...: why a changed setting was changed, shown with the run on the community board (Community.Changes)
            new("CAP", Words: "keep"),             // =keep: the test's own frame cap, V-sync or pacing lines are kept (every other timed run is uncapped: Runner.Uncapped)
            new("TRIAL", Words: OnOff), new("TRIAL_STOP", Words: OnOff), new("ADDON"),   // a new camera flight or flight add-on tried out, on no leaderboard (Trial.cs)
            // old
            new("PIX", Tool | Old, Gone: NoPix), new("PIXGPU", Tool | Old, Gone: NoPix), new("NSYS", Tool | Old, Gone: NoNsys), new("NSYSDELAY", Tool | Old), new("NSYS_METRICS", Old),
            new("TRACY", Tool | Old, Gone: NoTracy), new("TRACY_ALLOC", Tool | Old, Gone: NoTracy), new("TRACY_GPU", Tool | Old, Gone: NoTracy), new("TRACY_PATCH", Old),
            new("ENGINE", Old),                    // (refused by the runner with its own message)
            new("CLEAN", Old), new("WORLDROWS", Old), new("PROFILE", Old), new("UPROF", Old), new("REFERENCE", Old), new("VISUAL", Old), new("PRESENTMON", Old),
        };
        public static HashSet<string> Names(KeyIs kind) => new(All.Where(k => (k.Is & kind) == kind).Select(k => k.Name), StringComparer.Ordinal);

        // Why this value can't be run as meant; null: fine.
        public string Problem(string value)
        {
            if (Gone != null) return value is "" or "0" ? null : $"{Name}={value}: {Gone}";
            if (Is.HasFlag(Number) && !int.TryParse(value, out _)) return $"{Name}={value}: a whole number";
            if (Words == null || Words.Split(' ').Contains(value)) return null;
            return $"{Name}={value}: use {Regex.Replace(Words.Replace(" ", ", "), ", ([^,]*)$", " or $1")}, or leave the line out";
        }
    }
}
