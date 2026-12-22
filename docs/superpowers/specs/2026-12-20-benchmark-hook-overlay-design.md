# Lab hook (idea 4) and live overlay (idea 6): design

Approved by the owner on 20 Dec 2026 (project thread "Build benchmark hook and live overlay"):
"we can do 4, start work on that hook. work on that in conjunction with 6", "it should work in any build",
first build: VODKA, then a second line (bandaid) to prove it is universal.

## Why

Today the Lab works out what a build does from the outside: PresentMon, Windows counters, the screen and the game's
log. That cannot say which part of the frame is slow, whether the game is loading or compiling, or how many real game
frames sit behind the frames shown. The hook lets a build tell the Lab exactly that, live. The overlay shows the same
readings while the owner plays, so what he sees in Play matches what the Lab measures.

## Goals

- One hook that drops unchanged into every larp-family build (VODKA, bandaid, LMB, Beer and forks of them).
- No shader changes and no shader rebuild: the rebuilt exe reuses the build's existing shader cache.
- Costs nothing unless the Lab reads it; when the Lab reads it, the cost is measured and stated.
- Builds without the hook keep working exactly as today, in benchmarks and in Play.
- An overlay in Play (Off / Small / Detailed) on every build, richer on builds with the hook.

## Non-goals and anti-goals

- No per-build special cases in the Lab (the owner's rule: universal signals only).
- The overlay never runs during a benchmark.
- No temporary workarounds: if a reading cannot be had, the overlay says so instead of guessing.
- Not idea 7's "port ideas": the hook gives timings, it does not judge picture quality.

## What every larp-family build already has (found 20 Dec 2026)

- `crates/larp-tracy`: one instrumentation layer, near-identical in VODKA, bandaid and LMB (bandaid adds two module
  lines). Every CPU zone, plot, frame mark and the card's timed zones go through it. Without the `tracy` feature it
  compiles to nothing; with it, nothing is gathered until a profiler connects (`connected()`).
- `crates/larp-gpu/src/cardzones.rs`: timestamps on the card between kinds of work, only while
  `larp_tracy::connected()` (or `LARP_CARD_TIMES`). Timestamps only: no shader is touched.
- `apps/larp/src/hooks.rs` `render_phases`: in a profiler build, names the card's zones by the game's own render
  phase ("cascade shadows", "ray-traced directional shadows", "g-buffer", "lighting", "scene, post effects", ...),
  from a table in `larp-game` keyed by the game exe's hash. Same names on every build, because it is the same game.
- Frame marks: the present (`frame_mark`) and the game's own frame (`"title frame (origin event)"`), so real game
  frames vs frames shown (frame generation) come for free.
- Plots: "pipelines being made" (shader compiling), "frame ms", "draws", submissions and waits.
- The shader cache key is the converter id, its version and the shader bytes (`larp-pipeline/src/cache.rs`), not
  the exe, so a rebuilt exe keeps using it.

## Approaches considered

1. **A second backend inside larp-tracy (chosen).** Add `lab.rs` to larp-tracy and a small patch to its `lib.rs`
   so that `ON` is true and `connected()` is also true while the Lab reads. Everything the build already measures
   flows to the Lab with the names it already has. One file plus a short patch, same in every fork.
   Trade-off: a fork must rebuild its exe once with it. Builds that drop larp-tracy (none today) would need their
   own writer of the same shared-memory format.
2. **The Lab acts as a Tracy profiler.** Builds compiled with `tracy` already speak Tracy's protocol. No source change
   for those, but no released build ships with `tracy`, the protocol changes with each Tracy version, and Tracy's
   gathering costs more. Rejected.
3. **Inject a DLL (as the camera flight does).** No rebuild, but from outside the game a DLL cannot see the card's
   passes by name or the game's phases without per-build code addresses. Rejected (per-build hacks).

## The hook (build side)

- `crates/larp-tracy/src/lab.rs`, always compiled (no cargo feature to remember).
- Off unless the game starts with `LTL_HOOK=1` (the Lab sets it on every launch). Then it creates a shared memory
  block `Local\LTL-hook-<pid>` and a writer thread. The name has no fork prefix, so one Lab reader fits every fork.
- Gathering happens only while the Lab's heartbeat in the block is under 1 s old; `connected()` reads one cached
  atomic flag, refreshed by the writer thread every 100 ms.
- Four times a second the writer publishes (seqlock, double-buffered):
  - presents and game frames in the last period, frame time min/avg/max
  - state: shaders being made (plot "pipelines being made" > 0), menu (phase "front end" ran), in the world
    ("g-buffer" ran), and "loading" = neither menu nor world drawn
  - card time per render phase and per kind of work inside it (ms a frame, count, longest), both queues
  - CPU zones: ms a frame and calls a frame by name, top by time
  - every plot's latest value (a fork can add `plot!("vram: <category> MB", ..)` and it shows as a video memory
    category; none is required)
  - a ring of the last 64 messages (`message!`) with times, for stutter causes
- The game's applied settings keep coming from its log (the Lab's existing settings check); the hook does not
  duplicate that.
- Spec: `hook/SPEC.md` in the Lab repo, one page: env var, block name, layout, update rules. The Rust file and a
  `git apply`-able patch live in `hook/larp/`.

## The Lab side

- `HookReader.cs`: opens `Local\LTL-hook-<pid>`, writes the heartbeat, reads snapshots. Used by benchmarks and the
  overlay. A build is "Lab-ready" when its exe contains the hook's marker string; its card shows the badge.
- Benchmarks: with the hook present, the run also saves `<run>-hook.csv` (per second) and `<run>-hook.json`
  (averages over the timed part); the report gets "Card time by game phase" and "CPU jobs". Start-of-timing can use
  the hook's "in the world" state instead of guessing from the screen.
- The hook's cost is measured once on VODKA (hook build, Lab reading vs not reading, same protocol) and written into
  SPEC.md. If it costs more than about 1%, benchmarks do not read it during the timed part.

## The overlay (Lab side, Play only)

- A see-through, click-through, always-on-top window of the Lab's own, placed in a corner of the game window and
  following it. Never during benchmarks.
- Play setting "Overlay": Off (default), Small, Detailed. Hotkey Ctrl+Shift+O shows or hides it while playing
  (chosen to not collide with the builds' own F9 panel or game keys).
- Readings, every build: fps and 1% low (live PresentMon from the same elevated helper benchmarks use), what holds
  the frame back (PresentMon's CPU busy vs GPU busy), video memory used / card total and its trend (Windows counters).
- With the hook: the heaviest game phase on the card ("RT shadows 9.1 ms"), game frames vs shown frames, state, and
  the cause of the last stutter (shader compile from "pipelines being made", loading from state, video memory full,
  else CPU stall).
- Its cost (overlay on vs off, same spot) is measured and stated.

## Order of work

1. Hook: lab.rs + lib.rs patch, applied to VODKA 0.8.1 source, built; check the first start makes no new shaders.
2. Lab reader + benchmark recording + badge.
3. Overlay window + Play setting + hotkey.
4. Same patch on bandaid 0.0.4 source, built and checked.
5. Cost measurements; results to the owner. Nothing pushed or released without the owner's yes.

## Left to the builder

Exact block layout and sizes, how many zones/plots are kept, overlay styling (follow the Lab's look), report layout.
