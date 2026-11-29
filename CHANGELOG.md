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
  can take a Tracy capture. The "Tracy capture" box on the + window is gone.

Changed
- Smaller top bars and Compare panel.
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

## 1.0

First release.
