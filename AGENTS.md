# Leonida Test Lab, for AI agents

The Leonida Test Lab benchmarks, profiles and compares GTA VI VIctory builds (Xbox Series
compatibility layers for Windows) on this PC. It is also a place to iterate: change a build's
source, queue it, read what changed, repeat. This file tells an agent how to drive it.

You can use it two ways (the same program as the window, `Leonida Test Lab.exe`, with `agent`):

- **MCP server** (best): `"<Lab>\Leonida Test Lab.exe" agent mcp`. Tools for status, builds,
  leaderboards, runs, frame times, analyses, comparisons, queueing, waiting, pausing, playing.
- **Command line**: `"<Lab>\Leonida Test Lab.exe" agent <tool> "<json>"`, e.g. `... agent lab_status`
  or `... agent queue_benchmark "{\"build\":\"foxhound\",\"runs\":2}"`. `agent tools` lists every
  tool with its inputs. (It is a window program: read its output through a pipe, as agents do.)

Neither needs administrator rights. The Test Lab window must be open for tests to run (the test
runner is part of it); `lab_status` says whether it is. When the first benchmark of a session
starts, Windows shows the person one permission prompt: it starts the Test Lab's helper, the only
part with administrator rights, which runs Intel PresentMon (Windows lets only administrators read
its frame events), and runs WPR for runs that use it. If the person declines, tests wait
(`start_tests` asks again). Adding a build needs no prompt.

Everything the window offers has a tool: the leaderboards, the run going on, the queue (pause,
resume, skip, cancel, reorder), Benchmark, Play and the BUILD menu, Compare and its Export, the
pictures, the Events and This PC tabs, the Results menu, the reference, and the settings.

## On Linux

The same Test Lab, the same tools, as a native program (`leonida-test-lab`, one file). What differs:

- Where this file says `Leonida Test Lab.exe` it is `leonida-test-lab`: `./leonida-test-lab agent mcp`, `./leonida-test-lab agent lab_status`.
  Paths have `/`. There is no permission prompt: nothing in the Lab needs administrator rights.
- A developer's program without a window, `ltl` (`src/Ltl.Cli`): `ltl <tool> '<json>'`, `ltl mcp`, `ltl selftest`, `ltl --lab <folder> run`
  (runs the queue without the window).
- **Builds are native Linux programs that draw with Vulkan.** A Windows build (`victory.exe`) is refused with the reason; there is no Wine or Proton.
- **Frame times** come from the Lab's own frame timer (a Vulkan layer put into the game, `timer/linux/SPEC.md`), not PresentMon. The columns
  have PresentMon's names where they mean the same. `MsUntilTaken` (X11) stands in place of `MsUntilDisplayed`: the desktop took the frame, its
  light comes up to one refresh later. A column that is not in the file was not told, and is never filled in. The benchmark's
  leaderboard shows Linux and Windows results together, each marked and on a row of its own; the deck spin's boards (`leaderboard`) are per system.
  Never average or rank the two systems as one setup.
- WPR, ETW and DRED do not exist (PIX is out of the Test Lab on both systems); a tool that has no Linux half says "not on Linux yet". `docs/linux-parity.md` has every feature's state.
- **Wayland**: a game on an NVIDIA card runs under X11 (XWayland) when another card draws the desktop (the driver opens no Wayland window there). The Lab can
  not always bring a window to the front, and the overlay's key is not heard over a native Wayland game on COSMIC.
- **A locked PC** (`preflight` and the run's events say so): tests run and are timed, but no window gets the keyboard and nothing is shown.

## Connecting

The person's own steps for each app are in `README.txt` (`docs/USER-GUIDE.md` in the source), "Let an AI use the Test Lab".
Settings > Advanced > Setup for AI programs > Copy puts the JSON below on the clipboard with this PC's path in it.

**Your app may cut off a long call.** `wait_for_runs` waits 240 s by default, 900 s at most: pass a `timeout_seconds` below your
app's limit and call it again until the runs are finished. A call that is cut off does not stop the run. With a small context,
skip `lab_guide` (about 22,000 tokens; the list of tools is about 14,000 more) and work from the tools' own descriptions.

Replace `C:\Games\Leonida Test Lab` with where the Test Lab is.

Claude Code:

    claude mcp add leonida-test-lab -- "C:\Games\Leonida Test Lab\Leonida Test Lab.exe" agent mcp

Claude Desktop (`claude_desktop_config.json`), and most other MCP clients the same way:

    {
      "mcpServers": {
        "leonida-test-lab": {
          "command": "C:\\Games\\Leonida Test Lab\\Leonida Test Lab.exe",
          "args": ["agent", "mcp"]
        }
      }
    }

Codex (`~/.codex/config.toml`):

    [mcp_servers.leonida-test-lab]
    command = "C:\\Games\\Leonida Test Lab\\Leonida Test Lab.exe"
    args = ["agent", "mcp"]
    tool_timeout_sec = 960

| app | where the setup goes | its limit for one call |
|---|---|---|
| Codex, ChatGPT desktop app | the lines above, or Settings > MCP servers > Add server (STDIO) | 60 s, unless `tool_timeout_sec` is set |
| Google Antigravity | the JSON above in `~/.gemini/config/mcp_config.json`, or `.agents/mcp_config.json` in the project | 180 s, unless the server's entry has `"timeoutSeconds": 960` |
| LM Studio 0.3.17+ | the JSON above in its `mcp.json` (Program > Install > Edit mcp.json) | the server's entry takes `"timeout"` in milliseconds (0.3.18+) |

Antigravity, LM Studio and ChatGPT are from their makers' pages (December 2026), not tried with the Test Lab yet. A model in LM Studio
runs on this PC's graphics card and lowers the fps of a run: have the person unload it while a run is timed.

## The tools

| tool | what it does |
|---|---|
| `lab_guide` | this file |
| `lab_status` | window open?, the run going on and its phase, the queue, recent events, the folders; `playing` and `tests_waiting` while the person plays |
| `list_builds` | builds in `Builds\`: path, source or ready exe, origin and commit, best results |
| `build_settings` | the `VICTORY_*` settings a source build reads, with the comment where each is read |
| `build_settings_study` | how any build handles the common settings, read without running it: its program's switch for each, what the files it ships choose (does it ship with frame generation on?), and what its last run said it started with. The Lab does this by itself when a build is added or its files change (`Results\Internal\build-settings\<build>.json`; `get_build` gives it as `settings_study`) |
| `leaderboard` | setups ranked by median fps (Series X / S), 1% lows, run names; one board per set of capture tools (`tools`: none by default, a set such as `WPR` or `WPR + RGP`, or `all`; `tool_sets` lists the sets that have runs) |
| `list_runs` | runs newest first; filter by build or name; also unfinished ones; each with its `test` (benchmark, deck spin or camera flight), `flight` (which one) and `tool_set` |
| `get_run` | one run: status, frame statistics, settings, run.md, warnings, every file's path; `tool_set`, `tools` (each tool on or off and why), `captures` |
| `get_frame_detail` | the run's full frame-time breakdown (frames.md) |
| `compare` | two setups or runs: every number (frames, CPU/GPU busy, PC activity), the difference in %, which is better, settings that differ |
| `get_report` | Report.md: the PC, the method, every build and run |
| `read_log` | a run's game log, warnings, build log, status, settings; the runner's errors |
| `add_build` | the window's +: add a build (link, folder or exe). A folder that is the person's Downloads, desktop, Documents, home or the top of a drive is refused: the build needs a folder of its own |
| `kept_downloads` | the downloads the Lab kept when builds were added (`Data\Kept downloads`), to put a build back with `add_build` and the file as its link; the space they take, their limit, and on or off |
| `queue_benchmark` | the window's Benchmark: a build (from `Builds\`, a link, a folder or an exe), warm-up + N runs; `test`: `benchmark` (default: the camera flight, the same street at night, the deck spin, a road and the coast, in one start of the game, about 5 minutes a run), `deck-spin` or `camera-flight` alone; `settings_tools: false` writes `TOOLS=0` |
| `queue_test` | queue one test with your own queue lines (see the keys below) |
| `explore_setting` | settings explorer: one build, one game setting at 2 to 6 values, a warm-up and N runs each (then `explore_result`) |
| `explore_result` | each value's fps, the best, REAL or NOISE (3 runs of each needed); for a scale or resolution setting also what holds the game back |
| `bottleneck_test` | measures the limit: the same build with few pixels against many (then `explore_result`) |
| `best_of_builds` | which build is fastest at each part of a frame, against a reference build (page in `Results\Comparisons`) |
| `update_changes` | what got faster or slower between an old and a new version, lined up with the release notes (`notes`, or `release-notes.txt` in the build's folder) |
| `check_frame_generation` | finds runs whose frames were partly made up by a frame generator (PresentMon: the game started a new frame only every second or third frame shown, or the build's log says so when PresentMon cannot tell). Such a run goes on a list of its own, "Frame generation on (not real frames)"; new runs are checked when they end |
| `guard` | the guard on a build of our own: is its newest result worse than a reference's (fps, 1% low, stutters, frames off the beat, each part of the frame)? Answers ok, worse or better with the reasons |
| `why` | why a run got its result, or why one of two is slower, in a few sentences with the numbers |
| `unclaimed_hot_spots` | a build's busiest functions (a run with AFTER=1 and its symbol file) looked up in every other fork's source on this PC: different there (a lead), the same everywhere (unclaimed), or not there |
| `ram_breakdown` | where each build's memory is, side by side: in RAM, reserved but not in RAM, on the card, the card's data in PC RAM (newest plain run of each build) |
| `port_queue` | one ranked list of what to port into a build: each part of a frame another build (newest version, plain runs) does faster, the biggest saving first, with that build's switches and differing source files about the part |
| `builds_inside` | what builds do differently, read from the builds: switches, threads, bundled parts, how built, source likeness and differing files, and `hooks`: which of the game's own imported functions each build answers itself |
| `read_recording` | reads a kept after-recording again (CPU by owner, thread waits, cores taken, files) |
| `recordings_storage` | the storage limit for raw recordings: limit, use, files; sets the limit |
| `note_run` | a note on a run, shown at the top of its analysis |
| `export_run` | one .zip to share a run (no game log unless `with_log`) |
| `open_capture` | opens a run's recording (WPR trace, or a Linux recording in Hotspot) or AMD capture in its own program |
| `queue_ab` | queue an A/B set in one call: a preset or base lines plus one change, N pairs, the order turned round each time (below) |
| `ab_summary` | one table for an A/B set (a stem or labels): fps, lows, stutters, RAM, VRAM, shared, commit, copystat memory/windows, picture; means of test and reference and the difference; sanity flags (below) |
| `wait_for_runs` | wait until runs finish (up to 15 min per call) and get their status and fps. Other calls are answered while it waits |
| `pc_turn` | who does which job on the PC, for agents that share it, shown in the window. Ask before you use the PC, call `done` after. `alone` (timed runs), `game` (untimed, one at a time) or `share` (building, copying, reading): sharers go beside each other and beside a game, never beside a timed run |
| `trial_test` | try a new camera flight or flight add-on: the files are copied, used for the run only and taken away; on no leaderboard, never shared. With a side B it runs both in turns, for `ab_summary` |
| `same_runs` | were these runs the same? Second by second: camera, cars, people and where each of the test's own is, time, weather, clock, memory, and how they were set up |
| `memory_from_start` | a run's memory from the moment the game started: where it climbed most, what kind of memory, which of the game's threads worked then |
| `crash_info` | everything about a crash (a run's or a Play's) in one answer: cause, record, the card's record, settings, the last minute's memory, events, the end of the log |
| `try_version` | try a new version of the Lab beside this one: self-checks in a copy, one short test, its result against this Lab's, closed again |
| `full_check` | check a new version from front to back, in a copy: self-checks, window and pages, a tick in Settings, and with a build both tests, a trial flight, a standstill after a result and a minute of Play; with a Hustler build its shaders too. One list: passed, failed, not checked. Goes on by itself; call again with the name |
| `lab_window` | use the window without it coming to the front: list what can be pressed, press it, take pictures, open and close its windows. Use this, not UI Automation or the mouse |
| `fps_limit` | whether the fps of a recording were held at a limit (a cap or V-Sync), judged by its frames; reads files only |
| `shader_jobs` | make the shaders of several builds one after another, in the window, at low priority; gives way to Play, games, the person's tests and timed jobs. Only for shaders the person asked for |
| `cancel_queued` | take queued tests out (by run, by setup, or all) |
| `pause_queue` | pause or resume the queue |
| `skip_run` | end the run going on (the window does it) |
| `start_tests` | ask the person again for Windows' permission when tests wait for it |
| `play` | start a build for the person to play (the window does it; queued tests wait) |
| `select_build` | pick the build in the window's BUILD menu |
| `get_build` | one build in detail: folder, git state, how its launcher starts it, its runs |
| `get_events` | the runner's event log (the window's Events, under More) |
| `get_pc_info` | this PC's hardware and settings (the window's This PC, under More) |
| `gpu_cards` | every graphics card as the Test Lab sees it (maker, driver, memory, LUID, PCI bus) with a reading now; runs read the card the game draws on |
| `get_picture` | a run's screenshots as images (deck, end, all) or their paths |
| `export_comparison` | the window's comparison Export: Compare.md and compare.png, returned |
| `list_comparisons` | comparisons exported so far |
| `requeue_run` | run a test again with the same settings (and the same capture tools, `TOOLS=0` and its keys) under a new name |
| `prioritize` | move queued tests to the front |
| `what_differs` | everything that is not the same between two setups, and whether the fps gap is real or noise |
| `fair_ab_test` | two setups run again in turns, as the window's Fair A/B test; then `what_differs` or `compare` |
| `get_analysis` | the advanced analysis of one run, whole or one category (below) |
| `preflight` | before leaving a batch alone: what would go wrong with the queue or the PC |
| `community_share` | send saved fair runs to the community board (public: ask the person first; `dry_run` shows what would go) |
| `list_engines`, `list_packs` | the kinds of build the Lab can run now, and the packs that add more |
| `route_leaderboard` | the leaderboard the window shows is the benchmark's alone (`SingleTests=1` in Settings.txt brings the others back to it, for work on the Lab). This has the benchmark (board `Route / benchmark / ...`) and the camera flights ranked by route, input, console and tools (`leaderboard` has the deck spins) |
| `set_note`, `archive_setup` | a setup's note (shown on the board, in Compare and on the share picture); hide a setup from the boards or bring it back |
| `benchmark_again` | up to 5 more runs of a setup with the settings of its last run |
| `benchmark_preflight` | check a proposed test without queueing it |
| `baseline_watch` | check a measured setup against the saved baseline, or one you name |
| `background_check` | programs busy on this PC now, which would lower the numbers |
| `settings_check` | what was asked of a game against what its log shows (upscaler, frame cap, blur, picture size and more) |
| `set_option` | change one of the Lab's own settings (the window's cog) |
| `check_update` | is there a newer Test Lab? |
| `get_play_log` | the log of a game started with Play (see "Play logs") |
| `hook_read` | what a running game with the Lab hook says about itself (`hook/SPEC.md`) |
| `get_settings`, `set_game_folder` | Settings.txt and the game folder |
| `list_tools`, `open_tool_page` | every tool the Test Lab uses or works beside (PresentMon, Microsoft's compiler files, WPR, nvidia-smi, Windows Performance Analyzer, Radeon GPU Profiler; on Linux also FFmpeg and Hotspot): maker, licence, how it is got, on this PC or not, `usable_in_runs`, `on_in_runs`, `in_a_run`; open a tool's own download page |
| `set_tool` | turn a tool on or off for every run (`{id, on}`; `wpr_profiles` for wpr): Settings.txt `ToolOn.<id>` (below). Answers the set of capture tools new runs get |
| `get_tool` | get Windows Performance Analyzer (Microsoft Store) or, with an AMD card, Radeon GPU Profiler (AMD's .zip, signature checked) straight from its maker |
| `show_to_user` | open on the person's screen: results folder, report, a run's or comparison's or build's folder, a WPR trace in Windows Performance Analyzer (`wpr`), an AMD capture in Radeon GPU Profiler (`rgp`); or copy the report |

## How a benchmark is run and measured

1. The build is fetched if it is a link (always fresh), built if it is source code (Rust, with
   the toolchain its `rust-toolchain.toml` asks for; Rust and, without Visual Studio, Microsoft's
   C++ compiler are downloaded into `Tools\` the first time). The game runs as a normal program
   (not as administrator), as it does for a player.
2. The first run of a build reads how its own launcher starts it (settings, arguments, working
   folder) and every run uses that, unless `launcher: false`. The launcher is asked
   (`LauncherAsk.cs`), else its start file is run in a copy of the build where a stand-in takes the
   game's place (`LauncherCopy.cs`), else its text is read (`LauncherText.cs`). It is read again when
   a script or settings file of the build changes. No build needs code of its own for this.
3. Every run starts from the same benchmark save (`Benchmark save\`), skips the intro, presses
   Enter through the start screens. No controller reaches the game (SDL is told to skip every device, which covers a DualSense in the larp forks, and a stand-in `xinput1_4.dll`
   beside the exe for the run); the person can keep using the PC.
4. Screenshots every 5 s are compared with reference pictures of the benchmark's spot (the deck,
   close view). 5 s after the deck is first seen (if it is not, once the game is in its world with nothing being compiled, or at 240 s when neither is seen), Intel PresentMon times the game from the
   outside for 44 s, two full turns of the camera, or the length set (the saved option `TimedSeconds`, `TIMED=`) (every frame, every PresentMon column), with Windows' counters and the readings of the card the
   game draws on once a second: nvidia-smi on an NVIDIA card, AMD's display library and Windows on an AMD card, Windows
   on any other (unless it is turned off: `NVSMI=0`, or `ToolOn.nvidia-smi=0`). If a person's keyboard or mouse
   reaches the game's window while it is timed, the run is not counted and is done again (up to twice). The pictures are
   not used for this: the camera turns and the player idles, so a picture of an untouched game can match no reference.
   **The benchmark** (`ROUTE=benchmark`, the default) times five parts in one start of the game instead: City (the camera flight, 67 s),
   Night (30 s), Deck (the deck spin, 44 s), Road (30 s) and Coast (30 s). Each part is timed about 5 s after its picture appears.
   Its result is the plain average of the five parts, each counting the same; run.json `places` has each part. A build that can't
   fly the route is timed on the deck alone, and the answer of `queue_benchmark` says so.
5. fps = median of the timed seconds (1000 / median frame time). The 1% low is from the 99th percentile
   frame time. A warm-up run (shaders and pipelines made) is never counted.

A run does not count when the game froze before its timing ended: no new frame for more than 2 s (or ten of its usual frames, if longer),
reaching into the last 2 s of the time asked. A freeze that was over earlier is in its frame times.
Nor does a camera flight count whose camera stood still while the game drew on: the add-on's longest frame is over 250 ms longer than
the frame timer's (`RunJudging.CameraStood`). It is flown once more.

A game that closes by itself before it was timed (often a crash while loading that does not come back) is run
once more (`RETRY=1`) under the same name; what the first try left is in `first-try` in the run's folder.

A game that does nothing before its world is stuck: quiet (little CPU, an idle card, nothing read or written, a still
picture) for 5 minutes, or its window not answering with no CPU for a minute. It is closed with a `-shot-stuck.jpg`
and run once more. `PRESS=0` stops the Test Lab's own Enter and Space presses, for a build that drives its menus
itself.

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

**While the person is away** (Settings > Advanced > "Let AI agents test while I'm away", `set_option` WorkWhenAway, off unless they turn it on; on Linux not on a desktop that doesn't tell when the PC was last touched): the tests you queue
start by themselves once nobody has touched the PC for 10 minutes and no game, film or full-screen program is open, and `alone` and `game` turns (`pc_turn`) wait
for the same. The first touch closes the test's game; that run doesn't count and goes back in line. `WHEN=now` as a line of a test: the person asked for it while
they are there, so it doesn't wait. Keys the Lab presses and `lab_window` don't count as a touch; a script that moves the real mouse does. `lab_status` says `person`.
Off: nothing changes, and tests you queue start at once, so ask first. A Lab you start yourself for a try: set `LTL_PREVIEW=<name>` and `LTL_BEHIND=1`, and its window stays behind the person's.

**Advanced analysis** (written for every run; shown in the Analysis window in advanced mode: Settings > General > Benchmark page, then
right-click a leaderboard row > Analysis): `analysis.md`, `analysis.json`, `analysis-*.png` and `frame-parts.csv` in the
run's folder. Tool: `get_analysis {build, run}`. It holds memory through the run, every logical CPU, the game's
threads, the graphics card, disk and paging, where a frame goes by the build's own log (every "N ms ..." it reports
per frame, medians of the last 30 reports), shaders still being built (`still_warming_up`), whether the picture is like
for like (`like_for_like`: native size, no DLSS, no frame generation), why a game closed (`closed_because`), and the Tracy
sections of runs made before Tracy was taken out. Window request `{"action":"analyze","data":{"build":"<folder or leaderboard name>","show":true}}` writes it again
for every run of a build and can open the window (a problem goes to `agent-log.txt`, never to a box on screen).

**Seeing the window** (window requests, files in `Data\Results\Internal\agent-requests`): `{"action":"compare","data":{"a":"<setup>","b":"<setup>"}}`
marks A and B; `{"action":"open","data":{"what":"add|benchmark|tutorial|settings|cleanup|share|pictures|videos|tools|events|thispc|first-run|advanced-tour|compiling|bug-form|bug-reports-ask|report-example|reports"}}`
opens a window (`tutorial`: Benchmark with the first test's tutorial over it; `first-run`: the first start's setup page; `advanced-tour`: the tour of advanced mode; `compiling`: how far a build is with its shaders; `bug-form`: the bug button's form; `bug-reports-ask`: the
first-start question about bug reports (its answer is kept); `report-example`: an example report; `reports`: every report on this PC); `{"action":"picture","data":{"name":"x"}}` saves every open window as a PNG in `Data\Results\Internal\ui-shots`
(`x-main.png`, `x-1.png`, ...); `{"action":"slider","data":{"at":"0.5"}}` moves the divider of Compare pictures or videos (0 = left edge, 1 = right edge);
`{"action":"click","data":{"window":"<its title>","x":<n>,"y":<n>}}` is a left click at a point of that window's picture (the PNG's pixels), raised inside the app so the person's mouse is not moved (for cards, rows and arrows); `{"action":"press","data":{"words":"<its words or name>"}}` presses a button, tick, menu line or box (or `n` from `clickable`; `text` fills it; the tool `lab_window` does all this and waits for the answer);
`{"action":"close"}` closes everything but the main window.
`{"action":"restart"}` has the window close and start itself again; with `"data":{"with":"<full path of a newer Test Lab exe>"}` it first puts that program in its own place (its own exe is kept beside it as `.old-<time>.exe`). Only between tests and never while a game is being played. This is how the Test Lab is updated: never close its window from outside. The outcome of each request is a
line in `agent-log.txt`.

**Analysis by category** (the window's left column, `# Category` headings in analysis.md, `categories[]` in
analysis.json with each part's `title`, `text`, `chart`, `columns`, `rows`): Summary, Frames, CPU, Memory and disk,
Graphics card, Inside the frame, Picture, Problems, Tracy, Setup. `get_analysis {build, run, category,
format: "md"|"json"}` returns one category or all. Data files per run, all plain CSV: `frametimes.csv` (PresentMon,
every frame), `pc-activity.csv` (once a second: CPU, each logical CPU, clock, the game's CPU/threads/handles/memory,
GPU engines and video memory, disk, context switches, DPC/interrupt time, page faults, pages read from disk and written
to the page file, page file use, standby cache, threads waiting for a CPU, the game's own page faults),
`memory.csv` (whole run, every 5 s), `thread-waits.csv` (each game thread looked at about ten times a second: running,
ready, or waiting and for what: UserRequest = lock/signal/sleep, PageIn/FreePage/VirtualMemory = memory, Executive =
inside Windows), `game-threads.csv` and `game-threads-by-second.csv`, `gpu.csv` (the card's readings with nvidia-smi's column names, any maker, plus `power.kind`: board, chip or share; `nvidia.csv` in older runs), `frame-parts.csv` (ms per frame
by the build's log), `log-metrics.csv` (every repeated log line with the median of each number, and of the first and
last third of the run). run.json also has `loading` (seconds to window, first picture, world, deck), `shader_cache`
(size and growth), `windows` (HAGS, Game Mode, power plan, VBS, page file, commit limit) and `built` (release profile,
rustflags, Rust version, features, program size).

**Play logs**: a game started with Play keeps its log in `Results\Internal\play\<build>-<time>.log` (the last 5 of each build):
how it was started, the game's own output, and how it ended (time, exit code, Windows' memory at that moment). Tool:
`get_play_log {build, tail_lines}`. Beside it, in the folder of the same name: `timeline.csv` (one line a second while it
was played: fps, longest frame, the game's memory and video memory, free RAM, the commit limit, the card's temperature,
clock and use; `PlayTimeline.cs`), and `session.json` with `played` and `last_two_minutes` in words. The end of every Play is also a line in the events. Restarting the Test Lab
(window request `restart`) is refused while a game started with Play is running, and never closes it.

**The person's game comes first.** While a game started with Play runs, or any game the Test Lab did not start itself
(one started by hand, or the game a Play launcher started), no test starts, including one queued after Play began: the
runner waits (one `queued tests wait: ...` line in the events, then `queued tests go on` when it is closed;
`lab_status` `tests_waiting`, and `waits` in the answers of `queue_test`, `queue_benchmark` and `requeue_run`). A run
already under way waits the same way before it starts its game. The Test Lab only ever closes games it started itself
(each is started in a job object of its own and kept with its process id and start time in
`Results\Internal\runner-games.txt`); `skip_run` and Skip end a test's game, never one started with Play.

**A run's own numbers** (`frames` in run.json): `hitches` is the stutter count shown everywhere (a frame over twice the
median of the 60 before it and 8 ms over it; neighbours are one); `stutters` is the older count (over twice the whole
run's median), kept for older runs and the community board. `fps_1pct_low` is the 99th percentile frame, `fps_slowest_1pct`
the average of the slowest 1%. `cpu_total_ms`: the CPU time of one frame over all the game's threads (lower = needs less CPU; same PC only; spinning
threads and shaders being made count, a build's helper programs don't), where `cpu_busy_ms_median` is the drawing thread's alone. `update_ms` (also
in `places`): how long the game's own update of a frame took, without its wait for the drawing; near the frame time = the update holds the fps back.
Only in flights by the Lab's flight add-on since 4.1, and left out where a build's frame loop doesn't fit the frames timed. `places`: the same numbers for each place of a flight through several. `game_file` is the
program's own fingerprint, `game_file_changed_since` the runs of the same setup made with another one.
`<run>-game-settings.txt`: the settings the game held in its memory while timed (`HeldSettings.cs`; not there when the
build does not keep them where the game does). Builds are not made alike for a test: `compare` says what the game held
differently (`settings_that_differ_in_the_game`), or that it was not read. `motion_blur` in run.json is what the game had ("off", "on");
`motion_blur_confirmed` false: neither its memory nor its log says it, so it is what the test asked for.

## Iterating on a build

1. `list_builds`: find a source build and its path. Edit its source there
   with your own file tools. Keep a note of what you changed (a git commit in that folder is
   best: `git` is not run by the Test Lab).
2. `queue_benchmark` with `build` and a new `name` for this variant (one warm-up and one run of the benchmark by default; `runs: 3` to decide between close results). Use
   `warmup: true` after source changes (the shader cache is per build folder, kept between
   runs, so a warm-up matters most for a build's first run).
3. `wait_for_runs` with the names it returned (call again while unfinished).
4. `compare` the new setup against the previous one (or the leaderboard's best), `get_run` for
   details, `read_log` kind `build` if it did not build, kind `warnings` for new warnings.
5. To find where the time goes: `get_analysis` (where each frame goes, the threads, the card), and a run
   with `WPR=CPU` for Windows' own recording. Recorded runs are slower and go on a leaderboard of their own;
   compare speed with plain runs.
6. Check the picture: `get_picture` (the deck and the end, as images); a faster build that
   renders wrong is not better.

## A/B sets (a change against its reference)

The fair test of one change: the test (base + change) and the reference (base alone) in turns, so heat and
background work hit both the same. Noise is about ±0.5 fps: run at least 3 pairs
(the default): with fewer than 3 usable runs a side `ab_summary` says NOT ENOUGH RUNS, never REAL.

    queue_ab {"stem":"inplace", "preset":"best-1", "base":["VICTORY_SUBMIT_SPLIT=1","VICTORY_OFF_LINE=1"],
              "change":["VICTORY_INPLACE=1"], "pairs":3, "switch_check":"in place:", "why":"title memory used in place"}

- The base: `preset` (`Data\Presets\<name>.txt`: line 1 the build's folder in `Builds\`, then `KEY=value` lines), or
  `build` (a folder in `Builds\`), with `base` lines on top (a key the preset has is replaced). `base` alone works too,
  with a `REPO=` line. `LAUNCHER=1` and `EXTERNAL=world:30` are added when the base has none.
- A base with no `ROUTE=`, `TIMED=` or `EXTERNAL=` line runs the benchmark (`ROUTE=benchmark` is added). One with `EXTERNAL=` and no `ROUTE=` is a deck spin:
  `TIMED=` (the saved option `TimedSeconds`, 44 by default) is added.
- `change`: the lines only the test runs get (a key the base has is replaced in the test runs). Several lines are one change.
- It writes `<stem>-a, ref-<stem>-a, ref-<stem>-b, <stem>-b, <stem>-c, ...` (test, reference, reference, test: a PC that warms up slowly favours neither) as queue files that sort in that order (CRLF), and records
  the set in `Results\Internal\ab-sets\<stem>.json` (the runs, the change, `switch_check`).
- Refused, with the reason: `ARGS` with `--console` when `LAUNCHER=1` (the launcher passes it); a key twice in one list;
  a change already in the base; a name in use; a build folder that is not there; anything the queue check refuses.
- `dry_run: true` shows the files without queueing. `first: true` puts the set at the front.

Then `wait_for_runs` with the labels, and `ab_summary {"stem":"inplace"}` (or `{"labels":[...], "references":[...]}`;
`detail: true` adds every run as data with the copystat lines in full and the timed window). It returns `table`
(markdown: a row per run, then mean test, mean ref, test - ref), `verdict` (the gap against the references' spread,
at least ±0.5 fps), `means`, `flags` and `trusted` (true when nothing is flagged). Columns: fps = average of the
timed seconds (run.json `fps_average`), 1% and 0.1% lows (no 0.1% low under 1,000 frames; `low_1pct_real_or_noise` says whether the 1% low's gap is real), stutters; RAM = the game's (`pc-activity.csv`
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
  `shader translated` lines): stutters from warming.
- `switch`: the `switch_check` text (from `queue_ab`, or given) missing from a test run's log, or found in a reference's.
- `picture`: the deck picture more than 5% darker or brighter than the references' (`light ±N%` in the table;
  `DECK NOT SEEN`, `not like for like` there too). Still look at the end pictures (`get_picture`).
- `set`: references disagreeing by more than 0.5 fps; runs that differ in more than the change (their settings
  files); runs not finished; no usable test or reference run; runs with different capture tools (a recorded run's fps
  is never compared with a plain run's: queue the set with the same tools, e.g. `TOOLS=0` in every run).

The timed window is in `<run>-timed.txt` (UTC start, seconds, seconds after the game started), written when the
timing starts; for older runs it is estimated from the status and the PresentMon file's time.

## Queue keys (queue_test)

A queued test is a text file: line 1 the run's name, then `KEY=value` lines (`#` lines are notes; CRLF line
ends). `queue_benchmark` and `queue_ab` write these for you; `queue_test` takes your own.

**Queue files are checked when they come in** (`src/Ltl.Core/QueueCheck.cs`): every few seconds while the window is open,
and again when the runner takes one. A key the Test Lab does not know is passed to the game as it is (a new switch
of a build), unless it is a letter or two away from a Test Lab key or a known prefix (`PRELOAD_MINUTE`,
`VICTROY_X`): that is a typo, and the file is refused with "did you mean". A file that cannot run as meant is not run: it goes to
`Results\Internal\queue-refused\` (kept, not deleted), its status is `not run: queue file refused: <why>`
(so `wait_for_runs` returns; a run going on, or an earlier run of that name, keeps its own status), and the events
get `refused: <run> (queue file <file>, now in queue-refused): <why>`.
Refused: line 1 missing or a `KEY=value` line; a run's name with anything but letters A-Z, digits, dots, `-` and `_`, or over 114 of them; a line that is not `KEY=value`; a key in small letters (`home=user`
is not read); a key not in the table below (`VICTORY_` and the packs' prefixes are settings: any name); the same key
twice with different values; no `REPO=`; a value with `(from its launcher)` in it (copied from a settings file; `WHY` may);
`LAUNCHER` not `1`/`capture`/`0`, `HOME` not `user`/`lab`, `EXTERNAL` not `deck` or seconds, `MAXSECONDS`/`TIMED`/
`ENTERFROM`/`PRELOAD_MINUTES` not a whole number; `--console` twice in `ARGS`, or with no value; the name of a finished
run (its results would be written over; a redo or retry may; looked at again when the runner takes the file). Only
noted, in the events: a value with a note after it (`VICTORY_X=1  # note` gives the game `1  # note`).
`queue_test`, `queue_benchmark`, `requeue_run` and `queue_ab` make the same check and answer `refused` with the problems instead of
queueing; `queue_test` and `requeue_run` also refuse a name that was used before or is already queued, paused or held
(`requeue_run` drops the runner's own `RETRY=`/`REDO=`/`TOUCHED=` marks). A file written by hand straight into `queue\` is taken 2 s after its last change (a file time in the future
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
| `EXTERNAL=world:30` | time from the world, 30 s after it is reached, with the camera turning (the leaderboard's deck test; the default) |
| `EXTERNAL=deck` | time from a recognised still picture of the benchmark's spot. The camera stands still, so the run is never counted (RunValid) |
| `EXTERNAL=<seconds>` | time with PresentMon from that many seconds after the start |
| `MAXSECONDS=<n>` | queued by hand: stop the run after n seconds whatever happens. Queued by an agent (`FROM=agent`): past n seconds the run goes on while the game is still making shaders (a file written in its shader caches, the build's own and the graphics driver's, in the last 5 min), and stops once none has been for 5 min in a row |
| `ENTERFROM=<n>` | the first automatic Enter press comes at n seconds instead of 4 (for testing whether early presses upset loading) |
| `DEEP=1` | everything a run can record at once, to learn why (not to time: the recording costs frames, so never compare its fps with a plain run): `FEATURES=diagnostics` (built into `target-deep\`), and nvidia-smi with every useful field (SM/video clocks, PCIe link, why clocks are held back, encoder/decoder, reserved memory) 10 times a second |
| `RETRY=1` | set by the runner on the one extra try of a run whose game closed by itself before it was timed. The first try's log, crash note and tables are in `first-try` in the run's folder |
| `PRELOAD=1` | run the build's own `victory preload` (all shaders translated, pipelines made) before the game, with the same victory.exe and home; `PRELOAD_MINUTES=<n>` caps it (default 120); output in `<run>-preload.log/.err`. `PRELOAD_SETTINGS=1` also passes the run's own `VICTORY_*` lines to the preload |
| `WPR=<profiles>` | a Windows Performance Recorder trace of the whole run (wpr.exe, part of Windows, run by the helper): `<run>-wpr.etl` by default. Set `WPR_CSV=1` to also create `<run>-wpr.csv` with tracerpt. Profiles: `VirtualAllocation` (every VirtualAlloc/VirtualFree with its call stack: who holds the big blocks), `ReferenceSet`, `ResidentSet`, `Pool`, `CPU`, `GPU`, `DiskIO`, `FileIO`; a comma list. `WPR=0`: no WPR trace, whatever Settings says |
| `VIDEO=1` | the run is filmed, for its video: the game's window only, up to 75 pictures a second, no sound, by FFmpeg (gotten the first time) with the card's own encoder. **The run never counts** (filming costs some fps): the Benchmark window's "Film one more run" makes `<name>-video` after the counted runs. The timed seconds become `Data\Videos\<build> - <test> - <when>.mp4`, the run's folder gets `video.txt`. Not filmed with less than 23 GB free; the newest 3 of each build and test stay, 15 GB in all (`VideosGB=` in Settings.txt). Windows only |
| `RGP=1` / `RGP=0` | an AMD Radeon GPU Profiler capture of one frame, taken after the timed seconds (`<run>.rgp`; AMD cards, RX 5000 and newer; AMD's Radeon Developer Tool Suite, "Get it" in the Tools window) / none, whatever Settings says. Its own leaderboard (RGP) |
| `CARDTIMES=1` | the build's own timer of each pass on the card (`<PREFIX>_CARD_TIMES`, every larp-family build has it, no shader rebuild): the analysis gets "Where the card's time goes, pass by pass" and `card-times.csv`; the passes join `best_of_builds`, `guard` and `update_changes` as "card: <pass>". Such a run goes on a list of its own ("Card times") |
| `TRIAL=1` | a try of a new flight or add-on (`trial_test` writes it): on no leaderboard, never shared or reported. With it: `ADDON=<file>` uses this flight add-on for the run in place of the Lab's own, `TRIAL_STOP=1` stops the flight at the first fault its route tells of (`bench route: trial: ...`) |
| `AFTER=1` (or seconds, up to 60) | a diagnostic recording made after the timed seconds while the game still runs, so the timed numbers never pay for it: Windows' recorder (CPU, card, disk; any card) to `<run>-after-wpr.etl`. On Linux the Lab's own recorder does it (`<run>-after-recording.perf`: perf, Hotspot and Firefox' profiler open it), and the system asks for administrator rights the first time in a session. The run stays on the plain leaderboard |
| `INI=<key> = <value>; ...` | options written into this run's own copy of the save's settings file (`7952987A\settings.ini`; an existing key is set in place, a new one added; the events list them). For builds that read options only from that file (CNF 1.0.9 dropped its LARP_ upscaler, frame-rate and frame-generation switches). A build with a home of its own in tests (a pack's `home`, CNF) gets them in its settings file there, over the pack's `ini` lines; `[section] key = value` names a section. The benchmark save itself is never changed. Every test gets `motion_blur = off` there without asking, and `<PREFIX>MOTION_BLUR=0` where the build has a switch of its own (`TestBlur.cs`); a test that names motion blur, here or by the switch, keeps its own value and is ranked apart |
| `PRESS=0` | the Test Lab sends no key presses to the game's window (it presses Enter every 2 s until the world by default, and Space too after a quiet minute); the game's start screens are shown as they are |
| `OWNWAY=0` | the game's "press" screen and its second black after the first picture stay, and keys are pressed all the way (else both are left out and only the account's choice gets a key: src/Ltl.Core/OwnWayIn.cs) |
| any `NAME_SOMETHING=value` the Test Lab does not know | passed to the game as written, with one event line (a new build's new setting works without a change to the Test Lab) |
| `NVSMI=1` / `NVSMI=0` | nvidia-smi while timed (on by default) / not |
| `READINGS=0`, `OVERLAY=0` | the run without the readings of the PC and the card (CPU, memory, disk, threads, the card timer's block, nvidia-smi), or without the overlay over the game. For measuring what they cost; with `READINGS=0` the run has no analysis and is never ranked |
| `TOOLS=0` | Settings' tools are not used for this run (`ToolOn.<id>`): only what this file says, with the defaults (nvidia-smi on, every capture off). Put it in queue files for speed tests, so a capture turned on in Settings never slows them |
| `PREPARE=1` | only get, build and read the launcher (adds the build; no run) |
| `HOME=user` / `HOME=lab` | the player's own `%LOCALAPPDATA%\victory` (its warmed shaders and pipelines) / the Test Lab's cache for the build (`Data\Cache\<build>`). Default: user for a launcher release (`VIctoryLauncher.exe` in the folder), else lab |
| `TARGET=<folder>` | build into `<REPO>\<folder>` instead of `target` (e.g. `TARGET=target-diag` with `FEATURES=diagnostics`, so the plain build is kept) |
| `COMPILE=1` / `COMPILE=0` | compile the source when it changed / never, whatever Settings > Advanced says |
| `TIMED=<n>` | seconds a deck spin is timed (10 to 180). The window's Benchmark, `queue_benchmark`, `queue_test` and `queue_ab` write the saved option `TimedSeconds` here, 44 by default: two full turns of the spinning camera (one is 22 s, and fps differs by a third with the direction). It was 20 up to 3.0.2, and a warm-up is still 20. A file written by hand without this line is timed for 30 s. Compare only runs timed the same length: `leaderboard` gives `timed_seconds`, `what_differs`, `guard` and `ab_summary` give no verdict across lengths, and a build's row in the window is made of its runs of one length, its newest test's |
| `SCREEN=<name>` | Linux: the test fills this screen (its connector, as COSMIC and xrandr name it: `DVI-I-1`), for builds whose pack has `exact_screen`. The picture is still drawn at the size set and fitted with black bars |
| `GUARD=0` | no controller block (do not use for benchmarks) |
| `WHEN=now` | an agent's test that doesn't wait until the person is away (they asked for it now) |
| `HOOK=0` | do not ask a Lab-ready build for anything (the Lab hook, `hook/SPEC.md`); for measuring what the hook costs. `HOOK=2`: ask it for its timings by pass and job too (detail; costs a few percent of fps, so not for fps comparisons). Default: frames and shader state only |
| `LOCKED=0` | the older version of the deck spin or camera flight. Without it both are locked (`LockedTest.cs`): cars, people, traffic lights, wind, clouds, time, weather, camera and starting moment are the same in every run, by the Lab's add-on and the routes `*-locked.txt`. Locked only as they come (44 s, the Lab's own input), in every kind of build on Windows and Linux except PS5 ones, also one with a script host or loader of its own (the add-on goes in front of its hook). Nobody has to have seen it work there: a run counts only when its own log proves it (`LockedTest.Unproven`), and one that doesn't is a bug to look into. In a build with a host of its own, or of a kind whose pack has no `locked_tests=1`, two tries that never reach the world end it until the program changes (`LockedTest.GaveUp`). `LOCKED=1` tries it once more: such a run is never shared; `run.json` says `locked`. One that started late, had to begin again or flew without its city loaded is not counted and says why (`LockedTest.Missed`). A locked result and one of the older version are never compared or averaged. **A test that would fall back to the older version without `LOCKED=0` is refused before the game is started** (`LockedTest.WhyOlder`; also `ROUTE=benchmark` with `PRESS=0`, `GUARD=0`, `ADDON=` or an input script of its own), by the tools at once and by the runner for a queue file; warm-ups and trials are not. Only a person's own test goes on (`FROM=window`, which the window writes after it has asked them: never write it yourself). In the tools: `older_version`. |
| `ROUTE=benchmark` | the benchmark: the camera flight, the same street at night, the deck spin, a road and the coast, in one start of the game (`routes\benchmark.txt`, `benchmark-locked.txt`; made from the files of the two tests and of Four places by `tools\ltl-route-bench\places\benchmark.py`, whose list `PARTS` says which; the last three have cars and people of their own, `own` in the route). run.json `places` has each part's numbers; the run's own fps and lows are their average, each part counting the same (`FlightPlaces.Overall`). A run timed in other parts is another test |
| `ROUTE=picture-spots-locked` | the picture test (`PictureTest.cs`; the window "Picture quality" under More queues it, with the build at 3840x2160 and DLAA, or without an upscaler where the card or build has none): fixed spots in one start of the game, cars, people, hour and weather the same in every run, a picture of each as in the benchmark's parts (`PartPictures.cs`). Nothing is timed: never counted, ranked or shared, and there is no score. Spots: `places/spots.txt`, then `places/spots.py`. `spots.py <list> picture-<name>-locked.txt` makes a route of candidate places; put into `Data\Tools\RouteBench`, `ROUTE=picture-<name>-locked` takes their pictures the same way |
| `ROUTE=four-places` | the flight through four places (city, the same street at night, island road, coast), a result for each; about 7 minutes a run. The same cars, people, weather and time in every run. In the same builds as the locked tests. Its places share 160 cars, so its city is not the camera flight's: never compare the two. Never shared: the board has one camera flight. To change a place: `places/head.txt`, `python tools/ltl-route-bench/places/make.py record <file>`, that file flown once with `trial_test`, then `make.py route <the run's -route.txt>` |
| `TIMER=0` | leave out the Lab's card timer (`timer/cardtimer.cpp`), which is in every run by default and costs about 2% of the fps, all of it the crash breadcrumbs, one where the card's work changes kind (Hustler 5, deck spin, two runs each, 26 Dec 2026: 44.2 and 44.3 fps with it, 45.5 and 45.2 with `DRED=0`; before 4.0 there was one after every draw: 42.4 and 42.4). Where Direct3D is too old for the lighter ones it still writes one after every draw (the timer's log says which). So compare a run with it only with runs with it. It reads, in any build: the card's time by pass, the render and output size, ray tracing, video memory by kind, shaders built, waits, stutters and what happened in them, and the card's crash (Windows' DRED breadcrumbs; on Linux the Lab's own, `timer/linux/SPEC.md`; into `<run>-gpu-crash.txt`). Community board runs leave it out. `DRED=0`: the timer without crash breadcrumbs. `GPUCRASHTEST=<seconds>`: the timer removes the card from the game at that time, as a card crash does (harmless to the PC), to test the crash report. |
| `CAP=keep` | keep this test's own frame cap, V-sync and pacing lines. Without it every timed run is uncapped (20 Dec 2026): the build's no-cap lines (frame rate unlimited, or 1000 where the build takes no "unlimited"; V-sync off; frame pacing off where the build has it) go over the launcher's and the test's, and other cap keys are left out; `<run>-uncapped.txt` lists what was put in. Warm-ups (`<setup>-warm`) keep their caps. `queue_benchmark` and `explore_setting` add it when a cap setting is asked for |
| `COMMUNITY=1` | a Community test (Run a test > Community test writes it): shared on its own when Share my benchmark results is on. Other runs go only with `community_share` |
| `BOARD_WHY=<SETTING>: <reason>; ...` | why a setting was changed from the build's defaults, shown in the board's * list (the list itself is worked out: settings beyond the standard benchmark ones that differ from the build's launcher, or from `launcher-defaults.txt` beside its program) |
| `REDO=<n>` | set by the runner when a run is redone; `TOUCHED=<n>` beside it: how many of those were for a person's hand on the game |

Old keys (`CLEAN`, `WORLDROWS`, `PROFILE`, `ENGINE`, `NSYSDELAY`, `NSYS`, `NSYS_METRICS`, `PIX`, `PIXGPU`) are ignored or refused
(`NSYS=1`: Nsight Systems is not in this version; `PIX=1`, `PIXGPU=1`: PIX was taken out in 3.0, see below). `RGP`, `NVSMI` and `TOOLS`
take `1` or `0` (anything else is refused).

## Tools in runs, and a leaderboard per set of tools

Settings > Advanced (and the Tools window's "Use in every run", and `set_tool`) turns tools on for every run;
Settings.txt keeps it as `ToolOn.<id>=1|0`:

| id | default | in a run |
|---|---|---|
| `presentmon` | always on | times every run (the leaderboards are its numbers) |
| `nvidia-smi` | on | the card's readings once a second while timed (`gpu.csv`): nvidia-smi on NVIDIA cards, the Test Lab's own reader on others (shown as Card readings there) |
| `wpr` | off | a WPR trace of the whole run, as `WPR=<profiles>`; the profiles are `WprProfiles=` (default `CPU,VirtualAllocation`; Settings has a choice, `set_tool` takes `wpr_profiles`) |
| `rgp` | off | an AMD Radeon GPU Profiler capture of one frame, as `RGP=1` (offered only when the game's card is AMD's) |

Windows Performance Analyzer and Microsoft's compiler are not used in runs (WPA opens WPR traces: the Analysis
window's "Open in Windows Performance Analyzer"; the compiler files are for compiling builds).

Which wins: a queue file's own key always (`WPR=0`, `RGP=0`, `NVSMI=0` turn a tool off for that run;
`RGP=1`, ... on); without one, Settings; with `TOOLS=0`, not Settings (the defaults). A tool that is not on this PC is left out of the run with one event line. When the person installs a
tool from the Tools window ("Get it"), a box asks "<name> is installed. Use it in every run?".

**Captures cost frames, so each set of capture tools has its own leaderboard.** A run's tool set is the capture tools
it really used: `Deep` for `DEEP=1`, `WPR`, `RGP`, joined with ` + ` (`WPR + RGP`); runs made before Tracy or PIX were
taken out keep their sets (`Tracy`, `Tracy (heap)`, `WPR + PIX`, ...). PresentMon and nvidia-smi are always there and make no board of
their own. Plain runs (no capture tools) are on the usual boards; the window's leaderboard header has a switcher
(Settings.txt `BoardTools=`, empty for plain runs) that lists the sets with runs, and turning a capture on switches
the boards to the set new runs go on. Only like is compared with like: Compare's verdict and `compare`/`what_differs`
say "not like for like" when A and B ran with different tools (`like_for_like: false`, `tool_sets`; a setup name given
to `compare`, `what_differs` or `fair_ab_test` means its plain runs when it has any, else its newest run's set); "Benchmark again"
and the fair A/B test (and `requeue_run`) run each setup again with its own tools (`TOOLS=0` and its keys); `ab_summary` flags a set that
mixes them; Report.md has one Builds table per set. Older runs (before this) get their set from their settings and
result (`WPR=`: WPR).

What each run records about its tools: `Results\Internal\<run>-tools.txt` (`set=<tool set>`, then `<id>=on|off (why)`
for each tool, `wpr_profiles=`), run.json `tool_set`, `leaderboard`, `tools` and `captures` (kind -> path), run.md's
"Leaderboard", "Tools" and capture lines, and `captures.txt` in the run's folder (the Analysis window's buttons).

**PIX** was taken out on 21 Dec 2026: under PIX a build compiles its shaders again into a cache of
their own, which took hours, and its graphics capture often failed to save. `PIX=1` and `PIXGPU=1` are refused,
`PIX=0` in old files is ignored, and saved presets drop those lines when they load. Old runs keep their numbers and
their `WPR + PIX`-style boards; their `.wpix` files stay in their folders and count toward the recordings limit.
Where the card's time goes: `CARDTIMES=1` (the build's own pass timer, no shader rebuild).

NVIDIA Nsight Systems is not in this version: it was tried, and on the test PC its report never finished saving.
`NSYS=1` is refused (use `WPR=` or `CARDTIMES=1`); `NSYS=0` and `NSYS_METRICS` in old files are ignored.

## Presets (play a build with settings of its own)

`Data\Presets\<name>.txt` adds `<name>` to the Play menu: line 1 is a build's folder name (as in `Data\Builds`, a
build tested before, so its launcher's settings are known); then `KEY=value` lines (`#` lines are notes). The
`VICTORY_` lines go on top of the build's launcher settings; `HOME=user` plays in the player's own
`%LOCALAPPDATA%\victory` (warmed shaders of a launcher release) instead of `Data\Cache\<name>`.

## Folders

- `Builds\<name>\`: every build (source trees and ready exes). Yours to edit. The open window lists a folder put here about 20 s after the last file in it was written (not while a test runs)
- `Results\`: Report.md, results.csv, a folder per build and run (run.md, run.json, frames.md,
  frametimes.csv, pc-activity.csv, gpu.csv, screenshots, game-log.txt, game-warnings.txt,
  build-log.txt, captures.txt), Comparisons\. The captures themselves stay in `Results\Internal\`
  (`<run>-wpr.etl`, `<run>.wpix`).
- `Results\Internal\`: the runner's working files (queue\, summary.csv, `<run>-*` files,
  runner-events.txt, runner-errors.txt, window-errors.txt, window-freezes.txt, skipped-errors.txt, agent-log.txt). Read freely; only add to `queue\` (via
  the tools).
- `Benchmark save\`: the save every run starts from. Do not change it.
- `Cache\<build>\`: each build's shader caches. `Tools\`: Rust and Microsoft's C++ files for compiling.
- `My save\`: the person's own save for Play. Do not touch.
- `Save backups\`: its last versions, one .zip each (the window's Saves on the Play page). Do not touch: they may be all that is left of a save.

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

**Rules for single builds** (`rules/builds.txt`, `src/Ltl.Core/BuildRules.cs`): settings one build must or must not get, read from public `main` each time the Lab opens. The lines, what they can't do and how a change goes online: `rules/README.md`. `run.json` `build_rules`: what they changed in a run. Runs of one build with different rules are never averaged together. `set_option BuildRules 0` turns the reading off.

**Builds that are the game's own program (Hustler and what comes of it)** need no pack and no steps by hand (`src/Ltl.Core/Hustler.cs`, Windows only).
Told by what the files are, never by a name: the program has a section `.pcdata` that begins with `HUSTLER` and names the library beside it,
which holds the build's code and its settings (`<PREFIX>_GAME_DIR`; Hustler's is `LARP_`). What is different about them:
- A download has no such program, only the tool that makes it (`<tool> pc-program <game> <program>`). Adding the build runs that tool on the person's own game. The made program is game data: it stays in the build's folder and is never shared.
- Some leave out `render.pack`, `render.pipelines` or `D3D12\D3D12Core.dll`. The Lab says which one is missing, and does not fetch it. Without `render.pipelines` alone the game still plays, but its shaders can't be made beforehand.
- They read `env.ini`, `options.ini` and `play-set.txt` over their environment. So the Lab's settings are put at the end of `env.ini` while the game runs and taken out after it (`Results\Internal\env-lines-placed.txt` lists where).
- The console is a setting (`LARP_CONSOLE`), not `--console`. Shaders are warmed up by a start with `LARP_PC_RENDER_COMPILE`. Deck spin and camera flight are the locked ones.
- A test uses the shader folder of the build's Play settings (`<PREFIX>_CACHE_DIR`), where Warm up put them, and never their save or their `<PREFIX>_HOME`: a test has a home folder of its own in the build's cache folder. A build that knows `<PREFIX>_HOME`, `_PC_DLSS`, `_DLSS_PATH`, `_PC_STREAMLINE` or `_STREAMLINE_DIR` is told its folder and where NVIDIA's files are beside it, as its own launcher does.
- A VIctory fork that reads an `env.ini` beside its program over its environment (Beer) gets the test's settings at its end too, in tests only.
- Not done: compiling one from source code (add a release), and reading the picture's size from its log.

Packs today: `vilocity`; on Linux `nativ64`, `pengvin`, `sabre`.
Packs that are still there but not supported, so do not offer them as working: `kyty` and `anyps5` (PS5 files; never
tested with a real PS5 copy), `xcl`, `anyxboxx` and `kelvaroq` (the original projects are gone), `scarlett`
(ScarlettPort; no updates since November 2026, and it crashed when tested).

- A build's kind is found from its files. When its pack is not on the PC the user is asked once (what is
  downloaded, from where, how big). A queued test may carry `PACK_OK=1` when the user has already agreed.
- A pack agreed to takes GitHub's newer copy of itself (main branch; checked at most every 6 hours, when the tests
  start and before each test). `runner-events.txt` gets a `build pack <name>: updated from GitHub (+ new line; - old line)`
  line, the replaced copy goes to `Data\App\packs\old`, and a pack edited on the PC is left alone (delete its `.github` file to
  let it be replaced again). A copy that does not read as the same pack, or GitHub out of reach, leaves the pack as it is.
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

## The code (for changing the Test Lab itself)

C# on .NET 10, in parts (each a folder in `src`). Everything that is the same on every system is in one place:
- `Ltl.Core`: results, boards, analysis, reports, the queue and the runner, the agent commands. It must build without Windows: what it needs of the system it asks through `Os` (`Ltl.Platform/Os.cs`).
- `Ltl.Platform`: those questions as interfaces. A job a system does not have yet throws `NotOnThisSystem`, which says so on the error stream and in `runner-errors.txt`; never return a made-up answer instead.
- `Ltl.Platform.Windows`, `Ltl.Platform.Linux`: how each system does them.
- `Ltl.App.Wpf`: the window on Windows, and in `Ui/` the code and XAML both windows share. `Ltl.App.Avalonia`: the window on Linux (and it
  builds on Windows): `Wpf/` gives the shared code WPF's names on Avalonia and reads the same XAML, `System/` has what only this system does.
  A new page or button goes into `Ltl.App.Wpf/Ui` and is then on both; what a system does itself goes behind an interface (`Os.cs`, `OverGame`,
  `Shell`, `Paint`), with a loud "not on Linux yet" where Linux has no half, never a silent nothing. `Words` holds the words that differ.
- `Ltl.Cli`: `ltl`, the agent commands on Linux without the window. `timer/linux`: the frame timer (C); build it with `timer/linux/build.sh`.
  `timer/linux/ffmpeg.sh` builds the small FFmpeg (LGPL) the Linux Lab shows videos with; its source has to lie beside every Linux download.
  The camera flight for Linux (`app/linux/libltl-flight.so`) is not in the repository: building the Lab on Linux builds it (Rust and g++ needed) when it is missing or its source has changed.
- Linux checks: `ltl selftest` (all, by several processes at once, under half a minute) or `ltl selftest <words>` (only the checks with these words in their name, under a second: while you work on one part); `ltl selftest --one` makes all in one process, one after another, and `ltl selftest --part 2/4` only what the second of four does, to look for a fault (`src/Ltl.Core/Checks/CheckParts.cs`; every check makes what it needs itself, so that it runs in any part or alone); `xvfb-run src/bin/Lab-linux/leonida-test-lab --selftest [words]` (the window and its dialogs too, no Windows and no game needed; it writes `Data/Results/Internal/selftest.txt` beside the program); `ltl windowcheck <program> <arguments> <pictures folder>` (every job with a game's window, on `tests/linux-game`);
  `python3 tests/frame_timer_soft.py` (the kept frame timer in a small game, on Mesa's software card), `python3 tests/parity.py` (every command, key and setting has a row in `docs/linux-parity.md`). `build-linux.sh` makes the download.
  The card timers without a game: `tests/card-timer-linux.cpp` (Linux), `tests/card-timer-parts.cpp` and `tests/card-timer-hooks.cpp` and `tests/card-timer-picture.cpp` (the game's own frame saved, `timer/picture.h`) (Windows, or wine); each says on top how to build it.
  The camera flights on Linux without a game: `python3 tests/flight-linux.py <route file> ...` flies them through `libltl-flight.so` in a stand-in
  (`tests/flight-game-linux.cpp`): the locked benchmark and Four places in 1 to 2 minutes, or with `--real-time` as long as they really take. GitHub flies the locked benchmark so.
  The results website: `node tools/report-relay/test.mjs` (its numbers, and example uploads the Lab makes) and `node tests/website.mjs`
  (every page and button in a real browser, with made-up results).
- Paths in `Ltl.Core`: folders as separate parts of `Path.Combine`, and `Paths` for anything else; a path read from a result may be the other system's.

Windows: build with `build.cmd`; the result is `src\bin\Lab\Leonida Test Lab.exe`, one file with .NET inside.

**Every reported bug has a test that stays.** `tests/reported-bugs.txt` lists each report (GitHub, testers, Max) with the check that keeps it from
coming back. Fixing a report means adding its lines there, with a check that fails without the fix. `python3 tests/reported-bugs.py` (Linux, under 3
minutes) runs all of them; neither download can be packed before it passed on the committed source. Never put a person's name, folder or a PC's ids in a test.

The Windows download of a release is packed by `tools/pack-windows` alone (how: the top of its `Pack.cs`), never by hand;
`pack-windows check <zip>` checks a finished one.

The locked routes' cars and people come from recordings of the game's own traffic. `python3 tools/ltl-route-bench/places/remake.py` makes them again
(8 s; `check` only compares; its top says how a new recording gets in, `places/sources.txt` which recording each place has), and runs the route tools'
tests. `places/check.py <route>` looks for faults in a route before it is flown, `places/after.py` goes through a run that was watched.

What each build accepts, refuses and caps at its start is in `tools/build-sheets` (how a new version is studied: its README.md). `tools/fake-builds` makes stand-ins from
that, and the self-checks named `stand-in builds` start them with what the Lab gives in Play and in a benchmark. Change how a build is started: run those.

`sh tools/trial-merge.sh <branch> ...` joins branches in a folder of its own and says what clashes and which checks fail. It pushes nothing.

**The next version is always put together.** A finished part goes in with `python3 tools/together/ready.py <branch>` (private copy only): it is joined with
`next` and everything else that is ready, checked on Linux and Windows and packed, and only then `next` moves. Nobody merges into `next` by hand. What
fails or clashes comes back in words. When GitHub starts no jobs, `tools/together/together.py here` does the same without it (how: its top).

**A release is made by one command**, `tools/release/release.py` (how: its top), on the PC that is signed in to GitHub and Cloudflare: it packs
(`.github/workflows/pack.yml`), waits for the checks, tries the packed Lab, has every build tried, scans, publishes, updates the website and presses Update in a copy. Without
the owner's yes for that very version it puts nothing online. `--dry` is a practice. After changing it: `python3 tests/release.py`.

**Publishing a release: "Set as the latest release" is ON** (API: `"make_latest": "true"`), so that GitHub's page shows the newest one.
2.0.13 carried that mark until 4.0.0, as a step for older Labs: a Lab before 2.0.13 asks GitHub for the "Latest" release alone and
can't install 3.0 or later, so its user unzips the new version by hand. 2.0.13 and later look through all releases and take the
highest version. Run `pack-windows published` right after publishing: it fails when the mark is on another release or a download is missing.

Linux: `dotnet publish src/Ltl.Cli -c Release` (one file with .NET inside), then `src/bin/ltl/ltl selftest` (exit code 0, ends with ALL OK). It builds the Windows program too: `dotnet publish src/Ltl.App.Wpf -c Release`.
After any change: build with 0 warnings, then run `"Leonida Test Lab.exe" --selftest` in a copy of the Lab (exit code 0, `Results\Internal\selftest.txt` ends with ALL OK). The downloads hold no self-checks (`-p:Checks=false`, set by `tools/pack-windows` and `build-linux.sh`): use a program you built yourself. Code outside the checks may not need them: build once with `-p:Checks=false` when you touch either side.
The self test replays real recorded runs (`tests\recordings`) through the decisions in `GameWatch.cs`: a change to how the world, compiling or a stuck game is told must keep them passing.
A running Lab updates itself: the window request `{"action":"restart","data":{"with":"<full path of the new exe>"}}` (refused while a test runs).

Where a decision lives:
- What the game is doing (menu, compiling, in the world, settled, stuck, frozen) and every number used to tell: `src/Ltl.Core/GameWatch.cs`.
- What the runner does about it (key presses, when timing starts, retry, setting a build aside): `src/Ltl.Core/RunTiming.cs` (when), `RunJudging.cs` (counted or not, and why), played by `MeasureLoop.cs`; everything that touches the PC is in `RunnerMeasure.cs`.
- Which queue keys exist: `src/Ltl.Core/QueueKeys.cs`, one line each (a new key goes there and in `docs/linux-parity.md`). What happens to an unknown one: `src/Ltl.Core/QueueCheck.cs`.
- Which program a build is and its setting names: `src/Ltl.Core/Engine.cs`, `src/Ltl.Core/Packs.cs`.
- What a run's numbers mean (stats, bottleneck, stutter causes): `src/Ltl.Core/Frames.cs`; the report pages: `src/Ltl.Core/AnalysisRun.cs` (their order; each part is a method in the `Analysis*.cs` file of its subject).

| File | Its job |
|---|---|
| `src/Ltl.Core/AbSummary.cs` | An A/B set read at once (the agent tool ab_summary): each run's numbers in one table, the means of the test runs and of the references and their di... |
| `src/Ltl.Core/Agent.cs` | The AI-agent interface: "Leonida Test Lab.exe" agent mcp   (an MCP server on stdin/stdout) "Leonida Test Lab.exe" agent <tool> [json]   (one tool,... |
| `src/Ltl.Core/AgentAb.cs` | The A/B tools: queue_ab (a test and its reference in alternating pairs, in one call) and ab_summary (the whole set in one table, with the sanity ch... |
| `src/Ltl.Core/AgentBuilds.cs` | The tools for playing a build, its settings, and this PC |
| `src/Ltl.Core/AgentMcp.cs` | The agent interface as a program runs it: one tool from the command line, or all of them over MCP (one JSON message a line on standard input, one answer a line on standard output) |
| `src/Ltl.Core/AgentQuestions.cs` | The tools that answer a question over several runs or builds: the best of every build, what to port, which update changed what, the guard, why a result is what it is, recordings, notes and files to share |
| `src/Ltl.Core/AgentQueue.cs` | The tools for the queue and the run going on: wait, cancel, pause, skip, start |
| `src/Ltl.Core/AgentResults.cs` | The tools that read: what the Lab is doing, its builds, boards and runs, and everything one run left behind |
| `src/Ltl.Core/AgentRuns.cs` | The tools for finished runs: pictures, comparisons, running one again, notes, sharing, archiving, and a fair test of a change |
| `src/Ltl.Core/AgentSettings.cs` | The tools for the Lab itself: its options, capture tools, updates, engines, packs, game folders, and showing things to the person |
| `src/Ltl.Core/AgentTests.cs` | The tools that queue tests: a benchmark, a test with its own lines, a setting at several values, what holds a build back |
| `src/Ltl.Core/AgentTrials.cs` | The tools for whoever works on the tests: trial_test, same_runs, memory_from_start, pc_turn, crash_info, try_version, full_check |
| `src/Ltl.Core/Away.cs` | Agents' tests only while the person is away: when that is, and which tests wait |
| `src/Ltl.Core/AgentWindow.cs` | The tools that use the window: lab_window, shader_jobs |
| `src/Ltl.Core/BuildSpace.cs` | What each build takes on the disk, for Clean up space: what may go, and what always stays (saves, a person's own folder, what a link leads to) |
| `src/Ltl.Core/SavePlaces.cs` | Which files are saves, for everything that deletes; clearing a build's shaders without the saves beside them |
| `src/Ltl.Core/ShaderThreads.cs` | How many threads a shader warm-up may use: by the processor and the free memory; the builds' own settings for it |
| `src/Ltl.Core/ShaderLine.cs` | The line of builds whose shaders are to be made, and what it gives way to |
| `src/Ltl.Core/FullCheck.cs` | A new version checked from front to back: its steps, the program that goes through them, the list |
| `src/Ltl.Core/Trial.cs` | A trial's files: which add-on a run uses, its fingerprints, the copies in Data\Trials |
| `src/Ltl.Core/PcTurns.cs` | The list of jobs on the PC: what may go on at once, whose moment has come, what the window says |
| `src/Ltl.Core/SceneLog.cs` | What a flight showed each second (cars, people, camera, weather); two setups' streets against each other; a flight whose cars are gone |
| `src/Ltl.Core/SameRuns.cs` | One run laid over another, second by second |
| `src/Ltl.Core/StartMemory.cs` | The game's memory once a second from its start, and its busiest threads in the first 90 s |
| `src/Ltl.Core/CrashInfo.cs` | Everything known of one crash, as one answer |
| `src/Ltl.Core/TryVersion.cs` | A new version of the Lab tried in Data\Versions |
| `src/Ltl.Core/Analysis.cs` | Advanced analysis of one run, from the files the run already left in its results folder (nothing is measured again): analysis.md with every breakdo... |
| `src/Ltl.Core/AnalysisRun.cs` | One run's analysis being written: what every part of it shares, and the parts in their order. Each part is a method that reads what it needs, adds its text, table and chart (Add) and its numbers (json); a part whose file is not there adds nothing. AnalysisFrames.cs, AnalysisStutters.cs   frametimes.csv AnalysisMemory.cs                        memory, loading, paging AnalysisPc.cs                            CPU, card, disk and the game's threads while timed AnalysisRecording.cs                     the recording after the timed seconds AnalysisLog.cs                           the build's own log AnalysisCard.cs                          the card's time by pass AnalysisSummary.cs                       how it was started, Tracy, the summary |
| `src/Ltl.Core/AnalysisCard.cs` | The graphics card's time by pass: from the build's own log, from the Lab hook or the Lab's card timer, and what the card was on when it crashed |
| `src/Ltl.Core/AnalysisFrames.cs` | The timed frames of one run (frametimes.csv): how long they took, where their time went, and how they reached the screen. (AnalysisRun.cs has the order of the parts; AnalysisStutters.cs has the slow frames.) |
| `src/Ltl.Core/AnalysisLog.cs` | What the build's own log says of one run (game-log.txt, game-warnings.txt): where a frame goes, shaders, the picture, shortcuts, complaints, and why a game that closed did |
| `src/Ltl.Core/AnalysisMemory.cs` | One run's memory and loading: memory.csv, the memory columns of pc-activity.csv, and the states the Lab saw (states.csv) |
| `src/Ltl.Core/AnalysisPc.cs` | The PC during the timed seconds: every logical CPU, the graphics card and the disk (pc-activity.csv, the card's own csv), and the game's threads (game-threads*.csv, thread-waits.csv) |
| `src/Ltl.Core/AnalysisRecording.cs` | The recording taken after the timed seconds, as the lists EtlRead and PerfData write: after-threads.txt (who waits for whom, locks, who took a core, memory, files) and after-cpu.txt (which programs and which code used the CPU) |
| `src/Ltl.Core/AnalysisStutters.cs` | The uneven frames of one run: the beat stutters come on, loading and shader compiling beside them, how the frame time follows the camera, and the worst frames with their likely causes |
| `src/Ltl.Core/AnalysisSummary.cs` | How one run was started, its Tracy capture, and the first things to read: the summary and the top findings |
| `src/Ltl.Core/BackgroundReads.cs` | The one way a window reads files: in the background, one read of a kind at a time, the answer handed over on its own thread; and a growing file read on from where the last read stopped |
| `src/Ltl.Core/CompareExport.cs` | Two tests side by side: Results\Comparisons\<A> vs <B>\Compare.md (every number of both, the difference, which is better; how their frame times spr... |
| `src/Ltl.Core/Data.cs` | What the window and the agent read about runs: their settings, pictures, PresentMon numbers, frames, and the builds tested before |
| `src/Ltl.Core/deck.cs` | Leonida Test Lab: is this picture the benchmark's spot (the close view on the deck after loading, before the camera pulls back)? It is compared wit... |
| `src/Ltl.Core/Engine.cs` | The programs that run GTA VI on a PC ("engines") |
| `src/Ltl.Core/SaveBackups.cs` | The person's save: copied before and after Play, which copies stay, and the way back to one (the window: `Ui/Saves.cs`) |
| `src/Ltl.Core/KeptDownloads.cs` | The file each build came as, kept in the Lab's folder to put the build back: the limit, what is kept, why one was not |
| `src/Ltl.Core/TakeOver.cs` | What another version of a build takes over from the one that is here: a copy of its shaders, Play settings and note, and how far that is. No tool of its own: `lab_window` presses its button |
| `src/Ltl.Core/ShaderPlaces.cs` | Where a build's shaders can be besides its cache in the Lab: its own folders, its launcher's, a version no longer in the Lab. Only read; `TakeOver.Begin` copies from them before Play, a warm-up or a test. What the driver and Windows keep (DXCache, D3DSCache) is never copied, the driver finds it by itself |
| `src/Ltl.Core/Hustler.cs` | Builds that are the game's own program made for Windows: known by what they are, made from the player's game, their settings files |
| `src/Ltl.Core/FlightPlaces.cs` | A camera flight through more than one place: a result for each, and the whole's as their average |
| `src/Ltl.Core/TestBlur.cs` | Motion blur off in every test, what the game really had, and which finished runs had it off |
| `src/Ltl.Core/HeldSettings.cs` | The settings the game itself holds while it is timed, read from its memory (never written). A new version of the game needs a new Version in it |
| `src/Ltl.Core/PartPictures.cs` | One picture of each part of the benchmark (`part-<n>-<name>.png` in the run's folder), taken 3 s of the game's clock before that part is timed, so the same moment in every build, in the size the game draws (a screen of another shape stretches it: `ShotCrop.Shown`). A new version of the game needs its clock's place in it (the size's is in `HeldSettings.cs`). Never uploaded; the oldest go above 2 GB |
| `src/Ltl.Core/PictureTest.cs` | The picture test: its queue lines and the build's settings for it, its runs, what a picture was really drawn with, and the marking of what differs |
| `src/Ltl.Core/PlayTimeline.cs` | What a game did while it was played, one line a second, and its last two minutes for a crash record |
| `src/Ltl.Core/StutterPlaces.cs` | Where on a camera flight the stutters are, and whether they come back in every run |
| `src/Ltl.Core/Frames.cs` | A run's frames (PresentMon's file), its statistics, the PC's activity, and the frame breakdown (frames.md, frametimes.png, pc-activity.png) |
| `src/Ltl.Core/GameWatch.cs` | What the game is doing right now, told only from signals that every build gives off: is its process there, does its window answer, how busy are the... |
| `src/Ltl.Platform.Windows/Gpu.cs` | The graphics cards of this PC, the one a game draws on (by its video memory), and its readings for every maker: nvidia-smi's columns, AMD's display library, Windows' graphics kernel |
| `src/Ltl.Platform.Windows/Helper.cs` | The helper (Leonida Test Lab.exe --helper <window pid>): the only part that runs with administrator rights |
| `src/Ltl.Platform.Windows/SafeFolder.cs` | The folder in Results\Internal that part runs PresentMon from, which only administrators can change: made when it starts, gone when it ends |
| `src/Ltl.Core/NativeParts.cs` | The libraries that are not .NET code, carried in the program and loaded without unpacking anything outside the Lab's folder |
| `src/Ltl.Core/OwnTemp.cs` | Data\Temp: temporary files of the Lab and of all it starts |
| `src/Ltl.Core/GameThreads.cs` | How busy each of the game's threads was, second by second: both systems' -threads.csv files |
| `src/Ltl.Core/HiddenBuilds.cs` | The builds hidden on the Play page: each by its own name, with the results that were archived with it, until it is brought back |
| `src/Ltl.Core/Json.cs` | JSON in and out (no outside library) |
| `src/Ltl.Core/Lab.cs` | The Test Lab's folders, read from Settings.txt next to the program |
| `src/Ltl.Platform.Windows/Native.cs` |  |
| `src/Ltl.Core/Packs.cs` | Build packs: one small text file per kind of build that is not a VIctory fork, kept in the Test Lab's GitHub repo (packs\<name>.txt, listed in pack... |
| `src/Ltl.Platform.Windows/PcCounters.cs` | What the PC does while a run is timed, once a second, from Windows' own performance counters (any CPU, any graphics card; nothing loaded into the g... |
| `src/Ltl.App.Wpf/Program.cs` | Leonida Test Lab: one program |
| `src/Ltl.Core/QueueCheck.cs` | Queue files are checked when they enter the queue (and again when the runner takes one), so a file the runner cannot run as meant is refused with a... |
| `src/Ltl.Core/QueueKeys.cs` | Every key of a queue file, one line each: what kind it is, the values it takes, and which were taken out |
| `src/Ltl.Core/Report.cs` | Results that people and AI tools can read (made again from the runs' own files after every run): Results\Report.md   this PC, how runs are measured... |
| `src/Ltl.Core/Runner.cs` | The test runner: a background worker inside the window |
| `src/Ltl.Core/Rgp.cs` | AMD Radeon GPU Profiler (RGP=1): AMD's panel CLI waits before the game starts and takes one frame after the timed seconds |
| `src/Ltl.Core/RunnerSteps.cs` | The steps of one test (see Runner.cs) |
| `src/Ltl.Core/TestEnv.cs` | The settings (environment) a test's game is started with, step by step: the launcher's, the test's, the Lab's own. Writes nothing, so the self-checks ask it about any build |
| `src/Ltl.Core/RunnerAfter.cs` | After the timed seconds of a test (see RunnerSteps.cs): the captures that follow them, and saving the recordings |
| `src/Ltl.Core/RunnerBuild.cs` | One test's build (see RunnerSteps.cs): found or made, its game file picked, its tools planned, and the game started |
| `src/Ltl.Core/RunnerInput.cs` | How a test is started and driven unless it says otherwise (see RunnerSteps.cs): the menu keys and the turning camera, frame caps taken off, and the NVIDIA profile |
| `src/Ltl.Core/RunTools.cs` | Tools in runs: which tools a run uses, and the leaderboard each run goes on |
| `src/Ltl.Core/Toolchain.cs` | What a build from source needs, the first time it is needed, all in Tools\ (nothing installed): Rust (Tools\Rust) and, without Visual Studio's C++... |
| `src/Ltl.Core/Tools.cs` | The tools the Test Lab uses or works beside, where each comes from, and whether it is on this PC |
| `src/Ltl.Core/Util.cs` | Small helpers shared by the window, the runner and the agent: files, CSV, numbers, processes |
| `src/Ltl.Platform.Windows/Win32.cs` | Windows calls the runner needs: starting programs with no window and their output in files, reading a process's settings (its environment), picture... |
| `src/Ltl.App.Wpf/Ui/AnalysisSummary.cs` | The Analysis window's header and its Summary page: one screen with what a benchmarker needs to judge a run (its numbers, what limited it, the frame... |
| `src/Ltl.App.Wpf/Ui/AnalysisWindow.cs` | The Analysis window (advanced mode): every chart and breakdown of one run, from Analysis.Write, in the Test Lab's own window style, grouped by cate... |
| `src/Ltl.App.Wpf/Ui/Bench.cs` | Benchmark mode: one sortable table (a row per build, its runs on a chevron), a fair badge per setup, head-to-head for A and B (with C on a ctrl-cli... |
| `src/Ltl.App.Wpf/Ui/BenchSide.cs` | Benchmark mode's right side (see Bench.cs): recent tests by day, or head-to-head for the builds picked, with their frame times |
| `src/Ltl.App.Wpf/Ui/FirstTest.cs` | The first start and the first test: setup, pick a build, how far it is, its result or what went wrong; and what the Benchmark page shows after one build and after two (Seen) |
| `src/Ltl.App.Wpf/Ui/CompileView.cs` | How far a build is with its shaders, drawn: the panel on the first test's page and the window of its own |
| `src/Ltl.App.Wpf/Ui/FirstTestChecks.cs` | The self-checks of the first test and of what the Benchmark page shows when |
| `src/Ltl.Core/CompileProgress.cs` | How far a build is with its shaders, from its own output, its cache folders and its process: steps, counts, time left in a step |
| `src/Ltl.App.Wpf/Ui/BenchTable.cs` | Benchmark mode's table (see Bench.cs): a row per build with its best setup, its columns, menu and badge, and its runs under it |
| `src/Ltl.App.Wpf/Ui/BuildPage.cs` | One build's page: its newest film, the fps of each of its versions, its fps through the benchmark with a picture of each part, and the click on that graph that shows the place in the film; its checks are in `BuildPageChecks.cs` |
| `src/Ltl.App.Wpf/Ui/PickedBuild.cs` | The leaderboard before advanced mode is on: the short list and the build picked in it, its fps through the benchmark beside another build's, its runs; and where the running test's row stands |
| `src/Ltl.App.Wpf/Ui/ChartView.cs` | The Analysis window's own charts: drawn from the numbers (Analysis.ChartSpec), so they answer the mouse |
| `src/Ltl.App.Wpf/Ui/AllSettings.cs` | "Settings of all builds" (Play page): every build's common settings side by side, and one pick for all of them, written into each build's own Play settings and filled into the Benchmark window (`SameForTests` in Settings.txt); what each build calls a setting is in `src/Ltl.Core/SameSettings.cs` |
| `src/Ltl.App.Wpf/Ui/Cleanup.cs` | The window's own message boxes (in its look), and "Clean up space": a page with what each build takes on the disk (BuildSpace.cs); the person picks what goes |
| `src/Ltl.App.Wpf/Ui/Compare.cs` | Compare: A and B, marked on the leaderboard (a click: A, then B; again: out), their numbers side by side, and the export |
| `src/Ltl.App.Wpf/Ui/Crop.cs` | Pictures are shown as the game alone: the game window's title bar and any black bars round the picture are cut off when a picture is shown |
| `src/Ltl.App.Wpf/Ui/Dash.cs` | Benchmark: memory (RAM, VRAM), what holds a build back (CPU or GPU), the test's conditions, and the tools under the leaderboard: frame times, bottl... |
| `src/Ltl.Core/Deep.cs` | Benchmark: what a run's own records say beyond fps, read from what is already recorded (PresentMon's every column, nvidia-smi once a second, the PC... |
| `src/Ltl.App.Wpf/Ui/DeepUi.cs` | Benchmark: showing what Deep.cs reads from a run (the test's page, Test conditions, head to head, the charts) |
| `src/Ltl.App.Wpf/Ui/Dialogs.cs` | The + (add a build) and Benchmark dialogs, in the window's own look |
| `src/Ltl.App.Wpf/Ui/FolderPick.cs` | Picking a folder with Windows' own current folder window (the one with the address bar and search), not the old small tree |
| `src/Ltl.App.Wpf/Ui/Home.cs` | The home line and buttons, builds as cards, and the live graph of a run going on |
| `src/Ltl.App.Wpf/Ui/LabWindows.cs` | The Lab menu's own windows: Events (the runner's log as one card per run) and This PC (the hardware, Windows settings and folders a benchmark depen... |
| `src/Ltl.App.Wpf/Ui/MainWindow.cs` | The Test Lab window: what is running, what is next; Play, Benchmark, add... |
| `src/Ltl.App.Wpf/Ui/MainPlay.cs` | Play as the window does it (see MainWindow.cs): starting a build, what is watched while it runs, and how it ended |
| `src/Ltl.App.Wpf/Ui/MainRequests.cs` | What an AI agent asks of the window (Results\Internal\agent-requests, written by Agent.AskWindow): only the window can do it |
| `src/Ltl.Core/WayBack.cs`, `src/Ltl.App.Wpf/Ui/GoBack.cs` | Going back to the version before an update: what is kept, and who asks. A new list of the Lab goes in `WayBack.Lists` |
| `src/Ltl.App.Wpf/Ui/SwapProgram.cs` | The Lab starting itself again, and a newer Lab program put in this one's place (see Update.cs) |
| `src/Ltl.App.Wpf/Ui/More.cs` | What helps when optimizing: is a gap real or noise, the fair A/B test (A and B again in turns), "Benchmark again", the check for busy background pr... |
| `src/Ltl.App.Wpf/Ui/Pad.cs` | A controller in Play: the D-pad or left stick moves between the library cards (the card under the ring is picked), Cross / A plays it, Options / St... |
| `src/Ltl.App.Wpf/Ui/PlayMore.cs` | Play, the launcher side: what other launchers show next to Play (DESIGN.md has the list) |
| `src/Ltl.App.Wpf/Ui/PlayBuild.cs` | What the Play page can do with one build beside playing it: its changelog, and what its own launcher offers (controls, the NVIDIA fix, zipped logs) |
| `src/Ltl.App.Wpf/Ui/PlayShaders.cs` | A build's shader cache on the Play page: its size, warming it up, clearing it; and the runtimes a build needs |
| `src/Ltl.App.Wpf/Ui/Versions.cs` | The question whether a new version takes over the shaders, and, once it works, whether the other one goes |
| `src/Ltl.App.Wpf/Ui/ShaderJobs.cs` | The line of shader jobs worked through, one build after another |
| `src/Ltl.App.Wpf/Behind.cs` | The Lab's windows stay behind the person's while an agent uses them (Windows) |
| `src/Ltl.App.Wpf/Ui/PlaySettings.cs` | Play mode's own settings for a build: what Play passes to the game, editable, kept in Data\PlaySettings\<build>.txt (KEY=value lines, on top of the... |
| `src/Ltl.App.Wpf/Ui/PlayCards.cs` | The settings a player changes, in cards on the Play page (see PlaySettings.cs; every other setting is under Advanced there) |
| `src/Ltl.App.Wpf/Ui/PlayControls.cs` | The controls of Play's settings (see PlaySettings.cs): a list, a row of choices, a switch, a number with - and +, a text box |
| `src/Ltl.App.Wpf/Ui/Polish.cs` | Toasts (bottom right, inside the window) and the small motions (DESIGN.md: 120 to 200 ms, eased, off when Windows turns animations off) |
| `src/Ltl.App.Wpf/Ui/Reading.cs` | What the window reads in the background: the results, made into the leaderboards for Series S and X and the newest tests, and the builds of the BUILD menu |
| `src/Ltl.App.Wpf/Ui/Rows.cs` |  |
| `src/Ltl.Core/LeftOut.cs` | What a run did not draw: effects and shaders left out by a setting, by the build itself or for the driver, and its draws a frame. Only what is known, never blame; a new build's wording goes in here, by shape |
| `src/Ltl.Core/SettingsInfo.cs` | What a setting is, for Play mode's Advanced list: a plain name, a one-line hint, a group, the kind of value and the values it takes |
| `src/Ltl.App.Wpf/Ui/Share.cs` | Share: a picture of a result (one setup, or A against B) to post anywhere: the fps and lows, where the frame time goes, this PC's parts, and the se... |
| `src/Ltl.App.Wpf/Ui/Slider.cs` | Compare pictures: A and B's picture of each part of the benchmark (`PartPictures.cs`; older runs: of the deck) on top of each other, with a divider to drag, zoomed and moved together: left of it is A, right of it is B. Or B with everything grey that is the same ("Show changes") |
| `src/Ltl.App.Wpf/Ui/PictureQuality.cs` | The window "Picture quality": the picture test's runs in that same slider, two builds to pick, and the start of a new run |
| `src/Ltl.App.Wpf/Ui/Videos.cs` | The videos of runs: a build's newest one in its picture's place, and the player's window for one or two. Out of sight while no run has a video |
| `src/Ltl.App.Wpf/Ui/SplitView.cs` | One picture, or two over each other with a line to drag; zoomed and moved together |
| `src/Ltl.Core/RunVideo.cs` | Which video belongs to a run: `video.txt` beside its run.json (`FILE=`, `START=`, `SECONDS=`, `ZONES=`) |
| `src/Ltl.Core/Film.cs` | Films a run (`VIDEO=1`): FFmpeg on the game's window while it is timed, the timed seconds cut out afterwards, the oldest videos deleted |
| `src/Ltl.Core/VideoPlayer.cs` | Plays one or two videos on one clock, the seconds of the test, so two stay in step |
| `src/Ltl.Platform.Windows/WindowsVideo.cs` | Reads an .mp4 with Windows' own decoder (Media Foundation), on the graphics card when it can |
| `src/Ltl.App.Wpf/Ui/WindowChecks.cs` | The self-checks of what the window makes from the results (part of --selftest): on a made-up history in folders of its own |

## When a game crashes

A game that closes by itself or freezes gets a crash record, `<run>-crash.txt` (`crash.txt` in the run's folder, and `crash_record` in `get_run`): what Windows' own event log says (the exception and the module it was in, a display driver reset, memory running out), a crash dump when one was written, the card's memory at the end and the game's last lines. After a crash in Play it also has the last two minutes, from the timeline. Its first lines name the likely cause. The signs are Windows' own, the same for every build; the build's log is quoted and only read as a last resort. The code is `Crash.cs`.

## Adding an analysis feature

Read `FEATURES.md` first: every analysis feature, the recording it reads, its json key and its code, and the pattern each one follows.
