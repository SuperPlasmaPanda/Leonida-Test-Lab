// The Lab's card timer on Linux: a Vulkan layer that times the graphics card's work in any build, with nothing changed
// in the build. The counterpart of timer/cardtimer.cpp (Direct3D 12, Windows), with the same rules and the same names:
//
// While the Lab reads it in detail (level 2), on one frame in four, it puts a time stamp into the game's command buffers
// wherever the work changes kind: another set of render targets ("draws 1712x960, 6 targets and depth"), compute, copies.
// The stamps are read back after the card ran them and summed; four times a second the sums go to a block of shared
// memory, /dev/shm/LTL-timer-<pid>, laid out as the Lab hook's (hook/SPEC.md), which the Lab already reads.
// It also counts what needs no stamps: shaders built, memory by kind, waits, ray tracing, stutters and what was in them.
//
// When the card is lost, it writes where the card was (the file named by LTL_GPU_CRASH). For that every command buffer
// notes on the card itself which step it began and which it finished (VK_AMD_buffer_marker, which NVIDIA's driver has
// too), and the driver is asked for the address that failed (VK_EXT_device_fault). LTL_DRED=0 leaves this out.
#ifndef _GNU_SOURCE
#define _GNU_SOURCE
#endif
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan.h>
#include <vulkan/vk_layer.h>
#include <algorithm>
#include <atomic>
#include <cmath>
#include <csignal>
#include <cstdarg>
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <ctime>
#include <deque>
#include <dlfcn.h>
#include <fcntl.h>
#include <link.h>
#include <memory>
#include <mutex>
#include <pthread.h>
#include <shared_mutex>
#include <string>
#include <sys/mman.h>
#include <sys/random.h>
#include <sys/syscall.h>
#include <unistd.h>
#include <unordered_map>
#include <vector>

// The C++ library is built into this file, so that a game's own copy never matters; its start asks for three calls that only
// newer systems have. They are answered here, or this layer would not load on Ubuntu 22.04, SteamOS 3.5 or Debian 12.
// (nothing here throws: the unwinder, the only user of _dl_find_object, never runs)
#define OLDER extern "C" __attribute__((visibility("hidden"), used))
OLDER unsigned long __isoc23_strtoul(const char* s, char** end, int base) { static auto real = (unsigned long (*)(const char*, char**, int))dlsym(RTLD_DEFAULT, "strtoul"); return real(s, end, base); }
OLDER int _dl_find_object(void*, struct dl_find_object*) { return -1; }
OLDER uint32_t arc4random(void) { uint32_t x = 0; if (getrandom(&x, sizeof x, 0) != sizeof x) abort(); return x; }

#define EXPORT extern "C" __attribute__((visibility("default")))

namespace {

// ---- the block (as hook/SPEC.md) ----
constexpr size_t SIZE = 131072, PID_AT = 12, WRITER_AT = 16, READER_AT = 24, SEQ_AT = 32, BUILD_AT = 40, LEVEL_AT = 104;
constexpr size_t SNAP_AT = 4096, ENTRIES_AT = SNAP_AT + 64, ENTRY = 80, NAME = 64, MAX_ENTRIES = 1024;
constexpr uint16_t PHASE = 1, WORK = 2, JOB = 3, PLOT = 4, NO_PHASE = 0xFFFF;
// The Lab hook's Linux half, when the Lab's flight add-on is in the game too (tools/ltl-route-bench/linux_host.cpp,
// LTL_PHASES=1): the game's render phases, timed on the CPU as the title records them, and its own frames. Found by name.
struct LtlPhase { uint32_t id, calls; uint64_t ns, longest; };
using PhasesTake = int (*)(LtlPhase*, int, uint64_t*); using PhasesLevel = void (*)(int); using PhaseName = const char* (*)(uint32_t); using PhaseNow = uint32_t (*)();
PhasesTake g_phasesTake = nullptr; PhasesLevel g_phasesLevel = nullptr; PhaseName g_phaseName = nullptr;
// The phase the title is recording on this thread now (0xFFFFFFFF: none): the card's work recorded in it is its phase's.
PhaseNow g_phaseNow = nullptr; std::atomic<uint64_t> g_phaseMarks{0};
constexpr size_t MSGS_AT = ENTRIES_AT + ENTRY * MAX_ENTRIES, MSG = 128, MAX_MSGS = 64;
constexpr uint64_t STALE_MS = 1000, PUBLISH_MS = 250, SAMPLE_EVERY = 4;

double NowMs() { timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return t.tv_sec * 1e3 + t.tv_nsec / 1e6; }
double g_startMs = 0;
uint8_t* g_block = nullptr; char g_blockName[64];
std::atomic<int> g_level{0};          // 0 not read, 1 frames, 2 detail (kept by the publishing thread)
std::atomic<uint64_t> g_frame{0};     // presents so far
std::atomic<bool> g_sampled{true};    // the frame going on now is timed
std::atomic<uint64_t> g_begun{0}, g_stamped{0}, g_landed{0}, g_sent{0};   // (for the log)
FILE* g_log = nullptr; std::mutex g_logLock;

__attribute__((format(printf, 1, 2))) void Log(const char* fmt, ...)
{
    if (!g_log) return;
    std::lock_guard<std::mutex> l(g_logLock);
    va_list a; va_start(a, fmt); vfprintf(g_log, fmt, a); va_end(a); fputc('\n', g_log); fflush(g_log);
}
__attribute__((format(printf, 1, 2))) std::string Text(const char* fmt, ...)
{
    char b[600]; va_list a; va_start(a, fmt); vsnprintf(b, sizeof b, fmt, a); va_end(a); return b;
}

// (Everything kept in lists here is made once and never let go: at the game's end the driver's threads and this one still use it.)

// Messages for the Lab (the block's message list): stutters and their causes, the card's crash.
std::mutex g_msgLock; auto& g_msgs = *new std::deque<std::pair<uint64_t, std::string>>;
void Say(const std::string& m)
{
    Log("%s", m.c_str());
    std::lock_guard<std::mutex> l(g_msgLock);
    g_msgs.push_back({(uint64_t)(NowMs() - g_startMs), m}); while (g_msgs.size() > MAX_MSGS) g_msgs.pop_front();
}

// ---- what is gathered between publishes ----
struct Acc { double ms = 0, longest = 0; uint64_t n = 0; };
struct Sums
{
    uint64_t presents = 0, sampled = 0, intervals = 0; double frameMsSum = 0, frameMsMax = 0;
    std::unordered_map<std::string, Acc> works; std::unordered_map<uint32_t, Acc> phases[2];   // (phases: by queue, 0 graphics, 1 compute)
};
std::mutex g_sumsLock; auto& g_sums = *new Sums; double g_lastPresent = 0;

struct Counts { std::atomic<uint64_t> pipelines{0}, pipelineUs{0}, madeBytes{0}, waitUs{0}, otherWaitUs{0}, submitUs{0}, presentUs{0}, rays{0}, builds{0}; };
Counts g_fr;   // the frame going on now (taken at each present)
Counts g_pd;   // since the last publish
std::atomic<uint64_t> g_pipelineLongestUs{0};
std::atomic<long> g_presentTid{0};   // (the thread that shows frames: its waits hold the frame back; other threads' waits may not)
long Tid() { static thread_local long t = syscall(SYS_gettid); return t; }
void Add(std::atomic<uint64_t> Counts::* m, uint64_t v) { (g_fr.*m).fetch_add(v, std::memory_order_relaxed); (g_pd.*m).fetch_add(v, std::memory_order_relaxed); }
uint64_t Take(Counts& c, std::atomic<uint64_t> Counts::* m) { return (c.*m).exchange(0, std::memory_order_relaxed); }
void Waited(double ms) { Add(Tid() == g_presentTid.load(std::memory_order_relaxed) ? &Counts::waitUs : &Counts::otherWaitUs, (uint64_t)(ms * 1000)); }

// Names of kinds of work: an index each (command buffers keep indexes, not strings).
std::mutex g_namesLock; auto& g_names = *new std::vector<std::string>; auto& g_nameIdx = *new std::unordered_map<std::string, uint32_t>;
uint32_t NameIdx(const std::string& s)
{
    std::lock_guard<std::mutex> l(g_namesLock);
    auto it = g_nameIdx.find(s); if (it != g_nameIdx.end()) return it->second;
    uint32_t i = (uint32_t)g_names.size(); g_names.push_back(s); g_nameIdx.emplace(s, i); return i;
}
std::string NameOf(uint32_t i) { std::lock_guard<std::mutex> l(g_namesLock); return i < g_names.size() ? g_names[i] : std::string("?"); }
constexpr uint32_t NONE = UINT32_MAX, END = UINT32_MAX - 1;
uint32_t g_keyStart, g_keyCompute, g_keyCopies, g_keyFills, g_keyRays, g_keyBuilds, g_keyDriver, g_keyLists;

// ---- the driver's calls this layer uses or sits in front of ----
#define DEVICE_CALLS(X) \
    X(DestroyDevice) X(GetDeviceQueue) X(GetDeviceQueue2) X(QueueSubmit) X(QueueSubmit2) X(QueuePresentKHR) X(QueueWaitIdle) X(DeviceWaitIdle) X(WaitForFences) X(WaitSemaphores) X(GetFenceStatus) \
    X(AcquireNextImageKHR) X(AcquireNextImage2KHR) X(CreateSwapchainKHR) X(GetSwapchainImagesKHR) \
    X(CreateCommandPool) X(DestroyCommandPool) X(ResetCommandPool) X(AllocateCommandBuffers) X(FreeCommandBuffers) X(BeginCommandBuffer) X(EndCommandBuffer) X(ResetCommandBuffer) \
    X(CreateGraphicsPipelines) X(CreateComputePipelines) X(CreateRayTracingPipelinesKHR) X(CreateShadersEXT) \
    X(CreateImage) X(DestroyImage) X(CreateBuffer) X(DestroyBuffer) X(CreateImageView) X(DestroyImageView) X(CreateRenderPass) X(CreateRenderPass2) X(DestroyRenderPass) X(CreateFramebuffer) X(DestroyFramebuffer) \
    X(BindBufferMemory) X(BindBufferMemory2) X(BindImageMemory) X(BindImageMemory2) X(AllocateMemory) X(FreeMemory) \
    X(CmdBeginRenderPass) X(CmdBeginRenderPass2) X(CmdNextSubpass) X(CmdNextSubpass2) X(CmdEndRenderPass) X(CmdEndRenderPass2) X(CmdBeginRendering) X(CmdEndRendering) \
    X(CmdDraw) X(CmdDrawIndexed) X(CmdDrawIndirect) X(CmdDrawIndexedIndirect) X(CmdDrawIndirectCount) X(CmdDrawIndexedIndirectCount) X(CmdDrawMeshTasksEXT) X(CmdDrawMeshTasksIndirectEXT) X(CmdDrawMeshTasksIndirectCountEXT) X(CmdClearAttachments) \
    X(CmdDispatch) X(CmdDispatchBase) X(CmdDispatchIndirect) X(CmdCuLaunchKernelNVX) X(CmdExecuteCommands) \
    X(CmdCopyBuffer) X(CmdCopyBuffer2) X(CmdCopyImage) X(CmdCopyImage2) X(CmdCopyBufferToImage) X(CmdCopyBufferToImage2) X(CmdCopyImageToBuffer) X(CmdCopyImageToBuffer2) X(CmdBlitImage) X(CmdBlitImage2) X(CmdResolveImage) X(CmdResolveImage2) \
    X(CmdFillBuffer) X(CmdUpdateBuffer) X(CmdClearColorImage) X(CmdClearDepthStencilImage) \
    X(CmdBeginDebugUtilsLabelEXT) X(CmdEndDebugUtilsLabelEXT) X(CmdTraceRaysKHR) X(CmdTraceRaysIndirectKHR) X(CmdTraceRaysIndirect2KHR) X(CmdBuildAccelerationStructuresKHR) X(CmdBuildAccelerationStructuresIndirectKHR)
// (used, not sat in front of)
#define OWN_CALLS(X) X(CreateQueryPool) X(DestroyQueryPool) X(GetQueryPoolResults) X(ResetQueryPool) X(CmdResetQueryPool) X(CmdWriteTimestamp) X(CmdWriteBufferMarkerAMD) \
    X(GetImageMemoryRequirements) X(GetBufferMemoryRequirements) X(MapMemory) X(GetDeviceFaultInfoEXT)

constexpr uint32_t CHUNK = 256, CHUNKS = 1024, CRUMBS = 16384;
struct Rec;
struct Flight { std::shared_ptr<Rec> rec; double sentMs; };
struct Crumb { std::atomic<uint32_t> began, ended; };   // written by the card: the step a command buffer began, and the one it finished
struct Trail { uint64_t serial = 0; VkCommandBuffer cmd = VK_NULL_HANDLE; bool sent = false; uint64_t frame = 0; std::vector<uint32_t> steps; };
struct Dev
{
    void* key; VkDevice it; VkPhysicalDevice card; PFN_vkGetDeviceProcAddr next; double period = 0; VkPhysicalDeviceMemoryProperties memory{}; std::vector<VkQueueFamilyProperties> families; char cardName[256];
#define X(n) PFN_vk##n n = nullptr;
    DEVICE_CALLS(X) OWN_CALLS(X)
#undef X
    bool stamps = false, faults = false; std::mutex poolLock; VkQueryPool pool = VK_NULL_HANDLE; bool poolFailed = false; std::atomic<uint8_t> chunkBusy[CHUNKS]{}; std::atomic<uint32_t> nextChunk{0};
    std::mutex flightLock; std::unordered_map<VkQueue, std::deque<Flight>> flights; std::unordered_map<VkQueue, std::string> lastDraw; std::unordered_map<VkQueue, uint32_t> queues;
    // the crash trail: a slot for each of the last command buffers begun
    VkBuffer crumbBuffer = VK_NULL_HANDLE; VkDeviceMemory crumbMemory = VK_NULL_HANDLE; Crumb* crumbs = nullptr; std::vector<Trail> trails; std::atomic<uint64_t> nextTrail{0}; std::atomic<bool> lost{false};
};
std::shared_mutex g_devsLock; Dev* g_devs[16]; std::atomic<int> g_devCount{0};
void* KeyOf(const void* handle) { return *(void* const*)handle; }
Dev* DevOf(const void* handle) { void* k = KeyOf(handle); for (int i = 0, n = g_devCount.load(std::memory_order_acquire); i < n; i++) if (g_devs[i] && g_devs[i]->key == k) return g_devs[i]; return nullptr; }

// ---- time stamps: one pool of queries, handed out in chunks ----
int TakeChunk(Dev* d)
{
    if (!d->pool)
    {
        std::lock_guard<std::mutex> l(d->poolLock);
        if (!d->pool && !d->poolFailed)
        {
            VkQueryPoolCreateInfo q{}; q.sType = VK_STRUCTURE_TYPE_QUERY_POOL_CREATE_INFO; q.queryType = VK_QUERY_TYPE_TIMESTAMP; q.queryCount = CHUNK * CHUNKS;
            VkQueryPool p = VK_NULL_HANDLE; if (d->CreateQueryPool(d->it, &q, nullptr, &p)) { d->poolFailed = true; Log("no room for time stamps"); } else { d->pool = p; Log("time stamps ready: %u in %u chunks", CHUNK * CHUNKS, CHUNKS); }
        }
        if (d->poolFailed) return -1;
    }
    for (int tries = 0; tries < 64; tries++)
    {
        uint32_t c = d->nextChunk.fetch_add(1) % CHUNKS; uint8_t z = 0;
        if (d->chunkBusy[c].compare_exchange_strong(z, 1)) { d->ResetQueryPool(d->it, d->pool, c * CHUNK, CHUNK); return (int)c; }
    }
    return -1;   // all in use: this command buffer goes untimed
}

// ---- one recording of a command buffer ----
struct Chunk { int idx; uint32_t used; };
struct Rec   // (kept until its stamps are read and, where the game may send it again, until it is recorded anew)
{
    Dev* d; uint64_t frame = 0; bool compute = false, again = false; std::atomic<bool> sent{false}; std::vector<Chunk> chunks; std::vector<uint32_t> marks, phases;   // mark i: the work from stamp i to i+1, recorded in phases[i]
    ~Rec() { for (auto& c : chunks) d->chunkBusy[c.idx].store(0); }
};
struct Cmd
{
    Dev* d; VkCommandBuffer it; VkCommandPool pool; uint32_t family; bool primary, compute, canStamp;
    std::shared_ptr<Rec> rec; uint32_t key = NONE, phase = NONE;            // the kind of work now (of the stamps), and the game's phase it is recorded in
    int targets = 0; uint32_t w = 0, h = 0; bool depth = false, inside = false, quiet = false; uint32_t targetsKey = NONE;   // what it draws into now. quiet: nothing may be written here now (several views at once, or a pass made of other lists)
    VkRenderPass pass = VK_NULL_HANDLE; uint32_t subpass = 0;
    Trail* trail = nullptr; uint32_t slot = 0, step = 0, stepKey = NONE;
    std::vector<uint32_t> labels;   // the game's own names for the work now (its debug labels), the innermost last; NONE: one whose name was not taken
    uint32_t Label() const { for (size_t i = labels.size(); i-- > 0;) if (labels[i] != NONE) return labels[i]; return NONE; }
};
std::shared_mutex g_cmdsLock; auto& g_cmds = *new std::unordered_map<VkCommandBuffer, std::unique_ptr<Cmd>>; std::atomic<uint64_t> g_cmdsGen{1};
Cmd* CmdOf(VkCommandBuffer c)
{
    static thread_local VkCommandBuffer last = VK_NULL_HANDLE; static thread_local Cmd* lastCmd = nullptr; static thread_local uint64_t gen = 0;
    uint64_t g = g_cmdsGen.load(std::memory_order_acquire); if (last == c && gen == g) return lastCmd;
    std::shared_lock<std::shared_mutex> l(g_cmdsLock); auto it = g_cmds.find(c); lastCmd = it == g_cmds.end() ? nullptr : it->second.get(); last = c; gen = g; return lastCmd;
}

// A time stamp now: the start of work of kind `key`.
void Stamp(Cmd* m, uint32_t key)
{
    Rec* r = m->rec.get(); if (!r || m->quiet) return; const uint32_t phase = g_phaseNow ? g_phaseNow() : NONE; if (m->key == key && m->phase == phase) return;
    if (r->chunks.empty() || r->chunks.back().used >= (key == END ? CHUNK : CHUNK - 1))   // (the last place is the end's: without it the last kind's time would be lost)
    {
        if (r->chunks.size() >= (r->again ? 1u : 8u)) return;   // (a very long one: the rest is the last kind's)
        int c = TakeChunk(m->d); if (c < 0) return;
        if (r->again) m->d->CmdResetQueryPool(m->it, m->d->pool, (uint32_t)c * CHUNK, CHUNK);   // (it may be sent several times: each time begins with fresh stamps)
        r->chunks.push_back({c, 0});
    }
    auto& c = r->chunks.back();
    m->d->CmdWriteTimestamp(m->it, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, m->d->pool, (uint32_t)c.idx * CHUNK + c.used); c.used++;
    r->marks.push_back(key); r->phases.push_back(phase); m->key = key; m->phase = phase; if (phase != NONE) g_phaseMarks.fetch_add(1, std::memory_order_relaxed);
}
// The crash trail: "step n begins" once the card's front reads it, "the one before is finished" once all work before it is done.
void Step(Cmd* m, uint32_t key)
{
    if (!m->trail || m->stepKey == key || m->quiet) return;
    m->stepKey = key; m->trail->steps.push_back(key); m->step++; Dev* d = m->d;
    d->CmdWriteBufferMarkerAMD(m->it, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, d->crumbBuffer, m->slot * sizeof(Crumb) + 4, m->step - 1);
    d->CmdWriteBufferMarkerAMD(m->it, VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT, d->crumbBuffer, m->slot * sizeof(Crumb), m->step);
}
inline void Mark(Cmd* m, uint32_t key) { if (uint32_t l = m->Label(); l != NONE) key = l; if (m->trail) Step(m, key); if (m->rec) Stamp(m, key); }   // (inside a label of the game's: the work is the label's)

uint32_t TargetsKey(Cmd* m)
{
    if (m->targetsKey != NONE) return m->targetsKey;
    std::string s = !m->w ? "draws, no target" : m->targets == 0 ? Text("draws %ux%u, depth only", m->w, m->h) : Text("draws %ux%u, %d target%s%s", m->w, m->h, m->targets, m->targets == 1 ? "" : "s", m->depth ? " and depth" : "");
    return m->targetsKey = NameIdx(s);
}

// ---- pictures, views and passes: what is drawn into, and how much memory each kind takes ----
enum { K_TEX, K_TARGETS, K_RAY, K_BUF, K_STAGE, K_N };
const char* kKind[K_N] = { "video memory: textures", "video memory: render targets", "video memory: ray tracing", "video memory: buffers", "memory: upload and read-back" };
std::atomic<int64_t> g_kindBytes[K_N]; std::atomic<int64_t> g_poolBytes{0};
struct Picture { uint32_t w, h; int kind; uint64_t bytes; bool bound; int as; };
struct Buffer { int kind; uint64_t bytes; bool bound; int as; };
struct Size { uint32_t w, h; };
struct PassInfo { struct Sub { int targets; bool depth; }; std::vector<Sub> subs; bool views = false; };
struct Memory { uint64_t bytes; bool cpu; };
std::shared_mutex g_thingsLock;
auto& g_images = *new std::unordered_map<VkImage, Picture>; auto& g_buffers = *new std::unordered_map<VkBuffer, Buffer>; auto& g_views = *new std::unordered_map<VkImageView, Size>; auto& g_passes = *new std::unordered_map<VkRenderPass, PassInfo>; auto& g_frames = *new std::unordered_map<VkFramebuffer, Size>; auto& g_memory = *new std::unordered_map<VkDeviceMemory, Memory>;
std::atomic<uint32_t> g_renderW{0}, g_renderH{0}, g_renderTargets{0}, g_outW{0}, g_outH{0};
// The render size: what the draws with the most targets draw into (the g-buffer).
void NoteRenderSize(int n, bool depth, uint32_t w, uint32_t h)
{
    uint32_t score = (uint32_t)n * 2 + (depth ? 1 : 0); if (n < 3 || !w || score < g_renderTargets.load(std::memory_order_relaxed)) return;
    g_renderTargets = score; g_renderW = w; g_renderH = h;
}
void Into(Cmd* m, int targets, bool depth, uint32_t w, uint32_t h, bool quiet)
{
    m->targets = targets; m->depth = depth; m->w = w; m->h = h; m->targetsKey = NONE; m->inside = true; NoteRenderSize(targets, depth, w, h);
    if (quiet) { m->quiet = false; Mark(m, TargetsKey(m)); m->quiet = true; }   // (written before the pass begins: inside it nothing may be)
}

// ---- the card's crash ----
void CardLost(Dev* d, const char* where);
inline VkResult Checked(Dev* d, VkResult r, const char* where) { if (r == VK_ERROR_DEVICE_LOST) CardLost(d, where); return r; }
double g_removeAt = 0; bool g_crumbsWanted = true;
bool TestLoss() { return g_removeAt > 0 && (NowMs() - g_startMs) / 1000.0 >= g_removeAt; }

// ---- a frame's end ----
void FrameEnded(double ms)
{
    static double usual = 0; static uint64_t n = 0;
    uint64_t pipes = Take(g_fr, &Counts::pipelines), pipeUs = Take(g_fr, &Counts::pipelineUs), made = Take(g_fr, &Counts::madeBytes), waitUs = Take(g_fr, &Counts::waitUs), subUs = Take(g_fr, &Counts::submitUs), presUs = Take(g_fr, &Counts::presentUs);
    Take(g_fr, &Counts::rays); Take(g_fr, &Counts::builds); Take(g_fr, &Counts::otherWaitUs);
    if (ms <= 0) return; n++;
    if (n > 30 && usual > 0 && ms > 40 && ms > usual * 2.5)   // a frame that took much longer than those before it: a stutter, with what was seen in it
    {
        std::string why; auto add = [&](const std::string& t) { if (!why.empty()) why += ", "; why += t; };
        if (pipes) add(Text("%llu shader%s built (%.1f s across threads)", (unsigned long long)pipes, pipes == 1 ? "" : "s", pipeUs / 1e6));
        if (made >= (8ull << 20)) add(Text("%.0f MB video memory made", made / 1048576.0));
        if (waitUs >= 5000) add(Text("waited %.0f ms for the card", waitUs / 1000.0));
        if (presUs >= 10000) add(Text("present took %.0f ms", presUs / 1000.0));
        if (subUs >= 5000) add(Text("submit took %.0f ms", subUs / 1000.0));
        if (why.empty()) why = "nothing on the card's side: the game's own CPU work";
        Say(Text("stutter: %.0f ms (usually %.0f): ", ms, usual) + why);
        usual = usual * 0.95 + std::min(ms, usual * 2.5) * 0.05;   // (a little: a game that stays slower, out of its menu, soon has that as its usual)
    }
    else usual = usual > 0 ? usual * 0.95 + ms * 0.05 : ms;
}
void Presented()
{
    uint64_t f = g_frame.fetch_add(1) + 1; double t = NowMs(), ms;
    {
        std::lock_guard<std::mutex> l(g_sumsLock);
        ms = g_lastPresent > 0 ? t - g_lastPresent : 0; g_lastPresent = t; g_sums.presents++;
        if (ms > 0) { g_sums.frameMsSum += ms; g_sums.intervals++; g_sums.frameMsMax = std::max(g_sums.frameMsMax, ms); }
    }
    FrameEnded(ms); g_sampled.store(f % SAMPLE_EVERY == 0, std::memory_order_relaxed);
}

// The stamps of work that ended: each stretch to its kind.
void Land(Dev* d)
{
    std::lock_guard<std::mutex> fl(d->flightLock);
    for (auto& [queue, waiting] : d->flights) while (!waiting.empty())
    {
        Flight& f = waiting.front(); Rec* r = f.rec.get(); auto& end = r->chunks.back(); uint64_t done[2] = {0, 0};
        VkResult is = d->GetQueryPoolResults(d->it, d->pool, (uint32_t)end.idx * CHUNK + end.used - 1, 1, sizeof done, done, sizeof done, VK_QUERY_RESULT_64_BIT | VK_QUERY_RESULT_WITH_AVAILABILITY_BIT);
        if (is < 0 || !done[1]) { if (NowMs() - f.sentMs > 10000) { waiting.pop_front(); continue; } break; }   // (after 10 s: never coming)
        std::vector<uint64_t> t; bool whole = true; for (auto& c : r->chunks) { size_t at = t.size(); t.resize(at + c.used); whole &= !d->GetQueryPoolResults(d->it, d->pool, (uint32_t)c.idx * CHUNK, c.used, c.used * 8ull, &t[at], 8, VK_QUERY_RESULT_64_BIT); }   // (whole: not sent again by the game just now, which begins its stamps anew: some would be 0)
        // Compute is named by the draws it follows on its queue (work lands in the order the queue ran it): the same in every build, where its programs are not.
        std::string& last = d->lastDraw[queue]; std::lock_guard<std::mutex> l(g_sumsLock);
        // (a timed frame counts once its work is read back, some frames later: counted as it was shown, a reading could hold the frame
        //  without its work and the next one the work without its frame)
        static uint64_t newest = 0; if (whole && t.size() >= 2 && r->frame > newest) { newest = r->frame; g_sums.sampled++; }
        for (size_t i = 0; whole && i + 1 < t.size() && i < r->marks.size(); i++)
        {
            if (t[i + 1] < t[i]) continue; double ms = (double)(t[i + 1] - t[i]) * d->period / 1e6; uint32_t k = r->marks[i];
            std::string name = k == g_keyStart ? std::string("before the list's first work (barriers, clears)") : NameOf(k);
            if (name.compare(0, 6, "draws ") == 0) last = name; else if (k == g_keyCompute) name = r->compute ? std::string("async compute") : "compute after " + (last.empty() ? std::string("the frame's start") : last);
            if (r->compute && name != "async compute") name += " (compute queue)";
            auto& a = g_sums.works[name]; a.ms += ms; a.n++; a.longest = std::max(a.longest, ms);
            // (the game's phase: its card time, and how many times it ran, a run being a stretch of it after another phase's)
            if (i < r->phases.size() && r->phases[i] != NONE) { auto& p = g_sums.phases[r->compute ? 1 : 0][r->phases[i]]; p.ms += ms; p.longest = std::max(p.longest, ms); if (i == 0 || r->phases[i - 1] != r->phases[i]) p.n++; }
        }
        g_landed.fetch_add(1, std::memory_order_relaxed); waiting.pop_front();
    }
}

// ======== the calls ========
#define CALL(ret, name, ...) VKAPI_ATTR ret VKAPI_CALL h_##name(__VA_ARGS__)

// ---- command buffers ----
CALL(VkResult, CreateCommandPool, VkDevice it, const VkCommandPoolCreateInfo* i, const VkAllocationCallbacks* a, VkCommandPool* out);
std::mutex g_poolsLock; auto& g_pools = *new std::unordered_map<VkCommandPool, uint32_t>;
CALL(VkResult, CreateCommandPool, VkDevice it, const VkCommandPoolCreateInfo* i, const VkAllocationCallbacks* a, VkCommandPool* out)
{
    VkResult r = DevOf(it)->CreateCommandPool(it, i, a, out); if (!r) { std::lock_guard<std::mutex> l(g_poolsLock); g_pools[*out] = i->queueFamilyIndex; } return r;
}
void Forget(Cmd* m) { m->rec.reset(); m->trail = nullptr; m->key = m->stepKey = NONE; m->inside = m->quiet = false; }
void ForgetPool(VkCommandPool p, bool gone)
{
    std::unique_lock<std::shared_mutex> l(g_cmdsLock);
    for (auto it = g_cmds.begin(); it != g_cmds.end();) { if (it->second->pool != p) { ++it; continue; } if (gone) it = g_cmds.erase(it); else { Forget(it->second.get()); ++it; } }
    if (gone) g_cmdsGen.fetch_add(1);
}
CALL(void, DestroyCommandPool, VkDevice it, VkCommandPool p, const VkAllocationCallbacks* a) { if (p) { ForgetPool(p, true); std::lock_guard<std::mutex> l(g_poolsLock); g_pools.erase(p); } DevOf(it)->DestroyCommandPool(it, p, a); }
CALL(VkResult, ResetCommandPool, VkDevice it, VkCommandPool p, VkCommandPoolResetFlags f) { return DevOf(it)->ResetCommandPool(it, p, f); }   // (what was recorded is let go when each is recorded anew)
CALL(VkResult, AllocateCommandBuffers, VkDevice it, const VkCommandBufferAllocateInfo* i, VkCommandBuffer* out)
{
    Dev* d = DevOf(it); VkResult r = d->AllocateCommandBuffers(it, i, out); if (r) return r;
    uint32_t family; { std::lock_guard<std::mutex> l(g_poolsLock); auto p = g_pools.find(i->commandPool); family = p == g_pools.end() ? 0 : p->second; }
    VkQueueFlags does = family < d->families.size() ? d->families[family].queueFlags : 0; bool stamps = family < d->families.size() && d->families[family].timestampValidBits > 0;
    std::unique_lock<std::shared_mutex> l(g_cmdsLock);
    for (uint32_t k = 0; k < i->commandBufferCount; k++)
    {
        auto m = std::make_unique<Cmd>(); m->d = d; m->it = out[k]; m->pool = i->commandPool; m->family = family; m->primary = i->level == VK_COMMAND_BUFFER_LEVEL_PRIMARY; m->compute = !(does & VK_QUEUE_GRAPHICS_BIT);
        m->canStamp = m->primary && stamps && (does & (VK_QUEUE_GRAPHICS_BIT | VK_QUEUE_COMPUTE_BIT)); g_cmds[out[k]] = std::move(m);
    }
    g_cmdsGen.fetch_add(1); return r;
}
CALL(void, FreeCommandBuffers, VkDevice it, VkCommandPool p, uint32_t n, const VkCommandBuffer* c)
{
    { std::unique_lock<std::shared_mutex> l(g_cmdsLock); for (uint32_t i = 0; i < n; i++) if (c[i]) g_cmds.erase(c[i]); g_cmdsGen.fetch_add(1); } DevOf(it)->FreeCommandBuffers(it, p, n, c);
}
CALL(VkResult, ResetCommandBuffer, VkCommandBuffer c, VkCommandBufferResetFlags f) { if (Cmd* m = CmdOf(c)) Forget(m); return DevOf(c)->ResetCommandBuffer(c, f); }
CALL(VkResult, BeginCommandBuffer, VkCommandBuffer c, const VkCommandBufferBeginInfo* i)
{
    Dev* d = DevOf(c); VkResult r = d->BeginCommandBuffer(c, i); Cmd* m = CmdOf(c); if (r || !m) return r;
    Forget(m); m->targets = 0; m->w = m->h = 0; m->targetsKey = NONE; m->phase = NONE; m->labels.clear(); if (!m->canStamp) return r; g_begun.fetch_add(1, std::memory_order_relaxed);
    if (d->crumbs)
    {
        uint64_t serial = d->nextTrail.fetch_add(1) + 1; m->slot = (uint32_t)(serial % CRUMBS); m->trail = &d->trails[m->slot]; m->step = 0;
        m->trail->serial = serial; m->trail->cmd = c; m->trail->sent = false; m->trail->steps.clear(); d->crumbs[m->slot].began = 0; d->crumbs[m->slot].ended = 0;
    }
    if (d->stamps && g_level.load(std::memory_order_relaxed) == 2 && g_sampled.load(std::memory_order_relaxed))
    {
        m->rec = std::make_shared<Rec>(); m->rec->d = d; m->rec->frame = g_frame.load(std::memory_order_relaxed) + 1; m->rec->compute = m->compute; m->rec->again = !(i->flags & VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT); g_stamped.fetch_add(1, std::memory_order_relaxed);
        Stamp(m, g_keyStart); if (m->rec->chunks.empty()) m->rec.reset();   // (no room for its stamps: it goes untimed as a whole. Later, inside a pass, fresh stamps could not be made ready)
    }
    return r;
}
CALL(VkResult, EndCommandBuffer, VkCommandBuffer c)
{
    if (Cmd* m = CmdOf(c))
    {
        m->quiet = false; if (m->rec) Stamp(m, END);
        if (m->trail) { m->step++; m->d->CmdWriteBufferMarkerAMD(c, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, m->d->crumbBuffer, m->slot * sizeof(Crumb) + 4, m->step); }
    }
    return DevOf(c)->EndCommandBuffer(c);
}

// ---- what is drawn into ----
CALL(void, CmdBeginRendering, VkCommandBuffer c, const VkRenderingInfo* i)
{
    if (Cmd* m = CmdOf(c))
    {
        int n = 0; VkImageView first = VK_NULL_HANDLE; for (uint32_t k = 0; k < i->colorAttachmentCount; k++) if (i->pColorAttachments[k].imageView) { if (!n) first = i->pColorAttachments[k].imageView; n++; }
        VkImageView depth = i->pDepthAttachment ? i->pDepthAttachment->imageView : VK_NULL_HANDLE; if (!depth && i->pStencilAttachment) depth = i->pStencilAttachment->imageView; if (!first) first = depth;
        Size s = { i->renderArea.offset.x + i->renderArea.extent.width, i->renderArea.offset.y + i->renderArea.extent.height }; { std::shared_lock<std::shared_mutex> l(g_thingsLock); auto v = g_views.find(first); if (v != g_views.end()) s = v->second; }
        Into(m, n, depth != VK_NULL_HANDLE, s.w, s.h, i->viewMask != 0 || (i->flags & VK_RENDERING_CONTENTS_SECONDARY_COMMAND_BUFFERS_BIT));
    }
    DevOf(c)->CmdBeginRendering(c, i);
}
void PassInto(Cmd* m, VkRenderPass pass, uint32_t sub, uint32_t w, uint32_t h, bool lists)
{
    int n = 0; bool depth = false, views = false; { std::shared_lock<std::shared_mutex> l(g_thingsLock); auto p = g_passes.find(pass); if (p != g_passes.end() && sub < p->second.subs.size()) { n = p->second.subs[sub].targets; depth = p->second.subs[sub].depth; views = p->second.views; } }
    m->pass = pass; m->subpass = sub; if (m->quiet) { m->targets = n; m->depth = depth; m->targetsKey = NONE; return; } Into(m, n, depth, w, h, lists || views);
}
Size FrameSize(const VkRenderPassBeginInfo* i) { std::shared_lock<std::shared_mutex> l(g_thingsLock); auto f = g_frames.find(i->framebuffer); return f != g_frames.end() ? f->second : Size{ i->renderArea.extent.width, i->renderArea.extent.height }; }
CALL(void, CmdBeginRenderPass, VkCommandBuffer c, const VkRenderPassBeginInfo* i, VkSubpassContents s) { if (Cmd* m = CmdOf(c)) { Size z = FrameSize(i); PassInto(m, i->renderPass, 0, z.w, z.h, s != VK_SUBPASS_CONTENTS_INLINE); } DevOf(c)->CmdBeginRenderPass(c, i, s); }
CALL(void, CmdBeginRenderPass2, VkCommandBuffer c, const VkRenderPassBeginInfo* i, const VkSubpassBeginInfo* s) { if (Cmd* m = CmdOf(c)) { Size z = FrameSize(i); PassInto(m, i->renderPass, 0, z.w, z.h, s->contents != VK_SUBPASS_CONTENTS_INLINE); } DevOf(c)->CmdBeginRenderPass2(c, i, s); }
CALL(void, CmdNextSubpass, VkCommandBuffer c, VkSubpassContents s) { if (Cmd* m = CmdOf(c)) PassInto(m, m->pass, m->subpass + 1, m->w, m->h, m->quiet || s != VK_SUBPASS_CONTENTS_INLINE); DevOf(c)->CmdNextSubpass(c, s); }   // (first noted: in a part made of other lists nothing may be written)
CALL(void, CmdNextSubpass2, VkCommandBuffer c, const VkSubpassBeginInfo* s, const VkSubpassEndInfo* e) { if (Cmd* m = CmdOf(c)) PassInto(m, m->pass, m->subpass + 1, m->w, m->h, m->quiet || s->contents != VK_SUBPASS_CONTENTS_INLINE); DevOf(c)->CmdNextSubpass2(c, s, e); }
void Out(VkCommandBuffer c) { if (Cmd* m = CmdOf(c)) m->inside = m->quiet = false; }
CALL(void, CmdEndRenderPass, VkCommandBuffer c) { DevOf(c)->CmdEndRenderPass(c); Out(c); }
CALL(void, CmdEndRenderPass2, VkCommandBuffer c, const VkSubpassEndInfo* e) { DevOf(c)->CmdEndRenderPass2(c, e); Out(c); }
CALL(void, CmdEndRendering, VkCommandBuffer c) { DevOf(c)->CmdEndRendering(c); Out(c); }

// ---- the work itself: noted, then handed on ----
#define DRAWS(name, params, args) CALL(void, name, VkCommandBuffer c, params) { Cmd* m = CmdOf(c); if (m && (m->rec || m->trail)) Mark(m, TargetsKey(m)); (m ? m->d : DevOf(c))->name(c, args); }
#define DOES(name, kind, params, args) CALL(void, name, VkCommandBuffer c, params) { Cmd* m = CmdOf(c); if (m && (m->rec || m->trail)) Mark(m, kind); (m ? m->d : DevOf(c))->name(c, args); }
#define P(...) __VA_ARGS__
DRAWS(CmdDraw, P(uint32_t a, uint32_t b, uint32_t e, uint32_t f), P(a, b, e, f))
DRAWS(CmdDrawIndexed, P(uint32_t a, uint32_t b, uint32_t e, int32_t f, uint32_t g), P(a, b, e, f, g))
DRAWS(CmdDrawIndirect, P(VkBuffer b, VkDeviceSize o, uint32_t n, uint32_t s), P(b, o, n, s))
DRAWS(CmdDrawIndexedIndirect, P(VkBuffer b, VkDeviceSize o, uint32_t n, uint32_t s), P(b, o, n, s))
DRAWS(CmdDrawIndirectCount, P(VkBuffer b, VkDeviceSize o, VkBuffer k, VkDeviceSize p, uint32_t n, uint32_t s), P(b, o, k, p, n, s))
DRAWS(CmdDrawIndexedIndirectCount, P(VkBuffer b, VkDeviceSize o, VkBuffer k, VkDeviceSize p, uint32_t n, uint32_t s), P(b, o, k, p, n, s))
DRAWS(CmdDrawMeshTasksEXT, P(uint32_t x, uint32_t y, uint32_t z), P(x, y, z))
DRAWS(CmdDrawMeshTasksIndirectEXT, P(VkBuffer b, VkDeviceSize o, uint32_t n, uint32_t s), P(b, o, n, s))
DRAWS(CmdDrawMeshTasksIndirectCountEXT, P(VkBuffer b, VkDeviceSize o, VkBuffer k, VkDeviceSize p, uint32_t n, uint32_t s), P(b, o, k, p, n, s))
DRAWS(CmdClearAttachments, P(uint32_t n, const VkClearAttachment* a, uint32_t k, const VkClearRect* r), P(n, a, k, r))
DOES(CmdDispatch, g_keyCompute, P(uint32_t x, uint32_t y, uint32_t z), P(x, y, z))
DOES(CmdDispatchBase, g_keyCompute, P(uint32_t a, uint32_t b, uint32_t e, uint32_t x, uint32_t y, uint32_t z), P(a, b, e, x, y, z))
DOES(CmdDispatchIndirect, g_keyCompute, P(VkBuffer b, VkDeviceSize o), P(b, o))
DOES(CmdCuLaunchKernelNVX, g_keyDriver, P(const VkCuLaunchInfoNVX* i), P(i))
DOES(CmdCopyBuffer, g_keyCopies, P(VkBuffer s, VkBuffer t, uint32_t n, const VkBufferCopy* r), P(s, t, n, r))
DOES(CmdCopyBuffer2, g_keyCopies, P(const VkCopyBufferInfo2* i), P(i))
DOES(CmdCopyImage, g_keyCopies, P(VkImage s, VkImageLayout sl, VkImage t, VkImageLayout tl, uint32_t n, const VkImageCopy* r), P(s, sl, t, tl, n, r))
DOES(CmdCopyImage2, g_keyCopies, P(const VkCopyImageInfo2* i), P(i))
DOES(CmdCopyBufferToImage, g_keyCopies, P(VkBuffer s, VkImage t, VkImageLayout tl, uint32_t n, const VkBufferImageCopy* r), P(s, t, tl, n, r))
DOES(CmdCopyBufferToImage2, g_keyCopies, P(const VkCopyBufferToImageInfo2* i), P(i))
DOES(CmdCopyImageToBuffer, g_keyCopies, P(VkImage s, VkImageLayout sl, VkBuffer t, uint32_t n, const VkBufferImageCopy* r), P(s, sl, t, n, r))
DOES(CmdCopyImageToBuffer2, g_keyCopies, P(const VkCopyImageToBufferInfo2* i), P(i))
DOES(CmdBlitImage, g_keyCopies, P(VkImage s, VkImageLayout sl, VkImage t, VkImageLayout tl, uint32_t n, const VkImageBlit* r, VkFilter f), P(s, sl, t, tl, n, r, f))
DOES(CmdBlitImage2, g_keyCopies, P(const VkBlitImageInfo2* i), P(i))
DOES(CmdResolveImage, g_keyCopies, P(VkImage s, VkImageLayout sl, VkImage t, VkImageLayout tl, uint32_t n, const VkImageResolve* r), P(s, sl, t, tl, n, r))
DOES(CmdResolveImage2, g_keyCopies, P(const VkResolveImageInfo2* i), P(i))
DOES(CmdFillBuffer, g_keyFills, P(VkBuffer b, VkDeviceSize o, VkDeviceSize n, uint32_t v), P(b, o, n, v))
DOES(CmdUpdateBuffer, g_keyFills, P(VkBuffer b, VkDeviceSize o, VkDeviceSize n, const void* v), P(b, o, n, v))
DOES(CmdClearColorImage, g_keyFills, P(VkImage i, VkImageLayout l, const VkClearColorValue* v, uint32_t n, const VkImageSubresourceRange* r), P(i, l, v, n, r))
DOES(CmdClearDepthStencilImage, g_keyFills, P(VkImage i, VkImageLayout l, const VkClearDepthStencilValue* v, uint32_t n, const VkImageSubresourceRange* r), P(i, l, v, n, r))
#define RAYS(name, params, args) CALL(void, name, VkCommandBuffer c, params) { g_pd.rays.fetch_add(1, std::memory_order_relaxed); Cmd* m = CmdOf(c); if (m && (m->rec || m->trail)) Mark(m, g_keyRays); DevOf(c)->name(c, args); }
RAYS(CmdTraceRaysKHR, P(const VkStridedDeviceAddressRegionKHR* a, const VkStridedDeviceAddressRegionKHR* b, const VkStridedDeviceAddressRegionKHR* e, const VkStridedDeviceAddressRegionKHR* f, uint32_t x, uint32_t y, uint32_t z), P(a, b, e, f, x, y, z))
RAYS(CmdTraceRaysIndirectKHR, P(const VkStridedDeviceAddressRegionKHR* a, const VkStridedDeviceAddressRegionKHR* b, const VkStridedDeviceAddressRegionKHR* e, const VkStridedDeviceAddressRegionKHR* f, VkDeviceAddress i), P(a, b, e, f, i))
RAYS(CmdTraceRaysIndirect2KHR, P(VkDeviceAddress i), P(i))
#define BUILDS(name, params, args) CALL(void, name, VkCommandBuffer c, uint32_t n, params) { g_pd.builds.fetch_add(n, std::memory_order_relaxed); Cmd* m = CmdOf(c); if (m && (m->rec || m->trail)) Mark(m, g_keyBuilds); DevOf(c)->name(c, n, args); }
BUILDS(CmdBuildAccelerationStructuresKHR, P(const VkAccelerationStructureBuildGeometryInfoKHR* g, const VkAccelerationStructureBuildRangeInfoKHR* const* r), P(g, r))
BUILDS(CmdBuildAccelerationStructuresIndirectKHR, P(const VkAccelerationStructureBuildGeometryInfoKHR* g, const VkDeviceAddress* a, const uint32_t* s, const uint32_t* const* m2), P(g, a, s, m2))
CALL(void, CmdExecuteCommands, VkCommandBuffer c, uint32_t n, const VkCommandBuffer* l)   // (lists inside a list: timed as a whole, as what they draw into when that is known)
{
    Cmd* m = CmdOf(c); if (m && (m->rec || m->trail) && !m->inside) Mark(m, g_keyLists); DevOf(c)->CmdExecuteCommands(c, n, l);
}

// ---- handing work over, waiting, showing ----
// The game's own names for its work (VK_EXT_debug_utils labels: a build that says what each pass is, as larp builds do with
// "pass 47: ray-traced directional shadows"). The work inside a label is timed as that label's, the innermost one. Names that keep
// changing (a frame number in them) would fill the list of kinds: after 2000 names, new ones are not taken.
std::atomic<uint32_t> g_labelNames{0};
uint32_t LabelKey(const char* name)
{
    std::string s = name && *name ? name : "a label with no name"; { std::lock_guard<std::mutex> l(g_namesLock); auto it = g_nameIdx.find(s); if (it != g_nameIdx.end()) return it->second; }
    uint32_t n = g_labelNames.fetch_add(1); if (n == 0) Log("the game's first name for its work: \"%s\"", s.c_str()); if (n >= 2000) { if (n == 2000) Log("over 2000 names for the game's work: new ones are not taken"); return NONE; } return NameIdx(s);
}
CALL(void, CmdBeginDebugUtilsLabelEXT, VkCommandBuffer c, const VkDebugUtilsLabelEXT* i)
{
    Cmd* m = CmdOf(c); (m ? m->d : DevOf(c))->CmdBeginDebugUtilsLabelEXT(c, i); if (!m) return;
    uint32_t k = g_level.load(std::memory_order_relaxed) == 2 ? LabelKey(i ? i->pLabelName : nullptr) : NONE; m->labels.push_back(k); if (k != NONE && (m->rec || m->trail)) Mark(m, k);   // (one not taken is kept too: its end must not end the label around it)
}
CALL(void, CmdEndDebugUtilsLabelEXT, VkCommandBuffer c)
{
    Cmd* m = CmdOf(c); (m ? m->d : DevOf(c))->CmdEndDebugUtilsLabelEXT(c); if (!m || m->labels.empty()) return;
    uint32_t ended = m->labels.back(); m->labels.pop_back(); if (uint32_t k = m->Label(); ended != NONE && k != NONE && (m->rec || m->trail)) Mark(m, k);
}
CALL(void, GetDeviceQueue, VkDevice it, uint32_t f, uint32_t i, VkQueue* q) { DevOf(it)->GetDeviceQueue(it, f, i, q); }
CALL(void, GetDeviceQueue2, VkDevice it, const VkDeviceQueueInfo2* i, VkQueue* q) { DevOf(it)->GetDeviceQueue2(it, i, q); }
struct Sending   // the command buffers of one submit that hold stamps, in their order
{
    Dev* d; VkQueue q; std::vector<std::shared_ptr<Rec>> recs; double from;
    Sending(Dev* dev, VkQueue queue) : d(dev), q(queue), from(NowMs()) {}
    void Add(VkCommandBuffer c)
    {
        Cmd* m = CmdOf(c); if (!m) return; if (m->trail) { m->trail->sent = true; m->trail->frame = g_frame.load(std::memory_order_relaxed); }
        if (!m->rec || m->rec->sent.exchange(true) || m->rec->marks.size() < 2) return; recs.push_back(m->rec); if (!m->rec->again) m->rec.reset();
    }
    VkResult Sent(VkResult r)
    {
        double t = NowMs(); ::Add(&Counts::submitUs, (uint64_t)((t - from) * 1000)); if (r) return Checked(d, r, "handing work over"); if (recs.empty()) return r;
        std::lock_guard<std::mutex> l(d->flightLock); auto& w = d->flights[q]; for (auto& x : recs) w.push_back({ x, t }); g_sent.fetch_add(recs.size(), std::memory_order_relaxed); return r;
    }
};
CALL(VkResult, QueueSubmit, VkQueue q, uint32_t n, const VkSubmitInfo* s, VkFence f) { Dev* d = DevOf(q); Sending x(d, q); for (uint32_t i = 0; i < n; i++) for (uint32_t k = 0; k < s[i].commandBufferCount; k++) x.Add(s[i].pCommandBuffers[k]); return x.Sent(d->QueueSubmit(q, n, s, f)); }
CALL(VkResult, QueueSubmit2, VkQueue q, uint32_t n, const VkSubmitInfo2* s, VkFence f) { Dev* d = DevOf(q); Sending x(d, q); for (uint32_t i = 0; i < n; i++) for (uint32_t k = 0; k < s[i].commandBufferInfoCount; k++) x.Add(s[i].pCommandBufferInfos[k].commandBuffer); return x.Sent(d->QueueSubmit2(q, n, s, f)); }
CALL(VkResult, QueuePresentKHR, VkQueue q, const VkPresentInfoKHR* i)
{
    Dev* d = DevOf(q); double t = NowMs(); VkResult r = d->QueuePresentKHR(q, i); g_presentTid.store(Tid(), std::memory_order_relaxed); Add(&Counts::presentUs, (uint64_t)((NowMs() - t) * 1000)); Presented();
    if (r >= 0 && TestLoss()) { Log("test: the game is told that its card is lost (GPUCRASHTEST)"); r = VK_ERROR_DEVICE_LOST; }
    return Checked(d, r, "showing a frame");
}
#define WAITS(name, where, params, args) CALL(VkResult, name, params) { Dev* d = DevOf(it); double t = NowMs(); VkResult r = d->name(args); Waited(NowMs() - t); return Checked(d, r, where); }
WAITS(WaitForFences, "waiting for a frame", P(VkDevice it, uint32_t n, const VkFence* f, VkBool32 all, uint64_t limit), P(it, n, f, all, limit))
WAITS(WaitSemaphores, "waiting for the card", P(VkDevice it, const VkSemaphoreWaitInfo* w, uint64_t limit), P(it, w, limit))
WAITS(DeviceWaitIdle, "waiting for the card", P(VkDevice it), P(it))
WAITS(QueueWaitIdle, "waiting for the card", P(VkQueue it), P(it))
WAITS(AcquireNextImageKHR, "getting the next picture", P(VkDevice it, VkSwapchainKHR c, uint64_t limit, VkSemaphore s, VkFence f, uint32_t* i), P(it, c, limit, s, f, i))
WAITS(AcquireNextImage2KHR, "getting the next picture", P(VkDevice it, const VkAcquireNextImageInfoKHR* a, uint32_t* i), P(it, a, i))
CALL(VkResult, GetFenceStatus, VkDevice it, VkFence f) { Dev* d = DevOf(it); return Checked(d, d->GetFenceStatus(it, f), "asking for a frame"); }

// ---- shader pipelines made (compiled, or taken from a cache) ----
// Being made now, and the most at once since the last publish: the hook's plot "pipelines being made", which says the game is
// compiling shaders (the state's first bit), as a build with the Lab hook tells it.
std::atomic<int> g_making{0}, g_makingMost{0};
struct Making { Making() { int now = ++g_making, was = g_makingMost.load(std::memory_order_relaxed); while (now > was && !g_makingMost.compare_exchange_weak(was, now)) {} } ~Making() { --g_making; } };
VkResult Built(double from, uint32_t n, VkResult r)
{
    if (r < 0 || r == VK_PIPELINE_COMPILE_REQUIRED) return r;   // (only asked whether it is in the cache: nothing was built)
    uint64_t us = (uint64_t)((NowMs() - from) * 1000); Add(&Counts::pipelines, n); Add(&Counts::pipelineUs, us);
    uint64_t was = g_pipelineLongestUs.load(std::memory_order_relaxed); while (us > was && !g_pipelineLongestUs.compare_exchange_weak(was, us)) {} return r;
}
CALL(VkResult, CreateGraphicsPipelines, VkDevice it, VkPipelineCache k, uint32_t n, const VkGraphicsPipelineCreateInfo* i, const VkAllocationCallbacks* a, VkPipeline* o) { Making m; double t = NowMs(); return Built(t, n, DevOf(it)->CreateGraphicsPipelines(it, k, n, i, a, o)); }
CALL(VkResult, CreateComputePipelines, VkDevice it, VkPipelineCache k, uint32_t n, const VkComputePipelineCreateInfo* i, const VkAllocationCallbacks* a, VkPipeline* o) { Making m; double t = NowMs(); return Built(t, n, DevOf(it)->CreateComputePipelines(it, k, n, i, a, o)); }
CALL(VkResult, CreateRayTracingPipelinesKHR, VkDevice it, VkDeferredOperationKHR p, VkPipelineCache k, uint32_t n, const VkRayTracingPipelineCreateInfoKHR* i, const VkAllocationCallbacks* a, VkPipeline* o) { double t = NowMs(); return Built(t, n, DevOf(it)->CreateRayTracingPipelinesKHR(it, p, k, n, i, a, o)); }
CALL(VkResult, CreateShadersEXT, VkDevice it, uint32_t n, const VkShaderCreateInfoEXT* i, const VkAllocationCallbacks* a, VkShaderEXT* o) { double t = NowMs(); return Built(t, n, DevOf(it)->CreateShadersEXT(it, n, i, a, o)); }

// ---- memory by kind: what the game makes, less what it lets go ----
typedef std::unique_lock<std::shared_mutex> Changing;
CALL(VkResult, AllocateMemory, VkDevice it, const VkMemoryAllocateInfo* i, const VkAllocationCallbacks* a, VkDeviceMemory* o)
{
    Dev* d = DevOf(it); VkResult r = d->AllocateMemory(it, i, a, o); if (r) return r;
    bool cpu = i->memoryTypeIndex < d->memory.memoryTypeCount && !(d->memory.memoryTypes[i->memoryTypeIndex].propertyFlags & VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT);
    { Changing l(g_thingsLock); g_memory[*o] = { i->allocationSize, cpu }; } if (!cpu) { g_poolBytes += (int64_t)i->allocationSize; Add(&Counts::madeBytes, i->allocationSize); } return r;
}
CALL(void, FreeMemory, VkDevice it, VkDeviceMemory m, const VkAllocationCallbacks* a)
{
    if (m) { Changing l(g_thingsLock); auto k = g_memory.find(m); if (k != g_memory.end()) { if (!k->second.cpu) g_poolBytes -= (int64_t)k->second.bytes; g_memory.erase(k); } } DevOf(it)->FreeMemory(it, m, a);
}
template <class T> void Bound(T& x, VkDeviceMemory m) { if (x.bound) return; auto k = g_memory.find(m); x.as = k != g_memory.end() && k->second.cpu ? (int)K_STAGE : x.kind; x.bound = true; g_kindBytes[x.as] += (int64_t)x.bytes; }
template <class M, class H> void Gone(M& all, H h) { Changing l(g_thingsLock); auto k = all.find(h); if (k == all.end()) return; if (k->second.bound) g_kindBytes[k->second.as] -= (int64_t)k->second.bytes; all.erase(k); }
CALL(VkResult, CreateImage, VkDevice it, const VkImageCreateInfo* i, const VkAllocationCallbacks* a, VkImage* o)
{
    Dev* d = DevOf(it); VkResult r = d->CreateImage(it, i, a, o); if (r) return r; bool target = i->usage & (VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT | VK_IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT);
    uint64_t bytes = 0; if (!(i->flags & (VK_IMAGE_CREATE_DISJOINT_BIT | VK_IMAGE_CREATE_SPARSE_BINDING_BIT)) && i->tiling != VK_IMAGE_TILING_DRM_FORMAT_MODIFIER_EXT) { VkMemoryRequirements n; d->GetImageMemoryRequirements(it, *o, &n); bytes = n.size; }
    Changing l(g_thingsLock); g_images[*o] = { i->extent.width, i->extent.height, target ? K_TARGETS : K_TEX, bytes, false, 0 }; return r;
}
CALL(void, DestroyImage, VkDevice it, VkImage i, const VkAllocationCallbacks* a) { if (i) Gone(g_images, i); DevOf(it)->DestroyImage(it, i, a); }
CALL(VkResult, CreateBuffer, VkDevice it, const VkBufferCreateInfo* i, const VkAllocationCallbacks* a, VkBuffer* o)
{
    VkResult r = DevOf(it)->CreateBuffer(it, i, a, o); if (r) return r; Changing l(g_thingsLock); g_buffers[*o] = { i->usage & VK_BUFFER_USAGE_ACCELERATION_STRUCTURE_STORAGE_BIT_KHR ? K_RAY : K_BUF, i->size, false, 0 }; return r;
}
CALL(void, DestroyBuffer, VkDevice it, VkBuffer b, const VkAllocationCallbacks* a) { if (b) Gone(g_buffers, b); DevOf(it)->DestroyBuffer(it, b, a); }
void BindI(VkImage i, VkDeviceMemory m) { Changing l(g_thingsLock); auto k = g_images.find(i); if (k != g_images.end() && m) Bound(k->second, m); }
void BindB(VkBuffer b, VkDeviceMemory m) { Changing l(g_thingsLock); auto k = g_buffers.find(b); if (k != g_buffers.end() && m) Bound(k->second, m); }
CALL(VkResult, BindImageMemory, VkDevice it, VkImage i, VkDeviceMemory m, VkDeviceSize o) { VkResult r = DevOf(it)->BindImageMemory(it, i, m, o); if (!r) BindI(i, m); return r; }
CALL(VkResult, BindImageMemory2, VkDevice it, uint32_t n, const VkBindImageMemoryInfo* i) { VkResult r = DevOf(it)->BindImageMemory2(it, n, i); if (!r) for (uint32_t k = 0; k < n; k++) BindI(i[k].image, i[k].memory); return r; }
CALL(VkResult, BindBufferMemory, VkDevice it, VkBuffer b, VkDeviceMemory m, VkDeviceSize o) { VkResult r = DevOf(it)->BindBufferMemory(it, b, m, o); if (!r) BindB(b, m); return r; }
CALL(VkResult, BindBufferMemory2, VkDevice it, uint32_t n, const VkBindBufferMemoryInfo* i) { VkResult r = DevOf(it)->BindBufferMemory2(it, n, i); if (!r) for (uint32_t k = 0; k < n; k++) BindB(i[k].buffer, i[k].memory); return r; }
CALL(VkResult, CreateImageView, VkDevice it, const VkImageViewCreateInfo* i, const VkAllocationCallbacks* a, VkImageView* o)
{
    VkResult r = DevOf(it)->CreateImageView(it, i, a, o); if (r) return r; Changing l(g_thingsLock); auto k = g_images.find(i->image);
    if (k != g_images.end()) { uint32_t mip = i->subresourceRange.baseMipLevel; g_views[*o] = { std::max(1u, k->second.w >> mip), std::max(1u, k->second.h >> mip) }; } return r;
}
CALL(void, DestroyImageView, VkDevice it, VkImageView v, const VkAllocationCallbacks* a) { if (v) { Changing l(g_thingsLock); g_views.erase(v); } DevOf(it)->DestroyImageView(it, v, a); }
template <class I, class S> PassInfo InfoOf(const I* i, const S* subs)
{
    PassInfo p; for (uint32_t k = 0; k < i->subpassCount; k++) { int n = 0; for (uint32_t c = 0; c < subs[k].colorAttachmentCount; c++) if (subs[k].pColorAttachments[c].attachment != VK_ATTACHMENT_UNUSED) n++; p.subs.push_back({ n, subs[k].pDepthStencilAttachment && subs[k].pDepthStencilAttachment->attachment != VK_ATTACHMENT_UNUSED }); } return p;
}
CALL(VkResult, CreateRenderPass, VkDevice it, const VkRenderPassCreateInfo* i, const VkAllocationCallbacks* a, VkRenderPass* o)
{
    VkResult r = DevOf(it)->CreateRenderPass(it, i, a, o); if (r) return r; PassInfo p = InfoOf(i, i->pSubpasses);
    for (auto* s = (const VkBaseInStructure*)i->pNext; s; s = s->pNext) if (s->sType == VK_STRUCTURE_TYPE_RENDER_PASS_MULTIVIEW_CREATE_INFO) { auto* v = (const VkRenderPassMultiviewCreateInfo*)s; for (uint32_t k = 0; k < v->subpassCount; k++) p.views |= v->pViewMasks[k] != 0; }
    Changing l(g_thingsLock); g_passes[*o] = p; return r;
}
CALL(VkResult, CreateRenderPass2, VkDevice it, const VkRenderPassCreateInfo2* i, const VkAllocationCallbacks* a, VkRenderPass* o)
{
    VkResult r = DevOf(it)->CreateRenderPass2(it, i, a, o); if (r) return r; PassInfo p = InfoOf(i, i->pSubpasses); for (uint32_t k = 0; k < i->subpassCount; k++) p.views |= i->pSubpasses[k].viewMask != 0; Changing l(g_thingsLock); g_passes[*o] = p; return r;
}
CALL(void, DestroyRenderPass, VkDevice it, VkRenderPass p, const VkAllocationCallbacks* a) { if (p) { Changing l(g_thingsLock); g_passes.erase(p); } DevOf(it)->DestroyRenderPass(it, p, a); }
CALL(VkResult, CreateFramebuffer, VkDevice it, const VkFramebufferCreateInfo* i, const VkAllocationCallbacks* a, VkFramebuffer* o) { VkResult r = DevOf(it)->CreateFramebuffer(it, i, a, o); if (!r) { Changing l(g_thingsLock); g_frames[*o] = { i->width, i->height }; } return r; }
CALL(void, DestroyFramebuffer, VkDevice it, VkFramebuffer f, const VkAllocationCallbacks* a) { if (f) { Changing l(g_thingsLock); g_frames.erase(f); } DevOf(it)->DestroyFramebuffer(it, f, a); }
std::mutex g_chainsLock; auto& g_chains = *new std::unordered_map<VkSwapchainKHR, Size>;
CALL(VkResult, CreateSwapchainKHR, VkDevice it, const VkSwapchainCreateInfoKHR* i, const VkAllocationCallbacks* a, VkSwapchainKHR* o)
{
    Dev* d = DevOf(it); VkResult r = d->CreateSwapchainKHR(it, i, a, o); if (r) return Checked(d, r, "making the window's pictures"); g_outW = i->imageExtent.width; g_outH = i->imageExtent.height;
    std::lock_guard<std::mutex> l(g_chainsLock); g_chains[*o] = { i->imageExtent.width, i->imageExtent.height }; return r;
}
CALL(VkResult, GetSwapchainImagesKHR, VkDevice it, VkSwapchainKHR c, uint32_t* n, VkImage* o)
{
    VkResult r = DevOf(it)->GetSwapchainImagesKHR(it, c, n, o); if (r < 0 || !o) return r; Size s{0, 0}; { std::lock_guard<std::mutex> l(g_chainsLock); auto k = g_chains.find(c); if (k != g_chains.end()) s = k->second; }
    Changing l(g_thingsLock); for (uint32_t k = 0; k < *n; k++) g_images[o[k]] = { s.w, s.h, K_TARGETS, 0, false, 0 }; return r;   // (the desktop's pictures: their size, not their memory)
}

// ---- the card's crash: where it was, in the words of the Windows card timer ----
void CrumbsMake(Dev* d)
{
    VkBufferCreateInfo b{}; b.sType = VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO; b.size = CRUMBS * sizeof(Crumb); b.usage = VK_BUFFER_USAGE_TRANSFER_DST_BIT; if (d->CreateBuffer(d->it, &b, nullptr, &d->crumbBuffer)) return;
    VkMemoryRequirements n; d->GetBufferMemoryRequirements(d->it, d->crumbBuffer, &n); constexpr VkMemoryPropertyFlags want = VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT; int type = -1;
    for (uint32_t t = 0; t < d->memory.memoryTypeCount; t++) if ((n.memoryTypeBits >> t & 1) && (d->memory.memoryTypes[t].propertyFlags & want) == want && !(d->memory.memoryTypes[t].propertyFlags & VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT)) { type = (int)t; break; }   // (in the PC's memory: still there when the card is gone)
    VkMemoryAllocateInfo m{}; m.sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO; m.allocationSize = n.size; m.memoryTypeIndex = (uint32_t)type; void* at = nullptr;
    if (type < 0 || d->AllocateMemory(d->it, &m, nullptr, &d->crumbMemory) || d->BindBufferMemory(d->it, d->crumbBuffer, d->crumbMemory, 0) || d->MapMemory(d->it, d->crumbMemory, 0, VK_WHOLE_SIZE, 0, &at)) { Log("no room for the crash trail"); return; }
    memset(at, 0, CRUMBS * sizeof(Crumb)); d->trails.resize(CRUMBS); d->crumbs = (Crumb*)at;
}
const char* FaultWords(VkDeviceFaultAddressTypeEXT t)
{
    switch (t) { case VK_DEVICE_FAULT_ADDRESS_TYPE_READ_INVALID_EXT: return "read memory it should not have"; case VK_DEVICE_FAULT_ADDRESS_TYPE_WRITE_INVALID_EXT: return "wrote memory it should not have"; case VK_DEVICE_FAULT_ADDRESS_TYPE_EXECUTE_INVALID_EXT: return "ran a program from memory it should not have";
        case VK_DEVICE_FAULT_ADDRESS_TYPE_INSTRUCTION_POINTER_UNKNOWN_EXT: return "was running a program here"; case VK_DEVICE_FAULT_ADDRESS_TYPE_INSTRUCTION_POINTER_INVALID_EXT: return "was sent to a program that is not there"; case VK_DEVICE_FAULT_ADDRESS_TYPE_INSTRUCTION_POINTER_FAULT_EXT: return "failed in a program here"; default: return "names this address"; }
}
void CardLost(Dev* d, const char* where)
{
    static std::mutex one; std::lock_guard<std::mutex> l(one); if (d->lost.exchange(true)) return;   // (a second caller waits for the first to finish)
    bool test = TestLoss(); std::string out = Text("The graphics card crashed at %.1f s: the driver told the game that its card is lost, while %s (%s).\n", (NowMs() - g_startMs) / 1000.0, where, d->cardName);
    if (test) out += "(A test asked for with GPUCRASHTEST: the card itself is well.)\n";
    if (!d->crumbs) out += "Its steps were not noted, so where it was is not known.\n";
    else
    {
        std::vector<Trail*> open; int sent = 0;
        for (auto& t : d->trails) if (t.sent && t.serial) { uint32_t slot = (uint32_t)(t.serial % CRUMBS); if (d->crumbs[slot].ended.load() >= t.steps.size() + 1) continue; sent++; if (d->crumbs[slot].began.load() > 0) open.push_back(&t); }
        std::sort(open.begin(), open.end(), [](Trail* a, Trail* b) { return a->serial < b->serial; }); int shown = 0;
        for (Trail* t : open)
        {
            if (shown++ >= 4) break; uint32_t slot = (uint32_t)(t->serial % CRUMBS), n = (uint32_t)t->steps.size(), done = std::min(d->crumbs[slot].ended.load(), n), began = std::min(d->crumbs[slot].began.load(), n);
            out += Text("\nA list the card had not finished: %u of its %u steps done. The step it was on: %s.\n", done, n, done < n ? NameOf(t->steps[done]).c_str() : "its end");
            if (done) { out += "Steps before it:"; for (uint32_t i = done >= 6 ? done - 6 : 0; i < done; i++) { out += " "; out += NameOf(t->steps[i]); out += i + 1 < done ? "," : "."; } out += "\n"; }
            if (began > done + 1) out += Text("It had also begun: %s.\n", NameOf(t->steps[began - 1]).c_str());
        }
        if (open.empty()) out += "\nNo list was half done: the card was lost between pieces of work, or before it began the next.\n"; out += Text("\n%d lists handed over were not finished; %d of them had been begun.\n", sent, (int)open.size());
    }
    if (d->faults && !test)
    {
        VkDeviceFaultCountsEXT n{}; n.sType = VK_STRUCTURE_TYPE_DEVICE_FAULT_COUNTS_EXT;
        if (d->GetDeviceFaultInfoEXT(d->it, &n, nullptr) >= 0)
        {
            std::vector<VkDeviceFaultAddressInfoEXT> at(n.addressInfoCount + 1); std::vector<VkDeviceFaultVendorInfoEXT> vendor(n.vendorInfoCount + 1); n.vendorBinarySize = 0;
            VkDeviceFaultInfoEXT f{}; f.sType = VK_STRUCTURE_TYPE_DEVICE_FAULT_INFO_EXT; f.pAddressInfos = at.data(); f.pVendorInfos = vendor.data();
            if (d->GetDeviceFaultInfoEXT(d->it, &n, &f) >= 0)
            {
                if (f.description[0]) out += Text("\nThe driver says: %s\n", f.description);
                for (uint32_t i = 0; i < n.addressInfoCount && i < 8; i++) out += Text("The card %s: 0x%llX (exact to %llu bytes).\n", FaultWords(at[i].addressType), (unsigned long long)at[i].reportedAddress, (unsigned long long)at[i].addressPrecision);
                for (uint32_t i = 0; i < n.vendorInfoCount && i < 8; i++) out += Text("The driver's own code: %s (0x%llX, 0x%llX)\n", vendor[i].description, (unsigned long long)vendor[i].vendorFaultCode, (unsigned long long)vendor[i].vendorFaultData);
            }
        }
    }
    Say("the graphics card crashed: the driver told the game that its card is lost");
    if (const char* path = getenv("LTL_GPU_CRASH")) if (FILE* f = fopen(path, "we")) { fputs(out.c_str(), f); fclose(f); }
    Log("%s", out.c_str());
}

// ---- the block's thread: the level the Lab asks for, the sums four times a second, the read-back ----
template <class T> std::atomic<T>& At(size_t at) { return *(std::atomic<T>*)(g_block + at); }
int LoadedLibrary(dl_phdr_info* i, size_t, void* x)
{
    const char* n = i->dlpi_name ? strrchr(i->dlpi_name, '/') : nullptr; if (!n) return 0; n++;
    for (const char* m : { "libnvidia-ngx-dlss", "libnvidia-ngx-dlssd", "libnvidia-ngx-dlssg", "libsl.", "libffx_", "libamd_fidelityfx", "libxess" }) if (!strncmp(n, m, strlen(m))) { ((std::vector<std::string>*)x)->push_back(n); break; } return 0;
}
struct Plot { std::string n; float a, b, c; };
void Publish(double elapsed)
{
    Sums s; { std::lock_guard<std::mutex> l(g_sumsLock); s = std::move(g_sums); g_sums = Sums(); }
    if (!s.sampled)   // (the rest of an earlier frame's work: it goes with the next timed one)
    {
        std::lock_guard<std::mutex> l(g_sumsLock);
        auto over = [](auto& from, auto& into) { for (auto& [k, a] : from) { auto& to = into[k]; to.ms += a.ms; to.n += a.n; to.longest = std::max(to.longest, a.longest); } from.clear(); };
        over(s.works, g_sums.works); for (int q = 0; q < 2; q++) over(s.phases[q], g_sums.phases[q]);
    }
    double frames = (double)(s.presents ? s.presents : 1), timed = s.sampled ? (double)s.sampled : 1, secs = elapsed / 1000.0;
    std::vector<std::pair<std::string, Acc>> w(s.works.begin(), s.works.end()); std::sort(w.begin(), w.end(), [](auto& a, auto& b) { return a.second.ms > b.second.ms; }); if (w.size() > 512) w.resize(512);
    std::vector<Plot> p; auto us = [&](std::atomic<uint64_t> Counts::* m) { return (double)Take(g_pd, m) / 1000.0; };
    double pipes = (double)Take(g_pd, &Counts::pipelines), pipeMs = us(&Counts::pipelineUs), made = (double)Take(g_pd, &Counts::madeBytes), waitMs = us(&Counts::waitUs), subMs = us(&Counts::submitUs), otherMs = us(&Counts::otherWaitUs), presMs = us(&Counts::presentUs), rays = (double)Take(g_pd, &Counts::rays), builds = (double)Take(g_pd, &Counts::builds);
    p.push_back({"pipelines made", (float)(pipes / secs), (float)(pipeMs / secs), (float)((double)g_pipelineLongestUs.exchange(0) / 1000.0)}); const int making = std::max(g_makingMost.exchange(g_making.load()), g_making.load()); p.push_back({"pipelines being made", (float)making, 0, 0});
    p.push_back({"memory made", (float)(made / 1048576.0 / secs), 0, 0});
    p.push_back({"waits", (float)(waitMs / frames), (float)(presMs / frames), (float)(subMs / frames)}); p.push_back({"waits on other threads", (float)(otherMs / frames), 0, 0}); p.push_back({"ray tracing", (float)(builds / frames), (float)(rays / frames), 0});
    p.push_back({"render size", (float)g_renderW.load(), (float)g_renderH.load(), 0}); p.push_back({"output size", (float)g_outW.load(), (float)g_outH.load(), 0}); g_renderTargets = 0;   // (found again each period: a changed resolution shows)
    for (int k = 0; k < K_N; k++) p.push_back({kKind[k], (float)((double)g_kindBytes[k].load() / 1048576.0), 0, 0}); p.push_back({"video memory: pools", (float)((double)g_poolBytes.load() / 1048576.0), 0, 0});
    bool crumbs = false; { std::shared_lock<std::shared_mutex> l(g_devsLock); for (auto* d : g_devs) crumbs |= d && d->crumbs; } p.push_back({"crash breadcrumbs", crumbs ? 1.f : 0.f, 0, 0});
    std::vector<std::string> libs; dl_iterate_phdr(LoadedLibrary, &libs); for (auto& n : libs) p.push_back({"loaded: " + n, 1, 0, 0});
    // (the phases: CPU jobs, as a build with the Lab hook names the title's recording of each, "title records phase 35: g-buffer")
    LtlPhase ph[256]; uint64_t gameFrames = 0; const int phases = g_phasesTake ? g_phasesTake(ph, 256, &gameFrames) : -1;
    struct Job { std::string n; float a, b, c; }; std::vector<Job> jobs; uint32_t drawn = 0;
    const double perFrame = gameFrames ? (double)gameFrames : frames;
    for (int k = 0; k < phases; k++)
    {
        std::string n = g_phaseName ? g_phaseName(ph[k].id) : "phase " + std::to_string(ph[k].id);
        if (n.size() >= 10 && n.compare(n.size() - 10, 10, ": front end") == 0) drawn |= 2; if (n.find("g-buffer") != std::string::npos) drawn |= 4;
        jobs.push_back({"title records " + n, (float)((double)ph[k].ns / 1e6 / perFrame), (float)((double)ph[k].calls / perFrame), (float)((double)ph[k].longest / 1e6)});
    }
    std::sort(jobs.begin(), jobs.end(), [](auto& a, auto& b) { return a.a > b.a; });
    // (the card's time by the game's phase its work was recorded in: the hook's first kind; its extra, the queue)
    struct PhaseCard { std::string n; float a, b, c; uint16_t queue; }; std::vector<PhaseCard> cardPhases;
    for (int q = 0; q < 2; q++) for (auto& [id, a] : s.phases[q]) cardPhases.push_back({g_phaseName ? std::string(g_phaseName(id)) : "phase " + std::to_string(id), (float)(a.ms / timed), (float)((double)a.n / timed), (float)a.longest, (uint16_t)q});
    std::sort(cardPhases.begin(), cardPhases.end(), [](auto& a, auto& b) { return a.a > b.a; }); if (cardPhases.size() > 200) cardPhases.resize(200);
    if (phases >= 0) p.push_back({"lab hook: card work recorded in a phase", (float)g_phaseMarks.exchange(0), 0, 0});
    if (phases >= 0) p.push_back({"lab hook: render phases", 1, (float)phases, 0});
    const size_t fixed = p.size() + cardPhases.size();
    if (w.size() + jobs.size() + fixed > MAX_ENTRIES) w.resize(MAX_ENTRIES - fixed - std::min(jobs.size(), (size_t)256));
    if (w.size() + jobs.size() + fixed > MAX_ENTRIES) jobs.resize(MAX_ENTRIES - fixed - w.size()); std::vector<std::pair<uint64_t, std::string>> msgs; { std::lock_guard<std::mutex> l(g_msgLock); msgs.assign(g_msgs.begin(), g_msgs.end()); }

    auto& seq = At<uint64_t>(SEQ_AT); uint64_t q = seq.load(std::memory_order_relaxed); seq.store(q + 1, std::memory_order_relaxed); std::atomic_thread_fence(std::memory_order_release);
    struct { float period; uint32_t presents, gameFrames; float avg, max; uint32_t state, entries, messages; } head = { (float)elapsed, (uint32_t)s.presents, (uint32_t)gameFrames, s.intervals ? (float)(s.frameMsSum / (double)s.intervals) : 0.f, (float)s.frameMsMax, (making > 0 ? 1u : 0u) | drawn, (uint32_t)(cardPhases.size() + w.size() + jobs.size() + p.size()), (uint32_t)msgs.size() };
    memcpy(g_block + SNAP_AT, &head, sizeof head); size_t at = 0;
    uint16_t queue = 0; auto entry = [&](const std::string& n, float a, float b, float c, uint16_t kind) { uint8_t* e = g_block + ENTRIES_AT + at++ * ENTRY; memset(e, 0, ENTRY); memcpy(e, n.data(), std::min(n.size(), NAME - 1)); float v[3] = { a, b, c }; memcpy(e + 64, v, 12); memcpy(e + 76, &kind, 2); const uint16_t extra = kind == WORK ? NO_PHASE : kind == PHASE ? queue : 0; memcpy(e + 78, &extra, 2); };
    for (auto& x : cardPhases) { queue = x.queue; entry(x.n, x.a, x.b, x.c, PHASE); }
    for (auto& x : w) entry(x.first, (float)(x.second.ms / timed), (float)((double)x.second.n / timed), (float)x.second.longest, WORK); for (auto& x : jobs) entry(x.n, x.a, x.b, x.c, JOB); for (auto& x : p) entry(x.n, x.a, x.b, x.c, PLOT);
    for (size_t i = 0; i < msgs.size(); i++) { uint8_t* m = g_block + MSGS_AT + i * MSG; memset(m, 0, MSG); memcpy(m, &msgs[i].first, 8); memcpy(m + 8, msgs[i].second.data(), std::min(msgs[i].second.size(), MSG - 9)); }
    At<uint64_t>(WRITER_AT).store((uint64_t)NowMs(), std::memory_order_relaxed); seq.store(q + 2, std::memory_order_release);
}
void* Keep(void*)
{
    pthread_setname_np(pthread_self(), "ltl-cardtimer"); double since = NowMs(), lastLog = 0; int was = 0;
    for (;;)
    {
        usleep(20000); { std::shared_lock<std::shared_mutex> l(g_devsLock); for (auto* d : g_devs) if (d && d->pool && !d->lost) Land(d); }
        double t = NowMs(); uint64_t reader = At<uint64_t>(READER_AT).load(std::memory_order_acquire); uint32_t asked = At<uint32_t>(LEVEL_AT).load(std::memory_order_relaxed);
        int is = reader && t - (double)reader <= STALE_MS ? (int)std::min(asked, 2u) : 0;
        if (is != was)
        {
            // (a reader's first reading is of its own time, not of all that came before it)
            { std::lock_guard<std::mutex> l(g_sumsLock); g_sums = Sums(); } g_pipelineLongestUs = 0;
            for (auto m : { &Counts::pipelines, &Counts::pipelineUs, &Counts::madeBytes, &Counts::waitUs, &Counts::otherWaitUs, &Counts::submitUs, &Counts::presentUs, &Counts::rays, &Counts::builds }) Take(g_pd, m);
            since = t; g_level = is; was = is; if (g_phasesLevel) g_phasesLevel(is); Log("the Lab reads at level %d", is); continue; }
        if (t - lastLog >= 5000) { lastLog = t; Log("frames %llu, lists begun %llu, timed %llu, handed over %llu, read back %llu", (unsigned long long)g_frame.load(), (unsigned long long)g_begun.load(), (unsigned long long)g_stamped.load(), (unsigned long long)g_sent.load(), (unsigned long long)g_landed.load()); }
        if (is == 0 || t - since < PUBLISH_MS) continue; Publish(t - since); since = t;
    }
    return nullptr;
}
void Start()
{
    g_phasesTake = (PhasesTake)dlsym(RTLD_DEFAULT, "ltl_phases_take"); g_phasesLevel = (PhasesLevel)dlsym(RTLD_DEFAULT, "ltl_phases_level"); g_phaseName = (PhaseName)dlsym(RTLD_DEFAULT, "ltl_phase_name"); g_phaseNow = (PhaseNow)dlsym(RTLD_DEFAULT, "ltl_phase_now");
    g_startMs = NowMs(); if (const char* p = getenv("LTL_TIMER_LOG")) g_log = fopen(p, "ae"); if (const char* p = getenv("LTL_DRED")) g_crumbsWanted = *p != '0'; if (const char* p = getenv("LTL_TEST_REMOVE_DEVICE")) g_removeAt = atof(p);
    g_keyStart = NameIdx("(start)"); g_keyCompute = NameIdx("compute"); g_keyCopies = NameIdx("copies"); g_keyFills = NameIdx("clears and fills"); g_keyRays = NameIdx("rays sent"); g_keyBuilds = NameIdx("ray tracing structure builds"); g_keyDriver = NameIdx("driver programs (upscaler)"); g_keyLists = NameIdx("lists inside a list");
    snprintf(g_blockName, sizeof g_blockName, "/LTL-timer-%d", getpid()); int f = shm_open(g_blockName, O_CREAT | O_RDWR | O_TRUNC, 0600); if (f < 0 || ftruncate(f, SIZE)) { Log("no block: %m"); if (f >= 0) close(f); return; }
    void* m = mmap(nullptr, SIZE, PROT_READ | PROT_WRITE, MAP_SHARED, f, 0); close(f); if (m == MAP_FAILED) { Log("no block: %m"); return; }
    uint8_t* b = (uint8_t*)m; uint32_t version = 1, pid = (uint32_t)getpid(); memcpy(b + 8, &version, 4); memcpy(b + PID_AT, &pid, 4); strcpy((char*)b + BUILD_AT, "card timer"); std::atomic_thread_fence(std::memory_order_release); memcpy(b, "LTLHOOK1", 8); g_block = b;
    // (the game's signals are not for this thread: a handler of the game's may ask for the thread it runs on)
    sigset_t all, was; sigfillset(&all); pthread_sigmask(SIG_SETMASK, &all, &was); pthread_t t; const bool failed = pthread_create(&t, nullptr, Keep, nullptr); pthread_sigmask(SIG_SETMASK, &was, nullptr);
    if (failed) Log("no thread: nothing is told"); else pthread_detach(t); Log("card timer in pid %u", pid);
}
__attribute__((destructor)) void Stop() { if (!g_block || *(uint32_t*)(g_block + PID_AT) != (uint32_t)getpid()) return; shm_unlink(g_blockName); Log("the game is closing"); }   // (not by a copy the game made of itself, fork: the block is the game's)

// ---- instances and devices ----
struct Inst { void* key; VkInstance it; PFN_vkGetInstanceProcAddr next; PFN_vkDestroyInstance destroy; };
std::mutex g_instLock; auto& g_insts = *new std::vector<Inst>;
bool InstOf(const void* h, Inst& out) { std::lock_guard<std::mutex> l(g_instLock); for (auto& i : g_insts) if (i.key == KeyOf(h)) { out = i; return true; } return false; }
CALL(VkResult, CreateInstance, const VkInstanceCreateInfo* i, const VkAllocationCallbacks* a, VkInstance* out)
{
    auto* link = (VkLayerInstanceCreateInfo*)i->pNext; while (link && !(link->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO)) link = (VkLayerInstanceCreateInfo*)link->pNext;
    if (!link) return VK_ERROR_INITIALIZATION_FAILED; auto next = link->u.pLayerInfo->pfnNextGetInstanceProcAddr; link->u.pLayerInfo = link->u.pLayerInfo->pNext; auto* below = link->u.pLayerInfo;
    // (LTL_LABELS=1, when the Lab reads the card in detail: debug labels are turned on for the game, so a build that names its
    //  passes only where it can may name them. Nothing else changes: the game is told nothing it did not ask.)
    bool labels = false; for (uint32_t k = 0; k < i->enabledExtensionCount; k++) if (!strcmp(i->ppEnabledExtensionNames[k], VK_EXT_DEBUG_UTILS_EXTENSION_NAME)) labels = true;
    std::vector<const char*> names(i->ppEnabledExtensionNames, i->ppEnabledExtensionNames + i->enabledExtensionCount); VkInstanceCreateInfo mine = *i;
    const char* want = getenv("LTL_LABELS"); bool added = !labels && want && *want == '1';
    if (added) { names.push_back(VK_EXT_DEBUG_UTILS_EXTENSION_NAME); mine.enabledExtensionCount = (uint32_t)names.size(); mine.ppEnabledExtensionNames = names.data(); }
    VkResult r = ((PFN_vkCreateInstance)next(VK_NULL_HANDLE, "vkCreateInstance"))(added ? &mine : i, a, out);
    if (r && added) { added = false; link->u.pLayerInfo = below; r = ((PFN_vkCreateInstance)next(VK_NULL_HANDLE, "vkCreateInstance"))(i, a, out); }
    if (r) return r; static std::once_flag once; std::call_once(once, Start);
    if (added) { Log("debug labels turned on for the game"); labels = true; }
    Log(labels ? "the game can name its work (it turned on debug labels)" : "the game does not name its work (no debug labels): its work is told by kind");
    std::lock_guard<std::mutex> l(g_instLock); g_insts.push_back({ KeyOf(*out), *out, next, (PFN_vkDestroyInstance)next(*out, "vkDestroyInstance") }); return r;
}
CALL(void, DestroyInstance, VkInstance it, const VkAllocationCallbacks* a)
{
    Inst in; if (!it || !InstOf(it, in)) return; { std::lock_guard<std::mutex> l(g_instLock); g_insts.erase(std::remove_if(g_insts.begin(), g_insts.end(), [&](Inst& x) { return x.key == in.key; }), g_insts.end()); } in.destroy(it, a);
}
template <class T> const T* Find(const void* chain, VkStructureType type) { for (auto* s = (const VkBaseInStructure*)chain; s; s = s->pNext) if (s->sType == type) return (const T*)s; return nullptr; }
CALL(VkResult, CreateDevice, VkPhysicalDevice card, const VkDeviceCreateInfo* i, const VkAllocationCallbacks* a, VkDevice* out)
{
    auto* link = (VkLayerDeviceCreateInfo*)i->pNext; while (link && !(link->sType == VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO)) link = (VkLayerDeviceCreateInfo*)link->pNext;
    Inst in; if (!link || !InstOf(card, in)) return VK_ERROR_INITIALIZATION_FAILED; auto nextI = link->u.pLayerInfo->pfnNextGetInstanceProcAddr; auto nextD = link->u.pLayerInfo->pfnNextGetDeviceProcAddr; link->u.pLayerInfo = link->u.pLayerInfo->pNext; auto* below = link->u.pLayerInfo;
    // What this layer needs beside what the game asked for: queries reset by the program (the stamps), marks written by the card and the driver's word on a crash (the trail).
    uint32_t n = 0; auto list = (PFN_vkEnumerateDeviceExtensionProperties)nextI(in.it, "vkEnumerateDeviceExtensionProperties"); list(card, nullptr, &n, nullptr); std::vector<VkExtensionProperties> has(n); list(card, nullptr, &n, has.data());
    std::vector<const char*> names(i->ppEnabledExtensionNames, i->ppEnabledExtensionNames + i->enabledExtensionCount);
    auto want = [&](const char* e) { if (std::none_of(has.begin(), has.end(), [&](auto& x) { return !strcmp(x.extensionName, e); })) return false; if (std::none_of(names.begin(), names.end(), [&](const char* x) { return !strcmp(x, e); })) names.push_back(e); return true; };
    bool reset = want("VK_EXT_host_query_reset"), marks = g_crumbsWanted && want("VK_AMD_buffer_marker"), faults = g_crumbsWanted && want("VK_EXT_device_fault"); void* chain = (void*)i->pNext;
    VkPhysicalDeviceHostQueryResetFeatures q{}; q.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_HOST_QUERY_RESET_FEATURES; q.hostQueryReset = VK_TRUE; VkBool32 *theirs = nullptr, was = VK_FALSE;
    if (auto* f = Find<VkPhysicalDeviceVulkan12Features>(i->pNext, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES)) theirs = (VkBool32*)&f->hostQueryReset; else if (auto* g = Find<VkPhysicalDeviceHostQueryResetFeatures>(i->pNext, q.sType)) theirs = (VkBool32*)&g->hostQueryReset;
    if (reset) { if (theirs) { was = *theirs; *theirs = VK_TRUE; } else { q.pNext = chain; chain = &q; } }
    VkPhysicalDeviceFaultFeaturesEXT fault{}; fault.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FAULT_FEATURES_EXT; fault.deviceFault = VK_TRUE; if (faults && !Find<VkPhysicalDeviceFaultFeaturesEXT>(i->pNext, fault.sType)) { fault.pNext = chain; chain = &fault; }
    VkDeviceCreateInfo mine = *i; mine.pNext = chain; mine.enabledExtensionCount = (uint32_t)names.size(); mine.ppEnabledExtensionNames = names.data();
    auto create = (PFN_vkCreateDevice)nextI(in.it, "vkCreateDevice"); VkResult r = create(card, &mine, a, out); if (theirs) *theirs = was;
    if (r) { Log("the driver did not make the device with what the timer needs (%d): made as the game asked, without the timer", r); link->u.pLayerInfo = below; reset = marks = faults = false; r = create(card, i, a, out); if (r) return r; }

    auto* d = new Dev(); d->key = KeyOf(*out); d->it = *out; d->card = card; d->next = nextD;
    auto get = [&](const char* name) { PFN_vkVoidFunction f = nextD(*out, name); for (const char* end : { "KHR", "EXT" }) if (!f) f = nextD(*out, (std::string(name) + end).c_str()); return f; };
#define X(n) d->n = (PFN_vk##n)get("vk" #n);
    DEVICE_CALLS(X) OWN_CALLS(X)
#undef X
    ((PFN_vkGetPhysicalDeviceMemoryProperties)nextI(in.it, "vkGetPhysicalDeviceMemoryProperties"))(card, &d->memory); VkPhysicalDeviceProperties about; ((PFN_vkGetPhysicalDeviceProperties)nextI(in.it, "vkGetPhysicalDeviceProperties"))(card, &about); d->period = about.limits.timestampPeriod; memcpy(d->cardName, about.deviceName, sizeof d->cardName);
    auto fam = (PFN_vkGetPhysicalDeviceQueueFamilyProperties)nextI(in.it, "vkGetPhysicalDeviceQueueFamilyProperties"); n = 0; fam(card, &n, nullptr); d->families.resize(n); fam(card, &n, d->families.data());
    d->stamps = g_block && reset && d->ResetQueryPool && d->period > 0; d->faults = faults && d->GetDeviceFaultInfoEXT; if (marks && d->CmdWriteBufferMarkerAMD) CrumbsMake(d);
    Log("device on %s: work timed: %s, crash trail: %s, the driver's word on a crash: %s", d->cardName, d->stamps ? "yes" : "no", d->crumbs ? "on" : g_crumbsWanted ? "not available" : "off (DRED=0)", d->faults ? "yes" : "no");
    std::unique_lock<std::shared_mutex> l(g_devsLock); int k = 0; while (k < 16 && g_devs[k]) k++; if (k == 16) { Log("too many Vulkan devices"); return VK_ERROR_INITIALIZATION_FAILED; } g_devs[k] = d; if (k >= g_devCount) g_devCount = k + 1; return r;
}
CALL(void, DestroyDevice, VkDevice it, const VkAllocationCallbacks* a)
{
    if (!it) return; Dev* d = DevOf(it); { std::unique_lock<std::shared_mutex> l(g_devsLock); for (auto*& x : g_devs) if (x == d) x = nullptr; }
    { std::unique_lock<std::shared_mutex> l(g_cmdsLock); for (auto k = g_cmds.begin(); k != g_cmds.end();) if (k->second->d == d) k = g_cmds.erase(k); else ++k; g_cmdsGen.fetch_add(1); } d->flights.clear();
    if (d->pool) d->DestroyQueryPool(it, d->pool, nullptr); if (d->crumbBuffer) d->DestroyBuffer(it, d->crumbBuffer, nullptr); if (d->crumbMemory) d->FreeMemory(it, d->crumbMemory, nullptr); auto destroy = d->DestroyDevice; delete d; destroy(it, a);
}

// ---- which calls go through here ----
const std::unordered_map<std::string, std::pair<PFN_vkVoidFunction, PFN_vkVoidFunction Dev::*>>& Calls()
{
    static const auto* all = [] {
        auto* m = new std::unordered_map<std::string, std::pair<PFN_vkVoidFunction, PFN_vkVoidFunction Dev::*>>();
#define X(n) for (const char* end : { "", "KHR", "EXT" }) (*m)[std::string("vk" #n) + end] = { (PFN_vkVoidFunction)h_##n, (PFN_vkVoidFunction Dev::*)&Dev::n };
        DEVICE_CALLS(X)
#undef X
        return m; }();
    return *all;
}
VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL DeviceProc(VkDevice it, const char* name)
{
    if (!strcmp(name, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)DeviceProc; Dev* d = DevOf(it); if (!d) return nullptr; auto under = d->next(it, name); if (!under) return nullptr;   // (a call the game's device does not have stays missing)
    auto k = Calls().find(name); return k != Calls().end() && d->*(k->second.second) ? k->second.first : under;
}
VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL InstanceProc(VkInstance it, const char* name)
{
    if (!strcmp(name, "vkGetInstanceProcAddr")) return (PFN_vkVoidFunction)InstanceProc; if (!strcmp(name, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)DeviceProc; if (!strcmp(name, "vkCreateInstance")) return (PFN_vkVoidFunction)h_CreateInstance;
    if (!strcmp(name, "vkDestroyInstance")) return (PFN_vkVoidFunction)h_DestroyInstance; if (!strcmp(name, "vkCreateDevice")) return (PFN_vkVoidFunction)h_CreateDevice; Inst in; if (!it || !InstOf(it, in)) return nullptr;
    auto under = in.next(it, name); if (!under) return nullptr; auto k = Calls().find(name); return k != Calls().end() ? k->second.first : under;
}

}   // namespace

EXPORT VKAPI_ATTR VkResult VKAPI_CALL vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface* v)
{
    if (v->loaderLayerInterfaceVersion < 2) return VK_ERROR_INITIALIZATION_FAILED; v->loaderLayerInterfaceVersion = 2; v->pfnGetInstanceProcAddr = InstanceProc; v->pfnGetDeviceProcAddr = DeviceProc; v->pfnGetPhysicalDeviceProcAddr = nullptr; return VK_SUCCESS;
}
