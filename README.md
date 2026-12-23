<h1 align="center"><img src="docs/img/banner.png" width="640" alt="Leonida Test Lab"></h1>

<p align="center">Benchmark, analyse, compare and launch GTA VI builds on Windows and Linux: VIctory, its forks and native Linux builds.</p>

<p align="center"><img src="docs/img/main.png" width="760" alt="The Play page: one card per build"></p>

<p align="center">
  <a href="https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases/tag/v3.0.3"><b>Download 3.0.3</b></a> ·
  <a href="#new-in-30">New in 3.0</a> ·
  <a href="#first-benchmark">First benchmark</a> ·
  <a href="#play">Play</a> ·
  <a href="#comparing-builds">Comparing builds</a> ·
  <a href="#community-board">Community board</a> ·
  <a href="#analysis">Analysis</a> ·
  <a href="#troubleshooting">Troubleshooting</a> ·
  <a href="#ai-agents">AI agents</a> ·
  <a href="CHANGELOG.md">Every change</a>
</p>

Everybody measures fps a different way: a different save, a different spot, an overlay counter read
off the screen. The Test Lab runs every build from the same save, at the same spot or along the same
camera flight, and times every frame. Then it tells you why one build is faster: where each frame's
time goes, what the CPU and the graphics card were doing, and what made it stutter.

It is also a launcher: every build you add is a card on the Play page, and Play starts it with your
own save, your settings and your controller.

## New in 3.0

- **Linux.** The Test Lab now runs on Linux as its own program, with the same window, tests, overlay
  and analysis as on Windows. One codebase, two downloads. It runs native Linux builds (no Proton).
- **Community board.** Share fair, uncapped runs if you want to, and see how builds run on other
  people's cards on the [results website][board].
- **Performance overlay.** A small strip or a full panel over the game, in Play and in tests: fps,
  frame times, CPU and card lines, video memory, and what caused a stutter. One key switches it.
- **Leaderboard rows that open.** One row per setup shows the average of every run in it, and opens
  to each run.
- **Picture shape.** 16:9, 4:3 or wider in Play, for builds that can draw it.
- **Windows or Linux** is marked on every run. The two never share a leaderboard.
- **A stricter settings check.** It now knows frame caps, frame generation, XeSS and FSR, and a run
  with no cap is called Uncapped everywhere.
- **Intel Arc cards** get power, clocks, temperature and why the card held back, as NVIDIA and AMD
  cards do. (Built without an Intel card; it still needs a first run on one.)
- **The disk is never filled.** No warm-up or run starts with less than 5 GB free.
- **PIX is gone.** Under PIX a build compiled all its shaders again, which took hours. Where the
  card's time goes now comes from the builds' own pass timer.

<details>
<summary><b>Also new since 2.0</b></summary>
<br>

- **Camera flight** (2.0.7): a second test beside the deck spin, with its own leaderboard.
- **A new Play page** (2.0.8): build cards with pictures and tags, settings in cards, Warm up with a
  progress bar.
- **Bug button and bug reports** (2.0.8): send a bug or a request from the title bar. Automatic
  reports are off unless you say yes.
- **Settings check** (2.0.8): after every run and Play session, what the game really used against
  what it was asked for.
- **AMD cards** (2.0.5): power, clocks, temperature, and the card the game really draws on when a PC
  has two.
- **Updates from inside the Test Lab** (2.0.2), with the patch notes shown after.
- **Builds from GTA Hub and Codeberg** (2.0.6), beside GitHub.

</details>

Every change is in the [changelog](CHANGELOG.md).

## What it runs

- **Windows:** VIctory and its forks, as ready releases, folders or source code, from GitHub, GTA Hub
  or Codeberg.
- **Linux:** native Linux builds, such as nativ64, through their build pack.
- Other ways of running the game can be added as a [build pack](#other-kinds-of-build).

## Download

Get the file for your system from the [3.0.3 release page](https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases/tag/v3.0.3).

**Windows 10 or 11**

1. Download `Leonida-Test-Lab-3.0.3.zip`.
2. Unpack it anywhere and open `Leonida Test Lab.exe`. Nothing gets installed.
3. The first start asks where your game is (your own dump; no game files are in here).

**Linux (64-bit)**

1. Download `leonida-test-lab-3.0.3-linux-x64.tar.gz`.
2. Unpack it anywhere and start `leonida-test-lab`. It is one file with everything inside.
3. The first start asks where your game is.

**Updating from 2.0.x (Windows):** press **Update** in the title bar once. The Test Lab first becomes
2.0.13, then goes on to 3.0 by itself, so it restarts twice. Your builds, results and settings carry
over. If the second part fails, 2.0.13 keeps working: press **Update** again to go on to 3.0.

Or do it by hand: close the Test Lab and unzip 3.0 over the old folder. Your settings, builds and
results stay.

## First benchmark

Add a build with **Add build** (a release link, a folder or the build's program), press **Benchmark**,
and go do something else.

1. **Warm-up.** The first start of a build makes its shaders. It takes a while, once, and is not counted.
   A build that ships its own shader preparation gets that used.
2. **Loading.** The game loads the benchmark save; the Test Lab presses through the start screens.
3. **Timing.** Every frame is timed, by Intel's PresentMon on Windows and by the Test Lab's own frame
   timer on Linux.
4. **Result.** The median fps and the 1% low go on the leaderboard, with every frame time, charts,
   screenshots and the game's log in a folder.

There are two tests, picked in **Run a test**. They never share a leaderboard.

| Test | What happens |
|---|---|
| **Deck spin** | On the deck of Jason's house the camera turns by itself. It is timed for 20 seconds; Settings can make that 44 (two full turns), 60 or 90. |
| **Camera flight** | The camera flies a fixed route (Virage downtown, 60 seconds, comes with the Test Lab), with the same clock and weather every time. |

<p align="center"><img src="docs/img/run-a-test.png" width="480" alt="Run a test: Deck spin or Camera flight"></p>

Leave the game's window alone while it runs: a click or a key there moves the view, and the run is done again.

A run that is no real result is never ranked or compared, and says why: the camera stood still, the
picture was drawn at another size than asked, another window covered the game, or frame generation
was on.

<p align="center"><img src="docs/img/benchmark.png" width="760" alt="The Benchmark page: a leaderboard row opened to its runs"></p>

Each row on the leaderboard is one setup and shows the average of every run in it. Click the number
of runs, or the arrow, to open the row to each run. A small Windows or Linux mark shows where a run
was made. Each setup also shows how much its own runs differ: if two builds are 0.4 fps apart and
the runs wobble by 0.8, it says there is no real difference.

## Play

Every build is a card: its picture, its rank, tags (RR, DualSense, New, Stutters, Needs warm-up,
Update available), how it changed against its previous version, and when you last played it.

- **Play** starts the game with your own save. Tests never touch that save.
- **Warm up** makes the build's shaders ahead of time, with a bar that shows the step it is on. It
  runs only when you press it, and goes on from where it stopped.
- **Play settings** come in cards: Display, Picture (ray tracing extras, Ray Reconstruction, upscaler
  presets, frame generation, HDR, picture shape), Overlay and effects, and Controller for builds with
  DualSense settings. Motion blur starts off.
- **Performance overlay.** It starts off. One key (~ unless you change it in Settings) switches
  between a small strip, the full panel and off.

<p align="center"><img src="docs/img/play-settings.png" width="760" alt="Play settings: Display, Picture, Overlay and effects"></p>

<p align="center"><img src="docs/img/overlay.jpg" width="760" alt="The performance overlay over the game"></p>

## Comparing builds

<table>
  <tr>
    <td width="64%"><img src="docs/img/compare-pictures.jpg" alt="Two builds' pictures with a divider to drag"></td>
    <td width="36%"><img src="docs/img/head-to-head.png" alt="Head to head: every number of A against B"></td>
  </tr>
  <tr>
    <td><b>Compare pictures.</b> A faster build that renders wrong is not better. Drag the divider.</td>
    <td><b>Head to head.</b> Every number of A against B, and whether the gap is real.</td>
  </tr>
</table>

- **Fair A/B test** runs two builds in turns (A, B, A, B), so heat and background work hit both the same.
- **What differs** lists everything that is not the same between two setups: build, settings, every
  result that moved by 2% or more, and warnings only one of them prints.
- Runs that measured different work (another route, timing or capture tools) are called
  "not comparable" instead of getting a winner.
- **Share** makes a card of the result, ready to paste into a chat:

<p align="center"><img src="docs/img/share-pair.jpg" width="640" alt="A share card: two builds compared"></p>

## Community board

How does a build run on a card like yours? The [results website][board] shows results from everyone
who chose to share: find your PC, a leaderboard by card and processor, every build, and a compare
page. **Community results** on the Benchmark page opens it.

<p align="center"><img src="docs/img/website.png" width="760" alt="The results website"></p>

- **It is off unless you turn it on:** Settings > **Share my benchmark results**. Then tick
  **Community test** in Run a test.
- A Community test runs with no frame cap and V-sync off, so the number shows what the PC can do.
- Only fair runs are taken: every setting has to have applied, and a run held back by a cap, with
  frame generation on, or timed for under 20 seconds is refused.
- What is sent: the build, the numbers and your PC's parts (graphics card, processor, RAM, driver,
  system version). No name, no account, no folders, saves or pictures.
- Rows are one build on one card and processor, with the average of every run in it. A row opens to
  each run. Windows and Linux results are kept on boards of their own.

## Analysis

Turn on Advanced mode (the first start asks; it downloads nothing) and every run gets a full breakdown:
Summary, Frames, CPU, Memory and disk, Graphics card, Inside the frame, Picture, Problems and Setup.
Hover any chart for the exact value.

<p align="center"><img src="docs/img/analysis.png" width="760" alt="The Analysis window"></p>

It shows what every thread of the game was doing ten times a second, memory through the whole run
(with a warning when the PC was close to running out), where the card's time went pass by pass, what
each stutter was spent on, and how far the run got and why it closed. The same breakdown is saved
next to the run as `analysis.md` and `analysis.json`.

<details>
<summary><b>Tools and settings</b></summary>
<br>

**Windows.** PresentMon comes with the Test Lab. Windows Performance Recorder (part of Windows) and
the card maker's own readings (part of the driver) are already on the PC.
[Windows Performance Analyzer](https://apps.microsoft.com/detail/9n0w1b2bxgnz) is optional: "Get it"
installs it from the Microsoft Store.

**Linux.** Nothing to install. The Test Lab carries its own frame timer, overlay and recorder, and
reads the card through the driver. A recording opens in Firefox' profiler in the browser; the page
reads the file from your PC and sends it nowhere.

Runs recorded with WPR (or AMD's Radeon GPU Profiler) are slower, so they go on a leaderboard of
their own and are never compared with plain runs.

<p align="center">
  <img src="docs/img/first-run.png" width="360" alt="The first-start question: bug reports and anonymous stats">
  <img src="docs/img/tools.png" width="460" alt="The Tools window">
</p>
<p align="center"><img src="docs/img/bug-form.png" width="420" alt="The bug form"></p>
<p align="center"><img src="docs/img/settings.png" width="640" alt="Settings"></p>

</details>

<details>
<summary><b>For people working on builds</b></summary>
<br>

- **Fair A/B sets** (`queue_ab`, `ab_summary`): a change against its reference in turns, one table of
  fps, lows, memory and the picture, and flags for anything that makes a run untrustworthy.
- **Card times** (`CARDTIMES=1`): where the card's time goes, pass by pass, from the build's own timer.
- **Deep runs** (`DEEP=1`): the diagnostics build and card readings ten times a second.
  `WPR=<profiles>` adds a Windows Performance Recorder trace, `AFTER=1` a recording after the timed
  seconds (slowest code by name, busiest locks, who took the CPU, files read).
- **Between builds:** why A is slower than B, which update changed what, a ranked list of parts
  another build does faster, RAM side by side.
- **Benchmark presets** and **Play presets**: a tested setup saved under a name.
- Notes on a setup, a run log per build, a log of each Play session, search and archive on the
  leaderboards, and a warning when something heavy runs in the background.

The map of every analysis feature is [FEATURES.md](FEATURES.md).

</details>

## Requirements

- Windows 10 or 11 (64-bit), or 64-bit Linux. Nothing else to install.
- Your own copy of the game's Xbox Series files.
- Any graphics card. NVIDIA, AMD and Intel cards also get power, clocks and temperature in every run.
- Disk space on the drive the Test Lab is on: about 1.5 GB per build, 5 GB or more of shader
  cache per build, and up to 10 GB for recordings. The Test Lab keeps 15 GB of that drive free,
  deletes its oldest recordings first, and never starts a warm-up or a run with less than 5 GB free.

## Things worth knowing

- **Nothing leaves your PC unless you say so.** No account. Three things can be sent, and all three
  are off until you turn them on: automatic bug reports, anonymous stats (which builds crash on which
  cards, how long warm-ups take), and your benchmark results for the community board. The first start
  asks once about the reports and the stats, with an example of each, and Settings changes all three
  any time. Bug reports are public, on this page's Issues; one about a crash also holds the game's
  settings and the last 60 lines of its log. None of them carries your name, your PC's name, folders, saves or pictures. Apart from
  that the Test Lab only goes online to add or update a build or a build pack, compile one, get a tool
  or check for its own update, and it says where from.
- **One permission prompt (Windows).** The first benchmark of a session asks once, for a small helper
  that runs PresentMon (Windows only lets administrators read frame events). The game itself always
  runs as a normal program. Adding builds, Play and Compare never ask.
- **Everything stays in `Data`** next to the program. No services or system settings are changed.
- **Compiling is optional.** A ready build is never compiled. For a build that comes as source code,
  tick "Compile it from source code" when you add it: Rust and its build tools (about 1.2 GB on
  Windows) are downloaded once into `Data\Tools`.
- **Your game comes first.** While you play, queued tests wait, and the Test Lab only closes games it
  started itself.
- **Compare your own numbers on the same PC**, and close your browser first. For other PCs there is
  the community board.

## Troubleshooting

- **The first start of a build takes very long.** It is building its shaders, which can take from a few
  minutes to hours, once per build. That is what Warm up is for; it is not counted, and it is never
  cut off while shaders are still being made.
- **A run says "not counted".** It never reached the test's spot (stuck on a start screen or menu), the
  game closed before it was timed, or it was no real result (see First benchmark). A game that closes
  by itself is run once more on its own. The run's folder says how far it got and why it ended.
- **A run says "Not at standard settings".** The settings check found that the game used something
  else than it was asked for. The run's page lists which setting.
- **The game closed with "device removed".** The graphics card's driver dropped the game, most often
  because its video memory ran out. The run's crash record says which. Lower the build's settings or
  resolution, or close other programs that use the card.
- **A build will not start or compile.** The run's folder has the game's log and the build log, and
  Analysis > Problems lists the errors it found.
- **Found a bug in the Test Lab?** Press the bug button in the title bar.

## Known issues

- It has been run on one PC (Ryzen 5 5600X3D, RTX 5070 Ti), on Windows 11 and on Pop!_OS (COSMIC)
  with NVIDIA's driver. AMD and Intel readings on Linux, and Intel readings on Windows, have not
  been tried on a real card yet.
- On Linux the overlay's key works on COSMIC, KDE and GNOME. Other desktops may not pass the key on.
- If the benchmark spot is not recognised on your setup, timing starts once the game is in its world
  with nothing being compiled; please send a bug report with a screenshot if a run looks wrong.

## AI agents

The Test Lab is also an MCP server, so an AI agent can read every number of every run, queue
benchmarks and A/B tests, wait for them and see what differs: a "change the code, test, read, repeat" loop.

**1. Connect it.** Claude Code, Cursor and VS Code find it on their own when opened in the Test Lab's
folder. Anywhere else, Settings > **Copy the AI setup** puts the right lines for your folder on the
clipboard. For Claude Code on Windows:

```
claude mcp add leonida-test-lab -- "C:\Games\Leonida Test Lab\Leonida Test Lab.exe" agent mcp
```

On Linux:

```
claude mcp add leonida-test-lab -- ~/leonida-test-lab/leonida-test-lab agent mcp
```

<details>
<summary>Claude Desktop, Cursor and other MCP clients</summary>

```json
{
  "mcpServers": {
    "leonida-test-lab": {
      "command": "C:\\Games\\Leonida Test Lab\\Leonida Test Lab.exe",
      "args": ["agent", "mcp"]
    }
  }
}
```

</details>

**2. Give it a first task.** For example:

```
Use the Leonida Test Lab. Read lab_guide first. Then benchmark my newest build three times against
the best build on the leaderboard, and tell me which is faster, whether the gap is real, and why.
```

Everything an agent can do is in [AGENTS.md](AGENTS.md).

<a name="other-kinds-of-build"></a>
<details>
<summary><b>Other kinds of build</b></summary>
<br>

VIctory and its forks are built in. Other ways of running the game are added as a **build pack**: a
small text file in [`packs/`](packs) that says how to recognise, build and start it. When you add one
of those builds the Test Lab says what it will download and from where, and waits for a yes. Packs
are not inside the download: only the one you agreed to is fetched. After that it gets its newer
copy from GitHub by itself; a pack you edited yourself is never replaced.

| Pack | System | Runs |
|---|---|---|
| nativ64, Sabre | Linux | Xbox Series files, natively |
| XCL, AnyXboxX, Kelvaroq | Windows | Xbox Series files, with their own program or engine |
| ScarlettPort, Vilocity | Windows | Xbox Series files; VIctory forks with renamed settings |
| Kyty, AnyPS5 / AnyKyty | Windows | An unpacked PS5 copy (not tested with a real one yet) |

Of these, only nativ64 has been benchmarked here so far.

</details>

<details>
<summary><b>Building from source</b></summary>
<br>

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

| System | Command | What it builds |
|---|---|---|
| Windows | `build.cmd` | `src\bin\Lab\Leonida Test Lab.exe` |
| Linux | `./build-linux.sh` | `src/bin/leonida-test-lab-<version>-linux-x64.tar.gz` |

Self test (the exit code is the number of failures; details in `Data\Results\Internal\selftest.txt`):

    "src\bin\Lab\Leonida Test Lab.exe" --selftest

The code is one core shared by both systems (`src/Ltl.Core`), a layer per system
(`src/Ltl.Platform.Windows`, `src/Ltl.Platform.Linux`), and the two windows (`src/Ltl.App.Wpf` for
Windows, `src/Ltl.App.Avalonia` for Linux). `src/Ltl.Cli` is the Linux command line. What differs
between the two systems is listed in [docs/linux-parity.md](docs/linux-parity.md).

The user guide is [docs/USER-GUIDE.txt](docs/USER-GUIDE.txt).

</details>

## Thanks and license

To the people behind VIctory, its forks and the native Linux builds, whose work this was made to
test; to Intel for [PresentMon](https://github.com/GameTechDev/PresentMon) (MIT), which times every
run on Windows; to letilav0 for VISE's core (MIT), which the camera flight uses; and to Microsoft for
the open Selawik font and Fluent icons the window is drawn with.

GPL-3.0-or-later. Copyright (C) 2026 WaffleFrisbee. See [LICENSE](LICENSE). If you release a changed
version, release its source code under the same license. Version 1.0 was released under the MIT
license and stays available under it.

The Leonida Test Lab is a fan-made tool. It is not affiliated with or endorsed by Rockstar Games or
Take-Two Interactive. It contains no game files: you need your own legally owned copy of the game.

[board]: https://leonidatestlab.online
