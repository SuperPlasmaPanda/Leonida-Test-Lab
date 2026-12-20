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
#include <vector>

namespace {

// ---- the block (as hook/larp/lab.rs) ----
constexpr size_t SIZE = 131072, PID_AT = 12, WRITER_AT = 16, READER_AT = 24, SEQ_AT = 32, BUILD_AT = 40, LEVEL_AT = 104;
constexpr size_t SNAP_AT = 4096, ENTRIES_AT = SNAP_AT + 64, ENTRY = 80, NAME = 64, MAX_ENTRIES = 1024;
constexpr uint16_t WORK = 2, NO_PHASE = 0xFFFF;
constexpr uint64_t STALE_MS = 1000, PUBLISH_MS = 250, SAMPLE_EVERY = 4;

uint8_t* g_block = nullptr;
std::atomic<int> g_level{0};          // 0 not read, 1 frames, 2 detail (kept by the publishing thread)
std::atomic<uint64_t> g_frame{0};     // presents so far
std::atomic<bool> g_sampled{true};    // the frame going on now is timed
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
thread_local ID3D12GraphicsCommandList* t_list = nullptr; thread_local Rec* t_rec = nullptr;

Rec* RecOf(ID3D12GraphicsCommandList* l)
{
    if (t_list == l) return t_rec;
    AcquireSRWLockShared(&g_recsLock);
    auto it = g_open.find(l); Rec* r = it == g_open.end() ? nullptr : it->second;
    ReleaseSRWLockShared(&g_recsLock);
    t_list = l; t_rec = r; return r;
}

void FreeRec(Rec* r) { for (auto& c : r->chunks) GiveChunk(c.idx); delete r; }

// A timestamp of `r` now, the start of work of kind `key`.
typedef void(STDMETHODCALLTYPE* EndQuery_t)(ID3D12GraphicsCommandList*, ID3D12QueryHeap*, D3D12_QUERY_TYPE, UINT);
EndQuery_t o_EndQuery = nullptr;
void Mark(Rec* r, uint32_t key)
{
    if (!r->stamped || r->key == key) return;
    if (r->chunks.empty() || r->chunks.back().used >= CHUNK)
    {
        if (r->chunks.size() >= 8) return;   // (a very long list: the rest is the last kind's)
        int c = TakeChunk(); if (c < 0) return; r->chunks.push_back({c, 0});
    }
    auto& c = r->chunks.back();
    o_EndQuery(r->list, g_heap, D3D12_QUERY_TYPE_TIMESTAMP, (UINT)c.idx * CHUNK + c.used); c.used++;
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
#define ORIG(name, ret, ...) typedef ret(STDMETHODCALLTYPE* name##_t)(__VA_ARGS__); name##_t o_##name = nullptr;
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
    HRESULT hr = o_Reset(l, a, p);
    bool want = g_level.load(std::memory_order_relaxed) == 2 && g_sampled.load(std::memory_order_relaxed);
    Rec* old = nullptr; Rec* r = nullptr;
    if (SUCCEEDED(hr) && want)
    {
        D3D12_COMMAND_LIST_TYPE type = ID3D12GraphicsCommandList_GetType(l);
        if ((type == D3D12_COMMAND_LIST_TYPE_DIRECT || type == D3D12_COMMAND_LIST_TYPE_COMPUTE) && (g_heap || [&] { ID3D12Device* d = nullptr; bool ok = SUCCEEDED(ID3D12GraphicsCommandList_GetDevice(l, IID_ID3D12Device, (void**)&d)) && MakeStamps(d); if (d) ID3D12Device_Release(d); return ok; }()))
        { r = new Rec(); r->list = l; r->stamped = true; r->compute = type == D3D12_COMMAND_LIST_TYPE_COMPUTE; r->pso = p; }
    }
    AcquireSRWLockExclusive(&g_recsLock);
    auto it = g_open.find(l); if (it != g_open.end()) { old = it->second; g_open.erase(it); }
    auto ct = g_closed.find(l); Rec* oldClosed = nullptr; if (ct != g_closed.end()) { oldClosed = ct->second; g_closed.erase(ct); }   // closed and never run
    if (r) g_open[l] = r;
    ReleaseSRWLockExclusive(&g_recsLock);
    if (old) FreeRec(old); if (oldClosed) FreeRec(oldClosed);
    t_list = l; t_rec = r;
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
        AcquireSRWLockExclusive(&g_recsLock); g_open.erase(l); g_closed[l] = r; ReleaseSRWLockExclusive(&g_recsLock);
        t_list = nullptr; t_rec = nullptr;
    }
    return o_Close(l);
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
void STDMETHODCALLTYPE H_DrawInstanced(ID3D12GraphicsCommandList* l, UINT a, UINT b, UINT c, UINT d) { Draw(l); o_DrawInstanced(l, a, b, c, d); }
void STDMETHODCALLTYPE H_DrawIndexedInstanced(ID3D12GraphicsCommandList* l, UINT a, UINT b, UINT c, INT d, UINT e) { Draw(l); o_DrawIndexedInstanced(l, a, b, c, d, e); }
void STDMETHODCALLTYPE H_Dispatch(ID3D12GraphicsCommandList* l, UINT a, UINT b, UINT c) { Compute(l); o_Dispatch(l, a, b, c); }
void STDMETHODCALLTYPE H_DispatchMesh(ID3D12GraphicsCommandList6* l, UINT a, UINT b, UINT c) { Draw((ID3D12GraphicsCommandList*)l); o_DispatchMesh(l, a, b, c); }
void STDMETHODCALLTYPE H_ExecuteIndirect(ID3D12GraphicsCommandList* l, ID3D12CommandSignature* s, UINT n, ID3D12Resource* a, UINT64 ao, ID3D12Resource* c, UINT64 co)
{
    if (g_level.load(std::memory_order_relaxed) == 2) if (Rec* r = RecOf(l)) Mark(r, r->targetsKnown && !r->compute ? TargetsKey(r) : ComputeKey(r));
    o_ExecuteIndirect(l, s, n, a, ao, c, co);
}
inline void Copy(ID3D12GraphicsCommandList* l) { if (g_level.load(std::memory_order_relaxed) == 2) if (Rec* r = RecOf(l)) Mark(r, g_keyCopies); }
void STDMETHODCALLTYPE H_CopyBufferRegion(ID3D12GraphicsCommandList* l, ID3D12Resource* d, UINT64 a, ID3D12Resource* s, UINT64 b, UINT64 n) { Copy(l); o_CopyBufferRegion(l, d, a, s, b, n); }
void STDMETHODCALLTYPE H_CopyTextureRegion(ID3D12GraphicsCommandList* l, const D3D12_TEXTURE_COPY_LOCATION* d, UINT x, UINT y, UINT z, const D3D12_TEXTURE_COPY_LOCATION* s, const D3D12_BOX* b) { Copy(l); o_CopyTextureRegion(l, d, x, y, z, s, b); }
void STDMETHODCALLTYPE H_CopyResource(ID3D12GraphicsCommandList* l, ID3D12Resource* d, ID3D12Resource* s) { Copy(l); o_CopyResource(l, d, s); }
void STDMETHODCALLTYPE H_SetPipelineState(ID3D12GraphicsCommandList* l, ID3D12PipelineState* p)
{
    if (g_level.load(std::memory_order_relaxed) == 2) if (Rec* r = RecOf(l)) r->pso = p;
    o_SetPipelineState(l, p);
}
void STDMETHODCALLTYPE H_OMSetRenderTargets(ID3D12GraphicsCommandList* l, UINT n, const D3D12_CPU_DESCRIPTOR_HANDLE* rt, BOOL range, const D3D12_CPU_DESCRIPTOR_HANDLE* ds)
{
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
    o_OMSetRenderTargets(l, n, rt, range, ds);
}

void NoteView(std::unordered_map<SIZE_T, Target>& m, ID3D12Resource* res, SIZE_T at)
{
    Target t{};
    if (res) { D3D12_RESOURCE_DESC d; ID3D12Resource_GetDesc(res, &d); t.w = d.Width; t.h = d.Height; }
    AcquireSRWLockExclusive(&g_viewsLock); m[at] = t; ReleaseSRWLockExclusive(&g_viewsLock);
}
void STDMETHODCALLTYPE H_CreateRenderTargetView(ID3D12Device* d, ID3D12Resource* r, const D3D12_RENDER_TARGET_VIEW_DESC* v, D3D12_CPU_DESCRIPTOR_HANDLE h) { NoteView(g_rtv, r, h.ptr); o_CreateRenderTargetView(d, r, v, h); }
void STDMETHODCALLTYPE H_CreateDepthStencilView(ID3D12Device* d, ID3D12Resource* r, const D3D12_DEPTH_STENCIL_VIEW_DESC* v, D3D12_CPU_DESCRIPTOR_HANDLE h) { NoteView(g_dsv, r, h.ptr); o_CreateDepthStencilView(d, r, v, h); }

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
    o_ExecuteCommandLists(q, n, lists);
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
        for (auto& c : r->chunks) for (UINT i = 0; i < c.used; i++) t.push_back(g_backAt[(size_t)c.idx * CHUNK + i]);
        if (f.tickMs > 0 && t.size() >= 2)
        {
            std::lock_guard<std::mutex> l(g_sumsLock);
            for (size_t i = 0; i + 1 < t.size() && i < r->marks.size(); i++)
            {
                if (t[i + 1] < t[i]) continue;
                double ms = (double)(t[i + 1] - t[i]) * f.tickMs;
                std::string name = r->marks[i] == g_keyStart ? std::string("before the list's first work (barriers, clears)") : NameOf(r->marks[i]);
                if (r->compute) name += " (compute queue)";
                auto& a = g_sums.works[name]; a.ms += ms; a.n++; if (ms > a.longest) a.longest = ms;
            }
        }
        FreeRec(r);
    }
}

HRESULT STDMETHODCALLTYPE H_Present(IDXGISwapChain* s, UINT a, UINT b);
void Presented()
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
    g_sampled.store(f % SAMPLE_EVERY == 0, std::memory_order_relaxed);
}
HRESULT STDMETHODCALLTYPE H_Present(IDXGISwapChain* s, UINT a, UINT b) { HRESULT hr = o_Present(s, a, b); if (!(b & DXGI_PRESENT_TEST)) Presented(); return hr; }
HRESULT STDMETHODCALLTYPE H_Present1(IDXGISwapChain1* s, UINT a, UINT b, const DXGI_PRESENT_PARAMETERS* p) { HRESULT hr = o_Present1(s, a, b, p); if (!(b & DXGI_PRESENT_TEST)) Presented(); return hr; }

// ---- putting hooks into vtables ----
template <class F> void Patch(void** slot, F hook, F* orig)
{
    if (*slot == (void*)hook) return;
    DWORD was; if (!VirtualProtect(slot, sizeof(void*), PAGE_READWRITE, &was)) { Log("a vtable slot could not be written"); return; }
    if (!*orig) *orig = (F)*slot;
    *slot = (void*)hook;
    VirtualProtect(slot, sizeof(void*), was, &was);
}
#define PATCH(vt, member, name) Patch((void**)&(vt)->member, H_##name, &o_##name)

void HookSwapChain(IDXGISwapChain* s)
{
    auto* vt = (IDXGISwapChain1Vtbl*)((IDXGISwapChain1*)s)->lpVtbl;
    PATCH(vt, Present, Present);
    IDXGISwapChain1* s1 = nullptr;
    if (SUCCEEDED(IDXGISwapChain_QueryInterface(s, IID_IDXGISwapChain1, (void**)&s1))) { PATCH((IDXGISwapChain1Vtbl*)s1->lpVtbl, Present1, Present1); IDXGISwapChain1_Release(s1); }
}
HRESULT STDMETHODCALLTYPE H_CreateSwapChainForHwnd(IDXGIFactory2* f, IUnknown* d, HWND w, const DXGI_SWAP_CHAIN_DESC1* a, const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* b, IDXGIOutput* o, IDXGISwapChain1** s)
{
    HRESULT hr = o_CreateSwapChainForHwnd(f, d, w, a, b, o, s);
    if (SUCCEEDED(hr) && s && *s) { HookSwapChain((IDXGISwapChain*)*s); Log("swap chain hooked"); }
    return hr;
}
HRESULT STDMETHODCALLTYPE H_CreateSwapChain(IDXGIFactory* f, IUnknown* d, DXGI_SWAP_CHAIN_DESC* a, IDXGISwapChain** s)
{
    HRESULT hr = o_CreateSwapChain(f, d, a, s);
    if (SUCCEEDED(hr) && s && *s) { HookSwapChain(*s); Log("swap chain hooked"); }
    return hr;
}
void HookFactory(void* factory)
{
    IDXGIFactory2* f2 = nullptr;
    if (SUCCEEDED(IUnknown_QueryInterface((IUnknown*)factory, IID_IDXGIFactory2, (void**)&f2)))
    {
        PATCH((IDXGIFactory2Vtbl*)f2->lpVtbl, CreateSwapChainForHwnd, CreateSwapChainForHwnd);
        PATCH((IDXGIFactory2Vtbl*)f2->lpVtbl, CreateSwapChain, CreateSwapChain);
        IDXGIFactory2_Release(f2);
    }
}

void HookDevice(ID3D12Device* dev)
{
    static std::atomic<bool> done{false}; if (done.exchange(true)) return;
    auto* dv = (ID3D12DeviceVtbl*)dev->lpVtbl;
    PATCH(dv, CreateRenderTargetView, CreateRenderTargetView);
    PATCH(dv, CreateDepthStencilView, CreateDepthStencilView);
    g_rtvStep = ID3D12Device_GetDescriptorHandleIncrementSize(dev, D3D12_DESCRIPTOR_HEAP_TYPE_RTV);
    // A list and a queue of our own, for their vtables (shared by every list and queue of the device).
    ID3D12CommandAllocator* a = nullptr; ID3D12GraphicsCommandList* l = nullptr; ID3D12CommandQueue* q = nullptr;
    D3D12_COMMAND_QUEUE_DESC qd{}; qd.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
    if (SUCCEEDED(ID3D12Device_CreateCommandAllocator(dev, D3D12_COMMAND_LIST_TYPE_DIRECT, IID_ID3D12CommandAllocator, (void**)&a))
        && SUCCEEDED(ID3D12Device_CreateCommandList(dev, 0, D3D12_COMMAND_LIST_TYPE_DIRECT, a, nullptr, IID_ID3D12GraphicsCommandList, (void**)&l)))
    {
        auto* lv = (ID3D12GraphicsCommandList6Vtbl*)l->lpVtbl;
        o_EndQuery = (EndQuery_t)lv->EndQuery;
        PATCH(lv, Reset, Reset); PATCH(lv, Close, Close);
        PATCH(lv, DrawInstanced, DrawInstanced); PATCH(lv, DrawIndexedInstanced, DrawIndexedInstanced);
        PATCH(lv, Dispatch, Dispatch); PATCH(lv, ExecuteIndirect, ExecuteIndirect);
        ID3D12GraphicsCommandList6* l6 = nullptr;
        if (SUCCEEDED(ID3D12GraphicsCommandList_QueryInterface(l, IID_ID3D12GraphicsCommandList6, (void**)&l6))) { PATCH((ID3D12GraphicsCommandList6Vtbl*)l6->lpVtbl, DispatchMesh, DispatchMesh); ID3D12GraphicsCommandList6_Release(l6); }
        PATCH(lv, CopyBufferRegion, CopyBufferRegion); PATCH(lv, CopyTextureRegion, CopyTextureRegion); PATCH(lv, CopyResource, CopyResource);
        PATCH(lv, SetPipelineState, SetPipelineState); PATCH(lv, OMSetRenderTargets, OMSetRenderTargets);
        ID3D12GraphicsCommandList_Close(l);
        Log("command lists hooked");
    }
    else Log("no command list of our own: lists not hooked");
    if (SUCCEEDED(ID3D12Device_CreateCommandQueue(dev, &qd, IID_ID3D12CommandQueue, (void**)&q)))
    { PATCH((ID3D12CommandQueueVtbl*)q->lpVtbl, ExecuteCommandLists, ExecuteCommandLists); Log("queues hooked"); }
    if (l) ID3D12GraphicsCommandList_Release(l); if (a) ID3D12CommandAllocator_Release(a); if (q) ID3D12CommandQueue_Release(q);
}

// ---- the program's own calls to create a device and a DXGI factory (its import table) ----
typedef HRESULT(WINAPI* CreateDevice_t)(IUnknown*, D3D_FEATURE_LEVEL, REFIID, void**);
typedef HRESULT(WINAPI* CreateFactory1_t)(REFIID, void**);
typedef HRESULT(WINAPI* CreateFactory2_t)(UINT, REFIID, void**);
CreateDevice_t r_CreateDevice = nullptr; CreateFactory1_t r_CreateFactory1 = nullptr; CreateFactory2_t r_CreateFactory2 = nullptr;

HRESULT WINAPI I_D3D12CreateDevice(IUnknown* a, D3D_FEATURE_LEVEL fl, REFIID riid, void** out)
{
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
        uint64_t now = GetTickCount64();
        uint64_t reader = ((std::atomic<uint64_t>*)(g_block + READER_AT))->load(std::memory_order_acquire);
        uint32_t asked = ((std::atomic<uint32_t>*)(g_block + LEVEL_AT))->load(std::memory_order_relaxed);
        int is = reader && now - reader <= STALE_MS ? (int)(asked > 2 ? 2 : asked) : 0;
        LARGE_INTEGER t; QueryPerformanceCounter(&t);
        double elapsed = (double)(t.QuadPart - since.QuadPart) * 1000.0 / (double)g_qpf.QuadPart;
        if (is != was) { std::lock_guard<std::mutex> l(g_sumsLock); g_sums = Sums(); since = t; g_level = is; was = is; Log("the Lab reads at level %d", is); continue; }
        if (is == 0 || elapsed < PUBLISH_MS) continue;
        Sums s; { std::lock_guard<std::mutex> l(g_sumsLock); s = std::move(g_sums); g_sums = Sums(); } since = t;
        double frames = (double)(s.presents ? s.presents : 1), timed = s.sampled && s.presents ? frames * (double)s.sampled / (double)s.presents : frames;
        std::vector<std::pair<std::string, Acc>> w(s.works.begin(), s.works.end());
        std::sort(w.begin(), w.end(), [](auto& a, auto& b) { return a.second.ms > b.second.ms; });
        if (w.size() > 512) w.resize(512);
        auto* seq = (std::atomic<uint64_t>*)(g_block + SEQ_AT); uint64_t q = seq->load(std::memory_order_relaxed);
        seq->store(q + 1, std::memory_order_relaxed); std::atomic_thread_fence(std::memory_order_release);
        uint8_t* b = g_block + SNAP_AT;
        float period = (float)elapsed, avg = s.intervals ? (float)(s.frameMsSum / (double)s.intervals) : 0.f, mx = (float)s.frameMsMax; uint32_t pres = (uint32_t)s.presents, gf = 0, state = 0, nEnt = (uint32_t)w.size(), nMsg = 0;
        memcpy(b, &period, 4); memcpy(b + 4, &pres, 4); memcpy(b + 8, &gf, 4); memcpy(b + 12, &avg, 4); memcpy(b + 16, &mx, 4); memcpy(b + 20, &state, 4); memcpy(b + 24, &nEnt, 4); memcpy(b + 28, &nMsg, 4);
        for (size_t i = 0; i < w.size(); i++)
        {
            uint8_t* e = g_block + ENTRIES_AT + i * ENTRY; memset(e, 0, NAME);
            memcpy(e, w[i].first.data(), w[i].first.size() < NAME - 1 ? w[i].first.size() : NAME - 1);
            float a = (float)(w[i].second.ms / timed), bb = (float)((double)w[i].second.n / timed), c = (float)w[i].second.longest; uint16_t k = WORK, x = NO_PHASE;
            memcpy(e + 64, &a, 4); memcpy(e + 68, &bb, 4); memcpy(e + 72, &c, 4); memcpy(e + 76, &k, 2); memcpy(e + 78, &x, 2);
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
