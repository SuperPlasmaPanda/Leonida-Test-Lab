# The Lab's frame timer on Linux

`ltl-timer.c` is a small Vulkan layer. The Lab puts it into every game it starts (`XDG_DATA_DIRS`, `VK_INSTANCE_LAYERS`), so nobody
has to install a frame timer. It draws nothing and writes no files: it notes when each frame was handed over and, while the Lab asks for it,
when the graphics card began and ended the work of each frame. The numbers go into a ring in shared memory, `/dev/shm/LTL-frames-<pid>`,
which the Lab reads (`src/Ltl.Platform.Linux/FrameLayer.cs`) and writes out under PresentMon's column names where the meaning is the same:

| Column | Here | PresentMon on Windows |
|---|---|---|
| MsBetweenPresents | from one frame's present call to the next one's | the same |
| MsCPUBusy | from the end of the last present call to the start of this one | the same |
| MsCPUWait | inside the present call | the same |
| MsGPUBusy | time in which any of the frame's submitted work ran on the card (several queues at once count once) | the same, from the driver's events |
| MsGPULatency | from the end of the last present call until the card began with the frame | the same |
| MsGPUWait | time between the card's first and last work of the frame in which it had none of it to do | the same |
| MsUntilDisplayed | from the present call to the frame's first light on the screen (Wayland) | the same |
| MsBetweenDisplayChange | from the frame shown before this one to this one | the same |
| DisplayedTime | from this frame to the next one that was shown | the same |
| DisplayLatency | from the end of the last present call to the frame's first light (Wayland) | from the frame's start |
| FrameType | `Application`: a picture the game began itself; `frame generator`: one made between two of its own | the same words for the first, the generator's name for the others |
| MsBetweenSimulationStart | from the start of the game's last own frame to this one's | the same |
| MsPCLatency | from the moment the game read the input for the frame (its start, where it names no such moment) to the frame's first light (Wayland) | from the input's arrival at the PC |

The last three are there for a game with NVIDIA Reflex (VK_NV_low_latency2): it gives every frame a number and tells the driver what it does when, and
the layer reads those calls on their way (`vkSetLatencyMarkerNV`). A picture handed over under the number of the frame before is not a new frame of the
game's. Under X11 the third is `MsInputUntilTaken` (below). Pictures the driver makes by itself (Smooth Motion) are not seen by anybody but the driver.

NA in the four before them: the frame never reached the screen. Empty: not told. The columns are there only where somebody tells:
- **Wayland**: the graphics driver, from the desktop (VK_EXT_present_timing with VK_KHR_present_id2; NVIDIA 620 and Mesa have them).
- **X11**: the X server announces every picture it puts on (its Present extension; the layer listens on a line of its own). It says when the
  desktop took the picture at a refresh, not when its light left the screen: so the first column is `MsUntilTaken`, and there is no
  DisplayLatency. Of two pictures taken at the same refresh only the later was seen. Where the server passes pictures straight on (a flip,
  as on the owner's AMD card under COSMIC) it gives the refresh before, which says nothing: the first 8 announcements are checked, and the columns
  are left out.

How it is shown, for every frame: `PresentRuntime` (Vulkan), `SyncInterval` (1: waits for a refresh; 0: does not) and `AllowsTearing`, from the way the
game asks for its pictures to be shown (Vulkan's present mode). Under X11 also `PresentMode`, in the X server's own words: `X11: Flip` (the picture
itself is passed on) or `X11: Copy`. What the desktop does with it then (its own drawing, or straight to the screen) nobody tells, and under Wayland
the driver tells neither, so the column is left out there.

Not on Windows: `MsWaitingInFrame`, the part of MsCPUBusy the presenting thread stood in a Vulkan wait (for a fence, a semaphore or the next picture).

All times are CLOCK_MONOTONIC in ns. The card's own clock is lined up with it twice a second (VK_KHR/EXT_calibrated_timestamps).

## The block

| Offset | Type | Field |
|---|---|---|
| 0 | u8[8] | `LTLFRAM1`, written last |
| 8 | u32 | version, 1 |
| 12 | u32 | the game's process id |
| 16 | u64 | written: frames noted so far |
| 24 | u64 | resolved: frames up to here have all the card times they will get |
| 32 | i64 | asked: written by the Lab; the card is timed while this is under 2 s old |
| 40 | u32 | the game's window: 0 none yet, 1 X11, 2 Wayland |
| 44 | u32, u32 | width and height of its picture |
| 52 | u32 | who tells when a frame is shown: 0 nobody, 4 or 8 the driver (its present stage), 256 the X server |
| 56 | u64 | X11: the window's id |
| 64 | Frame[16384] | frame n (counted from 0) is at n mod 16384 |
| 1572928 | Picture | a picture of the game (below) |
| 1572976 | Second | the game's memory and its engines' time (below) |

Picture, 48 bytes: `wanted u64` (the Lab counts it up for each picture it wants), `answered u64` (the layer: the number it has answered), `state u32` (1 it is in
`/dev/shm/LTL-picture-<pid>`, 2 this window's images cannot be copied), `width u32, height u32, format u32, colours u32` (Vulkan's numbers), `row u32` (bytes of one
line), `bytes u64`. The layer's own thread makes a buffer, the game's next present lets the card copy the frame into it before it goes to the screen, and the thread
fetches it: the game waits for nothing. (Asking the X server for a window's picture made nativ64 wait 60 to 180 ms.) For this a window's images are made with the
usage "copied from" where the window allows it.

Second, 64 bytes: `memoryAt i64, busyAt i64` (when each was last brought up to date; 0: never), `onCard i64, inRam i64` (bytes this program holds in the card's
memory and in the PC's memory for the card, once a second: VK_EXT_memory_budget, which tells only the program itself; the only way to it with NVIDIA's driver),
`busy i64[3]` (ns that its drawing, compute and copy engines worked for it since the first question: two queues of one kind at once count once), `missed u64`
(pieces of work that were not timed: a second in which it grew has no shares). Counted while `asked` is fresh. They fill `gpu_3d_pct`, `gpu_compute_pct`,
`gpu_copy_pct` and `game_shared_gpu_mb` in `<run>-telemetry.csv`, as Windows' counters do. Checked with the test game's own time stamps (tests/linux-game/queues.h).

Frame, 96 bytes: `start i64, end i64` (the present call), `waited i64, gpu_first i64, gpu_last i64, gpu_busy i64, shown i64`, `submits u32`,
`flags u32` (1 card times are there, 2 their begin and end are in this clock, 4 shown is there, 8 it was never shown; `flags >> 4 & 7` how the game handed it over: 1 immediate, 2 mailbox, 3 fifo, 4 fifo relaxed, 5 fifo latest ready; `flags >> 7 & 7` how the X server showed the picture before: 1 copied, 2 flipped, 4 copied though a flip was possible; 0 not told; 1024 the game tells which pictures are its own, 2048 this one is), `result i32, chain u32`, `begun i64, input i64` (when the game began the frame and read its input; 0: not told), `n u64`
(the frame's number plus 1, written last: another number there means the frame was written over).

# The Lab's card timer on Linux

`ltl-cardtimer.cpp` is a second Vulkan layer, the counterpart of `timer/cardtimer.cpp` on Windows. It is in every game the Lab starts (`TIMER=0`
leaves it out), nearer to the game than the frame timer, so that it never times the frame timer's own stamps. What it tells goes to
`/dev/shm/LTL-timer-<pid>`, laid out as `hook/SPEC.md` says under "Card timer readings", with the names the Windows card timer uses:

| Reading | How it is told here | On Windows |
|---|---|---|
| draws WxH, N targets and depth | a time stamp in the game's command buffer where what is drawn into changes (render passes and dynamic rendering); only while the Lab reads in detail, on one frame in four | the same, in D3D12 command lists, on one frame in eight |
| compute, copies, ray tracing | the same stamps where the kind of work changes; compute is named after the draws it follows | the same |
| shaders built, memory made, waits, submit, present, stutters | counted and timed at the Vulkan calls | at the D3D12 and DXGI calls |
| video memory by kind | what is bound to the game's memory: textures, render targets, ray tracing structures, buffers | committed and placed resources |
| upscaler files loaded | the program's own list of libraries (`libnvidia-ngx-*`, `libsl.*`, FidelityFX, XeSS) | loaded DLLs |

Not told apart here: "driver programs (upscaler)" are seen only when the upscaler starts them through NVIDIA's own call (vkCmdCuLaunchKernelNVX, as
DLSS does); others are compute. Command buffers made of other command buffers are timed as a whole.

**When the card is lost** (`<run>-gpu-crash.txt`): every command buffer writes on the card itself which step it began and which it finished
(VK_AMD_buffer_marker, which NVIDIA's and Mesa's drivers have), into memory that outlives the card; the driver is asked what failed and at which
address (VK_EXT_device_fault). `DRED=0` leaves both out. `GPUCRASHTEST=<seconds>` tells the game that its card is lost, without harming anything;
`TESTGAME_FAULT_S` in the test game (`tests/linux-game/passes.h`) is a real one: its compute work writes to memory that does not exist.

It asks for no newer C library than 2.34 and carries its own C++ library; only the call the Vulkan loader needs is seen from outside.
