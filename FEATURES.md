# Analysis features: the map

Every analysis feature of the Test Lab, grouped by the recording it reads. One recording is read once and feeds many
small parts. Read this before adding a feature: most new ideas are one more part on a reader that already exists.

## The pattern every part follows

1. **A reader** turns one raw recording into a small text file in the run's folder (`Report.cs` copies it there).
   The raw recording may be deleted later; the small file stays.
2. **A part** is a method of `AnalysisRun` (in the `Analysis*.cs` file of its subject, called from `AnalysisRun.Write` in its place). It
  reads that file with `Csv(name)` or `Lines(name)` and calls `Add(title, text, chart, table)`:
   one or two plain sentences that say what was found and what it means, then a table.
   The same numbers go into `analysis.json` under one snake_case key.
3. **The title's first words** are listed in `Analysis.CategoryOf`, which puts the part in the window's left column.
4. **When the input is missing the part is left out**, and `analysis.json` gets `<key>_note` saying why in plain
   words (for example "this build ships no symbol file"). A part never guesses.
5. **Only signals every build gives** are used: Windows' own counters and recorder, PresentMon. A build's log is
   read by shape (repeated lines with numbers), never by a build's name.
6. **A pure function gets a step in the self test** (`src/Ltl.Core/Checks`, `--selftest`).
7. **Comparisons between builds** are agent commands (`Agent*.cs`) on top of the per-run numbers, and write a page
   into `Results\Comparisons`.
8. **Every capture asks `Captures.MakeRoom` first** (the storage limit). A capture that cannot fit is skipped and the
   run's events say so.

## Group A: every timed run (PresentMon rows and the PC activity rows; no switch needed)

| Feature | Part title | json key | Code |
|---|---|---|---|
| Frame anatomy | Frame anatomy: one usual frame | `frame_anatomy` | AnalysisFrames.cs |
| Frame delivery path | Frame delivery: from drawn to on screen | `frame_delivery` | AnalysisFrames.cs |
| Why the card went hungry | Why the card went hungry | `card_hungry` | AnalysisFrames.cs |
| Stutter to cause | What the stutter time was spent on | `stutter_causes` | AnalysisStutters.cs, Frames.StutterCause |
| Stutter rhythm | Stutter rhythm | `stutter_rhythm` | Analysis.Rhythm |
| Stutter places | Where on the flight it stutters | `stutter_places` | StutterPlaces.cs (this run and its setup's others) |
| Parts of the benchmark, places of a flight | Each part | run.json `places` | FlightPlaces.cs |
| Repeat-spot check | The same views twice | `same_views_twice` | AnalysisStutters.cs |
| Upload traffic | Upload traffic: data loaded while timed | `upload_traffic` | AnalysisStutters.cs |
| Video memory over time | Memory on the graphics card through the run | `video_memory` | AnalysisMemory.cs |
| Loading breakdown | Loading breakdown | `loading_breakdown` | AnalysisMemory.cs (states.csv) |
| Shader warm-up report | How the run got to the game | `how_it_went`, `written_in_world_mb` | AnalysisMemory.cs, GameWatch |
| Top findings | Top findings | `top_findings` | AnalysisSummary.cs (reads the keys above) |
| Crash catcher | Why it closed | `crash_record` | Crash.cs |

## Group B: Windows' recording after the timed seconds (queue key `AFTER=1`; about 1.7 GB raw per run)

Reader: `Runner.AfterReadout` runs xperf (CPU samples to `after-cpu.txt`) and `EtlRead` (thread switches and disk
reads to `after-threads.txt`). `read_recording` runs it again on a kept recording.

| Feature | Part title | json key |
|---|---|---|
| Where the CPU time went | Where the CPU time went (recorded after the timing) | `after_cpu` |
| Whose code is it | Whose code is it | `whose_code` |
| Slowest code by name | Slowest code by name | `slowest_code` (needs the build's .pdb; else `slowest_code_note`) |
| Who's waiting on whom | Who the game's threads wait for | `waits_between_threads` |
| Lost wake-ups | Threads woken by a timer (lost wake-ups) | `timer_wakeups` |
| Busiest locks | Busiest locks (where in the code working threads wait, and the Windows call; from the AFTER=1 recording's stacks) | `busiest_locks` |
| Fallback counter | Shortcuts the build took (dropped draws, skipped hooks, fallbacks, unsupported settings; from the build's log) | `shortcuts` |
| What was left out | The run's Summary page, "Left out" and "Draws a frame" (LeftOut.cs: from the settings given and the build's log; what a silent build leaves out can't be seen) | `left_out` in settings-check.json and in `settings_check` |
| Slowest shaders to build | Slowest shaders to build ("took long" lines in the build's log, by shader hash) | `slowest_shaders` |
| Who stole the CPU | Who took the CPU from the game | `cpu_taken` |
| Files behind the stutters | Files the game read | `files_read` |

| Unclaimed hot spots | (agent) `unclaimed_hot_spots`: each of the build's busiest functions looked up in every other fork's source on the PC (different there, the same everywhere = unclaimed, not there); page `hot-spots-<build>.md` | HotSpots.cs |

Function names: the build's symbol file is found anywhere in its folder (a source build keeps larp.pdb in src\target\release). Not built yet in this group: memory churn is not approved.

## Where the card's time goes, pass by pass (built; proven by its first run)

`CARDTIMES=1` in a queue file turns on the build's own pass timer (`<PREFIX>_CARD_TIMES`). All 27 builds on this PC have it and print the same report line. It needs no shader rebuild, unlike PIX. The analysis averages the reports of the timed seconds into a table and chart of every pass (ms a frame), kept as `card-times.csv`; the comparisons between builds use each pass as a part of the frame. Since the owner's choice (12 Dec), this is the Lab's way to see where the card's time goes; PIX was taken out in 3.0 (Group C).

## Group C: PIX captures (taken out in 3.0)

PIX timing captures (`PIX=1`) and the experimental graphics capture of one frame (`PIXGPU=1`) were taken out on
21 Dec 2026: under PIX a build compiles its shaders again into a cache of their own, which took hours, and the
graphics capture often failed to save. Where the card's time goes comes from the build's own pass timer instead
(`CARDTIMES=1`, above), and WPR records the rest. Queue files with `PIX=1` are refused with a note; old runs that
had PIX keep their numbers and their leaderboard, and their `.wpix` files stay in their folders.
## Group D: between builds (agent commands; no new recording)

| Feature | Command | Code |
|---|---|---|
| Best of every build | `best_of_builds` | BuildMap.Table |
| Which update changed what | `update_changes` | BuildMap.Changes |
| Why is A slower than B | `why` | AgentQuestions.cs |
| Settings explorer, scaling test | `explore_setting`, `bottleneck_test`, `explore_result` | Agent.ExploreVerdict |
| Which parts care about resolution | `explore_result` (`parts`) | AgentTests.cs |
| Switch comparison | `builds_inside` (`switches`) | BuildMap.Switches |
| Thread layout comparison | `builds_inside` (`threads`) | BuildMap.ThreadLayout |
| Bundled parts check | `builds_inside` (`bundled_parts`) | BuildMap.Bundled |
| How each fork was built | `builds_inside` (`how_built`) | BuildMap.HowBuilt |
| Fork family tree, port finder | `builds_inside` (`source`, with `about`) | BuildMap.SourceFiles, Alike |
| Game hook comparison: which of the game's own imported functions each build answers itself (the game's import table against each build's program; the C runtime and the build's own imports left out; a name inside a longer one counts) | `builds_inside` (`hooks`, page `hooks-across-builds.md`) | GameHooks.cs |
| Port queue: one ranked list of the parts of a frame another build does faster (newest versions, plain runs, hidden setups left out; pass-by-pass parts from each build's Card times run), with the faster build's switches and differing source files that speak of that part | `port_queue` (page `port-queue.md`) | AgentQuestions.cs |
| Guard on our own build: is its newest result worse than a reference's | `guard` | AgentQuestions.cs |
| RAM breakdown, side by side | `ram_breakdown`: in RAM, reserved but not in RAM, on the card, the card's data in PC RAM, per build (newest plain run); page `ram-breakdown.md`. How much is in RAM also depends on what else the PC held at the time | AgentQuestions.cs |

## Storage

`Captures.cs`: the limit for raw recordings (`CaptureBudgetGB`, default 10 GB; 15 GB of the drive always left free).
`recordings_storage` shows it and sets it.
