# Leonida Test Lab, for AI agents

The Leonida Test Lab benchmarks, profiles and compares GTA VI VIctory builds (Xbox Series
compatibility layers for Windows) on this PC. It is also a place to iterate: change a build's
source, queue it, read what changed, repeat. This file tells an agent how to drive it.

You can use it two ways (the same program as the window, `Leonida Test Lab.exe`, with `agent`):

- **MCP server** (best): `"<Lab>\Leonida Test Lab.exe" agent mcp`. Tools for status, builds,
  leaderboards, runs, frame times, Tracy summaries, comparisons, queueing, waiting, pausing, playing.
- **Command line**: `"<Lab>\Leonida Test Lab.exe" agent <tool> "<json>"`, e.g. `... agent lab_status`
  or `... agent queue_benchmark "{\"build\":\"foxhound\",\"runs\":2}"`. `agent tools` lists every
  tool with its inputs. (It is a window program: read its output through a pipe, as agents do.)

Neither needs administrator rights. The Test Lab window must be open for tests to run (the test
runner is part of it); `lab_status` says whether it is. When the first benchmark of a session
starts, Windows shows the person one permission prompt: it starts the Test Lab's helper, the only
part with administrator rights, which runs Intel PresentMon (Windows lets only administrators read
its frame events) and starts the game for Tracy runs. If the person declines, tests wait
(`start_tests` asks again). Adding a build needs no prompt.

Everything the window offers has a tool: the leaderboards, the run going on, the queue (pause,
resume, skip, cancel, reorder), Benchmark, Play and the BUILD menu, Compare and its Export, the
pictures, the Events and This PC tabs, the Results menu, and the settings.

## Connecting

Replace `C:\Leonida Test Lab` with where the Test Lab is.

Claude Code:

    claude mcp add leonida-test-lab -- "C:\Leonida Test Lab\Leonida Test Lab.exe" agent mcp

Claude Desktop (`claude_desktop_config.json`), and most other MCP clients the same way:

    {
      "mcpServers": {
        "leonida-test-lab": {
          "command": "C:\\Leonida Test Lab\\Leonida Test Lab.exe",
          "args": ["agent", "mcp"]
        }
      }
    }

Codex (`~/.codex/config.toml`):

    [mcp_servers.leonida-test-lab]
    command = "C:\\Leonida Test Lab\\Leonida Test Lab.exe"
    args = ["agent", "mcp"]

## The tools

| tool | what it does |
|---|---|
| `lab_guide` | this file |
| `lab_status` | window open?, the run going on and its phase, the queue, recent events, the folders |
| `list_builds` | builds in `Data\Builds\`: path, source or ready exe, origin and commit, Tracy markers or not, best results |
| `build_settings` | the `VICTORY_*` settings a source build reads, with the comment where each is read |
| `leaderboard` | setups ranked by median fps (Series X / S), 1% lows, run names |
| `list_runs` | runs newest first; filter by build or name; also unfinished ones |
| `get_run` | one run: status, frame statistics, settings, run.md, warnings, every file's path |
| `get_frame_detail` | the run's full frame-time breakdown (frames.md) |
| `get_tracy_summary` | a profiled run's Tracy summary; without a label, the list of captures |
| `tracy_zone_stats` | raw Tracy zone statistics, filtered by zone name (total, own time, or the timed seconds only) |
| `compare` | two setups or runs: every number (frames, CPU/GPU busy, PC activity), the difference in %, which is better, settings that differ |
| `get_report` | Report.md: the PC, the method, every build and run |
| `read_log` (kinds `frames_csv`, `pc`, `nvidia`, `threads`, `threads_by_second`) | the raw data of the timed seconds: every frame with every PresentMon column; the PC once a second (CPU overall and per logical CPU, the game's CPU, memory, handles, disk, graphics card, interrupts, context switches, page faults); each game thread's share of a core by name |
| `read_log` | a run's game log, warnings, build log, status, settings, Tracy output; the runner's errors |
| `add_build` | the window's +: add a build (link, folder or exe); optionally add Tracy timing markers to its source |
| `queue_benchmark` | the window's Benchmark: a build (from `Data\Builds\`, a link, a folder or an exe), warm-up + N runs, optional Tracy |
| `queue_test` | queue one test with your own queue lines (see the keys below) |
| `wait_for_runs` | wait until runs finish (up to 15 min per call) and get their status and fps |
| `cancel_queued` | take queued tests out (by run, by setup, or all) |
| `pause_queue` | pause or resume the queue |
| `skip_run` | end the run going on (the window does it) |
| `start_tests` | ask the person again for Windows' permission when tests wait for it |
| `play` | start a build for the person to play (the window does it; queued tests wait) |
| `select_build` | pick the build in the window's BUILD menu |
| `get_build` | one build in detail: folder, git state, Tracy markers, how its launcher starts it, its runs |
| `get_events` | the runner's event log (the window's Events tab) |
| `get_pc_info` | this PC's hardware and settings (the window's This PC tab) |
| `get_picture` | a run's screenshots as images (deck, end, all) or their paths |
| `export_comparison` | the window's comparison Export: Compare.md and compare.png, returned |
| `what_differs` | everything that is not the same between two setups (the window's WHAT DIFFERS tab): the verdict (is the fps gap real or noise), the builds, settings, every result 2% or more apart, the frame-time spread, game warnings only one shows |
| `fair_ab_test` | the fair test of a change: A and B run again in turns (A, B, A, B, ...); the new runs join each setup |
| `benchmark_again` | runs a setup again with its last run's settings (more runs: a surer median, a known noise) |
| `set_note` | a line on what a setup changes; shown on the leaderboard, in Compare, on the share picture |
| `archive_setup` | hides a setup from the leaderboards, or brings it back (results stay) |
| `background_check` | programs busy right now that would spoil a benchmark |
| `set_option` | the window's cog settings: DefaultRuns, WarmUp, AbRounds, BusyCheck, TimedSeconds, DoneFlash, DoneSound, Compile |
| `check_update` | is there a newer Test Lab on its GitHub page |
| `get_advanced_files` | are the files for Tracy captures here (Microsoft's whole C++ compiler, the Tracy tools); `download: true` queues getting them |
| `list_comparisons` | comparisons exported so far |
| `requeue_run` | run a test again with the same settings under a new name |
| `prioritize` | move queued tests to the front |
| `get_settings`, `set_game_folder` | Settings.txt and the game folder |
| `show_to_user` | open on the person's screen: results folder, report, a run's or comparison's or build's folder, a Tracy capture in the profiler; or copy the report |

## How a benchmark is run and measured

1. The build is fetched if it is a link (always fresh), built if it is source code (Rust, with
   the toolchain its `rust-toolchain.toml` asks for; Rust and, without Visual Studio, Microsoft's
   C++ compiler are downloaded into `Data\Tools\` the first time). The game runs as a normal program
   (not as administrator), as it does for a player.
2. The first run of a build captures how its own launcher starts it (settings, arguments,
   working folder) and every run uses that, unless `launcher: false`.
3. Every run starts from the same benchmark save (`Data\Benchmark save\`), skips the intro, presses
   Enter through the start screens. The person can keep using the PC; a run in which the player
   was moved (a bumped controller) is noticed from its pictures and done again.
4. Screenshots every 5 s are compared with reference pictures of the benchmark's spot (the deck,
   close view). 5 s after the deck is first seen (or at 240 s if it is not), Intel PresentMon times the game from the
   outside for 30 s (every frame, every PresentMon column), with Windows' counters and, on
   NVIDIA cards, nvidia-smi once a second. If the view leaves the spot (the player was moved),
   the run is not counted and is done again.
5. fps = median of the 30 s (1000 / median frame time). The 1% low is from the 99th percentile
   frame time. A warm-up run (shaders and pipelines made) is never counted.

Each setup has its own noise (`leaderboard` gives `noise_fps` once it has 2 runs; `usual_noise_fps` stands in before that). A gap is real only when it is bigger than the noise: `compare` and `what_differs` give that verdict. To decide on a change use `fair_ab_test` (3 rounds); compare on this PC only.
Heavy programs running at the same time lower the numbers (each run lists the ones that did).

## Iterating on a build

Compiling is off unless asked for. A build is compiled only when its source code or features changed since it was built, and only when that is allowed: pass `compile: true` to `queue_benchmark` after you changed the source (or turn `Compile` on with `set_option`). Without it the game as built before is tested, and the events say so.

1. `list_builds`: find a source build and its path. Edit its source there
   with your own file tools. Keep a note of what you changed (a git commit in that folder is
   best: `git` is not run by the Test Lab).
2. `queue_benchmark` with `build` and a new `name` for this variant (one warm-up and one run by default; `runs: 3` to decide between close results). Use
   `warmup: true` after source changes (the shader cache is per build folder, kept between
   runs, so a warm-up matters most for a build's first run).
3. `wait_for_runs` with the names it returned (call again while unfinished).
4. `compare` the new setup against the previous one (or the leaderboard's best), `get_run` for
   details, `read_log` kind `build` if it did not build, kind `warnings` for new warnings.
5. To find where the time goes: queue with `tracy: true`, then `get_tracy_summary` (the timed
   seconds and the whole run, loading included) and `tracy_zone_stats` (e.g. filter `wait`).
   Profiled runs are a little slower and stay off the leaderboard; compare speed with plain runs.
6. Check the picture: `get_picture` (the deck and the end, as images); a faster build that
   renders wrong is not better.

## Tracy

Builds with a `tracy` cargo feature have Tracy timing markers. Any VIctory-family source build can
get them when it is added (`add_build` with `tracy_markers`, or the + window's "In-depth frame
analysis": `TRACY_PATCH=1`, the edits in `App\tracy-patch.json`): its log lines and tracing spans as
zones, a frame mark per frame where the build has a frame counter, and the fix that lets the title start with Tracy in the process. More markers can be added
in its code (below). `TRACY=1` builds the tree with
the feature (into `target-tracy\`, the plain build is kept) and records the whole run, from the
game's start (loading included) to its end, with Tracy 0.14.1's `tracy-capture` (included in
`App\Tracy`). For a Tracy run only, the game is started with administrator rights (by the helper),
so the capture also has every thread's context switches and call-stack samples: waits and time in
code without markers show up too. The seconds PresentMon timed are also summed apart. Results, in `Data\Results\Internal\`:

- `<run>.tracy`: open it in `App\Tracy\tracy-profiler.exe` (the window's Results menu does).
- `<run>-tracy.md`: the summary: the timed seconds (every zone's total, ms per second, count,
  mean, max, busiest thread) and the whole run (zones, own time, waits, the card, plots with
  their means while timed, log lines). Tables: `<run>-tracy-timed.csv`, `-zones.csv` (whole run,
  every zone: total, count, mean, min, max, std in ns), `-self.csv` (own time), `-gpu.csv`
  (every GPU zone), `-plots.csv`, `-messages.csv`.

To add markers in a build's code: `victory_core::zone!("name")` (or `zone!("name", value)`) at
the start of a block, `victory_core::plot!("name", value)`, `victory_core::frame_mark!()`
(`crates/victory-core/src/prof.rs`). They compile to nothing without the feature.

## Queue keys (queue_test)

A queued test is a text file: line 1 the run's name, then `KEY=value` lines. `queue_benchmark`
writes these for you; `queue_test` takes your own. The keys:

| key | meaning |
|---|---|
| `REPO=<folder>` | the build's folder (source tree, or the folder of a ready exe) |
| `FETCH=<link>` | download the build into REPO first (GitHub page, branch, release, .zip) |
| `AUTO=1` | find the source (Cargo.toml) or a victory.exe inside REPO |
| `PREBUILT=1`, `EXE=<path>` | no build: run this victory.exe as it is |
| `FEATURES=<a,b>` | extra cargo features |
| `ARGS=--console series-x` | the game's command line (series-x or series-s) |
| `VICTORY_<NAME>=<value>` | a setting for the build (empty value: unset). See `build_settings` |
| `LAUNCHER=capture` / `LAUNCHER=1` | read the build's launcher's settings fresh / from the last capture |
| `EXTERNAL=deck` | time with PresentMon from the benchmark's spot (the leaderboard's method; the default) |
| `EXTERNAL=<seconds>` | time with PresentMon from that many seconds after the start |
| `MAXSECONDS=<n>` | stop the run after n seconds whatever happens |
| `TRACY=1` | a Tracy capture of the whole run (builds with Tracy markers) |
| `TRACY_PATCH=1` | add Tracy timing markers to the source before building |
| `PREPARE=1` | only get, build and read the launcher (adds the build; no run) |
| `REDO=<n>` | set by the runner when a run is redone |

Old keys (`CLEAN`, `WORLDROWS`, `PROFILE`, `ENGINE`) are ignored or refused.
- `TIMED=60`: how many seconds are timed (30 unless given; 10 to 180). Only compare runs timed the same length.
- `COMPILE=1`: allow compiling for this test (`COMPILE=0`: never). Without the key the Test Lab's Compile setting decides.

## Folders

Everything but the program and its guides is in `Data\` beside it (the agent's `lab_status` gives the real paths).

- `Data\Builds\<name>\`: every build (source trees and ready exes). Yours to edit.
- `Data\Results\`: Report.md, results.csv, a folder per build and run (run.md, run.json, frames.md,
  frametimes.csv, pc-activity.csv, nvidia.csv, screenshots, game-log.txt, game-warnings.txt,
  build-log.txt, tracy.md), Comparisons\.
- `Data\Results\Internal\`: the runner's working files (queue\, summary.csv, `<run>-*` files,
  runner-events.txt, runner-errors.txt, window-errors.txt, agent-log.txt). Read freely; only add to `queue\` (via
  the tools).
- `Data\Benchmark save\`: the save every run starts from. Do not change it.
- `Data\Cache\<build>\`: each build's shader caches. `Data\Tools\`: Rust, Tracy.
- `Data\My save\`: the person's own save for Play. Do not touch.

## Rules

- Do not change `Data\Benchmark save\`, `Data\My save\`, the game folder, or files in `Data\Results\Internal\`
  other than through the tools.
- Do not run the game yourself while tests run: one game at a time.
- Say what you change in a build and why (the `why` of a queued test is shown to the person).
- Numbers from different PCs are not comparable.
