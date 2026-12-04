#pragma once

#include "builder/network/managed_segment_tail.h"
#include "router/network/managed_segment_traffic.h"

#include <array>
#include <cstddef>
#include <cstdint>
#include <type_traits>

namespace wo_infrastructure::builder::segment_ownership {

// Native compatibility prefix for the current audited executable. Only fields
// needed by the lifecycle census are named; all other bytes remain opaque.
// Future managed storage must begin after this exact 0x338-byte prefix.
struct alignas(8) NativeSegmentCompat {
    std::array<std::byte, 0x08> opaque000;
    void* sampleBegin;                         // +0x008
    void* sampleEnd;                           // +0x010
    void* sampleCapacityEnd;                   // +0x018
    void* endpointA;                           // +0x020
    void* endpointB;                           // +0x028
    std::array<std::byte, 0xE8> opaque030;      // +0x030..+0x117
    float pathLength;                          // +0x118, generated 3D path length
    float geometryPathLength;                  // +0x11C, generator length copy
    std::int32_t mainType;                     // +0x120
    std::int32_t subType;                      // +0x124
    std::array<std::byte, 0x04> flags128;       // +0x128
    std::int32_t managerType;                  // +0x12C
    std::array<std::byte, 0x10> opaque130;      // +0x130..+0x13F
    std::uint8_t blueprint;                     // +0x140
    std::uint8_t completed;                     // +0x141
    std::array<std::byte, 0x02> opaque142;      // +0x142..+0x143
    std::array<float, 6> constructionProgress;  // +0x144..+0x15B
    std::array<std::byte, 0x20> opaque15C;      // +0x15C..+0x17B
    float renderDistance;                       // +0x17C
    std::array<std::byte, 0x3C> opaque180;      // +0x180..+0x1BB
    std::int32_t directionMode;                 // +0x1BC
    std::array<std::byte, 0x08> opaque1C0;      // +0x1C0..+0x1C7
    void* geometry1C8;                         // +0x1C8
    void* geometry1D0;                         // +0x1D0
    void* geometry1D8;                         // +0x1D8
    void* geometry1E0;                         // +0x1E0
    void* geometry1E8;                         // +0x1E8
    void* geometry1F0;                         // +0x1F0
    void* geometry1F8;                         // +0x1F8
    std::array<std::byte, 0x138> opaque200;     // +0x200..+0x337
};

struct NativePointerVector {
    void** begin{};
    void** end{};
    void** capacityEnd{};
};

enum class ManagedSegmentState : std::uint32_t {
    PendingPublication,
    Published,
    Retiring,
};

inline constexpr std::uint64_t ManagedSegmentMagic = 0x574F5345474D454Eull;
inline constexpr std::uint32_t ManagedSegmentLayoutVersion = 2;

// WorldOverhaul-owned state follows the native prefix in the same allocation.
// The native initializer constructs only the prefix; this extension is
// explicitly constructed after the segment is published by a persistent
// lifecycle path and destroyed before the native prefix destructor runs.
struct ManagedSegmentExtension {
    std::uint64_t magic{ManagedSegmentMagic};
    std::uint32_t layoutVersion{ManagedSegmentLayoutVersion};
    std::uint32_t allocatedSize{};
    WorldSegmentId id{};
    WorldSegmentId parentId{};
    void* manager{};
    std::int32_t managerType{-1};
    ManagedSegmentState state{ManagedSegmentState::PendingPublication};
    ManagedSegmentContentSlot content;
    ManagedSegmentTrafficStateSlot traffic;
};

struct alignas(8) ManagedSegment {
    NativeSegmentCompat native;
    ManagedSegmentExtension managed;
};

static_assert(sizeof(NativeSegmentCompat) == 0x338);
static_assert(alignof(NativeSegmentCompat) == 8);
static_assert(offsetof(NativeSegmentCompat, sampleBegin) == 0x008);
static_assert(offsetof(NativeSegmentCompat, endpointA) == 0x020);
static_assert(offsetof(NativeSegmentCompat, pathLength) == 0x118);
static_assert(offsetof(NativeSegmentCompat, geometryPathLength) == 0x11C);
static_assert(offsetof(NativeSegmentCompat, mainType) == 0x120);
static_assert(offsetof(NativeSegmentCompat, subType) == 0x124);
static_assert(offsetof(NativeSegmentCompat, managerType) == 0x12C);
static_assert(offsetof(NativeSegmentCompat, blueprint) == 0x140);
static_assert(offsetof(NativeSegmentCompat, completed) == 0x141);
static_assert(offsetof(NativeSegmentCompat, constructionProgress) == 0x144);
static_assert(offsetof(NativeSegmentCompat, renderDistance) == 0x17C);
static_assert(offsetof(NativeSegmentCompat, directionMode) == 0x1BC);
static_assert(offsetof(NativeSegmentCompat, geometry1C8) == 0x1C8);
static_assert(offsetof(NativeSegmentCompat, geometry1F0) == 0x1F0);
static_assert(offsetof(NativeSegmentCompat, geometry1F8) == 0x1F8);
static_assert(sizeof(NativePointerVector) == 0x18);
static_assert(std::is_standard_layout_v<NativeSegmentCompat>);
static_assert(offsetof(ManagedSegment, native) == 0);
static_assert(offsetof(ManagedSegment, managed) == sizeof(NativeSegmentCompat));
static_assert(sizeof(ManagedSegment) > sizeof(NativeSegmentCompat));
static_assert(sizeof(ManagedSegment) <= UINT32_MAX);
static_assert(std::is_nothrow_destructible_v<ManagedSegmentExtension>);

inline constexpr std::size_t ManagerSegmentVectorOffset = 0x2B0;
inline constexpr std::size_t ManagerRetiredQueueOffset = 0x2C8;
inline constexpr std::size_t ManagerTypeOffset = 0x258;

}  // namespace wo_infrastructure::builder::segment_ownership
