<h1 align="center"><img src="docs/img/banner.png" width="640" alt="Leonida Test Lab"></h1>

<p align="center">Benchmark, analyse, compare and launch GTA VI builds on Windows: VIctory and its forks.</p>

<p align="center"><img src="docs/img/main.png" width="760" alt="The main window"></p>

<p align="center">
  <a href="https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases/latest"><b>Download 2.0.1</b></a> ·
  <a href="#first-benchmark">First benchmark</a> ·
  <a href="#comparing-builds">Comparing builds</a> ·
  <a href="#analysis">Analysis</a> ·
  <a href="#troubleshooting">Troubleshooting</a> ·
  <a href="#ai-agents">AI agents</a> ·
  <a href="CHANGELOG.md">What's new</a>
</p>

Everybody measures fps a different way: a different save, a different spot, an overlay counter read
off the screen. The Test Lab runs every build from the same save, waits until the game stands at the
same spot, and times it with Intel's PresentMon. Then it tells you why one build is faster: where each
frame's time goes, what the CPU and the graphics card were doing, and what made it stutter.

It is also a launcher: every build you add sits in one menu, and Play starts it with your own save and
controller.

## What it runs

VIctory and its forks, as ready releases, folders or source code.

<p align="center"><img src="docs/img/tested.png" width="640" alt="Tested so far: Popstar RR, VODKA, bandaid, Legend, Larpception, Nerr, VIbox, Gimzzy, LarpCity, Frontier, dilih, Winner, Darner, Sunset, CNF"></p>

## Download

1. Get `Leonida-Test-Lab-2.0.1.zip` from the [latest release](https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases/latest).
2. Unpack it anywhere and open `Leonida Test Lab.exe`. Nothing gets installed.
3. The first start asks where your game is (your own dump; no game files are in here).

Windows 10 or 11. **Updating from 1.2:** unpack over the old folder but keep your own `Settings.txt`.
Your builds and results carry over.

## First benchmark

Add a build with **+** (a release link, a folder or the build's program), press **Benchmark**, and go do
something else.

1. **Warm-up.** The first start of a build makes its shaders. It takes a while, once, and is not counted.
2. **Loading.** The game loads the benchmark save; the Test Lab presses through the start screens.
3. **Timing.** On the deck of Jason's house the camera turns by itself while PresentMon times every
   frame: 44 seconds, two full turns.
4. **Result.** The median fps and the 1% low go on the leaderboard, with every frame time, charts,
   screenshots and the game's log in a folder.

Leave the game's window alone while it runs: a click or a key there moves the view, and the run is done again.

<p align="center"><img src="docs/img/how-benchmark.png" width="480" alt="How a benchmark runs"></p>

Each setup also shows how much its own runs differ. If two builds are 0.4 fps apart and the runs
wobble by 0.8, it says there is no real difference.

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
- **Share** makes a card of the result, ready to paste into Discord:

<p align="center"><img src="docs/img/share-pair.jpg" width="640" alt="A share card: two builds compared"></p>

## Analysis

Turn on Advanced mode (the first start asks; it downloads nothing) and every run gets a full breakdown:
Summary, Frames, CPU, Memory and disk, Graphics card, Inside the frame, Picture, Problems and Setup.
Hover any chart for the exact value.

<p align="center"><img src="docs/img/analysis.png" width="760" alt="The Analysis window"></p>

It shows what every thread of the game was doing ten times a second, memory through the whole run
(with a warning when Windows was close to running out), and how far the run got and why it closed.
The same breakdown is saved next to the run as `analysis.md` and `analysis.json`.

<details>
<summary><b>Tools and settings</b></summary>
<br>

PresentMon comes with the Test Lab. Windows Performance Recorder (part of Windows) and nvidia-smi (part
of NVIDIA's driver) are already on the PC. [PIX on Windows](https://devblogs.microsoft.com/pix/download/)
and [Windows Performance Analyzer](https://apps.microsoft.com/detail/9n0w1b2bxgnz) are optional: "Get it"
downloads each one straight from Microsoft and checks its signature.

Runs recorded with WPR or PIX are slower, so they go on a leaderboard of their own and are never
compared with plain runs.

<p align="center">
  <img src="docs/img/first-run.png" width="360" alt="The first-start question">
  <img src="docs/img/tools.png" width="460" alt="The Tools window">
</p>
<p align="center"><img src="docs/img/settings.png" width="640" alt="Settings"></p>

</details>

<details>
<summary><b>For people working on builds</b></summary>
<br>

- **Fair A/B sets** (`queue_ab`, `ab_summary`): a change against its reference in turns, one table of
  fps, lows, memory and the picture, and flags for anything that makes a run untrustworthy.
- **Deep runs** (`DEEP=1`): the diagnostics build and nvidia-smi ten times a second. `WPR=<profiles>`
  adds a Windows Performance Recorder trace.
- **Presets** (`Data\Presets`): play a tested build with settings of your own.
- **Shader preload** before a run (`PRELOAD=1`).
- Notes on a setup, a run log per build, a log of each Play session, search and archive on the
  leaderboards, and a warning when something heavy runs in the background.

</details>

## Requirements

- Windows 10 or 11 (64-bit). Nothing else to install.
- Your own copy of the game's Xbox Series files.
- Any graphics card. NVIDIA cards also get power, clocks and temperature in every run.
- Disk space on the drive the Test Lab is on: about 1.5 GB per build, up to 5 GB or more of shader
  cache per build, and up to 10 GB for recordings (WPR and PIX). The Test Lab keeps 15 GB of that drive
  free and deletes its oldest recordings first.

## Things worth knowing

- **Nothing leaves your PC.** No account, no telemetry. The Test Lab only goes online when you add a
  build from a link, compile one, press "Get it" or "Check for updates", and it says where from.
- **One permission prompt.** The first benchmark of a session asks once, for a small helper that runs
  PresentMon (Windows only lets administrators read frame events) and WPR or PIX when a run uses them.
  Adding builds, Play and Compare never ask.
- **Everything stays in `Data`** next to the program. No services or system settings are changed.
- **Compiling is optional.** A ready build is never compiled. For a build that comes as source code,
  tick "Compile it from source code" when you add it: Rust and some of Microsoft's C++ files (about
  1.2 GB) are downloaded once into `Data\Tools`.
- **Your game comes first.** While you play, queued tests wait, and the Test Lab only closes games it
  started itself.
- **Compare numbers from the same PC only**, and close your browser first.

## Troubleshooting

- **The first start of a build takes very long.** It is building its shaders, which can take from a few
  minutes to over half an hour, once per build. That is what the warm-up run is for; it is not counted.
- **A run says "not counted".** It never reached the deck (stuck on a start screen or menu) or the game
  closed before it was timed. A game that closes by itself is run once more on its own, and a run whose
  view moved while timed is done again. The run's folder says how far it got and why it ended.
- **The game closed with "device removed".** The graphics card's driver dropped the game, most often
  because its video memory ran out. The run's crash record says which. Lower the build's settings or
  resolution, or close other programs that use the card.
- **A build will not start or compile.** The run's folder has the game's log and the build log, and
  Analysis > Problems lists the errors it found.

## Known issues

- It has only been run on one PC (Ryzen 5 5600X3D, RTX 5070 Ti). If the benchmark spot is not
  recognised on your setup, timing starts at a fixed time instead; please open an issue with a screenshot.
- The PIX graphics capture (`PIXGPU=1`) is experimental and often fails to save.

## AI agents

The Test Lab is also an MCP server, so an AI agent can read every number of every run, queue
benchmarks and A/B tests, wait for them and see what differs: a "change the code, test, read, repeat" loop.

**1. Connect it.** Claude Code, Cursor and VS Code find it on their own when opened in the Test Lab's
folder. Anywhere else, Settings > **Copy the AI setup** puts the right lines for your folder on the
clipboard. For Claude Code:

```
claude mcp add leonida-test-lab -- "C:\Games\Leonida Test Lab\Leonida Test Lab.exe" agent mcp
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

VIctory and its forks are built in. Other ways of running the game can be added as a **build pack**: a small text file in [`packs/`](packs) that says how to recognise,
build and start it. When you
add one of those builds the Test Lab says what it will download and from where, and waits for a yes.

</details>

<details>
<summary><b>Building from source</b></summary>
<br>

Windows 10 or 11 with the [.NET SDK](https://dotnet.microsoft.com/download). Run `build.cmd`, or:

    cd src
    dotnet build -c Release

Self test (the exit code is the number of failures; details in `Data\Results\Internal\selftest.txt`):

    "src\bin\Release\net10.0-windows\Leonida Test Lab.exe" --selftest

One C# project (.NET Framework 4.8, WPF). Next to the built exe it expects a `Data\App` folder:

| In `Data\App\` | From |
|---|---|
| `Deck\`, `world-spin.txt` | `app\` in this repository |
| `PresentMon\PresentMon-2.6.0-x64.exe` | [Intel PresentMon](https://github.com/GameTechDev/PresentMon), downloaded by the program if missing |

The user guide is [docs/USER-GUIDE.txt](docs/USER-GUIDE.txt).

</details>

## Thanks and license

To the people behind VIctory and its forks, whose builds this was made to test, and to Intel for
[PresentMon](https://github.com/GameTechDev/PresentMon) (MIT), which times every run.

GPL-3.0-or-later. Copyright (C) 2026 WaffleFrisbee. See [LICENSE](LICENSE). If you release a changed
version, release its source code under the same license. Version 1.0 was released under the MIT
license and stays available under it.

The Leonida Test Lab is a fan-made tool. It is not affiliated with or endorsed by Rockstar Games or
Take-Two Interactive. It contains no game files: you need your own legally owned copy of the game.