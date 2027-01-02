<h1 align="center"><img src="docs/img/banner.png" width="640" alt="Leonida Test Lab"></h1>

<p align="center">Benchmark, analyse, compare and launch GTA VI builds on Windows and Linux: VIctory, its forks and native Linux builds.</p>

<p align="center"><img src="docs/img/main.png" width="760" alt="The Play page: one card per build"></p>

<p align="center">
  <a href="https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases/tag/v4.1.0"><b>Download 4.1.0</b></a> ·
  <a href="docs/USER-GUIDE.md"><b>How to use it</b></a> ·
  <a href="#new-in-41">New in 4.1</a> ·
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
camera flight, with the same traffic and weather, and times every frame. Then it tells you why one build is faster: where each frame's
time goes, what the CPU and the graphics card were doing, and what made it stutter.

It is also a launcher: every build you add is a card on the Play page, and Play starts it with your
own save, your settings and your controller.

## New in 4.1

- **Save backups.** The Test Lab copies your save before a game starts and after it closes. **Saves** on
  the Play page goes back to one of the last copies.
- **A page for each build:** the fps of every version you tested, its fps through the benchmark with a picture of each
  part, and its film if you made one.
- **Films of a test.** **Film one more run** films the game once more after the counted runs. Click a stutter in a
  graph and the film plays from a second before it. **Make a video** in Compare puts two builds side by side. (Windows)
- **Picture quality:** 4K pictures of the same spots in every build, laid over each other with a line to drag.
- **CNF works** in the Test Lab: it gets through its start screens by itself and runs every test.
- **The same cars and people in every build** the Test Lab supports, also in the Linux builds.
- **Shaders are used again.** Add another version of a build and the Test Lab offers to copy the shaders you have, so only
  the missing ones have to be made.
- **CPU total:** the CPU work of one frame, added up over all threads of the game. **Game update:** how long the game's
  own update of a frame takes.
- **Fairer places.** The leaderboards rank a build only against builds with the same resolution, upscaler mode and
  Ray Reconstruction setting.
- **An update can be taken back,** also when the new version doesn't open.
- **Clean up space** shows what each build takes on your disk, and you pick what goes.
- **It checks itself.** If a build ignored a setting or sat at an fps limit nobody chose, the Test Lab tells you.

<details>
<summary><b>New in 4.0</b></summary>
<br>

- **One benchmark.** One button runs five parts after each other: the camera flight, the same street
  at night, the deck spin, a road and the coast, in one start of the game. You get one result, the average of the five.
- **One leaderboard.** A short list of your builds, and beside it the one you pick: its fps through the five parts and each
  of its runs. **Show older versions** puts a build's older versions there too.
- **The same test every time.** Cars, people, traffic lights, wind, clouds, time, weather and the
  camera are now the same in every run, and motion blur is off.
  Before, two runs of one build could differ because the streets did. Now the test
  uses the same cars and people in every build.
- **A broken test doesn't count.** When cars or people of the test are missing, people stand stiff, or the wheels of its cars stand still,
  the run isn't counted, and you see why.
- **An easier start.** Pick a build, press one button, and see what it reached and how other builds
  did on the same graphics card. The rest of the Benchmark page shows up as you test more.
- **You see how far compiling is:** every step, its count, the time left in it and the disk space.
- **New builds show by themselves,** about 20 seconds after you copy one into the Builds folder.
- **Builds you can put back.** Builds disappear from the internet. The Test Lab now keeps the file each
  new build came as, on your PC only, so you can put it back later. It takes 20 GB at most, and
  Settings turns it off.
- **Builds made with Hustler** work like any other: add one, play it, test it. (Windows)
- **Fairer verdicts.** An A/B test runs A, B, B, A, needs 3 runs of each, and judges the slowest
  moments as well as the fps.
- **Settings of all builds** on the Play page: every build's common settings side by side, and one
  pick for all of them.
- **Bug reports that say more.** If you turned them on, a crash report also says how far the game got, what happened in its last
  30 seconds and what changed since the build last worked. You are asked before the new parts are sent.
- **It opens faster** when you have many results, and it keeps everything in its own folder.

Your earlier results stay on your PC, but they aren't on the leaderboard any more. It was another test:
the streets were busier then and motion blur was mostly on, so they can't be compared with new ones.

</details>

<details>
<summary><b>New in 3.0</b></summary>
<br>

- **Linux.** The Test Lab now runs on Linux as its own program, with the same window, tests, overlay
  and analysis as on Windows. One codebase, two downloads. It runs native Linux builds (no Proton).
- **Community board.** Share fair, uncapped runs if you want to, and see how builds run on other
  people's cards on the [results website][board].
- **Performance overlay.** A small strip or a full panel over the game, in Play and in tests: fps,
  frame times, CPU and card lines, video memory, and what caused a stutter. One key switches it.
- **Leaderboard rows that open.** One row per setup shows the average of every run in it, and opens
  to each run.
- **Picture shape.** 16:9, 4:3 or wider in Play, for builds that can draw it.
- **Windows or Linux** is marked on every run. The benchmark's leaderboard shows both together; a build
  tested on both has a line for each system, and the two are never averaged.
- **A stricter settings check.** It now knows frame caps, frame generation, XeSS and FSR, and a run
  with no cap is called Uncapped everywhere.
- **Intel Arc cards** get power, clocks, temperature and why the card held back, as NVIDIA and AMD
  cards do. (Built without an Intel card; it still needs a first run on one.)
- **The disk is never filled.** No warm-up or run starts with less than 5 GB free.
- **PIX is gone.** Under PIX a build compiled all its shaders again, which took hours. Where the
  card's time goes now comes from the builds' own pass timer.

</details>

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

- **Windows:** VIctory and its forks, and builds made with Hustler, as ready releases, folders or source code, from GitHub, GTA Hub,
  Codeberg or a build's own site of that kind.
- **Linux:** native Linux builds, such as nativ64, through their build pack.
- Other ways of running the game can be added as a [build pack](#other-kinds-of-build).

## Download

Get the file for your system from the [4.1.0 release page](https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases/tag/v4.1.0).

**Windows 10 or 11**

1. Download `Leonida-Test-Lab-4.1.0.zip`.
2. Unpack it anywhere and open `Leonida Test Lab.exe`. Nothing gets installed.
3. The first start asks where your game is (your own dump; no game files are in here).

**Linux (64-bit)**

1. Download `leonida-test-lab-4.1.0-linux-x64.tar.gz`.
2. Unpack it anywhere and start `leonida-test-lab`. It is one file with everything inside.
3. The first start asks where your game is.

**Updating from 2.0.13 or newer:** press **Update** in the title bar. Your builds, results and settings carry over.

**Updating from an older version (Windows):** its Update button can't install this one. Close the Test Lab and unzip
the new version over the old folder. Your settings, builds and results stay.

Don't open the same folder with 3.1 or older after that: old and new results would get mixed.

## First benchmark

The first start asks for your game folder and checks the PC. Then add a build (a release link, or a
folder of its own), pick it and press **Test**. Go do something else: the rest happens by itself.

<p align="center"><img src="docs/img/start-pick.png" width="760" alt="Which build do you want to test? One card per build, and one button"></p>

1. **Warm-up.** The first start of a build makes its shaders. That takes minutes to hours, once, and is not counted.
   A build that ships its own shader preparation gets that used. You see each step and the time left in it.
2. **Loading.** The game loads the benchmark save; the Test Lab presses through the start screens.
3. **Timing.** The test has five parts after each other: a city street by day, the same street at night, the deck of
   Jason's house, a road and the coast. Every frame is timed, by Intel's PresentMon on Windows and by the Test Lab's own frame
   timer on Linux.
4. **Result.** Your fps, the slowest moments, pictures of the run, the fps over time and in each part, what limited it, and how other builds did on the same graphics card. Every
   frame time, charts, screenshots and the game's log are kept in a folder.

<p align="center"><img src="docs/img/start-compiling.png" width="760" alt="A build making its shaders: three steps, the time left and the disk space"></p>

<p align="center"><img src="docs/img/start-result.png" width="760" alt="The first result: fps, the slowest moments, other builds on the same graphics card, the fps over time, and what the run used"></p>

If something goes wrong, you see the likely reason and a **Try again** button. The leaderboard comes
after your first result, and Fair A/B tests, more columns and the results website after two builds.
Settings > General > **Benchmark page: Full** shows it all at once.

(The builds and numbers in the pictures of the first test, the leaderboard and the results website are made up.)

After that, **Run a test** has every option. It is always the same test, the **Benchmark**: about 5 minutes a run, in one
start of the game. The result is the average of the five parts, each counting the same, and each part's own fps and 1% low
are shown below it. Everything in the scene is the same in every run.

A build that can't run the whole Benchmark is timed on the deck alone, and the window says so. Such a result is never ranked
with the others.

<p align="center"><img src="docs/img/run-a-test.png" width="480" alt="Benchmark a build: the build, the number of runs and the Community test tick"></p>

Leave the game's window alone while it runs: a click or a key there moves the view, and the run is done again.

A run that is no real result is never ranked or compared, and says why: the camera stood still, the
picture was drawn at another size than asked, another window covered the game, or frame generation
was on.

<p align="center"><img src="docs/img/start-two-builds.png" width="760" alt="The leaderboard after two builds, each with its result"></p>

Each row on the leaderboard is one build and shows the average of every run in it. Click it to see its fps through the five
parts and its runs. In advanced mode the leaderboard is a wide table, and the arrow opens a row. A small Windows or Linux mark shows where a run
was made. Each setup also shows how much its own runs differ: if two builds are 0.4 fps apart and
the runs wobble by 0.8, it says there is no real difference.

## Play

Every build is a card: its picture, its rank, tags (RR, DualSense, New, Stutters, Needs
warm-up), how it changed against its previous version, and when you last played it.
A build copied into the Builds folder shows up by itself after about 20 seconds.

- **Play** starts the game with your own save. Tests never touch that save.
- **Warm up** makes the build's shaders ahead of time, with a bar that shows the step it is on. It
  runs only when you press it, and goes on from where it stopped.
- **Play settings** come in cards: Display, Picture (ray tracing extras, Ray Reconstruction, upscaler
  presets, frame generation, HDR, picture shape), Overlay and effects, and Controller for builds with
  DualSense settings. Motion blur starts off. **Settings of all builds** shows them side by side.
- **Performance overlay.** It starts off. One key (~ unless you change it in Settings) switches
  between a small strip, the full panel and off.

<p align="center"><img src="docs/img/play-settings.png" width="480" alt="Play settings: Display and Picture"></p>

<p align="center"><img src="docs/img/overlay.jpg" width="760" alt="The performance overlay over the game"></p>

## Comparing builds

- **Pictures.** A faster build that renders wrong is not better. Put two builds' pictures over each
  other and drag the divider.
- **Head to head.** Every number of A against B, and whether the gap is real.
- **Fair A/B test** runs two builds in turns (A, B, B, A), so heat and background work hit both the same.
- Runs that measured different work (another route, timing or capture tools) are called
  "not comparable" instead of getting a winner.
- **Share** makes a card of the result, ready to paste into a chat.

## Community board

How does a build run on a card like yours? The [results website][board] shows results from everyone
who chose to share: find your PC, a leaderboard by card and processor, every build, and a compare
page. **Results website** opens it: on the Benchmark page, on a first test's result, and in the **⋯** menu.

<p align="center"><img src="docs/img/website.png" width="760" alt="The results website"></p>

- **You are asked first.** **Community test** is ticked for new tests. After your first one the Test Lab
  asks if it may share them, and nothing goes out by itself before you say yes. Untick it to keep a test to
  yourself, or change your answer in Settings > **Share my benchmark results**.
- A Community test leaves the Lab's card timer out, so Analysis has no graphics card times or stutter
  causes for it. Untick it when you want those.
- A Community test runs with no frame cap and V-sync off, so the number shows what the PC can do.
- Only fair runs are taken: every setting has to have applied, and a run held back by a cap, with
  frame generation on, or timed for under 20 seconds is refused.
- What is sent: the build, the numbers and your PC's parts (graphics card, processor, RAM, driver,
  system version), its settings and a random number for this Test Lab. No name, no account, no folders, saves or pictures.
- Rows are one build on one card and processor, with the average of every run in it. A row opens to
  each run. Windows and Linux results are never averaged together. The website shows one system at a time.

## Analysis

Set Settings > General > **Benchmark page** to Advanced (it downloads nothing) and every run gets a full breakdown:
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
  <img src="docs/img/first-run.png" width="360" alt="The question about bug reports and anonymous stats">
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
  cache per build, up to 10 GB for recordings, and up to 20 GB for the downloads it keeps. A recording is only made while 15 GB of
  that drive stay free (the oldest go first), a download only kept while 10 GB do, and no warm-up or run starts with less than 5 GB free.

## Things worth knowing

- **Nothing leaves your PC unless you say so.** No account. Three things can be sent, and none
  is before you say yes: automatic bug reports, anonymous stats (which builds crash on which
  cards, how long warm-ups take), and your benchmark results for the community board. The Test Lab
  asks once about the reports and the stats, the first time something goes wrong, and once about your
  results, after your first Community test. Each question shows an example of what is sent, and Settings changes all three any time. Bug reports are public, on this page's Issues; one about a crash also holds the game's
  settings, the last 60 lines of its log and its first errors, how far it got, its last 30 seconds (memory, card, fps), what
  changed since the build last worked, your free space and kind of drive, and which known overlays are open. None of them carries your name, your PC's name, folders, saves or pictures. Apart from
  that the Test Lab only goes online to add or update a build or a build pack, read its small file of fixes for single builds when it opens (Settings turns this off),
  compile one, get a tool,
  check for its own update, show the community board, look whether a bug you reported is fixed, and fetch the list of names for
  the graphics card's work once a day.
- **One permission prompt (Windows).** The first benchmark of a session asks once, for a small helper
  that runs PresentMon (Windows only lets administrators read frame events). The game itself always
  runs as a normal program. Adding builds, Play and Compare never ask.
- **It is portable.** Everything stays in the Test Lab's own folder, temporary files too, and it can be
  on any drive. Delete the folder and it is gone. What it needs from the system while it runs (Windows'
  choice of the fast graphics card for a game; on Linux the menu entry) is taken back when it closes.
  What stays outside: a desktop shortcut you ask for, a game's shader memory setting in NVIDIA's driver
  (the Play page's menu takes it out again), and what Windows, the graphics driver and the games
  themselves write.
- **Compiling is optional.** A ready build is never compiled. For a build that comes as source code,
  tick "It is source code" when you add it: Rust and its build tools (about 1.2 GB on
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
- **You can't see the Stop button during a test.** With one screen, the game covers the Test Lab. Hold Esc
  for 2 seconds, or click the Test Lab in the taskbar and press Stop.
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
folder. Anywhere else, Settings > Advanced > **Setup for AI programs** > Copy puts the right lines for your folder on the
clipboard. No paid plan? Google Antigravity (free plan) and LM Studio (free, on your own PC) can use MCP servers too:
[steps for each app](docs/USER-GUIDE.md#14-let-an-ai-use-the-test-lab). For Claude Code on Windows:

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
| nativ64, PengVIn, Sabre | Linux | Xbox Series files, natively |
| Vilocity | Windows | Xbox Series files; a VIctory fork with renamed settings |

Of these, nativ64 and PengVIn have been benchmarked here so far. PengVIn needs one small file
of ours first: put `tools/pengvin/pengvin-run` from this repository beside its program and make it executable
(`chmod +x pengvin-run`), then add its folder.

</details>

<details>
<summary><b>Building from source</b></summary>
<br>

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), and on Linux [Rust](https://rustup.rs) and `g++` too,
for the camera flight.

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

The user guide is [docs/USER-GUIDE.md](docs/USER-GUIDE.md); the download has it as `README.txt`.

</details>

## Thanks and license

To the people behind VIctory, its forks and the native Linux builds, whose work this was made to
test; to Intel for [PresentMon](https://github.com/GameTechDev/PresentMon) (MIT), which times every
run on Windows; to the [FFmpeg](https://ffmpeg.org) project (LGPL 2.1 or later), a small build of which
shows the videos of runs on Linux; to letilav0 for VISE's core (MIT), which the camera flight uses; and to Microsoft for
the open Selawik font and Fluent icons the window is drawn with.

GPL-3.0-or-later. Copyright (C) 2026 WaffleFrisbee. See [LICENSE](LICENSE). If you release a changed
version, release its source code under the same license. Version 1.0 was released under the MIT
license and stays available under it.

The Leonida Test Lab is a fan-made tool. It is not affiliated with or endorsed by Rockstar Games or
Take-Two Interactive. It contains no game files: you need your own legally owned copy of the game.

[board]: https://leonidatestlab.online
