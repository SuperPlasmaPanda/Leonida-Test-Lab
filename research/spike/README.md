# Memory spike (quick ceiling tests)

A throwaway test build to measure, before any real rewrite, how much each part of the
memory plan could gain. Base: asdaasdsaddf/VIctory-NVIDIA tag `launcher-v1.2.2` (3a950d7).
Apply `onehome-spike.patch` to that tag; also copy its original `Cargo.lock` to
`Cargo.lock.spike-orig` (build.rs hashes that file instead, so warmed shaders still match).
Build with `--features diagnostics`. On the test PC it lives in `Data\Builds\onehome-spike`.

Switches (all off unless set to 1):
- `VICTORY_SPIKE_NO_REFRESH`: skip every per-frame buffer refresh (picture breaks on purpose):
  the most fps the "copy only what the game wrote" step could give. Use with `VICTORY_AB=20,VICTORY_SPIKE_NO_REFRESH`.
- `VICTORY_SPIKE_MIMALLOC`: the game's own allocations go through mimalloc instead of the Windows heap.
- `VICTORY_SPIKE_GAP_SMALL=1` / `VICTORY_SPIKE_GAP_BIG=1`: write-watch askings merged across 1 MB (or `VICTORY_SPIKE_GAP_SMALL_KB`) / 64 MB gaps instead of 8 MB.
- Log line `spike: refreshes per frame` (counts are per 5-second line; divide the ms by ~5 for per frame): where the refresh step's time goes.
- Build: build.rs also hashes `.ltl-tracy-backup/crates_victory-gpu_src_shader_cache.rs` when present, so the Test Lab's Tracy markers keep warmed shaders valid.
- Existing: `VICTORY_HEAP_SYNC=0` (no descriptor mirroring: that step's ceiling), `VICTORY_THIN_THREADS`.

Log line every few seconds: `spike: CPU sides of card copies: N copies, X MB; the title wrote
nothing new into Y MB of them for 5 s, Z MB for 30 s` = the RAM the "no RAM side for card-only
pieces" step could free.

Queue: Results\Internal\queue t01..t09 (2 runs of each, plus a no-change reference).
