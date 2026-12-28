// Everybody and every vehicle near a place in one look, read out of the game's memory: where it is, how far it has faded in, and where a
// person's limbs are, now and in the pose the body was built in (arms held off: the "A pose"). For src/scene/watch.rs, in our own tests only.
//
// Read in the game file (GTA VI 1.0.2.1); in any other game SKELETON's bytes are not there and limbs are not read.
// Part of game_cars.cpp, whose list, lock and handles it uses.
namespace {
struct Watched {
    uint64_t id[2]; float place[3], heading, up;   // (up: 1 upright, 0 on its side, -1 on its head)
    uint8_t kind, visible, alpha, fade;            // (alpha: by its distance; fade: 40h while it comes in out of nothing, the lower six bits as the game has them)
    uint16_t drawn, detail, is, wanted;            // (m to which it is drawn; detail type, low 4 bits, and owner; the game's kind: 1 full, 5 simple, 6 and 9 of cars, and what it is to be)
    uint16_t made, population;                     // (byte +2Ah of a person's core part, by which the game lets them fade in, FFFF: not known; the game's population type)
    uint16_t level, level_wanted;                  // (detail level of the model, 0 the nearest one, FFFF none or not known: people +3B8h of 4E726B0's part; vehicles +4ACh, +4B0h of 4E68150's, written by 3D43BD0)
    uint32_t steps[4]; float judged;               // (vehicles: the distances of the model's levels, unscaled, 4E76280; the distance the game judged by, +504h)
    float stiff;                                   // (m: how far a limb is from the built pose at most; -1: not known)
    float limbs[9][3];                             // (m from the pelvis, in the body's own directions; NaN: not posed)
};
constexpr uint32_t PELVIS = 0x8133DE19;            // skel_pelvis
// skel_head; skel_l_ and skel_r_: forearm, hand, calf, foot. The hash the game has for names (lower case).
constexpr uint32_t name_of(const char* s) { uint32_t h = 0; for (; *s; ++s) { h += uint8_t(*s); h += h << 10; h ^= h >> 6; } h += h << 3; h ^= h >> 11; return h + (h << 15); }
constexpr uint32_t LIMBS[9] = {name_of("skel_head"), name_of("skel_l_forearm"), name_of("skel_r_forearm"), name_of("skel_l_hand"), name_of("skel_r_hand"),
    name_of("skel_l_calf"), name_of("skel_r_calf"), name_of("skel_l_foot"), name_of("skel_r_foot")};
static_assert(name_of("skel_pelvis") == PELVIS && LIMBS[3] == 0xA49BBD43);

// (a person) -> their part with the skeleton, 0 while they have none.
constexpr uintptr_t SKELETON = 0x4E258F0;
constexpr uint8_t SKELETON_IS[] = {0x56, 0x48, 0x83, 0xEC, 0x20, 0x0F, 0xB6, 0x41, 0x30, 0x48, 0x89, 0xCE, 0x24, 0xFE, 0x3C, 0x02, 0x75, 0x1D};
using SkeletonFn = MS const uint8_t* (*)(const uint8_t* person);

const uint8_t* core_records(); bool peek(const void* from, void* to, size_t n);   // (full.hpp)

// A part of a thing by the column of its sort's own table (people, sort 3: 4E59150, 4E726B0; vehicles, sort 2: 4E68150, their table lies VEHICLES_BEFORE that of people).
constexpr uintptr_t VEHICLES_BEFORE = 0xABBEEB8 - 0xABBDFD0;
const uint8_t* part_of(const uint8_t* v, const uint8_t* table, uint32_t sort, uint32_t column)
{
    const uint32_t number = at<uint32_t>(v, 0x9C); if (!table || (number >> 17 & 31) != sort) return nullptr;
    const uint32_t columns = at<uint32_t>(table, 0x14); const auto* rows = at<const uint8_t*>(table, 0x20); const auto* stores = at<const uint8_t*>(table, 0x30);
    if (columns <= column || columns >= 0x200 || !rows || !stores) return nullptr;
    const uint16_t which = at<uint16_t>(rows, (size_t(number & 0x1FFFF) * columns + column) * 2); const auto* first = at<const uint8_t*>(stores, column * 16);
    return which == 0xFFFF || !first ? nullptr : first + which * at<uint64_t>(stores, column * 16 + 8);
}

const uint8_t* to(const uint8_t* p, size_t offset) { return p ? at<const uint8_t*>(p, offset) : nullptr; }

// As the game's own function at 4E258A0 finds it, but each step may be missing.
const uint8_t* pose_of(const uint8_t* person, SkeletonFn skeleton)
{
    if (const uint8_t* part = skeleton(person)) {
        const uint8_t* worn = to(part, 0x170); const uint8_t* pose = nullptr;
        if (!worn) pose = to(part, 0x1A0);
        else if (!(pose = to(to(worn, 0x100), 0x1A0))) { const uint8_t* other = to(worn, 0x468); pose = to(to(other ? other : to(worn, 0x4A0), 0x100), 0x1A0); }
        if (pose) return pose;
    }
    return to(to(person, 0xF0), 0x10);
}

// The body's bone of that name; -1: it has none.
int bone(const uint8_t* body, uint32_t name)
{
    const uint32_t size = at<uint32_t>(body, 0x18); const uint8_t* table = to(body, 0x20);
    if (!table || !size || size & (size - 1)) return -1;
    for (uint32_t i = 0, k = name & (size - 1); i < size; ++i, k = (k + 1) & (size - 1)) {
        const uint32_t is = at<uint32_t>(table, k * 8);
        if (is == name) { const uint32_t b = at<uint32_t>(table, k * 8 + 4); return b < at<uint16_t>(body, 0x6C) ? int(b) : -1; }
        if (is == 0xFFFFFFFF) break;
    }
    return -1;
}

// Where a bone is now, and where in the pose the body was built in. false: it is not posed.
bool bone_at(const uint8_t* pose, const uint8_t* body, uint32_t name, float* now, float* built)
{
    const int b = bone(body, name); const uint8_t* bones = to(pose, 0); const uint8_t* bind = to(body, 0x30); const uint32_t posed = at<uint32_t>(pose, 0x1D8);
    if (b < 0 || !bones || !bind || !posed || posed > 2048) return false;
    const int slot = at<int16_t>(bones, size_t(posed) * 0x60 + 0x30 + size_t(b) * 2);
    if (slot < 0 || uint32_t(slot) >= posed) return false;
    memcpy(now, bones + size_t(posed + 1 + uint32_t(slot)) * 0x30 + 0x10, 12);
    // (the table has the way back from the built pose: a turn and a move)
    float m[16]; memcpy(m, bind + size_t(b) * 64, sizeof m);
    for (int i = 0; i < 3; ++i) built[i] = -(m[4 * i] * m[12] + m[4 * i + 1] * m[13] + m[4 * i + 2] * m[14]);
    return true;
}

void read_limbs(const uint8_t* person, SkeletonFn skeleton, Watched& out)
{
    const uint8_t* pose = pose_of(person, skeleton); const uint8_t* body = to(pose, 0x18); if (!body) return;
    float hip[3], hip_built[3]; if (!bone_at(pose, body, PELVIS, hip, hip_built)) return;
    float most = 0; bool all = true;
    for (int l = 0; l < 9; ++l) {
        float now[3], built[3]; if (!bone_at(pose, body, LIMBS[l], now, built)) { all &= l != 3 && l != 4; continue; }
        float off = 0;
        for (int i = 0; i < 3; ++i) { out.limbs[l][i] = now[i] - hip[i]; const float d = out.limbs[l][i] - (built[i] - hip_built[i]); off += d * d; }
        most = fmaxf(most, sqrtf(off));
    }
    if (all) out.stiff = most;   // (without the hands it says nothing)
}

void limbs(const uint8_t* person, SkeletonFn skeleton, Watched& out)
{
    GUARDED { read_limbs(person, skeleton, out); }
    ON_FAULT { out.stiff = -1; }   // (somebody who is just being made or taken away)
}

int watch(const Pool& pool, uint8_t kind, HandleFn handle, SkeletonFn skeleton, const uint8_t* cores, const float* near_to, float radius, float limbs_to, Watched* out, int most)
{
    int n = 0;
    for (uint32_t i = 0; i < pool.capacity && n < most; ++i) {
        if (~pool.flags[i] & pool.in_use) continue;
        const uint8_t* v = pool.first + size_t(i) * pool.stride;
        if (v[0x30] != kind || !at<uint64_t>(v, 0x20)) continue;
        const float p[3] = {at<float>(v, 0x70) + 32.0f * at<int16_t>(v, 0x7C), at<float>(v, 0x74) + 32.0f * at<int16_t>(v, 0x7E), at<float>(v, 0x78)};
        const float x = p[0] - near_to[0], y = p[1] - near_to[1], z = p[2] - near_to[2], apart = x * x + y * y + z * z;   // (not "far": windows.h takes that word away)
        if (!(apart <= radius * radius)) continue;
        alignas(16) uint64_t id[2] = {}; handle(v, id, 2);
        if (!(id[0] | id[1])) continue;
        Watched& w = out[n++];
        memcpy(w.id, id, sizeof id); memcpy(w.place, p, sizeof p);
        w.heading = atan2f(-at<float>(v, 0x50), at<float>(v, 0x54)); w.up = at<float>(v, 0x68);
        w.kind = kind; w.visible = v[0x34] & 1; w.alpha = v[0x90]; w.fade = v[0x94]; w.drawn = at<uint16_t>(v, 0x88); w.detail = v[0x96]; w.is = at<uint16_t>(v, 0xC0); w.wanted = at<uint16_t>(v, 0xC2); w.made = w.level = w.level_wanted = 0xFFFF; w.judged = 0; memset(w.steps, 0, sizeof w.steps);
        if (const uint8_t* core = part_of(v, cores, 3, 18)) w.made = core[0x2A];
        if (const uint8_t* looks = part_of(v, cores, 3, 34)) w.level = looks[0x3B8];
        if (const uint8_t* car = part_of(v, cores ? cores - VEHICLES_BEFORE : nullptr, 2, 30)) {
            w.level = uint16_t(at<uint32_t>(car, 0x4AC)); w.level_wanted = uint16_t(at<uint32_t>(car, 0x4B0)); w.judged = at<float>(car, 0x504);
            if (const uint8_t* model = to(car, 0x298)) if (!peek(model + 0x28, w.steps, sizeof w.steps)) memset(w.steps, 0, sizeof w.steps);
        }
        w.population = at<uint32_t>(v, 0xE8) >> 18 & 15; w.stiff = -1;
        for (auto& limb : w.limbs) for (float& f : limb) f = NAN;
        if (skeleton && apart <= limbs_to * limbs_to) limbs(v, skeleton, w);
    }
    return n;
}

int32_t watch_all(const float* near_to, float people_to, float cars_to, float limbs_to, Watched* out, int32_t most)
{
    if (!ready() || !g_game.people) return -1;
    const Pool* people = *g_game.people; const Pool* cars = *g_game.pool; if (!people || !people->first || !people->flags || !cars || !cars->first || !cars->flags) return 0;
    const auto* code = reinterpret_cast<const uint8_t*>(g_base) + SKELETON; const auto* pe = reinterpret_cast<const uint8_t*>(g_base); pe += at<uint32_t>(pe, 0x3C);
    const bool known = at<uint32_t>(pe, 80) > SKELETON + sizeof SKELETON_IS && !memcmp(code, SKELETON_IS, sizeof SKELETON_IS);
    const auto skeleton = known ? reinterpret_cast<SkeletonFn>(g_base + SKELETON) : nullptr;
    int n = 0;
    g_game.lock(g_game.lock_at);
    ltl::always([&] {
        n = watch(*people, 3, g_game.handle, skeleton, core_records(), near_to, people_to, limbs_to, out, most);
        n += watch(*cars, 2, g_game.handle, nullptr, core_records(), near_to, cars_to, 0, out + n, most - n);
    }, [&] { g_game.unlock(g_game.lock_at); });
    return known ? n : -2 - n;   // (below -1: so many, but nobody's limbs)
}
} // namespace

extern "C" int32_t ltl_watch(const float* near_to, float people_to, float cars_to, float limbs_to, void* out, int32_t most)
{
    GUARDED { return watch_all(near_to, people_to, cars_to, limbs_to, static_cast<Watched*>(out), most); }
    ON_FAULT { return -1; }
}

// For the check in watch.rs: a made-up list of people.
extern "C" int32_t ltl_watch_walk(const void* pool, void* handle, void* skeleton, const uint8_t* cores, const float* near_to, float radius, void* out, int32_t most)
{
    return watch(*static_cast<const Pool*>(pool), 3, reinterpret_cast<HandleFn>(handle), reinterpret_cast<SkeletonFn>(skeleton), cores, near_to, radius, radius, static_cast<Watched*>(out), most);
}
