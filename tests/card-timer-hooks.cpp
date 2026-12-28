// Puts the card timer's hooks (timer/hook.h) into functions that many threads are running at that very moment, with others
// being begun and ending and taking memory all the while, as at a game's start. It ends with 0 and "ok", or says what broke.
//
//   Linux:    x86_64-w64-mingw32-g++ -std=c++17 -O2 -static -o /tmp/hooks.exe tests/card-timer-hooks.cpp && wine /tmp/hooks.exe
//   Windows:  cl /O2 /EHsc /std:c++17 /MT /W3 tests\card-timer-hooks.cpp /Fe:%TEMP%\hooks.exe && %TEMP%\hooks.exe
//
// Run it many times: one start is one chance only. A run that never ends is a failure too: a thread was left held.
#define _CRT_SECURE_NO_WARNINGS
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <cstdarg>
#include <cstdio>
#include <mutex>
#include <string>
#include <thread>
#include <vector>
// (as cardtimer.cpp's: with a lock and memory of its own)
namespace { std::mutex g_logLock; std::string g_told; void Log(const char* f, ...) { std::lock_guard<std::mutex> l(g_logLock); char b[512]; va_list a; va_start(a, f); vsnprintf(b, sizeof b, f, a); va_end(a); g_told += b; g_told += '\n'; } }
#include "../timer/hook.h"

// The functions, written as bytes. One kind begins as most of Windows' do: pushes and a stack step, then x + 1, then all of it
// back. The other swaps a register with memory and back, which is slow: a thread stands between those two, inside the bytes that
// are moved away, most of the time.
const uint8_t CODE[] = { 0x53, 0x56, 0x57, 0x55, 0x48, 0x83, 0xEC, 0x28, 0x8D, 0x41, 0x01, 0x48, 0x83, 0xC4, 0x28, 0x5D, 0x5F, 0x5E, 0x5B, 0xC3 };
const uint8_t SLOW[] = { 0x48, 0x87, 0x1C, 0x24, 0x48, 0x87, 0x1C, 0x24, 0x8D, 0x41, 0x01, 0xC3 };
const int N = 12;
typedef int (*Fn)(int);
Fn victim[N]; void* way[N]; std::atomic<long> through[N]; std::atomic<bool> over{false}; std::atomic<long> begun{0};
void Broken(const char* what) { printf("BROKEN: %s\n%s", what, g_told.c_str()); fflush(stdout); TerminateProcess(GetCurrentProcess(), 3); }
template <int I> int Hook(int x) { Fn f = (Fn)way[I]; if (!f) Broken("a hook was called before its way back was known"); through[I]++; return f(x); }
template <int... I> void HookAll(std::integer_sequence<int, I...>) { (InlineHook((uint8_t*)victim[I], (void*)Hook<I>, "victim", &way[I]), ...); }
void CallAll(int times) { for (int k = 0; k < times && !over; k++) for (int i = 0; i < N; i++) if (victim[i](k) != k + 1) Broken("a wrong answer"); }
LONG WINAPI Crashed(EXCEPTION_POINTERS* e) { char b[80]; snprintf(b, sizeof b, "a crash, 0x%08lX\n", (unsigned long)e->ExceptionRecord->ExceptionCode); DWORD n; WriteFile(GetStdHandle(STD_OUTPUT_HANDLE), b, (DWORD)strlen(b), &n, nullptr); TerminateProcess(GetCurrentProcess(), 4); return 0; }

int main(int argc, char** argv)
{
    SetUnhandledExceptionFilter(Crashed);
    int threads = argc > 1 ? atoi(argv[1]) : 6;
    auto* at = (uint8_t*)VirtualAlloc(nullptr, 4096, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
    for (int i = 0; i < N; i++) { if (i % 2) memcpy(at + 64 * i, SLOW, sizeof SLOW); else memcpy(at + 64 * i, CODE, sizeof CODE); victim[i] = (Fn)(at + 64 * i); }
    DWORD was; VirtualProtect(at, 4096, PAGE_EXECUTE_READ, &was);
    std::vector<std::thread> all;
    for (int i = 0; i < threads; i++) all.emplace_back([] { while (!over) CallAll(1000); });
    // memory and the log's lock, in and out: whoever holds one of them while the hooks go in must not be waited for
    all.emplace_back([] { while (!over) { std::string s(1000 + begun % 5000, 'x'); std::vector<int> v(s.size()); if (v.size() != s.size()) Broken("memory"); } });
    all.emplace_back([] { while (!over) { std::lock_guard<std::mutex> l(g_logLock); SwitchToThread(); } });
    // threads that come and go, each running the functions at once
    for (int i = 0; i < 2; i++) all.emplace_back([] { while (!over) { std::thread t([] { CallAll(20); }); t.join(); begun++; } });
    Sleep(30);
    LARGE_INTEGER f, a, b; QueryPerformanceFrequency(&f); QueryPerformanceCounter(&a);
    HookAll(std::make_integer_sequence<int, N>()); HooksIn();
    QueryPerformanceCounter(&b);
    Sleep(50); over = true; for (auto& t : all) t.join();
    over = false; CallAll(1);
    for (int i = 0; i < N; i++) if (!through[i]) Broken("a function was not hooked");
    MEMORY_BASIC_INFORMATION m; VirtualQuery(at, &m, sizeof m); if (m.Protect != PAGE_EXECUTE_READ) Broken("the page was left writable");
    std::string last = g_told.substr(0, g_told.size() - 1); last = last.substr(last.rfind('\n') + 1);
    printf("ok: %s, %.1f ms, %ld threads came and went\n", last.c_str(), (double)(b.QuadPart - a.QuadPart) * 1000 / (double)f.QuadPart, begun.load()); fflush(stdout);
    return 0;
}
