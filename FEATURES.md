# Analysis features: the map

Every analysis feature of the Test Lab, grouped by the recording it reads. One recording is read once and feeds many
small parts. Read this before adding a feature: most new ideas are one more part on a reader that already exists.

## The pattern every part follows

1. **A reader** turns one raw recording into a small text file in the run's folder (`Report.cs` copies it there).
   The raw recording may be deleted later; the small file stays.
2. **A part** in `Analysis.Write` reads that file and calls `add(title, text, chart, table, key)`:
   one or two plain sentences that say what was found and what it means, then a table.
   The same numbers go into `analysis.json` under one snake_case key.
3. **The title's first words** are listed in `Analysis.CategoryOf`, which puts the part in the window's left column.
4. **When the input is missing the part is left out**, and `analysis.json` gets `<key>_note` saying why in plain
   words (for example "this build ships no symbol file"). A part never guesses.
5. **Only signals every build gives** are used: Windows' own counters and recorder, PresentMon, PIX. A build's log is
   read by shape (repeated lines with numbers), never by a build's name.
6. **A pure function gets a step in the self test** (`Ui\MainWindow.cs`, `--selftest`).
7. **Comparisons between builds** are agent commands (`Agent.cs`) on top of the per-run numbers, and write a page
   into `Results\Comparisons`.
8. **Every capture asks `Captures.MakeRoom` first** (the storage limit). A capture that cannot fit is skipped and the
   run's events say so.

## Group A: every timed run (PresentMon rows and the PC activity rows; no switch needed)

| Feature | Part title | json key | Code |
|---|---|---|---|
| Frame anatomy | Frame anatomy: one usual frame | `frame_anatomy` | Analysis.cs |
| Frame delivery path | Frame delivery: from drawn to on screen | `frame_delivery` | Analysis.cs |
| Why the card went hungry | Why the card went hungry | `card_hungry` | Analysis.cs |
| Stutter to cause | What the stutter time was spent on | `stutter_causes` | Analysis.cs, Frames.StutterCause |
| Stutter rhythm | Stutter rhythm | `stutter_rhythm` | Analysis.Rhythm |
| Repeat-spot check | The same views twice | `same_views_twice` | Analysis.cs |
| Upload traffic | Upload traffic: data loaded while timed | `upload_traffic` | Analysis.cs |
| Video memory over time | Memory on the graphics card through the run | `video_memory` | Analysis.cs |
| Loading breakdown | Loading breakdown | `loading_breakdown` | Analysis.cs (states.csv) |
| Shader warm-up report | How the run got to the game | `how_it_went`, `written_in_world_mb` | Analysis.cs, GameWatch |
| Top findings | Top findings | `top_findings` | Analysis.cs (reads the keys above) |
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
| Who stole the CPU | Who took the CPU from the game | `cpu_taken` |
| Files behind the stutters | Files the game read | `files_read` |

Not built yet in this group: memory churn is not approved; "unclaimed hot spots" needs function names (symbols).

## Group C: PIX graphics capture (not built: the game must be started under PIX)

PIX refuses to attach a graphics capture to a game that is already running ("Process not launched for GPU Capture",
tried 12 Dec on Popstar RR). So this group needs its own kind of run: the Lab starts the game through
`pixtool launch`, takes one frame in the world, exports the event list (`save-event-list`), and reads that.
It is slower than a normal run, so it is never a timed run, and it is a switch the user turns on.

Waiting on that reader: ray tracing breakdown, upscaler bill, most expensive draws, pass sizes, missing and extra
passes (by PIX names), shader-by-shader comparison, wasted copies, biggest textures, the card doing two things at
once, what fills the video memory by kind.

## Group D: between builds (agent commands; no new recording)

| Feature | Command | Code |
|---|---|---|
| Best of every build | `best_of_builds` | BuildMap.Table |
| Which update changed what | `update_changes` | BuildMap.Changes |
| Why is A slower than B | `why` | Agent.cs |
| Settings explorer, scaling test | `explore_setting`, `bottleneck_test`, `explore_result` | Agent.ExploreVerdict |
| Which parts care about resolution | `explore_result` (`parts`) | Agent.cs |
| Switch comparison | `builds_inside` (`switches`) | BuildMap.Switches |
| Thread layout comparison | `builds_inside` (`threads`) | BuildMap.ThreadLayout |
| Bundled parts check | `builds_inside` (`bundled_parts`) | BuildMap.Bundled |
| How each fork was built | `builds_inside` (`how_built`) | BuildMap.HowBuilt |
| Fork family tree, port finder | `builds_inside` (`source`, with `about`) | BuildMap.SourceFiles, Alike |

Not built yet in this group: game hook comparison (needs each fork's source read for what it replaces), port queue
(one ranked list from the above), guard on our own build (`update_changes` between two Popstar RR builds does the
comparison; the automatic "against the last good one" is missing), RAM breakdown.

## Storage

`Captures.cs`: the limit for raw recordings (`CaptureBudgetGB`, default 10 GB; 15 GB of the drive always left free).
`recordings_storage` shows it and sets it.
