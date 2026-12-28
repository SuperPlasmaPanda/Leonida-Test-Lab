// Hooks in a class's table of functions (vtable): each table keeps its own originals. Needs Log(). Tried without a card by
// tests/card-timer-parts.cpp.
#pragma once
#include <windows.h>
#include <atomic>
#include <mutex>
#include <string>

namespace {
// Originals by vtable: objects of different classes (a build's own wrappers, another device) keep their own.
struct VtOrig { void** vt; void* orig[256]; };
VtOrig g_vts[64]; std::atomic<int> g_nvt{0}; std::mutex g_vtLock;
inline void* Orig(const void* obj, size_t slot)
{
    void** vt = *(void***)obj; int n = g_nvt.load(std::memory_order_acquire);
    for (int i = 0; i < n; i++) if (g_vts[i].vt == vt) return g_vts[i].orig[slot];
    return vt[slot];   // (not patched: the vtable's own)
}
void PatchSlot(void** vt, size_t slot, void* hook)
{
    std::lock_guard<std::mutex> l(g_vtLock);
    if (vt[slot] == hook) return;
    int n = g_nvt.load(std::memory_order_relaxed), i = 0;
    for (; i < n; i++) if (g_vts[i].vt == vt) break;
    // (known, and not ours any more: only when our hook was taken out is it put back. Another program's hook over ours calls ours as "the
    //  original": taken as the original of ours, the two would call each other without end)
    if (i < n && g_vts[i].orig[slot] && vt[slot] != g_vts[i].orig[slot]) return;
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
}   // namespace
