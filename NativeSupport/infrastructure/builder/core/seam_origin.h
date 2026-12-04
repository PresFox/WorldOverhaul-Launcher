#pragma once

// SEAM_ROUND D2/D3/D7 (routed-placement): the offset-origin index. A lateral seam or T mouth partner whose end carries
// an offset (Arm::seamOffsetMeters, |s| > 0.01 m, or a T tail) keeps its ORIGIN P as native interior sample 0 (end A) / last
// (end B); the native end point stays on the shared hub E_J. This index says, per registered segment, which sides
// are such offset sides, so every reader that treats "end point = line end" can use sample 0 / last instead.
//
// A derived runtime index, never a source of truth: the decisions (Arm::seamOffsetMeters, the state file) decide,
// the authority re-publishes it from them at every content build and clears it on removal and world unload, and the
// emitter publishes it right after E4 so the generator already sees it. Game thread (the mutex only keeps the
// generator and a stray reader consistent). Pure C++20; builder core, no roads include.

#include "builder/core/builder_types.h"

#include <cmath>
#include <cstddef>
#include <cstdint>

namespace wo_infrastructure::builder::builder_core::seam_origin {

inline constexpr std::uint8_t SideA = 1;
inline constexpr std::uint8_t SideB = 2;

// |s| at or below this is no origin (ThroughCoincideMeters, the front sample is forced to E_J as for any attach).
inline constexpr float OffsetThresholdMeters = 0.01f;

// sides = SideA | SideB bits; 0 erases the entry. World segment ids (registry::SegmentId), never pointers.
void Set(std::uint64_t worldSegmentId, std::uint8_t sides) noexcept;
[[nodiscard]] std::uint8_t SidesOf(std::uint64_t worldSegmentId) noexcept;   // 0: none
void Clear() noexcept;                                                       // world unload

// ---- pure helpers on the emission types (no state) ----

// True when the end carries a seam with a lateral offset origin.
[[nodiscard]] inline bool HasLateral(const PieceEnd& end) noexcept {
    return end.seam && std::isfinite(end.seam->endOffsetMeters) &&
        std::fabs(end.seam->endOffsetMeters) > OffsetThresholdMeters;
}

// True when the end carries a T mouth. Deliberately no distance test: ShiftToSeamOrigin moves `position` onto P
// between shift and bind (user 2026-10-27).
[[nodiscard]] inline bool HasMouth(const PieceEnd& end) noexcept {
    return end.mouth && std::isfinite(end.mouth->x) && std::isfinite(end.mouth->y) && std::isfinite(end.mouth->z);
}

// The end's origin is native sample 0 / last: a lateral seam or a T mouth.
[[nodiscard]] inline bool HasOffset(const PieceEnd& end) noexcept { return HasLateral(end) || HasMouth(end); }

// The sample the piece's front (A) / back (B) must have at this end: E_J + LateralOf(u) * s for a lateral seam end
// (y kept from E_J; LateralOf(t) = (t.z, 0, -t.x)), the mouth P for a T mouth end, else the end position itself.
[[nodiscard]] inline Vec3 OriginOf(const PieceEnd& end) noexcept {
    if (HasLateral(end)) {
        const Vec3& u = end.seam->outward;
        const float s = end.seam->endOffsetMeters;
        return Vec3{end.position.x + u.z * s, end.position.y, end.position.z - u.x * s};
    }
    if (HasMouth(end)) return *end.mouth;
    return end.position;
}

// SideA / SideB bits of the piece's offset ends.
[[nodiscard]] inline std::uint8_t OffsetSidesOf(const NewPiece& piece) noexcept {
    return static_cast<std::uint8_t>((HasOffset(piece.a) ? SideA : 0) | (HasOffset(piece.b) ? SideB : 0));
}

// The piece samples E4 writes to segment +0x8: [first, end). The end points are not interior, so an ordinary end drops
// its front / back sample; an offset side keeps it (it IS native sample 0 / last, SEAM_ROUND D3).
struct InteriorRange final {
    std::size_t first{};
    std::size_t end{};
    [[nodiscard]] std::size_t Count() const noexcept { return end - first; }
};
[[nodiscard]] inline InteriorRange InteriorRangeOf(const std::size_t sampleCount, const std::uint8_t sides) noexcept {
    if (sampleCount < 2) return {};
    return InteriorRange{(sides & SideA) ? std::size_t{0} : std::size_t{1},
        (sides & SideB) ? sampleCount : sampleCount - 1};
}

}  // namespace wo_infrastructure::builder::builder_core::seam_origin
