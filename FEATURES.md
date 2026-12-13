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
| Lost wake-ups | Threads woken by a timer (lost wake-ups) | `timer_wakeups` |
| Busiest locks | Busiest locks (where in the code working threads wait, and the Windows call; from the AFTER=1 recording's stacks) | `busiest_locks` |
| Fallback counter | Shortcuts the build took (dropped draws, skipped hooks, fallbacks, unsupported settings; from the build's log) | `shortcuts` |
| Slowest shaders to build | Slowest shaders to build ("took long" lines in the build's log, by shader hash) | `slowest_shaders` |
| Who stole the CPU | Who took the CPU from the game | `cpu_taken` |
| Files behind the stutters | Files the game read | `files_read` |

| Unclaimed hot spots | (agent) `unclaimed_hot_spots`: each of the build's busiest functions looked up in every other fork's source on the PC (different there, the same everywhere = unclaimed, not there); page `hot-spots-<build>.md` | HotSpots.cs |

Function names: the build's symbol file is found anywhere in its folder (a source build keeps larp.pdb in src\target\release). Not built yet in this group: memory churn is not approved.

## Where the card's time goes, pass by pass (built; proven by its first run)

`CARDTIMES=1` in a queue file turns on the build's own pass timer (`<PREFIX>_CARD_TIMES`). All 27 builds on this PC have it and print the same report line. It needs no shader rebuild, unlike PIX. The analysis averages the reports of the timed seconds into a table and chart of every pass (ms a frame), kept as `card-times.csv`; the comparisons between builds use each pass as a part of the frame. Since Max's choice (12 Dec), this is the Lab's way to see where the card's time goes; the PIX capture below stays an off switch for a rare deep look at one frame.

## Group C: PIX graphics capture (experimental: expect it not to work correctly; PIX often fails to save the capture)

PIX refuses to attach a graphics capture to a game that is already running ("Process not launched for GPU Capture",
tried 12 Dec on Popstar RR). So this is its own kind of run: `PIXGPU=1` in a queue file. The Lab starts the game
through `pixtool launch`, and after the timed seconds presses PIX's capture key (F11, a real key press with the
game in front for a moment: PIX does not see a key posted to the window). One frame is saved as
`<run>-gpu.wpix` and its list of calls as `<run>-gpu-events.csv` (the helper runs pixtool for that, since PIX times
calls only with administrator rights). `agent gpu_capture` reads it. The run goes with the PIX runs, never on the
plain leaderboard: the game is slower under PIX.

Known from the first tries (12 Dec, Popstar RR):
- A larp fork keeps the pipelines it compiles under PIX apart from its normal ones (a folder ending in `-pix`), so
  the first run under PIX builds them all again. The first 50,000 took five minutes, the other 23,000 hours
  (50 to 350 a minute, the workers mostly waiting). It is a one-time cost per build, and it resumes where it stopped.
- A frame of the start screen is 194 MB. A frame in the world: not measured yet.
- The game's own log is not captured in such a run.

Waiting on a reader of the list of calls: ray tracing breakdown, upscaler bill, most expensive draws, pass sizes,
missing and extra passes (by PIX names), shader-by-shader comparison, wasted copies, biggest textures, the card
doing two things at once, what fills the video memory by kind.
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
| Game hook comparison: which of the game's own imported functions each build answers itself (the game's import table against each build's program; the C runtime and the build's own imports left out; a name inside a longer one counts) | `builds_inside` (`hooks`, page `hooks-across-builds.md`) | GameHooks.cs |

| Port queue: one ranked list of the parts of a frame another build does faster (newest versions, plain runs, hidden setups left out; pass-by-pass parts from each build's Card times run), with the faster build's switches and differing source files that speak of that part | `port_queue` (page `port-queue.md`) | Agent.cs |

Not built yet in this group:
(one ranked list from the above), guard on our own build (`update_changes` between two Popstar RR builds does the
comparison; the automatic "against the last good one" is missing).

| RAM breakdown, side by side | `ram_breakdown`: in RAM, reserved but not in RAM, on the card, the card's data in PC RAM, per build (newest plain run); page `ram-breakdown.md`. How much is in RAM also depends on what else the PC held at the time | Agent.cs |

## Storage

`Captures.cs`: the limit for raw recordings (`CaptureBudgetGB`, default 10 GB; 15 GB of the drive always left free).
`recordings_storage` shows it and sets it.
