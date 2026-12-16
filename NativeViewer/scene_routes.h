#pragma once

#include "road_preview.h"

#include <span>

namespace native_viewer {

struct SceneSegment;

// Replaces a T/X's lane samples with complete directed movements in its local frame.
void prepare_scene_routes(RoadPreviewData& data, const SceneSegment& segment);

// Finds a route through neighbouring world-space lane ends. Selectors can be
// full route IDs or the exact segment prefix before the colon.
[[nodiscard]] PreviewRoute find_scene_route(std::span<const PreviewRoute> routes,
    const std::string& from, const std::string& to);

} // namespace native_viewer
