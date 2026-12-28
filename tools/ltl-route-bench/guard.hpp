// A piece of code in which a wrong address does not end the game: the game's own memory is read and its own functions are called there,
// and either may turn out to be gone, or of another game version.
//   GUARDED { ... } ON_FAULT { ... }                what to do instead after a fault
//   ltl::always([&] { ... }, [&] { ... });          the second also after a fault in the first (a lock given back), which then goes on outward
// Windows has this in its compiler. On Linux the fault comes as a signal, and the way out is a jump back to the innermost GUARDED of the
// same thread. As on Windows, nothing in between is tidied up, and the build's own handler comes first for what may be its own business:
// a page that is there but may not be touched so is how builds notice that the game writes to memory the card uses.
#pragma once
#if defined(_WIN32)
#include <windows.h>
#define GUARDED __try
#define ON_FAULT __except (EXCEPTION_EXECUTE_HANDLER)
namespace ltl {
template <class Body, class End> void always(const Body& body, const End& end) { __try { body(); } __finally { end(); } }
}
#else
#include <csetjmp>
#include <csignal>
#include <cstdlib>
#include <mutex>

namespace ltl {
struct Guard;
inline thread_local Guard* t_guard __attribute__((tls_model("initial-exec"))) = nullptr;   // (this thread's innermost one; a signal handler may read this kind)
inline struct sigaction g_before[2];   // (the build's own handlers: of SIGSEGV, of SIGBUS)
void watch_faults();

struct Guard {
    sigjmp_buf back; Guard* outer = t_guard;
    Guard() { watch_faults(); t_guard = this; }
    ~Guard() { t_guard = outer; }
    Guard(const Guard&) = delete; Guard& operator=(const Guard&) = delete;
};

inline void fault(int sig, siginfo_t* about, void* at)
{
    const struct sigaction& before = g_before[sig == SIGBUS]; const bool has = before.sa_handler != SIG_DFL && before.sa_handler != SIG_IGN;
    // (no memory there, or no address at all: nobody's business but ours)
    if (Guard* g = t_guard; g && about->si_code > 0 && (!has || about->si_code != SEGV_ACCERR || sig != SIGSEGV)) {
        pthread_sigmask(SIG_SETMASK, &static_cast<ucontext_t*>(at)->uc_sigmask, nullptr); siglongjmp(g->back, 1);
    }
    if (!has) { sigaction(sig, &before, nullptr); if (about->si_code <= 0) raise(sig); return; }   // (it happens again, as if we were not there)
    if (before.sa_flags & SA_SIGINFO) before.sa_sigaction(sig, about, at); else before.sa_handler(sig);
}
// Once, at the first GUARDED: long after the build has set up its own.
inline void watch_faults()
{
    static std::once_flag once;
    std::call_once(once, [] {
        const int all[2] = {SIGSEGV, SIGBUS};
        for (int i = 0; i < 2; ++i) {
            if (sigaction(all[i], nullptr, &g_before[i]) != 0) continue;
            struct sigaction ours = g_before[i]; ours.sa_sigaction = fault; ours.sa_flags = (g_before[i].sa_flags & ~int(SA_RESETHAND)) | SA_SIGINFO | SA_ONSTACK;
            sigaction(all[i], &ours, nullptr);
        }
    });
}
template <class Body> [[gnu::noinline]] void run(const Body& body) { body(); }
template <class Body, class End> void always(const Body& body, const End& end)
{
    if (Guard g; sigsetjmp(g.back, 0) == 0) run(body);
    else { Guard* const outer = t_guard = g.outer; end(); if (!outer) abort(); siglongjmp(outer->back, 1); }
    end();
}
}
#define GUARDED if (ltl::Guard guard_here; sigsetjmp(guard_here.back, 0) == 0)
#define ON_FAULT else
#endif
