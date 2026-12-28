// The camera flight's host on Linux: what VISE's core is to bench.rs on Windows, for builds that run the Xbox Series
// game's own x86-64 code directly (nativ64 and the builds made from it). It is in libltl-flight.so with bench.rs, put
// into the game with LD_PRELOAD, and works the way the Windows add-on does:
//   - the game's program is found in memory by its PE header (its size and time stamp say which profile is its: the same
//     VISE profiles the Windows add-on reads, profiles/<build>.json and natives.<build>.json),
//   - the game's script interpreter is hooked where the profile says (script_tick: its address and first bytes),
//   - bench.rs runs inside one game script's turn, once a frame, as a VISE plugin does: a game command (a native) is
//     called by its handler's address from natives.<build>.json, on the game's own script thread.
// The game's code keeps Windows' calling convention (ms_abi) and its thread data under the gs register, as nativ64 gives it.
// Nothing here writes anything but the one hook, and only in a game whose program and bytes match a profile.
#include <algorithm>
#include <atomic>
#include <cstdarg>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <dlfcn.h>
#include <cstring>
#include <dirent.h>
#include <mutex>
#include <string>
#include <sys/mman.h>
#include <sys/random.h>
#include <sys/syscall.h>
#include <thread>
#include <unistd.h>
#include <unordered_map>
#include <vector>

#define MS __attribute__((ms_abi))
#include "other_hook.hpp"
#include "near_memory.hpp"
#include "own_memory.hpp"

extern "C" void ltl_game_at(uint64_t base);
extern "C" int32_t ltl_outfit(uint64_t model, uint32_t outfit, uint32_t* out);   // (game_cars.cpp: the game's value for an outfit of a model, 3 numbers; 0: none)
extern "C" uint64_t* ltl_task_holder();   // (game_cars.cpp)
#define OUT extern "C" __attribute__((visibility("default")))

// The C++ library is built into this file (build.rs); its start asks for calls that only newer systems have. They are
// answered here, or the add-on would not load on Ubuntu 22.04 or Debian 12 (the card timer does the same).
#define OLDER extern "C" __attribute__((visibility("hidden"), used))
OLDER unsigned long __isoc23_strtoul(const char* s, char** end, int base) { static auto real = reinterpret_cast<unsigned long (*)(const char*, char**, int)>(dlsym(RTLD_DEFAULT, "strtoul")); return real(s, end, base); }
OLDER float hypotf(float a, float b) { return static_cast<float>(__builtin_sqrt(double(a) * a + double(b) * b)); }   // (scene.rs; as the C library's own does since 2.35)
OLDER uint32_t arc4random(void) { uint32_t x = 0; if (getrandom(&x, sizeof x, 0) != sizeof x) abort(); return x; }

namespace {

// ---- what bench.rs's lib.rs knows of VISE (the same layout, lib.rs's HostApi) ----
struct StrView { const uint8_t* data; size_t len; };
struct Handle { uint32_t id, generation; };
using TickFn = void (*)(void* user, double dt);
struct NativeCtx { uint32_t size, arg_count, return_count, flags; uint64_t args[32]; uint64_t returns[4]; };
struct HostApi {
    uint32_t size; uint16_t abi_major, abi_minor; void* ctx;
    void (*log)(void*, int32_t, StrView);
    int32_t (*register_tick)(void*, TickFn, void*, Handle*);
    int32_t (*unregister_tick)(void*, Handle);
    const void* query_capability; const void* register_ui; const void* unregister_ui;
    int32_t (*invoke_native)(void*, uint64_t, NativeCtx*);
    const void* invoke_interface; const void* resolve_native_name;
};
using InitFn = int32_t (*)(const void* host, void* info);
constexpr int32_t kOk = 0, kUnavailable = 5, kNoSuchNative = 6;

// ---- the game's side ----
struct GameNativeCtx { uint64_t* args; uint64_t* result; int32_t arg_count; int32_t reserved; };
using InterpFn = MS void (*)(void* script_thread);
using HandlerFn = MS void (*)(GameNativeCtx*);
using ContainerFn = MS void* (*)();

// (never taken apart: the add-on is in every program a build starts, and in one that ends at once its thread still reads this)
std::string& root_folder() { static auto* s = new std::string; return *s; }
FILE* g_log = nullptr; std::mutex g_log_lock;
InitFn g_init = nullptr;
std::atomic<TickFn> g_tick{nullptr}; void* g_tick_user = nullptr;
uintptr_t g_base = 0; uint32_t g_size = 0;
InterpFn g_orig = nullptr; ContainerFn g_container = nullptr;
std::unordered_map<uint64_t, uint32_t> g_natives;   // hash -> handler's place in the program
std::atomic<uintptr_t> g_pinned{0}; std::atomic<int64_t> g_pinned_seen{0}; int64_t g_last_tick = 0;
// One turn a game frame, as VISE's scheduler gives its plugins (bench.rs counts a turn as a frame): the interpreter may run
// a script more than once a frame, so the flight turns only when the game's own frame count (GET_FRAME_COUNT) moved on.
constexpr uint64_t GET_FRAME_COUNT = 0x030EFF3E882056A7ULL; int32_t g_last_frame = -1;
int32_t host_invoke_native(void*, uint64_t hash, struct NativeCtx* c);
std::atomic<uint64_t> g_interp_calls{0}, g_ticks{0};
thread_local bool t_in_tick = false;
uintptr_t g_script = 0;   // the game script whose turn it is, while the flight has its tick

// Numbers from text, by hand: the C library's own (strtoul, sscanf) are asked for by newer names on new systems, which an
// older system's does not have (the Lab's libraries load on C libraries from 2.34 on).
uint64_t number(const std::string& s, int base, size_t* used = nullptr)
{
    size_t i = 0; while (i < s.size() && (s[i] == ' ' || s[i] == '"')) ++i;
    if (base == 16 && i + 1 < s.size() && s[i] == '0' && (s[i + 1] == 'x' || s[i + 1] == 'X')) i += 2;
    uint64_t v = 0;
    for (; i < s.size(); ++i) {
        const char c = s[i]; int d = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : 99;
        if (d >= base) break;
        v = v * uint64_t(base) + uint64_t(d);
    }
    if (used) *used = i;
    return v;
}

int64_t now_ns() { timespec t{}; clock_gettime(CLOCK_MONOTONIC, &t); return int64_t(t.tv_sec) * 1000000000 + t.tv_nsec; }

void say(const char* fmt, ...) __attribute__((format(printf, 1, 2)));
void say(const char* fmt, ...)
{
    char line[1024]; va_list a; va_start(a, fmt); vsnprintf(line, sizeof line, fmt, a); va_end(a);
    std::lock_guard<std::mutex> l(g_log_lock);
    fprintf(stderr, "ltl-flight: %s\n", line); fflush(stderr);
    if (g_log) { fprintf(g_log, "%s\n", line); fflush(g_log); }
}

// Memory read without a fault when it is not there (own_memory.hpp).
bool peek(uintptr_t at, void* into, size_t n)
{
    return at != 0 && ltl::read_own(reinterpret_cast<const void*>(at), into, n);
}
template <class T> bool peek(uintptr_t at, T& v) { return peek(at, &v, sizeof v); }

std::string read_file(const std::string& path)
{
    std::string s; FILE* f = fopen(path.c_str(), "rb"); if (!f) return s;
    char buf[65536]; size_t n; while ((n = fread(buf, 1, sizeof buf, f)) > 0) s.append(buf, n); fclose(f); return s;
}
// The text after "key": in a JSON file, as a string (without its quotes) or a number; from `from` on.
std::string json_value(const std::string& text, const std::string& key, size_t from = 0, size_t* end = nullptr)
{
    auto at = text.find("\"" + key + "\"", from); if (at == std::string::npos) return {};
    at = text.find(':', at); if (at == std::string::npos) return {};
    ++at; while (at < text.size() && (text[at] == ' ' || text[at] == '\n' || text[at] == '\r' || text[at] == '\t')) ++at;
    size_t stop;
    if (at < text.size() && text[at] == '"') { ++at; stop = text.find('"', at); }
    else { stop = text.find_first_of(",}\n", at); }
    if (stop == std::string::npos) return {};
    if (end) *end = stop;
    return text.substr(at, stop - at);
}
std::vector<int> bytes_of(const std::string& spaced)   // "41 57 ?? 56": -1 for ??
{
    std::vector<int> b; size_t i = 0;
    while (i < spaced.size()) {
        while (i < spaced.size() && spaced[i] == ' ') ++i;
        if (i >= spaced.size()) break;
        auto j = spaced.find(' ', i); if (j == std::string::npos) j = spaced.size();
        auto t = spaced.substr(i, j - i); b.push_back(t == "??" ? -1 : int(number(t, 16))); i = j;
    }
    return b;
}

struct Profile { std::string file, build; uint32_t image_size = 0, stamp = 0, tick_rva = 0, patch_len = 0; std::vector<int> prologue, context_scan, create_scan; };

std::vector<Profile> profiles()
{
    std::vector<Profile> all; auto dir = root_folder() + "/profiles";
    DIR* d = opendir(dir.c_str()); if (!d) { say("no profiles in %s", dir.c_str()); return all; }
    while (auto* e = readdir(d)) {
        std::string name = e->d_name;
        if (name.size() < 6 || name.compare(name.size() - 5, 5, ".json") != 0 || name.rfind("natives.", 0) == 0) continue;
        auto text = read_file(dir + "/" + name); Profile p; p.file = dir + "/" + name;
        p.build = json_value(text, "build"); p.image_size = uint32_t(number(json_value(text, "pe_image_size"), 10));
        p.stamp = uint32_t(number(json_value(text, "coff_timestamp"), 16));
        auto tick = text.find("\"script_tick\"");
        if (tick != std::string::npos) {
            p.tick_rva = uint32_t(number(json_value(text, "rva", tick), 16));
            p.prologue = bytes_of(json_value(text, "prologue", tick));
            p.patch_len = uint32_t(number(json_value(text, "patch_len", tick), 10));
        }
        auto ctx = text.find("\"script_context\"");
        if (ctx != std::string::npos) p.context_scan = bytes_of(json_value(text, "scan", ctx));
        auto create = text.find("\"vehicle_create\"");
        if (create != std::string::npos) p.create_scan = bytes_of(json_value(text, "scan", create));
        if (p.image_size && p.tick_rva && p.patch_len >= 14 && p.prologue.size() == p.patch_len) all.push_back(p);
        else say("profile %s left out: no script_tick that can be hooked", name.c_str());
    }
    closedir(d); return all;
}

bool load_natives(const Profile& p)
{
    auto text = read_file(root_folder() + "/profiles/natives." + p.build + ".json"); if (text.empty()) return false;
    size_t at = 0;
    while ((at = text.find("\"hash\"", at)) != std::string::npos) {
        size_t end = 0; auto hash = json_value(text, "hash", at, &end); auto rva = json_value(text, "rva", end);
        if (hash.empty() || rva.empty()) break;
        uint32_t r = uint32_t(number(rva, 16)); if (r && r < p.image_size) g_natives[number(hash, 16)] = r;
        at = end;
    }
    return !g_natives.empty();
}

struct Region { uintptr_t from, to; bool read; std::string perms; };
std::vector<Region> regions()
{
    std::vector<Region> all; auto text = read_file("/proc/self/maps"); size_t at = 0;
    while (at < text.size()) {
        auto eol = text.find('\n', at); if (eol == std::string::npos) eol = text.size();
        auto line = text.substr(at, eol - at); at = eol + 1;
        size_t n = 0; const uint64_t a = number(line, 16, &n); if (n >= line.size() || line[n] != '-') continue;
        size_t m = 0; const auto rest = line.substr(n + 1); const uint64_t b = number(rest, 16, &m);
        if (m + 5 > rest.size()) continue;
        const auto perms = rest.substr(m + 1, 4); all.push_back({uintptr_t(a), uintptr_t(b), perms[0] == 'r', perms});
    }
    return all;
}

// A loaded PE program in memory whose size and time stamp a profile has.
const Profile* find_game(const std::vector<Profile>& ps, uintptr_t& base)
{
    for (auto& r : regions()) {
        if (!r.read) continue;
        uint16_t mz = 0; uint32_t lfanew = 0, sig = 0, stamp = 0, size = 0;
        if (!peek(r.from, mz) || mz != 0x5A4D || !peek(r.from + 0x3C, lfanew) || lfanew > 0x1000) continue;
        if (!peek(r.from + lfanew, sig) || sig != 0x4550 || !peek(r.from + lfanew + 8, stamp) || !peek(r.from + lfanew + 24 + 56, size)) continue;
        for (auto& p : ps) if (p.image_size == size && p.stamp == stamp) { base = r.from; return &p; }
    }
    return nullptr;
}

bool bytes_at(uintptr_t at, const std::vector<int>& want)
{
    std::vector<uint8_t> got(want.size()); if (!peek(at, got.data(), got.size())) return false;
    for (size_t i = 0; i < want.size(); ++i) if (want[i] >= 0 && got[i] != uint8_t(want[i])) return false;
    return true;
}

// The one place in the game's readable code where a pattern stands, or 0 (none, or more than one).
uintptr_t locate(const std::vector<int>& pat)
{
    if (pat.empty() || pat[0] < 0) return 0;
    uintptr_t found = 0; int hits = 0;
    for (auto& r : regions()) {
        if (!r.read || r.perms.size() < 3 || r.perms[2] != 'x' || r.to <= g_base || r.from >= g_base + g_size) continue;
        auto from = reinterpret_cast<const uint8_t*>(std::max(r.from, g_base)), to = reinterpret_cast<const uint8_t*>(std::min(r.to, g_base + g_size));
        for (auto p = from; p + pat.size() <= to; ++p) {
            p = static_cast<const uint8_t*>(memchr(p, pat[0], size_t(to - p - pat.size() + 1))); if (!p) break;
            size_t i = 1; while (i < pat.size() && (pat[i] < 0 || p[i] == uint8_t(pat[i]))) ++i;
            if (i == pat.size()) { found = reinterpret_cast<uintptr_t>(p); ++hits; }
        }
    }
    return hits == 1 ? found : 0;
}

// ---- inside a game script's turn ----
uintptr_t gs_word(uint32_t off) { uintptr_t v; asm volatile("movq %%gs:(%1), %0" : "=r"(v) : "r"(uintptr_t(off))); return v; }
bool gs_set() { unsigned long b = 0; return syscall(SYS_arch_prctl, 0x1004 /*ARCH_GET_GS*/, &b) == 0 && b != 0; }

// The thread's block of the game's thread data that holds the running script (+0x1478), as VISE finds it.
uintptr_t title_block(void* script_thread)
{
    thread_local int t_gs = -1; thread_local int t_slot = -1;
    if (t_gs < 0) t_gs = gs_set() ? 1 : 0;
    if (!t_gs) return 0;
    uintptr_t tls = gs_word(0x58); if (!tls) return 0;
    auto check = [&](int i) { uintptr_t block = 0, thr = 0; return peek(tls + 8 * i, block) && peek(block + 0x1478, thr) && thr == uintptr_t(script_thread) ? block : uintptr_t(0); };
    if (t_slot >= 0) if (auto b = check(t_slot)) return b;
    for (int i = 0; i < 64; ++i) if (auto b = check(i)) { t_slot = i; return b; }
    return 0;
}
// A script that can take commands: its thread data names a thread, and its record a handler (VISE's two checks).
bool script_ready(uintptr_t block)
{
    uint32_t tid = 0xFFFFFFFFu; uintptr_t machine = 0, record = 0, handler = 0; uint32_t state = 7;
    if (!peek(block + 0x1454, tid) || tid == 0xFFFFFFFFu) return false;
    if (!peek(block + 0x1478, machine) || !peek(machine + 8, record) || !record) return false;
    if (!peek(record + 0x344, state) || state == 7 || !peek(record + 0x378, handler) || !handler) return false;
    return !g_container || g_container() != nullptr;   // (one with a resource container, which some commands need)
}

uint32_t ped_task_of(uintptr_t script_thread);
// When the script that carries the flight stops, the next one takes over after three frames, at least 50 ms: VISE's rule on Windows
// (script_tick_scheduler.hpp). At first only one that can make people, as VISE prefers them; any other after 2 s.
std::atomic<const char*> g_waits_for{"a script's turn"};   // (what the flight still has to find, for the log)
constexpr int64_t SOON = 50000000LL, ANY = 2000000000LL; int64_t g_frame_ns = 0; int g_carriers = 0;

MS void interp_detour(void* script_thread)
{
    g_interp_calls.fetch_add(1, std::memory_order_relaxed);
    if (auto tick = g_tick.load(std::memory_order_acquire); tick && !t_in_tick) {
        const auto key = uintptr_t(script_thread); const int64_t now = now_ns();
        uintptr_t pinned = g_pinned.load(std::memory_order_acquire);
        // One script carries the flight, once a frame: the first that can take commands, another when it stops running.
        bool mine = pinned == key; const int64_t gone = now - g_pinned_seen.load(std::memory_order_relaxed);
        if (!mine && (pinned == 0 || gone > std::max(SOON, 3 * g_frame_ns))) {
            const auto block = title_block(script_thread); const bool ready = block && script_ready(block);
            if (!ready) g_waits_for.store(block ? "a script that can take commands" : "the running script's thread data", std::memory_order_relaxed);
            if (ready && (pinned == 0 || gone > ANY || ped_task_of(key)) && g_pinned.compare_exchange_strong(pinned, key)) {
                mine = true; if (++g_carriers <= 50) say("flies in the game script %#lx%s", static_cast<unsigned long>(key), g_carriers == 1 ? "" : (", the one before was last seen " + std::to_string(gone / 1000000) + " ms ago").c_str());
            }
        }
        if (mine) {
            if (auto block = title_block(script_thread); block && script_ready(block)) {
                g_pinned_seen.store(now, std::memory_order_relaxed);
                NativeCtx fc{sizeof(NativeCtx), 0, 0, 0, {}, {}}; t_in_tick = true; const bool counted = host_invoke_native(nullptr, GET_FRAME_COUNT, &fc) == 0; t_in_tick = false;
                const int32_t frame = counted ? int32_t(fc.returns[0]) : g_last_frame + 1;
                if (frame == g_last_frame) { g_orig(script_thread); return; }
                g_last_frame = frame;
                g_frame_ns = g_last_tick ? now - g_last_tick : 0; const double dt = double(g_frame_ns) / 1e9; g_last_tick = now;
                g_script = key; t_in_tick = true; tick(g_tick_user, dt); t_in_tick = false;
                g_ticks.fetch_add(1, std::memory_order_relaxed);
            }
        }
    }
    g_orig(script_thread);
}

void host_log(void*, int32_t, StrView text)
{
    std::lock_guard<std::mutex> l(g_log_lock);
    if (g_log) { fwrite(text.data, 1, text.len, g_log); fputc('\n', g_log); fflush(g_log); }
}
// VISE::_CREATE_VEHICLE (third-party/vise/src/vehicle_create.cpp, the same request): the game's own queue of vehicles to make.
constexpr uint64_t CREATE_VEHICLE = 0x5649534543525631ULL;
using SubmitFn = MS uint32_t (*)(void* request, const void* callbacks, int32_t* status);
SubmitFn g_submit = nullptr;
int32_t create_vehicle(NativeCtx* c)
{
    if (!g_submit || c->arg_count < 4 || c->arg_count > 6) return kUnavailable;
    alignas(16) uint8_t request[0xC0] = {}; alignas(16) uintptr_t callbacks[12] = {};
    auto put = [&](size_t at, auto v) { memcpy(request + at, &v, sizeof v); };
    put(0x00, c->args[0]); put(0x1C, c->arg_count >= 5 ? int32_t(c->args[4]) : int32_t(-1)); put(0x20, c->args[1]); put(0x28, uint32_t(c->args[2])); put(0x30, uint32_t(c->args[3]));
    request[0x3A] = 1; request[0x45] = 1; put(0x54, 3.0f); put(0x60, uint32_t(9)); put(0x68, uintptr_t(request + 0x70)); put(0xB4, int32_t(-1));
    if (const auto* given = c->arg_count == 6 ? reinterpret_cast<const uint32_t*>(c->args[5]) : nullptr) {
        uint32_t more = 0; put(0x00, uint64_t(given[0])); put(0x1C, given[1]); request[given[2] ? 0x46 : 0x47] = 1; put(0x18, given[3]);
        for (int i = 4; i < 11; ++i) { put(0x70 + 4 * size_t(i - 4), given[i]); if (given[i]) more = uint32_t(i - 3); }   // (each part has its place)
        put(0x64, more);
    }
    int32_t status = 0; const uint32_t id = g_submit(request, callbacks, &status);
    c->return_count = 2; c->returns[0] = uint32_t(status == 5 && id != 0xFFFFFFFFu ? 1 : status == 1 && id == 0xFFFFFFFFu ? 0 : -1); c->returns[1] = uint32_t(status);
    return kOk;
}
// VISE::_CREATE_PED (third-party/vise/src/ped_spawn.cpp and core_dll.cpp's find_ped_task_token, the same request): the game makes a
// person in a task of the script that asks for one, so the call names that task by its number in the script's program, and the task
// it gives back is held on to, or the game's memory cleaner takes it while the person is still being made.
constexpr uint64_t CREATE_PED = 0x5649534550454431ULL, CREATE_PED_OUTFIT_VARIANT = 0x84FAC91ED5FE7B56ULL, PED_TASK = 0x50C400F33D4A0D55ULL;
using ProgramFn = MS uintptr_t (*)(uintptr_t script_thread);
using PinFn = MS void (*)(void* holder, void* task);
using UnpinFn = MS void (*)(void* holder);
PinFn g_pin = nullptr; UnpinFn g_unpin = nullptr;

// Is there game code at a place? (A place is asked about again and again: the last yes is kept.)
bool game_code(uintptr_t at)
{
    static uintptr_t yes = 0; if (at == yes) return at != 0;
    if (at < g_base || at >= g_base + g_size) return false;
    for (auto& r : regions()) if (r.from <= at && at < r.to && r.perms[2] == 'x') { yes = at; return true; }
    return false;
}

// The number of the task that makes people in a script's program: its table of ranges (where the records are, from which number to
// which), then the records, by their name's hash. 0: it has none.
uint32_t ped_task(uintptr_t program)
{
    struct Range { uintptr_t records_at; uint64_t reserved; uint32_t from, to; };
    constexpr uint32_t RECORD = 136, SOME = 64, MOST = 8192 * SOME;
    static uint8_t some[RECORD * SOME];   // (the game's script thread alone comes here)
    uint32_t count = 0, looked = 0; uintptr_t table = 0;
    if (!peek(program + 0x144, count) || !peek(program + 0x148, table) || count == 0 || count > 64) return 0;
    for (uint32_t i = 0; i < count; ++i) {
        Range r{}; uintptr_t records = 0;
        if (!peek(table + i * sizeof r, r)) return 0;
        if (r.to <= r.from || r.to - r.from > 200000 || !peek(r.records_at + 0x30, records) || !records) continue;
        for (uint32_t first = r.from; first < r.to && looked < MOST; first += SOME) {
            const uint32_t n = std::min(SOME, r.to - first); looked += n;
            if (!peek(records + uintptr_t(first - r.from) * RECORD, some, size_t(n) * RECORD)) break;
            for (uint32_t t = 0; t < n; ++t) { uint64_t hash; memcpy(&hash, some + t * RECORD + 0x10, sizeof hash); if (hash == PED_TASK) return first + t; }
        }
    }
    return 0;
}
// The same for a script that is about to run, asked once for each program (its place and its table: a place is used again).
uint32_t ped_task_of(uintptr_t script_thread)
{
    static std::unordered_map<uintptr_t, std::pair<uintptr_t, uint32_t>> known; static std::mutex one; std::lock_guard<std::mutex> hold(one);   // (nothing says the game runs its scripts on one thread alone)
    uintptr_t functions = 0, get = 0, table = 0;
    if (!peek(script_thread, functions) || !peek(functions + 0x20, get) || !game_code(get)) return 0;
    const uintptr_t program = reinterpret_cast<ProgramFn>(get)(script_thread); if (!program || !peek(program + 0x148, table)) return 0;
    if (auto it = known.find(program); it != known.end() && it->second.first == table) return it->second.second;
    if (known.size() > 256) known.clear();
    const uint32_t token = ped_task(program); known[program] = {table, token}; return token;
}
int32_t create_ped(NativeCtx* c)
{
    if (!g_pin || (c->arg_count != 4 && c->arg_count != 5)) return kUnavailable;
    c->return_count = 2; c->returns[0] = c->returns[1] = 0;
    const uint32_t token = ped_task_of(g_script); if (!token) return kOk;   // (not now)
    uint32_t outfit[3] = {}; const bool dressed = c->arg_count == 5 && c->args[4] != 0 && ltl_outfit(c->args[0], uint32_t(c->args[4]), outfit) != 0;
    NativeCtx in{sizeof(NativeCtx), 14, 0, 0, {}, {}};
    // (model, place, heading, hidden, 0, 1, 0, the outfit or -15793149 for the game's own pick, 1, 0, 0, the task)
    const uint64_t args[14] = {c->args[0], c->args[1], c->args[2], uint32_t(c->args[3]), 0, 0, 1, 0, dressed ? outfit[0] | uint64_t(outfit[1]) << 32 : 0, dressed ? outfit[2] : uint32_t(-15793149), 1, 0, 0, token};
    memcpy(in.args, args, sizeof args);
    if (const int32_t status = host_invoke_native(nullptr, CREATE_PED_OUTFIT_VARIANT, &in); status != kOk) return status;
    const uintptr_t task = in.returns[0];
    if (task >= 0x10000) { auto* h = ltl_task_holder(); if (h[0]) g_unpin(h); h[0] = h[1] = 0; g_pin(h, reinterpret_cast<void*>(task)); }
    c->returns[0] = task != 0; c->returns[1] = dressed;
    return kOk;
}
int32_t host_register_tick(void*, TickFn fn, void* user, Handle* h) { g_tick_user = user; g_tick.store(fn, std::memory_order_release); if (h) *h = {1, 1}; return kOk; }
int32_t host_unregister_tick(void*, Handle) { g_tick.store(nullptr, std::memory_order_release); return kOk; }
int32_t host_invoke_native(void*, uint64_t hash, NativeCtx* c)
{
    if (!t_in_tick || !c || c->arg_count > 32) return kUnavailable;
    if (hash == CREATE_VEHICLE) return create_vehicle(c);
    if (hash == CREATE_PED) return create_ped(c);
    auto it = g_natives.find(hash); if (it == g_natives.end()) return kNoSuchNative;
    // (32-byte aligned and room for 16 results: some handlers write their results with AVX stores, as VISE found)
    alignas(32) uint64_t args[32] = {}; alignas(32) uint64_t result[16] = {};
    memcpy(args, c->args, sizeof(uint64_t) * c->arg_count);
    GameNativeCtx g{args, result, int32_t(c->arg_count), 0};
    reinterpret_cast<HandlerFn>(g_base + it->second)(&g);
    c->return_count = 4; memcpy(c->returns, result, sizeof c->returns);
    return kOk;
}
HostApi g_host{sizeof(HostApi), 1, 1, nullptr, host_log, host_register_tick, host_unregister_tick, nullptr, nullptr, nullptr, host_invoke_native, nullptr, nullptr};


// Where the jump leads that another program put at a place in the game's code (other_hook.hpp); 0: none, or not to code.
uintptr_t hooked_by_another(uintptr_t at)
{
    uint8_t b[ltl::hook_bytes]; if (!peek(at, b, sizeof b)) return 0;
    const uintptr_t to = ltl::other_hook(b, at, [](uintptr_t from, void* into, size_t n) { return peek(from, into, n); });
    for (auto& r : regions()) if (r.from <= to && to < r.to) return r.perms[2] == 'x' ? to : 0;
    return 0;
}
// A hook in front of another program's: only the first 5 bytes change, all at once, and `before` is where that one's jump led.
bool hook_in_front(uintptr_t at, uintptr_t detour, InterpFn& before)
{
    const uintptr_t to = hooked_by_another(at); if (!to || at % 8) return false;
    uint8_t* stub = ltl::near_pages(at, g_base); if (!stub) return false;
    const uint8_t jmp[6] = {0xFF, 0x25, 0, 0, 0, 0}; memcpy(stub, jmp, 6); memcpy(stub + 6, &detour, 8); if (!ltl::near_runs(stub)) return false;
    auto* code = reinterpret_cast<uint64_t*>(at); const uintptr_t page = at & ~uintptr_t(4095);
    int was = PROT_READ | PROT_EXEC;
    for (auto& r : regions()) if (r.from <= at && at < r.to) was |= r.perms[1] == 'w' ? PROT_WRITE : 0;
    if (mprotect(reinterpret_cast<void*>(page), 4096, PROT_READ | PROT_WRITE | PROT_EXEC) != 0) { ltl::near_back(stub); return false; }
    before = reinterpret_cast<InterpFn>(to);
    __atomic_store_n(code, ltl::front_jump(*code, at, reinterpret_cast<uintptr_t>(stub)), __ATOMIC_SEQ_CST);
    mprotect(reinterpret_cast<void*>(page), 4096, was);
    return true;
}

// The hook: the interpreter's first bytes (a whole number of instructions that use no addresses of their own, the
// profile's patch_len) go to a trampoline that jumps back after them; in their place a jump to interp_detour.
bool hook(const Profile& p)
{
    const uintptr_t at = g_base + p.tick_rva;
    if (!bytes_at(at, p.prologue) && hook_in_front(at, reinterpret_cast<uintptr_t>(&interp_detour), g_orig)) { say("the game's script interpreter has another program's hook: the flight goes in front of it"); return true; }
    if (!bytes_at(at, p.prologue)) { say("the game's script interpreter is not what profile %s expects: no flight", p.build.c_str()); return false; }
    auto* tramp = static_cast<uint8_t*>(mmap(nullptr, 4096, PROT_READ | PROT_WRITE | PROT_EXEC, MAP_PRIVATE | MAP_ANONYMOUS, -1, 0));
    if (tramp == MAP_FAILED) { say("no memory for the hook"); return false; }
    memcpy(tramp, reinterpret_cast<void*>(at), p.patch_len);
    uint8_t back[14] = {0xFF, 0x25, 0, 0, 0, 0}; uintptr_t to = at + p.patch_len; memcpy(back + 6, &to, 8); memcpy(tramp + p.patch_len, back, 14);
    mprotect(tramp, 4096, PROT_READ | PROT_EXEC);
    g_orig = reinterpret_cast<InterpFn>(tramp);

    std::vector<uint8_t> patch(p.patch_len, 0x90); const uint8_t jmp[6] = {0xFF, 0x25, 0, 0, 0, 0}; memcpy(patch.data(), jmp, 6); uintptr_t d = reinterpret_cast<uintptr_t>(&interp_detour); memcpy(&patch[6], &d, 8);
    int was = PROT_READ | PROT_EXEC;
    for (auto& r : regions()) if (r.from <= at && at < r.to) was = (r.perms[0] == 'r' ? PROT_READ : 0) | (r.perms[1] == 'w' ? PROT_WRITE : 0) | (r.perms[2] == 'x' ? PROT_EXEC : 0);
    const uintptr_t page = at & ~uintptr_t(4095), end = (at + p.patch_len + 4095) & ~uintptr_t(4095);
    if (mprotect(reinterpret_cast<void*>(page), end - page, PROT_READ | PROT_WRITE | PROT_EXEC) != 0) { say("the game's code could not be written: no flight"); return false; }
    // (a thread that comes in while it is written waits on a jump to itself: two bytes, written at once)
    auto* code = reinterpret_cast<uint8_t*>(at);
    __atomic_store_n(reinterpret_cast<uint16_t*>(code), uint16_t(0xFEEB), __ATOMIC_SEQ_CST);
    memcpy(code + 2, patch.data() + 2, patch.size() - 2);
    __atomic_store_n(reinterpret_cast<uint16_t*>(code), uint16_t(patch[0] | (patch[1] << 8)), __ATOMIC_SEQ_CST);
    mprotect(reinterpret_cast<void*>(page), end - page, was | PROT_EXEC);   // (never less than it was: the build may have made it ready to run in between)
    return true;
}

// ---- the Lab hook's Linux half: the game's render phases, timed on the CPU as the title records them ----
// The card timer (timer/linux/ltl-cardtimer.cpp, in the same game) asks for them while the Lab reads in detail and
// publishes them in its block as the Lab hook's CPU jobs ("title records phase 35: g-buffer"), with the game's own
// frames (the phase that begins each) and whether the menu or the world was drawn. Nothing is timed otherwise: each
// phase then costs one load of the level.
struct PhaseSum { std::atomic<uint64_t> ns{0}, calls{0}, longest{0}; };
PhaseSum g_phase[256]; std::string g_phase_name[256]; std::atomic<int> g_phase_level{0}; std::atomic<uint64_t> g_game_frames{0};
uint32_t g_phase_id_at = 0, g_frame_phase = 0; std::atomic<bool> g_phases_on{false};
using PhaseFn = MS uint64_t (*)(void*, void*, void*, void*);
PhaseFn g_phase_orig = nullptr;
thread_local uint32_t t_phase = 0xFFFFFFFF;   // the phase this thread records now (the card timer tags the card's work with it)

MS uint64_t phase_detour(void* record, void* b, void* c, void* d)
{
    if (g_phase_level.load(std::memory_order_relaxed) < 2) return g_phase_orig(record, b, c, d);
    const uint32_t id = *reinterpret_cast<const uint32_t*>(static_cast<const uint8_t*>(record) + g_phase_id_at);
    const uint32_t outer = t_phase; t_phase = id;
    const int64_t from = now_ns(); const uint64_t r = g_phase_orig(record, b, c, d); const uint64_t ns = uint64_t(now_ns() - from);
    t_phase = outer;
    if (id < 256) {
        auto& s = g_phase[id]; s.ns.fetch_add(ns, std::memory_order_relaxed); s.calls.fetch_add(1, std::memory_order_relaxed);
        uint64_t was = s.longest.load(std::memory_order_relaxed); while (ns > was && !s.longest.compare_exchange_weak(was, ns)) {}
        if (id == g_frame_phase) g_game_frames.fetch_add(1, std::memory_order_relaxed);
    }
    return r;
}

// A jump of five bytes reaches only 2 GB: the stub it goes to (a far jump to the detour, and the moved first bytes with
// a far jump back) is put in a page near the game's program.
void hook_phases(const std::string& build)
{
    auto text = read_file(root_folder() + "/profiles/phases." + build + ".txt");
    if (text.empty()) { say("no render phases known for program %s: the hook's CPU jobs are not told", build.c_str()); return; }
    uint32_t rva = 0; std::vector<int> entry; size_t from = 0;
    while (from < text.size()) {
        size_t end = text.find('\n', from); if (end == std::string::npos) end = text.size();
        std::string line = text.substr(from, end - from); from = end + 1;
        if (!line.empty() && line.back() == '\r') line.pop_back();
        if (line.empty() || line[0] == '#') continue;
        size_t sp = line.find(' '); if (sp == std::string::npos) continue;
        std::string key = line.substr(0, sp), rest = line.substr(sp + 1);
        if (key == "invoke") rva = uint32_t(number(rest, 16));
        else if (key == "entry") entry = bytes_of(rest);
        else if (key == "id") g_phase_id_at = uint32_t(number(rest, 16));
        else if (key == "frame") g_frame_phase = uint32_t(number(rest, 10));
        else if (key[0] >= '0' && key[0] <= '9') { const auto n = number(key, 10); if (n < 256) g_phase_name[n] = rest; }
    }
    if (!rva || entry.size() < 5 || !g_phase_id_at) { say("the render phases of program %s are not complete: not hooked", build.c_str()); return; }
    const uintptr_t at = g_base + rva;
    const int64_t since = now_ns();
    while (!bytes_at(at, entry)) {
        if (now_ns() - since > 1200000000000LL) { say("the game's render phase function is not what is expected: the hook's CPU jobs are not told"); return; }
        std::this_thread::sleep_for(std::chrono::milliseconds(500));
    }
    uint8_t* stub = ltl::near_pages(at, g_base); if (!stub) { say("no memory near the game's program: the hook's CPU jobs are not told"); return; }
    // stub: [0] a far jump to the detour; [16] the moved bytes, then a far jump back after them
    const uint8_t far[6] = {0xFF, 0x25, 0, 0, 0, 0};
    uintptr_t to = reinterpret_cast<uintptr_t>(&phase_detour); memcpy(stub, far, 6); memcpy(stub + 6, &to, 8);
    memcpy(stub + 16, reinterpret_cast<void*>(at), entry.size());
    uintptr_t back = at + entry.size(); memcpy(stub + 16 + entry.size(), far, 6); memcpy(stub + 16 + entry.size() + 6, &back, 8);
    if (!ltl::near_runs(stub)) { say("the code near the game's program can't run: the hook's CPU jobs are not told"); return; }
    g_phase_orig = reinterpret_cast<PhaseFn>(stub + 16);

    std::vector<uint8_t> patch(entry.size(), 0x90); patch[0] = 0xE9; const int32_t rel = int32_t(reinterpret_cast<intptr_t>(stub) - intptr_t(at + 5)); memcpy(&patch[1], &rel, 4);
    int was = PROT_READ | PROT_EXEC;
    for (auto& r : regions()) if (r.from <= at && at < r.to) was = (r.perms[0] == 'r' ? PROT_READ : 0) | (r.perms[1] == 'w' ? PROT_WRITE : 0) | (r.perms[2] == 'x' ? PROT_EXEC : 0);
    const uintptr_t page = at & ~uintptr_t(4095), last = (at + entry.size() + 4095) & ~uintptr_t(4095);
    if (mprotect(reinterpret_cast<void*>(page), last - page, PROT_READ | PROT_WRITE | PROT_EXEC) != 0) { say("the game's code could not be written: the hook's CPU jobs are not told"); return; }
    auto* code = reinterpret_cast<uint8_t*>(at);
    __atomic_store_n(reinterpret_cast<uint16_t*>(code), uint16_t(0xFEEB), __ATOMIC_SEQ_CST);
    memcpy(code + 2, patch.data() + 2, patch.size() - 2);
    __atomic_store_n(reinterpret_cast<uint16_t*>(code), uint16_t(patch[0] | (patch[1] << 8)), __ATOMIC_SEQ_CST);
    mprotect(reinterpret_cast<void*>(page), last - page, was | PROT_EXEC);
    g_phases_on = true; say("hooked the game's render phases (program %s): the Lab hook's CPU jobs can be told", build.c_str());
}

bool g_flight_wanted = false;

void watch()
{
    auto ps = profiles(); if (ps.empty()) { say("no game profile: no flight"); return; }
    const Profile* p = nullptr; const int64_t from = now_ns();
    // (the game's program is put into memory by the build some seconds after it starts; given 20 minutes, for a first start that prepares shaders)
    while (!(p = find_game(ps, g_base))) {
        if (now_ns() - from > 1200000000000LL) { say("the game's program was not found in memory in 20 minutes: no flight"); return; }
        std::this_thread::sleep_for(std::chrono::milliseconds(500));
    }
    g_size = p->image_size;
    say("the game's program %s is at %#lx", p->build.c_str(), static_cast<unsigned long>(g_base));
    { const std::string build = p->build; std::thread([build] { hook_phases(build); }).detach(); }
    if (!g_flight_wanted) return;
    if (!load_natives(*p)) { say("no natives.%s.json: no flight", p->build.c_str()); return; }
    // (its code may still be being put in place and patched by the build: its interpreter's bytes are waited for)
    // (another program's hook there stays: after 10 s of it, the flight goes in front of it)
    for (int64_t other = 0; !bytes_at(g_base + p->tick_rva, p->prologue) && now_ns() - from < 1200000000000LL; std::this_thread::sleep_for(std::chrono::milliseconds(500))) {
        if (!hooked_by_another(g_base + p->tick_rva)) other = 0;
        else if (!other) other = now_ns();
        else if (now_ns() - other > 10000000000LL) break;
    }
    // (hooked at once, before the build may hook the same place; the rest is looked for when the build has the code ready to run)
    if (!hook(*p)) return;
    // (asked of the page after the hook's: the hook makes its own ready)
    const uintptr_t beside = ((g_base + p->tick_rva) & ~uintptr_t(4095)) + 8192;
    while (!game_code(beside)) {
        if (now_ns() - from > 1200000000000LL) { say("the game's code was not ready to run in 20 minutes: no flight"); return; }
        std::this_thread::sleep_for(std::chrono::milliseconds(100));
    }
    ltl_game_at(g_base);
    if (!p->create_scan.empty()) g_submit = reinterpret_cast<SubmitFn>(locate(p->create_scan));
    if (!g_submit) say("no way to make cars found in this game: a route with cars of its own cannot be flown");
    // (known by its place, as VISE has it, so in this one version of the game only)
    if (constexpr uintptr_t PIN = 0x0381A110, UNPIN = 0x0205D410; p->build == "1.0.2.1" && game_code(g_base + PIN) && game_code(g_base + UNPIN)) { g_pin = reinterpret_cast<PinFn>(g_base + PIN); g_unpin = reinterpret_cast<UnpinFn>(g_base + UNPIN); }
    else say("no way to make people known in this game: a route with people of its own cannot be flown");
    if (!p->context_scan.empty()) {
        g_container = reinterpret_cast<ContainerFn>(locate(p->context_scan));
        say(g_container ? "the scripts' resource container is known" : "the scripts' resource container was not found: every script that can take commands is used");
    }
    alignas(16) uint8_t info[128] = {};
    const int32_t status = g_init ? g_init(&g_host, info) : 1;
    say("hooked the game's script interpreter; the flight %s", status == 0 ? "is ready" : "did not start");
    // (once in 30 s, a line on how it goes: the interpreter's turns, the flight's)
    for (int i = 0; i < 120 && g_tick.load(); ++i) {
        std::this_thread::sleep_for(std::chrono::seconds(30));
        say("script turns %llu, flight ticks %llu", static_cast<unsigned long long>(g_interp_calls.load()), static_cast<unsigned long long>(g_ticks.load()));
        if (!g_ticks.load()) say("the flight waits for %s", g_waits_for.load());
    }
}

} // namespace

OUT void vise_core_add_builtin(const char*, const void* init, const void*) { g_init = reinterpret_cast<InitFn>(init); }

namespace {
std::once_flag g_started;
void start(const char* root, bool flight)
{
    if (flight) g_flight_wanted = true;
    std::call_once(g_started, [root] {
        root_folder() = root ? root : "script-host";
        g_log = fopen((root_folder() + "/ltl-flight.log").c_str(), "a");
        std::thread(watch).detach();
    });
}
} // namespace

// For the tests in src/lib.rs.
OUT uint32_t ltlhost_ped_task(uintptr_t program) { return ped_task(program); }
extern "C" int32_t ltl_in_front(uintptr_t target, uintptr_t detour, uintptr_t* before) { InterpFn was = nullptr; const bool in = hook_in_front(target, detour, was); *before = reinterpret_cast<uintptr_t>(was); return in; }

OUT int vise_core_bootstrap(const char* root) { start(root, true); return 1; }

// The Lab hook's half without a flight (LTL_PHASES=1): the render phases only.
OUT void ltl_phases_bootstrap(const char* root) { start(root, false); }

// For the card timer, found by name in the same game (lib.rs gives them out as ltl_phases_level, ltl_phases_take and ltl_phase_name). The level the Lab reads at (2: detail, the phases are timed).
OUT void ltlhost_phases_level(int level) { g_phase_level.store(level, std::memory_order_relaxed); }

// The phases' sums since the last call, each then started over: id, ns in all, calls, longest ns; how many written (at
// most max), and the game's frames. -1: the phases are not hooked.
struct LtlPhase { uint32_t id, calls; uint64_t ns, longest; };
OUT int ltlhost_phases_take(LtlPhase* out, int max, uint64_t* game_frames)
{
    if (!g_phases_on.load()) return -1;
    int n = 0;
    for (uint32_t id = 0; id < 256; ++id) {
        auto& s = g_phase[id]; const uint64_t calls = s.calls.exchange(0, std::memory_order_relaxed); const uint64_t ns = s.ns.exchange(0, std::memory_order_relaxed); const uint64_t longest = s.longest.exchange(0, std::memory_order_relaxed);
        if (calls && n < max) out[n++] = {id, uint32_t(calls), ns, longest};
    }
    if (game_frames) *game_frames = g_game_frames.exchange(0, std::memory_order_relaxed);
    return n;
}

OUT uint32_t ltlhost_phase_now() { return t_phase; }

// "phase 35: g-buffer", or "phase 35" for a number the table does not name.
OUT const char* ltlhost_phase_name(uint32_t id) { static thread_local std::string s; s = "phase " + std::to_string(id); if (id < 256 && !g_phase_name[id].empty()) s += ": " + g_phase_name[id]; return s.c_str(); }
