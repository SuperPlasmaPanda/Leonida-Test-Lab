# Leonida Test Lab

Benchmark, analyse, compare and launch GTA VI builds running through VIctory and its forks on Windows.

![The main window](docs/img/main.png)

The forks move fast, and everybody measures fps a different way: a different save, a different
spot, an overlay counter read off the screen. That makes "this build is 2 fps faster" hard to
believe. The Test Lab runs every build from the same save, waits until the game is standing at the
same spot, and times it with Intel's PresentMon. The numbers land on a leaderboard, and any two
builds can be put side by side.

It also tells you why. Every run is broken down: where each frame's time goes, what the CPU and the
graphics card were doing, what made it stutter, and whether the run can be trusted. Between builds it
shows what another build does faster and which code it changed.

It is also a launcher. Every build you add sits in one menu, and Play starts the one you picked
with your own save and controller.

## Download

Get the zip from the [latest release](https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases/latest),
unpack it anywhere and open `Leonida Test Lab.exe`. Nothing gets installed. The first start asks
where your game is.

You need your own dump of the game. No game files are in here. Windows 10 or 11.

## New in 2.0

Analysis by category (where each frame's time goes, stutters and their causes, loading, the card's time
pass by pass), tools that compare builds (what another build does faster, which functions it changed,
how much memory each uses), and a runner that gets every build past its start screens by itself and closes
one stuck on a menu. The full list is in [CHANGELOG.md](CHANGELOG.md).

## What it does

### Benchmarks that mean something

Add a build with the + button (a release link, a folder, or a `victory.exe`), press Benchmark, and
go do something else. The Test Lab starts the build the way its own launcher would, loads the
benchmark save, presses Enter through the start screens, and waits for the game to reach the deck.
Then it times 20 seconds of frames and closes the game. A run that never got past the start
screens is not counted. You get the median fps, the 1% low, and a
folder with every frame time, charts, screenshots and the game's log.

Each setup also shows how much its own runs differ from each other. If two builds are 0.4 fps
apart and the runs wobble by 0.8, the Test Lab tells you there is no real difference instead of
letting you celebrate noise.

### How a benchmark runs

1. Warm-up: the first start of a build makes its shaders. That can take a while, once per build, and this run is not counted.
2. The game loads the benchmark save. The Test Lab presses through the start screens.
3. On the deck of Jason's house, the camera turns by itself while Intel's PresentMon times every frame. 44 s is two full turns; Settings sets the length.
4. The numbers go on the leaderboard and in Recent tests.

Leave the game's window alone while it runs: a click or a key there moves the view, and the run is done again.

![How a benchmark runs, shown before the first one](docs/img/how-benchmark.png)

### Fair A/B test

Pick two builds and press Fair A/B test. It runs them in turns (A, B, A, B) so heat and whatever
else your PC is doing hits both the same. This is the button to use before you tell anyone a change
made things faster.

### Compare pictures

A faster build that renders wrong is not a better build. Both screenshots go on top of each other
with a divider you can drag.

![Two builds side by side, with a divider to drag](docs/img/compare-pictures.png)

### What differs

Everything that is not the same between two setups, in one list: the build, the settings, every
result that moved by 2% or more, how the frame times spread, and any warning only one of them
prints.

![Head to head: every number of A against B, and the settings that differ](docs/img/head-to-head.png)

### Share picture

One click makes a card with the result, your PC and the settings, ready to paste into Discord.

![A share card](docs/img/share-pair.png)

### Advanced mode and Analysis

Simple mode is the window above. Turn on Advanced mode in Settings and every run also gets a full
breakdown, opened with the Analysis button or by right-clicking a run:

- Summary, Frames, CPU, Memory and disk, Graphics card, Inside the frame, Picture, Problems,
  Tracy and Setup, each with charts you can hover for the exact value.
- What every thread of the game was doing ten times a second: running, waiting for a CPU, waiting
  on a lock, idle, or stuck inside Windows.
- Memory through the whole run, with a warning when Windows was close to running out, which is
  the usual reason a build dies while loading.
- How far the run got (window, first picture, in the world, on the deck, timed) and why it closed.

![The Analysis window](docs/img/analysis.png)

Advanced mode asks for administrator rights once, because Windows only shows that data to
administrators. The same breakdown is written next to the run as `analysis.md` and
`analysis.json`.

The first time the Test Lab opens, it asks whether to turn on Advanced mode and download its tools.
Open-source tools come with it ([PresentMon](https://github.com/GameTechDev/PresentMon)) or from their
own release page ([Tracy](https://github.com/wolfpld/tracy), checked against its known checksum).
Microsoft's C++ compiler and the Windows SDK, which are not open source, are downloaded from
Microsoft's own servers. Windows Performance Recorder (part of Windows) and nvidia-smi (part of
NVIDIA's driver) need no download. Nothing is installed: it all goes into `Data\Tools`. Say no and
the same choice is in Settings later.

![The first-run question](docs/img/first-run.png)

Settings > All tools lists every tool the Test Lab uses or works beside, with where each comes from and
whether it is on your PC. The ones that open what it records but are not open source, such as
[PIX on Windows](https://devblogs.microsoft.com/pix/download/) and
[Windows Performance Analyzer](https://apps.microsoft.com/detail/9n0w1b2bxgnz), are got from their
maker: "Get it" finds PIX's newest installer on Microsoft's own download page, downloads it from
Microsoft's servers, checks its digital signature (valid, and signed by Microsoft) and installs it
(Windows asks for administrator rights). Windows Performance Analyzer comes from the Microsoft Store
through Windows' own winget. Only if you want them.

![All tools](docs/img/tools.png)

Tools can be used in every run: tick "Use in every run" in the Tools window or in Settings > Tools in every
run (after "Get it" installs one, you are asked). nvidia-smi is on by default; Tracy, Windows Performance
Recorder and PIX (a timing capture of the timed seconds) are off.
Captures make runs slower, so runs with them go on a leaderboard of their own, one per set of tools
("Series X · Tracy + PIX"), picked with the switch on the leaderboard's header; plain runs keep the usual
boards, and only like is compared with like. The Analysis window opens each capture in its own viewer.

### For people working on builds

- **Fair A/B tests** (`queue_ab`, `ab_summary` for agents): a change against its reference in turns,
  with one table of fps, lows, memory and the picture, and flags for anything that makes a run
  untrustworthy.
- **Deep runs** (`DEEP=1`): a Tracy capture with the program's big memory blocks and the graphics
  card's time per submission, the diagnostics build, and nvidia-smi ten times a second.
  `TRACY_ALLOC=1`, `TRACY_GPU=1` and `WPR=<profiles>` (a Windows Performance Recorder trace) on their own.
- **Presets** (`Data\Presets`): play a tested build with settings of your own.
- **Shader preload** before a run (`PRELOAD=1`, `PRELOAD_SETTINGS=1` to pass the run's settings to it).
- **Your game comes first**: while you play, queued tests wait, and the Test Lab only ever closes
  games it started itself.

### The rest

- Notes on a setup, so you remember next week what `mopt3-early-wide6` was for.
- A run log per build: every run with its settings, how far it got and its result.
- Play keeps a log of each session, so a crash while playing can be looked up afterwards.
- The panels can be resized by dragging the bars between them; the sizes are remembered.
- Search and archive on the leaderboards.
- A warning before a benchmark when something heavy is running in the background.
- Optional Tracy captures for a full timeline of every thread, with the main sections of the frame
  named. Every VIctory build the Test Lab compiles gets the markers; they cost nothing in normal runs.
  The Tracy files are a separate download you ask for in Settings.

![Settings](docs/img/settings.png)

## Things worth knowing

Windows asks for permission once. The window itself runs as a normal program, but when the first
benchmark of a session starts you get one prompt. It starts a small helper whose only jobs are
running PresentMon (Windows only lets administrators read frame events), starting the game for
Tracy runs, and running WPR and PIX for runs that use them. Adding builds, Play, the leaderboards and Compare never ask.

Everything it downloads or makes goes into the `Data` folder next to the program: builds, results,
caches, tools. No user groups, services or system settings are changed.

Compiling is optional. If a build comes as a ready game, nothing is compiled. If it only comes as
source code, tick "Compile it from source code" when you add it. That downloads Rust and
Microsoft's C++ libraries into `Data\Tools` once, about 1.2 GB. A build is compiled once, and
again only when its code changes.

Only compare numbers taken on the same PC. And close your browser first: a game using 25 GB of
memory next to forty tabs does not benchmark well.

So far it has only been run on one PC, a Ryzen 5 5600X3D with an RTX 5070 Ti. It should work on
AMD and Intel graphics, since the frame timing and Windows' own counters do not care which card
you have, but the extra NVIDIA numbers (power, temperature) will be missing. If the benchmark spot
is not recognised on your setup, timing starts at a fixed time instead and the run still counts.
If that happens, please open an issue with a screenshot.

## AI agents

The same program is an MCP server: `"Leonida Test Lab.exe" agent mcp`. An agent can read the
leaderboards and every number of every run, queue benchmarks and A/B tests, wait for them, and see
what differs, which makes it usable for the "change the code, test, read, repeat" loop. Claude
Code, Cursor and VS Code should pick it up on their own when opened in the Test Lab's folder. The details
are in [AGENTS.md](AGENTS.md).

## Building

Windows 10 or 11 with the [.NET SDK](https://dotnet.microsoft.com/download). Run `build.cmd`, or:

    cd src
    dotnet build -c Release

Check it with its self test (the exit code is the number of failures; details in
`Data\Results\Internal\selftest.txt`):

    "src\bin\Release\net48\Leonida Test Lab.exe" --selftest

It is one C# project (.NET Framework 4.8, WPF) with no packages. Next to the built exe it expects
a `Data\App` folder:

| In `Data\App\` | From |
|---|---|
| `Deck\`, `tracy-patch.json`, `world-spin.txt` | `app\` in this repository |
| `PresentMon\PresentMon-2.6.0-x64.exe` | [Intel PresentMon](https://github.com/GameTechDev/PresentMon), downloaded by the program if missing |
| `Tracy\` | [Tracy 0.14.1](https://github.com/wolfpld/tracy), downloaded when you ask for advanced frame analysis |

The user guide is [docs/USER-GUIDE.txt](docs/USER-GUIDE.txt).

## Thanks

To the people behind VIctory and its forks, to Intel for [PresentMon](https://github.com/GameTechDev/PresentMon)
(MIT) and to Bartosz Taudul for [Tracy](https://github.com/wolfpld/tracy) (BSD-3-Clause).

## Other kinds of build

VIctory forks work out of the box. Other ways of running the game (XCL, ScarlettPort, Vilocity, AnyXboxX, Kelvaroq,
PS5 emulators) are **build packs**: small text files in [`packs/`](packs). When you add one of those builds the
Test Lab tells you what it is about to download and from where, and waits for a yes. If you only run VIctory forks,
none of it is ever downloaded. Tools such as Rust and Git come from their own official sites, not from this repo.

The Test Lab does not unpack or decrypt console packages. PS5 builds need an unpacked copy you already have.

## License

GPL-3.0-or-later. Copyright (C) 2026 WaffleFrisbee. See [LICENSE](LICENSE).

You can use, change and share the Test Lab; if you release a changed version, release its source code under the same license.
Version 1.0 was released under the MIT license and stays available under it.
