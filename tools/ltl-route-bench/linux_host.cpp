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
#include <cstring>
#include <dirent.h>
#include <mutex>
#include <string>
#include <sys/mman.h>
#include <sys/syscall.h>
#include <sys/uio.h>
#include <thread>
#include <unistd.h>
#include <unordered_map>
#include <vector>

#define MS __attribute__((ms_abi))
#define OUT extern "C" __attribute__((visibility("default")))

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

std::string g_root; FILE* g_log = nullptr; std::mutex g_log_lock;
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

// Memory read without a fault when it is not there (the kernel says so instead).
bool peek(uintptr_t at, void* into, size_t n)
{
    iovec local{into, n}, remote{reinterpret_cast<void*>(at), n};
    return at != 0 && process_vm_readv(getpid(), &local, 1, &remote, 1, 0) == ssize_t(n);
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

struct Profile { std::string file, build; uint32_t image_size = 0, stamp = 0, tick_rva = 0, patch_len = 0; std::vector<int> prologue, context_scan; };

std::vector<Profile> profiles()
{
    std::vector<Profile> all; auto dir = g_root + "/profiles";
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
        if (p.image_size && p.tick_rva && p.patch_len >= 14 && p.prologue.size() == p.patch_len) all.push_back(p);
        else say("profile %s left out: no script_tick that can be hooked", name.c_str());
    }
    closedir(d); return all;
}

bool load_natives(const Profile& p)
{
    auto text = read_file(g_root + "/profiles/natives." + p.build + ".json"); if (text.empty()) return false;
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

MS void interp_detour(void* script_thread)
{
    g_interp_calls.fetch_add(1, std::memory_order_relaxed);
    if (auto tick = g_tick.load(std::memory_order_acquire); tick && !t_in_tick) {
        const auto key = uintptr_t(script_thread); const int64_t now = now_ns();
        uintptr_t pinned = g_pinned.load(std::memory_order_acquire);
        // One script carries the flight, once a frame: the first that can take commands, another when it stops running.
        bool mine = pinned == key;
        if (!mine && (pinned == 0 || now - g_pinned_seen.load(std::memory_order_relaxed) > 2000000000LL)) {
            if (auto block = title_block(script_thread); block && script_ready(block) && g_pinned.compare_exchange_strong(pinned, key)) {
                mine = true; say("flies in the game script %#lx", static_cast<unsigned long>(key));
            }
        }
        if (mine) {
            g_pinned_seen.store(now, std::memory_order_relaxed);
            if (auto block = title_block(script_thread); block && script_ready(block)) {
                NativeCtx fc{sizeof(NativeCtx), 0, 0, 0, {}, {}}; t_in_tick = true; const bool counted = host_invoke_native(nullptr, GET_FRAME_COUNT, &fc) == 0; t_in_tick = false;
                const int32_t frame = counted ? int32_t(fc.returns[0]) : g_last_frame + 1;
                if (frame == g_last_frame) { g_orig(script_thread); return; }
                g_last_frame = frame;
                const double dt = g_last_tick ? (now - g_last_tick) / 1e9 : 0.0; g_last_tick = now;
                t_in_tick = true; tick(g_tick_user, dt); t_in_tick = false;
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
int32_t host_register_tick(void*, TickFn fn, void* user, Handle* h) { g_tick_user = user; g_tick.store(fn, std::memory_order_release); if (h) *h = {1, 1}; return kOk; }
int32_t host_unregister_tick(void*, Handle) { g_tick.store(nullptr, std::memory_order_release); return kOk; }
int32_t host_invoke_native(void*, uint64_t hash, NativeCtx* c)
{
    if (!t_in_tick || !c || c->arg_count > 32) return kUnavailable;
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

// The hook: the interpreter's first bytes (a whole number of instructions that use no addresses of their own, the
// profile's patch_len) go to a trampoline that jumps back after them; in their place a jump to interp_detour.
bool hook(const Profile& p)
{
    const uintptr_t at = g_base + p.tick_rva;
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
    mprotect(reinterpret_cast<void*>(page), end - page, was | PROT_EXEC);
    return true;
}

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
    if (!load_natives(*p)) { say("no natives.%s.json: no flight", p->build.c_str()); return; }
    // (its code may still be being put in place and patched by the build: its interpreter's bytes are waited for)
    while (!bytes_at(g_base + p->tick_rva, p->prologue) && now_ns() - from < 1200000000000LL) std::this_thread::sleep_for(std::chrono::milliseconds(500));
    if (!p->context_scan.empty()) {
        g_container = reinterpret_cast<ContainerFn>(locate(p->context_scan));
        say(g_container ? "the scripts' resource container is known" : "the scripts' resource container was not found: every script that can take commands is used");
    }
    if (!hook(*p)) return;
    alignas(16) uint8_t info[128] = {};
    const int32_t status = g_init ? g_init(&g_host, info) : 1;
    say("hooked the game's script interpreter; the flight %s", status == 0 ? "is ready" : "did not start");
    // (once in 30 s, a line on how it goes: the interpreter's turns, the flight's)
    for (int i = 0; i < 120 && g_tick.load(); ++i) {
        std::this_thread::sleep_for(std::chrono::seconds(30));
        say("script turns %llu, flight ticks %llu", static_cast<unsigned long long>(g_interp_calls.load()), static_cast<unsigned long long>(g_ticks.load()));
    }
}

} // namespace

OUT void vise_core_add_builtin(const char*, const void* init, const void*) { g_init = reinterpret_cast<InitFn>(init); }

OUT int vise_core_bootstrap(const char* root)
{
    g_root = root ? root : "script-host";
    g_log = fopen((g_root + "/ltl-flight.log").c_str(), "a");
    std::thread(watch).detach();
    return 1;
}
