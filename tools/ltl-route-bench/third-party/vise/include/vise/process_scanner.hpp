#pragma once

#include <vise/profile.hpp>

#include <cstdint>
#include <optional>

namespace vise::core {

struct MappedImageMatch {
    std::uintptr_t base_address = 0;
    PeIdentity identity{};
};

// Scans committed, readable virtual memory regions of the current process for
// a mapped PE image header whose SizeOfImage and COFF TimeDateStamp match
// the given profile. Returns std::nullopt on non-Windows platforms or when no
// matching image is currently mapped.
std::optional<MappedImageMatch> find_mapped_pe_for_profile(const Profile& profile) noexcept;

} // namespace vise::core
