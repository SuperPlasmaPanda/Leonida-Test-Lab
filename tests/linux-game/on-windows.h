// What testgame.c takes from Linux and SDL3, on Windows itself: one program, with no library beside it. Only what testgame.c uses.
// "Full screen" is what SDL's is on Linux: a window without a border over the whole screen, at the screen's own size.
#define WIN32_LEAN_AND_MEAN
#define VK_USE_PLATFORM_WIN32_KHR
#include <windows.h>
#include <mmsystem.h>
#include <direct.h>
#include <pthread.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>
#include <vulkan/vulkan.h>
#define mkdir(path, mode) _mkdir(path)
static void pause(void) { Sleep(INFINITE); }

typedef struct SDL_Window { HWND h; } SDL_Window;
typedef union { uint32_t type; struct { uint32_t type, reserved; uint64_t time; uint32_t window, which, scancode, key; } k; } Event;
enum { QUIT = 0x100, KEY_DOWN = 0x300, FOCUS_GAINED = 0x20E, FOCUS_LOST = 0x20F, ENTER = 40, ESCAPE = 41 };

static Event waiting[64]; static unsigned came, taken; static SDL_Window theWindow;
static void note(uint32_t type, uint32_t key) { if (came - taken < 64) { waiting[came % 64] = (Event){ .k = { .type = type, .scancode = key } }; came++; } }
static LRESULT CALLBACK heard(HWND h, UINT m, WPARAM w, LPARAM l)
{
    switch (m)
    {
        case WM_CLOSE: note(QUIT, 0); return 0;
        case WM_SETFOCUS: note(FOCUS_GAINED, 0); return 0;
        case WM_KILLFOCUS: note(FOCUS_LOST, 0); return 0;
        case WM_KEYDOWN: note(KEY_DOWN, w == VK_RETURN ? ENTER : w == VK_ESCAPE ? ESCAPE : (uint32_t)w); return 0;
    }
    return DefWindowProcA(h, m, w, l);
}
static bool SDL_Init(uint32_t parts) { (void)parts; SetProcessDPIAware(); timeBeginPeriod(1); return true; }
static const char *SDL_GetError(void) { static char s[40]; snprintf(s, sizeof s, "Windows error %lu", GetLastError()); return s; }
static const char *SDL_GetCurrentVideoDriver(void) { return "windows"; }
static SDL_Window *SDL_CreateWindow(const char *title, int w, int h, uint64_t flags)
{
    WNDCLASSA c = { .lpfnWndProc = heard, .hInstance = GetModuleHandleA(0), .hCursor = LoadCursorA(0, (LPCSTR)IDC_ARROW), .lpszClassName = "testgame" }; RegisterClassA(&c);
    bool full = flags & 1; DWORD style = full ? WS_POPUP : WS_OVERLAPPEDWINDOW; RECT r = { 0, 0, w, h }; int x = CW_USEDEFAULT, y = CW_USEDEFAULT;
    if (full) { r.right = GetSystemMetrics(SM_CXSCREEN); r.bottom = GetSystemMetrics(SM_CYSCREEN); x = y = 0; } else AdjustWindowRect(&r, style, FALSE);
    theWindow.h = CreateWindowExA(0, "testgame", title, style | WS_VISIBLE, x, y, r.right - r.left, r.bottom - r.top, 0, 0, c.hInstance, 0);
    if (theWindow.h) SetForegroundWindow(theWindow.h);
    return theWindow.h ? &theWindow : 0;
}
static bool SDL_SetWindowTitle(SDL_Window *w, const char *title) { return SetWindowTextA(w->h, title); }
static bool SDL_GetWindowSizeInPixels(SDL_Window *w, int *x, int *y) { RECT r; if (!GetClientRect(w->h, &r)) return false; *x = r.right; *y = r.bottom; return true; }
static bool SDL_PollEvent(Event *e)
{
    MSG m; while (PeekMessageA(&m, 0, 0, 0, PM_REMOVE)) { TranslateMessage(&m); DispatchMessageA(&m); }
    if (came == taken) return false; *e = waiting[taken++ % 64]; return true;
}
static void SDL_Quit(void) { if (theWindow.h) DestroyWindow(theWindow.h); timeEndPeriod(1); }
static const char *const *SDL_Vulkan_GetInstanceExtensions(uint32_t *n) { static const char *const names[] = { "VK_KHR_surface", "VK_KHR_win32_surface" }; *n = 2; return names; }
static bool SDL_Vulkan_CreateSurface(SDL_Window *w, VkInstance i, const VkAllocationCallbacks *a, VkSurfaceKHR *s)
{
    return vkCreateWin32SurfaceKHR(i, &(VkWin32SurfaceCreateInfoKHR){ VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR, .hinstance = GetModuleHandleA(0), .hwnd = w->h }, a, s) == VK_SUCCESS;
}
// (controllers are counted on Linux only: the Windows Lab checks its own way of keeping them out with real builds)
static bool SDL_InitSubSystem(uint32_t parts) { (void)parts; return false; }
static uint32_t *SDL_GetGamepads(int *n) { *n = 0; return 0; }
static void SDL_free(void *x) { free(x); }

// The Lab hook's shared memory (hook/SPEC.md).
static void *hook_memory(uint32_t bytes)
{
    char name[64]; snprintf(name, sizeof name, "Local\\LTL-hook-%lu", GetCurrentProcessId());
    HANDLE m = CreateFileMappingA(INVALID_HANDLE_VALUE, 0, PAGE_READWRITE, 0, bytes, name); return m ? MapViewOfFile(m, FILE_MAP_ALL_ACCESS, 0, 0, bytes) : 0;
}
