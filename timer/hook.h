// Hooks in a function itself: its first instructions are moved away and a jump to the hook is written in their place,
// while the game runs. (part of cardtimer.cpp, which has Log; also built alone by tests/card-timer-hooks.cpp)
//
// Another thread may be in the middle of those first bytes at that moment: it would go on inside the jump and crash. So the
// game's other threads are held while the jump is written, and one that stands inside the moved instructions goes on in
// their copy. While any thread is held, nothing here may wait for one: it could hold the lock of the heap, of Windows'
// loader or of the log. So between the first hold and the last let go there are only calls straight into Windows' kernel,
// with memory and addresses that were got before. Every way out lets all of them go again.
#pragma once
#include <windows.h>
#include <atomic>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <mutex>

namespace {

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
// ---- the game's other threads, held ----
typedef LONG(NTAPI* NextThread_t)(HANDLE process, HANDLE after, ACCESS_MASK access, ULONG attributes, ULONG flags, HANDLE* next);
typedef LONG(NTAPI* SuspendThread_t)(HANDLE thread, ULONG* was);
struct ThreadFacts { LONG exitCode; void* block; HANDLE process, id; ULONG_PTR affinity; LONG priority, base; };   // (THREAD_BASIC_INFORMATION)
typedef LONG(NTAPI* AskThread_t)(HANDLE thread, int what, void* to, ULONG size, ULONG* got);
NextThread_t r_NextThread = nullptr; SuspendThread_t r_Suspend = nullptr; AskThread_t r_AskThread = nullptr;
constexpr LONG NO_MORE_THREADS = (LONG)0x8000001A, THREAD_ENDS = (LONG)0xC000004B;
constexpr size_t MAX_THREADS = 4096;
struct Seen { HANDLE thread; bool held; };
Seen g_seen[MAX_THREADS]; size_t g_seenN = 0; int g_moved = 0;

// A hook ready to go in: all that needs memory or a lock is done.
struct Ready { uint8_t* target; uint8_t* copy; uint8_t* relay; int len; uint8_t start[24]; DWORD had; const char* name; bool in; };
Ready g_ready[32]; int g_readyN = 0;
std::mutex g_hookLock;   // (one at a time: also two functions that share a page, and its protection)

// Holds every other thread. The list of a process' threads grows at its end, and each thread stands still before the next
// is asked for: those that were begun meanwhile come up too, and once there is no next one, nobody is left to begin another.
// A thread that is ending runs none of the game's code any more. False: one could not be held or moved (let go, try again).
bool Hold()
{
    HANDLE last = nullptr; DWORD me = GetCurrentThreadId();
    for (;;)
    {
        HANDLE t = nullptr;
        LONG r = r_NextThread(GetCurrentProcess(), last, THREAD_SUSPEND_RESUME | THREAD_GET_CONTEXT | THREAD_SET_CONTEXT | THREAD_QUERY_LIMITED_INFORMATION, 0, 0, &t);
        if (r == NO_MORE_THREADS) return true;
        if (r < 0) return false;
        if (g_seenN == MAX_THREADS) { CloseHandle(t); return false; }
        Seen& s = g_seen[g_seenN++]; s.thread = t; s.held = false; last = t;
        ThreadFacts f;
        if (r_AskThread(t, 0, &f, sizeof f, nullptr) < 0) return false;   // (it could be this one)
        if ((DWORD)(uintptr_t)f.id == me) continue;
        auto ended = [&] { return r_AskThread(t, 0, &f, sizeof f, nullptr) >= 0 && f.exitCode != (LONG)STILL_ACTIVE; };
        r = r_Suspend(t, nullptr);
        if (r < 0) { if (r == THREAD_ENDS || ended()) continue; return false; }
        s.held = true;
        if (r_AskThread(t, 0, &f, sizeof f, nullptr) >= 0 && !f.block) continue;   // (not begun yet, so nowhere in the code. Under Wine its maker, held already, still has to begin it: asked where it is, it would never answer)
        CONTEXT c; c.ContextFlags = CONTEXT_CONTROL;   // (asked for, it is only told once the thread really stands still)
        if (!GetThreadContext(t, &c)) { if (ended()) continue; return false; }
        for (int i = 0; i < g_readyN; i++)
        {
            Ready& h = g_ready[i]; auto at = (uintptr_t)c.Rip, from = (uintptr_t)h.target;
            if (at <= from || at >= from + (uintptr_t)h.len) continue;   // (at its very start it takes the jump)
            c.Rip = (uintptr_t)h.copy + (at - from);   // (the same instructions, as long as they were; good also if no hook goes in)
            if (!SetThreadContext(t, &c)) return false;
            g_moved++;
        }
    }
}
void LetGo()
{
    for (size_t i = 0; i < g_seenN; i++) if (g_seen[i].held) ResumeThread(g_seen[i].thread);
    for (size_t i = 0; i < g_seenN; i++) CloseHandle(g_seen[i].thread);
    g_seenN = 0;
}

// Makes a hook of the function at `target` ready; *was: how to call the function as it was (null: it will not be hooked). It
// goes in with the next HooksIn.
void InlineHook(uint8_t* target, void* hook, const char* name, void** was)
{
    std::lock_guard<std::mutex> g(g_hookLock);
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
    if (g_readyN == (int)(sizeof g_ready / sizeof *g_ready)) { Log("%s: too many hooks at once: not hooked", name); return; }
    Ready& h = g_ready[g_readyN]; h.target = target; h.copy = stub; h.relay = relay; h.len = len; memcpy(h.start, target, len); h.name = name; h.in = false;
    if (!VirtualProtect(target, 16, PAGE_EXECUTE_READWRITE, &h.had)) { Log("%s: could not be written: not hooked", name); return; }
    g_readyN++;
    // (told before the function is changed: a thread that calls the function, and so the hook, right after needs it)
    *was = stub; std::atomic_thread_fence(std::memory_order_seq_cst);
}

// The hooks made ready go in, all at once.
void HooksIn()
{
    std::lock_guard<std::mutex> g(g_hookLock);
    if (!g_readyN) return;
    static bool asked = false;
    if (!asked)   // (asked of the loader now, while everybody runs)
    {
        asked = true; HMODULE nt = GetModuleHandleW(L"ntdll.dll");
        r_NextThread = (NextThread_t)GetProcAddress(nt, "NtGetNextThread"); r_Suspend = (SuspendThread_t)GetProcAddress(nt, "NtSuspendThread");
        r_AskThread = (AskThread_t)GetProcAddress(nt, "NtQueryInformationThread");
    }
    bool can = r_NextThread && r_Suspend && r_AskThread, held = false; int tries = 0; size_t threads = 0;
    while (can && !held && tries < 50)
    {
        if (tries++) Sleep(1);   // (all let go: the one that stood in the way is somewhere else soon)
        held = Hold(); threads = g_seenN;
        if (held)
            for (int i = 0; i < g_readyN; i++)
            {
                Ready& h = g_ready[i]; if (memcmp(h.target, h.start, h.len) != 0) continue;   // (another program's hook came first)
                // (the jump, and the three bytes after it as they are, in one write)
                LONG64 start; memcpy(&start, h.target, 8); auto* patch = (uint8_t*)&start; patch[0] = 0xE9; int32_t to = (int32_t)(h.relay - (h.target + 5)); memcpy(patch + 1, &to, 4);
                InterlockedExchange64((LONG64*)h.target, start); h.in = true;
            }
        LetGo();
    }
    for (int i = g_readyN - 1; i >= 0; i--)   // (backwards: of two on one page the first knows how the page was)
    {
        Ready& h = g_ready[i]; DWORD was; VirtualProtect(h.target, 16, h.had, &was); FlushInstructionCache(GetCurrentProcess(), h.target, h.len);
    }
    for (int i = 0; i < g_readyN; i++)
    {
        Ready& h = g_ready[i];
        if (h.in) Log("%s hooked in the function (%d bytes moved)", h.name, h.len);
        else Log("%s: %s: not hooked", h.name, held ? "changed by another program meanwhile" : "the game's threads could not be held");
    }
    Log("%d hooks, %zu threads held, %d of them moved on, %d tries", g_readyN, threads ? threads - 1 : 0, g_moved, tries);
    g_readyN = g_moved = 0;
}

}   // namespace
