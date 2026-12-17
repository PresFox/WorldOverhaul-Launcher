#pragma once

#include "terrain_scene.h"

#include <filesystem>
#include <string>
#include <vector>

namespace native_viewer {

struct SceneBuildingLight {
    float x{}, y{}, z{}, radius{};
    float red{1}, green{1}, blue{1};
    bool colored{};
};

// Resolves the principal MODEL and its first skin, including optional emissive
// assets. When provided, lights receives the renderconfig's local point lights.
// The sibling building.ini is attached for the viewer's authored light lookup.
std::vector<ModelInstanceState> read_scene_building(
    const std::filesystem::path& game_root,
    const std::filesystem::path& render_config,
    const std::string& id,
    std::vector<SceneBuildingLight>* lights = nullptr);

}
