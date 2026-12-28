// What the Windows card timer (timer/cardtimer.cpp) adds to a frame, without a game or a card: stand-in lists, a queue and a fence get
// the calls of a busy frame through the timer's own hooks. It says the time of the hooks and the time stamps put into the lists, and
// checks that the work read back is counted by the frames it came from. It ends with 0 and "ok", or says what broke.
//
//   Windows:  cl /O2 /EHsc /std:c++17 /MT /W3 tests\card-timer-cost.cpp /Fe:%TEMP%\cost.exe /link d3d12.lib dxgi.lib dxguid.lib && %TEMP%\cost.exe
//   Linux:    the same with x86_64-w64-mingw32-g++ -std=c++17 -O2 -fpermissive -w -static, newer D3D12 headers than its own, and wine
#include "../timer/cardtimer.cpp"
#include <thread>

typedef ID3D12GraphicsCommandList6Vtbl V;
void* g_table[256]; struct Stand { void** vt = g_table; char apart[56]; };
std::atomic<long> g_stamps{0}, g_resolves{0}, g_marks{0};
uint64_t g_ticks[CHUNK * CHUNKS], g_tick = 0, g_done = 0; bool g_counting = false;
HRESULT STDMETHODCALLTYPE F_Reset(void*, void*, void*) { return S_OK; }
HRESULT STDMETHODCALLTYPE F_Close(void*) { return S_OK; }
void STDMETHODCALLTYPE F_Draw(void*, UINT, UINT, INT, UINT, UINT) {}
void STDMETHODCALLTYPE F_Dispatch(void*, UINT, UINT, UINT) {}
void STDMETHODCALLTYPE F_Targets(void*, UINT, const void*, BOOL, const void*) {}
void STDMETHODCALLTYPE F_Stamp(void*, void*, int, UINT i) { g_stamps++; if (g_counting) g_ticks[i] = g_tick += 1000; }   // (each stretch of work: 1 ms)
void STDMETHODCALLTYPE F_Resolve(void*, void*, int, UINT, UINT, void*, UINT64) { g_resolves++; }
Stand g_card, g_otherCard; Stand* g_of = &g_card;   // (the device a list says it is of)
HRESULT STDMETHODCALLTYPE F_Device(void*, REFIID, void** out) { *out = g_of; return S_OK; }
ULONG STDMETHODCALLTYPE F_Gone(void*) { return 1; }
D3D12_COMMAND_LIST_TYPE STDMETHODCALLTYPE F_Type(void*) { return D3D12_COMMAND_LIST_TYPE_DIRECT; }
UINT64 STDMETHODCALLTYPE F_Completed(void*) { return g_done; }
void Must(bool ok, const char* what, double got = 0) { if (!ok) { printf("BROKEN: %s (%g)\n", what, got); fflush(stdout); exit(3); } }

std::wstring g_marked; bool g_keepMarks = false;
void STDMETHODCALLTYPE F_Marker(void*, UINT kind, const void* text, UINT bytes) { g_marks++; if (g_keepMarks) { Must(kind == 0 && bytes == (wcslen((const wchar_t*)text) + 1) * 2, "a mark's text or length"); g_marked += (const wchar_t*)text; g_marked += L"|"; } }

constexpr int LISTS = 200, PASSES = 5, DRAWS = 10, PROGRAMS = 6;   // (a frame: 10,000 draws into 1,000 sets of targets, 1,200 compute programs)
Stand g_lists[LISTS];
// The same calls as the game makes them without the timer.
void Bare(int from, int to)
{
    for (int i = from; i < to; i++)
    {
        void* l = &g_lists[i]; auto at = [&](size_t s) { return (*(void***)l)[s]; }; ((HRESULT(STDMETHODCALLTYPE*)(void*, void*, void*))at(s_Reset))(l, nullptr, nullptr);
        for (int p = 0; p < PASSES; p++)
        {
            ((void(STDMETHODCALLTYPE*)(void*, UINT, const void*, BOOL, const void*))at(s_OMSetRenderTargets))(l, 1, nullptr, FALSE, nullptr);
            for (int d = 0; d < DRAWS; d++) ((void(STDMETHODCALLTYPE*)(void*, UINT, UINT, INT, UINT, UINT))at(s_DrawIndexedInstanced))(l, 3, 1, 0, 0, 0);
        }
        for (int c = 0; c < PROGRAMS; c++) ((void(STDMETHODCALLTYPE*)(void*, UINT, UINT, UINT))at(s_Dispatch))(l, 1, 1, 1);
        ((HRESULT(STDMETHODCALLTYPE*)(void*))at(s_Close))(l);
    }
}
void Record(int from, int to)
{
    for (int i = from; i < to; i++)
    {
        auto* l = (ID3D12GraphicsCommandList*)&g_lists[i]; H_Reset(l, nullptr, nullptr);
        for (int p = 0; p < PASSES; p++)
        {
            D3D12_CPU_DESCRIPTOR_HANDLE rt{(SIZE_T)(p + 1)}; H_OMSetRenderTargets(l, 1, &rt, FALSE, nullptr);
            for (int d = 0; d < DRAWS; d++) H_DrawIndexedInstanced(l, 3, 1, 0, 0, 0);
        }
        for (int c = 0; c < PROGRAMS; c++)
        {
#ifdef BEFORE
            H_SetPipelineState(l, (ID3D12PipelineState*)(size_t)(i * PROGRAMS + c + 1));
#endif
            H_Dispatch(l, 1, 1, 1);
        }
        H_Close(l);
    }
}
// The lists of a frame given to the queue, as H_ExecuteCommandLists does it around the queue's own calls.
void Run(ID3D12Fence* fence, double tickMs)
{
    std::lock_guard<std::mutex> f(g_flightsLock);
    for (auto& s : g_lists)
    {
        auto it = g_closed.find((ID3D12GraphicsCommandList*)&s); if (it == g_closed.end()) continue;
        g_flights.push_back({it->second, fence, 1, tickMs}); g_closed.erase(it);
    }
#ifndef BEFORE
    g_closedN = 0;
#endif
}

int main()
{
    QueryPerformanceFrequency(&g_qpf);
#define PUT(m, f) s_##m = offsetof(V, m) / sizeof(void*); g_table[s_##m] = (void*)f
    PUT(Reset, F_Reset); PUT(Close, F_Close); PUT(DrawIndexedInstanced, F_Draw); PUT(Dispatch, F_Dispatch); PUT(OMSetRenderTargets, F_Targets);
    tr_Reset = (void*)F_Reset; tr_Close = (void*)F_Close; tr_DrawIndexedInstanced = (void*)F_Draw; tr_Dispatch = (void*)F_Dispatch; tr_OMSetRenderTargets = (void*)F_Targets;
#ifdef BEFORE
    tr_SetPipelineState = (void*)F_Close;
#endif
    g_table[offsetof(V, EndQuery) / sizeof(void*)] = (void*)F_Stamp; g_table[offsetof(V, ResolveQueryData) / sizeof(void*)] = (void*)F_Resolve; g_table[offsetof(V, GetType) / sizeof(void*)] = (void*)F_Type; g_table[offsetof(V, SetMarker) / sizeof(void*)] = (void*)F_Marker;
    static void* fenceTable[32]; for (auto& f : fenceTable) f = (void*)F_Completed; struct { void** vt; } fence{fenceTable};
    g_table[offsetof(V, GetDevice) / sizeof(void*)] = (void*)F_Device; g_table[2] = (void*)F_Gone; g_device = (ID3D12Device*)&g_card;
    g_heap = (ID3D12QueryHeap*)1; g_backAt = g_ticks; g_keyStart = NameIdx("(start)");
#ifndef BEFORE
    g_keyCompute = NameIdx("compute");
#endif
    for (SIZE_T p = 1; p <= PASSES; p++) g_rtv[p] = {(UINT64)(100 * p), 100};

    // ---- the time of the hooks, a frame, on one thread and on four at once ----
    auto frame = [&](int threads) { std::vector<std::thread> t; for (int k = 0; k < threads; k++) t.emplace_back(g_level < 0 ? Bare : Record, LISTS * k / threads, LISTS * (k + 1) / threads); for (auto& x : t) x.join(); };
    for (int threads : { 1, 4 })
        for (int level : { -1, 0, 1, 2 }) for (bool timed : { false, true })
        {
            if (timed && level < 2) continue;
            g_level = level; g_sampled = timed; g_done = 1; g_stamps = 0; g_resolves = 0; const int N = 200; double best = 1e9, sum = 0;
            for (int i = 0; i < N; i++) { double t = NowMs(); frame(threads); t = NowMs() - t; sum += t; if (t < best) best = t; Run((ID3D12Fence*)&fence, 0); Land(); }
            printf("%d thread%s, %s: %.3f ms (at best %.3f), %ld time stamps, %ld read-backs\n", threads, threads > 1 ? "s" : "", level < 0 ? "no timer" : level == 0 ? "not read" : level == 1 ? "read" : timed ? "read in detail, a timed frame" : "read in detail", sum / N, best, g_stamps / N, g_resolves / N);
        }

#ifndef BEFORE
    // ---- the crash breadcrumbs' marks: their time, and that each stands where the work changes kind ----
    g_level = 0; g_lightCrumbs = true;
    for (int threads : { 1, 4 })
    {
        g_marks = 0; const int N = 200; double best = 1e9, sum = 0; for (int i = 0; i < N; i++) { double t = NowMs(); frame(threads); t = NowMs() - t; sum += t; if (t < best) best = t; }
        printf("%d thread%s, not read, with marks: %.3f ms (at best %.3f), %ld marks\n", threads, threads > 1 ? "s" : "", sum / N, best, g_marks / N);
    }
    g_keepMarks = true; Record(0, 1);
    Must(g_marked == L"the start of the list|draws into 1 target|draws into 1 target|draws into 1 target|draws into 1 target|draws into 1 target|compute work|", "the marks of a list", (double)g_marked.size());
    { auto* l = (ID3D12GraphicsCommandList*)&g_lists[0]; D3D12_CPU_DESCRIPTOR_HANDLE rt{1}; g_marked.clear(); H_Dispatch(l, 1, 1, 1); H_DrawIndexedInstanced(l, 3, 1, 0, 0, 0); H_OMSetRenderTargets(l, 8, &rt, FALSE, &rt); H_OMSetRenderTargets(l, 0, nullptr, FALSE, &rt); }
    Must(g_marked == L"more draws into the same targets|draws into 8 targets and depth|draws into depth only|", "the marks after a change", (double)g_marked.size());
    g_keepMarks = false; g_lightCrumbs = false;

    // ---- the sums: two frames begun, their work read back at different times ----
    { std::lock_guard<std::mutex> l(g_sumsLock); g_sums = Sums(); }
    g_level = 2; g_sampled = true; g_counting = true;
    for (int f = 1; f <= 2; f++)
    {
        g_frame = f * SAMPLE_EVERY; Record(0, LISTS); g_done = 0; Run((ID3D12Fence*)&fence, 0.001); Land();
        Must(g_sums.sampled == (uint64_t)(f - 1), "a frame was counted before the card had done its work", (double)g_sums.sampled);
        g_done = 1; Land(); Must(g_sums.sampled == (uint64_t)f, "a frame whose work was read back was not counted once", (double)g_sums.sampled);
    }
    double draws = g_sums.works["draws 300x100, 1 target"].ms, compute = g_sums.works["compute after draws 500x100, 1 target"].ms;
    Must(draws == 2.0 * LISTS, "the draws' time", draws); Must(compute == 2.0 * LISTS, "compute is one stretch, whatever its programs", compute);
    // A list begun in a timed frame, let go without running: nothing is left, and the next frames take the short way.
    Record(0, LISTS); g_sampled = false; Record(0, LISTS); Must(g_open.empty() && g_closed.empty() && !g_openN && !g_closedN, "records of lists begun again were left behind");
    // A list of a second device (another card, a look at what the first can do): never a stamp of the first one's.
    g_sampled = true; g_of = &g_otherCard; g_stamps = 0; Record(0, LISTS); Must(!g_stamps && g_open.empty(), "a list of another device got time stamps", (double)g_stamps); g_of = &g_card; g_sampled = false;
    for (auto& c : g_chunkBusy) Must(!c, "a place for time stamps was not given back");
#endif
    printf("ok\n"); fflush(stdout); _exit(0);
}
