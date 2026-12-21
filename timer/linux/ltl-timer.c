// The Lab's frame timer on Linux: a Vulkan layer (see SPEC.md). It notes when each frame is handed over, and while the
// Lab asks for it, puts a time stamp of the card before and after each piece of work the game submits.
// Nothing is drawn, nothing is written to disk. When the Lab does not ask, a submit costs one load and one compare.
#define _GNU_SOURCE
#include <fcntl.h>
#include <pthread.h>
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
enum { FRAMES = 16384, HAS_CARD = 1, SAME_CLOCK = 2 };
typedef struct { int64_t start, end, waited, gpu_first, gpu_last, gpu_busy, shown; uint32_t submits; _Atomic uint32_t flags; int32_t result; uint32_t chain; uint64_t reserved[2]; _Atomic uint64_t n; } Frame;
typedef struct { char magic[8]; uint32_t version, pid; _Atomic uint64_t written, resolved; _Atomic int64_t asked; uint32_t surface, width, height, reserved; uint64_t window; Frame frame[FRAMES]; } Block;
_Static_assert(sizeof(Frame) == 96 && offsetof(Block, frame) == 64, "SPEC.md");
static Block *block; static char blockName[64];
static pthread_once_t blockOnce = PTHREAD_ONCE_INIT;
static void block_make(void)
{
    snprintf(blockName, sizeof blockName, "/LTL-frames-%d", getpid());
    int f = shm_open(blockName, O_CREAT | O_RDWR | O_TRUNC, 0600); if (f < 0 || ftruncate(f, sizeof(Block))) { SAY("no shared memory: %m"); if (f >= 0) close(f); return; }
    Block *b = mmap(0, sizeof(Block), PROT_READ | PROT_WRITE, MAP_SHARED, f, 0); close(f); if (b == MAP_FAILED) { SAY("no shared memory: %m"); return; }
    b->version = 1; b->pid = getpid(); atomic_thread_fence(memory_order_release); memcpy(b->magic, "LTLFRAM1", 8); block = b;
}
__attribute__((destructor)) static void block_remove(void) { if (block) shm_unlink(blockName); }
static bool asked(void) { return block && now() - atomic_load_explicit(&block->asked, memory_order_relaxed) < 2000000000ll; }

// ---- instances and devices ----
// The calls that make a window's surface, declared here so that no window system's headers are needed: (instance, info, ...).
// Their infos are alike: sType, pNext, flags, then the connection and the window.
typedef struct { VkStructureType sType; const void *pNext; VkFlags flags; void *connection; union { uint64_t xlib; uint32_t xcb; void *wayland; } window; } SurfaceInfo;
typedef VkResult (VKAPI_PTR *PFN_surface)(VkInstance, const SurfaceInfo *, const VkAllocationCallbacks *, VkSurfaceKHR *);
enum { ON_X11 = 1, ON_WAYLAND = 2 };
typedef struct { void *key; VkInstance it; PFN_vkGetInstanceProcAddr next; PFN_vkDestroyInstance destroy; PFN_surface xlib, xcb, wayland; } Instance;
enum { SLOTS = 2048, WAITING = 1024, SPANS = 512 };
typedef struct { int64_t from, to; } Span;
// Stamps on one queue family: a slot is a pair of stamps with the two little command buffers that write them.
typedef struct { uint32_t family; bool ready, bad; VkQueryPool pool; VkCommandPool commands; VkCommandBuffer before[SLOTS], after[SLOTS]; uint64_t frame[SLOTS]; _Atomic uint8_t used[SLOTS]; uint64_t head; _Atomic uint64_t tail; uint64_t mask; } Family;
// A frame whose card times are still coming in.
typedef struct { _Atomic int open; _Atomic bool handed, incomplete; uint64_t number; uint32_t count; _Atomic uint32_t submits; Span span[SPANS]; } Pending;
typedef struct
{
    void *key; VkDevice it; VkPhysicalDevice card; PFN_vkGetDeviceProcAddr next; PFN_vkSetDeviceLoaderData setLoader; double period; bool stamps, calibrated;
    PFN_vkDestroyDevice destroy; PFN_vkGetDeviceQueue getQueue; PFN_vkGetDeviceQueue2 getQueue2; PFN_vkQueueSubmit submit; PFN_vkQueueSubmit2 submit2; PFN_vkQueuePresentKHR present; PFN_vkCreateSwapchainKHR swapchain;
    PFN_vkAcquireNextImageKHR acquire; PFN_vkAcquireNextImage2KHR acquire2; PFN_vkWaitForFences waitFences; PFN_vkWaitSemaphores waitSemaphores;
    PFN_vkCreateQueryPool createPool; PFN_vkDestroyQueryPool destroyPool; PFN_vkGetQueryPoolResults results; PFN_vkResetQueryPool reset; PFN_vkCreateCommandPool createCommands; PFN_vkDestroyCommandPool destroyCommands;
    PFN_vkAllocateCommandBuffers allocate; PFN_vkBeginCommandBuffer begin; PFN_vkEndCommandBuffer end; PFN_vkCmdWriteTimestamp stamp; PFN_vkGetCalibratedTimestampsKHR calibrate; VkTimeDomainKHR clock;
    uint32_t families; uint32_t validBits[16]; Family *family[16]; pthread_mutex_t lock;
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
// Made at the first submit of a family that is timed (under the device's lock).
static void family_make(Device *d, Family *f)
{
    f->ready = true; uint32_t bits = d->validBits[f->family]; if (!bits) { f->bad = true; return; } f->mask = bits >= 64 ? UINT64_MAX : (1ull << bits) - 1;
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
    pthread_mutex_lock(&d->lock); Family *f = d->family[family]; if (!f->ready) family_make(d, f);
    if (!f->bad && f->head - atomic_load(&f->tail) < SLOTS) { got = f->head % SLOTS; f->frame[got] = frame; atomic_fetch_add(&p->open, 1); atomic_store(&f->used[got], 1); f->head++; }
    pthread_mutex_unlock(&d->lock);
    if (got < 0 && !f->bad) atomic_store(&p->incomplete, true); return got;
}
static bool timing(Device *d) { return d->stamps && asked() && atomic_load(&d->frame) - atomic_load(&d->finished) < WAITING - 8; }

static void align(Device *d)
{
    if (!d->calibrate) return;
    VkCalibratedTimestampInfoKHR what[2] = { { VK_STRUCTURE_TYPE_CALIBRATED_TIMESTAMP_INFO_KHR, 0, VK_TIME_DOMAIN_DEVICE_KHR }, { VK_STRUCTURE_TYPE_CALIBRATED_TIMESTAMP_INFO_KHR, 0, d->clock } };
    uint64_t t[2], off; if (d->calibrate(d->it, 2, what, t, &off)) return; d->offset = (double)(int64_t)t[1] - (double)t[0] * d->period; d->calibrated = true; d->alignedAt = now();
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
    atomic_store(&block->resolved, p->number + 1); p->count = 0; atomic_store(&p->incomplete, false); atomic_store(&p->submits, 0); atomic_store(&p->handed, false);
}
// Reads the stamps as they come in, on a thread of its own, so that the game's threads never wait for them.
static void *reader(void *x)
{
    Device *d = x; pthread_setname_np(pthread_self(), "ltl-timer");
    while (!atomic_load(&d->stop))
    {
        bool idle = !asked() && atomic_load(&d->finished) == atomic_load(&d->frame); if (!idle && now() - d->alignedAt > 500000000ll) align(d);
        for (uint32_t i = 0; i < d->families; i++)
        {
            Family *f = d->family[i]; pthread_mutex_lock(&d->lock); uint64_t head = f->ready && !f->bad ? f->head : 0; pthread_mutex_unlock(&d->lock);
            for (uint64_t s = atomic_load(&f->tail); s < head; s++)
            {
                int k = s % SLOTS; if (atomic_load(&f->used[k]) != 1) continue; uint64_t t[4]; if (d->results(d->it, f->pool, k * 2, 2, sizeof t, t, 16, VK_QUERY_RESULT_64_BIT | VK_QUERY_RESULT_WITH_AVAILABILITY_BIT) < 0 || !t[1] || !t[3]) continue;
                Pending *p = &d->pending[f->frame[k] % WAITING]; double from = (double)(t[0] & f->mask) * d->period + d->offset, to = (double)(t[2] & f->mask) * d->period + d->offset;
                if (p->count < SPANS && to >= from) p->span[p->count++] = (Span){ (int64_t)from, (int64_t)to }; else atomic_store(&p->incomplete, true);
                d->reset(d->it, f->pool, k * 2, 2); atomic_store(&f->used[k], 2); atomic_fetch_sub(&p->open, 1);
            }
            uint64_t tail = atomic_load(&f->tail); while (tail < head && atomic_load(&f->used[tail % SLOTS]) == 2) { atomic_store(&f->used[tail % SLOTS], 0); tail++; } atomic_store(&f->tail, tail);
        }
        for (uint64_t k = atomic_load(&d->finished); k < atomic_load(&d->frame); k++) { Pending *p = &d->pending[k % WAITING]; if (!atomic_load(&p->handed) || atomic_load(&p->open) > 0) break; frame_finish(d, p); atomic_store(&d->finished, k + 1); }
        usleep(idle ? 20000 : 1000);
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
static VKAPI_ATTR VkResult VKAPI_CALL present(VkQueue queue, const VkPresentInfoKHR *info)
{
    Device *d = device_of(queue); if (!block) return d->present(queue, info);
    int64_t start = now(); VkResult result = d->present(queue, info); int64_t end = now();
    uint64_t number = atomic_fetch_add(&block->written, 1); Frame *f = &block->frame[number % FRAMES]; atomic_store(&f->n, 0);
    f->start = start; f->end = end; f->waited = waited; waited = 0; f->gpu_first = f->gpu_last = f->gpu_busy = f->shown = 0; f->submits = 0; f->result = result; f->chain = info->swapchainCount ? (uint32_t)(uintptr_t)info->pSwapchains[0] : 0;
    atomic_store(&f->flags, 0); atomic_store_explicit(&f->n, number + 1, memory_order_release);
    if (d->stamps) { uint64_t k = atomic_load(&d->frame); if (k - atomic_load(&d->finished) < WAITING - 4) { Pending *p = &d->pending[k % WAITING]; p->number = number; atomic_store(&p->handed, true); atomic_store(&d->frame, k + 1); } }
    else atomic_store(&block->resolved, number + 1);
    return result;
}
#define WAIT(type, name, params, args) static VKAPI_ATTR VkResult VKAPI_CALL name params { Device *d = device_of(device); int64_t t = now(); VkResult r = d->name args; waited += now() - t; return r; }
WAIT(, acquire, (VkDevice device, VkSwapchainKHR c, uint64_t limit, VkSemaphore s, VkFence f, uint32_t *i), (device, c, limit, s, f, i))
WAIT(, acquire2, (VkDevice device, const VkAcquireNextImageInfoKHR *a, uint32_t *i), (device, a, i))
WAIT(, waitFences, (VkDevice device, uint32_t n, const VkFence *f, VkBool32 all, uint64_t limit), (device, n, f, all, limit))
WAIT(, waitSemaphores, (VkDevice device, const VkSemaphoreWaitInfo *w, uint64_t limit), (device, w, limit))

// Which window the game draws in, and how big its picture is: the Lab finds the game's window by it.
static VKAPI_ATTR VkResult VKAPI_CALL swapchain(VkDevice device, const VkSwapchainCreateInfoKHR *info, const VkAllocationCallbacks *a, VkSwapchainKHR *out)
{
    VkResult r = device_of(device)->swapchain(device, info, a, out); if (!r && block) { block->width = info->imageExtent.width; block->height = info->imageExtent.height; } return r;
}
static void surface_note(uint32_t kind, uint64_t window) { pthread_once(&blockOnce, block_make); if (block) { block->window = window; block->surface = kind; } }
static VKAPI_ATTR VkResult VKAPI_CALL xlibSurface(VkInstance it, const SurfaceInfo *s, const VkAllocationCallbacks *a, VkSurfaceKHR *out) { VkResult r = instance_of(it)->xlib(it, s, a, out); if (!r) surface_note(ON_X11, s->window.xlib); return r; }
static VKAPI_ATTR VkResult VKAPI_CALL xcbSurface(VkInstance it, const SurfaceInfo *s, const VkAllocationCallbacks *a, VkSurfaceKHR *out) { VkResult r = instance_of(it)->xcb(it, s, a, out); if (!r) surface_note(ON_X11, s->window.xcb); return r; }
static VKAPI_ATTR VkResult VKAPI_CALL waylandSurface(VkInstance it, const SurfaceInfo *s, const VkAllocationCallbacks *a, VkSurfaceKHR *out) { VkResult r = instance_of(it)->wayland(it, s, a, out); if (!r) surface_note(ON_WAYLAND, 0); return r; }

static void queue_note(Device *d, VkQueue q, uint32_t family)
{
    if (!q) return; pthread_mutex_lock(&tables); int n = atomic_load(&queueCount), i = 0; while (i < n && queues[i].it != q) i++;
    if (i < 256) { queues[i] = (Queue){ q, d, family }; if (i == n) atomic_store(&queueCount, n + 1); } pthread_mutex_unlock(&tables);
}
static VKAPI_ATTR void VKAPI_CALL getQueue(VkDevice device, uint32_t family, uint32_t index, VkQueue *q) { Device *d = device_of(device); d->getQueue(device, family, index, q); queue_note(d, *q, family); }
static VKAPI_ATTR void VKAPI_CALL getQueue2(VkDevice device, const VkDeviceQueueInfo2 *info, VkQueue *q) { Device *d = device_of(device); d->getQueue2(device, info, q); if (!info->flags) queue_note(d, *q, info->queueFamilyIndex); }

// ---- making and ending instances and devices ----
static VKAPI_ATTR VkResult VKAPI_CALL createInstance(const VkInstanceCreateInfo *info, const VkAllocationCallbacks *a, VkInstance *out)
{
    VkLayerInstanceCreateInfo *link = (VkLayerInstanceCreateInfo *)info->pNext; while (link && !(link->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO)) link = (VkLayerInstanceCreateInfo *)link->pNext;
    if (!link) return VK_ERROR_INITIALIZATION_FAILED; PFN_vkGetInstanceProcAddr next = link->u.pLayerInfo->pfnNextGetInstanceProcAddr; link->u.pLayerInfo = link->u.pLayerInfo->pNext;
    VkResult r = ((PFN_vkCreateInstance)next(0, "vkCreateInstance"))(info, a, out); if (r) return r;
    pthread_mutex_lock(&tables); int i = 0; while (i < 16 && instances[i].key) i++; if (i < 16) instances[i] = (Instance){ key_of(*out), *out, next, (PFN_vkDestroyInstance)next(*out, "vkDestroyInstance"), (PFN_surface)next(*out, "vkCreateXlibSurfaceKHR"), (PFN_surface)next(*out, "vkCreateXcbSurfaceKHR"), (PFN_surface)next(*out, "vkCreateWaylandSurfaceKHR") }; pthread_mutex_unlock(&tables);
    if (i == 16) { SAY("too many Vulkan instances"); return VK_ERROR_INITIALIZATION_FAILED; } return r;
}
static VKAPI_ATTR void VKAPI_CALL destroyInstance(VkInstance it, const VkAllocationCallbacks *a) { if (!it) return; Instance *i = instance_of(it); PFN_vkDestroyInstance destroy = i->destroy; i->key = 0; destroy(it, a); }

static VKAPI_ATTR VkResult VKAPI_CALL createDevice(VkPhysicalDevice card, const VkDeviceCreateInfo *info, const VkAllocationCallbacks *a, VkDevice *out)
{
    VkLayerDeviceCreateInfo *link = 0; PFN_vkSetDeviceLoaderData setLoader = 0;
    for (VkLayerDeviceCreateInfo *s = (VkLayerDeviceCreateInfo *)info->pNext; s; s = (VkLayerDeviceCreateInfo *)s->pNext) if (s->sType == VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO) { if (s->function == VK_LAYER_LINK_INFO) link = s; else if (s->function == VK_LOADER_DATA_CALLBACK) setLoader = s->u.pfnSetDeviceLoaderData; }
    Instance *in = instance_of(card); if (!link || !in) return VK_ERROR_INITIALIZATION_FAILED;
    PFN_vkGetInstanceProcAddr nextI = link->u.pLayerInfo->pfnNextGetInstanceProcAddr; PFN_vkGetDeviceProcAddr nextD = link->u.pLayerInfo->pfnNextGetDeviceProcAddr; link->u.pLayerInfo = link->u.pLayerInfo->pNext;
    // What the stamps need beside what the game asked for: queries reset by the program, and the card's clock lined up with this PC's.
    uint32_t n = 0; PFN_vkEnumerateDeviceExtensionProperties list = (PFN_vkEnumerateDeviceExtensionProperties)nextI(in->it, "vkEnumerateDeviceExtensionProperties"); list(card, 0, &n, 0); VkExtensionProperties *has = calloc(n + 1, sizeof *has); list(card, 0, &n, has);
    const char *names[info->enabledExtensionCount + 4]; uint32_t count = info->enabledExtensionCount; for (uint32_t i = 0; i < count; i++) names[i] = info->ppEnabledExtensionNames[i];
    bool reset = false; const char *clock = 0; for (uint32_t i = 0; i < n; i++) { if (!strcmp(has[i].extensionName, "VK_EXT_host_query_reset")) reset = true; if (!strcmp(has[i].extensionName, "VK_KHR_calibrated_timestamps")) clock = "KHR"; if (!clock && !strcmp(has[i].extensionName, "VK_EXT_calibrated_timestamps")) clock = "EXT"; } free(has);
    const char *want[2] = { reset ? "VK_EXT_host_query_reset" : 0, clock ? *clock == 'K' ? "VK_KHR_calibrated_timestamps" : "VK_EXT_calibrated_timestamps" : 0 };
    for (int w = 0; w < 2; w++) if (want[w]) { uint32_t i = 0; while (i < count && strcmp(names[i], want[w])) i++; if (i == count) names[count++] = want[w]; }
    VkDeviceCreateInfo mine = *info; mine.enabledExtensionCount = count; mine.ppEnabledExtensionNames = names; VkBool32 *game = 0, was = 0;
    VkPhysicalDeviceHostQueryResetFeatures feature = { VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_HOST_QUERY_RESET_FEATURES, (void *)info->pNext, VK_TRUE };
    for (VkBaseOutStructure *s = (VkBaseOutStructure *)info->pNext; s; s = s->pNext) if (s->sType == VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES) game = &((VkPhysicalDeviceVulkan12Features *)s)->hostQueryReset; else if (s->sType == VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_HOST_QUERY_RESET_FEATURES) game = &((VkPhysicalDeviceHostQueryResetFeatures *)s)->hostQueryReset;
    if (reset) { if (game) { was = *game; *game = VK_TRUE; } else mine.pNext = &feature; }
    VkResult r = ((PFN_vkCreateDevice)nextI(in->it, "vkCreateDevice"))(card, &mine, a, out); if (game) *game = was; if (r) return r;

    Device *d = calloc(1, sizeof *d); d->key = key_of(*out); d->it = *out; d->card = card; d->next = nextD; d->setLoader = setLoader; pthread_mutex_init(&d->lock, 0);
#define GET(field, name) d->field = (void *)nextD(*out, name)
    GET(destroy, "vkDestroyDevice"); GET(getQueue, "vkGetDeviceQueue"); GET(getQueue2, "vkGetDeviceQueue2"); GET(submit, "vkQueueSubmit"); GET(submit2, "vkQueueSubmit2"); if (!d->submit2) GET(submit2, "vkQueueSubmit2KHR"); GET(present, "vkQueuePresentKHR"); GET(swapchain, "vkCreateSwapchainKHR");
    GET(acquire, "vkAcquireNextImageKHR"); GET(acquire2, "vkAcquireNextImage2KHR"); GET(waitFences, "vkWaitForFences"); GET(waitSemaphores, "vkWaitSemaphores"); if (!d->waitSemaphores) GET(waitSemaphores, "vkWaitSemaphoresKHR");
    GET(createPool, "vkCreateQueryPool"); GET(destroyPool, "vkDestroyQueryPool"); GET(results, "vkGetQueryPoolResults"); GET(reset, "vkResetQueryPoolEXT"); if (!d->reset) GET(reset, "vkResetQueryPool"); GET(createCommands, "vkCreateCommandPool"); GET(destroyCommands, "vkDestroyCommandPool");
    GET(allocate, "vkAllocateCommandBuffers"); GET(begin, "vkBeginCommandBuffer"); GET(end, "vkEndCommandBuffer"); GET(stamp, "vkCmdWriteTimestamp"); if (clock) GET(calibrate, *clock == 'K' ? "vkGetCalibratedTimestampsKHR" : "vkGetCalibratedTimestampsEXT");
    d->clock = VK_TIME_DOMAIN_CLOCK_MONOTONIC_KHR;
    VkPhysicalDeviceProperties about; ((PFN_vkGetPhysicalDeviceProperties)nextI(in->it, "vkGetPhysicalDeviceProperties"))(card, &about); d->period = about.limits.timestampPeriod;
    VkQueueFamilyProperties fam[16]; d->families = 16; ((PFN_vkGetPhysicalDeviceQueueFamilyProperties)nextI(in->it, "vkGetPhysicalDeviceQueueFamilyProperties"))(card, &d->families, fam);
    pthread_once(&blockOnce, block_make); d->stamps = block && reset && d->reset && setLoader && d->period > 0;
    if (d->stamps)
    {
        d->pending = calloc(WAITING, sizeof(Pending)); for (uint32_t i = 0; i < d->families; i++) { d->validBits[i] = fam[i].timestampValidBits; d->family[i] = calloc(1, sizeof(Family)); d->family[i]->family = i; }
        align(d); d->reading = !pthread_create(&d->reader, 0, reader, d); d->stamps = d->reading;
    }
    else SAY("the card's work is not timed: %s", !block ? "no shared memory" : "the driver has no queries that a program can reset");
    pthread_mutex_lock(&tables); int i = 0; while (i < 16 && devices[i]) i++; if (i < 16) devices[i] = d; pthread_mutex_unlock(&tables); if (i == 16) SAY("too many Vulkan devices");
    return r;
}
static VKAPI_ATTR void VKAPI_CALL destroyDevice(VkDevice it, const VkAllocationCallbacks *a)
{
    if (!it) return; Device *d = device_of(it); if (d->reading) { atomic_store(&d->stop, true); pthread_join(d->reader, 0); }
    for (uint32_t i = 0; i < d->families; i++) if (d->family[i]) { if (d->family[i]->pool) d->destroyPool(it, d->family[i]->pool, 0); if (d->family[i]->commands) d->destroyCommands(it, d->family[i]->commands, 0); free(d->family[i]); }
    pthread_mutex_lock(&tables); for (int i = 0; i < 16; i++) if (devices[i] == d) devices[i] = 0; for (int i = 0; i < atomic_load(&queueCount); i++) if (queues[i].device == d) queues[i] = (Queue){ 0 }; pthread_mutex_unlock(&tables);
    PFN_vkDestroyDevice destroy = d->destroy; free(d->pending); free(d); destroy(it, a);
}

// ---- which calls go through here ----
static const struct { const char *name; void *here; size_t next; } deviceCalls[] = {
#define CALL(name, fn) { name, fn, offsetof(Device, fn) }
    { "vkDestroyDevice", destroyDevice, offsetof(Device, destroy) }, CALL("vkGetDeviceQueue", getQueue), CALL("vkGetDeviceQueue2", getQueue2), CALL("vkQueueSubmit", submit), CALL("vkQueueSubmit2", submit2), CALL("vkQueueSubmit2KHR", submit2), CALL("vkQueuePresentKHR", present), CALL("vkCreateSwapchainKHR", swapchain),
    CALL("vkAcquireNextImageKHR", acquire), CALL("vkAcquireNextImage2KHR", acquire2), CALL("vkWaitForFences", waitFences), CALL("vkWaitSemaphores", waitSemaphores), CALL("vkWaitSemaphoresKHR", waitSemaphores) };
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
