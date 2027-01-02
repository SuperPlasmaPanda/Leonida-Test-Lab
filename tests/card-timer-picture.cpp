// Asks for pictures of a made-up game (timer/picture.h): 4K in a small window, in each of the ways a game shows its picture.
// It ends with 0 and "ok", or says what broke. Needs Direct3D 12 (Windows, or wine with a Vulkan driver).
//
//   Linux:    x86_64-w64-mingw32-g++ -std=c++17 -O1 -static -o /tmp/picture.exe tests/card-timer-picture.cpp -ld3d12 -ldxgi -ldxguid && xvfb-run wine /tmp/picture.exe
//   Windows:  cl /O2 /EHsc /std:c++17 /MT /W3 tests\card-timer-picture.cpp /Fe:%TEMP%\picture.exe /link d3d12.lib dxgi.lib dxguid.lib user32.lib && %TEMP%\picture.exe
#define _CRT_SECURE_NO_WARNINGS
#define CINTERFACE
#define COBJMACROS
#define NOMINMAX
#include <windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>
#include <atomic>
#include <cstdarg>
#include <string>
#include <thread>
#include <utility>
namespace { void Log(const char* f, ...) { va_list a; va_start(a, f); vprintf(f, a); va_end(a); puts(""); }
#include "../timer/picture.h"
}

void Must(bool ok, const char* what) { if (!ok) { printf("BROKEN: %s\n", what); fflush(stdout); exit(3); } }
const UINT W = 3840, H = 2160;

void Try(IDXGIFactory4* factory, ID3D12Device* d, ID3D12CommandQueue* q, DXGI_FORMAT format, const wchar_t* file, bool kept)
{
    HWND w = CreateWindowA("STATIC", "made-up game", WS_POPUP | WS_VISIBLE, 0, 0, 640, 480, nullptr, nullptr, nullptr, nullptr);
    DXGI_SWAP_CHAIN_DESC1 sd{}; sd.Width = W; sd.Height = H; sd.Format = format; sd.SampleDesc.Count = 1; sd.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT; sd.BufferCount = 2; sd.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    IDXGISwapChain1* s1 = nullptr; Must(SUCCEEDED(IDXGIFactory4_CreateSwapChainForHwnd(factory, (IUnknown*)q, w, &sd, nullptr, nullptr, &s1)), "no swap chain");
    IDXGISwapChain3* s = nullptr; Must(SUCCEEDED(IDXGISwapChain1_QueryInterface(s1, IID_IDXGISwapChain3, (void**)&s)), "no swap chain 3");
    D3D12_DESCRIPTOR_HEAP_DESC hd{}; hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV; hd.NumDescriptors = 1; ID3D12DescriptorHeap* heap = nullptr; ID3D12Device_CreateDescriptorHeap(d, &hd, IID_ID3D12DescriptorHeap, (void**)&heap);
    typedef D3D12_CPU_DESCRIPTOR_HANDLE*(STDMETHODCALLTYPE* Start)(ID3D12DescriptorHeap*, D3D12_CPU_DESCRIPTOR_HANDLE*); D3D12_CPU_DESCRIPTOR_HANDLE rtv{};
    ((Start)(*(void***)heap)[offsetof(ID3D12DescriptorHeapVtbl, GetCPUDescriptorHandleForHeapStart) / sizeof(void*)])(heap, &rtv);
    char name[64]; snprintf(name, sizeof name, "Local\\LTL-picture-%lu", GetCurrentProcessId()); HANDLE m = OpenFileMappingA(FILE_MAP_ALL_ACCESS, FALSE, name); Must(m, "the timer has no place to ask for a picture");
    uint8_t* at = (uint8_t*)MapViewOfFile(m, FILE_MAP_ALL_ACCESS, 0, 0, 4096); Must(at && !memcmp(at + 4, "LTLP", 4), "it is not ready"); volatile LONG* state = (volatile LONG*)at; InterlockedExchange(state, 0);
    ID3D12Fence* f = nullptr; ID3D12Device_CreateFence(d, 0, D3D12_FENCE_FLAG_NONE, IID_ID3D12Fence, (void**)&f); UINT64 n = 0; HANDLE e = CreateEventA(nullptr, FALSE, FALSE, nullptr);
    for (int frame = 0; frame < 400 && *state < 3; frame++)
    {
        ID3D12CommandAllocator* a = nullptr; ID3D12GraphicsCommandList* l = nullptr; ID3D12Resource* b = nullptr;
        ID3D12Device_CreateCommandAllocator(d, D3D12_COMMAND_LIST_TYPE_DIRECT, IID_ID3D12CommandAllocator, (void**)&a); ID3D12Device_CreateCommandList(d, 0, D3D12_COMMAND_LIST_TYPE_DIRECT, a, nullptr, IID_ID3D12GraphicsCommandList, (void**)&l);
        IDXGISwapChain3_GetBuffer(s, IDXGISwapChain3_GetCurrentBackBufferIndex(s), IID_ID3D12Resource, (void**)&b); ID3D12Device_CreateRenderTargetView(d, b, nullptr, rtv);
        D3D12_RESOURCE_BARRIER x{}; x.Transition.pResource = b; x.Transition.StateBefore = D3D12_RESOURCE_STATE_PRESENT; x.Transition.StateAfter = D3D12_RESOURCE_STATE_RENDER_TARGET; ID3D12GraphicsCommandList_ResourceBarrier(l, 1, &x);
        // (left red, right half green and half blue, and one white point: frame 0 is all black)
        float black[4] = {0, 0, 0, 1}, red[4] = {1, 0, 0, 1}, mix[4] = {0, 0.5f, 1, 1}, white[4] = {1, 1, 1, 1}; D3D12_RECT left{0, 0, (LONG)W / 2, (LONG)H}, right{(LONG)W / 2, 0, (LONG)W, (LONG)H}, point{(LONG)W - 1, (LONG)H - 1, (LONG)W, (LONG)H};
        if (!frame) ID3D12GraphicsCommandList_ClearRenderTargetView(l, rtv, black, 0, nullptr);
        else { ID3D12GraphicsCommandList_ClearRenderTargetView(l, rtv, red, 1, &left); ID3D12GraphicsCommandList_ClearRenderTargetView(l, rtv, mix, 1, &right); ID3D12GraphicsCommandList_ClearRenderTargetView(l, rtv, white, 1, &point); }
        std::swap(x.Transition.StateBefore, x.Transition.StateAfter); ID3D12GraphicsCommandList_ResourceBarrier(l, 1, &x); ID3D12GraphicsCommandList_Close(l); ID3D12CommandList* ls[] = {(ID3D12CommandList*)l}; ID3D12CommandQueue_ExecuteCommandLists(q, 1, ls);
        if (frame == 3) { wcscpy((wchar_t*)(at + 16), file); InterlockedExchange(state, 1); }
        PictureIfAsked((IDXGISwapChain*)s, 0); Must(SUCCEEDED(IDXGISwapChain3_Present(s, 0, 0)), "present failed");
        ID3D12CommandQueue_Signal(q, f, ++n); ID3D12Fence_SetEventOnCompletion(f, n, e); WaitForSingleObject(e, 5000); ID3D12Resource_Release(b); ID3D12GraphicsCommandList_Release(l); ID3D12CommandAllocator_Release(a);
        if (frame > 3) Sleep(5);
    }
    printf("format %d: state %ld %s\n", (int)format, (long)*state, (char*)at + 2048); Must(*state == (kept ? 3 : 4), "not the answer it should be");
    if (kept)
    {
        FILE* p = _wfopen(file, L"rb"); Must(p, "no file"); std::vector<uint8_t> v(54 + (size_t)W * H * 4 + 1); Must(fread(v.data(), 1, v.size(), p) == v.size() - 1, "the file's size"); fclose(p); _wremove(file);
        auto px = [&](UINT x, UINT y) { uint32_t c; memcpy(&c, &v[54 + ((size_t)y * W + x) * 4], 4); return c & 0xFFFFFF; }; uint32_t mix = px(W / 2, 7); int g = mix >> 8 & 255;
        printf("  %06X %06X %06X\n", px(0, 0), mix, px(W - 1, H - 1));
        Must(px(W / 2 - 1, H - 1) == 0xFF0000 && (mix & 0xFF00FF) == 0xFF && g > 126 && g < 129 && px(W - 1, H - 1) == 0xFFFFFF, "the colours or places");
    }
    UnmapViewOfFile(at); CloseHandle(m); IDXGISwapChain3_Release(s); IDXGISwapChain1_Release(s1); DestroyWindow(w);
}

int main()
{
    PictureReady();
    IDXGIFactory4* factory = nullptr; Must(SUCCEEDED(CreateDXGIFactory1(IID_IDXGIFactory4, (void**)&factory)), "no factory");
    ID3D12Device* d = nullptr; Must(SUCCEEDED(D3D12CreateDevice(nullptr, D3D_FEATURE_LEVEL_11_0, IID_ID3D12Device, (void**)&d)), "no device");
    D3D12_COMMAND_QUEUE_DESC qd{}; ID3D12CommandQueue* q = nullptr; Must(SUCCEEDED(ID3D12Device_CreateCommandQueue(d, &qd, IID_ID3D12CommandQueue, (void**)&q)), "no queue"); g_shows.store(q);
    Try(factory, d, q, DXGI_FORMAT_R8G8B8A8_UNORM, L"picture-8.bmp", true); Try(factory, d, q, DXGI_FORMAT_B8G8R8A8_UNORM, L"picture-b.bmp", true);
    Try(factory, d, q, DXGI_FORMAT_R10G10B10A2_UNORM, L"picture-10.bmp", true); Try(factory, d, q, DXGI_FORMAT_R16G16B16A16_FLOAT, L"picture-h.bmp", false);
    printf("ok\n"); return 0;
}
