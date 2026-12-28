// The cars far away that are no vehicles, shown by us: beyond ~350 m the game draws its traffic as copies of a simple body, one batch per
// look (far.hpp reads its own). A copy that is asked for here belongs to no car of the game's: nothing drives it and nothing makes a vehicle
// of it, and it takes none of the room for vehicles. For src/scene/far_show.rs.
//
// Read in the game file (GTA VI 1.0.2.1); project notes: determinism/for-the-code.md, round 17.
// Part of game_cars.cpp, whose patterns it uses.
namespace {
constexpr size_t BATCH = 0x40, LOOKS = 0x110;
// The game writes a copy's number anew when another one goes, so these stay at one address.
struct alignas(4) CopyOf { int16_t batch, slot; };

using CopyMakeFn = MS int32_t (*)(const uint8_t* batch, CopyOf* mine, float fade);
using CopyPlaceFn = MS void (*)(const uint8_t* thing, int32_t slot, const float* matrix);
using CopyLightsFn = MS int32_t (*)(CopyOf* mine, uint64_t model, uint32_t preset, const void* paint);
using CopyGoneFn = MS void (*)(CopyOf* mine);

struct ShowGame {
    const uint8_t* const* batches; const uint32_t* n_batches;   // (40h bytes each: +0 the batch's thing, +20h each copy's lights)
    const uint8_t* const* looks; const uint32_t* n_looks;       // (110h bytes each: 16 marks, then 16 times a look and its batch)
    LockFn lock, unlock; void* lock_at;
    CopyMakeFn make; CopyPlaceFn place; CopyLightsFn lights; CopyGoneFn gone;
};

struct Shown {
    uint32_t car;                  // (its number, below MOST_SHOWN)
    uint32_t colour; uint64_t look;
    float matrix[16];              // (right, forward, up, place)
    uint8_t metal, rough, lit, no;
    uint32_t paint[11];            // (as ltl_vehicle_look has it: the look's hash, its number, whether it is a preset's, eight parts' hashes)
    uint64_t model;                // (which car it is, for its lights; 0: not known)
};
static_assert(sizeof(Shown) == 136);

// The game's own record of how a car looks (LOOK_OF in game_cars.cpp): the look and eight parts, each a hash and a number, and a preset's hash.
struct Paint { struct { uint32_t hash, number; } parts[9]; uint32_t preset, none; };
static_assert(sizeof(Paint) == 80);

Paint paint_of(const Shown& w)
{
    // (never -1 where the game asks for it: the game would take the next number of a count that it shares, another one in each run)
    const uint32_t number = w.paint[1] == ~0u ? 0 : w.paint[1];
    Paint p{}; p.preset = w.paint[2] ? w.paint[0] : 0;
    for (int i = 0; i < 9; ++i) {
        const uint32_t hash = i ? w.paint[2 + i] : w.paint[2] ? 0 : w.paint[0];
        p.parts[i] = {hash, hash || !i ? number : ~0u};
    }
    return p;
}

constexpr uint32_t MOST_SHOWN = 1024;
struct Mine { CopyOf copy; bool there, wanted; uint8_t wait; uint64_t look; };   // (wait: frames until it is asked for again)
constexpr uint8_t AGAIN = 60;
Mine g_mine[MOST_SHOWN];

// How many copies there are of a batch, and where their matrices are.
uint32_t copies(const uint8_t* batch, const uint8_t** first)
{
    const auto step = [](const uint8_t* p, size_t offset) { return p ? at<const uint8_t*>(p, offset) : nullptr; };
    const uint8_t* store = step(step(step(batch, 0), 0x38), 0x110); *first = step(store, 0x90);
    return *first ? at<uint16_t>(store, 0x98) : 0;
}

int batch_of(const ShowGame& game, uint64_t look)
{
    const uint8_t* looks = *game.looks;
    for (uint32_t k = 0; looks && k < *game.n_looks * 16; ++k) {
        const uint8_t* group = looks + size_t(k / 16) * LOOKS; const uint8_t* one = group + 16 + size_t(k % 16) * 16;
        if (!(group[k % 16] & 0x80) && at<uint64_t>(one, 0) == look) return at<int16_t>(one, 8);
    }
    return -1;
}

void take_away(const ShowGame& game, Mine& m)
{
    if (m.there) game.gone(&m.copy);
    m.there = false; m.copy = {-1, -1};
}

// Shows these and no others: how many there are now.
int show(const ShowGame& game, const Shown* want, int n)
{
    int there = 0;
    for (Mine& m : g_mine) m.wanted = false;
    for (int i = 0; i < n; ++i) if (want[i].car < MOST_SHOWN) g_mine[want[i].car].wanted = true;
    for (Mine& m : g_mine) if (!m.wanted) { take_away(game, m); m.wait = 0; }
    for (int i = 0; i < n; ++i) {
        const Shown& w = want[i]; if (w.car >= MOST_SHOWN) continue;
        Mine& m = g_mine[w.car];
        if (m.there && m.look != w.look) take_away(game, m);
        const bool comes = !m.there;
        if (comes) {
            if (m.wait && m.look == w.look) { --m.wait; continue; }
            m.look = w.look; m.wait = AGAIN;   // (what is refused, or has a look that this game has not got, is not looked for in each frame)
            const int b = batch_of(game, w.look); if (b < 0 || uint32_t(b) >= *game.n_batches) continue;
            m.copy = {-1, -1};
            const int slot = game.make(*game.batches + size_t(b) * BATCH, &m.copy, 0.0f); if (slot < 0) continue;
            m = {{int16_t(b), int16_t(slot)}, true, true, 0, w.look};
        }
        const uint8_t* batch = *game.batches + size_t(m.copy.batch) * BATCH; const uint8_t* first = nullptr;
        if (m.copy.slot < 0 || uint32_t(m.copy.slot) >= copies(batch, &first)) { m.there = false; continue; }   // (the game took them all away)
        alignas(32) float matrix[16]; memcpy(matrix, w.matrix, sizeof matrix);
        game.place(at<const uint8_t*>(batch, 0), m.copy.slot, matrix);
        if (comes) {
            auto* copy = const_cast<uint8_t*>(first) + size_t(m.copy.slot) * 64;
            memcpy(copy + 0x34, &w.colour, 4); copy[0x3E] = w.metal; copy[0x3F] = w.rough;
            // (as the game does it for its own, by the model and how it looks; without them they are the lights that any car has)
            if (w.lit) { Paint paint = paint_of(w); const auto light = int16_t(game.lights(&m.copy, w.model, paint.preset, w.model ? &paint : nullptr)); memcpy(at<uint8_t*>(batch, 0x20) + size_t(m.copy.slot) * 2, &light, 2); }
        }
        ++there;
    }
    return there;
}

int show_locked(const ShowGame& game, const Shown* want, int n)
{
    int there = 0;
    game.lock(game.lock_at);
    ltl::always([&] { there = show(game, want, n); }, [&] { game.unlock(game.lock_at); });
    return there;
}

// Where the game makes one copy with all that belongs to it (4530E0), and where it takes one away (94FE60).
constexpr int COPY_MAKE[] = {0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x56, 0x57, 0x55, 0x53, 0x48, 0x83, 0xEC, 0x48, 0xC5, 0xF8, 0x29, 0x74, 0x24, 0x30, 0x8B, 0x84, 0x24, 0xC0, 0x00, 0x00, 0x00,
    0xC5, 0xFA, 0x10, 0xB4, 0x24, 0xC8, 0x00, 0x00, 0x00, 0x48, 0x89, 0xCB, 0x48, 0x8D, 0x0D, X, X, X, X, 0x44, 0x89, 0xCE};
constexpr int COPY_GONE[] = {0x41, 0x56, 0x56, 0x57, 0x53, 0x48, 0x83, 0xEC, 0x28, 0x48, 0x89, 0xCE, 0x48, 0x8D, 0x0D, X, X, X, X, 0xE8, X, X, X, X, 0x48, 0x85, 0xF6, 0x0F, 0x84, 0xE2, 0x00, 0x00, 0x00, 0x48, 0x0F, 0xBF, 0x06};
// In the first one: calls (E8), and the batches (add r15,[…], whose number lies right before).
constexpr size_t CALLS[] = {0x45, 0x67, 0x8F, 0xAA, 0xFA}, ITS_BATCHES = 0x7A, ITS_UNLOCK = 0x12C;
// Where it looks up the batch of a look (8465D0): mov r8d,[how many]; … mov rcx,[the list]
constexpr int LOOK_UP[] = {0x56, 0x57, 0x48, 0x83, 0xEC, 0x28, 0x49, 0x89, 0xD1, 0x48, 0x8D, 0x54, 0x24, 0x20, 0xE8, X, X, X, X, 0x44, 0x8B, 0x05, X, X, X, X,
    0xB8, 0xFF, 0xFF, 0xFF, 0xFF, 0x45, 0x85, 0xC0, 0x0F, 0x84, X, X, X, X, 0x4C, 0x8B, 0x4C, 0x24, 0x20, 0x48, 0x8B, 0x0D};
ShowGame g_show{}; bool g_show_looked = false;

bool show_known()
{
    if (g_show_looked || !g_base) return g_show.make;
    g_show_looked = true; const uint8_t *p = nullptr, *q = nullptr, *r = nullptr;
    if (places(COPY_MAKE, &p) != 1 || places(COPY_GONE, &q) != 1 || places(LOOK_UP, &r) != 1) return false;
    for (const size_t call : CALLS) if (p[call] != 0xE8) return false;
    if (p[ITS_BATCHES] != 0x4C || p[ITS_BATCHES + 1] != 0x03 || p[ITS_BATCHES + 2] != 0x3D || p[ITS_UNLOCK] != 0xE9 || target(p + CALLS[1] + 1) != r) return false;
    const uint8_t* batches = target(p + ITS_BATCHES + 3);
    g_show = {reinterpret_cast<const uint8_t* const*>(batches), reinterpret_cast<const uint32_t*>(batches - 4),
        reinterpret_cast<const uint8_t* const*>(target(r + 48)), reinterpret_cast<const uint32_t*>(target(r + 22)),
        reinterpret_cast<LockFn>(target(p + CALLS[0] + 1)), reinterpret_cast<LockFn>(target(p + ITS_UNLOCK + 1)), const_cast<uint8_t*>(target(p + 0x2C)),
        reinterpret_cast<CopyMakeFn>(target(p + CALLS[2] + 1)), reinterpret_cast<CopyPlaceFn>(target(p + CALLS[3] + 1)),
        reinterpret_cast<CopyLightsFn>(target(p + CALLS[4] + 1)), reinterpret_cast<CopyGoneFn>(q)};
    return true;
}
} // namespace

// Shows these cars far away and no others (n 0: none): how many are there; -1: not known in this game. Each frame, on the game's script thread.
extern "C" int32_t ltl_far_show(const void* want, int32_t n)
{
    GUARDED { return show_known() ? show_locked(g_show, static_cast<const Shown*>(want), n) : -1; }
    ON_FAULT { g_show = {}; return -1; }   // (not tried again)
}

// The nth look this game has a batch for, in the order of their numbers (0: no more): to try it before anything is recorded.
extern "C" uint64_t ltl_far_look(uint64_t after)
{
    if (!show_known()) return 0;
    uint64_t next = 0; const uint8_t* looks = *g_show.looks;
    for (uint32_t k = 0; looks && k < *g_show.n_looks * 16; ++k) {
        const uint8_t* group = looks + size_t(k / 16) * LOOKS; if (group[k % 16] & 0x80) continue;
        const uint64_t is = at<uint64_t>(group + 16 + size_t(k % 16) * 16, 0);
        if (is > after && (!next || is < next)) next = is;
    }
    return next;
}

// For the check in far_show.rs: a made-up game.
extern "C" int32_t ltl_far_show_in(const void* game, const void* want, int32_t n) { return show_locked(*static_cast<const ShowGame*>(game), static_cast<const Shown*>(want), n); }
