# Leonida Test Lab, for AI agents

> Helping with the GTA VI speed and memory research? Read `research/BRIEFING.md` on the `spike` branch first (on the PC: `HELPERS-START-HERE.md` beside this file).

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
its frame events), starts the game for Tracy runs, and runs WPR, PIX's pixtool and Nsight Systems' nsys for runs that use them. If the person declines, tests wait
(`start_tests` asks again). Adding a build needs no prompt.

Everything the window offers has a tool: the leaderboards, the run going on, the queue (pause,
resume, skip, cancel, reorder), Benchmark, Play and the BUILD menu, Compare and its Export, the
pictures, the Events and This PC tabs, the Results menu, the reference, and the settings.

## Connecting

Replace `E:\Games\GTA 6\Leonida Test Lab` with where the Test Lab is.

Claude Code:

    claude mcp add leonida-test-lab -- "E:\Games\GTA 6\Leonida Test Lab\Leonida Test Lab.exe" agent mcp

Claude Desktop (`claude_desktop_config.json`), and most other MCP clients the same way:

    {
      "mcpServers": {
        "leonida-test-lab": {
          "command": "E:\\Games\\GTA 6\\Leonida Test Lab\\Leonida Test Lab.exe",
          "args": ["agent", "mcp"]
        }
      }
    }

Codex (`~/.codex/config.toml`):

    [mcp_servers.leonida-test-lab]
    command = "E:\\Games\\GTA 6\\Leonida Test Lab\\Leonida Test Lab.exe"
    args = ["agent", "mcp"]

## The tools

| tool | what it does |
|---|---|
| `lab_guide` | this file |
| `lab_status` | window open?, the run going on and its phase, the queue, recent events, the folders; `playing` and `tests_waiting` while the person plays |
| `list_builds` | builds in `Builds\`: path, source or ready exe, origin and commit, Tracy markers or not, best results |
| `build_settings` | the `VICTORY_*` settings a source build reads, with the comment where each is read |
| `leaderboard` | setups ranked by median fps (Series X / S), 1% lows, run names; one board per set of capture tools (`tools`: none by default, a set such as `Tracy + PIX`, or `all`; `tool_sets` lists the sets that have runs) |
| `list_runs` | runs newest first; filter by build or name; also unfinished ones; each with its `tool_set` |
| `get_run` | one run: status, frame statistics, settings, run.md, warnings, every file's path; `tool_set`, `tools` (each tool on or off and why), `captures` |
| `get_frame_detail` | the run's full frame-time breakdown (frames.md) |
| `get_tracy_summary` | a profiled run's Tracy summary; without a label, the list of captures |
| `tracy_zone_stats` | raw Tracy zone statistics, filtered by zone name (total, own time, or the timed seconds only) |
| `compare` | two setups or runs: every number (frames, CPU/GPU busy, PC activity), the difference in %, which is better, settings that differ |
| `get_report` | Report.md: the PC, the method, every build and run |
| `read_log` | a run's game log, warnings, build log, status, settings, Tracy output; the runner's errors |
| `add_build` | the window's +: add a build (link, folder or exe); VIctory-family source builds get Tracy timing markers |
| `queue_benchmark` | the window's Benchmark: a build (from `Builds\`, a link, a folder or an exe), warm-up + N runs, optional Tracy; `settings_tools: false` writes `TOOLS=0` |
| `queue_test` | queue one test with your own queue lines (see the keys below) |
| `queue_ab` | queue an A/B set in one call: a preset or base lines plus one change, N pairs `<stem>-a, ref-<stem>-a, <stem>-b, ...` (below) |
| `ab_summary` | one table for an A/B set (a stem or labels): fps, lows, stutters, RAM, VRAM, shared, commit, copystat memory/windows, picture; means of test and reference and the difference; sanity flags (below) |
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
| `list_comparisons` | comparisons exported so far |
| `requeue_run` | run a test again with the same settings (and the same capture tools, `TOOLS=0` and its keys) under a new name |
| `prioritize` | move queued tests to the front |
| `set_reference` | the reference shown in the window (median of the last runs with a name start) |
| `get_settings`, `set_game_folder` | Settings.txt and the game folder |
| `list_tools`, `open_tool_page` | every tool the Test Lab uses or works beside (PresentMon, Tracy, Microsoft's compiler, WPR, nvidia-smi, Windows Performance Analyzer, PIX, Nsight Systems): maker, licence, how it is got, on this PC or not, `usable_in_runs`, `on_in_runs`, `in_a_run`; open a tool's own download page |
| `set_tool` | turn a tool on or off for every run (`{id, on}`; `wpr_profiles` for wpr): Settings.txt `ToolOn.<id>` (below). Answers the set of capture tools new runs get |
| `get_tool` | get PIX, Nsight Systems or Windows Performance Analyzer straight from its maker and install it (signature checked; Windows asks the person for administrator rights) |
| `show_to_user` | open on the person's screen: results folder, report, a run's or comparison's or build's folder, a Tracy capture in the profiler, a PIX capture in PIX (`pix`), an Nsight Systems report (`nsys`), a WPR trace in Windows Performance Analyzer (`wpr`); or copy the report |

## How a benchmark is run and measured

1. The build is fetched if it is a link (always fresh), built if it is source code (Rust, with
   the toolchain its `rust-toolchain.toml` asks for; Rust and, without Visual Studio, Microsoft's
   C++ compiler are downloaded into `Tools\` the first time). The game runs as a normal program
   (not as administrator), as it does for a player.
2. The first run of a build captures how its own launcher starts it (settings, arguments,
   working folder) and every run uses that, unless `launcher: false`.
3. Every run starts from the same benchmark save (`Benchmark save\`), skips the intro, presses
   Enter through the start screens. No controller reaches the game (a stand-in `xinput1_4.dll`
   beside the exe for the run); the person can keep using the PC.
4. Screenshots every 5 s are compared with reference pictures of the benchmark's spot (the deck,
   close view). 5 s after the deck is first seen (or at 240 s if it is not), Intel PresentMon times the game from the
   outside for 30 s (every frame, every PresentMon column), with Windows' counters and, on
   NVIDIA cards, nvidia-smi once a second (unless it is turned off: `NVSMI=0`, or `ToolOn.nvidia-smi=0`). If the view leaves the spot (the player was moved),
   the run is not counted and is done again.
5. fps = median of the 30 s (1000 / median frame time). The 1% low is from the 99th percentile
   frame time. A warm-up run (shaders and pipelines made) is never counted.

A game that closes by itself before it was timed (often a crash while loading that does not come back) is run
once more (`RETRY=1`); the first try stays in the list with "run once more" in its result.

Noise between runs is about 2-3%. Use 3 runs per setup to decide; compare on this PC only.
Heavy programs running at the same time lower the numbers (each run lists the ones that did).

What every run also records:

- **How far it got** (`reached` in run.json, "Got as far as" in run.md, build.md and Report.md): started with no
  window, window opened, start screens or loading, in the world, on the deck, on the deck and timed. Read this for a
  build that was not timed.
- **Memory through the whole run** (`memory.csv`, every 5 s; `memory` in run.json): the game's committed memory and
  the part in RAM, Windows' committed memory and its limit (RAM plus page file), free RAM. At 90% of the limit one
  warning goes to the events, and a game that then closes by itself has that in its result.
- **Start screens are not counted**: a run whose deck was never recognised and that sits at a flat 30 fps with under
  500 draws a frame (or with no draw count in the window title) gets "not counted: this was a start screen or menu".
- **Run log per build**: `Results\<build>\build.md` ends with a table of every run of that build (extra settings,
  how far it got, fps, memory, result).

**Advanced analysis** (written for every run; shown in the Analysis window in advanced mode: Settings > Mode, then
right-click a leaderboard row > Analysis): `analysis.md`, `analysis.json`, `analysis-*.png` and `frame-parts.csv` in the
run's folder. Tool: `get_analysis {build, run}`. It holds memory through the run, every logical CPU, the game's
threads, the graphics card, disk and paging, where a frame goes by the build's own log (every "N ms ..." it reports
per frame, medians of the last 30 reports), shaders still being built (`still_warming_up`), whether the picture is like
for like (`like_for_like`: native size, no DLSS, no frame generation), why a game closed (`closed_because`), and Tracy
sections for Tracy runs. Window request `{"action":"analyze","data":{"build":"<folder or leaderboard name>","show":true}}` writes it again
for every run of a build and can open the window (a problem goes to `agent-log.txt`, never to a box on screen). "Tracy capture" is a choice per run (off unless Settings turns it on for every run, below); a Tracy run
starts the game with administrator rights through the helper (thread waits and call-stack samples need that).

**Seeing the window** (window requests, files in `Data\Results\Internal\agent-requests`): `{"action":"compare","data":{"a":"<setup>","b":"<setup>"}}`
marks A and B; `{"action":"tab","data":{"index":"0|1|2"}}` picks the bottom tab; `{"action":"open","data":{"what":"add|benchmark|settings|cleanup|share|pictures"}}`
opens a window; `{"action":"picture","data":{"name":"x"}}` saves every open window as a PNG in `Data\Results\Internal\ui-shots`
(`x-main.png`, `x-1.png`, ...); `{"action":"slider","data":{"at":"0.5"}}` moves the Compare pictures divider (0 = left edge, 1 = right edge);
`{"action":"close"}` closes everything but the main window. The outcome of each request is a
line in `agent-log.txt`.

**Analysis by category** (the window's left column, `# Category` headings in analysis.md, `categories[]` in
analysis.json with each part's `title`, `text`, `chart`, `columns`, `rows`): Summary, Frames, CPU, Memory and disk,
Graphics card, Inside the frame, Picture, Problems, Tracy, Setup. `get_analysis {build, run, category,
format: "md"|"json"}` returns one category or all. Data files per run, all plain CSV: `frametimes.csv` (PresentMon,
every frame), `pc-activity.csv` (once a second: CPU, each logical CPU, clock, the game's CPU/threads/handles/memory,
GPU engines and video memory, disk, context switches, DPC/interrupt time, page faults, pages read from disk and written
to the page file, page file use, standby cache, threads waiting for a CPU, the game's own page faults),
`memory.csv` (whole run, every 5 s), `thread-waits.csv` (each game thread looked at five times a second: running,
ready, or waiting and for what: UserRequest = lock/signal/sleep, PageIn/FreePage/VirtualMemory = memory, Executive =
inside Windows), `game-threads.csv` and `game-threads-by-second.csv`, `nvidia.csv`, `frame-parts.csv` (ms per frame
by the build's log), `log-metrics.csv` (every repeated log line with the median of each number, and of the first and
last third of the run). run.json also has `loading` (seconds to window, first picture, world, deck), `shader_cache`
(size and growth), `windows` (HAGS, Game Mode, power plan, VBS, page file, commit limit) and `built` (release profile,
rustflags, Rust version, features, program size).

**Play logs**: a game started with Play keeps its log in `Results\Internal\play\<build>-<time>.log` (the last 12):
how it was started, the game's own output, and how it ended (time, exit code, Windows' memory at that moment). Tool:
`get_play_log {build, tail_lines}`. The end of every Play is also a line in the events. Restarting the Test Lab
(window request `restart`) is refused while a game started with Play is running, and never closes it.

**The person's game comes first.** While a game started with Play runs, or any game the Test Lab did not start itself
(one started by hand, or the game a Play launcher started), no test starts, including one queued after Play began: the
runner waits (one `queued tests wait: ...` line in the events, then `queued tests go on` when it is closed;
`lab_status` `tests_waiting`, and `waits` in the answers of `queue_test`, `queue_benchmark` and `requeue_run`). A run
already under way waits the same way before it starts its game. The Test Lab only ever closes games it started itself
(each is started in a job object of its own and kept with its process id and start time in
`Results\Internal\runner-games.txt`); `skip_run` and Skip end a test's game, never one started with Play.

## Iterating on a build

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
   Profiled runs are a little slower and go on a leaderboard of their own (Tracy); compare speed with plain runs.
6. Check the picture: `get_picture` (the deck and the end, as images); a faster build that
   renders wrong is not better.

## A/B sets (a change against its reference)

The fair test of one change: the test (base + change) and the reference (base alone) in turns, so heat and
background work hit both the same. Noise is about ±0.5 fps: run at least 2 pairs.

    queue_ab {"stem":"inplace", "preset":"best-1", "base":["VICTORY_SUBMIT_SPLIT=1","VICTORY_OFF_LINE=1"],
              "change":["VICTORY_INPLACE=1"], "pairs":2, "switch_check":"in place:", "why":"title memory used in place"}

- The base: `preset` (`Data\Presets\<name>.txt`: line 1 the build's folder in `Builds\`, then `KEY=value` lines), or
  `build` (a folder in `Builds\`), with `base` lines on top (a key the preset has is replaced). `base` alone works too,
  with a `REPO=` line. `LAUNCHER=1` and `EXTERNAL=deck` are added when the base has none.
- `change`: the lines only the test runs get (a key the base has is replaced in the test runs). Several lines are one change.
- It writes `<stem>-a, ref-<stem>-a, <stem>-b, ref-<stem>-b, ...` as queue files that sort in that order (CRLF), and records
  the set in `Results\Internal\ab-sets\<stem>.json` (the runs, the change, `switch_check`).
- Refused, with the reason: `ARGS` with `--console` when `LAUNCHER=1` (the launcher passes it); a key twice in one list;
  a change already in the base; a name in use; a build folder that is not there; anything the queue check refuses.
- `dry_run: true` shows the files without queueing. `first: true` puts the set at the front.

Then `wait_for_runs` with the labels, and `ab_summary {"stem":"inplace"}` (or `{"labels":[...], "references":[...]}`;
`detail: true` adds every run as data with the copystat lines in full and the timed window). It returns `table`
(markdown: a row per run, then mean test, mean ref, test - ref), `verdict` (the gap against the references' spread,
at least ±0.5 fps), `means`, `flags` and `trusted` (true when nothing is flagged). Columns: fps = average of the
timed seconds (run.json `fps_average`), 1% and 0.1% lows, stutters; RAM = the game's (`pc-activity.csv`
`game_ram_mb`), VRAM = the card's used (`vram_used_mb`; `vram_game_mb` in `means` is the game's own), shared =
`game_shared_gpu_mb`, means of the timed seconds, MB; commit = `memory.csv` `game_committed_mb`, last row;
priv/inRAM and windows/over = the last copystat `memory:` and `memory, windows:` lines of `<run>-ztrx.err`
(diagnostics builds). Means count only usable runs: finished and timed by PresentMon from the deck. `tool_set`: the
capture tools the set's runs used (`mixed: ...` when they differ, which is flagged).
Flags (a run is not to be trusted until each is explained):

- `timing`: not timed by PresentMon from the deck (window title, a fixed time, deck not recognised).
- `memory`: Windows over 90% of its commit limit while timed (`memory.csv`, or the runner's event), or the game's
  `host memory pressure` on while timed.
- `pipelines`: shaders or pipelines made while timed (the game's `host pipeline` / `host mesh pipeline` /
  `shader translated` lines, or a Tracy run's `pipeline: make` zone): stutters from warming.
- `switch`: the `switch_check` text (from `queue_ab`, or given) missing from a test run's log, or found in a reference's.
- `picture`: the deck picture more than 5% darker or brighter than the references' (`light ±N%` in the table;
  `DECK NOT SEEN`, `not like for like` there too). Still look at the end pictures (`get_picture`).
- `set`: references disagreeing by more than 0.5 fps; runs that differ in more than the change (their settings
  files); runs not finished; no usable test or reference run; runs with different capture tools (a Tracy run's fps
  is never compared with a plain run's: queue the set with the same tools, e.g. `TOOLS=0` in every run).

The timed window is in `<run>-timed.txt` (UTC start, seconds, seconds after the game started), written when the
timing starts; for older runs it is estimated from the status and the PresentMon file's time.

## Tracy

Builds with a `tracy` cargo feature have Tracy timing markers. Every VIctory-family source build gets
them on its first run (the edits in `App\tracy-patch.json`; `TRACY_PATCH=0` on a test, or `add_build` with
`tracy_markers: false`, leaves them out): the Tracy client, its log lines and tracing spans as zones, a frame
mark per frame, named zones on the main sections where the fork has them (host: submit, submit: cut/split/release
held lists, heap pass, wide jobs, translate, present, pipeline: make, title: ExecuteCommandLists / queue and fence
signals and waits, wait: ..., audio: XMA decode), and the fix that lets the title start with Tracy in the process.
Without the feature they compile to nothing, so normal runs are unchanged. A tree patched before gets the zones
it is missing; a fork with its own Tracy markers is left alone. Settings > Tracy captures > "Add Tracy markers to
the VIctory builds it compiles" (`TracyMarkers=0` in Settings.txt) turns this off. If a build does not compile with
the markers, the Test Lab puts the original files back (files changed after the markers went in keep those changes;
only the marker lines come out), leaves `.ltl-no-tracy` in the build's folder so they are not added again, and
compiles it again without them (the failed log: `<run>-build-with-markers.txt`). More markers can be added
in its code (below). `TRACY=1` builds the tree with
the feature (into `target-tracy\`, the plain build is kept) and records the whole run, from the
game's start (loading included) to its end, with Tracy 0.14.1's `tracy-capture` (included in
`App\Tracy`). For a Tracy run only, the game is started with administrator rights (by the helper),
so the capture also has every thread's context switches and call-stack samples: waits and time in
code without markers show up too. The seconds PresentMon timed are also summed apart. Results, in `Results\Internal\`:

- `<run>.tracy`: open it in `App\Tracy\tracy-profiler.exe` (the Analysis window's "Open in the Tracy profiler" button does).
- `<run>-tracy.md`: the summary: the timed seconds (every zone's total, ms per second, count,
  mean, max, busiest thread) and the whole run (zones, own time, waits, the card, plots with
  their means while timed, log lines). Tables: `<run>-tracy-timed.csv`, `-zones.csv` (whole run,
  every zone: total, count, mean, min, max, std in ns), `-self.csv` (own time), `-gpu.csv`
  (every GPU zone), `-plots.csv`, `-messages.csv`.

To add markers in a build's code: `victory_core::zone!("name")` (or `zone!("name", value)`) at
the start of a block, `victory_core::plot!("name", value)`, `victory_core::frame_mark!()`
(`crates/victory-core/src/prof.rs`). They compile to nothing without the feature.

## Queue keys (queue_test)

A queued test is a text file: line 1 the run's name, then `KEY=value` lines (`#` lines are notes; CRLF line
ends). `queue_benchmark` and `queue_ab` write these for you; `queue_test` takes your own.

**Queue files are checked when they come in** (`src/QueueCheck.cs`): every few seconds while the window is open,
and again when the runner takes one. A file that cannot run as meant is not run: it goes to
`Results\Internal\queue-refused\` (kept, not deleted), its status is `not run: queue file refused: <why>`
(so `wait_for_runs` returns; a run going on, or an earlier run of that name, keeps its own status), and the events
get `refused: <run> (queue file <file>, now in queue-refused): <why>`.
Refused: line 1 missing or a `KEY=value` line; a line that is not `KEY=value`; a key in small letters (`home=user`
is not read); a key not in the table below (`VICTORY_` and the packs' prefixes are settings: any name); the same key
twice with different values; no `REPO=`; a value with `(from its launcher)` in it (copied from a settings file; `WHY` may);
`LAUNCHER` not `1`/`capture`/`0`, `HOME` not `user`/`lab`, `EXTERNAL` not `deck` or seconds, `MAXSECONDS`/`TIMED`/
`ENTERFROM`/`PRELOAD_MINUTES` not a whole number; `--console` twice in `ARGS`, or with no value; the name of a finished
run (its results would be written over; a redo or retry may; looked at again when the runner takes the file). Only
noted, in the events: a value with a note after it (`VICTORY_X=1  # note` gives the game `1  # note`).
`queue_test`, `requeue_run` and `queue_ab` make the same check and answer `refused` with the problems instead of
queueing; `queue_test` and `requeue_run` also refuse a name that was used before or is already queued, paused or held
(`requeue_run` drops the runner's own `RETRY=`/`REDO=` marks). A file written by hand straight into `queue\` is taken 2 s after its last change (a file time in the future
counts as old). **Writing queue files from outside** (a mounted folder, a script): write `<name>.tmp` in `queue\`, then
rename it to `<name>.txt`. Only `.txt` files are read, so a half-written file is never seen, and a renamed file keeps
its time, so it is not held back by the 2 s wait (`mv` over an existing name replaces it: pick a new name). The Test Lab itself never
replaces a queued file: a second one of the same name gets `_02`, `_03` (it sorts, and runs, right after the first). A file the runner cannot read (held open,
access denied) is passed over at once and tried again after 1 min, 10 min, then every hour; a refused file it cannot
move is passed over at once; either way with one line in the events, and the queue goes on.

The keys:

| key | meaning |
|---|---|
| `REPO=<folder>` | the build's folder (source tree, or the folder of a ready exe) |
| `FETCH=<link>` | download the build into REPO first (GitHub page, branch, release, .zip) |
| `AUTO=1` | find the source (Cargo.toml) or a victory.exe inside REPO |
| `PREBUILT=1`, `EXE=<path>` | no build: run this victory.exe as it is |
| `FEATURES=<a,b>` | extra cargo features |
| `ARGS=--console series-x` | the game's command line (series-x or series-s). Not needed with `LAUNCHER=1`: a `victory play` build's launcher passes `--console` itself. When both do, the test's own is used and the launcher's left out (VIctory stops at once on a second `--console`); the events say so |
| `VICTORY_<NAME>=<value>` | a setting for the build (empty value: unset). See `build_settings` |
| `LAUNCHER=capture` / `LAUNCHER=1` | read the build's launcher's settings fresh / from the last capture |
| `EXTERNAL=deck` | time with PresentMon from the benchmark's spot (the leaderboard's method; the default) |
| `EXTERNAL=<seconds>` | time with PresentMon from that many seconds after the start |
| `MAXSECONDS=<n>` | stop the run after n seconds whatever happens |
| `ENTERFROM=<n>` | the first automatic Enter press comes at n seconds instead of 4 (for testing whether early presses upset loading) |
| `TRACY=1` / `TRACY=0` | a Tracy capture of the whole run (builds with Tracy markers) / none, whatever Settings says |
| `TRACY_ALLOC=1` | a Tracy capture (as `TRACY=1`) that also has the program's own heap blocks of 64 KiB or more, each with the call stack that took it (Tracy's memory view; feature `tracy-alloc`, code in `crates/victory-core/src/prof_more.rs`), and a plot "heap: big blocks (MB)" in `<run>-tracy-plots.csv`. `VICTORY_TRACY_ALLOC_MIN_KB` / `VICTORY_TRACY_ALLOC_DEPTH` (24 frames) change what is kept. Builds whose fork has its own heap allocator report through it if it is the spike's counting one (`copystat.rs`); otherwise they keep their own and get no heap events |
| `TRACY_GPU=1` | a Tracy capture (as `TRACY=1`) that also has GPU zones: the card's start and end of each host submission (`crates/victory-gpu/src/prof_gpu.rs`, named `host.rs:<line>` after the submitting line), in the report's "The card" table and `<run>-tracy-gpu.csv`. Sets `VICTORY_TRACY_GPU=1`; direct and compute queues only |
| `DEEP=1` | everything a run can record at once, to learn why (not to time: the recording costs frames, so never compare its fps with a plain run): `TRACY_ALLOC=1` + `TRACY_GPU=1` + `FEATURES=diagnostics`, and nvidia-smi with every useful field (SM/video clocks, PCIe link, why clocks are held back, encoder/decoder, reserved memory) 10 times a second. Windows Performance Recorder (`WPR=`) needs a run of its own: it and Tracy both use Windows' kernel trace |
| `TRACY_PATCH=0` | do not add Tracy timing markers to this build (they are added to VIctory-family source builds by default) |
| `RETRY=1` | set by the runner on the one extra try of a run whose game closed by itself before it was timed |
| `PRELOAD=1` | run the build's own `victory preload` (all shaders translated, pipelines made) before the game, with the same victory.exe and home; `PRELOAD_MINUTES=<n>` caps it (default 120); output in `<run>-preload.log/.err`. `PRELOAD_SETTINGS=1` also passes the run's own `VICTORY_*` lines to the preload |
| `WPR=<profiles>` | a Windows Performance Recorder trace of the whole run (wpr.exe, part of Windows, run by the helper): `<run>-wpr.etl` and, as text, `<run>-wpr.csv` (tracerpt). Profiles: `VirtualAllocation` (every VirtualAlloc/VirtualFree with its call stack: who holds the big blocks), `ReferenceSet`, `ResidentSet`, `Pool`, `CPU`, `GPU`, `DiskIO`, `FileIO`; a comma list. `WPR=0`: no WPR trace, whatever Settings says |
| `PIX=1` / `PIX=0` | a PIX timing capture of the timed seconds (below) / none, whatever Settings says |
| `NSYS=1` / `NSYS=0` | an NVIDIA Nsight Systems report of the timed seconds (below) / none, whatever Settings says |
| `NSYS_METRICS=0` | the Nsight Systems report without the card's metrics (smaller, quicker to save) |
| `NVSMI=1` / `NVSMI=0` | nvidia-smi while timed (on by default) / not |
| `TOOLS=0` | Settings' tools are not used for this run (`ToolOn.<id>`): only what this file says, with the defaults (nvidia-smi on, every capture off). Put it in queue files for speed tests, so a capture turned on in Settings never slows them |
| `PREPARE=1` | only get, build and read the launcher (adds the build; no run) |
| `HOME=user` / `HOME=lab` | the player's own `%LOCALAPPDATA%\victory` (its warmed shaders and pipelines) / the Test Lab's cache for the build (`Data\Cache\<build>`). Default: user for a launcher release (`VIctoryLauncher.exe` in the folder), else lab |
| `TARGET=<folder>` | build into `<REPO>\<folder>` instead of `target` (e.g. `TARGET=target-diag` with `FEATURES=diagnostics`, so the plain build is kept) |
| `COMPILE=1` / `COMPILE=0` | compile the source when it changed / never, whatever the cog's Compile option says |
| `TIMED=<n>` | seconds timed (10 to 180; default 30). Compare only runs timed the same length |
| `GUARD=0` | no controller block (do not use for benchmarks) |
| `REDO=<n>` | set by the runner when a run is redone |

Old keys (`CLEAN`, `WORLDROWS`, `PROFILE`, `ENGINE`, `NSYSDELAY`) are ignored or refused. `PIX`, `NSYS`, `NVSMI` and `TOOLS`
take `1` or `0` (anything else is refused).

## Tools in runs, and a leaderboard per set of tools

Settings > Tools in every run (and the Tools window's "Use in every run", and `set_tool`) turns tools on for every run;
Settings.txt keeps it as `ToolOn.<id>=1|0`:

| id | default | in a run |
|---|---|---|
| `presentmon` | always on | times every run (the leaderboards are its numbers) |
| `nvidia-smi` | on | the card's clocks, power and memory once a second while timed (`nvidia.csv`) |
| `tracy` | off | a Tracy capture of the whole run, as `TRACY=1` (it compiles the Tracy copy, as the Benchmark window's tick does) |
| `wpr` | off | a WPR trace of the whole run, as `WPR=<profiles>`; the profiles are `WprProfiles=` (default `CPU,VirtualAllocation`; Settings has a choice, `set_tool` takes `wpr_profiles`) |
| `pix` | off | a PIX timing capture of the timed seconds, as `PIX=1` |
| `nsight-systems` | off | an Nsight Systems report of the timed seconds, as `NSYS=1` |

Windows Performance Analyzer and Microsoft's compiler are not used in runs (WPA opens WPR traces: the Analysis
window's "Open in Windows Performance Analyzer"; the compiler is what Tracy runs need).

Which wins: a queue file's own key always (`TRACY=0`, `WPR=0`, `PIX=0`, `NSYS=0`, `NVSMI=0` turn a tool off for that run;
`TRACY=1`, `PIX=1`, ... on); without one, Settings; with `TOOLS=0`, not Settings (the defaults). Tracy and Nsight
Systems both start the game themselves, so a run has one of them: the one its queue file asked for, else Tracy (the
events say so). A tool that is not on this PC is left out of the run with one event line. When the person installs a
tool from the Tools window ("Get it"), a box asks "<name> is installed. Use it in every run?".

**Captures cost frames, so each set of capture tools has its own leaderboard.** A run's tool set is the capture tools
it really used: Tracy (with its variants as their own names: `Tracy (heap)` for `TRACY_ALLOC`, `Tracy (GPU)` for
`TRACY_GPU`, `Tracy (heap, GPU)`, `Tracy (deep)` for `DEEP=1`, and `Deep` for a `DEEP=1` run without Tracy), `WPR`, `PIX`,
`Nsight Systems`, joined with ` + ` (`Tracy + PIX`). PresentMon and nvidia-smi are always there and make no board of
their own. Plain runs (no capture tools) are on the usual boards; the window's leaderboard header has a switcher
(Settings.txt `BoardTools=`, empty for plain runs) that lists the sets with runs, and turning a capture on switches
the boards to the set new runs go on. Only like is compared with like: Compare's verdict and `compare`/`what_differs`
say "not like for like" when A and B ran with different tools (`like_for_like: false`, `tool_sets`; a setup name given
to `compare`, `what_differs` or `fair_ab_test` means its plain runs when it has any, else its newest run's set); "Benchmark again"
and the fair A/B test (and `requeue_run`) run each setup again with its own tools (`TOOLS=0` and its keys); `ab_summary` flags a set that
mixes them; Report.md has one Builds table per set. Older runs (before this) get their set from their settings and
result (`Tracy profile` in the result: Tracy; `WPR=`: WPR).

What each run records about its tools: `Results\Internal\<run>-tools.txt` (`set=<tool set>`, then `<id>=on|off (why)`
for each tool, `wpr_profiles=`), run.json `tool_set`, `leaderboard`, `tools` and `captures` (kind -> path), run.md's
"Leaderboard", "Tools" and capture lines, and `captures.txt` in the run's folder (the Analysis window's buttons).

**PIX** (`PIX=1`; PIX on Windows from Microsoft, "Get it" in the Tools window): when the timing starts, the helper runs
PIX's own command line, `pixtool.exe attach <game's process id> take-new-timing-capture "<run>.wpix" --duration=<ms>`
(the timed seconds plus 5 s, as attaching takes a moment; pixtool.exe beside WinPix.exe, its Microsoft signature
checked). The game is started as usual (not by PIX). Saved as `Results\Internal\<run>.wpix` (its output in
`<run>-pix.log` / `-pix.err`); the runner waits for pixtool to finish writing it (up to 3 min with the game still
open, then up to 10 min more). The Analysis window's "Open in PIX" opens it.

**Nsight Systems** (`NSYS=1`; NVIDIA Nsight Systems, "Get it" in the Tools window): NVIDIA's command line must run
as administrator on Windows, so the helper runs it (nsys.exe in `target-windows-x64`, its NVIDIA signature checked):
`nsys launch --session-new=ltl-<run> --trace=dx12,wddm <game> <arguments>` starts the game (with the run's
settings in its environment, which `nsys launch` passes on), `nsys start --session=... --output="<run>.nsys-rep"
--force-overwrite=true --gpu-metrics-devices=all` when the timing starts (again without the card's metrics if nsys
refuses them; `NSYS_METRICS=0` leaves the card's metrics out), `nsys stop --session=...` when it ends (the report is
written then; at most 20 min, else the run says the report was not saved), `nsys shutdown --session=... --kill=true`
when the run is over. Saved as `Results\Internal\<run>.nsys-rep`; every nsys command and its answer in
`<run>-nsys.txt`. The game's own output does not come through nsys: `<run>-ztrx.log/.err` stay empty in these runs.
The first time, Windows Firewall may ask about nsys: that is the player's choice.
"Open in Nsight Systems" opens it in nsys-ui.exe.

## Presets (play a build with settings of its own)

`Data\Presets\<name>.txt` adds `<name>` to the Play menu: line 1 is a build's folder name (as in `Data\Builds`, a
build tested before, so its launcher's settings are known); then `KEY=value` lines (`#` lines are notes). The
`VICTORY_` lines go on top of the build's launcher settings; `HOME=user` plays in the player's own
`%LOCALAPPDATA%\victory` (warmed shaders of a launcher release) instead of `Data\Cache\<name>`.

## Folders

- `Builds\<name>\`: every build (source trees and ready exes). Yours to edit.
- `Results\`: Report.md, results.csv, a folder per build and run (run.md, run.json, frames.md,
  frametimes.csv, pc-activity.csv, nvidia.csv, screenshots, game-log.txt, game-warnings.txt,
  build-log.txt, tracy.md, captures.txt), Comparisons\. The captures themselves stay in `Results\Internal\`
  (`<run>.tracy`, `<run>-wpr.etl`, `<run>.wpix`, `<run>.nsys-rep`).
- `Results\Internal\`: the runner's working files (queue\, summary.csv, `<run>-*` files,
  runner-events.txt, runner-errors.txt, window-errors.txt, agent-log.txt). Read freely; only add to `queue\` (via
  the tools).
- `Benchmark save\`: the save every run starts from. Do not change it.
- `Cache\<build>\`: each build's shader caches. `Tools\`: Rust, Tracy.
- `My save\`: the person's own save for Play. Do not touch.

## Rules

- Do not change `Benchmark save\`, `My save\`, the game folder, or files in `Results\Internal\`
  other than through the tools.
- Do not run the game yourself while tests run: one game at a time.
- Say what you change in a build and why (the `why` of a queued test is shown to the person).
- Numbers from different PCs are not comparable.

## Engines and build packs

VIctory and its forks are built into the Test Lab. Every other kind of build is a **build pack**: a small text
file in the Test Lab's GitHub repo (`packs/<name>.txt`), downloaded into `Data\App\packs` only when a build of
that kind is added and the user agrees. `list_packs` lists every pack, whether it is on this PC and what it
needs; `list_engines` (or `Data\App\engines.txt`) lists what is usable now.

Packs today: `xcl`, `scarlett` (ScarlettPort), `vilocity`, `anyxboxx`, `kelvaroq`, and for PS5 files `kyty`, `anyps5`.

- A build's kind is found from its files. When its pack is not on the PC the user is asked once (what is
  downloaded, from where, how big). A queued test may carry `PACK_OK=1` when the user has already agreed.
- Override on a queued test: `KIND=<name>`, `EXE=<full path>`, `RUN=<arguments>` (`{gamefile}` `{game}` `{eboot}` `{ps5}` `{args}`).
- Settings lines use the engine's prefix (`XCL_`, `VILOCITY_`, ...). For a VIctory fork with renamed settings
  the Test Lab's own `VICTORY_` settings (save folder, key presses, intro skip) are passed under its prefix too.
- A pack can carry extra build steps from a short fixed list (download a GitHub commit, apply patches, copy,
  compile). It cannot run commands of its own. Tools (Rust, Git) come from their official sites.
- The PS5 game folder (the one with eboot.bin) is set with `set_ps5_game_folder` or in the cog, which shows it
  only when a PS5 pack is on the PC. The Test Lab does not unpack or decrypt .pkg files.
- A build whose program is a launcher that starts the game as a second process is followed to that process.
- Engines that do not reach the benchmark spot are timed from a fixed time after start.
- When PresentMon sees no frames (the PC is locked or its screen is off) a run is timed from the game's own
  "ms/frame" in its window title, once a second; the result says so, and its lows are not comparable.
