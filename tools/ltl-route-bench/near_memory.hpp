// Memory of ours near enough to the game's code to be reached from it by a call or a jump (Linux; used by game_cars.cpp and linux_host.cpp).
#pragma once
#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <sys/mman.h>

namespace ltl {

constexpr uintptr_t NEAR_PAGE = 0x1000, NEAR_STEP = 0x10000, NEAR_PIECE = 0x100;

// The next number of a line of /proc/self/maps, and `text` behind it. (Not sscanf or strtoul: g++ 13 on asks a newer C library for those.)
inline uintptr_t next_number(const char*& text, unsigned base)
{
    uintptr_t n = 0;
    for (;; ++text) {
        const unsigned digit = *text >= '0' && *text <= '9' ? unsigned(*text - '0') : *text >= 'a' && *text <= 'f' ? unsigned(*text - 'a' + 10) : 16;
        if (digit >= base) return n;
        n = n * base + digit;
    }
}

// Whether everything from `from` to `to` is held by the build itself and used for nothing: no file, no access.
inline bool held_unused(uintptr_t from, uintptr_t to)
{
    FILE* maps = fopen("/proc/self/maps", "re"); if (!maps) return false;
    char line[1024];
    while (from < to && fgets(line, sizeof line, maps)) {   // 14b06d000-14b100000 ---p 00000000 00:00 0
        const char* p = line; const uintptr_t a = next_number(p, 16); if (*p++ != '-') continue;
        const uintptr_t b = next_number(p, 16); if (b <= from) continue;
        if (a > from || strncmp(p, " ---p ", 6) != 0) break;
        p += 6; next_number(p, 16); if (strncmp(p, " 00:00 0", 8) != 0) break;   // (a file or a driver's memory)
        from = b;
    }
    fclose(maps); return from >= to;
}

// A build may hold every address around the game for itself, so nothing is free there (PengVIn: from 4 MB to 128 GB). But programs are
// put into memory in steps of 64 KB, as on Windows, and what is left of the game's last step belongs to it and is used by nobody.
// Its first page is for code of ours, in pieces, and its second for the numbers of each.
inline uint8_t* piece_behind(uintptr_t game)
{
    static std::atomic<uintptr_t> next{1};   // (the first piece stays empty: a piece is told from pages of our own by where it begins)
    static const uintptr_t behind = [game]() -> uintptr_t {
        uint32_t pe = 0, size = 0; const auto* at = reinterpret_cast<const uint8_t*>(game);
        memcpy(&pe, at + 0x3C, 4); memcpy(&size, at + pe + 80, 4);
        const uintptr_t from = (game + size + NEAR_PAGE - 1) & ~(NEAR_PAGE - 1), to = (from + NEAR_STEP - 1) & ~(NEAR_STEP - 1);
        if (to - from < 2 * NEAR_PAGE || !held_unused(from, from + 2 * NEAR_PAGE)) return 0;
        void* p = reinterpret_cast<void*>(from);
        const bool ours = mprotect(p, 2 * NEAR_PAGE, PROT_READ | PROT_WRITE) == 0 && mprotect(p, NEAR_PAGE, PROT_READ | PROT_WRITE | PROT_EXEC) == 0;
        return ours ? from : 0;
    }();
    if (!behind) return nullptr;
    const uintptr_t n = next.fetch_add(1);
    return n < NEAR_PAGE / NEAR_PIECE ? reinterpret_cast<uint8_t*>(behind + n * NEAR_PIECE) : nullptr;
}

// Room for up to 100h bytes of code near `to`, to be written now and closed with near_runs; as much for numbers is one page further on.
// game: where the game's program is.
inline uint8_t* near_pages(uintptr_t to, uintptr_t game)
{
    const uintptr_t from = to & ~(NEAR_STEP - 1);
    for (uintptr_t away = NEAR_STEP; away < 0x70000000; away += NEAR_STEP) {
        for (const uintptr_t p : {from - away, from + away}) {
            if (p < NEAR_STEP || p > 0x7FFF00000000) continue;
            void* got = mmap(reinterpret_cast<void*>(p), 2 * NEAR_PAGE, PROT_READ | PROT_WRITE, MAP_PRIVATE | MAP_ANONYMOUS | MAP_FIXED_NOREPLACE, -1, 0);
            if (got == reinterpret_cast<void*>(p)) return static_cast<uint8_t*>(got);
            if (got != MAP_FAILED) munmap(got, 2 * NEAR_PAGE);
        }
    }
    return piece_behind(game);
}

inline bool pages_of_our_own(const uint8_t* p) { return reinterpret_cast<uintptr_t>(p) % NEAR_PAGE == 0; }
// The code there may run from now on. (A piece could already: others are written beside it while it does.)
inline bool near_runs(uint8_t* p) { return !pages_of_our_own(p) || mprotect(p, NEAR_PAGE, PROT_READ | PROT_EXEC) == 0; }
inline void near_back(uint8_t* p) { if (pages_of_our_own(p)) munmap(p, 2 * NEAR_PAGE); }

} // namespace ltl
