// Tries the parts of the card timer that need no card: its hooks in a class's table of functions (timer/vtable.h) and what its report says
// of a crashed card (timer/crumbs.h), with made-up tables and lists. It ends with 0 and "ok", or says what broke.
//
//   Linux:    x86_64-w64-mingw32-g++ -std=c++17 -O1 -static -o /tmp/parts.exe tests/card-timer-parts.cpp && wine /tmp/parts.exe
//   Windows:  cl /O2 /EHsc /std:c++17 /MT /W3 tests\card-timer-parts.cpp /Fe:%TEMP%\parts.exe && %TEMP%\parts.exe
#define _CRT_SECURE_NO_WARNINGS
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <cstdarg>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>
namespace { std::string g_told; void Log(const char* f, ...) { char b[512]; va_list a; va_start(a, f); vsnprintf(b, sizeof b, f, a); va_end(a); g_told += b; g_told += '\n'; } }
#include "../timer/vtable.h"
#include "../timer/crumbs.h"

void Must(bool ok, const char* what, const std::string& got = "") { if (!ok) { printf("BROKEN: %s\n%s\n", what, got.c_str()); fflush(stdout); exit(3); } }

// ---- a table of functions, as an object's first word points at ----
typedef int (*Fn)(void*);
int One(void*) { return 1; } int Two(void*) { return 2; }
const size_t SLOT = 3;
int Ours(void* o) { return 10 + ((Fn)Orig(o, SLOT))(o); }
void* g_under = nullptr; int Theirs(void* o) { return 100 + ((Fn)g_under)(o); }   // (another program's hook, put over ours)
struct Object { void** vt; int Call() { return ((Fn)vt[SLOT])(this); } };
void** Table(Fn f) { auto** t = (void**)VirtualAlloc(nullptr, 4096, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE); for (int i = 0; i < 256; i++) t[i] = (void*)f; DWORD was; VirtualProtect(t, 4096, PAGE_READONLY, &was); return t; }
void Put(void** t, void* f) { DWORD was; VirtualProtect(t, 4096, PAGE_READWRITE, &was); t[SLOT] = f; VirtualProtect(t, 4096, was, &was); }
bool ReadOnly(void** t) { MEMORY_BASIC_INFORMATION m; VirtualQuery(t, &m, sizeof m); return m.Protect == PAGE_READONLY; }

void Tables()
{
    Object a{Table(One)}, b{Table(Two)};
    Must(Orig(&a, SLOT) == (void*)One, "a table never hooked is asked for its own function");
    PatchSlot(a.vt, SLOT, (void*)Ours); PatchSlot(b.vt, SLOT, (void*)Ours);
    Must(a.Call() == 11 && b.Call() == 12, "two classes were given each other's function");
    Must(a.vt[SLOT + 1] == (void*)One && ReadOnly(a.vt), "more than the one place was changed, or the table was left open for writing");
    PatchSlot(a.vt, SLOT, (void*)Ours); Must(a.Call() == 11, "hooked twice");
    g_under = a.vt[SLOT]; Put(a.vt, (void*)Theirs); PatchSlot(a.vt, SLOT, (void*)Ours);
    Must(a.vt[SLOT] == (void*)Theirs && a.Call() == 111, "another program's hook over ours was taken for the original: the two would call each other without end");
    Put(a.vt, (void*)One); PatchSlot(a.vt, SLOT, (void*)Ours); Must(a.Call() == 11, "a hook that was taken out was not put back");
    std::vector<Object> many; for (int i = 0; i < 70; i++) { many.push_back({Table(i % 2 ? One : Two)}); PatchSlot(many.back().vt, SLOT, (void*)Ours); }
    for (int i = 0; i < 70; i++) { int r = many[i].Call(), own = i % 2 ? 1 : 2; Must(i < 62 ? r == 10 + own : r == own, "a table past the 64th: it stays the game's own"); }
    Must(g_told.find("too many vtables") != std::string::npos, "nothing was said of the tables left alone", g_told);
}

// ---- the lists of a crashed card, with Windows' names for their parts ----
struct Context { UINT BreadcrumbIndex; const wchar_t* pContextString; };
struct Node
{
    const char* pCommandListDebugNameA; const wchar_t* pCommandListDebugNameW; const char* pCommandQueueDebugNameA; const wchar_t* pCommandQueueDebugNameW;
    UINT BreadcrumbCount; const UINT* pLastBreadcrumbValue; const int* pCommandHistory; const Node* pNext; UINT BreadcrumbContextsCount; const Context* pBreadcrumbContexts;
};
struct Held { const char* ObjectNameA; const wchar_t* ObjectNameW; int AllocationType; const Held* pNext; };
bool Has(const std::string& s, const char* t) { return s.find(t) != std::string::npos; }

void Crumbs()
{
    const int steps[] = { 15, 12, 3, 6, 7, 7, 7, 7, 34, 17 }; const UINT none = 0, all = 10, eight = 8, two = 2;
    Context marks[] = { { 0, L"shadows" }, { 7, L"GI pass" }, { 9, L"later" } };
    Node waits{ nullptr, nullptr, nullptr, nullptr, 10, &none, steps, nullptr, 0, nullptr }, done{ "done", nullptr, nullptr, nullptr, 10, &all, steps, &waits, 0, nullptr },
        hung{ nullptr, L"main list", "graphics", nullptr, 10, &eight, steps, &done, 3, marks };
    std::string s = CrumbText(&hung);
    Must(Has(s, "A list the card had not finished (main list) on queue graphics: 8 of its 10 steps done. The step it was on: rays sent (DispatchRays)."), "the list that hung", s);
    Must(Has(s, "Steps before it: a draw, compute work (Dispatch), a buffer copy, a buffer copy, a buffer copy, a buffer copy."), "the steps before it", s);
    Must(Has(s, "near there: GI pass") && Has(s, "near there: shadows") && !Has(s, "later"), "the game's own marks", s);
    Must(Has(s, "3 lists were still known to the card; 1 of them unfinished are shown, and 1 had not begun."), "the count of lists", s);
    s = CrumbText(&waits); Must(Has(s, ": 0 of its 10 steps done. The step it was on: a barrier.") && !Has(s, "Steps before it"), "only lists that had not begun", s);
    s = CrumbText((const Node*)nullptr); Must(Has(s, "no work in progress"), "no list at all", s);
    // a list longer than what is kept of it: its history begins again from the front
    std::vector<int> ring(65536, 3); ring[4] = 34; const UINT at = 65540; Node longer{ "long", nullptr, nullptr, nullptr, 70000, &at, ring.data(), nullptr, 0, nullptr };
    s = CrumbText(&longer); Must(Has(s, "65540 of its 70000 steps done. The step it was on: rays sent"), "a very long list", s);
    std::vector<Node> many(6, Node{ "x", nullptr, nullptr, nullptr, 10, &two, steps, nullptr, 0, nullptr }); for (int i = 0; i < 5; i++) many[i].pNext = &many[i + 1];
    s = CrumbText(&many[0]); Must(Has(s, "6 lists were still known to the card; 4 of them unfinished are shown"), "no more than four are shown", s);
    // names longer than the text has room for
    // light breadcrumbs: only the timer's marks, each before its work
    UINT three = 3, zero = 0; Context lightMarks[] = { { 0, L"the start of the list" }, { 1, L"draws into depth only" }, { 2, L"compute work" }, { 3, L"copies" } }; const int marker[4] = {};
    Node light{ nullptr, nullptr, nullptr, nullptr, 4, &three, marker, nullptr, 4, lightMarks }; s = CrumbText(&light, true);
    Must(Has(s, "3 of its 4 marks passed. The work it was on: compute work.") && Has(s, "Work before it: the start of the list, draws into depth only.") && !Has(s, "copies"), "light breadcrumbs", s);
    light.pLastBreadcrumbValue = &zero; s = CrumbText(&light, true); Must(Has(s, "0 of its 4 marks passed.\n") && !Has(s, "work it was on"), "light breadcrumbs of a list not begun", s);
    light.pLastBreadcrumbValue = &three; light.BreadcrumbContextsCount = 0; s = CrumbText(&light, true); Must(Has(s, "3 of its 4 marks passed.\n"), "light breadcrumbs without their texts", s);
    std::string name(2000, 'n'); Node big{ name.c_str(), nullptr, nullptr, nullptr, 10, &two, steps, nullptr, 0, nullptr }; Must(CrumbText(&big).size() < 2000, "a very long name");
    Must(std::string(OpName(-1)) == "another step" && std::string(OpName(9999)) == "another step", "a step Windows adds later");

    Held freed{ "old texture", nullptr, 5, nullptr }, live{ nullptr, L"", 4, nullptr };
    s = FaultText(0xABC000ull, &live, &freed);
    Must(Has(s, "a page fault at 0xABC000") && Has(s, "There: a live object (kind 4)\n") && Has(s, "just let go (kind 5): old texture: memory used after it was freed"), "a page fault", s);
}

int main() { Tables(); Crumbs(); printf("ok: the tables of functions and the crashed card's report\n"); return 0; }
