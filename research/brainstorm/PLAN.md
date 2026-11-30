# Combined plan from the four brainstorms (29 Nov, ~11:30 PM EST)

Sources: memory-architecture.md, textures-vram.md, other-emulators.md, cpu-submit.md (this folder).

## Key facts the brainstorms established
- Card memory counts toward commit like RAM (Windows charges backing for it). Moving bytes to the card saves RAM,
  not commit; commit falls only with fewer bytes in total or file-backed bytes. WINDOWS_BAR confirmed this.
- Host textures live only in card memory (64 MiB default heaps), no RAM side of their own.
- The submitting thread does ~22 ms of CPU in a ~48 ms frame; ~62 % of its time it waits (locks, wake-ups).
  The whole CPU is nearly full (~9.6 of 12 threads busy). Moving work to other threads cannot help; removing
  work and removing waits can. The title waits only 1 ms at presents; the card idles 16-22 ms a frame behind us.

## Speed (the submitting thread)
1. **Stale flags pushed by writes** (cpu-submit #1 and other-emulators #1 agree; Ryujinx/yuzu/Xenia do it):
   the write journal marks the copies (or 2 MiB chunks) a write touches, so a clean refresh check is one atomic
   load instead of two locks + a tree walk (~5,000 a frame), and the 174 MB heap refresh copies only changed
   chunks. Est. -4 to -10 ms. Step 0: a diagnostics mode that computes both answers and counts disagreements
   (new 'clean' vs old 'changed' must be 0).
2. `VICTORY_ASK_FIRST=1` (existing, never tested): queued (askfirst-a/b).
3. Guard churn (~370 blocks a frame re-protected and faulted open, ~25-30 ms of CPU across threads): counters
   first; then keep hot blocks open and check them by hash.
4. Small A/Bs: tiny refreshes copied without checking; one fault opens 256 KiB.

## Memory
1. **Bigger page file** (zero code, owner at the PC): the commit limit (50.7 GB, 46 used) is the immediate wall.
2. **Windows on shared 64 KiB tiles** (memory-architecture #2 and other-emulators #2 agree; Xenia's design):
   overlapping windows share tiles. Est. -1.3 to -2.6 GB commit, -0.9 GB RAM. Large; a probe first (tile
   mappings on a CPU-visible card heap on this driver; some tile mappings remove the device).
3. **Page pool on a temporary file** (xmem.rs; PR #2461): -4.5 to -6.2 GB of Windows commit, RAM unchanged.
   Medium; risk: slower first touches while loading, disk writes.
4. **Textures:** staging given back after its copy (-0.4 GB RAM, small, no picture risk); pool packed by size
   (-0.35 to -0.55 GB commit, no picture risk); cold textures shrunk to small levels (0.8-2 GB; census first;
   needs its own shader warm-up).
5. File-backed system-memory GPU buffers (-1.5 to -3 GB commit), probe first.

## Diagnostics first (cheap, already queued or small)
- poolstats-soak-diag (queued), census-probe-diag (queued), the IDLE_RECLAIM / bufcards soaks (queued).
- A run splitting the 5.8 GB of GPU-visible RAM by owner, counting windows' distinct pages and committed pool.
- `VICTORY_CARD_WINDOWS_MB=0`: should drop commit with RAM flat.

## Rejected (with reasons in the four notes)
In-place card reads, pool in VRAM, SEC_COMMIT for the pool, Offer/Discard/MEM_RESET/Evict on copies, compressing
copies, working-set trimming, per-list parallel submit, refreshing a submission ahead, card-side refresh copies
of window memory, SUBMIT_FRAMES=2 (title waits only 1 ms), residency priority (no overcommit), sampler feedback.
