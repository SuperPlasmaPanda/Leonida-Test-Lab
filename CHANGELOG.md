# Changes

## 1.2

New
- The first time it opens, the Test Lab asks whether to turn on Advanced mode and download its tools (Tracy from
  its GitHub release; Microsoft's C++ compiler and Windows SDK from Microsoft; nothing installed).
- Settings > All tools: every tool the Test Lab uses or works beside (PresentMon, Tracy, Microsoft's compiler, Windows
  Performance Recorder, nvidia-smi, Windows Performance Analyzer, PIX, NVIDIA Nsight Systems), where each comes from
  and whether it is on this PC. "Get it" downloads PIX and Nsight Systems straight from Microsoft's and NVIDIA's servers
  (the newest installer, found on their own download page), checks the signature, and installs it; Windows Performance
  Analyzer comes from the Microsoft Store through winget. Agents: `list_tools`, `get_tool`, `open_tool_page`.
- Tools in every run: Settings > Tools in every run and the Tools window's "Use in every run" (Settings.txt
  `ToolOn.<id>`; agents: `set_tool`, `list_tools` `on_in_runs`). After "Get it" installs a tool, a box asks whether
  to use it in every run. A queue file's own key wins (`TRACY=0`, `WPR=0`, `PIX=0`, `NSYS=0`, `NVSMI=0`); `TOOLS=0`
  keeps Settings out of a run (for speed tests). Each run records its tools in `<run>-tools.txt`, run.json and run.md.
- PIX timing captures of the timed seconds (`PIX=1`, `<run>.wpix`, pixtool attaches to the game) and NVIDIA Nsight
  Systems reports of the timed seconds (`NSYS=1`, `<run>.nsys-rep`, nsys starts the game); the Analysis window opens
  them, and WPR traces in Windows Performance Analyzer.
- A leaderboard per set of capture tools (Tracy, WPR, PIX, Nsight Systems): runs with captures are no longer left
  off, they go on their own board ("Series X · Tracy + PIX"), picked on the leaderboard's header. Compare, the fair
  A/B test, `compare` and `ab_summary` say so when two setups ran with different tools; Report.md has a table per set;
  `leaderboard` takes `tools`.
- Fair A/B tests for agents: `queue_ab` queues a change and its reference in turns; `ab_summary` puts the set in one
  table (fps, lows, stutters, RAM, VRAM, commit, the build's memory lines, the picture) with flags for runs not to trust.
- Deep runs: `DEEP=1` (Tracy with big heap blocks and GPU zones, the diagnostics build, nvidia-smi's every useful
  field ten times a second), or `TRACY_ALLOC=1` / `TRACY_GPU=1` alone. Finer Tracy sections on the submitting thread.
- `WPR=<profiles>`: a Windows Performance Recorder trace of a run (wpr.exe comes with Windows), with a CSV beside it.
- Presets (`Data\Presets\<name>.txt`): play a tested build with settings of its own.
- `PRELOAD=1`: the build's own shader and pipeline preload before the run; `PRELOAD_SETTINGS=1` passes the run's
  settings to it.
- Launcher releases (VIctoryLauncher) run with the player's own victory folder (warmed shaders, F1 settings);
  `HOME=user|lab` chooses.
- Queue files are checked when they come in; a file that cannot run as meant is set aside with the reason.

Changed
- While you play, queued tests wait; the Test Lab only ever closes games it started itself.
- Queue files are written as `.tmp` and renamed; a file that cannot be read is passed over and tried again later;
  a queued file is never deleted or written over; finished runs' names are never handed out again.
- One `--console` only (the test's own wins over its launcher's).

## 1.1

New
- Advanced mode (Settings): an Analysis window for every run with ten categories, hover charts,
  per-thread wait breakdown, memory through the run, and why the run closed. Also written as
  analysis.md / analysis.json. Agents read it with `get_analysis`.
- Run log per build, the stage each run reached, and loading times per stage.
- Memory is sampled during every run; a warning is logged when Windows is nearly out of it.
- Play sessions are logged (`get_play_log` for agents).
- Right-click menus on the leaderboards and on Recent tests, with Analysis first.
- Panels are resizable (columns and the bottom panel); sizes are remembered.
- Test keys: `ENTERFROM`, `RUN` for a build's own commands (for example a shader precompile).
- Every VIctory build compiled by the Test Lab gets Tracy timing markers, including named sections for the main
  work (submit, heap pass, translate, present, pipelines, waits). They cost nothing in normal runs; any such build
  can take a Tracy capture. The "Tracy capture" box on the + window is gone. Settings has a switch to turn the markers off; a build
  that does not compile with them gets its original files back and is compiled again without them.
- A game that closes by itself before it was timed (often a crash while loading) is run once more.

Changed
- Smaller top bars and Compare panel.
- Advanced mode no longer ticks "Tracy capture" by default: Tracy runs are slower and stay off the
  leaderboard, so they are a choice per run.
- The Analysis button opens the build or test clicked last; one Analysis window at a time.
- Tracy captures are opened from the Analysis window ("Open in the Tracy profiler"), not the Results menu.
- Runs that stayed on a start screen (a steady 30 fps, few draws) are not counted.
- Runs timed away from the benchmark spot stay off the leaderboards.
- CPU use is read from Windows' "% Processor Time" (the old counter could read 100% wrongly).
- A build's cache inside its own folder is moved to Data\Cache.

Fixed
- Launcher picking: helper scripts (download, build, install) are no longer taken for the launcher;
  a .cmd that only hands over to a .ps1 is read through.
- PowerShell launchers: options that are off by default are left out; settings are read again on
  every run.
- A wrapped PresentMon start time no longer breaks the charts.
- Restarting the Test Lab no longer closes a game started with Play.
- Lines that only search for a setting name are no longer read as setting it.
- Tracy builds pin tracy-client 0.19.0 / tracy-client-sys 0.30.1: a newer client speaks a protocol the bundled
  Tracy 0.14.1 tools cannot read, and the capture came out empty.
- Checkbox text in the + and Free up space windows wraps instead of running off the edge.
- The Compare panel's pictures shrink with the panel, so the build names under them are never cut off.
- An older run's leftover loading line is replaced by its real result in the Analysis window.
- The deck pictures in the repository now match the ones the release uses.
- Analysis on a setup whose runs are older than the Analysis window says so, instead of "benchmark it first".

## 1.0

First release.
