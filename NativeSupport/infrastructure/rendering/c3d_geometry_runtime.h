#pragma once

// Launcher-owned CPU contract. Runtime host and GPU upload APIs are intentionally omitted.

#include "builder/roads/road_geometry_probe.h"

#include <array>
#include <vector>

namespace wo_infrastructure::rendering::c3d_geometry {

// Current native infrastructure vertex format. The native road generator
// builds 0x30-byte, non-indexed triangle-strip streams with position, two
// basis vectors, and three surface coordinates. Draw records consume
// vertex_count - 2 primitives.
struct NativeInfrastructureVertex {
    std::array<float, 3> position{};
    std::array<float, 3> normal{};
    std::array<float, 3> tangent{};
    std::array<float, 3> surface{};
};

static_assert(sizeof(NativeInfrastructureVertex) == 0x30);

inline NativeInfrastructureVertex RoadSurfaceVertex(
    const builder::geometry_probe::RoadProbeVertex& source, float longitudinalPhase) noexcept {
    // Probe U is longitudinal for geometry cuts. D3D texture X is lateral.
    return {{source.x, source.y, source.z}, {0.0f, 1.0f, 0.0f},
        {source.tangentX, 0.0f, source.tangentZ},
        {source.v, source.u + longitudinalPhase, 1.0f}};
}

[[nodiscard]] bool FlattenLayer(const builder::geometry_probe::RoadProbeLayer& layer,
    std::vector<NativeInfrastructureVertex>& output) noexcept;

}  // namespace wo_infrastructure::rendering::c3d_geometry
