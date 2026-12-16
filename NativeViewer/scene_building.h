#pragma once

#include "terrain_scene.h"

#include <filesystem>
#include <string>
#include <vector>

namespace native_viewer {

// Resolves the principal MODEL in a game's renderconfig.ini into a local
// building instance. LOD and emissive directives are intentionally not drawn
// by this editor preview path. The sibling building.ini is attached for the
// viewer's authored building-light lookup.
std::vector<ModelInstanceState> read_scene_building(
    const std::filesystem::path& game_root,
    const std::filesystem::path& render_config,
    const std::string& id);

}
