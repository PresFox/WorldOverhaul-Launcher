#pragma once
#include "registry/infrastructure_registry.h"
#include <algorithm>
#include <array>
#include <optional>

namespace wo_infrastructure::registry {
// Infer the authored arm direction from the mesh's furthest reach from its pole.
// As in the registry binder, an ambiguous/symmetric mesh keeps its authored yaw.
inline std::optional<float> StreetlightRotationCorrection(const MeshLocalBounds& bounds, bool leftSide) {
    const std::array<float, 4> reaches{
        std::max(0.f, bounds.maximum.x), std::max(0.f, -bounds.minimum.x),
        std::max(0.f, bounds.maximum.z), std::max(0.f, -bounds.minimum.z)
    };
    const auto best = std::max_element(reaches.begin(), reaches.end());
    if (*best <= .001f) return std::nullopt;
    const auto index = static_cast<std::size_t>(best - reaches.begin());
    for (std::size_t i = 0; i < reaches.size(); ++i)
        if (i != index && *best - reaches[i] <= .001f) return std::nullopt;
    switch (index) {
    case 0: return leftSide ? 0.f : 180.f;   // +X arm
    case 1: return leftSide ? 180.f : 0.f;   // -X arm
    case 2: return leftSide ? 90.f : -90.f;  // +Z arm
    default: return leftSide ? -90.f : 90.f; // -Z arm
    }
}
}
