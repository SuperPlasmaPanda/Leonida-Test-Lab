// The cars far away that are no vehicles: the game keeps its own traffic as a list of stand-ins (model, place, direction), drives them along
// the roads and draws each as one more copy of a simple body, in a batch per look. Near the camera one is made into a vehicle. No list of
// vehicles has them, so they are read here. For src/scene/far.rs, in our own tests only.
//
// Read in the game file (GTA VI 1.0.2.1); project notes: determinism/for-the-code.md, rounds 16 and 17.
// Part of game_cars.cpp, whose lists, handles and patterns it uses, and after far_show.hpp, which knows the batches.
namespace {
struct StandIn {
    uint32_t number, life;         // (its place in the list, and what tells it from the one that had that place before)
    uint32_t model, look[2];       // (the game's short number for a model; the two numbers its look was drawn with)
    float place[3], way[3];        // (as the game moves it; `up` is added to the height when it is drawn)
    float up, speed;
    uint32_t state, flags;         // (state: 0 it is a vehicle now)
    int16_t batch, slot;           // (which copy it is drawn as, -1: none)
    uint64_t vehicle[2];           // (the vehicle it became, 0: none)
};
struct Copy {
    uint64_t look;                 // (what the batch is for: the same number in every run, the batch's is not; 0: not known)
    int16_t batch, slot;
    uint32_t whose;                // (1 a vehicle's, 2 a stand-in's, 3 another's)
    float matrix[12];              // (three rows: right, forward, up; the fourth number of each is the place's x, y, z)
    uint32_t colour; uint8_t metal, rough; uint16_t fade;
};
static_assert(sizeof(StandIn) == 80 && sizeof(Copy) == 72);

// Everything that is read, for the check in far.rs too.
struct FarGame {
    const Pool* standing; const Pool* vehicles; HandleFn handle;
    const uint8_t* batches; uint32_t n_batches;   // (40h bytes each: +0 the batch's thing, +0Ch how many, +10h who asked for each)
    const uint8_t* looks; uint32_t n_looks;       // (110h bytes each: 16 marks, then 16 times a look and its batch)
};
constexpr size_t OWN_COPY = 0xB48;

bool taken(const Pool& pool, uint32_t i) { return i < pool.capacity && !(~pool.flags[i] & pool.in_use); }

int stand_ins(const FarGame& game, StandIn* out, int most)
{
    const Pool* pool = game.standing; int n = 0;
    if (!pool || !pool->first || !pool->flags) return 0;
    for (uint32_t i = 0; i < pool->capacity && n < most; ++i) {
        if (!taken(*pool, i)) continue;
        const uint8_t* it = pool->first + size_t(i) * pool->stride;
        const auto *place = at<const uint8_t*>(it, 0xC28), *way = at<const uint8_t*>(it, 0xC30), *goes = at<const uint8_t*>(it, 0xC38);
        if (!place || !way || !goes || *goes) continue;   // (not made yet, or to be taken away)
        StandIn& s = out[n++]; s = StandIn{};
        s.number = i; s.life = pool->flags[i] >> 17; s.model = at<uint32_t>(it, 0xABC); s.look[0] = at<uint32_t>(it, 0xAAC); s.look[1] = at<uint32_t>(it, 0xAB0);
        memcpy(s.place, place, sizeof s.place); memcpy(s.way, way, sizeof s.way);
        s.up = at<float>(it, 0xC74); s.speed = at<float>(it, 0xC84); s.state = at<uint32_t>(it, 0xC98); s.flags = at<uint32_t>(it, 0xCA0);
        s.batch = at<int16_t>(it, OWN_COPY); s.slot = at<int16_t>(it, OWN_COPY + 2);
        const uint32_t link = at<uint32_t>(it, 0xC58), v = link & 0x7FFF;
        if (!s.state && (link & 0x18000) == 0x8000 && game.vehicles && taken(*game.vehicles, v) && (game.vehicles->flags[v] & 0x7FE0000) == (link & 0xFFFE0000)) {
            alignas(16) uint64_t id[2] = {}; game.handle(game.vehicles->first + size_t(v) * game.vehicles->stride, id, 2); memcpy(s.vehicle, id, sizeof id);
        }
    }
    return n;
}

int drawn_copies(const FarGame& game, Copy* out, int most)
{
    static uint64_t look_of[0x8000];   // (the game's script thread alone comes here)
    int n = 0; if (!game.batches) return 0;
    memset(look_of, 0, sizeof look_of);
    for (uint32_t k = 0; game.looks && k < game.n_looks * 16; ++k) {
        const uint8_t* group = game.looks + size_t(k / 16) * LOOKS; if (group[k % 16] & 0x80) continue;
        const uint8_t* one = group + 16 + size_t(k % 16) * 16; const uint64_t is = at<uint64_t>(one, 0); const int b = at<int16_t>(one, 8);
        // (the lowest look of those that share a batch: the list's order is not the same every time)
        if (b >= 0 && (!look_of[b] || is < look_of[b])) look_of[b] = is;
    }
    const uint8_t* from = game.standing ? game.standing->first : nullptr; const uint8_t* to = from ? from + size_t(game.standing->capacity) * game.standing->stride : nullptr;
    for (uint32_t b = 0; b < game.n_batches && b < 0x8000; ++b) {
        const uint8_t* batch = game.batches + b * BATCH; const uint8_t* first = nullptr;
        const uint32_t many = copies(batch, &first), asked = at<uint32_t>(batch, 0x0C); const auto* askers = at<const uint8_t*>(batch, 0x10);
        if (!many || !askers) continue;
        const auto* things = at<const uint8_t*>(at<const uint8_t*>(batch, 0), 0x10);
        for (uint32_t i = 0; i < many && i < asked && n < most; ++i) {
            const auto* asker = at<const uint8_t*>(askers, size_t(i) * 8); const auto* thing = things ? at<const uint8_t*>(things, size_t(i) * 8) : nullptr;
            if (!asker && !thing) continue;   // (free)
            Copy& c = out[n++]; const uint8_t* m = first + size_t(i) * 64;
            c.look = look_of[b]; c.batch = int16_t(b); c.slot = int16_t(i); c.whose = thing ? 1 : asker >= from && asker < to ? 2 : 3;
            memcpy(c.matrix, m, sizeof c.matrix); c.colour = at<uint32_t>(m, 0x34); c.metal = m[0x3E]; c.rough = m[0x3F]; c.fade = at<uint16_t>(m, 0x3C);
        }
    }
    return n;
}

// Where the game puts its stand-ins' copies in place (4FCB36D): lea rcx,[the lock]; call lock; mov r12,[the stand-ins] …
constexpr int STANDING[] = {0x48, 0x8D, 0x0D, X, X, X, X, 0xE8, X, X, X, X, 0x4C, 0x8B, 0x25, X, X, X, X, 0x45, 0x8B, 0x6C, 0x24, 0x0C, 0x45, 0x85, 0xED, 0x0F, 0x84, 0xAB, 0x00, 0x00, 0x00};
constexpr size_t UNLOCKS = 0xC7, BATCHES = 0x167;   // (jmp unlock; add rsi,[the batches], whose number lies right before)
const uint8_t *g_standing = nullptr, *g_look_up = nullptr; bool g_standing_looked = false;

int32_t far_now(StandIn* standing, int32_t most_standing, Copy* drawn, int32_t most_drawn, int32_t* n_drawn)
{
    if (!g_standing_looked && g_base) {
        g_standing_looked = true; const uint8_t *p = nullptr, *q = nullptr;
        if (places(STANDING, &p) == 1 && p[UNLOCKS] == 0xE9 && p[BATCHES] == 0x48 && p[BATCHES + 1] == 0x03 && p[BATCHES + 2] == 0x35 && places(LOOK_UP, &q) == 1) { g_standing = p; g_look_up = q; }
    }
    *n_drawn = 0;
    if (!g_standing || !ready()) return -1;
    void* lock_at = const_cast<uint8_t*>(target(g_standing + 3));
    const auto lock = reinterpret_cast<LockFn>(target(g_standing + 8)), unlock = reinterpret_cast<LockFn>(target(g_standing + UNLOCKS + 1));
    int n = 0;
    const auto read = [&] {
        const uint8_t* batches = target(g_standing + BATCHES + 3);
        const FarGame game{at<const Pool*>(target(g_standing + 15), 0), *g_game.pool, g_game.handle, at<const uint8_t*>(batches, 0), at<uint32_t>(batches - 4, 0),
            at<const uint8_t*>(target(g_look_up + 48), 0), at<uint32_t>(target(g_look_up + 22), 0)};
        n = stand_ins(game, standing, most_standing); *n_drawn = drawn_copies(game, drawn, most_drawn);
    };
    lock(lock_at);
    ltl::always([&] { read(); }, [&] { unlock(lock_at); });
    return n;
}
} // namespace

// Every stand-in and every copy that is drawn now: how many stand-ins (n_drawn: copies); -1: not known in this game.
extern "C" int32_t ltl_far(void* standing, int32_t most_standing, void* drawn, int32_t most_drawn, int32_t* n_drawn)
{
    GUARDED { return far_now(static_cast<StandIn*>(standing), most_standing, static_cast<Copy*>(drawn), most_drawn, n_drawn); }
    ON_FAULT { g_standing = nullptr; *n_drawn = 0; return -1; }   // (not tried again)
}

// For the check in far.rs: a made-up game.
extern "C" int32_t ltl_far_walk(const void* game, void* standing, void* drawn, int32_t most, int32_t* n_drawn)
{
    const auto& g = *static_cast<const FarGame*>(game);
    *n_drawn = drawn_copies(g, static_cast<Copy*>(drawn), most);
    return stand_ins(g, static_cast<StandIn*>(standing), most);
}
