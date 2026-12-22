#pragma once

#include "world_light_layout.h"

#include <array>
#include <filesystem>
#include <span>
#include <vector>

namespace native_viewer {

// Read Core-compatible $WORLDLIGHT.LAMP blocks from an explicit building.ini.
// Positions and axes in the returned lights are still in building model space.
[[nodiscard]] std::vector<WorldLight> read_building_lights(const std::filesystem::path& ini_path,
    bool* has_fixtures = nullptr);

// Transform model-space lights to world space using a C3D row-vector matrix.
// Translation applies to positions only; transformed axes are normalized.
void append_placed_lights(std::vector<WorldLight>& out, std::span<const WorldLight> local,
                          const std::array<float, 16>& matrix);

} // namespace native_viewer
