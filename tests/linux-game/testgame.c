// A small stand-in for a native Linux GTA VI build, to test the Lab on Linux without any game files (see build.sh).
// It behaves as the Lab expects a build to: `testgame run <game> --execute`, settings named TESTGAME_*, and in order
//   1. a still start screen that waits for Enter,
//   2. "compiling": the first time, CPU work on three threads while files are written to its shader cache,
//   3. its "world": over 3 GB of video memory, a busy graphics card and a picture that keeps changing. Escape closes it.
// With LTL_HOOK=1 it carries the Lab hook (hook/SPEC.md): its frames, one kind of card work and one CPU job.
// Once a second it logs how many frames it presented (the Lab's own count is checked against that).
//   TESTGAME_DATA_DIR, TESTGAME_CACHE_DIR (else $XDG_CACHE_HOME/testgame), TESTGAME_COMPILE_S (20), TESTGAME_LOAD_MB (card work a frame)
//   TESTGAME_AUTOSTART=1: it does not wait for Enter, for checks without the Lab.
//   TESTGAME_WIDTH, TESTGAME_HEIGHT, TESTGAME_FULLSCREEN=1: its window. TESTGAME_PRESENT: 0 at once, 1 the newest picture only, 2 V-sync.
//   TESTGAME_QUEUES, TESTGAME_RAM_MB: known work on the card's other engines, and PC memory held for it (queues.h).
//   TESTGAME_PASSES=1: its world is drawn as a real game's frame is, in passes (passes.h, with settings of its own).
// `testgame prepare-shaders` makes the shader cache with no window, as a build's warm-up does, and tells how far it is.
//   TESTGAME_CRASH_S: it aborts this long after it started. TESTGAME_GAME_DIR is only named, as every build's is.
//   Faults, to see the Lab notice them: TESTGAME_FREEZE_S: it stops answering this long after it started. TESTGAME_STUCK=1: its
//   start screen never goes away. TESTGAME_FLAT=1: its world is one colour. TESTGAME_LATE_S: it makes shaders again, for 15
//   seconds, this long after it reached its world.
//   It says how many controllers reach it.
//   TESTGAME_REAL=n: it tells the driver of its frames as a game with NVIDIA Reflex does, but only of every n-th picture, as if a
//   frame generator had made the others (NVIDIA cards only).
//   It reads 7952987A/settings.ini in its data folder, as builds do ("key = value", sections and comments passed over), says each option
//   it found and keeps to one of them: frame_rate, frames a second.
//   TESTGAME_CARD: words of the card's name it draws on (else the first card it is told of).
// on-windows.h makes the same program for Windows, so that both systems can be compared with one test (build.sh --windows).
// SDL3 has no headers on this PC, so the few functions used are declared here. SDL_VIDEO_DRIVER picks x11 or wayland.
#ifdef _WIN32
#include "on-windows.h"
#else
#include <fcntl.h>
#include <pthread.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <time.h>
#include <unistd.h>
#include <vulkan/vulkan.h>

typedef struct SDL_Window SDL_Window;
typedef union { uint32_t type; struct { uint32_t type, reserved; uint64_t time; uint32_t window, which, scancode, key; } k; uint8_t room[256]; } Event;
bool SDL_Init(uint32_t); const char *SDL_GetError(void); const char *SDL_GetCurrentVideoDriver(void);
SDL_Window *SDL_CreateWindow(const char *, int, int, uint64_t); bool SDL_SetWindowTitle(SDL_Window *, const char *);
bool SDL_GetWindowSizeInPixels(SDL_Window *, int *, int *); bool SDL_PollEvent(Event *); void SDL_Quit(void);
char const *const *SDL_Vulkan_GetInstanceExtensions(uint32_t *);
bool SDL_InitSubSystem(uint32_t); uint32_t *SDL_GetGamepads(int *); void SDL_free(void *);
bool SDL_Vulkan_CreateSurface(SDL_Window *, VkInstance, const VkAllocationCallbacks *, VkSurfaceKHR *);
enum { QUIT = 0x100, KEY_DOWN = 0x300, FOCUS_GAINED = 0x20E, FOCUS_LOST = 0x20F, ENTER = 40, ESCAPE = 41 };

// The Lab hook's shared memory (hook/SPEC.md).
static char hookName[64];
static void hook_remove(void) { shm_unlink(hookName); }
static void *hook_memory(uint32_t bytes)
{
    snprintf(hookName, sizeof hookName, "/LTL-hook-%d", getpid()); int f = shm_open(hookName, O_CREAT | O_RDWR | O_TRUNC, 0600); if (f < 0) return 0; atexit(hook_remove);
    void *at = ftruncate(f, bytes) ? MAP_FAILED : mmap(0, bytes, PROT_READ | PROT_WRITE, MAP_SHARED, f, 0); close(f); return at == MAP_FAILED ? 0 : at;
}
#endif

#define VK(call) do { VkResult r_ = (call); if (r_ < 0) { fprintf(stderr, "testgame: %s failed: %d\n", #call, r_); exit(3); } } while (0)
#define GB (1024ull * 1024 * 1024)
static const char padding[1200000] = "TESTGAME_GAME_DIR";   // (a build is a big program: the Lab passes over anything under 1 MB)

static double now(void) { struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return t.tv_sec + t.tv_nsec / 1e9; }
static int setting(const char *name, int otherwise) { const char *v = getenv(name); return v && *v ? atoi(v) : otherwise; }

// ---- the settings file beside the saves ----
static int frameRate;
static void settings_read(const char *data)
{
    char f[1000], line[400], key[100], value[200]; snprintf(f, sizeof f, "%s/7952987A/settings.ini", data ? data : "."); FILE *in = data ? fopen(f, "r") : 0; if (!in) { printf("settings: none\n"); return; }
    while (fgets(line, sizeof line, in)) if (line[strspn(line, " \t")] != ';' && sscanf(line, " %99[^= \t] = %199[^\r\n]", key, value) == 2) { printf("settings: %s=%s\n", key, value); if (!strcmp(key, "frame_rate")) frameRate = atoi(value); }
    fclose(in);
}

// ---- "compiling" ----
static volatile bool compiled, stopWork; static bool prepare; static char cache[900]; static int compileSeconds;
static void *burn(void *x) { volatile double d = 1; while (!stopWork) for (int i = 0; i < 100000; i++) d = d * 1.0000001 + 1e-9; return x; }
static void *compile(void *x)
{
    char done[1000]; snprintf(done, sizeof done, "%s/all.done", cache);
    if (access(done, F_OK) == 0) { printf("shaders: all in the cache %s\n", cache); compiled = true; return x; }
    printf("shaders: compiling for %d s into %s\n", compileSeconds, cache);
    pthread_t t[2]; for (int i = 0; i < 2; i++) pthread_create(&t[i], 0, burn, 0);
    static char block[512 * 1024]; for (size_t i = 0; i < sizeof block; i++) block[i] = (char)rand();
    double end = now() + compileSeconds;
    for (int n = 0; now() < end; n++)
    {
        char f[1000]; snprintf(f, sizeof f, "%s/shader-%04d.bin", cache, n);
        FILE *o = fopen(f, "wb"); if (!o) { perror(f); exit(4); } fwrite(block, 1, sizeof block, o); fclose(o);
        if (prepare) printf("shaders: %d of %d\n", n + 1, compileSeconds * 4);
        usleep(250000);
    }
    stopWork = true; for (int i = 0; i < 2; i++) pthread_join(t[i], 0);
    FILE *o = fopen(done, "w"); if (o) fclose(o);
    printf("shaders: done\n"); compiled = true; return x;
}

// ---- the Lab hook (hook/SPEC.md): a block of shared memory, filled four times a second while the Lab reads it ----
static uint8_t *hook;
static void hook_make(void)
{
    if (!getenv("LTL_HOOK") || strcmp(getenv("LTL_HOOK"), "1")) return;
    uint8_t *at = hook_memory(131072); if (!at) { perror("the Lab hook"); return; }
    hook = at; *(uint32_t *)(hook + 8) = 1; *(uint32_t *)(hook + 12) = getpid(); strcpy((char *)hook + 40, "testgame"); memcpy(hook, "LTLHOOK1", 8);
}
static void hook_entry(int i, const char *name, float a, float b, float c, uint16_t kind, uint16_t extra)
{
    uint8_t *e = hook + 4096 + 64 + 80 * i; memset(e, 0, 80); strncpy((char *)e, name, 63); memcpy(e + 64, &a, 4); memcpy(e + 68, &b, 4); memcpy(e + 72, &c, 4); memcpy(e + 76, &kind, 2); memcpy(e + 78, &extra, 2);
}
static void hook_frame(bool making, bool world, double cpuMs)
{
    static double from, last, longest, cpu, cpuLongest; static int frames; if (!hook) return;
    double t = now(), ms = last ? (t - last) * 1000 : 0; last = t; uint64_t tick = (uint64_t)(t * 1000);
    if (tick - *(volatile uint64_t *)(hook + 24) > 1000) { from = 0; return; }   // (nobody reads)
    if (!from) { from = t; frames = 0; longest = cpu = cpuLongest = 0; return; }
    frames++; cpu += cpuMs; if (ms > longest) longest = ms; if (cpuMs > cpuLongest) cpuLongest = cpuMs; if (t - from < 0.25) return;
    volatile uint64_t *seq = (volatile uint64_t *)(hook + 32); *seq += 1; __sync_synchronize();
    bool detail = *(volatile uint32_t *)(hook + 104) == 2; uint8_t *s = hook + 4096; float period = (t - from) * 1000, avg = period / frames, most = longest; uint32_t n = 0, state = (making ? 1 : 0) | (detail && world ? 4 : 0);
    memcpy(s, &period, 4); memcpy(s + 4, &frames, 4); memcpy(s + 8, &frames, 4); memcpy(s + 12, &avg, 4); memcpy(s + 16, &most, 4); memcpy(s + 20, &state, 4);
    hook_entry(n++, "pipelines being made", making ? 1 : 0, 0, 0, 4, 0); if (detail) hook_entry(n++, "record and submit", cpu / frames, 1, cpuLongest, 3, 0);
    memcpy(s + 24, &n, 4); memset(s + 28, 0, 4); *(uint64_t *)(hook + 16) = tick; __sync_synchronize(); *seq += 1;
    from = t; frames = 0; longest = cpu = cpuLongest = 0;
}

// ---- the picture: blocks of colour, still on the start screen, moving in the world ----
#include "passes.h"
#include "queues.h"
static uint32_t mix(uint32_t x) { x ^= x >> 16; x *= 0x45d9f3bu; x ^= x >> 16; x *= 0x45d9f3bu; return x ^ (x >> 16); }
#define SHADES 24
static void draw(VkCommandBuffer c, int w, int h, uint32_t step)
{
    static VkClearRect rects[SHADES][4000]; int count[SHADES] = { 0 }; int size = w / 60 > 8 ? w / 60 : 8;
    for (int y = 0; y < h; y += size) for (int x = 0; x < w; x += size)
    {
        int s = mix((uint32_t)(x / size) * 7919 + (uint32_t)(y / size) * 104729 + step * 31337) % SHADES; if (count[s] >= 4000) continue;
        rects[s][count[s]++] = (VkClearRect){ { { x, y }, { x + size > w ? w - x : size, y + size > h ? h - y : size } }, 0, 1 };
    }
    for (int s = 0; s < SHADES; s++) if (count[s])
    {
        VkClearAttachment a = { VK_IMAGE_ASPECT_COLOR_BIT, 0, { .color.float32 = { (s % 3) / 2.f, (s % 4) / 3.f, (s % 5) / 4.f, 1 } } };
        vkCmdClearAttachments(c, 1, &a, count[s], rects[s]);
    }
}

int main(int argc, char **argv)
{
    setvbuf(stdout, 0, _IOLBF, 0); double began = now();
    bool execute = false; for (int i = 1; i < argc; i++) execute |= !strcmp(argv[i], "--execute");
    if (argc > 1 && !strcmp(argv[1], "--help")) { printf("The Lab's test game\n\nUsage: testgame <COMMAND>\n\nCommands:\n  run              Plays\n  prepare-shaders  Makes every shader now, with no window\n  help             This text\n\nOptions:\n  --execute\n"); return 0; }
    prepare = argc > 1 && !strcmp(argv[1], "prepare-shaders");
    if (!prepare && (argc < 3 || strcmp(argv[1], "run") || !execute)) { fprintf(stderr, "testgame run <game> --execute (setting: %s)\n", padding); return 2; }
    const char *own = getenv("TESTGAME_CACHE_DIR"), *home = getenv("XDG_CACHE_HOME");
    snprintf(cache, sizeof cache, own ? "%s" : "%s/testgame", own ? own : home ? home : "/tmp"); mkdir(cache, 0755);
    if (prepare) { compileSeconds = setting("TESTGAME_COMPILE_S", 10); compile(0); return 0; }
    compileSeconds = setting("TESTGAME_COMPILE_S", 20); int crash = setting("TESTGAME_CRASH_S", 0); VkDeviceSize load = setting("TESTGAME_LOAD_MB", 1500) * 1048576ull;
    printf("testgame: game %s, saves %s\n", argv[2], getenv("TESTGAME_DATA_DIR") ? getenv("TESTGAME_DATA_DIR") : "(none given)");
    settings_read(getenv("TESTGAME_DATA_DIR"));

    if (!SDL_Init(0x20)) { fprintf(stderr, "SDL_Init: %s\n", SDL_GetError()); return 3; }
    SDL_Window *win = SDL_CreateWindow("Test game", setting("TESTGAME_WIDTH", 1280), setting("TESTGAME_HEIGHT", 720), 0x10000000 /* Vulkan */ | (setting("TESTGAME_FULLSCREEN", 0) ? 1 : 0)); if (!win) { fprintf(stderr, "window: %s\n", SDL_GetError()); return 3; }
    printf("window: %s\n", SDL_GetCurrentVideoDriver()); hook_make();
    uint32_t n; const char *const *ext = SDL_Vulkan_GetInstanceExtensions(&n);
    VkInstance inst; VK(vkCreateInstance(&(VkInstanceCreateInfo){ VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO, .pApplicationInfo = &(VkApplicationInfo){ VK_STRUCTURE_TYPE_APPLICATION_INFO, .pApplicationName = "testgame", .apiVersion = VK_API_VERSION_1_3 }, .enabledExtensionCount = n, .ppEnabledExtensionNames = ext }, 0, &inst));
    VkSurfaceKHR surf; if (!SDL_Vulkan_CreateSurface(win, inst, 0, &surf)) { fprintf(stderr, "surface: %s\n", SDL_GetError()); return 3; }
    VkPhysicalDevice gpus[8]; n = 8; VK(vkEnumeratePhysicalDevices(inst, &n, gpus)); if (!n) { fprintf(stderr, "no Vulkan card\n"); return 3; }
    VkPhysicalDevice gpu = gpus[0]; VkPhysicalDeviceProperties props; const char *wanted = getenv("TESTGAME_CARD");
    for (uint32_t i = 0; wanted && i < n; i++) { vkGetPhysicalDeviceProperties(gpus[i], &props); if (strstr(props.deviceName, wanted)) { gpu = gpus[i]; break; } if (i == n - 1) { fprintf(stderr, "no card named %s\n", wanted); return 3; } }
    vkGetPhysicalDeviceProperties(gpu, &props); printf("card: %s (%u offered)\n", props.deviceName, n);
    VkQueueFamilyProperties fams[16]; n = 16; vkGetPhysicalDeviceQueueFamilyProperties(gpu, &n, fams); uint32_t fam = 0; while (fam < n && !(fams[fam].queueFlags & VK_QUEUE_GRAPHICS_BIT)) fam++;
    int beside = setting("TESTGAME_QUEUES", 0); if (beside && !side_families(fams, n)) { printf("this card has no engines beside the drawing one\n"); beside = 0; }
    float one = 1; VkDevice dev; VkQueue q; bool passes = setting("TESTGAME_PASSES", 0), rays = false;
    if (passes) { static VkExtensionProperties has[1024]; uint32_t k = 1024; vkEnumerateDeviceExtensionProperties(gpu, 0, &k, has); for (uint32_t i = 0; i < k; i++) if (!strcmp(has[i].extensionName, "VK_KHR_acceleration_structure")) rays = true; }
    int real = setting("TESTGAME_REAL", 0); const char *dev_ext[6] = { "VK_KHR_swapchain" }; uint32_t exts = 1;
    if (rays) dev_ext[exts++] = "VK_KHR_acceleration_structure", dev_ext[exts++] = "VK_KHR_deferred_host_operations";
    if (real) dev_ext[exts++] = "VK_NV_low_latency2";
    VkPhysicalDeviceAccelerationStructureFeaturesKHR fas = { VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_ACCELERATION_STRUCTURE_FEATURES_KHR, .accelerationStructure = 1 }; VkPhysicalDeviceVulkan12Features f12 = { VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES, rays ? &fas : 0, .bufferDeviceAddress = passes, .hostQueryReset = beside != 0 };
    VkPhysicalDeviceVulkan13Features f13 = { VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_3_FEATURES, passes || beside ? &f12 : 0, .dynamicRendering = 1, .synchronization2 = 1 };
    VK(vkCreateDevice(gpu, &(VkDeviceCreateInfo){ VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO, &f13, .queueCreateInfoCount = beside ? 3 : 1, .pQueueCreateInfos = (VkDeviceQueueCreateInfo[]){ { VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO, .queueFamilyIndex = fam, .queueCount = 1, .pQueuePriorities = &one }, { VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO, .queueFamilyIndex = side[0].family, .queueCount = 1, .pQueuePriorities = &one }, { VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO, .queueFamilyIndex = side[1].family, .queueCount = 1, .pQueuePriorities = &one } }, .enabledExtensionCount = exts, .ppEnabledExtensionNames = dev_ext, .pEnabledFeatures = &(VkPhysicalDeviceFeatures){ .shaderInt64 = passes } }, 0, &dev));
    vkGetDeviceQueue(dev, fam, 0, &q); if (beside) side_make(gpu, dev, beside * 1048576ull); if (setting("TESTGAME_RAM_MB", 0)) side_memory(gpu, dev, setting("TESTGAME_RAM_MB", 0) * 1048576ull, true);
    PFN_vkSetLatencyMarkerNV mark = real ? (PFN_vkSetLatencyMarkerNV)vkGetDeviceProcAddr(dev, "vkSetLatencyMarkerNV") : 0;
#define MARK(what) if (mark && total % real == 0) mark(dev, chain, &(VkSetLatencyMarkerInfoNV){ VK_STRUCTURE_TYPE_SET_LATENCY_MARKER_INFO_NV, 0, total / real, VK_LATENCY_MARKER_##what##_NV })
    VkCommandPool pool; VK(vkCreateCommandPool(dev, &(VkCommandPoolCreateInfo){ VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, .flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT, .queueFamilyIndex = fam }, 0, &pool));
    enum { FLIGHT = 2 }; VkCommandBuffer cmd[FLIGHT]; VkFence fence[FLIGHT]; VkSemaphore got[FLIGHT], drawn[16]; VkSemaphoreCreateInfo si = { VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO };
    VK(vkAllocateCommandBuffers(dev, &(VkCommandBufferAllocateInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, .commandPool = pool, .commandBufferCount = FLIGHT }, cmd));
    for (int i = 0; i < FLIGHT; i++) { VK(vkCreateFence(dev, &(VkFenceCreateInfo){ VK_STRUCTURE_TYPE_FENCE_CREATE_INFO, .flags = VK_FENCE_CREATE_SIGNALED_BIT }, 0, &fence[i])); VK(vkCreateSemaphore(dev, &si, 0, &got[i])); }
    for (int i = 0; i < 16; i++) VK(vkCreateSemaphore(dev, &si, 0, &drawn[i]));

    VkSwapchainKHR chain = 0; VkImage images[16]; VkImageView views[16] = { 0 }; int w = 0, h = 0; bool rebuild = true, started = false, world = false, quit = false; VkBuffer big = 0;
    double second = now(); int frames = 0; long total = 0; pthread_t work;
    if (setting("TESTGAME_AUTOSTART", 0)) { started = true; pthread_create(&work, 0, compile, 0); }
    int freeze = setting("TESTGAME_FREEZE_S", 0), late = setting("TESTGAME_LATE_S", 0), lateFile = 0; bool stuck = setting("TESTGAME_STUCK", 0), flat = setting("TESTGAME_FLAT", 0); double worldAt = 0, lateNext = 0;
    int pads = 0; if (SDL_InitSubSystem(0x2000 /* gamepads */)) SDL_free(SDL_GetGamepads(&pads)); printf("controllers: %d\n", pads);
    for (int f = 0; !quit; f = (f + 1) % FLIGHT)
    {
        if (freeze && now() - began > freeze) { printf("frozen: asked for with TESTGAME_FREEZE_S\n"); for (;;) pause(); }
        if (late && world && now() - worldAt > late && now() - worldAt < late + 15 && now() > lateNext)
        {
            char name[1000]; snprintf(name, sizeof name, "%s/late-%03d.bin", cache, lateFile++); static char block[3 << 20]; for (size_t i = 0; i < sizeof block; i += 7) block[i] = (char)rand();
            FILE *o = fopen(name, "wb"); if (o) { fwrite(block, 1, sizeof block, o); fclose(o); } lateNext = now() + .25;
        }
        for (Event e; SDL_PollEvent(&e);)
        {
            if (e.type == QUIT) quit = true;
            if (e.type == FOCUS_GAINED || e.type == FOCUS_LOST) printf("keyboard: %s at %.1f s\n", e.type == FOCUS_GAINED ? "here" : "gone", now() - began);
            if (e.type != KEY_DOWN) continue;
            printf("key %u at %.1f s\n", e.k.scancode, now() - began);
            if (e.k.scancode == ESCAPE) quit = true;
            if (e.k.scancode == ENTER && !started && !stuck) { started = true; pthread_create(&work, 0, compile, 0); }
        }
        if (crash && now() - began > crash) { fprintf(stderr, "testgame: panicked at 'crash asked for with TESTGAME_CRASH_S'\n"); abort(); }
        if (compiled && !world)
        {
            world = true; worldAt = now(); VkDeviceSize size = 3300ull * 1048576; VkMemoryRequirements need; VkPhysicalDeviceMemoryProperties mem; vkGetPhysicalDeviceMemoryProperties(gpu, &mem);
            VK(vkCreateBuffer(dev, &(VkBufferCreateInfo){ VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, .size = size, .usage = VK_BUFFER_USAGE_TRANSFER_DST_BIT }, 0, &big)); vkGetBufferMemoryRequirements(dev, big, &need);
            uint32_t t = 0; while (!((need.memoryTypeBits >> t & 1) && (mem.memoryTypes[t].propertyFlags & VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT))) t++;
            VkDeviceMemory m; VK(vkAllocateMemory(dev, &(VkMemoryAllocateInfo){ VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, .allocationSize = need.size, .memoryTypeIndex = t }, 0, &m)); VK(vkBindBufferMemory(dev, big, m, 0));
            if (passes) pass_make(gpu, dev, rays);
            printf("in the world at %.1f s\n", now() - began);
        }
        VK(vkWaitForFences(dev, 1, &fence[f], 1, UINT64_MAX));
        if (rebuild)
        {
            vkDeviceWaitIdle(dev); VkSurfaceCapabilitiesKHR cap; VK(vkGetPhysicalDeviceSurfaceCapabilitiesKHR(gpu, surf, &cap)); SDL_GetWindowSizeInPixels(win, &w, &h);
            if (cap.currentExtent.width != UINT32_MAX) { w = cap.currentExtent.width; h = cap.currentExtent.height; }
            VkPresentModeKHR modes[8], mode = VK_PRESENT_MODE_FIFO_KHR; n = 8; vkGetPhysicalDeviceSurfacePresentModesKHR(gpu, surf, &n, modes);
            for (uint32_t i = 0; i < n; i++) if (modes[i] == VK_PRESENT_MODE_IMMEDIATE_KHR || (modes[i] == VK_PRESENT_MODE_MAILBOX_KHR && mode != VK_PRESENT_MODE_IMMEDIATE_KHR)) mode = modes[i];
            if (setting("TESTGAME_PRESENT", -1) >= 0) mode = setting("TESTGAME_PRESENT", 0);   // (Vulkan's numbers: 0 immediate, 1 mailbox, 2 V-sync)
            VkSwapchainKHR old = chain; uint32_t want = cap.minImageCount + 1; if (cap.maxImageCount && want > cap.maxImageCount) want = cap.maxImageCount;
            VK(vkCreateSwapchainKHR(dev, &(VkSwapchainCreateInfoKHR){ VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR, .surface = surf, .minImageCount = want, .imageFormat = VK_FORMAT_B8G8R8A8_UNORM, .imageExtent = { w, h }, .imageArrayLayers = 1, .imageUsage = VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT, .preTransform = cap.currentTransform, .compositeAlpha = VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR, .presentMode = mode, .clipped = 1, .oldSwapchain = old }, 0, &chain));
            for (int i = 0; i < 16; i++) if (views[i]) { vkDestroyImageView(dev, views[i], 0); views[i] = 0; } if (old) vkDestroySwapchainKHR(dev, old, 0);
            n = 16; VK(vkGetSwapchainImagesKHR(dev, chain, &n, images));
            for (uint32_t i = 0; i < n; i++) VK(vkCreateImageView(dev, &(VkImageViewCreateInfo){ VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO, .image = images[i], .viewType = VK_IMAGE_VIEW_TYPE_2D, .format = VK_FORMAT_B8G8R8A8_UNORM, .subresourceRange = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 } }, 0, &views[i]));
            printf("picture: %dx%d, present mode %d\n", w, h, mode); rebuild = false;
        }
        uint32_t at; VkResult r = vkAcquireNextImageKHR(dev, chain, UINT64_MAX, got[f], 0, &at);
        if (r == VK_ERROR_OUT_OF_DATE_KHR) { rebuild = true; continue; } VK(r);
        MARK(SIMULATION_START); MARK(INPUT_SAMPLE); double work0 = now(); VK(vkResetFences(dev, 1, &fence[f])); VK(vkBeginCommandBuffer(cmd[f], &(VkCommandBufferBeginInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO }));
        if (world) for (VkDeviceSize left = load; left; ) { VkDeviceSize part = left < 3 * GB ? left : 3 * GB; vkCmdFillBuffer(cmd[f], big, 0, part & ~3ull, (uint32_t)total); left -= part; }
        if (P.on) pass_frame(cmd[f], now() - began);
        VkImageMemoryBarrier2 b = { VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER_2, .srcStageMask = VK_PIPELINE_STAGE_2_COLOR_ATTACHMENT_OUTPUT_BIT, .dstStageMask = VK_PIPELINE_STAGE_2_COLOR_ATTACHMENT_OUTPUT_BIT, .dstAccessMask = VK_ACCESS_2_COLOR_ATTACHMENT_WRITE_BIT, .newLayout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL, .image = images[at], .subresourceRange = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 } };
        VkDependencyInfo d = { VK_STRUCTURE_TYPE_DEPENDENCY_INFO, .imageMemoryBarrierCount = 1, .pImageMemoryBarriers = &b }; vkCmdPipelineBarrier2(cmd[f], &d);
        vkCmdBeginRendering(cmd[f], &(VkRenderingInfo){ VK_STRUCTURE_TYPE_RENDERING_INFO, .renderArea = { { 0, 0 }, { w, h } }, .layerCount = 1, .colorAttachmentCount = 1, .pColorAttachments = &(VkRenderingAttachmentInfo){ VK_STRUCTURE_TYPE_RENDERING_ATTACHMENT_INFO, .imageView = views[at], .imageLayout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL, .loadOp = VK_ATTACHMENT_LOAD_OP_CLEAR, .storeOp = VK_ATTACHMENT_STORE_OP_STORE } });
        if (!flat || !world) draw(cmd[f], w, h, world ? 1 + (uint32_t)((now() - began) * 4) : 0); vkCmdEndRendering(cmd[f]);
        b.srcAccessMask = VK_ACCESS_2_COLOR_ATTACHMENT_WRITE_BIT; b.dstStageMask = VK_PIPELINE_STAGE_2_NONE; b.dstAccessMask = 0; b.oldLayout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL; b.newLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR; vkCmdPipelineBarrier2(cmd[f], &d);
        VK(vkEndCommandBuffer(cmd[f])); VkPipelineStageFlags stage = VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT;
        if (beside && world) side_frame(dev, f);
        VK(vkQueueSubmit(q, 1, &(VkSubmitInfo){ VK_STRUCTURE_TYPE_SUBMIT_INFO, .waitSemaphoreCount = 1, .pWaitSemaphores = &got[f], .pWaitDstStageMask = &stage, .commandBufferCount = 1, .pCommandBuffers = &cmd[f], .signalSemaphoreCount = 1, .pSignalSemaphores = &drawn[at] }, fence[f]));
        MARK(PRESENT_START); double cpuMs = (now() - work0) * 1000; r = vkQueuePresentKHR(q, &(VkPresentInfoKHR){ VK_STRUCTURE_TYPE_PRESENT_INFO_KHR, .waitSemaphoreCount = 1, .pWaitSemaphores = &drawn[at], .swapchainCount = 1, .pSwapchains = &chain, .pImageIndices = &at });
        if (r == VK_ERROR_OUT_OF_DATE_KHR || r == VK_SUBOPTIMAL_KHR) rebuild = true; else VK(r);
        hook_frame(started && !compiled, world, cpuMs); frames++; total++; if (!world) usleep(15000);   // (the start screen is no work for the card)
        static double due; if (frameRate > 0) { double left = due - now(); if (left > 0) usleep((useconds_t)(left * 1e6)); due = (left > -.1 ? due : now()) + 1. / frameRate; }
        double t = now();
        if (t - second >= 1) { struct timespec utc; clock_gettime(CLOCK_REALTIME, &utc); printf("frames %d in %.4f s, utc %lld.%03ld\n", frames, t - second, (long long)utc.tv_sec, (long)(utc.tv_nsec / 1000000)); second = t; frames = 0; }
    }
    // The driver's own threads end here, not while the program goes away. The window's pictures and its surface go first: the driver still talks to the X server for them,
    // and SDL_Quit closes that line (the driver then used it after its end, and the program was aborted as it closed).
    vkDeviceWaitIdle(dev); for (int i = 0; i < 16; i++) if (views[i]) vkDestroyImageView(dev, views[i], 0);
    vkDestroySwapchainKHR(dev, chain, 0); vkDestroyDevice(dev, 0); vkDestroySurfaceKHR(inst, surf, 0); vkDestroyInstance(inst, 0);
    printf("closed after %.1f s, %ld frames\n", now() - began, total); SDL_Quit(); return 0;
}
