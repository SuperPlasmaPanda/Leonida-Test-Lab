// The camera flight's guard against wrong addresses (tools/ltl-route-bench/guard.hpp), on Linux. tests/flight-linux.py builds and runs it.
//   flight-guard-linux        a game without a handler of its own for such faults
//   flight-guard-linux own    one that has one, as builds that notice this way that the game writes to memory the card uses
#include <atomic>
#include <csignal>
#include <cstdio>
#include <cstring>
#include <sys/mman.h>
#include <sys/wait.h>
#include <thread>
#include <unistd.h>
#include "guard.hpp"

namespace {
char* g_page = nullptr; int g_builds = 0, g_unlocked = 0; bool g_ok = true;

void of_the_build(int, siginfo_t* about, void*)
{
    auto* at = static_cast<char*>(about->si_addr); ++g_builds;
    if (at < g_page || at >= g_page + 4096) { puts("WRONG: the build was asked about an address that is not its own"); _exit(1); }
    mprotect(g_page, 4096, PROT_READ | PROT_WRITE);
}
void must(bool so, const char* what) { if (!so) { printf("WRONG: %s\n", what); g_ok = false; } }

__attribute__((noinline)) int read_at(const volatile int* p) { return *p; }
int look(const int* p) { GUARDED { return read_at(p); } ON_FAULT { return -1; } }
int locked(const int* p) { int r = 0; ltl::always([&] { r = read_at(p); }, [&] { ++g_unlocked; }); return r; }
int look_locked(const int* p) { GUARDED { return locked(p); } ON_FAULT { return -2; } }
}

int main(int argc, char** argv)
{
    const bool own = argc > 1 && !strcmp(argv[1], "own"); const int five = 5;
    const auto* nothing = reinterpret_cast<const int*>(uintptr_t(16)); const auto* no_address = reinterpret_cast<const int*>(uintptr_t(0xDEADBEEFDEADBEEF));
    if (own) {
        struct sigaction a{}; a.sa_sigaction = of_the_build; a.sa_flags = SA_SIGINFO; sigaction(SIGSEGV, &a, nullptr);
        g_page = static_cast<char*>(mmap(nullptr, 4096, PROT_READ, MAP_PRIVATE | MAP_ANONYMOUS, -1, 0));
    }
    // (again and again: after the first one the signal must not stay blocked)
    for (int i = 0; i < 1000; ++i) {
        must(look(&five) == 5 && look_locked(&five) == 5, "a good address was not read");
        must(look(nothing) == -1 && look(no_address) == -1 && look_locked(nothing) == -2, "a wrong address was not told");
    }
    must(g_unlocked == 2000, "the lock was not given back once each time");
    std::atomic<int> wrong{0}; std::thread all[4];
    for (auto& t : all) t = std::thread([&] { for (int i = 0; i < 20000; ++i) if (look(nothing) != -1 || look(&five) != 5) ++wrong; });
    for (auto& t : all) t.join();
    must(wrong == 0, "threads got in each other's way");
    if (own) {
        GUARDED { g_page[3] = 7; } ON_FAULT { must(false, "the build was not asked about its own page"); }
        must(g_page[3] == 7 && g_builds == 1, "the write to the build's own page was lost");
    }
    // (outside of a guard it still ends the game, as before)
    if (!own) {
        const pid_t child = fork(); if (child == 0) { read_at(nothing); _exit(0); }
        int how = 0; waitpid(child, &how, 0); must(WIFSIGNALED(how) && WTERMSIG(how) == SIGSEGV, "a fault outside of a guard was hidden");
    }
    printf("%s: the guard against wrong addresses%s\n", g_ok ? "OK" : "WRONG", own ? ", in a build with a handler of its own" : "");
    return !g_ok;
}
