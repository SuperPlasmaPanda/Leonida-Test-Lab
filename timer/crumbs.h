// What Windows' breadcrumbs (DRED) say of a crashed card, as text for the report. Plain data in, text out: nothing here asks Windows or
// the card, so tests/card-timer-parts.cpp tries it with made-up lists. (Templates: that test has its own, simpler nodes with the same names.)
#pragma once
#include <windows.h>
#include <cstdint>
#include <cstdio>
#include <string>

namespace {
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

// The lists the card was running or still had to run, from the first node on.
// light: only the timer's own marks are in them, each set before the work it names. The card passed `last` of them, so it was in the work of the last one passed.
template <class Node> std::string CrumbText(const Node* head, bool light = false)
{
    std::string out; char b[512];
    int shown = 0, lists = 0, waiting = 0;
    // (first the lists the card was in the middle of; those it had not begun only wait behind the one that hung: shown when there is no other)
    for (int pass = 0; pass < 2 && (pass == 0 || shown == 0); pass++) for (auto* n = head; n; n = n->pNext)
    {
        UINT last = n->pLastBreadcrumbValue ? *n->pLastBreadcrumbValue : 0;
        if (pass == 0) { lists++; if (last == 0 && n->BreadcrumbCount) waiting++; }
        if (last >= n->BreadcrumbCount || shown >= 4 || (pass == 0) == (last == 0)) continue;   // (finished lists, or enough shown)
        auto step = [&](UINT i) { return OpName(n->pCommandHistory[n->BreadcrumbCount > 65536 ? i % 65536 : i]); };   // (a longer list's history is a ring of so many)
        shown++;
        std::string name = Narrow(n->pCommandListDebugNameA, n->pCommandListDebugNameW), queue = Narrow(n->pCommandQueueDebugNameA, n->pCommandQueueDebugNameW);
        if (light)
        {
            auto work = [&](UINT i) { for (UINT c = 0; c < n->BreadcrumbContextsCount; c++) if (n->pBreadcrumbContexts[c].BreadcrumbIndex == i) return Narrow(nullptr, n->pBreadcrumbContexts[c].pContextString); return std::string(); };
            snprintf(b, sizeof b, "\nA list the card had not finished%s%s%s%s: %u of its %u marks passed.", name.empty() ? "" : " (", name.c_str(), name.empty() ? "" : ")", queue.empty() ? "" : (" on queue " + queue).c_str(), last, n->BreadcrumbCount);
            out += b; std::string at = last ? work(last - 1) : "", before;
            if (!at.empty()) out += " The work it was on: " + at + ".";
            for (UINT i = last > 7 ? last - 7 : 0; i + 1 < last; i++) { std::string w = work(i); if (!w.empty()) before += (before.empty() ? " " : ", ") + w; }
            out += before.empty() ? "\n" : "\nWork before it:" + before + ".\n";
            continue;
        }
        snprintf(b, sizeof b, "\nA list the card had not finished%s%s%s%s: %u of its %u steps done. The step it was on: %s.\n",
            name.empty() ? "" : " (", name.c_str(), name.empty() ? "" : ")", queue.empty() ? "" : (" on queue " + queue).c_str(), last, n->BreadcrumbCount, step(last));
        out += b;
        if (last > 0) out += "Steps before it:";
        for (UINT i = last >= 6 ? last - 6 : 0; i < last; i++) { out += " "; out += step(i); out += (i + 1 < last ? "," : ".\n"); }
        for (UINT c = 0; c < n->BreadcrumbContextsCount; c++)
            if (n->pBreadcrumbContexts[c].BreadcrumbIndex <= last && n->pBreadcrumbContexts[c].BreadcrumbIndex + 8 >= last)
            { std::string t = Narrow(nullptr, n->pBreadcrumbContexts[c].pContextString); if (!t.empty()) { out += "Marked by the game near there: " + t + "\n"; } }
    }
    if (lists == 0) out += "\nWindows recorded no work in progress on the card: it was lost between pieces of work (as a test removal is), not while running one.\n";
    else { snprintf(b, sizeof b, "\n%d lists were still known to the card; %d of them unfinished are shown, and %d had not begun.\n", lists, shown, waiting); out += b; }
    return out;
}

// The place in memory the card failed at, and what is or was there.
template <class Node> std::string FaultText(unsigned long long at, const Node* live, const Node* freed)
{
    std::string out; char b[512];
    snprintf(b, sizeof b, "\nThe card read or wrote memory it should not have (a page fault at 0x%llX).\n", at); out += b;
    int k = 0; for (auto* a = live; a && k < 4; a = a->pNext, k++) { std::string nm = Narrow(a->ObjectNameA, a->ObjectNameW); snprintf(b, sizeof b, "There: a live object (kind %d)%s%s\n", (int)a->AllocationType, nm.empty() ? "" : ": ", nm.c_str()); out += b; }
    k = 0; for (auto* a = freed; a && k < 4; a = a->pNext, k++) { std::string nm = Narrow(a->ObjectNameA, a->ObjectNameW); snprintf(b, sizeof b, "There: an object the game had just let go (kind %d)%s%s: memory used after it was freed\n", (int)a->AllocationType, nm.empty() ? "" : ": ", nm.c_str()); out += b; }
    return out;
}
}   // namespace
