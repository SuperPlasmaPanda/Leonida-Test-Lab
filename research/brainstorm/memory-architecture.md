# Brainstorm: a new way to keep host copies of the console's memory (RAM and commit)

Written 29 Nov 2026 (EST; the clock was not available). Research and design only: nothing was built, run or
changed on the PC or in `/home/claude/spike` (branch `spike3-mem2`, read only). Paths are under
`/home/claude/spike/crates/` unless they say otherwise. Sibling notes: `textures-vram.md` (textures, render
targets, the texture pool) and `cpu-submit.md`. This note covers everything else that holds copies of title
memory: windows, title-buffer copies, the page pool, and the system-memory buffers around them.

---

## 0. The numbers everything below uses

Sources: `shared/data/memmap-diag2-lines.txt` (deck, diagnostics build, best-1 + split, 22:40 UTC),
`shared/data/texmap-soak-memory-lines.txt` (end of the 20-minute soak with `HOST_TEXTURE_MAPPED_S=60`), the
memory map in the briefing (section 7) and RESULTS.md.

| What | Value | Where from |
|---|---|---|
| game private memory (commit) | 25.4-25.5 GB, 18.8 GB of it in RAM | memmap-diag2 `memory:` line |
| same, end of soak | 26.9 GB, 20.4 GB in RAM; PC 1.86 GB free, 2.5 GB of commit left | texmap soak |
| Windows commit | 46 of 50.7 GB | briefing |
| windows (host copies of title memory outside buffers) | 796 alive, 4,854 MB, over 3,546 MB of title memory | `memory, windows:` line |
| of the windows' bytes, ever copied | 3,143 MB | `what holds it:` line |
| of the windows, asked for without a length | 506 windows, 3,036 MB | same |
| span between the lowest and highest address asked in each window | 1,746 MB | `memory let go` line |
| windows in card memory the CPU maps (BAR) | 657 x 6 MB = 3,942 MB (the `WINDOWS_BAR_MB=4096` cap) | briefing memory map |
| windows left in the PC's memory | 4,854 - 3,942 = ~912 MB | arithmetic |
| title-buffer copies | 4,334 - 796 = 3,538 copies, 5,829 - 4,854 = ~975 MB | `memory:` line |
| copies with a side in card memory (incl. BAR windows) | 3,426 copies, 5,011 MB, so ~1,070 MB besides BAR windows | soak `host copies in the card's memory` |
| card memory | 12.6 of 14.95 GB budget (84 %); PC memory shared with the card 3.5-4.5 GB | both files |
| window churn | 995 windows (6,152 MB) let go in 20 min: about 0.8 a second | soak |
| page pool | one 6.2 GB paging-file section (`SEC_RESERVE`), 4.1 GB in RAM; the title's views of it 4.6-4.8 GB committed | briefing, RESULTS |
| private map | write-combined 14.0 GB (5.8 in RAM), other private >= 1 MB 5.1 (4.9), title heaps 4.8 (2.0), process heap 1.2 (1.0) | RESULTS 29 Nov evening |

### The commit model (this decides which ideas can save commit)

- 14.0 + 5.1 + 4.8 + 1.2 = 25.1 GB, which is the 25.4 GB private figure. So the 14.0 GB "write-combined"
  category, 8.2 GB of which is not in RAM, is charged to the game's commit. It holds the 657 BAR windows
  (card memory) and blocks of 64 MB that match the card-memory texture blocks. **Card memory is charged as
  commit** (WDDM keeps a backing store for each allocation). Public reports agree: a 1 GiB D3D12 heap took
  about 1 GiB of commit ([NVIDIA forum](https://forums.developer.nvidia.com/t/rtx-spark-on-windows-cuda-allocations-consume-system-commit-even-with-96-gib-dedicated-gpu-memory/386453));
  "video memory ... is only limited by the total system commit limit" ([DirectX blog, 2017](https://devblogs.microsoft.com/directx/?p=885)).
  `textures-vram.md` section 0 came to the same conclusion.
- Our own test agrees: `WINDOWS_BAR_MB=4096` cut shared memory by 2.9 GB, but game commit stayed about the same.
  6 and 8 GB changed nothing.
- So there are three different savings, and an idea must say which one it gives:
  - **RAM** (the paging, ~4,000 pages a second read back, the lows). Moving bytes into card memory saves RAM.
  - **Commit** (the hard failure: E_OUTOFMEMORY at 46 of 50.7 GB). Only fewer bytes in total, or bytes backed
    by a file, save commit. Moving bytes between RAM and card memory does not.
  - **Card memory** saves commit too, and makes room for RAM bytes to move to the card.
- The page pool section's commit is charged to Windows, not to the game's private bytes. The Test Lab's
  "game commit" column will not show savings there. Read "Windows commit".
- The game's working set follows whatever RAM Windows leaves free (19-25.5 GB). A RAM saving shows up as more
  free RAM, fewer pages read back and better 1 % lows, not as a smaller working set. Judge RAM ideas by free
  RAM, hard faults per second and lows over the soak.

### Where the copies' bytes are today (deck)

| Bucket | Bytes | Kind of memory | Commit |
|---|---|---|---|
| BAR windows | 3.94 GB | card memory | yes |
| windows in the PC's memory (made after the card passed 80 % of budget, so most likely one side, read over the bus) | ~0.91 GB | RAM | yes |
| duplicated window bytes (overlap of the 2 MiB reach, and multi-cell windows over single-cell ones) | 1.31 GB of the 4.85 | (inside the two rows above) | |
| title-buffer copies, small, one side | ~0.8-0.95 GB | RAM (`shared_buffer`, write-back, read by the card over the bus) | yes |
| card sides of big buffers and ray-tracing arenas, plus their CPU sides | ~1.07 GB + the same in RAM | card + RAM | twice |
| page pool (the title's physical pages) | 4.1 GB in RAM, about 4.5-6.2 GB committed | RAM | yes (Windows' commit) |
| other GPU-visible system memory (upload pools, texture staging, send memory, scratch, fetch buffers, host lists' command memory) | the rest of the 5.8 GB write-combined resident, ~2-3 GB, **not split by owner anywhere yet** | RAM | yes |

---

## Step 0 (before any of the ideas): one census run, no change to behaviour (~1 day)

A diagnostics-only line, `memory by owner` (`victory-gpu/src/copystat.rs`, beside `log_memory_map`, using its
`in_memory()` with `K32QueryWorkingSetEx`), once a minute:
- RAM in the working set and bytes committed, grouped by what made them: BAR windows, RAM windows, single-sided
  title-buffer copies (split by the title's UAV flag, see idea 4), CPU sides of card copies, the pool.rs blocks
  (`UPLOADS`, `SHARED`, `STAGING`), send memory (`host/send.rs`), list upload pool (`host.rs` ~2830), scratch
  chunks, fetch/read-back buffers. One counter per creation site, added where the buffer is made.
- Windows: bytes of **distinct** 64 KiB granules ever copied (one bitmap over title addresses). This gives idea 2's
  real saving. Today we only have 3,143 MB "ever copied" summed over windows, which counts overlap twice.
- Page pool: committed slices (popcount of `Section.committed`, `victory-hle/src/modules/xmem.rs`). This gives idea
  1's real saving.
- Title buffers: count and bytes by the title's `ALLOW_UNORDERED_ACCESS` flag.

Queue file (the lead queues it):
```
census-diag
REPO=E:\Games\GTA 6\Leonida Test Lab\Data\Builds\onehome-spike3
HOME=user
LAUNCHER=1
EXTERNAL=deck
FEATURES=diagnostics
TARGET=target-diag
VICTORY_MEMORY_OWNERS=1
(+ best-2 settings)
```

Also a model check with no code: `VICTORY_CARD_WINDOWS_MB=0` (existing switch, `shadow.rs window_card_most`) in
a diagnostics pair. If card memory is charged as commit, game commit falls by about the windows' card sides
while RAM stays flat. This is a check only, not a candidate: the windows it touches would be read over the bus.

---

## Ranked shortlist

### 1. The page pool backed by a temporary file instead of the paging file

**How it works.** The title's 6.1 GiB of physical pages are one paging-file section (`SEC_RESERVE`). A page is
committed the first time a view shows it (`xmem.rs commit` / `Section::commit_shown`) and is never given back. A
section backed by a data file charges no commit: the file is its backing store. Pages the title writes stay
in RAM exactly as now. When Windows trims them, they go to the file instead of the paging file, and they come
back from the file. Same I/O as today, different destination.

**In our code.**
- `victory-hle/src/modules/xmem.rs XMemAllocatePhysicalPages`: under `VICTORY_POOL_FILE=1`,
  1. `CreateFileW` a file in `%LOCALAPPDATA%\victory\pool-<pid>.bin` with `FILE_ATTRIBUTE_TEMPORARY |
     FILE_FLAG_DELETE_ON_CLOSE`, marked sparse (`FSCTL_SET_SPARSE`) and sized to the pool.
  2. `CreateFileMappingW(file, PAGE_READWRITE | SEC_COMMIT, ...)` instead of `INVALID_HANDLE_VALUE |
     SEC_RESERVE`.
  3. Keep the file handle in `Section`.
- `xmem.rs commit`: a no-op for a file-backed section, as it already is on Wine. Everything else (placeholders,
  `MapViewOfFile3`, the whole-section `Section::window`, guards, `inplace::beside`) works unchanged on a
  file-backed section.
- Fall back to the paging-file section if the file can't be made (disk full, odd file system).
- Open PR #2461 (`VICTORY_FILE_BACKED_PAGES=large`) did this on VIctory-NVIDIA main. Use it as a reference, but
  write it against our xmem: main's `Section::new` differs.

**Expected saving.** Windows commit -(pool committed). Today that is the slices ever shown. The title's views
alone are 4.6-4.8 GB committed, and the section is 6.2 GB, so **-4.5 to -6.2 GB of Windows commit** (46 -> about
40-41.5 of 50.7). Step 0's popcount gives it exactly. RAM: unchanged. Card memory: unchanged. The game's own
"private" figure does not move (the section was never in it).

**CPU on the submitting thread.** None in steady play.
- The first touch of a never-written page reads a hole of the sparse file. That is a paging read that returns
  zeros, slower than today's demand-zero fault (roughly tens of µs per 64 KiB cluster against ~1 µs).
- That cost falls almost all on loading and on DirectStorage writes into new pages (the 24 I/O workers), not on
  the submitting thread. Measure the load time.

**Picture risk.** None expected: the same bytes, the same views.

**Other risks.**
- Disk: up to 6.2 GB of sparse file on the system SSD, written only when Windows trims dirty pages, as the
  paging file is today. Choose `%LOCALAPPDATA%`, not `E:`, unless E: is the faster SSD.
- Defender may scan the file on close. `FILE_ATTRIBUTE_TEMPORARY` helps. Check that exit time stays normal.
- At exit, dirty pages may be flushed to a file about to be deleted. If exit is slow, `DiscardVirtualMemory` the
  whole-section view before closing.

**Effort.** 2-3 days with review (about 120 lines in xmem.rs, plus an info line: "the title's page pool is backed
by a temporary file, N MB").

**Test.**
- `poolfile-soak` vs `memref-soak` (20 min, diagnostics): Windows commit over time in
  `Internal\<label>-memory.csv`, free RAM and hard faults in `pc-activity.csv`, disk writes, load time to the deck.
- Speed pairs `poolfile-a/b` vs `pref-a/b` (plain build).
- Head-zoom end shot.
- Proof line: the new info line in `ztrx.err`.

**Kill it if** load time grows more than ~10 s, or disk writes stay high in steady play.

### 2. Windows share one physical copy per 64 KiB of title memory (reserved buffers over a tile pool)

**The twist on the lessons.** "Any scheme that makes a second window for the same memory loses" held because
each window was its own allocation. Here a window is only a GPU address range (a reserved buffer, no memory
of its own), and its 64 KiB tiles are mapped onto one shared pool. Each 64 KiB of title memory has one tile,
whichever and however many windows show it. Overlap costs nothing. A short window kept alive by a descriptor
slot next to a long one costs nothing, because they show the same tiles. That reverses the reason
reach-by-need, tails and finer grids lost.

`watch::PAGE` is already 64 KiB, the same as the card's tile, so the existing per-page bookkeeping maps one to
one.

**How it works.**
- A tile pool: heaps of 64 MiB in card memory the CPU maps (`D3D12_HEAP_TYPE_GPU_UPLOAD`, as BAR windows use
  today, `host.rs mapped_card_buffer`). Each heap has one placed buffer over all of it, mapped once, so a tile's
  CPU address is the heap's base plus the tile's offset. A free list hands out tiles. Tiles given back rest two
  seconds before reuse (pool.rs's rule).
- A directory: title granule (address >> 16) -> tile, with a count of the windows that map it.
- A window = `CreateReservedResource` of its present size (6 MiB for a cell plus reach, or k x 4 MiB for
  multi-cell asks). Its tiles are mapped with `UpdateTileMappings` onto the directory's tiles. Reserved
  resources may take tiles from several heaps (tiled resources tier 2+; the 5070 Ti is tier 3+).
- **Lazily**: a granule gets a tile the first time a refresh copies into it. Until then the window shows
  nothing there, and the card reads zeros (tier 2 rule). Today an uncopied part of a window is a freshly made,
  zeroed buffer, so the picture is the same.
- CPU writes (refresh) go to the tile's CPU address. Shaders read through the window, the same memory.
- The mapping calls are gathered and made once per submission, in a submission-time step on the queue, as
  `tiles.rs` already does for textures (`queue.UpdateTileMappings`, `crate::host::tiles_mapped_on`). They are
  not made under the `LOOSE` lock. A window can't be used before that submission anyway.

**In our code.**
- New module `victory-gpu/src/wintiles.rs` (pool, directory, gathering of mappings, counters). The project
  already has two users of reserved resources to copy from: `tiles.rs` and `alias_rt.rs`.
- `shadow.rs loose()`: with `VICTORY_WINDOW_TILES=1`, instead of `window_mapped_for` / `shared_buffer` /
  `window_card_for`, a reserved buffer, with `Shadow.data` null and a new `tiles: Option<WindowTiles>`.
- `shadow.rs Shadow::copy` and `Shadow::take` (and `copy_stale`, `take_all`): write through the tile's CPU
  address. They already work page by page (`PAGE` = 64 KiB), so this is an array index per page.
- `shadow.rs Drop for Shadow` / `let_go_idle`: unmapping is not needed. The directory counts down and frees a tile
  at zero (after its rest).
- `copystat.rs`: a line with the tiles in use, granules shared by 2+ windows, `UpdateTileMappings` calls and µs.
- Phase 2: move `Copied.pages` (the last-copied stamp per page) from each window into the directory, so a page
  shown by two windows is refreshed once, not once per window.

**Expected saving (deck numbers).**

| | Before | After, eager (whole window extents mapped) | After, lazy (only granules ever copied) |
|---|---|---|---|
| bytes of windows | 4,854 MB | 3,546 MB (distinct) | ~2,300-3,100 MB* |
| in BAR (card memory) | 3,942 MB | all of it, if under the room rule | all of it |
| in the PC's memory | ~912 MB | 0 | 0 |
| **commit** | 4,854 MB (+ up to ~0.9 GB of card sides if those windows have them) | **-1.3 GB** | **-1.75 to -2.55 GB** (up to -3.4 GB with card sides) |
| **RAM** | | **-0.9 GB** | **-0.9 GB** |
| **card memory** | | -0.4 GB | -0.85 to -1.6 GB |

\* 3,143 MB ever copied, counted per window. If overlapping pages were copied in the same proportion as the
overlap, distinct is 3,143 x 3,546 / 4,854 = ~2,300 MB. Step 0 gives the real figure.

After it, the card falls from ~84 % to ~74-77 % of its budget. That is under the 80 % room rule, so new windows
stop landing in the PC's memory (today they do once textures fill the card). The ~0.9 GB of windows the card
now reads over the bus move to card memory. That can only help the card, which has ~20 ms a frame of slack.

**CPU on the submitting thread.**
- Phase 1: about the same as today. The pointer per page is one array read beside a 64 KiB copy.
- `UpdateTileMappings`: at about 0.8 new windows a second, a handful of new granules a frame, one batched call
  per submission at most. `tiles.rs`'s counters give the cost per call on this driver. Expect tens of µs.
  Loading makes ~800 windows, which may lengthen loading slightly.
- Phase 2 can save time. 1.3 GB of the 4.85 GB of windows (27 %) is duplicated today, and each duplicate page
  the title writes is refreshed twice.
- If anything adds CPU work, it must stay off the submitting thread (the mapping step) or be shown free in speed
  pairs.

**Picture risk.** Low-moderate.
- The order of mapping and use: same queue, mapping first. Copy the `tiles.rs` rules. Lists on other queues
  need the same care `tiles_mapped_on` takes.
- A granule mapped late reads zeros for one submission, exactly as an uncopied window does today.
- Reserved buffers use 64 KiB GPU pages where a committed 6 MiB buffer may use 2 MiB ones. That means more card
  TLB misses on vertex fetch: card time, not CPU, and the card has slack. Watch GPU busy in a `TRACY_GPU=1` run.
- Head zoom and meshes (vertex data lives in windows).

**The big unknown, settled first by a probe** (`VICTORY_WINDOW_TILES_PROBE=1`, a diagnostics run of its own,
because a refusal can remove the device):
1. At the first sweep: a 64 MiB `GPU_UPLOAD` heap (buffers only), a placed buffer over it, mapped.
2. A 6 MiB reserved buffer whose 96 tiles are mapped out of order, a CPU pattern written through the placed
   buffer, then a card copy of the reserved buffer to read-back.
3. Compare. Log the HRESULT, the µs per call and any device-removed reason.
4. Then the same with `D3D12_HEAP_TYPE_CUSTOM` + write-combine + L1, which the GPU-upload spec calls equivalent.

Two warnings from what we know:
- `inplace.rs` (lines 29-31) found that tile mappings into heaps opened from a file mapping **remove the
  device**.
- The old D3D12 heaps spec says BAR (L1, write-combine) heaps "must create both a heap and resource together".

If both heap kinds refuse, the fallback is a pool in plain card memory (`DEFAULT`). Its tiles are filled by card
copies from an upload ring, recorded by the sending thread (SUBMIT_SPLIT). That costs roughly +1-2 ms a frame on
that thread for ~1,000 runs a frame, and is acceptable only if speed pairs say so.

**Later phases** (each only if the census pays for it):
- 2b. Key the directory by the physical page (section, slice) instead of the title address, so two title
  addresses that map the same pool page share a tile. The title's views (4.6-4.8 GB) are smaller than the pool
  (6.2 GB), which says there is little aliasing by bytes. Step 0 can count it. Expect 0-0.3 GB. Remaps must then
  re-map tiles: more risk.
- 2c. Re-test window spans, reach-by-need and tails for CPU. With shared tiles they cost no memory, and fewer,
  larger windows mean fewer lookups.

**Effort.** Probe 0.5 day. Phase 1 (eager) 5-6 days. Lazy mapping and phase 2 another 2-3. About 8-10 days with
reviews.

**Test.**
- `wintiles-soak` vs `memref-soak` (20 min, diagnostics): the windows line, the new tiles line, commit, card
  memory, shared memory, free RAM.
- Speed pairs `wintiles-a/b` vs `wref-a/b`, 2 pairs, then 4 if it is close.
- Picture: head zoom, cars and people for stretched triangles.
- Proof line: `windows on shared tiles (VICTORY_WINDOW_TILES=1): N windows, M tiles (X MB), K granules shown by
  2+ windows`.

### 3. Our system-memory GPU buffers on a file-backed section of our own (commit-free RAM copies)

**How it works.** Every buffer of ours in the PC's memory is commit charged today. That includes single-sided
title-buffer copies, windows in the PC's memory, CPU sides of card copies, upload pools, texture staging and
scratch. `OpenExistingHeapFromFileMapping` makes a D3D12 heap whose memory **is** a section we made. The heap
is write-back, pool L0: the same kind of memory as `shared_buffer` today (`inplace.rs` lines 21-31: "the heap is
the section", "opening it locks nothing", 256 MiB in 0.2 ms).

Make that section on a temporary file, the same helper as idea 1. Its pages charge no commit. While the card
uses them, the driver will most likely hold them in RAM as today, so RAM stays the same and commit falls.

**In our code.**
- One allocator, `victory-gpu/src/filemem.rs`: temporary file -> `SEC_COMMIT` section of 256 MiB pieces ->
  `ID3D12Device3::OpenExistingHeapFromFileMapping` -> placed buffers, which need `ALLOW_CROSS_ADAPTER`
  (`inplace.rs` line 28).
- Hook it in at the block makers, so everything cut from blocks follows:
  - `pool.rs cpu_buffer` (the `SHARED` and `UPLOADS` blocks)
  - `host.rs shared_buffer_own` and `upload_buffer_own`
  - `pool.rs staging` (texture staging blocks, `pool.rs` ~690)
- Behind `VICTORY_FILE_BUFFERS=1`.
- Never give these heaps to `UpdateTileMappings` (it removes the device). Idea 2's pool stays a normal heap.

**Expected saving.** Commit -(our system-memory GPU buffers):
- ~0.8-0.95 GB of small title-buffer copies
- ~1.07 GB of CPU sides of card copies
- the transfer buffers (unknown until step 0; about 1-2 GB)
- the ~0.9 GB of RAM windows, if idea 2 is not done

**-1.5 to -3 GB of commit**, RAM unchanged. With idea 1 the two together take the game off the commit wall.

**CPU.** None on the submitting thread: the same kind of memory at a different source. One difference: the
upload pools are write-combined today. Here they would be write-back, so CPU writes are cached. That is
usually as fast or faster, but big texture staging writes could push other data out of the L3. Leave staging
for last.

**Picture risk.** None if it works. The danger is device removal if the driver does not hold the pages for the
card. That is why there is a probe.

**Probe first** (`VICTORY_FILE_BUFFERS_PROBE=1`, its own diagnostics run; the `inplace.rs` probe harness already
opens `SEC_COMMIT` paging-file sections this way):
1. A 256 MiB file-backed section, opened as a heap, with a placed buffer.
2. The card reads and writes it.
3. `GetPerformanceInfo().CommitTotal` before and after, and the working set before and after first card use.
4. Then `SetProcessWorkingSetSize(-1, -1)` (testing only) and a card read again, to see whether the pages were
   held.

**Effort.** Probe 0.5 day. Allocator and hooks 3-4 days.

**Test.** Soak `filebuf-soak` vs `memref-soak` (game commit should fall by the census figure, RAM flat); speed
pairs; head zoom.

### 4. Read-only title-buffer copies move from the PC's memory to card memory the CPU maps

**How it works.**
- Small title buffers (under the 4 MiB card minimum) get one side in the PC's memory today: `shadow.rs lookup()`,
  `host()?.shared_buffer(size)`, about 0.8-0.95 GB. The card reads them over the bus. Our refresh only writes
  them.
- A buffer the title made **without** `ALLOW_UNORDERED_ACCESS` can't be written by shaders. Only a card copy into
  it could write it.
- Such a copy can be one buffer in BAR, as windows are (`host.rs mapped_card_buffer(size, false)`), with no CPU
  side and nothing ever read back.

**Why this is not WC_BAR again.** WC_BAR (dim, flat lighting) put buffers that shaders **do** write in BAR and
stopped copying their writes back (`shadow.rs wc_bar`). This keeps every buffer that can be written where it is.

**In our code.**
- `resource.rs` (~4126, where `crate::shadow::register` is called): pass `desc.flags` and keep `uav: bool` in
  `shadow.rs Entry`.
- `shadow.rs lookup()`: under `VICTORY_BUFFERS_BAR=1`, before `shared_buffer`, if `!uav && !big`, ask for a BAR
  buffer. Apply the windows' room rule (`window_mapped_room_pct`) and a cap `VICTORY_BUFFERS_BAR_MB`. Set
  `shadow.mapped = true` and count it in a new counter.
- If a card copy is ever declared to write into one (`Shadow::gpu_writes` on a mapped non-UAV copy): count it and
  log it. That path still works, but reading back over BAR is slow. If the counter is non-zero in the soak,
  exclude copy destinations too.

**Expected saving.** RAM -(the non-UAV share of 0.8-0.95 GB): **-0.3 to -0.9 GB of RAM**. Step 0 gives the share.
Commit 0 (it moves). Card memory + the same. It needs card room, so do it after idea 2 (today the card is at
84 %, above the 80 % rule).

**CPU.** None on the submitting thread. Refresh copies whole runs into write-combined memory, as windows do
already. The card reads card memory instead of crossing the bus: card time can only fall.

**Picture risk.** Low. No buffer that shaders can write changes place. Still check the head zoom (the face's
blend shapes live in small buffers that the title reads back: those are UAV buffers and stay put, which is the
point of the rule).

**Effort.** 1.5-2 days.

**Test.** Soak `bufbar-soak` (shared memory and free RAM down, card memory up by the same; the new counter, and
the write counter at 0); speed pairs; head zoom.

### 5. Host lists: measure, then pool their command memory (next to the copies, not one of them)

**Why it is here.** The 2-3 GB of GPU-visible system memory not yet assigned to anyone (section 0) probably
includes the driver's command memory behind our host lists:
- 1,272 lists alive at the deck, 1,605 at the end of the soak, 6,008 made.
- Run 69 measured 0.68 MB of private memory per host list (`host.rs` ~1085). That is 0.9-1.1 GB, and it grows
  through the soak.

The queued `VICTORY_IDLE_RECLAIM=1` (from 1b4b6cd, reviewed) trims idle lists, keeping 16. Its soak is the
measurement.

**The rewrite, if the soak shows >= 0.5 GB.** Host command memory from a small ring of allocators, sized to
the lists in flight (about 3 frames x ~70 lists), instead of one allocator kept per title list.

**Expected saving.** -0.5 to -1 GB of RAM and commit, if run 69's figure holds here.

**CPU.** Possibly some on reset/reuse paths. Measure with the existing `lists reset in` line (29.4 ms of all
threads a frame today).

**Effort.** 0 for the measurement. The ring is 4-6 days and needs careful review: lists can't be reset while in
flight.

**Test.** The queued IDLE_RECLAIM soak and pairs first.

### Build order (not the same as the rank)

1. Step 0 census and the two probes, in one evening batch.
2. Idea 1: cheapest, biggest commit cut.
3. Idea 2 phase 1.
4. Idea 4 (it needs idea 2's card room).
5. Idea 3.
6. Idea 2 phase 2.

Ideas 1 + 2 + 3 together:
- Windows commit about -7.3 to -11.8 GB (46 -> ~34-38.7 of 50.7)
- RAM -0.9 GB, plus idea 4's -0.3 to -0.9 GB
- card memory -0.4 to -1.6 GB

---

## Rejected (one line each, with the reason)

| Idea | Why not |
|---|---|
| The card reads title memory in place (INPLACE, PORT_CONSTANTS, or the pool as `SEC_COMMIT` + `OpenExistingHeapFromFileMapping` for the card to read) | Reads over the bus: INPLACE=1 ran 12.7 fps. A file-mapping heap also refuses tile mappings (device removed). |
| A second window over the same memory without shared tiles (reach-by-need, tails, finer grid, spans) | Measured losses (+0.7 to +1.6 GB). They come back only on top of idea 2, where they cost no memory. |
| The page pool in card memory (Kelvaroq) | Card memory can't be mapped into the title's 73,000 views at its addresses. CPU reads of BAR are uncached (title code, our detiling and the guards all read or protect those pages). Card memory charges commit anyway. |
| The pool as `SEC_COMMIT` (pagefile) | Charges all 6.2 GB at once (error 1450 risk at start), and only enables in-place opening, which is slow. Idea 1 gets commit-free pages instead. |
| `MEM_RESET`, `DiscardVirtualMemory`, `OfferVirtualMemory` on our copies | Our copies are D3D12 allocations the driver holds in RAM, not plain pages. These calls give RAM back, never commit. |
| The same on pool pages the title freed | The title takes its 6.1 GiB in one call at start and runs its own allocator inside it. We never learn which pages are free. |
| D3D12 "Offer/Reclaim" for idle copies held by descriptor slots (to get around PR #3500 letting nothing go) | D3D12 devices have no Offer. `IDXGIDevice4::OfferResources1` is for D3D11-style devices. `Evict` writes the bytes to disk (RAM back, commit kept), and the card reading an evicted copy through a slot it still shows (bindless) removes the device. |
| `SetResidencyPriority`, `MakeResident`, `Evict` | Matter only when card memory is oversubscribed (12.6 of 14.95 GB: not). `Evict` moves bytes from card memory into RAM, the wrong way. Commit unchanged. |
| "Move more into card memory" on its own | Card memory is charged as commit (section 0), so it saves RAM only. The card is at 84 %, past the 80 % room rule. It is done as idea 4 once idea 2 has made room. |
| Compressing cold copies | Title memory is already the uncompressed backup of every copy (copy again rather than decompress). Copies are driver-held memory that can't be compressed in place. Windows' own memory compression already covers the pageable title pages (the owner can check `Get-MMAgent`). |
| Working-set trimming (`EmptyWorkingSet`, the `VirtualUnlock` trick, `SetProcessWorkingSetSize`) | The working set already follows free RAM. Driver-held GPU memory can't be trimmed. Trimming title pages only adds to the 4,000 pages a second read back. |
| Lazy commit of the title's heaps (reserve, commit on first touch) | Console heaps are sized to be used. 2.0 of 4.8 GB in RAM is Windows trimming, not pages never touched, and no census can tell the two apart. It adds a fault path on title threads. |
| Copy on demand driven by shader feedback (instrument shaders to mark the 64 KiB tiles they read) | After idea 2's lazy mapping, at most 0.5-1.3 GB more (2.3-3.1 GB mapped vs >= 1.75 GB asked). It costs a shader-cache key change with its own preload, and a tile read before it is marked reads zeros for a frame (the face-spike class of bug). |
| Dropping title texture pages once uploaded (re-read from the game files) | `HOST_TEXTURE_MAPPED_S=60` relies on the title's pages to upload again; that would need re-decompression. Idea 1 already lets Windows drop cold pool pages cheaply. |
| Title-buffer copies of 1 GiB or more on tiles | All title-buffer copies together are ~0.98 GB (5,829 - 4,854 MB), so the 1 GiB blocks are not our copies (the WPR trace named the driver). Little to gain. |
| Bigger BAR cap (6/8 GB), BAR room 95 % | Measured: no commit change, stutters. |
| VRAM budget cap (stas) | Measured: worse lows, no RAM change. |
| Texture pool slack, staging, cold textures | Covered in `textures-vram.md`, not repeated here. |

## Outside the code (the owner's list)

- A bigger page file (19 -> 32 GB or more) raises the commit limit for every build at no fps cost. It does not
  help RAM.
- The 401 MB Rust block (`our own blocks of 32 MB and more, in MB: 401.23, 94.06`, in every memory line): the
  diagnostics log's `a block of ours of 64 MB or more made:` lines carry its backtrace. Possibly -0.4 GB that is
  easy to recover. Read it from an existing `memmap-diag2` log in a gap between runs.

## For the lead: queue files wanted (in this order)

All on `onehome-spike3` (or the build that carries the change), `HOME=user`, `LAUNCHER=1`, `EXTERNAL=deck`, the
best-2 settings, alternating with references:
1. `census-diag` (step 0, diagnostics) and `cardwin0-diag-a/b` (`VICTORY_CARD_WINDOWS_MB=0`, model check:
   commit should fall, RAM stay flat).
2. `wintiles-probe-diag` (`VICTORY_WINDOW_TILES_PROBE=1`) and `filebuf-probe-diag`
   (`VICTORY_FILE_BUFFERS_PROBE=1`), each in a run of its own.
3. `poolfile-soak` vs `memref-soak` (`MAXSECONDS=1200`), then `poolfile-a/b` vs `pref-a/b`.
4. Idea 2, then ideas 4 and 3, each as soak + 2 speed pairs + head zoom.

What I expect:
- Idea 1: -4.5 to -6.2 GB of Windows commit, no fps change.
- Idea 2: -1.3 GB (eager) to -2.6 GB (lazy) of commit, -0.9 GB of RAM, -0.4 to -1.6 GB of card memory, no fps
  change (maybe a little CPU back with phase 2), if the probe says card-mapped heaps take tiles.
- Idea 3: -1.5 to -3 GB of commit, if its probe passes.
- Idea 4: -0.3 to -0.9 GB of RAM.
