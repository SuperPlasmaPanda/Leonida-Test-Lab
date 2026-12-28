// A program that chooses its Direct3D 12 version in its own first lines and loads it only then (Visix) must find it as it chose, with the card
// timer (timer/cardtimer.cpp) in it from before those lines; and the timer must still be in its way to the card, once its call comes.
// A stand-in d3d12.dll notes the program's D3D12SDKVersion as it is loaded, as Windows' does. It ends with 0 and "ok", or says what broke.
//
//   Linux:  sh tests/card-timer-late.sh   (MinGW, newer D3D12 headers than its own in $DXH, and wine)
#ifdef STAND_IN   // ---- d3d12.dll ----
#include <windows.h>
UINT g_seen = 0;
extern "C" __declspec(dllexport) UINT Seen() { return g_seen; }
extern "C" __declspec(dllexport) HRESULT WINAPI D3D12CreateDevice(void*, int, const GUID*, void**) { return g_seen == 0 ? 0x1234 : 0x887E0003; }
extern "C" __declspec(dllexport) HRESULT WINAPI D3D12GetDebugInterface(const GUID*, void**) { return E_NOINTERFACE; }
BOOL WINAPI DllMain(HINSTANCE, DWORD why, void*) { if (why == DLL_PROCESS_ATTACH) if (auto* v = (UINT*)GetProcAddress(GetModuleHandleW(nullptr), "D3D12SDKVersion")) g_seen = *v; return TRUE; }
#else             // ---- the program, with the timer built in ----
#include "../timer/cardtimer.cpp"
extern "C" { __declspec(dllexport) UINT D3D12SDKVersion = 620; }
int main()
{
    // (DllMain of the timer: it runs in the held program, before all of this)
    Start();
    if (GetModuleHandleW(L"d3d12.dll")) { puts("BROKEN: the timer loaded Direct3D 12 before the program's own first line"); return 1; }
    D3D12SDKVersion = 0; void* out = nullptr;
    HRESULT hr = D3D12CreateDevice(nullptr, D3D_FEATURE_LEVEL_12_0, IID_ID3D12Device, &out);
    if (hr != 0x1234) { printf("BROKEN: the program got 0x%08lX, not its own version's answer\n", (unsigned long)hr); return 1; }
    if (!r_CreateDevice) { puts("BROKEN: the program's call went past the timer"); return 1; }
    puts("ok"); return 0;
}
#endif
