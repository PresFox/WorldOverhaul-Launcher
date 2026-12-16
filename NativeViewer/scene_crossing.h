#pragma once
#include "road_preview.h"

namespace native_viewer {
// Installed crossing equipment in metres relative to the intersection. The road
// runs along +Z, the rail runs across +X, and the road surface is at Y=0.
RoadPreviewData prepare_scene_crossing(const std::filesystem::path& game_root,
    const std::string& crossing_id, float road_width, float rail_width, bool closed,
    const std::filesystem::path& content_root={});
}
