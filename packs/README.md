# Build packs

The Test Lab handles VIctory forks by itself. Every other kind of build is a **build pack**: a small text file here.
Nothing in this folder ships inside the app. When someone adds a build of one of these kinds, the Test Lab

1. reads `index.txt` to recognise the build,
2. asks the user: what the pack is, which tools it needs, where they come from and how big they are,
3. only after a yes, downloads `<name>.txt` into `Data\App\packs` and the tools from their own official sites,
4. from then on takes this folder's newer copy of that pack by itself (checked at most every 6 hours: when the tests start and
   before each test). A copy that does not read as the same pack is not taken; the one it replaces is kept in `packs\old`;
   a pack edited on that PC (`<name>.github` beside it holds the checksum of the copy that came from here) is never replaced.

Someone who only runs VIctory forks never downloads any of this, and never sees the PS5 settings.

## What a pack is

Lines of `key=value`:

| key | meaning |
|---|---|
| `name`, `shown` | the pack's short name and the name shown to people |
| `platform` | `xbox` (Xbox Series files) or `ps5` (an unpacked PS5 copy: the folder with eboot.bin) |
| `exe` | the program's file name(s), comma separated (`.exe` files, except in a pack for Linux) |
| `exe_4_1` | `exe` for a pack that an older Test Lab would start wrongly (one with a `home`: it would test on the person's own saves). Test Labs before 4.1 don't know the word and leave the whole pack out |
| `package` | the Rust package the Test Lab compiles; empty: a ready exe has to be added |
| `env` | the prefix of its settings (`XCL_`, `VILOCITY_`, ...) |
| `console` | `1`: it takes `--console series-x` |
| `victory_kin` | `1`: a VIctory fork with renamed settings; the Test Lab's `VICTORY_` settings are passed under its prefix too |
| `cache_outside_game` | `1`: it treats the game's folder as read-only, so its own files are kept beside that folder when the Test Lab sits inside it |
| `press_enter` | `1`: it has no scripted key presses, so Enter is sent to its own window (only that window) through the start screens |
| `press_pad` | `1`: its start screens take a controller alone. In a test a pad that nobody holds presses A for each of the Enters of `press_enter`, also while another window is in front; your own controller stays out. Needs Test Lab 4.1, as do all the keys down to `ini` |
| `home` | a folder under the person's own (`AppData/Local/<name>`) where the build keeps everything, when no setting of its own moves it. A test then gets a home of its own in the Test Lab's folder; Play keeps the person's |
| `home_copy` | names in that folder, comma separated: copied once from the person's (finished shaders and sound, the accepted terms). Never the saves, and nothing is written back |
| `home_needs` | the names a start can't do without. Missing ones: the test asks for one start with Play first |
| `home_fresh` | the names put back as they first were before each start; one that was not there is removed |
| `home_saves` | the folder of its saves in there. Before each start it holds the benchmark save alone |
| `saves_layout` | the name of that folder's layout, for a build without a command like `saves_convert`, where the Test Lab can write it itself |
| `ini_file`, `ini` | its settings file in that folder, and what a test writes into it: `[section] key = value`, any number, the section left out for one before the first heading. The file is made anew for each start; a test's own `INI=` goes over these |
| `set` | a setting of its own it is always started with, `NAME=value` (any number; a test's own line wins) |
| `run` | its arguments. `{gamefile}` `{game}` `{eboot}` `{ps5}` `{args}` |
| `detect` | how a folder is recognised: `package:<name>`, `exe:<file>` |
| `needs` | tools: `rust`, `git` |
| `note` | shown to the user before the download |
| `shape_size` | the build's own size setting when it draws any shape itself (e.g. `NATIV64_VKX_RESOLUTION`): Play's Picture shape offers 4:3 and wider for it and puts the size there |
| `ultrawide` | the switch that turns on the build's built-in VI-Ultrawide add-on (e.g. `LARP_ULTRAWIDE`): Play's Picture shape offers 4:3 and wider for it, and writes the size into `ultrawide\uw-options.ini` beside the exe |
| `system` | `linux` or `windows`: only that system reads the pack. A Linux pack names its programs without `.exe`; one of them may be a script |
| `settings` | a program of the build and its arguments that prints the settings its launcher would start the game with, as `NAME=value` lines. It is asked before a run, and the launcher itself is not started |
| `prepare` | the arguments with which the build's own program makes its shaders and ends. Run once, before the first benchmark |
| `save` | the name of its setting for the folder of the saves: a test gives it a copy of the benchmark save there |
| `saves_convert` | for a build whose saves lie in another layout: the arguments with which its own program turns the Lab's saves (`{saves}`) into its layout, in the new folder `{into}` |
| `saves_into`, `storage_into` | where in its save folder the turned saves, and the game's own files (its settings), belong |
| `keys` | `masks`: its `INPUT_SCRIPT` setting is the presses themselves (`4@8,4@12`), not a file of them |
| `locked_tests` | `1` when the tests with fixed cars and people were seen to work in this kind of build. Since Test Lab 4.1 they run in every build, with or without it: a run counts when its own log proves that all of them were there. Without it, two tries that never reach the world end that until the build's program changes. Test Lab 4.0 runs the older version of the tests without it (on Windows only in a kind of build not made with VIctory) |
| `flight` | the name of its setting for a control folder that takes Lua scripts, then `NAME=value` settings it needs for that; the camera flight is then a script |
| `test` | `NAME=value`, any number: like `set`, but only in a test, not in Play (no intro film, no controller). The switch for the intro film (`..._SKIP_INTRO=1` or `..._SKIP_BINK=1`) is used in Play too while "Go straight into the city" is on. `NAME={OTHER}` takes the value the run has for its setting `OTHER` (a window as large as the picture) |
| `play` | `NAME=value`, any number: for Play only, where neither the build nor the person sets it (`{main_screen}`: the main screen's name; `{main_screen_sdl}`: as SDL names it). For a build that opens in a small window by itself |
| `exact_screen` | `NAME=value NAME=value`: used in a test instead of a window as large as the picture when one screen is exactly that size (`{screen}`: its name; `{screen_sdl}`: as SDL names it, `DP-2 27"`), as a window with a title bar does not fit there and is made smaller |
| `own` | `NAME=value`, any number: what the build does when that setting is not given. A run that gives the same value changed nothing, so the board does not mark it |
| `values` | `NAME=value,value`, any number: values a setting takes that the Test Lab can't read out of the program itself. Play's list then offers them |
| `starter` | a file of this repository that the Test Lab starts the build with and that has to lie beside its program. One without it is told which file is missing and where to get it |
| `uncapped` | `NAME=value`, any number: how its frame cap and V-sync are turned off |
| `step` | extra build steps, in order (below) |

## Steps

A pack can only use these. It cannot run commands of its own, and every path must stay inside the build's
folder (`{build}`) or the Test Lab's scratch folder for the pack (`{work}`).

| step | does |
|---|---|
| `skip_if_exists <path>` | stops here when the file is already there |
| `read <file> <NAME> <regex>` | `{NAME}` = the regex's first group in that file |
| `github_zip <owner/repo> <ref> <dir>` | downloads that commit of a GitHub project into `<dir>` |
| `git_commit <address> <commit> <dir>` | the same from any site, with Git (`https://...`, and the commit's whole 40-letter name). Git checks that the files are that commit's, so a copy of a project that is gone from its own page will do. Needs Test Lab 4.0 |
| `git_apply <dir> <patch folder>` | applies every `*.patch` there, in name order |
| `copy_dir <from> <to>`, `copy_file <from> <to>` | copies |
| `cargo <dir> <arguments>` | compiles with Rust |

## Tools

Tools are never hosted here. Rust comes from rust-lang.org, the C++ libraries from Microsoft, Git from Git for
Windows' releases. Each is skipped when it is already on the PC.

## Status

The Vilocity pack has run the game on one PC.

Not supported, though their files are still here:

- `kyty`, `anyps5`: PS5 files. Never tested with a real PS5 copy.
- `xcl`, `anyxboxx`, `kelvaroq`: the original projects are gone. The Kelvaroq pack ran the game on one PC.
- `scarlett` (ScarlettPort): no updates since November 2026. It builds and starts, then crashed on the test PC.
