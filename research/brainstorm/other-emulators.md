# How other emulators handle unified memory and CPU-write tracking (brainstorm)

Written 29 Nov 2026 (EST; the exact time wasn't available). Research and design only: nothing was built, run or
changed, and nothing on the PC was touched. Our source was read at `/home/claude/spike` (branch `spike3-mem2`,
61a6b22). Paths like `watch.rs:60` are under `crates/victory-gpu/src/` unless they say otherwise. Every outside
link is pinned to the commit that was read (list at the end). Clones, kept as data only:
`/home/claude/research-clones/emu/<name>/repo` (shallow and sparse; nothing in them was built or run).

## Our two problems, in numbers (from BRIEFING.md, RESULTS.md and `shared/data/memmap-diag2-lines.txt`)

- **Memory.** 4,830 MB of windows sit over 3,540 MB of title memory. That's 1.3 GB copied twice because of the
  2 MiB reach. Only 1,740 MB of window bytes lie between the lowest and highest address anyone asked for, and
  3,135 MB of window pages were ever copied. All host copies of title memory: 5.8 GB. Host textures: 48,800,
  5.15 GB. Game commit is 25.4 GB, and the PC sits at 46 of a 50.7 GB commit limit.
- **CPU.** The submitting thread is the wall.
  - Refreshes take about 12.8 ms a frame, in about 5,600 copies. About 5,000 of them are "known to copy nothing"
    but are still checked, at about 2 µs each.
  - Asking write-watch takes about 7 ms. Each asking costs about 1.4 µs per page it finds written and resets,
    and the title writes about 7,000 of them a frame (`watch.rs:640-650`).
  - About 471 guard faults a frame, about 18 ms on the game's threads, plus about 29 ms waiting on the guards'
    lock, counted over all threads.
- **Already tested and dropped:**
  - Using title memory in place (`VICTORY_INPLACE=1`: 12.7 fps). The card reads RAM over PCIe for every draw.
  - `PORT_CONSTANTS`.
  - `GUARD_HOT`: Ryujinx's "volatile" idea. It was slower.
  - Any second window over the same memory (`WINDOW_REACH_NEED`, spans 8 and 16 MB).

## The table

**Legend**
- Fit:
  - **new** = not in our code.
  - **have** = we already do it.
  - **tried** = tested and dropped.
  - **n/a** = doesn't apply to an x86 title running natively on D3D12.
- Gain, effort and risk are estimates, not measurements.
- Effort: **S** = one switch in one function (hours); **M** = a few files (a day or two); **L** = a new subsystem
  (several days plus reviews).

| # | Emulator | Source (pinned) | What it does | D3D12 / Windows equivalent | Fit for us |
|---|---|---|---|---|---|
| 1 | Xenia (Xbox 360) | [d3d12_shared_memory.cc L42-120, CreateReservedResource](https://github.com/xenia-project/xenia/blob/95a5c3ee250f80c3b9d139658649d9ffb6db3eec/src/xenia/gpu/d3d12/d3d12_shared_memory.cc#L42-L120), [AllocateSparseHostGpuMemoryRange L270-316](https://github.com/xenia-project/xenia/blob/95a5c3ee250f80c3b9d139658649d9ffb6db3eec/src/xenia/gpu/d3d12/d3d12_shared_memory.cc#L270-L316), [shared_memory.h L23-31](https://github.com/xenia-project/xenia/blob/95a5c3ee250f80c3b9d139658649d9ffb6db3eec/src/xenia/gpu/shared_memory.h#L23-L31) | **One sparse GPU mirror of all guest memory.** A 512 MB *reserved* buffer, laid out by guest physical address. 4 MB DEFAULT heaps are mapped into it (UpdateTileMappings) only where something is used. Vertex data, index data, raw textures and resolves are all read from it at their guest offset, so overlapping uses never make a second copy. | Native D3D12 (Xenia is D3D12). We already use the same calls in `alias_rt.rs` (CreateReservedResource at :275, UpdateTileMappings on the COPY queue at :401-456), so they work on this driver. | **new, top 2.** Windows become ranges of one reserved buffer per title region (or per page-pool section), with 64 KiB tiles = our page. Gain: the 1.3 GB overlap goes, and the never-asked parts of windows too (up to ~1.7 GB more). Changes `shadow.rs:7093 loose`, `:669 window_mapped_for`. Effort L. Risk M-H: CPU writes can't go into DEFAULT tiles, so a refresh becomes an upload plus a GPU copy (row 2 or row 6). |
| 2 | Xenia | [UploadRanges L318-360](https://github.com/xenia-project/xenia/blob/95a5c3ee250f80c3b9d139658649d9ffb6db3eec/src/xenia/gpu/d3d12/d3d12_shared_memory.cc#L318-L360), [RequestRange L339](https://github.com/xenia-project/xenia/blob/95a5c3ee250f80c3b9d139658649d9ffb6db3eec/src/xenia/gpu/shared_memory.cc#L339) | A refresh is a memcpy of the dirty pages into a pooled UPLOAD ring, then one CopyBufferRegion per run into the mirror. The CPU never writes VRAM directly. | Native D3D12. | **new, comes with row 1.** It replaces our direct writes into the BAR windows. CPU cost is about the same (memcpy into write-combined memory); the GPU copy runs while the card sits idle about 20 ms a frame. |
| 3 | Xenia | [MemoryInvalidationCallback L424-480 (comment with fps numbers)](https://github.com/xenia-project/xenia/blob/95a5c3ee250f80c3b9d139658649d9ffb6db3eec/src/xenia/gpu/shared_memory.cc#L424-L480), [TriggerCallbacks L1677-1800, kMaxUnwatchExcess L1772](https://github.com/xenia-project/xenia/blob/95a5c3ee250f80c3b9d139658649d9ffb6db3eec/src/xenia/memory.cc#L1677-L1800) | **Fault widening.** One write fault invalidates up to 256 KB around the write (stopping at GPU-written pages) and unprotects up to 4 MB. Their comment: game CPU time went from 3 ms to 0.7 ms going from 64 KB to 256 KB. | VEH + VirtualProtect (what we use). | **new, top 5.** In `watch.rs:3536 open_fault` / `:1953 open_unlocked`, open an aligned run of 4 blocks when the neighbours are guarded and not GPU-pending. It trades fewer faults and less guard-lock time for more refresh bytes (on the wall thread). Effort S-M. Risk L (copying more is always correct). |
| 4 | Xenia | [watch buckets, kWatchBucketSizeLog2 L244](https://github.com/xenia-project/xenia/blob/95a5c3ee250f80c3b9d139658649d9ffb6db3eec/src/xenia/gpu/shared_memory.h#L244) | Watches (textures and other users) are filed in 4 MB buckets. An invalidation calls back only the watches in the buckets it touches, and they mark themselves outdated (push). | n/a (data structure). | **new, part of top 1** (with rows 7-8). |
| 5 | Xenia | [LoadTextureDataFromResidentMemoryImpl L1597](https://github.com/xenia-project/xenia/blob/95a5c3ee250f80c3b9d139658649d9ffb6db3eec/src/xenia/gpu/d3d12/d3d12_texture_cache.cc#L1597) | Textures are untiled and decoded by compute shaders that read the shared-memory mirror. No CPU-side texture copy. | Native D3D12. | Partly **have** (our host textures are card resources). Only worth a look if row 1 lands, since textures could then load from the mirror without a staging copy. Low priority. |
| 6 | RPCS3 (PS3) | [VKDMA.cpp dma_block_EXT L253-285](https://github.com/RPCS3/rpcs3/blob/4421bdee3e4584e51d389183eb236b8090a1bcdf/rpcs3/Emu/RSX/VK/VKDMA.cpp#L253-L285) | Imports guest memory (its always-writable mirror) as a Vulkan buffer used **only for transfers**: copy source and destination, never read by shaders. The GPU's copy engine pulls and pushes guest bytes, so the CPU does no memcpy. | VK_EXT_external_memory_host's D3D12 peers are `OpenExistingHeapFromAddress(1)` and `OpenExistingHeapFromFileMapping`. Our own probe (`inplace.rs:13-36`): opening from an address pins pages and blocks VirtualProtect on them. Opening from a **SEC_COMMIT** section pins nothing (0.2 ms for 256 MiB), and its views can still be protected or remapped. | **new, top 3.** Use the title's memory as a *copy source*, not as what shaders read. That's different from INPLACE, which was slow because every draw read RAM over PCIe. A bulk copy of about 69 MB a frame is a few ms of copy-engine time on PCIe 5. The page pool is SEC_RESERVE today (`victory-hle/src/modules/xmem.rs:748`; SEC_COMMIT already on Wine). Effort M-L. Risk M: the whole 6.2 GB section's commit is charged up front. |
| 7 | RPCS3 | [vm.cpp g_sudo_addr L43-58, L840-846](https://github.com/RPCS3/rpcs3/blob/4421bdee3e4584e51d389183eb236b8090a1bcdf/rpcs3/Emu/Memory/vm.cpp#L43-L58), [handle_access_violation L1551](https://github.com/RPCS3/rpcs3/blob/4421bdee3e4584e51d389183eb236b8090a1bcdf/Utilities/Thread.cpp#L1551) | Guest memory is mapped twice: a guest view whose protection is used for tracking, and a "sudo" view that is always writable, for the emulator's own writes (no faults). | Section views (MapViewOfFile3). | **have** (COPY_BESIDE, STORE_BESIDE, the writing-beside path). |
| 8 | RPCS3 | [texture_cache.cpp L14-95: min_lockable_data_size, lock vs hash](https://github.com/RPCS3/rpcs3/blob/4421bdee3e4584e51d389183eb236b8090a1bcdf/rpcs3/Emu/RSX/Common/texture_cache.cpp#L14-L95) | Sections under 4 KiB aren't page-protected; they're checked by hash. The lockable range is shrunk inward to whole pages so neighbours' writes don't fault. | n/a. | **new, minor** (row 13 has the same idea and fits better). |
| 9 | Ryujinx (Switch) | [RegionHandle.cs volatile L14-23, Reprotect L340-392](https://git.ryujinx.app/projects/Ryubing/src/commit/a2b812725bc48c27f7bab7cf45b3c41a127f1019/src/Ryujinx.Memory/Tracking/RegionHandle.cs#L14-L23) | A handle dirtied 5 times in a row (check count < 3) becomes "volatile": it isn't protected again and counts as dirty at every check. | — | **tried** (`GUARD_HOT`, `watch.rs:2589`; RESULTS: 56.8 to 59.4 ms, worse). Don't repeat it as is. |
| 10 | Ryujinx | [Buffer.cs sequence-number check L285-312](https://git.ryujinx.app/projects/Ryubing/src/commit/a2b812725bc48c27f7bab7cf45b3c41a127f1019/src/Ryujinx.Graphics.Gpu/Memory/Buffer.cs#L285-L312), [MultiRegionHandle.QueryModified(seq) L301](https://git.ryujinx.app/projects/Ryubing/src/commit/a2b812725bc48c27f7bab7cf45b3c41a127f1019/src/Ryujinx.Memory/Tracking/MultiRegionHandle.cs#L301) | **Push dirty flags plus a sequence number.** The fault sets a `Dirty` bit on each handle. Syncing a buffer is `if (seq != mySeq && handle.DirtyOrVolatile())`, a couple of loads, so a buffer already checked in this sync isn't checked again. | n/a (data structure). | **new, top 1.** Replaces our pull check (`shadow.rs:5303 Shadow::nothing_new`: two locks plus a walk of the journal's BTreeMap, about 2 µs) with a flag that `watch.rs:60 Journal::note` sets through a page-to-copies index. Targets the ~5,000 known-empty refreshes. Effort M. Risk M (a missed mark is a stale picture; keep a diagnostics compare mode). |
| 11 | Ryujinx | [BufferBackingState.cs L8-80, ShouldChangeBacking L212-270](https://git.ryujinx.app/projects/Ryubing/src/commit/a2b812725bc48c27f7bab7cf45b3c41a127f1019/src/Ryujinx.Graphics.Gpu/Memory/BufferBackingState.cs#L8-L80) | Each buffer counts sets, writes and flushes and moves between host memory and device memory. Buffers over 256 KiB start device-local; buffers written often from the CPU and rarely used by the GPU go to host memory. | Placement choice: GPU_UPLOAD (BAR) vs a shared buffer in RAM vs the card's own memory. | **new, minor.** "INPLACE for selected buffers only" (written every frame, small) is what this suggests; INPLACE=2 is near it but untested. Needs a per-copy traffic counter first. Low priority. |
| 12 | Ryujinx | [BufferManager.CreateHostImported L97-125](https://git.ryujinx.app/projects/Ryubing/src/commit/a2b812725bc48c27f7bab7cf45b3c41a127f1019/src/Ryujinx.Graphics.Vulkan/BufferManager.cs#L97-L125), [HostMemoryAllocator L51](https://git.ryujinx.app/projects/Ryubing/src/commit/a2b812725bc48c27f7bab7cf45b3c41a127f1019/src/Ryujinx.Graphics.Vulkan/HostMemoryAllocator.cs#L51), [PlaceholderManager L133](https://git.ryujinx.app/projects/Ryubing/src/commit/a2b812725bc48c27f7bab7cf45b3c41a127f1019/src/Ryujinx.Memory/WindowsShared/PlaceholderManager.cs#L133) | Imports guest memory as GPU buffers (host-pointer import), and backs guest memory with one shared section plus Windows placeholder views. | OpenExistingHeapFromAddress1 / FromFileMapping; VirtualAlloc2 + MapViewOfFile3 placeholders. | **have** (placeholders in xmem; INPLACE uses OpenExistingHeapFromAddress1). The import is reused as a copy source in row 6. |
| 13 | yuzu / Eden (Switch) | [buffer_cache.h uniform fast path L953-985](https://git.eden-emu.dev/eden-emu/eden/src/commit/ef22d01ad266118edfd67c7e04a07e4f019023a8/src/video_core/buffer_cache/buffer_cache.h#L953-L985), [DEFAULT_SKIP_CACHE_SIZE 4 KiB](https://git.eden-emu.dev/eden-emu/eden/src/commit/ef22d01ad266118edfd67c7e04a07e4f019023a8/src/video_core/buffer_cache/buffer_cache_base.h#L80) | **Small means copy, don't track.** Uniform buffers up to 4 KiB (up to 16 KiB if the CPU modified them) are read straight from guest memory into a stream buffer at every bind, with no cache and no check. | n/a. | **new, top 4.** In `host.rs:10990 refresh_front` / `:11209 flush_all`, a refresh of N KiB or less copies unconditionally instead of asking `nothing_new`. Copying 4 KiB into BAR costs ~0.3-0.5 µs, a check ~2 µs. Effort S. Risk L (more copying is always correct). It only pays if most of the 5,000 are small, so measure the sizes first. |
| 14 | yuzu / Eden | [word_manager.h L24-32 (CPU, GPU, CachedCPU, Untracked bit words)](https://git.eden-emu.dev/eden-emu/eden/src/commit/ef22d01ad266118edfd67c7e04a07e4f019023a8/src/video_core/buffer_cache/word_manager.h#L24-L32), [CachedWriteMemory L134-150](https://git.eden-emu.dev/eden-emu/eden/src/commit/ef22d01ad266118edfd67c7e04a07e4f019023a8/src/video_core/buffer_cache/buffer_cache.h#L134-L150) | Each buffer keeps 64-page bit words per state. A CPU write sets the bits in the buffers it hits; "is this range modified" is a popcount over a few words. "CachedCPU" writes are folded in once per submission. | n/a. | **new, part of top 1** (this is the bitmap form of row 10's flag, if a copy needs per-page answers). |
| 15 | yuzu / Eden | [device_memory_manager.inc UpdatePagesCachedCount L538-616](https://git.eden-emu.dev/eden-emu/eden/src/commit/ef22d01ad266118edfd67c7e04a07e4f019023a8/src/video_core/host1x/device_memory_manager.inc#L538-L616), [core/memory.cpp RasterizerMarkRegionCached L451-465](https://git.eden-emu.dev/eden-emu/eden/src/commit/ef22d01ad266118edfd67c7e04a07e4f019023a8/src/core/memory.cpp#L451-L465), [NCE fault L160-177](https://git.eden-emu.dev/eden-emu/eden/src/commit/ef22d01ad266118edfd67c7e04a07e4f019023a8/src/core/arm/nce/arm_nce.cpp#L160-L177) | A per-page cached counter (atomic u8) protects a page only on 0 to 1 and unprotects only on 1 to 0. Contiguous runs are merged into one Protect call. A range lock (`ScopedRangeLock`) replaces a global lock. NCE (native code) handles tracking through host faults. | VirtualProtect in runs; VEH. | **have** (`watch.rs:3391 protect_here` protects runs; `GUARDS_SHARD` shards the lock; the fault fast path is lock-free bitsets). |
| 16 | yuzu / Eden | [host_memory.cpp L137-170](https://git.eden-emu.dev/eden-emu/eden/src/commit/ef22d01ad266118edfd67c7e04a07e4f019023a8/src/common/host_memory.cpp#L137-L170) | Guest RAM is one **SEC_COMMIT** pagefile section (CreateFileMapping2), mapped into placeholder reservations (VirtualAlloc2 + MapViewOfFile3); fastmem uses the same views. | Same API. | Same as row 6's prerequisite: yuzu uses SEC_COMMIT, we use SEC_RESERVE. |
| 17 | yuzu / Eden | [texture_cache.h RunGarbageCollector L60-160](https://git.eden-emu.dev/eden-emu/eden/src/commit/ef22d01ad266118edfd67c7e04a07e4f019023a8/src/video_core/texture_cache/texture_cache.h#L60-L160) | Budget-driven texture eviction. Above an "expected" mark, images idle 25 frames go; above a "critical" mark (aggressive), idle 10 frames, 40 per tick. Costly-to-load and must-download images are spared unless aggressive. | DXGI QueryVideoMemoryInfo (we have it). | Partly **have** (`HOST_TEXTURE_MAPPED_S=60` in best-2, `resource.rs:2764-2790`). A next step for the 5.15 GB of host textures would be the tiered thresholds. Low priority. |
| 18 | shadPS4 (PS4, unified memory) | [page_manager.cpp PageState L41-90, UpdatePageWatchers L124-150, UffdImpl L290-415, SignalImpl L420-450](https://github.com/shadps4-emu/shadPS4/blob/8317cf44e0ac0a8f2bcde36f369ede568a1bc5a1/src/video_core/page_manager.cpp#L41-L150), [signals.cpp VEH L330](https://github.com/shadps4-emu/shadPS4/blob/8317cf44e0ac0a8f2bcde36f369ede568a1bc5a1/src/core/signals.cpp#L330) | Per 4 KiB page watcher counts; protect calls batched over runs. Linux uses userfaultfd write-protect mode; Windows uses VEH plus protect. | No userfaultfd on Windows; VEH and VirtualProtect, or write-watch. | **have** (same model as ours). |
| 19 | shadPS4 | [fault_manager.cpp L15-30](https://github.com/shadps4-emu/shadPS4/blob/8317cf44e0ac0a8f2bcde36f369ede568a1bc5a1/src/video_core/buffer_cache/fault_manager.cpp#L15-L30), [BDA page table buffer_cache.cpp L101-107](https://github.com/shadps4-emu/shadPS4/blob/8317cf44e0ac0a8f2bcde36f369ede568a1bc5a1/src/video_core/buffer_cache/buffer_cache.cpp#L101-L107) | Shaders reach guest memory through a GPU page table (buffer device addresses). A page they touch that has no buffer sets a bit in a GPU "fault buffer"; the CPU reads it back and creates the buffers. | No pointers in HLSL. The nearest thing is a tile-backed reserved buffer (row 1) plus a shader-written "read" bitmap. | **new, later.** It would say which 64 KiB tiles are really read (the 1.74 of 4.83 GB question), but a page first read before its bit comes back shows zeros for a frame. Picture risk; only after row 1. |
| 20 | Dolphin (GC/Wii) | [MemArenaWin.cpp L24-90](https://github.com/dolphin-emu/dolphin/blob/c241bf33a3fcb8d675e05b45fca3cf0293fe373a/Source/Core/Common/MemArenaWin.cpp#L24-L90), [MemTools.cpp VEH L53-106](https://github.com/dolphin-emu/dolphin/blob/c241bf33a3fcb8d675e05b45fca3cf0293fe373a/Source/Core/Core/MemTools.cpp#L53-L106), [TextureCacheBase.cpp CalculateHash L3145-3180](https://github.com/dolphin-emu/dolphin/blob/c241bf33a3fcb8d675e05b45fca3cf0293fe373a/Source/Core/VideoCommon/TextureCacheBase.cpp#L3145-L3180) | Placeholder arena plus VEH fastmem. Textures are re-validated by hashing (optionally only N samples); vertex data is streamed every draw with no tracking. | Same APIs. | **have** (arena, VEH). Sampled hashing is **n/a**: it can miss changes, and the picture comes first. |
| 21 | Cemu (Wii U) | [LatteBufferCache.cpp page hash L995-1045, DCFlush queue L1695-1720](https://github.com/cemu-project/Cemu/blob/2f49c079da1d50b85cea0ed99aedda58846b3523/src/Cafe/HW/Latte/Core/LatteBufferCache.cpp#L995-L1045) | No page protection for buffers at all. The guest's own `DCFlushRange` calls (cache flush before the GPU reads) queue pages; each queued page is hashed and uploaded only if its hash changed. | No public Xbox equivalent of a "the CPU wrote this for the GPU" call in raw title memory. | **n/a** for the hint. Hashing "written but unchanged" pages costs about what copying does (69 MB a frame): no. |
| 22 | Vita3K (Vita) | [renderer.cpp mapping methods L745-770](https://github.com/Vita3K/Vita3K/blob/2af1a8093572c1e1607bdcb5ca651c45050748c9/vita3k/renderer/src/vulkan/renderer.cpp#L745-L770), [map_memory L1352, DoubleBuffer L1555-1575](https://github.com/Vita3K/Vita3K/blob/2af1a8093572c1e1607bdcb5ca651c45050748c9/vita3k/renderer/src/vulkan/renderer.cpp#L1352) | Four ways to give the GPU guest memory: Disabled; DoubleBuffer (a GPU copy synced on requests); ExternalHost (host-pointer import, used in place); PageTable (shaders translate addresses through a table). Notes that protecting imported memory works only on NVIDIA under Linux. | Same split: our windows = DoubleBuffer, INPLACE = ExternalHost. | **have / tried.** Confirms that ExternalHost-in-place only pays where the GPU reads little, which matches our INPLACE result. |
| 23 | DXVK | [dxvk_memory.cpp budget fallback and priorities L1394-1425](https://github.com/doitsujin/dxvk/blob/3ae9055e2158d3d21e3cbc3756b5b7786e6309e8/src/dxvk/dxvk_memory.cpp#L1394-L1425), [freeEmptyChunks L1770](https://github.com/doitsujin/dxvk/blob/3ae9055e2158d3d21e3cbc3756b5b7786e6309e8/src/dxvk/dxvk_memory.cpp#L1770), [defrag L2661](https://github.com/doitsujin/dxvk/blob/3ae9055e2158d3d21e3cbc3756b5b7786e6309e8/src/dxvk/dxvk_memory.cpp#L2661) | Over the VRAM budget, it falls back to system memory. Empty chunks are freed on a timer. Each allocation gets a priority: dedicated (render targets) 1.0, host-visible VRAM 0.1 (ok to demote), others 0.5. It also defragments. | `ID3D12Device1::SetResidencyPriority` (the D3D12 form of memory priority). We call MakeResident / EnqueueMakeResident but **never SetResidencyPriority**. | **new, minor.** Under the ~12.4 of 15 GB budget, telling WDDM to demote idle host textures first and keep targets and windows might help the 1% lows. Effort S. Unknown gain; for after the top 5. |
| 24 | VKD3D-Proton | [resource.c ReBAR budget = heap/16, L11160-11170](https://github.com/HansKristian-Work/vkd3d-proton/blob/71cae091b06571e51446cf2a937f0b04c237c04d/libs/vkd3d/resource.c#L11160-L11170), [memory.c budget check L1054-1070](https://github.com/HansKristian-Work/vkd3d-proton/blob/71cae091b06571e51446cf2a937f0b04c237c04d/libs/vkd3d/memory.c#L1054-L1070), [README no_upload_hvv L211](https://github.com/HansKristian-Work/vkd3d-proton/blob/71cae091b06571e51446cf2a937f0b04c237c04d/README.md#L211) | UPLOAD heaps go to ReBAR (CPU-visible VRAM) up to 1/16 of VRAM, then fall back to system memory. It stops doing this if the game uses GPU_UPLOAD heaps itself. | D3D12_HEAP_TYPE_GPU_UPLOAD (we use it for BAR windows). | **have** (`WINDOWS_BAR_MB=4096` = 1/4 of VRAM, plus the BAR room percent; 6 and 8 GB tested, no change). |

## Ranked top 5 to try

The ranking weighs the owner's order (picture, then memory, then fps), how directly each item hits a measured
cost, and effort. None of these is a win until a run says so.

### 1. Push dirty flags per copy, so a clean refresh costs one load (Ryujinx rows 10, yuzu row 14, Xenia row 4)

- **What:** today a refresh asks "anything new for me?" by pulling. `Shadow::nothing_new` (`shadow.rs:5303`) takes
  the copy's `pending` and `copied` locks, then `watch::nothing_new` (`watch.rs:1329`, `new_in` at :1346) reads the
  journal under its RwLock and walks a BTreeMap of every page ever written, comparing asking numbers. That is about
  2 µs, ~5,000 times a frame. Flip it to push: when `Journal::note` (`watch.rs:60`) records a page as written (from
  write-watch or a guard fault), it looks up the copies covering that 64 KiB page in a page-to-copies index and sets
  each one's `stale` flag. Then `nothing_new` for a copy that isn't stale and has no shader writes pending is one
  atomic load. If a copy needs per-page answers, a small bit-word per copy (yuzu's WordManager) does the same.
- **Why it works:** writes are few and checks are many. The title writes 1,000-7,000 pages a frame against 5,600
  checks, so the work moves to the rarer event. Ryujinx does exactly this, plus a sequence number so a buffer is
  checked at most once per sync.
- **Already close, but not the same:**
  - `FLUSH_SKIP_KNOWN=1`/`=2` moved or flattened the check; "checking on the submitting thread costs what waking
    the helpers did".
  - `NEW_BATCH` read the journal once (noise).
  - Neither removed the per-check locks and journal reads.
- **Expected gain:** up to ~8-10 ms a frame on the submitting thread, if the check really is the cost, as the
  flushskip runs say. Could be the largest single fps step left (perhaps +2-4 fps; unverified).
- **Effort:** M. New: a page-to-copies index updated where copies are made and let go, a flag on `Shadow`, the fast
  path in `nothing_new`, and `nothing_new_all`.
- **Risk:** M. A missed mark means a stale picture.
  - Guard it with a diagnostics mode that computes both answers and logs any case where the flag says "clean" but
    the journal says "written".
  - Order matters: clear the flag *before* copying.
- **Switch:** `VICTORY_PUSH_STALE=1` (off by default).

### 2. One sparse shared GPU mirror instead of overlapping windows (Xenia rows 1-2; our `alias_rt.rs` already does the tile part)

- **What:** per title region (each private region and the page-pool section), one reserved buffer covering its
  address range.
  - 64 KiB tiles are backed from lazily made DEFAULT heap chunks, exactly as `alias_rt.rs` already does for render
    targets (16 MiB chunks indexed by section and page).
  - A "window" stops being its own buffer: it's a GPU address range inside the mirror, so two cells' reaches share
    the same tiles.
  - For page-pool views, every VA that shows the same physical page maps to the **same heap tile**. Tile aliasing
    is legal, so the views are deduplicated too.
  - A refresh writes into an upload ring and records CopyBufferRegion into the mirror (Xenia's `UploadRanges`), or
    uses item 3.
- **Why it works:** it is the BRIEFING's own lesson ("overlap can only be removed by windows that share memory"),
  done with tiles, so neither overlap nor unasked tiles cost memory.
- **Expected gain, memory:**
  - The 1.3 GB copied twice goes for certain.
  - If tiles are backed only where asked or copied, the window total could drop from 4.83 GB toward 1.7-3.1 GB.
  - Most of that is VRAM and BAR; the part of the windows in RAM (beyond the 4 GB BAR cap) and its commit also go.
  - Freed VRAM leaves room for textures (fewer demotions).
- **Expected gain, CPU:** neutral to slightly positive (no WC writes to BAR; the GPU copies while it would be idle).
- **Effort:** L. `shadow.rs:7093 loose`, `:669 window_mapped_for` and the window lifetime, plus the descriptor and
  root addresses that point at windows. Translated shaders read by 40-bit GPU address, and a mirror laid out 1:1 by
  title address makes that mapping simpler.
- **Risk:** M-H. First a probe in a throwaway device:
  - Can tile mappings go into a GPU_UPLOAD heap? If yes, the CPU can keep writing directly and no upload ring is
    needed.
  - `inplace.rs` found that tile mappings into *opened* heaps remove the device, so never test on the game's device.
  - Tile-mapping cost when the title remaps views.
- **Switch:** `VICTORY_WINDOW_MIRROR=1`, in a separate build folder (a rewrite, per the rules).

### 3. Let the GPU pull the dirty bytes: title memory as a copy source (RPCS3 row 6, Ryujinx row 12, Xenia row 2)

- **What:** open the page pool as a D3D12 heap with `OpenExistingHeapFromFileMapping` and place one buffer over it
  (`inplace.rs:230-242` already has the code path).
  - Our own probe says this pins nothing, and the title's views stay free to protect, remap and unmap.
  - That requires the section to be made with **SEC_COMMIT** (`xmem.rs:748`; it already is on Wine). yuzu/Eden do
    the same.
  - Then a refresh of view memory is a CopyBufferRegion from the pool heap (by physical offset) into the window
    (BAR or item 2's mirror) per dirty run. No memcpy on the submitting thread or the helpers.
  - The CPU then only records copy commands (~1 µs each, ~1,000 a frame). The copy engine moves the ~69 MB (a few
    ms at PCIe 5 x16, in the ~20 ms the card is idle).
  - Private title memory keeps the CPU copy (opening it from an address would pin up to 3.4 GB).
- **Why it differs from INPLACE (dropped):** INPLACE made shaders read RAM on every draw. Here RAM is read once per
  change, as a bulk sequential copy, and shaders still read VRAM.
- **Expected gain:** the view-memory share of the refresh copies (the 12.8 ms on the wall thread plus the helpers'
  ~290 ms a second). The share is unknown; measure it first (see the queue file below).
- **Effort:** M-L. Refresh paths in `host.rs:10990 refresh_front`, `:11192 flush`, `:11209 flush_all`; copy
  recording; offsets from VA to the section.
- **Risks:**
  - SEC_COMMIT charges the whole 6.2 GB section's commit at creation. Price it against today's commit.
  - The copy runs at GPU time, so it reads newer bytes than a CPU-time copy would. That matches the console and our
    `WINDOWS_OWN=0` default.
  - Ordering with GPU writes to the same windows.
- **Switch:** `VICTORY_POOL_COMMIT=1` (the section made committed) and `VICTORY_GPU_REFRESH=1`.

### 4. Small refreshes copy and don't check (Eden row 13, RPCS3 row 8)

- **What:** in `refresh_front` / `flush_all`, a copy range of `VICTORY_COPY_NO_CHECK_KB` or less (try 4 and 16) is
  copied unconditionally into its window, with no `nothing_new` and no hand-off to the helpers.
- **Why it works:** a check (~2 µs) costs more than writing 4 KiB to BAR (~0.3-0.5 µs). Eden does this for uniform
  buffers up to 4/16 KiB.
- **Expected gain:** 0 to several ms, depending entirely on how many of the ~5,000 known-empty refreshes are small.
  First add their sizes to the frame line (a few lines in the diagnostics build).
- **Effort:** S. **Risk:** L. More copying is never wrong, but watch the copy count and the card-side rehash.
- If item 1 lands, this matters less. It's cheaper to try first, though.

### 5. Fault widening for guards (Xenia row 3)

- **What:** when a guard fault opens block B, also open its guarded neighbours in an aligned 256 KiB run (B's
  4-block group), unless they're GPU-pending or aliased. Mark them written and re-guard them at the next copy as
  usual. In `watch.rs:3536 open_fault` (unaliased fast path) and `:1953 open_unlocked`.
- **Why it works:** the title writes streams. Xenia measured 3 ms to 0.7 ms of game CPU going from 64 KB to 256 KB.
- **Our trade-off:** fewer faults (about 471 a frame, about 18 ms on game threads, plus lock waits) against more
  refresh bytes on the wall thread.
  - `GUARD_HOT` (blocks left open) lost.
  - This differs: each neighbour is copied once and guarded again, not left open.
- **Effort:** S-M. **Risk:** L for the picture; M for speed. A/B it with `VICTORY_FAULT_WIDE=4` against 1.

## Already done or tested (don't re-try)

These are in our code, or were measured:

- The always-writable second view (RPCS3 sudo; ours: beside).
- Placeholder arena (yuzu, Dolphin, Ryujinx).
- VEH fault handler with lock-free bitsets and sharded locks (yuzu range locks; `GUARDS_SHARD`).
- Protect calls batched over runs (shadPS4, yuzu; `protect_here`).
- Write-watch asked once per submission (`ASK_ONCE`, on), asked early on a helper thread (`ASK_EARLY`, off by
  default; no RESULTS entry), and asked ahead with gap merging (`SPIKE_GAP_SMALL`).
- 4 KiB parts inside 64 KiB pages (`PAGE_PARTS`).
- Volatile handles (`GUARD_HOT`, worse).
- Host-pointer import used in place (`INPLACE=1`, 12.7 fps).
- The ReBAR budget (`WINDOWS_BAR_MB`).
- An idle texture rule (`HOST_TEXTURE_MAPPED_S=60`, adopted).

Untested switches seen in passing: `INPLACE=2` (small title buffers only) and `ASK_EARLY`.

## Not applicable here

- JIT store instrumentation and software write barriers (Dolphin and yuzu JIT fastmem backpatching, .NET's
  software write watch): the title's x86 code runs natively, so there are no stores to instrument.
- Guest cache-flush hints (Cemu's DCFlushRange): no public Xbox equivalent.
- userfaultfd (shadPS4 on Linux): no Windows equivalent; VEH plus protect and write-watch are what Windows has.
- Sampled texture hashing (Dolphin): can miss changes.

## A run that would help rank items 3 and 4 (for the lead to queue; it's a probe run, not a speed run)

`VICTORY_INPLACE_PROBE=1` already makes a census (`inplace.rs`, 30 s and 150 s in) of which title memory is private
and which is page-pool views. That says how much of the refresh traffic item 3 could move, and how big a SEC_COMMIT
pool would be. Its fps must not be compared with speed runs.

```
census-probe-a
REPO=E:\Games\GTA 6\Leonida Test Lab\Data\Builds\onehome-spike3
HOME=user
LAUNCHER=1
EXTERNAL=deck
VICTORY_INPLACE_PROBE=1
VICTORY_GUARDS_SHARD=1
VICTORY_SWEEP_ASYNC=1
VICTORY_WINDOWS_BAR_MB=4096
VICTORY_COPY_BESIDE=1
VICTORY_STORE_BESIDE=1
VICTORY_WIDE_THREADS=6
VICTORY_SPIKE_GAP_SMALL=1
VICTORY_SUBMIT_SPLIT=1
VICTORY_OFF_LINE=1
VICTORY_HOST_TEXTURE_MAPPED_S=60
VICTORY_TITLE_PATCH=2215bdc:732e:9090,2215c70:7404:9090,2215d84:7404:9090
```

What to read in `<label>-ztrx.err`: the census lines (private vs view bytes, and whether the pool section is
committed or reserved). For item 4, a diagnostics-build counter of refresh sizes still needs to be written.

## What to test, and what I expect

1. **Push stale flags** (`VICTORY_PUSH_STALE=1`): refreshes 12.8 ms down toward 3-5 ms; the picture identical (the
   diagnostics compare mode logs zero mismatches).
2. **Sparse mirror** (separate build): windows 4.8 GB down toward 2-3.5 GB, commit down 1-2 GB, fps the same. Probe
   tile mappings into GPU_UPLOAD heaps first.
3. **GPU-pulled refresh of the pool** (`VICTORY_POOL_COMMIT=1` + `VICTORY_GPU_REFRESH=1`): the view share of
   refresh time leaves the CPU; commit may go *up* (price it with the census).
4. **Small copies without checks** (`VICTORY_COPY_NO_CHECK_KB=4/16`): a gain only if the known-empty refreshes are
   mostly small.
5. **Fault widening** (`VICTORY_FAULT_WIDE=4`): fewer faults; fps unclear; cheap A/B.

## Sources read (commits)

Xenia 95a5c3e, RPCS3 4421bde, Eden (yuzu lineage) ef22d01, Ryujinx (Ryubing) a2b8127, shadPS4 8317cf4,
Dolphin c241bf3, Cemu 2f49c07, Vita3K 2af1a80, DXVK 3ae9055, VKD3D-Proton 71cae09. Public docs:
[D3D12 GPU upload heaps spec](https://microsoft.github.io/DirectX-Specs/d3d/D3D12GPUUploadHeaps.html),
[D3D12 resource heaps spec](https://microsoft.github.io/DirectX-Specs/d3d/ResourceHeaps.html) (reserved resources
may alias; GPU reads through overlapping placements are defined, a concurrent read and write to the same region is
not), [GetWriteWatch](https://learn.microsoft.com/en-us/windows/win32/api/memoryapi/nf-memoryapi-getwritewatch).
Whether UpdateTileMappings accepts GPU_UPLOAD heaps isn't stated in either spec; it needs a probe.
