# Linux and Windows: the parity checklist

The Lab on Linux has to do everything the Windows Lab does. This is the one list of what that is and how far it is.
Every row is done before 3.0. Update a row in the same commit as its code, then run `python3 tests/parity.py --write`,
which counts the rows below and fails when an agent command, queue key or analysis part in the code has no row here.

**339 rows: 36 done, 137 in progress, 166 not started. 24 cannot be exactly the same.**

- **done**: works on Linux and was checked on a real PC (or by the self-test, where that is enough).
- **in progress**: part of it works, or the code is there and has not been checked with a real run.
- **not started**: nothing on Linux yet. Asking for it says "not on Linux yet"; nothing is made up in its place.
- **not 1:1**: Linux cannot give exactly the same thing. The notes say why and what the closest true equivalent is. A number
  that means something else gets its own name, and a number that cannot be read stays empty.

Rules: no Wine or Proton. Nothing on Linux may cost more fps than the same thing on Windows, measured with and without it.
Linux and Windows results are never put on one board. Agent commands and analysis parts that only read a run's files are the
same code on both systems.

## Starting the Lab, folders and files

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| One program, no install, everything in its own folder | one .exe with .NET inside | one file with .NET inside; `ltl` today, the window later | in progress | `ltl` runs; the window does not exist yet |
| First start: asks for the game folder, then advanced mode | WPF dialogs | Avalonia window on the same shared code | not started |  |
| Settings.txt, Builds, Results, Cache, Presets, Community folders | Ltl.Core | same code | done | self-test runs on it |
| Keeping one Lab window per folder; closing it stops tests, a cut-off run goes back in the queue | named mutex, job objects | lock file; the run is recovered from `current-run.txt` by the shared code | not started |  |
| A Lab folder shared by both systems (dual boot) | not needed there | paths of the other system are understood when read; Settings.txt holds one game folder path | in progress | two paths in one Settings.txt is still open |
| Window heartbeat (tells agents that tests run) | window writes it every second | the window, or `ltl run` without a window | not started |  |
| Restart itself, with a newer program put in place | window request `restart` | same request; Linux can replace a program file while it runs | not started |  |
| Test copy marking (LTL TEST COPY) | title bar and taskbar | Avalonia window on the same shared code title | not started |  |
| Crash of the Lab itself: window-errors.txt with the last 20 buttons | Dispatcher hooks | Avalonia's own unhandled-exception hooks | not started |  |
| Self-test | `--selftest`, window checks included | `ltl selftest`; window checks come with the window | in progress | 106 shared checks pass on Linux |

## Window: frame, header and menus

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Own title bar: drag, minimize, maximize, close, resize, place remembered | WPF chrome, FrameApi.cs | Avalonia client-side frame | not started · not 1:1 | Wayland does not let a program choose or read its place on the screen: the size is remembered, the place **cannot** be |
| Mode switch Play / Benchmark | MainWindow.xaml | Avalonia window on the same shared code | not started |  |
| Search in the header (Find a build) | WPF | Avalonia window on the same shared code | not started |  |
| Command box: find a build, or type an action | Polish.cs | Avalonia window on the same shared code | not started |  |
| Toasts and small motions; off when the system turns animations off | Polish.cs, a Windows setting | Avalonia window on the same shared code; the desktop portal's reduced-motion setting | not started |  |
| Buttons: Run a test, Add build, Analysis, Results, Lab, More, Update, Settings, Report a bug | WPF | Avalonia window on the same shared code | not started |  |
| Results menu: open folder, copy report, open report, free up space | Explorer, Notepad, clipboard | xdg-open, Wayland clipboard | not started |  |
| More menu: Events, This PC, updates, what's new | WPF | Avalonia window on the same shared code | not started |  |
| Drop a folder, .zip, program or link on the window; paste a link | WPF drag and drop | Avalonia drag and drop | not started | to be checked on COSMIC |
| Folder and file pickers | Windows' folder window | the desktop's file chooser (portal) | not started |  |
| Taskbar: progress and blink when tests are done; a sound | FlashWindow, SystemSounds | a desktop notification and sound; window attention request | not started | Depends on COSMIC showing the request |
| Panel sizes and column widths remembered | Settings.txt | Avalonia window on the same shared code | not started |  |
| Message boxes in the Lab's look | Cleanup.cs | Avalonia window on the same shared code | not started |  |
| Own fonts and icons (Segoe UI, Segoe MDL2 glyphs) | part of Windows | a free font and icon set shipped inside the program | not started · not 1:1 | Segoe may not be shipped: text **will not** look exactly the same |

## Benchmark page

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Board table: a row per build, runs on a chevron, sort by column | Bench.cs | Avalonia window on the same shared code | not started |  |
| Leaderboards Series X and Series S, X / S switch, search per board | WPF | Avalonia window on the same shared code; ranking is shared code | not started |  |
| A board per set of capture tools | RunTools.cs | same code, Linux sets have boards of their own | in progress | sets done and checked; the switcher needs the window |
| Kind of test: deck spin and camera flight boards | WPF | Avalonia window on the same shared code | not started |  |
| Fair badge, noise, 1% low, REF, A/B marks | shared numbers, WPF | Avalonia window on the same shared code | not started |  |
| Archived setups shown or hidden; notes | shared data | Avalonia window on the same shared code | not started |  |
| Context menu: Analysis, Benchmark again, Compare as A/B, note, archive, share, open folder | WPF | Avalonia window on the same shared code | not started |  |
| Now running card: phase, live fps graph, progress, Skip, Pause | WPF, PresentMon live rows | Avalonia window on the same shared code, MangoHud's live log | not started |  |
| Queue: next tests, reorder, cancel, resume | WPF on shared queue | Avalonia window on the same shared code | not started |  |
| Recent tests by day; a page per test | Bench.cs | Avalonia window on the same shared code | not started |  |
| Tools under the board: frame times, bottleneck, fast vs smooth, memory over the run, progress over time, test conditions | Dash.cs, DeepUi.cs | Avalonia window on the same shared code | not started |  |
| Head to head A, B (and C) | Bench.cs | Avalonia window on the same shared code | not started |  |
| Run a test dialog: build, deck / flight, route, preset, name, console, runs, warm-up, WPR, WPR CSV, community test, extra settings | Benchmark.xaml | Avalonia window on the same shared code; the WPR ticks become the Linux recorder | not started |  |
| Save and pick benchmark presets | BenchmarkPreset.cs | same code | not started |  |
| Fair A/B test button | shared code | same code | not started |  |
| Busy programs warning before a benchmark | CPU times of processes | the same from /proc (`background_check`) | in progress | the command works |

## Compare, analysis, results and Lab windows

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Compare tab: A and B, pictures, frame time curve, fps by second, table, verdict; zoom and drag | Compare.cs | Avalonia window on the same shared code | not started |  |
| Compare pictures with a divider | Slider.cs | Avalonia window on the same shared code | not started |  |
| Picture viewer (zoom, drag); black bars cropped | Crop.cs | Avalonia window on the same shared code; cropping code moved to shared | not started |  |
| Share picture (copied and saved) | Share.cs, clipboard | Avalonia window on the same shared code, Wayland clipboard | not started |  |
| Copy as text; Export (Compare.md, compare.png) | shared code, Windows drawing | shared code, SkiaSharp drawing | in progress | export command runs on the same code; not checked with a real pair |
| What differs tab | shared code | same code | not started |  |
| Settings check tab | SettingsCheck.cs | same code | not started |  |
| Community tab: board sorted by any column | CommunityTab.cs | Avalonia window on the same shared code | not started |  |
| Events tab / window: one card per run, raw log | LabWindows.cs | Avalonia window on the same shared code | not started |  |
| This PC tab / window | PcFacts.cs | Avalonia window on the same shared code on LinuxPc.cs | in progress | the facts are done, the window is not |
| Analysis window: categories, live charts, Show all, open captures | AnalysisWindow.cs, ChartView.cs | Avalonia window on the same shared code | not started |  |
| Analysis summary page | AnalysisSummary.cs | Avalonia window on the same shared code | not started |  |
| Charts saved as pictures | GDI+ | SkiaSharp | done | self-test draws them |
| Report.md, results.csv, build.md, run.md, run.json, frames.md | shared code | same code | in progress | runs in the self-test; wording still names PresentMon and Windows |
| Free up space window | Cleanup.cs | Avalonia window on the same shared code on shared rules | not started |  |
| Tools window: every tool, licence, Get it, Use in every run | Tools.cs | the same list for Linux's tools | not started | today's list shows the Windows tools on Linux |

## Play page

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Library as cards or list, sort, filter chips, pins, notes, search | WPF | Avalonia window on the same shared code | not started |  |
| Play and Play with the build's own launcher settings | starts the .exe with captured settings | starts the native program | in progress | starting and ending are done and checked; no page yet |
| Your own save, never the benchmark's | copies and folders | same code | not started |  |
| Warm up shaders, with progress | the build's preload | the native build's own prepare step | not started |  |
| Advanced: every setting the build reads, search, add, reset; Extra settings, keys in game | PlaySettings.cs, reads the program's text | same code on ELF programs | not started |  |
| Picture shape (16:9, 4:3, wider add-on) | writes the add-on's ini | same files, if native builds carry the add-on | not started | depends on the build |
| Checks before Play (driver, memory, game files, heap) | PlayMore.cs | the same checks from Linux's readings | not started |  |
| Last played, total time, how sessions ended, session summary | PlayRecord.cs | same code | not started |  |
| Play log with scorecard | shared code | same code | not started |  |
| Minimize on Play, restore after | window calls | Avalonia; restore may only ask for attention | not started · not 1:1 | Wayland: a window **cannot** always bring itself to the front |
| Desktop shortcut that starts through the Lab | .lnk file | .desktop file | not started |  |
| Update badge and release notes of a build | GitHub | same code, plus git.gtahub.st where a build lives there | not started |  |
| Controller moves through the library (XInput, DualSense) | XInput, HID | evdev / SDL | not started | read only, as today |
| Helpers: NVIDIA shader heap apply / undo | driver profile through NVAPI | see "NVIDIA shader heap" | not started |  |
| Keep graphics pipelines, DRED toggle | build switches, Windows DRED | build switches; see crash catcher | not started |  |
| Overlay while playing: off, small, detailed, sections, colours of limits | own window over the game, PresentMon | a gamescope or layer-shell surface with the Lab's own panel, frames from the Lab's layer | not started | Must not change fps: to be measured |
| Overlay key (global) | RegisterHotKey | the desktop's global-shortcuts portal, or the key read by the overlay layer | not started | COSMIC's portal support to be checked |

## Adding and preparing builds

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Add a build from a link, .zip, folder or program | Fetch, unzip | same code; .tar.gz / .tar.zst / AppImage too; run permission set | not started | git.gtahub.st links to be added |
| Recognising a build's program | .exe names, or its text (`--execute`, `X_GAME_DIR`) | ELF programs by the same text | in progress | written, being tested |
| VIctory-family Windows builds (.exe) | run directly | **cannot run natively**: needs Wine or Proton, which Max ruled out | not started · not 1:1 | refused with a clear reason. Same fork has to exist as a native build |
| Build packs (XCL, ScarlettPort, Vilocity, AnyXboxX, Kelvaroq, PS5 ones) | text files on GitHub | same files with a Linux program name where such a build exists | not started | the pack file needs a Linux part |
| Reading a build's own launcher (captured settings) | runs .cmd / .ps1 once | runs its .sh or launcher once, or reads its settings files | not started |  |
| Compile from source (Rust, C++) | rustup, Microsoft's compiler | rustup and the system's gcc or clang | not started |  |
| Build steps of packs (git apply, copy, cargo) | Packs.cs | same code, Linux's git | not started |  |
| Missing runtimes downloaded (get-runtimes.ps1) | PowerShell script of the build | nothing to do for a self-contained build; else its own .sh | not started |  |
| Visual C++ runtime beside the game | copied DLL | **no such thing**: a native build uses the system's C library, whose version is checked before the start | in progress · not 1:1 | skipped for native programs; the version check is not written |
| Shader cache folder per build | %LOCALAPPDATA% per build | XDG_CACHE_HOME and the driver's cache per build | done | checked with a small Vulkan program |

## A test run, step by step

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Queue on disk, checked, refused files, pause, order | shared code | same code | in progress | gate opened, first full run is next |
| Preflight checks | BenchmarkPreflight.cs | same code | in progress | Linux part written, being tested |
| The person's game comes first; only the Lab's own programs are closed | job objects | a mark in every started program's environment | done | checked: nothing left over, nothing else touched |
| Uncapped runs (frame cap, V-sync, pacing off) | build switches | same switches | not started | the compositor must also let frames through uncapped: to be measured |
| Start with captured settings, own save copy, intro skipped | shared code | same code | in progress |  |
| Enter and Space through the start screens | posted to its window | X11: sent to its window only. Wayland: being researched | in progress | X11 done and checked |
| Focus handed back to the person; game kept on top | window calls | X11 done; Wayland through the compositor | in progress · not 1:1 | **may not be 1:1** on Wayland: programs may not place other programs' windows |
| No controller reaches the game | xinput stand-in, SDL switch | SDL switch, and /dev/input hidden from the game when needed | not started |  |
| Compiling told from shader cache growth, CPU and disk | GameWatch, CacheWatch | same code; /proc and inotify | in progress |  |
| In the world told from video memory, card use and picture | GameWatch | same code | in progress | per-game video memory and card use are read |
| The deck recognised in pictures | deck.cs | same code | not started | needs a real build |
| Timed run: every frame | PresentMon | MangoHud, later the Lab's own Vulkan layer | in progress | frame times checked with a demo to 0.002 s in 5 s |
| Camera flight (route) and its clocks | ltl-route-bench.dll in the game, or the build's script host | the build's own script host (nativ64 has Lua); otherwise a Linux library of the same bench | not started | The hook addresses are the game's own, so it may port; proven only when tried |
| Input reached the game while timed: run again | last-input time, front window | X11: pointer and keys. Wayland: focus and input events from the compositor | in progress |  |
| Game in front or behind, recorded | front window | X11 done; Wayland being researched | in progress |  |
| Flat or broken picture, start screen, wrong cap: not counted | shared code | same code | not started |  |
| Redo when shaders were made; retry after an early close; set aside | shared code | same code | in progress |  |
| Stuck and frozen games ended | window answers? CPU | X11 ping, or no new frames; CPU | not started |  |
| Pictures every few seconds | Windows Graphics Capture | X11 window picture done; Wayland being researched | in progress |  |
| Keeps the PC awake | SetThreadExecutionState | systemd-inhibit | done |  |
| Window title readings (draws, ms/frame) | window title | X11 done; Wayland titles only from the compositor | in progress |  |

## Frame timing (PresentMon numbers)

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Frame time of every frame, median, 1% and 0.1% lows, stutters | PresentMon, from Windows' own events | MangoHud's log, from inside the game's Vulkan calls | in progress | same definition: time between presents. A different place of measuring, so Linux and Windows results never share a board |
| CPU busy and CPU wait per frame | PresentMon | own Vulkan layer: time outside and inside present, acquire and fence waits | not started | same meaning, measured another way |
| Card busy, card wait, card latency per frame | PresentMon, driver events | own Vulkan layer: timestamps around each submit | not started · not 1:1 | **close, not identical**: other programs' work on the card is not seen |
| How a frame was shown (composed, independent flip, tearing) | PresentMon present mode | Wayland presentation feedback: shown directly (zero copy) or composed, V-sync or not | not started · not 1:1 | **no 1:1 names**: the closest true facts are kept under their Linux names |
| When a frame reached the screen; dropped frames; displayed time | PresentMon | Wayland presentation feedback, or VK_KHR_present_wait | not started | MangoHud alone cannot tell this |
| Click to photon and input latency | PresentMon | input event time to presentation feedback | not started · not 1:1 | **partly**: time inside the monitor is not included on either system |
| Generated frames told from real ones | PresentMon FrameType | the layer sees which presents the build's frame generator made; the build's log | not started · not 1:1 | driver-made frames (Smooth Motion) **may not** be told apart |
| Live rows for the overlay and the graph | PresentMon to stdout | the Lab layer's shared memory | not started |  |
| Frame capture cut to a flight's zones | performance counter | CLOCK_MONOTONIC in both files | not started |  |
| Raw file columns kept | PresentMon CSV | same names where the meaning is the same; others left out, never filled in | in progress |  |

## Card readings

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Load, power, temperature, clocks, memory, once a second (NVIDIA) | nvidia-smi | nvidia-smi (same program) | done | read on the 5070 Ti |
| Deep readings: throttle reasons, PCIe, SM and video clocks | nvidia-smi | nvidia-smi / NVML | in progress | fields answer here; the DEEP run is not tested |
| AMD readings | ADL library | sysfs hwmon | in progress | the old R5 430 gives only some; a modern AMD card is not on this PC |
| Intel and other cards | Windows' graphics kernel | sysfs, fdinfo | not started | no such card here to check with |
| The card a game draws on | its video memory per card | open device files, nvidia-smi per program | done | checked |
| The game's video memory | graphics kernel | nvidia-smi per program; fdinfo on AMD and Intel | done | checked on NVIDIA |
| The game's card memory in PC RAM (shared) | graphics kernel | the Lab's layer counts Vulkan allocations by heap | not started · not 1:1 | **close**: NVIDIA's Linux driver does not report it per program |
| Card use split into 3D, copy, compute | engine counters | AMD and Intel: fdinfo per engine. NVIDIA: one total only | in progress · not 1:1 | **not 1:1 on NVIDIA**: the split is left empty, not guessed; the layer's timestamps can give work by queue |
| Send games to the fast card | Windows' setting per program | Vulkan driver and device chosen at every start | done | checked: 5070 Ti only |
| Driver shader cache size | folders | the driver's cache folders per build | done |  |

## PC readings while timed

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| CPU use, per logical CPU, clock | performance counters | /proc/stat, cpufreq | done |  |
| Game CPU, threads, busiest thread, handles, RAM, disk | counters, process calls | /proc/<pid> | done | handles = open files on Linux |
| Driver work (DPC) and interrupts | counters | softirq and irq time | done · not 1:1 | **nearest equivalent**: softirq is Linux's deferred interrupt work |
| Context switches, page faults, disk busy and queue | counters | /proc/stat, vmstat, diskstats | done |  |
| Page file use, standby and modified pages | counters | swap, page cache, dirty pages | done | same idea, Linux names |
| Committed memory against the limit | commit charge | used memory and swap, plus memory pressure (PSI) | in progress · not 1:1 | **not 1:1**: Linux hands out more than it has and ends a program when it runs out, so "90% of the limit" is told from available memory and pressure |
| Threads waiting for a CPU | processor queue length | /proc/loadavg running count, PSI | done |  |
| What each thread waits for | wait reasons, five times a second | /proc state and wchan; with permission, scheduler events | in progress · not 1:1 | **names differ**: Linux says which kernel call a thread sleeps in, not Windows' reason list |
| Hardware list (CPU, card, RAM, board, display, drive) | WMI | /proc, DMI, sysfs, EDID | done |  |
| HAGS, Game Mode, power plan, virtualization security | registry | power profile and governor; kernel, compositor, CPU mitigations, huge pages | in progress · not 1:1 | HAGS, Game Mode and VBS **do not exist** on Linux; what can change fps here is recorded instead |
| Last system update, driver date | registry | package log, driver version | not started |  |

## Recordings and captures

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Recording of the timed run (WPR) | wpr.exe, .etl | perf record with scheduler, disk and CPU sample events | not started | same questions answered; another file format. Its own board |
| Recording after the timing (AFTER=1) | wpr.exe | perf, started after the timing | not started |  |
| Where the CPU time went, whose code | xperf | perf script | not started |  |
| Slowest code by name | .pdb | DWARF symbols or the program's symbol table | not started | needs a build that ships symbols, as on Windows |
| Thread waits, wake-ups, who took the CPU, busiest locks | context switch events | sched_switch, sched_waking, futex | not started | locks: the futex address and call stack, not a Windows lock type |
| Files read while playing | disk events | block and file events (eBPF or perf) | not started |  |
| VirtualAlloc / RAM traces | WPR profiles | mmap, brk and page-fault events with stacks | not started |  |
| WPR CSV export | tracerpt | perf script to CSV | not started |  |
| PIX timing capture (PIX=1) | pixtool | perf plus the layer's card timestamps; opens in Perfetto | not started · not 1:1 | **PIX is Windows only**. Same information, not a .wpix file |
| PIX graphics capture (PIXGPU=1) | pixtool | RenderDoc, or NVIDIA Nsight Graphics, one frame | not started · not 1:1 | **PIX and D3D12 only**. Whether either can capture these ray-traced builds has to be tried |
| Radeon GPU Profiler (RGP=1) | AMD's tool suite | AMD's tool suite for Linux | not started | works with AMD cards RX 5000 and newer; none here to check with |
| Open a capture in its program (WPA, PIX, RGP) | WPA, PIX, RGP | Perfetto or Hotspot, RenderDoc or Nsight, RGP | not started · not 1:1 | WPA is **Windows only** |
| Storage limit for recordings | Captures.cs | same code | done | command works on Linux |
| NVIDIA driver recording (Nsight Systems) | taken out | stays out | done | not in the Windows version either |

## Inside the game: hook, card timer, crashes, heap

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| The Lab hook, frames and shader state (LTL_HOOK) | shared memory Local\\LTL-… | POSIX shared memory /dev/shm/LTL-…, same layout | not started | builds need the Linux half of hook/larp/lab.rs |
| The hook's detail: passes, jobs | same block | same block | not started |  |
| Card timer in any build: work by pass, sizes, ray tracing, memory by kind, shaders built, waits, stutters | library put into the game, D3D12 hooks | a Vulkan layer of the Lab with the same report | not started · not 1:1 | **names can differ**: Vulkan has other work kinds than D3D12, mapped where the meaning is the same |
| Card timer leaves the board unchanged | measured: no fps cost | must be measured the same way | not started |  |
| The build's own pass timer (CARDTIMES=1) | build switch | same switch where the native build has it | not started |  |
| Why it closed: exception and module | event log | exit signal, journal, core dump (apport or systemd-coredump) | not started |  |
| Display driver reset | event log (nvlddmkm) | kernel log: NVIDIA Xid, amdgpu reset | not started | reading the kernel log needs the helper |
| Out of memory | event log | kernel OOM lines, systemd-oomd, memory pressure | not started |  |
| What the card was doing at a crash (DRED breadcrumbs) | Windows' DRED | VK_EXT_device_fault and NVIDIA checkpoints, in the layer | not started · not 1:1 | **DRED is D3D12 only**; the closest Vulkan facts |
| Crash dump kept | WER | core dump, size-limited | not started |  |
| Crash record, build log's last lines, likely cause | Crash.cs | same code | in progress | the shared part works; the system part refuses loudly |
| NVIDIA shader heap (0x001ABC0F), nvprofile / remove | driver profile through NVAPI | **not needed and not possible**: it is a D3D12 driver setting, native builds use Vulkan descriptor heaps | done · not 1:1 | the Lab says "skip" and why |

## Helper with administrator rights

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| One prompt per session for the helper | UAC | polkit prompt (pkexec), only for recordings and the kernel log | not started | timing needs no rights on Linux |
| Frame timing jobs: time, time_end, cancel, live, live_stop | PresentMon in the helper | in the Lab itself (MangoHud's control socket) | in progress | time, time_end, cancel done; live is not |
| Recorder jobs: wpr, pix, pixlist, kill | helper | perf in the helper | not started |  |
| Only signed tools are run | Authenticode | **no such signatures**: tools come from the system's packages, or are checked against a pinned SHA-256 | not started · not 1:1 |  |

## Updates, bug reports, analytics, community

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Update check | GitHub releases | same code | done | `check_update` answers on Linux |
| Update with one click, checked and swapped in | Update.cs | same steps, the Linux file of the release | not started | the release needs a Linux file; publishing is Max's step |
| Lab 2.0.x to 3.0 | its updater refuses 3.0's program | Windows matter | not started | known; needs a step in between |
| Bug button, bug and request form, recent logs, preview | ReportWindows.cs, relay | Avalonia window on the same shared code, same relay | not started |  |
| Automatic bug reports, scrubbed, at most 5 a day, See reports | BugReport.cs | same code; Linux paths and names scrubbed too | in progress | scrubbing of /home paths to be checked before it is turned on |
| First-start questions (reports, stats) | WPF | Avalonia window on the same shared code | not started |  |
| Anonymous stats (opt in) | relay | same code, says Linux | not started | the relay's tables must accept it; changing it online is Max's step |
| Diagnostic bundle (review, Save ZIP) | DiagnosticBundle.cs | same code | not started |  |
| Share benchmark results; community board; fairness rules | Community.cs, relay | same rules plus the system in every row | not started | Linux rows need a column in the relay and on the website |
| Community board on the website | site/ | shows the system | not started | publishing is Max's step |

## Agent commands

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Every command over MCP and on the command line | `"Leonida Test Lab.exe" agent` | `ltl`, `ltl mcp` | in progress |  |
| `queue_ab` | agent command | `ltl queue_ab` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `ab_summary` | agent command | `ltl ab_summary` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `lab_guide` | agent command | `ltl lab_guide` | in progress | AGENTS.md is not beside `ltl` yet, and it describes Windows |
| `preflight` | agent command | `ltl preflight` | in progress | still asks for PresentMon and a window |
| `lab_status` | agent command | `ltl lab_status` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `list_builds` | agent command | `ltl list_builds` | in progress | answers; ELF builds being tested |
| `route_leaderboard` | agent command | `ltl route_leaderboard` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `leaderboard` | agent command | `ltl leaderboard` | in progress | answers with the Linux board; no Linux run in it yet |
| `list_runs` | agent command | `ltl list_runs` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `get_run` | agent command | `ltl get_run` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `get_frame_detail` | agent command | `ltl get_frame_detail` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `compare` | agent command | `ltl compare` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `get_analysis` | agent command | `ltl get_analysis` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `get_play_log` | agent command | `ltl get_play_log` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `get_report` | agent command | `ltl get_report` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `read_log` | agent command | `ltl read_log` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `queue_benchmark` | agent command | `ltl queue_benchmark` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `warm` | agent command | `ltl warm` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `r` | agent command | `ltl r` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `add_build` | agent command | `ltl add_build` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `benchmark_preflight` | agent command | `ltl benchmark_preflight` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `baseline_watch` | agent command | `ltl baseline_watch` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `queue_test` | agent command | `ltl queue_test` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `explore_setting` | agent command | `ltl explore_setting` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `explore_result` | agent command | `ltl explore_result` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `bottleneck_test` | agent command | `ltl bottleneck_test` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `best_of_builds` | agent command | `ltl best_of_builds` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `port_queue` | agent command | `ltl port_queue` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `unclaimed_hot_spots` | agent command | `ltl unclaimed_hot_spots` | not started | needs a recording |
| `ram_breakdown` | agent command | `ltl ram_breakdown` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `update_changes` | agent command | `ltl update_changes` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `check_frame_generation` | agent command | `ltl check_frame_generation` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `gpu_capture` | agent command | `ltl gpu_capture` | not started | see PIX graphics capture |
| `guard` | agent command | `ltl guard` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `why` | agent command | `ltl why` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `read_recording` | agent command | `ltl read_recording` | not started | see recordings |
| `builds_inside` | agent command | `ltl builds_inside` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `recordings_storage` | agent command | `ltl recordings_storage` | done |  |
| `note_run` | agent command | `ltl note_run` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `export_run` | agent command | `ltl export_run` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `open_capture` | agent command | `ltl open_capture` | not started | see captures |
| `wait_for_runs` | agent command | `ltl wait_for_runs` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `cancel_queued` | agent command | `ltl cancel_queued` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `pause_queue` | agent command | `ltl pause_queue` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `settings_check` | agent command | `ltl settings_check` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `skip_run` | agent command | `ltl skip_run` | not started | needs the window or `ltl run` |
| `start_tests` | agent command | `ltl start_tests` | not started | needs the window or `ltl run` |
| `play` | agent command | `ltl play` | not started | needs the window |
| `select_build` | agent command | `ltl select_build` | not started | needs the window |
| `build_settings` | agent command | `ltl build_settings` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `get_events` | agent command | `ltl get_events` | done |  |
| `hook_read` | agent command | `ltl hook_read` | not started | the hook is not read on Linux yet |
| `gpu_cards` | agent command | `ltl gpu_cards` | done |  |
| `get_pc_info` | agent command | `ltl get_pc_info` | done |  |
| `get_picture` | agent command | `ltl get_picture` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `export_comparison` | agent command | `ltl export_comparison` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `list_comparisons` | agent command | `ltl list_comparisons` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `get_build` | agent command | `ltl get_build` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `requeue_run` | agent command | `ltl requeue_run` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `prioritize` | agent command | `ltl prioritize` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `what_differs` | agent command | `ltl what_differs` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `set_note` | agent command | `ltl set_note` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `community_share` | agent command | `ltl community_share` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `archive_setup` | agent command | `ltl archive_setup` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `benchmark_again` | agent command | `ltl benchmark_again` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `fair_ab_test` | agent command | `ltl fair_ab_test` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `background_check` | agent command | `ltl background_check` | done |  |
| `set_option` | agent command | `ltl set_option` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `list_tools` | agent command | `ltl list_tools` | in progress | shows the Windows tools |
| `set_tool` | agent command | `ltl set_tool` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `get_tool` | agent command | `ltl get_tool` | not started | the list is Windows tools |
| `open_tool_page` | agent command | `ltl open_tool_page` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `check_update` | agent command | `ltl check_update` | done |  |
| `get_settings` | agent command | `ltl get_settings` | done |  |
| `list_engines` | agent command | `ltl list_engines` | done |  |
| `list_packs` | agent command | `ltl list_packs` | done |  |
| `set_game_folder` | agent command | `ltl set_game_folder` | in progress | shared code, starts on Linux; to be checked with a real Linux run |
| `show_to_user` | agent command | `ltl show_to_user` | not started | opens Explorer and Notepad today |
| Window requests (compare, tab, open, picture, click, slider, close, restart, analyze) | files read by the window | same files, Avalonia | not started |  |

## Queue keys (kinds of run)

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| REPO PREBUILT EXE ARGS EXTERNAL MAXSECONDS TIMED WHY FROM KIND RUN | RunnerSteps.cs, QueueCheck.cs | same code | in progress | shared code, first full run is next |
| FETCH AUTO PACK_OK | RunnerSteps.cs, QueueCheck.cs | same code | not started | see adding builds |
| FEATURES COMPILE TARGET BUILD_ONLY PORTABLE_CPP MINIMAL_CPP GET | RunnerSteps.cs, QueueCheck.cs | same code | not started · not 1:1 | see compiling. The two C++ keys are about **Microsoft's compiler only** |
| LAUNCHER HOME PRELOAD PRELOAD_MINUTES PRELOAD_SETTINGS PREPARE PREP | RunnerSteps.cs, QueueCheck.cs | same code | not started | see launcher and warm up |
| ROUTE | RunnerSteps.cs, QueueCheck.cs | same code | not started | see camera flight |
| RETRY REDO | RunnerSteps.cs, QueueCheck.cs | same code | in progress |  |
| PRESS ENTERFROM GUARD ONTOP INPUT_SCRIPT | RunnerSteps.cs, QueueCheck.cs | same code | in progress | see keys and controller |
| DEEP NVSMI TOOLS | RunnerSteps.cs, QueueCheck.cs | same code | in progress |  |
| WPR WPR_CSV AFTER PIX PIXGPU RGP CARDTIMES | RunnerSteps.cs, QueueCheck.cs | same code | not started | see recordings |
| HOOK TIMER DRED GPUCRASHTEST | RunnerSteps.cs, QueueCheck.cs | same code | not started | see inside the game |
| CAP COMMUNITY BOARD_WHY BENCHMARK_PRESET INI | RunnerSteps.cs, QueueCheck.cs | same code | in progress | shared code |
| NSYS NSYS_METRICS TRACY TRACY_ALLOC TRACY_GPU TRACY_PATCH CLEAN WORLDROWS PROFILE ENGINE NSYSDELAY UPROF REFERENCE VISUAL PRESENTMON | RunnerSteps.cs, QueueCheck.cs | same code | done | old keys: ignored or refused by the same code |
| Any other NAME_X=value, and the packs' prefixes | RunnerSteps.cs, QueueCheck.cs | same code | done | same check, self-tested |

## Settings window

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Mode (Simple, Advanced); game folder; PS5 game folder | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | not started |  |
| DefaultRuns, WarmUp, TimedSeconds, AbRounds, BusyCheck, DoneFlash, DoneSound | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | not started |  |
| Compile; SkipIntros; MinPlay, RestorePlay | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | not started |  |
| ToolOn.* and WprProfiles (tools in every run); CaptureBudgetGB; ArchiveDays | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | not started |  |
| Overlay, OverlayKey, OverlayHide, BenchOverlay | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | not started |  |
| SendBugReports, ShareStats, ShareResults, See reports | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | not started |  |
| Copy the AI setup | SettingsDialog, Settings.txt | Avalonia window on the same shared code, same Settings.txt | not started |  |

## Analysis parts

| Feature | Windows | Linux | Status | Notes |
|---|---|---|---|---|
| Busiest locks | Windows recording | perf recording | not started |  |
| CPU counters | run files | same code on the same files | in progress | to be checked with a real Linux run |
| CPU, every logical CPU | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Data moved per frame (the build's own log) | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Disk | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Disk counters | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Everything the build's log counts | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Files the game read | Windows recording | perf recording | not started |  |
| fps second by second | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Frame anatomy: one usual frame | PresentMon columns | the Lab's Vulkan layer | not started | needs the card and display numbers per frame; left out until they are real |
| Frame delivery: from drawn to on screen | PresentMon columns | the Lab's Vulkan layer | not started | needs the card and display numbers per frame; left out until they are real |
| Frame pacing | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Frames | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Frames: CPU against the card | PresentMon columns | the Lab's Vulkan layer | not started | needs the card and display numbers per frame; left out until they are real |
| Frame time by camera direction | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Frame times: how they are spread | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Graphics card | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Graphics card counters | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Hitch autopsy | run files | same code on the same files | in progress | to be checked with a real Linux run |
| How it was started | run files | same code on the same files | in progress | to be checked with a real Linux run |
| How the frames were shown | PresentMon columns | the Lab's Vulkan layer | not started | needs the card and display numbers per frame; left out until they are real |
| How the run got to the game | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Loading and the shader cache | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Loading breakdown | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Memory | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Memory counters | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Memory on the graphics card through the run | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Memory pressure | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Shaders being built | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Shaders compiled while timed | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Shortcuts the build took (fallback counter) | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Slowest code by name | Windows recording | perf recording | not started |  |
| Slowest shaders to build | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Stutter rhythm | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Stutters and what happened in them (Lab's card timer) | the Lab's card timer | the Lab's Vulkan layer | not started |  |
| The build's own CPU jobs (Lab hook) | the hook | the hook over /dev/shm | not started |  |
| The build's warnings and errors | run files | same code on the same files | in progress | to be checked with a real Linux run |
| The card's time by the game's own passes (Lab hook) | the hook | the hook over /dev/shm | not started |  |
| The game's threads | run files | same code on the same files | in progress | to be checked with a real Linux run |
| The game's threads by kind | run files | same code on the same files | in progress | to be checked with a real Linux run |
| The graphics card crashed | event log, DRED | see crash catcher | not started |  |
| The picture (like for like?) | run files | same code on the same files | in progress | to be checked with a real Linux run |
| The same views twice | run files | same code on the same files | in progress | to be checked with a real Linux run |
| The worst frames (stutters) | run files | same code on the same files | in progress | to be checked with a real Linux run |
| This PC at the time | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Threads woken by a timer (lost wake-ups) | Windows recording | perf recording | not started |  |
| Tracy capture | old runs only | same code, old runs only | done | Tracy was taken out |
| Tracy: marked sections | old runs only | same code, old runs only | done | Tracy was taken out |
| Tracy: the capture's own summary | old runs only | same code, old runs only | done | Tracy was taken out |
| Tracy: the graphics card's sections | old runs only | same code, old runs only | done | Tracy was taken out |
| Upload traffic: data loaded while timed | run files | same code on the same files | in progress | to be checked with a real Linux run |
| What the card was given (Lab's card timer) | the Lab's card timer | the Lab's Vulkan layer | not started |  |
| What the game's threads wait for | run files | same code on the same files | in progress | to be checked with a real Linux run |
| What the stutter time was spent on | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Where a frame goes (the build's own log) | run files | same code on the same files | in progress | to be checked with a real Linux run |
| Where the card's time goes, as the build tells it (Lab hook) | the hook | the hook over /dev/shm | not started |  |
| Where the card's time goes, pass by pass | the build's log | same code | not started |  |
| Where the CPU time went (recorded after the timing) | Windows recording | perf recording | not started |  |
| Where the frame's time goes (PresentMon) | PresentMon columns | the Lab's Vulkan layer | not started | needs the card and display numbers per frame; left out until they are real |
| Whose code is it | Windows recording | perf recording | not started |  |
| Who the game's threads wait for | Windows recording | perf recording | not started |  |
| Who took the CPU from the game | Windows recording | perf recording | not started |  |
| Why it closed | event log, DRED | see crash catcher | not started |  |
| Why the card went hungry | PresentMon columns | the Lab's Vulkan layer | not started | needs the card and display numbers per frame; left out until they are real |
