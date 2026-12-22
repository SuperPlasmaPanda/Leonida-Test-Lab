# Lab hook and live overlay Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** larp-family builds report their own timings to the Lab through a shared memory block, and the Lab shows a live overlay in Play.

**Architecture:** A second backend in each build's `larp-tracy` crate (`lab.rs`) receives every zone, card zone, frame mark, plot and message the build already makes, and publishes sums four times a second to `Local\LTL-hook-<pid>`. The Lab reads that block (`HookReader.cs`) for benchmarks and for a click-through overlay window drawn over the game in Play.

**Tech Stack:** Rust (larp forks, windows-sys), C# .NET Framework 4.8 WPF (the Lab), PresentMon (existing helper).

**Spec:** `docs/superpowers/specs/2026-12-20-benchmark-hook-overlay-design.md`

## Global Constraints

- No shader changes; a hooked exe reuses the build's existing shader cache.
- Off unless the game starts with `LTL_HOOK=1`; gathers only while the Lab's heartbeat is under 1000 ms old.
- Block name `Local\LTL-hook-<pid>` (no fork prefix). With the `tracy` cargo feature on, the Lab backend stays off.
- Same `lab.rs` and patch in every fork; no per-build code in the Lab.
- Overlay: Play only, default Off, modes Off/Small/Detailed, hotkey Ctrl+Shift+O, never during benchmarks.
- Nothing pushed or released without the owner's yes. Lab is restarted only from the owner's terminal (`run_in_terminal`).

## Block layout v1 (shared by Task 1 and Task 3)

Little-endian, 131072 bytes.

| Offset | Type | Field |
|---|---|---|
| 0 | u8[8] | magic `LTLHOOK1` |
| 8 | u32 | version = 1 |
| 12 | u32 | pid |
| 16 | u64 | writer_tick (GetTickCount64 at last publish) |
| 24 | u64 | reader_tick (written by the Lab, GetTickCount64) |
| 32 | u64 | seq (seqlock: odd while the snapshot is written) |
| 40 | u8[64] | build text: the exe's file name |
| 4096 | Snapshot | |

Snapshot: `period_ms f32, presents u32, game_frames u32, frame_ms_avg f32, frame_ms_max f32, state u32 (1 compiling, 2 menu, 4 world), entries u32, messages u32`, then at snapshot+64 `Entry[1024]` (80 bytes: `name u8[64]` NUL-padded UTF-8, `a f32, b f32, c f32, kind u16, extra u16`), then `Message[64]` (128 bytes: `tick u64, text u8[120]`), newest last.

Entry kinds: 1 card phase (a ms/frame, b count/frame, c longest ms, extra queue 0 graphics / 1 compute); 2 card work inside a phase (same, extra = index of its phase entry, 0xFFFF none); 3 CPU zone (a ms/frame, b calls/frame, c longest ms); 4 plot (a latest value).

State: compiling = plot "pipelines being made" > 0; menu = a phase whose name ends with ": front end" ran this period; world = a phase whose name contains "g-buffer" ran. Game frames = secondary frame mark "title frame (origin event)".

## Review Focus

- Lab closes or crashes while the game runs: heartbeat goes stale, the build stops gathering within 1 s (Task 1 test `stops_when_reader_stale`).
- Two games at once (Play + preview): blocks are per pid, the reader opens only its own game's pid (Task 3 test).
- A build without the hook: reader returns null, overlay shows PresentMon readings only, no error box (Task 3 / Task 5).
- Overlay with the game minimized or alt-tabbed: overlay hides, comes back with the game (Task 5 check).
- Snapshot read while being written: seqlock retry, never a torn read (Task 3 test with a fake writer mid-write).

---

### Task 1: lab.rs backend in VODKA 0.8.1's larp-tracy

**Files:**
- Create: `crates/larp-tracy/src/lab.rs` (in `Data\Builds\_port-src\vodka`, branch `ltl-hook` from tag `v0.8.1`)
- Modify: `crates/larp-tracy/src/lib.rs`, `crates/larp-tracy/Cargo.toml` (windows-sys non-optional: Win32_Foundation, Win32_System_Memory, Win32_System_SystemInformation, Win32_System_Threading)
- Copy when done: `hook/larp/lab.rs`, `hook/larp/larp-tracy.patch` in the Lab repo

**Interfaces (Produces):**
- `pub(crate) fn lab::reading() -> bool` (starts the block on first call if `LTL_HOOK=1`)
- `lab::zone_begin(name: &'static str) -> Option<lab::Open>`; `lab::Open` adds to the sums on drop
- `lab::zone_named(name: &str) -> Option<lab::Open>`
- `lab::frame()`, `lab::frame_named(name: &'static str)`, `lab::plot(name: &'static str, v: f64)`, `lab::message(text: &str)`
- `lab::CardRow { queue: u8, tick_ns: f32, stack }` with `begin(name, at)`, `end(at)`
- non-tracy `Location { pub name: &'static str }`; `location!` makes one; `ON` = true; `connected()` = `lab::reading()` without tracy

- [ ] Step 1: tests in lab.rs: `sums_nested_card_zones` (phase 10 ms holding work 6 ms + 4 ms gives phase a=10, works 6 and 4 with extra = phase index), `snapshot_roundtrip` (publish to a Vec-backed block, parse header and entries back), `stops_when_reader_stale` (reader_tick 1500 ms old -> reading false), `state_bits` (plot pipelines 3 -> bit 1; phase "phase 31: front end" -> bit 2).
- [ ] Step 2: `cargo test -p larp-tracy` fails (no lab module).
- [ ] Step 3: implement lab.rs and the lib.rs forwarding; check every `larp_tracy::ON` use in larp-gpu/apps still does nothing unless `connected()`.
- [ ] Step 4: `cargo test -p larp-tracy` passes; `cargo build --release` of the larp app as `scripts\build-release.ps1` does it.
- [ ] Step 5: commit in the vodka repo branch `ltl-hook`; copy lab.rs and `git diff v0.8.1 -- crates/larp-tracy` into the Lab repo `hook/larp/`.

### Task 2: Hooked VODKA runs and reuses the shader cache

- [ ] Step 1: put the build in `Data\Builds\vodka-0.8.1-hook` (release files of vodka-0.8.1 + the new exe); GPU preference for the exe set from the owner's terminal; copy `Data\Cache\vodka-0.8.1` to `Data\Cache\vodka-0.8.1-hook`.
- [ ] Step 2: start it with `LTL_HOOK=1` and a small reader (Task 3's agent command) and check: block exists, game frames and presents count up, phases with names appear, "pipelines being made" stays near 0 after the title screen (no rebuild).

### Task 3: HookReader in the Lab

**Files:** Create `src/HookReader.cs`; modify `src/Program.cs` (RegressionChecks), `src/Agent.cs` (command `hook_read`).

**Interfaces (Produces):** `HookReader.Open(int pid) -> HookReader` (null if no block), `Snapshot Read()` (null if unchanged/torn after 3 tries), `void Beat()`; `Snapshot { float PeriodMs, FrameMsAvg, FrameMsMax; int Presents, GameFrames; int State; List<HookEntry> Entries; List<HookMessage> Messages; bool Compiling, Menu, World }`, `HookEntry { string Name; float A, B, C; int Kind, Extra }`; `HookReader.HasHook(string exe) -> bool` (exe contains `LTLHOOK1`).

- [ ] Step 1: regression checks `hook: parse` (a byte array laid out per the table gives the same values), `hook: torn read` (seq odd -> Read returns null), `hook: no block` (Open(own pid) -> null).
- [ ] Step 2: build fails; Step 3 implement; Step 4 `tests\regression.ps1` prints ALL OK; Step 5 commit.

### Task 4: Benchmarks record hook data; Lab-ready badge

**Files:** modify the runner's launch environment (`LTL_HOOK=1` on every game start), the timed part's recorders (`<run>-hook.csv` per second: presents, game frames, state, top 12 phases), `<run>-hook.json` averages; `Report.cs` section "Card time by game phase" + "CPU jobs"; build card badge "Lab-ready".

- [ ] Step 1: regression check `hook: averages` (three per-second rows -> json averages).
- [ ] Step 2-4: fail, implement, pass. Step 5: one VODKA-hook benchmark shows the section; commit.

### Task 5: Overlay

**Files:** Create `src/Ui/Overlay.cs`; modify `src/Ui/PlaySettings.cs` (setting Overlay Off/Small/Detailed), Play start/stop code (start live PresentMon CSV through the helper, open overlay, close both when the game ends).

**Interfaces:** `Overlay.Start(Process game, string mode)`, `Overlay.Stop()`; `LiveFrames` tails the PresentMon CSV: `double Fps, Low1, CpuBusyMs, GpuBusyMs`.

- [ ] Step 1: regression check `overlay: held back by` (GpuBusy 30 / frame 33 -> "graphics card"; CpuBusy 30, GpuBusy 15 -> "CPU"), `overlay: stutter cause` (compiling -> "shader compile"; VRAM >= 97% -> "video memory full"; none -> "CPU stall").
- [ ] Step 2-4: fail, implement window (WS_EX_TRANSPARENT|LAYERED|NOACTIVATE|TOOLWINDOW, topmost, follows game window, hides when game minimized), pass.
- [ ] Step 5: Play VODKA-hook with overlay Detailed; capture with PrintWindow; commit.

### Task 6: bandaid 0.0.4 with the same patch

- [ ] Step 1: clone dasidk/bandaid at its 0.0.4 tag, `git apply hook/larp/larp-tracy.patch`, copy lab.rs, build release, set up `Data\Builds\bandaid-0.0.4-hook` + cache copy.
- [ ] Step 2: same checks as Task 2.

### Task 7: Cost measurements

- [ ] VODKA-hook benchmark x2 with the Lab reading vs x2 not reading (protocol as usual); overlay on vs off in Play at the same spot. Write numbers into `hook/SPEC.md`; if reading costs > 1%, benchmarks stop reading during the timed part.
