# Brainstorm: memory of textures and render targets, and card memory

Written 29 Nov 2026 (EST). Research and design only: nothing in `/home/claude/spike` was changed, nothing
was run on the PC. Source read: branch `spike3-mem2`, paths under `crates/victory-gpu/src/`. One throwaway
prototype: `/tmp/bs-tex/poolsim.py` (a rough simulation of the texture pool, see idea 2).

Data used (all from the 20-minute soak with `VICTORY_HOST_TEXTURE_MAPPED_S=60`, at about 18 minutes,
`texmap-soak-memory-lines.txt`; and the early `memmap-diag2` lines for comparison):

| What | Size |
|---|---|
| card memory in use | 12,497 MB of a 14,956 MB budget (83.6 %, 2,459 MB free) |
| PC memory shared with the card in use | 4,471 MB |
| texture blocks (the texture pool, `pool.rs`) | 4,800 MB, of it **841 MB free** |
| host copies of textures the title fills | 41,769, 3,953 MB (all in the blocks) |
| host copies of textures the host renders to or writes (targets) | 735, 869 MB (31 of them, 90 MB, are stale) |
| staging blocks (system memory) | **512 MB, for 62 MB of live staging** |
| depth twins | 98 MB (52 MB a few minutes into `memmap-diag2`) |
| game private memory (commit) | 26,903 MB; 20,352 MB of it in RAM; PC 1,864 MB free, 2,533 MB of commit left |
| let go since the start / made again | 109,337 copies (10,067 MB) / 54,965 copies (5,252 MB): 51 a second remade |
| title textures with no host copy | 64,174 (18,191 MB of title memory) |

---

## 0. Where host textures live, and why they count toward the game's commit

- **Card memory only.** Host copies of the textures the title fills are placed in 64 MiB
  `D3D12_HEAP_TYPE_DEFAULT` heaps (`pool.rs: texture()`, the `CreateHeap` in its `take_from` closure).
  Render targets are committed resources in card memory. No host texture has a system-memory side of its
  own. What is in system memory for textures: (1) the staging blocks (upload heaps, 512 MB, idea 3) and
  (2) the title's own copy in title memory (page pool and title heaps), which is the source the host
  copies are made from and made again from after they are let go. That one cannot go.
- **Why card memory counts toward commit:** Windows (WDDM) gives every video-memory allocation a
  "backing store", a committed buffer that holds its contents if the allocation is evicted, and charges
  it to the process when the allocation is made
  ([Microsoft: graphics allocations and backing stores](https://learn.microsoft.com/en-us/windows-hardware/drivers/display/sharing-backing-store-with-kmd)).
  Measured by others: a 64 MiB card allocation raised the process's private usage by 64.1 MiB, and a
  1 GiB D3D12 heap took about 1 GiB of system commit before anything was written
  ([NVIDIA forum](https://forums.developer.nvidia.com/t/rtx-spark-on-windows-cuda-allocations-consume-system-commit-even-with-96-gib-dedicated-gpu-memory/386453)).
  Our own numbers agree: in the soaks, host textures 8.1 -> 4.8 GB (-3.3 GB) went with private memory
  29.7 -> 26.9 GB (-2.8 GB).
- **What follows:** every MB of card memory saved is an MB of commit saved (commit is the hard limit:
  2.5 GB left, and Pablo's build died of `E_OUTOFMEMORY`). It is not RAM: card memory that is resident in
  the card is not in the working set. Only the staging blocks and the title's copy are RAM.
- **Likely correction to `memory.md`:** the memory map's "92 write-combined blocks of 64 MB" fit the
  texture pool better than staging: 4,800 MB / 64 = 75 texture blocks + 8 staging blocks + a few buffer
  blocks (`UPLOADS`, `SHARED`) is about 92. So most of that 5.9 GB is card memory counted as commit, not
  RAM. (Check: the memory map grouped by size before and after idea 2.)
- **"13 of 15 GB, spilling into shared" is not spill.** The card is 2.46 GB under its budget, and the
  video memory manager does not move memory out of the card while a process is under budget. The 4.47 GB
  "shared" is our own system-memory heaps (upload, write-back buffer sides, readback, staging, windows that
  are not in BAR memory), made there on purpose. Card-memory work on this PC saves commit, not fps.

---

## Ranked top 5

### 1. Cold textures shrink to their small levels (driven by the shader marks that already exist)

**Idea.** The sweep can only let go of a host copy that nothing else holds (`resource.rs: let_go_idle`,
`strong_count == 1 && references == 1`). The title's bindless view heap has a slot for every texture it
streamed in, and a slot holds its host copy (`HostHeap::kept`). So the ~4.0 GB left after
`MAPPED_S=60` is mostly copies that a slot holds whether or not any shader reads them (the 3.3 GB that
`MAPPED_S=60` freed were the ones no slot held). Our tree already has the pieces to find the unread ones:
- `VICTORY_SAMPLED_MARKS=1` (`sampled.rs`): translated shaders set a bit per heap slot they read; once a
  frame an eighth of the bits is read back (under 1 ms, on a recording thread, not the submitting thread).
- `VICTORY_SLOT_EVICT=1` + `VICTORY_SAMPLED_EVICT=1` (`resource.rs: slot_evict`, from skornuta's memory
  stack): lets cold slot-held copies go, but (a) only when the **card** is over 85 % of its budget, which
  never happens here (78 % without the pool's free part), and (b) by putting the slots back to null, so the
  first draw that reads one again sees **black** for at least a frame.

**Change (new switch, e.g. `VICTORY_COLD_SHRINK=1`, off by default):**
- Trigger on the **PC's** memory (`residency::host_room_low()`, always true here: 1.86 GB free), not the
  card's.
- A texture whose slots no shader marked for 60 s (`sampled::sampled_since`) and no table showed is not let
  go but **shrunk**: its host copy is made again holding only the levels of 128 px and smaller, by the path
  the size cap already uses (`resource.rs: cap_first` / `base_level`, `tiles::skip_levels`; views start at
  the first held level, `show_from`, `descriptor/host.rs`). The slot shows a blurry texture, never a black
  one.
- When a mark arrives on a shrunk texture's slot, it grows back by the existing "replaced by one with more
  levels" path (`REPLACED`, `grown`, `want_level`; 20,217 such replacements already in the soak).
- Watch the shrunk slots' marks every frame, not an eighth a frame (`sampled.rs: take` reads one part a
  frame, so a mark can wait 8 frames, 0.4 s): read only the dwords of shrunk slots each frame (a short list).
- Protect a texture that came back for 60 s (as `PROTECT_MS`), and at most N MB a sweep.

**Expected saving.** Not known until measured; the measurement is step 0 below. Arithmetic: of the
3,953 MB of title-filled copies, if 30-50 % are unread over a minute at the deck (the title streams a
radius around the player, behind the camera too), that is 1.2-2.0 GB. A shrunk 2048x2048 BC7 texture keeps
about 21 KB of its 5.6 MB (in a 64 KiB piece), so almost all of a large cold texture's bytes go; textures
of 64 KiB or less gain nothing. Estimate **0.8-2.0 GB of card memory and the same in commit**.
Kill if the census says less than 0.5 GB cold.

**CPU on the submitting thread.** None directly: marks are read on a recording thread, the decisions on
the `victory-sweep` thread (`VICTORY_SWEEP_ASYNC=1`). A texture growing back costs one detile and upload,
like the 51 a second already remade. GPU: one atomic OR per texture read; the card idles ~20 ms a frame,
so it should hide, but check.

**Picture risk.** Medium-low: a texture that comes back into view after a minute unseen is blurry for 1-3
frames (the console's own streaming pops in the same way). No black. Stretched meshes are not possible
(textures only).

**Effort.** Medium-high: 300-500 lines in `resource.rs` (shrink/grow), `sampled.rs` (per-frame watch),
`descriptor/host.rs` (views from the held level, already there). `SAMPLED_MARKS` changes translated
shaders: that build needs its own shader warm-up (`PRELOAD=1`, `HOME=lab`).

**How to test.**
0. Census without eviction (a diagnostics-only change, ~30 lines): `VICTORY_SAMPLED_CENSUS=1` makes
   `slot_evict` compute `COLD` and the "kept by a table" counts every 5 s without letting anything go, and
   adds the bytes of table-shown copies not shown for 60 s. Run `coldcensus-soak` (20 min, diagnostics,
   `VICTORY_SAMPLED_MARKS=1`, `HOME=lab`, `PRELOAD=1` first). Read the line
   `texture slots shaders sampled (VICTORY_SAMPLED_MARKS=1): ... were marked by no shader within its idle
   time (N MB)`. Go on only if N >= 500.
1. `coldshrink-soak` vs `coldref-soak` (20 min each, diagnostics, marks on in both so the shaders are the
   same): card memory, commit and host textures over time; count of growths and how fast they came back.
2. Speed pairs `cold-a/b` vs `coldref-a/b` (plain build). Head zoom on the end shot (crop x 780-1140,
   y 190-420), and the shots after the benchmark moves the player (that is where textures come back).

### 2. Texture pool packed by size (less free space trapped in the blocks)

**Idea.** The pool cuts pieces first-fit from the lowest block (`pool.rs: Pool::cut`, `Ranges::take`),
mixing 4 KiB-placed small textures (`small_placement`, on by default) with 64 KiB-aligned ones in the
same 64 MiB blocks, under constant churn (172,000 copies made and 109,000 let go in 18 minutes). Small
pieces break the 64 KiB grid and the big ones leave holes nobody fits. Result: **841 MB free in 4,800 MB of
blocks (17.5 %)**; 128 MB of it is the two empty spare blocks, so ~713 MB is holes in used blocks.

**Change (switch `VICTORY_POOL_CLASSES=1`):** three pools instead of `TEXTURES`: 4 KiB-placed pieces;
64 KiB-aligned pieces up to 4 MiB; pieces over 4 MiB. Best fit (the smallest free range that fits) instead
of first fit. Each texture's piece already records the pool it goes back to (`Reclaim::to`,
`give_back_to`), so the give-back side needs nothing new. `texture_room()` and `texture_widest_free()` sum
over the three. Keep the ripe-block rule per pool (`Ripe`, device-loss guard).

**Expected saving.** The rough simulation (`/tmp/bs-tex/poolsim.py`, my guess of the size mix, random
lifetimes) gave 28 % free today and 11 % with classes and best fit; it overstates today's 17.5 %. Real
target: 17.5 % -> about 6-10 % free, so 4,800 MB -> about 4,300-4,450 MB: **0.35-0.55 GB of card memory and
commit**. Step 0 decides: the pool's own census line.

**CPU on the submitting thread.** None measurable: about 8 texture placements a frame; best fit over each
class's ranges is microseconds.

**Picture risk.** None: same placement rules, same textures.

**Effort.** Small: ~150 lines in `pool.rs` plus tests (the module has a good test set to extend).

**How to test.**
0. `poolstats-soak` (no code, existing switch `VICTORY_POOL_STATS=1`): the line `texture blocks
   (VICTORY_POOL_STATS=1): ... MB free now in N ranges (the largest ... KB; ... MB of it in ranges of 1 MiB
   and more) ... blocks by how full ... textures by their piece ... could lie at multiples of 4 KiB`. If the
   free space is mostly small ranges in many half-full blocks, classes will work; if it is mostly empty
   blocks, they will not.
1. With the change: the same soak; `memory in blocks: N MB of textures` should fall by about the free
   space removed, private memory with it. Then speed pairs.

### 3. Staging buffers given back once their copy has run

**Idea.** A texture the title fills keeps its staging buffer (system memory, an upload heap) for as long
as lists keep checking it (`texture.rs: staging()`, the `STAGING` map; `let_go_staging` frees it only
after 2 s of no use here, `host.rs: ram_idle_ms`). Sampled-every-frame textures never go idle, so their
pieces (186 of them, ~60 MB) pin the 64 MiB staging blocks: **512 MB of staging blocks for 62 MB of live
staging.** That is RAM (and commit), the memory that is actually short (1.86 GB free, ~4,000 pages a
second read back from disk).

**Change (switch `VICTORY_STAGING_SHORT=1`):**
- Move the change-detection state (`Last`: hash, write-watch mark, hot frames) out of `Staging` into a
  small per-texture record, so it survives without the buffer.
- Once the lists that recorded the copy are reset (the existing `Arc` rule), drop the buffer piece; the
  next change of the texture takes a new piece and detiles into it as today.
- Staging blocks of 16 MiB instead of the shared 64 MiB `BLOCK` (`pool.rs: staging()`), so a few
  long-lived pieces pin less.

**Expected saving.** 512 MB -> about 64-128 MB (one spare block plus what a second of uploads needs):
**0.38-0.45 GB of RAM and commit.**

**CPU on the submitting thread.** A pool take per changed texture (about 1.3 MB of textures change a
frame) and zeroing of reused pieces only where the detile does not fill them: under 0.2 ms a frame. No
extra detiling: the hash is kept, so an unchanged texture is still never uploaded again.

**Picture risk.** None if the hash state is kept (the same bytes are uploaded at the same moments).

**Effort.** Small-medium: ~100-150 lines in `texture.rs` and `pool.rs`.

**How to test.** `stagingshort-soak` vs `poolstats-soak`: the line `memory in blocks: ... MB of their
staging buffers` should drop from 384-512 to at most 128; `texture refreshes per frame` and `texture
uploads: N recorded` unchanged; shared GPU memory and RAM in `pc-activity.csv` down by ~0.4 GB. Then speed
pairs and the head zoom.

### 4. Textures with the same contents share one host copy (census first)

**Idea.** One host copy is made per title address and description (`resource.rs: texture_at`,
`PLACED_TEXTURES` keyed by `(address, desc)`). Games of this kind store the same texture in several
texture dictionaries (shared vehicle and prop textures), and a texture can also be viewed at one address
with two descriptions (another format of the same family, another level count). Each such copy costs
card memory, a detile and an upload. Every host copy already keeps the 128-bit digest of the bytes it was
filled from (`HostTexture::holds`, `texture.rs: digest`, used by `unchanged`), so a lookup costs nothing
new.

**Step 0, census (diagnostics only, ~60 lines):** at each memory line, group the live title-filled copies
by (digest, host description from the held level) and by title address; log "N copies (M MB) have the same
contents as another live copy; K addresses have two or more copies (L MB)". Kill if M + L < 200 MB.

**Change if it passes:** a map from (digest, host description) to the live copy; a new copy whose bytes
match shares it (no detile, no upload). A sharer whose title memory changes must get a copy of its own
**before** its upload is recorded (otherwise the other object shows the wrong texture); the sweep counts a
shared copy as held while more than one title texture holds it.

**Expected saving.** Unknown; a guess of 2-8 % of 3,953 MB: **0.08-0.3 GB of card memory and commit**,
plus fewer detiles (a CPU gain on the helper threads).

**CPU on the submitting thread.** A hash-map lookup per new copy (8 a frame). Duplicates skip their
detile and upload: less work, not more.

**Picture risk.** Medium (the split-before-upload rule must hold everywhere a copy is written).

**Effort.** Census small; sharing medium-high (every writer of a host copy must split first).

**How to test.** Census soak; if it passes, the switch in a soak, speed pairs, and screenshot comparison
of whole frames (a wrong share shows a wrong texture somewhere, not necessarily on the head).

### 5. Size cap of 2048 px (an existing switch; measure first, the picture decides)

**Idea.** `VICTORY_TEXTURE_MAX=2048` (`tiles.rs: cap`, `resource.rs: cap_first`): a placed 2D texture
whose largest level is above 2048 px keeps only the levels of 2048 and below; views start at that level.
A 4096x4096 BC7 texture is 21.3 MB with its levels; capped, 5.3 MB (-75 %). At normal play distances a
4096 texture's top level is rarely what the card samples (the hardware picks the level by screen size,
and DLSS renders below the output size); close-ups and big surfaces near the camera would be softer.

**Expected saving.** Unknown: the cap counts what it took (`tiles::note_capped`, levels and bytes), so one
run tells. Kill if it saves under 0.3 GB.

**CPU.** Less (smaller uploads). **Picture risk:** medium: softer close-ups; UI atlases over 2048 px with
levels (HUD text, map) would blur. **Effort:** none (environment line).

**How to test.** `texmax-soak` (diagnostics, with `VICTORY_POOL_STATS=1`): the cap's count line and the
card memory line vs `poolstats-soak`. Only if the saving is real: speed pairs, the head zoom, and a look at
HUD text and the minimap in the end shots. Any visible softening on the head: drop it.

---

## Rejected (with the number that kills each)

| Idea | Why not |
|---|---|
| Residency: `SetResidencyPriority`, `Evict`, `MakeResident` | The card is 2.46 GB under budget, so nothing is being demoted and priorities change nothing. Commit is charged when an allocation is made, resident or not: `Evict` saves no commit and moves the bytes into RAM, which is what is short. 0 GB here (useful only on 8-12 GB cards). |
| The 600 s card rule (`host.rs: vram_keep_below`, `KEPT_MS`) | Never decides on this PC: with 1.86 GB free the PC-memory rule (`residency::host_texture_idle_ms`: 1 s for unmapped, `MAPPED_S` for mapped) overrides it. 0 GB. |
| Keep block-compressed formats end to end | Already so: title formats pass through to the host textures (no decompression path in `texture.rs`/`resource.rs`; `gpudetile` and `tiles` tests use BC7/BC3). 0 GB. |
| D3D12 sampler feedback / tiled streaming of sampled mips | Feedback maps per texture, a `WriteSamplerFeedback` in every translated sample, and a CPU readback: a very large change for a per-mip gain the title mostly gives already: views start at the first level the title holds (`VICTORY_HELD_LEVELS`, default; 7,389 MB on the card for 35,536 MB of title memory whole, since the start). Idea 1 takes the per-texture part with the marks we have. |
| Levels on demand (`VICTORY_LEVELS_ON_DEMAND=1`, reserved textures) | Replaced by `HELD_LEVELS` (default, mutually exclusive); costs tile mappings on the queue; no extra saving expected. |
| Our own distance-based level trimming | The title already chooses levels by distance through its views; trimming more is picture loss. Only the cap (idea 5) is left, and the picture decides it. |
| Render-target aliasing "done safely" | On this PC aliasing saves only ~0.2 GB (`VICTORY_ALIAS_TARGETS=0`: card memory +0.2 GB, RESULTS 29 Nov). Not worth a rework. Separate advice: `=0` is the 1.2.3 picture fix (green/purple car paint, blue water edge) for 0.2 GB; test it on a scene with cars. |
| Depth twins | 98 MB at 18 minutes of the soak. Too small. |
| "An upload buffer that is a full clone of the shadow depth buffer, never reclaimed" | Not in our base (no system-memory staging for depth textures, `memory.md` section 2); the nearest match, depth twins, is 98 MB of card memory. At most 0.1 GB here. |
| `gpudetile` buffers kept forever | `VICTORY_GPU_DETILE` is off by default: 0 bytes. If on, the spare pool is capped at 256 MB (`LINEAR_POOL_MOST`) and bigger buffers go with their staging. |
| Upload-buffer reuse | Send spares: `VICTORY_SEND_TRIM=1` measured, no commit change. List upload pool: already trimmed to 0-128 MB under pressure (`host.rs` ~2861). Texture staging is idea 3. |
| Lower `MAPPED_S` (30 s) | Environment only, but small at the deck: it touches only copies no slot holds (the slot-held ones are idea 1's), and remakes are already 51 a second. Optional extra run, not a ranked idea. |
| Drop the title's own texture pages after upload (`MEM_RESET`, `OfferVirtualMemory`) | Saves RAM, not commit; most texture pages are page-pool section views, which those calls do not take; and the title moves textures in its memory (defragmenting), so it would read garbage. |
| Card memory without a commit charge | No such API: WDDM charges a backing store for every allocation (section 0). |
| Stale render targets (a newer target at the same title memory) | 31 copies, 90 MB. Small; could be added to `evict_dead_rt` when convenient. |

### Things that grow and never shrink (small, for a later cleanup)

- **Alias "through" buffers** (`texture.rs: alias`, `THROUGH`): removed only when the placed view's
  resource is released (`texture.rs: forget`), and placed resources are kept for the run
  (`PLACED_TEXTURES`), so they stay after their host copies go. Card memory, size unknown (count the
  `a view placed in the memory of a texture the host writes, in another format` lines in a soak's log).
  Fix: drop the entry when the placed view's host copy is let go.
- **Placed texture records** (`PLACED_TEXTURES` + one `Resource` each): 54,000 a few minutes into the
  `memmap-diag2` run, 103,000 at 18 minutes of the soak (two runs, so roughly), never removed. Process heap, probably tens of MB at 20 minutes and a few hundred MB over a
  long session. Fix: forget records whose title memory is unmapped and which have no host copy and no slot.
- **Depth twins**: 52 MB early in `memmap-diag2`, 98 MB at 18 minutes of the soak; they go with their depth
  texture only.

---

## Queue files for the lead

Every file: line 1 the label, then
```
REPO=E:\Games\GTA 6\Leonida Test Lab\Data\Builds\onehome-spike3
HOME=user
LAUNCHER=1
EXTERNAL=deck
VICTORY_GUARDS_SHARD=1
VICTORY_SWEEP_ASYNC=1
VICTORY_WINDOWS_BAR_MB=4096
VICTORY_COPY_BESIDE=1
VICTORY_STORE_BESIDE=1
VICTORY_WIDE_THREADS=6
VICTORY_SPIKE_GAP_SMALL=1
VICTORY_TITLE_PATCH=2215bdc:732e:9090,2215c70:7404:9090,2215d84:7404:9090
VICTORY_SUBMIT_SPLIT=1
VICTORY_OFF_LINE=1
VICTORY_HOST_TEXTURE_MAPPED_S=60
```

Runnable now (no code):
- `poolstats-soak`: + `FEATURES=diagnostics`, `TARGET=target-diag`, `MAXSECONDS=1200`,
  `VICTORY_POOL_STATS=1`. Gives idea 2's step 0 and the reference for ideas 3 and 5.
- `texmax-soak`: the same + `VICTORY_TEXTURE_MAX=2048`. Idea 5's measurement.

Need code first (a helper writes it behind an off-by-default switch; a reviewer checks it):
- `coldcensus-soak` (idea 1, step 0): `HOME=lab`, `PRELOAD=1` run first, diagnostics, `MAXSECONDS=1200`,
  `VICTORY_SAMPLED_MARKS=1`, `VICTORY_SAMPLED_CENSUS=1`.
- `dupcensus-soak` (idea 4, step 0): diagnostics, `MAXSECONDS=1200`, `VICTORY_TEXTURE_DUP_CENSUS=1`.
- `classes-soak`, then `classes-a/b` vs `cref-a/b` (idea 2): `VICTORY_POOL_CLASSES=1 VICTORY_POOL_STATS=1`.
- `stagingshort-soak`, then pairs (idea 3): `VICTORY_STAGING_SHORT=1`.

What I expect: ideas 2 and 3 together about 0.75-1.0 GB of commit (0.4 GB of it RAM) at no fps or picture
cost; idea 1 the largest (0.8-2 GB of commit) if the census shows the cold textures.
