#include <vise/vtable_hook.hpp>

#ifdef _WIN32

#include <cstdint>

namespace vise::core {
namespace {

using SwapChainPresentFn = HRESULT(WINAPI*)(IDXGISwapChain* swap_chain,
                                            UINT sync_interval,
                                            UINT flags);
using SwapChainResizeBuffersFn = HRESULT(WINAPI*)(IDXGISwapChain* swap_chain,
                                                  UINT buffer_count,
                                                  UINT width,
                                                  UINT height,
                                                  DXGI_FORMAT new_format,
                                                  UINT swap_chain_flags);

struct SrwExclusiveLock {
    explicit SrwExclusiveLock(SRWLOCK& lock) noexcept
        : lock_(lock)
    {
        AcquireSRWLockExclusive(&lock_);
    }

    ~SrwExclusiveLock() noexcept
    {
        ReleaseSRWLockExclusive(&lock_);
    }

    SrwExclusiveLock(const SrwExclusiveLock&) = delete;
    SrwExclusiveLock& operator=(const SrwExclusiveLock&) = delete;

private:
    SRWLOCK& lock_;
};

SRWLOCK g_hook_lock = SRWLOCK_INIT;
CONDITION_VARIABLE g_detour_cv = CONDITION_VARIABLE_INIT;
Dx12SwapChainHook* g_active_hook = nullptr;
SwapChainPresentFn g_original_present = nullptr;
SwapChainResizeBuffersFn g_original_resize_buffers = nullptr;
uint32_t g_active_detours = 0;
DWORD g_detour_thread_id = 0;

} // namespace

VtableHook::~VtableHook() noexcept
{
    uninstall();
}

VtableHook::VtableHook(VtableHook&& other) noexcept
    : vtable_(other.vtable_),
      slot_index_(other.slot_index_),
      original_(other.original_),
      installed_(other.installed_)
{
    other.vtable_ = nullptr;
    other.slot_index_ = 0;
    other.original_ = nullptr;
    other.installed_ = false;
}

VtableHook& VtableHook::operator=(VtableHook&& other) noexcept
{
    if (this != &other) {
        uninstall();
        vtable_ = other.vtable_;
        slot_index_ = other.slot_index_;
        original_ = other.original_;
        installed_ = other.installed_;
        other.vtable_ = nullptr;
        other.slot_index_ = 0;
        other.original_ = nullptr;
        other.installed_ = false;
    }
    return *this;
}

bool VtableHook::install(void* object,
                         std::size_t slot_index,
                         void* detour,
                         void** out_original) noexcept
{
    if (out_original != nullptr)
        *out_original = nullptr;

    if (installed_ || object == nullptr || detour == nullptr)
        return false;

    void** vtable = *reinterpret_cast<void***>(object);
    if (vtable == nullptr)
        return false;

    void** slot = &vtable[slot_index];
    void* current = *slot;
    if (current == nullptr)
        return false;

    DWORD old_protect = 0;
    if (!VirtualProtect(slot, sizeof(void*), PAGE_READWRITE, &old_protect))
        return false;

    if (out_original != nullptr)
        *out_original = current;

    void* previous = InterlockedExchangePointer(slot, detour);

    DWORD restore_protect = 0;
    (void)VirtualProtect(slot, sizeof(void*), old_protect, &restore_protect);

    vtable_ = vtable;
    slot_index_ = slot_index;
    original_ = previous;
    installed_ = true;
    if (out_original != nullptr)
        *out_original = previous;

    return true;
}

void VtableHook::uninstall() noexcept
{
    if (!installed_ || vtable_ == nullptr)
        return;

    void** slot = &vtable_[slot_index_];
    DWORD old_protect = 0;
    if (VirtualProtect(slot, sizeof(void*), PAGE_READWRITE, &old_protect)) {
        (void)InterlockedExchangePointer(slot, original_);
        DWORD restore_protect = 0;
        (void)VirtualProtect(slot, sizeof(void*), old_protect, &restore_protect);
    }

    vtable_ = nullptr;
    slot_index_ = 0;
    original_ = nullptr;
    installed_ = false;
}

bool VtableHook::installed() const noexcept
{
    return installed_;
}

void* VtableHook::original() const noexcept
{
    return original_;
}

Dx12SwapChainHook::~Dx12SwapChainHook() noexcept
{
    uninstall();
}

HRESULT Dx12SwapChainHook::install(IDXGISwapChain3* swap_chain,
                                   ID3D12CommandQueue* command_queue,
                                   vise::offline::Core& core,
                                   vise::offline::Core::UiTabObserver observer,
                                   void* observer_ctx) noexcept
{
    if (swap_chain == nullptr || command_queue == nullptr)
        return E_INVALIDARG;

    SrwExclusiveLock lock(g_hook_lock);
    if (installed_.load(std::memory_order_acquire) || g_active_hook != nullptr)
        return E_UNEXPECTED;

    const HRESULT attach_hr = overlay_.attach(swap_chain, command_queue);
    if (FAILED(attach_hr))
        return attach_hr;

    void* orig_present = nullptr;
    if (!present_hook_.install(swap_chain,
                               present_vtable_slot,
                               reinterpret_cast<void*>(&detour_present),
                               &orig_present)) {
        overlay_.detach();
        return E_FAIL;
    }

    g_original_present = reinterpret_cast<PresentFn>(orig_present);

    void* orig_resize = nullptr;
    if (!resize_buffers_hook_.install(swap_chain,
                                      resize_buffers_vtable_slot,
                                      reinterpret_cast<void*>(&detour_resize_buffers),
                                      &orig_resize)) {
        present_hook_.uninstall();
        overlay_.detach();
        return E_FAIL;
    }

    g_original_resize_buffers = reinterpret_cast<ResizeBuffersFn>(orig_resize);
    swap_chain_ = swap_chain;
    core_ = &core;
    observer_ = observer;
    observer_ctx_ = observer_ctx;
    g_active_hook = this;
    installed_.store(true, std::memory_order_release);
    return S_OK;
}

void Dx12SwapChainHook::uninstall() noexcept
{
    SrwExclusiveLock lock(g_hook_lock);
    if (!installed_.load(std::memory_order_acquire))
        return;

    // Restore both vtable slots before detaching the overlay so no concurrent
    // Present or ResizeBuffers call enters a detached host.
    present_hook_.uninstall();
    resize_buffers_hook_.uninstall();

    if (g_active_hook == this)
        g_active_hook = nullptr;

    const DWORD current_tid = GetCurrentThreadId();
    while (g_active_detours > 0u && g_detour_thread_id != current_tid) {
        (void)SleepConditionVariableSRW(&g_detour_cv, &g_hook_lock, INFINITE, 0);
    }

    installed_.store(false, std::memory_order_release);
    swap_chain_ = nullptr;
    core_ = nullptr;
    observer_ = nullptr;
    observer_ctx_ = nullptr;

    overlay_.detach();
}

bool Dx12SwapChainHook::installed() const noexcept
{
    return installed_.load(std::memory_order_acquire);
}

Dx12FrameStats Dx12SwapChainHook::stats() const noexcept
{
    return overlay_.stats();
}

HRESULT WINAPI Dx12SwapChainHook::detour_present(IDXGISwapChain* swap_chain,
                                                 UINT sync_interval,
                                                 UINT flags)
{
    PresentFn original = nullptr;
    Dx12SwapChainHook* active = nullptr;
    bool matched = false;

    {
        SrwExclusiveLock lock(g_hook_lock);
        original = g_original_present;
        active = g_active_hook;
        if (active != nullptr &&
            static_cast<IDXGISwapChain*>(active->swap_chain_) == swap_chain) {
            ++g_active_detours;
            g_detour_thread_id = GetCurrentThreadId();
            matched = true;
        }
    }

    if (matched) {
        (void)active->overlay_.render_frame(
            *active->core_,
            nullptr,
            false,
            active->observer_,
            active->observer_ctx_);

        SrwExclusiveLock lock(g_hook_lock);
        if (g_active_detours > 0u)
            --g_active_detours;
        if (g_active_detours == 0u) {
            g_detour_thread_id = 0;
            WakeAllConditionVariable(&g_detour_cv);
        }
    }

    if (original == nullptr)
        return E_UNEXPECTED;

    return original(swap_chain, sync_interval, flags);
}

HRESULT WINAPI Dx12SwapChainHook::detour_resize_buffers(IDXGISwapChain* swap_chain,
                                                        UINT buffer_count,
                                                        UINT width,
                                                        UINT height,
                                                        DXGI_FORMAT new_format,
                                                        UINT swap_chain_flags)
{
    ResizeBuffersFn original = nullptr;
    Dx12SwapChainHook* active = nullptr;
    bool matched = false;

    {
        SrwExclusiveLock lock(g_hook_lock);
        original = g_original_resize_buffers;
        active = g_active_hook;
        if (active != nullptr &&
            static_cast<IDXGISwapChain*>(active->swap_chain_) == swap_chain) {
            ++g_active_detours;
            g_detour_thread_id = GetCurrentThreadId();
            matched = true;
        }
    }

    if (original == nullptr) {
        if (matched) {
            SrwExclusiveLock lock(g_hook_lock);
            if (g_active_detours > 0u)
                --g_active_detours;
            if (g_active_detours == 0u) {
                g_detour_thread_id = 0;
                WakeAllConditionVariable(&g_detour_cv);
            }
        }
        return E_UNEXPECTED;
    }

    if (!matched) {
        return original(swap_chain, buffer_count, width, height,
                        new_format, swap_chain_flags);
    }

    active->overlay_.before_resize();
    const HRESULT hr = original(swap_chain, buffer_count, width, height,
                                new_format, swap_chain_flags);
    if (SUCCEEDED(hr))
        (void)active->overlay_.after_resize();

    {
        SrwExclusiveLock lock(g_hook_lock);
        if (g_active_detours > 0u)
            --g_active_detours;
        if (g_active_detours == 0u) {
            g_detour_thread_id = 0;
            WakeAllConditionVariable(&g_detour_cv);
        }
    }

    return hr;
}

} // namespace vise::core

#endif // _WIN32
