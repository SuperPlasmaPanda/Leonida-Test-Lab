Leonida Test Lab
================

A launcher and benchmark for GTA VI VIctory builds. Keep every build you use in one place, switch
between them from the build menu, and play any of them with a single click. When you want numbers,
the benchmark runs each build on the same save and the same scene, times 20 seconds with Intel
PresentMon, and ranks the results on Series X and Series S leaderboards.

No game files are included. You need your own dump of the game.


Start
-----
Double-click "Leonida Test Lab.exe". It opens like any program, with no administrator prompt. The
first time, it asks for your game folder (the one with game_scarlett_master.exe in it). It is one
window: closing it stops the tests (a run that was going on is done again next time).

Administrator rights: only the frame timer gets them. When the first benchmark of a session
starts, Windows asks once; that lets Intel PresentMon read Windows' frame events (Windows allows
that to administrators only). The game runs as a normal program, as it does when you play. The one
exception is a run with "Tracy capture" ticked: the game is then started with administrator
rights, which Tracy needs to record thread switches and call stacks. Adding builds, Play, the
leaderboards and Compare never ask. Nothing on your PC is changed.

Nothing gets installed on your PC: everything the Test Lab needs it downloads into its own
folder, when it first needs it. Delete the folder and it is all gone.


The folder
----------
  Leonida Test Lab.exe starts it
  Settings.txt         your game folder and the Test Lab's settings (written for you)
  README.txt           this
  AGENTS.md            for AI agents: how to connect one and what it can do
  Data\                everything else:
    App\               what the Test Lab uses: Intel PresentMon (open source, MIT license, its
                       license file is beside it) and the pictures it recognises the
                       benchmark's spot by (App\Deck)
    Benchmark save\    the save every test starts from (the same for everyone)
    My save\           your own save for Play (made the first time you play)
    Results\           what the tests found (see "Results" below)
    Builds\            the builds you added (one folder each)
    Cache\             each build's shader cache and the save copy of the run going on
    Tools\             only when you choose to compile a build from source code: Rust and
                       Microsoft's C++ libraries (about 1.2 GB, downloaded once)


Results
-------
  Data\Results\Report.md      everything in one file: your PC's hardware and settings, how runs
                           are measured, every build and run with its numbers, and problems.
                           "Copy report" in the window copies it: paste it into a chat or an AI.
  Results\results.csv      one line per run with every number (for spreadsheets)
  Results\<build>\build.md     where the build came from (link and exact commit), how it starts
  Results\<build>\<run>\       one run:
      run.md, run.json         its facts and numbers (fps, 1% and 0.1% lows, frame times,
                               stutters, CPU and GPU busy time, what it was limited by, other
                               programs that used the CPU, your hardware at the time)
      frames.md                the frame times in detail: every PresentMon number with what it
                               means (median, 95%, 99%, worst), how the frame times spread,
                               a second-by-second table (fps, worst frame, CPU and graphics card
                               time, CPU use and clock, graphics card use, video memory, and on
                               NVIDIA cards power, temperature and clock), every stutter with
                               whether the CPU or the graphics card caused it
      frametimes.png           chart: frame time over the 30 s, and CPU against graphics card time
      pc-activity.png          chart: CPU and graphics card use (NVIDIA: power, temperature)
      frametimes.csv           every frame, every PresentMon column
      pc-activity.csv          the PC once a second (Windows' own counters)
      nvidia.csv               NVIDIA cards: power, temperature, clocks once a second
      screenshot-*.jpg         the game during the run
      game-log.txt             the game's own log
      game-warnings.txt        its warnings and errors, each once, most frequent first
      build-log.txt            the build's compile log
      analysis.md, .json       the full breakdown (see "Advanced mode and Analysis"), with
      analysis-*.png           its charts, thread-waits.csv, memory.csv, frame-parts.csv
  Results\Comparisons\     the full comparisons you made (Compare.md and compare.png each)
  Results\Internal\        the Test Lab's working files (no need to open)


Playing
-------
1. Pick a build in the BUILD menu at the top, and X or S for Series X or Series S.
2. Press "Play".

The build starts exactly as its own launcher starts it, with your controller and keyboard. You play
on your own save (My save, in the Test Lab's folder; it starts as a copy of the benchmark save, so
your progress never touches the benchmark). Nothing is timed. Queued benchmarks wait until you
close the game. Each session's log is kept in Data\Results\Internal\play, so a crash can be
looked up afterwards. The Test Lab will not restart itself while a game started with Play runs.

The BUILD menu lists every build added on this PC (the + next to it).


Adding a build
--------------
Press the + next to the BUILD menu, and paste a link to the build or pick its folder or its
victory.exe:
  - a release (https://github.com/someone/somefork/releases/latest or .../releases/tag/v1) or a
    direct .zip link, with a ready game in it;
  - a folder with a ready victory.exe, or the victory.exe itself.
The build is fetched and checked in the background (how its launcher starts the game is read
once), then shows in the BUILD menu.

Builds that come as source code (a GitHub page or branch, or a folder of code) need "Compile it
from source code" ticked. Compiling is never done unless you ask for it: what it needs is downloaded
into the Tools folder once (about 1.2 GB, nothing is installed) and the first build takes a few
minutes. A build is compiled once, and again only when its source code changes.
VIctory builds that are compiled also get Tracy timing markers in their source code. They cost
nothing in normal runs; a run with "Tracy capture" ticked builds its own copy with them switched on.


Testing a build
---------------
1. Pick the build in the BUILD menu, and press "Benchmark".
2. Pick Series X or Series S and the number of runs (1 by default, after a warm-up; 3 to decide
   between close results). Tick "Tracy capture" for a timeline (builds with Tracy markers). "Queue it".

The Test Lab then, by itself:
- compiles it only if you allowed that and its source code is new or was changed (see "Settings");
- runs the build exactly as its own launcher does: it starts the launcher once, reads the
  settings it gives the game, and uses those for every run;
- starts every run from the benchmark save;
- does a warm-up run first (shaders get made; not counted);
- runs a test once more when the game closes by itself before it was timed (a crash while loading
  often does not come back);
- presses Enter through the start screens itself, times 20 seconds with PresentMon, takes
  screenshots and closes the game.

You can use your PC while it tests (typing, browsing: things that don't load the CPU or graphics
card). Nothing on it is locked or held back: when the game's window opens, the window you were in
gets the focus back. Leave the controller alone while it tests: a run is done again if the player
was actually moved: while a run is timed, pictures of the game are checked against the views the
game shows when nobody plays. Heavy programs running at the same time lower the numbers.


Profiling with Tracy
--------------------
Any VIctory build with source code can be profiled (compiling must be on): tick "Tracy capture" in
the Benchmark window. The first Tracy run of a build compiles its Tracy copy, a few minutes. Each measured run then records a timeline with the Tracy profiler
(open source, BSD license; downloaded when you ask for it in Settings): CPU work and waits on
every thread of the translation layer, the graphics card's time per submission, fps and other
values over time. A summary is written next to the run (tracy.md and tables). In the Analysis window, "Open in the Tracy
profiler" opens the run's full timeline. Profiled runs are a little slower and are kept off
the leaderboards.


AI agents
---------
An AI agent (Claude, Codex, or any app that supports MCP) can drive the Test Lab: see the
builds, leaderboards and every run's numbers, queue benchmarks and Tracy profiles, wait for
them, compare results, read logs, and change a build's source to try again. AGENTS.md has
everything an agent needs. Claude Code, Cursor and VS Code find the Test Lab by themselves when
opened in its folder; for others, Settings > "Copy the AI setup". The Test Lab window must be
open while it works.


Reading the window
------------------
- Leaderboards (Series S and Series X): each setup's runs together, ranked by median fps. Under
  the fps: "±" is the noise (how much the setup's own runs differ, once it has two) and "low" is
  the 1% low (the slowest 1% of frames: stutter). The small tag is the number of runs. Each board
  has its own search box.
- Right-click a setup or a recent test: Analysis (advanced mode), benchmark it again (one more run with the same settings), add a note (what
  it changes; shown on the board, in Compare and on share pictures), archive it (hidden from the
  board, results kept), share a picture, open its results folder.
- Recent tests: the latest tests, newest first; runs of one setup made in a row are one line.
- The picture button opens the run's picture in the Test Lab's own viewer (wheel: zoom, drag: move).
- Compare: click a setup on a leaderboard (it becomes A), then another (B); click one again to
  take it out. Both pictures, charts of their frame times and fps second by second, their numbers
  side by side, and a verdict: whether B's gap to A is real or inside the noise.
    Fair A/B test     runs A and B again in turns (A, B, A, B, ...), so heat and background work
                      hit both the same. The surest way to decide on a change.
    Compare pictures  both pictures on top of each other with a divider to drag.
    Share picture     a result card to post (copied, and saved in Data\Results\Shared).
    Copy as text      the numbers as plain text for Discord or GitHub.
    Export            the full comparison in Data\Results\Comparisons\<A> vs <B>\, also copied.
- What differs: everything that is not the same between A and B, with a line on what each part
  means: the builds, the settings, every result 2% or more apart, how the frame times spread,
  and the game warnings only one of them shows.
- At the top: the BUILD menu and +, X / S, Play, Benchmark, Settings (the cog) and Results (open
  the folder, copy the report for a chat or an AI, open the report). The number beside the name
  is what the Test Lab keeps on the disk; the bin frees space.


Advanced mode and Analysis
--------------------------
Settings > Mode > "Advanced mode". Windows asks for administrator rights once (the extra data is
only shown to administrators). Simple mode stays exactly as it is.

The first time the Test Lab opens, it asks whether to turn advanced mode on and download its tools:
the Tracy profiler tools from Tracy's own GitHub release (open source, checked against its known
checksum), and Microsoft's C++ compiler and Windows SDK from Microsoft's own servers (about 1.2 GB).
Windows Performance Recorder (part of Windows) and nvidia-smi (part of NVIDIA's driver) need no
download; PresentMon comes with the Test Lab. Nothing is installed: it all goes into Data\Tools.

Settings > All tools lists every tool it uses or works beside, where each comes from and whether it
is on this PC. PIX on Windows and Windows Performance Analyzer are not open source: "Get it"
downloads PIX's newest installer straight from Microsoft's servers, checks its signature and
installs it (Windows asks for administrator rights); Windows Performance Analyzer comes from the
Microsoft Store. Only if you want them.

Tools can be used in every run: tick "Use in every run" in the Tools window or in Settings > Tools
in every run (after "Get it" installs one, you are asked). nvidia-smi is on by default; Tracy,
Windows Performance Recorder and PIX are off. Captures make runs slower, so runs with them go on a
leaderboard of their own, one per set of tools, picked with the switch on the leaderboard's header.

With it on, the Analysis button at the top (or right-click a setup or a recent test > Analysis)
opens a run's full breakdown. Pick the run and a category on the left:
  Summary            the result, how far the run got, what limited it
  Frames             frame times, how they spread, fps second by second, stutters
  CPU                use per core, each thread, and what threads waited for (a CPU, a lock, Windows)
  Memory and disk    the game's and the PC's memory through the run, paging, disk reads
  Graphics card      use, video memory, and on NVIDIA cards power, temperature and clocks
  Inside the frame   the parts of a frame the build itself reports
  Picture            the screenshots and the picture check
  Problems           why the run closed, the game's warnings grouped
  Tracy              the timeline's busiest zones (runs with a Tracy capture)
  Setup              the build, its settings, Windows' settings, loading times
Hover a chart to read the exact value at that point. Long tables show 12 rows with "Show all".
The same content is written next to the run: analysis.md, analysis.json and the chart pictures.

If a run says Windows was nearly out of memory: close browsers and other heavy programs, or give
Windows a bigger page file. Builds often close while loading for this reason.


Resizing the window's parts
---------------------------
Drag the bar between the Series S board, the Series X board and Recent tests to change their
widths, and the bar above the bottom panel to change its height. The sizes are remembered. The
bottom panel keeps one height whichever tab is open.


Settings (the cog)
------------------
- Mode: Simple or Advanced (see "Advanced mode and Analysis").
- Game folder.
- Benchmark: how many runs the Benchmark window starts with, and the warm-up run.
- Compiling: off unless you turn it on. On: source code is compiled when it is new or was changed.
- Advanced frame analysis (Tracy): downloads the extra files it needs (Microsoft's whole C++
  compiler and the Tracy tools) into the Tools folder. Only for Tracy captures.
  "Add Tracy markers to the VIctory builds it compiles" (on): turn it off to leave builds' source
  files as they are. A build that does not compile with the markers gets its files back and is
  compiled without them by itself.
- Playing: skip the intro videos.
- Timed seconds: 20 (the usual), 30, 60 or 90. Only compare runs timed the same length.
- Fair A/B test: how many rounds.
- Before a benchmark: a warning when other programs are busy (they spoil the numbers).
- When the tests are done: blink the taskbar button, play a sound.
- Check for updates: looks at github.com/SuperPlasmaPanda/Leonida-Test-Lab for a newer version.
- Copy the AI setup: for AI programs that do not find the Test Lab by themselves.


Numbers from different PCs are not comparable; compare builds on the same PC.
To stop: close the Test Lab window.
