#pragma once

#include <array>
#include <cstddef>
#include <cstdint>
#include <type_traits>

namespace wo_infrastructure::native {

// Native 0x30-byte record consumed by the existing C3D render backend.
// The final 16 bytes are intentionally kept as raw floats: their semantic
// role depends on renderState and the calling render context.
struct NativeDrawRecord {
    void* material{};
    void* geometry{};
    std::uint32_t elementCount{};
    std::uint32_t firstElement{};
    std::uint8_t primitiveOrAuxMode{};
    std::array<std::uint8_t, 3> reserved{};
    std::int32_t renderState{-1};
    std::array<float, 4> overrideValue{};
};

// C3D_NODE is copied by value into native staging vectors. Its internals are
// deliberately opaque at this boundary; interpreting them belongs to the
// future family collectors, not to the generic bucket transport.
struct alignas(16) NativeNodeRecord {
    std::array<std::byte, 0xE0> bytes{};
};

struct NativeVectorHeader {
    std::byte* begin{};
    std::byte* end{};
    std::byte* capacityEnd{};
};

static_assert(sizeof(NativeDrawRecord) == 0x30);
static_assert(offsetof(NativeDrawRecord, material) == 0x00);
static_assert(offsetof(NativeDrawRecord, geometry) == 0x08);
static_assert(offsetof(NativeDrawRecord, elementCount) == 0x10);
static_assert(offsetof(NativeDrawRecord, firstElement) == 0x14);
static_assert(offsetof(NativeDrawRecord, primitiveOrAuxMode) == 0x18);
static_assert(offsetof(NativeDrawRecord, renderState) == 0x1C);
static_assert(offsetof(NativeDrawRecord, overrideValue) == 0x20);
static_assert(sizeof(NativeNodeRecord) == 0xE0);
static_assert(sizeof(NativeVectorHeader) == 0x18);
static_assert(std::is_trivially_copyable_v<NativeDrawRecord>);
static_assert(std::is_trivially_copyable_v<NativeNodeRecord>);

}  // namespace wo_infrastructure::native
