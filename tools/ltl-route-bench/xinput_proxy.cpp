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

// LTL_PAD_PRESS=1, for a build that reads the start screens from a controller alone (cnf ee424ca0e9, 1 Jan 2027: no key passes its
// account screen). Its pad 1 is then one that nobody holds, sticks and triggers at rest, and the Enter that the Lab posts to
// the game's window (a pack's press_pad=1) presses A on it. The real controllers stay unplugged.
constexpr DWORD kPadHeld = 150;   // (ms: several frames of a slow start screen)
bool g_pad = false;
std::atomic<ULONGLONG> g_pad_until{0};
std::atomic<DWORD> g_pad_packet{1};
std::atomic<bool> g_pad_was{false};

LRESULT CALLBACK enter_is_a(int code, WPARAM removed, LPARAM at) {
    const auto* m = reinterpret_cast<const MSG*>(at);
    if (code == HC_ACTION && removed == PM_REMOVE && m->message == WM_KEYDOWN && m->wParam == VK_RETURN)
        g_pad_until = GetTickCount64() + kPadHeld;
    return CallNextHookEx(nullptr, code, removed, at);
}

struct Listened { DWORD thread[16]; int n; };
BOOL CALLBACK listen_to_window(HWND hwnd, LPARAM at) {
    auto& all = *reinterpret_cast<Listened*>(at);
    DWORD pid = 0; const DWORD thread = GetWindowThreadProcessId(hwnd, &pid);
    if (pid != GetCurrentProcessId() || !IsWindowVisible(hwnd) || all.n == 16) return TRUE;
    for (int i = 0; i < all.n; ++i) if (all.thread[i] == thread) return TRUE;
    if (SetWindowsHookExW(WH_GETMESSAGE, enter_is_a, nullptr, thread)) all.thread[all.n++] = thread;
    return TRUE;
}
// The build reads its pads only while its window is in front, by its own question to Windows. A test leaves the person's window in front,
// so with the pad on, the program's question is answered with the game's window. Only the program's own import is changed: Windows and
// every other program go on as they are, and nothing is brought to the front.
std::atomic<HWND> g_game_window{nullptr};
HWND (WINAPI* g_front)() = GetForegroundWindow;

struct Widest { HWND hwnd; LONGLONG area; };
BOOL CALLBACK widest_window(HWND hwnd, LPARAM at) {
    auto& most = *reinterpret_cast<Widest*>(at);
    DWORD pid = 0; GetWindowThreadProcessId(hwnd, &pid);
    RECT r{};
    if (pid != GetCurrentProcessId() || !IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != nullptr || !GetClientRect(hwnd, &r)) return TRUE;
    const LONGLONG area = LONGLONG(r.right) * r.bottom;
    if (area > most.area) most = {hwnd, area};
    return TRUE;
}
HWND WINAPI front_is_the_game() {
    const HWND real = g_front();
    DWORD pid = 0;
    if (real) GetWindowThreadProcessId(real, &pid);
    if (pid == GetCurrentProcessId()) return real;
    const HWND game = g_game_window;
    return game && IsWindow(game) ? game : real;
}
// (the program's list of what it takes from user32.dll, as the PE format lays it out)
void answer_front() {
    auto* base = reinterpret_cast<BYTE*>(GetModuleHandleW(nullptr));
    const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
    const auto* nt = reinterpret_cast<const IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    const IMAGE_DATA_DIRECTORY& dir = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
    if (!dir.VirtualAddress || !dir.Size) return;
    for (const auto* d = reinterpret_cast<const IMAGE_IMPORT_DESCRIPTOR*>(base + dir.VirtualAddress); d->Name; ++d) {
        if (lstrcmpiA(reinterpret_cast<const char*>(base + d->Name), "user32.dll") != 0 || !d->OriginalFirstThunk) continue;
        const auto* name = reinterpret_cast<const IMAGE_THUNK_DATA*>(base + d->OriginalFirstThunk);
        auto* at = reinterpret_cast<IMAGE_THUNK_DATA*>(base + d->FirstThunk);
        for (; name->u1.AddressOfData; ++name, ++at) {
            if (IMAGE_SNAP_BY_ORDINAL(name->u1.Ordinal)) continue;
            const auto* by = reinterpret_cast<const IMAGE_IMPORT_BY_NAME*>(base + name->u1.AddressOfData);
            if (lstrcmpA(reinterpret_cast<const char*>(by->Name), "GetForegroundWindow") != 0) continue;
            DWORD was = 0;
            if (!VirtualProtect(&at->u1.Function, sizeof(at->u1.Function), PAGE_READWRITE, &was)) return;
            InterlockedExchangePointer(reinterpret_cast<PVOID*>(&at->u1.Function), reinterpret_cast<PVOID>(front_is_the_game));
            VirtualProtect(&at->u1.Function, sizeof(at->u1.Function), was, &was);
        }
    }
}
// (a build may open small windows before the game's own, so new ones are looked for as long as it runs)
DWORD WINAPI pad_thread(LPVOID) {
    Listened all{};
    answer_front();
    for (;;) {
        EnumWindows(listen_to_window, reinterpret_cast<LPARAM>(&all));
        Widest most{}; EnumWindows(widest_window, reinterpret_cast<LPARAM>(&most)); g_game_window = most.hwnd;
        Sleep(1000);
    }
}

// XINPUT_STATE and XINPUT_CAPABILITIES, as Windows lays them out (xinput.h isn't included: its functions are this file's own).
struct PadState { DWORD packet; WORD buttons; BYTE triggers[2]; SHORT sticks[4]; };
struct PadCapabilities { BYTE type, subtype; WORD flags; WORD buttons; BYTE triggers[2]; SHORT sticks[4]; WORD motors[2]; };
static_assert(sizeof(PadState) == 16 && sizeof(PadCapabilities) == 20);
constexpr WORD kPadA = 0x1000;

DWORD pad_state(DWORD user, PadState* out) {
    if (user != 0 || !out) return ERROR_DEVICE_NOT_CONNECTED;
    const bool down = GetTickCount64() < g_pad_until;
    if (g_pad_was.exchange(down) != down) ++g_pad_packet;
    *out = PadState{}; out->packet = g_pad_packet; out->buttons = down ? kPadA : 0;
    return ERROR_SUCCESS;
}
DWORD pad_capabilities(DWORD user, PadCapabilities* out) {
    if (user != 0 || !out) return ERROR_DEVICE_NOT_CONNECTED;
    *out = PadCapabilities{}; out->type = 1; out->subtype = 1; out->buttons = 0xF3FF; out->triggers[0] = out->triggers[1] = 0xFF;
    for (SHORT& s : out->sticks) s = SHORT(0x7FFF);
    return ERROR_SUCCESS;
}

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
        Sleep(5);
    }
    // The game makes its lists right after its window, and then they can't be made longer any more. So they come first, in every build:
    // looking for the window four times a second, and VISE's own start before this, took longer than that in some starts (Suspect
    // 3.3.0, 31 Dec 2026: 211 and 217 of 640 cars found no place in two of four; Golden Hour, 27 Dec). Where the process's program isn't
    // the game, but a host that loads it, this finds nothing to do, and VISE says later where the game is.
    ltl_game_at(reinterpret_cast<uint64_t>(GetModuleHandleW(nullptr)));
    // A build with a script host of its own (the Lab says so): that one places its hook first, and takes only the game's own code
    // there. This one goes in front of it afterwards.
    wchar_t host[4]{};
    if (GetEnvironmentVariableW(L"LTL_OTHER_HOST", host, 4) > 0) Sleep(10000);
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
        wchar_t pad[4]{};
        if (GetEnvironmentVariableW(L"LTL_PAD_PRESS", pad, 4) > 0 && pad[0] == L'1') {
            g_pad = true;
            HANDLE th = CreateThread(nullptr, 0, pad_thread, nullptr, 0, nullptr);
            if (th) CloseHandle(th);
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

#define FWD_PAD(fn_name, field, fallback, pad) \
    uintptr_t WINAPI fn_name(uintptr_t a1, uintptr_t a2, uintptr_t a3, uintptr_t a4, uintptr_t a5) { \
        if (g_pad) return static_cast<uintptr_t>(pad); \
        if (g_input_guard) return static_cast<uintptr_t>(fallback); \
        auto fn = real_xinput().field; \
        return fn ? fn(a1, a2, a3, a4, a5) : static_cast<uintptr_t>(fallback); \
    }
// (with the pad nobody holds, everything else reads as it does without one)
#define FWD(fn_name, field, fallback) FWD_PAD(fn_name, field, fallback, fallback)

FWD_PAD(ltl_XInputGetState, get_state, ERROR_DEVICE_NOT_CONNECTED, pad_state(DWORD(a1), reinterpret_cast<PadState*>(a2)))
FWD_PAD(ltl_XInputSetState, set_state, ERROR_DEVICE_NOT_CONNECTED, DWORD(a1) == 0 ? ERROR_SUCCESS : ERROR_DEVICE_NOT_CONNECTED)
FWD_PAD(ltl_XInputGetCapabilities, get_capabilities, ERROR_DEVICE_NOT_CONNECTED, pad_capabilities(DWORD(a1), reinterpret_cast<PadCapabilities*>(a3)))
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
#undef FWD_PAD

// For the test in src/lib.rs.
int32_t ltl_in_front(void* target, void* detour, void** before) {
    std::atomic<void*> was{nullptr};
    const bool in = vise::core::install_in_front(target, detour, was);
    *before = was.load();
    return in;
}

} // extern "C"
