// The Lab's card timer: times the graphics card's work in any build, with nothing changed in the build.
//
// The Lab loads this into a game it starts (before the game's own code runs). It hooks the few D3D12 and DXGI calls
// that say what the card is about to do, and while the Lab reads it in detail (its block's level 2), on one frame in
// four, it puts a timestamp into the game's command lists wherever the work changes kind: another set of render
// targets (named as the larp builds name them, "draws 1712x960, 6 targets and depth"), a compute program, copies.
// The timestamps are read back after the card ran them and summed; four times a second the sums go to a block of
// shared memory, Local\LTL-timer-<pid>, laid out as the Lab hook's (hook\SPEC.md), which the Lab already reads.
//
// Nothing is timed, and nothing is put into the game's lists, while the Lab does not read the block in detail: then
// each hooked call costs one load and one compare.
#define _CRT_SECURE_NO_WARNINGS
#define CINTERFACE
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX   // windows.h must not take over std::min and std::max
#include <windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <algorithm>
#include <atomic>
#include <cstdio>
#include <cstdint>
#include <deque>
#include <mutex>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <vector>

namespace {

// ---- the block (as hook/larp/lab.rs) ----
constexpr size_t SIZE = 131072, PID_AT = 12, WRITER_AT = 16, READER_AT = 24, SEQ_AT = 32, BUILD_AT = 40, LEVEL_AT = 104;
constexpr size_t SNAP_AT = 4096, ENTRIES_AT = SNAP_AT + 64, ENTRY = 80, NAME = 64, MAX_ENTRIES = 1024;
constexpr uint16_t WORK = 2, PLOT = 4, NO_PHASE = 0xFFFF;
constexpr size_t MSGS_AT = ENTRIES_AT + ENTRY * MAX_ENTRIES, MSG = 128, MAX_MSGS = 64;
constexpr uint64_t STALE_MS = 1000, PUBLISH_MS = 250, SAMPLE_EVERY = 4;

uint8_t* g_block = nullptr;
std::atomic<int> g_level{0};          // 0 not read, 1 frames, 2 detail (kept by the publishing thread)
std::atomic<uint64_t> g_frame{0};     // presents so far
std::atomic<bool> g_sampled{true};    // the frame going on now is timed
std::atomic<uint64_t> g_resets{0}, g_stampedLists{0}, g_landed{0}, g_executed{0};   // (for the log)
FILE* g_log = nullptr;
std::mutex g_logLock;

void Log(const char* fmt, ...)
{
    if (!g_log) return;
    std::lock_guard<std::mutex> l(g_logLock);
    va_list a; va_start(a, fmt); vfprintf(g_log, fmt, a); va_end(a); fputc('\n', g_log); fflush(g_log);
}

// ---- what is gathered between publishes ----
struct Acc { double ms = 0, longest = 0; uint64_t n = 0; };
struct Sums
{
    uint64_t presents = 0, sampled = 0, intervals = 0; double frameMsSum = 0, frameMsMax = 0;
    std::unordered_map<std::string, Acc> works;
};
std::mutex g_sumsLock;
Sums g_sums;
LARGE_INTEGER g_qpf, g_lastPresent{};

// Names of kinds of work: an index each (lists keep indexes, not strings).
std::mutex g_namesLock;
std::vector<std::string> g_names;
std::unordered_map<std::string, uint32_t> g_nameIdx;
uint32_t NameIdx(const std::string& s)
{
    std::lock_guard<std::mutex> l(g_namesLock);
    auto it = g_nameIdx.find(s); if (it != g_nameIdx.end()) return it->second;
    uint32_t i = (uint32_t)g_names.size(); g_names.push_back(s); g_nameIdx.emplace(s, i); return i;
}
std::string NameOf(uint32_t i) { std::lock_guard<std::mutex> l(g_namesLock); return i < g_names.size() ? g_names[i] : std::string("?"); }

// ---- views: what a render target or depth view points at ----
struct Target { UINT64 w = 0; UINT h = 0; };
SRWLOCK g_viewsLock = SRWLOCK_INIT;
std::unordered_map<SIZE_T, Target> g_rtv, g_dsv;
UINT g_rtvStep = 0;

// ---- timestamps: one heap and one read-back buffer, handed out in chunks ----
constexpr UINT CHUNK = 256, CHUNKS = 2048;
ID3D12Device* g_device = nullptr;
ID3D12QueryHeap* g_heap = nullptr;
ID3D12Resource* g_back = nullptr;
const uint64_t* g_backAt = nullptr;
std::atomic<uint8_t> g_chunkBusy[CHUNKS];
std::atomic<uint32_t> g_nextChunk{0};
std::atomic<bool> g_stampsFailed{false};

int TakeChunk()
{
    for (int tries = 0; tries < 64; tries++)
    {
        uint32_t c = g_nextChunk.fetch_add(1) % CHUNKS; uint8_t z = 0;
        if (g_chunkBusy[c].compare_exchange_strong(z, 1)) return (int)c;
    }
    return -1;   // all in flight: this list goes untimed
}
void GiveChunk(int c) { if (c >= 0) g_chunkBusy[c].store(0); }

bool MakeStamps(ID3D12Device* dev)
{
    if (g_heap || g_stampsFailed) return g_heap != nullptr;
    static std::mutex once; std::lock_guard<std::mutex> l(once);
    if (g_heap || g_stampsFailed) return g_heap != nullptr;
    D3D12_QUERY_HEAP_DESC qd{}; qd.Type = D3D12_QUERY_HEAP_TYPE_TIMESTAMP; qd.Count = CHUNK * CHUNKS;
    ID3D12QueryHeap* heap = nullptr;
    if (FAILED(ID3D12Device_CreateQueryHeap(dev, &qd, IID_ID3D12QueryHeap, (void**)&heap))) { g_stampsFailed = true; Log("no timestamp heap"); return false; }
    D3D12_HEAP_PROPERTIES hp{}; hp.Type = D3D12_HEAP_TYPE_READBACK;
    D3D12_RESOURCE_DESC rd{}; rd.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER; rd.Width = (UINT64)CHUNK * CHUNKS * 8; rd.Height = 1; rd.DepthOrArraySize = 1; rd.MipLevels = 1; rd.SampleDesc.Count = 1; rd.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    ID3D12Resource* back = nullptr;
    if (FAILED(ID3D12Device_CreateCommittedResource(dev, &hp, D3D12_HEAP_FLAG_NONE, &rd, D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_ID3D12Resource, (void**)&back)))
    { ID3D12QueryHeap_Release(heap); g_stampsFailed = true; Log("no read-back buffer"); return false; }
    void* at = nullptr; D3D12_RANGE none{0, 0};
    if (FAILED(ID3D12Resource_Map(back, 0, &none, &at))) { ID3D12Resource_Release(back); ID3D12QueryHeap_Release(heap); g_stampsFailed = true; return false; }
    g_back = back; g_backAt = (const uint64_t*)at; g_device = dev; ID3D12Device_AddRef(dev); g_heap = heap;
    Log("timestamps ready: %u in %u chunks", CHUNK * CHUNKS, CHUNKS);
    return true;
}

// ---- one recording of a list ----
struct Chunk { int idx; UINT used; };
struct Rec
{
    bool stamped = false, compute = false; ID3D12GraphicsCommandList* list = nullptr;
    std::vector<Chunk> chunks; std::vector<uint32_t> marks;   // mark i: the work from timestamp i to i+1
    uint32_t key = UINT32_MAX;                                // the kind of work now
    // what the list draws into now (as the larp builds name it)
    int targets = 0; Target first{}; bool depth = false; bool targetsKnown = false; uint32_t targetsKey = UINT32_MAX;
    ID3D12PipelineState* pso = nullptr;
    uint64_t fence = 0; ID3D12Fence* fenceObj = nullptr; double tickMs = 0;
};

SRWLOCK g_recsLock = SRWLOCK_INIT;
std::unordered_map<ID3D12GraphicsCommandList*, Rec*> g_open;     // recording now
std::unordered_map<ID3D12GraphicsCommandList*, Rec*> g_closed;   // closed, not yet run
// Goes up each time g_open changes for a list. One count for a group of lists, not one for all: with one, every list a game began or
// closed made all its threads look theirs up again, behind the lock, at every draw (about 6% of VODKA's fps).
struct alignas(64) Gen { std::atomic<uint64_t> n{0}; };
Gen g_openGens[1024];
std::atomic<uint64_t>& GenOf(ID3D12GraphicsCommandList* l) { return g_openGens[((uintptr_t)l * 0x9E3779B97F4A7C15ull) >> 54].n; }
// (what this thread found last, good until g_open changes for it: a list begun or closed on another thread has another record, or
//  none, and the one this thread knew is already freed)
thread_local ID3D12GraphicsCommandList* t_list = nullptr; thread_local Rec* t_rec = nullptr; thread_local uint64_t t_gen = 0;

Rec* RecOf(ID3D12GraphicsCommandList* l)
{
    if (t_list == l && t_gen == GenOf(l).load(std::memory_order_acquire)) return t_rec;
    AcquireSRWLockShared(&g_recsLock); uint64_t gen = GenOf(l).load(std::memory_order_relaxed);
    auto it = g_open.find(l); Rec* r = it == g_open.end() ? nullptr : it->second;
    ReleaseSRWLockShared(&g_recsLock);
    t_list = l; t_rec = r; t_gen = gen; return r;
}

void FreeRec(Rec* r) { for (auto& c : r->chunks) GiveChunk(c.idx); delete r; }

// A timestamp of `r` now, the start of work of kind `key`.
typedef void(STDMETHODCALLTYPE* EndQuery_t)(ID3D12GraphicsCommandList*, ID3D12QueryHeap*, D3D12_QUERY_TYPE, UINT);
constexpr size_t s_EndQuery = offsetof(ID3D12GraphicsCommandList6Vtbl, EndQuery) / sizeof(void*);
void Mark(Rec* r, uint32_t key)
{
    if (!r->stamped || r->key == key) return;
    if (r->chunks.empty() || r->chunks.back().used >= CHUNK)
    {
        if (r->chunks.size() >= 8) return;   // (a very long list: the rest is the last kind's)
        int c = TakeChunk(); if (c < 0) return; r->chunks.push_back({c, 0});
    }
    auto& c = r->chunks.back();
    ((EndQuery_t)(*(void***)r->list)[s_EndQuery])(r->list, g_heap, D3D12_QUERY_TYPE_TIMESTAMP, (UINT)c.idx * CHUNK + c.used); c.used++;
    r->marks.push_back(key); r->key = key;
}

uint32_t g_keyCopies = 0, g_keyStart = 0;
uint32_t TargetsKey(Rec* r)
{
    if (r->targetsKey != UINT32_MAX) return r->targetsKey;
    char s[96];
    if (!r->targetsKnown) snprintf(s, sizeof s, "draws, no target");
    else if (r->targets == 0) snprintf(s, sizeof s, "draws %llux%u, depth only", (unsigned long long)r->first.w, r->first.h);
    else snprintf(s, sizeof s, "draws %llux%u, %d target%s%s", (unsigned long long)r->first.w, r->first.h, r->targets, r->targets == 1 ? "" : "s", r->depth ? " and depth" : "");
    return r->targetsKey = NameIdx(s);
}
std::mutex g_psoLock; std::unordered_map<ID3D12PipelineState*, uint32_t> g_psoKey;
uint32_t ComputeKey(Rec* r)
{
    std::lock_guard<std::mutex> l(g_psoLock);
    auto it = g_psoKey.find(r->pso); if (it != g_psoKey.end()) return it->second;
    char s[64]; snprintf(s, sizeof s, "compute program %zu", g_psoKey.size() + 1);
    uint32_t k = NameIdx(s); g_psoKey.emplace(r->pso, k); return k;
}

// ---- the hooks ----
// Originals by vtable: objects of different classes (a build's own wrappers, another device) keep their own.
struct VtOrig { void** vt; void* orig[256]; };
VtOrig g_vts[64]; std::atomic<int> g_nvt{0}; std::mutex g_vtLock;
inline void* Orig(const void* obj, size_t slot)
{
    void** vt = *(void***)obj; int n = g_nvt.load(std::memory_order_acquire);
    for (int i = 0; i < n; i++) if (g_vts[i].vt == vt) return g_vts[i].orig[slot];
    return vt[slot];   // (not patched: the vtable's own)
}
#define ORIG(name, ret, ...) typedef ret(STDMETHODCALLTYPE* name##_t)(__VA_ARGS__); size_t s_##name = 0; void* tr_##name = nullptr;
// The original: its trampoline where the function itself is hooked (command lists), else the vtable's.
#define o_(name, obj) ((name##_t)(tr_##name ? tr_##name : Orig((obj), s_##name)))
ORIG(Reset, HRESULT, ID3D12GraphicsCommandList*, ID3D12CommandAllocator*, ID3D12PipelineState*)
ORIG(Close, HRESULT, ID3D12GraphicsCommandList*)
ORIG(DrawInstanced, void, ID3D12GraphicsCommandList*, UINT, UINT, UINT, UINT)
ORIG(DrawIndexedInstanced, void, ID3D12GraphicsCommandList*, UINT, UINT, UINT, INT, UINT)
ORIG(Dispatch, void, ID3D12GraphicsCommandList*, UINT, UINT, UINT)
ORIG(DispatchMesh, void, ID3D12GraphicsCommandList6*, UINT, UINT, UINT)
ORIG(ExecuteIndirect, void, ID3D12GraphicsCommandList*, ID3D12CommandSignature*, UINT, ID3D12Resource*, UINT64, ID3D12Resource*, UINT64)
ORIG(CopyBufferRegion, void, ID3D12GraphicsCommandList*, ID3D12Resource*, UINT64, ID3D12Resource*, UINT64, UINT64)
ORIG(CopyTextureRegion, void, ID3D12GraphicsCommandList*, const D3D12_TEXTURE_COPY_LOCATION*, UINT, UINT, UINT, const D3D12_TEXTURE_COPY_LOCATION*, const D3D12_BOX*)
ORIG(CopyResource, void, ID3D12GraphicsCommandList*, ID3D12Resource*, ID3D12Resource*)
ORIG(SetPipelineState, void, ID3D12GraphicsCommandList*, ID3D12PipelineState*)
ORIG(OMSetRenderTargets, void, ID3D12GraphicsCommandList*, UINT, const D3D12_CPU_DESCRIPTOR_HANDLE*, BOOL, const D3D12_CPU_DESCRIPTOR_HANDLE*)
ORIG(ExecuteCommandLists, void, ID3D12CommandQueue*, UINT, ID3D12CommandList* const*)
ORIG(CreateRenderTargetView, void, ID3D12Device*, ID3D12Resource*, const D3D12_RENDER_TARGET_VIEW_DESC*, D3D12_CPU_DESCRIPTOR_HANDLE)
ORIG(CreateDepthStencilView, void, ID3D12Device*, ID3D12Resource*, const D3D12_DEPTH_STENCIL_VIEW_DESC*, D3D12_CPU_DESCRIPTOR_HANDLE)
ORIG(Present, HRESULT, IDXGISwapChain*, UINT, UINT)
ORIG(Present1, HRESULT, IDXGISwapChain1*, UINT, UINT, const DXGI_PRESENT_PARAMETERS*)
ORIG(CreateSwapChainForHwnd, HRESULT, IDXGIFactory2*, IUnknown*, HWND, const DXGI_SWAP_CHAIN_DESC1*, const DXGI_SWAP_CHAIN_FULLSCREEN_DESC*, IDXGIOutput*, IDXGISwapChain1**)
ORIG(CreateSwapChain, HRESULT, IDXGIFactory*, IUnknown*, DXGI_SWAP_CHAIN_DESC*, IDXGISwapChain**)

HRESULT STDMETHODCALLTYPE H_Reset(ID3D12GraphicsCommandList* l, ID3D12CommandAllocator* a, ID3D12PipelineState* p)
{
    HRESULT hr = o_(Reset, l)(l, a, p);
    g_resets.fetch_add(1, std::memory_order_relaxed);
    bool want = g_level.load(std::memory_order_relaxed) == 2 && g_sampled.load(std::memory_order_relaxed);
    Rec* old = nullptr; Rec* r = nullptr;
    if (SUCCEEDED(hr) && want)
    {
        D3D12_COMMAND_LIST_TYPE type = ID3D12GraphicsCommandList_GetType(l);
        if ((type == D3D12_COMMAND_LIST_TYPE_DIRECT || type == D3D12_COMMAND_LIST_TYPE_COMPUTE) && (g_heap || [&] { ID3D12Device* d = nullptr; bool ok = SUCCEEDED(ID3D12GraphicsCommandList_GetDevice(l, IID_ID3D12Device, (void**)&d)) && MakeStamps(d); if (d) ID3D12Device_Release(d); return ok; }()))
        { g_stampedLists.fetch_add(1, std::memory_order_relaxed); r = new Rec(); r->list = l; r->stamped = true; r->compute = type == D3D12_COMMAND_LIST_TYPE_COMPUTE; r->pso = p; }
    }
    AcquireSRWLockExclusive(&g_recsLock);
    auto it = g_open.find(l); if (it != g_open.end()) { old = it->second; g_open.erase(it); }
    auto ct = g_closed.find(l); Rec* oldClosed = nullptr; if (ct != g_closed.end()) { oldClosed = ct->second; g_closed.erase(ct); }   // closed and never run
    if (r) g_open[l] = r;
    uint64_t gen = old || r ? GenOf(l).fetch_add(1, std::memory_order_release) + 1 : GenOf(l).load(std::memory_order_relaxed);
    ReleaseSRWLockExclusive(&g_recsLock);
    if (old) FreeRec(old); if (oldClosed) FreeRec(oldClosed);
    t_list = l; t_rec = r; t_gen = gen;
    if (r) Mark(r, g_keyStart);
    return hr;
}

HRESULT STDMETHODCALLTYPE H_Close(ID3D12GraphicsCommandList* l)
{
    Rec* r = RecOf(l);
    if (r)
    {
        Mark(r, UINT32_MAX - 1);   // the end
        for (auto& c : r->chunks) ID3D12GraphicsCommandList_ResolveQueryData(l, g_heap, D3D12_QUERY_TYPE_TIMESTAMP, (UINT)c.idx * CHUNK, c.used, g_back, (UINT64)c.idx * CHUNK * 8);
        AcquireSRWLockExclusive(&g_recsLock); g_open.erase(l); g_closed[l] = r; GenOf(l).fetch_add(1, std::memory_order_release); ReleaseSRWLockExclusive(&g_recsLock);
        t_list = nullptr; t_rec = nullptr;
    }
    return o_(Close, l)(l);
}

inline void Draw(ID3D12GraphicsCommandList* l)
{
    if (g_level.load(std::memory_order_relaxed) != 2) return;
    if (Rec* r = RecOf(l)) Mark(r, TargetsKey(r));
}
inline void Compute(ID3D12GraphicsCommandList* l)
{
    if (g_level.load(std::memory_order_relaxed) != 2) return;
    if (Rec* r = RecOf(l)) Mark(r, ComputeKey(r));
}
void STDMETHODCALLTYPE H_DrawInstanced(ID3D12GraphicsCommandList* l, UINT a, UINT b, UINT c, UINT d) { Draw(l); o_(DrawInstanced, l)(l, a, b, c, d); }
void STDMETHODCALLTYPE H_DrawIndexedInstanced(ID3D12GraphicsCommandList* l, UINT a, UINT b, UINT c, INT d, UINT e) { Draw(l); o_(DrawIndexedInstanced, l)(l, a, b, c, d, e); }
void STDMETHODCALLTYPE H_Dispatch(ID3D12GraphicsCommandList* l, UINT a, UINT b, UINT c) { Compute(l); o_(Dispatch, l)(l, a, b, c); }
void STDMETHODCALLTYPE H_DispatchMesh(ID3D12GraphicsCommandList6* l, UINT a, UINT b, UINT c) { Draw((ID3D12GraphicsCommandList*)l); o_(DispatchMesh, l)(l, a, b, c); }
void STDMETHODCALLTYPE H_ExecuteIndirect(ID3D12GraphicsCommandList* l, ID3D12CommandSignature* s, UINT n, ID3D12Resource* a, UINT64 ao, ID3D12Resource* c, UINT64 co)
{
    if (g_level.load(std::memory_order_relaxed) == 2) if (Rec* r = RecOf(l)) Mark(r, r->targetsKnown && !r->compute ? TargetsKey(r) : ComputeKey(r));
    o_(ExecuteIndirect, l)(l, s, n, a, ao, c, co);
}
inline void Copy(ID3D12GraphicsCommandList* l) { if (g_level.load(std::memory_order_relaxed) == 2) if (Rec* r = RecOf(l)) Mark(r, g_keyCopies); }
void STDMETHODCALLTYPE H_CopyBufferRegion(ID3D12GraphicsCommandList* l, ID3D12Resource* d, UINT64 a, ID3D12Resource* s, UINT64 b, UINT64 n) { Copy(l); o_(CopyBufferRegion, l)(l, d, a, s, b, n); }
void STDMETHODCALLTYPE H_CopyTextureRegion(ID3D12GraphicsCommandList* l, const D3D12_TEXTURE_COPY_LOCATION* d, UINT x, UINT y, UINT z, const D3D12_TEXTURE_COPY_LOCATION* s, const D3D12_BOX* b) { Copy(l); o_(CopyTextureRegion, l)(l, d, x, y, z, s, b); }
void STDMETHODCALLTYPE H_CopyResource(ID3D12GraphicsCommandList* l, ID3D12Resource* d, ID3D12Resource* s) { Copy(l); o_(CopyResource, l)(l, d, s); }
void STDMETHODCALLTYPE H_SetPipelineState(ID3D12GraphicsCommandList* l, ID3D12PipelineState* p)
{
    if (g_level.load(std::memory_order_relaxed) == 2) if (Rec* r = RecOf(l)) r->pso = p;
    o_(SetPipelineState, l)(l, p);
}
void NoteRenderSize(UINT n, const D3D12_CPU_DESCRIPTOR_HANDLE* rt, bool depth);
void STDMETHODCALLTYPE H_OMSetRenderTargets(ID3D12GraphicsCommandList* l, UINT n, const D3D12_CPU_DESCRIPTOR_HANDLE* rt, BOOL range, const D3D12_CPU_DESCRIPTOR_HANDLE* ds)
{
    if (n >= 3 && rt && !range) NoteRenderSize(n, rt, ds != nullptr);
    if (g_level.load(std::memory_order_relaxed) == 2)
        if (Rec* r = RecOf(l))
        {
            r->targets = (int)n; r->depth = ds != nullptr; r->targetsKnown = false; r->targetsKey = UINT32_MAX;
            SIZE_T h = 0; bool isDepth = false;
            if (n > 0 && rt) h = rt[0].ptr; else if (ds) { h = ds->ptr; isDepth = true; }
            if (h)
            {
                AcquireSRWLockShared(&g_viewsLock);
                auto& m = isDepth ? g_dsv : g_rtv; auto it = m.find(h);
                if (it != m.end()) { r->first = it->second; r->targetsKnown = true; }
                ReleaseSRWLockShared(&g_viewsLock);
            }
        }
    o_(OMSetRenderTargets, l)(l, n, rt, range, ds);
}

void NoteView(std::unordered_map<SIZE_T, Target>& m, ID3D12Resource* res, SIZE_T at)
{
    Target t{};
    if (res) { D3D12_RESOURCE_DESC d; ID3D12Resource_GetDesc(res, &d); t.w = d.Width; t.h = d.Height; }
    AcquireSRWLockExclusive(&g_viewsLock); m[at] = t; ReleaseSRWLockExclusive(&g_viewsLock);
}
void STDMETHODCALLTYPE H_CreateRenderTargetView(ID3D12Device* d, ID3D12Resource* r, const D3D12_RENDER_TARGET_VIEW_DESC* v, D3D12_CPU_DESCRIPTOR_HANDLE h) { NoteView(g_rtv, r, h.ptr); o_(CreateRenderTargetView, d)(d, r, v, h); }
void STDMETHODCALLTYPE H_CreateDepthStencilView(ID3D12Device* d, ID3D12Resource* r, const D3D12_DEPTH_STENCIL_VIEW_DESC* v, D3D12_CPU_DESCRIPTOR_HANDLE h) { NoteView(g_dsv, r, h.ptr); o_(CreateDepthStencilView, d)(d, r, v, h); }

void SubmitTook(double ms); void HookRays(ID3D12GraphicsCommandList* l);
// Lists run: after them, a signal of a fence of ours on the queue, so the read-back thread knows when they are done.
struct Flight { Rec* rec; ID3D12Fence* fence; uint64_t value; double tickMs; };
std::mutex g_flightsLock; std::deque<Flight> g_flights;
std::mutex g_fencesLock; std::unordered_map<ID3D12CommandQueue*, std::pair<ID3D12Fence*, uint64_t>> g_fences;

void STDMETHODCALLTYPE H_ExecuteCommandLists(ID3D12CommandQueue* q, UINT n, ID3D12CommandList* const* lists)
{
    std::vector<Rec*> mine;
    if (n && !g_closed.empty())
    {
        AcquireSRWLockExclusive(&g_recsLock);
        for (UINT i = 0; i < n; i++)
        {
            auto it = g_closed.find((ID3D12GraphicsCommandList*)lists[i]);
            if (it != g_closed.end()) { mine.push_back(it->second); g_closed.erase(it); }
        }
        ReleaseSRWLockExclusive(&g_recsLock);
    }
    LARGE_INTEGER t0, t1; QueryPerformanceCounter(&t0);
    o_(ExecuteCommandLists, q)(q, n, lists);
    QueryPerformanceCounter(&t1); SubmitTook((double)(t1.QuadPart - t0.QuadPart) * 1000.0 / (double)g_qpf.QuadPart);
    if (mine.empty()) return;
    std::lock_guard<std::mutex> l(g_fencesLock);
    auto& f = g_fences[q];
    if (!f.first)
    {
        ID3D12Device* d = nullptr; ID3D12CommandQueue_GetDevice(q, IID_ID3D12Device, (void**)&d);
        if (!d || FAILED(ID3D12Device_CreateFence(d, 0, D3D12_FENCE_FLAG_NONE, IID_ID3D12Fence, (void**)&f.first))) f.first = nullptr;
        if (d) ID3D12Device_Release(d);
        if (!f.first) { for (auto* r : mine) FreeRec(r); return; }
    }
    UINT64 freq = 0; ID3D12CommandQueue_GetTimestampFrequency(q, &freq);
    double tickMs = freq ? 1000.0 / (double)freq : 0;
    ID3D12CommandQueue_Signal(q, f.first, ++f.second);
    g_executed.fetch_add(mine.size(), std::memory_order_relaxed);
    std::lock_guard<std::mutex> fl(g_flightsLock);
    for (auto* r : mine) g_flights.push_back({r, f.first, f.second, tickMs});
}

// The timestamps of runs that ended: each stretch to its kind of work.
void Land()
{
    for (;;)
    {
        Flight f;
        {
            std::lock_guard<std::mutex> l(g_flightsLock);
            if (g_flights.empty()) return;
            f = g_flights.front();
            if (ID3D12Fence_GetCompletedValue(f.fence) < f.value) return;
            g_flights.pop_front();
        }
        Rec* r = f.rec; std::vector<uint64_t> t;
        // Compute is named by the draws it follows on its queue (lists land in the order the queue ran them): the
        // same in every build, where its programs are not.
        static std::unordered_map<ID3D12Fence*, std::string> lastDraw; std::string& last = lastDraw[f.fence];
        for (auto& c : r->chunks) for (UINT i = 0; i < c.used; i++) t.push_back(g_backAt[(size_t)c.idx * CHUNK + i]);
        if (f.tickMs > 0 && t.size() >= 2)
        {
            std::lock_guard<std::mutex> l(g_sumsLock);
            for (size_t i = 0; i + 1 < t.size() && i < r->marks.size(); i++)
            {
                if (t[i + 1] < t[i]) continue;
                double ms = (double)(t[i + 1] - t[i]) * f.tickMs;
                std::string name = r->marks[i] == g_keyStart ? std::string("before the list's first work (barriers, clears)") : NameOf(r->marks[i]);
                if (name.compare(0, 6, "draws ") == 0) last = name;
                else if (name.compare(0, 16, "compute program ") == 0) name = r->compute ? std::string("async compute") : "compute after " + (last.empty() ? std::string("the frame's start") : last);
                if (r->compute && name != "async compute") name += " (compute queue)";
                auto& a = g_sums.works[name]; a.ms += ms; a.n++; if (ms > a.longest) a.longest = ms;
            }
        }
        g_landed.fetch_add(1, std::memory_order_relaxed);
        FreeRec(r);
    }
}

HRESULT STDMETHODCALLTYPE H_Present(IDXGISwapChain* s, UINT a, UINT b);
void FrameEnded(double ms, IDXGISwapChain* s);
void Presented(IDXGISwapChain* sc)
{
    uint64_t f = g_frame.fetch_add(1) + 1;
    LARGE_INTEGER now; QueryPerformanceCounter(&now);
    {
        std::lock_guard<std::mutex> l(g_sumsLock);
        g_sums.presents++; if (g_sampled.load(std::memory_order_relaxed)) g_sums.sampled++;
        if (g_lastPresent.QuadPart)
        {
            double ms = (double)(now.QuadPart - g_lastPresent.QuadPart) * 1000.0 / (double)g_qpf.QuadPart;
            g_sums.frameMsSum += ms; g_sums.intervals++; if (ms > g_sums.frameMsMax) g_sums.frameMsMax = ms;
        }
        g_lastPresent = now;
    }
    {
        static LARGE_INTEGER last{}; double ms = last.QuadPart ? (double)(now.QuadPart - last.QuadPart) * 1000.0 / (double)g_qpf.QuadPart : 0; last = now;
        FrameEnded(ms, sc);
    }
    g_sampled.store(f % SAMPLE_EVERY == 0, std::memory_order_relaxed);
}
void PresentTook(double ms); void CardLost(HRESULT why);
inline bool Lost(HRESULT hr) { return hr == DXGI_ERROR_DEVICE_REMOVED || hr == DXGI_ERROR_DEVICE_RESET || hr == DXGI_ERROR_DEVICE_HUNG; }
HRESULT STDMETHODCALLTYPE H_Present(IDXGISwapChain* s, UINT a, UINT b)
{
    LARGE_INTEGER t0, t1; QueryPerformanceCounter(&t0);
    HRESULT hr = o_(Present, s)(s, a, b);
    QueryPerformanceCounter(&t1);
    if (Lost(hr)) CardLost(hr);
    if (!(b & DXGI_PRESENT_TEST)) { PresentTook((double)(t1.QuadPart - t0.QuadPart) * 1000.0 / (double)g_qpf.QuadPart); Presented(s); }
    return hr;
}
HRESULT STDMETHODCALLTYPE H_Present1(IDXGISwapChain1* s, UINT a, UINT b, const DXGI_PRESENT_PARAMETERS* p)
{
    LARGE_INTEGER t0, t1; QueryPerformanceCounter(&t0);
    HRESULT hr = o_(Present1, s)(s, a, b, p);
    QueryPerformanceCounter(&t1);
    if (Lost(hr)) CardLost(hr);
    if (!(b & DXGI_PRESENT_TEST)) { PresentTook((double)(t1.QuadPart - t0.QuadPart) * 1000.0 / (double)g_qpf.QuadPart); Presented((IDXGISwapChain*)s); }
    return hr;
}

// ---- putting hooks into vtables ----
void PatchSlot(void** vt, size_t slot, void* hook)
{
    std::lock_guard<std::mutex> l(g_vtLock);
    if (vt[slot] == hook) return;
    int n = g_nvt.load(std::memory_order_relaxed), i = 0;
    for (; i < n; i++) if (g_vts[i].vt == vt) break;
    if (i == n)
    {
        if (n >= 64) { Log("too many vtables"); return; }
        g_vts[n].vt = vt; for (size_t k = 0; k < 256; k++) g_vts[n].orig[k] = nullptr;
    }
    DWORD was; if (!VirtualProtect(&vt[slot], sizeof(void*), PAGE_READWRITE, &was)) { Log("a vtable slot could not be written"); return; }
    g_vts[i].orig[slot] = vt[slot];
    if (i == n)
    {
        g_nvt.store(n + 1, std::memory_order_release);
        auto mod = [](void* at) { static thread_local char name[MAX_PATH]; HMODULE m = nullptr; name[0] = 0;
            if (GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCSTR)at, &m)) { GetModuleFileNameA(m, name, MAX_PATH); char* b = strrchr(name, '\\'); return std::string(b ? b + 1 : name); }
            return std::string("(heap)"); };
        Log("vtable %p in %s hooked, slot %zu was %p in %s", (void*)vt, mod(vt).c_str(), slot, vt[slot], mod(vt[slot]).c_str());
    }
    vt[slot] = hook;
    VirtualProtect(&vt[slot], sizeof(void*), was, &was);
}
#define PATCH(obj, Vtbl, member, name) do { s_##name = offsetof(Vtbl, member) / sizeof(void*); PatchSlot(*(void***)(obj), s_##name, (void*)H_##name); } while (0)

void HookSwapChain(IDXGISwapChain* s)
{
    PATCH(s, IDXGISwapChainVtbl, Present, Present);
    IDXGISwapChain1* s1 = nullptr;
    if (SUCCEEDED(IDXGISwapChain_QueryInterface(s, IID_IDXGISwapChain1, (void**)&s1))) { PATCH(s1, IDXGISwapChain1Vtbl, Present1, Present1); IDXGISwapChain1_Release(s1); }
}
HRESULT STDMETHODCALLTYPE H_CreateSwapChainForHwnd(IDXGIFactory2* f, IUnknown* d, HWND w, const DXGI_SWAP_CHAIN_DESC1* a, const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* b, IDXGIOutput* o, IDXGISwapChain1** s)
{
    HRESULT hr = o_(CreateSwapChainForHwnd, f)(f, d, w, a, b, o, s);
    if (SUCCEEDED(hr) && s && *s) { HookSwapChain((IDXGISwapChain*)*s); Log("swap chain hooked"); }
    return hr;
}
HRESULT STDMETHODCALLTYPE H_CreateSwapChain(IDXGIFactory* f, IUnknown* d, DXGI_SWAP_CHAIN_DESC* a, IDXGISwapChain** s)
{
    HRESULT hr = o_(CreateSwapChain, f)(f, d, a, s);
    if (SUCCEEDED(hr) && s && *s) { HookSwapChain(*s); Log("swap chain hooked"); }
    return hr;
}
void HookFactory(void* factory)
{
    IDXGIFactory2* f2 = nullptr;
    if (SUCCEEDED(IUnknown_QueryInterface((IUnknown*)factory, IID_IDXGIFactory2, (void**)&f2)))
    {
        PATCH(f2, IDXGIFactory2Vtbl, CreateSwapChainForHwnd, CreateSwapChainForHwnd);
        PATCH(f2, IDXGIFactory2Vtbl, CreateSwapChain, CreateSwapChain);
        IDXGIFactory2_Release(f2);
    }
}


// ---- hooks in the function itself (command lists: the runtime gives each list a vtable of its own, so the functions
// they all point at are hooked, not the vtables) ----
uint8_t* g_near = nullptr; size_t g_nearUsed = 0; std::mutex g_nearLock;
uint8_t* NearAlloc(uint8_t* to, size_t n)
{
    std::lock_guard<std::mutex> l(g_nearLock);
    if (g_near && g_nearUsed + n <= 65536 && llabs((long long)(g_near - to)) < 0x70000000LL) { auto* at = g_near + g_nearUsed; g_nearUsed += (n + 15) & ~15ull; return at; }
    SYSTEM_INFO si; GetSystemInfo(&si);
    for (long long off = 0x10000; off < 0x70000000LL; off += 0x10000)
        for (int dir = -1; dir <= 1; dir += 2)
        {
            auto* at = (uint8_t*)(((uintptr_t)to + dir * off) & ~0xFFFFull);
            if ((uintptr_t)at < (uintptr_t)si.lpMinimumApplicationAddress || (uintptr_t)at > (uintptr_t)si.lpMaximumApplicationAddress) continue;
            if (void* m = VirtualAlloc(at, 65536, MEM_RESERVE | MEM_COMMIT, PAGE_EXECUTE_READWRITE)) { g_near = (uint8_t*)m; g_nearUsed = (n + 15) & ~15ull; return g_near; }
        }
    return nullptr;
}
// The length of the instruction at p (the common ones of a function's start); 0 if not known. rip: where a
// RIP-relative 32-bit displacement is in it (or -1).
int InsnLen(const uint8_t* p, int& rip)
{
    rip = -1; int i = 0; bool w = false, opsz = false;
    while (p[i] == 0x66 || p[i] == 0xF2 || p[i] == 0xF3 || p[i] == 0xF0) { if (p[i] == 0x66) opsz = true; i++; }
    if ((p[i] & 0xF0) == 0x40) { w = (p[i] & 8) != 0; i++; }
    uint8_t op = p[i++]; int imm = 0; bool modrm = false;
    if (op >= 0x50 && op <= 0x5F) return i;
    if (op == 0x90) return i;
    if (op >= 0xB8 && op <= 0xBF) return i + (w ? 8 : 4);
    if (op == 0x6A) return i + 1;
    if (op == 0x68) return i + 4;
    switch (op)
    {
    case 0x88: case 0x89: case 0x8A: case 0x8B: case 0x8D: case 0x84: case 0x85: case 0x31: case 0x33: case 0x29: case 0x2B:
    case 0x01: case 0x03: case 0x39: case 0x3B: case 0x21: case 0x23: case 0x09: case 0x0B: case 0x87: case 0x63: case 0x38: case 0x3A:
        modrm = true; break;
    case 0x80: case 0x83: case 0xC6: modrm = true; imm = 1; break;
    case 0x81: case 0xC7: modrm = true; imm = opsz ? 2 : 4; break;
    case 0xF6: modrm = true; imm = ((p[i] >> 3) & 7) < 2 ? 1 : 0; break;
    case 0xF7: modrm = true; imm = ((p[i] >> 3) & 7) < 2 ? (opsz ? 2 : 4) : 0; break;
    case 0xFF: { int r = (p[i] >> 3) & 7; if (r == 2 || r == 4) return 0; modrm = true; break; }   // (no calls or jumps)
    case 0x0F:
    {
        uint8_t o2 = p[i++];
        if (o2 == 0xC1 || o2 == 0xB1 || o2 == 0xB6 || o2 == 0xB7 || o2 == 0xBE || o2 == 0xBF || o2 == 0x1F || o2 == 0x10 || o2 == 0x11 || o2 == 0x28 || o2 == 0x29 || o2 == 0x57 || o2 == 0x18 || o2 == 0x0D || (o2 >= 0x40 && o2 <= 0x4F)) { modrm = true; break; }
        return 0;
    }
    default: return 0;
    }
    if (modrm)
    {
        uint8_t m = p[i++]; int mod = m >> 6, rm = m & 7;
        if (mod != 3 && rm == 4) { uint8_t sib = p[i++]; if (mod == 0 && (sib & 7) == 5) i += 4; }
        if (mod == 1) i += 1; else if (mod == 2) i += 4; else if (mod == 0 && rm == 5) { rip = i; i += 4; }
    }
    return i + imm;
}
// Hooks the function at `target` to go to `hook`; *was: how to call the function as it was (null: not hooked). It is
// written before the function is changed: another thread may call the function, and so the hook, at that very moment.
void InlineHook(uint8_t* target, void* hook, const char* name, void** was)
{
    static std::mutex one; std::lock_guard<std::mutex> g(one);   // (one at a time: two functions can share a page, and its protection)
    for (int hops = 0; hops < 4; hops++)   // (a jump at the start: hook where it goes)
    {
        if (target[0] == 0xE9) target = target + 5 + *(int32_t*)(target + 1);
        else if (target[0] == 0xEB) target = target + 2 + (int8_t)target[1];
        else if (target[0] == 0xFF && target[1] == 0x25) target = *(uint8_t**)(target + 6 + *(int32_t*)(target + 2));
        else break;
    }
    int len = 0, rips[8], nrip = 0;
    while (len < 5)
    {
        int rip; int n = InsnLen(target + len, rip);
        if (!n) { Log("%s: its start is not known (%02X %02X %02X %02X %02X %02X %02X %02X): not hooked", name, target[0], target[1], target[2], target[3], target[4], target[5], target[6], target[7]); return; }
        if (rip >= 0) rips[nrip++] = len + rip;
        len += n;
    }
    uint8_t* stub = NearAlloc(target, len + 14 + 14);
    if (!stub) { Log("%s: no room near it: not hooked", name); return; }
    // the trampoline: the moved instructions, then a jump back
    memcpy(stub, target, len);
    for (int k = 0; k < nrip; k++) { int at = rips[k]; int32_t d = *(int32_t*)(target + at); long long abs = (long long)(target + at + 4) + d; long long nd = abs - (long long)(stub + at + 4); if (nd != (int32_t)nd) { Log("%s: too far to move: not hooked", name); return; } *(int32_t*)(stub + at) = (int32_t)nd; }
    uint8_t* back = stub + len; back[0] = 0xFF; back[1] = 0x25; *(int32_t*)(back + 2) = 0; *(uint8_t**)(back + 6) = target + len;
    // the relay: a jump to the hook (anywhere)
    uint8_t* relay = back + 14; relay[0] = 0xFF; relay[1] = 0x25; *(int32_t*)(relay + 2) = 0; *(void**)(relay + 6) = hook;
    FlushInstructionCache(GetCurrentProcess(), stub, len + 28);
    DWORD had; if (!VirtualProtect(target, 16, PAGE_EXECUTE_READWRITE, &had)) return;
    *was = stub; std::atomic_thread_fence(std::memory_order_seq_cst);
    // (the jump, and the three bytes after it as they are, in one write: a thread that calls the function now sees the old start or the new one, never half of each)
    LONG64 start; memcpy(&start, target, 8); auto* patch = (uint8_t*)&start; patch[0] = 0xE9; int32_t to = (int32_t)(relay - (target + 5)); memcpy(patch + 1, &to, 4);
    InterlockedExchange64((LONG64*)target, start);
    VirtualProtect(target, 16, had, &had); FlushInstructionCache(GetCurrentProcess(), target, len);
    Log("%s hooked in the function (%d bytes moved)", name, len);
}
#define INLINE(obj, Vtbl, member, name) do { if (!tr_##name) { s_##name = offsetof(Vtbl, member) / sizeof(void*); InlineHook((uint8_t*)(*(void***)(obj))[s_##name], (void*)H_##name, #name, &tr_##name); } } while (0)
std::mutex g_listHookLock;
void HookList(ID3D12GraphicsCommandList* l)
{
    if (tr_Reset) return;
    std::lock_guard<std::mutex> g(g_listHookLock);
    typedef ID3D12GraphicsCommandList6Vtbl V;
    INLINE(l, V, Close, Close);
    INLINE(l, V, DrawInstanced, DrawInstanced); INLINE(l, V, DrawIndexedInstanced, DrawIndexedInstanced);
    INLINE(l, V, Dispatch, Dispatch); INLINE(l, V, ExecuteIndirect, ExecuteIndirect);
    ID3D12GraphicsCommandList6* l6 = nullptr;
    if (SUCCEEDED(ID3D12GraphicsCommandList_QueryInterface(l, IID_ID3D12GraphicsCommandList6, (void**)&l6))) { INLINE(l6, V, DispatchMesh, DispatchMesh); ID3D12GraphicsCommandList6_Release(l6); }
    INLINE(l, V, CopyBufferRegion, CopyBufferRegion); INLINE(l, V, CopyTextureRegion, CopyTextureRegion); INLINE(l, V, CopyResource, CopyResource);
    INLINE(l, V, SetPipelineState, SetPipelineState); INLINE(l, V, OMSetRenderTargets, OMSetRenderTargets);
    HookRays(l);
    INLINE(l, V, Reset, Reset);   // (last: it says the list hooks are in)
}
void HookQueue(ID3D12CommandQueue* q) { PATCH(q, ID3D12CommandQueueVtbl, ExecuteCommandLists, ExecuteCommandLists); }

// Every list and queue the program makes: their vtables hooked (a class not seen before is hooked when first made).
ORIG(CreateCommandList, HRESULT, ID3D12Device*, UINT, D3D12_COMMAND_LIST_TYPE, ID3D12CommandAllocator*, ID3D12PipelineState*, REFIID, void**)
ORIG(CreateCommandList1, HRESULT, ID3D12Device4*, UINT, D3D12_COMMAND_LIST_TYPE, D3D12_COMMAND_LIST_FLAGS, REFIID, void**)
ORIG(CreateCommandQueue, HRESULT, ID3D12Device*, const D3D12_COMMAND_QUEUE_DESC*, REFIID, void**)
void Made(void* obj, bool list)
{
    if (!obj) return;
    if (list)
    {
        ID3D12GraphicsCommandList* l = nullptr;
        if (SUCCEEDED(IUnknown_QueryInterface((IUnknown*)obj, IID_ID3D12GraphicsCommandList, (void**)&l))) { HookList(l); ID3D12GraphicsCommandList_Release(l); }
    }
    else
    {
        ID3D12CommandQueue* q = nullptr;
        if (SUCCEEDED(IUnknown_QueryInterface((IUnknown*)obj, IID_ID3D12CommandQueue, (void**)&q))) { HookQueue(q); ID3D12CommandQueue_Release(q); }
    }
}
HRESULT STDMETHODCALLTYPE H_CreateCommandList(ID3D12Device* d, UINT m, D3D12_COMMAND_LIST_TYPE t, ID3D12CommandAllocator* a, ID3D12PipelineState* p, REFIID riid, void** out)
{
    HRESULT hr = o_(CreateCommandList, d)(d, m, t, a, p, riid, out);
    if (SUCCEEDED(hr) && out && (t == D3D12_COMMAND_LIST_TYPE_DIRECT || t == D3D12_COMMAND_LIST_TYPE_COMPUTE)) Made(*out, true);
    return hr;
}
HRESULT STDMETHODCALLTYPE H_CreateCommandList1(ID3D12Device4* d, UINT m, D3D12_COMMAND_LIST_TYPE t, D3D12_COMMAND_LIST_FLAGS f, REFIID riid, void** out)
{
    HRESULT hr = o_(CreateCommandList1, d)(d, m, t, f, riid, out);
    if (SUCCEEDED(hr) && out && (t == D3D12_COMMAND_LIST_TYPE_DIRECT || t == D3D12_COMMAND_LIST_TYPE_COMPUTE)) Made(*out, true);
    return hr;
}
HRESULT STDMETHODCALLTYPE H_CreateCommandQueue(ID3D12Device* d, const D3D12_COMMAND_QUEUE_DESC* desc, REFIID riid, void** out)
{
    HRESULT hr = o_(CreateCommandQueue, d)(d, desc, riid, out);
    if (SUCCEEDED(hr) && out) Made(*out, false);
    return hr;
}

// ======== readings that need no names: the same in every build, counters only (cheap at every level) ========
inline double NowMs() { LARGE_INTEGER t; QueryPerformanceCounter(&t); return (double)t.QuadPart * 1000.0 / (double)g_qpf.QuadPart; }
double g_startMs = 0;
struct Counts { std::atomic<uint64_t> pipelines{0}, pipelineUs{0}, madeBytes{0}, waitUs{0}, otherWaitUs{0}, submitUs{0}, presentUs{0}, rays{0}, builds{0}, frames{0}; };
std::atomic<DWORD> g_presentTid{0};   // (the thread that shows frames: its waits hold the frame back; other threads' waits may not)
Counts g_fr;   // the frame going on now (taken at each present)
Counts g_pd;   // since the last publish
std::atomic<uint64_t> g_pipelineLongestUs{0};
inline void Add(std::atomic<uint64_t> Counts::* m, uint64_t v) { (g_fr.*m).fetch_add(v, std::memory_order_relaxed); (g_pd.*m).fetch_add(v, std::memory_order_relaxed); }
inline uint64_t Take(Counts& c, std::atomic<uint64_t> Counts::* m) { return (c.*m).exchange(0, std::memory_order_relaxed); }
inline void Waited(double ms) { Add(GetCurrentThreadId() == g_presentTid.load(std::memory_order_relaxed) ? &Counts::waitUs : &Counts::otherWaitUs, (uint64_t)(ms * 1000)); }

// Messages for the Lab (the block's message list): stutters and their causes, the card's crash.
std::mutex g_msgLock; std::deque<std::pair<uint64_t, std::string>> g_msgs;
void Say(const std::string& m)
{
    Log("%s", m.c_str());
    std::lock_guard<std::mutex> l(g_msgLock);
    g_msgs.push_back({(uint64_t)(NowMs() - g_startMs), m}); while (g_msgs.size() > 64) g_msgs.pop_front();
}

std::atomic<uint32_t> g_renderW{0}, g_renderH{0}, g_renderTargets{0}, g_outW{0}, g_outH{0};
void PresentTook(double ms) { g_presentTid.store(GetCurrentThreadId(), std::memory_order_relaxed); Add(&Counts::presentUs, (uint64_t)(ms * 1000)); }
void SubmitTook(double ms) { Add(&Counts::submitUs, (uint64_t)(ms * 1000)); }

// A frame that took much longer than the frames before it: a stutter, with what the Lab saw happen in it.
void FrameEnded(double ms, IDXGISwapChain* sc)
{
    static double usual = 0; static uint64_t n = 0;
    uint64_t pipes = Take(g_fr, &Counts::pipelines), pipeUs = Take(g_fr, &Counts::pipelineUs), made = Take(g_fr, &Counts::madeBytes),
             waitUs = Take(g_fr, &Counts::waitUs), subUs = Take(g_fr, &Counts::submitUs), presUs = Take(g_fr, &Counts::presentUs);
    Take(g_fr, &Counts::rays); Take(g_fr, &Counts::builds); Take(g_fr, &Counts::otherWaitUs);
    g_pd.frames.fetch_add(1, std::memory_order_relaxed);
    if (ms <= 0) return;
    n++;
    bool spike = n > 30 && usual > 0 && ms > 40 && ms > usual * 2.5;
    if (spike)
    {
        char b[256]; std::string why;
        auto add = [&](const char* t) { if (!why.empty()) why += ", "; why += t; };
        if (pipes) { snprintf(b, sizeof b, "%llu shader%s built (%.1f s across threads)", (unsigned long long)pipes, pipes == 1 ? "" : "s", pipeUs / 1e6); add(b); }
        if (made >= (8ull << 20)) { snprintf(b, sizeof b, "%.0f MB video memory made", made / 1048576.0); add(b); }
        if (waitUs >= 5000) { snprintf(b, sizeof b, "waited %.0f ms for the card", waitUs / 1000.0); add(b); }
        if (presUs >= 10000) { snprintf(b, sizeof b, "present took %.0f ms", presUs / 1000.0); add(b); }
        if (subUs >= 5000) { snprintf(b, sizeof b, "submit took %.0f ms", subUs / 1000.0); add(b); }
        if (why.empty()) why = "nothing on the card's side: the game's own CPU work";
        snprintf(b, sizeof b, "stutter: %.0f ms (usually %.0f): ", ms, usual);
        Say(std::string(b) + why);
        usual = usual * 0.95 + std::min(ms, usual * 2.5) * 0.05;   // (a little: a game that stays slower, out of its menu, soon has that as its usual)
    }
    else usual = usual > 0 ? usual * 0.95 + ms * 0.05 : ms;
    // the output size (the swap chain), now and then
    static uint64_t sizeAt = 0;
    if (sc && n - sizeAt >= 120) { sizeAt = n; DXGI_SWAP_CHAIN_DESC d{}; if (SUCCEEDED(IDXGISwapChain_GetDesc(sc, &d))) { g_outW = d.BufferDesc.Width; g_outH = d.BufferDesc.Height; } }
}

// ---- the render size: what the draws with the most targets draw into (the g-buffer) ----
void NoteRenderSize(UINT n, const D3D12_CPU_DESCRIPTOR_HANDLE* rt, bool depth)
{
    uint32_t score = n * 2 + (depth ? 1 : 0);
    if (score < g_renderTargets.load(std::memory_order_relaxed)) return;
    AcquireSRWLockShared(&g_viewsLock);
    auto it = g_rtv.find(rt[0].ptr); Target t{}; bool ok = it != g_rtv.end(); if (ok) t = it->second;
    ReleaseSRWLockShared(&g_viewsLock);
    if (!ok || !t.w) return;
    g_renderTargets = score; g_renderW = (uint32_t)t.w; g_renderH = t.h;
}

// ---- shader pipelines made (compiled, or taken from a cache) ----
template <class F> HRESULT TimedPipeline(F f)
{
    double t = NowMs(); HRESULT hr = f(); uint64_t us = (uint64_t)((NowMs() - t) * 1000);
    Add(&Counts::pipelines, 1); Add(&Counts::pipelineUs, us);
    uint64_t was = g_pipelineLongestUs.load(std::memory_order_relaxed);
    while (us > was && !g_pipelineLongestUs.compare_exchange_weak(was, us)) {}
    return hr;
}
ORIG(CreateGraphicsPipelineState, HRESULT, ID3D12Device*, const D3D12_GRAPHICS_PIPELINE_STATE_DESC*, REFIID, void**)
ORIG(CreateComputePipelineState, HRESULT, ID3D12Device*, const D3D12_COMPUTE_PIPELINE_STATE_DESC*, REFIID, void**)
ORIG(CreatePipelineState, HRESULT, ID3D12Device2*, const D3D12_PIPELINE_STATE_STREAM_DESC*, REFIID, void**)
ORIG(CreateStateObject, HRESULT, ID3D12Device5*, const D3D12_STATE_OBJECT_DESC*, REFIID, void**)
HRESULT STDMETHODCALLTYPE H_CreateGraphicsPipelineState(ID3D12Device* d, const D3D12_GRAPHICS_PIPELINE_STATE_DESC* a, REFIID r, void** o) { return TimedPipeline([&] { return o_(CreateGraphicsPipelineState, d)(d, a, r, o); }); }
HRESULT STDMETHODCALLTYPE H_CreateComputePipelineState(ID3D12Device* d, const D3D12_COMPUTE_PIPELINE_STATE_DESC* a, REFIID r, void** o) { return TimedPipeline([&] { return o_(CreateComputePipelineState, d)(d, a, r, o); }); }
HRESULT STDMETHODCALLTYPE H_CreatePipelineState(ID3D12Device2* d, const D3D12_PIPELINE_STATE_STREAM_DESC* a, REFIID r, void** o) { return TimedPipeline([&] { return o_(CreatePipelineState, d)(d, a, r, o); }); }
HRESULT STDMETHODCALLTYPE H_CreateStateObject(ID3D12Device5* d, const D3D12_STATE_OBJECT_DESC* a, REFIID r, void** o) { return TimedPipeline([&] { return o_(CreateStateObject, d)(d, a, r, o); }); }

// ---- video memory by kind: what the game makes, less what it lets go ----
enum { K_TEX, K_TARGETS, K_RAY, K_BUF, K_STAGE, K_N };
const char* kKind[K_N] = { "video memory: textures", "video memory: render targets", "video memory: ray tracing", "video memory: buffers", "memory: upload and read-back" };
std::atomic<int64_t> g_kindBytes[K_N]; std::atomic<int64_t> g_poolBytes{0};
SRWLOCK g_memLock = SRWLOCK_INIT;
std::unordered_map<void*, std::pair<int, uint64_t>> g_res;            // committed and placed resources
std::unordered_map<void*, std::pair<uint64_t, bool>> g_pools;         // heaps: their size, on the CPU's side
ID3D12Device* g_dev = nullptr;
bool CpuSide(const D3D12_HEAP_PROPERTIES* p) { return p && (p->Type == D3D12_HEAP_TYPE_UPLOAD || p->Type == D3D12_HEAP_TYPE_READBACK || (p->Type == D3D12_HEAP_TYPE_CUSTOM && p->MemoryPoolPreference == D3D12_MEMORY_POOL_L0)); }
int KindOf(const D3D12_RESOURCE_DESC* d, bool cpu, D3D12_RESOURCE_STATES st)
{
    if (cpu) return K_STAGE;
    if (d->Dimension == D3D12_RESOURCE_DIMENSION_BUFFER) return (d->Flags & D3D12_RESOURCE_FLAG_RAYTRACING_ACCELERATION_STRUCTURE) || st == D3D12_RESOURCE_STATE_RAYTRACING_ACCELERATION_STRUCTURE ? K_RAY : K_BUF;
    return (d->Flags & (D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET | D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL)) ? K_TARGETS : K_TEX;
}
uint64_t SizeOf(const D3D12_RESOURCE_DESC* d)
{
    if (!g_dev || !d) return 0;
    if (d->Dimension == D3D12_RESOURCE_DIMENSION_BUFFER) return d->Width;
    D3D12_RESOURCE_ALLOCATION_INFO i{}; ID3D12Device_GetResourceAllocationInfo(g_dev, &i, 0, 1, d);
    return i.SizeInBytes == UINT64_MAX ? 0 : i.SizeInBytes;
}
void HookRelease(void* obj);
void NoteResource(void* obj, const D3D12_RESOURCE_DESC* d, bool cpu, D3D12_RESOURCE_STATES st, bool committed)
{
    if (!obj || !d) return;
    int k = KindOf(d, cpu, st); uint64_t b = SizeOf(d);
    AcquireSRWLockExclusive(&g_memLock);
    auto& e = g_res[obj]; if (e.second) g_kindBytes[e.first] -= (int64_t)e.second;
    e = {k, b}; g_kindBytes[k] += (int64_t)b;
    ReleaseSRWLockExclusive(&g_memLock);
    if (committed) Add(&Counts::madeBytes, b);
    HookRelease(obj);
}
void NotePool(void* obj, const D3D12_HEAP_DESC* d)
{
    if (!obj || !d) return;
    bool cpu = CpuSide(&d->Properties);
    AcquireSRWLockExclusive(&g_memLock); g_pools[obj] = {d->SizeInBytes, cpu}; if (!cpu) g_poolBytes += (int64_t)d->SizeInBytes; ReleaseSRWLockExclusive(&g_memLock);
    Add(&Counts::madeBytes, d->SizeInBytes);
    HookRelease(obj);
}
bool PoolCpu(ID3D12Heap* h) { AcquireSRWLockShared(&g_memLock); auto it = g_pools.find(h); bool c = it != g_pools.end() && it->second.second; ReleaseSRWLockShared(&g_memLock); return c; }
void Forget(void* obj)
{
    if (g_res.empty() && g_pools.empty()) return;
    AcquireSRWLockExclusive(&g_memLock);
    auto it = g_res.find(obj);
    if (it != g_res.end()) { g_kindBytes[it->second.first] -= (int64_t)it->second.second; g_res.erase(it); }
    else { auto h = g_pools.find(obj); if (h != g_pools.end()) { if (!h->second.second) g_poolBytes -= (int64_t)h->second.first; g_pools.erase(h); } }
    ReleaseSRWLockExclusive(&g_memLock);
}
// Release, hooked in the function (each kind of object may have its own): a count of 0 is the object let go.
typedef ULONG(STDMETHODCALLTYPE* Release_t)(IUnknown*);
void* g_relAt[4]; void* g_relTr[4]; std::atomic<int> g_relN{0}; std::mutex g_relLock;
template <int I> ULONG STDMETHODCALLTYPE H_Rel(IUnknown* o) { ULONG n = ((Release_t)g_relTr[I])(o); if (n == 0) Forget(o); return n; }
void* g_relHooks[4] = { (void*)H_Rel<0>, (void*)H_Rel<1>, (void*)H_Rel<2>, (void*)H_Rel<3> };
void HookRelease(void* obj)
{
    void* fn = (*(void***)obj)[2];
    int n = g_relN.load(std::memory_order_acquire);
    for (int i = 0; i < n; i++) if (g_relAt[i] == fn) return;
    std::lock_guard<std::mutex> l(g_relLock);
    n = g_relN.load(); for (int i = 0; i < n; i++) if (g_relAt[i] == fn) return;
    if (n >= 4) return;
    InlineHook((uint8_t*)fn, g_relHooks[n], "Release", &g_relTr[n]);
    g_relAt[n] = fn;   // (not hooked: remembered all the same, not tried again)
    g_relN.store(n + 1, std::memory_order_release);
}
ORIG(CreateCommittedResource, HRESULT, ID3D12Device*, const D3D12_HEAP_PROPERTIES*, D3D12_HEAP_FLAGS, const D3D12_RESOURCE_DESC*, D3D12_RESOURCE_STATES, const D3D12_CLEAR_VALUE*, REFIID, void**)
ORIG(CreateHeap, HRESULT, ID3D12Device*, const D3D12_HEAP_DESC*, REFIID, void**)
ORIG(CreatePlacedResource, HRESULT, ID3D12Device*, ID3D12Heap*, UINT64, const D3D12_RESOURCE_DESC*, D3D12_RESOURCE_STATES, const D3D12_CLEAR_VALUE*, REFIID, void**)
ORIG(CreateCommittedResource1, HRESULT, ID3D12Device4*, const D3D12_HEAP_PROPERTIES*, D3D12_HEAP_FLAGS, const D3D12_RESOURCE_DESC*, D3D12_RESOURCE_STATES, const D3D12_CLEAR_VALUE*, ID3D12ProtectedResourceSession*, REFIID, void**)
ORIG(CreateHeap1, HRESULT, ID3D12Device4*, const D3D12_HEAP_DESC*, ID3D12ProtectedResourceSession*, REFIID, void**)
ORIG(CreateCommittedResource2, HRESULT, ID3D12Device8*, const D3D12_HEAP_PROPERTIES*, D3D12_HEAP_FLAGS, const D3D12_RESOURCE_DESC1*, D3D12_RESOURCE_STATES, const D3D12_CLEAR_VALUE*, ID3D12ProtectedResourceSession*, REFIID, void**)
ORIG(CreatePlacedResource1, HRESULT, ID3D12Device8*, ID3D12Heap*, UINT64, const D3D12_RESOURCE_DESC1*, D3D12_RESOURCE_STATES, const D3D12_CLEAR_VALUE*, REFIID, void**)
ORIG(CreateCommittedResource3, HRESULT, ID3D12Device10*, const D3D12_HEAP_PROPERTIES*, D3D12_HEAP_FLAGS, const D3D12_RESOURCE_DESC1*, D3D12_BARRIER_LAYOUT, const D3D12_CLEAR_VALUE*, ID3D12ProtectedResourceSession*, UINT32, const DXGI_FORMAT*, REFIID, void**)
ORIG(CreatePlacedResource2, HRESULT, ID3D12Device10*, ID3D12Heap*, UINT64, const D3D12_RESOURCE_DESC1*, D3D12_BARRIER_LAYOUT, const D3D12_CLEAR_VALUE*, UINT32, const DXGI_FORMAT*, REFIID, void**)
// (D3D12_RESOURCE_DESC1 begins as D3D12_RESOURCE_DESC: its size is asked with that part)
HRESULT STDMETHODCALLTYPE H_CreateCommittedResource(ID3D12Device* d, const D3D12_HEAP_PROPERTIES* p, D3D12_HEAP_FLAGS f, const D3D12_RESOURCE_DESC* r, D3D12_RESOURCE_STATES s, const D3D12_CLEAR_VALUE* c, REFIID i, void** o)
{ HRESULT hr = o_(CreateCommittedResource, d)(d, p, f, r, s, c, i, o); if (SUCCEEDED(hr) && o) NoteResource(*o, r, CpuSide(p), s, true); return hr; }
HRESULT STDMETHODCALLTYPE H_CreateHeap(ID3D12Device* d, const D3D12_HEAP_DESC* h, REFIID i, void** o)
{ HRESULT hr = o_(CreateHeap, d)(d, h, i, o); if (SUCCEEDED(hr) && o) NotePool(*o, h); return hr; }
HRESULT STDMETHODCALLTYPE H_CreatePlacedResource(ID3D12Device* d, ID3D12Heap* h, UINT64 at, const D3D12_RESOURCE_DESC* r, D3D12_RESOURCE_STATES s, const D3D12_CLEAR_VALUE* c, REFIID i, void** o)
{ HRESULT hr = o_(CreatePlacedResource, d)(d, h, at, r, s, c, i, o); if (SUCCEEDED(hr) && o) NoteResource(*o, r, PoolCpu(h), s, false); return hr; }
HRESULT STDMETHODCALLTYPE H_CreateCommittedResource1(ID3D12Device4* d, const D3D12_HEAP_PROPERTIES* p, D3D12_HEAP_FLAGS f, const D3D12_RESOURCE_DESC* r, D3D12_RESOURCE_STATES s, const D3D12_CLEAR_VALUE* c, ID3D12ProtectedResourceSession* ps, REFIID i, void** o)
{ HRESULT hr = o_(CreateCommittedResource1, d)(d, p, f, r, s, c, ps, i, o); if (SUCCEEDED(hr) && o) NoteResource(*o, r, CpuSide(p), s, true); return hr; }
HRESULT STDMETHODCALLTYPE H_CreateHeap1(ID3D12Device4* d, const D3D12_HEAP_DESC* h, ID3D12ProtectedResourceSession* ps, REFIID i, void** o)
{ HRESULT hr = o_(CreateHeap1, d)(d, h, ps, i, o); if (SUCCEEDED(hr) && o) NotePool(*o, h); return hr; }
HRESULT STDMETHODCALLTYPE H_CreateCommittedResource2(ID3D12Device8* d, const D3D12_HEAP_PROPERTIES* p, D3D12_HEAP_FLAGS f, const D3D12_RESOURCE_DESC1* r, D3D12_RESOURCE_STATES s, const D3D12_CLEAR_VALUE* c, ID3D12ProtectedResourceSession* ps, REFIID i, void** o)
{ HRESULT hr = o_(CreateCommittedResource2, d)(d, p, f, r, s, c, ps, i, o); if (SUCCEEDED(hr) && o) NoteResource(*o, (const D3D12_RESOURCE_DESC*)r, CpuSide(p), s, true); return hr; }
HRESULT STDMETHODCALLTYPE H_CreatePlacedResource1(ID3D12Device8* d, ID3D12Heap* h, UINT64 at, const D3D12_RESOURCE_DESC1* r, D3D12_RESOURCE_STATES s, const D3D12_CLEAR_VALUE* c, REFIID i, void** o)
{ HRESULT hr = o_(CreatePlacedResource1, d)(d, h, at, r, s, c, i, o); if (SUCCEEDED(hr) && o) NoteResource(*o, (const D3D12_RESOURCE_DESC*)r, PoolCpu(h), s, false); return hr; }
HRESULT STDMETHODCALLTYPE H_CreateCommittedResource3(ID3D12Device10* d, const D3D12_HEAP_PROPERTIES* p, D3D12_HEAP_FLAGS f, const D3D12_RESOURCE_DESC1* r, D3D12_BARRIER_LAYOUT l, const D3D12_CLEAR_VALUE* c, ID3D12ProtectedResourceSession* ps, UINT32 nf, const DXGI_FORMAT* fs, REFIID i, void** o)
{ HRESULT hr = o_(CreateCommittedResource3, d)(d, p, f, r, l, c, ps, nf, fs, i, o); if (SUCCEEDED(hr) && o) NoteResource(*o, (const D3D12_RESOURCE_DESC*)r, CpuSide(p), D3D12_RESOURCE_STATE_COMMON, true); return hr; }
HRESULT STDMETHODCALLTYPE H_CreatePlacedResource2(ID3D12Device10* d, ID3D12Heap* h, UINT64 at, const D3D12_RESOURCE_DESC1* r, D3D12_BARRIER_LAYOUT l, const D3D12_CLEAR_VALUE* c, UINT32 nf, const DXGI_FORMAT* fs, REFIID i, void** o)
{ HRESULT hr = o_(CreatePlacedResource2, d)(d, h, at, r, l, c, nf, fs, i, o); if (SUCCEEDED(hr) && o) NoteResource(*o, (const D3D12_RESOURCE_DESC*)r, PoolCpu(h), D3D12_RESOURCE_STATE_COMMON, false); return hr; }

// ---- ray tracing: structures built and rays sent, from the lists (in the function, as the other list calls) ----
ORIG(DispatchRays, void, ID3D12GraphicsCommandList4*, const D3D12_DISPATCH_RAYS_DESC*)
ORIG(BuildRaytracingAccelerationStructure, void, ID3D12GraphicsCommandList4*, const D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC*, UINT, const D3D12_RAYTRACING_ACCELERATION_STRUCTURE_POSTBUILD_INFO_DESC*)
void STDMETHODCALLTYPE H_DispatchRays(ID3D12GraphicsCommandList4* l, const D3D12_DISPATCH_RAYS_DESC* d) { g_pd.rays.fetch_add(1, std::memory_order_relaxed); o_(DispatchRays, l)(l, d); }
void STDMETHODCALLTYPE H_BuildRaytracingAccelerationStructure(ID3D12GraphicsCommandList4* l, const D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC* d, UINT n, const D3D12_RAYTRACING_ACCELERATION_STRUCTURE_POSTBUILD_INFO_DESC* p)
{ g_pd.builds.fetch_add(1, std::memory_order_relaxed); o_(BuildRaytracingAccelerationStructure, l)(l, d, n, p); }

// ---- waiting for the card: the game's waits on events its fences set ----
ORIG(CreateFence, HRESULT, ID3D12Device*, UINT64, D3D12_FENCE_FLAGS, REFIID, void**)
ORIG(SetEventOnCompletion, HRESULT, ID3D12Fence*, UINT64, HANDLE)
SRWLOCK g_evLock = SRWLOCK_INIT; std::unordered_set<HANDLE> g_cardEvents; std::atomic<int> g_cardEventsN{0};
HRESULT STDMETHODCALLTYPE H_SetEventOnCompletion(ID3D12Fence* f, UINT64 v, HANDLE e)
{
    if (!e)   // (no event: the call itself waits)
    {
        double t = NowMs(); HRESULT hr = o_(SetEventOnCompletion, f)(f, v, e); Waited(NowMs() - t); return hr;
    }
    AcquireSRWLockShared(&g_evLock); bool known = g_cardEvents.count(e) != 0; ReleaseSRWLockShared(&g_evLock);
    if (!known) { AcquireSRWLockExclusive(&g_evLock); if (g_cardEvents.size() < 4096) g_cardEvents.insert(e); g_cardEventsN = (int)g_cardEvents.size(); ReleaseSRWLockExclusive(&g_evLock); }
    return o_(SetEventOnCompletion, f)(f, v, e);
}
inline bool CardEvent(HANDLE h)
{
    if (!g_cardEventsN.load(std::memory_order_relaxed)) return false;
    AcquireSRWLockShared(&g_evLock); bool k = g_cardEvents.count(h) != 0; ReleaseSRWLockShared(&g_evLock); return k;
}
typedef DWORD(WINAPI* Wait1_t)(HANDLE, DWORD); typedef DWORD(WINAPI* Wait1Ex_t)(HANDLE, DWORD, BOOL); typedef DWORD(WINAPI* WaitN_t)(DWORD, const HANDLE*, BOOL, DWORD);
Wait1_t r_Wait1 = nullptr; Wait1Ex_t r_Wait1Ex = nullptr; WaitN_t r_WaitN = nullptr;
DWORD WINAPI I_WaitForSingleObject(HANDLE h, DWORD ms) { if (!CardEvent(h)) return r_Wait1(h, ms); double t = NowMs(); DWORD r = r_Wait1(h, ms); Waited(NowMs() - t); return r; }
DWORD WINAPI I_WaitForSingleObjectEx(HANDLE h, DWORD ms, BOOL a) { if (!CardEvent(h)) return r_Wait1Ex(h, ms, a); double t = NowMs(); DWORD r = r_Wait1Ex(h, ms, a); Waited(NowMs() - t); return r; }
DWORD WINAPI I_WaitForMultipleObjects(DWORD n, const HANDLE* hs, BOOL all, DWORD ms)
{
    bool card = false; for (DWORD i = 0; i < n && !card; i++) card = CardEvent(hs[i]);
    if (!card) return r_WaitN(n, hs, all, ms);
    double t = NowMs(); DWORD r = r_WaitN(n, hs, all, ms); Waited(NowMs() - t); return r;
}
HRESULT STDMETHODCALLTYPE H_CreateFence(ID3D12Device* d, UINT64 v, D3D12_FENCE_FLAGS fl, REFIID i, void** o)
{
    HRESULT hr = o_(CreateFence, d)(d, v, fl, i, o);
    if (SUCCEEDED(hr) && o && *o && !tr_SetEventOnCompletion)
    {
        ID3D12Fence* f = nullptr;
        if (SUCCEEDED(IUnknown_QueryInterface((IUnknown*)*o, IID_ID3D12Fence, (void**)&f))) { std::lock_guard<std::mutex> g(g_listHookLock); INLINE(f, ID3D12FenceVtbl, SetEventOnCompletion, SetEventOnCompletion); ID3D12Fence_Release(f); }
    }
    return hr;
}

// ---- the card's crash: Windows' own breadcrumbs (DRED), turned on before the game makes its device ----
bool g_dred = false;
void TurnOnBreadcrumbs(HMODULE d3d12)
{
    wchar_t v[8]; if (GetEnvironmentVariableW(L"LTL_DRED", v, 8) && v[0] == L'0') { Log("card crash breadcrumbs: off (DRED=0)"); return; }
    typedef HRESULT(WINAPI* GetDebugInterface_t)(REFIID, void**);
    auto gdi = (GetDebugInterface_t)GetProcAddress(d3d12, "D3D12GetDebugInterface"); if (!gdi) return;
    ID3D12DeviceRemovedExtendedDataSettings1* s1 = nullptr; ID3D12DeviceRemovedExtendedDataSettings* s = nullptr;
    if (SUCCEEDED(gdi(IID_ID3D12DeviceRemovedExtendedDataSettings1, (void**)&s1)))
    {
        ID3D12DeviceRemovedExtendedDataSettings1_SetAutoBreadcrumbsEnablement(s1, D3D12_DRED_ENABLEMENT_FORCED_ON);
        ID3D12DeviceRemovedExtendedDataSettings1_SetPageFaultEnablement(s1, D3D12_DRED_ENABLEMENT_FORCED_ON);
        ID3D12DeviceRemovedExtendedDataSettings1_SetBreadcrumbContextEnablement(s1, D3D12_DRED_ENABLEMENT_FORCED_ON);
        ID3D12DeviceRemovedExtendedDataSettings1_Release(s1); g_dred = true;
    }
    else if (SUCCEEDED(gdi(IID_ID3D12DeviceRemovedExtendedDataSettings, (void**)&s)))
    {
        ID3D12DeviceRemovedExtendedDataSettings_SetAutoBreadcrumbsEnablement(s, D3D12_DRED_ENABLEMENT_FORCED_ON);
        ID3D12DeviceRemovedExtendedDataSettings_SetPageFaultEnablement(s, D3D12_DRED_ENABLEMENT_FORCED_ON);
        ID3D12DeviceRemovedExtendedDataSettings_Release(s); g_dred = true;
    }
    Log("card crash breadcrumbs: %s", g_dred ? "on" : "not available");
}
const char* OpName(int op)
{
    static const char* n[] = { "a marker", "an event start", "an event end", "a draw", "an indexed draw", "indirect work (ExecuteIndirect)", "compute work (Dispatch)",
        "a buffer copy", "a texture copy", "a resource copy", "a tile copy", "a resolve", "a render target clear", "a clear of a writable view", "a depth clear",
        "a barrier", "a bundle", "a present", "a query read-back", "the start of a submission", "the end of a submission", "video decode", "video processing",
        "an atomic copy", "an atomic copy", "a resolve", "a buffer write", "video decode", "a protected session", "video decode", "video processing",
        "a ray tracing structure build", "a ray tracing structure size query", "a ray tracing structure copy", "rays sent (DispatchRays)",
        "a driver command start", "a driver command (meta command)", "motion estimation", "motion vector resolve", "a pipeline switch",
        "a driver extension start", "a driver extension command (upscaler or driver feature)", "a mesh draw", "video encode", "video encode", "a barrier",
        "the start of a list", "a work graph", "a program switch" };
    return op >= 0 && op < (int)(sizeof n / sizeof *n) ? n[op] : "another step";
}
std::string Narrow(const char* a, const wchar_t* w)
{
    if (a && *a) return a;
    if (w && *w) { char b[256]{}; WideCharToMultiByte(CP_UTF8, 0, w, -1, b, sizeof b - 1, nullptr, nullptr); return b; }   // (a longer name: its start)
    return "";
}
void CardLost(HRESULT why)
{
    static std::mutex one; static bool done = false;
    Log("card lost: told (thread %lu)", GetCurrentThreadId());
    std::lock_guard<std::mutex> l(one); if (done || !g_dev) return; done = true;   // (a second caller, such as the game's way out, waits for the first to finish)
    HRESULT r = ID3D12Device_GetDeviceRemovedReason(g_dev); if (r == S_OK) r = why;
    const char* what = r == DXGI_ERROR_DEVICE_HUNG ? "the card stopped responding (hung: work took too long, or waited forever)"
        : r == DXGI_ERROR_DEVICE_RESET ? "the card was reset (bad commands from the game)"
        : r == DXGI_ERROR_DRIVER_INTERNAL_ERROR ? "the driver hit an internal error"
        : r == DXGI_ERROR_INVALID_CALL ? "the game gave the card something invalid"
        : "the card was removed from the game (device removed)";
    char b[512]; std::string out;
    snprintf(b, sizeof b, "The graphics card crashed at %.1f s: %s (0x%08lX).\n", (NowMs() - g_startMs) / 1000.0, what, (unsigned long)r); out += b;
    ID3D12DeviceRemovedExtendedData1* d1 = nullptr;
    if (!g_dred) out += "Breadcrumbs were off, so where it was is not known.\n";
    else if (SUCCEEDED(ID3D12Device_QueryInterface(g_dev, IID_ID3D12DeviceRemovedExtendedData1, (void**)&d1)))
    {
        D3D12_DRED_AUTO_BREADCRUMBS_OUTPUT1 bc{};
        if (SUCCEEDED(ID3D12DeviceRemovedExtendedData1_GetAutoBreadcrumbsOutput1(d1, &bc)))
        {
            int shown = 0, lists = 0;
            for (auto* n = bc.pHeadAutoBreadcrumbNode; n; n = n->pNext)
            {
                lists++;
                UINT last = n->pLastBreadcrumbValue ? *n->pLastBreadcrumbValue : 0;
                if (last >= n->BreadcrumbCount || shown >= 4) continue;   // (finished lists, or enough shown)
                shown++;
                std::string name = Narrow(n->pCommandListDebugNameA, n->pCommandListDebugNameW), queue = Narrow(n->pCommandQueueDebugNameA, n->pCommandQueueDebugNameW);
                snprintf(b, sizeof b, "\nA list the card had not finished%s%s%s%s: %u of its %u steps done. The step it was on: %s.\n",
                    name.empty() ? "" : " (", name.c_str(), name.empty() ? "" : ")", queue.empty() ? "" : (" on queue " + queue).c_str(), last, n->BreadcrumbCount, OpName(n->pCommandHistory[last]));
                out += b;
                out += "Steps before it:";
                for (UINT i = last >= 6 ? last - 6 : 0; i < last; i++) { out += " "; out += OpName(n->pCommandHistory[i]); out += (i + 1 < last ? "," : "."); }
                out += "\n";
                for (UINT c = 0; c < n->BreadcrumbContextsCount; c++)
                    if (n->pBreadcrumbContexts[c].BreadcrumbIndex <= last && n->pBreadcrumbContexts[c].BreadcrumbIndex + 8 >= last)
                    { std::string t = Narrow(nullptr, n->pBreadcrumbContexts[c].pContextString); if (!t.empty()) { out += "Marked by the game near there: " + t + "\n"; } }
            }
            if (lists == 0) out += "\nWindows recorded no work in progress on the card: it was lost between pieces of work (as a test removal is), not while running one.\n";
            else { snprintf(b, sizeof b, "\n%d lists were still known to the card; %d of them unfinished are shown.\n", lists, shown); out += b; }
        }
        D3D12_DRED_PAGE_FAULT_OUTPUT1 pf{};
        if (SUCCEEDED(ID3D12DeviceRemovedExtendedData1_GetPageFaultAllocationOutput1(d1, &pf)) && pf.PageFaultVA)
        {
            snprintf(b, sizeof b, "\nThe card read or wrote memory it should not have (a page fault at 0x%llX).\n", (unsigned long long)pf.PageFaultVA); out += b;
            int k = 0; for (auto* a = pf.pHeadExistingAllocationNode; a && k < 4; a = a->pNext, k++) { std::string nm = Narrow(a->ObjectNameA, a->ObjectNameW); snprintf(b, sizeof b, "There: a live object (kind %d)%s%s\n", (int)a->AllocationType, nm.empty() ? "" : ": ", nm.c_str()); out += b; }
            k = 0; for (auto* a = pf.pHeadRecentFreedAllocationNode; a && k < 4; a = a->pNext, k++) { std::string nm = Narrow(a->ObjectNameA, a->ObjectNameW); snprintf(b, sizeof b, "There: an object the game had just let go (kind %d)%s%s: memory used after it was freed\n", (int)a->AllocationType, nm.empty() ? "" : ": ", nm.c_str()); out += b; }
        }
        ID3D12DeviceRemovedExtendedData1_Release(d1);
    }
    Say(std::string("the graphics card crashed: ") + what);
    wchar_t path[MAX_PATH];
    if (GetEnvironmentVariableW(L"LTL_GPU_CRASH", path, MAX_PATH)) if (FILE* f = _wfopen(path, L"w")) { fputs(out.c_str(), f); fclose(f); }
    Log("%s", out.c_str());
}

typedef void(WINAPI* ExitProcess_t)(UINT); ExitProcess_t r_ExitProcess = nullptr;
typedef BOOL(WINAPI* TerminateProcess_t)(HANDLE, UINT); TerminateProcess_t r_TerminateProcess = nullptr;
BOOL WINAPI I_TerminateProcess(HANDLE p, UINT code)
{
    if ((p == GetCurrentProcess() || GetProcessId(p) == GetCurrentProcessId()) && g_dev)
    { Log("the game is ending itself (code 0x%08X)", code); if (ID3D12Device_GetDeviceRemovedReason(g_dev) != S_OK) CardLost(ID3D12Device_GetDeviceRemovedReason(g_dev)); }
    return r_TerminateProcess(p, code);
}
void WINAPI I_ExitProcess(UINT code)
{
    Log("the game is closing (exit code 0x%08X)", code);
    if (g_dev && ID3D12Device_GetDeviceRemovedReason(g_dev) != S_OK) CardLost(ID3D12Device_GetDeviceRemovedReason(g_dev));
    r_ExitProcess(code);
}

void HookRays(ID3D12GraphicsCommandList* l)
{
    ID3D12GraphicsCommandList4* l4 = nullptr;
    if (SUCCEEDED(ID3D12GraphicsCommandList_QueryInterface(l, IID_ID3D12GraphicsCommandList4, (void**)&l4)))
    {
        INLINE(l4, ID3D12GraphicsCommandList4Vtbl, DispatchRays, DispatchRays);
        INLINE(l4, ID3D12GraphicsCommandList4Vtbl, BuildRaytracingAccelerationStructure, BuildRaytracingAccelerationStructure);
        ID3D12GraphicsCommandList4_Release(l4);
    }
}

void HookDevice(ID3D12Device* dev)
{
    PATCH(dev, ID3D12DeviceVtbl, CreateRenderTargetView, CreateRenderTargetView);
    PATCH(dev, ID3D12DeviceVtbl, CreateDepthStencilView, CreateDepthStencilView);
    PATCH(dev, ID3D12DeviceVtbl, CreateCommandList, CreateCommandList);
    PATCH(dev, ID3D12DeviceVtbl, CreateCommandQueue, CreateCommandQueue);
    if (!g_dev)
    {
        g_dev = dev; ID3D12Device_AddRef(dev);   // (kept: the card's crash is read from it, and sizes asked of it)
        // Told at once when the card is lost: a removed device completes every fence to its highest value. (The game may close
        // within moments of a crash, so the breadcrumbs are read then, not when the Lab next looks.)
        ID3D12Fence* f = nullptr; HANDLE e = CreateEventW(nullptr, FALSE, FALSE, nullptr); HANDLE w = nullptr;
        if (e && SUCCEEDED(ID3D12Device_CreateFence(dev, 0, D3D12_FENCE_FLAG_NONE, IID_ID3D12Fence, (void**)&f)) && SUCCEEDED(ID3D12Fence_SetEventOnCompletion(f, UINT64_MAX, e)))
            RegisterWaitForSingleObject(&w, e, [](void*, BOOLEAN) { CardLost(DXGI_ERROR_DEVICE_REMOVED); }, nullptr, INFINITE, WT_EXECUTEONLYONCE);
        Log("card loss watch: %s", w ? "on" : "not set");
    }
    PATCH(dev, ID3D12DeviceVtbl, CreateGraphicsPipelineState, CreateGraphicsPipelineState);
    PATCH(dev, ID3D12DeviceVtbl, CreateComputePipelineState, CreateComputePipelineState);
    PATCH(dev, ID3D12DeviceVtbl, CreateCommittedResource, CreateCommittedResource);
    PATCH(dev, ID3D12DeviceVtbl, CreateHeap, CreateHeap);
    PATCH(dev, ID3D12DeviceVtbl, CreatePlacedResource, CreatePlacedResource);
    PATCH(dev, ID3D12DeviceVtbl, CreateFence, CreateFence);
    ID3D12Device2* d2 = nullptr; if (SUCCEEDED(ID3D12Device_QueryInterface(dev, IID_ID3D12Device2, (void**)&d2))) { PATCH(d2, ID3D12Device2Vtbl, CreatePipelineState, CreatePipelineState); ID3D12Device2_Release(d2); }
    ID3D12Device5* d5 = nullptr; if (SUCCEEDED(ID3D12Device_QueryInterface(dev, IID_ID3D12Device5, (void**)&d5))) { PATCH(d5, ID3D12Device5Vtbl, CreateStateObject, CreateStateObject); ID3D12Device5_Release(d5); }
    ID3D12Device8* d8 = nullptr; if (SUCCEEDED(ID3D12Device_QueryInterface(dev, IID_ID3D12Device8, (void**)&d8))) { PATCH(d8, ID3D12Device8Vtbl, CreateCommittedResource2, CreateCommittedResource2); PATCH(d8, ID3D12Device8Vtbl, CreatePlacedResource1, CreatePlacedResource1); ID3D12Device8_Release(d8); }
    ID3D12Device10* d10 = nullptr; if (SUCCEEDED(ID3D12Device_QueryInterface(dev, IID_ID3D12Device10, (void**)&d10))) { PATCH(d10, ID3D12Device10Vtbl, CreateCommittedResource3, CreateCommittedResource3); PATCH(d10, ID3D12Device10Vtbl, CreatePlacedResource2, CreatePlacedResource2); ID3D12Device10_Release(d10); }
    ID3D12Device4* d4 = nullptr;
    if (SUCCEEDED(ID3D12Device_QueryInterface(dev, IID_ID3D12Device4, (void**)&d4))) { PATCH(d4, ID3D12Device4Vtbl, CreateCommandList1, CreateCommandList1); PATCH(d4, ID3D12Device4Vtbl, CreateCommittedResource1, CreateCommittedResource1); PATCH(d4, ID3D12Device4Vtbl, CreateHeap1, CreateHeap1); ID3D12Device4_Release(d4); }
    g_rtvStep = ID3D12Device_GetDescriptorHandleIncrementSize(dev, D3D12_DESCRIPTOR_HEAP_TYPE_RTV);
    Log("device hooked");
    ID3D12CommandAllocator* a = nullptr; ID3D12GraphicsCommandList* l = nullptr;
    if (!tr_Reset && SUCCEEDED(ID3D12Device_CreateCommandAllocator(dev, D3D12_COMMAND_LIST_TYPE_DIRECT, IID_ID3D12CommandAllocator, (void**)&a))
        && SUCCEEDED(o_(CreateCommandList, dev)(dev, 0, D3D12_COMMAND_LIST_TYPE_DIRECT, a, nullptr, IID_ID3D12GraphicsCommandList, (void**)&l)))
    { HookList(l); ID3D12GraphicsCommandList_Close(l); }
    if (l) ID3D12GraphicsCommandList_Release(l); if (a) ID3D12CommandAllocator_Release(a);
}

// ---- the program's own calls to create a device and a DXGI factory (its import table) ----
typedef HRESULT(WINAPI* CreateDevice_t)(IUnknown*, D3D_FEATURE_LEVEL, REFIID, void**);
typedef HRESULT(WINAPI* CreateFactory1_t)(REFIID, void**);
typedef HRESULT(WINAPI* CreateFactory2_t)(UINT, REFIID, void**);
CreateDevice_t r_CreateDevice = nullptr; CreateFactory1_t r_CreateFactory1 = nullptr; CreateFactory2_t r_CreateFactory2 = nullptr;

HRESULT WINAPI I_D3D12CreateDevice(IUnknown* a, D3D_FEATURE_LEVEL fl, REFIID riid, void** out)
{
    static bool once = false; if (!once) { once = true; TurnOnBreadcrumbs(GetModuleHandleW(L"d3d12.dll")); }
    HRESULT hr = r_CreateDevice(a, fl, riid, out);
    if (SUCCEEDED(hr) && out && *out)
    {
        ID3D12Device* d = nullptr;
        if (SUCCEEDED(IUnknown_QueryInterface((IUnknown*)*out, IID_ID3D12Device, (void**)&d))) { HookDevice(d); ID3D12Device_Release(d); }
    }
    return hr;
}
HRESULT WINAPI I_CreateDXGIFactory1(REFIID riid, void** out) { HRESULT hr = r_CreateFactory1(riid, out); if (SUCCEEDED(hr) && out && *out) HookFactory(*out); return hr; }
HRESULT WINAPI I_CreateDXGIFactory2(UINT flags, REFIID riid, void** out) { HRESULT hr = r_CreateFactory2(flags, riid, out); if (SUCCEEDED(hr) && out && *out) HookFactory(*out); return hr; }

// Points `name` of `dll` in the program's import tables (plain and delay-loaded) at `to`.
int PatchImport(HMODULE exe, const char* dll, const char* name, void* to)
{
    auto* base = (uint8_t*)exe; auto* dos = (IMAGE_DOS_HEADER*)base; auto* nt = (IMAGE_NT_HEADERS*)(base + dos->e_lfanew);
    int n = 0;
    auto patchSlot = [&](void** slot) { DWORD was; if (VirtualProtect(slot, sizeof(void*), PAGE_READWRITE, &was)) { *slot = to; VirtualProtect(slot, sizeof(void*), was, &was); n++; } };
    auto& imp = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
    if (imp.VirtualAddress)
        for (auto* d = (IMAGE_IMPORT_DESCRIPTOR*)(base + imp.VirtualAddress); d->Name; d++)
        {
            if (_stricmp((char*)(base + d->Name), dll) != 0 || !d->OriginalFirstThunk) continue;
            auto* names = (IMAGE_THUNK_DATA*)(base + d->OriginalFirstThunk); auto* slots = (IMAGE_THUNK_DATA*)(base + d->FirstThunk);
            for (; names->u1.AddressOfData; names++, slots++)
                if (!IMAGE_SNAP_BY_ORDINAL(names->u1.Ordinal) && strcmp((char*)((IMAGE_IMPORT_BY_NAME*)(base + names->u1.AddressOfData))->Name, name) == 0) patchSlot((void**)&slots->u1.Function);
        }
    auto& del = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_DELAY_IMPORT];
    if (del.VirtualAddress)
        for (auto* d = (IMAGE_DELAYLOAD_DESCRIPTOR*)(base + del.VirtualAddress); d->DllNameRVA; d++)
        {
            if (_stricmp((char*)(base + d->DllNameRVA), dll) != 0) continue;
            auto* names = (IMAGE_THUNK_DATA*)(base + d->ImportNameTableRVA); auto* slots = (IMAGE_THUNK_DATA*)(base + d->ImportAddressTableRVA);
            for (; names->u1.AddressOfData; names++, slots++)
                if (!IMAGE_SNAP_BY_ORDINAL(names->u1.Ordinal) && strcmp((char*)((IMAGE_IMPORT_BY_NAME*)(base + names->u1.AddressOfData))->Name, name) == 0) patchSlot((void**)&slots->u1.Function);
        }
    return n;
}

// ---- the block's thread: the level the Lab asks for, the sums four times a second, the read-back ----
DWORD WINAPI Keep(void*)
{
    LARGE_INTEGER since; QueryPerformanceCounter(&since); int was = 0;
    for (;;)
    {
        Sleep(20);
        Land();
        // (the Lab's time before this one: read after it, a time the Lab wrote in between was "later than now", which read as no reader)
        uint64_t reader = ((std::atomic<uint64_t>*)(g_block + READER_AT))->load(std::memory_order_acquire), now = GetTickCount64();
        {   // (a test of the crash report: GPUCRASHTEST=<seconds> in a run removes the card from the game, as a crash does, with no harm to the PC)
            static double removeAt = -1; if (removeAt < 0) { wchar_t v[16]; removeAt = GetEnvironmentVariableW(L"LTL_TEST_REMOVE_DEVICE", v, 16) ? _wtof(v) : 0; }
            static bool removed = false; ID3D12Device5* d5 = nullptr;
            if (!removed && removeAt > 0 && g_dev && (NowMs() - g_startMs) / 1000.0 >= removeAt && SUCCEEDED(ID3D12Device_QueryInterface(g_dev, IID_ID3D12Device5, (void**)&d5)))
            { removed = true; Log("test: removing the card from the game (GPUCRASHTEST)"); ID3D12Device5_RemoveDevice(d5); ID3D12Device5_Release(d5); Log("test: removed: reason 0x%08lX", (unsigned long)ID3D12Device_GetDeviceRemovedReason(g_dev)); }
        }
        { static uint64_t lostAt = 0; if (g_dev && now - lostAt >= 500) { lostAt = now; HRESULT r = ID3D12Device_GetDeviceRemovedReason(g_dev); if (r != S_OK) CardLost(r); } }
        uint32_t asked = ((std::atomic<uint32_t>*)(g_block + LEVEL_AT))->load(std::memory_order_relaxed);
        int is = reader && now - reader <= STALE_MS ? (int)(asked > 2 ? 2 : asked) : 0;
        LARGE_INTEGER t; QueryPerformanceCounter(&t);
        double elapsed = (double)(t.QuadPart - since.QuadPart) * 1000.0 / (double)g_qpf.QuadPart;
        if (is != was)
        {
            // (a reader's first reading is of its own time, not of all that came before it)
            { std::lock_guard<std::mutex> l(g_sumsLock); g_sums = Sums(); } g_pipelineLongestUs = 0;
            for (auto m : { &Counts::pipelines, &Counts::pipelineUs, &Counts::madeBytes, &Counts::waitUs, &Counts::otherWaitUs, &Counts::submitUs, &Counts::presentUs, &Counts::rays, &Counts::builds, &Counts::frames }) Take(g_pd, m);
            since = t; g_level = is; was = is; Log("the Lab reads at level %d", is); continue;
        }
        static uint64_t lastLog = 0;
        if (now - lastLog >= 5000) { lastLog = now; Log("frames %llu, list resets %llu, timed %llu, run %llu, read back %llu", (unsigned long long)g_frame.load(), (unsigned long long)g_resets.load(), (unsigned long long)g_stampedLists.load(), (unsigned long long)g_executed.load(), (unsigned long long)g_landed.load()); }
        if (is == 0 || elapsed < PUBLISH_MS) continue;
        Sums s; { std::lock_guard<std::mutex> l(g_sumsLock); s = std::move(g_sums); g_sums = Sums(); } since = t;
        double frames = (double)(s.presents ? s.presents : 1), timed = s.sampled ? (double)s.sampled : frames / SAMPLE_EVERY;   // (none timed among so few frames: the work read back is that of an earlier one)
        std::vector<std::pair<std::string, Acc>> w(s.works.begin(), s.works.end());
        std::sort(w.begin(), w.end(), [](auto& a, auto& b) { return a.second.ms > b.second.ms; });
        if (w.size() > 512) w.resize(512);
        // The readings that need no names (plots: a, b, c as the Lab reads them; see hook\SPEC.md, "Card timer readings").
        struct P { std::string n; float a, b, c; }; std::vector<P> plots;
        double secs = elapsed / 1000.0; g_pd.frames.exchange(0);
        uint64_t nfr = s.presents ? s.presents : 1;
        uint64_t pipes = Take(g_pd, &Counts::pipelines), pipeUs = Take(g_pd, &Counts::pipelineUs), made = Take(g_pd, &Counts::madeBytes), waitUs = Take(g_pd, &Counts::waitUs),
                 subUs = Take(g_pd, &Counts::submitUs), owUs = Take(g_pd, &Counts::otherWaitUs), presUs = Take(g_pd, &Counts::presentUs), rays = Take(g_pd, &Counts::rays), builds = Take(g_pd, &Counts::builds);
        plots.push_back({"pipelines made", (float)(pipes / secs), (float)(pipeUs / 1000.0 / secs), (float)(g_pipelineLongestUs.exchange(0) / 1000.0)});
        plots.push_back({"memory made", (float)(made / 1048576.0 / secs), 0, 0});
        plots.push_back({"waits", (float)(waitUs / 1000.0 / nfr), (float)(presUs / 1000.0 / nfr), (float)(subUs / 1000.0 / nfr)});
        plots.push_back({"waits on other threads", (float)(owUs / 1000.0 / nfr), 0, 0});
        plots.push_back({"ray tracing", (float)((double)builds / nfr), (float)((double)rays / nfr), 0});
        plots.push_back({"render size", (float)g_renderW.load(), (float)g_renderH.load(), 0});
        plots.push_back({"output size", (float)g_outW.load(), (float)g_outH.load(), 0});
        g_renderTargets = 0;   // (found again each period: a changed resolution shows)
        for (int k = 0; k < K_N; k++) plots.push_back({kKind[k], (float)(g_kindBytes[k].load() / 1048576.0), 0, 0});
        plots.push_back({"video memory: pools", (float)(g_poolBytes.load() / 1048576.0), 0, 0});
        plots.push_back({"crash breadcrumbs", g_dred ? 1.f : 0.f, 0, 0});
        for (const char* m : { "nvngx_dlss.dll", "nvngx_dlssd.dll", "nvngx_dlssg.dll", "sl.dlss_g.dll", "amd_fidelityfx_dx12.dll", "amd_fidelityfx_upscaler_dx12.dll", "amd_fidelityfx_framegeneration_dx12.dll", "libxess.dll" })
            if (GetModuleHandleA(m)) plots.push_back({std::string("loaded: ") + m, 1, 0, 0});
        if (w.size() + plots.size() > MAX_ENTRIES) w.resize(MAX_ENTRIES - plots.size());
        std::vector<std::pair<uint64_t, std::string>> msgs; { std::lock_guard<std::mutex> l(g_msgLock); msgs.assign(g_msgs.begin(), g_msgs.end()); }
        auto* seq = (std::atomic<uint64_t>*)(g_block + SEQ_AT); uint64_t q = seq->load(std::memory_order_relaxed);
        seq->store(q + 1, std::memory_order_relaxed); std::atomic_thread_fence(std::memory_order_release);
        uint8_t* b = g_block + SNAP_AT;
        float period = (float)elapsed, avg = s.intervals ? (float)(s.frameMsSum / (double)s.intervals) : 0.f, mx = (float)s.frameMsMax; uint32_t pres = (uint32_t)s.presents, gf = 0, state = 0, nEnt = (uint32_t)(w.size() + plots.size()), nMsg = (uint32_t)msgs.size();
        memcpy(b, &period, 4); memcpy(b + 4, &pres, 4); memcpy(b + 8, &gf, 4); memcpy(b + 12, &avg, 4); memcpy(b + 16, &mx, 4); memcpy(b + 20, &state, 4); memcpy(b + 24, &nEnt, 4); memcpy(b + 28, &nMsg, 4);
        for (size_t i = 0; i < w.size(); i++)
        {
            uint8_t* e = g_block + ENTRIES_AT + i * ENTRY; memset(e, 0, NAME);
            memcpy(e, w[i].first.data(), w[i].first.size() < NAME - 1 ? w[i].first.size() : NAME - 1);
            float a = (float)(w[i].second.ms / timed), bb = (float)((double)w[i].second.n / timed), c = (float)w[i].second.longest; uint16_t k = WORK, x = NO_PHASE;
            memcpy(e + 64, &a, 4); memcpy(e + 68, &bb, 4); memcpy(e + 72, &c, 4); memcpy(e + 76, &k, 2); memcpy(e + 78, &x, 2);
        }
        for (size_t i = 0; i < plots.size(); i++)
        {
            uint8_t* e = g_block + ENTRIES_AT + (w.size() + i) * ENTRY; memset(e, 0, ENTRY);
            memcpy(e, plots[i].n.data(), plots[i].n.size() < NAME - 1 ? plots[i].n.size() : NAME - 1);
            uint16_t k = PLOT, x = NO_PHASE;
            memcpy(e + 64, &plots[i].a, 4); memcpy(e + 68, &plots[i].b, 4); memcpy(e + 72, &plots[i].c, 4); memcpy(e + 76, &k, 2); memcpy(e + 78, &x, 2);
        }
        for (size_t i = 0; i < msgs.size(); i++)
        {
            uint8_t* m = g_block + MSGS_AT + i * MSG; memset(m, 0, MSG);
            memcpy(m, &msgs[i].first, 8); memcpy(m + 8, msgs[i].second.data(), msgs[i].second.size() < MSG - 9 ? msgs[i].second.size() : MSG - 9);
        }
        ((std::atomic<uint64_t>*)(g_block + WRITER_AT))->store(now, std::memory_order_relaxed);
        seq->store(q + 2, std::memory_order_release);
    }
}

void Start()
{
    QueryPerformanceFrequency(&g_qpf);
    wchar_t logPath[MAX_PATH]; if (GetEnvironmentVariableW(L"LTL_TIMER_LOG", logPath, MAX_PATH)) g_log = _wfopen(logPath, L"a");
    DWORD pid = GetCurrentProcessId();
    wchar_t name[64]; swprintf(name, 64, L"Local\\LTL-timer-%lu", pid);
    HANDLE m = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, (DWORD)SIZE, name);
    if (!m) { Log("no block"); return; }
    g_block = (uint8_t*)MapViewOfFile(m, FILE_MAP_ALL_ACCESS, 0, 0, SIZE);
    if (!g_block) { Log("no block view"); return; }
    memcpy(g_block, "LTLHOOK1", 8); uint32_t ver = 1; memcpy(g_block + 8, &ver, 4); memcpy(g_block + PID_AT, &pid, 4);
    const char* build = "card timer"; memcpy(g_block + BUILD_AT, build, strlen(build));
    g_keyCopies = NameIdx("copies"); g_keyStart = NameIdx("(start)");
    HMODULE exe = GetModuleHandleW(nullptr);
    HMODULE d3d12 = LoadLibraryW(L"d3d12.dll"), dxgi = LoadLibraryW(L"dxgi.dll");
    r_CreateDevice = (CreateDevice_t)GetProcAddress(d3d12, "D3D12CreateDevice");
    r_CreateFactory1 = (CreateFactory1_t)GetProcAddress(dxgi, "CreateDXGIFactory1");
    r_CreateFactory2 = (CreateFactory2_t)GetProcAddress(dxgi, "CreateDXGIFactory2");
    int a = r_CreateDevice ? PatchImport(exe, "d3d12.dll", "D3D12CreateDevice", (void*)I_D3D12CreateDevice) : 0;
    int b = r_CreateFactory1 ? PatchImport(exe, "dxgi.dll", "CreateDXGIFactory1", (void*)I_CreateDXGIFactory1) : 0;
    int c = r_CreateFactory2 ? PatchImport(exe, "dxgi.dll", "CreateDXGIFactory2", (void*)I_CreateDXGIFactory2) : 0;
    Log("card timer in pid %lu: imports patched: device %d, factory1 %d, factory2 %d", pid, a, b, c);
    g_startMs = NowMs();
    HMODULE k32 = GetModuleHandleW(L"kernel32.dll");
    r_Wait1 = (Wait1_t)GetProcAddress(k32, "WaitForSingleObject"); r_Wait1Ex = (Wait1Ex_t)GetProcAddress(k32, "WaitForSingleObjectEx"); r_WaitN = (WaitN_t)GetProcAddress(k32, "WaitForMultipleObjects");
    int w = 0;
    for (const char* dll : { "kernel32.dll", "kernelbase.dll", "api-ms-win-core-synch-l1-1-0.dll", "api-ms-win-core-synch-l1-2-0.dll" })
    {
        if (r_Wait1) w += PatchImport(exe, dll, "WaitForSingleObject", (void*)I_WaitForSingleObject);
        if (r_Wait1Ex) w += PatchImport(exe, dll, "WaitForSingleObjectEx", (void*)I_WaitForSingleObjectEx);
        if (r_WaitN) w += PatchImport(exe, dll, "WaitForMultipleObjects", (void*)I_WaitForMultipleObjects);
    }
    Log("waits watched: %d imports", w);
    // A game that finds its card lost may close at once, before the Lab looks: its way out reads the crash first.
    r_ExitProcess = (ExitProcess_t)GetProcAddress(k32, "ExitProcess");
    r_TerminateProcess = (TerminateProcess_t)GetProcAddress(k32, "TerminateProcess");
    int x = 0; for (const char* dll : { "kernel32.dll", "api-ms-win-core-processthreads-l1-1-0.dll" })
    {
        if (r_ExitProcess) x += PatchImport(exe, dll, "ExitProcess", (void*)I_ExitProcess);
        if (r_TerminateProcess) x += PatchImport(exe, dll, "TerminateProcess", (void*)I_TerminateProcess);
    }
    Log("way out watched: %d imports", x);
    CloseHandle(CreateThread(nullptr, 0, Keep, nullptr, 0, nullptr));
}

}   // namespace

// Loaded by the Lab (an APC to the game's first thread, before its own code runs).
extern "C" __declspec(dllexport) void CALLBACK LtlTimerStarted() {}

BOOL WINAPI DllMain(HINSTANCE h, DWORD why, void*)
{
    if (why == DLL_PROCESS_ATTACH) { DisableThreadLibraryCalls(h); Start(); }
    return TRUE;
}
