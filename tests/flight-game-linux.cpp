// A stand-in for the game itself, to fly the Lab's camera flights through the Linux add-on (libltl-flight.so) with no game files and no
// graphics card. It has in memory what linux_host.cpp and game_cars.cpp look for: a program with the game's size and date, its script
// interpreter, the handlers of its commands at their places, the code patterns, the lists of vehicles and people, a script's thread data.
// It holds a small world: a clock, weather, a camera, cars and people that come some frames after they are asked for and fall until held.
// What the real game does with the same calls it cannot say. It finds an add-on that breaks, or that asks a thing in a wrong way.
//
//   g++ -std=gnu++20 -O2 -Wall -rdynamic -o flight-game tests/flight-game-linux.cpp
//   tests/flight-linux.py <flight-game> <route file> ...      flies routes with it, several at once, and checks what came of them
//
//   STANDIN_FASTER=<n> each picture is 8 ms by every clock the flight asks, and comes after an n-th of that, from when the flight has its route:
//                      6 minutes of flying in a little over 1. What the flight's own work costs is then not seen: leave it out for that
//   STANDIN_CARD_MEMORY=1  the game's own memory is the graphics card driver's, as in PengVIn: the kernel's copy of a process's memory refuses it
//   STANDIN_HOLDS_ALL=1  every address near the game is held for the game's own use, as in PengVIn: nothing free is found there
//   STANDIN_FAST=<n>   the game's clock runs n times as fast while the camera stands (a zone is held, never timed, then)
#include <algorithm>
#include <asm/prctl.h>
#include <atomic>
#include <cerrno>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <set>
#include <sstream>
#include <string>
#include <sys/mman.h>
#include <sys/syscall.h>
#include <sys/uio.h>
#include <thread>
#include <time.h>
#include <unistd.h>
#include <unordered_map>
#include <vector>

#define MS __attribute__((ms_abi))
using std::string; using std::vector;

// The clock of the whole program, for the add-on too (the program's own function goes before the C library's): this PC's, or, once `g_ns` is
// set, the time the pictures have taken.
static std::atomic<int64_t> g_ns{0};
extern "C" __attribute__((visibility("default"))) int clock_gettime(clockid_t which, timespec* t) noexcept
{
    const int64_t ns = which == CLOCK_MONOTONIC ? g_ns.load(std::memory_order_relaxed) : 0; if (!ns) return int(syscall(SYS_clock_gettime, which, t));
    t->tv_sec = ns / 1000000000; t->tv_nsec = ns % 1000000000; return 0;
}

static uint8_t* g = nullptr;   // (the game's program)

namespace {
constexpr uint32_t SIZE = 184995840, STAMP = 0x6AF783D4, TICK = 0x03DE2550, PIN = 0x0381A110, UNPIN = 0x0205D410, PHASE = 0x043C3890, ROOM = 0x100000;
uint32_t g_free = ROOM;   // (the program, and where in it the next pattern goes)

double now() { timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return t.tv_sec + t.tv_nsec / 1e9; }
[[noreturn]] void wrong(const string& what) { printf("WRONG: %s\n", what.c_str()); fflush(stdout); _exit(2); }

// ---- code put into the program ----
struct Code {
    uint8_t* at; explicit Code(uint32_t rva) : at(g + rva) {}
    Code& hex(const char* s) { for (; *s; ++s) { if (*s == ' ') continue; if (*s == '?') { *at++ = 0; s += 1; } else { *at++ = uint8_t(strtoul(string(s, 2).c_str(), nullptr, 16)); ++s; } } return *this; }
    template <class T> Code& put(T v) { memcpy(at, &v, sizeof v); at += sizeof v; return *this; }
    Code& call(const void* f) { return hex("48 B8").put(f).hex("FF D0"); }   // mov rax, f; call rax
};
uint32_t room(uint32_t bytes) { const uint32_t at = g_free; g_free += (bytes + 63) & ~63u; return at; }
void rel(uint32_t at, uint32_t to) { const int32_t d = int32_t(to) - int32_t(at + 4); memcpy(g + at, &d, 4); }
template <class T> T word(const uint8_t* p, size_t at) { T v; memcpy(&v, p + at, sizeof v); return v; }
template <class T> void set(uint8_t* p, size_t at, T v) { memcpy(p + at, &v, sizeof v); }

// ---- the world ----
struct Vec { float x, y, z; };
constexpr uint32_t THING = 0x100, MOST = 1024;   // (bytes of one in the game's list, and how many there may be)
struct Thing { int strayed = 0; uint32_t about = 0; float goes = 0; Vec to{}; bool ordered = false, full = false, owned = false; bool used = false, held = false, player = false, script = false; int kind = 0, books = 7; uint64_t model = 0; Vec p{}, r{}; uint32_t outfit = 0, serial = 0; int comes = 0; float tall = 1.7f; };
struct List { uint8_t* first; vector<uint32_t> flags; uint8_t pool[0x38]{}; uint8_t* self; vector<Thing> all; } cars, people;
uint32_t g_serial = 1; int32_t frame = 0; double g_clock = 0; bool world_shown = false, camera_moved = false;
int hour = 7; uint32_t weather = 1; bool camera = false; Vec cam{}, cam_turn{}; float cam_fov = 0; int locks = 0;
uint32_t task_token = 0; std::set<uint64_t> models;
int g_too_many = 0, g_holds = 0, g_waiting = 0;
uint8_t* g_waits = nullptr;   // (ticks of 100 ns: when the last wait for the drawing began and ended, the frame's number, five updates' times)
uint8_t *g_person_kind = nullptr, *g_car_kind = nullptr;   // (which kind an order is for, in the program: 1 and 6 full, 5 and 9 simple)

void* g_table_of_functions[0x320 / 8];
void show(List& l, size_t i)   // (a thing as the game's list has it)
{
    Thing& t = l.all[i]; uint8_t* v = l.first + i * THING; const bool there = t.used && frame >= t.comes;
    l.flags[i] = there ? 1 : 0; if (!there) return;
    v[0x30] = uint8_t(t.kind); set<uint64_t>(v, 0x20, 1); set(v, 0, g_table_of_functions); set(v, 0xE8, uint32_t(t.books) << 18 | 3);
    const int16_t sx = int16_t(std::floor(t.p.x / 32)), sy = int16_t(std::floor(t.p.y / 32));
    set(v, 0x70, t.p.x - 32.0f * sx); set(v, 0x74, t.p.y - 32.0f * sy); set(v, 0x78, t.p.z); set(v, 0x7C, sx); set(v, 0x7E, sy);
}
void make(List& l, int kind)
{
    l.first = static_cast<uint8_t*>(calloc(MOST, THING)); l.flags.assign(MOST, 0); l.all.resize(MOST); l.self = l.pool;
    set(l.pool, 0, l.first); set(l.pool, 8, THING); set(l.pool, 12, MOST); set(l.pool, 0x28, l.flags.data()); set(l.pool, 0x30, uint32_t(1));
    for (auto& t : l.all) t.kind = kind;
}
Thing* add(List& l, uint64_t model, Vec p, int after)
{
    for (size_t i = 0; i < MOST; ++i) if (!l.all[i].used) { auto& t = l.all[i]; const int kind = t.kind; t = Thing{}; t.kind = kind; t.used = true; t.model = model; t.p = p; t.serial = ++g_serial; t.comes = frame + after; show(l, i); return &t; }
    return nullptr;
}
// A thing's handle: which list, which place in it, and its serial, so that an old handle never names a new thing.
MS void handle_of(const uint8_t* v, uint64_t* id, uint32_t)
{
    if (locks != 1) wrong("the list of things is walked without the scripts' lock");
    const bool car = v[0x30] == 2; List& l = car ? cars : people; const size_t i = size_t(v - l.first) / THING;
    id[0] = uint64_t(car ? 2 : 3) << 32 | (i + 1); id[1] = l.all[i].serial;
}
Thing* of(uint64_t a, uint64_t b)
{
    const size_t i = uint32_t(a) - 1; const int kind = int(a >> 32); if ((kind != 2 && kind != 3) || i >= MOST) return nullptr;
    Thing& t = (kind == 2 ? cars : people).all[i]; return t.used && t.serial == b && frame >= t.comes ? &t : nullptr;
}
MS void lock(void* it) { if (it != g + 0x2000) wrong("another lock"); if (++locks != 1) wrong("locked twice"); }
MS void unlock(void* it) { if (it != g + 0x2000) wrong("another lock"); if (--locks != 0) wrong("unlocked twice"); }

// A vehicle's kind in the game's books, set by the function in its table.
MS void set_kind(uint8_t* v, int32_t kind)
{
    if (locks) wrong("a kind is set under the scripts' lock");
    Thing& t = cars.all[size_t(v - cars.first) / THING]; if (!t.used) wrong("the kind of a car that is gone is set");
    t.books = kind; set(v, 0xE8, uint32_t(kind) << 18 | 3);
}
int full(const List& l) { int n = 0; for (auto& t : l.all) n += t.used && t.full; return n; }
// The game's queue of vehicles to make (the request VISE makes).
MS uint32_t submit(const uint8_t* request, const void* callbacks, int32_t* status)
{
    if (!callbacks || word<uint32_t>(request, 0x60) != 9 || word<uint8_t*>(request, 0x68) != request + 0x70) wrong("the order for a car is not as VISE makes it");
    const uint64_t model = word<uint64_t>(request, 0); int ours = 0; for (auto& t : cars.all) ours += t.used && t.ordered && frame >= t.comes && t.books == 7;
    if (!models.count(model)) { *status = 3; return 0xFFFFFFFF; }
    if (ours >= 100) { *status = 2; ++g_too_many; return 0xFFFFFFFF; }   // (as in the game: at a hundred it takes no more orders)
    *status = 5; Vec p{word<float>(request, 0x20), word<float>(request, 0x24), word<float>(request, 0x28)};
    if (*g_car_kind != 9 && full(cars) >= 190) { ++g_waiting; return 7; }   // (as in the game: the order is taken and nothing comes)
    if (auto* t = add(cars, model, p, 3 + int(g_serial % 5))) { t->ordered = true; t->full = *g_car_kind != 9; }
    return 7;
}
MS bool no() { return false; }
MS void nothing() {}
uint8_t g_record[0x400], g_functions[0x100], g_program[0x200], g_thread[0x100], g_other[0x100], g_poor[0x100], g_no_program[0x200], g_block[0x1500], g_table[24], g_module[0x40]; vector<uint8_t> g_tasks(300 * 136);
void* g_teb[64]; void* g_tls[64];
MS void* program_of(void* thread) { if (thread == g_poor) return g_no_program; if (thread != g_thread && thread != g_other) wrong("another script's program is asked for"); return g_program; }
MS void* the_record() { return g_record; }

// ---- its commands ----
struct Ctx { uint64_t* args; uint64_t* result; int32_t n, pad; };
struct Native { uint64_t hash; string name; uint64_t calls = 0; }; vector<Native> natives;
float fl(uint64_t v) { const uint32_t w = uint32_t(v); float f; memcpy(&f, &w, 4); return f; }
uint64_t bits(float f) { uint32_t w; memcpy(&w, &f, 4); return w; }
Vec vec(const uint64_t* a) { return {fl(a[0]), fl(a[0] >> 32), fl(a[1])}; }
void give(uint64_t* r, Vec v) { r[0] = bits(v.x) | bits(v.y) << 32; r[1] = bits(v.z); }

std::set<std::pair<const Thing*, uint64_t>> seated;   // (the person and their serial: a place in the list is used again)
MS void native(Ctx* c, uint32_t index)
{
    Native& n = natives[index]; ++n.calls; const uint64_t* a = c->args; uint64_t* r = c->result;
    auto want = [&](int32_t least) { if (c->n < least) wrong(n.name + " called with " + std::to_string(c->n) + " values, not " + std::to_string(least)); };
    auto thing = [&]() -> Thing* { want(2); return of(a[0], a[1]); };
    switch (n.hash) {
    case 0x030EFF3E882056A7: r[0] = uint32_t(frame); break;                       // GET_FRAME_COUNT
    case 0x582C0998B0981713: r[0] = uint32_t(g_clock * 1000); break;              // GET_GAME_TIMER
    case 0x6471F11FF69D8A77: r[0] = 3ull << 32 | 1; r[1] = people.all[0].serial; break;   // PLAYER_PED_ID
    case 0x0430B50DC8065BD9: r[0] = world_shown; break;                           // IS_SCREEN_FADED_IN
    // (the second one is refused four times, as Tequila 0.8.1 once did between two parts: the add-on has to ask again)
    case 0xD81D29F467466460: want(8); { static int asks = 0; if (++asks > 1 && asks < 6) { r[0] = 0; break; } } camera = true; cam = vec(a + 1); cam_turn = vec(a + 3); cam_fov = fl(a[5]); r[0] = 77; break;   // CREATE_CAMERA_WITH_PARAMS
    case 0x611B6219061182BE: { want(4); if (a[0] != 77) wrong("another camera is moved"); const Vec p = vec(a + 1); camera_moved = std::fabs(p.x - cam.x) + std::fabs(p.y - cam.y) > 1e-4f; cam = p; } break;   // SET_CAM_COORD
    case 0xF52878E69C20597E: want(5); cam_turn = vec(a + 1); break;               // SET_CAM_ROT
    case 0x13D4BE90ACAD1FDA: give(r, cam); break;                                 // GET_FINAL_RENDERED_CAM_COORD
    case 0x7A22D9359FD97A42: give(r, cam_turn); break;                            // GET_FINAL_RENDERED_CAM_ROT
    case 0xE1AF7095FB508868: r[0] = bits(camera ? cam_fov : 60.0f); break;        // GET_FINAL_RENDERED_CAM_FOV
    case 0x04D21127C5AD3A60: want(4); hour = int(a[0]); break;                    // SET_CLOCK_TIME
    case 0x3D4E6E6637D30DF7: r[0] = uint32_t(hour); break;                        // GET_CLOCK_HOURS
    case 0x47DC2440B1E9DDCE: r[0] = 0; break;                                     // GET_CLOCK_MINUTES
    case 0x01F6A4A5A6E8B0E5: want(7); weather = uint32_t(a[0]) ^ 0x5A5A; break;   // SET_WEATHER_TYPE (told by another number)
    case 0x4358CD16B414BD51: case 0x09D5557CAEFDE2C9: r[0] = weather; break;      // GET_PREV_, GET_NEXT_WEATHER
    case 0x40D0E830AEC0755A: want(4); r[0] = 1; break;                            // LOAD_SCENE_START_SPHERE
    case 0xA3F8F868F6F608E4: r[0] = 1; break;                                     // IS_LOAD_SCENE_LOADED
    case 0x9DB903CF05D701C5: want(2); models.insert(a[0]); break;                 // REQUEST_MODEL
    case 0x622A2E49ED7C4747: want(1); r[0] = models.count(a[0]); break;           // HAS_MODEL_LOADED
    case 0xD1F0E9882BD42914: r[0] = thing() != nullptr; break;                    // DOES_ENTITY_EXIST
    case 0x6C660BB25792A0F9: if (auto* t = thing()) give(r, t->p); break;         // GET_ENTITY_COORDS
    case 0x3CD34B701F635079: if (auto* t = thing()) give(r, t->r); break;         // GET_ENTITY_ROTATION
    case 0x6DEF2C9A2589560C: if (auto* t = thing()) r[0] = t->model; break;       // GET_ENTITY_MODEL
    case 0xA3DF0FC3F6E71CA9: want(8); if (auto* t = thing()) { t->p = vec(a + 2); t->strayed = 0; } break;   // SET_ENTITY_COORDS_AND_HEADING_NO_OFFSET
    case 0x0121BBE16337CEB2: want(6); if (auto* t = thing()) t->r = vec(a + 2); break;   // SET_ENTITY_ROTATION
    case 0x294E68AB82610485: want(3); if (auto* t = thing()) t->held = a[2] != 0; break; // FREEZE_ENTITY_POSITION
    case 0xF7D1A79123E63D77: want(4); if (auto* t = thing()) t->script |= t->kind != 2 || !t->ordered || t->books == 5; break;    // SET_ENTITY_AS_MISSION_ENTITY
    case 0x492847A4521D779D: r[0] = 5; break;                                     // GET_ENTITY_POPULATION_TYPE
    case 0x73B58F071DF56F62: case 0x066C9A3A33F10EBF: {                           // DELETE_VEHICLE, DELETE_PED (a pointer to the handle)
        want(1); auto* id = reinterpret_cast<uint64_t*>(a[0]); auto* t = of(id[0], id[1]);
        if (t && t->player) wrong("the player is deleted");
        if (t && !t->script && !t->ordered) wrong("a thing that is not the script's is deleted");
        if (t && t->script) { List& l = t->kind == 2 ? cars : people; t->used = false; l.flags[size_t(t - l.all.data())] = 0; }
        id[0] = id[1] = 0;                                                        // (a car that was ordered stays, as seen in the game, until its kind lets the script own it)
    } break;
    case 0x2FAB58182347222A: want(3); for (int i = 1; i < 3; ++i) { if (a[i] % 16) wrong("a corner's place is no multiple of 16"); auto* c = reinterpret_cast<float*>(a[i]); const float s = i == 1 ? -1.0f : 1.0f; c[0] = s; c[1] = s * (2 + float(a[0] % 7) / 4); c[2] = s * (0.6f + float(a[0] % 5) / 20); c[3] = 0; } r[0] = 1; break;   // GET_MODEL_DIMENSIONS
    case 0xD742B065B5269106: want(1); break;                                      // SET_MODEL_AS_NO_LONGER_NEEDED
    case 0x73934974EDACB3CB: if (auto* t = thing()) r[0] = t->player; else wrong("a person who is not there is asked about"); break;   // IS_PED_A_PLAYER
    case 0xE2DA35F466854298: if (auto* t = thing()) r[0] = seated.count({t, t->serial}); break;   // IS_PED_IN_ANY_VEHICLE
    case 0x61E3F9C208A4F29D: want(5); if (auto* t = thing()) { if (auto* car = of(a[2], a[3]); car && car->kind == 2) seated.insert({t, t->serial}); else wrong("somebody is put into a car that is not there"); } break;   // SET_PED_INTO_VEHICLE
    case 0x566D8862467FF9E2: case 0x273014C35F437051: case 0x805BFB3500369134: r[0] = thing() != nullptr; break;   // IS_PED_HUMAN, _READY_TO_RENDER, IS_ENTITY_VISIBLE
    case 0x1E5C6769E414BD3C: want(5); r[0] = uint32_t(a[2]) | 1ull << 32; break;   // REQUEST_SCENARIO_TYPE_FOR_PED (a number to ask with)
    case 0xD1BF6B5B6BD836B2: want(1); r[0] = a[0] != 0; break;                    // HAS_SCENARIO_TYPE_LOADED
    case 0xCB50C32EB2E09E03: want(12); if (auto* t = thing()) { t->about = uint32_t(a[2]); t->goes = 0; t->p = vec(a + 3); t->strayed = 0; } break;   // TASK_START_SCENARIO_AT_POSITION
    case 0x7F07AEBCA854B5CF: if (auto* t = thing()) r[0] = t->about != 0; break;  // IS_PED_USING_ANY_SCENARIO
    case 0x834CDF67555CB075: if (auto* t = thing()) t->about = 0, t->goes = 0; break;   // CLEAR_PED_TASKS_IMMEDIATELY
    case 0x126CE6A66E641EC1: if (auto* t = thing()) t->about = 0, t->goes = 0; break;   // TASK_STAND_STILL
    case 0xF9862919B940D57E: want(3); r[0] = bits(fl(a[2]) * 1.6f); break;        // (how fast somebody goes at a blend ratio)
    case 0xB0E190742894A84B: want(12); if (auto* t = thing()) t->about = 0, t->to = vec(a + 2), t->goes = fl(a[4]) * 1.6f; break;   // TASK_GO_STRAIGHT_TO_COORD
    case 0xD464F8E521B3E7B4: if (auto* t = thing()) r[0] = t->goes > 0 && !t->held; break;   // IS_PED_WALKING
    case 0xC876053467457493: if (auto* t = thing()) r[0] = t->outfit; break;      // GET_EQUIPPED_OUTFIT_FOR_PED
    case 0x895DCFB4698674C9: want(3); if (auto* t = thing(); t && a[2] % 3 == 0) { t->tall = 1.4f + float(a[2]) / 500; r[0] = 1; } break;   // SET_PED_SIZE
    case 0x8DEE048BE2B6E330: if (auto* t = thing()) r[0] = bits(t->tall); break;  // GET_PED_HEIGHT
    case 0x84FAC91ED5FE7B56: {                                                    // CREATE_PED_OUTFIT_VARIANT
        want(14); if (uint32_t(a[13]) != task_token) wrong("a person is asked for in task " + std::to_string(uint32_t(a[13])) + ", not " + std::to_string(task_token));
        const bool none = *g_person_kind != 5 && full(people) >= 148; g_waiting += none;   // (the task is there and nobody comes)
        auto* t = none ? nullptr : add(people, a[0], vec(a + 1), 4 + int(g_serial % 7)); if (t) { t->outfit = uint32_t(a[8]); t->full = *g_person_kind != 5; t->owned = true; }
        if (std::count_if(people.all.begin(), people.all.end(), [](auto& x) { return x.used && x.owned; }) >= 400) wrong("the scripts own more than the game has places for");
        r[0] = reinterpret_cast<uint64_t>(g_tasks.data()); r[1] = 0;
    } break;
    default: break;   // (it has no answer the flight needs: switches, wishes)
    }
}

// ---- the program's code: what the add-on looks for, each made so that it can be run where it is run ----
void build(const string& profiles)
{
    std::ifstream f(profiles + "/natives.1.0.2.1.json"); std::stringstream s; s << f.rdbuf(); const string text = s.str(); size_t at = 0;
    const uint32_t common = room(64); Code(common).hex("89 C2 48 B8").put(&native).hex("FF E0");   // mov edx,eax; mov rax,native; jmp rax
    auto value = [&](const char* key) { at = text.find(key, at); if (at == string::npos) return string(); at = text.find('"', text.find(':', at)) + 1; return text.substr(at, text.find('"', at) - at); };
    while (true) {
        const string hash = value("\"hash\""); if (hash.empty()) break;
        const string name = value("\"name\""), rva = value("\"rva\""); const uint32_t r = uint32_t(strtoul(rva.c_str(), nullptr, 16)); if (!r) continue;
        Code(r).hex("B8").put(uint32_t(natives.size())).hex("E9"); rel(r + 6, common); natives.push_back({strtoull(hash.c_str(), nullptr, 16), name});
    }
    if (natives.empty()) wrong("no natives in " + profiles);

    Code(TICK).hex("41 57 41 56 41 55 41 54 56 57 55 53 48 81 EC D8 04 00 00  48 81 C4 D8 04 00 00 5B 5D 5F 5E 41 5C 41 5D 41 5E 41 5F C3");
    // (the game's holds on tasks: only so many, each in an empty place; given back by the place it was written in)
    static MS void (*const pin)(uint32_t*, void*) = [](uint32_t* h, void*) MS { if (h[0]) wrong("a hold written over another"); if (++g_holds > 2100) wrong("the game's holds are used up"); h[0] = 0x80000002; };
    static MS void (*const unpin)(uint32_t*) = [](uint32_t* h) MS { if (h[0] != 0x80000002) wrong("a hold given back that was none"); --g_holds; h[0] = 0; };
    Code(PIN).hex("48 B8").put(pin).hex("FF E0"); Code(UNPIN).hex("48 B8").put(unpin).hex("FF E0");
    Code(0x00CB6F80).hex("48 B8").put(&set_kind).hex("FF E0"); g_table_of_functions[0x310 / 8] = g + 0x00CB6F80;
    Code(0x004A90C0).hex("31 C0 C3");   // (how a vehicle looks: not known of any)
    Code(PHASE).hex("8B 51 18 48 8B 41 08 C3");
    auto leads = [](const void* f) { const uint32_t r = room(16); Code(r).hex("48 B8").put(f).hex("FF E0"); return r; };   // mov rax,f; jmp rax
    // the script's resource container: two calls, the second gives a record
    { const uint32_t r = room(64); Code(r).hex("56 48 83 EC 30 48 8D 74 24 2C 48 89 F1 E8 ?? ?? ?? ?? 8B 0E E8 ?? ?? ?? ?? 48 85 C0 74 07 48 8B 80 78 03 00 00 48 83 C4 30 5E C3"); rel(r + 14, leads(reinterpret_cast<void*>(&nothing))); rel(r + 21, leads(reinterpret_cast<void*>(&the_record))); }
    // the queue of vehicles: its first question is answered with no, which leads to our own
    { const uint32_t r = room(256); Code c(r);
      c.hex("41 56 56 57 53 48 81 EC 68 08 00 00 C5 78 29 BC 24 50 08 00 00 C5 78 29 B4 24 40 08 00 00 C5 78 29 AC 24 30 08 00 00 C5 78 29 A4 24 20 08 00 00 C5 78 29 9C 24 10 08 00 00 C5 78 29 94 24 00 08 00 00 C5 78 29 8C 24 F0 07 00 00 C5 78 29 84 24 E0 07 00 00 C5 F8 29 BC 24 D0 07 00 00 C5 F8 29 B4 24 C0 07 00 00 48 89 CB 31 C9 4C 89 C6 48 89 D7 41 C7 00 00 00 00 00 E8");
      const uint32_t first = uint32_t(c.at - g); c.hex("?? ?? ?? ?? 84 C0 0F 84"); const uint32_t leave = uint32_t(c.at - g);
      c.hex("?? ?? ?? ?? 48 89 D9 31 D2 E8 ?? ?? ?? ?? 84 C0 0F 84 ?? ?? ?? ?? 48 89 D9 31 D2 E8 ?? ?? ?? ?? 84 C0 0F 84 ?? ?? ?? ??");
      rel(first, leads(reinterpret_cast<void*>(&no))); rel(leave, uint32_t(c.at - g));
      c.hex("48 89 D9 48 89 FA 49 89 F0").call(reinterpret_cast<void*>(&submit)).hex("48 81 C4 68 08 00 00 5B 5F 5E 41 5E C3"); }
    // the two lists, the handles, the lock (game_cars.cpp)
    auto list = [](const char* loop, List& l) { const uint32_t r = room(64), p = room(8); Code(r).hex(loop); rel(r + 9, p); set(g, p, l.self); };
    list("56 57 48 83 EC 28 48 8B 35 ?? ?? ?? ?? 8B 7E 0C 85 FF 74 3F", cars); list("56 57 48 83 EC 28 48 8B 05 ?? ?? ?? ?? 8B 78 0C 85 FF 74 4F", people);
    Code(room(64)).hex("56 57 53 48 83 EC 20 C5 F8 57 C0 44 89 C3").call(reinterpret_cast<void*>(&handle_of)).hex("48 83 C4 20 5B 5F 5E C3");
    { const uint32_t r = room(128); Code(r).hex("56 57 53 48 83 EC 50 83 79 10 00 48 89 CE 78 57 48 8D 3D ?? ?? ?? ?? 48 89 F9 E8 ?? ?? ?? ?? 48 8B 06 48 8D 54 24 30 48 8D 5C 24 40 C5 F8 10 00 C5 FA 10 50 10 8B 48 20 4C 8B 48 18");
      g[r + 0x62] = 0xE9; rel(r + 0x13, 0x2000); rel(r + 0x1B, leads(reinterpret_cast<void*>(&lock))); rel(r + 0x63, leads(reinterpret_cast<void*>(&unlock))); }
    // where an order's kind is written: a person's with an outfit, and a car's
    { const uint32_t r = room(32); Code(r).hex("66 C7 06 01 00 C7 46 04 07 00 00 00 C6 46 08 06"); g_person_kind = g + r + 3; }
    { const uint32_t r = room(32); Code(r).hex("48 B8 05 00 00 00 07 00 00 00 48 89 86 34 06 00 00 66 C7 86 44 06 00 00 06 00"); g_car_kind = g + r + 24; }
    // the four places where the game uses a part without looking for it (the add-on leads their calls by its own code, near the program)
    for (const char* gap : {"8B 88 9C 00 00 00 E8 ?? ?? ?? ?? 84 DB 74 0E F0 81 48 10 00 01 00 00", "8A 80 E8 07 00 00 F6 D0 A8 03 0F 84 ?? ?? ?? ?? 89 D9 E8 ?? ?? ?? ?? F6 40 28 04",
             "83 FF 18 74 ?? 41 8B 8E 9C 00 00 00 E8 ?? ?? ?? ?? 48 8B 48 28 48 85 C9", "4C 89 7C 24 78 E8 ?? ?? ?? ?? 4C 89 F9 89 C5 E8 ?? ?? ?? ?? 40 84 ED 75"}) Code(room(64)).hex(gap);
    // the game's times of its update and its wait for the drawing, and where it writes and reads them
    { const uint32_t r = room(64), b = room(32), w = room(64); Code(r).hex("48 8D 05 ?? ?? ?? ?? 8B 00 B9 CD CC CC CC 4C 8B 05 ?? ?? ?? ?? 4C 2B 05 ?? ?? ?? ?? 48 8D 15 ?? ?? ?? ?? 48 0F AF C8 48 C1 E9 22"); rel(r + 3, w + 16); rel(r + 17, w + 8); rel(r + 24, w); rel(r + 31, w);
      Code(b).hex("48 8B 06 48 8D 0D ?? ?? ?? ?? 48 89 04 F9 48 83 C4 28 5F 5E C3"); rel(b + 6, w + 24); g_waits = g + w; }
    // an outfit's value: the outfit itself in the first number
    Code(room(64)).hex("56 48 83 EC 20 48 89 CE 48 B8 00 00 00 00 00 00 03 FF 44 89 01 48 89 41 04 48 83 C4 20 5E C3");
    const uint32_t program_at = leads(reinterpret_cast<void*>(&program_of));

    // a script's thread data, and its program with the task that makes people as its 200th record
    set(g_thread, 0, g_functions); set(g_functions, 0x20, g + program_at); set(g_thread, 8, g_record); set(g_record, 0x344, 1u); set(g_record, 0x378, g_record);
    // (and two more scripts: one with the same program, and one that has no task that makes people)
    for (auto* other : {g_other, g_poor}) { set(other, 0, g_functions); set(other, 8, g_record); }
    set(g_block, 0x1454, 5u); set(g_block, 0x1478, g_thread); g_tls[3] = g_block; g_teb[11] = g_tls;   // (gs:[58h], the fourth slot)
    set(g_program, 0x144, 1u); set(g_program, 0x148, g_table); set(g_table, 0, g_module); set(g_table, 16, 5000u); set(g_table, 20, 5300u); set(g_module, 0x30, g_tasks.data());
    set(g_tasks.data(), 200 * 136 + 0x10, 0x50C400F33D4A0D55ull); task_token = 5200;

    // last of all its header: the add-on finds it by that. One section, all of it code that can be written to.
    set(g, 0x3C, 0x80u); set(g, 0x80, 0x4550u); set<uint16_t>(g, 0x86, 1); set(g, 0x88, STAMP); set<uint16_t>(g, 0x94, 240); set(g, 0x80 + 24 + 56, SIZE);
    uint8_t* section = g + 0x80 + 24 + 240; set(section, 8, SIZE - 0x1000); set(section, 12, 0x1000u); set(section, 36, 0xE0000020u);
    __atomic_store_n(reinterpret_cast<uint16_t*>(g), uint16_t(0x5A4D), __ATOMIC_SEQ_CST);
}
// The game moves people who are held, now and then: a bird that waited under the ground after its flight came up and flew through the picture.
// And who walks may be shoved off their way. So while the camera flies, somebody of the full kind who waits under the ground is put beside the camera
// every 2 s, and a second later somebody who goes by themselves 8 m aside: each has to be told their place again within 0.8 s.
int g_strayed[2] = {};
void stray()
{
    static size_t next = 0; static int soon = 0;
    for (auto& t : people.all) if (t.used && t.strayed && ++t.strayed > 100) wrong(string(t.held ? "somebody who waited under the ground came up" : "somebody was shoved off their way") + ", and was not put back (model " + std::to_string(t.model) + ")");
    if (++soon % 125) return;
    const bool walker = soon % 250 == 0;
    for (size_t n = 0; n < MOST; ++n) {
        auto& t = people.all[next = (next + 1) % MOST]; if (!t.used || !t.owned || !t.full || t.held == walker || (t.p.z <= -100) == walker || seated.count({&t, t.serial}) || frame < t.comes + 250) continue;
        if (walker && t.about) continue;   // (who is about something is where that is, and is looked at only to be told again)
        t.p = walker ? Vec{t.p.x + 8, t.p.y, t.p.z} : Vec{cam.x + 20, cam.y, cam.z}; t.strayed = 1; ++g_strayed[walker]; return;
    }
}
} // namespace

// (goes before the C library's, for the add-on: all but the program itself is refused when it stands for the driver's memory)
extern "C" __attribute__((visibility("default"))) ssize_t process_vm_readv(pid_t pid, const iovec* to, unsigned long n, const iovec* from, unsigned long m, unsigned long how) noexcept
{
    static const bool cards = getenv("STANDIN_CARD_MEMORY") != nullptr; const auto* at = static_cast<const uint8_t*>(from->iov_base);
    if (cards && g && (at < g || at >= g + SIZE)) { errno = EFAULT; return -1; }
    return syscall(SYS_process_vm_readv, pid, to, n, from, m, how);
}

// Where the program goes: anywhere, or in the middle of 5 GB that are held, as a program is put into memory in steps of 64 KB.
uint8_t* place()
{
    constexpr size_t HALF = 5ull << 29, STEP = 0x10000; const int how = MAP_PRIVATE | MAP_ANONYMOUS | MAP_NORESERVE;
    const bool holds = getenv("STANDIN_HOLDS_ALL") != nullptr;
    void* got = mmap(nullptr, holds ? 2 * HALF : SIZE, holds ? PROT_NONE : PROT_READ | PROT_WRITE, how, -1, 0); if (got == MAP_FAILED) wrong("no memory");
    if (!holds) return static_cast<uint8_t*>(got);
    auto* at = reinterpret_cast<uint8_t*>((reinterpret_cast<uintptr_t>(got) + HALF) & ~(STEP - 1));
    if (mprotect(at, SIZE, PROT_READ | PROT_WRITE) != 0) wrong("no memory for the program");
    return at;
}

int main(int, char** argv)
{
    setvbuf(stdout, nullptr, _IOLBF, 0); const char* root = getenv("LARP_ROUTE_HOST_DIR"); if (!root) wrong("started without LARP_ROUTE_HOST_DIR");
    // (a game may have to be alone in its process for what it does first: the add-on waits for its first thread)
    usleep(300000); if (const auto run = std::distance(std::filesystem::directory_iterator("/proc/self/task"), {}); run != 1) wrong("the add-on has started before the game's own first thread");
    std::thread([] {}).join();
    g = place();
    make(cars, 2); make(people, 3); add(people, 1, {-500, -500, 10}, 0)->player = true;
    for (int i = 0; i < 7; ++i) { add(cars, 100 + i, {-700.0f + i * 9, -480, 3}, 0); add(people, 200 + i, {-690.0f + i * 9, -470, 3}, 0); }   // (the game's own)
    build(string(root) + "/profiles");
    // (a build puts the code in place first and lets it run later: the add-on may already have found it)
    usleep(1500000); if (mprotect(g, SIZE, PROT_READ | PROT_WRITE | PROT_EXEC) != 0) wrong("the code can't be run");
    if (syscall(SYS_arch_prctl, ARCH_SET_GS, g_teb) != 0) wrong("no gs register");
    const char* fast = getenv("STANDIN_FAST"); const double speed = fast ? atof(fast) : 1; const auto script = reinterpret_cast<MS void (*)(void*)>(g + TICK);
    const char* n_times = getenv("STANDIN_FASTER"); const int faster = n_times ? std::max(1, atoi(n_times)) : 1; const char* results = getenv("LARP_BENCH_RESULTS");
    const double from = now(); double last = from, next_own = 30;
    printf("the stand-in game runs (%s)\n", argv[0]);
    while (true) {
        if (faster > 1 && !g_ns && frame % 10 == 0 && results && access(results, F_OK) == 0) { timespec t; clock_gettime(CLOCK_MONOTONIC, &t); g_ns = t.tv_sec * 1000000000ll + t.tv_nsec; }   // (the add-on finds its way into the game in real time)
        if (g_ns) { usleep(8000 / faster); g_ns += 8000000; } else usleep(8000);
        ++frame; const double t = now(), dt = t - last; last = t; g_clock += dt * (camera_moved ? 1 : speed);
        // (of 8 ms: 4 update, 2 wait, 1 update, 1 asleep before the next one)
        set(g_waits, 0, int64_t((t - dt / 2) * 1e7)); set(g_waits, 8, int64_t((t - dt / 4) * 1e7)); set(g_waits, 16, frame);
        set(g_waits, 24 + (frame - 1) % 5 * 8, int64_t(dt * 7 / 8 * 1e7)); set(g_waits, 24 + frame % 5 * 8, int64_t(t * 1e7));
        const bool camera_flies = camera_moved; camera_moved = false;
        if (camera_flies) stray(); else for (auto& t : people.all) t.strayed = 0;   // (between two places nobody is seen)
        world_shown = t - from > 4;
        if (t - from > next_own) { next_own += 20; add(people, 300, {cam.x + 20, cam.y, cam.z}, 0); }   // (it makes one of its own people now and then)
        for (List* l : {&cars, &people}) for (size_t i = 0; i < MOST; ++i) { auto& x = l->all[i]; if (x.used && !x.held && frame >= x.comes && x.p.z > 60) x.p.z -= float(9.8 * dt); show(*l, i); }
        for (auto& x : people.all) if (x.used && x.goes > 0 && !x.held && frame >= x.comes) {   // (who was told to go somewhere goes there)
            const float dx = x.to.x - x.p.x, dy = x.to.y - x.p.y, far = std::hypot(dx, dy), by = std::min(far, x.goes * float(dt)); if (far > 0.01f) x.p.x += dx / far * by, x.p.y += dy / far * by;
        }
        // (more than once a frame, as the game may. After some seconds the script that ran stops and another one goes on, seen in the real game; a third one,
        // which can't make people, is always the first: the flight has to go to the one that can, at once)
        for (auto* now_runs : {frame > 1000 ? g_poor : g_thread, frame / 1300 % 2 ? g_other : g_thread, frame / 1300 % 2 ? g_other : g_thread}) { set(g_block, 0x1478, now_runs); script(now_runs); }
        if (results && frame % 100 == 0) {
            std::ifstream f(results); std::stringstream s; s << f.rdbuf(); const string said = s.str();
            if (said.find("bench route: finished") != string::npos || said.find("FAILED") != string::npos) break;
        }
        if (t - from > 1200) wrong("no end after 20 minutes");
    }
    if (*g_person_kind != 1 || *g_car_kind != 6) wrong("the game's own orders are left with another kind");
    printf("people who came up from under the ground and were put back: %d, who were shoved off their way: %d\n", g_strayed[0], g_strayed[1]);
    printf("orders that never came: %d\n", g_waiting);
    printf("orders refused at the hundred: %d\n", g_too_many);
    for (auto& n : natives) if (n.calls) printf("called %s %lu\n", n.name.c_str(), static_cast<unsigned long>(n.calls));
    fflush(stdout); _exit(0);
}
