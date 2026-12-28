#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <atomic>
#include <cstdint>
#include <mutex>
#include <vise/near_hook.hpp>

extern "C" {
BOOL WINAPI vise_core_unused_DllMain(HINSTANCE hinst, DWORD reason, LPVOID reserved);
void ltl_route_start_from_thread();
void ltl_game_at(uint64_t base);
}

namespace {

using GenericFn = uintptr_t(WINAPI*)(uintptr_t, uintptr_t, uintptr_t, uintptr_t, uintptr_t);

struct RealXInput {
    HMODULE mod = nullptr;
    GenericFn get_state = nullptr;
    GenericFn set_state = nullptr;
    GenericFn get_capabilities = nullptr;
    GenericFn enable = nullptr;
    GenericFn get_battery = nullptr;
    GenericFn get_keystroke = nullptr;
    GenericFn get_audio_ids = nullptr;
    GenericFn ord100 = nullptr;
    GenericFn ord101 = nullptr;
    GenericFn ord102 = nullptr;
    GenericFn ord103 = nullptr;
    GenericFn ord104 = nullptr;
    GenericFn ord108 = nullptr;
    GenericFn ord109 = nullptr;
};

RealXInput g_real{};
std::once_flag g_load_once;
bool g_input_guard = false;

const RealXInput& real_xinput() {
    std::call_once(g_load_once, []() {
        wchar_t sysdir[MAX_PATH]{};
        UINT len = GetSystemDirectoryW(sysdir, MAX_PATH);
        if (len == 0 || len + 16 >= MAX_PATH) return;
        lstrcatW(sysdir, L"\\xinput1_4.dll");
        HMODULE m = LoadLibraryW(sysdir);
        if (!m) return;
        g_real.mod = m;
        auto by_name = [m](const char* n) -> GenericFn {
            return reinterpret_cast<GenericFn>(GetProcAddress(m, n));
        };
        auto by_ord = [m](WORD o) -> GenericFn {
            return reinterpret_cast<GenericFn>(GetProcAddress(m, MAKEINTRESOURCEA(o)));
        };
        g_real.get_state = by_name("XInputGetState");
        g_real.set_state = by_name("XInputSetState");
        g_real.get_capabilities = by_name("XInputGetCapabilities");
        g_real.enable = by_name("XInputEnable");
        g_real.get_battery = by_name("XInputGetBatteryInformation");
        g_real.get_keystroke = by_name("XInputGetKeystroke");
        g_real.get_audio_ids = by_name("XInputGetAudioDeviceIds");
        g_real.ord100 = by_ord(100);
        g_real.ord101 = by_ord(101);
        g_real.ord102 = by_ord(102);
        g_real.ord103 = by_ord(103);
        g_real.ord104 = by_ord(104);
        g_real.ord108 = by_ord(108);
        g_real.ord109 = by_ord(109);
    });
    return g_real;
}

BOOL CALLBACK find_own_window(HWND hwnd, LPARAM found) {
    DWORD pid = 0;
    GetWindowThreadProcessId(hwnd, &pid);
    if (pid != GetCurrentProcessId() || !IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != nullptr)
        return TRUE;
    *reinterpret_cast<bool*>(found) = true;
    return FALSE;
}

// VISE hooks the title's code, so it starts only once the host has finished preparing that code.
// A host may still rewrite the title's code after this DLL is loaded (bandaid 0.0.4's static-TLS
// commit writes its staged copy of the code back, which took out a hook placed earlier), and every
// host has done that before the title runs. The title running is told by its window: hosts load and
// patch the title first, then start it, and the title makes the window.
DWORD WINAPI bootstrap_thread(LPVOID) {
    for (;;) {
        bool found = false;
        EnumWindows(find_own_window, reinterpret_cast<LPARAM>(&found));
        if (found) break;
        Sleep(250);
    }
    // A build with a script host of its own (the Lab says so): that one places its hook first, and takes only the game's own code
    // there. This one goes in front of it afterwards. The game's lists can't wait for that: a build that is the game's own program has
    // made them by then (Golden Hour, 27 Dec 2026: 200 to 232 of 640 cars found no place), so they are made longer first. (Where the
    // process's program isn't the game, but a host that loads it, that finds nothing to do, and VISE says later where the game is.)
    wchar_t host[4]{};
    if (GetEnvironmentVariableW(L"LTL_OTHER_HOST", host, 4) > 0) {
        ltl_game_at(reinterpret_cast<uint64_t>(GetModuleHandleW(nullptr)));
        Sleep(10000);
    }
    ltl_route_start_from_thread();
    return 0;
}

} // namespace

extern "C" {

BOOL WINAPI DllMain(HINSTANCE hinst, DWORD reason, LPVOID reserved) {
    vise_core_unused_DllMain(hinst, reason, reserved);
    if (reason == DLL_PROCESS_ATTACH) {
        wchar_t guard[4]{};
        if (GetEnvironmentVariableW(L"LTL_INPUT_GUARD", guard, 4) > 0 && (guard[0] == L'1' || guard[0] == L'2')) {
            g_input_guard = true;
        }
        if (guard[0] == L'2') return TRUE;   // (only the stand-in: a build with a camera of its own flies the route itself)
        wchar_t probe[4]{};
        if (GetEnvironmentVariableW(L"LTL_BENCH_ROUTE", probe, 4) > 0 ||
            GetEnvironmentVariableW(L"LARP_BENCH_ROUTE", probe, 4) > 0 ||
            GetEnvironmentVariableW(L"LARP_TELEPORT_TO", probe, 4) > 0) {
            HANDLE th = CreateThread(nullptr, 0, bootstrap_thread, nullptr, 0, nullptr);
            if (th) CloseHandle(th);
        }
    }
    return TRUE;
}

#define FWD(fn_name, field, fallback) \
    uintptr_t WINAPI fn_name(uintptr_t a1, uintptr_t a2, uintptr_t a3, uintptr_t a4, uintptr_t a5) { \
        if (g_input_guard) return static_cast<uintptr_t>(fallback); \
        auto fn = real_xinput().field; \
        return fn ? fn(a1, a2, a3, a4, a5) : static_cast<uintptr_t>(fallback); \
    }

FWD(ltl_XInputGetState, get_state, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputSetState, set_state, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputGetCapabilities, get_capabilities, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputEnable, enable, 0)
FWD(ltl_XInputGetBatteryInformation, get_battery, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputGetKeystroke, get_keystroke, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputGetAudioDeviceIds, get_audio_ids, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputOrd100, ord100, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputOrd101, ord101, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputOrd102, ord102, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputOrd103, ord103, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputOrd104, ord104, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputOrd108, ord108, ERROR_DEVICE_NOT_CONNECTED)
FWD(ltl_XInputOrd109, ord109, ERROR_DEVICE_NOT_CONNECTED)

#undef FWD

// For the test in src/lib.rs.
int32_t ltl_in_front(void* target, void* detour, void** before) {
    std::atomic<void*> was{nullptr};
    const bool in = vise::core::install_in_front(target, detour, was);
    *before = was.load();
    return in;
}

} // extern "C"
