# Brainstorm: shortening the submitting thread (CPU), restructuring ideas

Brainstorm helper, 29 Nov 2026 (EST). Research and design only: no code in the spike tree, nothing
on the PC. One throwaway prototype in `/tmp/bs-cpu/epoch` (numbers below). Source read:
`/home/claude/spike` branch `spike3-mem2` (61a6b22). Line numbers are from that commit.

## 0. What the data really says (read this first)

The briefing says the submitting thread is "busy ~38-45 ms of a ~48 ms frame". That is **wall time
inside submissions, not CPU time**. Three sources agree that only about half of it is running:

| Source | Submitting thread |
|---|---|
| tracy-split thread waits (`tracy-split-thread-waits.csv`, 81 looks in the timed 30 s) | `victory-submit`: 13.8 CPU-seconds in ~30 s = **~22 ms of CPU per 48 ms frame**; running 31% of looks, waiting on a lock or condition variable 62%, wanting a CPU only 3.7% |
| soak diag frame line (`texmap-soak-memory-lines.txt`, line "thread 21380 submitted 17.4x/frame") | in its submissions **16.8 ms user + 5.7 ms kernel = 22.5 ms CPU of 43.6 ms wall**; between submissions 20.6 ms (5.6 ms of it running) |
| tracy-split zones | `wide: run jobs` (the caller side of `shadow.rs:1925 wide`): 292 ms a second, 85% of it on one thread (id 9, also the only `heap pass: find changed memory` thread, so the submitting thread): ~12 ms a frame inside refresh hand-offs |

And the machine is full:
- The game process used ~287 CPU-seconds in the ~30 s of looks: **~9.6 of 12 logical CPUs**.
  On average ~7.4 of its threads were running and ~9 were runnable and waiting for a CPU.
- The 8 THIN list threads (`victory-list-0..7`) alone are **38% of the process's CPU**
  (~108 CPU-seconds, 3.6 logical CPUs). The title's own threads ~2.3, the submit chain
  (submit, send, relay, late-wait, aside, heap-sync, 6 wide helpers, views/records) ~1.8, audio 0.17.

What this means for every idea below:
1. The submitting thread is not short of CPU (it waits for a CPU only ~4% of the time). It is
   short of **things it waits for**: helpers finishing a flush, locks other threads hold, the next
   submission from the title (via the THIN translation), and kernel calls.
2. Moving work to another thread only helps when that thread starts at once and the moved work
   was on the waited-for path. With ~9 runnable threads queued for a CPU, a woken helper often
   starts late. This is why SUBMIT_SPLIT (submitting thread 45.3 -> 41.5 ms, frame +2%),
   FLUSH_SKIP_KNOWN=1, NEW_BATCH and XMA_FAST (whole-PC CPU 99 -> 95%) each moved 1-2 ms and
   the frame stayed.
3. Two things did move the frame: fewer, bigger submissions (JOIN_PARTS=8: -5 ms) and getting
   the submitting thread scheduled sooner (SUBMIT_PRIORITY=2: +0.8 fps over 7 pairs, but ~100 ms
   spikes). Both cut **waiting**, not instructions.
4. An unknown that decides how much any of this can give: is the frame bounded by the
   submitting thread (consumer) or by the title plus translation (producer)? The 20.6 ms
   "between submissions" in the soak run says the producer is sometimes the wall too. See
   Step 0.

### Step 0, before any new code (both nearly free)

- **Read what is already logged.** Every run's `<label>-ztrx.err` has the line "submissions
  prepared by a thread of ours, per frame (VICTORY_ASYNC_SUBMIT)". Its fields "threads of the title
  waited # ms for room in the line, # ms at presents" give the answer to point 4. Title waiting
  at presents for many ms a frame: the submitting thread is the wall (work on it pays off).
  Near 0: the title and translation are the wall, and the thread idles between submissions
  (the ideas below give little until the producer is faster; look at THIN instead).
  The "card's clock per frame" line gives the card's idle split the same way.
- **CPU next to wall for each stage.** `Split`/`stage.next` already time each stage. Add
  `QueryThreadCycleTime` (or `GetThreadTimes`) at each `stage.next` in `Host::submit`
  (host.rs:7380-7968), and print "running X of Y ms" per stage on the existing "preparing per
  frame" line. That is about 20 calls a submission, ~350 a frame, well under 0.2 ms. It shows
  which stages are work and which are waits, which no profile we have can show. (The queued
  `tracy-stages` run gives the stage walls; Tracy's context switches give CPU time only in the
  GUI, not in the CSV export.)

---

## Ranked top 5

### 1. Make the big heap's refresh cost what changed, not its size (with lock-free write epochs)

**What it attacks.** The lists' steps' refreshes (~12.8 ms on the submitting thread). The long
pole inside them:
- Soak diag copystat: `copied from 0x223d0000+0xae00000 (memory 0x40000): 9.8x/frame, 1793.72
  MB/frame, 5.91 ms/frame`. That is one copy, the title's **174 MB bindless heap**
  (card_steps.rs:15-25 describes it: skinning passes write through a view of it, and the
  title's ring of constants lives in it). It is refreshed ~10 times a frame, about once per
  submission that reads it, at **~0.6 ms each, 5.9 ms a frame**. The next largest is 0.22 ms a frame.
- Each of those refreshes is **one job**: `Shadow::update` (shadow.rs:5262) -> `update_free`
  (5364) -> `watch::writes` (watch.rs:1239: collects every page ever written in 174 MB from the
  journal's BTreeMap under the JOURNAL read lock) -> `copy_stale` (shadow.rs:5452: a loop over
  all 2,784 64-KiB pages) -> `take_all` (5519). Only `take_all` splits, and only past 1 MB
  of changed bytes. So in each flush, one thread spends ~0.6 ms on it and the flush can't end
  sooner, however many helpers there are.
- This explains FLUSH_SKIP_KNOWN=1. It put the ~4,700 known-empty checks on the submitting thread
  **in front of** the hand-off. The prototype (below) says an uncontended check costs ~0.1 µs, so
  those checks were cheap. The flush still ended when the heap's one long job ended.

**The change.** A write epoch per 2 MiB chunk of title addresses: the highest asking number
noted for any page in the chunk.
- Written only in `Journal::note` (watch.rs:60), which the review confirmed is the only place the
  journal's pages are written, under the JOURNAL write lock. One store.
- Read with plain atomic loads, no lock.
- Two uses:
  - **(a) Updates of long copies.** `watch::writes` / `copy_stale` walk only chunks whose epoch is
    above the copy's lowest taken number in that chunk. The heap's update goes from 2,784 pages to
    the few chunks the ring and the title's writes touched since the last refresh. The rest of the
    update is cut into chunk jobs, so no single job runs 0.6 ms.
  - **(b) The ~4,900 known-empty checks a frame (`Shadow::nothing_new`, shadow.rs:5303).** They
    become "every chunk of my range has an epoch at or below my `ranged` number": two or three
    atomic loads, with no `copied` mutex, no `OWNED` read lock, no `JOURNAL` read lock. If the
    answer is not clear, fall back to today's exact check.
  - The copy's `ranged` number has to be readable without its mutex: a seqlock or an
    `AtomicU64` beside `copied.ranges`.

**Why it shortens the path rather than moving work.**
- It deletes work: the walks over pages nothing wrote, and the lock traffic. Frame line: "journal
  read 146 waits, 8.13 ms" and "guards 68, 8.15 ms" a frame, all threads.
- It also removes the serial 0.6 ms that each flush waits on.
- Up to ~5-6 ms of the submitting thread's wall a frame: the heap's 5.9 ms is a diagnostics-build
  number, so perhaps 4 ms in a plain build. Plus some of the lock waits.
- Amdahl: with fewer refresh waits, the frame gains only if Step 0 says the submitting thread is
  the wall.

**Hazards.**
- **A missed write gives a stale picture (broken meshes, wrong constants).** Safe by
  construction if every write path goes through `Journal::note`. The review of helper-flush
  checked that it does: asking, owner writes, `wrote`, `elsewhere`, faults, guards.
- The epoch only ever says "maybe written" or "certainly not written since N". It is never
  more optimistic than the journal.
- **Lock order.** Readers take no lock, so the `copied` -> `JOURNAL` order is untouched.
- **Torn reads.** The note store races a reader only for asking numbers above the submission's
  kept asking. Those writes are left to the next submission today too (the `ask_once` rule).

**Effort.** Medium: watch.rs (epoch array, written in `note`, a lock-free `nothing_new_fast`, a
chunk filter in `writes`), shadow.rs (an atomic `ranged`, chunk jobs in `update` for long
copies). Behind `VICTORY_WRITE_EPOCHS=1`.

**Smallest experiment.**
1. **Diagnostics pair, counters only, no behaviour change.**
   - Compute both answers and count where they differ: "epoch says clean, exact says new" must be
     0; "exact says clean, epoch unsure" is the fallback rate.
   - Time `Shadow::update` for copies of 16 MiB or more (about 10 a frame, cheap), split into
     `writes`, the page loop, `take_all` and guard work. This shows where the 0.6 ms goes before
     anything is built.
2. **Speed pairs `epoch-a, eref-a, epoch-b, eref-b`.**
   - Expect "refreshes" on the frame line 13 -> 7-9 ms.
   - Expect the copystat heap line from 5.9 ms to under 1 ms a frame.
   - fps: 0 to +1.5, depending on Step 0.
   - Picture: zoom on the head.

Prototype (`/tmp/bs-cpu/epoch`, 2-core Xeon, 5,000 copies over a journal of ~87,000 pages):

| | 1 thread | 2 threads |
|---|---|---|
| locked check (mutex + OWNED read + JOURNAL read + tree walk) | 107 ns | 84 ns |
| epoch check (atomic loads) | 2 ns | 2 ns |

So 5,000 locked checks are ~0.5 ms when nobody writes. The real cost is the waits when writers
hold JOURNAL, plus the long single update. That is why (a) is the main part and (b) the bonus.

### 2. Take the write-watch asking off the submitting thread's path (ASK_FIRST now, asking one submission ahead later)

**What it attacks.** "asking the write watch" ~7.7-8 ms a frame. It is kernel work
(GetWriteWatch with reset over ~1.3 GB in ~350 askings), done in series right after card-step
planning (3.3-3.6 ms) and the look at flights.

**Step A, nothing to build: `VICTORY_ASK_FIRST=1`.** The switch already exists (watch.rs:933, used
at host.rs:7426 and 7573). It starts the submission's one asking on a kept thread the moment the
submission has the lock. That thread runs beside the card-step planning, the look at flights,
the heaps' records start and the sweep, and the asking is waited for where it was made before.
- Never tested on this PC (not in RESULTS.md).
- Upper bound: the planning it overlaps, so about **-3.5 ms of submitting-thread wall a frame**.
- It is real overlap of two serial stages, not moved work, as long as the asking thread gets a
  CPU at once. Check that it runs at the submitting thread's priority, not normal.
- Hazards are already written up in its doc comment. Writes made in the few hundred µs between
  go to the next submission, as with `ask_once`. After a wait for flights the asking is made again
  whole.

**Step B, new: asking one submission ahead.** As soon as submission N+1's lists are translated
(`Job::Lists` met in queue/behind.rs), the kept thread works out N+1's spans (`copy_spans`) and
asks for them while the submitting thread is still on N. At N+1, the submitting thread asks only
what that asking can't hold:
- the card-step list's ranges (`ask_more`, as ASK_FIRST does);
- a full asking again if flights were waited for or settled since (as ASK_FIRST does).

Up to the whole ~8 ms off the path.
- Hazard: N's own CPU steps (title buffer copies, Placed, our steps) and landings write title
  memory that N+1 reads.
- Today those are caught by the asking that comes after them in time. With an early asking they
  must be caught otherwise:
  - our own writes are noted in the journal (`wrote`, host.rs Step::Copy and place.rs:108);
  - landings set the kernel's write-watch bits, which the next asking sees;
  - so the asking-ahead must be re-made for ranges that N's steps or landings touched (the journal
    knows which), or be skipped whenever a flight landed in between.
- Without that rule the picture can go wrong, so Step B needs a review.

**Smallest experiment.** Speed pairs `askfirst-a, aref-a, askfirst-b, aref-b` with
`VICTORY_ASK_FIRST=1`.
- Check the frame line: "asking the write watch" should fall by about the planning time, and the
  `ASKED_FIRST` counters should show it was used.
- Expect fps 0 to +0.7. Picture: zoom on the head.
- Build Step B only if A shows the overlap is real (asking ms down, frame down).

### 3. Stop the guard churn: hot blocks of view memory checked by hash, not protected again every frame

**What it attacks.** The cost of tracking writes in memory that write-watch can't see (views of
sections, such as the 174 MB heap and page-pool views). Soak frame line, per frame, all threads:
- **379 blocks made read-only** and **363 write faults** (12.2 ms on the title's threads).
- **13.6 ms changing protections**.
- 4.9 ms waiting for the guards.

Almost every block protected again is faulted open again within about a frame. That is
~25-30 ms of CPU a frame on a full machine. Each VirtualProtect on a mapped view also sends a TLB
shootdown to every CPU running the process. The protecting happens inside refreshes, possibly
inside the heap's 0.6 ms updates (`watch.rs:3085 guard`), so on the submitting thread's path.

**Why GUARD_HOT failed, and what is different.** GUARD_HOT left rewritten blocks open for 50 ms.
An open block of view memory has no other tracker, so every copy over it was no longer "known to
copy nothing". The heap's 4,100 buffer views turned into full updates, and the frame got
2.5 ms slower.

The change here: a block that was faulted open in, say, 3 of the last 8 frames stays open with
no protection, and the first refresh of each submission that reads it hashes its sixteen 4 KiB
pages from title memory and copies only the pages whose hash changed.
- Hashing reads title memory, which is cached, never the write-combined copy. xxh3 or crc32c
  runs at ~10 GB/s, so ~6 µs for a block, against ~70 µs for one fault plus one re-protect.
- The block is then marked "clean as of asking A", so the views over it keep the cheap "nothing
  new" answer (a third input to idea 1's epoch check).
- A block that hashes clean for 16 frames goes back to being protected.

**Why it shortens the path.**
- It deletes VirtualProtect calls and faults, which is total work on a full machine. Freed CPU
  helps the title and translation too, which matters if Step 0 says the producer is also the wall.
- It cuts the protecting out of the refreshes on the submitting thread.
- Expected (a guess): refreshes -1 to -3 ms; the title's threads -10 ms of CPU a frame.

**Hazards.**
- A hash collision would leave a changed page stale. Use 64-bit hashes; the chance is negligible.
- A write landing while the block is hashed: the same race as copying it today, and the next
  submission sees it.
- Pages written through another view of the same memory (DirectStorage destinations, see
  `refresh_check`): hashing title memory sees them, which is better than guards.
- Memory: 8 bytes per 4 KiB for open blocks only, a few KB.

**Effort.** Medium-high: a new block state in watch.rs, the hashing pass at the first refresh,
and the switch.

**Smallest experiment.**
1. Diagnostics counters first:
   - re-protects a frame of blocks also re-protected in the previous frame (the churn);
   - the top 10 copies by re-protects;
   - VirtualProtect µs on the submitting thread against other threads.
   If the churn is below ~100 blocks a frame or sits off the submitting thread, drop the idea.
2. Then switch `VICTORY_GUARD_HASH_HOT=1`, speed pairs, and the head-zoom picture check.

### 4. A deeper line between the title and the submitting thread (two-frame pipelining)

**What it attacks.** Phase gaps between the producer (title plus THIN translation) and the
submitting thread, measured as the submitting thread's "between submissions" time:
- ~5-7 ms a frame in speed runs (48 ms frame against ~41 ms in submissions);
- 15 ms of idle (20.6 ms between, 5.6 ms of it running) in the soak run.

Today `VICTORY_SUBMIT_FRAMES` = 1 (queue/behind.rs:963): a present returns once the frame before
is handed over, so the title can be about one frame ahead. `VICTORY_SUBMIT_DEPTH` = 64
submissions (955).

**The change, nothing to build.**
- `VICTORY_SUBMIT_FRAMES=2`, with `VICTORY_SUBMIT_DEPTH=128` if needed.
- Control: `VICTORY_SUBMIT_FRAMES=0` (no frame ahead). If 0 is as fast as 1, depth never binds
  and the idea is dead.

**Why it could shorten the frame.**
- With a deeper line, a slow title stretch and a slow submit stretch can overlap instead of
  adding up. The frame tends towards max(producer, consumer) instead of their sum minus some
  overlap.
- Honest limit: it does not make the submitting thread's own 41 ms shorter. If the submitting
  thread is the wall all the time, it gives 0.
- The title may also bind first through its own fence on frame k-2. Then the depth setting
  changes nothing.
- The Step 0 "waited at presents" number predicts it: many ms there means 1 frame of depth is
  binding.

**Hazards.**
- +1 frame of input lag (~48 ms).
- More flights and upload memory in flight. Watch commit: 46 of 50.7 GB.
- The order of everything is unchanged, so the picture is unchanged.
- 1% lows may get better (more slack).

**Effort.** None.

**Smallest experiment.** Speed pairs `frames2-a, fref-a, frames2-b, fref-b`, plus one `frames0-a`.
- Compare fps, 1% low, and commit peak.
- Compare "between its submissions" and "waited at presents" on the frame line.

### 5. Priority only for the chain the frame waits on (SUBMIT_PRIORITY=2 without its spikes)

**What it attacks.** The only change so far that moved the average by getting the submitting
thread scheduled sooner: `VICTORY_SUBMIT_PRIORITY=2`, +0.8 fps (7 pairs, better in 6), but
~100 ms spikes in 9 of 10 runs.

On a machine with ~9 runnable threads waiting, the spikes look like starvation or priority
inversion. The submitting thread at highest priority keeps a CPU from a thread it then waits for:
- a THIN thread translating the next list it needs (`Job::Lists`);
- a title thread holding a guard or journal lock;
- a helper finishing its last job.

Windows only boosts a starved thread after seconds, and SRW locks give no priority inheritance.

**The change (new switch).**
- Highest priority only while the submitting thread does serial work.
- Above-normal (today's level) while it waits: before the condition-variable wait in
  `Beside::drop` (shadow.rs:2007) and in `Lane::serve` (queue/behind.rs:296), and around
  `relay_wait`/`settle`.
- Helpers take the submitter's priority for the jobs it hands them (set once per hand-off, not
  per job). "Helpers at priority 2: worse" raised them always, which takes CPUs from the title.
- About 40 priority changes a submission at ~1 µs each, so under 1 ms a frame. Measure that
  overhead.

**Why it shortens the path.** It cuts the waiting part of the submitting thread's critical path
(the "woken but not running yet" delays; the WAIT_SPIN doc counts 2-4 ms a frame of them). It
doesn't make anyone wait for a CPU it was holding while idle.

**Hazards.** No picture risk. Spikes if it is done wrong. The test is the spikes column.

**Effort.** Low-medium (cores.rs:321, shadow.rs wide, queue/behind.rs serve).

**Smallest experiment.**
1. First a `TRACY=1` run with `VICTORY_SUBMIT_PRIORITY=2` that catches one ~100 ms spike. Find which
   thread the submitting thread waited for, and whether that thread was runnable but not running.
2. Then the scoped switch, 4 pairs against best-2. Look at average fps, stutters, 0.1% low, p99.

---

## Rejected (or not yet), and why

| Idea | Verdict | Why |
|---|---|---|
| Translate the title's lists on worker threads as soon as the title submits them | **Already done** | `VICTORY_THIN=1` translates at the title's list calls on 8 threads. They are now 38% of the process's CPU (3.6 logical CPUs), with 47-67% of their time waiting on locks or conditions. If Step 0 says the producer is the wall, THIN's cost (71,400 calls a frame, "list calls 399 ms" of all threads) is the next target, in a brainstorm of its own. |
| Split a submission into per-list jobs that run in parallel and join | Reject | What is safe to run in parallel already is: the up-front refreshes (`refresh_front`, host.rs:7620, on the wide helpers), preludes when there are 4 or more (7644), the heaps' records (beside), snapshots (SNAP_BESIDE), sending (SUBMIT_SPLIT). What is left in `run_deferred` is ordered by memory: title buffer copies done on the CPU, Placed copies, our own steps (`Step::Run` ends the asking), fills that read title memory, refreshes before shader writes. A later list must see an earlier list's CPU writes. Running them in parallel needs a dependency graph by address for every step, which is a high risk to the picture, for the ~9 ms of list steps that are neither refreshes nor copies, which nobody has split yet. Revisit after Step 0 and `tracy-stages` show what those 9 ms are. |
| Refreshes one submission ahead, from write-watch snapshots | Reject for watched memory; maybe later for guarded memory | Write-watch can only say what changed by asking again over the whole range, at the same kernel cost (cost grows with size, not with what changed). So "refresh early, check later" doubles the asking (~20 ms a frame of kernel time on all threads, on a full machine). For guarded and owned memory the check later would be cheap with idea 1's epochs, so it becomes possible after ideas 1 and 3. |
| Refresh copies done by the card (copy queue from a mapped staging ring) | Reject now | A staging ring is still a CPU copy. The card can only copy directly if title memory is a D3D12 heap. `INPLACE=1` showed most of it can't be opened by address (633 page-pool views turned down), and the card reading RAM in place gave 12.7 fps. `OpenExistingHeapFromFileMapping` over our own page-file section was never tried, but it can pin gigabytes at 46 of 50.7 GB commit. The ceiling is ~5 ms (the copy-skip test, picture wrong on purpose). Maybe later, as a memory project. |
| Batch the small copies into the card's memory (7,208 ranges, 25.7 MB a frame) | Small fix | Merging neighbouring ranges cuts call overhead in "copies in the card's memory" (3.1 ms) and the sender's recording (3.1-3.9 ms), perhaps 1 ms in all, partly on the sender (not the wall). The same class as the fixes that moved 1-2 ms. Do it only if a stage-CPU line shows that stage is CPU, not waiting. |
| Swap write-watch for guards everywhere, or the other way | Reject | Guarding private memory wholesale costs a fault per first write: ~1,400 4-KiB pages written a frame at ~30 µs, about 40 ms on the title's threads, against 8 ms of asking. View memory can't use write-watch at all. Only the per-block, by-heat choice of idea 3 makes sense. |
| A lock-free journal as a project of its own | Folded into 1 | Readers are what wait (146 waits, 8.1 ms a frame). Idea 1 makes the read side wait-free and leaves the single writer under its lock. |
| Card-step planning (2.7-3.6 ms) done per list at list close, on the THIN threads | Later | It is only off the path if the producer has slack. The part that depends on flights in the air must stay at submit time, and nobody knows yet how much of the planning that is. Measure with the stage-CPU line first. |
| More or fewer helpers, spinning, an own core, helpers at priority 2, more joining | Tried | All in RESULTS.md: noise or worse. They change how waiting is spread, not what is waited for. |

## Queue files the lead can use as they are (existing switches, no build)

Base: `onehome-spike3`, best-2 settings without `WC_NO_BACK_MIN_KB=4`:
`VICTORY_GUARDS_SHARD=1 VICTORY_SWEEP_ASYNC=1 VICTORY_WINDOWS_BAR_MB=4096 VICTORY_COPY_BESIDE=1
VICTORY_STORE_BESIDE=1 VICTORY_WIDE_THREADS=6 VICTORY_SPIKE_GAP_SMALL=1 VICTORY_TITLE_PATCH=...
VICTORY_SUBMIT_SPLIT=1 VICTORY_OFF_LINE=1 VICTORY_HOST_TEXTURE_MAPPED_S=60`.

| Labels | Adds | Expect |
|---|---|---|
| `askfirst-a/b` vs `aref-a/b` | `VICTORY_ASK_FIRST=1` | "asking the write watch" down by ~3 ms; fps 0 to +0.7 |
| `frames2-a/b` vs `fref-a/b`, plus `frames0-a` | `VICTORY_SUBMIT_FRAMES=2` (and `=0`) | 0 to +1 fps if the title waits at presents today; else no change; watch commit |

Before either, grep the latest best-2 references' `-ztrx.err` for "submissions prepared by a thread
of ours" and "card's clock per frame" (Step 0). That decides how much any of the five can give.

## Summary: what to test, and what to expect

1. Step 0 (read two existing log lines; add stage CPU next to wall): no fps change; decides
   whether the submitting thread or the producer is the wall.
2. `VICTORY_ASK_FIRST=1` speed pairs: about -3 ms of asking on the submitting thread, fps 0 to
   +0.7.
3. `VICTORY_SUBMIT_FRAMES=2` (and `=0` as control): 0 to +1 fps; costs one frame of lag.
4. Build idea 1 (write epochs, starting with the diagnostics counters): refreshes 13 -> 7-9 ms,
   fps 0 to +1.5.
5. Build idea 3's churn counters; build the hashing only if churn is over ~100 blocks a frame on
   the submitting thread's path.
6. A Tracy run with SUBMIT_PRIORITY=2 to catch one spike, then the scoped priority switch.

All fps numbers above are guesses, not measurements.
