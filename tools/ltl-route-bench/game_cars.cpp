// The game's own lists of the vehicles and of the people that are there now, read as the game's own loops read it (GTA VI 1.0.2.1).
//
// The game's two searches for a vehicle (GET_CLOSEST_VEHICLE, GET_RANDOM_VEHICLE_IN_SPHERE) stop the script when a vehicle
// near the place has no seats' data: they look it up, get nothing, and read from it. So the list is walked here instead, and
// the game is asked only for each vehicle's script handle. Everything is found by code patterns, not by fixed addresses.
//
// Used by src/scene.rs in a game script's turn, on Windows (in VISE's core) and Linux (linux_host.cpp) alike; both say where
// the game's program is with ltl_game_at.
#include <cmath>
#include <thread>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <atomic>
#include <initializer_list>
#include <utility>
#include "guard.hpp"

#if defined(_WIN32)
#include <windows.h>
#undef MS
#define MS
#else
#include <ctime>
#include <fcntl.h>
#include <sys/mman.h>
#include <unistd.h>
#include "near_memory.hpp"
#define MS __attribute__((ms_abi))
#endif

namespace {

using LockFn = MS void (*)(void* lock);
using HandleFn = MS void (*)(const uint8_t* vehicle, uint64_t* handle, uint32_t kind);

struct Pool {
    const uint8_t* first; uint32_t stride, capacity, used; uint32_t pad[5]; const uint32_t* flags; uint32_t in_use;
};
static_assert(sizeof(void*) != 8 || (offsetof(Pool, flags) == 0x28 && offsetof(Pool, in_use) == 0x30));

struct Game { const Pool* const* pool; const Pool* const* people; HandleFn handle; LockFn lock, unlock; void* lock_at; };
uintptr_t g_base = 0; Game g_game{}; bool g_looked = false;

template <class T> T at(const uint8_t* p, size_t offset) { T v; memcpy(&v, p + offset, sizeof v); return v; }
const uint8_t* target(const uint8_t* rel32) { return rel32 + 4 + at<int32_t>(rel32, 0); }

int places_in_code(const int* want, size_t n, const uint8_t** first)
{
    const auto* base = reinterpret_cast<const uint8_t*>(g_base);
    const auto* pe = base + at<uint32_t>(base, 0x3C);
    const auto* section = pe + 24 + at<uint16_t>(pe, 20); int hits = 0;
    for (int s = at<uint16_t>(pe, 6); s > 0; --s, section += 40) {
        if (!(at<uint32_t>(section, 36) & 0x20000000u)) continue;   // (not code)
        const uint8_t* p = base + at<uint32_t>(section, 12); const uint8_t* end = p + at<uint32_t>(section, 8);
        while (size_t(end - p) >= n && (p = static_cast<const uint8_t*>(memchr(p, want[0], size_t(end - p) - n + 1)))) {
            size_t i = 1; while (i < n && (want[i] < 0 || p[i] == want[i])) ++i;
            if (i == n) { if (hits++ == 0) *first = p; if (hits == 2) return hits; }
            ++p;
        }
    }
    return hits;
}

// The places a pattern stands in the game's code (-1: any byte), up to two. None where some of that code can't be read: a build may not have
// all of it ready, and most of what asks here is asked outside of a guard.
int places(const int* want, size_t n, const uint8_t** first)
{
    GUARDED { return places_in_code(want, n, first); }
    ON_FAULT { return 0; }
}

constexpr int X = -1;
// A loop over the vehicles: mov rsi,[the pool]; mov edi,[rsi+0Ch].
constexpr int POOL[] = {0x56, 0x57, 0x48, 0x83, 0xEC, 0x28, 0x48, 0x8B, 0x35, X, X, X, X, 0x8B, 0x7E, 0x0C, 0x85, 0xFF, 0x74, 0x3F};
// The same loop over the people (its last byte tells it from another list's).
constexpr int PEOPLE[] = {0x56, 0x57, 0x48, 0x83, 0xEC, 0x28, 0x48, 0x8B, 0x05, X, X, X, X, 0x8B, 0x78, 0x0C, 0x85, 0xFF, 0x74, 0x4F};
// The function that gives a thing its script handle.
constexpr int HANDLE[] = {0x56, 0x57, 0x53, 0x48, 0x83, 0xEC, 0x20, 0xC5, 0xF8, 0x57, 0xC0, 0x44, 0x89, 0xC3};
// The two searches' handlers (the same bytes): they take the scripts' lock first and give it back last.
constexpr int LOCK[] = {0x56, 0x57, 0x53, 0x48, 0x83, 0xEC, 0x50, 0x83, 0x79, 0x10, 0x00, 0x48, 0x89, 0xCE, 0x78, 0x57, 0x48, 0x8D, 0x3D, X, X, X, X,
    0x48, 0x89, 0xF9, 0xE8, X, X, X, X, 0x48, 0x8B, 0x06, 0x48, 0x8D, 0x54, 0x24, 0x30, 0x48, 0x8D, 0x5C, 0x24, 0x40, 0xC5, 0xF8, 0x10, 0x00,
    0xC5, 0xFA, 0x10, 0x50, 0x10, 0x8B, 0x48, 0x20, 0x4C, 0x8B, 0x48, 0x18};
// The value the game keeps for an outfit: (3 numbers out, model, outfit's hash) -> them, the first 0 when the model has not got it.
constexpr int OUTFIT[] = {0x56, 0x48, 0x83, 0xEC, 0x20, 0x48, 0x89, 0xCE, 0x48, 0xB8, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x03, 0xFF, 0x44, 0x89, 0x01,
    0x48, 0x89, 0x41};
using OutfitFn = MS void* (*)(uint32_t* out, uint64_t model, uint32_t outfit);
OutfitFn g_outfit = nullptr; bool g_outfit_looked = false;
// The loop over the junctions: 0x80 of 0xC70 bytes, the first 0x30 after lea rdi,[the table].
constexpr int JUNCTIONS[] = {0x56, 0x57, 0x48, 0x83, 0xEC, 0x28, 0xBE, 0x30, 0x00, 0x00, 0x00, 0x48, 0x8D, 0x3D, X, X, X, X, 0x66, 0x66, 0x66, 0x66, 0x66,
    0x2E, 0x0F, 0x1F, 0x84, 0x00, 0x00, 0x00, 0x00, 0x00, 0x48, 0x8D, 0x0C, 0x37, 0xE8, X, X, X, X, 0x48, 0x81, 0xC6, 0x70, 0x0C, 0x00, 0x00,
    0x48, 0x81, 0xFE, 0x30, 0x38, 0x06, 0x00};
// Where a junction is in its cycle: (its length, its offset) -> (the clock + offset) % length, all in ms. It calls the clock's reader.
constexpr int CYCLE[] = {0x56, 0x57, 0x48, 0x83, 0xEC, 0x28, 0x89, 0xD6, 0x89, 0xCF, 0xE8, X, X, X, X, 0x01, 0xF0, 0x31, 0xD2, 0xF7, 0xF7,
    0x89, 0xD0, 0x48, 0x83, 0xC4, 0x28, 0x5F, 0x5E, 0xC3};
// The game moves a junction's offset on by some ms, which tells the two places it keeps them in.
constexpr int OFFSET[] = {0x89, 0xD0, 0x03, 0x81, 0xE8, 0x0B, 0x00, 0x00, 0x44, 0x8B, 0x81, 0xE4, 0x0B, 0x00, 0x00, 0x99, 0x41, 0xF7, 0xF8};
// Where the game asks whether to skip a phase: has the junction one it may skip, and has that one just begun?
constexpr int SKIP[] = {0x8B, 0x86, 0xF0, 0x0B, 0x00, 0x00, 0x83, 0xF8, 0xFF, 0x74, X, 0x8B, 0x8E, 0xEC, 0x0B, 0x00, 0x00, 0x39, 0xCF};
constexpr size_t JUNCTION = 0xC70, JUNCTION_ID = 0xBE0, LENGTH = 0xBE4, MOVED_BY = 0xBE8, MAY_SKIP = 0xBF0, PLACE = 0xC00, IN_USE = 0xC64;
constexpr int MOST_JUNCTIONS = 0x80;
uint8_t* g_junctions = nullptr; const uint8_t* g_clock = nullptr; bool g_lights_looked = false;
template <size_t N> int places(const int (&want)[N], const uint8_t** first) { return places(want, N, first); }

bool put_code(uint8_t* to, const uint8_t* bytes, size_t n);
// Where the game makes its list of what scripts own: it looks up how long that is to be (400) by the list's name, the four bytes after 41 B8.
constexpr int OWNED_MADE[] = {0x56, 0x57, 0x48, 0x83, 0xEC, 0x28, 0x48, 0x8B, 0x05, X, X, X, X, 0x41, 0xB8, 0xCB, 0x29, 0x71, 0xEF, 0x41, 0xB9, 0x01, 0x00, 0x00, 0x00,
    0x48, 0x8B, 0x48, 0x08, 0x8B, 0x50, 0x10, 0xE8, X, X, X, X, 0x31, 0xC9, 0xB2, 0x05, 0x89, 0xC6, 0xE8};

bool ready()
{
    if (!g_looked && g_base) {
        g_looked = true; const uint8_t *pool = nullptr, *handle = nullptr, *lock = nullptr;
        if (places(POOL, &pool) != 1 || places(HANDLE, &handle) != 1 || places(LOCK, &lock) < 1 || lock[0x62] != 0xE9) return false;
        g_game.pool = reinterpret_cast<const Pool* const*>(target(pool + 9));
        const uint8_t* people = nullptr;
        if (places(PEOPLE, &people) == 1) g_game.people = reinterpret_cast<const Pool* const*>(target(people + 9));
        g_game.lock_at = const_cast<uint8_t*>(target(lock + 0x13));
        g_game.lock = reinterpret_cast<LockFn>(target(lock + 0x1B)); g_game.unlock = reinterpret_cast<LockFn>(target(lock + 0x63));
        g_game.handle = reinterpret_cast<HandleFn>(handle);
    }
    return g_game.handle != nullptr;
}

// (kind: what a thing says it is, 2 a vehicle, 3 a person)
int walk(const Pool& pool, uint8_t kind, HandleFn handle, const float* near_to, float radius, uint64_t (*out)[2], int most)
{
    int n = 0;
    for (uint32_t i = 0; i < pool.capacity && n < most; ++i) {
        if (~pool.flags[i] & pool.in_use) continue;
        const uint8_t* v = pool.first + size_t(i) * pool.stride;
        if (v[0x30] != kind || !at<uint64_t>(v, 0x20)) continue;   // (not one yet: still being made)
        const float x = at<float>(v, 0x70) + 32.0f * at<int16_t>(v, 0x7C) - near_to[0];
        const float y = at<float>(v, 0x74) + 32.0f * at<int16_t>(v, 0x7E) - near_to[1];
        const float z = at<float>(v, 0x78) - near_to[2];
        if (!(x * x + y * y + z * z <= radius * radius)) continue;
        alignas(16) uint64_t id[2] = {};
        handle(v, id, 2);
        if (id[0] | id[1]) { out[n][0] = id[0]; out[n][1] = id[1]; ++n; }
    }
    return n;
}

int locked_walk(const Pool* const* list, uint8_t kind, const float* near_to, float radius, uint64_t (*out)[2], int most)
{
    const Pool* pool = *list; if (!pool || !pool->first || !pool->flags) return 0;
    g_game.lock(g_game.lock_at);
    int n = 0;
    ltl::always([&] { n = walk(*pool, kind, g_game.handle, near_to, radius, out, most); }, [&] { g_game.unlock(g_game.lock_at); });   // (given back after a fault too, or the game's scripts would wait for ever)
    return n;
}

} // namespace

// The list gets places for 2000 (mov eax,2000 where the length is looked up): with 400 no more than about 380 people of ours can be there.
// The lengths of three more stand in the game's own table of lengths, by the hash of the list's name: they are written there before the
// game makes the lists: what a full car is made of (200), what each car of a script has (550), what each thing of a script has (500).
// (Not those of a person's parts: they all share one amount of memory, and each made longer fills the next.)
struct Length { uint32_t name, places; };
constexpr Length LONGER[] = {{0x0FD310BF, 400}, {0x37E62F4D, 1100}, {0x3EEA2DA9, 2000}};

// table: the game's place for it. True once it is there and was written to.
bool longer(const uint8_t* const* table)
{
    const uint8_t* it = *table; if (!it) return false;
    const auto* const* buckets = at<const uint8_t* const*>(it, 8); const uint32_t n = at<uint32_t>(it, 0x10);
    if (!buckets || !n) return false;
    int found = 0;
    for (const Length& want : LONGER) {
        const uint8_t* entry = buckets[want.name % n];
        for (int most = 1000; entry && most > 0 && at<uint32_t>(entry, 0) != want.name; --most) entry = at<const uint8_t*>(entry, 8);
        if (!entry || at<uint32_t>(entry, 0) != want.name) continue;
        const uint32_t is = at<uint32_t>(entry, 4); ++found;
        if (is < want.places) memcpy(const_cast<uint8_t*>(entry) + 4, &want.places, 4);
    }
    return found == int(sizeof LONGER / sizeof *LONGER);   // (the game may still be filling its table)
}

// The table may come long after the add-on: a build that makes its shaders in a window of its own before play holds the game back for minutes
// (Golden Hour, Nerr and skodar's, 26 Dec 2026: ten seconds were over by then, and 190 to 237 of 640 cars found no place). So it is looked
// for each millisecond until it is there, and from then on for ten seconds more, while the game fills it.
void longer_when_there(const uint8_t* const* table)
{
    for (volatile int filling = 0; filling < 10000;) {   // (volatile: kept when a guarded read faults)
        GUARDED { if (longer(table)) return; if (*table) filling = filling + 1; }
        ON_FAULT { return; }
#if defined(_WIN32)
        Sleep(1);
#else
        usleep(1000);
#endif
    }
}

void longer_list()
{
    const uint8_t* made = nullptr; const uint8_t length[] = {0xB8, 0xD0, 0x07, 0x00, 0x00};
    if (places(OWNED_MADE, &made) != 1) return;
    std::thread(longer_when_there, reinterpret_cast<const uint8_t* const*>(target(made + 9))).detach();
    put_code(const_cast<uint8_t*>(made) + 32, length, sizeof length);
}

bool g_early = false;   // (the game had not made its list of what scripts own yet when the add-on came: then it could still be made longer)
uintptr_t g_told = 0;   // (the game it was so for)
extern "C" void ltl_game_at(uint64_t base)
{
    constexpr uint32_t OWNED = 0x07BC4FD8;
    g_base = uintptr_t(base); const auto* p = reinterpret_cast<const uint8_t*>(base);
    if (g_early && g_told == g_base) return;   // (told a second time: the lists are longer already)
    g_early = false;
    GUARDED { g_early = p && at<uint32_t>(p + at<uint32_t>(p, 0x3C), 80) > OWNED + 8 && !at<uint64_t>(p, OWNED); }
    ON_FAULT { return; }   // (a program that isn't the game, with pages nobody may read)
    if (g_early) { g_told = g_base; longer_list(); }
}

namespace {
int32_t find(bool people, const float* near_to, float radius, uint64_t (*out)[2], int32_t most)
{
    if (!ready() || (people && !g_game.people)) return -1;
    return locked_walk(people ? g_game.people : g_game.pool, people ? 3 : 2, near_to, radius, out, most);
}

// A thing's own number of chance, 0 to 7FFF, drawn as it is made: much of what a person does while they stand begins from it.
constexpr size_t OWN_NUMBER = 0xF8;

int number(const Pool& pool, uint8_t kind, HandleFn handle, const uint64_t (*ids)[2], const uint16_t* numbers, int n)
{
    int done = 0;
    for (uint32_t i = 0; i < pool.capacity && done < n; ++i) {
        if (~pool.flags[i] & pool.in_use) continue;
        uint8_t* v = const_cast<uint8_t*>(pool.first) + size_t(i) * pool.stride;
        if (v[0x30] != kind || !at<uint64_t>(v, 0x20) || at<uint16_t>(v, OWN_NUMBER) > 0x7FFF) continue;
        alignas(16) uint64_t id[2] = {};
        handle(v, id, 2);
        for (int k = 0; k < n; ++k) {
            if (ids[k][0] != id[0] || ids[k][1] != id[1] || !(id[0] | id[1])) continue;
            const uint16_t own = numbers[k] & 0x7FFF; memcpy(v + OWN_NUMBER, &own, sizeof own); ++done;
            break;
        }
    }
    return done;
}

int32_t own_numbers(bool people, const uint64_t (*ids)[2], const uint16_t* numbers, int32_t n)
{
    if (!ready() || (people && !g_game.people)) return -1;
    const Pool* pool = *(people ? g_game.people : g_game.pool); if (!pool || !pool->first || !pool->flags) return 0;
    const uint8_t kind = people ? 3 : 2; int done = 0;
    g_game.lock(g_game.lock_at);
    ltl::always([&] { done = number(*pool, kind, g_game.handle, ids, numbers, n); }, [&] { g_game.unlock(g_game.lock_at); });
    return done;
}
} // namespace

// Vehicles or people given the numbers of chance that are asked for instead of the ones they drew: how many were found, -1 when
// this game's list is not known.
extern "C" int32_t ltl_own_numbers(int32_t people, const uint64_t (*ids)[2], const uint16_t* numbers, int32_t n)
{
    GUARDED { return own_numbers(people != 0, ids, numbers, n); }
    ON_FAULT { return -1; }
}

namespace {
// The game's list of loose things (carts, bins, boxes, ...), where it goes through all of them for those of one origin. Origin: bits 1 to 5 at ORIGIN.
constexpr int THINGS[] = {0x48, 0x8B, 0x3D, X, X, X, X, 0x8B, 0x5F, 0x0C, 0x85, 0xDB, 0x74, 0x2B, 0x48, 0x8B, 0x47, 0x28, 0x8B, 0x4F, 0x30, 0x45, 0x31, 0xF6};
constexpr size_t ORIGIN = 0xB4;
struct Thing { uint64_t id[2]; uint32_t origin; float at[3]; };

int things(const Pool& pool, HandleFn handle, const float* near_to, float radius, Thing* out, int most)
{
    int n = 0;
    for (uint32_t i = 0; i < pool.capacity && n < most; ++i) {
        if (~pool.flags[i] & pool.in_use) continue;
        const uint8_t* v = pool.first + size_t(i) * pool.stride;
        if (!at<uint64_t>(v, 0x20)) continue;
        const float p[3] = {at<float>(v, 0x70) + 32.0f * at<int16_t>(v, 0x7C), at<float>(v, 0x74) + 32.0f * at<int16_t>(v, 0x7E), at<float>(v, 0x78)};
        float off = 0; for (int k = 0; k < 3; ++k) off += (p[k] - near_to[k]) * (p[k] - near_to[k]);
        if (!(off <= radius * radius)) continue;
        alignas(16) uint64_t id[2] = {};
        handle(v, id, 2);
        out[n++] = {{id[0], id[1]}, (at<uint32_t>(v, ORIGIN) >> 1) & 0x1F, {p[0], p[1], p[2]}};
    }
    return n;
}

int32_t locked_things(const float* near_to, float radius, Thing* out, int32_t most)
{
    static bool looked = false; static const Pool* const* list = nullptr;
    if (!ready()) return -1;
    if (!looked) { looked = true; const uint8_t* p = nullptr; if (places(THINGS, &p) == 1) list = reinterpret_cast<const Pool* const*>(target(p + 3)); }
    if (!list) return -1;
    const Pool* pool = *list; if (!pool || !pool->first || !pool->flags) return 0;
    int n = 0;
    g_game.lock(g_game.lock_at);
    ltl::always([&] { n = things(*pool, g_game.handle, near_to, radius, out, most); }, [&] { g_game.unlock(g_game.lock_at); });
    return n;
}
} // namespace

// The loose things near a place: how many, -1 when this game's list is not known. Only for our own tests, to lay two runs side by side.
extern "C" int32_t ltl_things(const float* near_to, float radius, Thing* out, int32_t most)
{
    GUARDED { return locked_things(near_to, radius, out, most); }
    ON_FAULT { return -1; }
}
// (for the tests)
extern "C" int32_t ltl_things_in(const Pool* pool, HandleFn handle, const float* near_to, float radius, Thing* out, int32_t most)
{
    return things(*pool, handle, near_to, radius, out, most);
}

namespace {
// What a thing is in the game's books: 7 "made by a script", 6 its like that is not counted against the limit of a hundred, 5 one of
// the game's own that may go. The game's own function changes it and keeps its counts right: every vehicle's table of functions has it.
constexpr size_t BOOKS = 0xE8, SET_KIND = 0x310; constexpr int KIND_AT = 18; constexpr uintptr_t VEHICLE_SET_KIND = 0xCB6F80;
using SetKindFn = MS void (*)(uint8_t* thing, int32_t kind);
int kind_of(const uint8_t* v) { return int(at<uint32_t>(v, BOOKS) >> KIND_AT & 15); }

int find_places(const Pool& pool, uint8_t kind, HandleFn handle, const uint64_t (*ids)[2], int n, uint8_t** out)
{
    int found = 0;
    for (uint32_t i = 0; i < pool.capacity && found < n; ++i) {
        if (~pool.flags[i] & pool.in_use) continue;
        uint8_t* v = const_cast<uint8_t*>(pool.first) + size_t(i) * pool.stride;
        if (v[0x30] != kind || !at<uint64_t>(v, 0x20)) continue;
        alignas(16) uint64_t id[2] = {};
        handle(v, id, 2);
        for (int k = 0; k < n; ++k) if ((id[0] | id[1]) && ids[k][0] == id[0] && ids[k][1] == id[1]) { out[found++] = v; break; }
    }
    return found;
}

// Where those vehicles (or people) are: how many were found; -1 when this game's list is not known.
constexpr int MOST_FOUND = 1024;
int32_t places_of(const uint64_t (*ids)[2], int32_t n, uint8_t** out, bool people = false)
{
    if (!ready() || n < 0 || n > MOST_FOUND || (people && !g_game.people)) return -1;
    const Pool* pool = *(people ? g_game.people : g_game.pool); const uint8_t kind = people ? 3 : 2; if (!pool || !pool->first || !pool->flags) return 0;
    int found = 0;
    g_game.lock(g_game.lock_at);
    ltl::always([&] { found = find_places(*pool, kind, g_game.handle, ids, n, out); }, [&] { g_game.unlock(g_game.lock_at); });
    return found;
}

int32_t vehicles_kind(const uint64_t (*ids)[2], int32_t n, int32_t kind)
{
    static uint8_t* places[MOST_FOUND];   // (the game's script thread alone comes here)
    const int found = places_of(ids, n, places); int done = 0;
    if (found < 0) return -1;
    for (int i = 0; i < found; ++i) {
        uint8_t* v = places[i]; const uint8_t* set = at<const uint8_t*>(at<const uint8_t*>(v, 0), SET_KIND);
        if (uintptr_t(set) != g_base + VEHICLE_SET_KIND) return -1;   // (another game: nothing is called)
        if (kind_of(v) != kind) reinterpret_cast<SetKindFn>(set)(v, kind);
        done += kind_of(v) == kind;
    }
    return done;
}
} // namespace

namespace {
// What a vehicle was ordered as, and what it is now: 6 full, 9 simple. They differ while the game makes one into the other.
constexpr size_t ORDERED_AS = 0xC2, IS_NOW = 0xC0;

int32_t vehicle_made(const uint64_t (*id)[2], int32_t* out)
{
    uint8_t* place = nullptr;
    if (places_of(id, 1, &place) != 1) return 0;
    if (uintptr_t(at<const uint8_t*>(at<const uint8_t*>(place, 0), SET_KIND)) != g_base + VEHICLE_SET_KIND) return 0;   // (another game)
    out[0] = at<uint16_t>(place, ORDERED_AS); out[1] = at<uint16_t>(place, IS_NOW);
    return 1;
}
} // namespace

// How one vehicle looks: the game keeps a record of it per vehicle, by the vehicle's number.
namespace {
constexpr uintptr_t LOOK_OF = 0x4A90C0;   // (number) -> the record: +0 the look's hash, +4 its number, +8 eight parts' hashes, one each 8 bytes, +48h a preset's hash
int32_t vehicle_look(const uint64_t (*id)[2], uint32_t* out)
{
    uint8_t* place = nullptr;
    if (places_of(id, 1, &place) != 1) return 0;
    if (uintptr_t(at<const uint8_t*>(at<const uint8_t*>(place, 0), SET_KIND)) != g_base + VEHICLE_SET_KIND) return 0;   // (another game)
    using LookFn = MS const uint8_t* (*)(uint32_t);
    const auto* look = reinterpret_cast<LookFn>(g_base + LOOK_OF)(at<uint32_t>(place, 0x9C)); if (!look) return 0;
    const uint32_t preset = at<uint32_t>(look, 0x48);
    out[0] = preset ? preset : at<uint32_t>(look, 0); out[1] = at<uint32_t>(look, 4); out[2] = preset != 0;
    for (int i = 0; i < 8; ++i) out[3 + i] = at<uint32_t>(look, 8 + 8 * size_t(i));
    return out[0] != 0;
}
} // namespace

// out: the hash, its number, whether it is a preset's, and eight parts' (11 numbers). 1: known, 0: not.
extern "C" int32_t ltl_vehicle_look(const uint64_t (*id)[2], uint32_t* out)
{
    GUARDED { return vehicle_look(id, out); }
    ON_FAULT { return 0; }
}

// The two numbers of one vehicle (see above). 1: known, 0: not.
extern "C" int32_t ltl_vehicle_made(const uint64_t (*id)[2], int32_t* out)
{
    GUARDED { return vehicle_made(id, out); }
    ON_FAULT { return 0; }
}

// Vehicles made into another kind (see above): how many are of it now; -1 when this game's way to it is not known.
extern "C" int32_t ltl_vehicles_kind(const uint64_t (*ids)[2], int32_t n, int32_t kind)
{
    GUARDED { return vehicles_kind(ids, n, kind); }
    ON_FAULT { return -1; }
}

namespace {
// The game marks each thing that stands still, and a lamp draws the shadow of one with that mark anew only now and then. A vehicle gets it
// once its physics have not moved it for a second, and they know nothing of one that is put in place in each frame. So the moment it moved
// last is set here, in the part of a vehicle that keeps it, and the game takes the mark away and gives it back by itself.
// That part of a vehicle, from the number at [vehicle+9Ch]: the only one of its like with add ecx,16h.
constexpr int KEEPER[] = {0x89, 0xC8, 0x25, 0x00, 0x00, 0x3E, 0x00, 0x3D, 0x00, 0x00, 0x04, 0x00, 0x75, X, 0x81, 0xE1, 0xFF, 0xFF, 0x01, 0x00,
    0x0F, 0xAF, 0x0D, X, X, X, X, 0x48, 0x8B, 0x05, X, X, X, X, 0x83, 0xC1, 0x16, 0x0F, 0xB7, 0x04, 0x48};
// A vehicle that moves: mov eax,[the clock]; xor ecx,ecx; mov rdx,rax; mov [part+C8h],rax; mov r8b,[part+D5h].
constexpr int MOVED[] = {0x8B, 0x05, X, X, X, X, 0x31, 0xC9, 0x48, 0x89, 0xC2, 0x48, 0x89, 0x86, 0xC8, 0x00, 0x00, 0x00, 0x44, 0x8A, 0x86, 0xD5, 0x00, 0x00, 0x00};
constexpr size_t PART_ID = 0x9C, PART_OF = 8, MOVED_LAST = 0xC8, MARKS = 0xB4; constexpr uint32_t STANDS = 0x80000000u;
using PartFn = MS uint8_t* (*)(uint32_t id);
PartFn g_part = nullptr; const uint8_t* g_moved_clock = nullptr; bool g_moving_looked = false;

bool moving_ready()
{
    if (!g_moving_looked && g_base) {
        g_moving_looked = true; const uint8_t *part = nullptr, *moved = nullptr;
        if (places(KEEPER, &part) != 1 || places(MOVED, &moved) != 1) return false;
        g_moved_clock = target(moved + 2); g_part = reinterpret_cast<PartFn>(part);
    }
    return g_part != nullptr;
}

int32_t vehicles_move(const uint64_t (*ids)[2], int32_t n, int32_t* marked)
{
    static uint8_t* places[MOST_FOUND];
    if (!moving_ready()) return -1;
    const int found = places_of(ids, n, places); int done = 0;
    for (int i = 0; i < found; ++i) {
        uint8_t* part = g_part(at<uint32_t>(places[i], PART_ID));
        if (!part || (at<uintptr_t>(part, PART_OF) & ~uintptr_t(15)) != uintptr_t(places[i])) continue;
        *marked += (at<uint32_t>(places[i], MARKS) & STANDS) != 0;
        const uint64_t now = at<uint32_t>(g_moved_clock, 0);
        memcpy(part + MOVED_LAST, &now, sizeof now);
        ++done;
    }
    return found < 0 ? -1 : done;
}
} // namespace

// Vehicles that move now, told again before a second is over: how many were told; -1 when this game's way to it is not known.
// marked: how many of them the game still took for standing.
extern "C" int32_t ltl_vehicles_move(const uint64_t (*ids)[2], int32_t n, int32_t* marked)
{
    *marked = 0;
    GUARDED { return vehicles_move(ids, n, marked); }
    ON_FAULT { g_part = nullptr; return -1; }
}

// Parts of a vehicle a call of the game uses without looking whether they are there: they are looked for here first.
namespace {
// As KEEPER, with add ecx,0Ch: what is known of its roof.
constexpr int ROOF_PART[] = {0x89, 0xC8, 0x25, 0x00, 0x00, 0x3E, 0x00, 0x3D, 0x00, 0x00, 0x04, 0x00, 0x75, X, 0x81, 0xE1, 0xFF, 0xFF, 0x01, 0x00,
    0x0F, 0xAF, 0x0D, X, X, X, X, 0x48, 0x8B, 0x05, X, X, X, X, 0x83, 0xC1, 0x0C, 0x0F, 0xB7, 0x04, 0x48};
constexpr size_t DIRT = 0xA4;   // (in the part KEEPER gives: what GET_VEHICLE_DIRT_LEVEL answers)
PartFn g_roof_part = nullptr; bool g_roof_looked = false;

const uint8_t* part_of(PartFn part, const uint64_t (*id)[2])
{
    uint8_t* place = nullptr;
    if (!part || places_of(id, 1, &place) != 1) return nullptr;
    const uint8_t* it = part(at<uint32_t>(place, PART_ID));
    return it && (at<uintptr_t>(it, PART_OF) & ~uintptr_t(15)) == uintptr_t(place) ? it : nullptr;
}

float vehicle_dirt(const uint64_t (*id)[2])
{
    const uint8_t* part = moving_ready() ? part_of(g_part, id) : nullptr;
    return part ? at<float>(part, DIRT) : -1.0f;
}

int32_t vehicle_has_roof(const uint64_t (*id)[2])
{
    if (!g_roof_looked && g_base) {
        g_roof_looked = true; const uint8_t* part = nullptr;
        if (places(ROOF_PART, &part) == 1) g_roof_part = reinterpret_cast<PartFn>(part);
    }
    uint8_t* place = nullptr;
    return g_roof_part && places_of(id, 1, &place) == 1 && g_roof_part(at<uint32_t>(place, PART_ID)) != nullptr;
}

// The call that gives a person another height (3E95DF0) fetches the part that keeps it and writes there without looking. Somebody who has
// just come may not have it yet, and the game closed (LarpSandwich 0.2.0, 27 Dec 2026). Three functions have the bytes of the one that
// fetches it, so it is found by this call: cmp esi,300 ... mov ecx,[rdi+9Ch]; vmovaps xmm6,xmm0; call (their number -> that part).
constexpr int HEIGHT_SET[] = {0x81, 0xFE, 0x2C, 0x01, 0x00, 0x00, 0x0F, 0x93, 0xC1, 0x08, 0xC1, 0x75, 0x42, 0x48, 0x8B, 0x47, 0x20, 0x89, 0xF1, 0x8A, 0x90, 0x94, 0x02, 0x00, 0x00,
    0x80, 0xE2, 0x04, 0xC0, 0xEA, 0x02, 0xE8, X, X, X, X, 0xC5, 0xF8, 0x2E, 0x05, X, X, X, X, 0x75, 0x02, 0x7B, 0x1F, 0x8B, 0x8F, 0x9C, 0x00, 0x00, 0x00, 0xC5, 0xF8, 0x28, 0xF0, 0xE8};
PartFn g_height_part = nullptr; bool g_height_looked = false;

int32_t person_has_height(const uint64_t (*id)[2])
{
    if (!g_height_looked && g_base) {
        g_height_looked = true; const uint8_t* set = nullptr;
        if (places(HEIGHT_SET, &set) == 1) g_height_part = reinterpret_cast<PartFn>(target(set + sizeof HEIGHT_SET / sizeof *HEIGHT_SET));
    }
    uint8_t* place = nullptr; const int32_t found = g_height_part ? places_of(id, 1, &place, true) : -1;
    return found != 1 ? found : g_height_part(at<uint32_t>(place, PART_ID)) != nullptr;
}
} // namespace

namespace {
// A vehicle put in place in one go. The game's call for a place alone takes 9 to 15 us (it asks after its seats and which room it is in), and then
// the one for its angles puts the whole matrix there again, with the vehicle's own function for that. So that function gets it with the new place.
constexpr size_t MATRIX = 0x40;
using MatrixFn = MS void (*)(uint8_t* thing, const float* matrix, int32_t physics, int32_t world, int32_t warp);
// Where the call for the angles does that, with (matrix, 1, 1, a flag that scripts leave 0): which of the functions in the thing's table it is, at the end.
constexpr int ANGLES_SET[] = {0xC4, 0xE3, 0x79, 0x0C, 0x42, 0x20, 0x08, 0xC5, 0xF8, 0x29, 0x42, 0x20, 0x48, 0x8B, 0x06, 0x88, 0x5C, 0x24, 0x20, 0xC5, 0xF8, 0x77, 0xFF, 0x90, X, X, 0x00, 0x00};
uint32_t g_set_matrix = 0; bool g_matrix_looked = false;

// The matrix as the game keeps it: three axes, and the place as metres within a square of 32 m with that square's number. pose: x, y, z; pitch, roll, yaw.
// (the fourth number of each axis is the game's own and stays)
void matrix_of(const float* pose, float* m)
{
    const float sx = sinf(pose[3]), cx = cosf(pose[3]), sy = sinf(pose[4]), cy = cosf(pose[4]), sz = sinf(pose[5]), cz = cosf(pose[5]);
    m[0] = cz * cy - sz * sx * sy; m[1] = sz * cy + cz * sx * sy; m[2] = -cx * sy;
    m[4] = -cx * sz; m[5] = cx * cz; m[6] = sx;
    m[8] = cz * sy + sz * sx * cy; m[9] = sz * sy - cz * sx * cy; m[10] = cx * cy;
    const int16_t square[2] = {int16_t(pose[0] / 32.0f), int16_t(pose[1] / 32.0f)};
    m[12] = pose[0] - 32.0f * square[0]; m[13] = pose[1] - 32.0f * square[1]; m[14] = pose[2];
    memcpy(&m[15], square, sizeof square);
}

// How far a matrix is from another: the axes as they are, the place in metres.
bool alike(const float* a, const float* b)
{
    for (int i = 0; i < 11; ++i) if (i % 4 != 3 && !(fabsf(a[i] - b[i]) < 0.003f)) return false;
    int16_t p[2], q[2]; memcpy(p, &a[15], sizeof p); memcpy(q, &b[15], sizeof q);
    return fabsf(a[12] - b[12] + 32.0f * (p[0] - q[0])) < 0.05f && fabsf(a[13] - b[13] + 32.0f * (p[1] - q[1])) < 0.05f && fabsf(a[14] - b[14]) < 0.05f;
}

// Is this still the vehicle, or the person, with that handle? Its place is asked for once and kept: to look for it takes longer than to put it there.
bool still(bool person, const uint8_t* v, const uint64_t (*id)[2])
{
    const Pool* pool = *(person ? g_game.people : g_game.pool); if (!v || !pool || !pool->first || !pool->flags || !pool->stride || v < pool->first) return false;
    const size_t off = size_t(v - pool->first), i = off / pool->stride;
    // (one that was deleted keeps its bytes for a while: the list says that its place is free)
    if (i >= pool->capacity || off % pool->stride || (~pool->flags[i] & pool->in_use)) return false;
    if (v[0x30] != (person ? 3 : 2) || !at<uint64_t>(v, 0x20)) return false;
    alignas(16) uint64_t now[2] = {}; g_game.handle(v, now, 2);
    return now[0] == (*id)[0] && now[1] == (*id)[1];
}

int32_t thing_place(bool person, const uint64_t (*id)[2], const float* pose, uint8_t** kept, int32_t check)
{
    if (!g_matrix_looked && g_base) {
        g_matrix_looked = true; const uint8_t* fn = nullptr;
        if (places(ANGLES_SET, &fn) == 1) g_set_matrix = at<uint32_t>(fn, 24);
    }
    if (!g_set_matrix || !ready() || (person && !g_game.people)) return -1;
    if (!still(person, *kept, id) && places_of(id, 1, kept, person) != 1) { *kept = nullptr; return 0; }
    uint8_t* v = *kept;
    alignas(32) float m[16]; memcpy(m, v + MATRIX, sizeof m);
    alignas(32) float was[16]; memcpy(was, m, sizeof was);
    if (check == 2) {
        int16_t square[2]; memcpy(square, &m[15], sizeof square);
        for (int i = 0; i < 2; ++i) {
            const float to = m[12 + i] + 32.0f * square[i] + pose[i];
            square[i] = int16_t(to / 32.0f); m[12 + i] = to - 32.0f * square[i];
        }
        memcpy(&m[15], square, sizeof square);
    } else matrix_of(pose, m);
    if (check == 1) return alike(m, was);
    at<MatrixFn>(at<const uint8_t*>(v, 0), g_set_matrix)(v, m, 1, 1, 0);
    return 1;
}
}

// A vehicle (or a person) put at a place, in one go: 1 done, 0 it is not there, -1 this game's way to it is not known. kept: where it is, to be given again.
// check: nothing is put anywhere; 1 if it is at that place now, and so the matrix written here is the one the game means.
// 2: it is moved by pose's x and y, and stays as it is otherwise.
extern "C" int32_t ltl_thing_place(int32_t person, const uint64_t (*id)[2], const float* pose, uint8_t** kept, int32_t check)
{
    GUARDED { return thing_place(person != 0, id, pose, kept, check); }
    ON_FAULT { g_set_matrix = 0; return -1; }
}

namespace {
// How far the game draws: 1 is its own way, a build's settings and the camera's zoom change it. Where the final number is written, once a frame.
constexpr int DRAWN[] = {0xC5, 0x7A, 0x11, 0x15, X, X, X, X, 0xC5, 0x7A, 0x11, 0x3D};
// The build's setting that goes into it: divided by, as the number is shown to have changed.
constexpr int DRAWN_SET[] = {0xC5, 0xAA, 0x5E, 0x2D, X, X, X, X, 0xC5, 0xFA, 0x11, 0x2D};
// The list of buildings, as one is taken from it: how many are taken at +10h, how many there is room for at +0Ch. (Full, the game ends itself.)
constexpr int BUILDINGS[] = {0x0F, 0x85, 0x89, 0x00, 0x00, 0x00, 0x48, 0x8B, 0x0D, X, X, X, X, 0x49, 0xB8};
}

// How much of the world the game draws: how far, the build's setting for that, the buildings that are there and the room for them. -1: not known.
static void draws(float* out)
{
    static const uint8_t *drawn = nullptr, *set = nullptr, *list = nullptr; static bool looked = false;
    if (!looked && g_base) {
        looked = true; const uint8_t* p = nullptr;
        if (places(DRAWN, &p) == 1) drawn = target(p + 4);
        if (places(DRAWN_SET, &p) == 1) set = target(p + 4);
        if (places(BUILDINGS, &p) == 1) list = target(p + 9);
    }
    const uint8_t* buildings = list ? at<const uint8_t*>(list, 0) : nullptr;
    out[0] = drawn ? at<float>(drawn, 0) : -1.0f; out[1] = set ? at<float>(set, 0) : -1.0f;
    out[2] = buildings ? float(at<int32_t>(buildings, 0x10)) : -1.0f; out[3] = buildings ? float(at<int32_t>(buildings, 0x0C)) : -1.0f;
}

extern "C" void ltl_draws(float* out)
{
    GUARDED { draws(out); }
    ON_FAULT { out[0] = out[1] = out[2] = out[3] = -1.0f; }
}

// How dirty a vehicle is, 0 to 1; -1: not known.
extern "C" float ltl_vehicle_dirt(const uint64_t (*id)[2])
{
    GUARDED { return vehicle_dirt(id); }
    ON_FAULT { return -1.0f; }
}

// 1: a vehicle has the part its roof is moved by; 0: it has none, or this game's way to it is not known.
extern "C" int32_t ltl_vehicle_has_roof(const uint64_t (*id)[2])
{
    GUARDED { return vehicle_has_roof(id); }
    ON_FAULT { return 0; }
}

// 1: a person can be given another height; 0: not yet, they are not wholly there; -1: this game's way to it is not known.
extern "C" int32_t ltl_person_has_height(const uint64_t (*id)[2])
{
    GUARDED { return person_has_height(id); }
    ON_FAULT { return 0; }
}

// The handles of the vehicles, or of the people (the player too), within `radius` of a place, no more than `most`;
// -1 when this game's list is not known.
extern "C" int32_t ltl_things_near(int32_t people, const float* near_to, float radius, uint64_t (*out)[2], int32_t most)
{
    // (a fault here ends the flight with a word on why, not the game)
    GUARDED { return find(people != 0, near_to, radius, out, most); }
    ON_FAULT { (people ? g_game.people : g_game.pool) = nullptr; if (!people) g_game.handle = nullptr; return -1; }
}

// The game's value for an outfit of a model, for third-party/vise/src/ped_spawn.cpp; 0 when it has none or this game's way to it is not known.
extern "C" int32_t ltl_outfit(uint64_t model, uint32_t outfit, uint32_t* out)
{
    if (!g_outfit_looked && g_base) {
        g_outfit_looked = true; const uint8_t* at = nullptr;
        if (places(OUTFIT, &at) == 1) g_outfit = reinterpret_cast<OutfitFn>(at);
    }
    if (!g_outfit) return 0;
    GUARDED { g_outfit(out, model, outfit); }
    ON_FAULT { g_outfit = nullptr; return 0; }
    return out[0] != 0;
}

namespace {
bool lights_ready()
{
    if (!g_lights_looked && g_base) {
        g_lights_looked = true; const uint8_t *loop = nullptr, *cycle = nullptr, *offset = nullptr, *skip = nullptr;
        if (places(JUNCTIONS, &loop) != 1 || places(CYCLE, &cycle) != 1 || places(OFFSET, &offset) != 1 || places(SKIP, &skip) != 1) return false;
        const uint8_t* clock = target(cycle + 11);   // (mov eax,[the clock]; ret)
        if (clock[0] != 0x8B || clock[1] != 0x05 || clock[6] != 0xC3) return false;
        g_clock = target(clock + 2); g_junctions = const_cast<uint8_t*>(target(loop + 14)) + 0x30;
    }
    return g_junctions != nullptr;
}

// A junction's name in a recording: where it is, in whole metres. (Its number is not its own: 28 junctions had 8 between them.)
uint32_t place_of(const uint8_t* j)
{
    const auto whole = [&](size_t at_) { return uint32_t(int32_t(std::floor(at<float>(j, at_))) + 0x8000) & 0xFFFFu; };
    return whole(PLACE) << 16 | whole(PLACE + 4);
}

int32_t lights(float seconds, const uint32_t (*known)[2], int32_t n_known)
{
    if (!lights_ready()) return -1;
    const uint32_t clock = at<uint32_t>(g_clock, 0), ms = uint32_t(seconds * 1000.0f); int32_t n = 0;
    for (int i = 0; i < MOST_JUNCTIONS; ++i) {
        uint8_t* j = g_junctions + size_t(i) * JUNCTION; const uint32_t id = at<uint16_t>(j, JUNCTION_ID), length = at<uint32_t>(j, LENGTH);
        if (!(j[IN_USE] & 1) || id == 0xFFFF || length == 0 || length > 3600000) continue;
        // (the phase it leaves out when no car waits for it, which moves the junction on by that phase's length; the game sets it
        //  once, as it loads the junction, and -1 is its own word for none)
        const int32_t none = -1;
        if (at<int32_t>(j, MAY_SKIP) != none) memcpy(j + MAY_SKIP, &none, sizeof none);
        const uint32_t place = place_of(j);
        uint32_t from = id * 7919u;   // (one nobody recorded: a place of its own in its cycle, or all would turn at once)
        for (int k = 0; k < n_known; ++k) if (known[k][0] == place) from = known[k][1];
        const uint32_t want = (ms + from) % length;
        const uint32_t is = (clock + at<uint32_t>(j, MOVED_BY)) % length, off = (is + length - want) % length;
        if (off <= 250 || off >= length - 250) continue;    // (our time and the game's are a frame or some apart)
        const uint32_t by = (want + length - clock % length) % length;
        memcpy(j + MOVED_BY, &by, sizeof by); ++n;
    }
    return n;
}

int32_t junctions(float seconds, uint32_t (*out)[3], int32_t most)
{
    if (!lights_ready()) return -1;
    const uint32_t clock = at<uint32_t>(g_clock, 0), ms = uint32_t(seconds * 1000.0f); int32_t n = 0;
    for (int i = 0; i < MOST_JUNCTIONS && n < most; ++i) {
        const uint8_t* j = g_junctions + size_t(i) * JUNCTION; const uint32_t id = at<uint16_t>(j, JUNCTION_ID), length = at<uint32_t>(j, LENGTH);
        if (!(j[IN_USE] & 1) || id == 0xFFFF || length == 0 || length > 3600000) continue;
        const uint32_t is = (clock + at<uint32_t>(j, MOVED_BY)) % length;
        out[n][0] = place_of(j); out[n][1] = (is + length - ms % length) % length; out[n][2] = length; ++n;
    }
    return n;
}
} // namespace

// The traffic lights, `seconds` after the flight's start: `known` are the junctions that were recorded, each with where it was in its
// cycle at 0 (ms). All run from one clock of the game's, each junction with an offset of its
// own, which the game itself moves at times; and it has only the junctions around. So this is asked every tick: it sets those that
// are not where they are in every flight at that time, and says how many; -1 when this game's table is not known.
extern "C" int32_t ltl_lights(float seconds, const uint32_t (*known)[2], int32_t n_known)
{
    GUARDED { return lights(seconds, known, n_known); }
    ON_FAULT { g_junctions = nullptr; return -1; }
}

// For the recorder: each junction around, where it would have been at 0 to be where it is now, and its cycle's length (ms); -1 as above.
extern "C" int32_t ltl_junctions(float seconds, uint32_t (*out)[3], int32_t most)
{
    GUARDED { return junctions(seconds, out, most); }
    ON_FAULT { g_junctions = nullptr; return -1; }
}

// For the tests in src/scene.rs: the walk and the numbers alone, over a list made there.
extern "C" int32_t ltl_vehicles_number(const void* pool, void* handle, const uint64_t (*ids)[2], const uint16_t* numbers, int32_t n)
{
    return number(*static_cast<const Pool*>(pool), 2, reinterpret_cast<HandleFn>(handle), ids, numbers, n);
}
extern "C" int32_t ltl_vehicles_walk(const void* pool, void* handle, const float* near_to, float radius, uint64_t (*out)[2], int32_t most)
{
    return walk(*static_cast<const Pool*>(pool), 2, reinterpret_cast<HandleFn>(handle), near_to, radius, out, most);
}

// What the game does by chance, for the route word `same`: see ltl_same.
namespace {
// Two of the makers of the game's own people and cars ask a byte first: cmp byte ptr [it],1.
constexpr int MAKER_A[] = {0x80, 0x3D, X, X, X, X, 0x01, 0x0F, 0x85, 0x98, 0x00, 0x00, 0x00, 0x8B, 0x05, X, X, X, X, 0x3B, 0x05, X, X, X, X,
    0x0F, 0x8D, 0x86, 0x00, 0x00, 0x00};
constexpr int MAKER_B[] = {0x80, 0x3D, X, X, X, X, 0x01, 0x75, 0xDA, 0xB9, 0x14, 0x00, 0x00, 0x00, 0x31, 0xD2, 0x41, 0xB0, 0x01, 0x41, 0xB1, 0x01, 0xE8};
// The wind's gusts: is the clock past the time of the next one? Then one is drawn from the second generator.
constexpr int GUST[] = {0xC5, 0xFA, 0x10, 0x05, X, X, X, X, 0xC5, 0xF8, 0x2E, 0x05, X, X, X, X, 0x76, 0xCB, 0x48, 0x8B, 0x0D, X, X, X, X, 0xC5, 0xFA, 0x10, 0x15};
// The game's start sets its main generator, and its second one, each with the function SEED.
constexpr int MAIN_CHANCE[] = {0x8B, 0x3F, 0x48, 0x8D, 0x0D, X, X, X, X, 0x89, 0xFA, 0xE8, X, X, X, X, 0x48, 0x8D, 0x0D, X, X, X, X, 0x89, 0xFA, 0xE8};
constexpr int WIND_CHANCE[] = {0x48, 0x83, 0xEC, 0x28, 0x48, 0x8D, 0x0D, X, X, X, X, 0xBA, 0x01, 0x00, 0x00, 0x00, 0xE8, X, X, X, X, 0x48, 0x8D, 0x0D, X, X, X, X,
    0xBA, 0x01, 0x00, 0x00, 0x00, 0xE8, X, X, X, X};
constexpr uint8_t SEED[] = {0x83, 0xFA, 0x01, 0x89, 0xD0, 0xC4, 0x63, 0x7B, 0xF0, 0xC2, 0x10, 0x83, 0xD0, 0x00, 0x41, 0x31, 0xD0, 0x48, 0x69, 0xC0,
    0xA7, 0xFA, 0xDC, 0x5C, 0x4C, 0x01, 0xC0, 0x48, 0x89, 0x01, 0xC3};
// A function that only calls it and gives back what it was given: the wind's generator is set through that one.
constexpr uint8_t SEED_BY[] = {0x56, 0x48, 0x83, 0xEC, 0x20, 0x48, 0x89, 0xCE, 0xE8};
constexpr float NEVER = 1e9f;
// What the wind and the game's clock push on, tick after tick: two offsets that are very likely the clouds', and the sea's.
constexpr int CLOUDS_A[] = {0xE8, X, X, X, X, 0xC5, 0xFA, 0x10, 0x3D, X, X, X, X, 0xC5, 0xFA, 0x10, 0x05, X, X, X, X, 0xC5, 0xF8, 0x28, 0xCF, 0xE8, X, X, X, X, 0xC5, 0xFA, 0x11, 0x05};
constexpr int CLOUDS_B[] = {0xC4, 0xE3, 0x71, 0x21, 0xC0, 0x10, 0xC5, 0xF8, 0x13, 0x05, X, X, X, X, 0xC5, 0xF8, 0x28, 0x05};
constexpr int SEA[] = {0xC5, 0xF0, 0x58, 0xCB, 0xC5, 0xF0, 0x16, 0xC0, 0xC5, 0xF8, 0x11, 0x05, X, X, X, X, 0x48, 0x81, 0xC4, 0x78, 0x01, 0x00, 0x00};
// Another maker of people tries only when 10,000 ms have gone by since its last time: mov ecx,[that]. And the clock it goes by.
constexpr int LAST_TIME[] = {0x8B, 0x0D, X, X, X, X, 0xE8, X, X, X, X, 0x3D, 0x10, 0x27, 0x00, 0x00, 0x0F, 0x82};
constexpr int GAME_CLOCK[] = {0x8B, 0x05, X, X, X, X, 0x89, 0x86, 0x20, 0x02, 0x00, 0x00, 0xB8, 0xFF, 0xFF, 0xFF, 0xFF, 0x48, 0xC7, 0x86, 0x10, 0x02, 0x00, 0x00};

// The wind: its strength goes to a target, and there the game draws a new one; the number of gusts; and two offsets of its unrest.
constexpr int WIND[] = {0xC5, 0xFA, 0x10, 0x0D, X, X, X, X, 0xC5, 0xFA, 0x10, 0x05, X, X, X, X, 0xC4, 0xE2, 0x79, 0x18, 0x15, X, X, X, X, 0xC5, 0xFA, 0x10, 0x1D, X, X, X, X,
    0xC5, 0xF2, 0x5C, 0xC8};
constexpr int GUSTS[] = {0x8B, 0x05, X, X, X, X, 0x3B, 0x05, X, X, X, X, 0x72, 0x23};
constexpr int UNREST_A[] = {0xC5, 0xCA, 0x59, 0x0D, X, X, X, X, 0xC5, 0xF8, 0x28, 0x05, X, X, X, X, 0xC5, 0xFB, 0x10, 0x3D, X, X, X, X, 0xC5, 0x7A, 0x10, 0x05, X, X, X, X,
    0x48, 0x8D, 0x0D, X, X, X, X};
constexpr int UNREST_B[] = {0xC5, 0xCA, 0x59, 0x0D, X, X, X, X, 0xC5, 0xF8, 0x28, 0x05, X, X, X, X, 0x48, 0x8D, 0x0D, X, X, X, X, 0x4C, 0x8D, 0x44, 0x24, 0x20};
// The clouds have more layers than those two: ten places of 16 bytes in a row, the two are the first. All are moved in one function.
constexpr size_t LAYERS = 0xA0;
// The sea's second offset, moved on by its own direction.
constexpr int SEA_B[] = {0xC4, 0xE3, 0x79, 0x08, 0xC2, 0x0B, 0xC5, 0xE8, 0xC2, 0xC8, 0x01, 0xC5, 0xE8, 0x5C, 0xC0, 0xC5, 0xFB, 0x10, 0x15, X, X, X, X, 0xC5, 0xF0, 0x54, 0xCB,
    0xC5, 0xF8, 0x58, 0xC1, 0xC4, 0xE2, 0x79, 0x18, 0x0D, X, X, X, X, 0xC5, 0xF8, 0x13, 0x05, X, X, X, X};
// How many people the game may place in groups near the camera.
constexpr int GROUPS[] = {0x89, 0x05, X, X, X, X, 0x89, 0x0D, X, X, X, X, 0x48, 0x83, 0xC4, 0x40, 0x5B};
uint8_t* g_groups = nullptr;
// The game's small ready-made scenes (people who talk in pairs, groups, animals: none of them is ours). Whether they may play, a byte of
// what keeps them, is asked in one function: test al,al / jz / mov rax,[the keeper] / mov al,[rax+150h].
constexpr int SCENES[] = {0x84, 0xC0, 0x74, 0x0F, 0x48, 0x8B, 0x05, X, X, X, X, 0x8A, 0x80, 0x50, 0x01, 0x00, 0x00, 0xEB, 0x02, 0x31, 0xC0, 0x48, 0x83, 0xC4, 0x28, 0xC3};
constexpr size_t SCENES_PLAY = 0x150;
const uint8_t* g_scenes = nullptr;
uint8_t g_scenes_were = 0;
// How far each of the four trains of waves at the shore is. They begin as the water is loaded, another moment in each run, all four at
// WAVES_BEGIN: vbroadcastss xmm0,[that] / vmovups [the four],xmm0.
constexpr int WAVES[] = {0x74, 0x31, 0xC4, 0xE2, 0x79, 0x18, 0x05, X, X, X, X, 0xC5, 0xF8, 0x11, 0x05, X, X, X, X, 0xE8, X, X, X, X, 0x48, 0x8D, 0x15, X, X, X, X, 0xB9, 0xFD, 0x01, 0x00, 0x00};
constexpr float WAVES_BEGIN[4] = {2048.0f, 2048.0f, 2048.0f, 2048.0f};
uint8_t* g_waves = nullptr;
int32_t g_left = 0;   // (1: the scenes are left as the game has them, 2: the waves)
int32_t g_groups_were = 0;
constexpr float BREEZE = 1.0f;
uint8_t* g_wind[2] = {};

struct Drift { uint8_t* it; size_t size; };
constexpr int DRIFTS = 7;
Drift g_drift[DRIFTS] = {{nullptr, 12}, {nullptr, 16}, {nullptr, 8}, {nullptr, 4}, {nullptr, 16}, {nullptr, 16}, {nullptr, 8}}; uint8_t* g_last_time = nullptr; const uint8_t* g_game_clock = nullptr;

uint8_t* g_makers[2] = {}; uint8_t* g_gust = nullptr; uint8_t* g_chance[2] = {};
uint8_t g_makers_were[2] = {}; float g_gust_was = 0.0f; bool g_same = false, g_same_looked = false;

// The other generators of chance: some sixteen, each for a part of the game. One is used where its number is taken, the lower half
// of it multiplied by the same constant as in SEED, and the sum put back.
constexpr int MULTIPLIER[] = {0xA7, 0xFA, 0xDC, 0x5C};
constexpr int MOST_CHANCES = 32, FEWEST_CHANCES = 8, ROUND = 80;
uint8_t* g_chances[MOST_CHANCES] = {}; int g_chances_n = 0;
// One more, of 16 bytes and another kind, is set where the wind's is.
uint8_t* g_chance16 = nullptr;
// In the timed part all are set anew each whole second of the game's clock.
uint32_t g_seed = 0, g_timed_from = 0, g_second = 0; bool g_timed = false;

// The end of the part of the game's data that `p` is in; nullptr: it is in none.
const uint8_t* data_end(const uint8_t* p)
{
    const auto* base = reinterpret_cast<const uint8_t*>(g_base);
    const auto* pe = base + at<uint32_t>(base, 0x3C);
    const auto* section = pe + 24 + at<uint16_t>(pe, 20);
    for (int s = at<uint16_t>(pe, 6); s > 0; --s, section += 40) {
        const uint8_t* from = base + at<uint32_t>(section, 12); const uint8_t* end = from + at<uint32_t>(section, 8);
        if ((at<uint32_t>(section, 36) & 0x80000000u) && p >= from && p < end) return end;
    }
    return nullptr;
}

// Round a multiplication by the constant at `p`: is it a generator's? That is so only when the number itself goes the whole way:
//   mov A,[it] ... mov S,A (its lower half) ... imul D,S,the constant ... mov [it],D
// Near one there are also pointers that are taken and put back. With a number written over one of those the game stops.
void chances_round(const uint8_t* p, const uint8_t* first, const uint8_t* last)
{
    if (p - first < ROUND || last - p <= ROUND + 7) return;
    // (the register in the middle bits of the byte behind an instruction, and the one in its lowest bits; REX's bits 4 and 1 are their fourth)
    auto middle = [](uint8_t rex, uint8_t m) { return (m >> 3 & 7) | (rex & 4) << 1; };
    auto lowest = [](uint8_t rex, uint8_t m) { return (m & 7) | (rex & 1) << 3; };
    auto way = [](const uint8_t* q, uint8_t op) { return (q[0] == 0x48 || q[0] == 0x4C) && q[1] == op && (q[2] & 0xC7) == 5; };
    const uint8_t* times = p - 3;   // (imul r64,r64,the constant)
    if ((times[0] & 0xF8) != 0x48 || times[1] != 0x69 || times[2] < 0xC0) return;
    const int into = middle(times[0], times[2]), half = lowest(times[0], times[2]);
    for (const uint8_t* q = p - ROUND; q + 7 < times; ++q) {
        if (!way(q, 0x8B)) continue;
        const int taken = middle(q[0], q[2]); bool halved = false, put = false, had = false;
        for (const uint8_t* w = q + 7; w + 1 < times && !halved; ++w) {   // (mov r32,r32, either way it is written)
            const uint8_t rex = (w[0] & 0xF8) == 0x40 ? w[0] : 0; const uint8_t* op = w + (rex ? 1 : 0);
            if (op + 1 >= times || op[1] < 0xC0) continue;
            const int one = middle(rex, op[1]), other = lowest(rex, op[1]);
            halved = (op[0] == 0x89 && one == taken && other == half) || (op[0] == 0x8B && other == taken && one == half);
        }
        uint8_t* it = const_cast<uint8_t*>(target(q + 3));
        if (!halved || it == g_chance[0] || it == g_chance[1] || !data_end(it)) continue;
        for (const uint8_t* w = p + 4; w < p + ROUND && !put; ++w) put = way(w, 0x89) && middle(w[0], w[2]) == into && target(w + 3) == it;
        for (int i = 0; i < g_chances_n; ++i) had |= g_chances[i] == it;
        if (put && !had && g_chances_n < MOST_CHANCES) g_chances[g_chances_n++] = it;
    }
}

void find_chances()
{
    const auto* base = reinterpret_cast<const uint8_t*>(g_base);
    const auto* pe = base + at<uint32_t>(base, 0x3C);
    const auto* section = pe + 24 + at<uint16_t>(pe, 20);
    for (int s = at<uint16_t>(pe, 6); s > 0; --s, section += 40) {
        if (!(at<uint32_t>(section, 36) & 0x20000000u)) continue;
        const uint8_t* first = base + at<uint32_t>(section, 12); const uint8_t* last = first + at<uint32_t>(section, 8);
        for (const uint8_t* p = first; last - p > 8 && (p = static_cast<const uint8_t*>(memchr(p, MULTIPLIER[0], size_t(last - p) - 8))); ++p)
            if (p[1] == MULTIPLIER[1] && p[2] == MULTIPLIER[2] && p[3] == MULTIPLIER[3]) chances_round(p, first, last);
    }
}

// The 16 bytes set at the end of the function that sets the wind's: vmovaps [it],xmm0; add rsp,28h; ret.
uint8_t* chance16(const uint8_t* wind)
{
    constexpr uint8_t TAKE[] = {0xC5, 0xF8, 0x28, 0x05}, PUT[] = {0xC5, 0xF8, 0x29, 0x05}, END[] = {0x48, 0x83, 0xC4, 0x28, 0xC3};
    if (memcmp(wind + 38, TAKE, sizeof TAKE) != 0) return nullptr;
    for (const uint8_t* p = wind + 46; p < wind + 0x140; ++p)
        if (memcmp(p, PUT, sizeof PUT) == 0 && memcmp(p + 8, END, sizeof END) == 0) {
            uint8_t* it = const_cast<uint8_t*>(target(p + 4));
            return data_end(it) ? it : nullptr;
        }
    return nullptr;
}

// What SEED does with a number.
uint64_t seeded(uint32_t n) { return uint64_t(n ? n : 1u) * 0x5CDCFAA7u + ((n >> 16 | n << 16) ^ n); }

// The generator of `lea rcx,[it]` at `lea`, when the call at `call` is SEED, or the function that calls it.
uint8_t* chance(const uint8_t* lea, const uint8_t* call)
{
    const uint8_t* set = target(call + 1);
    if (memcmp(set, SEED_BY, sizeof SEED_BY) == 0) set = target(set + sizeof SEED_BY);
    return memcmp(set, SEED, sizeof SEED) == 0 ? const_cast<uint8_t*>(target(lea + 3)) : nullptr;
}

void begin_chances(uint32_t seed)
{
    const uint64_t first = seeded(seed), two[2] = {first, seeded(seed + 1)};
    for (uint8_t* it : g_chance) if (it) memcpy(it, &first, sizeof first);
    for (int i = 0; i < g_chances_n; ++i) { const uint64_t own = seeded(seed + 1 + uint32_t(i)); memcpy(g_chances[i], &own, sizeof own); }
    if (g_chance16) memcpy(g_chance16, two, sizeof two);
}

// The length of a frame. Once a frame the game makes seconds of the time since the last one, vmulss xmm7,xmm0,[seconds a tick], and all
// its clocks go on by that. Turned into vmovss xmm7,[ours], each frame is as long as we say, however long it took to draw.
constexpr int FRAME[] = {0x48, 0x29, 0xC8, 0x48, 0x89, 0xF1, 0xC4, 0xE1, 0xAA, 0x2A, 0xC0, 0xC5, 0xFA, 0x59, 0x3D};
constexpr size_t FRAME_AT = 11;
uint8_t* g_frame = nullptr; uint8_t* g_frame_ours = nullptr; uint8_t g_frame_was[8] = {}; bool g_frame_set = false;

// Right behind that the same function moves on each of the game's clocks, ten or so: the one for scripts, others that also go on while
// the game loads, and so stand somewhere else in each run. A clock: ms, frames, the ms before, ..., and at +18h the part of a ms left over.
constexpr int MOST_CLOCKS = 16; constexpr size_t CLOCKS_IN = 0x240, LEFT_OVER = 0x18;
constexpr int64_t CLOCK_NEAR = 250;   // ms
uint8_t* g_clocks[MOST_CLOCKS] = {}; int g_clocks_n = 0; const uint8_t* g_frame_number = nullptr;

void find_clocks(const uint8_t* p)
{
    bool ours = false;
    for (const uint8_t* q = p + sizeof FRAME / sizeof *FRAME; q < p + CLOCKS_IN; ++q) {
        if (q[0] != 0x48 || q[1] != 0x8D || q[2] != 0x0D) continue;   // (lea rcx,[clock])
        uint8_t* it = const_cast<uint8_t*>(target(q + 3)); bool had = !data_end(it);
        for (int i = 0; i < g_clocks_n; ++i) had |= g_clocks[i] == it;
        if (!had && g_clocks_n < MOST_CLOCKS) { g_clocks[g_clocks_n++] = it; ours |= it == g_game_clock; }
    }
    if (!ours) { g_clocks_n = 0; return; }
    // (and gives the shaders one clock's number of frames: mov eax,[clock + 4])
    for (const uint8_t* q = p + sizeof FRAME / sizeof *FRAME; q < p + CLOCKS_IN && !g_frame_number; ++q)
        for (int i = 0; i < g_clocks_n && q[0] == 0x8B && q[1] == 0x05; ++i) if (target(q + 2) == g_clocks[i] + 4) g_frame_number = g_clocks[i] + 4;
}

// All other clocks a whole number of `apart` ms before the scripts' one, or level with it, and never set back: how far the furthest went.
int32_t clocks_together(uint32_t apart)
{
    if (g_clocks_n < 2 || !apart) return -1;
    const uint32_t now = at<uint32_t>(g_game_clock, 0); uint32_t most = 0;
    for (int i = 0; i < g_clocks_n; ++i) {
        uint8_t* c = g_clocks[i]; const uint32_t zero = 0; memcpy(c + LEFT_OVER, &zero, sizeof zero);
        const int64_t ahead = int64_t(at<uint32_t>(c, 0)) - int64_t(now);
        if (ahead > 0 && ahead % apart <= CLOCK_NEAR) continue;   // (set before an earlier zone: a step more would be another place)
        const uint32_t by = uint32_t((ahead <= 0 ? 0 : (ahead + apart - 1) / apart * apart) - ahead);
        if (c == g_game_clock || !by) continue;
        const uint32_t ms = at<uint32_t>(c, 0) + by, before = at<uint32_t>(c, 8) + by;
        memcpy(c, &ms, sizeof ms); memcpy(c + 8, &before, sizeof before); most = by > most ? by : most;
    }
    return int32_t(most);
}

// All clocks set forward by the same, the scripts' one to `to` ms: how far, 0 when it is there or past it, -1: they are not known.
int32_t clocks_on(uint32_t to)
{
    if (g_clocks_n < 2) return -1;
    const int64_t by = int64_t(to) - int64_t(at<uint32_t>(g_game_clock, 0));
    if (by <= 0) return 0;
    for (int i = 0; i < g_clocks_n; ++i) {
        const uint32_t ms = at<uint32_t>(g_clocks[i], 0) + uint32_t(by), before = at<uint32_t>(g_clocks[i], 8) + uint32_t(by);
        memcpy(g_clocks[i], &ms, sizeof ms); memcpy(g_clocks[i] + 8, &before, sizeof before);
    }
    return int32_t(by);
}

// Bytes of the game's code written over.
bool put_code(uint8_t* to, const uint8_t* bytes, size_t n)
{
#if defined(_WIN32)
    DWORD was = 0;
    if (!VirtualProtect(to, n, PAGE_EXECUTE_READWRITE, &was)) return false;
    memcpy(to, bytes, n); VirtualProtect(to, n, was, &was);
    FlushInstructionCache(GetCurrentProcess(), to, n);
    return true;
#else
    // (this way in needs no page's rights changed)
    const int f = open("/proc/self/mem", O_RDWR | O_CLOEXEC); if (f < 0) return false;
    const bool ok = pwrite(f, bytes, n, off_t(reinterpret_cast<uintptr_t>(to))) == ssize_t(n);
    close(f);
    return ok;
#endif
}

void find_frame()
{
    const uint8_t* p = nullptr; const uint8_t* end = g_chance[0] ? data_end(g_chance[0]) : nullptr;
    if (!end || places(FRAME, &p) != 1) return;
    if (g_game_clock) find_clocks(p);
    // (4 unused bytes between the end of the game's data and the end of its last page)
    const uintptr_t last = reinterpret_cast<uintptr_t>(end), ours = (last + 15) & ~uintptr_t(15);
    if (last % 0x1000 == 0 || ours + 4 > ((last + 0xFFF) & ~uintptr_t(0xFFF)) || at<uint32_t>(reinterpret_cast<const uint8_t*>(ours), 0) != 0) return;
    const int64_t by = int64_t(ours) - int64_t(reinterpret_cast<uintptr_t>(p) + FRAME_AT + 8);
    if (by != int32_t(by)) return;
    g_frame = const_cast<uint8_t*>(p) + FRAME_AT; g_frame_ours = reinterpret_cast<uint8_t*>(ours); memcpy(g_frame_was, g_frame, sizeof g_frame_was);
}

bool frame(float seconds)
{
    if (!(seconds > 0.0f)) {
        if (g_frame_set) g_frame_set = !put_code(g_frame, g_frame_was, sizeof g_frame_was);
        return !g_frame_set;
    }
    if (!g_frame) return false;
    memcpy(g_frame_ours, &seconds, sizeof seconds);
    if (!g_frame_set) {
        uint8_t load[8] = {0xC5, 0xFA, 0x10, 0x3D};
        const int32_t by = int32_t(g_frame_ours - (g_frame + 8)); memcpy(load + 4, &by, sizeof by);
        g_frame_set = put_code(g_frame, load, sizeof load);
    }
    return g_frame_set;
}

// Where all of that is in this game's code, looked for once (some 100 ms).
// When the game's main thread began to wait for the drawing of the frame before, and when that was done: the game keeps both (ticks of its
// clock) and takes one from the other for its own fps counter: lea rax,[number of the frame]; mov ecx,[rax]; mov eax,CCCCCCCDh;
// mov r8,[ended]; sub r8,[began]; lea rdx,[...]; imul rcx,rax; shr rcx,22h.
constexpr int WAITED[] = {0x48, 0x8D, 0x05, X, X, X, X, 0x8B, 0x00, 0xB9, 0xCD, 0xCC, 0xCC, 0xCC, 0x4C, 0x8B, 0x05, X, X, X, X, 0x4C, 0x2B, 0x05, X, X, X, X, 0x48, 0x8D, 0x15, X, X, X, X, 0x48, 0x0F, 0xAF, 0xC8, 0x48, 0xC1, 0xE9, 0x22};
const uint8_t* g_waited[2] = {};   // (began, ended)
// Its update's own times, five in turn by the number of the frame: when it began, and once it is done how long it took instead:
// mov rax,[rsi]; lea rcx,[times]; mov [rcx+rdi*8],rax; the function's end.
constexpr int BEGUN[] = {0x48, 0x8B, 0x06, 0x48, 0x8D, 0x0D, X, X, X, X, 0x48, 0x89, 0x04, 0xF9, 0x48, 0x83, 0xC4, 0x28, 0x5F, 0x5E, 0xC3};
const uint8_t *g_update_times = nullptr, *g_update_number = nullptr;

void find_same()
{
    if (!g_same_looked && g_base) {
        g_same_looked = true; const uint8_t* p = nullptr;
        if (places(MAKER_A, &p) == 1) g_makers[0] = const_cast<uint8_t*>(target(p + 2)) + 1;   // (one byte follows the number)
        if (places(MAKER_B, &p) == 1) g_makers[1] = const_cast<uint8_t*>(target(p + 2)) + 1;
        if (places(GUST, &p) == 1) g_gust = const_cast<uint8_t*>(target(p + 12));
        if (places(MAIN_CHANCE, &p) == 1) g_chance[0] = chance(p + 2, p + 11);
        if (places(WIND_CHANCE, &p) == 1) { g_chance[1] = chance(p + 21, p + 33); if (g_chance[1]) g_chance16 = chance16(p); }
        find_chances();
        if (places(CLOUDS_A, &p) == 1) g_drift[0].it = const_cast<uint8_t*>(target(p + 17));
        if (places(CLOUDS_B, &p) == 1) g_drift[1].it = const_cast<uint8_t*>(target(p + 10));
        if (places(SEA, &p) == 1) g_drift[2].it = const_cast<uint8_t*>(target(p + 12));
        if (g_drift[0].it && g_drift[1].it == g_drift[0].it + 16) g_drift[0].size = LAYERS;
        if (places(SEA_B, &p) == 1) g_drift[6].it = const_cast<uint8_t*>(target(p + 44));
        if (places(GUSTS, &p) == 1) g_drift[3].it = const_cast<uint8_t*>(target(p + 2));
        if (places(UNREST_A, &p) == 1) g_drift[4].it = const_cast<uint8_t*>(target(p + 35));
        if (places(UNREST_B, &p) == 1) g_drift[5].it = const_cast<uint8_t*>(target(p + 19));
        if (places(WIND, &p) == 1) { g_wind[0] = const_cast<uint8_t*>(target(p + 4)); g_wind[1] = const_cast<uint8_t*>(target(p + 12)); }
        if (places(GROUPS, &p) == 1) g_groups = const_cast<uint8_t*>(target(p + 8));
        if (places(SCENES, &p) == 1) g_scenes = target(p + 7);
        if (places(WAVES, &p) == 1 && at<float>(target(p + 7), 0) == WAVES_BEGIN[0]) g_waves = const_cast<uint8_t*>(target(p + 15));
        const uint8_t* clock = nullptr;
        if (places(LAST_TIME, &p) == 1 && places(GAME_CLOCK, &clock) == 1) {
            g_last_time = const_cast<uint8_t*>(target(p + 2)); g_game_clock = target(clock + 2);
        }
        find_frame();
        const uint8_t* begun = nullptr;
        if (places(WAITED, &p) == 1 && places(BEGUN, &begun) == 1) {
            const uint8_t *number = target(p + 3), *ended = target(p + 17), *began = target(p + 24), *times = target(begun + 6);
            if (data_end(number) && data_end(ended) && data_end(began) && data_end(times)) {
                g_waited[0] = began; g_waited[1] = ended; g_update_times = times; g_update_number = number;
            }
        }
    }
}

// The C library's rand, which the game asks through its list of borrowed functions. The part that draws begins it from the PC's clock and
// takes two numbers of it for the last step of each picture. Ours goes by the frame since the timing began: the same in two runs.
using RandFn = MS int32_t (*)();
uint8_t* g_rand = nullptr; RandFn g_rand_was = nullptr; bool g_rand_looked = false; uint32_t g_rand_from = 0; std::atomic<uint64_t> g_rand_at{0};

MS int32_t our_rand()
{
    const uint32_t frame = g_frame_number ? at<uint32_t>(g_frame_number, 0) - g_rand_from : 0;
    uint64_t was = g_rand_at.load(std::memory_order_relaxed), now;
    do now = uint32_t(was >> 32) == frame ? was + 1 : uint64_t(frame) << 32; while (!g_rand_at.compare_exchange_weak(was, now, std::memory_order_relaxed));
    uint64_t x = now + 0x9E3779B97F4A7C15ull; x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9ull; x = (x ^ (x >> 27)) * 0x94D049BB133111EBull;
    return int32_t((x ^ (x >> 31)) & 0x7FFF);
}

// Where the program keeps the borrowed function `name`; none: it borrows none of that name.
uint8_t* borrowed(const char* name)
{
    auto* base = reinterpret_cast<uint8_t*>(g_base); if (!base || memcmp(base, "MZ", 2) != 0) return nullptr;
    const uint32_t pe = at<uint32_t>(base, 0x3C); if (pe > 0xF00 || at<uint32_t>(base, pe) != 0x4550 || at<uint16_t>(base, pe + 24) != 0x20B) return nullptr;
    const uint32_t size = at<uint32_t>(base, pe + 0x50), length = uint32_t(strlen(name)) + 1;
    const auto in = [&](uint32_t from, uint32_t n) { return from && from < size && n <= size - from; };
    for (uint32_t d = at<uint32_t>(base, pe + 0x90), most = 0; most < 1000 && in(d, 20) && at<uint32_t>(base, d + 16); d += 20, ++most) {
        const uint32_t names = at<uint32_t>(base, d), slots = at<uint32_t>(base, d + 16); if (!names) continue;
        for (uint32_t i = 0; i < 0x10000 && in(names + i, 8) && in(slots + i, 8); i += 8) {
            const uint64_t it = at<uint64_t>(base, names + i); if (!it) break;
            if (!(it >> 63) && in(uint32_t(it), 2 + length) && memcmp(base + uint32_t(it) + 2, name, length) == 0) return base + slots + i;
        }
    }
    return nullptr;
}

bool noise(bool on)
{
    if (!g_rand_looked) { g_rand_looked = true; g_rand = g_frame_number ? borrowed("rand") : nullptr; }
    if (!g_rand) return false;
    if (on == (g_rand_was != nullptr)) return true;
    const RandFn is = at<RandFn>(g_rand, 0), to = on ? &our_rand : g_rand_was;
    if (!put_code(g_rand, reinterpret_cast<const uint8_t*>(&to), sizeof to)) return false;
    g_rand_was = on ? is : nullptr; return true;
}

// (the game makes their keeper anew at times, with the byte at 1)
void scenes(bool play)
{
    auto* keeper = g_scenes ? at<uint8_t*>(g_scenes, 0) : nullptr;
    if (!keeper || (g_left & 1)) return;
    uint8_t& may = keeper[SCENES_PLAY];
    if (play) { if (g_scenes_were) may = g_scenes_were; g_scenes_were = 0; }
    else if (may) { g_scenes_were = may; may = 0; }
}

void waves_begin()
{
    if (g_waves && !(g_left & 2)) memcpy(g_waves, WAVES_BEGIN, sizeof WAVES_BEGIN);
}

int32_t same(bool on, uint32_t seed)
{
    find_same();
    int32_t known = 0;
    for (int i = 0; i < 2; ++i) {
        if (!g_makers[i]) continue;
        known |= 1 << i;
        if (on && !g_same) g_makers_were[i] = *g_makers[i];
        if (on) *g_makers[i] = 0; else if (g_same) *g_makers[i] = g_makers_were[i];
    }
    if (g_gust) {
        known |= 4;
        if (on && !g_same) g_gust_was = at<float>(g_gust, 0);
        if (on) memcpy(g_gust, &NEVER, sizeof NEVER); else if (g_same) memcpy(g_gust, &g_gust_was, sizeof g_gust_was);
    }
    for (int i = 0; i < 2; ++i) {
        if (g_chance[i]) known |= 8 << i;
    }
    if (g_chances_n >= FEWEST_CHANCES) known |= 1 << 14;
    if (g_chance16) known |= 1 << 15;
    if (g_drift[0].size == LAYERS) known |= 1 << 16;
    if (g_frame) known |= 1 << 18;
    if (g_clocks_n >= 2 && g_frame_number) known |= 1 << 19;
    if (on) begin_chances(seed); else frame(0.0f);
    g_seed = seed; g_timed = false;
    for (int i = 0; i < DRIFTS; ++i) {
        if (!g_drift[i].it) continue;
        known |= i < 3 ? 32 << i : i < 6 ? 512 << (i - 3) : 1 << 17;
        if (on) memset(g_drift[i].it, 0, g_drift[i].size);
    }
    if (g_last_time) known |= 256;
    if (g_wind[0]) known |= 4096;
    if (g_groups) {
        known |= 8192;
        if (on && !g_same) g_groups_were = at<int32_t>(g_groups, 0);
        if (on) memset(g_groups, 0, 4); else if (g_same) memcpy(g_groups, &g_groups_were, 4);
    }
    if (g_scenes) known |= 1 << 20;
    if (g_waves) known |= 1 << 21;
    if (on) waves_begin();
    if (on || g_same) scenes(!on);
    g_same = on;
    return known;
}

void same_tick(bool waiting, bool making)
{
    if (!g_same) return;
    // (the game's step that makes an ordered car asks the first maker's byte too, and does nothing while it is 0)
    if (g_makers[0]) *g_makers[0] = making;
    if (g_makers[1]) *g_makers[1] = 0;
    if (g_last_time) memcpy(g_last_time, g_game_clock, 4);
    if (g_groups) memset(g_groups, 0, 4);
    scenes(false);
    for (uint8_t* wind : g_wind) if (wind) memcpy(wind, &BREEZE, sizeof BREEZE);
    if (waiting) {
        for (const Drift& d : g_drift) if (d.it) memset(d.it, 0, d.size);
        waves_begin();
        if (g_frame_number) { g_rand_from = at<uint32_t>(g_frame_number, 0); g_rand_at.store(~uint64_t(0), std::memory_order_relaxed); }
        g_timed = false;
        return;
    }
    // (two runs draw a few frames more or less in a second: begun anew with each, they do not drift apart)
    if (!g_game_clock) return;
    const uint32_t clock = at<uint32_t>(g_game_clock, 0);
    if (!g_timed) { g_timed = true; g_timed_from = clock; g_second = 0; }
    const uint32_t second = (clock - g_timed_from) / 1000;
    if (second != g_second) { g_second = second; begin_chances(g_seed + second); }
}

// None of it is touched again.
[[maybe_unused]] void forget()
{
    g_makers[0] = g_makers[1] = g_gust = g_chance[0] = g_chance[1] = g_last_time = g_wind[0] = g_wind[1] = g_groups = g_chance16 = g_waves = nullptr; g_scenes = nullptr;
    g_chances_n = g_clocks_n = 0; g_frame_number = g_waited[0] = g_waited[1] = nullptr;
    for (Drift& d : g_drift) d.it = nullptr;
}
} // namespace

// Each tick while it is on: the two makers stay stopped (the game starts one again by itself), the third one's last time is now,
// the wind keeps one strength, each whole second of the timed part all generators of chance begin anew, and while a zone is not timed yet (`waiting`) the clouds, the sea and the wind's unrest stay at their start. While our own cars are
// made (`making`) the first maker goes on: without it the game takes our orders and makes none.
extern "C" void ltl_same_tick(int32_t waiting, int32_t making)
{
    GUARDED { same_tick(waiting != 0, making != 0); }
    ON_FAULT { forget(); }
}

// Every frame of the game this many seconds long; 0: as long as it takes, as the game has it. Never while a zone is timed: the game would
// run faster or slower than it plays. False: this game's way of measuring a frame is not known, or could not be put back.
extern "C" int32_t ltl_frame(float seconds)
{
    GUARDED { return frame(seconds); }
    ON_FAULT { return 0; }
}

// When the last wait for the drawing began and ended (ticks of the game's clock); 0: not known in this game. Only reads.
extern "C" int32_t ltl_waited(int64_t out[8])
{
    if (!g_waited[0]) return 0;
    for (int i = 0; i < 2; ++i) out[i] = at<int64_t>(g_waited[i], 0);
    out[2] = at<uint32_t>(g_update_number, 0) % 5;
    for (int i = 0; i < 5; ++i) out[3 + i] = at<int64_t>(g_update_times, i * 8);
    return 1;
}

// The number of frames the shaders are told, by which they draw their noise; -1: not known.
extern "C" int64_t ltl_frame_number() { return g_frame_number ? int64_t(at<uint32_t>(g_frame_number, 0)) : -1; }

// The game's clocks a whole number of `apart` ms from each other: by how many ms the furthest was set forward, -1: they are not known.
extern "C" int32_t ltl_clocks_together(uint32_t apart)
{
    GUARDED { return clocks_together(apart); }
    ON_FAULT { forget(); return -1; }
}

// The game's clocks set forward to where a zone's timing is near (clocks_on): by how many ms, -1: they are not known.
extern "C" int32_t ltl_clocks_on(uint32_t to)
{
    GUARDED { find_same(); return clocks_on(to); }
    ON_FAULT { forget(); return -1; }
}

// Where the Lab keeps the game's first black on the picture (src/Ltl.Core/OwnWayIn.cs): the four bytes that say what the drawing part is
// handed, pointed at 16 bytes behind the game's data. A 1 behind those tells the Lab to keep it until it is taken away here.
namespace {
constexpr uint32_t HANDS = 0x49F4AF, FADES = 0x98C1438, EMPTY = 0xABCE800, KEEP = EMPTY + 16;
uint8_t* hands()
{
    const auto* base = reinterpret_cast<const uint8_t*>(g_base); if (!base || memcmp(base, "MZ", 2) != 0) return nullptr;
    const uint32_t pe = at<uint32_t>(base, 0x3C); if (pe > 0xF00 || at<uint32_t>(base, pe) != 0x4550 || at<uint32_t>(base, pe + 0x50) < KEEP + 4) return nullptr;
    const uint8_t code[] = {0xC5, 0xF8, 0x10, 0x05};
    return memcmp(base + HANDS, code, sizeof code) == 0 ? reinterpret_cast<uint8_t*>(g_base) + HANDS : nullptr;
}
bool kept(const uint8_t* p) { return at<int32_t>(p, 4) == int32_t(EMPTY - (HANDS + 8)); }
}

// 1: the black is there, and it stays.
extern "C" int32_t ltl_keep_picture()
{
    const uint8_t* p = hands(); if (!p || !kept(p)) return 0;
    const uint32_t on = 1; memcpy(reinterpret_cast<uint8_t*>(g_base) + KEEP, &on, sizeof on); return 1;
}

// The picture is the game's own again, also where the Lab kept that black.
static int32_t free_picture()
{
    uint8_t* p = hands(); if (!p) return 0;
    const uint32_t off = 0; if (at<uint32_t>(reinterpret_cast<uint8_t*>(g_base), KEEP) == 1) memcpy(reinterpret_cast<uint8_t*>(g_base) + KEEP, &off, sizeof off);
    const int32_t own = int32_t(FADES - (HANDS + 8));
    return kept(p) && put_code(p + 4, reinterpret_cast<const uint8_t*>(&own), sizeof own) ? 1 : 0;
}

// The picture as dark as asked for, 0 to 1, in the same way and only for the part that draws: the game knows nothing of it, so no
// script of its own has to take it back. 0 is the game's own picture again. 1: done, 0: this game's way to it is not known.
extern "C" int32_t ltl_dark(float how)
{
    if (!(how > 0.0f)) {
        if (!free_picture()) return 0;
        memset(reinterpret_cast<uint8_t*>(g_base) + EMPTY, 0, 16); return 1;   // (as the Lab wants it: OwnWayIn.cs)
    }
    uint8_t* p = hands(); if (!p) return 0;
    // (as the game hands on its own black: 1, how dark, the colour, and 2 for a black there is; 4 would be none)
    const struct { float full, how; uint32_t colour, state; } now = {1.0f, how < 1.0f ? how : 1.0f, 0xFF000000u, 2u};
    memcpy(reinterpret_cast<uint8_t*>(g_base) + EMPTY, &now, 16);
    if (kept(p)) return 1;
    const int32_t ours = int32_t(EMPTY - (HANDS + 8));
    return put_code(p + 4, reinterpret_cast<const uint8_t*>(&ours), sizeof ours) ? 1 : 0;
}

// The game's sound off (0) and on again: one number that all its volumes are multiplied by (LOUD: slider * 0.01 * number). The
// game keeps it nowhere. Asked each tick while it is to be off, as the game writes it when it takes up its sound settings.
// 1: done, 2: it was off already, by the game, 0: this game's is not known.
extern "C" int32_t ltl_sound(int32_t on)
{
    constexpr uint32_t LOUD = 0x53A58C0, SWITCH = 0x9F15EAC; constexpr uint8_t code[] = {0x89, 0xC8, 0x48, 0x8D, 0x15, 0xCB, 0x05, 0xB7, 0x04};
    static int32_t was = 0;   // (what it is while it is on; 0: not put off here)
    if (!hands() || memcmp(reinterpret_cast<const uint8_t*>(g_base) + LOUD, code, sizeof code) != 0) return 0;
    uint8_t* it = reinterpret_cast<uint8_t*>(g_base) + SWITCH; const int32_t is = at<int32_t>(it, 0);
    if (!on) {
        if (is == 0) return was ? 1 : 2;
        was = is; memset(it, 0, sizeof is); return 1;
    }
    if (was && is == 0) memcpy(it, &was, sizeof was);
    was = 0; return 1;
}

// On: two makers of the game's own people and cars stopped, no new gust of wind, all generators of chance set from `seed`, and the
// clouds and the sea at the start of their drift. Off: the makers and the gusts as they were. Which of them this game's code has, a
// bit each in that order, and one for the third maker, three of the wind's, its strength, the groups of people, the other generators,
// the one of 16 bytes, the clouds' other layers, the sea's second offset, the length of a frame, the clocks, the ready-made scenes and the waves
// at the shore (4194303: all).
extern "C" int32_t ltl_same(int32_t on, uint32_t seed)
{
    GUARDED { return same(on != 0, seed); }
    ON_FAULT { forget(); return 0; }
}

// What of it is left as the game has it, for our own tests: 1 its ready-made scenes, 2 the waves at the shore, 16 the noise of the last picture step, 32 the poses at activities. Before ltl_same.
extern "C" void ltl_same_leaves(int32_t what) { g_left = what; }

// The numbers of chance for the last step of each picture held (1) or the C library's own again (0). 1: done, 0: this game's way to them is not known.
extern "C" int32_t ltl_noise(int32_t on)
{
    GUARDED { return noise(on && !(g_left & 16)) ? 1 : 0; }
    ON_FAULT { return 0; }
}

// Which of an activity's poses a person is at: its number among them, and its name's hash; -1: at none, or this game's way to it is not known.
namespace {
// (part of a person that knows, place for the number) -> the activity's poses. That part names the person at +8, and at +10h it says 1 where it
// can answer without their task; 0, so that the task is asked, which has the number.
constexpr int POSE[] = {0x56, 0x57, 0x48, 0x83, 0xEC, 0x28, 0x48, 0x8B, 0x41, 0x08, 0x48, 0x89, 0xCF, 0x48, 0x89, 0xD6, 0x48, 0x83, 0xE0, 0xF0, 0x8B, 0x88, 0x9C, 0x00,
    0x00, 0x00, 0xE8, X, X, X, X, 0x48, 0x85, 0xC0, 0x75, X, 0xF6, 0x47, 0x10, 0x01};
using PoseFn = MS const uint8_t* (*)(const uint64_t* part, uint32_t* number);
PoseFn g_pose = nullptr; bool g_pose_looked = false;

int32_t pose_of(const uint64_t (*id)[2], uint32_t* name)
{
    if (!g_pose_looked && g_base) {
        g_pose_looked = true; const uint8_t* p = nullptr;
        if (places(POSE, &p) == 1) g_pose = reinterpret_cast<PoseFn>(p);
    }
    uint8_t* person = nullptr; if (!g_pose || places_of(id, 1, &person, true) != 1) return -1;
    alignas(16) uint64_t part[64] = {}; part[1] = reinterpret_cast<uint64_t>(person);
    uint32_t number = ~0u; const uint8_t* poses = g_pose(part, &number);
    if (!poses || number >= at<uint16_t>(poses, 0x10) || !at<const uint8_t*>(poses, 8)) return -1;
    const uint8_t* it = at<const uint8_t*>(at<const uint8_t*>(poses, 8), size_t(number) * 8); if (!it) return -1;
    *name = at<uint32_t>(it, 0); return int32_t(number);
}
}
extern "C" int32_t ltl_person_pose(const uint64_t (*id)[2], uint32_t* name)
{
    GUARDED { return pose_of(id, name); }
    ON_FAULT { g_pose = nullptr; return -1; }
}

// How far the four trains of waves at the shore are now; 0: not known.
extern "C" int32_t ltl_waves(float out[4])
{
    GUARDED { if (!g_waves) return 0; memcpy(out, g_waves, sizeof WAVES_BEGIN); return 1; }
    ON_FAULT { return 0; }
}

namespace {
// All the game draws over the picture (money, mini map, help, text messages, ...) stands in one tree of some 85 parts. Once a frame each
// part gets a state: that of the first of its rules that is met, else its usual one. Where a part is hidden, all below it are too.
//   the tree: +20h: a pointer to each part, the first is the root. A part: +4 its new state, +8 its usual one, +0Ch which part it is,
//   +18h how many rules it has, +28h how many parts are right below it.
// Where the game asks for the tree's version: mov rax,[the tree]; ... cmp [rax+408h],ecx.
constexpr int DISPLAY[] = {0x48, 0x8B, 0x05, X, X, X, X, 0x48, 0x85, 0xC0, 0x74, 0x0A, 0x39, 0x88, 0x08, 0x04, 0x00, 0x00, 0x0F, 0x95, 0xC0, 0xC3};
// Where it takes a part's usual state and its rules, and where it hands a hidden one's state down. They tell that a part looks as above.
constexpr int DISPLAY_RULES[] = {0x8B, 0x79, 0x08, 0x44, 0x0F, 0xB7, 0x71, 0x18, 0x48, 0x89, 0xCE, 0x4D, 0x85, 0xF6};
constexpr int DISPLAY_BELOW[] = {0x41, 0xF6, 0xC0, 0x0A, 0x75, X, 0x8B, 0x56, 0x04, 0x48, 0x89, 0xF1, 0xE8, X, X, X, X, 0x89, 0xC3, 0x44, 0x0F, 0xB7, 0x76, 0x28};
constexpr size_t PARTS = 0x20, STATE = 4, USUAL = 8, PART = 0x0C, RULES = 0x18, BELOW = 0x28;
constexpr uint32_t HIDDEN = 2, HIDES = 0x0A;   // (either bit hides)

const uint8_t* g_display = nullptr; bool g_display_looked = false;
uint8_t* g_root = nullptr; uint32_t g_root_usual = 0; uint16_t g_root_rules = 0;   // (the root as it was, while it is hidden)

int32_t display(bool on)
{
    if (!g_display_looked && g_base) {
        g_display_looked = true; const uint8_t* p = nullptr; const uint8_t* q = nullptr;
        if (places(DISPLAY_RULES, &q) == 1 && places(DISPLAY_BELOW, &q) == 1 && places(DISPLAY, &p) == 1) g_display = target(p + 3);
    }
    if (!g_display) return -1;
    const auto* tree = at<const uint8_t*>(g_display, 0);
    auto* root = tree ? at<uint8_t*>(tree, PARTS) : nullptr;
    if (root != g_root) g_root = nullptr;   // (the game took the old one away)
    if (!root || at<uint32_t>(root, PART) != 0 || at<uint16_t>(root, BELOW) == 0) return 0;
    if (on) {
        if (g_root) { memcpy(root + USUAL, &g_root_usual, sizeof g_root_usual); memcpy(root + RULES, &g_root_rules, sizeof g_root_rules); }
        g_root = nullptr;
    } else {
        // (hidden by the game itself, as while its picture is black: the parts that draw are told only of a change, so ours has to be one.
        // +0 is the state a part last took on.)
        if (!g_root && ((at<uint32_t>(root, 0) | at<uint32_t>(root, STATE)) & HIDES) != 0) return 0;
        if (!g_root) { g_root = root; g_root_usual = at<uint32_t>(root, USUAL); g_root_rules = at<uint16_t>(root, RULES); }
        const uint16_t none = 0;
        memcpy(root + RULES, &none, sizeof none); memcpy(root + USUAL, &HIDDEN, sizeof HIDDEN);
    }
    return 1;
}
} // namespace

// All the game draws over the picture hidden, or as the game has it again. 1: done, 0: the game has not loaded it yet, -1: this game's
// code is not known. The game can load it anew, so it is asked each tick.
extern "C" int32_t ltl_display(int32_t on)
{
    GUARDED { return display(on != 0); }
    ON_FAULT { g_display = nullptr; g_root = nullptr; return -1; }
}

namespace {
// The order by which the game's scripts play a sound out of a bank of theirs (_AUDIO_SOUNDBANK_SOUND_PLAY). In a whole run of the
// benchmark one script alone gave it, the one that sends the text messages, and always for the same sound (25 Dec 2026: every order
// was written down). Known by its number: mov rax,[rsi]; mov rcx,the number; mov [rax],rcx, so far behind its start.
constexpr int BANK_SOUND[] = {0x48, 0x8B, 0x06, 0x48, 0xB9, 0xB2, 0x28, 0xC1, 0xB3, 0x43, 0xAB, 0xC3, 0x8E, 0x48, 0x89, 0x08};
constexpr size_t BANK_SOUND_AT = 0x9B;
constexpr uint8_t BANK_SOUND_START[] = {0x56, 0x48, 0x83, 0xEC, 0x30, 0x83, 0x79, 0x10, 0x00, 0x48, 0x89, 0xCE, 0x0F, 0x88};
// What the game itself plays for each message it shows, a help text or a text message: the message carries the sound (its bank at
// 3C, which one at 40), and where the script named none, the game puts a usual one in as it takes the message (vtable B0h). All of
// them pass this one place: count it, give it its number, that call, into the list to be shown.
constexpr int SHOW_MESSAGE[] = {0xB8, 0x01, 0x00, 0x00, 0x00, 0x48, 0x89, 0xF1, 0xF0, 0x0F, 0xC1, 0x87, 0x50, 0x14, 0x00, 0x00, 0xFF, 0xC0, 0x89, 0xC5, 0x89, 0x46, 0x30,
    0xE8, -1, -1, -1, -1, 0x48, 0x81, 0xC7, 0x18, 0x14, 0x00, 0x00};
constexpr size_t SHOW_MESSAGE_CALL = 23;

// Code and numbers of ours, near enough to the game's code to be reached from it. The numbers: how often the script's sound was not
// played, how often a message's own, and which that was last.
constexpr size_t PAGE = 0x1000; constexpr size_t MESSAGE_AT = 0x10;
uint8_t *g_bank_sound = nullptr, *g_show_message = nullptr, *g_ours = nullptr; bool g_bank_sound_looked = false;
uint8_t g_order_was[5], g_show_was[5];

uint8_t* near_pages(const uint8_t* to)
{
#if defined(_WIN32)
    constexpr uintptr_t STEP = 0x10000; const uintptr_t from = reinterpret_cast<uintptr_t>(to) & ~(STEP - 1);
    for (uintptr_t away = STEP; away < 0x70000000; away += STEP) {
        for (const uintptr_t p : {from - away, from + away}) {
            if (p < STEP || p > 0x7FFF00000000) continue;
            if (void* got = VirtualAlloc(reinterpret_cast<void*>(p), 2 * PAGE, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE)) return static_cast<uint8_t*>(got);
        }
    }
    return nullptr;
#else
    return ltl::near_pages(reinterpret_cast<uintptr_t>(to), g_base);
#endif
}

void lead(uint8_t* rel32, const uint8_t* to) { const int32_t by = int32_t(to - (rel32 + 4)); memcpy(rel32, &by, sizeof by); }

// The two pieces of code: one takes the script's order and only counts it, the other lets the game do its call and takes the sound
// out of the message (rsi) then.
bool write_ours(const uint8_t* near_to, const uint8_t* games_call)
{
    uint8_t* p = near_pages(near_to); if (!p) return false;
    const uint8_t order[] = {0xF0, 0xFF, 0x05, 0, 0, 0, 0, 0xC3};                       // lock inc [numbers]; ret
    memcpy(p, order, sizeof order); lead(p + 3, p + PAGE);
    uint8_t* m = p + MESSAGE_AT; const uint8_t message[] = {
        0x48, 0x83, 0xEC, 0x28, 0x48, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xD0,       // sub rsp,28h; mov rax,the game's; call rax
        0x48, 0x8B, 0x46, 0x3C, 0x48, 0x85, 0xC0, 0x74, 22,                           // mov rax,[rsi+3Ch]; test rax,rax; jz to the end
        0x48, 0x89, 0x05, 0, 0, 0, 0, 0x48, 0xC7, 0x46, 0x3C, 0, 0, 0, 0,             // mov [numbers+8],rax; mov qword [rsi+3Ch],0
        0xF0, 0xFF, 0x05, 0, 0, 0, 0,                                                 // lock inc [numbers+4]
        0x48, 0x83, 0xC4, 0x28, 0xC3};
    memcpy(m, message, sizeof message); memcpy(m + 6, &games_call, sizeof games_call);
    lead(m + 28, p + PAGE + 8); lead(m + 43, p + PAGE + 4);
#if defined(_WIN32)
    DWORD was = 0; const bool runs = VirtualProtect(p, PAGE, PAGE_EXECUTE_READ, &was) != 0; FlushInstructionCache(GetCurrentProcess(), p, PAGE);
#else
    const bool runs = ltl::near_runs(p);
#endif
    if (runs) g_ours = p;
    return runs;
}

// Five bytes of the game's code, a jump or a call, that lead to ours or are the game's own again. (Both are reached in a script's
// turn, as this is: nobody is in them.) A build that has put its own code there keeps it.
bool turn(uint8_t* code, const uint8_t (&was)[5], const uint8_t* ours, bool on)
{
    uint8_t mine[5] = {uint8_t(was[0] == 0xE8 ? 0xE8 : 0xE9)}; const int32_t by = int32_t(ours - (code + 5)); memcpy(mine + 1, &by, sizeof by);
    const uint8_t *want = on ? was : mine, *other = on ? mine : was;
    return memcmp(code, want, 5) == 0 || (memcmp(code, other, 5) == 0 && put_code(code, want, 5));
}

int32_t message_sounds(bool on)
{
    if (!g_bank_sound_looked && g_base) {
        g_bank_sound_looked = true; const uint8_t *p = nullptr, *show = nullptr;
        if (places(BANK_SOUND, &p) == 1 && memcmp(p - BANK_SOUND_AT, BANK_SOUND_START, sizeof BANK_SOUND_START) == 0
            && places(SHOW_MESSAGE, &show) == 1 && write_ours(show, target(show + SHOW_MESSAGE_CALL + 1))) {
            g_bank_sound = const_cast<uint8_t*>(p) - BANK_SOUND_AT; g_show_message = const_cast<uint8_t*>(show) + SHOW_MESSAGE_CALL;
            memcpy(g_order_was, g_bank_sound, 5); memcpy(g_show_was, g_show_message, 5);
        }
    }
    if (!g_bank_sound) return -1;
    const bool order = turn(g_bank_sound, g_order_was, g_ours, on), show = turn(g_show_message, g_show_was, g_ours + MESSAGE_AT, on);
    return order && show ? 1 : -1;
}
} // namespace

// What was not played since the game began: a script's sounds, the messages' own, and the bank and the name of the last of those.
extern "C" void ltl_message_sounds_kept(uint32_t (*out)[4])
{
    if (g_ours) memcpy(*out, g_ours + PAGE, sizeof *out); else memset(*out, 0, sizeof *out);
}

// The PC's own time of day, in seconds.
extern "C" int32_t ltl_time_of_day()
{
#if defined(_WIN32)
    SYSTEMTIME t; GetLocalTime(&t); return t.wHour * 3600 + t.wMinute * 60 + t.wSecond;
#else
    const time_t now = time(nullptr); tm t{}; localtime_r(&now, &t); return t.tm_hour * 3600 + t.tm_min * 60 + t.tm_sec;
#endif
}

// The sounds of messages silent, or as the game has them again. 1: done, -1: this game's code is not known.
extern "C" int32_t ltl_message_sounds(int32_t on)
{
    GUARDED { return message_sounds(on != 0); }
    ON_FAULT { g_bank_sound = nullptr; return -1; }
}

// What the game asks itself before it makes a person or a car: is there a place left in each of its lists that one of this kind needs?
// 0: yes; else which is full (3 people, 4 another as long, 2 and 6 to 16 of a person's parts, 5 cars, 20 to 33 of a car's), and an order
// then waits without a word. -1: not known here.
constexpr int ROOM[] = {0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x56, 0x57, 0x55, 0x53, 0x48, 0x83, 0xEC, 0x28, 0x44, 0x0F, 0xB7, 0x3A,
    0x8B, 0x42, 0x04, 0x8B, 0x6A, 0x08};
extern "C" int32_t ltl_room(int32_t kind)
{
    using RoomFn = MS uint8_t (*)(void* people, const void* what); static RoomFn ask = nullptr; static bool looked = false;
    constexpr uintptr_t ASK = 0x0184A330, PEOPLE_OF = 0x0AB56E30;   // (the first argument is known by its place, so in this one game only)
    if (!looked && g_base) { looked = true; const uint8_t* at = nullptr; if (places(ROOM, &at) == 1 && uintptr_t(at) == g_base + ASK) ask = reinterpret_cast<RoomFn>(at); }
    if (!ask) return -1;
    void* people = *reinterpret_cast<void**>(g_base + PEOPLE_OF); if (!people) return -1;
    alignas(8) uint8_t what[24] = {}; const uint16_t of = uint16_t(kind); const uint32_t two = 2, once = 1, parts = 0x3FFFFF;
    memcpy(what, &of, 2); memcpy(what + 4, &two, 4); memcpy(what + 8, &once, 4); what[13] = 1; memcpy(what + 20, &parts, 4);
    GUARDED { return ask(people, what); }
    ON_FAULT { ask = nullptr; return -1; }
}

// How many places of list 12 (a part of a full person's) are taken, how many there are, and the same of what scripts own, whether the add-on came before that list was made, and the same of two more lists, of the cars', of the full cars' and of what scripts want loaded (15 numbers). 1: known, 0: not. The way to it is this one
// game's: ltl_room says -1 in any other.
extern "C" int32_t ltl_parts(int32_t* out)
{
    using Taken = MS int32_t (*)(void*);
    if (ltl_room(1) < 0) return 0;
    GUARDED {
        const auto* people = *reinterpret_cast<const uint8_t* const*>(g_base + 0x0AB56E30);
        const auto* which = at<const uint8_t*>(at<const uint8_t*>(people, 0x40), 0xA0) + 0x2220;
        const auto* lists = at<const uint8_t*>(people, 0xF98); const int n = at<int16_t>(which, 0x134);
        const auto* list = at<const uint8_t*>(at<const uint8_t*>(lists, 0x10), 8) + 0x18 * n;
        const int32_t most = at<int32_t>(at<const uint8_t*>(lists, 8), 4 * n);
        out[0] = at<Taken>(list, 8)(at<void*>(list, 0)); out[1] = at<int32_t>(list, 0x10);
        if (most >= 0 && most < out[1]) out[1] = most;
        const auto* owned = *reinterpret_cast<const uint8_t* const*>(g_base + 0x07BC4FD8);
        out[2] = at<int32_t>(owned, 0x10); out[3] = at<int32_t>(owned, 0x0C); out[4] = g_early;
        // (two more the game uses for each thing a script owns, one for each car a script has or takes away, and one for each car of the full
        // kind, and one for each thing scripts want loaded; full, they stop the game too)
        const uint32_t more[] = {0x07445E88, 0x08FE1088, 0x0800A290, 0x08FE0848, 0x09E24D78};
        for (int i = 0; i < 5; ++i) {
            const auto* also = *reinterpret_cast<const uint8_t* const*>(g_base + more[i]);
            out[5 + 2 * i] = also ? at<int32_t>(also, 0x10) : 0; out[6 + 2 * i] = also ? at<int32_t>(also, 0x0C) : 0;
        }
        return 1;
    } ON_FAULT { return 0; }
}

// The game makes its own people and cars of a simple kind, which needs a place in few of its lists. An order of a script is always for the
// full kind: of those there is room for about 150 people and 190 cars, and the next wait without a word. The kind stands in the game's
// code as a number, once in each of its three ways to order: here are the bytes round it, and where in them it is.
constexpr int PERSON_DRESSED[] = {0x66, 0xC7, 0x06, 0x01, 0x00, 0xC7, 0x46, 0x04, 0x07, 0x00, 0x00, 0x00, 0xC6, 0x46, 0x08, 0x06};
constexpr int PERSON_PLAIN[] = {0x66, 0x41, 0xC7, 0x06, 0x01, 0x00, 0x41, 0xC7, 0x46, 0x04, 0x07, 0x00, 0x00, 0x00, 0x41, 0xC6, 0x46, 0x08, 0x06};
constexpr int CAR_ORDER[] = {0x48, 0xB8, 0x05, 0x00, 0x00, 0x00, 0x07, 0x00, 0x00, 0x00, 0x48, 0x89, 0x86, 0x34, 0x06, 0x00, 0x00,
    0x66, 0xC7, 0x86, 0x44, 0x06, 0x00, 0x00, 0x06, 0x00};
struct Order { uint8_t* it; uint8_t was, ours; bool simple; };

// on: what is ordered from now on is of the simple kind; off: as the game has it. To be put back right after the orders:
// the game's own scripts order too. Which of the places this game has: people dressed 1, people 2, cars 4.
extern "C" int32_t ltl_simple(int32_t on)
{
    static Order orders[3] = {}; static bool looked = false;
    if (!looked && g_base) {
        looked = true; const uint8_t* at = nullptr;
        if (places(PERSON_DRESSED, &at) == 1) orders[0] = {const_cast<uint8_t*>(at) + 3, 1, 5, false};
        if (places(PERSON_PLAIN, &at) == 1) orders[1] = {const_cast<uint8_t*>(at) + 4, 1, 5, false};
        if (places(CAR_ORDER, &at) == 1) orders[2] = {const_cast<uint8_t*>(at) + 24, 6, 9, false};
    }
    int32_t known = 0;
    for (int i = 0; i < 3; ++i) {
        Order& order = orders[i]; if (!order.it) continue;
        // (each by itself: one that could not be written is tried again the next time, or the game's own orders would stay of our kind)
        if (order.simple != (on != 0)) { if (!put_code(order.it, on ? &order.ours : &order.was, 1)) continue; order.simple = on != 0; }
        known |= 1 << i;
    }
    return known;
}

// Where the game's hold on the task that makes a person is written (16 bytes, all 0: none): the next place of 2048. A place that is
// not empty is the oldest hold: it is to be given back before the place is used again. The game has 4096 holds in all and stops when
// they are used up: it did (0x80000003 at its rva 0x381A277), when the add-on had taken 3169 and given back none. 2048 orders are
// far more than are ever on their way at once, so the oldest task is long done.
extern "C" uint64_t* ltl_task_holder()
{
    alignas(16) static uint64_t places[2048][2]; static uint32_t next = 0;
    return places[next++ % 2048];
}

// A person who is at an activity (sits, lies, leans ...) from the moment the game has made it, as the game's own people at a scenario
// point are. Telling a simple person to later does not work: a script's task goes into a part simple people have not got. But the
// game's order for a person has places for an activity, and where the game makes its own people from such an order it fills them in.
// The same is done here with the next order of ours, on its way from CREATE_PED to the game's list of orders.
namespace {
// Where CREATE_PED hands its order on: mov [rcx+10h],r11; mov [rcx+18h],r10; vzeroupper; call (r9: the order); mov [rsp+48h],eax; ...
constexpr int ORDER_ON[] = {0x4C, 0x89, 0x59, 0x10, 0x4C, 0x89, 0x51, 0x18, 0xC5, 0xF8, 0x77, 0xE8, X, X, X, X, 0x89, 0x44, 0x24, 0x48, 0x83, 0xF8, 0xFF, 0x0F, 0x84};
constexpr size_t ORDER_ON_CALL = 11;
// Where the game fills in an order (r14) of its own: what it is for = 3, which activity, which point; ...; there is one = 1, its flags =
// 140h (it has begun already), 0; and the call that picks the clip for this person: 0 when none fits. It tells where all these are.
constexpr int ORDER_FILLED[] = {0x4C, 0x89, 0xF1, 0x41, 0xC7, 0x46, 0x04, 0x03, 0x00, 0x00, 0x00, 0x66, 0x41, 0x89, 0xBE, 0x18, 0x01, 0x00, 0x00,
    0x41, 0x89, 0x86, 0x28, 0x01, 0x00, 0x00, 0xE8, X, X, X, X, 0xC4, 0xC1, 0x7A, 0x58, 0x46, 0x48, 0x4C, 0x89, 0xF1, 0xC4, 0xC1, 0x7A, 0x11, 0x46, 0x48,
    0x41, 0xC6, 0x46, 0x65, 0x01, 0x49, 0xC7, 0x86, 0x20, 0x01, 0x00, 0x00, 0x40, 0x01, 0x00, 0x00, 0x41, 0xC6, 0x46, 0x6C, 0x00, 0xE8};
constexpr size_t ORDER_FILLED_FIT = 67;
// CREATE_SCENARIO_POINT_HASH: an activity's name -> its number (0: none); then its table of points, and an id -> the point.
constexpr int ACTIVITY_OF[] = {0x44, 0x89, 0xC9, 0x44, 0x89, 0xCB, 0x4C, 0x89, 0xC7, 0xE8, X, X, X, X, 0x66, 0x85, 0xC0, 0x74, 0x23, 0xC4, 0xE2, 0x79, 0x17, 0xF6, 0x74, 0x29,
    0x48, 0x8B, 0x05, X, X, X, X, 0xC4, 0xC1, 0xF9, 0x7E, 0xF0, 0x8B, 0x08, 0x48, 0x8B, 0x50, 0x08, 0xE8, X, X, X, X, 0x48, 0x85, 0xC0};
// The game's list of all points, where a point's number in an order comes from: mov [rsi+120h],rax; mov rcx,[the list]; sub rbx,[rcx]; ...
constexpr int POINT_LIST[] = {0x48, 0x89, 0x86, 0x20, 0x01, 0x00, 0x00, 0x48, 0x8B, 0x0D, X, X, X, X, 0x48, 0x2B, 0x19, 0x44, 0x8B, 0x41, 0x08, 0x48, 0x89, 0xD8, 0x49, 0xF7, 0xF0,
    0x48, 0x8B, 0x49, 0x28, 0xBA, 0x00, 0x00, 0xFE, 0xFF, 0x25, 0xFF, 0xFF, 0x01, 0x00, 0x23, 0x14, 0x81};
constexpr size_t FOR_WHAT = 0x04, HAS_ACTIVITY = 0x65, AT_REST = 0x6C, BY_CHANCE = 0x78, CLIPS = 0x10C, ACTIVITY = 0x118, ACTIVITY_FLAGS = 0x120, POINT = 0x128,
    CLIP = 0x12C;
// Where the game orders somebody of its own into a vehicle: what for = 5, its two marks and one more, the vehicle (its number in the list
// of vehicles) and the seat. The one it makes sits there from the first moment on, posed for the seat. The set of parts for that is asked
// for by name, in the order's list of such sets (how many, then the names).
constexpr size_t SETS = 0xA8, IN_MARKS = 0x68, IN_MARK = 0x7C, IN_VEHICLE = 0x164, IN_SEAT = 0x168, ORDER_USED = 0x16C;
constexpr uint32_t SEAT_SET = 0x89ED2162u, MOST_SETS = 16;
constexpr uint16_t SIMPLE = 5;

using FitFn = MS uint8_t (*)(uint8_t* order);
using ActivityFn = MS uint32_t (*)(uint32_t name);
using PointFn = MS const uint8_t* (*)(uint32_t size, const void* table, uint64_t id);
struct AtActivity {
    uint8_t* call = nullptr; const uint8_t* ours = nullptr; int32_t was = 0;
    FitFn fit = nullptr; ActivityFn activity_of = nullptr; PointFn point_of = nullptr; const uint8_t *points = nullptr, *list = nullptr;
    std::thread::id by; bool waits = false; int32_t came = -1; uint32_t activity = 0, chance = 0, point = 0;   // (the next order)
    bool sits = false; uint32_t vehicle = 0; int32_t seat = 0;   // (or it is for one in a vehicle)
};
AtActivity g_at; bool g_at_looked = false;

template <class T> void put(uint8_t* p, size_t offset, T v) { memcpy(p + offset, &v, sizeof v); }

// In between: every order of CREATE_PED while one of ours is awaited comes by here.
bool filled(uint8_t* order)
{
    if (g_at.sits) {
        const uint32_t sets = at<uint32_t>(order, SETS); if (sets >= MOST_SETS) return false;
        put<uint32_t>(order, SETS + 4 + sets * 4, SEAT_SET); put<uint32_t>(order, SETS, sets + 1);
        put<uint32_t>(order, FOR_WHAT, 5); put<uint16_t>(order, IN_MARKS, 0x101); put<uint32_t>(order, IN_MARK, 1);
        put<uint32_t>(order, IN_VEHICLE, g_at.vehicle); put<int32_t>(order, IN_SEAT, g_at.seat);
        return true;
    }
    put<uint32_t>(order, FOR_WHAT, 3); put<uint8_t>(order, HAS_ACTIVITY, 1); put<uint8_t>(order, AT_REST, 0); put<uint32_t>(order, BY_CHANCE, g_at.chance & 0x7FFF);
    put<uint16_t>(order, ACTIVITY, uint16_t(g_at.activity)); put<uint64_t>(order, ACTIVITY_FLAGS, 0x140); put<uint32_t>(order, POINT, g_at.point);
    return g_at.fit(order) != 0;
}
bool filled_guarded(uint8_t* order)
{
    GUARDED { return filled(order); }
    ON_FAULT { return false; }
}
MS void order_passes(uint8_t* order)
{
    if (std::this_thread::get_id() != g_at.by || !g_at.waits) return;
    g_at.waits = false; g_at.came = 0;
    if (at<uint16_t>(order, 0) != SIMPLE) return;
    uint8_t before[ORDER_USED]; memcpy(before, order, sizeof before);
    if (filled_guarded(order)) { g_at.came = 1; return; }
    for (const auto& [from, size] : {std::pair<size_t, size_t>{FOR_WHAT, 4}, {0x50, 4}, {HAS_ACTIVITY, 1}, {AT_REST, 1}, {BY_CHANCE, 4}, {CLIPS, 4}, {ACTIVITY, 2}, {ACTIVITY_FLAGS, 8}, {POINT, 4}, {CLIP, 4}})
        memcpy(order + from, before + from, size);
}

// rcx, rdx, r8, r9 and xmm0 to 3 kept; ours called with r9; then on to the game's own, which finds the stack as the caller left it.
// `first`: ours gets the first two (rcx, rdx) as they are instead, and where the others are kept: r9 at +68h, r8 at +70h, who called at +88h.
const uint8_t* between(const uint8_t* near_to, const uint8_t* games, const void* ours, bool first = false)
{
    uint8_t* p = near_pages(near_to); if (!p) return nullptr;
    uint8_t code[] = {
        0x51, 0x52, 0x41, 0x50, 0x41, 0x51, 0x48, 0x83, 0xEC, 0x68,                                            // push rcx, rdx, r8, r9; sub rsp,68h
        0x0F, 0x11, 0x44, 0x24, 0x20, 0x0F, 0x11, 0x4C, 0x24, 0x30, 0x0F, 0x11, 0x54, 0x24, 0x40, 0x0F, 0x11, 0x5C, 0x24, 0x50,
        0x4C, 0x89, 0xC9, 0x48, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xD0,                                      // mov rcx,r9; mov rax,ours; call rax
        0x0F, 0x10, 0x44, 0x24, 0x20, 0x0F, 0x10, 0x4C, 0x24, 0x30, 0x0F, 0x10, 0x54, 0x24, 0x40, 0x0F, 0x10, 0x5C, 0x24, 0x50,
        0x48, 0x83, 0xC4, 0x68, 0x41, 0x59, 0x41, 0x58, 0x5A, 0x59,                                            // add rsp,68h; pop r9, r8, rdx, rcx
        0x48, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xE0};                                                       // mov rax,the game's; jmp rax
    if (first) { const uint8_t kept[] = {0x49, 0x89, 0xE0}; memcpy(code + 30, kept, 3); }   // mov r8,rsp
    memcpy(code + 35, &ours, 8); memcpy(code + 77, &games, 8);
    memcpy(p, code, sizeof code);
#if defined(_WIN32)
    DWORD was = 0; const bool runs = VirtualProtect(p, PAGE, PAGE_EXECUTE_READ, &was) != 0; FlushInstructionCache(GetCurrentProcess(), p, PAGE);
#else
    const bool runs = ltl::near_runs(p);
#endif
    return runs ? p : nullptr;
}

// The call led to ours or to the game's own again. Only its four bytes are written, in one go: they do not cross 8 bytes (looked at
// below), so another thread that comes by meets the one or the other.
bool lead_call(uint8_t* call, const uint8_t* to, int32_t was, bool to_ours)
{
    const int32_t ours = int32_t(to - (call + 5)), want = to_ours ? ours : was, other = to_ours ? was : ours;
    const int32_t now = at<int32_t>(call, 1);
    if (now == want) return true;
    if (now != other) return false;   // (a build's own code)
#if defined(_WIN32)
    DWORD before = 0; uint8_t* it = call + 1;
    if (!VirtualProtect(it, 4, PAGE_EXECUTE_READWRITE, &before)) return false;
    InterlockedExchange(reinterpret_cast<volatile LONG*>(it), LONG(want)); VirtualProtect(it, 4, before, &before);
    FlushInstructionCache(GetCurrentProcess(), it, 4);
    return true;
#else
    return put_code(call + 1, reinterpret_cast<const uint8_t*>(&want), 4);
#endif
}
bool lead_order(bool to_ours) { return lead_call(g_at.call, g_at.ours, g_at.was, to_ours); }

void look_for_orders()
{
    const uint8_t *on = nullptr, *fill = nullptr, *name = nullptr, *list = nullptr;
    if (places(ORDER_ON, &on) != 1 || places(ORDER_FILLED, &fill) != 1 || places(ACTIVITY_OF, &name) != 1 || places(POINT_LIST, &list) != 1) return;
    on += ORDER_ON_CALL; const uintptr_t in8 = reinterpret_cast<uintptr_t>(on + 1) & 7; if (in8 > 4) return;
    g_at.fit = reinterpret_cast<FitFn>(target(fill + ORDER_FILLED_FIT + 1)); g_at.activity_of = reinterpret_cast<ActivityFn>(target(name + 10));
    g_at.points = target(name + 29); g_at.point_of = reinterpret_cast<PointFn>(target(name + 45)); g_at.list = target(list + 10);
    g_at.was = at<int32_t>(on, 1); g_at.ours = between(on, target(on + 1), reinterpret_cast<const void*>(&order_passes));
    if (g_at.ours) g_at.call = const_cast<uint8_t*>(on);
}

int32_t person_at(uint32_t activity, uint32_t random, uint64_t id)
{
    if (!g_at_looked && g_base) { g_at_looked = true; look_for_orders(); }
    if (!g_at.call) return -1;
    const uint32_t number = g_at.activity_of(activity) & 0xFFFF;
    const auto* table = at<const uint8_t*>(g_at.points, 0); const auto* list = at<const Pool*>(g_at.list, 0);
    if (!number || !table || !list || !id) return 0;
    const uint8_t* point = g_at.point_of(at<uint32_t>(table, 0), at<const void*>(table, 8), id);
    if (!point || point < list->first || !list->stride) return 0;
    const size_t n = size_t(point - list->first) / list->stride;
    if (n >= list->capacity || list->first + n * list->stride != point) return 0;   // (not one of the list's)
    g_at.sits = false; g_at.activity = number; g_at.chance = random; g_at.point = uint32_t(n) | (0xFFFE0000u & list->flags[n]);
    g_at.by = std::this_thread::get_id(); g_at.came = -1; g_at.waits = true;
    if (lead_order(true)) return 1;
    g_at.waits = false; return -1;
}

int32_t person_in(const uint64_t (*vehicle)[2], int32_t seat)
{
    if (!g_at_looked && g_base) { g_at_looked = true; look_for_orders(); }
    if (!g_at.call) return -1;
    uint8_t* place = nullptr; const int32_t found = places_of(vehicle, 1, &place);
    if (found < 0) return -1;
    if (found != 1 || seat < 0 || seat > 15) return 0;
    const Pool* list = *g_game.pool; const size_t n = size_t(place - list->first) / list->stride;
    if (place < list->first || n >= list->capacity || list->first + n * list->stride != place) return 0;
    g_at.sits = true; g_at.vehicle = uint32_t(n) | (0xFFFE0000u & list->flags[n]); g_at.seat = seat;
    g_at.by = std::this_thread::get_id(); g_at.came = -1; g_at.waits = true;
    if (lead_order(true)) return 1;
    g_at.waits = false; return -1;
}
} // namespace

// The next order of this thread for a simple person is for one in `vehicle`, on `seat` (0: the driver's, as the game counts within: one more
// than a script does). Called as ltl_person_at is, and followed by ltl_person_at_done. 1: ready, 0: no such vehicle, -1: this game's code is not.
extern "C" int32_t ltl_person_in(const uint64_t* vehicle, int32_t seat)
{
    g_at.waits = false; g_at.came = -1;
    if (!vehicle) return 0;
    GUARDED { return person_in(reinterpret_cast<const uint64_t (*)[2]>(vehicle), seat); }
    ON_FAULT { g_at.waits = false; return -1; }
}

// The next order of this thread for a simple person is for one at `activity` (its name's hash) at `point` (the id CREATE_SCENARIO_POINT_HASH
// gave). To be called right before the order, and ltl_person_at_done right after it, whatever this says. 1: ready, 0: the activity or the
// point is not known, -1: this game's code is not.
extern "C" int32_t ltl_person_at(uint32_t activity, uint32_t random, const uint64_t* point)
{
    g_at.waits = false; g_at.came = -1;
    if (!point) return 0;
    GUARDED { return person_at(activity, random, point[0]); }
    ON_FAULT { g_at.waits = false; return -1; }
}

// 1: the order was changed so, 0: no clip fits this person (or it was not a simple one) and it went as it was, -1: no order came by.
extern "C" int32_t ltl_person_at_done()
{
    g_at.waits = false;
    if (g_at.call) lead_order(false);
    return g_at.came;
}

// Which of an activity's poses somebody takes is drawn from the main generator of chance, and each frame draws from that. All calls of the
// function that picks one for the full kind (e3ba50: is the pose still right; e410c1: they begin; three more) are led by ours: it sets the generator
// from the person's own number, the activity and the time (ten seconds each, that they do not keep one for ever). So the game picks as
// it does, by its own rules and strengths, and the same in each run. (The simple kind get their number with the order.)
namespace {
constexpr int PICKS_AGAIN[] = {0x45, 0x31, 0xC9, 0x4D, 0x89, 0xE0, 0x41, 0xC7, 0x04, 0x24, 0xFF, 0xFF, 0xFF, 0xFF, 0xE8, X, X, X, X, 0x41, 0x8B, 0x2C, 0x24, 0x41, 0xBF, 0xFF, 0xFF, 0xFF, 0xFF};
constexpr int PICKS_FIRST[] = {0x45, 0x31, 0xC9, 0x41, 0xC7, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xE8, X, X, X, X, 0x84, 0xC0, 0x74, X, 0x48, 0x89, 0x3E, 0x48, 0x8D, 0x0D};
// Where that function asks who is within 2.5 m, to leave out the poses of those at the same activity (b9eaee).
constexpr int PICKS_NEAR[] = {0x48, 0x89, 0x44, 0x24, 0x28, 0xC6, 0x44, 0x24, 0x38, 0x01, 0xC7, 0x44, 0x24, 0x20, 0x04, 0x00, 0x00, 0x00, 0xC5, 0xF8, 0x29, 0x02, 0xE8, X, X, X, X, 0x85, 0xC0, 0x0F, 0x8F};
// Its one draw of chance (b9e938): the sum of all strengths into xmm1; call.
constexpr int PICKS_DRAW[] = {0xC4, 0xC1, 0x7A, 0x10, 0x8F, 0x04, 0x04, 0x00, 0x00, 0xE8, X, X, X, X, 0x48, 0x8B, 0x44, 0x24, 0x70};
constexpr size_t DRAW_CALL = 9, NEAR_CALL = 22, PICKER_SIZE = 0x600, FOURTH = 0x68, CALLER = 0x88;
constexpr size_t AGAIN_CALL = 14, FIRST_CALL = 10, WHO = 0x20;   // (WHO: the person, in what the function is given)
constexpr int PICKS = 8;
uint8_t* g_picks[PICKS] = {}; int32_t g_picks_was[PICKS] = {}; int g_picks_n = 0; std::atomic<int32_t> g_picks_set{0}, g_picks_not{0};
uint8_t* g_near_call = nullptr; int32_t g_near_was = 0; const uint8_t* g_near_ours = nullptr;
using DrawFn = MS float (*)(float from, float to);
uint8_t* g_draw_call = nullptr; int32_t g_draw_was = 0; const uint8_t* g_draw_ours = nullptr; DrawFn g_draw = nullptr;
constexpr uint32_t TOLD = 64; std::atomic<uint32_t> g_told_n{0}; int32_t g_told_picks[TOLD][6] = {};
struct Drawn { float part = 0.0f; bool ready = false; int32_t* told = nullptr; }; thread_local Drawn t_drawn; const uint8_t* g_picks_ours = nullptr; bool g_picks_looked = false;

uint32_t pick_number(uint16_t own, uint32_t name, uint32_t seconds, bool timed)
{
    const uint32_t part = timed ? 1 + (seconds + own % 10) / 10 : 0;
    return (own + 1u) * 0x9E3779B1u ^ name ^ part * 0x85EBCA77u;
}

int32_t* tell_pick(int32_t who, uint32_t name, int32_t of, uint32_t part, const uint8_t* kept)
{
    const int32_t told[6] = {who, int32_t(name), of, int32_t(part), int32_t(at<uintptr_t>(kept, CALLER) - g_base), 0};
    return static_cast<int32_t*>(memcpy(g_told_picks[g_told_n++ % TOLD], told, sizeof told));
}

// Nobody is close by, as far as a pick goes, and the picks of the same frame (its fourth argument) don't count: both name the person
// themselves too. A second pick left out the pose of the first, and how often the game picks is chance. (No two of ours at the same
// activity are within 4 m, so nobody stands like their neighbor for it.)
MS int32_t nobody_near() { return 0; }
MS void nothing(const uint8_t*) {}

// The draw itself. The game's goes by one generator for all its threads, so what is put into it may be drawn by another before the pick
// gets there (a deck in six, two people of it). A pick set by ours has its own number, held for its thread.
MS float own_draw(float from, float to)
{
    if (!t_drawn.ready) return g_draw(from, to);
    t_drawn.ready = false; if (t_drawn.told) *t_drawn.told = int32_t(to * 1000.0f);
    return from + (to - from) * t_drawn.part;
}

MS void pose_picked(const uint8_t* about, const uint8_t* poses, uint8_t* kept)
{
    t_drawn.ready = false;
    GUARDED {
        const uint8_t* person = at<const uint8_t*>(about, WHO); uint8_t* main = g_chance[0]; const int32_t of = poses ? at<uint16_t>(poses, 0x10) : 0;
        const int32_t why = !main || !g_same ? 1 : !person ? 2 : person[0x30] != 3 ? 3 : at<uint16_t>(person, OWN_NUMBER) > 0x7FFF ? 4 : !of ? 5 : 0;
        if (why) { ++g_picks_not; tell_pick(-why, 0, of, 0, kept); return; }
        const uint8_t* first = at<const uint8_t*>(at<const uint8_t*>(poses, 8), 0); const uint32_t name = first ? at<uint32_t>(first, 0) : 0;
        const uint32_t seconds = g_timed && g_game_clock ? (at<uint32_t>(g_game_clock, 0) - g_timed_from) / 1000 : 0; const uint16_t who = at<uint16_t>(person, OWN_NUMBER);
        const uint64_t own = seeded(pick_number(who, name, seconds, g_timed));
        memcpy(main, &own, sizeof own); kept[FOURTH] = 0; ++g_picks_set;
        const uint32_t drawn = uint32_t(own) * 0x5CDCFAA7u + uint32_t(own >> 32);   // (as the game draws, to 15 bits)
        t_drawn = {float(drawn & 0x7FFF) / 32768.0f, true, tell_pick(who, name, of, g_timed ? 1 + seconds : 0, kept) + 5};
    }
    ON_FAULT { ++g_picks_not; }
}

// Every call of `what` in the game's code, up to `most` written down: how many there are.
int calls_of(const uint8_t* what, const uint8_t** out, int most)
{
    const auto* base = reinterpret_cast<const uint8_t*>(g_base); const auto* pe = base + at<uint32_t>(base, 0x3C);
    const auto* section = pe + 24 + at<uint16_t>(pe, 20); int n = 0;
    for (int s = at<uint16_t>(pe, 6); s > 0; --s, section += 40) {
        if (!(at<uint32_t>(section, 36) & 0x20000000u) || at<uint32_t>(section, 8) < 5) continue;
        const uint8_t* p = base + at<uint32_t>(section, 12); const uint8_t* last = p + at<uint32_t>(section, 8) - 5;
        for (; p <= last && (p = static_cast<const uint8_t*>(memchr(p, 0xE8, size_t(last - p) + 1))); ++p)
            if (target(p + 1) == what) { if (n < most) out[n] = p; ++n; }
    }
    return n;
}

// The two known calls say which function it is. All its calls are led, or none: one person of the full kind got their pose by a third
// (rva b9c2c0's, as they come to an activity), so two runs could still differ (29 Dec 2026).
void look_for_picks()
{
    const uint8_t *again = nullptr, *first = nullptr, *near_by = nullptr, *draw = nullptr;
    if (places(PICKS_AGAIN, &again) != 1 || places(PICKS_FIRST, &first) != 1 || places(PICKS_NEAR, &near_by) != 1 || places(PICKS_DRAW, &draw) != 1) return;
    again += AGAIN_CALL; first += FIRST_CALL;
    const uint8_t* picker = target(again + 1); if (picker != target(first + 1)) return;
    near_by += NEAR_CALL; draw += DRAW_CALL;
    for (const uint8_t* p : {near_by, draw}) if (p < picker || p >= picker + PICKER_SIZE || (reinterpret_cast<uintptr_t>(p + 1) & 63) > 60) return;
    const uint8_t* all[PICKS] = {}; const int n = calls_of(picker, all, PICKS); if (n > PICKS) return;
    for (int i = 0; i < n; ++i) if ((reinterpret_cast<uintptr_t>(all[i] + 1) & 63) > 60) return;   // (written in one go: within one line of 64)
    g_near_ours = between(near_by, reinterpret_cast<const uint8_t*>(&nobody_near), reinterpret_cast<const void*>(&nothing)); if (!g_near_ours) return;
    g_draw = reinterpret_cast<DrawFn>(target(draw + 1)); g_draw_ours = between(draw, reinterpret_cast<const uint8_t*>(&own_draw), reinterpret_cast<const void*>(&nothing)); if (!g_draw_ours) return;
    g_draw_call = const_cast<uint8_t*>(draw); g_draw_was = at<int32_t>(draw, 1);
    g_near_call = const_cast<uint8_t*>(near_by); g_near_was = at<int32_t>(near_by, 1);
    g_picks_ours = between(again, target(again + 1), reinterpret_cast<const void*>(&pose_picked), true); if (!g_picks_ours) return;
    for (int i = 0; i < n; ++i) { g_picks_was[i] = at<int32_t>(all[i], 1); g_picks[i] = const_cast<uint8_t*>(all[i]); }
    g_picks_n = n;
}

bool picks(bool on)
{
    if (!g_picks_looked && g_base) { g_picks_looked = true; look_for_picks(); }
    if (!g_picks_ours) return false;
    bool all = lead_call(g_near_call, g_near_ours, g_near_was, on); all &= lead_call(g_draw_call, g_draw_ours, g_draw_was, on);
    for (int i = 0; i < g_picks_n; ++i) all &= lead_call(g_picks[i], g_picks_ours, g_picks_was[i], on);
    if (on && !all) { lead_call(g_near_call, g_near_ours, g_near_was, false); lead_call(g_draw_call, g_draw_ours, g_draw_was, false); for (int i = 0; i < g_picks_n; ++i) lead_call(g_picks[i], g_picks_ours, g_picks_was[i], false); }
    return all;
}
} // namespace

// The poses at activities the same in every run (1) or by chance as the game has them (0). 1: done, 0: this game's way to them is not known.
extern "C" int32_t ltl_poses(int32_t on)
{
    GUARDED { return picks(on && !(g_left & 32)) ? 1 : 0; }
    ON_FAULT { return 0; }
}

// For our own tests: the calls that are led, the picks set by us since the start, and those left to chance. Behind them the picks since the
// last time asked, 64 at most, six numbers each: whose (their own number; below 0: why it was left to chance), the activity's first pose, how
// many it has, the second of the timing it was in and 1 (0: before it), where in the game it was asked from, and a thousand times the strengths of all it could choose from. How many of those.
extern "C" int32_t ltl_poses_told(int32_t* out)
{
    static uint32_t before = 0;
    out[0] = g_picks_n; out[1] = g_picks_set; out[2] = g_picks_not;
    const uint32_t now = g_told_n; if (now - before > TOLD) before = now - TOLD;
    int32_t n = 0; for (; before != now; ++before) memcpy(out + 3 + 6 * n++, g_told_picks[before % TOLD], sizeof g_told_picks[0]);
    return n;
}

// The game keeps its activity places in a tree whose entries come from one list, and takes a lock of its own (875e4d0) wherever it changes
// them, but for one way: a place that a script makes (33e4754 calls 5344470). Its thread that loads the world adds places at any time, and we
// make hundreds: both took the same free entry, and the game closed (30 Dec 2026, 1377f6, two threads at once). That call goes through the lock.
namespace {
constexpr int PLACE_MADE[] = {0x44, 0x89, 0xC5, 0x49, 0x89, 0xCE, 0xC5, 0xF8, 0x29, 0x02, 0xE8, X, X, X, X, 0x48, 0x85, 0xC0, 0x0F, 0x84};
// How the game does it elsewhere (111b81b): lea r15,[the lock]; take it; add; give it back.
constexpr int PLACE_ADDED[] = {0x4C, 0x8D, 0x3D, X, X, X, X, 0x4C, 0x8D, 0x74, 0x24, 0x40, 0x4C, 0x89, 0xF9, 0xC4, 0xC1, 0x78, 0x29, 0x0E, 0xC4, 0xC1, 0x78, 0x29, 0x46, 0x10,
    0xE8, X, X, X, X, 0x48, 0x8B, 0x4B, 0x38, 0x4C, 0x89, 0xF2, 0x49, 0x89, 0xF8, 0xE8, X, X, X, X, 0x4C, 0x89, 0xF9, 0x48, 0x89, 0xC7, 0xE8, X, X, X, X};
constexpr size_t MADE_CALL = 10, TAKEN = 0x1B, GIVEN_BACK = 0x35;
using PlaceFn = MS void* (*)(void* all, const void* where);
struct Guarded { uint8_t* call = nullptr; int32_t was = 0; const uint8_t* ours = nullptr; PlaceFn made = nullptr; LockFn take = nullptr, give = nullptr; void* lock = nullptr; bool looked = false; } g_guarded;

MS void* place_made(void* all, const void* where)
{
    g_guarded.take(g_guarded.lock); void* it = g_guarded.made(all, where); g_guarded.give(g_guarded.lock);
    return it;
}

void look_for_places()
{
    const uint8_t *made = nullptr, *added = nullptr;
    if (places(PLACE_MADE, &made) != 1 || places(PLACE_ADDED, &added) != 1) return;
    made += MADE_CALL; if ((reinterpret_cast<uintptr_t>(made + 1) & 63) > 60) return;   // (written in one go: within one line of 64)
    g_guarded.lock = const_cast<uint8_t*>(target(added + 3)); g_guarded.take = reinterpret_cast<LockFn>(target(added + TAKEN));
    g_guarded.give = reinterpret_cast<LockFn>(target(added + GIVEN_BACK)); g_guarded.made = reinterpret_cast<PlaceFn>(target(made + 1));
    g_guarded.was = at<int32_t>(made, 1);
    g_guarded.ours = between(made, reinterpret_cast<const uint8_t*>(&place_made), reinterpret_cast<const void*>(&nothing));
    if (g_guarded.ours) g_guarded.call = const_cast<uint8_t*>(made);
}
} // namespace

// Places that scripts make go through the game's lock (1) or as the game has it (0). 1: done, 0: this game's way to it is not known.
extern "C" int32_t ltl_places_guarded(int32_t on)
{
    GUARDED {
        if (!g_guarded.looked && g_base) { g_guarded.looked = true; look_for_places(); }
        return g_guarded.call && lead_call(g_guarded.call, g_guarded.ours, g_guarded.was, on != 0) ? 1 : 0;
    }
    ON_FAULT { return 0; }
}

// Gaps in the game: it fetches a part of somebody and uses it without looking whether they have one, as it does look elsewhere. Those of
// the simple kind lack some, so with ours there it met one now and then, and closed (all on 25 Dec 2026, rvas of Hustler 5):
//   213B94B, twice: a script of its own marks a vehicle (_PROCESS_VEHICLE_DUMMY_CONVERSION), part 6
//   3D0374C: a vehicle is moved on, part 6 (a few lines before, the same code does look)
//   383321A: somebody is put into the world, part 2 (what it holds may be missing, and then nothing is done)
//   52F6E2E: a vehicle gets wet, part 15h (it is ordered there, but may be refused): the rules for it are asked with nothing in hand
// So each call that fetches the part there is led by here for good, and where there is no part, an empty record is handed out.
namespace {
using PartOfFn = MS uint8_t* (*)(uint32_t number);
constexpr int GAPS = 4;
PartOfFn g_part_of[GAPS] = {}; using RuleFn = MS uint8_t (*)(void* asked); RuleFn g_rule = nullptr; bool g_gaps_looked = false; int32_t g_gaps_led = 0;
std::atomic<int32_t> g_no_part[GAPS];
alignas(16) uint8_t g_spare_part[GAPS][256] = {};

template <int GAP> MS uint8_t* part_or_spare(uint32_t number)
{
    if (uint8_t* part = g_part_of[GAP](number)) return part;
    ++g_no_part[GAP];
    return g_spare_part[GAP];
}

// Whether a rule fits a vehicle; its part 15h stands at +20h of what is asked. Without one none fits, which is an answer the game knows.
MS uint8_t rule_or_none(void* asked)
{
    if (static_cast<void**>(asked)[4]) return g_rule(asked);
    ++g_no_part[3];
    return 0;
}

// mov ecx,[rax+9Ch]; call (its number -> its part 6); test bl,bl; je; lock or dword ptr [rax+10h],100h
constexpr int MARKS_PART[] = {0x8B, 0x88, 0x9C, 0x00, 0x00, 0x00, 0xE8, X, X, X, X, 0x84, 0xDB, 0x74, 0x0E, 0xF0, 0x81, 0x48, 0x10, 0x00, 0x01, 0x00, 0x00};
// mov al,[rax+7E8h]; not al; test al,3; je; mov ecx,ebx; call (its number -> its part 6); test byte ptr [rax+28h],4
constexpr int MOVES_PART[] = {0x8A, 0x80, 0xE8, 0x07, 0x00, 0x00, 0xF6, 0xD0, 0xA8, 0x03, 0x0F, 0x84, X, X, X, X, 0x89, 0xD9, 0xE8, X, X, X, X, 0xF6, 0x40, 0x28, 0x04};
// cmp edi,18h; je; mov ecx,[r14+9Ch]; call (its number -> its part 2); mov rcx,[rax+28h]; test rcx,rcx
constexpr int COMES_PART[] = {0x83, 0xFF, 0x18, 0x74, X, 0x41, 0x8B, 0x8E, 0x9C, 0x00, 0x00, 0x00, 0xE8, X, X, X, X, 0x48, 0x8B, 0x48, 0x28, 0x48, 0x85, 0xC9};

// mov [rsp+78h],r15; call (what is asked -> whether the rule fits); mov rcx,r15; mov ebp,eax; call; test bpl,bpl; jne
constexpr int WET_RULE[] = {0x4C, 0x89, 0x7C, 0x24, 0x78, 0xE8, X, X, X, X, 0x4C, 0x89, 0xF9, 0x89, 0xC5, 0xE8, X, X, X, X, 0x40, 0x84, 0xED, 0x75};

// The one call at `call` within the code `want` goes to `ours` from now on, and `theirs` is where it went.
template <class Fn, size_t N> void lead_call(const int (&want)[N], size_t call, const Fn ours, Fn& theirs)
{
    const uint8_t* it = nullptr; if (places(want, &it) != 1) return;
    it += call; theirs = reinterpret_cast<Fn>(target(it + 1));
    if ((reinterpret_cast<uintptr_t>(it + 1) & 63) > 60) return;   // (its four bytes are written in one go, which holds within one line of 64)
    uint8_t* p = near_pages(it); if (!p) return;
    uint8_t code[] = {0x48, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xE0};   // mov rax,ours; jmp rax
    memcpy(code + 2, &ours, 8); memcpy(p, code, sizeof code);
    const int32_t by = int32_t(p - (it + 5));
#if defined(_WIN32)
    DWORD was = 0; if (!VirtualProtect(p, PAGE, PAGE_EXECUTE_READ, &was)) return;
    FlushInstructionCache(GetCurrentProcess(), p, PAGE);
    uint8_t* to = const_cast<uint8_t*>(it) + 1;
    if (!VirtualProtect(to, 4, PAGE_EXECUTE_READWRITE, &was)) return;
    InterlockedExchange(reinterpret_cast<volatile LONG*>(to), LONG(by)); VirtualProtect(to, 4, was, &was);
    FlushInstructionCache(GetCurrentProcess(), to, 4);
    ++g_gaps_led;
#else
    if (!ltl::near_runs(p)) return;
    g_gaps_led += put_code(const_cast<uint8_t*>(it) + 1, reinterpret_cast<const uint8_t*>(&by), 4);
#endif
}

void lead_parts()
{
    if (g_gaps_looked || !g_base) return;
    g_gaps_looked = true;
    lead_call<PartOfFn>(MARKS_PART, 6, &part_or_spare<0>, g_part_of[0]);
    lead_call<PartOfFn>(MOVES_PART, 18, &part_or_spare<1>, g_part_of[1]);
    lead_call<PartOfFn>(COMES_PART, 12, &part_or_spare<2>, g_part_of[2]);
    lead_call<RuleFn>(WET_RULE, 5, &rule_or_none, g_rule);
}
} // namespace

// Before the first car of ours: how many of these gaps no longer close the game (4: all; fewer: this game's code is not the one known,
// and nothing was changed there).
extern "C" int32_t ltl_part_six()
{
    GUARDED { lead_parts(); }
    ON_FAULT { }
    return g_gaps_led;
}

// How often the game asked for a part that was not there, at each of them.
extern "C" int32_t ltl_part_six_missed(int32_t gap) { return gap >= 0 && gap < GAPS ? g_no_part[gap].load() : 0; }

#include "far_show.hpp"
#include "wheels.hpp"
#if defined(LTL_WATCH)   // (only in our own tests)
#include "watch.hpp"
#include "full.hpp"
#include "far.hpp"
#endif
