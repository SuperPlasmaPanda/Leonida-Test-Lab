// The Lab's frame timer on Linux: a Vulkan layer (see SPEC.md). It notes when each frame is handed over, and while the
// Lab asks for it, puts a time stamp of the card before and after each piece of work the game submits.
// Nothing is drawn, nothing is written to disk. When the Lab does not ask, a submit costs one load and one compare.
#define _GNU_SOURCE
#include <dlfcn.h>
#include <fcntl.h>
#include <pthread.h>
#include <signal.h>
#include <stdatomic.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <time.h>
#include <unistd.h>
#include <vulkan/vulkan.h>
#include <vulkan/vk_layer.h>

#define EXPORT __attribute__((visibility("default")))
#define NAME "VK_LAYER_LTL_timer"
#define SAY(...) do { fprintf(stderr, "ltl-timer: " __VA_ARGS__); fputc('\n', stderr); } while (0)

static int64_t now(void) { struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return t.tv_sec * 1000000000ll + t.tv_nsec; }

// ---- the block the Lab reads ----
enum { FRAMES = 16384, HAS_CARD = 1, SAME_CLOCK = 2, HAS_SHOWN = 4, NEVER_SHOWN = 8, GAME_TELLS = 1024, NEW_FRAME = 2048 };
typedef struct { int64_t start, end, waited, gpu_first, gpu_last, gpu_busy, shown; uint32_t submits; _Atomic uint32_t flags; int32_t result; uint32_t chain; int64_t begun, input; _Atomic uint64_t n; } Frame;   // (begun, input: when the game began this frame and read its input for it, if it says so)
// A picture of the game: the Lab counts wanted up, the layer answers with the same number in answered. state: 1 there, 2 this window's pictures cannot be copied.
typedef struct { _Atomic uint64_t wanted, answered; uint32_t state, width, height, format, colours, row; uint64_t bytes; } Picture;
// What only a program itself is told, or can add up: counted on while the Lab asks for card times. memoryAt: when the two were read (0: never).
enum { DRAWING, COMPUTE, COPYING, KINDS };
typedef struct { _Atomic int64_t memoryAt, busyAt, onCard, inRam, busy[KINDS]; _Atomic uint64_t missed; } Second;
typedef struct { char magic[8]; uint32_t version, pid; _Atomic uint64_t written, resolved; _Atomic int64_t asked; uint32_t surface, width, height, shows; uint64_t window; Frame frame[FRAMES]; Picture picture; Second second; } Block;
_Static_assert(sizeof(Frame) == 96 && offsetof(Block, frame) == 64 && sizeof(Picture) == 48 && sizeof(Second) == 64, "SPEC.md");
static Block *block; static char blockName[64], pictureName[64];
static pthread_once_t blockOnce = PTHREAD_ONCE_INIT;
static void block_make(void)
{
    snprintf(blockName, sizeof blockName, "/LTL-frames-%d", getpid());
    snprintf(pictureName, sizeof pictureName, "/LTL-picture-%d", getpid());
    int f = shm_open(blockName, O_CREAT | O_RDWR | O_TRUNC, 0600); if (f < 0 || ftruncate(f, sizeof(Block))) { SAY("no shared memory: %m"); if (f >= 0) close(f); return; }
    Block *b = mmap(0, sizeof(Block), PROT_READ | PROT_WRITE, MAP_SHARED, f, 0); close(f); if (b == MAP_FAILED) { SAY("no shared memory: %m"); return; }
    b->version = 1; b->pid = getpid(); atomic_thread_fence(memory_order_release); memcpy(b->magic, "LTLFRAM1", 8); block = b;
}
__attribute__((destructor)) static void block_remove(void)   // (not by a copy the game made of itself, fork: the block is the game's)
{
    if (block && (int)block->pid == getpid()) { shm_unlink(blockName); shm_unlink(pictureName); }
}
static bool asked(void) { return block && now() - atomic_load_explicit(&block->asked, memory_order_relaxed) < 2000000000ll; }

// ---- instances and devices ----
// The calls that make a window's surface, declared here so that no window system's headers are needed: (instance, info, ...).
// Their infos are alike: sType, pNext, flags, then the connection and the window.
typedef struct { VkStructureType sType; const void *pNext; VkFlags flags; void *connection; union { uint64_t xlib; uint32_t xcb; void *wayland; } window; } SurfaceInfo;
typedef VkResult (VKAPI_PTR *PFN_surface)(VkInstance, const SurfaceInfo *, const VkAllocationCallbacks *, VkSurfaceKHR *);
enum { ON_X11 = 1, ON_WAYLAND = 2 };
typedef struct { void *key; VkInstance it; PFN_vkGetInstanceProcAddr next; PFN_vkDestroyInstance destroy; PFN_surface xlib, xcb, wayland; PFN_vkGetPhysicalDeviceSurfaceCapabilities2KHR surfaceIs; PFN_vkGetPhysicalDeviceSurfaceCapabilitiesKHR surfaceCan; PFN_vkGetPhysicalDeviceMemoryProperties memoryOf; PFN_vkGetPhysicalDeviceMemoryProperties2 memoryNow; } Instance;
enum { SLOTS = 2048, WAITING = 1024, SPANS = 512 };
typedef struct { int64_t from, to; } Span;
// Stamps on one queue family: a slot is a pair of stamps with the two little command buffers that write them. A slot is FREE, ASKED (from taken on),
// READ, or LOST: its stamps did not come within LOST_AFTER, so its frame goes on without card times. The card may still write them, so a lost slot
// is passed over until they are there after all.
enum { FREE, ASKED, READ, LOST }; static const int64_t LOST_AFTER = 2000000000ll;
typedef struct { uint32_t family; _Atomic bool wanted, ready; bool bad; VkQueryPool pool; VkCommandPool commands; VkCommandBuffer before[SLOTS], after[SLOTS]; uint64_t frame[SLOTS]; int64_t taken[SLOTS]; _Atomic uint8_t used[SLOTS]; uint64_t head; _Atomic uint64_t tail; uint64_t mask; int kind; int64_t until; } Family;   // (kind, until: what its engine does, and up to when its work is added up)
// The pictures of one window (a swapchain) and when the desktop showed them. An id is a present's number in this swapchain, from 1.
typedef struct { _Atomic uint64_t id; uint64_t frame; } Asked;
enum { CHAINS = 8, SHOWN = 1024, SHOWN_ROOM = SHOWN - 64, SHOWN_WAIT = 250000000 };
// The X server's word for it (its Present extension): every shown picture is announced to who asks. xcb is opened only for a game that draws under X11.
typedef struct { uint8_t type, extension; uint16_t sequence; uint32_t length; uint16_t event; uint8_t kind, mode; uint32_t id, window, serial; uint64_t ust; uint32_t whole; uint64_t msc; } __attribute__((packed)) Announced;
typedef struct { unsigned sequence; } Cookie;
static struct { bool tried, there; void *(*connect)(const char *, int *); void (*disconnect)(void *); int (*error)(void *); uint32_t (*id)(void *); int (*flush)(void *); void *(*poll)(void *); Cookie (*select)(void *, uint32_t, uint32_t, uint32_t); void *(*check)(void *, Cookie); } xcb;
typedef struct { void *line; uint32_t window, id, base, last; bool listening, based; int good, bad; int64_t from[SHOWN]; uint64_t heldId; int64_t heldAt, heardAt; _Atomic uint32_t way; } Listener;   // (way: how the server showed the newest picture: 0 not told, 1 copied, 2 flipped, 4 copied though it could have been flipped)
enum { X_COMPLETE = 2, X_SKIPPED = 2, TOLD_BY_X = 0x100, X_PROOF = 8 };
enum { IMAGES = 16 };
typedef struct { VkSwapchainKHR it; Listener x; VkPresentStageFlagsEXT stage; VkTimeDomainKHR domain; uint64_t domainId; double offset; int64_t alignedAt; bool ready, refused; VkPresentModeKHR mode; VkImage image[IMAGES]; uint32_t images, width, height; VkFormat format; VkColorSpaceKHR colours; _Atomic uint64_t ids; _Atomic int out; Asked asked[SHOWN]; } Chain;
// What a game with NVIDIA Reflex tells the driver of each frame of its own (vkSetLatencyMarkerNV), by the frame's number.
enum { MARKS = 256 };
typedef struct { _Atomic uint64_t id; _Atomic int64_t begun, input; } Mark;
// A frame whose card times, and the moment it was shown, are still coming in (shown: 0 not known yet, -1 never).
typedef struct { _Atomic int open; _Atomic int64_t shown; bool showing, lateIsNever; int64_t handedAt; _Atomic bool handed, incomplete; uint64_t number; uint32_t count; _Atomic uint32_t submits; Span span[SPANS]; } Pending;
// The picture being taken. The layer's own thread gets everything ready (ARMED), the game's next present only records and submits the copy
// (TAKEN), and the thread fetches it when the card is done: the game waits for none of it.
enum { P_IDLE, P_ARMED, P_TAKEN };
typedef struct { _Atomic int state; uint64_t number; int64_t takenAt; VkSwapchainKHR chain; uint32_t family, width, height, row; VkFormat format; VkColorSpaceKHR colours; VkBuffer buffer; VkDeviceMemory memory; VkDeviceSize room; void *at; VkCommandPool pool; VkCommandBuffer commands; VkSemaphore handOn; VkFence done; } Shot;
typedef struct
{
    void *key; VkDevice it; VkPhysicalDevice card; PFN_vkGetDeviceProcAddr next; PFN_vkSetDeviceLoaderData setLoader; double period; bool stamps, calibrated;
    PFN_vkDestroyDevice destroy; PFN_vkGetDeviceQueue getQueue; PFN_vkGetDeviceQueue2 getQueue2; PFN_vkQueueSubmit submit; PFN_vkQueueSubmit2 submit2; PFN_vkQueuePresentKHR present; PFN_vkCreateSwapchainKHR swapchain;
    PFN_vkAcquireNextImageKHR acquire; PFN_vkAcquireNextImage2KHR acquire2; PFN_vkWaitForFences waitFences; PFN_vkWaitSemaphores waitSemaphores;
    PFN_vkCreateQueryPool createPool; PFN_vkDestroyQueryPool destroyPool; PFN_vkGetQueryPoolResults results; PFN_vkResetQueryPool reset; PFN_vkCreateCommandPool createCommands; PFN_vkDestroyCommandPool destroyCommands;
    PFN_vkAllocateCommandBuffers allocate; PFN_vkBeginCommandBuffer begin; PFN_vkEndCommandBuffer end; PFN_vkCmdWriteTimestamp stamp; PFN_vkGetCalibratedTimestampsKHR calibrate; VkTimeDomainKHR clock;
    PFN_vkDestroySwapchainKHR destroySwapchain; PFN_vkSetSwapchainPresentTimingQueueSizeEXT timingRoom; PFN_vkGetSwapchainTimeDomainPropertiesEXT timingClocks; PFN_vkGetPastPresentationTimingEXT timings; bool shows; Instance *instance; Chain *chain[CHAINS]; pthread_mutex_t chains;
    PFN_vkSetLatencyMarkerNV marker; Mark marks[MARKS]; _Atomic uint64_t newest, handing; uint64_t lastGame; int64_t lastGameAt;   // (newest: the game's frame begun last; handing: the one it said it hands over now, plus 1)
    PFN_vkGetSwapchainImagesKHR images; PFN_vkCreateBuffer createBuffer; PFN_vkDestroyBuffer destroyBuffer; PFN_vkGetBufferMemoryRequirements bufferNeeds; PFN_vkAllocateMemory allocateMemory; PFN_vkFreeMemory freeMemory; PFN_vkBindBufferMemory bind; PFN_vkMapMemory map;
    PFN_vkCreateSemaphore createSemaphore; PFN_vkDestroySemaphore destroySemaphore; PFN_vkCreateFence createFence; PFN_vkDestroyFence destroyFence; PFN_vkGetFenceStatus fenceIs; PFN_vkCmdPipelineBarrier barrier; PFN_vkCmdCopyImageToBuffer copy; Shot shot; _Atomic uint32_t presents; _Atomic uint64_t presented;   // (presents: the queue family that hands frames over, plus 1; presented: the swapchain it does that with)
    bool budget; int64_t memoryAt; uint32_t families; uint32_t validBits[16]; Family *family[16]; pthread_mutex_t lock;
    _Atomic uint64_t frame, finished; Pending *pending; pthread_t reader; _Atomic bool stop; bool reading; double offset; int64_t alignedAt;   // (offset: this PC's clock minus the card's, ns)
} Device;
typedef struct { VkQueue it; Device *device; uint32_t family; } Queue;
static Instance instances[16]; static Device *devices[16]; static Queue queues[256]; static _Atomic int queueCount; static pthread_mutex_t tables = PTHREAD_MUTEX_INITIALIZER;
static _Thread_local int64_t waited;

static void *key_of(const void *handle) { return *(void *const *)handle; }
static Instance *instance_of(const void *h) { for (int i = 0; i < 16; i++) if (instances[i].key == key_of(h)) return &instances[i]; return 0; }
static Device *device_of(const void *h) { for (int i = 0; i < 16; i++) if (devices[i] && devices[i]->key == key_of(h)) return devices[i]; return 0; }
static Queue *queue_of(VkQueue q) { int n = atomic_load(&queueCount); for (int i = 0; i < n; i++) if (queues[i].it == q) return &queues[i]; return 0; }

// ---- stamps ----
// Made by the layer's own thread as soon as the game takes a queue of the family: thousands of command buffers, too much for one of the game's submits.
static void family_make(Device *d, Family *f)
{
    uint32_t bits = d->validBits[f->family]; if (!bits) { f->bad = true; return; } f->mask = bits >= 64 ? UINT64_MAX : (1ull << bits) - 1;
    VkCommandBuffer all[SLOTS * 2];
    if (d->createPool(d->it, &(VkQueryPoolCreateInfo){ VK_STRUCTURE_TYPE_QUERY_POOL_CREATE_INFO, .queryType = VK_QUERY_TYPE_TIMESTAMP, .queryCount = SLOTS * 2 }, 0, &f->pool)
        || d->createCommands(d->it, &(VkCommandPoolCreateInfo){ VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, .queueFamilyIndex = f->family }, 0, &f->commands)
        || d->allocate(d->it, &(VkCommandBufferAllocateInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, .commandPool = f->commands, .commandBufferCount = SLOTS * 2 }, all)) { SAY("no time stamps on queue family %u", f->family); f->bad = true; return; }
    d->reset(d->it, f->pool, 0, SLOTS * 2);
    for (int i = 0; i < SLOTS * 2; i++)
    {
        d->setLoader(d->it, all[i]);
        // (both stamps are taken when all earlier work of the queue is through: a submit that overlaps the one before is then not counted twice)
        d->begin(all[i], &(VkCommandBufferBeginInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO, .flags = VK_COMMAND_BUFFER_USAGE_SIMULTANEOUS_USE_BIT });
        d->stamp(all[i], VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, f->pool, i); d->end(all[i]); (i & 1 ? f->after : f->before)[i / 2] = all[i];
    }
}
// A pair of stamps for one batch of work; -1: this one is not timed (its frame then has no card times).
static int slot_take(Device *d, uint32_t family, uint64_t frame)
{
    Pending *p = &d->pending[frame % WAITING]; int got = -1;
    Family *f = d->family[family]; if (!atomic_load(&f->ready)) { atomic_store(&p->incomplete, true); atomic_fetch_add(&block->second.missed, 1); return -1; }
    pthread_mutex_lock(&d->lock);
    while (!f->bad && f->head - atomic_load(&f->tail) < SLOTS && atomic_load(&f->used[f->head % SLOTS]) == LOST) f->head++;
    if (!f->bad && f->head - atomic_load(&f->tail) < SLOTS) { got = f->head % SLOTS; f->frame[got] = frame; f->taken[got] = now(); atomic_fetch_add(&p->open, 1); atomic_store(&f->used[got], ASKED); f->head++; }
    pthread_mutex_unlock(&d->lock);
    if (got < 0) { atomic_fetch_add(&block->second.missed, 1); if (!f->bad) atomic_store(&p->incomplete, true); } return got;
}
static bool timing(Device *d) { return d->stamps && asked() && atomic_load(&d->frame) - atomic_load(&d->finished) < WAITING - 8; }

static void align(Device *d)
{
    if (!d->calibrate) return;
    VkCalibratedTimestampInfoKHR what[2] = { { VK_STRUCTURE_TYPE_CALIBRATED_TIMESTAMP_INFO_KHR, 0, VK_TIME_DOMAIN_DEVICE_KHR }, { VK_STRUCTURE_TYPE_CALIBRATED_TIMESTAMP_INFO_KHR, 0, d->clock } };
    uint64_t t[2], off; if (d->calibrate(d->it, 2, what, t, &off)) return; d->offset = (double)(int64_t)t[1] - (double)t[0] * d->period; d->calibrated = true; d->alignedAt = now();
}
// ---- when a frame was shown (VK_EXT_present_timing) ----
static Chain *chain_of(Device *d, VkSwapchainKHR c) { for (int i = 0; i < CHAINS; i++) if (d->chain[i] && d->chain[i]->it == c) return d->chain[i]; return 0; }
// The times come in a clock the desktop chose: lined up with this PC's (CLOCK_MONOTONIC) twice a second, as the card's is.
static bool chain_align(Device *d, Chain *c)
{
    if (c->domain == d->clock) { c->offset = 0; c->alignedAt = INT64_MAX / 2; return true; } if (!d->calibrate) return false;
    VkSwapchainCalibratedTimestampInfoEXT which = { VK_STRUCTURE_TYPE_SWAPCHAIN_CALIBRATED_TIMESTAMP_INFO_EXT, 0, c->it, c->domain == VK_TIME_DOMAIN_PRESENT_STAGE_LOCAL_EXT ? c->stage : 0, c->domainId };
    bool own = c->domain == VK_TIME_DOMAIN_PRESENT_STAGE_LOCAL_EXT || c->domain == VK_TIME_DOMAIN_SWAPCHAIN_LOCAL_EXT;
    VkCalibratedTimestampInfoKHR what[2] = { { VK_STRUCTURE_TYPE_CALIBRATED_TIMESTAMP_INFO_KHR, own ? &which : 0, c->domain }, { VK_STRUCTURE_TYPE_CALIBRATED_TIMESTAMP_INFO_KHR, 0, d->clock } };
    uint64_t t[2], off; if (d->calibrate(d->it, 2, what, t, &off)) return false; c->offset = (double)(int64_t)(t[1] - t[0]); c->alignedAt = now(); return true;
}
static void told(Device *d, Chain *c, uint64_t id, int64_t at)   // (at: -1 never shown)
{
    Asked *a = &c->asked[id % SHOWN]; if (atomic_load(&a->id) != id) return; if (atomic_load(&d->finished) <= a->frame) atomic_store(&d->pending[a->frame % WAITING].shown, at); atomic_store(&a->id, 0);
}
static void chain_free(Chain *c) { if (c->x.line) xcb.disconnect(c->x.line); free(c); }
static bool xcb_open(void)
{
    if (xcb.tried) return xcb.there; xcb.tried = true; void *a = dlopen("libxcb.so.1", RTLD_NOW | RTLD_LOCAL), *b = dlopen("libxcb-present.so.0", RTLD_NOW | RTLD_LOCAL); if (!a || !b) return false;
    return xcb.there = (xcb.connect = dlsym(a, "xcb_connect")) && (xcb.disconnect = dlsym(a, "xcb_disconnect")) && (xcb.error = dlsym(a, "xcb_connection_has_error")) && (xcb.id = dlsym(a, "xcb_generate_id")) && (xcb.flush = dlsym(a, "xcb_flush"))
        && (xcb.poll = dlsym(a, "xcb_poll_for_event")) && (xcb.check = dlsym(a, "xcb_request_check")) && (xcb.select = dlsym(b, "xcb_present_select_input_checked"));
}
static bool listen_x(Chain *c, bool on) { void *e = xcb.check(c->x.line, xcb.select(c->x.line, c->x.id, c->x.window, on ? X_COMPLETE : 0)); free(e); c->x.listening = on && !e; return !e; }
// Heard from the window's first picture on: the announcements are numbered by the driver, and the first one tells where its numbers begin.
static bool listener_make(Chain *c, uint32_t window)
{
    if (!window || !xcb_open()) return false; void *line = xcb.connect(0, 0); if (xcb.error(line)) { xcb.disconnect(line); return false; }
    c->x.line = line; c->x.window = window; c->x.id = xcb.id(line); if (listen_x(c, true)) return true; xcb.disconnect(line); c->x.line = 0; return false;
}
static void listener_read(Device *d, Chain *c)
{
    Listener *x = &c->x; bool want = asked() && !c->refused; if (want && !x->listening && !listen_x(c, true)) return;
    for (Announced *v; (v = xcb.poll(x->line)); free(v))
    {
        uint64_t ids = atomic_load(&c->ids); if ((v->type & 127) != 35 || v->event != 1 || v->kind != 0 || !ids) continue;
        if (!x->based) { x->based = true; x->base = v->serial - 1; } else if (v->serial == x->last) { SAY("when frames are shown is not told: this driver does not number its pictures"); c->refused = true; if (block) block->shows = 0; }
        x->last = v->serial; uint32_t id = v->serial - x->base; if (id > ids) { x->base += id - (uint32_t)ids; id = (uint32_t)ids; }   // (an announcement of the window's pictures before this swapchain was the first one heard)
        if (v->mode != X_SKIPPED) atomic_store(&x->way, v->mode + 1u);
        int64_t at = v->mode == X_SKIPPED ? -1 : (int64_t)v->ust * 1000;
        // Where the server passes pictures straight on (a flip), it gives the refresh before this picture was handed over: that is not when it was shown.
        if (at > 0 && at < x->from[id % SHOWN])
        {
            if (++x->bad == X_PROOF) { SAY("when frames are shown is not told: the X server passes them on without waiting for the screen"); c->refused = true; if (block) block->shows = 0; } continue;
        }
        if (at > 0) { x->good++; x->bad = 0; }
        // Two pictures taken at the same refresh: only the later one was seen.
        if (x->heldId) told(d, c, x->heldId, at == x->heldAt ? -1 : x->heldAt); x->heldId = 0; if (at < 0) told(d, c, id, -1); else { x->heldId = id; x->heldAt = at; x->heardAt = now(); }
    }
    if (x->heldId && now() - x->heardAt > 100000000) { told(d, c, x->heldId, x->heldAt); x->heldId = 0; }
    if ((c->refused || (!want && x->good >= X_PROOF)) && x->listening && !x->heldId) listen_x(c, false);
}
// Asked at the first present that is timed: the clock is known to some drivers only once the window is there.
static bool chain_ready(Device *d, Chain *c)
{
    if (c->refused) return false; if (c->ready) return true; if (c->x.line) { if (c->x.good < X_PROOF) return false; if (block) block->shows = TOLD_BY_X; return c->ready = true; }
    VkTimeDomainKHR domain[16]; uint64_t id[16]; VkSwapchainTimeDomainPropertiesEXT all = { VK_STRUCTURE_TYPE_SWAPCHAIN_TIME_DOMAIN_PROPERTIES_EXT, 0, 16, domain, id }; VkResult r = d->timingClocks(d->it, c->it, &all, 0);
    if (r < 0 || !all.timeDomainCount) return false; uint32_t best = 0; for (uint32_t i = 0; i < all.timeDomainCount; i++) if (domain[i] == d->clock) best = i;
    c->domain = domain[best]; c->domainId = id[best]; if (!chain_align(d, c)) { SAY("when frames are shown is not told: its clock (%d) cannot be lined up", c->domain); c->refused = true; return false; }
    if (block) block->shows = c->stage; return c->ready = true;
}
static void chain_read(Device *d, Chain *c)
{
    enum { MANY = 64 }; VkPastPresentationTimingEXT got[MANY]; VkPresentStageTimeEXT stage[MANY][4]; if (now() - c->alignedAt > 500000000ll) chain_align(d, c);
    for (;;)
    {
        for (int i = 0; i < MANY; i++) got[i] = (VkPastPresentationTimingEXT){ VK_STRUCTURE_TYPE_PAST_PRESENTATION_TIMING_EXT, .presentStageCount = 4, .pPresentStages = stage[i] };
        VkPastPresentationTimingPropertiesEXT all = { VK_STRUCTURE_TYPE_PAST_PRESENTATION_TIMING_PROPERTIES_EXT, .presentationTimingCount = MANY, .pPresentationTimings = got };
        VkResult r = d->timings(d->it, &(VkPastPresentationTimingInfoEXT){ VK_STRUCTURE_TYPE_PAST_PRESENTATION_TIMING_INFO_EXT, 0, VK_PAST_PRESENTATION_TIMING_ALLOW_OUT_OF_ORDER_RESULTS_BIT_EXT, c->it }, &all); if (r < 0) return;
        for (uint32_t i = 0; i < all.presentationTimingCount; i++)
        {
            Asked *a = &c->asked[got[i].presentId % SHOWN]; atomic_fetch_sub(&c->out, 1); if (atomic_load(&a->id) != got[i].presentId) continue;
            uint64_t t = 0; for (uint32_t s = 0; s < got[i].presentStageCount && s < 4; s++) if (stage[i][s].stage == c->stage) t = stage[i][s].time;
            if (t && got[i].timeDomainId != c->domainId) { c->ready = false; t = 0; }   // (the window went to a screen with another clock)
            told(d, c, got[i].presentId, t ? (int64_t)t + (int64_t)c->offset : -1);
        }
        if (r != VK_INCOMPLETE || !all.presentationTimingCount) return;
    }
}
static int by_start(const void *a, const void *b) { int64_t x = ((const Span *)a)->from, y = ((const Span *)b)->from; return x < y ? -1 : x > y; }
static void frame_finish(Device *d, Pending *p)
{
    Frame *r = &block->frame[p->number % FRAMES];
    if (!atomic_load(&p->incomplete) && p->count > 0 && atomic_load(&r->n) == p->number + 1)
    {
        qsort(p->span, p->count, sizeof(Span), by_start); int64_t busy = 0, from = p->span[0].from, to = p->span[0].to;
        for (uint32_t i = 1; i < p->count; i++) { Span s = p->span[i]; if (s.from > to) { busy += to - from; from = s.from; to = s.to; } else if (s.to > to) to = s.to; }
        r->gpu_first = p->span[0].from; r->gpu_last = to; r->gpu_busy = busy + to - from; r->submits = atomic_load(&p->submits); atomic_fetch_or(&r->flags, HAS_CARD | (d->calibrated ? SAME_CLOCK : 0));
    }
    int64_t shown = atomic_load(&p->shown); if (p->showing && atomic_load(&r->n) == p->number + 1) { if (shown > 0) { r->shown = shown; atomic_fetch_or(&r->flags, HAS_SHOWN); } else if (shown < 0 || p->lateIsNever) atomic_fetch_or(&r->flags, NEVER_SHOWN); }
    atomic_store(&p->shown, 0); p->showing = false;
    atomic_store(&block->resolved, p->number + 1); p->count = 0; atomic_store(&p->incomplete, false); atomic_store(&p->submits, 0); atomic_store(&p->handed, false);
}
// ---- a picture of the game ----
static uint32_t pixel_bytes(VkFormat f)
{
    switch (f)
    {
        case VK_FORMAT_B8G8R8A8_UNORM: case VK_FORMAT_B8G8R8A8_SRGB: case VK_FORMAT_R8G8B8A8_UNORM: case VK_FORMAT_R8G8B8A8_SRGB: case VK_FORMAT_A2B10G10R10_UNORM_PACK32: case VK_FORMAT_A2R10G10B10_UNORM_PACK32: return 4;
        default: return 0;
    }
}
static void shot_free(Device *d)
{
    Shot *s = &d->shot; if (s->pool) d->destroyCommands(d->it, s->pool, 0); if (s->buffer) d->destroyBuffer(d->it, s->buffer, 0); if (s->memory) d->freeMemory(d->it, s->memory, 0);
    if (s->handOn) d->destroySemaphore(d->it, s->handOn, 0); if (s->done) d->destroyFence(d->it, s->done, 0); *s = (Shot){ .number = s->number };
}
static void shot_answer(Device *d, uint32_t state)
{
    Shot *s = &d->shot; Picture *p = &block->picture; p->state = state; p->width = s->width; p->height = s->height; p->format = s->format; p->colours = s->colours; p->row = s->row; p->bytes = (uint64_t)s->row * s->height;
    atomic_store(&p->answered, s->number); atomic_store(&s->state, P_IDLE);
}
static bool shot_arm(Device *d, Chain *c, uint32_t family)
{
    Shot *s = &d->shot; uint32_t bytes = pixel_bytes(c->format); if (!c->images || !bytes || !d->copy || !d->map || !d->instance->memoryOf) return false;
    s->chain = c->it; s->family = family; s->width = c->width; s->height = c->height; s->row = c->width * bytes; s->format = c->format; s->colours = c->colours; s->room = (VkDeviceSize)s->row * s->height;
    if (d->createBuffer(d->it, &(VkBufferCreateInfo){ VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, .size = s->room, .usage = VK_BUFFER_USAGE_TRANSFER_DST_BIT }, 0, &s->buffer)) return false;
    VkMemoryRequirements need; d->bufferNeeds(d->it, s->buffer, &need); VkPhysicalDeviceMemoryProperties has; d->instance->memoryOf(d->card, &has); int best = -1, score = -1;
    for (uint32_t i = 0; i < has.memoryTypeCount; i++)
    {
        VkMemoryPropertyFlags f = has.memoryTypes[i].propertyFlags; if (!(need.memoryTypeBits >> i & 1) || !(f & VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT) || !(f & VK_MEMORY_PROPERTY_HOST_COHERENT_BIT)) continue;
        int now = (f & VK_MEMORY_PROPERTY_HOST_CACHED_BIT ? 2 : 0) + (f & VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT ? 0 : 1); if (now > score) { score = now; best = i; }   // (the PC's own memory, quick to read)
    }
    return best >= 0 && !d->allocateMemory(d->it, &(VkMemoryAllocateInfo){ VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, 0, need.size, best }, 0, &s->memory) && !d->bind(d->it, s->buffer, s->memory, 0) && !d->map(d->it, s->memory, 0, VK_WHOLE_SIZE, 0, &s->at)
        && !d->createCommands(d->it, &(VkCommandPoolCreateInfo){ VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, .queueFamilyIndex = family }, 0, &s->pool) && !d->allocate(d->it, &(VkCommandBufferAllocateInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, .commandPool = s->pool, .commandBufferCount = 1 }, &s->commands)
        && !d->setLoader(d->it, s->commands) && !d->createSemaphore(d->it, &(VkSemaphoreCreateInfo){ VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO }, 0, &s->handOn) && !d->createFence(d->it, &(VkFenceCreateInfo){ VK_STRUCTURE_TYPE_FENCE_CREATE_INFO }, 0, &s->done);
}
// One step of it, on the layer's own thread.
static void shot_step(Device *d)
{
    Shot *s = &d->shot; int state = atomic_load(&s->state); uint64_t wanted = atomic_load(&block->picture.wanted);
    if (state == P_TAKEN)
    {
        VkResult r = d->fenceIs(d->it, s->done); if (r == VK_NOT_READY) return; if (r) { shot_answer(d, 2); return; }
        int f = shm_open(pictureName, O_CREAT | O_RDWR, 0600); bool ok = f >= 0 && !ftruncate(f, s->room); void *to = ok ? mmap(0, s->room, PROT_READ | PROT_WRITE, MAP_SHARED, f, 0) : MAP_FAILED; if (f >= 0) close(f);
        if (to != MAP_FAILED) { memcpy(to, s->at, s->room); munmap(to, s->room); } shot_answer(d, to != MAP_FAILED ? 1 : 2); return;
    }
    uint32_t family = atomic_load(&d->presents); if (state != P_IDLE || wanted == s->number || !family || now() - s->takenAt < 200000000) return;
    // (what the last picture used goes now, long after the desktop was done with its semaphore)
    shot_free(d); s->number = wanted; bool armed = false;
    pthread_mutex_lock(&d->chains); for (int i = 0; i < CHAINS && !armed; i++) if (d->chain[i] && (uint64_t)d->chain[i]->it == atomic_load(&d->presented)) armed = shot_arm(d, d->chain[i], family - 1); pthread_mutex_unlock(&d->chains);
    if (armed) atomic_store(&s->state, P_ARMED); else { shot_free(d); shot_answer(d, 2); }
}
// In the game's present: the copy goes between the frame's work and its way to the screen. True: the present waits for handOn instead of the game's semaphores.
static bool shot_take(Device *d, VkQueue queue, uint32_t family, const VkPresentInfoKHR *info)
{
    Shot *s = &d->shot; if (atomic_load(&s->state) != P_ARMED) return false; Chain *c = info->swapchainCount == 1 ? chain_of(d, info->pSwapchains[0]) : 0;
    if (!c || c->it != s->chain || c->width != s->width || c->height != s->height || family != s->family || info->pImageIndices[0] >= c->images) { shot_answer(d, 2); return false; }
    VkImage image = c->image[info->pImageIndices[0]]; VkImageSubresourceRange whole = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 };
    VkImageMemoryBarrier to = { VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER, 0, VK_ACCESS_MEMORY_WRITE_BIT, VK_ACCESS_TRANSFER_READ_BIT, VK_IMAGE_LAYOUT_PRESENT_SRC_KHR, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, VK_QUEUE_FAMILY_IGNORED, VK_QUEUE_FAMILY_IGNORED, image, whole };
    VkImageMemoryBarrier back = { VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER, 0, VK_ACCESS_TRANSFER_READ_BIT, 0, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, VK_IMAGE_LAYOUT_PRESENT_SRC_KHR, VK_QUEUE_FAMILY_IGNORED, VK_QUEUE_FAMILY_IGNORED, image, whole };
    VkMemoryBarrier read = { VK_STRUCTURE_TYPE_MEMORY_BARRIER, 0, VK_ACCESS_TRANSFER_WRITE_BIT, VK_ACCESS_HOST_READ_BIT };
    d->begin(s->commands, &(VkCommandBufferBeginInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO, .flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT });
    d->barrier(s->commands, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT, 0, 0, 0, 0, 0, 1, &to);
    d->copy(s->commands, image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, s->buffer, 1, &(VkBufferImageCopy){ .imageSubresource = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1 }, .imageExtent = { s->width, s->height, 1 } });
    d->barrier(s->commands, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_HOST_BIT, 0, 1, &read, 0, 0, 0, 0);
    d->barrier(s->commands, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, 0, 0, 0, 0, 0, 1, &back); if (d->end(s->commands)) { shot_answer(d, 2); return false; }
    uint32_t n = info->waitSemaphoreCount; VkPipelineStageFlags at[n + 1]; for (uint32_t i = 0; i < n; i++) at[i] = VK_PIPELINE_STAGE_ALL_COMMANDS_BIT;
    VkSubmitInfo go = { VK_STRUCTURE_TYPE_SUBMIT_INFO, 0, n, info->pWaitSemaphores, at, 1, &s->commands, 1, &s->handOn }; if (d->submit(queue, 1, &go, s->done)) { shot_answer(d, 2); return false; }
    s->takenAt = now(); atomic_store(&s->state, P_TAKEN); return true;
}

// Reads the stamps as they come in, on a thread of its own, so that the game's threads never wait for them.
// The memory this program holds, once a second: on the card, and in the PC's memory for the card (VK_EXT_memory_budget: only the
// program itself is told; NVIDIA's driver tells it nowhere else).
static void memory_read(Device *d)
{
    if (!d->budget || !atomic_load(&d->presents) || now() - d->memoryAt < 1000000000ll) return; d->memoryAt = now();
    VkPhysicalDeviceMemoryBudgetPropertiesEXT use = { .sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MEMORY_BUDGET_PROPERTIES_EXT }; VkPhysicalDeviceMemoryProperties2 all = { .sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MEMORY_PROPERTIES_2, .pNext = &use };
    d->instance->memoryNow(d->card, &all); int64_t card = 0, ram = 0;
    for (uint32_t i = 0; i < all.memoryProperties.memoryHeapCount; i++) *(all.memoryProperties.memoryHeaps[i].flags & VK_MEMORY_HEAP_DEVICE_LOCAL_BIT ? &card : &ram) += use.heapUsage[i];
    atomic_store(&block->second.onCard, card); atomic_store(&block->second.inRam, ram); atomic_store(&block->second.memoryAt, now());
}
static void *reader(void *x)
{
    Device *d = x; pthread_setname_np(pthread_self(), "ltl-timer");
    while (!atomic_load(&d->stop))
    {
        bool idle = !asked() && atomic_load(&d->finished) == atomic_load(&d->frame); if (!idle && now() - d->alignedAt > 500000000ll) align(d);
        for (uint32_t i = 0; i < d->families; i++)
        {
            Family *f = d->family[i]; if (!atomic_load(&f->ready) && atomic_load(&f->wanted)) { family_make(d, f); atomic_store(&f->ready, true); } pthread_mutex_lock(&d->lock); uint64_t head = f->ready && !f->bad ? f->head : 0; pthread_mutex_unlock(&d->lock);
            for (uint64_t s = atomic_load(&f->tail); s < head; s++)
            {
                int k = s % SLOTS, was = atomic_load(&f->used[k]); if (was != ASKED && was != LOST) continue; uint64_t t[4]; Pending *p = &d->pending[f->frame[k] % WAITING];
                if (d->results(d->it, f->pool, k * 2, 2, sizeof t, t, 16, VK_QUERY_RESULT_64_BIT | VK_QUERY_RESULT_WITH_AVAILABILITY_BIT) < 0 || !t[1] || !t[3])
                {
                    if (was == ASKED && now() - f->taken[k] > LOST_AFTER) { atomic_fetch_add(&block->second.missed, 1); if (f->frame[k] >= atomic_load(&d->finished)) atomic_store(&p->incomplete, true); atomic_store(&f->used[k], LOST); atomic_fetch_sub(&p->open, 1); }
                    continue;
                }
                if (was == LOST) { d->reset(d->it, f->pool, k * 2, 2); atomic_store(&f->used[k], READ); continue; }
                double from = (double)(t[0] & f->mask) * d->period + d->offset, to = (double)(t[2] & f->mask) * d->period + d->offset;
                // (each engine's own time: work of two queues of one kind at once counts once, as one engine's does)
                if (to >= from) { int64_t a = (int64_t)from > f->until ? (int64_t)from : f->until; if ((int64_t)to > a) { atomic_fetch_add(&block->second.busy[f->kind], (int64_t)to - a); f->until = (int64_t)to; } } else atomic_fetch_add(&block->second.missed, 1);
                // (a thread that was held up between looking at the frame and taking its stamps: that frame is already told, and its place is a later one's)
                if (f->frame[k] < atomic_load(&d->finished)) ; else if (p->count < SPANS && to >= from) p->span[p->count++] = (Span){ (int64_t)from, (int64_t)to }; else atomic_store(&p->incomplete, true);
                d->reset(d->it, f->pool, k * 2, 2); atomic_store(&f->used[k], READ); atomic_fetch_sub(&p->open, 1);
            }
            uint64_t tail = atomic_load(&f->tail); for (int is; tail < head && ((is = atomic_load(&f->used[tail % SLOTS])) == READ || is == LOST); tail++) if (is == READ) atomic_store(&f->used[tail % SLOTS], FREE); atomic_store(&f->tail, tail);
        }
        pthread_mutex_lock(&d->chains); for (int i = 0; i < CHAINS; i++) { Chain *c = d->chain[i]; if (c && c->x.line) listener_read(d, c); else if (c && c->ready && atomic_load(&c->out) > 0) chain_read(d, c); } pthread_mutex_unlock(&d->chains);
        for (uint64_t k = atomic_load(&d->finished); k < atomic_load(&d->frame); k++) { Pending *p = &d->pending[k % WAITING]; if (!atomic_load(&p->handed) || atomic_load(&p->open) > 0) break;
            if (p->showing && !atomic_load(&p->shown) && now() - p->handedAt < SHOWN_WAIT) break;   // (a frame nobody showed, behind another window for one, may never be told)
            frame_finish(d, p); atomic_store(&d->finished, k + 1); }
        if (!idle) { atomic_store(&block->second.busyAt, now()); memory_read(d); }
        shot_step(d); usleep(idle && atomic_load(&d->shot.state) == P_IDLE ? 20000 : 1000);
    }
    return 0;
}

// ---- the calls a game makes ----
static bool leave_alone(const void *next)   // (a submit whose extra data counts its command buffers)
{
    for (const VkBaseInStructure *s = next; s; s = s->pNext) if (s->sType == VK_STRUCTURE_TYPE_DEVICE_GROUP_SUBMIT_INFO || s->sType == VK_STRUCTURE_TYPE_PROTECTED_SUBMIT_INFO) return true;
    return false;
}
static VKAPI_ATTR VkResult VKAPI_CALL submit(VkQueue queue, uint32_t count, const VkSubmitInfo *in, VkFence fence)
{
    Queue *q = queue_of(queue); Device *d = q ? q->device : device_of(queue); if (!q || !count || !timing(d)) return d->submit(queue, count, in, fence);
    size_t room = 0; for (uint32_t i = 0; i < count; i++) room += in[i].commandBufferCount + 2;
    VkSubmitInfo out[count]; VkCommandBuffer list[room], *at = list; uint64_t frame = atomic_load(&d->frame); atomic_fetch_add(&d->pending[frame % WAITING].submits, count);
    for (uint32_t i = 0; i < count; i++)
    {
        out[i] = in[i]; if (!in[i].commandBufferCount || leave_alone(in[i].pNext)) continue; int s = slot_take(d, q->family, frame); if (s < 0) continue; Family *f = d->family[q->family];
        out[i].pCommandBuffers = at; *at++ = f->before[s]; for (uint32_t c = 0; c < in[i].commandBufferCount; c++) *at++ = in[i].pCommandBuffers[c]; *at++ = f->after[s]; out[i].commandBufferCount += 2;
    }
    return d->submit(queue, count, out, fence);
}
static VKAPI_ATTR VkResult VKAPI_CALL submit2(VkQueue queue, uint32_t count, const VkSubmitInfo2 *in, VkFence fence)
{
    Queue *q = queue_of(queue); Device *d = q ? q->device : device_of(queue); if (!q || !count || !timing(d)) return d->submit2(queue, count, in, fence);
    size_t room = 0; for (uint32_t i = 0; i < count; i++) room += in[i].commandBufferInfoCount + 2;
    VkSubmitInfo2 out[count]; VkCommandBufferSubmitInfo list[room], *at = list; uint64_t frame = atomic_load(&d->frame); atomic_fetch_add(&d->pending[frame % WAITING].submits, count);
    for (uint32_t i = 0; i < count; i++)
    {
        out[i] = in[i]; if (!in[i].commandBufferInfoCount || in[i].flags & VK_SUBMIT_PROTECTED_BIT) continue; int s = slot_take(d, q->family, frame); if (s < 0) continue; Family *f = d->family[q->family];
        uint32_t mask = in[i].pCommandBufferInfos[0].deviceMask; out[i].pCommandBufferInfos = at; *at++ = (VkCommandBufferSubmitInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_SUBMIT_INFO, 0, f->before[s], mask };
        for (uint32_t c = 0; c < in[i].commandBufferInfoCount; c++) *at++ = in[i].pCommandBufferInfos[c]; *at++ = (VkCommandBufferSubmitInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_SUBMIT_INFO, 0, f->after[s], mask }; out[i].commandBufferInfoCount += 2;
    }
    return d->submit2(queue, count, out, fence);
}
// How the game hands this frame over (its V-sync), and how the X server showed the one before, as the frame's flags.
static uint32_t how_shown(const VkPresentInfoKHR *info, Chain *c)
{
    if (!c) return 0; VkPresentModeKHR m = c->mode;
    for (const VkBaseInStructure *s = info->pNext; s; s = s->pNext) if (s->sType == VK_STRUCTURE_TYPE_SWAPCHAIN_PRESENT_MODE_INFO_EXT) m = ((const VkSwapchainPresentModeInfoEXT *)s)->pPresentModes[0];
    uint32_t code = m == VK_PRESENT_MODE_IMMEDIATE_KHR ? 1 : m == VK_PRESENT_MODE_MAILBOX_KHR ? 2 : m == VK_PRESENT_MODE_FIFO_KHR ? 3 : m == VK_PRESENT_MODE_FIFO_RELAXED_KHR ? 4 : m == VK_PRESENT_MODE_FIFO_LATEST_READY_EXT ? 5 : 0;
    return code << 4 | atomic_load(&c->x.way) << 7;
}
// The game's own word on its frames. A generator hands over pictures of which the game says nothing new, or says it "out of band".
static VKAPI_ATTR void VKAPI_CALL marker(VkDevice device, VkSwapchainKHR chain, const VkSetLatencyMarkerInfoNV *info)
{
    Device *d = device_of(device); uint64_t id = info->presentID + 1; Mark *m = &d->marks[id % MARKS]; int64_t t = now();   // (plus 1: 0 is "none")
    if (info->marker == VK_LATENCY_MARKER_SIMULATION_START_NV) { atomic_store(&m->id, 0); atomic_store(&m->input, 0); atomic_store(&m->begun, t); atomic_store(&m->id, id); atomic_store(&d->newest, id); }
    else if (info->marker == VK_LATENCY_MARKER_INPUT_SAMPLE_NV && atomic_load(&m->id) == id) atomic_store(&m->input, t);
    else if (info->marker == VK_LATENCY_MARKER_PRESENT_START_NV || info->marker == VK_LATENCY_MARKER_OUT_OF_BAND_PRESENT_START_NV) atomic_store(&d->handing, id);
    d->marker(device, chain, info);
}
// Fills in whose picture this is. Told only while new frames keep coming: a game may set its marks now and then, or stop.
static uint32_t game_frame(Device *d, Frame *f, int64_t at)
{
    f->begun = f->input = 0; uint64_t id = atomic_load(&d->handing); if (!id) id = atomic_load(&d->newest);
    if (!id) return 0;
    if (id == d->lastGame) return at - d->lastGameAt < 500000000 ? GAME_TELLS : 0;
    d->lastGame = id; d->lastGameAt = at; Mark *m = &d->marks[id % MARKS]; if (atomic_load(&m->id) == id) { f->begun = atomic_load(&m->begun); f->input = atomic_load(&m->input); }
    return GAME_TELLS | NEW_FRAME;
}
static VKAPI_ATTR VkResult VKAPI_CALL present(VkQueue queue, const VkPresentInfoKHR *info)
{
    Device *d = device_of(queue); if (!block) return d->present(queue, info);
    // While the Lab asks, the desktop is asked when it shows this frame. (A game that asks for itself is left alone.)
    Queue *q = queue_of(queue); VkPresentInfoKHR after = *info; if (q) { atomic_store(&d->presented, info->swapchainCount == 1 ? (uint64_t)info->pSwapchains[0] : 0); atomic_store(&d->presents, q->family + 1); }
    if (q && d->reading && shot_take(d, queue, q->family, info)) { after.waitSemaphoreCount = 1; after.pWaitSemaphores = &d->shot.handOn; info = &after; }
    uint64_t id = 0; VkPresentInfoKHR with = *info; VkPresentTimingInfoEXT when = { .sType = VK_STRUCTURE_TYPE_PRESENT_TIMING_INFO_EXT }; VkPresentTimingsInfoEXT whens = { VK_STRUCTURE_TYPE_PRESENT_TIMINGS_INFO_EXT, info->pNext, 1, &when }; VkPresentId2KHR ids = { VK_STRUCTURE_TYPE_PRESENT_ID_2_KHR, &whens, 1, &id };
    uint64_t mine = atomic_load(&d->frame); bool room = d->stamps && mine - atomic_load(&d->finished) < WAITING - 4;
    Chain *c = info->swapchainCount == 1 ? chain_of(d, info->pSwapchains[0]) : 0;
    if (c && c->x.line)
    {
        uint64_t n = atomic_load(&c->ids) + 1; c->x.from[n % SHOWN] = now(); if (room && asked() && chain_ready(d, c)) { Asked *a = &c->asked[n % SHOWN]; a->frame = mine; atomic_store(&a->id, n); d->pending[mine % WAITING].showing = true; d->pending[mine % WAITING].lateIsNever = false; } atomic_store(&c->ids, n);
    }
    else if (c && room && asked())
    {
        if (chain_ready(d, c) && atomic_load(&c->out) < SHOWN_ROOM) { id = atomic_fetch_add(&c->ids, 1) + 1; when.timeDomainId = c->domainId; when.presentStageQueries = c->stage; with.pNext = &ids; Asked *a = &c->asked[id % SHOWN]; a->frame = mine; atomic_store(&a->id, id); atomic_fetch_add(&c->out, 1); d->pending[mine % WAITING].showing = d->pending[mine % WAITING].lateIsNever = true; }
    }
    int64_t start = now(); VkResult result = d->present(queue, id ? &with : info); int64_t end = now();
    if (id && result < 0) { atomic_fetch_sub(&c->out, 1); d->pending[mine % WAITING].showing = false; }
    uint64_t number = atomic_fetch_add(&block->written, 1); Frame *f = &block->frame[number % FRAMES]; atomic_store(&f->n, 0);
    f->start = start; f->end = end; f->waited = waited; waited = 0; f->gpu_first = f->gpu_last = f->gpu_busy = f->shown = 0; f->submits = 0; f->result = result; f->chain = info->swapchainCount ? (uint32_t)(uintptr_t)info->pSwapchains[0] : 0;
    atomic_store(&f->flags, how_shown(info, c) | game_frame(d, f, start)); atomic_store_explicit(&f->n, number + 1, memory_order_release);
    if (d->stamps) { uint64_t k = atomic_load(&d->frame); if (k - atomic_load(&d->finished) < WAITING - 4) { Pending *p = &d->pending[k % WAITING]; p->number = number; p->handedAt = end; atomic_store(&p->handed, true); atomic_store(&d->frame, k + 1); } }
    else atomic_store(&block->resolved, number + 1);
    return result;
}
#define WAIT(type, name, params, args) static VKAPI_ATTR VkResult VKAPI_CALL name params { Device *d = device_of(device); int64_t t = now(); VkResult r = d->name args; waited += now() - t; return r; }
WAIT(, acquire, (VkDevice device, VkSwapchainKHR c, uint64_t limit, VkSemaphore s, VkFence f, uint32_t *i), (device, c, limit, s, f, i))
WAIT(, acquire2, (VkDevice device, const VkAcquireNextImageInfoKHR *a, uint32_t *i), (device, a, i))
WAIT(, waitFences, (VkDevice device, uint32_t n, const VkFence *f, VkBool32 all, uint64_t limit), (device, n, f, all, limit))
WAIT(, waitSemaphores, (VkDevice device, const VkSemaphoreWaitInfo *w, uint64_t limit), (device, w, limit))

// Which window the game draws in, and how big its picture is: the Lab finds the game's window by it.
static struct { VkSurfaceKHR surface; uint32_t window; } windows[16];   // (X11 only)
static VKAPI_ATTR VkResult VKAPI_CALL swapchain(VkDevice device, const VkSwapchainCreateInfoKHR *info, const VkAllocationCallbacks *a, VkSwapchainKHR *out)
{
    Device *d = device_of(device); VkSwapchainCreateInfoKHR mine = *info; VkPresentStageFlagsEXT stage = 0; uint32_t window = 0; for (int i = 0; i < 16; i++) if (windows[i].surface == info->surface) window = windows[i].window;
    for (const VkBaseInStructure *s = info->pNext; s && d->shows; s = s->pNext) if (s->sType == VK_STRUCTURE_TYPE_DEVICE_GROUP_SWAPCHAIN_CREATE_INFO_KHR) goto make;
    if (d->shows && !window && !(info->flags & (VK_SWAPCHAIN_CREATE_PRESENT_TIMING_BIT_EXT | VK_SWAPCHAIN_CREATE_PRESENT_ID_2_BIT_KHR)))
    {
        VkPresentTimingSurfaceCapabilitiesEXT can = { .sType = VK_STRUCTURE_TYPE_PRESENT_TIMING_SURFACE_CAPABILITIES_EXT }; VkSurfaceCapabilitiesPresentId2KHR ids = { VK_STRUCTURE_TYPE_SURFACE_CAPABILITIES_PRESENT_ID_2_KHR, &can, 0 }; VkSurfaceCapabilities2KHR all = { .sType = VK_STRUCTURE_TYPE_SURFACE_CAPABILITIES_2_KHR, .pNext = &ids };
        if (!d->instance->surfaceIs(d->card, &(VkPhysicalDeviceSurfaceInfo2KHR){ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SURFACE_INFO_2_KHR, 0, info->surface }, &all) && can.presentTimingSupported && ids.presentId2Supported)
            stage = can.presentStageQueries & VK_PRESENT_STAGE_IMAGE_FIRST_PIXEL_OUT_BIT_EXT ? VK_PRESENT_STAGE_IMAGE_FIRST_PIXEL_OUT_BIT_EXT : can.presentStageQueries & VK_PRESENT_STAGE_IMAGE_FIRST_PIXEL_VISIBLE_BIT_EXT;
        SAY("when frames are shown: %s (stages %x)", stage ? "told" : "not told for this window", can.presentStageQueries);
        if (stage) mine.flags |= VK_SWAPCHAIN_CREATE_PRESENT_TIMING_BIT_EXT | VK_SWAPCHAIN_CREATE_PRESENT_ID_2_BIT_KHR;
    }
make:;
    // (a picture of the game is copied out of its own images: they have to allow that, and nearly every window's do)
    VkSurfaceCapabilitiesKHR may; if (d->instance->surfaceCan && !d->instance->surfaceCan(d->card, info->surface, &may) && may.supportedUsageFlags & VK_IMAGE_USAGE_TRANSFER_SRC_BIT) mine.imageUsage |= VK_IMAGE_USAGE_TRANSFER_SRC_BIT;
    VkResult r = d->swapchain(device, &mine, a, out);
    if (!r && d->stamps)
    {
        Chain *c = calloc(1, sizeof *c); c->it = *out; c->stage = stage; c->mode = info->presentMode; c->width = info->imageExtent.width; c->height = info->imageExtent.height; c->format = info->imageFormat; c->colours = info->imageColorSpace;
        c->images = IMAGES; if (!(mine.imageUsage & VK_IMAGE_USAGE_TRANSFER_SRC_BIT) || !d->images || d->images(device, *out, &c->images, c->image)) c->images = 0; bool told = window || (stage && !d->timingRoom(device, *out, SHOWN)); c->refused = !told; if (window && !listener_make(c, window)) { SAY("when frames are shown is not told: the X server does not announce it"); c->refused = true; } pthread_mutex_lock(&d->chains); int i = 0; while (i < CHAINS && d->chain[i]) i++; if (i < CHAINS) d->chain[i] = c; else chain_free(c); pthread_mutex_unlock(&d->chains);
    }
    if (!r && block) { block->width = info->imageExtent.width; block->height = info->imageExtent.height; } return r;
}
static VKAPI_ATTR void VKAPI_CALL destroySwapchain(VkDevice device, VkSwapchainKHR it, const VkAllocationCallbacks *a)
{
    Device *d = device_of(device); pthread_mutex_lock(&d->chains); for (int i = 0; i < CHAINS; i++) if (d->chain[i] && d->chain[i]->it == it) { chain_free(d->chain[i]); d->chain[i] = 0; } pthread_mutex_unlock(&d->chains); d->destroySwapchain(device, it, a);
}
static void surface_note(uint32_t kind, uint64_t window, VkSurfaceKHR surface)
{
    pthread_once(&blockOnce, block_make); static int next;
    if (kind == ON_X11) { pthread_mutex_lock(&tables); int i = 0; while (i < 16 && windows[i].surface != surface) i++; if (i == 16) i = next++ % 16; windows[i].window = (uint32_t)window; windows[i].surface = surface; pthread_mutex_unlock(&tables); }
    if (block) { block->window = window; block->surface = kind; } }
static VKAPI_ATTR VkResult VKAPI_CALL xlibSurface(VkInstance it, const SurfaceInfo *s, const VkAllocationCallbacks *a, VkSurfaceKHR *out) { VkResult r = instance_of(it)->xlib(it, s, a, out); if (!r) surface_note(ON_X11, s->window.xlib, *out); return r; }
static VKAPI_ATTR VkResult VKAPI_CALL xcbSurface(VkInstance it, const SurfaceInfo *s, const VkAllocationCallbacks *a, VkSurfaceKHR *out) { VkResult r = instance_of(it)->xcb(it, s, a, out); if (!r) surface_note(ON_X11, s->window.xcb, *out); return r; }
static VKAPI_ATTR VkResult VKAPI_CALL waylandSurface(VkInstance it, const SurfaceInfo *s, const VkAllocationCallbacks *a, VkSurfaceKHR *out) { VkResult r = instance_of(it)->wayland(it, s, a, out); if (!r) surface_note(ON_WAYLAND, 0, *out); return r; }

static void queue_note(Device *d, VkQueue q, uint32_t family)
{
    if (!q) return; pthread_mutex_lock(&tables); int n = atomic_load(&queueCount), i = 0; while (i < n && queues[i].it != q) i++;
    if (i < 256) { queues[i] = (Queue){ q, d, family }; if (i == n) atomic_store(&queueCount, n + 1); } if (d->stamps && family < d->families && d->family[family]) atomic_store(&d->family[family]->wanted, true); pthread_mutex_unlock(&tables);
}
static VKAPI_ATTR void VKAPI_CALL getQueue(VkDevice device, uint32_t family, uint32_t index, VkQueue *q) { Device *d = device_of(device); d->getQueue(device, family, index, q); queue_note(d, *q, family); }
static VKAPI_ATTR void VKAPI_CALL getQueue2(VkDevice device, const VkDeviceQueueInfo2 *info, VkQueue *q) { Device *d = device_of(device); d->getQueue2(device, info, q); if (!info->flags) queue_note(d, *q, info->queueFamilyIndex); }

// ---- making and ending instances and devices ----
static VKAPI_ATTR VkResult VKAPI_CALL createInstance(const VkInstanceCreateInfo *info, const VkAllocationCallbacks *a, VkInstance *out)
{
    VkLayerInstanceCreateInfo *link = (VkLayerInstanceCreateInfo *)info->pNext; while (link && !(link->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO)) link = (VkLayerInstanceCreateInfo *)link->pNext;
    if (!link) return VK_ERROR_INITIALIZATION_FAILED; PFN_vkGetInstanceProcAddr next = link->u.pLayerInfo->pfnNextGetInstanceProcAddr; link->u.pLayerInfo = link->u.pLayerInfo->pNext;
    // (what a surface can tell about shown frames is asked through an extension of the instance; without it the game starts as it would have)
    const char *names[info->enabledExtensionCount + 1]; bool window = false, there = false; uint32_t count = info->enabledExtensionCount;
    for (uint32_t i = 0; i < count; i++) { names[i] = info->ppEnabledExtensionNames[i]; if (!strcmp(names[i], "VK_KHR_surface")) window = true; if (!strcmp(names[i], "VK_KHR_get_surface_capabilities2")) there = true; }
    VkInstanceCreateInfo mine = *info; if (window && !there) { names[count] = "VK_KHR_get_surface_capabilities2"; mine.enabledExtensionCount = count + 1; mine.ppEnabledExtensionNames = names; }
    VkLayerInstanceLink *below = link->u.pLayerInfo; VkResult r = ((PFN_vkCreateInstance)next(0, "vkCreateInstance"))(&mine, a, out);
    if (r == VK_ERROR_EXTENSION_NOT_PRESENT && mine.enabledExtensionCount > count) { link->u.pLayerInfo = below; r = ((PFN_vkCreateInstance)next(0, "vkCreateInstance"))(info, a, out); } if (r) return r;
    pthread_mutex_lock(&tables); int i = 0; while (i < 16 && instances[i].key) i++; if (i < 16) instances[i] = (Instance){ key_of(*out), *out, next, (PFN_vkDestroyInstance)next(*out, "vkDestroyInstance"), (PFN_surface)next(*out, "vkCreateXlibSurfaceKHR"), (PFN_surface)next(*out, "vkCreateXcbSurfaceKHR"), (PFN_surface)next(*out, "vkCreateWaylandSurfaceKHR"), window ? (PFN_vkGetPhysicalDeviceSurfaceCapabilities2KHR)next(*out, "vkGetPhysicalDeviceSurfaceCapabilities2KHR") : 0, window ? (PFN_vkGetPhysicalDeviceSurfaceCapabilitiesKHR)next(*out, "vkGetPhysicalDeviceSurfaceCapabilitiesKHR") : 0, (PFN_vkGetPhysicalDeviceMemoryProperties)next(*out, "vkGetPhysicalDeviceMemoryProperties"), (PFN_vkGetPhysicalDeviceMemoryProperties2)(next(*out, "vkGetPhysicalDeviceMemoryProperties2KHR") ?: next(*out, "vkGetPhysicalDeviceMemoryProperties2")) }; pthread_mutex_unlock(&tables);
    if (i == 16) { SAY("too many Vulkan instances"); return VK_ERROR_INITIALIZATION_FAILED; } return r;
}
static VKAPI_ATTR void VKAPI_CALL destroyInstance(VkInstance it, const VkAllocationCallbacks *a) { if (!it) return; Instance *i = instance_of(it); PFN_vkDestroyInstance destroy = i->destroy; i->key = 0; destroy(it, a); }

static VKAPI_ATTR VkResult VKAPI_CALL createDevice(VkPhysicalDevice card, const VkDeviceCreateInfo *info, const VkAllocationCallbacks *a, VkDevice *out)
{
    VkLayerDeviceCreateInfo *link = 0; PFN_vkSetDeviceLoaderData setLoader = 0;
    for (VkLayerDeviceCreateInfo *s = (VkLayerDeviceCreateInfo *)info->pNext; s; s = (VkLayerDeviceCreateInfo *)s->pNext) if (s->sType == VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO) { if (s->function == VK_LAYER_LINK_INFO) link = s; else if (s->function == VK_LOADER_DATA_CALLBACK) setLoader = s->u.pfnSetDeviceLoaderData; }
    Instance *in = instance_of(card); if (!link || !in) return VK_ERROR_INITIALIZATION_FAILED;
    PFN_vkGetInstanceProcAddr nextI = link->u.pLayerInfo->pfnNextGetInstanceProcAddr; PFN_vkGetDeviceProcAddr nextD = link->u.pLayerInfo->pfnNextGetDeviceProcAddr; link->u.pLayerInfo = link->u.pLayerInfo->pNext; VkLayerDeviceLink *below = link->u.pLayerInfo;
    // What the stamps need beside what the game asked for: queries reset by the program, and the card's clock lined up with this PC's.
    uint32_t n = 0; PFN_vkEnumerateDeviceExtensionProperties list = (PFN_vkEnumerateDeviceExtensionProperties)nextI(in->it, "vkEnumerateDeviceExtensionProperties"); list(card, 0, &n, 0); VkExtensionProperties *has = calloc(n + 1, sizeof *has); list(card, 0, &n, has);
    const char *names[info->enabledExtensionCount + 6]; uint32_t count = info->enabledExtensionCount; for (uint32_t i = 0; i < count; i++) names[i] = info->ppEnabledExtensionNames[i];
    bool reset = false, timing = false, id2 = false; const char *clock = 0; bool budget = false; for (uint32_t i = 0; i < n; i++) { if (!strcmp(has[i].extensionName, "VK_EXT_memory_budget")) budget = true; if (!strcmp(has[i].extensionName, "VK_EXT_host_query_reset")) reset = true; if (!strcmp(has[i].extensionName, "VK_EXT_present_timing")) timing = true; if (!strcmp(has[i].extensionName, "VK_KHR_present_id2")) id2 = true; if (!strcmp(has[i].extensionName, "VK_KHR_calibrated_timestamps")) clock = "KHR"; if (!clock && !strcmp(has[i].extensionName, "VK_EXT_calibrated_timestamps")) clock = "EXT"; } free(has);
    // When frames are shown: only for a game that draws in a window, and that does not ask for it itself.
    bool draws = false; for (uint32_t i = 0; i < count; i++) { if (!strcmp(names[i], "VK_KHR_swapchain")) draws = true; if (!strcmp(names[i], "VK_EXT_present_timing") || !strcmp(names[i], "VK_KHR_present_id2")) timing = false; }
    PFN_vkGetPhysicalDeviceFeatures2 can = (PFN_vkGetPhysicalDeviceFeatures2)nextI(in->it, "vkGetPhysicalDeviceFeatures2"); if (!can) can = (PFN_vkGetPhysicalDeviceFeatures2)nextI(in->it, "vkGetPhysicalDeviceFeatures2KHR");
    VkPhysicalDevicePresentId2FeaturesKHR idOn = { .sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PRESENT_ID_2_FEATURES_KHR }; VkPhysicalDevicePresentTimingFeaturesEXT timingOn = { VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PRESENT_TIMING_FEATURES_EXT, &idOn, 0, 0, 0 };
    bool shows = timing && id2 && draws && reset && can && in->surfaceIs && clock && *clock == 'K'; if (shows) { can(card, &(VkPhysicalDeviceFeatures2){ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2, &timingOn, { 0 } }); shows = timingOn.presentTiming && idOn.presentId2; timingOn.presentAtAbsoluteTime = timingOn.presentAtRelativeTime = 0; }
    const char *want[4] = { reset ? "VK_EXT_host_query_reset" : 0, clock ? *clock == 'K' ? "VK_KHR_calibrated_timestamps" : "VK_EXT_calibrated_timestamps" : 0, shows ? "VK_EXT_present_timing" : 0, shows ? "VK_KHR_present_id2" : 0 };
    for (int w = 0; w < 4; w++) if (want[w]) { uint32_t i = 0; while (i < count && strcmp(names[i], want[w])) i++; if (i == count) names[count++] = want[w]; }
    VkDeviceCreateInfo mine = *info; mine.enabledExtensionCount = count; mine.ppEnabledExtensionNames = names; VkBool32 *game = 0, was = 0;
    VkPhysicalDeviceHostQueryResetFeatures feature = { VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_HOST_QUERY_RESET_FEATURES, (void *)info->pNext, VK_TRUE };
    for (VkBaseOutStructure *s = (VkBaseOutStructure *)info->pNext; s; s = s->pNext) if (s->sType == VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES) game = &((VkPhysicalDeviceVulkan12Features *)s)->hostQueryReset; else if (s->sType == VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_HOST_QUERY_RESET_FEATURES) game = &((VkPhysicalDeviceHostQueryResetFeatures *)s)->hostQueryReset;
    if (reset) { if (game) { was = *game; *game = VK_TRUE; } else mine.pNext = &feature; }
    if (shows) { idOn.pNext = (void *)mine.pNext; mine.pNext = &timingOn; }
    VkResult r = ((PFN_vkCreateDevice)nextI(in->it, "vkCreateDevice"))(card, &mine, a, out); if (game) *game = was;
    // (refused: once more as the game asked for it, so that the game starts, untimed)
    if (r && (reset || shows || count > info->enabledExtensionCount)) { SAY("the driver refused what the frame timer asks for (%d)", r); reset = shows = false; clock = 0; link->u.pLayerInfo = below; r = ((PFN_vkCreateDevice)nextI(in->it, "vkCreateDevice"))(card, info, a, out); }
    if (r) return r;

    Device *d = calloc(1, sizeof *d); d->key = key_of(*out); d->it = *out; d->card = card; d->next = nextD; d->setLoader = setLoader; d->instance = in; d->shows = shows; d->budget = budget && in->memoryNow; pthread_mutex_init(&d->lock, 0); pthread_mutex_init(&d->chains, 0);
#define GET(field, name) d->field = (void *)nextD(*out, name)
    GET(destroy, "vkDestroyDevice"); GET(getQueue, "vkGetDeviceQueue"); GET(getQueue2, "vkGetDeviceQueue2"); GET(submit, "vkQueueSubmit"); GET(submit2, "vkQueueSubmit2"); if (!d->submit2) GET(submit2, "vkQueueSubmit2KHR"); GET(present, "vkQueuePresentKHR"); GET(swapchain, "vkCreateSwapchainKHR"); GET(destroySwapchain, "vkDestroySwapchainKHR");
    if (shows) { GET(timingRoom, "vkSetSwapchainPresentTimingQueueSizeEXT"); GET(timingClocks, "vkGetSwapchainTimeDomainPropertiesEXT"); GET(timings, "vkGetPastPresentationTimingEXT"); d->shows = d->timingRoom && d->timingClocks && d->timings; }
    GET(marker, "vkSetLatencyMarkerNV"); GET(acquire, "vkAcquireNextImageKHR"); GET(acquire2, "vkAcquireNextImage2KHR"); GET(waitFences, "vkWaitForFences"); GET(waitSemaphores, "vkWaitSemaphores"); if (!d->waitSemaphores) GET(waitSemaphores, "vkWaitSemaphoresKHR");
    GET(createPool, "vkCreateQueryPool"); GET(destroyPool, "vkDestroyQueryPool"); GET(results, "vkGetQueryPoolResults"); GET(reset, "vkResetQueryPoolEXT"); if (!d->reset) GET(reset, "vkResetQueryPool"); GET(createCommands, "vkCreateCommandPool"); GET(destroyCommands, "vkDestroyCommandPool");
    GET(allocate, "vkAllocateCommandBuffers"); GET(begin, "vkBeginCommandBuffer"); GET(end, "vkEndCommandBuffer"); GET(stamp, "vkCmdWriteTimestamp"); if (clock) GET(calibrate, *clock == 'K' ? "vkGetCalibratedTimestampsKHR" : "vkGetCalibratedTimestampsEXT");
    GET(images, "vkGetSwapchainImagesKHR"); GET(createBuffer, "vkCreateBuffer"); GET(destroyBuffer, "vkDestroyBuffer"); GET(bufferNeeds, "vkGetBufferMemoryRequirements"); GET(allocateMemory, "vkAllocateMemory"); GET(freeMemory, "vkFreeMemory"); GET(bind, "vkBindBufferMemory"); GET(map, "vkMapMemory");
    GET(createSemaphore, "vkCreateSemaphore"); GET(destroySemaphore, "vkDestroySemaphore"); GET(createFence, "vkCreateFence"); GET(destroyFence, "vkDestroyFence"); GET(fenceIs, "vkGetFenceStatus"); GET(barrier, "vkCmdPipelineBarrier"); GET(copy, "vkCmdCopyImageToBuffer");
    d->clock = VK_TIME_DOMAIN_CLOCK_MONOTONIC_KHR;
    VkPhysicalDeviceProperties about; ((PFN_vkGetPhysicalDeviceProperties)nextI(in->it, "vkGetPhysicalDeviceProperties"))(card, &about); d->period = about.limits.timestampPeriod;
    VkQueueFamilyProperties fam[16]; d->families = 16; ((PFN_vkGetPhysicalDeviceQueueFamilyProperties)nextI(in->it, "vkGetPhysicalDeviceQueueFamilyProperties"))(card, &d->families, fam);
    pthread_once(&blockOnce, block_make); d->stamps = block && reset && d->reset && setLoader && d->period > 0;
    if (d->stamps)
    {
        d->pending = calloc(WAITING, sizeof(Pending)); for (uint32_t i = 0; i < d->families; i++) { d->validBits[i] = fam[i].timestampValidBits; d->family[i] = calloc(1, sizeof(Family)); d->family[i]->family = i; d->family[i]->kind = fam[i].queueFlags & VK_QUEUE_GRAPHICS_BIT ? DRAWING : fam[i].queueFlags & VK_QUEUE_COMPUTE_BIT ? COMPUTE : COPYING; }
        sigset_t all, had; sigfillset(&all); pthread_sigmask(SIG_SETMASK, &all, &had);   // (the game's signals are not for this thread: a handler of the game's may ask for the thread it runs on)
        align(d); d->reading = !pthread_create(&d->reader, 0, reader, d); pthread_sigmask(SIG_SETMASK, &had, 0); d->stamps = d->reading;
    }
    else { d->shows = false; SAY("the card's work is not timed: %s", !block ? "no shared memory" : "the driver has no queries that a program can reset"); }
    pthread_mutex_lock(&tables); int i = 0; while (i < 16 && devices[i]) i++; if (i < 16) devices[i] = d; pthread_mutex_unlock(&tables); if (i == 16) SAY("too many Vulkan devices");
    return r;
}
static VKAPI_ATTR void VKAPI_CALL destroyDevice(VkDevice it, const VkAllocationCallbacks *a)
{
    if (!it) return; Device *d = device_of(it); if (d->reading) { atomic_store(&d->stop, true); pthread_join(d->reader, 0); }
    for (uint32_t i = 0; i < d->families; i++) if (d->family[i]) { if (d->family[i]->pool) d->destroyPool(it, d->family[i]->pool, 0); if (d->family[i]->commands) d->destroyCommands(it, d->family[i]->commands, 0); free(d->family[i]); }
    shot_free(d); for (int i = 0; i < CHAINS; i++) if (d->chain[i]) chain_free(d->chain[i]);
    pthread_mutex_lock(&tables); for (int i = 0; i < 16; i++) if (devices[i] == d) devices[i] = 0; for (int i = 0; i < atomic_load(&queueCount); i++) if (queues[i].device == d) queues[i] = (Queue){ 0 }; pthread_mutex_unlock(&tables);
    PFN_vkDestroyDevice destroy = d->destroy; free(d->pending); free(d); destroy(it, a);
}

// ---- which calls go through here ----
static const struct { const char *name; void *here; size_t next; } deviceCalls[] = {
#define CALL(name, fn) { name, fn, offsetof(Device, fn) }
    { "vkDestroyDevice", destroyDevice, offsetof(Device, destroy) }, CALL("vkGetDeviceQueue", getQueue), CALL("vkGetDeviceQueue2", getQueue2), CALL("vkQueueSubmit", submit), CALL("vkQueueSubmit2", submit2), CALL("vkQueueSubmit2KHR", submit2), CALL("vkQueuePresentKHR", present), CALL("vkCreateSwapchainKHR", swapchain), CALL("vkDestroySwapchainKHR", destroySwapchain),
    CALL("vkAcquireNextImageKHR", acquire), CALL("vkAcquireNextImage2KHR", acquire2), CALL("vkWaitForFences", waitFences), CALL("vkWaitSemaphores", waitSemaphores), CALL("vkWaitSemaphoresKHR", waitSemaphores), CALL("vkSetLatencyMarkerNV", marker) };
static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL deviceProc(VkDevice it, const char *name)
{
    if (!strcmp(name, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)deviceProc; Device *d = device_of(it); if (!d) return 0; PFN_vkVoidFunction under = d->next(it, name); if (!under) return 0;   // (a call the game's device does not have stays missing)
    for (size_t i = 0; i < sizeof deviceCalls / sizeof *deviceCalls; i++) if (!strcmp(name, deviceCalls[i].name)) return *(void **)((char *)d + deviceCalls[i].next) ? (PFN_vkVoidFunction)deviceCalls[i].here : under; return under;
}
static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL instanceProc(VkInstance it, const char *name)
{
    if (!strcmp(name, "vkGetInstanceProcAddr")) return (PFN_vkVoidFunction)instanceProc; if (!strcmp(name, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)deviceProc; if (!strcmp(name, "vkCreateInstance")) return (PFN_vkVoidFunction)createInstance;
    if (!strcmp(name, "vkDestroyInstance")) return (PFN_vkVoidFunction)destroyInstance; if (!strcmp(name, "vkCreateDevice")) return (PFN_vkVoidFunction)createDevice;
    for (size_t i = 0; i < sizeof deviceCalls / sizeof *deviceCalls; i++) if (!strcmp(name, deviceCalls[i].name)) return (PFN_vkVoidFunction)deviceCalls[i].here;
    Instance *in = it ? instance_of(it) : 0; if (!in) return 0;
    if (!strcmp(name, "vkCreateXlibSurfaceKHR") && in->xlib) return (PFN_vkVoidFunction)xlibSurface; if (!strcmp(name, "vkCreateXcbSurfaceKHR") && in->xcb) return (PFN_vkVoidFunction)xcbSurface; if (!strcmp(name, "vkCreateWaylandSurfaceKHR") && in->wayland) return (PFN_vkVoidFunction)waylandSurface;
    return in->next(it, name);
}
EXPORT VKAPI_ATTR VkResult VKAPI_CALL vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface *v)
{
    if (v->loaderLayerInterfaceVersion < 2) return VK_ERROR_INITIALIZATION_FAILED; v->loaderLayerInterfaceVersion = 2; v->pfnGetInstanceProcAddr = instanceProc; v->pfnGetDeviceProcAddr = deviceProc; v->pfnGetPhysicalDeviceProcAddr = 0; return VK_SUCCESS;
}
