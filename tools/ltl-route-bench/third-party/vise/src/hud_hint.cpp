#include <vise/hud_hint.hpp>

#include <array>
#include <cmath>
#include <cstring>
#include <utility>

namespace vise::core {
namespace {

// Message layout (game 1.0.2.1; the profile's hooks.hud_hint code checks or
// code patterns pin the game code that fills it in).
constexpr std::size_t off_vtable = 0x00u;
constexpr std::size_t off_vtable2 = 0x10u;
constexpr std::size_t off_field_34 = 0x34u;
constexpr std::size_t off_field_38 = 0x38u;
constexpr std::size_t off_field_3c = 0x3Cu;
constexpr std::size_t off_field_40 = 0x40u;
constexpr std::size_t off_type = 0x48u;
constexpr std::size_t off_seconds = 0x4Cu;
constexpr std::size_t off_title_label = 0x58u;
constexpr std::size_t off_title_text = 0x60u;
constexpr std::size_t off_body_label = 0x68u;
constexpr std::size_t off_body_text = 0x70u;
constexpr std::size_t off_parts = 0x78u;
constexpr std::size_t part_size = 0x10u;

template <typename T>
void put(uint8_t* message, std::size_t offset, T value) noexcept
{
    std::memcpy(message + offset, &value, sizeof(value));
}

struct TextRead {
    const char* source = nullptr;
    std::array<char, hud_hint_max_text + 1u> bytes{};
    std::size_t length = 0u;
    bool terminated = false;
};

void read_text_thunk(void* user)
{
    auto& read = *static_cast<TextRead*>(user);
    for (std::size_t i = 0; i < read.bytes.size(); ++i) {
        const char c = read.source[i];
        if (c == '\0') {
            read.length = i;
            read.terminated = true;
            return;
        }
        read.bytes[i] = c;
    }
}

// Reads NUL-terminated text of at most hud_hint_max_text bytes. False for a
// null pointer, a fault, a missing NUL or a control character (DEL included).
bool read_text(const void* source, std::string& out) noexcept
{
    if (!source)
        return false;
    TextRead read{};
    read.source = static_cast<const char*>(source);
    if (invoke_guarded(read_text_thunk, &read).faulted || !read.terminated)
        return false;
    for (std::size_t i = 0; i < read.length; ++i) {
        const auto c = static_cast<unsigned char>(read.bytes[i]);
        if (c < 0x20u || c == 0x7Fu)
            return false;
    }
    try {
        out.assign(read.bytes.data(), read.length);
    } catch (...) {
        return false;
    }
    return true;
}

struct LockCall {
    void (*fn)(void*) = nullptr;
    void* lock = nullptr;
};

void lock_thunk(void* user)
{
    const auto& call = *static_cast<const LockCall*>(user);
    call.fn(call.lock);
}

struct BuildCall {
    const HudHintGame* game = nullptr;
    const HudHint* hint = nullptr;
    uint32_t id = 0u;
    bool threw = false;
};

void build_thunk(void* user)
{
    auto& call = *static_cast<BuildCall*>(user);
    try {
        call.id = build_and_post_hud_hint(*call.game, *call.hint);
    } catch (...) {
        call.threw = true;
    }
}

void report_fault(const HudHintNative& native, const char* step, const void* target,
                  const FaultReport& report) noexcept
{
    if (native.on_fault)
        native.on_fault(step, target, report);
}

} // namespace

bool resolve_hud_hint(const HudHintHook& hook, uint64_t image_base, uint32_t image_size,
                      HudHintGame& out) noexcept
{
    const uint32_t rvas[] = {
        hook.native_lock, hook.lock,      hook.unlock,     hook.message_manager,
        hook.allocate,    hook.base_init, hook.part_init,  hook.set_string,
        hook.post,        hook.vtable,    hook.vtable2,
    };
    for (const uint32_t rva : rvas) {
        if (rva == 0u || rva >= image_size)
            return false;
    }
    const auto at = [image_base](uint32_t rva) {
        return reinterpret_cast<void*>(static_cast<uintptr_t>(image_base + rva));
    };
    HudHintGame game{};
    game.native_lock = at(hook.native_lock);
    game.lock = reinterpret_cast<void (*)(void*)>(at(hook.lock));
    game.unlock = reinterpret_cast<void (*)(void*)>(at(hook.unlock));
    game.message_manager = reinterpret_cast<void* (*)()>(at(hook.message_manager));
    game.allocate = reinterpret_cast<void* (*)(uint64_t)>(at(hook.allocate));
    game.base_init =
        reinterpret_cast<void* (*)(void*, uint32_t, void*, void*)>(at(hook.base_init));
    game.part_init = reinterpret_cast<void* (*)(void*)>(at(hook.part_init));
    game.set_string = reinterpret_cast<void (*)(void*, const char*)>(at(hook.set_string));
    game.post = reinterpret_cast<uint32_t (*)(void*, uint32_t, void*)>(at(hook.post));
    game.vtable = at(hook.vtable);
    game.vtable2 = at(hook.vtable2);
    out = game;
    return true;
}

uint32_t build_and_post_hud_hint(const HudHintGame& game, const HudHint& hint)
{
    void* const manager = game.message_manager();
    if (!manager)
        return 0u;
    auto* const message = static_cast<uint8_t*>(game.allocate(hud_hint_message_size));
    if (!message)
        return 0u;

    // As the game's constructor: the shared part first. With no script data
    // (source null) it finds none of its fields and leaves them 0; it still
    // reads *source_ref, so that points at a pointer.
    void* no_source_data = nullptr;
    game.base_init(message, hud_hint_message_type, &no_source_data, nullptr);

    put(message, off_vtable, game.vtable);
    put(message, off_vtable2, game.vtable2);
    put<uint32_t>(message, off_title_label, 0u);
    put<uint64_t>(message, off_title_text, 0u);
    put<uint32_t>(message, off_body_label, 0u);
    put<uint64_t>(message, off_body_text, 0u);
    for (std::size_t offset = off_parts; offset < hud_hint_message_size; offset += part_size)
        game.part_init(message + offset);

    // Literal text instead of label hashes (the labels stay 0). The game
    // copies the text.
    if (!hint.title.empty())
        game.set_string(message + off_title_text, hint.title.c_str());
    game.set_string(message + off_body_text, hint.body.c_str());

    put(message, off_field_34, hint.field_34);
    put(message, off_field_38, hint.field_38);
    put(message, off_field_3c, hint.field_3c);
    put(message, off_field_40, hint.field_40);
    put(message, off_seconds, hint.seconds);
    put(message, off_type, hud_hint_message_type);

    return game.post(manager, hud_hint_message_type, message);
}

vise_status_t hud_hint_native(void* user, NativeCallContext& ctx) noexcept
{
    auto* const native = static_cast<HudHintNative*>(user);
    if (!native || !native->thread_ready)
        return VISE_ERR_INTERNAL;
    if (native->disabled.load(std::memory_order_acquire))
        return VISE_ERR_UNAVAILABLE;
    if (ctx.arg_count != hud_hint_native_args)
        return VISE_ERR_INVALID_ARG;

    HudHint hint{};
    if (!read_text(ctx.arg_ptr(0), hint.title) || !read_text(ctx.arg_ptr(1), hint.body) ||
        hint.body.empty()) {
        return VISE_ERR_INVALID_ARG;
    }
    hint.seconds = ctx.arg_f32(2);
    if (!std::isfinite(hint.seconds) || hint.seconds < 0.0f ||
        hint.seconds > hud_hint_max_seconds) {
        return VISE_ERR_INVALID_ARG;
    }
    if (hint.seconds == 0.0f)
        hint.seconds = hud_hint_until_cleared_seconds;
    hint.field_34 = static_cast<uint32_t>(ctx.arg_u64(3));
    hint.field_38 = static_cast<uint32_t>(ctx.arg_u64(4));
    hint.field_3c = static_cast<uint32_t>(ctx.arg_u64(5));
    hint.field_40 = static_cast<uint32_t>(ctx.arg_u64(6));

    if (!native->thread_ready())
        return VISE_ERR_UNAVAILABLE;

    const HudHintGame& game = native->game;
    LockCall lock_call{game.lock, game.native_lock};
    const FaultReport lock_report = invoke_guarded(lock_thunk, &lock_call);
    if (lock_report.faulted) {
        native->disabled.store(true, std::memory_order_release);
        report_fault(*native, "lock", reinterpret_cast<const void*>(game.lock), lock_report);
        return VISE_ERR_INTERNAL;
    }

    BuildCall build{&game, &hint, 0u, false};
    const FaultReport build_report = invoke_guarded(build_thunk, &build);

    // The lock is given back whatever the build did.
    LockCall unlock_call{game.unlock, game.native_lock};
    const FaultReport unlock_report = invoke_guarded(lock_thunk, &unlock_call);

    if (build_report.faulted) {
        native->disabled.store(true, std::memory_order_release);
        report_fault(*native, "build", reinterpret_cast<const void*>(game.post), build_report);
    }
    if (unlock_report.faulted) {
        native->disabled.store(true, std::memory_order_release);
        report_fault(*native, "unlock", reinterpret_cast<const void*>(game.unlock),
                     unlock_report);
    }
    if (build_report.faulted || unlock_report.faulted || build.threw)
        return VISE_ERR_INTERNAL;

    ctx.set_return_i32(static_cast<int32_t>(build.id));
    return VISE_OK;
}

bool hud_hint_from_located(const LocatorResult& located, HudHintHook& out)
{
    if (!located.ok)
        return false;
    struct Field {
        std::string_view name;
        uint32_t HudHintHook::*member;
    };
    static constexpr Field fields[] = {
        {"native_lock", &HudHintHook::native_lock},
        {"lock", &HudHintHook::lock},
        {"unlock", &HudHintHook::unlock},
        {"message_manager", &HudHintHook::message_manager},
        {"allocate", &HudHintHook::allocate},
        {"base_init", &HudHintHook::base_init},
        {"part_init", &HudHintHook::part_init},
        {"set_string", &HudHintHook::set_string},
        {"post", &HudHintHook::post},
        {"vtable", &HudHintHook::vtable},
        {"vtable2", &HudHintHook::vtable2},
    };
    HudHintHook hook{};
    for (const auto& field : fields) {
        const auto rva = located.rva(field.name);
        if (!rva.has_value())
            return false;
        hook.*field.member = *rva;
    }
    out = std::move(hook);
    return true;
}

} // namespace vise::core
