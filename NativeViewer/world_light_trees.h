#pragma once

#include "world_light_depth.h"

#include <vector>

namespace native_viewer {

enum class SceneSeason;

// Read the viewer-owned C3D_FOREST on the render thread, after the 1.2.0.9 DLL check.
// The returned mesh and material pointers are borrowed until the forest is replaced.
[[nodiscard]] std::vector<WorldLightCaster> read_world_light_trees(void* forest, SceneSeason season);

} // namespace native_viewer
