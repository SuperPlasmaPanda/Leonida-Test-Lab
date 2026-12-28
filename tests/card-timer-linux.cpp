// The Linux card timer's sums, tried with a made-up driver, no game and no card: where a time stamp goes into a command
// buffer (Stamp), and which work the time between two stamps is counted for (Land).
//   g++ -std=gnu++20 -O1 -fno-exceptions -fno-rtti -Wno-unused-function -I<Vulkan-Headers>/include -o /tmp/cards tests/card-timer-linux.cpp -lpthread -ldl && /tmp/cards
#include "../timer/linux/ltl-cardtimer.cpp"

namespace {
int g_bad = 0;
void Must(bool ok, const std::string& what) { if (!ok) { printf("WRONG: %s\n", what.c_str()); g_bad++; } }
bool Near(double a, double b) { return std::fabs(a - b) < 1e-9; }

// ---- the made-up card: its clock is moved on by hand, and what it has run is known at once, or not yet ----
std::vector<uint64_t> g_queries; std::vector<uint8_t> g_ready; uint64_t g_clock = 0; bool g_running = false; int g_resetsInList = 0, g_resets = 0;
VKAPI_ATTR VkResult VKAPI_CALL MakePool(VkDevice, const VkQueryPoolCreateInfo* i, const VkAllocationCallbacks*, VkQueryPool* out) { g_queries.assign(i->queryCount, 0); g_ready.assign(i->queryCount, 0); *out = (VkQueryPool)1; return VK_SUCCESS; }
VKAPI_ATTR void VKAPI_CALL ResetPool(VkDevice, VkQueryPool, uint32_t at, uint32_t n) { g_resets++; std::fill_n(&g_ready[at], n, 0); }
VKAPI_ATTR void VKAPI_CALL ResetInList(VkCommandBuffer, VkQueryPool, uint32_t at, uint32_t n) { g_resetsInList++; std::fill_n(&g_ready[at], n, 0); }
VKAPI_ATTR void VKAPI_CALL Write(VkCommandBuffer, VkPipelineStageFlagBits, VkQueryPool, uint32_t at) { g_queries[at] = g_clock; g_ready[at] = 1; }
VKAPI_ATTR VkResult VKAPI_CALL Read(VkDevice, VkQueryPool, uint32_t at, uint32_t n, size_t, void* out, VkDeviceSize, VkQueryResultFlags flags)
{
    auto* o = (uint64_t*)out; bool all = true;
    for (uint32_t i = 0; i < n; i++)
    {
        const bool ready = g_ready[at + i] && !g_running; all &= ready; if (ready) *o = g_queries[at + i];
        o++; if (flags & VK_QUERY_RESULT_WITH_AVAILABILITY_BIT) *o++ = ready;
    }
    return all ? VK_SUCCESS : VK_NOT_READY;
}

Dev& Card()
{
    static Dev d{}; d.CreateQueryPool = MakePool; d.ResetQueryPool = ResetPool; d.CmdResetQueryPool = ResetInList; d.CmdWriteTimestamp = Write; d.GetQueryPoolResults = Read; d.period = 1e6;   // (a tick is a millisecond)
    return d;
}
uint32_t g_phase = NONE; uint32_t PhaseNowFake() { return g_phase; }
const VkQueue DRAWS = (VkQueue)1, COMPUTE = (VkQueue)2;

struct List   // one command buffer: work of a kind, and how long the card takes for it
{
    Cmd m{}; List(bool compute = false, bool again = false) { m.d = &Card(); m.rec = std::make_shared<Rec>(); m.rec->d = m.d; m.rec->compute = compute; m.rec->again = again; Stamp(&m, g_keyStart); }
    List& Work(uint32_t kind, uint64_t ms) { Stamp(&m, kind); g_clock += ms; return *this; }
    std::shared_ptr<Rec> End() { Stamp(&m, END); return m.rec; }
};
void Send(VkQueue q, std::shared_ptr<Rec> r, double ago = 0) { Card().flights[q].push_back({r, NowMs() - ago}); }
Acc Of(const char* name) { auto it = g_sums.works.find(name); return it == g_sums.works.end() ? Acc{} : it->second; }
void Fresh() { g_sums.works.clear(); for (auto& p : g_sums.phases) p.clear(); Card().lastDraw.clear(); g_landed = 0; }
int Busy() { int n = 0; for (auto& c : Card().chunkBusy) n += c.load(); return n; }

void Kinds()
{
    Fresh(); const uint32_t big = NameIdx("draws 1712x960, 6 targets and depth"), shadow = NameIdx("draws 2048x2048, depth only");
    { List l; g_clock += 2; l.Work(big, 5).Work(big, 3).Work(g_keyCompute, 4).Work(shadow, 1).Work(g_keyCompute, 2).Work(big, 7); Send(DRAWS, l.End()); }
    Must(Card().flights[DRAWS].front().rec->marks.size() == 7, "the same work twice in a row got a stamp of its own, or a change got none");
    Land(&Card());
    Acc a = Of("draws 1712x960, 6 targets and depth"); Must(Near(a.ms, 15) && a.n == 2 && Near(a.longest, 8), Text("the big draws: %g ms in %d stretches, longest %g; not 15 in 2, longest 8", a.ms, (int)a.n, a.longest));
    Must(Near(Of("before the list's first work (barriers, clears)").ms, 2), "the time before the first work");
    Must(Near(Of("compute after draws 1712x960, 6 targets and depth").ms, 4) && Near(Of("compute after draws 2048x2048, depth only").ms, 2), "compute is named by the draws before it");
    { List l; l.Work(g_keyCompute, 6); Send(DRAWS, l.End()); } Land(&Card());
    Must(Near(Of("compute after draws 1712x960, 6 targets and depth").ms, 10), "the draws before it may be in the list sent before");
    { List l(true); l.Work(g_keyCompute, 9).Work(g_keyCopies, 3); Send(COMPUTE, l.End()); } Land(&Card());
    Must(Near(Of("async compute").ms, 9) && Near(Of((NameOf(g_keyCopies) + " (compute queue)").c_str()).ms, 3), "the compute queue's work is kept apart");
    Must(g_landed == 3 && Busy() == 0, Text("%d lists read, not 3, or their places for stamps were not given back (%d)", (int)g_landed, Busy()));
}

void Phases()
{
    Fresh(); g_phaseNow = PhaseNowFake; const uint32_t a = NameIdx("draws a"), b = NameIdx("draws b");
    { g_phase = 7; List l; l.Work(a, 2).Work(b, 3); g_phase = 8; l.Work(b, 4); g_phase = 7; l.Work(b, 5); Send(DRAWS, l.End()); } Land(&Card()); g_phase = NONE; g_phaseNow = nullptr;
    auto& p = g_sums.phases[0]; Must(Near(p[7].ms, 10) && p[7].n == 2 && Near(p[8].ms, 4) && p[8].n == 1, Text("the game's phases: 7 took %g ms in %d runs (10 in 2), 8 took %g in %d (4 in 1)", p[7].ms, (int)p[7].n, p[8].ms, (int)p[8].n));
    Must(Near(Of("draws b").ms, 12) && Of("draws b").n == 3, "the same work in another phase is a stretch of its own");
}

void Waiting()
{
    Fresh(); const uint32_t a = NameIdx("draws a");
    g_running = true; { List l; l.Work(a, 5); Send(DRAWS, l.End()); } Land(&Card());
    Must(g_landed == 0 && Card().flights[DRAWS].size() == 1, "work the card still runs was counted, or let go");
    Card().flights[DRAWS].front().sentMs -= 11000; Land(&Card());
    Must(Card().flights[DRAWS].empty() && Of("draws a").n == 0, "stamps that never come: after 10 s they are let go, and count for nothing");
    g_running = false; { List l; l.Work(a, 5); auto r = l.End(); g_ready[(size_t)r->chunks[0].idx * CHUNK] = 0; Send(DRAWS, r); } Land(&Card());
    Must(Of("draws a").n == 0 && Card().flights[DRAWS].empty(), "a list of which a stamp is missing counts for nothing");
    { List l; l.Work(a, 5); Stamp(&l.m, a); g_clock -= 50; Send(DRAWS, l.End()); g_clock += 50; } Land(&Card());
    Must(Of("draws a").ms == 0, "a clock that goes back is no work");
}

void Long()
{
    Fresh(); const uint32_t a = NameIdx("draws a"), b = NameIdx("draws b");
    { List l; for (int i = 0; i < 400; i++) l.Work(i % 2 ? b : a, 1); Send(DRAWS, l.End()); }
    Must(Card().flights[DRAWS].front().rec->chunks.size() == 2, "400 changes need a second place for stamps"); Land(&Card());
    Must(Near(Of("draws a").ms, 200) && Near(Of("draws b").ms, 200), Text("a list over two places: %g and %g ms, not 200 and 200", Of("draws a").ms, Of("draws b").ms));
    Fresh(); { List l; for (int i = 0; i < 5000; i++) l.Work(i % 2 ? b : a, 1); Send(DRAWS, l.End()); }
    Must(Card().flights[DRAWS].front().rec->chunks.size() == 8, "a very long list takes 8 places, no more"); Land(&Card());
    Must(Near(Of("draws a").ms + Of("draws b").ms, 5000), Text("a very long list: %g ms in all, not 5000", Of("draws a").ms + Of("draws b").ms));
    // one the game may send again: one place only, cleared by the card itself, and kept while the game has the list
    Fresh(); g_resetsInList = 0; { List l(false, true); for (int i = 0; i < 400; i++) l.Work(i % 2 ? b : a, 1); auto r = l.End(); Must(r->chunks.size() == 1 && g_resetsInList == 1, "a list sent again: one place, cleared in the list"); Send(DRAWS, r); Send(DRAWS, r); Land(&Card()); Must(g_landed == 2 && Near(Of("draws a").ms + Of("draws b").ms, 800), Text("sent twice: %g ms, not 800", Of("draws a").ms + Of("draws b").ms)); }
    // quiet: nothing may be written into it now
    { List l; l.m.quiet = true; l.Work(a, 1); Must(l.m.rec->marks.size() == 1, "a stamp in a list that may hold none now"); }
    Must(Busy() == 0, Text("%d places for stamps never given back", Busy()));
}
}

int main()
{
    g_keyStart = NameIdx("start"); g_keyCompute = NameIdx("compute"); g_keyCopies = NameIdx("copies");
    Kinds(); Phases(); Waiting(); Long();
    puts(g_bad ? "NOT OK" : "ok: the stamps of the Linux card timer and the work they are counted for"); return g_bad ? 1 : 0;
}
