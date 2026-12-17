#pragma once

#include <vise/dx12_overlay_host.hpp>
#include <vise/offline_core.hpp>

#include <atomic>
#include <cstddef>

#ifdef _WIN32

#ifndef WIN32_LEAN_AND_MEAN
#  define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#  define NOMINMAX
#endif

#include <windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>

namespace vise::core {

// Atomic single-slot vtable detour with automatic restoration on uninstall or
// destruction.
class VtableHook {
public:
    VtableHook() noexcept = default;
    ~VtableHook() noexcept;

    VtableHook(const VtableHook&) = delete;
    VtableHook& operator=(const VtableHook&) = delete;
    VtableHook(VtableHook&& other) noexcept;
    VtableHook& operator=(VtableHook&& other) noexcept;

    bool install(void* object,
                 std::size_t slot_index,
                 void* detour,
                 void** out_original) noexcept;

    void uninstall() noexcept;

    bool installed() const noexcept;
    void* original() const noexcept;

private:
    void** vtable_ = nullptr;
    std::size_t slot_index_ = 0;
    void* original_ = nullptr;
    bool installed_ = false;
};

// Hooks IDXGISwapChain::Present (COM slot 8) and IDXGISwapChain::ResizeBuffers
// (COM slot 13) on a live IDXGISwapChain3 and drives an internal
// Dx12OverlayHost against a vise::offline::Core.
class Dx12SwapChainHook {
public:
    static constexpr std::size_t present_vtable_slot = 8u;
    static constexpr std::size_t resize_buffers_vtable_slot = 13u;

    Dx12SwapChainHook() noexcept = default;
    ~Dx12SwapChainHook() noexcept;

    Dx12SwapChainHook(const Dx12SwapChainHook&) = delete;
    Dx12SwapChainHook& operator=(const Dx12SwapChainHook&) = delete;
    Dx12SwapChainHook(Dx12SwapChainHook&&) = delete;
    Dx12SwapChainHook& operator=(Dx12SwapChainHook&&) = delete;

    HRESULT install(IDXGISwapChain3* swap_chain,
                    ID3D12CommandQueue* command_queue,
                    vise::offline::Core& core,
                    vise::offline::Core::UiTabObserver observer = nullptr,
                    void* observer_ctx = nullptr) noexcept;

    void uninstall() noexcept;

    bool installed() const noexcept;
    Dx12FrameStats stats() const noexcept;

private:
    using PresentFn = HRESULT(WINAPI*)(IDXGISwapChain* swap_chain,
                                       UINT sync_interval,
                                       UINT flags);
    using ResizeBuffersFn = HRESULT(WINAPI*)(IDXGISwapChain* swap_chain,
                                             UINT buffer_count,
                                             UINT width,
                                             UINT height,
                                             DXGI_FORMAT new_format,
                                             UINT swap_chain_flags);

    static HRESULT WINAPI detour_present(IDXGISwapChain* swap_chain,
                                         UINT sync_interval,
                                         UINT flags);
    static HRESULT WINAPI detour_resize_buffers(IDXGISwapChain* swap_chain,
                                                UINT buffer_count,
                                                UINT width,
                                                UINT height,
                                                DXGI_FORMAT new_format,
                                                UINT swap_chain_flags);

    Dx12OverlayHost overlay_{};
    VtableHook present_hook_{};
    VtableHook resize_buffers_hook_{};
    IDXGISwapChain3* swap_chain_ = nullptr;
    vise::offline::Core* core_ = nullptr;
    vise::offline::Core::UiTabObserver observer_ = nullptr;
    void* observer_ctx_ = nullptr;
    std::atomic<bool> installed_{false};
};

} // namespace vise::core

#endif // _WIN32
