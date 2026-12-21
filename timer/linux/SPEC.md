# The Lab's frame timer on Linux

`ltl-timer.c` is a small Vulkan layer. The Lab puts it into every game it starts (`VK_ADD_LAYER_PATH`, `VK_INSTANCE_LAYERS`), so nobody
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

NA in the last four: the frame never reached the screen. Empty: not told. The columns are there only where somebody tells:
- **Wayland**: the graphics driver, from the desktop (VK_EXT_present_timing with VK_KHR_present_id2; NVIDIA 620 and Mesa have them).
- **X11**: the X server announces every picture it puts on (its Present extension; the layer listens on a line of its own). It says when the
  desktop took the picture at a refresh, not when its light left the screen: so the first column is `MsUntilTaken`, and there is no
  DisplayLatency. Of two pictures taken at the same refresh only the later was seen. Where the server passes pictures straight on (a flip,
  as on Max's AMD card under COSMIC) it gives the refresh before, which says nothing: the first 8 announcements are checked, and the columns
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

Frame, 96 bytes: `start i64, end i64` (the present call), `waited i64, gpu_first i64, gpu_last i64, gpu_busy i64, shown i64`, `submits u32`,
`flags u32` (1 card times are there, 2 their begin and end are in this clock, 4 shown is there, 8 it was never shown; `flags >> 4 & 7` how the game handed it over: 1 immediate, 2 mailbox, 3 fifo, 4 fifo relaxed, 5 fifo latest ready; `flags >> 7 & 7` how the X server showed the picture before: 1 copied, 2 flipped, 4 copied though a flip was possible; 0 not told), `result i32, chain u32`, `reserved u64[2]`, `n u64`
(the frame's number plus 1, written last: another number there means the frame was written over).
