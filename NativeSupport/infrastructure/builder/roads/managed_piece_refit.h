#pragma once

#include "builder/network/managed_segment_tail.h"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <optional>

// Pure refit math for native bridge pieces (bridge_D A1/A4, smooth_curves
// stage 1). A piece keeps its native mesh, rotation and the axes it does not
// refit; only one local axis is shortened onto a kept local range, by scale
// and position. Emission (CreateFromPositionRotationScale with
// C3DVec3GetRotationXY(forward)) and its self-check live in c3d_node_runtime.
namespace wo_infrastructure::builder::segment_ownership {

enum class ManagedPieceAxis : std::uint8_t { X, Z };

struct PieceRefit final {
    ManagedFloat3 position;   // new node position (T'(0))
    ManagedFloat3 forward;    // unit local Z in world
    ManagedFloat3 scale;      // |X'|, |Y|, |Z'|
    // World points at the ends of the kept local range on the refit axis;
    // the refit node must map its local min/max there.
    ManagedFloat3 expectedLo, expectedHi;
};

namespace piece_refit_detail {
inline float Length(const ManagedFloat3& v) noexcept {
    return std::sqrt(v.x*v.x+v.y*v.y+v.z*v.z);
}
inline float Dot3(const ManagedFloat3& a, const ManagedFloat3& b) noexcept {
    return a.x*b.x+a.y*b.y+a.z*b.z;
}
inline bool Finite(const ManagedFloat3& v) noexcept {
    return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z);
}
inline ManagedFloat3 Add(const ManagedFloat3& a, const ManagedFloat3& b, const float scale) noexcept {
    return {a.x+b.x*scale,a.y+b.y*scale,a.z+b.z*scale};
}
inline ManagedFloat3 Scaled(const ManagedFloat3& v, const float scale) noexcept {
    return {v.x*scale,v.y*scale,v.z*scale};
}
inline constexpr float MinimumAxisLength = 0.0001f;
}  // namespace piece_refit_detail

// Valid frame: every value finite, non-degenerate axes, X and Z orthogonal
// within 1% (|X.Z| <= 0.01 |X||Z|), Y pointing up (within 60 degrees) and a
// non-empty local X/Z box.
[[nodiscard]] inline bool IsValidNativePieceFrame(const ManagedNativePieceFrame& frame) noexcept {
    using namespace piece_refit_detail;
    if (!Finite(frame.origin) || !Finite(frame.axisX) || !Finite(frame.axisY) || !Finite(frame.axisZ) ||
        !std::isfinite(frame.minX) || !std::isfinite(frame.maxX) ||
        !std::isfinite(frame.minZ) || !std::isfinite(frame.maxZ)) return false;
    const float x=Length(frame.axisX),y=Length(frame.axisY),z=Length(frame.axisZ);
    if (!(x>MinimumAxisLength) || !(y>MinimumAxisLength) || !(z>MinimumAxisLength)) return false;
    if (!(std::abs(Dot3(frame.axisX,frame.axisZ))<=0.01f*x*z)) return false;
    if (!(frame.axisY.y>0.5f*y)) return false;
    return frame.maxX>frame.minX && frame.maxZ>frame.minZ;
}

// Frame from the transformed local origin and unit points (T(0), T(e_x),
// T(e_y), T(e_z)) and the mesh's local box; nullopt when it is not valid.
[[nodiscard]] inline std::optional<ManagedNativePieceFrame> MakeNativePieceFrame(
    const ManagedFloat3& origin, const ManagedFloat3& unitX, const ManagedFloat3& unitY,
    const ManagedFloat3& unitZ, const ManagedFloat3& localMinimum,
    const ManagedFloat3& localMaximum) noexcept {
    ManagedNativePieceFrame frame;
    frame.origin=origin;
    frame.axisX={unitX.x-origin.x,unitX.y-origin.y,unitX.z-origin.z};
    frame.axisY={unitY.x-origin.x,unitY.y-origin.y,unitY.z-origin.z};
    frame.axisZ={unitZ.x-origin.x,unitZ.y-origin.y,unitZ.z-origin.z};
    frame.minX=std::min(localMinimum.x,localMaximum.x);frame.maxX=std::max(localMinimum.x,localMaximum.x);
    frame.minZ=std::min(localMinimum.z,localMaximum.z);frame.maxZ=std::max(localMinimum.z,localMaximum.z);
    if (!IsValidNativePieceFrame(frame)) return std::nullopt;
    return frame;
}

// Shortens one local axis so the kept local range [keepLo, keepHi] fills the
// piece's local box on that axis:
//   A' = A * (keepHi-keepLo) / (max-min);  O' = O + A*keepLo - A'*min.
// The local min then lands on O + A*keepLo and the local max on O + A*keepHi;
// the other axes are unchanged. Fails on a degenerate frame or range, or a
// keep range outside [min, max].
[[nodiscard]] inline std::optional<PieceRefit> RefitAlongAxis(const ManagedNativePieceFrame& frame,
    const ManagedPieceAxis axis, float keepLo, float keepHi) noexcept {
    using namespace piece_refit_detail;
    if (!IsValidNativePieceFrame(frame) || !std::isfinite(keepLo) || !std::isfinite(keepHi)) return std::nullopt;
    const bool alongX=axis==ManagedPieceAxis::X;
    const auto& a=alongX ? frame.axisX:frame.axisZ;
    const float low=alongX ? frame.minX:frame.minZ, high=alongX ? frame.maxX:frame.maxZ;
    const float extent=high-low;
    if (!(extent>0.000001f) || !(keepHi-keepLo>0.000001f)) return std::nullopt;
    const float tolerance=0.0001f*std::max(1.0f,extent);
    if (keepLo<low-tolerance || keepHi>high+tolerance) return std::nullopt;
    keepLo=std::clamp(keepLo,low,high);keepHi=std::clamp(keepHi,low,high);
    if (!(keepHi-keepLo>0.000001f)) return std::nullopt;
    const auto refit=Scaled(a,(keepHi-keepLo)/extent);
    PieceRefit result;
    result.expectedLo=Add(frame.origin,a,keepLo);
    result.expectedHi=Add(frame.origin,a,keepHi);
    result.position=Add(result.expectedLo,refit,-low);
    const float zLength=Length(frame.axisZ);
    result.forward=Scaled(frame.axisZ,1.0f/zLength);
    result.scale={alongX ? Length(refit):Length(frame.axisX),Length(frame.axisY),
        alongX ? zLength:Length(refit)};
    if (!Finite(result.position) || !Finite(result.forward) || !Finite(result.scale) ||
        !(result.scale.x>0.000001f) || !(result.scale.z>0.000001f)) return std::nullopt;
    return result;
}

}  // namespace wo_infrastructure::builder::segment_ownership
