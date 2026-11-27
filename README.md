# Leonida Test Lab

A benchmark, profiling and launch tool for GTA VI running on Windows through VIctory-family
compatibility layers (builds that run the Xbox Series version of the game on a PC).

It answers one question well: is this build faster than that one, on this PC? Every build is
started the way its own launcher starts it, from the same save, at the same spot in the game, and
timed the same way.

## What it does

- **Benchmarks.** Adds a build from a release link, a folder or a ready `victory.exe`, and times 20
  seconds of frames with Intel PresentMon from the moment the game reaches the benchmark's spot.
  Compiling a build from source code is an option, never the default; a build is compiled once and
  again only when its source changes.
- **Leaderboards** for Series X and Series S modes, with median fps, 1% lows and each setup's own
  run-to-run noise.
- **Compare.** Two builds side by side: frame-time curves, fps second by second, every number, and a
  verdict on whether the gap is real or noise. **Fair A/B test** runs both again in turns.
  **What differs** lists everything that is not the same. **Share picture** makes a result card to post.
- **Play.** Starts any added build with your own save and controller.
- **Profiling.** Optional Tracy captures of a whole run, with timing markers added to a build's
  source for you, and a readable summary of where the time went.
- **AI agents.** An MCP server and command line (`"Leonida Test Lab.exe" agent mcp`) expose
  everything the window does. See [AGENTS.md](AGENTS.md).
- **Reports.** A folder per run with its numbers, charts, screenshots and logs, plus one
  `Report.md` made to be pasted into a chat.

## Using it

Download the release zip, unpack it anywhere, and open `Leonida Test Lab.exe`. The first start asks
for your game folder. Nothing is installed: anything it downloads goes into its own folder. The full guide is in [docs/USER-GUIDE.txt](docs/USER-GUIDE.txt).

You need your own copy of the game files. None are included here.

### Administrator rights

The window opens without them. When the first benchmark of a session starts, Windows asks once: that
starts a small helper, the only part with administrator rights. It runs PresentMon (Windows lets
only administrators read its frame events) and starts the game for Tracy runs (Tracy needs it to
record thread switches and call stacks). Everything else runs as a normal program.

## Building

Windows 10 or 11 with the [.NET SDK](https://dotnet.microsoft.com/download). Run `build.cmd`, or:

    cd src
    dotnet build -c Release

The program is one C# project (.NET Framework 4.8, WPF), with no packages beyond the reference
assemblies. Next to the built exe it expects a `Data\App` folder:

| In `Data\App\` | From |
|---|---|
| `Deck\`, `tracy-patch.json` | `app\` in this repository |
| `PresentMon\PresentMon-2.6.0-x64.exe` | [Intel PresentMon](https://github.com/GameTechDev/PresentMon) (MIT); downloaded by the program if missing |
| `Tracy\` | [Tracy 0.14.1](https://github.com/wolfpld/tracy) Windows tools (BSD-3-Clause); downloaded by the program if missing |

## Layout

    src\      the program: window (Ui\), test runner (Runner*.cs), helper, reports, agent interface
    app\      files the program reads at run time
    docs\     the user guide

## Third-party software

Not included in this repository. Intel PresentMon (MIT) ships beside the program in release zips with
its license; Tracy Profiler (BSD-3-Clause) is downloaded by the program when advanced frame analysis is
asked for.

## License

MIT. See [LICENSE](LICENSE).
