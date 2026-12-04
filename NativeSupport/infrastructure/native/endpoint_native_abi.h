#pragma once

#include "builder/network/managed_endpoint_tail.h"

#include <array>
#include <cstddef>
#include <cstdint>
#include <type_traits>

namespace wo_infrastructure::builder::segment_ownership {

// Native compatibility prefix for persistent infrastructure endpoints in the
// current audited executable. Native code continues to own and consume every
// field in this prefix; WorldOverhaul state begins after byte 0xE8.
struct alignas(8) NativeEndpointCompat {
    std::int32_t nativeIndex;                  // +0x000
    float positionX;                           // +0x004
    float positionY;                           // +0x008
    float positionZ;                           // +0x00C
    std::array<std::byte, 0xD0> opaque010;     // +0x010..+0x0DF
    std::int32_t managerType;                  // +0x0E0
    std::array<std::byte, 0x04> opaque0E4;     // +0x0E4..+0x0E7
};

enum class ManagedEndpointState : std::uint32_t {
    PendingPublication,
    Published,
    Retiring,
};

inline constexpr std::uint64_t ManagedEndpointMagic = 0x574F454E44504F49ull;
inline constexpr std::uint32_t ManagedEndpointLayoutVersion = 2;

struct ManagedEndpointExtension {
    std::uint64_t magic{ManagedEndpointMagic};
    std::uint32_t layoutVersion{ManagedEndpointLayoutVersion};
    std::uint32_t allocatedSize{};
    WorldEndpointId id{};
    void* manager{};
    std::int32_t managerType{-1};
    ManagedEndpointState state{ManagedEndpointState::PendingPublication};
    ManagedEndpointContentSlot content;
};

struct alignas(8) ManagedEndpoint {
    NativeEndpointCompat native;
    ManagedEndpointExtension managed;
};

static_assert(sizeof(NativeEndpointCompat) == 0xE8);
static_assert(alignof(NativeEndpointCompat) == 8);
static_assert(offsetof(NativeEndpointCompat, positionX) == 0x004);
static_assert(offsetof(NativeEndpointCompat, managerType) == 0x0E0);
static_assert(std::is_standard_layout_v<NativeEndpointCompat>);
static_assert(offsetof(ManagedEndpoint, native) == 0);
static_assert(offsetof(ManagedEndpoint, managed) == sizeof(NativeEndpointCompat));
static_assert(sizeof(ManagedEndpoint) > sizeof(NativeEndpointCompat));
static_assert(sizeof(ManagedEndpoint) <= UINT32_MAX);
static_assert(std::is_nothrow_destructible_v<ManagedEndpointExtension>);

inline constexpr std::size_t ManagerEndpointVectorOffset = 0x298;

}  // namespace wo_infrastructure::builder::segment_ownership
