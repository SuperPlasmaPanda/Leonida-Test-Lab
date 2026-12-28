# The Lab hook, v1

A build that carries the Lab hook tells Leonida Test Lab its own timings while the Lab reads them: how long each of
the game's render phases takes on the graphics card, the heaviest kinds of card work and CPU jobs, the game's own
frames against the frames shown, and whether it is compiling shaders, in a menu or in the world. The Lab uses them
for benchmark reports and the Play overlay. Builds without it work as before.

No shader is touched: the card's times are GPU timestamps between kinds of work. Adding the hook rebuilds the program
only; the build's shader cache stays valid (its key is the shader bytes, not the program).

## Adding it to a larp-family build

Every larp-family build (VODKA, bandaid, LMB, Beer and their forks) has `crates/larp-tracy`, the one place its zones,
card zones, frame marks, plots and messages go. The hook is a second receiver there:

1. Copy `larp/lab.rs` to `crates/larp-tracy/src/lab.rs`.
2. Apply `larp/larp-tracy.patch` from the build's root: `git apply --ignore-whitespace path\to\larp-tracy.patch` (it changes
   `crates/larp-tracy/src/lib.rs` and `Cargo.toml` only).
3. Make the build's own profiling ask at run time. larp-tracy's `ON` stays what it was (a Tracy client or not); it
   gains three functions, and every `larp_tracy::ON` outside larp-tracy becomes one of them:
   - `larp_tracy::on()`: the build's own profiling (card timestamps, submission and phase zones, and anything that
     keeps work it would otherwise skip, such as not dropping empty lists). On only while the Lab reads in detail.
   - `larp_tracy::counting()`: the per-frame counters behind the plots. On while the Lab reads at all.
   - `larp_tracy::may()`: hooks placed at the start that then ask `on()` each time (the render-phase hook).
   A choice made when a piece of work begins and relied on when it ends (whether a list may carry timestamps) is
   kept from its beginning. `callers-vodka-0.8.1.patch` and `callers-bandaid-0.0.4.patch` are this step for those
   two builds. With it, a build with the hook runs exactly as the same build without it unless the Lab asks for detail.
4. Check out the source as the build's maker does (`git config core.autocrlf false` on Windows): some larp caches
   (bandaid's texture store) are keyed on source files' bytes, and a CRLF checkout starts them over.
5. Build as usual. `cargo test -p larp-tracy` runs the hook's own tests.

With the `tracy` cargo feature on, the build is a Tracy client and the hook stays off.

## What it costs

Nothing unless the game starts with `LTL_HOOK=1` and the Lab reads it: each zone asks one atomic flag. The reader
picks one of two levels:

- **1, frames:** frames shown and the game's own, and plots (so whether shaders are being compiled). One count a frame. The Lab
  reads this in every benchmark.
- **2, detail:** also the card's time by phase and kind of work (GPU timestamps between kinds of work) and every
  named CPU job, the menu and world state and the build's messages. This is the build's own profiling, so it times
  one frame in four (`SAMPLE_EVERY`) and scales the sums to all frames: averages over a reading are the same, the
  cost is a quarter. The Lab asks for it only in runs made for it (`HOOK=2` or `CARDTIMES=1`), in the overlay's
  Detailed mode and from `hook_read`. (`on()` is true all through detail; `connected()`, which takes card marks and
  zones, only on timed frames; card marks taken on a timed frame are fed when they land, whatever the frame then.)

Measured cost: see the end of this file.

## Contract

- Turned on by the environment variable `LTL_HOOK=1` (the same name in every fork; the Lab sets it on every start).
- The build makes a paging-file mapping named `Local\LTL-hook-<pid>` of 131072 bytes and keeps it until it exits.
- On Linux the block is POSIX shared memory, `shm_open("/LTL-hook-<pid>")` with mode 0600, removed with `shm_unlink` when the
  build exits; wherever this page says `GetTickCount64()`, it is `CLOCK_MONOTONIC` in milliseconds. All else is the same.
- The reader writes the level (`level`, 1 or 2; anything else counts as 1) and then `GetTickCount64()` into
  `reader_tick` at least once a second. The build gathers only while that time is under 1000 ms old, and starts from
  nothing each time reading begins or the level changes.
- While read, the build publishes a snapshot every 250 ms under a sequence lock: `seq` is made odd, the snapshot is
  written, then `seq` is made even (and larger). A reader copies the block, then checks `seq` is even and unchanged.

All numbers are little-endian.

| Offset | Type | Field |
|---|---|---|
| 0 | u8[8] | `LTLHOOK1` |
| 8 | u32 | version, 1 |
| 12 | u32 | the game's process id |
| 16 | u64 | writer_tick: `GetTickCount64()` at the last publish |
| 24 | u64 | reader_tick: written by the reader |
| 32 | u64 | seq |
| 40 | u8[64] | the program's file name, UTF-8, NUL-padded |
| 104 | u32 | level: written by the reader, 1 frames, 2 detail |
| 4096 | | snapshot |

Snapshot:

| Offset | Type | Field |
|---|---|---|
| +0 | f32 | period_ms: what the snapshot covers |
| +4 | u32 | presents: frames shown |
| +8 | u32 | game_frames: the game's own frames (frame generation shows more than it makes) |
| +12 | f32 | frame_ms_avg: average time between frames shown |
| +16 | f32 | frame_ms_max |
| +20 | u32 | state: 1 compiling shaders; at level 2 also 2 menu drawn, 4 world drawn (none: loading) |
| +24 | u32 | entry count (at most 1024) |
| +28 | u32 | message count (at most 64) |
| +64 | Entry[1024] | 80 bytes each |
| +64+81920 | Message[64] | 128 bytes each: u64 tick, u8[120] text; oldest first |

Entry: `name u8[64]` (UTF-8, NUL-padded, cut at a whole character), `a f32`, `b f32`, `c f32`, `kind u16`, `extra u16`.

| kind | what | a | b | c | extra |
|---|---|---|---|---|---|
| 1 | card time of a game render phase ("phase 47: ray-traced directional shadows") | ms a frame | times a frame | longest ms | queue: 0 graphics, 1 compute |
| 2 | a kind of card work | ms a frame | times a frame | longest ms | index of its phase entry, 65535 none |
| 3 | a CPU job (a named zone) | ms a frame | calls a frame | longest ms | 0 |
| 4 | a plot's last value ("pipelines being made"; "vram: <category> MB" counts as video memory by category) | value | | | 0 |

"A frame" is a game frame where the game counted any, else a frame shown. State: compiling when the plot
"pipelines being made" is above 0; menu when a phase whose name ends ": front end" ran; world when a phase with
"g-buffer" in its name ran.

A build that is not larp-family can carry the hook by writing the same block.

## On Linux without the hook: the Lab's own half

On Linux the Lab tells most of this for a build that does not carry the hook, from outside the build, in the same block
(`/LTL-timer-<pid>`, the program name `card timer`):

| What the hook tells | On Linux without it |
|---|---|
| frames shown | the Lab's card timer (a Vulkan layer) counts them |
| the game's own frames | the Lab's add-on (`libltl-flight.so`) counts the phase that begins each of the game's frames |
| state: compiling shaders | the card timer: pipelines being made (the plot `pipelines being made`) |
| state: menu, world | from the game's render phases the add-on saw: "front end", "g-buffer" |
| 1: card time by the game's phase | the add-on tells the card timer which phase each thread is recording; the card's work recorded in it is that phase's (where a build records the card's work later on its own threads, that work is by kind only) |
| 2: kinds of card work | the card timer, one frame in eight (Linux: in four) |
| 3: CPU jobs | the add-on times the title's recording of each render phase ("title records phase 35: g-buffer"), as larp-family builds name it. A build's own named jobs are its own code, with no map to find them from outside: not told; the Lab's recorder has each thread's CPU time by its name |
| 4: plots | the card timer: shaders made, memory by kind, waits, ray tracing, render and output size |
| messages | the card timer's own; not the build's |

The add-on finds the game's program and its render-phase function by a profile of the game's program
(`tools/ltl-route-bench/phases/phases.<program>.txt`, 1.0.2.1 now) and times the phases only while the Lab reads in
detail. `PHASES=0` leaves it out.

## Names of the card's work

The Lab shows the card's time in rows that mean the same thing in every build. A build helps by following three rules.
Nothing here needs a shader rebuild.

1. **Say the game's pass.** Card work recorded while the title records one of its render phases goes under that phase:
   an outermost card zone named `phase <n>: <name>`, with `<n>` the title's own phase number. The number is what makes
   builds comparable; the Lab names the pass itself and ignores the build's wording. A build that records the title's
   lists later on its own threads (deferred lists) carries the phase along with the recorded calls, so the work is
   still timed under it.
2. **Name programs by the game's shader.** A kind of work named by its program uses the first 16 hex digits of the
   BLAKE3 of the title's own shader bytes (as `cardzones` does: `compute 776d835da5ffa646`). Those bytes are the same
   in every build, so one shared list in the Lab (`Data\Names\shaders.txt`, hash, a tab, a name) names them for all
   builds at once. Work named by what it draws into keeps `draws <W>x<H>, <n> targets[ and depth]` or
   `draws <W>x<H>, depth only`; the Lab guesses from that shape and says it is a guess.
3. **Tag what the build adds.** The build's own work is named `layer: <tag>: <its own words>`, with `<tag>` one of:
   `Upscaler`, `Ray reconstruction`, `Sharpening`, `Frame generation`, `Ray-tracing structures`, `Copies and uploads`,
   `Emulation upkeep`. Older names without a tag are sorted by their words.

The Lab adds an "other" row for the card's busy time that no row explains, so the rows always add up to the card's
total.

## Measured cost

VODKA 0.8.1, 2560x1440, DLSS Quality with Ray Reconstruction, the Lab's world-spin benchmark, RTX card, Dec 20 2026.
Three runs of each, taking turns (fps average; this PC varies by about 1 fps from run to run):

| Build | Runs | Average fps | Against the original |
|---|---|---|---|
| Original (no hook) | 36.2, 35.9, 35.9 | 36.0 | |
| Hook, not read | 36.9, 34.8, 37.1 | 36.3 | none |
| Hook, level 1 (benchmarks) | 36.5, 34.1, 35.4 | 35.3 | not told apart from run-to-run change |
| Hook, level 2 (detail), every frame timed | 35.0, 35.2, 34.7 | 35.0 | about 3% (the card busy about 1 ms more a frame: its timestamps) |

Detail then timed one frame in four (the hook as it is now), three more runs of each, taking turns:

| Build | Runs | Average fps | Against the original |
|---|---|---|---|
| Original (no hook) | 36.1, 36.2, 35.6 | 36.0 | |
| Hook, level 2 (detail) | 35.7, 34.7, 36.4 | 35.6 | about 1%, inside run-to-run change; the card no busier (20.4 ms against 20.6) |

Its readings match the every-frame ones (DLSS Ray Reconstruction 3.1 ms a frame, the main g-buffer draws 2.1 ms).

Shader cache: the same key as the original (`vodka.exe shader-key`), and no shaders made in any run.
