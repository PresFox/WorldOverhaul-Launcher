#pragma once

#include "fixture_scene.h"

namespace native_viewer {

struct SceneFile;
class TerrainScene;

// XML lamps supplement the buildings' definitions and any non-replacing CLI fixture layer.
[[nodiscard]] FixtureScene scene_lights(const SceneFile& file, const std::filesystem::path& mod,
    const TerrainScene& scene, FixtureScene base = {});

} // namespace native_viewer
