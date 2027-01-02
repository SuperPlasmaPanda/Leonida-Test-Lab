// A picture of the game as it draws it: the frame it hands to Windows next, in its own size, before the window makes another of it (a 4K
// picture on a smaller screen). The Lab asks in shared memory, Local\LTL-picture-<pid>; nothing is done, but for one look at a number a
// frame, until it does. src/Ltl.Platform.Windows/Shots.cs is the other side.
//   0  state: 0 nothing, 1 asked (the Lab), 2 being made, 3 there, 4 not (why)      4  "LTLP", once this is ready
//   16 the .bmp to write, UTF-16, ending with 0 (the Lab)      2048  why not, ending with 0
constexpr size_t PICTURE_SIZE = 4096; constexpr LONG P_ASKED = 1, P_MAKING = 2, P_THERE = 3, P_NOT = 4;
uint8_t* g_picture = nullptr; std::atomic<ID3D12CommandQueue*> g_shows{nullptr};   // (the queue the shown pictures come from)

void PictureReady()
{
    char name[64]; snprintf(name, sizeof name, "Local\\LTL-picture-%lu", GetCurrentProcessId());
    HANDLE m = CreateFileMappingA(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, PICTURE_SIZE, name); if (!m) return;
    g_picture = (uint8_t*)MapViewOfFile(m, FILE_MAP_ALL_ACCESS, 0, 0, PICTURE_SIZE); if (g_picture) memcpy(g_picture + 4, "LTLP", 4);
}
void PictureOver(LONG state, const char* why) { snprintf((char*)g_picture + 2048, 512, "%s", why); if (*why) Log("no picture: %s", why); InterlockedExchange((volatile LONG*)g_picture, state); }

// One 0xXXRRGGBB, as a .bmp has it, of the ways a game shows its picture; false: another way (HDR).
bool PictureRow(DXGI_FORMAT f, const uint32_t* from, uint32_t* to, UINT width)
{
    switch (f)
    {
    case DXGI_FORMAT_B8G8R8A8_UNORM: case DXGI_FORMAT_B8G8R8A8_UNORM_SRGB: case DXGI_FORMAT_B8G8R8X8_UNORM: for (UINT x = 0; x < width; x++) to[x] = from[x] | 0xFF000000; return true;
    case DXGI_FORMAT_R8G8B8A8_UNORM: case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB: for (UINT x = 0; x < width; x++) to[x] = 0xFF000000 | (from[x] & 255) << 16 | (from[x] & 0xFF00) | (from[x] >> 16 & 255); return true;
    case DXGI_FORMAT_R10G10B10A2_UNORM: for (UINT x = 0; x < width; x++) to[x] = 0xFF000000 | (from[x] >> 2 & 255) << 16 | (from[x] >> 12 & 255) << 8 | (from[x] >> 22 & 255); return true;
    default: return false;
    }
}
void PictureWrite(std::vector<uint32_t> px, UINT width, UINT height)
{
    const wchar_t* path = (const wchar_t*)(g_picture + 16);
    BITMAPFILEHEADER h{}; BITMAPINFOHEADER i{}; DWORD bytes = (DWORD)(px.size() * 4);
    h.bfType = 0x4D42; h.bfOffBits = sizeof h + sizeof i; h.bfSize = h.bfOffBits + bytes; i.biSize = sizeof i; i.biWidth = (LONG)width; i.biHeight = -(LONG)height; i.biPlanes = 1; i.biBitCount = 32; i.biSizeImage = bytes;
    FILE* f = _wfopen(path, L"wb"); bool ok = f && fwrite(&h, sizeof h, 1, f) == 1 && fwrite(&i, sizeof i, 1, f) == 1 && fwrite(px.data(), 1, bytes, f) == bytes; if (f && fclose(f)) ok = false;
    PictureOver(ok ? P_THERE : P_NOT, ok ? "" : "its file could not be written");
}

// At a present, before it: the picture about to be shown is copied out on the queue it was drawn on.
const char* PictureTake(IDXGISwapChain* s)
{
    ID3D12CommandQueue* q = g_shows.load(); if (!q) return "it is not known which queue shows the pictures";
    UINT n = 0; IDXGISwapChain3* s3 = nullptr; if (SUCCEEDED(IDXGISwapChain_QueryInterface(s, IID_IDXGISwapChain3, (void**)&s3))) { n = IDXGISwapChain3_GetCurrentBackBufferIndex(s3); IDXGISwapChain3_Release(s3); }
    ID3D12Resource* shown = nullptr; if (FAILED(IDXGISwapChain_GetBuffer(s, n, IID_ID3D12Resource, (void**)&shown))) return "the shown picture was not given";
    ID3D12Device* d = nullptr; ID3D12Resource* back = nullptr; ID3D12CommandAllocator* a = nullptr; ID3D12GraphicsCommandList* l = nullptr; ID3D12Fence* f = nullptr; HANDLE done = nullptr; const char* why = nullptr;
    DXGI_SWAP_CHAIN_DESC sd{}; UINT width = 0, height = 0;
    do
    {
        // (the size and kind asked of the swap chain: a function that gives a struct back is called differently by C and C++)
        if (FAILED(IDXGISwapChain_GetDesc(s, &sd)) || FAILED(ID3D12Resource_GetDevice(shown, IID_ID3D12Device, (void**)&d))) { why = "the shown picture could not be asked about"; break; }
        width = sd.BufferDesc.Width; height = sd.BufferDesc.Height; uint32_t one = 0, two;
        if (!width || !height || width > 16384 || height > 16384) { why = "the shown picture has no size"; break; }
        if (!PictureRow(sd.BufferDesc.Format, &one, &two, 1)) { why = "the picture is shown in HDR or another way that can't be kept"; break; }
        if (sd.SampleDesc.Count > 1) { why = "the shown picture has more than one sample a pixel"; break; }
        UINT pitch = (width * 4 + 255) & ~255u;
        D3D12_HEAP_PROPERTIES hp{}; hp.Type = D3D12_HEAP_TYPE_READBACK; D3D12_RESOURCE_DESC rd{}; rd.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER; rd.Width = (UINT64)pitch * height; rd.Height = 1; rd.DepthOrArraySize = 1; rd.MipLevels = 1; rd.SampleDesc.Count = 1; rd.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
        if (FAILED(ID3D12Device_CreateCommittedResource(d, &hp, D3D12_HEAP_FLAG_NONE, &rd, D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_ID3D12Resource, (void**)&back))
            || FAILED(ID3D12Device_CreateCommandAllocator(d, D3D12_COMMAND_LIST_TYPE_DIRECT, IID_ID3D12CommandAllocator, (void**)&a))
            || FAILED(ID3D12Device_CreateCommandList(d, 0, D3D12_COMMAND_LIST_TYPE_DIRECT, a, nullptr, IID_ID3D12GraphicsCommandList, (void**)&l))
            || FAILED(ID3D12Device_CreateFence(d, 0, D3D12_FENCE_FLAG_NONE, IID_ID3D12Fence, (void**)&f)) || !(done = CreateEventA(nullptr, TRUE, FALSE, nullptr))) { why = "no memory for the copy"; break; }
        D3D12_RESOURCE_BARRIER b{}; b.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION; b.Transition.pResource = shown; b.Transition.Subresource = 0; b.Transition.StateBefore = D3D12_RESOURCE_STATE_PRESENT; b.Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE;
        ID3D12GraphicsCommandList_ResourceBarrier(l, 1, &b);
        D3D12_TEXTURE_COPY_LOCATION to{}, from{}; to.pResource = back; to.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT; to.PlacedFootprint.Footprint = { sd.BufferDesc.Format, width, height, 1, pitch }; from.pResource = shown; from.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
        ID3D12GraphicsCommandList_CopyTextureRegion(l, &to, 0, 0, 0, &from, nullptr);
        std::swap(b.Transition.StateBefore, b.Transition.StateAfter); ID3D12GraphicsCommandList_ResourceBarrier(l, 1, &b);
        if (FAILED(ID3D12GraphicsCommandList_Close(l))) { why = "the copy could not be written down"; break; }
        ID3D12CommandList* lists[] = { (ID3D12CommandList*)l }; ID3D12CommandQueue_ExecuteCommandLists(q, 1, lists);
        // (never let go of what the card may still be at: after 3 s all of it is left to it)
        if (FAILED(ID3D12CommandQueue_Signal(q, f, 1)) || FAILED(ID3D12Fence_SetEventOnCompletion(f, 1, done)) || WaitForSingleObject(done, 3000) != WAIT_OBJECT_0) { ID3D12Device_Release(d); return "the card did not copy it in 3 s"; }
        void* at = nullptr; if (FAILED(ID3D12Resource_Map(back, 0, nullptr, &at))) { why = "the copy could not be read"; break; }
        std::vector<uint32_t> px((size_t)width * height); for (UINT y = 0; y < height; y++) PictureRow(sd.BufferDesc.Format, (const uint32_t*)((const uint8_t*)at + (size_t)y * pitch), &px[(size_t)y * width], width);
        D3D12_RANGE none{0, 0}; ID3D12Resource_Unmap(back, 0, &none);
        std::thread(PictureWrite, std::move(px), width, height).detach();   // (the game goes on meanwhile)
    } while (false);
    if (done) CloseHandle(done);
    if (f) ID3D12Fence_Release(f);
    if (l) ID3D12GraphicsCommandList_Release(l);
    if (a) ID3D12CommandAllocator_Release(a);
    if (back) ID3D12Resource_Release(back);
    if (d) ID3D12Device_Release(d);
    ID3D12Resource_Release(shown); return why;
}
inline void PictureIfAsked(IDXGISwapChain* s, UINT flags)
{
    if (!g_picture || *(volatile LONG*)g_picture != P_ASKED || (flags & DXGI_PRESENT_TEST) || InterlockedCompareExchange((volatile LONG*)g_picture, P_MAKING, P_ASKED) != P_ASKED) return;
    if (const char* why = PictureTake(s)) PictureOver(P_NOT, why);
}
