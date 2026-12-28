// Everything the game keeps about the people or vehicles near a place: the thing itself, each of its parts, and the first bytes of what those
// point to. For places/full.py, which compares ours with the game's own. Reading only; only in our own tests (`watch full` in a route).
//
// Read in the game file (GTA VI 1.0.2.1). A thing's number [thing+9Ch] has its sort in bits 17 to 21 and its row in the lower 17. Each sort has
// a record of 238h bytes: +14h how many columns, +20h the table row by column of u16 (FFFF: it has not got that part), +30h per column
// where such parts are and how long one is; from +40h on, per kind of part, its column (FF: none). SORTS_USER is one of the functions that go
// this way (it fetches the part with the skeleton): the records' place is taken from it, and what is found is checked with it.
// People have one more such table with columns of its own; their core part is column 18 of it (4E59150).
// Part of game_cars.cpp, after watch.hpp.
#if !defined(_WIN32)
#include "own_memory.hpp"
#endif
namespace {
// (a place that may be gone: false, and nothing stops)
bool peek(const void* from, void* to, size_t n)
{
#if defined(_WIN32)
    SIZE_T got = 0; return ReadProcessMemory(GetCurrentProcess(), from, to, n, &got) && got == n;
#else
    return ltl::read_own(from, to, n);
#endif
}

constexpr uintptr_t SORTS_USER = 0x4E25990, CORES_BEFORE = 0xABBF3B0 - 0xABBEEB8;   // (the table with the core parts lies so far before the records)
// mov eax,511h; lea rdx,[records]; bextr eax,ecx,eax; imul r8,rax,238h; mov eax,[r8+rdx+14h]
constexpr int SORTS_USER_IS[] = {0xB8, 0x11, 0x05, 0x00, 0x00, 0x48, 0x8D, 0x15, X, X, X, X, 0xC4, 0xE2, 0x78, 0xF7, 0xC1, 0x4C, 0x69, 0xC0, 0x38, 0x02, 0x00, 0x00, 0x41, 0x8B, 0x44, 0x10, 0x14};
constexpr size_t SORT = 0x238, KINDS_FROM = 0x40, KINDS_TO = 0xC0, LONGEST = 0x4000, POINTED = 0x100;
constexpr uint32_t ITSELF = 0xFFFFFFFF, CORE = 0x2000, HAS = 0x2001; constexpr int MOST_POINTED = 600;

struct Out {
    uint8_t* to; size_t room, used = 0;
    // One piece: which part (0: the thing itself, CORE: a person's core part, HAS: their row of that table, else the byte of the record that names its column), where in it the pointer stood, bytes.
    bool piece(uint32_t part, uint32_t from, const void* p, uint32_t n)
    {
        if (room - used < n + 12u || !peek(p, to + used + 12, n)) return false;
        const uint32_t head[3] = {part, from, n}; memcpy(to + used, head, 12); used += n + 12;
        return true;
    }
};

// What a piece just written points to: (heap only; each place once)
void pointed(Out& out, uint32_t part, size_t start, uint32_t n, uint64_t* seen, int& n_seen, uintptr_t base, size_t size)
{
    for (uint32_t i = 0; i + 8 <= n && n_seen < MOST_POINTED; i += 8) {
        const uint64_t p = at<uint64_t>(out.to + start, i);
        if (p < 0x100000000 || p >= 0x7FF000000000 || p & 7 || (p >= base && p < base + size)) continue;
        bool known = false; for (int k = 0; k < n_seen && !known; ++k) known = seen[k] == p;
        if (!known && out.piece(part, i, reinterpret_cast<const void*>(p), POINTED)) seen[n_seen++] = p;
    }
}

// One thing: its handle, its place, then its pieces, then a piece of no part. false: no room for it, nothing written.
bool whole(const uint8_t* v, uint32_t stride, const uint64_t* id, const uint8_t* records, const uint8_t* cores, uintptr_t base, size_t size, Out& out)
{
    const size_t began = out.used; if (out.room - out.used < 0x100000) return false;   // (no thing is longer: 600 x 100h, and its parts)
    static uint64_t seen[MOST_POINTED]; int n_seen = 0;
    memcpy(out.to + out.used, id, 16); memcpy(out.to + out.used + 16, v + 0x70, 16); out.used += 32;
    auto take = [&](uint32_t part, const void* p, uint32_t n) {
        const size_t start = out.used + 12; if (out.piece(part, ITSELF, p, n)) pointed(out, part, start, n, seen, n_seen, base, size);
    };
    take(0, v, stride);
    uint8_t record[SORT]; const uint32_t number = at<uint32_t>(v, 0x9C), sort = number >> 17 & 31, row = number & 0x1FFFF;
    if (records && peek(records + sort * SORT, record, SORT)) {
        const uint32_t columns = at<uint32_t>(record, 0x14);
        for (uint32_t c = 0; c < columns && columns < 0x80; ++c) {
            uint16_t which = 0xFFFF; uint64_t store[2] = {};
            if (!peek(at<const uint8_t*>(record, 0x20) + (size_t(row) * columns + c) * 2, &which, 2) || which == 0xFFFF) continue;
            if (!peek(at<const uint8_t*>(record, 0x30) + size_t(c) * 16, store, 16) || !store[0] || !store[1] || store[1] > LONGEST) continue;
            size_t kind = KINDS_FROM; while (kind < KINDS_TO && record[kind] != c) ++kind;
            take(uint32_t(kind < KINDS_TO ? kind : 0x1000 + c), reinterpret_cast<const uint8_t*>(store[0]) + which * store[1], uint32_t(store[1]));
        }
    }
    if (cores && sort == 3 && peek(cores, record, KINDS_FROM) && at<uint32_t>(record, 0x14) < 0x200) {
        const uint32_t columns = at<uint32_t>(record, 0x14); out.piece(HAS, ITSELF, at<const uint8_t*>(record, 0x20) + size_t(row) * columns * 2, columns * 2);
    }
    uint16_t which = 0xFFFF; uint64_t core[2] = {};
    if (cores && sort == 3 && peek(cores, record, KINDS_FROM) && at<uint32_t>(record, 0x14) > 18
        && peek(at<const uint8_t*>(record, 0x20) + (size_t(row) * at<uint32_t>(record, 0x14) + 18) * 2, &which, 2) && which != 0xFFFF
        && peek(at<const uint8_t*>(record, 0x30) + 18 * 16, core, 16) && core[0] && core[1] >= 0x40 && core[1] <= LONGEST)
        out.piece(CORE, ITSELF, reinterpret_cast<const uint8_t*>(core[0]) + which * core[1], 0x40);
    if (out.room - out.used < 12) { out.used = began; return false; }
    const uint32_t end[3] = {ITSELF, ITSELF, 0}; memcpy(out.to + out.used, end, 12); out.used += 12;
    return true;
}

int full(const Pool& pool, uint8_t kind, HandleFn handle, const uint8_t* records, const uint8_t* cores, uintptr_t base, size_t size, const float* near_to, float radius, int most, Out& out)
{
    // (the nearest: at each turn the next one farther)
    int n = 0; float after = -1; uint32_t last = 0xFFFFFFFF;
    while (n < most) {
        float best = radius * radius; uint32_t who = 0xFFFFFFFF;
        for (uint32_t i = 0; i < pool.capacity; ++i) {
            if (~pool.flags[i] & pool.in_use || i == last) continue;
            const uint8_t* v = pool.first + size_t(i) * pool.stride; if (v[0x30] != kind || !at<uint64_t>(v, 0x20)) continue;
            const float x = at<float>(v, 0x70) + 32.0f * at<int16_t>(v, 0x7C) - near_to[0], y = at<float>(v, 0x74) + 32.0f * at<int16_t>(v, 0x7E) - near_to[1],
                z = at<float>(v, 0x78) - near_to[2], apart = x * x + y * y + z * z;
            if (apart > after && apart < best) { best = apart; who = i; }
        }
        if (who == 0xFFFFFFFF) break;
        after = best; last = who;
        const uint8_t* v = pool.first + size_t(who) * pool.stride; alignas(16) uint64_t id[2] = {}; handle(v, id, 2);
        if (!(id[0] | id[1])) continue;
        if (!whole(v, pool.stride, id, records, cores, base, size, out)) break;
        ++n;
    }
    return n;
}

// The records, where this game's code is the one known; nullptr: only the things themselves are read.
const uint8_t* sorts()
{
    const auto* p = reinterpret_cast<const uint8_t*>(g_base) + SORTS_USER; uint8_t code[sizeof SORTS_USER_IS / sizeof(int)];
    if (!peek(p, code, sizeof code)) return nullptr;
    for (size_t i = 0; i < sizeof code; ++i) if (SORTS_USER_IS[i] >= 0 && code[i] != SORTS_USER_IS[i]) return nullptr;
    return target(p + 8);
}

const uint8_t* core_records() { const uint8_t* records = sorts(); return records ? records - CORES_BEFORE : nullptr; }

int64_t full_all(int32_t people, const float* near_to, float radius, int32_t most, uint8_t* to, uint64_t room, uint64_t* game)
{
    if (!ready() || !g_game.people) return -1;
    const Pool* pool = *(people ? g_game.people : g_game.pool); if (!pool || !pool->first || !pool->flags) return 0;
    const auto* pe = reinterpret_cast<const uint8_t*>(g_base); pe += at<uint32_t>(pe, 0x3C);
    Out out{to, size_t(room)}; const uint8_t* records = sorts(); const uint8_t* cores = core_records(); game[0] = g_base; game[1] = at<uint32_t>(pe, 80); game[2] = records != nullptr;
    g_game.lock(g_game.lock_at);
    ltl::always([&] { full(*pool, people ? 3 : 2, g_game.handle, records, cores, g_base, game[1], near_to, radius, most, out); }, [&] { g_game.unlock(g_game.lock_at); });
    return int64_t(out.used);
}
} // namespace

// The nearest `most` people or vehicles, one after the other, into `to`: how many bytes; -1: this game's lists are not known.
// game: where the program is, how long it is, whether the parts are known.
extern "C" int64_t ltl_full(int32_t people, const float* near_to, float radius, int32_t most, uint8_t* to, uint64_t room, uint64_t* game)
{
    GUARDED { return full_all(people, near_to, radius, most, to, room, game); }
    ON_FAULT { return -1; }
}

// For the check in watch.rs: a made-up list of people and records of sorts.
extern "C" int64_t ltl_full_walk(const void* pool, void* handle, const uint8_t* records, const uint8_t* cores, const float* near_to, float radius, int32_t most, uint8_t* to, uint64_t room)
{
    Out out{to, size_t(room)}; full(*static_cast<const Pool*>(pool), 3, reinterpret_cast<HandleFn>(handle), records, cores, 1, 0, near_to, radius, most, out);
    return int64_t(out.used);
}
