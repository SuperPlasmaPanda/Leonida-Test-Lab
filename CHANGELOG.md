# Changes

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
