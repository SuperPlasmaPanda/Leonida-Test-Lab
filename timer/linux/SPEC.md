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
| 56 | u64 | X11: the window's id |
| 64 | Frame[16384] | frame n (counted from 0) is at n mod 16384 |

Frame, 96 bytes: `start i64, end i64` (the present call), `waited i64, gpu_first i64, gpu_last i64, gpu_busy i64, shown i64`, `submits u32`,
`flags u32` (1 card times are there, 2 their begin and end are in this clock, 4 shown is there), `result i32, chain u32`, `reserved u64[2]`, `n u64`
(the frame's number plus 1, written last: another number there means the frame was written over).
