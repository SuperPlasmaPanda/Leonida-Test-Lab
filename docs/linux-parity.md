# Linux and Windows: the parity checklist

The Lab on Linux has to do everything the Windows Lab does. This is the one list of what that is and how far it is.
Every row is done before 3.0. Update a row in the same commit as its code, then run `python3 tests/parity.py`,
which counts the rows below (the total is only printed, never written here) and fails when an agent command, queue key or analysis part in the code has no row here.

- **done**: works on Linux and was checked on a real PC (or by the self-test, where that is enough).
- **in progress**: part of it works, or the code is there and has not been checked with a real run.
- **not started**: nothing on Linux yet. Asking for it says "not on Linux yet"; nothing is made up in its place.
- **not 1:1**: Linux cannot give exactly the same thing. The notes say why and what the closest true equivalent is. A number
  that means something else gets its own name, and a number that cannot be read stays empty.

**Comes from**: nobody should have to install anything beside the Lab.
- *Lab*: the Lab's own code, in its one file (its Vulkan layer too). *Linux or driver*: every PC has it. *bundled*: a small open-licensed
  piece inside the Lab's file. *optional*: a bigger tool, off by default, only got when the person asks for it.
- The frame timer is the Lab's own (timer/linux). MangoHud is not needed.

## Waiting for the owner

Nothing here stops other work.
- **The 1440p monitor stays on the old AMD card** (the owner, 2026-12-21), so every frame of the RTX is copied across. Measured on that monitor: almost no
  fps lost, but at high fps fewer pictures a second reach the screen, about 8 ms later. Drawing the desktop on the RTX (`COSMIC_RENDER_DEVICE`) needs a
  sign-out; my estimates say it would not be faster, so it waits for the owner to say so again.
- To decide, for both systems: a stutter in which neither the CPU nor the card was busy is still named "graphics card" (`Frames.StutterCause`).
  "Held up while handing the frame over" would be truer. Left as it is, because Windows does the same.

Rules: no Wine or Proton. Nothing on Linux may cost more fps than the same thing on Windows, measured with and without it.
Linux and Windows results stand on one benchmark leaderboard, marked, and are never averaged together (deck spins by themselves keep a board for each system). Agent commands and analysis parts that only read a run's files are the
same code on both systems.

## Starting the Lab, folders and files

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| One program, no install, everything in its own folder | one .exe with .NET inside | one file with .NET inside (`leonida-test-lab`); `ltl` for the command line | Lab | done | the download is 42 MB, the program 100 MB; checked from an empty folder |
| First start: asks for the game folder, then advanced mode | WPF dialogs | Avalonia window on the same shared code | Lab | done | tried on an empty folder with a mouse: welcome, the system's own folder window, advanced mode, the tools list |
| Settings.txt, Builds, Results, Cache, Presets, Community folders | Ltl.Core | same code | Lab | done | self-test runs on it |
| Keeping one Lab window per folder; closing it stops tests, a cut-off run goes back in the queue | named mutex, job objects | one per person (a lock the system frees when the Lab ends); a cut-off run is done again | Lab | done | checked: a second start brings the first to the front; a Lab closed in the middle of a test did that test again on its next start |
| A Lab folder shared by both systems (dual boot) | not needed there | each system has its own folder lines in Settings.txt (GameDir= on Windows, LinuxGameDir= on Linux); results of either are read on both | Lab | done | checked with self-tests and a Lab folder with both lines. Before this, choosing the game folder on Linux replaced the Windows one |
| Window heartbeat (tells agents that tests run) | window writes it every second | `ltl run`, later the window too | Lab | done | checked with the window and with `ltl run` |
| Restart itself, with a newer program put in place | window request `restart` | same code; the program file is swapped and started with the same Lab folder | Lab | done | checked with a newer file: swapped, restarted, the old one removed |
| Test copy marking (LTL TEST COPY) | title bar and taskbar | same code, `-p:TestCopy=true` | Lab | done | checked 2026-12-21: in the title bar and the window's name |
| Crash of the Lab itself: window-errors.txt with the last 20 buttons | Dispatcher hooks | Avalonia's own unhandled-exception hooks | Lab | done | checked 2026-12-21 with a real crash: the error with the last buttons is written; the next start says so |
| Self-test | `--selftest`, window checks included | `ltl selftest`; window checks come with the window | Lab | done | 110 checks pass on Linux, 3 of them Linux's own |

## Window: frame, header and menus

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Own title bar: drag, minimize, maximize, close, resize, place remembered | WPF chrome, FrameApi.cs | Avalonia client-side frame | Lab | done · not 1:1 | The size and maximized state are remembered; the place on the screen **cannot** be on COSMIC: checked in its source (21 Dec 2026), a new window is always placed by the desktop itself (floating layer, no position taken from the program), and a program's later wish to move it is turned down; only its size is taken. On an X11 desktop the Lab's saved place is used as on Windows |
| Mode switch Play / Benchmark | MainWindow.xaml | Avalonia window on the same shared code | Lab | done |  |
| Search in the header (Find a build) | WPF | Avalonia window on the same shared code | Lab | done | typed in 2026-12-21: only what matches is left, emptied: all back |
| Command box: find a build, or type an action | Polish.cs | Avalonia window on the same shared code | Lab | done | Ctrl+K, typing, Enter: checked 2026-12-21 |
| Toasts and small motions; off when the system turns animations off | Polish.cs, a Windows setting | same shared code; the desktop portal's reduced-motion, else enable-animations | Linux or driver | done | toasts seen; the setting is read here and both answers are in the self-test. Switching it on this desktop was not tried |
| Buttons: Run a test, Add build, Analysis, Results, Lab, More, Update, Settings, Report a bug | WPF | Avalonia window on the same shared code | Lab | done | every button pressed 2026-12-21, nothing wrong |
| Results menu: open folder, copy report, open report, free up space | Explorer, Notepad, clipboard | xdg-open, Wayland clipboard | Linux or driver | done | every button pressed 2026-12-21, nothing wrong; xdg-open is asked for the right folder and file |
| More menu: Events, This PC, updates, what's new | WPF | Avalonia window on the same shared code | Lab | done | every button pressed 2026-12-21, nothing wrong |
| Drop a folder, .zip, program or link on the window; paste a link | WPF drag and drop | Avalonia drag and drop | Lab | done | checked 2026-12-21 on X11 with a folder, a packed file, a program, a link and a text file (refused); nothing worked before that. On COSMIC itself: still to be looked at |
| Folder and file pickers | Windows' folder window | the desktop's file chooser (portal) | Linux or driver | done | checked 2026-12-21 with the system's own pickers: GTK's on a private screen (a folder, a program and a save name come back right), and COSMIC's on the real desktop: it opens over the Lab, Escape leaves everything as it was, the keyboard goes back to the Lab. Accepting in COSMIC's was not pressed (Enter alone does not) |
| Taskbar: progress and blink when tests are done; a sound | FlashWindow, SystemSounds | window attention request (X11 urgency); the sound theme's "complete" through canberra, PipeWire or PulseAudio | Linux or driver | done · not 1:1 | checked 2026-12-21 at the end of a queue behind another window: the request is set and the player started. How COSMIC shows it is **its own choice** **22 Dec 2026**: COSMIC shows the request nowhere (its source read), so there the Lab also shows the desktop's own notification, which stays listed until seen and opens the Lab at a click; the setting is named for it. Checked against a stand-in for the desktop's service, not yet seen on the real desktop |
| Panel sizes and column widths remembered | Settings.txt | Avalonia window on the same shared code | Lab | done | window size kept over a restart (checked 2026-12-21); the panel dividers are hidden in today's design on both systems |
| Message boxes in the Lab's look | Cleanup.cs | Avalonia window on the same shared code | Lab | done |  |
| Own fonts and icons (Segoe UI, Segoe MDL2 glyphs) | part of Windows | Selawik (Microsoft, same letter widths as Segoe UI, SIL Open Font License) and Fluent UI System Icons (Microsoft, MIT) | bundled | done · not 1:1 | Segoe itself may not be shipped, so **letter shapes differ slightly**. Checked: Selawik's licence allows shipping it. Its makers name missing kerning as an open issue. Every icon the window shows has its match in the Linux icon font (58, tests/parity.py checks each one the code names) **22 Dec 2026**: the Windows app now carries the same letters (LabFont.cs), so both systems show one font once it has been run there; text widths and line heights follow Windows' whole-pixel rule. The icons are the same on both now too (LTL Icons, from Microsoft's MIT-licensed Fluent icons; all 62 the code names are in it). To be seen on Windows before this row counts as the same |

## Benchmark page

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Board table: a row per build, runs on a chevron, sort by column | Bench.cs | Avalonia window on the same shared code | Lab | done | every button pressed 2026-12-21, nothing wrong. 22 Dec 2026: columns that do not fit go one at a time, "Fair" and the runs' arrow always stay (changed on Windows too, not looked at there yet) |
| Leaderboards Series X and Series S, X / S switch, search per board | WPF | Avalonia window on the same shared code; ranking is shared code | Lab | done | every button pressed 2026-12-21, nothing wrong |
| A board per set of capture tools | RunTools.cs | same code, Linux sets have boards of their own | Lab | done | sets checked; every button pressed 2026-12-21, nothing wrong |
| The benchmark's leaderboard, each run with its parts (single tests: only with `SingleTests=1` in Settings.txt) | WPF | Avalonia window on the same shared code | Lab | done | drawn from made-up results 2026-12-26 |
| Fair badge, noise, 1% low, REF, A/B marks | shared numbers, WPF | Avalonia window on the same shared code | Lab | done | every button pressed 2026-12-21, nothing wrong |
| Archived setups shown or hidden; notes | shared data | Avalonia window on the same shared code | Lab | done | archive and note pressed from the menu 2026-12-21 |
| Context menu: Analysis, Benchmark again, Compare as A/B, note, archive, share, open folder | WPF | Avalonia window on the same shared code | Lab | done | every item of the board's and the library's menus pressed 2026-12-21, nothing wrong |
| Now running card: phase, live fps graph, progress, Skip, Pause | WPF, PresentMon live rows | Avalonia window on the same shared code, the Lab's own frame timer | Lab | done | watched 2026-12-21 during a test: phase, progress, live fps and graph, seconds left; Pause, Resume and Skip (asks first, the next test starts) pressed with a mouse |
| Queue: next tests, reorder, cancel, resume | WPF on shared queue | Avalonia window on the same shared code | Lab | done | dragged into another order and taken out by mouse 2026-12-21 |
| Recent tests by day; a page per test | Bench.cs | Avalonia window on the same shared code | Lab | done | every button pressed 2026-12-21, nothing wrong |
| Tools under the board: frame times, bottleneck, fast vs smooth, memory over the run, progress over time, test conditions | Dash.cs, DeepUi.cs | Avalonia window on the same shared code | Lab | done | every button pressed 2026-12-21, nothing wrong; pointing at a stutter tells its cause |
| Head to head A, B (and C) | Bench.cs | Avalonia window on the same shared code | Lab | done | two rows picked by mouse 2026-12-21: numbers, curves, settings that differ, pictures with the divider |
| Run a test dialog: build, deck / flight, route, preset, name, console, runs, warm-up, WPR, WPR CSV, community test, extra settings | Benchmark.xaml | Avalonia window on the same shared code; the WPR ticks become the Linux recorder | Lab | done | every button pressed 2026-12-21, nothing wrong |
| Save and pick benchmark presets | BenchmarkPreset.cs | same code | Lab | done | saved from the dialog 2026-12-21 |
| Fair A/B test button | shared code | same code | Lab | done | checked 2026-12-21: 3 rounds queued in turn, run in that order; the button uses the same code as the command |
| Busy programs warning before a benchmark | CPU times of processes | the same from /proc (`background_check`) | Linux or driver | done | checked 2026-12-21 with a program keeping a core busy: named with its share, Cancel queues nothing |

## Compare, analysis, results and Lab windows

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Compare tab: A and B, pictures, frame time curve, fps by second, table, verdict; zoom and drag | Compare.cs | Avalonia window on the same shared code | Lab | done | every button tried on Linux 2026-12-21: Pictures (drag line A/B), Export (Compare.md and compare.png, folder opened), Copy, Share (copied and saved, nothing sent), Fair A/B test (6 runs A/B alternating, queued and started), Run more, Clear |
| Compare pictures with a divider | Slider.cs | Avalonia window on the same shared code | Lab | done | the divider follows the mouse; looks as on Windows |
| Video of a run (video.txt beside run.json): in the picture's place on build cards, a player with slow motion and one picture on or back, two over each other with a divider | Videos.cs, SplitView.cs; WindowsVideo.cs reads the file, by Windows' own media parts | LinuxVideo.cs: by a small FFmpeg of the Lab's own (timer/linux/ffmpeg.sh) | bundled | done | the same made-up video checks it on both: every picture, its moment and its colors. It shows H.264 and VP9; for other kinds (HEVC, AV1) it takes the system's own ffmpeg, and without one says which package to get, as Windows does for its media parts |
| From a stutter in a graph to the same second of the film, and the film's own frame times under it with its stutters | Moments.cs | same code | Lab | done | clicked on both with the same made-up results |
| Make a video of two films side by side, with fps and graph | ShareVideo.cs, SideBySide.cs: the FFmpeg that films makes it | the button is hidden | - | not started | the small FFmpeg the Lab brings on Linux only reads videos; the drawing is shared code |
| Picture viewer (zoom, drag); black bars cropped | Crop.cs | Avalonia window on the same shared code; cropping code moved to shared | Lab | done | wheel, drag, double click, Escape: checked 2026-12-21 |
| Share the whole leaderboard as one picture | Share.cs (ShareBoard), clipboard | Avalonia window on the same shared code | Lab | done | made and looked at in the cloud 2026-12-26; copying it is the same code as Share picture |
| Share picture (copied and saved) | Share.cs, clipboard | Avalonia window on the same shared code, Wayland clipboard | Lab | done | checked 2026-12-21: other programs get it from the clipboard as a PNG, and it is saved in Results/Shared. A folder on this PC is never shown as the source. Clipboard checked on an X11 screen |
| Copy as text; Export (Compare.md, compare.png) | shared code, Windows drawing | shared code, SkiaSharp drawing | Lab | done | checked 2026-12-21 with a real pair: the text is on the clipboard for other programs, both files are written and their folder opens. This person's name is taken out of folder paths |
| What a run left out of the picture | LeftOut.cs, on the Analysis summary page | same code | Lab | in progress | checked on lines from the builds' sources, not yet with a real run |
| Settings check tab | SettingsCheck.cs | same code | Lab | done | in the compare card, which the 3.0 design hides on both systems (Home.cs): nobody can open it, so its buttons were not tried. The Fair column and a run's own page use the same check. On Linux, 21 Dec 2026, a nativ64 run's check reads the build's own log: Ray Reconstruction, DLSS Quality and 2560x1440 confirmed (lx12-check); its log says nothing of the frame cap or motion blur, so those stay "can't confirm", as for any build whose log doesn't say. A setting given by the launcher and by the test is judged on the one the game got, on both systems |
| Events window: one card per run, raw log | LabWindows.cs | Avalonia window on the same shared code | Lab | done | every button pressed 2026-12-21, nothing wrong |
| This PC window | PcFacts.cs | Avalonia window on the same shared code on LinuxPc.cs | Lab | done | Linux's own facts, in the same window |
| Analysis window: categories, live charts, Show all, open captures | AnalysisWindow.cs, ChartView.cs | Avalonia window on the same shared code | Lab | done | every button pressed 2026-12-21, nothing wrong. 22 Dec 2026: set beside Windows' own pictures, the same but for the letter shapes |
| Analysis summary page | AnalysisSummary.cs | Avalonia window on the same shared code | Lab | done | every button pressed 2026-12-21, nothing wrong |
| Charts saved as pictures | GDI+ | SkiaSharp | Lab | done | self-test draws them. 22 Dec 2026: with the letters of the Lab's window |
| Report.md, results.csv, build.md, run.md, run.json, frames.md | shared code | same code | Lab | done | written for real runs; the newest ones searched 2026-12-21: no Windows words left |
| Clean up space window | Cleanup.cs | Avalonia window on the same shared code on shared rules | Lab | done | picked, deleted and refused beside a running game on made-up builds 2026-12-30; the rules of what may go are shared code (BuildSpace.cs) |
| Tools window: every tool, licence, Get it, Use in every run | Tools.cs | the same list for Linux's tools | Lab | done | the list is Linux's; every button pressed 2026-12-21, nothing wrong |

## Play page

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Library as cards or list, sort, filter chips, pins, notes, search | WPF | Avalonia window on the same shared code | Lab | done | every button pressed 2026-12-21, nothing wrong |
| Play and Play with the build's own launcher settings | starts the .exe with captured settings | starts the native program | Lab | done | the same preparation as a benchmark: card, frame timer, X11 or Wayland, shader folder; checked with the test program; a full-screen game is moved to the main screen when the desktop opened it on another one (checked with nativ64); a pack can name settings for Play alone (`play=`) |
| Your own save, never the benchmark's | copies and folders | same code | Lab | done | checked 2026-12-21: the game is given My save, and the benchmark's is not named |
| The save's last versions, and back to one ("Saves") | SaveBackups.cs, Saves.cs | same code | Lab | done | 30 Dec 2026, on Linux with made-up builds: Play copied the save before and after, Go back brought an older one. No real game yet |
| Warm up shaders, with progress | the build's preload | the native build's own prepare step | Lab | done | checked 2026-12-21 with the test game's own `prepare-shaders`: progress, Stop, "Shaders warmed", its cache in the build's folder |
| Advanced: every setting the build reads, search, add, reset; Extra settings, keys in game | PlaySettings.cs, reads the program's text | same code on ELF programs | Lab | done | every button pressed 2026-12-21, nothing wrong |
| Settings of all builds: every build's common settings side by side, one pick for all, filled into new benchmarks | AllSettings.cs, SameSettings.cs | Avalonia window on the same shared code | Lab | done | seen and its self-check run 2026-12-23 on Linux with made-up builds; no game started with it yet |
| Picture shape (16:9, 4:3, wider add-on) | writes the add-on's ini | nativ64 draws any shape itself: its pack names its size setting (shape_size=NATIV64_VKX_RESOLUTION) and Play puts the size there; builds with the VI-Ultrawide add-on as on Windows | Lab | done | checked 21 Dec 2026: nativ64 at 2048x1536 draws a full 4:3 picture (its log: swapchain 2048x1536, DLSS 1365x1024 to 2048x1536; picture looked at). Play from the Lab window with 4:3 picked: the play log says "Picture shape: 4:3 at 2048x1536 (NATIV64_VKX_RESOLUTION=2048x1536, the build's own)" and the game's log shows it drawing 1360x1024 up to 2048x1536. Its window opens at the build's own size, as from its own launcher (Alt+Enter: full screen). A Lab with an older nativ64 pack (no shape_size line) shows 16:9 only until the pack is updated |
| Checks before Play (driver, memory, game files, heap) | PlayMore.cs | the same checks from Linux's readings | Lab | done | seen 2026-12-21: game folder missing, re-apply NVIDIA fix; memory and disk from /proc and the drive itself |
| Another version of a build takes over shaders, Play settings and note | Versions.cs | the same | Lab | done | self-checks with made-up builds; not with a real one |
| Last played, total time, how sessions ended, session summary | PlayRecord.cs | same code | Lab | done | checked 2026-12-21: a normal end and a crash |
| Play log with scorecard | shared code | same code | Lab | done | checked 2026-12-21 |
| Minimize on Play, restore after | window calls | window calls | Lab | done | checked 2026-12-21 on X11, which the Lab uses here. **22 Dec 2026**: the Lab's window is always an X11 one, so what happens here is what happens on Windows |
| Desktop shortcut that starts through the Lab | .lnk file | .desktop file on the person's desktop, with the Lab's icon | Lab | done | checked 2026-12-21: started as a desktop does (gio launch), it played the build in the right Lab folder |
| Release notes of a build ("What's new") | a notes file in the build's folder | same code | Lab | done | checked 2026-12-21 with nativ64: its own changelog opened. The daily look for a newer release of a build is gone since 3.2 |
| Controller moves through the library (XInput, DualSense) | XInput, HID | the kernel's input files (evdev), read only | Lab | done | checked 2026-12-21 with a made-up Xbox pad: cards, start, back; on the real desktop too (`tests/play-with-a-controller.py`). No press was ever read before that. The owner's DualSense is seen; its buttons still have to be tried by hand |
| Helpers: NVIDIA shader heap apply / undo | driver profile through NVAPI | see "NVIDIA shader heap" | Lab | done · not 1:1 | **a setting of NVIDIA's Windows driver profile** (0x001abc0f) that VIctory-family D3D12 builds read; NVIDIA's Linux driver has no such setting and no build that runs here reads it. A run on Linux says nothing about it (the helper answers "skip"); a game log saying the setting is missing is still flagged by the settings check, on both systems 22 Dec 2026: the helper is not offered on Linux any more, whatever words a build's program carries |
| Keep graphics pipelines, DRED toggle | build switches, Windows DRED | build switches; see crash catcher | Lab | done · not 1:1 | same code: the items show where a build's program carries the word (LARP_KEEP_GRAPHICS_PIPELINES, LARP_/DARNER_D3D12_DRED). **No Linux build has them**: nativ64's own GPU checkpoints and GPU breadcrumbs are among its launcher settings, which the Lab reads and shows |
| Overlay while playing: off, small, detailed, sections, colours of limits | own window over the game, PresentMon | the Lab's own see-through window over the game (X11, never takes a click); frames from the Lab's layer | Lab | done · not 1:1 | checked over a game: shown, small, detailed, follows the game's window. No fps lost to reading and drawing it: 526.2 and 526.3 without it, 526.1 and 526.7 with it (RTX 5070 Ti). On the unlocked desktop 2026-12-21, full screen on the 1440p monitor: shown over the game, 134 fps with it and 132 without. Over a native Wayland game, 21 Dec 2026, on a COSMIC of its own on the private screen (the same COSMIC as this desktop): a window like the overlay's (X11, past the window manager) is drawn above the game full screen. In Play over a native Wayland game on that COSMIC, 21 Dec 16:15: shown at the picture's corner, its ~ key (a COSMIC shortcut while the game has the keyboard) switched it to detailed **Corrected 21 Dec 2026:** a wrong BenchOverlay value in a test copy had left only a bare fps strip over the game, and this row was marked done from that; a wrong value now means the default panel. The full panel was then looked at over a game on a real 1600x1200 screen: drawn by the same shared code as on Windows, inside the picture, not in its black bars. **22 Dec 2026**: the font is now one on both systems, with Windows' text widths. Still to do: hold it beside a picture from Windows; 22 Dec 2026: rows keep their place (a dash while there is no number), so the panel keeps its size while open: 225 size changes in 130 s before, 1 in 153 s after (nativ64), that last row held since; same shared code on Windows, not run there; at 4:3 below the game's bars also where a build leaves them in the middle 16:9 (nativ64 at 1600x1200: 251 px down), 16:9 unchanged; nativ64, 5 rounds: 34.4 fps off, 34.7 small, 34.5 detailed |
| Overlay key (global) | RegisterHotKey | X11 games: a key taken from X11 (XGrabKey). Wayland games on COSMIC: a COSMIC keyboard shortcut the Lab adds while the game has the keyboard and takes out after; its command touches a file the Lab watches | Linux or driver | done · not 1:1 | works over X11 games and, on COSMIC, over native Wayland games (checked 21 Dec 2026 on a COSMIC of its own on the private screen, with a copy of the owner's shortcuts: the key cycles, the file is back byte for byte after). **Not 1:1**: a key the person already uses in COSMIC is not taken. Also Play in that COSMIC: the overlay over the test game, its key cycling it (an NVIDIA game on a desktop another card draws is given X11, as on this PC, so the X11 key took it there) **22 Dec 2026**: on KDE, GNOME and other desktops that offer it, the key is asked for through the desktop's service for shortcuts (the GlobalShortcuts portal), which shows its own window the first time. **Tried only against a stand-in for that service**, never on a real KDE or GNOME |

## Adding and preparing builds

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Add a build from a link, .zip, folder or program | Fetch, unzip | same code; .tar.gz / .tar.zst / AppImage too; run permission set | Lab | done | checked 2026-12-21 over http with a packed Linux build: progress, unpacked, made runnable, added; a web page, a missing file and a server that is not there are each said in words and leave nothing behind |
| Recognising a build's program | .exe names, or its text (`--execute`, `X_GAME_DIR`) | ELF programs by the same text | Lab | done |  |
| VIctory-family Windows builds (.exe) | run directly | **cannot run natively**: needs Wine or Proton, which the owner ruled out | Lab | not started · not 1:1 | refused with a clear reason. Same fork has to exist as a native build |
| Build packs (Vilocity, nativ64, Sabre) | text files on GitHub | same files with a Linux program name where such a build exists | Lab | in progress | packs work on Linux: found, compiled, started. A pack can now be for Linux only: its launcher's settings, own shader preparation, save folder, key presses and Lua console are named in the text file. First Linux pack: nativ64 1.8.6 from its AppImage (2026-12-21: added, launcher asked for 70 settings, started, sampled). Whether the other projects have a Linux version is up to them |
| Rules for single builds from GitHub | text file, HTTPS | the same shared code | Lab | done | checked 2026-12-30 with made-up builds and files (`ltl selftest "rules for builds"`); no real rule is online yet |
| Reading a build's own launcher (captured settings) | asks the launcher (--playtest-plan), else runs its .cmd in a copy of the build with a stand-in for the game; else reads the script's text | runs its .sh in a copy of the build with a stand-in for the game; else reads the script's text | Lab | done | checked 2026-12-21 in a real run: play.sh picked (not build.sh), 2 settings and its arguments read, used for the run; the text reader is in the self-test |
| Compile from source (Rust, C++) | rustup, Microsoft's compiler | Rust from rust-lang.org into Tools (620 MB, checksum checked), and the PC's own C compiler; without one the Lab says what to install | Linux or driver | done | checked 2026-12-21 with a small Rust source: fetched, compiled, started, timed. No fork's own source tried yet |
| Build steps of packs (git apply, copy, cargo) | Packs.cs | same code; the PC's own Git (named when it is missing) | Lab | done | checked 2026-12-21 with a made-up pack that uses read, copy_dir, git_apply, cargo, copy_file and skip_if_exists; github_zip is the same download as adding from a link |
| Missing runtimes downloaded (get-runtimes.ps1) | PowerShell script of the build | not needed: the script fetches Windows files for Windows builds, and no Linux build ships one | Lab | done | the menu entry is not shown on Linux |
| Visual C++ runtime beside the game | copied DLL | **no such thing**: a native build uses the system's C library, whose version is checked before the start | Linux or driver | done · not 1:1 | nothing to copy for native programs. Before a start the build's libraries and the C library version it wants are checked, and what is missing is named |
| Shader cache folder per build | %LOCALAPPDATA% per build | XDG_CACHE_HOME and the driver's cache per build | Linux or driver | done | checked with a small Vulkan program |

## A test run, step by step

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Queue on disk, checked, refused files, pause, order | shared code | same code | Lab | done | warm-up and two timed runs with the test program; a stopped run done again |
| Preflight checks | BenchmarkPreflight.cs | same code | Lab | done | All 47 agent commands that only read ran without an error, 22 Dec 2026 |
| The person's game comes first; only the Lab's own programs are closed | job objects | a mark in every started program's environment | Lab | done | checked: nothing left over, nothing else touched |
| Uncapped runs (frame cap, V-sync, pacing off) | build switches | same switches | Lab | done | nativ64 and the test program run past the screen's rate; a run's -uncapped.txt says which settings did it, 2026-12-21 |
| Start with captured settings, own save copy, intro skipped | shared code | same code | Lab | done | nativ64: 70 settings of its launcher, the benchmark save turned into its own format in a copy, intro skipped, 2026-12-21 |
| Enter and Space through the start screens | posted to its window | X11: sent to its window only. Wayland: the desktop's virtual keyboard, with the game brought forward for the moment | Lab | done | checked on both |
| Focus handed back to the person; game kept on top | window calls | through the desktop (COSMIC's window protocols) | Lab | done · not 1:1 | handed back: checked on both. **On Wayland a game cannot be kept on top**: no desktop offers it; pictures and frame times do not need it |
| No controller reaches the game | xinput stand-in, SDL switch | SDL told to skip every controller | Lab | done | checked 2026-12-21: a run saw 0 controllers, with GUARD=0 it saw this PC's 1. A build that reads controllers without SDL is not covered |
| Compiling told from shader cache growth, CPU and disk | GameWatch, CacheWatch | same code; /proc and the cache's files | Linux or driver | done | told apart from the world in the test program's first run, absent in the next ones |
| In the world told from video memory, card use and picture | GameWatch | same code | Lab | done |  |
| The deck recognised in pictures | deck.cs | same code | Lab | done | recognised in nativ64 at 38 to 45 s, 2026-12-21; the reference pictures are carried in the Linux program (ShippedFiles.cs) |
| Timed run: every frame | PresentMon | the Lab's own Vulkan layer | Lab | done |  |
| Camera flight (route) and its clocks | ltl-route-bench.dll in the game, or the build's script host | a Lua script in the build's own console (a pack with flight=); otherwise the Lab's own flight add-on (libltl-flight.so, preloaded): bench.rs itself, served by a small Linux host for the game's script loop | Lab | done | the same route file, camera, clock, weather and result lines on both: the console flight says bench.rs in Lua (ScriptFlight.cs); the add-on is bench.rs itself. The add-on finds the game's program and its script loop by VISE's profiles (the same bytes the Windows add-on hooks), runs one turn a game frame (the game's own frame count) and calls the game's commands as VISE does. Flown in nativ64 2026-12-21 with its console not used (FLIGHT=lab): 31.7 fps against 32.2 by its console, the same streets; once a second it is checked that the flight's camera draws the picture (68 of 68). A build whose game program is not 1.0.2.1 needs VISE's profile of it, as on Windows |
| The locked tests: the same cars, people, lights, wind, clouds, time and weather in every run | LockedTest.cs, ltl-route-bench.dll | the same add-on code; linux_host.cpp makes the cars and people as VISE does | Lab | done | flown 2026-12-26 on the PC in nativ64: three whole passes, the same cars, people, drivers and far cars as Hustler 5 on Windows. PengVIn 2026-12-27. Runs in every build on Linux: a run counts when its own log proves the same; `LOCKED=1` tries again where two tries never reached the world. **Not flown in Sabre yet** |
| The flight through four places | FlightPlaces.cs, ltl-route-bench.dll | the same add-on code and route file | Lab | in progress | flown in the stand-in game (`tests/flight-linux.py`), **not in the real one on Linux yet** (the benchmark with the same kind of cars and people was, 2026-12-26). Offered in every build |
| Input reached the game while timed: run again | last-input time, front window | the desktop's idle clock (all input), front window | Lab | done |  |
| Game in front or behind, recorded | front window | the desktop's window list | Lab | done |  |
| Flat or broken picture, start screen, wrong cap: not counted | shared code | same code | Lab | done | checked 2026-12-21 with a flat picture. A wrong frame cap is the same shared rule |
| Redo when shaders were made; retry after an early close; set aside | shared code | same code | Lab | done | checked 2026-12-21: closed early, run again, set aside after two; shaders made while timed: not counted, run again, kept the second time |
| Stuck and frozen games ended | window answers? CPU | no new frames; CPU | Lab | done | a frozen game is closed after a minute and run once more: checked 2026-12-21. A game that stays in its menu is timed after 4 minutes by the shared rule, seen to be a menu and not counted: checked. The 5-minute "stuck on a menu" rule is shared code, only reached in camera flights: not tried. Whether a window answers is asked with X11's own ping; for a native Wayland game the rule for a game that does nothing applies. 22 Dec 2026: a game that never opens a window is closed after 5 minutes and told as that; one that is missing is told at once |
| Pictures every few seconds | Windows Graphics Capture | X11, or the desktop's capture of one window | Lab | done | also while covered; 60 ms, no fps lost (checked) |
| Keeps the PC awake | SetThreadExecutionState | org.freedesktop.ScreenSaver Inhibit and systemd-inhibit; during Play too, on both | Linux or driver | done |  |
| Window title readings (draws, ms/frame) | window title | X11, or the desktop's window list | Lab | done |  |

## Frame timing (PresentMon numbers)

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Frame time of every frame, median, 1% and 0.1% lows, stutters | PresentMon, from Windows' own events | the Lab's own Vulkan layer, inside the game | Lab | done | checked against MangoHud: 2942 frames one to one, median difference 0.0016 ms; no fps lost.same definition: time between presents. A different place of measuring, so Linux and Windows results never share a board |
| CPU busy and CPU wait per frame | PresentMon | the Lab's Vulkan layer: time outside and inside present, acquire and fence waits | Lab | done | same meaning, measured in the game: outside and inside the present call |
| Card busy, card wait, card latency per frame | PresentMon, driver events | the Lab's Vulkan layer: timestamps around each submit | Lab | done | **22 Dec 2026: the same meaning.** PresentMon's own description of MsGPUBusy is the time "at least one GPU engine is executing work from the target process": it leaves other programs' work out too |
| How a frame was shown (composed, independent flip, tearing) | PresentMon present mode | X11: the X server tells copied or passed on (PresentMode), Vulkan's present mode tells V-sync and tearing. Wayland: V-sync and tearing; the way to the screen is not told | Lab | done · not 1:1 | **other names than Windows'**: the X server and the desktop are two steps here, and only the first is told. Seen in a real run: X11: Copy, V-sync off, tearing allowed. Vulkan's present timing does not carry it |
| When a frame reached the screen; dropped frames; displayed time | PresentMon | Wayland: VK_EXT_present_timing in the Lab's layer. X11: the X server's own announcements, `MsUntilTaken` (the moment the desktop took the frame, up to one refresh before its light) | Lab | done | checked on a private 40 Hz screen: Wayland and X11 agree (36% of 62 fps never shown, 25.1 ms between shown frames). Not told on X11 where the server passes frames straight on (the owner's old AMD card under COSMIC): the columns are then left out |
| Click to photon and input latency | PresentMon | the X server's own times of keys, clicks and mouse movements (XInput 2), each given to the first frame begun after it, until the desktop takes that picture: MsAllInputUntilTaken, MsClickUntilTaken; NVIDIA Reflex' mark where a game gives one | Lab | done · not 1:1 | matched to PresentMon's own description: the earliest input since the frame before, and input of a picture never shown counts for the next one. Checked 21 Dec 2026 with the test game at 40 fps on a private screen: 60 keys and clicks sent, 60 read, and in the run compared one by one each reading lay inside the moment its input was sent. **Not the same**: under X11 it ends when the desktop takes the picture, up to one refresh before the light. A game with a Wayland window of its own has only the Reflex mark. Not yet seen with a person's real mouse. Only times are kept, never which key, and only while the game is in front 22 Dec 2026: looked at again. NVIDIA's Vulkan driver tells an X11 window only when its own work on a picture ended, no time of the screen (VK_EXT_present_timing: PRESENT_STAGE_QUEUE_OPERATIONS_END alone), so it stays |
| Generated frames told from real ones | PresentMon FrameType | the game's own latency marks (Reflex, VK_NV_low_latency2), read by the layer: FrameType and MsBetweenSimulationStart | Lab | done · not 1:1 | a build without Reflex: the shares and the build's log, as before on both systems; driver-made pictures (Smooth Motion) are seen by the driver alone. Checked with a test program that repeats 1, 2 and 4 pictures a frame, and in nativ64 2026-12-21 |
| Live rows for the overlay and the graph | PresentMon to stdout | the Lab layer's shared memory | Lab | done | starts with the game's first picture; a benchmark's own timing takes over from it; the overlay also reads the half minute before it was opened, so the average and the lows are there at once (on Windows they start when it is opened) |
| Frame capture cut to a flight's zones | performance counter | CLOCK_MONOTONIC in both files | Lab | done | 67.0 s cut out of a real flight in nativ64, 2026-12-21 |
| Raw file columns kept | PresentMon CSV | same names where the meaning is the same; others left out, never filled in | Lab | done | timer/linux/SPEC.md has the table |

## Card readings

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Load, power, temperature, clocks, memory, once a second (NVIDIA) | nvidia-smi | nvidia-smi (same program) | Linux or driver | done | read on the 5070 Ti |
| Deep readings: throttle reasons, PCIe, SM and video clocks | nvidia-smi | nvidia-smi / NVML | Linux or driver | done | checked 2026-12-21 in a DEEP=1 run: throttle reasons, PCIe link, SM and video clocks, encoder and decoder |
| AMD readings | ADL library | sysfs hwmon | Linux or driver | not counted | the old R5 430 gives only some (busy, clocks, memory; no power); a modern AMD card is not on this PC. A game's work and memory read from its usage lines, checked with lines this PC's AMD card wrote (21 Dec 2026), units read **Not counted (21 Dec 2026)**: no AMD or Intel card to test on, on Windows either; the code that is written stays. |
| Intel and other cards | Windows' graphics kernel | sysfs, fdinfo | Linux or driver | not counted | written 21 Dec 2026, from the kernel's documented files: a game's work and card memory from its usage lines (i915 render and local memory; units read), clock from gt_cur_freq_mhz (i915) or tile0/gt0/freq0/cur_freq (xe), watts from the energy counter. xe's work read in cycles (its share of the cycles that went by). Self-tested with the documented lines of i915 and xe. **Needs an Intel card** to check on real hardware **Not counted (21 Dec 2026)**: no AMD or Intel card to test on, on Windows either; the code that is written stays. |
| The card a game draws on | its video memory per card | open device files, nvidia-smi per program | Linux or driver | done | checked |
| The game's video memory | graphics kernel | nvidia-smi per program; fdinfo on AMD and Intel | Linux or driver | done | checked on NVIDIA |
| The game's card memory in PC RAM (shared) | graphics kernel | NVIDIA: the driver's own count for the game (VK_EXT_memory_budget), read by the Lab's layer. AMD and Intel: usage lines | Linux or driver | done | **AMD and Intel: read as on Windows** (21 Dec 2026): the PC memory a card holds for the game, from its usage lines (amdgpu gtt, Intel system0), into the same column as Windows' shared memory; checked against this PC's AMD card's real lines (192 MB in PC memory beside 233 MB on the card). **22 Dec 2026: measured on NVIDIA too**: the Lab's layer asks the driver once a second how much the game holds in each kind of memory (VK_EXT_memory_budget, the game's own count). The test game held 700 and 1500 MB in PC RAM and 706 and 1506 were read; same column as on Windows |
| Card use split into 3D, copy, compute | engine counters | AMD and Intel: fdinfo per engine. NVIDIA: the Lab's layer, by queue | Linux or driver | done | its Linux driver names no copy or compute engine (NVML's performance metrics and `nvidia-smi pmon` checked on this 5070 Ti). Instead the Lab's card timer times the work by queue: checked 21 Dec 2026 in nativ64 with HOOK=2, it showed async compute (2.3 ms a frame), copies (2.3 ms), ray tracing builds on the compute queue (1.5 ms) beside the drawing. Only in runs that read the card in detail. AMD and Intel: fdinfo per engine **22 Dec 2026: measured on NVIDIA in every timed run**: the layer's stamps know which queue each piece of work ran on, so the game's drawing, compute and copying are counted once a second, the game's own share as on Windows. Against the test game's own stamps: copying 69.3 and 69.5%, compute 99.8 and 99.8%; no fps lost at 7,700 fps. In nativ64 (22 Dec 2026): drawing 86%, compute 12% (the card timer's own sum of the same work, overlaps counted twice: 13.9%), copying 0%: its copies run on the drawing and compute queues, which Windows' copy counter leaves out as well |
| Send games to the fast card | Windows' setting per program | Vulkan driver and device chosen at every start | Linux or driver | done | checked: 5070 Ti only |
| Driver shader cache size | folders | the driver's cache folders per build | Linux or driver | done |  |

## PC readings while timed

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| CPU use, per logical CPU, clock | performance counters | /proc/stat, cpufreq | Linux or driver | done |  |
| Game CPU, threads, busiest thread, handles, RAM, disk | counters, process calls | /proc/<pid> | Linux or driver | done | handles = open files on Linux |
| Driver work (DPC) and interrupts | counters | softirq and irq time | Linux or driver | done · not 1:1 | **nearest equivalent**: softirq is Linux's deferred interrupt work |
| Context switches, page faults, disk busy and queue | counters | /proc/stat, vmstat, diskstats | Linux or driver | done |  |
| Page file use, standby and modified pages | counters | swap, page cache, dirty pages | Linux or driver | done | same idea, Linux names |
| Committed memory against the limit | commit charge | used memory and swap, plus memory pressure (PSI) | Linux or driver | done · not 1:1 | **not 1:1**: Linux hands out more than it has and ends a program when it runs out, so the limit is RAM plus swap and "in use" is what cannot simply be dropped. Since 21 Dec 2026 each memory row also keeps Linux' own pressure figure (how much of 10 s programs waited for memory); 10% or more is pointed out in the analysis as a RAM shortage. Self-checked, and the analysis tried with a made-up shortage |
| Threads waiting for a CPU | processor queue length | /proc/loadavg running count, PSI | Linux or driver | done |  |
| What each thread waits for | wait reasons, about ten times a second | /proc state and wchan, plus the kernel's switch events (perf_event_open) | Linux or driver | done · not 1:1 | **names differ**: Linux says which kernel call a thread sleeps in, not Windows' reason list; the Lab sorts them into the same columns (running, wanting a CPU, lock held by another thread, other). Checked 21 Dec 2026 in nativ64 runs: every thread checked about 800 times while timed, shown in the analysis and its chart **22 Dec 2026**: sorted further, as Windows' groups: a graphics driver or disk, another program's answer, a worker with an empty queue, memory, and threads that had just woken |
| Hardware list (CPU, card, RAM, board, display, drive) | WMI | /proc, DMI, sysfs, EDID | Linux or driver | done |  |
| HAGS, Game Mode, power plan, virtualization security | registry | power profile and governor; kernel, compositor, CPU mitigations, huge pages | Linux or driver | done · not 1:1 | HAGS, Windows' Game Mode and VBS **do not exist** on Linux. What can change fps here is recorded and shown on This PC instead: power profile, CPU governor and its energy choice, Feral's GameMode, huge pages, swap, the desktop, and (21 Dec 2026) the kernel's CPU guards against Spectre, Linux' nearest to VBS. Checked on This PC with this PC's values |
| Last system update, driver date | registry | the package log, NVIDIA's own version file; Mesa: its file's day | Linux or driver | done | self-test and this PC, 2026-12-21; other distributions than Debian's family tell only the day |

## Recordings and captures

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Recording of the timed run (WPR) | wpr.exe, .etl | the Lab's own recorder (perf_event_open) for the whole run, on a board of its own | Linux or driver | done | checked: 67 s made 774 MB, 499 fps against 501 without. The file opens in perf, Hotspot and Firefox' profiler |
| Recording after the timing (AFTER=1) | wpr.exe | the same recorder, 10 s after the timing | Lab | done | checked in a real run: 103 MB; its CPU, waits and owner parts are in the analysis |
| Where the CPU time went, whose code | xperf | the Lab's own recorder (timer/linux/ltl-recorder.c), read by PerfData.cs | Lab | done | checked on recordings of the test game and of a busy test program |
| Slowest code by name | .pdb | the program's own list of functions (ELF), or the .debug file beside it | Lab | done | needs a build that ships its symbols, as on Windows; checked with a program that has them |
| Thread waits, wake-ups, who took the CPU, busiest locks | context switch events | sched_switch and sched_waking with call stacks, from the recorder | Lab | done | checked with a program whose locks, sleeps, job hand-overs and file reads are known: places, times and counts agree. A lock is named by its Linux call (pthread_mutex_lock, pthread_cond_wait ...) |
| Files read while playing | disk events | the read calls and the pages that came from the disk, from the recorder | Linux or driver | done | checked: the test program's file, count and MB. Files the game maps are counted too, without a time (Linux does not tell it) |
| VirtualAlloc / RAM traces | WPR profiles | the memory calls (mmap, munmap, mprotect, mremap, brk) with call stacks, from the recorder | Linux or driver | done | checked with a program whose use is known: every place and every MB agree. The analysis lists who holds the memory. Which pages were touched (ReferenceSet, ResidentSet, Pool; off by default on Windows too) is not recorded |
| WPR CSV export | tracerpt | the recording as .csv, written by the Lab | Lab | done | checked: one line an event, 6.6 million for 67 s |
| PIX timing capture (PIX=1) | taken out | taken out on both systems | Lab, optional extra | done | **removed on both, 21 Dec 2026**: each capture made the build compile its shaders again (hours). `PIX=1` is refused on both; old runs keep their numbers |
| PIX graphics capture (PIXGPU=1) | taken out | taken out on both systems | optional | done | **removed on both, 21 Dec 2026**, with the PIX timing capture; `PIXGPU=1` is refused on both |
| Radeon GPU Profiler (RGP=1) | AMD's tool suite | AMD's tool suite for Linux | optional | not counted | works with AMD cards RX 5000 and newer; none here to check with **Not counted (21 Dec 2026)**: no AMD or Intel card to test on, on Windows either; the code that is written stays. |
| Open a capture in its program (WPA, RGP) | WPA, RGP | the Lab's own timeline page; optional: Hotspot, RGP | optional | done · not 1:1 | A Linux recording opens in Hotspot when it is on the PC. **With nothing installed**, the Lab writes the game's samples beside the recording as text in `perf script`'s layout and opens Firefox' profiler (profiler.firefox.com), which reads the file in the browser and sends nothing; checked on a real recording (5,170 samples with call stacks and function names in 2.3 s). The AMD half (RGP) is its own row **22 Dec 2026: one click.** The page fetches the text from this PC itself (127.0.0.1, one address nobody can guess, only for that site, once); a Chromium browser asks once whether the page may reach this PC. Checked with a real recording in a browser of its own: the call tree came up. Not 1:1: another program than WPA |
| Storage limit for recordings | Captures.cs | same code | Lab | done | command works on Linux |
| NVIDIA driver recording (Nsight Systems) | taken out | stays out | Lab | done | not in the Windows version either |

## Inside the game: hook, card timer, crashes, heap

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| The Lab hook, frames and shader state (LTL_HOOK) | shared memory Local\\LTL-… | POSIX shared memory /dev/shm/LTL-…, same layout | Lab | done | the Lab reads the same block on both. For a build without the hook the Lab tells it itself (hook/SPEC.md, "On Linux without the hook"): frames shown from its card timer, the game's own frames and menu/world from the game's render phases (its add-on), shaders being made from the pipelines the game makes. Checked in nativ64 2026-12-21: 31.1 game frames and 31.9 shown a second in the world |
| The hook's detail: passes, jobs | same block | same block | Lab | done · not 1:1 | **From the Lab's side, with nothing in the build** (checked 2026-12-21 in nativ64, HOOK=2): the card's time by the game's own render phase (the Lab's add-on tells the card timer which phase each thread records, and the card's work recorded in it is stamped as that phase's: 49 phases in nativ64), by kind of work and by the game's debug labels (one frame in four); CPU jobs as the title's recording of each render phase ("title records phase 35: g-buffer"), as larp-family builds name it. Not told: a build's own named jobs and messages, which are the build's code, not the game's: there is no map of them to find from outside (each thread's CPU time is, by the Lab's recorder). Cost in nativ64, five flights each taking turns: 31.9 fps with it against 32.5 without (medians 31.7 and 31.8; run to run 31.4 to 34.3) |
| Card timer in any build: work by pass, sizes, ray tracing, memory by kind, shaders built, waits, stutters | library put into the game, D3D12 hooks | a Vulkan layer of the Lab (timer/linux/ltl-cardtimer.cpp) with the same report | Lab | done · not 1:1 | **names can differ**: Vulkan has other work kinds than D3D12, mapped where the meaning is the same. Checked in real Lab runs of the test game on the RTX 2026-12-21. Not tried on AMD Checked in nativ64 with HOOK=2, 21 Dec 2026 |
| Card timer leaves the board unchanged | measured: no fps cost | measured with and without it | Lab | done | Lab runs of the test game, HOOK=0: with 1147.8 and 1155.1 fps, without 1153.3 and 1155.1; read in detail 1147.7. The difference is no bigger than between two equal runs |
| The build's own pass timer (CARDTIMES=1) | build switch | same switch where the native build has it | Lab | done · not 1:1 | VIctory's and its forks' own timer: no such build runs on Linux. Asked of another build (nativ64, 21 Dec 2026), the run says it is left out and is not put on the Card times list, on both systems |
| Why it closed: exception and module | event log | exit signal; the kernel's line with the library it was in | Linux or driver | done | read without extra rights |
| Display driver reset | event log (nvlddmkm) | kernel log: NVIDIA Xid, amdgpu reset | Linux or driver | done | read without extra rights; a real fault on the RTX gave Xid 13 and 109 in the kernel log, 2026-12-21. AMD's lines only checked with samples |
| Out of memory | event log | kernel OOM lines, systemd-oomd | Linux or driver | done | checked 2026-12-21: a program that uses up its memory is ended by Linux, and the Lab's record says so with the kernel's own line, the exit code and the program's last lines |
| What the card was doing at a crash (DRED breadcrumbs) | Windows' DRED | the Lab's Vulkan layer: step markers written by the card (VK_AMD_buffer_marker) and VK_EXT_device_fault | Lab, optional extra | done · not 1:1 | **DRED is D3D12 only**; the closest Vulkan facts: the steps done, the step it was on, the ones before it, and the address the card should not have touched. Checked with a real fault on the RTX 2026-12-21. Aftermath is not needed for it |
| Crash dump kept | WER | the Lab's own small dump: while Linux writes a crashed program's memory it holds the program still, and the Lab reads its threads, stacks and list of loaded files then. Without it: the system's dump up to 300 MB | Lab | done · not 1:1 | checked 2026-12-21 with a program of 3 GB and 21 threads (SIGSEGV, SIGABRT): a 0.4 MB dump, opened in gdb with the full call stack. With nativ64 (11 GB, 113 threads), which catches its own crash: no dump can be taken, the record quotes its own report and names the cause, exit code 139 kept. Nothing to install |
| Crash record, build log's last lines, likely cause | Crash.cs | same code | Lab | done |  |
| NVIDIA shader heap (0x001ABC0F), nvprofile / remove | driver profile through NVAPI | **not needed and not possible**: it is a D3D12 driver setting, native builds use Vulkan descriptor heaps | Lab | done · not 1:1 | the Lab says "skip" and why |

## Helper with administrator rights

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| One prompt per session for the helper | UAC | the system's own question (pkexec), asked before the run, and only when a recording is wanted | Linux or driver | done | timing, card readings and crash records need no rights on Linux. This PC gives the rights without asking, so the question itself has not been seen |
| Frame timing jobs: time, time_end, cancel, live, live_stop | PresentMon in the helper | in the Lab itself (its layer) | Lab | done | all of them |
| Recorder jobs: wpr, kill | helper | start, name the game, stop, cancel: jobs of the recorder's administrator part | Linux or driver | done | PIX was taken out of both (21 Dec 2026); closing a game needs no such rights |
| Only signed tools are run | Authenticode | **no such signatures**: tools come from the system's packages, or are checked against a pinned SHA-256 | Lab | done · not 1:1 | Linux programs carry **no such signatures**, so the rule is kept another way: on Linux the Lab's frame timer and recorder are its own, nvidia-smi comes with the driver, Hotspot and rustup from the system's own packages, and anything it downloads (Rust's installer and compilers) is kept only when it matches the checksum its maker publishes; one without a published checksum is not downloaded. Self-tested 21 Dec 2026 (wrong checksum, none, right one) |

## Updates, bug reports, analytics, community

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Update check | GitHub releases | same code | Lab | done | `check_update` answers on Linux |
| Update with one click, checked and swapped in | Update.cs | same code; `build-linux.sh` makes the release's .tar.gz | Lab | done | checking, swapping and restarting checked with a local file; the release file made by build-linux.sh (43 MB) unpacked into an empty folder starts on its own, carries its own files (deck pictures, routes, card names, the Vulkan layer) and says its version where the updater reads it. The build workflow now makes it beside the Windows one. Putting it on a release (and the 3.0 version number) is the owner's step |
| Go back to the version before an update | GoBack.cs, WayBack.cs; the kept program is `Leonida Test Lab (go back to X).exe` | same code; `leonida-test-lab (go back to X)` | Lab | done | checked 30 Dec 2026 with real programs and a pretend GitHub: from the menu, a new program that is dead, one that crashes at the start (its changed list is put back), the kept program opened by hand, and an update from a version that kept nothing (downloaded again). Windows is only compiled, not tried yet |
| Lab 2.0.x to 3.0 | its updater refuses 3.0's program | opens a 2.0 Lab folder as it is: settings, saves, packs and engines list kept | Lab | done | checked 21 Dec 2026: a copy of a Windows 2.0.12 Lab folder (its Settings.txt, App, saves, mods) opened in the Linux app with no change but its settings' order; the shared engines list was left as it was, and its packs were checked for GitHub's newer copy. Windows' own updater still needs a step in between to take 3.0's program (a Windows matter) |
| Bug button, bug and request form, recent logs, preview | ReportWindows.cs, relay | Avalonia window on the same shared code, same relay | Lab | done | the form opens and shows what would be sent. Sent on 21 Dec 2026 from the Linux app, on a private screen with no network but a stand-in relay on this PC (ReportRelay=http://127.0.0.1:…): the form's Send gave "Thanks, it's sent" with the issue number, and the stand-in got the title, message, card, driver, system name and logs, no user name or folders; an automatic settings report went out the same way. Nothing was sent to the real relay |
| Automatic bug reports, scrubbed, at most 5 a day, See reports | BugReport.cs | same code; Linux paths and names scrubbed too | Lab | done | checked 2026-12-21 in a copy with no network and a pretend relay on the PC itself: a crash is queued, sent and filed, with no path or name in it. The scrubber missed Linux paths after a colon, after file:// and starting at ~: fixed, with checks. Nothing was sent to the real relay |
| First-start questions (reports, stats) | WPF | Avalonia window on the same shared code | Lab | done | checked 2026-12-21 in a sealed copy without network: game folder, then the question; every answer is kept, closing it asks again next time, nothing asked twice |
| Anonymous stats (opt in) | relay | same code; every event says its system | Lab | done | every event says its system, and the relay keeps it (online since 22 Dec 2026). Sending was tried from Linux to a stand-in relay on this PC, where a Play session's stats arrived with system=linux and passed the relay's own check; no stats were sent to the real one, as test copies never send |
| Diagnostic bundle (review, Save ZIP) | DiagnosticBundle.cs | same code | Lab | done | checked 2026-12-21: opened from a run's page, saved as .zip, no path or user name in it (Linux paths are taken out from any folder) |
| Share benchmark results; community board; fairness rules | Community.cs, relay | same rules; the system is part of every setup, so Linux and Windows rows never share a board; the Lab shows its own system's rows | Lab | done | code done 21 Dec 2026 and tested (relay: node test.mjs; Lab: self-tests; website: a copy on this PC with a made-up board, the switch shows each system's rows only). **Not online**: deploying the relay and its migration is the owner's step. Sent on 21 Dec 2026 from a copy of a Linux Lab with no network but a stand-in relay on this PC (ReportRelay=http://127.0.0.1:…): two nativ64 results went out with system=linux; the relay's own check took the 20 s one and refused the 15 s one, so the Lab now keeps runs under 20 s off the board itself (both systems) **One command puts it online**: `sh tools/report-relay/put-online.sh` (the owner's step, signed in to Cloudflare; the website goes online with the push to main) **Online since 21 Dec 2026:** 12 runs of nativ64 shared from Linux, their numbers on the board are the Lab's, Windows rows unchanged, and /board without ?systems=all still gives old Labs the Windows rows alone |
| Community board on the website | site/ | a Windows / Linux switch over every page | Lab | done | online since 22 Dec 2026: the switch shows one system's results at a time, never the two ranked together; the first Linux rows are nativ64's 12 runs. The Lab's own Community tab has no such switch: each Lab shows its own system's rows |

## Agent commands

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Every command over MCP and on the command line | `"Leonida Test Lab.exe" agent` | `ltl`, `ltl mcp` | Lab | done | all 45 that read called both ways with the same answers, 2026-12-21; those that change something: queue, cancel, prioritize, set_tool used in real work, the rest is shared code |
| `queue_ab` | agent command | `ltl queue_ab` | Lab | done |  |
| `ab_summary` | agent command | `ltl ab_summary` | Lab | done |  |
| `trial_test` | agent command | `ltl trial_test` | Lab | done | self-checked, not yet flown on either system |
| `same_runs` | agent command | `ltl same_runs` | Lab | done | only a flight that writes its seconds down tells the screen |
| `memory_from_start` | agent command | `ltl memory_from_start` | Lab | done | Linux: from /proc |
| `pc_turn` | agent command | `ltl pc_turn` | Lab | done |  |
| `crash_info` | agent command | `ltl crash_info` | Lab | done |  |
| `try_version` | agent command | `ltl try_version` | Lab | done | Linux: runs the test with `ltl run`; self-checks tried 2026-12-24, its test not yet |
| `full_check` | agent command | `ltl full_check` | Lab | in progress | tried 2026-12-24 in the cloud without a build: 14 of 14; with a build not yet on either system. The window coming to the front is told on Windows only |
| `lab_window` | agent command | `ltl lab_window` | Lab | in progress | tried 2026-12-24. Staying behind the person's windows is the Lab's own work on Windows; on Linux the desktop decides |
| `shader_jobs` | agent command | `ltl shader_jobs` | Lab | in progress | tried 2026-12-24 with two made-up builds: low priority, paused for a timed job, gone on, both made |
| `lab_guide` | agent command | `ltl lab_guide` | Lab | done | AGENTS.md has a part about Linux and comes in the download |
| `preflight` | agent command | `ltl preflight` | Lab | done |  |
| `lab_status` | agent command | `ltl lab_status` | Lab | done |  |
| `list_builds` | agent command | `ltl list_builds` | Lab | done |  |
| `route_leaderboard` | agent command | `ltl route_leaderboard` | Lab | done | answer read: the flights on the board, by route |
| `leaderboard` | agent command | `ltl leaderboard` | Lab | done |  |
| `list_runs` | agent command | `ltl list_runs` | Lab | done |  |
| `get_run` | agent command | `ltl get_run` | Lab | done |  |
| `get_frame_detail` | agent command | `ltl get_frame_detail` | Lab | done |  |
| `compare` | agent command | `ltl compare` | Lab | done |  |
| `get_analysis` | agent command | `ltl get_analysis` | Lab | done |  |
| `get_play_log` | agent command | `ltl get_play_log` | Lab | done | read after playing the test game from the window |
| `get_report` | agent command | `ltl get_report` | Lab | done |  |
| `read_log` | agent command | `ltl read_log` | Lab | done |  |
| `queue_benchmark` | agent command | `ltl queue_benchmark` | Lab | done |  |
| `kept_downloads` | agent command | `ltl kept_downloads` | Lab | done | self-check: a build added from a packed file, deleted, put back from the kept one |
| `add_build` | agent command | `ltl add_build` | Lab | done | a Linux program outside the Builds folder: added, and in the BUILD menu |
| `benchmark_preflight` | agent command | `ltl benchmark_preflight` | Lab | done |  |
| `baseline_watch` | agent command | `ltl baseline_watch` | Lab | done |  |
| `queue_test` | agent command | `ltl queue_test` | Lab | done |  |
| `explore_setting` | agent command | `ltl explore_setting` | Lab | done |  |
| `explore_result` | agent command | `ltl explore_result` | Lab | done | answer read: names the card as the limit when half the work gives 87% more fps |
| `bottleneck_test` | agent command | `ltl bottleneck_test` | Lab | done |  |
| `best_of_builds` | agent command | `ltl best_of_builds` | Lab | done | answer read, on real Linux runs |
| `port_queue` | agent command | `ltl port_queue` | Lab | done | answer read, on real Linux runs |
| `unclaimed_hot_spots` | agent command | the functions come from the Lab's recorder | Lab | done | tried on three small made-up forks: the changed function and the unclaimed one are told apart |
| `ram_breakdown` | agent command | `ltl ram_breakdown` | Lab | done | the card's data in PC RAM is not told by NVIDIA's driver: left empty |
| `update_changes` | agent command | `ltl update_changes` | Lab | done | answer read, on real Linux runs |
| `check_frame_generation` | agent command | `ltl check_frame_generation` | Lab | done |  |
| `guard` | agent command | `ltl guard` | Lab | done |  |
| `why` | agent command | `ltl why` | Lab | done |  |
| `read_recording` | agent command | the Lab's own recorder (timer/linux/ltl-recorder.c), read by PerfData.cs | Lab | done | answer and analysis read |
| `builds_inside` | agent command | `ltl builds_inside` | Lab | done | a Linux library tells its version by its file name |
| `recordings_storage` | agent command | `ltl recordings_storage` | Lab | done |  |
| `note_run` | agent command | `ltl note_run` | Lab | done |  |
| `export_run` | agent command | `ltl export_run` | Lab | done |  |
| `open_capture` | agent command | opens a Linux recording in Hotspot, or says where the file is when Hotspot is not here | Lab | done | opens a Linux recording in Hotspot, or without it as text in Firefox' profiler in the browser |
| `wait_for_runs` | agent command | `ltl wait_for_runs` | Lab | done |  |
| `cancel_queued` | agent command | `ltl cancel_queued` | Lab | done |  |
| `pause_queue` | agent command | `ltl pause_queue` | Lab | done |  |
| `build_settings_study` | agent command | `ltl build_settings_study` | Lab | done |  |
| `settings_check` | agent command | `ltl settings_check` | Lab | done | answer read on a real build's log |
| `skip_run` | agent command | `ltl skip_run` | Lab | done | needs the window, as on Windows |
| `start_tests` | agent command | `ltl start_tests` | Lab | done | needs the window, as on Windows |
| `play` | agent command | `ltl play` | Lab | done | started the test game through the open window; the queue waited |
| `select_build` | agent command | `ltl select_build` | Lab | done | needs the window, as on Windows |
| `build_settings` | agent command | `ltl build_settings` | Lab | done | settings and their comments found in a build's source |
| `get_events` | agent command | `ltl get_events` | Lab | done |  |
| `hook_read` | agent command | `ltl hook_read` | Lab | done | read live from the test game |
| `gpu_cards` | agent command | `ltl gpu_cards` | Lab | done |  |
| `fps_limit` | agent command | `ltl fps_limit` | Lab | done |  |
| `get_pc_info` | agent command | `ltl get_pc_info` | Lab | done |  |
| `get_picture` | agent command | `ltl get_picture` | Lab | done |  |
| `export_comparison` | agent command | `ltl export_comparison` | Lab | done |  |
| `list_comparisons` | agent command | `ltl list_comparisons` | Lab | done |  |
| `get_build` | agent command | `ltl get_build` | Lab | done |  |
| `requeue_run` | agent command | `ltl requeue_run` | Lab | done |  |
| `prioritize` | agent command | `ltl prioritize` | Lab | done |  |
| `what_differs` | agent command | `ltl what_differs` | Lab | done |  |
| `set_note` | agent command | `ltl set_note` | Lab | done |  |
| `community_share` | agent command | `ltl community_share` | Lab | done | the dry run only, in a copy with the network cut off: nothing was sent |
| `archive_setup` | agent command | `ltl archive_setup` | Lab | done |  |
| `benchmark_again` | agent command | `ltl benchmark_again` | Lab | done |  |
| `fair_ab_test` | agent command | `ltl fair_ab_test` | Lab | done |  |
| `background_check` | agent command | `ltl background_check` | Lab | done |  |
| `set_option` | agent command | `ltl set_option` | Lab | done |  |
| `list_tools` | agent command | `ltl list_tools` | Lab | done |  |
| `set_tool` | agent command | `ltl set_tool` | Lab | done | the recorder has one kind on Linux, and it says so |
| `get_tool` | agent command | says where a tool is or how it is got | Lab | done | nothing on Linux needs an installer: the frame timer and recorder come with the Lab, nvidia-smi with the driver |
| `open_tool_page` | agent command | xdg-open | Lab | done | shared code, starts on Linux; to be checked with a real Linux run |
| `check_update` | agent command | `ltl check_update` | Lab | done |  |
| `get_settings` | agent command | `ltl get_settings` | Lab | done |  |
| `list_engines` | agent command | `ltl list_engines` | Lab | done |  |
| `list_packs` | agent command | `ltl list_packs` | Lab | done |  |
| `set_game_folder` | agent command | `ltl set_game_folder` | Lab | done |  |
| `show_to_user` | agent command | xdg-open | Lab | done | folders, report and recordings |
| Window requests (compare, tab, open, picture, click, slider, close, restart, analyze) | files read by the window | same files, Avalonia | Lab | done | tab, open, close, select, click, picture, analyze, play, restart and clickable answered 2026-12-21; compare's own page checked by mouse |

## Queue keys (kinds of run)

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| REPO PREBUILT EXE ARGS EXTERNAL MAXSECONDS TIMED WHY FROM KIND RUN | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | run with the test program |
| FETCH AUTO PACK_OK | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | checked 2026-12-21 with a link and a pack |
| FETCH_OK | SetUp.cs (Runner.MadeWhole) | same code | Lab | done | checked by the shared checks; tried on Windows 2026-12-30 with a Hustler build whose own tool fetches its parts. No Linux build has such a tool so far |
| FEATURES COMPILE TARGET BUILD_ONLY PORTABLE_CPP MINIMAL_CPP GET | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done · not 1:1 | COMPILE checked 2026-12-21; FEATURES, TARGET and BUILD_ONLY are the same code on both. The two C++ keys are about **Microsoft's compiler only**: given on Linux, the run says they change nothing there (the system's C compiler is used). GET has only its retired value, refused on both |
| LAUNCHER HOME PRELOAD PRELOAD_MINUTES PRELOAD_SETTINGS PREPARE PREP | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done · not 1:1 | LAUNCHER=1, HOME=lab and PREP=0 in every nativ64 run of 2026-12-21; PREPARE=1 checked 2026-12-21 (the build added, its launcher read, no run). **PRELOAD, PRELOAD_MINUTES, PRELOAD_SETTINGS are VIctory's own `victory preload`**, which no Linux build has: for another kind of build the run now says so and leaves it out (checked with nativ64), on both systems; its pack's own prepare step runs instead |
| ROUTE | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | virage-downtown-60s flown in nativ64, compared with Windows, 2026-12-21 |
| PHASES | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | PHASES=0 leaves the Lab's add-on out of a Linux run (it times the game's render phases for the hook's detail); nothing on Windows, where a build carries the hook itself |
| FLIGHT=lab | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | flies with the Lab's own add-on even in a build with its own console or script host; on Windows the add-on is the only flight there is, so it changes nothing there |
| TRIAL TRIAL_STOP ADDON | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | ADDON is a .dll on Windows, a .so on Linux; self-checked, not yet flown |
| RETRY REDO TOUCHED | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | checked 2026-12-21 |
| PRESS ENTERFROM GUARD ONTOP INPUT_SCRIPT | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | see keys and controller. Checked on nativ64 21 Dec 2026: ENTERFROM=20, the first Enter in its window at 20 s (before, a build pressed in its window was pressed from 8 s whatever ENTERFROM said, on both systems: fixed); GUARD=0, the run done and its result saying controllers could reach the game; ONTOP=0, the run done without keeping the game above. INPUT_SCRIPT is handed to a build under its own prefix, as on Windows (a VIctory-family switch: nativ64 has none) |
| OWNWAY | OwnWayIn.cs, GameMemory.cs | same code | Lab | done | tried in nativ64 on 26 Dec 2026, in tests and in Play |
| DEEP NVSMI TOOLS | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | checked on nativ64 21 Dec 2026: NVSMI=0 (no card readings, its tools file says off by the queue file), TOOLS=0 (Settings' tools not used), DEEP=1 (every nvidia-smi field 10 times a second, its own Deep leaderboard). DEEP's diagnostics copy is built only for builds made from source here (FEATURES=diagnostics), as on Windows |
| VIDEO | Film.cs: FFmpeg's gfxcapture, which is Windows' own window capture | the run goes on without its video and says so; the tick in the Benchmark window is hidden | - | not started | a video made on Windows, or one named by hand in video.txt, plays on both |
| WPR WPR_CSV AFTER PIX PIXGPU RGP CARDTIMES | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | WPR, WPR_CSV and AFTER: the Linux recorder (done, see recordings). PIX, PIXGPU: refused on both since 21 Dec 2026. CARDTIMES: the same rule on both (left out of builds without the timer). RGP: not counted, no AMD card to test on (see Radeon GPU Profiler) |
| HOOK TIMER DRED GPUCRASHTEST | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | HOOK and TIMER in real runs; GPUCRASHTEST=25 tried 2026-12-21: the game is told its card is lost, the run's crash record says so with the step, run once more before timing as on Windows; DRED=0 leaves the trail out |
| READINGS OVERLAY | RunnerMeasure.cs, QueueCheck.cs | same code | Lab | done | leave out the readings of the PC and the card, or the overlay, to measure what they cost |
| CAP COMMUNITY BOARD_WHY BENCHMARK_PRESET INI SHOWN | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | shared code. SHOWN: the name typed for a build that is added. CAP=keep checked on nativ64 21 Dec 2026: its 30 fps cap held (29.9 fps), only V-sync off added. BOARD_WHY is kept with the run. COMMUNITY: 12 nativ64 runs sent with it, 21 Dec 2026; INI checked 21 Dec 2026 in Lab runs of the test game, which now reads a settings.ini: the save said frame_rate = 30 and its run held 30 fps; with INI=frame_rate = 40; motion_blur = off its run held 40 fps, the option was changed in its place and the new one added, and the benchmark save itself was unchanged. No real Linux build that reads one was tried |
| WHEN | Away.cs | same code | Lab | done | WHEN=now only matters while "Let agents test while I'm away" is on: on Linux by the desktop's notices of input (KDE, COSMIC), GNOME's clock or an X11 desktop's; not offered where none of them tells |
| SCREEN | none: a Windows test is shown on the main screen | the test fills the named screen (its connector), the picture still drawn at the size asked for, with black bars | Lab | done | new for Linux, for builds whose pack has `exact_screen`. The 12 counted nativ64 runs of 21 Dec 2026 were shown this way on a 1600x1200 screen: 2560x1440 in every log, bars above and below |
| NSYS NSYS_METRICS TRACY TRACY_ALLOC TRACY_GPU TRACY_PATCH CLEAN WORLDROWS PROFILE ENGINE NSYSDELAY UPROF REFERENCE VISUAL PRESENTMON | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | old keys: ignored or refused by the same code |
| Any other NAME_X=value, and the packs' prefixes | RunnerSteps.cs, QueueCheck.cs | same code | Lab | done | same check, self-tested |

## Settings window

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Mode (Simple, Advanced); game folder; PS5 game folder | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | Lab | done | changed, saved and kept over a restart 2026-12-21 |
| DefaultRuns, WarmUp, TimedSeconds, AbRounds, BusyCheck, DoneFlash, DoneSound | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | Lab | done | every one changed in the window, the program started again, and shown as saved: `press-everything.py --start kept`, 2026-12-21 |
| Compile; StraightIn; MinPlay, RestorePlay | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | Lab | done | as above: kept over a restart. What MinPlay does is in its own row |
| ToolOn.* and WprProfiles (tools in every run); CaptureBudgetGB; ArchiveDays | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | Lab | done | changed, saved and kept over a restart 2026-12-21 |
| Overlay, OverlayKey, OverlayHide, BenchOverlay | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | Lab | done | as above: kept over a restart |
| SendBugReports, ShareStats, ShareResults, See reports | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | Lab | done | the boxes save, with their question first; See reports opens. With them on, from Linux on 21 Dec 2026, to a stand-in relay on this PC with no other network: a bug report from the form and one automatic, two board results (system=linux) and a Play session's anonymous stats (system=linux, taken by the relay's own check). Nothing was ever sent to the real relay from Linux |
| Copy the AI setup | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | Lab | done | pressed 2026-12-21 |

## Analysis parts

| Feature | Windows | Linux | Comes from | Status | Notes |
|---|---|---|---|---|---|
| Busiest locks | Windows recording | the Lab's own recorder (timer/linux/ltl-recorder.c), read by PerfData.cs | Lab | done | checked with a program whose locks, sleeps, job hand-overs and file reads are known: places, times and counts agree |
| CPU counters | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| CPU, every logical CPU | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Data moved per frame (the build's own log) | run files | same code on the same files | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Disk | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Disk counters | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Everything the build's log counts | run files | same code on the same files | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Files the game read | Windows recording | the Lab's own recorder (timer/linux/ltl-recorder.c), read by PerfData.cs | Lab | done | checked with a program whose locks, sleeps, job hand-overs and file reads are known: places, times and counts agree |
| Memory the game asked for | in the recording itself (WPA) | the Lab's recorder | Lab | done | Linux only: Windows shows it in WPA |
| fps second by second | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Frame anatomy: one usual frame | PresentMon columns | the Lab's Vulkan layer | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Frame delivery: from drawn to on screen | PresentMon columns | the Lab's Vulkan layer | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Frame pacing | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Frames | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Frames: CPU against the card | PresentMon columns | the Lab's Vulkan layer | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Frame time by camera direction | run files | same code on the same files | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Frame times: how they are spread | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Graphics card | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Graphics card counters | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Hitch autopsy | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| How it was started | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| How the frames were shown | PresentMon columns | the Lab's Vulkan layer and the X server's Present events | Lab | done | frame hand-over (V-sync), tearing and whether the X server copied each frame. Wayland does not tell which way frames take, and the report says so |
| How the run got to the game | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Loading and the shader cache | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Loading breakdown | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Memory | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Memory counters | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Memory on the graphics card through the run | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Memory pressure | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Shaders being built | run files | same code on the same files | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Shaders compiled while timed | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Shortcuts the build took (fallback counter) | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Slowest code by name | Windows recording | the Lab's own recorder (timer/linux/ltl-recorder.c), read by PerfData.cs | Lab | done | checked with a program whose locks, sleeps, job hand-overs and file reads are known: places, times and counts agree |
| Slowest shaders to build | run files | same code on the same files | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Stutter rhythm | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Stutters and what happened in them (Lab's card timer) | the Lab's card timer | the Lab's Vulkan layer | Lab | done | real Lab run 2026-12-21: each stutter with the shaders built and memory made in it |
| The build's own CPU jobs (Lab hook) | the hook | the hook over /dev/shm | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| The build's warnings and errors | run files | same code on the same files | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| The card's time by the game's own passes (Lab hook) | the hook | the hook over /dev/shm | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| The game's threads | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| The game's threads by kind | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| The graphics card crashed | event log, DRED | see crash catcher | Lab | done | real Lab run with a real fault, 2026-12-21 |
| The picture (like for like?) | run files | same code on the same files | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| The same views twice | run files | same code on the same files | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| The worst frames (stutters) | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| This PC at the time | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Threads woken by a timer (lost wake-ups) | Windows recording | the Lab's own recorder (timer/linux/ltl-recorder.c), read by PerfData.cs | Lab | done | checked with a program whose locks, sleeps, job hand-overs and file reads are known: places, times and counts agree |
| Tracy capture | old runs only | same code, old runs only | Lab | done | Tracy was taken out |
| Tracy: marked sections | old runs only | same code, old runs only | Lab | done | Tracy was taken out |
| Tracy: the capture's own summary | old runs only | same code, old runs only | Lab | done | Tracy was taken out |
| Tracy: the graphics card's sections | old runs only | same code, old runs only | Lab | done | Tracy was taken out |
| Upload traffic: data loaded while timed | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| What the card was given (Lab's card timer) | the Lab's card timer | the Lab's Vulkan layer | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| What the game's threads wait for | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| What the stutter time was spent on | run files | same code on the same files | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Where a frame goes (the build's own log) | run files | same code on the same files | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Where the card's time goes: not known for this run | the card timer's log | same code, the Linux card timer's log | Lab | done | self-check with both logs; a real run without times has not been seen on Linux |
| Where the card's time goes, as the build tells it (Lab hook) | the hook | the hook over /dev/shm | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Where the card's time goes, pass by pass | the build's log | same code | Lab | done | needs a build whose log says it: a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Where the CPU time went (recorded after the timing) | Windows recording | the Lab's own recorder (timer/linux/ltl-recorder.c), read by PerfData.cs | Lab | done |  |
| Where the frame's time goes (PresentMon) | PresentMon columns | the Lab's Vulkan layer | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
| Whose code is it | Windows recording | the Lab's own recorder (timer/linux/ltl-recorder.c), read by PerfData.cs | Lab | done |  |
| Who the game's threads wait for | Windows recording | the Lab's own recorder (timer/linux/ltl-recorder.c), read by PerfData.cs | Lab | done | checked with a program whose locks, sleeps, job hand-overs and file reads are known: places, times and counts agree |
| Who took the CPU from the game | Windows recording | the Lab's own recorder (timer/linux/ltl-recorder.c), read by PerfData.cs | Lab | done | the kernel's own threads are grouped; the graphics card's and other devices' are named |
| Why it closed | event log, DRED | the kernel's log, the exit code and the card timer | Lab | done | a real card crash that hung the game, 2026-12-21: the cause, the step, Xid 13, and the next test ran on |
| Each part | the flight's own times and the frames | the same code | Lab | done | read 2026-12-26 on a whole five-part Linux run of the stand-in game; not yet on one of the real game |
| Where on the flight it stutters | the flight's own times and the frames | the same code | Lab | done | read 2026-12-26 on a whole five-part Linux run of the stand-in game; not yet on one of the real game |
| Why the card went hungry | PresentMon columns | the Lab's Vulkan layer | Lab | done | read on a real Linux run; a Windows run analysed here gives the Windows Lab's own numbers, part for part |
