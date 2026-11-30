# Spike results (RTX 5070 Ti, Ryzen 5 5600X3D, 32 GB, Series X, DLSS Quality, launcher 1.2.2 settings)

Normal build: about 18.2 fps (55 ms a frame). The card is idle about 27 ms a frame waiting
for our one submitting thread, which spends about 50 ms a frame preparing.

| test | result | keep? |
|---|---|---|
| 4 list threads (THIN_THREADS=4) | 16.4, 16.9 fps (slower) | no |
| 6 list threads | crash, 18.7 | no gain |
| test build (diagnostics) no change | 17.9, 18.4 | reference |
| descriptor mirroring off (HEAP_SYNC=0) | 18.2 (one other run unreliable); CPU 84% vs 86% | no fps |
| mimalloc for the game's allocations | 18.4, 18.1; +1.1 GB RAM | no |
| copy step of refreshes skipped (A/B, picture wrong on purpose) | 56.7 -> 52.0 ms, 57.7 -> 52.8 ms | ceiling: ~5 ms |
| GUARD_HOT (leave rewritten blocks open 50 ms) (A/B) | 56.8 -> 59.4 ms, 60.2 -> 62.7 ms (worse) | no |
| 6 refresh helper threads (WIDE_THREADS=6, default 4 here) | 17.9, 18.0 vs reference 17.2, 17.4 | likely; confirming |
| helpers spin 50 us (WIDE_SPIN=50) | 17.4, 17.6 vs 17.2, 17.4 | noise |
| write-watch askings merged across 64 MB gaps (A/B) | 57.2 -> 59.0, 58.6 -> 61.0 ms (worse) | no |
| write-watch askings merged across 1 MB gaps instead of 8 MB (A/B) | 55.7 -> 54.7, 57.6 -> 56.0 ms (better) | yes; trying 256 KB and 0 |
| COPY_BESIDE/STORE_BESIDE (A/B, 3 min) | no result: the benchmark moves the player after ~3 min; redone at 2 min | - |
| write-watch gap 256 KB (A/B) | 59.0 -> 59.8, 53.3 -> 60.1 ms (worse/odd) | no |
| write-watch gap 0 (A/B) | 58.5 -> 57.8, 58.5 -> 57.5 ms | about as good as 1 MB; keep 1 MB |
| COPY_BESIDE (game memcpy into watched memory done beside the trap) (A/B) | 56.0 -> 55.3, 57.2 -> 56.0 ms | yes |
| STORE_BESIDE (faulting single stores done beside the trap) (A/B) | 56.0 -> 53.2, 57.2 -> 54.2 ms | yes, the biggest so far |
| both (A/B) | 56.0 -> 52.8, 57.2 -> 52.9 ms (about -3.7 ms, +7% fps); picture unchanged in all 8 shots | yes |
| 6 helper threads, 4 runs each | 17.9 avg vs reference 17.55; 8 threads 17.55 | small yes |

Stacked (COPY_BESIDE=1, STORE_BESIDE=1, SPIKE_GAP_SMALL=1, WIDE_THREADS=6), alternated with references:
18.7, 18.9, 17.9 fps (avg 18.5) vs 17.9, 17.9, 17.6 (avg 17.8): about +0.7 fps (+4%). CPU 93% vs 91%.
Write faults per frame 471 -> 326; guards' lock waits 29 -> 25 ms (all threads).

Next: A/B of the base's own tuning switches with the winners on (pairs, 2 runs each):
SYNC_FINE/SYNC_IN_PLACE, SPANS_QUICK/SAME_RECORDS, READY_ONCE/LIST_VIEWS, JOIN_PARTS/UPLOAD_AHEAD,
TAKE_PARTS/UNDER_WIDE, HELPER_PRIORITY/FAULT_UNLOCKED.

Memory: CPU-side copies of card buffers total about 2.2 GB; 0.75-1.1 GB untouched for 5-30 s,
so "no RAM side for card-only pieces" frees about 1 GB of the game's ~25 GB.

Where the refresh step's ~21 ms goes (per frame, refreshes on): spread over the 4 helper
threads ~15.5 ms wall (≈1000 real copies + ≈310 textures, 5300 copies looked at), flush ~2.7,
planning ~1.2, asking ahead ~0.2. The base already copies only pages written (69 MB a frame),
but checking costs: 444 write-watch askings a frame scan 12.9 GB (60 MB changed), 27.7 ms of
thread time; 471 write faults a frame on the game's threads (~18 ms) plus ~29 ms waiting on
the guards' lock (all threads).

Strata (HyperExtendedReality/strata): its zero-copy tier = VIctory's INPLACE (no gain here);
its mirrors = what VIctory does. Idea taken for later: shader feedback on which textures
are read (evict unread ones).

## Base tuning switches on this PC (A/B, winners on; ms per frame by combination, 2 runs)

The launcher's defaults hold up: JOIN_PARTS=8 (vs 1: about 5 ms faster), HELPER_PRIORITY on
(vs off: about 6 ms faster), FAULT_UNLOCKED on (about 1 ms). SYNC_FINE/SYNC_IN_PLACE,
SPANS_QUICK/SAME_RECORDS, READY_ONCE/LIST_VIEWS, TAKE_PARTS/UNDER_WIDE: differences within
noise (1-2 ms either way, not the same in both runs). Since joining parts helps so much, next:
joining more (16 or 32 parts, 96 or 192 lists; new switch VICTORY_SPIKE_JOIN_MORE).

More joining (16 or 32 parts): 0.1-0.6 ms, within noise. Not kept.

## The crash about 35 s after starting (about 1 start in 4: 17 of 68 today)

Every one is at the same place: victory-image-b99f876b74d4a77f.dll+0x2215c35, `mov dword ptr [0], 0`
right after an optional hook: the game's own hang watchdog. Its thread walks a table of
heartbeats (`now - last`, scaled) and crashes on purpose when one is older than a limit
(`vucomiss xmm8, xmm7; jae` at +0x2215bdc). Something the watchdog watches stalls during
loading under translation. Test: the 2-byte title patch
`VICTORY_TITLE_PATCH=2215bdc:732e:9090` (the base's own title-patch switch; it checks the old
bytes, so another build of the game is refused), 8 runs with the winners on.

First patch (+0x2215bdc only): still 4 crashes in 12 starts. The watchdog has a second check:
when the main heartbeat (written by +0x22159f0) has not moved, a 30-second countdown (one tick
a second) ends in the same deliberate crash; that is the one ~35 s in. Its two copies are at
+0x2215c70 and +0x2215d84 (`dec ebp; je` -> the je removed). Now testing all three:
`VICTORY_TITLE_PATCH=2215bdc:732e:9090,2215c70:7404:9090,2215d84:7404:9090`.

The 8 runs with the winners on (and the first patch): 18.9, 19.1, 19.2, 18.9, 18.6, 18.7, 19.1,
18.7 fps, average 18.9, against 17.8 for the references earlier: about +6%.

All three watchdog places patched: 0 crashes in 8 starts (unpatched: about 1 in 4). fps 18.8, 19.5,
18.8, 18.1, 19.1, 19.2, 19.3, 18.7 (average 18.9). Recommended launcher setting:
`VICTORY_TITLE_PATCH=2215bdc:732e:9090,2215c70:7404:9090,2215d84:7404:9090` (only for this
build of the game, image b99f876b74d4a77f; the patch refuses any other).

Final comparison queued: the shipped launcher 1.2.2 (your settings) vs the test build with all
winners and the watchdog patch, 4 runs each, alternated.

### Final comparison 1 (test build with diagnostics, so slightly handicapped)

| | runs | average fps | CPU busy | game commit peak | Windows commit peak |
|---|---|---|---|---|---|
| launcher 1.2.2 as shipped | 18.4, 18.8, 17.9, 18.9 | 18.5 | 90.6% | 26.2 GB | 47.9 GB |
| test build, winners + watchdog patch | 19.0, 19.0, 18.6, 18.7 | 18.8 | 93.8% | 26.5 GB | 48.2 GB |

The diagnostics build costs about 0.7 fps by itself (its own reference ran 17.8), so a plain
build of the same is being compared next (4 runs each, alternated).

### Final comparison 2 (plain build, as players would run it)

| | runs | average fps | crashes at ~35 s |
|---|---|---|---|
| launcher 1.2.2 as shipped | 19.3, 19.5, 18.0, 17.8 | 18.65 | 1 of 5 starts |
| test build, winners + watchdog patch | 19.5, 19.8, 19.8, 19.5 | 19.65 | 0 of 4 |

About +1 fps (+5%), steadier (the launcher swung 17.8-19.5), and no watchdog crashes.
The settings: VICTORY_COPY_BESIDE=1, VICTORY_STORE_BESIDE=1, VICTORY_WIDE_THREADS=6 (existing
switches), VICTORY_SPIKE_GAP_SMALL=1 (new, needs the patch), the watchdog title patch.

### The submitting thread's core and priority (plain build, winners + watchdog patch)

| | fps | average |
|---|---|---|
| reference | 20.0, 19.1, 18.7 | 19.3 |
| own physical core + highest priority (new VICTORY_SPIKE_SUBMIT_OWN=1) | 18.7, 19.7, 18.7 | 19.0 |
| highest priority only (existing VICTORY_SUBMIT_PRIORITY=2) | 20.5, 20.2, 19.8 | 20.2 |

On a single-cache 6-core, VIctory gives the submitting thread only above-normal priority; highest
looks worth about +0.9 fps. Giving it a whole core costs the rest more than it gains. Confirming
priority with 4 more pairs.

Confirmed over 7 pairs: highest priority 20.5, 20.2, 19.8, 19.8, 19.8, 20.5, 20.0 (avg 20.1) vs reference
20.0, 19.1, 18.7, 19.2, 19.4, 18.8, 19.8 (avg 19.3): +0.8 fps, better in 6 of 7 pairs. Kept.

## Best settings so far (plain build of the spike tree): about 20.1 fps vs 18.6 for the shipped launcher (+8%)

    VICTORY_COPY_BESIDE=1
    VICTORY_STORE_BESIDE=1
    VICTORY_WIDE_THREADS=6
    VICTORY_SUBMIT_PRIORITY=2
    VICTORY_SPIKE_GAP_SMALL=1          (needs the spike patch)
    VICTORY_TITLE_PATCH=2215bdc:732e:9090,2215c70:7404:9090,2215d84:7404:9090   (watchdog off; this game build only)

Next: helper threads at priority 2 (launcher has 1); 5 refresh helpers instead of 6.

## Frame times, not just averages (per 30 s run, from the Test Lab's run.md)

| | avg fps | 1% low | 0.1% low | p99 frame | worst frame | stutters (>2x median) |
|---|---|---|---|---|---|---|
| launcher 1.2.2 shipped (8 runs) | 18.3 | 13.7 | 10.7 | 73.2 ms | 95 ms | 1 in 8 runs |
| best set without SUBMIT_PRIORITY (7) | 18.8 | 14.2 | 11.0 | 70.4 ms | 91 ms | 0 |
| best set with SUBMIT_PRIORITY=2 (10) | 19.6 | 13.8 | 10.1 | 72 ms | 100 ms | 9 in 10 runs |

SUBMIT_PRIORITY=2 raises the average but brings ~100 ms spikes: not in the recommended set.
Helper threads at priority 2: worse (17.4, 19.2, 18.8). 5 refresh helpers: no gain (19.6, 19.7).

## Recommended (smooth) set

    VICTORY_WINDOWS_BAR_MB=4096        (16 GB card with resizable BAR; saves ~3 GB of system RAM)
    VICTORY_COPY_BESIDE=1
    VICTORY_STORE_BESIDE=1
    VICTORY_WIDE_THREADS=6
    VICTORY_SPIKE_GAP_SMALL=1          (needs the spike patch)
    VICTORY_TITLE_PATCH=2215bdc:732e:9090,2215c70:7404:9090,2215d84:7404:9090

## Pooled frame times (all comparable plain-build runs so far)

| | runs | avg fps | 1% low | 0.1% low | p99 frame | worst frame | stutters |
|---|---|---|---|---|---|---|---|
| launcher 1.2.2 shipped | 12 | 18.12 | 13.51 | 10.25 | 74.2 ms | 99.5 ms | 2 |
| recommended smooth set | 11 | 18.97 | 14.26 | 11.17 | 70.1 ms | 90.3 ms | 1 |

+4.7% average, +5.6% 1% low, +9% 0.1% low, 4 ms lower p99, 9 ms lower worst frame.

Sanity check notes: the base (launcher-v1.2.2) is behind trustno1-coder/VIctory-NVIDIA main (829188e,
2026-11-29), which has VICTORY_WATCH_LARGE_XMEM (#1038) and VICTORY_GPU_RO_SKIP (#1014) on by default.
A control run (test build, nothing set) vs the launcher and PR #2313 (VICTORY_WINDOWS_BAR_MB=4096) are queued.
Next round: rebase onto current main, add #1925 (guard lock shards, async sweep).

## Control, PR #2313 and WC_BAR (plain build)

| | runs (fps avg) | 1% low | 0.1% low | shared GPU memory (system RAM) | card memory |
|---|---|---|---|---|---|
| control: test build, nothing set | 17.9, 18.0 (one run timed a menu, dropped) | 13.5 | 10.9 | 6.6 GB | 10.4 GB |
| launcher shipped (pooled) | 18.1 | 13.5 | 10.3 | 6.7 GB | 10.8 GB |
| recommended set | 19.7, 19.4, 18.9 | 14.5 | 11.0 | 6.7 GB | 10.3 GB |
| + VICTORY_WINDOWS_BAR_MB=4096 (#2313) | 19.9, 19.2, 19.3 | 14.5 | 12.0 | 3.7 GB | 12.6 GB |
| + VICTORY_WC_BAR=1 | 20.5, 20.2, 20.8 | 14.8 | 13.3 | 7.0 GB | 9.4 GB |

- The control matches the shipped launcher: the gains come from the settings, not from compiling it ourselves.
- WINDOWS_BAR_MB=4096: same fps, 3 GB less system RAM used by the card (moved to its own memory, 16 GB card
  has room). Picture fine. Added to the recommended set.
- WC_BAR: faster, but the picture is wrong: dim, flat lighting in every timed shot and an over-bright deck
  shot, with ~1,100 fewer draws a frame. Rejected.

## Spike 2: + PR #1925

Our base (launcher-v1.2.2, 3a950d7) has the same watch.rs/shadow.rs/host.rs as trustno1-coder f9dfb76,
which is #1925's base, so the PR applies cleanly (one conflict in refresh_front, kept both). Build:
Data\Builds\onehome-spike2, patch research/spike/onehome-spike2.patch. On by default in it:
SUBMIT_FAST, SUBMIT_FAST_2, AHEAD_SEARCH, thin LTO. Switches tested by A/B: GUARDS_SHARD, SWEEP_ASYNC.

| plain, recommended set (incl. WINDOWS_BAR_MB=4096) | fps | 1% low | 0.1% low | p99 frame | worst |
|---|---|---|---|---|---|
| test build 1 (rec-plain-1..3) | 18.6, 19.1, 19.5 (19.1) | 14.5 | 12.2 | 69.1 ms | 82 ms |
| test build 2, #1925 defaults + thin LTO (pr1925-plain-1..3) | 19.7, 19.8, 19.7 (19.7) | 15.9 | 14.1* | 63.1 ms | 72 ms* |

\* run 1 (first after the build) had one 813 ms frame; runs 2-3 had none. Steadier frames across the board.

A/B of #1925's switches on test build 2 (ms a frame, 2 runs, 1-2 phases each, noisy): GUARDS_SHARD
1.1-1.5 ms faster; SWEEP_ASYNC mixed alone; both together the fastest in both runs (52.8, 52.9 vs
53.8, 55.7 with neither). Confirming with plain runs, both on vs off.

### #1925's switches confirmed (plain test build 2, recommended set, 3 runs each)

| | fps | 1% low | 0.1% low | p99 frame | worst | stutters |
|---|---|---|---|---|---|---|
| without (pr1925-plain/r1-3) | 19.3, 19.1, 19.8 (19.4) | 14.0 | 13.0 | 73.7 ms | 79.5 ms | 0 |
| GUARDS_SHARD=1 + SWEEP_ASYNC=1 (pr1925-full-1..3) | 19.9, 19.7, 20.0 (19.9) | 16.0 | 14.3 | 62.7 ms | 69.9 ms | 0 |

Picture unchanged (shots compared; no black shorelines at the benchmark spot). Kept.

## Current best: test build 2 (onehome-spike2) with

    VICTORY_GUARDS_SHARD=1
    VICTORY_SWEEP_ASYNC=1
    VICTORY_WINDOWS_BAR_MB=4096
    VICTORY_COPY_BESIDE=1
    VICTORY_STORE_BESIDE=1
    VICTORY_WIDE_THREADS=6
    VICTORY_SPIKE_GAP_SMALL=1
    VICTORY_TITLE_PATCH=2215bdc:732e:9090,2215c70:7404:9090,2215d84:7404:9090

vs the shipped launcher 1.2.2 (12 runs): 19.9 vs 18.1 fps (+10%), 1% low 16.0 vs 13.5 (+18%),
0.1% low 14.3 vs 10.3 (+39%), p99 frame 62.7 vs 74.2 ms, worst frame 70 vs 100 ms, no watchdog
crashes, ~3 GB less system RAM used by the card.

## Newest VIctory-NVIDIA main (829188e) with the recommended settings: not comparable yet

4 runs (one warm-up): the deck was not recognised in 3, and the one timed run gave 5.6 fps with 46 stutters,
the log still showing ~1,200 pipelines being made in the world. Main translates and builds pipelines
differently from 1.2.2, so your warmed cache does not cover it and each run is still building them
(probably not saved when the Test Lab ends the game). It needs a full warm-up of its own (its launcher's
"warm up shaders") before it can be compared. Test build 2 meanwhile: 19.8, 19.6, 20.4 fps.

## Pooled, final (plain builds, 30 s timed runs at the benchmark spot)

| | runs | avg fps | 1% low | 0.1% low | p99 frame | worst frame | stutters |
|---|---|---|---|---|---|---|---|
| launcher 1.2.2 shipped | 16 | 18.08 | 13.49 | 10.24 | 74.3 ms | 99.5 ms | 3 |
| current best (test build 2 + all winners) | 9 | 19.89 | 15.52 | 14.09 | 65.5 ms | 73.3 ms | 4 (all in the first run after building) |

+10% average, +15% 1% low, +38% 0.1% low.

The Test Lab's new PRELOAD=1 worked for upstream main: 25,789 shaders translated in 12 min,
3,413 pipelines made in 7.5 min, then the pipeline library; its comparison runs follow.

## Newest main after its own preload (38.8 min): not better

| run | main 829188e + recommended settings | test build 2 best (alternated) |
|---|---|---|
| 1 | 7.7 fps (still making pipelines) | 16.7 (rebuilding pipelines, see below) |
| 2 | 16.5, 1% low 10.1 | 19.0 |
| 3 | 16.9, 1% low 9.9, 3 stutters | 19.0, 1% low 14.9, 0 stutters |

Main stays behind with these settings (and below the shipped launcher's 18.1). Not adopted.

Side effect to know about: main's preload ran in the player's own victory folder (HOME=user), and the
pipeline library there (cache\pipelines\host-pipelines.bin) is shared by every build using that folder.
Afterwards test build 2 rebuilt a few hundred pipelines for two runs (stutters) and was back to normal on
the third. Launcher 1.2.2 will do the same on its next start. Other builds should be tested with HOME=lab.

## Fluxer finds, 29 Nov afternoon (studied, tests queued)

- **Pablo's `VIctory-NVIDIA-unified-memory.patch`** (Nvidia Modding, 12:07 PM; 7 commits on VIctory-NVIDIA
  main 829188e; checked: code and a measurement doc only, no SDK files). It sorts the title's memory into
  classes by the protection the title asked for (GPU read-only, write-combined, coherent, non-coherent,
  CPU only) and stops copying shader writes back for classes and sizes the title does not read. His RTX 5090
  numbers: the copy-back of shader writes ~5 ms and page-pool refreshes ~6 ms of a 31.75 ms frame; his
  safe set S3 (`VICTORY_UNIFIED_BACK=wc,coherent,cpu-only,unknown VICTORY_WC_PIECES=2
  VICTORY_WC_NO_BACK_PC=1 VICTORY_WC_NO_BACK_MIN_BYTES=1024`) gave 31.75 -> 27.0 ms in the opening with
  the picture right; the exposure the title reads back lives in copies of 64-256 bytes. He also found
  `GUARD_AHEAD` cut lock waits but not the frame, as we did. It needs main's GPU-read-only tracking, so it
  does not apply to test build 2 as is. Queued: build `pablo-unified` (main + patch, HOME=lab, own
  preload), baseline vs S3 twice. Quick version on test build 2: `VICTORY_WC_NO_BACK_MIN_KB=4` and `=1`
  (we run 1024).
- **Dissolve, `DissolveDZ/VIctory-Coolfox-Fast8gb` branch `dfm-plus-nv3`** (picture fixes): most of its
  NVIDIA picture fixes are already in our base (f9dfb76). Missing from our base and in VIctory-NVIDIA main:
  8b1399cd waterfall mask, f9de61c5 BC7 dictionary indices, 10597ed8 NaNs/half-float rounding,
  7cc0d153, 59dd62e7 (perf), ba0cbb7c (conflicts). Unique to Dissolve's tree (cool_fox lineage): ambient
  raise NaN scrub, heap samplers' point mips, faces' blend-shape map at pipeline creation, moved-texture
  check, ambient probe colour filter (foliage), BC7 channel order, raw buffer twin offset, and more.
  Branch `spike3-pic` has the 5 that apply (shader cache key changes: needs its own preload).
- **stas, `victory-stas-src.zip`** (pinned, XBOX Private): VIctory-NVIDIA daily-driver + `--low-memory`
  (`VICTORY_VRAM_BUDGET_RAM_PERCENT=30`, floor 6400 MiB): -3.8 GB commit, -3.2 GB VRAM, no fps loss on an
  RTX 5080 / 32 GB; resident RAM barely moves. Our base has `VICTORY_VRAM_BUDGET_MB`: queued
  `lowmem-a/b` = best-1 + `VICTORY_VRAM_BUDGET_MB=9728` (30 % of 32 GB).

## Evening, 29 Nov: Pablo's idea on test build 2, low-memory cap, BAR size, memory map

Test build 2 with best-1, 2 runs each (30 s from the deck, alternating):

| Setting | avg fps | 1% low | Picture |
|---|---|---|---|
| best-1 | 20.08, 19.79 | 16.5, 15.7 | reference |
| + `VICTORY_WC_NO_BACK_MIN_KB=4` | 20.84, 20.36 | 16.9, 16.5 | same (end shots match, brightness equal) |
| + `VICTORY_WC_NO_BACK_MIN_KB=1` | 20.73, 20.54 | 16.6, 16.2 | same |
| + `VICTORY_VRAM_BUDGET_MB=9728` (stas's low-memory idea) | 19.59, 19.55 | 10.7, 10.7, 3 stutters each | same; the game still held ~25 GB |

Adopted: `WC_NO_BACK_MIN_KB=4` (added to preset best-1; 1 KiB is as fast but nearer Pablo's 64 B overexposure).
Dropped: the VRAM budget cap. `VICTORY_WINDOWS_BAR_MB` 6144 / 8192 vs 4096 (2 runs each): no change in game RAM
(~25 GB) or card memory; runs noisy (free RAM 0.7-7 GB run to run). Dropped.

Pablo's own build (main 829188e + his 7 commits) in a lab home: 0.2-0.3 fps, broken picture, with and without S3:
hundreds of pipelines refused with E_OUTOFMEMORY (Windows at 46 of 50.7 GB committed). No result on his switches.

Every run on this PC: the game holds ~25 GB, all of it in RAM; 300-1,500 MB free; ~4,000 pages a second read
back from disk while playing. Memory map (diagnostics build, best-1, at the deck): 25.4 GB private, in memory:
host-address mappings 32.9 GB mapped / 13.3 GB in memory; write-combined (shared with the card) 14.0 / 5.8 GB
(windows: 657 of 6 MB; 92 of 64 MB; 61 of 32 MB); other private >= 1 MB 5.1 / 4.9 GB (3 of 1,024 MB); title
heaps 4.8 / 2.0 GB; views of title pages 4.8 / 2.6 GB; page pool 6.2 / 0 GB; process heap 1.2 / 1.0 GB.
Windows: 4,862 MB of them over 3,560 MB of title memory (1.3 GB copied twice or more). A second map naming each
mapping (file or paging-file section) is running (`memmap-diag2`, copystat.rs grouped by mapping).

## Night, 29 Nov: window grid / BAR room (no), test build 3 with the submit split (small)

Window and BAR settings on test build 2 + best-1 (2 runs each): ref 20.24 / 20.87 fps, game RAM 25.5 GB;
`VICTORY_WINDOW_KB=256 VICTORY_WINDOW_TAILS=1` 19.0 / 18.3 (windows 4,040 MB over only 2,186 MB of title memory:
more overlap, not less); `VICTORY_WINDOWS_BAR_ROOM=95` (new, spike3) + `WINDOWS_BAR_MB=8192` 20.0 / 20.0, shared
-0.8 GB but game RAM the same, 3-4 stutters; both 18.8 / 18.7. None adopted. The game's working set follows what
Windows leaves free (19-25.5 GB), so settings alone do not give RAM back.

Test build 3 (`onehome-spike3`, branch spike3-split, `onehome-spike3-split.patch` from 556a98b): test build 2 + the
VIctory-NVIDIA main fixes (FAULT_ASK/OPEN_DONE, NEW_BATCH, AVX2 word runs, SNAP/SEND_BESIDE, MEMORY_NO_WAIT; all
new switches off) + the submit split (ebcb7ce6, 680586d2, e4a9e1c6, 290ce3d3, b3b35639, 5b091e7c, 608332a3; merged
with #1925's SUBMIT_FAST_2: the split's sender records the card list itself, the line keeps the joined sync list
when not split) + `VICTORY_WINDOWS_BAR_ROOM` + the named memory map. best-1 settings, 4 pairs, alternating:

| | avg fps | 1% low | stutters |
|---|---|---|---|
| s3base (split off) | 20.56, 19.28, 20.64, 20.50 | 16.8, 10.0, 16.7, 16.4 | 0, 4, 1, 0 |
| s3split (`VICTORY_SUBMIT_SPLIT=1 VICTORY_OFF_LINE=1`) | 20.91, 20.56, 20.51, 20.74 | 11.2, 11.1, 15.5, 16.2 | 4, 5, 0, 1 |

(s3split-a: a computer-use screenshot hid the game window during its timing; may be disturbed.)
The split works (the sender takes 3.1 + 0.9 + 2.4 ms a frame; the submitting thread's own work 45.3 -> ~41.5 ms,
"sending the lists" 4.4 -> 0.1 ms) but the frame moves ~2 %: the submitting thread is still the wall (card idle
~20 ms a frame behind it). Remaining on it: list steps 21-23 ms (refreshes 11.6-12.8 ms in ~5,600 flushes, 5,000 of
them known to copy nothing), write-watch asking ~7 ms. Not adopted into best-1 (no clear fps gain); kept as the
base for the next CPU work.

## 29 Nov, late evening: windows by span or by need (no), a Tracy profile of test build 3, the WPR trace

All on test build 3 (split on) + best-1, alternating with references (30 s at the deck):

| | avg fps | 1% low | game commit | shared GPU memory |
|---|---|---|---|---|
| reference (sp-ref, nref; 4 runs) | 19.5-20.5 | 10.7-15.6 | 25.3-25.6 GB | 3.4-3.7 GB |
| `VICTORY_WINDOW_SPAN_MB=8` | 20.41, 20.48 | 10.9, 10.6 | +0.7 GB | +0.4 GB |
| `VICTORY_WINDOW_SPAN_MB=16` | 20.58, 19.82 | 11.6, 11.7 | +1.6 GB | +1.1 GB |
| `VICTORY_NEW_BATCH=1` | 19.63, 20.57 | 9.6, 15.8 | same | same |
| `VICTORY_WINDOW_REACH_NEED=1` (3 MiB headroom) | 20.30, 19.55 | 16.0, 14.2 | +0.8 GB | +1.2 GB |
| `VICTORY_WINDOW_REACH_NEED=1`, `_KB=2048` | 20.52, 20.89 | 15.8, 16.6 | same | +0.4 GB |

None adopted. Spans pull in cells nothing uses. Reach-by-need makes it worse: a cell's short window stays
alive (a descriptor slot holds it until the title rewrites the slot) after its long window is made, so the
cell is held twice: 5,910 MB of windows over 3,520 MB of title memory (1,130 windows), against 4,960 over
3,670 (815) before. Lesson: any scheme that makes a second window for the same memory loses; the overlap can
only be removed by windows that share memory (placed over one heap, or the title's memory used in place).
Next: `VICTORY_INPLACE=1` (private title memory used in place, no window copy) and
`VICTORY_PORT_CONSTANTS=1` (the 32-bit graphics memory in place), measured for memory this time.

Tracy profile of test build 3 (`tracy-split`, 30 s timed): XMA audio decoding keeps one thread ~65 % busy
(650 ms a second, 6,400 decodes a second); refresh helpers ~290 ms a second; 5 pipelines made in the timed
30 s (~1.2 s). WPR trace with VirtualAllocation (`wpr-va`): 2.5 GB .etl, 8.6 GB CSV; being read for the
three 1,024 MB blocks (game process id 20972).

Test Lab: `WPR=<profiles>`, `TRACY_ALLOC=1` (heap blocks with call stacks), `TRACY_GPU=1` (the card's time of
each host submission), `DEEP=1` (all of it plus the diagnostics build and nvidia-smi at 10 a second).

## 29 Nov, 8-8:40 PM: a texture leak found and fixed, in-place memory (no), who makes the 1 GB blocks

**20-minute soak at the deck (diagnostics build, best-1 + split):** the game's private memory went 25.9 -> 29.7 GB.
Host textures (copies of textures the title fills) grew 50,000 / 5.3 GB -> 92,000 / 8.1 GB and never went: under
host memory pressure only copies of *unmapped* title memory are let go (`residency::host_texture_idle_ms`), and
mapped ones stay however long they are idle.

New `VICTORY_HOST_TEXTURE_MAPPED_S=60` (branch spike3-mem2, `resource.rs`): under pressure, mapped copies idle 60 s
go too (the title fills them: the next use uploads them again). Soak with it: host textures flat at ~42,600 / 4.8 GB,
private 26.9 GB at the end (-2.8 GB), 1% low at the 18-minute mark 9.8 vs 7.6, stutters 2 vs 11, average 16.2 vs 16.4;
end screenshots match. Speed pairs (texmap-a/b vs tref-a/b) queued before adopting.

| | avg fps | 1% low | commit | |
|---|---|---|---|---|
| `VICTORY_INPLACE=1` | 12.68 | 8.25 | 25.5 GB | only 76 windows (482 MB) in place, 633 turned down (page-pool views); the card reads RAM over the bus |
| `VICTORY_PORT_CONSTANTS=1` | 7.52, 15.93 | 6.8, 10.7 | +0.2-0.5 GB | |
| references (iref) | 20.40, 20.78 | 14.8, 16.3 | 25.3-25.4 GB | |

Both in-place options dropped.

**WPR trace (VirtualAllocation, game pid 20972), allocations of 1 GiB or more:** the 1 GiB blocks are the NVIDIA
driver's, not VIctory's code: two reserved at start by `nvgpucomp64.dll` (NVIDIA's shader compiler), one by
`nvwgf2umx.dll` on "D3D Background Thread 1", and one reserved and committed whole by the submitting thread through a
kernel-mode call (a D3D12 resource the driver backs). The title's own memory: 0x100200000 + 1.17 GB and 0x149600000 +
2.2 GB (write-watch), 2 x 24 GB and 9 + 5 + 6 GB reservations (address space only).

Ported, queued: `VICTORY_SEND_TRIM=1` (VIctory-NVIDIA 158d317: send spares trimmed to 16 MiB under pressure; up to
768 MB). Queued from the memory research: `VICTORY_TEXTURE_FIRST_UPLOAD_MB=0` (soak; a RAM/VRAM leak fix of launcher
1.2.4) and `VICTORY_ALIAS_TARGETS=0` (car paint colour fix of 1.2.3; costs VRAM).

Speed pairs, 30 s at the deck (best-1 + split):

| | avg fps | 1% low | commit |
|---|---|---|---|
| `VICTORY_HOST_TEXTURE_MAPPED_S=60` (texmap-a/b) | 20.43, 21.23 | 11.7, 17.1 | 25.7 GB |
| reference (tref-a/b) | 21.06, 20.98 | 11.3, 16.2 | 25.3-25.6 GB |
| `VICTORY_SEND_TRIM=1` (sendtrim-a/b) | 20.37, **13.78** | 12.9, 12.3 | 25.0-25.4 GB |

Texture fix: no cost at the start (the saving builds up over minutes): **adopted** in the new preset **best-2**
(test build 3 + best-1 settings + submit split + `VICTORY_HOST_TEXTURE_MAPPED_S=60`). Send trim: one run fell to
13.8 fps; two more runs queued before deciding. `VICTORY_FLUSH_SKIP_KNOWN=1` (helper's change, reviewed and fixed,
413fb31) applied to test build 3 (off by default) and queued as flushskip-a/b vs fref-a/b.

20-minute soaks at the deck (diagnostics build), at about the 18-minute mark:

| | private memory | host textures | avg fps | 1% low | stutters |
|---|---|---|---|---|---|
| reference (memsoak-diag) | 29.7 GB, rising | 92,000 / 8.1 GB, rising | 16.4 | 7.6 | 11 |
| `VICTORY_HOST_TEXTURE_MAPPED_S=60` | 26.9 GB, flat | 42,600 / 4.8 GB, flat | 16.2 | 9.8 | 2 |
| `VICTORY_TEXTURE_FIRST_UPLOAD_MB=0` (launcher 1.2.4's fix) | 27.3 GB, flat | 67,000 / 6.5 GB, flat | 17.4 | 8.0 | 12 |

Both stop the growth; the texture idle rule saves more. Both together queued (`both-soak-diag`).
`VICTORY_ALIAS_TARGETS=0` (car paint fix): 20.76 / 20.16 fps vs 20.93, VRAM +0.2 GB; the deck shows no cars, so the
fix itself cannot be judged there. Not adopted yet.

CPU and memory changes on test build 3 + best-2's settings (30 s at the deck, alternating):

| | avg fps | 1% low | notes |
|---|---|---|---|
| `VICTORY_FLUSH_SKIP_KNOWN=1` (flushskip-a/b) | 19.91, 20.35 | 11.0, 16.1 | works as meant ("on several threads" 5,354 -> ~640, "known to copy nothing" the same) but refreshes stay 13-14 ms: checking on the submitting thread costs what waking the helpers did |
| reference (fref-a/b) | 21.07, 20.19 | 15.7, 15.6 | |
| `VICTORY_SEND_TRIM=1` (a-c) | 20.37, 13.78, 20.03 | 12.9, 12.3, 15.4 | no commit change; not adopted |
| reference (fref-c) | 20.29 | 11.2 | |

Not adopted: flush skip (=1). Queued: `=2` (the page array alone), the audio change (`VICTORY_XMA_FAST=1`), both
texture fixes together (soak), and the idle buffer-copy release (`VICTORY_BUFFER_COPY_IDLE_S=30`, PR #3500 ported,
reviewed twice: soak + speed pairs).

## Correction (29 Nov, 9:40 PM): `VICTORY_WC_NO_BACK_MIN_KB=4` breaks the player's face

The owner saw the player's face and hair stretched into spikes on one side in the Test Lab's pictures. Zoomed end
shots of 16 runs: all 7 runs with the default (1024) are clean; every run with `WC_NO_BACK_MIN_KB=4` (wc4, bar6g,
s3base, s3split, nref, iref, tref, xref) or `=1` (wc1) shows it. Pablo warned that what the title reads back lives
in small copies; a face's blend shapes are evidently among them. It was adopted on "end shots match, brightness
equal" without zooming on the head: the check missed it.

Taken out of presets best-1 and best-2 (old copies in Data\Presets\old) and out of every queued test. Its +0.7 fps
is gone with it. All comparisons since were made with it on both sides, so they still hold relative to each other.
New picture check: zoom on the player's head in the end shot.

Late night (29 Nov, ~10 PM):
- `VICTORY_XMA_FAST=1` (audio, same samples): 19.60, 19.23 fps vs 20.10, 18.26; whole-PC CPU use 95 % vs 99 %;
  1 % lows 10.1, 9.7 vs 15.0, 11.3 (noisy). Two more pairs queued.
- Both texture fixes together (soak, `FIRST_UPLOAD_MB=0` + `MAPPED_S=60`): private ~27.1 GB, host textures ~5 GB at
  18 minutes: no better than `MAPPED_S=60` alone (26.9 GB). Only `MAPPED_S=60` kept.
- Tracy markers (Test Lab): the submitting thread's stages (submit:/sending:/landing:) are Tracy zones now, plus
  zones on list steps, refreshes, flushes, fills, textures, write-watch asks and the wide hand-off; the "host:
  submit" and "heap pass: card copies" zones match again. A `DEEP=1` run of best-2 is queued.

Idle title-buffer copies (PR #3500 port, `VICTORY_BUFFER_COPY_IDLE_S=30`, card-side copies kept by default):
the 20-minute soak let nothing go (no "let go" line; buffer copies 4,350 / 5.76 GB as in the reference 4,322 /
5.68 GB; private 26.6 vs 26.9 GB). Speed pairs 19.99, 20.49 fps vs 19.00, 19.47 (0.1 % lows 5.0, 4.9 vs 10.3, 6.9):
with nothing let go, noise. A soak with `VICTORY_BUFFER_COPY_IDLE_CARDS=1` (copies with a card side may go too) is
queued. Also queued: `VICTORY_WRITTEN_INDEX=1` (reviewed, rebuild-storm fixed: a diagnostics pair to read its
counters, then speed pairs) and `VICTORY_IDLE_RECLAIM=1` + `VICTORY_SCRATCH_AT_LANDING=1` (from 1b4b6cd, reviewed;
fetch buffers now shrink to their peak after 10 s: soak + speed pairs).

29 Nov, ~11 PM:
- `VICTORY_XMA_FAST=1`, 4 pairs: 19.6, 19.23, 17.6, 20.11 (avg 19.1) vs 20.1, 18.26, 19.34, 20.02 (avg 19.4). No gain;
  not adopted (whole-PC CPU 95 vs 99 % in the first pair only).
- `VICTORY_WRITTEN_INDEX=1`: its counters show only ~25 checks a frame with the tables emptied after ~3.5 questions,
  so the index is rarely used: the hotspot was overestimated (the helper's "1,000-6,000 a frame" was a guess).
  written-a 19.73; dropping it unless the speed pairs surprise.
- `VICTORY_FLUSH_SKIP_KNOWN=2`: 20.21, 20.22 vs 19.78 (other reference 13.66, an outlier). Maybe +0.4; unclear.
- Deep run (`DEEP=1`) of best-2: worked end to end (GPU zones per submission: host.rs:7158 is the main one, 0.49 ms
  mean, the card busy 16 % of its span), but too heavy: Tracy captured only 70 s of game time in 4:37 (heap events
  with 24-frame call stacks for every 64 KiB block flood the client) and the deck was not recognised. The submit
  stages are not zones in a diagnostics build (its timeline spans are the diagnostics' own). Queued instead:
  `tracy-stages` (TRACY_GPU=1, no diagnostics: stage zones + GPU zones) and `tracy-heap` (TRACY_ALLOC=1 with blocks of
  1 MiB or more and 12-frame stacks).

## 29 Nov, ~11:55 PM: the submitting thread's stages, profiled (tracy-stages, TRACY_GPU=1, best-2)

Timed 30 s at the deck, ~298 submissions a second (~15 a frame). On the submitting thread:

| stage | ms per second | per submission |
|---|---:|---:|
| host: submit (all of it) | 712 | 2.39 ms |
| refreshes ahead of writes (refresh front) | 237 | 0.79 |
| of which waiting on / running the wide helpers | ~255 (hand off and wait) | |
| the lists' steps | 132 | 0.44 |
| asking the write watch (ask once, all) | 114 | 0.38 |
| steps given to the card | 60 | 0.20 |
| copies in the card's memory | 57 | 0.19 |
| title bytes under flights' writes | 32 | 0.11 |
| the submission lock | 31 | 0.10 |
| waiting for the heaps' records | 24 | |

Other threads: landing (spread over threads) 722 ms/s, the sender thread 279 ms/s (the lists 279, card copies 179).
The refresh front and its hand-off to the helpers is the biggest single piece (~12 ms a frame): the stale-flag change
(being built) targets it. Next: asking the write watch (~6 ms a frame), the lists' steps (~7 ms a frame).

Speed pairs (best-2 base): `VICTORY_IDLE_RECLAIM=1 VICTORY_SCRATCH_AT_LANDING=1`: 20.51, 20.46 vs 19.84, 20.07 (+0.5);
memory the same in the soak (no saving). `VICTORY_ASK_FIRST=1`: 20.28, 19.91 vs 19.22 (13.77 an outlier); commit
+0.7 GB. `VICTORY_WRITTEN_INDEX=1`: 19.73, 19.2 vs 18.82: dropped (rarely used). Three more pairs of lists and
ask-first queued.

## 30 Nov, 12:30 AM: list trimming adopted into best-2; ask-first dropped

- `VICTORY_IDLE_RECLAIM=1 VICTORY_SCRATCH_AT_LANDING=1`: 20.51, 20.46, 20.27, 20.37, 20.64 (avg 20.45) vs references
  19.84, 20.07, 19.22, 20.36, 20.20 (avg 19.94; one more at 13.77 left out as an outlier); same 1 % lows; heads clean.
  No memory saving in the soak. **Adopted into best-2.**
- `VICTORY_ASK_FIRST=1`: 20.28, 19.91, 19.87, 19.86 (avg 19.98) vs 19.94; lows a little worse; commit +0.2-0.8 GB.
  Dropped.
- Built and on test build 3 (off by default), queued: `VICTORY_STALE_PUSH=check` runs (stale flags pushed by writes,
  two independent brainstorms' top idea; check mode uses the old answers and counts disagreements; =1 only after a
  review and zero disagreements), the memory-owner diagnostics and tile probe, the texture staging/spare/pool
  soaks (`VICTORY_STAGING_SPARES=1`, `VICTORY_STAGING_SHORT=1`, `VICTORY_POOL_CLASSES=fit`).

## 30 Nov, ~1 AM: the memory census answers, the tile probe works, a 2 GB texture padding find

- **Tile probe (`VICTORY_TILE_PROBE=1`) on the RTX 5070 Ti:** an independent device; tiled resources tier 4, GPU upload
  (BAR) heaps offered. Two reserved buffers mapped onto the same tiles of one GPU-upload heap: the card and the CPU see
  the same bytes through both; a card write through one shows in the other and in the CPU mapping; remapping works;
  the device stands. **Windows over shared tiles are possible on this driver.**
- **Memory by owner (`memdiag-owners`):** windows 759 alive, 4,628 MB (BAR 654 / 3,980 MB, PC memory 96 / 588 MB, card
  with CPU side 9 / 60+60 MB). Their 64 KiB pages: 4,628 MB in all, 3,366 MB distinct (1,144 MB in two windows or
  more): shared tiles would hold 3,366 MB (-1,262 MB); tiles only for pages ever copied: 2,426 MB (-2,201 MB).
  Title buffers' copies: 3,424, 1,089 MB on the card + 1,089 MB CPU side. The title's page pool: 3 sections, 7,131 MB,
  6,817 MB committed (95.6 %). The 401 MB block of ours: the audio heap (`audio.rs:110 heap_alloc` < `ApuAlloc`); the
  94 MB one: `XMemAllocDefault`.
- **Texture pool (`poolstats-soak-diag`):** 77 blocks, 4,928 MB; 41,160 textures hold 3,941 MB; 967 MB free in holes.
  **38,967 textures could lie at multiples of 4 KiB and do not: 2,537 MB where they would take 539 MB (-2.0 GB).**
  The launcher 1.2.2 sets `VICTORY_POOL_SMALL=0` (from a fork that saw two device losses on AMD with 4 KiB placement);
  our base's default is on. Queued: `VICTORY_POOL_SMALL=1` soak + speed pairs (watch for device loss, picture).
  Staging: 6 blocks of 64 MiB (384 MB), none empty, 59 MB live: the spare cap cannot help; the give-back can.
- **Stale flags:** old-code check runs (stalecheck-a/b, ~78 frame lines each): the must-be-0 counter was 0 in all but
  1 and 2 lines (=1 each), which the reviewer showed can be races; the fixed build splits races from misses
  (stalecheck2-a/b queued). `stale-rc` (=1 with VICTORY_REFRESH_CHECK=1) and `staleref-rc`: 0 'stale after its
  refresh' warnings each. =1 told 3,775 of 7,113 checks a frame clean by the generations. Speed pairs queued.

## 30 Nov, ~2 AM: skipping sound fixed (VICTORY_XMA_PRIORITY=2), adopted into best-2

The person heard sound skipping. `VICTORY_XMA_STATS=1` (new) logs, every 10 s, the gaps between the XMA decoding
thread's passes. Base (best-2): longest gap 35-76 ms, 65-156 gaps of 10 ms or more and 1-11 of 30 ms or more every
10 s; the thread normal priority under our above-normal/highest GPU threads. `VICTORY_XMA_PRIORITY=2` (new, the thread
at THREAD_PRIORITY_HIGHEST): longest gap 5.4-13 ms, 0 gaps of 30 ms (one 13 ms gap in 60 s); its passes' wall time
fell from 250-580 to 28-160 ms a second (it had been preempted mid-pass). `VICTORY_XMA_FAST=1` alone: no change in
gaps. fps (deck, PresentMon): base 18.74 / 19.39, prio 18.85, both 18.87 / 19.26, fast 20.77: the same.
The "left the ring with nothing decoded ahead" counter reads ~99 % in every run: the title takes blocks as soon as
they are there, so it does not measure skips; the gap counter does.
Also read: small placement (POOL_SMALL=1) 19.83 / 18.62 vs 19.49 / 19.34: no fps change (memory and picture still to
read); stale push 20.29 / 20.31 vs 20.90 / 20.23: no fps change.
