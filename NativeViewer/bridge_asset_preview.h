#pragma once

#include "terrain_scene.h"
#include <filesystem>
#include <functional>
#include <optional>
#include <vector>

namespace native_viewer {

struct BridgeAssetPlacement {
    std::optional<ModelInstanceState> primary, secondary, pillar, primary_side, secondary_side;
    std::optional<float> pillar_distance, pillar_spacing, pillar_end_clearance, deck_vertical_offset;
    std::optional<float> minimum_radius;
    float half_length{42.f}, bank_elevation{8.f};
    float surface_vertical_offset{};
    bool curved_alignment{}, allow_merge{}, smooth_curves{true};
    std::vector<float> side_offsets;
};

// Inputs are selected catalogue roles with native-ready NMF/MTL paths. Returned
// instances are world-space, in planner order, including each span's side walls.
std::vector<ModelInstanceState> place_road_bridge_asset(const BridgeAssetPlacement&,
    const std::filesystem::path& builder_constants_file,
    const std::function<float(float,float)>& terrain_height);

}
